using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 備份快照差異比對（§270）：相同無差異、新增／修改／刪除的列、複合主鍵識別、
/// 非法 JSON 與版本錯誤、缺少的表視為空。
/// </summary>
public sealed class AccessConfigDiffTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessConfigBackupRepository _backup;
    private readonly AccessConfigBackupDiff _diff;

    public AccessConfigDiffTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-diff-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _backup = new AccessConfigBackupRepository(_store);
        _diff = new AccessConfigBackupDiff(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    [Fact]
    public void 相同備份沒有差異()
    {
        new AccessDeviceRepository(_store).Add("控制器", "192.168.1.50");
        var json = _backup.Export();

        var report = _diff.Compare(json, json, "a", "b");

        Assert.False(report.HasChanges);
        Assert.Empty(report.Tables);
        Assert.Equal(0, report.TotalAdded);
        Assert.Equal(0, report.TotalModified);
        Assert.Equal(0, report.TotalRemoved);
    }

    [Fact]
    public void 新增修改刪除的列會出現在差異報告()
    {
        var devices = new AccessDeviceRepository(_store);
        devices.Add("原名控制器", "192.168.1.50");
        devices.Add("將被刪的控制器", "192.168.1.51");
        var from = _backup.Export();

        _store.Execute("UPDATE access_devices SET name = '已改名控制器' WHERE id = 1;");
        _store.Execute("DELETE FROM access_devices WHERE id = 2;");
        devices.Add("新增控制器", "192.168.1.99");
        var to = _backup.Export();

        var report = _diff.Compare(from, to, "舊", "新");

        Assert.True(report.HasChanges);
        var table = Assert.Single(report.Tables);
        Assert.Equal("access_devices", table.Table);
        Assert.Equal(["id=3"], table.Added);
        Assert.Equal(["id=2"], table.Removed);
        var modified = Assert.Single(table.Modified);
        Assert.Equal("id=1", modified.Key);
        Assert.Equal(["name"], modified.ChangedColumns);
        Assert.Equal(1, report.TotalAdded);
        Assert.Equal(1, report.TotalModified);
        Assert.Equal(1, report.TotalRemoved);
        Assert.Equal("舊", report.From);
        Assert.Equal("新", report.To);

        // 反過來比對：新增與刪除互換、修改仍在。
        var reversed = _diff.Compare(to, from, "新", "舊");
        var reversedTable = Assert.Single(reversed.Tables);
        Assert.Equal(["id=2"], reversedTable.Added);
        Assert.Equal(["id=3"], reversedTable.Removed);
        Assert.Equal("id=1", Assert.Single(reversedTable.Modified).Key);
    }

    [Fact]
    public void 複合主鍵用主鍵欄位當識別()
    {
        const string from = """
            {"version":1,"tables":{"access_interlock_members":[
              {"group_id":1,"door_id":2},
              {"group_id":1,"door_id":5}
            ]}}
            """;
        const string to = """
            {"version":1,"tables":{"access_interlock_members":[
              {"group_id":1,"door_id":2},
              {"group_id":2,"door_id":2}
            ]}}
            """;

        var report = _diff.Compare(from, to, "a", "b");

        var table = Assert.Single(report.Tables);
        Assert.Equal("access_interlock_members", table.Table);
        Assert.Equal(["group_id=2,door_id=2"], table.Added);
        Assert.Equal(["group_id=1,door_id=5"], table.Removed);
        Assert.Empty(table.Modified);
    }

    [Fact]
    public void 非法JSON與版本錯誤與空白會丟FormatException()
    {
        var valid = _backup.Export();

        Assert.Throws<FormatException>(() => _diff.Compare("not json", valid, "a", "b"));
        Assert.Throws<FormatException>(() => _diff.Compare("", valid, "a", "b"));
        Assert.Throws<FormatException>(() => _diff.Compare("{\"version\":99,\"tables\":{}}", valid, "a", "b"));
        Assert.Throws<FormatException>(() => _diff.Compare("{\"version\":1}", valid, "a", "b"));
        Assert.Throws<FormatException>(() => _diff.Compare(valid, "[1,2]", "a", "b"));
    }

    [Fact]
    public void 沒有出現的表視為空所以整表列都算新增()
    {
        new AccessDeviceRepository(_store).Add("控制器", "192.168.1.50");
        var full = _backup.Export();

        var report = _diff.Compare("{\"version\":1,\"tables\":{}}", full, "空", "完整");

        var table = Assert.Single(report.Tables);
        Assert.Equal("access_devices", table.Table);
        Assert.Equal(["id=1"], table.Added);
        Assert.Empty(table.Removed);
        Assert.Empty(table.Modified);
    }
}
