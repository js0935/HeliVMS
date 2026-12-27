using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 門禁設定自動備份排程（§269）：桌面控制項與事件、主視窗監看接線、三語字串齊備。
/// </summary>
public sealed class AccessAutoBackupContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 自動備份控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessAutoBackupHeading", "AccessAutoBackupHint", "AccessAutoBackupEnabledCheck",
                     "AccessAutoBackupIntervalLabel", "AccessAutoBackupIntervalBox",
                     "AccessAutoBackupDailyLabel", "AccessAutoBackupDailyBox",
                     "AccessAutoBackupKeepLabel", "AccessAutoBackupKeepBox",
                     "AccessAutoBackupSaveButton", "AccessAutoBackupRunButton", "AccessAutoBackupStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessAutoBackupSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAutoBackupRunClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("AccessConfigAutoBackupPolicy.ReadSettings(_settings)", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.IsValidIntervalHours(hours)", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.IsValidKeepCount(keep)", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.IsValidDailyTime(", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.NormalizeDailyTime(", code);
        Assert.Contains("new HeliVMS.Alarms.AccessConfigAutoBackupMonitor(_store, _accessBackupSnapshots.Directory)", code);
        Assert.Contains("monitor.RunNow()", code);
        Assert.Contains("ReloadAccessAutoBackup();", code);
        Assert.Contains("Settings.AccessAutoBackupSaved", code);
        Assert.Contains("Settings.AccessAutoBackupRan", code);
        Assert.Contains("Settings.AccessAutoBackupInvalid", code);
    }

    [Fact]
    public void 主視窗啟動自動備份監看並在關窗時釋放()
    {
        var source = Read("src", "HeliVMS.App", "MainWindow.xaml.cs");
        Assert.Contains("private AccessConfigAutoBackupMonitor? _accessConfigAutoBackup;", source);
        Assert.Contains("_accessConfigAutoBackup = new AccessConfigAutoBackupMonitor(", source);
        Assert.Contains("Path.Combine(_dataRoot, \"backup\", \"snapshots\")", source);
        Assert.Contains("_accessConfigAutoBackup.Start();", source);
        Assert.Contains("var configAutoBackup = _accessConfigAutoBackup;", source);
        Assert.Contains("_accessConfigAutoBackup = null;", source);
        Assert.Contains("RunShutdownStep(\"關閉自動備份門禁設定\", () => DisposeSync(configAutoBackup), QuickStepTimeout);", source);
    }

    [Fact]
    public void 三語都補齊自動備份排程的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessAutoBackupHeading",
                     "Settings.AccessAutoBackupHint",
                     "Settings.AccessAutoBackupEnabled",
                     "Settings.AccessAutoBackupInterval",
                     "Settings.AccessAutoBackupDaily",
                     "Settings.AccessAutoBackupKeep",
                     "Settings.AccessAutoBackupSave",
                     "Settings.AccessAutoBackupRun",
                     "Settings.AccessAutoBackupSaved",
                     "Settings.AccessAutoBackupRan",
                     "Settings.AccessAutoBackupLastRun",
                     "Settings.AccessAutoBackupNever",
                     "Settings.AccessAutoBackupInvalid",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
