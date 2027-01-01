using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Devices.Ptz;
using HeliVMS.Licensing;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Recording.Talk;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Path = System.IO.Path;

namespace HeliVMS.App;

/// <summary>
/// 主視窗：M1–M2 監看（單一/多格佈局，M9 擴充 3×3／4×4 與佈局記憶）與錄影控制中心。
/// 資料基準目錄 C:\HeliVMSData（§2.1）。
/// </summary>
public partial class MainWindow : Window, IWallDisplayOptions
{
    internal const string DefaultDataRoot = DataRootLayout.DefaultRoot;
    private const int MaxCells = 64;

    /// <summary>佈局下拉的最大索引（對應 <see cref="LayoutCellCounts"/>）。佈局記憶／F11 還原都以此為界，
    /// 之前寫死 3 會讓較大的佈局重開後被打回 1×1。</summary>
    private const int MaxLayoutIndex = 11;

    /// <summary>各佈局選項的目標格數；列×欄由 <see cref="MonitorGrid.Fit"/> 依螢幕比例自動決定。
    /// 依使用者回饋加入能整齊貼合 16:9 畫面的路數（6／12／20／30／42／56）並延伸到 64 路，
    /// 故索引即格數的清單長度減一（見 <see cref="MaxLayoutIndex"/>）。</summary>
    private static readonly int[] LayoutCellCounts = [1, 4, 9, 12, 16, 20, 25, 30, 36, 42, 56, 64];
    private const string UiSettingsFile = "ui.json";

    private readonly string _dataRoot;
    private string _recordingsRoot;
    private readonly string _legacyDir;
    private SqliteStore? _store;
    private ChannelRepository? _channels;
    private SegmentRepository? _segRepo;
    private LicenseUiGate? _licenseGate;
    private LicenseService? _licenseService;
    private ChannelManager? _manager;

    /// <summary>
    /// 回放前把正在錄的段收檔的服務。兩個來源都延後解析（讀欄位而非捕捉當下實例）：
    /// 設定中心切換錄影磁碟時會整個重建 <see cref="_manager"/> 與 <see cref="_scheduler"/>，
    /// 若抓住舊實例，換碟之後的回放就收不到任何一段。
    /// </summary>
    private readonly IPlaybackRecordingFinalizer _playbackFinalizer;

    /// <summary>啟動時結算的孤兒匯出工作數（>0 時在提示列告知操作員）。</summary>
    private int _exportOrphans;
    private CancellationTokenSource? _bgCts;
    private WriteableBitmap?[] _bitmap = new WriteableBitmap?[MaxCells];
    private readonly int?[] _cellChannel = new int?[MaxCells];

    /// <summary>每格的 RTSP 狀態。<b>只由 UI 執行緒讀寫</b>（背景執行緒的狀態一律經 Dispatcher 進來）。</summary>
    /// <remarks>
    /// 這張表是修掉一個真實 bug 的關鍵：原本格內狀態文字是從「文字是否以「連線中／重連中」開頭」
    /// 反推出狀態的，而佈局切換會把所有格文字重寫成「未連線」，於是之後影像明明在跑、
    /// 狀態卻永遠停在「未連線」。改成以權威狀態為準，文字只是它的投影。
    /// </remarks>
    private readonly RtspState[] _cellStates = new RtspState[MaxCells];

    /// <summary>每格待繪製的最新影格（latest-wins 合併，避免 Dispatcher 佇列無界膨脹）。</summary>
    private readonly LatestFrameSlots<VideoFrame> _pendingFrames = new(MaxCells);

    /// <summary>
    /// 每格「待繪製影格屬於哪個頻道」。影格來自解碼執行緒，格子歸屬只在 UI 執行緒改，
    /// 兩者之間一定有時間差；UI 執行緒據此丟掉「格位已換人／已清空」後才到的舊影格
    /// （否則空格會被塗成別支攝影機的畫面，而且不會自己消失）。
    /// </summary>
    private readonly int[] _pendingFrameChannel = new int[MaxCells];

    /// <summary>每格實際畫面更新率／畫面年齡估算（監看介面原本完全沒有 fps／延遲資訊）。</summary>
    private readonly FrameRateMeter[] _cellMeters = CreateMeters(MaxCells);

    /// <summary>每格目前畫面解析度（由抵達的影格決定，顯示在狀態文字上）。</summary>
    private readonly (int Width, int Height)?[] _cellResolution = new (int, int)?[MaxCells];

    private static FrameRateMeter[] CreateMeters(int count)
    {
        var meters = new FrameRateMeter[count];
        for (var i = 0; i < count; i++)
        {
            meters[i] = new FrameRateMeter();
        }

        return meters;
    }
    private readonly Image[] _cellImages = new Image[MaxCells];
    private readonly Canvas[] _cellOverlays = new Canvas[MaxCells];
    private readonly TextBlock[] _cellTexts = new TextBlock[MaxCells];
    /// <summary>每格運動閃框的到期時刻（UTC）。</summary>
    private readonly DateTime[] _motionFlashUntil = new DateTime[MaxCells];

    /// <summary>錄影停滯中（尚未復原）的頻道 → 停滯資訊。</summary>
    private readonly Dictionary<int, RecordingStallInfo> _recordingStalls = new();

    private DispatcherTimer? _motionTimer;
    private PatrolHostService? _patrolHost;
    private System.Threading.Timer? _notifyBacklogTimer;

    /// <summary>格位對齊（reconcile）的序列化閘門；見 <see cref="OnLayoutChanged"/>。</summary>
    private readonly SemaphoreSlim _reconcileGate = new(1, 1);

    /// <summary>F11 展開時要聚焦的格；-1 表示從頭開始。由 <see cref="OnLayoutChanged"/> 消耗。</summary>
    private int _pendingSingleCell = -1;

    /// <summary>監看牆自動跳台（每5秒依目前分割跳到下一組）。</summary>
    private bool _wallSequenceEnabled;
    private int _wallSequenceIndex;
    private DispatcherTimer? _wallSequenceTimer;

    /// <summary>
    /// 跳台序列（QC_Live <c>AutoScan</c> 對齊）的週期（秒）。app_settings <c>wall.auto_scan_seconds</c>，
    /// 沒設定＝5 秒（既有節奏）；開關本身記在 <c>wall.auto_scan</c>，隨 <see cref="OnWallSequenceToggled"/> 寫回。
    /// </summary>
    /// <remarks>QC_Live 把 <c>AutoScanEnable</c>/<c>AutoScanPeriod</c> 記在 UsageHabit 登錄檔——
    /// 重開後輪巡還在跑。HeliVMS 原本只活在記憶體，重開就忘；持久化是這次對齊補上的。</remarks>
    private const string WallSequenceEnabledKey = "wall.auto_scan";
    private const string WallSequenceSecondsKey = "wall.auto_scan_seconds";
    private int _wallSequencePeriodSeconds = WallAutoScanPlanner.DefaultPeriodSeconds;

    /// <summary>
    /// 每格「時間 OSD」（QC_Live 的時間疊字對齊）：畫面左上疊當下時刻。
    /// 模式記在 <c>wall.osd_time</c>（0＝關〔預設〕、1＝完整日期時間、2＝只有時分秒），
    /// 字色 <c>wall.osd_font_color</c>（預設白）、字級 <c>wall.osd_font_size</c>（預設 12）。
    /// 預設關閉：升級後畫面與之前完全一樣，要看的操作員自己用右鍵選單打開。
    /// </summary>
    private const string OsdTimeKey = "wall.osd_time";
    private const string OsdFontColorKey = "wall.osd_font_color";
    private const string OsdFontSizeKey = "wall.osd_font_size";
    private bool _osdTimeEnabled;
    private WallOsdSettings.OsdTimeMode _osdTimeFormat = WallOsdSettings.OsdTimeMode.Full;
    private string _osdColorHex = WallOsdSettings.DefaultColorHex;
    private double _osdFontSize = WallOsdSettings.DefaultFontSize;
    private readonly TextBlock[] _cellOsdTime = new TextBlock[MaxCells];

    /// <summary>各格右鍵選單中的「時間 OSD」項目；切換時同步所有格的勾選狀態。</summary>
    private readonly List<MenuItem> _osdTimeMenuItems = [];

    /// <summary>
    /// 頻道快速列（QC_Live 的 <c>channel%02d</c> 按鈕列對齊）：牆右緣直欄，一顆一個頻道，
    /// 點了把那台放到單格（<c>ImmedChannels</c> 語意），「全部」還原整面（<c>ImmedSelAll</c>）。
    /// 開關記在 <c>wall.quick_bar</c>，預設開（QC_Live 的按鈕列是常駐的）。
    /// </summary>
    private const string QuickBarEnabledKey = "wall.quick_bar";
    private bool _quickBarEnabled = true;
    private readonly List<System.Windows.Controls.Primitives.ToggleButton> _quickButtons = [];

    /// <summary>
    /// 鏡像牆（QC_Live 的多螢幕監看對齊）：主牆已解碼的幀轉發到非主螢幕的格位。
    /// 控制權完全留在主視窗；鏡像窗只讀（<see cref="WallMirrorWindow.PostFrame"/>）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 可以有<b>多面</b>（一台機器接三個以上螢幕是現場常態）：設定中心那一顆勾選控制第 0 面，
    /// 其餘由任一面牆右上角的「＋」開啟，開幾面記在 <c>wall.mirror.count</c>。哪一面去哪裡
    /// 由 <see cref="MirrorWindowPlanner"/> 統籌——每個窗自己挑「第一個非主螢幕」時，
    /// 第二面會與第一面疊在同一個螢幕上（其中一面永遠看不到，日誌乾淨）。
    /// </para>
    /// <para>
    /// 每一面各自記住分割、來源與所在螢幕（<c>wall.mirror.split</c>／<c>wall.mirror.group</c>／
    /// <c>wall.mirror.screen</c>；第二面起是 <c>wall.mirror.1.*</c>）。不記的話每天開機都要
    /// 重設一次，而「昨天明明是 9 格」這種回報永遠查不到原因。
    /// </para>
    /// </remarks>
    private readonly List<WallMirrorWindow> _mirrors = [];

    /// <summary>
    /// 給解碼執行緒讀的那一份（整份換手，不就地改）。<see cref="OnCellFrame"/> 在解碼執行緒上
    /// 逐面轉發，若直接走 <see cref="_mirrors"/>，操作員在那一瞬間開／關一面牆就會撞到
    /// 「集合已修改」——症狀是某一路影格突然不再更新，日誌只有一行未處理例外。
    /// </summary>
    private volatile WallMirrorWindow[] _mirrorSnapshot = [];

    /// <summary>把 UI 執行緒手上的清單換手成解碼執行緒讀的那一份（新增／移除後呼叫）。</summary>
    private void SyncMirrorSnapshot() => _mirrorSnapshot = _mirrors.ToArray();

    /// <summary>已經開了幾面鏡像牆（開機時照它還原；0＝一面都沒有）。</summary>
    private const string MirrorCountKey = "wall.mirror.count";

    /// <summary>「跟隨主牆頁簽」在設定裡的字面值；必須與 <see cref="MirrorGroupId"/> 的非數字判定一致。</summary>
    private const string FollowTabSource = "follow";

    /// <summary>
    /// 第 <paramref name="index"/> 面鏡像牆的設定鍵。<c>index 0</c> 刻意沿用舊鍵
    /// （<c>wall.mirror.split</c>／<c>wall.mirror.group</c>）：升級後的機器不必重新設定一次，
    /// 而第二面起才是 <c>wall.mirror.1.*</c>。
    /// </summary>
    private static string MirrorKey(int index, string suffix)
        => index == 0
            ? $"wall.mirror.{suffix}"
            : $"wall.mirror.{index}.{suffix}";

    /// <summary>
    /// 牆上事件面板（QC_Live 的 modeless event view 對齊）：左緣列出最近的事件列
    /// （<c>alarm_events</c>），點一列就選取那台的格位。開關記在 <c>wall.event_panel</c>，
    /// <b>預設關</b>——頁尾警報列已經有最近三筆，面板是想要更多歷史的操作員自己開的。
    /// </summary>
    private const string EventPanelEnabledKey = "wall.event_panel";
    private bool _eventPanelEnabled;

    /// <summary>事件面板浮動位置（§28）：<c>"x,y"</c>，空白＝維持原本貼左側整條。</summary>
    private const string EventPanelPosKey = "wall.event_panel.pos";

    /// <summary>浮動時的面板高度（貼左側整條時是 Stretch，浮動就沒有可撐的邊界了）。</summary>
    private const double EventPanelFloatHeight = 260;

    private bool _eventPanelDragging;
    private Point _eventPanelDragStart;
    private Point _eventPanelDragOrigin;

    /// <summary>事件面板單列（時間＋頻道＋型別＋明細；點擊用 <see cref="EventRow.ChannelId"/>）。</summary>
    private sealed record EventRow(string Time, string Text, int ChannelId);

    /// <summary>事件面板最多保留的列數：再多是捲動負擔，歷史查詢本來就該去事件中心。</summary>
    private const int EventPanelCapacity = 20;

    /// <summary>
    /// 浮動警報窗（QC_Live 的 <c>modeless alarm dialog</c>/<c>AlarmDialogAction</c> 對齊）：
    /// 通知級事件到達時在牆上方浮出、數秒後自動隱藏。開關記在 <c>wall.alarm_popup</c>，
    /// <b>預設開</b>——QC_Live 的警報窗本來就是常駐行為，且窗會自己消失、不佔畫面。
    /// 刻意在沉浸模式<b>仍然顯示</b>：操作員全畫面看牆時警報最不能漏。
    /// </summary>
    private const string AlarmPopupEnabledKey = "wall.alarm_popup";
    private const string AlarmPopupSecondsKey = "wall.alarm_popup_seconds";
    private bool _alarmPopupEnabled = true;
    private int _alarmPopupSeconds = 10;
    private DispatcherTimer? _alarmPopupTimer;
    private int _alarmPopupGeneration;
    private readonly TextBlock[] _cellBadges = new TextBlock[MaxCells];

    /// <summary>
    /// 每格右下角的喇叭圖示（現場收音）。只出現在「頻道管理有開收音」的攝影機上；
    /// 白色＝可聽、藍色＝正在播、灰色靜音＝這台沒有音訊軌。放在數位縮放層外，
    /// 放大時才不會跟著變形。
    /// </summary>
    private readonly TextBlock[] _cellAudioIcons = new TextBlock[MaxCells];

    /// <summary>
    /// 每格右下角的麥克風圖示（對講）：把主機麥克風的聲音送到這台攝影機的喇叭。
    /// 只出現在「頻道管理有開對講」的攝影機上，與喇叭並排（喇叭＝聽攝影機）。
    /// </summary>
    private readonly TextBlock[] _cellTalkIcons = new TextBlock[MaxCells];

    /// <summary>
    /// 每格右上角的「錄影方式指示燈」：紅＝全時、藍＝排程、綠＝事件、灰＝手動
    /// （色票在 <see cref="WallModeDotPalette"/>）。全亮＝現在真的在錄，壓暗＝該模式當下不錄
    /// （排程時段外、事件未觸發、手動待按）。左下角的名稱徽章（文字）與右上角的燈（顏色）
    /// 一起回答「這台是怎麼錄的、現在有沒有在錄」——設定頁查錄影方式得點進頻道管理，
    /// 而監看牆上一次有 16 台在跑。
    /// </summary>
    private readonly Ellipse[] _cellModeDots = new Ellipse[MaxCells];

    /// <summary>§44：每格右上角「主／次」碼流小標（UpdateBadges 每秒對齊一次）。</summary>
    private readonly TextBlock[] _cellStreamTags = new TextBlock[MaxCells];

    /// <summary>
    /// 每格底邊的「連線狀態色條」：綠＝串流中、黃＝連線／重連中、灰＝未連線、紅＝錄影停滯
    /// （與狀態文字同一組筆刷，見 <see cref="ApplyCellState"/>）。狀態文字預設關閉
    /// （<c>monitor.show_status</c>），16 格以上的牆沒有色條時，「哪一台斷了」只能一台一台
    /// 點開狀態文字才看得到；色條把同一個權威狀態（<see cref="_cellStates"/>）投影到畫面上，
    /// 只在狀態變化時重畫一次，沒有每幀成本。沒有指派頻道的空格不上色（Disable 佔位圖
    /// 已說明「還沒配頻道」，上色反而讓空格看起來像故障）。
    /// </summary>
    private readonly Border[] _cellStateAccents = new Border[MaxCells];

    /// <summary>監看牆的對講（主機麥克風 → 攝影機喇叭，同一時間只有一台）。</summary>
    private LiveTalkController? _talk;
    private readonly Border[] _cellBorders = new Border[MaxCells];

    /// <summary>
    /// 是否在格內顯示「即時監看·解析度·fps·延遲」狀態文字（app_settings <c>monitor.show_status</c>）。
    /// 預設關閉：這行資訊平時會蓋住畫面，只在需要診斷時由右鍵選單打開。
    /// </summary>
    private bool _showCellStatus;

    /// <summary>各格右鍵選單中的「顯示即時狀態」項目；切換時同步所有格的勾選狀態。</summary>
    private readonly List<MenuItem> _cellStatusMenuItems = [];

    private readonly Dictionary<int, RtspState> _channelStates = new();
    private readonly Dictionary<int, DateTime> _channelLastFrame = new();
    private readonly Dictionary<int, (bool Enabled, int Interval)> _aiPolicyCache = new();

    // 沒有即時影格時的佔位圖：未指派頻道＝Disable.png，已指派但斷線＝Invisible.png（延遲載入）。
    private BitmapSource? _cellNoChannelImage;
    private BitmapSource? _cellDisconnectedImage;
    private int _selectedCell = -1;
    private IReadOnlyList<ChannelInfo> _channelList = [];

    // 監看群組（監控中心頁簽）。_activeGroupId 為 null＝「全部」頁簽（顯示所有頻道）。
    // 群組成員的歸屬與順序由 ChannelGroupRepository 管理（見 MonitorGroupWindow 的群組編輯區）。
    private ChannelGroupRepository? _groups;
    private long? _activeGroupId;
    private bool _rebuildingTabs;

    // 每個頁簽各自記住的格數（＋最後停留的頁簽）。啟動時讀 ui.json，切換頁簽與改佈局時寫回。
    private MonitorLayoutPrefs _layoutPrefs = new();

    /// <summary>每次拖曳調整順序前的「頻道→格位」快照堆疊；「復原」後進先出地退回上一個排序。</summary>
    /// <remarks>
    /// 只存在記憶體、不跨重啟：復原的目的是拖錯一格後一鍵補救，不是版本控制。
    /// 頻道清單被新增／刪除／改名而重載時整疊清空，避免還原到已不存在的頻道對應。
    /// </remarks>
    private readonly Stack<List<(int Id, int? Cell)>> _cellOrderHistory = new();

    // 拖曳調整監看格順序用的狀態（左鍵按住某格後移動）。放開在別格＝搬移順序。
    private int _dragSourceCell = -1;
    private Point _dragStart;
    private bool _dragged;

    /// <summary>單分割時對攝影機畫面的數位放大倍率（滾輪縮放，1＝貼合格子）。</summary>
    /// <remarks>只有單格佈局支援縮放，故單一值即可；每次重建佈局歸零回 1.0。</remarks>
    private double _cellZoom = 1.0;

    /// <summary>單分割縮放時的畫面平移量（父座標系像素），與 <see cref="_cellZoom"/> 一起套用。</summary>
    private double _zoomPanX;
    private double _zoomPanY;

    /// <summary>單分割縮放／平移的套用層（重建時指向第 0 格）；只有它會被套上 RenderTransform。</summary>
    private FrameworkElement? _zoomLayer;

    // 放大後按住左鍵拖曳平移畫面的狀態。
    private bool _panning;
    private bool _panMoved;
    private Point _panOrigin;
    private Point _panStart;

    /// <summary>
    /// channelId → 頻道列快取（<see cref="ChannelName"/> 每秒呼叫 32 次，<see cref="ChannelMode"/>
    /// 是同一個節奏）。名稱與錄影方式取自同一份快取，兩者不可能對到不同的頻道列。
    /// </summary>
    private Dictionary<int, ChannelInfo>? _channelById;
    private string _footerBase = string.Empty;
    private int _preFullscreenLayout = 1;

    /// <summary>最近一次真正生效的佈局索引。佈局選單最底多一個「復原」項目，選到它時要先把
    /// 下拉還原成這個索引，才不會讓「復原」看起來像一種佈局。</summary>
    private int _lastLayoutIndex;

    /// <summary>為真時忽略 <see cref="OnLayoutChanged"/>：僅用於程式把下拉選取還原成
    /// <see cref="_lastLayoutIndex"/> 的那一次變更，避免重跑一次佈局套用。</summary>
    private bool _restoringLayoutSelection;

    /// <summary>主視窗是否為全螢幕（無邊框、蓋住工作列）。XAML 以 <c>WindowStyle="None"</c> ＋
    /// <c>WindowState="Maximized"</c> 直接以全螢幕啟動，故初始為 true。</summary>
    private bool _isWindowFullScreen = true;

    /// <summary>離開全螢幕時要還原的視窗樣式；預設回到一般可調整大小的單框視窗。</summary>
    private WindowStyle _restoreWindowStyle = WindowStyle.SingleBorderWindow;
    private ResizeMode _restoreResizeMode = ResizeMode.CanResize;
    private WindowState _restoreWindowState = WindowState.Normal;

    /// <summary>正在把滿版狀態套回時為 true，避免 <see cref="OnStateChanged"/> 自我遞迴。</summary>
    private bool _restoringFullScreen;

    /// <summary>
    /// 攝影機畫面全畫面（沉浸模式）：頂欄／頁籤／底欄全部隱藏、視窗無邊框全螢幕，
    /// 牆上只剩攝影機與浮動的「離開」按鈕。與 <see cref="_isWindowFullScreen"/>（視窗級）
    /// 是兩層：進沉浸模式一定先記住當下的視窗級狀態，退出時原樣還原——
    /// 操作員若本來就在視窗全螢幕，退出沉浸不該意外縮回視窗模式。
    /// </summary>
    private bool _monitorImmersive;
    private bool _windowFullScreenBeforeImmersive;

    private RecordingScheduler? _scheduler;
    private MaintenanceTaskHost? _taskHost;

    /// <summary>
    /// 磁碟滿時「先淘汰最舊錄影、再回答能不能開新錄影」的閘門（§11.1 第四階段）。
    /// 排程器每 30 秒問一次；沒有它，磁碟一到門檻就停錄，要等下一個小時的保留迴圈才第一次刪檔
    /// （現場實測停了 39 分鐘）。實例要跨排程器重建（切換錄影碟）保留，節流狀態才不會被重設。
    /// </summary>
    private readonly DiskPressureRelief _diskRelief = new();

    /// <summary>
    /// 桌面的錄影擁有者仲裁（M321，§11.1 進程分離）。桌面為較低優先序角色：Headless 服務在線時
    /// 搶下租約、桌面退為待命不錄影；服務缺席時桌面才錄。關閉時主動讓出，讓下次啟動或服務立即接手。
    /// </summary>
    private RecordingOwnershipCoordinator? _recordingOwnership;
    private DetectionWriter? _detWriter;
    private NotificationService? _notify;
    private TrayIconHost? _tray;
    private IoMonitorHost? _ioHost;
    private PongeeAccessHost? _accessHost;
    private AccessCardExpiryMonitor? _accessCardExpiry;
    private AccessAutoOpenMonitor? _accessAutoOpen;
    private AccessTimeSyncMonitor? _accessTimeSync;
    private AccessConfigAutoBackupMonitor? _accessConfigAutoBackup;
    private AccessAnomalyMonitor? _accessAnomalyMonitor;
    private AccessVisitorMonitor? _accessVisitorMonitor;
    private AccessEmergencyService? _accessEmergency;
    private AccessDeniedNotifier? _accessDeniedNotifier;
    private CameraDiHost? _cameraDiHost;
    private EventDoPulser? _eventDoPulser;

    /// <summary>§443 門禁×IO×地圖整合開關（app_settings）："0" 關閉，其餘（含未設定）視為開啟。</summary>
    public const string AccessIoMapSettingKey = "access.io_map.enabled";

    /// <summary>§443 門禁×IO×地圖輪詢週期（毫秒）：餵 DI 狀態給門狀態機，再讓觸發引擎寫出到期動作。</summary>
    public const int AccessIoMapIntervalMs = 500;

    /// <summary>§443 共用門禁事件匯流排（PongeeDoorMonitor 發佈，IO 觸發器引擎訂閱）。</summary>
    private DoorEventBus? _doorEventBus;

    /// <summary>§443 門禁事件→DO 觸發引擎（寫出接 IoMonitorHost）。</summary>
    private AccessIoTriggerEngine? _accessIoTriggerEngine;

    /// <summary>§443 IO→門禁監看器（DI 狀態餵門狀態機、出口按鈕開門、火警 DI 緊急全開）。</summary>
    private AccessDoorIoMonitor? _accessDoorIoMonitor;

    /// <summary>§443 門禁×IO×地圖輪詢計時器。</summary>
    private DispatcherTimer? _accessIoMapTimer;

    /// <summary>§443 最近一次輪詢的診斷狀態（off／disabled／ok:N／error，供狀態列與契約測試）。</summary>
    private string _accessIoMapStatus = "off";

    /// <summary>事件規則的動作群組（§21）：同一條規則同時只跑一輪，避免含延遲的群組疊上去。</summary>
    private readonly SopGroupRunGuard _eventSopRuns = new();
    private ShareHost? _shareHost;

    /// <summary>
    /// 監看牆的現場收音：同一時間只有一台在播（點別台就把這台靜音），
    /// 圖示只出現在「頻道管理有開收音」的攝影機畫面右下角。
    /// </summary>
    private LiveAudioController? _audio;
    private WebHost? _webHost;
    private QctekCompatHost? _qctekHost;

    /// <summary>
    /// Web 服務與 QCTek 相容服務的連接埠協調者：兩個服務設在同一個埠時，公開埠要由
    /// 前置多工器擁有（QCC 連的就是裝置的 Web 埠），誰先綁、誰先放由它決定。
    /// </summary>
    private NetworkPortCoordinator? _networkHost;
    private DispatcherTimer? _ntpTimer;
    private AnalyticsEventEngine? _analytics;
    private AlertRuleRepository? _alertRules;

    /// <summary>複合事件規則（ai_rules）：警報事件逐一餵入，命中即套用嚴重度／標籤並通知。</summary>
    private RuleEvaluator? _eventRules;
    private RuleRepository? _eventRuleRepo;
    private AlarmEventRepository? _alarmEvents;
    private SmartAlertHost? _smartAlerts;

    private LicenseLimitNotifier? _licenseLimits;
    private OffsiteReplicationRepository? _offsite;
    private DispatcherTimer? _offsiteTimer;
    private DispatcherTimer? _reportMailTimer;
    private bool _exiting;

    /// <summary>操作員是否已按下「連線」（佈局切換只在已連線時才補建新格，避免自動連線未選頻道）。</summary>
    private bool _monitoring;
    private readonly Dictionary<string, Window> _children = new();

    private static readonly SolidColorBrush BrOffline = new(Color.FromRgb(0x6B, 0x7B, 0x90));
    private static readonly SolidColorBrush BrConnecting = new(Color.FromRgb(0xD8, 0xA1, 0x2C));
    private static readonly SolidColorBrush BrLive = new(Color.FromRgb(0x56, 0xC8, 0x86));
    private static readonly SolidColorBrush BrPerson = new(Color.FromRgb(0xFF, 0x63, 0x47));
    private static readonly SolidColorBrush BrVehicle = new(Color.FromRgb(0x00, 0xB6, 0xFF));
    private static readonly SolidColorBrush BrCellEdge = new(Color.FromRgb(0x1F, 0x3A, 0x5F));
    private static readonly SolidColorBrush BrHighlight = new(Color.FromRgb(0x4F, 0xC3, 0xF7));

    /// <summary>運動觸發時的格框色（與選取色區隔：選中格同時發生運動時仍以選取色為準）。</summary>
    private static readonly SolidColorBrush BrMotion = Frozen(Color.FromRgb(0xFF, 0xC1, 0x4D));

    /// <summary>錄影停滯的警示色（刻意用紅：畫面正常但沒有檔案，這是最需要被看見的一種失效）。</summary>
    private static readonly SolidColorBrush BrStall = Frozen(Color.FromRgb(0xEF, 0x53, 0x50));

    /// <summary>監看格底色與左下角頻道徽章底色（靜態共用，避免每次重建佈局各配置一次）。</summary>
    private static readonly SolidColorBrush BrCellBg = Frozen(Color.FromRgb(0x06, 0x09, 0x0F));

    private static readonly SolidColorBrush BrBadgeBg = Frozen(Color.FromArgb(0xC0, 0x03, 0x05, 0x08));

    /// <summary>喇叭圖示的兩種狀態色：正在播＝藍（可點靜音）、這台沒有音訊軌＝灰。</summary>
    private static readonly SolidColorBrush s_audioActive = Frozen(Color.FromRgb(0x4D, 0xA3, 0xFF));
    private static readonly SolidColorBrush s_audioUnavailable = Frozen(Color.FromRgb(0x8A, 0x93, 0x9C));

    // 錄影方式指示燈的燈色。色票在 HeliVMS.Shared.WallModeDotPalette——「紅＝全時、藍＝排程、
    // 綠＝事件、灰＝手動」是操作員背下來的約定，桌面端不自己寫第二份色表。
    private static readonly SolidColorBrush BrModeAlways = Frozen(ParseHex(WallModeDotPalette.Always));
    private static readonly SolidColorBrush BrModeScheduled = Frozen(ParseHex(WallModeDotPalette.Scheduled));
    private static readonly SolidColorBrush BrModeEvent = Frozen(ParseHex(WallModeDotPalette.Event));
    private static readonly SolidColorBrush BrModeManual = Frozen(ParseHex(WallModeDotPalette.Manual));

    // AI 疊加用填色／標籤底色。原本是「每個偵測框、每一幀」各 new 一個 SolidColorBrush，
    // 16 格 × 15fps × N 框就是每秒數千個一次性 Brush 落到 LOH。改成靜態共用並 Freeze：
    // Freeze 後 WPF 不再為它建立-change 通知鏈，跨執行緒使用也安全。
    private static readonly SolidColorBrush BrBoxFill = Frozen(Color.FromArgb(20, 255, 255, 255));
    private static readonly SolidColorBrush BrLabelBg = Frozen(Color.FromArgb(170, 8, 14, 22));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color ParseHex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>錄影方式指示燈的燈色；未知的錄影方式回 <see langword="null"/>（把燈收起來，不猜顏色）。</summary>
    private static SolidColorBrush? ModeBrush(RecordingMode? mode) => WallModeDotPalette.For(mode) switch
    {
        WallModeDotPalette.Always => BrModeAlways,
        WallModeDotPalette.Scheduled => BrModeScheduled,
        WallModeDotPalette.Event => BrModeEvent,
        WallModeDotPalette.Manual => BrModeManual,
        _ => null,
    };

    private bool _aiVisible;
    private readonly IReadOnlyList<Detection>[] _aiBoxes = new IReadOnlyList<Detection>[MaxCells];

    /// <summary>該格疊加的「世代」：_aiBoxes 內容或顯示設定變動時遞增。</summary>
    private readonly int[] _overlayGen = new int[MaxCells];

    /// <summary>
    /// 決定疊加是否需要重建視覺樹。獨立成可測試型別是因為這層一旦失效症狀很不明顯：
    /// 沒有錯誤、沒有例外，只是 CPU 上升、介面變卡。
    /// </summary>
    private readonly OverlayRenderGate _overlayGate = new(MaxCells);

    /// <summary>單格顯示時畫標籤；多格只畫框（16 格的標籤會糊成一片）。</summary>
    private static bool WithOverlayLabels(int layoutIndex) => layoutIndex == 0;

    private void BumpOverlayGeneration(int cell)
    {
        if (cell is >= 0 and < MaxCells)
        {
            _overlayGen[cell]++;
        }
    }
    private readonly List<string> _alerts = [];
    private readonly List<int?> _alertCells = [];
    private bool _expandInProgress;
    private System.Threading.Timer? _unackTimer;
    private System.Threading.Timer? _uiTimer;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        _legacyDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HeliVMS");
        _dataRoot = ResolveDataRoot();
        // 錄影根目錄一律避開系統碟（見 RecordingStorage）；明確設 HELIVMS_RECORDINGS_ROOT
        // 時照用，讓桌面與遠端服務指到同一個目錄。解析規則與 Agent、WebApi 收斂在同一處。
        _recordingsRoot = RecordingStorage.ResolveRootFromEnvironment();
        _tray = new TrayIconHost(ShowFromTray);
        _tray.ExitRequested += OnTrayExit;
        SetTrayTooltip();

        // 回放前收檔的兩個來源：監看牆與排程是兩條獨立的錄影路徑，排程還會跳過已被
        // 監看畫面錄影的頻道，所以兩邊都要問。以委派延後解析 _manager／_scheduler：
        // 設定中心換錄影磁碟時這兩個會整個重建，抓住舊實例就再也收不到檔。
        // 名稱跟著來源走進失敗日誌：沒有它，「每次開回放收檔都失敗」只能整條鏈路排查。
        _playbackFinalizer = new PlaybackRecordingFinalizer(
            ("監看牆", (channelId, timeout) => _manager?.CutRecordingsAsync(channelId, timeout) ?? Task.FromResult(0)),
            ("排程", (channelId, timeout) => _scheduler?.CutActiveAsync(channelId, timeout) ?? Task.FromResult(0)));
        ApplyI18n();
        Current = this;
    }

    /// <summary>
    /// 目前執行中的主視窗；重複啟動時用它把視窗帶回前景。
    /// </summary>
    /// <remarks>
    /// 不能改用 <see cref="Application.MainWindow"/>：那個屬性指向第一個被建立的視窗，也就是
    /// 啟動畫面。<c>SplashWindow</c> 關閉後它要嘛仍指向已關閉的 splash、要嘛變成 null，
    /// 於是「重複啟動」在轉回 UI 執行緒之後找不到監控中心——操作員看到的是「程式點了沒反應」，
    /// 而日誌一片乾淨。這裡自己保留唯一一份參照，關閉時清掉。
    /// </remarks>
    internal static MainWindow? Current { get; private set; }

    /// <summary>
    /// 套用目前語系到主視窗所有靜態文字（M57 §14.7）。設定中心切換語言時會再呼叫一次
    /// （見 <see cref="RefreshTitle"/>）。XAML 刻意全部留空，否則畫面會停在建立視窗當下的語言；
    /// 畫面文字一律經此處指派，並由 WpfI18nContractTests 的棘輪釘住三語齊備。
    /// </summary>
    private void ApplyI18n()
    {
        // 標題列
        Title = Localizer.T("Main.Title");
        HeaderSettingsButton.Content = Localizer.T("Main.Settings");
        HeaderSettingsButton.ToolTip = Localizer.T("Main.SettingsTip");
        HeaderExitButton.Content = Localizer.T("Main.Exit");
        HeaderExitButton.ToolTip = Localizer.T("Main.ExitTip");
        UpdateFullScreenButton();

        // 授權到期浮條
        LicenseBannerText.Text = Localizer.T("Main.LicenseExpiring");
        LicenseBannerAction.Content = Localizer.T("Main.GoSettings");
        LicenseBannerAction.ToolTip = Localizer.T("Main.LicenseBannerTip");

        // 頂列：佈局
        LayoutHeader.Text = Localizer.T("Main.Layout");
        LayoutItemSingle.Content = Localizer.T("Main.LayoutSingle");
        LayoutItem4.Content = Localizer.T("Main.Layout4");
        LayoutItem9.Content = Localizer.T("Main.Layout9");
        LayoutItem12.Content = Localizer.T("Main.Layout12");
        LayoutItem16.Content = Localizer.T("Main.Layout16");
        LayoutItem20.Content = Localizer.T("Main.Layout20");
        LayoutItem25.Content = Localizer.T("Main.Layout25");
        LayoutItem30.Content = Localizer.T("Main.Layout30");
        LayoutItem36.Content = Localizer.T("Main.Layout36");
        LayoutItem42.Content = Localizer.T("Main.Layout42");
        LayoutItem56.Content = Localizer.T("Main.Layout56");
        LayoutItem64.Content = Localizer.T("Main.Layout64");
        LayoutItemUndo.Content = Localizer.T("Main.UndoCellOrder");
        LayoutItemUndo.ToolTip = Localizer.T("Main.UndoCellOrderTip");

        // 頂欄：常用監看入口（其餘功能已整合進設定中心）
        HeaderEventButton.Content = Localizer.T("Main.Events");
        HeaderEventButton.ToolTip = Localizer.T("Main.EventsTip");
        HeaderPlaybackButton.Content = Localizer.T("Main.Playback");
        HeaderPlaybackButton.ToolTip = Localizer.T("Main.PlaybackTip");
        MapButton.Content = Localizer.T("Main.Map");
        HeaderImmersiveButton.Content = Localizer.T("Main.ImmersiveOn");
        HeaderImmersiveButton.ToolTip = Localizer.T("Main.ImmersiveOnTip");
        ImmersiveExitButton.Content = Localizer.T("Main.ImmersiveOff");
        ImmersiveExitButton.ToolTip = Localizer.T("Main.ImmersiveOffTip");
        MapButton.ToolTip = Localizer.T("Main.MapTip");
        WallSequenceToggle.Content = Localizer.T("Main.WallSequence");
        WallSequenceToggle.ToolTip = Localizer.T("Main.WallSequenceTip");
        EventPanelHeader.Text = Localizer.T("Main.EventPanelHeader");
        EventPanelHeader.ToolTip = Localizer.T("Main.EventPanelDragTip");

        HintText.Text = Localizer.T("Main.EmptyHint");

        // 底欄
        NotifyBacklogBadge.ToolTip = Localizer.T("Main.NotifyBacklogTip");
        UnackBadge.ToolTip = Localizer.T("Main.UnackTip");
        if (string.IsNullOrEmpty(AlertText.Text))
        {
            AlertText.Text = Localizer.T("Main.AlertIdle");
        }

        if (string.IsNullOrEmpty(StatusText.Text))
        {
            StatusText.Text = Localizer.T("Main.StatusVerifying");
        }

        // 語言切換後「全部」頁簽標題要跟著換；_groups 尚未建立時（載入初期）交由
        // OnLoaded 之後的 ReloadGroupTabs 處理。
        ReloadGroupTabs();
    }

    /// <summary>
    /// M26／M251：關閉按鍵（含 Alt+F4、工作列關閉、頂欄「離開」）跳「最小化／離開」選擇。
    /// </summary>
    /// <remarks>
    /// 原本關閉鍵靜默收進系統匣：按了 X 的人以為程式結束了，其實還在背景錄影；而想真正結束又
    /// 只有系統匣選單一條路。改成一律先問。系統匣選單的「結束 HeliVMS」與命令列匯出等已明示的
    /// 路徑會先把 <c>_exiting</c> 設為 true，直接略過詢問。
    /// 選「離開」時不能在 <see cref="OnClosing"/> 內同步再呼叫 <see cref="Window.Close"/>（會與
    /// 這次正在取消的關閉重入），排到 Dispatcher 下一輪再關。
    /// </remarks>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;

        // E2E 探針模式（HELIVMS_TRAY_PROBE=1）維持「關閉即收進系統匣」，不跳對話框，
        // 否則自動化流程會卡在一個沒有人能按的模態視窗上，探針檔也永遠不會寫出來。
        if (Environment.GetEnvironmentVariable("HELIVMS_TRAY_PROBE") == "1")
        {
            Hide();
            WriteTrayProbeIfRequested();
            base.OnClosing(e);
            return;
        }

        switch (ExitChoiceWindow.Ask(this, _isWindowFullScreen))
        {
            case ExitChoice.Minimize:
                Hide();
                WriteTrayProbeIfRequested();
                break;
            case ExitChoice.Quit:
                _exiting = true;
                _tray?.Dispose();
                _tray = null;
                Dispatcher.BeginInvoke(Close);
                break;
            case ExitChoice.ExitFullScreen:
                SetWindowFullScreen(!_isWindowFullScreen);
                break;
            // Cancel不處理任何操作
        }

        base.OnClosing(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        if (WindowState == WindowState.Minimized)
        {
            Hide();
            return;
        }

        // 症狀：進設定中心操作完、用滑鼠按 X 關閉後，監控中心「自己縮小」成一般大小的視窗。
        // 主視窗是無邊框＋WindowState=Maximized，而它的一般大小是 XAML 的 1280×800；owned 子視窗
        // 關閉、主視窗被系統重新取得前景時，Windows 會依「還原尺寸」把它退回 Normal，於是看起來
        // 就是縮小。這裡在「目前應為滿版（_isWindowFullScreen 為真）」時立即套回最大化。
        // 使用者主動退出全螢幕（SetWindowFullScreen(false)）會先清掉 _isWindowFullScreen 再改狀態，
        // 故不會被此處攔回，也不會與 SetWindowFullScreen(true) 的中間 Normal 互相遞迴。
        if (_isWindowFullScreen && WindowState == WindowState.Normal && !_restoringFullScreen)
        {
            _restoringFullScreen = true;
            try
            {
                WindowState = WindowState.Maximized;
            }
            finally
            {
                _restoringFullScreen = false;
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }

        _tray?.Dispose();
        _tray = null;
        base.OnClosed(e);
    }

    private void ShowFromTray() => BringToFront();

    /// <summary>
    /// 把監控中心帶回前景（由系統匣還原，或子視窗關閉後）。
    /// </summary>
    /// <param name="maximize">
    /// 為真時一律最大化：這是「重複啟動程式」的路徑，操作員的意圖就是「我現在要看畫面」。
    /// 系統匣圖示的還原則傳 false，回到他離開時的狀態（可能是一般視窗）。
    /// </param>
    /// <remarks>
    /// 主視窗是無邊框全螢幕（<see cref="WindowStyle.None"/>）。子視窗（設定中心等）以其為
    /// <see cref="Window.Owner"/> 開啟後，關閉時作業系統不一定會把焦點還給無邊框的擁有者，
    /// 操作員就會「設定關掉後找不到監控中心」。因此呼叫本方法：必要時 <see cref="Window.Show"/>
    /// 重新顯示（縮到最小時 <see cref="OnStateChanged"/> 會把視窗 Hide）、還原最小化、
    /// <see cref="Window.Activate"/> 取回前景。
    /// <para>
    /// 依使用者要求<b>不維持 <c>Topmost</c></b>：先前置頂會讓監控中心一直蓋在設定中心等子視窗之上，
    /// 造成操作困擾。只有在重複啟動那一次會「暫時」置頂（見下），把視窗推到最上層後立刻取消。
    /// </para>
    /// <para>
    /// 狀態要在 <see cref="Window.Show"/> 之前決定：先 Show 再改狀態，會讓縮到系統匣的視窗先以
    /// 還原尺寸閃一下再放大；先改狀態則只有一個已經最大化的視窗出現。
    /// </para>
    /// </remarks>
    internal void BringToFront(bool maximize = false)
    {
        if (maximize)
        {
            // 重複啟動一律最大化。即使操作員先前退出過全螢幕，這裡也要回到滿版：
            // 他的動作是「再開一次程式」，不是「把我剛剛那個 1280×800 的視窗叫回來」。
            _restoreWindowState = WindowState == WindowState.Minimized
                ? WindowState.Normal
                : WindowState;
            WindowState = WindowState.Maximized;
            ShowWakeBalloon();
        }
        else if (WindowState == WindowState.Minimized)
        {
            // 從系統匣還原時，若目前應為滿版就回到最大化，否則會縮成 XAML 的 1280×800。
            WindowState = _isWindowFullScreen ? WindowState.Maximized : _restoreWindowState;
        }

        if (!IsVisible)
        {
            Show();
        }

        if (maximize)
        {
            // 重複啟動時「前景權」在剛結束的第二個行程手上，Windows 有權拒絕本行程的
            // SetForegroundWindow：視窗放大了卻躲在別人後面，看起來還是「點了沒反應」。
            ForceForeground();
            return;
        }

        Activate();
    }

    /// <summary>
    /// 在系統匣停留提示亮出本行程的啟動時刻與程式建置時間：操作員平時只會滑過系統匣圖示，
    /// 而喚醒氣泡只在重複啟動那一次出現——tooltip 是「這個實例多老了、跑的是哪一版」的常駐來源。
    /// </summary>
    /// <remarks>
    /// 建置時間取自執行檔本身的寫入時間：發佈副本（publish -r win-x64）與開發建置的 exe
    /// 只隔一個資料夾，操作員極易啟動舊版而不自知（2026-11-12 實測：win-x64 副本落後 11 輪）。
    /// 兩個時間都拿不到就維持預設文字：沒有資訊的提示比沒有提示更糟。
    /// </remarks>
    private void SetTrayTooltip()
    {
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var started = process.StartTime.ToString(
                "MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            var built = GetBuildTimeLabel();
            _tray?.SetTooltip(built is null
                ? string.Format(Localizer.T("Main.TrayTooltip"), started)
                : string.Format(Localizer.T("Main.TrayTooltipBuilt"), started, built));
        }
        catch (Exception)
        {
            // 拿不到就保持「HeliVMS」預設提示；提示是輔助，不是功能。
        }
    }

    /// <summary>執行檔的建置時間（本地時區顯示）；拿不到回 null。</summary>
    /// <remarks>
    /// 讀檔與否在 <see cref="BuildIdentity"/>（NEMO 的 <c>HELIVMS_BUILD</c> 用的是同一份），
    /// 這裡只負責顯示格式：兩份各讀一次檔案時間，遲早一邊換了來源、另一邊沒有，
    /// 操作員就會在系統匣與遠端握手看到兩個不同的「建置」。
    /// </remarks>
    internal static string? GetBuildTimeLabel() => BuildIdentity.BuiltLabel;

    /// <summary>
    /// 重複啟動被喚醒時，用系統匣氣泡告訴操作員「這是同一個行程，不是新的」。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 喚醒的畫面與真正啟動一模一樣（視窗滿版回到前景），而單一實例守衛讓第二次啟動
    /// 靜靜退出——操作員完全無從分辨「我的更新有沒有生效」。2026-11 的現場教訓：一個
    /// 10-30 的舊行程活到 11-12，期間「回放前收檔」的修復在原始碼裡早就存在，操作員
    /// 卻始終跑著沒有它的版本（164 筆收檔失敗）。氣泡帶上本行程的啟動時刻，執行了好幾天
    /// 一眼就看出來；拿不到啟動時刻（極少見）就不顯示——沒有資訊的提示比沒有提示更糟。
    /// </para>
    /// <para>
    /// 只在重複啟動（<c>maximize: true</c>）顯示：系統匣的「顯示主視窗」是操作員主動
    /// 還原，他知道自己點的是什麼，不需要被告知行程年齡。
    /// </para>
    /// </remarks>
    private void ShowWakeBalloon()
    {
        string started;
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            started = process.StartTime.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return;
        }

        // 建置時間一併帶上：被喚醒的若是發佈副本（例如 11-06 的 win-x64），操作員
        // 對照「我剛更新過」就能立刻看出跑的是舊版程式，而不是視窗壞了。
        var built = GetBuildTimeLabel();
        _tray?.ShowBalloon(
            Localizer.T("Main.WakeTitle"),
            built is null
                ? string.Format(Localizer.T("Main.WakeBody"), started)
                : string.Format(Localizer.T("Main.WakeBodyBuilt"), started, built));
    }

    /// <summary>
    /// 把視窗強制推到最上層並取得焦點，然後立刻取消置頂。
    /// </summary>
    /// <remarks>
    /// 只有「重複啟動程式」會走這裡：那時使用者的輸入落在第二個行程，第一個行程沒有前景權，
    /// <see cref="Window.Activate"/> 可能被 Windows 直接拒絕。暫時改 <c>Topmost</c> 是少數
    /// 不靠前景權也能改變 Z 序的做法。切完馬上取消，否則監控中心會一直蓋住設定中心等子視窗
    /// （那正是先前拿掉 <c>Topmost="True"</c> 的原因）。
    /// </remarks>
    private void ForceForeground()
    {
        Topmost = true;
        Activate();
        Topmost = false;
    }

    private void OnTrayExit()
    {
        if (!RequireAdmin())
        {
            return;
        }

        _exiting = true;
        _tray?.Dispose();
        _tray = null;
        Close();
    }

    /// <summary>E2E 探針（僅 HELIVMS_TRAY_PROBE=1）：OnClosing 攔截成功且圖示可見時寫旗標檔。</summary>
    private void WriteTrayProbeIfRequested()
    {
        if (Environment.GetEnvironmentVariable("HELIVMS_TRAY_PROBE") != "1")
        {
            return;
        }

        if (_tray is null || !_tray.IsVisible)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(@"C:\HeliVMSData");
            File.WriteAllText(@"C:\HeliVMSData\tray-probe.ok", "1");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // 小螢幕／高縮放時將視窗收斂至工作區內，避免超出而無法操作標題列（縮小／關閉）。
        var work = SystemParameters.WorkArea;
        if (MinWidth > work.Width)
        {
            MinWidth = Math.Floor(work.Width);
        }

        if (MinHeight > work.Height)
        {
            MinHeight = Math.Floor(work.Height);
        }

        if (Width > work.Width)
        {
            Width = work.Width;
        }

        if (Height > work.Height)
        {
            Height = work.Height;
        }

        if (Left < work.Left)
        {
            Left = work.Left;
        }

        if (Top < work.Top)
        {
            Top = work.Top;
        }

        if (Left + Width > work.Right)
        {
            Left = Math.Max(work.Left, work.Right - Width);
        }

        if (Top + Height > work.Bottom)
        {
            Top = Math.Max(work.Top, work.Bottom - Height);
        }

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_exiting)
            {
                ReapplyScreenAssignments();
            }
        }));
    }

    /// <summary>由執行目錄 Assets 資料夾載入品牌圖檔。</summary>
    public static BitmapSource CreateBitmap(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
        return BitmapFrame.Create(
            new Uri(path, UriKind.Absolute),
            BitmapCreateOptions.None,
            BitmapCacheOption.OnLoad);
    }

    /// <summary>
    /// 資料根目錄：優先 C:\HeliVMSData（§2.1）；不可寫時降級至本機資料夾。
    /// 解析規則的單一來源在 <see cref="DataRootLayout"/>，桌面與 Web 服務共用，
    /// 否則兩邊會各自漂移到不同的資料庫去，排程與保留清理就對不起來。
    /// </summary>
    internal static string ResolveDataRoot() => DataRootLayout.ResolveRoot();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // §175：啟動階段計時（%TEMP%\helivms-startup-timing.log），用來定位啟動變慢的階段。
        var startupWatch = System.Diagnostics.Stopwatch.StartNew();
        void TraceStartup(string phase) => BoundedFileLog.Append(
            Path.Combine(Path.GetTempPath(), "helivms-startup-timing.log"),
            $"{DateTime.Now:HH:mm:ss.fff} +{startupWatch.ElapsedMilliseconds,5}ms {phase}{Environment.NewLine}",
            maxBytes: 256 * 1024);

        ApplyLayoutPreference();
        ApplyRoleRestrictions();
        var icon = CreateBitmap("app.ico");
        Icon = icon;
        HeaderLogo.Source = icon;
        MigrateLegacyData();

        _store = new SqliteStore(Path.Combine(_dataRoot, "index.db"));
        _store.Initialize();
        TraceStartup("db-init");

        // 舊版以 DPAPI CurrentUser 範圍存的裝置密碼，LocalSystem 服務解不開（→ 401 → 錄影全數停滯）。
        // 這裡以目前登入者（能解舊密文的人）把裝置密碼改以 LocalMachine 重新封裝，讓背景服務讀得到；
        // 解不開的列維持原樣，失敗不影響啟動。
        try
        {
            new DeviceRepository(_store, new AuditLogRepository(_store)).ReencryptSecretsToLocalMachine();
        }
        catch (Exception)
        {
            // 遷移失敗不影響啟動；下次開啟或服務下次調和仍會重試。
        }

        TraceStartup("reencrypt-secrets");

        // 匯出工作的孤兒對帳（一次性）：上一個行程若在匯出途中被砍（關機、當機、
        // 結束工作），running 工作永遠不會有 finished_at——匯出中心會列著一筆
        // 「執行中」好幾天（實測 11-01 的工作掛到 11-12）。本行程剛啟動、不可能
        // 有在跑的匯出，全部結算成 failed 並寫明原因，操作員按重試即可重排。
        try
        {
            var orphaned = new ExportJobRepository(_store).FailRunningAsOrphaned(
                DateTime.UtcNow, "程式於匯出途中結束，工作未完成");
            if (orphaned > 0)
            {
                _exportOrphans = orphaned;
            }
        }
        catch (Exception)
        {
            // 稽核或索引被鎖：不影響啟動主線，匯出中心下一次開啟時仍看得到實情（狀態未變）。
        }

        // 啟動時重新驗證授權（M213，§19.4）：license 列的 features／max_cameras 是閘門唯一
        // 的判斷依據，若只在匯入時寫一次，使用者手改資料庫就能無痛放大授權。這裡以授權檔與
        // 資料庫列兩者中「可驗證且較新」的一張重新套用，兩者都驗不過就把列標記失效。
        _licenseService = new LicenseService(_store);
        _licenseService.RefreshDefault("startup", DateTime.UtcNow);
        TraceStartup("license");

        _licenseGate = new LicenseUiGate(_licenseService);
        ApplyLicenseVisibility();
        RefreshLicenseFooter();

        var settings = new SettingsRepository(_store);
        Localizer.Init(settings);
        if (_exportOrphans > 0)
        {
            // 語系初始化完成才能說人話：孤兒匯出工作的結算在這裡讓操作員當下看到，
            // 不用等他自己打開匯出中心才發現有一筆「執行中」掛了好幾天。
            HintText.Text = string.Format(Localizer.T("Main.ExportOrphans"), _exportOrphans);
        }
        _showCellStatus = settings.Get("monitor.show_status") == "1";
        _wallSequenceEnabled = settings.Get(WallSequenceEnabledKey) == "1";
        _wallSequencePeriodSeconds = WallAutoScanPlanner.NormalizePeriodSeconds(
            (int)Math.Round(settings.GetDoubleOrDefault(WallSequenceSecondsKey, WallAutoScanPlanner.DefaultPeriodSeconds)));
        WallSequenceToggle.IsChecked = _wallSequenceEnabled;

        // 時間 OSD：模式讀不懂一律關（預設），格式只落在 QC_Live 的兩種；壞色碼/字級由
        // WallOsdSettings 整備回預設——這些值每秒都在用，不能讓一個壞設定把刷新打掉。
        var osdMode = WallOsdSettings.ParseMode(settings.Get(OsdTimeKey));
        _osdTimeEnabled = osdMode != WallOsdSettings.OsdTimeMode.Off;
        if (osdMode != WallOsdSettings.OsdTimeMode.Off)
        {
            _osdTimeFormat = osdMode;
        }
        _osdColorHex = WallOsdSettings.NormalizeColorHex(settings.Get(OsdFontColorKey)) ?? WallOsdSettings.DefaultColorHex;
        _osdFontSize = WallOsdSettings.NormalizeFontSize(settings.Get(OsdFontSizeKey));
        _quickBarEnabled = settings.Get(QuickBarEnabledKey) != "0";
        _eventPanelEnabled = settings.Get(EventPanelEnabledKey) == "1";
        _alarmPopupEnabled = settings.Get(AlarmPopupEnabledKey) != "0";
        _alarmPopupSeconds = Math.Clamp(
            (int)Math.Round(settings.GetDoubleOrDefault(AlarmPopupSecondsKey, 10)), 3, 60);

        // 監看牆桌布（wall.wallpaper）：沒設定或檔案不在就維持原本的深色底。
        ApplyWallWallpaper();

        // 事件面板的浮動位置（§28）：存過就浮在當初放開的地方。
        RestoreEventPanelPosition();

        // 格子在 ApplyLayoutPreference 內就已先建好（那時還讀不到設定），把勾選狀態補正，
        // 否則上次開著的人這次開起來選單會顯示成未勾選，與實際顯示不一致。
        foreach (var item in _cellStatusMenuItems)
        {
            item.IsChecked = _showCellStatus;
        }
        foreach (var item in _osdTimeMenuItems)
        {
            item.IsChecked = _osdTimeEnabled;
        }
        ApplyI18n();
        _channels = new ChannelRepository(_store);
        _groups = new ChannelGroupRepository(_store);
        _segRepo = new SegmentRepository(_store);
        _channels.EnsureSeedChannels();
        ReloadGroupTabs();

        // 上次停留的群組若已被刪除，ReloadGroupTabs 會退回「全部」；格數也要跟著換回「全部」頁簽
        // 記住的值，否則監看牆會沿用已刪除群組的格數（重開也一樣，因為偏好檔還記著那個群組）。
        if (MonitorLayoutPrefs.TabKey(_activeGroupId) != _layoutPrefs.ActiveTab)
        {
            var restoredIndex = LayoutIndexForCells(TabCellCount(_activeGroupId));
            if (LayoutCombo.SelectedIndex != restoredIndex)
            {
                LayoutCombo.SelectedIndex = restoredIndex;
            }
            else
            {
                RebuildCells();
            }
        }

        // 錄影根目錄以「設定中心→儲存」選定的磁碟為準（存在共用資料庫，桌面／WebApi／Agent 同讀）；
        // 未設定時才退回環境變數與推導值。在建立 _manager／_scheduler 之前解析，讓首次錄影就用對的磁碟。
        _recordingsRoot = RecordingStorage.ResolveConfiguredRoot(
            _dataRoot,
            settings.Get(RecordingStorage.RootSettingKey));

        if (Environment.GetCommandLineArgs().Contains("--playback", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() =>
            {
                var window = new PlaybackWindow(_store, playbackFinalizer: _playbackFinalizer);
                ApplyAssignedScreen(window, ScreenAssignment.PlaybackKey);
                OpenChild(window);
            });
        }

        // 登入自啟（--tray，見 AutoStartService）：收進系統匣，不跳監控視窗。
        // 排 ApplicationIdle 是為了排在 OnLoaded 其餘初始化（授權、資料庫、頻道）
        // 之後才隱藏，否則使用者會看到視窗閃一下再消失，像當掉了一樣。
        // 自啟的目的本來就是無人值守錄影，登入時跳一個監控視窗等於宣告
        // 「這台機器剛開機就有人在用」。
        ApplyAssignedScreen(this, ScreenAssignment.CenterKey);

        if (Environment.GetCommandLineArgs().Contains(AutoStartService.TrayArgument, StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(Hide, DispatcherPriority.ApplicationIdle);
        }

        if (Environment.GetCommandLineArgs().Contains("--settings", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenSettingsWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--export", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenExportWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--exportcenter", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenExportCenterWindow());
        }

        var expIdx = -1;
        for (var i = 1; i < Environment.GetCommandLineArgs().Length - 1; i++)
        {
            if (Environment.GetCommandLineArgs()[i].Equals("--events-export", StringComparison.OrdinalIgnoreCase))
            {
                expIdx = i + 1;
                break;
            }
        }
        if (expIdx > 0)
        {
            var expPath = Environment.GetCommandLineArgs()[expIdx];
            Dispatcher.BeginInvoke(new Action(() =>
            {
                ExportEventsCsv(expPath);
                _exiting = true;
                Close();
            }));
        }

        if (Environment.GetCommandLineArgs().Contains("--redaction", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenRedactionWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--alarmmanager", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenAlarmManagerWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--dewarp", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenDewarpWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--share", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenShareWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--analytics", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenAnalyticsWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--reports", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenReportsWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--rules", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenRulesWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--synopsis", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenSynopsisWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--hold", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenLegalHoldWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--patrol", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenPatrolWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--io", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenIoWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--stream", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenStreamSwitchWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--audio", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenAudioWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--failover", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenFailoverWindow());
        }

        var evArgs = Environment.GetCommandLineArgs();
        var evidenceIndex = Array.IndexOf(evArgs, "--evidence");
        if (evidenceIndex >= 0)
        {
            var evidenceDir = evidenceIndex + 1 < evArgs.Length ? evArgs[evidenceIndex + 1] : null;
            Dispatcher.BeginInvoke(() => OpenEvidenceWindow(evidenceDir));
        }

        if (Environment.GetCommandLineArgs().Contains("--map", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenMapWindow());
        }

        if (Environment.GetCommandLineArgs().Contains("--events", StringComparer.OrdinalIgnoreCase))
        {
            Dispatcher.BeginInvoke(() => OpenEventCenter());
        }

        _detWriter = new DetectionWriter(_store);
        _notify = new NotificationService(_store, ruleRepo: new AlertRuleRepository(_store));

        _manager = CreateManager();
        TraceStartup("create-manager");

        // 門禁 DO 橋接的脈衝秒數（§147）：規則沒設 output_seconds 時用門的開門時間；
        // 寫入器在下面才建立，所以用 lambda 讀這個欄位（建立前為 null → 回 0，維持舊行為）。
        PongeeIoOutputWriter? accessOutputWriter = null;

        _ioHost = new IoMonitorHost(
            _store,
            sops: new IoSopRepository(_store),
            notifications: _notify,
            routeAlarm: RouteIoRuleAlarmAsync,
            hostAction: OnIoRuleHostActionAsync,
            log: OnIoRuleActionLog,
            acknowledgeAlarms: AcknowledgeAllAlarms,
            pulseSecondsFor: portId => accessOutputWriter?.OpenSecondsFor(portId));
        _ioHost.RefreshAndStart();
        _ioHost.EventInserted += (_, record) => RouteAlarm(record);

        // 門禁控制器輪詢（§86）：依 access_devices／access_doors 建立監看；沒有設定時等於沒做任何事。
        // 記錄解析器（§108）：access.record_parser=structured 時才注入 §106 的骨架解析器；預設 raw 維持舊行為。
        var accessParser = AccessRecordParserSetting.IsStructured(
            new SettingsRepository(_store).Get(AccessRecordParserSetting.Key))
            ? new HeliVMS.Devices.Pongee.PongeeRecordParser()
            : null;
        // §443：門禁×IO×地圖共用事件匯流排（PongeeDoorMonitor 寫入 door_events 後發佈）。
        _doorEventBus = new DoorEventBus();
        _accessHost = new PongeeAccessHost(_store, recordParser: accessParser, notifications: _notify, bus: _doorEventBus) { Log = OnIoRuleActionLog };
        // §157：刷卡事件→攝影機連動（門綁定頻道時觸發事件錄影、截圖與回放書籤）。
        _accessHost.DoorEventInserted += (_, doorEvent) => OnAccessDoorEvent(doorEvent);
        // 刷卡被拒通知（§172）：同一個新增事件也交給拒絕通知器（開關 access.denied_notify、同卡同門 60 秒節流）。
        _accessHost.DoorEventInserted += (_, doorEvent) => _accessDeniedNotifier?.Notify(doorEvent);
        _accessHost.RefreshAndStart();

        // 卡片到期提醒（§165）：啟動時先檢查一次，之後每日一次；即將到期與已過期寫事件中心＋通知中心並留稽核摘要。
        _accessCardExpiry = new AccessCardExpiryMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog);
        _accessCardExpiry.Start();

        // 自動開門排程（§166）：門綁定時段群組後，進入時段自動送一次開門命令（走同一個互鎖檢查與開門記錄）。
        var accessHostForAutoOpen = _accessHost;
        _accessAutoOpen = new AccessAutoOpenMonitor(
            _store,
            async (doorId, ct) => (await accessHostForAutoOpen.OpenDoorAsync(doorId, ct)).Opened,
            log: OnIoRuleActionLog);
        _accessAutoOpen.Start();

        // 定期自動對時與偏差告警（§184）：開關預設關；啟用時每 15 分鐘確認是否到間隔（預設 24 小時），
        // 到期未對時的門記錄對時時刻，時鐘偏移超過門檻的門寫事件中心＋通知（同門同日一次）。
        _accessTimeSync = new AccessTimeSyncMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog);
        _accessTimeSync.Start();

        // 自動備份門禁設定（§269）：開關預設關；啟用時把門禁設定匯出成快照檔（與設定中心手動快照同一個資料夾）。
        _accessConfigAutoBackup = new AccessConfigAutoBackupMonitor(
            _store,
            Path.Combine(_dataRoot, "backup", "snapshots"),
            log: OnIoRuleActionLog);
        _accessConfigAutoBackup.Start();

        // 異常刷卡偵測排程（§278）：開關預設關；啟用時定期跑偵測，達門檻且當天未通知就寫事件中心＋通知。
        _accessAnomalyMonitor = new AccessAnomalyMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog);
        _accessAnomalyMonitor.Start();

        // 訪客卡到期巡檢（§282）：每日一次——到期前提醒＋已到期自動失效並寫事件中心＋通知。
        _accessVisitorMonitor = new AccessVisitorMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog);
        _accessVisitorMonitor.Start();
        TraceStartup("access-hosts");

        // 消防／緊急全開（§167）：由 IO 規則（DI 乾接點）或 Web API 觸發；開門走 EmergencyOpenDoorAsync（跳過互鎖）。
        // 刷卡被拒通知（§172）：輪詢新增的拒絕事件轉事件中心＋通知（開關 access.denied_notify、同卡同門 60 秒節流）。
        _accessDeniedNotifier = new AccessDeniedNotifier(_store, _notify.Enqueue, log: OnIoRuleActionLog);

        _accessEmergency = new AccessEmergencyService(
            _store,
            async (doorId, ct) => (await accessHostForAutoOpen.EmergencyOpenDoorAsync(doorId, ct)).Opened,
            _notify.Enqueue,
            log: OnIoRuleActionLog);

        // §443 門禁×IO×地圖接線：觸發引擎（寫出接 IoMonitorHost，Modbus 不可用時回 false 只記日誌）
        // ＋ IO→門禁監看器（出口按鈕開門走 PongeeAccessHost.OpenDoorAsync → PongeeDoorCommandService.OpenDoorAsync，
        // 火警 DI 走 AccessEmergencyService），並以計時器週期把 IoMonitorHost.States 的 DI 餵進來。
        _accessIoTriggerEngine = new AccessIoTriggerEngine(
            _store,
            (channelId, on) => _ioHost?.WriteOutputByIoChannelAsync(channelId, on) ?? Task.FromResult(false),
            _doorEventBus,
            log: OnIoRuleActionLog);
        _accessDoorIoMonitor = new AccessDoorIoMonitor(
            _store,
            async (doorId, ct) => (await accessHostForAutoOpen.OpenDoorAsync(doorId, ct)).Opened,
            _accessIoTriggerEngine,
            _accessEmergency,
            OnIoRuleActionLog);
        StartAccessIoMapTimer();

        // 攝影機內建乾接點（ONVIF PullPoint）：與 Modbus 模組並存的另一條實體路徑。
        // 沒有這段，攝影機的 DI 永遠不會進系統——規則與警報只能靠人工模擬觸發。
        // 兩個宿主的 DO 輸出互相路由：Modbus 接點能驅動攝影機繼電器，反之亦然。
        _cameraDiHost = new CameraDiHost(_store, new ModbusIoOutputWriter(
            new IoPortRepository(_store),
            (ioChannelId, on) => _ioHost!.WriteOutputByIoChannelAsync(ioChannelId, on),
            reason => HintText.Text = reason),
            sops: new IoSopRepository(_store),
            notifications: _notify,
            routeAlarm: RouteIoRuleAlarmAsync,
            hostAction: OnIoRuleHostActionAsync,
            log: OnIoRuleActionLog,
            acknowledgeAlarms: AcknowledgeAllAlarms);
        _cameraDiHost.RefreshAndStart();
        TraceStartup("camera-di-host");
        _ioHost.SetCameraWriter(_cameraDiHost.OutputWriter);
        // 門禁開門（§88）：terminal_token 綁 access-door:{id} 的 DO 埠走門禁控制器。
        // §147：脈衝秒數改由門的開門時間（open_seconds）提供，規則有設 output_seconds 時仍以規則為準。
        var accessDoorRepo = new AccessDoorRepository(_store);
        accessOutputWriter = new PongeeIoOutputWriter(
            new IoPortRepository(_store),
            (doorId, ct) => _accessHost!.OpenDoorAsync(doorId, ct),
            OnIoRuleActionLog,
            doorId => accessDoorRepo.Get(doorId)?.OpenSeconds);
        _ioHost.SetAccessWriter(accessOutputWriter);
        _ioHost.ReloadRules();
        _eventDoPulser = new EventDoPulser(
            () => _cameraDiHost!.OutputWriter,
            log: OnIoRuleActionLog,
            pulseSecondsFor: portId => accessOutputWriter?.OpenSecondsFor(portId));

        _shareHost = new ShareHost(_store);
        // §176：分享連結服務（HttpListener）延到視窗顯示後再啟動，不擋 OnLoaded。
        Dispatcher.BeginInvoke(
            new Action(() => _shareHost.ApplySettings(
                new SettingsRepository(_store),
                licenseAllowed: _licenseGate?.Allows(LicenseFeatures.Remote) == true)),
            DispatcherPriority.ApplicationIdle);
        TraceStartup("share-deferred");

        // 現場收音：來源是「這台正在顯示的解碼行程」（埠在工作階段建立時就綁好），
        // 按喇叭不用重連。這裡只建立控制器，實際播放要等操作員點畫面右下角的喇叭。
        _audio = new LiveAudioController(id => _manager?.ChannelSessionFor(id));

        // 對講：把主機麥克風送到攝影機的喇叭。請求在按下時才組（頻道清單與麥克風設定都是最新的）。
        _talk = new LiveTalkController(id => BuildTalkRequest(id));
        _talk.StateChanged += (_, _) => Dispatcher.BeginInvoke(new Action(UpdateAudioIcons), DispatcherPriority.Background);

        // 警報動作：DI 觸發後的帶畫面／截圖／播音／地圖／復歸（繼電器由 IoRuleHost 直接輸出）。
        _cameraDiHost.LinkTriggered += OnCameraDiLinkTriggered;
        _ioHost.LinkTriggered += OnCameraDiLinkTriggered;

        // M305：內嵌 Web 服務。設定了 web.enabled=1 就在啟動時拉起，交由設定中心「網路」頁控制。
        // M2c：QCTek CMS 相容服務。設定了 qctek.compat.enabled=1 就在啟動時拉起 NEMO 伺服器，
        // 讓 QCTek QCC 能把本機當成一台 NVR（上線／頻道數／警報訂閱）。
        // 兩者共用「連接埠協調者」啟動：QCC 連的是裝置的 Web 埠（沒有地方填 NEMO 埠），
        // 所以只要相容服務啟用，公開埠就由多工器擁有（Kestrel 改聽臨時埠），順序反了就是
        // 一句「連接埠已被占用」；qctek.compat.port 填了別的號碼時另外開獨立 listener。
        _webHost = new WebHost(_dataRoot, Path.Combine(_dataRoot, "index.db"));
        _qctekHost = new QctekCompatHost(_store);
        _qctekHost.EnsureVncReadyAsync();
        _networkHost = new NetworkPortCoordinator(_webHost, _qctekHost);
        // §175：Web（Kestrel＋WebApiHost）與 QCTek 相容服務（NemoServer）原本在 UI 執行緒同步啟動，
        // 會拖慢視窗出現；改在視窗顯示後（ApplicationIdle）再套用。設定頁切換時仍即時套用。
        Dispatcher.BeginInvoke(
            new Action(() => _networkHost.Apply(new SettingsRepository(_store))),
            DispatcherPriority.ApplicationIdle);
        TraceStartup("network-deferred");

        // M305：NTP 對時。啟用時於啟動先對一次，之後定期對時；校正系統時鐘為盡力而為。
        StartNtpSync();

        _analytics = new AnalyticsEventEngine(_store);
        _alertRules = new AlertRuleRepository(_store);
        _eventRuleRepo = new RuleRepository(_store);
        RebuildEventRules();
        _alarmEvents = new AlarmEventRepository(_store);
        _licenseLimits = new LicenseLimitNotifier(_store);
        _offsite = new OffsiteReplicationRepository(_store);
        _offsiteTimer = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background,
            (_, _) => RunOffsiteDueJobs(), Dispatcher);
        _offsiteTimer.Start();
        RunOffsiteDueJobs();

        // 排程報表寄送（§14.1 #9）：每 5 分鐘檢查一次，實際是否寄出交由 ReportSchedule.IsDue。
        _reportMailTimer = new DispatcherTimer(TimeSpan.FromMinutes(5), DispatcherPriority.Background,
            (_, _) => RunReportMailDue(), Dispatcher);
        _reportMailTimer.Start();
        RunReportMailDue();
        _analytics.LoadZones();

        _wallSequenceTimer = new DispatcherTimer(
            TimeSpan.FromSeconds(_wallSequencePeriodSeconds), DispatcherPriority.Background,
            (_, _) => AdvanceWallSequence(), Dispatcher);
        if (_wallSequenceEnabled)
        {
            _wallSequenceTimer.Start();
        }
        // M54 智慧警報聚合：命中聚合規則的原始事件不再逐一外送，只有「首次跨過門檻」
        // 的那一筆會產生通知。舊的 ShouldSuppressSmartAlert 是逐筆比較窗內計數，
        // 門檻一旦跨過就再也不抑制，等於 8 次的門檻在跨過之後每一筆都照送——
        // 正是這條規則要擋掉的洪泛。
        //
        // 注意 Aggregated 與 Triggers 是兩件事：Aggregated 決定這筆要不要外送，
        // Triggers 決定要外送什麼。早期版本只看「有沒有 trigger」而 return，
        // 連沒有規則命中的事件也一起吞掉，現場症狀是設定聚合規則後所有通知都消失。
        _smartAlerts = new SmartAlertHost(_store);
        _analytics.EventInserted += (_, record) => RouteAlarm(record);

        _scheduler = CreateScheduler();

        // M70/M72：巡航排程真正有人執行。PatrolWindow 只負責編輯與儲存，
        // 沒有這個 host 的話勾「啟用」等於只寫進資料庫，攝影機永遠不會動。
        _patrolHost = new PatrolHostService(_store);
        _patrolHost.Activity += (_, msg) => Dispatcher.BeginInvoke(new Action(() => HintText.Text = msg));
        _patrolHost.PatrolFailed += OnPatrolFailed;
        _patrolHost.Start();

        // 排程任務宿主（§14）：重開機／定時截圖／重連攝影機的到點執行。
        // 重開機走「請 Windows 排定 shutdown /r /t 90 ＋ 本視窗直接 Close()」：Close 觸發的
        // 收尾序列與操作員按 ✕ 完全相同（ffmpeg 先收 q，正在錄的段收得了尾），
        // 收尾逾時還有 ShutdownWatchdog 兜底，都落在 90 秒的系統寬限內。
        _taskHost = new MaintenanceTaskHost(_store, Path.Combine(_dataRoot, "snapshots", "tasks"));
        _taskHost.Activity += (_, msg) => Dispatcher.BeginInvoke(new Action(() => HintText.Text = msg));
        _taskHost.RebootRequested += (_, _) => Dispatcher.BeginInvoke(new Action(Close));
        // 重新啟動程式：與設定匯入後的重啟同一條路——先標記 RestartOnExit，收尾完成
        // 後由 App.OnExit 在守衛釋放後拉起新行程。
        _taskHost.RestartAppRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            App.RestartOnExit = true;
            Close();
        }));
        _taskHost.ReconnectHandler = () => _manager is null ? Task.FromResult(0) : _manager.RestartAllAsync();
        _taskHost.Start();

        _bgCts = new CancellationTokenSource();
        _ = RunRetentionLoopAsync(_bgCts.Token);

        RefreshChannelList();

        // 全自動啟動：連線全部已設定頻道，並讓排程器立刻開始全時錄影（見 AutoStartMonitoringAsync）。
        _ = AutoStartMonitoringAsync();
        TraceStartup("channels-autostart");

        // 上次開著的鏡像牆照原樣還原（分割、來源、所在螢幕都各自記著）。排在頻道清單之後：
        // 鏡像牆的格位對應取自 _channelList，太早開會是一片空白，而下一秒的 Reconcile 又
        // 會把它當成「操作員剛改過」。螢幕不夠時多出來的面不開——設定留著，接回螢幕按「＋」即可。
        Dispatcher.BeginInvoke(new Action(RestoreMirrorWindows), DispatcherPriority.ApplicationIdle);

        // 通知外送的 Activity 訂閱：外送失敗／靜默跳過／批次送達都會經過這裡。
        // 沒有訂閱時這些資訊只存在於 log 檔，操作員在畫面上看不到通知到底送沒送出去。
        _notify.Activity += (_, msg) => Dispatcher.BeginInvoke(new Action(() =>
        {
            HintText.Text = msg;
            RefreshNotifyBacklogBadge();
        }));

        // 未確認事件計數：即時一筆，之後每 15 秒（規格 §1.4）
        RefreshUnackBadge();
        TraceStartup("loaded-done");
        RefreshNotifyBacklogBadge();
        UpdateClock();
        _unackTimer = new System.Threading.Timer(
            _ => Dispatcher.InvokeAsync(RefreshUnackBadge),
            null,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromSeconds(15));

        // 通知待送徽章：每 10 秒。通知送出失敗時不會經過 Activity（那只有偶發訊息），
        // 但 PendingCount 會停在高位不降，必須定期取樣才看得出「塞住了」。
        _notifyBacklogTimer = new System.Threading.Timer(
            _ => OnNotifyBacklogTick(),
            null,
            TimeSpan.FromSeconds(10),
            TimeSpan.FromSeconds(10));

        // 每格徽章、AI 策略與狀態文字：每秒更新（M12）
        _uiTimer = new System.Threading.Timer(
            _ => Dispatcher.InvokeAsync(UpdateCellStatus),
            null,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1));
    }

    /// <summary>將 M1 舊資料（%LOCALAPPDATA%\HeliVMS）遷移至 C:\HeliVMSData（若尚未存在）。</summary>
    private void MigrateLegacyData()
    {
        if (!Directory.Exists(_legacyDir))
        {
            return;
        }

        Directory.CreateDirectory(_dataRoot);
        var targetDb = Path.Combine(_dataRoot, "index.db");
        if (!File.Exists(targetDb))
        {
            var legacyDb = Path.Combine(_legacyDir, "helivms.db");
            if (File.Exists(legacyDb))
            {
                File.Copy(legacyDb, targetDb);
            }
        }

        var legacyRec = Path.Combine(_legacyDir, "recordings");
        var targetRec = _recordingsRoot;
        if (Directory.Exists(legacyRec) && !Directory.Exists(targetRec))
        {
            Directory.Move(legacyRec, targetRec);
        }
    }

    private void RefreshChannelList()
    {
        // 依「顯示格位」重排：連線時的第 N 路會顯示在第 N 格（ConnectAsync 依序派格），
        // 所以被指定第 N 格的頻道排到索引 N 即會顯示在第 N 格；未指定的依建立順序補空位。
        _channelList = ChannelLayout.ReorderByCell(_channels!.List(), c => c.DisplayCell);

        // 只把從沒命名過的匯入頻道補上格位預設名；既有名稱一律不動，拖曳調順序時名稱才會跟著攝影機搬。
        // 有改名才需要重新讀取清單。
        if (NormalizeDefaultChannelNames())
        {
            _channelList = ChannelLayout.ReorderByCell(_channels.List(), c => c.DisplayCell);
        }

        _channelById = null;

        // 頻道清單變了（改名、加入、刪除），鏡像牆的來源內容也跟著變；不重送的話第二螢幕
        // 會停在舊名稱／舊成員，而群組成員是「加入頻道」時才對得上的東西。
        foreach (var mirror in _mirrors)
        {
            mirror.SetChannels(MirrorChannels(mirror));
        }
    }

    // ---- 監看群組（監控中心頁簽）------------------------------------------------
    // 「全部」是虛擬頁簽（_activeGroupId = null），永遠顯示所有頻道；其餘頁簽各對應一個群組，
    // 只顯示該群組的成員（依群組內順序）。切換頁簽只改派既有工作階段的格位
    // （ChannelManager.ReconcileAsync），不拆除不在畫面上的頻道，錄影因此不會中斷。

    /// <summary>目前頁簽要顯示的頻道；「全部」為整份清單，群組則為其成員（依群組順序）。</summary>
    private IReadOnlyList<ChannelInfo> WallChannels()
    {
        if (_activeGroupId is not long groupId || _groups is null)
        {
            return _channelList;
        }

        var byId = _channelList.ToDictionary(c => c.Id);
        return _groups.ListChannelIds(groupId)
            .Where(byId.ContainsKey)
            .Select(id => byId[id])
            .ToList();
    }

    /// <summary>重建監控中心上方的群組頁簽，並依 <see cref="_activeGroupId"/> 還原選取。</summary>
    /// <remarks>
    /// 群組被刪除而目前頁簽指向它時，退回「全部」頁簽，否則 <see cref="WallChannels"/> 會
    /// 永遠回傳空清單（監看牆空白卻沒有任何錯誤）。
    /// </remarks>
    private void ReloadGroupTabs()
    {
        if (_groups is null || GroupTabs is null)
        {
            return;
        }

        _rebuildingTabs = true;
        try
        {
            GroupTabs.Items.Clear();
            // 台數取自資料庫而不是 _channelList：載入初期頁簽先於頻道清單建立
            // （這裡在 OnLoaded 的 RefreshChannelList 之前跑過一次），用 _channelList
            // 會讓每個頁籤都顯示 0。過濾「已不存在的頻道」與 WallChannels 同一口徑。
            var dbChannels = _channels?.List() ?? [];
            var knownIds = dbChannels.Select(c => c.Id).ToHashSet();
            var all = new TabItem { Header = TabHeader(Localizer.T("Main.GroupAll"), dbChannels.Count), Tag = (long?)null };
            GroupTabs.Items.Add(all);
            foreach (var group in _groups.List())
            {
                var count = _groups.ListChannelIds(group.Id).Count(knownIds.Contains);
                GroupTabs.Items.Add(new TabItem { Header = TabHeader(group.Name, count), Tag = (long?)group.Id });
            }

            var target = GroupTabs.Items.OfType<TabItem>().FirstOrDefault(t => (long?)t.Tag == _activeGroupId) ?? all;
            GroupTabs.SelectedItem = target;
            _activeGroupId = target.Tag as long?;

            // 鏡像牆的來源清單是同一份群組（它可以把第二螢幕固定在某一組）。群組被改名／刪除後
            // 不重送，第二螢幕上的來源鈕會顯示一個已經不存在的名字，而且再也切不回來。
            foreach (var mirror in _mirrors)
            {
                mirror.SetSources(MirrorSources(), mirror.SourceGroupId);
                mirror.SetChannels(MirrorChannels(mirror));

                // 群組被刪除時來源可能正好指著它：SetSources 會退回「跟隨主牆頁簽」，但設定裡
                // 還留著那個 id，下次開窗會再退回一次（而畫面已經正確）。一併寫回才不會有兩種說法。
                if (mirror.SourceGroupId is null && _store is not null)
                {
                    new SettingsRepository(_store).Set(MirrorKey(mirror.Index, "group"), FollowTabSource);
                }
            }
        }
        finally
        {
            _rebuildingTabs = false;
        }
    }

    /// <summary>頁籤標題：名稱＋台數。台數讓「該用幾分割」一目了然——64 分割看 2 台的群組
    /// 是浪費，也是先前「群組 2 台用 4 分割、切換後空格串畫面」案例的根源之一。</summary>
    private static string TabHeader(string name, int count)
        => name + string.Format(Localizer.T("Main.TabCountFormat"), count);

    private async void OnGroupTabChanged(object sender, SelectionChangedEventArgs e)
    {

        // 建樹期間的事件一律忽略（與 OnLayoutChanged 同一個原因：後半段的具名元素還沒建立）。
        if (!IsLoaded)
        {
            return;
        }
        // ReloadGroupTabs 重建頁簽時會觸發本事件；那時 _activeGroupId 已直接設定，不需再切。
        if (_rebuildingTabs || GroupTabs.SelectedItem is not TabItem tab)
        {
            return;
        }

        var groupId = tab.Tag as long?;
        if (groupId == _activeGroupId)
        {
            return;
        }

        // 離開目前頁簽前先記住它的格數，切過去才知道要還原多少格。
        _layoutPrefs.Remember(_activeGroupId, CurrentCellCount());
        _activeGroupId = groupId;

        var targetIndex = LayoutIndexForCells(TabCellCount(groupId));
        if (LayoutCombo.SelectedIndex != targetIndex)
        {
            // 改佈局會觸發 OnLayoutChanged：重建格位、依新頁簽改派工作階段，並保存格數。
            LayoutCombo.SelectedIndex = targetIndex;
        }
        else
        {
            // 格數不變（下拉不會變更）：仍需重新改派並保存「最後停留頁簽」。
            SaveLayoutPreference();
            await ApplyWallAsync();
        }
    }

    /// <summary>依目前頁簽改派既有工作階段到格位；不重連、不中斷錄影。回傳新建立的工作階段數。</summary>
    /// <param name="startIndex">
    /// 首格要顯示的頻道序（F11 展開單格時從那一台開始）；一般切頁簽／改佈局為 0。
    /// </param>
    /// <remarks>
    /// 切頁簽與改佈局都必須走這裡。兩條路各自實作一次的代價已經出現過：改佈局那條漏了
    /// <see cref="ClearCellsBeyondChannels"/>，於是「群組只有 2 台但用 4 分割」的頁簽在
    /// 切換後，空格會留著上一頁簽攝影機的畫面。
    /// </remarks>
    private async Task<int> ApplyWallAsync(int startIndex = 0)
    {
        var wall = WallChannels();
        var created = 0;

        if (_manager is { } mgr && _monitoring && wall.Count > 0)
        {
            await _reconcileGate.WaitAsync();
            try
            {
                created = await mgr.ReconcileAsync(wall, startIndex, CurrentCellCount());
            }
            finally
            {
                _reconcileGate.Release();
            }
        }

        // 群組／佈局看不到的格子一律清掉：那裡還留著上一輪的影格，看起來像「空格串到別支攝影機」。
        ClearCellsBeyondChannels(wall.Count);
        UpdateBadges();
        UpdateFooter();
        UpdateQuickBarSelection();

        // 換頁簽／換群組／換佈局都可能換掉正在播的那一台；聲音必須跟著走。
        await EnforceAudioVisibilityAsync();
        return created;
    }

    /// <summary>
    /// 把「仍沿用裝置名稱」的頻道補成格位預設名（第一格攝影機01、第二格攝影機02…）並寫回資料庫。
    /// </summary>
    /// <remarks>
    /// 症狀：ONVIF 精靈等來源帶進來的是裝置名稱，監看牆上滿是「IPC-1234」之類的名字，操作員認不出機位。
    /// 只補「從未命名過、名稱仍等於裝置名稱」的頻道，補過一次之後名稱就屬於這台攝影機、不再自動變動；
    /// 既有的「攝影機NN」與操作員自取的名稱一律保留，拖曳調順序時名稱才能跟著攝影機搬（見 M266）。
    /// </remarks>
    private bool NormalizeDefaultChannelNames()
    {
        if (_channels is null || _channelList.Count == 0)
        {
            return false;
        }

        var format = Localizer.T("Channels.DefaultName");
        var deviceNames = new DeviceRepository(_store!, new AuditLogRepository(_store!))
            .List()
            .ToDictionary(d => d.Id, d => d.Name);

        var plan = ChannelNaming.ReassignDefaultNames(
            _channelList.Select(c => (c.Name, IsDefault: IsDefaultChannelName(c, deviceNames))).ToList(),
            format);

        var changed = false;
        for (var i = 0; i < _channelList.Count; i++)
        {
            if (plan[i] is string renamed)
            {
                RenameChannel(_channelList[i], renamed);
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// 是否為「沿用的裝置名稱」：只有從未命名過、名稱仍等於其綁定裝置名稱的頻道才會被自動命名。
    /// </summary>
    /// <remarks>
    /// 刻意不再把既有的「攝影機NN」視為可自動命名：名稱屬於攝影機，拖曳調順序時名稱要跟著攝影機搬，
    /// 若每次載入都依格位重新編號，操作員排好的順序下次開啟就被改回去（見 M266）。
    /// </remarks>
    private static bool IsDefaultChannelName(ChannelInfo channel, IReadOnlyDictionary<int, string> deviceNames)
    {
        return channel.DeviceId is int deviceId
            && deviceNames.TryGetValue(deviceId, out var deviceName)
            && ChannelNaming.CarriesDeviceName(channel.Name, deviceName);
    }

    /// <summary>只改名稱，其餘欄位原值帶回（<see cref="ChannelRepository.Update"/> 覆寫整列）。</summary>
    private void RenameChannel(ChannelInfo channel, string name)
    {
        _channels!.Update(new ChannelInfo
        {
            Id = channel.Id,
            DeviceId = channel.DeviceId,
            Name = name,
            MainStreamUrl = channel.MainStreamUrl,
            SubStreamUrl = channel.SubStreamUrl,
            Codec = channel.Codec,
            AudioEnabled = channel.AudioEnabled,
            AudioEncoder = channel.AudioEncoder,
            MotionEnabled = channel.MotionEnabled,
            MotionSensitivity = channel.MotionSensitivity,
            MotionMask = channel.MotionMask,
            RecordingMode = channel.RecordingMode,
            Enabled = channel.Enabled,
            DisplayCell = channel.DisplayCell,
            ListenEnabled = channel.ListenEnabled,
            TalkEnabled = channel.TalkEnabled,
        });
    }

    /// <summary>只改指定格位，其餘欄位原值帶回（<see cref="ChannelRepository.Update"/> 覆寫整列）。</summary>
    private void UpdateChannelDisplayCell(ChannelInfo channel, int? displayCell)
    {
        _channels!.Update(new ChannelInfo
        {
            Id = channel.Id,
            DeviceId = channel.DeviceId,
            Name = channel.Name,
            MainStreamUrl = channel.MainStreamUrl,
            SubStreamUrl = channel.SubStreamUrl,
            Codec = channel.Codec,
            AudioEnabled = channel.AudioEnabled,
            AudioEncoder = channel.AudioEncoder,
            MotionEnabled = channel.MotionEnabled,
            MotionSensitivity = channel.MotionSensitivity,
            MotionMask = channel.MotionMask,
            RecordingMode = channel.RecordingMode,
            Enabled = channel.Enabled,
            DisplayCell = displayCell,
            ListenEnabled = channel.ListenEnabled,
            TalkEnabled = channel.TalkEnabled,
        });
    }

    /// <summary>頻道清單的內容簽章（id／名稱／碼流位址／啟用／指定格／錄影模式）。</summary>
    private static string ChannelSignature(IReadOnlyList<ChannelInfo> channels)
        => string.Join('\n', channels.Select(c =>
            $"{c.Id}|{c.Name}|{c.MainStreamUrl}|{c.SubStreamUrl}|{c.Enabled}|{c.DisplayCell}|{c.RecordingMode}"));

    /// <summary>
    /// 子視窗（設定中心→頻道／攝影機管理）關閉後重載頻道清單；清單有新增、刪除或修改時
    /// 重新連線並讓排程器接手，讓新頻道立即出現在監看區，不必重啟程式。
    /// </summary>
    /// <remarks>
    /// 頻道是在子視窗內建立的，而子視窗關閉時主視窗過去只更新了清單（<see cref="RefreshChannelList"/>）、
    /// 沒有重新連線，新頻道會一直停在「未連線」，操作員必須關掉整個程式再開才看得到。這裡比對清單簽章，
    /// 只有真的變動才重新連線：<see cref="ChannelManager.ConnectAsync"/> 會先拆除舊工作階段再重建，
    /// 若對每次關閉（例如事件中心）都做，會讓所有攝影機錄影短暫中斷，故必須先比對。
    /// </remarks>
    private async Task ReloadChannelsIfChangedAsync()
    {
        if (_channels is null || _manager is null)
        {
            return;
        }

        // 群組可能在頻道管理視窗內被新增／改名／刪除；先重建頁簽（刪掉目前群組會退回「全部」）。
        var tabBefore = MonitorLayoutPrefs.TabKey(_activeGroupId);
        ReloadGroupTabs();

        var before = ChannelSignature(_channelList);
        RefreshChannelList();

        // 現場收音的開關不在頻道簽章裡（改一個勾不該讓每台都重連），所以要單獨同步：
        // 只有「勾被打開／取消的那一台」重啟自己的解碼連線，圖示立即出現或消失。
        await SyncListenSettingsAsync();

        // 目前的群組被刪除而退回「全部」時，格數要換回「全部」頁簽記住的，否則監看牆會沿用
        // 已刪群組的格數（重開也一樣）。改下拉＝走 OnLayoutChanged，重建格位並保存偏好。
        if (MonitorLayoutPrefs.TabKey(_activeGroupId) != tabBefore)
        {
            var tabIndex = LayoutIndexForCells(TabCellCount(_activeGroupId));
            if (LayoutCombo.SelectedIndex != tabIndex)
            {
                LayoutCombo.SelectedIndex = tabIndex;
            }
        }

        if (ChannelSignature(_channelList) == before)
        {
            // 頻道本身沒變，但群組成員歸屬可能改了；目前若在某個群組頁簽就重套用一次。
            if (_activeGroupId is not null)
            {
                await ApplyWallAsync();
            }

            return;
        }

        // 頻道集合已改變（新增／刪除／改名）：快照可能指向已不存在的頻道，整疊清空。
        _cellOrderHistory.Clear();
        UpdateUndoCellOrderButton();

        // 空清單（頻道被刪光）時 AutoStartMonitoringAsync 會直接返回、不拆既有工作階段，
        // 故這裡明確斷線，否則已刪除的頻道仍會繼續串流與錄影。
        if (_channelList.Count == 0)
        {
            await _manager.DisconnectAllAsync();
            _monitoring = false;
            RecBadge.Visibility = Visibility.Collapsed;

            // 頻道被刪光：聲音的來源已經不存在，開關不能停在「按下」的狀態。
            await StopAudioAsync();
        }
        else
        {
            // 重用開機路徑：重建工作階段、套用顯示碼流政策，並讓排程器立即接手新頻道的錄影。
            await AutoStartMonitoringAsync();
        }

        // 重新連線只會重畫還存在的格位；被刪除的頻道其最後一張影格仍留在該格 Image.Source 上，
        // 必須明確清掉，否則監控中心會一直殘留已刪除攝影機的畫面。
        ClearCellsBeyondChannels();

        // 頻道被刪之後正在播的那台可能已經不在畫面上；這裡沒有群組頁簽時不會經過
        // ApplyWallAsync，所以要自己裁決一次（否則聲音會在沒有圖示的畫面外繼續播）。
        await EnforceAudioVisibilityAsync();

        // ConnectAsync 把所有頻道都派到格位；若目前在某個群組頁簽，需再依該群組重派一次。
        if (_activeGroupId is not null)
        {
            await ApplyWallAsync();
        }

        UpdateFooter();
        HintText.Text = Localizer.T("Main.ChannelsReloaded");
    }

    /// <summary>清掉「目前沒有頻道」的格位（索引 ≥ 頻道數）的殘影，還原成離線狀態。</summary>
    /// <remarks>
    /// 頻道被刪光時這裡等同於把全部格子清空。之所以不能只靠 <see cref="AutoStartMonitoringAsync"/>：
    /// 重新連線只對還存在的頻道重建工作階段，多出來（或已被刪除）的格子不會被重畫，
    /// 最後一張影格就凍在畫面上，看起來像攝影機還在。
    /// </remarks>
    private void ClearCellsBeyondChannels(int? wallCount = null)
    {
        // 預設以「全部頻道」為界（重新載入路徑）；切到群組頁簽時改以該群組的成員數為界，
        // 否則群組看不到的頻道其最後一張影格會留在格子上。
        var bound = wallCount ?? _channelList.Count;
        for (var i = bound; i < MaxCells; i++)
        {
            if (_cellImages[i] is null)
            {
                continue;
            }

            _bitmap[i] = null;
            _cellChannel[i] = null;
            _cellStates[i] = RtspState.Stopped;
            _cellResolution[i] = null;
            _cellMeters[i].Clear();
            // 走統一投影途徑：空格顯示 Disable 佔位圖且不留「未連線」文字。
            ApplyCellState(i, RtspState.Stopped);
            CellOverlay(i)?.Children.Clear();
            _cellAudioIcons[i].Text = string.Empty;
            _cellAudioIcons[i].Visibility = Visibility.Collapsed;
            _cellTalkIcons[i].Text = string.Empty;
            _cellTalkIcons[i].Visibility = Visibility.Collapsed;
            // 沒有頻道的格子不留燈：一顆孤零零的紅點會讓操作員以為那格還在錄。
            _cellModeDots[i].Fill = null;
            _cellModeDots[i].Visibility = Visibility.Collapsed;
            // §44：空格也不留碼流小標。
            if (_cellStreamTags[i] is { } emptyTag)
            {
                emptyTag.Visibility = Visibility.Collapsed;
            }
        }
    }

    /// <summary>
    /// 開機全自動啟動：連線全部已設定頻道（顯示格之外的頻道僅背景串流），
    /// 並立即讓排程器對全時錄影頻道啟動錄影，不必等 30 秒的第一次輪詢。
    /// </summary>
    /// <remarks>
    /// 頻道清單與手動連線／錄影按鈕已自監控中心移除，改由本方法在載入後自動執行；
    /// 授權與排程閘門仍在 <see cref="RecordingScheduler"/> 內生效，這裡不繞過。
    /// </remarks>
    private async Task AutoStartMonitoringAsync()
    {
        if (_manager is null || _channelList.Count == 0)
        {
            return;
        }

        try
        {
            // 連線全部頻道；cell 索引超過顯示格數的頻道仍會串流（僅不顯示），其影像事件由 UI 端防護界線丟棄。
            await _manager.ConnectAsync(_channelList, 0, _channelList.Count);
            _monitoring = _manager.HasActiveSessions;
            UpdateAiPolicy();
            UpdateFooter();

            if (_scheduler is not null)
            {
                await _scheduler.ReconcileAsync();
            }
        }
        catch (Exception)
        {
            // 自動啟動失敗不應讓主視窗崩潰；下一次（排程／重新載入）仍會再嘗試。
        }
    }

    /// <summary>
    /// 建立頻道管理器並接好事件。抽成方法讓設定中心切換錄影磁碟時能重建一個指向新根目錄的
    /// 管理器（舊工作階段在 <see cref="OnRecordingsRootChangedAsync"/> 內先拆除）。
    /// </summary>
    private ChannelManager CreateManager()
    {
        // 現場收音的取樣率跟著播放裝置（先探測、寫進 ffmpeg 參數），兩邊不一致就會忽快忽慢。
        var manager = new ChannelManager(
            _store!, _recordingsRoot, Path.Combine(_dataRoot, "snapshots"), DetectionModelResolver.TryResolve(),
            audioSampleRateProvider: () => WaveOutPlayer.ProbeSampleRate() ?? AudioStreamReceiver.DefaultSampleRate);
        manager.FrameArrived += (_, e) => OnCellFrame(e.Cell, e.ChannelId, e.Frame);
        manager.AiDetections += OnManagerAiDetections;
        manager.MotionSignal += (_, e) => OnMotionSignal(e.Cell, e.Ratio);
        manager.MotionEnded += (_, e) => OnMotionEnded(e.ChannelId);
        manager.CellMappingChanged += (_, e) => OnCellMappingChanged(e.Cell, e.ChannelId);
        manager.StateChanged += (_, e) => OnCellState(e.Cell, e.Channel.Id, e.State);
        manager.HealthRestart += (_, e) =>
            // 來自健康檢查 timer 執行緒，不能直接寫 UI。
            Dispatcher.BeginInvoke(
                new Action(() => HintText.Text = string.Format(Localizer.T("Main.LiveTimeoutReconnect"), e.Channel.Name)),
                DispatcherPriority.Background);
        manager.AlarmEvent += (_, e) => RouteAlarm(e.Record);

        // 牆上「手動錄影」的錄影機掛在工作階段上，與排程器是兩條獨立路徑；兩邊的停滯都要
        // 反映到同一組紅線。只接排程器的話，手動錄影失敗時格位看起來一切正常。
        manager.RecordingStalled += OnRecordingStalled;
        manager.RecordingResumed += OnRecordingResumed;
        return manager;
    }

    /// <summary>
    /// 建立錄影排程器。isCellRecording 讀 <c>_manager</c> 欄位（而非捕捉當下實例），
    /// 切換磁碟重建管理器後排程器仍會問到最新的管理器。
    /// </summary>
    private RecordingScheduler CreateScheduler()
    {
        // 錄影擁有者仲裁（M321，§11.1 進程分離）：桌面為較低優先序角色，Headless 服務在線時退為待命。
        // 每輪調和續約；未持有者不開新錄影，且會收掉既有錄影機，把錄影交還服務，避免重複錄影。
        _recordingOwnership = RecordingOwnership.CreateDesktop(_store!);
        var scheduler = new RecordingScheduler(
            _store!,
            _recordingsRoot,
            isCellRecording: ch => _manager!.IsRecording(ch),
            // 磁碟滿策略（§11.1）：可用空間低於寫入門檻時，**先淘汰最舊的錄影**再決定要不要
            // 停新錄。純查詢版（DiskPressureCoordinator.ShouldStopNewRecording）只在每小時的
            // 保留迴圈刪檔，磁碟一滿就整台機器停止錄影直到下一輪（現場實測 39 分鐘）。
            // 以目前錄影根目錄即時判斷（每次調和重算），切換磁碟後下一個週期即依新根判斷。
            diskFull: () => _diskRelief.ShouldStopNewRecording(_store!, _recordingsRoot),
            // 錄影心跳寫進資料根目錄（M320）；與 Headless Agent 的 WatchdogWorker 共用同一份。
            heartbeatRoot: ResolveDataRoot(),
            ownsRecording: () => _recordingOwnership!.AcquireOrRenew(DateTime.UtcNow));
        // 排程/巡邏心跳來自背景執行緒，HintText 必須回 UI 執行緒改。
        scheduler.Activity += (_, msg) => Dispatcher.BeginInvoke(new Action(() => HintText.Text = msg));
        scheduler.RecordingStalled += OnRecordingStalled;
        scheduler.RecordingResumed += OnRecordingResumed;
        return scheduler;
    }

    /// <summary>
    /// 設定中心切換錄影磁碟後立即套用（不重啟）：拆除舊排程器與管理器、以新根目錄重建並重新連線。
    /// 舊錄影以絕對路徑留在原磁碟仍可回放；配額清理由主清理迴圈與設定中心的已知根清單接手。
    /// </summary>
    private async Task OnRecordingsRootChangedAsync(string newRoot)
    {
        _recordingsRoot = newRoot;

        var oldScheduler = _scheduler;
        _scheduler = null;
        if (oldScheduler is not null)
        {
            await oldScheduler.StopAllAsync();
            oldScheduler.Dispose();
        }

        await DisconnectAllAsync();
        if (_manager is { } oldManager)
        {
            // 走非同步釋放：這裡在 UI 執行緒上，同步版本會把介面卡住好幾秒（每條連線各自
            // 等 ffmpeg 收尾），而切換磁碟不該讓畫面凍住。
            await oldManager.DisposeAsync();
        }

        _manager = CreateManager();
        _scheduler = CreateScheduler();

        await AutoStartMonitoringAsync();
        HintText.Text = Localizer.T("Main.RecordingsRootChanged");
    }

    private static string FormatBytes(long bytes) => bytes >= 1024d * 1024 * 1024
        ? $"{bytes / 1024d / 1024 / 1024:0.#}GB"
        : $"{bytes / 1024d / 1024:0.#}MB";

    /// <summary>
    /// 提示列只帶 <c>頻道\日期\小時</c> 三段。
    /// 完整路徑太長會把提示列擠爆，而磁碟代號與根目錄對操作員沒有意義；
    /// 三段剛好是他能在檔案總管裡找到那個資料夾所需的最少資訊。
    /// </summary>
    private static string ShortFolderLabel(string folder)
    {
        var parts = folder.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 3
            ? folder
            : string.Join(Path.DirectorySeparatorChar, parts[^3..]);
    }

    /// <summary>每小時執行一次配額清理與 tmp 隔離、快照過期清理（設定每圈重讀）。</summary>
    private async Task RunRetentionLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                // 每圈重讀目前錄影根目錄與曾用過的舊根：設定中心切換磁碟後，清理才會改認新根，
                // 且舊根上的既有錄影仍可汰除（見 RetentionService 建構子）。
                var settings = new SettingsRepository(_store!);
                var service = new RetentionService(
                    _segRepo!,
                    _recordingsRoot,
                    new LegalHoldRepository(_store!),
                    RecordingStorage.ParseKnownRoots(settings.Get(RecordingStorage.KnownRootsSettingKey)));
                RunScheduledBackup();

                // 配額汰除 ＋ 暫存隔離 ＋ 快照汰除 ＋ 中繼資料保管期限，串成同一次執行（與 Headless
                // Agent 的 RetentionWorker 共用）。這些表過去從不隨時間汰除；桌面內嵌的 Web 主機
                // 又不掛背景保留服務（見 WebHost），所以桌面部署下它們只會一直長大。
                var alarmDays = (int)settings.GetDoubleOrDefault(MetadataRetentionPruner.AlarmDaysKey, MetadataRetentionPruner.DefaultDays);
                var auditDays = (int)settings.GetDoubleOrDefault(MetadataRetentionPruner.AuditDaysKey, MetadataRetentionPruner.DefaultDays);
                var accessDays = (int)settings.GetDoubleOrDefault(MetadataRetentionPruner.DoorEventDaysKey, MetadataRetentionPruner.DefaultAccessDays);
                // 換到執行緒池：這一圈會走檔案 I/O，還會對「救回的暫存段」算 SHA-256
                //（一段 60 秒的錄影是幾十 MB）。在 UI 執行緒上做的話，開程式時畫面會凍住
                // 好幾秒，而操作員正好在這時候要把畫面拖上監看牆。
                var sweep = await Task.Run(() => RetentionCoordinator.Run(
                    _store!,
                    service,
                    Path.Combine(_dataRoot, "snapshots"),
                    quotaBytes: 0,   // 空間治理改由磁碟保留空間（min_free 壓力汰除）接手
                    ReadSnapshotDays(),
                    alarmDays,
                    auditDays,
                    DateTime.UtcNow,
                    _segRepo,
                    HourlyMergePolicy.Read(_store!),
                    accessDays: accessDays));

                var hintParts = new List<string>();
                if (sweep.RecoveredTmp > 0)
                {
                    // 中斷收尾的段已救回：操作員需要知道「剛才那段其實還在」，否則他會以為錄影掉了。
                    hintParts.Add(string.Format(Localizer.T("Main.RecoveredInterruptedSegments"), sweep.RecoveredTmp));
                }

                if (sweep.DeletedSegments > 0)
                {
                    hintParts.Add(string.Format(Localizer.T("Main.CleanupRemovedSegments"), sweep.DeletedSegments, FormatBytes(sweep.FreedBytes)));
                }

                if (sweep.PurgedTmp > 0)
                {
                    hintParts.Add(string.Format(Localizer.T("Main.CleanupPurgedTmp"), sweep.PurgedTmp));
                }

                if (sweep.SnapshotDeletedFiles > 0)
                {
                    hintParts.Add(string.Format(Localizer.T("Main.CleanupPurgedSnapshots"), sweep.SnapshotDeletedFiles, FormatBytes(sweep.SnapshotFreedBytes)));
                }

                if (sweep.MergedHours > 0)
                {
                    // 合併會重寫檔案與索引列：操作員必須知道「檔案變了」，否則對備份清單、
                    // 檔案數量對帳時會以為程式亂刪檔。
                    hintParts.Add(string.Format(
                        Localizer.T("Main.MergedHourlySegments"),
                        sweep.MergedHours,
                        sweep.MergedDeletedFiles));
                }

                if (sweep.PressureDeletedSegments > 0)
                {
                    // 壓力汰除：磁碟低於寫入門檻時自動淘汰最舊錄影。不講的話操作員會以為
                    // 程式「自己開始刪檔」，必須說清楚是磁碟空間不足驅動的。
                    hintParts.Add(string.Format(
                        Localizer.T("Main.PressureDeletedSegments"),
                        sweep.PressureDeletedSegments,
                        FormatBytes(sweep.PressureFreedBytes)));
                }

                if (sweep.MergedFailedHours > 0 && sweep.MergeFailures is { Count: > 0 })
                {
                    // 合併失敗在舊版完全隱形：檔案數沒變少、日誌乾淨、也沒有任何提示。
                    // 一個小時一直失敗就是「它永遠不會被併起來」（實測現場 33/59 個可合併小時），
                    // 所以要在提示列說出來，並指出一個具體資料夾讓操作員查得到。
                    hintParts.Add(string.Format(
                        Localizer.T("Main.HourlyMergeFailed"),
                        sweep.MergedFailedHours,
                        ShortFolderLabel(sweep.MergeFailures[0].FolderPath)));
                }

                if (sweep.PressureStillCritical)
                {
                    hintParts.Add(Localizer.T("Main.PressureExhausted"));
                }

                if (hintParts.Count > 0)
                {
                    HintText.Text = string.Format(Localizer.T("Main.FreeSpaceCleanup"), string.Join("、", hintParts));
                }

                // 錄影完整性自我檢查（§11.1 寫盤保護）：與 Headless Agent 走同一入口，每圈抽查少數
                // 已封檔區段，把損壞／遺失寫進稽核。只記錄、不改狀態也不刪檔（見 MediaIntegrityChecker）：
                // 改了 status 會讓壞段退出用量統計與汰除候選，反而變成刪不掉的孤兒。
                try
                {
                    MediaIntegrityCoordinator.RunConfigured(_store!, DateTime.UtcNow);
                }
                catch (Exception)
                {
                    // 檢查失敗（ffprobe 暫時不可用、庫被鎖）不影響監看主線，下一圈再試。
                }

                // 段長修正：改動前的索引把「行程活多久」記成段長，Windows 睡眠或校時一次就是幾千秒，
                // 時間軸因此出現幾小時的色塊、方向鍵跳到沒有影像的地方。既有的列不會自己變好，
                // 所以用檔案自己的長度一批一批改回來（游標記在 app_settings，掃完一次就停）。
                try
                {
                    SegmentDurationRepairCoordinator.RunConfigured(_store!, DateTime.UtcNow);
                }
                catch (Exception)
                {
                    // 同上：探測失敗或庫被鎖只在下一圈重試，不影響監看。
                }

                // 失敗原因回填：新版的 corrupt 段會帶原因，舊版留下的 200 多列只有狀態。
                // 把它們與 recording.stalled 稽核接起來（窗距由稽核的 failures 推導），
                // 歷史時間軸上的洞才有得解釋。一次性掃描，掃完游標寫 -1。
                try
                {
                    SegmentFailureReasonBackfillCoordinator.RunConfigured(_store!, DateTime.UtcNow);
                }
                catch (Exception)
                {
                    // 稽核讀取失敗或庫被鎖：下一圈再試，不影響監看主線。
                }

                // 索引對帳：把「索引說有、磁碟上沒有」的段標成 missing。
                // 完整性檢查刻意不改狀態（見 MediaIntegrityChecker），所以外部刪檔或磁碟換掉之後，
                // 回放清單、日曆與用量統計還會照著索引顯示，點下去才失敗——這裡才是修正索引的地方。
                // 與 Headless Agent 共用入口，兩個部署模式的行為才會一致。
                try
                {
                    SegmentReconcileCoordinator.RunConfigured(_store!, DateTime.UtcNow);
                }
                catch (Exception)
                {
                    // 單輪對帳失敗（磁碟忙碌、庫被鎖）不影響監看主線，下一圈再試。
                }

                // 磁碟滿策略（§11.1）：可用空間低於寫入門檻才是需要立即處置的狀態——
                // 此時已暫停開新錄影並保全既有證物，必須在提示列明確告知。
                // >85% 僅代表偏高但仍可正常錄影，RunConfigured 仍會在等級改變時寫稽核，
                // 不在提示列打擾操作員，避免「其實還在錄」卻被誤會成故障。
                try
                {
                    var level = DiskPressureCoordinator.RunConfigured(_store!, _recordingsRoot, DateTime.UtcNow);
                    if (level == DiskPressureLevel.Critical)
                    {
                        HintText.Text = Localizer.T("Main.DiskCriticalSpace");
                    }
                }
                catch (Exception)
                {
                    // 讀不到磁碟狀態不影響監看主線，下一圈再試。
                }

                // 磁碟健康（S.M.A.R.T.）：與「磁碟滿了」不同的一件事——硬碟要壞了要換碟，
                // 不是清檔。同樣只在等級改變時寫稽核（與 Agent 共用入口），並在提示列讓
                // 操作員當下看到：等到回放讀不出來才發現，往往已經少了好幾天的錄影。
                try
                {
                    var health = DiskHealthCoordinator.RunConfigured(_store!, _recordingsRoot, DateTime.UtcNow);
                    if (health.Worst == DiskHealthLevel.Failing)
                    {
                        HintText.Text = Localizer.T("Main.DiskHealthFailing");
                    }
                    else if (health.Worst == DiskHealthLevel.Warning)
                    {
                        HintText.Text = Localizer.T("Main.DiskHealthWarning");
                    }
                }
                catch (Exception)
                {
                    // 健康查詢讀不到（非管理員、控制器不外露）不影響監看主線。
                }
            }
            catch (Exception)
            {
                // 清理失敗不影響監看主線
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(1), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>排程備份（§14.4）：讀 backup.enabled/target/interval_hours，距 backup.last_run 達間隔時背景執行；無目標設定跳過。</summary>
    private void RunScheduledBackup()
    {
        if (_store is null)
        {
            return;
        }

        var settings = new SettingsRepository(_store);
        if (settings.Get("backup.enabled") != "1")
        {
            return;
        }

        var target = settings.Get("backup.target");
        if (string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        var hours = settings.GetDoubleOrDefault("backup.interval_hours", 24);
        if (hours <= 0)
        {
            hours = 24;
        }

        var lastRaw = settings.Get("backup.last_run");
        var last = string.IsNullOrWhiteSpace(lastRaw)
            ? DateTime.MinValue
            : SqliteStore.FromIso(lastRaw);
        if (DateTime.UtcNow - last < TimeSpan.FromHours(hours))
        {
            return;
        }

        settings.Set("backup.last_run", SqliteStore.Iso(DateTime.UtcNow)); // 先記錄，防失敗熱循環
        var source = _recordingsRoot;
        _ = Task.Run(() =>
        {
            try
            {
                var result = new BackupService(_store).Run(source, target);
                var text = result.Failed == 0
                    ? string.Format(Localizer.T("Main.BackupDoneOk"), result.Copied, FormatBytes(result.CopiedBytes))
                    : string.Format(Localizer.T("Main.BackupDoneRetry"), result.Copied, result.Failed);
                Dispatcher.BeginInvoke(() => HintText.Text = text);
            }
            catch (Exception ex)
            {
                Dispatcher.BeginInvoke(() => HintText.Text = string.Format(Localizer.T("Main.BackupFailed"), ex.Message));
            }
        });
    }

    /// <summary>快照保留天數：app_settings["snapshots.retention_days"] → HELIVMS_SNAPSHOT_DAYS → 30。</summary>
    private int ReadSnapshotDays()
    {
        if (_store is not null)
        {
            var fromDb = new SettingsRepository(_store).GetDoubleOrDefault(RetentionCoordinator.SnapshotDaysKey, -1);
            if (fromDb > 0)
            {
                return (int)fromDb;
            }
        }

        var raw = Environment.GetEnvironmentVariable("HELIVMS_SNAPSHOT_DAYS");
        if (!string.IsNullOrWhiteSpace(raw) &&
            double.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0)
        {
            return (int)v;
        }

        return RetentionCoordinator.DefaultSnapshotDays;
    }

    private async void OnLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        // XAML 建樹時，版面下拉在宣告處就設了 SelectedIndex，SelectionChanged 於是在
        // InitializeComponent 途中就觸發——那一刻位於它之後的具名元素（頁尾的 StatusText 等）
        // 還沒建立。實際症狀：每次啟動都在 UpdateFooter 擲 NullReferenceException 並寫進
        // helivms-crash.log，而畫面上只有「第一次的牆面配置沒跑完」這種看不出來的差異。
        // 正式套用一律發生在 OnLoaded（ApplyLayoutPreference）之後，所以直接忽略建樹期間的事件。
        if (!IsLoaded)
        {
            return;
        }

        // 佈局下拉最底是「復原」項目，不是佈局：選到它先還原成上一個佈局索引，再執行復原，
        // 否則會被當成一種（不存在的）格數套用。
        if (ReferenceEquals(LayoutCombo.SelectedItem, LayoutItemUndo))
        {
            _restoringLayoutSelection = true;
            LayoutCombo.SelectedIndex = _lastLayoutIndex;
            _restoringLayoutSelection = false;
            UndoCellOrder();
            return;
        }

        // 上面把下拉還原時會再進來一次：忽略那一次，別重跑佈局套用。
        if (_restoringLayoutSelection)
        {
            return;
        }

        _lastLayoutIndex = LayoutCombo.SelectedIndex;

        _expandInProgress = false;

        // 切換分割時跳台序列回到開頭，避免沿用舊分割的步進位置。
        _wallSequenceIndex = 0;

        // F11 展開指定格時，要把「聚焦到哪一格」交給這裡處理；手動選格子時為 -1（從頭開始）。
        var startIndex = _pendingSingleCell;
        _pendingSingleCell = -1;

        RebuildCells();
        SaveLayoutPreference();

        // 擴大佈局（例如 1 格 → 4 格）時，先前只顯示過第一格，其餘頻道還沒連線。
        // 原本這裡完全沒處理，於是多出來的格子永遠停在「未連線」。
        // 依目前頁簽取要顯示的頻道（「全部」＝所有頻道，群組＝該組成員），
        // 並走與切頁簽相同的入口：改派、清空格子、更新徽章與聲音都在那裡做一次。
        // （ReconcileAsync 同時重新套用顯示碼流策略：單畫面第 0 格主流、其餘次流。）
        var created = await ApplyWallAsync(startIndex < 0 ? 0 : startIndex);
        if (created > 0)
        {
            HintText.Text = string.Format(Localizer.T("Main.LayoutApplied"), created);
        }
    }

    /// <summary>目前佈局選項對應的目標格數（列×欄由監看區比例自動決定）。</summary>
    private int CurrentCellCount()
    {
        var idx = Math.Clamp(LayoutCombo.SelectedIndex, 0, MaxLayoutIndex);
        return LayoutCellCounts[idx];
    }

    /// <summary>依佈局選項重建動態監看格（每格：影像＋AI 疊加＋狀態文字＋右鍵選單）。</summary>
    private void RebuildCells()
    {
        if (CellGrid is null)
        {
            return;
        }

        var count = CurrentCellCount();
        // 只當字級依據；實際列×欄由 ApplyGridGeometry 依監看區與畫面比例決定。
        var cols = Math.Max(1, (int)Math.Round(Math.Sqrt(count)));
        CellGrid.Children.Clear();
        _cellStatusMenuItems.Clear();
        _osdTimeMenuItems.Clear();
        _cellZoom = 1.0;
        _zoomPanX = 0;
        _zoomPanY = 0;
        _panning = false;
        _panMoved = false;


        for (var i = 0; i < count; i++)
        {
            // 必須把 i 收進每圈各自的區域變數再讓事件委派捕捉。C# 的 for 迴圈變數是單一
            // 變數（不同於 foreach 的逐次複製），委派直接捕捉共用變數 i 會讓所有格子
            // 共用同一個 i；迴圈跑完 i==count，於是點任何一格都放大成同一路（count % 頻道數，
            // 常見為 CH01）——就是「每一格點下去都放大 CH01」的根因。
            var cellIndex = i;
            // Linear（雙線性）而非 WPF 預設的 HighQuality：預設含 MIP-map 的 Fant 重採樣，
            // 在 16 格同時重繪時是純額外成本，而監看是縮小顯示，線性已足夠。
            // 播放／事件中心／抹除預覽都已經是 Linear，只有這裡漏掉。
            var img = new Image { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Linear);
            var overlay = new Canvas
            {
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var text = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = BrOffline,
                FontSize = Math.Max(9, 16 - cols),
                Text = Localizer.T("Main.CellOffline"),
            };
            var badge = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4),
                Padding = new Thickness(7, 2, 7, 2),
                Background = BrBadgeBg,
                Foreground = Brushes.White,
                FontSize = Math.Max(9, 15 - cols),
                Text = string.Empty,
                Visibility = Visibility.Collapsed,
            };
            // 時間 OSD（QC_Live 對齊）：畫面左上疊當下時刻。留在數位縮放層外（與狀態文字、
            // 名稱徽章同一層），放大畫面時刻不會跟著放大跑掉。預設關閉。
            var osdTime = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(6, 4, 6, 4),
                Padding = new Thickness(7, 2, 7, 2),
                Background = BrBadgeBg,
                Foreground = ResolveOsdBrush(),
                FontSize = _osdFontSize,
                Text = string.Empty,
                Visibility = Visibility.Collapsed,
            };
            var audioIcon = new TextBlock
            {
                Padding = new Thickness(7, 3, 7, 3),
                Background = BrBadgeBg,
                Foreground = Brushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                FontSize = Math.Max(10, 16 - cols),
                Text = string.Empty,
                Visibility = Visibility.Collapsed,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            // 喇叭是「點了要播」的按鈕：吃掉事件，別讓它同時觸發格子的選取／拖曳。
            var audioCell = cellIndex;
            audioIcon.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                OnCellAudioIconClicked(audioCell);
            };
            var talkIcon = new TextBlock
            {
                Padding = new Thickness(7, 3, 7, 3),
                Background = BrBadgeBg,
                Foreground = Brushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                FontSize = Math.Max(10, 16 - cols),
                Text = string.Empty,
                Visibility = Visibility.Collapsed,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            // 麥克風（對講）與喇叭並排：喇叭＝聽攝影機，麥克風＝把主機的聲音送過去。
            talkIcon.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                OnCellTalkIconClicked(audioCell);
            };
            // 錄影方式指示燈：右上角。刻意留在數位縮放層外（與狀態文字、名稱徽章同一層），
            // 放大畫面時燈不會跟著放大跑掉，也永遠在看得見的角落。
            var modeDot = new Ellipse
            {
                Width = 11,
                Height = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(6),
                // 深色描邊：畫面可能是整片亮白（車燈、逆光），純色圓點會消失在白底上。
                Stroke = BrBadgeBg,
                StrokeThickness = 1.5,
                Visibility = Visibility.Collapsed,
            };
            // 目前顯示碼流（§44）：右上角、錄影方式燈左邊的「主／次」小標（1 秒跟 UpdateBadges 對齊一次）。
            // 切流視窗看得到碼流，牆上沒有標示——操作員放大看細節前不知道這格現在是主流還是次流。
            var streamTag = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 26, 0),
                Padding = new Thickness(5, 1, 5, 1),
                Background = BrBadgeBg,
                Foreground = Brushes.White,
                FontSize = Math.Max(9, 14 - cols),
                Text = string.Empty,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            var audioStrip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                // 兩顆圖示都收起時面板沒有大小，不會擋住畫面的點擊。
                IsHitTestVisible = true,
            };
            audioStrip.Children.Add(audioIcon);
            audioStrip.Children.Add(talkIcon);
            // 連線狀態色條：底邊 3px（與狀態文字同一組筆刷，見 ApplyCellState）。刻意留在
            // 數位縮放層外——放大畫面時色條不會跟著跑，也永遠貼在看得見的底緣。
            // IsHitTestVisible = false：色條只是顯示，不能吃掉格子的選取／拖曳手勢。
            var stateAccent = new Border
            {
                Height = 3,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = BrLive,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
            };
            // 數位縮放的套用層：影像與 AI 疊加一起變形，狀態文字與頻道徽章留在外層不跟著放大。
            // 疊加框用「顯示中影像」的比例繪製，兩者必須共用同一個 RenderTransform 才會貼在一起。
            var zoomLayer = new Grid();
            zoomLayer.Children.Add(img);
            zoomLayer.Children.Add(overlay);
            if (i == 0)
            {
                _zoomLayer = zoomLayer;
            }

            var inner = new Grid();
            inner.Children.Add(zoomLayer);
            inner.Children.Add(text);
            inner.Children.Add(badge);
            inner.Children.Add(osdTime);
            inner.Children.Add(modeDot);
            inner.Children.Add(streamTag);
            inner.Children.Add(audioStrip);
            inner.Children.Add(stateAccent);

            var border = new Border
            {
                Margin = new Thickness(1),
                Background = BrCellBg,
                BorderBrush = BrCellEdge,
                BorderThickness = new Thickness(1),
                Child = inner,
                // 影像改為 UniformToFill（填滿、必要時裁切）後，AI 疊加畫布可能比格子大，
                // 這裡裁掉溢出部分，避免框線畫到隔壁格。
                ClipToBounds = true,
            };
            // 左鍵：單純點擊走 OnCellClicked（選取／放大）；按住拖曳到別格則調整攝影機順序。
            // 兩個手勢共用同一個左鍵，靠拖曳門檻與放開位置區分（見 OnCellMouseUp）。
            border.MouseLeftButtonDown += (s, e) => OnCellMouseDown(cellIndex, (UIElement)s!, e);
            border.MouseMove += (s, e) => OnCellMouseMove(cellIndex, (UIElement)s!, e);
            border.MouseLeftButtonUp += (s, e) => OnCellMouseUp(cellIndex, (UIElement)s!, e);
            // 單分割時滾輪＝數位縮放；多分割不處理（也不吃掉事件）。
            border.MouseWheel += (_, e) => OnCellMouseWheel(cellIndex, zoomLayer, e);
            var menu = new ContextMenu();
            AddMenuItem(menu, Localizer.T("Main.CtxCellExpand"), OnCtxFullScreen, cellIndex);
            menu.Items.Add(new Separator());
            AddMenuItem(menu, Localizer.T("Main.CtxRecord"), OnCtxRecord, i);
            AddMenuItem(menu, Localizer.T("Snapshot.Capture"), OnCtxSnapshot, i);
            AddMenuItem(menu, Localizer.T("Diag.Menu"), OnCtxDiagnostics, i);
            AddMenuItem(menu, Localizer.T("Main.CtxPtz"), OnCtxPtz, i);
            AddMenuItem(menu, Localizer.T("Main.CtxPlayback"), OnCtxPlaybackChannel, i);
            AddMenuItem(menu, Localizer.T("Main.CtxExport"), OnCtxExportChannel, i);
            AddMenuItem(menu, Localizer.T("Main.CtxEvents"), OnCtxEventsChannel, i);
            AddMenuItem(menu, Localizer.T("Talk.Menu"), OnCtxTalk, i);
            menu.Items.Add(new Separator());
            var statusItem = AddMenuItem(menu, Localizer.T("Monitor.ShowStatus"), OnToggleCellStatus, i);
            statusItem.IsCheckable = true;
            statusItem.IsChecked = _showCellStatus;
            _cellStatusMenuItems.Add(statusItem);
            var osdTimeItem = AddMenuItem(menu, Localizer.T("Monitor.OsdTime"), OnToggleOsdTime, i);
            osdTimeItem.IsCheckable = true;
            osdTimeItem.IsChecked = _osdTimeEnabled;
            _osdTimeMenuItems.Add(osdTimeItem);
            border.ContextMenu = menu;

            _cellImages[i] = img;
            _cellOverlays[i] = overlay;
            _cellTexts[i] = text;
            _cellOsdTime[i] = osdTime;
            _cellBadges[i] = badge;
            _cellModeDots[i] = modeDot;
            _cellStreamTags[i] = streamTag;
            _cellStateAccents[i] = stateAccent;
            _cellAudioIcons[i] = audioIcon;
            _cellTalkIcons[i] = talkIcon;
            _cellBorders[i] = border;

            CellGrid.Children.Add(border);
        }

        ApplyGridGeometry();
        ApplyCellStateAfterRebuild();

        // 這一頁簽實際要顯示的頻道數以外的格子一律清空。少了這一步，改佈局（含切頁簽時
        // 還原該頁簽記住的格數）會走 RebuildCells → ApplyCellStateAfterRebuild，把上一頁簽／
        // 上一種分割留在 _bitmap 與 _cellChannel 裡的殘影重新投影到新格子上：4 分割的群組
        // 只有 2 台，第 3、4 格就「串」著上一頁簽那兩台攝影機的最後一張畫面。
        ClearCellsBeyondChannels(WallChannels().Count);

        // 重建後一定要重新套用時間 OSD：上面建立的是全新的 TextBlock（預設 Collapsed），
        // 少了這一行，切一次分割（4 分割 → 單畫面）或切一次群組頁簽，操作員已經開啟的
        // 時間 OSD 就會全部消失，而右鍵選單還勾著——現場就是這樣回報「時間只有多分割看得到」。
        ApplyOsdTimeVisibility();

        // 頻道快速列跟著目前頁簽的牆序重建（按鈕編號＝牆序，與跳台/改派同一口徑）。
        RebuildQuickBar();
        // 鏡像窗的格位對應跟著目前頁簽重設（前 N 台）。
        foreach (var mirror in _mirrors)
        {
            mirror.SetChannels(MirrorChannels(mirror));
        }
    }

    /// <summary>依目標格數與監看區大小，決定格線的列×欄與外框尺寸（每格維持畫面比例、置中）。</summary>
    private void ApplyGridGeometry()
    {
        if (CellGrid is null || MonitorArea is null)
        {
            return;
        }

        var count = CurrentCellCount();
        var areaW = MonitorArea.ActualWidth;
        var areaH = MonitorArea.ActualHeight;

        // 排列以分割數平均（Balanced）：64 → 8×8、12 → 4×3；格線鋪滿監看區，
        // 格內影片 UniformToFill 裁切鋪滿自己的格子。
        var fit = MonitorGrid.Balanced(count);

        CellGrid.Columns = fit.Columns;
        CellGrid.Rows = fit.Rows;

        // 外框尺寸為 0 表示監看區還沒量到（版面首次載入），交還自動尺寸，
        // 等 SizeChanged 再算一次。
        // 牆一律鋪滿監看區：Fit 的長对比是「每格 16:9」的理想值，只用來挑列欄；
        // 1088 這類高度的螢幕上監看區比例更寬，contain 會在兩側各留約 100px 的底色——
        // 現場回報「攝影機不會滿版、底圖外露」。格線直接撐滿，
        // 單格內的影片用 UniformToFill 裁切鋪滿自己的格子，牆上不再需底。
        // 監看區還沒量到（版面首次載入）時交給自動尺寸，等 SizeChanged 再算一次。
        if (areaW > 0 && areaH > 0)
        {
            CellGrid.Width = areaW;
            CellGrid.Height = areaH;
        }
        else
        {
            CellGrid.Width = double.NaN;
            CellGrid.Height = double.NaN;
        }
    }

    private void OnMonitorAreaSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyGridGeometry();
        // 浮動事件面板（§28）：視窗變小後原本的位置可能落在監看區外，跟著夾回來。
        ClampEventPanelToArea();
    }

    private static MenuItem AddMenuItem(ContextMenu menu, string header, RoutedEventHandler handler, int cell)
    {
        var item = new MenuItem { Header = header, Tag = cell };
        item.Click += handler;
        menu.Items.Add(item);
        return item;
    }

    /// <summary>
    /// 切換「即時監看狀態文字」的顯示並記入 app_settings（預設關閉）。
    /// </summary>
    /// <remarks>
    /// WPF 會在 Click 之前就翻好 <see cref="MenuItem.IsChecked"/>，所以這裡讀 sender 的現值，
    /// 不自己再做一次 <c>!_showCellStatus</c>——否則會與畫面顯示的勾選狀態不一致。
    /// 勾選狀態是全域共用，切換後同步每一格的選單項目，否則切到別格再開選單會看到舊值。
    /// </remarks>
    private void OnToggleCellStatus(object sender, RoutedEventArgs e)
    {
        _showCellStatus = (sender as MenuItem)?.IsChecked ?? !_showCellStatus;

        foreach (var item in _cellStatusMenuItems)
        {
            item.IsChecked = _showCellStatus;
        }

        if (_store is not null)
        {
            new SettingsRepository(_store).Set("monitor.show_status", _showCellStatus ? "1" : "0");
        }

        RefreshCellStatusText();
    }

    /// <summary>
    /// 切換每格「時間 OSD」（QC_Live 的時間疊字對齊）。格式（完整/只有時分秒）在
    /// <c>wall.osd_time</c>＝1/2，開關只翻 0↔記住的格式；與「顯示即時狀態」同一個模式。
    /// </summary>
    private void OnToggleOsdTime(object sender, RoutedEventArgs e)
    {
        _osdTimeEnabled = (sender as MenuItem)?.IsChecked
            ?? (_osdTimeModeNow() == WallOsdSettings.OsdTimeMode.Off);

        if (_store is not null)
        {
            new SettingsRepository(_store).Set(
                OsdTimeKey, _osdTimeEnabled ? ((int)_osdTimeFormat).ToString() : "0");
        }

        foreach (var item in _osdTimeMenuItems)
        {
            item.IsChecked = _osdTimeEnabled;
        }

        ApplyOsdTimeVisibility();
    }

    /// <summary>現在生效的時間 OSD 模式（關閉時回 <see cref="WallOsdSettings.OsdTimeMode.Off"/>）。</summary>
    private WallOsdSettings.OsdTimeMode _osdTimeModeNow()
        => _osdTimeEnabled ? _osdTimeFormat : WallOsdSettings.OsdTimeMode.Off;

    /// <summary>把每格的時間 OSD 依開關顯示或收起；文字立刻補一次，不等下一秒的計時器。</summary>
    private void ApplyOsdTimeVisibility()
    {
        for (var i = 0; i < MaxCells; i++)
        {
            ApplyCellOsdTime(i);
        }
    }

    /// <summary>
    /// 監看牆桌布（QCV8001 每螢幕桌布）：<c>wall.wallpaper</c> 指向的圖檔鋪在監看區底層。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 圖鋪在 <see cref="MonitorArea"/> 的背景（不是格子上）：有畫面的格子仍被畫面蓋住，
    /// 只有空格與格間邊距透出桌布——那正是桌布要的效果，也不需要動任何一格的控制項樹。
    /// </para>
    /// <para>
    /// 沒設定、檔案不在、格式不認得或載入失敗一律退回原本的深色底（<c>#06090F</c>），
    /// 不報錯、不留半套狀態：桌布是裝飾，壞掉不該讓監看牆開不起來。
    /// 設定中心改完會立刻呼叫這裡，不必重開程式。
    /// </para>
    /// </remarks>
    internal void ApplyWallWallpaper()
    {
        if (MonitorArea is null || _store is null)
        {
            return;
        }

        var settings = new SettingsRepository(_store);
        var mainPath = settings.Get(WallWallpaper.SettingKey);
        var path = WallWallpaper.Resolve(mainPath);
        if (path is null)
        {
            MonitorArea.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F));
        }
        else
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                MonitorArea.Background = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception)
            {
                MonitorArea.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F));
            }
        }

        // 鏡像牆（§27）：每面沿用主牆桌布，可用 wall.wallpaper.<index> 覆寫成該螢幕自己的圖。
        foreach (var mirror in _mirrors.ToArray())
        {
            mirror.ApplyWallWallpaper(WallWallpaper.Choose(
                settings.Get(WallWallpaper.MirrorKey(mirror.Index)),
                mainPath));
        }
    }

    /// <summary>
    /// 單一格子的時間 OSD：開關開著<b>且這一格真的有頻道</b>時才顯示。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 有兩件事必須在這裡一起決定，而且只能在這裡決定：
    /// </para>
    /// <list type="number">
    /// <item><b>空格不顯示時間</b>——與「沒有頻道的格子不留錄影模式燈」同一條規則。空格上的時鐘
    /// 會被讀成「這格有在錄」，而它其實只是牆上的當下時刻。</item>
    /// <item><b>由狀態投影順便決定</b>（<see cref="ApplyCellState"/> 呼叫）。時間 OSD 的顯示條件
    /// 與「這一格有沒有頻道」綁在一起，而頻道是隨時會被改派、被刪除、被群組頁簽換掉的。只靠
    /// 開關那一次套用，任何一次重建（切分割、切群組頁簽、還原版面偏好都走
    /// <see cref="RebuildCells"/>，那裡建的是全新的 TextBlock，預設 Collapsed）都會讓操作員
    /// 已經開啟的時間 OSD 消失，而右鍵選單還勾著——現場回報的「只有多分割才看得到時間、
    /// 切到單畫面就沒有」就是這個。
    /// </item>
    /// </list>
    /// </remarks>
    private void ApplyCellOsdTime(int cell)
    {
        var t = _cellOsdTime[cell];
        if (t is null)
        {
            return;
        }

        var show = _osdTimeEnabled && _cellChannel[cell] is not null;
        t.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        t.Text = show ? WallOsdSettings.FormatTime(_osdTimeModeNow(), DateTime.Now) : string.Empty;
    }

    /// <summary>每秒刷新各格時間 OSD 的文字（只在開啟時動字串，關閉時完全不碰）。</summary>
    private void UpdateCellOsdTime()
    {
        if (!_osdTimeEnabled)
        {
            return;
        }

        var text = WallOsdSettings.FormatTime(_osdTimeModeNow(), DateTime.Now);
        for (var i = 0; i < MaxCells; i++)
        {
            var t = _cellOsdTime[i];
            if (t is not null && t.Text != text)
            {
                t.Text = text;
            }
        }
    }

    /// <summary>時間 OSD 的字色；色碼已在載入時整備，這裡再把轉換失敗兜回白色。</summary>
    private System.Windows.Media.SolidColorBrush ResolveOsdBrush()
    {
        try
        {
            var brush = new System.Windows.Media.SolidColorBrush(
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(_osdColorHex));
            brush.Freeze();
            return brush;
        }
        catch (FormatException)
        {
            return System.Windows.Media.Brushes.White;
        }
    }

    /// <summary>把目前所有處於連線中的格，依 <see cref="_showCellStatus"/> 重畫或收掉狀態文字。</summary>
    /// <remarks>
    /// 一律走 <see cref="ApplyCellState"/> 而不是直接 <see cref="RenderCellStatusText"/>：
    /// 後者只認得「串流中」，會把「錄影失敗 N 次」蓋成正常文字卻留下紅色色條——
    /// 操作員看到的就是「畫面正常、下方的線是紅色的」，而且沒有任何說明。
    /// </remarks>
    private void RefreshCellStatusText()
    {
        for (var i = 0; i < MaxCells; i++)
        {
            if (_cellStates[i] != RtspState.Streaming)
            {
                continue;
            }

            ApplyCellState(i, _cellStates[i]);
        }
    }

    private void ApplyCellStateAfterRebuild()
    {
        for (var i = 0; i < MaxCells; i++)
        {
            if (_cellImages[i] is null)
            {
                continue;
            }

            // 還原真實狀態。原本這裡一律寫「未連線」，而幀路徑只在文字是
            // 「連線中／重連中」時才更新成「即時監看」——兩者一撞，
            // 任何佈局切換（含 F11 往返）之後，正在串流的格子狀態文字就永遠停在
            // 「未連線」，即使影像還在跑。操作員看到的就是「有畫面但說沒連線」。
            // 影像也走同一個投影途徑（ApplyCellState → ShowCellPlaceholder），
            // 才不會在重建後漏掉佔位圖或用了錯的縮放模式。
            ApplyCellState(i, _cellStates[i]);

            // AI 疊加與選取高亮同樣在此遺失，一併還原。
            CellOverlay(i)?.Children.Clear();
            _overlayGate.Reset();
            DrawLiveOverlay(i);
        }

        SelectCell(_selectedCell);
    }

    /// <summary>把格數對到最接近的佈局選項索引。佈局記憶以此還原，選項清單增減（含中間插入）都不會改變已存的佈局。</summary>
    private static int LayoutIndexForCells(int cells)
    {
        var best = 0;
        var bestDelta = int.MaxValue;
        for (var i = 0; i < LayoutCellCounts.Length; i++)
        {
            var delta = Math.Abs(LayoutCellCounts[i] - cells);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = i;
            }
        }

        return best;
    }

    /// <summary>佈局記憶：重開沿用上次分割（LIVEVIEW §1.1）；每個頁簽各自記住自己的格數。</summary>
    private void ApplyLayoutPreference()
    {
        var pref = 0;
        try
        {
            var path = Path.Combine(_dataRoot, UiSettingsFile);
            if (File.Exists(path))
            {
                _layoutPrefs = MonitorLayoutPrefs.Parse(File.ReadAllText(path));

                // 最後停留的頁簽（「全部」為 null）。此時 _groups 尚未建立，實際是否存在交由
                // 稍後的 ReloadGroupTabs 驗證；不存在的群組會退回「全部」。
                _activeGroupId = _layoutPrefs.ActiveGroupId;

                // 以格數為準：選項清單日後增減（尤其在中間插入 6／12／20… 這類路數）都不會讓
                // 操作員記下的分割走樣——存索引的話，同一個索引會因為前面多插了選項而變成別的分割。
                if (_layoutPrefs.CellsFor(_activeGroupId) is int cells)
                {
                    pref = LayoutIndexForCells(cells);
                }
                else if (_layoutPrefs.LayoutIndex is int layout)
                {
                    // 舊格式只有索引，只能以索引解讀；超出目前選項數就夾到最接近的合法佈局。
                    pref = Math.Clamp(layout, 0, MaxLayoutIndex);
                }
            }
        }
        catch (Exception)
        {
            pref = 0;
        }

        if (LayoutCombo.SelectedIndex != pref)
        {
            LayoutCombo.SelectedIndex = pref;
        }
        else
        {
            RebuildCells();
        }
    }

    private void SaveLayoutPreference()
    {
        try
        {
            // 把目前頁簽的格數記進它的鍵，再寫回；切到別的頁簽才還原得回來。
            _layoutPrefs.ActiveTab = MonitorLayoutPrefs.TabKey(_activeGroupId);
            _layoutPrefs.Remember(_activeGroupId, CurrentCellCount());
            File.WriteAllText(
                Path.Combine(_dataRoot, UiSettingsFile),
                _layoutPrefs.ToJson(LayoutCombo.SelectedIndex));
        }
        catch (Exception)
        {
            // 佈局記憶失敗不影響即時監看
        }
    }

    /// <summary>指定頁簽要套用的格數；該頁簽沒有記錄時退回「全部」頁簽的格數，再退回目前格數。</summary>
    private int TabCellCount(long? groupId)
        => _layoutPrefs.CellsFor(groupId)
            ?? _layoutPrefs.CellsFor(null)
            ?? CurrentCellCount();

    /// <summary>M14 每格 AI 策略：單格取樣 200ms；多格僅選中格啟動、小格降頻（≤4路 400ms／多路 800ms）。</summary>
    private void UpdateAiPolicy()
    {
        if (_manager is null)
        {
            return;
        }

        var count = CurrentCellCount();
        for (var cell = 0; cell < count; cell++)
        {
            if (_cellChannel[cell] is not int channelId)
            {
                continue;
            }

            var enabled = count == 1 || cell == _selectedCell;
            var interval = count == 1 ? 200 : (count <= 4 ? 400 : 800);
            if (_aiPolicyCache.TryGetValue(channelId, out var cur) && cur.Enabled == enabled && cur.Interval == interval)
            {
                continue;
            }

            _manager.SetAiPolicy(channelId, enabled, interval);
            _aiPolicyCache[channelId] = (enabled, interval);
        }
    }

    private void OnCellState(int cell, int channelId, RtspState state)
    {
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        // 用 BeginInvoke 而非 Invoke：Invoke 會同步阻塞呼叫執行緒，而本事件同時由
        // RtspClient 讀取執行緒與 ChannelManager 的健康檢查 timer 執行緒觸發。
        // UI 執行緒忙著畫 16 格時，那些執行緒會被卡住（async void 的健康檢查還會跨幀持有）。
        // _cellChannel／_cellStates／_channelStates 也只在這裡（UI 執行緒）寫入：
        // 原本它們在背景執行緒寫、UI 執行緒讀 Dictionary，是無保護的跨執行緒存取。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _cellChannel[cell] = channelId;
            _channelStates[channelId] = state;
            _cellStates[cell] = state;
            ApplyCellState(cell, state);
            UpdateFooter();
        }), DispatcherPriority.Background);
    }

    /// <summary>
    /// 格位改派後同步 UI 的 cell→頻道對應與該格狀態。
    /// </summary>
    /// <remarks>
    /// 這條路徑取代不了 <c>OnCellState</c>：改派時既有 session 不會再發狀態變化，
    /// 而徽章、狀態文字、錄影指示與每格計量全都讀 <c>_cellChannel</c>。
    /// 少了它，按 F11 之後畫面與文字會指向不同頻道，而且沒有任何錯誤訊息。
    /// </remarks>
    private void OnCellMappingChanged(int cell, int channelId)
    {
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_cellChannel[cell] == channelId)
            {
                return;
            }

            var previous = _cellChannel[cell];
            _cellChannel[cell] = channelId;

            // 格位換了頻道，沿用舊解析度／fps 只會顯示別人的數字，必須一起清掉。
            _cellResolution[cell] = null;
            _cellMeters[cell].Clear();

            // 也要清掉上一台留下的畫面：新頻道的第一張影格可能數百毫秒後才到（甚至連不上），
            // 不清的話監看牆會停在被刪除／被換掉那台的畫面，看起來像它還在連。
            if (previous != channelId)
            {
                _bitmap[cell] = null;
                SetCellSource(cell, null);
                _cellStates[cell] = RtspState.Stopped;
            }

            ApplyCellState(cell, _cellStates[cell]);
            UpdateBadges();
            UpdateFooter();

            // 格位換了頻道：正在播的那台可能已經不在畫面上（被拖走、被換掉）。
            _ = EnforceAudioVisibilityAsync();
        }), DispatcherPriority.Background);
    }

    /// <summary>錄影停滯（ffmpeg 連續錄不成，但 <c>IsRecording</c> 仍是 true）。</summary>
    /// <remarks>
    /// <para>
    /// 事件來自錄影執行緒，而且有<b>兩個</b>來源：排程錄影
    /// （<see cref="RecordingScheduler.RecordingStalled"/>）與牆上手動錄影
    /// （<see cref="ChannelManager.RecordingStalled"/>，由工作階段自己的錄影機轉發）。
    /// 兩條路徑各自跑自己的 ffmpeg，只接其中一條時，另一條的失敗在畫面上完全看不出來。
    /// </para>
    /// <para>
    /// 警示必須「持續存在」到復原為止，不能只丟一次浮動警報：錄影停滯的典型現場就是
    /// 無人值守，操作員不會正好在那幾秒鐘看著畫面。清除訊號是
    /// <see cref="RecordingScheduler.RecordingResumed"/>／
    /// <see cref="ChannelManager.RecordingResumed"/>——兩者都代表「成功錄回一段」或
    /// 「這台錄影機已經不存在」，後者是不可省略的一半：被收掉的錄影機永遠不會再成功，
    /// 少了它紅線會活得比故障本身還久。
    /// </para>
    /// </remarks>
    private void OnRecordingStalled(object? sender, RecordingStallInfo stall)
    {
        var isNew = !_recordingStalls.ContainsKey(stall.ChannelId);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            _recordingStalls[stall.ChannelId] = stall;
            RefreshCellForChannel(stall.ChannelId);
            UpdateCellStatus();
            UpdateBadges();

            // 只在「首次」停滯時推警報：RecordingStalled 每個頻道只發一次，
            // 但重連退避重試期間若改為每次都推，會把警報洗成雜訊。
            if (isNew)
            {
                PushAlert(string.Format(Localizer.T("Main.CellStalledAlert"), ChannelName(stall.ChannelId), stall.ConsecutiveFailures), GetCell(stall.ChannelId));
            }
        }), DispatcherPriority.Background);
    }

    private void OnRecordingResumed(object? sender, int channelId)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_recordingStalls.Remove(channelId))
            {
                return;
            }

            RefreshCellForChannel(channelId);
            UpdateCellStatus();
            UpdateBadges();
        }), DispatcherPriority.Background);
    }

    /// <summary>某頻道對應的格位重畫狀態文字（事件以頻道 ID 進來，UI 一切以格位為準）。</summary>
    private void RefreshCellForChannel(int channelId)
    {
        var cell = GetCell(channelId);
        if (cell >= 0)
        {
            ApplyCellState(cell, _cellStates[cell]);
        }
    }

    private int GetCell(int channelId)
    {
        for (var i = 0; i < MaxCells; i++)
        {
            if (_cellChannel[i] == channelId)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>把權威狀態投影成格內文字與顏色（唯一寫入途徑，佈局重建後也走這裡）。</summary>
    private void ApplyCellState(int cell, RtspState state)
    {
        // Stopped（真斷線）清掉最後一幀、顯示佔位圖——「配了但攝影機掛了」必須一眼看出，
        // 否則畫面凍在斷線前那一刻，看起來像還在錄。
        // Connecting（同一路的重開：切分割跨解碼層級、健康檢查重試）刻意保留最後一幀：
        // 切一次分割會讓整面牆的次流各重開一次，逐格清成佔位圖再一格格回來，
        // 就是操作員回報的「點放大或切換分割都會出現連線中」的觀感來源——
        // 畫面留著、用「連線中」文字與色條標示，重開完成（2–3 秒）後新幀自然覆蓋。
        if (state == RtspState.Stopped)
        {
            _bitmap[cell] = null;
        }

        ShowCellPlaceholder(cell);

        // 這一格有沒有頻道隨時會變（改派、刪除、群組頁簽），時間 OSD 的顯示條件跟著它，
        // 所以在同一個投影點一起裁決——否則改派之後會留下「有頻道卻沒有時間」的格子。
        ApplyCellOsdTime(cell);

        // 沒有指派頻道的空格不顯示「未連線」文字：Disable 佔位圖已說明這格還沒配頻道，
        // 再寫「未連線」會被誤讀成「配了卻連不上」，也讓空格看起來像有問題。
        if (_cellChannel[cell] is null)
        {
            SetCellStatus(cell, string.Empty, BrOffline);
            ShowCellStateAccent(cell, null, null);
            return;
        }

        // 錄影停滯是比串流狀態更嚴重的問題：畫面照常、IsRecording 也是 true，
        // 但磁碟上沒有檔案。所以它在這裡壓過狀態文字，並且必須一直留到復原為止。
        if (_cellChannel[cell] is int owner && _recordingStalls.TryGetValue(owner, out var stall))
        {
            var stalledText = string.Format(Localizer.T("Main.CellStalled"), stall.ConsecutiveFailures);
            SetCellStatus(cell, stalledText, BrStall);
            ShowCellStateAccent(cell, BrStall, stalledText);
            return;
        }

        switch (state)
        {
            case RtspState.Streaming:
                // 解析度／fps／延遲由幀路徑與每秒巡檢補齊。
                RenderCellStatusText(cell);
                ShowCellStateAccent(cell, BrLive, Localizer.T("Main.CellLive"));
                break;
            case RtspState.Connecting:
                SetCellStatus(cell, Localizer.T("Main.CellConnecting"), BrConnecting);
                ShowCellStateAccent(cell, BrConnecting, Localizer.T("Main.CellConnecting"));
                break;
            case RtspState.Reconnecting:
                // 斷線重連期間顯示紅色「攝影機斷線」；不要把 ffprobe/RTSP 細節原因直接拼進格子文字，
                // 那些細節屬於診斷視窗。這裡只給操作員一眼能判斷的狀態。
                var disconnectedText = Localizer.T("Main.CellCameraDisconnected");
                SetCellStatus(cell, disconnectedText, BrStall);
                ShowCellStateAccent(cell, BrStall, disconnectedText);
                PushAlert(string.Format(Localizer.T("Main.CellCameraDisconnectedAlert"), cell + 1), cell);
                break;
            default:
                SetCellStatus(cell, Localizer.T("Main.CellOffline"), BrOffline);
                ShowCellStateAccent(cell, BrOffline, Localizer.T("Main.CellOffline"));
                break;
}
    }

    /// <summary>把連線狀態投影到格子底邊的 3px 色條（顏色與狀態文字同一組筆刷）。</summary>
    /// <remarks>
    /// 唯一寫入點在 <see cref="ApplyCellState"/>：那裡是狀態落地的匯集點
    /// （<see cref="OnCellState"/>／<see cref="OnCellMappingChanged"/>／重建還原都經過它），
    /// 色條與狀態文字才不會各說各話。色條只是顯示層——沒有每幀成本，也不吃滑鼠事件。
    /// </remarks>
    private void ShowCellStateAccent(int cell, Brush? brush, string? tooltip)
    {
        var accent = _cellStateAccents[cell];
        if (accent is null)
        {
            return;
        }

        accent.Background = brush;
        accent.ToolTip = tooltip;
        accent.Visibility = brush is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateFooter()
    {
        // 頁尾的具名元素在 InitializeComponent 途中還不存在（見 OnLayoutChanged 的說明）；
        // 這一守衛是防止任何新的呼叫端在建樹期間摸到它。
        if (!IsLoaded)
        {
            return;
        }

        var live = _manager?.CountStreaming() ?? 0;
        StatusText.Text = _footerBase.Length > 0 ? string.Format(Localizer.T("Main.FooterConnected"), _footerBase, live) : string.Empty;
    }

    /// <summary>
    /// 以資料庫授權列（單一來源）重算頁尾授權摘要。
    /// </summary>
    /// <remarks>
    /// 頁尾原本直接讀 <c>license.lic</c> 檔，而錄影閘門與功能隱藏讀 <c>license</c> 列；
    /// 匯入後兩者可能不同步（例如列被標記失效、或檔案被換掉），畫面就會出現
    /// 「頁尾說已授權、閘門卻拒絕」的矛盾。改走與閘門相同的 <see cref="LicenseService"/>。
    /// </remarks>
    private void RefreshLicenseFooter()
    {
        if (_licenseService is null)
        {
            return;
        }

        var license = _licenseService.Evaluate(DateTime.UtcNow);
        _footerBase = license.Decision switch
        {
            LicenseDecision.Valid => license.ExpiresUtc is { } expires
                ? string.Format(Localizer.T("Main.FooterAuthorizedExpiring"), license.MaxCameras, expires)
                : string.Format(Localizer.T("Main.FooterAuthorized"), license.MaxCameras),
            _ => string.Format(Localizer.T("Main.FooterNotLicensed"), license.Message ?? license.Decision.ToString()),
        };
        UpdateFooter();
    }

    /// <summary>
    /// 刷卡事件→攝影機連動（§157）：門在 <c>access_doors.camera_channel_id</c> 綁定了頻道時，
    /// 觸發該頻道的事件錄影（<see cref="RecordingScheduler.RegisterEvent"/>）、取當下影格截圖
    /// （<see cref="AccessEventSnapshotWriter"/>）並在回放時間軸加書籤（<see cref="BookmarkRepository"/>）。
    /// 沒有綁定的門不做任何事；任何失敗只留日誌，不影響刷卡事件與輪詢。
    /// </summary>
    private void OnAccessDoorEvent(DoorEvent doorEvent)
    {
        try
        {
            if (_store is null)
            {
                return;
            }

            var door = new AccessDoorRepository(_store).Get(doorEvent.DoorId);
            if (door?.CameraChannelId is not { } channelId || channelId <= 0)
            {
                return;
            }

            var linker = new AccessDoorEventLinker(
                triggerRecording: id => _scheduler?.RegisterEvent(id),
                captureSnapshot: id =>
                {
                    var frame = _manager?.ChannelSessionFor(id)?.LastFrame;
                    return frame is null
                        ? null
                        : AccessEventSnapshotWriter.TrySave(
                            frame,
                            Path.Combine(_dataRoot, "snapshots"),
                            doorEvent.DoorId,
                            id,
                            DateTime.Now);
                },
                addBookmark: (id, atUtc, note) => new BookmarkRepository(_store).Add(id, atUtc, note, "system", DateTime.UtcNow));
            linker.Link(doorEvent, channelId);
        }
        catch (Exception ex)
        {
            OnIoRuleActionLog($"門禁刷卡事件連動失敗：{ex.Message}");
        }
    }

    /// <summary>
    /// 所有已寫入資料庫的警報事件外送前的唯一入口。
    /// </summary>
    /// <remarks>
    /// 三個來源（解碼／IO／分析引擎）必須走同一個判斷，否則聚合規則只對其中一種
    /// 事件生效：現場看到的會是「移動事件被聚合了、門磁事件照樣洗版」，
    /// 而規則頁寫的是同一條規則。
    /// </remarks>
    private void RouteAlarm(AlarmEventRecord record)
    {
        // 連線狀態事件（offline／online）不是「偵測」：它們只屬於事件平面。
        if (EventTaxonomy.IsConnectivity(record.EventType))
        {
            // 牆上事件面板吃的是同一條原始事件流，斷線／復連要跟其他事件一樣即時出現。
            Dispatcher.BeginInvoke(new Action(() => AppendEventPanel(record)), DispatcherPriority.Background);

            // CMS 端同樣要知道攝影機離線（QCC 的事件頁與 SEARCH_EVENT 同一個源頭）。
            _qctekHost?.ReportEvent(
                record.ChannelId, ChannelName(record.ChannelId), record.EventType, record.StartUtc, record.Detail);

            // 刻意不進事件錄影閘：Event 模式的頻道把「任何事件」當開錄信號，
            // 對離線事件開錄錄到的必然是 corrupt 段；上線時再開一次也是白開。
            //
            // 也刻意不走 SmartAlertHost 聚合與預設通知：一台不穩的攝影機一個晚上可以重連
            // 幾十次，每一筆都外送就是通知洗版。需要知道的操作員用複合事件規則自行指定
            // （規則命中才經 ApplyEventRules → NotifyAlarm）。
            if (_eventRules is not null)
            {
                foreach (var enriched in ApplyEventRules(record))
                {
                    NotifyAlarm(enriched);
                }
            }

            return;
        }

        // 事件錄影接線：Event 模式的頻道以偵測事件為錄影閘（排程器內部會過濾模式，
        // 其他模式的事件呼叫是無害的 no-op）。放在智慧警報過濾之前——被聚合抑制通知的
        // 原始事件仍然是真實的偵測，該錄的就是要錄。
        _scheduler?.RegisterEvent(record.ChannelId);

        // 牆上事件面板（QC_Live 的 modeless event view 對齊）吃的是原始偵測流——
        // 與 QCC 的 SEARCH_EVENT 同一個源頭；聚合只影響「要不要通知」，不影響「發生了」。
        // RouteAlarm 可能來自解碼執行緒，回 UI 執行緒才碰 ItemsSource。
        Dispatcher.BeginInvoke(new Action(() => AppendEventPanel(record)), DispatcherPriority.Background);

        // QCTek CMS 相容（M3c）：事件回報。與事件錄影閘同一層級——CMS 端要的是原始偵測，
        // 不受智慧聚合抑制影響（聚合只決定「要不要通知」，不是「有沒有發生」）。
        // 回報未啟用時 _qctekHost 存在但沒有客戶端，呼叫是 no-op；
        // 客戶端內部是佇列，這條路徑可能來自解碼執行緒，不會碰到 UI。
        _qctekHost?.ReportEvent(
            record.ChannelId, ChannelName(record.ChannelId), record.EventType, record.StartUtc, record.Detail);

        // 聚合判定要讀資料庫；這些事件可能來自解碼執行緒。
        // SmartAlertHost 內部讀不到資料時會退化成「照常通知」，所以這裡不會丟事件。
        SmartAlertOutcome outcome;
        try
        {
            outcome = _smartAlerts?.Observe(record) ?? SmartAlertOutcome.Unaggregated;
        }
        catch (Exception ex)
        {
            Dispatcher.BeginInvoke(
                new Action(() => HintText.Text = string.Format(Localizer.T("Main.SmartAggregateFail"), ex.Message)),
                DispatcherPriority.Background);
            _notify?.Enqueue(record);
            return;
        }

        // 複合事件規則：命中即套用嚴重度／標籤（寫進通知明細），並照規則決定是否通知。
        // 沒有任何聚合規則命中 → 照常處理這一筆原始事件。
        if (!outcome.Aggregated)
        {
            foreach (var enriched in ApplyEventRules(record))
            {
                NotifyAlarm(enriched);
            }

            return;
        }

        // 命中但門檻還沒到（或這個窗已經告過警）→ 不外送原始事件。
        foreach (var trigger in outcome.Triggers)
        {
            NotifyAlarm(new AlarmEventRecord
            {
                ChannelId = record.ChannelId,
                EventType = SmartAlertHost.SmartAlertEventType,
                StartUtc = record.StartUtc,
                SnapshotPath = record.SnapshotPath,
                Detail = string.Format(Localizer.T("Main.SmartAggregateFired"), trigger.RuleName, trigger.WindowCount),
            });
        }
    }

    /// <summary>
    /// 通知級事件的單一入口：送通知系統，並（若開啟）讓牆上浮動警報窗顯示這一筆。
    /// 收斂成 helper 是因為「聚合未命中」與「聚合觸發」兩條路都要走到同一個窗，
    /// 各寫一次遲早漂移。
    /// </summary>
    private void NotifyAlarm(AlarmEventRecord record)
    {
        _notify?.Enqueue(record);
        if (_alarmPopupEnabled)
        {
            // RouteAlarm 可能來自解碼執行緒；浮窗是 UI 元件，回 UI 執行緒才碰。
            Dispatcher.BeginInvoke(new Action(() => ShowAlarmPopup(record)), DispatcherPriority.Background);
        }
    }

    /// <summary>浮動警報窗顯示這一筆警報，並重啟自動隱藏的倒數。</summary>
    private void ShowAlarmPopup(AlarmEventRecord record)
    {
        if (AlarmPopup is null || AlarmPopupText is null)
        {
            return;
        }

        var detail = string.IsNullOrEmpty(record.Detail) ? string.Empty : $"：{record.Detail}";
        AlarmPopupText.Text = string.Format(
            "⚠ {0} {1} · {2}{3}",
            record.StartUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            ChannelName(record.ChannelId),
            record.EventType,
            detail);
        AlarmPopup.Visibility = Visibility.Visible;

        // Generation 遞增：新警報取消上一筆的隱藏倒數（窗的內容已被覆寫，舊倒數不該把新窗藏掉）。
        var generation = ++_alarmPopupGeneration;
        if (_alarmPopupTimer is null)
        {
            _alarmPopupTimer = new DispatcherTimer(
                TimeSpan.FromSeconds(_alarmPopupSeconds), DispatcherPriority.Background,
                (_, _) =>
                {
                    if (_alarmPopupEnabled && generation == _alarmPopupGeneration)
                    {
                        AlarmPopup.Visibility = Visibility.Collapsed;
                    }
                }, Dispatcher);
        }
        else
        {
            _alarmPopupTimer.Interval = TimeSpan.FromSeconds(_alarmPopupSeconds);
            _alarmPopupTimer.Stop();
            _alarmPopupTimer.Start();
        }
    }

    /// <summary>開關浮動警報窗（QC_Live 的警報窗常駐行為），狀態記 <c>wall.alarm_popup</c>。</summary>
    private bool SetAlarmPopupEnabled(bool enabled)
    {
        _alarmPopupEnabled = enabled;
        if (_store is not null)
        {
            new SettingsRepository(_store).Set(AlarmPopupEnabledKey, _alarmPopupEnabled ? "1" : "0");
        }

        if (!_alarmPopupEnabled && AlarmPopup is not null)
        {
            AlarmPopup.Visibility = Visibility.Collapsed;
        }

        return _alarmPopupEnabled;
    }

    /// <summary>
    /// 執行 DI 警報動作（帶畫面／截圖／播音／地圖／復歸）。
    /// </summary>
    /// <remarks>
    /// §17 起所有動作由 <see cref="IoRuleExecutor"/> 依序執行，畫面動作經注入的
    /// <c>hostAction</c> 回到這裡（監看牆、截圖與地圖都是主視窗的狀態）。
    /// 監視器事後發出的 <c>LinkTriggered</c> 只做狀態提示，不再執行一次。
    /// </remarks>
    private void OnCameraDiLinkTriggered(object? sender, IReadOnlyList<IoAction> actions)
    {
        if (actions.Count == 0)
        {
            return;
        }

        // 動作已由執行器做完（含畫面動作），這裡只更新提示，避免同一批動作被執行第二次。
        _ = sender;
        Dispatcher.BeginInvoke(
            new Action(() => HintText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Main.IoRuleTriggered"), actions.Count)),
            DispatcherPriority.Background);
    }

    /// <summary>把 IO 規則的 RouteAlarm 交給主視窗事件平面（事件錄影閘、事件面板、通知政策）。</summary>
    private Task RouteIoRuleAlarmAsync(AlarmEventRecord record)
    {
        RouteAlarm(record);
        return Task.CompletedTask;
    }

    /// <summary>IO 規則動作失敗的診斷日誌（單一動作失敗不影響後續動作）。</summary>
    private static void OnIoRuleActionLog(string message)
        => BoundedFileLog.Append(
            Path.Combine(Path.GetTempPath(), "helivms-iorules.log"),
            $"{DateTime.UtcNow:O} {message}\n",
            256 * 1024);

    /// <summary>執行器注入的畫面動作處理器：畫面類動作排回 UI 執行緒，PTZ 則非同步等完。</summary>
    private Task OnIoRuleHostActionAsync(IoAction action, CancellationToken cancellationToken)
    {
        if (action.Kind == IoActionKind.PtzPreset)
        {
            return ExecutePtzPresetActionAsync(action, cancellationToken);
        }

        if (Dispatcher.CheckAccess())
        {
            ExecuteIoLinkAction(action);
            return Task.CompletedTask;
        }

        return Dispatcher.InvokeAsync(
            new Action(() => ExecuteIoLinkAction(action)),
            DispatcherPriority.Background).Task;
    }

    private void SetHint(string text)
    {
        if (Dispatcher.CheckAccess())
        {
            HintText.Text = text;
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(() => HintText.Text = text), DispatcherPriority.Background);
        }
    }

    /// <summary>PTZ 預設點動作：以頻道綁定的 ONVIF 裝置解析 profile 後，依名稱送 GotoPreset。</summary>
    private async Task ExecutePtzPresetActionAsync(IoAction action, CancellationToken cancellationToken)
    {
        try
        {
            if (action.LinkChannelId is not int channelId || channelId <= 0
                || string.IsNullOrWhiteSpace(action.Param)
                || _store is not SqliteStore store)
            {
                return;
            }

            var channel = new ChannelRepository(store).Get(channelId);
            if (channel?.DeviceId is not int deviceId)
            {
                SetHint(Localizer.T("Main.PtzNotBound"));
                return;
            }

            var device = new DeviceRepository(store, new AuditLogRepository(store)).Get(deviceId);
            if (device is null)
            {
                SetHint(Localizer.T("Main.PtzDeviceMissing"));
                return;
            }

            using var service = OnvifServiceFactory.Create(device);
            var profiles = await service.GetProfilesAsync(cancellationToken).ConfigureAwait(false);
            if (profiles.Count == 0)
            {
                OnIoRuleActionLog($"PTZ 動作找不到頻道 {channelId} 的媒體 Profile。");
                return;
            }

            var executor = new OnvifPtzExecutor(service, profiles[0].Token);
            await executor.GotoPresetAsync(action.Param, cancellationToken).ConfigureAwait(false);
            SetHint(string.Format(CultureInfo.InvariantCulture, Localizer.T("Main.IoPtzPreset"), action.Param));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            OnIoRuleActionLog($"PTZ 預設點動作失敗（頻道 {action.LinkChannelId}、預設點 {action.Param}）：{ex.Message}");
            SetHint(string.Format(CultureInfo.InvariantCulture, Localizer.T("Main.IoPtzPresetFailed"), action.Param, ex.Message));
        }
    }

    /// <summary>復歸前的佈局（展開單畫面前先記住，N 秒後還原）。</summary>
    private int? _preLinkLayout;

    /// <summary>佈局復歸的計時器；同一個主視窗的新動作先取消舊計時，避免舊計時把新佈局還原掉。</summary>
    private CancellationTokenSource? _linkResetCts;

    /// <summary>IO 規則觸發緊急全開（§167）：Param＝all（預設）或 group:N（互鎖門組）。</summary>
    private async Task TriggerEmergencyAsync(string? param, string source)
    {
        var target = AccessEmergencyPolicy.ParseParam(param);
        if (target is null)
        {
            OnIoRuleActionLog($"緊急全開動作的參數無法解析：{param}");
            return;
        }

        var service = _accessEmergency;
        if (service is null)
        {
            return;
        }

        try
        {
            var result = await service.TriggerAsync(target.Value.Scope, target.Value.GroupId, source, source, CancellationToken.None);
            OnIoRuleActionLog(result.AlreadyActive
                ? $"緊急全開已在作用中（release #{result.ReleaseId}），略過重複觸發。"
                : $"緊急全開：門 {result.Opened}/{result.Doors} 已開（release #{result.ReleaseId}）。");
        }
        catch (Exception ex)
        {
            OnIoRuleActionLog($"緊急全開失敗：{ex.Message}");
        }
    }

    private void ExecuteIoLinkAction(IoAction action)
    {
        // §17 typed 動作：每個動作種類只執行自己那一件事，不再重跑 legacy 欄位。
        switch (action.Kind)
        {
            case IoActionKind.BringToWall:
                if (action.LinkChannelId is int wallChannel)
                {
                    LinkCameraOnWall(wallChannel, action.LinkFullscreen);
                }

                return;

            case IoActionKind.Snapshot:
                if (action.LinkChannelId is int shotChannel)
                {
                    CaptureChannelSnapshot(shotChannel);
                }

                return;

            case IoActionKind.Sound:
                PlayLinkSound(action.LinkSoundPath);
                return;

            case IoActionKind.MapFocus:
                OpenMapWindow(action.LinkChannelId is > 0 ? action.LinkChannelId : null);
                return;

            case IoActionKind.ResetLayout:
                if (action.ResetSeconds > 0)
                {
                    ScheduleLinkReset(action.ResetSeconds);
                }

                return;

            case IoActionKind.PtzPreset:
                _ = ExecutePtzPresetActionAsync(action, CancellationToken.None);
                return;

            case IoActionKind.AccessEmergency:
                _ = TriggerEmergencyAsync(action.Param, "io");
                return;
        }

        // legacy：舊單動作規則（Alarm／ToggleDo）把連動掛在同一筆動作的欄位。
        // 1) 連動攝影機／全畫面：把該台帶到牆上；找不到就說明，不默默吞掉。
        if (action.LinkChannelId is int linkChannel)
        {
            LinkCameraOnWall(linkChannel, action.LinkFullscreen);
        }

        // 2) 截圖存證（與右鍵截圖同一條路徑）。
        if (action.LinkSnapshot && action.LinkChannelId is int legacyShotChannel)
        {
            CaptureChannelSnapshot(legacyShotChannel);
        }

        // 3) 播放警報音（檔案不存在就略過：聲音是加值，不能因為它壞掉把警報卡住）。
        PlayLinkSound(action.LinkSoundPath);

        // 4) 電子地圖（聚焦到地圖頁，圖釘的即時狀態會自己更新）。
        if (action.LinkMap)
        {
            OpenMapWindow();
        }

        // 5) 復歸：N 秒後把佈局還原（0＝不自動恢復）。
        if (action.ResetSeconds > 0)
        {
            ScheduleLinkReset(action.ResetSeconds);
        }

        void PlayLinkSound(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                new System.Media.SoundPlayer(path).Play();
            }
            catch (Exception ex)
            {
                HintText.Text = string.Format(Localizer.T("Main.LinkSoundFailed"), ex.Message);
            }
        }
    }

    /// <summary>把連動的攝影機帶到牆上；必要時展開單畫面（展開前記住佈局供復歸還原）。</summary>
    private void LinkCameraOnWall(int channelId, bool fullscreen)
    {
        for (var cell = 0; cell < CurrentCellCount(); cell++)
        {
            if (_cellChannel[cell] != channelId)
            {
                continue;
            }

            if (fullscreen)
            {
                if (LayoutCombo.SelectedIndex != 0 && _preLinkLayout is null)
                {
                    _preLinkLayout = LayoutCombo.SelectedIndex;
                }

                if (LayoutCombo.SelectedIndex != 0 || _cellChannel[0] != channelId)
                {
                    ToggleExpandCell(cell);
                }
            }
            else
            {
                _selectedCell = cell;
                PaintCellBorders();
            }

            HintText.Text = string.Format(Localizer.T("Main.LinkCamera"), ChannelName(channelId));
            return;
        }

        HintText.Text = string.Format(Localizer.T("Main.LinkCameraOffWall"), ChannelName(channelId));
    }

    /// <summary>對連動的攝影機截圖存證（該台不在牆上時略過）。</summary>
    private void CaptureChannelSnapshot(int channelId)
    {
        for (var cell = 0; cell < CurrentCellCount(); cell++)
        {
            if (_cellChannel[cell] != channelId)
            {
                continue;
            }

            CaptureCellSnapshot(cell);
            return;
        }
    }

    /// <summary>警報復歸：N 秒後把佈局還原（連動展開單畫面時才需要；新動作先取消舊計時）。</summary>
    private void ScheduleLinkReset(int seconds)
    {
        _linkResetCts?.Cancel();
        _linkResetCts?.Dispose();
        _linkResetCts = null;

        if (_preLinkLayout is null)
        {
            return;
        }

        var layout = _preLinkLayout;
        var cts = new CancellationTokenSource();
        _linkResetCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_linkResetCts, cts))
                {
                    cts.Dispose();
                    return;
                }

                if (LayoutCombo.SelectedIndex == 0 && layout is > 0 and <= MaxLayoutIndex)
                {
                    LayoutCombo.SelectedIndex = layout.Value;
                }

                _preLinkLayout = null;
                _linkResetCts = null;
                cts.Dispose();
                HintText.Text = Localizer.T("Main.LinkReset");
            }));
        });
    }


    /// <summary>
    /// 把警報事件餵入複合事件規則；回傳要通知的事件（套用嚴重度／標籤／備註後的副本）。
    /// </summary>
    /// <remarks>
    /// 規則由警報中心的「複合事件規則」設定（運算式為 JSON DSL，簡易表單會組出來）；
    /// 這裡是它們唯一在執行期被求值的地方——之前規則只能建、不能跑，等於裝飾品。
    /// 求值器在規則變更時重建（警報中心回呼），狀態（滑動窗）隨之歸零，等同重新上電。
    /// </remarks>
    private IReadOnlyList<AlarmEventRecord> ApplyEventRules(AlarmEventRecord record)
    {
        var evaluator = _eventRules;
        if (evaluator is null)
        {
            return [record];
        }

        var results = new List<AlarmEventRecord>();
        foreach (var match in evaluator.Feed(record))
        {
            var actions = match.Actions;
            var prefix = RuleExpressionBuilder.BuildDetailPrefix(actions);
            var detail = string.IsNullOrEmpty(prefix)
                ? record.Detail
                : string.IsNullOrEmpty(record.Detail)
                    ? $"[{prefix}]"
                    : $"[{prefix}] {record.Detail}";

            // 事件規則的 DO 動作：
            // - 脈衝模式＝命中即 ON、DoSeconds 秒後 OFF。
            // - 跟隨模式（doMode=follow）＋運動事件＝由運動訊號驅動（OnMotionSignal→HoldOn、
            //   OnMotionEnded→HoldOff），事件成立時（運動結束）不重複 HoldOn，否則繼電器會停在 ON。
            // - 跟隨模式＋非運動事件（越線／遺留物／智慧警報…）：沒有「結束」訊號，改以規則的
            //   自動復歸（ResetTime）秒數當結束點（HoldFor＝ON 後 N 秒 OFF）；沒設自動復歸就沒有
            //   結束依據，不驅動（免得繼電器永久 ON）。
            if (actions.DoPortId is long doPortId)
            {
                if (!actions.IsDoFollow && actions.DoSeconds > 0)
                {
                    _eventDoPulser?.Trigger(doPortId, actions.DoSeconds);
                }
                else if (actions.IsDoFollow
                         && !string.Equals(record.EventType, "motion", StringComparison.OrdinalIgnoreCase)
                         && actions.Reset is { } followReset
                         && RuleResetTime.IsValid(followReset.Value, followReset.Unit))
                {
                    _eventDoPulser?.HoldFor(doPortId, RuleResetTime.ToSeconds(followReset.Value, followReset.Unit));
                }
            }

            // 事件規則層級的截圖（QCV8001 Action 索引 10）：命中當下取該事件頻道的即時影格寫檔。
            // 事件自帶快照（首動幀）優先，規則截圖只在事件沒有快照時掛上去；兩張都留檔。
            var ruleSnapshot = actions.Snapshot == true
                ? CaptureRuleSnapshot(match.RuleId, record.ChannelId)
                : null;

            // 事件→IO 橋接（§21）：命中時執行所選的 SOP 動作群組（帶畫面／播音／地圖／PTZ／DO…）。
            // 群組步驟在背景跑（可能含延遲），失敗只留 %TEMP%\helivms-iorules.log，不擋通知與後續事件。
            if (actions.SopGroupId is long sopGroupId)
            {
                _ = RunEventRuleSopAsync(match.RuleId, record.ChannelId, record.EventType, sopGroupId);
            }

            // 規則未明確關閉通知（Notify == false）才送通知平面。
            if (actions.Notify != false)
            {
                results.Add(new AlarmEventRecord
                {
                    ChannelId = record.ChannelId,
                    EventType = record.EventType,
                    StartUtc = record.StartUtc,
                    SnapshotPath = record.SnapshotPath ?? ruleSnapshot,
                    Detail = detail,
                    // §43：規則可覆寫通知收件者（null＝沿用全域 notify.smtp.to）。
                    NotifyTo = RuleExpressionBuilder.NormalizeNotifyTo(actions.NotifyTo),
                });
            }
        }

        return results;
    }

    /// <summary>
    /// 事件規則截圖：取該頻道目前工作階段的最後一張影格，寫成 <c>rule-…</c> 檔。
    /// </summary>
    /// <remarks>
    /// 頻道不在牆上（沒有工作階段）或還沒出畫時回 null——截圖是附加動作，不能因此
    /// 讓規則的通知與 DO 動作停擺。
    /// </remarks>
    private string? CaptureRuleSnapshot(int ruleId, int channelId)
    {
        var frame = _manager?.ChannelSessionFor(channelId)?.LastFrame;
        if (frame is null)
        {
            return null;
        }

        return RuleSnapshotWriter.TrySave(
            frame,
            Path.Combine(_dataRoot, "snapshots"),
            ruleId,
            channelId,
            DateTime.Now);
    }

    /// <summary>
    /// 事件規則命中的 SOP 動作群組（事件→IO 橋接，§21）：背景執行，例外只留診斷日誌。
    /// </summary>
    /// <remarks>
    /// 事件規則跑在事件進來的執行緒上（同步 <see cref="ApplyEventRules"/>），群組步驟可能含
    /// 延遲與畫面動作，所以整段丟背景、不讓通知平面等它；IO 監視器還沒起來時（未啟用模組）
    /// 就當作沒有這條動作。同一條規則前一輪還在跑（群組含延遲）時略過這一筆並留日誌
    /// ——<see cref="SopGroupRunGuard"/> 擋重疊，免得播音疊音、PTZ 指令互相打斷。
    /// </remarks>
    private async Task RunEventRuleSopAsync(int ruleId, int channelId, string? eventType, long groupId)
    {
        if (!_eventSopRuns.TryEnter(ruleId))
        {
            OnIoRuleActionLog($"事件規則 {ruleId} 的動作群組 #{groupId} 略過：前一輪還在執行。");
            return;
        }

        try
        {
            var host = _ioHost;
            if (host is null)
            {
                OnIoRuleActionLog($"事件規則 {ruleId} 的動作群組 #{groupId} 未執行：IO 監視器尚未建立。");
                return;
            }

            await host.RunSopGroupAsync(groupId, ruleId, channelId, eventType).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            OnIoRuleActionLog($"事件規則 {ruleId} 的動作群組 #{groupId} 失敗：{ex.Message}");
        }
        finally
        {
            _eventSopRuns.Exit(ruleId);
        }
    }

    /// <summary>以目前啟用的複合事件規則重建求值器（規則變更、啟停後呼叫）。</summary>
    private void RebuildEventRules()
    {
        if (_eventRuleRepo is null)
        {
            return;
        }

        _eventRules = new RuleEvaluator(_eventRuleRepo.ListEnabled());
    }

    /// <summary>規則視窗查詢鎖存狀態用：讀目前的求值器（規則變更重建後也拿到最新的一份）。</summary>
    private IReadOnlyDictionary<int, int> GetRuleAlarmCounts(DateTime nowUtc) =>
        _eventRules?.ActiveCountsByRule(nowUtc) ?? new Dictionary<int, int>();

    /// <summary>規則視窗的手動確認（單條規則）。</summary>
    private int AcknowledgeRuleAlarms(int ruleId) => _eventRules?.AcknowledgeRule(ruleId) ?? 0;

    /// <summary>規則視窗的手動確認（全部規則）。</summary>
    private int AcknowledgeAllRuleAlarms() => _eventRules?.AcknowledgeAll() ?? 0;

    /// <summary>
    /// 實體復歸按鈕（IO 連動的「確認警報」動作）：清除事件規則鎖存並確認目前未確認事件。
    /// </summary>
    /// <remarks>
    /// 兩件事都要做：<see cref="RuleEvaluator"/> 的鎖存決定事件規則是否會再通知，
    /// <c>alarm_events</c> 的未確認狀態決定事件中心與未確認徽章；只清其中一邊，
    /// 操作員按了復歸按鈕仍會看到未確認事件或規則不再通知。回傳清除總筆數供執行器留痕。
    /// </remarks>
    private int AcknowledgeAllAlarms()
    {
        var latches = _eventRules?.AcknowledgeAll() ?? 0;
        var events = _alarmEvents?.AcknowledgeAllPending() ?? 0;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            HintText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Main.IoAlarmAcknowledged"), latches, events);
            RefreshUnackBadge();
        }), DispatcherPriority.Background);
        return latches + events;
    }


    private void OnCellFrame(int cell, int channelId, VideoFrame frame)
    {
        // 鏡像牆可能顯示「不在主牆格位上的頻道」（它有自己的來源，見 MirrorChannels）：所以要在
        // 「格位過濾」之前先問每一面牆要不要這一台。鏡像端比對的是頻道而不是格位，而且它自己
        // 會把繪製排到 UI 執行緒（WriteableBitmap 只能在 UI 執行緒寫）。
        //
        // 一面牆以上時逐面問：只看第一面的話，第二、第三面永遠停在第一張影格上，
        // 而且沒有任何錯誤訊息（畫面「看起來有畫面」）。讀的是換手快照，不是 UI 執行緒
        // 正在增刪的 List——這裡是解碼執行緒。
        foreach (var mirror in _mirrorSnapshot)
        {
            if (mirror.WantsChannel(channelId))
            {
                mirror.PostFrame(channelId, frame);
            }
        }

        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        // 記下這張影格屬於哪個頻道：真正的檢查在 UI 執行緒的 RenderCellFrame，
        // 因為「這格現在是誰」只在 UI 執行緒改（改派、清空、重建格位）。
        _pendingFrameChannel[cell] = channelId;

        // 只把「第一張」影格送進 Dispatcher；繪製期間抵達的後續影格直接覆蓋該格的待繪製項目。
        // 原本每張影格都 InvokeAsync，而 Dispatcher 佇列沒有容量上限——UI 執行緒一旦跟不上
        // 16 路 × 15fps，佇列就會無限膨脹且畫面愈拖愈舊（症狀：CPU 沒滿載但畫面愈LAG）。
        if (!_pendingFrames.TrySchedule(cell, frame))
        {
            return;
        }

        // 用 Render 優先權：影格是「此刻」的樣子，排在輸入事件之後，
        // 避免滑鼠操作被每分鐘數百張的繪圖工作壓住。
        Dispatcher.BeginInvoke(new Action(() => RenderCellFrame(cell)), DispatcherPriority.Render);
    }

    /// <summary>在 UI 執行緒把該格最新一張影格畫上去（每格最多一張在途）。</summary>
    private void RenderCellFrame(int cell)
    {
        var frame = _pendingFrames.Take(cell);
        if (frame is null)
        {
            return;
        }

        // 這張影格必須屬於這一格現在的頻道。切換頁簽／佈局時，「格子被清空或換人」與
        // 「解碼執行緒手上最後一張舊影格」之間一定有窗口，少了這道檢查，那張影格會把
        // 已經清空的格子畫成別支攝影機——而且不會自己消失（它不是佔位圖，每秒重畫也不會蓋掉），
        // 操作員看到的就是「空格串到別支攝影機」。
        if (_cellChannel[cell] != _pendingFrameChannel[cell])
        {
            return;
        }

        if (_cellChannel[cell] is int frCh)
        {
            _channelLastFrame[frCh] = frame.TimestampUtc;
        }

        var firstResolution = _cellResolution[cell] is null;
        _cellResolution[cell] = (frame.Width, frame.Height);
        if (firstResolution)
        {
            // 有首張影格才知道來源畫面比例，據此重排格線（所有格子鎖定同一比例）。
            ApplyGridGeometry();
        }
        _cellMeters[cell].Record(frame.TimestampUtc);

        var pending = _bitmap[cell];
        if (pending is null ||
            pending.PixelWidth != frame.Width ||
            pending.PixelHeight != frame.Height)
        {
            pending = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr24, null);
            _bitmap[cell] = pending;
            SetCellSource(cell, pending);
        }

        pending.Lock();
        try
        {
            pending.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Pixels,
                frame.Stride,
                0);
        }
        finally
        {
            pending.Unlock();
        }

        // 第二螢幕鏡像的轉發點在 OnCellFrame（解碼執行緒、格位過濾之前）——這裡不再送一份：
        // 兩個轉發點會讓同一格被畫兩次，而且這一條只涵蓋「在主牆格位上」的頻道，
        // 鏡像自己的來源（別的群組）永遠收不到影格。

        // 收到影格＝「此刻真的有畫面」，是狀態的地面真相。改派格位時管理器重用既有 session
        // 且不再補送狀態事件（見 OnCellMappingChanged），_cellStates 會停在 Stopped；而狀態文字
        // 只在 Streaming 時更新，於是畫面在動、文字卻永遠寫「未連線」。用影格到達把狀態補回，
        // 才不會出現「明明有畫面卻說沒連線」。
        if (_cellStates[cell] != RtspState.Streaming)
        {
            _cellStates[cell] = RtspState.Streaming;
            if (_cellChannel[cell] is int liveChannel)
            {
                _channelStates[liveChannel] = RtspState.Streaming;
            }
        }

        // 狀態文字（fps／延遲／年齡）由每秒的 UpdateCellMetrics 更新，不在這裡：
        // 每一格每秒就有 15~30 次影格，逐格重排文字是白花的 UI 成本，而且它顯示的是
        // 每秒才變一次的統計值。
        DrawLiveOverlay(cell);
    }

    /// <summary>
    /// 組合該格的狀態文字：狀態 ＋ 解析度 ＋ 實際更新率 ＋ 畫面年齡。
    /// </summary>
    /// <remarks>
    /// 「畫面年齡」是使用者此刻看到的畫面距來源多舊——「愈拖愈舊」這個問題在沒有數字時
    /// 很難和機器效能不足區分開，而誤判的後果是去買更快的 CPU，實際瓶頸在 UI 執行緒。
    /// 這行平時預設不顯示（<see cref="_showCellStatus"/>），切換後由右鍵選單立即生效。
    /// </remarks>
    private void RenderCellStatusText(int cell)
    {
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        if (!_showCellStatus)
        {
            SetCellStatus(cell, string.Empty, null);
            return;
        }

        var parts = new List<string>(4) { Localizer.T("Main.CellLive") };
        if (_cellResolution[cell] is { } res)
        {
            // 報「來源」尺寸，縮小解碼時才附註解碼尺寸：這個數字是操作員拿去對攝影機子碼流
            // 設定的依據，只報解碼後尺寸會讓他把一個依格數縮下來的大小當成攝影機設定錯了。
            var snapshot = _cellChannel[cell] is { } resolutionChannel
                ? _manager?.ChannelSessionFor(resolutionChannel)?.GetDecodeSnapshot() ?? default
                : default;
            var label = LiveResolutionReport.Format(
                snapshot.SourceWidth,
                snapshot.SourceHeight,
                res.Width,
                res.Height,
                Localizer.T("Main.CellResolutionScaled"));
            if (label.Length > 0)
            {
                parts.Add(label);
            }
        }

        var meter = _cellMeters[cell];
        var fps = meter.Fps;
        if (fps > 0)
        {
            parts.Add($"{fps:0.#} fps");
        }

        // 「延遲」優先顯示本機管線的落後量（由 ffmpeg 的進度回報推得）；讀不到才退回畫面年齡
        // （＝UI 佇列的落後量）。兩者都是「這台機器自己造成的」部分——影像離現場多遠
        // （攝影機 ＋ 網路 ＋ 解碼緩衝）在本機量不到，報一個編出來的數字比不報更糟。
        var lag = _cellChannel[cell] is { } latencyChannel
            ? _manager?.ChannelSessionFor(latencyChannel)?.StreamBacklog ?? meter.Age(DateTime.UtcNow)
            : meter.Age(DateTime.UtcNow);
        if (lag > TimeSpan.Zero)
        {
            parts.Add(lag.TotalSeconds < 10
                ? string.Format(Localizer.T("Main.CellLatency"), lag.TotalMilliseconds.ToString("0"))
                : string.Format(Localizer.T("Main.CellStale"), lag.TotalSeconds.ToString("0.#")));
        }

        SetCellStatus(cell, string.Join(" · ", parts), BrLive);
    }

    /// <summary>即時監看診斷的取樣計數（每 5 次 UI tick＝每 5 秒寫一行）。</summary>
    private int _liveLogTick;

    /// <summary>上一個取樣點的累計影格數（算每秒率用）；每頻道一筆。</summary>
    /// <remarks>
    /// 率的狀態由 <see cref="LiveViewCounterTracker"/> 保管：第一版把「清掉不再顯示的頻道」
    /// 放在取樣之前，於是每一輪都像第一次取樣，日誌永遠是 <c>read=0/s</c>——
    /// 那個 0 看起來只像「沒有影格」，實際上計數器一直在動。
    /// </remarks>
    private readonly LiveViewCounterTracker _liveLogCounters = new();

    /// <summary>
    /// 每 5 秒把顯示中的每一格寫進 <c>%TEMP%\helivms-live.log</c>（上限 512KB）。
    /// </summary>
    /// <remarks>
    /// 只在真的有人在看畫面時寫（沒有 cell 就整行略過）：這份日誌是為了回答
    /// 「延遲在哪一段」，而沒有畫面時它沒有任何內容可回答。欄位與理由見
    /// <see cref="LiveViewDiagnosticLine"/>。
    /// </remarks>
    private void WriteLiveDiagnostics()
    {
        if (_manager is null || !_monitoring)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var samples = new List<LiveViewDiagnosticLine.CellSample>();
        for (var cell = 0; cell < MaxCells; cell++)
        {
            if (_cellChannel[cell] is not { } channelId)
            {
                continue;
            }

            var session = _manager.ChannelSessionFor(channelId);
            var counters = session?.GetDecodeSnapshot() ?? default;
            var rates = _liveLogCounters.Record(
                channelId,
                new LiveFrameRates.Counters(counters.Read, counters.Emitted, counters.Dropped),
                now);
            samples.Add(new LiveViewDiagnosticLine.CellSample(
                channelId,
                _manager.GetStreamKind(channelId) == HeliVMS.Storage.StreamKind.Main ? "main" : "sub",
                counters.Width,
                counters.Height,
                _cellMeters[cell].Fps,
                rates.Read,
                rates.Emitted,
                rates.Dropped,
                session?.StreamBacklog,
                _cellMeters[cell].Age(now),
                _cellStates[cell].ToString(),
                counters.Cap,
                counters.HwAccel,
                counters.SourceWidth,
                counters.SourceHeight));
        }

        // 修剪「這一輪已經不在畫面上」的頻道：換台／關掉之後留著舊計數，下次回來會被當成
        // 同一段而算出一個橫跨整個空窗的平均率。修剪必須在取樣之後（見 LiveViewCounterTracker）。
        _liveLogCounters.KeepOnly(samples.Select(sample => sample.ChannelId));

        if (samples.Count == 0)
        {
            return;
        }

        BoundedFileLog.Append(
            Path.Combine(Path.GetTempPath(), "helivms-live.log"),
            LiveViewDiagnosticLine.Format(now, samples, RenderCapability.Tier >> 16) + Environment.NewLine,
            512 * 1024);
    }



    private async Task DisconnectAllAsync()
    {
        if (_manager is not null)
        {
            await _manager.DisconnectAllAsync();
        }

        for (var i = 0; i < MaxCells; i++)
        {
            _bitmap[i] = null;
            _cellChannel[i] = null;
            _aiBoxes[i] = [];
            _cellStates[i] = RtspState.Stopped;
            _cellResolution[i] = null;
            _cellMeters[i].Clear();
            ApplyCellState(i, RtspState.Stopped);
            CellOverlay(i)?.Children.Clear();
        }

        // 丟掉尚未繪製的影格：否則中斷之後才排到 UI 佇列的舊影格會在新連線建立後被畫出來，
        // 操作員會看到上一段串流的殘影閃一下。
        _pendingFrames.Clear();
        Array.Clear(_motionFlashUntil);
        _motionTimer?.Stop();
        BumpAllOverlayGenerations();
        _overlayGate.Reset();

        _channelStates.Clear();
        _channelLastFrame.Clear();
        _aiPolicyCache.Clear();
        _selectedCell = -1;

        _monitoring = false;
        RecBadge.Visibility = Visibility.Collapsed;
        HintText.Text = Localizer.T("Main.Disconnected");
        UpdateFooter();

        // 停止監看：連線都收了，聲音沒有來源可播，圖示也要退回未按。
        await StopAudioAsync();
        UpdateAudioIcons();
    }

    /// <summary>
    /// 依授權隱藏未授權功能的入口（M209／§19.4）。
    ///
    /// 隱藏只是體面，事件處理器與 CLI 另有 <see cref="RequireFeature"/> 硬擋；
    /// 此處同時把 AI 疊加的 <c>_aiVisible</c> 關掉——只藏入口而不清狀態，
    /// 疊加仍會照繪，會出現「開關是關的卻一直在畫 AI 方框」的幽靈行為。
    /// </summary>
    private void ApplyLicenseVisibility()
    {
        if (_licenseGate is null)
        {
            return;
        }

        // 受旗標控制的功能入口（排程／偵測／音訊／感測 IO／巡航）已移入設定中心，
        // 只在「地圖」留在監控中心頂欄（見 LicenseEntryPointContractTests ★SettingsWindow 契約）。
        _licenseGate.Apply(MapButton, LicenseFeatures.Gis, Localizer.T("Main.MapTip"));

        // AI 疊加開關已移入設定中心「功能」頁；可見性由設定視窗套用，這裡只負責把
        // 失去授權後仍然掛著的疊加關掉並重畫（否則會留下一堆沒有開關可關的方框）。
        if (!_licenseGate.Allows(LicenseFeatures.Ai) && _aiVisible)
        {
            _aiVisible = false;
            ApplyAiOverlayVisibility();
        }

        ApplyLicenseExpiryBanner(_licenseGate);
    }

    /// <summary>
    /// 到期提醒浮條（M211／§19.4「到期前 14 天 UI 浮條提醒」）。
    ///
    /// 只在 <c>LicenseExpiry.ShouldWarn</c> 時顯示。未匯入／已作廢／時鐘回流不在此提示——
    /// 那三種是「授權無效」，設定中心與各閘門已經說明，不必再混一條黃色浮條。
    /// </summary>
    private void ApplyLicenseExpiryBanner(LicenseUiGate gate)
    {
        var notice = gate.Current.Expiry(DateTime.UtcNow);
        if (notice.ShouldWarn && notice.Message is { } message)
        {
            LicenseBanner.Visibility = Visibility.Visible;
            LicenseBannerText.Text = message;

            // 已到期是「現在就沒在錄」的事態，底色加深；即將到期仍有機會走流程。
            LicenseBanner.Background = notice.Stage == LicenseExpiryStage.Expired
                ? (Brush)FindResource("Brand.BgDeep")
                : (Brush)new SolidColorBrush(Color.FromRgb(0x4A, 0x3A, 0x10));
            LicenseBannerText.Foreground = notice.Stage == LicenseExpiryStage.Expired
                ? (Brush)new SolidColorBrush(Color.FromRgb(0xF0, 0x9A, 0x9A))
                : (Brush)new SolidColorBrush(Color.FromRgb(0xF5, 0xD7, 0x8E));
            return;
        }

        LicenseBanner.Visibility = Visibility.Collapsed;
    }

    /// <summary>浮條上的「前往設定中心」：續期動作就在那裡，不該讓使用者自己去猜。</summary>
    private void OnLicenseBannerActionClicked(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    /// <summary>
    /// 未授權功能的第二道擋：事件處理器與 CLI 都必須呼叫（鍵盤與命令列繞得過隱藏）。
    /// 回傳 false 時已寫入 <see cref="HintText"/>，呼叫端直接 return。
    /// </summary>
    private bool RequireFeature(string feature)
    {
        if (_licenseGate?.Allows(feature) != false)
        {
            return true;
        }

        var reason = _licenseGate.DenialMessage(feature) ?? Localizer.T("Main.FeatureNotLicensed");
        HintText.Text = reason;
        PushAlert(reason);
        return false;
    }

    /// <summary>
    /// 錄影被授權閘門拒絕時的使用者回饋（§19.4「於事件中心提示『已達授權上限』」）。
    /// 狀態列與即時警報列給即時訊息；通道上限另寫一筆事件到事件中心，使用者事後仍查得到。
    /// </summary>
    private void ReportRecordingBlocked(RecordingGateResult blocked)
    {
        var reason = blocked.Reason ?? Localizer.T("Main.RecordingNotLicensed");
        HintText.Text = reason;
        PushAlert(reason);
        UpdateFooter();

        _ = _licenseLimits?.Report(blocked, DateTime.UtcNow);
    }

    /// <summary>開啟攝影機管理（devices：ONVIF 探索、憑證與主／次碼流）。僅 admin。</summary>
    private void OnCameraManageClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        // 傳入 _manager 讓「狀態」欄顯示底下頻道的即時連線狀態。
        OpenChild(new CameraManagerWindow(
            _store!, _manager, channelsChanged: () => _ = ReloadChannelsIfChangedAsync()));
    }

    /// <summary>
    /// 開啟頻道管理（channels：由攝影機碼流建立／編輯／刪除）。僅 admin。
    /// 管理視窗關閉後重新載入清單，因為期間可能新增或刪除了頻道。
    /// </summary>
    private void OnChannelManageClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        // 頻道異動後的清單重載與補連線統一由 OpenChild 的關閉處理負責（ReloadChannelsIfChangedAsync），
        // 這裡不再自行刷新，避免兩處都改清單導致簽章相同而漏掉重新連線。
        OpenChild(new ChannelManagerWindow(
            _store!, channelsChanged: () => _ = ReloadChannelsIfChangedAsync()));
    }

    private void OnPlaybackClicked(object sender, RoutedEventArgs e)
    {
        var window = new PlaybackWindow(_store!, playbackFinalizer: _playbackFinalizer);
        ApplyAssignedScreen(window, ScreenAssignment.PlaybackKey);
        OpenChild(window);
    }

    private void OnEventClicked(object sender, RoutedEventArgs e)
    {
        RefreshUnackBadge();
        OpenEventCenter();
    }

    /// <summary>開啟事件中心（M38 供 harness 以 --events 自動開啟）。</summary>
    private void OpenEventCenter()
    {
        OpenChild(new EventCenterWindow(_store!, alerts: _manager?.Alerts, playbackFinalizer: _playbackFinalizer));
    }

    private void OnScheduleClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin() || !RequireFeature(LicenseFeatures.Schedule))
        {
            return;
        }

        OpenChild(new SchedulingWindow(_store!));
    }

    private void ExportEventsCsv(string path)
    {
        if (!RequireAdmin())
        {
            return;
        }

        var source = new ChannelRepository(_store!);
        var eventLog = new EventLogRepository(_store!);
        var q = new EventLogQuery
        {
            FromUtc = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            ToUtc = DateTime.UtcNow.AddDays(30),
            Limit = 100000,
            Offset = 0,
        };
        var list = eventLog.List(q);
        EventCenterWindow.WriteCsv(
            path,
            list,
            source.List(),
            ExportPreferences.CommentHeaderEnabled(new SettingsRepository(_store!)));
    }

    /// <summary>依現況語言重設主視窗所有文字（M57 設定中心即時切換用）。</summary>
    public void RefreshTitle()
    {
        ApplyI18n();
    }

    private void OnDetectionClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireFeature(LicenseFeatures.AiL1))
        {
            return;
        }

        OpenChild(new DetectionWindow(_store!));
    }

    private void OnSettingsClicked(object sender, RoutedEventArgs e) => OpenSettingsWindow();

    /// <summary>離開選單的「全螢幕／離開全螢幕」項目（F11 已被「單格展開」佔用，故用選單項目＋Esc 進出）。</summary>
    private void OnToggleFullScreenClicked(object sender, RoutedEventArgs e) => SetWindowFullScreen(!_isWindowFullScreen);

    /// <summary>頂欄「離開」按鈕：交給 <see cref="OnClosing"/> 跳「最小化／離開」選擇。</summary>
    private void OnExitClicked(object sender, RoutedEventArgs e)
    {
        switch (ExitChoiceWindow.Ask(this, _isWindowFullScreen))
        {
            case ExitChoice.Minimize:
                Hide();
                WriteTrayProbeIfRequested();
                break;
            case ExitChoice.Quit:
                _exiting = true;
                _tray?.Dispose();
                _tray = null;
                Dispatcher.BeginInvoke(Close);
                break;
            case ExitChoice.ExitFullScreen:
                SetWindowFullScreen(!_isWindowFullScreen);
                break;
        }
    }

    /// <summary>
    /// 切換主視窗全螢幕 ↔ 可調整大小的視窗。
    /// </summary>
    /// <remarks>
    /// 全螢幕＝<see cref="WindowStyle.None"/> ＋ <see cref="ResizeMode.NoResize"/> ＋
    /// <see cref="WindowState.Maximized"/>：只設 Maximized 會留著標題列，工作列也跟著露出來，
    /// 看起來是「最大化」而不是操作員要的滿版；必須一併去掉視窗框。
    /// 先設 <see cref="WindowState.Normal"/> 再設 Maximized，否則有些情況下直接切 Maximized 不會
    /// 覆蓋整個螢幕。還原值在「進入」當下才捕捉，所以從一般視窗按進全螢幕再按出來會回到原尺寸。
    /// XAML 以全螢幕啟動（<c>_isWindowFullScreen</c> 初始為 true），此時的還原預設值是一般視窗。
    /// 關閉鍵的行為不變：<see cref="OnClosing"/> 仍收進系統匣，故無標題列也不會無從結束。
    /// </remarks>
    private void OnImmersiveClicked(object sender, RoutedEventArgs e) => SetMonitorImmersive(!_monitorImmersive);

    /// <summary>
    /// 進出攝影機全畫面（沉浸模式）。牆的格線由 <c>OnMonitorAreaSizeChanged</c> 自動重算：
    /// 頁籤收起、邊距歸零後監看區變大，格子自己鋪滿，不需要在這裡動 CellGrid。
    /// </summary>
    internal void SetMonitorImmersive(bool immersive)
    {
        if (_monitorImmersive == immersive)
        {
            return;
        }

        _monitorImmersive = immersive;
        if (immersive)
        {
            _windowFullScreenBeforeImmersive = _isWindowFullScreen;
            TopBarBorder.Visibility = Visibility.Collapsed;
            GroupTabs.Visibility = Visibility.Collapsed;
            FooterBorder.Visibility = Visibility.Collapsed;
            MainAreaGrid.Margin = new Thickness(0);
            ImmersiveExitButton.Visibility = Visibility.Visible;
            UpdateQuickBarVisibility();
            UpdateEventPanelVisibility();
            SetWindowFullScreen(true);
        }
        else
        {
            TopBarBorder.Visibility = Visibility.Visible;
            GroupTabs.Visibility = Visibility.Visible;
            FooterBorder.Visibility = Visibility.Visible;
            MainAreaGrid.Margin = new Thickness(12);
            ImmersiveExitButton.Visibility = Visibility.Collapsed;
            UpdateQuickBarVisibility();
            UpdateEventPanelVisibility();
            SetWindowFullScreen(_windowFullScreenBeforeImmersive);
        }
    }

    private void SetWindowFullScreen(bool fullScreen)
    {
        if (_isWindowFullScreen == fullScreen)
        {
            return;
        }

        _isWindowFullScreen = fullScreen;
        if (fullScreen)
        {
            _restoreWindowStyle = WindowStyle;
            _restoreResizeMode = ResizeMode;
            _restoreWindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = _restoreWindowStyle;
            ResizeMode = _restoreResizeMode;
            WindowState = _restoreWindowState;
        }

        UpdateFullScreenButton();
    }

    private void UpdateFullScreenButton()
    {
        ExitFullScreenMenuItem.Header = _isWindowFullScreen
            ? Localizer.T("Main.ExitFullScreen")
            : Localizer.T("Main.FullScreen");
    }

    private void OnExportClicked(object sender, RoutedEventArgs e) => OpenExportWindow();

    private void OnExportCenterClicked(object sender, RoutedEventArgs e) => OpenExportCenterWindow();

    private void OnRedactionClicked(object sender, RoutedEventArgs e) => OpenRedactionWindow();

    private void OnDewarpClicked(object sender, RoutedEventArgs e) => OpenDewarpWindow();

    private void OnAlarmManagerClicked(object sender, RoutedEventArgs e) => OpenAlarmManagerWindow();

    /// <summary>開啟警報管理器（M47，§14.7 #3）：分診面板，與事件中心同權限（不另限 admin）。</summary>
    private void OpenAlarmManagerWindow()
    {
        OpenChild(new AlarmManagerWindow(_store!, _manager?.Alerts));
    }

    /// <summary>開啟錄影遮蔽窗（M46，§14.7 #5）。viewer 與匯出同權限限制。</summary>
    private void OpenRedactionWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new RedactionWindow(_store!, _dataRoot));
    }

    /// <summary>開啟魚眼矯正窗（M48，§14.7 #2）。viewer 與匯出同權限限制。</summary>
    private void OpenDewarpWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new DewarpWindow(_store!, _dataRoot));
    }

    /// <summary>開啟外部安全共享視窗（M51，§14.7 #4）。viewer 與匯出同權限限制；remote 旗標限定（M220）。</summary>
    private void OpenShareWindow()
    {
        if (!SessionContext.IsAdmin || !RequireFeature(LicenseFeatures.Remote))
        {
            return;
        }

        OpenChild(new ShareWindow(_store!, _dataRoot));
    }

    /// <summary>開啟分析情境視窗（M52，§14.7 #6）。viewer 與匯出同權限限制。</summary>
    private void OpenAnalyticsWindow()
    {
        if (!SessionContext.IsAdmin || !RequireFeature(LicenseFeatures.AiL1))
        {
            return;
        }

        OpenChild(new AnalyticsWindow(_store!));
    }

    /// <summary>開啟證據完整性視窗（M53，§14.7 #5）。</summary>
    private void OpenEvidenceWindow(string? directory)
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new EvidenceWindow(_store!, directory));
    }

    /// <summary>開啟匯出中心（M44，§14.3(2)）。viewer 與匯出精靈同權限限制。</summary>
    private void OpenExportCenterWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new ExportCenterWindow(_store!, _dataRoot));
    }

    /// <summary>
    /// 依登入角色限制管理功能（M42）。
    ///
    /// 監控中心的手動入口（連線、錄影、匯出、裝置、排程、PTZ…）已全部移除，改為開機自動連線
    /// 與全時錄影，因此目前沒有需要對 viewer 停用的控制項；其餘管理入口在設定中心各自的 handler
    /// 內擋 <see cref="SessionContext.IsAdmin"/>。保留此呼叫點是為了讓 RBAC 契約
    /// （RbacEntryPointContractTests）仍能在 OnLoaded 對帳，日後新增入口時才有落點。
    /// </summary>
    private void ApplyRoleRestrictions()
    {
    }

    /// <summary>viewer 身分嘗試執行管理動作時擋下（M42 RBAC，§18.6）。</summary>
    private bool RequireAdmin()
    {
        if (SessionContext.IsAdmin)
        {
            return true;
        }

        HintText.Text = Localizer.T("Main.AdminOnly");
        return false;
    }

    /// <summary>開啟通知送達紀錄（M23，§16.3）；雙擊列＝回事件中心分診該頻道未確認。</summary>
    private void OnNotificationClicked(object sender, RoutedEventArgs e)
    {
        OpenChild(new NotificationLogWindow(_store!, ch =>
            OpenChild(new EventCenterWindow(_store!, alerts: _manager?.Alerts, playbackFinalizer: _playbackFinalizer), w => ((EventCenterWindow)w).FocusUnacknowledged(ch))));
    }

    /// <summary>開啟管理設定中心（M19，§9）。僅 admin（M42）。</summary>
    private void RunOffsiteDueJobs()
    {
        if (_offsite is null || _exiting)
        {
            return;
        }

        try
        {
            Task.Run(() =>
            {
                var service = new OffsiteReplicationService(_offsite);
                var now = DateTime.UtcNow;
                foreach (var job in service.DueJobs(now))
                {
                    service.RunOnce(job);
                }
            });
        }
        catch
        {
            // 背景定時掃描失敗不應中斷主程式。
        }
    }

    /// <summary>排程報表寄送（§14.1 #9）：每 5 分鐘檢查一次是否到達設定時點並寄出。</summary>
    private async void RunReportMailDue()
    {
        if (_store is null || _exiting)
        {
            return;
        }

        try
        {
            await new ReportMailer(_store, _dataRoot).RunIfDueAsync(DateTime.UtcNow);
        }
        catch
        {
            // 背景排程失敗（含 SMTP 例外）不應中斷主程式。
        }
    }

    /// <summary>單一子視窗重用：同型視窗已開啟時僅置前並可重定向（focus），避免重複開啟/
    /// 連按快捷鍵堆疊多份視窗；關閉時自動釋放參考，下次開啟即重新建立。
    /// 特殊鍵（如 PTZ）可依 key 分隔多份實例。
    /// <para>
    /// 新建視窗在 <see cref="Window.Show"/>（Loaded 已跑完）後同樣套用一次 focus：多數呼叫端的
    /// 初始狀態由建構子帶入，focus 對它們是多餘的一次刷新；但事件中心未確認徽章／通知紀錄
    /// 雙擊沒有對應的建構子參數，狀態只能靠 focus 帶入——先前只在「已開啟」分支呼叫 focus，
    /// 導致第一次點徽章時 focus 被丟掉，畫面停在預設時間範圍，徽章指的未確認事件看不到也清不掉。
    /// </para>
    /// </summary>
    private void ApplyAssignedScreen(Window window, string key)
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            ScreenAssignment.Apply(window, new SettingsRepository(_store), key);
        }
        catch
        {
            // 螢幕指派失敗不阻斷開窗；退回 WPF 預設位置比讓視窗消失好。
        }
    }

    private void ReapplyScreenAssignments()
    {
        if (_store is null)
        {
            return;
        }

        ApplyAssignedScreen(this, ScreenAssignment.CenterKey);
        if (_children.TryGetValue(nameof(PlaybackWindow), out var playback) && playback.IsVisible)
        {
            ApplyAssignedScreen(playback, ScreenAssignment.PlaybackKey);
        }

        if (_children.TryGetValue(nameof(MapWindow), out var map) && map.IsVisible)
        {
            ApplyAssignedScreen(map, ScreenAssignment.EMapKey);
        }

        // 鏡像牆的派置也在同一次重排裡：螢幕拔插時「主視窗搬到哪」與「每一面鏡像牆搬到哪」
        // 是同一個事實的兩半，分開處理就會出現兩者搶同一個螢幕、或拔掉的那一面留在畫面上。
        ReplanMirrorWindows();
    }

    private void OpenChild(Window window, Action<Window>? focus = null, string? key = null)
    {
        var k = key ?? window.GetType().Name;
        if (_children.TryGetValue(k, out var existing) && existing is { IsVisible: true })
        {
            existing.Activate();
            focus?.Invoke(existing);
            return;
        }

        _children[k] = window;
        window.Owner = this;
        window.Closed += (_, _) =>
        {
            _children.Remove(k);

            // 子視窗可能剛匯入／升級授權（設定中心），關閉後重跑一次隱藏判斷與頁尾摘要。
            ApplyLicenseVisibility();
            RefreshLicenseFooter();

            // 子視窗（設定中心→頻道／攝影機管理）期間可能新增、刪除或修改了頻道；關閉後重載清單，
            // 有變動才重新連線，否則新頻道要重啟整個程式才會出現在監看區。
            _ = ReloadChannelsIfChangedAsync();

            // 子視窗（含設定中心）關閉後把主視窗帶回前景，否則全螢幕的監控中心可能退回其他視窗之後，
            // 操作員會找不到。離開程序時不動，避免干擾關閉流程。
            if (!_exiting)
            {
                Dispatcher.BeginInvoke(new Action(() => BringToFront()), DispatcherPriority.Background);
            }
        };
        window.Show();
        focus?.Invoke(window);
    }

    /// <summary>
    /// 開發用：開啟設定中心、等版面排好之後把它渲染成 PNG，然後關掉程式。
    /// </summary>
    /// <remarks>
    /// WPF 走 DirectX，<c>PrintWindow</c>／螢幕擷取都抓不到內容（整張黑），而設定中心又是
    /// 主視窗的 owned window，UI Automation 也不會把它列在根層。要「看到」實際長相只能從
    /// 程式內部用 <see cref="RenderTargetBitmap"/> 畫一次。用法：
    /// <c>HeliVMS.App.exe --snapshot-settings C:\temp\settings.png</c>。
    /// </remarks>
    public void SnapshotSettingsTo(string path, int navIndex = 0, double scroll = 0d, int ioSubPage = -1)
    {
        OpenSettingsWindow();

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                if (_children.TryGetValue(nameof(SettingsWindow), out var child) && child is SettingsWindow window)
                {
                    window.SelectNavIndex(navIndex);
                    window.UpdateLayout();
                    if (ioSubPage >= 0)
                    {
                        window.SelectIoSubPage(ioSubPage);
                        window.UpdateLayout();
                    }

                    window.ScrollContentTo(scroll);
                    window.UpdateLayout();
                    var width = (int)Math.Max(1, window.ActualWidth);
                    var height = (int)Math.Max(1, window.ActualHeight);
                    var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(window);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = File.Create(path);
                    encoder.Save(stream);
                }
                else
                {
                    File.WriteAllText(path + ".err", "settings window not found");
                }
            }
            catch (Exception ex)
            {
                File.WriteAllText(path + ".err", ex.ToString());
            }

            Application.Current.Shutdown();
        };
        timer.Start();
    }

    private void OpenSettingsWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        var settingsWindow = new SettingsWindow(
            _store!, _dataRoot, _ioHost, _cameraDiHost, _shareHost, _manager, _patrolHost,
            channelsChanged: () => _ = ReloadChannelsIfChangedAsync(),
            recordingsRootChanged: root => _ = OnRecordingsRootChangedAsync(root),
            webHost: _webHost,
            qctekHost: _qctekHost,
            networkHost: _networkHost,
            playbackFinalizer: _playbackFinalizer,
            wallDisplay: this,
            screenAssignmentChanged: OnScreenAssignmentChanged,
            eventRulesChanged: RebuildEventRules,
            ruleAlarmCounts: GetRuleAlarmCounts,
            acknowledgeRule: AcknowledgeRuleAlarms,
            acknowledgeAll: AcknowledgeAllRuleAlarms);
        settingsWindow.AccessHost = _accessHost;
        OpenChild(settingsWindow);
    }

    private void OnScreenAssignmentChanged(string key, string value)
    {
        if (string.Equals(key, ScreenAssignment.CenterKey, StringComparison.Ordinal))
        {
            ApplyAssignedScreen(this, ScreenAssignment.CenterKey);
            return;
        }

        if (string.Equals(key, ScreenAssignment.PlaybackKey, StringComparison.Ordinal))
        {
            if (_children.TryGetValue(nameof(PlaybackWindow), out var playback) && playback.IsVisible)
            {
                ApplyAssignedScreen(playback, ScreenAssignment.PlaybackKey);
            }

            return;
        }

        if (string.Equals(key, ScreenAssignment.EMapKey, StringComparison.Ordinal)
            && _children.TryGetValue(nameof(MapWindow), out var map) && map.IsVisible)
        {
            ApplyAssignedScreen(map, ScreenAssignment.EMapKey);
        }
    }

    /// <summary>
    /// M305：NTP 對時。只有在設定中心「網路」頁勾選啟用時才會啟動；啟動時先對一次，
    /// 之後每 6 小時對一次（NTP 伺服器本身通常也是這樣建議的頻率）。
    /// </summary>
    private void StartNtpSync()
    {
        if (_store is null)
        {
            return;
        }

        var settings = new SettingsRepository(_store);
        if (settings.Get(NtpSync.EnabledKey) != "1")
        {
            return;
        }

        _ntpTimer = new DispatcherTimer(
            TimeSpan.FromHours(6),
            DispatcherPriority.Background,
            (_, _) => _ = RunNtpSyncAsync(),
            Dispatcher);
        _ntpTimer.Start();
        _ = RunNtpSyncAsync();
    }

    /// <summary>背景對時；失敗（網路不通等）只留給下次週期重試，不干擾 UI。</summary>
    private async Task RunNtpSyncAsync()
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            await NtpSync.SyncAsync(new SettingsRepository(_store));
        }
        catch (Exception)
        {
            // 對時是盡力而為：例外不該讓主視窗的計時器執行緒出事。
        }
    }

    /// <summary>開啟匯出精靈（M21，§8.5/§14）。僅 admin（M42）。</summary>
    private void OpenExportWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new ExportWindow(_store!, _dataRoot));
    }

    private Canvas? CellOverlay(int cell) => cell is >= 0 and < MaxCells ? _cellOverlays[cell] : null;

    /// <summary>AI 偵測推播：更新各格疊加暫存，並將最佳目標推入警報列（規格 §1.4）。</summary>
    private void OnManagerAiDetections(object? _, (int Cell, int ChannelId, DetectionsFrame Frame) e)
    {
        var (cell, channelId, frame) = e;
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        // ChannelId 由事件直接帶上，訂閱者不必回頭讀 _cellChannel——
        // 那張表屬於 UI 執行緒，而本事件來自 AI 推論執行緒，讀它原本就是跨執行緒競爭。
        // 後續需要碰 UI 的部分（疊加重繪）才 marshal 過去。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _aiBoxes[cell] = frame.Items;

            // 疊加只在偵測結果改變時重畫：每幀重建整棵視覺樹（清 Children ＋ 每框新
            // Rectangle/TextBlock）在 16 格下是純浪費，而 AI 結果本身只每 200–800ms 變一次。
            BumpOverlayGeneration(cell);
            DrawLiveOverlay(cell);
        }), DispatcherPriority.Background);

        // M11：全量偵測 metadata 入佇列，由 DetectionWriter 批次寫入 detections 表
        if (_detWriter is { } writer && frame.Items.Count > 0)
        {
            writer.EnqueueRange(frame.Items.Select(d => new DetectionRecord
            {
                ChannelId = channelId,
                Class = d.Class,
                Confidence = d.Confidence,
                X = d.X,
                Y = d.Y,
                W = d.W,
                H = d.H,
                DetectedUtc = frame.SnapshotUtc,
            }));
        }

        // M52：分析情境（跨線／侵入／聚集）以中心點評估並寫入事件
        _analytics?.OnDetections(channelId, frame);

        Detection? best = null;
        foreach (var d in frame.Items)
        {
            if (!IsTargetClass(d.Class))
            {
                continue;
            }

            if (best is null || d.Confidence > best.Confidence)
            {
                best = d;
            }
        }

        if (best is not null)
        {
            Dispatcher.BeginInvoke(
                new Action(() => PushAlert(string.Format(Localizer.T("Main.AiAlert"), cell + 1, best.Class, best.Confidence), cell)),
                DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// 開關 AI 偵測框疊加，回傳<b>實際生效</b>值。
    /// </summary>
    /// <remarks>
    /// ai 旗標限定（M209）：沒有授權時勾選一律退回（設定頁會依回傳值把勾選取消），
    /// 手動切回關閉則永遠合法——降級不需要授權。
    /// </remarks>
    private bool SetAiOverlayEnabled(bool enabled)
    {
        if (enabled && !RequireFeature(LicenseFeatures.Ai))
        {
            return false;
        }

        _aiVisible = enabled;
        ApplyAiOverlayVisibility();
        return _aiVisible;
    }

    /// <summary>依 <see cref="_aiVisible"/> 重畫所有格子的疊加（含清除殘留的偵測框）。</summary>
    /// <remarks>
    /// 原本只翻旗標就結束，要等下一幀才重畫——切回「關」時畫面會殘留偵測框最多一幀。
    /// 而且疊加有世代快取，沒人遞增世代的話 DrawLiveOverlay 會直接跳過、不會重畫。
    /// </remarks>
    private void ApplyAiOverlayVisibility()
    {
        BumpAllOverlayGenerations();
        for (var i = 0; i < MaxCells; i++)
        {
            DrawLiveOverlay(i);
        }
    }

    private void BumpAllOverlayGenerations()
    {
        for (var i = 0; i < MaxCells; i++)
        {
            _overlayGen[i]++;
        }
    }

    /// <summary>
    /// 於該格畫面上繪製最後一次 AI 偵測框（單格附標籤；多格只畫框，規格 §2）。
    /// </summary>
    /// <remarks>
    /// 只有在<em>偵測結果或顯示縮放真的變了</em>時才重建視覺樹。原本每幀都
    /// <c>Children.Clear()</c> 再為每個框 new 一個 Rectangle/TextBlock，但 AI 結果
    /// 本身每 200–800ms 才更新一次——於是 15fps 下有 90% 以上的重畫完全浪費，
    /// 而且每次都讓 WPF 丟棄重建整棵疊加視覺樹。
    /// </remarks>
    private void DrawLiveOverlay(int cell)
    {
        var canvas = CellOverlay(cell);
        if (canvas is null)
        {
            return;
        }

        if (!_aiVisible)
        {
            if (_overlayGate.ShouldClear(cell, _overlayGen[cell]))
            {
                canvas.Children.Clear();
                canvas.Width = 0;
                canvas.Height = 0;
            }

            return;
        }

        var src = _bitmap[cell];
        var dets = _aiBoxes[cell];
        if (src is null || dets is null || dets.Count == 0)
        {
            if (_overlayGate.ShouldClear(cell, _overlayGen[cell]))
            {
                canvas.Children.Clear();
                canvas.Width = 0;
                canvas.Height = 0;
            }

            return;
        }

        var availW = Math.Max(0, src.PixelWidth);
        var availH = Math.Max(0, src.PixelHeight);
        var host = canvas.Parent is FrameworkElement f ? f : null;
        var w = host?.ActualWidth ?? availW;
        var h = host?.ActualHeight ?? availH;
        // 影像現在是 UniformToFill（填滿格子、必要時裁切），疊加框必須用同一套比例
        // （取較大者）才會貼在實際顯示的影像上；用 Min 會讓 4:3 來源的框整個偏掉。
        var scale = Math.Max(w / Math.Max(1, availW), h / Math.Max(1, availH));
        if (scale <= 0)
        {
            return;
        }

        // 內容與縮放都沒變就不重畫。縮放納入判斷是因為視窗大小改變時框線位置必須跟著縮放。
        if (!_overlayGate.ShouldRender(cell, _overlayGen[cell], scale))
        {
            return;
        }

        canvas.Children.Clear();
        canvas.Width = availW * scale;
        canvas.Height = availH * scale;

        var withLabels = WithOverlayLabels(LayoutCombo.SelectedIndex);
        foreach (var d in dets)
        {
            if (!IsTargetClass(d.Class))
            {
                continue;
            }

            var x = d.X * canvas.Width;
            var y = d.Y * canvas.Height;
            var bw = d.W * canvas.Width;
            var bh = d.H * canvas.Height;
            if (bw <= 0 || bh <= 0)
            {
                continue;
            }

            var brush = d.Class == "person" ? BrPerson : BrVehicle;
            var rect = new Rectangle
            {
                Width = bw,
                Height = bh,
                Stroke = brush,
                StrokeThickness = Math.Max(1.0, 2.0 / scale),
                Fill = BrBoxFill,
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            canvas.Children.Add(rect);

            if (withLabels)
            {
                var label = new TextBlock
                {
                    Text = $"{d.Class} {d.Confidence:0.00}",
                    FontSize = 11,
                    Foreground = Brushes.White,
                    Background = BrLabelBg,
                    Padding = new Thickness(3, 0, 3, 0),
                };
                var ly = y - 16 >= 0 ? y - 16 : y;
                Canvas.SetLeft(label, x);
                Canvas.SetTop(label, ly);
                canvas.Children.Add(label);
            }
        }
    }

    /// <summary>即時警報列：最多保留最近 3 筆；點擊跳至最後一筆對應格。</summary>
    private void PushAlert(string message, int? cell = null)
    {
        _alerts.Add($"{DateTime.Now:HH:mm:ss} {message}");
        _alertCells.Add(cell);
        while (_alerts.Count > 3)
        {
            _alerts.RemoveAt(0);
            _alertCells.RemoveAt(0);
        }

        AlertText.Text = string.Join("　·　", _alerts);
    }

    private void OnWallSequenceToggled(object sender, RoutedEventArgs e)
    {
        _wallSequenceEnabled = WallSequenceToggle.IsChecked == true;
        if (_store is not null)
        {
            // QC_Live 把 AutoScanEnable 記在 UsageHabit：重開後輪巡還在跑。HeliVMS 原本重開就忘。
            new SettingsRepository(_store).Set(WallSequenceEnabledKey, _wallSequenceEnabled ? "1" : "0");
        }
        if (_wallSequenceTimer is not null)
        {
            if (_wallSequenceEnabled)
            {
                _wallSequenceIndex = 0;
                _wallSequenceTimer.Start();
            }
            else
            {
                _wallSequenceTimer.Stop();
            }
        }
    }

    /// <summary>
    /// 頂欄的喇叭開關改到每一格：圖示只出現在「頻道管理有開收音」的攝影機上。
    /// </summary>
    /// <remarks>
    /// 舊版是頂欄一顆切換鈕＋單分割限定，但「這台攝影機有沒有接麥克風」是設備的事實，
    /// 不是畫面佈局的事實；搬到格位右下角之後，多分割也能指定要聽哪一台，設定則在頻道管理。
    /// </remarks>
    private async void OnCellAudioIconClicked(int cell)
    {
        if (_audio is null || _cellChannel[cell] is not int channelId)
        {
            return;
        }

        var playing = await _audio.ToggleAsync(channelId);
        UpdateAudioIcons();

        if (playing)
        {
            // 每台各記各的音量（QC_Live 的 CameraVolume）：點開就套這台的值，
            // 不用等操作員再拉一次；讀不到頻道（剛被刪）就用預設 100。
            _audio.SetVolume(_channelList.FirstOrDefault(c => c.Id == channelId)?.ListenVolume ?? AudioVolume.Default);
            HintText.Text = string.Format(Localizer.T("Main.AudioPlaying"), ChannelName(channelId));
            return;
        }

        if (_audio.LastError is { } reason)
        {
            HintText.Text = reason switch
            {
                "no-audio-track" => Localizer.T("Main.AudioNoTrack"),
                "no-audio-device" => Localizer.T("Main.AudioNoDevice"),
                _ => Localizer.T("Main.AudioUnavailable"),
            };
        }
    }

    /// <summary>
    /// 點畫面右下角的麥克風：把主機麥克風送到這台攝影機（並把別台停止）；再點一次就停止。
    /// </summary>
    /// <remarks>
    /// 與喇叭（聽攝影機）是兩個方向。失敗要有看得到的原因：沒開對講、沒選麥克風、
    /// ffmpeg 啟動失敗，操作員都得知道為什麼「按了現場卻沒聲音」。
    /// </remarks>
    private async void OnCellTalkIconClicked(int cell)
    {
        if (_talk is null || _cellChannel[cell] is not int channelId)
        {
            return;
        }

        var talking = await _talk.ToggleAsync(channelId);
        UpdateAudioIcons();

        if (talking)
        {
            HintText.Text = _talkAutoMicName is { } autoMic
                ? string.Format(Localizer.T("Main.TalkAutoMic"), autoMic)
                : string.Format(Localizer.T("Main.TalkStarted"), ChannelName(channelId));
            return;
        }

        if (_talk.LastError == "talk-not-enabled")
        {
            // 被擋下的原因有很多種，混成一句話會讓操作員以為勾選沒生效：
            // 沒開對講、沒有碼流、沒有麥克風，各自要往不同地方處理。
            HintText.Text = _talkBlockReason switch
            {
                "talk-no-microphone" => Localizer.T("Talk.NoMicrophone"),
                "talk-no-stream" => Localizer.T("Main.TalkNoStream"),
                _ => Localizer.T("Main.TalkNotEnabled"),
            };
            return;
        }

        if (_talk.LastError is { } reason)
        {
            HintText.Text = Localizer.T("Main.TalkFailed");
        }
    }

    /// <summary>對講被擋下的原因（給提示列說清楚是哪一步沒完成）。</summary>
    private string? _talkBlockReason;

    /// <summary>這次對講自動挑選的麥克風名稱（null＝用的是設定值或還沒挑）。</summary>
    /// <remarks>提示列要說明「幫你選了哪一支、去哪裡換」，不能只給一個籠統的開始。</remarks>
    private string? _talkAutoMicName;

    /// <summary>組出對講請求；這台沒開對講、沒有碼流或沒有麥克風時回 null。</summary>
    /// <remarks>
    /// 麥克風沒選過時<b>自動挑主機的第一支錄音裝置並存起來</b>：先要求操作員去別的視窗
    /// 選一次，等於「開了對講、按了麥克風，卻被叫去別處」，是一條死路。自動挑的要在
    /// 提示列講明白（<see cref="_talkAutoMicName"/>），因為選錯支的症狀是現場聽得到
    /// 聲音但不是操作員在講話。
    /// </remarks>
    private TalkRequest? BuildTalkRequest(int channelId)
    {
        _talkAutoMicName = null;
        if (_store is null)
        {
            _talkBlockReason = "talk-no-microphone";
            return null;
        }

        var channel = _channelList.FirstOrDefault(c => c.Id == channelId);
        if (channel is null || !channel.TalkEnabled)
        {
            _talkBlockReason = "talk-channel-disabled";
            return null;
        }

        var url = _manager?.ChannelSessionFor(channelId)?.RecordingUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            _talkBlockReason = "talk-no-stream";
            return null;
        }

        var microphone = ResolveTalkMicrophone();
        if (string.IsNullOrWhiteSpace(microphone))
        {
            _talkBlockReason = "talk-no-microphone";
            return null;
        }

        return new TalkRequest(channelId, url, string.Empty, null, null, microphone);
    }

    /// <summary>取得對講要用的麥克風：設定過用設定值，沒有就自動挑第一支並存起來。</summary>
    private string? ResolveTalkMicrophone()
    {
        var settings = new SettingsRepository(_store!);
        var chosen = settings.Get(TalkSettings.MicrophoneKey);
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            return chosen;
        }

        var devices = MicrophoneCatalog.List();
        if (devices.Count == 0)
        {
            return null;   // 遠端桌面或真的沒接麥克風：說清楚，不猜。
        }

        _talkAutoMicName = devices[0];
        settings.Set(TalkSettings.MicrophoneKey, devices[0]);
        return devices[0];
    }

    /// <summary>
    /// 依設定與狀態重畫每格右下角的喇叭（聽攝影機）與麥克風（對講）圖示。
    /// </summary>
    /// <remarks>
    /// 只改外觀、不收聲音：切佈局的途中格位會短暫清空，在這裡裁決會把聲音錯殺（切一次佈局
    /// 斷一次聲音）。「還在不在畫面上」的裁決交給 <see cref="EnforceAudioVisibilityAsync"/>，
    /// 在佈局／頁簽／頻道清單落定之後才呼叫。
    /// </remarks>
    private void UpdateAudioIcons()
    {
        for (var cell = 0; cell < MaxCells; cell++)
        {
            var icon = _cellAudioIcons[cell];
            if (icon is null)
            {
                continue;
            }

            if (_cellChannel[cell] is not int channelId || _audio?.CanListen(channelId) != true)
            {
                icon.Visibility = Visibility.Collapsed;
                continue;
            }

            icon.Visibility = Visibility.Visible;
            if (_audio.ChannelId == channelId)
            {
                // 正在播：藍色（點擊＝靜音）。
                icon.Text = "\uE767";
                icon.Foreground = s_audioActive;
                icon.ToolTip = Localizer.T("Main.AudioPlayingTip");
                continue;
            }

            if (_audio.HasAudioTrack(channelId) == false)
            {
                // 有開收音但這台沒有音訊軌：灰色靜音圖示，讓「按了沒聲音」變成看得到的狀態。
                icon.Text = "\uE74F";
                icon.Foreground = s_audioUnavailable;
                icon.ToolTip = Localizer.T("Main.AudioNoTrackTip");
                continue;
            }

            // 可以聽、還沒聽：白色（點擊＝播音，並把別台靜音）。
            icon.Text = "\uE767";
            icon.Foreground = Brushes.White;
            icon.ToolTip = Localizer.T("Main.AudioListenTip");
        }

        UpdateTalkIcons();
    }

    /// <summary>重畫每格右下角的麥克風（對講）圖示：白色＝可對講、藍色＝正在對講。</summary>
    /// <remarks>
    /// 只出現在「頻道管理有開對講」的攝影機上。麥克風設定在對講視窗選過才會亮起來——
    /// 沒選過就亮，等於按下去才發現不能用。
    /// </remarks>
    private void UpdateTalkIcons()
    {
        for (var cell = 0; cell < MaxCells; cell++)
        {
            var icon = _cellTalkIcons[cell];
            if (icon is null)
            {
                continue;
            }

            if (_cellChannel[cell] is not int channelId
                || !_channelList.Any(c => c.Id == channelId && c.TalkEnabled))
            {
                icon.Visibility = Visibility.Collapsed;
                continue;
            }

            icon.Visibility = Visibility.Visible;
            icon.Text = "\uE720";
            if (_talk?.ChannelId == channelId)
            {
                // 正在對講：藍色（點擊＝停止）。
                icon.Foreground = s_audioActive;
                icon.ToolTip = Localizer.T("Main.TalkStopTip");
                continue;
            }

            icon.Foreground = Brushes.White;
            icon.ToolTip = Localizer.T("Main.TalkStartTip");
        }
    }

    /// <summary>
    /// 正在播／正在講的那台若已不在畫面上（換台、換頁簽、頻道被刪），把聲音與對講收掉。
    /// </summary>
    /// <remarks>
    /// 只在佈局／頁簽／頻道清單「落定之後」裁決：切佈局的途中格位會短暫清空，
    /// 那時裁決會把聲音錯殺。落定後才查，畫面與聲音才會一致。
    /// </remarks>
    private async Task EnforceAudioVisibilityAsync()
    {
        var changed = false;

        if (_audio?.ChannelId is { } listening)
        {
            var visible = false;
            for (var cell = 0; cell < CurrentCellCount(); cell++)
            {
                if (_cellChannel[cell] == listening)
                {
                    visible = true;
                    break;
                }
            }

            if (!visible)
            {
                await _audio.StopAsync();
                changed = true;
            }
        }

        if (_talk?.ChannelId is { } talking)
        {
            var visible = false;
            for (var cell = 0; cell < CurrentCellCount(); cell++)
            {
                if (_cellChannel[cell] == talking)
                {
                    visible = true;
                    break;
                }
            }

            if (!visible)
            {
                await _talk.StopAsync();
                changed = true;
            }
        }

        if (changed)
        {
            HintText.Text = Localizer.T("Main.AudioOffScreen");
        }

        UpdateAudioIcons();
    }

    /// <summary>停止播音與對講（停止監看、頻道被刪光、關窗）。不碰 UI：關窗路徑在執行緒池上跑。</summary>
    private Task StopAudioAsync()
    {
        _ = _talk?.StopAsync();
        return _audio?.StopAsync() ?? Task.CompletedTask;
    }

    /// <summary>
    /// 把監看牆的收音狀態對齊頻道清單（設定中心剛改完的值）。
    /// </summary>
    /// <remarks>
    /// 收音是否武裝是在工作階段建立時寫進 ffmpeg 參數的；只比對簽章的話，「只改收音」
    /// 這種變更會被當成沒事，圖示要重啟軟體才會動。這裡逐台比對，只對有差的那台
    /// 重啟它自己的解碼連線——其他台的畫面與錄影完全不動。
    /// </remarks>
    private async Task SyncListenSettingsAsync()
    {
        if (_manager is null || _audio is null)
        {
            return;
        }

        foreach (var channel in _channelList)
        {
            var session = _manager.ChannelSessionFor(channel.Id);
            if (session is null || session.IsListenEnabled == channel.ListenEnabled)
            {
                continue;
            }

            // 正在播的這台被取消收音：先停聲再拆接收器（順序反了讀取端會撞上已釋放的埠）。
            if (!channel.ListenEnabled && _audio.ChannelId == channel.Id)
            {
                await _audio.StopAsync();
            }

            await _manager.ApplyListenSettingAsync(channel.Id, channel.ListenEnabled);
        }

        UpdateAudioIcons();
    }

    private void OnAlertTextClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        int? cell = null;
        for (var i = _alertCells.Count - 1; i >= 0; i--)
        {
            if (_alertCells[i] is int c)
            {
                cell = c;
                break;
            }
        }

        if (cell is int target && target < CurrentCellCount())
        {
            SelectCell(target);
            HintText.Text = string.Format(Localizer.T("Main.JumpedToCell"), target + 1);
        }
    }

    /// <summary>未確認警報數：查詢在背景執行緒跑，只把結果帶回 UI（<c>alarm_events</c> 是不分頁大表）。</summary>
    private void RefreshUnackBadge()
    {
        var count = _store is null ? 0 : new AlarmEventRepository(_store).CountUnacknowledged();
        Dispatcher.BeginInvoke(new Action(() => ApplyUnackCount(count)), DispatcherPriority.Background);
    }

    private void ApplyUnackCount(int count)
    {
        UnackBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UnackText.Text = count > 0 ? string.Format(Localizer.T("Main.UnackCount"), count) : "";
    }

    /// <summary>
    /// 顯示通知待送筆數，並把「送不出去」變成畫面上看得見的事。
    /// </summary>
    /// <remarks>
    /// 通知失敗在現場的症狀是「保全沒有收到 alarms」——而 NVR 畫面一切正常。
    /// 沒有這個指標，唯一能發現的途徑是去翻 log 檔，等於沒有。
    /// 計數一律從 Background 執行緒讀，不碰 WPF 物件。
    /// </remarks>
    /// <summary>
    /// 計時器回呼（§144）：<see cref="System.Threading.Timer"/> 跑在執行緒池上，這裡拋出的例外
    /// 沒有任何 WPF 處理常式接得住（DispatcherUnhandledException 只管 UI 執行緒），會直接讓行程結束。
    /// 所以回呼本身必須自己吞掉例外——徽章晚一拍更新遠比整個程式被關掉好。
    /// </summary>
    private void OnNotifyBacklogTick()
    {
        try
        {
            RefreshNotifyBacklogBadge();
        }
        catch (Exception)
        {
            // 徽章是純顯示；失敗就等下一次 tick。
        }
    }

    private void RefreshNotifyBacklogBadge()
    {
        var notify = _notify;
        if (notify is null)
        {
            return;
        }

        var pending = notify.PendingCount;
        var failed = notify.FailedCount;
        var planeProblem = NotificationPlaneProblem();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            NotifyBacklogBadge.Visibility = pending > 0 || failed > 0 || planeProblem is not null
                ? Visibility.Visible
                : Visibility.Collapsed;
            NotifyBacklogBadge.ToolTip =
                string.Format(Localizer.T("Main.NotifyTooltipFull"), pending, notify.DeliveredCount, failed, notify.SkippedDuringQuietCount);
            NotifyBacklogText.Text = planeProblem ?? (pending > 0
                ? string.Format(Localizer.T("Main.NotifyPending"), pending)
                : failed > 0 ? string.Format(Localizer.T("Main.NotifyFailed"), failed) : string.Empty);
        }), DispatcherPriority.Background);
    }

    /// <summary>手動催送：操作員按了不該再等排程的週期。</summary>
    private void OnNotifyBacklogClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _notify?.FlushNow();

        // FlushNow 只觸發非同步處理，這裡不假裝立刻送完；下一個 Activity 或
        // 排程週期會把真實結果反映到徽章上。
        RefreshNotifyBacklogBadge();
    }

    /// <summary>
    /// 該頻道最近一小時的實際錄影碼率；讀不到時回 null。
    /// </summary>
    /// <remarks>
    /// 診斷視窗是開在背景執行緒上的（選單來自解碼執行緒的續串），
    /// 這裡做同步 SQLite 查詢會阻塞該執行緒，所以用 null 讓視窗省略這一節，
    /// 而不是把查詢搬到 UI 執行緒上——那會讓點選選單時卡住。
    /// </remarks>
    private ObservedBitrate? TryObservedBitrate(int channelId)
    {
        if (_store is null)
        {
            return null;
        }

        try
        {
            var fromUtc = DateTime.UtcNow.AddHours(-1);
            // 用 ListPlayableByRange（只認 final）而不是 ListByRange：後者為了對帳也回傳
            // missing／corrupt／tmp，而 ObservedBitrateEstimator 只看大小與長度、不看狀態，
            // 一個已被刪除的段照樣會被算進「實測碼率」，診斷面板就會顯示磁碟上根本不存在的流量。
            var segments = new SegmentRepository(_store).ListPlayableByRange(channelId, "main", fromUtc, DateTime.UtcNow);
            var result = ObservedBitrateEstimator.ForChannel(channelId, segments);
            return result.SampleCount > 0 ? result : null;
        }
        catch
        {
            // 診斷資訊拿不到不該讓整個視窗開不起來。
            return null;
        }
    }

    /// <summary>
    /// 通知平面是否真的有外送通道。
    /// </summary>
    /// <remarks>
    /// 這是最安靜的一種失效：沒有 webhook、沒有 SMTP、沒有 MQTT，事件照樣
    /// 被寫進事件中心，畫面上警報正常跳動，而保全端永遠收不到任何東西。
    /// 系統不會報錯、log 也乾淨，操作員只有在一通沒接到的報警之後才會發現。
    /// </remarks>
    private string? NotificationPlaneProblem()
    {
        if (_store is null)
        {
            return null;
        }

        NotificationSettings cfg;
        try
        {
            cfg = NotificationSettings.Load(new SettingsRepository(_store));
        }
        catch
        {
            return null;
        }

        if (!cfg.Enabled)
        {
            return Localizer.T("Main.NotifyDisabled");
        }

        return cfg.AnyChannelConfigured ? null : Localizer.T("Main.NotifyNoChannel");
    }

    /// <summary>未確認徽章點擊＝直達事件中心並只顯示未確認事件（分診入口）。</summary>
    private void OnUnackBadgeClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        OpenChild(new EventCenterWindow(_store!, alerts: _manager?.Alerts, playbackFinalizer: _playbackFinalizer), w => ((EventCenterWindow)w).FocusUnacknowledged());
    }

    private async void OnCtxFullScreen(object sender, RoutedEventArgs e)
    {
        if (_manager is null)
        {
            return;
        }

        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        if (cell >= MaxCells)
        {
            return;
        }

        ToggleExpandCell(cell);
    }

    /// <summary>
/// 單格展開 ↔ 原佈局往返（F11／右鍵共用）。<b>不再重連任何串流。</b>
/// </summary>
    /// <remarks>
    /// 原本這裡走 <c>_manager.ConnectAsync(...)</c>，而它第一行就是
    /// <c>DisconnectAllAsync()</c>：按一次 F11 會拆掉全部 RTSP 連線、逐一 ffprobe
    /// 再重啟 ffmpeg，16 路時是數十秒全黑——正是「按了 F11 畫面變全黑好幾十秒再回來」
    /// 這個抱怨的來源。現在只改派格位（<see cref="ChannelManager.ReconcileAsync"/>），
    /// RTSP 連線與解碼行程完全保留。
    /// </remarks>
    /// <summary>
    /// 重建頻道快速列（QC_Live 的 channel%02d 按鈕列對齊）：一顆一個頻道＋「全部」。
    /// 依<b>目前頁簽</b>的牆序編號——點擊以牆序（不是資料庫 id）定位，與跳台/改派同一口徑。
    /// </summary>
    private void RebuildQuickBar()
    {
        if (QuickBarPanel is null)
        {
            return;
        }

        QuickBarPanel.Children.Clear();
        _quickButtons.Clear();

        var all = new System.Windows.Controls.Primitives.ToggleButton
        {
            Content = Localizer.T("Main.QuickAll"),
            ToolTip = Localizer.T("Main.QuickAllTip"),
            FontSize = 10,
            Padding = new Thickness(2, 6, 2, 6),
            Margin = new Thickness(0, 0, 0, 6),
            Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(0x26, 0x60, 0xAA)),
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Tag = -1,
        };
        all.Click += OnQuickAllClicked;
        QuickBarPanel.Children.Add(all);
        _quickButtons.Add(all);

        var wall = WallChannels();
        for (var i = 0; i < wall.Count; i++)
        {
            var wallIndex = i;
            var button = new System.Windows.Controls.Primitives.ToggleButton
            {
                Content = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                ToolTip = wall[i].Name,
                FontSize = 10,
                Padding = new Thickness(2, 5, 2, 5),
                Margin = new Thickness(0, 2, 0, 0),
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x2C, 0x49)),
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = wallIndex,
            };
            button.Click += OnQuickChannelClicked;
            QuickBarPanel.Children.Add(button);
            _quickButtons.Add(button);
        }

        UpdateQuickBarVisibility();
        UpdateQuickBarSelection();
    }

    /// <summary>點頻道按鈕：該台放到單格（已在單格且同一台＝還原全部；別台＝直接換台，不重連）。</summary>
    private void OnQuickChannelClicked(object sender, RoutedEventArgs e)
    {
        if (_manager is null || sender is not FrameworkElement { Tag: int wallIndex })
        {
            return;
        }

        var wall = WallChannels();
        if (wallIndex < 0 || wallIndex >= wall.Count)
        {
            return;
        }

        if (LayoutCombo.SelectedIndex == 0)
        {
            // 已在單格：同一台＝還原全部（F11 同一個往返）；別台＝只改派，不動佈局也不重連。
            if (_cellChannel[0] == wall[wallIndex].Id)
            {
                ToggleExpandCell(0);
                return;
            }

            _pendingSingleCell = wallIndex;
            _ = ApplyWallAsync(wallIndex);
            UpdateFooter();
            UpdateQuickBarSelection();
            return;
        }

        ToggleExpandCell(wallIndex);
    }

    /// <summary>點「全部」：還原整面（<c>ImmedSelAll</c> 語意）；已在整面時不做任何事。</summary>
    private void OnQuickAllClicked(object sender, RoutedEventArgs e)
    {
        if (LayoutCombo.SelectedIndex == 0)
        {
            ToggleExpandCell(0);
        }
    }

    /// <summary>同步快速列的選取亮光：單格顯示中的那台亮起，其餘熄掉。</summary>
    private void UpdateQuickBarSelection()
    {
        if (QuickBarPanel is null)
        {
            return;
        }

        var singleChannelId = LayoutCombo.SelectedIndex == 0 ? _cellChannel[0] : null;
        var wall = WallChannels();
        for (var i = 0; i < _quickButtons.Count; i++)
        {
            var button = _quickButtons[i];
            if (button.Tag is not int wallIndex || wallIndex < 0 || wallIndex >= wall.Count)
            {
                continue;
            }

            button.IsChecked = singleChannelId == wall[wallIndex].Id;
        }
    }

    /// <summary>依開關與沉浸模式顯示或收起快速列；沉浸模式一律收起（那格要給畫面）。</summary>
    private void UpdateQuickBarVisibility()
    {
        if (ChannelQuickBar is null)
        {
            return;
        }

        ChannelQuickBar.Visibility = _quickBarEnabled && !_monitorImmersive
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>開關頻道快速列（QC_Live 的按鈕列常駐；這裡給操作員關掉的自由），狀態記 <c>wall.quick_bar</c>。</summary>
    private bool SetQuickBarEnabled(bool enabled)
    {
        _quickBarEnabled = enabled;
        if (_store is not null)
        {
            new SettingsRepository(_store).Set(QuickBarEnabledKey, _quickBarEnabled ? "1" : "0");
        }

        UpdateQuickBarVisibility();
        return _quickBarEnabled;
    }

    /// <summary>
    /// 開/關第 0 面鏡像牆（QC_Live 的多螢幕監看對齊）。開：建窗、交給
    /// <see cref="MirrorWindowPlanner"/> 派置、依 <c>wall.mirror.split</c> 與
    /// <c>wall.mirror.group</c> 決定格數與來源；關：Shutdown 解除轉發。
    /// 幀轉發點在 <see cref="OnCellFrame"/>（解碼執行緒、格位過濾之前），不另開解碼行程、不重連。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 鏡像窗右上角的 ✕、Esc、以及「螢幕被拔掉」都會關掉它，而這三條路都不是走這裡的
    /// 開關分支——所以 <c>Closed</c> 必須把設定頁的勾選清掉。少了那一步，
    /// 勾選會一直顯示「開著」而畫面已經沒有第二份，操作員的結論是「這個開關壞了」。
    /// </para>
    /// <para>
    /// 來源與格數都在<b>改動當下</b>寫回設定，不等關窗：關窗有自己的收尾路徑（✕／Esc／拔螢幕），
    /// 漏掉就等於沒存到。
    /// </para>
    /// </remarks>
    private bool SetSecondScreenEnabled(bool enabled)
    {
        if (!enabled)
        {
            // 這裡是操作員在設定中心「取消第二螢幕」：把<b>所有</b>鏡像牆都收掉，不只是第 0 面。
            // 勾選狀態由 GetWallDisplayOption 回答「現在還有沒有鏡像牆」，只收第 0 面的話
            // 取消會立刻彈回勾選（還有第 1 面），看起來就是「這個開關按不動」。
            foreach (var mirror in _mirrors.ToArray())
            {
                mirror.Close();
            }

            return false;
        }

        return OpenMirrorWindow(0) is not null;
    }

    /// <summary>
    /// 開一面鏡像牆。<paramref name="index"/> 是它的序號（設定鍵與 Alt-Tab 標題都用它），
    /// 已經開著就回傳現有那一面。
    /// </summary>
    /// <remarks>
    /// 沒有空閒的非主螢幕時不開（回 <see langword="null"/>）：主螢幕上多一塊鏡像縮圖會蓋住
    /// 主牆，操作員看到的是「主畫面多了奇怪的圖」。唯一的例外是<b>單螢幕</b>上操作員自己
    /// 按的第 0 面——那是他明確要求的，沿用視窗化備用位置。
    /// </remarks>
    private WallMirrorWindow? OpenMirrorWindow(int index)
    {
        var existing = _mirrors.FirstOrDefault(m => m.Index == index);
        if (existing is not null)
        {
            return existing;
        }

        var plan = MirrorWindowPlanner.Plan(ScreensNow(), RememberedMirrorScreens(index + 1));
        var target = index < plan.Count ? plan[index].Screen : null;
        var singleScreen = System.Windows.Forms.Screen.AllScreens.Count(screen => !screen.Primary) == 0;
        var allowWindowed = index == 0 && singleScreen;
        if (target is null && !allowWindowed)
        {
            return null;
        }

        var mirror = new WallMirrorWindow(index) { Owner = this };
        if (_store is not null)
        {
            var settings = new SettingsRepository(_store);
            mirror.SetSplit(MirrorWallBudget.Resolve(settings.Get(MirrorKey(index, "split"))));
            mirror.SplitChanged += (_, cells) =>
            {
                settings.Set(MirrorKey(mirror.Index, "split"), cells.ToString(System.Globalization.CultureInfo.InvariantCulture));

                // 格數變了就要補一次狀態，不然新出現的格子要等下一秒才有徽章與燈。
                PushMirrorBadges();
            };

            mirror.SetSources(MirrorSources(), MirrorGroupId(settings.Get(MirrorKey(index, "group"))));
            mirror.SourceChanged += (_, _) =>
            {
                var groupId = mirror.SourceGroupId;
                settings.Set(
                    MirrorKey(mirror.Index, "group"),
                    groupId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? FollowTabSource);

                // 換來源就整面換人：重送格位（並清掉上一組的殘影）＋立刻補一次徽章。
                mirror.SetChannels(MirrorChannels(mirror));
                PushMirrorBadges();
            };
        }

        mirror.PlaceOn(target, allowWindowedFallback: allowWindowed);
        // 建窗後才寫：PlaceOn 在沒有落點時會關掉它（那個時候還不該記進「已開」）。
        _mirrors.Add(mirror);
        SyncMirrorSnapshot();
        // 新開的鏡像牆也要拿到桌布（§27）：不補的話它要等下一次改設定才會從深色底變成桌布。
        ApplyWallWallpaper();

        mirror.AddRequested += (_, _) => AddMirrorWindow();
        mirror.Closed += (_, _) =>
        {
            mirror.Shutdown();
            _mirrors.Remove(mirror);
            SyncMirrorSnapshot();
            PersistMirrorCount();
            UpdateMirrorCanAdd();

            // 這條路是 ✕／Esc／螢幕被拔掉：牆面自己改的狀態要回拋，設定頁的勾選才會跟著退。
            if (mirror.Index == 0)
            {
                RaiseWallDisplayOptionChanged(WallDisplayOption.SecondScreen);
            }
        };

        mirror.SetChannels(MirrorChannels(mirror));
        if (target is not null && _store is not null)
        {
            new SettingsRepository(_store).Set(MirrorKey(index, "screen"), target.DeviceName);
        }

        PushMirrorBadges();
        UpdateMirrorCanAdd();
        try
        {
            mirror.Show();
        }
        catch (Exception)
        {
            // 沒有可用桌面／視窗建立失敗：勾選要退回，不能讓設定頁說謊。
            mirror.Shutdown();
            _mirrors.Remove(mirror);
            SyncMirrorSnapshot();
            return null;
        }

        PersistMirrorCount();
        return mirror;
    }

    /// <summary>
    /// 「＋」：在還空著的螢幕上加一面。序號取目前最小的未用值（關掉第 0 面再開新的，
    /// 新的仍是第 0 面——設定頁那顆勾選管的就是它）。
    /// </summary>
    private void AddMirrorWindow()
    {
        var index = 0;
        while (_mirrors.Any(m => m.Index == index))
        {
            index++;
        }

        if (index >= MirrorWindowPlanner.MaxWindows)
        {
            return;
        }

        OpenMirrorWindow(index);
    }

    /// <summary>把「開了幾面」寫回設定：下次開機照它還原（0＝不要自動開）。</summary>
    /// <remarks>
    /// 關機時<b>不寫</b>：主視窗關閉會連帶關掉每一面鏡像牆，照著寫就變成「離開前開了三面，
    /// 下次啟動剩零面」——還原功能等於失效。收拾期間資料庫也可能已經收起來，寫入失敗
    /// 不該讓收尾多一條未處理例外。
    /// </remarks>
    private void PersistMirrorCount()
    {
        if (_store is null || _exiting)
        {
            return;
        }

        try
        {
            new SettingsRepository(_store).Set(
                MirrorCountKey, _mirrors.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception)
        {
            // 記不住開幾面不影響本次執行。
        }
    }

    /// <summary>
    /// 開機時還原上次開著的鏡像牆。螢幕比當時少時，多出來的牆不開（設定仍留著，
    /// 螢幕接回來再按「＋」就回到原本的分割與來源）。
    /// </summary>
    private void RestoreMirrorWindows()
    {
        if (_store is null || _exiting)
        {
            return;
        }

        var stored = new SettingsRepository(_store).Get(MirrorCountKey);
        if (!int.TryParse(
                stored,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out var count))
        {
            return;
        }

        count = Math.Clamp(count, 0, MirrorWindowPlanner.MaxWindows);
        for (var index = 0; index < count; index++)
        {
            // 還原失敗（螢幕不夠）就停：繼續往後開只會得到一堆沒有落點的窗。
            if (OpenMirrorWindow(index) is null)
            {
                break;
            }
        }
    }

    /// <summary>
    /// 每一面牆所在的螢幕（給 <see cref="MirrorWindowPlanner"/>）。長度＝<paramref name="windows"/> 與
    /// 「已開著的最大序號＋1」取大者：序號有洞時（關掉第 0 面、只留第 2 面）不能只算開著幾面，
    /// 否則第 0 面會被派到第 2 面正在用的螢幕上。
    /// </summary>
    private IReadOnlyList<string?> RememberedMirrorScreens(int windows)
    {
        var settings = _store is null ? null : new SettingsRepository(_store);
        var highest = _mirrors.Count == 0 ? -1 : _mirrors.Max(mirror => mirror.Index);
        var remembered = new string?[Math.Clamp(Math.Max(windows, highest + 1), 0, MirrorWindowPlanner.MaxWindows)];
        for (var index = 0; index < remembered.Length; index++)
        {
            // 已經開著的那一面以「現在實際在哪個螢幕」為準，比設定檔裡的舊值可靠
            // （操作員可能剛拔插過，設定還來不及更新）。
            remembered[index] = _mirrors.FirstOrDefault(m => m.Index == index)?.ScreenDeviceName
                ?? settings?.Get(MirrorKey(index, "screen"));
        }

        return remembered;
    }

    /// <summary>螢幕清單（給派置決策用的那一份；主螢幕也在裡面，由 planner 自己排除）。</summary>
    private static IReadOnlyList<MirrorScreenInfo> ScreensNow()
        => System.Windows.Forms.Screen.AllScreens
            .Select(screen => new MirrorScreenInfo(
                screen.DeviceName,
                screen.Primary,
                screen.WorkingArea.Left,
                screen.WorkingArea.Top,
                screen.WorkingArea.Width,
                screen.WorkingArea.Height))
            .ToArray();

    /// <summary>
    /// 螢幕拔插／換解析度後重新派置每一面鏡像牆。螢幕被拔掉的那一面關窗（不縮成主螢幕小窗），
    /// 其餘留在原地或遞補到空出來的螢幕。
    /// </summary>
    private void ReplanMirrorWindows()
    {
        if (_mirrors.Count == 0)
        {
            return;
        }

        var plan = MirrorWindowPlanner.Plan(ScreensNow(), RememberedMirrorScreens(0));

        // 用序號對應而不是清單順序：關掉第 0 面之後再按「＋」開回來，新那一面會排在清單尾端，
        // 用清單索引對 plan 會讓它的落點指到別人的螢幕（兩面牆疊在一起）。
        foreach (var placement in plan)
        {
            var mirror = _mirrors.FirstOrDefault(m => m.Index == placement.Index);
            if (mirror is null)
            {
                continue;
            }

            if (placement.Screen is not { } target)
            {
                mirror.Close();
                continue;
            }

            mirror.PlaceOn(target);
            if (_store is not null)
            {
                new SettingsRepository(_store).Set(MirrorKey(mirror.Index, "screen"), target.DeviceName);
            }
        }

        UpdateMirrorCanAdd();
    }

    /// <summary>還有空閒的非主螢幕時才顯示每一面牆的「＋」。</summary>
    private void UpdateMirrorCanAdd()
    {
        if (_mirrors.Count == 0 || _exiting)
        {
            return;
        }

        // 用「全部可能的序號」去問一次，再看有沒有某個沒開著的序號拿得到螢幕：
        // 只比數量（還有幾個螢幕 vs 開著幾面）會在序號有洞時說謊——那時還空著的螢幕
        // 可能被某個已開著的窗記住，新開的一面會被派到同一個螢幕上。
        var plan = MirrorWindowPlanner.Plan(ScreensNow(), RememberedMirrorScreens(MirrorWindowPlanner.MaxWindows));
        var canAdd = plan.Any(placement =>
            placement.HasScreen && _mirrors.All(mirror => mirror.Index != placement.Index));
        foreach (var mirror in _mirrors)
        {
            mirror.SetCanAdd(canAdd);
        }
    }

    /// <summary>鏡像牆目前的頻道來源（依 <c>wall.mirror.group</c> 還原；無效值退回「跟隨頁簽」）。</summary>
    private long? MirrorGroupId(string? stored)
        => long.TryParse(stored, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var id)
           && id > 0
           && _groups?.Get(id) is not null
            ? id
            : null;

    /// <summary>鏡像牆可選的來源：跟隨主牆頁簽 ＋ 各監看群組。</summary>
    private IReadOnlyList<MirrorSource> MirrorSources()
    {
        var sources = new List<MirrorSource>
        {
            new(null, Localizer.T("Main.MirrorSourceFollowTab")),
        };

        if (_groups is not null)
        {
            sources.AddRange(_groups.List().Select(g => new MirrorSource(g.Id, g.Name)));
        }

        return sources;
    }

    /// <summary>
    /// <paramref name="mirror"/> 這面牆要顯示的頻道：指定群組時是該群組的成員（依群組順序），
    /// 否則與主牆目前頁簽相同。每一面牆各自決定——三面牆可以固定三個不同群組。
    /// </summary>
    /// <remarks>
    /// 指定群組的頻道可能不在主牆格位上（<c>Cell = -1</c>）——那些工作階段仍在解碼（錄影需要），
    /// 所以在 <see cref="OnCellFrame"/> 比對頻道就送得到影格；少了那一條，第二螢幕只會是一片黑，
    /// 而且沒有任何錯誤訊息。
    /// </remarks>
    private IReadOnlyList<ChannelInfo> MirrorChannels(WallMirrorWindow mirror)
    {
        if (mirror.SourceGroupId is not long groupId || _groups is null)
        {
            return WallChannels();
        }

        var byId = _channelList.ToDictionary(c => c.Id);
        return _groups.ListChannelIds(groupId)
            .Where(byId.ContainsKey)
            .Select(id => byId[id])
            .ToList();
    }

    /// <summary>開關牆上事件面板；開啟時先補一次最近事件（背景查，回 UI 執行緒填）。</summary>
    private bool SetEventPanelEnabled(bool enabled)
    {
        _eventPanelEnabled = enabled;
        if (_store is not null)
        {
            new SettingsRepository(_store).Set(EventPanelEnabledKey, _eventPanelEnabled ? "1" : "0");
        }

        UpdateEventPanelVisibility();
        if (_eventPanelEnabled)
        {
            _ = LoadRecentEventsAsync();
        }

        return _eventPanelEnabled;
    }

    /// <summary>依開關與沉浸模式顯示或收起事件面板；沉浸模式一律收起。</summary>
    private void UpdateEventPanelVisibility()
    {
        if (EventPanel is null)
        {
            return;
        }

        EventPanel.Visibility = _eventPanelEnabled && !_monitorImmersive
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>
    /// 事件面板浮動化（§28）：拖標題列可把面板從「貼左側整條」變成浮在牆上的面板，
    /// 放開時把位置記到 <c>wall.event_panel.pos</c>。
    /// </summary>
    /// <remarks>
    /// 位置一律經 <see cref="WallOverlayPlacement.Clamp"/> 夾在監看區內——拖出畫面外的面板
    /// 沒有辦法再拖回來（它自己就是唯一的拖曳把手）。沉浸模式收起面板不影響位置，
    /// 退出沉浸後回到原本浮著的地方。
    /// </remarks>
    private void OnEventPanelHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (EventPanel is null || EventPanel.Parent is not FrameworkElement area)
        {
            return;
        }

        _eventPanelDragging = true;
        _eventPanelDragStart = e.GetPosition(area);
        _eventPanelDragOrigin = new Point(EventPanel.Margin.Left, EventPanel.Margin.Top);

        // 開始拖就從 Stretch 換成固定高度：VerticalAlignment 還是 Stretch 的話 Margin 改了也不會動。
        EventPanel.VerticalAlignment = VerticalAlignment.Top;
        EventPanel.Height = EventPanelFloatHeight;
        EventPanel.Margin = new Thickness(_eventPanelDragOrigin.X, _eventPanelDragOrigin.Y, 0, 0);
        EventPanelHeader.CaptureMouse();
        e.Handled = true;
    }

    private void OnEventPanelHeaderMouseMove(object sender, MouseEventArgs e)
    {
        if (!_eventPanelDragging || EventPanel is null || EventPanel.Parent is not FrameworkElement area)
        {
            return;
        }

        var position = e.GetPosition(area);
        var (x, y) = WallOverlayPlacement.Clamp(
            _eventPanelDragOrigin.X + (position.X - _eventPanelDragStart.X),
            _eventPanelDragOrigin.Y + (position.Y - _eventPanelDragStart.Y),
            EventPanel.Width,
            EventPanel.Height,
            area.ActualWidth,
            area.ActualHeight);
        EventPanel.Margin = new Thickness(x, y, 0, 0);
    }

    private void OnEventPanelHeaderMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_eventPanelDragging || EventPanel is null)
        {
            return;
        }

        _eventPanelDragging = false;
        EventPanelHeader.ReleaseMouseCapture();
        if (_store is not null)
        {
            new SettingsRepository(_store).Set(
                EventPanelPosKey,
                WallOverlayPlacement.Format(EventPanel.Margin.Left, EventPanel.Margin.Top));
        }
    }

    /// <summary>開機還原事件面板的浮動位置（§28）；沒存過或壞字維持原本貼左側整條。</summary>
    private void RestoreEventPanelPosition()
    {
        if (EventPanel is null || _store is null)
        {
            return;
        }

        var position = WallOverlayPlacement.Parse(new SettingsRepository(_store).Get(EventPanelPosKey));
        if (position is null)
        {
            return;
        }

        EventPanel.VerticalAlignment = VerticalAlignment.Top;
        EventPanel.Height = EventPanelFloatHeight;
        EventPanel.Margin = new Thickness(position.Value.X, position.Value.Y, 0, 0);
    }

    /// <summary>
    /// 監看區變小時把浮動事件面板夾回區內（§28）；貼左側整條（Stretch）不需要夾。
    /// </summary>
    /// <remarks>
    /// 不做這件事的話，把視窗縮小或拉高縮小率之後面板會有一半落在畫面外——它自己的標題列
    /// 是唯一的拖曳把手，跑出去就再也拖不回來。
    /// </remarks>
    private void ClampEventPanelToArea()
    {
        if (EventPanel is null || EventPanel.Parent is not FrameworkElement area)
        {
            return;
        }

        if (EventPanel.VerticalAlignment != VerticalAlignment.Top)
        {
            return;
        }

        var (x, y) = WallOverlayPlacement.Clamp(
            EventPanel.Margin.Left,
            EventPanel.Margin.Top,
            EventPanel.Width,
            EventPanel.Height,
            area.ActualWidth,
            area.ActualHeight);
        EventPanel.Margin = new Thickness(x, y, 0, 0);
    }

    /// <summary>設定中心「監看牆顯示」區塊讀取目前的顯示狀態（回傳牆面真正的狀態）。</summary>
    public bool GetWallDisplayOption(WallDisplayOption option) => option switch
    {
        WallDisplayOption.QuickBar => _quickBarEnabled,
        WallDisplayOption.EventPanel => _eventPanelEnabled,
        WallDisplayOption.AlarmPopup => _alarmPopupEnabled,
        WallDisplayOption.SecondScreen => _mirrors.Count > 0,
        WallDisplayOption.AiOverlay => _aiVisible,
        _ => false,
    };

    /// <summary>
    /// 設定中心「監看牆顯示」區塊切換一個項目；回傳<b>實際生效</b>值。
    /// </summary>
    /// <remarks>
    /// 回傳值不是要求值的回音：AI 疊加沒有 <c>ai</c> 授權、第二螢幕視窗建立失敗時要退回，
    /// 否則設定頁的勾選會與畫面不一致，而操作員只會覺得「勾了沒用」。
    /// </remarks>
    public bool SetWallDisplayOption(WallDisplayOption option, bool enabled) => option switch
    {
        WallDisplayOption.QuickBar => SetQuickBarEnabled(enabled),
        WallDisplayOption.EventPanel => SetEventPanelEnabled(enabled),
        WallDisplayOption.AlarmPopup => SetAlarmPopupEnabled(enabled),
        WallDisplayOption.SecondScreen => SetSecondScreenEnabled(enabled),
        WallDisplayOption.AiOverlay => SetAiOverlayEnabled(enabled),
        _ => false,
    };

    /// <summary>牆面自己改動了顯示項目時回拋給設定頁（目前只有鏡像窗被 ✕／Esc 關掉）。</summary>
    public event EventHandler<WallDisplayOption>? WallDisplayOptionChanged;

    private void RaiseWallDisplayOptionChanged(WallDisplayOption option)
        => WallDisplayOptionChanged?.Invoke(this, option);

    /// <summary>把最近一天的條列補進面板（新在上、最多 <see cref="EventPanelCapacity"/> 列）。</summary>
    private async Task LoadRecentEventsAsync()
    {
        if (_store is null)
        {
            return;
        }

        try
        {
            var toUtc = DateTime.UtcNow;
            var events = await Task.Run(() => _alarmEvents?.ListByRange(null, toUtc.AddDays(-1), toUtc)
                ?? []).ConfigureAwait(true);

            if (!_eventPanelEnabled || EventPanelList is null)
            {
                return;
            }

            EventPanelList.ItemsSource = events
                .TakeLast(EventPanelCapacity)
                .Reverse()
                .Select(ToEventRow)
                .ToList();
        }
        catch (Exception ex)
        {
            // 面板是加值功能：查不到（磁碟忙、鎖）就保持現狀，不能把每秒刷新打掉。
            HintText.Text = string.Format(Localizer.T("Main.EventPanelLoadFail"), ex.Message);
        }
    }

    /// <summary>把一筆事件接到面板最上面（RouteAlarm 可能來自解碼執行緒，呼叫端須已回到 UI）。</summary>
    private void AppendEventPanel(AlarmEventRecord record)
    {
        if (!_eventPanelEnabled || EventPanelList is null)
        {
            return;
        }

        var existing = EventPanelList.ItemsSource as IReadOnlyList<EventRow> ?? [];
        var rows = new List<EventRow> { ToEventRow(record) };
        rows.AddRange(existing.Take(EventPanelCapacity - 1));
        EventPanelList.ItemsSource = rows;
    }

    private EventRow ToEventRow(AlarmEventRecord record)
        => new(
            record.StartUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            $"{ChannelName(record.ChannelId)} · {EventTypeText.Label(record.EventType)}{(string.IsNullOrEmpty(record.Detail) ? string.Empty : $" · {EventDetailText.Format(Localizer.Lang, record.Detail)}")}",
            record.ChannelId);

    /// <summary>點事件列＝選取那台的格位（跟頁尾警報列點擊同一個行為）。</summary>
    private void OnEventPanelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EventPanelList?.SelectedItem is EventRow row)
        {
            var cell = GetCell(row.ChannelId);
            if (cell >= 0)
            {
                SelectCell(cell);
            }
        }
    }

    private void ToggleExpandCell(int cell)
    {
        if (_manager is null)
        {
            return;
        }

        var goSingle = LayoutCombo.SelectedIndex != 0;
        if (goSingle)
        {
            _preFullscreenLayout = LayoutCombo.SelectedIndex;
            _pendingSingleCell = cell;
            LayoutCombo.SelectedIndex = 0;
            _expandInProgress = true;
        }
        else
        {
            _pendingSingleCell = 0;
            LayoutCombo.SelectedIndex = _preFullscreenLayout is > 0 and <= MaxLayoutIndex ? _preFullscreenLayout : 1;
            _expandInProgress = false;
        }

        // 這裡刻意不自己呼叫 ReconcileAsync：設定 SelectedIndex 會同步觸發 OnLayoutChanged，
        // 由那裡統一對齊格位。兩邊都呼叫會讓兩個 reconcile 疊在一起 racing。
        UpdateFooter();
    }

    private static readonly System.Windows.Input.Key[] HandledPreviewKeys =
        [System.Windows.Input.Key.F11, System.Windows.Input.Key.Escape,
         System.Windows.Input.Key.F2, System.Windows.Input.Key.F4,
         System.Windows.Input.Key.F5, System.Windows.Input.Key.F6];

    /// <summary>F11＝單格展開/還原（ESC 退出展開，非展開時 ESC 退出全螢幕）；F2＝設定、F4＝回放、
    /// F5＝事件中心、F6＝警報管理器（配合 M194 單例重用，連按不重複開窗）。</summary>
    private async void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!HandledPreviewKeys.Contains(e.Key))
        {
            return;
        }

        // 原本無條件 e.Handled = true：即使 _manager 為 null、F11 什麼也沒做，
        // 按鍵仍被吞掉，該快捷鍵對上層（子視窗、輸入框）也失效。
        // 只有真的會執行動作才標記已處理。
        if (e.Key == System.Windows.Input.Key.F11)
        {
            if (_manager is null)
            {
                return;
            }

            e.Handled = true;
            ToggleExpandCell(_selectedCell >= 0 ? _selectedCell : 0);
        }
        else if (e.Key == System.Windows.Input.Key.Escape)
        {
            // ESC 先退出「單格展開」；若不在展開狀態則退出全螢幕（滿版）回到可調整大小的視窗。
            if (_expandInProgress &&
                LayoutCombo.SelectedIndex == 0 &&
                _preFullscreenLayout is (> 0 and <= MaxLayoutIndex))
            {
                e.Handled = true;
                ToggleExpandCell(0);
            }
            else if (_monitorImmersive)
            {
                // 沉浸模式先退：它包著視窗全螢幕，直接退視窗全螢幕會留下隱藏的頂欄與頁籤。
                e.Handled = true;
                SetMonitorImmersive(false);
            }
            else if (_isWindowFullScreen)
            {
                e.Handled = true;
                SetWindowFullScreen(false);
            }
        }
        else
        {
            e.Handled = true;
            if (e.Key == System.Windows.Input.Key.F2)
            {
                OpenSettingsWindow();
            }
            else if (e.Key == System.Windows.Input.Key.F4)
            {
                OnPlaybackClicked(this, new RoutedEventArgs());
            }
            else if (e.Key == System.Windows.Input.Key.F5)
            {
                OpenEventCenter();
            }
            else if (e.Key == System.Windows.Input.Key.F6)
            {
                OpenAlarmManagerWindow();
            }
        }
    }

    private async void OnCtxRecord(object sender, RoutedEventArgs e)
    {
        if (_manager is null)
        {
            return;
        }

        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        if (cell < 0 || cell >= MaxCells || _cellChannel[cell] is not int channelId)
        {
            return;
        }

        var next = !_manager.IsRecording(channelId);
        var blocked = await _manager.SetRecordingAsync(channelId, next);
        if (blocked is not null)
        {
            ReportRecordingBlocked(blocked);
            return;
        }

        _licenseLimits?.Clear(channelId);
        RecBadge.Visibility = _manager.AnyRecording() ? Visibility.Visible : Visibility.Collapsed;
        // 提示要指向實際寫入的目錄：M311 起資料夾以頻道名稱命名，若仍顯示 ch{id}，
        // 操作員會到一個不存在（或舊的）目錄找檔案。與 SegmentRecorder 同一套命名規則。
        var folder = _store is null
            ? RecordingFolderNaming.LegacyName(channelId)
            : RecordingFolderNaming.ResolveFor(_store, channelId) ?? RecordingFolderNaming.LegacyName(channelId);
        HintText.Text = next
            ? string.Format(Localizer.T("Main.RecordingNow"), Path.Combine(_recordingsRoot, folder))
            : Localizer.T("Main.RecordingStopped");
        UpdateFooter();
    }

    private void OnCtxOpenEvents(object sender, RoutedEventArgs e) => OnEventClicked(sender, e);

    private int CtxChannelId(object sender)
    {
        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        return cell >= 0 && cell < MaxCells && _cellChannel[cell] is int channelId ? channelId : -1;
    }

    private void OnCtxPlaybackChannel(object sender, RoutedEventArgs e)
    {
        var channelId = CtxChannelId(sender);
        if (channelId < 0)
        {
            return;
        }

        // 右鍵「回放此頻道」＝看這台剛才的畫面，所以直接起播；沿用中的回放視窗也一樣切過去就播，
        // 否則第二次右鍵只會把焦點移到一個還停在上一個頻道靜止畫面的視窗。
        OpenChild(
            new PlaybackWindow(_store!, channelId, null, autoPlayLatest: true, playbackFinalizer: _playbackFinalizer),
            w => ((PlaybackWindow)w).FocusChannelAndPlay(channelId));

    }

    private void OnCtxExportChannel(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            HintText.Text = Localizer.T("Main.AdminOnly");
            return;
        }

        var channelId = CtxChannelId(sender);
        if (channelId < 0)
        {
            return;
        }

        OpenChild(new ExportWindow(_store!, _dataRoot, channelId), w => ((ExportWindow)w).FocusChannel(channelId));
    }

    private void OnCtxEventsChannel(object sender, RoutedEventArgs e)
    {
        var channelId = CtxChannelId(sender);
        if (channelId < 0)
        {
            return;
        }

        OpenChild(new EventCenterWindow(_store!, channelId, _manager?.Alerts, playbackFinalizer: _playbackFinalizer), w => ((EventCenterWindow)w).FocusChannel(channelId));
    }

    /// <summary>
    /// 對講：把一個音訊檔送到這一格攝影機的喇叭（§14.1 #11）。
    /// </summary>
    /// <remarks>
    /// 對講的實體在 <see cref="TalkService"/>：這裡只負責取得該頻道的 RTSP 位址、挑檔案、
    /// 啟動後等待播完，並把結果寫回 <see cref="HintText"/>。對講特別需要一個看得到的結果——
    /// 送出去卻沒聲音時，畫面上若毫無反應，操作員只會以為是自己按錯。
    /// </remarks>
    private async void OnCtxTalk(object sender, RoutedEventArgs e)
    {
        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        var channelId = CtxChannelId(sender);
        if (channelId < 0)
        {
            return;
        }

        var url = _manager?.ChannelSessionFor(channelId)?.Url;
        if (string.IsNullOrWhiteSpace(url))
        {
            HintText.Text = Localizer.T("Talk.NoStream");
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("Talk.PickTitle"),
            Filter = Localizer.T("Talk.FileFilter"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var talkSession = new TalkService().Start(new TalkRequest(channelId, url, dialog.FileName));
            HintText.Text = string.Format(Localizer.T("Talk.Sending"), Path.GetFileName(dialog.FileName));
            var code = await talkSession.WaitAsync();
            HintText.Text = code == 0
                ? Localizer.T("Talk.Done")
                : string.Format(
                    Localizer.T("Talk.Failed"),
                    code.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            // 找不到供應商、ffmpeg 不在 PATH、裝置拒收都會走到這裡；不吞掉，讓操作員看得到原因。
            PushAlert(string.Format(Localizer.T("Talk.Failed"), ex.Message), cell);
        }
    }

    private void OnCtxPtz(object sender, RoutedEventArgs e)
    {
        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        if (cell < 0 || cell >= MaxCells || _cellChannel[cell] is not int channelId)
        {
            return;
        }

        OpenPtz(channelId);
    }

    /// <summary>
    /// 把目前這一格的畫面存成 PNG。
    /// </summary>
    /// <remarks>
    /// 整個方案原本沒有任何「把畫面存成圖片」的程式路徑——事件快照只會在
    /// 運動／AI／防破壞真的觸發時產生，操作員想留一張「當時就是這樣」的證據
    /// 只能靠截圖程式。存的是 <see cref="WriteableBitmap"/>，也就是使用者在畫面上
    /// 實際看到的畫面，而不是原始解碼幀：兩者在下拉／裁切時並不相同，
    /// 而爭議時要的是前者。
    /// </remarks>
    private void OnCtxSnapshot(object sender, RoutedEventArgs e)
    {
        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        CaptureCellSnapshot(cell);
    }

    /// <summary>對一格畫面截圖存證（右鍵與警報連動共用）。</summary>
    private void CaptureCellSnapshot(int cell)
    {
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        if (_cellImages[cell]?.Source is not WriteableBitmap bmp)
        {
            PushAlert(Localizer.T("Snapshot.NoFrame"), cell);
            return;
        }

        try
        {
            var dir = Path.Combine(_dataRoot, "snapshots");
            Directory.CreateDirectory(dir);

            var channelId = _cellChannel[cell];
            var stem = $"ch{(channelId ?? cell + 1):000}-{DateTime.Now:yyyyMMdd-HHmmss}";
            var path = Path.Combine(dir, stem + ".png");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(path);
            encoder.Save(stream);

            HintText.Text = string.Format(Localizer.T("Snapshot.Saved"), path);
            PushAlert(string.Format(Localizer.T("Snapshot.Saved"), Path.GetFileName(path)), cell);
        }
        catch (Exception ex)
        {
            // 磁碟滿、權限不足、快照資料夾被防毒鎖住都是現場會遇到的情況。
            PushAlert(string.Format(Localizer.T("Snapshot.SaveFailed"), ex.Message), cell);
        }
    }

    private void OnCtxDiagnostics(object sender, RoutedEventArgs e)
    {
        var cell = Convert.ToInt32(((MenuItem)sender).Tag);
        if (cell is < 0 or >= MaxCells || _cellChannel[cell] is not int channelId)
        {
            return;
        }

        RecordingStallInfo? stall = _recordingStalls.TryGetValue(channelId, out var st) ? st : null;
        var session = _manager?.ChannelSessionFor(channelId);

        OpenChild(new ChannelDiagnosticsWindow(
            ChannelName(channelId),
            channelId,
            _cellStates[cell],
            session?.Url ?? string.Empty,
            session?.LastFrameUtc ?? DateTime.MinValue,
            _manager?.Diagnostic(channelId) ?? string.Empty,
            _manager?.ReconnectReason(channelId),
            stall,
            TryObservedBitrate(channelId)));
    }

    private void OnMapClicked(object sender, RoutedEventArgs e) => OpenMapWindow();

    /// <summary>
    /// §443 啟動門禁×IO×地圖輪詢計時器（每 <see cref="AccessIoMapIntervalMs"/> 毫秒一次）。
    /// </summary>
    private void StartAccessIoMapTimer()
    {
        _accessIoMapTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(AccessIoMapIntervalMs) };
        _accessIoMapTimer.Tick += async (_, _) => await TickAccessIoMapAsync();
        _accessIoMapTimer.Start();
    }

    /// <summary>§443 門禁×IO×地圖整合開關（<see cref="AccessIoMapSettingKey"/>；未設定視為開啟）。</summary>
    private bool IsAccessIoMapEnabled()
    {
        if (_store is null)
        {
            return false;
        }

        try
        {
            return new SettingsRepository(_store).Get(AccessIoMapSettingKey) is not "0";
        }
        catch (Exception)
        {
            // 讀設定失敗時安全降級：這一輪不跑，不要讓計時器把例外拋到 UI 執行緒。
            return false;
        }
    }

    /// <summary>
    /// §443 輪詢一次：把 <c>IoMonitorHost.States</c> 的 DI 值經 <c>io_ports</c> 對應成接點後餵給
    /// <see cref="AccessDoorIoMonitor.PollAsync"/>（門磁／出口按鈕／火警 DI），再
    /// <see cref="AccessIoTriggerEngine.DrainDueAsync"/> 寫出到期動作（脈衝到期寫回關閉）。
    /// 沒有 IO 模組或沒有接點時 diStates 為空，仍會跑門未關檢查；任何例外只記日誌不中斷計時器。
    /// </summary>
    private async Task TickAccessIoMapAsync()
    {
        if (_store is null || _accessDoorIoMonitor is null || _accessIoTriggerEngine is null)
        {
            _accessIoMapStatus = "off";
            return;
        }

        if (!IsAccessIoMapEnabled())
        {
            _accessIoMapStatus = "disabled";
            return;
        }

        try
        {
            var diStates = new Dictionary<int, bool>();
            if (_ioHost is { } ioHost)
            {
                var ports = new IoPortRepository(_store);
                foreach (var device in new IoRepository(_store).ListDevices())
                {
                    foreach (var state in ioHost.States((int)device.Id))
                    {
                        if (ports.FindByIoChannel((int)state.ChannelId) is { Kind: IoPortKind.Di } port)
                        {
                            diStates[(int)port.Id] = state.Active;
                        }
                    }
                }
            }

            var now = DateTime.UtcNow;
            await _accessDoorIoMonitor.PollAsync(diStates, now);
            await _accessIoTriggerEngine.DrainDueAsync(now);
            _accessIoMapStatus = $"ok:{diStates.Count}";
        }
        catch (Exception ex)
        {
            _accessIoMapStatus = "error";
            OnIoRuleActionLog($"門禁×IO×地圖輪詢失敗：{ex.Message}");
        }
    }

    /// <summary>開啟電子地圖視窗。gis 旗標限定（M209）。</summary>
    /// <param name="locateChannelId">開啟後要定位並閃爍的頻道（IO 規則的地圖動作帶入）。</param>
    private void OpenMapWindow(int? locateChannelId = null)
    {
        if (!RequireFeature(LicenseFeatures.Gis))
        {
            return;
        }

        var window = new MapWindow(_store!, locateChannelId, "camera", manager: _manager, playbackFinalizer: _playbackFinalizer, ioHost: _ioHost);
        ApplyAssignedScreen(window, ScreenAssignment.EMapKey);
        OpenChild(window);
    }

    /// <summary>開啟統圖報表視窗（M60，§14.7 #9 統計報表）。admin 限定。</summary>
    private void OpenReportsWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new ReportsWindow(_store!, _dataRoot));
    }

    private void OnReportsClicked(object sender, RoutedEventArgs e) => OpenReportsWindow();

    /// <summary>開啟稽核日誌視窗（M109，§14.1 資安治理）。admin 限定。</summary>
    private void OpenAuditWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new AuditLogWindow(_store!, _dataRoot));
    }

    private void OnAuditClicked(object sender, RoutedEventArgs e) => OpenAuditWindow();

    /// <summary>開啟跨來源法證檢索視窗（M97，§14.7 #7）。唯讀檢索，不限 admin。</summary>
    private void OpenSearchWindow() => OpenChild(new SearchWindow(_store!));

    private void OnSearchClicked(object sender, RoutedEventArgs e) => OpenSearchWindow();

    /// <summary>開啟系統健康視窗（M147，§14.7 #2）。唯讀量測，不限 admin。</summary>
    private void OpenSystemHealthWindow() => OpenChild(new SystemHealthWindow(_store));

    private void OnSystemHealthClicked(object sender, RoutedEventArgs e) => OpenSystemHealthWindow();

    /// <summary>開啟智慧牆視窗（M105/M106，§14.7 #14）：版面編輯與警報牆快照。</summary>
    private void OpenSmartwallWindow() => OpenChild(new SmartwallWindow(_store!));

    private void OnSmartwallClicked(object sender, RoutedEventArgs e) => OpenSmartwallWindow();

    /// <summary>開啟 POS 交易視窗（M93/M104/M113，§14.7 #8）：匯入、查詢與對帳。</summary>
    private void OpenPosWindow() => OpenChild(new PosWindow(_store!));

    private void OnPosClicked(object sender, RoutedEventArgs e) => OpenPosWindow();

    /// <summary>開啟邊緣補抓視窗（M94，§14.7 #10）：SD 網址、建立與執行補抓、回灌為區段。</summary>
    private void OpenEdgeBackfillWindow() => OpenChild(new EdgeBackfillWindow(_store!, ResolveDataRoot()));

    private void OnEdgeBackfillClicked(object sender, RoutedEventArgs e) => OpenEdgeBackfillWindow();

    /// <summary>開啟複合事件規則視窗（M62，§5.10）。admin 限定。</summary>
    private void OpenRulesWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        // eventRulesChanged 重建複合事件規則求值器；IO 連動規則由設定中心直接通知
        // 攝影機乾接點與 Modbus 兩個宿主，規則視窗不再經手 IO 設定。
        // 漏接事件回呼的話，複合規則改完要重啟才生效。
        OpenChild(new RulesWindow(
            _store!,
            eventRulesChanged: RebuildEventRules,
            runTaskNow: id => _taskHost is null ? Task.FromResult<string?>(null) : _taskHost.RunNowAsync(id),
            alarmCounts: GetRuleAlarmCounts,
            acknowledgeRule: AcknowledgeRuleAlarms,
            acknowledgeAll: AcknowledgeAllRuleAlarms));
    }

    private void OnRulesClicked(object sender, RoutedEventArgs e) => OpenRulesWindow();

    /// <summary>開啟影片摘要視窗（M63，§5.9）。admin 限定。</summary>
    private void OpenSynopsisWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new SynopsisWindow(_store!, _dataRoot));
    }

    private void OnSynopsisClicked(object sender, RoutedEventArgs e) => OpenSynopsisWindow();

    /// <summary>開啟保存鎖定視窗（M66，§14.1 #13）。admin 限定。</summary>
    private void OpenLegalHoldWindow()
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        OpenChild(new LegalHoldWindow(_store!, allowRevoke: SessionContext.IsAdmin));
    }

    private void OnLegalHoldClicked(object sender, RoutedEventArgs e) => OpenLegalHoldWindow();

    /// <summary>開啟巡航排程視窗（M72，§47）。schedule 旗標限定（M218，與 /api/patrols 閘門一致）。</summary>
    private void OpenPatrolWindow()
    {
        if (!RequireAdmin() || !RequireFeature(LicenseFeatures.Schedule))
        {
            return;
        }

        OpenChild(new PatrolWindow(_store!, _patrolHost));
    }

    private void OnPatrolClicked(object sender, RoutedEventArgs e) => OpenPatrolWindow();

    /// <summary>巡邏失敗：走同一套警示路徑，操作員不必開啟巡航視窗才知道巡邏沒在動。</summary>
    private void OnPatrolFailed(object? sender, int channelId)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var cell = GetCell(channelId);
            if (cell >= 0)
            {
                PushAlert(string.Format(Localizer.T("Main.PatrolFailed"), ChannelName(channelId)), cell);
            }
        }));
    }

    /// <summary>開啟感測器 IO 測試視窗（M75，§14.1 #16）。</summary>
    /// <summary>開啟感測 IO 視窗。gis 旗標限定（M209）。</summary>
    private void OpenIoWindow()
    {
        if (!RequireFeature(LicenseFeatures.Gis))
        {
            return;
        }

        // Modbus 寫入器讓 IO 視窗的手動切換也能打到 Modbus 線圈（與監視宿主同一套路由）。
        OpenChild(new IoWindow(
            _store!,
            new ModbusIoOutputWriter(
                new IoPortRepository(_store!),
                (ioChannelId, on) => _ioHost!.WriteOutputByIoChannelAsync(ioChannelId, on)),
            new IoSopRepository(_store!),
            _notify,
            RouteIoRuleAlarmAsync,
            OnIoRuleHostActionAsync,
            AcknowledgeAllAlarms,
            OnIoRuleActionLog));
    }

    private void OnIoClicked(object sender, RoutedEventArgs e) => OpenIoWindow();

    /// <summary>開啟雙碼流切流調整視窗（M77，§15.2）。</summary>
    private void OpenStreamSwitchWindow()
    {
        OpenChild(new StreamSwitchWindow(_store!, _manager));
    }

    private void OnStreamClicked(object sender, RoutedEventArgs e) => OpenStreamSwitchWindow();

    /// <summary>
    /// 開啟音訊感測測試視窗（M79，§5.8 L1）。
    ///
    /// 音訊事件屬事件 AI（§19.4 入口對應），遠端 <c>/api/audio</c> 由閘門擋 <c>ai</c>；
    /// 只擋管理員會讓遠端被擋、本機可繞，等於沒有合併檢查。
    /// </summary>
    private void OpenAudioWindow()
    {
        if (!RequireAdmin() || !RequireFeature(LicenseFeatures.Ai))
        {
            return;
        }

        OpenChild(new AudioWindow(_store!));
    }

    private void OnAudioClicked(object sender, RoutedEventArgs e) => OpenAudioWindow();

    /// <summary>開啟 Failover 容錯測試/監控視窗（M88，§14.7 #9）。</summary>
    private void OpenFailoverWindow()
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenChild(new FailoverWindow(_store!));
    }

    private void OnFailoverClicked(object sender, RoutedEventArgs e) => OpenFailoverWindow();

    private void OpenPtz(int channelId)
    {
        if (!RequireAdmin())
        {
            return;
        }

        if (_store is not SqliteStore store)
        {
            return;
        }

        var channel = _channelList.FirstOrDefault(c => c.Id == channelId);
        if (channel is null)
        {
            return;
        }

        if (channel.DeviceId is not int deviceId)
        {
            MessageBox.Show(this, Localizer.T("Main.PtzNotBound"), Localizer.T("Main.PtzTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var device = new DeviceRepository(store, new AuditLogRepository(store)).Get(deviceId);
        if (device is null)
        {
            MessageBox.Show(this, Localizer.T("Main.PtzDeviceMissing"), Localizer.T("Main.PtzTitle"),
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        OpenChild(new PtzWindow(store, channel, device), null, $"ptz-{channelId}");
    }

    private static bool IsTargetClass(string cls) =>
        cls is "person" or "car" or "bus" or "truck" or "motorcycle" or "bicycle";

    private Image? CellImage(int cell) => cell is >= 0 and < MaxCells ? _cellImages[cell] : null;

    private TextBlock? CellText(int cell) => cell is >= 0 and < MaxCells ? _cellTexts[cell] : null;

    /// <summary>
    /// 目前沒有即時影格時，依格位狀態顯示佔位圖：未指派頻道＝<c>Disable.png</c>，已指派但斷線＝<c>Invisible.png</c>。
    /// </summary>
    /// <remarks>
    /// 監看牆上「空格」與「斷線」必須一眼看得出來。兩者原本都是黑底加「未連線」文字，
    /// 操作員分不出「這格還沒配頻道」和「配了但攝影機掛了」，得逐格讀文字才知道。
    /// 有即時影格時（見 <see cref="_bitmap"/>）不覆蓋，交由幀路徑顯示。
    /// </remarks>
    private void ShowCellPlaceholder(int cell)
    {
        if (CellImage(cell) is not { } img)
        {
            return;
        }

        if (_bitmap[cell] is { } live)
        {
            img.Stretch = Stretch.UniformToFill;
            img.Source = live;
            return;
        }

        // 佔位圖（640×360，16:9）就是格位的底圖：用 UniformToFill 鋪滿格子——
        // 16:9 格位剛好零裁切；牆鋪滿後被拉寬的格位輕微裁掉上下緣，不變形。
        // Uniform 會讓它縮在格子中央、四周露底，正是「Disable.png 沒有滿版」的原因。
        img.Stretch = Stretch.UniformToFill;
        img.Source = _cellChannel[cell] is null ? NoChannelImage() : DisconnectedImage();
    }

    private BitmapSource? NoChannelImage() => _cellNoChannelImage ??= LoadPlaceholder("Disable.png");

    private BitmapSource? DisconnectedImage() => _cellDisconnectedImage ??= LoadPlaceholder("Invisible.png");

    /// <summary>
    /// 載入佔位圖；檔案缺失不能讓整個監看區掛掉，故缺檔時回 <c>null</c>（該格只留底色）。
    /// </summary>
    private static BitmapSource? LoadPlaceholder(string fileName)
    {
        try
        {
            return CreateBitmap(fileName);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void SetCellSource(int cell, BitmapSource? source)
    {
        if (CellImage(cell) is not { } img)
        {
            return;
        }

        // 即時影格要填滿格位（不變形裁切），佔位圖則維持原比例（見 ShowCellPlaceholder）。
        if (source is not null)
        {
            img.Stretch = Stretch.UniformToFill;
        }

        img.Source = source;
    }

    private void SetCellStatus(int cell, string text, SolidColorBrush? brush)
    {
        if (CellText(cell) is not { } block)
        {
            return;
        }

        block.Text = text;
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        if (brush is not null)
        {
            block.Foreground = brush;
        }
    }

    /// <summary>每秒刷新每格徽章、AI 策略與狀態文字（M12）。</summary>
    /// <remarks>
    /// 側欄「頻道總覽」已移除；這裡只保留每格本身的刷新。徽章顯示頻道名與錄影狀態／
    /// 未錄原因，而狀態文字不能只在幀事件時更新——串流卡住時不會再送新影格，文字會凍結在
    /// 最後一幀的數字，正好在最需要看出「畫面愈拖愈舊」時沒有變化。
    /// </remarks>
    private void UpdateCellStatus()
    {
        UpdateClock();
        UpdateBadges();
        UpdateAiPolicy();
        UpdateCellMetrics();
        UpdateCellOsdTime();

        // 每 5 秒一行診斷（同一條 1 秒計時器，不另外開一條）。
        if (++_liveLogTick >= 5)
        {
            _liveLogTick = 0;
            WriteLiveDiagnostics();
        }
    }

    /// <summary>頁尾狀態列的目前日期時間時鐘（本機時間，每秒更新）。</summary>
    /// <remarks>
    /// 操作員對照即時畫面與事件時間時需要一個可信的當下時間；監看畫面本身沒有 OSD，
    /// 事件列也只有分秒，看不到日期。用本機時間（<see cref="DateTime.Now"/>）而非 UTC，
    /// 因為畫面上的事件列、錄影檔名同樣是本機時間，兩者必須一致才對得起來。
    /// </remarks>
    private void UpdateClock()
    {
        ClockText.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    }

    /// <summary>
    /// 每秒更新各格的 fps／畫面年齡文字。
    /// </summary>
    /// <remarks>
    /// 必須獨立於幀事件定時刷新：串流卡住時不會再送新影格，若只在幀事件時更新，
    /// 文字就會停在「最後一張影格當下」的數字——正好在畫面開始愈拖愈舊的時候
    /// 看不到任何變化，指示器等於白做。
    /// <para>
    /// 一律走 <see cref="ApplyCellState"/>：這條每秒執行的路徑曾經直接呼叫
    /// <see cref="RenderCellStatusText"/>，於是一秒內就把「錄影失敗 N 次」換成正常的
    /// fps 文字，而紅色色條仍留在原地——現場看到的是「畫面正常、下方的線是紅色的」，
    /// 且畫面上再也找不到原因。<see cref="ApplyCellState"/> 是狀態的唯一投影點，
    /// 停滯與否由它決定，每秒刷新只能沿用它，不能繞過它。
    /// </para>
    /// </remarks>
    private void UpdateCellMetrics()
    {
        for (var i = 0; i < MaxCells; i++)
        {
            if (_cellStates[i] == RtspState.Streaming)
            {
                ApplyCellState(i, _cellStates[i]);
            }
        }
    }

    /// <summary>
    /// 該頻道「不該錄」的白話原因；沒有阻擋時回 null（讓呼叫端顯示一般狀態）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 存在的理由是那種最難查的失效：操作員設定頁勾了「全時」，
    /// 但磁碟上沒有檔案、log 也乾淨、沒有任何錯誤。沒有這個原因顯示，
    /// 唯一能確認的方法是讀程式碼。
    /// </para>
    /// <para>
    /// <paramref name="mode"/> 是為了去掉重複句：事件模式的「僅事件錄影」與手動模式的
    /// 「僅手動錄影」在徽章已經寫了錄影方式之後只是同一句話說兩次，讀起來像兩個不同的問題。
    /// 其餘原因（頻道停用、未設位址、排程外）都是操作員真正需要的資訊，一律保留。
    /// </para>
    /// </remarks>
    private static string? BlockLabel(RecordingBlockReason? block, RecordingMode? mode) => block switch
    {
        null => null,
        RecordingBlockReason.ManualOnly when mode == RecordingMode.Manual => null,
        RecordingBlockReason.EventOnly when mode == RecordingMode.Event => null,
        RecordingBlockReason.ChannelDisabled => Localizer.T("Main.BlockChannelDisabled"),
        RecordingBlockReason.NoStreamUrl => Localizer.T("Main.BlockNoStreamUrl"),
        RecordingBlockReason.ManualOnly => Localizer.T("Main.BlockManualOnly"),
        RecordingBlockReason.EventOnly => Localizer.T("Main.BlockEventOnly"),
        RecordingBlockReason.OutsideSchedule => Localizer.T("Main.BlockOutsideSchedule"),
        _ => null,
    };

    /// <summary>
    /// 錄影方式在徽章上的短標籤。未知值回 <see langword="null"/>：徽章是操作員判斷
    /// 「這台會不會錄」的依據，寫上一個猜的值比留白更糟。
    /// </summary>
    private static string? ModeLabel(RecordingMode? mode) => mode switch
    {
        RecordingMode.Always => Localizer.T("Main.ModeAlways"),
        RecordingMode.Scheduled => Localizer.T("Main.ModeScheduled"),
        RecordingMode.Event => Localizer.T("Main.ModeEvent"),
        RecordingMode.Manual => Localizer.T("Main.ModeManual"),
        _ => null,
    };

    /// <summary>選定監看格：高亮邊框。</summary>
    private void SelectCell(int cell)
    {
        _selectedCell = cell;
        PaintCellBorders();
    }

    /// <summary>監看格左鍵按下：記下來源格並取得滑鼠捕捉，之後才收得到放開位置。</summary>
    /// <remarks>單分割且已數位放大時改為拖曳平移畫面：此時左鍵不放開攝影機順序（見 <see cref="CanPanCell"/>）。</remarks>
    private void OnCellMouseDown(int cell, UIElement element, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        if (CanPanCell(cell) && _zoomLayer?.Parent is UIElement host)
        {
            _panning = true;
            _panMoved = false;
            _panOrigin = e.GetPosition(host);
            _panStart = _panOrigin;
            element.CaptureMouse();
            e.Handled = true;
            return;
        }

        _dragSourceCell = cell;
        _dragStart = e.GetPosition(CellGrid);
        _dragged = false;

        // 不捕捉的話，滑鼠移到別格放開時放開事件會送給那一格，來源格永遠收不到，拖曳形同無效。
        element.CaptureMouse();
    }

    /// <summary>是否處於「單分割且已放大」狀態；此時左鍵是平移畫面而非拖曳換位。</summary>
    private bool CanPanCell(int cell)
        => CurrentCellCount() == 1 && cell == 0 && _cellZoom > 1.0001 && _zoomLayer is not null;

    /// <summary>監看格滑鼠移動：放大時平移畫面；否則越過系統拖曳門檻才進入拖曳換位。</summary>
    private void OnCellMouseMove(int cell, UIElement element, MouseEventArgs e)
    {
        if (_panning)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _zoomLayer?.Parent is not UIElement host)
            {
                return;
            }

            var cur = e.GetPosition(host);
            // 用系統拖曳門檻濾掉手震：沒真正帶動就不算平移，放開時才會當成單純點擊。
            if (!_panMoved &&
                (Math.Abs(cur.X - _panOrigin.X) > SystemParameters.MinimumHorizontalDragDistance ||
                 Math.Abs(cur.Y - _panOrigin.Y) > SystemParameters.MinimumVerticalDragDistance))
            {
                _panMoved = true;
            }

            if (_panMoved)
            {
                _zoomPanX += cur.X - _panStart.X;
                _zoomPanY += cur.Y - _panStart.Y;
                ApplyCellZoom(_zoomLayer);
            }

            _panStart = cur;
            e.Handled = true;
            return;
        }

        if (_dragSourceCell != cell || e.LeftButton != MouseButtonState.Pressed || _dragged)
        {
            return;
        }

        var p = e.GetPosition(CellGrid);
        if (Math.Abs(p.X - _dragStart.X) > SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(p.Y - _dragStart.Y) > SystemParameters.MinimumVerticalDragDistance)
        {
            // Ctrl+拖曳＝把這台帶去回放視窗（§8.5 拖入分屏立即回放）。
            // 不與一般拖曳共用同一手勢：換位是在放開時結算的，中途改走 OLE 拖放會把那段結算整段吃掉，
            // 等於用新功能換掉一個每天在用的舊功能。
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && _cellChannel[cell] is int dragChannelId)
            {
                _dragSourceCell = -1;
                _dragged = false;
                element.Opacity = 1.0;
                element.ReleaseMouseCapture();

                var data = new DataObject();
                data.SetData(DragFormats.ChannelId, dragChannelId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                DragDrop.DoDragDrop(element, data, DragDropEffects.Copy);
                return;
            }

            _dragged = true;
            // 拖曳中把來源格調淡，操作員才看得出正在搬的是哪一格。
            element.Opacity = 0.55;
        }
    }

    /// <summary>監看格左鍵放開：單純點擊走 <see cref="OnCellClicked"/>；拖曳則按放開所在的格位調整順序。</summary>
    private void OnCellMouseUp(int cell, UIElement element, MouseButtonEventArgs e)
    {
        if (_panning)
        {
            _panning = false;
            element.ReleaseMouseCapture();
            if (!_panMoved)
            {
                // 沒有實際拖動＝單純點擊（保留原本的選取／再點還原佈局）。
                OnCellClicked(cell);
            }

            return;
        }

        if (_dragSourceCell != cell)
        {
            return;
        }

        var wasDragged = _dragged;
        _dragSourceCell = -1;
        _dragged = false;
        element.Opacity = 1.0;
        element.ReleaseMouseCapture();

        if (!wasDragged)
        {
            OnCellClicked(cell);
            return;
        }

        var target = CellAt(e.GetPosition(CellGrid));
        if (target >= 0 && target != cell)
        {
            ReorderCells(cell, target);
        }
    }

    /// <summary>
    /// 單分割時對攝影機畫面滾輪＝數位縮放：以滑鼠位置為中心放大（1x～8x），影像與 AI 疊加一起縮放。
    /// </summary>
    /// <remarks>
    /// 只有單格佈局支援；多分割時直接放行，不宣告 handled，避免佔用事件而擋掉未來可能的用途。
    /// 縮放錨點用「該元件自身座標系」的游標位置：<see cref="UIElement.RenderTransform"/> 之前的座標。
    /// 平移量要一起修正，游標底下那一點才會固定不動（連續滾動才不會越縮越偏）。
    /// </remarks>
    private void OnCellMouseWheel(int cell, UIElement layer, MouseWheelEventArgs e)
    {
        // 單分割＝格數 1（索引 0）；其他佈局不縮放。
        if (CurrentCellCount() != 1 || cell != 0 || _cellChannel[cell] is null)
        {
            return;
        }

        const double step = 1.15;
        var desired = Math.Clamp(_cellZoom * (e.Delta > 0 ? step : 1.0 / step), 1.0, 8.0);
        e.Handled = true;
        if (Math.Abs(desired - _cellZoom) < 0.001)
        {
            return;
        }

        // 畫面座標 Q = 倍率 s × 圖層座標 p + 平移 t。要讓游標底下的 p 縮放後仍對到同一個螢幕點，
        // 必須把平移補成 t' = t + (s - s')·p，否則縮放會往圖層左上角竄。
        if (layer is FrameworkElement { Parent: UIElement })
        {
            var p = e.GetPosition(layer);
            _zoomPanX += (_cellZoom - desired) * p.X;
            _zoomPanY += (_cellZoom - desired) * p.Y;
        }

        _cellZoom = desired;
        ApplyCellZoom(layer);
    }

    /// <summary>把目前的縮放倍率與平移量套到單分割圖層；倍率回 1 時清除變形。</summary>
    /// <remarks>平移量會被限制在讓畫面仍填滿格子的範圍內，免得把影像拖出去留下黑邊。</remarks>
    private void ApplyCellZoom(UIElement layer)
    {
        if (layer is not FrameworkElement fe)
        {
            return;
        }

        if (_cellZoom <= 1.0001)
        {
            _cellZoom = 1.0;
            _zoomPanX = 0;
            _zoomPanY = 0;
            layer.RenderTransform = null;
            return;
        }

        _zoomPanX = Math.Clamp(_zoomPanX, fe.ActualWidth * (1 - _cellZoom), 0);
        _zoomPanY = Math.Clamp(_zoomPanY, fe.ActualHeight * (1 - _cellZoom), 0);

        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(_cellZoom, _cellZoom));
        group.Children.Add(new TranslateTransform(_zoomPanX, _zoomPanY));
        layer.RenderTransform = group;
    }

    /// <summary>滑鼠所在位置（<see cref="CellGrid"/> 座標）對應的監看格；不在任何格子上回 -1。</summary>
    private int CellAt(Point pointInGrid)
    {
        for (var i = 0; i < CurrentCellCount(); i++)
        {
            var border = _cellBorders[i];
            if (border is null)
            {
                continue;
            }

            // 點是 CellGrid 座標，先把每格的左上角換算到同一座標系再比對，免得列×欄排列下算錯格。
            var topLeft = border.TranslatePoint(new Point(0, 0), CellGrid);
            if (pointInGrid.X >= topLeft.X && pointInGrid.Y >= topLeft.Y &&
                pointInGrid.X <= topLeft.X + border.ActualWidth &&
                pointInGrid.Y <= topLeft.Y + border.ActualHeight)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 把第 <paramref name="from"/> 格的攝影機搬到第 <paramref name="to"/> 格（其餘格遞補），並寫回資料庫。
    /// </summary>
    /// <remarks>
    /// 監看格＝頻道在清單中的索引（見 <see cref="ChannelManager.ReconcileAsync"/>），所以調順序＝重排後
    /// 把每台釘到它落腳的格位（寫入 display_cell）。全部釘住而非只改兩台，是因為未指定格位的頻道
    /// 位置是推導出來的；不釘住的話下次有頻道異動時順序會整個跑掉。
    /// 拖曳後不重連：<see cref="ChannelManager.ReconcileAsync"/> 只改派既有 session 的格位，
    /// 串流與錄影不受影響（<c>ConnectAsync</c> 會先拆再建，等於中斷錄影）。
    /// </remarks>
    private void ReorderCells(int from, int to)
    {
        var wall = WallChannels();
        if (_channels is null || wall.Count == 0)
        {
            return;
        }

        var count = CurrentCellCount();
        if (from < 0 || to < 0 || from >= count || to >= count ||
            from >= wall.Count || to >= wall.Count || from == to)
        {
            return;   // 落點在空格上、越界或沒真的動：不搬。
        }

        // 群組頁簽：拖曳改的是「群組內」的順序，不動全域的 display_cell 與頻道名稱。
        if (_activeGroupId is long groupId && _groups is not null)
        {
            _groups.Move(groupId, wall[from].Id, to - from);
            HintText.Text = Localizer.T("Main.CellOrderChanged");
            _ = ApplyWallAsync();
            return;
        }

        // 調整前先留快照，「復原」才有上一個排序可回。
        _cellOrderHistory.Push(CaptureCellOrder());
        UpdateUndoCellOrderButton();

        var order = ChannelLayout.Move(_channelList, from, to);
        for (var k = 0; k < order.Count; k++)
        {
            if (order[k].DisplayCell != k)
            {
                UpdateChannelDisplayCell(order[k], k);
            }
        }

        // 重讀清單：名稱屬於攝影機，拖曳時名稱跟著攝影機搬到新格位；
        // 這裡只會替「仍沿用裝置名稱」的頻道補格位預設名，既有名稱不動。
        RefreshChannelList();
        HintText.Text = Localizer.T("Main.CellOrderChanged");
        _ = ApplyCellOrderAsync();
    }

    /// <summary>依目前清單順序把既有工作階段改派到對應格位（不重連、不中斷錄影）。</summary>
    /// <remarks>
    /// 走與切頁簽、改佈局相同的 <see cref="ApplyWallAsync"/>：改派、清掉超出這一頁簽的格子、
    /// 更新徽章與聲音都只有一份實作。拖曳排序時那些格子本來就是空的，但「每個改派入口都
    /// 自己記得清格」是這一類殘影 bug 的來源——入口只有一個就沒有忘記的問題。
    /// </remarks>
    private Task ApplyCellOrderAsync() => ApplyWallAsync();

    private async void AdvanceWallSequence()
    {
        if (!_wallSequenceEnabled || _manager is null)
        {
            return;
        }

        var wall = WallChannels();
        if (wall.Count == 0)
        {
            return;
        }

        var cellCount = Math.Max(1, CurrentCellCount());

        // QC_Live AutoScan 的算術（WallAutoScanPlanner）：推進一個分割量、尾頁不足一個分割量
        // 時夾在 count-cells、分割量蓋滿全部頻道時不動。原本的純取模會在尾頁畫出半頁空格，
        // 並在分割量大於頻道數時空轉（每次 tick 都改派一次，什麼都沒換）。
        var next = WallAutoScanPlanner.NextOffset(wall.Count, cellCount, _wallSequenceIndex);
        if (next == _wallSequenceIndex)
        {
            return;
        }
        _wallSequenceIndex = next;

        await _reconcileGate.WaitAsync();
        try
        {
            await _manager.ReconcileAsync(wall, _wallSequenceIndex, cellCount);
        }
        finally
        {
            _reconcileGate.Release();
        }
    }

    /// <summary>目前每台頻道的格位對應（依監看順序），供「復原」回到調整前的排序。</summary>
    /// <remarks>
    /// 取 <c>_channelList</c>（已依格位排好）而非資料庫原順序：復原要還原的是「操作員看到的排序」，
    /// 連同 null（未指定格位）一起記下，還原時才能精確回到調整前的格位指派。
    /// </remarks>
    private List<(int Id, int? Cell)> CaptureCellOrder()
        => _channelList.Select(c => (c.Id, c.DisplayCell)).ToList();

    /// <summary>依堆疊是否有紀錄決定「復原」項目可否選取；沒有可還原的排序時該項目停用。</summary>
    private void UpdateUndoCellOrderButton()
        => LayoutItemUndo.IsEnabled = _cellOrderHistory.Count > 0;

    /// <summary>「復原」：退回上一次拖曳調整前的攝影機排序（可連續選，依序退到最初的排序）。</summary>
    /// <remarks>
    /// 把快照裡的格位寫回資料庫、重讀清單，再以 <see cref="ApplyCellOrderAsync"/> 改派既有工作階段
    /// （不重連、不中斷錄影）。已被刪除的頻道直接略過；快照後才新增的頻道維持現狀。
    /// 由佈局下拉選到「復原」項目時呼叫（見 <see cref="OnLayoutChanged"/>）。
    /// </remarks>
    private void UndoCellOrder()
    {
        if (_channels is null || _cellOrderHistory.Count == 0)
        {
            return;
        }

        // 「復原」還原的是全域格位排序；若目前在某個群組頁簽，先切回「全部」再還原，
        // 否則改派的會是群組成員、與快照（全體）不一致。
        if (_activeGroupId is not null)
        {
            _layoutPrefs.Remember(_activeGroupId, CurrentCellCount());
            _activeGroupId = null;
            ReloadGroupTabs();

            // 切回「全部」也要換回該頁簽的格數，否則會用著群組的格數還原全域排序。
            var allIndex = LayoutIndexForCells(TabCellCount(null));
            if (LayoutCombo.SelectedIndex != allIndex)
            {
                LayoutCombo.SelectedIndex = allIndex;
            }
        }

        var snapshot = _cellOrderHistory.Pop();

        // 以 Id 對回現在的頻道實例：清單可能已被 RefreshChannelList 換成新的物件。
        var current = _channelList.ToDictionary(c => c.Id);
        foreach (var (id, cell) in snapshot)
        {
            if (current.TryGetValue(id, out var channel) && channel.DisplayCell != cell)
            {
                UpdateChannelDisplayCell(channel, cell);
            }
        }

        RefreshChannelList();
        UpdateUndoCellOrderButton();
        HintText.Text = Localizer.T("Main.CellOrderUndone");
        _ = ApplyCellOrderAsync();
    }


    /// <remarks>
    /// 只在「左鍵展開中」（<see cref="_expandInProgress"/>）才把再點一次當成還原：
    /// 若單分割是操作員自己用佈局選單選的（本來就只想看 1×1），點畫面不該跳回多分割。
    /// </remarks>
    private void OnCellClicked(int cell)
    {
        SelectCell(cell);

        if (_manager is null)
        {
            return;
        }

        if (LayoutCombo.SelectedIndex == 0 && _expandInProgress)
        {
            ToggleExpandCell(0);
        }
        else if (CurrentCellCount() > 1)
        {
            ToggleExpandCell(cell);
        }
    }

    /// <summary>
    /// 依「選取」與「運動閃框」兩種狀態上色各格邊框。
    /// </summary>
    /// <remarks>
    /// 原本這段邏輯寫在 <c>SelectCell</c> 裡，而運動閃框需要的正是同一段上色。
    /// 分開會有兩份容易不一致的邊框繪製；集中在這裡後，選取與運動可以疊加顯示。
    /// </remarks>
    private void PaintCellBorders()
    {
        var now = DateTime.UtcNow;
        var count = CurrentCellCount();
        var anyFlash = false;

        for (var i = 0; i < MaxCells; i++)
        {
            if (_cellBorders[i] is not { } border)
            {
                continue;
            }

            var inLayout = i < count;
            var selected = inLayout && i == _selectedCell;
            var flashing = inLayout && now < _motionFlashUntil[i];
            anyFlash |= flashing;

            border.BorderBrush = selected ? BrHighlight : flashing ? BrMotion : BrCellEdge;
            border.BorderThickness = new Thickness(selected || flashing ? 2 : 1);
        }

        // 沒有任何閃框就停掉計時器，不要為了可能在幾百毫秒後才發生的運動而空轉。
        if (!anyFlash)
        {
            _motionTimer?.Stop();
        }
    }

    /// <summary>運動起點：跟隨運動事件的 DO 埠設 ON（事件持續期間保持）。</summary>
    private void OnMotionFollowStart(int channelId)
    {
        var evaluator = _eventRules;
        if (evaluator is null || _eventDoPulser is null)
        {
            return;
        }

        foreach (var portId in evaluator.FollowDoPorts(channelId, "motion", DateTime.UtcNow))
        {
            _eventDoPulser.HoldOn(portId);
        }
    }

    /// <summary>運動窗口關閉：把跟隨運動事件的 DO 埠放掉（跟隨模式＝運動期間 ON、結束 OFF）。</summary>
    private void OnMotionEnded(int channelId)
    {
        var evaluator = _eventRules;
        if (evaluator is null || _eventDoPulser is null)
        {
            return;
        }

        foreach (var portId in evaluator.FollowDoPorts(channelId, "motion", DateTime.UtcNow))
        {
            _eventDoPulser.HoldOff(portId);
        }
    }

    /// <summary>運動觸發：該格邊框閃一下提醒操作員（運動偵測原本只有事件寫檔，畫面上無任何回饋）。</summary>
    private void OnMotionSignal(int cell, double ratio)
    {
        // 引擎端已限定只有啟用運動偵測的頻道會發這個事件，這裡不必再擋。
        if (cell is < 0 or >= MaxCells)
        {
            return;
        }

        // 事件來自解碼執行緒，邊框必須在 UI 執行緒改。
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_cellChannel[cell] is int channelId)
            {
                OnMotionFollowStart(channelId);
            }

            _motionFlashUntil[cell] = DateTime.UtcNow.AddMilliseconds(700);

            if (_motionTimer is null)
            {
                _motionTimer = new DispatcherTimer(
                    TimeSpan.FromMilliseconds(150),
                    DispatcherPriority.Render,
                    (_, _) => PaintCellBorders(),
                    Dispatcher);
            }

            _motionTimer.Start();
            PaintCellBorders();
        }), DispatcherPriority.Render);
    }

    /// <summary>每格左下角的徽章：頻道名 · 錄影方式（全時／排程／事件／手動）＋ ●REC ＋ 沒錄的原因。</summary>
    /// <remarks>
    /// 錄影方式一定要出現：設定頁改錄影方式要點進頻道管理，而監看牆上一次有 16 台在跑。
    /// 少了它，「排程外」（正常）與「勾了全時卻沒錄」（故障）在畫面上長得一模一樣，
    /// 只能一台一台點進設定頁查。
    /// </remarks>
    private void UpdateBadges()
    {
        for (var i = 0; i < MaxCells; i++)
        {
            var badge = _cellBadges[i];
            if (badge is null)
            {
                continue;
            }

            var ch = _cellChannel[i];
            var text = string.Empty;
            string? tip = null;
            var dot = _cellModeDots[i];
            if (ch is int id)
            {
                var mode = ChannelMode(id);
                var modeLabel = ModeLabel(mode);
                var recording = _manager?.IsRecording(id) == true;

                // 非錄影狀態時把「為什麼沒錄」直接印在格框徽章上。設定頁勾了全時
                // 卻沒有錄影，是那種沒有任何錯誤訊息的失效；讓原因長在畫面上，
                // 比讓操作員去猜省下的是一整趟現場查線。
                var why = recording ? null : BlockLabel(_scheduler?.BlockReasonFor(id), mode);

                text = WallBadgeTextPlanner.Compose(ChannelName(id), modeLabel, recording, why);
                if (modeLabel is not null)
                {
                    tip = string.Format(Localizer.T("Main.ModeTip"), modeLabel);
                }

                if (dot is not null)
                {
                    var brush = ModeBrush(mode);
                    dot.Fill = brush;
                    // 同一盞燈同時回答兩個問題：顏色＝錄影方式，明暗＝現在有沒有在錄。
                    dot.Opacity = WallModeDotPalette.OpacityFor(recording);
                    dot.ToolTip = modeLabel is null
                        ? null
                        : string.Format(
                            Localizer.T(recording ? "Main.ModeDotOn" : "Main.ModeDotOff"),
                            modeLabel);
                    dot.Visibility = brush is null ? Visibility.Collapsed : Visibility.Visible;
                }

                // §44：這格目前顯示的是主流還是次流（切流視窗看得到，牆上也要看得到）。
                if (_cellStreamTags[i] is { } streamTag)
                {
                    var main = _manager?.GetStreamKind(id) == HeliVMS.Storage.StreamKind.Main;
                    var label = Localizer.T(main ? "Monitor.StreamMain" : "Monitor.StreamSub");
                    streamTag.Text = label;
                    streamTag.ToolTip = string.Format(Localizer.T("Monitor.StreamTip"), label);
                    streamTag.Visibility = Visibility.Visible;
                }
            }
            else if (dot is not null)
            {
                dot.Fill = null;
                dot.Visibility = Visibility.Collapsed;
                if (_cellStreamTags[i] is { } emptyTag)
                {
                    emptyTag.Visibility = Visibility.Collapsed;
                }
            }

            badge.Text = text;
            badge.ToolTip = tip;
            badge.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        UpdateOfflineBadge();

        // 喇叭圖示跟著同一個節奏重畫：探測結果（這台到底有沒有音訊軌）是重連時才會回來的，
        // 靠這裡每秒對齊一次，操作員才不會對著一顆「永遠點不出聲音」的圖示。
        UpdateAudioIcons();

        // 第二螢幕鏡像牆的徽章與指示燈：在同一個節奏、用同一組值往外推。鏡像端自己算的話，
        // 兩面牆對同一台給出不同答案時，操作員唯一能做的就是兩邊都不信。
        PushMirrorBadges();
    }

    /// <summary>
    /// 把每一面鏡像牆前 N 台（N＝該面牆的格數）的徽章文字與錄影方式指示燈推給它。
    /// </summary>
    /// <remarks>
    /// 順序與 <see cref="WallMirrorWindow.SetChannels"/> 相同（都取自 <see cref="MirrorChannels"/>），
    /// 所以第 i 筆一定對到第 i 格。鏡像窗顯示的可能是主牆格位看不到的頻道（自己的群組、
    /// 或格數比主牆多），因此來源是頻道清單而不是主牆的格位。每一面牆各自算一份——
    /// 三面牆固定三個群組時，共用一份徽章會讓第二、第三面顯示別人的名稱。
    /// </remarks>
    private void PushMirrorBadges()
    {
        foreach (var mirror in _mirrors)
        {
            var channels = MirrorChannels(mirror);
            var count = Math.Min(mirror.CurrentSplit, channels.Count);
            var badges = new List<MirrorBadge>(count);
            for (var i = 0; i < count; i++)
            {
                var id = channels[i].Id;
                var mode = ChannelMode(id);
                var modeLabel = ModeLabel(mode);
                var recording = _manager?.IsRecording(id) == true;
                var why = recording ? null : BlockLabel(_scheduler?.BlockReasonFor(id), mode);

                badges.Add(new MirrorBadge(
                    Text: WallBadgeTextPlanner.Compose(ChannelName(id), modeLabel, recording, why),
                    Tip: modeLabel is null ? null : string.Format(Localizer.T("Main.ModeTip"), modeLabel),
                    DotBrush: ModeBrush(mode),
                    DotOpacity: WallModeDotPalette.OpacityFor(recording)));
            }

            mirror.ApplyBadges(badges);
        }
    }

    /// <summary>目前頁簽「配了頻道但狀態不是串流中」的格位（升冪）。</summary>
    /// <remarks>
    /// 只算<b>看得到的牆</b>：未指派頻道的空格不算（那是佈局比頻道多，不是故障），
    /// 不在牆上的離線頻道也不算（頁尾狀態列的「N 台連線中」才是全域口徑）。
    /// </remarks>
    private IEnumerable<int> OfflineCells()
    {
        for (var i = 0; i < CurrentCellCount(); i++)
        {
            if (_cellChannel[i] is not null && _cellStates[i] != RtspState.Streaming)
            {
                yield return i;
            }
        }
    }

    /// <summary>
    /// 頁尾「離線格數」徽章（<see cref="UpdateBadges"/> 的同一秒節奏）。零顆時整顆隱藏，
    /// 不佔頁尾空間——「全部正常」本來就是大多數時候的狀態，一顆常駐的 0 反而稀釋了
    /// 真正有離線時的注意力。
    /// </summary>
    private void UpdateOfflineBadge()
    {
        var offline = OfflineCells().Count();
        if (offline == 0)
        {
            OfflineBadge.Visibility = Visibility.Collapsed;
            return;
        }

        OfflineBadgeText.Text = string.Format(Localizer.T("Main.OfflineBadge"), offline);
        OfflineBadge.ToolTip = Localizer.T("Main.OfflineBadgeTip");
        OfflineBadge.Visibility = Visibility.Visible;
    }

    /// <summary>點頁尾離線徽章：跳到目前選取格之後的下一個離線格（循環），讓操作員逐台檢查。</summary>
    private void OnOfflineBadgeClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var offline = OfflineCells().ToList();
        if (offline.Count == 0)
        {
            return;
        }

        // 從「目前選取格」往後找第一個離線格；沒有就在它後面的（＝整疊的第一個）。
        // 用選取格當基準而不是另外記游標：選取會被別的點擊重設，跟著它走不會出現
        // 「點了卻跳回同一格」的停滯。
        var cell = offline.FirstOrDefault(c => c > _selectedCell, offline[0]);
        SelectCell(cell);
    }

    private string ChannelName(int channelId)
        => ChannelById().TryGetValue(channelId, out var channel) ? channel.Name : $"#{channelId}";

    /// <summary>
    /// 該頻道設定的錄影方式；查不到頻道時回 <see langword="null"/>。
    /// 徽章上寧可不寫錄影方式，也不要印一個猜的——那正是操作員拿來判斷「現在為什麼沒錄」的依據。
    /// </summary>
    private RecordingMode? ChannelMode(int channelId)
        => ChannelById().TryGetValue(channelId, out var channel) ? channel.RecordingMode : null;

    private Dictionary<int, ChannelInfo> ChannelById()
    {
        if (_channelById is null)
        {
            // 快取隨頻道清單重建而失效（RefreshChannelList 設 _channelById = null）。
            // ChannelName 每秒被呼叫 32 次（UpdateCellStatus 16 次＋ UpdateBadges 16 次），
            // 原本每次都線性掃描整個 _channelList。
            _channelById = _channelList.ToDictionary(c => c.Id);
        }

        return _channelById;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        // 計時器與系統匣綁在 Dispatcher 上，只能在 UI 執行緒關；其餘收尾一律丟到執行緒池，
        // 原因見 ShutdownSequencer／ChannelSession.DisposeAsync：UI 執行緒上同步等一件
        // 「續體要排回同一個 Dispatcher」的工作就是死結，現場症狀是視窗關了、行程還在。
        _unackTimer?.Dispose();
        _notifyBacklogTimer?.Dispose();
        _uiTimer?.Dispose();
        _motionTimer?.Stop();
        _reportMailTimer?.Stop();
        _patrolHost?.Dispose();
        _patrolHost = null;
        _taskHost?.Dispose();
        _taskHost = null;

        // 先把要收的實例換出來再收：收尾途中若有事件回呼讀到欄位，拿到的會是 null 而不是
        // 一個拆到一半的物件。
        var scheduler = _scheduler;
        var manager = _manager;
        var store = _store;
        var webHost = _webHost;
        var qctekHost = _qctekHost;
        var networkHost = _networkHost;
        var ioHost = _ioHost;
        var accessHost = _accessHost;
        var cardExpiry = _accessCardExpiry;
        var autoOpen = _accessAutoOpen;
        var timeSync = _accessTimeSync;
        var configAutoBackup = _accessConfigAutoBackup;
        var anomalyMonitor = _accessAnomalyMonitor;
        var visitorMonitor = _accessVisitorMonitor;
        var accessIoMapTimer = _accessIoMapTimer;
        var accessDoorIoMonitor = _accessDoorIoMonitor;
        var accessIoTriggerEngine = _accessIoTriggerEngine;
        var doorEventBus = _doorEventBus;
        var shareHost = _shareHost;
        var notify = _notify;
        var detWriter = _detWriter;
        var bgCts = _bgCts;
        var ntpTimer = _ntpTimer;
        var ownership = _recordingOwnership;
        var audio = _audio;
        _audio = null;
        var talk = _talk;
        _talk = null;
        _scheduler = null;
        _manager = null;
        _store = null;
        _webHost = null;
        _qctekHost = null;
        _networkHost = null;
        _ioHost = null;
        _accessHost = null;
        _accessCardExpiry = null;
        _accessAutoOpen = null;
        _accessTimeSync = null;
        _accessConfigAutoBackup = null;
        _accessAnomalyMonitor = null;
        _accessVisitorMonitor = null;
        _accessIoMapTimer = null;
        _accessDoorIoMonitor = null;
        _accessIoTriggerEngine = null;
        _doorEventBus = null;
        _accessDeniedNotifier = null;
        _shareHost = null;
        _notify = null;
        _detWriter = null;
        _bgCts = null;
        _ntpTimer = null;
        _recordingOwnership = null;

        var startedUtc = DateTime.UtcNow;
        LogShutdown("開始收尾。");

        // 兜底：任何一步沒被包住（或死在第三方元件裡）都不該讓一個沒有視窗、還佔著
        // index.db 與攝影機連線的行程永遠留在工作管理員裡。
        using var watchdog = new ShutdownWatchdog(ShutdownBudget, ForceExit, LogShutdown);

        if (scheduler is not null)
        {
            RunShutdownStep("停止錄影", scheduler.StopAllAsync, StopRecordingTimeout);
            RunShutdownStep("釋放錄影排程器", () => DisposeSync(scheduler), QuickStepTimeout);
        }

        ownership?.Release(DateTime.UtcNow);

        // 即時監看的解碼 ffmpeg 與健康檢查用的 ffprobe 也在這裡收掉：它們不會自己結束，
        // 留著就是工作管理員裡一排孤兒行程（要等下一次啟動的孤兒清掃才收得掉）。
        // 直接呼叫管理員的版本，不走 DisconnectAllAsync——後者會重畫格子，關窗時沒有意義。
        if (manager is not null)
        {
            RunShutdownStep("中斷監看", manager.DisconnectAllAsync, DisconnectTimeout);
            RunShutdownStep("釋放監看連線", manager.DisposeAsync, DisposeTimeout);
        }

        // 現場收音與對講：收掉播放執行緒與對講的 ffmpeg（聲音的來源是解碼行程，會由
        // 「中斷監看」收掉）。走控制器自己的 DisposeAsync（不碰 UI 圖示），因為這一步
        // 在執行緒池上跑，去改 WPF 控制項會變成跨執行緒存取。
        RunShutdownStep("停止音訊", () => audio?.DisposeAsync().AsTask() ?? Task.CompletedTask, QuickStepTimeout);
        RunShutdownStep("停止對講", () => talk?.DisposeAsync().AsTask() ?? Task.CompletedTask, QuickStepTimeout);

        bgCts?.Cancel();
        RunShutdownStep("停止背景工作", () => DisposeSync(bgCts), QuickStepTimeout);
        RunShutdownStep("關閉偵測寫入", () => DisposeSync(detWriter), QuickStepTimeout);
        RunShutdownStep("關閉 IO 監看", () => DisposeSync(ioHost), QuickStepTimeout);
        RunShutdownStep("關閉門禁輪詢", () => DisposeSync(accessHost), QuickStepTimeout);
        RunShutdownStep("關閉卡片到期提醒", () => DisposeSync(cardExpiry), QuickStepTimeout);
        RunShutdownStep("關閉自動開門排程", () => DisposeSync(autoOpen), QuickStepTimeout);
        RunShutdownStep("關閉自動對時", () => DisposeSync(timeSync), QuickStepTimeout);
        RunShutdownStep("關閉自動備份門禁設定", () => DisposeSync(configAutoBackup), QuickStepTimeout);
        RunShutdownStep("關閉異常偵測", () => DisposeSync(anomalyMonitor), QuickStepTimeout);
        RunShutdownStep("關閉訪客巡檢", () => DisposeSync(visitorMonitor), QuickStepTimeout);
        accessIoMapTimer?.Stop();
        RunShutdownStep("關閉門禁IO地圖監看", () => DisposeSync(accessDoorIoMonitor), QuickStepTimeout);
        RunShutdownStep("關閉門禁觸發引擎", () => DisposeSync(accessIoTriggerEngine), QuickStepTimeout);
        doorEventBus?.Clear();
        RunShutdownStep("關閉分享主機", () => DisposeSync(shareHost), QuickStepTimeout);
        RunShutdownStep("關閉網頁主機", () => DisposeSync(webHost), QuickStepTimeout);
        RunShutdownStep("關閉 QCTek 相容服務", () => DisposeSync(qctekHost), QuickStepTimeout);
        ntpTimer?.Stop();
        RunShutdownStep("關閉通知", () => DisposeSync(notify), QuickStepTimeout);

        // 資料庫最後關：前面每一步都可能還在寫索引，提早關只會讓它們在收尾途中拋例外。
        // 而它同時也是「行程沒結束」時最貴的受害者——WAL 沒 checkpoint，下一個行程讀到的
        // 索引就停在舊狀態。
        RunShutdownStep("關閉資料庫", () => DisposeSync(store), StoreDisposeTimeout);

        LogShutdown($"收尾完成，共 {(DateTime.UtcNow - startedUtc).TotalSeconds:0.0} 秒。");
    }

    /// <summary>把同步的 <see cref="IDisposable.Dispose"/> 包成一個可以丟到執行緒池的步驟。</summary>
    private static Task DisposeSync(IDisposable? target)
    {
        // 刻意在步驟內才呼叫 Dispose：這樣它一定跑在執行緒池上，不會是 UI 執行緒。
        target?.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 看門狗觸發時的兜底：清掉子行程，然後直接結束行程。
    /// </summary>
    private static void ForceExit()
    {
        try
        {
            // Environment.Exit 不會跑 WPF 的 OnExit，孤兒清掃得自己做；否則被強制結束的
            // ffmpeg 會繼續佔著攝影機連線，留下的 .tmp 要等下次啟動的救援才救得回來。
            App.KillOrphanChildren();
        }
        catch
        {
            // 清掃失敗也要結束：留下一個關不掉的行程比留下孤兒更糟。
        }

        Environment.Exit(0);
    }

    /// <summary>
    /// 停止錄影的最長等待。每台 ffmpeg 的收尾上限是 8 秒
    /// （<see cref="SegmentRecorder.DefaultGracefulStopTimeout"/>）且全部並行收。
    /// </summary>
    /// <remarks>
    /// 原本 15 秒。改成連續錄影之後，收尾多了一步「把寫完的檔案改名＋ffprobe＋SHA-256」：
    /// 11 台同時做、磁碟又是同一顆，實測（2026-12-14 20:41）會超過 15 秒，於是關機記錄
    /// 「停止錄影逾時（15 秒未完成），改由行程結束時強制清除」——最後一段留在 <c>.tmp</c>，
    /// 要等下一次啟動的孤兒收編才補回索引。25 秒蓋得住 8 秒收尾＋雜湊，也還在操作員
    /// 願意等關機的範圍內。
    /// </remarks>
    private static readonly TimeSpan StopRecordingTimeout = TimeSpan.FromSeconds(25);

    /// <summary>中斷監看（解碼 ffmpeg）的最長等待。</summary>
    private static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(6);

    /// <summary>釋放監看連線（每條 RtspClient 自己再等 5 秒收 ffmpeg）的最長等待。</summary>
    private static readonly TimeSpan DisposeTimeout = TimeSpan.FromSeconds(8);

    /// <summary>單純 Dispose 一個資源的最長等待。</summary>
    private static readonly TimeSpan QuickStepTimeout = TimeSpan.FromSeconds(2);

    /// <summary>關閉資料庫（含 WAL checkpoint）的最長等待。</summary>
    private static readonly TimeSpan StoreDisposeTimeout = TimeSpan.FromSeconds(6);

    /// <summary>
    /// 收尾總預算：比上面各步的上限總和再多一點餘裕。超過就是有一步沒被包住，
    /// 由看門狗強制結束（並留日誌）。
    /// </summary>
    private static readonly TimeSpan ShutdownBudget = TimeSpan.FromSeconds(55);

    /// <summary>
    /// 執行一個非同步收尾步驟，並有上限地等它完成。
    /// </summary>
    /// <remarks>
    /// 一定要換到執行緒池：UI 執行緒若在等一件「續體要排回同一個 UI 執行緒」的工作，
    /// 就是典型的自我死結。逾時或失敗都寫檔——「關機沒收乾淨」正是這次要修的症狀，
    /// 不能讓它繼續無聲無息。
    /// </remarks>
    private static void RunShutdownStep(string what, Func<Task> step, TimeSpan timeout)
        => ShutdownSequencer.Run(what, step, timeout, LogShutdown);

    private static void LogShutdown(string message)
        => BoundedFileLog.Append(
            Path.Combine(Path.GetTempPath(), "helivms-shutdown.log"),
            $"{DateTime.UtcNow:O} {message}\n",
            256 * 1024);
}
