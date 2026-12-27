using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 回滾前差異確認與自動備份保留天數（§272）：桌面控制項、code-behind 接線與三語字串。
/// </summary>
public sealed class AccessRollbackConfirmContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 保留天數與回滾確認控制項及接線齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[] { "AccessAutoBackupKeepDaysLabel", "AccessAutoBackupKeepDaysBox" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("AccessConfigAutoBackupPolicy.IsValidKeepDays(keepDays)", code);
        Assert.Contains("AccessConfigAutoBackupPolicy.KeepDaysSettingKey", code);
        Assert.Contains("AccessAutoBackupKeepDaysBox.Text = auto.KeepDays.ToString(CultureInfo.InvariantCulture);", code);
        Assert.Contains("bool ConfirmRollbackWithDiff(string snapshotName, string json)", code);
        Assert.Contains("new AccessConfigBackupDiff(_store).Compare(_accessBackup.Export(), json, \"current\", snapshotName)", code);
        Assert.Contains("MessageBoxButton.YesNo", code);
        Assert.Contains("MessageBoxImage.Question", code);
        Assert.Contains("answer == MessageBoxResult.Yes", code);
        Assert.Contains("Settings.AccessBackupRollbackConfirm", code);
        Assert.Contains("Settings.AccessBackupRollbackNoDiff", code);
        Assert.Contains("Settings.AccessBackupRollbackCancelled", code);
    }

    [Fact]
    public void 回滾前先跳確認框取消就不會備份或匯入()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var confirmIndex = code.IndexOf("if (!ConfirmRollbackWithDiff(latest, json))", StringComparison.Ordinal);
        var saveIndex = code.IndexOf("var before = _accessBackupSnapshots.Save(_accessBackup.Export());", StringComparison.Ordinal);
        var importIndex = code.IndexOf("var report = _accessBackup.Import(json, dryRun: false, AccessConfigImportMode.Overwrite);", StringComparison.Ordinal);

        Assert.True(confirmIndex > 0);
        Assert.True(saveIndex > confirmIndex);
        Assert.True(importIndex > saveIndex);
        Assert.Contains("AccessBackupStatus.Text = Localizer.T(\"Settings.AccessBackupRollbackCancelled\");", code);
    }

    [Fact]
    public void 三語都補齊保留天數與回滾確認的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessAutoBackupKeepDays",
                     "Settings.AccessBackupRollbackConfirm",
                     "Settings.AccessBackupRollbackNoDiff",
                     "Settings.AccessBackupRollbackTitle",
                     "Settings.AccessBackupRollbackCancelled",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
