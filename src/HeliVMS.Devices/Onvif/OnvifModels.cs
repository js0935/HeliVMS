namespace HeliVMS.Devices.Onvif;

/// <summary>ONVIF 設備基本資訊（GetDeviceInformation／GetSystemDateAndTime）。</summary>
public sealed class OnvifDeviceInfo
{
    public string Manufacturer { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string FirmwareVersion { get; init; } = string.Empty;
    public string SerialNumber { get; init; } = string.Empty;
    public string HardwareId { get; init; } = string.Empty;

    /// <summary>系統日期時間（證據時間基準，§21.1）。</summary>
    public DateTimeOffset? SystemDateTimeUtc { get; init; }

    /// <summary>日期時間是否由本機（非 NTP 校正）提供。</summary>
    public bool? DateTimeIsLocal { get; init; }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Model) ? Manufacturer : $"{Manufacturer} {Model}".Trim();
}

/// <summary>媒體 Profile（VideoSource/StreamUri 聚合，§16.2）。</summary>
public sealed class OnvifProfile
{
    public string Token { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string StreamUri { get; init; } = string.Empty;

    /// <summary>編碼寬度（由 VideoEncoderConfiguration 取得；0 表示設備未提供）。</summary>
    public int Width { get; init; }

    /// <summary>編碼高度（同上）。</summary>
    public int Height { get; init; }

    /// <summary>
    /// 解析度是否來自實際串流探測（ffprobe）而非 ONVIF 宣告值。
    /// 實測 VIVOTEK 多款韌體會宣告與實際不符的解析度（21 個 profile 中 11 個），故以探測值為準。
    /// </summary>
    public bool ResolutionIsProbed { get; init; }

    /// <summary>編碼格式（H264／H265／MJPEG…；空字串表示設備未提供）。</summary>
    public string Encoding { get; init; } = string.Empty;

    /// <summary>所屬影像來源 token（多sensor／NVR 機箱以 VideoSourceConfiguration 區分）。</summary>
    public string VideoSourceToken { get; init; } = string.Empty;

    /// <summary>
    /// PTZ 節點 token（取自 PTZConfiguration/NodeToken；空字串表示設備未提供或此 profile 無 PTZ）。
    /// 多節點 NVR／多攝影機機箱的 PTZ 動作必須帶此值，否則會作用到錯誤的鏡頭。
    /// </summary>
    public string PtzNodeToken { get; init; } = string.Empty;

    /// <summary>碼流角色（由 <see cref="OnvifProfileSelection.Classify"/> 判定；預設 Unknown）。</summary>
    public OnvifStreamRole Role { get; init; } = OnvifStreamRole.Unknown;

    /// <summary>是否為影像 profile（具 VideoEncoderConfiguration）。</summary>
    public bool IsVideo => Width > 0 || Height > 0 || Encoding.Length > 0;

    /// <summary>解析度標籤（供 UI 顯示；設備未提供時為空字串）。</summary>
    public string ResolutionLabel => Width > 0 && Height > 0
        ? $"{Width}×{Height}"
        : Width > 0 || Height > 0
            ? $"{Math.Max(Width, Height)}"
            : string.Empty;

    /// <summary>是否為子／次要碼流（<see cref="Role"/> 優先，否則以名稱／token 關鍵字判斷）。</summary>
    public bool IsSubStream => Role == OnvifStreamRole.Sub ||
        (Role == OnvifStreamRole.Unknown && OnvifProfileSelection.HasSubStreamKeyword(this));

    /// <summary>是否為主要碼流（多碼流設備之預設選擇）。</summary>
    public bool IsMainStream => !IsSubStream;

    /// <summary>傳回指定碼流角色之複本（Profile 為不可變資料）。</summary>
    public OnvifProfile WithRole(OnvifStreamRole role) => new()
    {
        Token = Token,
        Name = Name,
        StreamUri = StreamUri,
        Width = Width,
        Height = Height,
        Encoding = Encoding,
        VideoSourceToken = VideoSourceToken,
        PtzNodeToken = PtzNodeToken,
        ResolutionIsProbed = ResolutionIsProbed,
        Role = role,
    };

    /// <summary>傳回指定串流位址之複本（Profile 為不可變資料）。</summary>
    public OnvifProfile WithStreamUri(string streamUri) => new()
    {
        Token = Token,
        Name = Name,
        StreamUri = streamUri,
        Width = Width,
        Height = Height,
        Encoding = Encoding,
        VideoSourceToken = VideoSourceToken,
        PtzNodeToken = PtzNodeToken,
        ResolutionIsProbed = ResolutionIsProbed,
        Role = Role,
    };

    /// <summary>
    /// 傳回改用實際串流探測解析度之複本。部分攝影機的 ONVIF VideoEncoderConfiguration/Resolution
    /// 與實際串流不符，故以探測值覆寫 Width／Height，讓標籤與主／子碼流分類都依據真實輸出。
    /// </summary>
    public OnvifProfile WithProbedResolution(int width, int height) => new()
    {
        Token = Token,
        Name = Name,
        StreamUri = StreamUri,
        Width = width,
        Height = height,
        Encoding = Encoding,
        VideoSourceToken = VideoSourceToken,
        PtzNodeToken = PtzNodeToken,
        ResolutionIsProbed = true,
        Role = Role,
    };

    /// <summary>顯示用標籤（名稱＋解析度＋主/子標記）。</summary>
    public string DisplayLabel
    {
        get
        {
            var parts = new List<string>(4);
            if (Name.Length > 0)
            {
                parts.Add(Name);
            }

            if (ResolutionLabel.Length > 0)
            {
                parts.Add(ResolutionLabel);
            }

            if (Encoding.Length > 0)
            {
                parts.Add(Encoding);
            }

            parts.Add(IsSubStream ? "子碼流" : "主碼流");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>WS-Discovery 探測結果（一次 ProbeMatch）。</summary>
public sealed class DiscoveredDevice
{
    public string EndpointAddress { get; init; } = string.Empty;
    public IReadOnlyList<string> XAddrs { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Scopes { get; init; } = Array.Empty<string>();
    public string Types { get; init; } = string.Empty;

    /// <summary>取用於 ONVIF HTTP 的 XAddr（第 1 個 http(s) 條目）。</summary>
    public string? HttpXAddr => XAddrs.FirstOrDefault(a => a.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                                           a.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 依 scope 判別常見廠牌（ONVIF scope 之「onvif://www.onvif.org/name/…」型，
    /// 僅供介面展示，不保證精確）。
    /// </summary>
    /// <remarks>
    /// scope 依 RFC 3986 百分比編碼——實測現場機隊（VIVOTEK）回應
    /// <c>name/VIVOTEK%20IP9164-HT</c>，不解碼的話清單上真的是「%20」而不是空白。
    /// 用 <see cref="Uri.UnescapeDataString(string)"/> 而不是表單解碼：scope 的「+」
    /// 是字面上的加號，不該變成空白（那是 application/x-www-form-urlencoded 的規則）。
    /// </remarks>
    public string? NameHint =>
        Scopes.Select(ParseScope)
              .Where(v => v.StartsWith("name/", StringComparison.Ordinal))
              .Select(v => Uri.UnescapeDataString(v["name/".Length..]))
              .FirstOrDefault();

    private static string ParseScope(string scope)
    {
        var idx = scope.IndexOf("onvif.org/", StringComparison.Ordinal);
        return idx < 0 ? scope : scope[(idx + "onvif.org/".Length)..];
    }
}

/// <summary>PTZ 目前位置（GetStatus；平面座標，範圍約 -1..1）。</summary>
public sealed class PtzStatus
{
    public double Pan { get; init; }
    public double Tilt { get; init; }
    public double Zoom { get; init; }
}

/// <summary>PTZ 預設點（Preset token＋名稱）。</summary>
public sealed class PtzPreset
{
    public string Token { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
}

/// <summary>
/// ONVIF 數位輸入（DeviceIO GetDigitalInputs）：攝影機的乾接點 alarm in。
/// <para>
/// ONVIF 沒有「讀取 DI 目前狀態」的輪詢操作——輸入狀態只在事件（PullPoint／Basic
/// Notification）中回報。此型別因此只描述埠本身（能列出有哪些輸入端子），不含即時狀態。
/// </para>
/// </summary>
public sealed class OnvifDigitalInput
{
    /// <summary>埠權杖（ONVIF token，用於事件訂閱比對）。</summary>
    public string Token { get; init; } = string.Empty;

    /// <summary>端子編號（DigitalInput/Id；裝置未提供時為 0）。</summary>
    public int Id { get; init; }

    /// <summary>顯示名稱（部分裝置提供 DigitalInput/Name，否則退回權杖）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>顯示標籤：名稱（或權杖）＋端子編號。</summary>
    public string DisplayLabel =>
        Id > 0 ? $"{Name} (#{Id})" : Name;
}

/// <summary>
/// 一則 ONVIF 事件通知（PullPoint 的 NotificationMessage）：主題＋來源／資料的鍵值。
///
/// <para>
/// 乾接點輸入的狀態就在這裡：主題 <c>tns1:Device/Trigger/DigitalInput</c>、
/// 來源 <c>InputToken</c>、資料 <c>LogicalState</c>。用
/// <see cref="OnvifDeviceService.TryParseDigitalInput"/> 解讀，不要各自解析 XML。
/// </para>
/// </summary>
public sealed record OnvifEventMessage(
    string Topic,
    IReadOnlyDictionary<string, string> Source,
    IReadOnlyDictionary<string, string> Data);

/// <summary>
/// ONVIF 繼電器輸出（Device GetRelayOutputs）：攝影機的乾接點 relay out，可由
/// <see cref="OnvifDeviceService.SetRelayOutputStateAsync"/> 切換。
/// </summary>
public sealed class OnvifRelayOutput
{
    /// <summary>輸出權杖（ONVIF token）。</summary>
    public string Token { get; init; } = string.Empty;

    /// <summary>模式（Bistable＝可保持，Monostable＝脈衝；裝置未提供時為空字串）。</summary>
    public string Mode { get; init; } = string.Empty;

    /// <summary>是否為可保持（Bistable）輸出——使用者切 on 後會維持，直到下次切換。</summary>
    public bool IsBistable => Mode.Equals("Bistable", StringComparison.OrdinalIgnoreCase);

    /// <summary>顯示名稱（部分裝置未提供名稱，退回權杖）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>顯示標籤（名稱或權杖，附模式）。</summary>
    public string DisplayLabel =>
        Mode.Length > 0 ? $"{Name} ({Mode})" : Name;
}

/// <summary>
/// ONVIF 能力與探測診斷快照。只承載已探測到的事實；未探測或設備未回報的欄位保持 null/空字串，
/// 不得由呼叫端推測為「不支援」。
/// </summary>
public sealed class OnvifCapabilityDiagnostics
{
    public string DeviceXAddr { get; init; } = string.Empty;
    public string? MediaXAddr { get; init; }
    public string? PtzXAddr { get; init; }
    public string? IoXAddr { get; init; }
    public string? EventXAddr { get; init; }
    public string? ImagingXAddr { get; init; }
    public bool? HasPtz { get; init; }
    public bool? HasIo { get; init; }
    public bool? HasEvents { get; init; }
    public bool? HasImaging { get; init; }
    public string? WsSecurityMode { get; init; }
    public string? HttpAuthScheme { get; init; }
    public bool ClockSkewResolved { get; init; }
    public double? ClockSkewSeconds { get; init; }
    public string? PtzProbeError { get; init; }
    public string? IoProbeError { get; init; }
    public string? EventProbeError { get; init; }
    public string? ImagingProbeError { get; init; }
    public string? SnapshotProfileToken { get; init; }
    public string? SnapshotUri { get; init; }
    public string? SnapshotProbeError { get; init; }
}