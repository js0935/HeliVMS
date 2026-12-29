using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §347 系統健康檢查端點擴充：磁碟空間、錄影保留、DB 大小、最近錯誤事件，並維持免金鑰可存取。
/// </summary>
public sealed class HealthDiagnosticsApiTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private sealed record DiskBody(string Name, string Format, long TotalBytes, long FreeBytes, double FreePercent);

    private sealed record RetentionBody(
        long? MinFreeBytes,
        long RecordingsBytes,
        int RecordingsFiles,
        int FinalSegments,
        string? OldestSegmentStartUtc,
        string? NewestSegmentStartUtc);

    private sealed record ErrorBody(long Id, string OccurredAtUtc, string EventType, string Priority, string Detail);

    private sealed record HealthBody(
        string Status,
        string Database,
        int Channels,
        long DatabaseBytes,
        DiskBody? Disk,
        RetentionBody? Recording,
        List<ErrorBody>? RecentErrors,
        string? CheckedAtUtc);

    [Fact]
    public async Task 健康端點回傳磁碟錄影與最近錯誤欄位()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            store.Execute(
                "INSERT INTO alarm_events (channel_id, event_type, start_time, detail) VALUES (NULL, 'recording_error', $t, 'ffmpeg failed');",
                cmd => cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(DateTime.UtcNow)));
        }

        var body = await client.GetFromJsonAsync<HealthBody>("/api/health");

        Assert.NotNull(body);
        Assert.Equal("ok", body!.Status);
        Assert.Equal("ok", body.Database);
        Assert.True(body.Channels >= 1);
        Assert.True(body.DatabaseBytes > 0, "DB 大小應大於 0");
        Assert.NotNull(body.Disk);
        Assert.True(body.Disk!.TotalBytes > 0, "磁碟總量應大於 0");
        Assert.InRange(body.Disk.FreePercent, 0, 100);
        Assert.NotNull(body.Recording);
        Assert.True(body.Recording!.RecordingsFiles >= 0);
        Assert.NotNull(body.RecentErrors);
        Assert.Contains(body.RecentErrors!, e => e.EventType == "recording_error" && e.Detail == "ffmpeg failed");
        Assert.False(string.IsNullOrWhiteSpace(body.CheckedAtUtc));
    }

    [Fact]
    public async Task 健康端點免金鑰可存取並回傳檢查時間()
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<HealthBody>();
        Assert.NotNull(body);
        Assert.Equal("ok", body!.Status);
        Assert.True(DateTime.TryParse(body.CheckedAtUtc, out var checkedAt));
        Assert.Equal(DateTimeKind.Utc, checkedAt.ToUniversalTime().Kind);
    }

    private static SqliteStore Store(ApiFactory factory)
    {
        var store = new SqliteStore(factory.DbPath);
        store.Initialize();
        return store;
    }
}
