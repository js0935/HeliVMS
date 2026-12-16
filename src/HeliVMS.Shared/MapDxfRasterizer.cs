namespace HeliVMS.Shared;

/// <summary>
/// DXF 匯入後的點陣圖（BGRA32，可直接交給 WPF 或存成 PNG）。
/// </summary>
/// <remarks>
/// 放在 <c>HeliVMS.Shared</c> 而不是桌面端，是因為它必須能在沒有 WPF 的測試裡逐像素驗證：
/// 「線有沒有畫出來」「邊界有沒有留白」「翻轉方向對不對」這三件事，是操作員看到的第一眼，
/// 而它們壞掉時不會有任何例外或日誌。
/// </remarks>
public sealed record MapDxfImage(int Width, int Height, byte[] Bgra)
{
    /// <summary>取的像素（0 起算，越界丟 <see cref="ArgumentOutOfRangeException"/>）。</summary>
    public (byte Blue, byte Green, byte Red, byte Alpha) Pixel(int x, int y)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "像素座標超出圖片範圍。");
        }

        var index = ((y * Width) + x) * 4;
        return (Bgra[index], Bgra[index + 1], Bgra[index + 2], Bgra[index + 3]);
    }

    /// <summary>這個像素是不是墨色（非白）。用來斷言「這裡應該有線／這裡應該留白」。</summary>
    public bool IsInk(int x, int y) => Pixel(x, y).Red < 128;
}

/// <summary>
/// 以字型引擎畫好的文字點陣（非 ASCII 文字用；Shared 沒有字型引擎，由 App 以 GDI+ 提供）。
/// </summary>
/// <param name="Width">點陣寬（像素）。</param>
/// <param name="Height">點陣高（像素）。</param>
/// <param name="Coverage">墨跡覆蓋（<c>Width × Height</c>，0＝空白、大於 0＝墨）。</param>
/// <param name="OffsetX">點陣左上角相對錨點的 X 位移（像素，向右為正）。</param>
/// <param name="TopY">點陣左上角相對錨點的 Y 位移（像素，<b>向上為正</b>；尚未套用旋轉）。</param>
public sealed record MapDxfTextBitmap(int Width, int Height, byte[] Coverage, double OffsetX, double TopY)
{
    /// <summary>
    /// 裁掉四周空白（沒有墨的列／欄），回傳只含墨跡的點陣；整張都是空白時回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 字型引擎畫出來的是整個字型框（em box），上下留著行距與 descender 空間；拿字型框對齊會讓
    /// 「垂直居中」的文字看起來偏下。裁到墨跡再對齊，錨點才是真的對到字。
    /// </remarks>
    public MapDxfTextBitmap? CropToInk()
    {
        var minX = int.MaxValue;
        var minY = int.MaxValue;
        var maxX = int.MinValue;
        var maxY = int.MinValue;
        for (var y = 0; y < Height; y++)
        {
            var row = y * Width;
            for (var x = 0; x < Width; x++)
            {
                if (Coverage[row + x] == 0)
                {
                    continue;
                }

                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
            }
        }

        if (maxX < minX)
        {
            return null;
        }

        var width = maxX - minX + 1;
        var height = maxY - minY + 1;
        var cropped = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            Array.Copy(Coverage, ((minY + y) * Width) + minX, cropped, y * width, width);
        }

        return new MapDxfTextBitmap(width, height, cropped, OffsetX + minX, TopY - minY);
    }
}

/// <summary>
/// 文字點陣化接縫：給定文字與字高（像素）回傳畫好的點陣；回 <c>null</c>（或沒有接縫）時
/// 退回內建 5×7 ASCII 字型（非 ASCII 略過）。
/// </summary>
public delegate MapDxfTextBitmap? MapDxfTextRenderer(MapDxfText text, double heightPixels);

/// <summary>
/// 把解析完成的 DXF 畫成點陣圖。
/// </summary>
/// <remarks>
/// <para>
/// 白底墨線、無反鋸齒：平面圖縮到視窗大小之後，2 像素寬的線在雙線性縮放後仍看得見，
/// 而反鋸齒只會讓線變灰、在深色底上更難辨認。線寬是參數（預設 2），不要為了「更清楚」
/// 加成 3 以上——牆線會黏在一起，門窗的缺口就消失了。
/// </para>
/// <para>
/// 圓與弧以弦線逼近（弦長 ≤ 約 2 像素），不是直接畫理想圓：投影只有等比例縮放，
/// 所以「逼近」的誤差在畫面上不到一個像素，而逐點畫圓的程式碼反而多一份要維護的幾何。
/// </para>
/// </remarks>
public static class MapDxfRasterizer
{
    /// <summary>背景色（白）。</summary>
    public const byte BackgroundChannel = 255;

    /// <summary>墨色（深灰；純黑在縮圖上會顯得刺眼）。</summary>
    public const byte InkChannel = 0x33;

    public const int DefaultThickness = 2;

    /// <summary>
    /// 依 <paramref name="projection"/> 把 <paramref name="document"/> 畫成點陣圖。
    /// </summary>
    /// <param name="document">解析完成的 DXF。</param>
    /// <param name="projection">投影（圖面 → 像素）。</param>
    /// <param name="thickness">線寬（1–16）。</param>
    /// <param name="textRenderer">
    /// 非 ASCII 文字（中文等）的點陣化接縫；<c>null</c> 時非 ASCII 字元略過（只畫 5×7 ASCII 字型）。
    /// </param>
    public static MapDxfImage Render(
        MapDxfDocument document,
        MapDxfProjection projection,
        int thickness = DefaultThickness,
        MapDxfTextRenderer? textRenderer = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(projection);
        if (thickness < 1 || thickness > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(thickness), "線寬必須介於 1 與 16 像素之間。");
        }

        var canvas = new Canvas(projection.Width, projection.Height, thickness);
        foreach (var figure in document.Figures)
        {
            switch (figure)
            {
                case MapDxfPolyline polyline:
                    DrawPolyline(canvas, projection, polyline);
                    break;
                case MapDxfCircle circle:
                    DrawArcLike(canvas, projection, circle.Center, circle.Radius, 0, 360);
                    break;
                case MapDxfArc arc:
                    DrawArcLike(canvas, projection, arc.Center, arc.Radius, arc.StartDegrees, arc.EndDegrees);
                    break;
                case MapDxfHatch hatch:
                    DrawHatch(canvas, projection, hatch);
                    break;
                case MapDxfText text:
                    DrawText(canvas, projection, text, textRenderer);
                    break;
                default:
                    break;
            }
        }

        return new MapDxfImage(canvas.Width, canvas.Height, canvas.Bgra);
    }

    /// <summary>
    /// 文字：5×7 點陣字型（ASCII）、依字高縮放、繞錨點旋轉；非 ASCII 字元略過（除非接了
    /// <paramref name="textRenderer"/>，則整段交給字型引擎畫成點陣再旋轉貼上）。
    /// 依 TEXT 的對齊碼（72 水平／73 垂直）把整段文字對到錨點上；<c>\n</c> 分行（MTEXT 的 <c>\P</c>）。
    /// </summary>
    private static void DrawText(
        Canvas canvas,
        MapDxfProjection projection,
        MapDxfText text,
        MapDxfTextRenderer? textRenderer)
    {
        var heightPixels = text.Height * projection.PixelsPerUnit;
        if (!double.IsFinite(heightPixels) || heightPixels <= 0 || string.IsNullOrEmpty(text.Text))
        {
            return;
        }

        var originX = projection.XToPixel(text.Position.X);
        var originY = projection.YToPixel(text.Position.Y);
        var radians = text.RotationDegrees * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);

        // 非 ASCII（中文等）在 5×7 字型裡沒有字形：整段交給字型引擎（App 的 GDI+）畫成一塊點陣，
        // 這裡只負責對齊與旋轉貼上；引擎畫不出來（沒接縫、沒字型）時退回 ASCII 路徑。
        if (textRenderer is not null && ContainsNonAscii(text.Text))
        {
            var bitmap = textRenderer(text, heightPixels);
            if (bitmap is { Width: > 0, Height: > 0 }
                && bitmap.Coverage.Length >= bitmap.Width * bitmap.Height)
            {
                BlitBitmap(canvas, originX, originY, cos, sin, bitmap);
                return;
            }
        }

        var cell = Math.Max(1.0, heightPixels / MapDxfTextFont.GlyphHeight);

        var lines = text.Text.Split('\n');
        var inkHeight = MapDxfTextFont.GlyphHeight * cell;
        // 行距：一個字高再加兩格字元格；單行時不影響位置。
        var linePitch = inkHeight + (cell * 2);

        // 垂直對齊以「整塊文字」為準（底部 0／1、居中 2、頂部 3）；單行時與舊版逐格位移相同。
        var topLineY = text.VerticalAlign switch
        {
            2 => (((lines.Length - 1) * linePitch) / 2) - ((inkHeight - cell) / 2),
            3 => -(inkHeight - (cell / 2)),
            _ => (lines.Length - 1) * linePitch,
        };

        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex];
            if (line.Length == 0)
            {
                continue;
            }

            // 墨跡寬度（以字元格計）：最後一欄也佔滿一個 cell，整行才會置中／靠右得準。
            var inkWidth = (((line.Length - 1) * MapDxfTextFont.Advance) + MapDxfTextFont.GlyphWidth) * cell;
            var offsetX = text.HorizontalAlign switch
            {
                1 or 4 => -inkWidth / 2,
                2 => -inkWidth,
                _ => 0,
            };
            var offsetY = topLineY - (lineIndex * linePitch);

            for (var index = 0; index < line.Length; index++)
            {
                if (!MapDxfTextFont.TryGetGlyph(line[index], out var rows))
                {
                    continue;
                }

                var penX = index * MapDxfTextFont.Advance * cell;
                for (var row = 0; row < MapDxfTextFont.GlyphHeight; row++)
                {
                    var bits = rows[row];
                    for (var col = 0; col < MapDxfTextFont.GlyphWidth; col++)
                    {
                        if ((bits & (1 << (MapDxfTextFont.GlyphWidth - 1 - col))) == 0)
                        {
                            continue;
                        }

                        // 字元格座標（x 向右、y 向上；第 0 列在最上面）→ 對齊偏移 → 旋轉 → 像素座標（Y 往下）。
                        var localX = penX + (col * cell) + offsetX;
                        var localY = ((MapDxfTextFont.GlyphHeight - 1 - row) * cell) + offsetY;
                        var pixelX = originX + (localX * cos) - (localY * sin);
                        var pixelY = originY - ((localX * sin) + (localY * cos));
                        canvas.Block(pixelX, pixelY, cell);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 把字型引擎畫好的文字點陣貼到畫布上：先繞錨點旋轉（<paramref name="cos"/>／<paramref name="sin"/>），
    /// 再逐格蓋章。點陣的 (OffsetX, TopY) 是左上角相對錨點的位移（Y 向上為正）。
    /// </summary>
    private static void BlitBitmap(
        Canvas canvas,
        double originX,
        double originY,
        double cos,
        double sin,
        MapDxfTextBitmap bitmap)
    {
        for (var y = 0; y < bitmap.Height; y++)
        {
            var row = y * bitmap.Width;
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.Coverage[row + x] == 0)
                {
                    continue;
                }

                var localX = bitmap.OffsetX + x + 0.5;
                var localY = bitmap.TopY - y - 0.5;
                var pixelX = originX + (localX * cos) - (localY * sin);
                var pixelY = originY - ((localX * sin) + (localY * cos));
                canvas.Dot(pixelX, pixelY);
            }
        }
    }

    private static bool ContainsNonAscii(string text)
    {
        foreach (var c in text)
        {
            if (c > 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 剖面線：邊界一律畫（圖案線不畫，沒有邊界整塊剖面線就消失了）；實心剖面線再整塊填滿。
    /// </summary>
    private static void DrawHatch(Canvas canvas, MapDxfProjection projection, MapDxfHatch hatch)
    {
        foreach (var loop in hatch.Loops)
        {
            if (loop.Count < 3)
            {
                continue;
            }

            var pixels = new (double X, double Y)[loop.Count];
            for (var i = 0; i < loop.Count; i++)
            {
                pixels[i] = (projection.XToPixel(loop[i].X), projection.YToPixel(loop[i].Y));
            }

            for (var i = 0; i < pixels.Length; i++)
            {
                var a = pixels[i];
                var b = pixels[(i + 1) % pixels.Length];
                canvas.Line(a.X, a.Y, b.X, b.Y);
            }

            if (hatch.Solid)
            {
                canvas.FillPolygon(pixels);
            }
        }
    }

    private static void DrawPolyline(Canvas canvas, MapDxfProjection projection, MapDxfPolyline polyline)
    {
        var points = polyline.Points;
        if (points.Count < 2)
        {
            return;
        }

        var previousX = projection.XToPixel(points[0].X);
        var previousY = projection.YToPixel(points[0].Y);
        for (var i = 1; i < points.Count; i++)
        {
            var x = projection.XToPixel(points[i].X);
            var y = projection.YToPixel(points[i].Y);
            canvas.Line(previousX, previousY, x, y);
            previousX = x;
            previousY = y;
        }

        if (polyline.Closed)
        {
            canvas.Line(previousX, previousY, projection.XToPixel(points[0].X), projection.YToPixel(points[0].Y));
        }
    }

    /// <summary>
    /// 畫圓或弧。<paramref name="startDegrees"/>／<paramref name="endDegrees"/> 以 DXF 的
    /// 逆時針方向由起角掃到迄角；整圓傳 0 與 360。
    /// </summary>
    private static void DrawArcLike(
        Canvas canvas,
        MapDxfProjection projection,
        MapDxfPoint center,
        double radius,
        double startDegrees,
        double endDegrees)
    {
        var radiusPixels = radius * projection.PixelsPerUnit;
        if (!double.IsFinite(radiusPixels) || radiusPixels <= 0)
        {
            return;
        }

        // 弦長控制在約 2 像素：段數隨半徑成長，但要有上限，否則一張含巨大圓的檔案
        // 會把匯入時間從毫秒拉長到分鐘（而且那些線大多在畫布外）。
        var span = endDegrees - startDegrees;
        if (Math.Abs(span) < 1e-9)
        {
            return;
        }

        if (span > 360 || span < -360)
        {
            span = Math.Sign(span) * 360;
        }

        var spanRadians = Math.Abs(span) * Math.PI / 180;
        var segments = (int)Math.Ceiling(radiusPixels * spanRadians / 2);
        segments = Math.Clamp(segments, 16, 8192);

        var centerX = projection.XToPixel(center.X);
        var centerY = projection.YToPixel(center.Y);
        var firstAngle = startDegrees * Math.PI / 180;
        var previousX = centerX + (radiusPixels * Math.Cos(firstAngle));
        var previousY = centerY - (radiusPixels * Math.Sin(firstAngle));
        for (var i = 1; i <= segments; i++)
        {
            var angle = (startDegrees + (span * i / segments)) * Math.PI / 180;
            var x = centerX + (radiusPixels * Math.Cos(angle));
            var y = centerY - (radiusPixels * Math.Sin(angle));
            canvas.Line(previousX, previousY, x, y);
            previousX = x;
            previousY = y;
        }
    }

    /// <summary>
    /// 繪圖畫布：白底、以整數像素蓋章的墨線。
    /// </summary>
    /// <remarks>
    /// 座標一律用 <see cref="double"/> 進來、這裡才取整：取整發生在「每一段線」而不是「每一個點」，
    /// 否則長斜線的斜率會被提前量化，牆線在縮圖上看起來會抖。
    /// </remarks>
    private sealed class Canvas
    {
        private readonly int _thickness;

        public Canvas(int width, int height, int thickness)
        {
            Width = width;
            Height = height;
            _thickness = thickness;
            Bgra = new byte[width * height * 4];
            for (var i = 0; i < Bgra.Length; i += 4)
            {
                Bgra[i] = BackgroundChannel;
                Bgra[i + 1] = BackgroundChannel;
                Bgra[i + 2] = BackgroundChannel;
                Bgra[i + 3] = 255;
            }
        }

        public int Width { get; }

        public int Height { get; }

        public byte[] Bgra { get; }

        /// <summary>Bresenham 直線，線寬以方形筆刷向外擴。</summary>
        public void Line(double x0, double y0, double x1, double y1)
        {
            if (!IsDrawable(x0, y0) || !IsDrawable(x1, y1))
            {
                return;
            }

            var ix0 = (int)Math.Round(x0);
            var iy0 = (int)Math.Round(y0);
            var ix1 = (int)Math.Round(x1);
            var iy1 = (int)Math.Round(y1);

            var dx = Math.Abs(ix1 - ix0);
            var dy = -Math.Abs(iy1 - iy0);
            var stepX = ix0 < ix1 ? 1 : -1;
            var stepY = iy0 < iy1 ? 1 : -1;
            var error = dx + dy;

            while (true)
            {
                Stamp(ix0, iy0);
                if (ix0 == ix1 && iy0 == iy1)
                {
                    return;
                }

                var doubled = 2 * error;
                if (doubled >= dy)
                {
                    error += dy;
                    ix0 += stepX;
                }

                if (doubled <= dx)
                {
                    error += dx;
                    iy0 += stepY;
                }
            }
        }

        /// <summary>
        /// 掃描線填滿多邊形（奇偶規則）：實心剖面線用。每一列取水平掃描線與各邊的交點、
        /// 排序後兩兩成對填滿——不自寫三角化，也不假設多邊形是凸的。
        /// </summary>
        public void FillPolygon(IReadOnlyList<(double X, double Y)> points)
        {
            if (points.Count < 3)
            {
                return;
            }

            var minY = double.MaxValue;
            var maxY = double.MinValue;
            foreach (var point in points)
            {
                if (!IsDrawable(point.X, point.Y))
                {
                    return;
                }

                minY = Math.Min(minY, point.Y);
                maxY = Math.Max(maxY, point.Y);
            }

            var firstRow = Math.Max(0, (int)Math.Floor(minY));
            var lastRow = Math.Min(Height - 1, (int)Math.Ceiling(maxY));
            var crossings = new List<double>(points.Count);

            for (var y = firstRow; y <= lastRow; y++)
            {
                var scan = y + 0.5;
                crossings.Clear();
                for (var i = 0; i < points.Count; i++)
                {
                    var a = points[i];
                    var b = points[(i + 1) % points.Count];
                    if ((a.Y <= scan && b.Y > scan) || (b.Y <= scan && a.Y > scan))
                    {
                        var t = (scan - a.Y) / (b.Y - a.Y);
                        crossings.Add(a.X + (t * (b.X - a.X)));
                    }
                }

                crossings.Sort();
                for (var k = 0; k + 1 < crossings.Count; k += 2)
                {
                    var from = Math.Max(0, (int)Math.Ceiling(crossings[k]));
                    var to = Math.Min(Width - 1, (int)Math.Floor(crossings[k + 1]));
                    for (var x = from; x <= to; x++)
                    {
                        Stamp(x, y);
                    }
                }
            }
        }

        /// <summary>填一個約 <paramref name="size"/> 像素見方的方塊（文字點陣格用）。</summary>
        public void Block(double x, double y, double size)
        {
            if (!IsDrawable(x, y))
            {
                return;
            }

            var width = Math.Max(1, (int)Math.Round(size));
            var x0 = (int)Math.Round(x - (width / 2.0));
            var y0 = (int)Math.Round(y - (width / 2.0));
            for (var py = y0; py < y0 + width; py++)
            {
                for (var px = x0; px < x0 + width; px++)
                {
                    Stamp(px, py);
                }
            }
        }

        /// <summary>點一個像素（文字點陣用；不擴線寬）。</summary>
        public void Dot(double x, double y)
        {
            if (!IsDrawable(x, y))
            {
                return;
            }

            StampPixel((int)Math.Round(x), (int)Math.Round(y));
        }

        private static bool IsDrawable(double x, double y)
            => double.IsFinite(x) && double.IsFinite(y) && Math.Abs(x) < 1e7 && Math.Abs(y) < 1e7;

        private void StampPixel(int x, int y)
        {
            if (x < 0 || x >= Width || y < 0 || y >= Height)
            {
                return;
            }

            var index = ((y * Width) + x) * 4;
            Bgra[index] = InkChannel;
            Bgra[index + 1] = InkChannel;
            Bgra[index + 2] = InkChannel;
            Bgra[index + 3] = 255;
        }

        private void Stamp(int x, int y)
        {
            var offset = _thickness / 2;
            for (var py = y - offset; py < y - offset + _thickness; py++)
            {
                if (py < 0 || py >= Height)
                {
                    continue;
                }

                for (var px = x - offset; px < x - offset + _thickness; px++)
                {
                    if (px < 0 || px >= Width)
                    {
                        continue;
                    }

                    var index = ((py * Width) + px) * 4;
                    Bgra[index] = InkChannel;
                    Bgra[index + 1] = InkChannel;
                    Bgra[index + 2] = InkChannel;
                    Bgra[index + 3] = 255;
                }
            }
        }
    }
}
