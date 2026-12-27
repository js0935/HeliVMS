using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面卡片批次操作（§191，對齊 §183 API）：卡號清單可多選、批次啟用／停用／延長／刪除，
/// 逐筆處理＋逐筆與彙總稽核（access.card.batch），延長用共用規則 AccessCardBatchPolicy。
/// </summary>
public sealed class AccessDesktopCardBatchContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessBatchExtendDaysLabel",
        "Settings.AccessBatchEnable",
        "Settings.AccessBatchDisable",
        "Settings.AccessBatchExtend",
        "Settings.AccessBatchDelete",
        "Settings.AccessBatchNeedSelect",
        "Settings.AccessBatchDone",
    ];

    [Fact]
    public void 卡號清單可多選且有批次操作列()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessCardList\"", xaml);
        Assert.Contains("SelectionMode=\"Extended\"", xaml);
        Assert.Contains("x:Name=\"AccessBatchExtendDaysLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessBatchExtendDaysBox\"", xaml);
        foreach (var btn in new[]
                 {
                     "AccessBatchEnableCardsButton", "AccessBatchDisableCardsButton",
                     "AccessBatchExtendCardsButton", "AccessBatchDeleteCardsButton",
                 })
        {
            Assert.Contains($"x:Name=\"{btn}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessBatchEnableCardsClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessBatchDisableCardsClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessBatchExtendCardsClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessBatchDeleteCardsClicked\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("RunAccessCardBatch(\"enable\");", code);
        Assert.Contains("RunAccessCardBatch(\"disable\");", code);
        Assert.Contains("RunAccessCardBatch(\"extend\");", code);
        Assert.Contains("RunAccessCardBatch(\"delete\");", code);
    }

    [Fact]
    public void 批次動作逐筆處理寫稽核並用共用延長規則()
    {
        var code = SourceContract.Read(Code);
        var body = SourceContract.BodyOf(code, "RunAccessCardBatch");
        Assert.False(string.IsNullOrEmpty(body));
        Assert.Contains("AccessCardList.SelectedItems.OfType<AccessCardRow>()", body);
        Assert.Contains("Settings.AccessBatchNeedSelect", body);
        Assert.Contains("AccessCardBatchPolicy.IsValidExtendDays(days)", body);
        Assert.Contains("AccessCardBatchPolicy.ExtendTo(card.ValidToUtc, now, days)", body);
        Assert.Contains("_accessCards.Update(card.Id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, action == \"enable\")", body);
        Assert.Contains("_accessCards.Delete(card.Id)", body);
        Assert.Contains("\"access.card.batch\"", body);
        Assert.Contains("action={action} succeeded={succeeded} failed={failed}", body);
        Assert.Contains("Settings.AccessBatchDone", body);
        Assert.Contains("ReloadAccessCardPage()", body);

        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessBatchEnable", localize);
        Assert.Contains("Settings.AccessBatchExtendDaysLabel", localize);
    }

    [Fact]
    public void 批次操作字串三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in Keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
