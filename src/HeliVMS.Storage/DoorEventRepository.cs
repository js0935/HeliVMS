namespace HeliVMS.Storage;

/// <summary>門禁刷卡事件（M92，§14.7 #8）：direction 為 In（進）／Out（出）；granted 是否放行。</summary>
public sealed record DoorEvent(
    long Id,
    int DeviceId,
    int DoorId,
    string CardId,
    string Direction,
    bool Granted,
    string Reason,
    DateTime OccurredAtUtc,
    string Raw = "");

/// <summary>門禁事件查詢條件（M92）：全 null＝不過濾；occurred 區間左閉右開；limit≤0＝無上限。</summary>
public sealed record DoorEventQuery(
    int? DeviceId = null,
    int? DoorId = null,
    string? CardId = null,
    bool? Granted = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int Limit = 0);

/// <summary>門禁事件倉儲（M92，§14.7 #8，SqliteStore v30）：Insert／Query／CountByCard。</summary>
public sealed class DoorEventRepository
{
    private readonly SqliteStore _store;

    public DoorEventRepository(SqliteStore store) => _store = store;

    public long Insert(int deviceId, int doorId, string cardId, string direction, bool granted, string reason, DateTime occurredAtUtc)
        => Insert(deviceId, doorId, cardId, direction, granted, reason, occurredAtUtc, string.Empty);

    /// <summary>
    /// 同 <see cref="Insert(int,int,string,string,bool,string,DateTime)"/>，另存控制器原始回應字串
    /// （<c>door_events.raw</c>，§83）：刷卡記錄的欄位切法尚未經實機確認，原樣保留才能離線重解。
    /// </summary>
    public long Insert(
        int deviceId,
        int doorId,
        string cardId,
        string direction,
        bool granted,
        string reason,
        DateTime occurredAtUtc,
        string raw)
    {
        _store.Execute(
            """
            INSERT INTO door_events (device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, raw)
            VALUES ($d, $door, $card, $dir, $g, $r, $t, $raw);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$door", doorId);
                cmd.Parameters.AddWithValue("$card", cardId);
                cmd.Parameters.AddWithValue("$dir", direction);
                cmd.Parameters.AddWithValue("$g", granted ? 1 : 0);
                cmd.Parameters.AddWithValue("$r", reason);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(occurredAtUtc));
                cmd.Parameters.AddWithValue("$raw", raw ?? string.Empty);
            });
        return _store.Query<long>("SELECT last_insert_rowid();", r => r.Read() ? r.GetInt64(0) : 0);
    }

    public IReadOnlyList<DoorEvent> Query(DoorEventQuery q)
    {
        var where = new List<string>();
        if (q.DeviceId is not null) where.Add("device_id = $dev");
        if (q.DoorId is not null) where.Add("door_id = $door");
        if (q.CardId is not null) where.Add("card_id = $card");
        if (q.Granted is { } g) where.Add($"granted = {(g ? 1 : 0)}");
        if (q.FromUtc is not null) where.Add("occurred_at_utc >= $from");
        if (q.ToUtc is not null) where.Add("occurred_at_utc < $to");

        var sql = "SELECT id, device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, raw FROM door_events";
        if (where.Count > 0)
        {
            sql += " WHERE " + string.Join(" AND ", where);
        }

        sql += " ORDER BY occurred_at_utc DESC, id DESC";
        if (q.Limit > 0)
        {
            sql += " LIMIT $lim";
        }

        return _store.Query(sql, reader =>
        {
            var rows = new List<DoorEvent>();
            while (reader.Read())
            {
                rows.Add(new DoorEvent(
                    reader.GetInt64(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetInt32(5) != 0,
                    reader.GetString(6),
                    SqliteStore.FromIso(reader.GetString(7)),
                    reader.IsDBNull(8) ? string.Empty : reader.GetString(8)));
            }

            return rows;
        }, cmd =>
        {
            if (q.DeviceId is { } dev) cmd.Parameters.AddWithValue("$dev", dev);
            if (q.DoorId is { } door) cmd.Parameters.AddWithValue("$door", door);
            if (q.CardId is { } card) cmd.Parameters.AddWithValue("$card", card);
            if (q.FromUtc is { } f) cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(f));
            if (q.ToUtc is { } t) cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(t));
            if (q.Limit > 0) cmd.Parameters.AddWithValue("$lim", q.Limit);
        });
    }

    /// <summary>目前最大的事件 id（§187；沒有資料回 0）。即時推播連線時當起點，不重播歷史。</summary>
    public long MaxId() =>
        _store.Query("SELECT COALESCE(MAX(id), 0) FROM door_events;", static r => r.Read() ? r.GetInt64(0) : 0);

    /// <summary>
    /// 取 id 大於 <paramref name="afterId"/> 的事件（§187 即時推播用）：依 id 升序、最多 <paramref name="limit"/> 筆。
    /// </summary>
    public IReadOnlyList<DoorEvent> ListAfterId(long afterId, int limit = 100) =>
        _store.Query(
            """
            SELECT id, device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, raw
            FROM door_events
            WHERE id > $after
            ORDER BY id
            LIMIT $lim;
            """,
            static r =>
            {
                var rows = new List<DoorEvent>();
                while (r.Read())
                {
                    rows.Add(new DoorEvent(
                        r.GetInt64(0),
                        r.GetInt32(1),
                        r.GetInt32(2),
                        r.GetString(3),
                        r.GetString(4),
                        r.GetInt32(5) != 0,
                        r.GetString(6),
                        SqliteStore.FromIso(r.GetString(7)),
                        r.IsDBNull(8) ? string.Empty : r.GetString(8)));
                }

                return rows;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$after", afterId);
                cmd.Parameters.AddWithValue("$lim", Math.Clamp(limit, 1, 500));
            });

    /// <summary>
    /// 去重匯入（M92／§14.7 #8 門禁接口）：同設備＋同門＋同卡＋同方向＋同放行結果＋同原因，
    /// 且時間落在 <paramref name="keyWindow"/> 內視為重複（回傳既有 id，不新增）。回 (Id, Inserted)。
    /// 門禁控制器常對同一刷卡重送；不去重會讓出入統計與 FTS 檢索多報。
    /// </summary>
    public (long Id, bool Inserted) InsertDedupe(
        int deviceId,
        int doorId,
        string cardId,
        string direction,
        bool granted,
        string reason,
        DateTime occurredAtUtc,
        TimeSpan keyWindow)
        => InsertDedupe(deviceId, doorId, cardId, direction, granted, reason, occurredAtUtc, string.Empty, keyWindow);

    /// <summary>同 <see cref="InsertDedupe(int,int,string,string,bool,string,DateTime,TimeSpan)"/>，另存原始回應字串。</summary>
    public (long Id, bool Inserted) InsertDedupe(
        int deviceId,
        int doorId,
        string cardId,
        string direction,
        bool granted,
        string reason,
        DateTime occurredAtUtc,
        string raw,
        TimeSpan keyWindow)
    {
        // §175：改用 ISO 字串範圍比較（固定寬度格式可字典序比較），吃得到
        // idx_door_events_dedupe 索引；原本 ABS(julianday(...)) 每列都要算函式、只能整表掃。
        var lo = SqliteStore.Iso(occurredAtUtc - keyWindow);
        var hi = SqliteStore.Iso(occurredAtUtc + keyWindow);
        var existing = _store.Query<long?>(
            @"SELECT id FROM door_events
              WHERE device_id = $d AND door_id = $door AND card_id = $card AND direction = $dir
                AND granted = $g AND reason = $r
                AND occurred_at_utc >= $lo AND occurred_at_utc <= $hi
              ORDER BY id
              LIMIT 1;",
            static r => r.Read() ? r.GetInt64(0) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$door", doorId);
                cmd.Parameters.AddWithValue("$card", cardId);
                cmd.Parameters.AddWithValue("$dir", direction);
                cmd.Parameters.AddWithValue("$g", granted ? 1 : 0);
                cmd.Parameters.AddWithValue("$r", reason);
                cmd.Parameters.AddWithValue("$lo", lo);
                cmd.Parameters.AddWithValue("$hi", hi);
            });

        if (existing is not null)
        {
            return (existing.Value, false);
        }

        return (Insert(deviceId, doorId, cardId, direction, granted, reason, occurredAtUtc, raw), true);
    }

    public long CountByCard(string cardId, DateTime? fromUtc, DateTime? toUtc)
    {
        var where = "card_id = $card";
        if (fromUtc is not null) where += " AND occurred_at_utc >= $from";
        if (toUtc is not null) where += " AND occurred_at_utc < $to";
        var sql = $"SELECT count(*) FROM door_events WHERE {where}";
        return _store.Query(sql, r => r.Read() ? r.GetInt64(0) : 0, cmd =>
        {
            cmd.Parameters.AddWithValue("$card", cardId);
            if (fromUtc is { } f) cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(f));
            if (toUtc is { } t) cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(t));
        });
    }

    /// <summary>移除早於截止點的門禁刷卡事件（§156 保留策略）；回傳刪除筆數。</summary>
    public long DeleteOlderThan(DateTime cutoffUtc)
    {
        return _store.Query(
            """
            DELETE FROM door_events WHERE occurred_at_utc < $cut;
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$cut", SqliteStore.Iso(cutoffUtc)));
    }
}
