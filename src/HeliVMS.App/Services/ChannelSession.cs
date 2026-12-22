using System.Diagnostics;
using System.IO;
using HeliVMS.Alarms;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using StreamKind = HeliVMS.Storage.StreamKind;

namespace HeliVMS.App.Services;

/// <summary>單一頻道之生命週期封裝：監看連線（RtspClient）＋選用錄影（SegmentRecorder）＋運動偵測與健康訊息。</summary>
public sealed class ChannelSession : IDisposable
{
    private readonly SqliteStore _store;
    private readonly string _recordingsRoot;
    private readonly LicenseService _license;
    private MotionEventEngine? _motion;
    private AiEventEngine? _ai;
    private TamperEventEngine? _tamper;
    private readonly Stopwatch _motionClock = new();
    private long _lastMotionMs;
    private long _lastTamperMs;
    private ISegmentRecorder? _recorder;
    private bool _disposed;

    /// <summary>常駐次流以外的選用主流連線（單畫面才建立）。</summary>
    private RtspClient? _mainClient;

    /// <summary>現場收音的接收器（null＝這台沒有開啟收音）。</summary>
    private AudioStreamReceiver? _audioReceiver;

    /// <summary>現場收音的取樣率（跟播放裝置一致；建立時由呼叫端探測後傳入）。</summary>
    private readonly int _audioSampleRate;

    /// <summary>現場收音的接收器；null＝這台沒有開啟收音（監看牆不顯示喇叭圖示）。</summary>
    public AudioStreamReceiver? AudioReceiver => _audioReceiver;

    /// <summary>這台是否已武裝收音（ffmpeg 參數帶音訊輸出）。</summary>
    public bool IsListenEnabled => _audioReceiver is not null;

    /// <summary>目前顯示來源是否量到音訊軌（null＝還沒探測到）。</summary>
    /// <remarks>
    /// 「有開收音但這台根本沒有麥克風」要靠這個值才顯示得出來；沒有它，操作員只會看到
    /// 按了喇叭卻沒聲音，而日誌一片乾淨。
    /// </remarks>
    public bool? SourceHasAudio => EffectiveClient.SourceHasAudio;

    /// <summary>解析後的主流顯示位址（已嵌設備憑證）。</summary>
    private readonly string _mainUrl;

    /// <summary>主／次流位址是否真的不同；相同時不需為「升級畫質」多拉一條連線。</summary>
    private readonly bool _hasMainStream;

    /// <summary>目前是否要求顯示主流（次流仍常駐）。</summary>
    private bool _wantMain;

    /// <summary>主流是否已出畫；未出畫前顯示來源仍為次流。</summary>
    private bool _mainReady;

    /// <summary>目前佈局的解碼預算（見 <see cref="LiveWallBudget"/>）；主流建立時要沿用同一組。</summary>
    private int _budgetDecodeWidth;

    /// <summary>
    /// 常駐次流的解碼寬度預算。只在多分割（<c>SetLiveBudgetAsync</c> 的
    /// <c>subFollowsBudget</c>）時跟著佈局走：單畫面時畫面是主流，次流留著原寬度，
    /// 展開／收回才不會為一條沒人看的連線重開 ffmpeg（每格閃「連線中」）。
    /// </summary>
    private int _subDecodeWidth;
    private double _budgetMaxFramesPerSecond = LiveWallBudget.DefaultMaxFramesPerSecond;

    public ChannelSession(int channelId, string name, string mainDisplayUrl, string subDisplayUrl, SqliteStore store, string recordingsRoot, string snapshotsRoot, bool motionEnabled, IDetectionEngine? detection, bool tamperEnabled = false, LicenseService? license = null, bool listenEnabled = false, int audioSampleRate = AudioStreamReceiver.DefaultSampleRate, double motionSensitivity = 0.5, string? motionMask = null)
    {
        ChannelId = channelId;
        Name = name;
        _mainUrl = mainDisplayUrl;
        _hasMainStream = !string.Equals(mainDisplayUrl, subDisplayUrl, StringComparison.Ordinal);
        RecordingUrl = mainDisplayUrl;
        _store = store;
        _recordingsRoot = recordingsRoot;
        _license = license ?? new LicenseService(store);

        // 次流常駐：多分割直接取用；切到單畫面時，主流尚未出畫前也先用次流頂著，
        // 故切換佈局不會出現「連線中」，也不會黑畫面。
        Client = new RtspClient(subDisplayUrl, hwAccel: ReadHwAccel())
        {
            MaxFramesPerSecond = 15,
            MaxDelayMs = ReadMaxDelayMs(),
        };
        AttachStateLog(Client);
        AttachSubClient(Client);

        // 現場收音的取樣率跟著播放裝置（呼叫端探測後傳入），之後開關收音沿用同一個值。
        _audioSampleRate = audioSampleRate;
        if (listenEnabled)
        {
            ArmAudio();
        }

        if (motionEnabled)
        {
            // §41：靈敏度與偵測區域遮罩都從頻道設定帶進來（先前只存不用，改了等於沒改）。
            _motion = new MotionEventEngine(
                channelId,
                new AlarmEventRepository(_store),
                snapshotsRoot,
                motionSensitivity,
                motionMask: HeliVMS.Shared.MotionMask.Parse(motionMask));
            _motion.EventInserted += (_, r) => EventInserted?.Invoke(this, r);
            _motion.MotionSignal += (_, ratio) => MotionSignal?.Invoke(this, ratio);
            _motion.MotionEnded += (_, _) => MotionEnded?.Invoke(this, EventArgs.Empty);
            if (detection is not null)
            {
                _ai = new AiEventEngine(channelId, new AlarmEventRepository(_store), snapshotsRoot, detection);
                _ai.EventInserted += (_, r) => EventInserted?.Invoke(this, r);
                _ai.DetectionsReady += (_, d) =>
                {
                    LastAiUtc = d.SnapshotUtc;
                    AiDetections?.Invoke(this, d);
                };
            }
        }

        if (tamperEnabled)
        {
            _tamper = new TamperEventEngine(channelId, new AlarmEventRepository(_store), snapshotsRoot);
            _tamper.EventInserted += (_, r) => EventInserted?.Invoke(this, r);
        }

        _motionClock.Start();
    }

    public int ChannelId { get; }

    /// <summary>
    /// 此工作階段目前對應的監看格。佈局切換時可原地改派（<see cref="ChannelManager.ReconcileAsync"/>），
    /// 不必拆掉 RTSP 連線與 ffmpeg 行程——這是 F11 展開不再全黑數十秒的關鍵。
    /// </summary>
    public int Cell { get; internal set; }

    public string Name { get; }

    /// <summary>目前實際顯示的 RTSP 位址（主流已接手時為主流，否則為常駐次流）。</summary>
    public string Url => EffectiveClient.RtspUrl;

    /// <summary>綁收音埠並寫進現有連線的參數（ffmpeg 下一輪啟動才會真的帶上）。</summary>
    private void ArmAudio()
    {
        _audioReceiver = new AudioStreamReceiver(_audioSampleRate);
        Client.AudioPort = _audioReceiver.Port;
        Client.AudioSampleRate = _audioSampleRate;
    }

    /// <summary>
    /// 開／關這台的現場收音，立即生效（不必重啟軟體、也不影響其他頻道）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 為什麼要重啟這台的解碼連線：ffmpeg 的參數（含要不要掛音訊輸出）在行程啟動時寫定，
    /// 事後改欄位不會影響還在跑的行程。只重啟<b>這一台</b>，代價是那格畫面閃一下（與正常
    /// 重連相同）；全部重建則是每台都斷一次，設定一個勾不值得。
    /// </para>
    /// <para>
    /// 關閉時先重啟（殺掉還在送音訊的行程）再拆接收器：接收器先拆的話，ffmpeg 會對著
    /// 一個已關閉的埠送封包。呼叫端必須先把正在播的聲音停掉，否則讀取端會撞上
    /// <see cref="ObjectDisposedException"/>。
    /// </para>
    /// </remarks>
    public async Task SetListenEnabledAsync(bool enabled)
    {
        if (enabled == (_audioReceiver is not null))
        {
            return;
        }

        if (!enabled)
        {
            _audioReceiver = null;
            Client.AudioPort = 0;
            if (_mainClient is not null)
            {
                _mainClient.AudioPort = 0;
            }
        }
        else
        {
            ArmAudio();
        }

        await Client.RestartAsync().ConfigureAwait(false);
        if (_mainClient is not null)
        {
            await _mainClient.RestartAsync().ConfigureAwait(false);
        }
    }

    /// <summary>錄影用 RTSP 位址（固定主流，不隨顯示切流改變）。</summary>
    public string RecordingUrl { get; } = string.Empty;

    public RtspClient Client { get; private set; }

    public bool IsMonitoring { get; private set; }

    public bool IsRecording => _recorder is { IsRecording: true };

    /// <summary>最後收到畫面之時間（健康監控用）。</summary>
    public DateTime LastFrameUtc { get; private set; } = DateTime.MinValue;

    /// <summary>最近一張送出的影格（事件規則截圖用）；尚未出畫前為 null。</summary>
    /// <remarks>只換參考、不複製像素：解碼執行緒寫、其他執行緒讀，故為 volatile。</remarks>
    private volatile VideoFrame? _lastFrame;

    public VideoFrame? LastFrame => _lastFrame;

    /// <summary>
    /// 最近一次重連的原因（null 表示尚未重連過）。
    /// </summary>
    /// <remarks>
    /// 原本 <see cref="RtspClient.Reconnecting"/> 帶著 <see cref="Exception"/> 事件上來卻被
    /// 直接丟棄，只轉成 <c>Reconnecting</c> 狀態。操作員看到的就是一個不動的「重連中…」，
    /// 無從判斷是 401、逾時還是位址寫錯——而這三種的處置完全不同。診斷字串必須留著。
    /// </remarks>
    public string? ReconnectReason { get; private set; }

    /// <summary>
    /// ffmpeg 最近的輸出（已遮蔽帳密），用來回答「為何這個頻道連不上」。
    /// </summary>
    /// <remarks>
    /// <see cref="RtspClient.LastDiagnostic"/> 的文件註解就寫著「供 UI 診斷顯示」，
    /// 但從來沒有任何 UI 讀過它——資訊已經算好了卻沒人看。
    /// </remarks>
    public string LastDiagnostic => EffectiveClient.LastDiagnostic;

    /// <summary>
    /// 本機解碼管線積了多少影格（＝畫面會不會愈拖愈舊）；讀不到回報時為 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 操作員回報「畫面延遲」時要分辨兩件事：影像離現場多遠（攝影機 ＋ 網路 ＋ 解碼緩衝，
    /// 本機量不到——ffmpeg 會把輸出時間歸零）與本機有沒有落後（這一項，可以修）。
    /// 後者持續變大才是這台機器的問題。
    /// </remarks>
    public TimeSpan? StreamBacklog => EffectiveClient.CurrentStreamBacklog;

    /// <summary>解碼診斷快照（累計計數＋最近影格尺寸）。</summary>
    /// <remarks>
    /// 刻意是<em>方法</em>而不是屬性：桌面端的契約測試以原始碼掃描（<c>SourceContract.BodyOf</c>）
    /// 確認接線，而它只認得方法簽章——屬性會被讀成空字串，守衛形同不存在。
    /// </remarks>
    public DecodeSnapshot GetDecodeSnapshot()
        => new(
            EffectiveClient.FramesRead,
            EffectiveClient.FramesEmitted,
            EffectiveClient.FramesDropped,
            EffectiveClient.FrameSize.Width,
            EffectiveClient.FrameSize.Height,
            EffectiveClient.MaxFramesPerSecond,
            EffectiveClient.HwAccelInUse,
            EffectiveClient.SourceSize.Width,
            EffectiveClient.SourceSize.Height);

    /// <summary>已讀／已送出／因顯示上限丟棄的影格數、最近一次的影格尺寸，與生效中的顯示上限。</summary>
    /// <remarks>
    /// <see cref="Cap"/> 也要一起回報：上限沒生效（例如被某條路徑改成 0）時，日誌上只會看到
    /// 「讀 30/s、丟 0/s」這種自相矛盾的數字，而那個矛盾正是唯一的線索。
    /// <see cref="HwAccel"/> 是「這一輪實際生效的加速方式」（<c>null</c>＝軟解），不是設定值：
    /// <c>auto</c> 會被解析成明確的方法名、原生尺寸時刻意不啟用、失敗冷卻期內也會退回軟解。
    /// 少了這一欄，現場「明明設了硬解卻還是吃滿 CPU」只能靠猜。
    /// <see cref="SourceWidth"/>／<see cref="SourceHeight"/> 是探測到的來源尺寸（0＝還沒探測到），
    /// 與 <see cref="Width"/>／<see cref="Height"/>（解碼後）不同就代表這一格被縮過——沒有它，
    /// 「子碼流解析度是多少」只能對每支攝影機重跑 ffprobe 才知道。
    /// </remarks>
    public readonly record struct DecodeSnapshot(
        long Read,
        long Emitted,
        long Dropped,
        int Width,
        int Height,
        double Cap,
        string? HwAccel = null,
        int SourceWidth = 0,
        int SourceHeight = 0);

    public event EventHandler<VideoFrame>? FrameArrived;

    public event EventHandler<RtspState>? StateChanged;

    /// <summary>最近一次被授權閘門拒絕的原因（null 表示未被拒絕過）。</summary>
    public string? RecordingBlockedReason { get; private set; }

    /// <summary>該頻道事件已寫入 alarm_events（通知中心訂閱用）。</summary>
    public event EventHandler<AlarmEventRecord>? EventInserted;

    /// <summary>運動觸發（rising edge），參數為當下變動比例；在解碼執行緒引發。</summary>
    public event EventHandler<double>? MotionSignal;

    /// <summary>運動窗口關閉（事件規則 DO 跟隨模式用）。</summary>
    public event EventHandler? MotionEnded;

    /// <summary>新增錄影被授權閘門拒絕（UI 以此提示使用者）。</summary>
    public event EventHandler<RecordingGateResult>? RecordingBlocked;

    /// <summary>本工作階段自己的錄影機（牆上手動錄影）連續錄不成。</summary>
    /// <remarks>
    /// 排程錄影有 <c>RecordingScheduler</c> 的同一組事件，但牆上手動錄影是由這裡持有的
    /// <c>SegmentRecorder</c> 跑的。少了這條轉發，手動錄影失敗在畫面上完全看不出來：
    /// REC 徽章亮著、磁碟上沒有檔案，而狀態列寫著一切正常。
    /// </remarks>
    public event EventHandler<RecordingStallInfo>? RecordingStalled;

    /// <summary>本工作階段的錄影停滯已解除（成功錄回一段，或該錄影機已停止）。</summary>
    public event EventHandler<int>? RecordingResumed;

    /// <summary>該頻道每幀完整 AI 偵測（即時監看疊加用）。</summary>
    public event EventHandler<DetectionsFrame>? AiDetections;

    /// <summary>最近一次 AI 推理結果時間（null 表示尚未有）。</summary>
    public DateTime? LastAiUtc { get; private set; }

    /// <summary>M14：套用 AI 每格策略（啟用與否＋取樣間隔 ms）；停用時清窗捨棄待決幀。</summary>
    public void ConfigureAi(bool enabled, int sampleIntervalMs)
    {
        if (_ai is null)
        {
            return;
        }

        _ai.MinSampleIntervalMs = sampleIntervalMs;
        var wasEnabled = _ai.Enabled;
        _ai.Enabled = enabled;

        // 開啟 AI 的頻道不縮小解碼（見 LiveWallBudget.ForDetection）：這裡重算一次，
        // 否則操作員在設定頁勾了 AI 之後，要等下一次切換佈局才生效——同一台攝影機的
        // 偵測精度會取決於「先勾 AI 還是先切版面」，這種不一致沒有人查得出來。
        if (wasEnabled != enabled && IsMonitoring)
        {
            _ = ReapplyDecodeWidthAsync();
        }
    }

    /// <summary>
    /// 依「AI 是否啟用」把目前的預算換算成真正要交給解碼端的寬度。
    /// </summary>
    /// <remarks>
    /// 只有 AI 需要原生解析度；運動／遮蔽偵測都先抽樣成 16×16 亮度格，不受影響。
    /// 沒有 AI 引擎的頻道（<c>_ai</c> 為 null）永遠不可能啟用偵測，所以維持縮小解碼。
    /// </remarks>
    private int EffectiveDecodeWidth(int requestedWidth)
        => LiveWallBudget.ApplyDetectionRule(
            new LiveWallBudget.Window(Math.Max(0, requestedWidth), _budgetMaxFramesPerSecond),
            _ai is { Enabled: true }).DecodeWidth;

    /// <summary>重新套用目前的解碼寬度（AI 開關變動時用）；背景執行，失敗只記錄。</summary>
    private async Task ReapplyDecodeWidthAsync()
    {
        try
        {
            await ApplyDecodeWidthAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            HeliVMS.Shared.BoundedFileLog.Append(
                Path.Combine(Path.GetTempPath(), "helivms-live.log"),
                $"{DateTime.UtcNow:O} 頻道 {Name} 重新套用解碼寬度失敗：{ex.GetType().Name}: {ex.Message}\n",
                512 * 1024);
        }
    }

    /// <summary>把目前的預算（換算過 AI 例外）送給次流與主流：次流用它的多分割寬度，
    /// 主流用目前的預算（單畫面時是 Native）。</summary>
    private async Task ApplyDecodeWidthAsync()
    {
        var width = EffectiveDecodeWidth(_budgetDecodeWidth);
        var subWidth = EffectiveDecodeWidth(_subDecodeWidth);

        await Client.SetDecodeWidthAsync(subWidth).ConfigureAwait(false);

        // 主流可能在上一行之後才被建立（EnsureMainAsync），所以再取一次而不是沿用區域變數。
        if (_mainClient is { } main)
        {
            await main.SetDecodeWidthAsync(width).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 套用目前佈局的解碼預算（<see cref="LiveWallBudget"/>）：多分割時在解碼端就縮到
    /// 顯示需要的寬度，並依格數降低更新率。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 主流永遠跟著預算（單畫面時它就是畫面）。常駐次流只在多分割（<paramref name="subFollowsBudget"/>
    /// ＝true）跟著走：單畫面時畫面是主流、<b>沒有人在看次流</b>，把 Native 預算推給它等於
    /// 為一條沒人看的連線重開 ffmpeg——展開／收回各閃一次「連線中」，還會把
    /// 「重開時同一格先斷後連」的空窗放大成整面牆的（切回多分割時全部格位都要重開回來）。
    /// 次流留著原寬度，收回時寬度本來就一樣，一次重開都不需要。
    /// </para>
    /// <para>
    /// 縮放寬度沒有真的改變時 <see cref="RtspClient.SetDecodeWidthAsync"/> 不會重開行程。
    /// 這裡刻意不碰錄影：錄影走的是獨立的主流 <c>SegmentRecorder</c>，不受顯示預算影響。
    /// </para>
    /// </remarks>
    public async Task SetLiveBudgetAsync(int decodeWidth, double maxFramesPerSecond, bool subFollowsBudget = true)
    {
        var width = Math.Max(0, decodeWidth);
        var fps = Math.Max(0, maxFramesPerSecond);

        _budgetDecodeWidth = width;
        _budgetMaxFramesPerSecond = fps;
        if (subFollowsBudget)
        {
            _subDecodeWidth = width;
        }

        Client.MaxFramesPerSecond = fps;
        if (_mainClient is { } mainClient)
        {
            mainClient.MaxFramesPerSecond = fps;
        }

        await ApplyDecodeWidthAsync().ConfigureAwait(false);
    }

    public async Task StartMonitoringAsync()
    {
        if (IsMonitoring || _disposed)
        {
            return;
        }

        await Client.StartAsync();
        IsMonitoring = true;

        // 若在開始監看前就被指派為單畫面，這裡補上主流連線（次流已在跑）。
        await EnsureMainAsync();
    }

    /// <summary>
    /// 把「換手」診斷接到 <c>%TEMP%\helivms-live.log</c>：每 5 秒的牆面取樣抓不到一兩秒的
    /// 「連線中」閃動，而切分割會不會閃正好取決於換手是靜默的還是照實發布的。
    /// </summary>
    private void AttachStateLog(RtspClient client)
    {
        client.StateLogPath = Path.Combine(Path.GetTempPath(), "helivms-live.log");
        client.Tag = $"ch{ChannelId}";
    }

    /// <summary>接上次流連線事件。次流常駐，是唯一對外發布 <see cref="StateChanged"/> 的來源，
    /// 這樣單畫面為升級畫質而建立的主流，其暫時的 Connecting／Reconnecting 就不會讓 UI 閃「連線中」。</summary>
    private void AttachSubClient(RtspClient client)
    {
        client.FrameDecoded += OnSubFrame;
        client.StateChanged += (_, s) => StateChanged?.Invoke(this, s);
        client.Reconnecting += (_, ex) =>
        {
            ReconnectReason = Summarize(ex);
            StateChanged?.Invoke(this, RtspState.Reconnecting);
        };
    }

    /// <summary>
    /// 接上主流連線事件。主流只負責在單畫面時升級畫質：尚未出畫或失效時靜默退回次流，
    /// 不發布狀態、不影響 UI；<see cref="_mainReady"/> 是顯示來源是否交付給主流的唯一開關。
    /// </summary>
    private void AttachMainClient(RtspClient client)
    {
        client.FrameDecoded += OnMainFrame;
        client.StateChanged += (_, s) =>
        {
            if (s != RtspState.Streaming)
            {
                _mainReady = false;
            }
        };
        client.Reconnecting += (_, _) => _mainReady = false;
    }

    /// <summary>
    /// 把連線失敗的例外壓成一句可顯示的原因。
    /// </summary>
    /// <remarks>
    /// 直接顯示例外訊息會把 ffmpeg 整段 stderr 丟進格內文字，那會讓版面爆掉；
    /// 但只顯示「重連中」又等於什麼都沒說。取第一行非空訊息並限長，兩者之間取平衡。
    /// </remarks>
    private static string Summarize(Exception? ex)
    {
        if (ex is null)
        {
            return Localizer.T("Main.ConnectionLost");
        }

        var text = ex.Message.Trim();
        if (text.Length == 0)
        {
            text = ex.GetType().Name;
        }

        var newline = text.IndexOfAny(['\r', '\n']);
        if (newline >= 0)
        {
            text = text[..newline];
        }

        return text.Length <= 120 ? text : text[..120] + "…";
    }

    /// <summary>
    /// 讀取監看硬體解碼設定（<c>decode.hwaccel</c>，§3.3 D4：opt-in）。每次建立/切換顯示連線時重讀，
    /// 讓操作員改設定後切流即生效、免重啟；未設定時為 <c>null</c>（純軟解，與既有行為一致）。
    /// </summary>
    private string? ReadHwAccel() => new SettingsRepository(_store).Get("decode.hwaccel");

    /// <summary>
    /// 解封裝器最大延遲（毫秒，§31；<c>decode.live_max_delay_ms</c>，未設定／讀不懂＝0＝不帶選項）。
    /// </summary>
    /// <remarks>
    /// 對應 QCV8001 的「緩衝長度」；與 <see cref="ReadHwAccel"/> 一樣每次建立／切換顯示連線時重讀，
    /// 所以設定中心改完切一次佈局或重新連線就生效。
    /// </remarks>
    private int ReadMaxDelayMs()
    {
        var raw = new SettingsRepository(_store).Get("decode.live_max_delay_ms");
        return int.TryParse(
                   raw?.Trim(),
                   System.Globalization.NumberStyles.Integer,
                   System.Globalization.CultureInfo.InvariantCulture,
                   out var ms)
               && ms > 0
            ? ms
            : 0;
    }

    /// <summary>
    /// 切換顯示碼流（<see cref="StreamKind.Main"/>＝高清單畫面，<see cref="StreamKind.Sub"/>＝多分割）。
    /// 次流永遠常駐，切換只是決定要不要「加開」一條主流：主流連上並出畫前，畫面仍由次流供應，
    /// 故切換佈局不會閃「連線中」或黑畫面；切回次流時關閉主流以省資源。
    /// 錄影（<see cref="RecordingUrl"/>，固定主流）不受影響。
    /// </summary>
    public async Task SwitchDisplayStreamAsync(StreamKind kind)
    {
        var wantMain = kind == StreamKind.Main && _hasMainStream;
        if (_wantMain == wantMain)
        {
            return;
        }

        _wantMain = wantMain;
        if (wantMain)
        {
            await EnsureMainAsync();
        }
        else
        {
            await StopMainAsync();
        }
    }

    /// <summary>目前實際顯示的連線：主流已接手時為主流，否則為常駐次流。</summary>
    private RtspClient EffectiveClient =>
        _wantMain && _mainReady && _mainClient is not null ? _mainClient : Client;

    /// <summary>必要時建立並啟動主流顯示連線（次流已在跑；等首幀抵達才接手顯示）。</summary>
    private async Task EnsureMainAsync()
    {
        if (_disposed || !IsMonitoring || !_wantMain || !_hasMainStream || _mainClient is not null)
        {
            return;
        }

        var main = new RtspClient(_mainUrl, hwAccel: ReadHwAccel())
        {
            MaxFramesPerSecond = _budgetMaxFramesPerSecond,
            MaxDelayMs = ReadMaxDelayMs(),
        };
        AttachStateLog(main);
        AttachMainClient(main);

        // 主流可能在多分割時被手動切上來（切流視窗），所以要套用目前的解碼預算；
        // 否則同一格在自動政策下是 480 寬、手動切一次就變回 1920——成本無聲地回來。
        await main.SetDecodeWidthAsync(EffectiveDecodeWidth(_budgetDecodeWidth)).ConfigureAwait(false);

        // 主流幾乎一定有音訊軌（次碼流常常沒有），所以單畫面時的收音走這一條。
        if (_audioReceiver is { } receiver)
        {
            main.AudioPort = receiver.Port;
            main.AudioSampleRate = receiver.SampleRate;
        }

        _mainClient = main;
        _mainReady = false;
        await main.StartAsync();
    }

    /// <summary>關閉主流顯示連線；顯示來源即刻退回常駐次流（次流從未中斷）。</summary>
    private async Task StopMainAsync()
    {
        var main = _mainClient;
        if (main is null)
        {
            return;
        }

        _mainClient = null;
        _mainReady = false;
        await main.StopAsync();
        await main.DisposeAsync();
    }

    /// <summary>
    /// 開啟／關閉本頻道錄影。
    /// </summary>
    /// <returns>
    /// 被授權閘門拒絕時回傳阻擋結果（UI 據此提示）；其餘情況回傳 null。
    /// 停止錄影與已在錄影中的情況永不回傳阻擋結果——授權失效不中斷既有錄影。
    /// </returns>
    public async Task<RecordingGateResult?> SetRecordingAsync(bool recording)
    {
        if (recording && _recorder is null)
        {
            // 授權閘門（§19.4）：到期／時鐘回流／未匯入授權／超出通道上限皆拒絕新增錄影。
            // 既有錄影不受影響（不停止、不刪除）——不可勒索客戶。
            //
            // 來源先存成變數再開閘門：RecordingGateContractTests 要求每個開錄點
            // 在問閘門之前就把來源備好，這樣「有帶來源」是可以結構上確認的，
            // 而不是靠人工檢查引數裡剛好有沒有字樣。
            var source = RecordingGateSources.Manual;
            var gate = _license.CheckRecording(ChannelId, DateTime.UtcNow, source);
            if (!gate.Allowed)
            {
                RecordingBlockedReason = gate.Reason;
                RecordingBlocked?.Invoke(this, gate);
                return gate;
            }

            // 磁碟滿閘門（§11.1）：與授權閘門同一條規則——**每一個開錄點都要問**。
            // 排程路徑（全時／排程／事件）早就問了（RecordingScheduler 的 _diskFull 來自
            // DiskPressureCoordinator.ShouldStopNewRecording），手動錄影卻沒有；在滿碟上手動開錄的
            // 症狀是 REC 徽章亮著、每一段都失敗（IsRecording 只看迴圈有沒有結束），
            // 只有一筆 recording.stalled 稽核，而操作員看到的卻是「正在錄影」。
            if (DiskPressureCoordinator.ShouldStopNewRecording(_store, _recordingsRoot))
            {
                var diskBlocked = new RecordingGateResult(
                    Allowed: false,
                    Decision: LicenseDecision.Valid,
                    MaxCameras: 0,
                    Reason: Localizer.T("Main.RecordingBlockedDiskFull"),
                    ChannelId: ChannelId,
                    DiskFull: true);

                RecordingBlockedReason = diskBlocked.Reason;
                RecordingBlocked?.Invoke(this, diskBlocked);
                return diskBlocked;
            }

            RecordingBlockedReason = null;
            var recorderRepository = new SegmentRepository(_store);
            var rootSelector = RecordingStorage.CreateRootSelector(_store, _recordingsRoot);
            // 與排程錄影同一套資料夾命名（M311）：監看牆手動錄影若走舊制 ch{id}，
            // 同一台攝影機會在磁碟上留下兩個不同名稱的目錄。
            var folderNameFor = new Func<int, string?>(id => RecordingFolderNaming.ResolveFor(_store, id));

            // 換段方式可選（recording.continuous_segments，預設關）：
            // 舊路徑每段重開 ffmpeg＝換段重連 RTSP（實測每五分鐘 13–21 秒沒有內容）；
            // 新路徑一條連線＋segment muxer，換段不重連，整點才重開一次。
            var rtspTransport = RecordingSegmentPolicy.ReadRtspTransport(_store);
            ISegmentRecorder recorder = RecordingSegmentPolicy.ReadContinuous(_store)
                ? new ContinuousSegmentRecorder(
                    recorderRepository, rootSelector: rootSelector, folderNameFor: folderNameFor,
                    rtspTransport: rtspTransport)
                : new SegmentRecorder(
                    recorderRepository, rootSelector: rootSelector, folderNameFor: folderNameFor);

            // 訂閱要在 StartAsync 之前：錄影機一開就可能失敗，訂閱晚一步就漏掉第一次停滯。
            recorder.RecordingStalled += (_, stall) => RecordingStalled?.Invoke(this, stall);
            recorder.RecordingResumed += (_, id) => RecordingResumed?.Invoke(this, id);
            await recorder.StartAsync(ChannelId, RecordingUrl, _recordingsRoot, "main", segmentSeconds: RecordingSegmentPolicy.Read(_store));
            _recorder = recorder;
        }
        else if (!recording && _recorder is not null)
        {
            var recorder = _recorder;
            _recorder = null;
            await recorder.StopAsync();
        }

        return null;
    }

    /// <summary>
    /// 把這個頻道正在錄的那一段收檔，讓回放看得到最新畫面。
    /// </summary>
    /// <returns>這一段已成為可回放的 final 時為 true；沒在錄或收檔逾時為 false。</returns>
    /// <remarks>
    /// 監看牆的錄影與排程錄影是兩條獨立的路徑（排程會跳過已被監看畫面錄影的頻道），
    /// 回放前兩邊都要問過，否則「剛才有錄、回放卻沒有」會隨操作員從哪個入口看而不同。
    /// </remarks>
    public Task<bool> CutRecordingAsync(TimeSpan timeout)
        => _recorder is { } recorder ? recorder.CutAsync(timeout) : Task.FromResult(false);

    public async Task StopAsync()
    {
        await SetRecordingAsync(recording: false);
        _motion?.Flush();
        _ai?.Flush();
        _tamper?.Flush();
        await StopMainAsync();
        if (IsMonitoring)
        {
            await Client.StopAsync();
            IsMonitoring = false;
        }
    }

    /// <summary>健康重連後清除偵測窗口，避免殘留假事件。</summary>
    public void ResetDetection()
    {
        _motion?.Reset();
        _ai?.Reset();
        _tamper?.Reset();
    }

    /// <summary>次流影格：只要目前顯示來源仍是次流（含主流尚未出畫的過渡期）就對外輸出。</summary>
    private void OnSubFrame(object? sender, VideoFrame frame)
    {
        if (ReferenceEquals(EffectiveClient, Client))
        {
            EmitFrame(frame);
        }
    }

    /// <summary>主流影格：標記已出畫並接手顯示。主流失效時退回次流（由 <see cref="AttachMainClient"/> 清除旗標）。</summary>
    private void OnMainFrame(object? sender, VideoFrame frame)
    {
        _mainReady = true;
        if (ReferenceEquals(EffectiveClient, _mainClient))
        {
            EmitFrame(frame);
        }
    }

    /// <summary>送出實際顯示的影格，並餵給偵測引擎（只有顯示中的來源會被處理，避免重複事件）。</summary>
    private void EmitFrame(VideoFrame frame)
    {
        LastFrameUtc = DateTime.UtcNow;
        _lastFrame = frame;
        FrameArrived?.Invoke(this, frame);

        // 運動偵測抽樣：約每 250ms 一幀（低解析度網格成本可忽略）
        if (_motion is not null && _motionClock.ElapsedMilliseconds - _lastMotionMs >= 250)
        {
            _lastMotionMs = _motionClock.ElapsedMilliseconds;
            _motion.OnFrame(frame);
        }

        // 遮蔽偵測抽樣：約每 250ms 一幀（引擎內部需連續 N 次才開窗）
        if (_tamper is not null && _motionClock.ElapsedMilliseconds - _lastTamperMs >= 250)
        {
            _lastTamperMs = _motionClock.ElapsedMilliseconds;
            _tamper.OnFrame(frame);
        }

        // AI 取樣（推理佇列，引擎內部節流 400ms）
        _ai?.OnFrame(frame);
    }

    public void Dispose()
    {
        if (!TryBeginDispose())
        {
            return;
        }

        // 絕對不要在呼叫端的執行緒上直接 GetResult()：DisposeAsync 內部要等 ffmpeg 收尾，
        // 續體若排回呼叫端所在的 WPF Dispatcher，而呼叫端正同步等這一行，就是永久死結。
        // 現場症狀：視窗關了，HeliVMS.exe 還在工作管理員裡，index.db 的 WAL 沒有 checkpoint。
        var work = Task.Run(DisposeCoreAsync);
        try
        {
            if (!work.Wait(SyncDisposeTimeout))
            {
                HeliVMS.Shared.BoundedFileLog.Append(
                    Path.Combine(Path.GetTempPath(), "helivms-shutdown.log"),
                    $"{DateTime.UtcNow:O} 頻道 {Name} 的連線收尾逾時（{SyncDisposeTimeout.TotalSeconds:0} 秒）。\n",
                    256 * 1024);
            }
        }
        catch (Exception)
        {
            // 收尾失敗不該往外丟：關機路徑上沒有任何人有辦法處理它，丟出去只會蓋住真正的原因。
            // 逾時與失敗都已經有日誌可查。
        }
    }

    /// <summary>
    /// 非同步釋放：關機流程走這條，收尾完全不需要佔用（也不需要等）UI 執行緒。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (TryBeginDispose())
        {
            await DisposeCoreAsync().ConfigureAwait(false);
        }
    }

    /// <summary>同步 Dispose 的等待上限；每條 RtspClient 自己再等 5 秒收 ffmpeg。</summary>
    private static readonly TimeSpan SyncDisposeTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// 標記已釋放並解除事件掛鉤；回傳 true 表示這次是「第一次」釋放。
    /// </summary>
    private bool TryBeginDispose()
    {
        if (_disposed)
        {
            return false;
        }

        _disposed = true;
        try
        {
            Client.FrameDecoded -= OnSubFrame;
        }
        catch (InvalidOperationException)
        {
            // 事件解除失敗時忽略
        }

        if (_mainClient is not null)
        {
            try
            {
                _mainClient.FrameDecoded -= OnMainFrame;
            }
            catch (InvalidOperationException)
            {
                // 事件解除失敗時忽略
            }
        }

        return true;
    }

    private async Task DisposeCoreAsync()
    {
        _motion?.Dispose();
        _ai?.Dispose();
        _tamper?.Dispose();
        if (_recorder is not null)
        {
            await _recorder.DisposeAsync().ConfigureAwait(false);
        }

        if (_mainClient is not null)
        {
            await _mainClient.DisposeAsync().ConfigureAwait(false);
        }

        await Client.DisposeAsync().ConfigureAwait(false);

        // 最後才關收音的埠：關掉後 ffmpeg 若仍在送，封包會被系統丟掉（無害），
        // 但反過來先關就沒辦法保證「埠在整個解碼行程生命週期內都在」。
        _audioReceiver?.Dispose();
        GC.SuppressFinalize(this);
    }
}