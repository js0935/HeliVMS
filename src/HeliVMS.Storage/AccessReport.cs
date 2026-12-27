using System.Globalization;
using System.Text;

namespace HeliVMS.Storage;

/// <summary>
/// 自訂報表欄位（§267，對應 Pongee <c>frmSetReport</c>）：勾選要輸出哪些欄位；
/// 預設全部勾選。以逗號字串（<c>time,cardNo,result,…</c>）解析，空字串＝全部。
/// </summary>
public sealed record AccessReportColumns(
    bool Time = true,
    bool CardNo = true,
    bool Result = true,
    bool Reason = true,
    bool Door = true,
    bool Device = true,
    bool EmpId = true,
    bool Employee = true,
    bool Department = true)
{
    /// <summary>全部欄位。</summary>
    public static AccessReportColumns All { get; } = new();

    /// <summary>合法的欄位鍵（依輸出順序）。</summary>
    public static readonly string[] Keys =
    [
        "time", "cardNo", "result", "reason", "door", "device", "empId", "employee", "department",
    ];

    /// <summary>
    /// 解析逗號分隔的欄位清單（不分大小寫）；null／空白＝全部；含不認識的鍵回 <c>false</c>。
    /// </summary>
    public static bool TryParse(string? spec, out AccessReportColumns columns)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            columns = All;
            return true;
        }

        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var normalized = Keys.FirstOrDefault(k => k.Equals(token, StringComparison.OrdinalIgnoreCase));
            if (normalized is null)
            {
                columns = All;
                return false;
            }

            selected.Add(normalized);
        }

        if (selected.Count == 0)
        {
            columns = All;
            return true;
        }

        columns = new AccessReportColumns(
            selected.Contains("time"),
            selected.Contains("cardNo"),
            selected.Contains("result"),
            selected.Contains("reason"),
            selected.Contains("door"),
            selected.Contains("device"),
            selected.Contains("empId"),
            selected.Contains("employee"),
            selected.Contains("department"));
        return true;
    }

    /// <summary>依勾選順序輸出欄位標題（繁體中文）。</summary>
    public IReadOnlyList<string> Headers()
    {
        var list = new List<string>();
        if (Time) list.Add("時間(UTC)");
        if (CardNo) list.Add("卡號");
        if (Result) list.Add("結果");
        if (Reason) list.Add("原因");
        if (Door) list.Add("門");
        if (Device) list.Add("控制器");
        if (EmpId) list.Add("員工編號");
        if (Employee) list.Add("姓名");
        if (Department) list.Add("部門");
        return list;
    }

    /// <summary>依勾選順序輸出一列的欄位值。</summary>
    public IReadOnlyList<string> Fields(AccessInquiryRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var list = new List<string>();
        if (Time) list.Add(SqliteStore.Iso(row.OccurredAtUtc));
        if (CardNo) list.Add(row.CardNo);
        if (Result) list.Add(row.Granted ? "放行" : "拒絕");
        if (Reason) list.Add(row.Reason);
        if (Door) list.Add(row.DoorName ?? string.Empty);
        if (Device) list.Add(row.DeviceName ?? string.Empty);
        if (EmpId) list.Add(row.EmpId ?? string.Empty);
        if (Employee) list.Add(row.EmployeeName ?? string.Empty);
        if (Department) list.Add(row.DepartmentName ?? string.Empty);
        return list;
    }
}

/// <summary>自訂報表 CSV 輸出（§267）：UTF-8（呼叫端加 BOM）、CRLF、欄位跳脫。</summary>
public static class AccessReportCsv
{
    /// <summary>輸出 CSV（含標題列，不含 BOM）。</summary>
    public static string Render(IReadOnlyList<AccessInquiryRow> rows, AccessReportColumns columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(columns);
        var sb = new StringBuilder();
        sb.Append(string.Join(",", columns.Headers().Select(Field))).Append("\r\n");
        foreach (var row in rows)
        {
            sb.Append(string.Join(",", columns.Fields(row).Select(Field))).Append("\r\n");
        }

        return sb.ToString();
    }

    private static string Field(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }
}

/// <summary>每日日期檔（§267，<c>frmSaveAs</c> 的「另存每日日期檔」）：一天一個檔案。</summary>
public sealed record AccessDailyFile(string Date, string FileName, string Content);

/// <summary>每日日期檔分組（§267）：依本地日期（UTC＋偏移）分檔，檔名 <c>access-YYYYMMDD.txt</c>。</summary>
public static class AccessDailyReport
{
    /// <summary>把查詢結果依本地日期分檔；沒有資料回空清單；依日期升冪。</summary>
    public static IReadOnlyList<AccessDailyFile> Build(
        IReadOnlyList<AccessInquiryRow> rows,
        AccessReportColumns columns,
        TimeSpan utcOffset)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(columns);
        var groups = rows
            .GroupBy(r => DateOnly.FromDateTime(r.OccurredAtUtc + utcOffset))
            .OrderBy(g => g.Key)
            .ToList();
        var files = new List<AccessDailyFile>(groups.Count);
        foreach (var group in groups)
        {
            var date = group.Key.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            files.Add(new AccessDailyFile(
                group.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                $"access-{date}.txt",
                AccessReportCsv.Render(group.ToList(), columns)));
        }

        return files;
    }
}
