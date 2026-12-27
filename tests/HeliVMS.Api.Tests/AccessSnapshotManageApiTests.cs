using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.Extensions.DependencyInjection;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §273：快照管理 API——清單帶列數、用量與上限、單份刪除（admin 限定、稽核）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessSnapshotManageApiTests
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

    private sealed record SnapshotBody(string Name, string CreatedAtUtc, long SizeBytes, int RowCount);

    private sealed record UsageBody(int Count, long TotalBytes, long MaxTotalBytes, bool OverLimit);

    private sealed record AutoRun(bool Ran, string? FileName, int SnapshotCount, string? LastRunUtc);

    private static async Task<string> TakeSnapshotAsync(HttpClient client)
    {
        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        return (await run.Content.ReadFromJsonAsync<AutoRun>())!.FileName!;
    }

    [Fact]
    public async Task 快照清單帶列數且用量端點回總量與上限()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
        }

        var snapshot = await TakeSnapshotAsync(client);

        var list = await client.GetFromJsonAsync<List<SnapshotBody>>("/api/access/config-backup/snapshots");
        var row = Assert.Single(list!);
        Assert.Equal(snapshot, row.Name);
        Assert.Equal(1, row.RowCount);
        Assert.True(row.SizeBytes > 0);

        var usage = await client.GetFromJsonAsync<UsageBody>("/api/access/config-backup/snapshots/usage");
        Assert.Equal(1, usage!.Count);
        Assert.Equal(row.SizeBytes, usage.TotalBytes);
        Assert.Equal(AccessConfigSnapshotStore.MaxTotalBytes, usage.MaxTotalBytes);
        Assert.False(usage.OverLimit);
    }

    [Fact]
    public async Task 刪除快照成功會寫稽核且清單少一份()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var first = await TakeSnapshotAsync(client);
        var second = await TakeSnapshotAsync(client);

        var response = await client.DeleteAsync($"/api/access/config-backup/snapshots/{first}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await client.GetFromJsonAsync<List<SnapshotBody>>("/api/access/config-backup/snapshots");
        var remaining = Assert.Single(list!);
        Assert.Equal(second, remaining.Name);

        using var store = Store(factory);
        var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.config.snapshot_delete" });
        var entry = Assert.Single(audit);
        Assert.Contains($"snapshot={first}", entry.Detail);
        Assert.Contains("size=", entry.Detail);
    }

    [Fact]
    public async Task 刪除不存在的快照或不合法檔名回404()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var missing = await client.DeleteAsync("/api/access/config-backup/snapshots/access-config-snapshot-20260101-000000-000.json");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var bad = await client.DeleteAsync("/api/access/config-backup/snapshots/nope.json");
        Assert.Equal(HttpStatusCode.NotFound, bad.StatusCode);
    }

    [Fact]
    public async Task 唯讀角色不能刪除快照回403()
    {
        using var factory = new ApiFactory();
        using var admin = Client(factory);
        var snapshot = await TakeSnapshotAsync(admin);

        Assert.False(WebRbac.Allows(WebRbac.ViewerRole, "DELETE", $"/api/access/config-backup/snapshots/{snapshot}"));

        var viewerToken = factory.Services.GetRequiredService<AccountSessionStore>()
            .Create("snap-viewer", WebRbac.ViewerRole, displayName: null);
        using var viewer = factory.CreateClient();
        viewer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", viewerToken);
        var denied = await viewer.DeleteAsync($"/api/access/config-backup/snapshots/{snapshot}");

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var list = await admin.GetFromJsonAsync<List<SnapshotBody>>("/api/access/config-backup/snapshots");
        Assert.Single(list!);
    }
}
