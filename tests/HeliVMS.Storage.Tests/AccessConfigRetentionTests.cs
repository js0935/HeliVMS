using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 自動備份快照保留天數（§272）：到期清除、0＝不依天數清除、存檔時順手清過期、設定夾回邊界。
/// </summary>
public sealed class AccessConfigRetentionTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;

    public AccessConfigRetentionTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-retention-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-retention-snap-{Guid.NewGuid():N}");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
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

    private void Age(string fileName, DateTime createdAtUtc)
        => File.SetLastWriteTimeUtc(Path.Combine(_snapshotDir, fileName), createdAtUtc);

    [Fact]
    public void 保留天數到期會刪除舊快照()
    {
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        var old = store.Save("{\"n\":0}", 20, 0, Now.AddDays(-10));
        var fresh = store.Save("{\"n\":1}", 20, 0, Now);
        Age(old, Now.AddDays(-10));
        Age(fresh, Now);

        var deleted = store.PruneExpired(7, Now);

        Assert.Equal(1, deleted);
        Assert.Null(store.Read(old));
        Assert.NotNull(store.Read(fresh));
        Assert.Single(store.List());
    }

    [Fact]
    public void 保留天數為零不刪任何快照()
    {
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        var old = store.Save("{\"n\":0}", 20, 0, Now.AddDays(-100));
        var fresh = store.Save("{\"n\":1}", 20, 0, Now);
        Age(old, Now.AddDays(-100));
        Age(fresh, Now);

        var deleted = store.PruneExpired(0, Now);

        Assert.Equal(0, deleted);
        Assert.NotNull(store.Read(old));
        Assert.NotNull(store.Read(fresh));
        Assert.Equal(2, store.List().Count);
    }

    [Fact]
    public void 存檔時帶保留天數會順手清掉過期快照()
    {
        var store = new AccessConfigSnapshotStore(_snapshotDir);
        var old = store.Save("{\"n\":0}", 20, 0, Now.AddDays(-10));
        Age(old, Now.AddDays(-10));

        var fresh = store.Save("{\"n\":1}", 20, 7, Now);

        Assert.Null(store.Read(old));
        Assert.NotNull(store.Read(fresh));
        Assert.Single(store.List());
    }

    [Fact]
    public void 保留天數設定解析夾回邊界且範圍為零到三千六百五十()
    {
        Assert.True(AccessConfigAutoBackupPolicy.IsValidKeepDays(0));
        Assert.True(AccessConfigAutoBackupPolicy.IsValidKeepDays(3650));
        Assert.False(AccessConfigAutoBackupPolicy.IsValidKeepDays(-1));
        Assert.False(AccessConfigAutoBackupPolicy.IsValidKeepDays(3651));

        Assert.Equal(0, AccessConfigAutoBackupPolicy.ReadSettings(_settings).KeepDays);
        _settings.Set(AccessConfigAutoBackupPolicy.KeepDaysSettingKey, "9999");
        Assert.Equal(3650, AccessConfigAutoBackupPolicy.ReadSettings(_settings).KeepDays);
        _settings.Set(AccessConfigAutoBackupPolicy.KeepDaysSettingKey, "-5");
        Assert.Equal(0, AccessConfigAutoBackupPolicy.ReadSettings(_settings).KeepDays);
        _settings.Set(AccessConfigAutoBackupPolicy.KeepDaysSettingKey, "30");
        Assert.Equal(30, AccessConfigAutoBackupPolicy.ReadSettings(_settings).KeepDays);
    }
}
