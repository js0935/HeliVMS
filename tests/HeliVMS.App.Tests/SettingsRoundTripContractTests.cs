namespace HeliVMS.App.Tests;

/// <summary>
/// 設定中心其餘持久化表單（§299）：通知／規則／分享／備份／異地／儲存／認證，
/// 載入與儲存必須讀寫同一個控制項與設定鍵，避免只改 UI 而 round-trip 失效。
/// </summary>
public sealed class SettingsRoundTripContractTests
{
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static string Body(string method) => SourceContract.BodyOf(SourceContract.Read(Code), method);

    [Fact]
    public void 桌面通知規則分享備份設定存讀同一控制項()
    {
        var reloadNotify = Body("ReloadNotify");
        Assert.Contains("NotifySmtpPortBox.Text = cfg.SmtpPort.ToString(CultureInfo.InvariantCulture);", reloadNotify);
        Assert.Contains("NotifyQuietStartBox.Text = cfg.QuietStart ?? string.Empty;", reloadNotify);
        var applyNotify = Body("OnApplyNotifyClicked");
        Assert.Contains("_settings.Set(NotificationSettings.SmtpPortKey, port.ToString(CultureInfo.InvariantCulture));", applyNotify);
        Assert.Contains("_settings.Set(NotificationSettings.QuietStartKey, NotifyQuietStartBox.Text.Trim());", applyNotify);

        var addRule = Body("OnAddRuleClicked");
        Assert.Contains("RuleNameBox.Text.Trim()", addRule);
        Assert.Contains("EventTypeKeyOf(RuleEventTypeBox.Text)", addRule);
        Assert.Contains("RuleFrameMinutesBox.Text.Trim()", addRule);
        Assert.Contains("RuleMinEventsBox.Text.Trim()", addRule);
        Assert.Contains("_rules.Add(", addRule);
        var reloadRules = Body("ReloadRules");
        Assert.Contains("_rules.ListAll()", reloadRules);
        Assert.Contains("r.Name", reloadRules);

        var reloadShare = Body("ReloadShare");
        Assert.Contains("SharePortBox.Text = _settings.Get(ShareHost.PortKey)", reloadShare);
        var applyShare = Body("OnApplyShareClicked");
        Assert.Contains("int.TryParse(SharePortBox.Text, out var port)", applyShare);
        Assert.Contains("_settings.Set(ShareHost.PortKey, port.ToString(CultureInfo.InvariantCulture));", applyShare);

        var reloadBackup = Body("ReloadBackup");
        Assert.Contains("BackupTargetBox.Text = target;", reloadBackup);
        Assert.Contains("BackupIntervalBox.Text = interval > 0 ? interval.ToString(CultureInfo.InvariantCulture) : \"24\";", reloadBackup);
        var saveBackup = Body("SaveBackupSettings");
        Assert.Contains("_settings.Set(\"backup.target\", BackupTargetBox.Text.Trim());", saveBackup);
        Assert.Contains("double.TryParse(BackupIntervalBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval)", saveBackup);

        var reloadOffsite = Body("ReloadOffsite");
        Assert.Contains("OffsiteSourceBox.Text = source;", reloadOffsite);
        Assert.Contains("OffsiteIntervalBox.Text = interval > 0 ? interval.ToString(CultureInfo.InvariantCulture)", reloadOffsite);
        var saveOffsite = Body("SaveOffsiteSettings");
        Assert.Contains("int.TryParse(OffsiteIntervalBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval)", saveOffsite);
        Assert.Contains("_settings.Set(OffsiteSourceKey, source);", saveOffsite);
        Assert.Contains("_settings.Set(OffsiteDestKey, dest);", saveOffsite);
    }

    [Fact]
    public void 桌面儲存與認證與中繼資料設定存讀同一控制項()
    {
        var reloadReserve = Body("ReloadReserve");
        Assert.Contains("ReserveTextBox.Text = reserveGb.ToString(\"0.#\", CultureInfo.InvariantCulture);", reloadReserve);
        var applyReserve = Body("OnApplyReserveClicked");
        Assert.Contains("double.TryParse(ReserveTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var gb)", applyReserve);
        Assert.Contains("_settings.Set(ReserveGbSettingKey,", applyReserve);

        var reloadBandwidth = Body("ReloadBandwidthBudget");
        Assert.Contains("BandwidthBudgetTextBox.Text = (bps / 1_000_000d).ToString(\"0.#\", CultureInfo.InvariantCulture);", reloadBandwidth);
        var applyBandwidth = Body("OnApplyBandwidthBudgetClicked");
        Assert.Contains("double.TryParse(BandwidthBudgetTextBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var mbps)", applyBandwidth);
        Assert.Contains("_settings.Set(RecordingQualityCoordinator.BudgetSettingKey,", applyBandwidth);

        var reloadSegment = Body("ReloadSegmentSeconds");
        Assert.Contains("SegmentSecondsTextBox.Text = RecordingSegmentPolicy.Read(_store)", reloadSegment);
        var applySegment = Body("OnApplySegmentSecondsClicked");
        Assert.Contains("RecordingSegmentPolicy.TryParse(SegmentSecondsTextBox.Text, out var seconds)", applySegment);
        Assert.Contains("_settings.Set(RecordingSegmentPolicy.SettingKey,", applySegment);

        var reloadSnapshot = Body("ReloadSnapshotDays");
        Assert.Contains("SnapshotDaysTextBox.Text = SnapDaysFromStore().ToString(CultureInfo.InvariantCulture);", reloadSnapshot);
        var applySnapshot = Body("OnApplySnapshotDaysClicked");
        Assert.Contains("int.TryParse(SnapshotDaysTextBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)", applySnapshot);
        Assert.Contains("_settings.Set(SnapshotDaysKey,", applySnapshot);

        var reloadAlarm = Body("ReloadAlarmRetentionDays");
        Assert.Contains("AlarmRetentionDaysTextBox.Text = MetadataRetentionDaysFromStore(AlarmRetentionDaysKey)", reloadAlarm);
        var applyAlarm = Body("OnApplyAlarmRetentionDaysClicked");
        Assert.Contains("ApplyMetadataRetentionDays(AlarmRetentionDaysTextBox, AlarmRetentionDaysKey,", applyAlarm);

        var reloadAuth = Body("ReloadAuthPolicy");
        Assert.Contains("AuthThresholdBox.Text = auth.LockoutThreshold.ToString(CultureInfo.InvariantCulture);", reloadAuth);
        Assert.Contains("AuthMinutesBox.Text = auth.LockoutMinutes.ToString(CultureInfo.InvariantCulture);", reloadAuth);
        var applyAuth = Body("OnAuthApplyClicked");
        Assert.Contains("int.TryParse(AuthThresholdBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var threshold)", applyAuth);
        Assert.Contains("int.TryParse(AuthMinutesBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)", applyAuth);
        Assert.Contains("_settings.Set(\"auth.lockout.threshold\", threshold.ToString(CultureInfo.InvariantCulture));", applyAuth);
        Assert.Contains("_settings.Set(\"auth.lockout.minutes\", minutes.ToString(CultureInfo.InvariantCulture));", applyAuth);
    }
}
