namespace HeliVMS.Shared;

/// <summary>
/// 聚合線的 <c>bulge</c>（群組碼 42）展開：把「頂點＋弧段」換成折線（1-3 殘留）。
/// </summary>
/// <remarks>
/// <para>
/// DXF 的 <c>bulge</c> 是 <c>tan(θ/4)</c>（θ＝這一段圓弧的夾角）：<b>正＝逆時針、負＝順時針、
/// 0＝直線</b>，作用在「這一點到下一個頂點」這一段；封閉聚合線的最後一點也管回第一點那一段。
/// 以前一律當成直線（弦線），於是門的開啟弧、圓角、車道轉彎全被畫成直線——圖面看起來像
/// 沒問題，只是所有圓角都變成尖角。
/// </para>
/// <para>
/// 展開用的是解析解（圓心在弦的中垂線上、距中點 <c>r·cos(θ/2)</c>），每 5° 一段、上限 256 段：
/// 與圓／弧的弦線逼近同一個精度級別（投影後不到一個像素）。
/// </para>
/// </remarks>
public static class MapDxfBulge
{
    /// <summary>每段圓弧的取樣角度（度）。</summary>
    public const double SegmentDegrees = 5;

    /// <summary>單一弧段的取樣段數上限。</summary>
    public const int MaxSegmentsPerArc = 256;

    /// <summary>
    /// 把頂點與每點的 bulge 展開成折線（端點保留；直線段不插點；弧段插中間點）。
    /// </summary>
    /// <param name="vertices">聚合線頂點（至少兩個才有意義）。</param>
    /// <param name="bulges">
    /// 每點的 bulge（與 <paramref name="vertices"/> 等長；不足視為 0）。
    /// 第 i 個作用在第 i → i+1 段；<paramref name="closed"/> 時最後一個作用在最後 → 第一點。
    /// </param>
    /// <param name="closed">封閉聚合線（最後一段要接回第一點）。</param>
    public static IReadOnlyList<MapDxfPoint> Expand(
        IReadOnlyList<MapDxfPoint> vertices,
        IReadOnlyList<double>? bulges,
        bool closed)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        if (vertices.Count < 2)
        {
            return [.. vertices];
        }

        var result = new List<MapDxfPoint>(vertices.Count * 2);
        for (var i = 0; i < vertices.Count; i++)
        {
            var from = vertices[i];
            result.Add(from);
            var last = i == vertices.Count - 1;
            if (last && !closed)
            {
                break;
            }

            var bulge = bulges is not null && i < bulges.Count && double.IsFinite(bulges[i]) ? bulges[i] : 0;
            if (Math.Abs(bulge) < 1e-9)
            {
                continue;
            }

            AppendArc(result, from, vertices[(i + 1) % vertices.Count], bulge);
        }

        return result;
    }

    /// <summary>把 from → to 這一段的圓弧中間點加進 <paramref name="result"/>（不含兩端）。</summary>
    private static void AppendArc(List<MapDxfPoint> result, MapDxfPoint from, MapDxfPoint to, double bulge)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var chord = Math.Sqrt((dx * dx) + (dy * dy));
        if (chord <= 1e-12)
        {
            return;
        }

        // θ＝4·atan(bulge)，有號（正＝逆時針）。
        var theta = 4 * Math.Atan(bulge);
        var half = theta / 2;
        var sinHalf = Math.Sin(half);
        if (Math.Abs(sinHalf) < 1e-12)
        {
            return;
        }

        var radius = chord / (2 * sinHalf);      // 有號半徑
        var centerOffset = radius * Math.Cos(half);   // 圓心到弦中點（正＝弦的左側）
        var midX = (from.X + to.X) / 2;
        var midY = (from.Y + to.Y) / 2;
        var leftX = -dy / chord;
        var leftY = dx / chord;
        var cx = midX + (leftX * centerOffset);
        var cy = midY + (leftY * centerOffset);
        var r = Math.Abs(radius);

        var startAngle = Math.Atan2(from.Y - cy, from.X - cx);
        var degrees = Math.Abs(theta) * 180 / Math.PI;
        var segments = Math.Clamp((int)Math.Ceiling(degrees / SegmentDegrees), 2, MaxSegmentsPerArc);
        for (var s = 1; s < segments; s++)
        {
            var angle = startAngle + (theta * s / segments);
            result.Add(new MapDxfPoint(cx + (r * Math.Cos(angle)), cy + (r * Math.Sin(angle))));
        }
    }
}
