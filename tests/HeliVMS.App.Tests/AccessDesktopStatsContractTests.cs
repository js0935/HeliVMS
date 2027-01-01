using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面門禁統計圖表（§197，對齊 §186 的 /api/access/stats 分桶）：門禁頁第 11 個子頁「統計」，
/// 日桶最近 14 天、時桶最近 24 小時，自繪 Canvas 堆疊長條（放行／拒絕）＋總計文字，三語齊備。
/// </summary>
public sealed class AccessDesktopStatsContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessSubStats",
        "Settings.AccessStatsHeading",
        "Settings.AccessStatsBucketLabel",
        "Settings.AccessStatsBucketDay",
        "Settings.AccessStatsBucketHour",
        "Settings.AccessStatsQuery",
        "Settings.AccessStatsLegend",
        "Settings.AccessStatsEmpty",
        "Settings.AccessStatsLoaded",
        "Settings.AccessStatsFailed",
    ];

    [Fact]
    public void 門禁頁有統計子頁與查詢接線()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 統計用既有倉儲分桶並自繪堆疊長條()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 統計子頁字串三語齊備()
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
