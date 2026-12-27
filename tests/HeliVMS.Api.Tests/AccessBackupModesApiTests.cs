using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §268：備份匯入衝突策略（覆蓋／略過／僅新增）、匯入前自動快照與回滾、上傳大小上限。
/// 每個測試用獨立 ApiFactory（獨立 DB 與獨立快照目錄）。
/// </summary>
public sealed class AccessBackupModesApiTests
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

    private sealed record ImportBody(
        bool DryRun,
        int Version,
        int TotalRows,
        int ImportedRows,
        bool Ok,
        List<string> Errors,
        string Mode,
        int SkippedRows,
        string? Snapshot);

    private sealed record SnapshotBody(string Name, string CreatedAtUtc, long SizeBytes);

    [Fact]
    public async Task 略過策略匯入會回報略過列並在匯入前自動快照且可回滾()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            var devices = new AccessDeviceRepository(store);
            devices.Add("原控制器", "192.168.1.50");
            devices.Add("第二台控制器", "192.168.1.51");
        }

        var json = await client.GetStringAsync("/api/access/config-backup");

        // 改成狀態 B：改名 + 刪掉第二台 + 多一台本機新增。
        using (var store = Store(factory))
        {
            store.Execute("UPDATE access_devices SET name = '已改名控制器' WHERE id = 1;");
            store.Execute("DELETE FROM access_devices WHERE id = 2;");
            new AccessDeviceRepository(store).Add("本機新增控制器", "192.168.1.99");
        }

        var import = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json, dryRun = false, mode = "skip" });
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var body = await import.Content.ReadFromJsonAsync<ImportBody>();
        Assert.True(body!.Ok);
        Assert.Equal("skip", body.Mode);
        Assert.Equal(1, body.ImportedRows);
        Assert.Equal(1, body.SkippedRows);
        Assert.NotNull(body.Snapshot);
        Assert.Equal(3, new AccessDeviceRepository(Store(factory)).List().Count);

        var snapshots = await client.GetFromJsonAsync<List<SnapshotBody>>("/api/access/config-backup/snapshots");
        Assert.Contains(snapshots!, s => s.Name == body.Snapshot && s.SizeBytes > 0);

        // 回滾到匯入前快照（狀態 B）：已改名 + 本機新增控制器都要回來，第二台不該存在。
        var rollback = await client.PostAsJsonAsync("/api/access/config-backup/rollback", new { name = body.Snapshot });
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);
        var rolled = await rollback.Content.ReadFromJsonAsync<ImportBody>();
        Assert.True(rolled!.Ok);
        using (var store = Store(factory))
        {
            var rows = new AccessDeviceRepository(store).List().OrderBy(d => d.Id).ToList();
            Assert.Equal(2, rows.Count);
            Assert.Equal("已改名控制器", rows.Single(d => d.Id == 1).Name);
            Assert.Equal("本機新增控制器", rows.Single(d => d.Id == 3).Name);
            var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.config.rollback" });
            Assert.Contains(audit, a => a.Detail!.Contains($"snapshot={body.Snapshot}"));
        }
    }

    [Fact]
    public async Task 僅新增策略與不合法策略()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            new AccessDeviceRepository(store).Add("原控制器", "192.168.1.50");
            new AccessBlockCardRepository(store).Add("00000001", "00000099", enabled: true);
        }

        var json = await client.GetStringAsync("/api/access/config-backup");
        using (var store = Store(factory))
        {
            store.Execute("DELETE FROM access_block_cards;");
        }

        var addOnly = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json, dryRun = false, mode = "addonly" });
        Assert.Equal(HttpStatusCode.OK, addOnly.StatusCode);
        var body = await addOnly.Content.ReadFromJsonAsync<ImportBody>();
        Assert.Equal("addonly", body!.Mode);
        Assert.Equal(1, body.ImportedRows);
        Assert.Equal(1, body.SkippedRows);

        var bad = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json, dryRun = true, mode = "merge" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("mode", await bad.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task 沒有快照時回滾回404且乾跑不產生快照()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var rollback = await client.PostAsJsonAsync("/api/access/config-backup/rollback", new { name = (string?)null });
        Assert.Equal(HttpStatusCode.NotFound, rollback.StatusCode);

        var dry = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json = "{\"version\":1,\"tables\":{}}", dryRun = true });
        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        var body = await dry.Content.ReadFromJsonAsync<ImportBody>();
        Assert.Null(body!.Snapshot);
        Assert.Empty((await client.GetFromJsonAsync<List<SnapshotBody>>("/api/access/config-backup/snapshots"))!);
    }

    [Fact]
    public async Task 上傳大小超過上限回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var oversized = "{" + new string('x', AccessConfigBackupRepository.MaxJsonChars) + "}";
        var response = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json = oversized, dryRun = true });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
