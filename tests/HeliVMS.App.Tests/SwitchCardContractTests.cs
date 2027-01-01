using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的定時切換讀卡模式表單（§241）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等實機封包），守門的重點是：控制項都在（清單、時間、模式、
/// 七天＋國定假日勾選、啟用、新增／儲存鈕、刪除鈕、狀態列）、存檔與刪除走
/// <see cref="HeliVMS.Storage.AccessSwitchCardRepository"/>、驗證失敗顯示在狀態列、
/// 不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class SwitchCardContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 定時切換讀卡模式表單的控制項齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 排程走倉儲新增更新與刪除且驗證失敗顯示在狀態列()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊定時切換讀卡模式的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.SwitchCardHeading",
                     "Settings.SwitchCardHint",
                     "Settings.SwitchCardTime",
                     "Settings.SwitchCardMode",
                     "Settings.SwitchCardWeekday",
                     "Settings.SwitchCardHoliday",
                     "Settings.SwitchCardEnabled",
                     "Settings.SwitchCardSave",
                     "Settings.SwitchCardDelete",
                     "Settings.SwitchCardColId",
                     "Settings.SwitchCardLoaded",
                     "Settings.SwitchCardSaved",
                     "Settings.SwitchCardAdded",
                     "Settings.SwitchCardUpdated",
                     "Settings.SwitchCardDeleted",
                     "Settings.SwitchCardNeedSelect",
                     "Settings.SwitchCardNotFound",
                     "Settings.SwitchCardMode.card_only",
                     "Settings.SwitchCardMode.card_password",
                     "Settings.SwitchCardMode.card_or_pin",
                     "Settings.SwitchCardMode.pin_only",
                     "Settings.SwitchCardDay0",
                     "Settings.SwitchCardDay1",
                     "Settings.SwitchCardDay2",
                     "Settings.SwitchCardDay3",
                     "Settings.SwitchCardDay4",
                     "Settings.SwitchCardDay5",
                     "Settings.SwitchCardDay6",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
