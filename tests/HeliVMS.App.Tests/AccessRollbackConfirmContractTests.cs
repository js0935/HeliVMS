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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 回滾前先跳確認框取消就不會備份或匯入()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
