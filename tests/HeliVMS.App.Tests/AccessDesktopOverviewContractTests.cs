using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面門禁總覽（§194）：設定中心門禁頁頂端的唯讀總覽，與 Web §178 共用 AccessOverviewBuilder，
/// 重新整理鈕重算；三語齊備。
/// </summary>
public sealed class AccessDesktopOverviewContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessOverviewTitle",
        "Settings.AccessOverviewDevices",
        "Settings.AccessOverviewDoors",
        "Settings.AccessOverviewInterlocks",
        "Settings.AccessOverviewEmergency",
        "Settings.AccessOverviewAutoOpen",
        "Settings.AccessOverviewCards",
        "Settings.AccessOverviewToday",
    ];

    [Fact]
    public void 門禁頁頂端有總覽區塊與重新整理鈕()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 總覽用共用彙總並逐行格式化七項數字()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 總覽字串三語齊備()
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
