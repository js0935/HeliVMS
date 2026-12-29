using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 一個時段（§95）：<c>DaysMask</c> 位元 0=週一 … 6=週日（ISO 星期順序）、
/// <c>StartMinute</c>／<c>EndMinute</c> 為當日 0–1440 的分鐘；<c>EndMinute &lt;= StartMinute</c> 表示跨午夜
/// （<c>EndMinute == StartMinute</c> 視為空時段，不匹配）。
/// </summary>
public sealed record AccessTimeWindow(int DaysMask, int StartMinute, int EndMinute);

/// <summary>時區（一組時段，最多 8 段；§95）。</summary>
public sealed record AccessTimezone(long Id, string Name);

/// <summary>時段群組（引用多個時區；§95）。</summary>
public sealed record AccessTimeGroup(long Id, string Name);

/// <summary>假日（§95）：該日整天視為不在時段內。</summary>
public sealed record AccessHoliday(long Id, DateOnly Day);

/// <summary>時間區類型（§332 門禁重設計）：門禁／自動切換讀卡模式／卡鐘報時／不管制時段。</summary>
public static class AccessTimeZoneTypes
{
    public const string Access = "access";
    public const string AutoSwitch = "auto_switch";
    public const string Chime = "chime";
    public const string Free = "free";

    public static readonly IReadOnlyList<string> All = [Access, AutoSwitch, Chime, Free];

    public static bool IsValid(string? type) => type is Access or AutoSwitch or Chime or Free;

    public static string Normalize(string? type)
    {
        var value = (type ?? string.Empty).Trim();
        if (!IsValid(value))
        {
            throw new ArgumentException("時間區類型必須是 access／auto_switch／chime／free。", nameof(type));
        }

        return value;
    }
}

/// <summary>時間區（含類型與 1–8 段時段；§332）。</summary>
public sealed record AccessTimezoneInfo(
    long Id,
    string Name,
    string ZoneType,
    IReadOnlyList<AccessTimeWindow> Windows);

/// <summary>假日類型（§332）：一般假日／彈性假日。</summary>
public static class AccessHolidayKinds
{
    public const string Holiday = "holiday";
    public const string Flexible = "flexible";

    public static readonly IReadOnlyList<string> All = [Holiday, Flexible];

    public static bool IsValid(string? kind) => kind is Holiday or Flexible;

    public static string Normalize(string? kind)
    {
        var value = (kind ?? string.Empty).Trim();
        if (!IsValid(value))
        {
            throw new ArgumentException("假日類型必須是 holiday 或 flexible。", nameof(kind));
        }

        return value;
    }
}

/// <summary>假日（含類型；§332）。</summary>
public sealed record AccessHolidayInfo(long Id, DateOnly Day, string Kind);

/// <summary>
/// 門禁時段／時段群組／假日倉儲（§95，SqliteStore v60）。
/// 時區 → 最多 8 個時段；時段群組 → 多個時區；門的 <c>time_group_id</c> 指向群組。
/// </summary>
public sealed class AccessTimeRepository
{
    private readonly SqliteStore _store;

    /// <summary>時段查詢快取的有效秒數（§176）：設定很少變動，短 TTL 換掉每次判定都查 DB。</summary>
    private const int WindowsCacheTtlSeconds = 2;

    private readonly object _windowsGate = new();
    private readonly Dictionary<long, (IReadOnlyList<AccessTimeWindow> Windows, DateTime CachedUtc)> _windowsCache = [];

    public AccessTimeRepository(SqliteStore store) => _store = store;

    /// <summary>清掉時段快取（<paramref name="groupId"/> 有給只清該群組，沒給全清）。</summary>
    private void InvalidateWindowsCache(long? groupId = null)
    {
        lock (_windowsGate)
        {
            if (groupId is { } g)
            {
                _windowsCache.Remove(g);
            }
            else
            {
                _windowsCache.Clear();
            }
        }
    }

    public long AddTimezone(string name)
    {
        var normalized = RequireName(name);
        _store.Execute(
            "INSERT INTO access_timezones (name) VALUES ($n);",
            cmd => cmd.Parameters.AddWithValue("$n", normalized));
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public void DeleteTimezone(long id)
    {
        _store.Execute("DELETE FROM access_timezones WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        InvalidateWindowsCache();
    }

    /// <summary>引用這個時區的時段群組數（§170：刪除時區前的引用檢查）。</summary>
    public int CountGroupsUsingTimezone(long timezoneId) =>
        (int)_store.Query(
            "SELECT COUNT(DISTINCT group_id) FROM access_time_group_zones WHERE timezone_id = $z;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$z", timezoneId));

    public IReadOnlyList<AccessTimezone> ListTimezones() =>
        _store.Query(
            "SELECT id, name FROM access_timezones ORDER BY id;",
            static r =>
            {
                var rows = new List<AccessTimezone>();
                while (r.Read())
                {
                    rows.Add(new AccessTimezone(r.GetInt64(0), r.GetString(1)));
                }

                return rows;
            });

    /// <summary>整批取代一個時區的時段（最多 8 段）。</summary>
    public void SetSegments(long timezoneId, IReadOnlyList<AccessTimeWindow> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        if (windows.Count > 8)
        {
            throw new ArgumentException("一個時區最多 8 個時段。", nameof(windows));
        }

        foreach (var w in windows)
        {
            ValidateWindow(w);
        }

        _store.Execute("DELETE FROM access_timezone_segments WHERE timezone_id = $z;", cmd => cmd.Parameters.AddWithValue("$z", timezoneId));
        InvalidateWindowsCache();
        for (var i = 0; i < windows.Count; i++)
        {
            var w = windows[i];
            var seq = i + 1;
            _store.Execute(
                """
                INSERT INTO access_timezone_segments (timezone_id, seq, days_mask, start_minute, end_minute)
                VALUES ($z, $s, $d, $a, $b);
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$z", timezoneId);
                    cmd.Parameters.AddWithValue("$s", seq);
                    cmd.Parameters.AddWithValue("$d", w.DaysMask);
                    cmd.Parameters.AddWithValue("$a", w.StartMinute);
                    cmd.Parameters.AddWithValue("$b", w.EndMinute);
                });
        }
    }

    public IReadOnlyList<AccessTimeWindow> ListSegments(long timezoneId) =>
        _store.Query(
            """
            SELECT days_mask, start_minute, end_minute
            FROM access_timezone_segments WHERE timezone_id = $z ORDER BY seq;
            """,
            static r =>
            {
                var rows = new List<AccessTimeWindow>();
                while (r.Read())
                {
                    rows.Add(new AccessTimeWindow(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$z", timezoneId));

    public long AddGroup(string name)
    {
        var normalized = RequireName(name);
        _store.Execute(
            "INSERT INTO access_time_groups (name) VALUES ($n);",
            cmd => cmd.Parameters.AddWithValue("$n", normalized));
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public void DeleteGroup(long id)
    {
        _store.Execute("DELETE FROM access_time_groups WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        InvalidateWindowsCache(id);
    }

    public IReadOnlyList<AccessTimeGroup> ListGroups() =>
        _store.Query(
            "SELECT id, name FROM access_time_groups ORDER BY id;",
            static r =>
            {
                var rows = new List<AccessTimeGroup>();
                while (r.Read())
                {
                    rows.Add(new AccessTimeGroup(r.GetInt64(0), r.GetString(1)));
                }

                return rows;
            });

    /// <summary>群組內引用的時區 id（依加入順序；§114）。</summary>
    public IReadOnlyList<long> ListZoneIdsForGroup(long groupId) =>
        _store.Query(
            "SELECT timezone_id FROM access_time_group_zones WHERE group_id = $g ORDER BY id;",
            static r =>
            {
                var rows = new List<long>();
                while (r.Read())
                {
                    rows.Add(r.GetInt64(0));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$g", groupId));

    public void AddZoneToGroup(long groupId, long timezoneId)
    {
        _store.Execute(
            "INSERT OR IGNORE INTO access_time_group_zones (group_id, timezone_id) VALUES ($g, $z);",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$z", timezoneId);
            });
        InvalidateWindowsCache(groupId);
    }

    public void RemoveZoneFromGroup(long groupId, long timezoneId)
    {
        _store.Execute(
            "DELETE FROM access_time_group_zones WHERE group_id = $g AND timezone_id = $z;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$z", timezoneId);
            });
        InvalidateWindowsCache(groupId);
    }

    /// <summary>把群組內所有時區的時段攤平成一串，供 <c>AccessDecision</c> 判定。</summary>
    /// <remarks>§176：短 TTL（<see cref="WindowsCacheTtlSeconds"/> 秒）快取；本行程的寫入會立即失效。</remarks>
    public IReadOnlyList<AccessTimeWindow> ListWindowsForGroup(long groupId)
    {
        var now = DateTime.UtcNow;
        lock (_windowsGate)
        {
            if (_windowsCache.TryGetValue(groupId, out var cached)
                && (now - cached.CachedUtc).TotalSeconds < WindowsCacheTtlSeconds)
            {
                return cached.Windows;
            }
        }

        var windows = _store.Query(
            """
            SELECT s.days_mask, s.start_minute, s.end_minute
            FROM access_time_group_zones gz
            JOIN access_timezone_segments s ON s.timezone_id = gz.timezone_id
            WHERE gz.group_id = $g
            ORDER BY gz.id, s.seq;
            """,
            static r =>
            {
                var rows = new List<AccessTimeWindow>();
                while (r.Read())
                {
                    rows.Add(new AccessTimeWindow(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2)));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$g", groupId));
        lock (_windowsGate)
        {
            _windowsCache[groupId] = (windows, DateTime.UtcNow);
        }

        return windows;
    }

    public long AddHoliday(DateOnly day, string? kind = null)
    {
        var normalizedKind = string.IsNullOrWhiteSpace(kind) ? AccessHolidayKinds.Holiday : AccessHolidayKinds.Normalize(kind);
        _store.Execute(
            "INSERT INTO access_holidays (day, kind) VALUES ($d, $k);",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$k", normalizedKind);
            });
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>時間區清單（含類型與時段；§332）。</summary>
    public IReadOnlyList<AccessTimezoneInfo> ListTimezoneInfos()
    {
        var list = new List<AccessTimezoneInfo>();
        foreach (var zone in ListTimezones())
        {
            list.Add(new AccessTimezoneInfo(zone.Id, zone.Name, GetZoneType(zone.Id), ListSegments(zone.Id)));
        }

        return list;
    }

    /// <summary>讀一個時間區的類型；不存在回 access。</summary>
    public string GetZoneType(long timezoneId)
    {
        var raw = _store.Query(
            "SELECT zone_type FROM access_timezones WHERE id = $id;",
            static r => r.Read() ? r.GetString(0) : null,
            cmd => cmd.Parameters.AddWithValue("$id", timezoneId));
        return raw is not null && AccessTimeZoneTypes.IsValid(raw) ? raw : AccessTimeZoneTypes.Access;
    }

    /// <summary>設定時間區類型；時間區不存在回 false。</summary>
    public bool SetZoneType(long timezoneId, string? zoneType)
    {
        var normalized = AccessTimeZoneTypes.Normalize(zoneType);
        _store.Execute(
            "UPDATE access_timezones SET zone_type = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$t", normalized);
                cmd.Parameters.AddWithValue("$id", timezoneId);
            });
        return _store.Query(
            "SELECT COUNT(*) FROM access_timezones WHERE id = $id;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$id", timezoneId)) > 0;
    }

    /// <summary>設定假日類型（holiday／flexible；§332）。</summary>
    public void SetHolidayKind(long id, string? kind)
    {
        var normalized = AccessHolidayKinds.Normalize(kind);
        _store.Execute(
            "UPDATE access_holidays SET kind = $k WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$k", normalized);
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>全部假日（含類型；§332）。</summary>
    public IReadOnlyList<AccessHolidayInfo> ListHolidayInfos() =>
        _store.Query(
            "SELECT id, day, kind FROM access_holidays ORDER BY day;",
            static r =>
            {
                var rows = new List<AccessHolidayInfo>();
                while (r.Read())
                {
                    rows.Add(new AccessHolidayInfo(
                        r.GetInt64(0),
                        DateOnly.ParseExact(r.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                        r.IsDBNull(2) ? AccessHolidayKinds.Holiday : r.GetString(2)));
                }

                return rows;
            });

    public void DeleteHoliday(long id) =>
        _store.Execute("DELETE FROM access_holidays WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessHoliday> ListHolidays() =>
        _store.Query(
            "SELECT id, day FROM access_holidays ORDER BY day;",
            static r =>
            {
                var rows = new List<AccessHoliday>();
                while (r.Read())
                {
                    rows.Add(new AccessHoliday(r.GetInt64(0), DateOnly.ParseExact(r.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture)));
                }

                return rows;
            });

    /// <summary>假日集合（供 <c>AccessDecision</c> 直接查）。</summary>
    public IReadOnlySet<DateOnly> HolidaySet()
    {
        var set = new HashSet<DateOnly>();
        foreach (var h in ListHolidays())
        {
            set.Add(h.Day);
        }

        return set;
    }

    private static string RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("名稱不能是空白。", nameof(name));
        }

        return AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "名稱");
    }

    private static void ValidateWindow(AccessTimeWindow w)
    {
        if (w.DaysMask is < 0 or > 127)
        {
            throw new ArgumentOutOfRangeException(nameof(w), w.DaysMask, "星期遮罩必須在 0–127 之間。");
        }

        if (w.StartMinute is < 0 or > 1439)
        {
            throw new ArgumentOutOfRangeException(nameof(w), w.StartMinute, "開始分鐘必須在 0–1439 之間。");
        }

        if (w.EndMinute is < 0 or > 1440)
        {
            throw new ArgumentOutOfRangeException(nameof(w), w.EndMinute, "結束分鐘必須在 0–1440 之間。");
        }
    }
}
