using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門禁控制器（§83）：一台控制器＝一條連線（PC-T100 走 TCP 4001／4002）＋一組門位址（00–99）。
/// 與 <c>io_devices</c> 分開：接點模型是 DI/DO bit，Pongee 是一問一答的記錄流，混在一起會讓
/// IO 路由與設定視窗都要認得第三種硬體。
/// </summary>
public sealed record AccessDevice(
    long Id,
    string Name,
    string Protocol,
    string Host,
    int Port,
    int PollMs,
    int TimeoutMs,
    bool Enabled);

/// <summary>
/// 門禁的門（§83）：<c>Address</c> 是卡機位址（<c>F4=88aa</c>，00–99），
/// <c>DefaultDirection</c> 是卡機回應沒給方向時採用的 In／Out。
/// </summary>
public sealed record AccessDoor(
    long Id,
    long DeviceId,
    int Address,
    string Name,
    string DefaultDirection,
    bool Enabled,
    bool CompareCard = false,
    bool CompareTimezone = false,
    bool CompareValidity = false,
    long? TimeGroupId = null,
    long? FreeAccessGroupId = null,
    int OpenSeconds = AccessDoorRepository.DefaultOpenSeconds,
    int? CameraChannelId = null,
    int ClockOffsetSeconds = 0,
    DateTime? LastTimeSyncUtc = null,
    long? AutoOpenGroupId = null,
    DateTime? AutoOpenLastSlotUtc = null,
    string AntiPassbackMode = "off",
    int RepeatCardSeconds = 0);

/// <summary>門禁控制器倉儲（§83，SqliteStore v58）：Add／Get／List／Update／Delete。</summary>
public sealed class AccessDeviceRepository
{
    private readonly SqliteStore _store;

    public AccessDeviceRepository(SqliteStore store) => _store = store;

    public long Add(
        string name,
        string host,
        int port = 4001,
        string protocol = "pongee_tcp",
        int pollMs = 500,
        int timeoutMs = 2000,
        bool enabled = true)
    {
        var normalized = Validate(name, host, port, pollMs, timeoutMs);
        _store.Execute(
            """
            INSERT INTO access_devices (name, protocol, host, port, poll_ms, timeout_ms, enabled)
            VALUES ($n, $p, $h, $port, $poll, $timeout, $e);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", normalized.Name);
                cmd.Parameters.AddWithValue("$p", protocol.Trim());
                cmd.Parameters.AddWithValue("$h", normalized.Host);
                cmd.Parameters.AddWithValue("$port", port);
                cmd.Parameters.AddWithValue("$poll", pollMs);
                cmd.Parameters.AddWithValue("$timeout", timeoutMs);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public AccessDevice? Get(long id) =>
        _store.Query(
            """
            SELECT id, name, protocol, host, port, poll_ms, timeout_ms, enabled
            FROM access_devices WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessDevice> List() =>
        _store.Query(
            """
            SELECT id, name, protocol, host, port, poll_ms, timeout_ms, enabled
            FROM access_devices ORDER BY id;
            """,
            static r =>
            {
                var rows = new List<AccessDevice>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    public void Update(
        long id,
        string name,
        string host,
        int port = 4001,
        string protocol = "pongee_tcp",
        int pollMs = 500,
        int timeoutMs = 2000,
        bool enabled = true)
    {
        var normalized = Validate(name, host, port, pollMs, timeoutMs);
        _store.Execute(
            """
            UPDATE access_devices
            SET name = $n, protocol = $p, host = $h, port = $port,
                poll_ms = $poll, timeout_ms = $timeout, enabled = $e
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$n", normalized.Name);
                cmd.Parameters.AddWithValue("$p", protocol.Trim());
                cmd.Parameters.AddWithValue("$h", normalized.Host);
                cmd.Parameters.AddWithValue("$port", port);
                cmd.Parameters.AddWithValue("$poll", pollMs);
                cmd.Parameters.AddWithValue("$timeout", timeoutMs);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
            });
    }

    public void Delete(long id) =>
        _store.Execute("DELETE FROM access_devices WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    private static (string Name, string Host) Validate(string name, string host, int port, int pollMs, int timeoutMs)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("控制器名稱不能是空白。", nameof(name));
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("控制器位址不能是空白。", nameof(host));
        }

        if (port <= 0 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "埠號必須在 1–65535 之間。");
        }

        if (pollMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pollMs), pollMs, "輪詢間隔必須大於 0。");
        }

        if (timeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), timeoutMs, "逾時必須大於 0。");
        }

        return (
            AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "控制器名稱"),
            AccessLimits.CheckLength(host, AccessLimits.MaxHostLength, "控制器位址"));
    }

    private static AccessDevice Read(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7) != 0);
}

/// <summary>門禁的門倉儲（§83，SqliteStore v58）：(device_id,address) 唯一，address 00–99。</summary>
public sealed class AccessDoorRepository
{
    /// <summary>門的開門時間預設值（秒；§146）：沒有特別設定時電鎖保持 5 秒。</summary>
    public const int DefaultOpenSeconds = 5;

    /// <summary>開門時間下限（秒）。</summary>
    public const int MinOpenSeconds = 1;

    /// <summary>開門時間上限（秒）。</summary>
    public const int MaxOpenSeconds = 600;

    private readonly SqliteStore _store;

    public AccessDoorRepository(SqliteStore store) => _store = store;

    public long Add(
        long deviceId,
        int address,
        string name,
        string defaultDirection = "In",
        bool enabled = true,
        bool compareCard = false,
        bool compareTimezone = false,
        bool compareValidity = false,
        long? timeGroupId = null,
        long? freeAccessGroupId = null,
        int openSeconds = DefaultOpenSeconds,
        int? cameraChannelId = null,
        long? autoOpenGroupId = null,
        string antiPassbackMode = "off",
        int repeatCardSeconds = 0)
    {
        var (normalizedName, normalizedDirection) = Validate(address, name, defaultDirection);
        ValidateOpenSeconds(openSeconds);
        ValidateCameraChannel(cameraChannelId);
        var normalizedAp = ValidateAntiPassbackMode(antiPassbackMode);
        ValidateRepeatCardSeconds(repeatCardSeconds);
        _store.Execute(
            """
            INSERT INTO access_doors (device_id, address, name, default_direction, enabled,
                                      compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                                      camera_channel_id, auto_open_group_id, anti_passback_mode, repeat_card_seconds)
            VALUES ($d, $a, $n, $dir, $e, $cc, $ct, $cv, $tg, $fg, $os, $cam, $ao, $ap, $rc);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$a", address);
                cmd.Parameters.AddWithValue("$n", normalizedName);
                cmd.Parameters.AddWithValue("$dir", normalizedDirection);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cc", compareCard ? 1 : 0);
                cmd.Parameters.AddWithValue("$ct", compareTimezone ? 1 : 0);
                cmd.Parameters.AddWithValue("$cv", compareValidity ? 1 : 0);
                cmd.Parameters.AddWithValue("$tg", (object?)timeGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$fg", (object?)freeAccessGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$os", openSeconds);
                cmd.Parameters.AddWithValue("$cam", (object?)cameraChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ao", (object?)autoOpenGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ap", normalizedAp);
                cmd.Parameters.AddWithValue("$rc", repeatCardSeconds);
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public AccessDoor? Get(long id) =>
        _store.Query(
            """
            SELECT id, device_id, address, name, default_direction, enabled,
                   compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                   camera_channel_id, clock_offset_seconds, last_time_sync_utc,
                   auto_open_group_id, auto_open_last_slot_utc,
                   anti_passback_mode, repeat_card_seconds
            FROM access_doors WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessDoor> List() =>
        _store.Query(
            """
            SELECT id, device_id, address, name, default_direction, enabled,
                   compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                   camera_channel_id, clock_offset_seconds, last_time_sync_utc,
                   auto_open_group_id, auto_open_last_slot_utc,
                   anti_passback_mode, repeat_card_seconds
            FROM access_doors ORDER BY device_id, address;
            """,
            static r =>
            {
                var rows = new List<AccessDoor>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    public IReadOnlyList<AccessDoor> ListByDevice(long deviceId) =>
        _store.Query(
            """
            SELECT id, device_id, address, name, default_direction, enabled,
                   compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                   camera_channel_id, clock_offset_seconds, last_time_sync_utc,
                   auto_open_group_id, auto_open_last_slot_utc,
                   anti_passback_mode, repeat_card_seconds
            FROM access_doors WHERE device_id = $d ORDER BY address;
            """,
            static r =>
            {
                var rows = new List<AccessDoor>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$d", deviceId));

    public void Update(
        long id,
        int address,
        string name,
        string defaultDirection = "In",
        bool enabled = true,
        bool compareCard = false,
        bool compareTimezone = false,
        bool compareValidity = false,
        long? timeGroupId = null,
        long? freeAccessGroupId = null,
        int openSeconds = DefaultOpenSeconds,
        int? cameraChannelId = null,
        int? clockOffsetSeconds = null,
        long? autoOpenGroupId = null,
        string? antiPassbackMode = null,
        int? repeatCardSeconds = null)
    {
        var (normalizedName, normalizedDirection) = Validate(address, name, defaultDirection);
        ValidateOpenSeconds(openSeconds);
        ValidateCameraChannel(cameraChannelId);
        if (clockOffsetSeconds is { } offset)
        {
            ValidateClockOffset(offset);
        }

        string? normalizedAp = antiPassbackMode is null ? null : ValidateAntiPassbackMode(antiPassbackMode);
        if (repeatCardSeconds is { } repeatSeconds)
        {
            ValidateRepeatCardSeconds(repeatSeconds);
        }

        _store.Execute(
            """
            UPDATE access_doors
            SET address = $a, name = $n, default_direction = $dir, enabled = $e,
                compare_card = $cc, compare_timezone = $ct, compare_validity = $cv,
                time_group_id = $tg, free_access_group_id = $fg, open_seconds = $os,
                camera_channel_id = $cam,
                clock_offset_seconds = COALESCE($co, clock_offset_seconds),
                auto_open_group_id = CASE WHEN $ao IS NULL THEN auto_open_group_id
                                          WHEN $ao = 0 THEN NULL
                                          ELSE $ao END,
                anti_passback_mode = COALESCE($ap, anti_passback_mode),
                repeat_card_seconds = COALESCE($rc, repeat_card_seconds)
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$a", address);
                cmd.Parameters.AddWithValue("$n", normalizedName);
                cmd.Parameters.AddWithValue("$dir", normalizedDirection);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cc", compareCard ? 1 : 0);
                cmd.Parameters.AddWithValue("$ct", compareTimezone ? 1 : 0);
                cmd.Parameters.AddWithValue("$cv", compareValidity ? 1 : 0);
                cmd.Parameters.AddWithValue("$tg", (object?)timeGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$fg", (object?)freeAccessGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$os", openSeconds);
                cmd.Parameters.AddWithValue("$cam", (object?)cameraChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$co", (object?)clockOffsetSeconds ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ao", (object?)autoOpenGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ap", (object?)normalizedAp ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rc", (object?)repeatCardSeconds ?? DBNull.Value);
            });
    }

    /// <summary>
    /// 引用這個時段群組的門數（§170：時段群組／不管制時段／自動開門三種綁定都算）。
    /// </summary>
    public int CountDoorsUsingTimeGroup(long groupId) =>
        (int)_store.Query(
            """
            SELECT COUNT(*) FROM access_doors
            WHERE time_group_id = $g OR free_access_group_id = $g OR auto_open_group_id = $g;
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$g", groupId));

    /// <summary>
    /// 記錄某道門的自動開門已在這個時段起點觸發過（§166）：同一個時段不重複送開門命令。
    /// </summary>
    public void MarkAutoOpenTriggered(long doorId, DateTime slotStartUtc)
    {
        _store.Execute(
            "UPDATE access_doors SET auto_open_last_slot_utc = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(slotStartUtc));
            });
    }

    /// <summary>設定某道門（刷卡機）的時鐘偏移（§161）；超出 ±86400 秒丟 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <summary>
    /// 設定門的一進一出模式與重複讀卡間隔（§189，欄位與 §174 相同；驗證規則同 <see cref="Update"/>）。
    /// 桌面門禁頁用這支單獨套用，避免動到既有的 Update 呼叫形狀（既有契約測試釘住）。
    /// </summary>
    public void SetAntiPassback(long doorId, string antiPassbackMode, int repeatCardSeconds)
    {
        var normalized = ValidateAntiPassbackMode(antiPassbackMode);
        ValidateRepeatCardSeconds(repeatCardSeconds);
        _store.Execute(
            "UPDATE access_doors SET anti_passback_mode = $ap, repeat_card_seconds = $rc WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$ap", normalized);
                cmd.Parameters.AddWithValue("$rc", repeatCardSeconds);
            });
    }

    public void SetClockOffset(long doorId, int offsetSeconds)
    {
        ValidateClockOffset(offsetSeconds);
        _store.Execute(
            "UPDATE access_doors SET clock_offset_seconds = $o WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$o", offsetSeconds);
            });
    }

    /// <summary>
    /// 對時（§161）：把 <paramref name="syncedUtc"/> 記為這道門的上次對時時刻；
    /// 有給 <paramref name="offsetSeconds"/> 就同時更新時鐘偏移（沒給＝沿用目前偏移）。
    /// </summary>
    public void RecordTimeSync(long doorId, DateTime syncedUtc, int? offsetSeconds = null)
    {
        if (offsetSeconds is { } offset)
        {
            ValidateClockOffset(offset);
        }

        _store.Execute(
            """
            UPDATE access_doors
            SET last_time_sync_utc = $t,
                clock_offset_seconds = COALESCE($o, clock_offset_seconds)
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(syncedUtc));
                cmd.Parameters.AddWithValue("$o", (object?)offsetSeconds ?? DBNull.Value);
            });
    }

    /// <summary>全體對時（§161）：把所有門的上次對時時刻記為 <paramref name="syncedUtc"/>（各自偏移保留）；回更新筆數。</summary>
    public long RecordTimeSyncAll(DateTime syncedUtc)
    {
        return _store.Query(
            """
            UPDATE access_doors SET last_time_sync_utc = $t;
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(syncedUtc)));
    }

    public void Delete(long id) =>
        _store.Execute("DELETE FROM access_doors WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    private static (string Name, string Direction) Validate(int address, string name, string defaultDirection)
    {
        if (address < 0 || address > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(address), address, "卡機位址必須在 00–99 之間（F4=88aa）。");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("門名稱不能是空白。", nameof(name));
        }

        var direction = defaultDirection?.Trim() ?? string.Empty;
        var normalized = direction.Equals("in", StringComparison.OrdinalIgnoreCase) ? "In"
            : direction.Equals("out", StringComparison.OrdinalIgnoreCase) ? "Out"
            : null;
        if (normalized is null)
        {
            throw new ArgumentException("預設方向只能是 In 或 Out。", nameof(defaultDirection));
        }

        return (AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "門名稱"), normalized);
    }

    /// <summary>門→攝影機頻道綁定（§157）須為正整數；null＝不連動，非正數丟 <see cref="ArgumentOutOfRangeException"/>。</summary>
    private static void ValidateCameraChannel(int? cameraChannelId)
    {
        if (cameraChannelId is { } channelId && channelId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cameraChannelId), cameraChannelId, "攝影機頻道必須是正整數（null＝不綁定）。");
        }
    }

    /// <summary>刷卡機時鐘偏移（§161）須在 ±86400 秒內；超界丟 <see cref="ArgumentOutOfRangeException"/>（API 轉 400）。</summary>
    private static void ValidateClockOffset(int offsetSeconds)
    {
        if (!AccessClockAlignment.IsValidOffset(offsetSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(offsetSeconds),
                offsetSeconds,
                $"時鐘偏移必須在 ±{AccessClockAlignment.MaxOffsetSeconds} 秒之間。");
        }
    }

    /// <summary>一進一出模式（§174）：off／single／multi（不分大小寫）；其餘丟 <see cref="ArgumentException"/>（API 轉 400）。</summary>
    private static string ValidateAntiPassbackMode(string mode)
    {
        var normalized = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized is not ("off" or "single" or "multi"))
        {
            throw new ArgumentException("一進一出模式必須是 off／single／multi。", nameof(mode));
        }

        return normalized;
    }

    /// <summary>重複讀卡間隔（§174）：0（關）或 1–600 秒；超界丟 <see cref="ArgumentOutOfRangeException"/>（API 轉 400）。</summary>
    private static void ValidateRepeatCardSeconds(int seconds)
    {
        if (seconds < 0 || seconds > 600)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "重複讀卡間隔必須在 0–600 秒之間（0＝關）。");
        }
    }

    /// <summary>開門時間必須在 1–600 秒之間（§146）；超界丟 <see cref="ArgumentOutOfRangeException"/>（API 轉 400）。</summary>
    private static void ValidateOpenSeconds(int openSeconds)
    {
        if (openSeconds < MinOpenSeconds || openSeconds > MaxOpenSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(openSeconds),
                openSeconds,
                $"開門時間必須在 {MinOpenSeconds}–{MaxOpenSeconds} 秒之間。");
        }
    }

    private static AccessDoor Read(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetInt64(1),
            r.GetInt32(2),
            r.GetString(3),
            r.GetString(4),
            r.GetInt32(5) != 0,
            r.GetInt32(6) != 0,
            r.GetInt32(7) != 0,
            r.GetInt32(8) != 0,
            r.IsDBNull(9) ? null : r.GetInt64(9),
            r.IsDBNull(10) ? null : r.GetInt64(10),
            r.GetInt32(11),
            r.IsDBNull(12) ? null : r.GetInt32(12),
            r.GetInt32(13),
            r.IsDBNull(14) ? null : SqliteStore.FromIso(r.GetString(14)),
            r.IsDBNull(15) ? null : r.GetInt64(15),
            r.IsDBNull(16) ? null : SqliteStore.FromIso(r.GetString(16)),
            r.GetString(17),
            r.GetInt32(18));
}
