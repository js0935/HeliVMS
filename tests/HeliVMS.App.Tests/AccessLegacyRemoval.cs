namespace HeliVMS.App.Tests;

/// <summary>
/// §421：舊版 SettingsWindow <c>PageAccess</c> 與 AccessWindow「進階設定」入口已移除的共用契約斷言。
/// 26 頁的新版 AccessWindow 已涵蓋全部門禁功能（見 docs/ACCESS-REDESIGN.md §12.20／§12.22）。
/// </summary>
internal static class AccessLegacyRemoval
{
    public static void AssertLegacyRemoved()
    {
        var settingsXaml = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml");
        var settingsCode = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        var accessXaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        var accessCode = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml.cs");
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");

        // 舊版 SettingsWindow PageAccess 與 11 個子面板完全移除。
        Assert.DoesNotContain("x:Name=\"PageAccess\"", settingsXaml);
        Assert.DoesNotContain("SettingsPageAccess", settingsXaml);
        foreach (var name in new[]
                 {
                     "AccessSubDeviceButton", "AccessSubDoorButton", "AccessSubTestButton", "AccessSubCardButton",
                     "AccessSubTimeButton", "AccessSubHolidayButton", "AccessSubLinkButton", "AccessSubInterlockButton",
                     "AccessSubEventsButton", "AccessSubAttendanceButton", "AccessSubStatsButton",
                     "AccessDeviceList", "AccessDoorList", "AccessOverviewText", "AccessCardList", "AccessVisitorList",
                     "AccessCommandKindCombo", "AccessParserCombo", "AccessHeartbeatMissedBox",
                     "AccessReaderParamsSaveButton", "AccessDoorPinsDoorCombo", "AccessStatsCanvas",
                 })
        {
            Assert.DoesNotContain(name, settingsXaml);
            Assert.DoesNotContain(name, settingsCode);
        }
        Assert.DoesNotContain("ShowLegacyAccessPage", settingsCode);
        Assert.DoesNotContain("PageAccess.Visibility", settingsCode);
        Assert.DoesNotContain("_accessLiveTimer", settingsCode);
        Assert.DoesNotContain("new AccessDeviceRepository(store)", settingsCode);
        Assert.DoesNotContain("new AccessDoorRepository(store)", settingsCode);

        // AccessWindow 不再有「進階設定」入口與字串。
        Assert.DoesNotContain("AdvancedSettingsButton", accessXaml);
        Assert.DoesNotContain("AccessAdvancedSettingsButton", accessXaml);
        Assert.DoesNotContain("OnAdvancedSettingsClicked", accessXaml);
        Assert.DoesNotContain("OnAdvancedSettingsClicked", accessCode);
        Assert.DoesNotContain("OpenAdvancedSettings", accessCode);
        Assert.DoesNotContain("Access.AdvancedSettings", accessCode);
        Assert.DoesNotContain("Access.AdvancedSettings", i18n);
        Assert.DoesNotContain("Access.AdvancedSettingsTip", i18n);

        // 設定中心側欄「門禁」仍直接開新版 AccessWindow（單一實例）。
        var nav = SourceContract.BodyOf(settingsCode, "OnNavChanged");
        Assert.Contains("OpenAccessWindow();", nav);
        Assert.Contains("var window = new AccessWindow(_store);", SourceContract.BodyOf(settingsCode, "OpenAccessWindow"));
    }

    public static void AssertAccessWindow26PagesIntact()
    {
        var catalog = SourceContract.Read("src/HeliVMS.App/AccessPageCatalog.cs");
        var pages = System.Text.RegularExpressions.Regex.Matches(catalog, @"new\(""[a-z\-]+"",\s*Group[A-Za-z]+,\s*""Access\.Page[A-Za-z]+""\)");
        Assert.Equal(26, pages.Count);
        var accessXaml = SourceContract.Read("src/HeliVMS.App/AccessWindow.xaml");
        foreach (var editor in new[]
                 {
                     "CardEditor", "EmployeeEditor", "EmployeeExtraEditor", "DeviceEditor", "DeviceExtraEditor",
                     "DoorEditor", "ReaderEditor", "ReaderExtraEditor", "SwitchCardEditor", "ModesEditor",
                     "TimeEditor", "TimeCalendarEditor", "PermissionGroupEditor", "CardsPermissionsEditor",
                     "CardFloorEditor", "RulesEditor", "ElevatorEditor", "AutoEditor", "PeopleAdvancedEditor",
                     "PersonDoorEditor", "VisitorEditor", "VisitorExtraEditor", "ReservationEditor",
                     "EmergencyEditor", "EventsEditor", "RecordsEditor", "RecordsLoginEditor", "AnomalyEditor",
                     "MaintenanceEditor", "MaintExtraEditor", "AttendanceEditor", "ReportsEditor", "ToolsEditor",
                     "ToolsExtraEditor", "MonitorEditor", "OverviewEditor",
                 })
        {
            Assert.Contains($"x:Name=\"{editor}\"", accessXaml);
        }
    }
}
