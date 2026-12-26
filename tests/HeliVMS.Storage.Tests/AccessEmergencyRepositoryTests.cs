using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 緊急全開（§167）：範圍解析與門清單純函式（all／group、停用門排除、去重、IO 規則參數）、
/// 倉儲（同範圍作用中不重複建立、指定 id 或全部解除、最近清單）。
/// </summary>
public sealed class AccessEmergencyRepositoryTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessEmergencyRepository _releases;

    public AccessEmergencyRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-emergency-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _releases = new AccessEmergencyRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void 範圍字串與IO規則參數解析()
    {
        Assert.Equal("all", AccessEmergencyPolicy.NormalizeScope("ALL"));
        Assert.Equal("group", AccessEmergencyPolicy.NormalizeScope(" group "));
        Assert.Null(AccessEmergencyPolicy.NormalizeScope("doors"));
        Assert.Null(AccessEmergencyPolicy.NormalizeScope(null));

        Assert.Equal(("all", (long?)null), AccessEmergencyPolicy.ParseParam(null));
        Assert.Equal(("all", (long?)null), AccessEmergencyPolicy.ParseParam("  "));
        Assert.Equal(("all", (long?)null), AccessEmergencyPolicy.ParseParam("all"));
        Assert.Equal(("group", (long?)5), AccessEmergencyPolicy.ParseParam("group:5"));
        Assert.Equal(("group", (long?)12), AccessEmergencyPolicy.ParseParam("GROUP:12"));
        Assert.Null(AccessEmergencyPolicy.ParseParam("group:"));
        Assert.Null(AccessEmergencyPolicy.ParseParam("group:0"));
        Assert.Null(AccessEmergencyPolicy.ParseParam("group:x"));
        Assert.Null(AccessEmergencyPolicy.ParseParam("other"));
    }

    [Fact]
    public void 全開解析全部啟用門而群組只取群組內且啟用的門()
    {
        long[] enabled = [1, 2, 3, 2];
        long[] group = [3, 2, 9, 3];

        Assert.Equal([1, 2, 3], AccessEmergencyPolicy.ResolveDoorIds("all", null, enabled, group));
        Assert.Equal([3, 2], AccessEmergencyPolicy.ResolveDoorIds("group", 7, enabled, group));
        Assert.Empty(AccessEmergencyPolicy.ResolveDoorIds("group", null, enabled, group));
        Assert.Empty(AccessEmergencyPolicy.ResolveDoorIds("unknown", null, enabled, group));
    }

    [Fact]
    public void 同範圍作用中不重複建立而解除後可再觸發()
    {
        var (first, createdFirst) = _releases.Trigger("all", null, "api", "d1", T0);
        Assert.True(createdFirst);
        Assert.True(first > 0);

        // 同範圍（all）已有作用中 → 回既有 id。
        var (again, createdAgain) = _releases.Trigger("all", null, "api", null, T0.AddMinutes(1));
        Assert.False(createdAgain);
        Assert.Equal(first, again);

        // 不同範圍（group:5）各自獨立。
        var (groupRelease, createdGroup) = _releases.Trigger("group", 5, "io", null, T0.AddMinutes(2));
        Assert.True(createdGroup);
        Assert.NotEqual(first, groupRelease);
        Assert.Equal(2, _releases.ListActive().Count);

        // 只解除 group:5，all 仍作用中。
        Assert.Equal(1, _releases.ReleaseActive(groupRelease, T0.AddMinutes(3)));
        var active = Assert.Single(_releases.ListActive());
        Assert.Equal(first, active.Id);
        Assert.Equal("all", active.Scope);
        Assert.Null(active.GroupId);
        var released = _releases.Get(groupRelease)!;
        Assert.False(released.Active);
        Assert.Equal(T0.AddMinutes(3), released.ReleasedUtc);

        // 解除全部（不給 id）。
        Assert.Equal(1, _releases.ReleaseActive(null, T0.AddMinutes(4)));
        Assert.Empty(_releases.ListActive());
        Assert.Equal(0, _releases.ReleaseActive(null, T0.AddMinutes(5)));

        // 解除後可再觸發同範圍（新紀錄）。
        var (retrigger, createdRetrigger) = _releases.Trigger("all", null, "api", null, T0.AddMinutes(6));
        Assert.True(createdRetrigger);
        Assert.NotEqual(first, retrigger);

        Assert.Equal(3, _releases.ListRecent(10).Count);
        Assert.Equal("all", _releases.ListRecent(1).Single().Scope);
    }
}
