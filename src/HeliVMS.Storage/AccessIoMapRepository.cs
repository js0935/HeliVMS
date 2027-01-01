using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門 ↔ IO 接點角色（§439，schema v94；設計見 docs/ACCESS-IO-MAP.md §3.1）。
/// 一扇門每個角色最多一顆接點（<c>UNIQUE(door_id, role)</c>）。
/// </summary>
public sealed record AccessDoorIoLink(
    long Id,
    long DoorId,
    string Role,
    int? IoPortId,
    int? IoChannelId,
    bool ActiveLow,
    int PulseSeconds,
    bool Enabled,
    string Comment);

/// <summary>門 ↔ IO 接點角色的存取（§439）。</summary>
public sealed class AccessDoorIoRepository
{
    /// <summary>允許的角色（與 schema CHECK 一致）。</summary>
    public static readonly string[] Roles =
    [
        "door_sensor",
        "exit_button",
        "lock_relay",
        "alarm_relay",
        "reader_beep",
    ];

    /// <summary>脈衝秒數上限（避免一個設定把繼電器鎖死）。</summary>
    public const int MaxPulseSeconds = 3600;

    private readonly SqliteStore _store;

    public AccessDoorIoRepository(SqliteStore store) => _store = store;

    private const string Columns =
        "id, door_id, role, io_port_id, io_channel_id, active_low, pulse_seconds, enabled, comment";

    private static AccessDoorIoLink Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt64(1),
        r.GetString(2),
        r.IsDBNull(3) ? null : r.GetInt32(3),
        r.IsDBNull(4) ? null : r.GetInt32(4),
        r.GetInt32(5) != 0,
        r.GetInt32(6),
        r.GetInt32(7) != 0,
        r.IsDBNull(8) ? string.Empty : r.GetString(8));

    /// <summary>全部角色的對應（依門、角色排序）。</summary>
    public IReadOnlyList<AccessDoorIoLink> List() =>
        _store.Query($"SELECT {Columns} FROM access_door_io_links ORDER BY door_id, role;", r =>
        {
            var rows = new List<AccessDoorIoLink>();
            while (r.Read())
            {
                rows.Add(Read(r));
            }

            return rows;
        });

    public IReadOnlyList<AccessDoorIoLink> ListByDoor(long doorId) =>
        _store.Query($"SELECT {Columns} FROM access_door_io_links WHERE door_id = $d ORDER BY role;", r =>
        {
            var rows = new List<AccessDoorIoLink>();
            while (r.Read())
            {
                rows.Add(Read(r));
            }

            return rows;
        }, cmd => cmd.Parameters.AddWithValue("$d", doorId));

    public AccessDoorIoLink? Get(long doorId, string role)
    {
        var normalized = ValidateRole(role);
        return _store.Query(
            $"SELECT {Columns} FROM access_door_io_links WHERE door_id = $d AND role = $r;",
            r => r.Read() ? Read(r) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$r", normalized);
            });
    }

    public AccessDoorIoLink? GetByPort(int ioPortId) =>
        _store.Query(
            $"SELECT {Columns} FROM access_door_io_links WHERE io_port_id = $p ORDER BY id LIMIT 1;",
            r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$p", ioPortId));

    /// <summary>
    /// 設定（新增或更新）一扇門的某個角色接點。同一 (door, role) 已存在時更新，不新增第二列。
    /// </summary>
    public AccessDoorIoLink Set(
        long doorId,
        string role,
        int? ioPortId,
        int? ioChannelId = null,
        bool activeLow = false,
        int pulseSeconds = 0,
        bool enabled = true,
        string comment = "")
    {
        if (doorId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(doorId), doorId, "door_id 必須大於 0");
        }

        var normalizedRole = ValidateRole(role);
        ValidatePulseSeconds(pulseSeconds);
        var now = SqliteStore.Iso(DateTime.UtcNow);
        _store.Execute(
            """
            INSERT INTO access_door_io_links
                (door_id, role, io_port_id, io_channel_id, active_low, pulse_seconds, enabled, comment, created_at_utc, updated_at_utc)
            VALUES ($d, $r, $p, $c, $al, $ps, $e, $cmt, $t, $t)
            ON CONFLICT(door_id, role) DO UPDATE SET
                io_port_id = $p,
                io_channel_id = $c,
                active_low = $al,
                pulse_seconds = $ps,
                enabled = $e,
                comment = $cmt,
                updated_at_utc = $t;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$r", normalizedRole);
                cmd.Parameters.AddWithValue("$p", (object?)ioPortId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$c", (object?)ioChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$al", activeLow ? 1 : 0);
                cmd.Parameters.AddWithValue("$ps", pulseSeconds);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cmt", comment?.Trim() ?? string.Empty);
                cmd.Parameters.AddWithValue("$t", now);
            });

        return Get(doorId, normalizedRole)
               ?? throw new InvalidOperationException("access_door_io_links 寫入後讀不到資料");
    }

    public bool Delete(long doorId, string role)
    {
        var normalized = ValidateRole(role);
        var before = _store.Query(
            "SELECT COUNT(*) FROM access_door_io_links WHERE door_id = $d AND role = $r;",
            r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$r", normalized);
            });
        if (before == 0)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_door_io_links WHERE door_id = $d AND role = $r;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$r", normalized);
            });
        return true;
    }

    public int DeleteByDoor(long doorId) => _store.Query(
        "DELETE FROM access_door_io_links WHERE door_id = $d; SELECT changes();",
        r => r.Read() ? r.GetInt32(0) : 0,
        cmd => cmd.Parameters.AddWithValue("$d", doorId));

    public int DeleteByPort(int ioPortId) => _store.Query(
        "DELETE FROM access_door_io_links WHERE io_port_id = $p; SELECT changes();",
        r => r.Read() ? r.GetInt32(0) : 0,
        cmd => cmd.Parameters.AddWithValue("$p", ioPortId));

    private static string ValidateRole(string role)
    {
        var normalized = role?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!Roles.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的門↔IO 角色：{role}（允許：{string.Join("／", Roles)}）", nameof(role));
        }

        return normalized;
    }

    private static void ValidatePulseSeconds(int pulseSeconds)
    {
        if (pulseSeconds < 0 || pulseSeconds > MaxPulseSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pulseSeconds), pulseSeconds, $"pulse_seconds 必須在 0–{MaxPulseSeconds} 之間");
        }
    }
}

/// <summary>地圖節點關聯線（§439，schema v94；設計見 docs/ACCESS-IO-MAP.md §3.2）。</summary>
public sealed record MapLink(
    long Id,
    int MapId,
    string SourceKind,
    long SourceId,
    string TargetKind,
    long TargetId,
    string LinkType,
    string Label,
    bool Enabled);

/// <summary>地圖關聯線的存取（§439）。</summary>
public sealed class MapLinkRepository
{
    public static readonly string[] NodeKinds = ["map_device", "door", "io_port"];

    public static readonly string[] LinkTypes = ["door_camera", "door_io", "io_io", "trigger", "interlock"];

    private readonly SqliteStore _store;

    public MapLinkRepository(SqliteStore store) => _store = store;

    private const string Columns =
        "id, map_id, source_kind, source_id, target_kind, target_id, link_type, label, enabled";

    private static MapLink Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt32(1),
        r.GetString(2),
        r.GetInt64(3),
        r.GetString(4),
        r.GetInt64(5),
        r.GetString(6),
        r.IsDBNull(7) ? string.Empty : r.GetString(7),
        r.GetInt32(8) != 0);

    /// <summary>新增一條關聯線；重複（同一組節點與類型）擲回 <see cref="Microsoft.Data.Sqlite.SqliteException"/>。</summary>
    public long Add(
        int mapId,
        string sourceKind,
        long sourceId,
        string targetKind,
        long targetId,
        string linkType,
        string label = "",
        bool enabled = true)
    {
        var sk = ValidateNodeKind(sourceKind, nameof(sourceKind));
        var tk = ValidateNodeKind(targetKind, nameof(targetKind));
        var lt = ValidateLinkType(linkType);
        if (sourceId <= 0 || targetId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceId), "關聯線的來源與目標 id 必須大於 0");
        }

        if (sk == tk && sourceId == targetId)
        {
            throw new ArgumentException("關聯線的來源與目標不可相同（自我關聯沒有意義）", nameof(targetId));
        }

        var now = SqliteStore.Iso(DateTime.UtcNow);
        return _store.Query(
            """
            INSERT INTO map_links
                (map_id, source_kind, source_id, target_kind, target_id, link_type, label, enabled, created_at_utc, updated_at_utc)
            VALUES ($m, $sk, $si, $tk, $ti, $lt, $lb, $e, $t, $t);
            SELECT last_insert_rowid();
            """,
            r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$m", mapId);
                cmd.Parameters.AddWithValue("$sk", sk);
                cmd.Parameters.AddWithValue("$si", sourceId);
                cmd.Parameters.AddWithValue("$tk", tk);
                cmd.Parameters.AddWithValue("$ti", targetId);
                cmd.Parameters.AddWithValue("$lt", lt);
                cmd.Parameters.AddWithValue("$lb", label?.Trim() ?? string.Empty);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$t", now);
            });
    }

    public IReadOnlyList<MapLink> List(int mapId) =>
        _store.Query(
            $"SELECT {Columns} FROM map_links WHERE map_id = $m ORDER BY id;",
            r =>
            {
                var rows = new List<MapLink>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$m", mapId));

    public MapLink? Get(long id) =>
        _store.Query(
            $"SELECT {Columns} FROM map_links WHERE id = $id;",
            r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public bool SetEnabled(long id, bool enabled)
    {
        var exists = Get(id) is not null;
        if (!exists)
        {
            return false;
        }

        _store.Execute(
            "UPDATE map_links SET enabled = $e, updated_at_utc = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    public bool Delete(long id)
    {
        var exists = Get(id) is not null;
        if (!exists)
        {
            return false;
        }

        _store.Execute("DELETE FROM map_links WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    public int DeleteByMap(int mapId) => _store.Query(
        "DELETE FROM map_links WHERE map_id = $m; SELECT changes();",
        r => r.Read() ? r.GetInt32(0) : 0,
        cmd => cmd.Parameters.AddWithValue("$m", mapId));

    private static string ValidateNodeKind(string kind, string paramName)
    {
        var normalized = kind?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!NodeKinds.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的節點種類：{kind}（允許：{string.Join("／", NodeKinds)}）", paramName);
        }

        return normalized;
    }

    private static string ValidateLinkType(string linkType)
    {
        var normalized = linkType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!LinkTypes.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的關聯線種類：{linkType}（允許：{string.Join("／", LinkTypes)}）", nameof(linkType));
        }

        return normalized;
    }
}

/// <summary>地圖分區多邊形（§439，schema v94；設計見 docs/ACCESS-IO-MAP.md §3.3）。</summary>
public sealed record MapZone(
    long Id,
    int MapId,
    string Name,
    string Kind,
    string PolygonJson,
    string Color,
    double Opacity,
    string DoorIdsJson,
    string IoPortIdsJson,
    bool Enabled,
    int SortOrder);

/// <summary>地圖分區的存取（§439）。</summary>
public sealed class MapZoneRepository
{
    public static readonly string[] Kinds = ["area", "floor", "restricted", "evacuation"];

    private readonly SqliteStore _store;

    public MapZoneRepository(SqliteStore store) => _store = store;

    private const string Columns =
        "id, map_id, name, kind, polygon_json, color, opacity, door_ids_json, io_port_ids_json, enabled, sort_order";

    private static MapZone Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt32(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetDouble(6),
        r.GetString(7),
        r.GetString(8),
        r.GetInt32(9) != 0,
        r.GetInt32(10));

    public long Add(
        int mapId,
        string name,
        string polygonJson,
        string kind = "area",
        string color = "#2A5C8A",
        double opacity = 0.18,
        string doorIdsJson = "[]",
        string ioPortIdsJson = "[]",
        bool enabled = true,
        int sortOrder = 0)
    {
        var n = ValidateName(name);
        var k = ValidateKind(kind);
        var polygon = ValidatePolygon(polygonJson);
        var doors = ValidateIdArray(doorIdsJson, nameof(doorIdsJson));
        var ports = ValidateIdArray(ioPortIdsJson, nameof(ioPortIdsJson));
        var op = ValidateOpacity(opacity);
        var now = SqliteStore.Iso(DateTime.UtcNow);
        return _store.Query(
            """
            INSERT INTO map_zones
                (map_id, name, kind, polygon_json, color, opacity, door_ids_json, io_port_ids_json, enabled, sort_order, created_at_utc, updated_at_utc)
            VALUES ($m, $n, $k, $pj, $c, $o, $dj, $ij, $e, $so, $t, $t);
            SELECT last_insert_rowid();
            """,
            r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$m", mapId);
                cmd.Parameters.AddWithValue("$n", n);
                cmd.Parameters.AddWithValue("$k", k);
                cmd.Parameters.AddWithValue("$pj", polygon);
                cmd.Parameters.AddWithValue("$c", string.IsNullOrWhiteSpace(color) ? "#2A5C8A" : color.Trim());
                cmd.Parameters.AddWithValue("$o", op);
                cmd.Parameters.AddWithValue("$dj", doors);
                cmd.Parameters.AddWithValue("$ij", ports);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$so", sortOrder);
                cmd.Parameters.AddWithValue("$t", now);
            });
    }

    public IReadOnlyList<MapZone> List(int mapId) =>
        _store.Query(
            $"SELECT {Columns} FROM map_zones WHERE map_id = $m ORDER BY sort_order, id;",
            r =>
            {
                var rows = new List<MapZone>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$m", mapId));

    public MapZone? Get(long id) =>
        _store.Query(
            $"SELECT {Columns} FROM map_zones WHERE id = $id;",
            r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public bool Update(
        long id,
        string name,
        string polygonJson,
        string kind = "area",
        string color = "#2A5C8A",
        double opacity = 0.18,
        string doorIdsJson = "[]",
        string ioPortIdsJson = "[]",
        int sortOrder = 0)
    {
        if (Get(id) is null)
        {
            return false;
        }

        var n = ValidateName(name);
        var k = ValidateKind(kind);
        var polygon = ValidatePolygon(polygonJson);
        var doors = ValidateIdArray(doorIdsJson, nameof(doorIdsJson));
        var ports = ValidateIdArray(ioPortIdsJson, nameof(ioPortIdsJson));
        var op = ValidateOpacity(opacity);
        _store.Execute(
            """
            UPDATE map_zones SET
                name = $n, kind = $k, polygon_json = $pj, color = $c, opacity = $o,
                door_ids_json = $dj, io_port_ids_json = $ij, sort_order = $so, updated_at_utc = $t
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", n);
                cmd.Parameters.AddWithValue("$k", k);
                cmd.Parameters.AddWithValue("$pj", polygon);
                cmd.Parameters.AddWithValue("$c", string.IsNullOrWhiteSpace(color) ? "#2A5C8A" : color.Trim());
                cmd.Parameters.AddWithValue("$o", op);
                cmd.Parameters.AddWithValue("$dj", doors);
                cmd.Parameters.AddWithValue("$ij", ports);
                cmd.Parameters.AddWithValue("$so", sortOrder);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    public bool SetEnabled(long id, bool enabled)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "UPDATE map_zones SET enabled = $e, updated_at_utc = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute("DELETE FROM map_zones WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    public int DeleteByMap(int mapId) => _store.Query(
        "DELETE FROM map_zones WHERE map_id = $m; SELECT changes();",
        r => r.Read() ? r.GetInt32(0) : 0,
        cmd => cmd.Parameters.AddWithValue("$m", mapId));

    private static string ValidateName(string name)
    {
        var normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            throw new ArgumentException("分區名稱不可空白", nameof(name));
        }

        return normalized;
    }

    private static string ValidateKind(string kind)
    {
        var normalized = kind?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!Kinds.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的分區種類：{kind}（允許：{string.Join("／", Kinds)}）", nameof(kind));
        }

        return normalized;
    }

    private static double ValidateOpacity(double opacity)
    {
        if (!double.IsFinite(opacity) || opacity < 0 || opacity > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(opacity), opacity, "透明度必須在 0–1 之間");
        }

        return opacity;
    }

    private static string ValidatePolygon(string polygonJson)
    {
        var normalized = polygonJson?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            throw new ArgumentException("分區多邊形不可空白（至少 3 個頂點）", nameof(polygonJson));
        }

        using var doc = ParseJson(normalized, nameof(polygonJson));
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() < 3)
        {
            throw new ArgumentException("分區多邊形至少需要 3 個 [x, y] 頂點", nameof(polygonJson));
        }

        foreach (var point in doc.RootElement.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Array || point.GetArrayLength() != 2)
            {
                throw new ArgumentException("分區多邊形每個頂點必須是 [x, y]", nameof(polygonJson));
            }

            foreach (var coord in point.EnumerateArray())
            {
                if (coord.ValueKind != JsonValueKind.Number || !coord.TryGetDouble(out var v) || v < 0 || v > 1)
                {
                    throw new ArgumentException("分區多邊形座標必須是 0–1 的比例數值", nameof(polygonJson));
                }
            }
        }

        return normalized;
    }

    private static string ValidateIdArray(string json, string paramName)
    {
        var normalized = string.IsNullOrWhiteSpace(json) ? "[]" : json.Trim();
        using var doc = ParseJson(normalized, paramName);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new ArgumentException("必須是 id 陣列 JSON", paramName);
        }

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt64(out var id) || id <= 0)
            {
                throw new ArgumentException("陣列元素必須是大於 0 的整數 id", paramName);
            }
        }

        return normalized;
    }

    private static JsonDocument ParseJson(string json, string paramName)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"JSON 格式不合法：{ex.Message}", paramName, ex);
        }
    }
}

/// <summary>門禁事件 → DO 動作的觸發器（§439，schema v94；設計見 docs/ACCESS-IO-MAP.md §3.4）。</summary>
public sealed record AccessIoTrigger(
    long Id,
    string Name,
    long? DoorId,
    string EventType,
    string Direction,
    string CardMatch,
    string Action,
    int? IoPortId,
    int? IoChannelId,
    int PulseSeconds,
    int DelayMs,
    int CooldownSec,
    bool Enabled,
    string Comment);

/// <summary>刷卡觸發器的存取（§439）。</summary>
public sealed class AccessIoTriggerRepository
{
    public static readonly string[] EventTypes =
    [
        "granted", "denied", "door_open", "door_closed", "door_held", "tamper", "emergency",
    ];

    public static readonly string[] Actions = ["pulse", "on", "off", "toggle"];

    public static readonly string[] Directions = ["", "In", "Out"];

    public const int MaxPulseSeconds = 3600;

    public const int MaxDelayMs = 60000;

    public const int MaxCooldownSec = 3600;

    private readonly SqliteStore _store;
    private readonly AccessDoorIoRepository _doorIo;

    public AccessIoTriggerRepository(SqliteStore store)
    {
        _store = store;
        _doorIo = new AccessDoorIoRepository(store);
    }

    private const string Columns =
        "id, name, door_id, event_type, direction, card_match, action, io_port_id, io_channel_id, " +
        "pulse_seconds, delay_ms, cooldown_sec, enabled, comment";

    private static AccessIoTrigger Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetInt64(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.GetString(6),
        r.IsDBNull(7) ? null : r.GetInt32(7),
        r.IsDBNull(8) ? null : r.GetInt32(8),
        r.GetInt32(9),
        r.GetInt32(10),
        r.GetInt32(11),
        r.GetInt32(12) != 0,
        r.IsDBNull(13) ? string.Empty : r.GetString(13));

    public long Add(
        string name,
        long? doorId,
        string eventType,
        string action,
        int? ioPortId,
        int? ioChannelId = null,
        string direction = "",
        string cardMatch = "",
        int pulseSeconds = 0,
        int delayMs = 0,
        int cooldownSec = 0,
        bool enabled = true,
        string comment = "")
    {
        var n = ValidateName(name);
        var et = ValidateEventType(eventType);
        var act = ValidateAction(action);
        var dir = ValidateDirection(direction);
        ValidateTarget(ioPortId, ioChannelId);
        ValidateRanges(pulseSeconds, delayMs, cooldownSec);
        RejectSelfReference(doorId, ioPortId);
        var now = SqliteStore.Iso(DateTime.UtcNow);
        return _store.Query(
            """
            INSERT INTO access_io_triggers
                (name, door_id, event_type, direction, card_match, action, io_port_id, io_channel_id,
                 pulse_seconds, delay_ms, cooldown_sec, enabled, comment, created_at_utc, updated_at_utc)
            VALUES ($n, $d, $et, $dir, $cm, $a, $p, $c, $ps, $dm, $cd, $e, $cmt, $t, $t);
            SELECT last_insert_rowid();
            """,
            r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", n);
                cmd.Parameters.AddWithValue("$d", (object?)doorId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$et", et);
                cmd.Parameters.AddWithValue("$dir", dir);
                cmd.Parameters.AddWithValue("$cm", cardMatch?.Trim() ?? string.Empty);
                cmd.Parameters.AddWithValue("$a", act);
                cmd.Parameters.AddWithValue("$p", (object?)ioPortId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$c", (object?)ioChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ps", pulseSeconds);
                cmd.Parameters.AddWithValue("$dm", delayMs);
                cmd.Parameters.AddWithValue("$cd", cooldownSec);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cmt", comment?.Trim() ?? string.Empty);
                cmd.Parameters.AddWithValue("$t", now);
            });
    }

    public IReadOnlyList<AccessIoTrigger> List() =>
        _store.Query($"SELECT {Columns} FROM access_io_triggers ORDER BY id;", r =>
        {
            var rows = new List<AccessIoTrigger>();
            while (r.Read())
            {
                rows.Add(Read(r));
            }

            return rows;
        });

    /// <summary>指定門的觸發器；<paramref name="doorId"/> 為 null 時回全部。</summary>
    public IReadOnlyList<AccessIoTrigger> ListByDoor(long? doorId) =>
        doorId is null
            ? List()
            : _store.Query(
                $"SELECT {Columns} FROM access_io_triggers WHERE door_id = $d ORDER BY id;",
                r =>
                {
                    var rows = new List<AccessIoTrigger>();
                    while (r.Read())
                    {
                        rows.Add(Read(r));
                    }

                    return rows;
                },
                cmd => cmd.Parameters.AddWithValue("$d", doorId.Value));

    /// <summary>
    /// 會在某扇門發生某種事件時命中的啟用中觸發器：門專屬＋全域（<c>door_id IS NULL</c>），依 id 排序。
    /// </summary>
    public IReadOnlyList<AccessIoTrigger> ListMatching(long doorId, string eventType)
    {
        var et = ValidateEventType(eventType);
        return _store.Query(
            $"SELECT {Columns} FROM access_io_triggers WHERE enabled = 1 AND event_type = $et AND (door_id = $d OR door_id IS NULL) ORDER BY id;",
            r =>
            {
                var rows = new List<AccessIoTrigger>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$et", et);
                cmd.Parameters.AddWithValue("$d", doorId);
            });
    }

    public AccessIoTrigger? Get(long id) =>
        _store.Query(
            $"SELECT {Columns} FROM access_io_triggers WHERE id = $id;",
            r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public bool Update(
        long id,
        string name,
        long? doorId,
        string eventType,
        string action,
        int? ioPortId,
        int? ioChannelId = null,
        string direction = "",
        string cardMatch = "",
        int pulseSeconds = 0,
        int delayMs = 0,
        int cooldownSec = 0,
        bool enabled = true,
        string comment = "")
    {
        if (Get(id) is null)
        {
            return false;
        }

        var n = ValidateName(name);
        var et = ValidateEventType(eventType);
        var act = ValidateAction(action);
        var dir = ValidateDirection(direction);
        ValidateTarget(ioPortId, ioChannelId);
        ValidateRanges(pulseSeconds, delayMs, cooldownSec);
        RejectSelfReference(doorId, ioPortId);
        _store.Execute(
            """
            UPDATE access_io_triggers SET
                name = $n, door_id = $d, event_type = $et, direction = $dir, card_match = $cm,
                action = $a, io_port_id = $p, io_channel_id = $c,
                pulse_seconds = $ps, delay_ms = $dm, cooldown_sec = $cd,
                enabled = $e, comment = $cmt, updated_at_utc = $t
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", n);
                cmd.Parameters.AddWithValue("$d", (object?)doorId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$et", et);
                cmd.Parameters.AddWithValue("$dir", dir);
                cmd.Parameters.AddWithValue("$cm", cardMatch?.Trim() ?? string.Empty);
                cmd.Parameters.AddWithValue("$a", act);
                cmd.Parameters.AddWithValue("$p", (object?)ioPortId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$c", (object?)ioChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ps", pulseSeconds);
                cmd.Parameters.AddWithValue("$dm", delayMs);
                cmd.Parameters.AddWithValue("$cd", cooldownSec);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cmt", comment?.Trim() ?? string.Empty);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    public bool SetEnabled(long id, bool enabled)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "UPDATE access_io_triggers SET enabled = $e, updated_at_utc = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$id", id);
            });
        return true;
    }

    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute("DELETE FROM access_io_triggers WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    public int DeleteByDoor(long doorId) => _store.Query(
        "DELETE FROM access_io_triggers WHERE door_id = $d; SELECT changes();",
        r => r.Read() ? r.GetInt32(0) : 0,
        cmd => cmd.Parameters.AddWithValue("$d", doorId));

    private static string ValidateName(string name)
    {
        var normalized = name?.Trim() ?? string.Empty;
        if (normalized.Length == 0)
        {
            throw new ArgumentException("觸發器名稱不可空白", nameof(name));
        }

        return normalized;
    }

    private static string ValidateEventType(string eventType)
    {
        var normalized = eventType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!EventTypes.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的門禁事件種類：{eventType}（允許：{string.Join("／", EventTypes)}）", nameof(eventType));
        }

        return normalized;
    }

    private static string ValidateAction(string action)
    {
        var normalized = action?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!Actions.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的 DO 動作：{action}（允許：{string.Join("／", Actions)}）", nameof(action));
        }

        return normalized;
    }

    private static string ValidateDirection(string direction)
    {
        var normalized = direction?.Trim() ?? string.Empty;
        if (!Directions.Contains(normalized, StringComparer.Ordinal))
        {
            throw new ArgumentException($"未知的方向：{direction}（允許：空白／In／Out）", nameof(direction));
        }

        return normalized;
    }

    private static void ValidateTarget(int? ioPortId, int? ioChannelId)
    {
        if (ioPortId is null && ioChannelId is null)
        {
            throw new ArgumentException("觸發器必須指定目標接點（io_port_id）或通道（io_channel_id）");
        }
    }

    private static void ValidateRanges(int pulseSeconds, int delayMs, int cooldownSec)
    {
        if (pulseSeconds < 0 || pulseSeconds > MaxPulseSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pulseSeconds), pulseSeconds, $"pulse_seconds 必須在 0–{MaxPulseSeconds} 之間");
        }

        if (delayMs < 0 || delayMs > MaxDelayMs)
        {
            throw new ArgumentOutOfRangeException(
                nameof(delayMs), delayMs, $"delay_ms 必須在 0–{MaxDelayMs} 之間");
        }

        if (cooldownSec < 0 || cooldownSec > MaxCooldownSec)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cooldownSec), cooldownSec, $"cooldown_sec 必須在 0–{MaxCooldownSec} 之間");
        }
    }

    /// <summary>
    /// 防迴圈（設計 §4.4）：觸發器目標不可指向同一扇門的門磁或出口按鈕接點，否則會自己觸發自己。
    /// </summary>
    private void RejectSelfReference(long? doorId, int? ioPortId)
    {
        if (doorId is not long door || ioPortId is not int port)
        {
            return;
        }

        foreach (var role in new[] { "door_sensor", "exit_button" })
        {
            if (_doorIo.Get(door, role) is { IoPortId: int linked } && linked == port)
            {
                throw new ArgumentException(
                    $"觸發器目標接點 #{port} 已是門 #{door} 的 {role}，指向它會形成自我觸發迴圈",
                    nameof(ioPortId));
            }
        }
    }
}
