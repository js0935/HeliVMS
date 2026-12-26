namespace HeliVMS.Storage.Tests;

/// <summary>
/// §145 SQLite 查詢計畫棘輪：熱門查詢（門禁事件／POS／警報／稽核日誌）必須走索引，
/// 不能再退化成全表掃描（<c>SCAN &lt;表&gt;</c>）。用 <c>EXPLAIN QUERY PLAN</c> 實際問 SQLite，
/// 所以換寫法、換索引或改 schema 都會被這條盯到。
/// </summary>
public sealed class QueryPlanTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public QueryPlanTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-plan-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>熱門查詢（SQL 取自各倉儲，欄位順序與條件都和正式查詢一致）。</summary>
    public static IEnumerable<object[]> HotQueries()
    {
        yield return
        [
            "door_events_by_time",
            "SELECT id, device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, raw FROM door_events WHERE occurred_at_utc >= $from AND occurred_at_utc < $to ORDER BY occurred_at_utc DESC, id DESC LIMIT $lim",
        ];
        yield return
        [
            "door_events_stats_day",
            "SELECT substr(occurred_at_utc, 1, 10) AS k, count(*) AS total FROM door_events WHERE occurred_at_utc >= $from AND occurred_at_utc < $to GROUP BY k ORDER BY k",
        ];
        yield return
        [
            "pos_events_by_time",
            "SELECT id, device_id, register_id, transaction_no, amount_cents, occurred_at_utc FROM pos_events WHERE occurred_at_utc >= $from AND occurred_at_utc < $to ORDER BY occurred_at_utc DESC, id DESC LIMIT $lim",
        ];
        yield return
        [
            "pos_events_by_register",
            "SELECT id FROM pos_events WHERE register_id = $r AND occurred_at_utc >= $from AND occurred_at_utc < $to ORDER BY occurred_at_utc DESC LIMIT $lim",
        ];
        yield return
        [
            "alarm_events_unack_count",
            "SELECT COUNT(1) FROM alarm_events WHERE acknowledged = 0",
        ];
        yield return
        [
            "audit_log_by_category",
            "SELECT id, occurred_at, actor, action, category, target_type, target_id, detail FROM audit_log WHERE category = $category AND occurred_at >= $from ORDER BY occurred_at DESC, id DESC LIMIT $lim",
        ];
        yield return
        [
            "audit_log_count",
            "SELECT COUNT(*) FROM audit_log WHERE category = $category",
        ];
        yield return
        [
            "audit_log_by_target",
            "SELECT id FROM audit_log WHERE target_id = $ti ORDER BY occurred_at DESC",
        ];
    }

    [Theory]
    [MemberData(nameof(HotQueries))]
    public void 熱門查詢走索引而不是全表掃描(string name, string sql)
    {
        _ = name;
        var plan = _store.Query("EXPLAIN QUERY PLAN " + sql, static r =>
        {
            var lines = new List<string>();
            while (r.Read())
            {
                lines.Add(r.GetString(3));
            }

            return lines;
        });

        Assert.NotEmpty(plan);

        // 明確比對「整張表掃描」的前綴：SQLite 的計畫行是 "SCAN <表>" 或 "SCAN <表> USING ..."。
        var fullScans = plan.Where(line =>
            line.StartsWith("SCAN door_events", StringComparison.Ordinal)
            || line.StartsWith("SCAN pos_events", StringComparison.Ordinal)
            || line.StartsWith("SCAN alarm_events", StringComparison.Ordinal)
            || line.StartsWith("SCAN audit_log", StringComparison.Ordinal)).ToList();

        Assert.True(
            fullScans.Count == 0,
            $"{name} 退化成全表掃描：{string.Join(" / ", fullScans)}");
    }

    [Fact]
    public void 查詢用的索引都存在()
    {
        var indexes = _store.Query(
            "SELECT name FROM sqlite_master WHERE type = 'index';",
            static r =>
            {
                var names = new List<string>();
                while (r.Read())
                {
                    names.Add(r.GetString(0));
                }

                return names;
            });

        foreach (var expected in new[]
                 {
                     "idx_door_events_time",
                     "idx_pos_events_time",
                     "idx_pos_events_register_time",
                     "idx_alarm_events_unack",
                     "idx_audit_log_category_time",
                     "idx_audit_log_target_time",
                 })
        {
            Assert.Contains(expected, indexes);
        }
    }
}
