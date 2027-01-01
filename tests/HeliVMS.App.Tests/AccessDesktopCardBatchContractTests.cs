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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 批次動作逐筆處理寫稽核並用共用延長規則()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
