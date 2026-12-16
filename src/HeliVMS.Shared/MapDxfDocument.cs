using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>DXF 圖面座標（圖面單位、Y 向上；與畫面座標相反）。</summary>
public readonly record struct MapDxfPoint(double X, double Y);

/// <summary>DXF 圖面的邊界（圖面單位）。</summary>
public readonly record struct MapDxfBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;

    public double Height => MaxY - MinY;

    public bool IsFinite =>
        double.IsFinite(MinX) && double.IsFinite(MinY) && double.IsFinite(MaxX) && double.IsFinite(MaxY);

    /// <summary>
    /// 把退化的邊界撐開成有面積的矩形（單一條水平或垂直線、單一點）。
    /// </summary>
    /// <remarks>
    /// 投影時寬或高為 0 會讓「每單位幾個像素」變成無限大，整張圖不是空白就是被裁掉；
    /// 沿著退化軸<b>對稱</b>撐開才不會讓原本的線條貼在圖片邊緣。
    /// </remarks>
    public static MapDxfBounds Normalized(MapDxfBounds bounds)
    {
        if (!bounds.IsFinite)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "DXF 邊界必須是有限數值。");
        }

        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 && height <= 0)
        {
            return new MapDxfBounds(bounds.MinX, bounds.MinY, bounds.MinX + 1, bounds.MinY + 1);
        }

        if (width <= 0)
        {
            var half = height / 2;
            return new MapDxfBounds(bounds.MinX - half, bounds.MinY, bounds.MaxX + half, bounds.MaxY);
        }

        if (height <= 0)
        {
            var half = width / 2;
            return new MapDxfBounds(bounds.MinX, bounds.MinY - half, bounds.MaxX, bounds.MaxY + half);
        }

        return bounds;
    }
}

/// <summary>DXF 裡可以畫出來的一個圖形（座標已展開圖塊插入變換）。</summary>
public abstract record MapDxfFigure;

/// <summary>折線；<paramref name="Closed"/> 為真時最後一點會接回第一點。</summary>
public sealed record MapDxfPolyline(IReadOnlyList<MapDxfPoint> Points, bool Closed) : MapDxfFigure;

/// <summary>圓（圖面單位）。</summary>
public sealed record MapDxfCircle(MapDxfPoint Center, double Radius) : MapDxfFigure;

/// <summary>圓弧；角度以度為單位、0°＝正右、<b>逆時針</b>由 <paramref name="StartDegrees"/> 掃到 <paramref name="EndDegrees"/>。</summary>
public sealed record MapDxfArc(
    MapDxfPoint Center,
    double Radius,
    double StartDegrees,
    double EndDegrees) : MapDxfFigure;

/// <summary>
/// 文字（<c>TEXT</c>／<c>MTEXT</c>）：錨點、字高（圖面單位）、旋轉角、對齊方式與文字內容。
/// 只畫 ASCII（5×7 點陣字型）；中文等非 ASCII 字元略過（沒有可用的點陣字型）。
/// </summary>
/// <param name="Position">錨點（圖面單位）。預設是左下角；<paramref name="HorizontalAlign"/>／<paramref name="VerticalAlign"/> 非 0 時依對齊方式對齊到這裡。</param>
/// <param name="Height">字高（圖面單位）。</param>
/// <param name="RotationDegrees">旋轉角（度，逆時針）。</param>
/// <param name="Text">文字內容（MTEXT 的格式碼已清掉；<c>\P</c> 換行保留為 <c>\n</c>）。</param>
/// <param name="HorizontalAlign">TEXT 群組碼 72：0 靠左、1 置中、2 靠右、4 正中（其他值視同 0）。</param>
/// <param name="VerticalAlign">TEXT 群組碼 73：0 基線、1 底部、2 居中、3 頂部（其他值視同 0）。</param>
public sealed record MapDxfText(
    MapDxfPoint Position,
    double Height,
    double RotationDegrees,
    string Text,
    int HorizontalAlign = 0,
    int VerticalAlign = 0) : MapDxfFigure;

/// <summary>
/// 剖面線（<c>HATCH</c>）：一條或多條邊界迴圈；<paramref name="Solid"/> 為真時整塊填滿墨色，
/// 否則只畫邊界（圖案線不畫）。
/// </summary>
/// <param name="Loops">邊界迴圈（每條至少 3 點，座標已展開圖塊插入變換）。</param>
/// <param name="Solid">DXF 群組碼 70 bit 0：實心填滿。</param>
public sealed record MapDxfHatch(IReadOnlyList<IReadOnlyList<MapDxfPoint>> Loops, bool Solid) : MapDxfFigure;

/// <summary>
/// 一份解析完成的 DXF（只保留可繪製的線、聚合線、圓、弧、樣條與剖面線）。
/// </summary>
/// <param name="Figures">已展開圖塊插入的圖形。</param>
/// <param name="Bounds">圖形實際佔用的邊界（已撐開退化軸）。</param>
/// <param name="InsUnits">DXF <c>$INSUNITS</c> 原值；0＝未宣告、其餘見 <see cref="MapDxfUnits"/>。</param>
/// <param name="SkippedEntities">不支援而未繪製的圖形數（文字、剖面線、樣條曲線…）。</param>
public sealed record MapDxfDocument(
    IReadOnlyList<MapDxfFigure> Figures,
    MapDxfBounds Bounds,
    int InsUnits,
    int SkippedEntities)
{
    /// <summary>一個圖面單位等於幾公尺；DXF 未宣告單位時為 <see langword="null"/>。</summary>
    public double? MetersPerUnit => MapDxfUnits.MetersPerUnit(InsUnits);
}

/// <summary>
/// DXF 長度單位換算（<c>$INSUNITS</c>）。
/// </summary>
/// <remarks>
/// 代碼依 DXF 規格：1 英吋、2 英呎、4 公釐、5 公分、6 公尺、7 公里……21–24 是美制測量
/// （US survey）單位。沒宣告（0）或落在規格外的代碼回 <see langword="null"/>——
/// 「不知道」與「公尺」是兩件事，猜成公尺會讓比例尺錯一個數量級，而畫面上完全看不出來。
/// </remarks>
public static class MapDxfUnits
{
    public static double? MetersPerUnit(int insUnits) => insUnits switch
    {
        0 => null,
        1 => 0.0254,
        2 => 0.3048,
        3 => 1609.344,
        4 => 0.001,
        5 => 0.01,
        6 => 1.0,
        7 => 1000.0,
        8 => 0.0254e-6,
        9 => 0.0000254,
        10 => 0.9144,
        11 => 1e-10,
        12 => 1e-9,
        13 => 1e-6,
        14 => 0.1,
        15 => 10.0,
        16 => 100.0,
        17 => 1e9,
        18 => 149_597_870_700.0,
        19 => 9.4607304725808e15,
        20 => 3.0856775814913673e16,
        21 => 1200.0 / 3937.0,
        22 => 100.0 / 3937.0,
        23 => 3600.0 / 3937.0,
        24 => 5280.0 * 3600.0 / 3937.0,
        _ => null,
    };
}

/// <summary>
/// 把 DXF 圖面邊界投影到點陣圖的換算（純函式，測試不需 UI）。
/// </summary>
/// <remarks>
/// <para>
/// Y 軸必須翻轉：DXF 的 Y 向上、圖片的 Y 向下。翻轉只改方向不改形狀，所以平面圖在畫面上
/// 的方位與 CAD 裡看到的一致；<b>不要</b>為了「看起來一樣」再翻回去，那會讓整張圖上下顛倒。
/// </para>
/// <para>
/// 圖片尺寸是由邊界推出來的（長邊固定 <see cref="DefaultMaxPixels"/>），因此圖釘的 0..1
/// 比例座標與比例尺在 DXF 與 PNG 兩條路徑上是同一個口徑：換了圖片解析度，圖釘仍貼在
/// 同一面牆上。
/// </para>
/// </remarks>
public sealed record MapDxfProjection(
    int Width,
    int Height,
    double PixelsPerUnit,
    double PaddingPixels,
    MapDxfBounds Bounds)
{
    public const int DefaultMaxPixels = 2048;
    public const double DefaultPaddingPixels = 8;

    public static MapDxfProjection Create(
        MapDxfBounds bounds,
        int maxPixels = DefaultMaxPixels,
        double paddingPixels = DefaultPaddingPixels)
    {
        if (maxPixels < 64)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPixels), "輸出圖片至少要 64 像素。");
        }

        if (paddingPixels < 0 || !double.IsFinite(paddingPixels))
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPixels), "留白必須是非負的有限數值。");
        }

        var usable = maxPixels - (2 * paddingPixels);
        if (usable < 16)
        {
            throw new ArgumentOutOfRangeException(nameof(paddingPixels), "留白吃掉了整個輸出寬度。");
        }

        var normalized = MapDxfBounds.Normalized(bounds);
        var pixelsPerUnit = usable / Math.Max(normalized.Width, normalized.Height);
        var width = Math.Max(1, (int)Math.Ceiling((normalized.Width * pixelsPerUnit) + (2 * paddingPixels)));
        var height = Math.Max(1, (int)Math.Ceiling((normalized.Height * pixelsPerUnit) + (2 * paddingPixels)));
        return new MapDxfProjection(width, height, pixelsPerUnit, paddingPixels, normalized);
    }

    /// <summary>圖面 X → 圖片像素 X（左緣為 0）。</summary>
    public double XToPixel(double x) => ((x - Bounds.MinX) * PixelsPerUnit) + PaddingPixels;

    /// <summary>圖面 Y → 圖片像素 Y（上緣為 0；DXF 的 Y 向上，這裡翻轉）。</summary>
    public double YToPixel(double y) => ((Bounds.MaxY - y) * PixelsPerUnit) + PaddingPixels;

    /// <summary>每個像素代表幾公尺；DXF 未宣告單位時為 <see langword="null"/>。</summary>
    public double? MetersPerPixel(int insUnits)
        => MapDxfUnits.MetersPerUnit(insUnits) is { } metersPerUnit
            ? metersPerUnit / PixelsPerUnit
            : null;
}

/// <summary>DXF 無法解析時丟出的例外（訊息可直接放進操作員看得到的提示）。</summary>
public sealed class MapDxfException : Exception
{
    public MapDxfException(string message, int lineNumber = 0)
        : base(message)
    {
        LineNumber = lineNumber;
    }

    /// <summary>出錯的行號（1 起算；0＝與特定行無關）。</summary>
    public int LineNumber { get; }
}

internal static class MapDxfNumbers
{
    /// <summary>DXF 的數值一律是 invariant culture（小數點），不要用系統地區設定。</summary>
    public static bool TryParse(string text, out double value)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public static bool TryParseInt(string text, out int value)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
}
