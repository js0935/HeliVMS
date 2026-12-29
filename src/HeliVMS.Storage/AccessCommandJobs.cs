using System.Globalization;
using System.Text.Json;

namespace HeliVMS.Storage;

/// <summary>
/// 控制器參數草稿類別（§333 門禁重設計 P4）：控制器參數／時間區／假日／樓層／人員門禁／群組權限／控制器模式。
/// </summary>
public static class AccessParameterCategories
{
    public const string Device = "device";
    public const string Timezones = "timezones";
    public const string Holidays = "holidays";
    public const string Floors = "floors";
    public const string Persons = "persons";
    public const string Groups = "groups";
    public const string Modes = "modes";

    public static readonly IReadOnlyList<string> All = [Device, Timezones, Holidays, Floors, Persons, Groups, Modes];

    public static bool IsValid(string? category) =>
        category is Device or Timezones or Holidays or Floors or Persons or Groups or Modes;

    public static string Normalize(string? category)
    {
        var value = (category ?? string.Empty).Trim();
        if (!IsValid(value))
        {
            throw new ArgumentException("參數草稿類別必須是 device／timezones／holidays／floors／persons／groups／modes。", nameof(category));
        }

        return value;
    }
}

/// <summary>參數草稿狀態（§333）：draft 草稿／pending-hardware 待實機／applied 已套用。</summary>
public static class AccessParameterDraftStatuses
{
    public const string Draft = "draft";
    public const string PendingHardware = "pending-hardware";
    public const string Applied = "applied";

    public static readonly IReadOnlyList<string> All = [Draft, PendingHardware, Applied];

    public static bool IsValid(string? status) => status is Draft or PendingHardware or Applied;

    public static string Normalize(string? status)
    {
        var value = (status ?? string.Empty).Trim();
        if (!IsValid(value))
        {
            throw new ArgumentException("參數草稿狀態必須是 draft／pending-hardware／applied。", nameof(status));
        }

        return value;
    }
}

/// <summary>
/// 命令種類（§333 門禁重設計 P4）：對應原 Pongee 刷卡機右鍵選單的命令。
/// 所有命令目前只建立工作與逐筆項目，實際封包待實機確認（pending-hardware）。
/// </summary>
public static class AccessCommandTypes
{
    public const string SetTime = "set_time";
    public const string QueryTime = "query_time";
    public const string SyncTime = "sync_time";
    public const string RemoteOpen = "remote_open";
    public const string FetchRecords = "fetch_records";
    public const string ResetOffline = "reset_offline";
    public const string SetFloorParams = "set_floor_params";
    public const string SetPersonAccess = "set_person_access";
    public const string SetGroupParams = "set_group_params";
    public const string SetHolidays = "set_holidays";
    public const string SetParameters = "set_parameters";
    public const string QueryParameters = "query_parameters";
    public const string UploadTimezones = "upload_timezones";
    public const string UploadAutoSwitchTimezones = "upload_auto_switch_timezones";
    public const string UploadFreeTimezones = "upload_free_timezones";
    public const string ClearBufferCount = "clear_buffer_count";
    public const string ClearPersonRecords = "clear_person_records";
    public const string ClearTimezones = "clear_timezones";
    public const string ClearPermissionGroups = "clear_permission_groups";
    public const string ClearHolidays = "clear_holidays";

    public static readonly IReadOnlyList<string> All =
    [
        SetTime, QueryTime, SyncTime, RemoteOpen, FetchRecords, ResetOffline,
        SetFloorParams, SetPersonAccess, SetGroupParams, SetHolidays,
        SetParameters, QueryParameters,
        UploadTimezones, UploadAutoSwitchTimezones, UploadFreeTimezones,
        ClearBufferCount, ClearPersonRecords, ClearTimezones, ClearPermissionGroups, ClearHolidays,
    ];

    public static bool IsValid(string? command) => All.Contains((command ?? string.Empty).Trim());

    public static string Normalize(string? command)
    {
        var value = (command ?? string.Empty).Trim();
        if (!All.Contains(value))
        {
            throw new ArgumentException("命令種類不在允許清單內。", nameof(command));
        }

        return value;
    }
}

/// <summary>下發工作與逐筆項目狀態（§333）。</summary>
public static class AccessJobStatuses
{
    public const string PendingHardware = "pending-hardware";
    public const string Pending = "pending";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";

    public static readonly IReadOnlyList<string> All = [PendingHardware, Pending, Succeeded, Failed];

    public static bool IsValid(string? status) => status is PendingHardware or Pending or Succeeded or Failed;

    public static bool IsTerminal(string status) => status is Succeeded or Failed;

    public static string Normalize(string? status)
    {
        var value = (status ?? string.Empty).Trim();
        if (!IsValid(value))
        {
            throw new ArgumentException("工作狀態必須是 pending-hardware／pending／succeeded／failed。", nameof(status));
        }

        return value;
    }
}

/// <summary>命令與參數草稿欄位規則（§333）。</summary>
public static class AccessCommandRules
{
    public const int MaxPayloadHexChars = 4096;
    public const int MaxItemsPerJob = 500;
    public const int MaxDraftPayloadChars = 200_000;
    public const int MaxLoginRecordsPerImport = 5000;

    /// <summary>十六進位字串正規化：空白＝空字串、長度須為偶數、只允許 0-9A-F，回傳大寫。</summary>
    public static string NormalizeHex(string? hex)
    {
        var value = (hex ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value.Length > MaxPayloadHexChars)
        {
            throw new ArgumentException($"PayloadHex 最長 {MaxPayloadHexChars} 個字元。", nameof(hex));
        }

        if (value.Length % 2 != 0)
        {
            throw new ArgumentException("PayloadHex 必須是偶數長度的十六進位字串。", nameof(hex));
        }

        foreach (var c in value)
        {
            if (!Uri.IsHexDigit(c))
            {
                throw new ArgumentException("PayloadHex 只能包含十六進位字元 0-9A-F。", nameof(hex));
            }
        }

        return value.ToUpperInvariant();
    }

    /// <summary>草稿內容須是合法 JSON（空白＝"{}"）。</summary>
    public static string NormalizeDraftPayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return "{}";
        }

        var value = payload.Trim();
        if (value.Length > MaxDraftPayloadChars)
        {
            throw new ArgumentException($"草稿內容最長 {MaxDraftPayloadChars} 個字元。", nameof(payload));
        }

        try
        {
            using var _ = JsonDocument.Parse(value);
        }
        catch (JsonException)
        {
            throw new ArgumentException("草稿內容必須是合法 JSON。", nameof(payload));
        }

        return value;
    }
}

/// <summary>控制器參數草稿（§333）：每台控制器 × 類別一列，儲存時版本遞增。</summary>
public sealed record AccessParameterDraft(
    long Id,
    long DeviceId,
    string Category,
    string Payload,
    int Version,
    string Status,
    string UpdatedBy,
    DateTime UpdatedAtUtc);

/// <summary>下發工作（§333）：一次命令下發的彙總。</summary>
public sealed record AccessDownloadJob(
    long Id,
    long DeviceId,
    string Command,
    string Status,
    int Total,
    int Succeeded,
    int Failed,
    int Pending,
    string CreatedBy,
    DateTime CreatedAtUtc,
    DateTime? FinishedAtUtc,
    string Note);

/// <summary>下發工作的一筆項目（§333）：逐筆命令、位址、封包 hex、狀態與失敗原因。</summary>
public sealed record AccessDownloadJobItem(
    long Id,
    long JobId,
    int Seq,
    string Command,
    string Target,
    string PayloadHex,
    string Status,
    string? FailureReason,
    DateTime CreatedAtUtc,
    DateTime? FinishedAtUtc);

/// <summary>下發工作明細（§333）：工作＋逐筆項目。</summary>
public sealed record AccessDownloadJobDetail(AccessDownloadJob Job, IReadOnlyList<AccessDownloadJobItem> Items);

/// <summary>建立下發工作時的項目輸入（§333）。</summary>
public sealed record AccessCommandItemInput(string? Target, string? PayloadHex = null, string? Command = null);

/// <summary>匯入進出記錄的輸入（§333）。</summary>
public sealed record AccessLoginRecordInput(
    string CardNo,
    DateTime OccurredAtUtc,
    string Direction = "",
    int? DoorNo = null,
    string RawHex = "");

/// <summary>進出記錄（§333）：fetch_records 讀回的控制器記錄。</summary>
public sealed record AccessLoginRecord(
    long Id,
    long DeviceId,
    long? JobId,
    string CardNo,
    DateTime OccurredAtUtc,
    string Direction,
    int? DoorNo,
    string RawHex,
    DateTime ImportedAtUtc);

/// <summary>
/// 控制器參數草稿倉儲（§333，schema v91）：<c>access_parameter_drafts</c>。
/// 只存草稿與版本，不下發硬體。
/// </summary>
public sealed class AccessParameterDraftRepository
{
    private const string DraftSelect =
        """
        SELECT id, device_id, category, payload, version, status, updated_by, updated_at_utc
        FROM access_parameter_drafts
        """;

    private readonly SqliteStore _store;

    public AccessParameterDraftRepository(SqliteStore store) => _store = store;

    /// <summary>某台控制器的全部草稿（依類別排序）。</summary>
    public IReadOnlyList<AccessParameterDraft> List(long deviceId) => _store.Query(
        DraftSelect + " WHERE device_id = $d ORDER BY category;",
        ReadDraft,
        cmd => cmd.Parameters.AddWithValue("$d", deviceId));

    /// <summary>讀取單一類別的草稿；沒有回 null。</summary>
    public AccessParameterDraft? Get(long deviceId, string? category)
    {
        var normalized = AccessParameterCategories.Normalize(category);
        return _store.Query(
            DraftSelect + " WHERE device_id = $d AND category = $c;",
            r => r.Read() ? ReadDraftRow(r) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$c", normalized);
            });
    }

    /// <summary>儲存草稿：首次建立為版本 1，之後每次儲存版本 +1、狀態回 draft。</summary>
    public AccessParameterDraft Save(long deviceId, string? category, string? payload, string? actor = null)
    {
        var normalized = AccessParameterCategories.Normalize(category);
        var json = AccessCommandRules.NormalizeDraftPayload(payload);
        EnsureDevice(deviceId);

        var currentVersion = _store.Query(
            "SELECT version FROM access_parameter_drafts WHERE device_id = $d AND category = $c;",
            static r => r.Read() ? r.GetInt32(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$c", normalized);
            });

        _store.Execute(
            """
            INSERT INTO access_parameter_drafts
                (device_id, category, payload, version, status, updated_by, updated_at_utc)
            VALUES ($d, $c, $p, $v, $s, $u, $now)
            ON CONFLICT(device_id, category) DO UPDATE SET
                payload = excluded.payload,
                version = excluded.version,
                status = excluded.status,
                updated_by = excluded.updated_by,
                updated_at_utc = excluded.updated_at_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$c", normalized);
                cmd.Parameters.AddWithValue("$p", json);
                cmd.Parameters.AddWithValue("$v", currentVersion + 1);
                cmd.Parameters.AddWithValue("$s", AccessParameterDraftStatuses.Draft);
                cmd.Parameters.AddWithValue("$u", (actor ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
            });

        return Get(deviceId, normalized)!;
    }

    /// <summary>設定草稿狀態（draft／pending-hardware／applied）；草稿不存在回 false。</summary>
    public bool SetStatus(long deviceId, string? category, string? status)
    {
        var normalizedCategory = AccessParameterCategories.Normalize(category);
        var normalizedStatus = AccessParameterDraftStatuses.Normalize(status);
        _store.Execute(
            """
            UPDATE access_parameter_drafts
            SET status = $s, updated_at_utc = $now
            WHERE device_id = $d AND category = $c;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", normalizedStatus);
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$c", normalizedCategory);
            });
        return Get(deviceId, normalizedCategory) is not null;
    }

    private void EnsureDevice(long deviceId)
    {
        var exists = _store.Query(
            "SELECT COUNT(*) FROM access_devices WHERE id = $d;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$d", deviceId)) > 0;
        if (!exists)
        {
            throw new ArgumentException($"找不到控制器 {deviceId}。", nameof(deviceId));
        }
    }

    private static AccessParameterDraft ReadDraftRow(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        r.GetString(2),
        r.GetString(3),
        r.GetInt32(4),
        r.GetString(5),
        r.GetString(6),
        SqliteStore.FromIso(r.GetString(7)));

    private static IReadOnlyList<AccessParameterDraft> ReadDraft(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rows = new List<AccessParameterDraft>();
        while (r.Read())
        {
            rows.Add(ReadDraftRow(r));
        }

        return rows;
    }
}

/// <summary>
/// 命令下發工作倉儲（§333，schema v91）：<c>access_download_jobs</c>、<c>access_download_job_items</c>、
/// <c>access_login_records</c>。建立工作時逐筆項目一律 pending-hardware（待實機封包確認），
/// 之後可由 <see cref="SetItemResult"/> 逐筆回報結果並重算彙總。
/// </summary>
public sealed class AccessDownloadJobRepository
{
    public const int DefaultListLimit = 50;
    public const int MaxListLimit = 200;
    public const int DefaultLoginRecordLimit = 100;
    public const int MaxLoginRecordLimit = 500;

    private const string JobSelect =
        """
        SELECT id, device_id, command, status, total, succeeded, failed, pending,
               created_by, created_at_utc, finished_at_utc, note
        FROM access_download_jobs
        """;

    private const string ItemSelect =
        """
        SELECT id, job_id, seq, command, target, payload_hex, status, failure_reason,
               created_at_utc, finished_at_utc
        FROM access_download_job_items
        """;

    private readonly SqliteStore _store;

    public AccessDownloadJobRepository(SqliteStore store) => _store = store;

    /// <summary>建立下發工作：驗證控制器與命令，逐筆項目預設 pending-hardware。</summary>
    public AccessDownloadJobDetail CreateJob(
        long deviceId,
        string? command,
        IReadOnlyList<AccessCommandItemInput>? items = null,
        string? actor = null,
        string? note = null)
    {
        var normalizedCommand = AccessCommandTypes.Normalize(command);
        var deviceName = DeviceName(deviceId);

        var inputs = items is { Count: > 0 }
            ? items
            : [new AccessCommandItemInput(deviceName)];
        if (inputs.Count > AccessCommandRules.MaxItemsPerJob)
        {
            throw new ArgumentException($"一次下發最多 {AccessCommandRules.MaxItemsPerJob} 筆項目。", nameof(items));
        }

        var prepared = inputs
            .Select(i => new AccessCommandItemInput(
                (i.Target ?? string.Empty).Trim(),
                AccessCommandRules.NormalizeHex(i.PayloadHex),
                i.Command is null ? normalizedCommand : AccessCommandTypes.Normalize(i.Command)))
            .ToList();

        var now = SqliteStore.Iso(DateTime.UtcNow);
        long jobId = 0;
        _store.InTransaction(() =>
        {
            _store.Execute(
                """
                INSERT INTO access_download_jobs
                    (device_id, command, status, total, succeeded, failed, pending, created_by, created_at_utc, note)
                VALUES ($d, $c, $s, $t, 0, 0, $t, $u, $now, $note);
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$d", deviceId);
                    cmd.Parameters.AddWithValue("$c", normalizedCommand);
                    cmd.Parameters.AddWithValue("$s", AccessJobStatuses.PendingHardware);
                    cmd.Parameters.AddWithValue("$t", prepared.Count);
                    cmd.Parameters.AddWithValue("$u", (actor ?? string.Empty).Trim());
                    cmd.Parameters.AddWithValue("$now", now);
                    cmd.Parameters.AddWithValue("$note", (note ?? string.Empty).Trim());
                });
            jobId = _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);

            for (var i = 0; i < prepared.Count; i++)
            {
                var item = prepared[i];
                var seq = i + 1;
                _store.Execute(
                    """
                    INSERT INTO access_download_job_items
                        (job_id, seq, command, target, payload_hex, status, failure_reason, created_at_utc)
                    VALUES ($j, $seq, $c, $target, $hex, $s, NULL, $now);
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$j", jobId);
                        cmd.Parameters.AddWithValue("$seq", seq);
                        cmd.Parameters.AddWithValue("$c", item.Command!);
                        cmd.Parameters.AddWithValue("$target", item.Target ?? string.Empty);
                        cmd.Parameters.AddWithValue("$hex", item.PayloadHex ?? string.Empty);
                        cmd.Parameters.AddWithValue("$s", AccessJobStatuses.PendingHardware);
                        cmd.Parameters.AddWithValue("$now", now);
                    });
            }
        });

        return GetJob(jobId)!;
    }

    /// <summary>讀取工作明細（含逐筆項目）；不存在回 null。</summary>
    public AccessDownloadJobDetail? GetJob(long id)
    {
        var job = _store.Query(
            JobSelect + " WHERE id = $id;",
            r => r.Read() ? ReadJobRow(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));
        if (job is null)
        {
            return null;
        }

        var items = _store.Query(
            ItemSelect + " WHERE job_id = $id ORDER BY seq, id;",
            ReadItem,
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return new AccessDownloadJobDetail(job, items);
    }

    /// <summary>工作清單（可依控制器篩選），依識別碼由新到舊。</summary>
    public IReadOnlyList<AccessDownloadJob> ListJobs(long? deviceId = null, int limit = DefaultListLimit)
    {
        var take = Math.Clamp(limit, 1, MaxListLimit);
        return _store.Query(
            JobSelect + (deviceId is null ? " ORDER BY id DESC LIMIT $lim;" : " WHERE device_id = $d ORDER BY id DESC LIMIT $lim;"),
            ReadJob,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$lim", take);
                if (deviceId is not null)
                {
                    cmd.Parameters.AddWithValue("$d", deviceId.Value);
                }
            });
    }

    /// <summary>
    /// 逐筆回報結果：更新項目狀態／失敗原因與完成時間，並重算工作彙總。
    /// 項目不存在或不屬於該工作回 null；狀態無效或 failed 未給原因丟 ArgumentException。
    /// </summary>
    public AccessDownloadJobDetail? SetItemResult(long jobId, long itemId, string? status, string? failureReason = null)
    {
        var normalizedStatus = AccessJobStatuses.Normalize(status);
        string? reason = null;
        if (normalizedStatus == AccessJobStatuses.Failed)
        {
            if (string.IsNullOrWhiteSpace(failureReason))
            {
                throw new ArgumentException("失敗必須提供失敗原因。", nameof(failureReason));
            }

            reason = failureReason.Trim();
        }

        var exists = _store.Query(
            "SELECT COUNT(*) FROM access_download_job_items WHERE id = $i AND job_id = $j;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$i", itemId);
                cmd.Parameters.AddWithValue("$j", jobId);
            }) > 0;
        if (!exists)
        {
            return null;
        }

        var now = SqliteStore.Iso(DateTime.UtcNow);
        _store.InTransaction(() =>
        {
            _store.Execute(
                """
                UPDATE access_download_job_items
                SET status = $s, failure_reason = $r, finished_at_utc = $fin
                WHERE id = $i AND job_id = $j;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$s", normalizedStatus);
                    cmd.Parameters.AddWithValue("$r", (object?)reason ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$fin", AccessJobStatuses.IsTerminal(normalizedStatus) ? (object)now : DBNull.Value);
                    cmd.Parameters.AddWithValue("$i", itemId);
                    cmd.Parameters.AddWithValue("$j", jobId);
                });

            var counts = _store.Query(
                """
                SELECT COUNT(*),
                       SUM(CASE WHEN status = 'succeeded' THEN 1 ELSE 0 END),
                       SUM(CASE WHEN status = 'failed' THEN 1 ELSE 0 END),
                       SUM(CASE WHEN status = 'pending-hardware' THEN 1 ELSE 0 END)
                FROM access_download_job_items WHERE job_id = $j;
                """,
                static r =>
                {
                    r.Read();
                    return (
                        Total: r.GetInt32(0),
                        Succeeded: r.IsDBNull(1) ? 0 : r.GetInt32(1),
                        Failed: r.IsDBNull(2) ? 0 : r.GetInt32(2),
                        PendingHardware: r.IsDBNull(3) ? 0 : r.GetInt32(3));
                },
                cmd => cmd.Parameters.AddWithValue("$j", jobId));
            var pending = counts.Total - counts.Succeeded - counts.Failed;
            var jobStatus = counts.Failed > 0
                ? AccessJobStatuses.Failed
                : pending == 0
                    ? AccessJobStatuses.Succeeded
                    : counts.PendingHardware > 0 ? AccessJobStatuses.PendingHardware : AccessJobStatuses.Pending;

            _store.Execute(
                """
                UPDATE access_download_jobs
                SET status = $s, total = $t, succeeded = $ok, failed = $fail, pending = $p,
                    finished_at_utc = $fin
                WHERE id = $j;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$s", jobStatus);
                    cmd.Parameters.AddWithValue("$t", counts.Total);
                    cmd.Parameters.AddWithValue("$ok", counts.Succeeded);
                    cmd.Parameters.AddWithValue("$fail", counts.Failed);
                    cmd.Parameters.AddWithValue("$p", pending);
                    cmd.Parameters.AddWithValue("$fin", pending == 0 ? (object)now : DBNull.Value);
                    cmd.Parameters.AddWithValue("$j", jobId);
                });
        });

        return GetJob(jobId);
    }

    /// <summary>匯入進出記錄（fetch_records 讀回的資料），回傳匯入筆數。</summary>
    public int ImportLoginRecords(long deviceId, long? jobId, IReadOnlyList<AccessLoginRecordInput>? records)
    {
        DeviceName(deviceId);
        if (records is null || records.Count == 0)
        {
            return 0;
        }

        if (records.Count > AccessCommandRules.MaxLoginRecordsPerImport)
        {
            throw new ArgumentException($"一次最多匯入 {AccessCommandRules.MaxLoginRecordsPerImport} 筆進出記錄。", nameof(records));
        }

        var now = SqliteStore.Iso(DateTime.UtcNow);
        var prepared = records.Select(r =>
        {
            if (r.OccurredAtUtc == default)
            {
                throw new ArgumentException("進出記錄必須有發生時間。", nameof(records));
            }

            return (
                CardNo: (r.CardNo ?? string.Empty).Trim(),
                OccurredAtUtc: SqliteStore.Iso(r.OccurredAtUtc.ToUniversalTime()),
                Direction: (r.Direction ?? string.Empty).Trim(),
                r.DoorNo,
                RawHex: AccessCommandRules.NormalizeHex(r.RawHex));
        }).ToList();

        _store.InTransaction(() =>
        {
            foreach (var r in prepared)
            {
                _store.Execute(
                    """
                    INSERT INTO access_login_records
                        (device_id, job_id, card_no, occurred_at_utc, direction, door_no, raw_hex, imported_at_utc)
                    VALUES ($d, $j, $card, $at, $dir, $door, $hex, $now);
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$d", deviceId);
                        cmd.Parameters.AddWithValue("$j", (object?)jobId ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("$card", r.CardNo);
                        cmd.Parameters.AddWithValue("$at", r.OccurredAtUtc);
                        cmd.Parameters.AddWithValue("$dir", r.Direction);
                        cmd.Parameters.AddWithValue("$door", (object?)r.DoorNo ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("$hex", r.RawHex);
                        cmd.Parameters.AddWithValue("$now", now);
                    });
            }
        });

        return prepared.Count;
    }

    /// <summary>進出記錄清單（可依控制器篩選），依發生時間由新到舊。</summary>
    public IReadOnlyList<AccessLoginRecord> ListLoginRecords(long? deviceId = null, int limit = DefaultLoginRecordLimit)
    {
        var take = Math.Clamp(limit, 1, MaxLoginRecordLimit);
        return _store.Query(
            """
            SELECT id, device_id, job_id, card_no, occurred_at_utc, direction, door_no, raw_hex, imported_at_utc
            FROM access_login_records
            """ + (deviceId is null ? " ORDER BY occurred_at_utc DESC, id DESC LIMIT $lim;" : " WHERE device_id = $d ORDER BY occurred_at_utc DESC, id DESC LIMIT $lim;"),
            static r =>
            {
                var rows = new List<AccessLoginRecord>();
                while (r.Read())
                {
                    rows.Add(new AccessLoginRecord(
                        r.GetInt64(0),
                        r.GetInt64(1),
                        r.IsDBNull(2) ? null : r.GetInt64(2),
                        r.GetString(3),
                        SqliteStore.FromIso(r.GetString(4)),
                        r.GetString(5),
                        r.IsDBNull(6) ? null : r.GetInt32(6),
                        r.GetString(7),
                        SqliteStore.FromIso(r.GetString(8))));
                }

                return rows;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$lim", take);
                if (deviceId is not null)
                {
                    cmd.Parameters.AddWithValue("$d", deviceId.Value);
                }
            });
    }

    private string DeviceName(long deviceId)
    {
        var name = _store.Query(
            "SELECT name FROM access_devices WHERE id = $d;",
            static r => r.Read() ? r.GetString(0) : null,
            cmd => cmd.Parameters.AddWithValue("$d", deviceId));
        if (name is null)
        {
            throw new ArgumentException($"找不到控制器 {deviceId}。", nameof(deviceId));
        }

        return name;
    }

    private static AccessDownloadJob ReadJobRow(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        r.GetString(2),
        r.GetString(3),
        r.GetInt32(4),
        r.GetInt32(5),
        r.GetInt32(6),
        r.GetInt32(7),
        r.GetString(8),
        SqliteStore.FromIso(r.GetString(9)),
        r.IsDBNull(10) ? null : SqliteStore.FromIso(r.GetString(10)),
        r.GetString(11));

    private static IReadOnlyList<AccessDownloadJob> ReadJob(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rows = new List<AccessDownloadJob>();
        while (r.Read())
        {
            rows.Add(ReadJobRow(r));
        }

        return rows;
    }

    private static AccessDownloadJobItem ReadItemRow(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        r.GetInt32(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetString(6),
        r.IsDBNull(7) ? null : r.GetString(7),
        SqliteStore.FromIso(r.GetString(8)),
        r.IsDBNull(9) ? null : SqliteStore.FromIso(r.GetString(9)));

    private static IReadOnlyList<AccessDownloadJobItem> ReadItem(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rows = new List<AccessDownloadJobItem>();
        while (r.Read())
        {
            rows.Add(ReadItemRow(r));
        }

        return rows;
    }
}
