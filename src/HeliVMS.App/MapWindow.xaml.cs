using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 電子地圖（M41，§16.1）：樓層切換、平面圖＋圖釘（camera 扇形視角／io 狀態點）、
/// 事件閃爍、警報列表雙向定位。
/// </summary>
public partial class MapWindow : Window
{
    private readonly SqliteStore _store;
    private readonly ChannelManager? _manager;

    /// <summary>
    /// 回放前收檔的服務；由主視窗一路傳進來。null 時回放照舊只看索引現況。
    /// </summary>
    private readonly IPlaybackRecordingFinalizer? _playbackFinalizer;

    /// <summary>§432 地圖 DO 圖釘點擊切換 ON／OFF 用的 IO 監視宿主（主視窗傳入；由事件中心開啟時可為 null）。</summary>
    private readonly IoMonitorHost? _ioHost;

    /// <summary>§432 每顆 DO 圖釘最近一次成功寫出的狀態（channelId → ON），用來決定下一次要切 ON 還是 OFF。</summary>
    private readonly Dictionary<int, bool> _doOn = new();

    private readonly MapRepository _maps;
    private readonly IoRepository _io;
    private readonly AlarmEventRepository _events;
    private readonly DoorEventRepository _doorEvents;
    private readonly AccessDoorRepository _accessDoors;
    private readonly AccessHeartbeatRepository _accessHeartbeats;
    private readonly Dictionary<int, string> _doorNames = new();
    private readonly Dictionary<int, DateTime> _doorLastSeenUtc = new();
    private readonly HashSet<int> _doorOffline = new();
    private readonly HashSet<int> _selectedDoorIds = new();

    /// <summary>§444 地圖關聯線圖層開關設定鍵（"0" 關閉，其餘視為開啟）。</summary>
    public const string MapLinksVisibleSettingKey = "map.links.visible";

    /// <summary>§444 目前畫在畫布上的關聯線（邊＋Path），縮放與高亮時重算。</summary>
    private readonly List<(MapLinkEdge Edge, Path Path)> _linkVisuals = new();

    /// <summary>§444 關聯線圖層是否顯示（<see cref="MapLinksVisibleSettingKey"/>）。</summary>
    private bool _linksVisible = true;

    /// <summary>§444 滑鼠停在線上的鍵（高亮用）。</summary>
    private string? _hoveredLinkKey;

    /// <summary>§445 地圖分區圖層開關設定鍵（"0" 關閉，其餘視為開啟）。</summary>
    public const string MapZonesVisibleSettingKey = "map.zones.visible";

    /// <summary>§445 畫在畫布上的分區（分區、頂點、形狀、標籤）。</summary>
    private readonly List<(MapZone Zone, IReadOnlyList<MapZonePoint> Points, Path Shape, TextBlock Label)> _zoneVisuals = new();

    /// <summary>§445 分區圖層是否顯示（<see cref="MapZonesVisibleSettingKey"/>）。</summary>
    private bool _zonesVisible = true;

    /// <summary>§445 目前選取的分區 id（區域全開用）。</summary>
    private int? _selectedZoneId;

    /// <summary>§446 DO 脈衝到期時刻（channelId → 到期 UTC）：徽章顯示剩餘秒數用。</summary>
    private readonly Dictionary<int, DateTime> _doPulseUntil = new();

    /// <summary>§447 事件時間軸的一列（顯示字串＋可定位的圖釘 Tag 與門／頻道）。</summary>
    private sealed record TimelineRow(string Display, string PinTag, int? DoorId, int? ChannelId, bool IsDoor);

    /// <summary>§447 目前時間軸資料（與 MapTimelineList 的索引一一對應）。</summary>
    private readonly List<TimelineRow> _timelineRows = new();

    /// <summary>§447 時間軸暫停旗標（暫停時不重新整理清單，保留操作員正在看的內容）。</summary>
    private bool _timelinePaused;

    /// <summary>§464 事件時間軸開關設定鍵（"1" 展開，其餘視為收合）。</summary>
    public const string MapTimelineVisibleSettingKey = "map.timeline.visible";

    /// <summary>§464 事件時間軸面板是否展開（預設 false＝有按才顯示）。</summary>
    private bool _timelineVisible;

    /// <summary>§447 上一次的 DI／DO 狀態（用來偵測邊緣並觸發脈衝）。</summary>
    private readonly Dictionary<int, bool> _lastDiActive = new();
    private readonly Dictionary<int, bool> _lastDoOn = new();

    /// <summary>§447 脈衝顏色：DI 觸發橘、DO 寫出藍（刷卡沿用既有白框閃爍）。</summary>
    private Color _flashColor = ColorOrange;

    /// <summary>§448 圖例面板開關設定鍵（"0" 收合，其餘視為展開）。</summary>
    public const string MapLegendVisibleSettingKey = "map.legend.visible";

    /// <summary>§448 圖例面板是否展開（<see cref="MapLegendVisibleSettingKey"/>）。</summary>
    private bool _legendVisible = true;

    /// <summary>§448 搜尋建議對應的圖釘（與 MapSearchCombo 索引一一對應）。</summary>
    private readonly List<PinView> _searchMatches = new();

    private bool _marqueeSelecting;
    private Point _marqueeStart;
    private Rectangle? _marquee;
    private readonly Dictionary<int, string> _cameraNames = new();
    private readonly Dictionary<int, (int? CameraId, string Name)> _ioNames = new();

    /// <summary>模組名稱（<c>io_devices.id</c> → 名稱），讓 IO 圖釘能顯示「哪一顆模組的哪個接點」。</summary>
    private readonly Dictionary<int, string> _moduleNames = new();

    /// <summary>
    /// 地圖上的一個圖釘。座標存的是「佔圖片寬／高的比例」（0–1），不是像素：縮放或改變視窗
    /// 大小時只要重算像素位置，不必重讀資料庫、也不必重建控制項（否則拖動視窗邊框時會一直
    /// 重新查事件表，畫面會頓）。
    /// </summary>
    /// <param name="Root">畫布上的圖釘本體（含扇形與圓點）。</param>
    /// <param name="Shape">圓點或方塊本身；事件上色與閃爍都改它的填色。</param>
    /// <param name="Type"><c>camera</c> 或 <c>io</c>。</param>
    /// <param name="LookupChannel">這顆圖釘對應的事件頻道（IO 為其綁定的攝影機）。</param>
    /// <param name="X">水平位置，圖片寬度的比例（0–1）。</param>
    /// <param name="Y">垂直位置，圖片高度的比例（0–1）。</param>
    /// <param name="Sector">攝影機的水平涵蓋扇形；IO 圖釘沒有。</param>
    /// <param name="Angle">攝影機方位角（度）。</param>
    /// <param name="FovDeg">水平視野角（度）。</param>
    /// <param name="RadiusPx">扇形半徑（原始圖片像素）。顯示時要再乘上縮放比例。</param>
    /// <param name="Badge">卡機圖釘旁的資訊徽章（§412）；其他圖釘為 null。</param>
    /// <param name="BadgeText">徽章文字（卡機名稱／最後刷卡時間／卡號）。</param>
    /// <param name="OfflineMark">卡機離線標記（§414，⚠）；其他圖釘為 null。</param>
    /// <param name="SelectRing">卡機被選取時的橘色外框（§415）；其他圖釘為 null。</param>
    /// <param name="MapDeviceId">圖釘在 map_devices 的 id（§429：讀每顆卡機的刷卡即時畫面覆寫設定）。</param>
    /// <param name="IoKind">IO 圖釘的種類（<c>di</c> 或 <c>do</c>，§430：事件刷新時要還原對應的 EMap 圖示）。</param>
    private sealed record PinView(
        FrameworkElement Root,
        Shape Shape,
        string Type,
        int? LookupChannel,
        double X,
        double Y,
        Path? Sector = null,
        double Angle = 0,
        double FovDeg = 0,
        double RadiusPx = 0,
        Border? Badge = null,
        TextBlock? BadgeText = null,
        TextBlock? OfflineMark = null,
        Border? SelectRing = null,
        int? MapDeviceId = null,
        string? IoKind = null);

    private readonly List<PinView> _pins = new();

    /// <summary>卡機進出紀錄視窗的一列（§413）：Event 為 null 代表空清單提示列。</summary>
    private sealed record DoorRecordRow(DoorEvent? Event, string Display);

    /// <summary>熱點徽章與脈動圓環。同樣存比例座標，縮放時跟著重排。</summary>
    private sealed record HotspotView(Ellipse Ring, FrameworkElement Badge, double X, double Y);

    private readonly List<HotspotView> _hotspots = new();
    private readonly DispatcherTimer _pulseTimer;
    private bool _pulseOn;
    private int _currentMapId;

    /// <summary>目前這張平面圖檔的原始像素尺寸（不是畫面顯示的大小）。</summary>
    private double _imageW;
    private double _imageH;

    /// <summary>
    /// 是否維持「整張圖剛好塞進視窗」。預設開啟；操作員自己滾輪放大後就交還控制權，
    /// 免得他一調整視窗大小，辛苦拉近的那一角又被縮回去。
    /// </summary>
    private bool _fitToWindow = true;

    private readonly DispatcherTimer _flashTimer;
    private int _flashTicks;
    private PinView? _flashPin;
    private bool _flashOn;

    private readonly DispatcherTimer _doorFlashTimer;
    private int _doorFlashTicks;
    private PinView? _doorFlashPin;
    private bool _doorFlashOn;
    private Brush? _doorFlashBaseStroke;
    private double _doorFlashBaseThickness = 2;

    private readonly DispatcherTimer _eventTimer;
    private readonly DispatcherTimer _doorTimer;
    private bool _panning;
    private Point _panStart;
    private double _panH;
    private double _panV;
    private double _zoom = 1.0;
    private double _scaleMPerPx;

    /// <summary>待定位（開窗時由事件中心呼叫）。</summary>
    private int? _locateChannelId;
    private string _locateType = "camera";

    private static readonly Color ColorGreen = Color.FromRgb(0x34, 0xD3, 0x99);
    private static readonly Color ColorOrange = Color.FromRgb(0xF5, 0x9E, 0x0B);
    private static readonly Color ColorGray = Color.FromRgb(0x6B, 0x7A, 0x90);
    private static readonly Color ColorDoorIdle = Color.FromRgb(0x4F, 0x6E, 0x9C);
    private static readonly Color ColorDoorGranted = Color.FromRgb(0x22, 0xC5, 0x5E);
    private static readonly Color ColorDoorDenied = Color.FromRgb(0xE5, 0x39, 0x35);
    private static readonly Color ColorDoorOpen = Color.FromRgb(0xF5, 0x9E, 0x0B);

    /// <summary>
    /// 圖釘方格的邊長與中心。扇形是圖釘的子元素，頂點必須用這個「圖釘內部」的中心，
    /// 而不是畫布座標上的落點（見 <see cref="LayoutPins"/>）。
    /// §408 起改用 QCV8001 EMap 的 28×28 圖示。
    /// </summary>
    private const double PinSize = 28;
    private const double PinCenter = PinSize / 2;

    /// <param name="store">資料庫連線（地圖、頻道與事件都由此讀取）。</param>
    /// <param name="locateChannelId">開啟時要定位並閃爍的頻道；事件中心雙擊時帶入。</param>
    /// <param name="locateDeviceType">定位目標型別（<c>camera</c> 或 <c>io</c>）。</param>
    /// <param name="manager">
    /// 主視窗的頻道管理器（可為 null）。圖釘單擊要開即時畫面時會優先重用它的監看連線，
    /// 沒有管理器（例如由事件中心開啟地圖）才由 <see cref="LiveWindow"/> 自建連線。
    /// </param>
    /// <param name="playbackFinalizer">
    /// 回放前「把正在錄的那一段收檔」的服務，一路傳給本視窗開的即時畫面與回放。
    /// null 時回放只看索引現況（清單裡會少掉正在寫的最後一段）。
    /// </param>
    /// <param name="ioHost">
    /// §432 DO 圖釘點擊切換 ON／OFF 的 IO 監視宿主（主視窗傳入）；null 時點 DO 圖釘只在狀態列說明無法切換。
    /// </param>
    public MapWindow(
        SqliteStore store,
        int? locateChannelId = null,
        string locateDeviceType = "camera",
        ChannelManager? manager = null,
        IPlaybackRecordingFinalizer? playbackFinalizer = null,
        IoMonitorHost? ioHost = null)
    {
        _store = store;
        _manager = manager;
        _playbackFinalizer = playbackFinalizer;
        _ioHost = ioHost;
        _maps = new MapRepository(store);
        _io = new IoRepository(store);
        _events = new AlarmEventRepository(store);
        _doorEvents = new DoorEventRepository(store);
        _accessDoors = new AccessDoorRepository(store);
        _accessHeartbeats = new AccessHeartbeatRepository(store);
        // §444：關聯線圖層預設開啟，只有設定明確為 "0" 才關閉。
        try
        {
            _linksVisible = new SettingsRepository(store).Get(MapLinksVisibleSettingKey) is not "0";
        }
        catch (Exception)
        {
            _linksVisible = true;
        }

        // §445：分區圖層預設開啟，只有設定明確為 "0" 才關閉。
        try
        {
            _zonesVisible = new SettingsRepository(store).Get(MapZonesVisibleSettingKey) is not "0";
        }
        catch (Exception)
        {
            _zonesVisible = true;
        }

        // §448：圖例面板預設展開，只有設定明確為 "0" 才收合。
        try
        {
            _legendVisible = new SettingsRepository(store).Get(MapLegendVisibleSettingKey) is not "0";
        }
        catch (Exception)
        {
            _legendVisible = true;
        }

        // §464：事件時間軸預設收合，只有設定明確為 "1" 才展開（有按才顯示）。
        try
        {
            _timelineVisible = new SettingsRepository(store).Get(MapTimelineVisibleSettingKey) == "1";
        }
        catch (Exception)
        {
            _timelineVisible = false;
        }

        _locateChannelId = locateChannelId;
        _locateType = locateDeviceType;

        foreach (var c in new ChannelRepository(store).List())
        {
            _cameraNames[c.Id] = c.Name;
        }

        foreach (var d in _io.ListDevices())
        {
            _moduleNames[d.Id] = d.Name;
        }

        foreach (var c in _io.ListChannels())
        {
            // 地圖上的 IO 圖釘名稱要帶模組名：ADAM 的通道名固定是 DI 1／DO 1，
            // 兩顆模組的同號接點在圖上（與地圖設定頁的下拉裡）會變成一模一樣的兩個選項。
            _ioNames[c.Id] = (c.CameraId, IoContactLabel.ModuleChannel(
                c.Name,
                _moduleNames.GetValueOrDefault(c.DeviceId),
                c.DeviceId));
        }

        foreach (var d in _accessDoors.List())
        {
            _doorNames[(int)d.Id] = d.Name;
        }

        InitializeComponent();
        ApplyI18n();

        _flashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _flashTimer.Tick += OnFlashTick;

        // §412：卡機圖釘收到新刷卡事件時白框＋放大閃一下，與攝影機定位閃爍分開計時。
        _doorFlashTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        _doorFlashTimer.Tick += OnDoorFlashTick;

        _eventTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _eventTimer.Tick += (_, _) =>
        {
            RefreshEventColors();
            // §447：時間軸也跟著 15 秒刷新（暫停時 RefreshTimeline 會自己跳過）。
            RefreshTimeline();
            if (_currentMapId > 0)
            {
                RefreshHotspots(_currentMapId);
            }
        };
        _eventTimer.Start();

        _pulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        _pulseTimer.Tick += OnPulseTick;

        // 卡機圖釘：每 2 秒看一次最新刷卡狀態（放行綠／拒絕紅／待機藍），有事件就閃一下。
        _doorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _doorTimer.Tick += (_, _) => RefreshDoorPins();
        _doorTimer.Start();

        // §144：視窗關掉要把三個計時器停掉。DispatcherTimer 由 Dispatcher 持有——沒有 Stop 的話
        // 視窗關了還是每 15 秒醒一次（RefreshEventColors／RefreshHotspots 會碰已關閉的視窗），
        // 而且 Tick 的委派把整個視窗留在記憶體裡，開關幾次就累積幾個。
        Closed += (_, _) =>
        {
            _eventTimer.Stop();
            _flashTimer.Stop();
            _doorFlashTimer.Stop();
            _pulseTimer.Stop();
            _doorTimer.Stop();
        };

        MapScroll.PreviewMouseLeftButtonDown += OnPanStart;
        MapScroll.PreviewMouseMove += OnPanMove;
        MapScroll.PreviewMouseLeftButtonUp += OnPanEnd;

        // 視窗大小一變就要重算「整張圖」的比例：這是需求的重點——平面圖不該需要操作員
        // 自己拉捲軸才看得到全貌。視窗剛開、版面還沒量好時 ViewportWidth 是 0，
        // 靠這個事件補上第一次的縮放。
        MapScroll.SizeChanged += (_, _) => ApplyFitIfNeeded();

        ReloadMaps();
    }

    /// <summary>依現況語言套用標題、欄位與按鈕文字（M57）。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("Map.Title");
        MapFloorLabel.Text = Localizer.T("Map.Floor");
        MapRefreshButton.Content = Localizer.T("Map.Refresh");
        MapRefreshButton.ToolTip = Localizer.T("Map.RefreshTip");
        MapRegionOpenButton.Content = Localizer.T("Map.RegionOpen");
        MapRegionOpenButton.ToolTip = Localizer.T("Map.RegionOpenTip");
        MapLinkToggleButton.Content = Localizer.T(_linksVisible ? "Map.LinksOn" : "Map.LinksOff");
        MapLinkToggleButton.ToolTip = Localizer.T("Map.LinksTip");
        MapZoneToggleButton.Content = Localizer.T(_zonesVisible ? "Map.ZonesOn" : "Map.ZonesOff");
        MapZoneToggleButton.ToolTip = Localizer.T("Map.ZonesTip");
        MapZoneOpenButton.Content = Localizer.T("Map.ZoneOpen");
        MapZoneOpenButton.ToolTip = Localizer.T("Map.ZoneOpenTip");
        MapTimelineHeading.Text = Localizer.T("Map.TimelineHeading");
        MapTimelinePauseButton.Content = Localizer.T(_timelinePaused ? "Map.TimelineResume" : "Map.TimelinePause");
        MapTimelineToggleButton.Content = Localizer.T(_timelineVisible ? "Map.TimelineOn" : "Map.TimelineOff");
        MapTimelineToggleButton.ToolTip = Localizer.T("Map.TimelineTip");
        MapSearchBox.ToolTip = Localizer.T("Map.SearchTip");
        MapLegendToggleButton.Content = Localizer.T(_legendVisible ? "Map.LegendOn" : "Map.LegendOff");
        MapLegendToggleButton.ToolTip = Localizer.T("Map.LegendTip");
        MapLegendTitle.Text = Localizer.T("Map.LegendTitle");
        MapLegendDoor.Text = Localizer.T("Map.LegendDoor");
        MapLegendDi.Text = Localizer.T("Map.LegendDi");
        MapLegendDo.Text = Localizer.T("Map.LegendDo");
        MapLegendCamera.Text = Localizer.T("Map.LegendCamera");
        MapLegendLink.Text = Localizer.T("Map.LegendLink");
        ApplyLegendVisibility();
        ApplyTimelineVisibility();
        MapHintText.Text = Localizer.T("Map.Hint");
    }

    /// <summary>事件中心定位：切換至該通道所在樓層並閃爍圖釘。</summary>
    public void LocateChannel(int channelId, string deviceType)
    {
        _locateChannelId = channelId;
        _locateType = deviceType;
        var mapId = deviceType == "io"
            ? _maps.FindMapByChannel(channelId, "io")
            : _maps.FindMapByChannel(channelId, "camera");
        if (mapId is null)
        {
            _locateChannelId = null;
            MapStatusText.Text = deviceType == "io"
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.IoNotPlaced"), channelId)
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.ChannelNotPlaced"), channelId);
            return;
        }

        foreach (var item in MapCombo.Items)
        {
            if (item is ComboBoxItem ci && ci.Tag is int id && id == mapId.Value)
            {
                MapCombo.SelectedItem = item;
                break;
            }
        }
    }

    private void ReloadMaps()
    {
        MapCombo.Items.Clear();
        foreach (var m in _maps.ListMaps())
        {
            if (!m.Enabled)
            {
                continue;
            }

            MapCombo.Items.Add(new ComboBoxItem { Content = $"{m.Name}（#{m.Id}）", Tag = m.Id });
        }

        if (_locateChannelId is int ci)
        {
            var mapId = _locateType == "io"
                ? _maps.FindMapByChannel(ci, "io")
                : _maps.FindMapByChannel(ci, "camera");
            if (mapId is int mid)
            {
                foreach (var item in MapCombo.Items)
                {
                    if (item is ComboBoxItem cbi && cbi.Tag is int id && id == mid)
                    {
                        MapCombo.SelectedItem = item;
                        return;
                    }
                }
            }
        }

        if (MapCombo.Items.Count > 0)
        {
            MapCombo.SelectedIndex = 0;
        }
        else
        {
            MapStatusText.Text = Localizer.T("Map.NoMaps");
        }
    }

    private void OnMapComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MapCombo.SelectedItem is not ComboBoxItem ci || ci.Tag is not int mapId)
        {
            return;
        }

        ShowMap(mapId);
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e)
    {
        ReloadMaps();
    }

    private void ShowMap(int mapId)
    {
        var map = _maps.GetMap(mapId);
        if (map is null)
        {
            MapStatusText.Text = Localizer.T("Map.Gone");
            return;
        }

        BitmapImage bitmap;
        try
        {
            bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(map.ImagePath, UriKind.RelativeOrAbsolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
        }
        catch (Exception ex)
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.LoadFailed"), map.ImagePath, ex.Message);
            return;
        }

        MapImage.Source = bitmap;
        _imageW = bitmap.PixelWidth;
        _imageH = bitmap.PixelHeight;

        // 圖片以「顯示尺寸」放進畫布，而不是以原始像素放進去再套 RenderTransform：
        // RenderTransform 不會改變 ScrollViewer 認知的內容大小，縮小後會留下一大片可捲動的
        // 空白、放大後又捲不到右邊。這裡直接改版面尺寸，捲軸範圍才會正確。
        MapImage.Stretch = Stretch.Fill;
        MapImage.HorizontalAlignment = HorizontalAlignment.Left;
        MapImage.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetLeft(MapImage, 0);
        Canvas.SetTop(MapImage, 0);

        // 大幅縮小的平面圖用最近鄰取樣會滿是鋸齒，門牌與通道編號會看不清楚。
        RenderOptions.SetBitmapScalingMode(MapImage, BitmapScalingMode.HighQuality);

        _currentMapId = mapId;
        _fitToWindow = true;
        _zoom = FitScale();
        ApplyZoom();

        MapStatusText.Text = $"{map.Name} · {bitmap.PixelWidth}×{bitmap.PixelHeight}";

        _scaleMPerPx = map.ScaleMPerPx;
        UpdateScaleText(mapId, map);

        LoadPins(mapId);

        if (_locateChannelId is int ci)
        {
            var id = ci;
            var type = _locateType;
            _locateChannelId = null;
            FlashPinFor(id, type);
        }
    }

    /// <summary>
    /// 讓整張平面圖剛好塞進視窗（等比、不變形）。視窗還沒量好時先沿用目前的縮放，
    /// 等 <see cref="FrameworkElement.SizeChanged"/> 再算一次。
    /// </summary>
    private void ApplyFitIfNeeded()
    {
        if (!_fitToWindow || _imageW <= 0 || _imageH <= 0)
        {
            return;
        }

        var fit = FitScale();
        if (Math.Abs(fit - _zoom) < 0.0005)
        {
            return;
        }

        _zoom = fit;
        ApplyZoom();
    }

    /// <summary>
    /// 「整張圖都看得到」的縮放比例。
    /// </summary>
    /// <remarks>
    /// 上限刻意是 1.0：比原始尺寸還大的圖只會變模糊，而且圖釘會離它標示的點愈遠。
    /// 圖片比視窗小時就維持原尺寸，不放大。
    /// </remarks>
    private double FitScale()
    {
        if (_imageW <= 0 || _imageH <= 0)
        {
            return 1.0;
        }

        var vw = MapScroll.ViewportWidth;
        var vh = MapScroll.ViewportHeight;
        if (vw < 32 || vh < 32)
        {
            return Math.Min(1.0, _zoom);
        }

        // 留 2px：算得「剛剛好」時捲軸會因為次像素捨入而冒出來，一冒出來又把可用寬度吃掉，
        // 於是縮放比例在兩個值之間來回跳。
        var scale = Math.Min((vw - 2) / _imageW, (vh - 2) / _imageH);
        return Math.Clamp(scale, 0.02, 1.0);
    }

    private void UpdateScaleText(int mapId, MapRecord map)
    {
        var cam = _maps.ListDevices(mapId)
            .FirstOrDefault(x => x.DeviceType == "camera" && x.Enabled);
        var radius = cam is null
            ? MapGeometry.DefaultSectorRadiusPixels
            : MapGeometry.SectorRadiusPixels(cam.FovDepth, map.ScaleMPerPx);
        MapScaleText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Map.Scale"),
            MapGeometry.ScaleLabel(map.ScaleMPerPx, Localizer.Lang),
            radius.ToString("0.#", CultureInfo.InvariantCulture));
    }

    private void LoadPins(int mapId)
    {
        foreach (var p in _pins)
        {
            MapCanvas.Children.Remove(p.Root);
            if (p.Badge is not null)
            {
                MapCanvas.Children.Remove(p.Badge);
            }
        }

        _pins.Clear();
        _selectedDoorIds.Clear();
        _doorOffline.Clear();
        // §446：換樓層／重載後清掉資訊卡（選取對象已不存在）。
        if (MapInfoCard is not null)
        {
            MapInfoCard.Visibility = Visibility.Collapsed;
        }
        _flashTimer.Stop();
        _flashPin = null;

        var recent = _events.ListByRange(null, DateTime.UtcNow.AddMinutes(-30), DateTime.UtcNow)
            .Select(x => x.ChannelId)
            .ToHashSet();

        foreach (var d in _maps.ListDevices(mapId))
        {

            PinView pin;
            string name;
            var dt = d.DeviceType?.ToLowerInvariant() ?? "camera";
            if (dt == "camera")
            {
                _cameraNames.TryGetValue(d.ChannelId, out var cn);
                name = cn ?? string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.ChannelFallback"), d.ChannelId);
                pin = CreateCameraPin(d, name, recent.Contains(d.ChannelId));
            }
            else if (dt == "door")
            {
                name = _doorNames.TryGetValue(d.ChannelId, out var doorName)
                    ? doorName
                    : string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorFallback"), d.ChannelId);
                pin = CreateDoorPin(d, name);
            }
            else
            {
                _ioNames.TryGetValue(d.ChannelId, out var io);
                var camId = io.CameraId;
                name = string.IsNullOrEmpty(io.Name)
                    ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.IoFallback"), d.ChannelId)
                    : io.Name;
                pin = CreateIoPin(d, name, camId is int cc && recent.Contains(cc), camId);
            }

            _pins.Add(pin);
            try { MapCanvas.Children.Add(pin.Root); } catch { }
            if (pin.Badge is not null)
            {
                try { MapCanvas.Children.Add(pin.Badge); } catch { }
            }
        }

        // 圖釘一律由 LayoutPins 定位：建立與縮放共用同一段座標換算，才不會兩邊各算一次而漂移。
        LayoutPins();
        // §444：圖釘就位後才投影關聯線（需要節點座標）。
        RefreshMapLinks();
        // §445：分區多邊形（畫在圖釘與關聯線下方）。
        RefreshMapZones();
        // §447：事件時間軸（最近 50 筆刷卡＋IO 事件）。
        RefreshTimeline();
        UpdateDoorSelectionVisuals();

        RefreshHotspots(mapId);
    }

    private PinView CreateCameraPin(MapDeviceRecord d, string name, bool hasEvent)
    {
        var radius = MapGeometry.SectorRadiusPixels(d.FovDepth, _scaleMPerPx);
        var sector = new Path
        {
            Fill = new SolidColorBrush(Color.FromArgb(70, 245, 158, 11)),
            Stroke = new SolidColorBrush(Color.FromArgb(120, 245, 158, 11)),
            StrokeThickness = 1,
        };

        var icon = MapPinIcons.Brush(hasEvent ? "camera_alarm" : "camera_normal");
        var dot = new Ellipse
        {
            Width = PinSize,
            Height = PinSize,
            Fill = icon ?? new SolidColorBrush(hasEvent ? ColorOrange : ColorGreen),
            Stroke = Brushes.White,
            StrokeThickness = 2,
        };

        var root = new Grid { Width = PinSize, Height = PinSize };
        root.ToolTip = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Map.CameraTip"),
            name,
            MapGeometry.Bearing(d.Angle, Localizer.Lang),
            d.Angle,
            d.FovDeg,
            d.FovDepth);
        root.Tag = $"camera:{d.ChannelId}";
        root.MouseLeftButtonUp += OnPinLiveClick;
        root.MouseRightButtonUp += OnPinPlaybackClick;
        root.Children.Add(sector);
        root.Children.Add(dot);

        return new PinView(root, dot, "camera", d.ChannelId, d.X, d.Y, sector, d.Angle, d.FovDeg, radius);
    }

    private PinView CreateIoPin(MapDeviceRecord d, string name, bool hasEvent, int? cameraId)
    {
        var ioKind = d.DeviceType?.ToLowerInvariant() ?? "di";
        var icon = MapPinIcons.Brush(ioKind == "do" ? "do_normal" : "di_normal");
        var box = new Rectangle
        {
            Width = PinSize,
            Height = PinSize,
            RadiusX = 4,
            RadiusY = 4,
            Fill = icon ?? new SolidColorBrush(hasEvent ? ColorOrange : ColorGray),
            Stroke = hasEvent ? new SolidColorBrush(ColorOrange) : Brushes.White,
            StrokeThickness = 2,
        };

        // §446 統一徽章：DI／DO 圖釘右下角顯示狀態（OFF 灰／ON 綠／觸發橘），
        // 由 RefreshIoBadges 依即時狀態更新；載入與定位沿用既有 Badge 機制。
        var badgeText = new TextBlock
        {
            FontSize = 10,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.NoWrap,
        };
        var badge = new Border
        {
            Background = new SolidColorBrush(ColorGray),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 2, 5, 2),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = badgeText,
            Tag = $"io-badge:{d.ChannelId}",
        };
        Canvas.SetZIndex(badge, 40000);

        var root = new Grid { Width = PinSize, Height = PinSize };
        root.ToolTip = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.IoTip"), name);
        if (ioKind == "do")
        {
            // §432 DO 圖釘左鍵切換 ON／OFF，右鍵仍開綁定攝影機的回放。
            root.ToolTip = root.ToolTip + "\n" + Localizer.T("Map.DoTip");
        }
        root.Tag = $"io:{d.ChannelId}";
        root.MouseLeftButtonUp += ioKind == "do" ? OnDoPinClick : OnPinLiveClick;
        root.MouseRightButtonUp += OnPinPlaybackClick;
        root.Children.Add(box);

        return new PinView(
            root, box, "io", cameraId, d.X, d.Y,
            Badge: badge, BadgeText: badgeText, IoKind: ioKind);
    }

    /// <summary>
    /// 卡機圖釘（§406）：方形＋門字圖示。顏色代表最近一次刷卡狀態（放行綠／拒絕紅／待機藍），
    /// 右鍵開選單：開門、最近 10 筆進出紀錄。
    /// </summary>
    private PinView CreateDoorPin(MapDeviceRecord d, string name)
    {
        var icon = MapPinIcons.Brush("door_normal");
        var box = new Rectangle
        {
            Width = PinSize,
            Height = PinSize,
            RadiusX = 3,
            RadiusY = 3,
            Fill = icon ?? new SolidColorBrush(ColorDoorIdle),
            Stroke = new SolidColorBrush(ColorDoorIdle),
            StrokeThickness = 2,
        };

        var glyph = new TextBlock
        {
            Text = Localizer.T("Map.DoorGlyph"),
            Foreground = Brushes.White,
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };

        var badgeText = new TextBlock
        {
            FontSize = 10,
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.NoWrap,
        };
        var badge = new Border
        {
            Background = new SolidColorBrush(ColorDoorIdle),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 2, 5, 2),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            Child = badgeText,
            Tag = $"door-badge:{d.ChannelId}",
        };
        Canvas.SetZIndex(badge, 40000);

        var selectRing = new Border
        {
            Width = PinSize + 4,
            Height = PinSize + 4,
            BorderBrush = new SolidColorBrush(ColorOrange),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(4),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var offlineMark = new TextBlock
        {
            Text = "⚠",
            FontSize = 13,
            Foreground = new SolidColorBrush(ColorOrange),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-2, -2, 0, 0),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        var root = new Grid { Width = PinSize, Height = PinSize };
        root.ToolTip = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorTip"), name);
        root.Tag = $"door:{d.ChannelId}";
        root.MouseLeftButtonUp += OnDoorPinClick;
        root.MouseRightButtonUp += OnDoorPinRightClick;
        root.Children.Add(box);
        if (icon is null)
        {
            root.Children.Add(glyph);
        }
        root.Children.Add(selectRing);
        root.Children.Add(offlineMark);

        return new PinView(
            root, box, "door", null, d.X, d.Y,
            Badge: badge, BadgeText: badgeText, OfflineMark: offlineMark, SelectRing: selectRing,
            MapDeviceId: d.Id);
    }

    /// <summary>
    /// §446 統一 IO 徽章：DI 顯示「觸發」（橘）／「OFF」（灰），DO 顯示「ON」（綠，脈衝中帶剩餘秒）／「OFF」（灰）。
    /// 狀態來源：DO 用 <see cref="_doOn"/>（最近一次成功寫出），DI 用 <c>IoMonitorHost.States</c> 的 Active。
    /// </summary>
    private void RefreshIoBadges()
    {
        var now = DateTime.UtcNow;
        foreach (var pin in _pins)
        {
            if (pin.Type != "io" || pin.Badge is null || pin.BadgeText is null
                || pin.Root.Tag is not string tag
                || !tag.StartsWith("io:", StringComparison.Ordinal)
                || !int.TryParse(tag.AsSpan("io:".Length), out var channelId))
            {
                continue;
            }

            if (string.Equals(pin.IoKind, "do", StringComparison.OrdinalIgnoreCase))
            {
                var on = _doOn.TryGetValue(channelId, out var written) && written;
                // §447：DO 由關變開（寫出）時對這顆圖釘脈衝一次（藍）。
                if (on && (!_lastDoOn.TryGetValue(channelId, out var prevDo) || !prevDo))
                {
                    _flashColor = Color.FromRgb(0x60, 0xA5, 0xFA);
                    FlashPinFor(channelId, "io");
                }

                _lastDoOn[channelId] = on;
                pin.BadgeText.Text = on
                    ? (DoPulseRemainingSeconds(channelId, now) is int remaining and > 0
                        ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.BadgeDoRemaining"), remaining)
                        : Localizer.T("Map.BadgeDoOn"))
                    : Localizer.T("Map.BadgeDoOff");
                pin.Badge.Background = new SolidColorBrush(on ? ColorGreen : ColorGray);
            }
            else
            {
                var active = CurrentDiState(channelId);
                // §447：DI 由未觸發變觸發時對這顆圖釘脈衝一次（橘）。
                if (active && (!_lastDiActive.TryGetValue(channelId, out var prevDi) || !prevDi))
                {
                    _flashColor = ColorOrange;
                    FlashPinFor(channelId, "io");
                }

                _lastDiActive[channelId] = active;
                pin.BadgeText.Text = Localizer.T(active ? "Map.BadgeDiTriggered" : "Map.BadgeDiOff");
                pin.Badge.Background = new SolidColorBrush(active ? ColorOrange : ColorGray);
            }

            pin.Badge.Visibility = Visibility.Visible;
        }
    }

    private int? DoPulseRemainingSeconds(int channelId, DateTime nowUtc) =>
        _doPulseUntil.TryGetValue(channelId, out var until) && until > nowUtc
            ? (int)Math.Ceiling((until - nowUtc).TotalSeconds)
            : null;

    /// <summary>§446 DI 目前狀態：由 <c>IoMonitorHost.States</c> 讀（無宿主時視為未觸發）。</summary>
    private bool CurrentDiState(int channelId)
    {
        if (_ioHost is null || _io?.GetChannel(channelId) is not { } channel)
        {
            return false;
        }

        return _ioHost.States(channel.DeviceId).FirstOrDefault(s => s.ChannelId == channelId)?.Active == true;
    }

    /// <summary>
    /// §446 選取資訊卡：點任何圖釘或分區都更新。標題（類型＋名稱）、即時狀態、可點擊操作鈕
    /// （開門／DO ON／DO OFF／看即時／回放／區域全開）、最近 5 筆相關事件（door_events／IO 事件）。
    /// </summary>
    private void ShowInfoCard(PinView? pin, int? zoneId)
    {
        if (MapInfoCard is null || MapInfoTitle is null || MapInfoStatus is null
            || MapInfoActions is null || MapInfoEvents is null)
        {
            return;
        }

        MapInfoActions.Children.Clear();
        if (zoneId is int zid)
        {
            ShowZoneInfo(zid);
            MapInfoCard.Visibility = Visibility.Visible;
            return;
        }

        if (pin is null)
        {
            MapInfoCard.Visibility = Visibility.Collapsed;
            return;
        }

        MapInfoCard.Visibility = Visibility.Visible;
        if (pin.Type == "door" && DoorIdOf(pin) is int doorId)
        {
            ShowDoorInfo(doorId);
        }
        else if (pin.Type == "camera")
        {
            var channelId = pin.Root.Tag is string camTag && camTag.StartsWith("camera:", StringComparison.Ordinal)
                && int.TryParse(camTag.AsSpan("camera:".Length), out var parsed)
                ? parsed
                : pin.LookupChannel ?? 0;
            ShowCameraInfo(channelId);
        }
        else if (pin.Type == "io")
        {
            ShowIoInfo(pin);
        }
    }

    private Button AddInfoAction(string label, Action onClick)
    {
        var button = new Button
        {
            Content = label,
            Margin = new Thickness(0, 0, 6, 0),
            Padding = new Thickness(8, 2, 8, 2),
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A)),
            BorderThickness = new Thickness(0),
        };
        button.Click += (_, _) => onClick();
        MapInfoActions.Children.Add(button);
        return button;
    }

    private void ShowDoorInfo(int doorId)
    {
        var name = _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
        MapInfoTitle.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.InfoDoorTitle"), name);

        var recent = _doorEvents.Query(new DoorEventQuery(DoorId: doorId, Limit: 5));
        var latest = recent.FirstOrDefault();
        MapInfoStatus.Text = latest is null
            ? Localizer.T("Map.InfoDoorNoEvent")
            : string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.InfoDoorStatus"),
                latest.Granted ? Localizer.T("Map.DoorGranted") : Localizer.T("Map.DoorDenied"),
                latest.OccurredAtUtc.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
              + " ／ " + (latest.Granted ? latest.CardId : latest.CardId);

        var door = _accessDoors.Get(doorId);
        AddInfoAction(Localizer.T("Map.InfoActionOpenDoor"), () => _ = OpenDoorFromMapAsync(doorId));
        if (door?.CameraChannelId is int cameraChannel)
        {
            AddInfoAction(Localizer.T("Map.InfoActionLive"), () =>
            {
                try { LiveWindow.ShowFor(_store, cameraChannel, _manager, this, _playbackFinalizer); }
                catch (Exception ex) { MapStatusText.Text = ex.Message; }
            });
        }

        AddInfoAction(Localizer.T("Map.InfoActionReplay"), () => ReplayLatestDoorEvent(doorId));
        MapInfoEvents.Text = recent.Count == 0
            ? Localizer.T("Map.InfoNoEvents")
            : string.Join("\n", recent.Select(e => string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.InfoEventLine"),
                e.OccurredAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                e.Granted ? Localizer.T("Map.DoorGranted") : Localizer.T("Map.DoorDenied"),
                e.CardId)));
    }

    private void ShowCameraInfo(int channelId)
    {
        var name = _cameraNames.GetValueOrDefault(channelId) ?? string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.ChannelFallback"), channelId);
        MapInfoTitle.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.InfoCameraTitle"), name);

        var recent = _events.ListByRange(channelId, DateTime.UtcNow.AddMinutes(-30), DateTime.UtcNow);
        MapInfoStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Map.InfoCameraStatus"),
            Localizer.T(recent.Count > 0 ? "Map.InfoCameraHasEvent" : "Map.InfoCameraNoEvent"));

        AddInfoAction(Localizer.T("Map.InfoActionLive"), () =>
        {
            try { LiveWindow.ShowFor(_store, channelId, _manager, this, _playbackFinalizer); }
            catch (Exception ex) { MapStatusText.Text = ex.Message; }
        });
        AddInfoAction(Localizer.T("Map.InfoActionReplay"), () => OpenPlayback(channelId));

        var latest = _events.ListByRange(channelId, DateTime.UtcNow.AddHours(-24), DateTime.UtcNow)
            .OrderByDescending(e => e.StartUtc)
            .Take(5)
            .ToList();
        MapInfoEvents.Text = latest.Count == 0
            ? Localizer.T("Map.InfoNoEvents")
            : string.Join("\n", latest.Select(e => string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.InfoEventLine"),
                e.StartUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                EventTypeText.Label(e.EventType),
                string.IsNullOrEmpty(e.Detail) ? string.Empty : EventDetailText.Format(Localizer.Lang, e.Detail))));
    }

    private void ShowIoInfo(PinView pin)
    {
        if (pin.Root.Tag is not string tag || !tag.StartsWith("io:", StringComparison.Ordinal)
            || !int.TryParse(tag.AsSpan("io:".Length), out var channelId))
        {
            return;
        }

        var name = _ioNames.TryGetValue(channelId, out var io) && !string.IsNullOrEmpty(io.Name)
            ? io.Name
            : $"IO #{channelId}";
        MapInfoTitle.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.InfoIoTitle"), name);

        if (string.Equals(pin.IoKind, "do", StringComparison.OrdinalIgnoreCase))
        {
            var on = _doOn.TryGetValue(channelId, out var written) && written;
            MapInfoStatus.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.InfoDoStatus"), Localizer.T(on ? "Map.InfoOn" : "Map.InfoOff"));
            AddInfoAction(Localizer.T("Map.InfoActionDoOn"), () => _ = WriteDoAsync(channelId, true));
            AddInfoAction(Localizer.T("Map.InfoActionDoOff"), () => _ = WriteDoAsync(channelId, false));
        }
        else
        {
            var active = CurrentDiState(channelId);
            MapInfoStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.InfoDiStatus"),
                Localizer.T(active ? "Map.InfoTriggered" : "Map.InfoIdle"));
        }

        if (_ioNames.TryGetValue(channelId, out var ioInfo) && ioInfo.CameraId is int cameraChannel)
        {
            AddInfoAction(Localizer.T("Map.InfoActionLive"), () =>
            {
                try { LiveWindow.ShowFor(_store, cameraChannel, _manager, this, _playbackFinalizer); }
                catch (Exception ex) { MapStatusText.Text = ex.Message; }
            });
        }

        MapInfoEvents.Text = Localizer.T("Map.InfoNoEvents");
    }

    private void ShowZoneInfo(int zoneId)
    {
        var entry = _zoneVisuals.FirstOrDefault(v => v.Zone.Id == zoneId);
        if (entry.Zone is null)
        {
            MapInfoCard.Visibility = Visibility.Collapsed;
            return;
        }

        MapInfoTitle.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.InfoZoneTitle"), entry.Zone.Name);
        var doorCount = ParseZoneIdList(entry.Zone.DoorIdsJson).Count;
        var doCount = ParseZoneIdList(entry.Zone.IoPortIdsJson).Count;
        MapInfoStatus.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Map.InfoZoneStatus"), doorCount, doCount);
        AddInfoAction(Localizer.T("Map.InfoActionZoneOpen"), () => _ = OpenZoneAllAsync(zoneId));

        var doorIds = ParseZoneIdList(entry.Zone.DoorIdsJson).Select(static id => (int)id).ToHashSet();
        var events = new List<DoorEvent>();
        foreach (var doorId in doorIds)
        {
            events.AddRange(_doorEvents.Query(new DoorEventQuery(DoorId: doorId, Limit: 5)));
        }

        var latest = events.OrderByDescending(e => e.OccurredAtUtc).Take(5).ToList();
        MapInfoEvents.Text = latest.Count == 0
            ? Localizer.T("Map.InfoNoEvents")
            : string.Join("\n", latest.Select(e => string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.InfoEventLine"),
                e.OccurredAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                e.Granted ? Localizer.T("Map.DoorGranted") : Localizer.T("Map.DoorDenied"),
                e.CardId)));
    }

    /// <summary>§446 DO 寫出（資訊卡 ON／OFF 鈕用）：成功才更新 <see cref="_doOn"/> 與徽章。</summary>
    private async Task WriteDoAsync(int channelId, bool on, int pulseSeconds = 0)
    {
        if (_ioHost is null)
        {
            MapStatusText.Text = Localizer.T("Map.DoNoHost");
            return;
        }

        try
        {
            var ok = await _ioHost.WriteOutputByIoChannelAsync(channelId, on);
            if (!ok)
            {
                MapStatusText.Text = Localizer.T("Map.DoWriteFailed");
                return;
            }

            _doOn[channelId] = on;
            if (on && pulseSeconds > 0)
            {
                _doPulseUntil[channelId] = DateTime.UtcNow.AddSeconds(pulseSeconds);
            }
            else if (!on)
            {
                _doPulseUntil.Remove(channelId);
            }

            RefreshIoBadges();
        }
        catch (Exception ex)
        {
            MapStatusText.Text = ex.Message;
        }
    }

    private void OnDoorPinClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag
            || !tag.StartsWith("door:", StringComparison.Ordinal)
            || !int.TryParse(tag.AsSpan("door:".Length), out var doorId))
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            // §415：Ctrl+點選切換卡機選取，不開即時畫面。
            if (!_selectedDoorIds.Add(doorId))
            {
                _selectedDoorIds.Remove(doorId);
            }
            UpdateDoorSelectionVisuals();
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.RegionSelected"), _selectedDoorIds.Count);
            e.Handled = true;
            return;
        }

        var door = _accessDoors.Get(doorId);
        var name = door?.Name ?? _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
        // §446：點卡機圖釘同時更新選取資訊卡。
        ShowInfoCard(_pins.FirstOrDefault(p => ReferenceEquals(p.Root, fe)), zoneId: null);
        if (door?.CameraChannelId is int channelId)
        {
            try
            {
                LiveWindow.ShowFor(_store, channelId, _manager, this, _playbackFinalizer);
                MapStatusText.Text = string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Map.DoorLiveOpened"), name);
            }
            catch (Exception ex)
            {
                MapStatusText.Text = string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Map.DoorLiveFailed"), name, ex.Message);
            }
        }
        else
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.DoorNoCamera"), name);
        }

        e.Handled = true;
    }

    private void OnDoorPinRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag
            || !tag.StartsWith("door:", StringComparison.Ordinal)
            || !int.TryParse(tag.AsSpan("door:".Length), out var doorId))
        {
            return;
        }

        var menu = new ContextMenu();
        var openItem = new MenuItem { Header = Localizer.T("Map.DoorOpen") };
        openItem.Click += async (_, _) => await OpenDoorFromMapAsync(doorId);
        var replayItem = new MenuItem { Header = Localizer.T("Map.DoorReplayRecent") };
        replayItem.Click += (_, _) => ReplayLatestDoorEvent(doorId);
        var recordsItem = new MenuItem { Header = Localizer.T("Map.DoorRecentRecords") };
        recordsItem.Click += (_, _) => ShowDoorRecords(doorId);
        menu.Items.Add(openItem);
        menu.Items.Add(replayItem);
        menu.Items.Add(recordsItem);
        menu.PlacementTarget = fe;
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>卡機圖釘對應的門 id（§415）；非卡機或 Tag 不合法回 null。</summary>
    private static int? DoorIdOf(PinView pin)
    {
        if (pin.Type != "door" || pin.Root.Tag is not string tag
            || !tag.StartsWith("door:", StringComparison.Ordinal)
            || !int.TryParse(tag.AsSpan("door:".Length), out var doorId))
        {
            return null;
        }
        return doorId;
    }

    /// <summary>更新所有卡機圖釘的選取外框與「開啟選取卡機」按鈕狀態（§415）。</summary>
    private void UpdateDoorSelectionVisuals()
    {
        foreach (var pin in _pins)
        {
            if (pin.SelectRing is null)
            {
                continue;
            }
            var id = DoorIdOf(pin);
            pin.SelectRing.Visibility = id is int doorId && _selectedDoorIds.Contains(doorId)
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (MapRegionOpenButton is not null)
        {
            MapRegionOpenButton.IsEnabled = _selectedDoorIds.Count > 0;
            MapRegionOpenButton.Content = _selectedDoorIds.Count > 0
                ? $"{Localizer.T("Map.RegionOpen")} ({_selectedDoorIds.Count})"
                : Localizer.T("Map.RegionOpen");
        }

        // §444：選取的門相鄰關聯線加粗高亮。
        ApplyLinkHighlight();
    }

    /// <summary>
    /// §444 關聯線圖層：依 <see cref="MapLinkProjection"/> 從門禁／IO／互鎖設定推導五種線並畫在畫布上。
    /// 節點座標由圖釘的 Tag（<c>door:</c>／<c>camera:</c>／<c>io:</c>）與比例座標換算，缺節點的線略過。
    /// </summary>
    private void RefreshMapLinks()
    {
        foreach (var (_, path) in _linkVisuals)
        {
            try { MapCanvas.Children.Remove(path); } catch { }
        }

        _linkVisuals.Clear();
        if (!_linksVisible || _store is null || _pins.Count == 0)
        {
            return;
        }

        var edges = BuildMapLinkEdges();
        foreach (var edge in edges)
        {
            var color = (Color)ColorConverter.ConvertFromString(edge.StateColorHex);
            var path = new Path
            {
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 1.5,
                Opacity = 0.75,
                IsHitTestVisible = true,
                Tag = $"link:{edge.Key}",
                ToolTip = $"{MapLinkProjection.KindLabel(edge.Kind)}：{edge.Label}",
            };
            Canvas.SetZIndex(path, 1);
            path.MouseEnter += (_, _) =>
            {
                _hoveredLinkKey = edge.Key;
                ApplyLinkHighlight();
            };
            path.MouseLeave += (_, _) =>
            {
                if (_hoveredLinkKey == edge.Key)
                {
                    _hoveredLinkKey = null;
                }

                ApplyLinkHighlight();
            };
            _linkVisuals.Add((edge, path));
            MapCanvas.Children.Add(path);
        }

        LayoutMapLinks();
    }

    /// <summary>§444 從資料庫設定推導關聯線（門↔攝影機、門↔接點、DI→DO、事件→DO、互鎖）。</summary>
    private IReadOnlyList<MapLinkEdge> BuildMapLinkEdges()
    {
        if (_store is null)
        {
            return Array.Empty<MapLinkEdge>();
        }

        var ports = new IoPortRepository(_store);
        var doorCameras = _accessDoors.List()
            .Where(static d => d.CameraChannelId is int)
            .Select(static d => new MapDoorCameraLink(d.Id, d.CameraChannelId!.Value))
            .ToList();

        var doorIos = new List<MapDoorIoLink>();
        foreach (var link in new AccessDoorIoRepository(_store).List().Where(static l => l.Enabled))
        {
            if (link.IoChannelId is int channel)
            {
                doorIos.Add(new MapDoorIoLink(link.DoorId, link.Role, channel));
            }
            else if (link.IoPortId is int portId && ports.Get(portId)?.IoChannelId is int fromPort)
            {
                doorIos.Add(new MapDoorIoLink(link.DoorId, link.Role, fromPort));
            }
        }

        var ioRules = new List<MapIoRuleLink>();
        var ruleRepo = new IoRuleRepository(_store);
        foreach (var rule in ruleRepo.List().Where(static r => r.Enabled))
        {
            if (ports.Get(rule.InputPortId)?.IoChannelId is not int inputChannel)
            {
                continue;
            }

            foreach (var action in ruleRepo.ListActions(rule.Id))
            {
                if (action.ActionKind != IoActionKind.ToggleDo || action.OutputPortId is not long outputPortId)
                {
                    continue;
                }

                if (ports.Get(outputPortId)?.IoChannelId is int outputChannel)
                {
                    ioRules.Add(new MapIoRuleLink(inputChannel, outputChannel));
                }
            }
        }

        var triggers = new List<MapTriggerLink>();
        foreach (var trigger in new AccessIoTriggerRepository(_store).List()
                     .Where(static t => t.Enabled && t.DoorId is not null))
        {
            if (trigger.IoChannelId is int channel)
            {
                triggers.Add(new MapTriggerLink(trigger.DoorId!.Value, channel, trigger.EventType));
            }
            else if (trigger.IoPortId is int portId && ports.Get(portId)?.IoChannelId is int fromPort)
            {
                triggers.Add(new MapTriggerLink(trigger.DoorId!.Value, fromPort, trigger.EventType));
            }
        }

        var interlock = new List<MapInterlockGroupLink>();
        var interlockRepo = new AccessInterlockRepository(_store);
        foreach (var group in interlockRepo.ListGroups())
        {
            var doorIds = interlockRepo.ListDoorIds(group.Id);
            if (doorIds.Count >= 2)
            {
                interlock.Add(new MapInterlockGroupLink(group.Id, doorIds));
            }
        }

        return MapLinkProjection.Project(doorCameras, doorIos, ioRules, triggers, interlock);
    }

    /// <summary>§444 依目前畫布尺寸重算關聯線的貝茲曲線（縮放／視窗改變時呼叫）。</summary>
    private void LayoutMapLinks()
    {
        if (_linkVisuals.Count == 0)
        {
            return;
        }

        var w = MapCanvas.Width;
        var h = MapCanvas.Height;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        var positions = new Dictionary<string, (double X, double Y)>(StringComparer.Ordinal);
        foreach (var pin in _pins)
        {
            if (pin.Root.Tag is string tag)
            {
                positions[tag] = (pin.X * w, pin.Y * h);
            }
        }

        foreach (var (edge, path) in _linkVisuals)
        {
            if (!positions.TryGetValue(edge.Source.PinTag, out var from)
                || !positions.TryGetValue(edge.Target.PinTag, out var to))
            {
                path.Data = null;
                continue;
            }

            var (cx, cy) = MapLinkProjection.ControlPoint(from.X, from.Y, to.X, to.Y);
            var figure = new PathFigure { StartPoint = new Point(from.X, from.Y) };
            figure.Segments.Add(new QuadraticBezierSegment(new Point(cx, cy), new Point(to.X, to.Y), isStroked: true));
            path.Data = new PathGeometry(new[] { figure });
        }

        ApplyLinkHighlight();
    }

    /// <summary>§444 高亮：滑鼠所在的線，或與選取門相鄰的線加粗不透明，其餘變細變淡。</summary>
    private void ApplyLinkHighlight()
    {
        foreach (var (edge, path) in _linkVisuals)
        {
            var related = _hoveredLinkKey == edge.Key
                || _selectedDoorIds.Any(id => MapLinkProjection.TouchesDoor(edge, id));
            path.StrokeThickness = related ? 3.0 : 1.5;
            path.Opacity = related ? 1.0 : 0.55;
        }
    }

    /// <summary>§444 關聯線圖層開關：切換並寫回 <see cref="MapLinksVisibleSettingKey"/>。</summary>
    private void OnMapLinkToggleClicked(object sender, RoutedEventArgs e)
    {
        _linksVisible = !_linksVisible;
        if (_store is not null)
        {
            try
            {
                new SettingsRepository(_store).Set(MapLinksVisibleSettingKey, _linksVisible ? "1" : "0");
            }
            catch (Exception)
            {
                // 記不住設定不該讓圖層切換失效（下次開窗回到預設顯示）。
            }
        }

        if (MapLinkToggleButton is not null)
        {
            MapLinkToggleButton.Content = Localizer.T(_linksVisible ? "Map.LinksOn" : "Map.LinksOff");
        }

        RefreshMapLinks();
    }

    /// <summary>
    /// 框選卡機（§415）：矩形內（以圖釘中心為準）的所有卡機圖釘加入選取。
    /// </summary>
    private void SelectDoorsInMarquee(Point a, Point b)
    {
        var x1 = Math.Min(a.X, b.X);
        var y1 = Math.Min(a.Y, b.Y);
        var x2 = Math.Max(a.X, b.X);
        var y2 = Math.Max(a.Y, b.Y);
        _selectedDoorIds.Clear();
        foreach (var pin in _pins)
        {
            if (DoorIdOf(pin) is not int doorId)
            {
                continue;
            }
            var cx = pin.X * MapCanvas.Width;
            var cy = pin.Y * MapCanvas.Height;
            if (cx >= x1 && cx <= x2 && cy >= y1 && cy <= y2)
            {
                _selectedDoorIds.Add(doorId);
            }
        }
        UpdateDoorSelectionVisuals();
        if (_selectedDoorIds.Count > 0)
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.RegionSelected"), _selectedDoorIds.Count);
        }
    }

    /// <summary>
    /// 區域全開（§415）：二次確認後逐台呼叫 <see cref="PongeeAccessHost.OpenDoorAsync"/>，
    /// 最後在狀態列顯示成功／失敗台數與失敗原因。
    /// </summary>
    private async void OnRegionOpenClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedDoorIds.Count == 0)
        {
            MapStatusText.Text = Localizer.T("Map.RegionNone");
            return;
        }

        var ids = _selectedDoorIds.OrderBy(id => id).ToList();
        var names = ids.Select(id => _doorNames.GetValueOrDefault(id) ?? $"#{id}");
        var confirm = MessageBox.Show(
            this,
            string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.RegionConfirm"), ids.Count, string.Join("、", names)),
            Title,
            MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var host = new PongeeAccessHost(_store);
        var success = 0;
        var failures = new List<string>();
        foreach (var id in ids)
        {
            var name = _doorNames.GetValueOrDefault(id) ?? $"#{id}";
            try
            {
                var result = await host.OpenDoorAsync(id);
                if (result.Opened)
                {
                    success++;
                }
                else
                {
                    failures.Add(string.Format(
                        CultureInfo.InvariantCulture, Localizer.T("Map.RegionFailureLine"), name, result.Message));
                }
            }
            catch (Exception ex)
            {
                failures.Add(string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Map.RegionFailureLine"), name, ex.Message));
            }
        }

        var detail = failures.Count == 0 ? string.Empty : "（" + string.Join("；", failures) + "）";
        MapStatusText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Map.RegionResult"), success, failures.Count, detail);
        RefreshDoorPins();
    }

    /// <summary>
    /// 卡機右鍵「看最近一次刷卡回放」：查該卡機最新一筆 <c>door_events</c>，
    /// 用它的 <c>occurred_at_utc</c> 開綁定攝影機的 <see cref="PlaybackWindow"/>；
    /// 沒紀錄、沒綁攝影機或開窗失敗時在狀態列說明。
    /// </summary>
    private void ReplayLatestDoorEvent(int doorId)
    {
        var name = _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
        var latest = _doorEvents.Query(new DoorEventQuery(DoorId: doorId, Limit: 1)).FirstOrDefault();
        if (latest is null)
        {
            var noRecord = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.DoorReplayNoRecord"), name);
            MapStatusText.Text = noRecord;
            // §428：沒有任何刷卡紀錄時只有狀態列會變，看起來像「點了沒反應」——明確跳提示。
            MessageBox.Show(this, noRecord, Localizer.T("Map.DoorReplayRecent"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var door = _accessDoors.Get(doorId);
        if (door?.CameraChannelId is not int channelId)
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.DoorReplayNoCamera"), name);
            return;
        }

        try
        {
            // §428：從刷卡前 3 秒開始播（刷卡瞬間之前的畫面才是要看的原因）。
            var focusUtc = MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc);
            var playback = new PlaybackWindow(
                _store,
                channelId,
                focusUtc,
                autoPlayLatest: false,
                playbackFinalizer: _playbackFinalizer) { Owner = this };
            playback.Show();
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.DoorReplayOpened"),
                name,
                focusUtc.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.DoorReplayFailed"), name, ex.Message);
        }
    }

    private async Task OpenDoorFromMapAsync(int doorId)
    {
        var name = _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
        try
        {
            var host = new PongeeAccessHost(_store);
            var result = await host.OpenDoorAsync(doorId);
            MapStatusText.Text = result.Opened
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorOpened"), name)
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorOpenFailed"), result.Message);
        }
        catch (Exception ex)
        {
            MapStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorOpenFailed"), ex.Message);
        }

        RefreshDoorPins();
    }

    /// <summary>
    /// 卡機進出紀錄視窗（§413）：最近 10 筆加上卡號／放行拒絕／日期範圍篩選、
    /// CSV 匯出（UTF-8 BOM、首行註解沿用 access.eventsComment），雙擊一列可開
    /// 綁定攝影機即時畫面（2 分鐘內）或該時間點回放。
    /// </summary>
    private void ShowDoorRecords(int doorId)
    {
        var name = _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
        IReadOnlyList<DoorEvent> current = Array.Empty<DoorEvent>();

        var cardBox = new TextBox { Width = 120, Margin = new Thickness(4, 0, 10, 0) };
        var resultCombo = new ComboBox { Width = 110, Margin = new Thickness(4, 0, 10, 0) };
        resultCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Map.DoorFilterAll"), Tag = null });
        resultCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Map.DoorFilterGranted"), Tag = true });
        resultCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Map.DoorFilterDenied"), Tag = false });
        resultCombo.SelectedIndex = 0;
        var fromPicker = new DatePicker { Width = 120, Margin = new Thickness(4, 0, 10, 0) };
        var toPicker = new DatePicker { Width = 120, Margin = new Thickness(4, 0, 10, 0) };
        var applyButton = new Button { Content = Localizer.T("Map.DoorFilterApply"), Padding = new Thickness(10, 3, 10, 3) };
        var exportButton = new Button { Content = Localizer.T("Map.DoorExportCsv"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        var statusText = new TextBlock { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        filters.Children.Add(new TextBlock { Text = Localizer.T("Map.DoorFilterCard"), VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(cardBox);
        filters.Children.Add(new TextBlock { Text = Localizer.T("Map.DoorFilterResult"), VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(resultCombo);
        filters.Children.Add(new TextBlock { Text = Localizer.T("Map.DoorFilterFrom"), VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(fromPicker);
        filters.Children.Add(new TextBlock { Text = Localizer.T("Map.DoorFilterTo"), VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(toPicker);
        filters.Children.Add(applyButton);
        filters.Children.Add(exportButton);

        var list = new ListBox
        {
            MinHeight = 240,
            MinWidth = 620,
            MaxHeight = 380,
            DisplayMemberPath = nameof(DoorRecordRow.Display),
        };
        var root = new DockPanel { Margin = new Thickness(10) };
        DockPanel.SetDock(filters, Dock.Top);
        DockPanel.SetDock(statusText, Dock.Bottom);
        root.Children.Add(filters);
        root.Children.Add(statusText);
        root.Children.Add(list);

        void Refresh()
        {
            var card = cardBox.Text.Trim();
            var granted = resultCombo.SelectedItem is ComboBoxItem { Tag: bool g } ? g : (bool?)null;
            var fromUtc = fromPicker.SelectedDate is { } fromDate
                ? DateTime.SpecifyKind(fromDate.Date, DateTimeKind.Local).ToUniversalTime()
                : (DateTime?)null;
            var toUtc = toPicker.SelectedDate is { } toDate
                ? DateTime.SpecifyKind(toDate.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime()
                : (DateTime?)null;

            var events = _doorEvents.Query(new DoorEventQuery(DoorId: doorId, Limit: 10))
                .Where(ev => card.Length == 0 || ev.CardId.Contains(card, StringComparison.OrdinalIgnoreCase))
                .Where(ev => granted is null || ev.Granted == granted)
                .Where(ev => fromUtc is null || ev.OccurredAtUtc >= fromUtc)
                .Where(ev => toUtc is null || ev.OccurredAtUtc < toUtc)
                .ToList();
            current = events;
            var rows = events.Select(ev => new DoorRecordRow(ev, string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.DoorRecordLine"),
                ev.OccurredAtUtc.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ev.CardId,
                ev.Direction,
                ev.Granted ? Localizer.T("Map.DoorGranted") : Localizer.T("Map.DoorDenied"),
                ev.Reason))).ToList();
            if (rows.Count == 0)
            {
                rows.Add(new DoorRecordRow(null, Localizer.T("Map.DoorNoRecords")));
            }
            list.ItemsSource = rows;
        }

        applyButton.Click += (_, _) => Refresh();
        cardBox.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                Refresh();
                e.Handled = true;
            }
        };
        resultCombo.SelectionChanged += (_, _) => Refresh();
        exportButton.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "CSV|*.csv",
                FileName = $"door-records-{doorId}.csv",
                Title = Localizer.T("Map.DoorExportCsv"),
            };
            if (dlg.ShowDialog() != true)
            {
                return;
            }

            try
            {
                System.IO.File.WriteAllText(dlg.FileName, BuildDoorRecordsCsv(current), new UTF8Encoding(true));
                statusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorCsvExported"), dlg.FileName);
            }
            catch (Exception ex)
            {
                statusText.Text = ex.Message;
            }
        };
        list.MouseDoubleClick += (_, _) =>
        {
            if (list.SelectedItem is DoorRecordRow { Event: { } ev })
            {
                OpenDoorRecord(doorId, ev, statusText);
            }
        };

        var win = new Window
        {
            Title = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorRecordsTitle"), name),
            Content = root,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 760,
            Height = 520,
            ShowInTaskbar = false,
        };
        Refresh();
        win.ShowDialog();
    }

    /// <summary>卡機進出紀錄 CSV（§413）：UTF-8 BOM、首行註解沿用 access.eventsComment 開關。</summary>
    private string BuildDoorRecordsCsv(IReadOnlyList<DoorEvent> events)
    {
        var sb = new StringBuilder();
        if (_store is not null && AccessPageCatalog.ReadEventsComment(_store))
        {
            sb.AppendLine(AccessPageCatalog.ExportCommentLine("map-door-records", events.Count));
        }

        sb.AppendLine(string.Join(',', new[]
        {
            Localizer.T("Map.DoorCsvTime"),
            Localizer.T("Map.DoorCsvCard"),
            Localizer.T("Map.DoorCsvDirection"),
            Localizer.T("Map.DoorCsvResult"),
            Localizer.T("Map.DoorCsvReason"),
        }.Select(CsvCell)));
        foreach (var ev in events)
        {
            sb.AppendLine(string.Join(',', new[]
            {
                ev.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                ev.CardId,
                ev.Direction,
                ev.Granted ? Localizer.T("Map.DoorGranted") : Localizer.T("Map.DoorDenied"),
                ev.Reason,
            }.Select(CsvCell)));
        }
        return sb.ToString();
    }

    private static string CsvCell(string? text)
        => $"\"{(text ?? string.Empty).Replace("\"", "\"\"")}\"";

    /// <summary>雙擊卡機進出紀錄（§413）：2 分鐘內開綁定攝影機即時畫面，否則開該時間點回放。</summary>
    private void OpenDoorRecord(int doorId, DoorEvent ev, TextBlock statusText)
    {
        var name = _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
        var door = _accessDoors.Get(doorId);
        if (door?.CameraChannelId is not int channelId)
        {
            statusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorNoCamera"), name);
            return;
        }

        try
        {
            if ((DateTime.UtcNow - ev.OccurredAtUtc).TotalMinutes <= 2)
            {
                LiveWindow.ShowFor(_store, channelId, _manager, this, _playbackFinalizer);
                statusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorLiveOpened"), name);
            }
            else
            {
                var playback = new PlaybackWindow(
                    _store,
                    channelId,
                    ev.OccurredAtUtc,
                    autoPlayLatest: false,
                    playbackFinalizer: _playbackFinalizer) { Owner = this };
                playback.Show();
                statusText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Map.DoorReplayOpened"),
                    name,
                    ev.OccurredAtUtc.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            }
        }
        catch (Exception ex)
        {
            statusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorReplayFailed"), name, ex.Message);
        }
    }

    /// <summary>依最近一次刷卡事件更新每顆卡機圖釘顏色與徽章（放行綠／拒絕紅／無紀錄藍）。</summary>
    private void RefreshDoorPins()
    {
        RefreshIoBadges();
        foreach (var pin in _pins)
        {
            if (pin.Type != "door" || pin.Root.Tag is not string tag
                || !tag.StartsWith("door:", StringComparison.Ordinal)
                || !int.TryParse(tag.AsSpan("door:".Length), out var doorId))
            {
                continue;
            }

            var name = _doorNames.GetValueOrDefault(doorId) ?? $"#{doorId}";
            var latest = _doorEvents.Query(new DoorEventQuery(DoorId: doorId, Limit: 1)).FirstOrDefault();
            var color = latest is null
                ? ColorDoorIdle
                : (latest.Granted ? ColorDoorGranted : ColorDoorDenied);
            var icon = MapPinIcons.Brush(latest is null
                ? "door_normal"
                : (latest.Granted ? "door_granted" : "door_denied"));
            pin.Shape.Fill = icon ?? new SolidColorBrush(color);

            // §414：心跳明確標記離線才顯示離線樣式；沒有心跳資料（null）視為未知，不誤判離線。
            var heartbeat = _accessHeartbeats.Get(AccessHeartbeatKind.Door, doorId);
            var offline = heartbeat is { Online: false };
            var heartbeatAt = heartbeat?.LastAttemptUtc ?? heartbeat?.LastOkUtc;
            var heartbeatText = heartbeatAt is { } at
                ? at.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : "—";
            pin.Root.Opacity = offline ? 0.45 : 1.0;
            if (pin.OfflineMark is not null)
            {
                pin.OfflineMark.Visibility = offline ? Visibility.Visible : Visibility.Collapsed;
            }
            var baseTip = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorTip"), name);
            pin.Root.ToolTip = offline
                ? baseTip + "\n" + string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoorOfflineTip"), heartbeatText)
                : baseTip;
            if (offline)
            {
                if (_doorOffline.Add(doorId))
                {
                    MapStatusText.Text = string.Format(
                        CultureInfo.InvariantCulture, Localizer.T("Map.DoorOfflineStatus"), name, heartbeatText);
                }
            }
            else
            {
                _doorOffline.Remove(doorId);
            }

            var stroke = new SolidColorBrush(offline ? ColorGray : color);
            if (ReferenceEquals(pin, _doorFlashPin) && _doorFlashOn)
            {
                _doorFlashBaseStroke = stroke;
            }
            else
            {
                pin.Shape.Stroke = stroke;
            }

            if (pin.Badge is not null)
            {
                if (latest is null)
                {
                    pin.Badge.Visibility = Visibility.Collapsed;
                    _doorLastSeenUtc.Remove(doorId);
                }
                else
                {
                    if (pin.BadgeText is not null)
                    {
                        pin.BadgeText.Text = string.Format(
                            CultureInfo.InvariantCulture,
                            Localizer.T("Map.DoorBadge"),
                            name,
                            latest.OccurredAtUtc.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                            latest.CardId);
                    }
                    pin.Badge.Background = new SolidColorBrush(latest.Granted ? ColorDoorGranted : ColorDoorDenied);
                    pin.Badge.Visibility = Visibility.Visible;

                    // §412：比上次看到的時間新就是新事件，白框＋放大閃一下。
                    if (_doorLastSeenUtc.TryGetValue(doorId, out var previous) && latest.OccurredAtUtc > previous)
                    {
                        FlashDoorPin(pin);
                        ShowSwipeLiveIfEnabled(doorId, name, pin.MapDeviceId);
                    }
                    _doorLastSeenUtc[doorId] = latest.OccurredAtUtc;
                }
            }
            else if (latest is not null)
            {
                _doorLastSeenUtc[doorId] = latest.OccurredAtUtc;
            }
        }
    }

    /// <summary>
    /// §428 刷卡即時畫面：地圖編輯器開啟「刷卡時顯示即時畫面」時，偵測到新刷卡就開綁定攝影機的
    /// 即時畫面，顯示設定的秒數後自動關閉。失敗只影響這個輔助畫面，不影響圖釘更新。
    /// </summary>
    private void ShowSwipeLiveIfEnabled(int doorId, string name, int? mapDeviceId)
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            var settings = new SettingsRepository(_store);
            // §429：這顆卡機圖釘有自己的設定就用它，沒設定才跟隨全域（地圖編輯器左欄）。
            var pinEnabled = mapDeviceId is int pid ? settings.Get(MapDoorSwipe.LiveOnSwipeKey(pid)) : null;
            var pinSeconds = mapDeviceId is int pid2 ? settings.Get(MapDoorSwipe.LiveSecondsKey(pid2)) : null;
            if (!MapDoorSwipe.LiveEnabled(pinEnabled, settings.Get(MapDoorSwipe.LiveOnSwipeSettingKey)))
            {
                return;
            }

            if (_accessDoors.Get(doorId)?.CameraChannelId is not int channelId)
            {
                return;
            }

            var seconds = MapDoorSwipe.LiveSeconds(pinSeconds, settings.Get(MapDoorSwipe.LiveSecondsSettingKey));
            LiveWindow.ShowForSeconds(_store, channelId, seconds, _manager, this, _playbackFinalizer);
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.DoorLiveAutoOpened"), name, seconds);
        }
        catch (Exception)
        {
            // 刷卡即時畫面是輔助功能；開不起來（例如沒有可用解碼器）不該讓地圖更新中斷。
        }
    }

    /// <summary>卡機圖釘收到新事件時閃爍（§412）：白框＋放大，比照攝影機 _flashTimer。</summary>
    private void FlashDoorPin(PinView pin)
    {
        if (_doorFlashPin is not null)
        {
            StopDoorFlash();
        }

        _doorFlashPin = pin;
        _doorFlashTicks = 0;
        _doorFlashOn = false;
        _doorFlashBaseStroke = pin.Shape.Stroke;
        _doorFlashBaseThickness = pin.Shape.StrokeThickness;
        _doorFlashTimer.Start();
    }

    private void OnDoorFlashTick(object? sender, EventArgs e)
    {
        _doorFlashTicks++;
        if (_doorFlashTicks > 10)
        {
            StopDoorFlash();
            return;
        }

        if (_doorFlashPin is null)
        {
            return;
        }

        _doorFlashOn = !_doorFlashOn;
        _doorFlashPin.Shape.Stroke = _doorFlashOn ? Brushes.White : (_doorFlashBaseStroke ?? Brushes.White);
        _doorFlashPin.Shape.StrokeThickness = _doorFlashOn ? 4 : _doorFlashBaseThickness;
        _doorFlashPin.Root.RenderTransformOrigin = new Point(0.5, 0.5);
        _doorFlashPin.Root.RenderTransform = _doorFlashOn
            ? new ScaleTransform(1.35, 1.35)
            : Transform.Identity;
    }

    private void StopDoorFlash()
    {
        _doorFlashTimer.Stop();
        if (_doorFlashPin is not null)
        {
            _doorFlashPin.Shape.Stroke = _doorFlashBaseStroke ?? Brushes.White;
            _doorFlashPin.Shape.StrokeThickness = _doorFlashBaseThickness;
            _doorFlashPin.Root.RenderTransform = Transform.Identity;
        }

        _doorFlashPin = null;
        _doorFlashOn = false;
    }

    /// <summary>
    /// 依目前畫布大小重新擺放圖釘（與攝影機的涵蓋扇形）。
    /// </summary>
    /// <remarks>
    /// 座標存的是比例，乘上畫布尺寸就是像素位置。圖釘本身維持 18×18 不隨縮放變小：
    /// 一張 4000px 的平面圖塞進視窗大約是 0.3 倍，若圖釘也跟著縮，全部只剩 5px 的點，
    /// 反而比原本要拉捲軸更難點。
    /// </remarks>
    private void LayoutPins()
    {
        var w = MapCanvas.Width;
        var h = MapCanvas.Height;

        foreach (var p in _pins)
        {
            var cx = p.X * w;
            var cy = p.Y * h;
            Canvas.SetLeft(p.Root, cx - PinCenter);
            Canvas.SetTop(p.Root, cy - PinCenter);

            if (p.Sector is { } sector)
            {
                // 扇形是圖釘本身的子元素，所以它拿到的座標是「圖釘內部」的座標系，不是畫布座標系。
                // 這裡原本傳畫布上的 (cx, cy)，等於把頂點又往右下推了半個圖釘（18/2=9px），
                // 整個扇形因此偏離它標示的鏡頭。扇形的頂點永遠是圖釘中心 (9, 9)。
                // 半徑仍要跟著圖縮放，因為它代表實際拍得到的距離。
                sector.Data = CreateSector(
                    PinCenter,
                    PinCenter,
                    p.Angle,
                    p.FovDeg,
                    p.RadiusPx * _zoom);
            }

            if (p.Badge is { } badge)
            {
                Canvas.SetLeft(badge, cx + PinCenter + 4);
                Canvas.SetTop(badge, cy - PinCenter - 2);
            }
        }

        // §444：圖釘移動後關聯線也跟著重算。
        LayoutMapLinks();
        // §445：分區多邊形與標籤也依畫布尺寸重算。
        LayoutMapZones();
    }

    /// <summary>
    /// §445 分區圖層：讀 <c>map_zones</c> 畫多邊形（填色＋描邊＋標籤），點分區可選取區內圖釘，
    /// 右鍵／工具列「區域全開（含 DO）」。
    /// </summary>
    private void RefreshMapZones()
    {
        foreach (var (_, _, shape, label) in _zoneVisuals)
        {
            try
            {
                MapCanvas.Children.Remove(shape);
                MapCanvas.Children.Remove(label);
            }
            catch
            {
                // 畫布已換圖時個別移除失敗不影響後續重建。
            }
        }

        _zoneVisuals.Clear();
        _selectedZoneId = null;
        UpdateZoneOpenButton();
        if (!_zonesVisible || _store is null || _currentMapId <= 0)
        {
            return;
        }

        var zones = new MapZoneRepository(_store).List(_currentMapId).Where(static z => z.Enabled);
        foreach (var zone in zones)
        {
            var points = MapZonePolygon.Parse(zone.PolygonJson);
            if (points.Count < 3)
            {
                continue;
            }

            var color = ParseZoneColor(zone.Color);
            var shape = new Path
            {
                Fill = new SolidColorBrush(color) { Opacity = Math.Clamp(zone.Opacity, 0, 1) },
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 1.5,
                IsHitTestVisible = true,
                Tag = $"zone:{zone.Id}",
                ToolTip = zone.Name,
            };
            Canvas.SetZIndex(shape, 0);
            shape.MouseLeftButtonUp += OnZoneShapeClick;
            shape.MouseRightButtonUp += OnZoneShapeRightClick;

            var label = new TextBlock
            {
                Text = zone.Name,
                Foreground = Brushes.White,
                FontSize = 11,
                IsHitTestVisible = false,
                Tag = $"zone-label:{zone.Id}",
            };
            Canvas.SetZIndex(label, 2);

            _zoneVisuals.Add((zone, points, shape, label));
            MapCanvas.Children.Add(shape);
            MapCanvas.Children.Add(label);
        }

        LayoutMapZones();
    }

    /// <summary>§445 依畫布尺寸重算分區多邊形與標籤位置（縮放／視窗改變時呼叫）。</summary>
    private void LayoutMapZones()
    {
        if (_zoneVisuals.Count == 0)
        {
            return;
        }

        var w = MapCanvas.Width;
        var h = MapCanvas.Height;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        for (var i = 0; i < _zoneVisuals.Count; i++)
        {
            var (zone, points, shape, label) = _zoneVisuals[i];
            var figure = new PathFigure { StartPoint = new Point(points[0].X * w, points[0].Y * h), IsClosed = true, IsFilled = true };
            for (var p = 1; p < points.Count; p++)
            {
                figure.Segments.Add(new LineSegment(new Point(points[p].X * w, points[p].Y * h), isStroked: true));
            }

            shape.Data = new PathGeometry(new[] { figure });

            var center = MapZonePolygon.LabelPosition(points);
            Canvas.SetLeft(label, center.X * w + 4);
            Canvas.SetTop(label, center.Y * h - 8);
        }
    }

    private static Color ParseZoneColor(string? hex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && ColorConverter.ConvertFromString(hex) is Color color)
            {
                return color;
            }
        }
        catch (FormatException)
        {
            // 顏色字串壞掉就用預設色，不要讓整個分區圖層消失。
        }

        return Color.FromRgb(0x2A, 0x5C, 0x8A);
    }

    /// <summary>§445 解析分區的 id 陣列 JSON（<c>door_ids_json</c>／<c>io_port_ids_json</c>）；壞格式回空。</summary>
    private static IReadOnlyList<long> ParseZoneIdList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<long>();
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<long>();
            }

            var ids = new List<long>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var id) && id > 0)
                {
                    ids.Add(id);
                }
            }

            return ids;
        }
        catch (JsonException)
        {
            return Array.Empty<long>();
        }
    }

    private void OnZoneShapeClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && TryParseZoneId(tag, out var zoneId))
        {
            SelectZone(zoneId);
            e.Handled = true;
        }
    }

    private void OnZoneShapeRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || !TryParseZoneId(tag, out var zoneId))
        {
            return;
        }

        var menu = new ContextMenu();
        var openItem = new MenuItem { Header = Localizer.T("Map.ZoneOpen") };
        openItem.Click += async (_, _) => await OpenZoneAllAsync(zoneId);
        menu.Items.Add(openItem);
        menu.PlacementTarget = (FrameworkElement)sender;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static bool TryParseZoneId(string tag, out int zoneId)
    {
        zoneId = 0;
        return tag.StartsWith("zone:", StringComparison.Ordinal)
               && int.TryParse(tag.AsSpan("zone:".Length), out zoneId);
    }

    /// <summary>§445 選取分區：把分區多邊形內的卡機圖釘（與分區設定的門）加入選取。</summary>
    private void SelectZone(int zoneId)
    {
        var entry = _zoneVisuals.FirstOrDefault(v => v.Zone.Id == zoneId);
        if (entry.Zone is null)
        {
            return;
        }

        _selectedZoneId = zoneId;
        _selectedDoorIds.Clear();
        foreach (var pin in _pins)
        {
            if (pin.Type == "door" && DoorIdOf(pin) is int doorId
                && MapZonePolygon.Contains(entry.Points, pin.X, pin.Y))
            {
                _selectedDoorIds.Add(doorId);
            }
        }

        foreach (var id in ParseZoneIdList(entry.Zone.DoorIdsJson))
        {
            _selectedDoorIds.Add((int)id);
        }

        UpdateDoorSelectionVisuals();
        UpdateZoneOpenButton();
        // §446：選取分區時資訊卡顯示區名、門數與最近事件。
        ShowInfoCard(pin: null, zoneId);
        MapStatusText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Map.ZoneSelected"), entry.Zone.Name, _selectedDoorIds.Count);
    }

    private void UpdateZoneOpenButton()
    {
        if (MapZoneOpenButton is not null)
        {
            MapZoneOpenButton.IsEnabled = _selectedZoneId is not null;
        }
    }

    /// <summary>§445 分區圖層開關：切換並寫回 <see cref="MapZonesVisibleSettingKey"/>。</summary>
    private void OnMapZoneToggleClicked(object sender, RoutedEventArgs e)
    {
        _zonesVisible = !_zonesVisible;
        if (_store is not null)
        {
            try
            {
                new SettingsRepository(_store).Set(MapZonesVisibleSettingKey, _zonesVisible ? "1" : "0");
            }
            catch (Exception)
            {
                // 記不住設定不該讓圖層切換失效。
            }
        }

        if (MapZoneToggleButton is not null)
        {
            MapZoneToggleButton.Content = Localizer.T(_zonesVisible ? "Map.ZonesOn" : "Map.ZonesOff");
        }

        RefreshMapZones();
    }

    /// <summary>§445 工具列「區域全開（含 DO）」：對目前選取的分區執行。</summary>
    private async void OnZoneOpenClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedZoneId is not int zoneId)
        {
            MapStatusText.Text = Localizer.T("Map.RegionNone");
            return;
        }

        await OpenZoneAllAsync(zoneId);
    }

    /// <summary>
    /// §445 區域全開（含 DO）：沿用 §415 的二次確認，逐台 <c>OpenDoorAsync</c>，並對分區的 DO 接點與
    /// 各門的 <c>lock_relay</c> 接點寫 ON（有 <c>pulse_seconds</c> 的排程寫回 OFF），狀態列顯示成功／失敗摘要。
    /// </summary>
    private async Task OpenZoneAllAsync(int zoneId)
    {
        if (_store is null)
        {
            return;
        }

        var zone = new MapZoneRepository(_store).Get(zoneId);
        if (zone is null)
        {
            return;
        }

        var points = MapZonePolygon.Parse(zone.PolygonJson);
        var doorIds = new SortedSet<int>(ParseZoneIdList(zone.DoorIdsJson).Select(static id => (int)id));
        if (points.Count >= 3)
        {
            foreach (var pin in _pins)
            {
                if (pin.Type == "door" && DoorIdOf(pin) is int doorId
                    && MapZonePolygon.Contains(points, pin.X, pin.Y))
                {
                    doorIds.Add(doorId);
                }
            }
        }

        var ports = new IoPortRepository(_store);
        var doTargets = new List<(int ChannelId, int PulseSeconds)>();
        foreach (var portId in ParseZoneIdList(zone.IoPortIdsJson))
        {
            if (ports.Get(portId)?.IoChannelId is int channel)
            {
                doTargets.Add((channel, 0));
            }
        }

        var doorIos = new AccessDoorIoRepository(_store);
        foreach (var doorId in doorIds)
        {
            if (doorIos.Get(doorId, "lock_relay") is not { } link)
            {
                continue;
            }

            var channel = link.IoChannelId ?? (link.IoPortId is int portId ? ports.Get(portId)?.IoChannelId : null);
            if (channel is int lockChannel)
            {
                doTargets.Add((lockChannel, link.PulseSeconds));
            }
        }

        if (doorIds.Count == 0 && doTargets.Count == 0)
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.ZoneOpenNothing"), zone.Name);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.ZoneOpenConfirm"), zone.Name, doorIds.Count, doTargets.Count),
            Title,
            MessageBoxButton.YesNo);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var host = new PongeeAccessHost(_store);
        var success = 0;
        var failures = new List<string>();
        foreach (var id in doorIds)
        {
            var name = _doorNames.GetValueOrDefault(id) ?? $"#{id}";
            try
            {
                var result = await host.OpenDoorAsync(id);
                if (result.Opened)
                {
                    success++;
                }
                else
                {
                    failures.Add(string.Format(
                        CultureInfo.InvariantCulture, Localizer.T("Map.RegionFailureLine"), name, result.Message));
                }
            }
            catch (Exception ex)
            {
                failures.Add(string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Map.RegionFailureLine"), name, ex.Message));
            }
        }

        var doTriggered = 0;
        foreach (var (channelId, pulseSeconds) in doTargets)
        {
            try
            {
                if (_ioHost is not null && await _ioHost.WriteOutputByIoChannelAsync(channelId, true))
                {
                    doTriggered++;
                    if (pulseSeconds > 0)
                    {
                        _ = PulseZoneDoOffAsync(channelId, pulseSeconds);
                    }
                }
            }
            catch (Exception)
            {
                // 個別 DO 寫出失敗不影響其他門／DO，也不中斷摘要。
            }
        }

        var detail = failures.Count == 0 ? string.Empty : "（" + string.Join("；", failures) + "）";
        MapStatusText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Map.ZoneOpenResult"),
            zone.Name,
            success,
            failures.Count,
            doTriggered) + detail;
        RefreshDoorPins();
    }

    private async Task PulseZoneDoOffAsync(int channelId, int pulseSeconds)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, pulseSeconds)));
            if (_ioHost is not null)
            {
                await _ioHost.WriteOutputByIoChannelAsync(channelId, false);
            }
        }
        catch (Exception)
        {
            // 脈衝寫回失敗只留下 ON 狀態，下一次同區全開會再寫一次。
        }
    }

    /// <summary>
    /// 圖釘單擊：攝影機開該點位的即時畫面，IO 則在狀態列顯示名稱（IO 本身沒有影像）。
    /// </summary>
    /// <remarks>
    /// 原本單一 <c>OnPinClick</c> 掛在 <c>MouseLeftButtonUp</c> 上再判斷 <c>e.RightButton</c>，
    /// 但左鍵事件永遠不會帶右鍵狀態，於是「右鍵回放」實際上是死碼——操作員按右鍵只會看到
    /// 一行文字。左右鍵因此拆成兩個獨立處理常式。
    ///
    /// <para>
    /// 開窗一律走 <see cref="LiveWindow.ShowFor"/>：同一顆圖釘被連點時只會把已開著的視窗提到
    /// 最前面。直接 <c>new LiveWindow(...)</c> 會讓同一個頻道疊出好幾個一模一樣的小視窗，
    /// 每個都各自拉一條 RTSP 連線——操作員看到的卻是「怎麼點都只多一個蓋在上面」。
    /// </para>
    /// </remarks>
    private void OnPinLiveClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag)
        {
            return;
        }

        if (tag.StartsWith("camera:", StringComparison.Ordinal))
        {
            var channelId = int.Parse(tag.AsSpan("camera:".Length));
            // §446：點攝影機圖釘同時更新選取資訊卡。
            ShowInfoCard(_pins.FirstOrDefault(p => ReferenceEquals(p.Root, fe)), zoneId: null);
            try
            {
                LiveWindow.ShowFor(_store, channelId, _manager, this, _playbackFinalizer);
            }
            catch
            {
                // 即時畫面開不起來（頻道被刪、解碼器缺失）時退回回放，至少看得到該點位的錄影。
                OpenPlayback(channelId);
            }

            e.Handled = true;
            return;
        }

        MapStatusText.Text = fe.ToolTip as string ?? tag;
        e.Handled = true;
    }

    /// <summary>
    /// 圖釘右鍵：開此點位的錄影回放。IO 圖釘會回放它綁定的攝影機（未綁定時僅顯示名稱）。
    /// </summary>
    /// <summary>§432 從圖釘 Tag（<c>io:{channelId}</c>）取出 IO 通道 id。</summary>
    private static bool TryDoChannelId(FrameworkElement root, out int channelId)
    {
        channelId = 0;
        return root.Tag is string tag
               && tag.StartsWith("io:", StringComparison.Ordinal)
               && int.TryParse(tag.AsSpan("io:".Length), out channelId);
    }

    /// <summary>§432 目前 DO 狀態：優先用剛剛寫出的值，否則讀監視器的通道狀態（讀不到視為 OFF）。</summary>
    private bool CurrentDoState(int channelId)
    {
        if (_ioHost is null || _io.GetChannel(channelId) is not { } channel)
        {
            return false;
        }

        return _ioHost.States(channel.DeviceId).FirstOrDefault(s => s.ChannelId == channelId)?.Active == true;
    }

    /// <summary>§432 DO 圖釘左鍵：切換該輸出 ON／OFF（走 IoMonitorHost 的 Modbus 寫出），狀態列回報結果。</summary>
    private async void OnDoPinClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || !TryDoChannelId(fe, out var channelId))
        {
            return;
        }

        e.Handled = true;
        ShowInfoCard(_pins.FirstOrDefault(p => ReferenceEquals(p.Root, fe)), zoneId: null);
        var name = _ioNames.TryGetValue(channelId, out var io) && !string.IsNullOrEmpty(io.Name)
            ? io.Name
            : $"DO #{channelId}";
        if (_ioHost is null)
        {
            MapStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoNoHost"), name);
            return;
        }

        var next = !(_doOn.TryGetValue(channelId, out var cached) ? cached : CurrentDoState(channelId));
        try
        {
            var ok = await _ioHost.WriteOutputByIoChannelAsync(channelId, next);
            if (!ok)
            {
                MapStatusText.Text = string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Map.DoFailed"), name, Localizer.T("Map.DoWriteFailed"));
                return;
            }

            _doOn[channelId] = next;
            var pin = _pins.FirstOrDefault(p => ReferenceEquals(p.Root, fe));
            if (pin is not null)
            {
                pin.Shape.Stroke = new SolidColorBrush(next ? ColorGreen : Colors.White);
                pin.Shape.StrokeThickness = next ? 3 : 2;
            }

            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.DoToggled"), name, next ? "ON" : "OFF");
            RefreshIoBadges();
        }
        catch (Exception ex)
        {
            MapStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Map.DoFailed"), name, ex.Message);
        }
    }

    private void OnPinPlaybackClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe)
        {
            return;
        }

        var channelId = fe.Tag is string tag && tag.StartsWith("camera:", StringComparison.Ordinal)
            ? int.Parse(tag.AsSpan("camera:".Length))
            : _pins.FirstOrDefault(p => ReferenceEquals(p.Root, fe))?.LookupChannel;

        if (channelId is int id)
        {
            OpenPlayback(id);
        }
        else
        {
            MapStatusText.Text = fe.ToolTip as string ?? string.Empty;
        }

        e.Handled = true;
    }

    private void OpenPlayback(int channelId)
    {
        try
        {
            // 帶入頻道還不夠：不自動起播就只是一台空回放。圖釘右鍵要看到的是「這台剛才的畫面」。
            var playback = new PlaybackWindow(_store, channelId, null, autoPlayLatest: true, playbackFinalizer: _playbackFinalizer) { Owner = this };
            playback.Show();
        }
        catch (Exception ex)
        {
            MapStatusText.Text = ex.Message;
        }
    }

    private static Geometry CreateSector(double cx, double cy, double angleDeg, double fovDeg, double radius)
    {
        double ToRad(double d) => d * Math.PI / 180.0;
        var p0 = new Point(cx, cy);
        var a1 = ToRad(angleDeg - fovDeg / 2);
        var a2 = ToRad(angleDeg + fovDeg / 2);
        var p1 = new Point(cx + radius * Math.Cos(a1), cy + radius * Math.Sin(a1));
        var p2 = new Point(cx + radius * Math.Cos(a2), cy + radius * Math.Sin(a2));

        var fig = new PathFigure { StartPoint = p0, IsClosed = true, IsFilled = true };
        fig.Segments.Add(new LineSegment(p1, true));
        fig.Segments.Add(new ArcSegment(
            p2,
            new Size(radius, radius),
            0,
            fovDeg > 180,
            SweepDirection.Clockwise,
            true));
        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        return geo;
    }

    /// <summary>重繪事件熱點（M82，§16 強化②）：依 MapEventAggregator 在圖釘上加計數徽章＋脈動圓環。</summary>
    private void RefreshHotspots(int mapId)
    {
        foreach (var h in _hotspots)
        {
            MapCanvas.Children.Remove(h.Badge);
            MapCanvas.Children.Remove(h.Ring);
        }

        _hotspots.Clear();
        _pulseTimer.Stop();
        _pulseOn = false;

        var nowUtc = DateTime.UtcNow;
        var pins = _maps.ListDevices(mapId);
        if (pins.Count == 0)
        {
            _pulseTimer.Stop();
            return;
        }

        var samples = new List<MapEventSample>();
        foreach (var ev in _events.ListByRange(null, nowUtc.AddMinutes(-30), nowUtc))
        {
            samples.Add(new MapEventSample(ev.ChannelId, ev.EventType, new DateTimeOffset(ev.StartUtc, TimeSpan.Zero)));
        }

        foreach (var hs in MapEventAggregator.Compute(pins, samples, new DateTimeOffset(nowUtc, TimeSpan.Zero)))
        {
            if (hs.Count <= 0)
            {
                continue;
            }

            var cx = hs.X * MapCanvas.Width;
            var cy = hs.Y * MapCanvas.Height;

            var ring = new Ellipse
            {
                Width = 28,
                Height = 28,
                Stroke = new SolidColorBrush(hs.Hot ? Color.FromRgb(0xE5, 0x39, 0x35) : ColorOrange),
                StrokeThickness = 2,
                Opacity = 0.35,
            };
            MapCanvas.Children.Add(ring);

            var kinds = string.Join("/", hs.DistinctKinds);
            var countText = new TextBlock
            {
                Text = hs.Count.ToString(),
                Foreground = Brushes.White,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
            };
            AutomationProperties.SetAutomationId(countText, $"MapHotspotBadge_{hs.ChannelId}");
            AutomationProperties.SetName(countText, $"HOT:{hs.ChannelId}:{hs.Count}:{kinds}:{hs.Hot}");

            var label = hs.Hot ? Localizer.T("Map.Hotspot") : Localizer.T("Map.Coldspot");
            var badge = new Border
            {
                Background = new SolidColorBrush(hs.Hot
                    ? Color.FromRgb(0xE5, 0x39, 0x35)
                    : Color.FromArgb(210, 0x8A, 0x2B, 0xE4)),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(5, 1, 5, 2),
                ToolTip = string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Map.HotspotTip"), hs.Count, kinds, label),
                Child = countText,
            };
            Canvas.SetLeft(badge, cx + 10);
            Canvas.SetTop(badge, cy - 18);
            MapCanvas.Children.Add(badge);
            _hotspots.Add(new HotspotView(ring, badge, hs.X, hs.Y));
        }

        LayoutHotspots();

        if (_hotspots.Count > 0)
        {
            _pulseTimer.Start();
        }
    }

    /// <summary>依目前畫布大小重新擺放熱點圓環與計數徽章（尺寸固定，只有位置跟著縮放）。</summary>
    private void LayoutHotspots()
    {
        var w = MapCanvas.Width;
        var h = MapCanvas.Height;

        foreach (var spot in _hotspots)
        {
            var cx = spot.X * w;
            var cy = spot.Y * h;
            Canvas.SetLeft(spot.Ring, cx - 14);
            Canvas.SetTop(spot.Ring, cy - 14);
            Canvas.SetLeft(spot.Badge, cx + 10);
            Canvas.SetTop(spot.Badge, cy - 18);
        }
    }

    private void OnPulseTick(object? sender, EventArgs e)
    {
        _pulseOn = !_pulseOn;
        var opacity = _pulseOn ? 0.85 : 0.2;
        foreach (var spot in _hotspots)
        {
            spot.Ring.Opacity = opacity;
        }
    }

    /// <summary>重新依最近事件上色（不重建圖釘）。</summary>
    private void RefreshEventColors()
    {
        if (_pins.Count == 0)
        {
            return;
        }

        var recent = _events.ListByRange(null, DateTime.UtcNow.AddMinutes(-30), DateTime.UtcNow)
            .Select(x => x.ChannelId)
            .ToHashSet();
        foreach (var pin in _pins)
        {
            if (ReferenceEquals(pin, _flashPin) || pin.Type == "door")
            {
                continue;
            }

            var active = pin.LookupChannel is int lk && recent.Contains(lk);
            var color = pin.Type == "camera"
                ? (active ? ColorOrange : ColorGreen)
                : (active ? ColorOrange : ColorGray);
            // §430：事件刷新只換 EMap 圖示的變體（警報／正常）與外框顏色，不要用純色色塊把圖示蓋掉——
            // 原本每 15 秒刷新一次就讓攝影機圖釘變成綠色圓點、IO 圖釘變成方塊。
            var icon = MapPinIcons.Brush(pin.Type == "camera"
                ? (active ? "camera_alarm" : "camera_normal")
                : (string.Equals(pin.IoKind, "do", StringComparison.OrdinalIgnoreCase) ? "do_normal" : "di_normal"));
            pin.Shape.Fill = icon ?? new SolidColorBrush(color);
            pin.Shape.Stroke = new SolidColorBrush(active ? ColorOrange : Colors.White);
            pin.Shape.StrokeThickness = active ? 3 : 2;

            // §432：DO 圖釘被手動切 ON 時固定亮綠框，不要被事件刷新蓋回白框。
            if (string.Equals(pin.IoKind, "do", StringComparison.OrdinalIgnoreCase)
                && TryDoChannelId(pin.Root, out var doChannelId)
                && _doOn.TryGetValue(doChannelId, out var doOn))
            {
                pin.Shape.Stroke = new SolidColorBrush(doOn ? ColorGreen : Colors.White);
                pin.Shape.StrokeThickness = doOn ? 3 : 2;
            }
        }
    }

    private void FlashPinFor(int channelId, string type)
    {
        if (type == "io")
        {
            _flashPin = _pins.FirstOrDefault(p => p.Root.Tag is string t && t == $"io:{channelId}");
        }
        else
        {
            _flashPin = _pins.FirstOrDefault(p => p.Root.Tag is string t && t == $"camera:{channelId}")
                        ?? _pins.FirstOrDefault(p => p.Type == "io" && p.LookupChannel == channelId);
        }

        if (_flashPin is null)
        {
            MapStatusText.Text = Localizer.T("Map.NotOnMap");
            return;
        }

        _flashTicks = 0;
        _flashOn = false;
        _flashTimer.Start();
    }

    private void OnFlashTick(object? sender, EventArgs e)
    {
        _flashTicks++;
        if (_flashTicks > 12)
        {
            _flashTimer.Stop();
            _flashPin = null;
            RefreshEventColors();
            return;
        }

        if (_flashPin is null)
        {
            return;
        }

        _flashOn = !_flashOn;
        // §430：閃爍改閃外框，閃完 RefreshEventColors 會把圖示與外框還原，不再把圖示蓋成白色色塊。
        // §447：脈衝顏色依事件種類（刷卡橘、DI 觸發橘、DO 寫出藍），白框交錯閃爍。
        _flashPin.Shape.Stroke = new SolidColorBrush(_flashOn ? Colors.White : _flashColor);
        _flashPin.Shape.StrokeThickness = _flashOn ? 4 : 2;
    }

    /// <summary>
    /// §447 底部事件時間軸：合併最近 50 筆 <c>door_events</c> 與 <c>alarm_events</c>（新到舊），
    /// 每列「HH:mm:ss 種類 名稱 狀態」；暫停中不重畫（保留操作員正在看的內容）。
    /// </summary>
    private void RefreshTimeline()
    {
        if (MapTimelineList is null || MapTimelineHeading is null)
        {
            return;
        }

        if (_timelinePaused || !_timelineVisible)
        {
            return;
        }

        if (_store is null)
        {
            _timelineRows.Clear();
            MapTimelineList.ItemsSource = null;
            return;
        }

        var rows = new List<(DateTime AtUtc, TimelineRow Row)>();
        foreach (var evt in _doorEvents.Query(new DoorEventQuery(Limit: 50)))
        {
            var name = _doorNames.GetValueOrDefault(evt.DoorId) ?? $"#{evt.DoorId}";
            var status = evt.Granted ? Localizer.T("Map.DoorGranted") : Localizer.T("Map.DoorDenied");
            var display = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.TimelineLine"),
                evt.OccurredAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                Localizer.T("Map.TimelineKindDoor"),
                name,
                status);
            rows.Add((evt.OccurredAtUtc, new TimelineRow(display, $"door:{evt.DoorId}", evt.DoorId, null, IsDoor: true)));
        }

        var now = DateTime.UtcNow;
        foreach (var alarm in _events.ListByRange(null, now.AddDays(-1), now).Take(50))
        {
            var name = _cameraNames.GetValueOrDefault(alarm.ChannelId)
                ?? (_ioNames.TryGetValue(alarm.ChannelId, out var ioName) && !string.IsNullOrEmpty(ioName.Name)
                    ? ioName.Name
                    : null)
                ?? $"#{alarm.ChannelId}";
            var display = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Map.TimelineLine"),
                alarm.StartUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                Localizer.T("Map.TimelineKindIo"),
                name,
                EventTypeText.Label(alarm.EventType));
            rows.Add((alarm.StartUtc, new TimelineRow(display, $"camera:{alarm.ChannelId}", null, alarm.ChannelId, IsDoor: false)));
        }

        _timelineRows.Clear();
        _timelineRows.AddRange(rows
            .OrderByDescending(r => r.AtUtc)
            .Take(50)
            .Select(r => r.Row));
        MapTimelineList.ItemsSource = _timelineRows.Select(r => r.Display).ToList();
        MapTimelineHeading.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Map.TimelineHeadingCount"), _timelineRows.Count);
    }

    /// <summary>§447 點時間軸一列：選取對應圖釘（卡機加入選取並高亮關聯線）、脈衝一次並更新資訊卡。</summary>
    private void OnTimelineSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MapTimelineList is null || MapTimelineList.SelectedIndex < 0
            || MapTimelineList.SelectedIndex >= _timelineRows.Count)
        {
            return;
        }

        var row = _timelineRows[MapTimelineList.SelectedIndex];
        var pin = _pins.FirstOrDefault(p => p.Root.Tag is string tag && tag == row.PinTag);
        if (pin is null)
        {
            MapStatusText.Text = Localizer.T("Map.NotOnMap");
            return;
        }

        if (row.IsDoor && row.DoorId is int doorId)
        {
            _selectedDoorIds.Clear();
            _selectedDoorIds.Add(doorId);
            UpdateDoorSelectionVisuals();
            ApplyLinkHighlight();
            _flashColor = ColorOrange;
            FlashDoorPin(pin);
        }
        else if (row.ChannelId is int channelId)
        {
            _flashColor = ColorOrange;
            FlashPinFor(channelId, "camera");
        }

        ShowInfoCard(pin, zoneId: null);
    }

    /// <summary>§447 時間軸暫停／繼續：暫停時保留目前清單，繼續時立刻重讀。</summary>
    private void OnTimelinePauseClicked(object sender, RoutedEventArgs e)
    {
        _timelinePaused = !_timelinePaused;
        if (MapTimelinePauseButton is not null)
        {
            MapTimelinePauseButton.Content = Localizer.T(_timelinePaused ? "Map.TimelineResume" : "Map.TimelinePause");
        }

        if (!_timelinePaused)
        {
            RefreshTimeline();
        }
    }

    /// <summary>§448 圖例面板展開／收合（依 <see cref="_legendVisible"/>）。</summary>
    private void ApplyLegendVisibility()
    {
        if (MapLegendPanel is not null)
        {
            MapLegendPanel.Visibility = _legendVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>§448 圖例面板開關：切換並寫回 <see cref="MapLegendVisibleSettingKey"/>。</summary>
    private void OnMapLegendToggleClicked(object sender, RoutedEventArgs e)
    {
        _legendVisible = !_legendVisible;
        if (_store is not null)
        {
            try
            {
                new SettingsRepository(_store).Set(MapLegendVisibleSettingKey, _legendVisible ? "1" : "0");
            }
            catch (Exception)
            {
                // 記不住設定不該讓圖例切換失效。
            }
        }

        if (MapLegendToggleButton is not null)
        {
            MapLegendToggleButton.Content = Localizer.T(_legendVisible ? "Map.LegendOn" : "Map.LegendOff");
        }

        ApplyLegendVisibility();
    }

    /// <summary>§464 事件時間軸面板展開／收合（依 <see cref="_timelineVisible"/>；有按才顯示）。</summary>
    private void ApplyTimelineVisibility()
    {
        if (MapTimelinePanel is not null)
        {
            MapTimelinePanel.Visibility = _timelineVisible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>§464 事件時間軸開關：切換並寫回 <see cref="MapTimelineVisibleSettingKey"/>，展開時立即重讀資料。</summary>
    private void OnMapTimelineToggleClicked(object sender, RoutedEventArgs e)
    {
        _timelineVisible = !_timelineVisible;
        if (_store is not null)
        {
            try
            {
                new SettingsRepository(_store).Set(MapTimelineVisibleSettingKey, _timelineVisible ? "1" : "0");
            }
            catch (Exception)
            {
                // 記不住設定不該讓時間軸切換失效。
            }
        }

        if (MapTimelineToggleButton is not null)
        {
            MapTimelineToggleButton.Content = Localizer.T(_timelineVisible ? "Map.TimelineOn" : "Map.TimelineOff");
        }

        ApplyTimelineVisibility();
        if (_timelineVisible)
        {
            RefreshTimeline();
        }
    }

    /// <summary>
    /// §448 搜尋框輸入：以圖釘名稱（門／IO／攝影機，不分大小寫）即時篩選，最多 8 筆建議放進下拉。
    /// </summary>
    private void OnMapSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        if (MapSearchCombo is null)
        {
            return;
        }

        var keyword = MapSearchBox?.Text?.Trim() ?? string.Empty;
        _searchMatches.Clear();
        MapSearchCombo.Items.Clear();
        if (keyword.Length == 0)
        {
            return;
        }

        foreach (var pin in _pins)
        {
            var name = PinDisplayName(pin);
            if (name.Length == 0 || !name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _searchMatches.Add(pin);
            MapSearchCombo.Items.Add(name);
            if (_searchMatches.Count >= 8)
            {
                break;
            }
        }

        if (_searchMatches.Count > 0)
        {
            MapSearchCombo.SelectedIndex = 0;
        }
        else
        {
            MapStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Map.SearchNoMatch"), keyword);
        }
    }

    /// <summary>§448 Enter：選取第一筆建議並縮放至該圖釘（Esc 清空搜尋）。</summary>
    private void OnMapSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (MapSearchBox is not null)
            {
                MapSearchBox.Text = string.Empty;
            }

            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter || _searchMatches.Count == 0)
        {
            return;
        }

        var index = MapSearchCombo?.SelectedIndex ?? 0;
        if (index < 0 || index >= _searchMatches.Count)
        {
            index = 0;
        }

        ZoomToPin(_searchMatches[index]);
        e.Handled = true;
    }

    /// <summary>§448 下拉建議被選取：縮放至對應圖釘。</summary>
    private void OnMapSearchSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var index = MapSearchCombo?.SelectedIndex ?? -1;
        if (index >= 0 && index < _searchMatches.Count && MapSearchBox is { IsKeyboardFocusWithin: true })
        {
            ZoomToPin(_searchMatches[index]);
        }
    }

    /// <summary>§448 圖釘顯示名稱（門／IO／攝影機）。</summary>
    private string PinDisplayName(PinView pin)
    {
        if (pin.Root.Tag is not string tag)
        {
            return string.Empty;
        }

        if (tag.StartsWith("door:", StringComparison.Ordinal)
            && int.TryParse(tag.AsSpan("door:".Length), out var doorId))
        {
            return _doorNames.GetValueOrDefault(doorId) ?? string.Empty;
        }

        if (tag.StartsWith("camera:", StringComparison.Ordinal)
            && int.TryParse(tag.AsSpan("camera:".Length), out var cameraId))
        {
            return _cameraNames.GetValueOrDefault(cameraId) ?? string.Empty;
        }

        if (tag.StartsWith("io:", StringComparison.Ordinal)
            && int.TryParse(tag.AsSpan("io:".Length), out var ioChannelId))
        {
            return _ioNames.TryGetValue(ioChannelId, out var io) ? io.Name : string.Empty;
        }

        return string.Empty;
    }

    /// <summary>
    /// §448 縮放至圖釘：<c>_zoom</c> 設 2.5（夾在整張圖與 8 倍之間）、置中該點、選取並閃爍、更新資訊卡。
    /// </summary>
    private void ZoomToPin(PinView pin)
    {
        var minZoom = FitScale();
        _zoom = Math.Clamp(2.5, Math.Min(minZoom, 8.0), 8.0);
        _fitToWindow = false;
        ApplyZoom();

        var cx = pin.X * MapCanvas.Width;
        var cy = pin.Y * MapCanvas.Height;
        MapScroll.UpdateLayout();
        MapScroll.ScrollToHorizontalOffset(cx - MapScroll.ViewportWidth / 2);
        MapScroll.ScrollToVerticalOffset(cy - MapScroll.ViewportHeight / 2);

        if (pin.Type == "door" && DoorIdOf(pin) is int doorId)
        {
            _selectedDoorIds.Clear();
            _selectedDoorIds.Add(doorId);
            UpdateDoorSelectionVisuals();
            ApplyLinkHighlight();
            _flashColor = ColorOrange;
            FlashDoorPin(pin);
        }
        else if (pin.Root.Tag is string tag && tag.StartsWith("camera:", StringComparison.Ordinal)
                 && int.TryParse(tag.AsSpan("camera:".Length), out var cameraId))
        {
            _flashColor = ColorOrange;
            FlashPinFor(cameraId, "camera");
        }
        else if (pin.Root.Tag is string ioTag && ioTag.StartsWith("io:", StringComparison.Ordinal)
                 && int.TryParse(ioTag.AsSpan("io:".Length), out var ioChannelId))
        {
            _flashColor = ColorOrange;
            FlashPinFor(ioChannelId, "io");
        }

        ShowInfoCard(pin, zoneId: null);
        MapStatusText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Map.ZoomedTo"), PinDisplayName(pin));
    }

    private void OnScrollWheel(object sender, MouseWheelEventArgs e)
    {
        const double step = 1.15;
        var d = e.Delta > 0 ? step : 1.0 / step;

        // 縮小的下限就是「整張圖」：再縮下去只是讓圖變得更小、旁邊空一大片。
        // 縮到剛好全圖時就自動回到「跟隨視窗」模式，視窗一拉大又會重新填滿。
        var minZoom = FitScale();
        var nz = Math.Clamp(_zoom * d, minZoom, 8.0);
        if (Math.Abs(nz - _zoom) < 0.001)
        {
            return;
        }

        _zoom = nz;
        _fitToWindow = nz <= minZoom + 0.001;
        ApplyZoom();
        e.Handled = true;
    }

    /// <summary>
    /// 套用目前的縮放：改畫布的版面尺寸（不是 RenderTransform），並重排圖釘與熱點。
    /// </summary>
    /// <remarks>
    /// 用 RenderTransform 縮放整張畫布很省事，但 ScrollViewer 認定的內容大小不會跟著變：
    /// 縮小時會留下一大片可捲動的空白，放大時又捲不到右邊那半張圖。改版面尺寸則兩者都正確，
    /// 代價是圖釘位置必須自己重算（<see cref="LayoutPins"/>）。
    /// </remarks>
    private void ApplyZoom()
    {
        var vw = MapScroll.ViewportWidth;
        var vh = MapScroll.ViewportHeight;

        // 以「目前視窗中心」為錨點：記住中心落在圖上的比例，縮放後把捲軸移回去。
        // 少了這段，每次滾輪都會把畫面甩回左上角，放大等於重新找路。
        var fx = MapCanvas.Width > 1 ? (MapScroll.HorizontalOffset + vw / 2) / MapCanvas.Width : 0.5;
        var fy = MapCanvas.Height > 1 ? (MapScroll.VerticalOffset + vh / 2) / MapCanvas.Height : 0.5;

        var w = Math.Max(1, _imageW * _zoom);
        var h = Math.Max(1, _imageH * _zoom);
        MapCanvas.Width = w;
        MapCanvas.Height = h;
        MapImage.Width = w;
        MapImage.Height = h;

        LayoutPins();
        LayoutHotspots();

        if (vw < 32 || vh < 32)
        {
            return;
        }

        // 捲軸範圍要等版面跑完才更新，先 UpdateLayout 再捲，否則會被夾在舊範圍內。
        MapScroll.UpdateLayout();
        MapScroll.ScrollToHorizontalOffset(fx * w - vw / 2);
        MapScroll.ScrollToVerticalOffset(fy * h - vh / 2);
    }

    private void OnPanStart(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not (Image or Border or Canvas))
        {
            return;
        }

        // 雙擊空白處＝回到「整張圖」。刻意接在這裡而不是 MouseDoubleClick：預覽事件一旦
        // 標記 Handled，控制項的 MouseDoubleClick 不一定還會被叫到，而拖曳起點是必經之路。
        if (e.ClickCount == 2)
        {
            ResetToFit();
            e.Handled = true;
            return;
        }

        // §415：Shift 或 Ctrl 拖曳空白處＝框選卡機，不放行平移。
        if ((Keyboard.Modifiers & (ModifierKeys.Shift | ModifierKeys.Control)) != 0)
        {
            _marqueeSelecting = true;
            _marqueeStart = e.GetPosition(MapCanvas);
            _marquee = new Rectangle
            {
                Stroke = new SolidColorBrush(ColorOrange),
                Fill = new SolidColorBrush(Color.FromArgb(40, 0xF5, 0x9E, 0x0B)),
                StrokeThickness = 1,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(_marquee, _marqueeStart.X);
            Canvas.SetTop(_marquee, _marqueeStart.Y);
            MapCanvas.Children.Add(_marquee);
            MapScroll.CaptureMouse();
            e.Handled = true;
            return;
        }

        _panning = true;
        _panStart = e.GetPosition(this);
        _panH = MapScroll.HorizontalOffset;
        _panV = MapScroll.VerticalOffset;
        e.Handled = true;
    }

    /// <summary>
    /// 回到「整張圖都看得到」並繼續跟隨視窗大小。
    /// </summary>
    /// <remarks>
    /// 滾輪放大後很容易迷路（尤其在只有幾條走廊的長條平面圖上），而「拉回全圖」如果只能靠
    /// 一路滾輪縮小，操作員得先想起來往哪個方向轉。雙擊是最不需要解釋的回原點動作。
    /// </remarks>
    private void ResetToFit()
    {
        _fitToWindow = true;
        _zoom = FitScale();
        ApplyZoom();
    }

    private void OnPanMove(object sender, MouseEventArgs e)
    {
        if (_marqueeSelecting && _marquee is not null)
        {
            var p = e.GetPosition(MapCanvas);
            var x = Math.Min(_marqueeStart.X, p.X);
            var y = Math.Min(_marqueeStart.Y, p.Y);
            Canvas.SetLeft(_marquee, x);
            Canvas.SetTop(_marquee, y);
            _marquee.Width = Math.Abs(p.X - _marqueeStart.X);
            _marquee.Height = Math.Abs(p.Y - _marqueeStart.Y);
            e.Handled = true;
            return;
        }

        if (!_panning)
        {
            return;
        }

        var p2 = e.GetPosition(this);
        MapScroll.ScrollToHorizontalOffset(_panH - (p2.X - _panStart.X));
        MapScroll.ScrollToVerticalOffset(_panV - (p2.Y - _panStart.Y));
        e.Handled = true;
    }

    private void OnPanEnd(object sender, MouseButtonEventArgs e)
    {
        if (_marqueeSelecting)
        {
            _marqueeSelecting = false;
            if (_marquee is not null)
            {
                MapCanvas.Children.Remove(_marquee);
                _marquee = null;
            }
            if (MapScroll.IsMouseCaptured)
            {
                MapScroll.ReleaseMouseCapture();
            }
            SelectDoorsInMarquee(_marqueeStart, e.GetPosition(MapCanvas));
            e.Handled = true;
            return;
        }

        _panning = false;
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
        }
    }
}