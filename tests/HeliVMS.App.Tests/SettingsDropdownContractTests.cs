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
        "AccessAutoBackupDailyBox", "AccessSegmentStartBox", "AccessSegmentEndBox", "IoAddIndexBox", "AccessAutoClassCodeBox",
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

    [Fact]
    public void 設定中心下拉選值存檔與重開後由同一Text值還原()
    {
        var code = SourceContract.Read(Code);
        var pairs = new (string Load, string Save)[]
        {
            ("SharePortBox.Text = _settings.Get(ShareHost.PortKey)", "int.TryParse(SharePortBox.Text, out var port)"),
            ("WebPortBox.Text = _settings.Get(WebHost.PortKey)", "int.TryParse(WebPortBox.Text, out var port)"),
            ("QctekPortBox.Text = _settings.Get(QctekCompatHost.PortKey)", "int.TryParse(QctekPortBox.Text, out var port)"),
            ("NotifySmtpPortBox.Text = cfg.SmtpPort.ToString(CultureInfo.InvariantCulture);", "int.TryParse(NotifySmtpPortBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)"),
            ("NotifyQuietStartBox.Text = cfg.QuietStart ?? string.Empty;", "_settings.Set(NotificationSettings.QuietStartKey, NotifyQuietStartBox.Text.Trim());"),
            ("AuthThresholdBox.Text = auth.LockoutThreshold.ToString(CultureInfo.InvariantCulture);", "int.TryParse(AuthThresholdBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold)"),
            ("AuthMinutesBox.Text = auth.LockoutMinutes.ToString(CultureInfo.InvariantCulture);", "int.TryParse(AuthMinutesBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)"),
            ("BackupIntervalBox.Text = interval > 0 ? interval.ToString(CultureInfo.InvariantCulture) : \"24\";", "double.TryParse(BackupIntervalBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval)"),
            ("OffsiteIntervalBox.Text = interval > 0 ? interval.ToString(CultureInfo.InvariantCulture) : DefaultOffsiteIntervalMinutes.ToString(CultureInfo.InvariantCulture);", "int.TryParse(OffsiteIntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval)"),
            ("AccessHeartbeatMissedBox.Text = AccessHeartbeatPolicy.ReadMissedThreshold(_store)", "int.TryParse(AccessHeartbeatMissedBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var missed)"),
            ("AccessAutoBackupDailyBox.Text = auto.DailyTime;", "AccessAutoBackupDailyBox.Text.Trim()"),
            ("AccessAutoClassCodeBox.Text = item.ClassCode;", "AccessAutoClassCodeBox.Text,"),
            ("IoDebounceBox.Text = row.DebounceMs.ToString(CultureInfo.InvariantCulture);", "int.TryParse(IoDebounceBox.Text, out var debounce)"),
            ("IoPortBox.Text = profile.DefaultPort.ToString(CultureInfo.InvariantCulture);", "int.TryParse(IoPortBox.Text, out var port)"),
            ("IoRuleRetriggerBox.Text = rule.RetriggerSec.ToString(culture);", "int.TryParse(IoRuleRetriggerBox.Text.Trim(), out var retrigger)"),
            ("SnapshotDaysTextBox.Text = SnapDaysFromStore().ToString(CultureInfo.InvariantCulture);", "int.TryParse(SnapshotDaysTextBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)"),
            ("BandwidthBudgetTextBox.Text = (bps / 1_000_000d).ToString(\"0.#\", CultureInfo.InvariantCulture);", "double.TryParse(BandwidthBudgetTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mbps)"),
            ("SegmentSecondsTextBox.Text = RecordingSegmentPolicy.Read(_store)", "RecordingSegmentPolicy.TryParse(SegmentSecondsTextBox.Text, out var seconds)"),
            ("ReserveTextBox.Text = reserveGb.ToString(\"0.#\", CultureInfo.InvariantCulture);", "double.TryParse(ReserveTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var gb)"),
        };
        foreach (var (load, save) in pairs)
        {
            Assert.Contains(load, code);
            Assert.Contains(save, code);
        }
        Assert.Contains("private void ApplyMetadataRetentionDays(ComboBox box", code);
        Assert.Contains("AlarmRetentionDaysTextBox.Text = MetadataRetentionDaysFromStore(AlarmRetentionDaysKey)", code);
        Assert.Contains("ApplyMetadataRetentionDays(AlarmRetentionDaysTextBox, AlarmRetentionDaysKey", code);
    }
}
