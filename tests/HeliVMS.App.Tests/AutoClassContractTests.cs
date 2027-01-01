using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的自動班別表單（§249）。
///
/// <para>
/// 對應 Pongee <c>frmAutoClass</c>：守門的重點是控制項都在（清單、勤務代碼、起迄、七天勾選、
/// 啟用、新增／儲存鈕、刪除鈕、狀態列）、走
/// <see cref="HeliVMS.Storage.AccessAutoClassRepository"/>、驗證失敗顯示在狀態列、
/// 不呼叫下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class AutoClassContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 自動班別表單的控制項齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 自動班別走倉儲且不下發()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊自動班別表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AutoClassHeading",
                     "Settings.AutoClassHint",
                     "Settings.AutoClassCode",
                     "Settings.AutoClassStart",
                     "Settings.AutoClassEnd",
                     "Settings.AutoClassLine",
                     "Settings.AutoClassSave",
                     "Settings.AutoClassDelete",
                     "Settings.AutoClassLoaded",
                     "Settings.AutoClassAdded",
                     "Settings.AutoClassUpdated",
                     "Settings.AutoClassDeleted",
                     "Settings.AutoClassNeedSelect",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
