using System.Globalization;
using System.Text;

namespace HeliVMS.Storage;

/// <summary>
/// 合併查詢條件（§266，對應 Pongee <c>frmInquiry</c>）：部門／人員姓名／員工編號／卡號／日期範圍／
/// 控制器／門／放行狀態／方向；全部 null＝不過濾。occurred 區間左閉右開。
/// </summary>
public sealed record AccessInquiryQuery(
    long? DepartmentId = null,
    string? Employee = null,
    string? EmpId = null,
    string? CardNo = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    long? DeviceId = null,
    long? DoorId = null,
    bool? Granted = null,
    string? Direction = null,
    int Limit = AccessEventInquiryRepository.DefaultLimit);

/// <summary>合併查詢的一列（§266）：刷卡事件＋門／控制器名稱＋人員／部門（依卡號對應，對不到為 null）。</summary>
public sealed record AccessInquiryRow(
    long EventId,
    DateTime OccurredAtUtc,
    string CardNo,
    string Direction,
    bool Granted,
    string Reason,
    long DoorId,
    string? DoorName,
    long DeviceId,
    string? DeviceName,
    string? EmpId,
    string? EmployeeName,
    string? DepartmentName);

/// <summary>合併查詢結果（§266）：<see cref="Truncated"/>＝還有更多列（已達上限）。</summary>
public sealed record AccessInquiryResult(IReadOnlyList<AccessInquiryRow> Rows, int Limit, bool Truncated);

/// <summary>
/// 合併查詢倉儲（§266，唯讀）：把 <c>door_events</c> 與 <c>access_doors</c>／<c>access_devices</c>／
/// <c>access_employees</c>（依 <c>card_no = card_id</c>）／<c>access_departments</c> 兜起來，
/// 依 frmInquiry 的條件查詢。不寫任何資料、不下發。
/// </summary>
public sealed class AccessEventInquiryRepository
{
    /// <summary>預設上限。</summary>
    public const int DefaultLimit = 100;

    /// <summary>上限（與可通行卡查詢同為 500）。</summary>
    public const int MaxLimit = 500;

    /// <summary>報表查詢上限（§267：自訂報表／每日日期檔用，較寬但仍有界）。</summary>
    public const int ReportMaxLimit = 5000;

    private readonly SqliteStore _store;

    public AccessEventInquiryRepository(SqliteStore store) => _store = store;

    /// <summary>依條件查詢；<paramref name="q"/> 的 Limit 會被夾在 1–<see cref="MaxLimit"/>。</summary>
    public AccessInquiryResult Search(AccessInquiryQuery q) => SearchCore(q, MaxLimit);

    /// <summary>報表查詢（§267）：同 <see cref="Search"/>，但上限放寬到 <see cref="ReportMaxLimit"/>。</summary>
    public AccessInquiryResult SearchReport(AccessInquiryQuery q) => SearchCore(q, ReportMaxLimit);

    private AccessInquiryResult SearchCore(AccessInquiryQuery q, int maxLimit)
    {
        ArgumentNullException.ThrowIfNull(q);

        var direction = NormalizeDirection(q.Direction);
        var limit = Math.Clamp(q.Limit <= 0 ? DefaultLimit : q.Limit, 1, maxLimit);

        var where = new List<string>();
        if (q.DepartmentId is not null) where.Add("m.department_id = $dep");
        if (!string.IsNullOrWhiteSpace(q.Employee)) where.Add("m.name LIKE $emp ESCAPE '\\'");
        if (!string.IsNullOrWhiteSpace(q.EmpId)) where.Add("m.emp_id LIKE $empid ESCAPE '\\'");
        if (!string.IsNullOrWhiteSpace(q.CardNo)) where.Add("e.card_id LIKE $card ESCAPE '\\'");
        if (q.FromUtc is not null) where.Add("e.occurred_at_utc >= $from");
        if (q.ToUtc is not null) where.Add("e.occurred_at_utc < $to");
        if (q.DeviceId is not null) where.Add("e.device_id = $dev");
        if (q.DoorId is not null) where.Add("e.door_id = $door");
        if (q.Granted is { } granted) where.Add($"e.granted = {(granted ? 1 : 0)}");
        if (direction is not null) where.Add("e.direction = $dir");

        var sql =
            """
            SELECT e.id, e.occurred_at_utc, e.card_id, e.direction, e.granted, e.reason,
                   e.door_id, d.name, e.device_id, v.name,
                   m.emp_id, m.name, p.name
            FROM door_events e
            LEFT JOIN access_doors d ON d.id = e.door_id
            LEFT JOIN access_devices v ON v.id = e.device_id
            LEFT JOIN access_employees m ON m.card_no = e.card_id
            LEFT JOIN access_departments p ON p.id = m.department_id
            """;
        if (where.Count > 0)
        {
            sql += " WHERE " + string.Join(" AND ", where);
        }

        sql += " ORDER BY e.occurred_at_utc DESC, e.id DESC LIMIT $lim;";

        var rows = _store.Query(sql, reader =>
        {
            var list = new List<AccessInquiryRow>();
            while (reader.Read())
            {
                list.Add(new AccessInquiryRow(
                    reader.GetInt64(0),
                    SqliteStore.FromIso(reader.GetString(1)),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt32(4) != 0,
                    reader.GetString(5),
                    reader.GetInt64(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.GetInt64(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12)));
            }

            return list;
        }, cmd =>
        {
            if (q.DepartmentId is { } dep) cmd.Parameters.AddWithValue("$dep", dep);
            if (!string.IsNullOrWhiteSpace(q.Employee)) cmd.Parameters.AddWithValue("$emp", LikePattern(q.Employee));
            if (!string.IsNullOrWhiteSpace(q.EmpId)) cmd.Parameters.AddWithValue("$empid", LikePattern(q.EmpId));
            if (!string.IsNullOrWhiteSpace(q.CardNo)) cmd.Parameters.AddWithValue("$card", LikePattern(q.CardNo));
            if (q.FromUtc is { } from) cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(from));
            if (q.ToUtc is { } to) cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(to));
            if (q.DeviceId is { } dev) cmd.Parameters.AddWithValue("$dev", dev);
            if (q.DoorId is { } door) cmd.Parameters.AddWithValue("$door", door);
            if (direction is not null) cmd.Parameters.AddWithValue("$dir", direction);
            cmd.Parameters.AddWithValue("$lim", limit + 1);
        });

        var truncated = rows.Count > limit;
        if (truncated)
        {
            rows = rows.GetRange(0, limit);
        }

        return new AccessInquiryResult(rows, limit, truncated);
    }

    private static string? NormalizeDirection(string? direction)
    {
        if (string.IsNullOrWhiteSpace(direction))
        {
            return null;
        }

        var normalized = direction.Trim();
        if (normalized.Equals("In", StringComparison.OrdinalIgnoreCase))
        {
            return "In";
        }

        if (normalized.Equals("Out", StringComparison.OrdinalIgnoreCase))
        {
            return "Out";
        }

        throw new ArgumentException("方向必須是 In 或 Out。", nameof(direction));
    }

    private static string LikePattern(string text)
        => "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
}

/// <summary>合併查詢 CSV 輸出（§266）：UTF-8（呼叫端加 BOM）、CRLF、欄位含逗號／引號／換行時加引號。</summary>
public static class AccessInquiryCsv
{
    /// <summary>欄位標題（繁體中文）。</summary>
    public static readonly string[] Header =
    [
        "時間(UTC)", "卡號", "方向", "結果", "原因", "門", "控制器", "員工編號", "姓名", "部門",
    ];

    /// <summary>輸出完整 CSV（含標題列，不含 BOM）。</summary>
    public static string Render(IReadOnlyList<AccessInquiryRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var sb = new StringBuilder();
        sb.Append(string.Join(",", Header.Select(Field))).Append("\r\n");
        foreach (var r in rows)
        {
            sb.Append(string.Join(",", new[]
            {
                SqliteStore.Iso(r.OccurredAtUtc),
                r.CardNo,
                r.Direction,
                r.Granted ? "放行" : "拒絕",
                r.Reason,
                r.DoorName ?? string.Empty,
                r.DeviceName ?? string.Empty,
                r.EmpId ?? string.Empty,
                r.EmployeeName ?? string.Empty,
                r.DepartmentName ?? string.Empty,
            }.Select(Field))).Append("\r\n");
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
