using System.Text.Json;

namespace HeliVMS.Shared;

/// <summary>地圖分區多邊形的一個頂點（比例座標 0..1，與 map_devices.x/y 同一座標系；§445）。</summary>
public readonly record struct MapZonePoint(double X, double Y);

/// <summary>
/// 地圖分區多邊形（§445，設計見 docs/ACCESS-IO-MAP.md §3.3）：解析 <c>map_zones.polygon_json</c>、
/// 點是否在區內（含邊界）、重心與標籤位置。純函式、不碰 UI。
/// </summary>
public static class MapZonePolygon
{
    /// <summary>邊界判定容差（比例座標；1e-9 等於零距離）。</summary>
    public const double BoundaryEpsilon = 1e-9;

    /// <summary>
    /// 解析 <c>[[x,y],...]</c> 的多邊形 JSON：至少 3 點、每點 2 個數字、座標必須在 0–1。
    /// 格式不合法回空清單（呼叫端據此略過該分區，不要畫出半個多邊形）。
    /// </summary>
    public static IReadOnlyList<MapZonePoint> Parse(string? polygonJson)
    {
        if (string.IsNullOrWhiteSpace(polygonJson))
        {
            return Array.Empty<MapZonePoint>();
        }

        try
        {
            using var doc = JsonDocument.Parse(polygonJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 3)
            {
                return Array.Empty<MapZonePoint>();
            }

            var points = new List<MapZonePoint>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 2)
                {
                    return Array.Empty<MapZonePoint>();
                }

                var coords = item.EnumerateArray().ToArray();
                if (coords[0].ValueKind != JsonValueKind.Number || coords[1].ValueKind != JsonValueKind.Number
                    || !coords[0].TryGetDouble(out var x) || !coords[1].TryGetDouble(out var y)
                    || x < 0 || x > 1 || y < 0 || y > 1)
                {
                    return Array.Empty<MapZonePoint>();
                }

                points.Add(new MapZonePoint(x, y));
            }

            return points;
        }
        catch (JsonException)
        {
            return Array.Empty<MapZonePoint>();
        }
    }

    /// <summary>點是否在多邊形內（含邊界）：射線法，邊界以 <see cref="BoundaryEpsilon"/> 判定。</summary>
    public static bool Contains(IReadOnlyList<MapZonePoint> polygon, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count < 3)
        {
            return false;
        }

        if (IsOnBoundary(polygon, x, y))
        {
            return true;
        }

        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var xi = polygon[i].X;
            var yi = polygon[i].Y;
            var xj = polygon[j].X;
            var yj = polygon[j].Y;
            var intersects = ((yi > y) != (yj > y))
                && (x < (xj - xi) * (y - yi) / (yj - yi) + xi);
            if (intersects)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>點是否落在多邊形邊界上（任一條邊的距離在容差內）。</summary>
    public static bool IsOnBoundary(IReadOnlyList<MapZonePoint> polygon, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count < 3)
        {
            return false;
        }

        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            if (DistanceToSegment(x, y, a.X, a.Y, b.X, b.Y) <= BoundaryEpsilon)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>多邊形重心（面積加權）；退化（面積為 0）時退回頂點平均；空清單回 (0,0)。</summary>
    public static MapZonePoint Centroid(IReadOnlyList<MapZonePoint> polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        if (polygon.Count == 0)
        {
            return new MapZonePoint(0, 0);
        }

        double twiceArea = 0, cx = 0, cy = 0;
        for (var i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var cross = a.X * b.Y - b.X * a.Y;
            twiceArea += cross;
            cx += (a.X + b.X) * cross;
            cy += (a.Y + b.Y) * cross;
        }

        if (Math.Abs(twiceArea) < 1e-12)
        {
            return new MapZonePoint(polygon.Average(p => p.X), polygon.Average(p => p.Y));
        }

        return new MapZonePoint(cx / (3 * twiceArea), cy / (3 * twiceArea));
    }

    /// <summary>標籤位置：與重心相同（保留獨立入口，日後可改成視覺重心而不影響呼叫端）。</summary>
    public static MapZonePoint LabelPosition(IReadOnlyList<MapZonePoint> polygon) => Centroid(polygon);

    /// <summary>點到線段的距離（比例座標）。</summary>
    public static double DistanceToSegment(double px, double py, double ax, double ay, double bx, double by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared < 1e-18)
        {
            return Math.Sqrt((px - ax) * (px - ax) + (py - ay) * (py - ay));
        }

        var t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / lengthSquared, 0, 1);
        var qx = ax + t * dx;
        var qy = ay + t * dy;
        return Math.Sqrt((px - qx) * (px - qx) + (py - qy) * (py - qy));
    }
}
