using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §445 地圖分區多邊形：解析 polygon_json、點在區內（含邊界）、重心與標籤位置、退化情形。
/// </summary>
public sealed class MapZonePolygonTests
{
    private static readonly MapZonePoint[] Square =
    [
        new(0, 0), new(1, 0), new(1, 1), new(0, 1),
    ];

    [Fact]
    public void 解析合法多邊形JSON得到頂點清單()
    {
        var points = MapZonePolygon.Parse("[[0,0],[1,0],[1,1],[0,1]]");

        Assert.Equal(4, points.Count);
        Assert.Equal(new MapZonePoint(0, 0), points[0]);
        Assert.Equal(new MapZonePoint(1, 1), points[2]);
    }

    [Fact]
    public void 壞JSON或點數不足或座標越界都回空清單()
    {
        Assert.Empty(MapZonePolygon.Parse(null));
        Assert.Empty(MapZonePolygon.Parse(" "));
        Assert.Empty(MapZonePolygon.Parse("not-json"));
        Assert.Empty(MapZonePolygon.Parse("[[0,0],[1,0]]"));
        Assert.Empty(MapZonePolygon.Parse("[[0,0],[1,0],[2,1]]"));
        Assert.Empty(MapZonePolygon.Parse("[[0,0],[1,0],[1,1,1]]"));
        Assert.Empty(MapZonePolygon.Parse("[[0,0],[1,0],[\"a\",1]]"));
    }

    [Fact]
    public void 點在多邊形內外判定()
    {
        Assert.True(MapZonePolygon.Contains(Square, 0.5, 0.5));
        Assert.False(MapZonePolygon.Contains(Square, 1.5, 0.5));
        Assert.False(MapZonePolygon.Contains(Square, 0.5, -0.1));

        // 凹多邊形（C 形）：缺口內的點不算在區內。
        var concave = MapZonePolygon.Parse("[[0,0],[1,0],[1,0.3],[0.3,0.3],[0.3,0.7],[1,0.7],[1,1],[0,1]]");
        Assert.Equal(8, concave.Count);
        Assert.True(MapZonePolygon.Contains(concave, 0.1, 0.5));
        Assert.True(MapZonePolygon.Contains(concave, 0.6, 0.1));
        Assert.False(MapZonePolygon.Contains(concave, 0.6, 0.5));
    }

    [Fact]
    public void 邊界與頂點都視為在區內()
    {
        Assert.True(MapZonePolygon.Contains(Square, 0.5, 0));
        Assert.True(MapZonePolygon.Contains(Square, 1, 0.5));
        Assert.True(MapZonePolygon.Contains(Square, 0, 0));
        Assert.True(MapZonePolygon.IsOnBoundary(Square, 0.5, 1));
        Assert.False(MapZonePolygon.IsOnBoundary(Square, 0.5, 0.5));
    }

    [Fact]
    public void 重心落在多邊形中心()
    {
        var square = MapZonePolygon.Centroid(Square);
        Assert.Equal(0.5, square.X, 9);
        Assert.Equal(0.5, square.Y, 9);

        var triangle = MapZonePolygon.Centroid([new(0, 0), new(1, 0), new(0, 1)]);
        Assert.Equal(1.0 / 3, triangle.X, 9);
        Assert.Equal(1.0 / 3, triangle.Y, 9);
    }

    [Fact]
    public void 退化多邊形重心退回頂點平均而空清單回原點()
    {
        var line = MapZonePolygon.Centroid([new(0, 0), new(0.5, 0.5), new(1, 1)]);
        Assert.Equal(0.5, line.X, 9);
        Assert.Equal(0.5, line.Y, 9);

        Assert.Equal(new MapZonePoint(0, 0), MapZonePolygon.Centroid([]));
    }

    [Fact]
    public void 標籤位置使用重心()
    {
        var label = MapZonePolygon.LabelPosition(Square);
        Assert.Equal(MapZonePolygon.Centroid(Square), label);
    }

    [Fact]
    public void 點數不足的多邊形不判定為在區內()
    {
        Assert.False(MapZonePolygon.Contains([], 0.5, 0.5));
        Assert.False(MapZonePolygon.Contains([new(0, 0), new(1, 1)], 0.5, 0.5));
        Assert.False(MapZonePolygon.IsOnBoundary([new(0, 0), new(1, 1)], 0.5, 0.5));
    }

    [Fact]
    public void 點到線段距離可算垂直與端點距離()
    {
        Assert.Equal(0.5, MapZonePolygon.DistanceToSegment(0.5, 0.5, 0, 0, 1, 0), 9);
        Assert.Equal(0.2, MapZonePolygon.DistanceToSegment(-0.2, 0, 0, 0, 1, 0), 9);
        Assert.Equal(Math.Sqrt(0.5), MapZonePolygon.DistanceToSegment(0.5, 0.5, 0, 0, 0, 0), 9);
    }
}
