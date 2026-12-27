using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的備份匯入衝突策略與自動快照回滾（§268）。
/// </summary>
public sealed class AccessBackupModesContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 衝突策略下拉與回滾按鈕齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessBackupModeLabel", "AccessBackupModeCombo",
                     "AccessBackupModeOverwriteItem", "AccessBackupModeSkipItem", "AccessBackupModeAddOnlyItem",
                     "AccessBackupRollbackButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        foreach (var tag in new[] { "overwrite", "skip", "addonly" })
        {
            Assert.Contains($"Tag=\"{tag}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessBackupRollbackClicked\"", xaml);
    }

    [Fact]
    public void 匯入會依策略呼叫並在匯入前存快照且可回滾()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("_accessBackupSnapshots = new AccessConfigSnapshotStore(", code);
        Assert.Contains("AccessConfigImportModes.TryParse(ComboTag(AccessBackupModeCombo)", code);
        Assert.Contains("_accessBackupSnapshots.Save(_accessBackup.Export())", code);
        Assert.Contains("_accessBackup.Import(json, dryRun, mode)", code);
        Assert.Contains("void OnAccessBackupRollbackClicked(", code);
        Assert.Contains("_accessBackupSnapshots.Latest()", code);
        Assert.Contains("_accessBackupSnapshots.Read(latest)", code);
        Assert.Contains("AccessConfigImportMode.Overwrite", code);
        Assert.Contains("\"access.config.rollback\"", code);
        Assert.Contains("Settings.AccessBackupRolledBack", code);
        Assert.Contains("Settings.AccessBackupRollbackNone", code);
    }

    [Fact]
    public void 三語都補齊衝突策略與回滾的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessBackupMode",
                     "Settings.AccessBackupModeOverwrite",
                     "Settings.AccessBackupModeSkip",
                     "Settings.AccessBackupModeAddOnly",
                     "Settings.AccessBackupRollback",
                     "Settings.AccessBackupRollbackNone",
                     "Settings.AccessBackupRolledBack",
                     "Settings.AccessBackupInvalidMode",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
