using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §362 桌面門禁管理視窗（<c>AccessWindow</c>）：把 Web 門禁左側欄的 26 個頁面搬到桌面，
/// 資料直接由 <c>AccessPageCatalog</c> 走 HeliVMS.Storage 服務讀取；頁面清單、入口與三語鍵由契約測試守門。
/// </summary>
public sealed class AccessWindowContractTests
{
    private static readonly string[] PageIds =
    [
        "overview", "monitor", "emergency", "cards", "visitors", "employees",
        "people-advanced", "cards-permissions", "permission-groups", "devices", "doors", "reader",
        "access-modes", "switchcard", "time", "time-calendar", "rules", "elevator", "auto",
        "events", "records-query", "attendance-records", "anomaly", "reports", "tools", "maintenance",
    ];

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    private static bool Exists(params string[] parts)
        => File.Exists(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 門禁視窗有26個頁面並分成3組與Web一致()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "AutomationProperties.AutomationId=\"AccessWindow\"",
                     "x:Name=\"NavHost\"",
                     "x:Name=\"PageGrid\"",
                     "x:Name=\"HeadingText\"",
                     "x:Name=\"StatusText\"",
                     "x:Name=\"AccessRefreshButton\"",
                     "x:Name=\"AccessExportButton\"",
                     "AutoGenerateColumns=\"True\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        Assert.Equal(26, Regex.Matches(catalog, @"new\(""[a-z-]+"",\s*Group").Count);
        foreach (var id in PageIds)
        {
            Assert.Contains($"new(\"{id}\"", catalog);
        }
        foreach (var group in new[] { "GroupOverviewPeople", "GroupReadersRules", "GroupEventsMaintenance" })
        {
            Assert.Contains($"public const string {group} =", catalog);
        }
    }

    [Fact]
    public void 每個頁面載入器都接上Storage服務()
    {
        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var repository in new[]
                 {
                     "AccessOverviewBuilder.Build(store",
                     "new AccessEmergencyRepository(store)",
                     "new AccessCardRepository(store)",
                     "new AccessVisitorCardRepository(store)",
                     "new AccessEmployeeRepository(store)",
                     "new AccessDuressCodeRepository(store)",
                     "new AccessBlockCardRepository(store)",
                     "new AccessPersonDoorRepository(store)",
                     "new AccessPermissionRepository(store)",
                     "new AccessPermissionGroupRepository(store)",
                     "new AccessDeviceRepository(store)",
                     "new AccessDoorRepository(store)",
                     "new AccessReaderParamsRepository(store)",
                     "new AccessDoorPinsRepository(store)",
                     "new AccessDeviceModesRepository(store)",
                     "new AccessSwitchCardRepository(store)",
                     "new AccessTimeRepository(store)",
                     "new AccessDoorLinkRepository(store)",
                     "new AccessInterlockRepository(store)",
                     "new AccessElevatorRepository(store)",
                     "new AccessAutoClassRepository(store)",
                     "new AccessAlarmTimezoneRepository(store)",
                     "new DoorEventRepository(store)",
                     "new AccessEventInquiryRepository(store)",
                     "AccessAttendancePolicy.Build(",
                     "new AccessAnomalyRepository(store)",
                     "new AccessConfigSnapshotStore(",
                 })
        {
            Assert.Contains(repository, catalog);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "public AccessWindow(SqliteStore? store = null)",
                     "AccessPageCatalog.Load(_store, id)",
                     "Localizer.T(\"Access.Title\")",
                     "Localizer.T(\"Access.Export\")",
                     "Localizer.T(\"Access.NoStore\")",
                     "Localizer.T(\"Access.LoadFailed\")",
                     "Localizer.T(\"Access.Exported\")",
                     "File.WriteAllText(dialog.FileName",
                     "new UTF8Encoding(true)",
                     "Csv(",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 設定中心有門禁入口並開啟門禁視窗()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"AccessButton\"", xaml);
        Assert.Contains("Click=\"OnAccessClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "var window = new AccessWindow(_store);",
                     "private AccessWindow? _accessWindow;",
                     "if (_accessWindow is not null)",
                     "_accessWindow.Activate();",
                     "private void OnAccessClicked(object sender, RoutedEventArgs e) => OpenAccessWindow();",
                     "Localizer.T(\"Main.Access\")",
                     "Localizer.T(\"Main.AccessTip\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 設定中心側欄門禁入口開啟新版門禁視窗並還原原本頁面()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"NavAccess\"", xaml);
        Assert.DoesNotContain("x:Name=\"PageAccess\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var nav = SourceContract.BodyOf(code, "OnNavChanged");
        var branch = "if (visible == Localizer.T(\"Settings.NavAccess\"))";
        Assert.Contains(branch, nav);

        // 側欄門禁必須在新版視窗開啟後還原上一個頁面；若只把 PageAccess 顯示出來，
        // 操作員看到的仍是舊 UI（本節修正的原始症狀）。
        var branchAt = nav.IndexOf(branch, StringComparison.Ordinal);
        var pageMapAt = nav.IndexOf("PageGeneral.Visibility", StringComparison.Ordinal);
        Assert.True(branchAt >= 0 && branchAt < pageMapAt, "側欄門禁分支必須在頁面切換之前攔截");
        var accessBranch = nav[branchAt..];
        Assert.Contains("OpenAccessWindow();", accessBranch);
        Assert.Contains("SettingsNav.SelectedIndex = _lastSettingsNavIndex;", accessBranch);
        Assert.Contains("return;", accessBranch);
        Assert.Contains("_lastSettingsNavIndex = SettingsNav.SelectedIndex;", nav);
        Assert.Contains("private int _lastSettingsNavIndex;", code);
    }

    [Fact]
    public void 新版門禁視窗已移除進階設定入口且保留卡機表單攝影機欄位()
    {
        var accessXaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        Assert.DoesNotContain("AdvancedSettingsButton", accessXaml);
        Assert.DoesNotContain("AccessAdvancedSettingsButton", accessXaml);
        Assert.DoesNotContain("OnAdvancedSettingsClicked", accessXaml);
        foreach (var needle in new[]
                 {
                     "x:Name=\"DoorCameraBox\"", "x:Name=\"DoorOpenSecondsBox\"",
                     "x:Name=\"DoorCompareCardCheck\"", "x:Name=\"DoorCompareTimezoneCheck\"",
                     "x:Name=\"DoorCompareValidityCheck\"", "x:Name=\"DoorTimeGroupBox\"",
                     "x:Name=\"DoorFreeAccessBox\"", "x:Name=\"DoorAutoOpenBox\"",
                     "x:Name=\"DoorAntiPassbackBox\"", "x:Name=\"DoorRepeatCardBox\"",
                 })
        {
            Assert.Contains(needle, accessXaml);
        }

        var accessCode = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        Assert.DoesNotContain("OpenAdvancedSettings", accessCode);
        Assert.DoesNotContain("OnAdvancedSettingsClicked", accessCode);
        Assert.DoesNotContain("Access.AdvancedSettings", accessCode);
        foreach (var needle in new[]
                 {
                     "Settings.AccessDoorCameraLabel",
                     "Settings.AccessDoorOpenSecondsLabel",
                     "Settings.AccessDoorCompareCard",
                     "Settings.AccessDoorTimeGroupLabel",
                     "Settings.AccessDoorFreeAccessLabel",
                     "Settings.AccessDoorAutoOpenLabel",
                     "Settings.AccessDoorAntiPassbackLabel",
                     "Settings.AccessDoorRepeatCardLabel",
                     "SelectedDoorCameraId()",
                     "SelectedDoorGroupId(DoorAutoOpenBox)",
                 })
        {
            Assert.Contains(needle, accessCode);
        }

        var settingsCode = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var openAccess = SourceContract.BodyOf(settingsCode, "OpenAccessWindow");
        Assert.Contains("new AccessWindow(_store)", openAccess);
        Assert.DoesNotContain("OpenAdvancedSettings", settingsCode);
        Assert.DoesNotContain("ShowLegacyAccessPage", settingsCode);
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        Assert.DoesNotContain("Access.AdvancedSettings", i18n);
    }

    [Fact]
    public void 卡片與人員頁有新增修改刪除表單()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"CardEditor\"",
                     "x:Name=\"CardNoBox\"",
                     "x:Name=\"CardNameBox\"",
                     "x:Name=\"CardEnabledBox\"",
                     "Click=\"OnCardAddClicked\"",
                     "Click=\"OnCardUpdateClicked\"",
                     "Click=\"OnCardDeleteClicked\"",
                     "x:Name=\"EmployeeEditor\"",
                     "x:Name=\"EmployeeCardNoBox\"",
                     "x:Name=\"EmployeeEmpIdBox\"",
                     "x:Name=\"EmployeeNameBox\"",
                     "x:Name=\"EmployeeDeptBox\"",
                     "Click=\"OnEmployeeAddClicked\"",
                     "Click=\"OnEmployeeUpdateClicked\"",
                     "Click=\"OnEmployeeDeleteClicked\"",
                     "SelectionChanged=\"OnGridSelectionChanged\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "UpdateEditors(id);",
                     "id == \"cards\" ? Visibility.Visible : Visibility.Collapsed",
                     "id == \"employees\" ? Visibility.Visible : Visibility.Collapsed",
                     "new AccessCardRepository(_store).Add(",
                     "repo.Update(",
                     "new AccessCardRepository(_store).Delete(id)",
                     "new AccessEmployeeRepository(_store).Add(",
                     "new AccessEmployeeRepository(_store).Delete(id)",
                     "ListDepartments()",
                     "existing?.ValidFromUtc",
                     "existing?.Password",
                     "MessageBoxButton.YesNo",
                     "Localizer.T(\"Access.ConfirmDelete\")",
                     "Localizer.T(\"Access.SelectRow\")",
                     "Localizer.T(\"Access.Saved\")",
                     "Localizer.T(\"Access.SaveFailed\")",
                     "Localizer.T(\"Access.Deleted\")",
                     "Localizer.T(\"Access.DeleteFailed\")",
                     "Localizer.T(\"Access.Add\")",
                     "Localizer.T(\"Access.Update\")",
                     "Localizer.T(\"Access.Delete\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 控制器門與時段頁有新增修改刪除表單()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"DeviceEditor\"",
                     "x:Name=\"DeviceNameBox\"",
                     "x:Name=\"DeviceHostBox\"",
                     "x:Name=\"DevicePortBox\"",
                     "x:Name=\"DeviceProtocolBox\"",
                     "Click=\"OnDeviceAddClicked\"",
                     "Click=\"OnDeviceUpdateClicked\"",
                     "Click=\"OnDeviceDeleteClicked\"",
                     "x:Name=\"DoorEditor\"",
                     "x:Name=\"DoorDeviceBox\"",
                     "x:Name=\"DoorAddressBox\"",
                     "x:Name=\"DoorNameBox\"",
                     "x:Name=\"DoorDirectionBox\"",
                     "Click=\"OnDoorAddClicked\"",
                     "Click=\"OnDoorUpdateClicked\"",
                     "Click=\"OnDoorDeleteClicked\"",
                     "x:Name=\"TimeEditor\"",
                     "x:Name=\"TimeNameBox\"",
                     "x:Name=\"TimeHolidayBox\"",
                     "Click=\"OnTimeAddGroupClicked\"",
                     "Click=\"OnTimeDeleteGroupClicked\"",
                     "Click=\"OnTimeAddTimezoneClicked\"",
                     "Click=\"OnTimeDeleteTimezoneClicked\"",
                     "Click=\"OnTimeAddHolidayClicked\"",
                     "Click=\"OnTimeDeleteHolidayClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "DeviceEditor.Visibility = id == \"devices\" ? Visibility.Visible : Visibility.Collapsed",
                     "DoorEditor.Visibility = id == \"doors\" ? Visibility.Visible : Visibility.Collapsed",
                     "TimeEditor.Visibility = id == \"time\" ? Visibility.Visible : Visibility.Collapsed",
                     "new AccessDeviceRepository(_store).Add(",
                     "new AccessDeviceRepository(_store).Delete(id)",
                     "existing?.PollMs ?? 500",
                     "existing?.StationAddress ?? 0",
                     "new AccessDoorRepository(_store).Add(",
                     "new AccessDoorRepository(_store).Delete(id)",
                     "existing?.OpenSeconds ?? AccessDoorRepository.DefaultOpenSeconds",
                     "existing?.AntiPassbackMode ?? \"off\"",
                     "new AccessTimeRepository(_store).AddGroup(",
                     "new AccessTimeRepository(_store).DeleteGroup(id)",
                     "new AccessTimeRepository(_store).AddTimezone(",
                     "new AccessTimeRepository(_store).DeleteTimezone(id)",
                     "new AccessTimeRepository(_store).AddHoliday(day)",
                     "new AccessTimeRepository(_store).DeleteHoliday(id)",
                     "DateOnly.TryParse(TimeHolidayBox.Text.Trim()",
                     "SelectedTimeRow(",
                     "Localizer.T(\"Access.SelectDevice\")",
                     "Localizer.T(\"Access.BadHoliday\")",
                     "Localizer.T(\"Access.AddGroup\")",
                     "Localizer.T(\"Access.DeleteHoliday\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 權限群組與互鎖門連動頁有寫入表單()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"PermissionGroupEditor\"",
                     "x:Name=\"GroupCodeBox\"",
                     "x:Name=\"GroupNameBox\"",
                     "x:Name=\"GroupFloorBox\"",
                     "x:Name=\"GroupMultiDoorBox\"",
                     "x:Name=\"GroupLegalBox\"",
                     "x:Name=\"GroupAllTimeBox\"",
                     "Click=\"OnGroupAddClicked\"",
                     "Click=\"OnGroupUpdateClicked\"",
                     "Click=\"OnGroupDeleteClicked\"",
                     "x:Name=\"GroupMemberCardBox\"",
                     "Click=\"OnGroupMemberAddClicked\"",
                     "Click=\"OnGroupMemberRemoveClicked\"",
                     "x:Name=\"RulesEditor\"",
                     "x:Name=\"InterlockNameBox\"",
                     "Click=\"OnInterlockAddClicked\"",
                     "Click=\"OnInterlockDeleteClicked\"",
                     "x:Name=\"LinkSourceBox\"",
                     "x:Name=\"LinkTargetBox\"",
                     "x:Name=\"LinkModeBox\"",
                     "Click=\"OnLinkAddClicked\"",
                     "Click=\"OnLinkDeleteClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "PermissionGroupEditor.Visibility = id == \"permission-groups\" ? Visibility.Visible : Visibility.Collapsed",
                     "RulesEditor.Visibility = id == \"rules\" ? Visibility.Visible : Visibility.Collapsed",
                     "new AccessPermissionGroupRepository(_store).AddGroup(",
                     "new AccessPermissionGroupRepository(_store).UpdateGroup(",
                     "new AccessPermissionGroupRepository(_store).DeleteGroup(id)",
                     "new AccessPermissionGroupRepository(_store).UpsertMember(groupId, GroupMemberCardBox.Text.Trim())",
                     "new AccessPermissionGroupRepository(_store).RemoveMember(groupId, GroupMemberCardBox.Text.Trim())",
                     "new AccessInterlockRepository(_store).AddGroup(",
                     "new AccessInterlockRepository(_store).DeleteGroup(id)",
                     "new AccessDoorLinkRepository(_store).Add(source, target, mode)",
                     "new AccessDoorLinkRepository(_store).Delete(id)",
                     "SelectedTimeRow(Localizer.T(\"AccessKindInterlockGroup\"))",
                     "SelectedTimeRow(Localizer.T(\"AccessKindDoorLink\"))",
                     "LinkSourceBox.DisplayMemberPath = \"Name\"",
                     "Localizer.T(\"Access.SelectGroup\")",
                     "Localizer.T(\"Access.SelectDoor\")",
                     "Localizer.T(\"Access.UpdateGroup\")",
                     "Localizer.T(\"Access.AddMember\")",
                     "Localizer.T(\"Access.RemoveMember\")",
                     "Localizer.T(\"Access.AddLink\")",
                     "Localizer.T(\"Access.DeleteLink\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 電梯樓層與自動班別告警時區頁有寫入表單()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"ElevatorEditor\"",
                     "x:Name=\"ElevatorNoBox\"",
                     "x:Name=\"ElevatorNameBox\"",
                     "x:Name=\"ElevatorAccessBox\"",
                     "x:Name=\"ElevatorUploadBox\"",
                     "Click=\"OnElevatorAddClicked\"",
                     "Click=\"OnElevatorUpdateClicked\"",
                     "Click=\"OnElevatorDeleteClicked\"",
                     "x:Name=\"RelayIdBox\"",
                     "x:Name=\"RelayNameBox\"",
                     "Click=\"OnRelaySetClicked\"",
                     "x:Name=\"DoorElevatorDoorBox\"",
                     "x:Name=\"DoorElevatorNoBox\"",
                     "Click=\"OnDoorElevatorSetClicked\"",
                     "x:Name=\"AutoEditor\"",
                     "x:Name=\"AutoClassCodeBox\"",
                     "x:Name=\"AutoStartBox\"",
                     "x:Name=\"AutoEndBox\"",
                     "x:Name=\"AutoWeekdayBox\"",
                     "Click=\"OnAutoAddClicked\"",
                     "Click=\"OnAutoUpdateClicked\"",
                     "Click=\"OnAutoDeleteClicked\"",
                     "x:Name=\"TzNoBox\"",
                     "x:Name=\"TzData1Box\"",
                     "x:Name=\"TzData2Box\"",
                     "x:Name=\"TzDurationBox\"",
                     "Click=\"OnTzAddClicked\"",
                     "Click=\"OnTzUpdateClicked\"",
                     "Click=\"OnTzDeleteClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "ElevatorEditor.Visibility = id == \"elevator\" ? Visibility.Visible : Visibility.Collapsed",
                     "AutoEditor.Visibility = id == \"auto\" ? Visibility.Visible : Visibility.Collapsed",
                     "new AccessElevatorRepository(_store).AddElevator(",
                     "new AccessElevatorRepository(_store).UpdateElevator(",
                     "new AccessElevatorRepository(_store).DeleteElevator(id)",
                     "new AccessElevatorRepository(_store).SetRelayName(relayId, NullIfEmpty(RelayNameBox.Text))",
                     "new AccessElevatorRepository(_store).SetDoorElevator(doorId, NullIfEmpty(DoorElevatorNoBox.Text))",
                     "new AccessElevatorRepository(_store).GetElevator(elevatorId)",
                     "new AccessAutoClassRepository(_store).Add(",
                     "new AccessAutoClassRepository(_store).Update(",
                     "new AccessAutoClassRepository(_store).Delete(id)",
                     "new AccessAlarmTimezoneRepository(_store).Add(",
                     "new AccessAlarmTimezoneRepository(_store).Update(",
                     "new AccessAlarmTimezoneRepository(_store).Delete(id)",
                     "SelectedTimeRow(Localizer.T(\"AccessKindElevator\"))",
                     "SelectedTimeRow(Localizer.T(\"AccessKindAutoClass\"))",
                     "SelectedTimeRow(Localizer.T(\"AccessKindAlarmTimezone\"))",
                     "Localizer.T(\"Access.SelectElevator\")",
                     "Localizer.T(\"Access.SelectAutoClass\")",
                     "Localizer.T(\"Access.SelectTz\")",
                     "Localizer.T(\"Access.SetRelay\")",
                     "Localizer.T(\"Access.SetDoorElevator\")",
                     "Localizer.T(\"Access.AddAutoClass\")",
                     "Localizer.T(\"Access.DeleteTz\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 反脅迫區段個人對應與訪客頁有寫入表單()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"PeopleAdvancedEditor\"",
                     "x:Name=\"DuressCardBox\"",
                     "x:Name=\"DuressCodeBox\"",
                     "Click=\"OnDuressSetClicked\"",
                     "Click=\"OnDuressDeleteClicked\"",
                     "x:Name=\"BlockStartBox\"",
                     "x:Name=\"BlockEndBox\"",
                     "Click=\"OnBlockAddClicked\"",
                     "Click=\"OnBlockUpdateClicked\"",
                     "Click=\"OnBlockDeleteClicked\"",
                     "x:Name=\"PersonDoorEditor\"",
                     "x:Name=\"PersonDoorCardBox\"",
                     "x:Name=\"PersonDoorNoBox\"",
                     "x:Name=\"PersonDoorModeBox\"",
                     "Click=\"OnPersonDoorAddClicked\"",
                     "Click=\"OnPersonDoorUpdateClicked\"",
                     "Click=\"OnPersonDoorDeleteClicked\"",
                     "Click=\"OnPersonDoorClearClicked\"",
                     "x:Name=\"VisitorEditor\"",
                     "x:Name=\"VisitorNameBox\"",
                     "x:Name=\"VisitorCompanyBox\"",
                     "x:Name=\"VisitorHostBox\"",
                     "x:Name=\"VisitorIdNumberBox\"",
                     "x:Name=\"VisitorEscortBox\"",
                     "x:Name=\"VisitorNoteBox\"",
                     "x:Name=\"VisitorCardBox\"",
                     "Click=\"OnVisitorIssueClicked\"",
                     "Click=\"OnVisitorUpdateClicked\"",
                     "Click=\"OnVisitorCheckInClicked\"",
                     "Click=\"OnVisitorCheckOutClicked\"",
                     "Click=\"OnVisitorRevokeClicked\"",
                     "Click=\"OnVisitorDeleteClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "PeopleAdvancedEditor.Visibility = id == \"people-advanced\" ? Visibility.Visible : Visibility.Collapsed",
                     "PersonDoorEditor.Visibility = id == \"people-advanced\" ? Visibility.Visible : Visibility.Collapsed",
                     "VisitorEditor.Visibility = id == \"visitors\" ? Visibility.Visible : Visibility.Collapsed",
                     "new AccessDuressCodeRepository(_store).Set(",
                     "new AccessDuressCodeRepository(_store).Delete(",
                     "new AccessBlockCardRepository(_store).Add(",
                     "new AccessBlockCardRepository(_store).Update(",
                     "new AccessBlockCardRepository(_store).Delete(id)",
                     "new AccessPersonDoorRepository(_store).Add(",
                     "new AccessPersonDoorRepository(_store).Update(",
                     "new AccessPersonDoorRepository(_store).Delete(id)",
                     "new AccessPersonDoorRepository(_store).ClearAll()",
                     "new AccessVisitorCardRepository(_store).Issue(",
                     "createCard: true",
                     "static (repo, id) => repo.CheckIn(id)",
                     "static (repo, id) => repo.CheckOut(id)",
                     "static (repo, id) => repo.Revoke(id)",
                     "private void RunVisitorAction(",
                     "new AccessVisitorCardRepository(_store).Delete(id)",
                     "SelectedTimeRow(Localizer.T(\"AccessKindBlock\"))",
                     "SelectedTimeRow(Localizer.T(\"AccessKindPersonDoor\"))",
                     "Localizer.T(\"Access.SelectBlock\")",
                     "Localizer.T(\"Access.SelectPersonDoor\")",
                     "Localizer.T(\"Access.SetDuress\")",
                     "Localizer.T(\"Access.ClearAllPersonDoors\")",
                     "Localizer.T(\"Access.IssueVisitor\")",
                     "Localizer.T(\"Access.Revoke\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 緊急全開與訪客預約頁有寫入表單()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"EmergencyEditor\"",
                     "x:Name=\"EmergencyScopeBox\"",
                     "x:Name=\"EmergencyGroupBox\"",
                     "Click=\"OnEmergencyTriggerClicked\"",
                     "Click=\"OnEmergencyReleaseClicked\"",
                     "x:Name=\"ReservationEditor\"",
                     "x:Name=\"ResNameBox\"",
                     "x:Name=\"ResCompanyBox\"",
                     "x:Name=\"ResHostBox\"",
                     "x:Name=\"ResIdNumberBox\"",
                     "x:Name=\"ResFromBox\"",
                     "x:Name=\"ResToBox\"",
                     "x:Name=\"ResCardBox\"",
                     "Click=\"OnResAddClicked\"",
                     "Click=\"OnResConvertClicked\"",
                     "Click=\"OnResCancelClicked\"",
                     "Click=\"OnResDeleteClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "EmergencyEditor.Visibility = id == \"emergency\" ? Visibility.Visible : Visibility.Collapsed",
                     "ReservationEditor.Visibility = id == \"visitors\" ? Visibility.Visible : Visibility.Collapsed",
                     "new AccessEmergencyRepository(_store).Trigger(scope, groupId, \"desktop\", null, DateTime.UtcNow)",
                     "new AccessEmergencyRepository(_store).ReleaseActive(null, DateTime.UtcNow)",
                     "Localizer.T(\"Access.ConfirmEmergency\")",
                     "Localizer.T(\"Access.ConfirmRelease\")",
                     "created ? \"Access.EmergencyTriggered\" : \"Access.EmergencyAlready\"",
                     "new AccessVisitorReservationRepository(_store).Add(",
                     "new AccessVisitorReservationRepository(_store).Convert(id, NullIfEmpty(ResCardBox.Text), createCard: true)",
                     "new AccessVisitorReservationRepository(_store).Cancel(id)",
                     "new AccessVisitorReservationRepository(_store).Delete(id)",
                     "private static bool TryParseLocalTime(",
                     "Localizer.T(\"Access.BadTime\")",
                     "private long? SelectedIdAt(int index)",
                     "private long? SelectedVisitorCardId()",
                     "private long? SelectedReservationId()",
                     "Localizer.T(\"Access.SelectReservation\")",
                     "Localizer.T(\"Access.SelectVisitorRow\")",
                     "Localizer.T(\"Access.ConvertReservation\")",
                     "Localizer.T(\"Access.CancelReservation\")",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "Localizer.T(\"AccessKindVisitor\")",
                     "Localizer.T(\"AccessKindReservation\")",
                     "new AccessVisitorReservationRepository(store).List()",
                 })
        {
            Assert.Contains(needle, catalog);
        }
    }

    [Fact]
    public void 權限群組矩陣與電梯樓層繼電器對應有寫入控制()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MatrixDoorBox\"",
                     "x:Name=\"MatrixSlotBox\"",
                     "x:Name=\"MatrixEnabledBox\"",
                     "Click=\"OnMatrixSetClicked\"",
                     "Click=\"OnMatrixRemoveClicked\"",
                     "x:Name=\"ElevatorRelayNoBox\"",
                     "x:Name=\"ElevatorRelayIdBox\"",
                     "Click=\"OnRelayAddClicked\"",
                     "Click=\"OnRelayDeleteClicked\"",
                     "Click=\"OnRelayClearClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "new AccessPermissionGroupRepository(_store).SetMatrixCell(",
                     "MatrixEnabledBox.IsChecked == true);",
                     "Localizer.T(\"Access.SetMatrix\")",
                     "Localizer.T(\"Access.RemoveMatrix\")",
                     "new AccessElevatorRelayRepository(_store).Set(ElevatorRelayNoBox.Text.Trim(), relayId)",
                     "new AccessElevatorRelayRepository(_store).Delete(ElevatorRelayNoBox.Text.Trim(), relayId)",
                     "new AccessElevatorRepository(_store).SetRelayName(relayId, null)",
                     "Localizer.T(\"Access.AddElevatorRelay\")",
                     "Localizer.T(\"Access.DeleteElevatorRelay\")",
                     "Localizer.T(\"Access.ClearRelayName\")",
                     "Localizer.T(\"AccessKindElevatorRelay\")",
                     "ElevatorRelayNoBox.Text = cells[2]?.ToString() ?? string.Empty;",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        Assert.Contains("new AccessElevatorRelayRepository(store).List()", catalog);
    }

    [Fact]
    public void 刷卡記錄頁有筆數上限記憶與匯出前確認()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"EventsEditor\"",
                     "x:Name=\"EventsLimitBox\"",
                     "Click=\"OnEventsApplyClicked\"",
                     "x:Name=\"EventsHintText\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "EventsEditor.Visibility = id == \"events\" ? Visibility.Visible : Visibility.Collapsed",
                     "EventsLimitBox.Text = AccessPageCatalog.ReadEventsLimit(_store).ToString(CultureInfo.InvariantCulture);",
                     "AccessPageCatalog.SaveEventsLimit(_store, value)",
                     "value < AccessPageCatalog.MinEventsLimit",
                     "Localizer.T(\"Access.BadLimit\")",
                     "Localizer.T(\"Access.ExportHint\")",
                     "Localizer.T(\"Access.ExportConfirm\")",
                     "EventsHintText.Text = hint;",
                     "Localizer.T(\"AccessColLimit\")",
                     "Localizer.T(\"Access.Apply\")",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public const string EventsLimitKey = \"access.eventsLimit\";",
                     "public const int DefaultEventsLimit = 200;",
                     "public static int ReadEventsLimit(SqliteStore store)",
                     "public static int SaveEventsLimit(SqliteStore store, int value)",
                     "new SettingsRepository(store).GetOrDefault(EventsLimitKey",
                     "new SettingsRepository(store).Set(EventsLimitKey",
                     "new DoorEventQuery(FromUtc: from, Limit: limit)",
                 })
        {
            Assert.Contains(needle, catalog);
        }
    }

    [Fact]
    public void 刷卡記錄頁有近N天條件與CSV檔名含天數與筆數()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"EventsDaysBox\"",
                     "x:Name=\"EventsDaysLabel\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "EventsDaysBox.Text = AccessPageCatalog.ReadEventsDays(_store).ToString(CultureInfo.InvariantCulture);",
                     "AccessPageCatalog.SaveEventsDays(_store, days)",
                     "days < AccessPageCatalog.MinEventsDays",
                     "days > AccessPageCatalog.MaxEventsDays",
                     "Localizer.T(\"Access.BadDays\")",
                     "Localizer.T(\"AccessColDays\")",
                     "AccessPageCatalog.EventsExportFileName(_store)",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public const string EventsDaysKey = \"access.eventsDays\";",
                     "public const int DefaultEventsDays = 7;",
                     "public const int MinEventsDays = 1;",
                     "public const int MaxEventsDays = 365;",
                     "public static int ReadEventsDays(SqliteStore store)",
                     "public static int SaveEventsDays(SqliteStore store, int value)",
                     "public static string EventsExportFileName(SqliteStore store)",
                     "DateTime.UtcNow.AddDays(-ReadEventsDays(store))",
                     "$\"access-events-{ReadEventsDays(store)}d-limit{ReadEventsLimit(store)}.csv\"",
                 })
        {
            Assert.Contains(needle, catalog);
        }
    }

    [Fact]
    public void 刷卡記錄匯出首行註解可選並記在設定()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        Assert.Contains("x:Name=\"EventsCommentBox\"", xaml);

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "EventsCommentBox.Content = Localizer.T(\"AccessColComment\");",
                     "EventsCommentBox.IsChecked = AccessPageCatalog.ReadEventsComment(_store);",
                     "AccessPageCatalog.SaveEventsComment(_store, EventsCommentBox.IsChecked == true);",
                     "AccessPageCatalog.ReadEventsComment(_store)",
                     "AccessPageCatalog.EventsCommentLine(_store)",
                     "Localizer.T(\"Access.ExportHintComment\")",
                     "AccessPageCatalog.EventsCommentLine(_store)",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public const string EventsCommentKey = \"access.eventsComment\";",
                     "public static bool ReadEventsComment(SqliteStore store)",
                     "public static bool SaveEventsComment(SqliteStore store, bool enabled)",
                     "public static string EventsCommentLine(SqliteStore store)",
                     "GetOrDefault(EventsCommentKey, \"1\") != \"0\"",
                     "# access-events days={0} limit={1} exported={2}",
                 })
        {
            Assert.Contains(needle, catalog);
        }
    }

    [Fact]
    public void 其他頁面匯出也帶首行註解()
    {
        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "var withComment = _store is not null && AccessPageCatalog.ReadEventsComment(_store);",
                     "AccessPageCatalog.ExportCommentLine(_currentPage, table.Rows.Count)",
                     "AccessPageCatalog.EventsCommentLine(_store)",
                     "_currentPage == \"events\"",
                 })
        {
            Assert.Contains(needle, code);
        }
        // 首行註解對所有頁面生效（不再限定 events 頁）。
        Assert.DoesNotContain("_currentPage != \"events\" || AccessPageCatalog.ReadEventsComment", code);

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public static string ExportCommentLine(string pageId, int rows)",
                     "# helivms-access page={0} rows={1} exported={2}",
                 })
        {
            Assert.Contains(needle, catalog);
        }
    }

    [Fact]
    public void 門禁視窗重設計有主題搜尋與五個補齊表單()
    {
        Assert.True(Exists("src", "HeliVMS.App", "AccessTheme.xaml"));
        var theme = Read("src", "HeliVMS.App", "AccessTheme.xaml");
        foreach (var needle in new[]
                 {
                     "Access.Bg",
                     "Access.Surface",
                     "Access.NavPanel",
                     "Access.HeaderBar",
                     "Access.ContentCard",
                     "Access.Grid",
                     "Access.SuccessButton",
                     "Access.DangerButton",
                     "Access.EmptyState",
                 })
        {
            Assert.Contains(needle, theme);
        }

        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "AccessTheme.xaml",
                     "x:Name=\"NavTitleText\"",
                     "x:Name=\"NavSubtitleText\"",
                     "x:Name=\"PageSubtitleText\"",
                     "x:Name=\"SearchBox\"",
                     "x:Name=\"FilterCountText\"",
                     "x:Name=\"EmptyText\"",
                     "x:Name=\"EditorHost\"",
                     "x:Name=\"ReaderEditor\"",
                     "x:Name=\"ReaderDoorBox\"",
                     "Click=\"OnReaderSaveClicked\"",
                     "Click=\"OnReaderPinSaveClicked\"",
                     "Click=\"OnReaderPinClearClicked\"",
                     "x:Name=\"SwitchCardEditor\"",
                     "Click=\"OnSwitchCardAddClicked\"",
                     "Click=\"OnSwitchCardUpdateClicked\"",
                     "Click=\"OnSwitchCardDeleteClicked\"",
                     "x:Name=\"ModesEditor\"",
                     "Click=\"OnModesSaveClicked\"",
                     "x:Name=\"TimeCalendarEditor\"",
                     "Click=\"OnCalAddClicked\"",
                     "Click=\"OnCalDeleteClicked\"",
                     "Click=\"OnCalSetTypeClicked\"",
                     "x:Name=\"CardsPermissionsEditor\"",
                     "Click=\"OnPermSetClicked\"",
                     "Click=\"OnPermRevokeClicked\"",
                     "TextChanged=\"OnSearchChanged\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void ApplyGridFilter()",
                     "view.RowFilter = string.Join(\" OR \", clauses);",
                     "Localizer.T(\"Access.FilterCount\")",
                     "EmptyText.Visibility = table.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;",
                     "FindResource(\"NavButton\")",
                     "FindResource(\"NavGroupTitle\")",
                     "new AccessReaderParamsRepository(_store);",
                     "repo.Get(doorId) ?? new AccessReaderParams()",
                     "new AccessDoorPinsRepository(_store).Clear(doorId)",
                     "new AccessSwitchCardRepository(_store).Add(",
                     "new AccessDeviceModesRepository(_store).Set(",
                     "AccessDeviceModesRules.DirectionModes",
                     "new AccessTimeRepository(_store).SetZoneType(zoneId, NullIfEmpty(CalTypeBox.Text))",
                     "new AccessPermissionRepository(_store).Set(cardId, doorId, PermAllowedBox.IsChecked == true)",
                     "new AccessPermissionRepository(_store).Revoke(cardId, doorId)",
                     "Localizer.T(\"Access.ReaderSave\")",
                     "Localizer.T(\"Access.ModesSave\")",
                     "Localizer.T(\"Access.PermSet\")",
                     "Localizer.T(\"Access.SearchHint\")",
                     "Localizer.T(\"Access.EmptyHint\")",
                     "Localizer.T(\"Access.NavSubtitle\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 門禁視窗有右側抽屜鍵盤操作與記錄異常備份表單()
    {
        var theme = Read("src", "HeliVMS.App", "AccessTheme.xaml");
        foreach (var needle in new[] { "Access.Drawer", "Access.DrawerHeader", "Access.DrawerTitle", "Access.DrawerCard" })
        {
            Assert.Contains(needle, theme);
        }

        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "PreviewKeyDown=\"OnWindowKeyDown\"",
                     "PreviewKeyDown=\"OnGridKeyDown\"",
                     "x:Name=\"EditorDrawer\"",
                     "x:Name=\"DrawerTitleText\"",
                     "Click=\"OnDrawerCloseClicked\"",
                     "x:Name=\"RecordsEditor\"",
                     "x:Name=\"RecDaysBox\"",
                     "x:Name=\"RecCardBox\"",
                     "x:Name=\"RecGrantedBox\"",
                     "Click=\"OnRecApplyClicked\"",
                     "x:Name=\"AnomalyEditor\"",
                     "x:Name=\"AnomalyEnabledBox\"",
                     "Click=\"OnAnomalySaveClicked\"",
                     "Click=\"OnAnomalyRunClicked\"",
                     "x:Name=\"MaintenanceEditor\"",
                     "Click=\"OnMaintExportClicked\"",
                     "Click=\"OnMaintSnapshotClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }
        // 所有表單都收進抽屜卡片樣式（不再用頁面上的 Access.FormCard）。
        Assert.DoesNotContain("Access.FormCard", xaml);
        Assert.Equal(36, xaml.Split("Style=\"{StaticResource Access.DrawerCard}\"").Length - 1);

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void OnDrawerCloseClicked(object sender, RoutedEventArgs e) => EditorDrawer.Visibility = Visibility.Collapsed;",
                     "private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)",
                     "e.Key == System.Windows.Input.Key.Escape && EditorDrawer.Visibility == Visibility.Visible",
                     "e.Key == System.Windows.Input.Key.Enter && EditorDrawer.Visibility == Visibility.Visible",
                     "private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)",
                     "private bool InvokePrimaryAction()",
                     "private bool FocusFirstInput()",
                     "button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));",
                     "EditorDrawer.Visibility = hasEditor ? Visibility.Visible : Visibility.Collapsed;",
                     "DrawerTitleText.Text = page is null ? Localizer.T(\"Access.DrawerTitle\") : Localizer.T(page.TitleKey);",
                     "AccessPageCatalog.SaveRecordsDays(_store, days)",
                     "AccessPageCatalog.SaveRecordsCard(_store, RecCardBox.Text)",
                     "AccessPageCatalog.SaveRecordsGranted(_store, RecGrantedBox.SelectedItem as string)",
                     "AccessAnomalySchedulePolicy.IsValidIntervalHours(interval)",
                     "AccessAnomalySchedulePolicy.EnabledSettingKey",
                     "new HeliVMS.Alarms.AccessAnomalyMonitor(_store)",
                     "new AccessConfigBackupRepository(_store).Export()",
                     "new AccessConfigSnapshotStore(dir).Save(json)",
                     "Localizer.T(\"Access.DrawerTitle\")",
                     "Localizer.T(\"Access.AnomalyRun\")",
                     "Localizer.T(\"Access.BackupExport\")",
                     "Localizer.T(\"Access.BackupSnapshot\")",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public const string RecordsDaysKey = \"access.recordsDays\";",
                     "public const string RecordsLimitKey = \"access.recordsLimit\";",
                     "public const string RecordsCardKey = \"access.recordsCard\";",
                     "public const string RecordsGrantedKey = \"access.recordsGranted\";",
                     "public static int ReadRecordsDays(SqliteStore store)",
                     "public static void SaveRecordsGranted(SqliteStore store, string? granted)",
                     "CardNo: card.Length == 0 ? null : card,",
                     "FromUtc: DateTime.UtcNow.AddDays(-ReadRecordsDays(store)),",
                 })
        {
            Assert.Contains(needle, catalog);
        }
    }

    [Fact]
    public void 出勤排程與備份匯入表單齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "MouseDoubleClick=\"OnGridDoubleClick\"",
                     "x:Name=\"AttendanceEditor\"",
                     "x:Name=\"FormatPickBox\"",
                     "x:Name=\"FormatNameBox\"",
                     "x:Name=\"FormatDelimiterBox\"",
                     "x:Name=\"FormatOrderBox\"",
                     "x:Name=\"FormatDateFormatBox\"",
                     "Click=\"OnFormatSaveClicked\"",
                     "Click=\"OnFormatDeleteClicked\"",
                     "x:Name=\"SchedPickBox\"",
                     "x:Name=\"SchedDeviceBox\"",
                     "x:Name=\"SchedFormatBox\"",
                     "x:Name=\"SchedIntervalBox\"",
                     "Click=\"OnSchedSaveClicked\"",
                     "Click=\"OnSchedDeleteClicked\"",
                     "Click=\"OnSchedRunClicked\"",
                     "x:Name=\"MaintImportDryRunButton\"",
                     "Click=\"OnMaintImportDryRunClicked\"",
                     "x:Name=\"MaintImportButton\"",
                     "Click=\"OnMaintImportClicked\"",
                     "x:Name=\"MaintRollbackButton\"",
                     "Click=\"OnMaintRollbackClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void OnGridDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)",
                     "AttendanceEditor.Visibility = id == \"attendance-records\" ? Visibility.Visible : Visibility.Collapsed",
                     "var repo = new AccessRecordFormatsRepository(_store);",
                     "var saved = repo.Save(",
                     "new AccessRecordFormatsRepository(_store).Delete(formatId)",
                     "new AccessRecordSchedulesRepository(_store).Save(",
                     "new AccessRecordSchedulesRepository(_store).Delete(scheduleId)",
                     "new AccessRecordImportService(_store).RunSchedule(scheduleId, null, DateTime.UtcNow)",
                     "new AccessConfigBackupRepository(_store).Import(json, dryRun: true, ImportModeOf(MaintModeBox.SelectedItem))",
                     "new AccessConfigBackupRepository(_store).Import(json, dryRun: false, ImportModeOf(MaintModeBox.SelectedItem))",
                     "new AccessConfigSnapshotStore(dir).Read(name)",
                     "private string? PickBackupJson()",
                     "private void ReportImport(AccessConfigBackupImportReport report)",
                     "Localizer.T(\"Access.ConfirmImport\")",
                     "Localizer.T(\"Access.SelectSnapshot\")",
                     "Localizer.T(\"Access.ImportDryRun\")",
                     "Localizer.T(\"Access.RollbackSnapshot\")",
                     "Localizer.T(\"Access.SchedRun\")",
                     "Localizer.T(\"Access.FormatSave\")",
                     "Localizer.T(\"AccessColFieldOrder\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 卡片展延與報表每日日期檔齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"CardExtendBox\"",
                     "x:Name=\"CardExtendLabel\"",
                     "Click=\"OnCardExtendClicked\"",
                     "x:Name=\"ReportsEditor\"",
                     "x:Name=\"ReportDaysBox\"",
                     "Click=\"OnReportExportClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void OnCardExtendClicked(object sender, RoutedEventArgs e)",
                     "var newValidTo = (card.ValidToUtc ?? DateTime.UtcNow).AddDays(days);",
                     "repo.Update(id, card.CardNo, card.Name, card.ValidFromUtc, newValidTo, card.Enabled);",
                     "private void OnReportExportClicked(object sender, RoutedEventArgs e)",
                     "ReportsEditor.Visibility = id == \"reports\" ? Visibility.Visible : Visibility.Collapsed",
                     "AccessDailyReport.Build(result.Rows, columns, TimeSpan.Zero)",
                     "new Microsoft.Win32.OpenFolderDialog",
                     "File.WriteAllText(Path.Combine(dialog.FolderName, file.FileName), file.Content, new UTF8Encoding(true));",
                     "Localizer.T(\"Access.ExtendCard\")",
                     "Localizer.T(\"Access.ReportDailyExport\")",
                     "Localizer.T(\"Access.ReportExported\")",
                     "Localizer.T(\"AccessColExtendDays\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 卡片匯入與模擬判定解碼表單齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"CardCsvButton\"",
                     "Click=\"OnCardCsvImportClicked\"",
                     "x:Name=\"ToolsEditor\"",
                     "x:Name=\"ToolCardBox\"",
                     "x:Name=\"ToolDoorBox\"",
                     "x:Name=\"ToolAtBox\"",
                     "x:Name=\"ToolRawBox\"",
                     "x:Name=\"ToolResultText\"",
                     "Click=\"OnToolEvalClicked\"",
                     "Click=\"OnToolDecodeClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void OnCardCsvImportClicked(object sender, RoutedEventArgs e)",
                     "var parsed = AccessCardCsv.Parse(File.ReadAllText(dialog.FileName));",
                     "repo.Add(row.CardNo, row.Name, row.ValidFromUtc, row.ValidToUtc, row.Enabled);",
                     "Localizer.T(\"Access.CardCsvImported\")",
                     "private void OnToolEvalClicked(object sender, RoutedEventArgs e)",
                     "ToolsEditor.Visibility = id == \"tools\" ? Visibility.Visible : Visibility.Collapsed",
                     "AccessDecision.Evaluate(card, door, atUtc, windows, time.HolidaySet(), TimeSpan.Zero)",
                     "time.ListWindowsForGroup(groupId)",
                     "new HeliVMS.Devices.Pongee.PongeeRecordParser().Parse(ToolRawBox.Text ?? string.Empty)",
                     "private void OnToolDecodeClicked(object sender, RoutedEventArgs e)",
                     "Localizer.T(\"Access.ToolResult\")",
                     "Localizer.T(\"Access.ToolDecoded\")",
                     "Localizer.T(\"Access.CardCsvImport\")",
                     "Localizer.T(\"Access.ToolEval\")",
                     "Localizer.T(\"Access.ToolDecode\")",
                     "Localizer.T(\"AccessColRaw\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 卡片批次與即時監看齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"CardBatchEnableButton\"",
                     "Click=\"OnCardBatchEnableClicked\"",
                     "x:Name=\"CardBatchDisableButton\"",
                     "Click=\"OnCardBatchDisableClicked\"",
                     "x:Name=\"CardBatchDeleteButton\"",
                     "Click=\"OnCardBatchDeleteClicked\"",
                     "x:Name=\"MonitorEditor\"",
                     "Click=\"OnMonitorToggleClicked\"",
                     "x:Name=\"MonitorStatusText\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "using System.Windows.Threading;",
                     "private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(2) };",
                     "private List<long> VisibleCardIds()",
                     "private void RunCardBatch(Action<AccessCardRepository, long, AccessCard> action)",
                     "repo.Update(id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, true)",
                     "repo.Update(id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, false)",
                     "RunCardBatch(static (repo, id, _) => repo.Delete(id))",
                     "Localizer.T(\"Access.ConfirmBatch\")",
                     "Localizer.T(\"Access.BatchDone\")",
                     "private void OnMonitorToggleClicked(object sender, RoutedEventArgs e)",
                     "private void StopMonitor()",
                     "private void OnMonitorTick(object? sender, EventArgs e)",
                     "new DoorEventRepository(_store).ListAfterId(_monitorLastId, 100)",
                     "table.Rows.InsertAt(row, 0);",
                     "MonitorToggleButton.Content = Localizer.T(\"Access.MonitorStop\")",
                     "MonitorStatusText.Text = string.Format(CultureInfo.InvariantCulture, Localizer.T(\"Access.MonitorNew\"), events.Count)",
                     "Closed += (_, _) => StopMonitor();",
                     "if (id != \"monitor\")",
                     "Localizer.T(\"Access.BatchEnable\")",
                     "Localizer.T(\"Access.MonitorStart\")",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 報表欄位匯入模式與監看間隔齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"ReportColsBox\"",
                     "x:Name=\"MaintModeBox\"",
                     "x:Name=\"MonitorIntervalBox\"",
                     "Click=\"OnMonitorApplyClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "AccessReportColumns.TryParse(ReportColsBox.Text, out var columns)",
                     "AccessDailyReport.Build(result.Rows, columns, TimeSpan.Zero)",
                     "ImportModeOf(MaintModeBox.SelectedItem)",
                     "AccessConfigImportModes.TryParse(text, out var mode) ? mode : AccessConfigImportMode.Overwrite",
                     "MaintModeBox.ItemsSource = new[] { \"overwrite\", \"skip\", \"addonly\" };",
                     "_monitorTimer.Interval = TimeSpan.FromSeconds(seconds);",
                     "private void OnMonitorApplyClicked(object sender, RoutedEventArgs e)",
                     "Localizer.T(\"Access.BadReportCols\")",
                     "Localizer.T(\"Access.MonitorIntervalSet\")",
                     "Localizer.T(\"AccessColReportCols\")",
                     "Localizer.T(\"AccessColImportMode\")",
                     "Localizer.T(\"AccessColIntervalSeconds\")",
                 })
        {
            Assert.Contains(needle, code);
        }

        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        foreach (var needle in new[] { "桌面 AccessWindow vs Web 門禁對照表", "§384", "overwrite／skip／addonly" })
        {
            Assert.Contains(needle, redesign);
        }
    }

    [Fact]
    public void 時段區段假日類型與報表欄位記憶齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"CalDaysBox\"",
                     "x:Name=\"CalStartBox\"",
                     "x:Name=\"CalEndBox\"",
                     "Click=\"OnCalSegSaveClicked\"",
                     "x:Name=\"CalHolidayKindBox\"",
                     "Click=\"OnCalHolidayKindClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private void OnCalSegSaveClicked(object sender, RoutedEventArgs e)",
                     "new AccessTimeRepository(_store).SetSegments(",
                     "[new AccessTimeWindow(ParseInt(CalDaysBox.Text, 127), startMinute, endMinute)]",
                     "private static bool TryParseClock(string? text, out int minutes)",
                     "TimeOnly.TryParseExact(text?.Trim(), new[] { \"HH:mm\", \"H:mm\" }",
                     "private void OnCalHolidayKindClicked(object sender, RoutedEventArgs e)",
                     "CalHolidayKindBox.ItemsSource = AccessHolidayKinds.All;",
                     "new AccessTimeRepository(_store).SetHolidayKind(holidayId, kind)",
                     "AccessPageCatalog.SaveReportCols(_store, ReportColsBox.Text);",
                     "ReportColsBox.Text = AccessPageCatalog.ReadReportCols(_store);",
                     "Localizer.T(\"Access.SegSave\")",
                     "Localizer.T(\"Access.HolidayKindSet\")",
                     "Localizer.T(\"Access.BadClock\")",
                     "Localizer.T(\"AccessColHolidayKind\")",
                     "Localizer.T(\"AccessColFromTime\")",
                     "Localizer.T(\"AccessColToTime\")",
                 })
        {
            Assert.Contains(needle, code);
        }

        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public const string ReportColsKey = \"access.reportCols\";",
                     "public static string ReadReportCols(SqliteStore store)",
                     "public static void SaveReportCols(SqliteStore store, string? cols)",
                 })
        {
            Assert.Contains(needle, catalog);
        }

        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        Assert.Contains("§385", redesign);
        Assert.DoesNotContain("尚未在桌面提供表單", redesign);
    }

    [Fact]
    public void 多段時段編輯與卡片匯入略過已存在()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        foreach (var needle in new[] { "x:Name=\"CalSegmentsBox\"", "x:Name=\"CalSegmentsLabel\"" })
        {
            Assert.Contains(needle, xaml);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private static bool TryParseSegments(string? text, out List<AccessTimeWindow> windows)",
                     "text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)",
                     "cells.Length != 3",
                     "if (!string.IsNullOrWhiteSpace(CalSegmentsBox.Text))",
                     "if (!TryParseSegments(CalSegmentsBox.Text, out windows))",
                     "new AccessTimeRepository(_store).SetSegments(zoneId, windows);",
                     "Localizer.T(\"AccessColSegments\")",
                     "if (repo.FindByCardNo(row.CardNo) is not null)",
                     "skipped++;",
                     "Localizer.T(\"Access.CardCsvImported\"), imported, skipped, errors)",
                 })
        {
            Assert.Contains(needle, code);
        }

        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        Assert.Contains("已匯入 {0} 張卡（略過 {1} 張已存在、錯誤 {2} 筆）", i18n);
    }

    [Fact]
    public void 門禁階段總結文件齊備()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        foreach (var needle in new[]
                 {
                     "階段完成（§387 收尾）",
                     "階段成果摘要（§387）",
                     "v92",
                     "7,776",
                     "109 檔 764",
                     "96.3% 行（65,288/67,814）",
                     "pending-hardware",
                 })
        {
            Assert.Contains(needle, redesign);
        }

        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var needle in new[]
                 {
                     "門禁（Pongee／門禁重設計）— 只剩 pending-hardware（§387 收斂）",
                     "不再有「可施工」的門禁條目",
                     "只剩實機封包驗證",
                     "G1–G13",
                 })
        {
            Assert.Contains(needle, remaining);
        }
    }

    [Fact]
    public void 門禁導覽支援方向鍵()
    {
        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "§389 導覽方向鍵",
                     "System.Windows.Input.Key.Up or System.Windows.Input.Key.Down",
                     "or System.Windows.Input.Key.Home or System.Windows.Input.Key.End",
                     "VisibleNavButtons() is { Count: > 0 } visibleNav",
                     "visibleNav.FindIndex(b => ReferenceEquals(b, System.Windows.Input.Keyboard.FocusedElement)) is var index",
                     "System.Windows.Input.Key.Up => (index - 1 + visibleNav.Count) % visibleNav.Count,",
                     "System.Windows.Input.Key.Down => (index + 1) % visibleNav.Count,",
                     "System.Windows.Input.Key.Home => 0,",
                     "_ => visibleNav.Count - 1,",
                     "visibleNav[next].Focus();",
                     "e.Handled = true;",
                 })
        {
            Assert.Contains(needle, code);
        }
    }

    [Fact]
    public void 門禁視窗方向鍵跳過摺疊群組且表格Enter不觸發表單動作()
    {
        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "§403 只走目前可見的按鈕",
                     "private List<Button> VisibleNavButtons()",
                     "_navButtons.Where(b => b.Visibility == Visibility.Visible).ToList();",
                     "&& !PageGrid.IsKeyboardFocusWithin",
                     "private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)",
                 })
        {
            Assert.Contains(needle, code);
        }

        // 視窗層 PreviewKeyDown 先於表格：Enter 必須先排除焦點在表格內，否則會搶走表格 Enter 的焦點移動。
        var enterGuard = code.IndexOf("e.Key == System.Windows.Input.Key.Enter && EditorDrawer.Visibility == Visibility.Visible", StringComparison.Ordinal);
        var gridGuard = code.IndexOf("&& !PageGrid.IsKeyboardFocusWithin", StringComparison.Ordinal);
        var focusedGuard = code.IndexOf("&& System.Windows.Input.Keyboard.FocusedElement is not Button", StringComparison.Ordinal);
        Assert.True(enterGuard >= 0 && gridGuard > enterGuard && focusedGuard > gridGuard);
    }

    [Fact]
    public void 門禁導覽群組可摺疊且有鍵盤提示()
    {
        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "§390 群組標題可摺疊",
                     "private void OnNavGroupTitleClicked(object sender, RoutedEventArgs e)",
                     "title.Click += OnNavGroupTitleClicked;",
                     "private void ApplyNavGroupCollapsed(string groupKey)",
                     "title.Content = (collapsed ? \"▸ \" : \"▾ \") + Localizer.T(groupKey);",
                     "button.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;",
                     "NavHintText.Text = Localizer.T(\"Access.NavKeyboardHint\");",
                     "§390 左右鍵跨組",
                     "groups[(currentGroup + step + groups.Count) % groups.Count]",
                     "target[0].Focus();",
                 })
        {
            Assert.Contains(needle, code);
        }

        Assert.Contains("x:Name=\"NavHintText\"", Read("src", "HeliVMS.App", "AccessWindow.xaml"));
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[] { "Access.NavGroupToggleHint", "Access.NavKeyboardHint" })
        {
            Assert.Equal(3, i18n.Split($"\"{key}\"").Length - 1);
        }
    }

    [Fact]
    public void 門禁導覽群組摺疊狀態持久化且標題可聚焦()
    {
        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        foreach (var needle in new[]
                 {
                     "public const string NavCollapsedKey = \"access.navCollapsed\";",
                     "public static string NavGroupId(string groupKey) => groupKey switch",
                     "GroupOverviewPeople => \"overview-people\",",
                     "GroupReadersRules => \"readers-rules\",",
                     "GroupEventsMaintenance => \"events-maintenance\",",
                     "public static HashSet<string> ReadNavCollapsed(SqliteStore store)",
                     "raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)",
                     ".ToHashSet(StringComparer.Ordinal);",
                     "public static void SaveNavCollapsed(SqliteStore store, IEnumerable<string> ids)",
                     "new SettingsRepository(store).Set(NavCollapsedKey, text);",
                 })
        {
            Assert.Contains(needle, catalog);
        }

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private readonly Dictionary<string, Button> _navGroupTitles = new(StringComparer.Ordinal);",
                     "foreach (var id in AccessPageCatalog.ReadNavCollapsed(_store))",
                     "var title = new Button",
                     "title.Click += OnNavGroupTitleClicked;",
                     "if (sender is Button { Tag: string groupKey })",
                     "AccessPageCatalog.SaveNavCollapsed(_store, _collapsedNavGroups);",
                     "var collapsed = _collapsedNavGroups.Contains(AccessPageCatalog.NavGroupId(groupKey));",
                     "if (page is not null && _collapsedNavGroups.Remove(AccessPageCatalog.NavGroupId(page.GroupKey)))",
                 })
        {
            Assert.Contains(needle, code);
        }

        var theme = Read("src", "HeliVMS.App", "AccessTheme.xaml");
        foreach (var needle in new[]
                 {
                     "<Style x:Key=\"NavGroupTitle\" TargetType=\"Button\">",
                     "<Setter Property=\"Focusable\" Value=\"True\"/>",
                     "<Setter Property=\"HorizontalContentAlignment\" Value=\"Left\"/>",
                 })
        {
            Assert.Contains(needle, theme);
        }
    }

    [Fact]
    public void 門禁導覽摺疊代號跨端一致且提示有tooltip()
    {
        var catalog = Read("src", "HeliVMS.App", "AccessPageCatalog.cs");
        var html = Read("src", "HeliVMS.Web", "index.html");
        var web = Read("src", "HeliVMS.Web", "app.js");
        foreach (var id in new[] { "overview-people", "readers-rules", "events-maintenance" })
        {
            Assert.Contains($"data-nav-group=\"{id}\"", html);
            Assert.Contains($"=> \"{id}\",", catalog);
        }
        Assert.Contains("const ACCESS_NAV_COLLAPSED_KEY = 'helivms.accessNavCollapsed';", web);
        Assert.Contains("public const string NavCollapsedKey = \"access.navCollapsed\";", catalog);

        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        Assert.Contains("NavHintText.Text = Localizer.T(\"Access.NavKeyboardHint\");", code);
        Assert.Contains("NavHintText.ToolTip = Localizer.T(\"Access.NavKeyboardHint\");", code);
    }

    [Fact]
    public void 門禁Web與桌面操作對等表齊備()
    {
        var doc = Read("docs", "ACCESS-REDESIGN.md");
        foreach (var needle in new[]
                 {
                     "### 12.2 Web 與桌面操作對等表（§393）",
                     "| 導覽上下鍵 | roving tabindex＋ArrowUp／ArrowDown／Home／End 環狀移動 |",
                     "| 導覽跨組 | ArrowLeft／ArrowRight 在 3 組間切換 |",
                     "| 群組摺疊 | 標題 `role=\"button\"`＋`aria-expanded`",
                     "| 切頁焦點 | 切頁後聚焦該頁第一個標題（`tabindex=\"-1\"`） |",
                     "| Esc | 收合深連結面板並把焦點還給匯出鈕 |",
                     "| Enter | 表單原生送出 |",
                     "| aria／提示 | `aria-pressed`、`aria-current=\"page\"`、`aria-expanded`、`aria-keyshortcuts`、`aria-label` |",
                     "| CSV 匯出 | 每頁匯出鈕＋Ctrl+Shift+E 快速鍵（`data-csv-export`） |",
                     "| 深連結 | `#access/<page>`",
                     "| i18n | 三語 `i18n.js`，門禁鍵 0 缺 |",
                 })
        {
            Assert.Contains(needle, doc);
        }

        var web = Read("src", "HeliVMS.Web", "app.js");
        var html = Read("src", "HeliVMS.Web", "index.html");
        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        Assert.Contains("function onAccessNavKeyDown(event)", web);
        Assert.Contains("aria-keyshortcuts=\"Control+Shift+E\"", html);
        Assert.Contains("data-csv-export", html);
        Assert.Contains("function accessHashState()", web);
        Assert.Contains("private bool InvokePrimaryAction()", code);
        Assert.Contains("private bool FocusFirstInput()", code);
    }

    [Fact]
    public void 門禁收尾覆蓋率與測試數字一致()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, qcv, remaining })
        {
            Assert.Contains("96.3% 行（65,288/67,814）", doc);
            Assert.Contains("87.9% 分支（20,935/23,823）", doc);
        }
        foreach (var doc in new[] { redesign, architecture, readme, qcv, remaining })
        {
            Assert.Contains("7,776", doc);
            Assert.Contains("109 檔 764", doc);
        }
        Assert.Contains("96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）", architecture);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
    }

    [Fact]
    public void 門禁側欄入口修正與文件一致()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,779", doc);
            Assert.Contains("App 1,381", doc);
        }
        foreach (var doc in new[] { redesign, architecture, readme, changelog, remaining })
        {
            Assert.Contains("§401", doc);
        }
        Assert.Contains("## 401. 門禁入口修正", qcv);
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("### 12.4 桌面門禁入口與舊版進階設定（§401）", redesign);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("§401 門禁入口修正", architecture);
        Assert.Contains("## 401. 門禁入口修正：設定中心側欄「門禁」改開新版 AccessWindow", qcv);
        Assert.Contains("門禁入口修正（§401）", readme);
        Assert.Contains("門禁入口修正（§401）", changelog);
        Assert.Contains("門禁入口修正（§401）", remaining);

        // 側欄入口必須真的開新版視窗（原始症狀是點側欄仍看到舊 PageAccess）。
        var settings = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("OpenAccessWindow();", SourceContract.BodyOf(settings, "OnNavChanged"));
        Assert.Contains("new AccessWindow(_store)", SourceContract.BodyOf(settings, "OpenAccessWindow"));
        Assert.DoesNotContain("OpenAdvancedSettings", settings);
        Assert.DoesNotContain("ShowLegacyAccessPage", settings);
    }

    [Fact]
    public void 門禁建置驗證與主題資源齊備()
    {
        var doc = Read("docs", "ACCESS-REDESIGN.md");
        foreach (var needle in new[]
                 {
                     "### 12.3 建置輸出驗證（§395）",
                     "dotnet build src\\HeliVMS.App\\HeliVMS.App.csproj -c Release -p:OutputPath=",
                     "HeliVMS.App.g.resources`：58 個 baml，含 `accesswindow.baml`、`accesstheme.baml`、`settingstheme.baml`",
                     "catalog pages: 26 groups: 3",
                     "window=AccessWindow navButtons=26 groupTitles=3 drawer=Collapsed hintLen=28 hintTooltip=True page=overview theme=Style",
                     "collapsedAfterClick=9",
                     "collapsedAfterExpand=0",
                     "2026/12/31 04:18:34",
                 })
        {
            Assert.Contains(needle, doc);
        }

        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        Assert.Contains("<ResourceDictionary Source=\"AccessTheme.xaml\"/>", xaml);
        var theme = Read("src", "HeliVMS.App", "AccessTheme.xaml");
        foreach (var key in new[] { "Access.Bg", "Access.DrawerCard", "Access.NavPanel", "NavGroupTitle", "NavButton" })
        {
            Assert.Contains($"x:Key=\"{key}\"", theme);
        }
    }

    [Fact]
    public void 門禁收尾重測數字一致()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, qcv, remaining })
        {
            Assert.Contains("96.3% 行（65,288/67,814）", doc);
            Assert.Contains("87.9% 分支（20,935/23,823）", doc);
            Assert.Contains("109 檔 764", doc);
        }
        Assert.Contains("| 合併覆蓋率 | **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§461 全量回歸重測；§454 量測為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 量測為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 量測為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）） | §400、§416、§454、§461 |", redesign);
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("§400 門禁覆蓋率補強", architecture);
        Assert.Contains("## 400. 門禁覆蓋率補強：8 個 Access*／Pongee* 檔補 19 條不需硬體的測試", qcv);
    }

    [Fact]
    public void 門禁覆蓋率補強數字一致()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("96.3% 行（65,288/67,814）", doc);
            Assert.Contains("87.9% 分支（20,935/23,823）", doc);
            Assert.Contains("7,776", doc);
            Assert.Contains("109 檔 764", doc);
        }
        Assert.Contains("| 合併覆蓋率 | **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§461 全量回歸重測；§454 量測為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 量測為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 量測為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）） | §400、§416、§454、§461 |", redesign);
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("§400 門禁覆蓋率補強", architecture);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("## 400. 門禁覆蓋率補強：8 個 Access*／Pongee* 檔補 19 條不需硬體的測試", qcv);
        Assert.Contains("8,498/8,601（98.8%）／3,480/3,790（91.8%）", qcv);
        Assert.Contains("PongeeIoOutputWriter.cs` 36/46→**46/46**", qcv);
        Assert.Contains("門禁覆蓋率補強（§400）", remaining);
    }

    [Fact]
    public void 門禁視窗根元素不會在主題合併前解析靜態資源且文件一致()
    {
        var xaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        var rootEnd = xaml.IndexOf('>');
        Assert.True(rootEnd > 0);
        var root = xaml[..(rootEnd + 1)];

        // §402：WPF 先解析 <Window> 根屬性，才載入 <Window.Resources> 的 AccessTheme.xaml；
        // 根元素寫 {StaticResource Access.*} 會讓 new AccessWindow() 在 InitializeComponent
        // 丟 XamlParseException，被 DispatcherUnhandledException 吞掉，現場就是「點門禁沒反應」。
        Assert.DoesNotContain("{StaticResource", root);
        Assert.Contains("Background=\"{DynamicResource Access.Bg}\"", root);
        Assert.Contains("Foreground=\"{DynamicResource Access.Text}\"", root);
        var theme = Read("src", "HeliVMS.App", "AccessTheme.xaml");
        Assert.Contains("x:Key=\"Access.Bg\"", theme);
        Assert.Contains("x:Key=\"Access.Text\"", theme);

        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,780", doc);
            Assert.Contains("App 1,382", doc);
            Assert.Contains("§402", doc);
        }
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("### 12.5 新版門禁視窗根元素資源載入修正（§402）", redesign);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("§402 門禁視窗開啟修正", architecture);
        Assert.Contains("## 402. 門禁視窗根元素靜態資源解析失敗", qcv);
        Assert.Contains("門禁視窗開啟修正（§402）", readme);
        Assert.Contains("門禁視窗開啟修正（§402）", changelog);
        Assert.Contains("門禁視窗根元素資源修正（§402）", remaining);
    }

    [Fact]
    public void 門禁視窗會夾進工作區且小螢幕最小尺寸同步縮小()
    {
        var code = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        var init = code.IndexOf("InitializeComponent();", StringComparison.Ordinal);
        var clamp = code.IndexOf("WindowFit.ClampToWorkArea(this);", StringComparison.Ordinal);
        Assert.True(init >= 0, "AccessWindow 建構子應該先 InitializeComponent");
        Assert.True(clamp > init, "AccessWindow 建構子應該在 InitializeComponent 之後呼叫 WindowFit.ClampToWorkArea(this)");

        // §404：尺寸夾限的純計算在 Shared.WindowFitPlanner，WPF 端只負責讀 WorkArea 並套回視窗。
        var fit = Read("src", "HeliVMS.App", "WindowFit.cs");
        Assert.Contains("SystemParameters.WorkArea", fit);
        Assert.Contains("WindowFitPlanner.Fit", fit);
        Assert.Contains("WindowStartupLocation.Manual", fit);
        var minW = fit.IndexOf("window.MinWidth =", StringComparison.Ordinal);
        var width = fit.IndexOf("window.Width =", StringComparison.Ordinal);
        var minH = fit.IndexOf("window.MinHeight =", StringComparison.Ordinal);
        var height = fit.IndexOf("window.Height =", StringComparison.Ordinal);
        Assert.True(minW >= 0 && width > minW, "必須先寫 MinWidth 再寫 Width，否則 Width 會被 MinWidth 撐回工作區外");
        Assert.True(minH >= 0 && height > minH, "必須先寫 MinHeight 再寫 Height");
        var planner = Read("src", "HeliVMS.Shared", "WindowFitPlanner.cs");
        Assert.Contains("public static class WindowFitPlanner", planner);
        Assert.Contains("public static WindowFitResult Fit(", planner);

        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,790", doc);
            Assert.Contains("App 1,383", doc);
            Assert.Contains("§404", doc);
        }
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("| 合併覆蓋率 | **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§461 全量回歸重測；§454 量測為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 量測為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 量測為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）） | §400、§416、§454、§461 |", redesign);
        Assert.Contains("### 12.6 新版門禁視窗尺寸夾入工作區（§404）", redesign);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("§404 門禁視窗尺寸夾入工作區", architecture);
        Assert.Contains("## 404. 門禁視窗尺寸夾入工作區（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁視窗尺寸夾入工作區（§404）", readme);
        Assert.Contains("門禁視窗尺寸夾入工作區（§404）", changelog);
        Assert.Contains("門禁視窗尺寸夾入工作區（§404）", remaining);
    }

    [Fact]
    public void 門禁視窗UIA驗證與鍵盤修正文件一致()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,798", doc);
            Assert.Contains("7,800", doc);
            Assert.Contains("7,801", doc);
            Assert.Contains("7,802", doc);
            Assert.Contains("7,803", doc);
            Assert.Contains("7,804", doc);
            Assert.Contains("7,805", doc);
            Assert.Contains("7,806", doc);
            Assert.Contains("App 1,391", doc);
            Assert.Contains("App 1,392", doc);
            Assert.Contains("App 1,393", doc);
            Assert.Contains("App 1,394", doc);
            Assert.Contains("App 1,395", doc);
            Assert.Contains("App 1,396", doc);
            Assert.Contains("App 1,397", doc);
            Assert.Contains("§403", doc);
            Assert.Contains("§407", doc);
            Assert.Contains("§408", doc);
            Assert.Contains("§409", doc);
            Assert.Contains("§410", doc);
            Assert.Contains("§411", doc);
            Assert.Contains("§412", doc);
            Assert.Contains("§413", doc);
            Assert.Contains("§414", doc);
            Assert.Contains("§415", doc);
        }
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("| 合併覆蓋率 | **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§461 全量回歸重測；§454 量測為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 量測為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 量測為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）） | §400、§416、§454、§461 |", redesign);
        Assert.Contains("### 12.7 新版門禁視窗 UIAutomation 實機操作驗證與鍵盤修正（§403）", redesign);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("§403 門禁視窗 UIAutomation 實機操作驗證與鍵盤修正", architecture);
        Assert.Contains("§407 地圖卡機圖釘資料庫約束升級", architecture);
        Assert.Contains("## 407. 地圖卡機圖釘資料庫檢查約束升級（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖卡機圖釘資料庫約束升級（§407）", readme);
        Assert.Contains("地圖卡機圖釘資料庫約束升級（§407）", changelog);
        Assert.Contains("地圖卡機圖釘資料庫約束升級（§407）", remaining);
        Assert.Contains("§408 地圖圖釘套用 QCV8001 EMap 圖示", architecture);
        Assert.Contains("## 408. 地圖圖釘套用 QCV8001 EMap 圖示（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖圖釘套用 EMap 圖示（§408）", readme);
        Assert.Contains("地圖圖釘套用 EMap 圖示（§408）", changelog);
        Assert.Contains("地圖圖釘套用 QCV8001 EMap 圖示（§408）", remaining);
        Assert.Contains("§409 地圖卡機圖釘與攝影機連動", architecture);
        Assert.Contains("## 409. 地圖卡機圖釘與攝影機連動（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖卡機圖釘與攝影機連動（§409）", readme);
        Assert.Contains("地圖卡機圖釘與攝影機連動（§409）", changelog);
        Assert.Contains("地圖卡機圖釘與攝影機連動（§409）", remaining);
        Assert.Contains("§410 進階設定按鈕修正", architecture);
        Assert.Contains("## 410. 進階設定按鈕修正（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁進階設定按鈕修正（§410）", readme);
        Assert.Contains("門禁進階設定按鈕修正（§410）", changelog);
        Assert.Contains("門禁進階設定按鈕修正（§410）", remaining);
        Assert.Contains("§411 移除舊版門禁介面並補齊卡機表單", architecture);
        Assert.Contains("## 411. 移除舊版門禁介面並補齊卡機表單（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("移除舊版門禁介面並補齊卡機表單（§411）", readme);
        Assert.Contains("移除舊版門禁介面並補齊卡機表單（§411）", changelog);
        Assert.Contains("移除舊版門禁介面並補齊卡機表單（§411）", remaining);
        Assert.Contains("§412 地圖卡機圖釘刷卡閃爍與資訊徽章", architecture);
        Assert.Contains("## 412. 地圖卡機圖釘刷卡閃爍與資訊徽章（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖卡機圖釘刷卡閃爍與資訊徽章（§412）", readme);
        Assert.Contains("地圖卡機圖釘刷卡閃爍與資訊徽章（§412）", changelog);
        Assert.Contains("地圖卡機圖釘刷卡閃爍與資訊徽章（§412）", remaining);
        Assert.Contains("§413 進出紀錄視窗強化", architecture);
        Assert.Contains("## 413. 進出紀錄視窗強化（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("進出紀錄視窗強化（§413）", readme);
        Assert.Contains("進出紀錄視窗強化（§413）", changelog);
        Assert.Contains("進出紀錄視窗強化（§413）", remaining);
        Assert.Contains("§414 卡機離線／心跳標記", architecture);
        Assert.Contains("## 414. 卡機離線／心跳標記（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("卡機離線／心跳標記（§414）", readme);
        Assert.Contains("卡機離線／心跳標記（§414）", changelog);
        Assert.Contains("卡機離線／心跳標記（§414）", remaining);
        Assert.Contains("§415 區域全開", architecture);
        Assert.Contains("## 415. 區域全開（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("區域全開（§415）", readme);
        Assert.Contains("區域全開（§415）", changelog);
        Assert.Contains("區域全開（§415）", remaining);
        Assert.Contains("## 403. 門禁視窗 UIAutomation 實機操作驗證與鍵盤修正（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁視窗 UIAutomation 實機驗證（§403）", readme);
        Assert.Contains("門禁視窗 UIAutomation 實機驗證與鍵盤修正（§403）", changelog);
        Assert.Contains("門禁視窗 UIAutomation 實機操作驗證與鍵盤修正（§403）", remaining);
    }

    [Fact]
    public void 三語都補齊門禁視窗的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        var sources = Read("src", "HeliVMS.App", "AccessPageCatalog.cs") + "\n" + Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        var keys = Regex.Matches(sources, "\"(Access(?:\\.[A-Za-z0-9]+|(?:Col|Kind|Ov)[A-Za-z0-9]+))\"")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(keys.Count >= 60, $"應該要有 60 個以上的門禁鍵，實際 {keys.Count}");
        foreach (var key in keys)
        {
            Assert.Equal(3, i18n.Split($"\"{key}\"").Length - 1);
        }
        foreach (var key in new[] { "Main.Access", "Main.AccessTip" })
        {
            Assert.Equal(3, i18n.Split($"\"{key}\"").Length - 1);
        }
    }

    [Fact]
    public void 門禁全量回歸與覆蓋率重測數字一致()
    {
        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        var perf = Read("docs", "PERFORMANCE-BASELINE.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,807", doc);
            Assert.Contains("App 1,398", doc);
            Assert.Contains("109 檔 764", doc);
            Assert.Contains("65,507/68,040", doc);
            Assert.Contains("20,973/23,867", doc);
            Assert.Contains("§416", doc);
        }
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
        Assert.Contains("| 合併覆蓋率 | **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§461 全量回歸重測；§454 量測為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 量測為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 量測為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）） | §400、§416、§454、§461 |", redesign);
        Assert.Contains("### 12.17 全量回歸、覆蓋率重測與地圖卡機成果收尾（§416）", redesign);
        Assert.Contains("**.NET 測試方法 7,933 ＋ vitest 786 條**", architecture);
        Assert.Contains("§416 全量回歸與覆蓋率重測", architecture);
        Assert.Contains("## 416. 全量回歸與覆蓋率重測（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁全量回歸與覆蓋率重測（§416）", readme);
        Assert.Contains("門禁全量回歸與覆蓋率重測（§416）", changelog);
        Assert.Contains("門禁全量回歸與覆蓋率重測（§416）", remaining);
        Assert.Contains("§416", perf);
        Assert.Contains("96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）", perf);
    }

    [Fact]
    public void 門禁視窗預設全畫面且重複點擊只開一個視窗()
    {
        var accessXaml = Read("src", "HeliVMS.App", "AccessWindow.xaml");
        Assert.Contains("WindowStyle=\"None\"", accessXaml);
        Assert.Contains("ResizeMode=\"NoResize\"", accessXaml);
        Assert.Contains("x:Name=\"FullScreenButton\"", accessXaml);
        Assert.Contains("AutomationProperties.AutomationId=\"AccessFullScreenButton\"", accessXaml);
        Assert.Contains("Click=\"OnFullScreenClicked\"", accessXaml);

        var accessCode = Read("src", "HeliVMS.App", "AccessWindow.xaml.cs");
        var ctor = SourceContract.BodyOf(accessCode, "AccessWindow");
        var clampAt = ctor.IndexOf("WindowFit.ClampToWorkArea(this);", StringComparison.Ordinal);
        var fullAt = ctor.IndexOf("SetFullScreen(true);", StringComparison.Ordinal);
        Assert.True(clampAt >= 0 && fullAt > clampAt, "AccessWindow 建構子應在 ClampToWorkArea 之後呼叫 SetFullScreen(true)");
        foreach (var needle in new[]
                 {
                     "private bool _isFullScreen;",
                     "private void OnFullScreenClicked(object sender, RoutedEventArgs e) => SetFullScreen(!_isFullScreen);",
                     "private void SetFullScreen(bool fullScreen)",
                     "WindowStyle = WindowStyle.None;",
                     "ResizeMode = ResizeMode.NoResize;",
                     "WindowState = WindowState.Normal;",
                     "WindowState = WindowState.Maximized;",
                     "WindowStyle = _restoreWindowStyle;",
                     "ResizeMode = _restoreResizeMode;",
                     "private void UpdateFullScreenButton()",
                     "Localizer.T(\"Main.ExitFullScreen\")",
                     "Localizer.T(\"Main.FullScreen\")",
                 })
        {
            Assert.Contains(needle, accessCode);
        }

        var settingsCode = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var openAccess = SourceContract.BodyOf(settingsCode, "OpenAccessWindow");
        foreach (var needle in new[]
                 {
                     "if (_accessWindow is not null)",
                     "return;",
                     "_accessWindow.Activate();",
                     "_accessWindow.Focus();",
                     "window.Closed += (_, _) => _accessWindow = null;",
                     "_accessWindow = window;",
                     "OpenTool(window);",
                 })
        {
            Assert.Contains(needle, openAccess);
        }
        var guardAt = openAccess.IndexOf("if (_accessWindow is not null)", StringComparison.Ordinal);
        var createAt = openAccess.IndexOf("new AccessWindow(_store)", StringComparison.Ordinal);
        Assert.True(guardAt >= 0 && createAt > guardAt, "單一實例守衛必須在 new AccessWindow 之前");

        var redesign = Read("docs", "ACCESS-REDESIGN.md");
        var architecture = Read("docs", "ARCHITECTURE.md");
        var readme = Read("README.md");
        var changelog = Read("CHANGELOG.md");
        var qcv = Read("docs", "QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = Read("docs", "REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,808", doc);
            Assert.Contains("App 1,399", doc);
            Assert.Contains("§417", doc);
        }
        Assert.Contains("### 12.18 門禁視窗預設全畫面、單一實例與進階設定復原（§417）", redesign);
        Assert.Contains("§417 門禁視窗預設全畫面、單一實例與進階設定復原", architecture);
        Assert.Contains("## 417. 門禁視窗預設全畫面、單一實例與進階設定復原（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("門禁視窗預設全畫面與進階設定復原（§417）", readme);
        Assert.Contains("門禁視窗預設全畫面與進階設定復原（§417）", changelog);
        Assert.Contains("門禁視窗預設全畫面、單一實例與進階設定復原（§417）", remaining);
        Assert.Contains("| 測試 | .NET **7,933**（App 1,426）＋ vitest **116 檔 786** | §468 |", redesign);
    }
}
