using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 事件規則 DO 跟隨模式的契約：表單勾選、動作 JSON 帶 doMode=follow、
/// 執行期由運動起訖訊號（MotionSignal／MotionEnded）驅動 HoldOn／HoldOff。
/// </summary>
public sealed class EventRuleDoFollowContractTests
{
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string Session = "src/HeliVMS.App/Services/ChannelSession.cs";
    private const string Manager = "src/HeliVMS.App/Services/ChannelManager.cs";
    private const string Engine = "src/HeliVMS.Alarms/MotionEventEngine.cs";

    [Fact]
    public void 事件規則可設定DO跟隨模式()
    {
        var xaml = SourceContract.Read(RulesXaml);
        foreach (var name in new[] { "RulesSimpleDoFollowCheck", "RulesSimpleDoFollowHintText" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(RulesCode);
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Rules.SimpleDoFollow", apply);
        Assert.Contains("Rules.SimpleDoFollowTip", apply);
        Assert.Contains("Rules.SimpleDoFollowHint", apply);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("RulesSimpleDoFollowCheck.IsChecked == true", confirm);
        Assert.Contains("doFollow);", confirm);

        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("TryParseDoMode(rule.ActionsJson)", edit);

        Assert.Contains("RulesSimpleDoFollowCheck.IsChecked = false;", code);
    }

    [Fact]
    public void 跟隨模式由運動起訖訊號驅動()
    {
        var main = SourceContract.Read(Main);
        Assert.Contains("manager.MotionEnded += (_, e) => OnMotionEnded(e.ChannelId);", main);

        var start = SourceContract.BodyOf(main, "OnMotionFollowStart");
        Assert.Contains("FollowDoPorts(channelId, \"motion\", DateTime.UtcNow)", start);
        Assert.Contains("_eventDoPulser.HoldOn(portId)", start);

        var ended = SourceContract.BodyOf(main, "OnMotionEnded");
        Assert.Contains("FollowDoPorts(channelId, \"motion\", DateTime.UtcNow)", ended);
        Assert.Contains("_eventDoPulser.HoldOff(portId)", ended);

        var signal = SourceContract.BodyOf(main, "OnMotionSignal");
        Assert.Contains("OnMotionFollowStart(channelId)", signal);

        var apply = SourceContract.BodyOf(main, "ApplyEventRules");
        Assert.Contains("!actions.IsDoFollow", apply);

        Assert.Contains("public event EventHandler? MotionEnded;", SourceContract.Read(Session));
        Assert.Contains("_motion.MotionEnded += (_, _) => MotionEnded?.Invoke(this, EventArgs.Empty);", SourceContract.Read(Session));
        Assert.Contains("public event EventHandler<(int Cell, int ChannelId)>? MotionEnded;", SourceContract.Read(Manager));
        Assert.Contains("session.MotionEnded += (_, _) => MotionEnded?.Invoke(this, (session.Cell, session.ChannelId));", SourceContract.Read(Manager));

        var engine = SourceContract.Read(Engine);
        var finalize = SourceContract.BodyOf(engine, "FinalizeLocked");
        Assert.Contains("MotionEnded?.Invoke(this, EventArgs.Empty)", finalize);
        Assert.Contains("MotionEnded?.Invoke(this, EventArgs.Empty)", engine);
        Assert.Contains("public event EventHandler? MotionEnded;", engine);
    }

    [Fact]
    public void 非運動事件的跟隨以自動復歸秒數驅動()
    {
        var main = SourceContract.Read(Main);
        var apply = SourceContract.BodyOf(main, "ApplyEventRules");

        // 跟隨＋非運動事件：以規則的自動復歸秒數當結束點（HoldFor），沒設自動復歸就不驅動。
        Assert.Contains("actions.IsDoFollow", apply);
        Assert.Contains("record.EventType, \"motion\"", apply);
        Assert.Contains("actions.Reset is { } followReset", apply);
        Assert.Contains("RuleResetTime.IsValid(followReset.Value, followReset.Unit)", apply);
        Assert.Contains("HoldFor(doPortId, RuleResetTime.ToSeconds(followReset.Value, followReset.Unit))", apply);

        var pulser = SourceContract.Read("src/HeliVMS.Alarms/EventDoPulser.cs");
        Assert.Contains("public void HoldFor(long portId, int seconds) => Trigger(portId, seconds);", pulser);

        // 表單提示要說清楚非運動事件的跟隨靠自動復歸，否則操作員勾了沒反應又找不到原因。
        Assert.Contains("自動復歸", I18n.Get("zh-Hant", "Rules.SimpleDoFollowHint"));
        Assert.Contains("自动复位", I18n.Get("zh-Hans", "Rules.SimpleDoFollowHint"));
        Assert.Contains("auto-reset", I18n.Get("en", "Rules.SimpleDoFollowHint"));
    }

    [Fact]
    public void 跟隨模式三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Rules.SimpleDoFollow", "Rules.SimpleDoFollowTip", "Rules.SimpleDoFollowHint",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }

        Assert.Contains("跟隨運動事件", I18n.Get("zh-Hant", "Rules.SupportHint"));
        Assert.Contains("跟随运动事件", I18n.Get("zh-Hans", "Rules.SupportHint"));
        Assert.Contains("follow-motion", I18n.Get("en", "Rules.SupportHint"));
    }
}
