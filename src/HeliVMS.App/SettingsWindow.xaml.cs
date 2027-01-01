using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using HeliVMS.Alarms;
using HeliVMS.App.Services;
using HeliVMS.Devices.Onvif;
using HeliVMS.Licensing;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Path = System.IO.Path;

namespace HeliVMS.App;

/// <summary>
/// 管理設定中心（M19，§9）：一般／儲存（配額＋用量＋立即清理）／授權（狀態＋金鑰套用）／功能入口。
/// 設定值以 app_settings 表為權威來源。
/// </summary>
public partial class SettingsWindow : Window
{
    // 配額與快照保管天數的設定鍵／預設值引用 RetentionCoordinator（桌面、Agent 共用），避免各寫一份字串而漂移。
    /// <summary>磁碟保留空間（GB）的設定鍵；實際儲存為 bytes（recording.min_free_bytes）。</summary>
    private const string ReserveGbSettingKey = RecordingStorage.MinFreeSettingKey;

    /// <summary>未設定時的預設保留空間（GB），對應 RecordingStorage.DefaultMinFreeBytes。</summary>
    private const double DefaultReserveGb = RecordingStorage.DefaultMinFreeBytes / (1024d * 1024 * 1024);
    private const string SnapshotDaysKey = RetentionCoordinator.SnapshotDaysKey;
    private const int DefaultSnapshotDays = RetentionCoordinator.DefaultSnapshotDays;

    // 中繼資料保管期限：鍵與預設值直接引用 WebApi 也使用的同一份定義（MetadataRetentionPruner），
    // 避免桌面與 Web 各自寫一份字串而漂移（漂移的話，用 Web 設定改天數、桌面迴圈卻讀不到）。
    // 0＝永久保留。
    private const string AlarmRetentionDaysKey = MetadataRetentionPruner.AlarmDaysKey;
    private const string AuditRetentionDaysKey = MetadataRetentionPruner.AuditDaysKey;
    private const string AccessRetentionDaysKey = MetadataRetentionPruner.DoorEventDaysKey;
    private const int DefaultMetadataRetentionDays = MetadataRetentionPruner.DefaultDays;
    private const int MaxMetadataRetentionDays = 36500;
    private const string TamperKey = "detect.tamper.enabled";
    private const string HwAccelKey = "decode.hwaccel";

    /// <summary>F6：live 解碼上限（寬度上限／更新率上限）；未設定或 0＝依格數自動。</summary>
    private const string LiveMaxWidthKey = "decode.live_max_width";
    private const string LiveMaxFpsKey = "decode.live_max_fps";

    /// <summary>§31：解封裝器最大延遲（毫秒）；未設定或 0＝不帶 -max_delay（與原本相同）。</summary>
    private const string LiveMaxDelayKey = "decode.live_max_delay_ms";

    /// <summary>ReloadHwAccel 的程序化選取不得回寫設定（368 列 settings.set 的來源）。</summary>
    private bool _suppressHwAccelChanged;

    /// <summary>ReloadLiveDecodeLimits 的程序化選取不得回寫設定（同 <see cref="_suppressHwAccelChanged"/>）。</summary>
    private bool _suppressLiveLimitChanged;

    /// <summary>ReloadWallWallpaper 的程式化填字不得回寫設定（同 <see cref="_suppressHwAccelChanged"/>）。</summary>
    private bool _suppressWallWallpaper;

    /// <summary>ReloadRemotePlayback 的程式化填字／勾選不得回寫設定（同 <see cref="_suppressHwAccelChanged"/>）。</summary>
    private bool _suppressRemotePlayback;

    /// <summary>ReloadPlaybackStep 的程序化選取不得回寫設定（同 <see cref="_suppressHwAccelChanged"/>）。</summary>
    private bool _suppressPlaybackStep;

    /// <summary>
    /// IO 頁即時狀態的更新節拍（1 秒）。接點的「開／關」與模組的「連線」是操作員加了模組之後
    /// 第一個想看的東西——參考機的 IO 頁就有。只在 IO 頁可見時做事（見 <see cref="OnIoStateTimerTick"/>）。
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _ioStateTimer = new();
    private readonly System.Windows.Threading.DispatcherTimer _accessLiveTimer = new();

    /// <summary>
    /// 側欄「門禁」是啟動新 AccessWindow 的入口（§401），不是舊 PageAccess 的頁籤；
    /// 開啟後要靠這個索引把選取還原到原本的頁面，避免設定中心停在空的門禁頁。
    /// </summary>
    private int _lastSettingsNavIndex;

    /// <summary>§417 目前開著的門禁視窗；重複點「門禁」時只帶到前景，不再開第二個。</summary>
    private AccessWindow? _accessWindow;

    /// <summary>上次畫出來的狀態特徵。狀態沒變就不重建 ItemsSource：清單的選取與捲動位置才不會每秒跳一次。</summary>
    private string _ioStateSignature = string.Empty;

    /// <summary><see cref="ReloadIoChannels"/> 的通道快照；即時狀態欄每秒重算時不再查一次資料庫。</summary>
    private IReadOnlyList<IoChannel> _ioChannelCache = [];

    /// <summary>告警規則頁顯示列。</summary>
    private sealed record RuleRow(long Id, string Name, string EventType, string ChannelLabel, string Keyword, string MatchTypes, string AggregateLabel, string Channels, string EnabledLabel);

    /// <summary>IO 模組頁顯示列。</summary>
    /// <remarks><paramref name="LinkLabel"/> 是最近一次 Modbus 輪詢的結果（線上／離線／還沒輪詢）。</remarks>
    private sealed record IoDeviceRow(int Id, string Name, string Host, string EndpointLabel, string EnabledLabel, int PollMs, string LinkLabel, string Username = "");

    /// <summary>IO 接點頁顯示列。</summary>
    /// <remarks>
    /// <paramref name="StateLabel"/> 是接點目前的狀態（DI 來自輪詢的穩定值；其餘為「—」）。
    /// <paramref name="SourceKind"/>：module＝Modbus 模組通道（<see cref="Id"/> 是 io_channels.id）；
    /// camera＝攝影機端子接點（<see cref="PortId"/> 是 io_ports.id，Id 不使用）。
    /// 兩種來源的 id 空間不同，清單選取還原一律用 <paramref name="Key"/>，不能用 Id 相等。
    /// </remarks>
    private sealed record IoChannelRow(
        string Key,
        int Id,
        long? PortId,
        string SourceKind,
        string SourceKindLabel,
        string SourceLabel,
        string Direction,
        int IoIndex,
        string Name,
        string EnabledLabel,
        bool Polarity,
        string PolarityLabel,
        int DebounceMs,
        string CameraLabel,
        string StateLabel,
        string? TerminalToken,
        int? CameraVideoChannelId = null,
        string Comment = "");

    /// <summary>
    /// 攝影機乾接點端子列（設定中心 IO 頁）：設備上實際存在的一個 DI 或 DO 端子，
    /// 以及它是否已經綁到系統的埠（<c>io_ports</c>）。
    /// </summary>
    /// <remarks>
    /// <c>Number</c> 是要寫進 <c>io_ports.number</c> 的端子號（DI 優先用設備給的 Id）：
    /// 埠的唯一鍵是 <c>(channel, kind, number)</c>，沒有號碼就建不了埠。
    /// </remarks>
    private sealed record IoCamTerminalRow(
        string Direction,
        string Token,
        string Name,
        string BoundLabel,
        IoPortKind Kind,
        int Number,
        bool Bound);
    private sealed record MapRow(int Id, string Name, string SizeLabel, string EnabledLabel, int SortOrder, string ScaleLabel);
    private sealed record MapPinRow(int Id, string DeviceType, int ChannelId, string PositionLabel, string AngleLabel, string FovLabel, string DepthLabel, string BearingLabel, string EnabledLabel, string Name);
    private sealed record UserRow(int Id, string Username, string Role, string EnabledLabel, string FailedLabel, string LastLoginLabel);

    /// <summary>企業身份提供者頁顯示列（M50，§14.7 #1）。</summary>
    private sealed record EnterpriseProviderRow(int Id, string Name, string KindLabel, string EnabledLabel, string SummaryLabel);

    /// <summary>備份紀錄頁顯示列。</summary>
    private sealed record BackupRow(string TimeLabel, string TargetLabel, string CopiedLabel, string FailedLabel, string AdvancedLabel);

    /// <summary>設定版本清單顯示列（§9.5）。</summary>
    private sealed record VersionRow(long Id, string TimeLabel, string KeysLabel, string ReasonLabel, string ActorLabel);

    /// <summary>多磁碟錄影清單顯示列（角色與空間文字在語言切換時會重畫）。</summary>
    private sealed record DiskRow(string Root, string RoleLabel, string SpaceLabel);

    private readonly SqliteStore _store;
    private readonly string _dataRoot;
    private string _recordingsRoot;
    private readonly string _snapshotsRoot;
    private readonly SettingsRepository _settings;

    /// <summary>設定中心正在編輯的錄影磁碟清單（順序即優先序，第 0 筆為主要碟）。</summary>
    private List<RecordingStorage.RecordingDiskDto> _diskConfig = [];
    private readonly AlertRuleRepository _rules;
    private readonly IoRepository _io;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _ioRules;
    private readonly IoMonitorHost? _ioHost;
    private readonly AccessDeviceRepository _accessDevices;
    private readonly AccessDownloadJobRepository _accessJobs;
    private readonly AccessParameterDraftRepository _accessDrafts;
    private readonly AccessDoorRepository _accessDoors;
    private readonly AccessCardRepository _accessCards;
    private readonly AccessCardFloorRepository _accessCardFloors;
    private readonly AccessElevatorRelayRepository _elevatorRelays;
    private readonly AccessAnomalyRepository _accessAnomalies;
    private readonly AccessDuressCodeRepository _duressCodes;
    private readonly AccessVisitorCardRepository _visitors;
    private readonly AccessVisitorReservationRepository _reservations;
    private readonly AccessTimeRepository _accessTime;
    private readonly AccessPermissionRepository _accessPermissions;
    private readonly AuditLogRepository _accessAudit;
    private readonly AccessDoorLinkRepository _accessLinks;
    private readonly AccessHeartbeatRepository _accessHeartbeats;
    private readonly AccessInterlockRepository _accessInterlock;
    private readonly AccessEmergencyRepository _accessEmergency;
    private readonly DoorEventRepository _accessEvents;
    private readonly AccessStatsRepository _accessStats;
    private bool _accessEventsLiveSubscribed;
    private List<AccessEventRow> _accessEventRows = [];
    private bool _suppressAccessParser;

    /// <summary>
    /// 攝影機 DI 監視主機（規則鏈與事件訂閱）。在這一頁綁定／解除端子後要叫它重掃，
    /// 否則要等到程式重啟才會開始（或停止）監視那個端子。
    /// </summary>
    private readonly CameraDiHost? _cameraDiHost;

    /// <summary>攝影機乾接點清單的快取（重新整理時只重算「已綁定」欄，不必再問一次設備）。</summary>
    private List<IoCamTerminalRow> _ioCamTerminals = [];

    private readonly ChannelRepository _channels;
    private readonly DeviceRepository _devices;

    /// <summary>
    /// IO 連動規則下拉與清單的接點標籤來源名稱（模組名／攝影機名），由
    /// <see cref="RefreshPortLabelSources"/> 一次填好。光看 <c>DI#1</c> 分不出是哪顆模組或哪台攝影機。
    /// </summary>
    private Dictionary<int, IoChannel> _ioChannelById = new();
    private Dictionary<int, string> _ioDeviceNames = new();
    private Dictionary<int, string> _channelNames = new();

    /// <summary>正在編輯的 IO 連動規則 Id；null＝新增模式。</summary>
    private long? _editingIoRuleId;

    /// <summary>§17：SOP 動作群組存取（可重用動作序列，不含條件或迴圈）。</summary>
    private readonly IoSopRepository _ioSops;

    /// <summary>編輯中的有序動作清單（確認時整批寫入 io_rule_actions）。</summary>
    private readonly List<IoRuleActionRecord> _editingIoRuleActions = [];
    private int _editingIoActionIndex = -1;
    private bool _suppressIoActionSelection;
    private long? _selectedIoSopGroupId;
    private readonly MapRepository _maps;
    private readonly string _mapsRoot;
    private readonly UserRepository _users;
    private readonly EnterpriseAuthService _enterprise;
    private readonly AuthProviderRepository _providers;
    private readonly ShareHost? _shareHost;
    private readonly WebHost? _webHost;
    private readonly QctekCompatHost? _qctekHost;

    /// <summary>
    /// 兩個網路服務的連接埠協調者。有它時「套用」一次會同時處理 Web 與相容服務的
    /// 先後順序（共用埠時公開埠要讓給多工器），否則退回各自套用。
    /// </summary>
    private readonly NetworkPortCoordinator? _network;
    private readonly ChannelManager? _manager;

    /// <summary>
    /// 回放前收檔的服務；由主視窗一路傳進來。null 時回放照舊只看索引現況。
    /// </summary>
    private readonly IPlaybackRecordingFinalizer? _playbackFinalizer;
    private readonly PatrolHostService? _patrolHost;
    private readonly Action? _channelsChanged;
    private readonly Action? _eventRulesChanged;
    private readonly Func<DateTime, IReadOnlyDictionary<int, int>>? _ruleAlarmCounts;
    private readonly Func<int, int>? _acknowledgeRule;
    private readonly Func<int>? _acknowledgeAll;

    /// <summary>
    /// 監看牆顯示項目的中介（快速列／事件面板／警報窗／第二螢幕／AI 疊加）。
    /// 這些開關原本在監控中心頂欄，現在收在「功能」頁；牆面仍是狀態的唯一持有者。
    /// </summary>
    private readonly IWallDisplayOptions? _wallDisplay;

    /// <summary>CheckBox → 顯示項目的對照（按下時才知道要改哪一個）。</summary>
    private readonly Dictionary<CheckBox, WallDisplayOption> _wallDisplayBoxes = [];

    /// <summary>載入／回拋同步勾選時壓住 <c>Checked</c> 事件，避免把讀到的值再寫回去。</summary>
    private bool _suppressWallDisplay;

    private readonly Dictionary<ComboBox, string> _screenAssignmentBoxes = [];
    private bool _suppressScreenAssignment;

    /// <summary>切換錄影磁碟時通知主視窗立即套用（重建錄影工作階段）。</summary>
    private readonly Action<string>? _recordingsRootChanged;
    private readonly Action<string, string>? _screenAssignmentChanged;

    private bool _suppressAuthToggle;

    /// <summary>門禁輪詢宿主（§87）：設定改完呼叫 <see cref="PongeeAccessHost.RefreshAndStart"/> 立即生效。</summary>
    public PongeeAccessHost? AccessHost { get; set; }

    public SettingsWindow(
        SqliteStore store,
        string dataRoot,
        IoMonitorHost? ioHost = null,
        CameraDiHost? cameraDiHost = null,
        ShareHost? shareHost = null,
        ChannelManager? manager = null,
        PatrolHostService? patrolHost = null,
        Action? channelsChanged = null,
        Action<string>? recordingsRootChanged = null,
        WebHost? webHost = null,
        QctekCompatHost? qctekHost = null,
        NetworkPortCoordinator? networkHost = null,
        IPlaybackRecordingFinalizer? playbackFinalizer = null,
        IWallDisplayOptions? wallDisplay = null,
        Action<string, string>? screenAssignmentChanged = null,
        Action? eventRulesChanged = null,
        Func<DateTime, IReadOnlyDictionary<int, int>>? ruleAlarmCounts = null,
        Func<int, int>? acknowledgeRule = null,
        Func<int>? acknowledgeAll = null)
    {
        _store = store;
        _dataRoot = dataRoot;
        _settings = new SettingsRepository(store);
        _recordingsRoot = RecordingStorage.ResolveConfiguredRoot(
            dataRoot,
            _settings.Get(RecordingStorage.RootSettingKey));
        _snapshotsRoot = Path.Combine(dataRoot, "snapshots");
        _rules = new AlertRuleRepository(store);
        _io = new IoRepository(store);
        _ports = new IoPortRepository(store);
        _ioRules = new IoRuleRepository(store);
        _ioSops = new IoSopRepository(store);
        _ioHost = ioHost;
        _accessDevices = new AccessDeviceRepository(store);
        _accessJobs = new AccessDownloadJobRepository(store);
        _accessDrafts = new AccessParameterDraftRepository(store);
        _accessDoors = new AccessDoorRepository(store);
        _accessReaderParams = new AccessReaderParamsRepository(store);
        _accessInquiry = new AccessEventInquiryRepository(store);
        _accessBackup = new AccessConfigBackupRepository(store);
        _accessBackupSnapshots = new AccessConfigSnapshotStore(Path.Combine(_dataRoot, "backup", "snapshots"));
        _accessDoorPins = new AccessDoorPinsRepository(store);
        _accessSwitchCards = new AccessSwitchCardRepository(store);
        _accessEmployees = new AccessEmployeeRepository(store);
        _accessAlarmTimezones = new AccessAlarmTimezoneRepository(store);
        _accessPersonDoors = new AccessPersonDoorRepository(store);
        _accessBlockCards = new AccessBlockCardRepository(store);
        _accessReaderInquiry = new AccessReaderInquiryRepository(store);
        _dbMaint = new DatabaseMaintenanceRepository(store);
        _accessElevators = new AccessElevatorRepository(store);
        _accessAutoClasses = new AccessAutoClassRepository(store);
        _accessCards = new AccessCardRepository(store);
        _accessCardFloors = new AccessCardFloorRepository(store);
        _elevatorRelays = new AccessElevatorRelayRepository(store);
        _accessAnomalies = new AccessAnomalyRepository(store);
        _duressCodes = new AccessDuressCodeRepository(store);
        _visitors = new AccessVisitorCardRepository(store);
        _reservations = new AccessVisitorReservationRepository(store);
        _accessTime = new AccessTimeRepository(store);
        _accessPermissions = new AccessPermissionRepository(store);
        _accessAudit = new AuditLogRepository(store);
        _accessLinks = new AccessDoorLinkRepository(store);
        _accessHeartbeats = new AccessHeartbeatRepository(store);
        _accessInterlock = new AccessInterlockRepository(store);
        _accessEmergency = new AccessEmergencyRepository(store);
        _accessEvents = new DoorEventRepository(store);
        _accessStats = new AccessStatsRepository(store);
        _cameraDiHost = cameraDiHost;
        _channels = new ChannelRepository(store);
        _devices = new DeviceRepository(store, new AuditLogRepository(store));
        _maps = new MapRepository(store);
        _mapsRoot = Path.Combine(dataRoot, "maps");
        _users = new UserRepository(store);
        _enterprise = new EnterpriseAuthService(store);
        _providers = new AuthProviderRepository(store);
        _shareHost = shareHost;
        _webHost = webHost;
        _qctekHost = qctekHost;
        _network = networkHost;
        _manager = manager;
        _patrolHost = patrolHost;
        _playbackFinalizer = playbackFinalizer;
        _wallDisplay = wallDisplay;
        // 由主視窗傳入：攝影機／頻道管理異動後立即請主視窗重載監看區。
        _channelsChanged = channelsChanged;
        _eventRulesChanged = eventRulesChanged;
        _ruleAlarmCounts = ruleAlarmCounts;
        _acknowledgeRule = acknowledgeRule;
        _acknowledgeAll = acknowledgeAll;
        _recordingsRootChanged = recordingsRootChanged;
        _screenAssignmentChanged = screenAssignmentChanged;
        _offsite = new OffsiteReplicationRepository(store);

        InitializeComponent();
        PopulateAccessSelectorChoices();
        PopulateSettingsSuggestionCombos();
        Title = Localizer.T("Settings.Title");
        _ioStateTimer.Interval = TimeSpan.FromSeconds(1);
        _ioStateTimer.Tick += OnIoStateTimerTick;
        _ioStateTimer.Start();

        // 門禁總覽與互鎖狀態自動刷新（§195）：只在門禁頁可見時跑（見導覽切頁與 OnAccessLiveTimerTick）。
        _accessLiveTimer.Interval = TimeSpan.FromSeconds(10);
        _accessLiveTimer.Tick += OnAccessLiveTimerTick;


        // 裝置／頻道管理限 admin（與主視窗一致）；viewer 仍看得到入口，但按鈕停用。
        var isAdmin = SessionContext.IsAdmin;
        OpenCameraManagerButton.IsEnabled = isAdmin;
        OpenChannelManagerButton.IsEnabled = isAdmin;
        OpenMonitorGroupsButton.IsEnabled = isAdmin;

        VersionText.Text = $"HeliVMS {Assembly.GetExecutingAssembly().GetName().Version}";
        DataRootText.Text = _dataRoot;
        RecordingsRootText.Text = _recordingsRoot;
        SnapshotsRootText.Text = _snapshotsRoot;

        ReloadReserve();
        ReloadSnapshotDays();
        ReloadAlarmRetentionDays();
        ReloadAuditRetentionDays();
        ReloadAccessRetentionDays();
        ReloadUsage();
        ReloadRecordingsDisk();
        ReloadBandwidthBudget();
        ReloadSegmentSeconds();
        ReloadHourlyMerge();
        ReloadLicense();
        ReloadNotify();
        ReloadRules();
        ReloadTamper();
        IoContactFilterCombo.SelectionChanged += OnIoContactFilterChanged;
        // 第一項是「全部」（其餘兩項是 DI／DO 的協定名稱，不譯）。
        IoContactFilterCombo.Items[0] = new ComboBoxItem { Content = Localizer.T("Settings.IoFilterAll") };
        IoContactFilterCombo.SelectedIndex = 0;
        ReloadIo();
        ShowIoSubPage(0);
        ReloadAuthPolicy();
        ReloadUsers();
        ReloadEnterpriseProviders();
        ReloadBackup();
        ReloadOffsite();
        ReloadShare();
        ReloadNetwork();

        var langIdx = Array.IndexOf(I18n.Languages, Localizer.Lang);
        LangCombo.SelectedIndex = langIdx >= 0 ? langIdx : 0;
        OskToggleCheck.IsChecked = Osk.Enabled;
        ReloadHwAccel();
        ReloadLiveDecodeLimits();
        ReloadWallWallpaper();
        RebuildMirrorWallpaperRows();
        ReloadRemotePlayback();
        ReloadPlaybackStep();
        ApplyI18n();
        ReloadIoRuleChoices();
        RefreshIoRules();
        RefreshIoSopGroups();
        ResetIoRuleForm();
        SetupWallDisplay();
        SetupScreenAssignments();
        ReloadTools();

        FillAbout();

        SettingsNav.SelectedIndex = 0;
    }

    /// <summary>
    /// 開發用：切到左側導覽的第 <paramref name="index"/> 個項目（索引就是
    /// <c>SettingsNav.Items</c> 的位置，群組標題也算一格）。
    /// </summary>
    /// <remarks>
    /// 只為了 <c>--snapshot-settings &lt;png&gt; &lt;index&gt;</c>：設定中心每一頁的長相
    /// 只能從程式內部渲染（WPF 走 DirectX，外部擷取全黑），要逐頁對照就需要能指定頁面。
    /// </remarks>
    public void SelectNavIndex(int index)
    {
        if (SettingsNav is not null && index >= 0 && index < SettingsNav.Items.Count)
        {
            SettingsNav.SelectedIndex = index;
        }
    }

    /// <summary>
    /// 開發用：把內容區捲到指定比例（0＝頂端、1＝底部）。
    /// </summary>
    /// <remarks>
    /// 一頁的內容常常比視窗高，截圖只看得到第一屏——「下面那幾張卡片長什麼樣」同樣是
    /// 這次改版要確認的事，所以讓 <c>--snapshot-settings</c> 能多帶一個捲動比例。
    /// </remarks>
    public void ScrollContentTo(double fraction)
    {
        if (SettingsContentScroll is null)
        {
            return;
        }

        SettingsContentScroll.UpdateLayout();
        var max = SettingsContentScroll.ScrollableHeight;
        if (max <= 0)
        {
            return;
        }

        var target = Math.Clamp(fraction, 0d, 1d) * max;
        SettingsContentScroll.ScrollToVerticalOffset(target);
        SettingsContentScroll.UpdateLayout();
    }

    /// <summary>
    /// 開發用：切到 IO 頁的第 <paramref name="page"/> 個子頁（0＝DI、1＝DO、2＝管理設備、3＝連動規則）。
    /// </summary>
    /// <remarks>
    /// IO 頁把「接點清單」「管理設備」與「連動規則」拆成不同子頁，而截圖工具只能選左側導覽；
    /// 少了這個入口，管理設備那兩張表單與連動規則編輯器改完後沒有任何辦法目視確認。
    /// </remarks>
    public void SelectIoSubPage(int page) => ShowIoSubPage(page);

    /// <summary>
    /// §401／§417：顯示舊版 Pongee 進階設定（PageAccess）。新版 AccessWindow 的「進階設定」
    /// 按鈕會呼叫這裡；不再由側欄「門禁」直接開啟，避免舊 UI 成為門禁的門面。
    /// </summary>
    public void ShowLegacyAccessPage()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        PageGeneral.Visibility = Visibility.Collapsed;
        PageDevices.Visibility = Visibility.Collapsed;
        PageStorage.Visibility = Visibility.Collapsed;
        PageLicense.Visibility = Visibility.Collapsed;
        PageLaunch.Visibility = Visibility.Collapsed;
        PageNotify.Visibility = Visibility.Collapsed;
        PageRules.Visibility = Visibility.Collapsed;
        PageIo.Visibility = Visibility.Collapsed;
        PageMap.Visibility = Visibility.Collapsed;
        PageUsers.Visibility = Visibility.Collapsed;
        PageBackup.Visibility = Visibility.Collapsed;
        PageSystem.Visibility = Visibility.Collapsed;
        PageAccess.Visibility = Visibility.Visible;
        if (SettingsNav is not null)
        {
            SettingsNav.SelectedItem = null;
        }

        // §410：進階設定主要用來調卡機（攝影機綁定／開門秒數），直接開「卡機」子頁；
        // 切頁後把捲軸拉回頂端，並在內容就緒後再取前景（Topmost 暫時切換避免被主視窗蓋住）。
        ShowAccessSubPage(1);
        SettingsContentScroll?.ScrollToVerticalOffset(0);
        _accessLiveTimer.Start();
        Show();
        Topmost = true;
        Activate();
        Topmost = false;
        Focus();
    }

    /// <summary>填入「關於」頁的版本與儲存路徑資訊。</summary>
    private void FillAbout()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        var informational = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var aboutVer = $"HeliVMS {informational ?? version}";
        if (AboutVersion is not null) AboutVersion.Text = aboutVer;
        if (AboutProduct is not null) AboutProduct.ToolTip = aboutVer;
        // merged into system page




        FillAutoStart();
    }

    /// <summary>
    /// 呈現登入自啟的目前狀態。
    ///
    /// 勾選框在讀不到登錄檔時直接停用並說明原因，而不是讓使用者勾了之後
    /// 重開機發現沒生效——那種故障完全沒有其他線索可循。
    /// </summary>
    private void FillAutoStart()
    {
        AutoStartBox.Content = Localizer.T("Settings.AutoStart");
        AutoStartBox.ToolTip = Localizer.T("Settings.AutoStartHint");

        if (!RegistryAutoStartStore.IsInteractiveSession() || RegistryAutoStartStore.IsBlockedByPolicy())
        {
            AutoStartBox.IsEnabled = false;
            AutoStartBox.IsChecked = false;
            AutoStartHint.Text = Localizer.T("Settings.AutoStartUnavailable");
            return;
        }

        try
        {
            AutoStartBox.IsChecked = NewAutoStart().IsEnabled();
            AutoStartHint.Text = AutoStartBox.IsChecked == true ? Localizer.T("Settings.AutoStartOn") : Localizer.T("Settings.AutoStartOff");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            AutoStartBox.IsEnabled = false;
            AutoStartHint.Text = string.Format(Localizer.T("Settings.AutoStartFailed"), ex.Message);
        }
    }

    private AutoStartService NewAutoStart() =>
        new(new RegistryAutoStartStore(), AutoStartService.CurrentExecutablePath());

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        try
        {
            NewAutoStart().SetEnabled(AutoStartBox.IsChecked == true);
            AutoStartHint.Text = AutoStartBox.IsChecked == true ? Localizer.T("Settings.AutoStartOn") : Localizer.T("Settings.AutoStartOff");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            // 回復勾選狀態：畫面顯示的必須是實際生效的設定，否則使用者會以為已啟用。
            AutoStartBox.IsChecked = !AutoStartBox.IsChecked;
            AutoStartHint.Text = string.Format(Localizer.T("Settings.AutoStartFailed"), ex.Message);
        }
    }

    /// <summary>依現況語言套用設定視窗的全部靜態文字（M57）。</summary>
    /// <summary>
    /// 門禁表單下拉選單的固定選項（§289）：可枚舉的欄位一律改成下拉（埠、序列埠、站號、位址、開門秒數、
    /// 重複讀卡間隔、命令位址／first／second），避免手打錯值；IsEditable 仍允許輸入清單外的值。
    /// </summary>
    private void PopulateAccessSelectorChoices()
    {
        FillAccessCombo(AccessDevicePortBox, ["4001", "4002", "4003", "4004", "5000", "8000", "8080", "9000"]);
        FillAccessCombo(AccessDeviceSerialPortBox, Enumerable.Range(1, 64).Select(static n => $"COM{n}"));
        FillAccessCombo(AccessDeviceStationBox, Enumerable.Range(0, 100).Select(static n => n.ToString("00", CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessDoorAddressBox, Enumerable.Range(0, 100).Select(static n => n.ToString("00", CultureInfo.InvariantCulture)));
        FillAccessCombo(
            AccessDoorOpenSecondsBox,
            [.. Enumerable.Range(1, 60).Select(static n => n.ToString(CultureInfo.InvariantCulture)), "90", "120", "180", "300", "600"]);
        FillAccessCombo(AccessDoorRepeatCardBox, Enumerable.Range(0, 61).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessCommandAddressBox, [string.Empty, .. Enumerable.Range(0, 100).Select(static n => n.ToString("00", CultureInfo.InvariantCulture))]);
        FillAccessCombo(AccessCommandFirstBox, [string.Empty, .. Enumerable.Range(0, 256).Select(static n => n.ToString(CultureInfo.InvariantCulture))]);
        FillAccessCombo(AccessCommandSecondBox, [string.Empty, .. Enumerable.Range(0, 256).Select(static n => n.ToString(CultureInfo.InvariantCulture))]);
        var seconds = Enumerable.Range(0, 100).Select(static n => n.ToString(CultureInfo.InvariantCulture)).ToArray();
        FillAccessCombo(AccessReaderParamOpenSecCodeBox, seconds);
        FillAccessCombo(AccessReaderParamRepeatCardTimeBox, seconds);
        FillAccessCombo(AccessReaderParamTrialErrorBox, seconds);
        FillAccessCombo(AccessReaderParamAntiCollisionBox, Enumerable.Range(0, 81).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(
            AccessReaderParamWatchSecondsBox,
            ["0", "1", "2", "3", "5", "10", "15", "20", "30", "45", "60", "90", "120", "180", "300", "600", "900", "1200", "1800", "3600", "7200", "9999"]);
        FillAccessCombo(AccessReaderParamCardDigitsBox, Enumerable.Range(1, 16).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessReaderParamChannelBox, Enumerable.Range(0, 256).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        var timeouts = new[] { "0", "100", "200", "500", "1000", "2000", "3000", "5000", "10000", "15000", "30000", "60000" };
        FillAccessCombo(AccessReaderParamUploadTimeoutMsBox, timeouts);
        FillAccessCombo(AccessReaderParamRevTimeoutMsBox, timeouts);
        var clearHours = new[] { "0", "1", "2", "3", "4", "6", "8", "12", "24", "48", "72", "168", "720", "999" };
        FillAccessCombo(AccessReaderParamAutoClearHoursBox, clearHours);
        FillAccessCombo(AccessAdvancedAutoClearHoursBox, clearHours);
        FillAccessCombo(AccessAlarmTzNoBox, Enumerable.Range(0, 16).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessAlarmTzDurationBox, ["0", "1", "5", "10", "30", "60", "120", "300", "600", "1800", "3600", "7200", "65535"]);
        FillAccessCombo(AccessPersonDoorModeBox, Enumerable.Range(0, 100).Select(static n => n.ToString("00", CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessFloorRelayIdBox, Enumerable.Range(1, 96).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessVisitorHoursBox, ["1", "2", "4", "8", "12", "24", "48", "72", "168", "720", "2160"]);
        FillAccessCombo(AccessVisitorWarnHoursBox, Enumerable.Range(1, 24).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessVisitorRetainDaysBox, ["7", "14", "30", "60", "90", "180", "365", "3650"]);
        var limits = new[] { "10", "20", "50", "100", "200", "500" };
        FillAccessCombo(AccessInquiryLimitBox, limits);
        FillAccessCombo(AccessEventsLimitBox, limits);
        FillAccessCombo(AccessAnomalyDaysBox, ["1", "3", "7", "14", "30", "31"]);
        var intervals = new[] { "1", "2", "4", "6", "8", "12", "24", "48", "72", "168" };
        FillAccessCombo(AccessAnomalyAutoIntervalBox, intervals);
        FillAccessCombo(AccessAutoBackupIntervalBox, intervals);
        FillAccessCombo(AccessAnomalyAutoThresholdBox, ["1", "2", "3", "5", "10", "20", "50", "100"]);
        FillAccessCombo(AccessAutoBackupKeepBox, ["1", "2", "3", "5", "10", "20", "50", "100"]);
        FillAccessCombo(AccessAutoBackupNotifyBox, ["1", "2", "3", "5", "10"]);
        FillAccessCombo(AccessAutoBackupKeepDaysBox, ["0", "7", "14", "30", "60", "90", "180", "365", "3650"]);
        var pins = Enumerable.Range(1, 9999).Select(static n => n.ToString("0000", CultureInfo.InvariantCulture)).ToArray();
        foreach (var pinBox in new[]
                 {
                     AccessDoorPin1Box, AccessDoorPin2Box, AccessDoorPin3Box, AccessDoorPin4Box,
                     AccessDoorPin5Box, AccessDoorPin6Box, AccessDoorPin7Box, AccessDoorPin8Box,
                     AccessDuressCodeBox,
                 })
        {
            pinBox.ItemsSource = pins;
        }
        SetAccessComboDefault(AccessInquiryLimitBox, "100");
        SetAccessComboDefault(AccessEventsLimitBox, "100");
        SetAccessComboDefault(AccessAnomalyDaysBox, "7");
        SetAccessComboDefault(AccessVisitorHoursBox, "8");
        SetAccessComboDefault(AccessDevicePortBox, "4001");
        SetAccessComboDefault(AccessDeviceSerialPortBox, "COM1");
        SetAccessComboDefault(AccessDeviceStationBox, "00");
        SetAccessComboDefault(AccessDoorAddressBox, "00");
        SetAccessComboDefault(AccessDoorOpenSecondsBox, "5");
        SetAccessComboDefault(AccessDoorRepeatCardBox, "0");
        AccessCommandAddressBox.Text = string.Empty;
        AccessCommandFirstBox.Text = string.Empty;
        AccessCommandSecondBox.Text = string.Empty;
        if (AccessDeviceTransportCombo.SelectedIndex < 0)
        {
            AccessDeviceTransportCombo.SelectedIndex = 0;
        }
    }

    /// <summary>設定中心一般／通知／規則／IO／維運欄位的可枚舉建議（§297）。</summary>
    private void PopulateSettingsSuggestionCombos()
    {
        var times = Enumerable.Range(0, 48)
            .Select(static i => $"{i / 2:00}:{(i % 2 == 0 ? "00" : "30")}")
            .ToArray();
        var eventTypes = new[]
        {
            "motion", "sensor", "tripwire", "perimeter", "smart_motion", "shelter",
            "offline", "online", "manual", "schedule", "system", "access_denied",
            "access_coercion", "access_clock_drift", "access_config_backup_failed",
            "access_floor_denied", "access_anomaly_detected",
        };

        FillAccessCombo(BandwidthBudgetTextBox, ["0", "10", "20", "50", "100", "200", "500", "1000"]);
        FillAccessCombo(SegmentSecondsTextBox, ["30", "60", "120", "300", "600", "900", "1800", "3600"]);
        FillAccessCombo(ReserveTextBox, ["0", "1", "2", "5", "10", "20", "50", "100", "200", "500"]);
        FillAccessCombo(SnapshotDaysTextBox, ["1", "7", "14", "30", "60", "90", "180", "365", "3650"]);
        FillAccessCombo(AlarmRetentionDaysTextBox, ["1", "7", "30", "90", "180", "365", "730", "1825", "3650", "36500"]);
        FillAccessCombo(AuditRetentionDaysTextBox, ["0", "7", "30", "90", "180", "365", "730", "1825", "3650", "36500"]);
        FillAccessCombo(AccessRetentionDaysTextBox, ["0", "7", "30", "90", "180", "365", "730", "1825", "3650", "36500"]);
        FillAccessCombo(PlanChannelsBox, ["1", "4", "8", "16", "32", "64"]);
        FillAccessCombo(PlanMbpsBox, ["1", "2", "4", "8", "12", "16", "24", "32"]);
        FillAccessCombo(PlanDaysBox, ["1", "7", "14", "30", "60", "90", "180", "365"]);
        FillAccessCombo(PlanDiskSizeBox, ["1", "2", "4", "8", "12", "16", "24"]);
        FillAccessCombo(PlanExistingDisksBox, ["0", "1", "2", "4", "8", "16"]);
        FillAccessCombo(SharePortBox, ["80", "443", "8080", "8443", "9000"]);
        FillAccessCombo(NotifySmtpPortBox, ["25", "465", "587", "2525"]);
        FillAccessCombo(NotifyMqttPortBox, ["1883", "8883"]);
        FillAccessCombo(NotifySnmpPortBox, ["161", "162"]);
        FillAccessCombo(NotifyQuietStartBox, times);
        FillAccessCombo(NotifyQuietEndBox, times);
        FillAccessCombo(RuleEventTypeBox, eventTypes);
        FillAccessCombo(RuleFrameMinutesBox, ["0", "1", "5", "10", "30", "60", "360", "1440"]);
        FillAccessCombo(RuleMinEventsBox, ["1", "2", "3", "5", "10", "20", "50", "100"]);
        FillAccessCombo(IoDebounceBox, ["0", "50", "100", "200", "500", "1000", "2000"]);
        FillAccessCombo(IoAddDebounceBox, ["0", "50", "100", "200", "500", "1000", "2000"]);
        FillAccessCombo(IoPortBox, ["502", "503", "1502", "8502"]);
        FillAccessCombo(IoPollBox, ["100", "250", "500", "1000", "2000", "5000"]);
        FillAccessCombo(IoDiCountBox, ["1", "2", "4", "8", "16", "32"]);
        FillAccessCombo(IoDoCountBox, ["1", "2", "4", "8", "16", "32"]);
        FillAccessCombo(IoRuleEventTypeBox, eventTypes);
        FillAccessCombo(IoRuleRetriggerBox, ["0", "5", "10", "30", "60", "300"]);
        FillAccessCombo(IoRuleDelayBox, ["0", "1", "5", "10", "30", "60"]);
        FillAccessCombo(IoRuleParamBox, ["0", "1", "2", "3", "4", "5", "10", "20", "50", "100"]);
        FillAccessCombo(IoRuleOutputSecBox, ["0", "1", "2", "5", "10", "30", "60", "300"]);
        FillAccessCombo(IoRuleResetBox, ["0", "1", "2", "5", "10", "30", "60", "300"]);
        FillAccessCombo(AccessHeartbeatMissedBox, ["1", "2", "3", "5", "10", "20"]);
        FillAccessCombo(AccessBatchExtendDaysBox, ["1", "7", "14", "30", "60", "90", "180", "365", "730", "3650"]);
        FillAccessCombo(AccessSegmentDaysBox, ["1", "7", "14", "30", "31", "60", "90", "180", "365"]);
        FillAccessCombo(AccessSwitchCardTimeBox, times);
        FillAccessCombo(AccessAutoClassStartBox, times);
        FillAccessCombo(AccessAutoClassEndBox, times);
        FillAccessCombo(AuthThresholdBox, ["1", "3", "5", "10", "20", "50", "99"]);
        FillAccessCombo(AuthMinutesBox, ["1", "5", "10", "15", "30", "60", "120", "240", "480", "720", "1440"]);
        FillAccessCombo(BackupIntervalBox, ["1", "6", "12", "24", "48", "72", "168"]);
        FillAccessCombo(OffsiteIntervalBox, ["15", "30", "60", "240", "720", "1440", "2880", "10080"]);
        FillAccessCombo(WebPortBox, ["80", "443", "8080", "8443", "9000"]);
        FillAccessCombo(QctekPortBox, ["80", "443", "5170", "8000", "8080", "8443"]);
        FillAccessCombo(AccessAutoBackupDailyBox, times);
        FillAccessCombo(AccessSegmentStartBox, times);
        FillAccessCombo(AccessSegmentEndBox, times);
        FillAccessCombo(IoAddIndexBox, Enumerable.Range(0, 64).Select(static n => n.ToString(CultureInfo.InvariantCulture)));
        FillAccessCombo(AccessAutoClassCodeBox, Enumerable.Range(0, 100).Select(static n => n.ToString("00", CultureInfo.InvariantCulture)));
    }

    private static void FillAccessCombo(ComboBox combo, IEnumerable<string> items)
    {
        var current = combo.Text;
        combo.Items.Clear();
        foreach (var item in items)
        {
            combo.Items.Add(item);
        }
        if (!string.IsNullOrEmpty(current))
        {
            combo.Text = current;
        }
    }

    private static void SetAccessComboDefault(ComboBox combo, string value)
    {
        if (string.IsNullOrEmpty(combo.Text))
        {
            combo.Text = value;
        }
    }

    /// <summary>門禁下拉選單的選項文字依目前語系改寫（§289）：XAML 內只留 Tag／空 Content，文字走 Localizer。</summary>
    private void ApplyAccessComboI18n()
    {
        SetAccessComboItemContent(AccessDeviceTransportCombo, 0, "Settings.AccessTransportTcp");
        SetAccessComboItemContent(AccessDeviceTransportCombo, 1, "Settings.AccessTransportSerial");
        SetAccessComboItemContent(AccessDoorDirectionCombo, 0, "Settings.AccessDirectionIn");
        SetAccessComboItemContent(AccessDoorDirectionCombo, 1, "Settings.AccessDirectionOut");
        SetAccessComboItemContent(AccessLinkModeCombo, 0, "Settings.AccessLinkModeUnlock");
        SetAccessComboItemContent(AccessLinkModeCombo, 1, "Settings.AccessLinkModeLock");
        SetAccessComboItemContent(AccessInquiryDirectionCombo, 1, "Settings.AccessDirectionIn");
        SetAccessComboItemContent(AccessInquiryDirectionCombo, 2, "Settings.AccessDirectionOut");
        var kindKeys = new[]
        {
            "Settings.AccessCommandKindClock",
            "Settings.AccessCommandKindHoliday",
            "Settings.AccessCommandKindHolidayAll",
            "Settings.AccessCommandKindFunction",
            "Settings.AccessCommandKindDuty",
            "Settings.AccessCommandKindCounter",
            "Settings.AccessCommandKindInquiry",
            "Settings.AccessCommandKindTimezone",
            "Settings.AccessCommandKindInquiryTimezone",
            "Settings.AccessCommandKindFloor",
            "Settings.AccessCommandKindPm",
            "Settings.AccessCommandKindPmOver",
            "Settings.AccessCommandKindBroadcast",
            "Settings.AccessCommandKindDateAdjust",
        };
        for (var i = 0; i < kindKeys.Length && i < AccessCommandKindCombo.Items.Count; i++)
        {
            SetAccessComboItemContent(AccessCommandKindCombo, i, kindKeys[i]);
        }
    }

    private static void SetAccessComboItemContent(ComboBox combo, int index, string key)
    {
        if (index < combo.Items.Count && combo.Items[index] is ComboBoxItem item)
        {
            item.Content = Localizer.T(key);
        }
    }

    /// <summary>設定中心自由欄位格式提示（§301）：主機／URL／路徑與 Web 設定中心同步。</summary>
    private void ApplyFormatHints()
    {
        RemotePlaybackBaseUrlBox.ToolTip = Localizer.T("Settings.FormatUrlHint");
        ShareBaseUrlBox.ToolTip = Localizer.T("Settings.FormatUrlHint");
        NotifyWebhookUrlBox.ToolTip = Localizer.T("Settings.FormatUrlHint");
        NotifyPushEndpointBox.ToolTip = Localizer.T("Settings.FormatUrlHint");
        NotifyTeamPlusApiUrlBox.ToolTip = Localizer.T("Settings.FormatUrlHint");
        NotifySmtpHostBox.ToolTip = Localizer.T("Settings.FormatHostHint");
        NotifyMqttHostBox.ToolTip = Localizer.T("Settings.FormatHostHint");
        NotifySnmpHostBox.ToolTip = Localizer.T("Settings.FormatHostHint");
        AccessDeviceHostBox.ToolTip = Localizer.T("Settings.FormatHostHint");
        NtpServerBox.ToolTip = Localizer.T("Settings.FormatHostHint");
        BackupTargetBox.ToolTip = Localizer.T("Settings.FormatPathHint");
        OffsiteSourceBox.ToolTip = Localizer.T("Settings.FormatPathHint");
        OffsiteDestBox.ToolTip = Localizer.T("Settings.FormatPathHint");
        DbMaintLegacyPathBox.ToolTip = Localizer.T("Settings.FormatPathHint");
        WallWallpaperBox.ToolTip = Localizer.T("Settings.FormatPathHint");
        IoRuleSoundBox.ToolTip = Localizer.T("Settings.FormatPathHint");
        AccessEmployeePhotoBox.ToolTip = Localizer.T("Settings.FormatPathHint");
    }

    private void ApplyI18n()
    {
        Title = Localizer.T("Settings.Title");
        ApplyFormatHints();

        // 導航
        NavHeading.Text = Localizer.T("Settings.NavHeading");
        NavGroupGeneral.Content = Localizer.T("Settings.NavGroupGeneral");
        NavGroupDevices.Content = Localizer.T("Settings.NavGroupDevices");
        NavGroupStorage.Content = Localizer.T("Settings.NavGroupStorage");
        NavGroupAlarm.Content = Localizer.T("Settings.NavGroupAlarm");
        NavGroupAdmin.Content = Localizer.T("Settings.NavGroupAdmin");
        NavGeneral.Content = Localizer.T("Settings.NavGeneral");
        NavDevices.Content = Localizer.T("Settings.NavDevices");
        NavStorage.Content = Localizer.T("Settings.NavStorage");
        NavLicense.Content = Localizer.T("Settings.NavLicense");
        NavLaunch.Content = Localizer.T("Settings.NavLaunch");
        NavNotify.Content = Localizer.T("Settings.NavNotify");
        NavRules.Content = Localizer.T("Settings.NavRules");
        NavIo.Content = Localizer.T("Settings.NavIo");
        NavAccess.Content = Localizer.T("Settings.NavAccess");
        AccessTitle.Text = Localizer.T("Settings.AccessTitle");
        AccessDesc.Text = Localizer.T("Settings.AccessDesc");
        AccessSubDeviceButton.Content = Localizer.T("Settings.AccessSubDevice");
        AccessSubDoorButton.Content = Localizer.T("Settings.AccessSubDoor");
        AccessSubTestButton.Content = Localizer.T("Settings.AccessSubTest");
        AccessDeviceHeading.Text = Localizer.T("Settings.AccessDeviceHeading");
        AccessColDeviceName.Header = Localizer.T("Settings.AccessColName");
        AccessColDeviceEndpoint.Header = Localizer.T("Settings.AccessColEndpoint");
        AccessColDevicePoll.Header = Localizer.T("Settings.AccessColPoll");
        AccessColDeviceEnabled.Header = Localizer.T("Settings.AccessColEnabled");
        AccessColDeviceHeartbeat.Header = Localizer.T("Settings.AccessColHeartbeat");
        AccessDeviceNameLabel.Text = Localizer.T("Settings.AccessColName");
        AccessDeviceHostLabel.Text = Localizer.T("Settings.AccessColEndpoint");
        AccessDevicePortLabel.Text = Localizer.T("Settings.AccessPortLabel");
        AccessDeviceTransportLabel.Text = Localizer.T("Settings.AccessDeviceTransportLabel");
        AccessDeviceSerialPortLabel.Text = Localizer.T("Settings.AccessDeviceSerialPortLabel");
        AccessDeviceBaudLabel.Text = Localizer.T("Settings.AccessDeviceBaudLabel");
        AccessDeviceInterfaceLabel.Text = Localizer.T("Settings.AccessDeviceInterfaceLabel");
        AccessDeviceStationLabel.Text = Localizer.T("Settings.AccessDeviceStationLabel");
        AccessAddDeviceButton.Content = Localizer.T("Settings.AccessAddDevice");
        AccessDeleteDeviceButton.Content = Localizer.T("Settings.AccessDeleteDevice");
        AccessMenuAddDevice.Header = Localizer.T("Settings.AccessDeviceMenuAdd");
        AccessMenuDeleteDevice.Header = Localizer.T("Settings.AccessDeviceMenuDelete");
        AccessMenuDetails.Header = Localizer.T("Settings.AccessDeviceMenuDetails");
        AccessMenuResetOffline.Header = Localizer.T("Settings.AccessDeviceMenuResetOffline");
        AccessMenuSetTime.Header = Localizer.T("Settings.AccessDeviceMenuSetTime");
        AccessMenuQueryTime.Header = Localizer.T("Settings.AccessDeviceMenuQueryTime");
        AccessMenuSyncTime.Header = Localizer.T("Settings.AccessDeviceMenuSyncTime");
        AccessMenuFetchRecords.Header = Localizer.T("Settings.AccessDeviceMenuFetchRecords");
        AccessMenuSetParameters.Header = Localizer.T("Settings.AccessDeviceMenuSetParameters");
        AccessMenuQueryParameters.Header = Localizer.T("Settings.AccessDeviceMenuQueryParameters");
        AccessMenuSetFloorParams.Header = Localizer.T("Settings.AccessDeviceMenuSetFloorParams");
        AccessMenuSetPersonAccess.Header = Localizer.T("Settings.AccessDeviceMenuSetPersonAccess");
        AccessMenuSetGroupParams.Header = Localizer.T("Settings.AccessDeviceMenuSetGroupParams");
        AccessMenuSetHolidays.Header = Localizer.T("Settings.AccessDeviceMenuSetHolidays");
        AccessMenuUploadTimezones.Header = Localizer.T("Settings.AccessDeviceMenuUploadTimezones");
        AccessMenuUploadAutoSwitchTimezones.Header = Localizer.T("Settings.AccessDeviceMenuUploadAutoSwitchTimezones");
        AccessMenuUploadFreeTimezones.Header = Localizer.T("Settings.AccessDeviceMenuUploadFreeTimezones");
        AccessMenuRemoteOpen.Header = Localizer.T("Settings.AccessDeviceMenuRemoteOpen");
        AccessMenuClear.Header = Localizer.T("Settings.AccessDeviceMenuClear");
        AccessMenuClearBufferCount.Header = Localizer.T("Settings.AccessDeviceMenuClearBufferCount");
        AccessMenuClearPersonRecords.Header = Localizer.T("Settings.AccessDeviceMenuClearPersonRecords");
        AccessMenuClearTimezones.Header = Localizer.T("Settings.AccessDeviceMenuClearTimezones");
        AccessMenuClearPermissionGroups.Header = Localizer.T("Settings.AccessDeviceMenuClearPermissionGroups");
        AccessMenuClearHolidays.Header = Localizer.T("Settings.AccessDeviceMenuClearHolidays");
        AccessLoginRecordsHeading.Text = Localizer.T("Settings.AccessLoginRecordsHeading");
        AccessLoginColTime.Header = Localizer.T("Settings.AccessLoginColTime");
        AccessLoginColCard.Header = Localizer.T("Settings.AccessLoginColCard");
        AccessLoginColDirection.Header = Localizer.T("Settings.AccessLoginColDirection");
        AccessLoginColDoor.Header = Localizer.T("Settings.AccessLoginColDoor");
        RefreshAccessLoginRecordsButton.Content = Localizer.T("Settings.RefreshAccessLoginRecords");
        AccessParserLabel.Text = Localizer.T("Settings.AccessParserLabel");
        AccessHeartbeatMissedLabel.Text = Localizer.T("Settings.AccessHeartbeatMissedLabel");
        ApplyAccessHeartbeatMissedButton.Content = Localizer.T("Settings.Apply");
        ApplyAccessHeartbeatMissedButton.ToolTip = Localizer.T("Settings.ApplyAccessHeartbeatMissedTip");
        AccessHeartbeatMissedHintText.Text = Localizer.T("Settings.AccessHeartbeatMissedHint");
        AccessCommandDispatchCheck.Content = Localizer.T("Settings.AccessCommandDispatchLabel");
        ApplyAccessCommandDispatchButton.Content = Localizer.T("Settings.Apply");
        ApplyAccessCommandDispatchButton.ToolTip = Localizer.T("Settings.ApplyAccessCommandDispatchTip");
        AccessCommandDispatchHintText.Text = Localizer.T("Settings.AccessCommandDispatchHint");
        AccessCommandHeading.Text = Localizer.T("Settings.AccessCommandHeading");
        AccessCommandHint.Text = Localizer.T("Settings.AccessCommandHint");
        AccessCommandDeviceLabel.Text = Localizer.T("Settings.AccessCommandDeviceLabel");
        AccessCommandKindLabel.Text = Localizer.T("Settings.AccessCommandKindLabel");
        AccessCommandAddressLabel.Text = Localizer.T("Settings.AccessCommandAddressLabel");
        AccessCommandValueLabel.Text = Localizer.T("Settings.AccessCommandValueLabel");
        AccessCommandFirstLabel.Text = Localizer.T("Settings.AccessCommandFirstLabel");
        AccessCommandSecondLabel.Text = Localizer.T("Settings.AccessCommandSecondLabel");
        AccessCommandSendButton.Content = Localizer.T("Settings.AccessCommandSend");
        AccessDoorHeading.Text = Localizer.T("Settings.AccessDoorHeading");
        AccessColDoorDevice.Header = Localizer.T("Settings.AccessColDoorDevice");
        AccessColDoorAddress.Header = Localizer.T("Settings.AccessColDoorAddress");
        AccessColDoorName.Header = Localizer.T("Settings.AccessColDoorName");
        AccessColDoorDirection.Header = Localizer.T("Settings.AccessColDoorDirection");
        AccessColDoorEnabled.Header = Localizer.T("Settings.AccessColEnabled");
        AccessColDoorHeartbeat.Header = Localizer.T("Settings.AccessColHeartbeat");
        AccessDoorDeviceLabel.Text = Localizer.T("Settings.AccessColDoorDevice");
        AccessDoorAddressLabel.Text = Localizer.T("Settings.AccessColDoorAddress");
        AccessDoorNameLabel.Text = Localizer.T("Settings.AccessColDoorName");
        AccessDoorOpenSecondsLabel.Text = Localizer.T("Settings.AccessDoorOpenSecondsLabel");
        AccessDoorDirectionLabel.Text = Localizer.T("Settings.AccessColDoorDirection");
        AccessAddDoorButton.Content = Localizer.T("Settings.AccessAddDoor");
        AccessDeleteDoorButton.Content = Localizer.T("Settings.AccessDeleteDoor");
        AccessTestHeading.Text = Localizer.T("Settings.AccessTestHeading");
        AccessTestDoorLabel.Text = Localizer.T("Settings.AccessTestDoorLabel");
        AccessTestOpenButton.Content = Localizer.T("Settings.AccessTestOpen");
        AccessStatusText.Text = Localizer.T("Settings.AccessTestIdle");
        AccessSubCardButton.Content = Localizer.T("Settings.AccessSubCard");
        AccessSubTimeButton.Content = Localizer.T("Settings.AccessSubTime");
        AccessSubHolidayButton.Content = Localizer.T("Settings.AccessSubHoliday");
        AccessCardHeading.Text = Localizer.T("Settings.AccessCardHeading");
        AccessColCardNo.Header = Localizer.T("Settings.AccessColCardNo");
        AccessColCardName.Header = Localizer.T("Settings.AccessColCardName");
        AccessColCardFrom.Header = Localizer.T("Settings.AccessColCardFrom");
        AccessColCardTo.Header = Localizer.T("Settings.AccessColCardTo");
        AccessColCardEnabled.Header = Localizer.T("Settings.AccessColEnabled");
        AccessCardNoLabel.Text = Localizer.T("Settings.AccessColCardNo");
        AccessCardNameLabel.Text = Localizer.T("Settings.AccessColCardName");
        AccessCardFromLabel.Text = Localizer.T("Settings.AccessColCardFrom");
        AccessCardToLabel.Text = Localizer.T("Settings.AccessColCardTo");
        AccessAddCardButton.Content = Localizer.T("Settings.AccessAddCard");
        AccessUpdateCardButton.Content = Localizer.T("Settings.AccessUpdateCard");
        AccessDeleteCardButton.Content = Localizer.T("Settings.AccessDeleteCard");
        AccessCardEnabledCheck.Content = Localizer.T("Settings.AccessCardEnabled");
        AccessColCardDoorName.Header = Localizer.T("Settings.AccessColCardDoorName");
        AccessColCardDoorMode.Header = Localizer.T("Settings.AccessColCardDoorMode");
        AccessCardDoorLabel.Text = Localizer.T("Settings.AccessCardDoorLabel");
        AccessDoorFreeAccessLabel.Text = Localizer.T("Settings.AccessDoorFreeAccessLabel");
        AccessDoorAutoOpenLabel.Text = Localizer.T("Settings.AccessDoorAutoOpenLabel");
        AccessDoorCameraLabel.Text = Localizer.T("Settings.AccessDoorCameraLabel");
        AccessDoorTimeGroupLabel.Text = Localizer.T("Settings.AccessDoorTimeGroupLabel");
        AccessDoorCompareCardCheck.Content = Localizer.T("Settings.AccessDoorCompareCard");
        AccessDoorCompareTimezoneCheck.Content = Localizer.T("Settings.AccessDoorCompareTimezone");
        AccessDoorCompareValidityCheck.Content = Localizer.T("Settings.AccessDoorCompareValidity");
        AccessApplyDoorSettingsButton.Content = Localizer.T("Settings.AccessApplyDoorSettings");
        AccessSubLinkButton.Content = Localizer.T("Settings.AccessSubLink");
        AccessLinkHeading.Text = Localizer.T("Settings.AccessLinkHeading");
        AccessColLinkSource.Header = Localizer.T("Settings.AccessColLinkSource");
        AccessColLinkTarget.Header = Localizer.T("Settings.AccessColLinkTarget");
        AccessColLinkMode.Header = Localizer.T("Settings.AccessColLinkMode");
        AccessLinkSourceLabel.Text = Localizer.T("Settings.AccessColLinkSource");
        AccessLinkTargetLabel.Text = Localizer.T("Settings.AccessColLinkTarget");
        AccessLinkModeLabel.Text = Localizer.T("Settings.AccessColLinkMode");
        AccessAddLinkButton.Content = Localizer.T("Settings.AccessAddLink");
        AccessDeleteLinkButton.Content = Localizer.T("Settings.AccessDeleteLink");
        AccessSubInterlockButton.Content = Localizer.T("Settings.AccessSubInterlock");
        AccessInterlockHeading.Text = Localizer.T("Settings.AccessInterlockHeading");
        AccessColInterlockName.Header = Localizer.T("Settings.AccessColInterlockName");
        AccessColInterlockMembers.Header = Localizer.T("Settings.AccessColInterlockMembers");
        AccessInterlockNameLabel.Text = Localizer.T("Settings.AccessInterlockNameLabel");
        AccessAddInterlockButton.Content = Localizer.T("Settings.AccessAddInterlock");
        AccessDeleteInterlockButton.Content = Localizer.T("Settings.AccessDeleteInterlock");
        AccessInterlockGroupLabel.Text = Localizer.T("Settings.AccessInterlockGroupLabel");
        AccessInterlockDoorLabel.Text = Localizer.T("Settings.AccessInterlockDoorLabel");
        AccessAddInterlockDoorButton.Content = Localizer.T("Settings.AccessAddInterlockDoor");
        AccessRemoveInterlockDoorButton.Content = Localizer.T("Settings.AccessRemoveInterlockDoor");
        AccessColInterlockState.Header = Localizer.T("Settings.AccessColInterlockState");
        AccessRefreshInterlockButton.Content = Localizer.T("Settings.AccessRefresh");
        AccessDoorAntiPassbackLabel.Text = Localizer.T("Settings.AccessDoorAntiPassbackLabel");
        AccessDoorRepeatCardLabel.Text = Localizer.T("Settings.AccessDoorRepeatCardLabel");
        AccessDoorAntiPassbackCombo.Items.Clear();
        AccessDoorAntiPassbackCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessDoorAntiPassbackOff") });
        AccessDoorAntiPassbackCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessDoorAntiPassbackSingle") });
        AccessDoorAntiPassbackCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessDoorAntiPassbackMulti") });
        AccessDoorAntiPassbackCombo.SelectedIndex = 0;
        ApplyAccessComboI18n();
        AccessTestReasonLabel.Text = Localizer.T("Settings.AccessTestReasonLabel");
        AccessSubEventsButton.Content = Localizer.T("Settings.AccessSubEvents");
        AccessEventsHeading.Text = Localizer.T("Settings.AccessEventsHeading");
        AccessColEventTime.Header = Localizer.T("Settings.AccessColEventTime");
        AccessColEventDoor.Header = Localizer.T("Settings.AccessColEventDoor");
        AccessColEventCard.Header = Localizer.T("Settings.AccessColEventCard");
        AccessColEventDirection.Header = Localizer.T("Settings.AccessColEventDirection");
        AccessColEventGranted.Header = Localizer.T("Settings.AccessColEventGranted");
        AccessColEventReason.Header = Localizer.T("Settings.AccessColEventReason");
        AccessEventsDoorLabel.Text = Localizer.T("Settings.AccessEventsDoorLabel");
        AccessEventsCardLabel.Text = Localizer.T("Settings.AccessEventsCardLabel");
        AccessEventsGrantedLabel.Text = Localizer.T("Settings.AccessEventsGrantedLabel");
        AccessEventsLimitLabel.Text = Localizer.T("Settings.AccessEventsLimitLabel");
        AccessEventsQueryButton.Content = Localizer.T("Settings.AccessEventsQuery");
        AccessEventsLiveCheck.Content = Localizer.T("Settings.AccessEventsLive");
        AccessEventsGrantedCombo.Items.Clear();
        AccessEventsGrantedCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessEventsGrantedAll") });
        AccessEventsGrantedCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessEventsGrantedYes") });
        AccessEventsGrantedCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessEventsGrantedNo") });
        AccessEventsGrantedCombo.SelectedIndex = 0;
        AccessBatchExtendDaysLabel.Text = Localizer.T("Settings.AccessBatchExtendDaysLabel");
        AccessBatchEnableCardsButton.Content = Localizer.T("Settings.AccessBatchEnable");
        AccessBatchDisableCardsButton.Content = Localizer.T("Settings.AccessBatchDisable");
        AccessBatchExtendCardsButton.Content = Localizer.T("Settings.AccessBatchExtend");
        AccessBatchDeleteCardsButton.Content = Localizer.T("Settings.AccessBatchDelete");
        AccessSubAttendanceButton.Content = Localizer.T("Settings.AccessSubAttendance");
        AccessAttendanceHeading.Text = Localizer.T("Settings.AccessAttendanceHeading");
        AccessAttendanceFromLabel.Text = Localizer.T("Settings.AccessAttendanceFromLabel");
        AccessAttendanceToLabel.Text = Localizer.T("Settings.AccessAttendanceToLabel");
        AccessAttendanceQueryButton.Content = Localizer.T("Settings.AccessAttendanceQuery");
        AccessAttendanceExportButton.Content = Localizer.T("Settings.AccessAttendanceExport");
        AccessColAttDate.Header = Localizer.T("Settings.AccessColAttDate");
        AccessColAttDayCard.Header = Localizer.T("Settings.AccessColCardNo");
        AccessColAttFirstIn.Header = Localizer.T("Settings.AccessColAttFirstIn");
        AccessColAttLastOut.Header = Localizer.T("Settings.AccessColAttLastOut");
        AccessColAttIn.Header = Localizer.T("Settings.AccessColAttIn");
        AccessColAttOut.Header = Localizer.T("Settings.AccessColAttOut");
        AccessColAttDenied.Header = Localizer.T("Settings.AccessColAttDenied");
        AccessColAttSpan.Header = Localizer.T("Settings.AccessColAttSpan");
        AccessColAttCard.Header = Localizer.T("Settings.AccessColCardNo");
        AccessColAttCardFirstIn.Header = Localizer.T("Settings.AccessColAttFirstIn");
        AccessColAttCardLastOut.Header = Localizer.T("Settings.AccessColAttLastOut");
        AccessColAttCardIn.Header = Localizer.T("Settings.AccessColAttIn");
        AccessColAttCardOut.Header = Localizer.T("Settings.AccessColAttOut");
        AccessColAttCardDenied.Header = Localizer.T("Settings.AccessColAttDenied");
        AccessColAttTotalSpan.Header = Localizer.T("Settings.AccessColAttTotalSpan");
        AccessColAttDays.Header = Localizer.T("Settings.AccessColAttDays");
        AccessOverviewTitle.Text = Localizer.T("Settings.AccessOverviewTitle");
        AccessOverviewRefreshButton.Content = Localizer.T("Settings.AccessRefresh");
        AccessSubStatsButton.Content = Localizer.T("Settings.AccessSubStats");
        AccessStatsHeading.Text = Localizer.T("Settings.AccessStatsHeading");
        AccessStatsBucketLabel.Text = Localizer.T("Settings.AccessStatsBucketLabel");
        AccessStatsQueryButton.Content = Localizer.T("Settings.AccessStatsQuery");
        AccessStatsBucketCombo.Items.Clear();
        AccessStatsBucketCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessStatsBucketDay") });
        AccessStatsBucketCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessStatsBucketHour") });
        AccessStatsBucketCombo.SelectedIndex = 0;
        AccessCardAllowDoorButton.Content = Localizer.T("Settings.AccessCardAllowDoor");
        AccessCardRevokeDoorButton.Content = Localizer.T("Settings.AccessCardRevokeDoor");
        AccessTimeHeading.Text = Localizer.T("Settings.AccessTimeHeading");
        AccessColGroupName.Header = Localizer.T("Settings.AccessColGroupName");
        AccessColGroupZones.Header = Localizer.T("Settings.AccessColGroupZones");
        AccessTimeGroupNameLabel.Text = Localizer.T("Settings.AccessTimeGroupNameLabel");
        AccessAddTimeGroupButton.Content = Localizer.T("Settings.AccessAddTimeGroup");
        AccessDeleteTimeGroupButton.Content = Localizer.T("Settings.AccessDeleteTimeGroup");
        AccessColZoneName.Header = Localizer.T("Settings.AccessColZoneName");
        AccessColZoneSegments.Header = Localizer.T("Settings.AccessColZoneSegments");
        AccessTimezoneNameLabel.Text = Localizer.T("Settings.AccessTimezoneNameLabel");
        AccessAddTimezoneButton.Content = Localizer.T("Settings.AccessAddTimezone");
        AccessDeleteTimezoneButton.Content = Localizer.T("Settings.AccessDeleteTimezone");
        AccessLinkZoneButton.Content = Localizer.T("Settings.AccessLinkZone");
        AccessColSegmentDays.Header = Localizer.T("Settings.AccessColSegmentDays");
        AccessColSegmentStart.Header = Localizer.T("Settings.AccessColSegmentStart");
        AccessColSegmentEnd.Header = Localizer.T("Settings.AccessColSegmentEnd");
        AccessSegmentDaysLabel.Text = Localizer.T("Settings.AccessSegmentDaysLabel");
        AccessSegmentStartLabel.Text = Localizer.T("Settings.AccessSegmentStartLabel");
        AccessSegmentEndLabel.Text = Localizer.T("Settings.AccessSegmentEndLabel");
        AccessAddSegmentButton.Content = Localizer.T("Settings.AccessAddSegment");
        AccessSegmentWorkdaysButton.Content = Localizer.T("Settings.AccessSegmentWorkdays");
        AccessSegmentWeekendButton.Content = Localizer.T("Settings.AccessSegmentWeekend");
        AccessSegmentEverydayButton.Content = Localizer.T("Settings.AccessSegmentEveryday");
        AccessSegmentCustomButton.Content = Localizer.T("Settings.AccessSegmentCustom");
        AccessReaderParamsHeading.Text = Localizer.T("Settings.ReaderParamsHeading");
        AccessReaderParamsHint.Text = Localizer.T("Settings.ReaderParamsHint");
        AccessReaderParamsSaveButton.Content = Localizer.T("Settings.ReaderParamsSave");
        AccessAdvancedHeading.Text = Localizer.T("Settings.AccessAdvancedHeading");
        AccessAdvancedHint.Text = Localizer.T("Settings.AccessAdvancedHint");
        AccessAdvancedDoorLabel.Text = Localizer.T("Settings.AccessAdvancedDoor");
        AccessAdvancedSaveButton.Content = Localizer.T("Settings.AccessAdvancedSave");
        AccessAdvancedKeypadLabel.Text = Localizer.T("Settings.AccessAdvancedKeypad");
        AccessAdvancedKeypadOffItem.Content = Localizer.T("Settings.AccessAdvancedLockOff");
        AccessAdvancedKeypadOnItem.Content = Localizer.T("Settings.AccessAdvancedLockOn");
        AccessAdvancedCustomMessageLabel.Text = Localizer.T("Settings.AccessAdvancedCustomMessage");
        AccessAdvancedMessageOriginalItem.Content = Localizer.T("Settings.AccessAdvancedMessageOriginal");
        AccessAdvancedMessageCustomItem.Content = Localizer.T("Settings.AccessAdvancedMessageCustom");
        AccessAdvancedAutoClearHoursLabel.Text = Localizer.T("Settings.AccessAdvancedAutoClearHours");
        AccessAdvancedAntiPassbackClearCheck.Content = Localizer.T("Settings.AccessAdvancedAntiPassbackClear");
        AccessAdvancedLcdShowEmpIdCheck.Content = Localizer.T("Settings.AccessAdvancedLcdShowEmpId");
        AccessAdvancedTimeSignalCheck.Content = Localizer.T("Settings.AccessAdvancedTimeSignal");
        AccessInquiryHeading.Text = Localizer.T("Settings.AccessInquiryHeading");
        AccessInquiryHint.Text = Localizer.T("Settings.AccessInquiryHint");
        AccessInquiryDepartmentLabel.Text = Localizer.T("Settings.AccessInquiryDepartment");
        AccessInquiryEmployeeLabel.Text = Localizer.T("Settings.AccessInquiryEmployee");
        AccessInquiryEmpIdLabel.Text = Localizer.T("Settings.AccessInquiryEmpId");
        AccessInquiryCardNoLabel.Text = Localizer.T("Settings.AccessInquiryCardNo");
        AccessInquiryFromLabel.Text = Localizer.T("Settings.AccessInquiryFrom");
        AccessInquiryToLabel.Text = Localizer.T("Settings.AccessInquiryTo");
        AccessInquiryDeviceLabel.Text = Localizer.T("Settings.AccessInquiryDevice");
        AccessInquiryGrantedLabel.Text = Localizer.T("Settings.AccessInquiryGranted");
        AccessInquiryGrantedAllItem.Content = Localizer.T("Settings.AccessInquiryAll");
        AccessInquiryGrantedYesItem.Content = Localizer.T("Settings.AccessInquiryGrantedYes");
        AccessInquiryGrantedNoItem.Content = Localizer.T("Settings.AccessInquiryGrantedNo");
        AccessInquiryDirectionLabel.Text = Localizer.T("Settings.AccessInquiryDirection");
        AccessInquiryDirectionAllItem.Content = Localizer.T("Settings.AccessInquiryAll");
        AccessInquiryLimitLabel.Text = Localizer.T("Settings.AccessInquiryLimit");
        AccessInquiryQueryButton.Content = Localizer.T("Settings.AccessInquiryQuery");
        AccessInquiryExportButton.Content = Localizer.T("Settings.AccessInquiryExport");
        AccessColEventInquiryTime.Header = Localizer.T("Settings.AccessInquiryColTime");
        AccessColEventInquiryCard.Header = Localizer.T("Settings.AccessInquiryColCard");
        AccessColEventInquiryDirection.Header = Localizer.T("Settings.AccessInquiryColDirection");
        AccessColEventInquiryResult.Header = Localizer.T("Settings.AccessInquiryColResult");
        AccessColEventInquiryReason.Header = Localizer.T("Settings.AccessInquiryColReason");
        AccessColEventInquiryDoor.Header = Localizer.T("Settings.AccessInquiryColDoor");
        AccessColEventInquiryDevice.Header = Localizer.T("Settings.AccessInquiryColDevice");
        AccessColEventInquiryEmpId.Header = Localizer.T("Settings.AccessInquiryColEmpId");
        AccessColEventInquiryEmployee.Header = Localizer.T("Settings.AccessInquiryColEmployee");
        AccessColEventInquiryDepartment.Header = Localizer.T("Settings.AccessInquiryColDepartment");
        AccessReportHeading.Text = Localizer.T("Settings.AccessReportHeading");
        AccessReportHint.Text = Localizer.T("Settings.AccessReportHint");
        AccessReportFromLabel.Text = Localizer.T("Settings.AccessReportFrom");
        AccessReportToLabel.Text = Localizer.T("Settings.AccessReportTo");
        AccessReportExportButton.Content = Localizer.T("Settings.AccessReportExport");
        AccessReportDailyButton.Content = Localizer.T("Settings.AccessReportDaily");
        AccessReportColTimeCheck.Content = Localizer.T("Settings.AccessReportColTime");
        AccessReportColCardCheck.Content = Localizer.T("Settings.AccessReportColCard");
        AccessReportColResultCheck.Content = Localizer.T("Settings.AccessReportColResult");
        AccessReportColReasonCheck.Content = Localizer.T("Settings.AccessReportColReason");
        AccessReportColDoorCheck.Content = Localizer.T("Settings.AccessReportColDoor");
        AccessReportColDeviceCheck.Content = Localizer.T("Settings.AccessReportColDevice");
        AccessReportColEmpIdCheck.Content = Localizer.T("Settings.AccessReportColEmpId");
        AccessReportColEmployeeCheck.Content = Localizer.T("Settings.AccessReportColEmployee");
        AccessReportColDepartmentCheck.Content = Localizer.T("Settings.AccessReportColDepartment");
        AccessBackupHeading.Text = Localizer.T("Settings.AccessBackupHeading");
        AccessBackupHint.Text = Localizer.T("Settings.AccessBackupHint");
        AccessBackupExportButton.Content = Localizer.T("Settings.AccessBackupExport");
        AccessBackupDryRunCheck.Content = Localizer.T("Settings.AccessBackupDryRun");
        AccessBackupImportButton.Content = Localizer.T("Settings.AccessBackupImport");
        AccessBackupModeLabel.Text = Localizer.T("Settings.AccessBackupMode");
        AccessBackupModeOverwriteItem.Content = Localizer.T("Settings.AccessBackupModeOverwrite");
        AccessBackupModeSkipItem.Content = Localizer.T("Settings.AccessBackupModeSkip");
        AccessBackupModeAddOnlyItem.Content = Localizer.T("Settings.AccessBackupModeAddOnly");
        AccessBackupRollbackButton.Content = Localizer.T("Settings.AccessBackupRollback");
        AccessAutoBackupHeading.Text = Localizer.T("Settings.AccessAutoBackupHeading");
        AccessAutoBackupHint.Text = Localizer.T("Settings.AccessAutoBackupHint");
        AccessAutoBackupEnabledCheck.Content = Localizer.T("Settings.AccessAutoBackupEnabled");
        AccessAutoBackupIntervalLabel.Text = Localizer.T("Settings.AccessAutoBackupInterval");
        AccessAutoBackupDailyLabel.Text = Localizer.T("Settings.AccessAutoBackupDaily");
        AccessAutoBackupKeepLabel.Text = Localizer.T("Settings.AccessAutoBackupKeep");
        AccessAutoBackupNotifyLabel.Text = Localizer.T("Settings.AccessAutoBackupNotify");
        AccessAutoBackupKeepDaysLabel.Text = Localizer.T("Settings.AccessAutoBackupKeepDays");
        AccessDiffFromLabel.Text = Localizer.T("Settings.AccessDiffFrom");
        AccessDiffToLabel.Text = Localizer.T("Settings.AccessDiffTo");
        AccessDiffRunButton.Content = Localizer.T("Settings.AccessDiffRun");
        AccessSnapshotDeleteButton.Content = Localizer.T("Settings.AccessSnapshotDelete");
        AccessCardFloorHeading.Text = Localizer.T("Settings.CardFloorHeading");
        AccessCardFloorHint.Text = Localizer.T("Settings.CardFloorHint");
        AccessCardFloorCardLabel.Text = Localizer.T("Settings.CardFloorCard");
        AccessCardFloorSaveButton.Content = Localizer.T("Settings.CardFloorSave");
        AccessCardFloorClearButton.Content = Localizer.T("Settings.CardFloorClear");
        AccessCardFloorGroupLabel.Text = Localizer.T("Settings.CardFloorGroup");
        AccessElevatorRelayHeading.Text = Localizer.T("Settings.ElevatorFloorMapHeading");
        AccessElevatorRelayHint.Text = Localizer.T("Settings.ElevatorFloorMapHint");
        AccessElevatorRelayGroupLabel.Text = Localizer.T("Settings.ElevatorFloorMapGroup");
        AccessElevatorRelayIdsLabel.Text = Localizer.T("Settings.ElevatorFloorMapIds");
        AccessElevatorRelaySaveButton.Content = Localizer.T("Settings.ElevatorFloorMapSave");
        AccessElevatorRelayClearButton.Content = Localizer.T("Settings.ElevatorFloorMapClear");
        AccessAnomalyHeading.Text = Localizer.T("Settings.AnomalyHeading");
        AccessAnomalyHint.Text = Localizer.T("Settings.AnomalyHint");
        AccessAnomalyDaysLabel.Text = Localizer.T("Settings.AnomalyDays");
        AccessAnomalyQueryButton.Content = Localizer.T("Settings.AnomalyQuery");
        AccessAnomalyExportButton.Content = Localizer.T("Settings.AnomalyExport");
        AccessAnomalyAutoCheck.Content = Localizer.T("Settings.AnomalyAutoEnabled");
        AccessAnomalyAutoIntervalLabel.Text = Localizer.T("Settings.AnomalyAutoInterval");
        AccessAnomalyAutoThresholdLabel.Text = Localizer.T("Settings.AnomalyAutoThreshold");
        AccessAnomalyAutoSaveButton.Content = Localizer.T("Settings.AnomalyAutoSave");
        AccessAnomalyAutoRunButton.Content = Localizer.T("Settings.AnomalyAutoRun");
        AccessDuressHeading.Text = Localizer.T("Settings.DuressHeading");
        AccessDuressHint.Text = Localizer.T("Settings.DuressHint");
        AccessDuressCardLabel.Text = Localizer.T("Settings.DuressCard");
        AccessDuressCodeLabel.Text = Localizer.T("Settings.DuressCode");
        AccessDuressSaveButton.Content = Localizer.T("Settings.DuressSave");
        AccessDuressClearButton.Content = Localizer.T("Settings.DuressClear");
        AccessVisitorHeading.Text = Localizer.T("Settings.VisitorHeading");
        AccessVisitorHint.Text = Localizer.T("Settings.VisitorHint");
        AccessVisitorNameLabel.Text = Localizer.T("Settings.VisitorName");
        AccessVisitorCompanyLabel.Text = Localizer.T("Settings.VisitorCompany");
        AccessVisitorHostLabel.Text = Localizer.T("Settings.VisitorHost");
        AccessVisitorCardLabel.Text = Localizer.T("Settings.VisitorCard");
        AccessVisitorHoursLabel.Text = Localizer.T("Settings.VisitorHours");
        AccessVisitorCreateCardCheck.Content = Localizer.T("Settings.VisitorCreateCard");
        AccessVisitorIssueButton.Content = Localizer.T("Settings.VisitorIssue");
        AccessVisitorCheckInButton.Content = Localizer.T("Settings.VisitorCheckIn");
        AccessVisitorCheckOutButton.Content = Localizer.T("Settings.VisitorCheckOut");
        AccessVisitorRevokeButton.Content = Localizer.T("Settings.VisitorRevoke");
        AccessVisitorDeleteButton.Content = Localizer.T("Settings.VisitorDelete");
        AccessVisitorExportButton.Content = Localizer.T("Settings.VisitorExport");
        AccessVisitorAutoCheck.Content = Localizer.T("Settings.VisitorAutoEnabled");
        AccessVisitorWarnHoursLabel.Text = Localizer.T("Settings.VisitorWarnHours");
        AccessVisitorAutoSaveButton.Content = Localizer.T("Settings.VisitorAutoSave");
        AccessVisitorAutoRunButton.Content = Localizer.T("Settings.VisitorAutoRun");
        AccessVisitorDoorsLabel.Text = Localizer.T("Settings.VisitorDoors");
        AccessVisitorRetainDaysLabel.Text = Localizer.T("Settings.VisitorRetainDays");
        AccessReservationHeading.Text = Localizer.T("Settings.ReservationHeading");
        AccessReservationHint.Text = Localizer.T("Settings.ReservationHint");
        AccessReservationNameLabel.Text = Localizer.T("Settings.VisitorName");
        AccessReservationCompanyLabel.Text = Localizer.T("Settings.VisitorCompany");
        AccessReservationHostLabel.Text = Localizer.T("Settings.VisitorHost");
        AccessReservationFromLabel.Text = Localizer.T("Settings.ReservationFrom");
        AccessReservationToLabel.Text = Localizer.T("Settings.ReservationTo");
        AccessReservationAddButton.Content = Localizer.T("Settings.ReservationAdd");
        AccessReservationConvertButton.Content = Localizer.T("Settings.ReservationConvert");
        AccessReservationCancelButton.Content = Localizer.T("Settings.ReservationCancel");
        AccessAutoBackupSaveButton.Content = Localizer.T("Settings.AccessAutoBackupSave");
        AccessAutoBackupRunButton.Content = Localizer.T("Settings.AccessAutoBackupRun");
        AccessDoorPinsHeading.Text = Localizer.T("Settings.DoorPinsHeading");
        AccessDoorPinsHint.Text = Localizer.T("Settings.DoorPinsHint");
        AccessDoorPinsSaveButton.Content = Localizer.T("Settings.DoorPinsSave");
        AccessDoorPinsClearButton.Content = Localizer.T("Settings.DoorPinsClear");
        AccessDoorPin1Label.Text = Localizer.T("Settings.DoorPin.Pin1");
        AccessDoorPin2Label.Text = Localizer.T("Settings.DoorPin.Pin2");
        AccessDoorPin3Label.Text = Localizer.T("Settings.DoorPin.Pin3");
        AccessDoorPin4Label.Text = Localizer.T("Settings.DoorPin.Pin4");
        AccessDoorPin5Label.Text = Localizer.T("Settings.DoorPin.Pin5");
        AccessDoorPin6Label.Text = Localizer.T("Settings.DoorPin.Pin6");
        AccessDoorPin7Label.Text = Localizer.T("Settings.DoorPin.Pin7");
        AccessDoorPin8Label.Text = Localizer.T("Settings.DoorPin.Pin8");
        AccessSwitchCardHeading.Text = Localizer.T("Settings.SwitchCardHeading");
        AccessSwitchCardHint.Text = Localizer.T("Settings.SwitchCardHint");
        AccessSwitchCardTimeLabel.Text = Localizer.T("Settings.SwitchCardTime");
        AccessSwitchCardModeLabel.Text = Localizer.T("Settings.SwitchCardMode");
        AccessSwitchCardEnabledCheck.Content = Localizer.T("Settings.SwitchCardEnabled");
        AccessSwitchCardHolidayCheck.Content = Localizer.T("Settings.SwitchCardHoliday");
        AccessSwitchCardSaveButton.Content = Localizer.T("Settings.SwitchCardSave");
        AccessSwitchCardDeleteButton.Content = Localizer.T("Settings.SwitchCardDelete");
        AccessColSwitchCardId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColSwitchCardTime.Header = Localizer.T("Settings.SwitchCardTime");
        AccessColSwitchCardMode.Header = Localizer.T("Settings.SwitchCardMode");
        AccessColSwitchCardWeekday.Header = Localizer.T("Settings.SwitchCardWeekday");
        AccessColSwitchCardEnabled.Header = Localizer.T("Settings.SwitchCardEnabled");
        AccessSwitchCardDay0Check.Content = Localizer.T("Settings.SwitchCardDay0");
        AccessSwitchCardDay1Check.Content = Localizer.T("Settings.SwitchCardDay1");
        AccessSwitchCardDay2Check.Content = Localizer.T("Settings.SwitchCardDay2");
        AccessSwitchCardDay3Check.Content = Localizer.T("Settings.SwitchCardDay3");
        AccessSwitchCardDay4Check.Content = Localizer.T("Settings.SwitchCardDay4");
        AccessSwitchCardDay5Check.Content = Localizer.T("Settings.SwitchCardDay5");
        AccessSwitchCardDay6Check.Content = Localizer.T("Settings.SwitchCardDay6");
        AccessEmployeeHeading.Text = Localizer.T("Settings.EmployeeHeading");
        AccessEmployeeHint.Text = Localizer.T("Settings.EmployeeHint");
        AccessDepartmentNameLabel.Text = Localizer.T("Settings.DepartmentName");
        AccessDepartmentAddButton.Content = Localizer.T("Settings.DepartmentAdd");
        AccessDepartmentDeleteButton.Content = Localizer.T("Settings.DepartmentDelete");
        AccessEmployeeCardNoLabel.Text = Localizer.T("Settings.EmployeeCardNo");
        AccessEmployeePasswordLabel.Text = Localizer.T("Settings.EmployeePassword");
        AccessEmployeeEmpIdLabel.Text = Localizer.T("Settings.EmployeeEmpId");
        AccessEmployeeNameLabel.Text = Localizer.T("Settings.EmployeeName");
        AccessEmployeeDepartmentLabel.Text = Localizer.T("Settings.EmployeeDepartment");
        AccessEmployeeTimeGroupLabel.Text = Localizer.T("Settings.EmployeeTimeGroup");
        AccessEmployeeIssueDateLabel.Text = Localizer.T("Settings.EmployeeIssueDate");
        AccessEmployeeEnableDateLabel.Text = Localizer.T("Settings.EmployeeEnableDate");
        AccessEmployeeDisableDateLabel.Text = Localizer.T("Settings.EmployeeDisableDate");
        AccessEmployeePhotoLabel.Text = Localizer.T("Settings.EmployeePhoto");
        AccessEmployeeEsdLabel.Text = Localizer.T("Settings.EmployeeEsd");
        AccessEmployeeSaveButton.Content = Localizer.T("Settings.EmployeeSave");
        AccessEmployeeDeleteButton.Content = Localizer.T("Settings.EmployeeDelete");
        AccessColDepartmentId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColDepartmentName.Header = Localizer.T("Settings.DepartmentName");
        AccessColEmployeeId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColEmployeeCardNo.Header = Localizer.T("Settings.EmployeeCardNo");
        AccessColEmployeeEmpId.Header = Localizer.T("Settings.EmployeeEmpId");
        AccessColEmployeeName.Header = Localizer.T("Settings.EmployeeName");
        AccessColEmployeeDepartment.Header = Localizer.T("Settings.EmployeeDepartment");
        AccessColEmployeeIssue.Header = Localizer.T("Settings.EmployeeIssueDate");
        AccessColEmployeeEnable.Header = Localizer.T("Settings.EmployeeEnableDate");
        AccessColEmployeeDisable.Header = Localizer.T("Settings.EmployeeDisableDate");
        AccessColEmployeeTimeGroup.Header = Localizer.T("Settings.EmployeeTimeGroup");
        AccessColEmployeePhoto.Header = Localizer.T("Settings.EmployeePhoto");
        AccessColEmployeeEsd.Header = Localizer.T("Settings.EmployeeEsd");
        AccessAlarmTzHeading.Text = Localizer.T("Settings.AlarmTzHeading");
        AccessAlarmTzHint.Text = Localizer.T("Settings.AlarmTzHint");
        AccessAlarmTzNoLabel.Text = Localizer.T("Settings.AlarmTzNo");
        AccessAlarmTzData1Label.Text = Localizer.T("Settings.AlarmTzData1");
        AccessAlarmTzData2Label.Text = Localizer.T("Settings.AlarmTzData2");
        AccessAlarmTzDurationLabel.Text = Localizer.T("Settings.AlarmTzDuration");
        AccessAlarmTzSaveButton.Content = Localizer.T("Settings.AlarmTzSave");
        AccessAlarmTzDeleteButton.Content = Localizer.T("Settings.AlarmTzDelete");
        AccessColAlarmTzId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColAlarmTzNo.Header = Localizer.T("Settings.AlarmTzNo");
        AccessColAlarmTzData1.Header = Localizer.T("Settings.AlarmTzData1");
        AccessColAlarmTzData2.Header = Localizer.T("Settings.AlarmTzData2");
        AccessColAlarmTzDuration.Header = Localizer.T("Settings.AlarmTzDuration");
        AccessElevatorHeading.Text = Localizer.T("Settings.ElevatorHeading");
        AccessElevatorHint.Text = Localizer.T("Settings.ElevatorHint");
        AccessElevatorNoLabel.Text = Localizer.T("Settings.ElevatorNo");
        AccessElevatorNameLabel.Text = Localizer.T("Settings.ElevatorName");
        AccessElevatorAccessLabel.Text = Localizer.T("Settings.ElevatorAccess");
        AccessElevatorUploadCodeLabel.Text = Localizer.T("Settings.ElevatorUploadCode");
        AccessElevatorSaveButton.Content = Localizer.T("Settings.ElevatorSave");
        AccessElevatorDeleteButton.Content = Localizer.T("Settings.ElevatorDelete");
        AccessColElevatorId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColElevatorNo.Header = Localizer.T("Settings.ElevatorNo");
        AccessColElevatorName.Header = Localizer.T("Settings.ElevatorName");
        AccessColElevatorAccess.Header = Localizer.T("Settings.ElevatorAccess");
        AccessColElevatorUploadCode.Header = Localizer.T("Settings.ElevatorUploadCode");
        AccessFloorRelayIdLabel.Text = Localizer.T("Settings.ElevatorRelayId");
        AccessFloorRelayNameLabel.Text = Localizer.T("Settings.ElevatorRelayName");
        AccessFloorRelaySaveButton.Content = Localizer.T("Settings.ElevatorFloorMapSave");
        AccessDoorElevatorDoorLabel.Text = Localizer.T("Settings.ElevatorDoor");
        AccessDoorElevatorElevatorLabel.Text = Localizer.T("Settings.ElevatorElevator");
        AccessDoorElevatorBindButton.Content = Localizer.T("Settings.ElevatorBind");
        AccessAutoClassHeading.Text = Localizer.T("Settings.AutoClassHeading");
        AccessAutoClassHint.Text = Localizer.T("Settings.AutoClassHint");
        AccessAutoClassCodeLabel.Text = Localizer.T("Settings.AutoClassCode");
        AccessAutoClassStartLabel.Text = Localizer.T("Settings.AutoClassStart");
        AccessAutoClassEndLabel.Text = Localizer.T("Settings.AutoClassEnd");
        AccessAutoClassEnabledCheck.Content = Localizer.T("Settings.SwitchCardEnabled");
        AccessAutoClassSaveButton.Content = Localizer.T("Settings.AutoClassSave");
        AccessAutoClassDeleteButton.Content = Localizer.T("Settings.AutoClassDelete");
        AccessColAutoClassId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColAutoClassCode.Header = Localizer.T("Settings.AutoClassCode");
        AccessColAutoClassStart.Header = Localizer.T("Settings.AutoClassStart");
        AccessColAutoClassEnd.Header = Localizer.T("Settings.AutoClassEnd");
        AccessColAutoClassWeekday.Header = Localizer.T("Settings.SwitchCardWeekday");
        AccessColAutoClassEnabled.Header = Localizer.T("Settings.SwitchCardEnabled");
        AccessColAutoClassLine.Header = Localizer.T("Settings.AutoClassLine");
        AccessAutoClassDay0Check.Content = Localizer.T("Settings.SwitchCardDay0");
        AccessAutoClassDay1Check.Content = Localizer.T("Settings.SwitchCardDay1");
        AccessAutoClassDay2Check.Content = Localizer.T("Settings.SwitchCardDay2");
        AccessAutoClassDay3Check.Content = Localizer.T("Settings.SwitchCardDay3");
        AccessAutoClassDay4Check.Content = Localizer.T("Settings.SwitchCardDay4");
        AccessAutoClassDay5Check.Content = Localizer.T("Settings.SwitchCardDay5");
        AccessAutoClassDay6Check.Content = Localizer.T("Settings.SwitchCardDay6");
        AccessPersonDoorHeading.Text = Localizer.T("Settings.PersonDoorHeading");
        AccessPersonDoorHint.Text = Localizer.T("Settings.PersonDoorHint");
        AccessPersonDoorCardNoLabel.Text = Localizer.T("Settings.PersonDoorCardNo");
        AccessPersonDoorDoorNoLabel.Text = Localizer.T("Settings.PersonDoorDoorNo");
        AccessPersonDoorModeLabel.Text = Localizer.T("Settings.PersonDoorMode");
        AccessPersonDoorSaveButton.Content = Localizer.T("Settings.PersonDoorSave");
        AccessPersonDoorDeleteButton.Content = Localizer.T("Settings.PersonDoorDelete");
        AccessPersonDoorClearAllButton.Content = Localizer.T("Settings.PersonDoorClearAll");
        AccessColPersonDoorId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColPersonDoorCardNo.Header = Localizer.T("Settings.PersonDoorCardNo");
        AccessColPersonDoorDoorNo.Header = Localizer.T("Settings.PersonDoorDoorNo");
        AccessColPersonDoorMode.Header = Localizer.T("Settings.PersonDoorMode");
        AccessBlockCardHeading.Text = Localizer.T("Settings.BlockCardHeading");
        AccessBlockCardHint.Text = Localizer.T("Settings.BlockCardHint");
        AccessBlockCardStartLabel.Text = Localizer.T("Settings.BlockCardStart");
        AccessBlockCardEndLabel.Text = Localizer.T("Settings.BlockCardEnd");
        AccessBlockCardEnabledCheck.Content = Localizer.T("Settings.SwitchCardEnabled");
        AccessBlockCardSaveButton.Content = Localizer.T("Settings.BlockCardSave");
        AccessBlockCardDeleteButton.Content = Localizer.T("Settings.BlockCardDelete");
        AccessColBlockCardId.Header = Localizer.T("Settings.SwitchCardColId");
        AccessColBlockCardStart.Header = Localizer.T("Settings.BlockCardStart");
        AccessColBlockCardEnd.Header = Localizer.T("Settings.BlockCardEnd");
        AccessColBlockCardCount.Header = Localizer.T("Settings.BlockCardCount");
        AccessColBlockCardEnabled.Header = Localizer.T("Settings.SwitchCardEnabled");
        AccessReaderInquiryHeading.Text = Localizer.T("Settings.InquiryHeading");
        AccessReaderInquiryHint.Text = Localizer.T("Settings.InquiryHint");
        AccessReaderInquiryDeviceLabel.Text = Localizer.T("Settings.InquiryDevice");
        AccessReaderInquiryTimeGroupLabel.Text = Localizer.T("Settings.InquiryTimeGroup");
        AccessReaderInquiryCardLabel.Text = Localizer.T("Settings.InquiryCardNo");
        AccessReaderInquiryQueryButton.Content = Localizer.T("Settings.InquiryQuery");
        AccessColInquiryCardNo.Header = Localizer.T("Settings.InquiryCardNo");
        AccessColInquiryName.Header = Localizer.T("Settings.EmployeeName");
        AccessColInquiryEmpId.Header = Localizer.T("Settings.EmployeeEmpId");
        AccessColInquiryDepartment.Header = Localizer.T("Settings.EmployeeDepartment");
        AccessColInquiryMode.Header = Localizer.T("Settings.PersonDoorMode");
        AccessColInquiryDoor.Header = Localizer.T("Settings.InquiryDoor");
        AccessColInquiryDevice.Header = Localizer.T("Settings.InquiryDevice");
        foreach (var item in AccessSwitchCardModeCombo.Items)
        {
            if (item is ComboBoxItem { Tag: string tag } comboItem)
            {
                comboItem.Content = SwitchCardModeLabel(tag);
            }
        }
        AccessReaderParamOpenSecCodeLabel.Text = Localizer.T("Settings.ReaderParam.OpenSecCode");
        AccessReaderParamRepeatCardTimeLabel.Text = Localizer.T("Settings.ReaderParam.RepeatCardTime");
        AccessReaderParamTrialErrorLabel.Text = Localizer.T("Settings.ReaderParam.TrialError");
        AccessReaderParamAntiCollisionLabel.Text = Localizer.T("Settings.ReaderParam.AntiCollision");
        AccessReaderParamWatchSecondsLabel.Text = Localizer.T("Settings.ReaderParam.WatchSeconds");
        AccessReaderParamCardDigitsLabel.Text = Localizer.T("Settings.ReaderParam.CardDigits");
        AccessReaderParamChannelLabel.Text = Localizer.T("Settings.ReaderParam.Channel");
        AccessReaderParamUploadTimeoutMsLabel.Text = Localizer.T("Settings.ReaderParam.UploadTimeoutMs");
        AccessReaderParamRevTimeoutMsLabel.Text = Localizer.T("Settings.ReaderParam.RevTimeoutMs");
        AccessReaderParamAutoClearHoursLabel.Text = Localizer.T("Settings.ReaderParam.AutoClearHours");
        AccessReaderParamCardFormatLabel.Text = Localizer.T("Settings.ReaderParam.CardFormat");
        AccessReaderParamCardSwitchTimezoneLabel.Text = Localizer.T("Settings.ReaderParam.CardSwitchTimezone");
        AccessReaderParamIpPhoneLabel.Text = Localizer.T("Settings.ReaderParam.IpPhone");
        AccessReaderParamIpAddressLabel.Text = Localizer.T("Settings.ReaderParam.IpAddress");
        AccessReaderParamOpCardLabel.Text = Localizer.T("Settings.ReaderParam.OpCard");
        AccessReaderParamPollingLabel.Text = Localizer.T("Settings.ReaderParam.Polling");
        AccessReaderParamConnectModeLabel.Text = Localizer.T("Settings.ReaderParam.ConnectMode");
        AccessReaderParamReaderTypeLabel.Text = Localizer.T("Settings.ReaderParam.ReaderType");
        AccessReaderParamWatchCheck.Content = Localizer.T("Settings.ReaderParam.Watch");
        AccessReaderParamSafetyCheck.Content = Localizer.T("Settings.ReaderParam.Safety");
        AccessReaderParamSupport24GCheck.Content = Localizer.T("Settings.ReaderParam.Support24G");
        AccessReaderParamPersonModeCheck.Content = Localizer.T("Settings.ReaderParam.PersonMode");
        AccessReaderParamDuressPersonCheck.Content = Localizer.T("Settings.ReaderParam.DuressPerson");
        AccessReaderParamDuressDoorCheck.Content = Localizer.T("Settings.ReaderParam.DuressDoor");
        AccessReaderParamNoAutoClear8700Check.Content = Localizer.T("Settings.ReaderParam.NoAutoClear8700");
        AccessReaderParamErrorSaveCheck.Content = Localizer.T("Settings.ReaderParam.ErrorSave");
        AccessReaderParamAutoTimeSignalCheck.Content = Localizer.T("Settings.ReaderParam.AutoTimeSignal");
        AccessReaderParamSavePushButtonCheck.Content = Localizer.T("Settings.ReaderParam.SavePushButton");
        AccessReaderParamShowNameCheck.Content = Localizer.T("Settings.ReaderParam.ShowName");
        AccessReaderParamMultiControllerCheck.Content = Localizer.T("Settings.ReaderParam.MultiController");
        AccessReaderParamKeypadLockCheck.Content = Localizer.T("Settings.ReaderParam.KeypadLock");
        AccessReaderParamCustomMessageCheck.Content = Localizer.T("Settings.ReaderParam.CustomMessage");
        AccessReaderParamAntiPassbackClearCheck.Content = Localizer.T("Settings.ReaderParam.AntiPassbackClear");
        AccessReaderParamLcdShowEmpIdCheck.Content = Localizer.T("Settings.ReaderParam.LcdShowEmpId");
        AccessReaderParamAdvancedTimeSignalCheck.Content = Localizer.T("Settings.ReaderParam.AdvancedTimeSignal");

        AccessHolidayHeading.Text = Localizer.T("Settings.AccessHolidayHeading");
        AccessColHolidayDay.Header = Localizer.T("Settings.AccessColHolidayDay");
        AccessHolidayLabel.Text = Localizer.T("Settings.AccessHolidayLabel");
        AccessAddHolidayButton.Content = Localizer.T("Settings.AccessAddHoliday");
        AccessDeleteHolidayButton.Content = Localizer.T("Settings.AccessDeleteHoliday");
        NavMap.Content = Localizer.T("Settings.NavMap");
        NavUsers.Content = Localizer.T("Settings.NavUsers");
        NavBackup.Content = Localizer.T("Settings.NavBackup");
        NavSystem.Content = Localizer.T("Settings.SystemTitle");

        // 一般
        SystemTitle.Text = Localizer.T("Settings.SystemTitle");
        GeneralTitle.Text = Localizer.T("Settings.GeneralTitle");
        GeneralInfoSectionTitle.Text = Localizer.T("Settings.GeneralInfoSection");
        GeneralLocaleSectionTitle.Text = Localizer.T("Settings.GeneralLocaleSection");
        GeneralDecodeSectionTitle.Text = Localizer.T("Settings.GeneralDecodeSection");
        GeneralExportSectionTitle.Text = Localizer.T("Settings.ExportPreferencesSection");
        ExportCommentHeaderCheck.Content = Localizer.T("Settings.ExportCommentHeaderLabel");
        ExportFilenameTimestampCheck.Content = Localizer.T("Settings.ExportFilenameTimestampLabel");
        ApplyExportPreferencesButton.Content = Localizer.T("Settings.Apply");
        ApplyExportPreferencesButton.ToolTip = Localizer.T("Settings.ApplyExportPreferencesTip");
        ExportPreferencesHintText.Text = Localizer.T("Settings.ExportPreferencesHint");
        GeneralShareSectionTitle.Text = Localizer.T("Settings.GeneralShareSection");
        OskRowLabel.Text = Localizer.T("Settings.OskRowLabel");
        VersionLabel.Text = Localizer.T("Settings.VersionLabel");
        DataRootLabel.Text = Localizer.T("Settings.DataRootLabel");
        RecordingsRootLabel.Text = Localizer.T("Settings.RecordingsRootLabel");
        SnapshotsRootLabel.Text = Localizer.T("Settings.SnapshotsRootLabel");
        DataRootHintText.Text = Localizer.T("Settings.DataRootHint");
        ShareIntroText.Text = Localizer.T("Settings.ShareIntroText");
        ShareEnabledBox.Content = Localizer.T("Settings.ShareEnabled");
        SharePortLabel.Text = Localizer.T("Settings.SharePortLabel");
        ShareBaseUrlLabel.Text = Localizer.T("Settings.ShareBaseUrlLabel");
        ShareBaseUrlHint.Text = Localizer.T("Settings.ShareBaseUrlHint");
        ShareApplyButton.Content = Localizer.T("Settings.Apply");
        ShareApplyButton.ToolTip = Localizer.T("Settings.ShareApplyTip");
        OskToggleCheck.Content = Localizer.T("Settings.OskToggle");
        OskToggleCheck.ToolTip = Localizer.T("Settings.OskToggleTip");
        LangLabel.Text = Localizer.T("Settings.Language");
        LangHintText.Text = Localizer.T("Settings.LangHint");
        ((ComboBoxItem)LangCombo.Items[0]).Content = Localizer.T("Settings.LangZhHant");
        ((ComboBoxItem)LangCombo.Items[1]).Content = Localizer.T("Settings.LangZhHans");
        ((ComboBoxItem)LangCombo.Items[2]).Content = Localizer.T("Settings.LangEn");
        HwAccelLabel.Text = Localizer.T("Settings.HwAccel");
        HwAccelHintText.Text = Localizer.T("Settings.HwAccelHint");
        LiveMaxWidthLabel.Text = Localizer.T("Settings.LiveMaxWidth");
        LiveMaxWidthHintText.Text = Localizer.T("Settings.LiveMaxWidthHint");
        LiveMaxFpsLabel.Text = Localizer.T("Settings.LiveMaxFps");
        LiveMaxFpsHintText.Text = Localizer.T("Settings.LiveMaxFpsHint");
        LiveMaxDelayLabel.Text = Localizer.T("Settings.LiveMaxDelay");
        LiveMaxDelayHintText.Text = Localizer.T("Settings.LiveMaxDelayHint");
        WallWallpaperLabel.Text = Localizer.T("Settings.WallWallpaper");
        WallWallpaperHintText.Text = Localizer.T("Settings.WallWallpaperHint");
        WallWallpaperBrowseButton.Content = Localizer.T("Settings.WallWallpaperBrowse");
        WallWallpaperClearButton.Content = Localizer.T("Settings.WallWallpaperClear");
        RemotePlaybackSectionTitle.Text = Localizer.T("Settings.RemotePlaybackTitle");
        RemotePlaybackEnabledBox.Content = Localizer.T("Settings.RemotePlaybackEnabled");
        RemotePlaybackBaseUrlLabel.Text = Localizer.T("Settings.RemotePlaybackBaseUrl");
        RemotePlaybackApiKeyLabel.Text = Localizer.T("Settings.RemotePlaybackApiKey");
        RemotePlaybackHintText.Text = Localizer.T("Settings.RemotePlaybackHint");
        PlaybackStepSectionTitle.Text = Localizer.T("Settings.PlaybackStepTitle");
        PlaybackStepLabel.Text = Localizer.T("Settings.PlaybackStep");
        PlaybackStepHintText.Text = Localizer.T("Settings.PlaybackStepHint");

        // 網路
        WebSectionTitle.Text = Localizer.T("Settings.WebSectionTitle");
        WebIntroText.Text = Localizer.T("Settings.WebIntroText");
        WebEnabledBox.Content = Localizer.T("Settings.WebEnabled");
        WebPortLabel.Text = Localizer.T("Settings.WebPortLabel");
        WebAllowNoKeyBox.Content = Localizer.T("Settings.WebAllowNoKey");
        if (FindName("WebAllowNoKeyHintText") is System.Windows.Controls.TextBlock wanh) wanh.Text = Localizer.T("Settings.WebAllowNoKeyHint");
        WebAllowLanBox.Content = Localizer.T("Settings.WebAllowLan");
        WebAllowLanHintText.Text = Localizer.T("Settings.WebAllowLanHint");
        ShowLanDenial(WebBindPolicy.Resolve(
            WebAllowLanBox.IsChecked == true,
            _settings.Get(WebHost.AllowNoKeyKey)));
        WebApplyButton.Content = Localizer.T("Settings.Apply");
        WebApplyButton.ToolTip = Localizer.T("Settings.WebApplyTip");
        QctekSectionTitle.Text = Localizer.T("Settings.QctekSectionTitle");
        QctekIntroText.Text = Localizer.T("Settings.QctekIntroText");
        QctekEnabledBox.Content = Localizer.T("Settings.QctekEnabled");
        QctekPortLabel.Text = Localizer.T("Settings.QctekPortLabel");
        QctekApplyButton.Content = Localizer.T("Settings.Apply");
        QctekApplyButton.ToolTip = Localizer.T("Settings.QctekApplyTip");



        NtpSectionTitle.Text = Localizer.T("Settings.NtpSectionTitle");
        NtpIntroText.Text = Localizer.T("Settings.NtpIntroText");
        NtpEnabledBox.Content = Localizer.T("Settings.NtpEnabled");
        NtpUpstreamLabel.Text = Localizer.T("Settings.NtpServerLabel");
        NtpApplyButton.Content = Localizer.T("Settings.Apply");
        NtpApplyButton.ToolTip = Localizer.T("Settings.NtpApplyTip");
        NtpSyncButton.Content = Localizer.T("Settings.NtpSyncNow");
        NtpSyncButton.ToolTip = Localizer.T("Settings.NtpSyncTip");

        // Windows 服務（背景錄影，2-2）
        AgentServiceTitle.Text = Localizer.T("Settings.AgentServiceTitle");
        AgentServiceIntro.Text = Localizer.T("Settings.AgentServiceIntro");
        AgentServiceInstallButton.Content = Localizer.T("Settings.AgentServiceInstall");
        AgentServiceUninstallButton.Content = Localizer.T("Settings.AgentServiceUninstall");
        AgentServiceStartButton.Content = Localizer.T("Settings.AgentServiceStart");
        AgentServiceStopButton.Content = Localizer.T("Settings.AgentServiceStop");
        AgentServiceRefreshButton.Content = Localizer.T("Settings.AgentServiceRefresh");
        AgentServiceInstallButton.ToolTip = Localizer.T("Settings.AgentServiceNeedAdmin");
        AgentServiceUninstallButton.ToolTip = Localizer.T("Settings.AgentServiceNeedAdmin");


        // 儲存
        StorageTitle.Text = Localizer.T("Settings.StorageTitle");
        RecordingsDiskLabel.Text = Localizer.T("Settings.RecordingsDiskLabel");
        RecordingsDiskPickLabel.Text = Localizer.T("Settings.RecordingsDiskPickLabel");
        CapacitySectionTitle.Text = Localizer.T("Settings.SectionCapacityTitle");
        RetentionSectionTitle.Text = Localizer.T("Settings.SectionRetentionTitle");
        UsageSectionTitle.Text = Localizer.T("Settings.SectionUsageTitle");
        ImportSectionTitle.Text = Localizer.T("Settings.SectionImportTitle");
        HourlyMergeLabel.Text = Localizer.T("Settings.HourlyMergeRowLabel");
        RemainingRecordLabel.Text = Localizer.T("Settings.RemainingRecordLabel");
        PlanRaidLabel.Text = Localizer.T("Settings.PlanRaidLabel");
        ApplyRecordingsDiskButton.Content = Localizer.T("Settings.Apply");
        ApplyRecordingsDiskButton.ToolTip = Localizer.T("Settings.RecordingsDiskApplyTip");
        AddRecordingsDiskButton.Content = Localizer.T("Settings.AddDisk");
        AddRecordingsDiskButton.ToolTip = Localizer.T("Settings.AddDiskTip");
        SetPrimaryRecordingsDiskButton.Content = Localizer.T("Settings.SetPrimaryDisk");
        SetPrimaryRecordingsDiskButton.ToolTip = Localizer.T("Settings.SetPrimaryDiskTip");
        RemoveRecordingsDiskButton.Content = Localizer.T("Settings.RemoveDisk");
        RemoveRecordingsDiskButton.ToolTip = Localizer.T("Settings.RemoveDiskTip");
        RecordingsDiskHintText.Text = Localizer.T("Settings.RecordingsDiskHint");
        RefreshRecordingsDiskList();
        BandwidthBudgetLabel.Text = Localizer.T("Settings.BandwidthBudgetLabel");
        ApplyBandwidthBudgetButton.Content = Localizer.T("Settings.Apply");
        ApplyBandwidthBudgetButton.ToolTip = Localizer.T("Settings.ApplyBandwidthBudgetTip");
        BandwidthBudgetHintText.Text = Localizer.T("Settings.BandwidthBudgetHint");
        SegmentSecondsLabel.Text = Localizer.T("Settings.SegmentSecondsLabel");
        ApplySegmentSecondsButton.Content = Localizer.T("Settings.Apply");
        ApplySegmentSecondsButton.ToolTip = Localizer.T("Settings.ApplySegmentSecondsTip");
        SegmentSecondsHintText.Text = Localizer.T("Settings.SegmentSecondsHint");
        HourlyMergeCheckBox.Content = Localizer.T("Settings.HourlyMergeLabel");
        HourlyMergeCheckBox.ToolTip = Localizer.T("Settings.HourlyMergeLabel");
        HourlyMergeHintText.Text = Localizer.T("Settings.HourlyMergeHint");
        ReserveLabel.Text = Localizer.T("Settings.ReserveLabel");
        ApplyReserveButton.Content = Localizer.T("Settings.Apply");
        ApplyReserveButton.ToolTip = Localizer.T("Settings.ApplyReserveTip");
        UsageLabel.Text = Localizer.T("Settings.UsageLabel");
        PlanHeading.Text = Localizer.T("Settings.PlanHeading");
        PlanChannelsLabel.Text = Localizer.T("Settings.PlanChannelsLabel");
        PlanMbpsLabel.Text = Localizer.T("Settings.PlanMbpsLabel");
        PlanDaysLabel.Text = Localizer.T("Settings.PlanDaysLabel");
        PlanDiskSizeLabel.Text = Localizer.T("Settings.PlanDiskSizeLabel");
        PlanExistingDisksLabel.Text = Localizer.T("Settings.PlanExistingDisksLabel");
        PlanComputeButton.Content = Localizer.T("Settings.PlanCompute");
        PlanComputeButton.ToolTip = Localizer.T("Settings.PlanComputeTip");
        PlanRaidCombo.ItemsSource = new[]
        {
            Localizer.T("Settings.PlanRaidNone"),
            Localizer.T("Settings.PlanRaidMirror"),
            Localizer.T("Settings.PlanRaid5"),
            Localizer.T("Settings.PlanRaid6"),
        };
        if (PlanRaidCombo.SelectedIndex < 0)
        {
            PlanRaidCombo.SelectedIndex = 0;
        }

        SnapshotDaysLabel.Text = Localizer.T("Settings.SnapshotDaysLabel");
        ApplySnapshotDaysButton.Content = Localizer.T("Settings.Apply");
        ApplySnapshotDaysButton.ToolTip = Localizer.T("Settings.ApplySnapshotDaysTip");
        AlarmRetentionDaysLabel.Text = Localizer.T("Settings.AlarmRetentionDaysLabel");
        ApplyAlarmRetentionDaysButton.Content = Localizer.T("Settings.Apply");
        ApplyAlarmRetentionDaysButton.ToolTip = Localizer.T("Settings.ApplyAlarmRetentionDaysTip");
        AlarmRetentionDaysHintText.Text = Localizer.T("Settings.AlarmRetentionDaysHint");
        AuditRetentionDaysLabel.Text = Localizer.T("Settings.AuditRetentionDaysLabel");
        ApplyAuditRetentionDaysButton.Content = Localizer.T("Settings.Apply");
        ApplyAuditRetentionDaysButton.ToolTip = Localizer.T("Settings.ApplyAuditRetentionDaysTip");
        AuditRetentionDaysHintText.Text = Localizer.T("Settings.AuditRetentionDaysHint");
        AccessRetentionDaysLabel.Text = Localizer.T("Settings.AccessRetentionDaysLabel");
        ApplyAccessRetentionDaysButton.Content = Localizer.T("Settings.Apply");
        ApplyAccessRetentionDaysButton.ToolTip = Localizer.T("Settings.ApplyAccessRetentionDaysTip");
        AccessRetentionDaysHintText.Text = Localizer.T("Settings.AccessRetentionDaysHint");
        CleanupButton.Content = Localizer.T("Settings.Cleanup");
        CleanupButton.ToolTip = Localizer.T("Settings.CleanupTip");
        ImportRecordingsHintText.Text = Localizer.T("Settings.ImportRecordingsHint");
        ImportRecordingsButton.Content = Localizer.T("Settings.ImportRecordings");
        ImportRecordingsButton.ToolTip = Localizer.T("Settings.ImportRecordingsTip");

        // 裝置與頻道
        DevicesTitle.Text = Localizer.T("Settings.DevicesTitle");
        DevicesDesc.Text = Localizer.T("Settings.DevicesDesc");
        DeviceEntriesSectionTitle.Text = Localizer.T("Settings.DeviceEntriesSectionTitle");
        DeviceCountsSectionTitle.Text = Localizer.T("Settings.DeviceCountsSectionTitle");
        // 列標籤是視窗名稱、說明是那顆按鈕會開什麼；按鈕本身只寫「開啟」，
        // 三列排在一起才不會是三個一模一樣的字。
        OpenCameraManagerLabel.Text = Localizer.T("Settings.OpenCameras");
        OpenCameraManagerDesc.Text = Localizer.T("Settings.OpenCameraDesc");
        OpenCameraManagerButton.Content = Localizer.T("Settings.OpenEntry");
        OpenCameraManagerButton.ToolTip = Localizer.T("Settings.OpenCameraTip");
        OpenChannelManagerLabel.Text = Localizer.T("Settings.OpenChannels");
        OpenChannelManagerDesc.Text = Localizer.T("Settings.OpenChannelDesc");
        OpenChannelManagerButton.Content = Localizer.T("Settings.OpenEntry");
        OpenChannelManagerButton.ToolTip = Localizer.T("Settings.OpenChannelTip");
        OpenMonitorGroupsLabel.Text = Localizer.T("Settings.OpenMonitorGroups");
        OpenMonitorGroupsDesc.Text = Localizer.T("Settings.OpenMonitorGroupsDesc");
        OpenMonitorGroupsButton.Content = Localizer.T("Settings.OpenEntry");
        OpenMonitorGroupsButton.ToolTip = Localizer.T("Settings.OpenMonitorGroupsTip");

        // 授權
        LicenseTitle.Text = Localizer.T("Settings.LicenseTitle");
        LicenseStatusLabel.Text = Localizer.T("Settings.LicenseStatusLabel");
        LicenseStatusSectionTitle.Text = Localizer.T("Settings.LicenseStatusSectionTitle");
        LicenseSeatsLabel.Text = Localizer.T("Settings.LicenseSeatsLabel");
        LicenseMachineLabel.Text = Localizer.T("Settings.LicenseMachineLabel");
        LicenseApplySectionTitle.Text = Localizer.T("Settings.LicenseApplySectionTitle");
        LicenseStep1.Text = Localizer.T("Settings.LicenseStep1");
        CopyMachineButton.Content = Localizer.T("Settings.CopyMachine");
        CopyMachineButton.ToolTip = Localizer.T("Settings.CopyMachineTip");
        LicenseFeaturesLabel.Text = Localizer.T("Settings.LicenseFeaturesLabel");
        LicenseStep2.Text = Localizer.T("Settings.LicenseStep2");
        LicenseStep3.Text = Localizer.T("Settings.LicenseStep3");
        ApplyLicenseButton.Content = Localizer.T("Settings.ApplyLicense");
        ApplyLicenseButton.ToolTip = Localizer.T("Settings.ApplyLicenseTip");

        // 功能
        LaunchTitle.Text = Localizer.T("Settings.LaunchTitle");
        LaunchDesc.Text = Localizer.T("Settings.LaunchDesc");
        QuickLaunchSectionTitle.Text = Localizer.T("Settings.SectionQuickLaunch");
        LaunchPlaybackButton.Content = Localizer.T("Settings.LaunchPlayback");
        LaunchPlaybackButton.ToolTip = Localizer.T("Settings.LaunchPlaybackTip");
        LaunchEventsButton.Content = Localizer.T("Settings.LaunchEvents");
        LaunchEventsButton.ToolTip = Localizer.T("Settings.LaunchEventsTip");
        LaunchScheduleButton.Content = Localizer.T("Settings.LaunchSchedule");
        LaunchScheduleButton.ToolTip = Localizer.T("Settings.LaunchScheduleTip");
        LaunchDetectionButton.Content = Localizer.T("Settings.LaunchDetection");
        LaunchDetectionButton.ToolTip = Localizer.T("Settings.LaunchDetectionTip");

        // 監看牆顯示（原監控中心頂欄的顯示開關，內容文字沿用既有的 Main.* 鍵）
        WallDisplayHeading.Text = Localizer.T("Settings.WallDisplayHeading");
        WallDisplayDesc.Text = Localizer.T("Settings.WallDisplayDesc");
        WallQuickBarCheck.Content = Localizer.T("Main.QuickBar");
        WallQuickBarCheck.ToolTip = Localizer.T("Main.QuickBarTip");
        WallEventPanelCheck.Content = Localizer.T("Main.EventPanel");
        WallEventPanelCheck.ToolTip = Localizer.T("Main.EventPanelTip");
        WallAlarmPopupCheck.Content = Localizer.T("Main.AlarmPopup");
        WallAlarmPopupCheck.ToolTip = Localizer.T("Main.AlarmPopupTip");
        WallSecondScreenCheck.Content = Localizer.T("Main.Mirror");
        WallSecondScreenCheck.ToolTip = Localizer.T("Main.MirrorTip");
        WallAiOverlayCheck.Content = Localizer.T("Main.AiOverlay");
        WallAiOverlayCheck.ToolTip = Localizer.T("Main.AiOverlayTip");
        ScreenAssignmentHeading.Text = Localizer.T("Settings.ScreenAssignmentHeading");
        ScreenAssignmentDesc.Text = Localizer.T("Settings.ScreenAssignmentDesc");
        ScreenCenterLabel.Text = Localizer.T("Settings.ScreenCenter");
        ScreenPlaybackLabel.Text = Localizer.T("Settings.ScreenPlayback");
        ScreenEMapLabel.Text = Localizer.T("Settings.ScreenEMap");
        ReloadScreenAssignmentOptions();

        TamperHeading.Text = Localizer.T("Settings.TamperHeading");
        TamperEnabledBox.Content = Localizer.T("Settings.TamperEnabled");
        TamperDesc.Text = Localizer.T("Settings.TamperDesc");

        // 工具（原監控中心「更多工具」入口，整合進「功能」頁）
        ToolsRecordingHeader.Text = Localizer.T("Main.SecRecordingNotify");
        ToolsImageHeader.Text = Localizer.T("Main.SecImagePtz");
        ToolsAnalyticsHeader.Text = Localizer.T("Main.SecAnalytics");
        ToolsSystemHeader.Text = Localizer.T("Main.SecSystem");
        ExportButton.Content = Localizer.T("Main.Export");
        ExportButton.ToolTip = Localizer.T("Main.ExportTip");
        ExportCenterButton.Content = Localizer.T("Main.ExportCenter");
        ExportCenterButton.ToolTip = Localizer.T("Main.ExportCenterTip");
        NotificationButton.Content = Localizer.T("Main.Notification");
        NotificationButton.ToolTip = Localizer.T("Main.NotificationTip");
        RedactionButton.Content = Localizer.T("Main.Redaction");
        RedactionButton.ToolTip = Localizer.T("Main.RedactionTip");
        DewarpButton.Content = Localizer.T("Main.Dewarp");
        DewarpButton.ToolTip = Localizer.T("Main.DewarpTip");
        PtzButton.Content = Localizer.T("Main.Ptz");
        PtzButton.ToolTip = Localizer.T("Main.PtzTip");
        PtzChannelCombo.ToolTip = Localizer.T("Main.PtzTip");
        StreamButton.Content = Localizer.T("Main.Stream");
        StreamButton.ToolTip = Localizer.T("Main.StreamTip");
        AudioButton.Content = Localizer.T("Main.Audio");
        AudioButton.ToolTip = Localizer.T("Main.AudioTip");
        PatrolButton.Content = Localizer.T("Main.Patrol");
        PatrolButton.ToolTip = Localizer.T("Main.PatrolTip");
        ReportsButton.Content = Localizer.T("Main.Reports");
        ReportsButton.ToolTip = Localizer.T("Main.ReportsTip");
        SynopsisButton.Content = Localizer.T("Main.Synopsis");
        SynopsisButton.ToolTip = Localizer.T("Main.SynopsisTip");
        SearchButton.Content = Localizer.T("Main.Search");
        SearchButton.ToolTip = Localizer.T("Main.SearchTip");
        SystemHealthButton.Content = Localizer.T("Main.SystemHealth");
        SystemHealthButton.ToolTip = Localizer.T("Main.SystemHealthTip");
        AccessButton.Content = Localizer.T("Main.Access");
        AccessButton.ToolTip = Localizer.T("Main.AccessTip");
        AlarmButton.Content = Localizer.T("Main.Alarm");
        AlarmButton.ToolTip = Localizer.T("Main.AlarmTip");
        RulesButton.Content = Localizer.T("Main.Rules");
        RulesButton.ToolTip = Localizer.T("Main.RulesTip");
        IoButton.Content = Localizer.T("Main.Io");
        IoButton.ToolTip = Localizer.T("Main.IoTip");
        AuditButton.Content = Localizer.T("Main.Audit");
        AuditButton.ToolTip = Localizer.T("Main.AuditTip");
        LegalHoldButton.Content = Localizer.T("Main.LegalHold");
        LegalHoldButton.ToolTip = Localizer.T("Main.LegalHoldTip");
        SmartwallButton.Content = Localizer.T("Main.Smartwall");
        SmartwallButton.ToolTip = Localizer.T("Main.SmartwallTip");
        PosButton.Content = Localizer.T("Main.Pos");
        PosButton.ToolTip = Localizer.T("Main.PosTip");
        EdgeBackfillButton.Content = Localizer.T("Main.EdgeBackfill");
        EdgeBackfillButton.ToolTip = Localizer.T("Main.EdgeBackfillTip");
        FailoverButton.Content = Localizer.T("Main.Failover");
        FailoverButton.ToolTip = Localizer.T("Main.FailoverTip");
        TalkButton.Content = Localizer.T("Main.Talk");
        TalkButton.ToolTip = Localizer.T("Main.TalkTip");

        // 通知
        NotifyTitle.Text = Localizer.T("Settings.NotifyTitle");
        NotifyDesc.Text = Localizer.T("Settings.NotifyDesc");
        NotifyChannelsSectionTitle.Text = Localizer.T("Settings.SectionNotifyChannels");
        NotifySmtpSectionTitle.Text = Localizer.T("Settings.SectionSmtp");
        NotifyQuietSectionTitle.Text = Localizer.T("Settings.SectionQuietHours");
        NotifyMqttSectionTitle.Text = Localizer.T("Settings.SectionMqtt");
        NotifyPushSectionTitle.Text = Localizer.T("Settings.SectionPush");
        NotifySnmpSectionTitle.Text = Localizer.T("Settings.SectionSnmp");
        NotifyTeamPlusSectionTitle.Text = Localizer.T("Settings.SectionTeamPlus");
        NotifyEnabledBox.Content = Localizer.T("Settings.NotifyEnabled");
        NotifyWebhookLabel.Text = Localizer.T("Settings.NotifyWebhookLabel");
        NotifySmtpEnabledBox.Content = Localizer.T("Settings.NotifySmtpEnabled");
        NotifySmtpHostLabel.Text = Localizer.T("Settings.NotifySmtpHostLabel");
        NotifySmtpPortLabel.Text = Localizer.T("Settings.NotifySmtpPortLabel");
        NotifySmtpFromLabel.Text = Localizer.T("Settings.NotifySmtpFromLabel");
        NotifySmtpToLabel.Text = Localizer.T("Settings.NotifySmtpToLabel");
        NotifySmtpUserLabel.Text = Localizer.T("Settings.NotifySmtpUserLabel");
        NotifySmtpPasswordLabel.Text = Localizer.T("Settings.NotifySmtpPasswordLabel");
        NotifyQuietLabel.Text = Localizer.T("Settings.NotifyQuietLabel");
        NotifyQuietStartLabel.Text = Localizer.T("Settings.NotifyQuietStartLabel");
        NotifyQuietEndLabel.Text = Localizer.T("Settings.NotifyQuietEndLabel");
        NotifyQuietRetransmitBox.Content = Localizer.T("Settings.NotifyQuietRetransmit");
        NotifyMqttEnabledBox.Content = Localizer.T("Settings.Mqtt");
        NotifyMqttHostLabel.Text = Localizer.T("Settings.HostLabel");
        NotifyMqttPortLabel.Text = Localizer.T("Settings.PortLabel");
        NotifyMqttTopicLabel.Text = Localizer.T("Settings.NotifyMqttTopicLabel");
        NotifyMqttUserLabel.Text = Localizer.T("Settings.UserLabel");
        NotifyMqttPasswordLabel.Text = Localizer.T("Settings.PasswordLabel");
        NotifyPushHeading.Text = Localizer.T("Settings.NotifyPushHeading");
        NotifyPushEnabledBox.Content = Localizer.T("Settings.NotifyPushSend");
        NotifyPushEndpointLabel.Text = Localizer.T("Settings.NotifyPushEndpointLabel");
        NotifyPushVapidHint.Text = Localizer.T("Settings.NotifyPushVapidHint");
        NotifySnmpHeading.Text = Localizer.T("Settings.NotifySnmpHeading");
        NotifySnmpEnabledBox.Content = Localizer.T("Settings.NotifySnmpSend");
        NotifySnmpHostLabel.Text = Localizer.T("Settings.HostLabel");
        NotifySnmpPortLabel.Text = Localizer.T("Settings.PortLabel");
        NotifyTeamPlusHeading.Text = Localizer.T("Settings.NotifyTeamPlusHeading");
        NotifyTeamPlusEnabledBox.Content = Localizer.T("Settings.NotifyTeamPlusSend");
        NotifyTeamPlusApiUrlLabel.Text = Localizer.T("Settings.NotifyTeamPlusApiUrlLabel");
        NotifyTeamPlusAccountLabel.Text = Localizer.T("Settings.NotifyTeamPlusAccountLabel");
        NotifyTeamPlusApiKeyLabel.Text = Localizer.T("Settings.NotifyTeamPlusApiKeyLabel");
        NotifyTeamPlusChatSnLabel.Text = Localizer.T("Settings.NotifyTeamPlusChatSnLabel");
        NotifyApplyButton.Content = Localizer.T("Settings.ApplyNotify");
        NotifyApplyButton.ToolTip = Localizer.T("Settings.ApplyNotifyTip");

        // 規則
        RulesTitle.Text = Localizer.T("Settings.RulesTitle");
        RulesDesc.Text = Localizer.T("Settings.RulesDesc");
        RuleSectionNew.Text = Localizer.T("Settings.RuleSectionNew");
        RuleSectionList.Text = Localizer.T("Settings.RuleSectionList");
        RuleNotifyLabel.Text = Localizer.T("Settings.RuleNotifyLabel");
        RuleNameLabel.Text = Localizer.T("Settings.RuleNameLabel");
        RuleEventTypeLabel.Text = Localizer.T("Settings.RuleEventTypeLabel");
        RuleChannelFilterLabel.Text = Localizer.T("Settings.RuleChannelFilterLabel");
        RuleKeywordLabel.Text = Localizer.T("Settings.RuleKeywordLabel");
        RuleMatchTypesLabel.Text = Localizer.T("Settings.RuleMatchTypesLabel");
        RuleFrameMinutesLabel.Text = Localizer.T("Settings.RuleFrameMinutesLabel");
        RuleMinutesSuffix.Text = Localizer.T("Settings.RuleMinutesSuffix");
        RuleSmartLabel.Text = Localizer.T("Settings.RuleSmartLabel");
        RuleMinEventsLabel.Text = Localizer.T("Settings.RuleMinEventsLabel");
        RuleNameBox.ToolTip = Localizer.T("Settings.RuleNameTip");
        RuleEventTypeBox.ToolTip = Localizer.T("Settings.RuleEventTypeTip");
        RuleKeywordBox.ToolTip = Localizer.T("Settings.RuleKeywordTip");
        AddRuleButton.Content = Localizer.T("Settings.AddRule");
        AddRuleButton.ToolTip = Localizer.T("Settings.AddRuleTip");
        RuleMatchTypesBox.ToolTip = Localizer.T("Settings.RuleMatchTypesTip");
        RuleFrameMinutesBox.ToolTip = Localizer.T("Settings.RuleFrameMinutesTip");
        RuleMinEventsBox.ToolTip = Localizer.T("Settings.RuleMinEventsTip");
        RuleChannelLabel.Text = Localizer.T("Settings.RuleChannelLabel");
        RuleChannelWebhookBox.Content = Localizer.T("Settings.Webhook");
        RuleChannelWebhookBox.ToolTip = Localizer.T("Settings.WebhookTip");
        RuleChannelSmtpBox.Content = Localizer.T("Settings.Smtp");
        RuleChannelSmtpBox.ToolTip = Localizer.T("Settings.SmtpTip");
        RuleChannelMqttBox.Content = Localizer.T("Settings.Mqtt");
        RuleChannelMqttBox.ToolTip = Localizer.T("Settings.MqttTip");
        RuleChannelPushBox.Content = Localizer.T("Settings.Push");
        RuleChannelPushBox.ToolTip = Localizer.T("Settings.PushTip");
        RuleChannelSnmpBox.Content = Localizer.T("Settings.Snmp");
        RuleChannelSnmpBox.ToolTip = Localizer.T("Settings.SnmpTip");
        RuleChannelTeamPlusBox.Content = Localizer.T("Settings.TeamPlus");
        RuleChannelTeamPlusBox.ToolTip = Localizer.T("Settings.TeamPlusTip");
        ToggleRuleButton.Content = Localizer.T("Settings.Toggle");
        ToggleRuleButton.ToolTip = Localizer.T("Settings.ToggleRuleTip");
        DeleteRuleButton.Content = Localizer.T("Settings.DeleteRule");
        DeleteRuleButton.ToolTip = Localizer.T("Settings.DeleteRuleTip");
        RuleColName.Header = Localizer.T("Settings.RuleColName");
        RuleColEventType.Header = Localizer.T("Settings.RuleColEventType");
        RuleColChannel.Header = Localizer.T("Settings.RuleColChannel");
        RuleColKeyword.Header = Localizer.T("Settings.RuleColKeyword");
        RuleColMatchTypes.Header = Localizer.T("Settings.RuleColMatchTypes");
        RuleColAggregate.Header = Localizer.T("Settings.RuleColAggregate");
        RuleColChannels.Header = Localizer.T("Settings.RuleColChannels");
        RuleColEnabled.Header = Localizer.T("Settings.RuleColEnabled");

        // IO
        IoTitles.Text = Localizer.T("Settings.IoTitles");
        IoSubDiButton.Content = Localizer.T("Settings.IoSubDi");
        IoSubDoButton.Content = Localizer.T("Settings.IoSubDo");
        IoSubManageButton.Content = Localizer.T("Settings.IoSubManage");
        IoSubRulesButton.Content = Localizer.T("Settings.IoSubRules");
        IoDiHint.Text = Localizer.T("Settings.IoDiHint");
        IoConnectedHeading.Text = Localizer.T("Settings.IoConnectedHeading");
        IoDesc.Text = Localizer.T("Settings.IoDesc");
        IoDesc2.Text = Localizer.T("Settings.IoDesc2");
        IoModuleHeading.Text = Localizer.T("Settings.IoModuleHeading");
        IoModelLabel.Text = Localizer.T("Settings.IoModelLabel");
        IoModelCombo.ToolTip = Localizer.T("Settings.IoModelTip");
        IoNameLabel.Text = Localizer.T("Settings.IoNameLabel");
        IoNameBox.ToolTip = Localizer.T("Settings.IoNameTip");
        IoHostLabel.Text = Localizer.T("Settings.IoHostLabel");
        IoHostBox.ToolTip = Localizer.T("Settings.IoHostTip");
        IoUserLabel.Text = Localizer.T("Settings.IoUserLabel");
        IoUserBox.ToolTip = Localizer.T("Settings.IoUserTip");
        IoPassLabel.Text = Localizer.T("Settings.IoPassLabel");
        IoPassBox.ToolTip = Localizer.T("Settings.IoPassTip");
        IoPortLabel.Text = Localizer.T("Settings.IoPortLabel");
        IoPortBox.ToolTip = Localizer.T("Settings.IoPortTip");
        IoUnitLabel.Text = Localizer.T("Settings.IoUnitLabel");
        IoUnitBox.ToolTip = Localizer.T("Settings.IoUnitTip");
        IoPollLabel.Text = Localizer.T("Settings.IoPollLabel");
        IoPollBox.ToolTip = Localizer.T("Settings.IoPollTip");
        IoDiCountLabel.Text = Localizer.T("Settings.IoDiCountLabel");
        IoDiCountBox.ToolTip = Localizer.T("Settings.IoDiCountTip");
        IoDoCountLabel.Text = Localizer.T("Settings.IoDoCountLabel");
        IoDoCountBox.ToolTip = Localizer.T("Settings.IoDoCountTip");
        IoAddDeviceButton.Content = Localizer.T("Settings.IoAddDevice");
        IoAddDeviceButton.ToolTip = Localizer.T("Settings.IoAddDeviceTip");
        IoRefreshButton.Content = Localizer.T("Settings.Refresh");
        IoRefreshButton.ToolTip = Localizer.T("Settings.IoRefreshTip");
        IoColName.Header = Localizer.T("Settings.IoColName");
        IoColHost.Header = Localizer.T("Settings.IoColHost");
        IoColUser.Header = Localizer.T("Settings.IoColUser");
        IoColEndpoint.Header = Localizer.T("Settings.IoColEndpoint");
        IoColEnabled.Header = Localizer.T("Settings.IoColEnabled");
        IoColPoll.Header = Localizer.T("Settings.IoColPoll");
        IoColLink.Header = Localizer.T("Settings.IoLinkHeader");
        IoContactFilterLabel.Text = Localizer.T("Settings.IoContactFilterLabel");
        IoAddModuleLabel.Text = Localizer.T("Settings.IoAddModuleLabel");
        IoChannelFormLabel.Text = Localizer.T("Settings.IoChannelFormLabel");
        IoToggleDeviceButton.Content = Localizer.T("Settings.Toggle");
        IoToggleDeviceButton.ToolTip = Localizer.T("Settings.IoToggleDeviceTip");
        IoDeleteDeviceButton.Content = Localizer.T("Settings.IoDeleteModule");
        IoDeleteDeviceButton.ToolTip = Localizer.T("Settings.IoDeleteModuleTip");
        IoChannelHeading.Text = Localizer.T("Settings.IoChannelHeading");
        IoChannelDirLabel.Text = Localizer.T("Settings.IoChannelDirLabel");
        IoChannelIndexLabel.Text = Localizer.T("Settings.IoChannelIndexLabel");
        IoIndexBox.ToolTip = Localizer.T("Settings.IoIndexLocked");
        IoChannelNameLabel.Text = Localizer.T("Settings.IoNameLabel");
        IoChannelNameBox.ToolTip = Localizer.T("Settings.IoChannelNameTip");
        IoChannelDebounceLabel.Text = Localizer.T("Settings.IoChannelDebounceLabel");
        IoDebounceBox.ToolTip = Localizer.T("Settings.IoDebounceTip");
        UpdateIoPolarityLabel(IoNcBox, IoContactDirection ?? "DI");
        IoCommentLabel.Text = Localizer.T("Settings.IoCommentLabel");
        IoCommentBox.ToolTip = Localizer.T("Settings.IoCommentTip");
        IoChannelCameraLabel.Text = Localizer.T("Settings.IoChannelCameraLabel");
        IoCameraCombo.ToolTip = Localizer.T("Settings.IoCameraTip");
        IoAddChannelButton.Content = Localizer.T("Settings.IoAddChannel");
        IoAddChannelButton.ToolTip = Localizer.T("Settings.IoAddChannelTip");
        IoChannelHint.Text = Localizer.T("Settings.IoChannelHint");
        IoColChannelName.Header = Localizer.T("Settings.IoColChannelName");
        IoColComment.Header = Localizer.T("Settings.IoColComment");
        IoColPolarity.Header = Localizer.T("Settings.IoColPolarity");
        IoColIndex.Header = Localizer.T("Settings.IoColIndex");
        IoColChannelEnabled.Header = Localizer.T("Settings.IoColChannelEnabled");
        IoColDebounce.Header = Localizer.T("Settings.IoColDebounce");
        IoColCamera.Header = Localizer.T("Settings.IoColCamera");
        IoColState.Header = Localizer.T("Settings.IoStateHeader");
        IoColSourceKind.Header = Localizer.T("Settings.IoSourceKindHeader");
        IoColSource.Header = Localizer.T("Settings.IoSourceHeader");
        IoToggleChannelButton.Content = Localizer.T("Settings.IoToggleChannel");
        IoToggleChannelButton.ToolTip = Localizer.T("Settings.IoToggleChannelTip");
        IoApplyChannelButton.Content = Localizer.T("Settings.IoApplyChannel");
        IoApplyChannelButton.ToolTip = Localizer.T("Settings.IoApplyChannel");
        IoDeleteChannelButton.Content = Localizer.T("Settings.IoDeleteChannel");
        IoDeleteChannelButton.ToolTip = Localizer.T("Settings.IoDeleteChannelTip");
        DoOnButton.ToolTip = Localizer.T("Settings.DoOnTip");
        DoOffButton.ToolTip = Localizer.T("Settings.DoOffTip");
        IoDoHint.Text = Localizer.T("Settings.IoDoHint");
        IoAddHeading.Text = Localizer.T("Settings.IoAddHeading");
        IoAddGroupHint.Text = Localizer.T("Settings.IoAddGroupHint");
        IoTargetModuleLabel.Text = Localizer.T("Settings.IoTargetModuleLabel");
        IoAddIndexLabel.Text = Localizer.T("Settings.IoChannelIndexLabel");
        IoAddIndexBox.ToolTip = Localizer.T("Settings.IoIndexTip");
        IoAddNameLabel.Text = Localizer.T("Settings.IoNameLabel");
        IoAddNameBox.ToolTip = Localizer.T("Settings.IoChannelNameTip");
        IoAddDebounceLabel.Text = Localizer.T("Settings.IoChannelDebounceLabel");
        IoAddDebounceBox.ToolTip = Localizer.T("Settings.IoDebounceTip");
        UpdateIoPolarityLabel(IoAddNcBox, IoAddDirection);
        IoAddCommentLabel.Text = Localizer.T("Settings.IoCommentLabel");
        IoAddCommentBox.ToolTip = Localizer.T("Settings.IoCommentTip");
        IoAddCameraLabel.Text = Localizer.T("Settings.IoChannelCameraLabel");
        IoAddCameraCombo.ToolTip = Localizer.T("Settings.IoCameraTip");
        IoCamHeading.Text = Localizer.T("Settings.IoCamHeading");
        IoCamDesc.Text = Localizer.T("Settings.IoCamDesc");
        IoCamReadButton.Content = Localizer.T("Settings.IoCamRead");
        IoCamReadButton.ToolTip = Localizer.T("Settings.IoCamReadTip");
        IoCamColDirection.Header = Localizer.T("Settings.IoColDirection");
        IoCamColTerminal.Header = Localizer.T("Settings.IoCamColTerminal");
        IoCamColName.Header = Localizer.T("Settings.IoCamColName");
        IoCamColBound.Header = Localizer.T("Settings.IoCamColBound");
        IoCamBindButton.Content = Localizer.T("Settings.IoCamBind");
        IoCamBindButton.ToolTip = Localizer.T("Settings.IoCamBindTip");
        IoCamUnbindButton.Content = Localizer.T("Settings.IoCamUnbind");
        IoCamUnbindButton.ToolTip = Localizer.T("Settings.IoCamUnbindTip");
        IoCamOnButton.ToolTip = Localizer.T("Settings.DoOnTip");
        IoCamOffButton.ToolTip = Localizer.T("Settings.DoOffTip");
        IoCamHint.Text = Localizer.T("Settings.IoCamHint");
        IoCamCombo.ToolTip = Localizer.T("Settings.IoCamComboTip");

        // IO 連動規則（設定中心 → IO 第 4 子頁；接點在同頁登記，這裡設定 DI 觸發後做什麼）。
        // 四段式表單：觸發 → 動作 → 輸出與復歸 → 連動，各段有自己的小標。
        IoRulesHeaderText.Text = Localizer.T("Rules.IoHeader");
        IoRuleTriggerSectionText.Text = Localizer.T("Rules.IoTriggerSection");
        IoRuleActionSectionText.Text = Localizer.T("Rules.IoActionSection");
        IoRuleOutputSectionText.Text = Localizer.T("Rules.IoOutputSection");
        IoRuleLinkSectionText.Text = Localizer.T("Rules.IoLinkSection");
        IoRuleSoundLabel.Text = Localizer.T("Rules.IoSoundLabel");
        IoRulesAddToggleButton.Content = Localizer.T("Rules.IoAddToggle");
        IoRulesAddToggleButton.ToolTip = Localizer.T("Rules.IoAddToggleTip");
        IoRulesRefreshButton.Content = Localizer.T("Rules.IoRefresh");
        IoRulesRefreshButton.ToolTip = Localizer.T("Rules.IoRefreshTip");
        IoRuleInputLabel.Text = Localizer.T("Rules.IoInputLabel");
        IoRuleTriggerModeLabel.Text = Localizer.T("Rules.IoTriggerModeLabel");
        IoRuleTriggerEdgeItem.Content = Localizer.T("Rules.IoTriggerEdge");
        IoRuleTriggerLevelItem.Content = Localizer.T("Rules.IoTriggerLevel");
        IoRuleActionLabel.Text = Localizer.T("Rules.IoActionLabel");
        IoRuleActionAlarmItem.Content = Localizer.T("Rules.IoActionKindAlarm");
        IoRuleActionDoItem.Content = Localizer.T("Rules.IoActionKindDo");
        IoRuleActionRouteAlarmItem.Content = Localizer.T("Rules.IoActionKindRouteAlarm");
        IoRuleActionBringToWallItem.Content = Localizer.T("Rules.IoActionKindBringToWall");
        IoRuleActionSnapshotItem.Content = Localizer.T("Rules.IoActionKindSnapshot");
        IoRuleActionSoundItem.Content = Localizer.T("Rules.IoActionKindSound");
        IoRuleActionMapFocusItem.Content = Localizer.T("Rules.IoActionKindMapFocus");
        IoRuleActionResetLayoutItem.Content = Localizer.T("Rules.IoActionKindResetLayout");
        IoRuleActionPtzPresetItem.Content = Localizer.T("Rules.IoActionKindPtzPreset");
        IoRuleActionNotifyItem.Content = Localizer.T("Rules.IoActionKindNotify");
        IoRuleActionSopItem.Content = Localizer.T("Rules.IoActionKindSop");
        IoRuleActionAcknowledgeAlarmsItem.Content = Localizer.T("Rules.IoActionKindAcknowledgeAlarms");
        IoRuleActionAccessEmergencyItem.Content = Localizer.T("Rules.IoActionKindAccessEmergency");
        IoRuleDelayLabel.Text = Localizer.T("Rules.IoDelayLabel");
        IoRuleDelayBox.ToolTip = Localizer.T("Rules.IoDelayTip");
        IoRuleParamLabel.Text = Localizer.T("Rules.IoParamLabel");
        IoRuleParamBox.ToolTip = Localizer.T("Rules.IoParamTip");
        IoRuleSopLabel.Text = Localizer.T("Rules.IoSopLabel");
        IoRuleSopCombo.ToolTip = Localizer.T("Rules.IoSopComboTip");
        IoRuleActionAddButton.Content = Localizer.T("Rules.IoActionAdd");
        IoRuleActionAddButton.ToolTip = Localizer.T("Rules.IoActionAddTip");
        IoRuleActionUpdateButton.Content = Localizer.T("Rules.IoActionUpdate");
        IoRuleActionRemoveButton.Content = Localizer.T("Rules.IoActionRemove");
        IoRuleActionUpButton.Content = Localizer.T("Rules.IoActionUp");
        IoRuleActionDownButton.Content = Localizer.T("Rules.IoActionDown");
        IoRuleActionListHeader.Text = Localizer.T("Rules.IoActionListHeader");
        IoRuleActionsColSeq.Header = Localizer.T("Rules.IoColSeq");
        IoRuleActionsColText.Header = Localizer.T("Rules.IoColStep");
        IoRuleEnabledBox.Content = Localizer.T("Rules.Enable");
        IoRuleEnabledBox.ToolTip = Localizer.T("Rules.IoEnableTip");
        IoRuleTargetLabel.Text = Localizer.T("Rules.IoTargetLabel");
        IoRuleRetriggerLabel.Text = Localizer.T("Rules.IoRetriggerLabel");
        IoRuleOutputSecLabel.Text = Localizer.T("Rules.IoOutputSecLabel");
        IoRuleOutputSecBox.ToolTip = Localizer.T("Rules.IoOutputSecTip");
        IoRuleResetLabel.Text = Localizer.T("Rules.IoResetLabel");
        IoRuleResetBox.ToolTip = Localizer.T("Rules.IoResetTip");
        IoRuleLinkLabel.Text = Localizer.T("Rules.IoLinkLabel");
        IoRuleFullscreenBox.Content = Localizer.T("Rules.IoFullscreen");
        IoRuleSnapshotBox.Content = Localizer.T("Rules.IoSnapshot");
        IoRuleMapBox.Content = Localizer.T("Rules.IoMap");
        IoRuleSoundBox.ToolTip = Localizer.T("Rules.IoSoundTip");
        IoRuleSoundBrowseButton.Content = Localizer.T("Talk.Browse");
        IoRuleConfirmButton.Content = Localizer.T("Rules.Confirm");
        IoRuleConfirmButton.ToolTip = Localizer.T("Rules.ConfirmTip");
        IoRuleCancelButton.Content = Localizer.T("Rules.Cancel");
        IoRuleColInput.Header = Localizer.T("Rules.IoColInput");
        IoRuleColAction.Header = Localizer.T("Rules.IoColAction");
        IoRuleColRetrigger.Header = Localizer.T("Rules.IoColRetrigger");
        IoRuleColState.Header = Localizer.T("Rules.IoColState");
        IoRuleColOps.Header = Localizer.T("Rules.IoColOps");
        IoSopSectionText.Text = Localizer.T("Rules.IoSopSection");
        IoSopNameLabel.Text = Localizer.T("Rules.IoSopNameLabel");
        IoSopAddButton.Content = Localizer.T("Rules.IoSopAdd");
        IoSopDeleteButton.Content = Localizer.T("Rules.IoSopDelete");
        IoSopStepAddButton.Content = Localizer.T("Rules.IoSopStepAdd");
        IoSopStepRemoveButton.Content = Localizer.T("Rules.IoSopStepRemove");
        IoSopColName.Header = Localizer.T("Rules.IoSopColName");
        IoSopColCount.Header = Localizer.T("Rules.IoSopColCount");
        IoSopStepColSeq.Header = Localizer.T("Rules.IoColSeq");
        IoSopStepColText.Header = Localizer.T("Rules.IoColStep");

        // 地圖
        MapTitle.Text = Localizer.T("Settings.MapTitle");
        MapSectionEditorTitle.Text = Localizer.T("Settings.MapSectionEditor");
        MapEditorLabel.Text = Localizer.T("Settings.MapEditorLabel");
        MapDesc.Text = Localizer.T("Settings.MapDesc");
        MapOpenEditorButton.Content = Localizer.T("Settings.MapOpenEditor");
        MapOpenEditorButton.ToolTip = Localizer.T("Settings.MapOpenEditorTip");
        MapDesc2.Text = Localizer.T("Settings.MapDesc2");
        MapListSectionTitle.Text = Localizer.T("Settings.MapListSectionTitle");
        MapPathLabel.Text = string.Format(
            CultureInfo.CurrentCulture,
            Localizer.T("Settings.MapPathText"),
            Path.Combine(_dataRoot, "maps"));

        // 身份與權限
        UsersTitle.Text = Localizer.T("Settings.UsersTitle");
        UsersDesc.Text = Localizer.T("Settings.UsersDesc");
        AuthPolicySectionTitle.Text = Localizer.T("Settings.SectionAuthPolicy");
        UserNameLabel.Text = Localizer.T("Settings.UserNameLabel");
        UserPasswordLabel.Text = Localizer.T("Settings.UserPasswordLabel");
        UserRoleLabel.Text = Localizer.T("Settings.UserRoleLabel");
        EntNameLabel.Text = Localizer.T("Settings.EntNameLabel");
        EntKindLabel.Text = Localizer.T("Settings.EntKindLabel");
        EntIssuerLabel.Text = Localizer.T("Settings.EntIssuerLabel");
        EntAudienceLabel.Text = Localizer.T("Settings.EntAudienceLabel");
        EntDefaultRoleLabel.Text = Localizer.T("Settings.EntDefaultRoleLabel");
        AuthEnabledBox.Content = Localizer.T("Settings.AuthEnabled");
        AuthThresholdLabel.Text = Localizer.T("Settings.AuthThresholdLabel");
        AuthLockLabel.Text = Localizer.T("Settings.AuthLockLabel");
        AuthMinutesLabel.Text = Localizer.T("Settings.AuthMinutesLabel");
        AuthApplyButton.Content = Localizer.T("Settings.AuthApply");
        AuthApplyButton.ToolTip = Localizer.T("Settings.AuthApplyTip");
        UsersHeading.Text = Localizer.T("Settings.UsersHeading");
        UserAddNameBox.ToolTip = Localizer.T("Settings.UserNameTip");
        UserAddPasswordBox.ToolTip = Localizer.T("Settings.PasswordLabel");
        UserAddButton.Content = Localizer.T("Settings.UserAdd");
        UserAddButton.ToolTip = Localizer.T("Settings.UserAddTip");
        UserColName.Header = Localizer.T("Settings.UserColName");
        UserColRole.Header = Localizer.T("Settings.UserColRole");
        UserColEnabled.Header = Localizer.T("Settings.UserColEnabled");
        UserColFailed.Header = Localizer.T("Settings.UserColFailed");
        UserColLastLogin.Header = Localizer.T("Settings.UserColLastLogin");
        UserToggleButton.Content = Localizer.T("Settings.Toggle");
        UserToggleButton.ToolTip = Localizer.T("Settings.UserToggleTip");
        UserUnlockButton.Content = Localizer.T("Settings.UserUnlock");
        UserUnlockButton.ToolTip = Localizer.T("Settings.UserUnlockTip");
        UserDeleteButton.Content = Localizer.T("Settings.UserDelete");
        UserDeleteButton.ToolTip = Localizer.T("Settings.UserDeleteTip");
        EntHeading.Text = Localizer.T("Settings.EntHeading");
        EntDesc.Text = Localizer.T("Settings.EntDesc");
        EntNameBox.ToolTip = Localizer.T("Settings.EntNameTip");
        EntIssuerBox.ToolTip = Localizer.T("Settings.EntIssuerTip");
        EntAudienceBox.ToolTip = Localizer.T("Settings.EntAudienceTip");
        EntRoleClaimLabel.Text = Localizer.T("Settings.EntRoleClaimLabel");
        EntAdminGroupsLabel.Text = Localizer.T("Settings.EntAdminGroupsLabel");
        EntJwksLabel.Text = Localizer.T("Settings.EntJwksLabel");
        EntAddButton.Content = Localizer.T("Settings.EntAdd");
        EntAddButton.ToolTip = Localizer.T("Settings.EntAddTip");
        EntToggleButton.Content = Localizer.T("Settings.Toggle");
        EntToggleButton.ToolTip = Localizer.T("Settings.EntToggleTip");
        EntDeleteButton.Content = Localizer.T("Settings.EntDelete");
        EntDeleteButton.ToolTip = Localizer.T("Settings.EntDeleteTip");
        EntColName.Header = Localizer.T("Settings.EntColName");
        EntColKind.Header = Localizer.T("Settings.EntColKind");
        EntColEnabled.Header = Localizer.T("Settings.EntColEnabled");
        EntColSummary.Header = Localizer.T("Settings.EntColSummary");

        // 備份與異地
        BackupTitle.Text = Localizer.T("Settings.BackupTitle");
        BackupDesc.Text = Localizer.T("Settings.BackupDesc");
        DbMaintHeading.Text = Localizer.T("Settings.DbMaintHeading");
        DbMaintHint.Text = Localizer.T("Settings.DbMaintHint");
        DbMaintSummaryButton.Content = Localizer.T("Settings.DbMaintSummary");
        DbMaintBeforeLabel.Text = Localizer.T("Settings.DbMaintBefore");
        DbMaintClearEventsButton.Content = Localizer.T("Settings.DbMaintClearEvents");
        DbMaintClearHistoryButton.Content = Localizer.T("Settings.DbMaintClearHistory");
        DbMaintVacuumButton.Content = Localizer.T("Settings.DbMaintVacuum");
        DbMaintExportButton.Content = Localizer.T("Settings.DbMaintExport");
        DbMaintCsvLabel.Text = Localizer.T("Settings.DbMaintCsv");
        DbMaintDryRunCheck.Content = Localizer.T("Settings.DbMaintDryRun");
        DbMaintImportButton.Content = Localizer.T("Settings.DbMaintImport");
        DbMaintLegacyPathLabel.Text = Localizer.T("Settings.DbMaintLegacyPath");
        DbMaintLegacyDryRunCheck.Content = Localizer.T("Settings.DbMaintDryRun");
        DbMaintLegacyImportButton.Content = Localizer.T("Settings.DbMaintImportLegacy");
        BackupSectionTitle.Text = Localizer.T("Settings.BackupSectionTitle");
        BackupEnabledBox.Content = Localizer.T("Settings.BackupEnabled");
        BackupEnabledBox.ToolTip = Localizer.T("Settings.BackupEnabledTip");
        BackupTargetLabel.Text = Localizer.T("Settings.BackupTargetLabel");
        BackupBrowseButton.Content = Localizer.T("Settings.BrowseEllipsis");
        BackupBrowseButton.ToolTip = Localizer.T("Settings.BackupBrowseTip");
        BackupIntervalRowLabel.Text = Localizer.T("Settings.BackupIntervalRowLabel");
        BackupIntervalLabel.Text = Localizer.T("Settings.BackupIntervalLabel");
        OffsiteSourceLabel.Text = Localizer.T("Settings.OffsiteSourceLabel");
        OffsiteDestLabel.Text = Localizer.T("Settings.OffsiteDestLabel");
        OffsiteIntervalLabel.Text = Localizer.T("Settings.OffsiteIntervalLabel");
        ApplyBackupButton.Content = Localizer.T("Settings.BackupApply");
        ApplyBackupButton.ToolTip = Localizer.T("Settings.BackupSaveTip");
        BackupNowButton.Content = Localizer.T("Settings.BackupNow");
        BackupNowButton.ToolTip = Localizer.T("Settings.BackupNowTip");
        OffsiteHeading.Text = Localizer.T("Settings.OffsiteHeading");
        OffsiteSectionHint.Text = Localizer.T("Settings.OffsiteSectionHint");
        OffsiteSourceBrowseButton.Content = Localizer.T("Settings.SourceEllipsis");
        OffsiteSourceBrowseButton.ToolTip = Localizer.T("Settings.OffsiteSourceTip");
        OffsiteDestBrowseButton.Content = Localizer.T("Settings.TargetEllipsis");
        OffsiteDestBrowseButton.ToolTip = Localizer.T("Settings.OffsiteDestTip");
        OffsiteApplyButton.Content = Localizer.T("Settings.OffsiteApply");
        OffsiteApplyButton.ToolTip = Localizer.T("Settings.OffsiteSaveTip");
        OffsiteEnabledBox.Content = Localizer.T("Settings.OffsiteEnabled");
        OffsiteEnabledBox.ToolTip = Localizer.T("Settings.OffsiteEnabledTip");
        OffsiteRunNowButton.Content = Localizer.T("Settings.OffsiteRunNow");
        OffsiteRunNowButton.ToolTip = Localizer.T("Settings.OffsiteRunNowTip");

        // Configuration export / import (settings migration).
        ConfigXferHeading.Text = Localizer.T("Settings.ConfigXferHeading");
        ConfigXferDesc.Text = Localizer.T("Settings.ConfigXferDesc");
        ConfigExportButton.Content = Localizer.T("Settings.ConfigExport");
        ConfigExportButton.ToolTip = Localizer.T("Settings.ConfigExportTip");
        ConfigImportButton.Content = Localizer.T("Settings.ConfigImport");
        ConfigImportButton.ToolTip = Localizer.T("Settings.ConfigImportTip");
        BackupLogLabel.Text = Localizer.T("Settings.BackupLogLabel");
        BackupColTime.Header = Localizer.T("Settings.BackupColTime");
        BackupColTarget.Header = Localizer.T("Settings.BackupColTarget");
        BackupColCopied.Header = Localizer.T("Settings.BackupColCopied");
        BackupColFailed.Header = Localizer.T("Settings.BackupColFailed");
        BackupColAdvanced.Header = Localizer.T("Settings.BackupColAdvanced");
        VersionHeading.Text = Localizer.T("Settings.VersionHeading");
        SnapshotSettingsButton.Content = Localizer.T("Settings.VersionSnapshot");
        SnapshotSettingsButton.ToolTip = Localizer.T("Settings.VersionSnapshotTip");
        RestoreSettingsButton.Content = Localizer.T("Settings.VersionRestore");
        RestoreSettingsButton.ToolTip = Localizer.T("Settings.VersionRestoreTip");
        VersionColTime.Header = Localizer.T("Settings.VersionColTime");
        VersionColKeys.Header = Localizer.T("Settings.VersionColKeys");
        VersionColReason.Header = Localizer.T("Settings.VersionColReason");
        VersionColActor.Header = Localizer.T("Settings.VersionColActor");

        // 關於
        AboutTitle.Text = Localizer.T("Settings.AboutTitle");



        // 授權閘門的說明文字會依語言改寫，須最後重套（否則停留在上一種語言）。
        ApplyLicenseVisibility(new LicenseUiGate(_store));
    }

    /// <summary>載入監看硬體解碼設定（<c>decode.hwaccel</c>）：空／off 選「off」項。</summary>
    /// <remarks>
    /// 程序化選取會觸發 <see cref="OnHwAccelChanged"/>：不加抑制的話，每次打開設定中心的
    /// 解碼頁籤都會把同一個值回寫一次＋記一列 settings.set 稽核（實測 368 列）。
    /// 抑制只蓋「回寫」，不影響操作員真正的下拉變更。
    /// </remarks>
    private void ReloadHwAccel()
    {
        var tag = RtspClient.NormalizeHwAccel(_settings.Get(HwAccelKey)) ?? "off";
        _suppressHwAccelChanged = true;
        try
        {
            foreach (var obj in HwAccelCombo.Items)
            {
                if (obj is ComboBoxItem item && (item.Tag as string) == tag)
                {
                    HwAccelCombo.SelectedItem = item;
                    return;
                }
            }

            HwAccelCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressHwAccelChanged = false;
        }
    }

    private void OnHwAccelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressHwAccelChanged || !IsLoaded)
        {
            return;
        }

        if (HwAccelCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _settings.Set(HwAccelKey, tag);
        }
    }

    /// <summary>
    /// 載入 live 解碼上限（F6：<c>decode.live_max_width</c>／<c>decode.live_max_fps</c>）。
    /// </summary>
    /// <remarks>
    /// 未設定、讀不懂或不在選項裡一律選「auto（0）」——那正是依格數自動策略的行為。
    /// 程序化選取要抑制回寫，否則每次打開設定中心都會多一輪 settings.set 稽核（與
    /// <see cref="OnHwAccelChanged"/> 同一個坑）。
    /// </remarks>
    private void ReloadLiveDecodeLimits()
    {
        _suppressLiveLimitChanged = true;
        try
        {
            SelectLiveLimitCombo(LiveMaxWidthCombo, _settings.Get(LiveMaxWidthKey));
            SelectLiveLimitCombo(LiveMaxFpsCombo, _settings.Get(LiveMaxFpsKey));
            SelectLiveLimitCombo(LiveMaxDelayCombo, _settings.Get(LiveMaxDelayKey));
        }
        finally
        {
            _suppressLiveLimitChanged = false;
        }
    }

    private static void SelectLiveLimitCombo(ComboBox combo, string? tag)
        => SelectComboByTag(combo, tag ?? string.Empty);

    private void OnLiveDecodeLimitChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressLiveLimitChanged || !IsLoaded)
        {
            return;
        }

        if (LiveMaxWidthCombo.SelectedItem is ComboBoxItem width && width.Tag is string widthTag)
        {
            _settings.Set(LiveMaxWidthKey, widthTag);
        }

        if (LiveMaxFpsCombo.SelectedItem is ComboBoxItem fps && fps.Tag is string fpsTag)
        {
            _settings.Set(LiveMaxFpsKey, fpsTag);
        }

        if (LiveMaxDelayCombo.SelectedItem is ComboBoxItem delay && delay.Tag is string delayTag)
        {
            _settings.Set(LiveMaxDelayKey, delayTag);
        }
    }

    /// <summary>
    /// 載入監看牆桌布設定（<c>wall.wallpaper</c>）：空＝預設深色底。
    /// </summary>
    /// <remarks>
    /// 填字會觸發 <see cref="OnWallWallpaperChanged"/>，程序化填字要抑制回寫，
    /// 否則每次打開設定中心都會多一輪 settings.set 稽核（與 <see cref="OnHwAccelChanged"/> 同一個坑）。
    /// </remarks>
    private void ReloadWallWallpaper()
    {
        _suppressWallWallpaper = true;
        try
        {
            WallWallpaperBox.Text = _settings.Get(HeliVMS.Shared.WallWallpaper.SettingKey) ?? string.Empty;
        }
        finally
        {
            _suppressWallWallpaper = false;
        }
    }

    private void OnWallWallpaperChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressWallWallpaper || !IsLoaded)
        {
            return;
        }

        SaveWallWallpaper();
    }

    /// <summary>把桌布路徑寫進設定並立刻套到監看牆（不必重開程式）。</summary>
    private void SaveWallWallpaper()
    {
        _settings.Set(HeliVMS.Shared.WallWallpaper.SettingKey, WallWallpaperBox.Text.Trim());
        NotifyWallWallpaperChanged();
    }

    /// <summary>鏡像牆每面桌布覆寫的列數上限（與多螢幕鏡像牆最多 4 面一致）。</summary>
    private const int MirrorWallpaperRows = 4;

    /// <summary>RebuildMirrorWallpaperRows 建立控制項期間不要回寫設定。</summary>
    private bool _suppressMirrorWallpaper;

    /// <summary>
    /// 鏡像牆每面桌布的覆寫列（§38）：索引 0～<see cref="MirrorWallpaperRows"/>−1 各一列
    /// （標籤＋路徑欄＋選擇＋清除）；空白＝沿用主牆（§27 的 <c>WallWallpaper.Choose</c>）。
    /// </summary>
    /// <remarks>
    /// 列數固定 4 而不是依目前開了幾面鏡像牆：設定中心可能在鏡像牆還沒開（或螢幕拔掉）時就要先填好。
    /// 控制項在程式裡建（不是 XAML 複製四份），索引用 closure 帶進 handler。
    /// </remarks>
    private void RebuildMirrorWallpaperRows()
    {
        if (MirrorWallpaperPanel is null)
        {
            return;
        }

        MirrorWallpaperPanel.Children.Clear();
        _suppressMirrorWallpaper = true;
        try
        {
            var rowLabelStyle = TryFindResource("Set.RowLabel") as Style;
            for (var index = 0; index < MirrorWallpaperRows; index++)
            {
                var row = index;
                var box = new TextBox
                {
                    Width = 260,
                    Foreground = System.Windows.Media.Brushes.Black,
                    Text = _settings.Get(HeliVMS.Shared.WallWallpaper.MirrorKey(row)) ?? string.Empty,
                };
                System.Windows.Automation.AutomationProperties.SetAutomationId(box, $"MirrorWallpaperBox{row}");
                box.TextChanged += (_, _) => OnMirrorWallpaperChanged(row, box);

                var browse = new Button
                {
                    Content = Localizer.T("Settings.WallWallpaperBrowse"),
                    Margin = new Thickness(8, 0, 0, 0),
                };
                browse.Click += (_, _) =>
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = Localizer.T("Settings.WallWallpaper"),
                        Filter = Localizer.T("Settings.WallWallpaperFileFilter"),
                        CheckFileExists = true,
                    };
                    if (dialog.ShowDialog(this) == true)
                    {
                        box.Text = dialog.FileName;
                    }
                };

                var clear = new Button
                {
                    Content = Localizer.T("Settings.WallWallpaperClear"),
                    Margin = new Thickness(8, 0, 0, 0),
                };
                clear.Click += (_, _) =>
                {
                    if (box.Text.Length > 0)
                    {
                        box.Text = string.Empty;
                    }
                };

                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(box);
                line.Children.Add(browse);
                line.Children.Add(clear);

                var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var label = new TextBlock
                {
                    Text = string.Format(Localizer.T("Settings.MirrorWallpaperRow"), row + 1),
                    Style = rowLabelStyle,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(label, 0);
                Grid.SetColumn(line, 1);
                grid.Children.Add(label);
                grid.Children.Add(line);
                MirrorWallpaperPanel.Children.Add(grid);
            }
        }
        finally
        {
            _suppressMirrorWallpaper = false;
        }
    }

    private void OnMirrorWallpaperChanged(int index, TextBox box)
    {
        if (_suppressMirrorWallpaper || !IsLoaded)
        {
            return;
        }

        _settings.Set(HeliVMS.Shared.WallWallpaper.MirrorKey(index), box.Text.Trim());
        NotifyWallWallpaperChanged();
    }

    /// <summary>桌布設定改完立刻叫主視窗重套（主視窗會一併套到每一面鏡像牆）。</summary>
    private void NotifyWallWallpaperChanged()
    {
        if (Application.Current?.MainWindow is MainWindow mw)
        {
            mw.ApplyWallWallpaper();
        }
    }

    private void OnWallWallpaperBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("Settings.WallWallpaper"),
            Filter = Localizer.T("Settings.WallWallpaperFileFilter"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        WallWallpaperBox.Text = dialog.FileName;
    }

    private void OnWallWallpaperClearClicked(object sender, RoutedEventArgs e)
    {
        // 已經是空的時候不要再寫一次設定（避免無意義的 settings.set 稽核列）。
        if (WallWallpaperBox.Text.Length == 0)
        {
            return;
        }

        WallWallpaperBox.Text = string.Empty;
    }

    /// <summary>
    /// 載入遠端節點回放設定（§30：<c>remote.playback.*</c>）。
    /// </summary>
    /// <remarks>
    /// 程式化填字／勾選會觸發 <see cref="OnRemotePlaybackChanged"/>，要抑制回寫，
    /// 否則每次打開設定中心都會多一輪 settings.set 稽核（與 <see cref="OnHwAccelChanged"/> 同一個坑）。
    /// </remarks>
    private void ReloadRemotePlayback()
    {
        _suppressRemotePlayback = true;
        try
        {
            RemotePlaybackEnabledBox.IsChecked = _settings.Get(HeliVMS.Shared.RemotePlaybackSettings.EnabledKey) == "1";
            RemotePlaybackBaseUrlBox.Text = _settings.Get(HeliVMS.Shared.RemotePlaybackSettings.BaseUrlKey) ?? string.Empty;
            RemotePlaybackApiKeyBox.Text = _settings.Get(HeliVMS.Shared.RemotePlaybackSettings.ApiKeyKey) ?? string.Empty;
        }
        finally
        {
            _suppressRemotePlayback = false;
        }
    }

    private void OnRemotePlaybackChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressRemotePlayback || !IsLoaded)
        {
            return;
        }

        _settings.Set(
            HeliVMS.Shared.RemotePlaybackSettings.EnabledKey,
            RemotePlaybackEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set(HeliVMS.Shared.RemotePlaybackSettings.BaseUrlKey, RemotePlaybackBaseUrlBox.Text.Trim());
        _settings.Set(HeliVMS.Shared.RemotePlaybackSettings.ApiKeyKey, RemotePlaybackApiKeyBox.Text.Trim());
    }

    /// <summary>載入回放方向鍵步進（§32：<c>playback.step_seconds</c>，未設定＝10 秒）。</summary>
    private void ReloadPlaybackStep()
    {
        _suppressPlaybackStep = true;
        try
        {
            var seconds = HeliVMS.Shared.PlaybackSeekSteps.Resolve(
                _settings.Get(HeliVMS.Shared.PlaybackSeekSteps.SettingKey));
            SelectLiveLimitCombo(
                PlaybackStepCombo,
                seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            _suppressPlaybackStep = false;
        }
    }

    private void OnPlaybackStepChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPlaybackStep || !IsLoaded)
        {
            return;
        }

        if (PlaybackStepCombo.SelectedItem is ComboBoxItem item && item.Tag is string tag)
        {
            _settings.Set(HeliVMS.Shared.PlaybackSeekSteps.SettingKey, tag);
        }
    }

    private void OnLangChanged(object sender, SelectionChangedEventArgs e)
    {
        // InitializeComponent 期間 SelectedIndex 變更也會走到這裡，此時具名欄位尚未
        // 全部指派；建構子稍後會自己呼叫一次 ApplyI18n，所以載入前直接略過。
        if (!IsLoaded)
        {
            return;
        }

        if (LangCombo.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is string tag)
        {
            Localizer.SetLang(_settings, tag);
            ApplyI18n();
            // 「關於」頁的文字不屬於 ApplyI18n 的範圍，切換語言時要自己重畫，
            // 否則自啟勾選框與狀態會留在上一種語言。
            FillAbout();
            if (Application.Current?.MainWindow is MainWindow mw)
            {
                mw.RefreshTitle();
            }
        }
    }

    private void OnOskToggleChanged(object sender, RoutedEventArgs e)
    {
        if (OskToggleCheck is null)
        {
            return;
        }
        Osk.Enabled = OskToggleCheck.IsChecked == true;
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SettingsNav is null || SettingsNav.SelectedItem is not ListBoxItem item)
        {
            return;
        }

        // Group headers are disabled separators; ignore accidental selection.
        if (!item.IsEnabled)
        {
            var fallback = SettingsNav.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.IsEnabled);
            if (fallback is not null)
            {
                SettingsNav.SelectedItem = fallback;
            }
            return;
        }

        var visible = item.Content as string ?? string.Empty;

        // §401：側欄「門禁」直接開啟重新設計的 AccessWindow（26 頁），選取還原到原頁面。
        // §417：舊 PageAccess 只由 AccessWindow 的「進階設定」按鈕透過 ShowLegacyAccessPage 顯示；
        // 側欄重複點「門禁」只會把已開著的 AccessWindow 帶到前景，不會開第二個視窗。
        if (visible == Localizer.T("Settings.NavAccess"))
        {
            OpenAccessWindow();
            if (_lastSettingsNavIndex >= 0
                && _lastSettingsNavIndex < SettingsNav.Items.Count
                && SettingsNav.SelectedIndex != _lastSettingsNavIndex)
            {
                SettingsNav.SelectedIndex = _lastSettingsNavIndex;
            }
            return;
        }

        _lastSettingsNavIndex = SettingsNav.SelectedIndex;
        PageGeneral.Visibility = visible == Localizer.T("Settings.NavGeneral") ? Visibility.Visible : Visibility.Collapsed;
        PageDevices.Visibility = visible == Localizer.T("Settings.NavDevices") ? Visibility.Visible : Visibility.Collapsed;
        PageStorage.Visibility = visible == Localizer.T("Settings.NavStorage") ? Visibility.Visible : Visibility.Collapsed;
        PageLicense.Visibility = visible == Localizer.T("Settings.NavLicense") ? Visibility.Visible : Visibility.Collapsed;
        PageLaunch.Visibility = visible == Localizer.T("Settings.NavLaunch") ? Visibility.Visible : Visibility.Collapsed;
        PageNotify.Visibility = visible == Localizer.T("Settings.NavNotify") ? Visibility.Visible : Visibility.Collapsed;
        PageRules.Visibility = visible == Localizer.T("Settings.NavRules") ? Visibility.Visible : Visibility.Collapsed;
        PageIo.Visibility = visible == Localizer.T("Settings.NavIo") ? Visibility.Visible : Visibility.Collapsed;
        PageAccess.Visibility = visible == Localizer.T("Settings.NavAccess") ? Visibility.Visible : Visibility.Collapsed;
        PageMap.Visibility = visible == Localizer.T("Settings.NavMap") ? Visibility.Visible : Visibility.Collapsed;
        PageUsers.Visibility = visible == Localizer.T("Settings.NavUsers") ? Visibility.Visible : Visibility.Collapsed;
        PageBackup.Visibility = visible == Localizer.T("Settings.NavBackup") ? Visibility.Visible : Visibility.Collapsed;
        PageSystem.Visibility = visible == Localizer.T("Settings.SystemTitle") ? Visibility.Visible : Visibility.Collapsed;

        if (PageGeneral.Visibility == Visibility.Visible)
        {
            ReloadExportPreferences();
        }

        // 裝置規模在切到該頁時重算：操作員剛在管理視窗加完攝影機、切回來看的就是現在的數字。
        if (PageDevices.Visibility == Visibility.Visible)
        {
            ReloadDeviceCounts();
        }

        // 地圖清單同理：在編輯器裡新增或刪除地圖後切回設定中心就會反映。
        if (PageMap.Visibility == Visibility.Visible)
        {
            ReloadMapList();
        }

        // 門禁頁（§87）：每次切進來都回到「控制器」子頁並重讀清單。
        // §195：門禁頁可見時啟動自動刷新節拍（每 10 秒重算總覽與互鎖狀態），離開頁面停掉。
        if (PageAccess.Visibility == Visibility.Visible)
        {
            ShowAccessSubPage(0);
            _accessLiveTimer.Start();
        }
        else
        {
            _accessLiveTimer.Stop();
        }
    }

    /// <summary>列出目前資料庫裡的地圖數量與名稱；沒有地圖時說「尚未建立」而不是空白。</summary>
    private void ReloadMapList()
    {
        try
        {
            var maps = _maps.ListMaps();
            MapListText.Text = maps.Count == 0
                ? Localizer.T("Settings.MapListEmpty")
                : string.Format(
                    CultureInfo.CurrentCulture,
                    Localizer.T("Settings.MapListText"),
                    maps.Count,
                    string.Join("、", maps.Select(m => m.Name)));
        }
        catch (Exception ex)
        {
            MapListText.Text = "—";
            BoundedFileLog.Append(
                Path.Combine(Path.GetTempPath(), "helivms-settings.log"),
                $"{DateTime.Now:O} map-list {ex.GetType().Name}: {ex.Message}{Environment.NewLine}",
                256 * 1024);
        }
    }

    /// <summary>
    /// 更新「目前規模」那一行（攝影機／頻道／監看群組各幾個）。
    /// 讀取失敗時顯示破折號而不是 0：0 台攝影機和讀不到索引是兩件事。
    /// </summary>
    private void ReloadDeviceCounts()
    {
        try
        {
            var devices = _devices.List().Count;
            var channels = _channels.List().Count;
            var groups = new ChannelGroupRepository(_store).List().Count;
            DeviceCountsText.Text = string.Format(
                CultureInfo.CurrentCulture,
                Localizer.T("Settings.DeviceCountsText"),
                devices, channels, groups);
        }
        catch (Exception ex)
        {
            // 這一頁只是顯示數字；讀不到索引就寫破折號，並在診斷日誌留一行，
            // 免得「0 台攝影機」被當成真的沒有攝影機。
            DeviceCountsText.Text = "—";
            BoundedFileLog.Append(
                Path.Combine(Path.GetTempPath(), "helivms-settings.log"),
                $"{DateTime.Now:O} device-counts {ex.GetType().Name}: {ex.Message}{Environment.NewLine}",
                256 * 1024);
        }
    }

    /// <summary>從設定中心開啟攝影機管理（與主視窗共用同一顆視窗；僅 admin）。</summary>
    private void OnOpenCameraManagerClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        // 傳入 ChannelManager 讓「狀態」欄能顯示各攝影機底下頻道的即時連線狀態；
        // 刪除設備會 CASCADE 刪掉其頻道，故一併把頻道異動通知帶進去。
        new CameraManagerWindow(_store, _manager, _channelsChanged) { Owner = this }.Show();
    }

    /// <summary>從設定中心開啟頻道管理（與主視窗共用同一顆視窗；僅 admin）。</summary>
    private void OnOpenChannelManagerClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        new ChannelManagerWindow(_store, _channelsChanged) { Owner = this }.Show();
    }

    /// <summary>從設定中心開啟監看群組（獨立功能；僅 admin）。</summary>
    private void OnOpenMonitorGroupsClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            return;
        }

        new MonitorGroupWindow(_store, _channelsChanged) { Owner = this }.Show();
    }

    private void ReloadBackup()
    {
        BackupEnabledBox.IsChecked = _settings.Get("backup.enabled") == "1";
        var target = _settings.Get("backup.target");
        if (!string.IsNullOrWhiteSpace(target))
        {
            BackupTargetBox.Text = target;
        }

        var interval = _settings.GetDoubleOrDefault("backup.interval_hours", 24);
        BackupIntervalBox.Text = interval > 0 ? interval.ToString(CultureInfo.InvariantCulture) : "24";
        ReloadBackupLog();
        ReloadSettingsVersions();
    }

    /// <summary>將備份設定（啟用/目標/間隔）寫入 app_settings；參數不合法時回傳 false。</summary>
    private bool SaveBackupSettings()
    {
        _settings.Set("backup.enabled", BackupEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set("backup.target", BackupTargetBox.Text.Trim());
        if (!double.TryParse(BackupIntervalBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval) ||
            interval <= 0)
        {
            BackupStatusText.Text = Localizer.T("Settings.BackupIntervalInvalid");
            return false;
        }

        _settings.Set("backup.interval_hours", interval.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>把所有設定表匯出成一個 JSON（資料根不動，只讀印到檔）。</summary>
    private void OnConfigExportClicked(object sender, RoutedEventArgs e)
    {
        // 匯出檔含憑證材料（SMTP／MQTT 密碼的 DPAPI 密文、API Key），與匯入同樣限管理員。
        if (!VersionRequireAdmin())
        {
            return;
        }

        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = Localizer.T("Settings.ConfigExportTitle"),
                FileName = $"helivms-settings-{DateTime.Now:yyyyMMdd-HHmmss}.json",
                Filter = "JSON (*.json)|*.json",
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            new SettingsBackupService(_store!, AppVersionText()).ExportTo(dialog.FileName);
            ConfigXferStatus.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T("Settings.ConfigExportDone"),
                dialog.FileName);
        }
        catch (Exception ex)
        {
            ConfigXferStatus.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T("Settings.ConfigFailed"),
                ex.Message);
        }
    }

    /// <summary>
    /// 匯入設定檔：先顯示摘要確認，套用後問是否重啟。
    /// 重啟是必要的：語系、Web 埠、錄影磁碟、通知…都在啟動時載入生效，
    /// 不重啟的話介面看起來改了、實際行為還是舊的。
    /// </summary>
    private void OnConfigImportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = Localizer.T("Settings.ConfigImportTitle"),
                Filter = "JSON (*.json)|*.json",
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            if (!VersionRequireAdmin())
            {
                return;
            }

            var service = new SettingsBackupService(_store!, AppVersionText());
            var summary = service.ReadSummary(dialog.FileName);
            var counts = string.Join(", ", summary.Counts.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}={kv.Value}"));
            var confirm = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T("Settings.ConfigImportConfirm"),
                summary.Version,
                summary.CreatedUtc,
                counts);
            if (MessageBox.Show(this, confirm, Localizer.T("Settings.ConfigImportTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            {
                return;
            }

            // 匯入前自動快照 app_settings：匯錯檔也能從版本清單一鍵回到匯入前。
            _settings.Snapshot("設定檔匯入前自動快照");
            service.ImportFrom(dialog.FileName);
            ConfigXferStatus.Text = Localizer.T("Settings.ConfigImportDone");

            if (MessageBox.Show(this, Localizer.T("Settings.ConfigRestartAsk"), Localizer.T("Settings.ConfigImportTitle"),
                    MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                App.RestartOnExit = true;
                MainWindow.Current?.Close();   // 走既有收尾序列，不硬殺行程。
            }
        }
        catch (Exception ex)
        {
            ConfigXferStatus.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                Localizer.T("Settings.ConfigFailed"),
                ex.Message);
        }
    }

    /// <summary>程式版本（匯出檔記錄用）。</summary>
    private static string AppVersionText()
        => System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";


    /// <summary>資料庫維護（§247）：把輸入框的「保留自」轉成 UTC；空白＝不指定（全部清除）。</summary>
    private bool TryDbMaintBeforeUtc(out DateTime? beforeUtc)
    {
        beforeUtc = null;
        var text = DbMaintBeforeBox.Text.Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (!DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var parsed))
        {
            DbMaintStatus.Text = Localizer.T("Settings.DbMaintBadTime");
            return false;
        }

        beforeUtc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        return true;
    }

    private void OnDbMaintSummaryClicked(object sender, RoutedEventArgs e)
    {
        var s = _dbMaint.Summary();
        DbMaintStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.DbMaintSummaryText"),
            s.DoorEvents,
            s.AuditEntries,
            s.DatabaseBytes);
    }

    private void OnDbMaintClearEventsClicked(object sender, RoutedEventArgs e)
    {
        if (!TryDbMaintBeforeUtc(out var before))
        {
            return;
        }

        var deleted = _dbMaint.ClearDoorEvents(before);
        DbMaintStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DbMaintClearDone"), deleted);
    }

    private void OnDbMaintClearHistoryClicked(object sender, RoutedEventArgs e)
    {
        if (!TryDbMaintBeforeUtc(out var before))
        {
            return;
        }

        var deleted = _dbMaint.ClearAuditLog(before);
        DbMaintStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DbMaintClearDone"), deleted);
    }

    private void OnDbMaintVacuumClicked(object sender, RoutedEventArgs e)
    {
        var result = _dbMaint.Vacuum();
        DbMaintStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.DbMaintVacuumDone"),
            result.BeforeBytes,
            result.AfterBytes);
    }

    private void OnDbMaintExportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = Localizer.T("Settings.DbMaintExport"),
                FileName = $"door-events-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                Filter = "CSV (*.csv)|*.csv",
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            var csv = _dbMaint.ExportDoorEventsCsv();
            File.WriteAllText(dialog.FileName, csv, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            DbMaintStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DbMaintExportDone"), dialog.FileName);
        }
        catch (Exception ex)
        {
            DbMaintStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DbMaintFailed"), ex.Message);
        }
    }

    private static string DbMaintReportText(DoorEventImportReport report)
        => string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.DbMaintImportDone"),
            report.Total,
            report.Valid,
            report.Invalid,
            report.Duplicates,
            report.Imported);

    private void OnDbMaintImportClicked(object sender, RoutedEventArgs e)
    {
        var report = _dbMaint.ImportDoorEventsCsv(DbMaintCsvBox.Text, DbMaintDryRunCheck.IsChecked == true);
        DbMaintStatus.Text = DbMaintReportText(report)
            + (report.Errors.Count > 0 ? " " + string.Join(" / ", report.Errors) : string.Empty);
    }

    private void OnDbMaintLegacyImportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var report = _dbMaint.ImportLegacyDatabase(DbMaintLegacyPathBox.Text, DbMaintLegacyDryRunCheck.IsChecked == true);
            DbMaintStatus.Text = DbMaintReportText(report)
                + (report.Errors.Count > 0 ? " " + string.Join(" / ", report.Errors) : string.Empty);
        }
        catch (ArgumentException ex)
        {
            DbMaintStatus.Text = ex.Message;
        }
    }

    private void OnSaveBackupClicked(object sender, RoutedEventArgs e)
    {
        if (SaveBackupSettings())
        {
            BackupStatusText.Text = Localizer.T("Settings.SettingsSaved");
        }
    }

    /// <summary>載入分享服務設定（M51，§14.7 #4）。</summary>
    private void ReloadShare()
    {
        ShareEnabledBox.IsChecked = _settings.Get(ShareHost.EnabledKey) == "1";
        SharePortBox.Text = _settings.Get(ShareHost.PortKey) ?? ShareHost.DefaultPort.ToString(CultureInfo.InvariantCulture);
        ShareBaseUrlBox.Text = _settings.Get(ShareHost.BaseUrlKey) ?? string.Empty;
        ShareServiceStatusText.Text = _shareHost?.IsRunning == true
            ? string.Format(Localizer.T("Settings.ShareRunning"), _shareHost.Port)
            : Localizer.T("Settings.ShareStopped");
    }

    /// <summary>儲存並即時套用分享服務設定（M51，§14.7 #4）。</summary>
    private void OnApplyShareClicked(object sender, RoutedEventArgs e)
    {
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.Remote))
        {
            ShareServiceStatusText.Text = gate.DenialMessage(LicenseFeatures.Remote);
            return;
        }

        if (!int.TryParse(SharePortBox.Text, out var port) || port is <= 0 or > 65535)
        {
            ShareServiceStatusText.Text = Localizer.T("Settings.SharePortInvalid");
            return;
        }

        _settings.Set(ShareHost.EnabledKey, ShareEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set(ShareHost.PortKey, port.ToString(CultureInfo.InvariantCulture));
        _settings.Set(ShareHost.BaseUrlKey, ShareBaseUrlBox.Text.Trim());

        ShareServiceStatusText.Text = _shareHost is null
            ? Localizer.T("Settings.ShareSavedNextStart")
            : _shareHost.ApplySettings(_settings);
    }

    /// <summary>載入「網路」頁設定：內嵌 Web 服務（M305）與 NTP 對時（M305／引擎 M68）。</summary>
    private void ReloadNetwork()
    {
        WebEnabledBox.IsChecked = _settings.Get(WebHost.EnabledKey) == "1";
        WebPortBox.Text = _settings.Get(WebHost.PortKey) ?? WebHost.DefaultPort.ToString(CultureInfo.InvariantCulture);
        WebAllowNoKeyBox.IsChecked = _settings.Get(WebHost.AllowNoKeyKey) == "1";
        WebAllowLanBox.IsChecked = _settings.Get(WebHost.AllowLanKey) == "1";
        ShowLanDenial(WebBindPolicy.Resolve(
            WebAllowLanBox.IsChecked == true,
            _settings.Get(WebHost.AllowNoKeyKey)));

        // 狀態列要寫「怎麼連」而不是只有埠號：操作員的需求是「在辦公室連進來」，
        // 而那個句子裡唯一缺的就是主機名稱。
        WebServiceStatusText.Text = _webHost?.IsRunning == true
            ? (_webHost.AllowLan
                ? string.Format(Localizer.T("Settings.WebRunningLan"), WebHost.LanUrl(_webHost.Port))
                : string.Format(Localizer.T("Settings.WebRunning"), _webHost.Port))
            : Localizer.T("Settings.WebStopped");

        QctekEnabledBox.IsChecked = _settings.Get(QctekCompatHost.EnabledKey) == "1";
        QctekPortBox.Text = _settings.Get(QctekCompatHost.PortKey)
            ?? QctekCompatHost.DefaultPort.ToString(CultureInfo.InvariantCulture);
        var _qae = _settings.Get(QctekCompatHost.AlarmEnabledKey) == "1";
        var _qah = _settings.Get(QctekCompatHost.AlarmHostKey) ?? string.Empty;
        var _qap = _settings.Get(QctekCompatHost.AlarmPortKey) ?? string.Empty;
        QctekStatusText.Text = _qctekHost?.IsRunning == true
            ? string.Format(Localizer.T("Settings.QctekRunning"), _qctekHost.Port)
            : Localizer.T("Settings.QctekStopped");
        /* alarm status merged */

        NtpEnabledBox.IsChecked = _settings.Get(NtpSync.EnabledKey) == "1";
        NtpServerBox.Text = NtpSync.ReadServer(_settings);
        var last = NtpSync.ReadLast(_settings);
        NtpStatusText.Text = last is { } value
            ? string.Format(Localizer.T("Settings.NtpLastSync"), value.ServerUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), value.OffsetMs)
            : Localizer.T("Settings.NtpNeverSynced");

        // 服務狀態是非同步查詢（跑一次 sc.exe），不卡載入；查完自己填狀態列。
        _ = RefreshAgentServiceStatusAsync();
    }

    /// <summary>儲存並即時套用內嵌 Web 服務設定（M305）。</summary>
    private void OnApplyWebClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(WebPortBox.Text, out var port) || port is <= 0 or > 65535)
        {
            WebServiceStatusText.Text = Localizer.T("Settings.WebPortInvalid");
            return;
        }

        _settings.Set(WebHost.EnabledKey, WebEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set(WebHost.PortKey, port.ToString(CultureInfo.InvariantCulture));
        _settings.Set(WebHost.AllowNoKeyKey, WebAllowNoKeyBox.IsChecked == true ? "1" : "0");

        // 政策判定只有一份（WebBindPolicy）：設定頁與真正啟動 Kestrel 的那一段都問它，
        // 兩邊各寫一份條件遲早漂移，而漂移的方向是「畫面說可以、實際上沒開」。
        var allowNoKeyStored = _settings.Get(WebHost.AllowNoKeyKey);
        var bind = WebBindPolicy.Resolve(WebAllowLanBox.IsChecked == true, allowNoKeyStored);
        _settings.Set(WebHost.AllowLanKey, bind.AllowLan ? "1" : "0");
        ShowLanDenial(bind);

        if (_network is not null)
        {
            // 走協調者：兩個服務可能剛好同埠（QCC 連的就是 Web 埠），此時公開埠要
            // 讓給多工器。這裡必須一次重算兩邊，並把兩條狀態列一起刷新——只更新
            // 「Web」那一條會讓另一條繼續寫著舊的埠或「已停止」。
            var result = _network.Apply(_settings);
            WebServiceStatusText.Text = result.Web;
            QctekStatusText.Text = result.Qctek;
            /* alarm status merged */
            return;
        }

        WebServiceStatusText.Text = _webHost is null
            ? Localizer.T("Settings.WebSavedNextStart")
            : _webHost.ApplySettings(_settings);
    }

    /// <summary>
    /// 把「開放區域網路」被擋下來的原因亮在勾選框下面（沒有被擋就收起來）。
    /// </summary>
    /// <remarks>
    /// 這一句是必要的：勾選框還勾著、狀態列卻只寫「執行中」，操作員會以為已經開放，
    /// 然後在辦公室一直試同一個網址——而且找不到任何線索。訊息裡必須寫出「要改什麼」。
    /// </remarks>
    private void ShowLanDenial(WebBindDecision decision)
    {
        if (decision.Denial == WebBindDenial.None)
        {
            WebAllowLanDeniedText.Visibility = Visibility.Collapsed;
            WebAllowLanDeniedText.Text = string.Empty;
            return;
        }

        WebAllowLanDeniedText.Text = decision.Denial switch
        {
            WebBindDenial.NoKey => Localizer.T("Settings.WebLanNeedsKey"),
            // 新增拒絕原因時一定要留這條：少了它，未來的成員會編譯失敗才知道（CS8524），
            // 而在此之前畫面會顯示一句空字串——比說錯更糟。
            _ => Localizer.T("Settings.WebLanDenied"),
        };
        WebAllowLanDeniedText.Visibility = Visibility.Visible;
    }

    /// <summary>警報回報狀態文字（載入與套用共用同一份組合，避免兩處漂移）。</summary>
    private string AlarmStatusText()
        => _qctekHost?.IsAlarmReporting == true
            ? string.Format(Localizer.T("Settings.QctekAlarmRunning"), _qctekHost.AlarmTarget)
            : Localizer.T("Settings.QctekAlarmStopped");

    /// <summary>儲存並即時套用 QCTek CMS 相容服務設定（M2c）與警報回報（M3b）。</summary>
    private void OnApplyQctekClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(QctekPortBox.Text, out var port) || port is <= 0 or > 65535)
        {
            QctekStatusText.Text = Localizer.T("Settings.QctekPortInvalid");
            return;
        }

        var alarmEnabled = _settings.Get(QctekCompatHost.AlarmEnabledKey) == "1";
        var alarmHost = _settings.Get(QctekCompatHost.AlarmHostKey) ?? string.Empty;
        if (alarmEnabled
            && (alarmHost.Length == 0
                || !int.TryParse(_settings.Get(QctekCompatHost.AlarmPortKey) ?? "", out var alarmPort)
                || alarmPort is <= 0 or > 65535))
        {
            QctekStatusText.Text = Localizer.T("Settings.QctekAlarmInvalid");
            return;
        }

        _settings.Set(QctekCompatHost.EnabledKey, QctekEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set(QctekCompatHost.PortKey, port.ToString(CultureInfo.InvariantCulture));
        _settings.Set(QctekCompatHost.AlarmEnabledKey, alarmEnabled ? "1" : "0");
        _settings.Set(QctekCompatHost.AlarmHostKey, alarmHost);
        _settings.Set(QctekCompatHost.AlarmPortKey, _settings.Get(QctekCompatHost.AlarmPortKey) ?? string.Empty);

        if (_network is not null)
        {
            // 與 Web 那一顆共用同一個協調者：相容服務的埠可能正好等於 Web 埠，
            // 這時順序（誰先讓出公開埠）比個別套用重要。兩條狀態列一起刷新。
            var result = _network.Apply(_settings);
            WebServiceStatusText.Text = result.Web;
            QctekStatusText.Text = result.Qctek;
            /* alarm status merged */
            return;
        }

        if (_qctekHost is null)
        {
            QctekStatusText.Text = Localizer.T("Settings.QctekSavedNextStart");
            /* alarm status merged */
        }
        else
        {
            QctekStatusText.Text = _qctekHost.ApplySettings(_settings);
            /* alarm status merged */
        }
    }

    private void OnApplyNtpClicked(object sender, RoutedEventArgs e)
    {
        _settings.Set(NtpSync.EnabledKey, NtpEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set(NtpSync.ServerKey, NtpServerBox.Text.Trim());
        NtpStatusText.Text = Localizer.T("Settings.Saved");
    }

    private void OnNtpSyncNowClicked(object sender, RoutedEventArgs e) => OnNtpSyncClicked(sender, e);

    /// <summary>立即向 NTP 伺服器對時：查詢、記錄，並盡力校正系統時鐘（M305）。</summary>
    private async void OnNtpSyncClicked(object sender, RoutedEventArgs e)
    {
        var server = NtpServerBox.Text.Trim();
        _settings.Set(NtpSync.EnabledKey, NtpEnabledBox.IsChecked == true ? "1" : "0");
        _settings.Set(NtpSync.ServerKey, server);

        NtpSyncButton.IsEnabled = false;
        NtpStatusText.Text = Localizer.T("Settings.NtpSyncing");
        try
        {
            var outcome = await NtpSync.SyncAsync(_settings, server);
            if (!outcome.Ok)
            {
                NtpStatusText.Text = Localizer.T("Settings.NtpSyncFailed");
                return;
            }

            // 無權限就地調整系統時鐘不算失敗：偏移量仍然有用，且已改請 Agent 服務代為校時；
            // 明確告訴操作員目前是哪一種結果，而不是丟一句看不懂的 Win32 訊息。
            var clock = outcome.ClockSet
                ? Localizer.T("Settings.NtpClockSet")
                : outcome.ServiceRequested
                    ? Localizer.T("Settings.NtpClockSetDelegated")
                    : string.Format(Localizer.T("Settings.NtpClockSetDenied"), outcome.Error ?? string.Empty);
            NtpStatusText.Text = string.Format(
                Localizer.T("Settings.NtpSynced"),
                (long)outcome.Offset.TotalMilliseconds,
                outcome.RoundTrip.TotalMilliseconds,
                outcome.Stratum,
                clock);
        }
        finally
        {
            NtpSyncButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// Windows 服務（<c>HeliVMS.Agent</c>）的安裝／卸載／啟停（2-2）。
    /// </summary>
    /// <remarks>
    /// 「切換誰錄」就是啟動／停止服務，沒有第三個開關：錄影由
    /// <c>RecordingOwnershipCoordinator</c> 的單列租約仲裁，服務（優先序 2）一啟動就搶下桌面（1）
    /// 的租約，桌面退為待命；服務停止後租約過期，桌面下一輪調和（30 秒）就接管。
    /// 安裝與卸載需要管理員權限——非管理員時 <c>sc.exe</c> 回 5，這裡把代碼與原因一起顯示。
    /// </remarks>
    private async void OnInstallAgentServiceClicked(object sender, RoutedEventArgs e)
    {
        var exe = AgentServiceExecutablePath();
        if (!File.Exists(exe))
        {
            // 沒有 Agent 執行檔就別建服務：sc create 會成功，但啟動時才回「檔案不存在」（error 2），
            // 操作員看到的是一條裝好卻起不來的服務，而設定中心只說「服務已安裝」。
            AgentServiceStatusText.Text = Localizer.T("Settings.AgentServiceAgentMissing");
            return;
        }

        await RunAgentServiceCommandAsync(
            AgentServicePlan.InstallArgs(exe),
            "Settings.AgentServiceInstalled");
    }

    private async void OnUninstallAgentServiceClicked(object sender, RoutedEventArgs e)
    {
        // 對執行中的服務直接 sc delete 只會「標記為刪除」：服務其實還在跑，而 sc query 已經回 1060，
        // 設定中心就再也停不掉它（現場 2026-12-16：卸載後服務行程還在錄，停止時又漏出孤兒 ffmpeg）。
        // 先要求停止（已停止／未安裝時只會回 1062／1060，忽略），再刪除。
        var state = await AgentServiceControl.QueryAsync();
        if (state is AgentServiceState.Running or AgentServiceState.Pending)
        {
            await AgentServiceControl.RunAsync(AgentServicePlan.StopArgs());
            await Task.Delay(2000);
        }

        await RunAgentServiceCommandAsync(AgentServicePlan.UninstallArgs(), "Settings.AgentServiceUninstalled");
    }

    private async void OnStartAgentServiceClicked(object sender, RoutedEventArgs e)
        => await RunAgentServiceCommandAsync(AgentServicePlan.StartArgs(), "Settings.AgentServiceStarted");

    private async void OnStopAgentServiceClicked(object sender, RoutedEventArgs e)
        => await RunAgentServiceCommandAsync(AgentServicePlan.StopArgs(), "Settings.AgentServiceStopDone");

    private async void OnRefreshAgentServiceClicked(object sender, RoutedEventArgs e)
        => await RefreshAgentServiceStatusAsync();

    /// <summary>服務執行檔：與桌面同一個發佈目錄的 <c>HeliVMS.Agent.exe</c>，或發佈腳本放在
    /// <c>agent\</c> 子資料夾的那一份（`scripts/publish-desktop.ps1`）。</summary>
    private static string AgentServiceExecutablePath()
    {
        var direct = Path.Combine(AppContext.BaseDirectory, "HeliVMS.Agent.exe");
        if (File.Exists(direct))
        {
            return direct;
        }

        var bundled = Path.Combine(AppContext.BaseDirectory, "agent", "HeliVMS.Agent.exe");
        return File.Exists(bundled) ? bundled : direct;
    }

    private async Task RunAgentServiceCommandAsync(IReadOnlyList<string> args, string doneKey)
    {
        var (exitCode, output) = await AgentServiceControl.RunAsync(args);
        var failure = AgentServicePlan.ClassifyExitCode(exitCode);
        var message = failure switch
        {
            AgentServiceFailure.None => Localizer.T(doneKey),
            // UAC 按了「否」：是取消，不是失敗——不要嚇操作員說「失敗（代碼 1223）」。
            AgentServiceFailure.Cancelled => Localizer.T("Settings.AgentServiceCancelled"),
            // 已經在執行中（1056）／已經停止（1062）：狀態本來就是那樣，不是失敗。
            AgentServiceFailure.AlreadyRunning => Localizer.T("Settings.AgentServiceAlreadyRunning"),
            AgentServiceFailure.NotRunning => Localizer.T("Settings.AgentServiceAlreadyStopped"),
            AgentServiceFailure.AccessDenied => string.Format(
                Localizer.T("Settings.AgentServiceFailed"),
                exitCode,
                Localizer.T("Settings.AgentServiceNeedAdmin")),
            // 提升後的行程無法重新導向輸出：沒有訊息時只寫代碼，不要把空字串接成「失敗（代碼 5）：」。
            _ => string.IsNullOrWhiteSpace(output)
                ? string.Format(Localizer.T("Settings.AgentServiceFailedNoDetail"), exitCode)
                : string.Format(Localizer.T("Settings.AgentServiceFailed"), exitCode, output),
        };

        await RefreshAgentServiceStatusAsync(message);
    }

    /// <summary>查服務狀態並寫進狀態列；<paramref name="prefix"/> 有值時接在前面（剛執行完的結果）。</summary>
    private async Task RefreshAgentServiceStatusAsync(string? prefix = null)
    {
        var state = await AgentServiceControl.QueryAsync();
        var status = Localizer.T(AgentServicePlan.StatusKey(state));

        // 已安裝時順便比對服務指到的執行檔是不是目前這份程式附的 Agent。
        // 換過發佈目錄、或用舊目錄的副本裝過服務之後，服務會一直跑舊版本，而畫面只說「執行中」。
        if (state is AgentServiceState.Running or AgentServiceState.Stopped)
        {
            var expected = AgentServiceExecutablePath();
            var installed = await AgentServiceControl.QueryBinaryPathAsync();
            if (File.Exists(expected) && AgentServicePlan.IsDifferentExecutable(installed, expected))
            {
                status += " · " + string.Format(Localizer.T("Settings.AgentServicePathMismatch"), installed);
            }
        }

        AgentServiceStatusText.Text = prefix is null ? status : $"{prefix} · {status}";
    }

    private void OnBackupBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("Settings.ChooseBackupTarget") };
        if (dlg.ShowDialog() == true)
        {
            BackupTargetBox.Text = dlg.FolderName;
            BackupStatusText.Text = "";
        }
    }

    private async void OnBackupNowClicked(object sender, RoutedEventArgs e)
    {
        if (!SaveBackupSettings())
        {
            return;
        }

        var target = BackupTargetBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            BackupStatusText.Text = Localizer.T("Settings.BackupTargetRequired");
            return;
        }

        BackupNowButton.IsEnabled = false;
        BackupStatusText.Text = Localizer.T("Settings.BackupRunning");
        try
        {
            var result = await Task.Run(() => new BackupService(_store).Run(_recordingsRoot, target));
            BackupStatusText.Text = result.Failed == 0
                ? string.Format(Localizer.T("Settings.BackupDoneOk"), result.Scanned, result.Copied, FormatBytes(result.CopiedBytes))
                : string.Format(Localizer.T("Settings.BackupDoneFail"), result.Scanned, result.Copied, result.Failed);
        }
        catch (Exception ex)
        {
            BackupStatusText.Text = string.Format(Localizer.T("Settings.BackupFailed"), ex.Message);
        }
        finally
        {
            BackupNowButton.IsEnabled = true;
            ReloadBackupLog();
        }
    }

    private void ReloadBackupLog()
    {
        var runs = new BackupRepository(_store).ListRuns(targetRoot: null, take: 20);
        BackupLogList.ItemsSource = runs.Select(r => new BackupRow(
            r.RunAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            r.TargetRoot,
            r.CopiedCount.ToString(CultureInfo.InvariantCulture),
            r.FailedCount.ToString(CultureInfo.InvariantCulture),
            r.CheckpointUtc.HasValue ? Localizer.T("Settings.Yes") : Localizer.T("Settings.No"))).ToList();
    }

    // ---------- 設定版本快照與回滾（M308，§9.5） ----------

    /// <summary>重新載入設定版本清單（新到舊，最多 20 筆）。</summary>
    private void ReloadSettingsVersions()
    {
        SettingsVersionList.ItemsSource = _settings.ListVersions(20)
            .Select(v => new VersionRow(
                v.Id,
                v.CreatedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                v.KeyCount.ToString(CultureInfo.InvariantCulture),
                string.IsNullOrWhiteSpace(v.Reason) ? Localizer.T("Settings.VersionNoReason") : v.Reason,
                v.Actor))
            .ToList();
    }

    /// <summary>設定版本的破壞性操作需管理員；非管理員時在版本區狀態列說明。</summary>
    private bool VersionRequireAdmin()
    {
        if (SessionContext.IsAdmin)
        {
            return true;
        }

        SettingsVersionStatusText.Text = Localizer.T("Settings.AdminOnly");
        return false;
    }

    private long? SelectedVersionId()
        => SettingsVersionList.SelectedItem is VersionRow row ? row.Id : null;

    private void OnSnapshotSettingsClicked(object sender, RoutedEventArgs e)
    {
        if (!VersionRequireAdmin())
        {
            return;
        }

        _settings.Snapshot(Localizer.T("Settings.VersionManualReason"));
        ReloadSettingsVersions();
        SettingsVersionStatusText.Text = Localizer.T("Settings.VersionSnapshotDone");
    }

    private void OnRestoreSettingsClicked(object sender, RoutedEventArgs e)
    {
        if (!VersionRequireAdmin())
        {
            return;
        }

        var id = SelectedVersionId();
        if (id is null)
        {
            SettingsVersionStatusText.Text = Localizer.T("Settings.VersionSelectFirst");
            return;
        }

        if (MessageBox.Show(this, Localizer.T("Settings.VersionRestoreConfirm"),
                Localizer.T("Settings.VersionRestore"), MessageBoxButton.OKCancel, MessageBoxImage.Warning)
            != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            // 還原前先自動快照：還原到錯的版本時仍能退回。
            _settings.Snapshot(Localizer.T("Settings.VersionPreRestoreReason"));
            _settings.Restore(id.Value);
            ReloadBackup();
            SettingsVersionStatusText.Text = Localizer.T("Settings.VersionRestoreDone");
        }
        catch (Exception ex)
        {
            SettingsVersionStatusText.Text = string.Format(Localizer.T("Settings.VersionFailed"), ex.Message);
        }
    }

    // ---------- 異地備援複製（M55，§4.4 異地） ----------

    private const string OffsiteEnabledKey = "offsite.enabled";
    private const string OffsiteSourceKey = "offsite.source";
    private const string OffsiteDestKey = "offsite.destination";
    private const string OffsiteIntervalKey = "offsite.interval_minutes";
    private const int DefaultOffsiteIntervalMinutes = 1440;
    private readonly OffsiteReplicationRepository _offsite = null!;

    /// <summary>載入異地複製設定（app_settings＋offsite_jobs）。</summary>
    private void ReloadOffsite()
    {
        OffsiteEnabledBox.IsChecked = _settings.Get(OffsiteEnabledKey) == "1";
        var source = _settings.Get(OffsiteSourceKey);
        if (!string.IsNullOrWhiteSpace(source))
        {
            OffsiteSourceBox.Text = source;
        }

        var dest = _settings.Get(OffsiteDestKey);
        if (!string.IsNullOrWhiteSpace(dest))
        {
            OffsiteDestBox.Text = dest;
        }

        var interval = (int)_settings.GetDoubleOrDefault(OffsiteIntervalKey, DefaultOffsiteIntervalMinutes);
        OffsiteIntervalBox.Text = interval > 0 ? interval.ToString(CultureInfo.InvariantCulture) : DefaultOffsiteIntervalMinutes.ToString(CultureInfo.InvariantCulture);
        ReloadOffsiteStatus();
    }

    /// <summary>刷新異地複製狀態列（最後執行／結果／連續失敗）。</summary>
    private void ReloadOffsiteStatus()
    {
        var job = _offsite.List().FirstOrDefault();
        if (job is null)
        {
            OffsiteStatusText.Text = Localizer.T("Settings.OffsiteNone");
            return;
        }

        var runAt = job.LastRunUtc.HasValue
            ? job.LastRunUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : Localizer.T("Settings.OffsiteNever");
        var result = job.LastResult ?? "—";
        var error = job.LastError is null ? "" : string.Format(Localizer.T("Settings.OffsiteErrorSuffix"), job.LastError);
        OffsiteStatusText.Text = string.Format(
            Localizer.T("Settings.OffsiteStatus"),
            result,
            runAt,
            job.ConsecutiveFailures,
            error,
            job.SourcePath,
            job.DestinationPath);
    }

    private void OnOffsiteBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = (sender as Button)?.Tag as string == "destination" ? Localizer.T("Settings.ChooseOffsiteTarget") : Localizer.T("Settings.ChooseOffsiteSource")
        };
        if (dlg.ShowDialog() != true)
        {
            return;
        }

        if ((sender as Button)?.Tag as string == "destination")
        {
            OffsiteDestBox.Text = dlg.FolderName;
        }
        else
        {
            OffsiteSourceBox.Text = dlg.FolderName;
        }

        OffsiteStatusText.Text = "";
    }

    private bool SaveOffsiteSettings()
    {
        if (!int.TryParse(OffsiteIntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval) ||
            interval <= 0)
        {
            OffsiteStatusText.Text = Localizer.T("Settings.OffsiteIntervalInvalid");
            return false;
        }

        var source = OffsiteSourceBox.Text.Trim();
        var dest = OffsiteDestBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(dest))
        {
            OffsiteStatusText.Text = Localizer.T("Settings.OffsiteBothRequired");
            return false;
        }

        var enabled = OffsiteEnabledBox.IsChecked == true;
        _settings.Set(OffsiteEnabledKey, enabled ? "1" : "0");
        _settings.Set(OffsiteSourceKey, source);
        _settings.Set(OffsiteDestKey, dest);
        _settings.Set(OffsiteIntervalKey, interval.ToString(CultureInfo.InvariantCulture));
        _offsite.Upsert(source, dest, interval, enabled);
        ReloadOffsiteStatus();
        return true;
    }

    private void OnSaveOffsiteClicked(object sender, RoutedEventArgs e)
    {
        if (SaveOffsiteSettings())
        {
            OffsiteStatusText.Text += " " + Localizer.T("Settings.SettingsSaved");
        }
        else
        {
            ReloadOffsiteStatus();
        }
    }

    private async void OnOffsiteRunNowClicked(object sender, RoutedEventArgs e)
    {
        if (!SaveOffsiteSettings())
        {
            return;
        }

        var job = _offsite.List().FirstOrDefault();
        if (job is null)
        {
            OffsiteStatusText.Text = Localizer.T("Settings.OffsiteJobMissing");
            return;
        }

        OffsiteRunNowButton.IsEnabled = false;
        OffsiteStatusText.Text = Localizer.T("Settings.OffsiteRunning");
        try
        {
            var ok = await Task.Run(() => new OffsiteReplicationService(_offsite).RunOnce(job.Id));
            OffsiteStatusText.Text = ok
                ? Localizer.T("Settings.OffsiteDone")
                : string.Format(Localizer.T("Settings.OffsiteFailed"), _offsite.List().FirstOrDefault()?.LastError);
        }
        catch (Exception ex)
        {
            OffsiteStatusText.Text = string.Format(Localizer.T("Settings.OffsiteFailed"), ex.Message);
        }
        finally
        {
            OffsiteRunNowButton.IsEnabled = true;
            ReloadOffsiteStatus();
        }
    }

    private void ReloadRules()
    {
        RuleChannelCombo.Items.Clear();
        RuleChannelCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.RuleAny"), Tag = null });
        foreach (var c in new ChannelRepository(_store).List())
        {
            RuleChannelCombo.Items.Add(new ComboBoxItem { Content = $"{c.Name}（#{c.Id}）", Tag = c.Id });
        }

        RuleChannelCombo.SelectedIndex = 0;

        RuleList.ItemsSource = _rules.ListAll().Select(r => new RuleRow(
            r.Id,
            r.Name,
            r.EventType ?? Localizer.T("Settings.RuleAny"),
            r.ChannelId is { } cid ? $"#{cid}" : Localizer.T("Settings.RuleAny"),
            r.Keyword ?? Localizer.T("Settings.RuleAny"),
            r.MatchEventTypes ?? Localizer.T("Settings.All"),
            r.FrameMinutes > 0 ? string.Format(Localizer.T("Settings.RuleAggWindow"), r.FrameMinutes, r.MinEventsInWindow) : Localizer.T("Settings.RulePerItem"),
            FormatRuleChannels(r.Channels),
            r.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"))).ToList();
    }

    /// <summary>M39：載入遮蔽偵測開關（app_settings `detect.tamper.enabled`）。</summary>
    private void ReloadTamper()
    {
        TamperEnabledBox.IsChecked = string.Equals(_settings.Get(TamperKey), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>M39：切換即寫入 app_settings（重新連線頻道後生效）。ai 旗標限定（M218）。</summary>
    private void OnTamperToggled(object sender, RoutedEventArgs e)
    {
        // TamperEnabledBox 以 ai 旗標隱藏（M209／§19.4）；藏了還得擋 handler。
        // 未授權時只把勾選復原、不覆寫既有設定，避免連設定頁都會改壞已存的設定值。
        if (!new LicenseUiGate(_store).Allows(LicenseFeatures.Ai))
        {
            if (TamperEnabledBox.IsChecked == true)
            {
                TamperEnabledBox.IsChecked = false;
            }

            return;
        }

        _settings.Set(TamperKey, TamperEnabledBox.IsChecked == true ? "true" : "false");
    }

    private IoDeviceRow? SelectedIoDevice => IoDeviceList.SelectedItem as IoDeviceRow;

    /// <summary>
    /// 程式自己改「機型」下拉時不要順手把點數改回預設值。
    /// </summary>
    /// <remarks>
    /// 同 <c>_suppressSelectionReload</c> 的理由：<see cref="ReloadIo"/> 會重建清單，而重建的
    /// 副作用（<c>SelectionChanged</c>）不該覆蓋操作員剛填好的 16DI／0DO。少了這個旗標，
    /// 症狀是「填好點數、按新增、清單一重載點數又變回 8」——而模組已經用 8 點建好了。
    /// </remarks>
    private bool _suppressIoModelChanged;

    /// <summary>子頁按鈕自己改方向下拉時不要再觸發一次清單重載。</summary>
    private bool _suppressIoContactFilter;

    /// <summary>
    /// IO 頁四個子頁：輸入接點／輸出接點／管理設備／連動規則。底下的「已連接的設備」表格永遠可見，
    /// 這樣操作員在任何子頁都能看到選了哪顆模組、它有沒有連上。
    /// </summary>
    private sealed record AccessDeviceRow(long Id, string Name, string Endpoint, int Poll, string Enabled, string Heartbeat);

    private sealed record AccessLoginRecordRow(string Time, string CardNo, string Direction, string DoorNo);

    private sealed record AccessDoorRow(long Id, string Device, string Address, string Name, string Direction, string Enabled, string Heartbeat);

    private sealed record AccessSwitchCardRow(long Id, string Time, string Mode, string Weekday, string Enabled);

    private sealed record AccessDepartmentRow(long Id, string Name);

    private sealed record AccessAlarmTzRow(long Id, string TzNo, string Data1, string Data2, int Duration);

    private sealed record AccessPersonDoorRow(long Id, string CardNo, string DoorNo, string Mode);

    private sealed record AccessBlockCardRow(long Id, string StartCard, string EndCard, string CardCount, string Enabled);

    private sealed record AccessElevatorRow(long Id, string ElevatorNo, string Name, string Access, string UploadCode);

    private sealed record AccessAutoClassRow(long Id, string Code, string Start, string End, string Weekday, string Enabled, string Line);

    private sealed record AccessReaderInquiryRowModel(string CardNo, string EmployeeName, string EmpId, string Department, string Mode, string Door, string Device);

    private sealed record AccessEmployeeRow(long Id, string CardNo, string EmpId, string Name, string Department, string IssueDate, string EnableDate, string DisableDate, string TimeGroup, string PhotoPath, string EsdMode);

    private sealed record AccessChoice(long Id, string Label);

    private sealed record AccessCardRow(long Id, string CardNo, string Name, string ValidFrom, string ValidTo, string Enabled, bool EnabledOn);

    private sealed record AccessTimeGroupRow(long Id, string Name, string Zones);

    private sealed record AccessTimezoneRow(long Id, string Name, string Segments);

    private sealed record AccessSegmentRow(string Days, string Start, string End, string DaysMaskTip);
    private readonly AccessReaderParamsRepository _accessReaderParams;
    private readonly AccessEventInquiryRepository _accessInquiry;
    private readonly AccessConfigBackupRepository _accessBackup;
    private readonly AccessConfigSnapshotStore _accessBackupSnapshots;
    private readonly AccessDoorPinsRepository _accessDoorPins;
    private readonly AccessSwitchCardRepository _accessSwitchCards;
    private readonly AccessEmployeeRepository _accessEmployees;
    private readonly AccessAlarmTimezoneRepository _accessAlarmTimezones;
    private readonly AccessPersonDoorRepository _accessPersonDoors;
    private readonly AccessBlockCardRepository _accessBlockCards;
    private readonly AccessReaderInquiryRepository _accessReaderInquiry;
    private readonly DatabaseMaintenanceRepository _dbMaint;
    private readonly AccessElevatorRepository _accessElevators;
    private readonly AccessAutoClassRepository _accessAutoClasses;

    private sealed record AccessHolidayRow(long Id, string Day);

    private sealed record AccessCardDoorRow(string Door, string Mode);

    private sealed record AccessLinkRow(long Id, string Source, string Target, string Mode);

    private sealed record AccessInterlockRow(long Id, string Name, string Members, string State);

    private sealed record AccessEventRow(long Id, string Time, string Door, string Card, string Direction, string Granted, string Reason);

    private sealed record AttendanceRange(DateTime FromUtc, DateTime ToUtc, TimeSpan Offset);

    private sealed record AccessAttendanceDayRow(
        string Date,
        string Card,
        string FirstIn,
        string LastOut,
        int In,
        int Out,
        int Denied,
        string Span);

    private sealed record AccessAttendanceCardRow(
        string Card,
        string FirstIn,
        string LastOut,
        int In,
        int Out,
        int Denied,
        string TotalSpan,
        int Days);

    /// <summary>
    /// 門禁頁三個子頁（§87）：控制器／門／測試開門。
    /// 切頁就重讀清單——在別頁改完設定回來看到的必須是現在的狀態。
    /// </summary>
    private void ShowAccessSubPage(int page)
    {
        AccessDevicePanel.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        AccessDoorPanel.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        AccessTestPanel.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
        AccessCardPanel.Visibility = page == 3 ? Visibility.Visible : Visibility.Collapsed;
        AccessTimePanel.Visibility = page == 4 ? Visibility.Visible : Visibility.Collapsed;
        AccessHolidayPanel.Visibility = page == 5 ? Visibility.Visible : Visibility.Collapsed;
        AccessLinkPanel.Visibility = page == 6 ? Visibility.Visible : Visibility.Collapsed;
        AccessInterlockPanel.Visibility = page == 7 ? Visibility.Visible : Visibility.Collapsed;
        AccessEventsPanel.Visibility = page == 8 ? Visibility.Visible : Visibility.Collapsed;
        AccessAttendancePanel.Visibility = page == 9 ? Visibility.Visible : Visibility.Collapsed;
        AccessStatsPanel.Visibility = page == 10 ? Visibility.Visible : Visibility.Collapsed;

        var active = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A));
        var idle = new SolidColorBrush(Color.FromRgb(0x24, 0x3B, 0x5E));
        AccessSubDeviceButton.Background = page == 0 ? active : idle;
        AccessSubDoorButton.Background = page == 1 ? active : idle;
        AccessSubTestButton.Background = page == 2 ? active : idle;
        AccessSubCardButton.Background = page == 3 ? active : idle;
        AccessSubTimeButton.Background = page == 4 ? active : idle;
        AccessSubHolidayButton.Background = page == 5 ? active : idle;
        AccessSubLinkButton.Background = page == 6 ? active : idle;
        AccessSubInterlockButton.Background = page == 7 ? active : idle;
        AccessSubEventsButton.Background = page == 8 ? active : idle;
        AccessSubAttendanceButton.Background = page == 9 ? active : idle;
        AccessSubStatsButton.Background = page == 10 ? active : idle;

        ReloadAccessPage();
    }

    private void OnAccessSubPageClicked(object sender, RoutedEventArgs e)
    {
        // XAML 的 Tag="0" 是字串，不是 int；用 TryParse 才不會永遠不成立。
        if (sender is Button button && int.TryParse(button.Tag as string, out var page))
        {
            ShowAccessSubPage(page);
        }
    }

    /// <summary>心跳狀態文字（§154）：沒有紀錄＝未知、online＝在線、其餘＝離線。</summary>
    private string AccessHeartbeatText(AccessHeartbeatKind kind, long targetId)
    {
        var heartbeat = _accessHeartbeats.Get(kind, targetId);
        if (heartbeat is null)
        {
            return Localizer.T("Settings.AccessHeartbeatUnknown");
        }

        return Localizer.T(heartbeat.Online ? "Settings.AccessHeartbeatOnline" : "Settings.AccessHeartbeatOffline");
    }


    /// <summary>個人門禁對應（§244）：載入 Person 清單（只存與顯示，不下發）。</summary>
    private void ReloadAccessPersonDoors()
    {
        var selected = (AccessPersonDoorList.SelectedItem as AccessPersonDoorRow)?.Id;
        AccessPersonDoorList.ItemsSource = _accessPersonDoors.List()
            .Select(p => new AccessPersonDoorRow(
                p.Id,
                p.CardNo,
                p.DoorNo.Length == 0 ? "—" : p.DoorNo,
                p.Mode))
            .ToList();

        if (selected is { } id)
        {
            AccessPersonDoorList.SelectedItem = (AccessPersonDoorList.ItemsSource as IEnumerable<AccessPersonDoorRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        AccessPersonDoorStatus.Text = Localizer.T("Settings.PersonDoorLoaded");
    }

    private void OnAccessPersonDoorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessPersonDoorList.SelectedItem is not AccessPersonDoorRow row)
        {
            return;
        }

        var link = _accessPersonDoors.Get(row.Id);
        if (link is null)
        {
            return;
        }

        AccessPersonDoorCardNoBox.Text = link.CardNo;
        AccessPersonDoorDoorNoBox.Text = link.DoorNo;
        AccessPersonDoorModeBox.Text = link.Mode;
    }

    /// <summary>新增或更新個人門禁對應（§244）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private void OnAccessPersonDoorSaveClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AccessPersonDoorList.SelectedItem is AccessPersonDoorRow row)
            {
                if (!_accessPersonDoors.Update(
                        row.Id,
                        AccessPersonDoorCardNoBox.Text,
                        AccessPersonDoorDoorNoBox.Text,
                        AccessPersonDoorModeBox.Text))
                {
                    AccessPersonDoorStatus.Text = Localizer.T("Settings.PersonDoorNeedSelect");
                    return;
                }

                ReloadAccessPersonDoors();
                AccessPersonDoorStatus.Text = Localizer.T("Settings.PersonDoorUpdated");
            }
            else
            {
                _accessPersonDoors.Add(
                    AccessPersonDoorCardNoBox.Text,
                    AccessPersonDoorDoorNoBox.Text,
                    AccessPersonDoorModeBox.Text);
                ReloadAccessPersonDoors();
                AccessPersonDoorStatus.Text = Localizer.T("Settings.PersonDoorAdded");
            }
        }
        catch (ArgumentException ex)
        {
            AccessPersonDoorStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的個人門禁對應（§244）。</summary>
    private void OnAccessPersonDoorDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessPersonDoorList.SelectedItem is not AccessPersonDoorRow row)
        {
            AccessPersonDoorStatus.Text = Localizer.T("Settings.PersonDoorNeedSelect");
            return;
        }

        if (_accessPersonDoors.Delete(row.Id))
        {
            ReloadAccessPersonDoors();
            AccessPersonDoorStatus.Text = Localizer.T("Settings.PersonDoorDeleted");
        }
    }

    /// <summary>全部清除（§244）：DelPAM 的資料層動作，只清本機 DB、不送卡機命令。</summary>
    private void OnAccessPersonDoorClearAllClicked(object sender, RoutedEventArgs e)
    {
        var deleted = _accessPersonDoors.ClearAll();
        ReloadAccessPersonDoors();
        AccessPersonDoorStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.PersonDoorCleared"),
            deleted);
    }


    /// <summary>區段卡號（§245）：載入 block mode 區段清單（只存與顯示，不下發）。</summary>
    private void ReloadAccessBlockCards()
    {
        var selected = (AccessBlockCardList.SelectedItem as AccessBlockCardRow)?.Id;
        AccessBlockCardList.ItemsSource = _accessBlockCards.List()
            .Select(b =>
            {
                var count = AccessBlockCardRules.CardCount(b.StartCard, b.EndCard);
                return new AccessBlockCardRow(
                    b.Id,
                    b.StartCard,
                    b.EndCard,
                    count?.ToString(CultureInfo.InvariantCulture) ?? "—",
                    b.Enabled ? "✓" : "—");
            })
            .ToList();

        if (selected is { } id)
        {
            AccessBlockCardList.SelectedItem = (AccessBlockCardList.ItemsSource as IEnumerable<AccessBlockCardRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        AccessBlockCardStatus.Text = Localizer.T("Settings.BlockCardLoaded");
    }

    private void OnAccessBlockCardSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessBlockCardList.SelectedItem is not AccessBlockCardRow row)
        {
            return;
        }

        var block = _accessBlockCards.Get(row.Id);
        if (block is null)
        {
            return;
        }

        AccessBlockCardStartBox.Text = block.StartCard;
        AccessBlockCardEndBox.Text = block.EndCard;
        AccessBlockCardEnabledCheck.IsChecked = block.Enabled;
    }

    /// <summary>新增或更新區段（§245）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private sealed record AccessFloorRelayChoice(int RelayId, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record AccessCardChoice(string CardNo, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>樓層權限矩陣（§274）：卡號下拉＋樓層多選（1–96），只存與顯示、不下發。</summary>
    private void ReloadAccessCardFloors()
    {
        var previous = AccessCardFloorCardCombo.SelectedValue as string;
        var cards = _accessCards.List().Select(c => new AccessCardChoice(c.CardNo, string.IsNullOrWhiteSpace(c.Name) ? c.CardNo : $"{c.CardNo} ({c.Name})")).ToList();
        AccessCardFloorCardCombo.ItemsSource = cards;
        AccessCardFloorCardCombo.DisplayMemberPath = nameof(AccessCardChoice.Label);
        AccessCardFloorCardCombo.SelectedValuePath = nameof(AccessCardChoice.CardNo);
        AccessCardFloorCardCombo.SelectedValue = cards.Any(c => c.CardNo == previous) ? previous : cards.FirstOrDefault()?.CardNo;
        var groupChoices = new List<AccessCardChoice>
        {
            new(string.Empty, Localizer.T("Settings.CardFloorGroupAll")),
        };
        groupChoices.AddRange(_accessElevators.ListElevators().Select(e => new AccessCardChoice(e.ElevatorNo, string.IsNullOrWhiteSpace(e.Name) ? e.ElevatorNo : $"{e.ElevatorNo} ({e.Name})")));
        var groupPrevious = AccessCardFloorGroupCombo.SelectedValue as string;
        AccessCardFloorGroupCombo.ItemsSource = groupChoices;
        AccessCardFloorGroupCombo.DisplayMemberPath = nameof(AccessCardChoice.Label);
        AccessCardFloorGroupCombo.SelectedValuePath = nameof(AccessCardChoice.CardNo);
        AccessCardFloorGroupCombo.SelectedValue = groupChoices.Any(g => g.CardNo == groupPrevious) ? groupPrevious : string.Empty;
        AccessCardFloorRelayList.ItemsSource = _accessElevators.ListRelays()
            .OrderBy(static r => r.RelayId)
            .Select(r => new AccessFloorRelayChoice(r.RelayId, string.IsNullOrWhiteSpace(r.Name) ? r.RelayId.ToString(CultureInfo.InvariantCulture) : $"{r.RelayId} {r.Name}"))
            .ToList();
        ReloadAccessCardFloorChecks();
        ReloadAccessElevatorRelays();
        var entries = _accessCardFloors.List();
        if (entries.Count == 0)
        {
            AccessCardFloorStatus.Text = Localizer.T("Settings.CardFloorNone");
            return;
        }

        var summary = string.Join(
            "; ",
            entries.Where(static e => e.Enabled)
                .GroupBy(static e => e.CardNo, StringComparer.OrdinalIgnoreCase)
                .OrderBy(static g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => $"{g.Key}: {string.Join(",", g.Select(static e => e.RelayId).OrderBy(static id => id))}"));
        AccessCardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorSummary"), summary);
    }

    private void ReloadAccessCardFloorChecks()
    {
        var card = AccessCardFloorCardCombo.SelectedValue as string;
        var allowed = card is null ? [] : AccessCardFloorPolicy.AllowedRelays(_accessCardFloors.List(), card);
        var group = AccessCardFloorGroupCombo?.SelectedValue as string;
        var groupRelays = string.IsNullOrEmpty(group) ? null : _elevatorRelays.RelayIdsForElevator(group).ToHashSet();
        AccessCardFloorRelayList.SelectedItems.Clear();
        if (AccessCardFloorRelayList.ItemsSource is not IEnumerable<AccessFloorRelayChoice> choices)
        {
            return;
        }

        foreach (var choice in choices)
        {
            if (groupRelays is not null && !groupRelays.Contains(choice.RelayId))
            {
                continue;
            }

            if (allowed.Contains(choice.RelayId))
            {
                AccessCardFloorRelayList.SelectedItems.Add(choice);
            }
        }
    }

    private void OnAccessCardFloorGroupChanged(object sender, SelectionChangedEventArgs e)
        => ReloadAccessCardFloorChecks();

    /// <summary>電梯樓層群組 ↔ 繼電器樓層對應（§276）：群組下拉＋樓層清單，只存與顯示、不下發。</summary>
    private void ReloadAccessElevatorRelays()
    {
        var previous = AccessElevatorRelayGroupCombo.SelectedValue as string;
        var groups = _accessElevators.ListElevators()
            .Select(e => new AccessCardChoice(e.ElevatorNo, string.IsNullOrWhiteSpace(e.Name) ? e.ElevatorNo : $"{e.ElevatorNo} ({e.Name})"))
            .ToList();
        AccessElevatorRelayGroupCombo.ItemsSource = groups;
        AccessElevatorRelayGroupCombo.DisplayMemberPath = nameof(AccessCardChoice.Label);
        AccessElevatorRelayGroupCombo.SelectedValuePath = nameof(AccessCardChoice.CardNo);
        AccessElevatorRelayGroupCombo.SelectedValue = groups.Any(g => g.CardNo == previous) ? previous : groups.FirstOrDefault()?.CardNo;
        ReloadAccessElevatorRelayIds();
        var entries = _elevatorRelays.List();
        if (entries.Count == 0)
        {
            AccessElevatorRelayStatus.Text = Localizer.T("Settings.ElevatorFloorMapNone");
            return;
        }

        var summary = string.Join(
            "; ",
            entries.GroupBy(static e => e.ElevatorNo, StringComparer.OrdinalIgnoreCase)
                .OrderBy(static g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => $"{g.Key}: {string.Join(",", g.Select(static e => e.RelayId).OrderBy(static id => id))}"));
        AccessElevatorRelayStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ElevatorFloorMapSummary"), summary);
    }

    private void ReloadAccessElevatorRelayIds()
    {
        var group = AccessElevatorRelayGroupCombo.SelectedValue as string;
        AccessElevatorRelayIdsBox.Text = group is null
            ? string.Empty
            : string.Join(",", _elevatorRelays.RelayIdsForElevator(group));
    }

    private void OnAccessElevatorRelayGroupChanged(object sender, SelectionChangedEventArgs e)
        => ReloadAccessElevatorRelayIds();

    private void OnAccessElevatorRelaySaveClicked(object sender, RoutedEventArgs e)
    {
        if (AccessElevatorRelayGroupCombo.SelectedValue is not string group)
        {
            AccessElevatorRelayStatus.Text = Localizer.T("Settings.ElevatorFloorMapNeedGroup");
            return;
        }

        try
        {
            var relays = AccessElevatorRelayIdsBox.Text
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : -1)
                .ToList();
            var count = _elevatorRelays.ReplaceForElevator(group, relays);
            _accessAudit.Record(
                null,
                "access.elevator_relay.replace",
                AuditCategories.Access,
                "access_elevator_relay",
                null,
                $"elevatorNo={group};count={count};relays={string.Join(",", relays.OrderBy(static id => id))}");
            ReloadAccessElevatorRelays();
            AccessElevatorRelayStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ElevatorFloorMapSaved"), group, count);
        }
        catch (ArgumentException ex)
        {
            AccessElevatorRelayStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ElevatorFloorMapFailed"), ex.Message);
        }
    }

    private void OnAccessElevatorRelayClearClicked(object sender, RoutedEventArgs e)
    {
        if (AccessElevatorRelayGroupCombo.SelectedValue is not string group)
        {
            AccessElevatorRelayStatus.Text = Localizer.T("Settings.ElevatorFloorMapNeedGroup");
            return;
        }

        var deleted = _elevatorRelays.ClearElevator(group);
        if (deleted > 0)
        {
            _accessAudit.Record(
                null,
                "access.elevator_relay.clear",
                AuditCategories.Access,
                "access_elevator_relay",
                null,
                $"elevatorNo={group};deleted={deleted}");
        }

        ReloadAccessElevatorRelays();
        AccessElevatorRelayStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ElevatorFloorMapCleared"), group);
    }

    private sealed record AccessAnomalyRow(string Display)
    {
        public override string ToString() => Display;
    }

    private AccessAnomalyOptions? ReadAccessAnomalyOptions()
    {
        if (!int.TryParse(AccessAnomalyDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            || !AccessAnomalyRules.IsValidDays(days))
        {
            AccessAnomalyStatus.Text = Localizer.T("Settings.AnomalyInvalid");
            return null;
        }

        return new AccessAnomalyOptions(Days: days);
    }

    /// <summary>異常刷卡偵測（§277）：唯讀掃描最近 N 天，列出發現清單。</summary>
    private void ReloadAccessAnomalies()
    {
        var options = ReadAccessAnomalyOptions();
        if (options is null)
        {
            return;
        }

        var report = _accessAnomalies.Query(options, TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow));
        AccessAnomalyList.ItemsSource = report.Findings
            .Select(f => new AccessAnomalyRow(string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AnomalyRow"),
                AccessAnomalyRules.KindLabel(f.Kind),
                f.CardId,
                f.DoorName ?? f.DoorId.ToString(CultureInfo.InvariantCulture),
                f.Count,
                SqliteStore.Iso(f.FirstAtUtc))))
            .ToList();
        AccessAnomalyStatus.Text = report.Findings.Count == 0
            ? Localizer.T("Settings.AnomalyNone")
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AnomalyLoaded"), report.Findings.Count, options.Days);
        ReloadAccessAnomalySchedule();
    }

    /// <summary>異常偵測排程（§278）：讀設定鍵回填控制項並顯示上次執行狀態。</summary>
    private void ReloadAccessAnomalySchedule()
    {
        var schedule = AccessAnomalySchedulePolicy.ReadSettings(_settings);
        AccessAnomalyAutoCheck.IsChecked = schedule.Enabled;
        AccessAnomalyAutoIntervalBox.Text = schedule.IntervalHours.ToString(CultureInfo.InvariantCulture);
        AccessAnomalyAutoThresholdBox.Text = schedule.NotifyThreshold.ToString(CultureInfo.InvariantCulture);
        AccessAnomalyStatus.Text = AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings) is { } at
            ? string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AnomalyAutoLastRun"),
                SqliteStore.Iso(at),
                AccessAnomalySchedulePolicy.ReadLastCount(_settings))
            : Localizer.T("Settings.AnomalyAutoNever");
    }

    private void OnAccessAnomalyAutoSaveClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessAnomalyAutoIntervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !AccessAnomalySchedulePolicy.IsValidIntervalHours(hours)
            || !int.TryParse(AccessAnomalyAutoThresholdBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold)
            || !AccessAnomalySchedulePolicy.IsValidNotifyThreshold(threshold)
            || !int.TryParse(AccessAnomalyDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            || !AccessAnomalySchedulePolicy.IsValidDays(days))
        {
            AccessAnomalyStatus.Text = Localizer.T("Settings.AnomalyAutoInvalid");
            return;
        }

        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, AccessAnomalyAutoCheck.IsChecked == true ? "1" : "0");
        _settings.Set(AccessAnomalySchedulePolicy.IntervalHoursSettingKey, hours.ToString(CultureInfo.InvariantCulture));
        _settings.Set(AccessAnomalySchedulePolicy.NotifyThresholdSettingKey, threshold.ToString(CultureInfo.InvariantCulture));
        _settings.Set(AccessAnomalySchedulePolicy.DaysSettingKey, days.ToString(CultureInfo.InvariantCulture));
        ReloadAccessAnomalySchedule();
        AccessAnomalyStatus.Text = Localizer.T("Settings.AnomalyAutoSaved");
    }

    private void OnAccessAnomalyAutoRunClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            using var monitor = new HeliVMS.Alarms.AccessAnomalyMonitor(_store);
            var result = monitor.RunNow();
            ReloadAccessAnomalies();
            ReloadAccessAnomalySchedule();
            AccessAnomalyStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AnomalyAutoRan"),
                result.Findings,
                result.NotifiedKinds);
        }
        catch (Exception ex)
        {
            AccessAnomalyStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AnomalyFailed"), ex.Message);
        }
    }

    private void OnAccessAnomalyQueryClicked(object sender, RoutedEventArgs e)
        => ReloadAccessAnomalies();

    private void OnAccessAnomalyExportClicked(object sender, RoutedEventArgs e)
    {
        var options = ReadAccessAnomalyOptions();
        if (options is null)
        {
            return;
        }

        try
        {
            var report = _accessAnomalies.Query(options, TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow));
            var dir = Path.Combine(_dataRoot, "reports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"access-anomalies-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            File.WriteAllText(path, AccessAnomalyCsv.Render(report.Findings), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            AccessAnomalyStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AnomalyExported"), path);
        }
        catch (Exception ex)
        {
            AccessAnomalyStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AnomalyFailed"), ex.Message);
        }
    }

    /// <summary>反脅迫脅迫碼（§280）：卡號下拉＋脅迫碼（4–8 位數字），只存本機 DB、不下發。</summary>
    private void ReloadAccessDuressCodes()
    {
        var previous = AccessDuressCardCombo.SelectedValue as string;
        var cards = _accessCards.List()
            .Select(c => new AccessCardChoice(c.CardNo, string.IsNullOrWhiteSpace(c.Name) ? c.CardNo : $"{c.CardNo} ({c.Name})"))
            .ToList();
        AccessDuressCardCombo.ItemsSource = cards;
        AccessDuressCardCombo.DisplayMemberPath = nameof(AccessCardChoice.Label);
        AccessDuressCardCombo.SelectedValuePath = nameof(AccessCardChoice.CardNo);
        AccessDuressCardCombo.SelectedValue = cards.Any(c => c.CardNo == previous) ? previous : cards.FirstOrDefault()?.CardNo;
        var entries = _duressCodes.List();
        if (entries.Count == 0)
        {
            AccessDuressStatus.Text = Localizer.T("Settings.DuressNone");
            return;
        }

        var summary = string.Join(
            "; ",
            entries.OrderBy(static e => e.CardNo, StringComparer.OrdinalIgnoreCase)
                .Select(e => $"{e.CardNo}={(e.Enabled ? e.DuressCode : "****")}"));
        AccessDuressStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DuressSummary"), summary);
    }

    private void OnAccessDuressSaveClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDuressCardCombo.SelectedValue is not string card)
        {
            AccessDuressStatus.Text = Localizer.T("Settings.DuressNeedCard");
            return;
        }

        try
        {
            _duressCodes.Set(card, AccessDuressCodeBox.Text.Trim(), enabled: true);
            _accessAudit.Record(
                null,
                "access.duress_code.set",
                AuditCategories.Access,
                "access_duress_code",
                null,
                $"cardNo={card};enabled=1;code=****");
            ReloadAccessDuressCodes();
            AccessDuressStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DuressSaved"), card);
        }
        catch (ArgumentException ex)
        {
            AccessDuressStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DuressInvalid"), ex.Message);
        }
    }

    private void OnAccessDuressClearClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDuressCardCombo.SelectedValue is not string card)
        {
            AccessDuressStatus.Text = Localizer.T("Settings.DuressNeedCard");
            return;
        }

        if (_duressCodes.Delete(card))
        {
            _accessAudit.Record(
                null,
                "access.duress_code.delete",
                AuditCategories.Access,
                "access_duress_code",
                null,
                $"cardNo={card}");
        }

        ReloadAccessDuressCodes();
        AccessDuressStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DuressCleared"), card);
    }

    private sealed record AccessVisitorRow(long Id, string Display)
    {
        public override string ToString() => Display;
    }

    private static string VisitorStatusLabel(string status)
    {
        var key = status switch
        {
            AccessVisitorCardRules.StatusIssued => "Settings.VisitorStatusIssued",
            AccessVisitorCardRules.StatusCheckedIn => "Settings.VisitorStatusCheckedIn",
            AccessVisitorCardRules.StatusCheckedOut => "Settings.VisitorStatusCheckedOut",
            AccessVisitorCardRules.StatusRevoked => "Settings.VisitorStatusRevoked",
            AccessVisitorCardRules.StatusExpired => "Settings.VisitorStatusExpired",
            _ => null,
        };
        return key is null ? status : Localizer.T(key);
    }

    private long? SelectedVisitorId()
        => (AccessVisitorList.SelectedItem as AccessVisitorRow)?.Id;

    /// <summary>訪客／臨時卡（§281）：列出訪客記錄（到期者已標 expired）與簽發／簽到／簽離／撤銷／匯出。</summary>
    private void ReloadAccessVisitors()
    {
        var deviceNames = _accessDevices.List().ToDictionary(static d => d.Id, static d => d.Name);
        AccessVisitorDoorsList.ItemsSource = _accessDoors.List()
            .Select(d => new AccessChoice(
                d.Id,
                $"{(deviceNames.TryGetValue(d.DeviceId, out var dev) ? dev : d.DeviceId.ToString(CultureInfo.InvariantCulture))} / {d.Address:00} {d.Name}"))
            .ToList();
        AccessVisitorDoorsList.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessVisitorDoorsList.SelectedValuePath = nameof(AccessChoice.Id);
        var rows = _visitors.List();
        AccessVisitorList.ItemsSource = rows
            .Select(v => new AccessVisitorRow(
                v.Id,
                string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Settings.VisitorRow"),
                    v.VisitorName,
                    string.IsNullOrWhiteSpace(v.Company) ? "—" : v.Company,
                    string.IsNullOrWhiteSpace(v.CardNo) ? "—" : v.CardNo,
                    VisitorStatusLabel(v.Status),
                    SqliteStore.Iso(v.ValidToUtc))))
            .ToList();
        if (rows.Count == 0)
        {
            AccessVisitorStatus.Text = Localizer.T("Settings.VisitorNone");
        }

        ReloadAccessVisitorSchedule();
    }

    /// <summary>訪客到期巡檢排程（§282）：每日一次，到期前提醒（同筆同日一次）＋已到期自動失效。</summary>
    private void ReloadAccessVisitorSchedule()
    {
        var schedule = AccessVisitorSchedulePolicy.ReadSettings(_settings);
        AccessVisitorAutoCheck.IsChecked = schedule.Enabled;
        AccessVisitorWarnHoursBox.Text = schedule.WarnHours.ToString(CultureInfo.InvariantCulture);
        AccessVisitorRetainDaysBox.Text = schedule.RetainDays.ToString(CultureInfo.InvariantCulture);
    }

    private void OnAccessVisitorAutoSaveClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessVisitorWarnHoursBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !AccessVisitorSchedulePolicy.IsValidWarnHours(hours)
            || !int.TryParse(AccessVisitorRetainDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var retainDays)
            || !AccessVisitorSchedulePolicy.IsValidRetainDays(retainDays))
        {
            AccessVisitorStatus.Text = Localizer.T("Settings.VisitorAutoInvalid");
            return;
        }

        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, AccessVisitorAutoCheck.IsChecked == true ? "1" : "0");
        _settings.Set(AccessVisitorSchedulePolicy.WarnHoursSettingKey, hours.ToString(CultureInfo.InvariantCulture));
        _settings.Set(AccessVisitorSchedulePolicy.RetainDaysSettingKey, retainDays.ToString(CultureInfo.InvariantCulture));
        ReloadAccessVisitorSchedule();
        AccessVisitorStatus.Text = Localizer.T("Settings.VisitorAutoSaved");
    }

    private void OnAccessVisitorAutoRunClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            using var monitor = new HeliVMS.Alarms.AccessVisitorMonitor(_store);
            var result = monitor.RunNow();
            ReloadAccessVisitors();
            ReloadAccessVisitorSchedule();
            AccessVisitorStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.VisitorAutoRan"),
                result.Expiring,
                result.Expired,
                result.EventsWritten,
                result.Purged);
        }
        catch (Exception ex)
        {
            AccessVisitorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorAutoFailed"), ex.Message);
        }
    }

    private sealed record AccessReservationRow(long Id, string Display)
    {
        public override string ToString() => Display;
    }

    private static string ReservationStatusLabel(string status)
    {
        var key = status switch
        {
            AccessVisitorReservationRules.StatusReserved => "Settings.ReservationStatusReserved",
            AccessVisitorReservationRules.StatusConverted => "Settings.ReservationStatusConverted",
            AccessVisitorReservationRules.StatusCancelled => "Settings.ReservationStatusCancelled",
            _ => null,
        };
        return key is null ? status : Localizer.T(key);
    }

    /// <summary>訪客預約（§286）：列出預約（依預定起排序）與新增／轉簽發／取消。</summary>
    private void ReloadAccessReservations()
    {
        var rows = _reservations.List();
        AccessReservationList.ItemsSource = rows
            .Select(r => new AccessReservationRow(
                r.Id,
                string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Settings.ReservationRow"),
                    r.VisitorName,
                    string.IsNullOrWhiteSpace(r.Company) ? "—" : r.Company,
                    SqliteStore.Iso(r.ScheduledFromUtc),
                    SqliteStore.Iso(r.ScheduledToUtc),
                    ReservationStatusLabel(r.Status))))
            .ToList();
        if (rows.Count == 0)
        {
            AccessReservationStatus.Text = Localizer.T("Settings.ReservationNone");
        }
    }

    private static bool TryParseUtc(string text, out DateTime utc)
    {
        if (DateTime.TryParse(
                text.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            utc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            return true;
        }

        utc = default;
        return false;
    }

    private void OnAccessReservationAddClicked(object sender, RoutedEventArgs e)
    {
        var from = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(AccessReservationFromBox.Text) && !TryParseUtc(AccessReservationFromBox.Text, out from))
        {
            AccessReservationStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.ReservationInvalid"),
                Localizer.T("Settings.ReservationFrom"));
            return;
        }

        var to = from.AddHours(8);
        if (!string.IsNullOrWhiteSpace(AccessReservationToBox.Text) && !TryParseUtc(AccessReservationToBox.Text, out to))
        {
            AccessReservationStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.ReservationInvalid"),
                Localizer.T("Settings.ReservationTo"));
            return;
        }

        try
        {
            var id = _reservations.Add(
                AccessReservationNameBox.Text,
                AccessReservationCompanyBox.Text,
                AccessReservationHostBox.Text,
                idNumber: string.Empty,
                note: string.Empty,
                from,
                to);
            _accessAudit.Record(
                null,
                "access.visitor_reservation.create",
                AuditCategories.Access,
                "access_visitor_reservation",
                id,
                $"name={AccessReservationNameBox.Text.Trim()};from={SqliteStore.Iso(from)};to={SqliteStore.Iso(to)}");
            ReloadAccessReservations();
            AccessReservationStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.ReservationAdded"),
                AccessReservationNameBox.Text.Trim());
        }
        catch (ArgumentException ex)
        {
            AccessReservationStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ReservationInvalid"), ex.Message);
        }
    }

    private void OnAccessReservationConvertClicked(object sender, RoutedEventArgs e)
    {
        if (AccessReservationList.SelectedItem is not AccessReservationRow row)
        {
            AccessReservationStatus.Text = Localizer.T("Settings.ReservationNeedSelect");
            return;
        }

        try
        {
            var doorIds = AccessVisitorDoorsList.SelectedItems.OfType<AccessChoice>().Select(static c => c.Id).ToList();
            var converted = _reservations.Convert(row.Id, cardNo: null, createCard: true, doorIds: doorIds);
            if (converted is not { } result)
            {
                AccessReservationStatus.Text = Localizer.T("Settings.ReservationNeedSelect");
                return;
            }

            _accessAudit.Record(
                null,
                "access.visitor_reservation.convert",
                AuditCategories.Access,
                "access_visitor_reservation",
                row.Id,
                $"reservation={row.Id};visitorId={result.VisitorId};cardNo={result.CardNo};createCard=1;doors={doorIds.Count}");
            ReloadAccessReservations();
            ReloadAccessVisitors();
            AccessReservationStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.ReservationConverted"),
                result.CardNo);
        }
        catch (InvalidOperationException ex)
        {
            AccessReservationStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ReservationFailed"), ex.Message);
        }
        catch (ArgumentException ex)
        {
            AccessReservationStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ReservationFailed"), ex.Message);
        }
    }

    private void OnAccessReservationCancelClicked(object sender, RoutedEventArgs e)
    {
        if (AccessReservationList.SelectedItem is not AccessReservationRow row)
        {
            AccessReservationStatus.Text = Localizer.T("Settings.ReservationNeedSelect");
            return;
        }

        if (!_reservations.Cancel(row.Id))
        {
            AccessReservationStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.ReservationFailed"),
                Localizer.T("Settings.ReservationStatusCancelled"));
            return;
        }

        _accessAudit.Record(null, "access.visitor_reservation.cancel", AuditCategories.Access, "access_visitor_reservation", row.Id);
        ReloadAccessReservations();
        AccessReservationStatus.Text = Localizer.T("Settings.ReservationCancelled");
    }

    private void OnAccessVisitorIssueClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessVisitorHoursBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || hours is < 1 or > 2160)
        {
            AccessVisitorStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.VisitorInvalid"),
                Localizer.T("Settings.VisitorHours"));
            return;
        }

        try
        {
            var from = DateTime.UtcNow;
            var doorIds = AccessVisitorDoorsList.SelectedItems.OfType<AccessChoice>().Select(static c => c.Id).ToList();
            var (id, cardNo) = _visitors.Issue(
                AccessVisitorNameBox.Text,
                AccessVisitorCompanyBox.Text,
                AccessVisitorHostBox.Text,
                idNumber: string.Empty,
                escort: string.Empty,
                note: string.Empty,
                AccessVisitorCardBox.Text,
                from,
                from.AddHours(hours),
                createCard: AccessVisitorCreateCardCheck.IsChecked == true,
                doorIds: doorIds);
            _accessAudit.Record(
                null,
                "access.visitor.issue",
                AuditCategories.Access,
                "access_visitor_card",
                id,
                $"name={AccessVisitorNameBox.Text.Trim()};cardNo={cardNo};createCard={(AccessVisitorCreateCardCheck.IsChecked == true ? 1 : 0)};doors={doorIds.Count}");
            ReloadAccessVisitors();
            AccessVisitorStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.VisitorIssued"),
                AccessVisitorNameBox.Text.Trim(),
                cardNo);
        }
        catch (ArgumentException ex)
        {
            AccessVisitorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorInvalid"), ex.Message);
        }
    }

    private void OnAccessVisitorCheckInClicked(object sender, RoutedEventArgs e)
        => RunVisitorAction("access.visitor.checkin", id => _visitors.CheckIn(id));

    private void OnAccessVisitorCheckOutClicked(object sender, RoutedEventArgs e)
        => RunVisitorAction("access.visitor.checkout", id => _visitors.CheckOut(id));

    private void OnAccessVisitorRevokeClicked(object sender, RoutedEventArgs e)
        => RunVisitorAction("access.visitor.revoke", id => _visitors.Revoke(id));

    private void OnAccessVisitorDeleteClicked(object sender, RoutedEventArgs e)
        => RunVisitorAction("access.visitor.delete", id => _visitors.Delete(id));

    private void RunVisitorAction(string auditAction, Func<long, bool> action)
    {
        if (SelectedVisitorId() is not { } id)
        {
            AccessVisitorStatus.Text = Localizer.T("Settings.VisitorNeedSelect");
            return;
        }

        if (!action(id))
        {
            AccessVisitorStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.VisitorFailed"),
                Localizer.T("Settings.VisitorUpdated"));
            ReloadAccessVisitors();
            return;
        }

        _accessAudit.Record(null, auditAction, AuditCategories.Access, "access_visitor_card", id);
        ReloadAccessVisitors();
        AccessVisitorStatus.Text = Localizer.T("Settings.VisitorUpdated");
    }

    private void OnAccessVisitorExportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.Combine(_dataRoot, "reports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"access-visitors-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            File.WriteAllText(path, AccessVisitorCardCsv.Render(_visitors.List()), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            AccessVisitorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorExported"), path);
        }
        catch (Exception ex)
        {
            AccessVisitorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorFailed"), ex.Message);
        }
    }

    private void OnAccessCardFloorCardChanged(object sender, SelectionChangedEventArgs e)
        => ReloadAccessCardFloorChecks();

    private void OnAccessCardFloorSaveClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCardFloorCardCombo.SelectedValue is not string card)
        {
            AccessCardFloorStatus.Text = Localizer.T("Settings.CardFloorNeedCard");
            return;
        }

        try
        {
            var relays = AccessCardFloorRelayList.SelectedItems.OfType<AccessFloorRelayChoice>().Select(static c => c.RelayId).ToList();
            var count = _accessCardFloors.ReplaceForCard(card, relays);
            _accessAudit.Record(
                null,
                "access.card_floor.replace",
                AuditCategories.Access,
                "access_card_floor",
                null,
                $"cardNo={card};count={count};relays={string.Join(",", relays)}");
            ReloadAccessCardFloors();
            AccessCardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorSaved"), card, count);
        }
        catch (ArgumentException ex)
        {
            AccessCardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorFailed"), ex.Message);
        }
    }

    private void OnAccessCardFloorClearClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCardFloorCardCombo.SelectedValue is not string card)
        {
            AccessCardFloorStatus.Text = Localizer.T("Settings.CardFloorNeedCard");
            return;
        }

        var deleted = _accessCardFloors.ClearCard(card);
        if (deleted == 0)
        {
            AccessCardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorCleared"), card);
            return;
        }

        _accessAudit.Record(
            null,
            "access.card_floor.clear",
            AuditCategories.Access,
            "access_card_floor",
            null,
            $"cardNo={card};deleted={deleted}");
        ReloadAccessCardFloors();
        AccessCardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorCleared"), card);
    }

    private void OnAccessBlockCardSaveClicked(object sender, RoutedEventArgs e)
    {
        var enabled = AccessBlockCardEnabledCheck.IsChecked == true;
        try
        {
            if (AccessBlockCardList.SelectedItem is AccessBlockCardRow row)
            {
                if (!_accessBlockCards.Update(
                        row.Id,
                        AccessBlockCardStartBox.Text,
                        AccessBlockCardEndBox.Text,
                        enabled))
                {
                    AccessBlockCardStatus.Text = Localizer.T("Settings.BlockCardNeedSelect");
                    return;
                }

                ReloadAccessBlockCards();
                AccessBlockCardStatus.Text = Localizer.T("Settings.BlockCardUpdated");
            }
            else
            {
                _accessBlockCards.Add(AccessBlockCardStartBox.Text, AccessBlockCardEndBox.Text, enabled);
                ReloadAccessBlockCards();
                AccessBlockCardStatus.Text = Localizer.T("Settings.BlockCardAdded");
            }
        }
        catch (ArgumentException ex)
        {
            AccessBlockCardStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的區段（§245）。</summary>
    private void OnAccessBlockCardDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessBlockCardList.SelectedItem is not AccessBlockCardRow row)
        {
            AccessBlockCardStatus.Text = Localizer.T("Settings.BlockCardNeedSelect");
            return;
        }

        if (_accessBlockCards.Delete(row.Id))
        {
            ReloadAccessBlockCards();
            AccessBlockCardStatus.Text = Localizer.T("Settings.BlockCardDeleted");
        }
    }


    /// <summary>查詢卡機可通行卡（§246）：填控制器與時間區群組下拉（唯讀查詢，不下發）。</summary>
    private void ReloadAccessReaderInquirySelects()
    {
        var deviceTag = (AccessReaderInquiryDeviceCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        AccessReaderInquiryDeviceCombo.Items.Clear();
        AccessReaderInquiryDeviceCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.InquiryAll"), Tag = "0" });
        foreach (var d in _accessDevices.List())
        {
            AccessReaderInquiryDeviceCombo.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id.ToString(CultureInfo.InvariantCulture) });
        }

        SelectComboTag(AccessReaderInquiryDeviceCombo, deviceTag ?? "0");

        var groupTag = (AccessReaderInquiryTimeGroupCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        AccessReaderInquiryTimeGroupCombo.Items.Clear();
        AccessReaderInquiryTimeGroupCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.InquiryAll"), Tag = "0" });
        foreach (var g in _accessTime.ListGroups())
        {
            AccessReaderInquiryTimeGroupCombo.Items.Add(new ComboBoxItem { Content = g.Name, Tag = g.Id.ToString(CultureInfo.InvariantCulture) });
        }

        SelectComboTag(AccessReaderInquiryTimeGroupCombo, groupTag ?? "0");
    }

    /// <summary>查詢卡機可通行卡（§246）：依控制器＋時間區群組＋卡號前綴查詢並列出結果。</summary>
    private void OnAccessReaderInquiryQueryClicked(object sender, RoutedEventArgs e)
    {
        long? deviceId = long.TryParse(ComboTag(AccessReaderInquiryDeviceCombo), out var dev) && dev > 0 ? dev : null;
        long? timeGroupId = long.TryParse(ComboTag(AccessReaderInquiryTimeGroupCombo), out var tg) && tg > 0 ? tg : null;
        var result = _accessReaderInquiry.Search(deviceId, timeGroupId, AccessReaderInquiryCardBox.Text, 200);
        AccessReaderInquiryList.ItemsSource = result.Rows
            .Select(r => new AccessReaderInquiryRowModel(
                r.CardNo,
                r.EmployeeName ?? "—",
                r.EmpId ?? "—",
                r.DepartmentName ?? "—",
                r.Mode,
                $"{r.DoorName} (#{r.DoorAddress})",
                r.DeviceName))
            .ToList();
        AccessReaderInquiryStatus.Text = result.Truncated
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.InquiryTruncated"), result.Rows.Count)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.InquiryLoaded"), result.Rows.Count);
    }

    /// <summary>控制器管理命令面板（§260）：填控制器下拉（不自動選，讓操作員明確挑一台）。</summary>
    private void ReloadAccessCommandDevices()
    {
        var current = AccessCommandDeviceCombo.SelectedValue;
        AccessCommandDeviceCombo.ItemsSource = _accessDevices.List().Select(d => new AccessChoice(d.Id, d.Name)).ToList();
        AccessCommandDeviceCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessCommandDeviceCombo.SelectedValuePath = nameof(AccessChoice.Id);
        if (current is long id && _accessDevices.Get(id) is not null)
        {
            AccessCommandDeviceCombo.SelectedValue = id;
        }
        else if (AccessCommandDeviceCombo.Items.Count > 0)
        {
            AccessCommandDeviceCombo.SelectedIndex = 0;
        }
    }

    /// <summary>控制器命令下發開關（§260）：由設定鍵 access.command_dispatch 決定，預設關。</summary>
    private void ReloadAccessCommandDispatch()
    {
        AccessCommandDispatchCheck.IsChecked = AccessCommandDispatchPolicy.IsEnabled(_store);
        AccessCommandDispatchStatusText.Text = string.Empty;
    }

    private void OnApplyAccessCommandDispatchClicked(object sender, RoutedEventArgs e)
    {
        _settings.Set(AccessCommandDispatchPolicy.SettingKey, AccessCommandDispatchCheck.IsChecked == true ? "1" : "0");
        AccessCommandDispatchStatusText.Text = Localizer.T("Settings.AccessCommandDispatchApplied");
    }

    /// <summary>
    /// 匯出偏好（§318）：首行註解與檔名時間戳兩個開關，與 Web 設定中心共用
    /// <c>export.comment_header</c>／<c>export.filename_timestamp</c> 設定鍵（<see cref="ExportPreferences"/>）。
    /// </summary>
    private void ReloadExportPreferences()
    {
        ExportCommentHeaderCheck.IsChecked = ExportPreferences.CommentHeaderEnabled(_settings);
        ExportFilenameTimestampCheck.IsChecked = ExportPreferences.FilenameTimestampEnabled(_settings);
        ExportPreferencesStatusText.Text = string.Empty;
    }

    private void OnApplyExportPreferencesClicked(object sender, RoutedEventArgs e)
    {
        ExportPreferences.Save(
            _settings,
            ExportCommentHeaderCheck.IsChecked == true,
            ExportFilenameTimestampCheck.IsChecked == true);
        ExportPreferencesStatusText.Text = Localizer.T("Settings.ExportPreferencesApplied");
    }

    private async void OnAccessCommandSendClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCommandDeviceCombo.SelectedValue is not long deviceId)
        {
            AccessCommandStatus.Text = Localizer.T("Settings.AccessCommandNeedDevice");
            return;
        }

        if (!HeliVMS.Devices.Pongee.PongeeControllerCommands.TryParse(ComboTag(AccessCommandKindCombo), out var command))
        {
            AccessCommandStatus.Text = Localizer.T("Settings.AccessCommandInvalid");
            return;
        }

        int? address = int.TryParse(AccessCommandAddressBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var addr)
            ? addr
            : null;
        var value = NullIfBlank(AccessCommandValueBox.Text);
        var first = byte.TryParse(AccessCommandFirstBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : (byte)0;
        var second = byte.TryParse(AccessCommandSecondBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : (byte)0;
        var service = new HeliVMS.Devices.Pongee.PongeeControllerCommandService(
            id =>
            {
                var device = _accessDevices.Get(id);
                return device is null
                    ? null
                    : new HeliVMS.Devices.Pongee.PongeeDeviceEndpoint(
                        device.Id,
                        device.Name,
                        device.Enabled,
                        device.Host,
                        device.Port,
                        device.TimeoutMs,
                        device.Transport,
                        device.SerialPort,
                        device.BaudRate,
                        device.DataBits,
                        device.Parity,
                        device.StopBits,
                        device.InterfaceMode,
                        device.StationAddress);
            },
            endpoint => string.Equals(endpoint.Transport, AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
                ? new HeliVMS.Devices.Pongee.PongeeSerialTransport(new HeliVMS.Devices.Pongee.PongeeSerialSettings(
                    endpoint.SerialPort ?? endpoint.Host,
                    endpoint.BaudRate,
                    endpoint.DataBits,
                    endpoint.Parity,
                    endpoint.StopBits,
                    endpoint.InterfaceMode,
                    endpoint.StationAddress))
                : new HeliVMS.Devices.Pongee.PongeeTcpTransport(endpoint.Host, endpoint.Port));
        try
        {
            AccessCommandStatus.Text = Localizer.T("Settings.AccessTestBusy");
            var result = await service.SendAsync(deviceId, command, address, value, first, second);
            _accessAudit.Record(
                null,
                "access.controller.command",
                AuditCategories.Access,
                "access_device",
                deviceId,
                $"command={command} address={address ?? 0:00} outcome={result.Outcome} raw={result.RawResponse ?? "-"}");
            AccessCommandStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessCommandResult"),
                result.Outcome,
                result.Message,
                result.RawResponse ?? "-");
        }
        catch (Exception ex)
        {
            AccessCommandStatus.Text = ex.Message;
        }
    }

    private sealed record AccessInquiryRowModel(
        string Time,
        string Card,
        string Direction,
        string Result,
        string Reason,
        string Door,
        string Device,
        string EmpId,
        string Employee,
        string Department);

    private void ReloadAccessAdvancedDoors()
    {
        var selected = (AccessAdvancedDoorCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        AccessAdvancedDoorCombo.Items.Clear();
        foreach (var door in _accessDoors.List())
        {
            AccessAdvancedDoorCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{door.Name} (#{door.Id})",
                Tag = door.Id.ToString(CultureInfo.InvariantCulture),
            });
        }

        if (AccessAdvancedDoorCombo.Items.Count == 0)
        {
            AccessAdvancedStatus.Text = Localizer.T("Settings.AccessAdvancedNeedDoor");
            return;
        }

        var index = 0;
        for (var i = 0; i < AccessAdvancedDoorCombo.Items.Count; i++)
        {
            if ((AccessAdvancedDoorCombo.Items[i] as ComboBoxItem)?.Tag as string == selected)
            {
                index = i;
                break;
            }
        }

        AccessAdvancedDoorCombo.SelectedIndex = index;
        LoadAccessAdvanced();
    }

    private long SelectedAdvancedDoorId()
        => (AccessAdvancedDoorCombo.SelectedItem as ComboBoxItem)?.Tag is string tag
           && long.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : 0;

    private void OnAccessAdvancedDoorChanged(object sender, SelectionChangedEventArgs e) => LoadAccessAdvanced();

    private void LoadAccessAdvanced()
    {
        var doorId = SelectedAdvancedDoorId();
        if (doorId == 0)
        {
            return;
        }

        var p = _accessReaderParams.Get(doorId);
        if (p is null)
        {
            AccessAdvancedStatus.Text = Localizer.T("Settings.AccessAdvancedNeedDoor");
            return;
        }

        SelectComboTag(AccessAdvancedKeypadCombo, p.KeypadLock != 0 ? "1" : "0");
        SelectComboTag(AccessAdvancedCustomMessageCombo, p.CustomMessage != 0 ? "1" : "0");
        AccessAdvancedAntiPassbackClearCheck.IsChecked = p.AntiPassbackClear != 0;
        AccessAdvancedAutoClearHoursBox.Text = p.AutoClearHours.ToString(CultureInfo.InvariantCulture);
        AccessAdvancedLcdShowEmpIdCheck.IsChecked = p.LcdShowEmpId != 0;
        AccessAdvancedTimeSignalCheck.IsChecked = p.AdvancedTimeSignal != 0;
        AccessAdvancedStatus.Text = string.Empty;
    }

    private void OnAccessAdvancedSaveClicked(object sender, RoutedEventArgs e)
    {
        var doorId = SelectedAdvancedDoorId();
        if (doorId == 0)
        {
            AccessAdvancedStatus.Text = Localizer.T("Settings.AccessAdvancedNeedDoor");
            return;
        }

        var current = _accessReaderParams.Get(doorId);
        if (current is null)
        {
            AccessAdvancedStatus.Text = Localizer.T("Settings.AccessAdvancedNeedDoor");
            return;
        }

        if (!int.TryParse(AccessAdvancedAutoClearHoursBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || hours is < 0 or > 999)
        {
            AccessAdvancedStatus.Text = Localizer.T("Settings.AccessAdvancedInvalid");
            return;
        }

        var next = current with
        {
            KeypadLock = ComboTag(AccessAdvancedKeypadCombo) == "1" ? 1 : 0,
            CustomMessage = ComboTag(AccessAdvancedCustomMessageCombo) == "1" ? 1 : 0,
            AntiPassbackClear = AccessAdvancedAntiPassbackClearCheck.IsChecked == true ? 1 : 0,
            AutoClearHours = hours,
            LcdShowEmpId = AccessAdvancedLcdShowEmpIdCheck.IsChecked == true ? 1 : 0,
            AdvancedTimeSignal = AccessAdvancedTimeSignalCheck.IsChecked == true ? 1 : 0,
        };
        try
        {
            _accessReaderParams.Save(doorId, next);
            _accessAudit.Record(
                null,
                "access.door.params",
                AuditCategories.Access,
                "access_door",
                doorId,
                $"advanced keypad={next.KeypadLock} customMsg={next.CustomMessage} apbClear={next.AntiPassbackClear} autoClear={next.AutoClearHours} lcdEmp={next.LcdShowEmpId} timeSignal={next.AdvancedTimeSignal}");
            AccessAdvancedStatus.Text = Localizer.T("Settings.AccessAdvancedSaved");
        }
        catch (ArgumentException ex)
        {
            AccessAdvancedStatus.Text = ex.Message;
        }
    }

    private void ReloadAccessInquirySelects()
    {
        AccessInquiryDepartmentCombo.Items.Clear();
        AccessInquiryDepartmentCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessInquiryAll"), Tag = "0" });
        foreach (var d in _accessEmployees.ListDepartments())
        {
            AccessInquiryDepartmentCombo.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id.ToString(CultureInfo.InvariantCulture) });
        }

        AccessInquiryDepartmentCombo.SelectedIndex = 0;

        AccessInquiryDeviceCombo.Items.Clear();
        AccessInquiryDeviceCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.AccessInquiryAll"), Tag = "0" });
        foreach (var d in _accessDevices.List())
        {
            AccessInquiryDeviceCombo.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id.ToString(CultureInfo.InvariantCulture) });
        }

        AccessInquiryDeviceCombo.SelectedIndex = 0;
    }

    private (DateTime FromUtc, DateTime ToUtc)? TryResolveInquiryRange()
    {
        var today = DateTime.Now.Date;
        DateTime fromDate;
        DateTime toDate;
        try
        {
            fromDate = string.IsNullOrWhiteSpace(AccessInquiryFromBox.Text)
                ? today.AddDays(-6)
                : DateTime.ParseExact(AccessInquiryFromBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            toDate = string.IsNullOrWhiteSpace(AccessInquiryToBox.Text)
                ? today
                : DateTime.ParseExact(AccessInquiryToBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            AccessInquiryStatus.Text = Localizer.T("Settings.AccessInquiryInvalid");
            return null;
        }

        var fromUtc = DateTime.SpecifyKind(fromDate, DateTimeKind.Local).ToUniversalTime();
        var toUtc = DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Local).ToUniversalTime();
        if (fromUtc >= toUtc)
        {
            AccessInquiryStatus.Text = Localizer.T("Settings.AccessInquiryInvalid");
            return null;
        }

        return (fromUtc, toUtc);
    }

    private AccessInquiryQuery? BuildInquiryQuery(int limit)
    {
        if (TryResolveInquiryRange() is not { } range)
        {
            return null;
        }

        var department = long.TryParse(ComboTag(AccessInquiryDepartmentCombo), out var dep) && dep > 0 ? dep : (long?)null;
        var device = long.TryParse(ComboTag(AccessInquiryDeviceCombo), out var dev) && dev > 0 ? dev : (long?)null;
        bool? granted = ComboTag(AccessInquiryGrantedCombo) switch
        {
            "true" => true,
            "false" => false,
            _ => null,
        };
        var direction = ComboTag(AccessInquiryDirectionCombo) is { Length: > 0 } dir ? dir : null;
        return new AccessInquiryQuery(
            department,
            NullIfBlank(AccessInquiryEmployeeBox.Text),
            NullIfBlank(AccessInquiryEmpIdBox.Text),
            NullIfBlank(AccessInquiryCardNoBox.Text),
            range.FromUtc,
            range.ToUtc,
            device,
            null,
            granted,
            direction,
            limit);
    }

    private void OnAccessInquiryQueryClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessInquiryLimitBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit)
            || limit is < 1 or > AccessEventInquiryRepository.MaxLimit)
        {
            AccessInquiryStatus.Text = Localizer.T("Settings.AccessInquiryInvalid");
            return;
        }

        if (BuildInquiryQuery(limit) is not { } query)
        {
            return;
        }

        try
        {
            var result = _accessInquiry.Search(query);
            AccessInquiryList.ItemsSource = result.Rows
                .Select(r => new AccessInquiryRowModel(
                    r.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    r.CardNo,
                    r.Direction,
                    r.Granted ? Localizer.T("Settings.AccessInquiryGrantedYes") : Localizer.T("Settings.AccessInquiryGrantedNo"),
                    r.Reason,
                    r.DoorName ?? "—",
                    r.DeviceName ?? "—",
                    r.EmpId ?? "—",
                    r.EmployeeName ?? "—",
                    r.DepartmentName ?? "—"))
                .ToList();
            AccessInquiryStatus.Text = result.Rows.Count == 0
                ? Localizer.T("Settings.AccessInquiryEmpty")
                : result.Truncated
                    ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessInquiryTruncated"), result.Rows.Count, result.Limit)
                    : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessInquiryLoaded"), result.Rows.Count);
        }
        catch (Exception ex)
        {
            AccessInquiryStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessInquiryFailed"), ex.Message);
        }
    }

    private void OnAccessInquiryExportClicked(object sender, RoutedEventArgs e)
    {
        if (BuildInquiryQuery(AccessEventInquiryRepository.MaxLimit) is not { } query)
        {
            return;
        }

        try
        {
            var result = _accessInquiry.Search(query);
            if (result.Rows.Count == 0)
            {
                AccessInquiryStatus.Text = Localizer.T("Settings.AccessInquiryEmpty");
                return;
            }

            var dir = Path.Combine(_dataRoot, "inquiry");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"access-inquiry-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
            File.WriteAllText(path, AccessInquiryCsv.Render(result.Rows), new UTF8Encoding(true));
            AccessInquiryStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessInquiryExported"),
                result.Rows.Count,
                path);
        }
        catch (Exception ex)
        {
            AccessInquiryStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessInquiryFailed"), ex.Message);
        }
    }

    private AccessReportColumns BuildReportColumns()
        => new(
            AccessReportColTimeCheck.IsChecked == true,
            AccessReportColCardCheck.IsChecked == true,
            AccessReportColResultCheck.IsChecked == true,
            AccessReportColReasonCheck.IsChecked == true,
            AccessReportColDoorCheck.IsChecked == true,
            AccessReportColDeviceCheck.IsChecked == true,
            AccessReportColEmpIdCheck.IsChecked == true,
            AccessReportColEmployeeCheck.IsChecked == true,
            AccessReportColDepartmentCheck.IsChecked == true);

    private (DateTime FromUtc, DateTime ToUtc)? TryResolveReportRange()
    {
        var today = DateTime.Now.Date;
        DateTime fromDate;
        DateTime toDate;
        try
        {
            fromDate = string.IsNullOrWhiteSpace(AccessReportFromBox.Text)
                ? today
                : DateTime.ParseExact(AccessReportFromBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            toDate = string.IsNullOrWhiteSpace(AccessReportToBox.Text)
                ? today
                : DateTime.ParseExact(AccessReportToBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            AccessReportStatus.Text = Localizer.T("Settings.AccessReportInvalid");
            return null;
        }

        var fromUtc = DateTime.SpecifyKind(fromDate, DateTimeKind.Local).ToUniversalTime();
        var toUtc = DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Local).ToUniversalTime();
        if (fromUtc >= toUtc)
        {
            AccessReportStatus.Text = Localizer.T("Settings.AccessReportInvalid");
            return null;
        }

        return (fromUtc, toUtc);
    }

    private void OnAccessReportExportClicked(object sender, RoutedEventArgs e)
    {
        if (TryResolveReportRange() is not { } range)
        {
            return;
        }

        try
        {
            var rows = _accessInquiry.SearchReport(new AccessInquiryQuery(
                FromUtc: range.FromUtc,
                ToUtc: range.ToUtc,
                Limit: AccessEventInquiryRepository.ReportMaxLimit)).Rows;
            if (rows.Count == 0)
            {
                AccessReportStatus.Text = Localizer.T("Settings.AccessReportEmpty");
                return;
            }

            var dir = Path.Combine(_dataRoot, "reports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"access-report-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
            File.WriteAllText(path, AccessReportCsv.Render(rows, BuildReportColumns()), new UTF8Encoding(true));
            AccessReportStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessReportExported"), rows.Count, path);
        }
        catch (Exception ex)
        {
            AccessReportStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessReportFailed"), ex.Message);
        }
    }

    private void OnAccessReportDailyClicked(object sender, RoutedEventArgs e)
    {
        if (TryResolveReportRange() is not { } range)
        {
            return;
        }

        try
        {
            var rows = _accessInquiry.SearchReport(new AccessInquiryQuery(
                FromUtc: range.FromUtc,
                ToUtc: range.ToUtc,
                Limit: AccessEventInquiryRepository.ReportMaxLimit)).Rows;
            var files = AccessDailyReport.Build(rows, BuildReportColumns(), TimeZoneInfo.Local.GetUtcOffset(DateTime.Now));
            if (files.Count == 0)
            {
                AccessReportStatus.Text = Localizer.T("Settings.AccessReportEmpty");
                return;
            }

            var dir = Path.Combine(_dataRoot, "reports");
            Directory.CreateDirectory(dir);
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(dir, file.FileName), file.Content, new UTF8Encoding(true));
            }

            AccessReportStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessReportDailyExported"), files.Count, dir);
        }
        catch (Exception ex)
        {
            AccessReportStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessReportFailed"), ex.Message);
        }
    }

    private void OnAccessBackupExportClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.Combine(_dataRoot, "backup");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"access-config-backup-{DateTime.UtcNow:yyyyMMddHHmmss}.json");
            var json = _accessBackup.Export();
            File.WriteAllText(path, json, new UTF8Encoding(false));
            AccessBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupExported"), json.Length, path);
        }
        catch (Exception ex)
        {
            AccessBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), ex.Message);
        }
    }


    /// <summary>自動備份排程（§269）：讀設定鍵回填控制項並顯示上次備份狀態。</summary>
    private void ReloadAccessAutoBackup()
    {
        var auto = AccessConfigAutoBackupPolicy.ReadSettings(_settings);
        AccessAutoBackupEnabledCheck.IsChecked = auto.Enabled;
        AccessAutoBackupIntervalBox.Text = auto.IntervalHours.ToString(CultureInfo.InvariantCulture);
        AccessAutoBackupDailyBox.Text = auto.DailyTime;
        AccessAutoBackupKeepBox.Text = auto.KeepCount.ToString(CultureInfo.InvariantCulture);
        AccessAutoBackupNotifyBox.Text = auto.NotifyAfterFailures.ToString(CultureInfo.InvariantCulture);
        AccessAutoBackupKeepDaysBox.Text = auto.KeepDays.ToString(CultureInfo.InvariantCulture);
        var count = _accessBackupSnapshots.List().Count;
        AccessAutoBackupStatus.Text = AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings) is { } at
            ? string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessAutoBackupLastRun"),
                SqliteStore.Iso(at),
                AccessConfigAutoBackupPolicy.ReadLastFile(_settings),
                count)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessAutoBackupNever"), count);
    }

    private void OnAccessAutoBackupSaveClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessAutoBackupIntervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !AccessConfigAutoBackupPolicy.IsValidIntervalHours(hours)
            || !int.TryParse(AccessAutoBackupKeepBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var keep)
            || !AccessConfigAutoBackupPolicy.IsValidKeepCount(keep)
            || !int.TryParse(AccessAutoBackupNotifyBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var notifyAfter)
            || !AccessConfigAutoBackupPolicy.IsValidFailNotifyThreshold(notifyAfter)
            || !int.TryParse(AccessAutoBackupKeepDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var keepDays)
            || !AccessConfigAutoBackupPolicy.IsValidKeepDays(keepDays)
            || !AccessConfigAutoBackupPolicy.IsValidDailyTime(AccessAutoBackupDailyBox.Text.Trim()))
        {
            AccessAutoBackupStatus.Text = Localizer.T("Settings.AccessAutoBackupInvalid");
            return;
        }

        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, AccessAutoBackupEnabledCheck.IsChecked == true ? "1" : "0");
        _settings.Set(AccessConfigAutoBackupPolicy.IntervalHoursSettingKey, hours.ToString(CultureInfo.InvariantCulture));
        _settings.Set(
            AccessConfigAutoBackupPolicy.DailyTimeSettingKey,
            AccessConfigAutoBackupPolicy.NormalizeDailyTime(AccessAutoBackupDailyBox.Text.Trim()));
        _settings.Set(AccessConfigAutoBackupPolicy.KeepCountSettingKey, keep.ToString(CultureInfo.InvariantCulture));
        _settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, notifyAfter.ToString(CultureInfo.InvariantCulture));
        _settings.Set(AccessConfigAutoBackupPolicy.KeepDaysSettingKey, keepDays.ToString(CultureInfo.InvariantCulture));
        ReloadAccessAutoBackup();
        AccessAutoBackupStatus.Text = Localizer.T("Settings.AccessAutoBackupSaved");
    }

    private void OnAccessAutoBackupRunClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            using var monitor = new HeliVMS.Alarms.AccessConfigAutoBackupMonitor(_store, _accessBackupSnapshots.Directory);
            var result = monitor.RunNow();
            ReloadAccessAutoBackup();
            ReloadAccessBackupDiffChoices();
            AccessAutoBackupStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessAutoBackupRan"),
                result.FileName ?? "—",
                result.SnapshotCount);
        }
        catch (Exception ex)
        {
            AccessAutoBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), ex.Message);
        }
    }


    private sealed record AccessDiffChoice(string Name, string Label);

    /// <summary>快照差異比對的下拉（§270）：目前設定＋全部快照。</summary>
    private void ReloadAccessBackupDiffChoices()
    {
        ReloadAccessSnapshots();
        var choices = new List<AccessDiffChoice>
        {
            new("current", Localizer.T("Settings.AccessDiffCurrent")),
        };
        choices.AddRange(_accessBackupSnapshots.List().Select(s => new AccessDiffChoice(s.Name, s.Name)));
        var fromPrev = AccessDiffFromCombo.SelectedValue as string;
        var toPrev = AccessDiffToCombo.SelectedValue as string;
        foreach (var combo in new[] { AccessDiffFromCombo, AccessDiffToCombo })
        {
            combo.ItemsSource = choices;
            combo.DisplayMemberPath = nameof(AccessDiffChoice.Label);
            combo.SelectedValuePath = nameof(AccessDiffChoice.Name);
        }

        AccessDiffFromCombo.SelectedValue = choices.Any(c => c.Name == fromPrev) ? fromPrev : "current";
        AccessDiffToCombo.SelectedValue = choices.Any(c => c.Name == toPrev) ? toPrev : choices[^1].Name;
    }

    private sealed record AccessSnapshotRow(string Name, string Display)
    {
        public override string ToString() => Display;
    }

    /// <summary>快照清單與用量（§273）：每份的檔名、大小、時間、列數；超過容量上限時提示。</summary>
    private void ReloadAccessSnapshots()
    {
        var snapshots = _accessBackupSnapshots.ListDetailed();
        var total = snapshots.Sum(static s => s.SizeBytes);
        AccessSnapshotUsageText.Text = total > AccessConfigSnapshotStore.MaxTotalBytes
            ? string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessSnapshotUsageOver"),
                FormatBytes(total),
                FormatBytes(AccessConfigSnapshotStore.MaxTotalBytes))
            : string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessSnapshotUsage"),
                snapshots.Count,
                FormatBytes(total),
                FormatBytes(AccessConfigSnapshotStore.MaxTotalBytes));
        var selected = (AccessSnapshotList.SelectedItem as AccessSnapshotRow)?.Name;
        AccessSnapshotList.ItemsSource = snapshots
            .Select(s => new AccessSnapshotRow(
                s.Name,
                string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Settings.AccessSnapshotRow"),
                    s.Name,
                    FormatBytes(s.SizeBytes),
                    SqliteStore.Iso(s.CreatedAtUtc),
                    s.RowCount)))
            .ToList();
        if (selected is not null)
        {
            AccessSnapshotList.SelectedItem = AccessSnapshotList.Items
                .OfType<AccessSnapshotRow>()
                .FirstOrDefault(r => r.Name == selected);
        }
    }

    private void OnAccessSnapshotDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessSnapshotList.SelectedItem is not AccessSnapshotRow row)
        {
            AccessBackupStatus.Text = Localizer.T("Settings.AccessSnapshotDeleteNone");
            return;
        }

        var confirm = MessageBox.Show(
            this,
            string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessSnapshotDeleteConfirm"), row.Name),
            Localizer.T("Settings.AccessSnapshotDeleteTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (!_accessBackupSnapshots.Delete(row.Name))
        {
            AccessBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), row.Name);
            return;
        }

        _accessAudit.Record(
            null,
            "access.config.snapshot_delete",
            AuditCategories.Access,
            "access_config",
            null,
            $"snapshot={row.Name};manual=1");
        ReloadAccessBackupDiffChoices();
        AccessBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessSnapshotDeleted"), row.Name);
    }

    private void OnAccessDiffRunClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var fromName = AccessDiffFromCombo.SelectedValue as string ?? "current";
            var toName = AccessDiffToCombo.SelectedValue as string ?? "current";
            var fromJson = fromName == "current" ? _accessBackup.Export() : _accessBackupSnapshots.Read(fromName);
            var toJson = toName == "current" ? _accessBackup.Export() : _accessBackupSnapshots.Read(toName);
            if (fromJson is null || toJson is null)
            {
                AccessDiffStatus.Text = Localizer.T("Settings.AccessDiffMissing");
                return;
            }

            var report = new AccessConfigBackupDiff(_store).Compare(fromJson, toJson, fromName, toName);
            if (!report.HasChanges)
            {
                AccessDiffStatus.Text = Localizer.T("Settings.AccessDiffNoChanges");
                return;
            }

            var lines = report.Tables.Select(t =>
                $"{t.Table}: +{t.Added.Count} -{t.Removed.Count} ~{t.Modified.Count}");
            AccessDiffStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessDiffSummary"),
                report.TotalAdded,
                report.TotalModified,
                report.TotalRemoved)
                + " " + string.Join("; ", lines);
        }
        catch (FormatException ex)
        {
            AccessDiffStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessDiffFailed"), ex.Message);
        }
    }

    /// <summary>回滾前先算目前設定與快照的差異並跳確認框（§272）；取消回傳 false。</summary>
    private bool ConfirmRollbackWithDiff(string snapshotName, string json)
    {
        var report = new AccessConfigBackupDiff(_store).Compare(_accessBackup.Export(), json, "current", snapshotName);
        var text = report.HasChanges
            ? string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessBackupRollbackConfirm"),
                snapshotName,
                report.TotalAdded,
                report.TotalModified,
                report.TotalRemoved,
                report.Tables.Count)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupRollbackNoDiff"), snapshotName);
        var answer = MessageBox.Show(
            this,
            text,
            Localizer.T("Settings.AccessBackupRollbackTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        return answer == MessageBoxResult.Yes;
    }

    private void OnAccessBackupRollbackClicked(object sender, RoutedEventArgs e)
    {
        var latest = _accessBackupSnapshots.Latest();
        if (latest is null)
        {
            AccessBackupStatus.Text = Localizer.T("Settings.AccessBackupRollbackNone");
            return;
        }

        try
        {
            var json = _accessBackupSnapshots.Read(latest);
            if (json is null)
            {
                AccessBackupStatus.Text = Localizer.T("Settings.AccessBackupRollbackNone");
                return;
            }

            if (!ConfirmRollbackWithDiff(latest, json))
            {
                AccessBackupStatus.Text = Localizer.T("Settings.AccessBackupRollbackCancelled");
                return;
            }

            var before = _accessBackupSnapshots.Save(_accessBackup.Export());
            var report = _accessBackup.Import(json, dryRun: false, AccessConfigImportMode.Overwrite);
            _accessAudit.Record(
                null,
                "access.config.rollback",
                AuditCategories.Access,
                "access_config",
                null,
                $"snapshot={latest} preSnapshot={before} total={report.TotalRows} imported={report.ImportedRows} errors={report.Errors.Count}");
            AccessBackupStatus.Text = report.Ok
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupRolledBack"), latest, report.ImportedRows)
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupInvalid"), string.Join("; ", report.Errors));
            if (report.Ok)
            {
                ReloadAccessPage();
            }
        }
        catch (Exception ex)
        {
            AccessBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), ex.Message);
        }
    }

    private void OnAccessBackupImportClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("Settings.AccessBackupPickFile"),
            Filter = "JSON (*.json)|*.json|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(dialog.FileName, Encoding.UTF8);
            var dryRun = AccessBackupDryRunCheck.IsChecked == true;
            if (!AccessConfigImportModes.TryParse(ComboTag(AccessBackupModeCombo), out var mode))
            {
                AccessBackupStatus.Text = Localizer.T("Settings.AccessBackupInvalidMode");
                return;
            }

            string? snapshot = null;
            if (!dryRun)
            {
                snapshot = _accessBackupSnapshots.Save(_accessBackup.Export());
            }

            var report = _accessBackup.Import(json, dryRun, mode);
            _accessAudit.Record(
                null,
                "access.config.import",
                AuditCategories.Access,
                "access_config",
                null,
                $"dryRun={report.DryRun} mode={report.Mode} version={report.Version} total={report.TotalRows} imported={report.ImportedRows} skipped={report.SkippedRows} snapshot={snapshot ?? "-"} errors={report.Errors.Count}");
            if (!report.Ok)
            {
                AccessBackupStatus.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Settings.AccessBackupInvalid"),
                    string.Join("; ", report.Errors));
                return;
            }

            AccessBackupStatus.Text = report.DryRun
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupDryRunOk"), report.Tables.Count, report.TotalRows)
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupImported"), report.TotalRows, report.ImportedRows, report.SkippedRows, snapshot ?? "—");
            if (!report.DryRun)
            {
                ReloadAccessPage();
            }
        }
        catch (Exception ex)
        {
            AccessBackupStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), ex.Message);
        }
    }

    private void ReloadAccessPage()
    {
        ReloadAccessOverview();
        ReloadAccessEmployees();
        ReloadAccessPersonDoors();
        ReloadAccessBlockCards();
        ReloadAccessCardFloors();
        ReloadAccessAnomalies();
        ReloadAccessDuressCodes();
        ReloadAccessVisitors();
        ReloadAccessReservations();
        ReloadAccessReaderInquirySelects();
        ReloadAccessCommandDevices();
        ReloadAccessCommandDispatch();
        ReloadAccessLoginRecords();
        ReloadAccessAutoBackup();
        ReloadAccessBackupDiffChoices();
        ReloadAccessAdvancedDoors();
        ReloadAccessInquirySelects();
        var devices = _accessDevices.List();
        AccessDeviceList.ItemsSource = devices
            .Select(d => new AccessDeviceRow(
                d.Id,
                d.Name,
                string.Equals(d.Transport, AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
                    ? $"{d.SerialPort} · {d.InterfaceMode} · {d.BaudRate}"
                    : $"{d.Host}:{d.Port}",
                d.PollMs,
                d.Enabled ? "✓" : "—",
                AccessHeartbeatText(AccessHeartbeatKind.Device, d.Id)))
            .ToList();

        var doorRows = new List<AccessDoorRow>();
        var choices = new List<AccessChoice>();
        foreach (var device in devices)
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                doorRows.Add(new AccessDoorRow(
                    door.Id,
                    device.Name,
                    door.Address.ToString("00"),
                    door.Name,
                    door.DefaultDirection,
                    door.Enabled ? "✓" : "—",
                    AccessHeartbeatText(AccessHeartbeatKind.Door, door.Id)));
                choices.Add(new AccessChoice(door.Id, $"{device.Name} / {door.Address:00} {door.Name}"));
            }
        }

        AccessDoorList.ItemsSource = doorRows;
        AccessDoorDeviceCombo.ItemsSource = devices.Select(d => new AccessChoice(d.Id, d.Name)).ToList();
        AccessDoorDeviceCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessDoorDeviceCombo.SelectedValuePath = nameof(AccessChoice.Id);
        AccessTestDoorCombo.ItemsSource = choices;
        AccessTestDoorCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessTestDoorCombo.SelectedValuePath = nameof(AccessChoice.Id);

        ReloadAccessCardPage();
        ReloadAccessTimePage();
        ReloadAccessHolidayPage();
        ReloadAccessLinkPage();
        ReloadAccessInterlockPage();
        ReloadAccessEventsPage();
        ReloadAccessAttendancePage();
        ReloadAccessStatsPage();
    }

    private void ReloadAccessLinkPage()
    {
        var doors = new List<AccessChoice>();
        foreach (var device in _accessDevices.List())
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                doors.Add(new AccessChoice(door.Id, $"{device.Name} / {door.Address:00} {door.Name}"));
            }
        }

        AccessLinkSourceCombo.ItemsSource = doors;
        AccessLinkSourceCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessLinkSourceCombo.SelectedValuePath = nameof(AccessChoice.Id);
        AccessLinkTargetCombo.ItemsSource = doors.ToList();
        AccessLinkTargetCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessLinkTargetCombo.SelectedValuePath = nameof(AccessChoice.Id);

        var byId = doors.ToDictionary(d => d.Id, d => d.Label);
        AccessLinkList.ItemsSource = _accessLinks.List()
            .Select(l => new AccessLinkRow(
                l.Id,
                byId.TryGetValue(l.SourceDoorId, out var src) ? src : $"#{l.SourceDoorId}",
                byId.TryGetValue(l.TargetDoorId, out var dst) ? dst : $"#{l.TargetDoorId}",
                l.Mode))
            .ToList();
    }

    private void OnAccessAddLinkClicked(object sender, RoutedEventArgs e)
    {
        if (AccessLinkSourceCombo.SelectedValue is not long sourceId || AccessLinkTargetCombo.SelectedValue is not long targetId)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        var mode = AccessLinkModeCombo.SelectedIndex == 1 ? "lock" : "unlock";
        try
        {
            var linkId = _accessLinks.Add(sourceId, targetId, mode);
            _accessAudit.Record(null, "access.doorlink.create", AuditCategories.Access, "access_door_link", linkId, $"src={sourceId} dst={targetId} mode={mode}");
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            ReloadAccessLinkPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteLinkClicked(object sender, RoutedEventArgs e)
    {
        if (AccessLinkList.SelectedItem is not AccessLinkRow row)
        {
            return;
        }

        try
        {
            _accessLinks.Delete(row.Id);
            _accessAudit.Record(null, "access.doorlink.delete", AuditCategories.Access, "access_door_link", row.Id);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessLinkPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    /// <summary>
    /// 門禁總覽（§194）：與 Web §178 共用 <see cref="AccessOverviewBuilder"/>，唯讀；重新整理鈕重算。
    /// </summary>
    private void ReloadAccessOverview()
    {
        try
        {
            var o = AccessOverviewBuilder.Build(_store, DateTime.UtcNow);
            var lines = new[]
            {
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewDevices"), o.DevicesOnline, o.Devices),
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewDoors"), o.DoorsOnline, o.Doors),
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewInterlocks"), o.ActiveInterlocks),
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewEmergency"), o.ActiveEmergencyReleases),
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewAutoOpen"), o.AutoOpenActive),
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewCards"), o.Cards, o.CardsExpiringSoon, o.CardsExpired),
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOverviewToday"), o.GrantedToday, o.DeniedToday),
            };
            AccessOverviewText.Text = string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            AccessOverviewText.Text = ex.Message;
        }
    }

    private void OnAccessOverviewRefreshClicked(object sender, RoutedEventArgs e)
    {
        ReloadAccessOverview();
    }

    private void ReloadAccessInterlockPage()
    {
        var doors = new List<AccessChoice>();
        foreach (var device in _accessDevices.List())
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                doors.Add(new AccessChoice(door.Id, $"{device.Name} / {door.Address:00} {door.Name}"));
            }
        }

        var groups = _accessInterlock.ListGroups();
        AccessInterlockGroupCombo.ItemsSource = groups
            .Select(g => new AccessChoice(g.Id, g.Name))
            .ToList();
        AccessInterlockGroupCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessInterlockGroupCombo.SelectedValuePath = nameof(AccessChoice.Id);
        AccessInterlockDoorCombo.ItemsSource = doors;
        AccessInterlockDoorCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessInterlockDoorCombo.SelectedValuePath = nameof(AccessChoice.Id);

        AccessInterlockList.ItemsSource = BuildAccessInterlockRows();
        AccessEmergencyStatusText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.AccessEmergencyStatus"),
            _accessEmergency.ListActive().Count);
    }

    /// <summary>
    /// 互鎖門組清單的列（§189 狀態欄＋§195 自動刷新共用）：只讀目前門名與開門狀態，不動下拉選單，
    /// 讓每 10 秒的刷新不會洗掉操作員正在選的群組／門。
    /// </summary>
    private List<AccessInterlockRow> BuildAccessInterlockRows()
    {
        var byId = new Dictionary<long, string>();
        foreach (var device in _accessDevices.List())
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                byId[door.Id] = $"{device.Name} / {door.Address:00} {door.Name}";
            }
        }

        var now = DateTime.UtcNow;
        return _accessInterlock.ListGroups()
            .Select(g =>
            {
                var members = _accessInterlock.ListDoorIds(g.Id);
                var state = InterlockStateText(members, now);
                return new AccessInterlockRow(
                    g.Id,
                    g.Name,
                    string.Join(", ", members.Select(id => byId.TryGetValue(id, out var label) ? label : $"#{id}")),
                    state);
            })
            .ToList();
    }

    /// <summary>門禁頁自動刷新節拍（§195，每 10 秒）：離開頁面就停掉；可見時重算總覽與互鎖狀態。</summary>
    private void OnAccessLiveTimerTick(object? sender, EventArgs e)
    {
        if (PageAccess.Visibility != Visibility.Visible)
        {
            _accessLiveTimer.Stop();
            return;
        }

        RefreshAccessLiveState();
    }

    /// <summary>
    /// 刷新門禁頁的唯讀即時狀態（§195）：總覽文字與互鎖清單狀態欄；不重讀卡號／時段等編輯區，
    /// 避免覆蓋操作員正在輸入的內容。
    /// </summary>
    private void RefreshAccessLiveState()
    {
        ReloadAccessOverview();
        try
        {
            AccessInterlockList.ItemsSource = BuildAccessInterlockRows();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    /// <summary>互鎖門組狀態（§189）：成員門有任一道仍在開門時間內 → 顯示「開啟中（剩餘 N 秒）」；否則「—」。</summary>
    private string InterlockStateText(IReadOnlyList<long> doorIds, DateTime utcNow)
    {
        var remaining = 0;
        foreach (var doorId in doorIds)
        {
            if (_accessInterlock.GetOpening(doorId) is { } opening && opening.IsOpenAt(utcNow))
            {
                remaining = Math.Max(remaining, (int)Math.Ceiling((opening.ReleaseUtc - utcNow).TotalSeconds));
            }
        }

        return remaining > 0
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessInterlockActive"), remaining)
            : "—";
    }

    private void OnAccessRefreshInterlockClicked(object sender, RoutedEventArgs e)
    {
        ReloadAccessInterlockPage();
    }

    /// <summary>
    /// 刷卡記錄（§190）：唯讀查詢 door_events（門／卡號／放行／筆數上限 1–500），新到舊排序；
    /// 門名用「控制器 / 位址 門名」，時間以本地時區顯示。失敗只寫狀態列不丟例外。
    /// </summary>
    private void ReloadAccessEventsPage()
    {
        var doors = new List<AccessChoice> { new(0, Localizer.T("Settings.AccessEventsAllDoors")) };
        foreach (var device in _accessDevices.List())
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                doors.Add(new AccessChoice(door.Id, $"{device.Name} / {door.Address:00} {door.Name}"));
            }
        }

        var selectedDoor = AccessEventsDoorCombo.SelectedValue is long doorId ? doorId : 0L;
        AccessEventsDoorCombo.ItemsSource = doors;
        AccessEventsDoorCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessEventsDoorCombo.SelectedValuePath = nameof(AccessChoice.Id);
        AccessEventsDoorCombo.SelectedValue = selectedDoor;

        var limit = int.TryParse(AccessEventsLimitBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLimit)
            ? Math.Clamp(parsedLimit, 1, 500)
            : 100;
        var card = AccessEventsCardBox.Text.Trim();
        bool? granted = AccessEventsGrantedCombo.SelectedIndex switch
        {
            1 => true,
            2 => false,
            _ => null,
        };
        try
        {
            var rows = _accessEvents.Query(new DoorEventQuery(
                DoorId: selectedDoor > 0 ? (int)selectedDoor : null,
                CardId: card.Length > 0 ? card : null,
                Granted: granted,
                Limit: limit));
            _accessEventRows = rows.Select(ToAccessEventRow).ToList();
            AccessEventsList.ItemsSource = _accessEventRows;
            AccessEventsStatusText.Text = rows.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessEventsLoaded"), rows.Count)
                : Localizer.T("Settings.AccessEventsEmpty");
            // 勾著「即時更新」時確保已訂閱（宿主可能在開窗後才設定）。
            if (AccessEventsLiveCheck.IsChecked == true)
            {
                SetAccessEventsLive(true);
            }
        }
        catch (Exception ex)
        {
            AccessEventsStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessEventsFailed"), ex.Message);
        }
    }

    private void OnAccessQueryEventsClicked(object sender, RoutedEventArgs e)
    {
        ReloadAccessEventsPage();
    }

    /// <summary>一筆刷卡事件 → 清單列（§190／§196 共用）：時間本地時區、門名查不到顯示 #id、放行欄在地化。</summary>
    private AccessEventRow ToAccessEventRow(DoorEvent e)
    {
        var doorLabel = $"#{e.DoorId}";
        if (_accessDoors.Get(e.DoorId) is { } door && _accessDevices.Get(door.DeviceId) is { } device)
        {
            doorLabel = $"{device.Name} / {door.Address:00} {door.Name}";
        }

        return new AccessEventRow(
            e.Id,
            e.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            doorLabel,
            e.CardId,
            e.Direction,
            Localizer.T(e.Granted ? "Settings.AccessEventsGrantedYes" : "Settings.AccessEventsGrantedNo"),
            e.Reason);
    }

    private void OnAccessEventsLiveChanged(object sender, RoutedEventArgs e)
    {
        SetAccessEventsLive(AccessEventsLiveCheck.IsChecked == true);
    }

    /// <summary>
    /// 即時更新開關（§196）：勾選＝訂閱 <see cref="PongeeAccessHost.DoorEventInserted"/>，新事件插到清單最前面；
    /// 取消或關窗即退訂，不留下事件處理器。
    /// </summary>
    private void SetAccessEventsLive(bool on)
    {
        if (on)
        {
            if (!_accessEventsLiveSubscribed && AccessHost is { } host)
            {
                host.DoorEventInserted += OnAccessHostDoorEvent;
                _accessEventsLiveSubscribed = true;
            }

            return;
        }

        if (_accessEventsLiveSubscribed && AccessHost is { } subscribed)
        {
            subscribed.DoorEventInserted -= OnAccessHostDoorEvent;
        }

        _accessEventsLiveSubscribed = false;
    }

    /// <summary>輪詢執行緒來的刷卡事件（§196）：切回 UI 執行緒後插入清單最前面，重複 id 忽略、上限 500 列。</summary>
    private void OnAccessHostDoorEvent(object? sender, DoorEvent doorEvent)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_accessEventsLiveSubscribed)
            {
                return;
            }

            if (_accessEventRows.Any(r => r.Id == doorEvent.Id))
            {
                return;
            }

            _accessEventRows.Insert(0, ToAccessEventRow(doorEvent));
            if (_accessEventRows.Count > 500)
            {
                _accessEventRows.RemoveAt(_accessEventRows.Count - 1);
            }

            AccessEventsList.ItemsSource = null;
            AccessEventsList.ItemsSource = _accessEventRows;
            AccessEventsStatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessEventsLoaded"),
                _accessEventRows.Count);
        }));
    }

    /// <summary>
    /// 進出報表（§192，對齊 §179／§180）：查詢區間以本地日期解析（起日 00:00 含、迄日隔日 00:00 不含；
    /// 留空＝最近 7 天），上限 <see cref="AccessAttendancePolicy.MaxRangeDays"/> 天；失敗回 null 並寫狀態列。
    /// </summary>
    private AttendanceRange? TryResolveAttendanceRange()
    {
        var today = DateTime.Now.Date;
        DateTime fromDate;
        DateTime toDate;
        try
        {
            fromDate = string.IsNullOrWhiteSpace(AccessAttendanceFromBox.Text)
                ? today.AddDays(-6)
                : DateTime.ParseExact(AccessAttendanceFromBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
            toDate = string.IsNullOrWhiteSpace(AccessAttendanceToBox.Text)
                ? today
                : DateTime.ParseExact(AccessAttendanceToBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            AccessAttendanceStatusText.Text = Localizer.T("Settings.AccessAttendanceRangeInvalid");
            return null;
        }

        var fromUtc = DateTime.SpecifyKind(fromDate, DateTimeKind.Local).ToUniversalTime();
        var toUtc = DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Local).ToUniversalTime();
        if (fromUtc >= toUtc || (toUtc - fromUtc).TotalDays > AccessAttendancePolicy.MaxRangeDays)
        {
            AccessAttendanceStatusText.Text = Localizer.T("Settings.AccessAttendanceRangeInvalid");
            return null;
        }

        return new AttendanceRange(fromUtc, toUtc, TimeZoneInfo.Local.GetUtcOffset(DateTime.Now));
    }

    private static string FormatAttendanceTime(DateTime? utc) =>
        utc is { } value
            ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "—";

    private void ReloadAccessAttendancePage()
    {
        if (TryResolveAttendanceRange() is not { } range)
        {
            return;
        }

        try
        {
            var rows = _accessEvents.Query(new DoorEventQuery(FromUtc: range.FromUtc, ToUtc: range.ToUtc, Limit: 50_000));
            var days = AccessAttendancePolicy.Build(rows, range.Offset);
            var cards = AccessAttendancePolicy.BuildCardSummary(days);
            AccessAttendanceDayList.ItemsSource = days
                .Select(d => new AccessAttendanceDayRow(
                    d.Date,
                    d.CardId,
                    FormatAttendanceTime(d.FirstInUtc),
                    FormatAttendanceTime(d.LastOutUtc),
                    d.InCount,
                    d.OutCount,
                    d.DeniedCount,
                    d.SpanMinutes?.ToString(CultureInfo.InvariantCulture) ?? "—"))
                .ToList();
            AccessAttendanceCardList.ItemsSource = cards
                .Select(c => new AccessAttendanceCardRow(
                    c.CardId,
                    FormatAttendanceTime(c.FirstInUtc),
                    FormatAttendanceTime(c.LastOutUtc),
                    c.InCount,
                    c.OutCount,
                    c.DeniedCount,
                    c.TotalSpanMinutes?.ToString(CultureInfo.InvariantCulture) ?? "—",
                    c.Days))
                .ToList();
            AccessAttendanceStatusText.Text = days.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessAttendanceLoaded"), days.Count, cards.Count)
                : Localizer.T("Settings.AccessAttendanceEmpty");
        }
        catch (Exception ex)
        {
            AccessAttendanceStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessAttendanceFailed"), ex.Message);
        }
    }

    private void OnAccessQueryAttendanceClicked(object sender, RoutedEventArgs e)
    {
        ReloadAccessAttendancePage();
    }

    /// <summary>
    /// 門禁統計圖表（§197，對齊 §186 的 /api/access/stats 分桶）：日桶看最近 14 天、時桶看最近 24 小時，
    /// 自繪 Canvas 堆疊長條（放行綠／拒絕紅）＋總計文字；失敗只寫狀態列。
    /// </summary>
    private void ReloadAccessStatsPage()
    {
        var hourly = AccessStatsBucketCombo.SelectedIndex == 1;
        var now = DateTime.UtcNow;
        DateTime fromUtc;
        DateTime toUtc;
        if (hourly)
        {
            fromUtc = now.AddHours(-24);
            toUtc = now.AddHours(1);
        }
        else
        {
            var todayLocal = DateTime.Now.Date;
            fromUtc = DateTime.SpecifyKind(todayLocal.AddDays(-13), DateTimeKind.Local).ToUniversalTime();
            toUtc = DateTime.SpecifyKind(todayLocal.AddDays(1), DateTimeKind.Local).ToUniversalTime();
        }

        try
        {
            var stats = _accessStats.Query(fromUtc, toUtc, hourly, top: 0);
            AccessStatsLegendText.Text = stats.Total > 0
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessStatsLegend"), stats.Total, stats.Granted, stats.Denied)
                : Localizer.T("Settings.AccessStatsEmpty");
            DrawAccessStatsBars(stats.Buckets);
            AccessStatsStatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessStatsLoaded"),
                stats.Buckets.Count);
        }
        catch (Exception ex)
        {
            AccessStatsCanvas.Children.Clear();
            AccessStatsStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessStatsFailed"), ex.Message);
        }
    }

    /// <summary>在 Canvas 上畫最近 24 個分桶的堆疊長條（下綠上紅），柱高＝該桶總數 ÷ 最大桶。</summary>
    private void DrawAccessStatsBars(IReadOnlyList<AccessStatsBucket> buckets)
    {
        AccessStatsCanvas.Children.Clear();
        var recent = buckets.Count > 24 ? buckets.Skip(buckets.Count - 24).ToList() : buckets.ToList();
        if (recent.Count == 0)
        {
            return;
        }

        const double canvasWidth = 640;
        const double canvasHeight = 160;
        const double topPad = 6;
        var max = Math.Max(1, recent.Max(b => b.Total));
        var slot = (canvasWidth - 16) / recent.Count;
        var barWidth = Math.Min(20, Math.Max(4, slot - 2));
        var grantedBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0xC8, 0x78));
        var deniedBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0x50, 0x50));
        for (var i = 0; i < recent.Count; i++)
        {
            var bucket = recent[i];
            var totalHeight = (canvasHeight - topPad) * bucket.Total / max;
            var deniedHeight = bucket.Total > 0 ? totalHeight * bucket.Denied / bucket.Total : 0;
            var grantedHeight = totalHeight - deniedHeight;
            var left = 8 + (i * slot) + ((slot - barWidth) / 2);
            var grantedRect = new Rectangle
            {
                Width = barWidth,
                Height = grantedHeight,
                Fill = grantedBrush,
                ToolTip = $"{bucket.Key}  {bucket.Total}",
            };
            Canvas.SetLeft(grantedRect, left);
            Canvas.SetTop(grantedRect, canvasHeight - grantedHeight);
            AccessStatsCanvas.Children.Add(grantedRect);
            if (deniedHeight > 0)
            {
                var deniedRect = new Rectangle
                {
                    Width = barWidth,
                    Height = deniedHeight,
                    Fill = deniedBrush,
                    ToolTip = $"{bucket.Key}  {bucket.Total}",
                };
                Canvas.SetLeft(deniedRect, left);
                Canvas.SetTop(deniedRect, canvasHeight - totalHeight);
                AccessStatsCanvas.Children.Add(deniedRect);
            }
        }
    }

    private void OnAccessQueryAccessStatsClicked(object sender, RoutedEventArgs e)
    {
        ReloadAccessStatsPage();
    }

    /// <summary>匯出進出報表 CSV（§192）：與 Web §180 同一份 <see cref="AccessAttendanceCsv"/>（日明細＋依卡彙總兩段，UTF-8 BOM）。</summary>
    private void OnAccessExportAttendanceClicked(object sender, RoutedEventArgs e)
    {
        if (TryResolveAttendanceRange() is not { } range)
        {
            return;
        }

        try
        {
            var rows = _accessEvents.Query(new DoorEventQuery(FromUtc: range.FromUtc, ToUtc: range.ToUtc, Limit: 50_000));
            var days = AccessAttendancePolicy.Build(rows, range.Offset);
            var cards = AccessAttendancePolicy.BuildCardSummary(days);
            if (days.Count == 0)
            {
                AccessAttendanceStatusText.Text = Localizer.T("Settings.AccessAttendanceEmpty");
                return;
            }

            var dir = Path.Combine(_dataRoot, "attendance");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"attendance-{DateTime.UtcNow:yyyyMMddHHmmss}.csv");
            File.WriteAllText(path, AccessAttendanceCsv.Render(days, cards, "all"), new UTF8Encoding(true));
            AccessAttendanceStatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessAttendanceExported"),
                days.Count,
                path);
        }
        catch (Exception ex)
        {
            AccessAttendanceStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessAttendanceFailed"), ex.Message);
        }
    }

    private void OnAccessAddInterlockClicked(object sender, RoutedEventArgs e)
    {
        var name = AccessInterlockNameBox.Text.Trim();
        if (name.Length == 0)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            var id = _accessInterlock.AddGroup(name);
            _accessAudit.Record(null, "access.interlock.create", AuditCategories.Access, "access_interlock_group", id, name);
            AccessInterlockNameBox.Text = string.Empty;
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            ReloadAccessInterlockPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteInterlockClicked(object sender, RoutedEventArgs e)
    {
        if (AccessInterlockList.SelectedItem is not AccessInterlockRow row)
        {
            return;
        }

        try
        {
            _accessInterlock.DeleteGroup(row.Id);
            _accessAudit.Record(null, "access.interlock.delete", AuditCategories.Access, "access_interlock_group", row.Id);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessInterlockPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessAddInterlockDoorClicked(object sender, RoutedEventArgs e)
    {
        if (AccessInterlockGroupCombo.SelectedValue is not long groupId || AccessInterlockDoorCombo.SelectedValue is not long doorId)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            _accessInterlock.AddDoor(groupId, doorId);
            _accessAudit.Record(null, "access.interlock.adddoor", AuditCategories.Access, "access_interlock_group", groupId, $"door={doorId}");
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            ReloadAccessInterlockPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessRemoveInterlockDoorClicked(object sender, RoutedEventArgs e)
    {
        if (AccessInterlockGroupCombo.SelectedValue is not long groupId || AccessInterlockDoorCombo.SelectedValue is not long doorId)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            _accessInterlock.RemoveDoor(groupId, doorId);
            _accessAudit.Record(null, "access.interlock.removedoor", AuditCategories.Access, "access_interlock_group", groupId, $"door={doorId}");
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessInterlockPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void ReloadAccessCardPage()
    {
        AccessCardList.ItemsSource = _accessCards.List()
            .Select(c => new AccessCardRow(
                c.Id,
                c.CardNo,
                c.Name,
                c.ValidFromUtc?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                c.ValidToUtc?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
                c.Enabled ? "✓" : "—",
                c.Enabled))
            .ToList();

        var doors = new List<AccessChoice>();
        foreach (var device in _accessDevices.List())
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                doors.Add(new AccessChoice(door.Id, $"{device.Name} / {door.Address:00} {door.Name}"));
            }
        }

        var freeChoices = new List<AccessChoice> { new(0, Localizer.T("Settings.AccessDoorFreeAccessNone")) };
        freeChoices.AddRange(_accessTime.ListGroups().Select(g => new AccessChoice(g.Id, g.Name)));
        AccessDoorFreeAccessCombo.ItemsSource = freeChoices;
        AccessDoorFreeAccessCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessDoorFreeAccessCombo.SelectedValuePath = nameof(AccessChoice.Id);

        var timeGroupChoices = new List<AccessChoice> { new(0, Localizer.T("Settings.AccessDoorFreeAccessNone")) };
        timeGroupChoices.AddRange(_accessTime.ListGroups().Select(g => new AccessChoice(g.Id, g.Name)));
        AccessDoorTimeGroupCombo.ItemsSource = timeGroupChoices;
        AccessDoorTimeGroupCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessDoorTimeGroupCombo.SelectedValuePath = nameof(AccessChoice.Id);

        // 自動開門排程（§166）：0＝不自動開門，其餘為時段群組。
        var autoOpenChoices = new List<AccessChoice> { new(0, Localizer.T("Settings.AccessDoorAutoOpenNone")) };
        autoOpenChoices.AddRange(_accessTime.ListGroups().Select(g => new AccessChoice(g.Id, g.Name)));
        AccessDoorAutoOpenCombo.ItemsSource = autoOpenChoices;
        AccessDoorAutoOpenCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessDoorAutoOpenCombo.SelectedValuePath = nameof(AccessChoice.Id);

        // 門→攝影機頻道綁定（§157）：刷卡事件連動該頻道的事件錄影、截圖與回放書籤。
        var cameraChoices = new List<AccessChoice> { new(0, Localizer.T("Settings.AccessDoorCameraNone")) };
        cameraChoices.AddRange(_channels.List().Select(c => new AccessChoice(c.Id, c.Name)));
        AccessDoorCameraCombo.ItemsSource = cameraChoices;
        AccessDoorCameraCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessDoorCameraCombo.SelectedValuePath = nameof(AccessChoice.Id);

        AccessCardDoorCombo.ItemsSource = doors;
        AccessCardDoorCombo.DisplayMemberPath = nameof(AccessChoice.Label);
        AccessCardDoorCombo.SelectedValuePath = nameof(AccessChoice.Id);
        ReloadAccessCardDoors();

        _suppressAccessParser = true;
        try
        {
            AccessParserCombo.ItemsSource = new[]
            {
                new AccessChoice(0, Localizer.T("Settings.AccessParserRaw")),
                new AccessChoice(1, Localizer.T("Settings.AccessParserStructured")),
            };
            AccessParserCombo.DisplayMemberPath = nameof(AccessChoice.Label);
            AccessParserCombo.SelectedIndex = AccessRecordParserSetting.IsStructured(
                _settings.Get(AccessRecordParserSetting.Key)) ? 1 : 0;
        }
        finally
        {
            _suppressAccessParser = false;
        }

        ReloadAccessHeartbeatMissed();
    }

    /// <summary>心跳失聯門檻（§158）：把目前設定值帶進輸入框（未設定＝預設 3）。</summary>
    private void ReloadAccessHeartbeatMissed()
    {
        AccessHeartbeatMissedBox.Text = AccessHeartbeatPolicy.ReadMissedThreshold(_store)
            .ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>套用心跳失聯門檻（§158）：驗 1–20 → 寫共用設定 → 重套監看器（新門檻立即生效）。</summary>
    private void OnApplyAccessHeartbeatMissedClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessHeartbeatMissedBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var missed)
            || !AccessHeartbeatPolicy.IsValidMissedThreshold(missed))
        {
            AccessHeartbeatMissedStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        _settings.Set(AccessHeartbeatPolicy.MissedSettingKey, missed.ToString(CultureInfo.InvariantCulture));
        AccessHost?.RefreshAndStart();
        AccessHeartbeatMissedStatusText.Text = string.Format(
            Localizer.T("Settings.AccessHeartbeatMissedApplied"), missed);
    }

    private void OnAccessParserChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAccessParser)
        {
            return;
        }

        var structured = AccessParserCombo.SelectedIndex == 1;
        _settings.Set(
            AccessRecordParserSetting.Key,
            structured ? AccessRecordParserSetting.Structured : AccessRecordParserSetting.Raw);
        AccessStatusText.Text = structured
            ? Localizer.T("Settings.AccessParserStructured")
            : Localizer.T("Settings.AccessParserRaw");
    }

    /// <summary>卡號↔卡機權限的顯示文字：allow／deny 依語系顯示，未知值原樣顯示。</summary>
    private static string AccessCardDoorModeText(string mode)
    {
        if (string.Equals(mode, "allow", StringComparison.OrdinalIgnoreCase))
        {
            return Localizer.T("Settings.AccessCardDoorModeAllow");
        }

        if (string.Equals(mode, "deny", StringComparison.OrdinalIgnoreCase))
        {
            return Localizer.T("Settings.AccessCardDoorModeDeny");
        }

        return mode;
    }

    private void ReloadAccessCardDoors()
    {
        if (AccessCardList.SelectedItem is not AccessCardRow card)
        {
            AccessCardDoorList.ItemsSource = null;
            return;
        }

        var doors = new List<AccessChoice>();
        foreach (var device in _accessDevices.List())
        {
            foreach (var door in _accessDoors.ListByDevice(device.Id))
            {
                doors.Add(new AccessChoice(door.Id, $"{device.Name} / {door.Address:00} {door.Name}"));
            }
        }

        var byId = doors.ToDictionary(d => d.Id, d => d.Label);
        AccessCardDoorList.ItemsSource = _accessPermissions.ListByCard(card.Id)
            .Select(p => new AccessCardDoorRow(
                byId.TryGetValue(p.DoorId, out var label) ? label : $"#{p.DoorId}",
                AccessCardDoorModeText(p.Mode)))
            .ToList();
    }

    private void OnAccessCardSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 選取卡號時把現值帶進編輯欄位（§164），否則按「更新選取卡號」會把別的卡號資料寫進去。
        if (AccessCardList.SelectedItem is AccessCardRow card)
        {
            AccessCardNoBox.Text = card.CardNo;
            AccessCardNameBox.Text = card.Name;
            AccessCardFromBox.Text = card.ValidFrom;
            AccessCardToBox.Text = card.ValidTo;
            AccessCardEnabledCheck.IsChecked = card.EnabledOn;
        }

        ReloadAccessCardDoors();
    }

    private void OnAccessAllowDoorClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCardList.SelectedItem is not AccessCardRow card || AccessCardDoorCombo.SelectedValue is not long doorId)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            _accessPermissions.Set(card.Id, doorId, allowed: true);
            _accessAudit.Record(null, "access.permission.allow", AuditCategories.Access, "access_card", card.Id, $"door={doorId}");
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            ReloadAccessCardDoors();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessRevokeDoorClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCardList.SelectedItem is not AccessCardRow card || AccessCardDoorCombo.SelectedValue is not long doorId)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            _accessPermissions.Revoke(card.Id, doorId);
            _accessAudit.Record(null, "access.permission.revoke", AuditCategories.Access, "access_card", card.Id, $"door={doorId}");
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessCardDoors();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }


    /// <summary>讀卡機參數（§238）：把門清單填進下拉並載入目前選取那扇門的參數（只存與顯示，不下發）。</summary>
    private void ReloadAccessReaderParams()
    {
        var selected = (AccessReaderDoorCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var doors = _accessDoors.List();
        AccessReaderDoorCombo.Items.Clear();
        foreach (var door in doors)
        {
            AccessReaderDoorCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{door.Name} (#{door.Id})",
                Tag = door.Id.ToString(CultureInfo.InvariantCulture),
            });
        }

        if (AccessReaderDoorCombo.Items.Count == 0)
        {
            AccessReaderParamsStatus.Text = Localizer.T("Settings.ReaderParamsNeedDoor");
            return;
        }

        var index = 0;
        for (var i = 0; i < AccessReaderDoorCombo.Items.Count; i++)
        {
            if ((AccessReaderDoorCombo.Items[i] as ComboBoxItem)?.Tag as string == selected)
            {
                index = i;
                break;
            }
        }

        AccessReaderDoorCombo.SelectedIndex = index;
        LoadAccessReaderParams();
    }

    private long SelectedReaderDoorId()
        => (AccessReaderDoorCombo.SelectedItem as ComboBoxItem)?.Tag is string tag
           && long.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : 0;

    private void OnAccessReaderDoorChanged(object sender, SelectionChangedEventArgs e) => LoadAccessReaderParams();

    private void LoadAccessReaderParams()
    {
        var doorId = SelectedReaderDoorId();
        if (doorId == 0)
        {
            return;
        }

        var p = _accessReaderParams.Get(doorId);
        if (p is null)
        {
            AccessReaderParamsStatus.Text = Localizer.T("Settings.ReaderParamsNeedDoor");
            return;
        }

        AccessReaderParamOpenSecCodeBox.Text = p.OpenSecCode.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamRepeatCardTimeBox.Text = p.RepeatCardTime.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamTrialErrorBox.Text = p.TrialError.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamAntiCollisionBox.Text = p.AntiCollision.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamWatchSecondsBox.Text = p.WatchSeconds.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamCardDigitsBox.Text = p.CardDigits.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamChannelBox.Text = p.Channel.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamUploadTimeoutMsBox.Text = p.UploadTimeoutMs.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamRevTimeoutMsBox.Text = p.RevTimeoutMs.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamAutoClearHoursBox.Text = p.AutoClearHours.ToString(CultureInfo.InvariantCulture);
        AccessReaderParamCardFormatBox.Text = p.CardFormat ?? string.Empty;
        AccessReaderParamCardSwitchTimezoneBox.Text = p.CardSwitchTimezone ?? string.Empty;
        AccessReaderParamIpPhoneBox.Text = p.IpPhone ?? string.Empty;
        AccessReaderParamIpAddressBox.Text = p.IpAddress ?? string.Empty;
        AccessReaderParamWatchCheck.IsChecked = p.Watch != 0;
        AccessReaderParamSafetyCheck.IsChecked = p.Safety != 0;
        AccessReaderParamSupport24GCheck.IsChecked = p.Support24G != 0;
        AccessReaderParamPersonModeCheck.IsChecked = p.PersonMode != 0;
        AccessReaderParamDuressPersonCheck.IsChecked = p.DuressPerson != 0;
        AccessReaderParamDuressDoorCheck.IsChecked = p.DuressDoor != 0;
        AccessReaderParamNoAutoClear8700Check.IsChecked = p.NoAutoClear8700 != 0;
        AccessReaderParamErrorSaveCheck.IsChecked = p.ErrorSave != 0;
        AccessReaderParamAutoTimeSignalCheck.IsChecked = p.AutoTimeSignal != 0;
        AccessReaderParamSavePushButtonCheck.IsChecked = p.SavePushButton != 0;
        AccessReaderParamShowNameCheck.IsChecked = p.ShowName != 0;
        AccessReaderParamMultiControllerCheck.IsChecked = p.MultiController != 0;
        AccessReaderParamKeypadLockCheck.IsChecked = p.KeypadLock != 0;
        AccessReaderParamCustomMessageCheck.IsChecked = p.CustomMessage != 0;
        AccessReaderParamAntiPassbackClearCheck.IsChecked = p.AntiPassbackClear != 0;
        AccessReaderParamLcdShowEmpIdCheck.IsChecked = p.LcdShowEmpId != 0;
        AccessReaderParamAdvancedTimeSignalCheck.IsChecked = p.AdvancedTimeSignal != 0;
        SelectComboTag(AccessReaderParamOpCardCombo, p.OpCard);
        SelectComboTag(AccessReaderParamPollingCombo, p.Polling.ToString(CultureInfo.InvariantCulture));
        SelectComboTag(AccessReaderParamConnectModeCombo, p.ConnectMode);
        SelectComboTag(AccessReaderParamReaderTypeCombo, p.ReaderType ?? string.Empty);
        AccessReaderParamsStatus.Text = DescribeOpenSec(p.OpenSecCode);
    }

    private static void SelectComboTag(ComboBox combo, string tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem { Tag: string value } && value == tag)
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = -1;
    }

    private static string ComboTag(ComboBox combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;

    private static string DescribeOpenSec(int code)
        => code <= 0
            ? Localizer.T("Settings.ReaderParamsOpenSecOff")
            : code >= 99
                ? Localizer.T("Settings.ReaderParamsOpenSecContinuous")
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.ReaderParamsOpenSecSeconds"), code / 2.0);

    private static int IntText(ComboBox box, int fallback)
        => int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    /// <summary>儲存讀卡機參數（§238）：驗證失敗時把訊息顯示在狀態列，不讓例外往上冒。</summary>
    private void OnAccessReaderParamsSaveClicked(object sender, RoutedEventArgs e)
    {
        var doorId = SelectedReaderDoorId();
        if (doorId == 0)
        {
            AccessReaderParamsStatus.Text = Localizer.T("Settings.ReaderParamsNeedDoor");
            return;
        }

        var current = _accessReaderParams.Get(doorId) ?? new AccessReaderParams();
        var next = current with
        {
            OpenSecCode = IntText(AccessReaderParamOpenSecCodeBox, current.OpenSecCode),
            RepeatCardTime = IntText(AccessReaderParamRepeatCardTimeBox, current.RepeatCardTime),
            TrialError = IntText(AccessReaderParamTrialErrorBox, current.TrialError),
            AntiCollision = IntText(AccessReaderParamAntiCollisionBox, current.AntiCollision),
            WatchSeconds = IntText(AccessReaderParamWatchSecondsBox, current.WatchSeconds),
            CardDigits = IntText(AccessReaderParamCardDigitsBox, current.CardDigits),
            Channel = IntText(AccessReaderParamChannelBox, current.Channel),
            UploadTimeoutMs = IntText(AccessReaderParamUploadTimeoutMsBox, current.UploadTimeoutMs),
            RevTimeoutMs = IntText(AccessReaderParamRevTimeoutMsBox, current.RevTimeoutMs),
            AutoClearHours = IntText(AccessReaderParamAutoClearHoursBox, current.AutoClearHours),
            CardFormat = NullIfBlank(AccessReaderParamCardFormatBox.Text),
            CardSwitchTimezone = NullIfBlank(AccessReaderParamCardSwitchTimezoneBox.Text),
            IpPhone = NullIfBlank(AccessReaderParamIpPhoneBox.Text),
            IpAddress = NullIfBlank(AccessReaderParamIpAddressBox.Text),
            Watch = AccessReaderParamWatchCheck.IsChecked == true ? 1 : 0,
            Safety = AccessReaderParamSafetyCheck.IsChecked == true ? 1 : 0,
            Support24G = AccessReaderParamSupport24GCheck.IsChecked == true ? 1 : 0,
            PersonMode = AccessReaderParamPersonModeCheck.IsChecked == true ? 1 : 0,
            DuressPerson = AccessReaderParamDuressPersonCheck.IsChecked == true ? 1 : 0,
            DuressDoor = AccessReaderParamDuressDoorCheck.IsChecked == true ? 1 : 0,
            NoAutoClear8700 = AccessReaderParamNoAutoClear8700Check.IsChecked == true ? 1 : 0,
            ErrorSave = AccessReaderParamErrorSaveCheck.IsChecked == true ? 1 : 0,
            AutoTimeSignal = AccessReaderParamAutoTimeSignalCheck.IsChecked == true ? 1 : 0,
            SavePushButton = AccessReaderParamSavePushButtonCheck.IsChecked == true ? 1 : 0,
            ShowName = AccessReaderParamShowNameCheck.IsChecked == true ? 1 : 0,
            MultiController = AccessReaderParamMultiControllerCheck.IsChecked == true ? 1 : 0,
            KeypadLock = AccessReaderParamKeypadLockCheck.IsChecked == true ? 1 : 0,
            CustomMessage = AccessReaderParamCustomMessageCheck.IsChecked == true ? 1 : 0,
            AntiPassbackClear = AccessReaderParamAntiPassbackClearCheck.IsChecked == true ? 1 : 0,
            LcdShowEmpId = AccessReaderParamLcdShowEmpIdCheck.IsChecked == true ? 1 : 0,
            AdvancedTimeSignal = AccessReaderParamAdvancedTimeSignalCheck.IsChecked == true ? 1 : 0,
            OpCard = ComboTag(AccessReaderParamOpCardCombo) is { Length: > 0 } opCard ? opCard : current.OpCard,
            Polling = int.TryParse(ComboTag(AccessReaderParamPollingCombo), out var polling) ? polling : current.Polling,
            ConnectMode = ComboTag(AccessReaderParamConnectModeCombo) is { Length: > 0 } connect ? connect : current.ConnectMode,
            ReaderType = NullIfBlank(ComboTag(AccessReaderParamReaderTypeCombo)),
        };

        try
        {
            _accessReaderParams.Save(doorId, next);
            AccessReaderParamsStatus.Text = Localizer.T("Settings.ReaderParamsSaved");
            LoadAccessReaderParams();
        }
        catch (ArgumentException ex)
        {
            AccessReaderParamsStatus.Text = ex.Message;
        }
    }

    private static string? NullIfBlank(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Trim();


    /// <summary>門密碼（§240）：把門清單填進下拉並載入目前選取那扇門的門密碼（只存與顯示，不下發）。</summary>
    private void ReloadAccessDoorPins()
    {
        var selected = (AccessDoorPinsDoorCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        var doors = _accessDoors.List();
        AccessDoorPinsDoorCombo.Items.Clear();
        foreach (var door in doors)
        {
            AccessDoorPinsDoorCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{door.Name} (#{door.Id})",
                Tag = door.Id.ToString(CultureInfo.InvariantCulture),
            });
        }

        if (AccessDoorPinsDoorCombo.Items.Count == 0)
        {
            AccessDoorPinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }

        var index = 0;
        for (var i = 0; i < AccessDoorPinsDoorCombo.Items.Count; i++)
        {
            if ((AccessDoorPinsDoorCombo.Items[i] as ComboBoxItem)?.Tag as string == selected)
            {
                index = i;
                break;
            }
        }

        AccessDoorPinsDoorCombo.SelectedIndex = index;
        LoadAccessDoorPins();
    }

    private long SelectedPinsDoorId()
        => (AccessDoorPinsDoorCombo.SelectedItem as ComboBoxItem)?.Tag is string tag
           && long.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            ? id
            : 0;

    private void OnAccessDoorPinsDoorChanged(object sender, SelectionChangedEventArgs e) => LoadAccessDoorPins();

    private ComboBox[] DoorPinBoxes() =>
    [
        AccessDoorPin1Box, AccessDoorPin2Box, AccessDoorPin3Box, AccessDoorPin4Box,
        AccessDoorPin5Box, AccessDoorPin6Box, AccessDoorPin7Box, AccessDoorPin8Box,
    ];

    private void LoadAccessDoorPins()
    {
        var doorId = SelectedPinsDoorId();
        if (doorId == 0)
        {
            return;
        }

        var pins = _accessDoorPins.Get(doorId);
        if (pins is null)
        {
            AccessDoorPinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }

        var boxes = DoorPinBoxes();
        for (var i = 0; i < boxes.Length; i++)
        {
            boxes[i].Text = pins.Pins[i] ?? string.Empty;
        }

        AccessDoorPinsStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.DoorPinsCount"),
            pins.Count);
    }

    /// <summary>儲存門密碼（§240）：驗證失敗時把訊息顯示在狀態列，不讓例外往上冒。</summary>
    private void OnAccessDoorPinsSaveClicked(object sender, RoutedEventArgs e)
    {
        var doorId = SelectedPinsDoorId();
        if (doorId == 0)
        {
            AccessDoorPinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }

        var boxes = DoorPinBoxes();
        var next = AccessDoorPins.FromPins(boxes.Select(b => b.Text).ToList());
        try
        {
            _accessDoorPins.Save(doorId, next);
            AccessDoorPinsStatus.Text = Localizer.T("Settings.DoorPinsSaved");
            LoadAccessDoorPins();
        }
        catch (ArgumentException ex)
        {
            AccessDoorPinsStatus.Text = ex.Message;
        }
    }

    /// <summary>全部清除門密碼（§240，對應 Pongee ClearPin）。</summary>
    private void OnAccessDoorPinsClearClicked(object sender, RoutedEventArgs e)
    {
        var doorId = SelectedPinsDoorId();
        if (doorId == 0)
        {
            AccessDoorPinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }

        _accessDoorPins.Clear(doorId);
        LoadAccessDoorPins();
        AccessDoorPinsStatus.Text = Localizer.T("Settings.DoorPinsCleared");
    }


    /// <summary>定時切換讀卡模式（§241）：載入 SwitchCard 排程清單並刷新欄位標題（只存與顯示，不下發）。</summary>
    private void ReloadAccessSwitchCards()
    {
        var selected = (AccessSwitchCardList.SelectedItem as AccessSwitchCardRow)?.Id;
        AccessSwitchCardList.ItemsSource = _accessSwitchCards.List()
            .Select(c => new AccessSwitchCardRow(
                c.Id,
                c.SwitchTime,
                SwitchCardModeLabel(c.CardMode),
                AccessSwitchCardRules.WeekdayTextZh(c.WeekdayMask),
                c.Enabled ? "✓" : "—"))
            .ToList();

        if (selected is { } id)
        {
            AccessSwitchCardList.SelectedItem = (AccessSwitchCardList.ItemsSource as IEnumerable<AccessSwitchCardRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardLoaded");
    }

    private static string SwitchCardModeLabel(string mode) => mode switch
    {
        "card_only" => Localizer.T("Settings.SwitchCardMode.card_only"),
        "card_password" => Localizer.T("Settings.SwitchCardMode.card_password"),
        "card_or_pin" => Localizer.T("Settings.SwitchCardMode.card_or_pin"),
        "pin_only" => Localizer.T("Settings.SwitchCardMode.pin_only"),
        _ => mode,
    };

    private int SelectedSwitchCardMask()
    {
        var mask = 0;
        CheckBox[] days = [AccessSwitchCardDay0Check, AccessSwitchCardDay1Check, AccessSwitchCardDay2Check, AccessSwitchCardDay3Check, AccessSwitchCardDay4Check, AccessSwitchCardDay5Check, AccessSwitchCardDay6Check];
        for (var i = 0; i < days.Length; i++)
        {
            if (days[i].IsChecked == true)
            {
                mask |= 1 << i;
            }
        }

        if (AccessSwitchCardHolidayCheck.IsChecked == true)
        {
            mask |= AccessSwitchCardRules.HolidayBit;
        }

        return mask;
    }

    /// <summary>新增或更新排程（§241）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private void OnAccessSwitchCardSaveClicked(object sender, RoutedEventArgs e)
    {
        var time = AccessSwitchCardTimeBox.Text.Trim();
        var mode = (AccessSwitchCardModeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "card_only";
        var mask = SelectedSwitchCardMask();
        var enabled = AccessSwitchCardEnabledCheck.IsChecked == true;
        try
        {
            if (AccessSwitchCardList.SelectedItem is AccessSwitchCardRow row)
            {
                if (!_accessSwitchCards.Update(row.Id, time, mode, mask, enabled))
                {
                    AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardNotFound");
                    return;
                }

                AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardUpdated");
            }
            else
            {
                _accessSwitchCards.Add(time, mode, mask, enabled);
                AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardAdded");
            }

            ReloadAccessSwitchCards();
            AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardSaved");
        }
        catch (ArgumentException ex)
        {
            AccessSwitchCardStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的排程（§241）。</summary>
    private void OnAccessSwitchCardDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessSwitchCardList.SelectedItem is not AccessSwitchCardRow row)
        {
            AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardNeedSelect");
            return;
        }

        if (_accessSwitchCards.Delete(row.Id))
        {
            ReloadAccessSwitchCards();
            AccessSwitchCardStatus.Text = Localizer.T("Settings.SwitchCardDeleted");
        }
    }


    /// <summary>人員基本資料與部門（§242）：載入部門、時間區群組下拉與人員清單（只存與顯示，不下發）。</summary>
    private void ReloadAccessEmployees()
    {
        var departments = _accessEmployees.ListDepartments();
        AccessDepartmentList.ItemsSource = departments
            .Select(d => new AccessDepartmentRow(d.Id, d.Name))
            .ToList();

        AccessEmployeeDepartmentCombo.Items.Clear();
        AccessEmployeeDepartmentCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.EmployeeNone"), Tag = "0" });
        foreach (var d in departments)
        {
            AccessEmployeeDepartmentCombo.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id.ToString(CultureInfo.InvariantCulture) });
        }

        AccessEmployeeTimeGroupCombo.Items.Clear();
        AccessEmployeeTimeGroupCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.EmployeeNone"), Tag = "0" });
        foreach (var g in _accessTime.ListGroups())
        {
            AccessEmployeeTimeGroupCombo.Items.Add(new ComboBoxItem { Content = g.Name, Tag = g.Id.ToString(CultureInfo.InvariantCulture) });
        }

        var selected = (AccessEmployeeList.SelectedItem as AccessEmployeeRow)?.Id;
        AccessEmployeeList.ItemsSource = _accessEmployees.List()
            .Select(e => new AccessEmployeeRow(
                e.Id,
                e.CardNo,
                e.EmpId,
                e.Name,
                e.DepartmentName ?? "—",
                e.IssueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—",
                e.EnableDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—",
                e.DisableDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—",
                e.TimeGroupName ?? "—",
                e.PhotoPath ?? "—",
                e.EsdMode ?? "—"))
            .ToList();

        if (selected is { } id)
        {
            AccessEmployeeList.SelectedItem = (AccessEmployeeList.ItemsSource as IEnumerable<AccessEmployeeRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        AccessEmployeeStatus.Text = Localizer.T("Settings.EmployeeLoaded");
    }

    private void OnAccessDepartmentAddClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            _accessEmployees.AddDepartment(AccessDepartmentNameBox.Text);
            AccessDepartmentNameBox.Text = string.Empty;
            ReloadAccessEmployees();
            AccessDepartmentStatus.Text = Localizer.T("Settings.DepartmentAdded");
        }
        catch (ArgumentException ex)
        {
            AccessDepartmentStatus.Text = ex.Message;
        }
    }

    private void OnAccessDepartmentDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDepartmentList.SelectedItem is not AccessDepartmentRow row)
        {
            AccessDepartmentStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
            return;
        }

        if (_accessEmployees.DeleteDepartment(row.Id))
        {
            ReloadAccessEmployees();
            AccessDepartmentStatus.Text = Localizer.T("Settings.DepartmentDeleted");
        }
    }

    private void OnAccessEmployeeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessEmployeeList.SelectedItem is not AccessEmployeeRow row)
        {
            return;
        }

        var emp = _accessEmployees.Get(row.Id);
        if (emp is null)
        {
            return;
        }

        AccessEmployeeCardNoBox.Text = emp.CardNo;
        AccessEmployeePasswordBox.Text = emp.Password ?? string.Empty;
        AccessEmployeeEmpIdBox.Text = emp.EmpId;
        AccessEmployeeNameBox.Text = emp.Name;
        SelectComboTag(AccessEmployeeDepartmentCombo, (emp.DepartmentId ?? 0).ToString(CultureInfo.InvariantCulture));
        SelectComboTag(AccessEmployeeTimeGroupCombo, (emp.TimeGroupId ?? 0).ToString(CultureInfo.InvariantCulture));
        AccessEmployeeIssueDateBox.Text = emp.IssueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        AccessEmployeeEnableDateBox.Text = emp.EnableDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        AccessEmployeeDisableDateBox.Text = emp.DisableDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        AccessEmployeePhotoBox.Text = emp.PhotoPath ?? string.Empty;
        AccessEmployeeEsdBox.Text = emp.EsdMode ?? string.Empty;
    }

    private static bool TryEmployeeDate(string text, out DateOnly? date, out string error)
    {
        error = string.Empty;
        date = null;
        var value = text.Trim();
        if (value.Length == 0)
        {
            return true;
        }

        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }

        error = Localizer.T("Settings.EmployeeBadDate");
        return false;
    }

    /// <summary>新增或更新人員（§242）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private void OnAccessEmployeeSaveClicked(object sender, RoutedEventArgs e)
    {
        if (!TryEmployeeDate(AccessEmployeeIssueDateBox.Text, out var issue, out var issueError))
        {
            AccessEmployeeStatus.Text = issueError;
            return;
        }

        if (!TryEmployeeDate(AccessEmployeeEnableDateBox.Text, out var enable, out var enableError))
        {
            AccessEmployeeStatus.Text = enableError;
            return;
        }

        if (!TryEmployeeDate(AccessEmployeeDisableDateBox.Text, out var disable, out var disableError))
        {
            AccessEmployeeStatus.Text = disableError;
            return;
        }

        var departmentTag = ComboTag(AccessEmployeeDepartmentCombo);
        var groupTag = ComboTag(AccessEmployeeTimeGroupCombo);
        long? departmentId = long.TryParse(departmentTag, out var depId) && depId > 0 ? depId : null;
        long? timeGroupId = long.TryParse(groupTag, out var groupId) && groupId > 0 ? groupId : null;
        try
        {
            if (AccessEmployeeList.SelectedItem is AccessEmployeeRow row)
            {
                if (!_accessEmployees.Update(
                        row.Id,
                        AccessEmployeeCardNoBox.Text,
                        AccessEmployeeNameBox.Text,
                        AccessEmployeePasswordBox.Text,
                        AccessEmployeeEmpIdBox.Text,
                        departmentId,
                        issue,
                        enable,
                        disable,
                        timeGroupId,
                        AccessEmployeePhotoBox.Text,
                        AccessEmployeeEsdBox.Text))
                {
                    AccessEmployeeStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
                    return;
                }

                ReloadAccessEmployees();
                AccessEmployeeStatus.Text = Localizer.T("Settings.EmployeeUpdated");
            }
            else
            {
                _accessEmployees.Add(
                    AccessEmployeeCardNoBox.Text,
                    AccessEmployeeNameBox.Text,
                    AccessEmployeePasswordBox.Text,
                    AccessEmployeeEmpIdBox.Text,
                    departmentId,
                    issue,
                    enable,
                    disable,
                    timeGroupId,
                    AccessEmployeePhotoBox.Text,
                    AccessEmployeeEsdBox.Text);
                ReloadAccessEmployees();
                AccessEmployeeStatus.Text = Localizer.T("Settings.EmployeeAdded");
            }
        }
        catch (ArgumentException ex)
        {
            AccessEmployeeStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的人員（§242）。</summary>
    private void OnAccessEmployeeDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessEmployeeList.SelectedItem is not AccessEmployeeRow row)
        {
            AccessEmployeeStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
            return;
        }

        if (_accessEmployees.Delete(row.Id))
        {
            ReloadAccessEmployees();
            AccessEmployeeStatus.Text = Localizer.T("Settings.EmployeeDeleted");
        }
    }


    /// <summary>告警時區（§243）：載入 AlarmTZ／FrmAlarmTimer 清單（只存與顯示，不下發）。</summary>
    private void ReloadAccessAlarmTimezones()
    {
        var selected = (AccessAlarmTzList.SelectedItem as AccessAlarmTzRow)?.Id;
        AccessAlarmTzList.ItemsSource = _accessAlarmTimezones.List()
            .Select(z => new AccessAlarmTzRow(
                z.Id,
                z.TzNo.ToString("00", CultureInfo.InvariantCulture),
                z.TzData1.Length == 0 ? "—" : z.TzData1,
                z.TzData2.Length == 0 ? "—" : z.TzData2,
                z.Duration))
            .ToList();

        if (selected is { } id)
        {
            AccessAlarmTzList.SelectedItem = (AccessAlarmTzList.ItemsSource as IEnumerable<AccessAlarmTzRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzLoaded");
    }

    private void OnAccessAlarmTzSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessAlarmTzList.SelectedItem is not AccessAlarmTzRow row)
        {
            return;
        }

        var zone = _accessAlarmTimezones.Get(row.Id);
        if (zone is null)
        {
            return;
        }

        AccessAlarmTzNoBox.Text = zone.TzNo.ToString(CultureInfo.InvariantCulture);
        AccessAlarmTzData1Box.Text = zone.TzData1;
        AccessAlarmTzData2Box.Text = zone.TzData2;
        AccessAlarmTzDurationBox.Text = zone.Duration.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>新增或更新告警時區（§243）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private void OnAccessAlarmTzSaveClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessAlarmTzNoBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tzNo)
            || tzNo is < AccessAlarmTimezoneRules.MinTzNo or > AccessAlarmTimezoneRules.MaxTzNo)
        {
            AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzBadTzNo");
            return;
        }

        var duration = IntText(AccessAlarmTzDurationBox, 0);
        try
        {
            if (AccessAlarmTzList.SelectedItem is AccessAlarmTzRow row)
            {
                if (!_accessAlarmTimezones.Update(
                        row.Id,
                        tzNo,
                        AccessAlarmTzData1Box.Text,
                        AccessAlarmTzData2Box.Text,
                        duration))
                {
                    AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzNeedSelect");
                    return;
                }

                ReloadAccessAlarmTimezones();
                AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzUpdated");
            }
            else
            {
                _accessAlarmTimezones.Add(
                    tzNo,
                    AccessAlarmTzData1Box.Text,
                    AccessAlarmTzData2Box.Text,
                    duration);
                ReloadAccessAlarmTimezones();
                AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzAdded");
            }
        }
        catch (ArgumentException ex)
        {
            AccessAlarmTzStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的告警時區（§243）。</summary>
    private void OnAccessAlarmTzDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessAlarmTzList.SelectedItem is not AccessAlarmTzRow row)
        {
            AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzNeedSelect");
            return;
        }

        if (_accessAlarmTimezones.Delete(row.Id))
        {
            ReloadAccessAlarmTimezones();
            AccessAlarmTzStatus.Text = Localizer.T("Settings.AlarmTzDeleted");
        }
    }


    /// <summary>電梯／樓層控制（§248）：載入樓層群組、門與樓層群組下拉（只存與顯示，不下發）。</summary>
    private void ReloadAccessElevators()
    {
        var elevators = _accessElevators.ListElevators();
        var selected = (AccessElevatorList.SelectedItem as AccessElevatorRow)?.Id;
        AccessElevatorList.ItemsSource = elevators
            .Select(e => new AccessElevatorRow(
                e.Id,
                e.ElevatorNo,
                e.Name,
                e.Access.Length == 0 ? "—" : e.Access,
                e.UploadCode.Length == 0 ? "—" : e.UploadCode))
            .ToList();
        if (selected is { } id)
        {
            AccessElevatorList.SelectedItem = (AccessElevatorList.ItemsSource as IEnumerable<AccessElevatorRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        var doorTag = (AccessDoorElevatorDoorCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        AccessDoorElevatorDoorCombo.Items.Clear();
        foreach (var door in _accessDoors.List())
        {
            AccessDoorElevatorDoorCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{door.Name} (#{door.Address})",
                Tag = door.Id.ToString(CultureInfo.InvariantCulture),
            });
        }

        if (AccessDoorElevatorDoorCombo.Items.Count > 0)
        {
            SelectComboTag(AccessDoorElevatorDoorCombo, doorTag ?? "0");
            if (AccessDoorElevatorDoorCombo.SelectedIndex < 0)
            {
                AccessDoorElevatorDoorCombo.SelectedIndex = 0;
            }
        }

        var elevatorTag = (AccessDoorElevatorElevatorCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        AccessDoorElevatorElevatorCombo.Items.Clear();
        AccessDoorElevatorElevatorCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.ElevatorNone"), Tag = "0" });
        foreach (var e in elevators)
        {
            AccessDoorElevatorElevatorCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{e.ElevatorNo} · {e.Name}",
                Tag = e.ElevatorNo,
            });
        }

        SelectComboTag(AccessDoorElevatorElevatorCombo, elevatorTag ?? "0");
        AccessElevatorStatus.Text = Localizer.T("Settings.ElevatorLoaded");
    }

    private void OnAccessElevatorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessElevatorList.SelectedItem is not AccessElevatorRow row)
        {
            return;
        }

        var elevator = _accessElevators.GetElevator(row.Id);
        if (elevator is null)
        {
            return;
        }

        AccessElevatorNoBox.Text = elevator.ElevatorNo;
        AccessElevatorNameBox.Text = elevator.Name;
        AccessElevatorAccessBox.Text = elevator.Access;
        AccessElevatorUploadCodeBox.Text = elevator.UploadCode;
    }

    /// <summary>新增或更新樓層群組（§248）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private void OnAccessElevatorSaveClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AccessElevatorList.SelectedItem is AccessElevatorRow row)
            {
                if (!_accessElevators.UpdateElevator(
                        row.Id,
                        AccessElevatorNoBox.Text,
                        AccessElevatorNameBox.Text,
                        AccessElevatorAccessBox.Text,
                        AccessElevatorUploadCodeBox.Text))
                {
                    AccessElevatorStatus.Text = Localizer.T("Settings.ElevatorNeedSelect");
                    return;
                }

                ReloadAccessElevators();
                AccessElevatorStatus.Text = Localizer.T("Settings.ElevatorUpdated");
            }
            else
            {
                _accessElevators.AddElevator(
                    AccessElevatorNoBox.Text,
                    AccessElevatorNameBox.Text,
                    AccessElevatorAccessBox.Text,
                    AccessElevatorUploadCodeBox.Text);
                ReloadAccessElevators();
                AccessElevatorStatus.Text = Localizer.T("Settings.ElevatorAdded");
            }
        }
        catch (ArgumentException ex)
        {
            AccessElevatorStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的樓層群組（§248）。</summary>
    private void OnAccessElevatorDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessElevatorList.SelectedItem is not AccessElevatorRow row)
        {
            AccessElevatorStatus.Text = Localizer.T("Settings.ElevatorNeedSelect");
            return;
        }

        if (_accessElevators.DeleteElevator(row.Id))
        {
            ReloadAccessElevators();
            AccessElevatorStatus.Text = Localizer.T("Settings.ElevatorDeleted");
        }
    }

    /// <summary>設定樓層名稱（§248）：繼電器編號 1–96。</summary>
    private void OnAccessFloorRelaySaveClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessFloorRelayIdBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var relayId)
            || relayId is < AccessElevatorRules.MinRelayId or > AccessElevatorRules.MaxRelayId)
        {
            AccessFloorRelayStatus.Text = Localizer.T("Settings.ElevatorBadRelayId");
            return;
        }

        try
        {
            _accessElevators.SetRelayName(relayId, AccessFloorRelayNameBox.Text);
            AccessFloorRelayStatus.Text = Localizer.T("Settings.ElevatorFloorMapSaved");
        }
        catch (ArgumentException ex)
        {
            AccessFloorRelayStatus.Text = ex.Message;
        }
    }

    /// <summary>設定門的樓層群組綁定（§248，Door.EID；選「不綁定」＝解除）。</summary>
    private void OnAccessDoorElevatorBindClicked(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(ComboTag(AccessDoorElevatorDoorCombo), out var doorId) || doorId <= 0)
        {
            AccessDoorElevatorStatus.Text = Localizer.T("Settings.ElevatorNeedDoor");
            return;
        }

        var elevatorNo = ComboTag(AccessDoorElevatorElevatorCombo);
        try
        {
            _accessElevators.SetDoorElevator(doorId, elevatorNo == "0" ? null : elevatorNo);
            AccessDoorElevatorStatus.Text = Localizer.T("Settings.ElevatorBound");
        }
        catch (ArgumentException ex)
        {
            AccessDoorElevatorStatus.Text = ex.Message;
        }
    }


    /// <summary>自動班別（§249）：載入 AutoClass 清單（只存與顯示，不下發）。</summary>
    private void ReloadAccessAutoClasses()
    {
        var selected = (AccessAutoClassList.SelectedItem as AccessAutoClassRow)?.Id;
        AccessAutoClassList.ItemsSource = _accessAutoClasses.List()
            .Select(c => new AccessAutoClassRow(
                c.Id,
                c.ClassCode,
                c.StartTime,
                c.EndTime,
                AccessAutoClassRules.WeekdayTextZh(c.WeekdayMask),
                c.Enabled ? "✓" : "—",
                AccessAutoClassRules.FormatLine(c.ClassCode, c.StartTime, c.EndTime, c.WeekdayMask, c.Enabled)))
            .ToList();

        if (selected is { } id)
        {
            AccessAutoClassList.SelectedItem = (AccessAutoClassList.ItemsSource as IEnumerable<AccessAutoClassRow>)?
                .FirstOrDefault(r => r.Id == id);
        }

        AccessAutoClassStatus.Text = Localizer.T("Settings.AutoClassLoaded");
    }

    private CheckBox[] AutoClassDayChecks() =>
    [
        AccessAutoClassDay0Check, AccessAutoClassDay1Check, AccessAutoClassDay2Check, AccessAutoClassDay3Check,
        AccessAutoClassDay4Check, AccessAutoClassDay5Check, AccessAutoClassDay6Check,
    ];

    private int SelectedAutoClassMask()
    {
        var mask = 0;
        var checks = AutoClassDayChecks();
        for (var i = 0; i < checks.Length; i++)
        {
            if (checks[i].IsChecked == true)
            {
                mask |= 1 << i;
            }
        }

        return mask;
    }

    private void OnAccessAutoClassSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessAutoClassList.SelectedItem is not AccessAutoClassRow row)
        {
            return;
        }

        var item = _accessAutoClasses.Get(row.Id);
        if (item is null)
        {
            return;
        }

        AccessAutoClassCodeBox.Text = item.ClassCode;
        AccessAutoClassStartBox.Text = item.StartTime;
        AccessAutoClassEndBox.Text = item.EndTime;
        var checks = AutoClassDayChecks();
        for (var i = 0; i < checks.Length; i++)
        {
            checks[i].IsChecked = (item.WeekdayMask & (1 << i)) != 0;
        }

        AccessAutoClassEnabledCheck.IsChecked = item.Enabled;
    }

    /// <summary>新增或更新自動班別（§249）：有選清單列＝更新，沒有＝新增；驗證失敗顯示在狀態列。</summary>
    private void OnAccessAutoClassSaveClicked(object sender, RoutedEventArgs e)
    {
        var mask = SelectedAutoClassMask();
        var enabled = AccessAutoClassEnabledCheck.IsChecked == true;
        try
        {
            if (AccessAutoClassList.SelectedItem is AccessAutoClassRow row)
            {
                if (!_accessAutoClasses.Update(
                        row.Id,
                        AccessAutoClassCodeBox.Text,
                        AccessAutoClassStartBox.Text,
                        AccessAutoClassEndBox.Text,
                        mask,
                        enabled))
                {
                    AccessAutoClassStatus.Text = Localizer.T("Settings.AutoClassNeedSelect");
                    return;
                }

                ReloadAccessAutoClasses();
                AccessAutoClassStatus.Text = Localizer.T("Settings.AutoClassUpdated");
            }
            else
            {
                _accessAutoClasses.Add(
                    AccessAutoClassCodeBox.Text,
                    AccessAutoClassStartBox.Text,
                    AccessAutoClassEndBox.Text,
                    mask,
                    enabled);
                ReloadAccessAutoClasses();
                AccessAutoClassStatus.Text = Localizer.T("Settings.AutoClassAdded");
            }
        }
        catch (ArgumentException ex)
        {
            AccessAutoClassStatus.Text = ex.Message;
        }
    }

    /// <summary>刪除選取的自動班別（§249）。</summary>
    private void OnAccessAutoClassDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (AccessAutoClassList.SelectedItem is not AccessAutoClassRow row)
        {
            AccessAutoClassStatus.Text = Localizer.T("Settings.AutoClassNeedSelect");
            return;
        }

        if (_accessAutoClasses.Delete(row.Id))
        {
            ReloadAccessAutoClasses();
            AccessAutoClassStatus.Text = Localizer.T("Settings.AutoClassDeleted");
        }
    }

    private void ReloadAccessTimePage()
    {
        var zones = _accessTime.ListTimezones();
        AccessTimezoneList.ItemsSource = zones
            .Select(z => new AccessTimezoneRow(z.Id, z.Name, _accessTime.ListSegments(z.Id).Count.ToString(CultureInfo.InvariantCulture)))
            .ToList();

        var groups = _accessTime.ListGroups();
        AccessTimeGroupList.ItemsSource = groups
            .Select(g =>
            {
                var zoneIds = _accessTime.ListZoneIdsForGroup(g.Id);
                var names = zones.Where(z => zoneIds.Contains(z.Id)).Select(z => z.Name).ToList();
                return new AccessTimeGroupRow(g.Id, g.Name, string.Join("、", names));
            })
            .ToList();

        ReloadAccessSegments();
        ReloadAccessReaderParams();
        ReloadAccessDoorPins();
        ReloadAccessSwitchCards();
        ReloadAccessAlarmTimezones();
        ReloadAccessElevators();
        ReloadAccessAutoClasses();
    }

    private void ReloadAccessSegments()
    {
        var windows = AccessTimezoneList.SelectedItem is AccessTimezoneRow zone
            ? _accessTime.ListSegments(zone.Id)
            : [];
        AccessSegmentList.ItemsSource = windows
            .Select(w => new AccessSegmentRow(
                FormatAccessDays(w.DaysMask),
                $"{w.StartMinute / 60:00}:{w.StartMinute % 60:00}",
                $"{w.EndMinute / 60:00}:{w.EndMinute % 60:00}",
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessSegmentDaysTip"), w.DaysMask)))
            .ToList();
    }

    /// <summary>
    /// 門禁時段的星期遮罩文字（§237）：與 API 的 <c>daysText</c> 同一套壓縮規則。
    /// 門禁的位元順序是 ISO（bit0＝週一），與錄影排程（bit0＝週日）相反，所以不能共用同一個數字常數。
    /// </summary>
    private static string FormatAccessDays(int mask)
        => WeekdayMask.Text(
            mask,
            WeekdayBitOrder.MondayFirstIso,
            AccessDayNames(),
            Localizer.T("Schedule.Everyday"),
            Localizer.T("Schedule.NoneDay"),
            Localizer.T("Schedule.DayRangeSep"),
            Localizer.T("Schedule.DayListSep"),
            Localizer.T("Schedule.DayCount"));

    private static string[] AccessDayNames()
    {
        var prefix = Localizer.T("Schedule.DayPrefix");
        return
        [
            prefix + Localizer.T("Schedule.DaySun"),
            prefix + Localizer.T("Schedule.DayMon"),
            prefix + Localizer.T("Schedule.DayTue"),
            prefix + Localizer.T("Schedule.DayWed"),
            prefix + Localizer.T("Schedule.DayThu"),
            prefix + Localizer.T("Schedule.DayFri"),
            prefix + Localizer.T("Schedule.DaySat"),
        ];
    }

    /// <summary>門禁時段的星期預設鈕（§237）：工作日＝31（ISO）、週末＝96、每天＝127、自訂＝清空。</summary>
    private void OnAccessSegmentPresetClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            AccessSegmentDaysBox.Text = tag == "0" ? string.Empty : tag;
        }
    }

    private void ReloadAccessHolidayPage()
    {
        AccessHolidayList.ItemsSource = _accessTime.ListHolidays()
            .Select(h => new AccessHolidayRow(h.Id, h.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
            .ToList();
    }

    private static bool TryParseMinutes(string? text, out int minutes)
    {
        minutes = 0;
        var parts = (text ?? string.Empty).Trim().Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var h)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var m)
            || h < 0 || h > 24 || m < 0 || m > 59)
        {
            return false;
        }

        minutes = (h * 60) + m;
        return minutes <= 1440;
    }

    private void OnAccessAddCardClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var from = string.IsNullOrWhiteSpace(AccessCardFromBox.Text)
                ? (DateTime?)null
                : DateTime.SpecifyKind(DateTime.ParseExact(AccessCardFromBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var to = string.IsNullOrWhiteSpace(AccessCardToBox.Text)
                ? (DateTime?)null
                : DateTime.SpecifyKind(DateTime.ParseExact(AccessCardToBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var newCardId = _accessCards.Add(AccessCardNoBox.Text, AccessCardNameBox.Text, from, to);
            _accessAudit.Record(null, "access.card.create", AuditCategories.Access, "access_card", newCardId, AccessCardNoBox.Text.Trim());
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            AccessCardNoBox.Text = string.Empty;
            AccessCardNameBox.Text = string.Empty;
            AccessCardFromBox.Text = string.Empty;
            AccessCardToBox.Text = string.Empty;
            ReloadAccessCardPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteCardClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCardList.SelectedItem is not AccessCardRow row)
        {
            return;
        }

        try
        {
            _accessCards.Delete(row.Id);
            _accessAudit.Record(null, "access.card.delete", AuditCategories.Access, "access_card", row.Id, row.CardNo);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessCardPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessUpdateCardClicked(object sender, RoutedEventArgs e)
    {
        if (AccessCardList.SelectedItem is not AccessCardRow row)
        {
            return;
        }

        try
        {
            var from = string.IsNullOrWhiteSpace(AccessCardFromBox.Text)
                ? (DateTime?)null
                : DateTime.SpecifyKind(DateTime.ParseExact(AccessCardFromBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var to = string.IsNullOrWhiteSpace(AccessCardToBox.Text)
                ? (DateTime?)null
                : DateTime.SpecifyKind(DateTime.ParseExact(AccessCardToBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);
            var enabled = AccessCardEnabledCheck.IsChecked == true;
            _accessCards.Update(row.Id, AccessCardNoBox.Text, AccessCardNameBox.Text, from, to, enabled);
            _accessAudit.Record(null, "access.card.update", AuditCategories.Access, "access_card", row.Id, $"cardNo={AccessCardNoBox.Text.Trim()} enabled={enabled}");
            AccessStatusText.Text = Localizer.T("Settings.AccessCardUpdated");
            ReloadAccessCardPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessBatchEnableCardsClicked(object sender, RoutedEventArgs e)
    {
        RunAccessCardBatch("extend");
    }

    private void OnAccessBatchDisableCardsClicked(object sender, RoutedEventArgs e)
    {
        RunAccessCardBatch("disable");
    }

    private void OnAccessBatchExtendCardsClicked(object sender, RoutedEventArgs e)
    {
        RunAccessCardBatch("enable");
    }

    private void OnAccessBatchDeleteCardsClicked(object sender, RoutedEventArgs e)
    {
        RunAccessCardBatch("delete");
    }

    /// <summary>
    /// 卡片批次動作（§191，對齊 §183 API）：對選取的卡（可多選）執行 enable／disable／delete／extend。
    /// 逐筆處理，單張失敗不影響其他張；成功者各寫一筆 access.card.batch 稽核，最後寫一筆彙總。
    /// extend 天數 1–3650，新到期日＝max(now, 原到期日)+days；沒設到期日的卡算該筆失敗。
    /// </summary>
    private void RunAccessCardBatch(string action)
    {
        var rows = AccessCardList.SelectedItems.OfType<AccessCardRow>().ToList();
        if (rows.Count == 0)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessBatchNeedSelect");
            return;
        }

        var days = 0;
        if (action == "extend"
            && (!int.TryParse(AccessBatchExtendDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out days)
                || !AccessCardBatchPolicy.IsValidExtendDays(days)))
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        var now = DateTime.UtcNow;
        var succeeded = 0;
        var failed = 0;
        foreach (var row in rows)
        {
            var card = _accessCards.Get(row.Id);
            if (card is null)
            {
                failed++;
                continue;
            }

            try
            {
                switch (action)
                {
                    case "enable":
                    case "disable":
                        _accessCards.Update(card.Id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, action == "enable");
                        _accessAudit.Record(null, "access.card.batch", AuditCategories.Access, "access_card", card.Id, $"action={action}");
                        break;
                    case "delete":
                        _accessCards.Delete(card.Id);
                        _accessAudit.Record(null, "access.card.batch", AuditCategories.Access, "access_card", card.Id, "action=delete");
                        break;
                    default:
                        if (AccessCardBatchPolicy.ExtendTo(card.ValidToUtc, now, days) is not { } extendedTo)
                        {
                            failed++;
                            continue;
                        }

                        _accessCards.Update(card.Id, card.CardNo, card.Name, card.ValidFromUtc, extendedTo, card.Enabled);
                        _accessAudit.Record(
                            null,
                            "access.card.batch",
                            AuditCategories.Access,
                            "access_card",
                            card.Id,
                            $"action=extend days={days} to={extendedTo.ToString("O", CultureInfo.InvariantCulture)}");
                        break;
                }

                succeeded++;
            }
            catch (Exception ex)
            {
                _ = ex;
                failed++;
            }
        }

        _accessAudit.Record(
            null,
            "access.card.batch",
            AuditCategories.Access,
            "access_card",
            null,
            $"action={action} succeeded={succeeded} failed={failed}");
        AccessStatusText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.AccessBatchDone"),
            succeeded,
            failed);
        ReloadAccessCardPage();
    }

    private void OnAccessAddTimeGroupClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var newGroupId = _accessTime.AddGroup(AccessTimeGroupNameBox.Text);
            _accessAudit.Record(null, "access.timegroup.create", AuditCategories.Access, "access_time_group", newGroupId, AccessTimeGroupNameBox.Text.Trim());
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            AccessTimeGroupNameBox.Text = string.Empty;
            ReloadAccessTimePage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteTimeGroupClicked(object sender, RoutedEventArgs e)
    {
        if (AccessTimeGroupList.SelectedItem is not AccessTimeGroupRow row)
        {
            return;
        }

        try
        {
            _accessTime.DeleteGroup(row.Id);
            _accessAudit.Record(null, "access.timegroup.delete", AuditCategories.Access, "access_time_group", row.Id);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessTimePage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessAddTimezoneClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var newZoneId = _accessTime.AddTimezone(AccessTimezoneNameBox.Text);
            _accessAudit.Record(null, "access.timezone.create", AuditCategories.Access, "access_timezone", newZoneId, AccessTimezoneNameBox.Text.Trim());
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            AccessTimezoneNameBox.Text = string.Empty;
            ReloadAccessTimePage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteTimezoneClicked(object sender, RoutedEventArgs e)
    {
        if (AccessTimezoneList.SelectedItem is not AccessTimezoneRow row)
        {
            return;
        }

        try
        {
            _accessTime.DeleteTimezone(row.Id);
            _accessAudit.Record(null, "access.timezone.delete", AuditCategories.Access, "access_timezone", row.Id);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessTimePage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessLinkZoneClicked(object sender, RoutedEventArgs e)
    {
        if (AccessTimeGroupList.SelectedItem is not AccessTimeGroupRow group
            || AccessTimezoneList.SelectedItem is not AccessTimezoneRow zone)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            _accessTime.AddZoneToGroup(group.Id, zone.Id);
            _accessAudit.Record(null, "access.timegroup.addzone", AuditCategories.Access, "access_time_group", group.Id, $"zone={zone.Id}");
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            ReloadAccessTimePage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessAddSegmentClicked(object sender, RoutedEventArgs e)
    {
        if (AccessTimezoneList.SelectedItem is not AccessTimezoneRow zone
            || !int.TryParse(AccessSegmentDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            || !TryParseMinutes(AccessSegmentStartBox.Text, out var start)
            || !TryParseMinutes(AccessSegmentEndBox.Text, out var end))
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            var windows = _accessTime.ListSegments(zone.Id).ToList();
            windows.Add(new AccessTimeWindow(days, start, end));
            _accessTime.SetSegments(zone.Id, windows);
            _accessAudit.Record(null, "access.timezone.segments", AuditCategories.Access, "access_timezone", zone.Id, $"segments={windows.Count}");
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            ReloadAccessTimePage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessAddHolidayClicked(object sender, RoutedEventArgs e)
    {
        if (!DateOnly.TryParseExact(AccessHolidayBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        try
        {
            var newHolidayId = _accessTime.AddHoliday(day);
            _accessAudit.Record(null, "access.holiday.create", AuditCategories.Access, "access_holiday", newHolidayId, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            AccessHolidayBox.Text = string.Empty;
            ReloadAccessHolidayPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteHolidayClicked(object sender, RoutedEventArgs e)
    {
        if (AccessHolidayList.SelectedItem is not AccessHolidayRow row)
        {
            return;
        }

        try
        {
            _accessTime.DeleteHoliday(row.Id);
            _accessAudit.Record(null, "access.holiday.delete", AuditCategories.Access, "access_holiday", row.Id, row.Day);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessHolidayPage();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessAddDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AccessDevicePortBox.Text.Trim(), out var port))
        {
            port = 4001;
        }

        try
        {
            var transport = (AccessDeviceTransportCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? AccessDeviceRepository.TransportTcp;
            var serialPort = AccessDeviceSerialPortBox.Text.Trim();
            var baud = int.TryParse((AccessDeviceBaudCombo.SelectedItem as ComboBoxItem)?.Tag as string, out var parsedBaud)
                ? parsedBaud
                : AccessDeviceRepository.DefaultBaudRate;
            var iface = (AccessDeviceInterfaceCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? AccessDeviceRepository.InterfaceRs232;
            var station = int.TryParse(AccessDeviceStationBox.Text.Trim(), out var parsedStation) ? parsedStation : 0;
            var deviceId = _accessDevices.Add(
                AccessDeviceNameBox.Text,
                AccessDeviceHostBox.Text,
                port,
                transport: transport,
                serialPort: serialPort.Length == 0 ? null : serialPort,
                baudRate: baud,
                interfaceMode: iface,
                stationAddress: station);
            _accessAudit.Record(null, "access.device.create", AuditCategories.Access, "access_device", deviceId, AccessDeviceNameBox.Text.Trim());
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            AccessDeviceNameBox.Text = string.Empty;
            AccessDeviceHostBox.Text = string.Empty;
            AccessDeviceSerialPortBox.Text = string.Empty;
            ReloadAccessPage();
            AccessHost?.RefreshAndStart();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDeviceList.SelectedItem is not AccessDeviceRow row)
        {
            return;
        }

        try
        {
            _accessDevices.Delete(row.Id);
            _accessAudit.Record(null, "access.device.delete", AuditCategories.Access, "access_device", row.Id);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessPage();
            AccessHost?.RefreshAndStart();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeviceListPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(AccessDeviceList, e.OriginalSource as DependencyObject) is ListViewItem item)
        {
            item.IsSelected = true;
        }
    }

    private void OnAccessDeviceMenuDetailsClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDeviceList.SelectedItem is not AccessDeviceRow row || _accessDevices.Get(row.Id) is not { } device)
        {
            AccessDeviceMenuStatus.Text = Localizer.T("Settings.AccessCommandNeedDevice");
            return;
        }

        AccessDeviceMenuStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.AccessDeviceMenuDetailsFormat"),
            device.Name,
            row.Endpoint);
    }

    private void OnAccessDeviceCommandMenuClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item || item.Tag is not string command)
        {
            return;
        }

        if (AccessDeviceList.SelectedItem is not AccessDeviceRow row)
        {
            AccessDeviceMenuStatus.Text = Localizer.T("Settings.AccessCommandNeedDevice");
            return;
        }

        try
        {
            if (string.Equals(command, AccessCommandTypes.SetParameters, StringComparison.Ordinal))
            {
                _accessDrafts.Save(
                    row.Id,
                    AccessParameterCategories.Device,
                    string.IsNullOrWhiteSpace(AccessCommandValueBox.Text) ? "{}" : AccessCommandValueBox.Text,
                    Environment.UserName);
            }

            var detail = _accessJobs.CreateJob(
                row.Id,
                command,
                null,
                Environment.UserName,
                Localizer.T("Settings.AccessDeviceMenuPendingHardware"));
            _accessAudit.Record(null, "access.device.command", AuditCategories.Access, "access_download_job", detail.Job.Id, $"device={row.Id} command={command}");
            AccessDeviceMenuStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessDeviceMenuJobResult"),
                command,
                detail.Job.Id,
                detail.Job.Status);
            ReloadAccessLoginRecords();
        }
        catch (ArgumentException ex)
        {
            AccessDeviceMenuStatus.Text = ex.Message;
        }
    }

    private void OnRefreshAccessLoginRecordsClicked(object sender, RoutedEventArgs e) => ReloadAccessLoginRecords();

    private void ReloadAccessLoginRecords()
    {
        var rows = _accessJobs.ListLoginRecords(null, 50)
            .Select(r => new AccessLoginRecordRow(
                r.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                r.CardNo,
                r.Direction,
                r.DoorNo is { } door ? door.ToString(CultureInfo.InvariantCulture) : string.Empty))
            .ToList();
        AccessLoginRecordList.ItemsSource = rows;
        AccessLoginRecordsStatus.Text = rows.Count == 0
            ? Localizer.T("Settings.AccessLoginRecordsEmpty")
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessLoginRecordsCount"), rows.Count);
    }

    private void OnAccessDoorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccessDoorList.SelectedItem is not AccessDoorRow row)
        {
            return;
        }

        var door = _accessDoors.Get(row.Id);
        if (door is null)
        {
            return;
        }

        AccessDoorCompareCardCheck.IsChecked = door.CompareCard;
        AccessDoorCompareTimezoneCheck.IsChecked = door.CompareTimezone;
        AccessDoorCompareValidityCheck.IsChecked = door.CompareValidity;
        AccessDoorOpenSecondsBox.Text = door.OpenSeconds.ToString(CultureInfo.InvariantCulture);
        AccessDoorTimeGroupCombo.SelectedValue = door.TimeGroupId is { } groupId ? groupId : 0L;
        AccessDoorCameraCombo.SelectedValue = door.CameraChannelId is { } cameraId ? (long)cameraId : 0L;
        AccessDoorAutoOpenCombo.SelectedValue = door.AutoOpenGroupId is { } autoGroupId ? autoGroupId : 0L;
        AccessDoorAntiPassbackCombo.SelectedIndex = door.AntiPassbackMode switch
        {
            "single" => 1,
            "multi" => 2,
            _ => 0,
        };
        AccessDoorRepeatCardBox.Text = door.RepeatCardSeconds.ToString(CultureInfo.InvariantCulture);
    }

    private void OnAccessApplyDoorSettingsClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDoorList.SelectedItem is not AccessDoorRow row)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        var door = _accessDoors.Get(row.Id);
        if (door is null)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        if (!int.TryParse(AccessDoorOpenSecondsBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var openSeconds)
            || openSeconds < AccessDoorRepository.MinOpenSeconds
            || openSeconds > AccessDoorRepository.MaxOpenSeconds)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        if (!int.TryParse(AccessDoorRepeatCardBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var repeatCardSeconds)
            || repeatCardSeconds < 0
            || repeatCardSeconds > 600)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        var antiPassbackMode = AccessDoorAntiPassbackCombo.SelectedIndex switch
        {
            1 => "single",
            2 => "multi",
            _ => "off",
        };
        var timeGroupId = AccessDoorTimeGroupCombo.SelectedValue is long groupId && groupId > 0 ? groupId : (long?)null;
        var cameraChannelId = AccessDoorCameraCombo.SelectedValue is long cameraValue && cameraValue > 0 ? (int?)cameraValue : null;
        var autoOpenGroupId = AccessDoorAutoOpenCombo.SelectedValue is long autoValue && autoValue > 0 ? autoValue : 0L;
        try
        {
            _accessDoors.Update(
                door.Id,
                door.Address,
                door.Name,
                door.DefaultDirection,
                door.Enabled,
                AccessDoorCompareCardCheck.IsChecked == true,
                AccessDoorCompareTimezoneCheck.IsChecked == true,
                AccessDoorCompareValidityCheck.IsChecked == true,
                timeGroupId,
                door.FreeAccessGroupId,
                openSeconds,
                cameraChannelId,
                autoOpenGroupId: autoOpenGroupId);
            // 一進一出／重複讀卡（§189）：走獨立的 SetAntiPassback，既有 Update 呼叫形狀不變（契約測試釘住）。
            _accessDoors.SetAntiPassback(door.Id, antiPassbackMode, repeatCardSeconds);
            _accessAudit.Record(
                null,
                "access.door.settings",
                AuditCategories.Access,
                "access_door",
                door.Id,
                $"open={openSeconds} compare={AccessDoorCompareCardCheck.IsChecked == true}/{AccessDoorCompareTimezoneCheck.IsChecked == true}/{AccessDoorCompareValidityCheck.IsChecked == true} tg={timeGroupId} camera={cameraChannelId} autoOpen={autoOpenGroupId} ap={antiPassbackMode} repeat={repeatCardSeconds}");
            AccessStatusText.Text = Localizer.T("Settings.AccessDoorSaved");
            ReloadAccessPage();
            AccessHost?.RefreshAndStart();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessAddDoorClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDoorDeviceCombo.SelectedValue is not long deviceId
            || !int.TryParse(AccessDoorAddressBox.Text.Trim(), out var address))
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        if (!int.TryParse(AccessDoorOpenSecondsBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var openSeconds)
            || openSeconds < AccessDoorRepository.MinOpenSeconds
            || openSeconds > AccessDoorRepository.MaxOpenSeconds)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        var direction = AccessDoorDirectionCombo.SelectedIndex == 1 ? "Out" : "In";
        var freeAccessGroupId = AccessDoorFreeAccessCombo.SelectedValue is long freeId && freeId > 0 ? freeId : (long?)null;
        try
        {
            var newDoorId = _accessDoors.Add(
                deviceId,
                address,
                AccessDoorNameBox.Text,
                direction,
                freeAccessGroupId: freeAccessGroupId,
                openSeconds: openSeconds);
            _accessAudit.Record(null, "access.door.create", AuditCategories.Access, "access_door", newDoorId, $"addr={address:00} open={openSeconds}");
            AccessStatusText.Text = Localizer.T("Settings.AccessAdded");
            AccessDoorAddressBox.Text = string.Empty;
            AccessDoorNameBox.Text = string.Empty;
            ReloadAccessPage();
            AccessHost?.RefreshAndStart();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private void OnAccessDeleteDoorClicked(object sender, RoutedEventArgs e)
    {
        if (AccessDoorList.SelectedItem is not AccessDoorRow row)
        {
            return;
        }

        try
        {
            _accessDoors.Delete(row.Id);
            _accessAudit.Record(null, "access.door.delete", AuditCategories.Access, "access_door", row.Id);
            AccessStatusText.Text = Localizer.T("Settings.AccessDeleted");
            ReloadAccessPage();
            AccessHost?.RefreshAndStart();
        }
        catch (Exception ex)
        {
            AccessStatusText.Text = ex.Message;
        }
    }

    private async void OnAccessTestOpenClicked(object sender, RoutedEventArgs e)
    {
        if (AccessTestDoorCombo.SelectedValue is not long doorId)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        // 開門原因（§189，對齊 §181 API）：選填、上限 200 字元，寫進 access.door.open 稽核明細。
        var reason = AccessTestReasonBox.Text.Trim();
        if (reason.Length > 200)
        {
            AccessStatusText.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        AccessStatusText.Text = Localizer.T("Settings.AccessTestBusy");
        var service = new HeliVMS.Devices.Pongee.PongeeDoorCommandService(
            id =>
            {
                var door = _accessDoors.Get(id);
                return door is null
                    ? null
                    : new HeliVMS.Devices.Pongee.PongeeDoorTarget(door.Id, door.Name, door.Enabled, door.DeviceId, door.Address, door.OpenSeconds);
            },
            id =>
            {
                var device = _accessDevices.Get(id);
                return device is null
                    ? null
                    : new HeliVMS.Devices.Pongee.PongeeDeviceEndpoint(device.Id, device.Name, device.Enabled, device.Host, device.Port, device.TimeoutMs);
            },
            (host, port) => new HeliVMS.Devices.Pongee.PongeeTcpTransport(host, port));
        try
        {
            var result = await service.OpenDoorAsync(doorId);
            var detail = reason.Length > 0
                ? $"{result.Outcome}: {result.Message}；原因：{reason}"
                : $"{result.Outcome}: {result.Message}";
            _accessAudit.Record(null, "access.door.open", AuditCategories.Access, "access_door", doorId, detail);
            // §148：開門成功時附上「將於 N 秒後復歸」（門的開門時間）。
            AccessStatusText.Text = result.Opened
                ? $"{result.Outcome}: {result.Message}{string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOpenReverts"), result.OpenSeconds)}"
                : $"{result.Outcome}: {result.Message}";
        }
        catch (Exception ex)
        {
            // async void：例外冒出去會讓整個 App 掛掉，改成顯示在狀態列。
            AccessStatusText.Text = ex.Message;
        }
    }

    private void ShowIoSubPage(int page)
    {
        IoDiPanel.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        IoDoPanel.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        IoManagePanel.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
        IoRulesPanel.Visibility = page == 3 ? Visibility.Visible : Visibility.Collapsed;

        // 連動規則子頁自己有一份面板；接點清單只在輸入／輸出兩頁共用，靠方向過濾區分。
        IoContactGroup.Visibility = page is 0 or 1 ? Visibility.Visible : Visibility.Collapsed;

        // 輸出頁才有繼電器測試：ON/OFF 打在清單選取的那一列（模組線圈或攝影機繼電器）。
        var doTest = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        DoOnButton.Visibility = doTest;
        DoOffButton.Visibility = doTest;
        if (page is 0 or 1)
        {
            IoChannelHeading.Text = Localizer.T(page == 1 ? "Settings.IoSubDo" : "Settings.IoSubDi");
        }

        var active = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A));
        var idle = new SolidColorBrush(Color.FromRgb(0x24, 0x3B, 0x5E));
        IoSubDiButton.Background = page == 0 ? active : idle;
        IoSubDoButton.Background = page == 1 ? active : idle;
        IoSubManageButton.Background = page == 2 ? active : idle;
        IoSubRulesButton.Background = page == 3 ? active : idle;

        // 切頁就收起規則編輯面板並清掉編輯中的 Id，否則在別頁繞一圈回來會沿用舊的編輯模式。
        IoRulesEditPanel.Visibility = Visibility.Collapsed;
        _editingIoRuleId = null;
        _editingIoRuleActions.Clear();
        _editingIoActionIndex = -1;

        if (page == 3)
        {
            ReloadIoRuleChoices();
            RefreshIoRules();
            RefreshIoSopGroups();
            return;
        }

        // 方向下拉是表單的預設值，不是操作員的選擇：切子頁時跟著換，且不要重載兩次。
        _suppressIoContactFilter = true;
        try
        {
            if (page is 0 or 1)
            {
                IoContactFilterCombo.SelectedIndex = page + 1;   // 1＝DI、2＝DO
            }
            else
            {
                IoContactFilterCombo.SelectedIndex = 0;          // 全部（清單已隱藏）
            }
        }
        finally
        {
            _suppressIoContactFilter = false;
        }

        ClearIoChannelForm();
        ReloadIoChannels();
    }

    private void OnIoSubPageClicked(object sender, RoutedEventArgs e)
    {
        // XAML 的 Tag="0" 是字串，不是 int；用模式比對 int 會永遠不成立，
        // 症狀是四顆子頁按鈕按了完全沒反應、畫面還是第一頁。
        if (sender is Button button
            && int.TryParse(button.Tag?.ToString(), out var page)
            && page is >= 0 and <= 3)
        {
            ShowIoSubPage(page);
        }
    }

    /// <summary>清單選取的接點帶進表單：操作員不用再手打索引與名稱才能改名／改去抖。</summary>
    private void OnIoChannelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IoChannelList.SelectedItem is not IoChannelRow row)
        {
            ClearIoChannelForm();
            return;
        }

        IoIndexBox.Text = row.IoIndex.ToString(CultureInfo.InvariantCulture);
        IoChannelNameBox.Text = row.Name;
        IoCommentBox.Text = row.Comment;
        IoDebounceBox.Text = row.DebounceMs.ToString(CultureInfo.InvariantCulture);
        IoNcBox.IsChecked = row.Polarity;
        UpdateIoPolarityLabel(IoNcBox, row.Direction);
        ReloadIoCameraCombo();
        if (row.SourceKind == "camera")
        {
            // 攝影機端子接點的「來源攝影機」就是它自己，沒有第二層綁定：
            // 停用下拉避免操作員以為這裡可以改綁別台。
            IoCameraCombo.IsEnabled = false;
            IoCameraCombo.SelectedIndex = 0;
            return;
        }

        IoCameraCombo.IsEnabled = true;
        var cameraTag = _io.GetChannel(row.Id)?.CameraId;
        for (var i = 0; i < IoCameraCombo.Items.Count; i++)
        {
            if (IoCameraCombo.Items[i] is ComboBoxItem { Tag: int id } && id == cameraTag)
            {
                IoCameraCombo.SelectedIndex = i;
                return;
            }
        }

        IoCameraCombo.SelectedIndex = 0;
    }

    private void ClearIoChannelForm()
    {
        IoIndexBox.Clear();
        IoChannelNameBox.Clear();
        IoCommentBox.Clear();
        IoDebounceBox.Text = "200";
        IoNcBox.IsChecked = false;
        UpdateIoPolarityLabel(IoNcBox, IoContactDirection ?? "DI");
        IoCameraCombo.IsEnabled = true;
        if (IoCameraCombo.Items.Count > 0)
        {
            IoCameraCombo.SelectedIndex = 0;
        }
    }

    /// <summary>M40：重載 IO 模組清單、相機下拉與 DO 測試下拉。</summary>
    private void ReloadIo()
    {
        ReloadIoModelCombo();

        var devices = _io.ListDevices();
        IoDeviceList.ItemsSource = devices.Select(d => new IoDeviceRow(
            d.Id,
            d.Name,
            d.Host,
            $"{d.Port}/{d.UnitId}",
            d.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"),
            d.PollMs,
            IoLinkLabel(d.Id),
            d.Username)).ToList();

        // 「管理」新增接點表單的所屬模組下拉：重載後保留操作員上次選的模組。
        var previousTarget = IoTargetModuleCombo.SelectedItem is ComboBoxItem { Tag: int pt } ? pt : (int?)null;
        IoTargetModuleCombo.Items.Clear();
        foreach (var d in devices)
        {
            IoTargetModuleCombo.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id });
        }

        var targetIndex = 0;
        for (var i = 0; i < IoTargetModuleCombo.Items.Count; i++)
        {
            if (IoTargetModuleCombo.Items[i] is ComboBoxItem { Tag: int id } && id == previousTarget)
            {
                targetIndex = i;
                break;
            }
        }

        IoTargetModuleCombo.SelectedIndex = IoTargetModuleCombo.Items.Count > 0 ? targetIndex : -1;

        ReloadIoCameraCombo();
        ReloadIoChannels();
        ReloadIoCameras();
    }

    /// <summary>
    /// 機型下拉只建一次：清單是靜態的（<see cref="IoModuleProfile.All"/>），每次重載都重建
    /// 會把操作員選好的機型洗回第一項，而新增模組時選錯機型就是建出錯的點數。
    /// </summary>
    private void ReloadIoModelCombo()
    {
        if (IoModelCombo.Items.Count > 0)
        {
            return;
        }

        _suppressIoModelChanged = true;
        try
        {
            foreach (var profile in IoModuleProfile.All)
            {
                IoModelCombo.Items.Add(new ComboBoxItem { Content = profile.DisplayName, Tag = profile.Kind });
            }

            IoModelCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressIoModelChanged = false;
        }

        // 第一次載入時把表單填成第一項機型的預設值（埠 502／Unit 1／8DI／7DO）。
        ApplyIoProfileDefaults(IoModuleProfile.All[0]);
    }

    private IoModuleProfile? SelectedIoProfile()
        => IoModelCombo.SelectedItem is ComboBoxItem { Tag: string kind } ? IoModuleProfile.FromKind(kind) : null;

    private void OnIoModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressIoModelChanged || SelectedIoProfile() is not { } profile)
        {
            return;
        }

        ApplyIoProfileDefaults(profile);
    }

    /// <summary>
    /// 換機型＝換一台硬體：連線參數與點數一起換成該機型的預設值。
    /// </summary>
    /// <remarks>
    /// 不換的話，先選 ADAM-6250（8DI）再改選 16DI 的模組時，表單還留著 8——新增出來的模組
    /// 只有一半的點，而 IO 頁面「看起來都正常」，操作員只能自己數接點發現少了。
    /// 名稱只在空白的、或還是某個機型顯示名時才覆蓋，免得把「一樓電箱」洗掉。
    /// </remarks>
    private void ApplyIoProfileDefaults(IoModuleProfile profile)
    {
        IoPortBox.Text = profile.DefaultPort.ToString(CultureInfo.InvariantCulture);
        IoUnitBox.Text = profile.DefaultUnitId.ToString(CultureInfo.InvariantCulture);
        IoDiCountBox.Text = profile.DefaultDiCount.ToString(CultureInfo.InvariantCulture);
        IoDoCountBox.Text = profile.DefaultDoCount.ToString(CultureInfo.InvariantCulture);

        var current = IoNameBox.Text.Trim();
        if (current.Length == 0 || IoModuleProfile.All.Any(p => p.DisplayName == current))
        {
            IoNameBox.Text = profile.DisplayName;
        }
    }

    private void ReloadIoCameraCombo()
    {
        // 編輯表單與「管理」的新增表單各有一個攝影機下拉，共用同一份清單。
        FillIoCameraCombo(IoCameraCombo);
        FillIoCameraCombo(IoAddCameraCombo);
    }

    /// <summary>填一個「不綁定＋全部頻道」的攝影機下拉。</summary>
    private void FillIoCameraCombo(ComboBox combo)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Content = Localizer.T("Settings.Unbound"), Tag = null });
        foreach (var c in new ChannelRepository(_store).List())
        {
            combo.Items.Add(new ComboBoxItem { Content = $"{c.Name}（#{c.Id}）", Tag = c.Id });
        }

        combo.SelectedIndex = 0;
    }

    /// <summary>M40：依目前選取模組重載通道清單（未選則顯示全部）。</summary>
    /// <summary>接點清單的方向過濾（參考機把感測器與繼電器分成兩頁；這裡用過濾達成同樣的專注）。</summary>
    private void OnIoContactFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressIoContactFilter || IoChannelList is null || _io is null)
        {
            return;
        }

        UpdateIoPolarityLabel(IoNcBox, IoContactDirection ?? "DI");
        ReloadIoChannels();
    }

    /// <summary>極性欄位只有一個（io_channels.polarity）；表單標籤依方向解釋，避免操作員猜 NC 是 DI 還是 DO。</summary>
    private void UpdateIoPolarityLabel(CheckBox box, string? direction)
    {
        if (box is null)
        {
            return;
        }

        box.Content = Localizer.T(direction == "DO" ? "Settings.IoPolarityDo" : "Settings.IoPolarityDi");
    }

    /// <summary>清單的極性欄：DI 的 true 是低電位觸發（NC）、false 是高電位；DO 的 true 是 Normal State 高（NC）、false 是低。</summary>
    private string IoPolarityLabel(string direction, bool polarity)
    {
        var isHigh = direction == "DO" ? polarity : !polarity;
        var level = Localizer.T(isHigh ? "Settings.IoPolarityHigh" : "Settings.IoPolarityLow");
        return polarity
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.IoPolarityNcFormat"), level)
            : level;
    }

    private string IoAddDirection
        => IoDirCombo.SelectedItem is ComboBoxItem { Content: string dir } ? dir : "DI";

    private void OnIoAddDirectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IoAddNcBox is null)
        {
            return;
        }

        UpdateIoPolarityLabel(IoAddNcBox, IoAddDirection);
    }

    /// <summary>目前接點過濾選的方向；<c>null</c>＝全部。</summary>
    private string? IoContactDirection
        => IoContactFilterCombo.SelectedIndex switch
        {
            1 => "DI",
            2 => "DO",
            _ => null,
        };

    private void ReloadIoChannels()
    {
        // 輸入／輸出頁列出「該方向全部接點」：模組通道與攝影機端子接點在一起，
        // 不再跟著下方設備表的選取過濾——過濾交給方向（輸入頁＝DI、輸出頁＝DO）。
        var cameras = new ChannelRepository(_store).List().ToDictionary(c => c.Id, c => c.Name);
        var devices = _io.ListDevices().ToDictionary(d => d.Id, d => d.Name);
        var direction = IoContactDirection;
        var channels = direction is null
            ? _io.ListChannels()
            : _io.ListChannels(direction: direction);
        _ioChannelCache = channels;
        _ioStateSignature = string.Empty;

        var rows = new List<IoChannelRow>();
        foreach (var ch in channels)
        {
            rows.Add(new IoChannelRow(
                $"c{ch.Id}",
                ch.Id,
                null,
                "module",
                Localizer.T("Settings.IoSourceKindModule"),
                devices.TryGetValue(ch.DeviceId, out var dn) ? dn : $"#{ch.DeviceId}",
                ch.Direction,
                ch.IoIndex,
                ch.Name,
                ch.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"),
                ch.Polarity,
                IoPolarityLabel(ch.Direction, ch.Polarity),
                ch.DebounceMs,
                ch.CameraId is { } cam && cameras.TryGetValue(cam, out var n) ? n : "無",
                IoStateLabel(ch),
                null,
                null,
                ch.Comment));
        }

        // 攝影機端子接點（io_ports 有 terminal_token、不屬於 Modbus 通道）：
        // 與模組接點同一份清單、同一套修改／啟停／刪除，依方向分到輸入／輸出頁。
        foreach (var port in _ports.List())
        {
            if (port.IoChannelId is not null || string.IsNullOrEmpty(port.TerminalToken))
            {
                continue;
            }

            var portDirection = port.Kind == IoPortKind.Di ? "DI" : "DO";
            if (direction is not null && portDirection != direction)
            {
                continue;
            }

            rows.Add(new IoChannelRow(
                $"p{port.Id}",
                0,
                port.Id,
                "camera",
                Localizer.T("Settings.MapPinKindCamera"),
                cameras.TryGetValue(port.ChannelId, out var cn) ? cn : $"#{port.ChannelId}",
                portDirection,
                port.Number,
                port.Name,
                port.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"),
                port.Polarity == IoPolarity.NormallyClosed,
                IoPolarityLabel(portDirection, port.Polarity == IoPolarity.NormallyClosed),
                port.DebounceMs,
                "—",
                "—",
                port.TerminalToken,
                port.ChannelId,
                port.Comment));
        }

        IoChannelList.ItemsSource = rows;
        IoReportText.Text = rows.Count == 0 ? Localizer.T("Settings.IoNoContacts") : " ";
    }

    // ── IO 連動（io_rules）：接點在同一 IO 頁登記，這裡設定 DI 觸發後做什麼。
    // 對照 Home Assistant 的分工：裝置／實體（「接點」）與自動化（「連動」）分離，
    // 才不會出現「接點設定頁兼管規則」的雙頭馬車；入口放在同一頁的第 4 子頁，
    // 操作員加完模組不必再到別的視窗找規則。
    private sealed class IoRuleRowViewModel
    {
        public required IoRuleRecord Rule { get; init; }

        public required string InputText { get; init; }

        public required string ActionText { get; init; }

        public string RetriggerText => Rule.RetriggerSec.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string EnabledText => Rule.Enabled ? Localizer.T("Rules.Enabled") : Localizer.T("Rules.Disabled");

        public string EnabledColor => Rule.Enabled ? "#8AE08A" : "#E0B0B0";

        public string ToggleText => Rule.Enabled ? Localizer.T("Rules.Disabled") : Localizer.T("Rules.Enabled");

        public string EditText => Localizer.T("Rules.Edit");

        public string DeleteText => Localizer.T("Rules.Delete");
    }

    private sealed record IoRuleActionRowViewModel(int Index, string SeqText, string Text);

    private sealed record IoSopRowViewModel(long Id, string Name, int StepCount)
    {
        public string StepCountText => StepCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed record IoSopStepRowViewModel(string SeqText, string Text);

    private void ReloadIoRuleChoices()
    {
        RefreshPortLabelSources();
        var ports = _ports.List();

        // 只列登記過的接點：沒登記的端子在這裡選不到，規則才不會指向不存在的硬體。
        IoRuleInputCombo.Items.Clear();
        foreach (var port in ports.Where(p => p.Kind == IoPortKind.Di))
        {
            IoRuleInputCombo.Items.Add(new ComboBoxItem
            {
                Content = DescribePort(port),
                Tag = port.Id,
            });
        }

        IoRuleOutputCombo.Items.Clear();
        foreach (var port in ports.Where(p => p.Kind == IoPortKind.Do))
        {
            IoRuleOutputCombo.Items.Add(new ComboBoxItem
            {
                Content = DescribePort(port),
                Tag = port.Id,
            });
        }

        // 連動攝影機：觸發時把該台帶到監看牆上（或展開單畫面／截圖／地圖／PTZ）。
        IoRuleLinkCombo.Items.Clear();
        IoRuleLinkCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Rules.IoLinkNone"),
            Tag = null,
        });
        foreach (var channel in _channels.List())
        {
            IoRuleLinkCombo.Items.Add(new ComboBoxItem
            {
                Content = $"#{channel.Id} ({channel.Name})",
                Tag = channel.Id,
            });
        }
        IoRuleLinkCombo.SelectedIndex = 0;
        RefreshIoSopGroups();
    }

    /// <summary>把接點標籤需要的來源名稱一次讀齊（模組清單／通道清單／攝影機清單各一次查詢）。</summary>
    private void RefreshPortLabelSources()
    {
        _ioDeviceNames = _io.ListDevices().ToDictionary(d => d.Id, d => d.Name);
        _ioChannelById = _io.ListChannels().ToDictionary(c => c.Id);
        _channelNames = _channels.List().ToDictionary(c => c.Id, c => c.Name);
    }

    /// <summary>
    /// 接點在規則下拉與規則清單裡的名字，前面帶上它的來源。
    /// </summary>
    /// <remarks>
    /// 模組通道（<c>io_channel_id</c> 有值）顯示模組名，攝影機端子顯示攝影機名；兩者都可能重名，
    /// 只寫 <c>DI#1 di_i1</c> 時操作員無法分辨自己選的是哪一顆模組／哪一台攝影機。
    /// 拼字串只有一份實作（<see cref="IoContactLabel"/>），規則、地圖與地圖設定頁才不會漂移。
    /// </remarks>
    private string DescribePort(IoPortRecord port)
    {
        var kind = port.Kind == IoPortKind.Di ? "DI" : "DO";

        if (port.IoChannelId is int ioChannelId
            && _ioChannelById.TryGetValue(ioChannelId, out var ioChannel))
        {
            return IoContactLabel.ModuleChannel(
                ioChannel.Name,
                _ioDeviceNames.GetValueOrDefault(ioChannel.DeviceId),
                ioChannel.DeviceId);
        }

        var camera = port.ChannelId > 0 && _channelNames.TryGetValue(port.ChannelId, out var name)
            ? name
            : null;
        return IoContactLabel.Port(kind, port.Number, port.Name, camera);
    }

    private string ChannelLabel(int? channelId)
    {
        if (channelId is not > 0)
        {
            return Localizer.T("Rules.IoLinkNone");
        }

        return _channelNames.TryGetValue(channelId.Value, out var name)
            ? $"#{channelId.Value} ({name})"
            : $"#{channelId.Value}";
    }

    private string SopName(long? sopGroupId)
    {
        if (sopGroupId is not > 0)
        {
            return "#";
        }

        return _ioSops.Get(sopGroupId.Value)?.Name ?? $"#{sopGroupId.Value}";
    }

    /// <summary>一個動作的摘要文字（清單與 SOP 步驟共用同一份，不讓兩邊說法漂移）。</summary>
    private string DescribeIoAction(IoRuleActionRecord action, IReadOnlyDictionary<long, IoPortRecord> portById)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        return action.ActionKind switch
        {
            IoActionKind.Alarm => string.Format(culture, Localizer.T("Rules.IoActionAlarm"), EventTypeText.Label(action.EventType ?? string.Empty)),
            IoActionKind.ToggleDo => string.Format(culture, Localizer.T("Rules.IoActionDo"),
                portById.TryGetValue(action.OutputPortId ?? 0, out var o) ? DescribePort(o) : $"#{action.OutputPortId}"),
            IoActionKind.RouteAlarm => string.Format(culture, Localizer.T("Rules.IoActionRouteAlarm"), EventTypeText.Label(action.EventType ?? string.Empty)),
            IoActionKind.BringToWall => string.Format(culture, Localizer.T("Rules.IoActionBringToWall"), ChannelLabel(action.TargetChannelId)),
            IoActionKind.Snapshot => string.Format(culture, Localizer.T("Rules.IoActionSnapshot"), ChannelLabel(action.TargetChannelId)),
            IoActionKind.Sound => Localizer.T("Rules.IoActionSound"),
            IoActionKind.MapFocus => string.Format(culture, Localizer.T("Rules.IoActionMapFocus"), ChannelLabel(action.TargetChannelId)),
            IoActionKind.ResetLayout => string.Format(culture, Localizer.T("Rules.IoActionResetLayout"), action.ResetSeconds),
            IoActionKind.PtzPreset => string.Format(culture, Localizer.T("Rules.IoActionPtzPreset"), ChannelLabel(action.TargetChannelId), action.Param ?? string.Empty),
            IoActionKind.Notify => string.Format(culture, Localizer.T("Rules.IoActionNotify"), action.Param ?? string.Empty),
            IoActionKind.Sop => string.Format(culture, Localizer.T("Rules.IoActionSop"), SopName(action.SopGroupId)),
            IoActionKind.AcknowledgeAlarms => Localizer.T("Rules.IoActionAcknowledgeAlarms"),
            IoActionKind.AccessEmergency => string.Format(culture, Localizer.T("Rules.IoActionAccessEmergency"), string.IsNullOrWhiteSpace(action.Param) ? "all" : action.Param),
            _ => action.ActionKind.ToString(),
        };
    }

    private void RefreshIoRules()
    {
        RefreshPortLabelSources();
        var portById = _ports.List().ToDictionary(p => p.Id);
        var rows = _ioRules.List().Select(r =>
        {
            var input = portById.TryGetValue(r.InputPortId, out var p) ? DescribePort(p) : $"#{r.InputPortId}";
            var mode = r.TriggerMode == IoTriggerMode.Level
                ? Localizer.T("Rules.IoTriggerLevel")
                : Localizer.T("Rules.IoTriggerEdge");
            input = $"{input} · {mode}";

            var actions = r.Actions is { Count: > 0 } list ? list : [];
            var parts = actions.OrderBy(a => a.Seq)
                .Select(a => DescribeIoAction(a, portById))
                .ToList();
            var action = parts.Count > 0
                ? string.Join(" → ", parts)
                : (r.ActionKind == IoActionKind.Alarm
                    ? string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoActionAlarm"), EventTypeText.Label(r.EventType ?? string.Empty))
                    : string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoActionDo"),
                        portById.TryGetValue(r.OutputPortId ?? 0, out var o) ? DescribePort(o) : $"#{r.OutputPortId}"));

            // 清單要能一眼看到整條鏈：舊式單動作規則的連動（帶畫面／截圖／地圖／播音）與復歸秒數
            // 仍以既有欄位摘要；新式規則已由上面的動作清單各自呈現，不重複列出。
            if (r.ActionKind is IoActionKind.Alarm or IoActionKind.ToggleDo)
            {
                var links = new List<string>();
                if (r.LinkChannelId is not null)
                {
                    links.Add(Localizer.T("Rules.IoLinkCamera"));
                    if (r.LinkFullscreen)
                    {
                        links.Add(Localizer.T("Rules.IoFullscreen"));
                    }
                }

                if (r.LinkSnapshot)
                {
                    links.Add(Localizer.T("Rules.IoLinkSnapshot"));
                }

                if (r.LinkMap)
                {
                    links.Add(Localizer.T("Rules.IoLinkMap"));
                }

                if (!string.IsNullOrWhiteSpace(r.LinkSoundPath))
                {
                    links.Add(Localizer.T("Rules.IoLinkSound"));
                }

                if (r.OutputSeconds > 0)
                {
                    links.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoLinkOutput"), r.OutputSeconds));
                }

                if (r.ResetSeconds > 0)
                {
                    links.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoLinkReset"), r.ResetSeconds));
                }

                if (links.Count > 0)
                {
                    action += "；" + string.Join("、", links);
                }
            }

            return new IoRuleRowViewModel
            {
                Rule = r,
                InputText = input,
                ActionText = action,
            };
        }).ToList();
        IoRuleList.ItemsSource = rows;
    }

    private void RefreshIoRuleActionsList(int? selectIndex = null)
    {
        var portById = _ports.List().ToDictionary(p => p.Id);
        var rows = _editingIoRuleActions
            .Select((a, i) => new IoRuleActionRowViewModel(
                i,
                (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                DescribeIoAction(a, portById)))
            .ToList();

        _suppressIoActionSelection = true;
        try
        {
            IoRuleActionsList.ItemsSource = rows;
            if (selectIndex is int index && index >= 0 && index < rows.Count)
            {
                IoRuleActionsList.SelectedIndex = index;
                _editingIoActionIndex = index;
            }
            else
            {
                IoRuleActionsList.SelectedIndex = -1;
                _editingIoActionIndex = -1;
            }
        }
        finally
        {
            _suppressIoActionSelection = false;
        }
    }

    private IoActionKind SelectedIoActionKind()
    {
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionDoItem)) return IoActionKind.ToggleDo;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionRouteAlarmItem)) return IoActionKind.RouteAlarm;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionBringToWallItem)) return IoActionKind.BringToWall;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionSnapshotItem)) return IoActionKind.Snapshot;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionSoundItem)) return IoActionKind.Sound;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionMapFocusItem)) return IoActionKind.MapFocus;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionResetLayoutItem)) return IoActionKind.ResetLayout;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionPtzPresetItem)) return IoActionKind.PtzPreset;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionNotifyItem)) return IoActionKind.Notify;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionSopItem)) return IoActionKind.Sop;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionAcknowledgeAlarmsItem)) return IoActionKind.AcknowledgeAlarms;
        if (ReferenceEquals(IoRuleActionCombo.SelectedItem, IoRuleActionAccessEmergencyItem)) return IoActionKind.AccessEmergency;
        return IoActionKind.Alarm;
    }

    private void SelectIoActionKind(IoActionKind kind)
    {
        IoRuleActionCombo.SelectedItem = kind switch
        {
            IoActionKind.ToggleDo => IoRuleActionDoItem,
            IoActionKind.RouteAlarm => IoRuleActionRouteAlarmItem,
            IoActionKind.BringToWall => IoRuleActionBringToWallItem,
            IoActionKind.Snapshot => IoRuleActionSnapshotItem,
            IoActionKind.Sound => IoRuleActionSoundItem,
            IoActionKind.MapFocus => IoRuleActionMapFocusItem,
            IoActionKind.ResetLayout => IoRuleActionResetLayoutItem,
            IoActionKind.PtzPreset => IoRuleActionPtzPresetItem,
            IoActionKind.Notify => IoRuleActionNotifyItem,
            IoActionKind.Sop => IoRuleActionSopItem,
            IoActionKind.AcknowledgeAlarms => IoRuleActionAcknowledgeAlarmsItem,
            IoActionKind.AccessEmergency => IoRuleActionAccessEmergencyItem,
            _ => IoRuleActionAlarmItem,
        };
    }

    private IoTriggerMode SelectedIoTriggerMode()
        => ReferenceEquals(IoRuleTriggerModeCombo.SelectedItem, IoRuleTriggerLevelItem)
            ? IoTriggerMode.Level
            : IoTriggerMode.Edge;

    private void UpdateIoRuleActionFieldVisibility()
    {
        if (IoRuleOutputCombo is null || IoRuleEventTypeBox is null)
        {
            return;
        }

        var kind = SelectedIoActionKind();
        IoRuleOutputCombo.Visibility = kind == IoActionKind.ToggleDo ? Visibility.Visible : Visibility.Collapsed;
        IoRuleEventTypeBox.Visibility = kind is IoActionKind.Alarm or IoActionKind.RouteAlarm
            ? Visibility.Visible
            : Visibility.Collapsed;

        var needParam = kind is IoActionKind.PtzPreset or IoActionKind.Notify or IoActionKind.AccessEmergency;
        if (IoRuleParamBox is not null)
        {
            IoRuleParamBox.Visibility = needParam ? Visibility.Visible : Visibility.Collapsed;
        }

        if (IoRuleParamLabel is not null)
        {
            IoRuleParamLabel.Visibility = needParam ? Visibility.Visible : Visibility.Collapsed;
        }

        var needSop = kind == IoActionKind.Sop;
        if (IoRuleSopCombo is not null)
        {
            IoRuleSopCombo.Visibility = needSop ? Visibility.Visible : Visibility.Collapsed;
        }

        if (IoRuleSopLabel is not null)
        {
            IoRuleSopLabel.Visibility = needSop ? Visibility.Visible : Visibility.Collapsed;
        }

        // 輸出秒數只對 ToggleDo 有意義；復歸秒數用於 ResetLayout 與舊式 Alarm／ToggleDo 的連動欄位。
        var showOutputSec = kind == IoActionKind.ToggleDo;
        IoRuleOutputSecLabel.Visibility = showOutputSec ? Visibility.Visible : Visibility.Collapsed;
        IoRuleOutputSecBox.Visibility = showOutputSec ? Visibility.Visible : Visibility.Collapsed;
        var showReset = kind is IoActionKind.ResetLayout or IoActionKind.Alarm or IoActionKind.ToggleDo;
        IoRuleResetLabel.Visibility = showReset ? Visibility.Visible : Visibility.Collapsed;
        IoRuleResetBox.Visibility = showReset ? Visibility.Visible : Visibility.Collapsed;
        IoRuleOutputSectionText.Visibility = showOutputSec || showReset ? Visibility.Visible : Visibility.Collapsed;

        // 連動欄位：舊式 Alarm／ToggleDo 保留全部；新式動作只顯示自己會用到的欄位。
        var legacyLink = kind is IoActionKind.Alarm or IoActionKind.ToggleDo;
        var showLink = kind is IoActionKind.Alarm or IoActionKind.ToggleDo
            or IoActionKind.BringToWall or IoActionKind.Snapshot or IoActionKind.MapFocus
            or IoActionKind.PtzPreset;
        IoRuleLinkLabel.Visibility = showLink ? Visibility.Visible : Visibility.Collapsed;
        IoRuleLinkCombo.Visibility = showLink ? Visibility.Visible : Visibility.Collapsed;
        IoRuleFullscreenBox.Visibility = kind is IoActionKind.Alarm or IoActionKind.ToggleDo or IoActionKind.BringToWall
            ? Visibility.Visible
            : Visibility.Collapsed;
        IoRuleSnapshotBox.Visibility = legacyLink ? Visibility.Visible : Visibility.Collapsed;
        IoRuleMapBox.Visibility = legacyLink ? Visibility.Visible : Visibility.Collapsed;
        var showSound = kind is IoActionKind.Alarm or IoActionKind.ToggleDo or IoActionKind.Sound;
        IoRuleSoundLabel.Visibility = showSound ? Visibility.Visible : Visibility.Collapsed;
        IoRuleSoundBox.Visibility = showSound ? Visibility.Visible : Visibility.Collapsed;
        IoRuleSoundBrowseButton.Visibility = showSound ? Visibility.Visible : Visibility.Collapsed;
        IoRuleLinkSectionText.Visibility = showLink || showSound ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnIoRuleActionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateIoRuleActionFieldVisibility();

    private static long? SelectedPortId(ComboBox combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as long?;

    private static string? NullIfEmpty(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static int ParseSeconds(string text) =>
        int.TryParse(text.Trim(), out var value) && value > 0 ? value : 0;

    private static bool TryParseNonNegative(string? text, out int value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return int.TryParse(text.Trim(), out value) && value >= 0;
    }

    /// <summary>依 Tag 選下拉項目（接點／連動頻道／SOP 群組）；找不到退回第一個。</summary>
    private static void SelectComboByTag(ComboBox combo, object? tag)
    {
        for (var i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboBoxItem item && Equals(item.Tag, tag))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = combo.Items.Count > 0 ? 0 : -1;
    }

    /// <summary>把表單上的單一動作設定轉成 <see cref="IoRuleActionRecord"/>（依動作種類檢查必填欄位）。</summary>
    private bool TryBuildIoRuleActionFromForm(out IoRuleActionRecord? action, out string errorKey)
    {
        action = null;
        errorKey = string.Empty;

        var kind = SelectedIoActionKind();
        if (!TryParseNonNegative(IoRuleDelayBox.Text, out var delay))
        {
            errorKey = "Rules.IoNeedDelay";
            return false;
        }

        var output = kind == IoActionKind.ToggleDo ? SelectedPortId(IoRuleOutputCombo) : null;
        var eventType = kind is IoActionKind.Alarm or IoActionKind.RouteAlarm
            ? NullIfEmpty(IoRuleEventTypeBox.Text)
            : null;
        var targetChannel = (IoRuleLinkCombo.SelectedItem as ComboBoxItem)?.Tag as int?;
        var fullscreen = IoRuleFullscreenBox.IsChecked == true;
        var snapshot = IoRuleSnapshotBox.IsChecked == true;
        var map = IoRuleMapBox.IsChecked == true;
        var sound = NullIfEmpty(IoRuleSoundBox.Text);
        var outputSeconds = ParseSeconds(IoRuleOutputSecBox.Text);
        var resetSeconds = ParseSeconds(IoRuleResetBox.Text);
        var param = NullIfEmpty(IoRuleParamBox.Text);
        var sopGroupId = (IoRuleSopCombo.SelectedItem as ComboBoxItem)?.Tag as long?;

        switch (kind)
        {
            case IoActionKind.Alarm:
                if (string.IsNullOrWhiteSpace(eventType))
                {
                    errorKey = "Rules.IoNeedEventType";
                    return false;
                }

                action = new IoRuleActionRecord(
                    0, 0, 0, kind, EventType: eventType, TargetChannelId: targetChannel,
                    LinkFullscreen: fullscreen, LinkSnapshot: snapshot, LinkMap: map, SoundPath: sound,
                    ResetSeconds: resetSeconds, OutputSeconds: outputSeconds, DelayMs: delay);
                return true;

            case IoActionKind.ToggleDo:
                if (output is null)
                {
                    errorKey = "Rules.IoNeedTarget";
                    return false;
                }

                action = new IoRuleActionRecord(
                    0, 0, 0, kind, OutputPortId: output, TargetChannelId: targetChannel,
                    LinkFullscreen: fullscreen, LinkSnapshot: snapshot, LinkMap: map, SoundPath: sound,
                    ResetSeconds: resetSeconds, OutputSeconds: outputSeconds, DelayMs: delay);
                return true;

            case IoActionKind.RouteAlarm:
                if (string.IsNullOrWhiteSpace(eventType))
                {
                    errorKey = "Rules.IoNeedEventType";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, EventType: eventType, DelayMs: delay);
                return true;

            case IoActionKind.BringToWall:
                if (targetChannel is not > 0)
                {
                    errorKey = "Rules.IoNeedChannel";
                    return false;
                }

                action = new IoRuleActionRecord(
                    0, 0, 0, kind, TargetChannelId: targetChannel, LinkFullscreen: fullscreen, DelayMs: delay);
                return true;

            case IoActionKind.Snapshot:
                if (targetChannel is not > 0)
                {
                    errorKey = "Rules.IoNeedChannel";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, TargetChannelId: targetChannel, DelayMs: delay);
                return true;

            case IoActionKind.Sound:
                if (string.IsNullOrWhiteSpace(sound))
                {
                    errorKey = "Rules.IoNeedSound";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, SoundPath: sound, DelayMs: delay);
                return true;

            case IoActionKind.MapFocus:
                action = new IoRuleActionRecord(
                    0, 0, 0, kind, TargetChannelId: targetChannel is > 0 ? targetChannel : null, DelayMs: delay);
                return true;

            case IoActionKind.ResetLayout:
                if (resetSeconds <= 0)
                {
                    errorKey = "Rules.IoNeedReset";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, ResetSeconds: resetSeconds, DelayMs: delay);
                return true;

            case IoActionKind.PtzPreset:
                if (targetChannel is not > 0 || string.IsNullOrWhiteSpace(param))
                {
                    errorKey = "Rules.IoNeedPtz";
                    return false;
                }

                action = new IoRuleActionRecord(
                    0, 0, 0, kind, TargetChannelId: targetChannel, Param: param, DelayMs: delay);
                return true;

            case IoActionKind.Notify:
                if (string.IsNullOrWhiteSpace(param))
                {
                    errorKey = "Rules.IoNeedNotify";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, Param: param, DelayMs: delay);
                return true;

            case IoActionKind.Sop:
                if (sopGroupId is not > 0)
                {
                    errorKey = "Rules.IoNeedSop";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, SopGroupId: sopGroupId, DelayMs: delay);
                return true;

            case IoActionKind.AcknowledgeAlarms:
                action = new IoRuleActionRecord(0, 0, 0, kind, DelayMs: delay);
                return true;

            case IoActionKind.AccessEmergency:
                if (!string.IsNullOrWhiteSpace(param) && AccessEmergencyPolicy.ParseParam(param) is null)
                {
                    errorKey = "Rules.IoNeedEmergency";
                    return false;
                }

                action = new IoRuleActionRecord(0, 0, 0, kind, Param: param, DelayMs: delay);
                return true;

            default:
                errorKey = "Rules.IoNeedActions";
                return false;
        }
    }

    private void LoadIoRuleActionIntoForm(IoRuleActionRecord action)
    {
        _suppressIoActionSelection = true;
        try
        {
            SelectIoActionKind(action.ActionKind);
            SelectComboByTag(IoRuleOutputCombo, action.OutputPortId);
            IoRuleEventTypeBox.Text = action.EventType ?? string.Empty;
            SelectComboByTag(IoRuleLinkCombo, action.TargetChannelId);
            IoRuleFullscreenBox.IsChecked = action.LinkFullscreen;
            IoRuleSnapshotBox.IsChecked = action.LinkSnapshot;
            IoRuleMapBox.IsChecked = action.LinkMap;
            IoRuleSoundBox.Text = action.SoundPath ?? string.Empty;
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            IoRuleOutputSecBox.Text = action.OutputSeconds.ToString(culture);
            IoRuleResetBox.Text = action.ResetSeconds.ToString(culture);
            IoRuleDelayBox.Text = action.DelayMs.ToString(culture);
            IoRuleParamBox.Text = action.Param ?? string.Empty;
            SelectComboByTag(IoRuleSopCombo, action.SopGroupId);
        }
        finally
        {
            _suppressIoActionSelection = false;
        }

        UpdateIoRuleActionFieldVisibility();
    }

    private void ResetIoRuleForm()
    {
        _editingIoRuleActions.Clear();
        _editingIoActionIndex = -1;
        SelectIoActionKind(IoActionKind.Alarm);
        SelectComboByTag(IoRuleTriggerModeCombo, "edge");
        IoRuleRetriggerBox.Text = "30";
        IoRuleEnabledBox.IsChecked = true;
        IoRuleOutputCombo.SelectedIndex = IoRuleOutputCombo.Items.Count > 0 ? 0 : -1;
        IoRuleEventTypeBox.Text = "io_input";
        IoRuleLinkCombo.SelectedIndex = IoRuleLinkCombo.Items.Count > 0 ? 0 : -1;
        IoRuleFullscreenBox.IsChecked = false;
        IoRuleSnapshotBox.IsChecked = false;
        IoRuleMapBox.IsChecked = false;
        IoRuleSoundBox.Text = string.Empty;
        IoRuleOutputSecBox.Text = "0";
        IoRuleResetBox.Text = "0";
        IoRuleDelayBox.Text = "0";
        IoRuleParamBox.Text = string.Empty;
        IoRuleSopCombo.SelectedIndex = IoRuleSopCombo.Items.Count > 0 ? 0 : -1;
        RefreshIoRuleActionsList();
        UpdateIoRuleActionFieldVisibility();
    }

    private void OnIoRuleAddToggleClicked(object sender, RoutedEventArgs e)
    {
        if (IoRulesEditPanel.Visibility != Visibility.Visible)
        {
            _editingIoRuleId = null;
            ResetIoRuleForm();
        }

        IoRulesEditPanel.Visibility = IoRulesEditPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void OnIoRuleRefreshClicked(object sender, RoutedEventArgs e)
    {
        ReloadIoRuleChoices();
        RefreshIoRules();
        RefreshIoSopGroups();
    }

    private void OnIoRuleActionAddClicked(object sender, RoutedEventArgs e)
    {
        if (!TryBuildIoRuleActionFromForm(out var action, out var errorKey))
        {
            IoRuleStatusText.Text = Localizer.T(errorKey);
            return;
        }

        _editingIoRuleActions.Add(action!);
        RefreshIoRuleActionsList(_editingIoRuleActions.Count - 1);
        IoRuleStatusText.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            Localizer.T("Rules.IoActionAdded"),
            _editingIoRuleActions.Count);
    }

    private void OnIoRuleActionUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_editingIoActionIndex < 0 || _editingIoActionIndex >= _editingIoRuleActions.Count)
        {
            IoRuleStatusText.Text = Localizer.T("Rules.IoActionNeedSelect");
            return;
        }

        if (!TryBuildIoRuleActionFromForm(out var action, out var errorKey))
        {
            IoRuleStatusText.Text = Localizer.T(errorKey);
            return;
        }

        _editingIoRuleActions[_editingIoActionIndex] = action!;
        RefreshIoRuleActionsList(_editingIoActionIndex);
    }

    private void OnIoRuleActionRemoveClicked(object sender, RoutedEventArgs e)
    {
        if (_editingIoActionIndex < 0 || _editingIoActionIndex >= _editingIoRuleActions.Count)
        {
            return;
        }

        var index = _editingIoActionIndex;
        _editingIoRuleActions.RemoveAt(index);
        var next = Math.Min(index, _editingIoRuleActions.Count - 1);
        RefreshIoRuleActionsList(next >= 0 ? next : null);
        if (next >= 0)
        {
            LoadIoRuleActionIntoForm(_editingIoRuleActions[next]);
        }
    }

    private void OnIoRuleActionUpClicked(object sender, RoutedEventArgs e) => MoveIoRuleAction(-1);

    private void OnIoRuleActionDownClicked(object sender, RoutedEventArgs e) => MoveIoRuleAction(1);

    private void MoveIoRuleAction(int delta)
    {
        var index = _editingIoActionIndex;
        var target = index + delta;
        if (index < 0 || index >= _editingIoRuleActions.Count
            || target < 0 || target >= _editingIoRuleActions.Count)
        {
            return;
        }

        (_editingIoRuleActions[index], _editingIoRuleActions[target]) =
            (_editingIoRuleActions[target], _editingIoRuleActions[index]);
        RefreshIoRuleActionsList(target);
        LoadIoRuleActionIntoForm(_editingIoRuleActions[target]);
    }

    private void OnIoRuleActionsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressIoActionSelection)
        {
            return;
        }

        if (IoRuleActionsList.SelectedItem is IoRuleActionRowViewModel row
            && row.Index >= 0 && row.Index < _editingIoRuleActions.Count)
        {
            _editingIoActionIndex = row.Index;
            LoadIoRuleActionIntoForm(_editingIoRuleActions[row.Index]);
        }
    }

    /// <summary>
    /// IO 連動規則異動後重建「兩個」宿主的引擎：攝影機乾接點（<see cref="CameraDiHost"/>）與
    /// Modbus 接點（<see cref="IoMonitorHost"/>）各自持有一份 IoRuleHost、只共用路由寫入器。
    /// 只重載一邊會讓另一邊的改動要重啟軟體才生效。
    /// </summary>
    private void ReloadIoRuleEngines()
    {
        _cameraDiHost?.ReloadRules();
        _ioHost?.ReloadRules();
    }

    /// <summary>挑選對講／警報音檔（觸發時主機播放）。</summary>
    private void OnIoRuleSoundBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("Talk.PickTitle"),
            Filter = Localizer.T("Talk.FileFilter"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            IoRuleSoundBox.Text = dialog.FileName;
        }
    }

    /// <summary>點「編輯」：把這條 IO 連動的值載回表單並切到編輯模式。</summary>
    private void OnIoRuleEditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: IoRuleRowViewModel row })
        {
            return;
        }

        var rule = row.Rule;
        _editingIoRuleId = rule.Id;

        SelectComboByTag(IoRuleInputCombo, rule.InputPortId);
        SelectComboByTag(IoRuleTriggerModeCombo, rule.TriggerMode == IoTriggerMode.Level ? "level" : "edge");
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        IoRuleRetriggerBox.Text = rule.RetriggerSec.ToString(culture);
        IoRuleEnabledBox.IsChecked = rule.Enabled;

        _editingIoRuleActions.Clear();
        _editingIoRuleActions.AddRange(rule.Actions ?? []);
        _editingIoActionIndex = _editingIoRuleActions.Count > 0 ? 0 : -1;
        RefreshIoRuleActionsList(_editingIoActionIndex);
        if (_editingIoActionIndex >= 0)
        {
            LoadIoRuleActionIntoForm(_editingIoRuleActions[_editingIoActionIndex]);
        }

        IoRulesEditPanel.Visibility = Visibility.Visible;
    }

    private void OnIoRuleConfirmed(object sender, RoutedEventArgs e)
    {
        try
        {
            var input = SelectedPortId(IoRuleInputCombo);
            if (input is null)
            {
                IoRuleStatusText.Text = Localizer.T("Rules.IoNeedInput");
                return;
            }

            if (!int.TryParse(IoRuleRetriggerBox.Text.Trim(), out var retrigger) || retrigger < 0)
            {
                IoRuleStatusText.Text = Localizer.T("Rules.IoNeedRetrigger");
                return;
            }

            var actions = new List<IoRuleActionRecord>(_editingIoRuleActions);
            if (actions.Count == 0)
            {
                if (!TryBuildIoRuleActionFromForm(out var action, out var errorKey))
                {
                    IoRuleStatusText.Text = Localizer.T(errorKey);
                    return;
                }

                actions.Add(action!);
            }

            var enabled = IoRuleEnabledBox.IsChecked == true;
            var triggerMode = SelectedIoTriggerMode();
            var wasEdit = _editingIoRuleId is not null;
            long ruleId;
            if (_editingIoRuleId is long editingIoRuleId)
            {
                _ioRules.Update(editingIoRuleId, input.Value, actions, triggerMode, retrigger, enabled);
                ruleId = editingIoRuleId;
            }
            else
            {
                ruleId = _ioRules.Add(input.Value, actions, triggerMode, retrigger, enabled);
            }

            _editingIoRuleId = null;
            _editingIoRuleActions.Clear();
            _editingIoActionIndex = -1;
            IoRulesEditPanel.Visibility = Visibility.Collapsed;
            RefreshIoRules();
            IoRuleStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T(wasEdit ? "Rules.IoUpdated" : "Rules.IoAdded"), ruleId);
            ReloadIoRuleEngines();
        }
        catch (Exception ex)
        {
            IoRuleStatusText.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoFailed"), ex.Message);
        }
    }

    private void OnIoRuleToggleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: IoRuleRowViewModel row })
        {
            return;
        }

        _ioRules.SetEnabled(row.Rule.Id, !row.Rule.Enabled);
        RefreshIoRules();
        ReloadIoRuleEngines();
    }

    private void OnIoRuleDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: IoRuleRowViewModel row })
        {
            return;
        }

        _ioRules.Delete(row.Rule.Id);
        if (_editingIoRuleId == row.Rule.Id)
        {
            _editingIoRuleId = null;
            IoRulesEditPanel.Visibility = Visibility.Collapsed;
        }

        RefreshIoRules();
        ReloadIoRuleEngines();
    }

    // ── SOP 動作群組（§17）：可重用動作序列；沒有條件、迴圈或變數。
    private bool _suppressIoSopSelection;

    private void RefreshIoSopGroups()
    {
        var groups = _ioSops.List();
        var selectedId = _selectedIoSopGroupId
            ?? (IoSopGroupList.SelectedItem as IoSopRowViewModel)?.Id;

        _suppressIoSopSelection = true;
        try
        {
            IoSopGroupList.ItemsSource = groups
                .Select(g => new IoSopRowViewModel(g.Id, g.Name, g.Steps?.Count ?? 0))
                .ToList();

            if (selectedId is long id && groups.Any(g => g.Id == id))
            {
                var index = groups.ToList().FindIndex(g => g.Id == id);
                IoSopGroupList.SelectedIndex = index;
                _selectedIoSopGroupId = id;
            }
            else
            {
                IoSopGroupList.SelectedIndex = groups.Count > 0 ? 0 : -1;
                _selectedIoSopGroupId = groups.Count > 0 ? groups[0].Id : null;
            }
        }
        finally
        {
            _suppressIoSopSelection = false;
        }

        var previousSop = (IoRuleSopCombo.SelectedItem as ComboBoxItem)?.Tag as long?;
        IoRuleSopCombo.Items.Clear();
        foreach (var group in groups)
        {
            IoRuleSopCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{group.Id} ({group.Name})",
                Tag = group.Id,
            });
        }

        if (previousSop is long keep && groups.Any(g => g.Id == keep))
        {
            SelectComboByTag(IoRuleSopCombo, keep);
        }
        else
        {
            IoRuleSopCombo.SelectedIndex = IoRuleSopCombo.Items.Count > 0 ? 0 : -1;
        }

        RefreshIoSopSteps(_selectedIoSopGroupId);
    }

    private void RefreshIoSopSteps(long? groupId)
    {
        var group = groupId is long id ? _ioSops.Get(id) : null;
        var portById = _ports.List().ToDictionary(p => p.Id);
        var steps = (group?.Steps ?? [])
            .OrderBy(s => s.Seq)
            .Select((s, i) => new IoSopStepRowViewModel(
                (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                DescribeIoAction(s, portById)))
            .ToList();
        IoSopStepsList.ItemsSource = steps;
    }

    private void OnIoSopGroupSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressIoSopSelection)
        {
            return;
        }

        if (IoSopGroupList.SelectedItem is IoSopRowViewModel row)
        {
            _selectedIoSopGroupId = row.Id;
            RefreshIoSopSteps(row.Id);
        }
    }

    private void OnIoSopAddClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var name = IoSopNameBox.Text.Trim();
            if (name.Length == 0)
            {
                IoSopStatusText.Text = Localizer.T("Rules.IoSopNeedName");
                return;
            }

            if (!TryBuildIoRuleActionFromForm(out var action, out var errorKey))
            {
                IoSopStatusText.Text = Localizer.T(errorKey);
                return;
            }

            var id = _ioSops.Add(name, null, [action!]);
            IoSopNameBox.Text = string.Empty;
            _selectedIoSopGroupId = id;
            RefreshIoSopGroups();
            IoSopStatusText.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoSopStatusAdded"), id);
            ReloadIoRuleEngines();
        }
        catch (Exception ex)
        {
            IoSopStatusText.Text = string.Format(
                System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoFailed"), ex.Message);
        }
    }

    private void OnIoSopDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedIoSopGroupId is not long id)
        {
            IoSopStatusText.Text = Localizer.T("Rules.IoSopNeedGroup");
            return;
        }

        _ioSops.Delete(id);
        _selectedIoSopGroupId = null;
        RefreshIoSopGroups();
        IoSopStatusText.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoSopStatusDeleted"), id);
        ReloadIoRuleEngines();
    }

    private void OnIoSopStepAddClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedIoSopGroupId is not long id)
        {
            IoSopStatusText.Text = Localizer.T("Rules.IoSopNeedGroup");
            return;
        }

        if (!TryBuildIoRuleActionFromForm(out var action, out var errorKey))
        {
            IoSopStatusText.Text = Localizer.T(errorKey);
            return;
        }

        var group = _ioSops.Get(id);
        if (group is null)
        {
            IoSopStatusText.Text = Localizer.T("Rules.IoSopNeedGroup");
            return;
        }

        var steps = (group.Steps ?? []).ToList();
        steps.Add(action!);
        _ioSops.Update(id, group.Name, group.Comment, steps);
        RefreshIoSopGroups();
        IoSopStatusText.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoSopStatusStepAdded"), id);
        ReloadIoRuleEngines();
    }

    private void OnIoSopStepRemoveClicked(object sender, RoutedEventArgs e)
    {
        if (_selectedIoSopGroupId is not long id)
        {
            IoSopStatusText.Text = Localizer.T("Rules.IoSopNeedGroup");
            return;
        }

        if (IoSopStepsList.SelectedIndex < 0)
        {
            IoSopStatusText.Text = Localizer.T("Rules.IoSopNeedStep");
            return;
        }

        var group = _ioSops.Get(id);
        if (group is null)
        {
            return;
        }

        var steps = (group.Steps ?? []).OrderBy(s => s.Seq).ToList();
        var index = IoSopStepsList.SelectedIndex;
        if (index >= steps.Count)
        {
            return;
        }

        if (steps.Count <= 1)
        {
            IoSopStatusText.Text = Localizer.T("Rules.IoSopLastStep");
            return;
        }

        steps.RemoveAt(index);
        _ioSops.Update(id, group.Name, group.Comment, steps);
        RefreshIoSopGroups();
        IoSopStatusText.Text = string.Format(
            System.Globalization.CultureInfo.InvariantCulture, Localizer.T("Rules.IoSopStatusStepRemoved"), id);
        ReloadIoRuleEngines();
    }

    /// <summary>IO 頁即時狀態的節拍。IO 頁不可見時直接返回：設定中心有十幾個分頁，這個計時器不該替看不見的頁面做事。</summary>
    private void OnIoStateTimerTick(object? sender, EventArgs e)
    {
        if (PageIo.Visibility != Visibility.Visible)
        {
            return;
        }

        RefreshIoLiveState();
    }

    /// <summary>
    /// 只重畫「會變的兩欄」（模組的連線、接點的開關）。狀態沒變就不動 ItemsSource：
    /// 清單的選取與捲動位置才不會每秒跳一次。
    /// </summary>
    private void RefreshIoLiveState()
    {
        var deviceRows = IoDeviceList.ItemsSource as IReadOnlyList<IoDeviceRow>;
        var channelRows = IoChannelList.ItemsSource as IReadOnlyList<IoChannelRow>;
        if (deviceRows is null && channelRows is null)
        {
            return;
        }

        var signature = string.Join(
            "|",
            (deviceRows ?? []).Select(d => d.LinkLabel).ToArray(),
            (channelRows ?? []).Select(c => c.StateLabel).ToArray());
        if (signature == _ioStateSignature)
        {
            return;
        }

        _ioStateSignature = signature;

        if (deviceRows is not null)
        {
            var selected = SelectedIoDevice?.Id;
            var rows = deviceRows.Select(d => d with { LinkLabel = IoLinkLabel(d.Id) }).ToList();
            IoDeviceList.ItemsSource = rows;
            if (selected is { } deviceId)
            {
                SelectIoDevice(deviceId);
            }
        }

        if (channelRows is not null)
        {
            var selected = (IoChannelList.SelectedItem as IoChannelRow)?.Key;
            // 攝影機端子接點的狀態欄保持「—」（ONVIF 沒有讀 DI 現值；DO 現值要另外讀），
            // 只有模組接點的狀態來自輪詢。
            var rows = channelRows
                .Select(c => c.SourceKind == "module" ? c with { StateLabel = IoStateLabelFor(c.Id) } : c)
                .ToList();
            IoChannelList.ItemsSource = rows;
            if (selected is { } key)
            {
                IoChannelList.SelectedItem = rows.FirstOrDefault(r => r.Key == key);
            }
        }
    }

    /// <summary>模組的連線狀態（最近一次 Modbus 輪詢的結果）；沒有監視器＝停用中或剛刪除，顯示「—」。</summary>
    private string IoLinkLabel(int deviceId)
    {
        var status = _ioHost?.PollStatus(deviceId);
        if (status is null)
        {
            return "—";
        }

        return status.Value.LastPollUtc is null
            ? Localizer.T("Settings.IoPolling")
            : status.Value.LastPollSucceeded
                ? Localizer.T("Settings.IoOnline")
                : Localizer.T("Settings.IoOffline");
    }

    /// <summary>接點目前的狀態。DI 來自輪詢的穩定值；DO 的現值要另外讀線圈（測試結果已在 DO 測試區顯示），顯示「—」。</summary>
    private string IoStateLabel(IoChannel ch)
    {
        if (ch.Direction != "DI")
        {
            return "—";
        }

        var state = _ioHost?.States(ch.DeviceId).FirstOrDefault(s => s.ChannelId == ch.Id);
        return state is null
            ? "—"
            : state.Active ? Localizer.T("Settings.IoStateOn") : Localizer.T("Settings.IoStateOff");
    }

    private string IoStateLabelFor(int ioChannelId)
        => _ioChannelCache.FirstOrDefault(c => c.Id == ioChannelId) is { } ch ? IoStateLabel(ch) : "—";

    private void OnIoAddDeviceClicked(object sender, RoutedEventArgs e)
    {
        var profile = SelectedIoProfile() ?? IoModuleProfile.GenericModbus;
        var name = IoNameBox.Text.Trim();
        var host = IoHostBox.Text.Trim();
        if (host.Length == 0)
        {
            IoReportText.Text = Localizer.T("Settings.ModuleNameHostRequired");
            return;
        }

        // 新增 IO 模組要有帳號密碼登入（兩者必填，缺一就擋下）；密碼只交給 Enroll 加密儲存，
        // 不進稽核、日誌或清單。
        var username = IoUserBox.Text.Trim();
        var password = IoPassBox.Password;
        if (username.Length == 0 || password.Length == 0)
        {
            IoReportText.Text = Localizer.T("Settings.IoCredentialsRequired");
            return;
        }

        if (!int.TryParse(IoPortBox.Text, out var port) || port is <= 0 or > 65535)
        {
            IoReportText.Text = Localizer.T("Settings.PortInvalid");
            return;
        }

        if (!int.TryParse(IoUnitBox.Text, out var unit) || unit is < 0 or > 247)
        {
            IoReportText.Text = Localizer.T("Settings.UnitIdInvalid");
            return;
        }

        if (!int.TryParse(IoPollBox.Text, out var pollMs) || pollMs < 50)
        {
            IoReportText.Text = Localizer.T("Settings.PollIntervalTooSmall");
            return;
        }

        // 點數留白＝用機型的預設值；填了壞字要擋下來，而不是默默建出 8 點的模組。
        if (!TryParsePointCount(IoDiCountBox.Text, out var diCount)
            || !TryParsePointCount(IoDoCountBox.Text, out var doCount))
        {
            IoReportText.Text = Localizer.T("Settings.PointCountInvalid");
            return;
        }

        // 一次呼叫建好「模組 ＋ 它的 DI/DO 通道」：只建模組的舊寫法讓 IO 頁面上接點一條都沒有，
        // 而兩張表都寫入成功，所以沒有任何錯誤訊息。
        var result = IoModuleEnroller.Enroll(
            _io,
            profile,
            host,
            port,
            unit,
            pollMs,
            name,
            diCount,
            doCount,
            username: username,
            password: password);

        // 通道要立刻變成接點（規則與地圖只認 io_ports）。RefreshAndStart 也會再同步一次，
        // 這裡先做一次只是為了把「共幾個接點」寫進回報——重複同步是冪等的。
        var ports = IoPortMirror.Sync(_io, _ports);
        _ioHost?.RefreshAndStart();

        IoNameBox.Clear();
        IoHostBox.Clear();
        IoUserBox.Clear();
        IoPassBox.Clear();
        ReloadIo();

        // 選取剛建立的模組：不選的話通道清單會列出「全部」模組的接點，
        // 而操作員剛加的那 16 點混在裡面，看起來像沒有全部建立。
        SelectIoDevice(result.DeviceId);

        var resolvedName = _io.GetDevice(result.DeviceId)?.Name ?? name;
        IoReportText.Text = string.Format(
            Localizer.T("Settings.ModuleEnrolled"),
            Localizer.T(result.DeviceCreated ? "Settings.EnrollCreated" : "Settings.EnrollToppedUp"),
            resolvedName,
            result.DiCount,
            result.DoCount,
            result.ChannelsCreated,
            ports);
    }

    /// <summary>點數欄位：留白＝<c>null</c>（用機型預設）；非數字或負數＝讀不懂，回 <c>false</c>。</summary>
    private static bool TryParsePointCount(string text, out int? count)
    {
        count = null;
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (!int.TryParse(trimmed, out var parsed) || parsed < 0)
        {
            return false;
        }

        count = parsed;
        return true;
    }

    /// <summary>在模組清單裡選取指定模組（同一個執行個體，ComboBox 的選取是參考比較）。</summary>
    private void SelectIoDevice(int deviceId)
    {
        if (IoDeviceList.ItemsSource is not IEnumerable<IoDeviceRow> rows)
        {
            return;
        }

        var row = rows.FirstOrDefault(r => r.Id == deviceId);
        if (row is not null)
        {
            IoDeviceList.SelectedItem = row;
        }
    }

    private void OnIoRefreshClicked(object sender, RoutedEventArgs e) => ReloadIo();

    // 模組清單不再掛 SelectionChanged：選取只決定「啟用／停用模組」「刪除模組」兩顆按鈕的
    // 對象（按當下 SelectedIoDevice 判讀），接點清單由輸入／輸出子頁的方向決定，不隨選取過濾。
    // 舊接線會在即時狀態每秒重建设備列後觸發重載，把操作員在接點清單選好的那一列洗掉。

    private void OnIoToggleDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedIoDevice is not { } dev)
        {
            IoReportText.Text = Localizer.T("Settings.SelectModuleFirst");
            return;
        }

        var current = _io.GetDevice(dev.Id);
        if (current is null)
        {
            ReloadIo();
            return;
        }

        _io.SetDeviceEnabled(dev.Id, !current.Enabled);
        ReloadIo();
        _ioHost?.RefreshAndStart();
    }

    private void OnIoDeleteDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedIoDevice is not { } dev)
        {
            IoReportText.Text = Localizer.T("Settings.SelectModuleFirst");
            return;
        }

        _io.DeleteDevice(dev.Id);
        IoReportText.Text = string.Format(Localizer.T("Settings.ModuleDeleted"), dev.Id);
        ReloadIo();
        _ioHost?.RefreshAndStart();
    }

    private void OnIoAddChannelClicked(object sender, RoutedEventArgs e)
    {
        if (IoTargetModuleCombo.SelectedItem is not ComboBoxItem { Tag: int devId })
        {
            IoAddReportText.Text = Localizer.T("Settings.SelectModuleAddChannel");
            return;
        }

        if (IoDirCombo.SelectedItem is not ComboBoxItem dirItem)
        {
            IoAddReportText.Text = Localizer.T("Settings.DirectionRequired");
            return;
        }

        var direction = dirItem.Content as string ?? "DI";
        if (!int.TryParse(IoAddIndexBox.Text, out var idx) || idx is < 0 or > 65535)
        {
            IoAddReportText.Text = Localizer.T("Settings.IoIndexInvalid");
            return;
        }

        var name = IoAddNameBox.Text.Trim();
        if (name.Length == 0)
        {
            IoAddReportText.Text = Localizer.T("Settings.ChannelNameRequired");
            return;
        }

        if (!int.TryParse(IoAddDebounceBox.Text, out var debounce) || debounce < 0)
        {
            IoAddReportText.Text = Localizer.T("Settings.DebounceInvalid");
            return;
        }

        // 模組 DI 不強制綁攝影機：接點本身就是規則的觸發來源（io_rules 只認接點）。
        // 綁攝影機的意義只有一個——讓觸發寫成事件中心的紀錄（alarm_events.channel_id 不可為空），
        // 所以它是選用的，而不是新增通道的前提。
        int? cameraId = IoAddCameraCombo.SelectedItem is ComboBoxItem { Tag: int cam } ? cam : null;
        var comment = IoAddCommentBox.Text.Trim();

        try
        {
            _io.AddChannel(devId, direction, idx, name, debounce, IoAddNcBox.IsChecked == true, cameraId, comment);
        }
        catch (Exception ex)
        {
            IoAddReportText.Text = string.Format(Localizer.T("Settings.AddChannelFailed"), ex.Message);
            return;
        }

        IoAddIndexBox.Text = string.Empty;
        IoAddNameBox.Clear();
        IoAddNcBox.IsChecked = false;
        IoAddCommentBox.Clear();
        IoAddReportText.Text = string.Format(Localizer.T("Settings.ChannelAdded"), name, direction, idx);
        ReloadIoChannels();
        _ioHost?.RefreshAndStart();
    }

    /// <summary>
    /// 套用表單到選取的接點（名稱／去抖／極性／綁定攝影機）。<b>id 不變</b>：
    /// 刪除重加會讓鏡射的接點換 id，指向它的 io_rules 從此默默失效。
    /// </summary>
    private void OnIoApplyChannelClicked(object sender, RoutedEventArgs e)
    {
        if (IoChannelList.SelectedItem is not IoChannelRow row)
        {
            IoReportText.Text = Localizer.T("Settings.SelectChannelFirst");
            return;
        }

        var name = IoChannelNameBox.Text.Trim();
        if (name.Length == 0)
        {
            IoReportText.Text = Localizer.T("Settings.ChannelNameRequired");
            return;
        }

        if (!int.TryParse(IoDebounceBox.Text, out var debounce) || debounce < 0)
        {
            IoReportText.Text = Localizer.T("Settings.DebounceInvalid");
            return;
        }

        var comment = IoCommentBox.Text.Trim();

        if (row.SourceKind == "camera")
        {
            // 攝影機端子接點：更新 io_ports（名稱／極性／去抖／備註）。id 不變，io_rules 的參照不斷——
            // 與模組通道的 UpdateChannel 同一個原則；編號（端子）是實體接線，不在可編輯欄位裡。
            var polarity = IoNcBox.IsChecked == true ? IoPolarity.NormallyClosed : IoPolarity.NormallyOpen;
            if (row.PortId is not { } portId || !_ports.UpdatePort(portId, name, polarity, debounce, comment))
            {
                // 選取的接點已經在別處被刪掉：重載清單讓畫面回到實際狀況。
                ReloadIoChannels();
                return;
            }

            _cameraDiHost?.RefreshAndStart();
            _ioHost?.RefreshAndStart();
            ReloadIoChannels();
            IoReportText.Text = string.Format(Localizer.T("Settings.ChannelUpdated"), name);
            return;
        }

        int? cameraId = IoCameraCombo.SelectedItem is ComboBoxItem { Tag: int cam } ? cam : null;

        var updated = _io.UpdateChannel(row.Id, name, debounce, IoNcBox.IsChecked == true, cameraId, comment, "settings");
        if (!updated)
        {
            // 選取的接點已經在別處被刪掉：重載清單讓畫面回到實際狀況。
            ReloadIoChannels();
            return;
        }

        // io_ports 的名稱／極性與監視器的去抖都要跟上（RefreshAndStart 內含接點鏡射），
        // 否則規則與地圖顯示舊名、新的去抖要等重啟才生效。
        _ioHost?.RefreshAndStart();
        ReloadIoChannels();
        IoReportText.Text = string.Format(Localizer.T("Settings.ChannelUpdated"), name);
    }

    private void OnIoToggleChannelClicked(object sender, RoutedEventArgs e)
    {
        if (IoChannelList.SelectedItem is not IoChannelRow row)
        {
            IoReportText.Text = Localizer.T("Settings.SelectChannelFirst");
            return;
        }

        if (row.SourceKind == "camera")
        {
            if (row.PortId is not { } portId || _ports.Get(portId) is not { } port)
            {
                ReloadIoChannels();
                return;
            }

            _ports.SetEnabled(portId, !port.Enabled);
            _cameraDiHost?.RefreshAndStart();
            _ioHost?.RefreshAndStart();
            ReloadIoChannels();
            return;
        }

        var current = _io.GetChannel(row.Id);
        if (current is null)
        {
            ReloadIoChannels();
            return;
        }

        _io.SetChannelEnabled(row.Id, !current.Enabled);
        ReloadIoChannels();
        _ioHost?.RefreshAndStart();
    }

    private void OnIoDeleteChannelClicked(object sender, RoutedEventArgs e)
    {
        if (IoChannelList.SelectedItem is not IoChannelRow row)
        {
            IoReportText.Text = Localizer.T("Settings.SelectChannelFirst");
            return;
        }

        if (row.SourceKind == "camera")
        {
            if (row.PortId is not { } portId)
            {
                return;
            }

            // 刪除攝影機端子接點＝刪 io_ports（其上的動作鏈規則一併移除）；
            // 端子本身還在攝影機上，需要時可在「管理」重新綁定。
            _ports.Delete(portId);
            _cameraDiHost?.RefreshAndStart();
            _ioHost?.RefreshAndStart();
            ReloadIoChannels();
            return;
        }

        _io.DeleteChannel(row.Id);
        ReloadIoChannels();
        _ioHost?.RefreshAndStart();
    }

    /// <summary>
    /// 輸出頁的繼電器測試：打在清單選取的那一列（模組線圈或攝影機繼電器）。
    /// </summary>
    /// <remarks>
    /// 不再需要舊的雙下拉測試區：清單本身就列出全部 DO 接點（含攝影機），選哪列打哪列，
    /// 操作員看得到自己正在測哪一點，也不會出現「測試區選的點」與「清單看的點」不一致。
    /// </remarks>
    private async void OnIoDoWriteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn)
        {
            return;
        }

        var on = string.Equals(btn.Tag?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (IoChannelList.SelectedItem is not IoChannelRow row || row.Direction != "DO")
        {
            IoDoStatusText.Text = Localizer.T("Settings.SelectChannelFirst");
            return;
        }

        if (row.SourceKind == "camera")
        {
            // 攝影機繼電器：從接點的頻道找設備，直接打 ONVIF RelayOutput。
            var channel = _channels.List().FirstOrDefault(c => c.Id == row.CameraVideoChannelId);
            if (channel?.DeviceId is not int deviceId || _devices.Get(deviceId) is not { } device)
            {
                IoDoStatusText.Text = Localizer.T("Settings.IoCamNoCamera");
                return;
            }

            try
            {
                using var service = OnvifServiceFactory.Create(device);
                await service.SetRelayOutputStateAsync(row.TerminalToken!, on);
                IoDoStatusText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Settings.IoCamDoSet"),
                    row.TerminalToken,
                    on ? "ON" : "OFF");
            }
            catch (Exception ex) when (ex is OnvifException or HttpRequestException or TaskCanceledException)
            {
                IoDoStatusText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    Localizer.T("Settings.IoCamDoFailed"),
                    ex.Message);
            }

            return;
        }

        if (_ioHost is null)
        {
            IoDoStatusText.Text = Localizer.T("Settings.IoHostNotWired");
            return;
        }

        if (_io.GetChannel(row.Id) is not { } ch)
        {
            ReloadIoChannels();
            return;
        }

        var ok = await _ioHost.WriteOutputAsync(ch.DeviceId, ch.Id, on);
        if (ok)
        {
            IoDoStatusText.Text = string.Format(Localizer.T("Settings.DoSet"), ch.Id, on ? "ON" : "OFF");
            return;
        }

        var failure = _ioHost.DiagnoseOutputFailure(ch.DeviceId, ch.Id);
        var detail = failure == IoOutputWriteFailure.WriteFailed ? _ioHost.LastOutputError(ch.DeviceId) : null;
        IoDoStatusText.Text = failure switch
        {
            IoOutputWriteFailure.ModuleMissing => Localizer.T("Settings.DoWriteModuleMissing"),
            IoOutputWriteFailure.ModuleDisabled => Localizer.T("Settings.DoWriteModuleDisabled"),
            IoOutputWriteFailure.ModuleNotRunning => Localizer.T("Settings.DoWriteModuleNotRunning"),
            IoOutputWriteFailure.ChannelMissing => Localizer.T("Settings.DoWriteChannelMissing"),
            IoOutputWriteFailure.NotDo => Localizer.T("Settings.DoWriteNotDo"),
            IoOutputWriteFailure.ModuleOffline => Localizer.T("Settings.DoWriteModuleOffline"),
            _ when !string.IsNullOrWhiteSpace(detail) => string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Settings.DoWriteFailedDetail"), detail),
            _ => Localizer.T("Settings.DoWriteFailed"),
        };
    }

    // ── 攝影機乾接點（ONVIF）──────────────────────────────────────────────
    // 為什麼放在設定中心：攝影機的 DI/DO 屬於「有哪些端子、哪個端子接到哪個埠」的設定，
    // 與 IO 模組同類。先前只有一個獨立的模擬視窗，而且端子對應只能靠端子號猜——猜錯
    // 就是驅動錯的閘門、或讓 A 端子的訊號觸發 B 端子的規則。這裡讓操作員直接看見設備
    // 實際回報的端子，並把「這個端子就是那個埠」明確存進 io_ports.terminal_token。

    /// <summary>目前選取的攝影機（頻道）與其綁定的設備；未綁定設備或沒選→null。</summary>
    private (int ChannelId, DeviceRecord Device)? SelectedIoCamera()
    {
        if (IoCamCombo.SelectedItem is not ComboBoxItem { Tag: int channelId })
        {
            return null;
        }

        var channel = _channels.List().FirstOrDefault(c => c.Id == channelId);
        if (channel?.DeviceId is not int deviceId)
        {
            return null;
        }

        var device = _devices.Get(deviceId);
        return device is null ? null : (channelId, device);
    }

    /// <summary>重載攝影機下拉：只列「已綁定 ONVIF 設備」的頻道（沒設備就沒有端子可讀）。</summary>
    private void ReloadIoCameras()
    {
        var previous = IoCamCombo.SelectedItem is ComboBoxItem { Tag: int prev } ? prev : (int?)null;
        IoCamCombo.Items.Clear();

        foreach (var channel in _channels.List())
        {
            if (channel.DeviceId is not int deviceId)
            {
                continue;
            }

            var device = _devices.Get(deviceId);
            if (device is null)
            {
                continue;
            }

            IoCamCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{channel.Name}（{device.Name}）",
                Tag = channel.Id,
            });
        }

        if (IoCamCombo.Items.Count == 0)
        {
            _ioCamTerminals = [];
            IoCamTerminalList.ItemsSource = null;
            return;
        }

        // 重載後選回原本那一台：這個方法會被 ReloadIo() 反覆呼叫，每次都跳回第一台的話，
        // 操作員剛選好的攝影機會在新增模組、切換頁籤後來自己變掉。
        var index = 0;
        for (var i = 0; i < IoCamCombo.Items.Count; i++)
        {
            if (IoCamCombo.Items[i] is ComboBoxItem { Tag: int id } && id == previous)
            {
                index = i;
                break;
            }
        }

        IoCamCombo.SelectedIndex = index;
        ReloadIoCamTerminals();
    }

    /// <summary>重算每個端子的「已綁定」欄（只查資料庫，不再問設備）。</summary>
    private void ReloadIoCamTerminals()
    {
        var selected = (IoCamTerminalList.SelectedItem as IoCamTerminalRow)?.Token;
        var camera = SelectedIoCamera();
        var rows = new List<IoCamTerminalRow>(_ioCamTerminals.Count);

        foreach (var row in _ioCamTerminals)
        {
            var port = camera is { } cam ? _ports.FindByTerminal(cam.ChannelId, row.Kind, row.Token) : null;
            rows.Add(row with
            {
                Bound = port is not null,
                BoundLabel = port is null
                    ? Localizer.T("Settings.IoCamUnbound")
                    : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamBoundPort"), port.Id),
            });
        }

        IoCamTerminalList.ItemsSource = rows;

        if (selected is not null)
        {
            IoCamTerminalList.SelectedItem = rows.FirstOrDefault(r => r.Token == selected);
        }
    }

    private void OnIoCamComboChanged(object sender, SelectionChangedEventArgs e)
    {
        // 換攝影機就換一組端子：留著上一台的清單會讓「綁定為埠」把 A 台的權杖寫到 B 台。
        if (!ReferenceEquals(e.OriginalSource, IoCamCombo))
        {
            return;
        }

        _ioCamTerminals = [];
        IoCamTerminalList.ItemsSource = null;
        IoCamStatusText.Text = " ";
    }

    private async void OnIoCamReadClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedIoCamera() is not { } camera)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamNoCamera");
            return;
        }

        IoCamReadButton.IsEnabled = false;
        try
        {
            using var service = OnvifServiceFactory.Create(camera.Device);
            var terminals = new List<IoCamTerminalRow>();
            var failures = new List<string>();

            try
            {
                var inputs = await service.GetDigitalInputsAsync();
                for (var i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    var number = input.Id > 0
                        ? input.Id
                        : OnvifIoOutputWriter.TrailingNumber(input.Token) ?? i + 1;
                    terminals.Add(new IoCamTerminalRow(
                        "DI",
                        input.Token,
                        string.IsNullOrWhiteSpace(input.Name) ? input.Token : input.Name,
                        "",
                        IoPortKind.Di,
                        number,
                        false));
                }
            }
            catch (Exception ex) when (ex is OnvifException or HttpRequestException or TaskCanceledException)
            {
                // 只支援 DI 不支援 DO（或反之）的設備很常見：兩邊分開讀，一邊失敗不影響另一邊。
                failures.Add(string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamInputsFailed"), ex.Message));
            }

            try
            {
                var relays = await service.GetRelayOutputsAsync();
                for (var i = 0; i < relays.Count; i++)
                {
                    var relay = relays[i];
                    var number = OnvifIoOutputWriter.TrailingNumber(relay.Token)
                        ?? OnvifIoOutputWriter.TrailingNumber(relay.Name)
                        ?? i + 1;
                    terminals.Add(new IoCamTerminalRow(
                        "DO",
                        relay.Token,
                        string.IsNullOrWhiteSpace(relay.Name) ? relay.Token : relay.Name,
                        "",
                        IoPortKind.Do,
                        number,
                        false));
                }
            }
            catch (Exception ex) when (ex is OnvifException or HttpRequestException or TaskCanceledException)
            {
                failures.Add(string.Format(
                    CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamOutputsFailed"), ex.Message));
            }

            _ioCamTerminals = terminals;
            ReloadIoCamTerminals();

            IoCamStatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.IoCamReadOk"),
                terminals.Count(r => r.Kind == IoPortKind.Di),
                terminals.Count(r => r.Kind == IoPortKind.Do));
            if (failures.Count > 0)
            {
                IoCamStatusText.Text = $"{IoCamStatusText.Text} {string.Join(" ", failures)}";
            }
        }
        catch (Exception ex) when (ex is OnvifException or HttpRequestException or TaskCanceledException)
        {
            IoCamStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamReadFailed"), ex.Message);
        }
        finally
        {
            IoCamReadButton.IsEnabled = true;
        }
    }

    private void OnIoCamBindClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedIoCamera() is not { } camera)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamNoCamera");
            return;
        }

        if (IoCamTerminalList.SelectedItem is not IoCamTerminalRow row)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamSelectTerminal");
            return;
        }

        var (id, created) = _ports.EnsureForTerminal(camera.ChannelId, row.Kind, row.Number, row.Name, row.Token);
        ReloadIoCamTerminals();

        // DI 綁定後要讓監視主機重掃，否則新的端子要等程式重啟才開始進事件。
        _cameraDiHost?.RefreshAndStart();

        IoCamStatusText.Text = created
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamBound"), row.Token, id)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamRebound"), row.Token, id);
    }

    private void OnIoCamUnbindClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedIoCamera() is not { } camera)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamNoCamera");
            return;
        }

        if (IoCamTerminalList.SelectedItem is not IoCamTerminalRow row)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamSelectTerminal");
            return;
        }

        var port = _ports.FindByTerminal(camera.ChannelId, row.Kind, row.Token);
        if (port is null)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamUnboundNone");
            return;
        }

        // 只解除端子綁定，不刪埠：埠上可能還掛著動作鏈規則，刪掉會一起帶走。
        _ports.SetTerminalToken(port.Id, null);
        ReloadIoCamTerminals();
        _cameraDiHost?.RefreshAndStart();
        IoCamStatusText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamUnboundDone"), row.Token);
    }

    private async void OnIoCamDoClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedIoCamera() is not { } camera)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamNoCamera");
            return;
        }

        if (IoCamTerminalList.SelectedItem is not IoCamTerminalRow row)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamSelectTerminal");
            return;
        }

        if (row.Kind != IoPortKind.Do)
        {
            IoCamStatusText.Text = Localizer.T("Settings.IoCamNotDo");
            return;
        }

        if (sender is not Button button)
        {
            return;
        }

        var on = string.Equals(button.Tag?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        try
        {
            using var service = OnvifServiceFactory.Create(camera.Device);
            await service.SetRelayOutputStateAsync(row.Token, on);
            IoCamStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamDoSet"), row.Token, on ? "ON" : "OFF");
        }
        catch (Exception ex) when (ex is OnvifException or HttpRequestException or TaskCanceledException)
        {
            // 攝影機連不上或權杖已失效：把原因說出來，不要讓按鈕看起來「按了沒反應」。
            IoCamStatusText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("Settings.IoCamDoFailed"), ex.Message);
        }
    }

    private static string FormatRuleChannels(string? channels)
        => string.IsNullOrWhiteSpace(channels) ? Localizer.T("Settings.AllChannels") : string.Join("＋",
            channels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private string? BuildRuleChannels()
    {
        var set = new List<string>();
        if (RuleChannelWebhookBox.IsChecked == true) set.Add("webhook");
        if (RuleChannelSmtpBox.IsChecked == true) set.Add("smtp");
        if (RuleChannelMqttBox.IsChecked == true) set.Add("mqtt");
        if (RuleChannelPushBox.IsChecked == true) set.Add("push");
        if (RuleChannelSnmpBox.IsChecked == true) set.Add("snmp");
        if (RuleChannelTeamPlusBox.IsChecked == true) set.Add("teamplus");
        return set.Count == 0 ? null : string.Join(",", set);
    }

    private void OnAddRuleClicked(object sender, RoutedEventArgs e)
    {
        var name = RuleNameBox.Text.Trim();
        if (name.Length == 0)
        {
            RuleReportText.Text = Localizer.T("Settings.RuleNameRequired");
            return;
        }

        var eventType = RuleEventTypeBox.Text.Trim();
        int? channelId = RuleChannelCombo.SelectedItem is ComboBoxItem { Tag: int cid } ? cid : null;
        var keyword = RuleKeywordBox.Text.Trim();
        var channels = BuildRuleChannels();
        var matchTypesValue = string.IsNullOrWhiteSpace(RuleMatchTypesBox.Text)
            ? null
            : RuleMatchTypesBox.Text.Trim();
        var frameMinutes = int.TryParse(RuleFrameMinutesBox.Text.Trim(), out var fm) ? Math.Max(0, fm) : 0;
        var minEvents = int.TryParse(RuleMinEventsBox.Text.Trim(), out var me) ? Math.Max(1, me) : 1;

        _rules.Add(
            name,
            string.IsNullOrWhiteSpace(eventType) ? null : eventType,
            channelId,
            string.IsNullOrWhiteSpace(keyword) ? null : keyword,
            channels,
            matchTypesValue,
            frameMinutes,
            minEvents);

        RuleReportText.Text = string.Format(Localizer.T("Settings.RuleAdded"), name, frameMinutes > 0 ? string.Format(Localizer.T("Settings.RuleAggFrame"), frameMinutes, minEvents) : Localizer.T("Settings.RulePerItem"));
        RuleNameBox.Clear();
        RuleEventTypeBox.Text = string.Empty;
        RuleKeywordBox.Clear();
        RuleMatchTypesBox.Clear();
        RuleFrameMinutesBox.Text = string.Empty;
        RuleMinEventsBox.Text = string.Empty;
        RuleChannelCombo.SelectedIndex = 0;
        RuleChannelWebhookBox.IsChecked = false;
        RuleChannelSmtpBox.IsChecked = false;
        RuleChannelMqttBox.IsChecked = false;
        RuleChannelPushBox.IsChecked = false;
        RuleChannelSnmpBox.IsChecked = false;
        RuleChannelTeamPlusBox.IsChecked = false;
        ReloadRules();
    }

    private void OnToggleRuleClicked(object sender, RoutedEventArgs e)
    {
        if (RuleList.SelectedItem is not RuleRow row)
        {
            RuleReportText.Text = Localizer.T("Settings.SelectRuleFirst");
            return;
        }

        var rule = _rules.ListAll().First(r => r.Id == row.Id);
        _rules.SetEnabled(rule.Id, !rule.Enabled);
        RuleReportText.Text = string.Format(Localizer.T("Settings.RuleToggled"), rule.Name, rule.Enabled ? Localizer.T("Settings.Disabled") : Localizer.T("Settings.Enabled"));
        ReloadRules();
    }

    private void OnDeleteRuleClicked(object sender, RoutedEventArgs e)
    {
        if (RuleList.SelectedItem is not RuleRow row)
        {
            RuleReportText.Text = Localizer.T("Settings.SelectRuleFirst");
            return;
        }

        _rules.Delete(row.Id);
        RuleReportText.Text = Localizer.T("Settings.RuleDeleted");
        ReloadRules();
    }

    private void ReloadReserve()
    {
        var reserveGb = ReserveGbFromStore();
        ReserveTextBox.Text = reserveGb.ToString("0.#", CultureInfo.InvariantCulture);
    }

    /// <summary>讀取磁碟保留空間（GB）：recording.min_free_bytes（bytes）÷ 1GB；未設定時回預設。</summary>
    private double ReserveGbFromStore()
    {
        var fromDb = _settings.GetDoubleOrDefault(ReserveGbSettingKey, -1);
        if (fromDb >= 0)
        {
            return fromDb / (1024d * 1024 * 1024);
        }

        return DefaultReserveGb;
    }

    /// <summary>
    /// 顯示目前的錄影總頻寬上限（換算為 Mbps）。設定以 bps 儲存（與協調器一致），
    /// 這裡只在顯示與輸入時換算，避免兩處各存一份而分歧。
    /// </summary>
    private void ReloadBandwidthBudget()
    {
        var bps = RecordingQualityCoordinator.ReadBudget(_store);
        BandwidthBudgetTextBox.Text = (bps / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 顯示目前的錄影分段長度（秒）。設定值以秒儲存，與錄影端 <see cref="RecordingSegmentPolicy"/>
    /// 讀的是同一個鍵；這裡只做顯示，不在 UI 端另存一份而分歧。
    /// </summary>
    private void ReloadSegmentSeconds()
    {
        SegmentSecondsTextBox.Text = RecordingSegmentPolicy.Read(_store)
            .ToString(CultureInfo.InvariantCulture);
    }

    private void ReloadHourlyMerge()
    {
        // IsChecked 的指派會觸發 Toggled 事件造成回寫；先掛旗標擋掉，讓「載入」是唯讀的。
        _suppressHourlyMergeWrite = true;
        try
        {
            HourlyMergeCheckBox.IsChecked = HourlyMergePolicy.Read(_store);
        }
        finally
        {
            _suppressHourlyMergeWrite = false;
        }
    }

    private bool _suppressHourlyMergeWrite;

    private void OnHourlyMergeToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressHourlyMergeWrite)
        {
            return;
        }

        var enabled = HourlyMergeCheckBox.IsChecked == true;
        _settings.Set(HourlyMergePolicy.SettingKey, enabled ? "1" : "0");
        HourlyMergeHintText.Text = string.Format(
            Localizer.T("Settings.HourlyMergeToggled"),
            enabled
                ? Localizer.T("Settings.HourlyMergeOn")
                : Localizer.T("Settings.HourlyMergeOff"));
    }


    private void ReloadSnapshotDays()
    {
        SnapshotDaysTextBox.Text = SnapDaysFromStore().ToString(CultureInfo.InvariantCulture);
    }

    private int SnapDaysFromStore()
    {
        var fromDb = _settings.GetDoubleOrDefault(SnapshotDaysKey, -1);
        if (fromDb > 0)
        {
            return (int)fromDb;
        }

        var raw = Environment.GetEnvironmentVariable("HELIVMS_SNAPSHOT_DAYS");
        if (!string.IsNullOrWhiteSpace(raw) &&
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0)
        {
            return (int)v;
        }

        return DefaultSnapshotDays;
    }

    private void ReloadAlarmRetentionDays()
    {
        AlarmRetentionDaysTextBox.Text = MetadataRetentionDaysFromStore(AlarmRetentionDaysKey)
            .ToString(CultureInfo.InvariantCulture);
    }

    private void ReloadAuditRetentionDays()
    {
        AuditRetentionDaysTextBox.Text = MetadataRetentionDaysFromStore(AuditRetentionDaysKey)
            .ToString(CultureInfo.InvariantCulture);
    }

    private void ReloadAccessRetentionDays()
    {
        AccessRetentionDaysTextBox.Text = MetadataRetentionDaysFromStore(AccessRetentionDaysKey)
            .ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 讀中繼資料保管天數。0 是合法值（永久保留），所以不能用「&lt;=0 當未設定」的哨兵；
    /// 只有「鍵不存在」才落回預設。GetDoubleOrDefault 以 double 存字串，故取整。
    /// </summary>
    private int MetadataRetentionDaysFromStore(string key)
    {
        var raw = _settings.Get(key);
        if (raw is not null &&
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var days) &&
            days >= 0 && days <= MaxMetadataRetentionDays)
        {
            return (int)days;
        }

        return DefaultMetadataRetentionDays;
    }

    private void ReloadNotify()
    {
        var cfg = NotificationSettings.Load(_settings);
        NotifyEnabledBox.IsChecked = cfg.Enabled;
        NotifyWebhookUrlBox.Text = cfg.WebhookUrl ?? string.Empty;
        NotifySmtpEnabledBox.IsChecked = cfg.SmtpEnabled;
        NotifySmtpHostBox.Text = cfg.SmtpHost ?? string.Empty;
        NotifySmtpPortBox.Text = cfg.SmtpPort.ToString(CultureInfo.InvariantCulture);
        NotifySmtpFromBox.Text = cfg.SmtpFrom ?? string.Empty;
        NotifySmtpToBox.Text = string.Join(", ", cfg.SmtpTo);
        NotifySmtpUserBox.Text = cfg.SmtpUser ?? string.Empty;
        NotifySmtpPasswordBox.Password = string.Empty;   // 不預填密碼
        NotifyQuietStartBox.Text = cfg.QuietStart ?? string.Empty;
        NotifyQuietEndBox.Text = cfg.QuietEnd ?? string.Empty;
        NotifyQuietRetransmitBox.IsChecked = cfg.QuietRetransmit;
        NotifyMqttEnabledBox.IsChecked = cfg.MqttEnabled;
        NotifyMqttHostBox.Text = cfg.MqttHost ?? string.Empty;
        NotifyMqttPortBox.Text = cfg.MqttPort.ToString(CultureInfo.InvariantCulture);
        NotifyMqttTopicBox.Text = cfg.MqttTopic ?? string.Empty;
        NotifyMqttUserBox.Text = cfg.MqttUser ?? string.Empty;
        NotifyMqttPasswordBox.Password = string.Empty;   // 不預填密碼
        NotifyPushEnabledBox.IsChecked = cfg.PushEnabled;
        NotifyPushEndpointBox.Text = cfg.PushEndpoint ?? string.Empty;
        NotifySnmpEnabledBox.IsChecked = cfg.SnmpEnabled;
        NotifySnmpHostBox.Text = cfg.SnmpHost ?? string.Empty;
        NotifySnmpPortBox.Text = cfg.SnmpPort.ToString(CultureInfo.InvariantCulture);
        NotifySnmpCommunityBox.Text = cfg.SnmpCommunity ?? string.Empty;
        NotifyTeamPlusEnabledBox.IsChecked = cfg.TeamPlusEnabled;
        NotifyTeamPlusApiUrlBox.Text = cfg.TeamPlusApiUrl ?? string.Empty;
        NotifyTeamPlusAccountBox.Text = cfg.TeamPlusAccount ?? string.Empty;
        NotifyTeamPlusApiKeyBox.Password = string.Empty;   // 不預填 API Key
        NotifyTeamPlusChatSnBox.Text = cfg.TeamPlusChatSn ?? string.Empty;
    }

    private void OnApplyNotifyClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(NotifySmtpPortBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) ||
            port <= 0)
        {
            NotifyReportText.Text = Localizer.T("Settings.SmtpPortInvalid");
            return;
        }

        _settings.Set(NotificationSettings.EnabledKey, NotifyEnabledBox.IsChecked == true ? "true" : "false");
        _settings.Set(NotificationSettings.WebhookUrlKey, NotifyWebhookUrlBox.Text.Trim());
        _settings.Set(NotificationSettings.SmtpEnabledKey, NotifySmtpEnabledBox.IsChecked == true ? "true" : "false");
        _settings.Set(NotificationSettings.SmtpHostKey, NotifySmtpHostBox.Text.Trim());
        _settings.Set(NotificationSettings.SmtpPortKey, port.ToString(CultureInfo.InvariantCulture));
        _settings.Set(NotificationSettings.SmtpFromKey, NotifySmtpFromBox.Text.Trim());
        _settings.Set(NotificationSettings.SmtpToKey, NotifySmtpToBox.Text.Trim());
        _settings.Set(NotificationSettings.SmtpUserKey, NotifySmtpUserBox.Text.Trim());

        var password = NotifySmtpPasswordBox.Password;
        if (!string.IsNullOrEmpty(password))
        {
            _settings.Set(NotificationSettings.SmtpPasswordKey, SecretProtector.Protect(password));
        }

        _settings.Set(NotificationSettings.QuietStartKey, NotifyQuietStartBox.Text.Trim());
        _settings.Set(NotificationSettings.QuietEndKey, NotifyQuietEndBox.Text.Trim());
        _settings.Set(NotificationSettings.QuietRetransmitKey,
            NotifyQuietRetransmitBox.IsChecked == true ? "true" : "false");
        _settings.Set(NotificationSettings.MqttEnabledKey,
            NotifyMqttEnabledBox.IsChecked == true ? "true" : "false");
        _settings.Set(NotificationSettings.MqttHostKey, NotifyMqttHostBox.Text.Trim());
        var mqttPort = int.TryParse(NotifyMqttPortBox.Text.Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var mp) && mp > 0 ? mp : 1883;
        _settings.Set(NotificationSettings.MqttPortKey, mqttPort.ToString(CultureInfo.InvariantCulture));
        _settings.Set(NotificationSettings.MqttTopicKey, NotifyMqttTopicBox.Text.Trim());
        _settings.Set(NotificationSettings.MqttUserKey, NotifyMqttUserBox.Text.Trim());
        var mqttPassword = NotifyMqttPasswordBox.Password;
        if (!string.IsNullOrEmpty(mqttPassword))
        {
            _settings.Set(NotificationSettings.MqttPasswordKey, SecretProtector.Protect(mqttPassword));
        }

        _settings.Set(NotificationSettings.PushEnabledKey,
            NotifyPushEnabledBox.IsChecked == true ? "true" : "false");
        var pushEndpoint = NotifyPushEndpointBox.Text.Trim();
        _settings.Set(NotificationSettings.PushEndpointKey, pushEndpoint);
        if (!string.IsNullOrWhiteSpace(pushEndpoint) &&
            string.IsNullOrWhiteSpace(_settings.Get(NotificationSettings.PushPrivateKeyKey)))
        {
            var (publicKey, privateKey) = PushNotifier.GenerateKeyPair();
            _settings.Set(NotificationSettings.PushPublicKeyKey, publicKey);
            _settings.Set(NotificationSettings.PushPrivateKeyKey, SecretProtector.Protect(privateKey));
        }

        _settings.Set(NotificationSettings.SnmpEnabledKey,
            NotifySnmpEnabledBox.IsChecked == true ? "true" : "false");
        _settings.Set(NotificationSettings.SnmpHostKey, NotifySnmpHostBox.Text.Trim());
        var snmpPort = int.TryParse(NotifySnmpPortBox.Text.Trim(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var sp) && sp > 0 ? sp : 162;
        _settings.Set(NotificationSettings.SnmpPortKey, snmpPort.ToString(CultureInfo.InvariantCulture));
        _settings.Set(NotificationSettings.SnmpCommunityKey, NotifySnmpCommunityBox.Text.Trim());

        _settings.Set(NotificationSettings.TeamPlusEnabledKey,
            NotifyTeamPlusEnabledBox.IsChecked == true ? "true" : "false");
        _settings.Set(NotificationSettings.TeamPlusApiUrlKey, NotifyTeamPlusApiUrlBox.Text.Trim());
        _settings.Set(NotificationSettings.TeamPlusAccountKey, NotifyTeamPlusAccountBox.Text.Trim());
        var teamPlusApiKey = NotifyTeamPlusApiKeyBox.Password;
        if (!string.IsNullOrEmpty(teamPlusApiKey))
        {
            _settings.Set(NotificationSettings.TeamPlusApiKeyKey, SecretProtector.Protect(teamPlusApiKey));
        }

        _settings.Set(NotificationSettings.TeamPlusChatSnKey, NotifyTeamPlusChatSnBox.Text.Trim());

        NotifyReportText.Text = Localizer.T("Settings.NotifyApplied");
    }

    private void OnApplySnapshotDaysClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(SnapshotDaysTextBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) ||
            days <= 0)
        {
            CleanupReportText.Text = Localizer.T("Settings.DaysPositive");
            return;
        }

        _settings.Set(SnapshotDaysKey, days.ToString(CultureInfo.InvariantCulture));
        CleanupReportText.Text = string.Format(Localizer.T("Settings.SnapshotDaysApplied"), days);
    }

    private void OnApplyAlarmRetentionDaysClicked(object sender, RoutedEventArgs e)
        => ApplyMetadataRetentionDays(AlarmRetentionDaysTextBox, AlarmRetentionDaysKey,
            AlarmRetentionDaysStatusText, "Settings.AlarmRetentionDaysApplied");

    private void OnApplyAuditRetentionDaysClicked(object sender, RoutedEventArgs e)
        => ApplyMetadataRetentionDays(AuditRetentionDaysTextBox, AuditRetentionDaysKey,
            AuditRetentionDaysStatusText, "Settings.AuditRetentionDaysApplied");

    private void OnApplyAccessRetentionDaysClicked(object sender, RoutedEventArgs e)
        => ApplyMetadataRetentionDays(AccessRetentionDaysTextBox, AccessRetentionDaysKey,
            AccessRetentionDaysStatusText, "Settings.AccessRetentionDaysApplied");

    /// <summary>
    /// 套用中繼資料保管天數。0 合法（永久保留），故範圍是 0..36500，與 WebApi PUT /config 的驗證一致。
    /// </summary>
    private void ApplyMetadataRetentionDays(ComboBox box, string key, TextBlock status, string appliedKey)
    {
        if (!int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) ||
            days < 0 || days > MaxMetadataRetentionDays)
        {
            status.Text = Localizer.T("Settings.RetentionDaysRange");
            return;
        }

        _settings.Set(key, days.ToString(CultureInfo.InvariantCulture));
        status.Text = string.Format(Localizer.T(appliedKey), days);
    }

    private static string FormatBytes(long bytes) => bytes >= 1024d * 1024 * 1024
        ? $"{bytes / 1024d / 1024 / 1024:0.#}GB"
        : $"{bytes / 1024d / 1024:0.#}MB";

    /// <summary>
    /// 重新計算錄影用量。
    ///
    /// 這裡以前是 <c>Directory.EnumerateFiles(recordingsRoot, "*.mp4",
    /// SearchOption.TopDirectoryOnly)</c>，而錄影檔實際寫在
    /// <c>recordings/chXXX/yyyyMMdd/HH/seg-HHmmssfff.mp4</c>（兩層底下）。
    /// 根層一個 mp4 都掃不到，所以用量恆為 0，畫面長期顯示「0B（0 段）」——
    /// 使用者無從知道磁碟快滿了，而配額清理正在背後默默吃掉舊錄影。
    ///
    /// 現在改用區段索引的 SUM：跟配額清理用的是同一個數字，所以畫面寫 5GB
    /// 的時候清理也確實在 5GB 就會動。順帶解決原本在 UI 執行緒同步列舉整棵目錄
    /// 的問題——30 天 × 16 路 × 15 秒一段是幾十萬個檔案，那會讓視窗直接凍結。
    /// </summary>
    private void ReloadUsage()
    {
        // 先做一輪「只要資料夾層級」的索引對帳，再算 SUM：使用者把錄影從磁碟刪掉後，索引要到
        // 下一輪對帳才標 missing，在那之前這裡顯示的用量、段數都會把已刪除的段算進去，看起來像
        // 「明明刪了卻還佔著」。資料夾層級只問「天數 × 頻道數」個 Directory.Exists，成本與整段
        // 歷史無關，同步跑在使用者按下「儲存」頁時是可接受的量。逐檔 stat 仍留給背景對帳。
        try
        {
            new SegmentIndexReconciler(new SegmentRepository(_store)).ReconcileFolders();
        }
        catch (Exception)
        {
            // 對帳失敗（權限、磁碟忙碌）不該讓用量頁打不開；照索引現況顯示。
        }

        var (total, count) = new SegmentRepository(_store).GetTotalUsageSummary();
        UsageText.Text = string.Format(Localizer.T("Settings.UsageText"), FormatBytes(total), count, ReserveGbFromStore());
        ReloadRemainingRecordTime();
        ReloadDiskHealth();
    }

    /// <summary>
    /// 錄影磁碟的健康（S.M.A.R.T.）。
    /// </summary>
    /// <remarks>
    /// 「碟要壞了」與「碟滿了」是兩種都會無聲吃掉錄影的失效，處置相反（換碟 vs 清檔），
    /// 所以在同一個頁面上要分得出來。讀不到 S.M.A.R.T.（非管理員、控制器不外露、虛擬碟）
    /// 一律顯示「未提供」——那與「健康」是不同的兩件事，混在一起就是畫面一片綠而硬碟在壞。
    /// 這一呼叫會走 WMI（實測數十至數百毫秒），但同一個頁面本來就會做一次資料夾層級的索引對帳，
    /// 兩者的量級相同。
    /// </remarks>
    private void ReloadDiskHealth()
    {
        DiskHealthHeading.Text = Localizer.T("Settings.DiskHealthLabel");

        try
        {
            var report = DiskHealthCoordinator.ReadConfigured(_store, _recordingsRoot);
            if (report.Volumes.Count == 0)
            {
                DiskHealthText.Text = Localizer.T("Settings.DiskHealthEmpty");
                return;
            }

            DiskHealthText.Text = string.Join(
                "　",
                report.Volumes.Select(volume =>
                {
                    var level = Localizer.T(DiskHealth.LevelKey(volume.Level));
                    var model = string.IsNullOrWhiteSpace(volume.Model)
                        ? string.Empty
                        : string.Format(Localizer.T("Settings.DiskHealthModel"), volume.Model);
                    var temperature = volume.Attributes?.TemperatureCelsius is { } celsius
                        ? string.Format(Localizer.T("Settings.DiskHealthTemperature"), celsius)
                        : string.Empty;

                    return string.Format(Localizer.T("Settings.DiskHealthLine"), volume.Root, level, model, temperature);
                }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            // 健康查詢失敗不該讓設定頁打不開。
            DiskHealthText.Text = Localizer.T("Settings.DiskHealthEmpty");
        }
    }

    /// <summary>
    /// 「剩餘可錄時間」：以最近一小時實際寫進磁碟的錄影量推算（不是名目碼率）。
    /// 沒有寫入樣本時顯示「—」並說明原因——顯示 0 會被讀成「磁碟滿了」，
    /// 而真正要去看的是「錄影是不是沒在跑」；低於保留水位時才顯示 0（那是事實）。
    /// </summary>
    private void ReloadRemainingRecordTime()
    {
        try
        {
            var report = RecordingCapacityService.Measure(
                _store,
                _recordingsRoot,
                DateTime.UtcNow,
                RecordingCapacityService.DefaultWindow);

            RemainingRecordText.Text = report.Total.State switch
            {
                RecordingCapacityState.AtReserve => Localizer.T("Settings.RemainingRecordAtReserve"),
                RecordingCapacityState.Unknown => string.Format(
                    Localizer.T("Settings.RemainingRecordUnknown"),
                    report.Window.TotalMinutes),
                _ => ComposeRemainingText(report),
            };
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // 磁碟/索引讀不到不該讓設定頁打不開：說「—」比說一個猜的數字好。
            RemainingRecordText.Text = Localizer.T("Settings.RemainingRecordUnavailable");
        }
    }

    /// <summary>把量測結果組成一句話：總計＋逐顆（超過一顆才列，且一定列出有問題的那顆）。</summary>
    private string ComposeRemainingText(CapacityReport report)
    {
        var (days, hours, minutes) = RecordingCapacity.Parts(report.Total.Remaining);
        var total = days > 0
            ? string.Format(Localizer.T("Settings.RemainingRecordDays"), days, hours)
            : string.Format(Localizer.T("Settings.RemainingRecordHours"), hours, minutes);

        var rate = string.Format(Localizer.T("Settings.RemainingRecordRate"), FormatBytes((long)report.Total.BytesPerHour));

        // 多顆磁碟時一定要列出逐顆：合計看不出是哪一顆快滿了，而擴充磁碟是「哪一顆」的事。
        if (report.Drives.Count <= 1)
        {
            return string.Format(Localizer.T("Settings.RemainingRecordText"), total, rate);
        }

        var perDrive = string.Join("  ", report.Drives.Select(d => $"{d.Root} {DescribeRemaining(d.Estimate)}"));
        return string.Format(Localizer.T("Settings.RemainingRecordTextMulti"), total, rate, perDrive);
    }

    /// <summary>
    /// 容量規劃：給「還沒裝機」的場合（輸入碼率而不是量測）。算式與
    /// `docs/ARCHITECTURE.md` §11.2 一致，RAID 容損耗另外回報——那是最常被忘掉的一項。
    /// </summary>
    private void OnPlanComputeClicked(object sender, RoutedEventArgs e)
    {
        var culture = CultureInfo.InvariantCulture;
        if (!int.TryParse(PlanChannelsBox.Text, NumberStyles.Integer, culture, out var channels) ||
            !double.TryParse(PlanMbpsBox.Text, NumberStyles.Float, culture, out var mbps) ||
            !int.TryParse(PlanDaysBox.Text, NumberStyles.Integer, culture, out var days) ||
            !double.TryParse(PlanDiskSizeBox.Text, NumberStyles.Float, culture, out var diskTb) ||
            channels <= 0 || mbps <= 0 || days <= 0 || diskTb <= 0)
        {
            PlanResultText.Text = Localizer.T("Settings.PlanInvalid");
            return;
        }

        var plan = RecordingCapacityPlanner.Plan(new CapacityPlanRequest(channels, mbps, days));
        if (plan is not { } value)
        {
            PlanResultText.Text = Localizer.T("Settings.PlanInvalid");
            return;
        }

        var summary = string.Format(
            Localizer.T("Settings.PlanResult"),
            channels,
            FormatNumber(mbps),
            days,
            FormatNumber(value.RequiredTb),
            FormatNumber(value.PerDayTb));

        var diskBytes = (long)Math.Round(diskTb * 1_000_000_000_000d);
        var level = PlanRaidLevel();
        var levelLabel = Localizer.T(RaidLabelKey(level));

        // 「已有幾顆」留空＝採購清單（需要幾顆）；填了＝回答「手上這些夠不夠」。
        // 兩個問題的答案不一樣，而 RAID 容損耗正是後者最常忘掉的一項。
        var advice = int.TryParse(PlanExistingDisksBox.Text, NumberStyles.Integer, culture, out var existing)
                     && existing > 0
            ? RecordingCapacityPlanner.Evaluate(value.RequiredBytes, diskBytes, existing, level) is { } have
                ? string.Format(
                      Localizer.T("Settings.PlanDisksHave"),
                      levelLabel,
                      have.TotalDisks,
                      FormatNumber(diskTb),
                      existing,
                      FormatNumber(have.UsableBytes / 1_000_000_000_000d)) +
                  Localizer.T(have.Shortfall ? "Settings.PlanDisksShortfall" : "Settings.PlanDisksOk")
                : string.Empty
            : RecordingCapacityPlanner.DisksRequired(value.RequiredBytes, diskBytes, level) is { } need
                ? string.Format(
                    Localizer.T("Settings.PlanDisks"),
                    levelLabel,
                    need.TotalDisks,
                    FormatNumber(diskTb),
                    need.DataDisks,
                    need.TotalDisks - need.DataDisks)
                : string.Empty;

        PlanResultText.Text = string.IsNullOrEmpty(advice) ? summary : $"{summary}｜{advice}";
    }

    private RaidLevel PlanRaidLevel() => Math.Clamp(PlanRaidCombo.SelectedIndex, 0, 3) switch
    {
        1 => RaidLevel.Mirror,
        2 => RaidLevel.Raid5,
        3 => RaidLevel.Raid6,
        _ => RaidLevel.None,
    };

    private static string RaidLabelKey(RaidLevel level) => level switch
    {
        RaidLevel.Mirror => "Settings.PlanRaidMirror",
        RaidLevel.Raid5 => "Settings.PlanRaid5",
        RaidLevel.Raid6 => "Settings.PlanRaid6",
        _ => "Settings.PlanRaidNone",
    };

    /// <summary>數字的顯示口徑（不用千分位，避免與逗號分隔的欄位混淆）。</summary>
    private static string FormatNumber(double value)
        => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>單顆磁碟的短版描述：未知是「—」（不可以是 0），低於保留水位才是 0。</summary>
    private string DescribeRemaining(RecordingCapacityEstimate estimate) => estimate.State switch
    {
        RecordingCapacityState.AtReserve => "0",
        RecordingCapacityState.Unknown => Localizer.T("Settings.RemainingRecordNone"),
        _ => ShortDuration(estimate.Remaining),
    };

    /// <summary>短版時長（逐顆清單用）；與主要讀數一樣向下取整。</summary>
    private static string ShortDuration(TimeSpan remaining)
    {
        var (days, hours, minutes) = RecordingCapacity.Parts(remaining);
        return days > 0
            ? string.Format(Localizer.T("Settings.RemainingRecordCompactDays"), days, hours)
            : string.Format(Localizer.T("Settings.RemainingRecordCompactHours"), hours, minutes);
    }

    /// <summary>
    /// 設定中心「儲存」頁的錄影磁碟：下拉列出本機固定磁碟與其可用空間，清單列出目前已設定、
    /// 會輪流寫入的磁碟（第 0 筆為主要碟）。
    ///
    /// 多磁碟是為了「一顆滿了自動續錄下一顆」：只設定單一根目錄時，錄滿就是整台停止，
    /// 而且畫面上沒有任何錯誤訊息，操作員要等到想回放才發現好幾天沒錄。清單順序即優先序，
    /// 套用後寫入端每個區段都依序挑還有空間的碟。
    /// </summary>
    private void ReloadRecordingsDisk()
    {
        var drives = RecordingStorage.ListFixedDrives();
        RecordingsDiskCombo.ItemsSource = drives
            .Select(d => new ComboBoxItem
            {
                Content = string.Format(
                    Localizer.T("Settings.RecordingsDiskItem"),
                    d.Root,
                    FormatBytes(d.FreeBytes),
                    FormatBytes(d.TotalBytes)),
                Tag = d.Root,
            })
            .ToList();

        // 預選目前錄影根目錄所在的磁碟（跨磁碟切換後再開設定中心時要顯示實況）。
        var currentRoot = Path.GetPathRoot(_recordingsRoot);
        for (var i = 0; i < RecordingsDiskCombo.Items.Count; i++)
        {
            if (RecordingsDiskCombo.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, currentRoot, StringComparison.OrdinalIgnoreCase))
            {
                RecordingsDiskCombo.SelectedIndex = i;
                break;
            }
        }

        if (RecordingsDiskCombo.SelectedIndex < 0 && RecordingsDiskCombo.Items.Count > 0)
        {
            RecordingsDiskCombo.SelectedIndex = 0;
        }

        // 讀回已設定的磁碟清單（主要碟排首位）；未設定時以目前錄影磁碟起頭，
        // 讓既有單碟使用者看到自己的現況，而不是空白清單。
        _diskConfig = RecordingStorage
            .ParseDisks(_settings.Get(RecordingStorage.DisksSettingKey))
            .Where(d => !string.IsNullOrWhiteSpace(d.Root))
            .OrderByDescending(d => d.Primary)
            .ToList();
        if (_diskConfig.Count == 0 && !string.IsNullOrEmpty(currentRoot))
        {
            _diskConfig.Add(new RecordingStorage.RecordingDiskDto { Root = currentRoot, Primary = true });
        }

        RefreshRecordingsDiskList();
        RecordingsDiskStatusText.Text = string.Format(Localizer.T("Settings.RecordingsDiskCurrent"), _recordingsRoot);
    }

    /// <summary>把目前編輯中的磁碟清單畫到清單檢視，並依目前語言設定欄位標題與角色文字。</summary>
    private void RefreshRecordingsDiskList()
    {
        DiskColDrive.Header = Localizer.T("Settings.DiskColDrive");
        DiskColRole.Header = Localizer.T("Settings.DiskColRole");
        DiskColSpace.Header = Localizer.T("Settings.DiskColSpace");

        var byRoot = RecordingStorage.ListFixedDrives()
            .ToDictionary(d => RecordingStorage.DriveRootOf(d.Root), StringComparer.OrdinalIgnoreCase);

        var rows = new List<DiskRow>(_diskConfig.Count);
        for (var i = 0; i < _diskConfig.Count; i++)
        {
            var root = RecordingStorage.DriveRootOf(_diskConfig[i].Root);
            var role = i == 0
                ? Localizer.T("Settings.DiskPrimary")
                : Localizer.T("Settings.DiskSecondary");
            var space = byRoot.TryGetValue(root, out var drive)
                ? string.Format(Localizer.T("Settings.DiskSpace"), FormatBytes(drive.FreeBytes), FormatBytes(drive.TotalBytes))
                : Localizer.T("Settings.DiskUnavailable");
            rows.Add(new DiskRow(root, role, space));
        }

        RecordingsDiskList.ItemsSource = rows;
    }

    /// <summary>把下拉選到的磁碟加入清單（清單本來是空的時候成為主要碟）；已在清單中則不重複。</summary>
    private void OnAddRecordingsDiskClicked(object sender, RoutedEventArgs e)
    {
        if (RecordingsDiskCombo.SelectedItem is not ComboBoxItem { Tag: string driveRoot })
        {
            RecordingsDiskStatusText.Text = Localizer.T("Settings.RecordingsDiskPick");
            return;
        }

        var norm = RecordingStorage.DriveRootOf(driveRoot);
        if (_diskConfig.Any(d => string.Equals(RecordingStorage.DriveRootOf(d.Root), norm, StringComparison.OrdinalIgnoreCase)))
        {
            RecordingsDiskStatusText.Text = string.Format(Localizer.T("Settings.DiskAlready"), driveRoot);
            return;
        }

        _diskConfig.Add(new RecordingStorage.RecordingDiskDto
        {
            Root = norm,
            Primary = _diskConfig.Count == 0,
        });
        RefreshRecordingsDiskList();
        RecordingsDiskList.SelectedIndex = _diskConfig.Count - 1;
        RecordingsDiskStatusText.Text = string.Format(Localizer.T("Settings.DiskAdded"), driveRoot);
    }

    /// <summary>從清單移除選取的磁碟（不會立即生效，仍要按「套用」）。</summary>
    private void OnRemoveRecordingsDiskClicked(object sender, RoutedEventArgs e)
    {
        var index = RecordingsDiskList.SelectedIndex;
        if (index < 0 || index >= _diskConfig.Count)
        {
            RecordingsDiskStatusText.Text = Localizer.T("Settings.DiskPick");
            return;
        }

        var root = _diskConfig[index].Root;
        _diskConfig.RemoveAt(index);
        RefreshRecordingsDiskList();
        RecordingsDiskStatusText.Text = string.Format(Localizer.T("Settings.DiskRemoved"), root);
    }

    /// <summary>把選取的磁碟移到清單首位（成為主要碟）：主要碟是溢流前的第一順位。</summary>
    private void OnSetPrimaryRecordingsDiskClicked(object sender, RoutedEventArgs e)
    {
        var index = RecordingsDiskList.SelectedIndex;
        if (index < 0 || index >= _diskConfig.Count)
        {
            RecordingsDiskStatusText.Text = Localizer.T("Settings.DiskPick");
            return;
        }

        if (index == 0)
        {
            RecordingsDiskStatusText.Text = string.Format(Localizer.T("Settings.DiskAlreadyPrimary"), _diskConfig[0].Root);
            return;
        }

        var chosen = _diskConfig[index];
        _diskConfig.RemoveAt(index);
        _diskConfig.Insert(0, chosen);
        RefreshRecordingsDiskList();
        RecordingsDiskList.SelectedIndex = 0;
        RecordingsDiskStatusText.Text = string.Format(Localizer.T("Settings.DiskPrimarySet"), chosen.Root);
    }

    /// <summary>
    /// 套用錄影磁碟清單：<c>recording.disks</c> 是真正來源，<c>recording.root</c> 記主要碟，
    /// <c>recording.known_roots</c> 聯集所有目錄，再通知主視窗立即套用。
    ///
    /// 寫入端每個區段都即時重讀 <c>recording.disks</c>，因此主要碟寫滿會自動溢流到下一顆；
    /// known_roots 讓「清理舊錄影」與遠端回放看得到每一顆碟，而不是只認最後一次切換的那一顆。
    /// </summary>
    private void OnApplyRecordingsDiskClicked(object sender, RoutedEventArgs e)
    {
        if (_diskConfig.Count == 0)
        {
            RecordingsDiskStatusText.Text = Localizer.T("Settings.DiskNone");
            return;
        }

        var ordered = _diskConfig
            .Select((d, i) => new RecordingStorage.RecordingDiskDto { Root = RecordingStorage.DriveRootOf(d.Root), Primary = i == 0 })
            .ToList();
        var folders = RecordingStorage.DiskRoots(ordered);
        var primaryFolder = folders[0];

        var known = RecordingStorage.MergeKnownRoot(
            _settings.Get(RecordingStorage.KnownRootsSettingKey), _recordingsRoot);
        foreach (var folder in folders)
        {
            known = RecordingStorage.MergeKnownRoot(known, folder);
        }

        _settings.Set(RecordingStorage.KnownRootsSettingKey, known);
        _settings.Set(RecordingStorage.DisksSettingKey, RecordingStorage.SerializeDisks(ordered));
        _settings.Set(RecordingStorage.RootSettingKey, primaryFolder);

        _recordingsRoot = primaryFolder;
        RecordingsRootText.Text = _recordingsRoot;

        _recordingsRootChanged?.Invoke(primaryFolder);
        RecordingsDiskStatusText.Text = string.Format(
            Localizer.T("Settings.DisksApplied"), folders.Count, primaryFolder);
    }

    private void OnApplyReserveClicked(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(ReserveTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var gb) || gb <= 0)
        {
            CleanupReportText.Text = Localizer.T("Settings.GbPositive");
            return;
        }

        // 保留空間以 bytes 寫入（recording.min_free_bytes）：壓力汰除的門檻——
        // 磁碟可用空間低於這個值時，每小時清理會從最舊的錄影開始汰除。
        _settings.Set(ReserveGbSettingKey, ((long)(gb * 1024d * 1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        CleanupReportText.Text = string.Format(Localizer.T("Settings.ReserveApplied"), gb);
        ReloadUsage();
    }

    /// <summary>
    /// 套用錄影總頻寬上限（使用者輸入 Mbps；0＝不限制）。以 bps 寫入共用設定，
    /// 排程器每 30 秒讀一次，據此在超載時把最吃頻寬的頻道降到子碼流錄影。
    /// </summary>
    private void OnApplyBandwidthBudgetClicked(object sender, RoutedEventArgs e)
    {
        // 允許 0 代表「不限制」（恢復一律主碼流）；其餘必須是正數。負數或文字一律退件，
        // 因為「0.0 誤打成 -0.1」若被當成不限制，操作員會以為上限生效了而事實沒有。
        if (!double.TryParse(BandwidthBudgetTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mbps)
            || mbps < 0)
        {
            BandwidthBudgetStatusText.Text = Localizer.T("Settings.BandwidthBudgetInvalid");
            return;
        }

        var bps = (long)Math.Round(mbps * 1_000_000d);
        _settings.Set(RecordingQualityCoordinator.BudgetSettingKey, bps.ToString(CultureInfo.InvariantCulture));
        ReloadBandwidthBudget();

        BandwidthBudgetStatusText.Text = mbps <= 0
            ? Localizer.T("Settings.BandwidthBudgetUnlimited")
            : string.Format(Localizer.T("Settings.BandwidthBudgetApplied"), mbps);
    }

    /// <summary>
    /// 套用錄影分段長度（秒）。錄影端每段一個檔，分段越長檔數越少、磁碟與索引越省，
    /// 但 HLS 搜尋粒度與程序崩潰時的損失也越大；超出允許範圍一律退件並提示，
    /// 不悄悄夾值——操作員會以為設的值生效了，事實卻不是。
    /// </summary>
    private void OnApplySegmentSecondsClicked(object sender, RoutedEventArgs e)
    {
        if (!RecordingSegmentPolicy.TryParse(SegmentSecondsTextBox.Text, out var seconds))
        {
            SegmentSecondsStatusText.Text = string.Format(
                Localizer.T("Settings.SegmentSecondsInvalid"),
                RecordingSegmentPolicy.MinSeconds,
                RecordingSegmentPolicy.MaxSeconds);
            return;
        }

        _settings.Set(RecordingSegmentPolicy.SettingKey, seconds.ToString(CultureInfo.InvariantCulture));
        ReloadSegmentSeconds();
        SegmentSecondsStatusText.Text = string.Format(Localizer.T("Settings.SegmentSecondsApplied"), seconds);
    }

    private void OnCleanupClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var repo = new SegmentRepository(_store);
            var service = new RetentionService(
                repo,
                _recordingsRoot,
                additionalRoots: RecordingStorage.ParseKnownRoots(_settings.Get(RecordingStorage.KnownRootsSettingKey)));
            // 手動清理＝按「磁碟保留空間」跑一輪壓力汰除：可用空間低於保留值時
            // 從最舊的錄影刪到回升為止（與每小時清理的門檻同一套）。
            var reserveBytes = (long)(ReserveGbFromStore() * 1024d * 1024 * 1024);
            var drives = DiskPressureCoordinator.ConfiguredDriveUsageDetailed(_store, _recordingsRoot);
            var pressure = service.ApplyPressure(DateTime.UtcNow, reserveBytes, drives);
            // 可用空間還在保留值之上時壓力汰除什麼都不做。若照樣回報「移除 0 段」，
            // 操作員會讀成「這顆按鈕壞了」——要說清楚是按了、只是沒有需要刪的東西。
            var text = pressure.DeletedSegments == 0
                ? Localizer.T("Settings.CleanupNoPressure")
                : string.Format(Localizer.T("Settings.CleanupDone"), pressure.DeletedSegments, FormatBytes(pressure.FreedBytes));

            var snapDays = SnapDaysFromStore();
            var snapReport = service.PurgeSnapshots(_snapshotsRoot, DateTime.UtcNow.AddDays(-snapDays));
            if (snapReport.DeletedFiles > 0)
            {
                text += string.Format(Localizer.T("Settings.CleanupSnapshots"), snapReport.DeletedFiles, FormatBytes(snapReport.FreedBytes));
            }
            else
            {
                text += Localizer.T("Settings.CleanupNoSnapshots");
            }

            CleanupReportText.Text = text;
        }
        catch (Exception ex)
        {
            CleanupReportText.Text = string.Format(Localizer.T("Settings.CleanupFailed"), ex.Message);
        }

        ReloadUsage();
    }

    /// <summary>
    /// 掃描各錄影根目錄，把「索引裡沒有、磁碟上還在」的段補回索引。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 根目錄除了目前位置與已知舊根目錄，還要加上 <c>&lt;dataRoot&gt;\recordings</c>：實機上
    /// 舊版的錄影就落在 <c>C:\HeliVMSData\recordings</c>（例如 <c>ch072</c>），只掃目前根目錄
    /// 的話那些檔案永遠不會被看到，而症狀正是「磁碟有錄影、回放空白」。
    /// </para>
    /// <para>
    /// 掃描是純檔案列舉，整顆碟上可能跑幾十秒，所以放背景執行緒；匯入在對話框裡跑，
    /// 讓操作員先確認「哪個資料夾掛到哪個頻道」再寫入索引。
    /// </para>
    /// </remarks>
    private async void OnImportRecordingsClicked(object sender, RoutedEventArgs e)
    {
        ImportRecordingsButton.IsEnabled = false;
        ImportRecordingsStatusText.Text = Localizer.T("Settings.ImportRecordingsScanning");

        try
        {
            var channels = new ChannelRepository(_store).List();
            var roots = new List<string> { _recordingsRoot };
            roots.AddRange(RecordingStorage.ParseKnownRoots(_settings.Get(RecordingStorage.KnownRootsSettingKey)));
            roots.Add(Path.Combine(_dataRoot, "recordings"));

            var distinct = roots
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var folders = await Task.Run(() =>
                new RecordingDiskImporter(new SegmentRepository(_store)).Scan(distinct, channels));

            if (folders.Count == 0)
            {
                ImportRecordingsStatusText.Text = Localizer.T("Settings.ImportRecordingsEmpty");
                return;
            }

            var window = new RecordingImportWindow(_store, folders) { Owner = this };
            window.ShowDialog();

            if (window.Report is { } report)
            {
                ImportRecordingsStatusText.Text = report.AnyImported
                    ? string.Format(
                        Localizer.T("Settings.ImportRecordingsDone"),
                        report.Imported + report.Revived,
                        FormatBytes(report.Bytes))
                    : Localizer.T("Settings.ImportRecordingsNothingTaken");

                if (report.AnyImported)
                {
                    ReloadUsage();
                }
            }
            else
            {
                ImportRecordingsStatusText.Text = string.Empty;
            }
        }
        catch (Exception ex)
        {
            ImportRecordingsStatusText.Text =
                string.Format(Localizer.T("Settings.ImportRecordingsFailed"), ex.Message);
        }
        finally
        {
            ImportRecordingsButton.IsEnabled = true;
        }
    }

    private static long QuotaBytesFromGb(double gb) => (long)(gb * 1024 * 1024 * 1024);

    private void ReloadLicense()
    {
        // 顯示與判斷共用同一份 DB 授權列（LicenseService），不再另外讀授權檔。
        // 兩邊各讀一份會出現「設定頁寫著已授權、錄影閘門卻認為未匯入」的矛盾。
        var gate = new LicenseUiGate(_store);
        var license = gate.Current;
        if (license.Decision == LicenseDecision.Valid && license.Record is not null)
        {
            var record = license.Record;
            var expire = record.ExpiresUtc.HasValue
                ? string.Format(Localizer.T("Settings.LicenseExpire"), record.ExpiresUtc.Value)
                : Localizer.T("Settings.LicensePerpetual");
            var tierText = string.IsNullOrEmpty(record.Tier) ? string.Empty : $"{record.Tier}／";
            LicenseStatusText.Text = string.Format(Localizer.T("Settings.LicenseStatusValid"), tierText, record.MaxCameras, expire);

            // 剩餘通道＝授權上限 − 已設定頻道數（§19.4「等級／到期／剩餘通道」）。
            // 與錄影閘門同源的 ChannelRepository，避免另一套「在錄數」算法造成兩個數字。
            var used = new ChannelRepository(_store).List().Count;
            var seats = Math.Max(0, record.MaxCameras - used);
            LicenseSeatsText.Text = string.Format(Localizer.T("Settings.LicenseSeats"), seats, used, record.MaxCameras);
        }
        else
        {
            LicenseStatusText.Text = string.Format(Localizer.T("Settings.LicenseStatusInvalid"), license.Message ?? license.Decision.ToString());
            LicenseSeatsText.Text = Localizer.T("Settings.LicenseSeatsNone");
        }

        MachineText.Text = MachineIdProvider.GetDeviceCode();
        LicenseFeatureList.ItemsSource = BuildFeatureChips(license.Features);
        ApplyLicenseVisibility(gate);
    }

    /// <summary>已授權功能清單的一列。</summary>
    private sealed record FeatureChip(string Label);

    /// <summary>
    /// 列出<b>全部</b>已知旗標，沒有的那幾項標成未授權。
    /// </summary>
    /// <remarks>
    /// 為什麼連未授權的也要列出：未授權功能是直接從介面上隱藏的（§19.4），
    /// 所以操作員看到的是「排程按鈕不見了」，畫面上沒有任何線索說明原因，
    /// 也不曉得要怎麼才能開。如果只顯示已授權的清單，他看到的就是一個空集合，
    /// 頂多以為自己買了什麼都沒有的版本。把缺什麼寫出來，他才知道該問廠商加哪一項。
    /// </remarks>
    /// <remarks>
    /// 授權檔裡出現我們不認識的旗標時也要顯示：<see cref="LicenseFeatures.IsKnown"/>
    /// 存在的理由就是上游會新增旗標，把不認識的當成「未授權」會讓操作員
    /// 對一個已經付款的功能產生錯誤印象。
    /// </remarks>
    private static IReadOnlyList<FeatureChip> BuildFeatureChips(IReadOnlyList<string> grantedFeatures)
    {
        var granted = new HashSet<string>(grantedFeatures, StringComparer.Ordinal);

        var chips = LicenseFeatures.All
            .Select(feature => new
            {
                Label = LicenseFeatures.DisplayName(feature),
                Granted = granted.Contains(feature),
            })
            .ToList();

        foreach (var feature in granted.Where(f => !LicenseFeatures.IsKnown(f)).OrderBy(f => f, StringComparer.Ordinal))
        {
            chips.Add(new { Label = feature, Granted = true });
        }

        var missing = Localizer.T("License.FeatureMissing");
        return chips
            .Select(c => new FeatureChip(c.Granted ? c.Label : $"{c.Label} {missing}"))
            .ToList();
    }

    /// <summary>把設備碼複製到剪貼簿，省去使用者手抄 32 碼 hex 的錯誤（§19.4 導入流程）。</summary>
    private void OnCopyMachineClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(MachineText.Text);
            LicenseApplyText.Text = Localizer.T("Settings.LicenseCopied");
        }
        catch (Exception ex)
        {
            LicenseApplyText.Text = string.Format(Localizer.T("Settings.LicenseCopyFailed"), ex.Message);
        }
    }

    /// <summary>依授權隱藏設定中心裡的受限功能（M209），並補上到期提醒（M211）。</summary>
    private void ApplyLicenseVisibility(LicenseUiGate gate)
    {
        gate.Apply(ShareEnabledBox, LicenseFeatures.Remote);
        gate.Apply(SharePortBox, LicenseFeatures.Remote);
        gate.Apply(ShareBaseUrlBox, LicenseFeatures.Remote);
        gate.Apply(ShareApplyButton, LicenseFeatures.Remote);
        gate.Apply(ShareServiceStatusText, LicenseFeatures.Remote);
        gate.Apply(LaunchScheduleButton, LicenseFeatures.Schedule, Localizer.T("Settings.LaunchScheduleTip"));
        gate.Apply(LaunchDetectionButton, LicenseFeatures.AiL1, Localizer.T("Settings.LaunchDetectionTip"));
        gate.Apply(PatrolButton, LicenseFeatures.Schedule, Localizer.T("Main.PatrolTip"));
        gate.Apply(AudioButton, LicenseFeatures.Ai, Localizer.T("Main.AudioTip"));
        gate.Apply(IoButton, LicenseFeatures.Gis, Localizer.T("Main.IoTip"));
        gate.Apply(TamperEnabledBox, LicenseFeatures.Ai);
        gate.Apply(EnterpriseSection, LicenseFeatures.AdSso);

        // AI 疊加的開關跟著監看牆移到這一頁：可見性與 handler 必須綁同一個旗標，
        // 否則會出現舊傷（可見性綁 ai.l1、handler 要 ai ⇒ 看得到、一按就失敗）。
        gate.Apply(WallAiOverlayCheck, LicenseFeatures.Ai, Localizer.T("Main.AiOverlayTip"));

        // 續期動作就在這個頁面，提醒也得在這裡再說一次（§19.4 到期前 14 天提醒）。
        var notice = gate.Current.Expiry(DateTime.UtcNow);
        LicenseExpiryText.Text = notice.ShouldWarn ? notice.Message ?? string.Empty : string.Empty;
        LicenseExpiryText.Visibility = notice.ShouldWarn ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnApplyLicenseClicked(object sender, RoutedEventArgs e)
    {
        var token = LicenseKeyBox.Text?.Trim() ?? string.Empty;
        var actor = SessionContext.CurrentUser?.Username ?? "system";

        // 單一來源（M222）：驗簽／機器綁定／落表／稽核一律走 LicenseService.Apply（§19.7／§19.8）。
        // 不再先用 raw LicenseManager 驗一次——兩套判斷會出現「設定頁說無效、閘門卻說有效」。
        var applied = new LicenseService(_store).Apply(token, actor, DateTime.UtcNow);

        // 只有可信任的結果才落授權檔；若先寫檔再驗，作廢／回流／簽章錯的金鑰會被
        // 下一次啟動的 RefreshDefault 從檔裡讀回來，等於繞過了拒絕。
        if (applied.Decision is not (LicenseDecision.Valid or LicenseDecision.Expired))
        {
            LicenseApplyText.Text = string.Format(Localizer.T("Settings.LicenseNotApplied"), applied.Message ?? applied.Decision.ToString());
            ReloadLicense();
            return;
        }

        try
        {
            var file = LicenseManager.DefaultPath;
            var dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(file, token);
            var expiryNote = applied.Message ?? Localizer.T("Settings.LicenseRenewSoon");
            LicenseApplyText.Text = applied.Decision == LicenseDecision.Valid
                ? string.Format(Localizer.T("Settings.LicenseApplied"), applied.MaxCameras)
                : string.Format(Localizer.T("Settings.LicenseAppliedExpired"), expiryNote);
        }
        catch (Exception ex)
        {
            LicenseApplyText.Text = string.Format(Localizer.T("Settings.LicenseAppliedFileFailed"), ex.Message);
        }

        ReloadLicense();
    }

    private void OnLaunchPlaybackClicked(object sender, RoutedEventArgs e)
        => new PlaybackWindow(_store, playbackFinalizer: _playbackFinalizer) { Owner = this }.Show();

    private void OnLaunchEventsClicked(object sender, RoutedEventArgs e)
        => new EventCenterWindow(_store, playbackFinalizer: _playbackFinalizer) { Owner = this }.Show();

    private void OnLaunchScheduleClicked(object sender, RoutedEventArgs e)
    {
        if (!new LicenseUiGate(_store).Allows(LicenseFeatures.Schedule))
        {
            LicenseApplyText.Text = new LicenseUiGate(_store).DenialMessage(LicenseFeatures.Schedule);
            return;
        }

        new SchedulingWindow(_store) { Owner = this }.Show();
    }

    private void OnLaunchDetectionClicked(object sender, RoutedEventArgs e)
    {
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.AiL1))
        {
            LicenseApplyText.Text = gate.DenialMessage(LicenseFeatures.AiL1);
            return;
        }

        new DetectionWindow(_store) { Owner = this }.Show();
    }

    // ── 工具（原監控中心「更多工具」，整合進設定中心）─────────────────────

    /// <summary>填入工具頁的 PTZ 頻道下拉（來源＝channels 清單）。</summary>
    private void ReloadTools()
    {
        var previous = PtzChannelCombo.SelectedItem is ChannelInfo c ? c.Id : (int?)null;
        var channels = new ChannelRepository(_store).List();
        PtzChannelCombo.ItemsSource = channels;
        if (previous is int id)
        {
            PtzChannelCombo.SelectedItem = channels.FirstOrDefault(c => c.Id == id);
        }

        if (PtzChannelCombo.SelectedItem is null && channels.Count > 0)
        {
            PtzChannelCombo.SelectedIndex = 0;
        }
    }

    private void OpenTool(Window window)
    {
        window.Owner = this;
        window.Show();
    }

    /// <summary>管理動作的身分檢查：viewer 一律擋下並說明原因。</summary>
    private bool RequireAdmin()
    {
        if (SessionContext.IsAdmin)
        {
            return true;
        }

        ToolsStatusText.Text = Localizer.T("Settings.AdminOnly");
        return false;
    }

    private void OnExportClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new ExportWindow(_store, _dataRoot));
    }

    private void OnExportCenterClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new ExportCenterWindow(_store, _dataRoot));
    }

    private void OnNotificationClicked(object sender, RoutedEventArgs e)
    {
        OpenTool(new NotificationLogWindow(_store, ch =>
        {
            var center = new EventCenterWindow(_store, alerts: _manager?.Alerts, playbackFinalizer: _playbackFinalizer) { Owner = this };
            center.Show();
            center.FocusUnacknowledged(ch);
        }));
    }

    private void OnRedactionClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new RedactionWindow(_store, _dataRoot));
    }

    private void OnDewarpClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new DewarpWindow(_store, _dataRoot));
    }

    private void OnPtzClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        if (PtzChannelCombo.SelectedItem is not ChannelInfo channel)
        {
            ToolsStatusText.Text = Localizer.T("Settings.PtzPickChannel");
            return;
        }

        if (channel.DeviceId is not int deviceId)
        {
            ToolsStatusText.Text = Localizer.T("Settings.PtzNoDevice");
            return;
        }

        var device = new DeviceRepository(_store, new AuditLogRepository(_store)).Get(deviceId);
        if (device is null)
        {
            ToolsStatusText.Text = Localizer.T("Settings.PtzNoDevice");
            return;
        }

        OpenTool(new PtzWindow(_store, channel, device));
    }

    private void OnStreamClicked(object sender, RoutedEventArgs e)
        => OpenTool(new StreamSwitchWindow(_store, _manager));

    private void OnAudioClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.Ai))
        {
            ToolsStatusText.Text = gate.DenialMessage(LicenseFeatures.Ai);
            return;
        }

        OpenTool(new AudioWindow(_store));
    }

    private void OnPatrolClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.Schedule))
        {
            ToolsStatusText.Text = gate.DenialMessage(LicenseFeatures.Schedule);
            return;
        }

        OpenTool(new PatrolWindow(_store, _patrolHost));
    }

    private void OnReportsClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new ReportsWindow(_store, _dataRoot));
    }

    private void OnSynopsisClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new SynopsisWindow(_store, _dataRoot));
    }

    private void OnSearchClicked(object sender, RoutedEventArgs e) => OpenSearchWindow();

    private void OpenSearchWindow() => OpenTool(new SearchWindow(_store));

    private void OnSystemHealthClicked(object sender, RoutedEventArgs e) => OpenSystemHealthWindow();

    private void OpenSystemHealthWindow() => OpenTool(new SystemHealthWindow(_store));

    /// <summary>開啟門禁管理視窗（§362）：Web 門禁 26 頁搬到桌面，資料直接讀 Storage 服務。</summary>
    /// <remarks>§417：同一時間只開一個門禁視窗，重複點擊只把既有視窗帶到前景；「進階設定」轉入舊版頁。</remarks>
    private void OpenAccessWindow()
    {
        if (_accessWindow is not null)
        {
            if (_accessWindow.WindowState == WindowState.Minimized)
            {
                _accessWindow.WindowState = WindowState.Maximized;
            }

            _accessWindow.Activate();
            _accessWindow.Focus();
            return;
        }

        var window = new AccessWindow(_store) { OpenAdvancedSettings = ShowLegacyAccessPage };
        window.Closed += (_, _) => _accessWindow = null;
        _accessWindow = window;
        OpenTool(window);
    }

    private void OnAccessClicked(object sender, RoutedEventArgs e) => OpenAccessWindow();

    private void OnAlarmManagerClicked(object sender, RoutedEventArgs e)
        => OpenTool(new AlarmManagerWindow(_store, _manager?.Alerts));

    private void OnRulesClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new RulesWindow(
            _store,
            eventRulesChanged: _eventRulesChanged,
            alarmCounts: _ruleAlarmCounts,
            acknowledgeRule: _acknowledgeRule,
            acknowledgeAll: _acknowledgeAll));
    }

    private void OnIoClicked(object sender, RoutedEventArgs e)
    {
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.Gis))
        {
            ToolsStatusText.Text = gate.DenialMessage(LicenseFeatures.Gis);
            return;
        }

        OpenTool(new IoWindow(_store));
    }

    private void OnAuditClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new AuditLogWindow(_store, _dataRoot));
    }

    private void OnLegalHoldClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new LegalHoldWindow(_store, allowRevoke: true));
    }

    private void OnSmartwallClicked(object sender, RoutedEventArgs e) => OpenSmartwallWindow();

    private void OpenSmartwallWindow() => OpenTool(new SmartwallWindow(_store));

    private void OnPosClicked(object sender, RoutedEventArgs e) => OpenPosWindow();

    private void OpenPosWindow() => OpenTool(new PosWindow(_store));

    private void OnEdgeBackfillClicked(object sender, RoutedEventArgs e) => OpenEdgeBackfillWindow();

    private void OpenEdgeBackfillWindow() => OpenTool(new EdgeBackfillWindow(_store, _dataRoot));

    private void OnFailoverClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new FailoverWindow(_store));
    }

    private void OnTalkClicked(object sender, RoutedEventArgs e)
    {
        if (!RequireAdmin())
        {
            return;
        }

        OpenTool(new TalkWindow(_store));
    }

    // ── 電子地圖（M41，§16.1）：編輯器整窗重排，設定頁只留入口 ──

    private void OnOpenMapEditorClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            new MapEditorWindow(_store, _mapsRoot, _io) { Owner = this }.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"MapEditorWindow: {ex.GetType().Name}\n{ex.Message}\n{ex.StackTrace}",
                "MapEditorWindow",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    // ── 身份與權限（M42，§18.6） ──

    private void ReloadAuthPolicy()
    {
        var auth = new AuthService(_store);
        AuthEnabledBox.IsChecked = auth.IsAuthEnabled;
        AuthThresholdBox.Text = auth.LockoutThreshold.ToString(CultureInfo.InvariantCulture);
        AuthMinutesBox.Text = auth.LockoutMinutes.ToString(CultureInfo.InvariantCulture);
    }

    private void ReloadUsers()
    {
        UserList.ItemsSource = _users.ListUsers().Select(u => new UserRow(
            u.Id,
            u.Username,
            u.Role,
            u.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"),
            u.FailedLogins > 0 ? $"{u.FailedLogins}{(u.LockedUntil is { Length: > 0 } ? Localizer.T("Settings.LockedSuffix") : string.Empty)}" : "0",
            u.LastLogin is { Length: > 0 } ll
                ? SqliteStore.FromIso(ll).ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
                : "—")).ToList();

        UserToggleButton.IsEnabled = false;
        UserDeleteButton.IsEnabled = false;
        UserUnlockButton.IsEnabled = false;
    }

    // ── 企業身份（M50，§14.7 #1：OIDC／LDAP SSO） ──

    private void ReloadEnterpriseProviders()
    {
        EnterpriseProviderList.ItemsSource = _enterprise.ListProviders()
            .Select(p => new EnterpriseProviderRow(
                p.Id,
                p.Name,
                p.Kind.ToUpperInvariant(),
                p.Enabled ? Localizer.T("Settings.Enabled") : Localizer.T("Settings.Disabled"),
                SummarizeProvider(p)))
            .ToList();
    }

    private static string SummarizeProvider(AuthProviderRecord provider)
        => provider.Kind == AuthProviderRepository.KindOidc
            ? OidcOptions.FromJson(provider.ConfigJson).Issuer
            : LdapSettings.FromJson(provider.ConfigJson).Host;

    private void OnEntAddClicked(object sender, RoutedEventArgs e)
    {
        // ad 旗標限定（M219）：整區已隱藏，處理器仍要再擋一次。
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.AdSso))
        {
            EntReportText.Text = gate.DenialMessage(LicenseFeatures.AdSso);
            return;
        }

        var name = EntNameBox.Text.Trim();
        if (name.Length == 0)
        {
            EntReportText.Text = Localizer.T("Settings.ProviderNameRequired");
            return;
        }

        var kind = (EntKindCombo.SelectedItem as ComboBoxItem)?.Content as string ?? AuthProviderRepository.KindOidc;
        var issuer = EntIssuerBox.Text.Trim();
        var audience = EntAudienceBox.Text.Trim();
        var adminGroups = EntAdminGroupsBox.Text
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var defaultRole = (EntDefaultRoleCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "viewer";

        string configJson;
        if (kind == AuthProviderRepository.KindOidc)
        {
            if (issuer.Length == 0)
            {
                EntReportText.Text = Localizer.T("Settings.ProviderIssuerRequired");
                return;
            }

            var roleClaim = EntRoleClaimBox.Text.Trim();
            configJson = new OidcOptions
            {
                Issuer = issuer,
                Audience = audience,
                ClientId = audience.Length > 0 ? audience : null,
                RoleClaim = roleClaim.Length > 0 ? roleClaim : "roles",
                AdminGroups = adminGroups,
                DefaultRole = defaultRole,
                JwksJson = EntJwksBox.Text.Trim().Length > 0 ? EntJwksBox.Text.Trim() : null,
            }.ToJson();
        }
        else
        {
            configJson = new LdapSettings
            {
                Host = issuer,
                BaseDn = audience,
                AdminGroups = adminGroups,
                DefaultRole = defaultRole,
            }.ToJson();
        }

        try
        {
            _providers.Add(name, kind, configJson);
            EntReportText.Text = string.Format(Localizer.T("Settings.ProviderAdded"), name, kind);
            ReloadEnterpriseProviders();
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            EntReportText.Text = string.Format(Localizer.T("Settings.ProviderNameExists"), name);
        }
    }

    private void OnEntToggleClicked(object sender, RoutedEventArgs e)
    {
        // ad 旗標限定（M219）：整區已隱藏，處理器仍要再擋一次。
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.AdSso))
        {
            EntReportText.Text = gate.DenialMessage(LicenseFeatures.AdSso);
            return;
        }

        if (EnterpriseProviderList.SelectedItem is not EnterpriseProviderRow row)
        {
            EntReportText.Text = Localizer.T("Settings.SelectProviderFirst");
            return;
        }

        var record = _providers.Get(row.Id);
        if (record is null)
        {
            EntReportText.Text = Localizer.T("Settings.ProviderMissing");
            ReloadEnterpriseProviders();
            return;
        }

        _providers.SetEnabled(row.Id, !record.Enabled);
        EntReportText.Text = string.Format(Localizer.T("Settings.ProviderToggled"), row.Name, record.Enabled ? Localizer.T("Settings.Disabled") : Localizer.T("Settings.Enabled"));
        ReloadEnterpriseProviders();
    }

    private void OnEntDeleteClicked(object sender, RoutedEventArgs e)
    {
        // ad 旗標限定（M219）：整區已隱藏，處理器仍要再擋一次。
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.AdSso))
        {
            EntReportText.Text = gate.DenialMessage(LicenseFeatures.AdSso);
            return;
        }

        if (EnterpriseProviderList.SelectedItem is not EnterpriseProviderRow row)
        {
            EntReportText.Text = Localizer.T("Settings.SelectProviderFirst");
            return;
        }

        _providers.Delete(row.Id);
        EntReportText.Text = string.Format(Localizer.T("Settings.ProviderDeleted"), row.Name);
        ReloadEnterpriseProviders();
    }

    private void OnAuthEnabledChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressAuthToggle)
        {
            return;
        }

        var enabled = AuthEnabledBox.IsChecked == true;

        // 啟用前必須至少有一個啟用中的 admin。否則下次啟動會卡在 LoginWindow，
        // 沒有帳號能登入，等於把操作者鎖在門外（只能改 DB 救援）。
        if (enabled && !new AuthService(_store).HasEnabledAdmin())
        {
            _suppressAuthToggle = true;
            AuthEnabledBox.IsChecked = false;
            _suppressAuthToggle = false;
            UserReportText.Text = Localizer.T("Settings.AuthNoAdmin");
            return;
        }

        _settings.Set("auth.enabled", enabled ? "1" : "0");
        UserReportText.Text = enabled ? Localizer.T("Settings.AuthEnabledNotice") : Localizer.T("Settings.AuthDisabledNotice");
    }

    private void OnAuthApplyClicked(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(AuthThresholdBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold) || threshold < 1 ||
            !int.TryParse(AuthMinutesBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) || minutes < 1)
        {
            UserReportText.Text = Localizer.T("Settings.LoginLockoutPositive");
            return;
        }

        _settings.Set("auth.lockout.threshold", threshold.ToString(CultureInfo.InvariantCulture));
        _settings.Set("auth.lockout.minutes", minutes.ToString(CultureInfo.InvariantCulture));
        UserReportText.Text = string.Format(Localizer.T("Settings.LoginLockoutApplied"), threshold, minutes);
    }

    private void OnUserAddClicked(object sender, RoutedEventArgs e)
    {
        var name = UserAddNameBox.Text.Trim();
        var password = UserAddPasswordBox.Password;
        if (name.Length == 0 || password.Length == 0)
        {
            UserReportText.Text = Localizer.T("Settings.UserNamePasswordRequired");
            return;
        }

        var role = (UserAddRoleCombo.SelectedItem as ComboBoxItem)?.Content as string ?? "viewer";
        try
        {
            _users.CreateUser(name, PasswordHasher.Hash(password), role);
            UserReportText.Text = string.Format(Localizer.T("Settings.UserAdded"), name, role);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            UserReportText.Text = string.Format(Localizer.T("Settings.UserNameExists"), name);
            return;
        }

        UserAddNameBox.Clear();
        UserAddPasswordBox.Clear();
        ReloadUsers();
    }

    private void OnUserSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = UserList.SelectedItem is UserRow;
        UserToggleButton.IsEnabled = selected;
        UserDeleteButton.IsEnabled = selected;
        UserUnlockButton.IsEnabled = selected;
    }

    private void OnUserToggleClicked(object sender, RoutedEventArgs e)
    {
        if (UserList.SelectedItem is not UserRow row)
        {
            UserReportText.Text = Localizer.T("Settings.SelectUserFirst");
            return;
        }

        var user = _users.GetById(row.Id);
        if (user is null)
        {
            return;
        }

        // 停用最後一個啟用中的 admin（且登入驗證已開）＝把自己鎖在門外。
        if (user.Enabled && new AuthService(_store).WouldRemoveLastEnabledAdmin(row.Id))
        {
            UserReportText.Text = string.Format(Localizer.T("Settings.CannotDisableLastAdmin"), row.Username);
            return;
        }

        _users.SetEnabled(row.Id, !user.Enabled);
        UserReportText.Text = string.Format(Localizer.T("Settings.UserToggled"), row.Username, user.Enabled ? Localizer.T("Settings.Disabled") : Localizer.T("Settings.Enabled"));
        ReloadUsers();
    }

    private void OnUserUnlockClicked(object sender, RoutedEventArgs e)
    {
        if (UserList.SelectedItem is not UserRow row)
        {
            UserReportText.Text = Localizer.T("Settings.SelectUserFirst");
            return;
        }

        _users.ClearLock(row.Id);
        UserReportText.Text = string.Format(Localizer.T("Settings.UserUnlocked"), row.Username);
        ReloadUsers();
    }

    private void OnUserDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (UserList.SelectedItem is not UserRow row)
        {
            UserReportText.Text = Localizer.T("Settings.SelectUserFirst");
            return;
        }

        // 刪除最後一個啟用中的 admin（且登入驗證已開）＝把自己鎖在門外。
        if (new AuthService(_store).WouldRemoveLastEnabledAdmin(row.Id))
        {
            UserReportText.Text = string.Format(Localizer.T("Settings.CannotDeleteLastAdmin"), row.Username);
            return;
        }

        _users.DeleteUser(row.Id);
        UserReportText.Text = string.Format(Localizer.T("Settings.UserDeleted"), row.Username);
        ReloadUsers();
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        try { DialogResult = false; } catch { }
        Close();
    }

    /// <summary>
    /// 接上監看牆的顯示開關：建立 CheckBox→項目對照、載入現況、接回拋事件。
    /// </summary>
    /// <remarks>
    /// 回拋事件必須在關窗時解除：主視窗活得比設定中心久，留著訂閱等於每開一次設定就多
    /// 一個已關閉的視窗被呼叫，事件清單只會長不會短。
    /// </remarks>
    private void SetupWallDisplay()
    {
        _wallDisplayBoxes[WallQuickBarCheck] = WallDisplayOption.QuickBar;
        _wallDisplayBoxes[WallEventPanelCheck] = WallDisplayOption.EventPanel;
        _wallDisplayBoxes[WallAlarmPopupCheck] = WallDisplayOption.AlarmPopup;
        _wallDisplayBoxes[WallSecondScreenCheck] = WallDisplayOption.SecondScreen;
        _wallDisplayBoxes[WallAiOverlayCheck] = WallDisplayOption.AiOverlay;

        ReloadWallDisplay();

        if (_wallDisplay is { } wall)
        {
            wall.WallDisplayOptionChanged += OnWallDisplayOptionChanged;
            Closed += (_, _) => wall.WallDisplayOptionChanged -= OnWallDisplayOptionChanged;
        }
        else
        {
            // 沒有牆面可比對（例如未來從 CLI 開設定）：整區停用，免得勾了什麼都沒發生。
            WallDisplaySection.IsEnabled = false;
        }
    }

    /// <summary>把牆面目前的顯示狀態填進勾選框（壓住事件，否則只是看一次就回寫一趟）。</summary>
    private void ReloadWallDisplay()
    {
        _suppressWallDisplay = true;
        try
        {
            foreach (var (box, option) in _wallDisplayBoxes)
            {
                box.IsChecked = _wallDisplay?.GetWallDisplayOption(option) == true;
            }
        }
        finally
        {
            _suppressWallDisplay = false;
        }
    }

    /// <summary>
    /// 設定頁勾選／取消某個監看牆顯示項目。勾選狀態一律以牆面回報的<b>實際生效</b>值為準：
    /// AI 沒有 <c>ai</c> 授權、第二螢幕開不起來時要退回，否則畫面不動而勾選說「已開啟」。
    /// </summary>
    private void OnWallDisplayToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressWallDisplay
            || sender is not CheckBox box
            || !_wallDisplayBoxes.TryGetValue(box, out var option)
            || _wallDisplay is null)
        {
            return;
        }

        var requested = box.IsChecked == true;
        var effective = _wallDisplay.SetWallDisplayOption(option, requested);
        if (effective == requested)
        {
            return;
        }

        _suppressWallDisplay = true;
        try
        {
            box.IsChecked = effective;
        }
        finally
        {
            _suppressWallDisplay = false;
        }

        if (requested)
        {
            ToolsStatusText.Text = Localizer.T("Settings.WallDisplayUnavailable");
        }
    }

    /// <summary>牆面自己關掉某個顯示項目（鏡像窗被 ✕／Esc 關閉、螢幕被拔掉）時同步勾選。</summary>
    private void OnWallDisplayOptionChanged(object? sender, WallDisplayOption option)
    {
        foreach (var (box, mapped) in _wallDisplayBoxes)
        {
            if (mapped != option)
            {
                continue;
            }

            _suppressWallDisplay = true;
            try
            {
                box.IsChecked = _wallDisplay?.GetWallDisplayOption(option) == true;
            }
            finally
            {
                _suppressWallDisplay = false;
            }
        }
    }

    private void SetupScreenAssignments()
    {
        _screenAssignmentBoxes[ScreenCenterCombo] = ScreenAssignment.CenterKey;
        _screenAssignmentBoxes[ScreenPlaybackCombo] = ScreenAssignment.PlaybackKey;
        _screenAssignmentBoxes[ScreenEMapCombo] = ScreenAssignment.EMapKey;
        ReloadScreenAssignmentOptions();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnDisplaySettingsChanged(sender, e)));
            return;
        }

        if (!IsLoaded)
        {
            return;
        }

        ReloadScreenAssignmentOptions();
    }

    /// <summary>
    /// 重建螢幕選項並回填已儲存值。語言切換時標籤要更新，螢幕拔插後選項也可能變動；
    /// 找不到已儲存裝置時退回主螢幕（避免指到不存在的螢幕）。
    /// </summary>
    private void ReloadScreenAssignmentOptions()
    {
        if (_screenAssignmentBoxes.Count == 0)
        {
            return;
        }

        _suppressScreenAssignment = true;
        try
        {
            var options = ScreenAssignment.ListOptions();
            foreach (var (combo, key) in _screenAssignmentBoxes)
            {
                var saved = _settings.Get(key);
                combo.Items.Clear();
                ComboBoxItem? selected = null;
                foreach (var option in options)
                {
                    var item = new ComboBoxItem { Content = option.Label, Tag = option.Value };
                    combo.Items.Add(item);
                    if (string.Equals(option.Value, saved, StringComparison.OrdinalIgnoreCase))
                    {
                        selected = item;
                    }
                }

                combo.SelectedItem = selected
                    ?? combo.Items.OfType<ComboBoxItem>()
                        .FirstOrDefault(i => string.Equals(i.Tag as string, ScreenAssignment.PrimaryValue, StringComparison.Ordinal));
            }
        }
        finally
        {
            _suppressScreenAssignment = false;
        }
    }

    private void OnScreenAssignmentChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressScreenAssignment
            || sender is not ComboBox combo
            || !_screenAssignmentBoxes.TryGetValue(combo, out var key)
            || combo.SelectedItem is not ComboBoxItem { Tag: string value })
        {
            return;
        }

        _settings.Set(key, value);
        _screenAssignmentChanged?.Invoke(key, value);
    }

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
        }
    }

    /// <summary>關窗時停掉 IO 即時狀態與門禁自動刷新的節拍：設定中心可能開很久，計時器不留著空轉。</summary>
    protected override void OnClosed(EventArgs e)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SetAccessEventsLive(false);
        _ioStateTimer.Stop();
        _accessLiveTimer.Stop();
        base.OnClosed(e);
    }
}