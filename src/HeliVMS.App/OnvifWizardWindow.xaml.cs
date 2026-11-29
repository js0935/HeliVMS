using System.Windows;
using System.Windows.Controls;
using HeliVMS.Devices.Onvif;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// ONVIF 設備探索／設定嚮導（M2 驗收前置：自動發現 IPC、探測 Profile、取 RTSP 加入頻道）。
/// 多廠牌相容：手動位址會探測各廠牌常見 device service 路徑與埠，多播被封鎖時以單播 WS-Discovery 回退。
/// 關閉時若點「加入頻道」，DialogResult=True 並回傳 ChannelName／StreamUrl。
/// </summary>
public partial class OnvifWizardWindow : Window
{
    /// <summary>清單上的一列設備；勾選＝批次加入的對象。</summary>
        public sealed class DeviceRow
    {
        public DeviceRow(DiscoveredDevice device, string? knownDeviceName)
        {
            Device = device;
            NameHint = device.NameHint ?? string.Empty;
            Address = device.HttpXAddr ?? device.EndpointAddress;
            KnownDeviceName = knownDeviceName;
            IsKnown = !string.IsNullOrWhiteSpace(knownDeviceName);
            IsChecked = !IsKnown;
        }

        public DiscoveredDevice Device { get; }
        public string NameHint { get; }
        public string Address { get; }
        public string? KnownDeviceName { get; }
        public bool IsKnown { get; }
        public string KnownLabel => IsKnown
            ? string.Format(Localizer.T("Onvif.AlreadyAddedAs"), KnownDeviceName)
            : string.Empty;
        public bool IsChecked { get; set; }
    }

private List<DeviceRow> _rows = [];
    private List<OnvifEnrollmentCandidate> _candidates = [];
    private readonly List<OnvifProfile> _profiles = [];
    private string _deviceLabel = string.Empty;
    private string _deviceName = string.Empty;
    private string? _deviceXAddr;
    private OnvifDeviceService? _service;
    private OnvifProfile? _mainProfile;
    private OnvifProfile? _subProfile;
    private bool _busy;
    private CancellationTokenSource? _cts;

    /// <summary>
    /// 每個 profile 的實際解析度探測上限。多個 ffprobe 同時連線會互相搶占攝影機的 RTSP 連線數，
    /// 故給較寬裕的時間；逾時者保留 ONVIF 宣告值，不阻斷新增流程。
    /// 探測為並行（Task.WhenAll），故此上限只影響最慢的那一個 profile，不會成倍數累加。
    /// 實測最慢的攝影機（220.130.205.226）單一 profile 探測需 11.6～55.3 秒且波動很大；
    /// 若上限過短，所有 profile 都會探測失敗並靜默退回 ONVIF 宣告值，
    /// 而實測有 21 個 profile 中的 11 個宣告值與實際輸出不符，等同失去這項校正。
    /// </summary>
    private static readonly TimeSpan StreamProbeTimeout = TimeSpan.FromSeconds(45);

    private readonly bool _streamsOnly;

    /// <summary>共用設定來源（記住上次的搜尋條件、標示已加入的攝影機）；null 時全部略過。</summary>
    private readonly SqliteStore? _store;

    /// <summary>上次搜尋的位址運算式；開窗預填，補一台新機不必重打整個網段。</summary>
    private const string LastAddressKey = "onvif.last_address";

    /// <summary>上次使用的 ONVIF 帳號；密碼不存（憑證只在 devices 以 DPAPI 保存）。</summary>
    private const string LastUserKey = "onvif.last_user";

    public OnvifWizardWindow()
        : this(streamsOnly: false, address: null, username: null, password: null, store: null)
    {
    }

    /// <summary>
    /// <paramref name="streamsOnly"/>＝只重新取得一台已知攝影機的碼流（頻道管理「重新取得攝影機碼流」）。
    /// 預填位址與帳密並自動探索：這台攝影機已經在清單裡，操作員指定過，不需要再找一次。
    /// 視窗不最大化——它只是用來確認兩條網址，不是初次加入攝影機的完整流程。
    /// </summary>
    public OnvifWizardWindow(
        bool streamsOnly,
        string? address,
        string? username,
        string? password,
        SqliteStore? store = null)
    {
        _streamsOnly = streamsOnly;
        _store = store;
        InitializeComponent();
        ApplyI18n();
        PrefillLastSearch();

        if (!streamsOnly)
        {
            return;
        }

        WindowState = WindowState.Normal;
        AddButton.Content = Localizer.T("Onvif.UseStreams");
        OnvifDesc.Text = Localizer.T("Onvif.UseStreamsDesc");
        if (!string.IsNullOrWhiteSpace(address))
        {
            AddressBox.Text = address.Trim();
        }

        if (!string.IsNullOrWhiteSpace(username))
        {
            UserBox.Text = username;
        }

        if (!string.IsNullOrEmpty(password))
        {
            PasswordBox.Password = password;
        }

        Loaded += OnStreamsOnlyLoaded;
    }

    /// <summary>
    /// 視窗顯示後才自動探索：在建構子直接跑會在下一次配置前就開始網路 I/O，
    /// 進度條與提示文字都還沒畫出來，操作員只看到一個凍住的空視窗。
    /// </summary>
    private void OnStreamsOnlyLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnStreamsOnlyLoaded;
        OnDiscoverClicked(DiscoverButton, new RoutedEventArgs());
    }

    /// <summary>
    /// 預填上次的搜尋位址，以及系統裡已經在用的帳密。
    /// </summary>
    /// <remarks>
    /// 帳號記在設定裡、密碼不記（設定檔要能備份與跨機還原，密碼在 <c>devices</c> 以 DPAPI 保存）。
    /// 但每次新增攝影機都重打一次機隊共用的那組帳密，只會把操作員推向更短的密碼，
    /// 所以帳密改由 <see cref="OnvifCredentialPlanner"/> 從既有裝置帶入：
    /// 位址指向已知設備就用那台的，否則用全機隊最常用的一組（兩者都可自行覆寫）。
    /// </remarks>
    private void PrefillLastSearch()
    {
        if (_streamsOnly || _store is null)
        {
            return;
        }

        try
        {
            var settings = new SettingsRepository(_store);
            if (string.IsNullOrWhiteSpace(AddressBox.Text))
            {
                var lastAddress = settings.Get(LastAddressKey);
                if (!string.IsNullOrWhiteSpace(lastAddress))
                {
                    AddressBox.Text = lastAddress;
                }
            }

            var prefill = OnvifCredentialPlanner.Resolve(
                AddressBox.Text,
                settings.Get(LastUserKey),
                LoadFleetCredentials());
            if (string.IsNullOrWhiteSpace(UserBox.Text) && !string.IsNullOrWhiteSpace(prefill.Username))
            {
                UserBox.Text = prefill.Username;
            }

            if (PasswordBox.Password.Length == 0 && !string.IsNullOrEmpty(prefill.Password))
            {
                PasswordBox.Password = prefill.Password;
            }
        }
        catch (Exception)
        {
            // 記不住／讀不到搜尋條件不該讓精靈打不開（資料庫忙碌時仍要能加攝影機）。
        }
    }

    /// <summary>
    /// 系統裡的裝置與帳密，供預填使用（DPAPI 解不開的裝置只留帳號）。
    /// </summary>
    /// <remarks>
    /// 讀不到一律回空清單：預填是便利性，不是搜尋的必要條件——資料庫忙碌時操作員仍要能打帳密。
    /// </remarks>
    private IReadOnlyList<OnvifCredentialPlanner.Endpoint> LoadFleetCredentials()
    {
        if (_store is null)
        {
            return [];
        }

        try
        {
            var devices = new DeviceRepository(_store, new AuditLogRepository(_store));
            var endpoints = new List<OnvifCredentialPlanner.Endpoint>();
            foreach (var device in devices.List())
            {
                var (username, password) = devices.GetRtspCredentials(device.Id);
                endpoints.Add(new OnvifCredentialPlanner.Endpoint(device.Ip, username, password));
            }

            return endpoints;
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>記住這次的搜尋條件，下次開窗預填。</summary>
    private void RememberLastSearch()
    {
        if (_streamsOnly || _store is null)
        {
            return;
        }

        try
        {
            var settings = new SettingsRepository(_store);
            var address = AddressBox.Text.Trim();
            if (address.Length > 0)
            {
                settings.Set(LastAddressKey, address);
            }

            if (Username is { } user)
            {
                settings.Set(LastUserKey, user);
            }
        }
        catch (Exception)
        {
            // 同上：記不住不影響這次搜尋的結果。
        }
    }

    /// <summary>
    /// 系統裡既有的攝影機主機名（devices.ip 與頻道位址）；讀不到時回空集合。
    /// </summary>
    /// <remarks>
    /// 寧可「認不出來」也不要「認錯」反過來：讀不到就當作全部未加入，操作員仍可自行判斷；
    /// 讀成一半而亂標，會讓人以為某台已經加過而漏掉它。
    /// </remarks>
    private IReadOnlyDictionary<string, string> LoadKnownHosts()
    {
        if (_store is null)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var devices = new DeviceRepository(_store, new AuditLogRepository(_store)).List();
            var channels = new ChannelRepository(_store).List();
            var deviceLabels = devices
                .Where(d => !string.IsNullOrWhiteSpace(d.Ip))
                .Select(d => ((string?)d.Ip, (string?)d.Name));
            var channelLabels = channels
                .Select(c => (OnvifKnownDevices.HostOf(c.MainStreamUrl), (string?)c.Name));
            return OnvifKnownDevices.BuildLookup(deviceLabels.Concat(channelLabels));
        }
        catch (Exception)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void ApplyI18n()
    {
        Title = Localizer.T("Onvif.Title");
        OnvifHeader.Text = Localizer.T("Onvif.Header");
        OnvifDesc.Text = Localizer.T("Onvif.Desc");
        OnvifAddressLabel.Text = Localizer.T("Onvif.AddressLabel");
        OnvifAddressHint.Text = Localizer.T("Onvif.AddressHint");
        AddressBox.ToolTip = Localizer.T("Onvif.AddressTip");
        BatchAddButton.Content = Localizer.T("Onvif.BatchAdd");
        BatchAddButton.ToolTip = Localizer.T("Onvif.BatchAddTip");
        BatchAddButton.Visibility = _streamsOnly ? Visibility.Collapsed : Visibility.Visible;
        SelectAllButton.ToolTip = Localizer.T("Onvif.SelectAllTip");
        UpdateBatchButtons();
        OnvifUserLabel.Text = Localizer.T("Onvif.UserLabel");
        UserBox.ToolTip = Localizer.T("Onvif.UserTip");
        OnvifPasswordLabel.Text = Localizer.T("Onvif.PasswordLabel");
        PasswordBox.ToolTip = Localizer.T("Onvif.PasswordTip");
        DiscoverButton.Content = Localizer.T("Onvif.Discover");
        DiscoverButton.ToolTip = Localizer.T("Onvif.DiscoverTip");
        CancelButton.Content = Localizer.T("Onvif.Cancel");
        CancelButton.ToolTip = Localizer.T("Onvif.CancelTip");
        AddButton.Content = Localizer.T("Onvif.Add");
        AddButton.ToolTip = Localizer.T("Onvif.AddTip");
        CloseButton.ToolTip = Localizer.T("Onvif.CloseTip");
        OnvifDeviceLabel.Text = Localizer.T("Onvif.DeviceLabel");
        WizardHint.Text = Localizer.T("Onvif.Hint");
    }

    /// <summary>
    /// 要加入的攝影機（單台是長度 1 的清單）。對話結果為 true 時至少一台。
    /// </summary>
    /// <remarks>
    /// 單台與批次共用同一個出口：呼叫端只有一條「逐台命名＋寫入」的路，
    /// 不會出現「批次加進去的沒有 device 記錄」這種只在批次路徑才會踩到的缺口。
    /// </remarks>
    public IReadOnlyList<OnvifEnrollmentCandidate> Candidates => _candidates;

    private string? Username => string.IsNullOrWhiteSpace(UserBox.Text) ? null : UserBox.Text.Trim();

    private string? Password => PasswordBox.Password.Length == 0 ? null : PasswordBox.Password;

    private async void OnDiscoverClicked(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        // 使用與設備載入相同的取消機制，讓「取消」按鈕對探索也能生效。
        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;
        SetBusy(true);
        SetProfiles([]);
        AddButton.IsEnabled = false;

        try
        {
            var expansion = DiscoveryAddressRange.Expand(AddressBox.Text);
            if (expansion.Addresses.Count > 1)
            {
                await RunSweepAsync(expansion, cts, token);
            }
            else if (expansion.Addresses.Count == 1)
            {
                // 手動位址：多廠牌路徑/埠候選探測，失敗時以單播 WS-Discovery 回退
                var address = expansion.Addresses[0];
                SetBusyHint(string.Format(Localizer.T("Onvif.ConnectingTarget"), address));
                var xAddr = await DiscoveryClient.DiscoverByIpAsync(address, Username, Password).WaitAsync(token);
                if (xAddr is null)
                {
                    _rows = [];
                    DeviceList.ItemsSource = null;
                    WizardHint.Text = string.Format(Localizer.T("Onvif.ServiceNotFound"), address);
                    return;
                }

                var host = OnvifEndpointResolver.ExtractHost(xAddr) ?? address;
                SetRows(
                [
                    new DiscoveredDevice
                    {
                        EndpointAddress = $"urn:manual:{host}",
                        XAddrs = [xAddr],
                    },
                ]);
            }
            else
            {
                SetBusyHint(Localizer.T("Onvif.Discovering"));
                SetRows(await DiscoveryClient.DiscoverAsync(TimeSpan.FromSeconds(5)).WaitAsync(token));
            }

            var knownCount = _rows.Count(r => r.IsKnown);
            WizardHint.Text = _rows.Count > 0
                ? knownCount > 0
                    // 說清楚幾台已經在系統裡、預設不勾：否則操作員會以為勾選被吃掉了。
                    ? string.Format(Localizer.T("Onvif.FoundDevicesKnown"), _rows.Count, knownCount)
                    : string.Format(Localizer.T("Onvif.FoundDevices"), _rows.Count)
                : Localizer.T("Onvif.NotFound");

            RememberLastSearch();

            // 重新取得碼流時目標是已綁定的那台攝影機，通常只有一筆；直接選取省一次點擊。
            // 多筆（區網探索回傳很多台）仍留給操作員挑：選錯設備就是把別台的碼流寫進這個頻道。
            if (_streamsOnly && _rows.Count == 1)
            {
                DeviceList.SelectedIndex = 0;
            }
        }
        catch (OperationCanceledException)
        {
            WizardHint.Text = Localizer.T("Onvif.Canceled");
        }
        catch (Exception ex)
        {
            WizardHint.Text = string.Format(Localizer.T("Onvif.DiscoverFailed"), Describe(ex));
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
                SetBusy(false);
            }
        }
    }

    /// <summary>
    /// 網段掃描：把整段位址並行探測，找到的設備一次列出來。
    /// </summary>
    /// <remarks>
    /// 進度用「已完成／總數」而不用百分比：操作員要判斷的是「還剩幾個位址」，
    /// 而掃描速度取決於當下有沒有閒置主機（沒有回應的位址要等逾時）。
    /// </remarks>
    private async Task RunSweepAsync(
        DiscoveryAddressRange.Expansion expansion,
        CancellationTokenSource cts,
        CancellationToken token)
    {
        var total = expansion.Addresses.Count;
        SetBusyHint(string.Format(Localizer.T("Onvif.Sweeping"), 0, total));

        // Progress 在 UI 執行緒回呼（捕捉建立時的 SynchronizationContext），可直接寫控制項。
        var progress = new Progress<(int Done, int Total)>(report =>
        {
            if (ReferenceEquals(_cts, cts))
            {
                SetBusyHint(string.Format(Localizer.T("Onvif.Sweeping"), report.Done, report.Total));
            }
        });

        var found = await DiscoverySweep.RunAsync(
            expansion.Addresses,
            (address, ct) => DiscoveryClient.ProbeAddressAsync(address, Username, Password, ct),
            progress: progress,
            cancellationToken: token);

        SetRows(found);

        if (expansion.Truncated)
        {
            // 明確說出「只掃了一部分」：否則操作員會以為整段都掃過了、只是沒設備。
            WizardHint.Text = string.Format(
                Localizer.T("Onvif.SweepTruncated"), total, DiscoveryAddressRange.MaxAddresses);
        }
    }

    /// <summary>
    /// 更新設備清單（每次重設列，勾選狀態不沿用上一輪）：已在系統裡的標「已加入」且預設不勾。
    /// </summary>
    private void SetRows(IReadOnlyList<DiscoveredDevice> devices)
    {
        var known = LoadKnownHosts();
        _rows = [.. devices.Select(d => new DeviceRow(d, OnvifKnownDevices.KnownLabel(known, d)))];
        DeviceList.ItemsSource = null;
        DeviceList.ItemsSource = _rows;
        UpdateBatchButtons();
    }

    private async void OnDeviceSelected(object sender, SelectionChangedEventArgs e)
    {
        SetProfiles([]);
        AddButton.IsEnabled = false;

        if (DeviceList.SelectedItem is not DeviceRow row || row.Device.HttpXAddr is null)
        {
            return;
        }

        var device = row.Device;

        // 換選設備時先取消仍在進行中的載入（避免兩個連載入交錯覆寫 UI）；新操作接管。
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;
        SetBusy(true);

        var service = new OnvifDeviceService(device.HttpXAddr, Username, Password);
        _service?.Dispose();
        _service = service;
        _deviceXAddr = device.HttpXAddr;

        SetBusyHint(string.Format(Localizer.T("Onvif.Connecting"), device.HttpXAddr));
        try
        {
            var info = await service.GetInfoAsync(token);
            _deviceName = info.DisplayName;
            _deviceLabel = info.DisplayName;

            var profiles = await service.GetProfilesAsync(token);
            token.ThrowIfCancellationRequested();
            _deviceLabel = profiles.Count > 0
                ? string.Format(Localizer.T("Onvif.StreamsSuffix"), _deviceLabel, profiles.Count)
                : _deviceLabel;

            var probeResult = await ProbeResolutionsWithReportAsync(profiles, token, (done, total) =>
            {
                if (ReferenceEquals(_cts, cts))
                {
                    SetBusyHint(string.Format(Localizer.T("Onvif.ProbingRes"), done, total));
                }
            });
            profiles = probeResult.Profiles;

            var snapshotProfileToken = OnvifProfileSelection.SelectMain(profiles)?.Token;
            var diagnostics = await service.ProbeCapabilityDiagnosticsAsync(token, snapshotProfileToken);
            _deviceLabel += FormatCapabilitySummary(diagnostics);

            SetProfiles(profiles);
            SetBusyHint(BuildProfileStatus(profiles.Count, probeResult));
            WizardHint.ToolTip = FormatCapabilityDetails(diagnostics);

            // 使用者不需挑碼流：自動選用最佳主碼流與子碼流（錄影／單畫面用主碼流、多分割用子碼流）。
            _mainProfile = OnvifProfileSelection.SelectMain(profiles);
            var sub = OnvifProfileSelection.SelectSub(profiles);
            _subProfile = sub is not null && _mainProfile is not null && sub.Token != _mainProfile.Token
                ? sub
                : null;

            if (_mainProfile is not null)
            {
                // 於清單顯示目前選用之主碼流；OnProfileSelected 會補齊尚未解析的位址。
            }
        }
        catch (OperationCanceledException)
        {
            SetBusyHint(Localizer.T("Onvif.Canceled"));
        }
        catch (Exception ex)
        {
            SetBusyHint(string.Format(Localizer.T("Onvif.ProbeFailed"), Describe(ex)));
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
                SetBusy(false);
            }
        }
    }

    private sealed record ProfileProbeReport(IReadOnlyList<OnvifProfile> Profiles, int Attempted, int Probed, int Failed, int NoUri);

    /// <summary>
    /// 以實際串流探測（ffprobe）校正各 profile 的解析度。
    /// 實測多款攝影機的 ONVIF VideoEncoderConfiguration/Resolution 與實際輸出不符（21 個 profile 中 11 個），
    /// 故以探測值為準；探測失敗則保留 ONVIF 宣告值，逾時上限見 <see cref="StreamProbeTimeout"/>。
    /// </summary>
    private async Task<ProfileProbeReport> ProbeResolutionsWithReportAsync(
        IReadOnlyList<OnvifProfile> profiles,
        CancellationToken token,
        Action<int, int>? reportProgress = null)
    {
        var targets = profiles.Where(p => p.StreamUri.Length > 0).ToList();
        var noUri = profiles.Count - targets.Count;
        if (targets.Count == 0)
        {
            return new ProfileProbeReport(profiles, 0, 0, 0, noUri);
        }

        var username = Username;
        var password = Password;
        var probed = new Dictionary<string, (int Width, int Height)>(StringComparer.Ordinal);
        var failed = 0;

        // 各 probe 的其中一段在背景執行緒，但 async lambda 的接續會回到 UI thread，
        // 因此對 Dictionary 的寫入與進度回呼都是序列化的，無需額外鎖定。
        var completed = 0;
        await Task.WhenAll(targets.Select(async profile =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                var url = RtspUri.WithCredentials(profile.StreamUri, username, password);

                // ffprobe 依全專案慣例自 PATH 取得；不存在時 Process.Start 失敗，保留 ONVIF 宣告值。
                // 逾時或取消都直接交給 StreamProbe 處理，才能確實終止 ffprobe 進程（避免孤兒進程）。
                var info = await Task.Run(
                    () => StreamProbe.Probe(url, timeout: StreamProbeTimeout, cancellationToken: token),
                    token);

                if (info.Width > 0 && info.Height > 0)
                {
                    probed[profile.Token] = (info.Width, info.Height);
                }
                else
                {
                    Interlocked.Increment(ref failed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 探測失敗不阻斷新增流程：保留 ONVIF 宣告值，但要回報給使用者。
                Interlocked.Increment(ref failed);
            }
            finally
            {
                reportProgress?.Invoke(Interlocked.Increment(ref completed), targets.Count);
            }
        }));

        if (probed.Count == 0)
        {
            return new ProfileProbeReport(profiles, targets.Count, 0, failed, noUri);
        }

        // 探測值較 ONVIF 宣告值可信，故清除原本依宣告值判定的角色後重新分類，
        // 否則 Classify 會沿用既有角色而忽略新的解析度。
        var corrected = OnvifProfileSelection.Classify(profiles.Select(p =>
            probed.TryGetValue(p.Token, out var size)
                ? p.WithProbedResolution(size.Width, size.Height).WithRole(OnvifStreamRole.Unknown)
                : p));

        return new ProfileProbeReport(OnvifProfileSelection.Order(corrected), targets.Count, probed.Count, failed, noUri);
    }

    private static string BuildProfileStatus(int profileCount, ProfileProbeReport probe)
    {
        var status = string.Format(Localizer.T("Onvif.ProfileLoaded"), profileCount);
        if (probe.Attempted == 0)
        {
            if (probe.NoUri > 0)
            {
                status += string.Format(Localizer.T("Onvif.ProfileProbeSkipped"), probe.NoUri);
            }

            return status;
        }

        if (probe.Failed > 0)
        {
            status += string.Format(Localizer.T("Onvif.ProfileProbePartial"), probe.Probed, probe.Attempted, probe.Failed);
        }
        else if (probe.Probed > 0)
        {
            status += string.Format(Localizer.T("Onvif.ProfileProbeOk"), probe.Probed, probe.Attempted);
        }

        if (probe.NoUri > 0)
        {
            status += string.Format(Localizer.T("Onvif.ProfileProbeNoUri"), probe.NoUri);
        }

        return status;
    }

    /// <summary>
    /// 加入頻道：不需使用者挑選碼流，自動帶入主碼流（錄影／單畫面）與子碼流（多分割）。
    /// 多 profile 設備的位址可能是延後解析的，故在此補齊後才回傳。
    /// </summary>
    private async void OnAddClicked(object sender, RoutedEventArgs e)
    {
        var main = _mainProfile ?? OnvifProfileSelection.SelectMain(_profiles);
        if (main is null)
        {
            WizardHint.Text = Localizer.T("Onvif.NoUsableStream");
            return;
        }

        SetBusy(true);
        SetBusyHint(Localizer.T("Onvif.GettingStreamUri"));
        try
        {
            var mainUri = await ResolveStreamUriAsync(main, CancellationToken.None);
            if (mainUri.Length == 0)
            {
                WizardHint.Text = Localizer.T("Onvif.NoMainUri");
                return;
            }

            var sub = _subProfile;
            var subUri = sub is null ? string.Empty : await ResolveStreamUriAsync(sub, CancellationToken.None);
            if (string.Equals(subUri, mainUri, StringComparison.Ordinal))
            {
                subUri = string.Empty;
            }

            // 供呼叫端建立／連結 devices 記錄，讓 RTSP 與 PTZ 共用同一份加密憑證。
            var (ip, port) = ParseHostPort(_deviceXAddr);
            _candidates =
            [
                new OnvifEnrollmentCandidate(
                    string.IsNullOrWhiteSpace(_deviceName) ? main.DisplayLabel : _deviceName,
                    mainUri,
                    subUri.Length > 0 ? subUri : null,
                    ip,
                    port,
                    Username,
                    Password),
            ];

            DialogResult = true;
            Close();
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// 批次加入：把勾選的設備逐台連線、解析主／子碼流，再一次交給呼叫端寫入。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>不做解析度探測</b>：單台的流程會對每個 profile 跑 ffprobe（上限 45 秒），
    /// 十幾台加起來就是十幾分鐘，而批次要的是「先把機器都加進來」。解析度由監看畫面
    /// 第一張影格自行校正，不影響錄影與回放。
    /// </para>
    /// <para>
    /// <b>單台失敗不中止整批</b>：一台連不上不該讓另外十一台重新做一次；成功的照樣交出去，
    /// 失敗的連原因一起回報（呼叫端會把兩邊的數量都寫在畫面上）。
    /// </para>
    /// </remarks>
    private async void OnBatchAddClicked(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var targets = _rows.Where(r => r.IsChecked).ToList();
        if (targets.Count == 0)
        {
            WizardHint.Text = Localizer.T("Onvif.BatchNoneSelected");
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;
        SetBusy(true);
        _candidates = [];
        var failures = new List<string>();

        try
        {
            // 解析邏輯在 HeliVMS.Devices.OnvifEnrollmentPlanner（行為測試在那裡，不必開 UI）。
            var progress = new Progress<(int Done, int Total, string Address)>(report =>
            {
                if (ReferenceEquals(_cts, cts))
                {
                    SetBusyHint(string.Format(
                        Localizer.T("Onvif.BatchProgress"), report.Done, report.Total, report.Address));
                }
            });

            var results = await new OnvifEnrollmentPlanner().RunAsync(
                [.. targets.Select(r => r.Device)],
                Username,
                Password,
                progress,
                token);

            foreach (var result in results)
            {
                if (result.Candidate is { } candidate)
                {
                    _candidates.Add(candidate);
                }
                else
                {
                    failures.Add(
                        $"{result.Device.HttpXAddr ?? result.Device.EndpointAddress}：{result.Error ?? Localizer.T("Onvif.NoUsableStream")}");
                }
            }
        }
        catch (OperationCanceledException)
        {
            WizardHint.Text = Localizer.T("Onvif.Canceled");
            _candidates = [];
            return;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
                SetBusy(false);
            }
        }

        if (_candidates.Count == 0)
        {
            WizardHint.Text = string.Format(Localizer.T("Onvif.BatchAllFailed"), string.Join("；", failures));
            return;
        }

        if (failures.Count > 0)
        {
            // 仍然把成功的交出去；失敗清單由呼叫端在加入結果裡一起顯示。
            WizardHint.Text = string.Format(
                Localizer.T("Onvif.BatchPartial"), _candidates.Count, string.Join("；", failures));
        }

        DialogResult = true;
        Close();
    }

        private void OnSelectAllClicked(object sender, RoutedEventArgs e)
    {
        // 全部已勾就取消全選，否則全選；已知設備預設不勾但仍可由使用者明確勾選。
        var check = _rows.Any(r => !r.IsChecked);
        foreach (var row in _rows)
        {
            row.IsChecked = check;
        }

        DeviceList.ItemsSource = null;
        DeviceList.ItemsSource = _rows;
        UpdateBatchButtons();
    }

    private void OnDeviceCheckClicked(object sender, RoutedEventArgs e)
    {
        UpdateBatchButtons();
    }

    /// <summary>更新批次加入/全選按鈕與已勾選數，避免使用者不知道會加入幾台。</summary>
    private void UpdateBatchButtons()
    {
        var hasRows = _rows.Count > 0;
        var selected = _rows.Count(r => r.IsChecked);
        BatchAddButton.Visibility = hasRows && !_streamsOnly ? Visibility.Visible : Visibility.Collapsed;
        SelectAllButton.Visibility = hasRows && !_streamsOnly ? Visibility.Visible : Visibility.Collapsed;
        // 忙碌中一律不可再次批次加入；也避免看起來可點但其實沒在跑。
        BatchAddButton.IsEnabled = !_busy && hasRows && selected > 0;
        SelectAllButton.Content = selected == _rows.Count && hasRows
            ? Localizer.T("Onvif.SelectNone")
            : Localizer.T("Onvif.SelectAll");
        SelectionCountText.Text = hasRows && !_streamsOnly
            ? string.Format(Localizer.T("Onvif.SelectedCount"), selected, _rows.Count)
            : string.Empty;
    }

    /// <summary>?�出 profile ?� RTSP 位址；已解出�?即用�?設?��?詢（失?�回空字串）�?</summary>
    private async Task<string> ResolveStreamUriAsync(OnvifProfile profile, CancellationToken token)
    {
        if (profile.StreamUri.Length > 0)
        {
            return profile.StreamUri;
        }

        if (_service is null)
        {
            return string.Empty;
        }

        try
        {
            var uri = await _service.GetStreamUriAsync(profile.Token);
            token.ThrowIfCancellationRequested();
            if (uri is null)
            {
                return string.Empty;
            }

            var index = _profiles.FindIndex(p => p.Token == profile.Token);
            if (index >= 0)
            {
                _profiles[index] = _profiles[index].WithStreamUri(uri);
            }

            return uri;
        }
        catch (OperationCanceledException)
        {
            return string.Empty;
        }
    }

    /// <summary>自 ONVIF XAddr 取出主機與埠；無法解析時回傳空字串與 0。</summary>
    private static (string Ip, int Port) ParseHostPort(string? xaddr)
    {
        if (string.IsNullOrWhiteSpace(xaddr) || !Uri.TryCreate(xaddr, UriKind.Absolute, out var uri))
        {
            return (string.Empty, 0);
        }

        var host = uri.Host;
        if (string.IsNullOrEmpty(host))
        {
            return (string.Empty, 0);
        }

        // uri.Port 對未知 scheme 會回 -1 或預設值，需保留 XAddr 明載的埠。
        var port = uri.IsDefaultPort || uri.Port <= 0 ? 80 : uri.Port;
        return (host, port);
    }

    private static string FormatCapabilitySummary(OnvifCapabilityDiagnostics diagnostics)
    {
        var parts = new List<string>(3);
        AppendSummary(parts, "PTZ", diagnostics.HasPtz, diagnostics.PtzProbeError);
        AppendSummary(parts, "IO", diagnostics.HasIo, diagnostics.IoProbeError);
        AppendSummary(parts, "Events", diagnostics.HasEvents, diagnostics.EventProbeError);
        return parts.Count == 0 ? string.Empty : " · " + string.Join(" · ", parts);
    }

    private static void AppendSummary(List<string> parts, string name, bool? supported, string? probeError)
    {
        if (!string.IsNullOrWhiteSpace(probeError))
        {
            parts.Add(string.Format(Localizer.T("Onvif.CapError"), name));
            return;
        }

        if (supported is true)
        {
            parts.Add(string.Format(Localizer.T("Onvif.CapYes"), name));
        }
        else if (supported is false)
        {
            parts.Add(string.Format(Localizer.T("Onvif.CapNo"), name));
        }
    }

    private static string FormatCapabilityDetails(OnvifCapabilityDiagnostics diagnostics)
    {
        var lines = new List<string>
        {
            Localizer.T("Onvif.CapabilitiesTitle"),
            string.Format(Localizer.T("Onvif.CapDeviceXAddr"), diagnostics.DeviceXAddr),
            string.Format(Localizer.T("Onvif.CapMediaXAddr"), FormatEndpoint(diagnostics.MediaXAddr)),
            string.Format(Localizer.T("Onvif.CapPtz"), FormatCapability(diagnostics.HasPtz, diagnostics.PtzXAddr, diagnostics.PtzProbeError)),
            string.Format(Localizer.T("Onvif.CapIo"), FormatCapability(diagnostics.HasIo, diagnostics.IoXAddr, diagnostics.IoProbeError)),
            string.Format(Localizer.T("Onvif.CapEvents"), FormatCapability(diagnostics.HasEvents, diagnostics.EventXAddr, diagnostics.EventProbeError)),
            string.Format(Localizer.T("Onvif.CapWsSecurity"), FormatValue(diagnostics.WsSecurityMode)),
            string.Format(Localizer.T("Onvif.CapHttpAuth"), FormatValue(diagnostics.HttpAuthScheme)),
        };

        if (diagnostics.ClockSkewResolved && diagnostics.ClockSkewSeconds is not null)
        {
            lines.Add(string.Format(Localizer.T("Onvif.CapClockSkew"), diagnostics.ClockSkewSeconds.Value.ToString("+0.#;-0.#;0", System.Globalization.CultureInfo.InvariantCulture)));
        }

        lines.Add(string.Format(Localizer.T("Onvif.CapSnapshot"), FormatSnapshotDetail(diagnostics)));

        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatCapability(bool? supported, string? xAddr, string? probeError)
    {
        if (!string.IsNullOrWhiteSpace(probeError))
        {
            return string.Format(Localizer.T("Onvif.CapProbeFailed"), probeError);
        }

        return supported switch
        {
            true => string.Format(Localizer.T("Onvif.CapSupported"), FormatEndpoint(xAddr)),
            false => Localizer.T("Onvif.CapNotDetected"),
            _ => Localizer.T("Onvif.CapNotProbed"),
        };
    }

    private static string FormatSnapshotDetail(OnvifCapabilityDiagnostics diagnostics)
    {
        if (!string.IsNullOrWhiteSpace(diagnostics.SnapshotProbeError))
        {
            return string.Format(Localizer.T("Onvif.CapProbeFailed"), diagnostics.SnapshotProbeError);
        }

        if (!string.IsNullOrWhiteSpace(diagnostics.SnapshotUri))
        {
            return diagnostics.SnapshotUri;
        }

        return string.IsNullOrWhiteSpace(diagnostics.SnapshotProfileToken)
            ? Localizer.T("Onvif.CapNotProbed")
            : Localizer.T("Onvif.CapSnapshotUnsupported");
    }

    private static string FormatEndpoint(string? xAddr)
        => string.IsNullOrWhiteSpace(xAddr) ? "-" : xAddr;

    private static string FormatValue(string? value)
        => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
    }

    private void OnWindowClosed(object sender, EventArgs e)
    {
        // 中斷可能仍在進行的探索／探測／呼叫，避免關閉視窗後留下孤兒 ffprobe 或懸掛連線。
        // 故意不 Dispose：取消中的 async 接續可能仍持有 token，Dispose 會讓 Register 拋
        // ObjectDisposedException。
        _cts?.Cancel();
        _cts = null;

        _service?.Dispose();
        _service = null;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        DiscoverButton.IsEnabled = !busy;
        CancelButton.IsEnabled = busy;
        ProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        // 操作期間鎖住輸入，避免改用不同帳密的同時還送著舊帳密的連線。
        AddressBox.IsEnabled = !busy;
        UserBox.IsEnabled = !busy;
        PasswordBox.IsEnabled = !busy;

        // 加入鈕的可用性由「有沒有可用的主碼流」決定（選設備時載入 profile）；忙碌時一律停用。
        AddButton.IsEnabled = !busy && (_mainProfile ?? OnvifProfileSelection.SelectMain(_profiles)) is not null;
        UpdateBatchButtons();
    }

    private void SetBusyHint(string text) => WizardHint.Text = text;

    private void SetProfiles(IReadOnlyList<OnvifProfile> profiles)
    {
        _profiles.Clear();
        _profiles.AddRange(profiles);
        _mainProfile = null;
        _subProfile = null;
    }

    private static string Describe(Exception exception) => exception switch
    {
        OnvifException onvif => onvif.Message,
        OperationCanceledException => Localizer.T("Onvif.Canceled"),
        _ => exception.Message,
    };

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
        }
    }
}
