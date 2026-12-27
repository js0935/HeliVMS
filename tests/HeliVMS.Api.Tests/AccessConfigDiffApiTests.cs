using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §270：快照差異瀏覽 API（比對兩份快照或目前設定）與自動備份失敗通知門檻設定。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessConfigDiffApiTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private static SqliteStore Store(ApiFactory factory)
    {
        var store = new SqliteStore(factory.DbPath);
        store.Initialize();
        return store;
    }

    private sealed record AutoRun(bool Ran, string? FileName, int SnapshotCount, string? LastRunUtc);

    private sealed record AutoStatus(
        bool Enabled,
        int IntervalHours,
        string DailyTime,
        int KeepCount,
        string? LastRunUtc,
        string LastFile,
        int Snapshots,
        int NotifyAfterFailures,
        int ConsecutiveFailures);

    private sealed record DiffRow(string Key, List<string> ChangedColumns);

    private sealed record DiffTable(string Table, List<string> Added, List<DiffRow> Modified, List<string> Removed);

    private sealed record DiffBody(
        string From,
        string To,
        int TotalAdded,
        int TotalModified,
        int TotalRemoved,
        bool HasChanges,
        List<DiffTable> Tables);

    private static async Task<string> TakeSnapshotAsync(HttpClient client)
    {
        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<AutoRun>();
        return body!.FileName!;
    }

    [Fact]
    public async Task 比對快照與目前設定會列出新增與修改的列()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            new AccessDeviceRepository(store).Add("原名控制器", "192.168.1.50");
        }

        var snapshot = await TakeSnapshotAsync(client);
        using (var store = Store(factory))
        {
            store.Execute("UPDATE access_devices SET name = '已改名控制器' WHERE id = 1;");
            new AccessDeviceRepository(store).Add("新增控制器", "192.168.1.99");
        }

        var report = await client.GetFromJsonAsync<DiffBody>(
            $"/api/access/config-backup/diff?from={snapshot}&to=current");

        Assert.NotNull(report);
        Assert.True(report!.HasChanges);
        Assert.Equal(snapshot, report.From);
        Assert.Equal("current", report.To);
        Assert.Equal(1, report.TotalAdded);
        Assert.Equal(1, report.TotalModified);
        Assert.Equal(0, report.TotalRemoved);
        var table = Assert.Single(report.Tables);
        Assert.Equal("access_devices", table.Table);
        Assert.Equal(["id=2"], table.Added);
        var modified = Assert.Single(table.Modified);
        Assert.Equal("id=1", modified.Key);
        Assert.Equal(["name"], modified.ChangedColumns);

        // 反過來（目前 → 快照）：新增與修改的角色對調。
        var reversed = await client.GetFromJsonAsync<DiffBody>(
            $"/api/access/config-backup/diff?from=current&to={snapshot}");
        var reversedTable = Assert.Single(reversed!.Tables);
        Assert.Equal(["id=2"], reversedTable.Removed);
        Assert.Equal("id=1", Assert.Single(reversedTable.Modified).Key);
    }

    [Fact]
    public async Task 同一份快照相比沒有差異()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
        }

        var snapshot = await TakeSnapshotAsync(client);

        var report = await client.GetFromJsonAsync<DiffBody>(
            $"/api/access/config-backup/diff?from={snapshot}&to={snapshot}");

        Assert.NotNull(report);
        Assert.False(report!.HasChanges);
        Assert.Empty(report.Tables);
        Assert.Equal(0, report.TotalAdded + report.TotalModified + report.TotalRemoved);
    }

    [Fact]
    public async Task 找不到快照或沒有快照時回404()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var missingFrom = await client.GetAsync("/api/access/config-backup/diff?from=nope.json&to=current");
        Assert.Equal(HttpStatusCode.NotFound, missingFrom.StatusCode);

        var missingTo = await client.GetAsync("/api/access/config-backup/diff?from=current&to=nope.json");
        Assert.Equal(HttpStatusCode.NotFound, missingTo.StatusCode);

        // 完全沒有快照：to 省略時退回目前設定，比對自己＝沒有差異。
        var noSnapshot = await client.GetFromJsonAsync<DiffBody>("/api/access/config-backup/diff");
        Assert.False(noSnapshot!.HasChanges);
        Assert.Equal("current", noSnapshot.From);
        Assert.Equal("current", noSnapshot.To);
    }

    [Fact]
    public async Task 自動備份狀態帶失敗通知門檻且不合法值回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var status = await client.GetFromJsonAsync<AutoStatus>("/api/access/config-backup/auto");
        Assert.Equal(3, status!.NotifyAfterFailures);
        Assert.Equal(0, status.ConsecutiveFailures);

        foreach (var bad in new object[] { new { notifyAfterFailures = 0 }, new { notifyAfterFailures = 11 } })
        {
            var response = await client.PutAsJsonAsync("/api/access/config-backup/auto", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var ok = await client.PutAsJsonAsync("/api/access/config-backup/auto", new { notifyAfterFailures = 5 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var updated = await ok.Content.ReadFromJsonAsync<AutoStatus>();
        Assert.Equal(5, updated!.NotifyAfterFailures);
    }
}
