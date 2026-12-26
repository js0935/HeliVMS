namespace HeliVMS.Storage;

/// <summary>
/// 消防／緊急全開的範圍與門解析（§167）：純函式。
/// <c>all</c>＝全部啟用的門；<c>group</c>＝指定互鎖門組內且啟用的門（消防全開不受互鎖阻擋）。
/// </summary>
public static class AccessEmergencyPolicy
{
    /// <summary>全部門。</summary>
    public const string ScopeAll = "all";

    /// <summary>指定互鎖門組。</summary>
    public const string ScopeGroup = "group";

    /// <summary>觸發緊急全開的稽核動作代碼。</summary>
    public const string AuditTrigger = "access.emergency.trigger";

    /// <summary>解除緊急全開的稽核動作代碼。</summary>
    public const string AuditRelease = "access.emergency.release";

    /// <summary>正規化範圍字串（all／group，不分大小寫）；其餘回 null。</summary>
    public static string? NormalizeScope(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        ScopeAll => ScopeAll,
        ScopeGroup => ScopeGroup,
        _ => null,
    };

    /// <summary>
    /// IO 規則參數（<c>IoRuleActionRecord.Param</c>）：空白或 <c>all</c> → 全部門；
    /// <c>group:N</c>（N&gt;0）→ 互鎖門組 N；其餘格式回 null（無效）。
    /// </summary>
    public static (string Scope, long? GroupId)? ParseParam(string? param)
    {
        if (string.IsNullOrWhiteSpace(param) || param.Trim().Equals(ScopeAll, StringComparison.OrdinalIgnoreCase))
        {
            return (ScopeAll, null);
        }

        var trimmed = param.Trim();
        const string prefix = "group:";
        if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(trimmed[prefix.Length..], out var groupId)
            && groupId > 0)
        {
            return (ScopeGroup, groupId);
        }

        return null;
    }

    /// <summary>
    /// 解析要送開門命令的門：all＝全部啟用門（去重）；group＝該門組內且啟用的門（依群組順序、去重）。
    /// 未知範圍或 group 沒給 id 回空清單。
    /// </summary>
    public static IReadOnlyList<long> ResolveDoorIds(
        string scope,
        long? groupId,
        IEnumerable<long> enabledDoorIds,
        IEnumerable<long> groupDoorIds)
    {
        var enabled = enabledDoorIds.Distinct().ToList();
        if (scope == ScopeAll)
        {
            return enabled;
        }

        if (scope != ScopeGroup || groupId is null)
        {
            return [];
        }

        var enabledSet = enabled.ToHashSet();
        return groupDoorIds.Distinct().Where(enabledSet.Contains).ToList();
    }
}

/// <summary>一筆緊急全開紀錄（§167）：active＝目前仍作用中（未解除）。</summary>
public sealed record AccessEmergencyRelease(
    long Id,
    string Scope,
    long? GroupId,
    bool Active,
    DateTime TriggeredUtc,
    DateTime? ReleasedUtc,
    string Source,
    string? Detail);

/// <summary>
/// 緊急全開紀錄倉儲（§167，SqliteStore v72）：Trigger（同範圍已有作用中則回既有 id）、
/// ReleaseActive（全部或指定 id）、ListActive、ListRecent、Get。
/// </summary>
public sealed class AccessEmergencyRepository
{
    private readonly SqliteStore _store;

    public AccessEmergencyRepository(SqliteStore store) => _store = store;

    /// <summary>
    /// 觸發緊急全開紀錄：同一個 scope＋group 已有作用中紀錄時不新增，回既有 id 且 <c>Created=false</c>。
    /// </summary>
    public (long Id, bool Created) Trigger(string scope, long? groupId, string source, string? detail, DateTime atUtc)
    {
        var existing = _store.Query(
            "SELECT id FROM access_emergency_releases WHERE active = 1 AND scope = $s AND group_id IS $g ORDER BY id LIMIT 1;",
            static r => r.Read() ? (long?)r.GetInt64(0) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", scope);
                cmd.Parameters.AddWithValue("$g", (object?)groupId ?? DBNull.Value);
            });
        if (existing is { } id)
        {
            return (id, false);
        }

        _store.Execute(
            """
            INSERT INTO access_emergency_releases (scope, group_id, active, triggered_utc, source, detail)
            VALUES ($s, $g, 1, $t, $src, $d);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", scope);
                cmd.Parameters.AddWithValue("$g", (object?)groupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(atUtc));
                cmd.Parameters.AddWithValue("$src", source ?? string.Empty);
                cmd.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
            });
        var newId = _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
        return (newId, true);
    }

    /// <summary>解除作用中的緊急全開（<paramref name="releaseId"/> 有給只解除該筆，沒給解除全部）；回解除筆數。</summary>
    public int ReleaseActive(long? releaseId, DateTime atUtc)
    {
        var sql = releaseId is null
            ? "UPDATE access_emergency_releases SET active = 0, released_utc = $t WHERE active = 1; SELECT changes();"
            : "UPDATE access_emergency_releases SET active = 0, released_utc = $t WHERE active = 1 AND id = $id; SELECT changes();";
        return (int)_store.Query(
            sql,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(atUtc));
                if (releaseId is { } id)
                {
                    cmd.Parameters.AddWithValue("$id", id);
                }
            });
    }

    /// <summary>目前作用中的緊急全開紀錄（新到舊）。</summary>
    public IReadOnlyList<AccessEmergencyRelease> ListActive() =>
        Query("SELECT id, scope, group_id, active, triggered_utc, released_utc, source, detail FROM access_emergency_releases WHERE active = 1 ORDER BY id DESC;");

    /// <summary>最近 N 筆紀錄（含已解除；新到舊）。</summary>
    public IReadOnlyList<AccessEmergencyRelease> ListRecent(int limit = 20) =>
        _store.Query(
            """
            SELECT id, scope, group_id, active, triggered_utc, released_utc, source, detail
            FROM access_emergency_releases ORDER BY id DESC LIMIT $n;
            """,
            ReadAll,
            cmd => cmd.Parameters.AddWithValue("$n", Math.Clamp(limit, 1, 500)));

    public AccessEmergencyRelease? Get(long id) =>
        _store.Query(
            """
            SELECT id, scope, group_id, active, triggered_utc, released_utc, source, detail
            FROM access_emergency_releases WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    private IReadOnlyList<AccessEmergencyRelease> Query(string sql) =>
        _store.Query(
            sql,
            static r =>
            {
                var rows = new List<AccessEmergencyRelease>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    private static IReadOnlyList<AccessEmergencyRelease> ReadAll(Microsoft.Data.Sqlite.SqliteDataReader r)
    {
        var rows = new List<AccessEmergencyRelease>();
        while (r.Read())
        {
            rows.Add(Read(r));
        }

        return rows;
    }

    private static AccessEmergencyRelease Read(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetString(1),
            r.IsDBNull(2) ? null : r.GetInt64(2),
            r.GetInt32(3) != 0,
            SqliteStore.FromIso(r.GetString(4)),
            r.IsDBNull(5) ? null : SqliteStore.FromIso(r.GetString(5)),
            r.GetString(6),
            r.IsDBNull(7) ? null : r.GetString(7));
}
