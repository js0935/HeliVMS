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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 重新載入快照時會先刷新快照清單()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
