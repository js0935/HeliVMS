using System.Globalization;
using System.Text;

namespace HeliVMS.Storage;

/// <summary>資料庫維護的現況摘要（§247）：進出記錄數、稽核筆數與 DB 檔大小。</summary>
public sealed record DatabaseMaintenanceSummary(
    long DoorEvents,
    long AuditEntries,
    long DatabaseBytes);

/// <summary>壓縮（VACUUM）的結果（§247）：壓縮前後 DB 檔大小。</summary>
public sealed record DatabaseVacuumResult(long BeforeBytes, long AfterBytes);

/// <summary>
/// 匯出／匯入進出記錄的報告（§247）：<see cref="DryRun"/>＝只預檢不寫入；
/// <see cref="Imported"/> 是實際寫入的筆數（乾跑一律 0）。
/// </summary>
public sealed record DoorEventImportReport(
    int Total,
    int Valid,
    int Invalid,
    int Duplicates,
    int Imported,
    bool DryRun,
    IReadOnlyList<string> Errors);

/// <summary>
/// 資料庫維護（§247）：對應 Pongee <c>frmDatabase</c>（<c>Opclear</c> 清除進出記錄、
/// <c>Opcompare</c> 壓縮資料庫、<c>Opexport</c>／<c>Opimport</c> 匯出／匯入、<c>Opimold</c> 匯入舊資料庫、
/// <c>delete from History</c>、<c>opPeriod</c>／<c>opDate</c> 保留自某日起的資料）。
///
/// <para>
/// 全部都是本機 DB 操作、不涉硬體、不下發任何卡機命令。「保留自某日起」＝把該日期之前的進出記錄刪掉；
/// 「清除 History」對應到本機稽核記錄 <c>audit_log</c>（可指定清除該時間之前的項目）。
/// 匯出／匯入有列數上限，匯入一律支援乾跑（預檢），不會在乾跑時寫入任何資料。
/// </para>
/// </summary>
public sealed class DatabaseMaintenanceRepository
{
    /// <summary>單次匯出上限。</summary>
    public const int MaxExportRows = 50000;

    /// <summary>單次匯入上限（超過整批拒絕）。</summary>
    public const int MaxImportRows = 10000;

    /// <summary>報告最多帶幾條錯誤訊息（其餘只計數）。</summary>
    public const int MaxReportedErrors = 20;

    private readonly SqliteStore _store;

    public DatabaseMaintenanceRepository(SqliteStore store) => _store = store;

    /// <summary>目前進出記錄筆數、稽核筆數與 DB 檔大小（含 WAL）。</summary>
    public DatabaseMaintenanceSummary Summary()
    {
        var events = _store.Query("SELECT COUNT(*) FROM door_events;", static r => r.Read() ? r.GetInt64(0) : 0);
        var audits = _store.Query("SELECT COUNT(*) FROM audit_log;", static r => r.Read() ? r.GetInt64(0) : 0);
        return new DatabaseMaintenanceSummary(events, audits, FileBytes(_store.DatabasePath));
    }

    /// <summary>
    /// 清除進出記錄（<c>Opclear</c>；<paramref name="beforeUtc"/> 有值時＝只刪該時間之前的，即
    /// 「保留自某日起的資料」）。回傳刪掉幾筆。
    /// </summary>
    public int ClearDoorEvents(DateTime? beforeUtc = null)
    {
        if (beforeUtc is { } before)
        {
            var iso = SqliteStore.Iso(before);
            var count = _store.Query(
                "SELECT COUNT(*) FROM door_events WHERE occurred_at_utc < $t;",
                static r => r.Read() ? r.GetInt32(0) : 0,
                cmd => cmd.Parameters.AddWithValue("$t", iso));
            if (count > 0)
            {
                _store.Execute(
                    "DELETE FROM door_events WHERE occurred_at_utc < $t;",
                    cmd => cmd.Parameters.AddWithValue("$t", iso));
            }

            return count;
        }

        var all = _store.Query("SELECT COUNT(*) FROM door_events;", static r => r.Read() ? r.GetInt32(0) : 0);
        if (all > 0)
        {
            _store.Execute("DELETE FROM door_events;");
        }

        return all;
    }

    /// <summary>
    /// 清除事件歷史（<c>delete from History</c>；本機對應 <c>audit_log</c>）：
    /// <paramref name="beforeUtc"/> 有值時只刪該時間之前的。回傳刪掉幾筆。
    /// </summary>
    public int ClearAuditLog(DateTime? beforeUtc = null)
    {
        if (beforeUtc is { } before)
        {
            var iso = SqliteStore.Iso(before);
            var count = _store.Query(
                "SELECT COUNT(*) FROM audit_log WHERE occurred_at < $t;",
                static r => r.Read() ? r.GetInt32(0) : 0,
                cmd => cmd.Parameters.AddWithValue("$t", iso));
            if (count > 0)
            {
                _store.Execute(
                    "DELETE FROM audit_log WHERE occurred_at < $t;",
                    cmd => cmd.Parameters.AddWithValue("$t", iso));
            }

            return count;
        }

        var all = _store.Query("SELECT COUNT(*) FROM audit_log;", static r => r.Read() ? r.GetInt32(0) : 0);
        if (all > 0)
        {
            _store.Execute("DELETE FROM audit_log;");
        }

        return all;
    }

    /// <summary>壓縮資料庫（<c>Opcompare</c>＝<c>VACUUM</c>），回傳壓縮前後檔案大小。</summary>
    public DatabaseVacuumResult Vacuum()
    {
        var before = FileBytes(_store.DatabasePath);
        _store.Execute("VACUUM;");
        var after = FileBytes(_store.DatabasePath);
        return new DatabaseVacuumResult(before, after);
    }

    /// <summary>
    /// 匯出進出記錄為 CSV（<c>Opexport</c>）：表頭
    /// <c>device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw</c>；
    /// 依時間排序，最多 <see cref="MaxExportRows"/> 列。
    /// </summary>
    public string ExportDoorEventsCsv(int limit = MaxExportRows)
    {
        var effective = limit <= 0 ? MaxExportRows : Math.Min(limit, MaxExportRows);
        var rows = _store.Query(
            """
            SELECT device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, COALESCE(raw, '')
            FROM door_events
            ORDER BY occurred_at_utc, id
            LIMIT $limit;
            """,
            static r =>
            {
                var list = new List<string>();
                while (r.Read())
                {
                    list.Add(string.Join(",",
                        r.GetInt32(0).ToString(CultureInfo.InvariantCulture),
                        r.GetInt32(1).ToString(CultureInfo.InvariantCulture),
                        CsvQuote(r.GetString(2)),
                        CsvQuote(r.GetString(3)),
                        r.GetInt32(4) != 0 ? "1" : "0",
                        CsvQuote(r.GetString(5)),
                        CsvQuote(r.GetString(6)),
                        CsvQuote(r.GetString(7))));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$limit", effective));

        var sb = new StringBuilder();
        sb.AppendLine("device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw");
        foreach (var row in rows)
        {
            sb.AppendLine(row);
        }

        return sb.ToString();
    }

    /// <summary>
    /// 匯入進出記錄 CSV（<c>Opimport</c>）：先預檢（格式、上限、重複），
    /// <paramref name="dryRun"/>＝true 時只回報不寫入。重複以
    /// <c>(device_id, door_id, card_id, occurred_at_utc)</c> 判斷。
    /// </summary>
    public DoorEventImportReport ImportDoorEventsCsv(string? csv, bool dryRun)
    {
        var text = csv ?? string.Empty;
        var lines = ParseCsvLines(text);
        var errors = new List<string>();
        var total = 0;
        var valid = 0;
        var invalid = 0;
        var duplicates = 0;
        var imported = 0;
        var toInsert = new List<(int DeviceId, int DoorId, string CardId, string Direction, bool Granted, string Reason, string OccurredAt, string Raw)>();

        foreach (var fields in lines)
        {
            if (fields.Count == 0 || (fields.Count == 1 && fields[0].Trim().Length == 0))
            {
                continue;
            }

            if (total == 0 && fields.Count > 0 && fields[0].Trim().Equals("device_id", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            total++;
            if (total > MaxImportRows)
            {
                return new DoorEventImportReport(
                    0, 0, 0, 0, 0, dryRun,
                    [$"匯入列數超過上限（最多 {MaxImportRows} 列），整批未處理。"]);
            }

            if (!TryParseCsvRow(fields, out var row, out var error))
            {
                invalid++;
                AddError(errors, $"第 {total} 列：{error}");
                continue;
            }

            if (ExistsEvent(row.DeviceId, row.DoorId, row.CardId, row.OccurredAt)
                || toInsert.Any(r =>
                    r.DeviceId == row.DeviceId && r.DoorId == row.DoorId
                    && r.CardId == row.CardId && r.OccurredAt == row.OccurredAt))
            {
                duplicates++;
                continue;
            }

            valid++;
            toInsert.Add(row);
        }

        if (!dryRun)
        {
            foreach (var row in toInsert)
            {
                InsertEvent(row.DeviceId, row.DoorId, row.CardId, row.Direction, row.Granted, row.Reason, row.OccurredAt, row.Raw);
                imported++;
            }
        }

        return new DoorEventImportReport(total, valid, invalid, duplicates, imported, dryRun, errors);
    }

    /// <summary>
    /// 匯入舊資料庫（<c>Opimold</c>）：從另一個 SQLite 檔的 <c>door_events</c> 讀出並匯入本機；
    /// 有列數上限、重複判斷與乾跑（<paramref name="dryRun"/>）。
    /// </summary>
    public DoorEventImportReport ImportLegacyDatabase(string? path, bool dryRun)
    {
        var file = (path ?? string.Empty).Trim();
        if (file.Length == 0)
        {
            throw new ArgumentException("請指定舊資料庫檔案路徑。", nameof(path));
        }

        if (!File.Exists(file))
        {
            throw new ArgumentException($"找不到舊資料庫檔案：{file}", nameof(path));
        }

        if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(_store.DatabasePath), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("舊資料庫不可與目前使用中的資料庫是同一個檔案。", nameof(path));
        }

        using var legacy = new SqliteStore(file);
        var hasTable = legacy.Query(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'door_events';",
            static r => r.Read() ? r.GetInt32(0) : 0);
        if (hasTable == 0)
        {
            throw new ArgumentException("舊資料庫沒有 door_events 資料表。", nameof(path));
        }

        var rows = legacy.Query(
            """
            SELECT device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, COALESCE(raw, '')
            FROM door_events
            ORDER BY id
            LIMIT $limit;
            """,
            static r =>
            {
                var list = new List<(int, int, string, string, bool, string, string, string)>();
                while (r.Read())
                {
                    list.Add((
                        r.GetInt32(0),
                        r.GetInt32(1),
                        r.GetString(2),
                        r.GetString(3),
                        r.GetInt32(4) != 0,
                        r.GetString(5),
                        r.GetString(6),
                        r.GetString(7)));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$limit", MaxImportRows + 1));

        if (rows.Count > MaxImportRows)
        {
            return new DoorEventImportReport(
                0, 0, 0, 0, 0, dryRun,
                [$"舊資料庫的進出記錄超過上限（最多 {MaxImportRows} 列），整批未處理。"]);
        }

        var valid = 0;
        var duplicates = 0;
        var imported = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var key = $"{row.Item1}|{row.Item2}|{row.Item3}|{row.Item7}";
            if (ExistsEvent(row.Item1, row.Item2, row.Item3, row.Item7) || !seen.Add(key))
            {
                duplicates++;
                continue;
            }

            valid++;
            if (!dryRun)
            {
                InsertEvent(row.Item1, row.Item2, row.Item3, row.Item4, row.Item5, row.Item6, row.Item7, row.Item8);
                imported++;
            }
        }

        return new DoorEventImportReport(rows.Count, valid, 0, duplicates, imported, dryRun, []);
    }

    private bool ExistsEvent(int deviceId, int doorId, string cardId, string occurredAtUtc)
        => _store.Query(
            """
            SELECT 1 FROM door_events
            WHERE device_id = $d AND door_id = $door AND card_id = $c AND occurred_at_utc = $t
            LIMIT 1;
            """,
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$door", doorId);
                cmd.Parameters.AddWithValue("$c", cardId);
                cmd.Parameters.AddWithValue("$t", occurredAtUtc);
            });

    private void InsertEvent(
        int deviceId,
        int doorId,
        string cardId,
        string direction,
        bool granted,
        string reason,
        string occurredAtUtc,
        string raw)
        => _store.Execute(
            """
            INSERT INTO door_events (device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, raw)
            VALUES ($d, $door, $c, $dir, $g, $r, $t, $raw);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$door", doorId);
                cmd.Parameters.AddWithValue("$c", cardId);
                cmd.Parameters.AddWithValue("$dir", direction);
                cmd.Parameters.AddWithValue("$g", granted ? 1 : 0);
                cmd.Parameters.AddWithValue("$r", reason);
                cmd.Parameters.AddWithValue("$t", occurredAtUtc);
                cmd.Parameters.AddWithValue("$raw", raw ?? string.Empty);
            });

    private static bool TryParseCsvRow(
        IReadOnlyList<string> fields,
        out (int DeviceId, int DoorId, string CardId, string Direction, bool Granted, string Reason, string OccurredAt, string Raw) row,
        out string error)
    {
        row = default;
        error = string.Empty;
        if (fields.Count < 7)
        {
            error = "欄位數不足（需要 7–8 欄）。";
            return false;
        }

        if (!int.TryParse(fields[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var deviceId) || deviceId < 0
            || !int.TryParse(fields[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var doorId) || doorId < 0)
        {
            error = "device_id／door_id 必須是非負整數。";
            return false;
        }

        var cardId = fields[2].Trim();
        if (cardId.Length == 0)
        {
            error = "card_id 不能是空白。";
            return false;
        }

        var direction = fields[3].Trim();
        if (direction is not ("In" or "Out"))
        {
            error = "direction 必須是 In 或 Out。";
            return false;
        }

        bool granted;
        var grantedText = fields[4].Trim();
        if (grantedText is "1" or "true" or "True")
        {
            granted = true;
        }
        else if (grantedText is "0" or "false" or "False")
        {
            granted = false;
        }
        else
        {
            error = "granted 必須是 0／1 或 true／false。";
            return false;
        }

        var occurredText = fields[6].Trim();
        if (!DateTime.TryParse(occurredText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var occurred))
        {
            error = "occurred_at_utc 必須是 ISO 時間。";
            return false;
        }

        row = (
            deviceId,
            doorId,
            cardId,
            direction,
            granted,
            fields[5].Trim(),
            SqliteStore.Iso(occurred),
            fields.Count > 7 ? fields[7] : string.Empty);
        return true;
    }

    private static void AddError(List<string> errors, string message)
    {
        if (errors.Count < MaxReportedErrors)
        {
            errors.Add(message);
        }
    }

    /// <summary>極簡 CSV 解析：支援雙引號包欄位、欄位內逗號與換行、<c>""</c> 跳脫。</summary>
    private static List<List<string>> ParseCsvLines(string text)
    {
        var rows = new List<List<string>>();
        var fields = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    sb.Append(ch);
                }

                continue;
            }

            switch (ch)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    fields.Add(sb.ToString());
                    sb.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    fields.Add(sb.ToString());
                    sb.Clear();
                    rows.Add(fields);
                    fields = [];
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        if (sb.Length > 0 || fields.Count > 0)
        {
            fields.Add(sb.ToString());
            rows.Add(fields);
        }

        return rows;
    }

    private static string CsvQuote(string value)
    {
        if (value.IndexOfAny([',', '"', '\n', '\r']) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static long FileBytes(string path)
    {
        long total = 0;
        foreach (var suffix in new[] { string.Empty, "-wal" })
        {
            var file = new FileInfo(path + suffix);
            if (file.Exists)
            {
                total += file.Length;
            }
        }

        return total;
    }
}
