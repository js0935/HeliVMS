namespace HeliVMS.Storage;

/// <summary>互鎖門組（§160）：同組的門不得同時開啟（mantrap／前室互鎖）。</summary>
public sealed record AccessInterlockGroup(long Id, string Name);

/// <summary>某道門最近一次成功開門的狀態（§160）：開門後 <c>OpenSeconds</c> 秒內視為仍開著。</summary>
public sealed record AccessDoorOpening(long DoorId, DateTime OpenedUtc, int OpenSeconds)
{
    /// <summary>電鎖復歸時刻（開門時刻 ＋ 開門時間）。</summary>
    public DateTime ReleaseUtc => OpenedUtc.AddSeconds(OpenSeconds);

    /// <summary>在 <paramref name="utcNow"/> 當下是否仍視為開著（恰好到復歸時刻即不算）。</summary>
    public bool IsOpenAt(DateTime utcNow) => ReleaseUtc > utcNow;
}

/// <summary>互鎖拒絕的原因（§160）：哪一道同組的門仍開著、還要幾秒才復歸。</summary>
public sealed record AccessInterlockBlock(long DoorId, long BlockingDoorId, int RemainingSeconds);

/// <summary>
/// 多門互鎖判定（§160，純函式）：同一組互鎖門裡，只要有任何其他門仍在開門時間內就拒絕開門（fail-closed）。
/// 判定順序：排除自己 → 依門 id 排序（結果可重現）→ 取第一個仍開著的門 → 剩餘秒數無條件進位（至少 1）。
/// </summary>
public static class AccessInterlockPolicy
{
    /// <summary>互鎖拒絕的穩定理由碼（寫進稽核／API 的 Outcome 以外，也供外部判斷）。</summary>
    public const string CodeInterlock = "interlock";

    /// <summary>
    /// 找出同組中仍開著的門；沒有則回 null（允許開門）。
    /// <paramref name="groupDoorIds"/> 是該門所屬所有互鎖門組的成員聯集（可含自己）；<paramref name="lookup"/> 查最近一次開門狀態。
    /// </summary>
    public static AccessInterlockBlock? FindBlock(
        long doorId,
        DateTime utcNow,
        IEnumerable<long>? groupDoorIds,
        Func<long, AccessDoorOpening?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        if (groupDoorIds is null)
        {
            return null;
        }

        foreach (var other in groupDoorIds.Where(id => id != doorId).Distinct().OrderBy(id => id))
        {
            if (lookup(other) is not { } opening || !opening.IsOpenAt(utcNow))
            {
                continue;
            }

            var remaining = (int)Math.Ceiling((opening.ReleaseUtc - utcNow).TotalSeconds);
            return new AccessInterlockBlock(doorId, other, Math.Max(1, remaining));
        }

        return null;
    }
}

/// <summary>
/// 互鎖門組與開門狀態倉儲（§160，schema v69）：<c>access_interlock_groups</c>／<c>access_interlock_members</c>／
/// <c>access_door_openings</c>。開門成功時寫入 <c>access_door_openings</c>（每道門一列，覆寫），
/// 開門前以 <see cref="FindBlock"/> 檢查同組其他門是否仍開著。
/// </summary>
public sealed class AccessInterlockRepository
{
    private readonly SqliteStore _store;

    public AccessInterlockRepository(SqliteStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>新增互鎖門組（名稱不可空白、長度受限；同名衝突由 UNIQUE 約束擲出 SqliteException）。</summary>
    public long AddGroup(string name)
    {
        var normalized = RequireName(name);
        _store.Execute(
            "INSERT INTO access_interlock_groups (name) VALUES ($n);",
            cmd => cmd.Parameters.AddWithValue("$n", normalized));
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public void DeleteGroup(long id) =>
        _store.Execute("DELETE FROM access_interlock_groups WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    public AccessInterlockGroup? GetGroup(long id) =>
        _store.Query(
            "SELECT id, name FROM access_interlock_groups WHERE id = $id;",
            static r => r.Read() ? new AccessInterlockGroup(r.GetInt64(0), r.GetString(1)) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessInterlockGroup> ListGroups() =>
        _store.Query(
            "SELECT id, name FROM access_interlock_groups ORDER BY id;",
            static r =>
            {
                var rows = new List<AccessInterlockGroup>();
                while (r.Read())
                {
                    rows.Add(new AccessInterlockGroup(r.GetInt64(0), r.GetString(1)));
                }

                return rows;
            });

    /// <summary>把一道門加入互鎖門組（重複加入為無操作）。</summary>
    public void AddDoor(long groupId, long doorId) =>
        _store.Execute(
            "INSERT OR IGNORE INTO access_interlock_members (group_id, door_id) VALUES ($g, $d);",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$d", doorId);
            });

    public void RemoveDoor(long groupId, long doorId) =>
        _store.Execute(
            "DELETE FROM access_interlock_members WHERE group_id = $g AND door_id = $d;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$d", doorId);
            });

    public IReadOnlyList<long> ListDoorIds(long groupId) =>
        _store.Query(
            "SELECT door_id FROM access_interlock_members WHERE group_id = $g ORDER BY door_id;",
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

    /// <summary>這道門所屬的互鎖門組 id（可屬多組）。</summary>
    public IReadOnlyList<long> ListGroupIdsForDoor(long doorId) =>
        _store.Query(
            "SELECT group_id FROM access_interlock_members WHERE door_id = $d ORDER BY group_id;",
            static r =>
            {
                var rows = new List<long>();
                while (r.Read())
                {
                    rows.Add(r.GetInt64(0));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$d", doorId));

    /// <summary>記錄一次成功開門（覆寫該門的上一筆）。</summary>
    public void RecordOpening(long doorId, DateTime openedUtc, int openSeconds)
    {
        if (openSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(openSeconds), openSeconds, "開門時間必須大於 0。");
        }

        _store.Execute(
            """
            INSERT OR REPLACE INTO access_door_openings (door_id, opened_utc, open_seconds)
            VALUES ($d, $o, $s);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$o", SqliteStore.Iso(openedUtc));
                cmd.Parameters.AddWithValue("$s", openSeconds);
            });
    }

    public AccessDoorOpening? GetOpening(long doorId) =>
        _store.Query(
            "SELECT door_id, opened_utc, open_seconds FROM access_door_openings WHERE door_id = $d;",
            static r => r.Read()
                ? new AccessDoorOpening(r.GetInt64(0), SqliteStore.FromIso(r.GetString(1)), r.GetInt32(2))
                : null,
            cmd => cmd.Parameters.AddWithValue("$d", doorId));

    /// <summary>
    /// 開門前檢查互鎖（§160）：<paramref name="doorId"/> 所屬任一互鎖門組中，只要還有其他門在開門時間內就回阻擋原因；
    /// 沒分組或同組都復歸了就回 null（允許開門）。
    /// </summary>
    public AccessInterlockBlock? FindBlock(long doorId, DateTime utcNow)
    {
        var groupIds = ListGroupIdsForDoor(doorId);
        if (groupIds.Count == 0)
        {
            return null;
        }

        var members = new HashSet<long>();
        foreach (var groupId in groupIds)
        {
            foreach (var member in ListDoorIds(groupId))
            {
                members.Add(member);
            }
        }

        if (members.Count <= 1)
        {
            return null;
        }

        var openings = new Dictionary<long, AccessDoorOpening>();
        foreach (var member in members)
        {
            if (GetOpening(member) is { } opening)
            {
                openings[member] = opening;
            }
        }

        return AccessInterlockPolicy.FindBlock(doorId, utcNow, members, id => openings.TryGetValue(id, out var o) ? o : null);
    }

    private static string RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("互鎖門組名稱不能是空白。", nameof(name));
        }

        return AccessLimits.CheckLength(name.Trim(), AccessLimits.MaxNameLength, "互鎖門組名稱");
    }
}
