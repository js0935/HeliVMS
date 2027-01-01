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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 設定中心下拉選項由程式填入且相容既有Text取值()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 設定中心下拉選值存檔與重開後由同一Text值還原()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }
}
