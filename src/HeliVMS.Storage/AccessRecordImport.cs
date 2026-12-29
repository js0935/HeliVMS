using System.Globalization;
using System.Text;

namespace HeliVMS.Storage;

/// <summary>
/// 自訂文字檔格式的欄位代號（§335 門禁重設計 P6）：卡號／時間／方向／門號／原始 hex。
/// </summary>
public static class AccessRecordFields
{
    public const string Card = "card";
    public const string Occurred = "occurred";
    public const string Direction = "direction";
    public const string Door = "door";
    public const string Raw = "raw";

    public static readonly IReadOnlyList<string> All = [Card, Occurred, Direction, Door, Raw];

    public static bool IsValid(string? field) => field is Card or Occurred or Direction or Door or Raw;

    /// <summary>欄位順序正規化：逗號分隔、小寫、不可空白、不可重複、只能使用已知欄位。</summary>
    public static string NormalizeFieldOrder(string? fieldOrder)
    {
        var raw = (fieldOrder ?? string.Empty).Trim();
        if (raw.Length == 0)
        {
            throw new ArgumentException("欄位順序不能是空白。", nameof(fieldOrder));
        }

        var fields = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(static f => f.ToLowerInvariant())
            .ToList();
        if (fields.Count == 0)
        {
            throw new ArgumentException("欄位順序不能是空白。", nameof(fieldOrder));
        }

        if (fields.Any(static f => !IsValid(f)))
        {
            throw new ArgumentException("欄位順序只能包含 card／occurred／direction／door／raw。", nameof(fieldOrder));
        }

        if (fields.Distinct(StringComparer.Ordinal).Count() != fields.Count)
        {
            throw new ArgumentException("欄位順序不可重複。", nameof(fieldOrder));
        }

        return string.Join(",", fields);
    }

    public static IReadOnlyList<string> ParseFieldOrder(string? fieldOrder) =>
        NormalizeFieldOrder(fieldOrder).Split(',');
}

/// <summary>自訂文字檔格式（§335）：名稱、分隔字元、欄位順序、時間格式與是否預設。</summary>
public sealed record AccessRecordFormat(
    long Id,
    string Name,
    string Delimiter,
    string FieldOrder,
    string DateFormat,
    bool IsDefault,
    DateTime UpdatedAtUtc);

/// <summary>出勤彙總的一列（§335）：同一卡號同一日（UTC）的進出次數與首進／末出。</summary>
public sealed record AccessLoginAttendanceRow(
    string CardNo,
    string Date,
    int InCount,
    int OutCount,
    DateTime? FirstInUtc,
    DateTime? LastOutUtc);

/// <summary>文字檔格式倉儲（§335，schema v92）：<c>access_record_formats</c>。</summary>
public sealed class AccessRecordFormatsRepository
{
    public const int MaxNameLength = 100;
    public const int MaxDelimiterLength = 4;
    public const int MaxDateFormatLength = 32;

    /// <summary>沒有設定任何格式時使用的內建預設（不寫庫）。</summary>
    public static readonly AccessRecordFormat BuiltInDefault = new(
        0,
        "default",
        ",",
        "card,occurred,direction,door,raw",
        "yyyy-MM-dd HH:mm:ss",
        true,
        DateTime.MinValue);

    private const string FormatSelect =
        """
        SELECT id, name, delimiter, field_order, date_format, is_default, updated_at_utc
        FROM access_record_formats
        """;

    private readonly SqliteStore _store;

    public AccessRecordFormatsRepository(SqliteStore store) => _store = store;

    public IReadOnlyList<AccessRecordFormat> List() => _store.Query(
        FormatSelect + " ORDER BY id;",
        ReadFormats);

    public AccessRecordFormat? Get(long id) => _store.Query(
        FormatSelect + " WHERE id = $id;",
        r => r.Read() ? ReadFormatRow(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>預設格式（is_default = 1）；沒有回 null。</summary>
    public AccessRecordFormat? GetDefault() => _store.Query(
        FormatSelect + " WHERE is_default = 1 ORDER BY id LIMIT 1;",
        r => r.Read() ? ReadFormatRow(r) : null);

    /// <summary>新增或更新格式；id 省略或 0 為新增。設為預設時會清除其他列的預設旗標。</summary>
    public AccessRecordFormat Save(
        long? id,
        string? name,
        string? delimiter,
        string? fieldOrder,
        string? dateFormat,
        bool isDefault)
    {
        var normalizedName = (name ?? string.Empty).Trim();
        if (normalizedName.Length == 0)
        {
            throw new ArgumentException("格式名稱不能是空白。", nameof(name));
        }

        if (normalizedName.Length > MaxNameLength)
        {
            throw new ArgumentException($"格式名稱最長 {MaxNameLength} 個字元。", nameof(name));
        }

        var normalizedDelimiter = delimiter ?? string.Empty;
        if (normalizedDelimiter.Length == 0)
        {
            throw new ArgumentException("分隔字元不能是空白。", nameof(delimiter));
        }

        if (normalizedDelimiter.Length > MaxDelimiterLength)
        {
            throw new ArgumentException($"分隔字元最長 {MaxDelimiterLength} 個字元。", nameof(delimiter));
        }

        var normalizedOrder = AccessRecordFields.NormalizeFieldOrder(fieldOrder);
        var normalizedDate = (dateFormat ?? string.Empty).Trim();
        if (normalizedDate.Length == 0)
        {
            throw new ArgumentException("時間格式不能是空白。", nameof(dateFormat));
        }

        if (normalizedDate.Length > MaxDateFormatLength)
        {
            throw new ArgumentException($"時間格式最長 {MaxDateFormatLength} 個字元。", nameof(dateFormat));
        }

        var targetId = id ?? 0;
        if (targetId > 0 && Get(targetId) is null)
        {
            throw new ArgumentException($"找不到文字檔格式 {targetId}。", nameof(id));
        }

        var duplicate = _store.Query(
            "SELECT COUNT(*) FROM access_record_formats WHERE name = $n AND id <> $id;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", normalizedName);
                cmd.Parameters.AddWithValue("$id", targetId);
            }) > 0;
        if (duplicate)
        {
            throw new ArgumentException($"格式名稱「{normalizedName}」已存在。", nameof(name));
        }

        var now = SqliteStore.Iso(DateTime.UtcNow);
        _store.InTransaction(() =>
        {
            if (targetId > 0)
            {
                _store.Execute(
                    """
                    UPDATE access_record_formats
                    SET name = $n, delimiter = $d, field_order = $o, date_format = $f,
                        is_default = $def, updated_at_utc = $now
                    WHERE id = $id;
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$n", normalizedName);
                        cmd.Parameters.AddWithValue("$d", normalizedDelimiter);
                        cmd.Parameters.AddWithValue("$o", normalizedOrder);
                        cmd.Parameters.AddWithValue("$f", normalizedDate);
                        cmd.Parameters.AddWithValue("$def", isDefault ? 1 : 0);
                        cmd.Parameters.AddWithValue("$now", now);
                        cmd.Parameters.AddWithValue("$id", targetId);
                    });
            }
            else
            {
                _store.Execute(
                    """
                    INSERT INTO access_record_formats
                        (name, delimiter, field_order, date_format, is_default, updated_at_utc)
                    VALUES ($n, $d, $o, $f, $def, $now);
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$n", normalizedName);
                        cmd.Parameters.AddWithValue("$d", normalizedDelimiter);
                        cmd.Parameters.AddWithValue("$o", normalizedOrder);
                        cmd.Parameters.AddWithValue("$f", normalizedDate);
                        cmd.Parameters.AddWithValue("$def", isDefault ? 1 : 0);
                        cmd.Parameters.AddWithValue("$now", now);
                    });
                targetId = _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
            }

            if (isDefault)
            {
                _store.Execute(
                    "UPDATE access_record_formats SET is_default = 0 WHERE id <> $id;",
                    cmd => cmd.Parameters.AddWithValue("$id", targetId));
            }
        });

        return Get(targetId)!;
    }

    /// <summary>刪除格式；不存在回 false。</summary>
    public bool Delete(long id)
    {
        var exists = Get(id) is not null;
        if (!exists)
        {
            return false;
        }

        _store.Execute("DELETE FROM access_record_formats WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private static AccessRecordFormat ReadFormatRow(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetInt32(5) != 0,
        SqliteStore.FromIso(r.GetString(6)));

    private static IReadOnlyList<AccessRecordFormat> ReadFormats(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rows = new List<AccessRecordFormat>();
        while (r.Read())
        {
            rows.Add(ReadFormatRow(r));
        }

        return rows;
    }
}

/// <summary>
/// 自訂文字檔格式解析（§335）：依格式的欄位順序與分隔字元把文字檔轉成進出記錄輸入。
/// 空白行與 <c>#</c> 開頭註解行會略過；時間不符格式或欄位不足丟 <see cref="ArgumentException"/>。
/// </summary>
public static class AccessRecordTextParser
{
    public static IReadOnlyList<AccessLoginRecordInput> Parse(string? text, AccessRecordFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        var fields = AccessRecordFields.ParseFieldOrder(format.FieldOrder);
        var results = new List<AccessLoginRecordInput>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return results;
        }

        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split(format.Delimiter);
            if (parts.Length < fields.Count)
            {
                throw new ArgumentException($"第 {i + 1} 行欄位數不足（需要 {fields.Count} 欄，實際 {parts.Length} 欄）。", nameof(text));
            }

            string card = string.Empty;
            string direction = string.Empty;
            string raw = string.Empty;
            DateTime? occurred = null;
            int? door = null;
            for (var f = 0; f < fields.Count; f++)
            {
                var value = parts[f].Trim();
                switch (fields[f])
                {
                    case AccessRecordFields.Card:
                        card = value;
                        break;
                    case AccessRecordFields.Occurred:
                        if (!DateTime.TryParseExact(
                                value,
                                format.DateFormat,
                                CultureInfo.InvariantCulture,
                                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                                out var at))
                        {
                            throw new ArgumentException($"第 {i + 1} 行時間格式不符（{format.DateFormat}）：{value}", nameof(text));
                        }

                        occurred = at;
                        break;
                    case AccessRecordFields.Direction:
                        direction = value;
                        break;
                    case AccessRecordFields.Door:
                        if (value.Length > 0)
                        {
                            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedDoor))
                            {
                                throw new ArgumentException($"第 {i + 1} 行門號不是整數：{value}", nameof(text));
                            }

                            door = parsedDoor;
                        }

                        break;
                    case AccessRecordFields.Raw:
                        raw = value;
                        break;
                }
            }

            if (occurred is null)
            {
                throw new ArgumentException("格式必須包含 occurred 欄位才能解析進出記錄。", nameof(format));
            }

            results.Add(new AccessLoginRecordInput(card, occurred.Value, direction, door, raw));
        }

        return results;
    }
}

/// <summary>自訂文字檔格式輸出（§335）：把進出記錄依格式欄位順序與分隔字元寫成文字。</summary>
public static class AccessRecordTextFormatter
{
    public static string Format(IEnumerable<AccessLoginRecord> rows, AccessRecordFormat format)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(format);
        var fields = AccessRecordFields.ParseFieldOrder(format.FieldOrder);
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            var values = fields.Select(field => field switch
            {
                AccessRecordFields.Card => row.CardNo,
                AccessRecordFields.Occurred => row.OccurredAtUtc.ToString(format.DateFormat, CultureInfo.InvariantCulture),
                AccessRecordFields.Direction => row.Direction,
                AccessRecordFields.Door => row.DoorNo?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                AccessRecordFields.Raw => row.RawHex,
                _ => string.Empty,
            });
            sb.Append(string.Join(format.Delimiter, values)).Append('\n');
        }

        return sb.ToString();
    }
}

/// <summary>出勤彙總（§335）：從進出記錄依卡號與日期（UTC）統計進／出次數與首進／末出。</summary>
public static class AccessRecordAttendance
{
    public static IReadOnlyList<AccessLoginAttendanceRow> Summarize(IEnumerable<AccessLoginRecord> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows
            .GroupBy(static r => (r.CardNo, Date: r.OccurredAtUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
            .OrderBy(static g => g.Key.Date, StringComparer.Ordinal)
            .ThenBy(static g => g.Key.CardNo, StringComparer.Ordinal)
            .Select(static g =>
            {
                var ins = g.Where(static r => string.Equals(r.Direction, "In", StringComparison.OrdinalIgnoreCase)).ToList();
                var outs = g.Where(static r => string.Equals(r.Direction, "Out", StringComparison.OrdinalIgnoreCase)).ToList();
                return new AccessLoginAttendanceRow(
                    g.Key.CardNo,
                    g.Key.Date,
                    ins.Count,
                    outs.Count,
                    ins.Count == 0 ? null : ins.Min(static r => r.OccurredAtUtc),
                    outs.Count == 0 ? null : outs.Max(static r => r.OccurredAtUtc));
            })
            .ToList();
    }
}

/// <summary>自動接續接收排程（§335）：定時讀取控制器進出記錄並匯入。</summary>
public sealed record AccessRecordSchedule(
    long Id,
    long? DeviceId,
    long? FormatId,
    int IntervalMinutes,
    bool Enabled,
    DateTime? LastRunUtc,
    string LastStatus,
    DateTime? NextRunUtc,
    DateTime UpdatedAtUtc);

/// <summary>排程規則（§335）：間隔 1–1440 分鐘、到期判定與下次執行時間。</summary>
public static class AccessRecordScheduleRules
{
    public const int MinIntervalMinutes = 1;
    public const int MaxIntervalMinutes = 1440;
    public const int DefaultIntervalMinutes = 60;

    public static bool IsValidInterval(int minutes) => minutes is >= MinIntervalMinutes and <= MaxIntervalMinutes;

    public static void ValidateInterval(int minutes)
    {
        if (!IsValidInterval(minutes))
        {
            throw new ArgumentOutOfRangeException(
                nameof(minutes),
                minutes,
                $"間隔分鐘必須在 {MinIntervalMinutes}–{MaxIntervalMinutes} 之間。");
        }
    }

    public static bool IsDue(AccessRecordSchedule schedule, DateTime nowUtc) =>
        schedule.Enabled && (schedule.NextRunUtc is not { } next || next <= nowUtc);

    public static DateTime NextRun(DateTime nowUtc, int intervalMinutes) => nowUtc.AddMinutes(intervalMinutes);
}

/// <summary>自動接續接收排程倉儲（§335，schema v92）：<c>access_record_schedules</c>。</summary>
public sealed class AccessRecordSchedulesRepository
{
    private const string ScheduleSelect =
        """
        SELECT id, device_id, format_id, interval_minutes, enabled,
               last_run_utc, last_status, next_run_utc, updated_at_utc
        FROM access_record_schedules
        """;

    private readonly SqliteStore _store;

    public AccessRecordSchedulesRepository(SqliteStore store) => _store = store;

    public IReadOnlyList<AccessRecordSchedule> List() => _store.Query(
        ScheduleSelect + " ORDER BY id;",
        ReadSchedules);

    public AccessRecordSchedule? Get(long id) => _store.Query(
        ScheduleSelect + " WHERE id = $id;",
        r => r.Read() ? ReadScheduleRow(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增或更新排程；id 省略或 0 為新增。控制器與格式若指定必須存在。</summary>
    public AccessRecordSchedule Save(
        long? id,
        long? deviceId,
        long? formatId,
        int intervalMinutes,
        bool enabled,
        DateTime? nextRunUtc = null)
    {
        AccessRecordScheduleRules.ValidateInterval(intervalMinutes);
        if (deviceId is { } did && !_store.Query(
                "SELECT COUNT(*) FROM access_devices WHERE id = $id;",
                static r =>
                {
                    r.Read();
                    return r.GetInt64(0);
                },
                cmd => cmd.Parameters.AddWithValue("$id", did)).Equals(1L))
        {
            throw new ArgumentException($"找不到控制器 {did}。", nameof(deviceId));
        }

        if (formatId is { } fid && !_store.Query(
                "SELECT COUNT(*) FROM access_record_formats WHERE id = $id;",
                static r =>
                {
                    r.Read();
                    return r.GetInt64(0);
                },
                cmd => cmd.Parameters.AddWithValue("$id", fid)).Equals(1L))
        {
            throw new ArgumentException($"找不到文字檔格式 {fid}。", nameof(formatId));
        }

        var targetId = id ?? 0;
        if (targetId > 0 && Get(targetId) is null)
        {
            throw new ArgumentException($"找不到匯入排程 {targetId}。", nameof(id));
        }

        var now = SqliteStore.Iso(DateTime.UtcNow);
        var next = nextRunUtc is { } nr ? SqliteStore.Iso(nr.ToUniversalTime()) : null;
        if (targetId > 0)
        {
            _store.Execute(
                """
                UPDATE access_record_schedules
                SET device_id = $d, format_id = $f, interval_minutes = $i, enabled = $e,
                    next_run_utc = $next, updated_at_utc = $now
                WHERE id = $id;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$d", (object?)deviceId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$f", (object?)formatId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$i", intervalMinutes);
                    cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                    cmd.Parameters.AddWithValue("$next", (object?)next ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$now", now);
                    cmd.Parameters.AddWithValue("$id", targetId);
                });
        }
        else
        {
            _store.Execute(
                """
                INSERT INTO access_record_schedules
                    (device_id, format_id, interval_minutes, enabled, next_run_utc, updated_at_utc)
                VALUES ($d, $f, $i, $e, $next, $now);
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$d", (object?)deviceId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$f", (object?)formatId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$i", intervalMinutes);
                    cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                    cmd.Parameters.AddWithValue("$next", (object?)next ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$now", now);
                });
            targetId = _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
        }

        return Get(targetId)!;
    }

    /// <summary>刪除排程；不存在回 false。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute("DELETE FROM access_record_schedules WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    /// <summary>記錄一次執行結果並設定下次執行時間。</summary>
    public AccessRecordSchedule? MarkRun(long id, string? status, DateTime ranUtc, DateTime? nextRunUtc)
    {
        if (Get(id) is null)
        {
            return null;
        }

        _store.Execute(
            """
            UPDATE access_record_schedules
            SET last_run_utc = $ran, last_status = $st, next_run_utc = $next, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$ran", SqliteStore.Iso(ranUtc.ToUniversalTime()));
                cmd.Parameters.AddWithValue("$st", (status ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$next", nextRunUtc is { } nr ? (object)SqliteStore.Iso(nr.ToUniversalTime()) : DBNull.Value);
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return Get(id);
    }

    private static AccessRecordSchedule ReadScheduleRow(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0),
        r.IsDBNull(1) ? null : r.GetInt64(1),
        r.IsDBNull(2) ? null : r.GetInt64(2),
        r.GetInt32(3),
        r.GetInt32(4) != 0,
        r.IsDBNull(5) ? null : SqliteStore.FromIso(r.GetString(5)),
        r.GetString(6),
        r.IsDBNull(7) ? null : SqliteStore.FromIso(r.GetString(7)),
        SqliteStore.FromIso(r.GetString(8)));

    private static IReadOnlyList<AccessRecordSchedule> ReadSchedules(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rows = new List<AccessRecordSchedule>();
        while (r.Read())
        {
            rows.Add(ReadScheduleRow(r));
        }

        return rows;
    }
}

/// <summary>排程執行結果（§335）：pending-hardware＝待實機讀取；imported＝已解析匯入。</summary>
public sealed record AccessRecordImportResult(
    string Status,
    int Imported,
    string Message,
    AccessRecordSchedule? Schedule);

/// <summary>
/// 進出記錄匯入服務（§335）：解析自訂文字檔、匯入 <c>access_login_records</c>、執行排程與匯出。
/// 未提供文字（需實機讀取）時標 pending-hardware 佔位，不實際下發硬體。
/// </summary>
public sealed class AccessRecordImportService
{
    private readonly AccessDownloadJobRepository _jobs;
    private readonly AccessRecordFormatsRepository _formats;
    private readonly AccessRecordSchedulesRepository _schedules;

    public AccessRecordImportService(SqliteStore store)
    {
        _jobs = new AccessDownloadJobRepository(store);
        _formats = new AccessRecordFormatsRepository(store);
        _schedules = new AccessRecordSchedulesRepository(store);
    }

    /// <summary>執行一次排程：有文字就解析匯入；沒有文字回 pending-hardware 並排下次執行。</summary>
    public AccessRecordImportResult RunSchedule(long scheduleId, string? text, DateTime nowUtc)
    {
        var schedule = _schedules.Get(scheduleId)
            ?? throw new ArgumentException($"找不到匯入排程 {scheduleId}。", nameof(scheduleId));
        if (schedule.DeviceId is not { } deviceId)
        {
            throw new ArgumentException("匯入排程必須指定控制器。", nameof(scheduleId));
        }

        var format = ResolveFormat(schedule.FormatId);
        var nextRun = AccessRecordScheduleRules.NextRun(nowUtc, schedule.IntervalMinutes);
        if (string.IsNullOrWhiteSpace(text))
        {
            var pending = _schedules.MarkRun(scheduleId, "pending-hardware", nowUtc, nextRun);
            return new AccessRecordImportResult(
                "pending-hardware",
                0,
                "讀取進出記錄命令待實機封包確認，已排下次執行。",
                pending);
        }

        var records = AccessRecordTextParser.Parse(text, format);
        var imported = _jobs.ImportLoginRecords(deviceId, null, records);
        var after = _schedules.MarkRun(scheduleId, $"imported:{imported}", nowUtc, nextRun);
        return new AccessRecordImportResult("imported", imported, $"已匯入 {imported} 筆進出記錄。", after);
    }

    /// <summary>解析文字並匯入指定控制器的進出記錄。</summary>
    public int ImportText(long deviceId, string? text, long? formatId)
    {
        var format = ResolveFormat(formatId);
        var records = AccessRecordTextParser.Parse(text, format);
        return _jobs.ImportLoginRecords(deviceId, null, records);
    }

    /// <summary>依格式匯出進出記錄文字。</summary>
    public string ExportText(long? deviceId, long? formatId, int limit = AccessDownloadJobRepository.DefaultLoginRecordLimit)
    {
        var format = ResolveFormat(formatId);
        var rows = _jobs.ListLoginRecords(deviceId, limit);
        return AccessRecordTextFormatter.Format(rows, format);
    }

    /// <summary>出勤彙總（卡號 × 日）。</summary>
    public IReadOnlyList<AccessLoginAttendanceRow> Attendance(
        long? deviceId,
        int limit = AccessDownloadJobRepository.DefaultLoginRecordLimit)
    {
        var rows = _jobs.ListLoginRecords(deviceId, limit);
        return AccessRecordAttendance.Summarize(rows);
    }

    private AccessRecordFormat ResolveFormat(long? formatId)
    {
        if (formatId is { } id)
        {
            return _formats.Get(id) ?? throw new ArgumentException($"找不到文字檔格式 {id}。", nameof(formatId));
        }

        return _formats.GetDefault() ?? AccessRecordFormatsRepository.BuiltInDefault;
    }
}
