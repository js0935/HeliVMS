using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 樓層權限矩陣（§274）：卡號 × 樓層繼電器（<c>RelayID</c> 1–96）的一列一權限，同卡同樓層唯一。
/// <para>
/// <b>本表目前只存與顯示</b>：樓層權限的下發（<c>UploadElevator</c>／<c>VM</c>／<c>BlockID</c> 類命令）
/// 尚未由實機封包確認，所以還不下發到樓層控制主機、也不參與門禁開門判定；
/// 權限判定目前只有純函式 <see cref="AccessCardFloorPolicy.IsAllowed"/> 與
/// <see cref="AccessCardFloorPolicy.AllowedRelays"/> 供查詢與後續接線使用。
/// </para>
/// </summary>
public sealed record AccessCardFloor(
    long Id,
    string CardNo,
    int RelayId,
    bool Enabled,
    DateTime? UpdatedAtUtc);

/// <summary>樓層權限的欄位規則與權限判定純函式（§274）。</summary>
public static class AccessCardFloorPolicy
{
    public const int MinRelayId = AccessElevatorRules.MinRelayId;
    public const int MaxRelayId = AccessElevatorRules.MaxRelayId;

    /// <summary>正規化卡號（去空白、驗長度、不可空白）；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeCardNo(string? cardNo)
    {
        var normalized = AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
        if (normalized.Length == 0)
        {
            throw new ArgumentException("卡號不能是空白。", nameof(cardNo));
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
    /// 權限判定（純函式）：這張卡能不能去這個樓層——要有 (卡號, 樓層) 這一列且 <c>Enabled</c> 為真。
    /// 卡號比較不分大小寫、忽略前後空白。
    /// </summary>
    public static bool IsAllowed(IEnumerable<AccessCardFloor> entries, string? cardNo, int relayId)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return false;
        }

        return entries.Any(e =>
            e.Enabled
            && e.RelayId == relayId
            && string.Equals(e.CardNo, card, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>這張卡可通行的樓層（只取啟用中的，依樓層編號升冪、去重）。</summary>
    public static IReadOnlyList<int> AllowedRelays(IEnumerable<AccessCardFloor> entries, string? cardNo)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return [];
        }

        return entries
            .Where(e => e.Enabled && string.Equals(e.CardNo, card, StringComparison.OrdinalIgnoreCase))
            .Select(static e => e.RelayId)
            .Distinct()
            .OrderBy(static id => id)
            .ToList();
    }
}

/// <summary>
/// 樓層權限矩陣倉儲（§274，SqliteStore v84）：<c>access_card_floors</c> 的 CRUD 與整卡取代。
/// 只存與顯示、不下發。
/// </summary>
public sealed class AccessCardFloorRepository
{
    private readonly SqliteStore _store;

    public AccessCardFloorRepository(SqliteStore store) => _store = store;

    /// <summary>全部樓層權限，依卡號、樓層、再依 id 排序。</summary>
    public IReadOnlyList<AccessCardFloor> List() => _store.Query(
        """
        SELECT id, card_no, relay_id, enabled, updated_at_utc
        FROM access_card_floors
        ORDER BY card_no, relay_id, id;
        """,
        static r =>
        {
            var list = new List<AccessCardFloor>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>某張卡的全部樓層權限（依樓層排序）；卡號空白回空清單。</summary>
    public IReadOnlyList<AccessCardFloor> ListByCard(string? cardNo)
    {
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return [];
        }

        return _store.Query(
            """
            SELECT id, card_no, relay_id, enabled, updated_at_utc
            FROM access_card_floors
            WHERE card_no = $c COLLATE NOCASE
            ORDER BY relay_id, id;
            """,
            static r =>
            {
                var list = new List<AccessCardFloor>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$c", card));
    }

    /// <summary>新增或更新一筆（同卡同樓層 upsert）；不合法丟 <see cref="ArgumentException"/>，回傳列 id。</summary>
    public long Set(string? cardNo, int relayId, bool enabled = true)
    {
        var card = AccessCardFloorPolicy.NormalizeCardNo(cardNo);
        AccessCardFloorPolicy.ValidateRelayId(relayId);
        _store.Execute(
            """
            INSERT INTO access_card_floors (card_no, relay_id, enabled, updated_at_utc)
            VALUES ($c, $r, $e, $now)
            ON CONFLICT(card_no, relay_id) DO UPDATE SET enabled = $e, updated_at_utc = $now;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", card);
                cmd.Parameters.AddWithValue("$r", relayId);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });
        return _store.Query(
            "SELECT id FROM access_card_floors WHERE card_no = $c AND relay_id = $r;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", card);
                cmd.Parameters.AddWithValue("$r", relayId);
            });
    }

    /// <summary>刪除一筆（卡號＋樓層）；不存在回 <c>false</c>。</summary>
    public bool Delete(string? cardNo, int relayId)
    {
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return false;
        }

        var before = _store.Query(
            "SELECT COUNT(*) FROM access_card_floors WHERE card_no = $c COLLATE NOCASE AND relay_id = $r;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", card);
                cmd.Parameters.AddWithValue("$r", relayId);
            });
        if (before == 0)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_card_floors WHERE card_no = $c COLLATE NOCASE AND relay_id = $r;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", card);
                cmd.Parameters.AddWithValue("$r", relayId);
            });
        return true;
    }

    /// <summary>清掉某張卡的全部樓層權限，回傳刪除列數。</summary>
    public int ClearCard(string? cardNo)
    {
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return 0;
        }

        var before = _store.Query(
            "SELECT COUNT(*) FROM access_card_floors WHERE card_no = $c COLLATE NOCASE;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$c", card));
        if (before == 0)
        {
            return 0;
        }

        _store.Execute(
            "DELETE FROM access_card_floors WHERE card_no = $c COLLATE NOCASE;",
            cmd => cmd.Parameters.AddWithValue("$c", card));
        return (int)before;
    }

    /// <summary>
    /// 整張卡取代（矩陣 UI 的儲存）：在單一交易內先刪掉該卡全部列，再插入傳入的樓層（去重、1–96）；
    /// 空集合＝清空該卡樓層權限。不合法丟 <see cref="ArgumentException"/>，回傳寫入列數。
    /// </summary>
    public int ReplaceForCard(string? cardNo, IEnumerable<int>? relayIds)
    {
        var card = AccessCardFloorPolicy.NormalizeCardNo(cardNo);
        var relays = (relayIds ?? []).Distinct().OrderBy(static id => id).ToList();
        foreach (var relayId in relays)
        {
            AccessCardFloorPolicy.ValidateRelayId(relayId);
        }

        var now = DateTime.UtcNow.ToString("O");
        _store.InTransaction(() =>
        {
            _store.Execute(
                "DELETE FROM access_card_floors WHERE card_no = $c COLLATE NOCASE;",
                cmd => cmd.Parameters.AddWithValue("$c", card));
            foreach (var relayId in relays)
            {
                _store.Execute(
                    """
                    INSERT INTO access_card_floors (card_no, relay_id, enabled, updated_at_utc)
                    VALUES ($c, $r, 1, $now);
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$c", card);
                        cmd.Parameters.AddWithValue("$r", relayId);
                        cmd.Parameters.AddWithValue("$now", now);
                    });
            }
        });
        return relays.Count;
    }

    private static AccessCardFloor Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetInt32(2),
        r.GetInt32(3) != 0,
        r.IsDBNull(4) ? null : DateTime.Parse(r.GetString(4), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
