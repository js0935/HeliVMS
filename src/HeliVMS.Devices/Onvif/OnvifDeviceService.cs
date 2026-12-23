using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;

namespace HeliVMS.Devices.Onvif;

/// <summary>
/// ONVIF 設備服務（HTTP SOAP）：GetDeviceInformation／GetSystemDateAndTime／
/// GetProfiles／GetStreamUri 與 PTZ 動作。
/// <para>多廠牌相容對應：WS-Security UsernameToken（PasswordDigest／PasswordText）與
/// HTTP Digest／Basic 認證自動切換、SOAP 1.1／1.2 與 Fault 位置容忍、
/// GetCapabilities 路徑精確解析與 Media／PTZ 路徑候選探測、XAddr 位址校正。</para>
/// </summary>
public sealed partial class OnvifDeviceService : IDisposable
{
    internal static readonly XNamespace Env = "http://www.w3.org/2003/05/soap-envelope";
    internal static readonly XNamespace Td = "http://www.onvif.org/ver10/device/wsdl";
    internal static readonly XNamespace Trt = "http://www.onvif.org/ver10/media/wsdl";
    internal static readonly XNamespace Ts = "http://www.onvif.org/ver10/schema";
    internal static readonly XNamespace Tptz = "http://www.onvif.org/ver10/ptz/wsdl";
    internal static readonly XNamespace Tptz20 = "http://www.onvif.org/ver20/ptz/wsdl";
    internal static readonly XNamespace Tmd = "http://www.onvif.org/ver10/deviceIO/wsdl";
    internal static readonly XNamespace Wsa = "http://www.w3.org/2005/08/addressing";
    internal static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    internal static readonly XNamespace Wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    private readonly HttpClient _http;

    /// <summary>本實例是否擁有 <see cref="_http"/>（注入 handler 的測試路徑＝擁有；正式路徑＝共用、不釋放）。</summary>
    private readonly bool _ownsHttpClient;
    private readonly string? _username;
    private readonly string? _password;
    private readonly OnvifClientOptions _options;
    private readonly SemaphoreSlim _capabilityLock = new(1, 1);

    private OnvifWsSecurityMode _wsSecurityMode;
    private OnvifHttpChallenge? _httpChallenge;
    private string? _challengeIdentity;

    /// <summary>profile token → PTZ node token；由 <see cref="GetProfilesAsync"/> 從 PTZConfiguration 取得。</summary>
    private readonly Dictionary<string, string> _ptzNodesByProfile = new(StringComparer.Ordinal);

    /// <summary>設備曾以 ter:Namespace 拒絕 NodeToken，之後一律不帶（多節點設備才需要該元素）。</summary>
    private bool _ptzNodeTokenRejected;

    /// <summary>已選定的 PTZ WSDL 命名空間（ver10 或 ver20）；由能力驗證時自動判定，預設 ver10。</summary>
    private XNamespace _ptzWsdl = Tptz;

    /// <summary>量測所得之設備時鐘偏差（device − local）；套用於 WS-Security 的 Created 時間戳。</summary>
    private TimeSpan _clockSkew = TimeSpan.Zero;

    /// <summary>時鐘偏差是否已嘗試量測；避免認證持續失敗時反覆查詢設備時間。</summary>
    private bool _clockSkewResolved;

    private string? _ptzProbeError;
    private string? _ioProbeError;
    private string? _eventProbeError;
    private string? _imagingProbeError;

    /// <summary>以設備 XAddr（慣例 http://ip/onvif/device_service）建立服務端點。</summary>
    public OnvifDeviceService(string deviceXAddr, string? username = null, string? password = null)
        : this(deviceXAddr, username, password, null, null)
    {
    }

    /// <summary>以設備 XAddr 與連線選項建立服務端點（認證模式、逾時、重試等）。</summary>
    public OnvifDeviceService(
        string deviceXAddr,
        string? username,
        string? password,
        OnvifClientOptions? options)
        : this(deviceXAddr, username, password, null, options)
    {
    }

    /// <summary>供注入自訂 HttpMessageHandler（單元測試／進階用途）。</summary>
    /// <remarks>
    /// <paramref name="handler"/> 為 null（正式路徑）時使用行程級共用客戶端：
    /// Web API 的每條 PTZ 命令、乾接點輪詢、巡邏步進都會 <c>new OnvifDeviceService</c>，
    /// 每實例一個 HttpClient 是「每次請求新建客戶端」的教科書反模式——高頻操作下
    /// 連線在 TIME_WAIT 裡堆積，症狀是操作一段時間後 ONVIF 整批連不上。憑證不走
    /// handler（認證逐請求帶在標頭／本文），所以共用一個 handler 是安全的；
    /// 連線池生命週期（10 分鐘）確保攝影機換 DHCP 位址後會重新解析。
    /// </remarks>
    public OnvifDeviceService(
        string deviceXAddr,
        string? username,
        string? password,
        HttpMessageHandler? handler,
        OnvifClientOptions? options = null)
    {
        DeviceXAddr = deviceXAddr;
        _username = username;
        _password = password;
        _options = options ?? OnvifClientOptions.Default;
        _wsSecurityMode = _options.AuthMode switch
        {
            OnvifAuthMode.None => OnvifWsSecurityMode.None,
            OnvifAuthMode.WsSecurityText => OnvifWsSecurityMode.PasswordText,
            _ => string.IsNullOrEmpty(username)
                ? OnvifWsSecurityMode.None
                : OnvifWsSecurityMode.PasswordDigest,
        };

        if (handler is not null)
        {
            // 注入的 handler（測試）＝實例專屬客戶端、隨實例釋放。
            _http = new HttpClient(handler) { Timeout = _options.Timeout };
            _ownsHttpClient = true;
            HttpClientCreatedCount++;
        }
        else
        {
            // 正式路徑＝共用客戶端（逾時相同者共用同一個；User-Agent 只在建立時設一次）。
            _http = SharedClientsByTimeout.GetOrAdd(
                _options.Timeout.Ticks,
                _ =>
                {
                    HttpClientCreatedCount++;
                    var client = new HttpClient(SharedHandler, disposeHandler: false)
                    {
                        Timeout = _options.Timeout,
                    };
                    client.DefaultRequestHeaders.Add("User-Agent", "HeliVMS/0.1 (ONVIF/ver10)");
                    return client;
                });
            _ownsHttpClient = false;
        }
    }

    public string DeviceXAddr { get; }

    /// <summary>Media 服務位址（首次呼叫 GetProfiles 前以 GetCapabilities 解析，必要時探測候選路徑）。</summary>
    public string? MediaXAddr { get; private set; }

    /// <summary>PTZ 服務位址（首次呼叫 PTZ 動作前以 GetCapabilities 解析）。</summary>
    public string? PtzXAddr { get; private set; }

    /// <summary>DeviceIO 服務位址（首次呼叫 <see cref="GetDigitalInputsAsync"/> 前以 GetCapabilities 解析）。</summary>
    public string? IoXAddr { get; private set; }

    /// <summary>設備是否具備 PTZ 能力（需先呼叫 <see cref="EnsurePtzCapabilityAsync"/>）。</summary>
    public bool HasPtz => !string.IsNullOrWhiteSpace(PtzXAddr);

    /// <summary>設備是否具備 DeviceIO 能力（需先呼叫 <see cref="EnsureIoCapabilityAsync"/>）。</summary>
    public bool HasIo => !string.IsNullOrWhiteSpace(IoXAddr);

    /// <summary>
    /// 已探測到的能力/診斷事實快照。只回報已觀察到的結果；未探測欄位為 null，不代表不支援。
    /// </summary>
    public OnvifCapabilityDiagnostics CreateCapabilityDiagnosticsSnapshot() => new()
    {
        DeviceXAddr = DeviceXAddr,
        MediaXAddr = MediaXAddr,
        PtzXAddr = PtzXAddr,
        IoXAddr = IoXAddr,
        EventXAddr = EventXAddr,
        ImagingXAddr = ImagingXAddr,
        HasPtz = PtzXAddr is null ? null : HasPtz,
        HasIo = IoXAddr is null ? null : HasIo,
        HasEvents = EventXAddr is null ? null : HasEvents,
        HasImaging = ImagingXAddr is null ? null : HasImaging,
        WsSecurityMode = _wsSecurityMode.ToString(),
        HttpAuthScheme = _httpChallenge?.Scheme,
        ClockSkewResolved = _clockSkewResolved,
        ClockSkewSeconds = _clockSkewResolved ? _clockSkew.TotalSeconds : null,
        PtzProbeError = _ptzProbeError,
        IoProbeError = _ioProbeError,
        EventProbeError = _eventProbeError,
        ImagingProbeError = _imagingProbeError,
    };

    public OnvifCapabilityDiagnostics CreateCapabilityDiagnosticsSnapshot(
        string? snapshotProfileToken,
        string? snapshotUri,
        string? snapshotProbeError) => new()
    {
        DeviceXAddr = DeviceXAddr,
        MediaXAddr = MediaXAddr,
        PtzXAddr = PtzXAddr,
        IoXAddr = IoXAddr,
        EventXAddr = EventXAddr,
        ImagingXAddr = ImagingXAddr,
        HasPtz = PtzXAddr is null ? null : HasPtz,
        HasIo = IoXAddr is null ? null : HasIo,
        HasEvents = EventXAddr is null ? null : HasEvents,
        HasImaging = ImagingXAddr is null ? null : HasImaging,
        WsSecurityMode = _wsSecurityMode.ToString(),
        HttpAuthScheme = _httpChallenge?.Scheme,
        ClockSkewResolved = _clockSkewResolved,
        ClockSkewSeconds = _clockSkewResolved ? _clockSkew.TotalSeconds : null,
        PtzProbeError = _ptzProbeError,
        IoProbeError = _ioProbeError,
        EventProbeError = _eventProbeError,
        ImagingProbeError = _imagingProbeError,
        SnapshotProfileToken = snapshotProfileToken,
        SnapshotUri = snapshotUri,
        SnapshotProbeError = snapshotProbeError,
    };

    /// <summary>
    /// 探測 PTZ/IO/Events 能力並回報診斷快照。探測失敗會記錄錯誤訊息，不會推測為不支援。
    /// 若提供 snapshotProfileToken，會額外探測 GetSnapshotUri；僅在設備回傳 URI 時視為已取得快照位址。
    /// </summary>
    public async Task<OnvifCapabilityDiagnostics> ProbeCapabilityDiagnosticsAsync(
        CancellationToken cancellationToken = default,
        string? snapshotProfileToken = null)
    {
        await ProbeCapabilityAsync("PTZ", EnsurePtzCapabilityAsync, ex => _ptzProbeError = ex.Message, cancellationToken).ConfigureAwait(false);
        await ProbeCapabilityAsync("IO", EnsureIoCapabilityAsync, ex => _ioProbeError = ex.Message, cancellationToken).ConfigureAwait(false);
        await ProbeCapabilityAsync("Events", EnsureEventCapabilityAsync, ex => _eventProbeError = ex.Message, cancellationToken).ConfigureAwait(false);
        await ProbeCapabilityAsync("Imaging", EnsureImagingCapabilityAsync, ex => _imagingProbeError = ex.Message, cancellationToken).ConfigureAwait(false);

        string? snapshotUri = null;
        string? snapshotError = null;
        if (!string.IsNullOrWhiteSpace(snapshotProfileToken))
        {
            (snapshotUri, snapshotError) = await ProbeSnapshotUriAsync(snapshotProfileToken, cancellationToken).ConfigureAwait(false);
        }

        return CreateCapabilityDiagnosticsSnapshot(snapshotProfileToken, snapshotUri, snapshotError);
    }

    private async Task<(string? Uri, string? Error)> ProbeSnapshotUriAsync(string profileToken, CancellationToken cancellationToken)
    {
        try
        {
            await EnsureMediaXAddrAsync(cancellationToken).ConfigureAwait(false);
            var body = await PostAsync(
                new XElement(Trt + "GetSnapshotUri",
                    new XElement(Trt + "ProfileToken", profileToken)),
                MediaXAddr,
                TrtAction("GetSnapshotUri"), cancellationToken).ConfigureAwait(false);

            var uri = DescendantAnyNs(body, "Uri");
            if (uri is not null && !string.IsNullOrWhiteSpace(uri.Value))
            {
                return (NormalizeUriHost(uri.Value, DeviceXAddr), null);
            }

            return (null, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (OnvifException ex)
        {
            return (null, ex.Message);
        }
        catch (Exception ex)
        {
            return (null, new OnvifException(OnvifErrorCode.BadResponse, $"Snapshot probe failed: {ex.Message}", ex).Message);
        }
    }

    private static async Task ProbeCapabilityAsync(
        string name,
        Func<CancellationToken, Task> probe,
        Action<OnvifException> setError,
        CancellationToken cancellationToken)
    {
        try
        {
            await probe(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (OnvifException ex)
        {
            setError(ex);
        }
        catch (Exception ex)
        {
            setError(new OnvifException(OnvifErrorCode.BadResponse, $"{name} probe failed: {ex.Message}", ex));
        }
    }

    /// <summary>取得設備基本資訊與系統時間。</summary>
    public async Task<OnvifDeviceInfo> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        var body = await PostAsync(
            new XElement(Td + "GetDeviceInformation"), null,
            TdAction("GetDeviceInformation"), cancellationToken);

        var info = DescendantAnyNs(body, "GetDeviceInformationResponse");
        var dateTimeUtc = await GetSystemDateTimeUtcAsync(cancellationToken);

        return new OnvifDeviceInfo
        {
            Manufacturer = (string?)info?.ElementAnyNs("Manufacturer") ?? string.Empty,
            Model = (string?)info?.ElementAnyNs("Model") ?? string.Empty,
            FirmwareVersion = (string?)info?.ElementAnyNs("FirmwareVersion") ?? string.Empty,
            SerialNumber = (string?)info?.ElementAnyNs("SerialNumber") ?? string.Empty,
            HardwareId = (string?)info?.ElementAnyNs("HardwareId") ?? string.Empty,
            SystemDateTimeUtc = dateTimeUtc?.UtcDateTime,
        };
    }

    /// <summary>取得系統日期時間（UTC）；失敗回傳 null——僅證據輔助，不阻斷流程。</summary>
    public async Task<DateTimeOffset?> GetSystemDateTimeUtcAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var body = await PostAsync(
                new XElement(Td + "GetSystemDateAndTime"), null,
                TdAction("GetSystemDateAndTime"), cancellationToken);

            return TryReadUtcDateTime(body);
        }
        catch (OnvifException)
        {
            return null;
        }
    }

    /// <summary>
    /// 由 GetSystemDateAndTimeResponse 取出設備 UTC 時間；缺少欄位或格式異常時回傳 null。
    /// 內部走 PostAsync 的時鐘校正路徑時不可拋例外，故在此容忍缺漏欄位。
    /// </summary>
    internal static DateTimeOffset? TryReadUtcDateTime(XElement body)
    {
        var utc = DescendantAnyNs(body, "UTCDateTime");
        var date = utc?.ElementAnyNs("Date");
        var time = utc?.ElementAnyNs("Time");
        if (date is null || time is null)
        {
            return null;
        }

        var year = ParseInt32((string?)date.ElementAnyNs("Year"));
        var month = ParseInt32((string?)date.ElementAnyNs("Month"));
        var day = ParseInt32((string?)date.ElementAnyNs("Day"));
        var hour = ParseInt32((string?)time.ElementAnyNs("Hour"));
        var minute = ParseInt32((string?)time.ElementAnyNs("Minute"));
        var second = ParseInt32((string?)time.ElementAnyNs("Second"));
        if (month is < 1 or > 12 || day is < 1 or > 31 || hour > 23 || minute > 59 || second > 60)
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(year, month, day, hour, minute, Math.Min(second, 59), TimeSpan.Zero);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// 遠端重啟設備（ONVIF <c>SystemReboot</c>）；回傳設備回應的訊息文字（多為空字串）。
    ///
    /// <para>
    /// 重啟會中斷該設備所有頻道的畫面與錄影，屬破壞性命令，故 <c>retryable: false</c>：
    /// 網路層重試等同於對現場設備連續下令，語意上不該自動重送。
    /// </para>
    /// </summary>
    public async Task<string> RebootAsync(CancellationToken cancellationToken = default)
    {
        var body = await PostAsync(
            new XElement(Td + "SystemReboot"), null,
            TdAction("SystemReboot"), cancellationToken, retryable: false);

        return (string?)DescendantAnyNs(body, "SystemRebootResponse")?.ElementAnyNs("Message") ?? string.Empty;
    }

    /// <summary>韌體檔案大小上限（256 MiB）。超過即拒絕，避免把整顆檔案 base64 進 SOAP 而耗盡記憶體。</summary>
    public const int MaxFirmwareBytes = 256 * 1024 * 1024;

    /// <summary>
    /// 遠端升級韌體（ONVIF <c>StartFirmwareUpgrade</c>，將韌體以 base64 內嵌於 <c>Upload</c>）。
    ///
    /// <para>
    /// 多數設備升級完成後仍需重啟才會套用，呼叫端應在成功後另行呼叫 <see cref="RebootAsync"/>。
    /// 這是破壞性且不可逆的命令（刷錯檔可能讓設備失聯），故 <c>retryable: false</c>。
    /// </para>
    /// <para>
    /// 部分設備的 <c>Upload</c> 要求 MTOM/XOP 附件而非內嵌 base64；本實作採後者
    /// （ONVIF 規格允許、相容性較廣）。若設備回 Fault，屬該設備實作差異，不是封包錯誤。
    /// </para>
    /// </summary>
    public async Task StartFirmwareUpgradeAsync(byte[] firmware, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(firmware);
        if (firmware.Length == 0)
        {
            throw new ArgumentException("韌體檔案為空。", nameof(firmware));
        }

        if (firmware.Length > MaxFirmwareBytes)
        {
            throw new ArgumentException(
                $"韌體檔案過大（{firmware.Length} 位元組，上限 {MaxFirmwareBytes}）。", nameof(firmware));
        }

        _ = await PostAsync(
            new XElement(Td + "StartFirmwareUpgrade",
                new XElement(Td + "Upload", Convert.ToBase64String(firmware))),
            null,
            TdAction("StartFirmwareUpgrade"),
            cancellationToken,
            retryable: false);
    }

    /// <summary>
    /// 取得媒體 Profile（含 VideoEncoderConfiguration 之解析度／編碼資訊與 RTSP 位址）。
    /// 串流位址解析受 <see cref="OnvifClientOptions.StreamUriBudget"/> 與
    /// <see cref="OnvifClientOptions.MaxStreamUris"/> 保護；未解析者可稍後以
    /// <see cref="GetStreamUriAsync"/> 單獨取得。
    /// </summary>
    public async Task<IReadOnlyList<OnvifProfile>> GetProfilesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureMediaXAddrAsync(cancellationToken);
        var body = await PostAsync(
            new XElement(Trt + "GetProfiles"), MediaXAddr,
            TrtAction("GetProfiles"), cancellationToken);

        var parsed = ParseProfiles(body);
        if (parsed.Count == 0)
        {
            return [];
        }

        foreach (var profile in parsed)
        {
            if (profile.PtzNodeToken.Length > 0)
            {
                _ptzNodesByProfile[profile.Token] = profile.PtzNodeToken;
            }
        }

        var streamUris = new Dictionary<string, string>(parsed.Count, StringComparer.Ordinal);
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            budget.CancelAfter(_options.StreamUriBudget);

            var resolved = 0;
            foreach (var profile in parsed)
            {
                if (resolved >= _options.MaxStreamUris || budget.IsCancellationRequested)
                {
                    break;
                }

                var uri = await TryGetStreamUriAsync(profile.Token, budget.Token);
                if (!string.IsNullOrEmpty(uri))
                {
                    streamUris[profile.Token] = uri;
                    resolved++;
                }
            }
        }

        var classified = OnvifProfileSelection.Classify(
            parsed.Select(profile => new OnvifProfile
            {
                Token = profile.Token,
                Name = profile.Name,
                Width = profile.Width,
                Height = profile.Height,
                Encoding = profile.Encoding,
                VideoSourceToken = profile.VideoSourceToken,
                PtzNodeToken = profile.PtzNodeToken,
                Role = profile.Role,
                StreamUri = streamUris.GetValueOrDefault(profile.Token) ?? string.Empty,
            }));

        return OnvifProfileSelection.Order(classified);
    }

    /// <summary>取得指定 Profile 之 RTSP 串流位址（首次呼叫前先解析 Media 服務位址）。</summary>
    public async Task<string?> GetStreamUriAsync(string profileToken, CancellationToken cancellationToken = default)
    {
        await EnsureMediaXAddrAsync(cancellationToken);
        try
        {
            var body = await PostAsync(
                new XElement(Trt + "GetStreamUri",
                    new XElement(Trt + "StreamSetup",
                        new XElement(Ts + "Stream", "RTP-Unicast"),
                        new XElement(Ts + "Transport",
                            new XElement(Ts + "Protocol", "RTSP"))),
                    new XElement(Trt + "ProfileToken", profileToken)),
                MediaXAddr,
                TrtAction("GetStreamUri"), cancellationToken);

            var uri = DescendantAnyNs(body, "Uri");
            if (uri is not null)
            {
                // 設備可能回傳主機名而非 IP——替換為本服務連線之 IP
                return NormalizeUriHost(uri.Value, DeviceXAddr);
            }
        }
        catch (OnvifException)
        {
        }

        return null;
    }

    /// <summary>
    /// 取得指定 Profile 的快照 URI（ONVIF Media GetSnapshotUri）。
    /// 僅在設備回傳非空 URI 時回傳正規化後的位址；設備不支援、回傳空值或發生錯誤時回傳 null，不猜測。
    /// </summary>
    public async Task<string?> GetSnapshotUriAsync(string profileToken, CancellationToken cancellationToken = default)
    {
        var (uri, _) = await ProbeSnapshotUriAsync(profileToken, cancellationToken).ConfigureAwait(false);
        return uri;
    }

    /// <summary>PTZ 能力解析診斷記錄（%TEMP%\helivms-onvif-ptz.log），供實機排查「不支援 PTZ」無線索時使用。</summary>
    internal static string PtzDiagnosticLogPath { get; } =
        Path.Combine(Path.GetTempPath(), "helivms-onvif-ptz.log");

    private static void LogPtz(string message)
    {
        try
        {
            // 有界日誌：現場一個月累到 1.7 MB（每天最多一萬行的解析循環）。診斷記錄只需要
            // 最近這段時間的行為，無界的檔案只會越長越難看。
            HeliVMS.Shared.BoundedFileLog.Append(
                PtzDiagnosticLogPath,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}",
                512 * 1024);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 跨實例的 PTZ 能力快取（device XAddr → 解析結果）。PTZ 的 HTTP 進入點
    /// （Web API 每條命令、巡邏）都會 <c>new OnvifDeviceService</c>，而
    /// <see cref="EnsurePtzCapabilityAsync"/> 原本只在單一實例內記住解析結果——
    /// 實測現場一天 2328 次 resolve（每一次都是 GetCapabilities ＋ GetNodes 驗證的
    /// 2–4 個 HTTP 往返），慢的公網攝影機上每條搖桿命令因此多等 1–2 秒。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 快取內容含<b>選定的 WSDL 命名空間</b>：ver20-only 設備（實測 VIVOTEK 快速球）的
    /// 命名空間是驗證時才判定出來的，只快取 XAddr 的話，新實例會退回 ver10 送動作而
    /// 整批失敗。TTL 兜底處理攝影機換位址／重啟的少數情況；「不支援 PTZ」的判定
    /// 一併快取——不支援就是支援的常態，每條命令重新探測同樣是白付的往返。
    /// </para>
    /// </remarks>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string PtzXAddr, string Wsdl, DateTime ResolvedUtc)>
        PtzCapabilityCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 行程級共用的 ONVIF 連線池 handler。攝影機位址常用 DHCP，連線池生命週期
    /// 確保位址變動會被重新解析，而不是抱著一條死連線。
    /// </summary>
    private static readonly System.Net.Http.SocketsHttpHandler SharedHandler = new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    };

    /// <summary>逾時相同的實例共用同一個 <see cref="HttpClient"/>（見建構式的說明）。</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, HttpClient>
        SharedClientsByTimeout = new();

    /// <summary>本行程已建立的 HttpClient 總數（測試用遙測；正式路徑應該是 1，不是每實例一個）。</summary>
    internal static int HttpClientCreatedCount;

    /// <summary>清空測試遙測（測試之間互不繼承）。</summary>
    internal static void ResetHttpClientTelemetryForTests() => HttpClientCreatedCount = 0;

    /// <summary>能力快取的效期。internal 可寫僅供測試（壓成 0 驗證「逾期後重新解析」）。</summary>
    internal static TimeSpan PtzCapabilityTtl { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>清空能力快取（測試用）：測試之間不得互相繼承解析結果。</summary>
    internal static void ResetPtzCapabilityCacheForTests() => PtzCapabilityCache.Clear();

    private static string Show(string? xAddr) => string.IsNullOrEmpty(xAddr) ? "(none)" : xAddr;

    /// <summary>確保已解析 PTZ 服務位址（GetCapabilities Category=All，再回退 Category=PTZ）。</summary>
    public async Task EnsurePtzCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (PtzXAddr is not null)
        {
            return;
        }

        var cacheKey = DeviceXAddr;
        if (PtzCapabilityCache.TryGetValue(cacheKey, out var cached) &&
            DateTime.UtcNow - cached.ResolvedUtc < PtzCapabilityTtl)
        {
            PtzXAddr = cached.PtzXAddr;
            _ptzWsdl = cached.Wsdl.Length > 0 ? cached.Wsdl : Tptz;
            return;
        }

        await _capabilityLock.WaitAsync(cancellationToken);
        try
        {
            if (PtzXAddr is not null)
            {
                return;
            }

            var xAddr = await TryResolveCapabilityAsync("PTZ", ["All", "PTZ"], cancellationToken);
            LogPtz($"resolve begin device={DeviceXAddr}");
            LogPtz($"GetCapabilities PTZ -> {Show(xAddr)}");
            if (string.IsNullOrEmpty(xAddr))
            {
                xAddr = await TryResolveServiceAsync("ptz/wsdl", cancellationToken);
                LogPtz($"GetServices ptz -> {Show(xAddr)}");
            }

            if (string.IsNullOrEmpty(xAddr))
            {
                // 不支援 GetCapabilities／GetServices 之設備：探測常見 PTZ 路徑。
                // 以 GetNodes（ver10 定義、無參數）探測；不可用 GetPresets 帶空 ProfileToken，
                // 部分設備（含 VIVOTEK）會因無效 profile 回 Fault 而使可用路徑被略過。
                xAddr = await ProbeServicePathAsync(
                    OnvifEndpointResolver.PtzServicePaths,
                    new XElement(_ptzWsdl + "GetNodes"),
                    TptzAction("GetNodes"),
                    cancellationToken);
                LogPtz($"probe ptz paths -> {Show(xAddr)}");
            }

            PtzXAddr = xAddr ?? string.Empty;
            _ptzProbeError = null;

            // 僅有 XAddr 並不足以證明 PTZ 可用：部分實機（實測 VIVOTEK SD9368-EHL FW 1.2201.35.01）
            // 會宣告 PTZ 服務，卻對所有 PTZ 動作回 ter:Namespace。此處實際驗證一次，
            // 不可用時清空位址讓 HasPtz 為 false，避免 UI 提供無法使用的 PTZ 功能。
            if (PtzXAddr.Length > 0 && !await VerifyPtzEndpointAsync(PtzXAddr, cancellationToken))
            {
                LogPtz($"verify failed at {PtzXAddr} -> HasPtz=false");
                _ptzProbeError = "PTZ endpoint verification failed.";
                PtzXAddr = string.Empty;
            }
            else
            {
                LogPtz($"resolved PtzXAddr={Show(PtzXAddr)} HasPtz={PtzXAddr.Length > 0}");
            }

            // 解析結果（含「不支援」）跨實例快取：Web API 每條 PTZ 命令都是新實例，
            // 沒有這裡的話每次命令都重付 2–4 個 HTTP 往返（實測一天 2328 次 resolve）。
            PtzCapabilityCache[cacheKey] = (PtzXAddr, _ptzWsdl.ToString(), DateTime.UtcNow);
        }
        finally
        {
            _capabilityLock.Release();
        }
    }

    /// <summary>
    /// 驗證 PTZ 端點可用性並判定其 WSDL 版本：先以 ver10 送 GetNodes（無參數、最小化相依），
    /// 若設備以 Namespace 錯誤拒絕（ONVIF PTZ 服務自 2.x 起改用 ver20，實測 VIVOTEK 快速球），
    /// 再以 ver20 重試。成功者即為後續所有 PTZ 動作使用的命名空間。
    /// 暫時性錯誤（逾時／連線）不視為不支援，保留端點讓實際操作回報真實錯誤，避免誤記為無 PTZ。
    /// </summary>
    private async Task<bool> VerifyPtzEndpointAsync(string ptzXAddr, CancellationToken cancellationToken)
    {
        // 先 ver10（舊設備），再 ver20（ONVIF PTZ 服務規格 2.x 起之命名空間）。
        // 以 ver10 對 ver20-only 設備送 GetNodes 會回 Namespace Error，誤判為不支援 PTZ 而關閉 UI。
        foreach (var ns in new[] { Tptz, Tptz20 })
        {
            // 先切換命名空間再送出，讓 SOAP 封套的 tptz 前綴宣告與 body 元素一致。
            _ptzWsdl = ns;
            try
            {
                _ = await PostAsync(
                    new XElement(ns + "GetNodes"),
                    ptzXAddr,
                    $"{ns.NamespaceName}/GetNodes",
                    cancellationToken,
                    retryable: false);
                LogPtz($"verify GetNodes ok ({ns.NamespaceName})");
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OnvifException ex) when (ex.IsTransient)
            {
                // 暫時性錯誤保留端點：以當下嘗試之命名空間為預設，讓實際操作回報真實錯誤。
                LogPtz($"verify transient {ex.Code}: {ex.Message} ({ns.NamespaceName})");
                return true;
            }
            catch (OnvifException ex)
            {
                LogPtz($"verify fault {ex.Code}: {ex.Message} ({ns.NamespaceName})");
            }
        }

        return false;
    }

    /// <summary>取得 PTZ 目前位置（GetStatus）。</summary>
    public async Task<PtzStatus> GetPtzStatusAsync(string profileToken, CancellationToken cancellationToken = default)
    {
        var body = await PostPtzAsync("GetStatus", profileToken, node =>
            new XElement(_ptzWsdl + "GetStatus",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node),
            cancellationToken);

        var position = DescendantAnyNs(body, "Position");
        return ParsePtzStatus(position ?? DescendantAnyNs(body, "PTZStatus"));
    }

    /// <summary>
    /// 送出 PTZ 動作。NodeToken 在 ptz.wsdl 中為選用元素，但部分實機（實測 VIVOTEK SD9368-EHL）
    /// 會回 ter:Namespace 拒絕；此時自動改為不帶 NodeToken 重試一次，並記住結果避免後續重複失敗。
    /// </summary>
    private async Task<XElement> PostPtzAsync(
        string action,
        string profileToken,
        Func<XElement?, XElement> buildAction,
        CancellationToken cancellationToken,
        bool retryable = true)
    {
        var xAddr = await RequirePtzAsync(cancellationToken);
        var node = _ptzNodeTokenRejected ? null : PtzNodeElement(profileToken);

        try
        {
            return await PostAsync(buildAction(node), xAddr, TptzAction(action), cancellationToken, retryable);
        }
        catch (OnvifException ex) when (node is not null && IsNodeTokenRejected(ex))
        {
            _ptzNodeTokenRejected = true;
            return await PostAsync(buildAction(null), xAddr, TptzAction(action), cancellationToken, retryable);
        }
    }

    /// <summary>判斷設備是否因不支援選用元素（如 NodeToken）而回錯。</summary>
    private static bool IsNodeTokenRejected(OnvifException ex) =>
        ex.FaultCode is { } code &&
        (code.EndsWith("Namespace", StringComparison.OrdinalIgnoreCase) ||
         code.EndsWith("ActionNotSupported", StringComparison.OrdinalIgnoreCase) ||
         code.EndsWith("InvalidArg", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 產生 PTZ 請求的 NodeToken 元素（置於 ProfileToken 之後，符合 ptz.wsdl 元素順序）。
    /// 需先呼叫 <see cref="GetProfilesAsync"/> 取得 PTZConfiguration/NodeToken；未取得時回傳 null，
    /// 由設備自行套用預設節點（單節點攝影機可正常運作）。
    /// </summary>
    private XElement? PtzNodeElement(string profileToken)
    {
        if (string.IsNullOrWhiteSpace(profileToken))
        {
            return null;
        }

        return _ptzNodesByProfile.TryGetValue(profileToken, out var nodeToken) && nodeToken.Length > 0
            ? new XElement(_ptzWsdl + "NodeToken", nodeToken)
            : null;
    }

    /// <summary>確認 PTZ 服務可用；不支援時回傳可顯示之型別化錯誤。</summary>
    private async Task<string> RequirePtzAsync(CancellationToken cancellationToken)
    {
        await EnsurePtzCapabilityAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(PtzXAddr))
        {
            throw OnvifException.NotSupported("設備不支援 ONVIF PTZ。");
        }

        return PtzXAddr;
    }

    /// <summary>連續移動（Velocity 各軸 -1..1；約 4 秒後自動停止，避免設備持續運轉）。</summary>
    public async Task ContinuousMoveAsync(
        string profileToken,
        double pan,
        double tilt,
        double zoom,
        CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("ContinuousMove", profileToken, node =>
            new XElement(_ptzWsdl + "ContinuousMove",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "Velocity",
                    new XElement(Ts + "PanTilt",
                        new XAttribute("x", pan.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        new XAttribute("y", tilt.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    new XElement(Ts + "Zoom",
                        new XAttribute("x", zoom.ToString(System.Globalization.CultureInfo.InvariantCulture)))),
                new XElement(_ptzWsdl + "Timeout", "PT4S")),
            cancellationToken, retryable: false);
    }

    /// <summary>停止 PTZ 移動（PanTilt＋Zoom 都停止）。</summary>
    public async Task StopPtzAsync(string profileToken, CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("Stop", profileToken, node =>
            new XElement(_ptzWsdl + "Stop",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "PanTilt", "true"),
                new XElement(_ptzWsdl + "Zoom", "true")),
            cancellationToken, retryable: false);
    }

    /// <summary>Imaging 服務位址（首次呼叫影像調整前以 GetCapabilities／GetServices 解析）。</summary>
    public string? ImagingXAddr { get; private set; }

    /// <summary>設備是否具備 ONVIF Imaging（需先呼叫 <see cref="EnsureImagingCapabilityAsync"/>）。</summary>
    public bool HasImaging => !string.IsNullOrWhiteSpace(ImagingXAddr);

    /// <summary>
    /// 確保已解析 Imaging 服務位址（GetCapabilities Category=Imaging／All，再回退 GetServices）。
    /// </summary>
    /// <remarks>
    /// 解析不到就留空字串（<see cref="HasImaging"/> 為 false）：不支援的設備要在 UI 如實回報，
    /// 不能假裝有影像調整。與 PTZ 不同，這裡不做路徑探測——Imaging 的 XAddr 沒有業界慣例路徑，
    /// 猜錯只會拿到一連串 404。
    /// </remarks>
    public async Task EnsureImagingCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (ImagingXAddr is not null)
        {
            return;
        }

        await _capabilityLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (ImagingXAddr is not null)
            {
                return;
            }

            var xAddr = await TryResolveCapabilityAsync("Imaging", ["All", "Imaging"], cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(xAddr))
            {
                xAddr = await TryResolveServiceAsync("imaging/wsdl", cancellationToken).ConfigureAwait(false);
            }

            ImagingXAddr = xAddr ?? string.Empty;
        }
        finally
        {
            _capabilityLock.Release();
        }
    }

    /// <summary>
    /// 讀取影像參數（GetImagingSettings；<paramref name="videoSourceToken"/> 是影像來源 token，
    /// 取自 profile 的 <see cref="OnvifProfile.VideoSourceToken"/>）。
    /// </summary>
    public async Task<OnvifImagingSettings> GetImagingSettingsAsync(
        string videoSourceToken,
        CancellationToken cancellationToken = default)
    {
        var xAddr = await RequireImagingAsync(cancellationToken).ConfigureAwait(false);
        var body = await PostAsync(
            OnvifImagingXml.BuildGetSettings(videoSourceToken),
            xAddr,
            OnvifImagingXml.Imaging.NamespaceName + "/GetImagingSettings",
            cancellationToken).ConfigureAwait(false);
        return OnvifImagingXml.ParseSettings(body);
    }

    /// <summary>
    /// 讀取影像參數的可調範圍（§51 GetOptions；設備沒回報的欄位為 null，不猜測）。
    /// </summary>
    public async Task<OnvifImagingOptions> GetImagingOptionsAsync(
        string videoSourceToken,
        CancellationToken cancellationToken = default)
    {
        var xAddr = await RequireImagingAsync(cancellationToken).ConfigureAwait(false);
        var body = await PostAsync(
            OnvifImagingXml.BuildGetOptions(videoSourceToken),
            xAddr,
            OnvifImagingXml.Imaging.NamespaceName + "/GetOptions",
            cancellationToken).ConfigureAwait(false);
        return OnvifImagingXml.ParseOptions(body);
    }

    /// <summary>寫入影像參數（SetImagingSettings；只送有值的欄位，null 不改）。</summary>
    public async Task SetImagingSettingsAsync(
        string videoSourceToken,
        OnvifImagingSettings settings,
        CancellationToken cancellationToken = default)
    {
        var xAddr = await RequireImagingAsync(cancellationToken).ConfigureAwait(false);
        _ = await PostAsync(
            OnvifImagingXml.BuildSetSettings(videoSourceToken, settings),
            xAddr,
            OnvifImagingXml.Imaging.NamespaceName + "/SetImagingSettings",
            cancellationToken,
            retryable: false).ConfigureAwait(false);
    }

    /// <summary>確認 Imaging 服務可用；不支援時回傳可顯示之型別化錯誤。</summary>
    private async Task<string> RequireImagingAsync(CancellationToken cancellationToken)
    {
        await EnsureImagingCapabilityAsync(cancellationToken).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(ImagingXAddr)
            ? throw OnvifException.NotSupported("設備不支援 ONVIF Imaging（影像調整）。")
            : ImagingXAddr;
    }

    /// <summary>取得全部 PTZ 預設點。</summary>
    public async Task<IReadOnlyList<PtzPreset>> GetPtzPresetsAsync(string profileToken, CancellationToken cancellationToken = default)
    {
        var body = await PostPtzAsync("GetPresets", profileToken, node =>
            new XElement(_ptzWsdl + "GetPresets",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node),
            cancellationToken);

        var presets = new List<PtzPreset>();
        foreach (var preset in DescendantsAnyNs(body, "Preset"))
        {
            var token = (string?)preset.Attribute("token") ?? string.Empty;
            if (token.Length == 0)
            {
                continue;
            }

            presets.Add(new PtzPreset
            {
                Token = token,
                Name = (string?)preset.ElementAnyNs("Name") ?? token,
            });
        }

        return presets;
    }

    /// <summary>移至指定預設點（GotoPreset）。</summary>
    public async Task GotoPtzPresetAsync(string profileToken, string presetToken, CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("GotoPreset", profileToken, node =>
            new XElement(_ptzWsdl + "GotoPreset",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "PresetToken", presetToken)),
            cancellationToken, retryable: false);
    }

    /// <summary>絕對移動（AbsoluteMove：設定絕對 Pan/Tilt/Zoom 位置）。</summary>
    public async Task AbsoluteMoveAsync(
        string profileToken,
        double pan,
        double tilt,
        double zoom,
        CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("AbsoluteMove", profileToken, node =>
            new XElement(_ptzWsdl + "AbsoluteMove",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "Position",
                    new XElement(Ts + "PanTilt",
                        new XAttribute("x", pan.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        new XAttribute("y", tilt.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    new XElement(Ts + "Zoom",
                        new XAttribute("x", zoom.ToString(System.Globalization.CultureInfo.InvariantCulture))))),
            cancellationToken, retryable: false);
    }

    /// <summary>
    /// 相對移動（RelativeMove：以目前位置為基準位移固定的 Pan/Tilt/Zoom 量，設備自行停止）。
    /// 與 ContinuousMove 不同，不需要另外送 Stop，因此不受「Stop 比移動請求晚到」的競態影響；
    /// 相機處理 SOAP 較慢時，ContinuousMove 的實際位移會被往返延遲拉長，RelativeMove 則固定為一步。
    /// </summary>
    public async Task RelativeMoveAsync(
        string profileToken,
        double pan,
        double tilt,
        double zoom,
        CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("RelativeMove", profileToken, node =>
            new XElement(_ptzWsdl + "RelativeMove",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "Translation",
                    new XElement(Ts + "PanTilt",
                        new XAttribute("x", pan.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        new XAttribute("y", tilt.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                    new XElement(Ts + "Zoom",
                        new XAttribute("x", zoom.ToString(System.Globalization.CultureInfo.InvariantCulture))))),
            cancellationToken, retryable: false);
    }

    /// <summary>返回 Home 位置（GotoHomePosition）。</summary>
    public async Task HomeAsync(string profileToken, CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("GotoHomePosition", profileToken, node =>
            new XElement(_ptzWsdl + "GotoHomePosition",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node),
            cancellationToken, retryable: false);
    }

    /// <summary>移除 PTZ 預設點（RemovePreset）。</summary>
    public async Task RemovePtzPresetAsync(
        string profileToken,
        string presetToken,
        CancellationToken cancellationToken = default)
    {
        _ = await PostPtzAsync("RemovePreset", profileToken, node =>
            new XElement(_ptzWsdl + "RemovePreset",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "PresetToken", presetToken)),
            cancellationToken, retryable: false);
    }

    /// <summary>
    /// 將目前位置儲存為預設點（SetPreset），回傳預設點 Token；
    /// 帶 <paramref name="presetToken"/> 時<b>覆寫那一個既有預設點的位置</b>。
    /// </summary>
    /// <remarks>
    /// 帶 Token 的 SetPreset 是 ONVIF 規範裡「把預設點移到目前位置」的正式做法，也是參考機
    /// （QCV8001）PTZ 面板「儲存位置」按鈕的行為：操作員微調畫面之後要更新原本那一個預設點，
    /// 而不是再新增一個同名／編號一直長大的預設點——巡邏與圖控照的是同一個 Token，
    /// 新增一個等於讓既有的規則全部指到舊位置。
    /// </remarks>
    public async Task<string> SetPtzPresetAsync(
        string profileToken,
        string presetName,
        string? presetToken = null,
        CancellationToken cancellationToken = default)
    {
        var body = await PostPtzAsync("SetPreset", profileToken, node =>
            new XElement(_ptzWsdl + "SetPreset",
                new XElement(_ptzWsdl + "ProfileToken", profileToken),
                node,
                new XElement(_ptzWsdl + "PresetName", presetName),
                string.IsNullOrWhiteSpace(presetToken)
                    ? null
                    : new XElement(_ptzWsdl + "PresetToken", presetToken)),
            cancellationToken, retryable: false);

        return (string?)DescendantAnyNs(body, "PresetToken") ?? string.Empty;
    }

    /// <summary>
    /// 確保已解析 DeviceIO 服務位址（GetCapabilities Category=DeviceIO／All，再回退 GetServices，
    /// 最後探測常見路徑）。與 PTZ 一樣，僅有 XAddr 不足以證明可用，故實際以 GetDigitalInputs 驗證一次。
    /// </summary>
    public async Task EnsureIoCapabilityAsync(CancellationToken cancellationToken = default)
    {
        if (IoXAddr is not null)
        {
            return;
        }

        await _capabilityLock.WaitAsync(cancellationToken);
        try
        {
            if (IoXAddr is not null)
            {
                return;
            }

            var xAddr = await TryResolveCapabilityAsync("DeviceIO", ["DeviceIO", "All"], cancellationToken);
            xAddr ??= await TryResolveServiceAsync("deviceIO/wsdl", cancellationToken);
            if (string.IsNullOrEmpty(xAddr))
            {
                xAddr = await ProbeServicePathAsync(
                    OnvifEndpointResolver.DeviceIoServicePaths,
                    new XElement(Tmd + "GetDigitalInputs"),
                    TmdAction("GetDigitalInputs"),
                    cancellationToken);
            }

            IoXAddr = xAddr ?? string.Empty;
            _ioProbeError = null;
        }
        finally
        {
            _capabilityLock.Release();
        }
    }

    /// <summary>
    /// 列出攝影機的數位輸入（alarm in）。ONVIF 只在 DeviceIO 服務提供；未支援時回傳可顯示之型別化錯誤。
    /// </summary>
    public async Task<IReadOnlyList<OnvifDigitalInput>> GetDigitalInputsAsync(CancellationToken cancellationToken = default)
    {
        var xAddr = await RequireIoAsync(cancellationToken);
        var body = await PostAsync(
            new XElement(Tmd + "GetDigitalInputs"),
            xAddr,
            TmdAction("GetDigitalInputs"),
            cancellationToken);

        var inputs = new List<OnvifDigitalInput>();
        foreach (var element in DescendantsAnyNs(body, "DigitalInputs"))
        {
            var token = ((string?)element.Attribute("token") ?? string.Empty).Trim();
            if (token.Length == 0)
            {
                continue;
            }

            inputs.Add(new OnvifDigitalInput
            {
                Token = token,
                Id = ParseInt32((string?)element.ElementAnyNs("Id")),
                Name = ((string?)element.ElementAnyNs("Name") ?? token).Trim(),
            });
        }

        return inputs;
    }

    /// <summary>
    /// 列出攝影機的繼電器輸出（relay out）。優先走 Device 服務（devicemgmt，最廣泛支援），
    /// 該服務不支援時才回退至 DeviceIO 服務。
    /// </summary>
    public async Task<IReadOnlyList<OnvifRelayOutput>> GetRelayOutputsAsync(CancellationToken cancellationToken = default)
    {
        XElement body;
        try
        {
            body = await PostAsync(new XElement(Td + "GetRelayOutputs"), null, TdAction("GetRelayOutputs"), cancellationToken);
        }
        catch (OnvifException ex) when (ex.Code == OnvifErrorCode.NotSupported)
        {
            var io = await RequireIoAsync(cancellationToken);
            body = await PostAsync(new XElement(Tmd + "GetRelayOutputs"), io, TmdAction("GetRelayOutputs"), cancellationToken);
        }

        var outputs = new List<OnvifRelayOutput>();
        foreach (var element in DescendantsAnyNs(body, "RelayOutputs"))
        {
            var token = ((string?)element.Attribute("token") ?? string.Empty).Trim();
            if (token.Length == 0)
            {
                continue;
            }

            outputs.Add(new OnvifRelayOutput
            {
                Token = token,
                Mode = ((string?)element.ElementAnyNs("Properties")?.ElementAnyNs("Mode")
                    ?? (string?)element.ElementAnyNs("Mode")
                    ?? string.Empty).Trim(),
                Name = ((string?)element.ElementAnyNs("Name") ?? token).Trim(),
            });
        }

        return outputs;
    }

    /// <summary>
    /// 切換攝影機繼電器輸出狀態（SetRelayOutputState）。<paramref name="active"/>＝true 送 active（閉合），
    /// false 送 inactive（斷開）。與列出時相同：優先 Device 服務，不支援時回退 DeviceIO。
    /// </summary>
    public async Task SetRelayOutputStateAsync(string relayToken, bool active, CancellationToken cancellationToken = default)
    {
        var state = active ? "active" : "inactive";
        XElement Build() => new(
            Td + "SetRelayOutputState",
            new XElement(Td + "RelayOutputToken", relayToken),
            new XElement(Td + "LogicalState", state));

        try
        {
            _ = await PostAsync(Build(), null, TdAction("SetRelayOutputState"), cancellationToken, retryable: false);
        }
        catch (OnvifException ex) when (ex.Code == OnvifErrorCode.NotSupported)
        {
            var io = await RequireIoAsync(cancellationToken);
            _ = await PostAsync(
                new XElement(Tmd + "SetRelayOutputState",
                    new XElement(Tmd + "RelayOutputToken", relayToken),
                    new XElement(Tmd + "LogicalState", state)),
                io,
                TmdAction("SetRelayOutputState"),
                cancellationToken,
                retryable: false);
        }
    }

    /// <summary>確認 DeviceIO 服務可用；不支援時回傳可顯示之型別化錯誤。</summary>
    private async Task<string> RequireIoAsync(CancellationToken cancellationToken)
    {
        await EnsureIoCapabilityAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(IoXAddr))
        {
            throw OnvifException.NotSupported("設備不支援 ONVIF DeviceIO（無法讀取數位輸入）。");
        }

        return IoXAddr;
    }

    private static PtzStatus ParsePtzStatus(XElement? position)
    {
        var panTilt = position?.Descendants().FirstOrDefault(e => e.Name.LocalName == "PanTilt");
        var zoom = position?.Descendants().FirstOrDefault(e => e.Name.LocalName == "Zoom");
        return new PtzStatus
        {
            Pan = ParseAxis((string?)panTilt?.Attribute("x")),
            Tilt = ParseAxis((string?)panTilt?.Attribute("y")),
            Zoom = ParseAxis((string?)zoom?.Attribute("x")),
        };
    }

    private static double ParseAxis(string? raw)
    {
        if (double.TryParse(
                raw,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var value) &&
            !double.IsNaN(value))
        {
            return value;
        }

        return 0;
    }

    private static List<OnvifProfile> ParseProfiles(XElement body)
    {
        var profiles = new List<OnvifProfile>();
        foreach (var element in DescendantsAnyNs(body, "Profiles"))
        {
            var token = (string?)element.Attribute("token") ?? string.Empty;
            if (token.Length == 0)
            {
                continue;
            }

            var encoder = element.Descendants().FirstOrDefault(e => e.Name.LocalName == "VideoEncoderConfiguration");
            var sourceConfiguration = element.Elements()
                .FirstOrDefault(e => e.Name.LocalName == "VideoSourceConfiguration");
            var ptzConfiguration = element.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "PTZConfiguration");

            profiles.Add(new OnvifProfile
            {
                Token = token,
                Name = (string?)element.ElementAnyNs("Name")
                    ?? (string?)encoder?.ElementAnyNs("Name")
                    ?? (string?)element.ElementAnyNs("VideoSourceConfiguration")?.Attribute("token")
                    ?? token,
                Width = ReadResolution(encoder, "Width"),
                Height = ReadResolution(encoder, "Height"),
                Encoding = ((string?)encoder?.ElementAnyNs("Encoding") ?? string.Empty).Trim(),
                VideoSourceToken = (string?)sourceConfiguration?.Attribute("token") ?? string.Empty,
                PtzNodeToken = ((string?)ptzConfiguration?.ElementAnyNs("NodeToken") ?? string.Empty).Trim(),
            });
        }

        return profiles;
    }

    private static int ParseInt32(string? raw) =>
        int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    /// <summary>
    /// 讀取編碼器解析度。ONVIF 規範將 Width/Height 置於 VideoEncoderConfiguration/Resolution 之下，
    /// 但部分廠商直接掛在編碼器層級，故兩處都取；不回落 VideoSourceConfiguration/Bounds（那是感測器尺寸，
    /// 對縮圖子碼流會顯示錯誤解析度）。
    /// </summary>
    private static int ReadResolution(XElement? encoder, string localName)
    {
        if (encoder is null)
        {
            return 0;
        }

        var resolution = encoder.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Resolution");

        return ParseInt32((string?)resolution?.ElementAnyNs(localName) ?? (string?)encoder.ElementAnyNs(localName));
    }

    private async Task<string?> TryGetStreamUriAsync(string profileToken, CancellationToken cancellationToken)
    {
        try
        {
            return await GetStreamUriAsync(profileToken, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (OnvifException)
        {
            // 單一 profile 失敗不影響其餘（部分 NVR 之無效／停用 profile 會回 Fault）。
            return null;
        }
    }

    /// <summary>將設備回傳之 RTSP 主機名替換為連線用 IP（避免 DNS 不可解析）。</summary>
    private static string NormalizeUriHost(string value, string deviceXAddr)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed))
        {
            return value;
        }

        if (!Uri.TryCreate(deviceXAddr, UriKind.Absolute, out var device) ||
            parsed.Host.Equals(device.Host, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        return new UriBuilder(parsed) { Host = device.Host }.Uri.AbsoluteUri;
    }

    private async Task EnsureMediaXAddrAsync(CancellationToken cancellationToken)
    {
        if (MediaXAddr is not null)
        {
            return;
        }

        await _capabilityLock.WaitAsync(cancellationToken);
        try
        {
            if (MediaXAddr is not null)
            {
                return;
            }

            var xAddr = await TryResolveCapabilityAsync("Media", ["Media", "All"], cancellationToken);
            xAddr ??= await TryResolveServiceAsync("ver10/media/wsdl", cancellationToken);
            if (string.IsNullOrEmpty(xAddr))
            {
                // 不支援（或回應不含）GetCapabilities／GetServices 之設備：實際探測常見 Media 路徑
                xAddr = await ProbeServicePathAsync(
                    OnvifEndpointResolver.MediaServicePaths,
                    new XElement(Trt + "GetProfiles"),
                    TrtAction("GetProfiles"),
                    cancellationToken);
            }

            if (string.IsNullOrEmpty(xAddr))
            {
                throw OnvifException.NotSupported("設備未提供 ONVIF Media 服務，無法取得串流 Profile。");
            }

            MediaXAddr = xAddr;
        }
        finally
        {
            _capabilityLock.Release();
        }
    }

    /// <summary>依序以各 Category 呼叫 GetCapabilities，取出指定能力之 XAddr。</summary>
    private async Task<string?> TryResolveCapabilityAsync(
        string category,
        IReadOnlyList<string> categories,
        CancellationToken cancellationToken)
    {
        foreach (var requested in categories)
        {
            XElement body;
            try
            {
                body = await PostAsync(
                    new XElement(Td + "GetCapabilities", new XElement(Td + "Category", requested)),
                    null,
                    TdAction("GetCapabilities"),
                    cancellationToken);
            }
            catch (OnvifException ex) when (ex.Code is OnvifErrorCode.NotSupported or OnvifErrorCode.DeviceFault or OnvifErrorCode.BadResponse)
            {
                // 部分舊固件僅接受 Category=All，或完全不支援此類別
                continue;
            }

            var xAddr = ReadCapabilityXAddr(body, category);
            if (!string.IsNullOrWhiteSpace(xAddr))
            {
                return OnvifEndpointResolver.NormalizeServiceXAddr(xAddr, DeviceXAddr);
            }
        }

        return null;
    }

    /// <summary>
    /// 以 GetServices（ONVIF 2.x）查詢指定命名空間之服務 XAddr。部分設備的 GetCapabilities
    /// 回應不含 Media／PTZ 節點，卻仍完整支援 GetServices，可作為路徑探測前更可靠的來源。
    /// </summary>
    private async Task<string?> TryResolveServiceAsync(string namespaceFragment, CancellationToken cancellationToken)
    {
        XElement body;
        try
        {
            body = await PostAsync(
                new XElement(Td + "GetServices", new XElement(Td + "IncludeCapability", false)),
                null,
                TdAction("GetServices"),
                cancellationToken);
        }
        catch (OnvifException ex) when (ex.Code is OnvifErrorCode.NotSupported
            or OnvifErrorCode.DeviceFault
            or OnvifErrorCode.BadResponse)
        {
            // 舊固件不支援 GetServices：交由呼叫端回退至路徑探測
            return null;
        }

        foreach (var service in DescendantsAnyNs(body, "Service"))
        {
            var ns = ((string?)service.ElementAnyNs("Namespace") ?? string.Empty).Trim();
            if (!ns.Contains(namespaceFragment, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var xAddr = ((string?)service.ElementAnyNs("XAddr") ?? string.Empty).Trim();
            if (xAddr.Length > 0)
            {
                return OnvifEndpointResolver.NormalizeServiceXAddr(xAddr, DeviceXAddr);
            }
        }

        return null;
    }

    /// <summary>以真實請求探測服務端點候選路徑（回傳第一個可用之 XAddr）。</summary>
    private async Task<string?> ProbeServicePathAsync(
        IReadOnlyList<string> paths,
        XElement probeAction,
        string actionUri,
        CancellationToken cancellationToken)
    {
        foreach (var candidate in OnvifEndpointResolver.BuildServiceCandidates(DeviceXAddr, paths))
        {
            try
            {
                _ = await PostAsync(probeAction, candidate, actionUri, cancellationToken, retryable: false);
                return candidate;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (OnvifException ex) when (ex.Code is OnvifErrorCode.NotSupported
                or OnvifErrorCode.BadResponse
                or OnvifErrorCode.DeviceFault
                or OnvifErrorCode.Connection
                or OnvifErrorCode.Timeout)
            {
            }
        }

        return null;
    }

    /// <summary>由 GetCapabilities 回應中取出指定類別之 XAddr（依元素結構，不受命名空間前綴影響）。</summary>
    internal static string? ReadCapabilityXAddr(XElement body, string category)
    {
        var capabilities = body.Descendants().FirstOrDefault(e => e.Name.LocalName == "Capabilities");
        var node = capabilities?.Elements().FirstOrDefault(e => e.Name.LocalName == category)
            ?? body.Descendants().FirstOrDefault(e => e.Name.LocalName == category);
        if (node is null)
        {
            return null;
        }

        var xAddr = (string?)node.Elements().FirstOrDefault(e => e.Name.LocalName == "XAddr")
            ?? (string?)node.Descendants().FirstOrDefault(e => e.Name.LocalName == "XAddr");
        return string.IsNullOrWhiteSpace(xAddr) ? null : xAddr.Trim();
    }

    private string ResolveUrl(string? actionXAddr)
    {
        var target = actionXAddr ?? DeviceXAddr;
        return target.Length > 0 && target[0] == '/'
            ? new Uri(new Uri(DeviceXAddr), target).AbsoluteUri
            : target;
    }

    private async Task<XElement> PostAsync(
        XElement action,
        string? actionXAddr,
        string actionUri,
        CancellationToken cancellationToken,
        bool retryable = true,
        OnvifWsSecurityMode? authOverride = null,
        bool allowAuthRecovery = true)
    {
        var url = ResolveUrl(actionXAddr);
        var budget = new RetryBudget(retryable ? Math.Max(_options.RetryCount, 0) : 0);
        var authSwitched = false;
        var skewCorrected = false;
        var downgraded = false;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var envelope = BuildEnvelope(action, actionUri, authOverride).ToString(SaveOptions.DisableFormatting);
            using var response = await SendAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, url)
                    {
                        Content = new StringContent(envelope, Encoding.UTF8, "application/soap+xml"),
                    };
                    ApplyAuthorization(request, url);
                    return request;
                },
                url,
                budget,
                cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.ProxyAuthenticationRequired)
            {
                // 廠牌差異：部分設備以 HTTP Digest／Basic 認證（非 WS-Security）
                if (!authSwitched && TryAdoptHttpChallenge(response))
                {
                    authSwitched = true;
                    continue;
                }

                throw OnvifException.Unauthorized(
                    $"設備拒絕認證（HTTP {(int)response.StatusCode}）：請確認帳號與密碼。");
            }

            if (IsTransientStatus(response.StatusCode) && budget.Remaining > 0)
            {
                budget.Remaining--;
                await DelayBeforeRetryAsync(cancellationToken);
                continue;
            }

            var parsed = ParseSoapResponse(text, response.StatusCode);

            if (allowAuthRecovery && IsWsAuthenticationFault(parsed.Fault))
            {
                // 廠牌差異（實測海康）：設備時鐘與主機偏差過大時，正確帳密的 PasswordDigest
                // 也會被判為未授權。先匿名查詢設備時間量測偏差，校正時間戳後重試。
                if (!skewCorrected && await TryMeasureClockSkewAsync(cancellationToken))
                {
                    skewCorrected = true;
                    continue;
                }

                // 廠牌差異：部分設備僅接受 WS-Security PasswordText（Digest 會回認證失敗 Fault）
                if (!downgraded &&
                    _wsSecurityMode == OnvifWsSecurityMode.PasswordDigest &&
                    TryDowngradeToPasswordText())
                {
                    downgraded = true;
                    continue;
                }
            }

            if (parsed.Fault is not null)
            {
                throw MapFault(parsed.Fault);
            }

            return parsed.Body;
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> createRequest,
        string url,
        RetryBudget budget,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            // 每次嘗試皆需新的 HttpRequestMessage（HttpClient 不允許重送同一實例）
            using var request = createRequest();
            try
            {
                return await _http.SendAsync(request, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                if (budget.Remaining <= 0)
                {
                    throw new OnvifException(OnvifErrorCode.Timeout, $"ONVIF 請求逾時：{url}", ex);
                }

                budget.Remaining--;
            }
            catch (HttpRequestException ex)
            {
                if (budget.Remaining <= 0)
                {
                    throw new OnvifException(OnvifErrorCode.Connection, $"無法連線至設備：{url}", ex);
                }

                budget.Remaining--;
            }

            await DelayBeforeRetryAsync(cancellationToken);
        }
    }

    /// <summary>暫時性錯誤之剩餘重試次數（async 方法不可使用 ref 參數，故以類別承載）。</summary>
    private sealed class RetryBudget
    {
        public RetryBudget(int remaining) => Remaining = remaining;

        public int Remaining { get; set; }
    }

    private async Task DelayBeforeRetryAsync(CancellationToken cancellationToken)
    {
        if (_options.RetryDelay > TimeSpan.Zero)
        {
            await Task.Delay(_options.RetryDelay, cancellationToken);
        }
    }

    private void ApplyAuthorization(HttpRequestMessage message, string url)
    {
        if (_username is null || _httpChallenge is null || !AllowsHttpAuth())
        {
            return;
        }

        var value = _httpChallenge.BuildAuthorization(
            HttpMethod.Post.Method,
            new Uri(url).PathAndQuery,
            _username,
            _password ?? string.Empty);
        var separator = value.IndexOf(' ', StringComparison.Ordinal);
        message.Headers.Authorization = separator < 0
            ? new AuthenticationHeaderValue(value)
            : new AuthenticationHeaderValue(value[..separator], value[(separator + 1)..]);
    }

    private bool AllowsHttpAuth() =>
        _options.AuthMode is OnvifAuthMode.Auto or OnvifAuthMode.HttpDigest or OnvifAuthMode.HttpBasic;

    private bool TryAdoptHttpChallenge(HttpResponseMessage response)
    {
        if (_username is null || !AllowsHttpAuth())
        {
            return false;
        }

        if (!OnvifHttpChallenge.TryCreate(response, out var challenge) || challenge is null)
        {
            return false;
        }

        if (string.Equals(_challengeIdentity, challenge.Identity, StringComparison.Ordinal))
        {
            return false;
        }

        _challengeIdentity = challenge.Identity;
        _httpChallenge = challenge;
        return true;
    }

    private bool TryDowngradeToPasswordText()
    {
        if (_username is null || !AllowsHttpAuth())
        {
            return false;
        }

        _wsSecurityMode = OnvifWsSecurityMode.PasswordText;
        return true;
    }

    /// <summary>
    /// 匿名查詢設備系統時間（GetSystemDateAndTime）以量測時鐘偏差（device − local），
    /// 供 WS-Security UsernameToken 的 Created 時間戳校正。
    /// <para>
    /// 不論成敗皆僅嘗試一次：偏差不顯著通常代表問題不是時鐘（例如帳密錯誤），
    /// 再重試無益且會拖慢錯誤回報，故偏差不顯著或查詢失敗時回傳 false 交由既有流程處理。
    /// 查詢本身刻意匿名（<see cref="OnvifWsSecurityMode.None"/>）：若帶上偏差的認證資訊，
    /// 設備會連時間查詢一起拒絕，偵測迴圈無從進行。
    /// </para>
    /// </summary>
    private async Task<bool> TryMeasureClockSkewAsync(CancellationToken cancellationToken)
    {
        if (!_options.AutoClockSkew || _clockSkewResolved)
        {
            return false;
        }

        // 不論成敗皆只嘗試一次，避免設備持續認證失敗時反覆查詢設備時間
        _clockSkewResolved = true;

        var startedAt = DateTimeOffset.UtcNow;
        try
        {
            var body = await PostAsync(
                new XElement(Td + "GetSystemDateAndTime"), null,
                TdAction("GetSystemDateAndTime"),
                cancellationToken,
                retryable: false,
                authOverride: OnvifWsSecurityMode.None,
                allowAuthRecovery: false);

            var deviceUtc = TryReadUtcDateTime(body);
            if (deviceUtc is null)
            {
                return false;
            }

            // 以請求往返的中點估算設備時間對應之本機時間，去除單程網路延遲
            var localMidpoint = startedAt + ((DateTimeOffset.UtcNow - startedAt) / 2);
            var skew = deviceUtc.Value - localMidpoint;
            if (skew.Duration() < TimeSpan.FromMinutes(1))
            {
                // 偏差不顯著：問題不是時鐘，交由後續（明碼回退或回報認證失敗）處理，避免無謂重試
                return false;
            }

            _clockSkew = skew;
            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (OnvifException)
        {
            return false;
        }
    }

    /// <summary>解析 SOAP 回應（容忍 SOAP 1.1／1.2 與 Fault 位於 Envelope 層之實作）。</summary>
    internal static (XElement Body, XElement? Fault) ParseSoapResponse(string text, HttpStatusCode statusCode)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new OnvifException(
                IsSuccess(statusCode) ? OnvifErrorCode.BadResponse : StatusToErrorCode(statusCode),
                IsSuccess(statusCode)
                    ? "ONVIF 回應為空（設備可能中斷連線或非 ONVIF 產品）。"
                    : StatusToErrorMessage(statusCode));
        }

        XDocument doc;
        try
        {
            doc = XDocument.Parse(text, LoadOptions.None);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new OnvifException(
                IsSuccess(statusCode) ? OnvifErrorCode.BadResponse : StatusToErrorCode(statusCode),
                IsSuccess(statusCode)
                    ? "ONVIF 回應非 SOAP／XML 格式（設備可能為非 ONVIF 產品或路徑錯誤）。"
                    : StatusToErrorMessage(statusCode),
                ex);
        }

        var envelope = doc.Root;
        if (envelope is null || envelope.Name.LocalName != "Envelope")
        {
            throw new OnvifException(
                IsSuccess(statusCode) ? OnvifErrorCode.BadResponse : StatusToErrorCode(statusCode),
                IsSuccess(statusCode)
                    ? "ONVIF 回應不含 SOAP Envelope。"
                    : StatusToErrorMessage(statusCode));
        }

        // SOAP 1.1 之 Fault 直接位於 Envelope 之下
        var fault = envelope.Elements().FirstOrDefault(e => e.Name.LocalName == "Fault");
        var body = envelope.Elements().FirstOrDefault(e => e.Name.LocalName == "Body");
        if (body is null)
        {
            if (fault is not null)
            {
                return (new XElement("Body"), fault);
            }

            throw new OnvifException(
                IsSuccess(statusCode) ? OnvifErrorCode.BadResponse : StatusToErrorCode(statusCode),
                IsSuccess(statusCode)
                    ? "ONVIF 回應不含 SOAP Body。"
                    : StatusToErrorMessage(statusCode));
        }

        fault ??= body.Descendants().FirstOrDefault(e => e.Name.LocalName == "Fault");
        return (body, fault);
    }

    private static bool IsWsAuthenticationFault(XElement? fault)
    {
        if (fault is null)
        {
            return false;
        }

        if (TryGetFaultCode(fault, out var code) &&
            (code.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase) ||
             code.Contains("FailedAuthentication", StringComparison.OrdinalIgnoreCase) ||
             code.Contains("InvalidToken", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // 部分廠牌（實測海康）以泛用 fault code（Sender/Client）回「sender not authorized」，
        // 真正可辨識的線索在 Reason 文字，須一併檢查才能觸發時鐘校正／明碼回退。
        return fault.Descendants()
            .Where(e => e.Name.LocalName == "Text")
            .Any(e => e.Value.Contains("not authorized", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSuccess(HttpStatusCode statusCode) => (int)statusCode is >= 200 and < 300;

    /// <summary>非成功狀態碼之錯誤分類：路徑不存在視為不支援、5xx 視為連線／暫時性問題。</summary>
    private static OnvifErrorCode StatusToErrorCode(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented
            or HttpStatusCode.BadGateway => OnvifErrorCode.NotSupported,
        HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.InternalServerError => OnvifErrorCode.Connection,
        _ => OnvifErrorCode.BadResponse,
    };

    private static string StatusToErrorMessage(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.NotFound => "設備端不存在該 ONVIF 服務路徑（HTTP 404）。",
        HttpStatusCode.NotImplemented or HttpStatusCode.MethodNotAllowed
            => "設備不支援此 ONVIF 操作（服務路徑或方法不符）。",
        HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout
            => $"ONVIF 請求逾時（HTTP {(int)statusCode}）。",
        HttpStatusCode.TooManyRequests => "設備回應過多請求（HTTP 429），請稍後再試。",
        _ => $"ONVIF 請求失敗：HTTP {(int)statusCode} {statusCode}。",
    };

    private static bool IsTransientStatus(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout
            or HttpStatusCode.InternalServerError;

    private static OnvifException MapFault(XElement fault)
    {
        TryGetFaultCode(fault, out var code);
        var text = string.Join(
            "；",
            fault.Descendants()
                .Where(e => e.Name.LocalName == "Text")
                .Select(e => e.Value.Trim())
                .Where(e => e.Length > 0));
        var detail = text.Length > 0 ? text : code.Length > 0 ? code : "設備回報 SOAP Fault";

        if (code.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("FailedAuthentication", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("InvalidToken", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("not authorized", StringComparison.OrdinalIgnoreCase))
        {
            return OnvifException.Unauthorized($"設備拒絕認證：{detail}", code);
        }

        if (code.Contains("ActionNotSupported", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("CannotProcess", StringComparison.OrdinalIgnoreCase) ||
            code.Contains("NoSuchObject", StringComparison.OrdinalIgnoreCase))
        {
            return OnvifException.NotSupported($"設備不支援此操作：{detail}", code);
        }

        return new OnvifException(OnvifErrorCode.DeviceFault, $"ONVIF 錯誤：{detail}") { FaultCode = code };
    }

    private static bool TryGetFaultCode(XElement fault, out string code)
    {
        code = string.Empty;

        // SOAP 1.2：Subcode/Value 為實際錯誤碼（ter:NotAuthorized 等）
        var subcode = fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "Subcode");
        if (subcode is not null)
        {
            code = (subcode.Elements().FirstOrDefault(e => e.Name.LocalName == "Value") ?? subcode).Value.Trim();
            if (code.Length > 0)
            {
                return true;
            }
        }

        // SOAP 1.1：faultcode 僅為 Sender/Receiver，實際錯誤碼置於 detail
        var detail = fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "detail");
        var detailValue = detail?
            .Descendants()
            .Select(e => e.Value.Trim())
            .FirstOrDefault(v => v.Length > 0);
        if (!string.IsNullOrEmpty(detailValue))
        {
            code = detailValue;
            return true;
        }

        code = (fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "Value")
            ?? fault.Descendants().FirstOrDefault(e => e.Name.LocalName == "faultcode"))?.Value.Trim() ?? string.Empty;
        return code.Length > 0;
    }

    private XDocument BuildEnvelope(XElement action, string actionUri, OnvifWsSecurityMode? modeOverride = null)
    {
        var header = new XElement(Env + "Header",
            new XElement(Wsa + "Action", actionUri));

        header.Add(new XElement(Wsa + "To", DeviceXAddr));

        // Created 時間戳套用已量測之設備時鐘偏差，避免海康等廠牌因時鐘偏差拒絕正確帳密
        var security = OnvifWsSecurity.Build(
            _username,
            _password,
            modeOverride ?? _wsSecurityMode,
            DateTime.UtcNow + _clockSkew);
        if (security is not null)
        {
            header.Add(security);
        }

        return new XDocument(
            new XElement(Env + "Envelope",
                new XAttribute(XNamespace.Xmlns + "env", Env.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "td", Td.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "trt", Trt.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "tmd", Tmd.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "tns", Ts.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "tptz", _ptzWsdl.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "wsa", Wsa.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "wse", Wsse.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "wsu", Wsu.NamespaceName),
                header,
                new XElement(Env + "Body", action)));
    }

    private static string TdAction(string action) => $"http://www.onvif.org/ver10/device/wsdl/{action}";
    private static string TrtAction(string action) => $"http://www.onvif.org/ver10/media/wsdl/{action}";
    private static string TmdAction(string action) => $"{Tmd.NamespaceName}/{action}";
    private string TptzAction(string action) => $"{_ptzWsdl.NamespaceName}/{action}";

    public void Dispose()
    {
        // 共用客戶端（正式路徑）不隨實例釋放——它還被其他實例使用著。
        if (_ownsHttpClient)
        {
            _http.Dispose();
        }
    }

    private static XElement? DescendantAnyNs(XElement element, string localName) =>
        element.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);

    private static IEnumerable<XElement> DescendantsAnyNs(XElement element, string localName) =>
        element.Descendants().Where(e => e.Name.LocalName == localName);
}

internal static class XElementAnyNsExtensions
{
    /// <summary>依本名（LocalName）找後代元素，與命名空間無關。</summary>
    public static XElement? ElementAnyNs(this XElement element, string localName) =>
        element.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
}
