using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 設定中心全部欄位的可枚舉輸入改可編輯下拉（§297）：控制項型別、自訂輸入保留、選項來源與一般設定分頁。
/// </summary>
public sealed class SettingsDropdownContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Controls =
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
        "AccessHeartbeatMissedBox", "AccessBatchExtendDaysBox", "AccessSegmentDaysBox", "AccessSwitchCardTimeBox",
        "AccessAutoClassStartBox", "AccessAutoClassEndBox",
        "AuthThresholdBox", "AuthMinutesBox", "BackupIntervalBox", "OffsiteIntervalBox", "WebPortBox", "QctekPortBox",
    ];

    [Fact]
    public void 設定中心可枚舉欄位改成可編輯下拉且保留自訂輸入()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in Controls)
        {
            Assert.Matches(
                new Regex($"<ComboBox\\b[^>]*x:Name=\"{name}\"[^>]*IsEditable=\"True\"", RegexOptions.Singleline),
                xaml);
            Assert.DoesNotMatch(
                new Regex($"<TextBox\\b[^>]*x:Name=\"{name}\"", RegexOptions.Singleline),
                xaml);
        }
    }

    [Fact]
    public void 設定中心下拉選項由程式填入且相容既有Text取值()
    {
        var code = SourceContract.Read(Code);
        var populate = SourceContract.BodyOf(code, "PopulateSettingsSuggestionCombos");
        Assert.False(string.IsNullOrEmpty(populate));
        foreach (var name in Controls)
        {
            Assert.Contains($"{name},", populate);
        }
        Assert.Contains("PopulateSettingsSuggestionCombos();", code);
        Assert.Contains("FillAccessCombo(RuleEventTypeBox, eventTypes);", populate);
        Assert.Contains("FillAccessCombo(NotifyQuietStartBox, times);", populate);
        Assert.Contains("FillAccessCombo(AccessSwitchCardTimeBox, times);", populate);
        Assert.Contains("var current = combo.Text;", code);
        Assert.DoesNotContain("RuleEventTypeBox.Clear();", code);
        Assert.Contains("RuleEventTypeBox.Text = string.Empty;", code);
    }
}
