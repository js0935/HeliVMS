using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// DXF 聚合線 <c>bulge</c>（群組碼 42）展開成圓弧（<see cref="MapDxfBulge"/>，1-3 殘留）。
/// </summary>
/// <remarks>
/// bulge 的定義是 <c>tan(θ/4)</c>、正＝逆時針、負＝順時針、作用在「這一點到下一點」。
/// 方向寫反或符號弄錯，圖面上所有圓角會往反方向鼓出去——不會有任何錯誤，只是圖不對。
/// 所以這裡同時釘住：符號方向、圓心與半徑（展開點都在圓上）、封閉聚合線的最後一段。
/// </remarks>
public class MapDxfBulgeTests
{
    private static string G(int code, string value) => $"{code}\n{value}\n";

    private static string F(double value)
        => value.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture);

    private static string Drawing(params string[] entities)
        => G(0, "SECTION") + G(2, "ENTITIES") + string.Concat(entities) + G(0, "ENDSEC") + G(0, "EOF");

    [Fact]
    public void 沒有bulge的聚合線維持原頂點()
    {
        MapDxfPoint[] vertices = [new(0, 0), new(10, 0), new(10, 10)];

        var expanded = MapDxfBulge.Expand(vertices, [0, 0, 0], closed: false);

        Assert.Equal(vertices, expanded);
    }

    /// <summary>bulge=1 是半圓；從 (0,0) 到 (10,0) 的逆時針半圓會鼓到弦的下方（圓心在 (5,0)）。</summary>
    [Fact]
    public void 正bulge是逆時針半圓()
    {
        var expanded = MapDxfBulge.Expand([new(0, 0), new(10, 0)], [1, 0], closed: false);

        Assert.True(expanded.Count > 2);
        Assert.Equal(new MapDxfPoint(0, 0), expanded[0]);
        Assert.Equal(new MapDxfPoint(10, 0), expanded[^1]);
        Assert.Contains(expanded, p => Math.Abs(p.X - 5) < 0.01 && Math.Abs(p.Y + 5) < 0.01);
        Assert.DoesNotContain(expanded, p => p.Y > 1);
    }

    /// <summary>負 bulge 是順時針：同一個弦會鼓到另一側。</summary>
    [Fact]
    public void 負bulge是順時針半圓()
    {
        var expanded = MapDxfBulge.Expand([new(0, 0), new(10, 0)], [-1, 0], closed: false);

        Assert.Contains(expanded, p => Math.Abs(p.X - 5) < 0.01 && Math.Abs(p.Y - 5) < 0.01);
        Assert.DoesNotContain(expanded, p => p.Y < -1);
    }

    /// <summary>90° 弧（bulge=tan 22.5°）：圓心在 (5,5)、半徑 √50，展開的中間點都落在圓上。</summary>
    [Fact]
    public void 九十度弧的展開點都在圓上()
    {
        var bulge = Math.Tan(Math.PI / 8);
        var expanded = MapDxfBulge.Expand([new(0, 0), new(10, 0)], [bulge, 0], closed: false);

        Assert.True(expanded.Count > 2);
        var radius = Math.Sqrt(50);
        foreach (var point in expanded)
        {
            var distance = Math.Sqrt(((point.X - 5) * (point.X - 5)) + ((point.Y - 5) * (point.Y - 5)));
            Assert.Equal(radius, distance, precision: 6);
        }

        Assert.Equal(new MapDxfPoint(0, 0), expanded[0]);
        Assert.Equal(new MapDxfPoint(10, 0), expanded[^1]);
    }

    /// <summary>封閉聚合線的最後一點也管回第一點那一段。</summary>
    [Fact]
    public void 封閉聚合線最後一段的bulge也會展開()
    {
        MapDxfPoint[] vertices = [new(0, 0), new(10, 0), new(10, 10)];

        var open = MapDxfBulge.Expand(vertices, [0, 0, 1], closed: false);
        var closed = MapDxfBulge.Expand(vertices, [0, 0, 1], closed: true);

        Assert.Equal(3, open.Count);
        Assert.True(closed.Count > 3, "封閉時最後一段 (10,10)→(0,0) 也要展開成弧");
    }

    /// <summary>LWPOLYLINE 的 42（bulge）會展開成弧段，而不是弦線。</summary>
    [Fact]
    public void 解析LWPOLYLINE的bulge會展開成弧()
    {
        var entity = G(0, "LWPOLYLINE") + G(90, "2") + G(70, "0")
            + G(10, "0") + G(20, "0") + G(42, "1")
            + G(10, "10") + G(20, "0") + G(42, "0");

        var document = MapDxfParser.Parse(Drawing(entity));

        var polyline = Assert.IsType<MapDxfPolyline>(Assert.Single(document.Figures));
        Assert.True(polyline.Points.Count > 2);
        Assert.Contains(polyline.Points, p => Math.Abs(p.X - 5) < 0.01 && Math.Abs(p.Y + 5) < 0.01);
    }

    /// <summary>舊式 POLYLINE／VERTEX 的 bulge（VERTEX 的 42）同樣要展開。</summary>
    [Fact]
    public void 解析POLYLINE的bulge會展開成弧()
    {
        var polyline = G(0, "POLYLINE") + G(70, "0")
            + G(0, "VERTEX") + G(10, "0") + G(20, "0") + G(42, "1")
            + G(0, "VERTEX") + G(10, "10") + G(20, "0")
            + G(0, "SEQEND");

        var document = MapDxfParser.Parse(Drawing(polyline));

        var figure = Assert.IsType<MapDxfPolyline>(Assert.Single(document.Figures));
        Assert.True(figure.Points.Count > 2);
        Assert.Contains(figure.Points, p => Math.Abs(p.X - 5) < 0.01 && Math.Abs(p.Y + 5) < 0.01);
    }
}
