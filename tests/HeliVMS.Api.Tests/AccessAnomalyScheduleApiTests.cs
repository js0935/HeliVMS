using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §278：異常偵測排程 API（狀態、設定、立即執行）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessAnomalyScheduleApiTests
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

    private sealed record Status(bool Enabled, int IntervalHours, int Days, int NotifyThreshold, string? LastRunUtc, int LastCount);

    private sealed record RunBody(bool Ran, int Findings, int NotifiedKinds, string? LastRunUtc);

    [Fact]
    public async Task 預設狀態為停用且各欄位為預設值()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var status = await client.GetFromJsonAsync<Status>("/api/access/anomalies/schedule");

        Assert.NotNull(status);
        Assert.False(status!.Enabled);
        Assert.Equal(24, status.IntervalHours);
        Assert.Equal(7, status.Days);
        Assert.Equal(1, status.NotifyThreshold);
        Assert.Null(status.LastRunUtc);
        Assert.Equal(0, status.LastCount);
    }

    [Fact]
    public async Task 儲存設定後回讀且不合法值回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var put = await client.PutAsJsonAsync("/api/access/anomalies/schedule", new
        {
            enabled = true,
            intervalHours = 12,
            days = 14,
            notifyThreshold = 5,
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<Status>();
        Assert.True(saved!.Enabled);
        Assert.Equal(12, saved.IntervalHours);
        Assert.Equal(14, saved.Days);
        Assert.Equal(5, saved.NotifyThreshold);

        var read = await client.GetFromJsonAsync<Status>("/api/access/anomalies/schedule");
        Assert.Equal(14, read!.Days);

        foreach (var bad in new object[]
                 {
                     new { intervalHours = 0 },
                     new { intervalHours = 169 },
                     new { days = 0 },
                     new { days = 32 },
                     new { notifyThreshold = 0 },
                     new { notifyThreshold = 101 },
                 })
        {
            var response = await client.PutAsJsonAsync("/api/access/anomalies/schedule", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // 只改一欄，其餘保留。
        var patch = await client.PutAsJsonAsync("/api/access/anomalies/schedule", new { notifyThreshold = 2 });
        var afterPatch = await patch.Content.ReadFromJsonAsync<Status>();
        Assert.True(afterPatch!.Enabled);
        Assert.Equal(12, afterPatch.IntervalHours);
        Assert.Equal(14, afterPatch.Days);
        Assert.Equal(2, afterPatch.NotifyThreshold);
    }

    [Fact]
    public async Task 立即執行回結果並寫稽核與更新狀態()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            var events = new DoorEventRepository(store);
            var now = DateTime.UtcNow;
            for (var i = 0; i < 3; i++)
            {
                events.Insert(1, 1, "001", "In", granted: false, "unknown-card", now.AddMinutes(-i - 1));
            }
        }

        var run = await client.PostAsync("/api/access/anomalies/schedule/run", null);

        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<RunBody>();
        Assert.True(body!.Ran);
        Assert.True(body.Findings >= 1);
        Assert.Equal(1, body.NotifiedKinds);
        Assert.NotNull(body.LastRunUtc);

        var status = await client.GetFromJsonAsync<Status>("/api/access/anomalies/schedule");
        Assert.Equal(body.LastRunUtc, status!.LastRunUtc);
        Assert.Equal(body.Findings, status.LastCount);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Action = "access.anomaly.auto" });
        var entry = Assert.Single(audit);
        Assert.Contains("notified=1", entry.Detail);
        Assert.Contains("manual=1", entry.Detail);
    }
}
