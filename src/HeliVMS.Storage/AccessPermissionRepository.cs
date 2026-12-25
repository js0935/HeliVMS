namespace HeliVMS.Storage;

/// <summary>
/// 卡號 ↔ 門的權限（§98，Pongee 的 <c>Person</c>：ID／DoorNo／Mode）。
/// <c>Mode</c> 為 <c>allow</c>（允許）或 <c>deny</c>（拒絕）；同一組 (card, door) 唯一。
/// </summary>
public sealed record AccessCardDoor(long CardId, long DoorId, string Mode);

/// <summary>卡號 ↔ 門權限倉儲（§98，SqliteStore v61）。</summary>
public sealed class AccessPermissionRepository
{
    private readonly SqliteStore _store;

    public AccessPermissionRepository(SqliteStore store) => _store = store;

    /// <summary>設定某張卡在某道門的權限（allow／deny）；已存在則覆寫。</summary>
    public void Set(long cardId, long doorId, bool allowed = true)
    {
        _store.Execute(
            """
            INSERT INTO access_card_doors (card_id, door_id, mode)
            VALUES ($c, $d, $m)
            ON CONFLICT(card_id, door_id) DO UPDATE SET mode = excluded.mode;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", cardId);
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$m", allowed ? "allow" : "deny");
            });
    }

    public void Revoke(long cardId, long doorId) =>
        _store.Execute(
            "DELETE FROM access_card_doors WHERE card_id = $c AND door_id = $d;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", cardId);
                cmd.Parameters.AddWithValue("$d", doorId);
            });

    public IReadOnlyList<AccessCardDoor> ListByCard(long cardId) =>
        _store.Query(
            "SELECT card_id, door_id, mode FROM access_card_doors WHERE card_id = $c ORDER BY door_id;",
            static r =>
            {
                var rows = new List<AccessCardDoor>();
                while (r.Read())
                {
                    rows.Add(new AccessCardDoor(r.GetInt64(0), r.GetInt64(1), r.GetString(2)));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$c", cardId));

    /// <summary>這張卡在名冊上「明確允許」的門；沒有資料時回空集合。</summary>
    public IReadOnlySet<long> AllowedDoorIds(long cardId)
    {
        var set = new HashSet<long>();
        foreach (var row in ListByCard(cardId))
        {
            if (string.Equals(row.Mode, "allow", StringComparison.OrdinalIgnoreCase))
            {
                set.Add(row.DoorId);
            }
        }

        return set;
    }

    /// <summary>這張卡是否有任何權限資料（用來決定要不要套用矩陣判定）。</summary>
    public bool HasAny(long cardId) => ListByCard(cardId).Count > 0;

    /// <summary>
    /// 依矩陣判定「這張卡可否通過這道門」：沒有任何權限資料時回 <c>null</c>（不套用），
    /// 有資料時回 true（明確 allow）或 false（沒有 allow，含明確 deny）。
    /// </summary>
    public bool? CanPass(long cardId, long doorId)
    {
        var rows = ListByCard(cardId);
        if (rows.Count == 0)
        {
            return null;
        }

        foreach (var row in rows)
        {
            if (row.DoorId == doorId && string.Equals(row.Mode, "allow", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
