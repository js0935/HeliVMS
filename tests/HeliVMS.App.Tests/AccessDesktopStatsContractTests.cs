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
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessSubStatsButton\"", xaml);
        Assert.Contains("Tag=\"10\" Click=\"OnAccessSubPageClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessStatsPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessStatsBucketCombo\"", xaml);
        Assert.Contains("Click=\"OnAccessQueryAccessStatsClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessStatsCanvas\"", xaml);
        Assert.Contains("x:Name=\"AccessStatsLegendText\"", xaml);
        Assert.Contains("x:Name=\"AccessStatsStatusText\"", xaml);

        var code = SourceContract.Read(Code);
        var sub = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessStatsPanel.Visibility = page == 10", sub);
        Assert.Contains("AccessSubStatsButton.Background = page == 10", sub);
        Assert.Contains("ReloadAccessStatsPage();", SourceContract.BodyOf(code, "ReloadAccessPage"));
        Assert.Contains("ReloadAccessStatsPage();", SourceContract.BodyOf(code, "OnAccessQueryAccessStatsClicked"));
    }

    [Fact]
    public void 統計用既有倉儲分桶並自繪堆疊長條()
    {
        var code = SourceContract.Read(Code);
        Assert.Contains("private readonly AccessStatsRepository _accessStats;", code);
        var reload = SourceContract.BodyOf(code, "ReloadAccessStatsPage");
        Assert.False(string.IsNullOrEmpty(reload));
        Assert.Contains("AccessStatsBucketCombo.SelectedIndex == 1", reload);
        Assert.Contains("now.AddHours(-24)", reload);
        Assert.Contains("todayLocal.AddDays(-13)", reload);
        Assert.Contains("_accessStats.Query(fromUtc, toUtc, hourly, top: 0)", reload);
        Assert.Contains("Settings.AccessStatsLegend", reload);
        Assert.Contains("Settings.AccessStatsEmpty", reload);
        Assert.Contains("Settings.AccessStatsLoaded", reload);
        Assert.Contains("Settings.AccessStatsFailed", reload);
        Assert.Contains("DrawAccessStatsBars(stats.Buckets)", reload);

        var draw = SourceContract.BodyOf(code, "DrawAccessStatsBars");
        Assert.False(string.IsNullOrEmpty(draw));
        Assert.Contains("AccessStatsCanvas.Children.Clear()", draw);
        Assert.Contains("buckets.Skip(buckets.Count - 24)", draw);
        Assert.Contains("new Rectangle", draw);
        Assert.Contains("Canvas.SetLeft", draw);
        Assert.Contains("Canvas.SetTop", draw);
        Assert.Contains("bucket.Total / max", draw);
        Assert.Contains("bucket.Denied / bucket.Total", draw);

        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessSubStats", localize);
        Assert.Contains("Settings.AccessStatsBucketDay", localize);
        Assert.Contains("Settings.AccessStatsBucketHour", localize);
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
