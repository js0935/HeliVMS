using System.Globalization;
using System.Text;

namespace HeliVMS.Storage;

/// <summary>人員基本資料 CSV 的一列（對應原廠 Pongee <c>Employee</c> 匯出格式，§473）。</summary>
public sealed record AccessEmployeeCsvRow(
    string CardNo,
    string Name,
    string? Password,
    string EmpId,
    string Department,
    string? PhotoPath,
    DateOnly? IssueDate,
    DateOnly? EnableDate,
    DateOnly? DisableDate,
    long? ClassId);

/// <summary>匯入時某一列的錯誤（列號從 1 起算）。</summary>
public sealed record AccessEmployeeCsvError(int Line, string CardNo, string Message);

/// <summary>解析結果：成功列、錯誤列、是否超過列數上限。</summary>
public sealed record AccessEmployeeCsvParseResult(
    IReadOnlyList<AccessEmployeeCsvRow> Rows,
    IReadOnlyList<AccessEmployeeCsvError> Errors,
    bool TooMany);

/// <summary>
/// 人員基本資料 CSV 匯入／匯出（§473），相容原廠（Pongee）匯出檔：
/// <code>
/// Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,
/// 王想祥,12345671,1111,,, ,, , ,2027/1/3,2027/1/3,2199/12/31, ,
/// </code>
/// <para>
/// 原廠檔是 <b>Big5（CP950）</b>、CRLF、表頭最後多一個逗號（第 14 欄空白）、日期 <c>yyyy/M/d</c>、
/// 空白欄位常是一個空格。匯入時先試 UTF-8，解不開就改用 Big5；欄位依表頭名稱對應（欄序可不同），
/// 沒有表頭才用原廠固定欄序。匯出時輸出原廠表頭＋Big5＋CRLF，原廠軟體可直接讀回。
/// </para>
/// <para>
/// 欄位對應：<c>Name</c>→姓名、<c>ID</c>→卡號、<c>Password</c>→密碼、<c>EmpID</c>→人員編號、
/// <c>Department</c>→部門名稱、<c>PhotoPath</c>→相片路徑、<c>Startdate</c>→發卡日期、
/// <c>EnableDate</c>→啟用日期、<c>DisableDate</c>→失效日期、<c>ClassID</c>→時間區群組編號；
/// <c>CarNo</c>／<c>CarPosition</c>／<c>Address</c> 本系統沒有對應欄位（匯入時忽略、匯出時留空）。
/// </para>
/// </summary>
public static class AccessEmployeeCsv
{
    /// <summary>一次匯入最多幾列。</summary>
    public const int MaxRows = 5000;

    /// <summary>CSV 文字長度上限。</summary>
    public const int MaxChars = 2_000_000;

    /// <summary>原廠匯出表頭（第 14 欄是空的，保留尾逗號以逐位元相容）。</summary>
    public const string VendorHeader = "Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,";

    private static readonly string[] KnownHeaders =
    [
        "name", "id", "password", "empid", "department", "photopath", "carno", "carposition",
        "address", "startdate", "enabledate", "disabledate", "classid",
    ];

    private static readonly Lazy<Encoding> Big5 = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(950);
    });

    /// <summary>把原廠（或本系統匯出）的位元組解成文字：先試 UTF-8，失敗改用 Big5。</summary>
    public static string DecodeBytes(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Big5.Value.GetString(bytes);
        }
    }

    /// <summary>把匯出文字編成原廠相容的位元組（Big5、無 BOM）。</summary>
    public static byte[] EncodeBytes(string text) => Big5.Value.GetBytes(text);

    /// <summary>讀檔並解析（自動判斷 UTF-8／Big5）。</summary>
    public static AccessEmployeeCsvParseResult ParseFile(string path)
        => Parse(DecodeBytes(File.ReadAllBytes(path)));

    /// <summary>把人員匯出成原廠格式並寫檔（Big5、CRLF）。回傳寫出的列數。</summary>
    public static int WriteFile(string path, IEnumerable<AccessEmployee> employees)
    {
        var csv = Format(employees);
        File.WriteAllBytes(path, EncodeBytes(csv));
        return csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1;
    }

    /// <summary>把人員轉成原廠格式 CSV 文字（含表頭、CRLF、尾逗號）。</summary>
    public static string Format(IEnumerable<AccessEmployee> employees)
    {
        var sb = new StringBuilder();
        sb.Append(VendorHeader).Append("\r\n");
        foreach (var e in employees)
        {
            sb.Append(Escape(e.Name)).Append(',');
            sb.Append(Escape(e.CardNo)).Append(',');
            sb.Append(Escape(e.Password ?? string.Empty)).Append(',');
            sb.Append(Escape(e.EmpId)).Append(',');
            sb.Append(Escape(e.DepartmentName ?? string.Empty)).Append(',');
            sb.Append(Escape(e.PhotoPath ?? string.Empty)).Append(',');
            sb.Append(",,"); // CarNo、CarPosition：本系統沒有對應欄位
            sb.Append(Escape(string.Empty)).Append(','); // Address
            sb.Append(FormatDate(e.IssueDate)).Append(',');
            sb.Append(FormatDate(e.EnableDate)).Append(',');
            sb.Append(FormatDate(e.DisableDate)).Append(',');
            sb.Append(e.TimeGroupId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append(',');
            sb.Append("\r\n");
        }

        return sb.ToString();
    }

    /// <summary>解析 CSV 文字；不丟例外，錯誤逐列收集。</summary>
    public static AccessEmployeeCsvParseResult Parse(string? csv)
    {
        var rows = new List<AccessEmployeeCsvRow>();
        var errors = new List<AccessEmployeeCsvError>();
        var tooMany = false;
        if (string.IsNullOrWhiteSpace(csv))
        {
            return new AccessEmployeeCsvParseResult(rows, errors, false);
        }

        if (csv.Length > MaxChars)
        {
            errors.Add(new AccessEmployeeCsvError(0, string.Empty, $"檔案超過 {MaxChars} 個字元上限"));
            return new AccessEmployeeCsvParseResult(rows, errors, false);
        }

        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int[]? map = null;
        var dataCount = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            var line = raw.Trim();
            var lineNo = i + 1;
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var fields = SplitFields(raw);
            if (map is null)
            {
                var headerMap = TryMapHeader(fields);
                if (headerMap is not null)
                {
                    map = headerMap;
                    continue;
                }

                map = DefaultMap();
            }

            if (dataCount >= MaxRows)
            {
                tooMany = true;
                break;
            }

            dataCount++;
            ParseLine(lineNo, fields, map, rows, errors);
        }

        return new AccessEmployeeCsvParseResult(rows, errors, tooMany);
    }

    /// <summary>依表頭名稱對應欄位索引；認不出（沒有 Name／ID）回 null，改用原廠固定欄序。</summary>
    private static int[]? TryMapHeader(List<string> fields)
    {
        var map = new int[KnownHeaders.Length];
        Array.Fill(map, -1);
        var found = 0;
        for (var i = 0; i < fields.Count; i++)
        {
            var name = fields[i].Trim().Trim('\uFEFF').ToLowerInvariant();
            var idx = Array.IndexOf(KnownHeaders, name);
            if (idx >= 0 && map[idx] < 0)
            {
                map[idx] = i;
                found++;
            }
        }

        return found >= 2 && map[0] >= 0 && map[1] >= 0 ? map : null;
    }

    private static int[] DefaultMap()
    {
        var map = new int[KnownHeaders.Length];
        for (var i = 0; i < map.Length; i++)
        {
            map[i] = i;
        }

        return map;
    }

    private static void ParseLine(
        int lineNo, List<string> fields, int[] map, List<AccessEmployeeCsvRow> rows, List<AccessEmployeeCsvError> errors)
    {
        string Field(int idx)
            => idx >= 0 && idx < map.Length && map[idx] >= 0 && map[idx] < fields.Count ? fields[map[idx]].Trim() : string.Empty;

        var name = Field(0);
        var cardNo = Field(1);
        if (name.Length == 0)
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, "姓名不能是空白"));
            return;
        }

        if (cardNo.Length == 0)
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, name, "卡號（ID）不能是空白"));
            return;
        }

        if (cardNo.Length > AccessLimits.MaxCardNoLength)
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, $"卡號長度不可超過 {AccessLimits.MaxCardNoLength} 個字元"));
            return;
        }

        if (name.Length > AccessLimits.MaxNameLength)
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, $"姓名長度不可超過 {AccessLimits.MaxNameLength} 個字元"));
            return;
        }

        if (!TryParseDate(Field(9), out var issue, out var issueError))
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, $"Startdate {issueError}"));
            return;
        }

        if (!TryParseDate(Field(10), out var enable, out var enableError))
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, $"EnableDate {enableError}"));
            return;
        }

        if (!TryParseDate(Field(11), out var disable, out var disableError))
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, $"DisableDate {disableError}"));
            return;
        }

        if (issue is { } i1 && enable is { } e1 && e1 < i1)
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, "啟用日期不可早於發卡日期"));
            return;
        }

        if (enable is { } e2 && disable is { } d2 && d2 < e2)
        {
            errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, "失效日期不可早於啟用日期"));
            return;
        }

        long? classId = null;
        var classText = Field(12);
        if (classText.Length > 0)
        {
            if (!long.TryParse(classText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                errors.Add(new AccessEmployeeCsvError(lineNo, cardNo, "ClassID 必須是數字"));
                return;
            }

            classId = parsed;
        }

        rows.Add(new AccessEmployeeCsvRow(
            cardNo,
            name,
            NullIfBlank(Field(2)),
            Field(3),
            Field(4),
            NullIfBlank(Field(5)),
            issue,
            enable,
            disable,
            classId));
    }

    private static string? NullIfBlank(string value) => value.Length == 0 ? null : value;

    private static bool TryParseDate(string text, out DateOnly? date, out string error)
    {
        date = null;
        error = string.Empty;
        if (text.Length == 0)
        {
            return true;
        }

        string[] formats = ["yyyy/M/d", "yyyy-MM-dd", "yyyy/MM/dd", "yyyy-M-d", "yyyyMMdd"];
        if (DateOnly.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }

        error = $"日期格式錯誤（{text}），請用 yyyy/M/d 或 yyyy-MM-dd";
        return false;
    }

    private static string FormatDate(DateOnly? date)
        => date?.ToString("yyyy/M/d", CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Escape(string value)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        return value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }

    private static List<string> SplitFields(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }
}
