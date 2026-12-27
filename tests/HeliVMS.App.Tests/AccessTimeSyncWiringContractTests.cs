namespace HeliVMS.App.Tests;

/// <summary>
/// 定期自動對時監看接線契約（§184）：主視窗啟動時建立並啟動 AccessTimeSyncMonitor，關窗時收掉；
/// 設定經 Web API 的 /api/config 讀寫（見 ApiTests 的 Config_AccessTimeSyncSettingsRoundTrip）。
/// </summary>
public sealed class AccessTimeSyncWiringContractTests
{
    private const string MainWindow = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 主視窗啟動自動對時監看並在關窗時釋放()
    {
        var source = SourceContract.Read(MainWindow);
        Assert.Contains("private AccessTimeSyncMonitor? _accessTimeSync;", source);
        Assert.Contains("_accessTimeSync = new AccessTimeSyncMonitor(_store, _notify.Enqueue", source);
        Assert.Contains("_accessTimeSync.Start();", source);
        Assert.Contains("var timeSync = _accessTimeSync;", source);
        Assert.Contains("_accessTimeSync = null;", source);
        Assert.Contains("RunShutdownStep(\"關閉自動對時\", () => DisposeSync(timeSync), QuickStepTimeout);", source);
    }
}
