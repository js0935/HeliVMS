using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using HeliVMS.App.Services;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 攝影機管理（devices 表）：ONVIF 探索、憑證與主／次碼流的維護。
///
/// <para>
/// 與「頻道管理」分離：攝影機是可重複使用的設備來源，頻道是監看／錄影的實際來源。
/// 加入攝影機後由 <see cref="ChannelManagerWindow"/> 挑選其碼流建立頻道。
/// 主／次碼流保存在 devices 表，監控中心（<see cref="MainWindow"/>）不顯示位址。
/// </para>
///
/// <para>
/// devices.ip 為 UNIQUE；重複加入同一 IP 會沿用既有記錄並就地修正憑證，不另建一筆，
/// 否則會出現兩台「同一台攝影機」而憑證不一致。
/// </para>
/// </summary>
public partial class CameraManagerWindow : Window
{
    /// <summary>裝置連線狀態；顏色與文字都由此推導，不依賴當地語系化的字串比對。</summary>
    private enum CameraStatus
    {
        Online,
        Connecting,
        Offline,
        NoChannel,
    }

    /// <summary>裝置樹節點種類（§7.4）：群組／分區、未分組、裝置、通道。</summary>
    private enum DeviceNodeKind
    {
        Group,
        Ungrouped,
        Device,
        Channel,
    }

    /// <summary>
    /// 裝置樹的節點身分。因為樹是以程式碼逐一建立 <see cref="TreeViewItem"/>（刻意不用
    /// <c>HierarchicalDataTemplate</c>），身分改放在 <c>Tag</c>：拖放與「移入群組」都靠它
    /// 判斷游標底下是哪一種節點、指向哪個群組／裝置，不需比對標籤文字。
    /// </summary>
    private sealed record DeviceNode(DeviceNodeKind Kind, long? GroupId, int? DeviceId);

    /// <summary>
    /// 清單一列。狀態欄會隨連線變化即時更新，故為可變類別並在 <see cref="Status"/> 變更時通知，
    /// 避免重建 <c>ItemsSource</c> 而清掉選取與正在編輯的欄位。
    /// </summary>
    /// <remarks>
    /// <see cref="StatusText"/> 與 <see cref="StatusBrush"/> 都是衍生值，狀態一變就一起通知，
    /// 讓清單的顏色跟著狀態換（綠＝已連線、橘＝連線中、紅＝離線）而不必在 XAML 比對翻譯字串。
    /// </remarks>
    private sealed class DeviceRow : INotifyPropertyChanged
    {
        private CameraStatus _status;
        private string? _pingText;
        private string _pingTip = string.Empty;
        private Brush _pingBrush = s_noChannelBrush;

        public DeviceRow(
            int id,
            string name,
            string host,
            int port,
            string ipPort,
            string vendor,
            string credentialLabel,
            string mainStreamUrl,
            int channelCount,
            CameraStatus status)
        {
            Id = id;
            Name = name;
            Host = host;
            Port = port;
            IpPort = ipPort;
            Vendor = vendor;
            CredentialLabel = credentialLabel;
            MainStreamUrl = mainStreamUrl;
            ChannelCount = channelCount;
            _status = status;
        }

        public int Id { get; }

        public string Name { get; }

        /// <summary>裝置設定裡的主機（純 IP／主機名），Ping 的目標。</summary>
        public string Host { get; }

        /// <summary>裝置設定裡的埠；位址字串自帶埠時以字串為準（見 <see cref="HostProbe.ParseEndpoint"/>）。</summary>
        public int Port { get; }

        public string IpPort { get; }

        public string Vendor { get; }

        public string CredentialLabel { get; }

        public string MainStreamUrl { get; }

        /// <summary>Number of channels bound to this device. Helps operators distinguish a device source from its recording/monitoring channels.</summary>
        public int ChannelCount { get; }

        /// <summary>手動 Ping 的結果；null 表示這台還沒 Ping 過（與「不通」是不同的事）。</summary>
        public string PingText => _pingText ?? Localizer.T("Camera.PingIdle");

        public string PingTip => _pingText is null ? Localizer.T("Camera.PingIdleTip") : _pingTip;

        public Brush PingBrush => _pingBrush;

        /// <summary>更新 Ping 結果欄；文字、顏色與工具提示一起通知，才不會出現綠字寫逾時。</summary>
        public void SetPing(string text, string tip, Brush brush)
        {
            _pingText = text;
            _pingTip = tip;
            _pingBrush = brush;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PingText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PingTip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PingBrush)));
        }

        public CameraStatus Status
        {
            get => _status;
            set
            {
                if (_status == value)
                {
                    return;
                }

                _status = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusBrush)));
            }
        }

        public string StatusText => Localizer.T(_status switch
        {
            CameraStatus.Online => "Camera.StatusOnline",
            CameraStatus.Connecting => "Camera.StatusConnecting",
            CameraStatus.NoChannel => "Camera.StatusNoChannel",
            _ => "Camera.StatusOffline",
        });

        public Brush StatusBrush => _status switch
        {
            CameraStatus.Online => s_onlineBrush,
            CameraStatus.Connecting => s_connectingBrush,
            CameraStatus.NoChannel => s_noChannelBrush,
            _ => s_offlineBrush,
        };

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static readonly Brush s_onlineBrush = MakeBrush(0x3F, 0xB9, 0x50);
    private static readonly Brush s_connectingBrush = MakeBrush(0xE8, 0xA3, 0x3D);
    private static readonly Brush s_offlineBrush = MakeBrush(0xE5, 0x53, 0x4B);
    private static readonly Brush s_noChannelBrush = MakeBrush(0x8A, 0x97, 0xA8);

    /// <summary>建立並凍結具名色的筆刷；凍結後可跨執行緒共用且不可被誤改。</summary>
    private static Brush MakeBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private const string s_deviceDragFormat = "HeliVMS.DeviceId";

    private readonly SqliteStore _store;
    private readonly DeviceRepository _devices;
    private readonly ChannelRepository _channels;
    private readonly DeviceGroupRepository _deviceGroups;
    private readonly ChannelManager? _manager;
    private readonly Action? _channelsChanged;
    private readonly DispatcherTimer _statusTimer;
    private int? _deviceEditId;
    private bool _deviceDeleteArm;
    private long? _selectedDeviceGroupId;
    private bool _deviceGroupTargetChosen;
    private bool _deviceGroupDeleteArm;
    private Point _deviceTreeDragStart;
    private TreeViewItem? _deviceTreeDragNode;
    private bool _pinging;

    public CameraManagerWindow(SqliteStore store, ChannelManager? manager = null, Action? channelsChanged = null)
    {
        _store = store;
        _devices = new DeviceRepository(store, new AuditLogRepository(store));
        _channels = new ChannelRepository(store);
        _deviceGroups = new DeviceGroupRepository(store, new AuditLogRepository(store));
        _manager = manager;
        // 刪除設備會 CASCADE 刪掉其頻道，故刪除後同樣要請主視窗重載監看區。
        _channelsChanged = channelsChanged;

        InitializeComponent();
        ApplyI18n();
        ReloadDevices();
        ReloadDeviceTree();

        // 狀態取自 <see cref="ChannelManager"/> 的工作階段（監控中心連線後才有），
        // 以 2 秒輪詢更新；連線／斷線不會經過本視窗的任何事件。
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => RefreshStatuses();
        _statusTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _statusTimer.Stop();
        base.OnClosed(e);
    }

    private void ApplyI18n()
    {
        Title = Localizer.T("Camera.Title");
        CameraHeader.Text = Localizer.T("Camera.Header");
        CameraDesc.Text = Localizer.T("Camera.Desc");
        OnvifWizardButton.Content = Localizer.T("Camera.OnvifWizard");
        OnvifWizardButton.ToolTip = Localizer.T("Camera.OnvifWizardTip");
        RefreshDevicesButton.Content = Localizer.T("Camera.Refresh");
        RefreshDevicesButton.ToolTip = Localizer.T("Camera.RefreshTip");
        CameraFilterLabel.Text = Localizer.T("Camera.FilterLabel");
        CameraFilterBox.ToolTip = Localizer.T("Camera.FilterTip");
        CameraColName.Header = Localizer.T("Camera.ColName");
        CameraColAddress.Header = Localizer.T("Camera.ColAddress");
        CameraColVendor.Header = Localizer.T("Camera.ColVendor");
        CameraColCredential.Header = Localizer.T("Camera.ColCredential");
        CameraColChannels.Header = Localizer.T("Camera.ColChannels");
        CameraColMainStream.Header = Localizer.T("Camera.ColMainStream");
        CameraColStatus.Header = Localizer.T("Camera.ColStatus");
        CameraColPing.Header = Localizer.T("Camera.ColPing");
        CameraSettingsHeader.Text = Localizer.T("Camera.SettingsHeader");
        DeviceHintText.Text = Localizer.T("Camera.DeviceHint");
        CameraNameLabel.Text = Localizer.T("Camera.NameLabel");
        DeviceNameBox.ToolTip = Localizer.T("Camera.NameTip");
        CameraPortLabel.Text = Localizer.T("Camera.Port");
        DevicePortBox.ToolTip = Localizer.T("Camera.PortTip");
        CameraUsernameLabel.Text = Localizer.T("Camera.UsernameLabel");
        DeviceUsernameBox.ToolTip = Localizer.T("Camera.UsernameTip");
        CameraPasswordLabel.Text = Localizer.T("Camera.PasswordLabel");
        DevicePasswordBox.ToolTip = Localizer.T("Camera.PasswordTip");
        CameraMainLabel.Text = Localizer.T("Camera.MainLabel");
        DeviceMainUrlBox.ToolTip = Localizer.T("Camera.MainTip");
        CameraSubLabel.Text = Localizer.T("Camera.SubLabel");
        DeviceSubUrlBox.ToolTip = Localizer.T("Camera.SubTip");
        SaveDeviceButton.Content = Localizer.T("Camera.Save");
        SaveDeviceButton.ToolTip = Localizer.T("Camera.SaveTip");
        DeleteDeviceButton.Content = Localizer.T("Camera.Delete");
        DeleteDeviceButton.ToolTip = Localizer.T("Camera.DeleteTip");
        PingDeviceButton.Content = Localizer.T("Camera.Ping");
        PingDeviceButton.ToolTip = Localizer.T("Camera.PingTip");
        OpenWebButton.Content = Localizer.T("Camera.OpenWeb");
        OpenWebButton.ToolTip = Localizer.T("Camera.OpenWebTip");
        // 狀態列講的是「下一步該做什麼」，不是欄位佔位字元（那是「—」）。
        PingStatusText.Text = Localizer.T("Camera.PingIdleTip");
        OpenDeviceToolsButton.Content = Localizer.T("Camera.DeviceTools");
        OpenDeviceToolsButton.ToolTip = Localizer.T("Camera.DeviceToolsTip");
        BatchFirmwareButton.Content = Localizer.T("Camera.BatchFirmware");
        OpenChannelManagerButton.Content = Localizer.T("Camera.OpenChannels");
        OpenChannelManagerButton.ToolTip = Localizer.T("Camera.OpenChannelsTip");
        CopyRtspButton.Content = Localizer.T("Camera.CopyRtsp");
        CopyRtspButton.ToolTip = Localizer.T("Camera.CopyRtspTip");
        BatchFirmwareButton.ToolTip = Localizer.T("Camera.BatchFirmwareTip");
        DeviceGroupHeader.Text = Localizer.T("Camera.GroupHeader");
        DeviceGroupDesc.Text = Localizer.T("Camera.GroupDesc");
        DeviceGroupNameLabel.Text = Localizer.T("Camera.GroupNameLabel");
        DeviceGroupNameBox.ToolTip = Localizer.T("Camera.GroupNameTip");
        AddDeviceGroupButton.Content = Localizer.T("Camera.GroupAdd");
        AddDeviceGroupButton.ToolTip = Localizer.T("Camera.GroupAddTip");
        RenameDeviceGroupButton.Content = Localizer.T("Camera.GroupRename");
        RenameDeviceGroupButton.ToolTip = Localizer.T("Camera.GroupRenameTip");
        DeleteDeviceGroupButton.Content = Localizer.T("Camera.GroupDelete");
        DeleteDeviceGroupButton.ToolTip = Localizer.T("Camera.GroupDeleteTip");
        AssignDeviceToGroupButton.Content = Localizer.T("Camera.GroupAssign");
        AssignDeviceToGroupButton.ToolTip = Localizer.T("Camera.GroupAssignTip");
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnRefreshDevicesClicked(object sender, RoutedEventArgs e) => ReloadDevices();

    /// <summary>
    /// 對「清單中被選取的那一台攝影機」的 IP 發送 Ping（ICMP，無回應再試其連接埠的 TCP）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只 Ping 選取的那一台而不是整個清單：這是操作員回報「這台連不上」時的查證動作，
    /// 一次按鍵就該給出一個明確答案（通／不通／幾毫秒），而不是一片同時變色的表格。
    /// </para>
    /// <para>
    /// 結果同時寫進狀態列與清單的 Ping 欄。狀態列會被 2 秒一次的狀態輪詢重畫覆蓋，
    /// 所以不能只靠它——真正留存的是 Ping 欄；狀態列只是把完整句子（含 TCP 埠與毫秒）
    /// 講清楚，方便直接複製進工單。
    /// </para>
    /// <para>
    /// 探測本身是非封鎖的：2 秒逾時的 ICMP 加上退路的 TCP 最多等 4 秒，跑在 UI 執行緒上
    /// 會讓整個視窗在這段時間內沒有回應。
    /// </para>
    /// </remarks>
    private async void OnPingDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (_pinging)
        {
            return;
        }

        if (DeviceList.SelectedItem is not DeviceRow row)
        {
            PingStatusText.Text = Localizer.T("Camera.PingSelectFirst");
            return;
        }

        _pinging = true;
        PingDeviceButton.IsEnabled = false;
        PingStatusText.Text = string.Format(Localizer.T("Camera.PingRunning"), row.Host);

        try
        {
            var result = await HostProbe.ProbeAsync(row.Host, row.Port, TimeSpan.FromSeconds(2));

            switch (result.Outcome)
            {
                case HostProbeOutcome.Reached when result.ViaTcp:
                    PingStatusText.Text = string.Format(
                        Localizer.T("Camera.PingReplyTcp"), row.Host, row.Port, result.LatencyMs);
                    row.SetPing(
                        $"{result.LatencyMs} ms",
                        string.Format(Localizer.T("Camera.PingReplyTcpTip"), row.Port),
                        s_onlineBrush);
                    break;

                case HostProbeOutcome.Reached:
                    PingStatusText.Text = string.Format(
                        Localizer.T("Camera.PingReply"), row.Host, result.LatencyMs);
                    row.SetPing(
                        $"{result.LatencyMs} ms",
                        Localizer.T("Camera.PingReplyTip"),
                        s_onlineBrush);
                    break;

                case HostProbeOutcome.InvalidAddress:
                    PingStatusText.Text = string.Format(Localizer.T("Camera.PingInvalid"), row.IpPort);
                    row.SetPing(
                        Localizer.T("Camera.PingBadAddress"),
                        Localizer.T("Camera.PingInvalidTip"),
                        s_offlineBrush);
                    break;

                default:
                    PingStatusText.Text = string.Format(
                        Localizer.T("Camera.PingFailed"), row.Host, row.Port);
                    row.SetPing(
                        Localizer.T("Camera.PingTimeout"),
                        string.Format(Localizer.T("Camera.PingFailedTip"), row.Port),
                        s_offlineBrush);
                    break;
            }
        }
        catch (Exception ex)
        {
            // 探測本身已吞掉網路例外；這裡只可能剩下「UI 欄位不見了」之類的意外，
            // 但仍要讓操作員看到，而不是按了沒反應。
            PingStatusText.Text = ex.Message;
        }
        finally
        {
            _pinging = false;
            PingDeviceButton.IsEnabled = true;
        }
    }

    /// <summary>
    /// 用預設瀏覽器開啟選取攝影機的網頁介面（Web UI）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 位址由 <see cref="CameraWebUrl"/> 組：<c>devices.port</c> 是 ONVIF 服務埠，直接拿它開
    /// 瀏覽器會停在 SOAP 錯誤頁，所以只有設定值本身是網頁埠時才採用（理由見該類別）。
    /// 憑證<b>不</b>寫進網址——那會留在瀏覽器歷史與截圖裡。
    /// </para>
    /// <para>
    /// 唯讀操作，任何角色都能用（與 Ping 相同）。開不起來時要把「哪個位址、為什麼」寫在
    /// 提示列：沒有預設瀏覽器或被群組原則封鎖的機器上，靜默無反應與按鈕壞掉無法區分。
    /// </para>
    /// </remarks>
    private void OnOpenWebClicked(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceRow row)
        {
            DeviceHintText.Text = Localizer.T("Camera.SelectFirst");
            return;
        }

        var url = CameraWebUrl.Build(row.Host, row.Port);
        if (url is null)
        {
            DeviceHintText.Text = string.Format(Localizer.T("Camera.OpenWebBadAddress"), row.IpPort);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            DeviceHintText.Text = string.Format(Localizer.T("Camera.OpenWebOpened"), url);
        }
        catch (Exception ex)
        {
            // 沒有預設瀏覽器（精簡安裝、群組原則封鎖）時 ShellExecute 會拋；照實回報。
            DeviceHintText.Text = string.Format(Localizer.T("Camera.OpenWebFailed"), url, ex.Message);
        }
    }

    private List<DeviceRow> _deviceRows = [];

    private void ReloadDevices(int? reselect = null)
    {
        var channelCounts = _channels.List()
            .Where(c => c.DeviceId.HasValue)
            .GroupBy(c => c.DeviceId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        _deviceRows = _devices.List()
            .Select(d =>
            {
                var cred = _devices.GetRtspCredentials(d.Id);
                var label = string.IsNullOrWhiteSpace(cred.Username)
                    ? Localizer.T("Camera.NoCred")
                    : cred.Username + (string.IsNullOrEmpty(cred.Password)
                        ? Localizer.T("Camera.NoPasswordSuffix")
                        : Localizer.T("Camera.HasPasswordSuffix"));
                return new DeviceRow(
                    d.Id, d.Name, d.Ip, d.Port, $"{d.Ip}:{d.Port}", d.Vendor, label,
                    d.MainStreamUrl ?? string.Empty,
                    channelCounts.GetValueOrDefault(d.Id, 0),
                    ComputeStatus(d.Id));
            })
            .ToList();

        ApplyDeviceFilter(reselect);

        // 清空編輯狀態：否則清單重載後欄位仍顯示上一台的資料，儲存時會改錯台。
        _deviceEditId = null;
        _deviceDeleteArm = false;
        DeleteDeviceButton.Content = Localizer.T("Camera.Delete");
        DeviceNameBox.Text = string.Empty;
        DeviceIpBox.Text = string.Empty;
        DevicePortBox.Text = "80";
        DeviceUsernameBox.Text = string.Empty;
        DevicePasswordBox.Password = string.Empty;
        DeviceMainUrlBox.Text = string.Empty;
        DeviceSubUrlBox.Text = string.Empty;
        DeviceHintText.Text = Localizer.T("Camera.DeviceHint");

        // 清單重建＝資料重讀；上一次的 Ping 結果是舊位址的，留著會誤導。
        if (PingStatusText is not null)
        {
            PingStatusText.Text = Localizer.T("Camera.PingIdleTip");
        }
    }

    private void OnCameraFilterChanged(object sender, TextChangedEventArgs e) => ApplyDeviceFilter();

    private void ApplyDeviceFilter(int? reselect = null)
    {
        var filter = CameraFilterBox?.Text?.Trim();
        IEnumerable<DeviceRow> rows = _deviceRows;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            rows = rows.Where(r =>
                r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.IpPort.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.Vendor.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.CredentialLabel.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.MainStreamUrl.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = rows.ToList();
        var selectedId = reselect ?? (DeviceList.SelectedItem as DeviceRow)?.Id;
        DeviceList.ItemsSource = filtered;
        if (selectedId is int id)
        {
            var match = filtered.FirstOrDefault(r => r.Id == id);
            if (match is not null)
                DeviceList.SelectedItem = match;
        }

        if (CameraFilterCountText is not null)
        {
            CameraFilterCountText.Text = string.IsNullOrWhiteSpace(filter)
                ? string.Empty
                : string.Format(Localizer.T("Camera.FilterCount"), filtered.Count, _deviceRows.Count);
        }
    }

    /// <summary>
    /// 依裝置綁定的頻道工作階段推導連線狀態：任一頻道串流中＝已連線；
    /// 否則任一頻道連線／重連中＝連線中；否則＝離線；未綁定頻道＝未設定頻道。
    /// </summary>
    /// <remarks>
    /// 攝影機（devices）本身沒有連線，真正拉流的是它底下的頻道；監控中心開機自動連線全部
    /// 頻道後，這裡才會有工作階段可查。未開啟監控或無 <see cref="ChannelManager"/> 時視為離線。
    /// 回傳列舉而非翻譯字串，才能讓顏色與文字各自衍生、不隨語系改變。
    /// </remarks>
    private CameraStatus ComputeStatus(int deviceId)
    {
        var channelIds = _channels.List()
            .Where(c => c.DeviceId == deviceId)
            .Select(c => c.Id)
            .ToList();

        if (channelIds.Count == 0)
        {
            return CameraStatus.NoChannel;
        }

        if (_manager is null)
        {
            return CameraStatus.Offline;
        }

        var states = channelIds
            .Select(id => _manager.ChannelSessionFor(id))
            .Where(s => s is { IsMonitoring: true })
            .Select(s => s!.Client.State)
            .ToList();

        if (states.Contains(RtspState.Streaming))
        {
            return CameraStatus.Online;
        }

        return states.Any(s => s is RtspState.Connecting or RtspState.Reconnecting)
            ? CameraStatus.Connecting
            : CameraStatus.Offline;
    }

    /// <summary>就地更新每列狀態；不重建 <c>ItemsSource</c>，保留選取與編輯中的欄位。</summary>
    private void RefreshStatuses()
    {
        if (DeviceList.ItemsSource is not IEnumerable<DeviceRow> rows)
        {
            return;
        }

        foreach (var row in rows)
        {
            row.Status = ComputeStatus(row.Id);
        }
    }

    private void OnDeviceSelected(object sender, SelectionChangedEventArgs e)
    {
        _deviceDeleteArm = false;
        DeleteDeviceButton.Content = Localizer.T("Camera.Delete");

        if (DeviceList.SelectedItem is not DeviceRow row)
        {
            _deviceEditId = null;
            return;
        }

        var device = _devices.Get(row.Id);
        if (device is null)
        {
            _deviceEditId = null;
            return;
        }

        _deviceEditId = device.Id;
        DeviceNameBox.Text = device.Name;
        DeviceIpBox.Text = device.Ip;
        DevicePortBox.Text = device.Port.ToString();
        DeviceUsernameBox.Text = device.Username ?? string.Empty;
        DevicePasswordBox.Password = string.Empty;
        DeviceMainUrlBox.Text = device.MainStreamUrl ?? string.Empty;
        DeviceSubUrlBox.Text = device.SubStreamUrl ?? string.Empty;
        DeviceHintText.Text = string.Format(Localizer.T("Camera.Editing"), device.Name, device.Id);
    }

    private void OnSaveDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceHintText.Text = Localizer.T("Camera.AdminOnly");
            return;
        }

        var name = DeviceNameBox.Text.Trim();
        var ip = DeviceIpBox.Text.Trim();
        if (name.Length == 0 || ip.Length == 0)
        {
            DeviceHintText.Text = Localizer.T("Camera.NameIpRequired");
            return;
        }

        var portText = DevicePortBox.Text.Trim();
        var port = 80;
        if (portText.Length > 0
            && (!int.TryParse(portText, out port) || port <= 0 || port > 65535))
        {
            DeviceHintText.Text = Localizer.T("Camera.PortRange");
            return;
        }

        var main = DeviceMainUrlBox.Text.Trim();
        var sub = DeviceSubUrlBox.Text.Trim();
        var username = DeviceUsernameBox.Text.Trim();
        var password = DevicePasswordBox.Password;
        var actor = SessionContext.CurrentUser?.Username ?? "system";

        try
        {
            int id;
            if (_deviceEditId is int editId && _devices.Get(editId) is { } current)
            {
                _devices.Update(editId, name, ip, port, current.Vendor, current.Enabled, actor);

                // 與 API「僅覆寫有提供的欄位」一致：留空的欄位保留既有值，避免手誤清空憑證。
                if (username.Length > 0 || password.Length > 0)
                {
                    var existing = _devices.GetRtspCredentials(editId);
                    _devices.SetRtspCredentials(
                        editId,
                        username.Length > 0 ? username : existing.Username,
                        password.Length > 0 ? password : existing.Password,
                        actor);
                }

                _devices.SetStreamUrls(editId, main, sub, actor);
                id = editId;
            }
            else
            {
                id = _devices.Add(name, ip, port, username, password, "manual", actor, main, sub);
            }

            ReloadDevices(id);
            DeviceHintText.Text = string.Format(Localizer.T("Camera.Saved"), name, id);
        }
        catch (Exception ex)
        {
            DeviceHintText.Text = string.Format(Localizer.T("Camera.SaveFailed"), ex.Message);
        }
    }

    private void OnDeleteDeviceClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceHintText.Text = Localizer.T("Camera.AdminOnly");
            return;
        }

        if (_deviceEditId is not int id || DeviceList.SelectedItem is not DeviceRow row)
        {
            DeviceHintText.Text = Localizer.T("Camera.SelectFirst");
            return;
        }

        if (!_deviceDeleteArm)
        {
            _deviceDeleteArm = true;
            DeleteDeviceButton.Content = Localizer.T("Camera.ConfirmDelete");
            DeviceHintText.Text =
                string.Format(Localizer.T("Camera.DeleteConfirm"), row.Name, id);
            return;
        }

        try
        {
            _devices.Delete(id, SessionContext.CurrentUser?.Username ?? "system");
            _deviceDeleteArm = false;
            DeleteDeviceButton.Content = Localizer.T("Camera.Delete");
            ReloadDevices();
            DeviceHintText.Text = string.Format(Localizer.T("Camera.Deleted"), row.Name, id);
            // 該設備底下的頻道可能已被 CASCADE 刪除；通知主視窗重載，否則監看區會殘留其畫面。
            _channelsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            DeviceHintText.Text = string.Format(Localizer.T("Camera.DeleteFailed"), ex.Message);
        }
    }

    /// <summary>
    /// 開啟選取攝影機的「設備工具」（§7.4）：診斷、音視測試、遠端重啟與韌體升級。
    /// 唯讀操作任何角色皆可用，破壞性操作由工具視窗自行再做管理員把關。
    /// </summary>
        /// <summary>Open channel manager for creating/binding channels to this device.</summary>
    private void OnOpenChannelManagerClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceHintText.Text = Localizer.T("Camera.AdminOnly");
            return;
        }

        var win = new ChannelManagerWindow(_store, _channelsChanged, _deviceEditId)
        {
            Owner = this,
        };
        win.ShowDialog();
        ReloadDevices(_deviceEditId);
    }

    private void OnCopyRtspClicked(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceRow row)
        {
            DeviceHintText.Text = Localizer.T("Camera.SelectFirst");
            return;
        }

        var main = (DeviceMainUrlBox.Text ?? string.Empty).Trim();
        var sub = (DeviceSubUrlBox.Text ?? string.Empty).Trim();
        if (main.Length == 0 && sub.Length == 0)
        {
            main = (row.MainStreamUrl ?? string.Empty).Trim();
        }

        if (main.Length == 0 && sub.Length == 0)
        {
            DeviceHintText.Text = Localizer.T("Camera.CopyRtspEmpty");
            return;
        }

        var text = main.Length > 0 && sub.Length > 0
            ? $"main={main}{Environment.NewLine}sub={sub}"
            : main.Length > 0 ? main : sub;
        try
        {
            Clipboard.SetText(text);
            DeviceHintText.Text = Localizer.T("Camera.CopyRtspDone");
        }
        catch (Exception ex)
        {
            DeviceHintText.Text = string.Format(Localizer.T("Camera.CopyRtspFailed"), ex.Message);
        }
    }

    private void OnOpenDeviceToolsClicked(object sender, RoutedEventArgs e)
    {
        if (DeviceList.SelectedItem is not DeviceRow row)
        {
            DeviceHintText.Text = Localizer.T("Camera.SelectFirst");
            return;
        }

        new DeviceToolsWindow(_store, row.Id) { Owner = this }.Show();
    }

    /// <summary>
    /// 開啟「批次韌體升級」（§7.4）。不需先選取攝影機——批次視窗本身負責挑選；
    /// 檢查版本是唯讀的任何角色可用，真正的推送升級由批次視窗再做管理員把關。
    /// </summary>
    private void OnBatchFirmwareClicked(object sender, RoutedEventArgs e)
    {
        new FirmwareUpgradeWindow(_store) { Owner = this }.Show();
    }

    /// <summary>ONVIF 探索：只加入攝影機（含主／次碼流），不建立頻道。</summary>
    private void OnOnvifWizardClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceHintText.Text = Localizer.T("Camera.AdminOnly");
            return;
        }

        // 精靈需要共用設定：記住上次的搜尋位址，並把已在系統裡的攝影機標成「已加入」。
        var wizard = new OnvifWizardWindow(
            streamsOnly: false,
            address: null,
            username: null,
            password: null,
            store: _store)
        {
            Owner = this,
        };

        if (wizard.ShowDialog() != true || wizard.Candidates.Count == 0)
        {
            return;
        }

        // 一台與十台走同一條路：批次搜尋的價值就在「一次把十幾台加進來」，
        // 單台失敗（連不上、帳密不符）只記在清單裡，不中斷其餘設備。
        var added = 0;
        var failures = new List<string>();
        var lastId = 0;
        foreach (var candidate in wizard.Candidates)
        {
            try
            {
                var name = NextDeviceName(candidate.SuggestedName);
                var id = ChannelEnrollment.EnrollDevice(
                    _store,
                    name,
                    candidate.DeviceIp,
                    candidate.DevicePort,
                    candidate.Username,
                    candidate.Password,
                    candidate.MainStreamUrl,
                    candidate.SubStreamUrl);

                if (id == 0)
                {
                    failures.Add($"{name}：{Localizer.T("Camera.EnrollMissing")}");
                    continue;
                }

                added++;
                lastId = id;
                DeviceHintText.Text = string.Format(Localizer.T("Camera.Enrolled"), name, id);
            }
            catch (Exception ex)
            {
                failures.Add($"{candidate.SuggestedName}：{ex.Message}");
            }
        }

        if (added > 0)
        {
            ReloadDevices(lastId);
        }

        DeviceHintText.Text = failures.Count == 0
            ? string.Format(Localizer.T("Camera.EnrolledBatch"), added)
            : string.Format(Localizer.T("Camera.EnrolledBatchPartial"), added, failures.Count, string.Join("；", failures));
    }

    /// <summary>
    /// 為一台新加入的攝影機取名：優先沿用設備自報的名稱，撞名或沒名稱時退回預設序號名。
    /// </summary>
    /// <remarks>每次重讀裝置清單：批次加入是逐台寫入的，後一台要看得到前一台佔用的名稱。</remarks>
    private string NextDeviceName(string suggested)
    {
        var existing = _devices.List().Select(d => d.Name).ToList();
        var name = suggested.Trim();
        if (name.Length > 0 && !existing.Contains(name, StringComparer.Ordinal))
        {
            return name;
        }

        return ChannelNaming.NextDefault(existing, Localizer.T("Camera.DefaultName"));
    }

    /// <summary>
    /// 重建裝置樹（群組 → 裝置 → 通道，未分組置於最後）。刻意以程式碼逐一建立
    /// <see cref="TreeViewItem"/> 而非 <c>HierarchicalDataTemplate</c>：節點數不多，換來拖放時
    /// 能直接從 <c>Tag</c> 取得節點身分，且不必為群組／裝置／通道三種列各寫一套樣板與繫結。
    /// </summary>
    private void ReloadDeviceTree(long? selectGroupId = null)
    {
        var groups = _deviceGroups.List();
        var devices = _devices.List();
        var channels = _channels.List();

        var groupItems = groups.ToDictionary(
            g => g.Id,
            g => new TreeViewItem
            {
                Header = g.Name,
                Tag = new DeviceNode(DeviceNodeKind.Group, g.Id, null),
                IsExpanded = true,
            });

        TreeViewItem BuildDeviceNode(DeviceRecord d)
        {
            var node = new TreeViewItem
            {
                Header = d.Name,
                Tag = new DeviceNode(DeviceNodeKind.Device, d.GroupId, d.Id),
            };

            foreach (var c in channels.Where(c => c.DeviceId == d.Id))
            {
                node.Items.Add(new TreeViewItem
                {
                    Header = c.Name,
                    Tag = new DeviceNode(DeviceNodeKind.Channel, d.GroupId, d.Id),
                });
            }

            return node;
        }

        var ungroupedDevices = new List<TreeViewItem>();
        foreach (var d in devices)
        {
            var node = BuildDeviceNode(d);
            if (d.GroupId is long groupId && groupItems.TryGetValue(groupId, out var parent))
            {
                parent.Items.Add(node);
            }
            else
            {
                ungroupedDevices.Add(node);
            }
        }

        // 群組是含 ParentId 的扁平清單：先建立所有節點，再依 ParentId 掛到父群組之下。
        foreach (var g in groups)
        {
            if (g.ParentId is long parentId && groupItems.TryGetValue(parentId, out var parent))
            {
                parent.Items.Add(groupItems[g.Id]);
            }
        }

        DeviceTree.Items.Clear();

        foreach (var g in groups.Where(g => g.ParentId is null))
        {
            DeviceTree.Items.Add(groupItems[g.Id]);
        }

        // 「未分組」永遠墊底，也是拖曳把裝置移出群組的放置目標。
        var ungroupedItem = new TreeViewItem
        {
            Header = Localizer.T("Camera.GroupUngrouped"),
            Tag = new DeviceNode(DeviceNodeKind.Ungrouped, null, null),
            IsExpanded = true,
        };

        foreach (var node in ungroupedDevices)
        {
            ungroupedItem.Items.Add(node);
        }

        DeviceTree.Items.Add(ungroupedItem);

        if (selectGroupId is long id && groupItems.TryGetValue(id, out var target))
        {
            target.IsSelected = true;
        }
    }

    private void OnDeviceTreeNodeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        _deviceGroupDeleteArm = false;
        DeleteDeviceGroupButton.Content = Localizer.T("Camera.GroupDelete");

        if (DeviceTree.SelectedItem is not TreeViewItem item || item.Tag is not DeviceNode node)
        {
            _selectedDeviceGroupId = null;
            _deviceGroupTargetChosen = false;
            return;
        }

        _selectedDeviceGroupId = node.Kind == DeviceNodeKind.Group ? node.GroupId : null;
        // 「未分組」也是合法目標（代表移出群組），故用旗標區分「沒選」與「選了未分組」。
        _deviceGroupTargetChosen = node.Kind is DeviceNodeKind.Group or DeviceNodeKind.Ungrouped;

        if (node.Kind == DeviceNodeKind.Group && node.GroupId is long groupId)
        {
            DeviceGroupNameBox.Text = _deviceGroups.Get(groupId)?.Name ?? string.Empty;
        }

        // 在樹上點裝置時同步選取清單中的同一列，讓下方編輯表單跟著切換。
        if (node.Kind == DeviceNodeKind.Device && node.DeviceId is int deviceId
            && DeviceList.ItemsSource is IEnumerable<DeviceRow> rows)
        {
            var match = rows.FirstOrDefault(r => r.Id == deviceId);
            if (match is not null)
            {
                DeviceList.SelectedItem = match;
            }
        }
    }

    private void OnAddDeviceGroupClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupAdminOnly");
            return;
        }

        var name = DeviceGroupNameBox.Text.Trim();
        if (name.Length == 0)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupNameRequired");
            return;
        }

        try
        {
            var id = _deviceGroups.Create(name, null, Actor());
            DeviceGroupNameBox.Text = string.Empty;
            ReloadDeviceTree(id);
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupCreated"), name);
        }
        catch (Exception ex)
        {
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupFailed"), ex.Message);
        }
    }

    private void OnRenameDeviceGroupClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupAdminOnly");
            return;
        }

        if (_selectedDeviceGroupId is not long id)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupSelectGroup");
            return;
        }

        var name = DeviceGroupNameBox.Text.Trim();
        if (name.Length == 0)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupNameRequired");
            return;
        }

        try
        {
            _deviceGroups.Rename(id, name, Actor());
            ReloadDeviceTree(id);
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupRenamed"), name);
        }
        catch (Exception ex)
        {
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupFailed"), ex.Message);
        }
    }

    private void OnDeleteDeviceGroupClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupAdminOnly");
            return;
        }

        if (_selectedDeviceGroupId is not long id)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupSelectGroup");
            return;
        }

        var name = _deviceGroups.Get(id)?.Name ?? $"#{id}";

        // 兩段式刪除：第一次只改按鈕文字與提示，第二次才真的刪，避免誤觸。
        if (!_deviceGroupDeleteArm)
        {
            _deviceGroupDeleteArm = true;
            DeleteDeviceGroupButton.Content = Localizer.T("Camera.GroupConfirmDelete");
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupDeleteConfirm"), name);
            return;
        }

        try
        {
            _deviceGroups.Delete(id, Actor());
            _deviceGroupDeleteArm = false;
            DeleteDeviceGroupButton.Content = Localizer.T("Camera.GroupDelete");
            _selectedDeviceGroupId = null;
            _deviceGroupTargetChosen = false;
            ReloadDeviceTree();
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupDeleted"), name);
        }
        catch (Exception ex)
        {
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupFailed"), ex.Message);
        }
    }

    private void OnAssignDeviceToGroupClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupAdminOnly");
            return;
        }

        if (DeviceList.SelectedItem is not DeviceRow row)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupSelectDevice");
            return;
        }

        if (!_deviceGroupTargetChosen)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupSelectGroup");
            return;
        }

        AssignDeviceToGroup(row, _selectedDeviceGroupId);
    }

    /// <summary>把裝置指派到群組（<paramref name="groupId"/> 為 null＝移出到未分組）並同步兩份清單。</summary>
    private void AssignDeviceToGroup(DeviceRow row, long? groupId)
    {
        try
        {
            _deviceGroups.AssignDevice(row.Id, groupId, Actor());
            ReloadDeviceTree(groupId);
            // 重載清單讓列的 GroupId 與選取狀態跟上，否則接著再指派會用到舊狀態。
            ReloadDevices(row.Id);
            DeviceGroupHintText.Text = groupId is null
                ? string.Format(Localizer.T("Camera.GroupMovedUngrouped"), row.Name)
                : string.Format(Localizer.T("Camera.GroupAssigned"), row.Name);
        }
        catch (Exception ex)
        {
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupFailed"), ex.Message);
        }
    }

    private void OnDeviceTreeMouseDown(object sender, MouseButtonEventArgs e)
    {
        _deviceTreeDragStart = e.GetPosition(null);
        _deviceTreeDragNode = FindAncestorItem(e.OriginalSource as DependencyObject);
    }

    private void OnDeviceTreeMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed
            || _deviceTreeDragNode?.Tag is not DeviceNode { Kind: DeviceNodeKind.Device, DeviceId: int deviceId })
        {
            return;
        }

        // 未超過系統拖曳門檻前不啟動拖放，否則單純點選裝置也會被當成拖曳。
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _deviceTreeDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(pos.Y - _deviceTreeDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (!SessionContext.IsAdmin)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupAdminOnly");
            return;
        }

        DragDrop.DoDragDrop(
            _deviceTreeDragNode, new DataObject(s_deviceDragFormat, deviceId), DragDropEffects.Move);
        _deviceTreeDragNode = null;
    }

    private void OnDeviceTreeDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryGroupTarget(e, out _) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDeviceTreeDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(s_deviceDragFormat) is not int deviceId)
        {
            return;
        }

        if (!SessionContext.IsAdmin)
        {
            DeviceGroupHintText.Text = Localizer.T("Camera.GroupAdminOnly");
            return;
        }

        if (!TryGroupTarget(e, out var groupId))
        {
            return;
        }

        var row = (DeviceList.ItemsSource as IEnumerable<DeviceRow>)?.FirstOrDefault(r => r.Id == deviceId);
        if (row is not null)
        {
            AssignDeviceToGroup(row, groupId);
            return;
        }

        // 清單尚未載入該裝置（理論上不會）：直接套用並重建樹，至少不讓拖放無聲失敗。
        try
        {
            _deviceGroups.AssignDevice(deviceId, groupId, Actor());
        }
        catch (Exception ex)
        {
            DeviceGroupHintText.Text = string.Format(Localizer.T("Camera.GroupFailed"), ex.Message);
            return;
        }

        ReloadDeviceTree(groupId);
    }

    /// <summary>
    /// 解析拖放游標底下的節點是否為可放置的目標。回傳 true 代表是群組或「未分組」；
    /// <paramref name="groupId"/> 為 null 即「未分組」（把裝置移出群組）。
    /// </summary>
    private bool TryGroupTarget(DragEventArgs e, out long? groupId)
    {
        groupId = null;
        if (FindAncestorItem(e.OriginalSource as DependencyObject)?.Tag is not DeviceNode node)
        {
            return false;
        }

        switch (node.Kind)
        {
            case DeviceNodeKind.Group:
                groupId = node.GroupId;
                return true;
            case DeviceNodeKind.Ungrouped:
                return true;
            default:
                return false;
        }
    }

    /// <summary>由視覺樹往上找最近的 <see cref="TreeViewItem"/>；找不到（例如點在空白處）回傳 null。</summary>
    private static TreeViewItem? FindAncestorItem(DependencyObject? source)
    {
        var current = source;
        while (current is not null and not TreeViewItem)
        {
            current = VisualTreeHelper.GetParent(current);
        }

        return current as TreeViewItem;
    }

    private static string Actor() => SessionContext.CurrentUser?.Username ?? "system";

    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
        }
    }
}
