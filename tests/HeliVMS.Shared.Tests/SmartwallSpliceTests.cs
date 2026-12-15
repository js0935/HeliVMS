using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 智慧牆多螢幕拼接的幾何（<see cref="SmartwallSplice"/>，2-3）。
/// </summary>
/// <remarks>
/// 守的失效是「跨螢幕的方塊兩邊各畫一份完整畫面」或「只畫一半、另一半黑」：兩種在單一螢幕上
/// 完全看不出來，只有接上第二台才會出現，而且沒有任何錯誤訊息。所以來源矩形與目的矩形的
/// 換算逐塊釘死；幾何校驗（負座標、重疊、零尺寸、重複序號）也要在建立時就擋下。
/// </remarks>
public class SmartwallSpliceTests
{
    private static readonly SmartwallScreen Left = new(0, @"\\.\DISPLAY1", 0, 0, 1920, 1080);
    private static readonly SmartwallScreen Right = new(1, @"\\.\DISPLAY2", 1920, 0, 1920, 1080);

    /// <summary>一個頻道橫跨左右兩台螢幕：每一台只畫自己那一半，來源與目的偏移互相對應。</summary>
    [Fact]
    public void 一個頻道跨兩台螢幕會切成兩塊且來源與目的對齊()
    {
        // 方塊在拼接畫布上 (960,0) 起、1920 寬 → 一半在左螢幕、一半在右螢幕。
        var tile = new SmartwallRect(960, 0, 1920, 1080);

        var slices = SmartwallSplice.Slice(tile, [Right, Left]);

        Assert.Equal(2, slices.Count);

        // 依螢幕序號排序，與輸入順序無關。
        Assert.Equal(0, slices[0].ScreenIndex);
        Assert.Equal(0, slices[0].SourceX);
        Assert.Equal(960, slices[0].Width);
        Assert.Equal(1080, slices[0].Height);
        Assert.Equal(960, slices[0].DestX);   // 左螢幕內從 x=960 開始畫
        Assert.Equal(0, slices[0].DestY);

        Assert.Equal(1, slices[1].ScreenIndex);
        Assert.Equal(960, slices[1].SourceX);  // 右螢幕從方塊的中間（x=960）開始取
        Assert.Equal(960, slices[1].Width);
        Assert.Equal(0, slices[1].DestX);      // 右螢幕內從 x=0 開始畫
        Assert.Equal(0, slices[1].DestY);

        // 兩塊加起來剛好是方塊的寬（不多畫也不少畫）。
        Assert.Equal(tile.Width, slices.Sum(s => s.Width));
    }

    /// <summary>只落在單一螢幕內的方塊只有一塊，目的座標扣掉該螢幕的原點。</summary>
    [Fact]
    public void 只在一台螢幕內的方塊只有一塊()
    {
        var tile = new SmartwallRect(100, 50, 400, 300);

        var slice = Assert.Single(SmartwallSplice.Slice(tile, [Left, Right]));

        Assert.Equal(0, slice.ScreenIndex);
        Assert.Equal(0, slice.SourceX);
        Assert.Equal(0, slice.SourceY);
        Assert.Equal(400, slice.Width);
        Assert.Equal(300, slice.Height);
        Assert.Equal(100, slice.DestX);
        Assert.Equal(50, slice.DestY);
    }

    /// <summary>網格座標 → 像素：2 欄 1 列、畫布 3840 寬時，左半格只落在左螢幕、跨兩欄才跨兩台。</summary>
    [Fact]
    public void 網格方塊換算成像素後跨兩台螢幕()
    {
        var leftCell = SmartwallSplice.SliceTile(3840, 1080, rows: 1, cols: 2, row: 0, col: 0, rowSpan: 1, colSpan: 1, [Left, Right]);
        var spanBoth = SmartwallSplice.SliceTile(3840, 1080, rows: 1, cols: 2, row: 0, col: 0, rowSpan: 1, colSpan: 2, [Left, Right]);

        var single = Assert.Single(leftCell);
        Assert.Equal(0, single.ScreenIndex);
        Assert.Equal(1920, single.Width);

        Assert.Equal(2, spanBoth.Count);
        Assert.Equal(1920, spanBoth[0].Width);
        Assert.Equal(1920, spanBoth[1].Width);
        Assert.Equal(1920, spanBoth[1].SourceX);
    }

    /// <summary>上下堆疊的螢幕：跨過水平接縫的方塊在第二台上從 y=0 開始畫。</summary>
    [Fact]
    public void 上下堆疊的螢幕也能拼接()
    {
        var bottom = new SmartwallScreen(1, @"\\.\DISPLAY2", 0, 1080, 1920, 1080);
        var tile = new SmartwallRect(0, 900, 1920, 360);

        var slices = SmartwallSplice.Slice(tile, [Left, bottom]);

        Assert.Equal(2, slices.Count);
        Assert.Equal(180, slices[0].Height);
        Assert.Equal(900, slices[0].DestY);
        Assert.Equal(180, slices[1].SourceY);
        Assert.Equal(0, slices[1].DestY);
    }

    /// <summary>完全不在任何螢幕上的方塊不畫（空清單，不是例外）；只擦到邊界也不算交集。</summary>
    [Fact]
    public void 不在螢幕上的方塊不會產生切片()
    {
        Assert.Empty(SmartwallSplice.Slice(new SmartwallRect(5000, 0, 100, 100), [Left, Right]));

        // 左緣剛好等於螢幕右緣：半開區間，不算交集。
        Assert.Empty(SmartwallSplice.Slice(new SmartwallRect(1920, 0, 220, 100), [Left]));
    }

    /// <summary>三台螢幕（左、右、下方）時，只會切給真正碰到的那幾台。</summary>
    [Fact]
    public void 三台螢幕時只切給碰到的那幾台()
    {
        var below = new SmartwallScreen(2, @"\\.\DISPLAY3", 0, 1080, 1920, 1080);

        var slices = SmartwallSplice.Slice(new SmartwallRect(960, 0, 1920, 1080), [Left, Right, below]);

        Assert.Equal(new[] { 0, 1 }, slices.Select(s => s.ScreenIndex).ToArray());
    }

    /// <summary>螢幕座標為負要擋下（螢幕左邊界在畫布外＝輸出必然錯位）。</summary>
    [Fact]
    public void 負座標的螢幕會被擋下()
    {
        Assert.Throws<ArgumentException>(() => SmartwallSplice.ValidateScreens(
            [new SmartwallScreen(0, "a", -1, 0, 1920, 1080)]));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.ValidateScreens(
            [new SmartwallScreen(0, "a", 0, -10, 1920, 1080)]));

        // 負座標也要在切片前就擋下（不是切片時靜默略過）。
        Assert.Throws<ArgumentException>(() => SmartwallSplice.Slice(
            new SmartwallRect(0, 0, 100, 100),
            [new SmartwallScreen(0, "a", -1920, 0, 1920, 1080)]));
    }

    /// <summary>兩面螢幕重疊要擋下：第二面永遠看不到，而日誌乾淨。</summary>
    [Fact]
    public void 重疊的螢幕會被擋下()
    {
        var overlapping = new SmartwallScreen(1, @"\\.\DISPLAY2", 1919, 0, 1920, 1080);

        var ex = Assert.Throws<ArgumentException>(() => SmartwallSplice.ValidateScreens([Left, overlapping]));
        Assert.Contains("重疊", ex.Message);
    }

    /// <summary>零／負尺寸與重複序號都要擋下（都是讓拼接輸出悄悄錯位的輸入）。</summary>
    [Fact]
    public void 零尺寸與重複序號的螢幕會被擋下()
    {
        Assert.Throws<ArgumentException>(() => SmartwallSplice.ValidateScreens(
            [new SmartwallScreen(0, "a", 0, 0, 0, 1080)]));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.ValidateScreens(
            [new SmartwallScreen(0, "a", 0, 0, 1920, -1)]));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.ValidateScreens(
            [Left, new SmartwallScreen(0, @"\\.\DISPLAY2", 1920, 0, 1920, 1080)]));

        // 只共用邊界（左 0..1920、右 1920..3840）不算重疊。
        SmartwallSplice.ValidateScreens([Left, Right]);
    }

    /// <summary>網格座標換算：越界、負值、格數 0 都要擋下（不猜成「第一格」）。</summary>
    [Fact]
    public void 網格方塊換算會擋下越界與非法值()
    {
        Assert.Throws<ArgumentException>(() => SmartwallSplice.CellRect(3840, 1080, 1, 2, 0, 2, 1, 1));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.CellRect(3840, 1080, 1, 2, 0, 0, 2, 1));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.CellRect(3840, 1080, 1, 2, -1, 0, 1, 1));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.CellRect(0, 1080, 1, 2, 0, 0, 1, 1));
        Assert.Throws<ArgumentException>(() => SmartwallSplice.CellRect(3840, 1080, 0, 2, 0, 0, 1, 1));

        // 合法值：2 欄 2 列、3840x2160 → 第 (1,1) 格從 (1920,1080) 起、1920x1080。
        var rect = SmartwallSplice.CellRect(3840, 2160, 2, 2, 1, 1, 1, 1);
        Assert.Equal(new SmartwallRect(1920, 1080, 1920, 1080), rect);
    }
}
