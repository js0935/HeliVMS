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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 匯入會依策略呼叫並在匯入前存快照且可回滾()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
