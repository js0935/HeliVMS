namespace HeliVMS.Storage;

/// <summary>門禁統計的一個時間桶（§101）：<c>Key</c> 為 <c>yyyy-MM-dd</c>（日）或 <c>yyyy-MM-ddTHH</c>（時）。</summary>
public sealed record AccessStatsBucket(string Key, int Total, int Granted, int Denied);

/// <summary>門禁統計的卡號排行（§101）。</summary>
public sealed record AccessStatsTopCard(string CardId, int Total, int Denied);

/// <summary>門禁統計結果（§101）：總筆數、放行／拒絕、時間桶與 top N 卡號。</summary>
public sealed record AccessStats(
    int Total,
    int Granted,
    int Denied,
    IReadOnlyList<AccessStatsBucket> Buckets,
    IReadOnlyList<AccessStatsTopCard> TopCards);

/// <summary>
/// 門禁事件統計倉儲（§101）：以 <c>door_events</c> 聚合（時間區間左閉右開）。
/// 純 SQL 聚合、不碰硬體，所以可以完全用種子資料測試。
/// </summary>
public sealed class AccessStatsRepository
{
    private readonly SqliteStore _store;

    public AccessStatsRepository(SqliteStore store) => _store = store;

    /// <summary>
    /// 統計 <paramref name="fromUtc"/>（含）到 <paramref name="toUtc"/>（不含）之間的刷卡事件。
    /// </summary>
    /// <param name="fromUtc">起始時刻（含）。</param>
    /// <param name="toUtc">結束時刻（不含）。</param>
    /// <param name="hourly">true＝依小時分桶（<c>yyyy-MM-ddTHH</c>）；false＝依日分桶（<c>yyyy-MM-dd</c>）。</param>
    /// <param name="top">回傳前幾名的卡號（0＝不回傳）。</param>
    public AccessStats Query(DateTime fromUtc, DateTime toUtc, bool hourly, int top)
    {
        if (fromUtc >= toUtc)
        {
            throw new ArgumentException("from 必須早於 to", nameof(toUtc));
        }

        if (top < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(top), top, "top 不可為負數。");
        }

        var bucketLength = hourly ? 13 : 10;
        var buckets = _store.Query(
            $"""
             SELECT substr(occurred_at_utc, 1, {bucketLength}) AS k,
                    count(*) AS total,
                    sum(CASE WHEN granted = 1 THEN 1 ELSE 0 END) AS granted
             FROM door_events
             WHERE occurred_at_utc >= $from AND occurred_at_utc < $to
             GROUP BY k ORDER BY k;
             """,
            static r =>
            {
                var rows = new List<AccessStatsBucket>();
                while (r.Read())
                {
                    var total = r.GetInt32(1);
                    var granted = r.IsDBNull(2) ? 0 : r.GetInt32(2);
                    rows.Add(new AccessStatsBucket(r.GetString(0), total, granted, total - granted));
                }

                return rows;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
            });

        var total = 0;
        var grantedTotal = 0;
        foreach (var b in buckets)
        {
            total += b.Total;
            grantedTotal += b.Granted;
        }

        var topCards = top == 0
            ? []
            : _store.Query(
                """
                SELECT card_id,
                       count(*) AS total,
                       sum(CASE WHEN granted = 0 THEN 1 ELSE 0 END) AS denied
                FROM door_events
                WHERE occurred_at_utc >= $from AND occurred_at_utc < $to
                GROUP BY card_id
                ORDER BY total DESC, card_id
                LIMIT $top;
                """,
                static r =>
                {
                    var rows = new List<AccessStatsTopCard>();
                    while (r.Read())
                    {
                        rows.Add(new AccessStatsTopCard(r.GetString(0), r.GetInt32(1), r.IsDBNull(2) ? 0 : r.GetInt32(2)));
                    }

                    return rows;
                },
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                    cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                    cmd.Parameters.AddWithValue("$top", top);
                });

        return new AccessStats(total, grantedTotal, total - grantedTotal, buckets, topCards);
    }
}
