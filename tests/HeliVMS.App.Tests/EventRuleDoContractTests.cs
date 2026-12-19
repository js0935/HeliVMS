using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 事件規則驅動指定 DO 的契約：位移／AI 事件命中後可脈衝一顆 DO（ON，N 秒後 OFF）。
/// </summary>
public sealed class EventRuleDoContractTests
{
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 事件規則可設定驅動指定DO()
    {
        var xaml = SourceContract.Read(RulesXaml);
        foreach (var name in new[]
                 {
                     "RulesSimpleDoLabel", "RulesSimpleDoCombo", "RulesSimpleDoSecondsBox",
                     "RulesSimpleDoSecondsUnit", "RulesSimpleDoHintText",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(RulesCode);
        Assert.Contains("IoPortRepository", code);
        Assert.Contains("IoPortKind.Do", code);
        Assert.Contains("ReloadDoPorts()", code);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Rules.SimpleDoLabel", apply);
        Assert.Contains("Rules.SimpleDoSecondsUnit", apply);
        Assert.Contains("Rules.SimpleDoHint", apply);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("doPortId", confirm);
        Assert.Contains("doSeconds", confirm);
        Assert.Contains("Rules.SimpleDoInvalid", confirm);

        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("TryParseDoAction(rule.ActionsJson)", edit);

        var main = SourceContract.Read(Main);
        Assert.Contains("EventDoPulser", main);
        Assert.Contains("_eventDoPulser?.Trigger(doPortId, actions.DoSeconds)", main);
        Assert.Contains("actions.DoPortId", main);

        foreach (var key in new[]
                 {
                     "Rules.SimpleDoLabel", "Rules.SimpleDoNone", "Rules.SimpleDoSecondsUnit",
                     "Rules.SimpleDoHint", "Rules.SimpleDoTip", "Rules.SimpleDoInvalid",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
