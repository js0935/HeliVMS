namespace HeliVMS.App.Tests;

/// <summary>
/// §419 舊版「進階設定」（SettingsWindow 的 PageAccess）盤點與缺項補進新版 AccessWindow 26 頁：
/// 命令面板、心跳失聯門檻、parser 設定、控制器序列埠欄位、測試開門、可通行卡查詢與登入記錄。
/// 本輪只補缺，舊 PageAccess 保留。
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

        // 本輪只補缺，舊版 PageAccess 保留（下一輪確認全部涵蓋後才移除）。
        var settings = SourceContract.Read(SettingsXaml);
        Assert.Contains("x:Name=\"PageAccess\"", settings);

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
        Assert.Contains("### 12.20 舊版進階設定盤點與缺項補進 26 頁（§419）", redesign);
        Assert.Contains("| AccessCommandHeading |", redesign);
        Assert.Contains("| 測試 | .NET **7,810**（App 1,401）＋ vitest **109 檔 764** | §419 |", redesign);
        Assert.Contains("§419 舊版進階設定盤點與缺項補進", architecture);
        Assert.Contains("## 419. 舊版進階設定盤點與缺項補進 26 頁（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("舊版進階設定盤點與缺項補進（§419）", readme);
        Assert.Contains("舊版進階設定盤點與缺項補進（§419）", changelog);
        Assert.Contains("舊版進階設定盤點與缺項補進（§419）", remaining);
    }
}
