using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 事件規則層級截圖的契約：簡易表單勾選、動作 JSON 寫入、執行期取事件頻道即時影格。
/// </summary>
public sealed class EventRuleSnapshotContractTests
{
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string Session = "src/HeliVMS.App/Services/ChannelSession.cs";

    [Fact]
    public void 事件規則可設定命中時截圖()
    {
        var xaml = SourceContract.Read(RulesXaml);
        foreach (var name in new[] { "RulesSimpleSnapshotCheck", "RulesSimpleSnapshotHintText" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(RulesCode);
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Rules.SimpleSnapshot", apply);
        Assert.Contains("Rules.SimpleSnapshotTip", apply);
        Assert.Contains("Rules.SimpleSnapshotHint", apply);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("RulesSimpleSnapshotCheck.IsChecked == true", confirm);

        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("TryParseSnapshot(rule.ActionsJson)", edit);

        Assert.Contains("RulesSimpleSnapshotCheck.IsChecked = false;", code);
    }

    [Fact]
    public void 事件規則命中截圖會取即時影格且不覆蓋事件快照()
    {
        var main = SourceContract.Read(Main);
        var apply = SourceContract.BodyOf(main, "ApplyEventRules");
        Assert.Contains("actions.Snapshot == true", apply);
        Assert.Contains("CaptureRuleSnapshot(match.RuleId, record.ChannelId)", apply);
        Assert.Contains("record.SnapshotPath ?? ruleSnapshot", apply);

        var capture = SourceContract.BodyOf(main, "CaptureRuleSnapshot");
        Assert.Contains("ChannelSessionFor(channelId)?.LastFrame", capture);
        Assert.Contains("RuleSnapshotWriter.TrySave(", capture);

        var session = SourceContract.Read(Session);
        Assert.Contains("_lastFrame = frame;", session);
        Assert.Contains("public VideoFrame? LastFrame => _lastFrame;", session);
    }

    [Fact]
    public void 事件規則截圖三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Rules.SimpleSnapshot", "Rules.SimpleSnapshotTip", "Rules.SimpleSnapshotHint",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }

        Assert.Contains("事件規則命中時截圖", I18n.Get("zh-Hant", "Rules.SupportHint"));
        Assert.Contains("事件规则命中时截图", I18n.Get("zh-Hans", "Rules.SupportHint"));
        Assert.Contains("event-rule snapshot on match", I18n.Get("en", "Rules.SupportHint"));
    }
}
