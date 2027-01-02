namespace HeliVMS.App.Tests;

/// <summary>
/// §419／§420 舊版「進階設定」（SettingsWindow 的 PageAccess）盤點與缺項補進新版 AccessWindow 26 頁：
/// 命令面板、心跳失聯門檻、parser 設定、控制器序列埠欄位、測試開門、可通行卡查詢與登入記錄。
/// §421 已將舊 PageAccess 與「進階設定」入口完全移除。
/// </summary>
public sealed class AccessLegacyIntegrationContractTests
{
    private const string AccessXaml = "src/HeliVMS.App/AccessWindow.xaml";
    private const string AccessCode = "src/HeliVMS.App/AccessWindow.xaml.cs";
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";

    [Fact]
    public void 舊版進階設定缺項已補進新版門禁視窗二十六頁()
    {
        var xaml = SourceContract.Read(AccessXaml);
        foreach (var needle in new[]
                 {
                     "x:Name=\"DeviceTransportBox\"", "x:Name=\"DeviceSerialPortBox\"", "x:Name=\"DeviceBaudBox\"",
                     "x:Name=\"DeviceInterfaceBox\"", "x:Name=\"DeviceStationBox\"",
                     "x:Name=\"DeviceExtraEditor\"", "x:Name=\"DevParserBox\"", "x:Name=\"DevHeartbeatMissedBox\"",
                     "x:Name=\"DevHeartbeatMissedApplyButton\"", "x:Name=\"DevCommandDispatchCheck\"",
                     "x:Name=\"DevCommandDispatchApplyButton\"", "x:Name=\"DevCommandDeviceBox\"",
                     "x:Name=\"DevCommandKindBox\"", "x:Name=\"DevCommandSendButton\"",
                     "x:Name=\"ToolsExtraEditor\"", "x:Name=\"ToolTestDoorBox\"", "x:Name=\"ToolTestReasonBox\"",
                     "x:Name=\"ToolTestOpenButton\"", "x:Name=\"ToolInquiryDeviceBox\"",
                     "x:Name=\"ToolInquiryTimeGroupBox\"", "x:Name=\"ToolInquiryCardBox\"",
                     "x:Name=\"ToolInquiryQueryButton\"", "x:Name=\"ToolInquiryList\"",
                     "x:Name=\"RecordsLoginEditor\"", "x:Name=\"RecLoginRefreshButton\"", "x:Name=\"RecLoginList\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = SourceContract.Read(AccessCode);
        foreach (var needle in new[]
                 {
                     "DeviceExtraEditor.Visibility = id == \"devices\" ? Visibility.Visible : Visibility.Collapsed",
                     "ToolsExtraEditor.Visibility = id == \"tools\" ? Visibility.Visible : Visibility.Collapsed",
                     "RecordsLoginEditor.Visibility = id == \"records-query\" ? Visibility.Visible : Visibility.Collapsed",
                     "SelectComboTag(DeviceTransportBox, selectedDevice.Transport)",
                     "AccessRecordParserSetting.Key",
                     "AccessHeartbeatPolicy.MissedSettingKey",
                     "AccessCommandDispatchPolicy.SettingKey",
                 })
        {
            Assert.Contains(needle, code);
        }

        var parser = SourceContract.BodyOf(code, "OnDevParserChanged");
        Assert.Contains("structured ? AccessRecordParserSetting.Structured : AccessRecordParserSetting.Raw", parser);
        var missed = SourceContract.BodyOf(code, "OnDevHeartbeatMissedApplyClicked");
        Assert.Contains("AccessHeartbeatPolicy.IsValidMissedThreshold", missed);
        var dispatch = SourceContract.BodyOf(code, "OnDevCommandDispatchApplyClicked");
        Assert.Contains("DevCommandDispatchCheck.IsChecked", dispatch);
        var command = SourceContract.BodyOf(code, "OnDevCommandSendClicked");
        Assert.Contains("PongeeControllerCommands.TryParse", command);
        Assert.Contains("PongeeControllerCommandService", command);
        Assert.Contains("service.SendAsync(deviceId, command, address, value, first, second)", command);
        var testOpen = SourceContract.BodyOf(code, "OnToolTestOpenClicked");
        Assert.Contains("PongeeDoorCommandService", testOpen);
        Assert.Contains("service.OpenDoorAsync(doorId)", testOpen);
        Assert.Contains("access.door.open", testOpen);
        var inquiry = SourceContract.BodyOf(code, "OnToolInquiryQueryClicked");
        Assert.Contains("AccessReaderInquiryRepository", inquiry);
        Assert.Contains("Search(deviceId, timeGroupId, ToolInquiryCardBox.Text, 200)", inquiry);
        var login = SourceContract.BodyOf(code, "ReloadLoginRecords");
        Assert.Contains("ListLoginRecords(null, 50)", login);

        // §421：舊版 PageAccess 已完全移除。
        var settings = SourceContract.Read(SettingsXaml);
        Assert.DoesNotContain("x:Name=\"PageAccess\"", settings);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,810", doc);
            Assert.Contains("App 1,401", doc);
            Assert.Contains("§419", doc);
        }
        Assert.Contains("### 12.20 舊版進階設定盤點與缺項補進 26 頁（§419；舊版已於 §421 移除）", redesign);
        Assert.Contains("| AccessCommandHeading |", redesign);
        Assert.Contains("| 測試 | .NET **7,948**（App 1,430）＋ vitest **116 檔 786** | §473 |", redesign);
        Assert.Contains("§419 舊版進階設定盤點與缺項補進", architecture);
        Assert.Contains("## 419. 舊版進階設定盤點與缺項補進 26 頁（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("舊版進階設定盤點與缺項補進（§419）", readme);
        Assert.Contains("舊版進階設定盤點與缺項補進（§419）", changelog);
        Assert.Contains("舊版進階設定盤點與缺項補進（§419）", remaining);
    }

    [Fact]
    public void 舊版進階設定剩餘缺項已補進新版門禁視窗二十六頁()
    {
        var xaml = SourceContract.Read(AccessXaml);
        foreach (var needle in new[]
                 {
                     "x:Name=\"ReaderExtraEditor\"", "x:Name=\"RpSaveButton\"", "x:Name=\"Pin1Box\"",
                     "x:Name=\"Pin8Box\"", "x:Name=\"PinsSaveButton\"", "x:Name=\"PinsClearButton\"",
                     "x:Name=\"EmployeeExtraEditor\"", "x:Name=\"DeptAddButton\"", "x:Name=\"DeptList\"",
                     "x:Name=\"EmpAdvancedSaveButton\"", "x:Name=\"VisitorExtraEditor\"",
                     "x:Name=\"VisitorExportButton\"", "x:Name=\"VisitorAutoRunButton\"", "x:Name=\"VisitorDoorsList\"",
                     "x:Name=\"CardFloorEditor\"", "x:Name=\"CardFloorSaveButton\"", "x:Name=\"CardFloorRelayList\"",
                     "x:Name=\"MaintExtraEditor\"", "x:Name=\"MaintAutoRunButton\"", "x:Name=\"MaintSnapshotDeleteButton\"",
                     "x:Name=\"MaintDiffRunButton\"", "x:Name=\"OverviewEditor\"", "x:Name=\"OvQueryButton\"",
                     "x:Name=\"OvCanvas\"", "SelectionChanged=\"OnReaderDoorChanged\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = SourceContract.Read(AccessCode);
        foreach (var needle in new[]
                 {
                     "ReaderExtraEditor.Visibility = id == \"reader\" ? Visibility.Visible : Visibility.Collapsed",
                     "EmployeeExtraEditor.Visibility = id == \"employees\" ? Visibility.Visible : Visibility.Collapsed",
                     "VisitorExtraEditor.Visibility = id == \"visitors\" ? Visibility.Visible : Visibility.Collapsed",
                     "CardFloorEditor.Visibility = id == \"cards-permissions\" ? Visibility.Visible : Visibility.Collapsed",
                     "MaintExtraEditor.Visibility = id == \"maintenance\" ? Visibility.Visible : Visibility.Collapsed",
                     "OverviewEditor.Visibility = id == \"overview\" ? Visibility.Visible : Visibility.Collapsed",
                     "doorIds: VisitorDoorsList.SelectedItems.OfType<AccessDoorChoice>()",
                 })
        {
            Assert.Contains(needle, code);
        }

        var paramsSave = SourceContract.BodyOf(code, "OnReaderParamsSaveClicked");
        Assert.Contains("AccessReaderParamsRepository", paramsSave);
        Assert.Contains("current with", paramsSave);
        Assert.Contains("AdvancedTimeSignal = RpAdvancedTimeSignalCheck.IsChecked == true ? 1 : 0", paramsSave);
        var pinsSave = SourceContract.BodyOf(code, "OnReaderPinsSaveClicked");
        Assert.Contains("AccessDoorPins.FromPins(new[]", pinsSave);
        Assert.Contains("Pin1Box.Text, Pin2Box.Text, Pin3Box.Text, Pin4Box.Text,", pinsSave);
        Assert.Contains("Pin5Box.Text, Pin6Box.Text, Pin7Box.Text, Pin8Box.Text,", pinsSave);
        var deptAdd = SourceContract.BodyOf(code, "OnDeptAddClicked");
        Assert.Contains("AddDepartment(DeptNameBox.Text)", deptAdd);
        var empSave = SourceContract.BodyOf(code, "OnEmployeeAdvancedSaveClicked");
        Assert.Contains("repo.Update(", empSave);
        Assert.Contains("NullIfEmpty(EmpPasswordBox.Text)", empSave);
        var visitorExport = SourceContract.BodyOf(code, "OnVisitorExportClicked");
        Assert.Contains("AccessVisitorCardCsv.Render", visitorExport);
        var visitorRun = SourceContract.BodyOf(code, "OnVisitorAutoRunClicked");
        Assert.Contains("AccessVisitorMonitor", visitorRun);
        Assert.Contains("monitor.RunNow()", visitorRun);
        var cardFloor = SourceContract.BodyOf(code, "OnCardFloorSaveClicked");
        Assert.Contains("AccessCardFloorRepository", cardFloor);
        Assert.Contains("ReplaceForCard(card, relays)", cardFloor);
        var autoBackup = SourceContract.BodyOf(code, "OnMaintAutoRunClicked");
        Assert.Contains("AccessConfigAutoBackupMonitor", autoBackup);
        var diff = SourceContract.BodyOf(code, "OnMaintDiffRunClicked");
        Assert.Contains("AccessConfigBackupDiff", diff);
        Assert.Contains("Compare(fromJson, toJson, fromName, toName)", diff);
        var stats = SourceContract.BodyOf(code, "ReloadOverviewStats");
        Assert.Contains("AccessStatsRepository", stats);
        Assert.Contains("Query(fromUtc, toUtc, hourly, top: 0)", stats);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,811", doc);
            Assert.Contains("App 1,402", doc);
            Assert.Contains("§420", doc);
        }
        Assert.Contains("### 12.21 舊版進階設定剩餘缺項補齊（§420）", redesign);
        Assert.Contains("| 測試 | .NET **7,948**（App 1,430）＋ vitest **116 檔 786** | §473 |", redesign);
        Assert.Contains("§420 舊版進階設定剩餘缺項補齊", architecture);
        Assert.Contains("## 420. 舊版進階設定剩餘缺項補齊（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("舊版進階設定剩餘缺項補齊（§420）", readme);
        Assert.Contains("舊版進階設定剩餘缺項補齊（§420）", changelog);
        Assert.Contains("舊版進階設定剩餘缺項補齊（§420）", remaining);
    }

    [Fact]
    public void 舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
        AccessLegacyRemoval.AssertAccessWindow26PagesIntact();

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,812", doc);
            Assert.Contains("App 1,403", doc);
            Assert.Contains("§421", doc);
        }
        Assert.Contains("### 12.22 移除舊版門禁頁與進階設定入口（§421）", redesign);
        Assert.Contains("### 12.20 舊版進階設定盤點與缺項補進 26 頁（§419；舊版已於 §421 移除）", redesign);
        Assert.Contains("| 測試 | .NET **7,948**（App 1,430）＋ vitest **116 檔 786** | §473 |", redesign);
        Assert.Contains("§421 移除舊版門禁頁與進階設定入口", architecture);
        Assert.Contains("## 421. 移除舊版門禁頁與進階設定入口（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("移除舊版門禁頁與進階設定入口（§421）", readme);
        Assert.Contains("移除舊版門禁頁與進階設定入口（§421）", changelog);
        Assert.Contains("移除舊版門禁頁與進階設定入口（§421）", remaining);
        Assert.Contains("**.NET 測試方法 7,948 ＋ vitest 786 條**", architecture);

        // §12.20 對照表 34 個舊版區塊全部「已涵蓋」。
        var start = redesign.IndexOf("### 12.20 ", StringComparison.Ordinal);
        var end = redesign.IndexOf("### 12.21 ", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "找不到 §12.20 對照表");
        var table = redesign[start..end];
        Assert.DoesNotContain("缺（下一輪）", table);
        Assert.DoesNotContain("部分涵蓋", table);
        var covered = System.Text.RegularExpressions.Regex.Matches(table, @"\| Access\w+Heading \|").Count;
        Assert.Equal(34, covered);
    }
}
