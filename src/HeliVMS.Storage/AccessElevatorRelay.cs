using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>電梯樓層群組 ↔ 樓層繼電器的對應（§276）：同群組同樓層唯一。</summary>
public sealed record AccessElevatorRelay(long Id, string ElevatorNo, int RelayId, DateTime? UpdatedAtUtc);

/// <summary>電梯樓層群組 ↔ 繼電器樓層的欄位規則與刷卡樓層判定（§276）。</summary>
public static class AccessElevatorRelayPolicy
{
    public const int MinRelayId = AccessCardFloorPolicy.MinRelayId;
    public const int MaxRelayId = AccessCardFloorPolicy.MaxRelayId;

    /// <summary>正規化樓層群組編號（去空白、驗長度、不可空白）；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeElevatorNo(string? elevatorNo)
    {
        var normalized = AccessLimits.CheckLength(elevatorNo, AccessLimits.MaxCardNoLength, "樓層群組編號");
        if (normalized.Length == 0)
        {
            throw new ArgumentException("樓層群組編號不能是空白。", nameof(elevatorNo));
        }

        return normalized;
    }

    /// <summary>驗證樓層繼電器編號（1–96）；不合法丟 <see cref="ArgumentOutOfRangeException"/>。</summary>
    public static void ValidateRelayId(int relayId)
    {
        if (relayId is < MinRelayId or > MaxRelayId)
        {
            throw new ArgumentOutOfRangeException(nameof(relayId), relayId, $"樓層繼電器編號必須在 {MinRelayId}–{MaxRelayId} 之間。");
        }
    }

    /// <summary>
    /// 刷卡樓層判定（純函式，§276）：這張卡在「群組對應的樓層」裡有沒有至少一層的通行權限。
    /// 群組沒有對應任何樓層（<paramref name="groupRelays"/> 為空）→ 不套用樓層檢查，回 <c>true</c>。
    /// </summary>
    public static bool IsCardAllowedForGroup(
        IEnumerable<int>? groupRelays,
        IEnumerable<AccessCardFloor> floors,
        string? cardNo)
    {
        ArgumentNullException.ThrowIfNull(floors);
        var relays = (groupRelays ?? []).Distinct().ToList();
        if (relays.Count == 0)
        {
            return true;
        }

        var list = floors as IReadOnlyList<AccessCardFloor> ?? floors.ToList();
        return relays.Any(relayId => AccessCardFloorPolicy.IsAllowed(list, cardNo, relayId));
    }
}

/// <summary>
/// 電梯樓層群組 ↔ 樓層繼電器倉儲（§276，SqliteStore v85）：<c>access_elevator_relays</c> 的 CRUD 與整群組取代。
/// 只存與顯示、不下發。
/// </summary>
public sealed class AccessElevatorRelayRepository
{
    private readonly SqliteStore _store;

    public AccessElevatorRelayRepository(SqliteStore store) => _store = store;

    /// <summary>全部對應，依群組編號、樓層、再依 id 排序。</summary>
    public IReadOnlyList<AccessElevatorRelay> List() => _store.Query(
        """
        SELECT id, elevator_no, relay_id, updated_at_utc
        FROM access_elevator_relays
        ORDER BY elevator_no, relay_id, id;
        """,
        static r =>
        {
            var list = new List<AccessElevatorRelay>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>某個樓層群組對應的樓層（依樓層升冪）；群組編號空白回空清單。</summary>
    public IReadOnlyList<AccessElevatorRelay> ListByElevator(string? elevatorNo)
    {
        var group = (elevatorNo ?? string.Empty).Trim();
        if (group.Length == 0)
        {
            return [];
        }

        return _store.Query(
            """
            SELECT id, elevator_no, relay_id, updated_at_utc
            FROM access_elevator_relays
            WHERE elevator_no = $e COLLATE NOCASE
            ORDER BY relay_id, id;
            """,
            static r =>
            {
                var list = new List<AccessElevatorRelay>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$e", group));
    }

    /// <summary>某個樓層群組對應的樓層編號（升冪、去重）；群組不存在回空清單。</summary>
    public IReadOnlyList<int> RelayIdsForElevator(string? elevatorNo)
        => ListByElevator(elevatorNo).Select(static e => e.RelayId).Distinct().OrderBy(static id => id).ToList();

    /// <summary>新增或更新一筆（同群組同樓層 upsert）；不合法丟 <see cref="ArgumentException"/>，回傳列 id。</summary>
    public long Set(string? elevatorNo, int relayId)
    {
        var group = AccessElevatorRelayPolicy.NormalizeElevatorNo(elevatorNo);
        AccessElevatorRelayPolicy.ValidateRelayId(relayId);
        _store.Execute(
            """
            INSERT INTO access_elevator_relays (elevator_no, relay_id, updated_at_utc)
            VALUES ($e, $r, $now)
            ON CONFLICT(elevator_no, relay_id) DO UPDATE SET updated_at_utc = $now;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", group);
                cmd.Parameters.AddWithValue("$r", relayId);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });
        return _store.Query(
            "SELECT id FROM access_elevator_relays WHERE elevator_no = $e AND relay_id = $r;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", group);
                cmd.Parameters.AddWithValue("$r", relayId);
            });
    }

    /// <summary>刪除一筆（群組＋樓層）；不存在回 <c>false</c>。</summary>
    public bool Delete(string? elevatorNo, int relayId)
    {
        var group = (elevatorNo ?? string.Empty).Trim();
        if (group.Length == 0)
        {
            return false;
        }

        var before = _store.Query(
            "SELECT COUNT(*) FROM access_elevator_relays WHERE elevator_no = $e COLLATE NOCASE AND relay_id = $r;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", group);
                cmd.Parameters.AddWithValue("$r", relayId);
            });
        if (before == 0)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_elevator_relays WHERE elevator_no = $e COLLATE NOCASE AND relay_id = $r;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", group);
                cmd.Parameters.AddWithValue("$r", relayId);
            });
        return true;
    }

    /// <summary>清掉某個樓層群組的全部樓層對應，回傳刪除列數。</summary>
    public int ClearElevator(string? elevatorNo)
    {
        var group = (elevatorNo ?? string.Empty).Trim();
        if (group.Length == 0)
        {
            return 0;
        }

        var before = _store.Query(
            "SELECT COUNT(*) FROM access_elevator_relays WHERE elevator_no = $e COLLATE NOCASE;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$e", group));
        if (before == 0)
        {
            return 0;
        }

        _store.Execute(
            "DELETE FROM access_elevator_relays WHERE elevator_no = $e COLLATE NOCASE;",
            cmd => cmd.Parameters.AddWithValue("$e", group));
        return (int)before;
    }

    /// <summary>
    /// 整群組取代（§276）：單一交易內先刪掉該群組全部對應，再插入傳入樓層（去重、1–96）；
    /// 空集合＝清空該群組樓層對應。不合法丟 <see cref="ArgumentException"/>，回傳寫入列數。
    /// </summary>
    public int ReplaceForElevator(string? elevatorNo, IEnumerable<int>? relayIds)
    {
        var group = AccessElevatorRelayPolicy.NormalizeElevatorNo(elevatorNo);
        var relays = (relayIds ?? []).Distinct().OrderBy(static id => id).ToList();
        foreach (var relayId in relays)
        {
            AccessElevatorRelayPolicy.ValidateRelayId(relayId);
        }

        var now = DateTime.UtcNow.ToString("O");
        _store.InTransaction(() =>
        {
            _store.Execute(
                "DELETE FROM access_elevator_relays WHERE elevator_no = $e COLLATE NOCASE;",
                cmd => cmd.Parameters.AddWithValue("$e", group));
            foreach (var relayId in relays)
            {
                _store.Execute(
                    """
                    INSERT INTO access_elevator_relays (elevator_no, relay_id, updated_at_utc)
                    VALUES ($e, $r, $now);
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$e", group);
                        cmd.Parameters.AddWithValue("$r", relayId);
                        cmd.Parameters.AddWithValue("$now", now);
                    });
            }
        });
        return relays.Count;
    }

    private static AccessElevatorRelay Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetInt32(2),
        r.IsDBNull(3) ? null : DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}
