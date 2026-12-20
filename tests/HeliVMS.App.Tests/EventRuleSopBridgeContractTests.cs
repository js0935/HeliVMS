using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §21 事件→IO 橋接的契約：事件規則表單可選動作群組、動作 JSON 帶 sop、
/// 命中時由主視窗經 <c>IoMonitorHost.RunSopGroupAsync</c> 交給執行器展開群組步驟。
/// </summary>
public sealed class EventRuleSopBridgeContractTests
{
    private const string RulesXaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string RulesCode = "src/HeliVMS.App/RulesWindow.xaml.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string MonitorHost = "src/HeliVMS.App/Services/IoMonitorHost.cs";
    private const string RuleHost = "src/HeliVMS.Alarms/IoRuleHost.cs";

    [Fact]
    public void 事件規則表單可選動作群組()
    {
        var xaml = SourceContract.Read(RulesXaml);
        foreach (var name in new[] { "RulesSimpleSopLabel", "RulesSimpleSopCombo", "RulesSimpleSopHintText" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(RulesCode);
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Rules.SimpleSopLabel", apply);
        Assert.Contains("Rules.SimpleSopTip", apply);
        Assert.Contains("Rules.SimpleSopHint", apply);

        var reload = SourceContract.BodyOf(code, "ReloadSopGroups");
        Assert.Contains("Rules.SimpleSopNone", reload);
        Assert.Contains("_sopRepo.List()", reload);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("RulesSimpleSopCombo.SelectedItem", confirm);
        Assert.Contains("WithSopGroup(actions, sopGroupId)", confirm);

        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("TryParseSopGroup(rule.ActionsJson)", edit);

        Assert.Contains("SelectComboByTag(RulesSimpleSopCombo, null);", code);
    }

    [Fact]
    public void 事件規則命中時執行所選動作群組()
    {
        var main = SourceContract.Read(Main);
        var apply = SourceContract.BodyOf(main, "ApplyEventRules");
        Assert.Contains("if (actions.SopGroupId is long sopGroupId)", apply);
        Assert.Contains("RunEventRuleSopAsync(match.RuleId, record.ChannelId, record.EventType, sopGroupId)", apply);

        var run = SourceContract.BodyOf(main, "RunEventRuleSopAsync");
        Assert.Contains("host.RunSopGroupAsync(groupId, ruleId, channelId, eventType)", run);

        var monitor = SourceContract.Read(MonitorHost);
        Assert.Contains("public Task RunSopGroupAsync(", monitor);
        Assert.Contains("_ruleHost.ExecuteSopGroupAsync(", monitor);

        var host = SourceContract.Read(RuleHost);
        var execute = SourceContract.BodyOf(host, "ExecuteSopGroupAsync");
        Assert.Contains("IoActionKind.Sop", execute);
        Assert.Contains("SopGroupId: groupId", execute);
        Assert.Contains("_executor.ExecuteAsync([action]", execute);
    }

    [Fact]
    public void 事件規則的動作群組不會重疊執行()
    {
        var main = SourceContract.Read(Main);
        Assert.Contains("private readonly SopGroupRunGuard _eventSopRuns = new();", main);

        var run = SourceContract.BodyOf(main, "RunEventRuleSopAsync");
        Assert.Contains("_eventSopRuns.TryEnter(ruleId)", run);
        Assert.Contains("_eventSopRuns.Exit(ruleId)", run);

        var guard = SourceContract.Read("src/HeliVMS.Alarms/SopGroupRunGuard.cs");
        Assert.Contains("public bool TryEnter(long ruleId)", guard);
        Assert.Contains("public void Exit(long ruleId)", guard);
        Assert.Contains("lock (_gate)", guard);
    }

    [Fact]
    public void 動作群組清單在重新整理時重載()
    {
        var code = SourceContract.Read(RulesCode);
        var reload = SourceContract.BodyOf(code, "ReloadIoChoices");
        Assert.Contains("ReloadDoPorts();", reload);
        Assert.Contains("ReloadSopGroups();", reload);

        var loaded = SourceContract.BodyOf(code, "OnLoaded");
        Assert.Contains("ReloadIoChoices();", loaded);

        var refresh = SourceContract.BodyOf(code, "OnRefreshClicked");
        Assert.Contains("ReloadIoChoices();", refresh);
    }

    [Fact]
    public void 動作群組三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Rules.SimpleSopLabel", "Rules.SimpleSopNone",
                     "Rules.SimpleSopHint", "Rules.SimpleSopTip",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }

        Assert.Contains("事件規則執行動作群組", I18n.Get("zh-Hant", "Rules.SupportHint"));
        Assert.Contains("事件规则执行动作群组", I18n.Get("zh-Hans", "Rules.SupportHint"));
        Assert.Contains("event-to-IO bridge", I18n.Get("en", "Rules.SupportHint"));
    }
}
