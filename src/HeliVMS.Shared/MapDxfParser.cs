using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>
/// ASCII DXF 解析（地圖編輯器的「上傳平面圖」支援 DXF）。
/// </summary>
/// <remarks>
/// <para>
/// 只取平面圖需要的東西：<c>LINE</c>、<c>LWPOLYLINE</c>、舊式 <c>POLYLINE</c>／<c>VERTEX</c>、
/// <c>CIRCLE</c>、<c>ARC</c>，以及 <c>BLOCK</c>＋<c>INSERT</c>（含旋轉、縮放、鏡射、圖塊陣列與
/// 遞迴巢狀插入）。文字、剖面線、樣條曲線等不畫，只計入 <see cref="MapDxfDocument.SkippedEntities"/>。
/// </para>
/// <para>
/// 為什麼要自己寫：DXF 是 AutoCAD 的公開交換格式，平面圖匯出後幾乎都是它；但要的只是「線在哪裡」，
/// 不需要完整的 CAD 引擎。反過來說，<b>不能</b>只讀 <c>LINE</c>：建築圖的門窗、柱子常用圖塊
/// （<c>INSERT</c>）表示，忽略圖塊會得到一張只剩外牆的空圖，而操作員只會說「匯入後什麼都沒有」。
/// </para>
/// <para>
/// 限制（刻意）：只支援文字格式（ASCII）DXF——二進位 DXF 直接擋下來並說明原因，因為把它當文字
/// 解析會得到一句看不懂的「群組碼不是整數」；聚合線的 bulge（圓弧段）以弦線近似；3D 實體、
/// 剖面線、樣條曲線不畫。
/// </para>
/// </remarks>
public static class MapDxfParser
{
    /// <summary>圖塊遞迴展開的深度上限（阻擋 A 插入 B、B 插入 A 的無限展開）。</summary>
    private const int MaxInsertDepth = 16;

    /// <summary>展開後圖形數上限：超過視為異常檔案，而不是讓一次匯入吃掉整台機器的記憶體。</summary>
    private const int MaxExpandedFigures = 500_000;

    /// <summary>讀檔並解析。<paramref name="path"/> 不存在或無法讀取時由 <see cref="File"/> 丟出例外。</summary>
    public static MapDxfDocument ParseFile(string path) => Parse(File.ReadAllText(path));

    /// <summary>解析 DXF 文字；格式錯誤丟 <see cref="MapDxfException"/>（含行號）。</summary>
    public static MapDxfDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // 二進位 DXF 的檔頭是 "AutoCAD Binary DXF\r\n\x1a\0"：先認出來，否則下面的群組碼解析
        // 會把第一個位元組當成整數而失敗，操作員看到的是一句與真正原因無關的錯誤。
        if (text.StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal))
        {
            throw new MapDxfException("這是二進位 DXF；請在 CAD 裡另存為 ASCII DXF 後再匯入。", 1);
        }

        var records = ReadRecords(text);
        var state = new ParseState();
        ParseSections(records, state);

        // 屬性不能以 ref 傳遞，展開期間的「跳過」計數先放在區域變數再寫回。
        var skipped = state.Skipped;
        var figures = Expand(state.Entities, state.Blocks, ref skipped);
        state.Skipped = skipped;
        var bounds = Measure(figures)
            ?? throw new MapDxfException(
                "DXF 裡找不到可繪製的圖形（支援線、聚合線、圓、弧、樣條與圖塊插入；文字與剖面線不畫）。");

        return new MapDxfDocument(
            figures,
            MapDxfBounds.Normalized(bounds),
            state.InsUnits,
            state.Skipped);
    }

    // ── 群組碼與記錄 ────────────────────────────────────────────────────────────

    /// <summary>DXF 的最小單位是「群組碼 ＋ 值」；<c>0</c> 開頭一筆記錄，其餘成對附屬。</summary>
    private sealed class DxfRecord
    {
        public DxfRecord(string type)
        {
            Type = type;
        }

        /// <summary>記錄型別（<c>LINE</c>、<c>CIRCLE</c>、<c>SECTION</c>…），一律大寫。</summary>
        public string Type { get; }

        public List<(int Code, string Value, int Line)> Values { get; } = [];

        /// <summary>第一個指定群組碼的文字值。</summary>
        public string? Text(int code)
        {
            foreach (var (valueCode, value, _) in Values)
            {
                if (valueCode == code)
                {
                    return value;
                }
            }

            return null;
        }

        /// <summary>指定群組碼的第一個數值；沒有這個群組碼時回 <see langword="null"/>。</summary>
        public double? Number(int code)
        {
            foreach (var (valueCode, value, line) in Values)
            {
                if (valueCode == code)
                {
                    return ParseNumber(value, line);
                }
            }

            return null;
        }

        /// <summary>指定群組碼的整數值（群組碼本身與旗標）；沒有時回 <see langword="null"/>。</summary>
        public int? Integer(int code)
        {
            foreach (var (valueCode, value, line) in Values)
            {
                if (valueCode == code)
                {
                    if (!MapDxfNumbers.TryParseInt(value, out var parsed))
                    {
                        throw new MapDxfException($"第 {line} 行：{Type} 的群組碼 {code} 不是整數（{value}）。", line);
                    }

                    return parsed;
                }
            }

            return null;
        }
    }

    private static List<DxfRecord> ReadRecords(string text)
    {
        var lines = text.Split('\n');
        var records = new List<DxfRecord>();
        DxfRecord? current = null;

        for (var i = 0; i < lines.Length; i += 2)
        {
            var codeText = lines[i].Trim('\r', ' ', '\t', '\uFEFF');
            if (codeText.Length == 0)
            {
                // 最後一行是換行符留下的空字串：正常。出現在別的位置代表檔案被截斷。
                if (i >= lines.Length - 1)
                {
                    break;
                }

                throw new MapDxfException($"第 {i + 1} 行是空的：DXF 的群組碼與值必須成對。", i + 1);
            }

            if (!MapDxfNumbers.TryParseInt(codeText, out var code))
            {
                throw new MapDxfException($"第 {i + 1} 行的群組碼「{codeText}」不是整數。", i + 1);
            }

            if (i + 1 >= lines.Length)
            {
                throw new MapDxfException($"第 {i + 1} 行有群組碼但沒有值：檔案可能被截斷。", i + 1);
            }

            var value = lines[i + 1].TrimEnd('\r').Trim();
            if (code == 0)
            {
                current = new DxfRecord(value.ToUpperInvariant());
                records.Add(current);
                continue;
            }

            current?.Values.Add((code, value, i + 2));
        }

        return records;
    }

    // ── 區段 ────────────────────────────────────────────────────────────────────

    private sealed record Section(string Name, DxfRecord Header, List<DxfRecord> Records);

    private sealed class ParseState
    {
        public Dictionary<string, MapDxfBlock> Blocks { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<RawElement> Entities { get; } = [];

        public int InsUnits { get; set; }

        public int Skipped { get; set; }
    }

    private static void ParseSections(IReadOnlyList<DxfRecord> records, ParseState state)
    {
        var sections = new List<Section>();
        Section? current = null;
        foreach (var record in records)
        {
            if (record.Type == "SECTION")
            {
                var name = (record.Text(2) ?? string.Empty).ToUpperInvariant();
                current = new Section(name, record, []);
                sections.Add(current);
                continue;
            }

            if (record.Type == "ENDSEC")
            {
                current = null;
                continue;
            }

            current?.Records.Add(record);
        }

        foreach (var section in sections)
        {
            switch (section.Name)
            {
                case "HEADER":
                    ReadHeader(section.Header, state);
                    break;
                case "BLOCKS":
                    ReadBlocks(section.Records, state);
                    break;
                case "ENTITIES":
                    ReadEntities(section.Records, state);
                    break;
                default:
                    break;
            }
        }
    }

    private static void ReadHeader(DxfRecord header, ParseState state)
    {
        string? variable = null;
        foreach (var (code, value, line) in header.Values)
        {
            if (code == 9)
            {
                variable = value.ToUpperInvariant();
                continue;
            }

            if (variable == "$INSUNITS" && code == 70)
            {
                if (!MapDxfNumbers.TryParseInt(value, out var units))
                {
                    throw new MapDxfException($"第 {line} 行：$INSUNITS 不是整數（{value}）。", line);
                }

                state.InsUnits = units;
            }
        }
    }

    private static void ReadBlocks(IReadOnlyList<DxfRecord> records, ParseState state)
    {
        MapDxfBlock? block = null;
        PendingPolyline? polyline = null;
        foreach (var record in records)
        {
            switch (record.Type)
            {
                case "BLOCK":
                    polyline = null;
                    var name = record.Text(2) ?? record.Text(3);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        state.Skipped++;
                        block = null;
                        break;
                    }

                    block = new MapDxfBlock(record.Number(10) ?? 0, record.Number(20) ?? 0, []);
                    state.Blocks[name] = block;
                    break;
                case "ENDBLK":
                    polyline = null;
                    block = null;
                    break;
                case "POLYLINE":
                    polyline?.Finish(block?.Elements ?? state.Entities);
                    polyline = PendingPolyline.Start(record);
                    break;
                case "VERTEX":
                    polyline?.Add(record);
                    break;
                case "SEQEND":
                    polyline?.Finish(block?.Elements ?? state.Entities);
                    polyline = null;
                    break;
                default:
                    if (block is null)
                    {
                        // BLOCKS 區段外的圖形（不該出現）不畫。
                        state.Skipped++;
                        break;
                    }

                    AddEntity(record, block.Elements, state);
                    break;
            }
        }

        polyline?.Finish(state.Entities);
    }

    private static void ReadEntities(IReadOnlyList<DxfRecord> records, ParseState state)
    {
        PendingPolyline? polyline = null;
        foreach (var record in records)
        {
            switch (record.Type)
            {
                case "POLYLINE":
                    polyline?.Finish(state.Entities);
                    polyline = PendingPolyline.Start(record);
                    break;
                case "VERTEX":
                    polyline?.Add(record);
                    break;
                case "SEQEND":
                    polyline?.Finish(state.Entities);
                    polyline = null;
                    break;
                case "ENDSEC":
                    break;
                default:
                    if (polyline is null)
                    {
                        AddEntity(record, state.Entities, state);
                    }

                    break;
            }
        }

        polyline?.Finish(state.Entities);
    }

    // ── 圖形 ────────────────────────────────────────────────────────────────────

    private abstract record RawElement;

    private sealed record RawFigure(MapDxfFigure Figure) : RawElement;

    private sealed record RawInsert(
        string BlockName,
        MapDxfPoint Insertion,
        double ScaleX,
        double ScaleY,
        double RotationDegrees,
        int Columns,
        int Rows,
        double ColumnSpacing,
        double RowSpacing) : RawElement;

    private sealed record MapDxfBlock(double BaseX, double BaseY, List<RawElement> Elements);

    private sealed class PendingPolyline
    {
        private readonly List<MapDxfPoint> _points = [];
        private readonly List<double> _bulges = [];
        private readonly bool _closed;

        private PendingPolyline(bool closed)
        {
            _closed = closed;
        }

        public static PendingPolyline Start(DxfRecord record)
            => new(((record.Integer(70) ?? 0) & 1) != 0);

        public void Add(DxfRecord record)
        {
            var x = record.Number(10);
            var y = record.Number(20);
            if (x is { } px && y is { } py)
            {
                _points.Add(new MapDxfPoint(px, py));
                _bulges.Add(record.Number(42) ?? 0);
            }
        }

        public void Finish(List<RawElement> target)
        {
            if (_points.Count >= 2)
            {
                target.Add(new RawFigure(new MapDxfPolyline(
                    MapDxfBulge.Expand(_points, _bulges, _closed),
                    _closed)));
            }
        }
    }

    /// <summary>不畫、但也不算「損壞」的附屬記錄（圖塊屬性、區段結尾…）。</summary>
    private static readonly HashSet<string> NonGraphicRecords = new(StringComparer.Ordinal)
    {
        "ATTRIB",
        "ATTDEF",
        "SEQEND",
        "BLOCK",
        "ENDBLK",
        "ENDSEC",
        "EOF",
        "SECTION",
        "VERTEX",
        "POLYLINE",
    };

    private static void AddEntity(DxfRecord record, List<RawElement> target, ParseState state)
    {
        switch (record.Type)
        {
            case "LINE":
                AddLine(record, target, state);
                break;
            case "LWPOLYLINE":
                AddLightWeightPolyline(record, target, state);
                break;
            case "CIRCLE":
                AddCircle(record, target, state);
                break;
            case "ARC":
                AddArc(record, target, state);
                break;
            case "INSERT":
                AddInsert(record, target, state);
                break;
            case "SPLINE":
                AddSpline(record, target, state);
                break;
            case "HATCH":
                AddHatch(record, target, state);
                break;
            case "TEXT":
            case "MTEXT":
                AddText(record, target, state);
                break;
            default:
                if (!NonGraphicRecords.Contains(record.Type))
                {
                    state.Skipped++;
                }

                break;
        }
    }

    private static void AddLine(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var x1 = record.Number(10);
        var y1 = record.Number(20);
        var x2 = record.Number(11);
        var y2 = record.Number(21);
        if (x1 is { } ax && y1 is { } ay && x2 is { } bx && y2 is { } by)
        {
            target.Add(new RawFigure(new MapDxfPolyline(
                [new MapDxfPoint(ax, ay), new MapDxfPoint(bx, by)],
                Closed: false)));
            return;
        }

        state.Skipped++;
    }

    private static void AddLightWeightPolyline(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var points = new List<MapDxfPoint>();
        var bulges = new List<double>();
        double? pendingX = null;
        foreach (var (code, value, line) in record.Values)
        {
            if (code == 10)
            {
                pendingX = ParseNumber(value, line);
            }
            else if (code == 20 && pendingX is { } x)
            {
                points.Add(new MapDxfPoint(x, ParseNumber(value, line)));
                bulges.Add(0);
                pendingX = null;
            }
            else if (code == 42 && bulges.Count > 0)
            {
                // 42（bulge）跟在它那一點的 20 後面：記在最後一個頂點上，展開時管「這一點到下一點」。
                bulges[^1] = ParseNumber(value, line);
            }
        }

        if (points.Count < 2)
        {
            state.Skipped++;
            return;
        }

        var closed = ((record.Integer(70) ?? 0) & 1) != 0;
        target.Add(new RawFigure(new MapDxfPolyline(
            MapDxfBulge.Expand(points, bulges, closed),
            closed)));
    }

    private static void AddCircle(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var cx = record.Number(10);
        var cy = record.Number(20);
        var radius = record.Number(40);
        if (cx is { } x && cy is { } y && radius is { } r && r > 0)
        {
            target.Add(new RawFigure(new MapDxfCircle(new MapDxfPoint(x, y), r)));
            return;
        }

        state.Skipped++;
    }

    private static void AddArc(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var cx = record.Number(10);
        var cy = record.Number(20);
        var radius = record.Number(40);
        var start = record.Number(50) ?? 0;
        var end = record.Number(51) ?? 360;
        if (cx is { } x && cy is { } y && radius is { } r && r > 0)
        {
            target.Add(new RawFigure(new MapDxfArc(new MapDxfPoint(x, y), r, start, end)));
            return;
        }

        state.Skipped++;
    }

    /// <summary>
    /// <c>SPLINE</c>：控制點（10／20）＋次數（71）＋節點向量（40）→ 取樣成折線（<see cref="MapDxfSpline"/>）。
    /// 沒有控制點時退回 fit points（11／21）——手寫或轉檔的 DXF 常常只寫 fit points。
    /// </summary>
    private static void AddSpline(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var control = ReadPointPairs(record, 10, 20);
        if (control.Count < 2)
        {
            control = ReadPointPairs(record, 11, 21);
        }

        if (control.Count < 2)
        {
            state.Skipped++;
            return;
        }

        var knots = new List<double>();
        foreach (var (code, value, line) in record.Values)
        {
            if (code == 40)
            {
                knots.Add(ParseNumber(value, line));
            }
        }

        var closed = ((record.Integer(70) ?? 0) & 1) != 0;
        var points = MapDxfSpline.Sample(control, record.Integer(71) ?? 3, knots.Count > 0 ? knots : null);
        if (points.Count < 2)
        {
            state.Skipped++;
            return;
        }

        target.Add(new RawFigure(new MapDxfPolyline(points, closed)));
    }

    /// <summary>讀出成對的 x／y 群組碼（樣條的控制點與 fit points 都是重複出現的同一個群組碼）。</summary>
    private static List<MapDxfPoint> ReadPointPairs(DxfRecord record, int xCode, int yCode)
    {
        var points = new List<MapDxfPoint>();
        double? pendingX = null;
        foreach (var (code, value, line) in record.Values)
        {
            if (code == xCode)
            {
                pendingX = ParseNumber(value, line);
            }
            else if (code == yCode && pendingX is { } x)
            {
                points.Add(new MapDxfPoint(x, ParseNumber(value, line)));
                pendingX = null;
            }
        }

        return points;
    }

    /// <summary>
    /// <c>TEXT</c>／<c>MTEXT</c>：插入點 10／20、字高 40、旋轉 50、內容 1（MTEXT 可能拆成 3＋1 多段）。
    /// <c>TEXT</c> 讀對齊：72（水平）／73（垂直），非 0 時依 DXF 規格改以對齊點 11／21 定位
    /// （10／20 的插入點此時不參與放置）；<c>MTEXT</c> 讀附著點 71（1 左上 … 9 右下，預設 1 左上，
    /// 所以文字掛在插入點下方），換算成同一組水平／垂直對齊。
    /// MTEXT 的格式碼（<c>\P</c> 換行、<c>{…}</c>、<c>\A1;</c> 之類）清掉，只留文字。
    /// </summary>
    private static void AddText(DxfRecord record, List<RawElement> target, ParseState state)
    {
        int horizontalAlign;
        int verticalAlign;
        double? x;
        double? y;

        if (record.Type == "MTEXT")
        {
            var attachment = (int)Math.Round(record.Number(71) ?? 1);
            if (attachment is < 1 or > 9)
            {
                attachment = 1;
            }

            horizontalAlign = attachment switch { 2 or 5 or 8 => 1, 3 or 6 or 9 => 2, _ => 0 };
            verticalAlign = attachment switch { 1 or 2 or 3 => 3, 4 or 5 or 6 => 2, _ => 0 };
            x = record.Number(10);
            y = record.Number(20);
        }
        else
        {
            horizontalAlign = (int)Math.Round(record.Number(72) ?? 0);
            verticalAlign = (int)Math.Round(record.Number(73) ?? 0);

            // 對齊點（11／21）只在 72／73 非 0 時有意義；此時它才是真正的錨點。
            var aligned = (horizontalAlign != 0 || verticalAlign != 0)
                && record.Number(11) is not null
                && record.Number(21) is not null;
            x = aligned ? record.Number(11) : record.Number(10);
            y = aligned ? record.Number(21) : record.Number(20);
        }

        var height = record.Number(40) ?? 0;
        var text = ReadTextContent(record);
        if (x is not { } px || y is not { } py || height <= 0 || string.IsNullOrWhiteSpace(text))
        {
            state.Skipped++;
            return;
        }

        target.Add(new RawFigure(new MapDxfText(
            new MapDxfPoint(px, py),
            height,
            record.Number(50) ?? 0,
            text,
            horizontalAlign,
            verticalAlign)));
    }

    /// <summary>
    /// 文字內容：MTEXT 的前段在群組碼 3（每段 250 字元）、最後一段在 1；TEXT 只有 1。
    /// </summary>
    private static string ReadTextContent(DxfRecord record)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var (code, value, _) in record.Values)
        {
            if (code == 3 || code == 1)
            {
                builder.Append(value);
            }
        }

        return CleanMText(builder.ToString());
    }

    /// <summary>
    /// 清掉 MTEXT 的格式碼：<c>\P</c> → 換行（多行文字會分行畫）、<c>{</c>／<c>}</c> 去掉、<c>~</c> → 空白，
    /// <c>\A1;</c>／<c>\fArial|b0;</c> 之類的參數碼跳到分號為止。
    /// </summary>
    private static string CleanMText(string text)
    {
        if (text.Length == 0)
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '{' or '}')
            {
                continue;
            }

            if (c == '~')
            {
                builder.Append(' ');
                continue;
            }

            if (c != '\\' || i + 1 >= text.Length)
            {
                builder.Append(c);
                continue;
            }

            var next = text[i + 1];
            if (next is 'P' or 'p')
            {
                builder.Append('\n');
                i++;
                continue;
            }

            if (next is '\\' or '{' or '}')
            {
                builder.Append(next);
                i++;
                continue;
            }

            var semicolon = text.IndexOf(';', i + 1);
            if (semicolon > 0)
            {
                i = semicolon;
                continue;
            }

            i++;
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// <c>HATCH</c> 剖面線：邊界路徑（92 bit 1＝聚合線路徑；否則為邊緣路徑，72 邊型別 1＝直線、
    /// 2＝圓弧）→ <see cref="MapDxfHatch"/>。圖案線不畫（只畫邊界）；實心（70 bit 0）整塊填滿。
    /// </summary>
    private static void AddHatch(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var values = record.Values;
        var loops = new List<IReadOnlyList<MapDxfPoint>>();

        // 第一個 91 之後才是邊界路徑：之前的 10/20 是標高點（elevation），不是頂點。
        var i = 0;
        while (i < values.Count && values[i].Code != 91)
        {
            i++;
        }

        if (i < values.Count)
        {
            i++;
            while (i < values.Count)
            {
                while (i < values.Count && values[i].Code != 92)
                {
                    i++;
                }

                if (i >= values.Count)
                {
                    break;
                }

                var flags = ParseInteger(values[i].Value, values[i].Line);
                i++;
                var end = i;
                while (end < values.Count && values[end].Code != 92)
                {
                    end++;
                }

                var slice = values.GetRange(i, end - i);
                i = end;

                var loop = (flags & 2) != 0 ? PolylineHatchLoop(slice) : EdgeHatchLoop(slice);
                if (loop.Count >= 3)
                {
                    loops.Add(loop);
                }
            }
        }

        if (loops.Count == 0)
        {
            state.Skipped++;
            return;
        }

        var solid = ((record.Integer(70) ?? 0) & 1) != 0;
        target.Add(new RawFigure(new MapDxfHatch(loops, solid)));
    }

    /// <summary>聚合線邊界路徑：10／20 成對就是頂點（72＝bulge 旗標、73＝封閉旗標不影響取樣）。</summary>
    private static List<MapDxfPoint> PolylineHatchLoop(List<(int Code, string Value, int Line)> slice)
    {
        var points = new List<MapDxfPoint>();
        double? pendingX = null;
        foreach (var (code, value, line) in slice)
        {
            if (code == 10)
            {
                pendingX = ParseNumber(value, line);
            }
            else if (code == 20 && pendingX is { } x)
            {
                points.Add(new MapDxfPoint(x, ParseNumber(value, line)));
                pendingX = null;
            }
        }

        return points;
    }

    /// <summary>邊緣邊界路徑：逐個 72（邊型別）解析，直線與圓弧接成同一條迴圈；其餘邊型別略過。</summary>
    private static List<MapDxfPoint> EdgeHatchLoop(List<(int Code, string Value, int Line)> slice)
    {
        var points = new List<MapDxfPoint>();
        var i = 0;
        while (i < slice.Count)
        {
            if (slice[i].Code != 72)
            {
                i++;
                continue;
            }

            var type = ParseInteger(slice[i].Value, slice[i].Line);
            i++;
            var end = i;
            while (end < slice.Count && slice[end].Code != 72)
            {
                end++;
            }

            var edge = slice.GetRange(i, end - i);
            i = end;
            if (type == 1)
            {
                AppendLineEdge(points, edge);
            }
            else if (type == 2)
            {
                AppendArcEdge(points, edge);
            }
        }

        return points;
    }

    private static void AppendLineEdge(List<MapDxfPoint> points, List<(int Code, string Value, int Line)> edge)
    {
        double? x1 = null;
        double? y1 = null;
        double? x2 = null;
        double? y2 = null;
        foreach (var (code, value, line) in edge)
        {
            switch (code)
            {
                case 10:
                    x1 = ParseNumber(value, line);
                    break;
                case 20:
                    y1 = ParseNumber(value, line);
                    break;
                case 11:
                    x2 = ParseNumber(value, line);
                    break;
                case 21:
                    y2 = ParseNumber(value, line);
                    break;
            }
        }

        if (x1 is { } ax && y1 is { } ay && x2 is { } bx && y2 is { } by)
        {
            if (points.Count == 0)
            {
                points.Add(new MapDxfPoint(ax, ay));
            }

            points.Add(new MapDxfPoint(bx, by));
        }
    }

    private static void AppendArcEdge(List<MapDxfPoint> points, List<(int Code, string Value, int Line)> edge)
    {
        double? cx = null;
        double? cy = null;
        double? radius = null;
        var start = 0.0;
        var end = 360.0;
        var counterClockwise = true;
        foreach (var (code, value, line) in edge)
        {
            switch (code)
            {
                case 10:
                    cx = ParseNumber(value, line);
                    break;
                case 20:
                    cy = ParseNumber(value, line);
                    break;
                case 40:
                    radius = ParseNumber(value, line);
                    break;
                case 50:
                    start = ParseNumber(value, line);
                    break;
                case 51:
                    end = ParseNumber(value, line);
                    break;
                case 73:
                    counterClockwise = ParseInteger(value, line) != 0;
                    break;
            }
        }

        if (cx is not { } x || cy is not { } y || radius is not { } r || r <= 0)
        {
            return;
        }

        // DXF 的弧一律由起角逆時針掃到迄角；73＝0（順時針）等於由迄角逆時針掃回起角。
        var from = counterClockwise ? start : end;
        var to = counterClockwise ? end : start;
        var span = NormalizeSpan(from, to);
        var segments = Math.Clamp((int)Math.Ceiling(span / 5), 4, 720);
        for (var s = 0; s <= segments; s++)
        {
            var angle = (from + (span * s / segments)) * Math.PI / 180;
            points.Add(new MapDxfPoint(x + (r * Math.Cos(angle)), y + (r * Math.Sin(angle))));
        }
    }

    private static int ParseInteger(string text, int line)
    {
        if (MapDxfNumbers.TryParseInt(text, out var value))
        {
            return value;
        }

        if (MapDxfNumbers.TryParse(text, out var number) && double.IsFinite(number))
        {
            return (int)Math.Round(number);
        }

        throw new MapDxfException($"第 {line} 行：「{text}」不是整數。", line);
    }

    private static void AddInsert(DxfRecord record, List<RawElement> target, ParseState state)
    {
        var name = record.Text(2);
        if (string.IsNullOrWhiteSpace(name))
        {
            state.Skipped++;
            return;
        }

        // DXF 的預設值：插入點 (0,0)、比例 1、旋轉 0、陣列 1×1。
        target.Add(new RawInsert(
            name,
            new MapDxfPoint(record.Number(10) ?? 0, record.Number(20) ?? 0),
            record.Number(41) ?? 1,
            record.Number(42) ?? 1,
            record.Number(50) ?? 0,
            Math.Clamp(record.Integer(70) ?? 1, 1, 256),
            Math.Clamp(record.Integer(71) ?? 1, 1, 256),
            record.Number(44) ?? 0,
            record.Number(45) ?? 0));
    }

    private static double ParseNumber(string text, int line)
    {
        if (!MapDxfNumbers.TryParse(text, out var value))
        {
            throw new MapDxfException($"第 {line} 行：「{text}」不是數值。", line);
        }

        return value;
    }

    // ── 圖塊展開 ────────────────────────────────────────────────────────────────

    /// <summary>2×3 仿射變換：<c>x' = A·x + B·y + E</c>、<c>y' = C·x + D·y + F</c>。</summary>
    private readonly record struct MapDxfTransform(double A, double B, double C, double D, double E, double F)
    {
        public static MapDxfTransform Identity => new(1, 0, 0, 1, 0, 0);

        public MapDxfPoint Apply(MapDxfPoint point)
            => new((A * point.X) + (B * point.Y) + E, (C * point.X) + (D * point.Y) + F);

        /// <summary>先做 <paramref name="inner"/>、再做 <paramref name="outer"/>。</summary>
        public static MapDxfTransform Compose(MapDxfTransform outer, MapDxfTransform inner)
            => new(
                (outer.A * inner.A) + (outer.B * inner.C),
                (outer.A * inner.B) + (outer.B * inner.D),
                (outer.C * inner.A) + (outer.D * inner.C),
                (outer.C * inner.B) + (outer.D * inner.D),
                (outer.A * inner.E) + (outer.B * inner.F) + outer.E,
                (outer.C * inner.E) + (outer.D * inner.F) + outer.F);
    }

    private static List<MapDxfFigure> Expand(
        IReadOnlyList<RawElement> elements,
        IReadOnlyDictionary<string, MapDxfBlock> blocks,
        ref int skipped)
    {
        var figures = new List<MapDxfFigure>();
        var path = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in elements)
        {
            ExpandInto(element, MapDxfTransform.Identity, blocks, figures, path, 0, ref skipped);
        }

        return figures;
    }

    private static void ExpandInto(
        RawElement element,
        MapDxfTransform transform,
        IReadOnlyDictionary<string, MapDxfBlock> blocks,
        List<MapDxfFigure> figures,
        HashSet<string> path,
        int depth,
        ref int skipped)
    {
        if (element is RawFigure raw)
        {
            if (figures.Count >= MaxExpandedFigures)
            {
                throw new MapDxfException(
                    $"展開後超過 {MaxExpandedFigures:N0} 個圖形；這個檔案可能含有過大的圖塊陣列。");
            }

            figures.Add(TransformFigure(raw.Figure, transform));
            return;
        }

        var insert = (RawInsert)element;
        if (Math.Abs(insert.ScaleX) < 1e-12 || Math.Abs(insert.ScaleY) < 1e-12)
        {
            skipped++;
            return;
        }

        if (depth >= MaxInsertDepth
            || !blocks.TryGetValue(insert.BlockName, out var block)
            || !path.Add(insert.BlockName))
        {
            // 找不到圖塊或遞迴插入：跳過而不是展開，否則一張錯圖會讓匯入卡死。
            skipped++;
            return;
        }

        try
        {
            var radians = insert.RotationDegrees * Math.PI / 180;
            var cos = Math.Cos(radians);
            var sin = Math.Sin(radians);
            for (var row = 0; row < insert.Rows; row++)
            {
                for (var column = 0; column < insert.Columns; column++)
                {
                    var offsetX = column * insert.ColumnSpacing;
                    var offsetY = row * insert.RowSpacing;
                    var rotatedX = (offsetX * cos) - (offsetY * sin);
                    var rotatedY = (offsetX * sin) + (offsetY * cos);
                    var insertion = new MapDxfPoint(
                        insert.Insertion.X + rotatedX,
                        insert.Insertion.Y + rotatedY);

                    var a = cos * insert.ScaleX;
                    var b = -sin * insert.ScaleY;
                    var c = sin * insert.ScaleX;
                    var d = cos * insert.ScaleY;
                    var local = new MapDxfTransform(
                        a,
                        b,
                        c,
                        d,
                        insertion.X - ((a * block.BaseX) + (b * block.BaseY)),
                        insertion.Y - ((c * block.BaseX) + (d * block.BaseY)));

                    var composed = MapDxfTransform.Compose(transform, local);
                    foreach (var child in block.Elements)
                    {
                        ExpandInto(child, composed, blocks, figures, path, depth + 1, ref skipped);
                    }
                }
            }
        }
        finally
        {
            path.Remove(insert.BlockName);
        }
    }

    private static MapDxfFigure TransformFigure(MapDxfFigure figure, MapDxfTransform transform)
    {
        switch (figure)
        {
            case MapDxfPolyline polyline:
                var points = new MapDxfPoint[polyline.Points.Count];
                for (var i = 0; i < points.Length; i++)
                {
                    points[i] = transform.Apply(polyline.Points[i]);
                }

                return new MapDxfPolyline(points, polyline.Closed);
            case MapDxfCircle circle:
                if (TrySimilarity(transform, out var scale, out var determinant, out var axis))
                {
                    _ = determinant;
                    return new MapDxfCircle(transform.Apply(circle.Center), circle.Radius * scale);
                }

                return TessellateCircle(circle, transform);
            case MapDxfArc arc:
                if (TrySimilarity(transform, out scale, out determinant, out axis))
                {
                    var start = arc.StartDegrees;
                    var end = arc.EndDegrees;
                    if (determinant >= 0)
                    {
                        // 旋轉：角度整體平移。
                        var rotation = Math.Atan2(transform.C, transform.A) * 180 / Math.PI;
                        start += rotation;
                        end += rotation;
                    }
                    else
                    {
                        // 鏡射：逆時針掃描方向反過來，起點與終點互換。
                        var mirroredStart = (2 * axis) - end;
                        var mirroredEnd = (2 * axis) - start;
                        start = mirroredStart;
                        end = mirroredEnd;
                    }

                    return new MapDxfArc(transform.Apply(arc.Center), arc.Radius * scale, start, end);
                }

                return TessellateArc(arc, transform);
            case MapDxfHatch hatch:
                var hatchLoops = new List<IReadOnlyList<MapDxfPoint>>(hatch.Loops.Count);
                foreach (var loop in hatch.Loops)
                {
                    var moved = new MapDxfPoint[loop.Count];
                    for (var index = 0; index < moved.Length; index++)
                    {
                        moved[index] = transform.Apply(loop[index]);
                    }

                    hatchLoops.Add(moved);
                }

                return new MapDxfHatch(hatchLoops, hatch.Solid);
            case MapDxfText text:
                var textScale = Math.Sqrt((transform.A * transform.A) + (transform.C * transform.C));
                var textRotation = Math.Atan2(transform.C, transform.A) * 180 / Math.PI;
                return new MapDxfText(
                    transform.Apply(text.Position),
                    text.Height * (textScale > 1e-12 ? textScale : 1),
                    text.RotationDegrees + textRotation,
                    text.Text,
                    text.HorizontalAlign,
                    text.VerticalAlign);
            default:
                return figure;
        }
    }

    /// <summary>
    /// 是否為「旋轉／鏡射 ＋ 等比例縮放」（圓與弧能保持原樣）。非等比例縮放要展成折線。
    /// </summary>
    private static bool TrySimilarity(
        MapDxfTransform transform,
        out double scale,
        out double determinant,
        out double axisDegrees)
    {
        var xLength = Math.Sqrt((transform.A * transform.A) + (transform.C * transform.C));
        var yLength = Math.Sqrt((transform.B * transform.B) + (transform.D * transform.D));
        var tolerance = 1e-9 * Math.Max(1, Math.Max(xLength, yLength));
        var orthogonal = Math.Abs((transform.A * transform.B) + (transform.C * transform.D)) <= tolerance;
        if (Math.Abs(xLength - yLength) > tolerance || !orthogonal || xLength < 1e-12)
        {
            scale = 0;
            determinant = 0;
            axisDegrees = 0;
            return false;
        }

        scale = xLength;
        determinant = (transform.A * transform.D) - (transform.B * transform.C);
        // 鏡射軸 φ：反射矩陣為 [[cos2φ, sin2φ], [sin2φ, -cos2φ]]（可帶負比例）。
        axisDegrees = 0.5 * Math.Atan2(transform.B, transform.A) * 180 / Math.PI;
        return true;
    }

    private static MapDxfPolyline TessellateCircle(MapDxfCircle circle, MapDxfTransform transform)
    {
        // 非等比例縮放只會出現在圖塊的「X/Y 比例不同」，實務上少見；0.5° 一段足以讓
        // 放大到單一圖塊時仍看不出多邊形（1440 段／全圓）。
        const int segments = 1440;
        var points = new MapDxfPoint[segments];
        for (var i = 0; i < segments; i++)
        {
            var angle = i * 2 * Math.PI / segments;
            points[i] = transform.Apply(new MapDxfPoint(
                circle.Center.X + (circle.Radius * Math.Cos(angle)),
                circle.Center.Y + (circle.Radius * Math.Sin(angle))));
        }

        return new MapDxfPolyline(points, Closed: true);
    }

    private static MapDxfPolyline TessellateArc(MapDxfArc arc, MapDxfTransform transform)
    {
        var span = NormalizeSpan(arc.StartDegrees, arc.EndDegrees);
        var segments = Math.Clamp((int)Math.Ceiling(span / 0.5), 8, 4096);
        var points = new MapDxfPoint[segments + 1];
        for (var i = 0; i <= segments; i++)
        {
            var angle = (arc.StartDegrees + (span * i / segments)) * Math.PI / 180;
            points[i] = transform.Apply(new MapDxfPoint(
                arc.Center.X + (arc.Radius * Math.Cos(angle)),
                arc.Center.Y + (arc.Radius * Math.Sin(angle))));
        }

        return new MapDxfPolyline(points, Closed: false);
    }

    // ── 邊界 ────────────────────────────────────────────────────────────────────

    private static MapDxfBounds? Measure(IReadOnlyList<MapDxfFigure> figures)
    {
        double minX = double.PositiveInfinity;
        double minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity;
        double maxY = double.NegativeInfinity;
        var any = false;

        void Include(double x, double y)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y))
            {
                return;
            }

            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x);
            maxY = Math.Max(maxY, y);
            any = true;
        }

        foreach (var figure in figures)
        {
            switch (figure)
            {
                case MapDxfPolyline polyline:
                    foreach (var point in polyline.Points)
                    {
                        Include(point.X, point.Y);
                    }

                    break;
                case MapDxfCircle circle:
                    Include(circle.Center.X - circle.Radius, circle.Center.Y - circle.Radius);
                    Include(circle.Center.X + circle.Radius, circle.Center.Y + circle.Radius);
                    break;
                case MapDxfArc arc:
                    Include(arc.Center.X + (arc.Radius * Math.Cos(arc.StartDegrees * Math.PI / 180)),
                        arc.Center.Y + (arc.Radius * Math.Sin(arc.StartDegrees * Math.PI / 180)));
                    Include(arc.Center.X + (arc.Radius * Math.Cos(arc.EndDegrees * Math.PI / 180)),
                        arc.Center.Y + (arc.Radius * Math.Sin(arc.EndDegrees * Math.PI / 180)));

                    // 弧可能掃過 0°／90°／180°／270°：那些點才是真正的極值，
                    // 只取兩端會讓一段大弧的邊界少掉一半（圖片被裁掉、圖釘位置跟著偏）。
                    var span = NormalizeSpan(arc.StartDegrees, arc.EndDegrees);
                    for (var quadrant = 0; quadrant < 4; quadrant++)
                    {
                        var cardinal = quadrant * 90.0;
                        var delta = ((cardinal - arc.StartDegrees) % 360 + 360) % 360;
                        if (delta <= span)
                        {
                            Include(
                                arc.Center.X + (arc.Radius * Math.Cos(cardinal * Math.PI / 180)),
                                arc.Center.Y + (arc.Radius * Math.Sin(cardinal * Math.PI / 180)));
                        }
                    }

                    break;
                case MapDxfHatch hatch:
                    foreach (var loop in hatch.Loops)
                    {
                        foreach (var point in loop)
                        {
                            Include(point.X, point.Y);
                        }
                    }

                    break;
                case MapDxfText text:
                {
                    var lines = text.Text.Split('\n');
                    var longest = 0;
                    foreach (var line in lines)
                    {
                        longest = Math.Max(longest, line.Length);
                    }

                    var textWidth = longest * text.Height * 0.7;
                    // 多行文字：行距約 1.3 個字高（與點陣化端的 linePitch 同一個量級），
                    // 不乘上這個量，第二行以後會掉出圖片下緣被裁掉。
                    var textHeight = text.Height * (1 + ((lines.Length - 1) * 1.3));
                    var left = text.HorizontalAlign switch
                    {
                        1 or 4 => text.Position.X - (textWidth / 2),
                        2 => text.Position.X - textWidth,
                        _ => text.Position.X,
                    };
                    var bottom = text.VerticalAlign switch
                    {
                        2 => text.Position.Y - (textHeight / 2),
                        3 => text.Position.Y - textHeight,
                        _ => text.Position.Y,
                    };
                    Include(left, bottom);
                    Include(left + textWidth, bottom + textHeight);
                    break;
                }
                default:
                    break;
            }
        }

        return any ? new MapDxfBounds(minX, minY, maxX, maxY) : null;
    }

    /// <summary>DXF 的弧一律由起角逆時針掃到迄角；迄角小於起角時跨過 0°。</summary>
    private static double NormalizeSpan(double startDegrees, double endDegrees)
    {
        var span = (endDegrees - startDegrees) % 360;
        return span < 0 ? span + 360 : span;
    }
}
