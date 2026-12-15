using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// DXF <c>SPLINE</c> 的取樣與解析（<see cref="MapDxfSpline"/>，1-3 殘留）。
/// </summary>
/// <remarks>
/// 樣條在 DXF 裡是「控制點＋次數＋節點向量」，畫到點陣圖上本來就是折線；錯了的話
/// 匯入結果不是報錯，而是「地圖上少一條路」或「多出一條歪掉的線」——所以端點與中點的
/// 值要對得上解析解，壞節點向量要退回 clamped 而不是丟例外讓整張圖匯不進來。
/// </remarks>
public class MapDxfSplineTests
{
    private static string G(int code, string value) => $"{code}\n{value}\n";

    private static string Entity(string type, params (int Code, string Value)[] values)
        => G(0, type) + string.Concat(values.Select(v => G(v.Code, v.Value)));

    private static string Drawing(params string[] entities)
        => G(0, "SECTION") + G(2, "ENTITIES") + string.Concat(entities) + G(0, "ENDSEC") + G(0, "EOF");

    private static readonly MapDxfPoint[] Cubic =
    [
        new(0, 0), new(0, 10), new(10, 10), new(10, 0),
    ];

    /// <summary>
    /// 三次 clamped 樣條：t=0 落在第一個控制點、t=1 落在最後一個，中點是
    /// (P0 + 3·P1 + 3·P2 + P3)/8（clamped B 樣條的解析解）。
    /// </summary>
    [Fact]
    public void 三次樣條的端點與中點符合解析解()
    {
        var points = MapDxfSpline.Sample(Cubic, degree: 3, knots: null);

        Assert.True(points.Count >= 16);
        Assert.Equal(new MapDxfPoint(0, 0), points[0]);
        Assert.Equal(new MapDxfPoint(10, 0), points[^1]);

        // 取樣點數是 16 的倍數 → 中間那個樣本剛好是 t=0.5。
        var mid = points[(points.Count - 1) / 2];
        Assert.Equal(5.0, mid.X, precision: 6);
        Assert.Equal(7.5, mid.Y, precision: 6);
    }

    /// <summary>節點向量長度不對（或非遞增）時退回 clamped 均勻節點，不丟例外。</summary>
    [Fact]
    public void 壞節點向量會退回clamped均勻節點()
    {
        var uniform = MapDxfSpline.Sample(Cubic, degree: 3, knots: null);
        var wrongLength = MapDxfSpline.Sample(Cubic, degree: 3, knots: [0, 1, 2]);
        var notAscending = MapDxfSpline.Sample(Cubic, degree: 3, knots: [0, 0, 0, 0, 1, 0, 1, 1, 1]);

        Assert.Equal(uniform, wrongLength);
        Assert.Equal(uniform, notAscending);
    }

    /// <summary>一次樣條（degree 1）就是控制點的折線，端點不變、取樣點都在控制點連線上。</summary>
    [Fact]
    public void 一次樣條是控制點的折線()
    {
        MapDxfPoint[] control = [new(0, 0), new(10, 0), new(10, 10)];

        var points = MapDxfSpline.Sample(control, degree: 1, knots: null);

        Assert.Equal(control[0], points[0]);
        Assert.Equal(control[^1], points[^1]);
        Assert.All(points, p => Assert.True(p.X is >= 0 and <= 10 && p.Y is >= 0 and <= 10));
    }

    /// <summary>取樣點數有上限（幾千個控制點的樣條不會吃光記憶體）。</summary>
    [Fact]
    public void 取樣點數有上限()
    {
        var control = Enumerable.Range(0, 400).Select(i => new MapDxfPoint(i, i % 7)).ToArray();

        var points = MapDxfSpline.Sample(control, degree: 3, knots: null);

        Assert.True(points.Count <= MapDxfSpline.MaxSamples);
    }

    /// <summary>SPLINE 會被解析成折線圖形，而且不再算「不支援」。</summary>
    [Fact]
    public void 解析SPLINE會變成折線而不是被跳過()
    {
        var spline = Entity(
            "SPLINE",
            (70, "0"), (71, "3"),
            (10, "0"), (20, "0"),
            (10, "0"), (20, "10"),
            (10, "10"), (20, "10"),
            (10, "10"), (20, "0"));

        var document = MapDxfParser.Parse(Drawing(spline));

        var polyline = Assert.IsType<MapDxfPolyline>(Assert.Single(document.Figures));
        Assert.False(polyline.Closed);
        Assert.Equal(new MapDxfPoint(0, 0), polyline.Points[0]);
        Assert.Equal(new MapDxfPoint(10, 0), polyline.Points[^1]);
        Assert.Equal(0, document.SkippedEntities);
    }

    /// <summary>只有 fit points（11／21）的 SPLINE 也能畫（手寫／轉檔的 DXF 常見）。</summary>
    [Fact]
    public void 只有fitpoints的樣條也能畫()
    {
        var spline = Entity(
            "SPLINE",
            (70, "0"), (71, "3"),
            (11, "0"), (21, "0"),
            (11, "5"), (21, "5"),
            (11, "10"), (21, "0"));

        var document = MapDxfParser.Parse(Drawing(spline));

        var polyline = Assert.IsType<MapDxfPolyline>(Assert.Single(document.Figures));
        Assert.True(polyline.Points.Count >= 2);
        Assert.Equal(new MapDxfPoint(0, 0), polyline.Points[0]);
        Assert.Equal(new MapDxfPoint(10, 0), polyline.Points[^1]);
    }

    /// <summary>控制點不足兩個的 SPLINE 要計入「不支援」而不是丟例外或畫出空折線。</summary>
    [Fact]
    public void 控制點不足的樣條會被計入跳過()
    {
        var spline = Entity("SPLINE", (70, "0"), (71, "3"), (10, "1"), (20, "1"));
        var line = Entity("LINE", (10, "0"), (20, "0"), (11, "5"), (21, "0"));

        var document = MapDxfParser.Parse(Drawing(spline, line));

        Assert.Single(document.Figures);
        Assert.Equal(1, document.SkippedEntities);
    }
}
