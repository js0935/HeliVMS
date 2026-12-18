using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// QCV8001 警報設定對照改版（QCV8001-BEHAVIOUR-SPEC §11）的桌面端契約：
/// 規則視窗分成事件規則／IO 連動／排程任務三個分頁，簡易表單支援多條件＋備註，
/// 清單顯示可讀摘要而不是原始 JSON，且不支援的 QCV8001 能力在介面上誠實列出。
/// </summary>
/// <remarks>
/// 桌面專案沒有 WPF 執行期測試環境，這裡掃原始碼；組裝器本身的行為由
/// <c>RuleExpressionParseTests</c>／<c>RuleEngineTests</c> 真跑過。
/// </remarks>
public sealed class RulesUiImprovementContractTests
{
    private const string Xaml = "src/HeliVMS.App/RulesWindow.xaml";
    private const string Code = "src/HeliVMS.App/RulesWindow.xaml.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 警報規則視窗改為三個分頁且保留既有控制項()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        Assert.Contains("x:Name=\"RulesTabs\"", xaml);
        Assert.Contains("x:Name=\"RulesTabEvents\"", xaml);
        Assert.Contains("x:Name=\"RulesTabIo\"", xaml);
        Assert.Contains("x:Name=\"RulesTabTasks\"", xaml);

        // 三區各自在自己的分頁裡，不再平鋪在同一張 9 列 Grid 上互相擠壓。
        var eventsTab = xaml.IndexOf("x:Name=\"RulesTabEvents\"", StringComparison.Ordinal);
        var rulesList = xaml.IndexOf("x:Name=\"RulesList\"", StringComparison.Ordinal);
        var ioTab = xaml.IndexOf("x:Name=\"RulesTabIo\"", StringComparison.Ordinal);
        var ioList = xaml.IndexOf("x:Name=\"IoRuleList\"", StringComparison.Ordinal);
        var tasksTab = xaml.IndexOf("x:Name=\"RulesTabTasks\"", StringComparison.Ordinal);
        var taskList = xaml.IndexOf("x:Name=\"TaskList\"", StringComparison.Ordinal);
        Assert.True(eventsTab > 0 && eventsTab < rulesList && rulesList < ioTab, "事件規則清單應在事件分頁內");
        Assert.True(ioTab < ioList && ioList < tasksTab, "IO 連動清單應在 IO 分頁內");
        Assert.True(tasksTab < taskList, "排程任務清單應在任務分頁內");

        // 既有控制項與編輯面板全部保留（既有契約測試與操作員肌肉記憶）。
        foreach (var name in new[]
                 {
                     "RulesEditPanel", "RulesModeCombo", "RulesSimplePanel", "RulesAdvancedPanel",
                     "RulesNameBox", "RulesList", "IoRulesEditPanel", "IoRuleList",
                     "TasksEditPanel", "TaskList", "RulesEvalText", "RulesStatusText",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        // 分頁標題與能力對照透過三語字典填入。
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("RulesTabEvents.Header = Localizer.T(\"Rules.TabEvents\")", apply);
        Assert.Contains("RulesTabIo.Header = Localizer.T(\"Rules.TabIo\")", apply);
        Assert.Contains("RulesTabTasks.Header = Localizer.T(\"Rules.TabTasks\")", apply);
        Assert.Contains("RulesSupportHintText.Text = Localizer.T(\"Rules.SupportHint\")", apply);
        Assert.Contains("x:Name=\"RulesSupportHintText\"", xaml);

        // XAML 不得出現中文（字串一律走三語字典）。
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", xaml);
    }

    [Fact]
    public void 警報規則視窗可用Esc關閉()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        // 無邊框最大化視窗（WindowStyle=None、WindowState=Maximized）必須自備出路：
        // 右上角紅 X 與 Esc 都要接線（WindowExitContractTests 也把 RulesWindow 列入表）。
        Assert.Contains("Content=\"✕\"", xaml);
        Assert.Contains("Click=\"OnCloseClicked\"", xaml);
        Assert.Contains("PreviewKeyDown=\"OnPreviewKeyDown\"", xaml);

        var body = SourceContract.BodyOf(code, "OnPreviewKeyDown");
        Assert.Contains("Key.Escape", body);
        Assert.Contains("Close()", body);
    }

    [Fact]
    public void 警報規則簡易表單支援多條件與註解()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        Assert.Contains("x:Name=\"RulesSimpleMatchModeCombo\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleAddConditionButton\"", xaml);
        Assert.Contains("Click=\"OnSimpleAddConditionClicked\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleExtraConditionsPanel\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleCommentBox\"", xaml);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("CollectSimpleConditions()", confirm);
        Assert.Contains("RuleExpressionBuilder.IsSatisfiableOnSingleEvent(conditions, mode)", confirm);
        Assert.Contains("Rules.SimpleAllSameEvent", confirm);
        Assert.Contains("RuleExpressionBuilder.BuildGroup(conditions, mode, timeStart, timeEnd, weekHours)", confirm);
        Assert.Contains("RulesSimpleCommentBox.Text", confirm);

        // 編輯既有規則時要把附加條件、模式與備註都載回表單，否則一存就把多條件規則壓成單條件。
        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("SelectMatchMode(values.Mode)", edit);
        Assert.Contains("values.Conditions.Skip(1)", edit);
        Assert.Contains("AddExtraCondition(condition)", edit);
        Assert.Contains("var (severity, tag, notify, comment) = RuleExpressionBuilder.TryParseActions(rule.ActionsJson)", edit);
        Assert.Contains("RulesSimpleCommentBox.Text = comment ?? string.Empty", edit);

        var addExtra = SourceContract.BodyOf(code, "AddExtraCondition");
        Assert.Contains("OnSimpleRemoveConditionClicked", addExtra);
        Assert.Contains("PopulateEventCombo(eventCombo)", addExtra);
        Assert.Contains("PopulateChannelCombo(channelCombo)", addExtra);
    }

    [Fact]
    public void 警報規則簡易表單支援每週排程()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        Assert.Contains("x:Name=\"RulesSimpleWeekCheck\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleWeekPanel\"", xaml);
        Assert.Contains("Checked=\"OnSimpleWeekToggled\"", xaml);
        Assert.Contains("Unchecked=\"OnSimpleWeekToggled\"", xaml);
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", xaml);

        var build = SourceContract.BodyOf(code, "BuildWeekScheduleGrid");
        Assert.Contains("RuleWeekSchedulePredicate.DayCount", build);
        Assert.Contains("RuleWeekSchedulePredicate.HoursPerDay", build);
        Assert.Contains("_weekChecks[day, hour] = cell", build);

        var read = SourceContract.BodyOf(code, "ReadWeekSchedule");
        Assert.Contains("RulesSimpleWeekCheck.IsChecked", read);
        Assert.Contains("_weekChecks[day, hour].IsChecked", read);

        var set = SourceContract.BodyOf(code, "SetWeekSchedule");
        Assert.Contains("RulesSimpleWeekCheck.IsChecked = has", set);
        Assert.Contains("_weekChecks[day, hour].IsChecked", set);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("RulesSimpleWeekCheck.Content = Localizer.T(\"Rules.SimpleWeekSchedule\")", apply);
        Assert.Contains("\"Rules.WeekDay0\"", apply);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("ReadWeekSchedule()", confirm);
        Assert.Contains("RuleExpressionBuilder.IsValidWeekSchedule(weekHours)", confirm);
        Assert.Contains("Rules.SimpleWeekEmpty", confirm);
        Assert.Contains("RuleExpressionBuilder.BuildGroup(conditions, mode, timeStart, timeEnd, weekHours)", confirm);

        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("SetWeekSchedule(values.WeekHours)", edit);
    }

    [Fact]
    public void 警報規則簡易表單支援ResetTime()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        Assert.Contains("x:Name=\"RulesSimpleResetCheck\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleResetValueBox\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleResetUnitCombo\"", xaml);
        Assert.Contains("x:Name=\"RulesSimpleResetHintText\"", xaml);
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", xaml);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("RulesSimpleResetCheck.Content = Localizer.T(\"Rules.SimpleReset\")", apply);
        Assert.Contains("\"Rules.SimpleResetUnitSeconds\"", apply);
        Assert.Contains("\"Rules.SimpleResetUnitDays\"", apply);

        var edit = SourceContract.BodyOf(code, "OnEditClicked");
        Assert.Contains("SetSimpleReset(RuleExpressionBuilder.TryParseReset(rule.ActionsJson))", edit);

        var confirm = SourceContract.BodyOf(code, "OnAddConfirmed");
        Assert.Contains("RulesSimpleResetCheck.IsChecked == true", confirm);
        Assert.Contains("RuleResetTime.IsValid(resetValue, unit)", confirm);
        Assert.Contains("Rules.SimpleResetInvalid", confirm);
        Assert.Contains("reset = new RuleResetSetting(resetValue, unit)", confirm);
        Assert.Contains("reset);", confirm);

        var set = SourceContract.BodyOf(code, "SetSimpleReset");
        Assert.Contains("RulesSimpleResetCheck.IsChecked = reset is not null", set);
        Assert.Contains("RulesSimpleResetValueBox.Text", set);
        Assert.Contains("RulesSimpleResetUnitCombo", set);
    }

    [Fact]
    public void 警報規則視窗可確認鎖存規則()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);
        var main = SourceContract.Read(Main);

        Assert.Contains("x:Name=\"RulesAckAllButton\"", xaml);
        Assert.Contains("Click=\"OnAckAllClicked\"", xaml);
        Assert.Contains("x:Name=\"RulesColAlarm\"", xaml);
        Assert.Contains("Click=\"OnAckRuleClicked\"", xaml);
        Assert.Contains("{Binding AlarmStateText}", xaml);
        Assert.Contains("{Binding AckText}", xaml);
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", xaml);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("RulesColAlarm.Header = Localizer.T(\"Rules.ColAlarm\")", apply);
        Assert.Contains("RulesAckAllButton.Content = Localizer.T(\"Rules.AckAll\")", apply);

        var refresh = SourceContract.BodyOf(code, "RefreshAlarmStates");
        Assert.Contains("_alarmCounts?.Invoke(DateTime.UtcNow)", refresh);
        Assert.Contains("ActiveCount", refresh);

        var ackRule = SourceContract.BodyOf(code, "OnAckRuleClicked");
        Assert.Contains("_acknowledgeRule?.Invoke(row.Rule.Id)", ackRule);
        Assert.Contains("Rules.AckResult", ackRule);
        Assert.Contains("RefreshAlarmStates()", ackRule);

        var ackAll = SourceContract.BodyOf(code, "OnAckAllClicked");
        Assert.Contains("_acknowledgeAll?.Invoke()", ackAll);
        Assert.Contains("Rules.AckResult", ackAll);

        Assert.Contains("alarmCounts: GetRuleAlarmCounts", main);
        Assert.Contains("acknowledgeRule: AcknowledgeRuleAlarms", main);
        Assert.Contains("acknowledgeAll: AcknowledgeAllRuleAlarms", main);
        Assert.Contains("_eventRules?.ActiveCountsByRule(nowUtc)", SourceContract.BodyOf(main, "GetRuleAlarmCounts"));
        Assert.Contains("_eventRules?.AcknowledgeRule(ruleId)", SourceContract.BodyOf(main, "AcknowledgeRuleAlarms"));
        Assert.Contains("_eventRules?.AcknowledgeAll()", SourceContract.BodyOf(main, "AcknowledgeAllRuleAlarms"));
    }

    [Fact]
    public void 警報規則事件類型涵蓋語音偵測事件()
    {
        var alert = SourceContract.Read("src/HeliVMS.App/Services/AlertText.cs");
        Assert.Contains("\"audio_burst\"", alert);
        Assert.Contains("\"audio_sustained\"", alert);
        Assert.Contains("\"audio_break\"", alert);
        Assert.Contains("EventCenter.TypeAudioBurst", alert);
        Assert.Contains("EventCenter.TypeAudioSustained", alert);
        Assert.Contains("EventCenter.TypeAudioBreak", alert);

        // 不假造 video_loss：Video Loss 以 offline 對應，能力提示要如實寫出來。
        Assert.DoesNotContain("\"video_loss\"", alert);
        var hint = I18n.ForLang("zh-Hant")["Rules.SupportHint"];
        Assert.Contains("audio_burst", hint);
        Assert.Contains("Video Loss", hint);
        Assert.Contains("offline", hint);
    }

    [Fact]
    public void 語音偵測事件的三語顯示名齊備()
    {
        string[] keys =
        [
            "EventCenter.TypeAudioBurst",
            "EventCenter.TypeAudioSustained",
            "EventCenter.TypeAudioBreak",
        ];

        foreach (var lang in I18n.Languages)
        {
            var table = I18n.ForLang(lang);
            foreach (var key in keys)
            {
                Assert.True(table.ContainsKey(key), $"{lang} 缺 {key}");
                Assert.False(string.IsNullOrWhiteSpace(table[key]), $"{lang} 的 {key} 是空白");
            }
        }

        var catalogue = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in keys)
        {
            var token = "[\"" + key + "\"]";
            var count = 0;
            var i = 0;
            while ((i = catalogue.IndexOf(token, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += token.Length;
            }

            Assert.Equal(3, count);
        }
    }

    [Fact]
    public void 規則清單以可讀摘要顯示條件與動作()
    {
        var code = SourceContract.Read(Code);

        // 清單欄位走共用摘要器：不再把原始 JSON 截斷後直接塞進欄位。
        Assert.Contains("RuleExpressionBuilder.DescribeExpression(Rule.ExpressionJson)", code);
        Assert.Contains("RuleExpressionBuilder.DescribeActions(Rule.ActionsJson)", code);
        Assert.DoesNotContain("Shorten(Rule.ExpressionJson", code);

        // 通知詳情前綴與 Eval 顯示共用 BuildDetailPrefix，備註才會真的出現在通知裡。
        var apply = SourceContract.BodyOf(SourceContract.Read(Main), "ApplyEventRules");
        Assert.Contains("RuleExpressionBuilder.BuildDetailPrefix(actions)", apply);
        Assert.Contains("BuildDetailPrefix(hit.Actions)", code);
    }

    [Fact]
    public void 警報規則改進的三語字串齊備()
    {
        string[] keys =
        [
            "Rules.TabEvents",
            "Rules.TabIo",
            "Rules.TabTasks",
            "Rules.SimpleMatchMode",
            "Rules.SimpleMatchAll",
            "Rules.SimpleMatchAny",
            "Rules.SimpleAddCondition",
            "Rules.SimpleRemoveCondition",
            "Rules.SimpleAllSameEvent",
            "Rules.SimpleComment",
            "Rules.SimpleCommentTip",
            "Rules.SimpleSeverityHint",
            "Rules.SimpleWeekSchedule",
            "Rules.SimpleWeekHint",
            "Rules.SimpleWeekEmpty",
            "Rules.WeekDay0",
            "Rules.WeekDay1",
            "Rules.WeekDay2",
            "Rules.WeekDay3",
            "Rules.WeekDay4",
            "Rules.WeekDay5",
            "Rules.WeekDay6",
            "Rules.SimpleReset",
            "Rules.SimpleResetTip",
            "Rules.SimpleResetHint",
            "Rules.SimpleResetUnitSeconds",
            "Rules.SimpleResetUnitMinutes",
            "Rules.SimpleResetUnitHours",
            "Rules.SimpleResetUnitDays",
            "Rules.SimpleResetInvalid",
            "Rules.ColAlarm",
            "Rules.AlarmLatchedCount",
            "Rules.Ack",
            "Rules.AckAll",
            "Rules.AckAllTip",
            "Rules.AckResult",
            "Rules.SupportHint",
        ];

        // 不靠 I18n.Get 的繁中 fallback：那會讓「英文缺鍵」看起來有翻譯。
        foreach (var lang in I18n.Languages)
        {
            var table = I18n.ForLang(lang);
            foreach (var key in keys)
            {
                Assert.True(table.ContainsKey(key), $"{lang} 缺 {key}");
                Assert.False(string.IsNullOrWhiteSpace(table[key]), $"{lang} 的 {key} 是空白");
            }
        }

        var catalogue = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in keys)
        {
            var token = "[\"" + key + "\"]";
            var count = 0;
            var i = 0;
            while ((i = catalogue.IndexOf(token, i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += token.Length;
            }

            Assert.Equal(3, count);
        }
    }
}
