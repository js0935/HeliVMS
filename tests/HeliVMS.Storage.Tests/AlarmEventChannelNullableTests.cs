using HeliVMS.Shared;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 沒有頻道的事件（§155，schema v67）：門禁控制器／刷卡機心跳不屬於任何攝影機頻道，
/// <c>alarm_events.channel_id</c> 必須可空；舊庫（NOT NULL）要能原地遷移且不丟資料與處置紀錄。
/// </summary>
public sealed class AlarmEventChannelNullableTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;

    public AlarmEventChannelNullableTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-alarm-null-{Guid.NewGuid():N}.db");
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private int ColumnNotNull(SqliteStore store, string table, string column) =>
        store.Query(
            $"SELECT \"notnull\" FROM pragma_table_info('{table}') WHERE name = '{column}';",
            static r => r.Read() ? r.GetInt32(0) : -1);

    [Fact]
    public void 新庫可以寫入沒有頻道的事件並由各查詢路徑讀回頻道零()
    {
        using var store = new SqliteStore(_dbPath);
        store.Initialize();
        var repo = new AlarmEventRepository(store);

        var id = repo.Insert(null, EventTaxonomy.AccessDeviceOffline, T0, null, "kind=device;id=1;name=hbdevice");

        Assert.True(id > 0);
        Assert.Equal(0, ColumnNotNull(store, "alarm_events", "channel_id"));
        var row = Assert.Single(repo.ListByRange(null, T0.AddMinutes(-1), T0.AddMinutes(1)));
        Assert.Equal(0, row.ChannelId);
        Assert.Equal(EventTaxonomy.AccessDeviceOffline, row.EventType);
        Assert.Equal("kind=device;id=1;name=hbdevice", row.Detail);

        // 分診看板與全文檢索都要能處理 channel_id 為 NULL 的事件（不能因為空頻道丟例外或漏列）。
        var board = new AlarmTriageRepository(store).ListBoard(T0, 10);
        Assert.Contains(board, b => b.EventId == id && b.ChannelId == 0);
        var search = new EventSearchRepository(store);
        Assert.Contains(search.Search("hbdevice"), h => h.Id == id);
    }

    [Fact]
    public void 舊庫的alarm_events會遷移成可空且保留資料與處置與分診紀錄()
    {
        long eventId;
        using (var store = new SqliteStore(_dbPath))
        {
            store.Initialize();
            store.Execute("INSERT INTO channels (name, main_rtsp) VALUES ('cam-1', 'rtsp://127.0.0.1/1');");
            var channelId = store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt32(0) : 0);
            var repo = new AlarmEventRepository(store);
            eventId = repo.Insert(channelId, EventTaxonomy.Motion, T0, null, "既有事件");
            repo.SetDisposition(eventId, AlarmEventStatus.Acknowledged, "ops", "看過了", T0.AddSeconds(5));
            new AlarmTriageRepository(store).SetTriage(eventId, "high", null, "ops", T0.AddSeconds(5));
            DowngradeToV66(store);
        }

        using (var reopened = new SqliteStore(_dbPath))
        {
            reopened.Initialize();

            Assert.Equal(0, ColumnNotNull(reopened, "alarm_events", "channel_id"));
            var version = reopened.Query("PRAGMA user_version;", static r => r.Read() ? r.GetInt32(0) : -1);
            Assert.Equal(67, version);

            var repo = new AlarmEventRepository(reopened);
            var row = Assert.Single(repo.ListByRange(null, T0.AddMinutes(-1), T0.AddMinutes(1)));
            Assert.Equal(eventId, row.Id);
            Assert.Equal(1, row.ChannelId);
            Assert.Equal("既有事件", row.Detail);
            Assert.Equal(AlarmEventStatus.Acknowledged, row.Status);
            Assert.Equal(1, reopened.Query(
                "SELECT COUNT(*) FROM event_dispositions WHERE event_id = $id;",
                static r => r.Read() ? r.GetInt32(0) : 0,
                cmd => cmd.Parameters.AddWithValue("$id", eventId)));
            Assert.Equal(1, reopened.Query(
                "SELECT COUNT(*) FROM alarm_triage WHERE event_id = $id;",
                static r => r.Read() ? r.GetInt32(0) : 0,
                cmd => cmd.Parameters.AddWithValue("$id", eventId)));
            Assert.Equal(3, reopened.Query(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name LIKE 'alarm_events_fts_%';",
                static r => r.Read() ? r.GetInt32(0) : 0));

            // 遷移後就能寫入沒有頻道的事件。
            var id = repo.Insert(null, EventTaxonomy.AccessDoorOffline, T0.AddMinutes(1), null, "kind=door;id=2");
            Assert.True(id > eventId);

            // 再跑一次 Initialize 不會重複重建或丟資料。
            reopened.Initialize();
            Assert.Equal(2, repo.ListByRange(null, T0.AddMinutes(-1), T0.AddMinutes(2)).Count);
        }
    }

    /// <summary>把 alarm_events 還原成 v66 的形狀（channel_id NOT NULL、無 v67 遷移），模擬舊庫。</summary>
    private static void DowngradeToV66(SqliteStore store)
    {
        store.Execute("PRAGMA foreign_keys=OFF;");
        try
        {
            store.Execute(
                """
                DROP TRIGGER IF EXISTS alarm_events_fts_ai;
                DROP TRIGGER IF EXISTS alarm_events_fts_ad;
                DROP TRIGGER IF EXISTS alarm_events_fts_au;
                DROP INDEX IF EXISTS idx_alarm_events_unack;
                CREATE TABLE alarm_events_old (
                    id            INTEGER PRIMARY KEY AUTOINCREMENT,
                    channel_id    INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
                    event_type    TEXT    NOT NULL,
                    start_time    TEXT    NOT NULL,
                    end_time      TEXT,
                    snapshot_path TEXT,
                    detail        TEXT,
                    acknowledged  INTEGER NOT NULL DEFAULT 0,
                    snapshot_hash INTEGER
                );
                INSERT INTO alarm_events_old
                    (id, channel_id, event_type, start_time, end_time, snapshot_path, detail, acknowledged, snapshot_hash)
                SELECT id, channel_id, event_type, start_time, end_time, snapshot_path, detail, acknowledged, snapshot_hash
                FROM alarm_events;
                DROP TABLE alarm_events;
                ALTER TABLE alarm_events_old RENAME TO alarm_events;
                CREATE INDEX IF NOT EXISTS idx_event_time ON alarm_events(start_time);
                PRAGMA user_version = 66;
                """);
        }
        finally
        {
            store.Execute("PRAGMA foreign_keys=ON;");
        }
    }
}
