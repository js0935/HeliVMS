using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 異常偵測排程（§278）：桌面控制項、MainWindow 監看接線、三語字串與事件標籤。
/// </summary>
public sealed class AccessAnomalyScheduleContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 異常偵測排程控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessAnomalyAutoCheck", "AccessAnomalyAutoIntervalLabel", "AccessAnomalyAutoIntervalBox",
                     "AccessAnomalyAutoThresholdLabel", "AccessAnomalyAutoThresholdBox",
                     "AccessAnomalyAutoSaveButton", "AccessAnomalyAutoRunButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessAnomalyAutoSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAnomalyAutoRunClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("void ReloadAccessAnomalySchedule()", code);
        Assert.Contains("AccessAnomalySchedulePolicy.ReadSettings(_settings)", code);
        Assert.Contains("AccessAnomalySchedulePolicy.IsValidIntervalHours(hours)", code);
        Assert.Contains("AccessAnomalySchedulePolicy.IsValidNotifyThreshold(threshold)", code);
        Assert.Contains("AccessAnomalySchedulePolicy.IsValidDays(days)", code);
        Assert.Contains("AccessAnomalySchedulePolicy.EnabledSettingKey", code);
        Assert.Contains("void OnAccessAnomalyAutoSaveClicked(", code);
        Assert.Contains("new HeliVMS.Alarms.AccessAnomalyMonitor(_store)", code);
        Assert.Contains("monitor.RunNow()", code);
        Assert.Contains("void OnAccessAnomalyAutoRunClicked(", code);
        Assert.Contains("Settings.AnomalyAutoSaved", code);
        Assert.Contains("Settings.AnomalyAutoInvalid", code);
        Assert.Contains("ReloadAccessAnomalySchedule();", code);
    }

    [Fact]
    public void 主視窗啟動異常偵測監看並在關窗時釋放()
    {
        var source = Read("src", "HeliVMS.App", "MainWindow.xaml.cs");
        Assert.Contains("private AccessAnomalyMonitor? _accessAnomalyMonitor;", source);
        Assert.Contains("_accessAnomalyMonitor = new AccessAnomalyMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog);", source);
        Assert.Contains("_accessAnomalyMonitor.Start();", source);
        Assert.Contains("var anomalyMonitor = _accessAnomalyMonitor;", source);
        Assert.Contains("_accessAnomalyMonitor = null;", source);
        Assert.Contains("RunShutdownStep(\"關閉異常偵測\", () => DisposeSync(anomalyMonitor), QuickStepTimeout);", source);
    }

    [Fact]
    public void 三語都補齊異常偵測排程與事件標籤的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AnomalyAutoEnabled",
                     "Settings.AnomalyAutoInterval",
                     "Settings.AnomalyAutoThreshold",
                     "Settings.AnomalyAutoSave",
                     "Settings.AnomalyAutoRun",
                     "Settings.AnomalyAutoSaved",
                     "Settings.AnomalyAutoRan",
                     "Settings.AnomalyAutoNever",
                     "Settings.AnomalyAutoLastRun",
                     "Settings.AnomalyAutoInvalid",
                     "EventCenter.TypeAccessAnomalyDetected",
                     "EventCenter.DetailAccessAnomalyDetected",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        var alert = Read("src", "HeliVMS.App", "Services", "AlertText.cs");
        Assert.Contains("\"access_anomaly_detected\"", alert);
        Assert.Contains("\"access_anomaly_detected\" => Localizer.T(\"EventCenter.TypeAccessAnomalyDetected\")", alert);
        var detail = Read("src", "HeliVMS.Alarms", "EventDetailText.cs");
        Assert.Contains("EventCenter.DetailAccessAnomalyDetected", detail);
        Assert.Contains("kind=anomaly;type=", detail);
    }
}
