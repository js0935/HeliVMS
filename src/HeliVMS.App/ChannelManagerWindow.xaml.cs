using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 頻道管理（與「攝影機管理」分離）。
///
/// <para>
/// 頻道是監看／錄影的來源；攝影機（devices）是可重複使用的碼流來源。
/// 分成兩個視窗後，監控中心（<see cref="MainWindow"/>）維持純監看、不再顯示串流位址，
/// 也避免操作員在監看畫面誤刪頻道（channels 為 CASCADE 父表，誤刪會連帶清除錄影索引與事件）。
/// </para>
///
/// <para>
/// 契約測試 <c>ChannelAdminContractTests</c> 掃描本檔的 <c>ChannelList</c>、
/// <c>ApplyChannelEditButton</c>、<c>DeleteChannelButton</c> 接線與 <c>ReloadChannels</c> 的清空行為，
/// 改名或改接線前務必同步更新該測試。
/// </para>
/// </summary>
public partial class ChannelManagerWindow : Window
{
    private sealed record ChannelRow(
        int Id,
        string Name,
        string DeviceLabel,
        string MainStreamUrl,
        string SubStreamUrl,
        string RecordingModeLabel,
        string MotionLabel,
        string CellLabel);

    private readonly SqliteStore _store;
    private readonly ChannelRepository _channels;
    private readonly DeviceRepository _devices;
    private readonly LicenseService _license;
    private readonly Action? _channelsChanged;

    private int? _channelEditId;
    private bool _channelDeleteArm;

        private readonly int? _initialDeviceId;

    public ChannelManagerWindow(SqliteStore store, Action? channelsChanged = null, int? initialDeviceId = null)
    {
        _store = store;
        _channels = new ChannelRepository(store);
        _devices = new DeviceRepository(store, new AuditLogRepository(store));
        _license = new LicenseService(store);
        _channelsChanged = channelsChanged;
        _initialDeviceId = initialDeviceId;

        InitializeComponent();
        ApplyI18n();
        ReloadDevices();
        ReloadChannels();
        SelectInitialDevice();
    }

    /// <summary>Notifies main window to reload channels after edits.</summary>
    private void NotifyChannelsChanged() => _channelsChanged?.Invoke();

    private void ApplyI18n()
    {
        Title = Localizer.T("Channels.Title");
        ChannelHeader.Text = Localizer.T("Channels.Header");
        ChannelDesc.Text = Localizer.T("Channels.Desc");
        ChannelFilterLabel.Text = Localizer.T("Channels.FilterLabel");
        ChannelFilterBox.ToolTip = Localizer.T("Channels.FilterTip");
        ChannelAddHeader.Text = Localizer.T("Channels.AddHeader");
        ChannelSourceLabel.Text = Localizer.T("Channels.SourceLabel");
        DeviceSourceCombo.ToolTip = Localizer.T("Channels.SourceTip");
        OnvifWizardButton.Content = Localizer.T("Channels.OnvifWizard");
        OnvifWizardButton.ToolTip = Localizer.T("Channels.OnvifWizardTip");
        RefreshChannelsButton.Content = Localizer.T("Channels.Refresh");
        RefreshChannelsButton.ToolTip = Localizer.T("Channels.RefreshTip");
        ChannelNameLabel.Text = Localizer.T("Channels.NameLabel");
        AddChannelNameBox.ToolTip = Localizer.T("Channels.NameTip");
        ChannelMainLabel.Text = Localizer.T("Channels.MainLabel");
        AddChannelUrlBox.ToolTip = Localizer.T("Channels.MainTip");
        ChannelSubLabel.Text = Localizer.T("Channels.SubLabel");
        AddChannelSubUrlBox.ToolTip = Localizer.T("Channels.SubTip");
        AddChannelButton.Content = Localizer.T("Channels.Add");
        AddChannelButton.ToolTip = Localizer.T("Channels.AddTip");
        ChannelColName.Header = Localizer.T("Channels.ColName");
        ChannelColDevice.Header = Localizer.T("Channels.ColDevice");
        ChannelColMain.Header = Localizer.T("Channels.ColMain");
        ChannelColSub.Header = Localizer.T("Channels.ColSub");
        ChannelColRecording.Header = Localizer.T("Channels.ColRecording");
        ChannelColMotion.Header = Localizer.T("Channels.ColMotion");
        ChannelColCell.Header = Localizer.T("Channels.ColCell");
        ChannelEditHeader.Text = Localizer.T("Channels.EditHeader");
        ChannelEditHintText.Text = Localizer.T("Channels.EditHint");
        ChannelEditNameLabel.Text = Localizer.T("Channels.NameLabel");
        ChannelEditNameBox.ToolTip = Localizer.T("Channels.NameTip");
        ChannelEditMainLabel.Text = Localizer.T("Channels.MainLabel");
        ChannelEditMainUrlBox.ToolTip = Localizer.T("Channels.MainTip");
        ChannelEditSubLabel.Text = Localizer.T("Channels.SubLabel");
        ChannelEditSubUrlBox.ToolTip = Localizer.T("Channels.SubTip");
        RefreshStreamsButton.Content = Localizer.T("Channels.RefreshStreams");
        RefreshStreamsButton.ToolTip = Localizer.T("Channels.RefreshStreamsTip");
        ChannelEditRecordingLabel.Text = Localizer.T("Channels.EditRecordingLabel");
        ChannelEditModeCombo.ToolTip = Localizer.T("Channels.EditRecordingTip");
        var modeKeys = new[] { "Channels.ModeAlways", "Channels.ModeSchedule", "Channels.ModeEvent", "Channels.ModeManual" };
        for (var i = 0; i < ChannelEditModeCombo.Items.Count && i < modeKeys.Length; i++)
        {
            if (ChannelEditModeCombo.Items[i] is ComboBoxItem item)
            {
                item.Content = Localizer.T(modeKeys[i]);
            }
        }

        ChannelEditMotionCheck.Content = Localizer.T("Channels.MotionCheck");
        ChannelEditListenCheck.Content = Localizer.T("Channels.ListenCheck");
        ChannelEditListenCheck.ToolTip = Localizer.T("Channels.ListenTip");
        ChannelEditTalkCheck.Content = Localizer.T("Channels.TalkCheck");
        ChannelEditTalkCheck.ToolTip = Localizer.T("Channels.TalkTip");
        ChannelEditVolumeLabel.Text = Localizer.T("Channels.VolumeLabel");
        ChannelEditVolumeBox.ToolTip = Localizer.T("Channels.VolumeTip");
        ChannelEditSensitivityLabel.Text = Localizer.T("Channels.SensitivityLabel");
        ChannelEditMaskButton.Content = Localizer.T("Channels.MotionMask");
        ChannelEditMaskButton.ToolTip = Localizer.T("Channels.MotionMaskTip");
        ChannelEditSensitivityBox.ToolTip = Localizer.T("Channels.SensitivityTip");
        ChannelEditCellLabel.Text = Localizer.T("Channels.EditCellLabel");
        ChannelEditCellCombo.ToolTip = Localizer.T("Channels.EditCellTip");
        ApplyChannelEditButton.Content = Localizer.T("Channels.Apply");
        ApplyChannelEditButton.ToolTip = Localizer.T("Channels.ApplyTip");
        DeleteChannelButton.Content = Localizer.T("Channels.Delete");
        DeleteChannelButton.ToolTip = Localizer.T("Channels.DeleteTip");
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// 重建「顯示格位」下拉：第一項「自動」，其後為 01..授權路數（封頂於監看區最大格數）。
    /// </summary>
    /// <param name="displayCell">目前選取頻道的格位（0 基；null＝自動）。</param>
    /// <remarks>
    /// 選項隨授權路數而變（匯入新授權後可能增減），故每次載入頻道都重建，不能只在建構時建一次。
    /// </remarks>
    private void PopulateCellOptions(int? displayCell)
    {
        ChannelEditCellCombo.Items.Clear();
        ChannelEditCellCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Channels.CellAuto") });

        var selectable = ChannelLayout.SelectableCells(_license.Evaluate(DateTime.UtcNow).MaxCameras);
        var target = displayCell is int cell ? cell + 1 : 0;

        // 一個格子只能給一台攝影機：已被其他頻道佔用的格位反灰不可選（編輯自己時排除自己）。
        var taken = ChannelLayout.TakenCells(
            _channels.List().Select(c => (c.Id, c.DisplayCell)),
            _channelEditId);

        for (var n = 1; n <= selectable; n++)
        {
            AddCellOption(n, selected: n == target, busy: taken.Contains(n - 1) && n != target);
        }

        // 授權縮水或手改 DB 時，既有格位可能超出可選範圍；仍列為一個選項，
        // 否則它會被顯示成「自動」，使用者一按套用就把原本的設定悄悄清掉了。
        if (target > selectable)
        {
            AddCellOption(target, selected: true, busy: false);
        }

        if (target == 0)
        {
            ChannelEditCellCombo.SelectedIndex = 0;
        }
    }

    private void AddCellOption(int value, bool selected, bool busy)
    {
        var label = value.ToString("00", CultureInfo.InvariantCulture);
        var item = new ComboBoxItem
        {
            // 反灰的項目仍標「已使用」，否則使用者只看到選項變灰、不知道原因。
            Content = busy ? label + Localizer.T("Channels.CellTaken") : label,
            Tag = value,
            IsEnabled = !busy,
        };
        ChannelEditCellCombo.Items.Add(item);
        if (selected)
        {
            ChannelEditCellCombo.SelectedItem = item;
        }
    }

    /// <summary>
    /// 填入「來源攝影機」下拉：第一項為手動輸入，其餘為尚未綁定頻道的攝影機（Tag＝設備 Id）。
    /// </summary>
    /// <remarks>
    /// 顯示內容（IP 優先）與「排除已綁定者」的規則在 <see cref="CameraSourceOptions"/>，
    /// 那裡才有行為測試——畫面本身在測試專案裡建不起來。
    /// 排除清單取自 <see cref="ChannelRepository.List"/> 的 <c>DeviceId</c>，也就是實際綁定
    /// 關係，而不是另外維護一份「已使用」旗標（那種旗標一定會和現實不同步）。
    /// </remarks>
    private void ReloadDevices()
    {
        DeviceSourceCombo.Items.Clear();
        DeviceSourceCombo.Items.Add(new ComboBoxItem { Content = Localizer.T("Channels.ManualItem") });

        var options = CameraSourceOptions.Build(
            _devices.List(),
            _channels.List().Select(c => c.DeviceId));

        foreach (var option in options)
        {
            DeviceSourceCombo.Items.Add(new ComboBoxItem { Content = option.Label, Tag = option.DeviceId });
        }

        DeviceSourceCombo.SelectedIndex = 0;
    }

    /// <summary>選到攝影機時把其主／次碼流帶入新增欄位；選回手動項則只清空預填。</summary>
        private void SelectInitialDevice()
    {
        if (_initialDeviceId is not int deviceId)
        {
            return;
        }

        if (_devices.Get(deviceId) is { } device)
        {
            // Pre-filter channel list to the selected device so operators can see existing bindings immediately.
            ChannelFilterBox.Text = device.Name;
        }

        foreach (var item in DeviceSourceCombo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is int id && id == deviceId)
            {
                DeviceSourceCombo.SelectedItem = item;
                return;
            }
        }
    }

    private void OnDeviceSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceSourceCombo.SelectedItem is not ComboBoxItem item || item.Tag is not int deviceId)
        {
            return;
        }

        if (_devices.Get(deviceId) is not { } device)
        {
            return;
        }

        AddChannelUrlBox.Text = device.MainStreamUrl ?? string.Empty;
        AddChannelSubUrlBox.Text = device.SubStreamUrl ?? string.Empty;
        if (AddChannelNameBox.Text.Trim().Length == 0)
        {
            AddChannelNameBox.Text = device.Name;
        }
    }

    private void OnRefreshChannelsClicked(object sender, RoutedEventArgs e) => ReloadChannels();

    private List<ChannelRow> _channelRows = [];

    private void ReloadChannels(int? reselect = null)
    {
        var deviceNames = _devices.List().ToDictionary(d => d.Id, d => d.Name);

        _channelRows = _channels.List()
            .Select(c => new ChannelRow(
                c.Id,
                c.Name,
                c.DeviceId is int deviceId && deviceNames.TryGetValue(deviceId, out var deviceName)
                    ? deviceName
                    : Localizer.T("Channels.Unbound"),
                c.MainStreamUrl,
                c.SubStreamUrl,
                c.RecordingMode.ToString(),
                c.MotionEnabled ? Localizer.T("Channels.MotionOn") : Localizer.T("Channels.MotionOff"),
                c.DisplayCell is int cell
                    ? string.Format(Localizer.T("Channels.CellLabel"), cell + 1)
                    : Localizer.T("Channels.CellAuto")))
            .ToList();
        ApplyChannelFilter(reselect);

        // 重新載入等於捨棄目前選取；編輯欄位若不清空，會讓人以為改的是清單第一列。
        _channelEditId = null;
        _channelDeleteArm = false;
        DeleteChannelButton.Content = Localizer.T("Channels.Delete");
        ChannelEditNameBox.Text = string.Empty;
        ChannelEditMainUrlBox.Text = string.Empty;
        ChannelEditSubUrlBox.Text = string.Empty;
        ChannelEditModeCombo.SelectedIndex = 0;
        ChannelEditMotionCheck.IsChecked = false;
        ChannelEditListenCheck.IsChecked = false;
        ChannelEditTalkCheck.IsChecked = false;
        ChannelEditVolumeBox.Text = AudioVolume.Default.ToString(CultureInfo.InvariantCulture);
        ChannelEditSensitivityBox.Text = string.Empty;
        PopulateCellOptions(null);
        ChannelEditHintText.Text = Localizer.T("Channels.EditHint");
    }

    private void OnChannelFilterChanged(object sender, TextChangedEventArgs e) => ApplyChannelFilter();

    private void ApplyChannelFilter(int? reselect = null)
    {
        var filter = ChannelFilterBox?.Text?.Trim();
        IEnumerable<ChannelRow> rows = _channelRows;
        if (!string.IsNullOrWhiteSpace(filter))
        {
            rows = rows.Where(r =>
                r.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.DeviceLabel.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.MainStreamUrl.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || r.SubStreamUrl.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = rows.ToList();
        var selectedId = reselect ?? (ChannelList.SelectedItem as ChannelRow)?.Id;
        ChannelList.ItemsSource = filtered;
        if (selectedId is int id)
        {
            var match = filtered.FirstOrDefault(r => r.Id == id);
            if (match is not null)
                ChannelList.SelectedItem = match;
        }

        if (ChannelFilterCountText is not null)
        {
            ChannelFilterCountText.Text = string.IsNullOrWhiteSpace(filter)
                ? string.Empty
                : string.Format(Localizer.T("Channels.FilterCount"), filtered.Count, _channelRows.Count);
        }
    }

    private void OnChannelSelected(object sender, SelectionChangedEventArgs e)
    {
        _channelDeleteArm = false;
        DeleteChannelButton.Content = Localizer.T("Channels.Delete");

        if (ChannelList.SelectedItem is not ChannelRow row)
        {
            _channelEditId = null;
            return;
        }

        var channel = _channels.Get(row.Id);
        if (channel is null)
        {
            _channelEditId = null;
            return;
        }

        _channelEditId = channel.Id;
        ChannelEditNameBox.Text = channel.Name;
        ChannelEditMainUrlBox.Text = channel.MainStreamUrl;
        ChannelEditSubUrlBox.Text = channel.SubStreamUrl;
        ChannelEditModeCombo.SelectedIndex = (int)channel.RecordingMode;
        ChannelEditMotionCheck.IsChecked = channel.MotionEnabled;
        ChannelEditListenCheck.IsChecked = channel.ListenEnabled;
        ChannelEditTalkCheck.IsChecked = channel.TalkEnabled;
        ChannelEditVolumeBox.Text = AudioVolume.Clamp(channel.ListenVolume).ToString(CultureInfo.InvariantCulture);
        ChannelEditSensitivityBox.Text = channel.MotionSensitivity.ToString("0.##", CultureInfo.InvariantCulture);
        PopulateCellOptions(channel.DisplayCell);
        ChannelEditHintText.Text = string.Format(Localizer.T("Channels.Editing"), channel.Name, channel.Id);
    }

    /// <summary>
    /// 開啟移動偵測區域遮罩編輯（§41）：16×16 網格；儲存時直接寫 <c>channels.motion_mask</c>
    /// （與靈敏度不同，它不隨「套用」整列覆寫，避免蓋掉剛編好的遮罩）。
    /// </summary>
    private void OnEditMotionMaskClicked(object sender, RoutedEventArgs e)
    {
        if (_channelEditId is not int id)
        {
            return;
        }

        var window = new MotionMaskWindow(_store, id) { Owner = this };
        window.ShowDialog();
    }

    /// <summary>
    /// 以頻道綁定的攝影機重新探索碼流，填回編輯欄位（按「套用」才寫入）。
    /// <para>
    /// 為什麼需要這顆按鈕：既有頻道在建立時複製了設備的碼流，之後即使攝影機重新探索出正確的
    /// 次碼流（例如 Profile101），舊頻道仍會停在 Profile102，而且畫面上完全看不出來
    /// ——主流正確、錄影正常，只有多分割默默拉到錯的那一路。讓操作員能就地重抓，不必刪掉頻道重加。
    /// </para>
    /// 只填欄位、不直接寫 DB：探索結果仍要人工確認，且「套用」才會一併傳播給其他同設備的頻道。
    /// </summary>
    private void OnRefreshStreamsClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.AdminOnly");
            return;
        }

        if (_channelEditId is not int id
            || _channels.Get(id) is not { } channel
            || channel.DeviceId is not int deviceId
            || _devices.Get(deviceId) is not { } device)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.RefreshStreamsNoDevice");
            return;
        }

        // 帳密只存在 devices（DPAPI），重新探索要用同一組，否則攝影機會回 401，
        // 操作員看到的會是「找不到服務」而不是「密碼不對」。
        var (username, password) = _devices.GetRtspCredentials(deviceId);
        var wizard = new OnvifWizardWindow(
            streamsOnly: true,
            device.Ip,
            string.IsNullOrWhiteSpace(username) ? null : username,
            string.IsNullOrEmpty(password) ? null : password,
            store: _store)
        {
            Owner = this,
        };

        if (wizard.ShowDialog() != true || wizard.Candidates.Count == 0)
        {
            return;
        }

        // 重新取得碼流是「這一台」的操作，精靈只會回一筆（目標已預填、直接探索）。
        var refreshed = wizard.Candidates[0];
        ChannelEditMainUrlBox.Text = refreshed.MainStreamUrl;
        ChannelEditSubUrlBox.Text = refreshed.SubStreamUrl ?? string.Empty;
        ChannelEditHintText.Text = Localizer.T("Channels.StreamsReloaded");
    }

    private void OnApplyChannelEditClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.AdminOnly");
            return;
        }

        if (_channelEditId is not int id)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.SelectFirst");
            return;
        }

        var name = ChannelEditNameBox.Text.Trim();
        var main = ChannelEditMainUrlBox.Text.Trim();
        if (name.Length == 0 || main.Length == 0)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.NameMainRequired");
            return;
        }

        var sensitivity = 0.5;
        var sensitivityText = ChannelEditSensitivityBox.Text.Trim();
        if (sensitivityText.Length > 0
            && !double.TryParse(sensitivityText, NumberStyles.Float, CultureInfo.InvariantCulture, out sensitivity))
        {
            ChannelEditHintText.Text = Localizer.T("Channels.SensitivityRange");
            return;
        }

        // 顯示格位：未選＝自動（依建立順序），否則為下拉對應的 1 基格號。
        // 選項本已依授權路數產生，仍守一次上限，避免自 DB 保留的超界值被寫回。
        int? displayCell = null;
        if (ChannelEditCellCombo.SelectedItem is ComboBoxItem { Tag: int cellNumber })
        {
            if (cellNumber < 1 || cellNumber > ChannelLayout.MaxCells)
            {
                ChannelEditHintText.Text = string.Format(Localizer.T("Channels.CellRange"), ChannelLayout.MaxCells);
                return;
            }

            displayCell = cellNumber - 1;
        }

        // 指定／變更監看格位時，讓「自動命名」的頻道名稱跟著該格號（自訂名稱不動），
        // 否則把頻道排到別的格子後名稱會與實際位置對不上。
        if (displayCell is int assignedCell)
        {
            name = NameForAssignedCell(name, assignedCell);
        }

        var current = _channels.Get(id);
        if (current is null)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.Gone");
            return;
        }

        try
        {
            var sub = ChannelEditSubUrlBox.Text.Trim();

            // Update 覆寫整列，未編輯的欄位（編碼／音訊／裝置綁定）必須原值帶回，否則會被清成預設。
            _channels.Update(new ChannelInfo
            {
                Id = id,
                DeviceId = current.DeviceId,
                Name = name,
                MainStreamUrl = main,
                SubStreamUrl = sub,
                Codec = current.Codec,
                AudioEnabled = current.AudioEnabled,
                AudioEncoder = current.AudioEncoder,
                ListenEnabled = ChannelEditListenCheck.IsChecked == true,
                TalkEnabled = ChannelEditTalkCheck.IsChecked == true,
                // 音量讀不懂回 100：操作員把欄位清空再套用，不該把整台變成靜音。
                ListenVolume = int.TryParse(ChannelEditVolumeBox.Text, out var vol)
                    ? AudioVolume.Clamp(vol)
                    : AudioVolume.Default,
                MotionEnabled = ChannelEditMotionCheck.IsChecked == true,
                MotionSensitivity = Math.Clamp(sensitivity, 0, 1),
                // §41：偵測區域遮罩由獨立的網格視窗（MotionMaskWindow）編輯，這裡原值帶回。
                MotionMask = current.MotionMask,
                RecordingMode = (RecordingMode)Math.Clamp(ChannelEditModeCombo.SelectedIndex, 0, 3),
                Enabled = current.Enabled,
                DisplayCell = displayCell,
            });

            // 頻道網址改了，綁定的攝影機也要一起改：devices 是「新增頻道」帶入值的來源，
            // 只改 channels 的話，下次選同一台攝影機仍會拿到舊碼流（操作員看到的就是「又選錯」）。
            // 傳播只換「仍等於設備舊值」的其他頻道，手動指定的不被覆蓋。
            var synced = 0;
            if (current.DeviceId is int deviceId
                && (!string.Equals(current.MainStreamUrl, main, StringComparison.Ordinal)
                    || !string.Equals(current.SubStreamUrl, sub, StringComparison.Ordinal)))
            {
                synced = ChannelEnrollment.SetDeviceStreams(_store, deviceId, main, sub);
            }

            ChannelEditHintText.Text = synced > 0
                ? string.Format(Localizer.T("Channels.UpdatedSynced"), name, synced)
                : string.Format(Localizer.T("Channels.Updated"), name);
            ReloadChannels(id);
            NotifyChannelsChanged();
        }
        catch (Exception ex)
        {
            ChannelEditHintText.Text = string.Format(Localizer.T("Channels.UpdateFailed"), ex.Message);
        }
    }

    private void OnDeleteChannelClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.AdminOnly");
            return;
        }

        if (_channelEditId is not int id || ChannelList.SelectedItem is not ChannelRow row)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.SelectFirst");
            return;
        }

        if (!_channelDeleteArm)
        {
            _channelDeleteArm = true;
            DeleteChannelButton.Content = Localizer.T("Channels.ConfirmDelete");
            ChannelEditHintText.Text =
                string.Format(Localizer.T("Channels.DeleteConfirm"), row.Name, id);
            return;
        }

        try
        {
            _channels.Delete(id);
            _channelDeleteArm = false;
            DeleteChannelButton.Content = Localizer.T("Channels.Delete");
            ChannelEditHintText.Text = string.Format(Localizer.T("Channels.Deleted"), row.Name, id);
            // 刪掉頻道等於放掉它的攝影機，要讓它回到「來源攝影機」下拉；
            // 只重載頻道清單的話，操作員得關掉再開設定中心才選得到那台機器。
            ReloadDevices();
            ReloadChannels();
            NotifyChannelsChanged();
        }
        catch (Exception ex)
        {
            ChannelEditHintText.Text = string.Format(Localizer.T("Channels.DeleteFailed"), ex.Message);
        }
    }

    private void OnAddChannelClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.AdminOnly");
            return;
        }

        var url = AddChannelUrlBox.Text.Trim();
        if (url.Length == 0)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.UrlRequired");
            return;
        }

        var subUrl = AddChannelSubUrlBox.Text.Trim();

        // 這台新頻道會落在第幾格：用與監看牆相同的補位規則算出，作為預設名稱與監看格位。
        var cell = ChannelLayout.NextFreeCell(_channels.List().Select(c => c.DisplayCell).ToList());

        var name = AddChannelNameBox.Text.Trim();
        if (name.Length == 0)
        {
            name = DefaultChannelNameForCell(cell);
        }

        // 從「來源攝影機」建立時綁定 device_id：PTZ／RTSP 憑證都靠這個關聯共用，
        // 純手動輸入則維持未綁定。
        var deviceId = DeviceSourceCombo.SelectedItem is ComboBoxItem { Tag: int selectedDeviceId }
            ? selectedDeviceId
            : (int?)null;

        try
        {
            // 一併寫入 display_cell：名稱「攝影機NN」對應的格子就此定住，
            // 之後刪掉別的頻道也不會整體往前擠，導致名稱與實際格子對不上。
            var id = _channels.Add(name, url, subUrl.Length == 0 ? null : subUrl, deviceId, displayCell: cell);
            AddChannelUrlBox.Text = string.Empty;
            AddChannelSubUrlBox.Text = string.Empty;
            AddChannelNameBox.Text = string.Empty;
            DeviceSourceCombo.SelectedIndex = 0;
            // 這台攝影機剛剛被這條頻道用掉，重載下拉讓它從清單消失；否則操作員可以
            // 立刻再選同一台，做出第二條綁同一裝置的頻道。
            ReloadDevices();
            ReloadChannels(id);
            ChannelEditHintText.Text = string.Format(Localizer.T("Channels.Added"), name, id);
            NotifyChannelsChanged();
        }
        catch (Exception ex)
        {
            ChannelEditHintText.Text = string.Format(Localizer.T("Channels.AddFailed"), ex.Message);
        }
    }

    /// <summary>
    /// 未輸入名稱時的預設「攝影機01、攝影機02…」：序號取這台頻道將佔用的監看格位（0 基 +1）。
    /// </summary>
    /// <remarks>
    /// 名稱直接對應監看牆上的格子，符合「攝影機名稱依分配到的格子命名」。
    /// 若算出的名稱已被別的頻道佔用（例如曾手動改名成「攝影機03」而它其實不在第 3 格），
    /// 退回取第一個未使用的序號（<see cref="ChannelNaming.NextDefault"/>），避免出現同名頻道。
    /// </remarks>
    private string DefaultChannelNameForCell(int cell)
    {
        var format = Localizer.T("Channels.DefaultName");
        var candidate = string.Format(format, cell + 1);
        var existing = _channels.List().Select(c => c.Name).ToList();
        return existing.Contains(candidate, StringComparer.Ordinal)
            ? ChannelNaming.NextDefault(existing, format)
            : candidate;
    }

    /// <summary>
    /// 為一台新加入的攝影機取名：優先沿用設備自報的名稱（操作員才認得出是哪一台），
    /// 撞名或設備沒報名稱時退回「攝影機NN」的第一個未使用序號。
    /// </summary>
    /// <remarks>
    /// 每次呼叫都重讀頻道清單：批次加入是逐台寫入的，後一台必須看到前一台剛佔用的名稱，
    /// 否則十台同型號攝影機會一起取到同一個預設名。
    /// </remarks>
    private string NextChannelName(string suggested)
    {
        var existing = _channels.List().Select(c => c.Name).ToList();
        var name = suggested.Trim();
        if (name.Length > 0 && !existing.Contains(name, StringComparer.Ordinal))
        {
            return name;
        }

        return ChannelNaming.NextDefault(existing, Localizer.T("Channels.DefaultName"));
    }

    /// <summary>
    /// 指定監看格位後，讓「自動命名」的頻道名稱跟著該格號（攝影機{格號+1}）。
    /// </summary>
    /// <remarks>
    /// 只改自動命名的名稱；操作員自取的名稱（例如「大門」）原樣保留（見 <see cref="ChannelNaming.MatchesDefault"/>）。
    /// 撞名（例如別台已叫「攝影機03」）時退回第一個未使用序號，避免監看牆出現同名頻道。
    /// </remarks>
    private string NameForAssignedCell(string currentName, int cell)
    {
        var format = Localizer.T("Channels.DefaultName");
        if (!ChannelNaming.MatchesDefault(currentName, format))
        {
            return currentName;
        }

        var candidate = string.Format(format, cell + 1);
        var others = _channels.List()
            .Where(c => c.Id != _channelEditId)
            .Select(c => c.Name)
            .ToList();
        return others.Contains(candidate, StringComparer.Ordinal)
            ? ChannelNaming.NextDefault(others, format)
            : candidate;
    }

    private void OnOnvifWizardClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            ChannelEditHintText.Text = Localizer.T("Channels.AdminOnly");
            return;
        }

        // 精靈需要共用設定：記住上次的搜尋位址（補一台新機不必重打網段），
        // 並把已在系統裡的攝影機標成「已加入」且預設不勾（重加會在時間軸上多一個頻道）。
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

        // 一台與十台走同一條路：逐台命名、逐台加入，單台失敗只記在清單裡。
        // 批次搜尋的目的就是「一次把十幾台加進來」，中途停在一台連不上的設備
        // 會讓操作員從頭再做一次。
        var added = 0;
        var failures = new List<string>();
        var lastId = 0;
        foreach (var candidate in wizard.Candidates)
        {
            try
            {
                var name = NextChannelName(candidate.SuggestedName);
                lastId = ChannelEnrollment.Enroll(
                    _store,
                    name,
                    candidate.MainStreamUrl,
                    candidate.DeviceIp,
                    candidate.DevicePort,
                    candidate.Username,
                    candidate.Password,
                    candidate.SubStreamUrl);
                added++;
                ChannelEditHintText.Text = string.Format(Localizer.T("Channels.Enrolled"), name, lastId);
            }
            catch (Exception ex)
            {
                failures.Add($"{candidate.SuggestedName}：{ex.Message}");
            }
        }

        if (added > 0)
        {
            ReloadDevices();
            ReloadChannels(lastId);
            NotifyChannelsChanged();
        }

        ChannelEditHintText.Text = failures.Count == 0
            ? string.Format(Localizer.T("Channels.EnrolledBatch"), added)
            : string.Format(Localizer.T("Channels.EnrolledBatchPartial"), added, failures.Count, string.Join("；", failures));
    }


    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Close();
        }
    }
}