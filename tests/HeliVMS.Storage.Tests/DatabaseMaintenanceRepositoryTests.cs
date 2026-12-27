using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 資料庫維護（<see cref="DatabaseMaintenanceRepository"/>，§247）。
///
/// <para>
/// 對應 Pongee <c>frmDatabase</c>：清除進出記錄（可指定保留自某時間起）、清除事件歷史、
/// 壓縮（VACUUM）、匯出／匯入進出記錄 CSV（有上限與乾跑）、匯入舊資料庫（有上限與乾跑）。
/// 全部是本機 DB 操作、不涉硬體。
/// </para>
/// </summary>
public sealed class DatabaseMaintenanceRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly DoorEventRepository _events;
    private readonly AuditLogRepository _audit;
    private readonly DatabaseMaintenanceRepository _db;

    public DatabaseMaintenanceRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-dbmaint-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new DoorEventRepository(_store);
        _audit = new AuditLogRepository(_store);
        _db = new DatabaseMaintenanceRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private static DateTime At(int day, int hour = 0)
        => new(2026, 1, day, hour, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 現況摘要回傳筆數與檔案大小()
    {
        _events.Insert(1, 1, "C1", "In", true, "ok", At(1));
        _audit.Record("tester", "x", AuditCategories.Config);

        var summary = _db.Summary();

        Assert.Equal(1, summary.DoorEvents);
        Assert.True(summary.AuditEntries >= 1);
        Assert.True(summary.DatabaseBytes > 0);
    }

    [Fact]
    public void 清除進出記錄可以全清或只清指定時間之前的()
    {
        _events.Insert(1, 1, "C1", "In", true, "ok", At(1));
        _events.Insert(1, 1, "C2", "In", true, "ok", At(5));
        _events.Insert(1, 1, "C3", "In", true, "ok", At(10));

        // 保留自 1 月 6 日起：只刪 1/1 與 1/5 兩筆。
        Assert.Equal(2, _db.ClearDoorEvents(At(6)));
        Assert.Equal(1, _db.Summary().DoorEvents);

        // 全部清除：剩下一筆也刪掉。
        Assert.Equal(1, _db.ClearDoorEvents());
        Assert.Equal(0, _db.Summary().DoorEvents);

        // 沒資料時回 0。
        Assert.Equal(0, _db.ClearDoorEvents());
    }

    [Fact]
    public void 清除事件歷史可以全清或只清指定時間之前的()
    {
        _audit.Record("tester", "old.action", AuditCategories.Config, occurredAtUtc: At(1));
        _audit.Record("tester", "new.action", AuditCategories.Config, occurredAtUtc: At(10));

        var deletedOld = _db.ClearAuditLog(At(5));
        Assert.Equal(1, deletedOld);
        var remaining = _store.Query(
            "SELECT COUNT(*) FROM audit_log WHERE action = 'new.action';",
            static r => r.Read() ? r.GetInt32(0) : 0);
        Assert.Equal(1, remaining);

        var deletedAll = _db.ClearAuditLog();
        Assert.True(deletedAll >= 1);
        Assert.Equal(0, _db.Summary().AuditEntries);
    }

    [Fact]
    public void 壓縮資料庫回傳前後大小且不會變大()
    {
        for (var i = 0; i < 50; i++)
        {
            _events.Insert(1, 1, $"C{i}", "In", true, "ok", At(1));
        }

        _db.ClearDoorEvents();
        var result = _db.Vacuum();

        Assert.True(result.BeforeBytes > 0);
        Assert.True(result.AfterBytes > 0);
        Assert.True(result.AfterBytes <= result.BeforeBytes);
    }

    [Fact]
    public void 匯出CSV含表頭與資料且會跳脫逗號與引號()
    {
        _events.Insert(1, 2, "C1", "In", true, "ok, with \"quotes\"", At(1));
        _events.Insert(1, 2, "C2", "Out", false, "denied", At(2));

        var csv = _db.ExportDoorEventsCsv();

        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw", lines[0]);
        Assert.Equal(3, lines.Count);
        Assert.Contains("1,2,C1,In,1,\"ok, with \"\"quotes\"\"\"", lines[1]);
        Assert.Contains("1,2,C2,Out,0,denied", lines[2]);

        // 上限生效。
        var limited = _db.ExportDoorEventsCsv(limit: 1);
        Assert.Equal(2, limited.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void 匯入CSV乾跑只預檢不寫入()
    {
        var csv = "device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw\n" +
                  "1,2,C10,In,1,ok,2026-01-01T00:00:00.0000000Z,raw1\n" +
                  "1,2,C11,Out,0,denied,2026-01-02T00:00:00.0000000Z,\n";

        var report = _db.ImportDoorEventsCsv(csv, dryRun: true);

        Assert.True(report.DryRun);
        Assert.Equal(2, report.Total);
        Assert.Equal(2, report.Valid);
        Assert.Equal(0, report.Invalid);
        Assert.Equal(0, report.Imported);
        Assert.Empty(report.Errors);
        // 乾跑：一筆都沒寫入。
        Assert.Equal(0, _db.Summary().DoorEvents);
    }

    [Fact]
    public void 匯入CSV實際寫入並略過重複與計數不合法列()
    {
        _events.Insert(1, 2, "C1", "In", true, "ok", At(1));

        var csv = "device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw\n" +
                  "1,2,C1,In,1,ok,2026-01-01T00:00:00.0000000Z,\n" +
                  "1,2,C2,In,1,ok,2026-01-02T00:00:00.0000000Z,\n" +
                  "1,2,C2,In,1,ok,2026-01-02T00:00:00.0000000Z,\n" +
                  "bad,2,C3,In,1,ok,2026-01-03T00:00:00.0000000Z,\n" +
                  "1,2,C4,Sideways,1,ok,2026-01-04T00:00:00.0000000Z,\n" +
                  "1,2,C5,In,maybe,ok,2026-01-05T00:00:00.0000000Z,\n" +
                  "1,2,C6,In,1,ok,not-a-date,\n";

        var report = _db.ImportDoorEventsCsv(csv, dryRun: false);

        Assert.False(report.DryRun);
        Assert.Equal(7, report.Total);
        Assert.Equal(1, report.Valid);       // C2 只有第一筆算有效
        Assert.Equal(2, report.Duplicates);  // 既有的 C1 與批次內重複的 C2
        Assert.Equal(4, report.Invalid);
        Assert.Equal(1, report.Imported);
        Assert.Equal(4, report.Errors.Count);
        Assert.Contains(report.Errors, e => e.Contains("device_id"));
        Assert.Contains(report.Errors, e => e.Contains("direction"));
        Assert.Contains(report.Errors, e => e.Contains("granted"));
        Assert.Contains(report.Errors, e => e.Contains("occurred_at_utc"));
        Assert.Equal(2, _db.Summary().DoorEvents);
    }

    [Fact]
    public void 匯入CSV超過列數上限整批拒絕()
    {
        var lines = new List<string> { "device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw" };
        for (var i = 0; i < DatabaseMaintenanceRepository.MaxImportRows + 1; i++)
        {
            lines.Add($"1,1,C{i},In,1,ok,2026-01-01T00:00:00.0000000Z,");
        }

        var report = _db.ImportDoorEventsCsv(string.Join("\n", lines), dryRun: false);

        Assert.Equal(0, report.Total);
        Assert.Equal(0, report.Imported);
        Assert.Contains(report.Errors, e => e.Contains("上限"));
        Assert.Equal(0, _db.Summary().DoorEvents);
    }

    [Fact]
    public void 匯入舊資料庫乾跑與實際匯入()
    {
        var legacyPath = Path.Combine(Path.GetTempPath(), $"helivms-legacy-{Guid.NewGuid():N}.db");
        try
        {
            using (var legacyStore = new SqliteStore(legacyPath))
            {
                legacyStore.Initialize();
                var legacyEvents = new DoorEventRepository(legacyStore);
                legacyEvents.Insert(1, 1, "L1", "In", true, "ok", At(1));
                legacyEvents.Insert(1, 1, "L2", "Out", false, "denied", At(2));
            }

            _events.Insert(1, 1, "L1", "In", true, "ok", At(1));

            var dry = _db.ImportLegacyDatabase(legacyPath, dryRun: true);
            Assert.True(dry.DryRun);
            Assert.Equal(2, dry.Total);
            Assert.Equal(1, dry.Valid);
            Assert.Equal(1, dry.Duplicates);
            Assert.Equal(0, dry.Imported);
            Assert.Equal(1, _db.Summary().DoorEvents);

            var real = _db.ImportLegacyDatabase(legacyPath, dryRun: false);
            Assert.Equal(1, real.Imported);
            Assert.Equal(2, _db.Summary().DoorEvents);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try { File.Delete(legacyPath + suffix); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public void 匯入CSV欄位數不足與卡號空白都算不合法()
    {
        var csv = "device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw\n" +
                  "1,2\n" +
                  "1,2,,In,1,ok,2026-01-01T00:00:00.0000000Z,\n";

        var report = _db.ImportDoorEventsCsv(csv, dryRun: true);

        Assert.Equal(2, report.Total);
        Assert.Equal(0, report.Valid);
        Assert.Equal(2, report.Invalid);
        Assert.Contains(report.Errors, e => e.Contains("欄位數不足"));
        Assert.Contains(report.Errors, e => e.Contains("card_id"));
    }

    [Fact]
    public void 匯入CSV會解析引號跳脫與引號內的換行()
    {
        var csv = "device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw\n" +
                  "1,2,\"C\"\"1\",In,1,\"ok, \"\"quoted\"\"\",2026-01-01T00:00:00.0000000Z,\"line1\nline2\"\n";

        var report = _db.ImportDoorEventsCsv(csv, dryRun: false);

        Assert.Equal(1, report.Total);
        Assert.Equal(1, report.Valid);
        Assert.Equal(0, report.Invalid);
        Assert.Equal(1, report.Imported);

        var saved = _store.Query(
            "SELECT card_id, reason, raw FROM door_events LIMIT 1;",
            static r => r.Read() ? (Card: r.GetString(0), Reason: r.GetString(1), Raw: r.GetString(2)) : default);
        Assert.Equal("C\"1", saved.Card);
        Assert.Equal("ok, \"quoted\"", saved.Reason);
        Assert.Equal("line1\nline2", saved.Raw);
    }

    [Fact]
    public void 匯出後再匯入全部視為重複()
    {
        _events.Insert(1, 2, "C\"Q\"", "In", true, "ok, quoted", At(1));
        _events.Insert(1, 2, "C2", "Out", false, "denied", At(2));
        var csv = _db.ExportDoorEventsCsv();

        var report = _db.ImportDoorEventsCsv(csv, dryRun: false);

        Assert.Equal(2, report.Total);
        Assert.Equal(0, report.Valid);
        Assert.Equal(0, report.Invalid);
        Assert.Equal(2, report.Duplicates);
        Assert.Equal(0, report.Imported);
        Assert.Equal(2, _db.Summary().DoorEvents);
    }

    [Fact]
    public void 匯入舊資料庫超過列數上限整批拒絕()
    {
        var legacyPath = Path.Combine(Path.GetTempPath(), $"helivms-legacy-big-{Guid.NewGuid():N}.db");
        try
        {
            using (var legacyStore = new SqliteStore(legacyPath))
            {
                legacyStore.Initialize();
                legacyStore.Execute(
                    """
                    WITH RECURSIVE cnt(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM cnt WHERE x < 10001)
                    INSERT INTO door_events (device_id, door_id, card_id, direction, granted, reason, occurred_at_utc, raw)
                    SELECT 1, 1, 'C' || x, 'In', 1, 'ok', '2026-01-01T00:00:00.000Z', '' FROM cnt;
                    """);
            }

            var report = _db.ImportLegacyDatabase(legacyPath, dryRun: true);

            Assert.Equal(0, report.Total);
            Assert.Equal(0, report.Imported);
            Assert.Contains(report.Errors, e => e.Contains("上限"));
            Assert.Equal(0, _db.Summary().DoorEvents);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try { File.Delete(legacyPath + suffix); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public void 匯入舊資料庫的錯誤情況會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _db.ImportLegacyDatabase("", dryRun: true));
        Assert.Throws<ArgumentException>(() => _db.ImportLegacyDatabase(Path.Combine(Path.GetTempPath(), $"no-such-{Guid.NewGuid():N}.db"), dryRun: true));
        Assert.Throws<ArgumentException>(() => _db.ImportLegacyDatabase(_dbPath, dryRun: true));

        // 沒有 door_events 表的 SQLite 檔。
        var emptyPath = Path.Combine(Path.GetTempPath(), $"helivms-empty-{Guid.NewGuid():N}.db");
        try
        {
            using (var empty = new SqliteStore(emptyPath))
            {
                empty.Execute("CREATE TABLE other (id INTEGER PRIMARY KEY);");
            }

            var ex = Assert.Throws<ArgumentException>(() => _db.ImportLegacyDatabase(emptyPath, dryRun: true));
            Assert.Contains("door_events", ex.Message);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try { File.Delete(emptyPath + suffix); } catch (IOException) { }
            }
        }
    }
}
