using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §269：門禁設定自動備份排程 API（狀態、設定、立即執行）。
/// 每個測試用獨立 ApiFactory（獨立 DB 與獨立快照目錄）。
/// </summary>
public sealed class AccessAutoBackupApiTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private sealed record AutoStatus(
        bool Enabled,
        int IntervalHours,
        string DailyTime,
        int KeepCount,
        string? LastRunUtc,
        string LastFile,
        int Snapshots);

    private sealed record AutoRun(bool Ran, string? FileName, int SnapshotCount, string? LastRunUtc);

    [Fact]
    public async Task 預設狀態為停用且快照數為零()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var status = await client.GetFromJsonAsync<AutoStatus>("/api/access/config-backup/auto");

        Assert.NotNull(status);
        Assert.False(status!.Enabled);
        Assert.Equal(24, status.IntervalHours);
        Assert.Equal(string.Empty, status.DailyTime);
        Assert.Equal(20, status.KeepCount);
        Assert.Null(status.LastRunUtc);
        Assert.Equal(string.Empty, status.LastFile);
        Assert.Equal(0, status.Snapshots);
    }

    [Fact]
    public async Task 儲存設定後回讀並正規化每日時間且不合法值回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var put = await client.PutAsJsonAsync("/api/access/config-backup/auto", new
        {
            enabled = true,
            intervalHours = 12,
            dailyTime = "3:5",
            keepCount = 5,
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<AutoStatus>();
        Assert.True(saved!.Enabled);
        Assert.Equal(12, saved.IntervalHours);
        Assert.Equal("03:05", saved.DailyTime);
        Assert.Equal(5, saved.KeepCount);

        var read = await client.GetFromJsonAsync<AutoStatus>("/api/access/config-backup/auto");
        Assert.Equal("03:05", read!.DailyTime);

        // 只改一欄，其餘保留。
        var patch = await client.PutAsJsonAsync("/api/access/config-backup/auto", new { keepCount = 8 });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var afterPatch = await patch.Content.ReadFromJsonAsync<AutoStatus>();
        Assert.True(afterPatch!.Enabled);
        Assert.Equal(12, afterPatch.IntervalHours);
        Assert.Equal("03:05", afterPatch.DailyTime);
        Assert.Equal(8, afterPatch.KeepCount);

        foreach (var bad in new object[]
                 {
                     new { intervalHours = 0 },
                     new { intervalHours = 169 },
                     new { dailyTime = "25:00" },
                     new { dailyTime = "noon" },
                     new { keepCount = 0 },
                     new { keepCount = 101 },
                 })
        {
            var response = await client.PutAsJsonAsync("/api/access/config-backup/auto", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // 每日時間留空＝清掉（改看間隔）。
        var cleared = await client.PutAsJsonAsync("/api/access/config-backup/auto", new { dailyTime = "" });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Equal(string.Empty, (await cleared.Content.ReadFromJsonAsync<AutoStatus>())!.DailyTime);
    }

    [Fact]
    public async Task 立即執行會產生快照並更新狀態與列入快照清單()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<AutoRun>();
        Assert.True(body!.Ran);
        Assert.NotNull(body.FileName);
        Assert.Equal(1, body.SnapshotCount);
        Assert.NotNull(body.LastRunUtc);

        var status = await client.GetFromJsonAsync<AutoStatus>("/api/access/config-backup/auto");
        Assert.Equal(1, status!.Snapshots);
        Assert.Equal(body.FileName, status.LastFile);
        Assert.Equal(body.LastRunUtc, status.LastRunUtc);

        var snapshots = await client.GetStringAsync("/api/access/config-backup/snapshots");
        Assert.Contains(body.FileName!, snapshots);
    }

    [Fact]
    public async Task 停用時立即執行仍可手動備份()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<AutoRun>();
        Assert.True(body!.Ran);
        Assert.Equal(1, body.SnapshotCount);

        var status = await client.GetFromJsonAsync<AutoStatus>("/api/access/config-backup/auto");
        Assert.False(status!.Enabled);
    }
}
