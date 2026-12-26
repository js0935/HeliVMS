using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §17 App 端接線契約：IO 規則的 12 種動作必須有唯一執行出口。
/// </summary>
/// <remarks>
/// 兩個宿主各自持有一份 <c>IoRuleHost</c>；沒有注入通知／路由／SOP／畫面處理器時，
/// 規則觸發後只有事件與 DO 有反應，畫面動作（帶畫面、截圖、播音、地圖、PTZ、通知、SOP）
/// 全部靜默略過。另一邊，監視器在 <c>FeedAsync</c> 之後仍會發 <c>LinkTriggered</c>——
/// 主視窗若再執行一次同一批動作，就會截兩張圖、播兩次音、開兩次地圖。
/// 這條契約釘住「注入完整」與「只執行一次」兩件事。
/// </remarks>
public sealed class IoRuleHostWiringContractTests
{
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string MonitorHost = "src/HeliVMS.App/Services/IoMonitorHost.cs";
    private const string CameraDiHost = "src/HeliVMS.App/Services/CameraDiHost.cs";
    private const string IoWindow = "src/HeliVMS.App/IoWindow.xaml.cs";
    private const string Executor = "src/HeliVMS.Alarms/IoRuleExecutor.cs";

    [Fact]
    public void IO規則宿主接上通知路由SOP與畫面動作處理器()
    {
        foreach (var path in new[] { MonitorHost, CameraDiHost })
        {
            var host = SourceContract.Read(path);
            Assert.Contains("sops: sops", host);
            Assert.Contains("notifications: notifications", host);
            Assert.Contains("routeAlarm: routeAlarm", host);
            Assert.Contains("hostAction: hostAction", host);
            Assert.Contains("acknowledgeAlarms: acknowledgeAlarms", host);
            Assert.Contains("IoRuleHost(", host);
        }

        var main = SourceContract.Read(Main);
        Assert.Contains("new IoSopRepository(_store)", main);
        Assert.Contains("notifications: _notify", main);
        Assert.Contains("routeAlarm: RouteIoRuleAlarmAsync", main);
        Assert.Contains("hostAction: OnIoRuleHostActionAsync", main);
        Assert.Contains("log: OnIoRuleActionLog", main);
        Assert.Contains("acknowledgeAlarms: AcknowledgeAllAlarms", main);
    }

    [Fact]
    public void IO測試視窗也接上新動作整合()
    {
        var ioWindow = SourceContract.Read(IoWindow);
        Assert.Contains("_host = new IoRuleHost(_ports, _rules, new AlarmEventRepository(store), _outputWriter)", ioWindow);
        Assert.Contains("_host.ConfigureIntegrations(sops, notifications, routeAlarm, hostAction, log, acknowledgeAlarms)", ioWindow);

        var main = SourceContract.Read(Main);
        var open = SourceContract.BodyOf(main, "OpenIoWindow");
        Assert.Contains("new IoSopRepository(_store!)", open);
        Assert.Contains("_notify", open);
        Assert.Contains("RouteIoRuleAlarmAsync", open);
        Assert.Contains("OnIoRuleHostActionAsync", open);
        Assert.Contains("AcknowledgeAllAlarms", open);

        Assert.Contains("ConfigureIntegrations(", SourceContract.Read("src/HeliVMS.Alarms/IoRuleHost.cs"));
        Assert.Contains("public void Configure(", SourceContract.Read(Executor));
    }

    [Fact]
    public void 實體復歸按鈕可確認警報並清除事件規則鎖存()
    {
        var main = SourceContract.Read(Main);
        var ack = SourceContract.BodyOf(main, "AcknowledgeAllAlarms");
        Assert.Contains("_eventRules?.AcknowledgeAll()", ack);
        Assert.Contains("_alarmEvents?.AcknowledgeAllPending()", ack);
        Assert.Contains("RefreshUnackBadge()", ack);
        Assert.Contains("Main.IoAlarmAcknowledged", ack);

        var executor = SourceContract.Read(Executor);
        Assert.Contains("IoActionKind.AcknowledgeAlarms", executor);
        Assert.Contains("acknowledgeAlarms", executor);

        var editorXaml = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml");
        Assert.Contains("IoRuleActionAcknowledgeAlarmsItem", editorXaml);
        var editorCode = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        Assert.Contains("IoActionKind.AcknowledgeAlarms", editorCode);
    }

    [Fact]
    public void IO規則動作依種類分派且不由LinkTriggered重複執行()
    {
        var main = SourceContract.Read(Main);

        var execute = SourceContract.BodyOf(main, "ExecuteIoLinkAction");
        foreach (var kind in new[]
                 {
                     "IoActionKind.BringToWall", "IoActionKind.Snapshot", "IoActionKind.Sound",
                     "IoActionKind.MapFocus", "IoActionKind.ResetLayout", "IoActionKind.PtzPreset",
                     "IoActionKind.AccessEmergency",
                 })
        {
            Assert.Contains(kind, execute);
        }

        // LinkTriggered 只做提示，不可再呼叫 ExecuteIoLinkAction（會與執行器重複）。
        var linkTriggered = SourceContract.BodyOf(main, "OnCameraDiLinkTriggered");
        Assert.DoesNotContain("ExecuteIoLinkAction", linkTriggered);
        Assert.Contains("Main.IoRuleTriggered", linkTriggered);

        // 畫面動作由執行器注入的 hostAction 回到主視窗（PTZ 另行非同步等待）。
        var hostAction = SourceContract.BodyOf(main, "OnIoRuleHostActionAsync");
        Assert.Contains("ExecuteIoLinkAction", hostAction);
        Assert.Contains("ExecutePtzPresetActionAsync", hostAction);

        // 舊單動作規則的 legacy 欄位也由執行器交給同一個處理器，不再走第二個出口。
        var executor = SourceContract.Read(Executor);
        Assert.Contains("HasLegacyLinkEffects", executor);
        Assert.Contains("IsHostUiAction", executor);
    }

    [Fact]
    public void 路由警報會經過主視窗的事件平面()
    {
        var main = SourceContract.Read(Main);
        Assert.Contains("routeAlarm: RouteIoRuleAlarmAsync", main);

        var route = SourceContract.BodyOf(main, "RouteIoRuleAlarmAsync");
        Assert.Contains("RouteAlarm(record)", route);
    }

    [Fact]
    public void 地圖與PTZ動作帶上目標頻道與預設點()
    {
        var main = SourceContract.Read(Main);

        var map = SourceContract.BodyOf(main, "OpenMapWindow");
        Assert.Contains("RequireFeature(LicenseFeatures.Gis)", map);
        Assert.Contains("new MapWindow(_store!, locateChannelId", map);

        var ptz = SourceContract.BodyOf(main, "ExecutePtzPresetActionAsync");
        Assert.Contains("ChannelRepository", ptz);
        Assert.Contains("OnvifServiceFactory.Create(", ptz);
        Assert.Contains("GetProfilesAsync(", ptz);
        Assert.Contains("OnvifPtzExecutor(", ptz);
        Assert.Contains("GotoPresetAsync(", ptz);
    }

    [Fact]
    public void 佈局復歸的新動作會取消舊計時()
    {
        var main = SourceContract.Read(Main);
        var reset = SourceContract.BodyOf(main, "ScheduleLinkReset");
        Assert.Contains("_linkResetCts?.Cancel()", reset);
        Assert.Contains("new CancellationTokenSource()", reset);
        Assert.Contains("Task.Delay(TimeSpan.FromSeconds(seconds), cts.Token)", reset);
        Assert.Contains("ReferenceEquals(_linkResetCts, cts)", reset);
    }

    [Fact]
    public void PTZ動作以預設點名稱解析後才送出()
    {
        var ptz = SourceContract.BodyOf(SourceContract.Read(Main), "ExecutePtzPresetActionAsync");
        Assert.Contains("new OnvifPtzExecutor(", ptz);
        Assert.Contains("GotoPresetAsync(action.Param", ptz);
    }

    [Fact]
    public void IO視窗摘要涵蓋全部動作種類且三語齊備()
    {
        var io = SourceContract.Read(IoWindow);
        var summary = SourceContract.BodyOf(io, "SummaryOfAction");
        var refresh = SourceContract.BodyOf(io, "RefreshViews");

        var keys = new[]
        {
            "Io.ActionRouteAlarm", "Io.ActionBringToWall", "Io.ActionSnapshot", "Io.ActionSound",
            "Io.ActionMapFocus", "Io.ActionResetLayout", "Io.ActionPtzPreset", "Io.ActionNotify",
            "Io.ActionSop", "Io.ActionAcknowledgeAlarms", "Io.ActionAccessEmergency", "Io.SummaryRouteAlarm", "Io.SummaryBringToWall", "Io.SummarySnapshot",
            "Io.SummarySound", "Io.SummaryMapFocus", "Io.SummaryResetLayout", "Io.SummaryPtzPreset",
            "Io.SummaryNotify", "Io.SummarySop", "Io.SummaryAcknowledgeAlarms", "Io.SummaryAccessEmergency",
        };

        foreach (var key in keys)
        {
            Assert.Contains($"\"{key}\"", io);
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }

        foreach (var kind in new[]
                 {
                     "IoActionKind.RouteAlarm", "IoActionKind.BringToWall", "IoActionKind.Snapshot",
                     "IoActionKind.Sound", "IoActionKind.MapFocus", "IoActionKind.ResetLayout",
                     "IoActionKind.PtzPreset", "IoActionKind.Notify", "IoActionKind.Sop",
                     "IoActionKind.AcknowledgeAlarms", "IoActionKind.AccessEmergency",
                 })
        {
            Assert.Contains(kind, summary);
            Assert.Contains(kind, refresh);
        }
    }

    [Fact]
    public void IO規則緊急全開動作接上緊急全開服務()
    {
        var main = SourceContract.Read(Main);
        Assert.Contains("new AccessEmergencyService(", main);
        Assert.Contains("EmergencyOpenDoorAsync(", main);
        Assert.Contains("TriggerEmergencyAsync(", SourceContract.BodyOf(main, "ExecuteIoLinkAction"));

        var trigger = SourceContract.BodyOf(main, "TriggerEmergencyAsync");
        Assert.Contains("AccessEmergencyPolicy.ParseParam(", trigger);
        Assert.Contains("TriggerAsync(", trigger);
    }
}
