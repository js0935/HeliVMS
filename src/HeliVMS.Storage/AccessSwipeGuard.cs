namespace HeliVMS.Storage;

/// <summary>某張卡在某道門的最後一次進出方向與時間（§174，<c>access_card_trails</c>）。</summary>
public sealed record AccessCardTrail(string CardNo, long DoorId, string LastDirection, DateTime LastSeenUtc);

/// <summary>
/// 刷卡狀態表倉儲（§174）：一進一出（<c>AccessAntiPassback</c>）與重複讀卡（<c>AccessRepeatCardGate</c>）
/// 共用的「上次刷卡」狀態。單門模式看同一道門的列；多門模式取該卡最近一筆。
/// </summary>
public sealed class AccessCardTrailRepository
{
    private readonly SqliteStore _store;

    public AccessCardTrailRepository(SqliteStore store) => _store = store;

    /// <summary>取某張卡在某道門的最後一筆（單門一進一出／重複讀卡用）。</summary>
    public AccessCardTrail? Get(string cardNo, long doorId) =>
        _store.Query(
            """
            SELECT card_no, door_id, last_direction, last_seen_utc
            FROM access_card_trails WHERE card_no = $c AND door_id = $d;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", cardNo);
                cmd.Parameters.AddWithValue("$d", doorId);
            });

    /// <summary>取某張卡跨門最近一筆（多門一進一出用）。</summary>
    public AccessCardTrail? GetLatest(string cardNo) =>
        _store.Query(
            """
            SELECT card_no, door_id, last_direction, last_seen_utc
            FROM access_card_trails WHERE card_no = $c
            ORDER BY last_seen_utc DESC, door_id LIMIT 1;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$c", cardNo));

    /// <summary>寫入／覆寫這張卡在這道門的最後方向與時刻。</summary>
    public void Upsert(string cardNo, long doorId, string direction, DateTime atUtc)
    {
        var normalized = AccessAntiPassback.NormalizeDirection(direction)
            ?? throw new ArgumentException("方向必須是 In 或 Out。", nameof(direction));
        _store.Execute(
            """
            INSERT INTO access_card_trails (card_no, door_id, last_direction, last_seen_utc)
            VALUES ($c, $d, $dir, $t)
            ON CONFLICT(card_no, door_id) DO UPDATE SET
                last_direction = excluded.last_direction,
                last_seen_utc = excluded.last_seen_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", cardNo);
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$dir", normalized);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(atUtc));
            });
    }

    private static AccessCardTrail Read(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetString(0), r.GetInt64(1), r.GetString(2), SqliteStore.FromIso(r.GetString(3)));
}

/// <summary>
/// 刷卡狀態守門（§174，純函式）：把「重複讀卡間隔」與「一進一出」兩道純函式合成一次判定，
/// 先判重複讀卡（同一張卡在間隔內重刷不算第二次），再判一進一出（同方向不能連續）。
/// </summary>
public static class AccessSwipeGuard
{
    /// <summary>
    /// 合併判定。<paramref name="direction"/> 不是 In／Out 時兩道規則都不擋（沿用各純函式行為）。
    /// </summary>
    public static AccessDecisionResult Evaluate(
        string? direction,
        bool antiPassbackEnabled,
        bool multiDoor,
        string? lastDirection,
        string? lastScope,
        string currentScope,
        int repeatCardSeconds,
        DateTime? lastSeenUtc,
        DateTime nowUtc)
    {
        var repeat = AccessRepeatCardGate.Evaluate(
            repeatCardSeconds > 0,
            TimeSpan.FromSeconds(repeatCardSeconds),
            lastSeenUtc,
            nowUtc);
        if (!repeat.Granted)
        {
            return repeat;
        }

        return AccessAntiPassback.Evaluate(
            antiPassbackEnabled,
            lastDirection,
            direction ?? string.Empty,
            lastScope,
            currentScope,
            multiDoor);
    }
}
