using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// DXF 匯入的解析與邊界（<see cref="MapDxfParser"/>、<see cref="MapDxfProjection"/>）。
///
/// <para>
/// 地圖編輯器的「上傳平面圖」除了 PNG/JPG 也吃 DXF，而 DXF 解析壞掉的形狀只有兩種：
/// 整份匯入失敗（至少看得到錯誤），或<b>成功但缺少圖塊裡的門窗</b>——後者操作員只會說
/// 「匯進來的圖空空的」，沒有任何日誌。這裡釘住的正是後者：圖塊展開、旋轉縮放、鏡射、
/// 弧形邊界與單位換算。
/// </para>
/// </summary>
public sealed class MapDxfParserTests
{
    private static string G(int code, string value) => $"{code}\n{value}\n";

    private static string Entity(string type, params (int Code, string Value)[] values)
        => G(0, type) + string.Concat(values.Select(v => G(v.Code, v.Value)));

    private static string Section(string name, params string[] records)
        => G(0, "SECTION") + G(2, name) + string.Concat(records) + G(0, "ENDSEC");

    private static string Drawing(params string[] entities)
        => Section("ENTITIES", entities) + G(0, "EOF");

    private static string Line(double x1, double y1, double x2, double y2)
        => Entity("LINE", (10, F(x1)), (20, F(y1)), (11, F(x2)), (21, F(y2)));

    private static string F(double value) => value.ToString("0.################", System.Globalization.CultureInfo.InvariantCulture);

    private static MapDxfPolyline SinglePolyline(MapDxfDocument document)
        => Assert.IsType<MapDxfPolyline>(Assert.Single(document.Figures));

    // ── 基本圖形 ────────────────────────────────────────────────────────────────

    /// <summary>LINE 的兩個端點會被保留成兩點折線；這是所有建築圖外牆的來源。</summary>
    [Fact]
    public void 線段的兩個端點會成為折線()
    {
        var document = MapDxfParser.Parse(Drawing(Line(0, 0, 10, 5)));

        var polyline = SinglePolyline(document);
        Assert.False(polyline.Closed);
        Assert.Equal(2, polyline.Points.Count);
        Assert.Equal(new MapDxfPoint(0, 0), polyline.Points[0]);
        Assert.Equal(new MapDxfPoint(10, 5), polyline.Points[1]);
    }

    /// <summary>LWPOLYLINE 的閉合位元（70 的 bit 0）要沿用到輸出，否則房間會少一面牆。</summary>
    [Fact]
    public void 聚合線的閉合旗標會被保留()
    {
        var closed = MapDxfParser.Parse(Drawing(Entity("LWPOLYLINE",
            (90, "4"), (70, "1"),
            (10, "0"), (20, "0"),
            (10, "10"), (20, "0"),
            (10, "10"), (20, "10"),
            (10, "0"), (20, "10"))));

        var polyline = SinglePolyline(closed);
        Assert.True(polyline.Closed);
        Assert.Equal(4, polyline.Points.Count);
    }

    /// <summary>
    /// 聚合線的 bulge（圓弧段）展開成圓弧，不再以弦線近似（2026-12-15 補）。
    /// </summary>
    /// <remarks>
    /// 舊版刻意把 bulge 當直線（弦線）近似；結果門的開啟弧、圓角、車道轉彎全部變成尖角，
    /// 而圖面看起來「沒有壞」。展開本身在 <see cref="MapDxfBulge"/>，這條只釘解析器有接上。
    /// </remarks>
    [Fact]
    public void 聚合線的凸度會展開成圓弧()
    {
        var document = MapDxfParser.Parse(Drawing(Entity("LWPOLYLINE",
            (90, "2"), (70, "0"),
            (10, "0"), (20, "0"), (42, "1"),
            (10, "10"), (20, "0"))));

        var polyline = SinglePolyline(document);
        Assert.True(polyline.Points.Count > 2, "bulge=1 是半圓，要展開成多點");
        Assert.Contains(polyline.Points, p => Math.Abs(p.X - 5) < 0.01 && Math.Abs(p.Y + 5) < 0.01);
    }

    /// <summary>圓與弧要納入邊界；否則一張只有弧線的圖會匯入成空白圖片。</summary>
    [Fact]
    public void 圓與弧會納入邊界()
    {
        var document = MapDxfParser.Parse(Drawing(
            Entity("CIRCLE", (10, "50"), (20, "50"), (40, "10")),
            Entity("ARC", (10, "0"), (20, "0"), (40, "20"), (50, "0"), (51, "90"))));

        Assert.Equal(0, document.Bounds.MinX, 6);
        Assert.Equal(0, document.Bounds.MinY, 6);
        Assert.Equal(60, document.Bounds.MaxX, 6);
        Assert.Equal(60, document.Bounds.MaxY, 6);
        Assert.Equal(2, document.Figures.Count);
    }

    /// <summary>
    /// 弧的邊界不能只取兩端點：45°→135° 的弧，最高的地方在 90°，只取端點會少掉 2.93 公尺，
    /// 圖片會被裁掉，圖釘位置跟著偏。
    /// </summary>
    [Fact]
    public void 弧的邊界包含掃過的象限極值()
    {
        var document = MapDxfParser.Parse(Drawing(
            Entity("ARC", (10, "0"), (20, "0"), (40, "10"), (50, "45"), (51, "135"))));

        Assert.Equal(10, document.Bounds.MaxY, 6);
        Assert.Equal(10 * Math.Cos(45 * Math.PI / 180), document.Bounds.MaxX, 6);
    }

    /// <summary>
    /// 跨過 0° 的弧（350°→10°）只能掃 20°，不能因為迄角小於起角就當成整圈——
    /// 那會讓邊界多出一整圈，整張圖縮成一個小點。
    /// </summary>
    [Fact]
    public void 跨過零度的弧只掃過那一小段()
    {
        var document = MapDxfParser.Parse(Drawing(
            Entity("ARC", (10, "0"), (20, "0"), (40, "10"), (50, "350"), (51, "10")),
            Line(0, 0, 0, 0)));

        Assert.Equal(10, document.Bounds.MaxX, 6);
        Assert.Equal(10 * Math.Sin(10 * Math.PI / 180), document.Bounds.MaxY, 6);
        Assert.True(document.Bounds.MinY < 0);
    }

    // ── 圖塊 ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 圖塊（BLOCK）＋插入（INSERT）要展開並套用旋轉與等比例縮放。
    /// 建築圖的門、窗、柱幾乎都是圖塊；忽略它會得到一張只剩外牆的空圖。
    /// </summary>
    [Fact]
    public void 圖塊插入會展開並套用旋轉與縮放()
    {
        var text = Section("BLOCKS",
                G(0, "BLOCK"), G(2, "P"), G(10, "0"), G(20, "0"), G(70, "0"),
                G(0, "LWPOLYLINE"), G(90, "2"), G(70, "0"),
                G(10, "0"), G(20, "0"), G(10, "1"), G(20, "0"),
                G(0, "ENDBLK"))
            + Section("ENTITIES",
                Entity("INSERT", (2, "P"), (10, "10"), (20, "10"), (41, "2"), (42, "2"), (50, "90")))
            + G(0, "EOF");

        var document = MapDxfParser.Parse(text);

        var polyline = SinglePolyline(document);
        Assert.Equal(10, polyline.Points[0].X, 9);
        Assert.Equal(10, polyline.Points[0].Y, 9);
        Assert.Equal(10, polyline.Points[1].X, 9);
        Assert.Equal(12, polyline.Points[1].Y, 9);
    }

    /// <summary>
    /// 找不到圖塊的 INSERT 要跳過並計數，不能讓整份匯入失敗：一張圖只要有一個圖塊定義被
    /// 外部參考（XREF）帶走，其他牆線仍然值得匯入。
    /// </summary>
    [Fact]
    public void 找不到圖塊時跳過而不是失敗()
    {
        var document = MapDxfParser.Parse(Drawing(
            Entity("INSERT", (2, "不存在"), (10, "0"), (20, "0")),
            Line(0, 0, 10, 0)));

        Assert.Single(document.Figures);
        Assert.Equal(1, document.SkippedEntities);
    }

    /// <summary>
    /// 圖塊互相插入造成的遞迴要被擋下（A 插 B、B 插 A）。展開會無限遞迴，症狀是匯入卡死。
    /// </summary>
    [Fact]
    public void 圖塊遞迴插入不會無限展開()
    {
        var text = Section("BLOCKS",
                G(0, "BLOCK"), G(2, "A"), G(10, "0"), G(20, "0"),
                G(0, "INSERT"), G(2, "B"), G(10, "0"), G(20, "0"),
                G(0, "ENDBLK"),
                G(0, "BLOCK"), G(2, "B"), G(10, "0"), G(20, "0"),
                G(0, "INSERT"), G(2, "A"), G(10, "0"), G(20, "0"),
                G(0, "ENDBLK"))
            + Section("ENTITIES",
                Entity("INSERT", (2, "A"), (10, "0"), (20, "0")),
                Line(0, 0, 10, 0))
            + G(0, "EOF");

        var document = MapDxfParser.Parse(text);

        Assert.Single(document.Figures);
        Assert.True(document.SkippedEntities >= 1);
    }

    /// <summary>
    /// 鏡射的圖塊插入要保留弧的方向：鏡射會把逆時針掃描反過來，只交換端點而不改方向
    /// 會讓圓弧畫到另一側（看起來像門開錯邊）。
    /// </summary>
    [Fact]
    public void 鏡射圖塊的弧會保留掃描方向()
    {
        var text = Section("BLOCKS",
                G(0, "BLOCK"), G(2, "A"), G(10, "0"), G(20, "0"),
                G(0, "ARC"), G(10, "1"), G(20, "0"), G(40, "1"), G(50, "0"), G(51, "90"),
                G(0, "ENDBLK"))
            + Section("ENTITIES",
                Entity("INSERT", (2, "A"), (10, "0"), (20, "0"), (41, "-1"), (42, "1")))
            + G(0, "EOF");

        var document = MapDxfParser.Parse(text);

        var arc = Assert.IsType<MapDxfArc>(Assert.Single(document.Figures));
        // 對 y 軸鏡射：圓心 (1,0) → (-1,0)。第一象限的 0°→90° 弧會落在第二象限，
        // 以 DXF 的逆時針口徑表示就是 90°→180°（掃 90°）。
        Assert.Equal(-1, arc.Center.X, 9);
        Assert.Equal(90, ((arc.StartDegrees % 360) + 360) % 360, 6);
        Assert.Equal(180, ((arc.EndDegrees % 360) + 360) % 360, 6);
    }

    // ── 單位與邊界 ──────────────────────────────────────────────────────────────

    /// <summary>
    /// $INSUNITS 要換算成「每個圖面單位幾公尺」。公釐（4）與公尺（6）差一千倍；猜錯的話
    /// 比例尺會讓扇形半徑是好幾公里或幾公分，而畫面上完全看不出來。
    /// </summary>
    [Theory]
    [InlineData(0, null)]
    [InlineData(4, 0.001)]
    [InlineData(5, 0.01)]
    [InlineData(6, 1.0)]
    [InlineData(1, 0.0254)]
    [InlineData(999, null)]
    public void 單位宣告換算成每單位公尺(int insUnits, double? expected)
    {
        var text = Section("HEADER", G(9, "$INSUNITS"), G(70, insUnits.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            + Section("ENTITIES", Line(0, 0, 10, 0))
            + G(0, "EOF");

        var document = MapDxfParser.Parse(text);

        Assert.Equal(expected, document.MetersPerUnit);
    }

    /// <summary>沒有宣告單位時比例尺必須是「未標定」，不能悄悄當成公尺。</summary>
    [Fact]
    public void 沒有宣告單位時比例尺未標定()
    {
        var document = MapDxfParser.Parse(Drawing(Line(0, 0, 10, 0)));

        Assert.Equal(0, document.InsUnits);
        Assert.Null(document.MetersPerUnit);
    }

    /// <summary>
    /// 只有一條水平線時 Y 方向的邊界是 0：投影時會除以 0 得到無限大的比例尺。
    /// 邊界要沿著退化軸對稱撐開，線條才不會貼在圖片邊緣被裁掉。
    /// </summary>
    [Fact]
    public void 退化的邊界會被撐開成有面積的矩形()
    {
        var document = MapDxfParser.Parse(Drawing(Line(0, 0, 10, 0)));
        var projection = MapDxfProjection.Create(document.Bounds);

        Assert.Equal(10, document.Bounds.Width, 6);
        Assert.Equal(10, document.Bounds.Height, 6);
        Assert.True(projection.Width > 0);
        Assert.True(projection.Height > 0);
        Assert.True(double.IsFinite(projection.PixelsPerUnit));
    }

    /// <summary>投影的長邊剛好等於輸出上限，短邊按比例，兩側各留固定的白邊。</summary>
    [Fact]
    public void 投影的長邊剛好等於輸出上限()
    {
        var projection = MapDxfProjection.Create(new MapDxfBounds(0, 0, 10, 5));

        Assert.Equal(MapDxfProjection.DefaultMaxPixels, projection.Width);
        Assert.Equal(1016 + (2 * MapDxfProjection.DefaultPaddingPixels), projection.Height, 6);
        Assert.Equal(MapDxfProjection.DefaultPaddingPixels, projection.XToPixel(0), 6);
        Assert.Equal(MapDxfProjection.DefaultPaddingPixels, projection.YToPixel(5), 6);
        Assert.Equal(projection.Height - MapDxfProjection.DefaultPaddingPixels, projection.YToPixel(0), 6);
    }

    /// <summary>
    /// 圖片尺寸與「每像素幾公尺」要一致：比例尺是扇形半徑的唯一依據，
    /// 換了輸出解析度（2048 → 1024）時每像素公尺必須剛好加倍。
    /// </summary>
    [Fact]
    public void 每個像素的公尺數隨輸出解析度換算()
    {
        var bounds = new MapDxfBounds(0, 0, 1000, 1000);
        var large = MapDxfProjection.Create(bounds, maxPixels: 2048);
        var small = MapDxfProjection.Create(bounds, maxPixels: 1024);

        // 2048 時可用寬度 2032 px、1024 時 1008 px；公釐來源所以每個圖面單位 0.001 公尺。
        Assert.Equal(0.001 / (2032.0 / 1000.0), large.MetersPerPixel(4)!.Value, 12);
        Assert.Equal(0.001 / (1008.0 / 1000.0), small.MetersPerPixel(4)!.Value, 12);
    }

    // ── 錯誤與限制 ──────────────────────────────────────────────────────────────

    /// <summary>
    /// 二進位 DXF 要給出「請另存 ASCII」這種可執行的指示，而不是一句「群組碼不是整數」。
    /// </summary>
    [Fact]
    public void 二進位DXF會被擋下並說明要另存ASCII()
    {
        var error = Assert.Throws<MapDxfException>(() => MapDxfParser.Parse("AutoCAD Binary DXF\r\n\u001a\0"));

        Assert.Contains("二進位", error.Message);
        Assert.Equal(1, error.LineNumber);
    }

    /// <summary>檔案被截斷時要指出哪一行，否則操作員只能重新匯出整個檔案碰運氣。</summary>
    [Fact]
    public void 檔案被截斷時會指出行號()
    {
        var error = Assert.Throws<MapDxfException>(() => MapDxfParser.Parse("0\nSECTION\n2"));

        Assert.Equal(3, error.LineNumber);
        Assert.Contains("截斷", error.Message);
    }

    /// <summary>群組碼不是整數時要報出那一行，而不是「索引超出範圍」。</summary>
    [Fact]
    public void 群組碼不是整數時會報出那一行()
    {
        var error = Assert.Throws<MapDxfException>(() => MapDxfParser.Parse("hello\nworld\n"));

        Assert.Equal(1, error.LineNumber);
        Assert.Contains("不是整數", error.Message);
    }

    /// <summary>
    /// 只有文字與剖面線的檔案沒有任何可畫的線，要明白說「找不到可繪製的圖形」；
    /// 匯入一張空白圖片比匯入失敗更難查。
    /// </summary>
    [Fact]
    public void 沒有可繪製圖形時會說明原因()
    {
        var document = Drawing(
            Entity("TEXT", (10, "0"), (20, "0"), (1, "大門")),
            Entity("HATCH", (10, "0"), (20, "0")));

        var error = Assert.Throws<MapDxfException>(() => MapDxfParser.Parse(document));

        Assert.Contains("找不到可繪製", error.Message);
    }

    /// <summary>不支援的圖形只計數、不中斷：一張圖裡有文字標註是常態。</summary>
    [Fact]
    public void 不支援的圖形只計數不會讓整份失敗()
    {
        var document = MapDxfParser.Parse(Drawing(
            Entity("TEXT", (10, "0"), (20, "0"), (1, "大門")),
            Line(0, 0, 10, 0),
            Entity("HATCH", (10, "0"), (20, "0"))));

        Assert.Single(document.Figures);
        Assert.Equal(2, document.SkippedEntities);
    }
}
