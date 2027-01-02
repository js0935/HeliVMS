using System.Data;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HeliVMS.Alarms;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>
/// 門禁管理視窗（§362）：把 Web 門禁左側欄的 26 個頁面搬到桌面，左側 3 個分組導覽、
/// 右側 DataGrid 顯示 <see cref="AccessPageCatalog"/> 從 Storage 服務讀到的資料，並可把目前表格匯出 CSV。
/// </summary>
public partial class AccessWindow : Window
{
    private static readonly Brush NavIdle = new SolidColorBrush(Color.FromRgb(0x14, 0x28, 0x3C));
    private static readonly Brush NavActive = new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A));

    private readonly SqliteStore? _store;
    private readonly List<Button> _navButtons = [];
    private readonly Dictionary<string, List<Button>> _navGroupButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _navGroupTitles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _collapsedNavGroups = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private long _monitorLastId;
    private bool _monitorRunning;
    private string _currentPage = AccessPageCatalog.Pages[0].Id;

    /// <summary>§426 選取卡機列帶入欄位時，暫停控制器下拉的預設帶入。</summary>
    private bool _suppressDoorDefaults;

    /// <summary>§450 目前門的觸發器清單（與 DoorTriggerList 索引對應）。</summary>
    private readonly List<AccessIoTrigger> _doorTriggers = new();

    /// <summary>§417 是否處於全螢幕（預設開啟即滿版、無邊框、蓋住工作列）。</summary>
    private bool _isFullScreen;

    private WindowStyle _restoreWindowStyle = WindowStyle.SingleBorderWindow;

    private ResizeMode _restoreResizeMode = ResizeMode.CanResize;

    /// <summary>門禁卡機表單下拉選項（§411）：0 代表不綁定／無。</summary>
    private sealed record AccessDoorChoice(long Id, string Label);

    /// <summary>一進一出模式下拉選項（§411）。</summary>
    private sealed record AccessDoorModeChoice(string Value, string Label);

    public AccessWindow(SqliteStore? store = null)
    {
        _store = store;
        InitializeComponent();
        WindowFit.ClampToWorkArea(this);
        SetFullScreen(true);
        ApplyI18n();
        BuildNav();
        ShowPage(_currentPage);
        Closed += (_, _) => StopMonitor();
    }

    /// <summary>目前選取的頁面識別碼（測試與除錯用）。</summary>
    public string CurrentPage => _currentPage;

    private void ApplyI18n()
    {
        Title = Localizer.T("Access.Title");
        UpdateFullScreenButton();
        AccessRefreshButton.Content = Localizer.T("Access.Refresh");
        AccessExportButton.Content = Localizer.T("Access.Export");
        CloseButton.ToolTip = Localizer.T("Access.Close");

        // §363 編輯表單（卡片／人員）：標籤與按鈕文字都由程式套用，XAML 不硬編中文。
        CardNoLabel.Text = Localizer.T("AccessColCardNo");
        CardNameLabel.Text = Localizer.T("AccessColName");
        CardEnabledBox.Content = Localizer.T("AccessColEnabled");
        CardAddButton.Content = Localizer.T("Access.Add");
        CardUpdateButton.Content = Localizer.T("Access.Update");
        CardDeleteButton.Content = Localizer.T("Access.Delete");
        EmployeeCardNoLabel.Text = Localizer.T("AccessColCardNo");
        EmployeeEmpIdLabel.Text = Localizer.T("AccessColEmpId");
        EmployeeNameLabel.Text = Localizer.T("AccessColName");
        EmployeeDeptLabel.Text = Localizer.T("AccessColDept");
        EmployeeAddButton.Content = Localizer.T("Access.Add");
        EmployeeUpdateButton.Content = Localizer.T("Access.Update");
        EmployeeDeleteButton.Content = Localizer.T("Access.Delete");
        EmployeeImportButton.Content = Localizer.T("Access.EmployeeCsvImport");
        EmployeeImportButton.ToolTip = Localizer.T("Access.EmployeeCsvImportTip");
        EmployeeExportButton.Content = Localizer.T("Access.EmployeeCsvExport");
        EmployeeExportButton.ToolTip = Localizer.T("Access.EmployeeCsvExportTip");

        // §364 控制器／門／時段表單
        DeviceNameLabel.Text = Localizer.T("AccessColName");
        DeviceHostLabel.Text = Localizer.T("AccessColAddress");
        DevicePortLabel.Text = Localizer.T("AccessColPort");
        DeviceProtocolLabel.Text = Localizer.T("AccessColProtocol");
        DeviceEnabledBox.Content = Localizer.T("AccessColEnabled");
        DeviceAddButton.Content = Localizer.T("Access.Add");
        DeviceUpdateButton.Content = Localizer.T("Access.Update");
        DeviceDeleteButton.Content = Localizer.T("Access.Delete");
        DeviceTransportLabel.Text = Localizer.T("Settings.AccessDeviceTransportLabel");
        DeviceSerialPortLabel.Text = Localizer.T("Settings.AccessDeviceSerialPortLabel");
        DeviceBaudLabel.Text = Localizer.T("Settings.AccessDeviceBaudLabel");
        DeviceInterfaceLabel.Text = Localizer.T("Settings.AccessDeviceInterfaceLabel");
        DeviceStationLabel.Text = Localizer.T("Settings.AccessDeviceStationLabel");
        foreach (var item in DeviceTransportBox.Items.OfType<ComboBoxItem>())
        {
            item.Content = (item.Tag as string) == "serial"
                ? Localizer.T("Settings.AccessTransportSerial")
                : Localizer.T("Settings.AccessTransportTcp");
        }
        DevParserLabel.Text = Localizer.T("Settings.AccessParserLabel");
        foreach (var item in DevParserBox.Items.OfType<ComboBoxItem>())
        {
            item.Content = (item.Tag as string) == "structured"
                ? Localizer.T("Settings.AccessParserStructured")
                : Localizer.T("Settings.AccessParserRaw");
        }
        DevHeartbeatMissedLabel.Text = Localizer.T("Settings.AccessHeartbeatMissedLabel");
        DevHeartbeatMissedHint.Text = Localizer.T("Settings.AccessHeartbeatMissedHint");
        DevHeartbeatMissedApplyButton.Content = Localizer.T("Settings.Apply");
        DevHeartbeatMissedApplyButton.ToolTip = Localizer.T("Settings.ApplyAccessHeartbeatMissedTip");
        DevCommandDispatchCheck.Content = Localizer.T("Settings.AccessCommandDispatchLabel");
        DevCommandDispatchApplyButton.Content = Localizer.T("Settings.Apply");
        DevCommandDispatchApplyButton.ToolTip = Localizer.T("Settings.ApplyAccessCommandDispatchTip");
        DevCommandDeviceLabel.Text = Localizer.T("Settings.AccessCommandDeviceLabel");
        DevCommandKindLabel.Text = Localizer.T("Settings.AccessCommandKindLabel");
        var commandKindKeys = new[]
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
        for (var i = 0; i < commandKindKeys.Length && i < DevCommandKindBox.Items.Count; i++)
        {
            if (DevCommandKindBox.Items[i] is ComboBoxItem item)
            {
                item.Content = Localizer.T(commandKindKeys[i]);
            }
        }
        DevCommandAddressLabel.Text = Localizer.T("Settings.AccessCommandAddressLabel");
        DevCommandValueLabel.Text = Localizer.T("Settings.AccessCommandValueLabel");
        DevCommandFirstLabel.Text = Localizer.T("Settings.AccessCommandFirstLabel");
        DevCommandSecondLabel.Text = Localizer.T("Settings.AccessCommandSecondLabel");
        DevCommandSendButton.Content = Localizer.T("Settings.AccessCommandSend");
        ToolTestDoorLabel.Text = Localizer.T("Settings.AccessTestDoorLabel");
        ToolTestReasonLabel.Text = Localizer.T("Settings.AccessTestReasonLabel");
        ToolTestOpenButton.Content = Localizer.T("Settings.AccessTestOpen");
        ToolTestStatus.Text = Localizer.T("Settings.AccessTestIdle");
        ToolInquiryDeviceLabel.Text = Localizer.T("Settings.InquiryDevice");
        ToolInquiryTimeGroupLabel.Text = Localizer.T("Settings.InquiryTimeGroup");
        ToolInquiryCardLabel.Text = Localizer.T("Settings.InquiryCardNo");
        ToolInquiryQueryButton.Content = Localizer.T("Settings.InquiryQuery");
        RecLoginRefreshButton.Content = Localizer.T("Settings.RefreshAccessLoginRecords");
        RpHeading.Text = Localizer.T("Settings.ReaderParamsHeading");
        RpOpenSecLabel.Text = Localizer.T("Settings.ReaderParam.OpenSecCode");
        RpRepeatCardTimeLabel.Text = Localizer.T("Settings.ReaderParam.RepeatCardTime");
        RpTrialErrorLabel.Text = Localizer.T("Settings.ReaderParam.TrialError");
        RpAntiCollisionLabel.Text = Localizer.T("Settings.ReaderParam.AntiCollision");
        RpWatchSecondsLabel.Text = Localizer.T("Settings.ReaderParam.WatchSeconds");
        RpCardDigitsLabel.Text = Localizer.T("Settings.ReaderParam.CardDigits");
        RpChannelLabel.Text = Localizer.T("Settings.ReaderParam.Channel");
        RpUploadTimeoutMsLabel.Text = Localizer.T("Settings.ReaderParam.UploadTimeoutMs");
        RpRevTimeoutMsLabel.Text = Localizer.T("Settings.ReaderParam.RevTimeoutMs");
        RpAutoClearHoursLabel.Text = Localizer.T("Settings.ReaderParam.AutoClearHours");
        RpCardFormatLabel.Text = Localizer.T("Settings.ReaderParam.CardFormat");
        RpCardSwitchTimezoneLabel.Text = Localizer.T("Settings.ReaderParam.CardSwitchTimezone");
        RpIpPhoneLabel.Text = Localizer.T("Settings.ReaderParam.IpPhone");
        RpIpAddressLabel.Text = Localizer.T("Settings.ReaderParam.IpAddress");
        RpOpCardLabel.Text = Localizer.T("Settings.ReaderParam.OpCard");
        RpPollingLabel.Text = Localizer.T("Settings.ReaderParam.Polling");
        RpConnectModeLabel.Text = Localizer.T("Settings.ReaderParam.ConnectMode");
        RpReaderTypeLabel.Text = Localizer.T("Settings.ReaderParam.ReaderType");
        RpWatchCheck.Content = Localizer.T("Settings.ReaderParam.Watch");
        RpSafetyCheck.Content = Localizer.T("Settings.ReaderParam.Safety");
        RpSupport24GCheck.Content = Localizer.T("Settings.ReaderParam.Support24G");
        RpPersonModeCheck.Content = Localizer.T("Settings.ReaderParam.PersonMode");
        RpDuressPersonCheck.Content = Localizer.T("Settings.ReaderParam.DuressPerson");
        RpDuressDoorCheck.Content = Localizer.T("Settings.ReaderParam.DuressDoor");
        RpNoAutoClear8700Check.Content = Localizer.T("Settings.ReaderParam.NoAutoClear8700");
        RpErrorSaveCheck.Content = Localizer.T("Settings.ReaderParam.ErrorSave");
        RpAutoTimeSignalCheck.Content = Localizer.T("Settings.ReaderParam.AutoTimeSignal");
        RpSavePushButtonCheck.Content = Localizer.T("Settings.ReaderParam.SavePushButton");
        RpShowNameCheck.Content = Localizer.T("Settings.ReaderParam.ShowName");
        RpMultiControllerCheck.Content = Localizer.T("Settings.ReaderParam.MultiController");
        RpKeypadLockCheck.Content = Localizer.T("Settings.ReaderParam.KeypadLock");
        RpCustomMessageCheck.Content = Localizer.T("Settings.ReaderParam.CustomMessage");
        RpAntiPassbackClearCheck.Content = Localizer.T("Settings.ReaderParam.AntiPassbackClear");
        RpLcdShowEmpIdCheck.Content = Localizer.T("Settings.ReaderParam.LcdShowEmpId");
        RpAdvancedTimeSignalCheck.Content = Localizer.T("Settings.ReaderParam.AdvancedTimeSignal");
        RpSaveButton.Content = Localizer.T("Settings.ReaderParamsSave");
        PinsHeading.Text = Localizer.T("Settings.DoorPinsHeading");
        Pin1Label.Text = Localizer.T("Settings.DoorPin.Pin1");
        Pin2Label.Text = Localizer.T("Settings.DoorPin.Pin2");
        Pin3Label.Text = Localizer.T("Settings.DoorPin.Pin3");
        Pin4Label.Text = Localizer.T("Settings.DoorPin.Pin4");
        Pin5Label.Text = Localizer.T("Settings.DoorPin.Pin5");
        Pin6Label.Text = Localizer.T("Settings.DoorPin.Pin6");
        Pin7Label.Text = Localizer.T("Settings.DoorPin.Pin7");
        Pin8Label.Text = Localizer.T("Settings.DoorPin.Pin8");
        PinsSaveButton.Content = Localizer.T("Settings.DoorPinsSave");
        PinsClearButton.Content = Localizer.T("Settings.DoorPinsClear");
        DeptNameLabel.Text = Localizer.T("Settings.DepartmentName");
        DeptAddButton.Content = Localizer.T("Settings.DepartmentAdd");
        DeptDeleteButton.Content = Localizer.T("Settings.DepartmentDelete");
        EmpPasswordLabel.Text = Localizer.T("Settings.EmployeePassword");
        EmpTimeGroupLabel.Text = Localizer.T("Settings.EmployeeTimeGroup");
        EmpIssueDateLabel.Text = Localizer.T("Settings.EmployeeIssueDate");
        EmpEnableDateLabel.Text = Localizer.T("Settings.EmployeeEnableDate");
        EmpDisableDateLabel.Text = Localizer.T("Settings.EmployeeDisableDate");
        EmpPhotoLabel.Text = Localizer.T("Settings.EmployeePhoto");
        EmpEsdLabel.Text = Localizer.T("Settings.EmployeeEsd");
        EmpAdvancedSaveButton.Content = Localizer.T("Settings.EmployeeSave");
        VisitorExportButton.Content = Localizer.T("Settings.VisitorExport");
        VisitorAutoCheck.Content = Localizer.T("Settings.VisitorAutoEnabled");
        VisitorWarnHoursLabel.Text = Localizer.T("Settings.VisitorWarnHours");
        VisitorRetainDaysLabel.Text = Localizer.T("Settings.VisitorRetainDays");
        VisitorAutoSaveButton.Content = Localizer.T("Settings.VisitorAutoSave");
        VisitorAutoRunButton.Content = Localizer.T("Settings.VisitorAutoRun");
        VisitorDoorsLabel.Text = Localizer.T("Settings.VisitorDoors");
        CardFloorCardLabel.Text = Localizer.T("Settings.CardFloorCard");
        CardFloorGroupLabel.Text = Localizer.T("Settings.CardFloorGroup");
        CardFloorSaveButton.Content = Localizer.T("Settings.CardFloorSave");
        CardFloorClearButton.Content = Localizer.T("Settings.CardFloorClear");
        MaintAutoEnabledCheck.Content = Localizer.T("Settings.AccessAutoBackupEnabled");
        MaintAutoIntervalLabel.Text = Localizer.T("Settings.AccessAutoBackupInterval");
        MaintAutoDailyLabel.Text = Localizer.T("Settings.AccessAutoBackupDaily");
        MaintAutoKeepLabel.Text = Localizer.T("Settings.AccessAutoBackupKeep");
        MaintAutoNotifyLabel.Text = Localizer.T("Settings.AccessAutoBackupNotify");
        MaintAutoKeepDaysLabel.Text = Localizer.T("Settings.AccessAutoBackupKeepDays");
        MaintAutoSaveButton.Content = Localizer.T("Settings.AccessAutoBackupSave");
        MaintAutoRunButton.Content = Localizer.T("Settings.AccessAutoBackupRun");
        MaintSnapshotDeleteButton.Content = Localizer.T("Settings.AccessSnapshotDelete");
        MaintDiffFromLabel.Text = Localizer.T("Settings.AccessDiffFrom");
        MaintDiffToLabel.Text = Localizer.T("Settings.AccessDiffTo");
        MaintDiffRunButton.Content = Localizer.T("Settings.AccessDiffRun");
        OvBucketLabel.Text = Localizer.T("Settings.AccessStatsBucketLabel");
        OvQueryButton.Content = Localizer.T("Settings.AccessStatsQuery");
        foreach (var item in OvBucketBox.Items.OfType<ComboBoxItem>())
        {
            item.Content = (item.Tag as string) == "hour"
                ? Localizer.T("Settings.AccessStatsBucketHour")
                : Localizer.T("Settings.AccessStatsBucketDay");
        }
        DoorDeviceLabel.Text = Localizer.T("AccessColDevice");
        DoorAddressLabel.Text = Localizer.T("AccessColAddress");
        DoorNameLabel.Text = Localizer.T("AccessColName");
        DoorDirectionLabel.Text = Localizer.T("AccessColDirection");
        DoorEnabledBox.Content = Localizer.T("AccessColEnabled");
        DoorCameraLabel.Text = Localizer.T("Settings.AccessDoorCameraLabel");
        DoorOpenSecondsLabel.Text = Localizer.T("Settings.AccessDoorOpenSecondsLabel");
        DoorCompareCardCheck.Content = Localizer.T("Settings.AccessDoorCompareCard");
        DoorCompareTimezoneCheck.Content = Localizer.T("Settings.AccessDoorCompareTimezone");
        DoorCompareValidityCheck.Content = Localizer.T("Settings.AccessDoorCompareValidity");
        DoorTimeGroupLabel.Text = Localizer.T("Settings.AccessDoorTimeGroupLabel");
        DoorFreeAccessLabel.Text = Localizer.T("Settings.AccessDoorFreeAccessLabel");
        DoorAutoOpenLabel.Text = Localizer.T("Settings.AccessDoorAutoOpenLabel");
        DoorAntiPassbackLabel.Text = Localizer.T("Settings.AccessDoorAntiPassbackLabel");
        DoorRepeatCardLabel.Text = Localizer.T("Settings.AccessDoorRepeatCardLabel");
        DoorAddButton.Content = Localizer.T("Access.Add");
        DoorUpdateButton.Content = Localizer.T("Access.Update");
        DoorDeleteButton.Content = Localizer.T("Access.Delete");
        DoorIoSensorLabel.Text = Localizer.T("Access.IoRoleSensor");
        DoorIoExitLabel.Text = Localizer.T("Access.IoRoleExit");
        DoorIoLockLabel.Text = Localizer.T("Access.IoRoleLock");
        DoorIoAlarmLabel.Text = Localizer.T("Access.IoRoleAlarm");
        DoorIoBeepLabel.Text = Localizer.T("Access.IoRoleBeep");
        DoorIoActiveLowCheck.Content = Localizer.T("Access.IoRoleActiveLow");
        DoorIoPulseLabel.Text = Localizer.T("Access.IoRolePulse");
        DoorIoApplyButton.Content = Localizer.T("Access.IoRoleApply");
        DoorIoClearButton.Content = Localizer.T("Access.IoRoleClear");
        DoorTriggerNameLabel.Text = Localizer.T("Access.TriggerName");
        DoorTriggerEventLabel.Text = Localizer.T("Access.TriggerEvent");
        DoorTriggerActionLabel.Text = Localizer.T("Access.TriggerAction");
        DoorTriggerChannelLabel.Text = Localizer.T("Access.TriggerChannel");
        DoorTriggerPulseLabel.Text = Localizer.T("Access.TriggerPulse");
        DoorTriggerDelayLabel.Text = Localizer.T("Access.TriggerDelay");
        DoorTriggerCooldownLabel.Text = Localizer.T("Access.TriggerCooldown");
        DoorTriggerEnabledCheck.Content = Localizer.T("Access.TriggerEnabled");
        DoorTriggerAddButton.Content = Localizer.T("Access.TriggerAdd");
        DoorTriggerUpdateButton.Content = Localizer.T("Access.TriggerUpdate");
        DoorTriggerDeleteButton.Content = Localizer.T("Access.TriggerDelete");
        TimeNameLabel.Text = Localizer.T("AccessColName");
        TimeHolidayLabel.Text = Localizer.T("AccessColHoliday");
        TimeAddGroupButton.Content = Localizer.T("Access.AddGroup");
        TimeDeleteGroupButton.Content = Localizer.T("Access.DeleteGroup");
        TimeAddTimezoneButton.Content = Localizer.T("Access.AddTimezone");
        TimeDeleteTimezoneButton.Content = Localizer.T("Access.DeleteTimezone");
        TimeAddHolidayButton.Content = Localizer.T("Access.AddHoliday");
        TimeDeleteHolidayButton.Content = Localizer.T("Access.DeleteHoliday");

        // §365 權限群組／互鎖與門連動表單
        GroupCodeLabel.Text = Localizer.T("AccessColCode");
        GroupNameLabel.Text = Localizer.T("AccessColName");
        GroupFloorLabel.Text = Localizer.T("AccessColFloorGroup");
        GroupMultiDoorBox.Content = Localizer.T("Access.MultiDoorOneOut");
        GroupLegalBox.Content = Localizer.T("Access.Legal");
        GroupAllTimeBox.Content = Localizer.T("Access.AllTime");
        GroupAddButton.Content = Localizer.T("Access.AddGroup");
        GroupUpdateButton.Content = Localizer.T("Access.UpdateGroup");
        GroupDeleteButton.Content = Localizer.T("Access.DeleteGroup");
        GroupMemberLabel.Text = Localizer.T("AccessColCardNo");
        GroupMemberAddButton.Content = Localizer.T("Access.AddMember");
        GroupMemberRemoveButton.Content = Localizer.T("Access.RemoveMember");
        InterlockNameLabel.Text = Localizer.T("AccessColName");
        InterlockAddButton.Content = Localizer.T("Access.AddInterlock");
        InterlockDeleteButton.Content = Localizer.T("Access.DeleteInterlock");
        LinkSourceLabel.Text = Localizer.T("Access.SourceDoor");
        LinkTargetLabel.Text = Localizer.T("Access.TargetDoor");
        LinkModeLabel.Text = Localizer.T("Access.Mode");
        LinkAddButton.Content = Localizer.T("Access.AddLink");
        LinkDeleteButton.Content = Localizer.T("Access.DeleteLink");

        // §366 電梯／樓層與自動班別／告警時區表單
        ElevatorNoLabel.Text = Localizer.T("AccessColCode");
        ElevatorNameLabel.Text = Localizer.T("AccessColName");
        ElevatorAccessLabel.Text = Localizer.T("AccessColAccess");
        ElevatorUploadLabel.Text = Localizer.T("AccessColUploadCode");
        ElevatorAddButton.Content = Localizer.T("Access.Add");
        ElevatorUpdateButton.Content = Localizer.T("Access.Update");
        ElevatorDeleteButton.Content = Localizer.T("Access.Delete");
        RelayIdLabel.Text = Localizer.T("AccessColRelayId");
        RelayNameLabel.Text = Localizer.T("AccessColName");
        RelaySetButton.Content = Localizer.T("Access.SetRelay");
        DoorElevatorLabel.Text = Localizer.T("AccessColDoor");
        DoorElevatorSetButton.Content = Localizer.T("Access.SetDoorElevator");
        AutoClassLabel.Text = Localizer.T("AccessColCode");
        AutoStartLabel.Text = Localizer.T("AccessColStart");
        AutoEndLabel.Text = Localizer.T("AccessColEnd");
        AutoWeekdayLabel.Text = Localizer.T("AccessColWeekdayMask");
        AutoEnabledBox.Content = Localizer.T("AccessColEnabled");
        AutoAddButton.Content = Localizer.T("Access.AddAutoClass");
        AutoUpdateButton.Content = Localizer.T("Access.Update");
        AutoDeleteButton.Content = Localizer.T("Access.DeleteAutoClass");
        TzNoLabel.Text = Localizer.T("AccessColTzNo");
        TzData1Label.Text = Localizer.T("AccessColTzData1");
        TzData2Label.Text = Localizer.T("AccessColTzData2");
        TzDurationLabel.Text = Localizer.T("AccessColDuration");
        TzAddButton.Content = Localizer.T("Access.AddTz");
        TzUpdateButton.Content = Localizer.T("Access.Update");
        TzDeleteButton.Content = Localizer.T("Access.DeleteTz");

        // §367 脅迫碼／區段卡號／個人門禁與訪客表單
        DuressCardLabel.Text = Localizer.T("AccessColCardNo");
        DuressCodeLabel.Text = Localizer.T("AccessColDuressCode");
        DuressSetButton.Content = Localizer.T("Access.SetDuress");
        DuressDeleteButton.Content = Localizer.T("Access.DeleteDuress");
        BlockStartLabel.Text = Localizer.T("AccessColStartCard");
        BlockEndLabel.Text = Localizer.T("AccessColEndCard");
        BlockEnabledBox.Content = Localizer.T("AccessColEnabled");
        BlockAddButton.Content = Localizer.T("Access.AddBlock");
        BlockUpdateButton.Content = Localizer.T("Access.Update");
        BlockDeleteButton.Content = Localizer.T("Access.DeleteBlock");
        PersonDoorCardLabel.Text = Localizer.T("AccessColCardNo");
        PersonDoorNoLabel.Text = Localizer.T("AccessColDoorNo");
        PersonDoorModeLabel.Text = Localizer.T("AccessColMode");
        PersonDoorAddButton.Content = Localizer.T("Access.AddPersonDoor");
        PersonDoorUpdateButton.Content = Localizer.T("Access.Update");
        PersonDoorDeleteButton.Content = Localizer.T("Access.DeletePersonDoor");
        PersonDoorClearButton.Content = Localizer.T("Access.ClearAllPersonDoors");
        VisitorNameLabel.Text = Localizer.T("AccessColName");
        VisitorCompanyLabel.Text = Localizer.T("AccessColCompany");
        VisitorHostLabel.Text = Localizer.T("AccessColHost");
        VisitorIdNumberLabel.Text = Localizer.T("AccessColIdNumber");
        VisitorEscortLabel.Text = Localizer.T("AccessColEscort");
        VisitorNoteLabel.Text = Localizer.T("AccessColNote");
        VisitorCardLabel.Text = Localizer.T("AccessColCardNo");
        VisitorIssueButton.Content = Localizer.T("Access.IssueVisitor");
        VisitorUpdateButton.Content = Localizer.T("Access.Update");
        VisitorCheckInButton.Content = Localizer.T("Access.CheckIn");
        VisitorCheckOutButton.Content = Localizer.T("Access.CheckOut");
        VisitorRevokeButton.Content = Localizer.T("Access.Revoke");
        VisitorDeleteButton.Content = Localizer.T("Access.Delete");

        // §368 緊急全開與訪客預約表單
        EmergencyScopeLabel.Text = Localizer.T("AccessColScope");
        EmergencyGroupLabel.Text = Localizer.T("AccessColGroupId");
        EmergencyTriggerButton.Content = Localizer.T("Access.TriggerEmergency");
        EmergencyReleaseButton.Content = Localizer.T("Access.ReleaseEmergency");
        ResNameLabel.Text = Localizer.T("AccessColName");
        ResCompanyLabel.Text = Localizer.T("AccessColCompany");
        ResHostLabel.Text = Localizer.T("AccessColHost");
        ResIdNumberLabel.Text = Localizer.T("AccessColIdNumber");
        ResFromLabel.Text = Localizer.T("AccessColFrom");
        ResToLabel.Text = Localizer.T("AccessColTo");
        ResCardLabel.Text = Localizer.T("AccessColCardNo");
        ResAddButton.Content = Localizer.T("Access.AddReservation");
        ResConvertButton.Content = Localizer.T("Access.ConvertReservation");
        ResCancelButton.Content = Localizer.T("Access.CancelReservation");
        ResDeleteButton.Content = Localizer.T("Access.Delete");

        // §369 權限群組矩陣與電梯樓層繼電器對應
        MatrixDoorLabel.Text = Localizer.T("AccessColDoorNo");
        MatrixSlotLabel.Text = Localizer.T("AccessColSlot");
        MatrixEnabledBox.Content = Localizer.T("AccessColEnabled");
        MatrixSetButton.Content = Localizer.T("Access.SetMatrix");
        MatrixRemoveButton.Content = Localizer.T("Access.RemoveMatrix");
        ElevatorRelayNoLabel.Text = Localizer.T("AccessColElevatorNo");
        ElevatorRelayIdLabel.Text = Localizer.T("AccessColRelayId");
        RelayAddButton.Content = Localizer.T("Access.AddElevatorRelay");
        RelayDeleteButton.Content = Localizer.T("Access.DeleteElevatorRelay");
        RelayClearButton.Content = Localizer.T("Access.ClearRelayName");

        // §374 刷卡記錄筆數上限與匯出前檢查
        EventsDaysLabel.Text = Localizer.T("AccessColDays");
        EventsCommentBox.Content = Localizer.T("AccessColComment");
        EventsLimitLabel.Text = Localizer.T("AccessColLimit");
        EventsApplyButton.Content = Localizer.T("Access.Apply");

        // §378 版面重設計：導覽標題、搜尋列與空狀態，以及補齊的 5 頁表單
        NavTitleText.Text = Localizer.T("Access.Title");
        NavSubtitleText.Text = Localizer.T("Access.NavSubtitle");
        SearchLabel.Text = Localizer.T("Access.SearchHint");
        EmptyText.Text = Localizer.T("Access.EmptyHint");
        DoorElevatorNoLabel.Text = Localizer.T("AccessColCode");
        ReaderDoorLabel.Text = Localizer.T("AccessColDoor");
        ReaderOpenSecLabel.Text = Localizer.T("AccessColOpenSec");
        ReaderWatchLabel.Text = Localizer.T("AccessColWatchSeconds");
        ReaderPinLabel.Text = Localizer.T("AccessColPin");
        ReaderSaveButton.Content = Localizer.T("Access.ReaderSave");
        ReaderPinSaveButton.Content = Localizer.T("Access.PinSave");
        ReaderPinClearButton.Content = Localizer.T("Access.PinClear");
        SwitchTimeLabel.Text = Localizer.T("AccessColSwitchTime");
        SwitchModeLabel.Text = Localizer.T("AccessColCardMode");
        SwitchWeekdayLabel.Text = Localizer.T("AccessColWeekdayMask");
        SwitchEnabledBox.Content = Localizer.T("AccessColEnabled");
        SwitchCardAddButton.Content = Localizer.T("Access.Add");
        SwitchCardUpdateButton.Content = Localizer.T("Access.Update");
        SwitchCardDeleteButton.Content = Localizer.T("Access.Delete");
        ModesDeviceLabel.Text = Localizer.T("AccessColDevice");
        ModesDirectionLabel.Text = Localizer.T("AccessColDirection");
        ModesCardModeLabel.Text = Localizer.T("AccessColCardMode");
        ModesCompareLabel.Text = Localizer.T("AccessColCompareMode");
        ModesPasswordBox.Content = Localizer.T("AccessColPassword");
        ModesFloorBox.Content = Localizer.T("AccessColFloor");
        ModesSaveButton.Content = Localizer.T("Access.ModesSave");
        CalZoneLabel.Text = Localizer.T("AccessColZone");
        CalNameLabel.Text = Localizer.T("AccessColName");
        CalTypeLabel.Text = Localizer.T("AccessColZoneType");
        CalAddButton.Content = Localizer.T("Access.AddTimezone");
        CalDeleteButton.Content = Localizer.T("Access.DeleteTimezone");
        CalSetTypeButton.Content = Localizer.T("Access.SetZoneType");
        PermCardLabel.Text = Localizer.T("AccessColCardNo");
        PermDoorLabel.Text = Localizer.T("AccessColDoor");
        PermAllowedBox.Content = Localizer.T("AccessColAllowed");
        PermSetButton.Content = Localizer.T("Access.PermSet");
        PermRevokeButton.Content = Localizer.T("Access.PermRevoke");

        // §379 右側抽屜與記錄查詢／異常偵測／備份表單
        DrawerTitleText.Text = Localizer.T("Access.DrawerTitle");
        RecDaysLabel.Text = Localizer.T("AccessColDays");
        RecLimitLabel.Text = Localizer.T("AccessColLimit");
        RecCardLabel.Text = Localizer.T("AccessColCardNo");
        RecGrantedLabel.Text = Localizer.T("AccessColGranted");
        RecApplyButton.Content = Localizer.T("Access.Apply");
        AnomalyEnabledBox.Content = Localizer.T("Access.AnomalyAuto");
        AnomalyIntervalLabel.Text = Localizer.T("AccessColInterval");
        AnomalyDaysLabel.Text = Localizer.T("AccessColDays");
        AnomalyThresholdLabel.Text = Localizer.T("AccessColThreshold");
        AnomalySaveButton.Content = Localizer.T("Access.AnomalySave");
        AnomalyRunButton.Content = Localizer.T("Access.AnomalyRun");
        MaintExportButton.Content = Localizer.T("Access.BackupExport");
        MaintSnapshotButton.Content = Localizer.T("Access.BackupSnapshot");

        // §380 出勤接收排程與備份匯入／回滾
        MaintImportDryRunButton.Content = Localizer.T("Access.ImportDryRun");
        MaintImportButton.Content = Localizer.T("Access.ImportRun");
        MaintRollbackButton.Content = Localizer.T("Access.RollbackSnapshot");
        FormatPickLabel.Text = Localizer.T("AccessColFormatName");
        FormatNameLabel.Text = Localizer.T("AccessColName");
        FormatDelimiterLabel.Text = Localizer.T("AccessColDelimiter");
        FormatOrderLabel.Text = Localizer.T("AccessColFieldOrder");
        FormatDateLabel.Text = Localizer.T("AccessColDateFormat");
        FormatDefaultBox.Content = Localizer.T("AccessColDefault");
        FormatSaveButton.Content = Localizer.T("Access.FormatSave");
        FormatDeleteButton.Content = Localizer.T("Access.FormatDelete");
        SchedPickLabel.Text = Localizer.T("AccessColSchedule");
        SchedDeviceLabel.Text = Localizer.T("AccessColDevice");
        SchedFormatLabel.Text = Localizer.T("AccessColFormatName");
        SchedIntervalLabel.Text = Localizer.T("AccessColIntervalMinutes");
        SchedEnabledBox.Content = Localizer.T("AccessColEnabled");
        SchedSaveButton.Content = Localizer.T("Access.SchedSave");
        SchedDeleteButton.Content = Localizer.T("Access.SchedDelete");
        SchedRunButton.Content = Localizer.T("Access.SchedRun");

        // §381 卡片展延與報表每日日期檔
        CardExtendLabel.Text = Localizer.T("AccessColExtendDays");
        CardExtendButton.Content = Localizer.T("Access.ExtendCard");
        ReportDaysLabel.Text = Localizer.T("AccessColDays");
        ReportExportButton.Content = Localizer.T("Access.ReportDailyExport");

        // §382 卡片 CSV 匯入與模擬判定／解碼
        CardCsvButton.Content = Localizer.T("Access.CardCsvImport");
        ToolCardLabel.Text = Localizer.T("AccessColCardNo");
        ToolDoorLabel.Text = Localizer.T("AccessColDoor");
        ToolAtLabel.Text = Localizer.T("AccessColTime");
        ToolRawLabel.Text = Localizer.T("AccessColRaw");
        ToolEvalButton.Content = Localizer.T("Access.ToolEval");
        ToolDecodeButton.Content = Localizer.T("Access.ToolDecode");

        // §383 卡片批次與即時監看
        CardBatchEnableButton.Content = Localizer.T("Access.BatchEnable");
        CardBatchDisableButton.Content = Localizer.T("Access.BatchDisable");
        CardBatchDeleteButton.Content = Localizer.T("Access.BatchDelete");
        MonitorToggleButton.Content = Localizer.T("Access.MonitorStart");
        MonitorStatusText.Text = string.Empty;

        // §384 報表欄位、匯入模式與監看間隔
        ReportColsLabel.Text = Localizer.T("AccessColReportCols");
        MaintModeLabel.Text = Localizer.T("AccessColImportMode");
        MonitorIntervalLabel.Text = Localizer.T("AccessColIntervalSeconds");
        MonitorApplyButton.Content = Localizer.T("Access.Apply");

        // §385 時段區段與假日類型
        CalDaysLabel.Text = Localizer.T("AccessColWeekdayMask");
        CalStartLabel.Text = Localizer.T("AccessColFromTime");
        CalEndLabel.Text = Localizer.T("AccessColToTime");
        CalSegSaveButton.Content = Localizer.T("Access.SegSave");
        CalHolidayKindLabel.Text = Localizer.T("AccessColHolidayKind");
        CalHolidayKindButton.Content = Localizer.T("Access.HolidayKindSet");
        CalSegmentsLabel.Text = Localizer.T("AccessColSegments");
    }

    private void BuildNav()
    {
        NavHost.Children.Clear();
        _navButtons.Clear();
        _navGroupButtons.Clear();
        _navGroupTitles.Clear();
        _collapsedNavGroups.Clear();
        if (_store is not null)
        {
            // §391 摺疊狀態持久化：開窗沿用上次存在 app_settings 的群組代號。
            foreach (var id in AccessPageCatalog.ReadNavCollapsed(_store))
            {
                _collapsedNavGroups.Add(id);
            }
        }
        foreach (var groupKey in new[]
                 {
                     AccessPageCatalog.GroupOverviewPeople,
                     AccessPageCatalog.GroupReadersRules,
                     AccessPageCatalog.GroupEventsMaintenance,
                 })
        {
            // §390 群組標題可摺疊：點標題收合／展開該組頁面，提示文字走三語。
            // §391 標題改為可聚焦按鈕：Tab 可到、Enter／Space 觸發 Click（比照 Web 的 role="button" tabindex="0"）。
            var title = new Button
            {
                Content = Localizer.T(groupKey),
                Tag = groupKey,
                Style = (Style)FindResource("NavGroupTitle"),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = Localizer.T("Access.NavGroupToggleHint"),
            };
            title.Click += OnNavGroupTitleClicked;
            _navGroupTitles[groupKey] = title;
            NavHost.Children.Add(title);

            var groupButtons = new List<Button>();
            foreach (var page in AccessPageCatalog.Pages.Where(p => p.GroupKey == groupKey))
            {
                var button = new Button
                {
                    Content = Localizer.T(page.TitleKey),
                    Tag = page.Id,
                    Style = (Style)FindResource("NavButton"),
                };
                button.Click += OnNavClicked;
                _navButtons.Add(button);
                groupButtons.Add(button);
                NavHost.Children.Add(button);
            }
            _navGroupButtons[groupKey] = groupButtons;
            ApplyNavGroupCollapsed(groupKey);
        }
        if (NavHintText is not null)
        {
            // §392 鍵盤提示也掛 tooltip：與群組標題的 Access.NavGroupToggleHint 一起提示操作方式。
            NavHintText.Text = Localizer.T("Access.NavKeyboardHint");
            NavHintText.ToolTip = Localizer.T("Access.NavKeyboardHint");
        }
    }

    /// <summary>群組標題摺疊（§390）：點標題收合／展開該組頁面按鈕，與 Web 的 aria-expanded 對應；§391 改按鈕 Click 並寫回 app_settings。</summary>
    private void OnNavGroupTitleClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string groupKey })
        {
            var id = AccessPageCatalog.NavGroupId(groupKey);
            if (!_collapsedNavGroups.Add(id))
            {
                _collapsedNavGroups.Remove(id);
            }
            ApplyNavGroupCollapsed(groupKey);
            SaveNavCollapsed();
        }
    }

    /// <summary>寫回群組摺疊狀態（§391）：存進 app_settings 的 access.navCollapsed。</summary>
    private void SaveNavCollapsed()
    {
        if (_store is not null)
        {
            AccessPageCatalog.SaveNavCollapsed(_store, _collapsedNavGroups);
        }
    }

    /// <summary>套用群組摺疊（§390）：標題前綴 ▾／▸ 並切換該組按鈕的可見性。</summary>
    private void ApplyNavGroupCollapsed(string groupKey)
    {
        var collapsed = _collapsedNavGroups.Contains(AccessPageCatalog.NavGroupId(groupKey));
        if (_navGroupTitles.TryGetValue(groupKey, out var title))
        {
            title.Content = (collapsed ? "▸ " : "▾ ") + Localizer.T(groupKey);
        }
        if (_navGroupButtons.TryGetValue(groupKey, out var buttons))
        {
            foreach (var button in buttons)
            {
                button.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    private void OnNavClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id })
        {
            ShowPage(id);
        }
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => ShowPage(_currentPage);

    private void OnFullScreenClicked(object sender, RoutedEventArgs e) => SetFullScreen(!_isFullScreen);

    /// <summary>
    /// §417 全螢幕 ↔ 可調整大小的視窗。全螢幕＝<see cref="WindowStyle.None"/> ＋
    /// <see cref="ResizeMode.NoResize"/> ＋ <see cref="WindowState.Maximized"/>：只設 Maximized
    /// 會留著標題列、工作列也露出來，看起來是「最大化」不是「全畫面」。先設 Normal 再設
    /// Maximized，否則有些情況下直接切 Maximized 不會覆蓋整個螢幕；離開全螢幕時還原成一般視窗，
    /// 尺寸與位置沿用 §404 <c>WindowFit.ClampToWorkArea</c> 夾好的工作區範圍。
    /// </summary>
    private void SetFullScreen(bool fullScreen)
    {
        if (_isFullScreen == fullScreen)
        {
            return;
        }

        _isFullScreen = fullScreen;
        if (fullScreen)
        {
            if (WindowStyle != WindowStyle.None)
            {
                _restoreWindowStyle = WindowStyle;
            }

            if (ResizeMode != ResizeMode.NoResize)
            {
                _restoreResizeMode = ResizeMode;
            }

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = _restoreWindowStyle;
            ResizeMode = _restoreResizeMode;
            WindowState = WindowState.Normal;
        }

        UpdateFullScreenButton();
    }

    private void UpdateFullScreenButton()
    {
        FullScreenButton.Content = _isFullScreen
            ? Localizer.T("Main.ExitFullScreen")
            : Localizer.T("Main.FullScreen");
        FullScreenButton.ToolTip = _isFullScreen
            ? Localizer.T("Main.ExitFullScreenTip")
            : Localizer.T("Main.FullScreenTip");
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void ShowPage(string id)
    {
        _currentPage = id;
        var page = AccessPageCatalog.Pages.FirstOrDefault(p => p.Id == id);
        if (page is not null && _collapsedNavGroups.Remove(AccessPageCatalog.NavGroupId(page.GroupKey)))
        {
            ApplyNavGroupCollapsed(page.GroupKey);
            SaveNavCollapsed();
        }
        HeadingText.Text = page is null ? Localizer.T("Access.Title") : Localizer.T(page.TitleKey);
        PageSubtitleText.Text = page is null ? string.Empty : Localizer.T(page.GroupKey);
        SearchBox.Text = string.Empty;
        if (id != "monitor")
        {
            StopMonitor();
        }
        foreach (var button in _navButtons)
        {
            button.Background = string.Equals(button.Tag as string, id, StringComparison.Ordinal) ? NavActive : NavIdle;
        }

        if (_store is null)
        {
            PageGrid.ItemsSource = null;
            EmptyText.Visibility = Visibility.Visible;
            FilterCountText.Text = string.Empty;
            StatusText.Text = Localizer.T("Access.NoStore");
            return;
        }

        UpdateEditors(id);
        try
        {
            var table = AccessPageCatalog.Load(_store, id);
            PageGrid.ItemsSource = table.DefaultView;
            EmptyText.Visibility = table.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ApplyGridFilter();
            StatusText.Text = table.Rows.Count == 0
                ? Localizer.T("Access.Empty")
                : string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Status"), table.Rows.Count);
        }
        catch (Exception ex)
        {
            PageGrid.ItemsSource = null;
            EmptyText.Visibility = Visibility.Visible;
            FilterCountText.Text = string.Empty;
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.LoadFailed"), ex.Message);
        }
    }

    /// <summary>搜尋列變更（§378）：重新套用目前頁面的關鍵字過濾。</summary>
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyGridFilter();

    /// <summary>表格關鍵字過濾（§378）：對目前 DataView 的所有欄位做 LIKE 比對，並更新筆數徽章。</summary>
    private void ApplyGridFilter()
    {
        if (PageGrid.ItemsSource is not DataView view || view.Table is null)
        {
            FilterCountText.Text = string.Empty;
            return;
        }

        var text = SearchBox.Text?.Trim() ?? string.Empty;
        try
        {
            if (text.Length == 0)
            {
                view.RowFilter = string.Empty;
            }
            else
            {
                var escaped = text.Replace("'", "''");
                var clauses = view.Table.Columns.Cast<DataColumn>()
                    .Select(c => $"CONVERT([{c.ColumnName}], 'System.String') LIKE '%{escaped}%'");
                view.RowFilter = string.Join(" OR ", clauses);
            }
        }
        catch (Exception)
        {
            view.RowFilter = string.Empty;
        }

        FilterCountText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Access.FilterCount"),
            view.Count,
            view.Table.Rows.Count);
    }

    /// <summary>切換編輯表單（§363／§379）：只有對應頁面會顯示表單，全部收在右側抽屜裡。</summary>
    private void UpdateEditors(string id)
    {
        var page = AccessPageCatalog.Pages.FirstOrDefault(p => p.Id == id);
        CardEditor.Visibility = id == "cards" ? Visibility.Visible : Visibility.Collapsed;
        OverviewEditor.Visibility = id == "overview" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "overview" && _store is not null)
        {
            ReloadOverviewStats();
        }
        EmployeeEditor.Visibility = id == "employees" ? Visibility.Visible : Visibility.Collapsed;
        EmployeeExtraEditor.Visibility = id == "employees" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "employees" && _store is not null)
        {
            ReloadEmployeeExtras();
            ApplyEmployeeDateDefaults();
        }
        DeviceEditor.Visibility = id == "devices" ? Visibility.Visible : Visibility.Collapsed;
        DeviceExtraEditor.Visibility = id == "devices" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "devices" && _store is not null)
        {
            ReloadDeviceExtras();
        }
        if (id == "devices")
        {
            if (DeviceTransportBox.SelectedIndex < 0)
            {
                SelectComboTag(DeviceTransportBox, AccessDeviceRepository.TransportTcp);
            }
            if (DeviceBaudBox.SelectedIndex < 0)
            {
                SelectComboTag(DeviceBaudBox, AccessDeviceRepository.DefaultBaudRate.ToString(CultureInfo.InvariantCulture));
            }
            if (DeviceInterfaceBox.SelectedIndex < 0)
            {
                SelectComboTag(DeviceInterfaceBox, AccessDeviceRepository.InterfaceRs232);
            }
        }
        DoorEditor.Visibility = id == "doors" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "doors")
        {
            // §450：門禁 IO 角色與觸發器下拉預設第一項（（無）／第一個事件與動作）。
            EnsureComboSelection(DoorIoSensorBox);
            EnsureComboSelection(DoorIoExitBox);
            EnsureComboSelection(DoorIoLockBox);
            EnsureComboSelection(DoorIoAlarmBox);
            EnsureComboSelection(DoorIoBeepBox);
            EnsureComboSelection(DoorTriggerEventBox);
            EnsureComboSelection(DoorTriggerActionBox);
            EnsureComboSelection(DoorTriggerChannelBox);
        }
        TimeEditor.Visibility = id == "time" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "time")
        {
            TimeHolidayBox.SelectedDate ??= DateTime.Today;
        }
        PermissionGroupEditor.Visibility = id == "permission-groups" ? Visibility.Visible : Visibility.Collapsed;
        RulesEditor.Visibility = id == "rules" ? Visibility.Visible : Visibility.Collapsed;
        ElevatorEditor.Visibility = id == "elevator" ? Visibility.Visible : Visibility.Collapsed;
        AutoEditor.Visibility = id == "auto" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "auto")
        {
            FillTimeCombo(AutoStartBox, "08:00");
            FillTimeCombo(AutoEndBox, "18:00");
        }
        PeopleAdvancedEditor.Visibility = id == "people-advanced" ? Visibility.Visible : Visibility.Collapsed;
        PersonDoorEditor.Visibility = id == "people-advanced" ? Visibility.Visible : Visibility.Collapsed;
        VisitorEditor.Visibility = id == "visitors" ? Visibility.Visible : Visibility.Collapsed;
        VisitorExtraEditor.Visibility = id == "visitors" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "visitors" && _store is not null)
        {
            ReloadVisitorExtras();
        }
        ReservationEditor.Visibility = id == "visitors" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "visitors")
        {
            FillTimeCombo(ResFromTimeBox, "08:00");
            FillTimeCombo(ResToTimeBox, "18:00");
            ResFromBox.SelectedDate ??= DateTime.Today;
            ResToBox.SelectedDate ??= DateTime.Today.AddDays(1);
        }
        EmergencyEditor.Visibility = id == "emergency" ? Visibility.Visible : Visibility.Collapsed;
        EventsEditor.Visibility = id == "events" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "events" && _store is not null)
        {
            EventsDaysBox.Text = AccessPageCatalog.ReadEventsDays(_store).ToString(CultureInfo.InvariantCulture);
            EventsLimitBox.Text = AccessPageCatalog.ReadEventsLimit(_store).ToString(CultureInfo.InvariantCulture);
            EventsCommentBox.IsChecked = AccessPageCatalog.ReadEventsComment(_store);
            EventsHintText.Text = string.Empty;
        }
        if (id == "elevator" && _store is not null)
        {
            DoorElevatorDoorBox.ItemsSource = new AccessDoorRepository(_store).List();
            DoorElevatorDoorBox.DisplayMemberPath = "Name";
            DoorElevatorDoorBox.SelectedValuePath = "Id";
            EnsureComboSelection(DoorElevatorDoorBox);
        }
        if (id == "rules" && _store is not null)
        {
            var doors = new AccessDoorRepository(_store).List();
            LinkSourceBox.ItemsSource = doors;
            LinkSourceBox.DisplayMemberPath = "Name";
            LinkSourceBox.SelectedValuePath = "Id";
            EnsureComboSelection(LinkSourceBox);
            LinkTargetBox.ItemsSource = doors;
            LinkTargetBox.DisplayMemberPath = "Name";
            LinkTargetBox.SelectedValuePath = "Id";
            EnsureComboSelection(LinkTargetBox);
        }
        if (id == "doors" && _store is not null)
        {
            ReloadDoorIoExtras();
            DoorDeviceBox.ItemsSource = new AccessDeviceRepository(_store).List();
            DoorDeviceBox.DisplayMemberPath = "Name";
            DoorDeviceBox.SelectedValuePath = "Id";
            EnsureComboSelection(DoorDeviceBox);

            var cameraChoices = new List<AccessDoorChoice>
            {
                new(0, Localizer.T("Settings.AccessDoorCameraNone")),
            };
            cameraChoices.AddRange(new ChannelRepository(_store).List()
                .Select(c => new AccessDoorChoice(c.Id, c.Name)));
            DoorCameraBox.ItemsSource = cameraChoices;
            DoorCameraBox.DisplayMemberPath = nameof(AccessDoorChoice.Label);
            DoorCameraBox.SelectedValuePath = nameof(AccessDoorChoice.Id);
            DoorCameraBox.SelectedValue = 0L;

            var timeGroups = new AccessTimeRepository(_store).ListGroups();
            var timeChoices = new List<AccessDoorChoice>
            {
                new(0, Localizer.T("Settings.AccessDoorFreeAccessNone")),
            };
            timeChoices.AddRange(timeGroups.Select(g => new AccessDoorChoice(g.Id, g.Name)));
            DoorTimeGroupBox.ItemsSource = timeChoices.ToList();
            DoorTimeGroupBox.DisplayMemberPath = nameof(AccessDoorChoice.Label);
            DoorTimeGroupBox.SelectedValuePath = nameof(AccessDoorChoice.Id);
            DoorTimeGroupBox.SelectedValue = 0L;

            var freeChoices = new List<AccessDoorChoice>
            {
                new(0, Localizer.T("Settings.AccessDoorFreeAccessNone")),
            };
            freeChoices.AddRange(timeGroups.Select(g => new AccessDoorChoice(g.Id, g.Name)));
            DoorFreeAccessBox.ItemsSource = freeChoices;
            DoorFreeAccessBox.DisplayMemberPath = nameof(AccessDoorChoice.Label);
            DoorFreeAccessBox.SelectedValuePath = nameof(AccessDoorChoice.Id);
            DoorFreeAccessBox.SelectedValue = 0L;

            var autoChoices = new List<AccessDoorChoice>
            {
                new(0, Localizer.T("Settings.AccessDoorAutoOpenNone")),
            };
            autoChoices.AddRange(timeGroups.Select(g => new AccessDoorChoice(g.Id, g.Name)));
            DoorAutoOpenBox.ItemsSource = autoChoices;
            DoorAutoOpenBox.DisplayMemberPath = nameof(AccessDoorChoice.Label);
            DoorAutoOpenBox.SelectedValuePath = nameof(AccessDoorChoice.Id);
            DoorAutoOpenBox.SelectedValue = 0L;

            DoorAntiPassbackBox.ItemsSource = new[]
            {
                new AccessDoorModeChoice("off", Localizer.T("Settings.AccessDoorAntiPassbackOff")),
                new AccessDoorModeChoice("single", Localizer.T("Settings.AccessDoorAntiPassbackSingle")),
                new AccessDoorModeChoice("multi", Localizer.T("Settings.AccessDoorAntiPassbackMulti")),
            };
            DoorAntiPassbackBox.DisplayMemberPath = nameof(AccessDoorModeChoice.Label);
            DoorAntiPassbackBox.SelectedValuePath = nameof(AccessDoorModeChoice.Value);
            DoorAntiPassbackBox.SelectedValue = "off";
            DoorOpenSecondsBox.Text = AccessDoorRepository.DefaultOpenSeconds.ToString(CultureInfo.InvariantCulture);
            DoorRepeatCardBox.Text = "0";
            DoorCompareCardCheck.IsChecked = false;
            DoorCompareTimezoneCheck.IsChecked = false;
            DoorCompareValidityCheck.IsChecked = false;
        }
        if (id == "doors")
        {
            DoorDirectionBox.ItemsSource = new[] { "In", "Out" };
            DoorDirectionBox.SelectedIndex = 0;
        }
        if (id == "employees" && _store is not null)
        {
            EmployeeDeptBox.ItemsSource = new AccessEmployeeRepository(_store).ListDepartments();
            EmployeeDeptBox.DisplayMemberPath = "Name";
            EmployeeDeptBox.SelectedValuePath = "Id";
            EnsureComboSelection(EmployeeDeptBox);
        }

        // §378 補齊的 5 頁表單
        ReaderEditor.Visibility = id == "reader" ? Visibility.Visible : Visibility.Collapsed;
        ReaderExtraEditor.Visibility = id == "reader" ? Visibility.Visible : Visibility.Collapsed;
        SwitchCardEditor.Visibility = id == "switchcard" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "switchcard")
        {
            FillTimeCombo(SwitchTimeBox, "08:00");
        }
        ModesEditor.Visibility = id == "access-modes" ? Visibility.Visible : Visibility.Collapsed;
        TimeCalendarEditor.Visibility = id == "time-calendar" ? Visibility.Visible : Visibility.Collapsed;
        CardsPermissionsEditor.Visibility = id == "cards-permissions" ? Visibility.Visible : Visibility.Collapsed;
        CardFloorEditor.Visibility = id == "cards-permissions" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "cards-permissions" && _store is not null)
        {
            ReloadCardFloor();
        }
        if (id == "reader" && _store is not null)
        {
            ReaderDoorBox.ItemsSource = new AccessDoorRepository(_store).List();
            ReaderDoorBox.DisplayMemberPath = "Name";
            ReaderDoorBox.SelectedValuePath = "Id";
            EnsureComboSelection(ReaderDoorBox);
            ReloadReaderExtras();
        }
        if (id == "access-modes" && _store is not null)
        {
            ModesDeviceBox.ItemsSource = new AccessDeviceRepository(_store).List();
            ModesDeviceBox.DisplayMemberPath = "Name";
            ModesDeviceBox.SelectedValuePath = "Id";
            EnsureComboSelection(ModesDeviceBox);
        }
        if (id == "access-modes")
        {
            ModesDirectionBox.ItemsSource = AccessDeviceModesRules.DirectionModes;
            ModesCardModeBox.ItemsSource = AccessDeviceModesRules.CardModes;
            ModesCompareBox.ItemsSource = AccessDeviceModesRules.CompareModes;
            ModesDirectionBox.SelectedIndex = 0;
            ModesCardModeBox.SelectedIndex = 0;
            ModesCompareBox.SelectedIndex = 0;
        }
        if (id == "time-calendar" && _store is not null)
        {
            CalZoneBox.ItemsSource = new AccessTimeRepository(_store).ListTimezones();
            CalZoneBox.DisplayMemberPath = "Name";
            CalZoneBox.SelectedValuePath = "Id";
            EnsureComboSelection(CalZoneBox);
        }
        if (id == "time-calendar")
        {
            CalHolidayKindBox.ItemsSource = AccessHolidayKinds.All;
            CalHolidayKindBox.SelectedItem = AccessHolidayKinds.Holiday;
            FillTimeCombo(CalStartBox, "08:00");
            FillTimeCombo(CalEndBox, "18:00");
        }
        if (id == "reports" && _store is not null)
        {
            ReportColsBox.Text = AccessPageCatalog.ReadReportCols(_store);
        }
        if (id == "cards-permissions" && _store is not null)
        {
            PermCardBox.ItemsSource = new AccessCardRepository(_store).List();
            PermCardBox.DisplayMemberPath = "CardNo";
            PermCardBox.SelectedValuePath = "Id";
            EnsureComboSelection(PermCardBox);
            PermDoorBox.ItemsSource = new AccessDoorRepository(_store).List();
            PermDoorBox.DisplayMemberPath = "Name";
            PermDoorBox.SelectedValuePath = "Id";
            EnsureComboSelection(PermDoorBox);
        }

        // §379 記錄查詢／異常偵測／備份表單
        RecordsEditor.Visibility = id == "records-query" ? Visibility.Visible : Visibility.Collapsed;
        RecordsLoginEditor.Visibility = id == "records-query" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "records-query" && _store is not null)
        {
            ReloadLoginRecords();
        }
        AnomalyEditor.Visibility = id == "anomaly" ? Visibility.Visible : Visibility.Collapsed;
        MaintenanceEditor.Visibility = id == "maintenance" ? Visibility.Visible : Visibility.Collapsed;
        MaintExtraEditor.Visibility = id == "maintenance" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "maintenance" && _store is not null)
        {
            ReloadMaintExtras();
        }
        if (id == "records-query" && _store is not null)
        {
            RecDaysBox.Text = AccessPageCatalog.ReadRecordsDays(_store).ToString(CultureInfo.InvariantCulture);
            RecLimitBox.Text = AccessPageCatalog.ReadRecordsLimit(_store).ToString(CultureInfo.InvariantCulture);
            RecCardBox.Text = AccessPageCatalog.ReadRecordsCard(_store);
            RecGrantedBox.ItemsSource = new[] { "all", "true", "false" };
            RecGrantedBox.SelectedItem = AccessPageCatalog.ReadRecordsGranted(_store);
            EnsureComboSelection(RecGrantedBox);
        }
        if (id == "anomaly" && _store is not null)
        {
            var schedule = AccessAnomalySchedulePolicy.ReadSettings(new SettingsRepository(_store));
            AnomalyEnabledBox.IsChecked = schedule.Enabled;
            AnomalyIntervalBox.Text = schedule.IntervalHours.ToString(CultureInfo.InvariantCulture);
            AnomalyDaysBox.Text = schedule.Days.ToString(CultureInfo.InvariantCulture);
            AnomalyThresholdBox.Text = schedule.NotifyThreshold.ToString(CultureInfo.InvariantCulture);
        }

        // §380 出勤記錄接收排程表單
        AttendanceEditor.Visibility = id == "attendance-records" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "attendance-records" && _store is not null)
        {
            var formats = new AccessRecordFormatsRepository(_store).List();
            FormatPickBox.ItemsSource = formats;
            FormatPickBox.DisplayMemberPath = "Name";
            FormatPickBox.SelectedValuePath = "Id";
            EnsureComboSelection(FormatPickBox);
            SchedFormatBox.ItemsSource = formats;
            SchedFormatBox.DisplayMemberPath = "Name";
            SchedFormatBox.SelectedValuePath = "Id";
            EnsureComboSelection(SchedFormatBox);
            SchedDeviceBox.ItemsSource = new AccessDeviceRepository(_store).List();
            SchedDeviceBox.DisplayMemberPath = "Name";
            SchedDeviceBox.SelectedValuePath = "Id";
            EnsureComboSelection(SchedDeviceBox);
            var schedules = new AccessRecordSchedulesRepository(_store).List();
            SchedPickBox.ItemsSource = schedules;
            SchedPickBox.DisplayMemberPath = "Id";
            SchedPickBox.SelectedValuePath = "Id";
            EnsureComboSelection(SchedPickBox);
        }

        // §381 報表每日日期檔表單
        ReportsEditor.Visibility = id == "reports" ? Visibility.Visible : Visibility.Collapsed;

        // §382 模擬判定與解碼器表單
        ToolsEditor.Visibility = id == "tools" ? Visibility.Visible : Visibility.Collapsed;
        ToolsExtraEditor.Visibility = id == "tools" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "tools" && _store is not null)
        {
            ReloadToolExtras();
        }

        // §383 即時監看（輪詢本機 door_events）表單
        MonitorEditor.Visibility = id == "monitor" ? Visibility.Visible : Visibility.Collapsed;
        if (id == "monitor")
        {
            MonitorIntervalBox.Text = ((int)_monitorTimer.Interval.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }
        if (id == "maintenance")
        {
            MaintModeBox.ItemsSource = new[] { "overwrite", "skip", "addonly" };
            MaintModeBox.SelectedItem = "overwrite";
        }
        if (id == "tools" && _store is not null)
        {
            ToolDoorBox.ItemsSource = new AccessDoorRepository(_store).List();
            ToolDoorBox.DisplayMemberPath = "Name";
            ToolDoorBox.SelectedValuePath = "Id";
            EnsureComboSelection(ToolDoorBox);
        }

        // §379 右側抽屜：有任何可見表單才打開，標題帶目前頁名。
        var hasEditor = EditorHost.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible);
        EditorDrawer.Visibility = hasEditor ? Visibility.Visible : Visibility.Collapsed;
        DrawerTitleText.Text = page is null ? Localizer.T("Access.DrawerTitle") : Localizer.T(page.TitleKey);
    }

    /// <summary>§426 選擇控制器後帶入卡機表單預設：下一個可用位址與其餘欄位預設值。</summary>
    private void OnDoorDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _store is null || _suppressDoorDefaults || _currentPage != "doors")
        {
            return;
        }
        if (DoorDeviceBox.SelectedItem is not AccessDevice device)
        {
            return;
        }
        var doors = new AccessDoorRepository(_store).List().Where(d => d.DeviceId == device.Id).ToList();
        var nextAddress = doors.Count == 0 ? 1 : Math.Min(99, doors.Max(d => d.Address) + 1);
        DoorAddressBox.Text = nextAddress.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(DoorNameBox.Text))
        {
            DoorNameBox.Text = $"{device.Name}-{nextAddress:00}";
        }
        DoorDirectionBox.SelectedIndex = 0;
        DoorOpenSecondsBox.Text = AccessDoorRepository.DefaultOpenSeconds.ToString(CultureInfo.InvariantCulture);
        DoorCompareCardCheck.IsChecked = false;
        DoorCompareTimezoneCheck.IsChecked = false;
        DoorCompareValidityCheck.IsChecked = false;
        DoorCameraBox.SelectedValue = 0L;
        DoorTimeGroupBox.SelectedValue = 0L;
        DoorFreeAccessBox.SelectedValue = 0L;
        DoorAutoOpenBox.SelectedValue = 0L;
        DoorAntiPassbackBox.SelectedValue = "off";
        DoorRepeatCardBox.Text = "0";
    }

    /// <summary>選取表格列時把值帶進編輯表單（§363），讓「更新／刪除」有目標。</summary>
    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length == 0)
        {
            return;
        }

        if (_currentPage == "cards" && cells.Length >= 6)
        {
            CardNoBox.Text = cells[1]?.ToString() ?? string.Empty;
            CardNameBox.Text = cells[2]?.ToString() ?? string.Empty;
            CardEnabledBox.IsChecked = string.Equals(cells[5]?.ToString(), Localizer.T("Access.Yes"), StringComparison.Ordinal);
        }
        else if (_currentPage == "employees" && cells.Length >= 5)
        {
            EmployeeCardNoBox.Text = cells[1]?.ToString() ?? string.Empty;
            EmployeeEmpIdBox.Text = cells[2]?.ToString() ?? string.Empty;
            EmployeeNameBox.Text = cells[3]?.ToString() ?? string.Empty;
            // §475 部門欄是名稱不是 id：直接塞進 SelectedValue（SelectedValuePath=Id，long）會把 "" 轉 long 失敗
            // （FormatException，選到沒有部門的人員就整個事件處理爆掉）；改依名稱找回部門後再選 id。
            var deptName = cells[4]?.ToString() ?? string.Empty;
            var selectedDept = EmployeeDeptBox.Items.OfType<AccessDepartment>()
                .FirstOrDefault(d => string.Equals(d.Name, deptName, StringComparison.OrdinalIgnoreCase));
            EmployeeDeptBox.SelectedValue = selectedDept?.Id;
            if (_store is not null
                && long.TryParse(cells[0]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var selectedEmployeeId)
                && new AccessEmployeeRepository(_store).Get(selectedEmployeeId) is { } employee)
            {
                EmpPasswordBox.Text = string.IsNullOrEmpty(employee.Password) ? "1111" : employee.Password;
                EmpTimeGroupBox.Text = (employee.TimeGroupId ?? 0).ToString(CultureInfo.InvariantCulture);
                EmpIssueDateBox.SelectedDate = employee.IssueDate?.ToDateTime(TimeOnly.MinValue);
                EmpEnableDateBox.SelectedDate = employee.EnableDate?.ToDateTime(TimeOnly.MinValue);
                EmpDisableDateBox.SelectedDate = employee.DisableDate?.ToDateTime(TimeOnly.MinValue);
                EmpPhotoBox.Text = employee.PhotoPath ?? string.Empty;
                EmpEsdBox.Text = employee.EsdMode ?? string.Empty;
                ApplyEmployeeDateDefaults();
            }
        }
        else if (_currentPage == "devices" && cells.Length >= 6)
        {
            DeviceNameBox.Text = cells[1]?.ToString() ?? string.Empty;
            DeviceProtocolBox.Text = cells[2]?.ToString() ?? string.Empty;
            DeviceHostBox.Text = cells[3]?.ToString() ?? string.Empty;
            DevicePortBox.Text = cells[4]?.ToString() ?? string.Empty;
            DeviceEnabledBox.IsChecked = string.Equals(cells[5]?.ToString(), Localizer.T("Access.Yes"), StringComparison.Ordinal);
            if (_store is not null
                && long.TryParse(cells[0]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var selectedDeviceId)
                && new AccessDeviceRepository(_store).Get(selectedDeviceId) is { } selectedDevice)
            {
                SelectComboTag(DeviceTransportBox, selectedDevice.Transport);
                DeviceSerialPortBox.Text = selectedDevice.SerialPort ?? string.Empty;
                SelectComboTag(DeviceBaudBox, selectedDevice.BaudRate.ToString(CultureInfo.InvariantCulture));
                SelectComboTag(DeviceInterfaceBox, selectedDevice.InterfaceMode);
                DeviceStationBox.Text = selectedDevice.StationAddress.ToString(CultureInfo.InvariantCulture);
            }
        }
        else if (_currentPage == "elevator" && cells.Length >= 3 && _store is not null)
        {
            var kind = cells[0]?.ToString();
            if (long.TryParse(cells[1]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var elevatorId))
            {
                if (string.Equals(kind, Localizer.T("AccessKindElevator"), StringComparison.Ordinal))
                {
                    var elevator = new AccessElevatorRepository(_store).GetElevator(elevatorId);
                    ElevatorNoBox.Text = elevator?.ElevatorNo ?? string.Empty;
                    ElevatorNameBox.Text = elevator?.Name ?? string.Empty;
                    ElevatorAccessBox.Text = elevator?.Access ?? string.Empty;
                    ElevatorUploadBox.Text = elevator?.UploadCode ?? string.Empty;
                }
                else if (string.Equals(kind, Localizer.T("AccessKindFloorRelay"), StringComparison.Ordinal))
                {
                    RelayIdBox.Text = elevatorId.ToString(CultureInfo.InvariantCulture);
                    RelayNameBox.Text = cells[2]?.ToString() ?? string.Empty;
                }
                else if (string.Equals(kind, Localizer.T("AccessKindDoorElevator"), StringComparison.Ordinal))
                {
                    DoorElevatorDoorBox.SelectedValue = elevatorId;
                    DoorElevatorNoBox.Text = cells[3]?.ToString() ?? string.Empty;
                }
                else if (string.Equals(kind, Localizer.T("AccessKindElevatorRelay"), StringComparison.Ordinal))
                {
                    ElevatorRelayIdBox.Text = elevatorId.ToString(CultureInfo.InvariantCulture);
                    ElevatorRelayNoBox.Text = cells[2]?.ToString() ?? string.Empty;
                }
            }
        }
        else if (_currentPage == "auto" && cells.Length >= 3 && _store is not null)
        {
            var kind = cells[0]?.ToString();
            if (long.TryParse(cells[1]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var autoId))
            {
                if (string.Equals(kind, Localizer.T("AccessKindAutoClass"), StringComparison.Ordinal))
                {
                    var item = new AccessAutoClassRepository(_store).Get(autoId);
                    AutoClassCodeBox.Text = item?.ClassCode ?? string.Empty;
                    AutoStartBox.Text = item?.StartTime ?? string.Empty;
                    AutoEndBox.Text = item?.EndTime ?? string.Empty;
                    AutoWeekdayBox.Text = item?.WeekdayMask.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                    AutoEnabledBox.IsChecked = item?.Enabled ?? true;
                }
                else if (string.Equals(kind, Localizer.T("AccessKindAlarmTimezone"), StringComparison.Ordinal))
                {
                    var zone = new AccessAlarmTimezoneRepository(_store).Get(autoId);
                    TzNoBox.Text = zone?.TzNo.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                    TzData1Box.Text = zone?.TzData1 ?? string.Empty;
                    TzData2Box.Text = zone?.TzData2 ?? string.Empty;
                    TzDurationBox.Text = zone?.Duration.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                }
            }
        }
        else if (_currentPage == "people-advanced" && cells.Length >= 3 && _store is not null)
        {
            var kind = cells[0]?.ToString();
            if (long.TryParse(cells[1]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                && string.Equals(kind, Localizer.T("AccessKindBlock"), StringComparison.Ordinal))
            {
                var blockId = SelectedId();
                if (blockId is { } bid && new AccessBlockCardRepository(_store).Get(bid) is { } block)
                {
                    BlockStartBox.Text = block.StartCard;
                    BlockEndBox.Text = block.EndCard;
                    BlockEnabledBox.IsChecked = block.Enabled;
                }
            }
            else if (string.Equals(kind, Localizer.T("AccessKindPersonDoor"), StringComparison.Ordinal))
            {
                PersonDoorCardBox.Text = cells[1]?.ToString() ?? string.Empty;
                PersonDoorNoBox.Text = cells[2]?.ToString() ?? string.Empty;
                PersonDoorModeBox.Text = cells[3]?.ToString() ?? string.Empty;
            }
            else if (string.Equals(kind, Localizer.T("AccessKindDuress"), StringComparison.Ordinal))
            {
                DuressCardBox.Text = cells[1]?.ToString() ?? string.Empty;
            }
        }
        else if (_currentPage == "visitors" && cells.Length >= 6 && _store is not null)
        {
            if (string.Equals(cells[0]?.ToString(), Localizer.T("AccessKindReservation"), StringComparison.Ordinal))
            {
                ResNameBox.Text = cells[2]?.ToString() ?? string.Empty;
                ResCompanyBox.Text = cells[3]?.ToString() ?? string.Empty;
                ResHostBox.Text = cells[4]?.ToString() ?? string.Empty;
                if (SelectedIdAt(1) is { } reservationId
                    && new AccessVisitorReservationRepository(_store).Get(reservationId) is { } reservation)
                {
                    ResIdNumberBox.Text = reservation.IdNumber;
                    var resFromLocal = reservation.ScheduledFromUtc.ToLocalTime();
                    var resToLocal = reservation.ScheduledToUtc.ToLocalTime();
                    ResFromBox.SelectedDate = resFromLocal.Date;
                    ResFromTimeBox.Text = resFromLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
                    ResToBox.SelectedDate = resToLocal.Date;
                    ResToTimeBox.Text = resToLocal.ToString("HH:mm", CultureInfo.InvariantCulture);
                }
            }
            else
            {
                VisitorNameBox.Text = cells[2]?.ToString() ?? string.Empty;
                VisitorCompanyBox.Text = cells[3]?.ToString() ?? string.Empty;
                VisitorHostBox.Text = cells[4]?.ToString() ?? string.Empty;
                VisitorCardBox.Text = cells[5]?.ToString() ?? string.Empty;
                if (SelectedIdAt(1) is { } visitorId && new AccessVisitorCardRepository(_store).Get(visitorId, DateTime.UtcNow) is { } visitor)
                {
                    VisitorIdNumberBox.Text = visitor.IdNumber;
                    VisitorEscortBox.Text = visitor.Escort;
                    VisitorNoteBox.Text = visitor.Note;
                }
            }
        }
        else if (_currentPage == "switchcard" && cells.Length >= 4 && _store is not null)
        {
            SwitchTimeBox.Text = cells[1]?.ToString() ?? string.Empty;
            SwitchModeBox.Text = cells[2]?.ToString() ?? string.Empty;
            SwitchEnabledBox.IsChecked = string.Equals(cells[3]?.ToString(), Localizer.T("Access.Yes"), StringComparison.Ordinal);
            if (SelectedId() is { } switchId && new AccessSwitchCardRepository(_store).Get(switchId) is { } item)
            {
                SwitchWeekdayBox.Text = item.WeekdayMask.ToString(CultureInfo.InvariantCulture);
            }
        }
        else if (_currentPage == "time-calendar" && cells.Length >= 3 && _store is not null)
        {
            CalNameBox.Text = cells[1]?.ToString() ?? string.Empty;
            CalTypeBox.Text = cells[2]?.ToString() ?? string.Empty;
            if (SelectedId() is { } zoneId)
            {
                CalZoneBox.SelectedValue = zoneId;
            }
        }
        else if (_currentPage == "permission-groups" && cells.Length >= 3)
        {
            GroupNameBox.Text = cells[1]?.ToString() ?? string.Empty;
            GroupCodeBox.Text = cells[2]?.ToString() ?? string.Empty;
        }
        else if (_currentPage == "doors" && cells.Length >= 6)
        {
            _suppressDoorDefaults = true;
            try
            {
                if (long.TryParse(cells[1]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var deviceId))
                {
                    DoorDeviceBox.SelectedValue = deviceId;
                }
                DoorAddressBox.Text = cells[2]?.ToString() ?? string.Empty;
                DoorNameBox.Text = cells[3]?.ToString() ?? string.Empty;
                DoorDirectionBox.SelectedItem = cells[4]?.ToString();
                DoorEnabledBox.IsChecked = string.Equals(cells[5]?.ToString(), Localizer.T("Access.Yes"), StringComparison.Ordinal);
                if (_store is not null
                    && long.TryParse(cells[0]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var doorId)
                    && new AccessDoorRepository(_store).Get(doorId) is { } door)
                {
                    DoorCameraBox.SelectedValue = door.CameraChannelId is { } cameraId ? (long)cameraId : 0L;
                    DoorOpenSecondsBox.Text = door.OpenSeconds.ToString(CultureInfo.InvariantCulture);
                    DoorCompareCardCheck.IsChecked = door.CompareCard;
                    DoorCompareTimezoneCheck.IsChecked = door.CompareTimezone;
                    DoorCompareValidityCheck.IsChecked = door.CompareValidity;
                    DoorTimeGroupBox.SelectedValue = door.TimeGroupId ?? 0L;
                    DoorFreeAccessBox.SelectedValue = door.FreeAccessGroupId ?? 0L;
                    DoorAutoOpenBox.SelectedValue = door.AutoOpenGroupId ?? 0L;
                    DoorAntiPassbackBox.SelectedValue = door.AntiPassbackMode;
                    DoorRepeatCardBox.Text = door.RepeatCardSeconds.ToString(CultureInfo.InvariantCulture);
                    // §450：選取門時帶入該門的 IO 角色與觸發器清單。
                    LoadDoorIoSelection((int)doorId);
                }
            }
            finally
            {
                _suppressDoorDefaults = false;
            }
        }
    }

    /// <summary>目前選取列第 <paramref name="index"/> 欄的編號（§368：Kind 在前面的頁面用 1）；沒選取回 null。</summary>
    private long? SelectedIdAt(int index)
    {
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length <= index)
        {
            return null;
        }
        return long.TryParse(cells[index]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>訪客頁目前選取列是訪客卡（不是預約）時才回傳編號（§368）。</summary>
    private long? SelectedVisitorCardId()
    {
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length == 0)
        {
            return null;
        }
        if (string.Equals(cells[0]?.ToString(), Localizer.T("AccessKindReservation"), StringComparison.Ordinal))
        {
            return null;
        }
        return SelectedIdAt(1);
    }

    /// <summary>訪客頁目前選取列是預約時才回傳編號（§368）。</summary>
    private long? SelectedReservationId()
    {
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length == 0)
        {
            return null;
        }
        if (!string.Equals(cells[0]?.ToString(), Localizer.T("AccessKindReservation"), StringComparison.Ordinal))
        {
            return null;
        }
        return SelectedIdAt(1);
    }

    /// <summary>套用刷卡記錄筆數上限（§374）：驗 1–500 後寫入 app_settings 並重新載入。</summary>
    private void OnEventsApplyClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (!int.TryParse(EventsDaysBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            || days < AccessPageCatalog.MinEventsDays
            || days > AccessPageCatalog.MaxEventsDays)
        {
            StatusText.Text = Localizer.T("Access.BadDays");
            return;
        }
        if (!int.TryParse(EventsLimitBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            || value < AccessPageCatalog.MinEventsLimit
            || value > AccessPageCatalog.MaxEventsLimit)
        {
            StatusText.Text = Localizer.T("Access.BadLimit");
            return;
        }
        AccessPageCatalog.SaveEventsDays(_store, days);
        AccessPageCatalog.SaveEventsComment(_store, EventsCommentBox.IsChecked == true);
        var saved = AccessPageCatalog.SaveEventsLimit(_store, value);
        ShowPage(_currentPage);
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), saved);
    }

    private void OnEmergencyTriggerClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmEmergency"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var scope = string.IsNullOrWhiteSpace(EmergencyScopeBox.Text) ? "all" : EmergencyScopeBox.Text.Trim();
            long? groupId = long.TryParse(EmergencyGroupBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;
            var (id, created) = new AccessEmergencyRepository(_store).Trigger(scope, groupId, "desktop", null, DateTime.UtcNow);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T(created ? "Access.EmergencyTriggered" : "Access.EmergencyAlready"),
                id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnEmergencyReleaseClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmRelease"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var released = new AccessEmergencyRepository(_store).ReleaseActive(null, DateTime.UtcNow);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Cleared"), released);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnResAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (!TryResolveReservationTime(ResFromBox, ResFromTimeBox, out var from)
            || !TryResolveReservationTime(ResToBox, ResToTimeBox, out var to))
        {
            StatusText.Text = Localizer.T("Access.BadTime");
            return;
        }
        try
        {
            var id = new AccessVisitorReservationRepository(_store).Add(
                ResNameBox.Text.Trim(),
                NullIfEmpty(ResCompanyBox.Text),
                NullIfEmpty(ResHostBox.Text),
                NullIfEmpty(ResIdNumberBox.Text),
                null,
                from,
                to);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnResConvertClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedReservationId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectReservation");
            return;
        }
        try
        {
            var converted = new AccessVisitorReservationRepository(_store).Convert(id, NullIfEmpty(ResCardBox.Text), createCard: true);
            ShowPage(_currentPage);
            StatusText.Text = converted is { } result
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.ReservationConverted"), result.CardNo)
                : Localizer.T("Access.ReservationConvertFailed");
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnResCancelClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedReservationId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectReservation");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessVisitorReservationRepository(_store).Cancel(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnResDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedReservationId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectReservation");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessVisitorReservationRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private static bool TryParseLocalTime(string? text, out DateTime utc)
    {
        if (DateTime.TryParseExact(
                text?.Trim(),
                new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out var local))
        {
            utc = local.ToUniversalTime();
            return true;
        }
        utc = default;
        return false;
    }

    /// <summary>目前選取列的編號（第一欄）；沒選取回 null。</summary>
    private long? SelectedId()
    {
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length == 0)
        {
            return null;
        }
        return long.TryParse(cells[0]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    private void OnCardAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessCardRepository(_store).Add(
                CardNoBox.Text.Trim(),
                CardNameBox.Text.Trim(),
                null,
                null,
                CardEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnCardUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            var repo = new AccessCardRepository(_store);
            var existing = repo.Get(id);
            repo.Update(
                id,
                CardNoBox.Text.Trim(),
                CardNameBox.Text.Trim(),
                existing?.ValidFromUtc,
                existing?.ValidToUtc,
                CardEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnCardDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessCardRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnEmployeeAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessEmployeeRepository(_store).Add(
                EmployeeCardNoBox.Text.Trim(),
                EmployeeNameBox.Text.Trim(),
                null,
                NullIfEmpty(EmployeeEmpIdBox.Text),
                EmployeeDeptBox.SelectedValue as long?,
                PickerDate(EmpIssueDateBox),
                PickerDate(EmpEnableDateBox),
                PickerDate(EmpDisableDateBox));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnEmployeeUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            var repo = new AccessEmployeeRepository(_store);
            var existing = repo.Get(id);
            repo.Update(
                id,
                EmployeeCardNoBox.Text.Trim(),
                EmployeeNameBox.Text.Trim(),
                existing?.Password,
                NullIfEmpty(EmployeeEmpIdBox.Text),
                EmployeeDeptBox.SelectedValue as long?,
                existing?.IssueDate,
                existing?.EnableDate,
                existing?.DisableDate,
                existing?.TimeGroupId,
                existing?.PhotoPath,
                existing?.EsdMode);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>
    /// §473 匯入人員基本資料 CSV（相容原廠 Pongee 匯出格式：Big5 或 UTF-8、Name,ID,Password,EmpID,Department,
    /// PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID）。
    /// 同卡號已存在就更新（空白欄位保留原值），部門不存在自動建立，ClassID 對不到時間區群組就留未指定。
    /// </summary>
    private void OnEmployeeImportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV (*.csv)|*.csv|所有檔案 (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var parsed = AccessEmployeeCsv.ParseFile(dialog.FileName);
            var repo = new AccessEmployeeRepository(_store);
            var departments = repo.ListDepartments()
                .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);
            var groupIds = new AccessTimeRepository(_store).ListGroups().Select(g => g.Id).ToHashSet();
            var existingByCard = repo.List()
                .GroupBy(e => e.CardNo, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var added = 0;
            var updated = 0;
            var skipped = 0;
            var errors = parsed.Errors.Count;
            foreach (var row in parsed.Rows)
            {
                try
                {
                    long? departmentId = null;
                    if (row.Department.Length > 0)
                    {
                        if (!departments.TryGetValue(row.Department, out var depId))
                        {
                            depId = repo.AddDepartment(row.Department);
                            departments[row.Department] = depId;
                        }

                        departmentId = depId;
                    }

                    long? timeGroupId = row.ClassId is { } classId && groupIds.Contains(classId) ? classId : null;
                    if (existingByCard.TryGetValue(row.CardNo, out var existing))
                    {
                        repo.Update(
                            existing.Id,
                            row.CardNo,
                            row.Name,
                            row.Password ?? existing.Password,
                            row.EmpId.Length > 0 ? row.EmpId : existing.EmpId,
                            departmentId ?? existing.DepartmentId,
                            row.IssueDate ?? existing.IssueDate,
                            row.EnableDate ?? existing.EnableDate,
                            row.DisableDate ?? existing.DisableDate,
                            timeGroupId ?? existing.TimeGroupId,
                            row.PhotoPath ?? existing.PhotoPath,
                            existing.EsdMode);
                        updated++;
                    }
                    else
                    {
                        var id = repo.Add(
                            row.CardNo,
                            row.Name,
                            row.Password,
                            row.EmpId,
                            departmentId,
                            row.IssueDate,
                            row.EnableDate,
                            row.DisableDate,
                            timeGroupId,
                            row.PhotoPath);
                        existingByCard[row.CardNo] = repo.Get(id)!;
                        added++;
                    }
                }
                catch (ArgumentException)
                {
                    errors++;
                }
            }

            if (parsed.TooMany)
            {
                // 超過列數上限：已匯入的前 MaxRows 列仍保留，其餘沒匯入，計一筆錯誤提醒。
                errors++;
            }

            ShowPage(_currentPage);
            StatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Access.EmployeeCsvImported"),
                added,
                updated,
                skipped,
                errors);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>§473 匯出人員基本資料成原廠相容 CSV（Big5、CRLF、原廠表頭與日期 yyyy/M/d）。</summary>
    private void OnEmployeeExportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"employees_{DateTime.Now:yyyyMMdd}.csv",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var count = AccessEmployeeCsv.WriteFile(dialog.FileName, new AccessEmployeeRepository(_store).List());
            StatusText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Access.EmployeeCsvExported"),
                count,
                dialog.FileName);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnEmployeeDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessEmployeeRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static int ParseInt(string? text, int fallback)
        => int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    private void OnDeviceAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var transport = string.Equals(ComboTag(DeviceTransportBox), AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
                ? AccessDeviceRepository.TransportSerial
                : AccessDeviceRepository.TransportTcp;
            var serialPort = string.IsNullOrWhiteSpace(DeviceSerialPortBox.Text) ? null : DeviceSerialPortBox.Text.Trim();
            var baudRate = ParseInt(ComboTag(DeviceBaudBox), AccessDeviceRepository.DefaultBaudRate);
            var interfaceMode = ComboTag(DeviceInterfaceBox) ?? AccessDeviceRepository.InterfaceRs232;
            var stationAddress = ParseInt(DeviceStationBox.Text, 0);
            var id = new AccessDeviceRepository(_store).Add(
                DeviceNameBox.Text.Trim(),
                DeviceHostBox.Text.Trim(),
                ParseInt(DevicePortBox.Text, 4001),
                string.IsNullOrWhiteSpace(DeviceProtocolBox.Text) ? "pongee_tcp" : DeviceProtocolBox.Text.Trim(),
                enabled: DeviceEnabledBox.IsChecked == true,
                transport: transport,
                serialPort: serialPort,
                baudRate: baudRate,
                interfaceMode: interfaceMode,
                stationAddress: stationAddress);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnDeviceUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            var repo = new AccessDeviceRepository(_store);
            var existing = repo.Get(id);
            repo.Update(
                id,
                DeviceNameBox.Text.Trim(),
                DeviceHostBox.Text.Trim(),
                ParseInt(DevicePortBox.Text, existing?.Port ?? 4001),
                string.IsNullOrWhiteSpace(DeviceProtocolBox.Text) ? existing?.Protocol ?? "pongee_tcp" : DeviceProtocolBox.Text.Trim(),
                existing?.PollMs ?? 500,
                existing?.TimeoutMs ?? 2000,

                DeviceEnabledBox.IsChecked == true,
                string.Equals(ComboTag(DeviceTransportBox), AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
                    ? AccessDeviceRepository.TransportSerial
                    : AccessDeviceRepository.TransportTcp,
                string.IsNullOrWhiteSpace(DeviceSerialPortBox.Text) ? existing?.SerialPort : DeviceSerialPortBox.Text.Trim(),
                ParseInt(ComboTag(DeviceBaudBox), existing?.BaudRate ?? AccessDeviceRepository.DefaultBaudRate),
                existing?.DataBits ?? AccessDeviceRepository.DefaultDataBits,
                existing?.Parity ?? AccessDeviceRepository.DefaultParity,
                existing?.StopBits ?? AccessDeviceRepository.DefaultStopBits,
                ComboTag(DeviceInterfaceBox) ?? existing?.InterfaceMode ?? AccessDeviceRepository.InterfaceRs232,
                ParseInt(DeviceStationBox.Text, existing?.StationAddress ?? 0));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnDeviceDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessDeviceRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    /// <summary>
    /// §450 門禁 IO 對應：把五個角色下拉與觸發器下拉填上目前 IO 通道（第一項「（無）」代表清除）。
    /// </summary>
    private void ReloadDoorIoExtras()
    {
        if (_store is null || DoorIoSensorBox is null)
        {
            return;
        }

        var channels = new IoRepository(_store).ListChannels();
        foreach (var box in new[]
                 {
                     DoorIoSensorBox, DoorIoExitBox, DoorIoLockBox, DoorIoAlarmBox, DoorIoBeepBox, DoorTriggerChannelBox,
                 })
        {
            var previous = (box.SelectedItem as ComboBoxItem)?.Tag as int?;
            box.Items.Clear();
            box.Items.Add(new ComboBoxItem { Content = Localizer.T("Access.IoNone"), Tag = 0 });
            foreach (var channel in channels)
            {
                box.Items.Add(new ComboBoxItem
                {
                    Content = $"{channel.Direction} {channel.Name}（#{channel.Id}）",
                    Tag = channel.Id,
                });
            }

            box.SelectedIndex = 0;
            if (previous is int prev && prev > 0)
            {
                foreach (var item in box.Items.OfType<ComboBoxItem>())
                {
                    if (item.Tag is int itemChannelId && itemChannelId == prev)
                    {
                        box.SelectedItem = item;
                        break;
                    }
                }
            }
        }

        DoorTriggerEventBox.ItemsSource = AccessIoTriggerRepository.EventTypes;
        DoorTriggerActionBox.ItemsSource = AccessIoTriggerRepository.Actions;
        if (DoorTriggerEventBox.SelectedIndex < 0 && DoorTriggerEventBox.Items.Count > 0)
        {
            DoorTriggerEventBox.SelectedIndex = 0;
        }

        if (DoorTriggerActionBox.SelectedIndex < 0 && DoorTriggerActionBox.Items.Count > 0)
        {
            DoorTriggerActionBox.SelectedIndex = 0;
        }

        ReloadDoorTriggerList(SelectedId() is { } id ? (int)id : null);
    }

    /// <summary>§450 選取一扇門時，把 <c>access_door_io_links</c> 的角色與該門觸發器帶進表單。</summary>
    private void LoadDoorIoSelection(int doorId)
    {
        if (_store is null || DoorIoSensorBox is null)
        {
            return;
        }

        var links = new AccessDoorIoRepository(_store).ListByDoor(doorId)
            .Where(static l => l.IoChannelId is not null)
            .ToDictionary(static l => l.Role, static l => l);

        SelectIoChannel(DoorIoSensorBox, links.GetValueOrDefault("door_sensor")?.IoChannelId);
        SelectIoChannel(DoorIoExitBox, links.GetValueOrDefault("exit_button")?.IoChannelId);
        SelectIoChannel(DoorIoLockBox, links.GetValueOrDefault("lock_relay")?.IoChannelId);
        SelectIoChannel(DoorIoAlarmBox, links.GetValueOrDefault("alarm_relay")?.IoChannelId);
        SelectIoChannel(DoorIoBeepBox, links.GetValueOrDefault("reader_beep")?.IoChannelId);
        DoorIoActiveLowCheck.IsChecked = links.GetValueOrDefault("door_sensor")?.ActiveLow == true
            || links.GetValueOrDefault("exit_button")?.ActiveLow == true;
        DoorIoPulseBox.Text = (links.GetValueOrDefault("lock_relay")?.PulseSeconds ?? 0).ToString(CultureInfo.InvariantCulture);
        ReloadDoorTriggerList(doorId);
    }

    private static void SelectIoChannel(ComboBox box, int? channelId)
    {
        box.SelectedIndex = 0;
        if (channelId is not int id)
        {
            return;
        }

        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is int value && value == id)
            {
                box.SelectedItem = item;
                return;
            }
        }
    }

    private static int? SelectedIoChannel(ComboBox box)
        => (box.SelectedItem as ComboBoxItem)?.Tag is int id && id > 0 ? id : null;

    /// <summary>§450 套用門的 IO 角色：有選通道就 Set、沒選就 Delete（一次寫五個角色）。</summary>
    private void OnDoorIoApplyClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        if (SelectedId() is not { } doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }

        try
        {
            var repo = new AccessDoorIoRepository(_store);
            var activeLow = DoorIoActiveLowCheck.IsChecked == true;
            var pulse = ParseInt(DoorIoPulseBox.Text, 0);
            var roles = new (string Role, ComboBox Box)[]
            {
                ("door_sensor", DoorIoSensorBox),
                ("exit_button", DoorIoExitBox),
                ("lock_relay", DoorIoLockBox),
                ("alarm_relay", DoorIoAlarmBox),
                ("reader_beep", DoorIoBeepBox),
            };
            foreach (var (role, box) in roles)
            {
                if (SelectedIoChannel(box) is int channelId)
                {
                    repo.Set((int)doorId, role, ioPortId: null, ioChannelId: channelId, activeLow: activeLow, pulseSeconds: pulse);
                }
                else
                {
                    repo.Delete((int)doorId, role);
                }
            }

            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.IoRoleSaved"), doorId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>§450 清除門的全部 IO 角色。</summary>
    private void OnDoorIoClearClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        if (SelectedId() is not { } doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }

        var repo = new AccessDoorIoRepository(_store);
        foreach (var role in AccessDoorIoRepository.Roles)
        {
            repo.Delete((int)doorId, role);
        }

        LoadDoorIoSelection((int)doorId);
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.IoRoleCleared"), doorId);
    }

    /// <summary>§450 重新載入該門（或全部）的觸發器清單。</summary>
    private void ReloadDoorTriggerList(int? doorId)
    {
        if (_store is null || DoorTriggerList is null)
        {
            return;
        }

        _doorTriggers.Clear();
        _doorTriggers.AddRange(new AccessIoTriggerRepository(_store).ListByDoor(doorId));
        DoorTriggerList.ItemsSource = _doorTriggers
            .Select(t => $"#{t.Id} {t.Name}：{t.EventType} → {t.Action} ch{t.IoChannelId?.ToString(CultureInfo.InvariantCulture) ?? "-"} "
                         + $"pulse {t.PulseSeconds}s delay {t.DelayMs}ms cooldown {t.CooldownSec}s {(t.Enabled ? "ON" : "OFF")}")
            .ToList();
    }

    /// <summary>§450 新增門的觸發器（驗證交給 <see cref="AccessIoTriggerRepository"/>，錯誤顯示在狀態列）。</summary>
    private void OnDoorTriggerAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        if (SelectedId() is not { } doorId)
        {
            StatusText.Text = Localizer.T("Access.TriggerNeedDoor");
            return;
        }

        if (SelectedIoChannel(DoorTriggerChannelBox) is not int channelId)
        {
            StatusText.Text = Localizer.T("Access.TriggerNeedChannel");
            return;
        }

        try
        {
            var id = new AccessIoTriggerRepository(_store).Add(
                string.IsNullOrWhiteSpace(DoorTriggerNameBox.Text) ? "trigger" : DoorTriggerNameBox.Text.Trim(),
                doorId,
                DoorTriggerEventBox.SelectedItem as string ?? AccessIoTriggerRepository.EventTypes[0],
                DoorTriggerActionBox.SelectedItem as string ?? AccessIoTriggerRepository.Actions[0],
                ioPortId: null,
                ioChannelId: channelId,
                pulseSeconds: ParseInt(DoorTriggerPulseBox.Text, 0),
                delayMs: ParseInt(DoorTriggerDelayBox.Text, 0),
                cooldownSec: ParseInt(DoorTriggerCooldownBox.Text, 0),
                enabled: DoorTriggerEnabledCheck.IsChecked == true);
            ReloadDoorTriggerList((int)doorId);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.TriggerSaved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>§450 更新選取的觸發器。</summary>
    private void OnDoorTriggerUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || DoorTriggerList.SelectedIndex < 0
            || DoorTriggerList.SelectedIndex >= _doorTriggers.Count)
        {
            StatusText.Text = Localizer.T("Access.TriggerPick");
            return;
        }

        var trigger = _doorTriggers[DoorTriggerList.SelectedIndex];
        if (SelectedIoChannel(DoorTriggerChannelBox) is not int channelId)
        {
            StatusText.Text = Localizer.T("Access.TriggerNeedChannel");
            return;
        }

        try
        {
            new AccessIoTriggerRepository(_store).Update(
                trigger.Id,
                string.IsNullOrWhiteSpace(DoorTriggerNameBox.Text) ? trigger.Name : DoorTriggerNameBox.Text.Trim(),
                trigger.DoorId,
                DoorTriggerEventBox.SelectedItem as string ?? trigger.EventType,
                DoorTriggerActionBox.SelectedItem as string ?? trigger.Action,
                ioPortId: null,
                ioChannelId: channelId,
                pulseSeconds: ParseInt(DoorTriggerPulseBox.Text, 0),
                delayMs: ParseInt(DoorTriggerDelayBox.Text, 0),
                cooldownSec: ParseInt(DoorTriggerCooldownBox.Text, 0),
                enabled: DoorTriggerEnabledCheck.IsChecked == true);
            ReloadDoorTriggerList(SelectedId() is { } doorId ? (int)doorId : null);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.TriggerSaved"), trigger.Id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>§450 刪除選取的觸發器。</summary>
    private void OnDoorTriggerDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || DoorTriggerList.SelectedIndex < 0
            || DoorTriggerList.SelectedIndex >= _doorTriggers.Count)
        {
            StatusText.Text = Localizer.T("Access.TriggerPick");
            return;
        }

        var trigger = _doorTriggers[DoorTriggerList.SelectedIndex];
        new AccessIoTriggerRepository(_store).Delete(trigger.Id);
        ReloadDoorTriggerList(SelectedId() is { } doorId ? (int)doorId : null);
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.TriggerDeleted"), trigger.Id);
    }

    /// <summary>§450 選取觸發器：欄位帶入該筆設定。</summary>
    private void OnDoorTriggerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DoorTriggerList is null || DoorTriggerList.SelectedIndex < 0
            || DoorTriggerList.SelectedIndex >= _doorTriggers.Count)
        {
            return;
        }

        var trigger = _doorTriggers[DoorTriggerList.SelectedIndex];
        DoorTriggerNameBox.Text = trigger.Name;
        DoorTriggerEventBox.SelectedItem = trigger.EventType;
        DoorTriggerActionBox.SelectedItem = trigger.Action;
        SelectIoChannel(DoorTriggerChannelBox, trigger.IoChannelId);
        DoorTriggerPulseBox.Text = trigger.PulseSeconds.ToString(CultureInfo.InvariantCulture);
        DoorTriggerDelayBox.Text = trigger.DelayMs.ToString(CultureInfo.InvariantCulture);
        DoorTriggerCooldownBox.Text = trigger.CooldownSec.ToString(CultureInfo.InvariantCulture);
        DoorTriggerEnabledCheck.IsChecked = trigger.Enabled;
    }

    private void OnDoorAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            if (DoorDeviceBox.SelectedValue is not long deviceId)
            {
                StatusText.Text = Localizer.T("Access.SelectDevice");
                return;
            }
            var id = new AccessDoorRepository(_store).Add(
                deviceId,
                ParseInt(DoorAddressBox.Text, 0),
                DoorNameBox.Text.Trim(),
                DoorDirectionBox.SelectedItem as string ?? "In",
                DoorEnabledBox.IsChecked == true,
                DoorCompareCardCheck.IsChecked == true,
                DoorCompareTimezoneCheck.IsChecked == true,
                DoorCompareValidityCheck.IsChecked == true,
                SelectedDoorGroupId(DoorTimeGroupBox),
                SelectedDoorGroupId(DoorFreeAccessBox),
                ParseInt(DoorOpenSecondsBox.Text, AccessDoorRepository.DefaultOpenSeconds),
                SelectedDoorCameraId(),
                SelectedDoorGroupId(DoorAutoOpenBox),
                DoorAntiPassbackBox.SelectedValue as string ?? "off",
                ParseInt(DoorRepeatCardBox.Text, 0));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>卡機表單目前選的攝影機頻道（§411）；0＝不綁定。</summary>
    private int? SelectedDoorCameraId()
        => DoorCameraBox.SelectedValue is long cameraId && cameraId > 0 ? (int)cameraId : null;

    /// <summary>卡機表單目前選的時段群組（§411）；0＝不綁定。</summary>
    private static long? SelectedDoorGroupId(ComboBox box)
        => box.SelectedValue is long groupId && groupId > 0 ? groupId : null;

    private void OnDoorUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            var repo = new AccessDoorRepository(_store);
            var existing = repo.Get(id);
            repo.Update(
                id,
                ParseInt(DoorAddressBox.Text, existing?.Address ?? 0),
                DoorNameBox.Text.Trim(),
                DoorDirectionBox.SelectedItem as string ?? existing?.DefaultDirection ?? "In",
                DoorEnabledBox.IsChecked == true,
                DoorCompareCardCheck.IsChecked == true,
                DoorCompareTimezoneCheck.IsChecked == true,
                DoorCompareValidityCheck.IsChecked == true,
                SelectedDoorGroupId(DoorTimeGroupBox),
                SelectedDoorGroupId(DoorFreeAccessBox),
                ParseInt(DoorOpenSecondsBox.Text, existing?.OpenSeconds ?? AccessDoorRepository.DefaultOpenSeconds),
                SelectedDoorCameraId(),
                existing?.ClockOffsetSeconds ?? 0,
                SelectedDoorGroupId(DoorAutoOpenBox),
                DoorAntiPassbackBox.SelectedValue as string ?? existing?.AntiPassbackMode ?? "off",
                ParseInt(DoorRepeatCardBox.Text, existing?.RepeatCardSeconds ?? 0));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnDoorDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessDoorRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnTimeAddGroupClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessTimeRepository(_store).AddGroup(TimeNameBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnTimeDeleteGroupClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || SelectedTimeRow(Localizer.T("AccessKindTimeGroup")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessTimeRepository(_store).DeleteGroup(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnTimeAddTimezoneClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessTimeRepository(_store).AddTimezone(TimeNameBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnTimeDeleteTimezoneClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || SelectedTimeRow(Localizer.T("AccessKindTimezone")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessTimeRepository(_store).DeleteTimezone(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnTimeAddHolidayClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        DateOnly day;
        if (TimeHolidayBox.SelectedDate is { } pickedDate)
        {
            day = DateOnly.FromDateTime(pickedDate);
        }
        else if (!DateOnly.TryParse(TimeHolidayBox.Text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out day))
        {
            StatusText.Text = Localizer.T("Access.BadHoliday");
            return;
        }
        try
        {
            var id = new AccessTimeRepository(_store).AddHoliday(day);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnTimeDeleteHolidayClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || SelectedTimeRow(Localizer.T("AccessKindHoliday")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessTimeRepository(_store).DeleteHoliday(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnDuressSetClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessDuressCodeRepository(_store).Set(DuressCardBox.Text.Trim(), DuressCodeBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnDuressDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessDuressCodeRepository(_store).Delete(DuressCardBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), DuressCardBox.Text.Trim());
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnBlockAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessBlockCardRepository(_store).Add(
                BlockStartBox.Text.Trim(),
                BlockEndBox.Text.Trim(),
                BlockEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnBlockUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindBlock")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectBlock");
            return;
        }
        try
        {
            new AccessBlockCardRepository(_store).Update(
                id,
                BlockStartBox.Text.Trim(),
                BlockEndBox.Text.Trim(),
                BlockEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnBlockDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindBlock")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectBlock");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessBlockCardRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnPersonDoorAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessPersonDoorRepository(_store).Add(
                PersonDoorCardBox.Text.Trim(),
                NullIfEmpty(PersonDoorNoBox.Text),
                NullIfEmpty(PersonDoorModeBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnPersonDoorUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindPersonDoor")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectPersonDoor");
            return;
        }
        try
        {
            new AccessPersonDoorRepository(_store).Update(
                id,
                PersonDoorCardBox.Text.Trim(),
                NullIfEmpty(PersonDoorNoBox.Text),
                NullIfEmpty(PersonDoorModeBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnPersonDoorDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindPersonDoor")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectPersonDoor");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessPersonDoorRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnPersonDoorClearClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var cleared = new AccessPersonDoorRepository(_store).ClearAll();
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Cleared"), cleared);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnVisitorIssueClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var issued = new AccessVisitorCardRepository(_store).Issue(
                VisitorNameBox.Text.Trim(),
                NullIfEmpty(VisitorCompanyBox.Text),
                NullIfEmpty(VisitorHostBox.Text),
                NullIfEmpty(VisitorIdNumberBox.Text),
                NullIfEmpty(VisitorEscortBox.Text),
                NullIfEmpty(VisitorNoteBox.Text),
                NullIfEmpty(VisitorCardBox.Text),
                DateTime.UtcNow,
                DateTime.UtcNow.AddDays(1),
                createCard: true,
                doorIds: VisitorDoorsList.SelectedItems.OfType<AccessDoorChoice>().Select(static c => c.Id).ToList());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), issued.Id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnVisitorUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedVisitorCardId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectVisitorRow");
            return;
        }
        try
        {
            var repo = new AccessVisitorCardRepository(_store);
            var existing = repo.Get(id, DateTime.UtcNow);
            repo.Update(
                id,
                VisitorNameBox.Text.Trim(),
                NullIfEmpty(VisitorCompanyBox.Text),
                NullIfEmpty(VisitorHostBox.Text),
                NullIfEmpty(VisitorIdNumberBox.Text),
                NullIfEmpty(VisitorEscortBox.Text),
                NullIfEmpty(VisitorNoteBox.Text),
                NullIfEmpty(VisitorCardBox.Text),
                existing?.ValidFromUtc ?? DateTime.UtcNow,
                existing?.ValidToUtc ?? DateTime.UtcNow.AddDays(1));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnVisitorCheckInClicked(object sender, RoutedEventArgs e) => RunVisitorAction(static (repo, id) => repo.CheckIn(id));

    private void OnVisitorCheckOutClicked(object sender, RoutedEventArgs e) => RunVisitorAction(static (repo, id) => repo.CheckOut(id));

    private void OnVisitorRevokeClicked(object sender, RoutedEventArgs e) => RunVisitorAction(static (repo, id) => repo.Revoke(id));

    /// <summary>訪客狀態動作（§367）：報到／離場／撤銷共用同一段選列＋錯誤處理。</summary>
    private void RunVisitorAction(Func<AccessVisitorCardRepository, long, bool> action)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedVisitorCardId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectVisitorRow");
            return;
        }
        try
        {
            action(new AccessVisitorCardRepository(_store), id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnVisitorDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedVisitorCardId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectVisitorRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessVisitorCardRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnElevatorAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessElevatorRepository(_store).AddElevator(
                ElevatorNoBox.Text.Trim(),
                ElevatorNameBox.Text.Trim(),
                NullIfEmpty(ElevatorAccessBox.Text),
                NullIfEmpty(ElevatorUploadBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnElevatorUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindElevator")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectElevator");
            return;
        }
        try
        {
            new AccessElevatorRepository(_store).UpdateElevator(
                id,
                ElevatorNoBox.Text.Trim(),
                ElevatorNameBox.Text.Trim(),
                NullIfEmpty(ElevatorAccessBox.Text),
                NullIfEmpty(ElevatorUploadBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnElevatorDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindElevator")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectElevator");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessElevatorRepository(_store).DeleteElevator(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnRelaySetClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        var relayId = ParseInt(RelayIdBox.Text, -1);
        if (relayId < 0)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            new AccessElevatorRepository(_store).SetRelayName(relayId, NullIfEmpty(RelayNameBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), relayId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnDoorElevatorSetClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (DoorElevatorDoorBox.SelectedValue is not long doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectDoor");
            return;
        }
        try
        {
            new AccessElevatorRepository(_store).SetDoorElevator(doorId, NullIfEmpty(DoorElevatorNoBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), doorId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnAutoAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessAutoClassRepository(_store).Add(
                AutoClassCodeBox.Text.Trim(),
                AutoStartBox.Text.Trim(),
                AutoEndBox.Text.Trim(),
                ParseInt(AutoWeekdayBox.Text, 0),
                AutoEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnAutoUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindAutoClass")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectAutoClass");
            return;
        }
        try
        {
            new AccessAutoClassRepository(_store).Update(
                id,
                AutoClassCodeBox.Text.Trim(),
                AutoStartBox.Text.Trim(),
                AutoEndBox.Text.Trim(),
                ParseInt(AutoWeekdayBox.Text, 0),
                AutoEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnAutoDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindAutoClass")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectAutoClass");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessAutoClassRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnTzAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessAlarmTimezoneRepository(_store).Add(
                ParseInt(TzNoBox.Text, 0),
                TzData1Box.Text.Trim(),
                TzData2Box.Text.Trim(),
                ParseInt(TzDurationBox.Text, 0));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnTzUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindAlarmTimezone")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectTz");
            return;
        }
        try
        {
            new AccessAlarmTimezoneRepository(_store).Update(
                id,
                ParseInt(TzNoBox.Text, 0),
                TzData1Box.Text.Trim(),
                TzData2Box.Text.Trim(),
                ParseInt(TzDurationBox.Text, 0));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnTzDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedTimeRow(Localizer.T("AccessKindAlarmTimezone")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectTz");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessAlarmTimezoneRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnDrawerCloseClicked(object sender, RoutedEventArgs e) => EditorDrawer.Visibility = Visibility.Collapsed;

    /// <summary>批次處理目前表格（過濾後）的卡片編號（§383）。</summary>
    private List<long> VisibleCardIds()
    {
        var ids = new List<long>();
        if (PageGrid.ItemsSource is not DataView { Table: { } table })
        {
            return ids;
        }
        foreach (DataRowView row in PageGrid.ItemsSource)
        {
            if (long.TryParse(row.Row.ItemArray[0]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                ids.Add(id);
            }
        }
        return ids;
    }

    /// <summary>卡片批次啟用／停用／刪除（§383）：對目前表格列一次處理，先二次確認。</summary>
    private void RunCardBatch(Action<AccessCardRepository, long, AccessCard> action)
    {
        if (_store is null)
        {
            return;
        }
        var ids = VisibleCardIds();
        if (ids.Count == 0)
        {
            StatusText.Text = Localizer.T("Access.Empty");
            return;
        }
        if (MessageBox.Show(
                this,
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.ConfirmBatch"), ids.Count),
                Title,
                MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var repo = new AccessCardRepository(_store);
            foreach (var id in ids)
            {
                if (repo.Get(id) is { } card)
                {
                    action(repo, id, card);
                }
            }
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.BatchDone"), ids.Count);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>即時監看輪詢間隔（§384）：1–60 秒，直接改 timer 的 Interval。</summary>
    /// <summary>取代時間區時段（§385）：用一個時段（星期遮罩／起／迄）取代該時間區的區段清單。</summary>
    private void OnCalSegSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (CalZoneBox.SelectedValue is not long zoneId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        List<AccessTimeWindow> windows;
        if (!string.IsNullOrWhiteSpace(CalSegmentsBox.Text))
        {
            // §386 多段時段：mask,HH:mm,HH:mm;mask,HH:mm,HH:mm
            if (!TryParseSegments(CalSegmentsBox.Text, out windows))
            {
                StatusText.Text = Localizer.T("Access.BadClock");
                return;
            }
        }
        else
        {
            if (!TryParseClock(CalStartBox.Text, out var startMinute) || !TryParseClock(CalEndBox.Text, out var endMinute))
            {
                StatusText.Text = Localizer.T("Access.BadClock");
                return;
            }
            windows = [new AccessTimeWindow(ParseInt(CalDaysBox.Text, 127), startMinute, endMinute)];
        }
        try
        {
            new AccessTimeRepository(_store).SetSegments(zoneId, windows);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), zoneId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>設定假日類型（§385）：對表格選取的假日列套用 holiday／flexible。</summary>
    private void OnCalHolidayKindClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || SelectedTimeRow(Localizer.T("AccessKindHoliday")) is not { } holidayId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            var kind = CalHolidayKindBox.SelectedItem as string ?? AccessHolidayKinds.Holiday;
            new AccessTimeRepository(_store).SetHolidayKind(holidayId, kind);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), holidayId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>解析多段時段字串（§386）：mask,HH:mm,HH:mm;mask,HH:mm,HH:mm。</summary>
    private static bool TryParseSegments(string? text, out List<AccessTimeWindow> windows)
    {
        windows = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var cells = part.Split(',', StringSplitOptions.TrimEntries);
            if (cells.Length != 3
                || !int.TryParse(cells[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mask)
                || !TryParseClock(cells[1], out var start)
                || !TryParseClock(cells[2], out var end))
            {
                return false;
            }
            windows.Add(new AccessTimeWindow(mask, start, end));
        }
        return windows.Count > 0;
    }

    /// <summary>解析 HH:mm 成當日分鐘數（§385）。</summary>
    private static bool TryParseClock(string? text, out int minutes)
    {
        if (TimeOnly.TryParseExact(text?.Trim(), new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
        {
            minutes = (clock.Hour * 60) + clock.Minute;
            return true;
        }
        minutes = 0;
        return false;
    }

    private void OnMonitorApplyClicked(object sender, RoutedEventArgs e)
    {
        var seconds = ParseInt(MonitorIntervalBox.Text, 0);
        if (seconds < 1 || seconds > 60)
        {
            StatusText.Text = Localizer.T("Access.BadLimit");
            return;
        }
        _monitorTimer.Interval = TimeSpan.FromSeconds(seconds);
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.MonitorIntervalSet"), seconds);
    }

    /// <summary>匯入模式（§384）：overwrite／skip／addonly，不認識時退回 overwrite。</summary>
    private static AccessConfigImportMode ImportModeOf(object? selected)
    {
        var text = selected as string;
        return AccessConfigImportModes.TryParse(text, out var mode) ? mode : AccessConfigImportMode.Overwrite;
    }

    private void OnCardBatchEnableClicked(object sender, RoutedEventArgs e)
        => RunCardBatch(static (repo, id, card) => repo.Update(id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, true));

    private void OnCardBatchDisableClicked(object sender, RoutedEventArgs e)
        => RunCardBatch(static (repo, id, card) => repo.Update(id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, false));

    private void OnCardBatchDeleteClicked(object sender, RoutedEventArgs e)
        => RunCardBatch(static (repo, id, _) => repo.Delete(id));

    /// <summary>即時監看開關（§383）：桌面沒有 WebApi 位址，改用本機 door_events 每 2 秒輪詢新事件。</summary>
    private void OnMonitorToggleClicked(object sender, RoutedEventArgs e)
    {
        if (_monitorRunning)
        {
            StopMonitor();
            return;
        }
        if (_store is null)
        {
            return;
        }
        _monitorLastId = new DoorEventRepository(_store).MaxId();
        _monitorTimer.Tick -= OnMonitorTick;
        _monitorTimer.Tick += OnMonitorTick;
        _monitorTimer.Start();
        _monitorRunning = true;
        MonitorToggleButton.Content = Localizer.T("Access.MonitorStop");
        MonitorStatusText.Text = Localizer.T("Access.MonitorOn");
    }

    private void StopMonitor()
    {
        if (!_monitorRunning)
        {
            return;
        }
        _monitorTimer.Stop();
        _monitorRunning = false;
        if (MonitorToggleButton is not null)
        {
            MonitorToggleButton.Content = Localizer.T("Access.MonitorStart");
        }
        if (MonitorStatusText is not null)
        {
            MonitorStatusText.Text = Localizer.T("Access.MonitorOff");
        }
    }

    private void OnMonitorTick(object? sender, EventArgs e)
    {
        if (_store is null || !_monitorRunning || _currentPage != "monitor")
        {
            return;
        }
        if (PageGrid.ItemsSource is not DataView { Table: { } table })
        {
            return;
        }
        var events = new DoorEventRepository(_store).ListAfterId(_monitorLastId, 100);
        if (events.Count == 0)
        {
            return;
        }
        _monitorLastId = events.Max(static x => x.Id);
        var doors = new AccessDoorRepository(_store).List().ToDictionary(static d => d.Id, static d => d.Name);
        foreach (var item in events)
        {
            var row = table.NewRow();
            var cells = new object?[]
            {
                item.OccurredAtUtc,
                doors.TryGetValue(item.DoorId, out var doorName) ? doorName : item.DoorId.ToString(CultureInfo.InvariantCulture),
                item.CardId,
                item.Direction,
                item.Granted,
                item.Reason,
            };
            for (var i = 0; i < cells.Length && i < table.Columns.Count; i++)
            {
                row[i] = cells[i] switch
                {
                    null => string.Empty,
                    bool granted => Localizer.T(granted ? "Access.Yes" : "Access.No"),
                    DateTime at => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    var value => value.ToString() ?? string.Empty,
                };
            }
            table.Rows.InsertAt(row, 0);
        }
        EmptyText.Visibility = Visibility.Collapsed;
        MonitorStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.MonitorNew"), events.Count);
    }

    /// <summary>匯入卡片 CSV（§382）：解析後逐列新增，回報成功與錯誤列數。</summary>
    private void OnCardCsvImportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV (*.csv)|*.csv" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        try
        {
            var parsed = AccessCardCsv.Parse(File.ReadAllText(dialog.FileName));
            var repo = new AccessCardRepository(_store);
            var imported = 0;
            var skipped = 0;
            var errors = parsed.Errors.Count;
            foreach (var row in parsed.Rows)
            {
                try
                {
                    // §386 已存在的卡號略過（skip），不覆蓋既有設定。
                    if (repo.FindByCardNo(row.CardNo) is not null)
                    {
                        skipped++;
                        continue;
                    }
                    repo.Add(row.CardNo, row.Name, row.ValidFromUtc, row.ValidToUtc, row.Enabled);
                    imported++;
                }
                catch (ArgumentException)
                {
                    errors++;
                }
            }
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.CardCsvImported"), imported, skipped, errors);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>模擬刷卡判定（§382）：用 AccessDecision 對選定卡／門／時間算放行結果。</summary>
    private void OnToolEvalClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ToolDoorBox.SelectedValue is not long doorId)
        {
            ToolResultText.Text = Localizer.T("Access.SelectDoor");
            return;
        }
        try
        {
            var door = new AccessDoorRepository(_store).Get(doorId);
            if (door is null)
            {
                ToolResultText.Text = Localizer.T("Access.SelectDoor");
                return;
            }
            var card = new AccessCardRepository(_store).FindByCardNo(ToolCardBox.Text.Trim());
            var atUtc = TryParseLocalTime(ToolAtBox.Text, out var parsedAt) ? parsedAt : DateTime.UtcNow;
            var time = new AccessTimeRepository(_store);
            var windows = door.TimeGroupId is { } groupId ? time.ListWindowsForGroup(groupId) : null;
            var decision = AccessDecision.Evaluate(card, door, atUtc, windows, time.HolidaySet(), TimeSpan.Zero);
            ToolResultText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Access.ToolResult"),
                decision.Granted ? Localizer.T("Access.Yes") : Localizer.T("Access.No"),
                decision.ReasonCode);
        }
        catch (Exception ex)
        {
            ToolResultText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>解碼預覽（§382）：把貼上的控制器回應字串交給 PongeeRecordParser。</summary>
    private void OnToolDecodeClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var record = new HeliVMS.Devices.Pongee.PongeeRecordParser().Parse(ToolRawBox.Text ?? string.Empty);
            ToolResultText.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Access.ToolDecoded"),
                $"{record.CardId} parsed={record.Parsed} reason={record.Reason} marker={record.Marker} type={record.TypeCode} cap={record.CapacityCode}");
        }
        catch (Exception ex)
        {
            ToolResultText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private static string? ComboTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private static void SelectComboTag(ComboBox box, string? tag)
    {
        for (var i = 0; i < box.Items.Count; i++)
        {
            if (box.Items[i] is ComboBoxItem item
                && string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedIndex = i;
                return;
            }
        }
    }

    /// <summary>§422 下拉預設：沒有選取時自動選第一項，避免新增表單留空。</summary>
    private static void EnsureComboSelection(ComboBox box)
    {
        if (box.SelectedIndex < 0 && box.Items.Count > 0)
        {
            box.SelectedIndex = 0;
        }
    }

    /// <summary>§424 時間下拉：填入 00:00–23:30 每 30 分鐘選項（可編輯保留自訂輸入）。</summary>
    private static void FillTimeCombo(ComboBox box, string defaultText)
    {
        if (box.Items.Count == 0)
        {
            for (var minute = 0; minute < 24 * 60; minute += 30)
            {
                box.Items.Add($"{minute / 60:00}:{minute % 60:00}");
            }
        }
        if (string.IsNullOrWhiteSpace(box.Text))
        {
            box.Text = defaultText;
        }
    }

    private static DateOnly? PickerDate(DatePicker box)
        => box.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null;

    private static bool TryResolveReservationTime(DatePicker datePicker, ComboBox timeBox, out DateTime utc)
    {
        utc = default;
        if (datePicker.SelectedDate is not { } date || !TryParseClock(timeBox.Text, out var minuteOfDay))
        {
            return false;
        }
        var local = date.Date.AddMinutes(minuteOfDay);
        utc = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();
        return true;
    }

    /// <summary>控制器頁補充（§419）：parser、心跳失聯門檻、命令下發開關與命令面板。</summary>
    private void ReloadDeviceExtras()
    {
        if (_store is null)
        {
            return;
        }

        var settings = new SettingsRepository(_store);
        SelectComboTag(
            DevParserBox,
            AccessRecordParserSetting.IsStructured(settings.Get(AccessRecordParserSetting.Key))
                ? AccessRecordParserSetting.Structured
                : AccessRecordParserSetting.Raw);
        DevHeartbeatMissedBox.Items.Clear();
        foreach (var value in new[] { "1", "2", "3", "5", "10", "20" })
        {
            DevHeartbeatMissedBox.Items.Add(value);
        }
        DevHeartbeatMissedBox.Text = AccessHeartbeatPolicy.ReadMissedThreshold(_store)
            .ToString(CultureInfo.InvariantCulture);
        DevCommandDispatchCheck.IsChecked = AccessCommandDispatchPolicy.IsEnabled(_store);

        var current = DevCommandDeviceBox.SelectedValue;
        var devices = new AccessDeviceRepository(_store).List();
        DevCommandDeviceBox.ItemsSource = devices;
        DevCommandDeviceBox.DisplayMemberPath = "Name";
        DevCommandDeviceBox.SelectedValuePath = "Id";
        if (current is long id && devices.Any(d => d.Id == id))
        {
            DevCommandDeviceBox.SelectedValue = id;
        }
        else if (devices.Count > 0)
        {
            DevCommandDeviceBox.SelectedIndex = 0;
        }
    }

    /// <summary>工具頁補充（§419）：測試開門與可通行卡查詢的下拉清單。</summary>
    private void ReloadToolExtras()
    {
        if (_store is null)
        {
            return;
        }

        var doors = new AccessDoorRepository(_store).List();
        ToolTestDoorBox.ItemsSource = doors;
        ToolTestDoorBox.DisplayMemberPath = "Name";
        ToolTestDoorBox.SelectedValuePath = "Id";
        if (doors.Count > 0 && ToolTestDoorBox.SelectedIndex < 0)
        {
            ToolTestDoorBox.SelectedIndex = 0;
        }

        var deviceChoices = new List<AccessDoorChoice> { new(0, Localizer.T("Settings.InquiryAll")) };
        deviceChoices.AddRange(new AccessDeviceRepository(_store).List().Select(d => new AccessDoorChoice(d.Id, d.Name)));
        ToolInquiryDeviceBox.ItemsSource = deviceChoices;
        ToolInquiryDeviceBox.DisplayMemberPath = nameof(AccessDoorChoice.Label);
        ToolInquiryDeviceBox.SelectedValuePath = nameof(AccessDoorChoice.Id);
        ToolInquiryDeviceBox.SelectedValue = deviceChoices.Any(c => c.Id == (ToolInquiryDeviceBox.SelectedValue as long? ?? 0))
            ? ToolInquiryDeviceBox.SelectedValue
            : 0L;

        var groupChoices = new List<AccessDoorChoice> { new(0, Localizer.T("Settings.InquiryAll")) };
        groupChoices.AddRange(new AccessTimeRepository(_store).ListGroups().Select(g => new AccessDoorChoice(g.Id, g.Name)));
        ToolInquiryTimeGroupBox.ItemsSource = groupChoices;
        ToolInquiryTimeGroupBox.DisplayMemberPath = nameof(AccessDoorChoice.Label);
        ToolInquiryTimeGroupBox.SelectedValuePath = nameof(AccessDoorChoice.Id);
        ToolInquiryTimeGroupBox.SelectedValue = groupChoices.Any(c => c.Id == (ToolInquiryTimeGroupBox.SelectedValue as long? ?? 0))
            ? ToolInquiryTimeGroupBox.SelectedValue
            : 0L;
    }

    /// <summary>登入記錄（§419）：載入最近 50 筆 access_login_records。</summary>
    private void ReloadLoginRecords()
    {
        if (_store is null)
        {
            return;
        }

        var rows = new AccessDownloadJobRepository(_store).ListLoginRecords(null, 50)
            .Select(r => string.Format(
                CultureInfo.InvariantCulture,
                "{0}  {1}  {2}  {3}",
                r.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                r.CardNo,
                r.Direction,
                r.DoorNo is { } door ? door.ToString(CultureInfo.InvariantCulture) : "-"))
            .ToList();
        RecLoginList.ItemsSource = rows;
        RecLoginStatus.Text = rows.Count == 0
            ? Localizer.T("Settings.AccessLoginRecordsEmpty")
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessLoginRecordsCount"), rows.Count);
    }

    private void OnDevParserChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_store is null || !IsLoaded)
        {
            return;
        }

        var structured = string.Equals(ComboTag(DevParserBox), AccessRecordParserSetting.Structured, StringComparison.OrdinalIgnoreCase);
        new SettingsRepository(_store).Set(
            AccessRecordParserSetting.Key,
            structured ? AccessRecordParserSetting.Structured : AccessRecordParserSetting.Raw);
        StatusText.Text = structured
            ? Localizer.T("Settings.AccessParserStructured")
            : Localizer.T("Settings.AccessParserRaw");
    }

    private void OnDevHeartbeatMissedApplyClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        if (!int.TryParse(DevHeartbeatMissedBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var missed)
            || !AccessHeartbeatPolicy.IsValidMissedThreshold(missed))
        {
            DevHeartbeatMissedStatus.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        new SettingsRepository(_store).Set(AccessHeartbeatPolicy.MissedSettingKey, missed.ToString(CultureInfo.InvariantCulture));
        DevHeartbeatMissedStatus.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Settings.AccessHeartbeatMissedApplied"),
            missed);
    }

    private void OnDevCommandDispatchApplyClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        new SettingsRepository(_store).Set(
            AccessCommandDispatchPolicy.SettingKey,
            DevCommandDispatchCheck.IsChecked == true ? "1" : "0");
        DevCommandDispatchStatus.Text = Localizer.T("Settings.AccessCommandDispatchApplied");
    }

    /// <summary>控制器管理命令面板（§419，沿用 §260）：以 PongeeControllerCommands 送出命令。</summary>
    private async void OnDevCommandSendClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        if (DevCommandDeviceBox.SelectedValue is not long deviceId)
        {
            DevCommandStatus.Text = Localizer.T("Settings.AccessCommandNeedDevice");
            return;
        }

        if (!HeliVMS.Devices.Pongee.PongeeControllerCommands.TryParse(ComboTag(DevCommandKindBox), out var command))
        {
            DevCommandStatus.Text = Localizer.T("Settings.AccessCommandInvalid");
            return;
        }

        int? address = int.TryParse(DevCommandAddressBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var addr)
            ? addr
            : null;
        var value = string.IsNullOrWhiteSpace(DevCommandValueBox.Text) ? null : DevCommandValueBox.Text.Trim();
        var first = byte.TryParse(DevCommandFirstBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : (byte)0;
        var second = byte.TryParse(DevCommandSecondBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : (byte)0;
        var devices = new AccessDeviceRepository(_store);
        var service = new HeliVMS.Devices.Pongee.PongeeControllerCommandService(
            id =>
            {
                var device = devices.Get(id);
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
            DevCommandStatus.Text = Localizer.T("Settings.AccessTestBusy");
            var result = await service.SendAsync(deviceId, command, address, value, first, second);
            new AuditLogRepository(_store).Record(
                null,
                "access.controller.command",
                AuditCategories.Access,
                "access_device",
                deviceId,
                $"command={command} address={address ?? 0:00} outcome={result.Outcome} raw={result.RawResponse ?? "-"}");
            DevCommandStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessCommandResult"),
                result.Outcome,
                result.Message,
                result.RawResponse ?? "-");
        }
        catch (Exception ex)
        {
            DevCommandStatus.Text = ex.Message;
        }
    }

    /// <summary>測試開門（§419，沿用 §189）：選門＋選填原因，送出開門命令並寫稽核。</summary>
    private async void OnToolTestOpenClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        if (ToolTestDoorBox.SelectedValue is not long doorId)
        {
            ToolTestStatus.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        var reason = ToolTestReasonBox.Text.Trim();
        if (reason.Length > 200)
        {
            ToolTestStatus.Text = Localizer.T("Settings.AccessInvalid");
            return;
        }

        ToolTestStatus.Text = Localizer.T("Settings.AccessTestBusy");
        var doors = new AccessDoorRepository(_store);
        var devices = new AccessDeviceRepository(_store);
        var service = new HeliVMS.Devices.Pongee.PongeeDoorCommandService(
            id =>
            {
                var door = doors.Get(id);
                return door is null
                    ? null
                    : new HeliVMS.Devices.Pongee.PongeeDoorTarget(door.Id, door.Name, door.Enabled, door.DeviceId, door.Address, door.OpenSeconds);
            },
            id =>
            {
                var device = devices.Get(id);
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
            new AuditLogRepository(_store).Record(null, "access.door.open", AuditCategories.Access, "access_door", doorId, detail);
            ToolTestStatus.Text = result.Opened
                ? $"{result.Outcome}: {result.Message}{string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessOpenReverts"), result.OpenSeconds)}"
                : $"{result.Outcome}: {result.Message}";
        }
        catch (Exception ex)
        {
            ToolTestStatus.Text = ex.Message;
        }
    }

    /// <summary>可通行卡查詢（§419，沿用 §246）：唯讀反查控制器／時間區群組下的人員卡號。</summary>
    private void OnToolInquiryQueryClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }

        long? deviceId = ToolInquiryDeviceBox.SelectedValue is long d && d > 0 ? d : null;
        long? timeGroupId = ToolInquiryTimeGroupBox.SelectedValue is long g && g > 0 ? g : null;
        var result = new AccessReaderInquiryRepository(_store).Search(deviceId, timeGroupId, ToolInquiryCardBox.Text, 200);
        ToolInquiryList.ItemsSource = result.Rows
            .Select(r => $"{r.CardNo} | {r.EmployeeName ?? "—"} | {r.Mode} | {r.DoorName} (#{r.DoorAddress}) | {r.DeviceName}")
            .ToList();
        ToolInquiryStatus.Text = result.Truncated
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.InquiryTruncated"), result.Rows.Count)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.InquiryLoaded"), result.Rows.Count);
    }

    private void OnRecLoginRefreshClicked(object sender, RoutedEventArgs e) => ReloadLoginRecords();

    private sealed record AccessFloorRelayChoice(int RelayId, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record AccessCardFloorChoice(string CardNo, string Label)
    {
        public override string ToString() => Label;
    }

    private string SnapshotsDir() => Path.Combine(
        Path.GetDirectoryName(_store!.DatabasePath) ?? Path.GetTempPath(),
        Path.GetFileNameWithoutExtension(_store.DatabasePath) + "-snapshots");

    private static DateOnly? ParseOptionalDate(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        return value.Length == 0
            ? null
            : DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? parsed
                : null;
    }

    /// <summary>讀卡機頁補充（§420）：完整讀卡機參數與門密碼 1–8 載入。</summary>
    private void ReloadReaderExtras()
    {
        if (_store is null)
        {
            return;
        }

        var doorId = ReaderDoorBox.SelectedValue is long id ? id : 0;
        if (doorId == 0)
        {
            RpStatus.Text = Localizer.T("Settings.ReaderParamsNeedDoor");
            PinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }

        var p = new AccessReaderParamsRepository(_store).Get(doorId);
        if (p is null)
        {
            SelectComboTag(RpOpCardBox, "card_only");
            SelectComboTag(RpPollingBox, "0");
            SelectComboTag(RpConnectModeBox, "online");
            if (string.IsNullOrWhiteSpace(RpReaderTypeBox.Text))
            {
                EnsureComboSelection(RpReaderTypeBox);
            }
            RpStatus.Text = Localizer.T("Settings.ReaderParamsNeedDoor");
        }
        else
        {
            RpOpenSecBox.Text = p.OpenSecCode.ToString(CultureInfo.InvariantCulture);
            RpRepeatCardTimeBox.Text = p.RepeatCardTime.ToString(CultureInfo.InvariantCulture);
            RpTrialErrorBox.Text = p.TrialError.ToString(CultureInfo.InvariantCulture);
            RpAntiCollisionBox.Text = p.AntiCollision.ToString(CultureInfo.InvariantCulture);
            RpWatchSecondsBox.Text = p.WatchSeconds.ToString(CultureInfo.InvariantCulture);
            RpCardDigitsBox.Text = p.CardDigits.ToString(CultureInfo.InvariantCulture);
            RpChannelBox.Text = p.Channel.ToString(CultureInfo.InvariantCulture);
            RpUploadTimeoutMsBox.Text = p.UploadTimeoutMs.ToString(CultureInfo.InvariantCulture);
            RpRevTimeoutMsBox.Text = p.RevTimeoutMs.ToString(CultureInfo.InvariantCulture);
            RpAutoClearHoursBox.Text = p.AutoClearHours.ToString(CultureInfo.InvariantCulture);
            RpCardFormatBox.Text = p.CardFormat ?? string.Empty;
            RpCardSwitchTimezoneBox.Text = p.CardSwitchTimezone ?? string.Empty;
            RpIpPhoneBox.Text = p.IpPhone ?? string.Empty;
            RpIpAddressBox.Text = p.IpAddress ?? string.Empty;
            SelectComboTag(RpOpCardBox, p.OpCard);
            SelectComboTag(RpPollingBox, p.Polling.ToString(CultureInfo.InvariantCulture));
            SelectComboTag(RpConnectModeBox, p.ConnectMode);
            EnsureComboSelection(RpOpCardBox);
            EnsureComboSelection(RpPollingBox);
            EnsureComboSelection(RpConnectModeBox);
            if (string.IsNullOrWhiteSpace(p.ReaderType))
            {
                EnsureComboSelection(RpReaderTypeBox);
            }
            else
            {
                SelectComboTag(RpReaderTypeBox, p.ReaderType);
                EnsureComboSelection(RpReaderTypeBox);
            }
            RpWatchCheck.IsChecked = p.Watch != 0;
            RpSafetyCheck.IsChecked = p.Safety != 0;
            RpSupport24GCheck.IsChecked = p.Support24G != 0;
            RpPersonModeCheck.IsChecked = p.PersonMode != 0;
            RpDuressPersonCheck.IsChecked = p.DuressPerson != 0;
            RpDuressDoorCheck.IsChecked = p.DuressDoor != 0;
            RpNoAutoClear8700Check.IsChecked = p.NoAutoClear8700 != 0;
            RpErrorSaveCheck.IsChecked = p.ErrorSave != 0;
            RpAutoTimeSignalCheck.IsChecked = p.AutoTimeSignal != 0;
            RpSavePushButtonCheck.IsChecked = p.SavePushButton != 0;
            RpShowNameCheck.IsChecked = p.ShowName != 0;
            RpMultiControllerCheck.IsChecked = p.MultiController != 0;
            RpKeypadLockCheck.IsChecked = p.KeypadLock != 0;
            RpCustomMessageCheck.IsChecked = p.CustomMessage != 0;
            RpAntiPassbackClearCheck.IsChecked = p.AntiPassbackClear != 0;
            RpLcdShowEmpIdCheck.IsChecked = p.LcdShowEmpId != 0;
            RpAdvancedTimeSignalCheck.IsChecked = p.AdvancedTimeSignal != 0;
            RpStatus.Text = string.Empty;
        }

        var pins = new AccessDoorPinsRepository(_store).Get(doorId);
        var boxes = new[] { Pin1Box, Pin2Box, Pin3Box, Pin4Box, Pin5Box, Pin6Box, Pin7Box, Pin8Box };
        if (pins is null)
        {
            PinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
        }
        else
        {
            for (var i = 0; i < boxes.Length; i++)
            {
                boxes[i].Text = pins.Pins[i] ?? string.Empty;
            }
            PinsStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.DoorPinsCount"), pins.Count);
        }
    }

    private void OnReaderDoorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _store is null)
        {
            return;
        }
        ReloadReaderExtras();
    }

    /// <summary>讀卡機完整參數儲存（§420，沿用 §238）。</summary>
    private void OnReaderParamsSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ReaderDoorBox.SelectedValue is not long doorId)
        {
            RpStatus.Text = Localizer.T("Settings.ReaderParamsNeedDoor");
            return;
        }
        try
        {
            var repo = new AccessReaderParamsRepository(_store);
            var current = repo.Get(doorId) ?? new AccessReaderParams();
            repo.Save(doorId, current with
            {
                OpenSecCode = ParseInt(RpOpenSecBox.Text, current.OpenSecCode),
                RepeatCardTime = ParseInt(RpRepeatCardTimeBox.Text, current.RepeatCardTime),
                TrialError = ParseInt(RpTrialErrorBox.Text, current.TrialError),
                AntiCollision = ParseInt(RpAntiCollisionBox.Text, current.AntiCollision),
                WatchSeconds = ParseInt(RpWatchSecondsBox.Text, current.WatchSeconds),
                CardDigits = ParseInt(RpCardDigitsBox.Text, current.CardDigits),
                Channel = ParseInt(RpChannelBox.Text, current.Channel),
                UploadTimeoutMs = ParseInt(RpUploadTimeoutMsBox.Text, current.UploadTimeoutMs),
                RevTimeoutMs = ParseInt(RpRevTimeoutMsBox.Text, current.RevTimeoutMs),
                AutoClearHours = ParseInt(RpAutoClearHoursBox.Text, current.AutoClearHours),
                CardFormat = NullIfEmpty(RpCardFormatBox.Text),
                CardSwitchTimezone = NullIfEmpty(RpCardSwitchTimezoneBox.Text),
                IpPhone = NullIfEmpty(RpIpPhoneBox.Text),
                IpAddress = NullIfEmpty(RpIpAddressBox.Text),
                Watch = RpWatchCheck.IsChecked == true ? 1 : 0,
                Safety = RpSafetyCheck.IsChecked == true ? 1 : 0,
                Support24G = RpSupport24GCheck.IsChecked == true ? 1 : 0,
                PersonMode = RpPersonModeCheck.IsChecked == true ? 1 : 0,
                DuressPerson = RpDuressPersonCheck.IsChecked == true ? 1 : 0,
                DuressDoor = RpDuressDoorCheck.IsChecked == true ? 1 : 0,
                NoAutoClear8700 = RpNoAutoClear8700Check.IsChecked == true ? 1 : 0,
                ErrorSave = RpErrorSaveCheck.IsChecked == true ? 1 : 0,
                AutoTimeSignal = RpAutoTimeSignalCheck.IsChecked == true ? 1 : 0,
                SavePushButton = RpSavePushButtonCheck.IsChecked == true ? 1 : 0,
                ShowName = RpShowNameCheck.IsChecked == true ? 1 : 0,
                MultiController = RpMultiControllerCheck.IsChecked == true ? 1 : 0,
                KeypadLock = RpKeypadLockCheck.IsChecked == true ? 1 : 0,
                CustomMessage = RpCustomMessageCheck.IsChecked == true ? 1 : 0,
                AntiPassbackClear = RpAntiPassbackClearCheck.IsChecked == true ? 1 : 0,
                LcdShowEmpId = RpLcdShowEmpIdCheck.IsChecked == true ? 1 : 0,
                AdvancedTimeSignal = RpAdvancedTimeSignalCheck.IsChecked == true ? 1 : 0,
                OpCard = ComboTag(RpOpCardBox) is { Length: > 0 } opCard ? opCard : current.OpCard,
                Polling = int.TryParse(ComboTag(RpPollingBox), NumberStyles.Integer, CultureInfo.InvariantCulture, out var polling) ? polling : current.Polling,
                ConnectMode = ComboTag(RpConnectModeBox) is { Length: > 0 } connect ? connect : current.ConnectMode,
                ReaderType = NullIfEmpty(RpReaderTypeBox.Text),
            });
            RpStatus.Text = Localizer.T("Settings.ReaderParamsSaved");
            ReloadReaderExtras();
        }
        catch (ArgumentException ex)
        {
            RpStatus.Text = ex.Message;
        }
    }

    private void OnReaderPinsSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ReaderDoorBox.SelectedValue is not long doorId)
        {
            PinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }
        try
        {
            var next = AccessDoorPins.FromPins(new[]
            {
                Pin1Box.Text, Pin2Box.Text, Pin3Box.Text, Pin4Box.Text,
                Pin5Box.Text, Pin6Box.Text, Pin7Box.Text, Pin8Box.Text,
            });
            new AccessDoorPinsRepository(_store).Save(doorId, next);
            PinsStatus.Text = Localizer.T("Settings.DoorPinsSaved");
            ReloadReaderExtras();
        }
        catch (ArgumentException ex)
        {
            PinsStatus.Text = ex.Message;
        }
    }

    private void OnReaderPinsClearClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ReaderDoorBox.SelectedValue is not long doorId)
        {
            PinsStatus.Text = Localizer.T("Settings.DoorPinsNeedDoor");
            return;
        }
        new AccessDoorPinsRepository(_store).Clear(doorId);
        ReloadReaderExtras();
        PinsStatus.Text = Localizer.T("Settings.DoorPinsCleared");
    }

    /// <summary>人員頁補充（§420）：部門清單載入。</summary>
    private void ReloadEmployeeExtras()
    {
        if (_store is null)
        {
            return;
        }
        DeptList.ItemsSource = new AccessEmployeeRepository(_store).ListDepartments().ToList();
        DeptList.DisplayMemberPath = "Name";
        if (string.IsNullOrWhiteSpace(EmpPasswordBox.Text))
        {
            EmpPasswordBox.Text = "1111";
        }
        ApplyEmployeeDateDefaults();
    }

    /// <summary>
    /// §474 人員日期預設：發卡日期與啟用日期預設當日、失效日期預設 2199/12/31（尚未選值時才填，
    /// 選取既有員工時有值就保留原值）。
    /// </summary>
    private void ApplyEmployeeDateDefaults()
    {
        EmpIssueDateBox.SelectedDate ??= DateTime.Today;
        EmpEnableDateBox.SelectedDate ??= DateTime.Today;
        EmpDisableDateBox.SelectedDate ??= new DateTime(2199, 12, 31);
    }

    private void OnDeptAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            new AccessEmployeeRepository(_store).AddDepartment(DeptNameBox.Text);
            DeptNameBox.Text = string.Empty;
            ReloadEmployeeExtras();
            ShowPage(_currentPage);
            DeptStatus.Text = Localizer.T("Settings.DepartmentAdded");
        }
        catch (ArgumentException ex)
        {
            DeptStatus.Text = ex.Message;
        }
    }

    private void OnDeptDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (DeptList.SelectedItem is not AccessDepartment department)
        {
            DeptStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
            return;
        }
        if (new AccessEmployeeRepository(_store).DeleteDepartment(department.Id))
        {
            ReloadEmployeeExtras();
            ShowPage(_currentPage);
            DeptStatus.Text = Localizer.T("Settings.DepartmentDeleted");
        }
    }

    /// <summary>人員進階欄位儲存（§420，沿用 §242）：密碼／時間群組／日期／照片／ESD。</summary>
    private void OnEmployeeAdvancedSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            EmpAdvancedStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
            return;
        }
        try
        {
            var repo = new AccessEmployeeRepository(_store);
            var existing = repo.Get(id);
            if (existing is null)
            {
                EmpAdvancedStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
                return;
            }
            var timeGroupId = ParseInt(EmpTimeGroupBox.Text, 0);
            if (!repo.Update(
                    id,
                    existing.CardNo,
                    existing.Name,
                    NullIfEmpty(EmpPasswordBox.Text),
                    existing.EmpId,
                    existing.DepartmentId,
                    PickerDate(EmpIssueDateBox),
                    PickerDate(EmpEnableDateBox),
                    PickerDate(EmpDisableDateBox),
                    timeGroupId > 0 ? timeGroupId : null,
                    NullIfEmpty(EmpPhotoBox.Text),
                    NullIfEmpty(EmpEsdBox.Text)))
            {
                EmpAdvancedStatus.Text = Localizer.T("Settings.EmployeeNeedSelect");
                return;
            }
            ShowPage(_currentPage);
            EmpAdvancedStatus.Text = Localizer.T("Settings.EmployeeUpdated");
        }
        catch (ArgumentException ex)
        {
            EmpAdvancedStatus.Text = ex.Message;
        }
    }

    /// <summary>訪客頁補充（§420）：可通行門清單與自動巡檢設定。</summary>
    private void ReloadVisitorExtras()
    {
        if (_store is null)
        {
            return;
        }
        var selected = VisitorDoorsList.SelectedItems.OfType<AccessDoorChoice>().Select(static c => c.Id).ToHashSet();
        var doors = new AccessDoorRepository(_store).List().Select(d => new AccessDoorChoice(d.Id, d.Name)).ToList();
        VisitorDoorsList.ItemsSource = doors;
        VisitorDoorsList.SelectedItems.Clear();
        foreach (var door in doors.Where(d => selected.Contains(d.Id)))
        {
            VisitorDoorsList.SelectedItems.Add(door);
        }
        var schedule = AccessVisitorSchedulePolicy.ReadSettings(new SettingsRepository(_store));
        VisitorAutoCheck.IsChecked = schedule.Enabled;
        VisitorWarnHoursBox.Text = schedule.WarnHours.ToString(CultureInfo.InvariantCulture);
        VisitorRetainDaysBox.Text = schedule.RetainDays.ToString(CultureInfo.InvariantCulture);
    }

    private void OnVisitorExportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var dir = Path.Combine(Path.GetDirectoryName(_store.DatabasePath) ?? Path.GetTempPath(), "reports");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"access-visitors-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            File.WriteAllText(path, AccessVisitorCardCsv.Render(new AccessVisitorCardRepository(_store).List()), new UTF8Encoding(true));
            VisitorExtraStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorExported"), path);
        }
        catch (Exception ex)
        {
            VisitorExtraStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorFailed"), ex.Message);
        }
    }

    private void OnVisitorAutoSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (!int.TryParse(VisitorWarnHoursBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !AccessVisitorSchedulePolicy.IsValidWarnHours(hours)
            || !int.TryParse(VisitorRetainDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var retainDays)
            || !AccessVisitorSchedulePolicy.IsValidRetainDays(retainDays))
        {
            VisitorExtraStatus.Text = Localizer.T("Settings.VisitorAutoInvalid");
            return;
        }
        var settings = new SettingsRepository(_store);
        settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, VisitorAutoCheck.IsChecked == true ? "1" : "0");
        settings.Set(AccessVisitorSchedulePolicy.WarnHoursSettingKey, hours.ToString(CultureInfo.InvariantCulture));
        settings.Set(AccessVisitorSchedulePolicy.RetainDaysSettingKey, retainDays.ToString(CultureInfo.InvariantCulture));
        ReloadVisitorExtras();
        VisitorExtraStatus.Text = Localizer.T("Settings.VisitorAutoSaved");
    }

    private void OnVisitorAutoRunClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            using var monitor = new HeliVMS.Alarms.AccessVisitorMonitor(_store);
            var result = monitor.RunNow();
            ShowPage(_currentPage);
            VisitorExtraStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.VisitorAutoRan"),
                result.Expiring,
                result.Expired,
                result.EventsWritten,
                result.Purged);
        }
        catch (Exception ex)
        {
            VisitorExtraStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.VisitorAutoFailed"), ex.Message);
        }
    }

    /// <summary>卡片樓層權限（§420，沿用 §274）：卡號＋樓層群組＋繼電器多選。</summary>
    private void ReloadCardFloor()
    {
        if (_store is null)
        {
            return;
        }
        var previousCard = CardFloorCardBox.SelectedValue as string;
        var cards = new AccessCardRepository(_store).List()
            .Select(c => new AccessCardFloorChoice(c.CardNo, string.IsNullOrWhiteSpace(c.Name) ? c.CardNo : $"{c.CardNo} ({c.Name})"))
            .ToList();
        CardFloorCardBox.ItemsSource = cards;
        CardFloorCardBox.DisplayMemberPath = nameof(AccessCardFloorChoice.Label);
        CardFloorCardBox.SelectedValuePath = nameof(AccessCardFloorChoice.CardNo);
        CardFloorCardBox.SelectedValue = cards.Any(c => c.CardNo == previousCard) ? previousCard : cards.FirstOrDefault()?.CardNo;

        var previousGroup = CardFloorGroupBox.SelectedValue as string;
        var groups = new List<AccessCardFloorChoice> { new(string.Empty, Localizer.T("Settings.CardFloorGroupAll")) };
        groups.AddRange(new AccessElevatorRepository(_store).ListElevators()
            .Select(e => new AccessCardFloorChoice(e.ElevatorNo, string.IsNullOrWhiteSpace(e.Name) ? e.ElevatorNo : $"{e.ElevatorNo} ({e.Name})")));
        CardFloorGroupBox.ItemsSource = groups;
        CardFloorGroupBox.DisplayMemberPath = nameof(AccessCardFloorChoice.Label);
        CardFloorGroupBox.SelectedValuePath = nameof(AccessCardFloorChoice.CardNo);
        CardFloorGroupBox.SelectedValue = groups.Any(g => g.CardNo == previousGroup) ? previousGroup : string.Empty;

        CardFloorRelayList.ItemsSource = new AccessElevatorRepository(_store).ListRelays()
            .OrderBy(static r => r.RelayId)
            .Select(r => new AccessFloorRelayChoice(r.RelayId, string.IsNullOrWhiteSpace(r.Name) ? r.RelayId.ToString(CultureInfo.InvariantCulture) : $"{r.RelayId} {r.Name}"))
            .ToList();
        ReloadCardFloorChecks();
    }

    private void ReloadCardFloorChecks()
    {
        if (_store is null || CardFloorRelayList.ItemsSource is not IEnumerable<AccessFloorRelayChoice> choices)
        {
            return;
        }
        var card = CardFloorCardBox.SelectedValue as string;
        var allowed = card is null ? [] : AccessCardFloorPolicy.AllowedRelays(new AccessCardFloorRepository(_store).List(), card);
        var group = CardFloorGroupBox?.SelectedValue as string;
        var groupRelays = string.IsNullOrEmpty(group) ? null : new AccessElevatorRelayRepository(_store).RelayIdsForElevator(group).ToHashSet();
        CardFloorRelayList.SelectedItems.Clear();
        foreach (var choice in choices)
        {
            if (groupRelays is not null && !groupRelays.Contains(choice.RelayId))
            {
                continue;
            }
            if (allowed.Contains(choice.RelayId))
            {
                CardFloorRelayList.SelectedItems.Add(choice);
            }
        }
    }

    private void OnCardFloorCardChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ReloadCardFloorChecks();
        }
    }

    private void OnCardFloorGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded)
        {
            ReloadCardFloorChecks();
        }
    }

    private void OnCardFloorSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (CardFloorCardBox.SelectedValue is not string card)
        {
            CardFloorStatus.Text = Localizer.T("Settings.CardFloorNeedCard");
            return;
        }
        try
        {
            var relays = CardFloorRelayList.SelectedItems.OfType<AccessFloorRelayChoice>().Select(static c => c.RelayId).ToList();
            var count = new AccessCardFloorRepository(_store).ReplaceForCard(card, relays);
            new AuditLogRepository(_store).Record(
                null,
                "access.card_floor.replace",
                AuditCategories.Access,
                "access_card_floor",
                null,
                $"cardNo={card};count={count};relays={string.Join(",", relays)}");
            ReloadCardFloor();
            CardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorSaved"), card, count);
        }
        catch (ArgumentException ex)
        {
            CardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorFailed"), ex.Message);
        }
    }

    private void OnCardFloorClearClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (CardFloorCardBox.SelectedValue is not string card)
        {
            CardFloorStatus.Text = Localizer.T("Settings.CardFloorNeedCard");
            return;
        }
        var deleted = new AccessCardFloorRepository(_store).ClearCard(card);
        if (deleted > 0)
        {
            new AuditLogRepository(_store).Record(
                null,
                "access.card_floor.clear",
                AuditCategories.Access,
                "access_card_floor",
                null,
                $"cardNo={card};deleted={deleted}");
            ReloadCardFloor();
        }
        CardFloorStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.CardFloorCleared"), card);
    }

    /// <summary>維護頁補充（§420）：自動備份排程、快照清單／刪除與差異比對。</summary>
    private void ReloadMaintExtras()
    {
        if (_store is null)
        {
            return;
        }
        var settings = new SettingsRepository(_store);
        var auto = AccessConfigAutoBackupPolicy.ReadSettings(settings);
        MaintAutoEnabledCheck.IsChecked = auto.Enabled;
        MaintAutoIntervalBox.Text = auto.IntervalHours.ToString(CultureInfo.InvariantCulture);
        MaintAutoDailyBox.Text = auto.DailyTime;
        MaintAutoKeepBox.Text = auto.KeepCount.ToString(CultureInfo.InvariantCulture);
        MaintAutoNotifyBox.Text = auto.NotifyAfterFailures.ToString(CultureInfo.InvariantCulture);
        MaintAutoKeepDaysBox.Text = auto.KeepDays.ToString(CultureInfo.InvariantCulture);
        var snapshots = new AccessConfigSnapshotStore(SnapshotsDir());
        var count = snapshots.List().Count;
        MaintAutoStatus.Text = AccessConfigAutoBackupPolicy.ReadLastRunUtc(settings) is { } at
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessAutoBackupLastRun"), SqliteStore.Iso(at), AccessConfigAutoBackupPolicy.ReadLastFile(settings), count)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessAutoBackupNever"), count);
        ReloadMaintSnapshots(snapshots);
    }

    private void ReloadMaintSnapshots(AccessConfigSnapshotStore snapshots)
    {
        var selected = MaintSnapshotList.SelectedItem as string;
        var rows = snapshots.ListDetailed()
            .Select(s => string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessSnapshotRow"),
                s.Name,
                s.SizeBytes,
                SqliteStore.Iso(s.CreatedAtUtc),
                s.RowCount))
            .ToList();
        MaintSnapshotList.ItemsSource = rows;
        if (selected is not null)
        {
            MaintSnapshotList.SelectedItem = rows.FirstOrDefault(r => r.StartsWith(selected, StringComparison.Ordinal));
        }
        var choices = new List<AccessDoorChoice> { new(0, Localizer.T("Settings.AccessDiffCurrent")) };
        var snapshotNames = snapshots.List().Select(s => s.Name).ToList();
        choices.AddRange(snapshotNames.Select((name, i) => new AccessDoorChoice(i + 1, name)));
        foreach (var combo in new[] { MaintDiffFromBox, MaintDiffToBox })
        {
            combo.ItemsSource = choices;
            combo.DisplayMemberPath = nameof(AccessDoorChoice.Label);
            combo.SelectedValuePath = nameof(AccessDoorChoice.Id);
        }
        MaintDiffFromBox.SelectedValue = 0L;
        MaintDiffToBox.SelectedValue = choices.Count > 1 ? choices[^1].Id : 0L;
    }

    private void OnMaintAutoSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (!int.TryParse(MaintAutoIntervalBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !AccessConfigAutoBackupPolicy.IsValidIntervalHours(hours)
            || !int.TryParse(MaintAutoKeepBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var keep)
            || !AccessConfigAutoBackupPolicy.IsValidKeepCount(keep)
            || !int.TryParse(MaintAutoNotifyBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var notifyAfter)
            || !AccessConfigAutoBackupPolicy.IsValidFailNotifyThreshold(notifyAfter)
            || !int.TryParse(MaintAutoKeepDaysBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var keepDays)
            || !AccessConfigAutoBackupPolicy.IsValidKeepDays(keepDays)
            || !AccessConfigAutoBackupPolicy.IsValidDailyTime(MaintAutoDailyBox.Text.Trim()))
        {
            MaintAutoStatus.Text = Localizer.T("Settings.AccessAutoBackupInvalid");
            return;
        }
        var settings = new SettingsRepository(_store);
        settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, MaintAutoEnabledCheck.IsChecked == true ? "1" : "0");
        settings.Set(AccessConfigAutoBackupPolicy.IntervalHoursSettingKey, hours.ToString(CultureInfo.InvariantCulture));
        settings.Set(AccessConfigAutoBackupPolicy.DailyTimeSettingKey, AccessConfigAutoBackupPolicy.NormalizeDailyTime(MaintAutoDailyBox.Text.Trim()));
        settings.Set(AccessConfigAutoBackupPolicy.KeepCountSettingKey, keep.ToString(CultureInfo.InvariantCulture));
        settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, notifyAfter.ToString(CultureInfo.InvariantCulture));
        settings.Set(AccessConfigAutoBackupPolicy.KeepDaysSettingKey, keepDays.ToString(CultureInfo.InvariantCulture));
        ReloadMaintExtras();
        MaintAutoStatus.Text = Localizer.T("Settings.AccessAutoBackupSaved");
    }

    private void OnMaintAutoRunClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            using var monitor = new HeliVMS.Alarms.AccessConfigAutoBackupMonitor(_store, SnapshotsDir());
            var result = monitor.RunNow();
            ReloadMaintExtras();
            MaintAutoStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessAutoBackupRan"),
                result.FileName ?? "—",
                result.SnapshotCount);
        }
        catch (Exception ex)
        {
            MaintAutoStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), ex.Message);
        }
    }

    private void OnMaintSnapshotDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (MaintSnapshotList.SelectedItem is not string row)
        {
            MaintSnapshotStatus.Text = Localizer.T("Settings.AccessSnapshotDeleteNone");
            return;
        }
        var snapshots = new AccessConfigSnapshotStore(SnapshotsDir());
        var name = snapshots.List().Select(s => s.Name).FirstOrDefault(n => row.StartsWith(n, StringComparison.Ordinal));
        if (name is null)
        {
            MaintSnapshotStatus.Text = Localizer.T("Settings.AccessSnapshotDeleteNone");
            return;
        }
        if (!snapshots.Delete(name))
        {
            MaintSnapshotStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessBackupFailed"), name);
            return;
        }
        new AuditLogRepository(_store).Record(
            null,
            "access.config.snapshot_delete",
            AuditCategories.Access,
            "access_config",
            null,
            $"snapshot={name};manual=1");
        ReloadMaintExtras();
        MaintSnapshotStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessSnapshotDeleted"), name);
    }

    private void OnMaintDiffRunClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var snapshots = new AccessConfigSnapshotStore(SnapshotsDir());
            var backup = new AccessConfigBackupRepository(_store);
            var fromName = (MaintDiffFromBox.SelectedItem as AccessDoorChoice) is { Id: > 0 } fromChoice ? fromChoice.Label : "current";
            var toName = (MaintDiffToBox.SelectedItem as AccessDoorChoice) is { Id: > 0 } toChoice ? toChoice.Label : "current";
            var fromJson = fromName == "current" ? backup.Export() : snapshots.Read(fromName);
            var toJson = toName == "current" ? backup.Export() : snapshots.Read(toName);
            if (fromJson is null || toJson is null)
            {
                MaintDiffStatus.Text = Localizer.T("Settings.AccessDiffMissing");
                return;
            }
            var report = new AccessConfigBackupDiff(_store).Compare(fromJson, toJson, fromName, toName);
            if (!report.HasChanges)
            {
                MaintDiffStatus.Text = Localizer.T("Settings.AccessDiffNoChanges");
                return;
            }
            var lines = report.Tables.Select(t => $"{t.Table}: +{t.Added.Count} -{t.Removed.Count} ~{t.Modified.Count}");
            MaintDiffStatus.Text = string.Format(
                CultureInfo.InvariantCulture,
                Localizer.T("Settings.AccessDiffSummary"),
                report.TotalAdded,
                report.TotalModified,
                report.TotalRemoved)
                + " " + string.Join("; ", lines);
        }
        catch (Exception ex)
        {
            MaintDiffStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessDiffFailed"), ex.Message);
        }
    }

    /// <summary>總覽統計圖表（§420，沿用 §197）：日桶 14 天／時桶 24 小時，自繪堆疊長條。</summary>
    private void ReloadOverviewStats()
    {
        if (_store is null)
        {
            return;
        }
        var hourly = (OvBucketBox.SelectedItem as ComboBoxItem)?.Tag as string == "hour";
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
            var stats = new AccessStatsRepository(_store).Query(fromUtc, toUtc, hourly, top: 0);
            OvLegendText.Text = stats.Total > 0
                ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessStatsLegend"), stats.Total, stats.Granted, stats.Denied)
                : Localizer.T("Settings.AccessStatsEmpty");
            DrawOverviewBars(stats.Buckets);
            OvStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessStatsLoaded"), stats.Buckets.Count);
        }
        catch (Exception ex)
        {
            OvCanvas.Children.Clear();
            OvStatus.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Settings.AccessStatsFailed"), ex.Message);
        }
    }

    private void DrawOverviewBars(IReadOnlyList<AccessStatsBucket> buckets)
    {
        OvCanvas.Children.Clear();
        var recent = buckets.Count > 24 ? buckets.Skip(buckets.Count - 24).ToList() : buckets.ToList();
        if (recent.Count == 0)
        {
            return;
        }
        const double canvasWidth = 560;
        const double canvasHeight = 140;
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
            var grantedRect = new System.Windows.Shapes.Rectangle
            {
                Width = barWidth,
                Height = grantedHeight,
                Fill = grantedBrush,
                ToolTip = $"{bucket.Key}  {bucket.Total}",
            };
            Canvas.SetLeft(grantedRect, left);
            Canvas.SetTop(grantedRect, canvasHeight - grantedHeight);
            OvCanvas.Children.Add(grantedRect);
            if (deniedHeight > 0)
            {
                var deniedRect = new System.Windows.Shapes.Rectangle
                {
                    Width = barWidth,
                    Height = deniedHeight,
                    Fill = deniedBrush,
                    ToolTip = $"{bucket.Key}  {bucket.Total}",
                };
                Canvas.SetLeft(deniedRect, left);
                Canvas.SetTop(deniedRect, canvasHeight - totalHeight);
                OvCanvas.Children.Add(deniedRect);
            }
        }
    }

    private void OnOvQueryClicked(object sender, RoutedEventArgs e) => ReloadOverviewStats();

    /// <summary>展延選取卡片（§381）：有效迄日往後加 N 天（沒有迄日時從今天算）。</summary>
    private void OnCardExtendClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        var days = ParseInt(CardExtendBox.Text, 0);
        if (days < 1 || days > 3650)
        {
            StatusText.Text = Localizer.T("Access.BadDays");
            return;
        }
        try
        {
            var repo = new AccessCardRepository(_store);
            if (repo.Get(id) is not { } card)
            {
                StatusText.Text = Localizer.T("Access.SelectRow");
                return;
            }
            var newValidTo = (card.ValidToUtc ?? DateTime.UtcNow).AddDays(days);
            repo.Update(id, card.CardNo, card.Name, card.ValidFromUtc, newValidTo, card.Enabled);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>匯出每日日期檔（§381）：近 N 天查詢結果依本地日期分檔寫進選定資料夾。</summary>
    private void OnReportExportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        var days = ParseInt(ReportDaysBox.Text, 0);
        if (days < 1 || days > 365)
        {
            StatusText.Text = Localizer.T("Access.BadDays");
            return;
        }
        try
        {
            if (!AccessReportColumns.TryParse(ReportColsBox.Text, out var columns))
            {
                StatusText.Text = Localizer.T("Access.BadReportCols");
                return;
            }
            AccessPageCatalog.SaveReportCols(_store, ReportColsBox.Text);
            var result = new AccessEventInquiryRepository(_store).SearchReport(new AccessInquiryQuery(
                FromUtc: DateTime.UtcNow.AddDays(-days),
                Limit: AccessEventInquiryRepository.ReportMaxLimit));
            var files = AccessDailyReport.Build(result.Rows, columns, TimeSpan.Zero);
            if (files.Count == 0)
            {
                StatusText.Text = Localizer.T("Access.Empty");
                return;
            }
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Localizer.T("Access.ReportDailyExport") };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(dialog.FolderName, file.FileName), file.Content, new UTF8Encoding(true));
            }
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.ReportExported"), files.Count);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>雙擊表格列（§380）：若該頁有表單就把焦點帶進抽屜第一個欄位。</summary>
    private void OnGridDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (EditorDrawer.Visibility == Visibility.Visible)
        {
            FocusFirstInput();
        }
    }

    private void OnFormatSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var repo = new AccessRecordFormatsRepository(_store);
            var saved = repo.Save(
                FormatPickBox.SelectedValue as long?,
                FormatNameBox.Text.Trim(),
                NullIfEmpty(FormatDelimiterBox.Text),
                NullIfEmpty(FormatOrderBox.Text),
                NullIfEmpty(FormatDateFormatBox.Text),
                FormatDefaultBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), saved.Id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnFormatDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (FormatPickBox.SelectedValue is not long formatId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessRecordFormatsRepository(_store).Delete(formatId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), formatId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnSchedSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var saved = new AccessRecordSchedulesRepository(_store).Save(
                SchedPickBox.SelectedValue as long?,
                SchedDeviceBox.SelectedValue as long?,
                SchedFormatBox.SelectedValue as long?,
                ParseInt(SchedIntervalBox.Text, 0),
                SchedEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), saved.Id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnSchedDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SchedPickBox.SelectedValue is not long scheduleId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessRecordSchedulesRepository(_store).Delete(scheduleId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), scheduleId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnSchedRunClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SchedPickBox.SelectedValue is not long scheduleId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            var result = new AccessRecordImportService(_store).RunSchedule(scheduleId, null, DateTime.UtcNow);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SchedRan"), result.Status);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>匯入設定備份（§380）：乾跑只驗證、不寫入；回傳 JSON 檔路徑，取消回 null。</summary>
    private string? PickBackupJson()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "JSON (*.json)|*.json" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void ReportImport(AccessConfigBackupImportReport report)
    {
        StatusText.Text = string.Format(
            CultureInfo.InvariantCulture,
            Localizer.T("Access.ImportResult"),
            report.Ok ? (report.DryRun ? "dry-run OK" : "imported") : string.Join("; ", report.Errors),
            report.ImportedRows);
    }

    private void OnMaintImportDryRunClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (PickBackupJson() is not { } path)
        {
            return;
        }
        try
        {
            var json = File.ReadAllText(path);
            ReportImport(new AccessConfigBackupRepository(_store).Import(json, dryRun: true, ImportModeOf(MaintModeBox.SelectedItem)));
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnMaintImportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (PickBackupJson() is not { } path)
        {
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmImport"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var json = File.ReadAllText(path);
            ReportImport(new AccessConfigBackupRepository(_store).Import(json, dryRun: false, ImportModeOf(MaintModeBox.SelectedItem)));
            ShowPage(_currentPage);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnMaintRollbackClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length == 0
            || string.IsNullOrWhiteSpace(cells[0]?.ToString()))
        {
            StatusText.Text = Localizer.T("Access.SelectSnapshot");
            return;
        }
        var name = cells[0]!.ToString()!;
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmImport"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var dir = Path.Combine(
                Path.GetDirectoryName(_store.DatabasePath) ?? Path.GetTempPath(),
                Path.GetFileNameWithoutExtension(_store.DatabasePath) + "-snapshots");
            var json = new AccessConfigSnapshotStore(dir).Read(name);
            if (json is null)
            {
                StatusText.Text = Localizer.T("Access.SelectSnapshot");
                return;
            }
            ReportImport(new AccessConfigBackupRepository(_store).Import(json, dryRun: false, ImportModeOf(MaintModeBox.SelectedItem)));
            ShowPage(_currentPage);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    /// <summary>目前可見的導覽頁面按鈕（§403）：摺疊群組的按鈕不參與方向鍵巡覽。</summary>
    private List<Button> VisibleNavButtons()
        => _navButtons.Where(b => b.Visibility == Visibility.Visible).ToList();

    /// <summary>視窗快速鍵（§379）：Esc 關閉抽屜，Enter 送出目前表單的第一個動作鈕。</summary>
    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && EditorDrawer.Visibility == Visibility.Visible)
        {
            EditorDrawer.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }
        if (e.Key == System.Windows.Input.Key.Enter && EditorDrawer.Visibility == Visibility.Visible
            && !PageGrid.IsKeyboardFocusWithin
            && System.Windows.Input.Keyboard.FocusedElement is not Button)
        {
            if (InvokePrimaryAction())
            {
                e.Handled = true;
            }
        }

        // §389 導覽方向鍵：焦點在左側頁面按鈕時，上下／Home／End 在可見頁面按鈕之間移動（環狀）。
        // §403 只走目前可見的按鈕，群組摺疊時跳過被收起來的頁面，避免焦點卡住。
        if (e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down
                or System.Windows.Input.Key.Home or System.Windows.Input.Key.End
            && System.Windows.Input.Keyboard.FocusedElement is Button { Tag: string }
            && VisibleNavButtons() is { Count: > 0 } visibleNav
            && visibleNav.FindIndex(b => ReferenceEquals(b, System.Windows.Input.Keyboard.FocusedElement)) is var index
            && index >= 0)
        {
            var next = e.Key switch
            {
                System.Windows.Input.Key.Up => (index - 1 + visibleNav.Count) % visibleNav.Count,
                System.Windows.Input.Key.Down => (index + 1) % visibleNav.Count,
                System.Windows.Input.Key.Home => 0,
                _ => visibleNav.Count - 1,
            };
            visibleNav[next].Focus();
            e.Handled = true;
            return;
        }

        // §390 左右鍵跨組：焦點在導覽鈕時，←／→ 切到上／下一個有可見頁面的群組第一顆按鈕。
        if (e.Key is System.Windows.Input.Key.Left or System.Windows.Input.Key.Right
            && System.Windows.Input.Keyboard.FocusedElement is Button { Tag: string }
            && _navButtons.FindIndex(b => ReferenceEquals(b, System.Windows.Input.Keyboard.FocusedElement)) is var groupIndex
            && groupIndex >= 0)
        {
            var groups = _navGroupButtons.Values
                .Where(list => list.Any(b => b.Visibility == Visibility.Visible))
                .ToList();
            var currentGroup = groups.FindIndex(list => list.Contains(_navButtons[groupIndex]));
            if (currentGroup >= 0 && groups.Count > 0)
            {
                var step = e.Key == System.Windows.Input.Key.Right ? 1 : -1;
                var target = groups[(currentGroup + step + groups.Count) % groups.Count];
                target[0].Focus();
                e.Handled = true;
            }
        }
    }

    /// <summary>表格鍵盤操作（§379）：Enter 把焦點移到抽屜的第一個輸入欄位（上下鍵沿用 DataGrid 內建選列）。</summary>
    private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || EditorDrawer.Visibility != Visibility.Visible)
        {
            return;
        }
        if (FocusFirstInput())
        {
            e.Handled = true;
        }
    }

    /// <summary>送出目前可見表單的第一個動作鈕（§379）。</summary>
    private bool InvokePrimaryAction()
    {
        var button = VisibleEditorButtons().FirstOrDefault();
        if (button is null)
        {
            return false;
        }
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return true;
    }

    /// <summary>把焦點放到目前可見表單的第一個輸入欄位（§379）。</summary>
    private bool FocusFirstInput()
    {
        var input = VisibleEditorInputs().FirstOrDefault();
        if (input is null)
        {
            return false;
        }
        input.Focus();
        return true;
    }

    private IEnumerable<Button> VisibleEditorButtons()
        => EditorHost.Children.OfType<Border>()
            .Where(b => b.Visibility == Visibility.Visible)
            .SelectMany(b => Descendants(b).OfType<Button>());

    private IEnumerable<Control> VisibleEditorInputs()
        => EditorHost.Children.OfType<Border>()
            .Where(b => b.Visibility == Visibility.Visible)
            .SelectMany(b => Descendants(b).OfType<Control>())
            .Where(c => c is TextBox or ComboBox);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }

    private void OnRecApplyClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        var days = ParseInt(RecDaysBox.Text, -1);
        var limit = ParseInt(RecLimitBox.Text, -1);
        if (days < 1 || days > 365 || limit < 1 || limit > 500)
        {
            StatusText.Text = Localizer.T("Access.BadLimit");
            return;
        }
        AccessPageCatalog.SaveRecordsDays(_store, days);
        AccessPageCatalog.SaveRecordsLimit(_store, limit);
        AccessPageCatalog.SaveRecordsCard(_store, RecCardBox.Text);
        AccessPageCatalog.SaveRecordsGranted(_store, RecGrantedBox.SelectedItem as string);
        ShowPage(_currentPage);
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), days);
    }

    private void OnAnomalySaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        var interval = ParseInt(AnomalyIntervalBox.Text, -1);
        var days = ParseInt(AnomalyDaysBox.Text, -1);
        var threshold = ParseInt(AnomalyThresholdBox.Text, -1);
        if (!AccessAnomalySchedulePolicy.IsValidIntervalHours(interval)
            || !AccessAnomalySchedulePolicy.IsValidDays(days)
            || !AccessAnomalySchedulePolicy.IsValidNotifyThreshold(threshold))
        {
            StatusText.Text = Localizer.T("Access.BadLimit");
            return;
        }
        var settings = new SettingsRepository(_store);
        settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, AnomalyEnabledBox.IsChecked == true ? "1" : "0");
        settings.Set(AccessAnomalySchedulePolicy.IntervalHoursSettingKey, interval.ToString(CultureInfo.InvariantCulture));
        settings.Set(AccessAnomalySchedulePolicy.DaysSettingKey, days.ToString(CultureInfo.InvariantCulture));
        settings.Set(AccessAnomalySchedulePolicy.NotifyThresholdSettingKey, threshold.ToString(CultureInfo.InvariantCulture));
        ShowPage(_currentPage);
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), interval);
    }

    private void OnAnomalyRunClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            using var monitor = new HeliVMS.Alarms.AccessAnomalyMonitor(_store);
            var result = monitor.RunNow();
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.AnomalyRan"), result.Findings);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnMaintExportClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var json = new AccessConfigBackupRepository(_store).Export();
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"access-config-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json",
                Filter = "JSON (*.json)|*.json",
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }
            File.WriteAllText(dialog.FileName, json, new UTF8Encoding(true));
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.BackupExported"), json.Length);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnMaintSnapshotClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var json = new AccessConfigBackupRepository(_store).Export();
            var dir = Path.Combine(
                Path.GetDirectoryName(_store.DatabasePath) ?? Path.GetTempPath(),
                Path.GetFileNameWithoutExtension(_store.DatabasePath) + "-snapshots");
            var name = new AccessConfigSnapshotStore(dir).Save(json);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.BackupSnapshotSaved"), name);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnReaderSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ReaderDoorBox.SelectedValue is not long doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectDoor");
            return;
        }
        try
        {
            var repo = new AccessReaderParamsRepository(_store);
            var existing = repo.Get(doorId) ?? new AccessReaderParams();
            repo.Save(doorId, existing with
            {
                OpenSecCode = ParseInt(ReaderOpenSecBox.Text, existing.OpenSecCode),
                WatchSeconds = ParseInt(ReaderWatchBox.Text, existing.WatchSeconds),
            });
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), doorId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnReaderPinSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ReaderDoorBox.SelectedValue is not long doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectDoor");
            return;
        }
        try
        {
            var repo = new AccessDoorPinsRepository(_store);
            var existing = repo.Get(doorId) ?? new AccessDoorPins();
            repo.Save(doorId, existing with { Pin1 = NullIfEmpty(ReaderPinBox.Text) });
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), doorId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnReaderPinClearClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ReaderDoorBox.SelectedValue is not long doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectDoor");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessDoorPinsRepository(_store).Clear(doorId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), doorId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnSwitchCardAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessSwitchCardRepository(_store).Add(
                SwitchTimeBox.Text.Trim(),
                SwitchModeBox.Text.Trim(),
                ParseInt(SwitchWeekdayBox.Text, 0),
                SwitchEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnSwitchCardUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            new AccessSwitchCardRepository(_store).Update(
                id,
                SwitchTimeBox.Text.Trim(),
                SwitchModeBox.Text.Trim(),
                ParseInt(SwitchWeekdayBox.Text, 0),
                SwitchEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnSwitchCardDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessSwitchCardRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnModesSaveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (ModesDeviceBox.SelectedValue is not long deviceId)
        {
            StatusText.Text = Localizer.T("Access.SelectDevice");
            return;
        }
        try
        {
            new AccessDeviceModesRepository(_store).Set(
                deviceId,
                ModesDirectionBox.SelectedItem as string,
                ModesCardModeBox.SelectedItem as string,
                ModesPasswordBox.IsChecked == true,
                ModesFloorBox.IsChecked == true,
                ModesCompareBox.SelectedItem as string);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), deviceId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnCalAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessTimeRepository(_store).AddTimezone(CalNameBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnCalDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (CalZoneBox.SelectedValue is not long zoneId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessTimeRepository(_store).DeleteTimezone(zoneId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), zoneId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnCalSetTypeClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (CalZoneBox.SelectedValue is not long zoneId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            new AccessTimeRepository(_store).SetZoneType(zoneId, NullIfEmpty(CalTypeBox.Text));
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), zoneId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnPermSetClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (PermCardBox.SelectedValue is not long cardId || PermDoorBox.SelectedValue is not long doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            new AccessPermissionRepository(_store).Set(cardId, doorId, PermAllowedBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), cardId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnPermRevokeClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (PermCardBox.SelectedValue is not long cardId || PermDoorBox.SelectedValue is not long doorId)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessPermissionRepository(_store).Revoke(cardId, doorId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), cardId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnMatrixSetClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } groupId)
        {
            StatusText.Text = Localizer.T("Access.SelectGroup");
            return;
        }
        try
        {
            new AccessPermissionGroupRepository(_store).SetMatrixCell(
                groupId,
                ParseInt(MatrixDoorBox.Text, 0),
                ParseInt(MatrixSlotBox.Text, 0),
                MatrixEnabledBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), groupId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnMatrixRemoveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } groupId)
        {
            StatusText.Text = Localizer.T("Access.SelectGroup");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessPermissionGroupRepository(_store).SetMatrixCell(
                groupId,
                ParseInt(MatrixDoorBox.Text, 0),
                ParseInt(MatrixSlotBox.Text, 0),
                false);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), groupId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnRelayAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var relayId = ParseInt(ElevatorRelayIdBox.Text, 0);
            new AccessElevatorRelayRepository(_store).Set(ElevatorRelayNoBox.Text.Trim(), relayId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), relayId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnRelayDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            var relayId = ParseInt(ElevatorRelayIdBox.Text, 0);
            new AccessElevatorRelayRepository(_store).Delete(ElevatorRelayNoBox.Text.Trim(), relayId);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), relayId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnRelayClearClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        var relayId = ParseInt(RelayIdBox.Text, -1);
        if (relayId < 0)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessElevatorRepository(_store).SetRelayName(relayId, null);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), relayId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnGroupAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessPermissionGroupRepository(_store).AddGroup(
                GroupCodeBox.Text,
                GroupNameBox.Text,
                NullIfEmpty(GroupFloorBox.Text),
                GroupMultiDoorBox.IsChecked == true,
                GroupLegalBox.IsChecked == true,
                GroupAllTimeBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnGroupUpdateClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        try
        {
            new AccessPermissionGroupRepository(_store).UpdateGroup(
                id,
                GroupCodeBox.Text,
                GroupNameBox.Text,
                NullIfEmpty(GroupFloorBox.Text),
                GroupMultiDoorBox.IsChecked == true,
                GroupLegalBox.IsChecked == true,
                GroupAllTimeBox.IsChecked == true);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnGroupDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessPermissionGroupRepository(_store).DeleteGroup(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnGroupMemberAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } groupId)
        {
            StatusText.Text = Localizer.T("Access.SelectGroup");
            return;
        }
        try
        {
            new AccessPermissionGroupRepository(_store).UpsertMember(groupId, GroupMemberCardBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), groupId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnGroupMemberRemoveClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        if (SelectedId() is not { } groupId)
        {
            StatusText.Text = Localizer.T("Access.SelectGroup");
            return;
        }
        try
        {
            new AccessPermissionGroupRepository(_store).RemoveMember(groupId, GroupMemberCardBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), groupId);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnInterlockAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            var id = new AccessInterlockRepository(_store).AddGroup(InterlockNameBox.Text.Trim());
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnInterlockDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || SelectedTimeRow(Localizer.T("AccessKindInterlockGroup")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessInterlockRepository(_store).DeleteGroup(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    private void OnLinkAddClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null)
        {
            return;
        }
        try
        {
            if (LinkSourceBox.SelectedValue is not long source || LinkTargetBox.SelectedValue is not long target)
            {
                StatusText.Text = Localizer.T("Access.SelectDoor");
                return;
            }
            var mode = string.IsNullOrWhiteSpace(LinkModeBox.Text) ? "unlock" : LinkModeBox.Text.Trim();
            var id = new AccessDoorLinkRepository(_store).Add(source, target, mode);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Saved"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.SaveFailed"), ex.Message);
        }
    }

    private void OnLinkDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (_store is null || SelectedTimeRow(Localizer.T("AccessKindDoorLink")) is not { } id)
        {
            StatusText.Text = Localizer.T("Access.SelectRow");
            return;
        }
        if (MessageBox.Show(this, Localizer.T("Access.ConfirmDelete"), Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            new AccessDoorLinkRepository(_store).Delete(id);
            ShowPage(_currentPage);
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Deleted"), id);
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.DeleteFailed"), ex.Message);
        }
    }

    /// <summary>時段頁選取列的編號（§364）：只有「種類」符合時才回傳，避免刪錯別的種類。</summary>
    private long? SelectedTimeRow(string expectedKind)
    {
        if (PageGrid.SelectedItem is not DataRowView { Row: { ItemArray: var cells } } || cells.Length < 2)
        {
            return null;
        }
        if (!string.Equals(cells[0]?.ToString(), expectedKind, StringComparison.Ordinal))
        {
            return null;
        }
        return long.TryParse(cells[1]?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>把目前頁面的表格匯出成 UTF-8 BOM 的 CSV（欄位含表頭，值一律加引號）。</summary>
    private void OnExportClicked(object sender, RoutedEventArgs e)
    {
        if (PageGrid.ItemsSource is not DataView view || view.Table is null)
        {
            return;
        }

        var table = view.Table;

        // §374 匯出前檢查（比照 Web 的列數提示）：先顯示將匯出幾列（§376 再標示是否含首行註解），再二次確認。
        var withComment = _store is not null && AccessPageCatalog.ReadEventsComment(_store);
        var hint = withComment
            ? string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.ExportHintComment"), table.Rows.Count)
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.ExportHint"), table.Rows.Count);
        if (_currentPage == "events")
        {
            EventsHintText.Text = hint;
        }
        StatusText.Text = hint;
        if (MessageBox.Show(
                this,
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.ExportConfirm"), table.Rows.Count),
                Title,
                MessageBoxButton.YesNo) != MessageBoxResult.Yes)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            // §375：刷卡記錄的檔名帶「近 N 天」與筆數上限，匯出檔一看就知道條件。
            FileName = _currentPage == "events" && _store is not null
                ? AccessPageCatalog.EventsExportFileName(_store)
                : $"access-{_currentPage}.csv",
            Filter = "CSV (*.csv)|*.csv",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var builder = new StringBuilder();
        if (withComment && _store is not null)
        {
            // §376／§377 首行註解：刷卡記錄帶天數與上限，其他頁面帶頁面識別碼與列數，都含匯出時間（UTC）。
            builder.AppendLine(_currentPage == "events"
                ? AccessPageCatalog.EventsCommentLine(_store)
                : AccessPageCatalog.ExportCommentLine(_currentPage, table.Rows.Count));
        }
        builder.AppendLine(string.Join(',', table.Columns.Cast<DataColumn>().Select(c => Csv(c.ColumnName))));
        foreach (DataRow row in table.Rows)
        {
            builder.AppendLine(string.Join(',', row.ItemArray.Select(v => Csv(v?.ToString() ?? string.Empty))));
        }
        File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
        StatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.Exported"), table.Rows.Count);
    }

    private static string Csv(string text) => $"\"{text.Replace("\"", "\"\"")}\"";
}
