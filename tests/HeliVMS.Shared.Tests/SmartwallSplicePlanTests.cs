using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 智慧牆多螢幕拼接的「版面 → 每面螢幕要畫什麼」（<see cref="SmartwallSplicePlan"/>，2-3）。
/// </summary>
/// <remarks>
/// 守的失效是「跨螢幕的方塊在每面螢幕上都從 (0,0) 開始畫」：單螢幕編輯器看起來完全正常，
/// 接上第二台才發現右半邊重複了一份；以及「畫布尺寸算錯」讓整份版面縮到一半或溢出螢幕。
/// </remarks>
public class SmartwallSplicePlanTests
{
    private static readonly SmartwallScreen Left = new(0, @"\\.\DISPLAY1", 0, 0, 1920, 1080);
    private static readonly SmartwallScreen Right = new(1, @"\\.\DISPLAY2", 1920, 0, 1920, 1080);

    /// <summary>一個頻道橫跨左右兩台：左螢幕畫左半（來源 x=0）、右螢幕畫右半（來源 x=1920）。</summary>
    [Fact]
    public void 橫跨兩台螢幕的方塊在每面螢幕各畫自己那一半()
    {
        var tiles = new[] { new SmartwallTileInput(1, Row: 0, Col: 0, RowSpan: 1, ColSpan: 2, ChannelId: 7, View: 0) };

        var plan = SmartwallSplicePlan.Plan(rows: 1, cols: 2, tiles, [Left, Right]);

        Assert.Equal(2, plan.Count);
        Assert.Equal(0, plan[0].ScreenIndex);
        Assert.Equal(1, plan[1].ScreenIndex);

        var left = Assert.Single(plan[0].Tiles);
        Assert.Equal(1, left.TileId);
        Assert.Equal(7, left.ChannelId);
        // 方塊在畫布上是整張 3840x1080；兩面螢幕各取其中一半（比例裁切用）。
        Assert.Equal(new SmartwallRect(0, 0, 3840, 1080), left.Tile);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 1080), left.Source);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 1080), left.Dest);

        var right = Assert.Single(plan[1].Tiles);
        Assert.Equal(1, right.TileId);
        Assert.Equal(new SmartwallRect(1920, 0, 1920, 1080), right.Source);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 1080), right.Dest);
    }

    /// <summary>只落在左螢幕的方塊：右螢幕不會出現任何輸出（也不該被列成空清單）。</summary>
    [Fact]
    public void 只在一台螢幕的方塊另一台不會有輸出()
    {
        var tiles = new[]
        {
            new SmartwallTileInput(1, Row: 0, Col: 0, RowSpan: 1, ColSpan: 1, ChannelId: 1, View: 0),
        };

        var plan = SmartwallSplicePlan.Plan(rows: 2, cols: 2, tiles, [Left, Right]);

        var screen = Assert.Single(plan);
        Assert.Equal(0, screen.ScreenIndex);
        var placement = Assert.Single(screen.Tiles);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 540), placement.Dest);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 540), placement.Source);
    }

    /// <summary>上下堆疊的螢幕：畫布是外接矩形（1920x2160），下方那台的目的座標從 y=0 起算。</summary>
    [Fact]
    public void 上下堆疊時畫布是外接矩形且目的座標相對該螢幕()
    {
        var bottom = new SmartwallScreen(1, @"\\.\DISPLAY2", 0, 1080, 1920, 1080);
        Assert.Equal((1920, 2160), SmartwallSplicePlan.CanvasOf([Left, bottom]));

        // 2 列 1 欄、方塊跨兩列 → 上下各一半。
        var tiles = new[] { new SmartwallTileInput(3, Row: 0, Col: 0, RowSpan: 2, ColSpan: 1, ChannelId: 5, View: 0) };

        var plan = SmartwallSplicePlan.Plan(rows: 2, cols: 1, tiles, [Left, bottom]);

        Assert.Equal(2, plan.Count);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 1080), plan[0].Tiles[0].Source);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 1080), plan[0].Tiles[0].Dest);
        Assert.Equal(new SmartwallRect(0, 1080, 1920, 1080), plan[1].Tiles[0].Source);
        Assert.Equal(new SmartwallRect(0, 0, 1920, 1080), plan[1].Tiles[0].Dest);
    }

    /// <summary>沒有方塊的版面回空清單（不是一面螢幕一個空清單）。</summary>
    [Fact]
    public void 沒有方塊的版面不會產生任何螢幕輸出()
    {
        Assert.Empty(SmartwallSplicePlan.Plan(rows: 2, cols: 2, [], [Left, Right]));
    }

    /// <summary>方塊依列、欄、編號排序輸出：同一份版面在每台機器畫出同一個重疊順序。</summary>
    [Fact]
    public void 方塊輸出順序穩定依列欄編號()
    {
        var tiles = new[]
        {
            new SmartwallTileInput(9, Row: 1, Col: 0, RowSpan: 1, ColSpan: 1, ChannelId: 3, View: 0),
            new SmartwallTileInput(8, Row: 0, Col: 1, RowSpan: 1, ColSpan: 1, ChannelId: 2, View: 0),
            new SmartwallTileInput(7, Row: 0, Col: 0, RowSpan: 1, ColSpan: 1, ChannelId: 1, View: 0),
        };

        var plan = SmartwallSplicePlan.Plan(rows: 2, cols: 2, tiles, [Left]);

        var screen = Assert.Single(plan);
        Assert.Equal(new long[] { 7, 8, 9 }, screen.Tiles.Select(t => t.TileId).ToArray());
    }

    /// <summary>壞輸入要擋下：沒有螢幕、方塊超出版面、螢幕幾何不合法。</summary>
    [Fact]
    public void 非法輸入會被擋下()
    {
        Assert.Throws<ArgumentException>(() => SmartwallSplicePlan.CanvasOf([]));

        var bad = new[] { new SmartwallTileInput(1, Row: 1, Col: 0, RowSpan: 1, ColSpan: 1, ChannelId: 1, View: 0) };
        Assert.Throws<ArgumentException>(() => SmartwallSplicePlan.Plan(rows: 1, cols: 1, bad, [Left]));

        Assert.Throws<ArgumentException>(() => SmartwallSplicePlan.Plan(
            rows: 1,
            cols: 1,
            [new SmartwallTileInput(1, 0, 0, 1, 1, 1, 0)],
            [new SmartwallScreen(0, "a", -10, 0, 1920, 1080)]));
    }
}
