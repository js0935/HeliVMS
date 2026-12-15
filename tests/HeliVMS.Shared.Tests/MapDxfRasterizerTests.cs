using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// DXF → 點陣圖（<see cref="MapDxfRasterizer"/>）。
///
/// <para>
/// 這裡是「匯入後看得到平面圖」的最後一哩：解析對了、投影對了，但線沒畫出來、畫到圖片外、
/// 或上下顛倒，操作員看到的都只是一張白紙。逐像素斷言是唯一能釘住這件事的方式——
/// 桌面端沒有 WPF 執行期測試，而 PNG 檔本身沒有任何自我描述。
/// </para>
/// </summary>
public sealed class MapDxfRasterizerTests
{
    private const int MaxPixels = 256;

    private static string G(int code, string value) => $"{code}\n{value}\n";

    private static string Line(double x1, double y1, double x2, double y2)
        => G(0, "LINE")
            + G(10, F(x1)) + G(20, F(y1))
            + G(11, F(x2)) + G(21, F(y2));

    private static string F(double value) => value.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture);

    private static string Drawing(params string[] entities)
        => G(0, "SECTION") + G(2, "ENTITIES") + string.Concat(entities) + G(0, "ENDSEC") + G(0, "EOF");

    private static (MapDxfImage Image, MapDxfProjection Projection) Render(string drawing, int thickness = 2)
    {
        var document = MapDxfParser.Parse(drawing);
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);
        return (MapDxfRasterizer.Render(document, projection, thickness), projection);
    }

    /// <summary>
    /// 圖片尺寸由投影決定：長邊剛好 256、兩側各留 8 像素白邊。尺寸若與投影不一致，
    /// 圖釘的 0..1 比例座標就會貼錯位置（換了一台機器、換了 DPI 才發現）。
    /// </summary>
    [Fact]
    public void 影像尺寸與投影一致()
    {
        var (image, projection) = Render(Drawing(Line(0, 0, 10, 5)));

        Assert.Equal(projection.Width, image.Width);
        Assert.Equal(projection.Height, image.Height);
        Assert.Equal(MaxPixels, image.Width);
        Assert.Equal(image.Width * image.Height * 4, image.Bgra.Length);
    }

    /// <summary>線要畫出來，而且落在投影算出來的位置上（不是整張圖的隨機一處）。</summary>
    [Fact]
    public void 線會畫在投影算出來的位置()
    {
        var (image, projection) = Render(Drawing(Line(0, 0, 10, 5)));
        var midX = (int)Math.Round(projection.XToPixel(5));
        var midY = (int)Math.Round(projection.YToPixel(2.5));

        Assert.True(image.IsInk(midX, midY));
        Assert.True(image.IsInk((int)Math.Round(projection.XToPixel(1)), (int)Math.Round(projection.YToPixel(0.5))));
    }

    /// <summary>
    /// DXF 的 Y 向上、圖片的 Y 向下：位在 y=10 的牆要畫在圖片上方，y=0 的牆畫在下方。
    /// 沒有翻轉時整張平面圖上下顛倒，而形狀完全正確——只有熟悉現場的人才看得出來。
    /// </summary>
    [Fact]
    public void 圖片上下翻轉以對應DXF的Y軸()
    {
        var (image, projection) = Render(Drawing(
            Line(0, 0, 10, 0),
            Line(0, 10, 10, 10)));

        var topY = (int)Math.Round(projection.YToPixel(10));
        var bottomY = (int)Math.Round(projection.YToPixel(0));
        Assert.True(topY < bottomY);
        Assert.True(image.IsInk(image.Width / 2, topY));
        Assert.True(image.IsInk(image.Width / 2, bottomY));
        Assert.False(image.IsInk(image.Width / 2, (topY + bottomY) / 2));
    }

    /// <summary>線寬由參數決定，預設 2 像素——縮到視窗大小後仍看得見，又不會讓牆線黏成一團。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void 線寬與參數一致(int thickness)
    {
        var (image, projection) = Render(Drawing(Line(0, 0, 10, 0)), thickness);
        var x = image.Width / 2;
        var centerY = (int)Math.Round(projection.YToPixel(0));

        var rows = 0;
        for (var y = centerY - 16; y <= centerY + 16; y++)
        {
            if (y >= 0 && y < image.Height && image.IsInk(x, y))
            {
                rows++;
            }
        }

        Assert.Equal(thickness, rows);
    }

    /// <summary>圖片四周一定有留白：線貼著邊緣時，縮放／拖曳的把手與圖釘會蓋掉牆線。</summary>
    [Fact]
    public void 圖片四周留有白邊()
    {
        var (image, _) = Render(Drawing(
            Line(0, 0, 10, 0),
            Line(0, 10, 10, 10),
            Line(0, 0, 0, 10),
            Line(10, 0, 10, 10)));

        for (var x = 0; x < image.Width; x++)
        {
            Assert.False(image.IsInk(x, 0));
            Assert.False(image.IsInk(x, image.Height - 1));
        }

        for (var y = 0; y < image.Height; y++)
        {
            Assert.False(image.IsInk(0, y));
            Assert.False(image.IsInk(image.Width - 1, y));
        }
    }

    /// <summary>
    /// 閉合聚合線要接回起點，否則房間少了最後一面牆——而牆的另一側就是室外，
    /// 看起來只像「圖畫得比較空」。
    /// </summary>
    [Fact]
    public void 閉合聚合線會接回起點()
    {
        var drawing = G(0, "SECTION") + G(2, "ENTITIES")
            + G(0, "LWPOLYLINE") + G(90, "3") + G(70, "1")
            + G(10, "0") + G(20, "0")
            + G(10, "10") + G(20, "0")
            + G(10, "0") + G(20, "10")
            + G(0, "ENDSEC") + G(0, "EOF");

        var (image, projection) = Render(drawing);

        // 起點 (0,0) 到終點 (0,10) 的閉合邊：貼著左緣、垂直，取中點驗證。
        var x = (int)Math.Round(projection.XToPixel(0));
        var y = (int)Math.Round(projection.YToPixel(5));
        Assert.True(image.IsInk(x, y));
    }

    /// <summary>
    /// 弧只畫掃過的那一段（0°→90° 是第一象限）。畫成整圈時，一張含四分之一圓的圖
    /// 會多出三道不存在的牆。
    /// </summary>
    [Fact]
    public void 弧只畫掃過的那一段()
    {
        // 一條對角線把邊界撐成 0..10 的正方形；弧本身只佔第一象限，其餘三個方位是空的。
        // 少了這條線，弧的邊界就只有 5..10，另外兩點的座標落在圖片外，測不到「有沒有多畫」。
        var drawing = Drawing(
            G(0, "ARC") + G(10, "5") + G(20, "5") + G(40, "5") + G(50, "0") + G(51, "90"),
            Line(0, 0, 10, 10));
        var (image, projection) = Render(drawing);

        // 圓心 (5,5)、半徑 5：右端 (10,5) 與頂端 (5,10) 在弧上；左端 (0,5) 與底端 (5,0) 不在。
        Assert.True(image.IsInk((int)Math.Round(projection.XToPixel(10)), (int)Math.Round(projection.YToPixel(5))));
        Assert.True(image.IsInk((int)Math.Round(projection.XToPixel(5)), (int)Math.Round(projection.YToPixel(10))));
        Assert.False(image.IsInk((int)Math.Round(projection.XToPixel(0)), (int)Math.Round(projection.YToPixel(5))));
        Assert.False(image.IsInk((int)Math.Round(projection.XToPixel(5)), (int)Math.Round(projection.YToPixel(0))));
    }

    /// <summary>整圓四個方位都要有線；圓形是柱子、圓桌與電梯最常見的表示。</summary>
    [Fact]
    public void 圓會畫出完整的一圈()
    {
        var drawing = Drawing(G(0, "CIRCLE") + G(10, "5") + G(20, "5") + G(40, "5"));
        var (image, projection) = Render(drawing);

        foreach (var (x, y) in new[] { (10.0, 5.0), (0.0, 5.0), (5.0, 10.0), (5.0, 0.0) })
        {
            Assert.True(
                image.IsInk((int)Math.Round(projection.XToPixel(x)), (int)Math.Round(projection.YToPixel(y))),
                $"({x},{y}) 應該在圓上");
        }
    }

    /// <summary>
    /// 線寬超出容許範圍時要擋下來：0 等於整張空白圖，100 會把整張圖塗黑，
    /// 兩者都不會有例外，只會讓操作員以為匯入功能壞了。
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    public void 不合理的線寬會被擋下(int thickness)
    {
        var document = MapDxfParser.Parse(Drawing(Line(0, 0, 10, 0)));
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);

        Assert.Throws<ArgumentOutOfRangeException>(() => MapDxfRasterizer.Render(document, projection, thickness));
    }
}
