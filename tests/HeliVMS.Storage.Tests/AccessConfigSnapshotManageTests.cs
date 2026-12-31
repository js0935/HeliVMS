using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 快照管理（§273）：列出帶列數與大小、單份刪除與檔名白名單、列數計算、容量上限與總量。
/// </summary>
public sealed class AccessConfigSnapshotManageTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;

    public AccessConfigSnapshotManageTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-snap-manage-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-snap-manage-dir-{Guid.NewGuid():N}");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        if (Directory.Exists(_snapshotDir))
        {
            try { Directory.Delete(_snapshotDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void 列出快照會帶列數與大小且總量等於各份大小相加()
    {
        var devices = new AccessDeviceRepository(_store);
        devices.Add("控制器一", "192.168.1.50");
        var backup = new AccessConfigBackupRepository(_store);
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        var first = store.Save(backup.Export());
        devices.Add("控制器二", "192.168.1.51");
        var second = store.Save(backup.Export());

        var detailed = store.ListDetailed();

        Assert.Equal(2, detailed.Count);
        var newest = detailed.Single(s => s.Name == second);
        var oldest = detailed.Single(s => s.Name == first);
        Assert.Equal(2, newest.RowCount);
        Assert.Equal(1, oldest.RowCount);
        Assert.All(detailed, s => Assert.True(s.SizeBytes > 0));
        Assert.Equal(detailed.Sum(s => s.SizeBytes), store.TotalBytes());
        Assert.All(store.List(), s => Assert.Equal(0, s.RowCount));
    }

    [Fact]
    public void 刪除單份快照只刪指定那份且拒絕不合法檔名()
    {
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        var first = store.Save("{\"version\":1,\"tables\":{}}");
        var second = store.Save("{\"version\":1,\"tables\":{}}");

        Assert.True(store.Delete(first));
        Assert.Null(store.Read(first));
        Assert.NotNull(store.Read(second));
        Assert.Single(store.List());

        Assert.False(store.Delete("../escape.json"));
        Assert.False(store.Delete("access-config-snapshot-20260101-000000-000.json"));
        Assert.False(store.Delete(""));
        Assert.False(store.Delete(null));
        Assert.Single(store.List());
    }

    [Fact]
    public void 列數計算加總各表且壞JSON與空值回零()
    {
        Assert.Equal(3, AccessConfigSnapshotStore.CountRows(
            "{\"version\":1,\"tables\":{\"access_devices\":[{\"id\":1},{\"id\":2}],\"access_doors\":[{\"id\":1}]}}"));
        Assert.Equal(0, AccessConfigSnapshotStore.CountRows("not json"));
        Assert.Equal(0, AccessConfigSnapshotStore.CountRows(""));
        Assert.Equal(0, AccessConfigSnapshotStore.CountRows(null));
        Assert.Equal(0, AccessConfigSnapshotStore.CountRows("{\"version\":1}"));
    }

    [Fact]
    public void 容量上限為六十四MiB且總量可以比較是否超限()
    {
        Assert.Equal(64L * 1024 * 1024, AccessConfigSnapshotStore.MaxTotalBytes);

        var store = new AccessConfigSnapshotStore(_snapshotDir);
        store.Save("{\"version\":1,\"tables\":{}}");
        var total = store.TotalBytes();
        Assert.True(total > 0);
        Assert.False(total > AccessConfigSnapshotStore.MaxTotalBytes);
    }

    [Fact]
    public void 空白目錄被擋下並回傳指定目錄且壞檔列數為零()
    {
        Assert.Throws<ArgumentException>(() => new AccessConfigSnapshotStore(" "));
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        Assert.Equal(_snapshotDir, store.Directory);

        store.Save("not json");
        var info = Assert.Single(store.ListDetailed());
        Assert.Equal(0, info.RowCount);
    }

    [Fact]
    public void 列數計算略過非陣列表項並拒絕非物件根節點()
    {
        Assert.Equal(0, AccessConfigSnapshotStore.CountRows("[]"));
        Assert.Equal(0, AccessConfigSnapshotStore.CountRows("{\"tables\":[]}"));
        Assert.Equal(2, AccessConfigSnapshotStore.CountRows("{\"tables\":{\"a\":1,\"b\":[1,2]}}"));
    }

}
