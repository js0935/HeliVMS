using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §277：異常刷卡偵測 API（發現清單、CSV 匯出、參數驗證、空區間）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessAnomalyApiTests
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

    private sealed record Finding(
        string Kind,
        string KindLabel,
        string CardId,
        int DoorId,
        string? DoorName,
        string FirstAtUtc,
        string LastAtUtc,
        int Count,
        string Detail);

    private sealed record Report(
        string FromUtc,
        string ToUtc,
        int Days,
        int Count,
        List<Finding> Findings);

    [Fact]
    public async Task 異常偵測端點回發現清單與合計且CSV可匯出()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            var doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
            var events = new DoorEventRepository(store);
            var now = DateTime.UtcNow;
            for (var i = 0; i < 3; i++)
            {
                events.Insert((int)deviceId, (int)doorId, "001", "In", granted: false, "unknown-card", now.AddMinutes(-i));
            }

            events.Insert((int)deviceId, (int)doorId, "001", "In", granted: false, "floor-not-permitted", now.AddMinutes(-10));
        }

        var report = await client.GetFromJsonAsync<Report>("/api/access/anomalies?days=7&utcOffsetMinutes=0");

        Assert.NotNull(report);
        Assert.Equal(7, report!.Days);
        Assert.Equal(report.Findings.Count, report.Count);
        var repeated = Assert.Single(report.Findings, f => f.Kind == "repeated-denials");
        Assert.Equal("連續被拒", repeated.KindLabel);
        Assert.Equal("001", repeated.CardId);
        Assert.Equal("前門", repeated.DoorName);
        Assert.Equal(3, repeated.Count);
        Assert.Contains(report.Findings, f => f.Kind == "floor-denied" && f.KindLabel == "樓層權限不足");

        var csv = await client.GetAsync("/api/access/anomalies/csv?days=7&utcOffsetMinutes=0");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains("attachment", csv.Content.Headers.ContentDisposition!.DispositionType);
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("類型,卡號,門,首次時間(UTC),最後時間(UTC),次數,明細", text);
        Assert.Contains("連續被拒", text);
    }

    [Fact]
    public async Task 不合法天數與時區偏移回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var query in new[]
                 {
                     "/api/access/anomalies?days=0",
                     "/api/access/anomalies?days=32",
                     "/api/access/anomalies?utcOffsetMinutes=900",
                     "/api/access/anomalies?utcOffsetMinutes=-800",
                     "/api/access/anomalies/csv?days=0",
                     "/api/access/anomalies/csv?utcOffsetMinutes=900",
                 })
        {
            var response = await client.GetAsync(query);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task 沒有事件時回空清單與零筆()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var report = await client.GetFromJsonAsync<Report>("/api/access/anomalies");

        Assert.Equal(7, report!.Days);
        Assert.Equal(0, report.Count);
        Assert.Empty(report.Findings);
    }
}
