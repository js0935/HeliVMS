using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using HeliVMS.Media;
using HeliVMS.Qctek.Alarm;
using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App.Services;

/// <summary>
/// QCTek CMS 相容宿主（M2c）：以設定控制 NEMO 伺服器的啟停，讓 QCTek QCC（CMS）
/// 能把 HeliVMS 當成一台 NVR 管理（上線、版本／頻道數查詢、警報訂閱）。
/// </summary>
/// <remarks>
/// <para>
/// 兩種 listener：Web 埠上的多工器（<see cref="QctekPortMux"/>，只綁 loopback——QCC 與管理
/// 介面同機）與獨立埠的 <see cref="NemoServer"/>（綁所有介面，給在 CMS 端明確填了埠的遠端
/// 站台；兩者可以並存，見 <see cref="QctekPortPlanner"/>）。憑證政策<b>跟隨 HeliVMS 自己的
/// 登入驗證</b>：
/// <c>auth.enabled=1</c> 時走 <see cref="AuthService.Authenticate"/>（含鎖定與稽核）；
/// 未啟用驗證時不檢查密碼——與「本機未啟用驗證」的政策一致，但這代表同網段的人
/// 可以查頻道數、訂閱警報、看即時影像，設定頁的說明會提醒先啟用登入驗證。
/// 即時影像由 <see cref="QctekLiveStreamSource"/> 提供（每頻道一個 ffmpeg 行程，
/// CMS 要哪幾路才開哪幾路）。
/// </para>
/// <para>
/// 生命週期照 <see cref="WebHost"/>：MainWindow 建立後 <see cref="ApplySettings"/>，
/// 設定頁按「套用」再即時套用一次；收尾由 MainWindow 的收尾序列呼叫
/// <see cref="Dispose"/>（在執行緒池上，不碰 UI）。
/// </para>
/// </remarks>
public sealed class QctekCompatHost : IDisposable
{
    /// <summary>
    /// 預設的獨立埠：與 web.port（5080）錯開，避免與同機服務互撞。QCC 走的不是這個埠
    /// （它固定連 Web 埠），這裡只用於「CMS 端明確填了這個埠」的遠端站台。
    /// </summary>
    public const int DefaultPort = 5170;

    public const string EnabledKey = "qctek.compat.enabled";
    public const string PortKey = "qctek.compat.port";

    /// <summary>警報回報（M3b）：啟用、CMS 主機、CMS Alarm Service 埠。</summary>
    public const string AlarmEnabledKey = "qctek.alarm.enabled";

    public const string AlarmHostKey = "qctek.alarm.cms_host";
    public const string AlarmPortKey = "qctek.alarm.cms_port";
    /// <summary>VNC 能力回報：空/auto=偵測 TightVNC 埠監聽；1=強制回報可用；0=強制回報不可用。</summary>
    public const string VncEnabledKey = "qctek.vnc.enabled";

    private readonly DeviceContext _context;
    private NemoServer? _server;
    private QctekPortMux? _mux;
    private QctekAlarmClient? _alarmClient;
    private NetworkPortCoordinator? _coordinator;
    private bool _disposed;

    /// <summary>
    /// 診斷日誌的背景泵：NEMO 的回應時效是協定行為的一部分（QCC 的狀態機以 33ms
    /// 為週期，回應跨過一個週期它就在授權成功後立刻關線），而一條命令要寫三行日誌、
    /// 每行都是同步的開檔＋寫＋關（過防毒掃描，實測每次 5–30ms）——同步寫會把回應
    /// 拖過這個週期。改為有界佇列＋專用寫入執行緒：關鍵路徑只做入隊（滿了丟掉），
    /// 磁碟 I/O 全在背景。崩潰時最後幾行可能丟失，可接受（診斷日誌不是稽核）。
    /// </summary>
    private static readonly BlockingCollection<string> LogQueue = new(boundedCapacity: 1024);

    /// <summary>
    /// 缺檔 tmp 段只報一次：同一段會被 CATALOG／OPENSECOND 反覆查到，每次都寫會在
    /// 512 KB 的診斷日誌裡沖掉真正解釋失敗的 FRAM／命令行。上限防止長時間運轉累積
    /// 無限多的段 id（清掉後同一段可能再報一次，可接受）。
    /// </summary>
    private static readonly DiagnosticKeyGate<long> ReportedMissingTemporary = new(capacity: 512);

    static QctekCompatHost()
    {
        var path = Path.Combine(Path.GetTempPath(), "helivms-qctek.log");
        // 回放診斷獨立一份：alarm 重連每 ~7 秒一筆，幾個小時就把共用 512 KB 洗到只剩
        // 連線訊息，實測（2026-12-03 01:42）FRAM/SEEKFILE/OPENFILE 全部為 0 筆，
        // 隔夜無人值守時完全沒有證據可查。回放行另外寫一份，配額不被 alarm 吃掉。
        var playbackPath = Path.Combine(Path.GetTempPath(), "helivms-qctek-playback.log");
        var writer = new Thread(
            () =>
            {
                foreach (var line in LogQueue.GetConsumingEnumerable())
                {
                    BoundedFileLog.Append(path, line, maxBytes: 512 * 1024);
                    if (IsPlaybackDiagnostic(line))
                    {
                        BoundedFileLog.Append(playbackPath, line, maxBytes: 512 * 1024);
                    }
                }
            })
        {
            IsBackground = true,
            Name = "qctek-log",
        };
        writer.Start();
    }

    /// <summary>
    /// 只挑「遠端回放」相關的診斷行。用 ASCII 命令字／<c>PB </c> 前綴判斷，
    /// 不依賴中文訊息內容（編碼在 UTF-16/UTF-8 之間來回時會壞）。
    /// </summary>
    private static bool IsPlaybackDiagnostic(string line)
    {
        // writer 進來的行格式是 "HH:mm:ss.fff <message>"，訊息從第 13 字元開始。
        ReadOnlySpan<char> message = line.Length > 13 ? line.AsSpan(13) : line.AsSpan();
        return message.StartsWith("PB", StringComparison.Ordinal)
            || message.Contains("OPENFILE", StringComparison.Ordinal)
            || message.Contains("OPENSECOND", StringComparison.Ordinal)
            || message.Contains("SEEKFILE", StringComparison.Ordinal)
            || message.Contains("CLOSEFILE", StringComparison.Ordinal)
            || message.Contains("CATALOG", StringComparison.Ordinal)
            || message.Contains("GET_MONTH_DATE", StringComparison.Ordinal)
            || message.Contains("FRAM", StringComparison.Ordinal)
            || message.Contains("READFILE", StringComparison.Ordinal);
    }

    public QctekCompatHost(SqliteStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _context = new DeviceContext(store);
    }

    /// <summary>
    /// NEMO 應答是否執行中：獨立埠（<see cref="NemoServer"/>）或 Web 埠前置多工器
    /// （<see cref="QctekPortMux"/>）任一在跑都算。
    /// </summary>
    public bool IsRunning => _server is not null || _mux is not null;

    public void EnsureVncReadyAsync()
    {
        _ = Task.Run(() =>
        {
            try { TightVncProvisioner.EnsureReady(Diag); }
            catch (Exception ex) { Diag($"VNC provision failed: {ex.Message}"); }
        });
    }

    /// <summary>Web 埠多工器是否執行中（QCC 走這條路）。</summary>
    public bool IsMuxRunning => _mux is not null;

    /// <summary>
    /// 對外（CMS 連線）的埠：與 Web 共用時就是 Web 埠（QCC 走這一個），否則才是
    /// <see cref="PortKey"/> 指定的獨立埠。
    /// </summary>
    public int Port { get; private set; }

    /// <summary>警報回報是否執行中（M3b）。</summary>
    public bool IsAlarmReporting => _alarmClient is not null;

    /// <summary>警報回報的目標（<c>host:port</c>）；未執行時為 <c>null</c>。</summary>
    public string? AlarmTarget { get; private set; }

    /// <summary>最近一次啟動失敗的訊息；成功時為 <c>null</c>。</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// 由 <see cref="NetworkPortCoordinator"/> 接手啟停順序：Web 與相容服務搶同一個埠時，
    /// 誰先綁、誰先放會決定成敗。單獨使用本宿主（沒有協調者）時仍可運作，只是
    /// 「共用埠」不會成立。
    /// </summary>
    internal void AttachCoordinator(NetworkPortCoordinator coordinator) => _coordinator = coordinator;

    /// <summary>
    /// 依設定啟用或停用相容服務（NEMO 伺服器）與警報回報，回傳 NEMO 狀態訊息
    /// （設定頁直接顯示；警報狀態由 <see cref="IsAlarmReporting"/>／
    /// <see cref="AlarmTarget"/> 讀現況）。
    /// </summary>
    public string ApplySettings(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // 有協調者時一律走它：只套用相容服務會在多工器佔著公開埠時嘗試用
        // NemoServer 綁同一個埠（失敗），或反過來把 Web 鎖在臨時埠上。
        return _coordinator is not null
            ? _coordinator.Apply(settings).Qctek
            : ApplyLocal(
                settings,
                QctekPortPlanner.Standalone(settings.Get(EnabledKey) == "1", ReadPort(settings)),
                httpPort: 0);
    }

    /// <summary>
    /// 套用設定，並依呼叫端指定的順序決定 listener 的組態。
    /// </summary>
    /// <param name="settings">共用設定。</param>
    /// <param name="plan">
    /// 由 <see cref="QctekPortPlanner"/> 算出的計畫；共用時呼叫前 Web 服務必須已改聽
    /// <paramref name="httpPort"/>。
    /// </param>
    /// <param name="httpPort">內部 Kestrel 的實際埠（HTTP 轉發目標）。</param>
    public string ApplyLocal(SettingsRepository settings, QctekPortPlan plan, int httpPort)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // 這一行是「QCC 說連線中斷」時的第一個分流點：看得到計畫與多工器狀態，
        // 才分得清「沒開多工器」「多工器綁不上」「Web 沒讓出公開埠」三種完全不同的成因。
        Diag(
            $"套用相容服務：共用Web埠={plan.ShareWebPort} 公開埠={plan.PublicPort} " +
            $"獨立埠={plan.StandalonePort} 內部HTTP={httpPort} 目前多工器={_mux?.Port.ToString(CultureInfo.InvariantCulture) ?? "無"}");

        // 警報回報有獨立開關（M3b）：NEMO 伺服器的啟停不影響它，反之亦然。
        ApplyAlarmSettings(settings);

        if (!plan.Anything)
        {
            StopMux();
            Stop();
            return Localizer.T("Settings.QctekStopped");
        }

        // 「開放區域網路」的政策只有一份（WebBindPolicy）：多工器擁有公開埠時，遠端連不連得上
        // 取決於它綁哪個位址，所以這裡也必須問同一個決定，而不是自己看設定值。
        var allowLan = WebBindPolicy.Resolve(
            settings.Get(WebBindPolicy.AllowLanKey) == "1",
            settings.Get(WebBindPolicy.NoKeyKey)).AllowLan;

        LastError = null;
        try
        {
            if (plan.ShareWebPort)
            {
                // 公開埠要讓給多工器（Web 已在臨時埠上）；同一個埠上的 NemoServer 要收掉。
                StartMux(plan.PublicPort, httpPort, allowLan);
            }
            else
            {
                // 不共用：多工器必須先放掉公開埠，NemoServer 才綁得上。
                StopMux();
            }

            if (plan.StandalonePort > 0)
            {
                // 相容埠與 Web 埠不同：那是給「在 CMS 端明確填了這個埠」的遠端站台用的。
                // 兩個 listener 並存才不會「換了埠就讓另一邊斷線」。
                Start(plan.StandalonePort);
            }
            else if (plan.ShareWebPort)
            {
                Stop();
            }

            Port = plan.ShareWebPort ? plan.PublicPort : plan.StandalonePort;
            return string.Format(Localizer.T("Settings.QctekRunning"), Port);
        }
        catch (Exception ex)
        {
            // 埠被占用等啟動失敗：確保不留半啟動的伺服器（否則下次套用會洩漏一條 listener）。
            // 一定要寫進日誌：QCC 端只會說「連線中斷」，沒有這一行的話這裡是唯一的線索。
            Diag($"相容服務啟動失敗：{ex.GetType().Name} {ex.Message}");
            LastError = ex.Message;
            StopMux();
            Stop();
            return string.Format(Localizer.T("Settings.QctekStartFailed"), ex.Message);
        }
    }

    private static int ReadPort(SettingsRepository settings)
    {
        var raw = settings.Get(PortKey);
        return int.TryParse(raw, out var port) && port is > 0 and <= 65535 ? port : DefaultPort;
    }

    /// <summary>依設定啟停警報回報（M3b）。未啟用或未填妥目標時保持停用。</summary>
    private void ApplyAlarmSettings(SettingsRepository settings)
    {
        var enabled = settings.Get(AlarmEnabledKey) == "1";
        var host = settings.Get(AlarmHostKey)?.Trim() ?? string.Empty;
        var portRaw = settings.Get(AlarmPortKey);
        var port = int.TryParse(portRaw, out var parsed) && parsed is > 0 and <= 65535 ? parsed : 0;

        if (!enabled || host.Length == 0 || port == 0)
        {
            StopAlarm();
            return;
        }

        StartAlarm(host, port);
    }

    private void StartAlarm(string host, int port)
    {
        StopAlarm();
        var client = new QctekAlarmClient(new QctekAlarmOptions
        {
            CmsHost = host,
            CmsPort = port,
            // 連線識別由客戶端自行遞增（QCV8001 的 %d 是每條連線的計數）；
            // =%s 是裝置資訊字串——宣告 QCV8001 讓 CMS 走相容路徑（與 NEMO 伺服器一致）。
            Info = "QCV8001",
            // 回報側與 NEMO 側共用同一份診斷日誌：實測時「HELLO 有沒有送出去」
            // 與「QCC 有沒有連進來」都要在同一條時間線上對照。
            Log = Diag,
        });
        client.Start();
        _alarmClient = client;
        AlarmTarget = $"{host}:{port}";
    }

    /// <summary>
    /// 回報一筆事件到 CMS（M3c）。任何執行緒可呼叫；未啟用回報或未連線時
    /// 事件進佇列等待重連（佇列有上限，滿了丟最舊）。
    /// </summary>
    /// <param name="channelId">頻道 id（送作相機號——穩定且唯一）。</param>
    /// <param name="channelName">頻道名（送作事件名稱）。</param>
    /// <param name="eventType">事件類型（motion/offline/…；送作類型字串）。</param>
    /// <param name="startUtc">事件時刻（UTC；送出前轉本地時間）。</param>
    /// <param name="detail">事件詳細資料（送作描述；可空）。</param>
    public void ReportEvent(int channelId, string channelName, string eventType, DateTime startUtc, string? detail)
    {
        _alarmClient?.Report(new QctekAlarmEvent(
            CameraNumber: channelId,
            LocalTime: startUtc.ToLocalTime(),
            Name: channelName,
            Describe: detail ?? string.Empty,
            Priority: 0,
            EventType: eventType));
    }

    private void StopAlarm()
    {
        var client = _alarmClient;
        _alarmClient = null;
        AlarmTarget = null;
        if (client is null)
        {
            return;
        }

        try
        {
            client.StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // 停止失敗不讓設定套用或關閉流程卡住。
        }
    }

    private void Start(int port)
    {
        // 同一個埠就沿用；換埠一定要重開，否則設定頁顯示新埠、listener 還停在舊埠，
        // CMS 永遠連不上（而且沒有任何錯誤）。
        if (_server is { } running && running.Port == port)
        {
            return;
        }

        Stop();
        var server = new NemoServer(_context, IPAddress.Any, port, log: Diag);
        server.Start();
        _server = server;
        Port = port;
    }

    /// <summary>
    /// 啟動 Web 埠多工器（公開埠由它擁有，HTTP 轉給 <paramref name="httpPort"/>）。
    /// 參數沒變就不重開——重開會斷掉正在連線的 QCC，也會在公開埠上留下一小段空窗。
    /// </summary>
    private void StartMux(int publicPort, int httpPort, bool allowLan)
    {
        // 監聽位址是「這個公開埠要不要給區域網路用」的一部分：多工器擁有公開埠時，Kestrel 只綁
        // 系統指派的迴圈埠，遠端能不能連「完全」取決於這裡——設定頁勾了允許區域網路，卻只改
        // Kestrel 的 --urls，症狀是「設定說開了、辦公室還是連不上」，而日誌只寫多工器啟動成功。
        var address = allowLan ? IPAddress.Any : IPAddress.Loopback;
        if (_mux is { } running
            && running.Port == publicPort
            && running.InternalHttpPort == httpPort
            && running.BoundAddress.Equals(address))
        {
            return;
        }

        StopMux();
        var mux = new QctekPortMux(_context, httpPort, address, publicPort, log: Diag);
        mux.Start();
        _mux = mux;
        Port = publicPort;
    }

    /// <summary>
    /// 停掉多工器並放掉公開埠。必須在「Web 要綁回公開埠」之前完成，
    /// 否則 Kestrel 會因連接埠被占用而啟動失敗。
    /// </summary>
    public void StopMux()
    {
        var mux = _mux;
        _mux = null;
        if (mux is null)
        {
            return;
        }

        Diag($"多工器停止：公開埠 {mux.Port}");
        try
        {
            mux.StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // 停止失敗（連線收尾中斷等）不讓設定套用或關閉流程卡住。
        }
    }

    /// <summary>
    /// QCTek 相容層的診斷日誌（<c>%TEMP%\helivms-qctek.log</c>，上限 512 KB）。
    ///
    /// <para>
    /// QCC 實測失敗時（連不上、命令不認識、密碼錯，畫面上長得一樣）這份日誌是
    /// 唯一的線索；命令摘要在 <see cref="QctekDiagnostics.Summarize"/> 遮蔽密碼段
    /// ——日誌會被複製到郵件與工單裡。
    /// </para>
    /// </summary>
    internal static void Diag(string message)
    {
        try
        {
            LogQueue.TryAdd($"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 佇列已滿（磁碟寫入暫時卡住）：丟掉這一行，不讓診斷拖垮協定時效。
        }
    }

    /// <summary>
    /// 診斷用的頻道標籤＝攝影機名稱（與 QCC 介面、監看牆同一個名字），名稱空白
    /// （頻道表剛被改、資料庫忙碌）才退回 <c>#id</c>。
    /// <para>
    /// 「QCTEK live：頻道 127 串流探測失敗」裡的 127 是資料庫主鍵，現場比對不出任何
    /// 一台攝影機——而這幾行正是判斷「哪一台沒聲音、哪一台探測失敗」唯一的證據。
    /// </para>
    /// </summary>
    private static string ChannelLabelOf(string? name, int channelId)
        => string.IsNullOrWhiteSpace(name) ? $"#{channelId}" : name;

    /// <summary>
    /// 事件查詢摘要的頻道欄：<c>-1</c> 代表 QCC 查「全部頻道」，其餘用攝影機名稱
    /// （序號越界＝頻道被刪，才退回 <c>#序號</c>）。這一行是「QCC 的事件頁為什麼是空的」
    /// 唯一線索，寫成「頻道=3」在現場對不出任何一台。
    /// </summary>
    private static string EventChannelLabel(IReadOnlyList<HeliVMS.Shared.Models.ChannelInfo> channels, int index)
        => index < 0
            ? "全部"
            : index < channels.Count
                ? ChannelLabelOf(channels[index].Name, index)
                : ChannelLabelOf(null, index);

    public void Stop()
    {
        var server = _server;
        _server = null;
        if (server is null)
        {
            return;
        }

        try
        {
            server.StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // 停止失敗（連線收尾中斷等）不讓關閉流程卡住；listener 已先被 StopAsync 關掉。
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopMux();
        Stop();
        StopAlarm();
    }

    /// <summary>NEMO 命令所需的裝置資訊與憑證驗證。</summary>
    private sealed class DeviceContext : IQctekDeviceContext
    {
        /// <summary>串流探測結果的快取時間：同一個頻道反覆開流不該每次多花一條 RTSP 工作階段。</summary>
        private static readonly TimeSpan StreamProbeTtl = TimeSpan.FromMinutes(10);

        /// <summary>串流探測逾時：探測發生在開流<b>之前</b>，拖太久會直接延後第一張畫面。</summary>
        private static readonly TimeSpan StreamProbeTimeout = TimeSpan.FromSeconds(3);

        private readonly AuthService _auth;
        private readonly ChannelRepository _channels;
        private readonly UserRepository _users;
        private readonly SegmentRepository _segments;
        private readonly DeviceRepository _devices;
        private readonly EventLogRepository _eventLog;
        private readonly QctekPtzController _ptz;
        private readonly SettingsRepository _settings;

        /// <summary>
        /// 每頻道／每碼流一次探測的結果（影像編碼＋有沒有可轉碼的音軌）。鍵用頻道 Id
        /// 而不是網址：網址含帳密，而且重新探索後可能換一個位址（那時本來就該重新探測）。
        /// </summary>
        /// <remarks>
        /// 影像編碼也放進同一次探測，而不是另寫一份：一是避免「開收音的頻道探兩次」
        /// 多花一條 RTSP 工作階段（便宜攝影機只允許 2～4 條），二是兩份快取一旦漂移，
        /// 就會出現「音訊判斷是新探測、影像判斷是舊探測」那種無法歸因的狀態。
        /// </remarks>
        private readonly ConcurrentDictionary<(int ChannelId, int SubStream), StreamProbeResult> _streamProbe = new();

        /// <summary>一次 <see cref="StreamProbe.Probe"/> 的結果，兩件事共用同一份快取。</summary>
        private sealed record StreamProbeResult(
            bool HasAudio,
            string? AudioCodec,
            string? VideoCodec,
            DateTimeOffset ProbedAt);

        public DeviceContext(SqliteStore store)
        {
            _auth = new AuthService(store);
            _channels = new ChannelRepository(store);
            _users = new UserRepository(store);
            _segments = new SegmentRepository(store);
            _devices = new DeviceRepository(store, new AuditLogRepository(store));
            _eventLog = new EventLogRepository(store);
            _settings = new SettingsRepository(store);

            // PTZ 的狀態（速度、自動巡航）活得比單一連線長：真機把它存在 QC_UsageHabit
            // （每頻道），而 QCC 每次開 PTZ 面板都是一條新連線。控制器放這裡的原因是
            // 「下一條連線要看到上一條設定的速度」，不是為了共用連線。
            _ptz = new QctekPtzController(new QctekPtzDevice(store, Diag));
        }

        /// <summary>PTZ 控制器（<c>PTZ_Connect</c> 與其後的 raw 命令迴圈用）。</summary>
        public QctekPtzController? Ptz => _ptz;

        /// <summary>
        /// 版本握手（<c>HELIVMS_BUILD</c>）：遠端沒有系統匣，QCC 也不回報對端版本，
        /// 所以「這台跑的是哪一輪建置」只能靠這條命令問。內容來自
        /// <see cref="BuildIdentity.Describe"/>——與系統匣提示同一個來源。
        /// </summary>
        public string? BuildInfo => BuildIdentity.Describe();

        /// <summary>
        /// 對 CMS 宣告 <c>QCV8001</c>：QCC 以學到的產品字串決定後續路徑
        /// （<c>NV7.1</c>／<c>QCV8001</c>…），宣告自家產品名最相容。
        /// </summary>
        public string ServerVersion => "QCV8001";

        /// <summary>頻道數即時查（CMS 只在連線時問一次，成本可忽略；頻道增減會立刻反映）。</summary>
        public int ChannelCount => _channels.List().Count;

        /// <summary>
        /// 頻道名稱即時查（<c>GET_CONFIG_QCTEK</c> 的每筆記錄）。依 <see cref="ChannelRepository.List"/>
        /// 的排序，與 <see cref="ChannelCount"/> 同一個來源，兩者不會漂移。
        /// </summary>
        public IReadOnlyList<string> ChannelNames
            => _channels.List().Select(static channel => channel.Name).ToList();

        /// <summary>QCV8001 慣例值；HeliVMS 每個頻道有主流＋子流。</summary>
        public int MaxStreams => 2;

        /// <summary>
        /// 僅當主機已有 VNC/RFB 服務在監聽時才回報可用；否則回 FAIL，避免 CMS 去連不存在的埠。
        /// 預設自動偵測 TightVNC：讀取 RfbPort 且該埠在監聽即視為可用。
        /// </summary>
        public bool HasVnc => VncServerAvailable();

        private bool VncServerAvailable()
        {
            var mode = _settings.Get(QctekCompatHost.VncEnabledKey);
            if (string.Equals(mode, "1", StringComparison.Ordinal)) return true;
            if (string.Equals(mode, "0", StringComparison.Ordinal)) return false;
            return TryDetectListeningVncPort(out _);
        }

        private static bool TryDetectListeningVncPort(out int port)
        {
            port = 0;
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\TightVNC\Server");
                if (key is null) return false;
                var accept = key.GetValue("AcceptRfbConnections");
                if (accept is 0 or "0") return false;
                var rawPort = key.GetValue("RfbPort");
                port = rawPort switch
                {
                    int i => i,
                    string s when int.TryParse(s, out var parsed) => parsed,
                    _ => 0,
                };
                if (port is <= 0 or > 65535) return false;
                var rfbPort = port;
                return System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                    .GetActiveTcpListeners().Any(ep => ep.Port == rfbPort);
            }
            catch { return false; }
        }

        /// <summary>
        /// 憑證政策跟隨本機登入驗證：啟用時走 <see cref="AuthService.Authenticate"/>
        /// （失敗會計入鎖定與稽核——CMS 設定錯密碼時會鎖掉該帳號，這是有意的：
        /// 與人工登入同一套保護）；未啟用時不驗密碼。
        /// </summary>
        public bool TryAuthenticate(string user, string password)
        {
            if (!_auth.IsAuthEnabled)
            {
                return true;
            }

            return _auth.Authenticate(user, password).Succeeded;
        }

        /// <summary>
        /// <c>QCV8001_AUTH_SENDCODE</c> 之後唯一能做的檢查：使用者存在且啟用。
        /// <para>
        /// 不能做密碼驗證——QCTek 的 digest 需要一份 HeliVMS 沒有的專有轉換密碼
        /// （見 <see cref="QctekSession"/>）。未啟用本機登入驗證時一律放行，與
        /// <see cref="TryAuthenticate"/> 的政策一致；啟用時至少要求帳號真的存在，
        /// 不能任意使用者名都通過。
        /// </para>
        /// </summary>
        public bool IsKnownUser(string user)
        {
            if (!_auth.IsAuthEnabled)
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(user) &&
                   _users.GetByUsername(user) is { Enabled: true };
        }

        /// <summary>
        /// 開一路即時影像來源。頻道即時查（<see cref="ChannelRepository.List"/>，與
        /// <see cref="ChannelCount"/> 同一個來源）：CMS 的位圖 bit i 對「第 i 個頻道」，
        /// 停用的頻道與不存在的頻道一樣回 <c>null</c>（狀態幀 0x8002）——不存在的頻道
        /// 不該看起來像「連上了但沒畫面」。
        /// </summary>
        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream)
        {
            var channels = _channels.List();
            if (channelIndex < 0 || channelIndex >= channels.Count)
            {
                return null;
            }

            var channel = channels[channelIndex];
            if (!channel.Enabled)
            {
                return null;
            }

            // 子碼流為空時退回主碼流：多分割用子流省頻寬，但沒有子流可用的頻道
            // 寧可給主流（那格至少有畫面），不要回「無來源」。
            var url = StreamRouting.DisplayUrl(
                channel.MainStreamUrl,
                channel.SubStreamUrl,
                subStream == 1 ? HeliVMS.Storage.StreamKind.Sub : HeliVMS.Storage.StreamKind.Main);
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            // 憑證在「真的要拉流」的當下才補：channels.main_rtsp 只存裸位址（避免明文
            // 密碼落進 sqlite／備份／稽核）。少了這一步攝影機會回 401，ffmpeg 啟動後
            // 立刻退出、stdout 一片空白——CMS 只看到狀態幀 0x8004，畫面永遠是黑的，
            // 而日誌裡只有「來源已啟動」。規則與 ChannelManager.ResolveStreamUrl 相同。
            var resolved = RtspStreamResolver.Resolve(
                url,
                channel.DeviceId,
                host => _devices.FindByIp(host)?.Id,
                _devices.GetRtspCredentials);

            // 一次探測同時回答兩件事（見 ProbeStream）：
            //  ①有沒有可轉碼的音軌——「收音」是操作員在頻道設定明確打開的（預設關閉），
            //    沒探測就掛 -map 0:a:0 會讓整個頻道黑屏；
            //  ②影像是不是 H.264——不是的話 -c:v copy -f h264 會在寫 header 時失敗，
            //    stdout 零位元組，CMS 只收到狀態幀（實測 MJPEG 來源每 5 秒重連一次）。
            // 探測是阻塞的（1–3 秒、多開一條攝影機 RTSP 工作階段），所以要不要等它由
            // <see cref="QctekLiveProbePlanner"/> 決定：有快取用快取；沒快取但開了收音
            // 必須等（音訊答錯整路黑屏）；沒快取又沒開收音就 fail-open 先 remux，
            // 背景把探測補進快取——非 H.264 來源的第一次開流失敗後，重試自會改走轉碼。
            var key = (channel.Id, subStream);
            StreamProbeResult? cached = null;
            var now = DateTimeOffset.UtcNow;
            if (_streamProbe.TryGetValue(key, out var found) && now - found.ProbedAt < StreamProbeTtl)
            {
                cached = found;
            }

            var withAudio = false;
            string? videoCodec = null;
            switch (QctekLiveProbePlanner.Resolve(cached is not null, channel.ListenEnabled))
            {
                case QctekLiveProbePlan.UseCached:
                    withAudio = channel.ListenEnabled && cached!.HasAudio;
                    videoCodec = cached!.VideoCodec;
                    break;
                case QctekLiveProbePlan.BlockAndProbe:
                    var probed = ProbeStream(channel.Id, channel.Name, subStream, resolved, channel.ListenEnabled);
                    withAudio = probed.HasAudio;
                    videoCodec = probed.VideoCodec;
                    break;
                default:
                    TriggerProbeInBackground(key, channel.Name, resolved, channel.ListenEnabled);
                    break;
            }

            return QctekLiveStreamSource.TryOpen(
                resolved,
                QctekCompatHost.Diag,
                withAudio,
                videoCodec);
        }

        /// <summary>
        /// 探測這一路來源的影像編碼與音軌（快取 10 分鐘），一次探測供兩個決定共用。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 音訊那一半是必要的，不是保險：對沒有音軌的來源下 <c>-map 0:a:0</c>，ffmpeg 會以
        /// 「輸出檔沒有任何串流」直接結束，整個頻道連<b>畫面</b>都沒有，而兩端日誌只有
        /// 一行 ffmpeg 錯誤。多加 <c>?</c> 也一樣（映射允許為空，但輸出仍然沒有串流）。
        /// </para>
        /// <para>
        /// 影像那一半是新加的：<c>-c:v copy -f h264</c> 遇到 MJPEG 等非 H.264 來源會在
        /// 寫 header 時以「h264 muxer supports only codec h264」失敗。探測結果決定要不要
        /// 即時轉碼；沒探測到（null／空字串）時 <see cref="QctekSourceArguments.CanRemux"/>
        /// 會 fail-open 到原本的 remux，避免探測失敗讓全部正常頻道開始吃 CPU。
        /// </para>
        /// <para>
        /// 探測失敗一律當「沒有音訊、不知道影像編碼」：少一段聲音看得出來，黑屏看不出
        /// 原因。診斷行只在真的探測時寫（有 10 分鐘快取），不會每次開流都刷。
        /// </para>
        /// </remarks>
        private StreamProbeResult ProbeStream(int channelId, string? channelName, int subStream, string resolvedUrl, bool listenEnabled)
        {
            // 診斷行寫攝影機名稱：這裡的 channelId 是資料庫主鍵（現場看到的是 127 這種數字），
            // 對不出任何一台；名稱空白（頻道表剛被改）才退回 #id。
            var label = ChannelLabelOf(channelName, channelId);
            var key = (channelId, subStream);
            var now = DateTimeOffset.UtcNow;
            if (_streamProbe.TryGetValue(key, out var cached) && now - cached.ProbedAt < StreamProbeTtl)
            {
                return cached;
            }

            var hasAudio = false;
            string? audioCodec = null;
            string? videoCodec = null;
            try
            {
                var probe = StreamProbe.Probe(resolvedUrl, timeout: StreamProbeTimeout);
                audioCodec = probe.AudioCodec;
                videoCodec = probe.VideoCodec;
                hasAudio = QctekAudioArguments.ShouldAttach(audioCodec);
            }
            catch (Exception ex)
            {
                QctekCompatHost.Diag(
                    $"QCTEK live：{label} 串流探測失敗，視為沒有音訊且不知道影像編碼：{ex.GetType().Name} {ex.Message}");
            }

            var result = new StreamProbeResult(hasAudio, audioCodec, videoCodec, now);
            _streamProbe[key] = result;

            // 音訊診斷只有操作員真的開了收音才有意義：「已開啟收音但沒有可轉譯的音軌」
            // 對沒開收音的頻道是在亂講話。影像編碼不另寫一行——真的轉碼時
            // QctekLiveStreamSource.TryOpen 會留下「為什麼這一格在吃 CPU」的證據。
            if (listenEnabled)
            {
                QctekCompatHost.Diag(hasAudio
                    ? $"QCTEK live：{label} 音訊探測：{audioCodec}，會送出聲音"
                    : $"QCTEK live：{label} 已開啟收音但沒有可轉譯的音軌（{audioCodec ?? "無音軌"}），不送聲音");
            }

            return result;
        }

        /// <summary>已在背景執行的探測（去重用）：探測 1–3 秒，開流失敗後的重試在 5 秒後，
        /// 正常情況只會有一條；快速關閉／重開仍可能疊上，去重避免對同一台攝影機開多條
        /// 探測工作階段。</summary>
        private readonly ConcurrentDictionary<(int ChannelId, int SubStream), byte> _probeInFlight = new();

        /// <summary>
        /// 背景補探測：fail-open 開流（<see cref="QctekLiveProbePlan.FailOpenAndProbeLater"/>）
        /// 之後把結果寫進快取，讓重試與下一次開流不必再探測。失敗也會被
        /// <see cref="ProbeStream"/> 記成「沒有音訊、不知道編碼」的結果——與前景同一口徑。
        /// </summary>
        private void TriggerProbeInBackground((int ChannelId, int SubStream) key, string? channelName, string resolvedUrl, bool listenEnabled)
        {
            if (!_probeInFlight.TryAdd(key, 0))
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                    ProbeStream(key.ChannelId, channelName, key.SubStream, resolvedUrl, listenEnabled);
                }
                catch (Exception)
                {
                    // ProbeStream 內部已把失敗記成可快取的結果；這裡再兜一層，
                    // 背景任務的例外不能變成未觀察的 Task 例外。
                }
                finally
                {
                    _probeInFlight.TryRemove(key, out _);
                }
            });
        }

        /// <summary>目前頻道清單中第 <paramref name="channelIndex"/> 個頻道的資料庫 Id。</summary>
        /// <remarks>
        /// QCC 的位圖與回放參數都只帶「第幾路」，實際的 <c>channel_id</c> 只能從同一份
        /// <see cref="ChannelRepository.List"/> 排序取得——與 <see cref="ChannelCount"/>、
        /// <see cref="ChannelNames"/> 共用一個來源，三者不會漂移。
        /// </remarks>
        private int? ChannelIdAt(int channelIndex)
        {
            var channels = _channels.List();
            return channelIndex >= 0 && channelIndex < channels.Count ? channels[channelIndex].Id : null;
        }

        /// <summary>該頻道在整段期間內「可播放」（status=final，外加錄影中的 tmp）的錄影段。</summary>
        private IReadOnlyList<SegmentRecord> SegmentsBetween(int channelIndex, DateTime fromUtc, DateTime toUtc)
            => SegmentsBetweenChannels(channelIndex, fromUtc, toUtc);

        /// <summary>
        /// 取得一個或所有頻道在期間內可播放的段。<paramref name="channelIndex"/> &lt; 0
        /// 代表全部頻道（QCC 六參數 GET_MONTH_DATE 無頻道欄）。
        /// </summary>
        private IReadOnlyList<SegmentRecord> SegmentsBetweenChannels(int channelIndex, DateTime fromUtc, DateTime toUtc)
        {
            var all = new List<SegmentRecord>();
            if (channelIndex >= 0)
            {
                if (ChannelIdAt(channelIndex) is { } id)
                {
                    all.AddRange(_segments.ListPlayableByRange(id, "main", fromUtc, toUtc));
                }
            }
            else
            {
                foreach (var ch in _channels.List())
                {
                    all.AddRange(_segments.ListPlayableByRange(ch.Id, "main", fromUtc, toUtc));
                }
            }

            AppendTemporarySegments(all, channelIndex, fromUtc, toUtc);
            return all;
        }

        /// <summary>
        /// 把「正在錄的這一小時」補進回放/目錄查詢。QCC 的矩陣會把當下小時塗藍，點它送的
        /// OPENSECOND 落在 tmp 段（end_time 尚未寫、status='tmp'）；final-only 查詢讓它
        /// 永遠 FAIL——實測（2026-11-28 18:07）：QCC 對全部頻道送 OPENSECOND hour=18 全數
        /// FAIL，再前掃 hour=19 也 FAIL，畫面不會出現且兩邊日誌乾淨。tmp 檔是
        /// <c>frag_keyframe+empty_moov</c> 的分片寫入，ffmpeg 讀得到已寫出的部分；段尾
        /// （live 邊緣）之後的 READFILE 會得到 NO DATA，與「播到沒有錄影」同一條路。
        /// <para>
        /// tmp 列的 end_time/duration 都是空——<see cref="SegmentEnd"/> 的 60 秒 fallback
        /// 會把 20 分鐘的現場段截成 1 分鐘，所以在這裡以現在時刻當結束，讓
        /// OPENFILE 的起始秒/長度、CATALOG 的小時標記都對得上現場。
        /// </para>
        /// </summary>
        private void AppendTemporarySegments(
            List<SegmentRecord> results, int channelIndex, DateTime fromUtc, DateTime toUtc)
        {
            var nowUtc = DateTime.UtcNow;
            int? wanted = channelIndex >= 0 ? ChannelIdAt(channelIndex) : null;
            if (channelIndex >= 0 && wanted is null)
            {
                return;
            }

            foreach (var tmp in _segments.ListTemporary(64))
            {
                if (tmp.Stream != "main" || tmp.StartUtc >= toUtc ||
                    (wanted is { } id && tmp.ChannelId != id))
                {
                    continue;
                }

                // 2026-11-29 現場：ch0 的索引列 id=41228 是 tmp，但 seg-005554887.mp4
                // 從未在磁碟出現（BeginSegment 先寫列、ffmpeg 開檔失敗）。把它當可播來源
                // 讓 OPENFILE 回 OK，QCC 的 access_remote.cpp(L:536) 立刻在同一毫秒報
                // program fail!，而 HeliVMS 接著回 NO DATA——其餘通道有畫面也救不回這一格。
                // 沒有檔案就連 OK 都不要回：讓 QCC 繼續找下一段，而不是開一條注定失敗的回放。
                // 索引記的是收尾後的正式檔名，正在錄的段實際寫在同名 + ".tmp"；
                // 只查正式檔會把每一個當下小時的段誤判成缺檔。
                var formalPath = tmp.FilePath;
                var tempPath = formalPath + ".tmp";
                var formalExists = File.Exists(formalPath);
                var tempExists = File.Exists(tempPath);
                var playablePath = QctekPlaybackSegmentVisibility.ResolveTemporaryPath(
                    formalPath, tempExists, formalExists);
                if (playablePath is null ||
                    !QctekPlaybackSegmentVisibility.CanExposeTemporary(
                        tmp.StartUtc, nowUtc, fileExists: true))
                {
                    // 不回 OPENFILE OK 之後就完全沒有痕跡，現場只會看到 QCC 跳過這一格。
                    // 「略過缺檔 tmp」只記一次，讓日誌能一眼回答「為什麼這段沒有 FRAM」；
                    // 未來段是時鐘校正，不是缺檔，不寫這一行。
                    if (playablePath is null && tmp.StartUtc <= nowUtc)
                    {
                        ReportMissingTemporary(tmp, tempPath);
                    }

                    continue;
                }

                // 段尾不能一律填現在：行程中途死亡留下的 tmp 列（現場 2026-12-17：ch02/ch03
                // 的 .tmp mtime 停在 06:15 數小時）會宣稱覆蓋到現在，FindSegmentCovering
                // 取 FirstOrDefault 時就命中這筆舊檔而不是當下正在錄的新段。
                // 以檔案的 LastWriteTimeUtc 加寬限為段尾；正在寫的檔（mtime≈now）仍覆蓋至今。
                DateTime? lastWriteUtc = null;
                try
                {
                    lastWriteUtc = new FileInfo(playablePath).LastWriteTimeUtc;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 防毒鎖檔／磁碟瞬斷時讀不到 mtime：交由 ResolveTemporaryEnd 退回 now，
                    // 寧可保留 live 可播，也不要因為清理判斷把正在錄的段藏起來。
                }

                // 錄影剛起步的段（BeginSegment 先寫列、ffmpeg 才開檔）還沒有內容可播，
                // 交給 ffmpeg 自然失敗會拖一輪重試；至少給一秒，讓「covering」判定成立。
                var end = QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(
                    tmp.StartUtc, lastWriteUtc, nowUtc);
                if (end <= fromUtc)
                {
                    continue;
                }

                results.Add(new SegmentRecord
                {
                    Id = tmp.Id,
                    ChannelId = tmp.ChannelId,
                    Stream = tmp.Stream,
                    StartUtc = tmp.StartUtc,
                    EndUtc = end,
                    FilePath = playablePath,
                    SizeBytes = tmp.SizeBytes,
                    DurationSec = tmp.DurationSec,
                    Format = tmp.Format,
                    Status = tmp.Status,
                    Sha256 = tmp.Sha256,
                    Tier = tmp.Tier,
                    OriginPath = tmp.OriginPath,
                    FailureReason = tmp.FailureReason,
                });
            }
        }

        /// <summary>
        /// 同一筆缺檔 tmp 只寫一次診斷。CATALOG／OPENSECOND 對同一格會問好幾次，
        /// 每次都寫會把 512 KB 的 helivms-qctek.log 沖成同一句話，下一次就看不到
        /// 「別的通道明明有 FRAM、只有這格跳過」這個真正有用的對照。
        /// </summary>
        private static void ReportMissingTemporary(SegmentRecord tmp, string tempPath)
        {
            if (!ReportedMissingTemporary.TryEnter(tmp.Id))
            {
                return;
            }

            Diag(
                $"略過缺檔tmp：id={tmp.Id} channel={tmp.ChannelId} " +
                $"start={tmp.StartUtc:yyyy-MM-ddTHH:mm:ss.fffZ} file={tmp.FilePath} tmp={tempPath}");
        }

        /// <summary>
        /// 回放月曆：某頻道某月「每天有無錄影」。以本機時區的日界線判定——操作員看到的
        /// 日曆是本地日期，與 <c>PlaybackWindow</c> 的日曆標記同一口徑。
        /// <paramref name="channelIndex"/> &lt; 0 代表所有頻道（六參數範圍查詢無頻道欄）。
        /// </summary>
        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month)
        {
            var days = new bool[31];
            if (month is < 1 or > 12 || year is < 1970 or > 9998)
            {
                return days;
            }

            var first = new DateTime(year, month, 1);
            var fromUtc = TimeZoneInfo.ConvertTimeToUtc(first);
            var toUtc = TimeZoneInfo.ConvertTimeToUtc(first.AddMonths(1));
            foreach (var segment in SegmentsBetweenChannels(channelIndex, fromUtc, toUtc))
            {
                MarkDays(segment, year, month, days);
            }

            return days;
        }

        /// <summary>
        /// 回放 CATALOG：本地某一天「所有頻道 × 24 小時」的小時遮罩
        /// （索引 = channel×24 + hour，最多 32 頻道）。每格只回答「這一小時有沒有
        /// 錄影」（1/0），與真機的「錄影量」欄位語意相同；日期以本地時區標記，
        /// 與月曆標記同一口徑。
        /// </summary>
        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day)
        {
            var matrix = new byte[768];
            if (month is < 1 or > 12 || year is < 1970 or > 9998 ||
                day is < 1 or > 31 || day > DateTime.DaysInMonth(
                    Math.Clamp(year, 1, 9999), Math.Clamp(month, 1, 12)))
            {
                return matrix;
            }

            var dayStart = new DateTime(year, month, day);
            var fromUtc = TimeZoneInfo.ConvertTimeToUtc(dayStart);
            var toUtc = TimeZoneInfo.ConvertTimeToUtc(dayStart.AddDays(1));
            var channels = _channels.List();
            for (var c = 0; c < channels.Count && c < 32; c++)
            {
                foreach (var segment in _segments.ListPlayableByRange(channels[c].Id, "main", fromUtc, toUtc))
                {
                    MarkDayHours(segment, dayStart, matrix, c);
                }
            }

            return matrix;
        }

        /// <summary><c>fromUtc</c> 之後（含蓋此刻的段）的第一段可播放錄影。</summary>
        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc)
        {
            var from = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);
            var segment = SegmentsBetween(channelIndex, from, from.AddDays(7))
                .FirstOrDefault(s => SegmentEnd(s) > from);
            return segment is null ? null : ToPlaybackSegment(channelIndex, segment);
        }

        /// <summary>含蓋 <paramref name="fromUtc"/> 的那一段（從段開頭播）。</summary>
        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc)
        {
            var from = DateTime.SpecifyKind(fromUtc, DateTimeKind.Utc);
            var segment = SegmentsBetween(channelIndex, from.AddSeconds(-1), from.AddSeconds(1))
                .FirstOrDefault(s => s.StartUtc <= from && SegmentEnd(s) > from);
            return segment is null ? null : ToPlaybackSegment(channelIndex, segment);
        }

        /// <summary>
        /// 該頻道最新一段錄影的起點（<c>OPENSECOND</c> 的 epoch 日期救援用）。
        /// </summary>
        /// <remarks>
        /// 只往前找 30 天：再久以前的錄影對「我要看最新的」沒有意義，而無上限的查詢
        /// 會在空索引上掃整個表。找不到（頻道沒錄影、索引是空的）回 <c>null</c>，
        /// 呼叫端照舊回 <c>FAIL</c>。
        /// </remarks>
        public DateTime? LatestRecordingUtc(int channelIndex)
        {
            var channelId = ChannelIdAt(channelIndex);
            if (channelId is null)
            {
                return null;
            }

            var now = DateTime.UtcNow;
            var latest = SegmentsBetween(channelIndex, now.AddDays(-30), now.AddDays(1))
                .OrderByDescending(s => s.StartUtc)
                .FirstOrDefault();
            return latest?.StartUtc;
        }

        /// <summary>
        /// 本小時第一個「檔案內容真的落在這一小時」的段（<c>OPENFILE/OPENSECOND</c> 用）。
        /// </summary>
        /// <remarks>
        /// 只問 <see cref="FindSegmentCovering"/> 會讓整個小時沒有畫面：索引的段尾是
        /// 「起點＋探測長度」，檔案最後一格可能早幾十毫秒，於是<b>上一小時的段</b>看似
        /// 覆蓋整點、內容卻在整點前就播完。實測 攝影機10 2026-12-04 04:00Z：
        /// <c>seg-035526980</c> 索引 end <c>04:00:00.056</c>、檔案最後一格
        /// <c>03:59:59.989</c> ⇒ 它被當成「覆蓋整點」的那一段，而 <c>IntersectsHour</c>
        /// 用實際內容判定後回 false，整個 04 時就回 FAIL；QCC 的目錄照樣是藍色方格，
        /// 點下去永遠黑屏，兩邊日誌乾淨。改成往後看下一段（<c>04:00:02.795</c>）即可。
        /// <para>
        /// 逐段判定（不是只看一兩段）是刻意的：整點前的段可能連續好幾段都沒有內容越過
        /// 整點，而空白也可能持續數十分鐘。判定規則只有
        /// <see cref="QctekPlaybackWindow.FirstInHour"/> 一份。
        /// </para>
        /// </remarks>
        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc)
        {
            var hourStart = DateTime.SpecifyKind(hourStartUtc, DateTimeKind.Utc);
            // 查詢範圍必須從上一段的起點開始，否則「上一小時的段」根本不會被列出來；
            // 但那是索引段尾越界的段，內容在整點前就結束——FirstInHour 會依檔案最後
            // 一格把它排除，改用整點後的第一段。
            var candidates = SegmentsBetween(channelIndex, hourStart.AddSeconds(-1), hourStart.AddHours(1))
                .Select(record => ToPlaybackSegment(channelIndex, record));
            return QctekPlaybackWindow.FirstInHour(candidates, hourStart);
        }

        /// <summary>
        /// 事件查詢（<c>SEARCH_EVENT</c>）：走事件平面（警報事件＋稽核日誌的聯集），把分類
        /// 換算成 CMS 認得的型別碼、把頻道換算成路序、時間換成本地時間。
        /// 總筆數是<b>過濾後</b>的總數——QCC 用它算頁數；分頁在 SQL 端做，不是先把全部撈回來。
        /// </summary>
        /// <remarks>
        /// 型別碼 <c>0</c> 是「事件日誌全部」，200–205（VTMS／POS 標籤）與不認得的值一律
        /// 0 筆：把那兩類當成「全部」會讓 CMS 的「全部事件」查詢收到一份它沒有要求的清單。
        /// </remarks>
        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit)
        {
            ArgumentNullException.ThrowIfNull(query);

            string? bucket = null;
            if (query.TypeCode != QctekEventTypes.Any)
            {
                bucket = EventTaxonomy.BucketFromCmsTypeCode(query.TypeCode);
                if (bucket is null)
                {
                    QctekCompatHost.Diag(
                        $"事件查詢：型別 {query.TypeCode} 不屬於事件日誌 → 0 筆");
                    return QctekEventPage.Empty;
                }
            }

            var fromUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(query.FromLocal, DateTimeKind.Unspecified));
            var toUtc = TimeZoneInfo.ConvertTimeToUtc(
                DateTime.SpecifyKind(query.ToLocal, DateTimeKind.Unspecified));

            // 指定了不存在的頻道（頻道被刪、索引位移）：沒有事件，不要退化成「全部頻道」。
            long? channelId = null;
            if (query.ChannelIndex >= 0)
            {
                if (ChannelIdAt(query.ChannelIndex) is not { } id)
                {
                    // 這裡刻意保留序號：頻道不存在就沒有名稱可用（名稱表是同一份清單）。
                    QctekCompatHost.Diag(
                        $"事件查詢：頻道 #{query.ChannelIndex} 不存在 → 0 筆");
                    return QctekEventPage.Empty;
                }

                channelId = id;
            }

            var q = new EventLogQuery
            {
                Bucket = bucket,
                ChannelId = channelId,
                FromUtc = fromUtc,
                ToUtc = toUtc,
                Limit = Math.Max(1, limit),
                Offset = Math.Max(0, offset),
            };

            var total = _eventLog.Count(q);
            var rows = limit <= 0 ? [] : _eventLog.List(q);

            var channels = _channels.List();
            var indexById = new Dictionary<long, int>(channels.Count);
            for (var i = 0; i < channels.Count; i++)
            {
                indexById[channels[i].Id] = i;
            }

            var page = new QctekEventEntry[rows.Count];
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var index = row.ChannelId is long cid && indexById.TryGetValue(cid, out var at)
                    ? at
                    : -1;
                var name = index >= 0
                    ? channels[index].Name
                    : row.ChannelId is long unknown ? $"CH{unknown}" : "";

                // 稽核列的 code 是動作名（settings.set…），警報列是 event_type；兩者都是
                // 維運看得懂的名字，附加在頻道名後面，QCC 的詳情欄才有內容可分。
                var text = string.IsNullOrWhiteSpace(row.Detail)
                    ? $"{name} {row.Code}".Trim()
                    : $"{name} {row.Code} - {row.Detail}".Trim();

                page[i] = new QctekEventEntry(
                    index,
                    EventTaxonomy.BucketToCmsTypeCode(row.Bucket),
                    TimeZoneInfo.ConvertTimeFromUtc(
                        DateTime.SpecifyKind(row.OccurredAtUtc, DateTimeKind.Utc),
                        TimeZoneInfo.Local),
                    text);
            }

            QctekCompatHost.Diag(
                $"事件查詢：{query.FromLocal:yyyy/MM/dd HH:mm:ss}～{query.ToLocal:HH:mm:ss}" +
                $" 型別={query.TypeCode} 頻道={EventChannelLabel(channels, query.ChannelIndex)}" +
                $" → 共 {total} 筆，回 {page.Length} 筆");

            return new QctekEventPage(page, total);
        }

        /// <summary>
        /// 開一路錄影檔回放來源（Annex-B H.264）。與即時影像共用同一個 ffmpeg 包裝；
        /// 預設縮小轉碼到 <see cref="QctekPlaybackQuality.DefaultMaxHeight"/>（見該型別：
        /// QCC 十格同時解 1080p 只有 2.8 幀/秒），設 <c>qctek.playback_max_height=0</c>
        /// 才回到純 remux。<paramref name="seekSeconds"/> 是段內起始偏移（SEEKFILE 落點），
        /// 交給 ffmpeg 的 <c>-ss</c> 做索引快轉——沒有它，跳轉要靠上層一格一格解碼跳過，
        /// <c>-re</c> 之下等於即時長度（實測 SEEK 2477 秒要等 4.7 分鐘）。
        /// </summary>
        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return null;
            }

            // QCC 一次解十幾格：1080p 在它那邊是 28.7 ms/幀，十格 3.5 幀/秒（2026-12-16
            // 實測多分割回放平均 2.8 幀/秒、每 10 秒卡 45 秒）。縮小轉碼把解碼成本留在
            // 伺服器（ffmpeg 多執行緒）並讓 QCC 每格只剩 640×360——見 QctekPlaybackQuality。
            var maxHeight = QctekPlaybackQuality.ResolveMaxHeight(
                _settings.Get(QctekPlaybackQuality.MaxHeightKey));
            return QctekLiveStreamSource.TryOpen(
                filePath, QctekCompatHost.Diag, seekSeconds: seekSeconds, maxHeight: maxHeight);
        }

        private static void MarkDays(SegmentRecord segment, int year, int month, bool[] days)
        {
            var (start, end) = LocalSpan(segment);
            var monthStart = new DateTime(year, month, 1);
            var monthEnd = monthStart.AddMonths(1);
            var cursor = start.Date < monthStart ? monthStart : start.Date;
            while (cursor < monthEnd && cursor < end)
            {
                days[cursor.Day - 1] = true;
                cursor = cursor.AddDays(1);
            }
        }

        /// <summary>把一段錄影與「本地某一天」的交集落在的小時標進該頻道那列。</summary>
        private static void MarkDayHours(SegmentRecord segment, DateTime dayStart, byte[] matrix, int channel)
        {
            var (start, end) = LocalSpan(segment);
            var dayEnd = dayStart.AddDays(1);
            // 起點落在那天之前（跨日段）就從當天 00:00 開始標；先取整點再夾進當天。
            var cursor = new DateTime(start.Year, start.Month, start.Day, start.Hour, 0, 0);
            if (cursor < dayStart)
            {
                cursor = dayStart;
            }

            while (cursor < dayEnd && cursor < end)
            {
                matrix[channel * 24 + cursor.Hour] = 1;
                cursor = cursor.AddHours(1);
            }
        }

        /// <summary>段的本地時間範圍（日曆標記一律用本機時區）。</summary>
        private static (DateTime Start, DateTime End) LocalSpan(SegmentRecord segment)
        {
            var startUtc = DateTime.SpecifyKind(segment.StartUtc, DateTimeKind.Utc);
            var endUtc = SegmentEnd(segment);
            if (endUtc <= startUtc)
            {
                endUtc = startUtc.AddSeconds(1);
            }

            return (
                TimeZoneInfo.ConvertTimeFromUtc(startUtc, TimeZoneInfo.Local),
                TimeZoneInfo.ConvertTimeFromUtc(endUtc, TimeZoneInfo.Local));
        }

        /// <summary>段結束時刻；舊段沒有 end_time 時用 duration_sec 推（再沒有就以一分鐘計）。</summary>
        private static DateTime SegmentEnd(SegmentRecord segment)
            => segment.EndUtc is { } end
                ? DateTime.SpecifyKind(end, DateTimeKind.Utc)
                : DateTime.SpecifyKind(segment.StartUtc, DateTimeKind.Utc)
                    .AddSeconds(segment.DurationSec is { } duration and > 0 ? duration : 60);

        private static QctekPlaybackSegment ToPlaybackSegment(int channelIndex, SegmentRecord segment)
        {
            var startUtc = DateTime.SpecifyKind(segment.StartUtc, DateTimeKind.Utc);

            // 段長與影格時刻都要給 QCC 的回放通道：段長決定「下一段從哪裡接」，影格時刻
            // 決定 FRAM 上的錄影時刻（QCC 的進度條與 OSD 都靠它）。兩者都由裝置端（這裡）
            // 提供——HeliVMS.Qctek 是純專案，不引用 Media/Recording。
            // FrameTimes 走 PlaybackSession 的快取（路徑＋長度＋mtime），同一段只探測一次；
            // 讀不到時回空清單，通道會退回舊的 33ms/幀節奏。
            var duration = (SegmentEnd(segment) - startUtc).TotalSeconds;

            // tmp 段的 size_bytes 是 BeginSegment 當下的 0；OPENFILE 回覆 0 會讓 QCC 的
            // 進度條失去依據，所以用檔案當下長度（正在成長，取到的就是「目前可播」的上限）。
            var size = segment.SizeBytes;
            if (size <= 0 && File.Exists(segment.FilePath))
            {
                try
                {
                    size = new FileInfo(segment.FilePath).Length;
                }
                catch (IOException)
                {
                    // 檔案被錄影端鎖住的瞬間——保持 0，QCC 只是進度條沒有依據，不影響播放。
                }
            }

            return new(
                channelIndex,
                startUtc,
                segment.FilePath,
                size,
                duration,
                HeliVMS.Recording.PlaybackSession.FrameTimes(segment.FilePath),
                // SEEKFILE 之後 ffmpeg 的 -ss 從「落點前最後一個關鍵影格」開始輸出，
                // FRAM 時戳要用那一格的檔案時間起算（見 QctekFrameAnchor）。沒有這份表
                // 時每一格都比真實錄影時刻晚最多一整個 GOP，而且第一格恰好等於跳轉目標
                // ——QCC 的預捲要求「更早的一格」，於是畫面全黑、日誌只有 L:75。
                HeliVMS.Recording.PlaybackSession.KeyframeTimes(segment.FilePath));
        }
    }
}
