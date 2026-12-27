using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 備份匯入衝突策略與自動快照（§268）：覆蓋／略過／僅新增、快照存讀列舉與保留上限、
/// 上傳大小上限。
/// </summary>
public sealed class AccessConfigConflictAndSnapshotTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;
    private readonly AccessConfigBackupRepository _backup;

    public AccessConfigConflictAndSnapshotTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-backup-mode-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-backup-snap-{Guid.NewGuid():N}");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _backup = new AccessConfigBackupRepository(_store);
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
    public void 略過策略保留既有列只插入不衝突的列()
    {
        var devices = new AccessDeviceRepository(_store);
        devices.Add("原控制器", "192.168.1.50");
        devices.Add("第二台控制器", "192.168.1.51");
        var json = _backup.Export();

        // 改掉既有列的名稱並刪掉第二台：略過策略下既有列保留（名稱維持改後的）、衝突列略過、被刪掉的列補回。
        _store.Execute("UPDATE access_devices SET name = '已改名控制器' WHERE id = 1;");
        _store.Execute("DELETE FROM access_devices WHERE id = 2;");

        var report = _backup.Import(json, dryRun: false, AccessConfigImportMode.Skip);

        Assert.True(report.Ok);
        Assert.Equal("skip", report.Mode);
        Assert.Equal(1, report.ImportedRows);
        Assert.Equal(1, report.SkippedRows);
        var rows = devices.List().OrderBy(d => d.Id).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal("已改名控制器", rows.Single(d => d.Id == 1).Name);
        Assert.Equal("第二台控制器", rows.Single(d => d.Id == 2).Name);
    }

    [Fact]
    public void 僅新增策略對已有資料的表整表略過對空表才寫入()
    {
        var devices = new AccessDeviceRepository(_store);
        devices.Add("原控制器", "192.168.1.50");
        devices.Add("第二台控制器", "192.168.1.51");
        var blocks = new AccessBlockCardRepository(_store);
        blocks.Add("00000001", "00000099", enabled: true);
        var json = _backup.Export();

        // 控制器表刪掉第二台（仍是「非空表」）；區段卡號表清空（空表）。
        _store.Execute("DELETE FROM access_devices WHERE id = 2;");
        _store.Execute("DELETE FROM access_block_cards;");

        var report = _backup.Import(json, dryRun: false, AccessConfigImportMode.AddOnly);

        Assert.True(report.Ok);
        Assert.Equal("addonly", report.Mode);
        Assert.Equal(1, report.ImportedRows);       // 空表：區段卡號 1 列寫入
        Assert.Equal(2, report.SkippedRows);        // 非空表：控制器 2 列整表略過（第二台不會被補回）
        Assert.Single(devices.List());
        Assert.Equal("原控制器", devices.List()[0].Name);
        Assert.Single(blocks.List());
    }

    [Fact]
    public void 覆蓋策略仍整批取代()
    {
        var devices = new AccessDeviceRepository(_store);
        devices.Add("原控制器", "192.168.1.50");
        var json = _backup.Export();
        _store.Execute("UPDATE access_devices SET name = '已改名控制器' WHERE id = 1;");
        devices.Add("本機新增控制器", "192.168.1.99");

        var report = _backup.Import(json, dryRun: false, AccessConfigImportMode.Overwrite);

        Assert.True(report.Ok);
        Assert.Equal("overwrite", report.Mode);
        Assert.Equal(0, report.SkippedRows);
        var device = Assert.Single(devices.List());
        Assert.Equal("原控制器", device.Name);
    }

    [Fact]
    public void 策略字串解析不分大小寫且不認識回false()
    {
        Assert.True(AccessConfigImportModes.TryParse(null, out var a));
        Assert.Equal(AccessConfigImportMode.Overwrite, a);
        Assert.True(AccessConfigImportModes.TryParse("SKIP", out var b));
        Assert.Equal(AccessConfigImportMode.Skip, b);
        Assert.True(AccessConfigImportModes.TryParse("AddOnly", out var c));
        Assert.Equal(AccessConfigImportMode.AddOnly, c);
        Assert.False(AccessConfigImportModes.TryParse("merge", out _));
        Assert.Equal("overwrite", AccessConfigImportModes.ToWire(AccessConfigImportMode.Overwrite));
        Assert.Equal("skip", AccessConfigImportModes.ToWire(AccessConfigImportMode.Skip));
        Assert.Equal("addonly", AccessConfigImportModes.ToWire(AccessConfigImportMode.AddOnly));
    }

    [Fact]
    public void 快照存放區可存檔列出讀回並拒絕不合法檔名()
    {
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        Assert.Null(store.Latest());
        Assert.Null(store.Read("nope.json"));
        Assert.Null(store.Read("../escape.json"));

        var first = store.Save("{\"version\":1,\"tables\":{}}");
        var second = store.Save("{\"version\":1,\"tables\":{\"access_devices\":[]}}");

        Assert.NotEqual(first, second);
        Assert.Equal(second, store.Latest());
        Assert.Equal(2, store.List().Count);
        Assert.Equal("{\"version\":1,\"tables\":{}}", store.Read(first));
        Assert.Contains("access_devices", store.Read(second));
        Assert.All(store.List(), s => Assert.True(s.SizeBytes > 0));
    }

    [Fact]
    public void 快照超過保留上限會刪最舊的()
    {
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        var names = new List<string>();
        for (var i = 0; i < AccessConfigSnapshotStore.MaxSnapshots + 3; i++)
        {
            names.Add(store.Save($"{{\"n\":{i}}}"));
        }

        var list = store.List();
        Assert.Equal(AccessConfigSnapshotStore.MaxSnapshots, list.Count);
        Assert.Null(store.Read(names[0]));
        Assert.NotNull(store.Read(names[^1]));
    }

    [Fact]
    public void 上傳大小超過上限會回報錯誤且不寫入()
    {
        var json = "{" + new string('x', AccessConfigBackupRepository.MaxJsonChars) + "}";

        var report = _backup.Import(json, dryRun: true);

        Assert.False(report.Ok);
        Assert.Contains("大小上限", report.Errors[0]);
    }
}
