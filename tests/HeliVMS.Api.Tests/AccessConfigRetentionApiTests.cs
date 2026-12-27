using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §272：自動備份保留天數 API 設定，以及回滾預覽所用的差異端點（目前設定 → 快照）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessConfigRetentionApiTests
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

    private sealed record AutoStatus(
        bool Enabled,
        int IntervalHours,
        string DailyTime,
        int KeepCount,
        string? LastRunUtc,
        string LastFile,
        int Snapshots,
        int NotifyAfterFailures,
        int ConsecutiveFailures,
        int KeepDays);

    private sealed record AutoRun(bool Ran, string? FileName, int SnapshotCount, string? LastRunUtc);

    private sealed record DiffBody(string From, string To, int TotalAdded, int TotalModified, int TotalRemoved, bool HasChanges);

    [Fact]
    public async Task 自動備份設定可設保留天數且不合法值回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var initial = await client.GetFromJsonAsync<AutoStatus>("/api/access/config-backup/auto");
        Assert.Equal(0, initial!.KeepDays);

        foreach (var bad in new object[] { new { keepDays = -1 }, new { keepDays = 3651 } })
        {
            var response = await client.PutAsJsonAsync("/api/access/config-backup/auto", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var ok = await client.PutAsJsonAsync("/api/access/config-backup/auto", new { keepDays = 30 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(30, (await ok.Content.ReadFromJsonAsync<AutoStatus>())!.KeepDays);

        // 0＝不依天數清除，也要能存回去。
        var cleared = await client.PutAsJsonAsync("/api/access/config-backup/auto", new { keepDays = 0 });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal(0, (await cleared.Content.ReadFromJsonAsync<AutoStatus>())!.KeepDays);
    }

    [Fact]
    public async Task 回滾前預覽差異可取得目前設定與快照的差異()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            new AccessDeviceRepository(store).Add("原名控制器", "192.168.1.50");
        }

        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        var snapshot = (await run.Content.ReadFromJsonAsync<AutoRun>())!.FileName!;
        using (var store = Store(factory))
        {
            store.Execute("UPDATE access_devices SET name = '已改名控制器' WHERE id = 1;");
        }

        var preview = await client.GetFromJsonAsync<DiffBody>(
            $"/api/access/config-backup/diff?from=current&to={snapshot}");

        Assert.NotNull(preview);
        Assert.True(preview!.HasChanges);
        Assert.Equal("current", preview.From);
        Assert.Equal(snapshot, preview.To);
        Assert.Equal(1, preview.TotalModified);
        Assert.Equal(0, preview.TotalAdded);
        Assert.Equal(0, preview.TotalRemoved);
    }
}
