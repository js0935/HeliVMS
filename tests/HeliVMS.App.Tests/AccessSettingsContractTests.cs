using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §87 設定中心「門禁」頁：控制器／門／測試三個子頁的接線、切頁重讀、改完設定通知輪詢宿主，
/// 以及三語字串齊備。缺任何一條，操作員就看不到自己剛加的控制器或按了沒反應。
/// </summary>
public sealed class AccessSettingsContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.NavAccess",
        "Settings.AccessTitle",
        "Settings.AccessDesc",
        "Settings.AccessSubDevice",
        "Settings.AccessSubDoor",
        "Settings.AccessSubTest",
        "Settings.AccessAddDevice",
        "Settings.AccessAddDoor",
        "Settings.AccessTestOpen",
        "Settings.AccessTestIdle",
        "Settings.AccessInvalid",
        "Settings.AccessSubCard",
        "Settings.AccessSubTime",
        "Settings.AccessSubHoliday",
        "Settings.AccessCardHeading",
        "Settings.AccessAddCard",
        "Settings.AccessTimeHeading",
        "Settings.AccessAddTimeGroup",
        "Settings.AccessAddTimezone",
        "Settings.AccessAddSegment",
        "Settings.AccessHolidayHeading",
        "Settings.AccessAddHoliday",
        "Settings.AccessCardDoorLabel",
        "Settings.AccessCardAllowDoor",
        "Settings.AccessCardRevokeDoor",
        "Settings.AccessDoorFreeAccessLabel",
        "Settings.AccessDoorFreeAccessNone",
        "Settings.AccessSubLink",
        "Settings.AccessSubInterlock",
        "Settings.AccessInterlockHeading",
        "Settings.AccessColInterlockName",
        "Settings.AccessColInterlockMembers",
        "Settings.AccessInterlockNameLabel",
        "Settings.AccessAddInterlock",
        "Settings.AccessDeleteInterlock",
        "Settings.AccessInterlockGroupLabel",
        "Settings.AccessInterlockDoorLabel",
        "Settings.AccessAddInterlockDoor",
        "Settings.AccessRemoveInterlockDoor",
        "Settings.AccessUpdateCard",
        "Settings.AccessCardEnabled",
        "Settings.AccessCardUpdated",
        "Settings.AccessDoorAutoOpenLabel",
        "Settings.AccessDoorAutoOpenNone",
        "Settings.AccessLinkHeading",
        "Settings.AccessAddLink",
        "Settings.AccessParserLabel",
        "Settings.AccessParserRaw",
        "Settings.AccessParserStructured",
        "Settings.AccessAdded",
        "Settings.AccessDeleted",
        "Settings.AccessTestBusy",
        "Settings.AccessDoorTimeGroupLabel",
        "Settings.AccessDoorCompareCard",
        "Settings.AccessDoorCompareTimezone",
        "Settings.AccessDoorCompareValidity",
        "Settings.AccessApplyDoorSettings",
        "Settings.AccessDoorSaved",
        "Settings.AccessDoorOpenSecondsLabel",
        "Settings.AccessOpenReverts",
        "Settings.AccessColHeartbeat",
        "Settings.AccessHeartbeatOnline",
        "Settings.AccessHeartbeatOffline",
        "Settings.AccessHeartbeatUnknown",
        "Settings.AccessDoorCameraLabel",
        "Settings.AccessDoorCameraNone",
        "Settings.AccessHeartbeatMissedLabel",
        "Settings.AccessHeartbeatMissedHint",
        "Settings.AccessHeartbeatMissedApplied",
        "Settings.ApplyAccessHeartbeatMissedTip",
    ];

    [Fact]
    public void 設定中心有門禁頁與三個子頁的接線()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"NavAccess\"", xaml);
        Assert.Contains("x:Name=\"PageAccess\"", xaml);
        Assert.Contains("x:Name=\"AccessDevicePanel\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessTestPanel\"", xaml);
        Assert.Contains("Click=\"OnAccessSubPageClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessTestOpenClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorFreeAccessCombo\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("PageAccess.Visibility = visible == Localizer.T(\"Settings.NavAccess\")", code);
        Assert.Contains("ShowAccessSubPage(0)", code);
        var body = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessDevicePanel.Visibility", body);
        Assert.Contains("AccessDoorPanel.Visibility", body);
        Assert.Contains("AccessTestPanel.Visibility", body);
    }

    [Fact]
    public void 門禁頁有卡號時段假日三個子頁()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessCardPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessTimePanel\"", xaml);
        Assert.Contains("x:Name=\"AccessHolidayPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessLinkPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessSubLinkButton\"", xaml);
        Assert.Contains("x:Name=\"AccessSubCardButton\"", xaml);
        Assert.Contains("x:Name=\"AccessSubTimeButton\"", xaml);
        Assert.Contains("x:Name=\"AccessSubHolidayButton\"", xaml);
        Assert.Contains("Click=\"OnAccessAddCardClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAddHolidayClicked\"", xaml);

        var code = SourceContract.Read(Code);
        var body = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessCardPanel.Visibility", body);
        Assert.Contains("AccessTimePanel.Visibility", body);
        Assert.Contains("AccessHolidayPanel.Visibility", body);
    }

    [Fact]
    public void 卡號頁有門的權限清單與允許撤銷接線()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessCardDoorList\"", xaml);
        Assert.Contains("x:Name=\"AccessCardDoorCombo\"", xaml);
        Assert.Contains("Click=\"OnAccessAllowDoorClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessRevokeDoorClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessCardSelectionChanged\"", xaml);

        var code = SourceContract.Read(Code);
        var allow = SourceContract.BodyOf(code, "OnAccessAllowDoorClicked");
        Assert.Contains("_accessPermissions.Set(", allow);
        Assert.Contains("ReloadAccessCardDoors()", allow);
        var revoke = SourceContract.BodyOf(code, "OnAccessRevokeDoorClicked");
        Assert.Contains("_accessPermissions.Revoke(", revoke);
    }

    [Fact]
    public void 門禁頁有解析器下拉且主視窗依設定注入()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessParserCombo\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessParserChanged\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("AccessRecordParserSetting.Key", code);
        Assert.Contains("AccessRecordParserSetting.Structured", code);

        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");
        Assert.Contains("AccessRecordParserSetting.IsStructured", main);
        Assert.Contains("new HeliVMS.Devices.Pongee.PongeeRecordParser()", main);
        Assert.Contains("recordParser: accessParser", main);
    }

    [Fact]
    public void 門禁頁操作後會通知輪詢宿主重套設定()
    {
        var code = SourceContract.Read(Code);

        foreach (var method in new[]
                 {
                     "OnAccessAddDeviceClicked",
                     "OnAccessDeleteDeviceClicked",
                     "OnAccessAddDoorClicked",
                     "OnAccessDeleteDoorClicked",
                 })
        {
            var body = SourceContract.BodyOf(code, method);
            Assert.Contains("ReloadAccessPage()", body);
            Assert.Contains("AccessHost?.RefreshAndStart()", body);
        }
    }

    [Fact]
    public void 門禁頁十一個子頁都有面板與切頁按鈕且切頁涵蓋全部()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in new[]
                 {
                     "AccessSubDeviceButton", "AccessSubDoorButton", "AccessSubTestButton",
                     "AccessSubCardButton", "AccessSubTimeButton", "AccessSubHolidayButton", "AccessSubLinkButton",
                     "AccessSubInterlockButton", "AccessSubEventsButton", "AccessSubAttendanceButton", "AccessSubStatsButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        foreach (var panel in new[]
                 {
                     "AccessDevicePanel", "AccessDoorPanel", "AccessTestPanel", "AccessCardPanel",
                     "AccessTimePanel", "AccessHolidayPanel", "AccessLinkPanel", "AccessInterlockPanel",
                     "AccessEventsPanel", "AccessAttendancePanel", "AccessStatsPanel",
                 })
        {
            Assert.Contains($"x:Name=\"{panel}\"", xaml);
        }

        Assert.Equal(11, CountOf(xaml, "Click=\"OnAccessSubPageClicked\""));
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "ShowAccessSubPage");
        for (var page = 0; page < 11; page++)
        {
            Assert.Contains($"page == {page} ? Visibility.Visible", body);
        }

        Assert.Contains("ReloadAccessPage()", body);
    }

    [Fact]
    public void 門禁頁每個新增刪除鈕都有事件綁定與稽核與重載()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);
        var handlers = new (string Handler, string Audit, string Reload)[]
        {
            ("OnAccessAddDeviceClicked", "access.device.create", "ReloadAccessPage()"),
            ("OnAccessDeleteDeviceClicked", "access.device.delete", "ReloadAccessPage()"),
            ("OnAccessAddDoorClicked", "access.door.create", "ReloadAccessPage()"),
            ("OnAccessDeleteDoorClicked", "access.door.delete", "ReloadAccessPage()"),
            ("OnAccessAddCardClicked", "access.card.create", "ReloadAccessCardPage()"),
            ("OnAccessDeleteCardClicked", "access.card.delete", "ReloadAccessCardPage()"),
            ("OnAccessUpdateCardClicked", "access.card.update", "ReloadAccessCardPage()"),
            ("OnAccessAllowDoorClicked", "access.permission.allow", "ReloadAccessCardDoors()"),
            ("OnAccessRevokeDoorClicked", "access.permission.revoke", "ReloadAccessCardDoors()"),
            ("OnAccessAddTimeGroupClicked", "access.timegroup.create", "ReloadAccessTimePage()"),
            ("OnAccessDeleteTimeGroupClicked", "access.timegroup.delete", "ReloadAccessTimePage()"),
            ("OnAccessAddTimezoneClicked", "access.timezone.create", "ReloadAccessTimePage()"),
            ("OnAccessDeleteTimezoneClicked", "access.timezone.delete", "ReloadAccessTimePage()"),
            ("OnAccessLinkZoneClicked", "access.timegroup.addzone", "ReloadAccessTimePage()"),
            ("OnAccessAddSegmentClicked", "access.timezone.segments", "ReloadAccessTimePage()"),
            ("OnAccessAddHolidayClicked", "access.holiday.create", "ReloadAccessHolidayPage()"),
            ("OnAccessDeleteHolidayClicked", "access.holiday.delete", "ReloadAccessHolidayPage()"),
            ("OnAccessAddLinkClicked", "access.doorlink.create", "ReloadAccessLinkPage()"),
            ("OnAccessDeleteLinkClicked", "access.doorlink.delete", "ReloadAccessLinkPage()"),
            ("OnAccessAddInterlockClicked", "access.interlock.create", "ReloadAccessInterlockPage()"),
            ("OnAccessDeleteInterlockClicked", "access.interlock.delete", "ReloadAccessInterlockPage()"),
            ("OnAccessAddInterlockDoorClicked", "access.interlock.adddoor", "ReloadAccessInterlockPage()"),
            ("OnAccessRemoveInterlockDoorClicked", "access.interlock.removedoor", "ReloadAccessInterlockPage()"),
        };

        foreach (var (handler, audit, reload) in handlers)
        {
            Assert.Contains($"Click=\"{handler}\"", xaml);
            var body = SourceContract.BodyOf(code, handler);
            Assert.False(string.IsNullOrEmpty(body), handler);
            Assert.Contains(audit, body);
            Assert.Contains(reload, body);
            Assert.Contains("AccessStatusText.Text", body);
        }

        // 測試開門鈕走非同步命令服務，不寫稽核但要有忙碌／結果狀態。
        Assert.Contains("Click=\"OnAccessTestOpenClicked\"", xaml);
        var open = SourceContract.BodyOf(code, "OnAccessTestOpenClicked");
        Assert.Contains("Settings.AccessTestBusy", open);
        Assert.Contains("OpenDoorAsync(", open);

        // §148：開門成功要附「將於 N 秒後復歸」，並把門的開門時間傳給開門服務。
        Assert.Contains("Settings.AccessOpenReverts", open);
        Assert.Contains("result.Opened", open);
        Assert.Contains("door.OpenSeconds", open);
    }

    [Fact]
    public void 門禁頁所有欄位控制項與清單都在XAML有名字()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in new[]
                 {
                     "AccessDeviceList", "AccessDeviceNameBox", "AccessDeviceHostBox", "AccessDevicePortBox",
                     "AccessAddDeviceButton", "AccessDeleteDeviceButton",
                     "AccessDoorList", "AccessDoorDeviceCombo", "AccessDoorAddressBox", "AccessDoorNameBox",
                     "AccessDoorOpenSecondsLabel", "AccessDoorOpenSecondsBox",
                     "AccessDoorCameraLabel", "AccessDoorCameraCombo",
                     "AccessHeartbeatMissedLabel", "AccessHeartbeatMissedBox",
                     "ApplyAccessHeartbeatMissedButton", "AccessHeartbeatMissedHintText", "AccessHeartbeatMissedStatusText",
                     "AccessDoorDirectionCombo", "AccessDoorFreeAccessCombo", "AccessAddDoorButton", "AccessDeleteDoorButton",
                     "AccessTestDoorCombo", "AccessTestOpenButton", "AccessStatusText",
                     "AccessCardList", "AccessCardNoBox", "AccessCardNameBox", "AccessCardFromBox", "AccessCardToBox",
                     "AccessAddCardButton", "AccessDeleteCardButton",
                     "AccessUpdateCardButton", "AccessCardEnabledCheck",
                     "AccessDoorAutoOpenLabel", "AccessDoorAutoOpenCombo",
                     "AccessCardDoorList", "AccessCardDoorCombo", "AccessCardAllowDoorButton", "AccessCardRevokeDoorButton",
                     "AccessTimeGroupList", "AccessTimeGroupNameBox", "AccessAddTimeGroupButton", "AccessDeleteTimeGroupButton",
                     "AccessTimezoneList", "AccessTimezoneNameBox", "AccessAddTimezoneButton", "AccessDeleteTimezoneButton",
                     "AccessLinkZoneButton", "AccessSegmentList", "AccessSegmentDaysBox", "AccessSegmentStartBox",
                     "AccessSegmentEndBox", "AccessAddSegmentButton",
                     "AccessLinkList", "AccessLinkSourceCombo", "AccessLinkTargetCombo", "AccessLinkModeCombo",
                     "AccessAddLinkButton", "AccessDeleteLinkButton",
                     "AccessHolidayList", "AccessHolidayBox", "AccessAddHolidayButton", "AccessDeleteHolidayButton",
                     "AccessInterlockList", "AccessInterlockNameBox", "AccessAddInterlockButton", "AccessDeleteInterlockButton",
                     "AccessInterlockGroupCombo", "AccessInterlockDoorCombo", "AccessAddInterlockDoorButton",
                     "AccessRemoveInterlockDoorButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }
    }

    [Fact]
    public void 門禁頁下拉項目與清單欄位都有定義()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 方向只有 In／Out，程式用 SelectedIndex==1 對應 Out；文字走 Localizer（§289）。
        Assert.Contains("SetAccessComboItemContent(AccessDoorDirectionCombo, 0, \"Settings.AccessDirectionIn\")", code);
        Assert.Contains("SetAccessComboItemContent(AccessDoorDirectionCombo, 1, \"Settings.AccessDirectionOut\")", code);
        Assert.Contains("AccessDoorDirectionCombo.SelectedIndex == 1 ? \"Out\" : \"In\"", code);

        // 連動模式只有 unlock／lock，程式用 SelectedIndex==1 對應 lock；文字走 Localizer（§289）。
        Assert.Contains("SetAccessComboItemContent(AccessLinkModeCombo, 0, \"Settings.AccessLinkModeUnlock\")", code);
        Assert.Contains("SetAccessComboItemContent(AccessLinkModeCombo, 1, \"Settings.AccessLinkModeLock\")", code);
        Assert.Contains("AccessLinkModeCombo.SelectedIndex == 1 ? \"lock\" : \"unlock\"", code);

        // 不管制時段第一項是「不綁定」（Id 0），其餘為時段群組。
        Assert.Contains("Settings.AccessDoorFreeAccessNone", code);
        Assert.Contains("freeAccessGroupId: freeAccessGroupId", code);

        // 解析器下拉兩項（raw／structured）與設定鍵。
        Assert.Contains("Settings.AccessParserRaw", code);
        Assert.Contains("Settings.AccessParserStructured", code);
        Assert.Contains("AccessParserCombo.SelectedIndex == 1", code);

        // 時段群組清單的時區名稱用倉儲方法查（不直接寫 SQL）。
        Assert.Contains("_accessTime.ListZoneIdsForGroup(", code);
        Assert.DoesNotContain("SELECT timezone_id FROM access_time_group_zones", code);
    }

    [Fact]
    public void 門禁頁程式用到的設定字串鍵在三語都有翻譯()
    {
        var code = SourceContract.Read(Code);
        var keys = System.Text.RegularExpressions.Regex
            .Matches(code, "\"Settings\\.Access[A-Za-z0-9_]+\"")
            .Select(m => m.Value.Trim('"'))
            .Distinct()
            .ToList();

        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }

    private static int CountOf(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void 門禁頁的門設定有比對旗標與時段群組綁定()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        foreach (var name in new[]
                 {
                     "AccessDoorTimeGroupLabel", "AccessDoorTimeGroupCombo",
                     "AccessDoorCompareCardCheck", "AccessDoorCompareTimezoneCheck", "AccessDoorCompareValidityCheck",
                     "AccessApplyDoorSettingsButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessApplyDoorSettingsClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessDoorSelectionChanged\"", xaml);

        // 時段群組下拉第一項是「不綁定」（Id 0），其餘為時段群組。
        Assert.Contains("AccessDoorTimeGroupCombo.ItemsSource = timeGroupChoices", code);
        Assert.Contains("Settings.AccessDoorFreeAccessNone", code);

        // 儲存時保留門的其他欄位，只改比對旗標與時段群組綁定，並寫稽核、重載、通知宿主。
        var apply = SourceContract.BodyOf(code, "OnAccessApplyDoorSettingsClicked");
        Assert.False(string.IsNullOrEmpty(apply));
        Assert.Contains("_accessDoors.Update(", apply);
        Assert.Contains("door.Address", apply);
        Assert.Contains("door.Name", apply);
        Assert.Contains("door.DefaultDirection", apply);
        Assert.Contains("door.Enabled", apply);
        Assert.Contains("door.FreeAccessGroupId", apply);
        Assert.Contains("AccessDoorCompareCardCheck.IsChecked == true", apply);
        Assert.Contains("AccessDoorCompareTimezoneCheck.IsChecked == true", apply);
        Assert.Contains("AccessDoorCompareValidityCheck.IsChecked == true", apply);
        Assert.Contains("\"access.door.settings\"", apply);
        Assert.Contains("ReloadAccessPage()", apply);
        Assert.Contains("AccessHost?.RefreshAndStart()", apply);

        // 選取一列門時把現值帶進控制項。
        var select = SourceContract.BodyOf(code, "OnAccessDoorSelectionChanged");
        Assert.False(string.IsNullOrEmpty(select));
        Assert.Contains("door.CompareCard", select);
        Assert.Contains("door.CompareTimezone", select);
        Assert.Contains("door.CompareValidity", select);
        Assert.Contains("door.TimeGroupId", select);
        Assert.Contains("AccessDoorAutoOpenCombo.SelectedValue = door.AutoOpenGroupId", select);

        // 開門時間（§146）：選取帶入、新增與套用都讀同一個輸入框，超界回 AccessInvalid。
        Assert.Contains("AccessDoorOpenSecondsBox.Text = door.OpenSeconds.ToString", select);
        Assert.Contains("openSeconds: openSeconds", code);
        Assert.Contains("autoOpenGroupId: autoOpenGroupId);", apply);
        Assert.Contains("AccessDoorAutoOpenCombo.SelectedValue is long autoValue", apply);
        Assert.Contains("autoOpen={autoOpenGroupId}", apply);

        // 三語標籤與按鈕文字在本地化流程裡有設定。
        Assert.Contains("Settings.AccessDoorCompareCard", code);
        Assert.Contains("Settings.AccessDoorCompareTimezone", code);
        Assert.Contains("Settings.AccessDoorCompareValidity", code);
        Assert.Contains("Settings.AccessApplyDoorSettings", code);
    }

    [Fact]
    public void 門禁頁可設定心跳失聯門檻並重套監看器()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("Click=\"OnApplyAccessHeartbeatMissedClicked\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("AccessHeartbeatPolicy.MissedSettingKey", code);
        Assert.Contains("AccessHeartbeatPolicy.IsValidMissedThreshold", code);

        var reload = SourceContract.BodyOf(code, "ReloadAccessHeartbeatMissed");
        Assert.Contains("AccessHeartbeatPolicy.ReadMissedThreshold", reload);

        var apply = SourceContract.BodyOf(code, "OnApplyAccessHeartbeatMissedClicked");
        Assert.Contains("AccessHeartbeatPolicy.MissedSettingKey", apply);
        Assert.Contains("_settings.Set(", apply);
        Assert.Contains("AccessHost?.RefreshAndStart()", apply);
    }

    [Fact]
    public void 門禁頁的門設定可以綁定攝影機頻道()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessDoorCameraLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorCameraCombo\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("Settings.AccessDoorCameraLabel", code);
        Assert.Contains("Settings.AccessDoorCameraNone", code);
        Assert.Contains("AccessDoorCameraCombo.ItemsSource = cameraChoices", code);

        var select = SourceContract.BodyOf(code, "OnAccessDoorSelectionChanged");
        Assert.Contains("AccessDoorCameraCombo.SelectedValue = door.CameraChannelId", select);

        var apply = SourceContract.BodyOf(code, "OnAccessApplyDoorSettingsClicked");
        Assert.Contains("AccessDoorCameraCombo.SelectedValue", apply);
        Assert.Contains("cameraChannelId", apply);
    }

    [Fact]
    public void 門禁頁控制器與門的清單都有心跳欄且狀態來自心跳倉儲()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessColDeviceHeartbeat\"", xaml);
        Assert.Contains("x:Name=\"AccessColDoorHeartbeat\"", xaml);
        Assert.Equal(2, CountOf(xaml, "DisplayMemberBinding=\"{Binding Heartbeat}\""));

        var code = SourceContract.Read(Code);
        Assert.Contains("_accessHeartbeats = new AccessHeartbeatRepository(store)", code);
        Assert.Contains("AccessColDeviceHeartbeat.Header = Localizer.T(\"Settings.AccessColHeartbeat\")", code);
        Assert.Contains("AccessColDoorHeartbeat.Header = Localizer.T(\"Settings.AccessColHeartbeat\")", code);

        var helper = SourceContract.BodyOf(code, "AccessHeartbeatText");
        Assert.False(string.IsNullOrEmpty(helper));
        Assert.Contains("_accessHeartbeats.Get(kind, targetId)", helper);
        Assert.Contains("Settings.AccessHeartbeatOnline", helper);
        Assert.Contains("Settings.AccessHeartbeatOffline", helper);
        Assert.Contains("Settings.AccessHeartbeatUnknown", helper);

        var reload = SourceContract.BodyOf(code, "ReloadAccessPage");
        Assert.Contains("AccessHeartbeatText(AccessHeartbeatKind.Device, d.Id)", reload);
        Assert.Contains("AccessHeartbeatText(AccessHeartbeatKind.Door, door.Id)", reload);
    }

    [Fact]
    public void 門禁頁有互鎖門組子頁可新增刪除門組與加移門()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessInterlockPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessSubInterlockButton\"", xaml);
        Assert.Contains("Tag=\"7\"", xaml);
        Assert.Contains("Click=\"OnAccessAddInterlockClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessDeleteInterlockClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAddInterlockDoorClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessRemoveInterlockDoorClicked\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("_accessInterlock = new AccessInterlockRepository(store)", code);
        var reload = SourceContract.BodyOf(code, "ReloadAccessInterlockPage");
        Assert.Contains("BuildAccessInterlockRows()", reload);
        Assert.Contains("AccessInterlockGroupCombo.ItemsSource", reload);
        Assert.Contains("AccessInterlockDoorCombo.ItemsSource", reload);
        // §195：列資料抽到 BuildAccessInterlockRows（自動刷新共用），群組與成員門查詢在這裡。
        var rows = SourceContract.BodyOf(code, "BuildAccessInterlockRows");
        Assert.Contains("_accessInterlock.ListGroups()", rows);
        Assert.Contains("_accessInterlock.ListDoorIds(", rows);

        var addDoor = SourceContract.BodyOf(code, "OnAccessAddInterlockDoorClicked");
        Assert.Contains("_accessInterlock.AddDoor(groupId, doorId)", addDoor);
        var removeDoor = SourceContract.BodyOf(code, "OnAccessRemoveInterlockDoorClicked");
        Assert.Contains("_accessInterlock.RemoveDoor(groupId, doorId)", removeDoor);

        var show = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessInterlockPanel.Visibility = page == 7", show);
        Assert.Contains("AccessSubInterlockButton.Background = page == 7", show);
    }

    [Fact]
    public void 門禁頁卡號頁可選取帶入並更新卡號()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessCardEnabledCheck\"", xaml);
        Assert.Contains("x:Name=\"AccessUpdateCardButton\"", xaml);
        Assert.Contains("Click=\"OnAccessUpdateCardClicked\"", xaml);

        var code = SourceContract.Read(Code);
        var select = SourceContract.BodyOf(code, "OnAccessCardSelectionChanged");
        Assert.Contains("AccessCardNoBox.Text = card.CardNo", select);
        Assert.Contains("AccessCardNameBox.Text = card.Name", select);
        Assert.Contains("AccessCardFromBox.Text = card.ValidFrom", select);
        Assert.Contains("AccessCardToBox.Text = card.ValidTo", select);
        Assert.Contains("AccessCardEnabledCheck.IsChecked = card.EnabledOn", select);
        Assert.Contains("ReloadAccessCardDoors()", select);

        var update = SourceContract.BodyOf(code, "OnAccessUpdateCardClicked");
        Assert.Contains("_accessCards.Update(row.Id", update);
        Assert.Contains("AccessCardEnabledCheck.IsChecked == true", update);
        Assert.Contains("ReloadAccessCardPage()", update);
    }

    [Fact]
    public void 門禁頁門設定可綁定自動開門時段群組()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessDoorAutoOpenLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorAutoOpenCombo\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("Settings.AccessDoorAutoOpenLabel", code);
        Assert.Contains("Settings.AccessDoorAutoOpenNone", code);
        Assert.Contains("AccessDoorAutoOpenCombo.ItemsSource = autoOpenChoices", code);

        var select = SourceContract.BodyOf(code, "OnAccessDoorSelectionChanged");
        Assert.Contains("AccessDoorAutoOpenCombo.SelectedValue = door.AutoOpenGroupId", select);

        var apply = SourceContract.BodyOf(code, "OnAccessApplyDoorSettingsClicked");
        Assert.Contains("autoOpenGroupId: autoOpenGroupId", apply);
    }

    [Fact]
    public void 門禁頁三語字串齊備()
    {
        foreach (var key in Keys)
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
