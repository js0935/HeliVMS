namespace HeliVMS.Shared;

/// <summary>
/// DXF <c>SPLINE</c> 的取樣：B 樣條（de Boor）→ 折線，交給既有的折線路徑畫（1-3 殘留）。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼取樣成折線而不是新增一種圖形型別：`MapDxfRasterizer` 只認折線、圓與弧三種；
/// 樣條在 DXF 裡只是「另一種曲線的定義」，畫到點陣圖上本來就是折線（CAD 也是這樣顯示的）。
/// 取樣後段數有上限（<see cref="MaxSamples"/>），避免一條幾千個控制點的樣條吃光記憶體。
/// </para>
/// <para>
/// 節點向量（群組碼 40）常常缺或長度不對（手寫／轉檔的 DXF 都有）：長度不等於
/// <c>控制點數 + 次數 + 1</c> 或不是遞增時，改用 clamped uniform 節點向量，
/// 而不是丟例外讓整張圖匯不進來——座標軸上少一條曲線比整張圖匯入失敗好。
/// </para>
/// </remarks>
public static class MapDxfSpline
{
    /// <summary>每一段（相鄰兩個節點之間）取幾個樣本點。</summary>
    public const int DefaultSamplesPerSpan = 16;

    /// <summary>取樣點數上限（含頭尾）。</summary>
    public const int MaxSamples = 2048;

    /// <summary>
    /// 把控制點與次數取樣成折線點（至少兩個點才回傳；其餘情況原樣回控制點）。
    /// </summary>
    /// <param name="controlPoints">控制點（DXF 群組碼 10／20）。</param>
    /// <param name="degree">次數（群組碼 71；1＝直線、3＝三次曲線）。</param>
    /// <param name="knots">節點向量（群組碼 40）；null／長度不對時用 clamped uniform。</param>
    /// <param name="samplesPerSpan">每段樣本數；非法值退回 <see cref="DefaultSamplesPerSpan"/>。</param>
    public static IReadOnlyList<MapDxfPoint> Sample(
        IReadOnlyList<MapDxfPoint> controlPoints,
        int degree,
        IReadOnlyList<double>? knots,
        int samplesPerSpan = DefaultSamplesPerSpan)
    {
        ArgumentNullException.ThrowIfNull(controlPoints);

        if (controlPoints.Count < 2)
        {
            return [.. controlPoints];
        }

        var n = controlPoints.Count;
        var p = Math.Clamp(degree < 1 ? 1 : degree, 1, n - 1);
        var perSpan = samplesPerSpan is > 0 and <= 256 ? samplesPerSpan : DefaultSamplesPerSpan;
        var k = ResolveKnots(n, p, knots);

        var u0 = k[p];
        var u1 = k[n];
        if (!(u1 > u0))
        {
            return [.. controlPoints];
        }

        var spans = Math.Max(1, n - p);
        var count = Math.Clamp(spans * perSpan, 1, MaxSamples - 1);
        var points = new List<MapDxfPoint>(count + 1);
        for (var i = 0; i <= count; i++)
        {
            // 最後一點取 u1 的極限：de Boor 在 u1 上用「>= 上界就往下一段」會落到最後一段，
            // 直接夾在 u1 前一個浮點誤差內，避免取到控制點範圍外的值。
            var t = i == count ? Math.BitDecrement(u1) : u0 + ((u1 - u0) * i / count);
            points.Add(Evaluate(controlPoints, p, k, t));
        }

        // 取樣後頭尾應該是第一個／最後一個控制點（clamped）；補上避免浮點誤差讓端點差一格。
        if (k[p] == 0 && k[n] == 1)
        {
            points[0] = controlPoints[0];
            points[^1] = controlPoints[^1];
        }

        return points;
    }

    /// <summary>
    /// 節點向量：長度必須是 <c>控制點數 + 次數 + 1</c> 且遞增（非遞減），否則建 clamped uniform。
    /// </summary>
    private static double[] ResolveKnots(int n, int p, IReadOnlyList<double>? knots)
    {
        var needed = n + p + 1;
        if (knots is not null && knots.Count == needed)
        {
            var ok = true;
            for (var i = 1; i < knots.Count; i++)
            {
                if (double.IsNaN(knots[i]) || double.IsInfinity(knots[i]) || knots[i] < knots[i - 1])
                {
                    ok = false;
                    break;
                }
            }

            if (ok)
            {
                return [.. knots];
            }
        }

        var built = new double[needed];
        for (var i = 0; i < needed; i++)
        {
            if (i <= p)
            {
                built[i] = 0;
            }
            else if (i >= n)
            {
                built[i] = 1;
            }
            else
            {
                built[i] = (double)(i - p) / (n - p);
            }
        }

        return built;
    }

    /// <summary>de Boor：在參數 <paramref name="t"/> 求 B 樣條上的點。</summary>
    private static MapDxfPoint Evaluate(IReadOnlyList<MapDxfPoint> control, int p, double[] k, double t)
    {
        var n = control.Count;
        var span = p;
        while (span < n - 1 && t >= k[span + 1])
        {
            span++;
        }

        var d = new MapDxfPoint[p + 1];
        for (var j = 0; j <= p; j++)
        {
            d[j] = control[span - p + j];
        }

        for (var r = 1; r <= p; r++)
        {
            for (var j = p; j >= r; j--)
            {
                var left = k[span - p + j];
                var right = k[span + 1 + j - r];
                var denom = right - left;
                var alpha = denom <= 0 ? 0 : (t - left) / denom;
                d[j] = new MapDxfPoint(
                    ((1 - alpha) * d[j - 1].X) + (alpha * d[j].X),
                    ((1 - alpha) * d[j - 1].Y) + (alpha * d[j].Y));
            }
        }

        return d[p];
    }
}
