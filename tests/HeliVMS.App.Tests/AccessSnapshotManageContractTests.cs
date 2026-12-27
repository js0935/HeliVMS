using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 快照管理面板（§273）：桌面控制項、清單刷新與刪除接線、三語字串。
/// </summary>
public sealed class AccessSnapshotManageContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 快照管理控制項與刪除事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessSnapshotUsageText", "AccessSnapshotList", "AccessSnapshotDeleteButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessSnapshotDeleteClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private sealed record AccessSnapshotRow(string Name, string Display)", code);
        Assert.Contains("void ReloadAccessSnapshots()", code);
        Assert.Contains("_accessBackupSnapshots.ListDetailed()", code);
        Assert.Contains("AccessConfigSnapshotStore.MaxTotalBytes", code);
        Assert.Contains("Settings.AccessSnapshotUsageOver", code);
        Assert.Contains("Settings.AccessSnapshotRow", code);
        Assert.Contains("void OnAccessSnapshotDeleteClicked(", code);
        Assert.Contains("_accessBackupSnapshots.Delete(row.Name)", code);
        Assert.Contains("\"access.config.snapshot_delete\"", code);
        Assert.Contains("Settings.AccessSnapshotDeleteNone", code);
        Assert.Contains("Settings.AccessSnapshotDeleted", code);
        Assert.Contains("AccessSnapshotDeleteButton.Content = Localizer.T(\"Settings.AccessSnapshotDelete\");", code);
    }

    [Fact]
    public void 重新載入快照時會先刷新快照清單()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var reloadStart = code.IndexOf("private void ReloadAccessBackupDiffChoices()", StringComparison.Ordinal);
        Assert.True(reloadStart > 0);
        var reloadBody = code.Substring(reloadStart, Math.Min(400, code.Length - reloadStart));
        Assert.Contains("ReloadAccessSnapshots();", reloadBody);

        var deleteStart = code.IndexOf("private void OnAccessSnapshotDeleteClicked(", StringComparison.Ordinal);
        Assert.True(deleteStart > 0);
        var deleteBody = code.Substring(deleteStart, Math.Min(1400, code.Length - deleteStart));
        Assert.Contains("ReloadAccessBackupDiffChoices();", deleteBody);
        Assert.Contains("MessageBoxButton.YesNo", deleteBody);
    }

    [Fact]
    public void 三語都補齊快照管理的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessSnapshotUsage",
                     "Settings.AccessSnapshotUsageOver",
                     "Settings.AccessSnapshotRow",
                     "Settings.AccessSnapshotDelete",
                     "Settings.AccessSnapshotDeleteConfirm",
                     "Settings.AccessSnapshotDeleteTitle",
                     "Settings.AccessSnapshotDeleteNone",
                     "Settings.AccessSnapshotDeleted",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
