namespace HeliVMS.Storage;

/// <summary>
/// 查詢卡機可通行卡的一列（§246）：把 <c>Person</c>（人員↔門對應）、<c>Employee</c>（人員基本資料）、
/// <c>Door</c>（門）、<c>Device</c>（控制器）與門綁定的時間群組兜在一起。
/// 對應 Pongee <c>frmInquireReader</c>（<c>SELECT * FROM TgSetting WHERE DoorNo=… AND …</c>、
/// <c>FROM Employee ORDER BY …</c>）。
/// </summary>
public sealed record AccessReaderInquiryRow(
    string CardNo,
    string? EmployeeName,
    string? EmpId,
    string? DepartmentName,
    string Mode,
    long DoorId,
    string DoorName,
    int DoorAddress,
    long DeviceId,
    string DeviceName);

/// <summary>查詢結果（§246）：<see cref="Truncated"/>＝符合條件者超過上限，只回了前 <see cref="Limit"/> 筆。</summary>
public sealed record AccessReaderInquiryResult(
    IReadOnlyList<AccessReaderInquiryRow> Rows,
    int Limit,
    bool Truncated);

/// <summary>
/// 查詢卡機可通行卡（§246，唯讀）：依控制器（<c>deviceId</c>）、時間區群組
/// （<c>timeGroupId</c>，對應門綁定的 <c>time_group_id</c>）與卡號（<c>cardNo</c>，前綴比對）
/// 反查 <c>access_person_doors</c> 的對應，並帶出對應的人員資料（找不到人員時姓名等為 null）。
/// 只查不寫、不下發。
/// </summary>
public sealed class AccessReaderInquiryRepository
{
    /// <summary>預設回傳筆數上限。</summary>
    public const int DefaultLimit = 100;

    /// <summary>單次查詢上限（避免一次撈爆記憶體）。</summary>
    public const int MaxLimit = 500;

    private readonly SqliteStore _store;

    public AccessReaderInquiryRepository(SqliteStore store) => _store = store;

    /// <summary>
    /// 查詢可通行卡；<paramref name="limit"/> 夾在 1–<see cref="MaxLimit"/> 之間（0 或負數用預設值）。
    /// <paramref name="cardNo"/> 以 LIKE 前綴比對（空＝不過濾）。
    /// </summary>
    public AccessReaderInquiryResult Search(
        long? deviceId = null,
        long? timeGroupId = null,
        string? cardNo = null,
        int limit = DefaultLimit)
    {
        var effectiveLimit = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        var cardPrefix = (cardNo ?? string.Empty).Trim();

        var rows = _store.Query(
            """
            SELECT p.card_no, e.name, e.emp_id, d.name, p.mode,
                   door.id, door.name, door.address, dev.id, dev.name
            FROM access_person_doors p
            JOIN access_doors door ON CAST(door.address AS TEXT) = p.door_no
            JOIN access_devices dev ON dev.id = door.device_id
            LEFT JOIN access_employees e ON e.card_no = p.card_no
            LEFT JOIN access_departments d ON d.id = e.department_id
            WHERE ($dev IS NULL OR dev.id = $dev)
              AND ($tg IS NULL OR door.time_group_id = $tg)
              AND ($card = '' OR p.card_no LIKE $card || '%')
            ORDER BY p.card_no, dev.id, door.address, p.id
            LIMIT $limit;
            """,
            static r =>
            {
                var list = new List<AccessReaderInquiryRow>();
                while (r.Read())
                {
                    list.Add(new AccessReaderInquiryRow(
                        r.GetString(0),
                        r.IsDBNull(1) ? null : r.GetString(1),
                        r.IsDBNull(2) ? null : r.GetString(2),
                        r.IsDBNull(3) ? null : r.GetString(3),
                        r.GetString(4),
                        r.GetInt64(5),
                        r.GetString(6),
                        r.GetInt32(7),
                        r.GetInt64(8),
                        r.GetString(9)));
                }

                return list;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$dev", (object?)deviceId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tg", (object?)timeGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$card", cardPrefix);
                cmd.Parameters.AddWithValue("$limit", effectiveLimit + 1);
            });

        var truncated = rows.Count > effectiveLimit;
        if (truncated)
        {
            rows.RemoveRange(effectiveLimit, rows.Count - effectiveLimit);
        }

        return new AccessReaderInquiryResult(rows, effectiveLimit, truncated);
    }

    /// <summary>控制器是否存在（API 用來決定 404）。</summary>
    public bool DeviceExists(long deviceId) => _store.Query(
        "SELECT 1 FROM access_devices WHERE id = $id;",
        static r => r.Read(),
        cmd => cmd.Parameters.AddWithValue("$id", deviceId));

    /// <summary>時間區群組是否存在（API 用來決定 404）。</summary>
    public bool TimeGroupExists(long timeGroupId) => _store.Query(
        "SELECT 1 FROM access_time_groups WHERE id = $id;",
        static r => r.Read(),
        cmd => cmd.Parameters.AddWithValue("$id", timeGroupId));
}
