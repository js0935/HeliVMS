namespace HeliVMS.App.Tests;

/// <summary>
/// §467 設定中心可編輯下拉的建議選項：§297 的 <c>PopulateSettingsSuggestionCombos</c> 曾被清成空方法
/// （只算 <c>times</c>／<c>eventTypes</c> 卻沒填任何下拉），所有可編輯下拉點開都是空白清單。
/// 這裡釘住每個可編輯下拉都有 <c>FillAccessCombo</c> 建議選項，且 IO 規則的事件類型含 <c>io_input</c>。
/// </summary>
public sealed class SettingsComboSuggestionsContractTests
{
    private static readonly string[] EditableCombos =
    [
        "BandwidthBudgetTextBox", "SegmentSecondsTextBox", "ReserveTextBox",
        "SnapshotDaysTextBox", "AlarmRetentionDaysTextBox", "AuditRetentionDaysTextBox", "AccessRetentionDaysTextBox",
        "PlanChannelsBox", "PlanMbpsBox", "PlanDaysBox", "PlanDiskSizeBox", "PlanExistingDisksBox",
        "SharePortBox", "NotifySmtpPortBox", "NotifyMqttPortBox", "NotifySnmpPortBox",
        "NotifyQuietStartBox", "NotifyQuietEndBox",
        "RuleEventTypeBox", "RuleFrameMinutesBox", "RuleMinEventsBox",
        "IoDebounceBox", "IoAddDebounceBox", "IoPortBox", "IoPollBox", "IoDiCountBox", "IoDoCountBox",
        "IoRuleEventTypeBox", "IoRuleRetriggerBox", "IoRuleDelayBox", "IoRuleParamBox",
        "IoRuleOutputSecBox", "IoRuleResetBox",
        "AuthThresholdBox", "AuthMinutesBox", "BackupIntervalBox", "OffsiteIntervalBox", "WebPortBox", "QctekPortBox",
    ];

    [Fact]
    public void 設定中心每個可編輯下拉都有建議選項且事件類型含IO輸入()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml");
        var code = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        var body = SourceContract.BodyOf(code, "PopulateSettingsSuggestionCombos");
        Assert.False(string.IsNullOrWhiteSpace(body), "找不到 PopulateSettingsSuggestionCombos");

        foreach (var name in EditableCombos)
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
            Assert.Contains($"FillAccessCombo({name},", body);
        }

        Assert.Contains("private static void FillAccessCombo(ComboBox combo, IEnumerable<string> items)", code);
        Assert.Contains("combo.Items.Add(item);", code);
        Assert.Contains("\"io_input\"", body);
        Assert.Contains("FillAccessCombo(IoRuleEventTypeBox, eventTypes);", body);
    }
}
