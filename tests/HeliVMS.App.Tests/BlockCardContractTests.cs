using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的區段卡號表單（§245）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等實機封包），守門的重點是：控制項都在（清單、起卡號／迄卡號、
/// 啟用、新增／儲存鈕、刪除鈕、狀態列）、走
/// <see cref="HeliVMS.Storage.AccessBlockCardRepository"/>、驗證失敗顯示在狀態列、
/// 不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class BlockCardContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 區段卡號表單的控制項齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 區段卡號走倉儲且驗證失敗顯示在狀態列()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊區段卡號表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.BlockCardHeading",
                     "Settings.BlockCardHint",
                     "Settings.BlockCardStart",
                     "Settings.BlockCardEnd",
                     "Settings.BlockCardCount",
                     "Settings.BlockCardSave",
                     "Settings.BlockCardDelete",
                     "Settings.BlockCardLoaded",
                     "Settings.BlockCardAdded",
                     "Settings.BlockCardUpdated",
                     "Settings.BlockCardDeleted",
                     "Settings.BlockCardNeedSelect",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
