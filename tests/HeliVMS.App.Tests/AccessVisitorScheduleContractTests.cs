using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客到期巡檢排程（§282）：桌面控制項、MainWindow 監看接線、三語字串與事件標籤。
/// </summary>
public sealed class AccessVisitorScheduleContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 訪客巡檢排程控制項與事件齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 主視窗啟動訪客巡檢並在關窗時釋放()
    {
        var source = Read("src", "HeliVMS.App", "MainWindow.xaml.cs");
        Assert.Contains("private AccessVisitorMonitor? _accessVisitorMonitor;", source);
        Assert.Contains("_accessVisitorMonitor = new AccessVisitorMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog);", source);
        Assert.Contains("_accessVisitorMonitor.Start();", source);
        Assert.Contains("var visitorMonitor = _accessVisitorMonitor;", source);
        Assert.Contains("_accessVisitorMonitor = null;", source);
        Assert.Contains("RunShutdownStep(\"關閉訪客巡檢\", () => DisposeSync(visitorMonitor), QuickStepTimeout);", source);
    }

    [Fact]
    public void 三語都補齊訪客巡檢與事件標籤的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.VisitorAutoEnabled",
                     "Settings.VisitorWarnHours",
                     "Settings.VisitorAutoSave",
                     "Settings.VisitorAutoRun",
                     "Settings.VisitorAutoSaved",
                     "Settings.VisitorAutoRan",
                     "Settings.VisitorAutoInvalid",
                     "Settings.VisitorAutoFailed",
                     "EventCenter.TypeAccessVisitorExpiring",
                     "EventCenter.TypeAccessVisitorExpired",
                     "EventCenter.TypeAccessVisitorCheckIn",
                     "EventCenter.TypeAccessVisitorCheckOut",
                     "EventCenter.DetailVisitorExpiring",
                     "EventCenter.DetailVisitorExpired",
                     "EventCenter.DetailVisitorCheckIn",
                     "EventCenter.DetailVisitorCheckOut",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        var alert = Read("src", "HeliVMS.App", "Services", "AlertText.cs");
        foreach (var code in new[] { "access_visitor_expiring", "access_visitor_expired", "access_visitor_checkin", "access_visitor_checkout" })
        {
            Assert.Contains($"\"{code}\"", alert);
        }

        Assert.Contains("\"access_visitor_checkin\" => Localizer.T(\"EventCenter.TypeAccessVisitorCheckIn\")", alert);
        var detail = Read("src", "HeliVMS.Alarms", "EventDetailText.cs");
        Assert.Contains("EventCenter.DetailVisitorCheckIn", detail);
        Assert.Contains("kind=visitor;id=", detail);
    }
}
