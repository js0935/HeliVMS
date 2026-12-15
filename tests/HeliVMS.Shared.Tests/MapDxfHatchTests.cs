using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// DXF <c>HATCH</c> 剖面線的解析與點陣化（1-3 殘留）。
/// </summary>
/// <remarks>
/// 剖面線在平面圖上是牆體與剖面區塊；解析失敗不是報錯，而是「那塊區域整個消失」或
/// 「整張圖變成一片黑」。所以這裡同時釘住：邊界迴圈要接得起來（直線＋圓弧）、
/// 圖案線不畫只畫邊界、實心剖面線才整塊填滿。
/// </remarks>
public class MapDxfHatchTests
{
    private const int MaxPixels = 256;

    private static string G(int code, string value) => $"{code}\n{value}\n";

    private static string F(double value)
        => value.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture);

    private static string Drawing(params string[] entities)
        => G(0, "SECTION") + G(2, "ENTITIES") + string.Concat(entities) + G(0, "ENDSEC") + G(0, "EOF");

    /// <summary>聚合線邊界的剖面線：91／92（bit 1）／93＋頂點 10／20。</summary>
    private static string PolylineHatch(bool solid)
        => G(0, "HATCH")
            + G(10, "0") + G(20, "0") + G(30, "0")
            + G(70, solid ? "1" : "0")
            + G(91, "1")
            + G(92, "2") + G(72, "0") + G(73, "1") + G(93, "4")
            + G(10, "0") + G(20, "0")
            + G(10, "10") + G(20, "0")
            + G(10, "10") + G(20, "10")
            + G(10, "0") + G(20, "10");

    /// <summary>邊緣路徑的剖面線：直線 (0,0)→(10,0)、右半圓弧、直線 (10,10)→(0,10)、直線 (0,10)→(0,0)。</summary>
    private static string EdgeHatch()
        => G(0, "HATCH")
            + G(70, "0")
            + G(91, "1")
            + G(92, "1")
            + G(93, "4")
            // 直線邊：10/20 起點、11/21 迄點
            + G(72, "1") + G(10, "0") + G(20, "0") + G(11, "10") + G(21, "0")
            // 圓弧邊：10/20 圓心、40 半徑、50/51 起迄角、73 逆時針
            + G(72, "2") + G(10, "10") + G(20, "5") + G(40, "5") + G(50, "270") + G(51, "90") + G(73, "1")
            + G(72, "1") + G(10, "10") + G(20, "10") + G(11, "0") + G(21, "10")
            + G(72, "1") + G(10, "0") + G(20, "10") + G(11, "0") + G(21, "0");

    private static (MapDxfImage Image, MapDxfProjection Projection) Render(string drawing)
    {
        var document = MapDxfParser.Parse(drawing);
        var projection = MapDxfProjection.Create(document.Bounds, MaxPixels);
        return (MapDxfRasterizer.Render(document, projection), projection);
    }

    [Fact]
    public void 聚合線邊界的剖面線會解析成Hatch且不計跳過()
    {
        var document = MapDxfParser.Parse(Drawing(PolylineHatch(solid: false)));

        var hatch = Assert.IsType<MapDxfHatch>(Assert.Single(document.Figures));
        Assert.False(hatch.Solid);
        var loop = Assert.Single(hatch.Loops);
        Assert.Equal(4, loop.Count);
        Assert.Equal(new MapDxfPoint(0, 0), loop[0]);
        Assert.Equal(new MapDxfPoint(10, 10), loop[2]);
        Assert.Equal(0, document.SkippedEntities);
    }

    /// <summary>非實心剖面線只畫邊界：內部留白（圖案線不畫，否則整塊會變成一團黑）。</summary>
    [Fact]
    public void 非實心剖面線只畫邊界內部留白()
    {
        var (image, projection) = Render(Drawing(PolylineHatch(solid: false)));

        var centerX = (int)Math.Round(projection.XToPixel(5));
        var centerY = (int)Math.Round(projection.YToPixel(5));
        var edgeX = (int)Math.Round(projection.XToPixel(5));
        var edgeY = (int)Math.Round(projection.YToPixel(0));

        Assert.False(image.IsInk(centerX, centerY), "非實心剖面線的內部不該填滿");
        Assert.True(image.IsInk(edgeX, edgeY), "邊界要畫出來");
    }

    /// <summary>實心剖面線（70 bit 0）整塊填滿。</summary>
    [Fact]
    public void 實心剖面線整塊填滿()
    {
        var (image, projection) = Render(Drawing(PolylineHatch(solid: true)));

        var centerX = (int)Math.Round(projection.XToPixel(5));
        var centerY = (int)Math.Round(projection.YToPixel(5));
        var nearCornerX = (int)Math.Round(projection.XToPixel(1));
        var nearCornerY = (int)Math.Round(projection.YToPixel(1));

        Assert.True(image.IsInk(centerX, centerY));
        Assert.True(image.IsInk(nearCornerX, nearCornerY));
    }

    /// <summary>邊緣路徑的直線與圓弧要接成同一條迴圈（圓弧段也進得來）。</summary>
    [Fact]
    public void 邊緣路徑的直線與圓弧接成同一條迴圈()
    {
        var document = MapDxfParser.Parse(Drawing(EdgeHatch()));

        var hatch = Assert.IsType<MapDxfHatch>(Assert.Single(document.Figures));
        var loop = Assert.Single(hatch.Loops);

        Assert.True(loop.Count > 10, "圓弧邊要被展成多點");
        Assert.Equal(new MapDxfPoint(0, 0), loop[0]);

        // 右半圓弧最右點：圓心 (10,5)＋半徑 5 → x=15、y=5。
        Assert.Contains(loop, p => Math.Abs(p.X - 15) < 0.01 && Math.Abs(p.Y - 5) < 0.01);
    }

    /// <summary>沒有可用的邊界迴圈時計入跳過（不是丟例外讓整張圖匯不進來）。</summary>
    [Fact]
    public void 沒有邊界的剖面線會計入跳過()
    {
        var empty = G(0, "HATCH") + G(70, "0") + G(91, "0");
        var line = G(0, "LINE") + G(10, "0") + G(20, "0") + G(11, "5") + G(21, "0");

        var document = MapDxfParser.Parse(Drawing(empty, line));

        Assert.Single(document.Figures);
        Assert.Equal(1, document.SkippedEntities);
    }
}
