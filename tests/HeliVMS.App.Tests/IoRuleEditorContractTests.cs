using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §17 設定中心 IO 第 4 子頁編輯器契約：有序多動作、觸發語意（edge／level）、SOP 動作群組。
/// </summary>
/// <remarks>
/// 編輯器若只寫回舊的單動作欄位，規則清單看起來設定完成、引擎也觸發了，
/// 但第二個動作之後與延遲、PTZ、通知、SOP 都不存在——這一頁是操作員唯一能設定它們的地方。
/// </remarks>
public sealed class IoRuleEditorContractTests
{
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void IO規則編輯器支援有序多動作與觸發語意()
    {
        var xaml = SourceContract.Read(SettingsXaml);

        foreach (var name in new[]
                 {
                     "IoRuleTriggerModeCombo", "IoRuleTriggerEdgeItem", "IoRuleTriggerLevelItem",
                     "IoRuleDelayBox", "IoRuleParamBox", "IoRuleSopCombo",
                     "IoRuleActionsList", "IoRuleActionAddButton", "IoRuleActionUpdateButton",
                     "IoRuleActionRemoveButton", "IoRuleActionUpButton", "IoRuleActionDownButton",
                     "IoRuleActionAlarmItem", "IoRuleActionDoItem", "IoRuleActionRouteAlarmItem",
                     "IoRuleActionBringToWallItem", "IoRuleActionSnapshotItem", "IoRuleActionSoundItem",
                     "IoRuleActionMapFocusItem", "IoRuleActionResetLayoutItem", "IoRuleActionPtzPresetItem",
                     "IoRuleActionNotifyItem", "IoRuleActionSopItem", "IoRuleActionAcknowledgeAlarmsItem",
                     "IoRuleActionAccessEmergencyItem",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("IoTriggerMode.Level", code);
        Assert.Contains("new IoRuleActionRecord(", code);
        Assert.Contains("_ioRules.Add(input.Value, actions, triggerMode, retrigger, enabled)", code);
        Assert.Contains("_ioRules.Update(editingIoRuleId, input.Value, actions, triggerMode, retrigger, enabled)", code);

        var confirm = SourceContract.BodyOf(code, "OnIoRuleConfirmed");
        Assert.Contains("_editingIoRuleActions", confirm);
        Assert.Contains("TryBuildIoRuleActionFromForm", confirm);
        Assert.Contains("ReloadIoRuleEngines()", confirm);

        var edit = SourceContract.BodyOf(code, "OnIoRuleEditClicked");
        Assert.Contains("rule.Actions", edit);
        Assert.Contains("LoadIoRuleActionIntoForm", edit);

        var build = SourceContract.BodyOf(code, "TryBuildIoRuleActionFromForm");
        foreach (var kind in new[]
                 {
                     "IoActionKind.Alarm", "IoActionKind.ToggleDo", "IoActionKind.RouteAlarm",
                     "IoActionKind.BringToWall", "IoActionKind.Snapshot", "IoActionKind.Sound",
                     "IoActionKind.MapFocus", "IoActionKind.ResetLayout", "IoActionKind.PtzPreset",
                     "IoActionKind.Notify", "IoActionKind.Sop", "IoActionKind.AcknowledgeAlarms",
                     "IoActionKind.AccessEmergency",
                 })
        {
            Assert.Contains(kind, build);
        }
    }

    [Fact]
    public void IO規則編輯器管理SOP動作群組()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        foreach (var name in new[]
                 {
                     "IoSopSectionText", "IoSopNameBox", "IoSopGroupList", "IoSopStepsList",
                     "IoSopAddButton", "IoSopDeleteButton", "IoSopStepAddButton", "IoSopStepRemoveButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("new IoSopRepository(store)", code);

        var add = SourceContract.BodyOf(code, "OnIoSopAddClicked");
        Assert.Contains("_ioSops.Add(name, null, [action!])", add);

        var stepAdd = SourceContract.BodyOf(code, "OnIoSopStepAddClicked");
        Assert.Contains("_ioSops.Get(id)", stepAdd);
        Assert.Contains("_ioSops.Update(id, group.Name, group.Comment, steps)", stepAdd);

        var stepRemove = SourceContract.BodyOf(code, "OnIoSopStepRemoveClicked");
        Assert.Contains("_ioSops.Update(id, group.Name, group.Comment, steps)", stepRemove);

        // SOP 是可重用動作群組，不是腳本語言：編輯器不提供條件／迴圈／變數欄位。
        foreach (var forbidden in new[] { "IoScript", "IoCondition", "IoLoop", "IoVariable" })
        {
            Assert.DoesNotContain(forbidden, xaml);
        }
    }

    [Fact]
    public void 事件求值器的饋入與確認共用同一把鎖()
    {
        var source = SourceContract.Read("src/HeliVMS.Alarms/RuleEngine.cs");
        foreach (var method in new[]
                 {
                     "Feed", "AcknowledgeAll", "AcknowledgeRule", "Acknowledge",
                     "Reset", "ActiveCountsByRule", "IsLatched",
                 })
        {
            var body = SourceContract.BodyOf(source, method);
            Assert.Contains("lock (_gate)", body);
        }
    }

    [Fact]
    public void 能力提示不把已支援的排程與ResetTime列為未支援()
    {
        foreach (var lang in I18n.Languages)
        {
            var hint = I18n.Get(lang, "Rules.SupportHint");
            Assert.DoesNotContain("每條事件規則獨立", hint);
            Assert.DoesNotContain("每条事件规则独立", hint);
            Assert.DoesNotContain("per-event-rule independent", hint);
            Assert.Contains("7x24", hint);
        }

        var doc = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        Assert.DoesNotContain("每條事件規則獨立的 7×24", doc);
        Assert.Contains("每條規則的 7×24 每週排程", doc);
    }

    [Fact]
    public void IO規則編輯器依動作種類隱藏無關欄位()
    {
        var code = SourceContract.Read(SettingsCode);
        var visibility = SourceContract.BodyOf(code, "UpdateIoRuleActionFieldVisibility");
        Assert.Contains("var showOutputSec = kind == IoActionKind.ToggleDo", visibility);
        Assert.Contains("IoRuleOutputSecBox.Visibility = showOutputSec ? Visibility.Visible : Visibility.Collapsed", visibility);
        Assert.Contains("var showReset = kind is IoActionKind.ResetLayout or IoActionKind.Alarm or IoActionKind.ToggleDo", visibility);
        Assert.Contains("var legacyLink = kind is IoActionKind.Alarm or IoActionKind.ToggleDo", visibility);
        Assert.Contains("IoRuleFullscreenBox.Visibility", visibility);
        Assert.Contains("IoRuleSoundBrowseButton.Visibility = showSound ? Visibility.Visible : Visibility.Collapsed", visibility);
        Assert.Contains("IoRuleLinkSectionText.Visibility = showLink || showSound ? Visibility.Visible : Visibility.Collapsed", visibility);
    }

    [Fact]
    public void IO規則能力提示三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            var hint = I18n.Get(lang, "Rules.SupportHint");
            Assert.NotEqual("Rules.SupportHint", hint);
            Assert.Contains("edge", hint, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("level", hint, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("SOP", hint);
            Assert.Contains("PTZ", hint);
            Assert.Contains("RouteAlarm", hint);
        }
    }
}
