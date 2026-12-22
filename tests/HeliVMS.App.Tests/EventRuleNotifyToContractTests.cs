using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §43 事件規則覆寫通知收件者的接線契約：規則命中後把 notifyTo 掛在事件上（通知平面據此改收件者）；
/// 規則視窗簡易表單有欄位、編輯回填、新增帶入、儲存後清空。
/// </summary>
public sealed class EventRuleNotifyToContractTests
{
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";

    [Fact]
    public void 事件規則命中後把收件者覆寫掛在事件上()
    {
        var apply = SourceContract.BodyOf(SourceContract.Read(Main), "ApplyEventRules");
        Assert.Contains("NotifyTo = RuleExpressionBuilder.NormalizeNotifyTo(actions.NotifyTo),", apply);
    }

    [Fact]
    public void 規則表單可填通知收件者並回填與清空()
    {
        var xaml = SourceContract.Read(RulesXaml);
        foreach (var name in new[] { "RulesSimpleNotifyToLabel", "RulesSimpleNotifyToBox", "RulesSimpleNotifyToHintText" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(RulesCode);
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Rules.SimpleNotifyToLabel", apply);
        Assert.Contains("Rules.SimpleNotifyToHint", apply);

        Assert.Contains("RulesSimpleNotifyToBox.Text = RuleExpressionBuilder.TryParseNotifyTo(rule.ActionsJson) ?? string.Empty;", code);
        Assert.Contains("actions = RuleExpressionBuilder.WithNotifyTo(actions, RulesSimpleNotifyToBox.Text);", code);
        Assert.Contains("RulesSimpleNotifyToBox.Clear();", code);
    }

    [Fact]
    public void 通知收件者覆寫三語字串齊備()
    {
        foreach (var key in new[] { "Rules.SimpleNotifyToLabel", "Rules.SimpleNotifyToTip", "Rules.SimpleNotifyToHint" })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
