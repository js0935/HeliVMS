using System.Collections.Concurrent;
using System.IO;
using HeliVMS.Alarms;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using StreamKind = HeliVMS.Storage.StreamKind;

namespace HeliVMS.App.Services;

/// <summary>
/// 頻道工作階段管理器：維護多路監看，每 1 秒健康檢查（畫面包裹逾時即自動重連），
/// 並以事件對外發布聚合狀態（footer 統計）。
/// </summary>
public sealed class ChannelManager : IDisposable
{
    private const int StaleSeconds = 10;
    private readonly ConcurrentDictionary<int, ChannelSession> _sessions = new();

    /// <summary>
    /// channelId → cell 的權威對應。
    /// </summary>
    /// <remarks>
    /// 原本 <c>GetCell</c> 是把 <c>_sessions.Keys</c> 排序後取索引，這在頻道清單未按 id 遞增時
    /// 會回傳<em>錯誤</em>的格位（例如 channels=[9,3,5] → cell 0,1,2，但排序後 9 落在索引 2），
    /// 於是健康重連事件指向錯的格子、操作員看到錯誤提示。此表在建立/拆除工作階段時維護。
    /// </remarks>
    private readonly ConcurrentDictionary<int, int> _cellByChannel = new();
    private readonly SqliteStore _store;
    private readonly ChannelRepository _channels;
    private readonly DeviceRepository _devices;
    private readonly string _recordingsRoot;
    private readonly string _snapshotsRoot;
    private readonly System.Threading.Timer _health;
    private readonly OfflineEventTracker _offline;
    private readonly StreamPreferenceRepository _streamPrefs;
    private IDetectionEngine? _detection;
    private bool _disposed;

    /// <summary>現場收音的輸出取樣率（跟播放裝置一致；啟動時探測一次）。</summary>
    private readonly int _audioSampleRate;

    /// <summary>延後探測取樣率（§176）：不給時用固定值；有給時在建立工作階段（背景執行緒）才探測。</summary>
    private readonly Func<int>? _audioSampleRateProvider;

    public ChannelManager(SqliteStore store, string recordingsRoot, string snapshotsRoot, string? modelPath, int audioSampleRate = AudioStreamReceiver.DefaultSampleRate, Func<int>? audioSampleRateProvider = null)
    {
        _store = store;
        _channels = new ChannelRepository(store);
        _devices = new DeviceRepository(store, new AuditLogRepository(store));
        _recordingsRoot = recordingsRoot;
        _snapshotsRoot = snapshotsRoot;
        _audioSampleRate = audioSampleRate;
        _audioSampleRateProvider = audioSampleRateProvider;
        _offline = new OfflineEventTracker(new AlarmEventRepository(store));
        _offline.CloseOpenAtStartup();
        _streamPrefs = new StreamPreferenceRepository(store);

        // 以資料庫恢復每頻道目前碼流與上次切換時間，否則重開後一律顯示 Main、維持期歸零。
        foreach (var ch in _channels.List())
        {
            Switcher.Prime(ch.Id, _streamPrefs.GetKind(ch.Id), _streamPrefs.GetLastSwitchUtc(ch.Id));
        }
        if (!string.IsNullOrEmpty(modelPath))
        {
            try
            {
                _detection = new OnnxRuntimeCpuEngine(modelPath);
            }
            catch (Exception)
            {
                _detection = null;   // 模型壞檔或架構不符 → 關閉 AI 層
            }
        }

        _health = new System.Threading.Timer(OnHealthTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>已載入元件模型路徑（null 表示未部署）。</summary>
    public string? ModelPath => _detection is OnnxRuntimeCpuEngine e ? e.ModelPath : null;

    /// <summary>單一頻道畫面抵達。</summary>
    public event EventHandler<(int Cell, int ChannelId, VideoFrame Frame)>? FrameArrived;

    /// <summary>單一頻道狀態轉換。</summary>
    public event EventHandler<(int Cell, ChannelInfo Channel, RtspState State)>? StateChanged;

    /// <summary>健康檢查要求重連。</summary>
    public event EventHandler<(int Cell, ChannelInfo Channel)>? HealthRestart;

    /// <summary>單一頻道完整 AI 偵測（cell 對應監看格；一併帶 ChannelId 讓訂閱者不必回頭查 cell→channel 對應）。</summary>
    public event EventHandler<(int Cell, int ChannelId, DetectionsFrame Frame)>? AiDetections;

    /// <summary>單一頻道事件已寫入 alarm_events（通知中心訂閱用）。</summary>
    public event EventHandler<(int Cell, AlarmEventRecord Record)>? AlarmEvent;

    /// <summary>單一頻道偵測到運動（rising edge）；在解碼執行緒引發，訂閱者須自行 marshal。</summary>
    public event EventHandler<(int Cell, double Ratio)>? MotionSignal;

    /// <summary>運動窗口關閉（格位、頻道）。事件規則 DO 跟隨模式據此放掉繼電器。</summary>
    public event EventHandler<(int Cell, int ChannelId)>? MotionEnded;

    /// <summary>某格的「顯示的是哪個頻道」已確定或改變。</summary>
    /// <remarks>
    /// 為什麼需要這個事件：改派 cell 時本來就有在跑的 <c>ChannelSession</c> 不會再發
    /// <c>StateChanged</c>，而 UI 是靠該事件填 <c>_cellChannel</c>。少了這個事件，
    /// 使用者按 F11 回多格之後會看到「畫面是 A 頻道、徽章卻寫 B 頻道」，
    /// 而且幀率／延遲會被記到錯誤的頻道帳上。狀態與影格都正常，所以沒有任何報錯可指認。
    /// </remarks>
    public event EventHandler<(int Cell, int ChannelId)>? CellMappingChanged;

    /// <summary>
    /// 某個頻道的錄影連續失敗（顯示串流不受影響）。由工作階段轉發，牆上據此畫紅線。
    /// </summary>
    public event EventHandler<RecordingStallInfo>? RecordingStalled;

    /// <summary>某個頻道的錄影停滯已解除（成功錄回一段，或該錄影機已停止）。</summary>
    public event EventHandler<int>? RecordingResumed;

    /// <summary>
    /// 本地警報推播中樞：事件寫入 alarm_events 後在此發布，事件中心／警報管理器即時刷新，
    /// 不必等 15 秒輪詢。與 WebApi 的 <c>/api/alerts/ws</c> 共用同一個型別。
    /// </summary>
    public AlertBroadcastHub Alerts { get; } = new();

    /// <summary>
    /// 每頻道目前碼流與切換史的權威來源（M76）。由管理器持有（而非各視窗自建），
    /// 狀態才不會每開一次切流視窗就被當成全新的、可以立刻再切一次。
    /// </summary>
    public StreamSwitcher Switcher { get; } = new();

    public bool HasActiveSessions { get; private set; }

    /// <summary>依頻道清單連線到前 <paramref name="count"/> 路（自 <paramref name="startIndex"/> 起循環）。</summary>
    public async Task ConnectAsync(IReadOnlyList<ChannelInfo> channels, int startIndex, int count)
    {
        // 重新連線即重建全部工作階段，保持 cell 對應一致
        await DisconnectAllAsync();

        if (channels.Count == 0)
        {
            return;
        }

        // 迴圈上限同時受格數與頻道數限制：格數多於頻道數時不得再以 % 循環回填，
        // 否則單一頻道會被建立多個工作階段、同時畫進多格（1 台攝影機填滿整個多分割）。
        // §176：各頻道並行啟動（總等待時間＝最慢一台，而不是逐台相加）；
        // ApplyDisplayPolicyAsync 仍等全部啟動完才跑（契約測試釘住這一行）。
        var starts = new List<Task>(count);
        for (var i = 0; i < count && i < channels.Count; i++)
        {
            var ch = channels[(startIndex + i) % channels.Count];
            var session = CreateSession(ch, i);
            _sessions[ch.Id] = session;
            _cellByChannel[ch.Id] = i;
            CellMappingChanged?.Invoke(this, (i, ch.Id));
            starts.Add(session.StartMonitoringAsync());
        }

        await Task.WhenAll(starts);
        await ApplyDisplayPolicyAsync(count);
        HasActiveSessions = _sessions.Values.Any(s => s.IsMonitoring);
        if (HasActiveSessions)
        {
            _ = _health.Change(1_000, 1_000);
        }
        else
        {
            _ = _health.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    /// <summary>
    /// 建立單一頻道工作階段並接好事件（cell 於建立時固定）。連線與後續切流共用，
    /// 避免兩條路徑各自接線而漏掉事件或 cell 對應。
    /// </summary>
    private ChannelSession CreateSession(ChannelInfo ch, int cell)
    {
        var session = new ChannelSession(
            ch.Id,
            ch.Name,
            ResolveRecordingUrl(ch),                 // 主流：顯示升級與錄影共用同一條（固定主流）
            ResolveStreamUrl(ch, StreamKind.Sub),    // 次流：常駐顯示
            _store,
            _recordingsRoot,
            _snapshotsRoot,
            ch.MotionEnabled,
            _detection,
            IsTamperEnabled(),
            listenEnabled: ch.ListenEnabled,
            audioSampleRate: _audioSampleRateProvider?.Invoke() ?? _audioSampleRate,
            motionSensitivity: ch.MotionSensitivity,
            motionMask: ch.MotionMask);
        session.Cell = cell;

        // 一律讀 session.Cell 而非閉包捕捉的 cell：佈局切換改派格位時，
        // 事件必須跟著新格位走，否則畫面會畫在錯的格子上。
        // 同時帶上頻道 id：格位會被改派、也會被清空，畫面端得據此確認「這張影格屬於這一格」
        // （同一個格位編號換人之後，舊工作階段送來的影格不該再畫上去）。
        session.FrameArrived += (_, f) => FrameArrived?.Invoke(this, (session.Cell, session.ChannelId, f));
        session.StateChanged += (_, st) =>
        {
            if (st == RtspState.Reconnecting)
            {
                PublishEvent(session.Cell, _offline.MarkOffline(ch.Id));
            }
            else if (st == RtspState.Streaming)
            {
                // 離線窗到「真的收到影格」才收斂。舊版是在健康檢查重啟成功後立刻收斂
                // （StartAsync 只是把迴圈丟出去，回來時一幀都還沒到），於是每一段離線
                // 都被壓成 0 秒，操作員看到的是一筆「離線」加一筆「秒回」。
                PublishEvent(session.Cell, _offline.MarkOnline(ch.Id));
            }

            StateChanged?.Invoke(this, (session.Cell, ch, st));
        };
        session.AiDetections += (_, d) => AiDetections?.Invoke(this, (session.Cell, ch.Id, d));
        session.EventInserted += (_, r) => PublishEvent(session.Cell, r);
        session.MotionSignal += (_, ratio) => MotionSignal?.Invoke(this, (session.Cell, ratio));
        session.MotionEnded += (_, _) => MotionEnded?.Invoke(this, (session.Cell, session.ChannelId));

        // 牆上手動錄影的停滯／解除：排程路徑有自己的事件，但手動錄影的錄影機是工作階段
        // 持有的。不轉發的話，手動錄影失敗在牆上完全看不出來（REC 亮著、磁碟沒有檔案）。
        session.RecordingStalled += (_, stall) => RecordingStalled?.Invoke(this, stall);
        session.RecordingResumed += (_, id) => RecordingResumed?.Invoke(this, id);
        return session;
    }

    /// <summary>
    /// 事件寫入 <c>alarm_events</c> 後的<b>唯一</b>發布點：本地事件匯流排 ＋ 推播中樞。
    /// </summary>
    /// <remarks>
    /// 為什麼要收斂成一個方法：偵測事件本來就走這裡，但離線／上線事件是
    /// <see cref="OfflineEventTracker"/> 直接寫資料庫的，沒有經過任何發布——於是
    /// 「攝影機斷線」只有警報管理器的 15 秒輪詢會發現，事件中心（只吃推播）與牆上
    /// 事件面板（只在載入／切換時重讀）都不會更新。現場回報的「斷線超過 30 秒才顯示」
    /// 就是 10.9 秒偵測窗 ＋ 最多 15 秒輪詢；資料庫裡其實事件時間是準的。
    /// <para>
    /// <paramref name="record"/> 為 null ＝ 這一次呼叫沒有真的寫入任何東西（同一個離線期
    /// 的重複 Reconnecting、沒有開窗時的復連），不該推播。
    /// </para>
    /// </remarks>
    private void PublishEvent(int cell, AlarmEventRecord? record)
    {
        if (record is null)
        {
            return;
        }

        AlarmEvent?.Invoke(this, (cell, record));
        Alerts.Publish(new AlertUpdate("alarm.created", record.Id));
    }

    /// <summary>
    /// 依目前佈局套用顯示碼流政策：單畫面（1 格）只有第 0 格的頻道升級主流以取得最佳畫質，
    /// 其餘一律用次流；多分割（2 格以上）全部用次流以降低解碼與頻寬負載。
    /// </summary>
    /// <remarks>
    /// 次流永遠常駐，升級主流或退回次流都不會中斷次流連線，故切換佈局不會出現「連線中」或黑畫面。
    /// 錄影永遠走主流（<see cref="ResolveRecordingUrl"/>），不隨顯示切流改變。
    /// 手動「切流」可臨時覆蓋單一頻道，但下一次佈局變更或重新連線會再以本政策為準。
    /// 只對「碼流真的需要改變」的頻道動作，避免每次切佈局都重建連線。
    /// </remarks>
    private async Task ApplyDisplayPolicyAsync(int cellCount)
    {
        var now = DateTime.UtcNow;

        // 每一格的解碼預算：多分割時在解碼端就縮到顯示需要的寬度，並依格數降低更新率。
        // 1–4 格與調整前完全相同（不縮、15fps），所以最常用的比對版面不會有任何變化。
        var budget = LiveWallBudget.For(cellCount, HardwareDecodeEnabled(), LiveDecodeLimit());

        foreach (var (channelId, session) in _sessions)
        {
            var target = cellCount <= 1 && session.Cell == 0 ? StreamKind.Main : StreamKind.Sub;
            if (Switcher.GetCurrent(channelId) != target)
            {
                Switcher.ApplySwitch(channelId, target, now);
                _streamPrefs.Save(channelId, target, now);
            }

            await session.SwitchDisplayStreamAsync(target);

            // 順序要在切流之後：單畫面時主流是切流才建立的，先設預算會漏掉它。
            // 次流的寬度只在多分割跟著預算走：單畫面時沒有人在看次流，把 Native 推給它
            // 會讓展開／收回各重開一次整面牆的次流（每格閃「連線中」2–3 秒）。
            await session.SetLiveBudgetAsync(budget.DecodeWidth, budget.MaxFramesPerSecond, subFollowsBudget: cellCount > 1);
        }
    }

    /// <summary>
    /// 硬體解碼是否可用且已啟用（探測結果快取在 <see cref="FfmpegHwAccel"/>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 用它是為了讓 <see cref="LiveWallBudget"/> 在硬解可用時給較高的更新率：同一張表在
    /// 硬解機器上會低估能力，把大格數的畫面壓得比機器做得到的還頓。
    /// </para>
    /// <para>
    /// 判斷走與解碼端完全相同的 <see cref="HardwareDecodePolicy"/>，<c>scalingActive: true</c>
    /// 代表「多分割需要縮小解碼」的情境——那正是這張預算表唯一會參考這個旗標的地方
    /// （1–4 格不縮、也不看它）。若這裡自己用 <see cref="FfmpegHwAccel.ShouldUse"/> 判斷，
    /// <c>auto</c> 會回 true，於是預算表以為有硬解、解碼端卻因為原生尺寸刻意用軟解，
    /// 大格數的更新率上限就變成一張做不到的支票。
    /// </para>
    /// <para>
    /// 刻意<em>不</em>快取：設定可以在執行中改，快取住的舊值會讓「剛打開硬解」的牆一直拿到
    /// 軟解的更新率上限。真正的探測由 <see cref="FfmpegHwAccel.ProbeCached"/> 全機共用，
    /// 這裡只是一次字典查詢加一次設定讀取，而且只在改佈局時呼叫。
    /// </para>
    /// </remarks>
    private bool HardwareDecodeEnabled()
        => HardwareDecodePolicy.Resolve(
            HardwareDecodeSetting(),
            FfmpegHwAccel.ProbeCached(FfmpegLocator.Ffmpeg, TimeSpan.FromSeconds(5)),
            scalingActive: true) is not null;

    /// <summary>設定頁上的硬體解碼選項（未設定時為 null）。</summary>
    private string? HardwareDecodeSetting() => new SettingsRepository(_store).Get("decode.hwaccel");

    /// <summary>
    /// 使用者設定的 live 解碼上限（F6：<c>decode.live_max_width</c>／<c>decode.live_max_fps</c>）。
    /// </summary>
    /// <remarks>
    /// 未設定或讀不懂＝自動（<see cref="LiveWallBudget.Limit.None"/>），依格數的既有策略不變。
    /// 刻意不快取：設定中心改完，下一次改佈局或重新載入就生效。
    /// </remarks>
    private LiveWallBudget.Limit LiveDecodeLimit()
    {
        var settings = new SettingsRepository(_store);
        return LiveWallBudget.ParseLimit(
            settings.Get("decode.live_max_width"),
            settings.Get("decode.live_max_fps"));
    }

    /// <summary>目前採用的顯示碼流（供切流視窗顯示）。</summary>
    public StreamKind GetStreamKind(long channelId) => Switcher.GetCurrent(channelId);

    /// <summary>
    /// 採納切流決策：更新引擎狀態並持久化，若該頻道正在監看就即時切換顯示碼流。
    /// 錄影位址不受影響（見 <see cref="ChannelSession.SwitchDisplayStreamAsync"/>）。
    /// </summary>
    public async Task ApplyStreamKindAsync(int channelId, StreamKind kind)
    {
        var ch = _channels.Get(channelId);
        if (ch is null)
        {
            return;
        }

        var now = DateTime.UtcNow;
        Switcher.ApplySwitch(channelId, kind, now);
        _streamPrefs.Save(channelId, kind, now);

        if (_sessions.TryGetValue(channelId, out var session))
        {
            await session.SwitchDisplayStreamAsync(kind);
        }
    }

    /// <summary>
    /// 取得頻道實際要拉流的位址。ONVIF GetStreamUri 回傳的位址不含帳密，故依綁定的設備憑證
    /// 於「連線時」才嵌入帳密：devices.password_encrypted 為 DPAPI 加密，channels.main_rtsp
    /// 維持裸位址，避免明文密碼落到 sqlite、設定頁與連線提示文字。
    /// 未綁定設備或無帳號者原樣使用儲存的位址（相容手動輸入的 RTSP 網址）。
    /// </summary>
    private string ResolveStreamUrl(ChannelInfo channel, StreamKind kind)
        => ResolveUrl(StreamRouting.DisplayUrl(channel.MainStreamUrl, channel.SubStreamUrl, kind), channel);

    /// <summary>錄影固定用主流，不隨顯示切流改變。</summary>
    private string ResolveRecordingUrl(ChannelInfo channel)
        => ResolveUrl(StreamRouting.RecordingUrl(channel.MainStreamUrl), channel);

    private string ResolveUrl(string rawUrl, ChannelInfo channel)
    {
        return RtspStreamResolver.Resolve(
            rawUrl,
            channel.DeviceId,
            host => _devices.FindByIp(host)?.Id,
            _devices.GetRtspCredentials);
    }

    /// <summary>M39：是否啟用遮蔽偵測（app_settings `detect.tamper.enabled`；重新連線時讀取）。</summary>
    private bool IsTamperEnabled()
        => string.Equals(
            new SettingsRepository(_store).Get("detect.tamper.enabled"),
            "true",
            StringComparison.OrdinalIgnoreCase);

    /// <summary>中斷所有監看。</summary>
    public async Task DisconnectAllAsync()
    {
        foreach (var kv in _sessions)
        {
            await TeardownAsync(kv.Value);
        }

        HasActiveSessions = false;
        _health.Change(Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>開啟／關閉指定頻道錄影；被授權閘門拒絕時回傳阻擋結果。</summary>
    public async Task<RecordingGateResult?> SetRecordingAsync(int channelId, bool recording)
    {
        if (_sessions.TryGetValue(channelId, out var session))
        {
            return await session.SetRecordingAsync(recording);
        }

        return null;
    }

    /// <summary>是否有任何頻道正在錄影。</summary>
    public bool AnyRecording() => _sessions.Values.Any(s => s.IsRecording);

    /// <summary>指定頻道是否正在錄影。</summary>
    public bool IsRecording(int channelId) => _sessions.TryGetValue(channelId, out var s) && s.IsRecording;

    /// <summary>
    /// 要求監看牆正在錄影的頻道立刻收檔，讓回放看得到剛剛發生的事。
    /// </summary>
    /// <param name="channelId">只收這個頻道；null 表示全部。</param>
    /// <param name="timeout">等每一台收尾的上限。</param>
    /// <returns>真的把一段收成 final 的台數。</returns>
    /// <remarks>
    /// 平行收檔，理由與排程的 CutActiveAsync 相同：
    /// 逐台等會變成「台數 × 每台收尾時間」。單台失敗不影響其他台。
    /// </remarks>
    public async Task<int> CutRecordingsAsync(int? channelId, TimeSpan timeout)
    {
        var targets = _sessions.Values
            .Where(session => session.IsRecording && (channelId is null || session.ChannelId == channelId))
            .ToList();
        if (targets.Count == 0)
        {
            return 0;
        }

        var results = await Task.WhenAll(targets.Select(session => session.CutRecordingAsync(timeout)));
        return results.Count(cut => cut);
    }

    /// <summary>M14：套用單一頻道 AI 策略（enabled＝是否推理；intervalMs＝取樣間隔）。</summary>
    public void SetAiPolicy(int channelId, bool enabled, int intervalMs)
    {
        if (_sessions.TryGetValue(channelId, out var session))
        {
            session.ConfigureAi(enabled, intervalMs);
        }
    }

    /// <summary>播放狀態（連線中／流媒體中）。</summary>
    public int CountStreaming()
    {
        var connected = 0;
        foreach (var s in _sessions.Values)
        {
            if (s.IsMonitoring && (s.Client.State == RtspState.Streaming || s.Client.State == RtspState.Connecting))
            {
                connected++;
            }
        }

        return connected;
    }

    /// <summary>
    /// 健康檢查計時器回呼（§144）。<c>async void</c> 加 <see cref="System.Threading.Timer"/>：
    /// 這裡的例外沒有 WPF 處理常式接得住（計時器在執行緒池上，沒有 SynchronizationContext），
    /// 會變成行程結束——所以整個迴圈包 try/catch，單一頻道的失敗不影響其他頻道。
    /// </summary>
    private async void OnHealthTick(object? state)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            foreach (var kv in _sessions)
            {
                var session = kv.Value;
                if (!session.IsMonitoring)
                {
                    continue;
                }

                if (session.Client.State == RtspState.Streaming &&
                    (DateTime.UtcNow - session.LastFrameUtc).TotalSeconds > StaleSeconds)
                {
                    var info = _channels.Get(kv.Key);
                    var cell = GetCell(kv.Key);
                    PublishEvent(cell, _offline.MarkOffline(kv.Key));

                    // 刻意不在這裡補 MarkOnline：重啟只是把拉流迴圈丟出去，回來時還沒有一幀。
                    // 真正的上線由 StateChanged(Streaming) 收斂，離線窗才會有真實長度；
                    // 若攝影機根本連不上，窗就應該一直開著（而不是變成「0 秒後就上線」）。
                    await RestartAsync(session);

                    if (info is not null)
                    {
                        HealthRestart?.Invoke(this, (cell, info));
                    }
                }
            }
        }
        catch (Exception)
        {
            // 單輪健康檢查失敗（串流停止失敗、頻道已被移除）：等下一次 tick 再試。
        }
    }

    private async Task<bool> RestartAsync(ChannelSession session)
    {
        await session.Client.StopAsync();
        try
        {
            await session.Client.StartAsync();
            session.ResetDetection();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 重建全部監看工作階段（排程任務「重連攝影機」）：回傳實際重連成功的台數。
    /// </summary>
    /// <remarks>
    /// 串流不穩的攝影機跑幾天後 decoder 會進入「連著但不出畫」的狀態，健康檢查要等
    /// 逾時才會救；夜間保養排程讓操作員可以每天固定整牆重建一次。逐台走與健康檢查
    /// 完全相同的路徑（停→啟→清偵測窗口），不走 DisconnectAllAsync：
    /// 後者會重畫格子，凌晨三點的操作員不想看到牆面閃爍。
    /// <para>
    /// <b>健康的重連不得留下離線事件。</b>這裡是排程保養，不是故障：舊版對每一台都先
    /// <c>MarkOffline</c> 再 <c>MarkOnline</c>，於是每天凌晨三點整牆都會被記成「斷線一次」，
    /// 事件中心與 QCC 的歷史裡全是沒有人真的遇到的斷線。只有重連真的失敗時才開窗；
    /// 成功的那台由接下來的 <c>StateChanged(Streaming)</c> 照常收斂（沒有開窗就是 no-op）。
    /// </para>
    /// </remarks>
    public async Task<int> RestartAllAsync()
    {
        var restarted = 0;
        foreach (var kv in _sessions)
        {
            var session = kv.Value;
            if (!session.IsMonitoring)
            {
                continue;
            }

            var info = _channels.Get(kv.Key);
            var cell = GetCell(kv.Key);
            if (await RestartAsync(session))
            {
                restarted++;
            }
            else
            {
                PublishEvent(cell, _offline.MarkOffline(kv.Key));
            }

            if (info is not null)
            {
                HealthRestart?.Invoke(this, (cell, info));
            }
        }

        return restarted;
    }

    private int GetCell(int channelId)
        => _cellByChannel.TryGetValue(channelId, out var cell) ? cell : -1;

    /// <summary>
    /// 該頻道目前的連線診斷（ffmpeg 最近輸出，已遮蔽帳密）；沒有工作階段時回傳空字串。
    /// </summary>
    /// <remarks>
    /// 操作員問「為什麼這台連不上」時，唯一可信的答案是 ffmpeg 自己說了什麼。
    /// 這條路徑不經事件，是因為診斷隨時在更新，而診斷視窗是按需開啟的。
    /// </remarks>
    public string Diagnostic(int channelId)
        => _sessions.TryGetValue(channelId, out var session) ? session.LastDiagnostic : string.Empty;

    /// <summary>該頻道最近一次重連的原因；沒有工作階段或尚未重連過時回傳 null。</summary>
    public string? ReconnectReason(int channelId)
        => _sessions.TryGetValue(channelId, out var session) ? session.ReconnectReason : null;

    /// <summary>取該頻道的工作階段（診斷顯示需要位址與最後畫面時間）；沒有時回傳 null。</summary>
    public ChannelSession? ChannelSessionFor(int channelId)
        => _sessions.TryGetValue(channelId, out var session) ? session : null;

    /// <summary>
    /// 套用某台「現場收音」開關的變更，立即生效（只重啟那一台的解碼連線）。
    /// </summary>
    /// <remarks>
    /// 設定中心改的是資料庫；監看牆的工作階段是建立當下把「要不要收音」寫進 ffmpeg 參數的。
    /// 不在這裡補一條路的話，操作員打勾之後必須重啟軟體圖示才會出現——而那個勾看起來
    /// 就像沒存到。頻道目前沒有工作階段（不在畫面上）時不用做事：下次建立自然帶新值。
    /// </remarks>
    public async Task ApplyListenSettingAsync(int channelId, bool enabled)
    {
        if (_disposed || !_sessions.TryGetValue(channelId, out var session))
        {
            return;
        }

        await session.SetListenEnabledAsync(enabled).ConfigureAwait(false);
    }

    private async Task TeardownAsync(ChannelSession session)
    {
        await session.StopAsync();
        _sessions.TryRemove(session.ChannelId, out _);
        _cellByChannel.TryRemove(session.ChannelId, out _);
        session.Dispose();
    }

    /// <summary>
    /// 讓畫面上的格位與既有工作階段對齊：改派仍在顯示的、補上尚未連線的。
    /// </summary>
    /// <remarks>
    /// <b>刻意不拆除</b>不再顯示的頻道。看似該關省資源，但 <c>ChannelSession</c> 同時
    /// 持有該頻道的手動錄影行程，拆掉等於使用者切個版面就默默被斷錄；
    /// 對錄影系統來說這比多留幾條閒置串流嚴重得多。狀態仍會由健康檢查維持。
    /// </remarks>
    /// <returns>本次新建立的頻道數量。</returns>
    public async Task<int> ReconcileAsync(IReadOnlyList<ChannelInfo> channels, int startIndex, int count)
    {
        if (channels.Count == 0)
        {
            return 0;
        }

        var created = 0;
        var assigned = new HashSet<int>();
        // 與 ConnectAsync 同理：格數多於頻道數時不得以 % 循環回填，否則同一頻道會被
        // 指派到多個格位（1 台攝影機佔滿整個多分割）。
        for (var i = 0; i < count && i < channels.Count; i++)
        {
            var ch = channels[(startIndex + i) % channels.Count];
            assigned.Add(ch.Id);
            if (_sessions.TryGetValue(ch.Id, out var existing))
            {
                // 仍在顯示 → 只改格位，不重連。必須同時通知 UI：
                // 已在串流的 session 不會再發 StateChanged，UI 的 cell 對應會停在舊格。
                existing.Cell = i;
                _cellByChannel[ch.Id] = i;
                CellMappingChanged?.Invoke(this, (i, ch.Id));
                continue;
            }

            var session = CreateSession(ch, i);
            _sessions[ch.Id] = session;
            _cellByChannel[ch.Id] = i;
            CellMappingChanged?.Invoke(this, (i, ch.Id));
            created++;
            await session.StartMonitoringAsync();
        }

        // 未被本次佈局指派的既有工作階段，一律移出畫面格位（cell = -1）：單格展開時它可能仍
        // 佔著第 0 格，而該格已被新頻道接管，兩條串流會在同一格互相閃爍。刻意不拆除工作階段，
        // 錄影行程要繼續；只是不再往畫面上疊圖。
        //
        // 條件刻意不含「cell < count」：那個版本會放過「格位編號大於等於本次格數」的工作階段
        // （前一頁簽是 16 分割、這一頁簽 4 分割），它們繼續把影格送到畫面上不存在、日後卻會
        // 被別人接手的格位。未被指派就是不該送畫面，與這次有幾格無關。
        foreach (var kv in _sessions)
        {
            if (!assigned.Contains(kv.Key) && kv.Value.Cell >= 0)
            {
                kv.Value.Cell = -1;
                _cellByChannel.TryRemove(kv.Key, out _);
            }
        }

        await ApplyDisplayPolicyAsync(count);
        HasActiveSessions = _sessions.Values.Any(s => s.IsMonitoring);
        var period = HasActiveSessions ? 1_000 : Timeout.Infinite;
        _health.Change(period, period);
        return created;
    }

    /// <summary>
    /// 同步釋放所有連線。
    /// </summary>
    /// <remarks>
    /// 內部仍會離開呼叫端執行緒（見 <see cref="ChannelSession.Dispose"/>），所以即使從 UI
    /// 執行緒呼叫也不會死結；但關機流程請走 <see cref="DisposeAsync"/>，那條路完全不必阻塞。
    /// </remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _health.Dispose();
        _detection?.Dispose();
        foreach (var session in TakeSessions())
        {
            session.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 非同步釋放所有連線：關機流程用這條，每條連線各自等它的 ffmpeg 收尾，不佔用呼叫端執行緒。
    /// </summary>
    public async Task DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _health.Dispose();
        _detection?.Dispose();
        foreach (var session in TakeSessions())
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 取出並清空工作階段清單：先清空再釋放，收尾途中若有事件回呼走進來，
    /// 看到的是「沒有連線」而不是正在拆的實例。
    /// </summary>
    private List<ChannelSession> TakeSessions()
    {
        var list = _sessions.Values.ToList();
        _sessions.Clear();
        return list;
    }
}