using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §44 牆上每格顯示目前碼流（主／次）：每格右上角一個小標，跟 UpdateBadges 每秒對齊；
/// 空格收起、沒有頻道的格子不顯示。
/// </summary>
public sealed class MonitorStreamTagContractTests
{
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 每格有碼流小標並依切流狀態更新()
    {
        var main = SourceContract.Read(Main);

        var rebuild = SourceContract.BodyOf(main, "RebuildCells");
        Assert.Contains("var streamTag = new TextBlock", rebuild);
        Assert.Contains("inner.Children.Add(streamTag);", rebuild);
        Assert.Contains("_cellStreamTags[i] = streamTag;", rebuild);

        var badges = SourceContract.BodyOf(main, "UpdateBadges");
        Assert.Contains("_manager?.GetStreamKind(id) == HeliVMS.Storage.StreamKind.Main", badges);
        Assert.Contains("Localizer.T(main ? \"Monitor.StreamMain\" : \"Monitor.StreamSub\")", badges);
        Assert.Contains("Monitor.StreamTip", badges);

        // 空格（沒有頻道）也要收起小標。
        var clear = SourceContract.BodyOf(main, "ClearCellsBeyondChannels");
        Assert.Contains("_cellStreamTags[i]", clear);
    }

    [Fact]
    public void 碼流標示三語字串齊備()
    {
        foreach (var key in new[] { "Monitor.StreamMain", "Monitor.StreamSub", "Monitor.StreamTip" })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
