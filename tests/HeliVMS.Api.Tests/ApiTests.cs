using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// M117 (section 14.3 P0): boots the real Web host over a throwaway database and
/// exercises the JSON surface end to end.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public string DbPath { get; } = Path.Combine(Path.GetTempPath(), $"helivms-api-{Guid.NewGuid():N}.db");

    /// <summary>M295：中央聚合端點的假子節點用戶端，讓測試不必真的連線。</summary>
    public StubCentralClient CentralClient { get; } = new();

    /// <summary>檔案存取政策（evidence／shares／backup）唯一允許的根目錄。</summary>
    public string RootDir { get; } = Path.Combine(Path.GetTempPath(), $"helivms-api-root-{Guid.NewGuid():N}");

    /// <summary>允許根目錄之外的暫存目錄，用於驗證路徑政策會拒絕。</summary>
    public string OutsideDir { get; } = Path.Combine(Path.GetTempPath(), $"helivms-api-outside-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("HELIVMS_DB", DbPath);
        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(OutsideDir);
        builder.UseSetting(PathAccessPolicy.RootsConfigKey, RootDir);
        builder.UseSetting("HELIVMS_LICENSE_PUBLIC_KEY", TestLicenseSeeder.PublicPem);
        builder.ConfigureTestServices(services => services.AddSingleton<ICentralNodeClient>(CentralClient));
        SeedFullLicense();
    }

    /// <summary>
    /// 這個 factory 測的是端點行為，不是授權拒絕；要授權的測試請用
    /// <see cref="LicensedApiFactory"/>。故預設給一張全旗標、4 路、永久的測試授權，
    /// 否則旗標閘門（M210）會把 shares／schedules／detections 等端點全部擋成 403。
    /// </summary>
    private void SeedFullLicense()
    {
        using var store = new SqliteStore(DbPath);
        store.Initialize();
        TestLicenseSeeder.Apply(
            store,
            LicenseFeatures.All.ToArray(),
            new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc),
            expiresUtc: null);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            TryDeleteFile(DbPath);
            TryDeleteDir(RootDir);
            TryDeleteDir(OutsideDir);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>M295：可控制成功／失敗的假子節點用戶端，供中央聚合端點測試使用。</summary>
/// <remarks>M301（跨機回放代理）另加 <see cref="Resource"/>，讓代理端點不必真的連子節點。</remarks>
    public sealed class StubCentralClient : ICentralNodeClient
    {
        /// <summary>由 <see cref="FetchAsync"/>（探測）回傳的節點狀態。</summary>
        public NodeStatus Result { get; set; } = new("N1", "child", "0.1.0", 8);

        /// <summary>非 null 時，探測擲出此例外。</summary>
        public Exception? Failure { get; set; }

        /// <summary>跨機回放代理測試用：以相對路徑產生子節點回應；未設定則拋錯，避免靜默通過。</summary>
        public Func<string, CentralNodeResource>? Resource { get; set; }

        /// <summary>最近一次代理請求的相對路徑（驗證上層把正確路徑轉給子節點）。</summary>
        public string? LastResourcePath { get; private set; }

        public Task<NodeStatus> FetchAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default)
            => Failure is null ? Task.FromResult(Result) : Task.FromException<NodeStatus>(Failure);

        public Task<CentralNodeResource> FetchResourceAsync(
            string baseUrl, string apiKey, string relativePath, CancellationToken cancellationToken = default)
        {
            LastResourcePath = relativePath;
            if (Resource is null)
            {
                throw new InvalidOperationException("測試未設定 StubCentralClient.Resource。");
            }

            return Task.FromResult(Resource(relativePath));
        }
    }

public class ApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public ApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client(bool withKey = true)
    {
        var client = _factory.CreateClient();
        if (withKey)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        }

        return client;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private T Service<T>() where T : notnull =>
        _factory.Services.GetRequiredService<T>();

    /// <summary>
    /// 寫一個真實存在的最小 fMP4 到 <see cref="ApiFactory.RootDir"/> 底下並回傳路徑。
    ///
    /// <para>
    /// 區段端點現在會在查詢時對帳（檔案必須真的存在），所以測試不能再用一個沒寫檔的假路徑
    /// 種索引——那正是「索引說有、磁碟上沒有」的情境，會被新行為正確地濾掉。
    /// </para>
    /// </summary>
    private string WriteRecordingFile(string name)
    {
        var path = Path.Combine(_factory.RootDir, $"{name}-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, Mp4Fixture.Fmp4());
        return path;
    }

    private SqliteStore Store => Service<SqliteStore>();

    private long InsertMotion(string detail, DateTime? atUtc = null)
    {
        var repo = Service<AlarmEventRepository>();
        var id = repo.Insert(1, "motion", atUtc ?? DateTime.UtcNow.AddSeconds(-30), detail: detail);
        Service<EventSearchRepository>().RebuildIndex();
        return id;
    }

    private async Task<long> InsertPos(string registerId, string txnNo, long cents, DateTime? atUtc = null)
    {
        var repo = Service<POSEventRepository>();
        return repo.Insert(1, registerId, txnNo, cents, atUtc ?? DateTime.UtcNow.AddSeconds(-30));
    }

    [Fact]
    public async Task Health_IsOpenAndReportsChannels()
    {
        using var client = Client(withKey: false);
        var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.HealthResponse>(response);
        Assert.Equal("ok", body.Status);
        Assert.Equal("ok", body.Database);
        Assert.True(body.Channels >= 2, "seeded channels expected");
    }

    [Fact]
    public async Task Channels_RequiresApiKey()
    {
        using var noKey = Client(withKey: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await noKey.GetAsync("/api/channels")).StatusCode);

        using var wrongKey = Client();
        wrongKey.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "nope");
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongKey.GetAsync("/api/channels")).StatusCode);
    }

    [Fact]
    public async Task Channels_ReturnsSeeded()
    {
        using var client = Client();

        var items = await ReadAsync<List<ChannelInfo>>(await client.GetAsync("/api/channels"));

        Assert.True(items.Count >= 2);
        Assert.Contains(items, c => c.Id == 1 && !string.IsNullOrWhiteSpace(c.MainStreamUrl));
    }

    [Fact]
    public async Task Node_ReportsIdentityAndChannelCount()
    {
        using var client = Client();

        var response = await client.GetAsync("/api/node");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<NodeStatus>(response);

        Assert.False(string.IsNullOrWhiteSpace(body.NodeId));
        Assert.Equal(Environment.MachineName, body.Name);
        Assert.True(body.Channels >= 2, "seeded channels expected");
    }

    [Fact]
    public async Task Node_RequiresApiKey()
    {
        using var client = Client(withKey: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/node")).StatusCode);
    }

    [Fact]
    public async Task CentralNodes_ProbesRegisteredChildAndHidesKey()
    {
        _factory.CentralClient.Failure = null;
        _factory.CentralClient.Result = new NodeStatus("CHILD-1", "child", "0.1.0", 12);
        var id = Service<CentralNodeRepository>().Add("child", "http://child:5080", "super-secret");
        try
        {
            using var client = Client();

            var response = await client.GetAsync("/api/central/nodes");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();

            var node = JsonSerializer
                .Deserialize<List<ApiEndpoints.CentralNodeStatusResponse>>(
                    raw, new JsonSerializerOptions(JsonSerializerDefaults.Web))!
                .Single(n => n.Id == id);
            Assert.True(node.Online);
            Assert.Equal("CHILD-1", node.NodeId);
            Assert.Equal(12, node.Channels);
            Assert.DoesNotContain("super-secret", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("apiKey", raw, StringComparison.Ordinal);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
        }
    }

    [Fact]
    public async Task CentralNodes_CreateUpdateProbeDeleteRoundTrip()
    {
        _factory.CentralClient.Failure = null;
        _factory.CentralClient.Result = new NodeStatus("CHILD-9", "child", "0.1.0", 12);
        using var client = Client();

        var createResponse = await client.PostAsJsonAsync(
            "/api/central/nodes",
            new { name = "child", baseUrl = "http://child:5080", apiKey = "s3cret", enabled = true });
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var createdRaw = await createResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("s3cret", createdRaw, StringComparison.Ordinal);
        var created = JsonSerializer.Deserialize<ApiEndpoints.CentralNodeStatusResponse>(
            createdRaw, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.True(created.Online);
        Assert.Equal("CHILD-9", created.NodeId);

        var updateResponse = await client.PutAsJsonAsync(
            $"/api/central/nodes/{created.Id}",
            new { name = "child-2", enabled = false });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var updated = JsonSerializer.Deserialize<ApiEndpoints.CentralNodeStatusResponse>(
            await updateResponse.Content.ReadAsStringAsync(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("child-2", updated.Name);
        Assert.False(updated.Enabled);

        var probeResponse = await client.PostAsync($"/api/central/nodes/{created.Id}/probe", null);
        Assert.Equal(HttpStatusCode.OK, probeResponse.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/central/nodes/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/central/nodes/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/central/nodes/{created.Id}/probe", null)).StatusCode);
    }

    [Fact]
    public async Task CentralNodes_RejectsBlankNameOrUrl()
    {
        using var client = Client();

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/central/nodes", new { name = " ", baseUrl = "http://x", apiKey = "" })).StatusCode);

        var createResponse = await client.PostAsJsonAsync(
            "/api/central/nodes",
            new { name = "keep", baseUrl = "http://keep", apiKey = "" });
        var created = JsonSerializer.Deserialize<ApiEndpoints.CentralNodeStatusResponse>(
            await createResponse.Content.ReadAsStringAsync(), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        try
        {
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PutAsJsonAsync($"/api/central/nodes/{created.Id}", new { name = "  " })).StatusCode);
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await client.PutAsJsonAsync("/api/central/nodes/999999", new { name = "nope" })).StatusCode);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(created.Id);
        }
    }

    [Fact]
    public async Task CentralNodes_ReportsOfflineWhenProbeFails()
    {
        _factory.CentralClient.Result = new NodeStatus("CHILD-1", "child", "0.1.0", 12);
        _factory.CentralClient.Failure = new HttpRequestException("連線逾時");
        var id = Service<CentralNodeRepository>().Add("down", "http://down:5080", "k");
        try
        {
            using var client = Client();

            var response = await client.GetAsync("/api/central/nodes");
            var body = await ReadAsync<List<ApiEndpoints.CentralNodeStatusResponse>>(response);

            var node = body.Single(n => n.Id == id);
            Assert.False(node.Online);
            Assert.Equal("連線逾時", node.LastError);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
            _factory.CentralClient.Failure = null;
        }
    }

    // ---------- M301 跨機回放代理（§14.1 #10） ----------

    [Fact]
    public async Task CentralPlayback_RewritesSegmentUrisToProxy()
    {
        var childPlaylist = string.Join('\n', new[]
        {
            "#EXTM3U",
            "#EXT-X-VERSION:7",
            "#EXT-X-MAP:URI=\"/api/stream/segment/41/init.mp4\"",
            "#EXTINF:15.000,",
            "/api/stream/segment/41/media.m4s",
            "#EXTINF:15.000,",
            "/api/stream/segment/42/media.m4s",
            "#EXT-X-ENDLIST",
            "",
        });
        _factory.CentralClient.Resource = _ => new CentralNodeResource(
            200, "application/vnd.apple.mpegurl", Encoding.UTF8.GetBytes(childPlaylist));
        var id = Service<CentralNodeRepository>().Add("child", "http://child:5080", "super-secret");
        try
        {
            using var client = Client();
            var now = DateTime.UtcNow;

            var response = await client.GetAsync(
                $"/api/central/playback/{id}/playlist.m3u8?channelId=1&stream=main"
                + $"&from={HttpUtility(now.AddHours(-1))}&to={HttpUtility(now)}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/vnd.apple.mpegurl", response.Content.Headers.ContentType?.MediaType);
            var body = await response.Content.ReadAsStringAsync();

            // 片段網址必須改指向上層代理，瀏覽器才不會打到上層不存在的錄影。
            Assert.Contains($"/api/central/playback/{id}/segment/41/init.mp4", body, StringComparison.Ordinal);
            Assert.Contains($"/api/central/playback/{id}/segment/42/media.m4s", body, StringComparison.Ordinal);
            Assert.DoesNotContain("/api/stream/segment/", body, StringComparison.Ordinal);

            // 上層把頻道／串流／時段原樣轉給子節點；金鑰只留在伺服器端。
            Assert.StartsWith("api/stream/1/playlist.m3u8?stream=main", _factory.CentralClient.LastResourcePath, StringComparison.Ordinal);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
            _factory.CentralClient.Resource = null;
        }
    }

    [Fact]
    public async Task CentralPlayback_ForwardsSegmentBytesAndContentType()
    {
        var bytes = new byte[] { 1, 2, 3, 4, 5 };
        _factory.CentralClient.Resource = path => path.Contains("media.m4s", StringComparison.Ordinal)
            ? new CentralNodeResource(200, "video/iso.segment", bytes)
            : new CentralNodeResource(200, "video/mp4", new byte[] { 9, 9 });
        var id = Service<CentralNodeRepository>().Add("child", "http://child:5080", "k");
        try
        {
            using var client = Client();

            var response = await client.GetAsync($"/api/central/playback/{id}/segment/41/media.m4s");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("video/iso.segment", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(bytes, await response.Content.ReadAsByteArrayAsync());
            Assert.Equal("api/stream/segment/41/media.m4s", _factory.CentralClient.LastResourcePath);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
        }
    }

    [Fact]
    public async Task CentralPlayback_MapsChildNotFoundTo404AndFailureTo502()
    {
        _factory.CentralClient.Resource = _ => new CentralNodeResource(404, null, Array.Empty<byte>());
        var id = Service<CentralNodeRepository>().Add("child", "http://child:5080", "k");
        try
        {
            using var client = Client();
            var now = DateTime.UtcNow;

            var missing = await client.GetAsync(
                $"/api/central/playback/{id}/playlist.m3u8?channelId=1&stream=main"
                + $"&from={HttpUtility(now.AddHours(-1))}&to={HttpUtility(now)}");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

            _factory.CentralClient.Resource = _ => throw new HttpRequestException("boom");
            var down = await client.GetAsync($"/api/central/playback/{id}/segment/41/init.mp4");
            Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
        }
    }

    [Fact]
    public async Task CentralPlayback_UnknownNodeOrMissingParamsIsRejected()
    {
        using var client = Client();

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.GetAsync("/api/central/playback/999999/segment/1/init.mp4")).StatusCode);

        var id = Service<CentralNodeRepository>().Add("child", "http://child:5080", "k");
        try
        {
            // 有節點但缺 channelId：在連子節點之前就要擋掉，別讓子節點替上層做參數驗證。
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.GetAsync($"/api/central/playback/{id}/playlist.m3u8?stream=main")).StatusCode);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
        }
    }

    // ---------- M302 中央節點頻道聚合（§14.1 #10） ----------

    [Fact]
    public async Task CentralChannels_AggregatesChildChannelsAndHidesKey()
    {
        _factory.CentralClient.Resource = _ => new CentralNodeResource(
            200, "application/json",
            Encoding.UTF8.GetBytes("[{\"id\":1,\"name\":\"大門\",\"enabled\":true}]"));
        var id = Service<CentralNodeRepository>().Add("機房 A", "http://child:5080", "super-secret");
        try
        {
            using var client = Client();

            var response = await client.GetAsync("/api/central/channels");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            var channels = JsonSerializer
                .Deserialize<List<CentralChannel>>(raw, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

            var only = Assert.Single(channels);
            Assert.Equal(id, only.NodeId);
            Assert.Equal("機房 A", only.NodeName);
            Assert.Equal(1, only.ChannelId);
            Assert.Equal("大門", only.ChannelName);
            Assert.True(only.Enabled);
            // 金鑰只留在伺服器端，聚合視圖不得外洩。
            Assert.DoesNotContain("super-secret", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("apiKey", raw, StringComparison.Ordinal);
            Assert.Equal("api/channels", _factory.CentralClient.LastResourcePath);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
            _factory.CentralClient.Resource = null;
        }
    }

    [Fact]
    public async Task CentralChannels_SkipsUnreachableNode()
    {
        _factory.CentralClient.Resource = _ => throw new HttpRequestException("連線逾時");
        var id = Service<CentralNodeRepository>().Add("down", "http://down:5080", "k");
        try
        {
            using var client = Client();

            var response = await client.GetAsync("/api/central/channels");

            // 單台離線不該讓整個聚合端點 500：回空清單，前端仍能列出其他節點。
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty(await ReadAsync<List<CentralChannel>>(response));
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
            _factory.CentralClient.Resource = null;
        }
    }

    [Fact]
    public async Task CentralAlarms_AggregatesChildBoardAndHidesKey()
    {
        _factory.CentralClient.Resource = _ => new CentralNodeResource(
            200,
            "application/json",
            Encoding.UTF8.GetBytes(
                "[{\"eventId\":41,\"channelId\":2,\"eventType\":\"motion\",\"startUtc\":\"2026-03-01T02:03:04Z\",\"status\":\"pending\",\"priority\":\"high\",\"dueUtc\":null,\"owner\":null,\"assignedTo\":null,\"overdue\":true}]"));
        var id = Service<CentralNodeRepository>().Add("機房 A", "http://10.0.0.5:5080", "super-secret");
        try
        {
            using var client = Client();

            var response = await client.GetAsync("/api/central/alarms");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            var alarm = Assert.Single(await ReadAsync<List<CentralAlarm>>(response));
            Assert.Equal(id, alarm.NodeId);
            Assert.Equal("機房 A", alarm.NodeName);
            Assert.Equal(41, alarm.EventId);
            Assert.Equal(2, alarm.ChannelId);
            Assert.Equal("motion", alarm.EventType);
            Assert.Equal("high", alarm.Priority);
            Assert.True(alarm.Overdue);
            // 金鑰只留在伺服器端，聚合視圖不得外洩。
            Assert.DoesNotContain("super-secret", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("apiKey", raw, StringComparison.Ordinal);
            // 子節點以自身看板提供資料，且帶入中央請求的上限。
            Assert.Equal("api/alarm-board?take=100", _factory.CentralClient.LastResourcePath);
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
            _factory.CentralClient.Resource = null;
        }
    }

    [Fact]
    public async Task CentralAlarms_SkipsUnreachableNode()
    {
        _factory.CentralClient.Resource = _ => throw new HttpRequestException("連線逾時");
        var id = Service<CentralNodeRepository>().Add("down", "http://down:5080", "k");
        try
        {
            using var client = Client();

            var response = await client.GetAsync("/api/central/alarms");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty(await ReadAsync<List<CentralAlarm>>(response));
        }
        finally
        {
            Service<CentralNodeRepository>().Delete(id);
            _factory.CentralClient.Resource = null;
        }
    }

    [Fact]
    public async Task Events_ListReturnsInsertedMotionEvent()
    {
        var id = InsertMotion("robot-detected-117");
        using var client = Client();
        var now = DateTime.UtcNow;

        var response = await client.GetAsync(
            $"/api/events?from={HttpUtility(now.AddMinutes(-5))}&to={HttpUtility(now.AddMinutes(1))}&keyword=robot-detected-117");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.Paged<AlarmEventRecord>>(response);

        Assert.Contains(body.Items, e => e.Id == id && e.EventType == "motion");
        Assert.Equal(1, body.Count);
    }

    [Fact]
    public async Task Events_ForensicSearchReturnsAlarmHit()
    {
        InsertMotion("shelf-crash-77");
        using var client = Client();

        var response = await client.GetAsync("/api/events/search?q=shelf-crash-77&limit=20");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.Paged<ForensicSearchHit>>(response);

        Assert.Contains(body.Items, h => h.SourceId > 0 && h.Text.Contains("shelf-crash-77", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Events_ForensicSearchAlarmHitCarriesEventType()
    {
        Service<AlarmEventRepository>().Insert(null, "access_denied", DateTime.UtcNow.AddSeconds(-5), null, "denied-marker-173");
        using var client = Client();

        var response = await client.GetAsync("/api/events/search?q=denied-marker-173&limit=20");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.Paged<ForensicSearchHit>>(response);

        var hit = Assert.Single(body.Items);
        Assert.Equal("access_denied", hit.EventType);
    }

    [Fact]
    public async Task Events_ForensicSearchHitCarriesTriageStatus()
    {
        var id = InsertMotion("shelf-crash-78");
        using var client = Client();
        var ack = await client.PostAsJsonAsync($"/api/events/{id}/ack", new ApiEndpoints.AckRequest(true));
        Assert.Equal(HttpStatusCode.OK, ack.StatusCode);

        var response = await client.GetAsync("/api/events/search?q=shelf-crash-78&limit=20");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.Paged<ForensicSearchHit>>(response);

        var hit = Assert.Single(body.Items);
        Assert.Equal("acknowledged", hit.Status);
    }

    [Fact]
    public async Task Events_AcknowledgeFlipsFlag()
    {
        var id = InsertMotion("ack-me");
        using var client = Client();

        var post = await client.PostAsJsonAsync($"/api/events/{id}/ack", new ApiEndpoints.AckRequest(true));
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        var repo = Service<AlarmEventRepository>();
        var record = repo.ListByRange(1, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1))
            .First(e => e.Id == id);
        Assert.True(record.Acknowledged);
    }

    [Fact]
    public async Task Events_Triage_SetsPriorityAndReflectsOnBoard()
    {
        var id = InsertMotion("board-me");
        using var client = Client();

        var triage = await client.PostAsJsonAsync(
            $"/api/events/{id}/triage", new ApiEndpoints.TriageRequest("critical", null, "ops"));
        Assert.Equal(HttpStatusCode.OK, triage.StatusCode);

        var summary = await ReadAsync<AlarmBoardSummary>(await client.GetAsync("/api/alarms/summary"));
        Assert.True(summary.Pending >= 1);

        var board = await ReadAsync<List<AlarmBoardRow>>(await client.GetAsync("/api/alarms/board?take=50"));
        var row = board.First(r => r.EventId == id);
        Assert.Equal("critical", row.Priority);
    }

    [Fact]
    public async Task Events_Disposition_InvalidStatusReturns400()
    {
        var id = InsertMotion("bad-status");
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            $"/api/events/{id}/disposition", new ApiEndpoints.DispositionRequest("exploded", null, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Events_Triage_InvalidPriorityReturns400()
    {
        var id = InsertMotion("bad-priority");
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            $"/api/events/{id}/triage", new ApiEndpoints.TriageRequest("epic", null, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Pos_QueryReturnsInsertedTransaction()
    {
        var id = await InsertPos("REG-1", "TXN-1", 12345);
        using var client = Client();
        var now = DateTime.UtcNow;

        var response = await client.GetAsync(
            $"/api/pos?deviceId=1&from={HttpUtility(now.AddMinutes(-5))}&to={HttpUtility(now.AddMinutes(1))}&limit=100");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.Paged<POSEvent>>(response);

        Assert.Contains(body.Items, p => p.Id == id && p.AmountCents == 12345);
    }

    [Fact]
    public async Task Pos_ReconWithoutEvents_ReportsUnmatchedTransaction()
    {
        var past = DateTime.UtcNow.AddMinutes(-38);
        await InsertPos("REG-2", "TXN-2", 500, past);
        using var client = Client();

        var response = await client.GetAsync(
            $"/api/pos/recon?deviceId=1&registerId=REG-2&from={HttpUtility(past.AddMinutes(-1))}&to={HttpUtility(past.AddMinutes(1))}");
        var result = await ReadAsync<ApiEndpoints.PosReconResult>(response);

        Assert.Equal(1, result.Total);
        Assert.Equal(0, result.Matched);
        Assert.Equal(1, result.Unmatched);
    }

    [Fact]
    public async Task Pos_Anomalies_ReportAmountOutlier()
    {
        var t0 = new DateTime(2026, 9, 22, 9, 0, 0, DateTimeKind.Utc);
        long[] amounts = [1000, 1100, 1200, 1300, 1400, 50000];
        for (var i = 0; i < amounts.Length; i++)
        {
            await InsertPos("REG-ANOM", $"ANOM-{i}", amounts[i], t0.AddHours(i));
        }

        using var client = Client();
        var response = await client.GetAsync("/api/pos/anomalies?deviceId=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await ReadAsync<PosAnomalyReport>(response);

        Assert.Contains(
            report.Anomalies,
            a => a.Kind == PosAnomalyKind.AmountOutlier && a.AmountCents == 50000 && a.RegisterId == "REG-ANOM");
    }

    [Fact]
    public async Task Pos_Ingest_InsertsThenDeduplicates()
    {
        using var client = Client();
        var now = DateTime.UtcNow;
        var body = new ApiEndpoints.PosEventRequest(1, "REG-ING", "TXN-ING-1", 4200, now);

        var created = await client.PostAsJsonAsync("/api/pos", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await ReadAsync<ApiEndpoints.PosIngestResult>(created);
        Assert.True(first.Inserted);
        Assert.True(first.Id > 0);

        // 收銀機重送同一筆交易：不得新增，回既有 Id。
        var dup = await client.PostAsJsonAsync("/api/pos", body);
        Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
        var second = await ReadAsync<ApiEndpoints.PosIngestResult>(dup);
        Assert.False(second.Inserted);
        Assert.Equal(first.Id, second.Id);

        var query = await client.GetAsync(
            $"/api/pos?deviceId=1&from={HttpUtility(now.AddMinutes(-1))}&to={HttpUtility(now.AddMinutes(1))}&limit=100");
        var page = await ReadAsync<ApiEndpoints.Paged<POSEvent>>(query);
        Assert.Equal(1, page.Items.Count(p => p.TransactionNo == "TXN-ING-1"));
    }

    [Fact]
    public async Task Pos_Ingest_MissingFieldsReturns400()
    {
        using var client = Client();

        var bad = await client.PostAsJsonAsync(
            "/api/pos", new ApiEndpoints.PosEventRequest(0, "  ", "", 0, DateTime.UtcNow));

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Door_Ingest_InsertsThenDeduplicates()
    {
        using var client = Client();
        var now = DateTime.UtcNow;
        var body = new ApiEndpoints.DoorEventRequest(1, 1, "CARD-ING", "in", true, "ok", now);

        var created = await client.PostAsJsonAsync("/api/door/events", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var first = await ReadAsync<ApiEndpoints.DoorEventIngestResult>(created);
        Assert.True(first.Inserted);

        // 控制器重送同一刷卡：不得新增，回既有 Id。
        var dup = await client.PostAsJsonAsync("/api/door/events", body);
        Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
        var second = await ReadAsync<ApiEndpoints.DoorEventIngestResult>(dup);
        Assert.False(second.Inserted);
        Assert.Equal(first.Id, second.Id);

        // 方向須正規化為 "In"，否則查詢／FTS 的方向比對會落空。
        var repo = Service<DoorEventRepository>();
        var row = repo.Query(new DoorEventQuery(CardId: "CARD-ING")).Single();
        Assert.Equal("In", row.Direction);
    }

    [Fact]
    public async Task Access_Cards_AddListDelete()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync("/api/access/cards", new ApiEndpoints.AccessCardRequest("00011111", "王小明"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardBody>>("/api/access/cards");
        var card = list!.Single(c => c.CardNo == "00011111");
        Assert.Equal("王小明", card.Name);
        Assert.True(card.Enabled);

        var dup = await client.PostAsJsonAsync("/api/access/cards", new ApiEndpoints.AccessCardRequest("00011111", "重複"));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/cards/{card.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardBody>>("/api/access/cards");
        Assert.DoesNotContain(after!, c => c.Id == card.Id);
    }

    [Fact]
    public async Task Access_CardDoorPermissions_SetAndRevoke()
    {
        var cards = Service<AccessCardRepository>();
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var cardId = cards.Add("00022222", "陳大文");
        var deviceId = devices.Add("二樓門禁", "192.168.1.51");
        var doorId = doors.Add(deviceId, 2, "後門");
        using var client = Client();

        var allow = await client.PostAsync($"/api/access/cards/{cardId}/doors/{doorId}", null);
        Assert.Equal(HttpStatusCode.OK, allow.StatusCode);

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardDoorBody>>($"/api/access/cards/{cardId}/doors");
        Assert.Contains(list!, p => p.DoorId == doorId && p.Mode == "allow");

        var revoke = await client.DeleteAsync($"/api/access/cards/{cardId}/doors/{doorId}");
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardDoorBody>>($"/api/access/cards/{cardId}/doors");
        Assert.Empty(after!);
    }

    /// <summary>
    /// 讀卡機參數（§238）：GET 回預設值、PATCH 只改有給的欄位、越界 400、門不存在 404、留稽核。
    /// 這一層目前只存與顯示（下發等實機封包到位）。
    /// </summary>
    [Fact]
    public async Task Access_DoorReaderParams_GetAndPatch()
    {
        using var client = Client();
        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("參數控制器", "192.168.1.72"));
        var deviceId = (await device.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 7, "參數門"));
        var doorId = (await door.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        // 沒存過：回預設值（開門秒數碼 10＝5 秒、重複卡號 5 秒、僅讀卡、即時連線）。
        var initial = await client.GetFromJsonAsync<ApiEndpoints.AccessReaderParamsBody>(
            $"/api/access/doors/{doorId}/params");
        Assert.Equal(10, initial!.OpenSecCode);
        Assert.Equal(5, initial.OpenSeconds);
        Assert.Equal(5, initial.RepeatCardTime);
        Assert.Equal("card_only", initial.OpCard);
        Assert.Equal("online", initial.ConnectMode);
        Assert.Equal(10, initial.CardDigits);

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/params",
            new ApiEndpoints.AccessReaderParamsPatch(
                OpenSecCode: 20,
                RepeatCardTime: 8,
                TrialError: 3,
                AntiCollision: 80,
                OpCard: "card_password",
                Polling: 1,
                ReaderType: "6750",
                CardDigits: 8,
                ConnectMode: "offline",
                ShowName: 1));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = await ReadAsync<ApiEndpoints.AccessReaderParamsBody>(patch);
        Assert.Equal(20, updated.OpenSecCode);
        Assert.Equal(10, updated.OpenSeconds);
        Assert.Equal(8, updated.RepeatCardTime);
        Assert.Equal(3, updated.TrialError);
        Assert.Equal(80, updated.AntiCollision);
        Assert.Equal("card_password", updated.OpCard);
        Assert.Equal(1, updated.Polling);
        Assert.Equal("6750", updated.ReaderType);
        Assert.Equal(8, updated.CardDigits);
        Assert.Equal("offline", updated.ConnectMode);
        Assert.Equal(1, updated.ShowName);

        // 只改有給的：其餘欄位保持原值。
        var second = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/params",
            new ApiEndpoints.AccessReaderParamsPatch(TrialError: 1));
        var afterSecond = await ReadAsync<ApiEndpoints.AccessReaderParamsBody>(second);
        Assert.Equal(1, afterSecond.TrialError);
        Assert.Equal(20, afterSecond.OpenSecCode);
        Assert.Equal("card_password", afterSecond.OpCard);
        Assert.Equal(80, afterSecond.AntiCollision);

        var bad = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/params",
            new ApiEndpoints.AccessReaderParamsPatch(AntiCollision: 81));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var missing = await client.GetAsync("/api/access/doors/999999/params");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=200");
        Assert.Contains(
            audit!.Items,
            i => i.Action == "access.door.params" && i.TargetId == doorId && i.TargetType == "access_door");
    }

    [Fact]
    public async Task Access_TimeGroups_Timezones_Holidays_Crud()
    {
        using var client = Client();

        var group = await client.PostAsJsonAsync("/api/access/time-groups", new ApiEndpoints.AccessNameRequest("全天"));
        Assert.Equal(HttpStatusCode.Created, group.StatusCode);
        var zone = await client.PostAsJsonAsync("/api/access/timezones", new ApiEndpoints.AccessNameRequest("早班"));
        Assert.Equal(HttpStatusCode.Created, zone.StatusCode);

        var zoneId = (await zone.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var put = await client.PutAsJsonAsync(
            $"/api/access/timezones/{zoneId}/segments",
            new ApiEndpoints.AccessSegmentsRequest([new ApiEndpoints.AccessSegmentBody(0b0011111, 480, 1080)]));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var zones = await client.GetFromJsonAsync<List<ApiEndpoints.AccessTimezoneBody>>("/api/access/timezones");
        var saved = zones!.Single(z => z.Id == zoneId);
        Assert.Equal("早班", saved.Name);
        Assert.Single(saved.Segments);
        Assert.Equal(480, saved.Segments[0].StartMinute);

        // §237：門禁時段的位元是 ISO（bit0＝週一），31＝週一～週五；API 要直接給可讀文字與星期陣列。
        var zonesJson = await client.GetStringAsync("/api/access/timezones");
        Assert.Contains("\"days\":[1,2,3,4,5]", zonesJson);
        Assert.Contains("\"daysText\":\"週一～週五（5 天）\"", zonesJson);

        var badSegments = await client.PutAsJsonAsync(
            $"/api/access/timezones/{zoneId}/segments",
            new ApiEndpoints.AccessSegmentsRequest([new ApiEndpoints.AccessSegmentBody(1, 0, 1441)]));
        Assert.Equal(HttpStatusCode.BadRequest, badSegments.StatusCode);

        var holiday = await client.PostAsJsonAsync("/api/access/holidays", new ApiEndpoints.AccessHolidayRequest("2026-12-25"));
        Assert.Equal(HttpStatusCode.Created, holiday.StatusCode);
        var dupHoliday = await client.PostAsJsonAsync("/api/access/holidays", new ApiEndpoints.AccessHolidayRequest("2026-12-25"));
        Assert.Equal(HttpStatusCode.Conflict, dupHoliday.StatusCode);
        var badHoliday = await client.PostAsJsonAsync("/api/access/holidays", new ApiEndpoints.AccessHolidayRequest("2026/12/25"));
        Assert.Equal(HttpStatusCode.BadRequest, badHoliday.StatusCode);

        var holidays = await client.GetFromJsonAsync<List<ApiEndpoints.AccessHolidayBody>>("/api/access/holidays");
        var savedHoliday = holidays!.Single(h => h.Day == "2026-12-25");
        var deleted = await client.DeleteAsync($"/api/access/holidays/{savedHoliday.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
    }

    [Fact]
    public async Task Access_TimeGroupZones_AddListRemove()
    {
        using var client = Client();

        var group = await client.PostAsJsonAsync("/api/access/time-groups", new ApiEndpoints.AccessNameRequest("早班群組"));
        var groupId = (await group.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var zone = await client.PostAsJsonAsync("/api/access/timezones", new ApiEndpoints.AccessNameRequest("早班"));
        var zoneId = (await zone.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var added = await client.PostAsJsonAsync(
            $"/api/access/time-groups/{groupId}/zones",
            new ApiEndpoints.AccessGroupZoneRequest(zoneId));
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        var duplicate = await client.PostAsJsonAsync(
            $"/api/access/time-groups/{groupId}/zones",
            new ApiEndpoints.AccessGroupZoneRequest(zoneId));
        Assert.Equal(HttpStatusCode.Created, duplicate.StatusCode);

        var groups = await client.GetFromJsonAsync<List<ApiEndpoints.AccessTimeGroupBody>>("/api/access/time-groups");
        var saved = groups!.Single(g => g.Id == groupId);
        Assert.Equal([zoneId], saved.Zones);

        var removed = await client.DeleteAsync($"/api/access/time-groups/{groupId}/zones/{zoneId}");
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);

        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessTimeGroupBody>>("/api/access/time-groups");
        Assert.Empty(after!.Single(g => g.Id == groupId).Zones!);
    }

    [Fact]
    public async Task Access_TimeGroupZones_UnknownGroupOrZoneReturns404()
    {
        using var client = Client();

        var zone = await client.PostAsJsonAsync("/api/access/timezones", new ApiEndpoints.AccessNameRequest("夜班"));
        var zoneId = (await zone.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var group = await client.PostAsJsonAsync("/api/access/time-groups", new ApiEndpoints.AccessNameRequest("夜班群組"));
        var groupId = (await group.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var badGroup = await client.PostAsJsonAsync(
            "/api/access/time-groups/999999/zones",
            new ApiEndpoints.AccessGroupZoneRequest(zoneId));
        Assert.Equal(HttpStatusCode.NotFound, badGroup.StatusCode);

        var badZone = await client.PostAsJsonAsync(
            $"/api/access/time-groups/{groupId}/zones",
            new ApiEndpoints.AccessGroupZoneRequest(999999));
        Assert.Equal(HttpStatusCode.NotFound, badZone.StatusCode);

        var deleteBadGroup = await client.DeleteAsync($"/api/access/time-groups/999999/zones/{zoneId}");
        Assert.Equal(HttpStatusCode.NotFound, deleteBadGroup.StatusCode);
    }

    [Fact]
    public async Task Access_Doors_ListAndPatchSettings()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("三樓門禁", "192.168.1.61");
        var doorId = doors.Add(deviceId, 3, "側門");
        using var client = Client();

        var group = await client.PostAsJsonAsync("/api/access/time-groups", new ApiEndpoints.AccessNameRequest("上班時段"));
        var groupId = (await group.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        var door = list!.Single(d => d.Id == doorId);
        Assert.Equal("側門", door.Name);
        Assert.False(door.CompareTimezone);
        Assert.Null(door.TimeGroupId);
        Assert.Null(door.FreeAccessGroupId);

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(true, true, true, groupId, groupId));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = await ReadAsync<ApiEndpoints.AccessDoorBody>(patch);
        Assert.True(updated.CompareCard);
        Assert.True(updated.CompareTimezone);
        Assert.True(updated.CompareValidity);
        Assert.Equal(groupId, updated.TimeGroupId);
        Assert.Equal(groupId, updated.FreeAccessGroupId);

        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        var saved = after!.Single(d => d.Id == doorId);
        Assert.Equal(groupId, saved.TimeGroupId);
        Assert.Equal("側門", saved.Name);
        Assert.Equal("In", saved.DefaultDirection);

        var badGroup = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(false, true, false, 999999, null));
        Assert.Equal(HttpStatusCode.BadRequest, badGroup.StatusCode);

        var badDoor = await client.PatchAsJsonAsync(
            "/api/access/doors/999999",
            new ApiEndpoints.AccessDoorSettingsRequest());
        Assert.Equal(HttpStatusCode.NotFound, badDoor.StatusCode);

        var cleared = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest());
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var clearedBody = await ReadAsync<ApiEndpoints.AccessDoorBody>(cleared);
        Assert.Null(clearedBody.TimeGroupId);
        Assert.False(clearedBody.CompareTimezone);
    }

    [Fact]
    public async Task Access_Evaluate_UnknownCardOnCompareDoorIsDenied()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("一樓門禁", "192.168.1.50");
        var doorId = doors.Add(deviceId, 1, "前門", "In", true, compareCard: true);
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new ApiEndpoints.AccessEvaluateRequest(doorId, "NOPE", new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessEvaluateResponse>(response);
        Assert.False(body.Granted);
        Assert.Equal("unknown-card", body.ReasonCode);
    }

    [Fact]
    public async Task Access_Evaluate_KnownCardOnCompareDoorIsGranted()
    {
        var cards = Service<AccessCardRepository>();
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var cardId = cards.Add("00033333", "林小美");
        var deviceId = devices.Add("三樓門禁", "192.168.1.52");
        var doorId = doors.Add(deviceId, 3, "側門", "In", true, compareCard: true);
        using var client = Client();
        await client.PostAsync($"/api/access/cards/{cardId}/doors/{doorId}", null);

        var response = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new ApiEndpoints.AccessEvaluateRequest(doorId, "00033333", new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc)));

        var body = await ReadAsync<ApiEndpoints.AccessEvaluateResponse>(response);
        Assert.True(body.Granted);
        Assert.Equal("ok", body.ReasonCode);
    }

    [Fact]
    public async Task Access_Audit_CardAndPermissionWriteAccessCategory()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("稽核門禁", "192.168.1.60");
        var doorId = doors.Add(deviceId, 1, "稽核門");
        using var client = Client();

        var created = await client.PostAsJsonAsync("/api/access/cards", new ApiEndpoints.AccessCardRequest("00044444", "稽核卡"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var cardId = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        await client.PostAsync($"/api/access/cards/{cardId}/doors/{doorId}", null);
        await client.DeleteAsync($"/api/access/cards/{cardId}/doors/{doorId}");
        await client.DeleteAsync($"/api/access/cards/{cardId}");

        var audit = Service<AuditLogRepository>();
        var rows = audit.List(new AuditLogQuery { Category = AuditCategories.Access, TargetId = cardId, Limit = 50 });
        Assert.Contains(rows, r => r.Action == "access.card.create");
        Assert.Contains(rows, r => r.Action == "access.permission.allow" && r.Detail == $"door={doorId}");
        Assert.Contains(rows, r => r.Action == "access.permission.revoke" && r.Detail == $"door={doorId}");
        Assert.Contains(rows, r => r.Action == "access.card.delete");
        Assert.All(rows, r => Assert.Equal(AuditCategories.Access, r.Category));
    }

    [Fact]
    public async Task Access_Audit_HolidayWriteIsAudited()
    {
        using var client = Client();
        var created = await client.PostAsJsonAsync("/api/access/holidays", new ApiEndpoints.AccessHolidayRequest("2027-01-02"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        await client.DeleteAsync($"/api/access/holidays/{id}");

        var audit = Service<AuditLogRepository>();
        var rows = audit.List(new AuditLogQuery { Category = AuditCategories.Access, TargetId = id, Limit = 50 });
        Assert.Contains(rows, r => r.Action == "access.holiday.create" && r.Detail == "2027-01-02");
        Assert.Contains(rows, r => r.Action == "access.holiday.delete");
    }

    [Fact]
    public async Task Access_Stats_AggregatesByDayAndValidatesParams()
    {
        var events = Service<DoorEventRepository>();
        events.Insert(7, 1, "STAT-1", "In", true, "ok", new DateTime(2025, 3, 1, 9, 0, 0, DateTimeKind.Utc));
        events.Insert(7, 1, "STAT-1", "In", false, "denied", new DateTime(2025, 3, 1, 10, 0, 0, DateTimeKind.Utc));
        events.Insert(7, 1, "STAT-2", "In", true, "ok", new DateTime(2025, 3, 2, 8, 0, 0, DateTimeKind.Utc));
        using var client = Client();

        var response = await client.GetAsync(
            "/api/access/stats?from=2025-03-01T00:00:00Z&to=2025-03-03T00:00:00Z&bucket=day&top=5");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessStatsResponse>(response);
        Assert.Equal(3, body.Total);
        Assert.Equal(2, body.Granted);
        Assert.Equal(1, body.Denied);
        Assert.Equal("day", body.Bucket);
        Assert.Equal(2, body.Buckets.Count);
        Assert.Equal("2025-03-01", body.Buckets[0].Key);
        Assert.Equal(2, body.Buckets[0].Total);
        Assert.Equal("STAT-1", body.TopCards[0].CardId);

        var hourly = await client.GetAsync(
            "/api/access/stats?from=2025-03-01T00:00:00Z&to=2025-03-03T00:00:00Z&bucket=hour&top=0");
        var hourlyBody = await ReadAsync<ApiEndpoints.AccessStatsResponse>(hourly);
        Assert.Equal(3, hourlyBody.Buckets.Count);
        Assert.Equal("2025-03-01T09", hourlyBody.Buckets[0].Key);
        Assert.Empty(hourlyBody.TopCards);

        var badBucket = await client.GetAsync("/api/access/stats?bucket=week");
        Assert.Equal(HttpStatusCode.BadRequest, badBucket.StatusCode);
        var badRange = await client.GetAsync("/api/access/stats?from=2025-03-03T00:00:00Z&to=2025-03-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);
    }

    [Fact]
    public async Task Access_Evaluate_FreeAccessWindowAlwaysGrants()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var time = Service<AccessTimeRepository>();
        var zoneId = time.AddTimezone("不管制");
        time.SetSegments(zoneId, [new AccessTimeWindow(0b1111111, 0, 1440)]);
        var groupId = time.AddGroup("午休");
        time.AddZoneToGroup(groupId, zoneId);
        var deviceId = devices.Add("不管制門禁", "192.168.1.70");
        var doorId = doors.Add(deviceId, 1, "大門", "In", true, compareCard: true, freeAccessGroupId: groupId);
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new ApiEndpoints.AccessEvaluateRequest(doorId, "UNKNOWN-CARD", new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc)));

        var body = await ReadAsync<ApiEndpoints.AccessEvaluateResponse>(response);
        Assert.True(body.Granted);
        Assert.Equal("free-access", body.ReasonCode);
    }

    [Fact]
    public async Task Access_DoorLinks_Crud()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("連動門禁", "192.168.1.80");
        var doorA = doors.Add(deviceId, 1, "來源門");
        var doorB = doors.Add(deviceId, 2, "目標門");
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/door-links",
            new ApiEndpoints.AccessDoorLinkRequest(doorA, doorB, "lock"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var linkId = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorLinkBody>>("/api/access/door-links");
        Assert.Contains(list!, l => l.Id == linkId && l.SourceDoorId == doorA && l.TargetDoorId == doorB && l.Mode == "lock");

        var dup = await client.PostAsJsonAsync(
            "/api/access/door-links",
            new ApiEndpoints.AccessDoorLinkRequest(doorA, doorB, "lock"));
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var badMode = await client.PostAsJsonAsync(
            "/api/access/door-links",
            new ApiEndpoints.AccessDoorLinkRequest(doorA, doorB, "toggle"));
        Assert.Equal(HttpStatusCode.BadRequest, badMode.StatusCode);

        var same = await client.PostAsJsonAsync(
            "/api/access/door-links",
            new ApiEndpoints.AccessDoorLinkRequest(doorA, doorA, "lock"));
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/door-links/{linkId}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorLinkBody>>("/api/access/door-links");
        Assert.DoesNotContain(after!, l => l.Id == linkId);
    }

    [Fact]
    public async Task Access_Devices_Doors_CreateAndDelete()
    {
        using var client = Client();

        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("四樓控制器", "192.168.1.71", 4002));
        Assert.Equal(HttpStatusCode.Created, device.StatusCode);
        var deviceId = (await device.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var devices = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDeviceBody>>("/api/access/devices");
        var saved = devices!.Single(d => d.Id == deviceId);
        Assert.Equal("四樓控制器", saved.Name);
        Assert.Equal("192.168.1.71", saved.Host);
        Assert.Equal(4002, saved.Port);
        Assert.Equal("pongee_tcp", saved.Protocol);

        var badDevice = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("", "192.168.1.71"));
        Assert.Equal(HttpStatusCode.BadRequest, badDevice.StatusCode);

        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 5, "機房門", "Out"));
        Assert.Equal(HttpStatusCode.Created, door.StatusCode);
        var doorId = (await door.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var doors = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        var savedDoor = doors!.Single(d => d.Id == doorId);
        Assert.Equal("機房門", savedDoor.Name);
        Assert.Equal(5, savedDoor.Address);
        Assert.Equal("Out", savedDoor.DefaultDirection);

        var dupDoor = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 5, "重複門"));
        Assert.Equal(HttpStatusCode.Conflict, dupDoor.StatusCode);

        var badAddr = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 100, "超界門"));
        Assert.Equal(HttpStatusCode.BadRequest, badAddr.StatusCode);

        var orphanDoor = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(999999, 1, "孤兒門"));
        Assert.Equal(HttpStatusCode.BadRequest, orphanDoor.StatusCode);

        var deletedDoor = await client.DeleteAsync($"/api/access/doors/{doorId}");
        Assert.Equal(HttpStatusCode.OK, deletedDoor.StatusCode);
        var deletedDoorAgain = await client.DeleteAsync($"/api/access/doors/{doorId}");
        Assert.Equal(HttpStatusCode.NotFound, deletedDoorAgain.StatusCode);

        var deletedDevice = await client.DeleteAsync($"/api/access/devices/{deviceId}");
        Assert.Equal(HttpStatusCode.OK, deletedDevice.StatusCode);
        var deletedDeviceAgain = await client.DeleteAsync($"/api/access/devices/{deviceId}");
        Assert.Equal(HttpStatusCode.NotFound, deletedDeviceAgain.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, i => i.Action == "access.device.create" && i.TargetId == deviceId);
        Assert.Contains(audit.Items, i => i.Action == "access.door.create" && i.TargetId == doorId);
        Assert.Contains(audit.Items, i => i.Action == "access.door.delete" && i.TargetId == doorId);
        Assert.Contains(audit.Items, i => i.Action == "access.device.delete" && i.TargetId == deviceId);
    }

    [Fact]
    public async Task Access_DoorOpenSeconds_DefaultsAndPatches()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("七樓門禁", "192.168.1.92");
        var doorId = doors.Add(deviceId, 1, "測試門");
        using var client = Client();

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        Assert.Equal(5, list!.Single(d => d.Id == doorId).OpenSeconds);

        var created = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 2, "三十秒門", "In", true, 30));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var newId = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var afterCreate = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        Assert.Equal(30, afterCreate!.Single(d => d.Id == newId).OpenSeconds);

        var patched = await client.PatchAsJsonAsync(
            $"/api/access/doors/{newId}",
            new ApiEndpoints.AccessDoorSettingsRequest(OpenSeconds: 12));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(12, (await ReadAsync<ApiEndpoints.AccessDoorBody>(patched)).OpenSeconds);

        // 未給 openSeconds 時沿用原值。
        var kept = await client.PatchAsJsonAsync(
            $"/api/access/doors/{newId}",
            new ApiEndpoints.AccessDoorSettingsRequest(Name: "三十秒門改"));
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        Assert.Equal(12, (await ReadAsync<ApiEndpoints.AccessDoorBody>(kept)).OpenSeconds);

        var zero = await client.PatchAsJsonAsync(
            $"/api/access/doors/{newId}",
            new ApiEndpoints.AccessDoorSettingsRequest(OpenSeconds: 0));
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);

        var tooBig = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 3, "超界門", "In", true, 601));
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
    }

    [Fact]
    public async Task Access_DeviceUpdate_PatchesAndValidates()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("五樓控制器", "192.168.1.72", 4001));
        var deviceId = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patched = await client.PatchAsJsonAsync(
            $"/api/access/devices/{deviceId}",
            new ApiEndpoints.AccessDeviceUpdateRequest(Port: 4002, Enabled: false));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var updated = await ReadAsync<ApiEndpoints.AccessDeviceBody>(patched);
        Assert.Equal("五樓控制器", updated.Name);
        Assert.Equal("192.168.1.72", updated.Host);
        Assert.Equal(4002, updated.Port);
        Assert.False(updated.Enabled);
        Assert.Equal(500, updated.PollMs);

        var renamed = await client.PatchAsJsonAsync(
            $"/api/access/devices/{deviceId}",
            new ApiEndpoints.AccessDeviceUpdateRequest(Name: "五樓主控", PollMs: 250, TimeoutMs: 1500, Enabled: true));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var renamedBody = await ReadAsync<ApiEndpoints.AccessDeviceBody>(renamed);
        Assert.Equal("五樓主控", renamedBody.Name);
        Assert.Equal(4002, renamedBody.Port);
        Assert.Equal(250, renamedBody.PollMs);
        Assert.Equal(1500, renamedBody.TimeoutMs);
        Assert.True(renamedBody.Enabled);

        var badName = await client.PatchAsJsonAsync(
            $"/api/access/devices/{deviceId}",
            new ApiEndpoints.AccessDeviceUpdateRequest(Name: "  "));
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);

        var badPoll = await client.PatchAsJsonAsync(
            $"/api/access/devices/{deviceId}",
            new ApiEndpoints.AccessDeviceUpdateRequest(PollMs: 0));
        Assert.Equal(HttpStatusCode.BadRequest, badPoll.StatusCode);

        var badPort = await client.PatchAsJsonAsync(
            $"/api/access/devices/{deviceId}",
            new ApiEndpoints.AccessDeviceUpdateRequest(Port: 70000));
        Assert.Equal(HttpStatusCode.BadRequest, badPort.StatusCode);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/devices/999999",
            new ApiEndpoints.AccessDeviceUpdateRequest(Name: "不存在"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, i => i.Action == "access.device.update" && i.TargetId == deviceId);
    }

    [Fact]
    public async Task Access_DoorUpdate_PatchesBasicFieldsAndKeepsBindings()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("六樓門禁", "192.168.1.82");
        var doorId = doors.Add(deviceId, 4, "舊名門");
        using var client = Client();

        var group = await client.PostAsJsonAsync("/api/access/time-groups", new ApiEndpoints.AccessNameRequest("晚班"));
        var groupId = (await group.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patched = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(
                CompareCard: false,
                CompareTimezone: true,
                CompareValidity: false,
                TimeGroupId: groupId,
                FreeAccessGroupId: null,
                Name: "新名門",
                DefaultDirection: "out",
                Enabled: false));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var updated = await ReadAsync<ApiEndpoints.AccessDoorBody>(patched);
        Assert.Equal("新名門", updated.Name);
        Assert.Equal("Out", updated.DefaultDirection);
        Assert.False(updated.Enabled);
        Assert.True(updated.CompareTimezone);
        Assert.Equal(groupId, updated.TimeGroupId);
        Assert.Equal(4, updated.Address);

        var kept = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(CompareCard: true, CompareTimezone: true, CompareValidity: false, TimeGroupId: groupId));
        Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        var keptBody = await ReadAsync<ApiEndpoints.AccessDoorBody>(kept);
        Assert.Equal("新名門", keptBody.Name);
        Assert.Equal("Out", keptBody.DefaultDirection);
        Assert.False(keptBody.Enabled);

        var badDirection = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(DefaultDirection: "sideways"));
        Assert.Equal(HttpStatusCode.BadRequest, badDirection.StatusCode);

        var badName = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(Name: "   "));
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);

        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        var saved = after!.Single(d => d.Id == doorId);
        Assert.Equal("新名門", saved.Name);
        Assert.Equal("Out", saved.DefaultDirection);
        Assert.False(saved.Enabled);
    }

    [Fact]
    public async Task Access_TextInputs_OverLimitReturn400()
    {
        using var client = Client();
        var tooLong = new string('a', 201);

        var card = await client.PostAsJsonAsync(
            "/api/access/cards",
            new ApiEndpoints.AccessCardRequest(new string('9', 65)));
        Assert.Equal(HttpStatusCode.BadRequest, card.StatusCode);

        var cardName = await client.PostAsJsonAsync(
            "/api/access/cards",
            new ApiEndpoints.AccessCardRequest("00012345", tooLong));
        Assert.Equal(HttpStatusCode.BadRequest, cardName.StatusCode);

        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest(tooLong, "192.168.1.90"));
        Assert.Equal(HttpStatusCode.BadRequest, device.StatusCode);

        var host = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("控制器", new string('h', 256)));
        Assert.Equal(HttpStatusCode.BadRequest, host.StatusCode);

        var group = await client.PostAsJsonAsync(
            "/api/access/time-groups",
            new ApiEndpoints.AccessNameRequest(tooLong));
        Assert.Equal(HttpStatusCode.BadRequest, group.StatusCode);

        var zone = await client.PostAsJsonAsync(
            "/api/access/timezones",
            new ApiEndpoints.AccessNameRequest(tooLong));
        Assert.Equal(HttpStatusCode.BadRequest, zone.StatusCode);

        var deviceCreated = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("控制器", "192.168.1.91"));
        var deviceId = (await deviceCreated.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 1, tooLong));
        Assert.Equal(HttpStatusCode.BadRequest, door.StatusCode);
    }

    [Fact]
    public async Task ApiTextLimits_RejectOverlongStringsOnNonAccessEndpoints()
    {
        using var client = Client();
        var overlong = new string('n', 201);

        var badRule = await client.PostAsJsonAsync(
            "/api/alert-rules",
            new ApiEndpoints.AlertRuleRequest(overlong, "motion", null, null, null, null, 0, 0));
        Assert.Equal(HttpStatusCode.BadRequest, badRule.StatusCode);

        var badDevice = await client.PostAsJsonAsync(
            "/api/devices",
            new { name = overlong, ip = "192.168.1.99", port = 80 });
        Assert.Equal(HttpStatusCode.BadRequest, badDevice.StatusCode);

        var badPatrol = await client.PostAsJsonAsync(
            "/api/patrols",
            new ApiEndpoints.PatrolUpsertRequest(overlong, 1, true, "00:00", "23:59", null));
        Assert.Equal(HttpStatusCode.BadRequest, badPatrol.StatusCode);

        // 剛好在上限內要能建立（200 個字元）。
        var okRule = await client.PostAsJsonAsync(
            "/api/alert-rules",
            new ApiEndpoints.AlertRuleRequest(new string('n', 200), "motion", null, null, null, null, 0, 0));
        Assert.True(
            okRule.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK,
            $"200 字元的名稱應被接受，實得 {(int)okRule.StatusCode}");
    }

    [Fact]
    public void ApiTextLimits_PickLimitByPropertyName()
    {
        Assert.Equal(ApiTextLimitFilter.MaxName, ApiTextLimitFilter.LimitFor("Name"));
        Assert.Equal(ApiTextLimitFilter.MaxName, ApiTextLimitFilter.LimitFor("DisplayName"));
        Assert.Equal(ApiTextLimitFilter.MaxUrl, ApiTextLimitFilter.LimitFor("BaseUrl"));
        Assert.Equal(ApiTextLimitFilter.MaxUrl, ApiTextLimitFilter.LimitFor("ResourcePath"));
        Assert.Equal(ApiTextLimitFilter.MaxSecret, ApiTextLimitFilter.LimitFor("ApiKey"));
        Assert.Equal(ApiTextLimitFilter.MaxSecret, ApiTextLimitFilter.LimitFor("Password"));
        Assert.Equal(ApiTextLimitFilter.MaxText, ApiTextLimitFilter.LimitFor("Note"));
        Assert.Equal(ApiTextLimitFilter.MaxDefault, ApiTextLimitFilter.LimitFor("Keyword"));
    }

    [Fact]
    public async Task Audit_CentralNodes_WriteAudit()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/central/nodes",
            new ApiEndpoints.CentralNodeUpsertRequest("子站A", "http://10.0.0.9:5080", "secret-key", true));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var nodeId = (await ReadAsync<ApiEndpoints.CentralNodeStatusResponse>(created)).Id;

        var updated = await client.PutAsJsonAsync(
            $"/api/central/nodes/{nodeId}",
            new ApiEndpoints.CentralNodeUpdateRequest("子站A改", null, "new-key", false));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var deleted = await client.DeleteAsync($"/api/central/nodes/{nodeId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=config&limit=500");
        Assert.Contains(audit!.Items, i => i.Action == "central.node.create" && i.TargetId == nodeId && i.TargetType == "central_node");
        Assert.Contains(audit.Items, i => i.Action == "central.node.update" && i.TargetId == nodeId && i.Detail != null && i.Detail.Contains("key=set", StringComparison.Ordinal));
        Assert.Contains(audit.Items, i => i.Action == "central.node.delete" && i.TargetId == nodeId);

        // 金鑰永遠不進稽核 detail。
        Assert.DoesNotContain(audit.Items, i => i.Detail != null && i.Detail.Contains("secret-key", StringComparison.Ordinal));
        Assert.DoesNotContain(audit.Items, i => i.Detail != null && i.Detail.Contains("new-key", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Audit_AlarmBoard_WriteAlarmCategoryAudit()
    {
        using var client = Client();
        var events = Service<AlarmEventRepository>();
        var eventId = events.Insert(1, "motion", DateTime.UtcNow.AddMinutes(-30), null, "§139 稽核測試");

        var triage = await client.PutAsJsonAsync(
            $"/api/alarm-board/{eventId}/triage",
            new ApiEndpoints.TriageRequest("high", null, "op1"));
        Assert.Equal(HttpStatusCode.OK, triage.StatusCode);

        var disposition = await client.PutAsJsonAsync(
            $"/api/alarm-board/{eventId}/disposition",
            new ApiEndpoints.DispositionRequest("actioned", "op1", "已到場"));
        Assert.Equal(HttpStatusCode.OK, disposition.StatusCode);

        var ack = await client.PutAsync(
            $"/api/alarm-board/{eventId}/ack",
            new StringContent("{\"acknowledged\":true}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, ack.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=alarm&limit=500");
        Assert.All(audit!.Items, i => Assert.Equal(AuditCategories.Alarm, i.Category));
        Assert.Contains(audit.Items, i => i.Action == "alarm.triage" && i.TargetId == eventId);
        Assert.Contains(audit.Items, i => i.Action == "alarm.disposition" && i.TargetId == eventId);
        Assert.Contains(audit.Items, i => i.Action == "alarm.ack" && i.TargetId == eventId);
    }

    [Fact]
    public async Task Audit_List_FiltersByCategory()
    {
        var audit = Service<AuditLogRepository>();
        audit.Record("tester", "access.test.auditfilter", AuditCategories.Access, "access_door", 1, "detail-access");
        audit.Record("tester", "config.test.auditfilter", AuditCategories.Config, "config", null, "detail-config");
        using var client = Client();

        var access = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.All(access!.Items, i => Assert.Equal("access", i.Category));
        Assert.Contains(access.Items, i => i.Action == "access.test.auditfilter" && i.TargetType == "access_door" && i.Detail == "detail-access");
        Assert.DoesNotContain(access.Items, i => i.Action == "config.test.auditfilter");

        var config = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=config&limit=500");
        Assert.All(config!.Items, i => Assert.Equal("config", i.Category));
        Assert.Contains(config.Items, i => i.Action == "config.test.auditfilter");
        Assert.DoesNotContain(config.Items, i => i.Action == "access.test.auditfilter");
    }

    [Fact]
    public async Task Access_DoorLinks_ListIncludesDoorNames()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("連動名稱門禁", "192.168.1.81");
        var doorA = doors.Add(deviceId, 1, "前門");
        var doorB = doors.Add(deviceId, 2, "後門");
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/door-links",
            new ApiEndpoints.AccessDoorLinkRequest(doorA, doorB, "unlock"));
        var linkId = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorLinkBody>>("/api/access/door-links");
        var link = list!.Single(l => l.Id == linkId);
        Assert.Equal("前門", link.SourceName);
        Assert.Equal("後門", link.TargetName);
        Assert.Equal("unlock", link.Mode);
    }

    [Fact]
    public async Task Access_DecodePreview_DecodesSyntheticRecord()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new ApiEndpoints.AccessDecodeRequest(Raw: "ABCDEFG695L"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDecodeResponse>(response);
        var item = Assert.Single(body.Items);
        Assert.Equal("ABCDEFG", item.Prefix);
        Assert.Equal("695L", item.Payload);
        Assert.Equal("695", item.Marker);
        Assert.Equal("L", item.TypeCode);
        Assert.Equal(1000, item.CapacityCode);
        Assert.Equal("ok", item.Reason);
        Assert.Equal("41 42 43 44 45 46 47 36 39 35 4C", item.RawHex);
        Assert.False(item.Parsed);
    }

    [Fact]
    public async Task Access_DecodePreview_AcceptsArrayAndReportsReasons()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new ApiEndpoints.AccessDecodeRequest(Raws: ["T\u000400", "ABCDEFGXYZ", "ABC"]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDecodeResponse>(response);
        Assert.Equal(3, body.Items.Count);
        Assert.Equal("frame:0x04", body.Items[0].Reason);
        Assert.Equal("no-marker", body.Items[1].Reason);
        Assert.Equal("too-short", body.Items[2].Reason);
    }

    [Fact]
    public async Task Access_DecodePreview_RejectsTooManyAndTooLong()
    {
        using var client = Client();

        var tooMany = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new ApiEndpoints.AccessDecodeRequest(Raws: Enumerable.Repeat("ABCDEFG695L", 201).ToList()));
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);

        var tooLong = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new ApiEndpoints.AccessDecodeRequest(Raw: new string('A', 4097)));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Access_DecodePreview_ToleratesNullElementInArray()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new ApiEndpoints.AccessDecodeRequest(Raws: [null!, "ABCDEFG695L"]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDecodeResponse>(response);
        Assert.Equal(2, body.Items.Count);
        Assert.Equal("empty", body.Items[0].Reason);
        Assert.Equal("ok", body.Items[1].Reason);
    }

    [Fact]
    public async Task Access_DecodePreview_EmptyRequestReturns400()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new ApiEndpoints.AccessDecodeRequest());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void Access_DecodePreview_IsViewerSafeMutation()
    {
        Assert.True(WebRbac.IsViewerSafeMutation("POST", "/api/access/decode-preview"));
    }

    [Fact]
    public async Task Access_DoorTimeSync_AlignsAndLists()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("十一樓門禁", "127.0.0.1", 1);
        var doorId = doors.Add(deviceId, 1, "前門");
        using var client = Client();

        var initial = await ReadAsync<ApiEndpoints.AccessDoorTimeResponse>(
            await client.GetAsync($"/api/access/doors/{doorId}/time"));
        Assert.Equal(doorId, initial.DoorId);
        Assert.Equal(0, initial.OffsetSeconds);
        Assert.Null(initial.LastTimeSyncUtc);
        Assert.Equal(initial.HostUtc, initial.DeviceUtc);

        // 對時並校正偏移：刷卡機時間 = 主機 + 30 秒。
        var synced = await client.PostAsJsonAsync(
            $"/api/access/doors/{doorId}/time-sync",
            new { offsetSeconds = 30 });
        Assert.Equal(HttpStatusCode.OK, synced.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDoorTimeResponse>(synced);
        Assert.Equal(30, body.OffsetSeconds);
        Assert.NotNull(body.LastTimeSyncUtc);
        var host = DateTime.Parse(body.HostUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        var device = DateTime.Parse(body.DeviceUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        Assert.Equal(30, (device - host).TotalSeconds);

        // 不帶偏移的對時沿用目前偏移。
        var again = await ReadAsync<ApiEndpoints.AccessDoorTimeResponse>(
            await client.PostAsJsonAsync($"/api/access/doors/{doorId}/time-sync", new { }));
        Assert.Equal(30, again.OffsetSeconds);
        Assert.NotNull(again.LastTimeSyncUtc);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/access/doors/{doorId}/time-sync", new { offsetSeconds = 90_000 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/api/access/doors/999999/time-sync", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/access/doors/999999/time")).StatusCode);

        // 門設定 PATCH 也可直接改偏移（並回傳在門清單）。
        var patched = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new { name = "前門", clockOffsetSeconds = -15 });
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(-15, (await ReadAsync<ApiEndpoints.AccessDoorBody>(patched)).ClockOffsetSeconds);
        var listed = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        Assert.Equal(-15, listed!.Single(d => d.Id == doorId).ClockOffsetSeconds);

        // 全體對時與一覽。
        var all = await ReadAsync<ApiEndpoints.AccessTimeSyncAllResponse>(
            await client.PostAsync("/api/access/time-sync", null));
        Assert.True(all.Doors >= 1);
        var times = await ReadAsync<List<ApiEndpoints.AccessDoorTimeResponse>>(
            await client.GetAsync("/api/access/time-sync"));
        var row = times.Single(t => t.DoorId == doorId);
        Assert.Equal(-15, row.OffsetSeconds);
        Assert.NotNull(row.LastTimeSyncUtc);
    }

    [Fact]
    public async Task Access_Cards_ExpiryStateAndWarnDaysSetting()
    {
        using var client = Client();
        var now = DateTime.UtcNow;
        var expiredId = (await ReadAsync<LongIdBody>(await client.PostAsJsonAsync(
            "/api/access/cards",
            new ApiEndpoints.AccessCardRequest("00044441", "已過期", null, now.AddDays(-1))))).Id;
        var expiringId = (await ReadAsync<LongIdBody>(await client.PostAsJsonAsync(
            "/api/access/cards",
            new ApiEndpoints.AccessCardRequest("00044442", "快到期", null, now.AddDays(3))))).Id;
        var laterId = (await ReadAsync<LongIdBody>(await client.PostAsJsonAsync(
            "/api/access/cards",
            new ApiEndpoints.AccessCardRequest("00044443", "還很久", null, now.AddDays(30))))).Id;
        try
        {
            // 預設提醒 7 天：已過期／即將到期／正常各自標示，剩餘天數只有前兩者才有。
            var cards = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardBody>>("/api/access/cards") ?? [];
            var expired = cards.Single(c => c.Id == expiredId);
            Assert.Equal("expired", expired.ExpiryState);
            Assert.True(expired.ExpiryDaysLeft < 0);
            var expiring = cards.Single(c => c.Id == expiringId);
            Assert.Equal("expiring", expiring.ExpiryState);
            Assert.InRange(expiring.ExpiryDaysLeft ?? 0, 2, 3);
            var later = cards.Single(c => c.Id == laterId);
            Assert.Equal("none", later.ExpiryState);
            Assert.Null(later.ExpiryDaysLeft);

            // 設定鍵改 30 天：30 天後到期的卡也變即將到期，並反映在 /api/config。
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PutAsJsonAsync("/api/config", new { accessCardExpiryDays = 0 })).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PutAsJsonAsync("/api/config", new { accessCardExpiryDays = 366 })).StatusCode);
            var put = await client.PutAsJsonAsync("/api/config", new { accessCardExpiryDays = 30 });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal(30, (await ReadAsync<ConfigBody2>(await client.GetAsync("/api/config"))).AccessCardExpiryDays);

            var afterSetting = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardBody>>("/api/access/cards") ?? [];
            var laterNow = afterSetting.Single(c => c.Id == laterId);
            Assert.Equal("expiring", laterNow.ExpiryState);
            Assert.InRange(laterNow.ExpiryDaysLeft ?? 0, 29, 30);

            // PATCH 回應也帶到期狀態（停用後不再回報）。
            var disabled = await ReadAsync<ApiEndpoints.AccessCardBody>(
                await client.PatchAsJsonAsync($"/api/access/cards/{expiringId}", new { enabled = false }));
            Assert.Equal("none", disabled.ExpiryState);
            Assert.Null(disabled.ExpiryDaysLeft);
        }
        finally
        {
            // 共用同一個測試 DB：清掉測試卡並把設定改回預設 7 天。
            await client.PutAsJsonAsync("/api/config", new { accessCardExpiryDays = 7 });
            foreach (var id in new[] { expiredId, expiringId, laterId })
            {
                await client.DeleteAsync($"/api/access/cards/{id}");
            }
        }
    }

    [Fact]
    public async Task Access_Cards_UpdateKeepsUnsetFieldsAndRejectsConflicts()
    {
        using var client = Client();
        var created = await client.PostAsJsonAsync(
            "/api/access/cards",
            new ApiEndpoints.AccessCardRequest("00022222", "原姓名", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await ReadAsync<LongIdBody>(created)).Id;
        await client.PostAsJsonAsync("/api/access/cards", new ApiEndpoints.AccessCardRequest("00033333", "另一張"));

        // 只改姓名：卡號、有效期、啟用沿用原值。
        var renamed = await client.PatchAsJsonAsync($"/api/access/cards/{id}", new { name = "新姓名" });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var afterRename = await ReadAsync<ApiEndpoints.AccessCardBody>(renamed);
        Assert.Equal("00022222", afterRename.CardNo);
        Assert.Equal("新姓名", afterRename.Name);
        Assert.Equal("2026-01-01T00:00:00.000Z", afterRename.ValidFromUtc);
        Assert.Equal("2026-12-31T00:00:00.000Z", afterRename.ValidToUtc);
        Assert.True(afterRename.Enabled);

        // 改卡號＋停用＋清空有效迄（空字串＝清空、有效起仍沿用）。
        var updated = await client.PatchAsJsonAsync(
            $"/api/access/cards/{id}",
            new { cardNo = "00022223", enabled = false, validToUtc = "" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var afterUpdate = await ReadAsync<ApiEndpoints.AccessCardBody>(updated);
        Assert.Equal("00022223", afterUpdate.CardNo);
        Assert.Equal("新姓名", afterUpdate.Name);
        Assert.NotNull(afterUpdate.ValidFromUtc);
        Assert.Null(afterUpdate.ValidToUtc);
        Assert.False(afterUpdate.Enabled);

        // 重複卡號 → 409；空白卡號 → 400；迄早於起 → 400；日期格式錯 → 400；未知卡號 → 404。
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PatchAsJsonAsync($"/api/access/cards/{id}", new { cardNo = "00033333" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/api/access/cards/{id}", new { cardNo = "   " })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/api/access/cards/{id}", new { validToUtc = "2025-12-31T00:00:00Z" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/api/access/cards/{id}", new { validFromUtc = "not-a-date" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync("/api/access/cards/999999", new { name = "x" })).StatusCode);

        // 清掉測試建立的卡（共用同一個測試 DB）。
        await client.DeleteAsync($"/api/access/cards/{id}");
        var other = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardBody>>("/api/access/cards");
        var otherId = other!.Single(c => c.CardNo == "00033333").Id;
        await client.DeleteAsync($"/api/access/cards/{otherId}");
    }

    [Fact]
    public async Task Access_DoorAutoOpen_SettingAndActive()
    {
        var devices = Service<AccessDeviceRepository>();
        var time = Service<AccessTimeRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("自動開門控制器", "127.0.0.1", 1);
        var zoneId = time.AddTimezone("全天時段");
        time.SetSegments(zoneId, [new AccessTimeWindow(0x7F, 0, 1440)]);
        var groupId = time.AddGroup("全天自動開門");
        time.AddZoneToGroup(groupId, zoneId);
        long? doorId = null;
        try
        {
            using var client = Client();

            // 建立門時直接綁自動開門群組 → 清單顯示群組與此刻活動中（全天時段）。
            var created = await client.PostAsJsonAsync(
                "/api/access/doors",
                new { deviceId, address = 7, name = "自動門", autoOpenGroupId = groupId });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            doorId = (await ReadAsync<LongIdBody>(created)).Id;

            var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors") ?? [];
            var door = list.Single(d => d.Id == doorId);
            Assert.Equal(groupId, door.AutoOpenGroupId);
            Assert.Null(door.AutoOpenLastSlotUtc);
            Assert.True(door.AutoOpenActive);

            // 未知群組 → 400（PATCH 與建立都擋）。
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { autoOpenGroupId = 999999 })).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/doors", new { deviceId, address = 8, name = "壞門", autoOpenGroupId = 999999 })).StatusCode);

            // 省略 autoOpenGroupId → 保留；0 → 清除（不再活動中）。
            var kept = await ReadAsync<ApiEndpoints.AccessDoorBody>(
                await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { name = "自動門2" }));
            Assert.Equal(groupId, kept.AutoOpenGroupId);
            Assert.True(kept.AutoOpenActive);

            var cleared = await ReadAsync<ApiEndpoints.AccessDoorBody>(
                await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { autoOpenGroupId = 0 }));
            Assert.Null(cleared.AutoOpenGroupId);
            Assert.False(cleared.AutoOpenActive);

            // 再綁回群組（PATCH 設定）。
            var rebound = await ReadAsync<ApiEndpoints.AccessDoorBody>(
                await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { autoOpenGroupId = groupId }));
            Assert.Equal(groupId, rebound.AutoOpenGroupId);
            Assert.True(rebound.AutoOpenActive);

            // 門倉儲記錄觸發時段後，清單帶回 AutoOpenLastSlotUtc。
            var slot = DateTime.UtcNow.Date;
            doors.MarkAutoOpenTriggered(doorId.Value, slot);
            var afterTrigger = (await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors") ?? [])
                .Single(d => d.Id == doorId);
            Assert.Equal(SqliteStore.Iso(slot), afterTrigger.AutoOpenLastSlotUtc);
        }
        finally
        {
            if (doorId is { } id)
            {
                doors.Delete(id);
            }

            devices.Delete(deviceId);
        }
    }

    [Fact]
    public async Task Access_EmergencyRelease_TriggerListAndRelease()
    {
        // 共用同一個測試 DB：只對自己建立的互鎖門組觸發（scope=group），
        // 避免 scope=all 去開到其他測試留下的門（數量與連線結果都不確定）。
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var interlock = Service<AccessInterlockRepository>();
        var releases = Service<AccessEmergencyRepository>();
        var audit = Service<AuditLogRepository>();
        var alarmEvents = Service<AlarmEventRepository>();
        var deviceId = devices.Add("緊急全開控制器", "127.0.0.1", 1, timeoutMs: 200);
        var doorA = doors.Add(deviceId, 1, "逃生門A");
        var doorB = doors.Add(deviceId, 2, "逃生門B");
        var doorDisabled = doors.Add(deviceId, 3, "停用門", enabled: false);
        var groupId = interlock.AddGroup("逃生門組");
        interlock.AddDoor(groupId, doorA);
        interlock.AddDoor(groupId, doorDisabled);
        using var client = Client();
        try
        {
            var started = DateTime.UtcNow.AddSeconds(-1);

            // 指定互鎖門組：群組內只有 doorA 啟用（停用門不算；控制器未開 → failed=1）。
            var trigger = await client.PostAsJsonAsync("/api/access/emergency", new { scope = "group", groupId });
            Assert.Equal(HttpStatusCode.OK, trigger.StatusCode);
            var body = await ReadAsync<ApiEndpoints.AccessEmergencyResponse>(trigger);
            Assert.False(body.AlreadyActive);
            Assert.Equal("group", body.Scope);
            Assert.Equal(groupId, body.GroupId);
            Assert.Equal(1, body.Doors);
            Assert.Equal(0, body.Opened);
            Assert.Equal(1, body.Failed);

            // 同範圍再觸發：已作用中、不重送。
            var again = await ReadAsync<ApiEndpoints.AccessEmergencyResponse>(
                await client.PostAsJsonAsync("/api/access/emergency", new { scope = "group", groupId }));
            Assert.True(again.AlreadyActive);
            Assert.Equal(body.ReleaseId, again.ReleaseId);
            Assert.Equal(0, again.Doors);

            // 作用中清單。
            var active = await client.GetFromJsonAsync<List<ApiEndpoints.AccessEmergencyReleaseBody>>("/api/access/emergency") ?? [];
            var row = active.Single(r => r.Id == body.ReleaseId);
            Assert.Equal("group", row.Scope);
            Assert.Equal(groupId, row.GroupId);
            Assert.Equal("api", row.Source);

            // 事件中心與稽核。
            var events = alarmEvents.ListByRange(null, started, DateTime.UtcNow.AddSeconds(1));
            Assert.Contains(events, e => e.EventType == "access_emergency_release" && e.Detail!.Contains($"releaseId={body.ReleaseId}"));
            Assert.Contains(audit.List(new AuditLogQuery { Action = "access.emergency.trigger" }), a => a.TargetId == body.ReleaseId);

            // 只解除指定那一筆。
            var releaseOne = await ReadAsync<ApiEndpoints.AccessEmergencyReleaseResponse>(
                await client.PostAsJsonAsync("/api/access/emergency/release", new { releaseId = body.ReleaseId }));
            Assert.Equal(1, releaseOne.Released);
            var afterRelease = await client.GetFromJsonAsync<List<ApiEndpoints.AccessEmergencyReleaseBody>>("/api/access/emergency") ?? [];
            Assert.DoesNotContain(afterRelease, r => r.Id == body.ReleaseId);
            Assert.Contains(
                alarmEvents.ListByRange(null, started, DateTime.UtcNow.AddSeconds(1)),
                e => e.EventType == "access_emergency_clear");
            Assert.Contains(audit.List(new AuditLogQuery { Action = "access.emergency.release" }), a => a.Detail!.Contains("released=1"));

            // 解除後可再觸發（新紀錄），且不給 releaseId 可解除全部作用中。
            var retrigger = await ReadAsync<ApiEndpoints.AccessEmergencyResponse>(
                await client.PostAsJsonAsync("/api/access/emergency", new { scope = "group", groupId }));
            Assert.False(retrigger.AlreadyActive);
            Assert.NotEqual(body.ReleaseId, retrigger.ReleaseId);
            var releaseAll = await ReadAsync<ApiEndpoints.AccessEmergencyReleaseResponse>(
                await client.PostAsJsonAsync("/api/access/emergency/release", new { }));
            Assert.Equal(1, releaseAll.Released);
            var finalActive = await client.GetFromJsonAsync<List<ApiEndpoints.AccessEmergencyReleaseBody>>("/api/access/emergency") ?? [];
            Assert.DoesNotContain(finalActive, r => r.Id == retrigger.ReleaseId);

            // 無效範圍與未知群組 → 400。
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/emergency", new { scope = "doors" })).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/emergency", new { scope = "group", groupId = 999999 })).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/emergency", new { scope = "group" })).StatusCode);
        }
        finally
        {
            releases.ReleaseActive(null, DateTime.UtcNow);
            interlock.DeleteGroup(groupId);
            doors.Delete(doorA);
            doors.Delete(doorB);
            doors.Delete(doorDisabled);
            devices.Delete(deviceId);
        }
    }

    [Fact]
    public async Task Access_TimeGroupsAndTimezones_DeleteGuards()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var time = Service<AccessTimeRepository>();
        var audit = Service<AuditLogRepository>();
        var zoneId = time.AddTimezone("刪除測試時段");
        var groupId = time.AddGroup("刪除測試群組");
        time.AddZoneToGroup(groupId, zoneId);
        long? deviceId = null;
        long? doorId = null;
        try
        {
            using var client = Client();

            // 時段仍被群組引用 → 409；群組刪掉後時段才刪得掉（刪除寫稽核）。
            Assert.Equal(
                HttpStatusCode.Conflict,
                (await client.DeleteAsync($"/api/access/timezones/{zoneId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/access/time-groups/{groupId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/access/time-groups/{groupId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/access/timezones/{zoneId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/access/timezones/{zoneId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/access/time-groups/999999")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/access/timezones/999999")).StatusCode);
            Assert.Contains(audit.List(new AuditLogQuery { Action = "access.timegroup.delete" }), a => a.TargetId == groupId);
            Assert.Contains(audit.List(new AuditLogQuery { Action = "access.timezone.delete" }), a => a.TargetId == zoneId);

            // 群組被門的三種綁定（時段群組／不管制時段／自動開門）引用時都拒絕，解除後才刪得掉。
            zoneId = time.AddTimezone("刪除測試時段2");
            groupId = time.AddGroup("刪除測試群組2");
            time.AddZoneToGroup(groupId, zoneId);
            deviceId = devices.Add("刪除測試控制器", "127.0.0.1", 1, timeoutMs: 200);
            doorId = doors.Add(deviceId.Value, 1, "刪除測試門");

            var bindTime = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { name = "刪除測試門", timeGroupId = groupId });
            Assert.Equal(HttpStatusCode.OK, bindTime.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/access/time-groups/{groupId}")).StatusCode);

            var bindFree = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { name = "刪除測試門", freeAccessGroupId = groupId });
            Assert.Equal(HttpStatusCode.OK, bindFree.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/access/time-groups/{groupId}")).StatusCode);

            var bindAuto = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { name = "刪除測試門", autoOpenGroupId = groupId });
            Assert.Equal(HttpStatusCode.OK, bindAuto.StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/access/time-groups/{groupId}")).StatusCode);

            var unbind = await client.PatchAsJsonAsync(
                $"/api/access/doors/{doorId}",
                new { name = "刪除測試門", timeGroupId = (long?)null, freeAccessGroupId = (long?)null, autoOpenGroupId = 0 });
            Assert.Equal(HttpStatusCode.OK, unbind.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/access/time-groups/{groupId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/access/timezones/{zoneId}")).StatusCode);
        }
        finally
        {
            if (doorId is { } d)
            {
                doors.Delete(d);
            }

            if (deviceId is { } dev)
            {
                devices.Delete(dev);
            }

            if (time.ListGroups().Any(g => g.Id == groupId))
            {
                time.DeleteGroup(groupId);
            }

            if (time.ListTimezones().Any(z => z.Id == zoneId))
            {
                time.DeleteTimezone(zoneId);
            }
        }
    }

    [Fact]
    public async Task Access_Cards_ImportCsv()
    {
        using var client = Client();
        await client.PostAsJsonAsync("/api/access/cards", new ApiEndpoints.AccessCardRequest("00066666", "既有卡"));
        try
        {
            var csv = string.Join(
                "\n",
                "卡號,姓名,有效起,有效迄,啟用",
                "00066661,匯入一,2026-01-01,2026-12-31,1",
                "00066662,匯入二,,,0",
                "00066663",
                "00066666,重複卡,,,1",
                "00066664,壞日期,2026-13-99,,1",
                "00066665,壞啟用,,,maybe");

            var resp = await client.PostAsJsonAsync("/api/access/cards/import", new { csv });
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var body = await ReadAsync<ApiEndpoints.AccessCardImportResponse>(resp);
            Assert.Equal(3, body.Imported);
            Assert.Equal(3, body.Failed);
            Assert.Equal(3, body.Errors.Count);
            var dup = body.Errors.Single(e => e.Line == 5);
            Assert.Equal("00066666", dup.CardNo);
            Assert.Contains("卡號已存在", dup.Error);
            Assert.Equal(6, body.Errors.Single(e => e.CardNo == "00066664").Line);
            Assert.Contains("日期格式不正確", body.Errors.Single(e => e.CardNo == "00066664").Error);
            Assert.Equal(7, body.Errors.Single(e => e.CardNo == "00066665").Line);

            // 新匯入的卡真的在清單裡（有效迄與停用狀態有存進去）。
            var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessCardBody>>("/api/access/cards") ?? [];
            var imported = list.Single(c => c.CardNo == "00066661");
            Assert.Equal("匯入一", imported.Name);
            Assert.Equal("2026-01-01T00:00:00.000Z", imported.ValidFromUtc);
            Assert.Equal("2026-12-31T00:00:00.000Z", imported.ValidToUtc);
            Assert.True(imported.Enabled);
            Assert.False(list.Single(c => c.CardNo == "00066662").Enabled);
            Assert.Equal(string.Empty, list.Single(c => c.CardNo == "00066663").Name);

            // 稽核。
            var audit = Service<AuditLogRepository>();
            Assert.Contains(
                audit.List(new AuditLogQuery { Action = "access.card.import" }),
                a => a.Detail!.Contains("imported=3") && a.Detail.Contains("failed=3"));

            // 上限：字元數與列數超過 → 400（不寫任何卡）。
            // 預設字串上限（1000 字元）不該擋住正常的批次匯入：1500 字元以上的 CSV 要能匯入。
            var largeCsv = string.Join(
                "\n",
                Enumerable.Range(1, 30).Select(i => $"000777{i:00},批次匯入{i:00},2026-01-01,2026-12-31,1"));
            Assert.True(largeCsv.Length > 1000);
            var largeResp = await ReadAsync<ApiEndpoints.AccessCardImportResponse>(
                await client.PostAsJsonAsync("/api/access/cards/import", new { csv = largeCsv }));
            Assert.Equal(30, largeResp.Imported);
            Assert.Equal(0, largeResp.Failed);

            // 上限：字元數與列數超過 → 400（不寫任何卡）。
            var tooLong = new string('x', AccessCardCsv.MaxChars + 1);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/cards/import", new { csv = tooLong })).StatusCode);
            var tooManyRows = string.Join(
                "\n",
                Enumerable.Range(1, AccessCardCsv.MaxRows + 1).Select(i => $"8{i:0000000}"));
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/cards/import", new { csv = tooManyRows })).StatusCode);

            // 空 CSV：0 筆、無錯誤。
            var empty = await ReadAsync<ApiEndpoints.AccessCardImportResponse>(
                await client.PostAsJsonAsync("/api/access/cards/import", new { csv = string.Empty }));
            Assert.Equal(0, empty.Imported);
            Assert.Equal(0, empty.Failed);
        }
        finally
        {
            var cards = Service<AccessCardRepository>();
            var cleanupNumbers = new List<string> { "00066661", "00066662", "00066663", "00066666" };
            cleanupNumbers.AddRange(Enumerable.Range(1, 30).Select(i => $"000777{i:00}"));
            foreach (var cardNo in cleanupNumbers)
            {
                var card = cards.FindByCardNo(cardNo);
                if (card is not null)
                {
                    cards.Delete(card.Id);
                }
            }
        }
    }

    [Fact]
    public async Task Config_AccessTimeSyncSettingsRoundTrip()
    {
        using var client = Client();
        try
        {
            var defaults = await ReadAsync<ApiEndpoints.ConfigResponse>(await client.GetAsync("/api/config"));
            Assert.False(defaults.AccessTimeSyncEnabled);
            Assert.Equal(24, defaults.AccessTimeSyncIntervalHours);
            Assert.Equal(300, defaults.AccessTimeSyncMaxOffsetSeconds);

            var put = await client.PutAsJsonAsync(
                "/api/config",
                new { accessTimeSyncEnabled = true, accessTimeSyncIntervalHours = 12, accessTimeSyncMaxOffsetSeconds = 120 });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var updated = await ReadAsync<ApiEndpoints.ConfigResponse>(await client.GetAsync("/api/config"));
            Assert.True(updated.AccessTimeSyncEnabled);
            Assert.Equal(12, updated.AccessTimeSyncIntervalHours);
            Assert.Equal(120, updated.AccessTimeSyncMaxOffsetSeconds);

            // 超界 → 400，且不改動原值。
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
                "/api/config", new { accessTimeSyncIntervalHours = 0 })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
                "/api/config", new { accessTimeSyncIntervalHours = 169 })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
                "/api/config", new { accessTimeSyncMaxOffsetSeconds = 0 })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
                "/api/config", new { accessTimeSyncMaxOffsetSeconds = 86401 })).StatusCode);
            var afterBad = await ReadAsync<ApiEndpoints.ConfigResponse>(await client.GetAsync("/api/config"));
            Assert.Equal(12, afterBad.AccessTimeSyncIntervalHours);
            Assert.Equal(120, afterBad.AccessTimeSyncMaxOffsetSeconds);
        }
        finally
        {
            await client.PutAsJsonAsync(
                "/api/config",
                new { accessTimeSyncEnabled = false, accessTimeSyncIntervalHours = 24, accessTimeSyncMaxOffsetSeconds = 300 });
        }
    }

    [Fact]
    public async Task Access_DeniedNotify_SettingAndIngest()
    {
        using var client = Client();
        var alarmEvents = Service<AlarmEventRepository>();
        var started = DateTime.UtcNow.AddSeconds(-1);
        // 只認自己用的門（doorId=777）：其他測試類別可能同時匯入門禁事件。
        List<AlarmEventRecord> Mine() => alarmEvents
            .ListByRange(null, started, DateTime.UtcNow.AddSeconds(2))
            .Where(e => e.EventType == "access_denied" && e.Detail!.Contains("doorId=777"))
            .ToList();
        try
        {
            // 預設關閉。
            Assert.False((await ReadAsync<ConfigBody2>(await client.GetAsync("/api/config"))).AccessDeniedNotify);

            // 開啟後，新插入的被拒事件 → 寫 access_denied 事件。
            var put = await client.PutAsJsonAsync("/api/config", new { accessDeniedNotify = true });
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.True((await ReadAsync<ConfigBody2>(await client.GetAsync("/api/config"))).AccessDeniedNotify);

            var now = DateTime.UtcNow;
            var denied = new ApiEndpoints.DoorEventRequest(1, 777, "CARD-DENY-1", "In", false, "unknown-card", now);
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/door/events", denied)).StatusCode);
            var evt = Assert.Single(Mine());
            Assert.Contains("kind=denied", evt.Detail);
            Assert.Contains("cardId=CARD-DENY-1", evt.Detail);
            Assert.Contains("direction=In", evt.Detail);
            Assert.Contains("reason=unknown-card", evt.Detail);

            // 同一卡同一門在節流窗內（不同方向 → 不是 door_events 去重）不再寫事件。
            var second = new ApiEndpoints.DoorEventRequest(1, 777, "CARD-DENY-1", "Out", false, "unknown-card", now.AddSeconds(1));
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/door/events", second)).StatusCode);
            Assert.Single(Mine());

            // 放行事件不寫 access_denied。
            var granted = new ApiEndpoints.DoorEventRequest(1, 777, "CARD-OK-1", "In", true, "ok", now);
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/door/events", granted)).StatusCode);
            Assert.Single(Mine());

            // 關閉後新的被拒事件不再寫。
            await client.PutAsJsonAsync("/api/config", new { accessDeniedNotify = false });
            var offDenied = new ApiEndpoints.DoorEventRequest(1, 777, "CARD-DENY-2", "In", false, "unknown-card", now.AddSeconds(2));
            Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/door/events", offDenied)).StatusCode);
            Assert.Single(Mine());
        }
        finally
        {
            await client.PutAsJsonAsync("/api/config", new { accessDeniedNotify = false });
        }
    }

    [Fact]
    public async Task Access_EvaluateAntiPassbackAndRepeatCard()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var cards = Service<AccessCardRepository>();
        var deviceId = devices.Add("進出狀態控制器", "127.0.0.1", 1, timeoutMs: 200);
        var door1 = doors.Add(deviceId, 1, "入口門");
        var door2 = doors.Add(deviceId, 2, "出口門");
        var cardId = cards.Add("CARD-AP-1", "測試卡");
        var repeatCardId = cards.Add("CARD-RP-1", "重複卡");
        var t0 = new DateTime(2026, 12, 27, 14, 0, 0, DateTimeKind.Utc);
        using var client = Client();
        try
        {
            // 單門一進一出（先不開重複讀卡）。
            var patched = await ReadAsync<ApiEndpoints.AccessDoorBody>(
                await client.PatchAsJsonAsync($"/api/access/doors/{door1}", new { name = "入口門", compareCard = true, antiPassbackMode = "single", repeatCardSeconds = 0 }));
            Assert.Equal("single", patched.AntiPassbackMode);
            Assert.Equal(0, patched.RepeatCardSeconds);

            async Task<ApiEndpoints.AccessEvaluateResponse> Eval(long doorId, string cardNo, DateTime atUtc, string? direction, bool record)
            {
                var resp = await client.PostAsJsonAsync(
                    "/api/access/evaluate",
                    new { doorId, cardNo, atUtc, direction, record });
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                return await ReadAsync<ApiEndpoints.AccessEvaluateResponse>(resp);
            }

            var first = await Eval(door1, "CARD-AP-1", t0, "In", true);
            Assert.True(first.Granted);
            Assert.True(first.Recorded);
            Assert.Equal("ok", first.ReasonCode);

            var sameDirection = await Eval(door1, "CARD-AP-1", t0.AddSeconds(5), "In", false);
            Assert.False(sameDirection.Granted);
            Assert.Equal("anti-passback", sameDirection.ReasonCode);
            Assert.False(sameDirection.Recorded);

            var outMove = await Eval(door1, "CARD-AP-1", t0.AddSeconds(10), "Out", true);
            Assert.True(outMove.Granted);
            Assert.True(outMove.Recorded);

            Assert.Equal("anti-passback", (await Eval(door1, "CARD-AP-1", t0.AddSeconds(15), "Out", false)).ReasonCode);

            // 多門一進一出：另一道門也看同一張卡的最近方向（目前是 Out）→ 再 Out 被擋。
            await client.PatchAsJsonAsync($"/api/access/doors/{door2}", new { name = "出口門", compareCard = true, antiPassbackMode = "multi" });
            Assert.Equal("anti-passback", (await Eval(door2, "CARD-AP-1", t0.AddSeconds(20), "Out", false)).ReasonCode);
            Assert.True((await Eval(door2, "CARD-AP-1", t0.AddSeconds(25), "In", true)).Granted);

            // 重複讀卡：關掉一進一出、開 30 秒間隔 → 間隔內重刷被擋、超過放行。
            await client.PatchAsJsonAsync($"/api/access/doors/{door1}", new { name = "入口門", compareCard = true, antiPassbackMode = "off", repeatCardSeconds = 30 });
            var t1 = t0.AddMinutes(10);
            Assert.True((await Eval(door1, "CARD-RP-1", t1, "In", true)).Recorded);
            var repeat = await Eval(door1, "CARD-RP-1", t1.AddSeconds(5), "In", false);
            Assert.False(repeat.Granted);
            Assert.Equal("repeat-card", repeat.ReasonCode);
            Assert.True((await Eval(door1, "CARD-RP-1", t1.AddSeconds(31), "In", false)).Granted);

            // 驗證：模式與間隔超界 → 400。
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PatchAsJsonAsync($"/api/access/doors/{door1}", new { name = "入口門", antiPassbackMode = "bogus" })).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PatchAsJsonAsync($"/api/access/doors/{door1}", new { name = "入口門", repeatCardSeconds = 601 })).StatusCode);

            // 門清單帶回兩個欄位。
            var listed = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors") ?? [];
            var row = listed.Single(d => d.Id == door2);
            Assert.Equal("multi", row.AntiPassbackMode);
            Assert.Equal(0, row.RepeatCardSeconds);
        }
        finally
        {
            doors.Delete(door1);
            doors.Delete(door2);
            cards.Delete(cardId);
            cards.Delete(repeatCardId);
            devices.Delete(deviceId);
        }
    }

    [Fact]
    public async Task Access_AttendanceReport_GroupsByDayAndCard()
    {
        var events = Service<DoorEventRepository>();
        var t0 = new DateTime(2024, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        events.Insert(1, 1, "ATT-001", "In", true, "ok", t0);
        events.Insert(1, 1, "ATT-001", "Out", true, "ok", t0.AddHours(4));
        events.Insert(1, 1, "ATT-001", "In", false, "denied", t0.AddHours(6));
        events.Insert(1, 1, "ATT-002", "In", true, "ok", t0.AddHours(1));
        using var client = Client();

        var resp = await client.GetAsync(
            "/api/access/attendance?from=2024-05-10T00:00:00Z&to=2024-05-11T00:00:00Z&utcOffsetMinutes=0");
        Assert.Equal(System.Net.HttpStatusCode.OK, resp.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessAttendanceResponse>(resp);
        Assert.True(body.DeniedTotal >= 1);
        var a1 = body.Days.Single(d => d.CardId == "ATT-001");
        Assert.Equal("2024-05-10", a1.Date);
        Assert.Equal("2024-05-10T01:00:00.000Z", a1.FirstInUtc);
        Assert.Equal("2024-05-10T05:00:00.000Z", a1.LastOutUtc);
        Assert.Equal(1, a1.InCount);
        Assert.Equal(1, a1.OutCount);
        Assert.Equal(1, a1.DeniedCount);
        Assert.Equal(240, a1.SpanMinutes);
        var a2 = body.Days.Single(d => d.CardId == "ATT-002");
        Assert.Equal(1, a2.InCount);
        Assert.Null(a2.LastOutUtc);
        Assert.Null(a2.SpanMinutes);

        // 區間反了或超過 92 天 → 400。
        var reversed = await client.GetAsync(
            "/api/access/attendance?from=2024-05-11T00:00:00Z&to=2024-05-10T00:00:00Z");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, reversed.StatusCode);
        var tooLong = await client.GetAsync(
            "/api/access/attendance?from=2024-01-01T00:00:00Z&to=2024-12-31T00:00:00Z");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Fact]
    public async Task Access_AttendanceReport_CardSummaryAndCsv()
    {
        var events = Service<DoorEventRepository>();
        var t0 = new DateTime(2024, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        events.Insert(1, 1, "ATT-201", "In", true, "ok", t0);
        events.Insert(1, 1, "ATT-201", "Out", true, "ok", t0.AddHours(4));
        events.Insert(1, 1, "ATT-201", "In", true, "ok", t0.AddDays(1));
        events.Insert(1, 1, "ATT-201", "Out", true, "ok", t0.AddDays(1).AddHours(2));
        events.Insert(1, 1, "ATT-201", "In", false, "denied", t0.AddDays(1).AddHours(3));
        using var client = Client();
        const string query = "from=2024-05-10T00:00:00Z&to=2024-05-12T00:00:00Z&utcOffsetMinutes=0";

        var resp = await client.GetAsync($"/api/access/attendance?{query}");
        Assert.Equal(System.Net.HttpStatusCode.OK, resp.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessAttendanceResponse>(resp);
        var card = body.Cards.Single(c => c.CardId == "ATT-201");
        Assert.Equal(2, card.InCount);
        Assert.Equal(2, card.OutCount);
        Assert.Equal(1, card.DeniedCount);
        Assert.Equal("2024-05-10T01:00:00.000Z", card.FirstInUtc);
        Assert.Equal("2024-05-11T03:00:00.000Z", card.LastOutUtc);
        Assert.Equal(360, card.TotalSpanMinutes);
        Assert.Equal(2, card.Days);

        var daysCsv = await client.GetAsync($"/api/access/attendance/csv?{query}&part=days");
        Assert.Equal(System.Net.HttpStatusCode.OK, daysCsv.StatusCode);
        Assert.Equal("text/csv", daysCsv.Content.Headers.ContentType!.MediaType);
        var dayBytes = await daysCsv.Content.ReadAsByteArrayAsync();
        Assert.True(dayBytes.Length >= 3 && dayBytes[0] == 0xEF && dayBytes[1] == 0xBB && dayBytes[2] == 0xBF, "UTF-8 BOM leading");
        var dayText = System.Text.Encoding.UTF8.GetString(dayBytes, 3, dayBytes.Length - 3);
        Assert.StartsWith(AccessAttendanceCsv.DaysHeader, dayText);
        Assert.Contains("2024-05-10,ATT-201,2024-05-10T01:00:00.000Z,2024-05-10T05:00:00.000Z,1,1,0,240", dayText);
        Assert.DoesNotContain(AccessAttendanceCsv.CardsHeader, dayText);

        var cardsCsv = await client.GetAsync($"/api/access/attendance/csv?{query}&part=cards");
        Assert.Equal(System.Net.HttpStatusCode.OK, cardsCsv.StatusCode);
        var cardText = System.Text.Encoding.UTF8.GetString(
            await cardsCsv.Content.ReadAsByteArrayAsync(), 3, (int)cardsCsv.Content.Headers.ContentLength! - 3);
        Assert.StartsWith(AccessAttendanceCsv.CardsHeader, cardText);
        Assert.Contains("ATT-201,2024-05-10T01:00:00.000Z,2024-05-11T03:00:00.000Z,2,2,1,360,2", cardText);

        var allCsv = await client.GetAsync($"/api/access/attendance/csv?{query}");
        Assert.Equal(System.Net.HttpStatusCode.OK, allCsv.StatusCode);
        var allText = await allCsv.Content.ReadAsStringAsync();
        Assert.Contains(AccessAttendanceCsv.DaysHeader, allText);
        Assert.Contains(AccessAttendanceCsv.CardsHeader, allText);

        var badPart = await client.GetAsync($"/api/access/attendance/csv?{query}&part=week");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, badPart.StatusCode);
        var badRange = await client.GetAsync("/api/access/attendance/csv?from=2024-05-12T00:00:00Z&to=2024-05-10T00:00:00Z");
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, badRange.StatusCode);
    }

    [Fact]
    public async Task Access_OverviewAndInterlockStatus()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var cards = Service<AccessCardRepository>();
        var interlock = Service<AccessInterlockRepository>();
        var heartbeats = Service<AccessHeartbeatRepository>();
        var emergency = Service<AccessEmergencyRepository>();
        var deviceId = devices.Add("總覽控制器", "127.0.0.1", 1, timeoutMs: 200);
        var doorId = doors.Add(deviceId, 1, "總覽門");
        var expiringId = cards.Add("CARD-OV-EXPIRING", "即將到期", validToUtc: DateTime.UtcNow.AddDays(3));
        var expiredId = cards.Add("CARD-OV-EXPIRED", "已過期", validToUtc: DateTime.UtcNow.AddDays(-1));
        var groupId = interlock.AddGroup("總覽互鎖組");
        interlock.AddDoor(groupId, doorId);
        var now = DateTime.UtcNow;
        heartbeats.Record(AccessHeartbeatKind.Device, deviceId, true, now);
        heartbeats.Record(AccessHeartbeatKind.Door, doorId, true, now);
        interlock.RecordOpening(doorId, now, 60);
        emergency.Trigger("all", null, "api", null, now);
        using var client = Client();
        try
        {
            var overview = await ReadAsync<ApiEndpoints.AccessOverviewResponse>(await client.GetAsync("/api/access/overview"));
            Assert.True(overview.Devices >= 1);
            Assert.True(overview.DevicesOnline >= 1);
            Assert.True(overview.Doors >= 1);
            Assert.True(overview.DoorsOnline >= 1);
            Assert.True(overview.ActiveInterlocks >= 1);
            Assert.True(overview.ActiveEmergencyReleases >= 1);
            Assert.True(overview.CardsExpiringSoon >= 1);
            Assert.True(overview.CardsExpired >= 1);
            Assert.True(overview.Cards >= 2);
            Assert.True(overview.GrantedToday >= 0);
            Assert.True(overview.DeniedToday >= 0);
            Assert.False(string.IsNullOrEmpty(overview.HostUtc));

            var status = await ReadAsync<ApiEndpoints.AccessInterlockStatusResponse>(await client.GetAsync("/api/access/interlock-status"));
            var openDoor = status.OpenDoors.Single(d => d.DoorId == doorId);
            Assert.Equal("總覽門", openDoor.DoorName);
            Assert.InRange(openDoor.RemainingSeconds, 1, 60);
            var group = status.Groups.Single(g => g.GroupId == groupId);
            Assert.True(group.Active);
            Assert.Contains(doorId, group.OpenDoorIds);
            Assert.InRange(group.RemainingSeconds, 1, 60);
            Assert.Contains(doorId, group.DoorIds);
        }
        finally
        {
            emergency.ReleaseActive(null, DateTime.UtcNow);
            interlock.DeleteGroup(groupId);
            doors.Delete(doorId);
            devices.Delete(deviceId);
            cards.Delete(expiringId);
            cards.Delete(expiredId);
        }
    }

    [Fact]
    public async Task Access_InterlockGroups_CrudAndBlockOpen()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var interlock = Service<AccessInterlockRepository>();
        var deviceId = devices.Add("十樓門禁", "127.0.0.1", 1);
        var doorA = doors.Add(deviceId, 1, "前門");
        var doorB = doors.Add(deviceId, 2, "後門");
        using var client = Client();

        var created = await client.PostAsJsonAsync("/api/access/interlock-groups", new { name = "十樓前室互鎖" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var groupId = JsonDocument.Parse(await created.Content.ReadAsStringAsync())
            .RootElement.GetProperty("id").GetInt64();

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("/api/access/interlock-groups", new { name = "十樓前室互鎖" })).StatusCode);

        Assert.Equal(
            HttpStatusCode.Created,
            (await client.PostAsJsonAsync($"/api/access/interlock-groups/{groupId}/doors", new { doorId = doorA })).StatusCode);
        Assert.Equal(
            HttpStatusCode.Created,
            (await client.PostAsJsonAsync($"/api/access/interlock-groups/{groupId}/doors", new { doorId = doorB })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync($"/api/access/interlock-groups/{groupId}/doors", new { doorId = 999_999 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/api/access/interlock-groups/999999/doors", new { doorId = doorA })).StatusCode);

        var groups = await ReadAsync<List<ApiEndpoints.AccessInterlockGroupBody>>(
            await client.GetAsync("/api/access/interlock-groups"));
        var group = groups.Single(g => g.Id == groupId);
        Assert.Equal("十樓前室互鎖", group.Name);
        Assert.Equal([doorA, doorB], group.DoorIds);

        // 前門剛開過（仍在開門時間內）→ 後門被互鎖拒絕，且不連控制器（這裡沒有真實控制器也能回 409）。
        interlock.RecordOpening(doorA, DateTime.UtcNow, 30);
        var blocked = await client.PostAsync($"/api/access/doors/{doorB}/open", null);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDoorOpenResponse>(blocked);
        Assert.False(body.Opened);
        Assert.Equal("InterlockBlocked", body.Outcome);
        Assert.Contains("前門", body.Message);
        Assert.Contains("剩餘", body.Message);

        Assert.Equal(
            HttpStatusCode.OK,
            (await client.DeleteAsync($"/api/access/interlock-groups/{groupId}/doors/{doorA}")).StatusCode);
        var afterRemove = await ReadAsync<List<ApiEndpoints.AccessInterlockGroupBody>>(
            await client.GetAsync("/api/access/interlock-groups"));
        Assert.Equal([doorB], afterRemove.Single(g => g.Id == groupId).DoorIds);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/access/interlock-groups/{groupId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/access/interlock-groups/{groupId}")).StatusCode);
        Assert.DoesNotContain(
            await ReadAsync<List<ApiEndpoints.AccessInterlockGroupBody>>(await client.GetAsync("/api/access/interlock-groups")),
            g => g.Id == groupId);
    }

    [Fact]
    public async Task Access_DoorSchedule_ExpandsWeeklyWindows()
    {
        var time = Service<AccessTimeRepository>();
        var zoneId = time.AddTimezone("上班時段");
        time.SetSegments(zoneId, [
            new AccessTimeWindow(0b0001_1111, 480, 1080), // 週一–週五 08:00–18:00
            new AccessTimeWindow(0b0100_000, 1320, 360),   // 週六 22:00–06:00 跨午夜
        ]);
        var groupId = time.AddGroup("門禁時段");
        time.AddZoneToGroup(groupId, zoneId);
        var freeGroupId = time.AddGroup("全天不管制");
        var freeZoneId = time.AddTimezone("全天");
        time.SetSegments(freeZoneId, [new AccessTimeWindow(0b1111111, 0, 1440)]);
        time.AddZoneToGroup(freeGroupId, freeZoneId);

        var devices = Service<AccessDeviceRepository>();
        var deviceId = devices.Add("八樓門禁", "127.0.0.1", 1);
        var doors = Service<AccessDoorRepository>();
        var doorId = doors.Add(deviceId, 1, "前門", timeGroupId: groupId, freeAccessGroupId: freeGroupId);
        using var client = Client();

        var response = await client.GetAsync($"/api/access/doors/{doorId}/schedule");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var schedule = await ReadAsync<ApiEndpoints.AccessDoorScheduleResponse>(response);
        Assert.Equal(doorId, schedule.DoorId);
        Assert.Equal("前門", schedule.DoorName);
        Assert.Equal(groupId, schedule.TimeGroupId);
        Assert.Equal("門禁時段", schedule.TimeGroupName);
        Assert.Equal(freeGroupId, schedule.FreeAccessGroupId);
        Assert.Equal("全天不管制", schedule.FreeAccessGroupName);
        // 週一–週五 08:00–18:00（5）＋週六跨午夜（1）＋週日承接（1）＝7 格
        Assert.Equal(7, schedule.Windows.Count);
        var monday = schedule.Windows.Single(w => w.Weekday == 0);
        Assert.Equal("08:00", monday.Start);
        Assert.Equal("18:00", monday.End);
        Assert.False(monday.CrossesMidnight);
        var saturday = schedule.Windows.Single(w => w.Weekday == 5);
        Assert.Equal("22:00", saturday.Start);
        Assert.Equal("06:00", saturday.End);
        Assert.True(saturday.CrossesMidnight);
        var sunday = schedule.Windows.Single(w => w.Weekday == 6);
        Assert.Equal("00:00", sunday.Start);
        Assert.Equal("06:00", sunday.End);
        Assert.True(sunday.ContinuesFromPreviousDay);
        Assert.Equal(7, schedule.FreeWindows.Count);
        Assert.All(schedule.FreeWindows, w => Assert.Equal("00:00", w.Start));
        Assert.All(schedule.FreeWindows, w => Assert.Equal("24:00", w.End));

        var week = await ReadAsync<ApiEndpoints.AccessTimeGroupWeekResponse>(
            await client.GetAsync($"/api/access/time-groups/{groupId}/week"));
        Assert.Equal(groupId, week.GroupId);
        Assert.Equal(7, week.Windows.Count);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/access/doors/999999/schedule")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/access/time-groups/999999/week")).StatusCode);

        // 沒綁時段群組的門：空清單（不是 404）
        var plainDoorId = doors.Add(deviceId, 2, "後門");
        var plain = await ReadAsync<ApiEndpoints.AccessDoorScheduleResponse>(
            await client.GetAsync($"/api/access/doors/{plainDoorId}/schedule"));
        Assert.Null(plain.TimeGroupId);
        Assert.Empty(plain.Windows);
        Assert.Empty(plain.FreeWindows);
    }

    [Fact]
    public async Task Access_DoorCameraBinding_RoundTripsAndValidatesChannel()
    {
        // 共用測試庫已有種子頻道 1／2；不新增頻道，免得影響同庫的每日報表測試（它斷言頻道數）。
        const int channelId = 1;
        var devices = Service<AccessDeviceRepository>();
        var deviceId = devices.Add("八樓門禁", "127.0.0.1", 1);
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/doors",
            new { deviceId, address = 1, name = "前門", cameraChannelId = channelId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var doorId = JsonDocument.Parse(await created.Content.ReadAsStringAsync())
            .RootElement.GetProperty("id").GetInt64();

        var list = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorBody>>("/api/access/doors");
        var door = list!.Single(d => d.Id == doorId);
        Assert.Equal(channelId, door.CameraChannelId);

        var cleared = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new { name = "前門", cameraChannelId = (int?)null });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Null((await ReadAsync<ApiEndpoints.AccessDoorBody>(cleared)).CameraChannelId);
        Assert.Null(Service<AccessDoorRepository>().Get(doorId)!.CameraChannelId);

        var badPatch = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new { name = "前門", cameraChannelId = 999_999 });
        Assert.Equal(HttpStatusCode.BadRequest, badPatch.StatusCode);

        var badCreate = await client.PostAsJsonAsync(
            "/api/access/doors",
            new { deviceId, address = 2, name = "後門", cameraChannelId = 999_999 });
        Assert.Equal(HttpStatusCode.BadRequest, badCreate.StatusCode);
    }

    [Fact]
    public async Task Access_Heartbeats_ReturnsRecordedControllerAndReaderStates()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var heartbeats = Service<AccessHeartbeatRepository>();
        var deviceId = devices.Add("九樓門禁", "127.0.0.1", 1, enabled: true);
        var doorId = doors.Add(deviceId, 1, "前門", "In");
        var now = new DateTime(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc);
        heartbeats.Record(AccessHeartbeatKind.Device, deviceId, ok: true, now);
        heartbeats.Record(AccessHeartbeatKind.Door, doorId, ok: false, now, "沒有回應", missedThreshold: 1);
        using var client = Client();

        var response = await client.GetAsync("/api/access/heartbeats");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<List<ApiEndpoints.AccessHeartbeatBody>>(response);
        var device = body.Single(h => h.Kind == "device" && h.TargetId == deviceId);
        Assert.True(device.Online);
        Assert.Equal(0, device.Missed);
        Assert.Null(device.LastError);
        Assert.Equal("2026-12-26T08:00:00.000Z", device.LastOkUtc);
        var door = body.Single(h => h.Kind == "door" && h.TargetId == doorId);
        Assert.False(door.Online);
        Assert.Equal(1, door.Missed);
        Assert.Equal("沒有回應", door.LastError);
        Assert.Equal("2026-12-26T08:00:00.000Z", door.ChangedUtc);
    }

    [Fact]
    public async Task Access_DoorOpen_UnknownDoorReturns404()
    {
        using var client = Client();

        var response = await client.PostAsync("/api/access/doors/999/open", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDoorOpenResponse>(response);
        Assert.False(body.Opened);
        Assert.Equal("DoorNotFound", body.Outcome);
    }

    [Fact]
    public async Task Access_DoorOpen_DisabledDoorReturns409()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("一樓門禁", "127.0.0.1", 1, enabled: false);
        var doorId = doors.Add(deviceId, 1, "前門", "In", enabled: false);
        using var client = Client();

        var response = await client.PostAsync($"/api/access/doors/{doorId}/open", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDoorOpenResponse>(response);
        Assert.False(body.Opened);
        Assert.Equal("DoorDisabled", body.Outcome);
    }

    [Fact]
    public async Task Access_DoorOpen_ResponseCarriesOpenSeconds()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("八樓門禁", "127.0.0.1", 1, enabled: false);
        var doorId = doors.Add(deviceId, 1, "前門", "In", enabled: false, openSeconds: 30);
        using var client = Client();

        var response = await client.PostAsync($"/api/access/doors/{doorId}/open", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await ReadAsync<ApiEndpoints.AccessDoorOpenResponse>(response);
        Assert.Equal("DoorDisabled", body.Outcome);
        Assert.Equal(30, body.OpenSeconds);
    }

    [Fact]
    public async Task Access_DoorOpen_ReasonWrittenToAudit()
    {
        var devices = Service<AccessDeviceRepository>();
        var doors = Service<AccessDoorRepository>();
        var deviceId = devices.Add("九樓門禁", "127.0.0.1", 1, enabled: false);
        var doorId = doors.Add(deviceId, 1, "後門", "In", enabled: false);
        using var client = Client();
        try
        {
            // 有原因（前後空白去掉）→ 稽核明細帶原因；停用的門仍回 409。
            var withReason = await client.PostAsJsonAsync(
                $"/api/access/doors/{doorId}/open",
                new ApiEndpoints.AccessDoorOpenRequest("  訪客登記  "));
            Assert.Equal(HttpStatusCode.Conflict, withReason.StatusCode);
            var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
            Assert.Contains(audit!.Items, i => i.Action == "access.door.open" && i.TargetId == doorId
                && i.Detail != null && i.Detail.Contains("原因：訪客登記", StringComparison.Ordinal));

            // 空白原因＝沒填 → 明細不帶原因。
            var blank = await client.PostAsJsonAsync(
                $"/api/access/doors/{doorId}/open",
                new ApiEndpoints.AccessDoorOpenRequest("   "));
            Assert.Equal(HttpStatusCode.Conflict, blank.StatusCode);
            var audit2 = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
            Assert.Contains(audit2!.Items, i => i.Action == "access.door.open" && i.TargetId == doorId
                && i.Detail != null
                && i.Detail.StartsWith("DoorDisabled:", StringComparison.Ordinal)
                && !i.Detail.Contains("原因：", StringComparison.Ordinal));

            // 超過 200 字元 → 400。
            var tooLong = await client.PostAsJsonAsync(
                $"/api/access/doors/{doorId}/open",
                new ApiEndpoints.AccessDoorOpenRequest(new string('x', 201)));
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

            // 無效 JSON → 400。
            var badJson = await client.PostAsync(
                $"/api/access/doors/{doorId}/open",
                new StringContent("{bad", System.Text.Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

            // 不帶 body 的舊呼叫仍可（409 而非 415）。
            var legacy = await client.PostAsync($"/api/access/doors/{doorId}/open", null);
            Assert.Equal(HttpStatusCode.Conflict, legacy.StatusCode);
        }
        finally
        {
            doors.Delete(doorId);
            devices.Delete(deviceId);
        }
    }

    [Fact]
    public async Task Access_Cards_BatchActions()
    {
        var cards = Service<AccessCardRepository>();
        var c1 = cards.Add("BATCH-001", "一號");
        var c2 = cards.Add("BATCH-002", "二號");
        var c3 = cards.Add("BATCH-003", "三號", validToUtc: DateTime.UtcNow.AddDays(10));
        var c4 = cards.Add("BATCH-004", "四號", validToUtc: DateTime.UtcNow.AddDays(-5));
        var c5 = cards.Add("BATCH-005", "五號");
        using var client = Client();
        try
        {
            // 停用：成功 2、找不到 1，重複 id 只做一次。
            var disable = await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("disable", [c1, c2, 999999, c1]));
            Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
            var disableBody = await ReadAsync<ApiEndpoints.AccessCardBatchResponse>(disable);
            Assert.Equal("disable", disableBody.Action);
            Assert.Equal(2, disableBody.Succeeded);
            Assert.Equal(1, disableBody.Failed);
            Assert.Equal(3, disableBody.Results.Count);
            Assert.False(cards.Get(c1)!.Enabled);
            Assert.False(cards.Get(c2)!.Enabled);
            var missing = disableBody.Results.Single(r => r.CardId == 999999);
            Assert.False(missing.Ok);
            Assert.Equal("找不到卡號", missing.Error);

            // 啟用：把 c1 打開。
            var enable = await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("enable", [c1]));
            var enableBody = await ReadAsync<ApiEndpoints.AccessCardBatchResponse>(enable);
            Assert.Equal(1, enableBody.Succeeded);
            Assert.True(cards.Get(c1)!.Enabled);

            // 延長：有到期日的加 30 天；已過期的從現在起算；沒到期日的該筆失敗。
            var before3 = cards.Get(c3)!.ValidToUtc!.Value;
            var extend = await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("extend", [c3, c4, c5], 30));
            Assert.Equal(HttpStatusCode.OK, extend.StatusCode);
            var extendBody = await ReadAsync<ApiEndpoints.AccessCardBatchResponse>(extend);
            Assert.Equal(2, extendBody.Succeeded);
            Assert.Equal(1, extendBody.Failed);
            Assert.Equal(before3.AddDays(30), cards.Get(c3)!.ValidToUtc!.Value);
            var extended4 = cards.Get(c4)!.ValidToUtc!.Value;
            Assert.InRange(extended4, DateTime.UtcNow.AddDays(29), DateTime.UtcNow.AddDays(31));
            Assert.Contains(extendBody.Results, r => r.CardId == c5 && !r.Ok && r.Error == "未設到期日，無法延長");
            Assert.Null(cards.Get(c5)!.ValidToUtc);

            // 刪除：成功 1、不存在 1。
            var delete = await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("delete", [c2, 999999]));
            var deleteBody = await ReadAsync<ApiEndpoints.AccessCardBatchResponse>(delete);
            Assert.Equal(1, deleteBody.Succeeded);
            Assert.Equal(1, deleteBody.Failed);
            Assert.Null(cards.Get(c2));

            // 稽核：逐筆 access.card.batch（含 target id）＋一筆彙總（succeeded／failed）。
            var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
            Assert.Contains(audit!.Items, i => i.Action == "access.card.batch" && i.TargetId == c1 && i.Detail == "action=disable");
            Assert.Contains(audit.Items, i => i.Action == "access.card.batch" && i.TargetId == null && i.Detail == "action=disable succeeded=2 failed=1");
            Assert.Contains(audit.Items, i => i.Action == "access.card.batch" && i.TargetId == c3 && i.Detail != null && i.Detail.StartsWith("action=extend days=30", StringComparison.Ordinal));

            // 驗證錯誤 → 400。
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("explode", [c1]))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("enable", []))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("extend", [c3]))).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("extend", [c3], 0))).StatusCode);
            var tooMany = Enumerable.Range(1, 501).Select(static i => (long)i).ToList();
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
                "/api/access/cards/batch",
                new ApiEndpoints.AccessCardBatchRequest("disable", tooMany))).StatusCode);
        }
        finally
        {
            foreach (var id in new[] { c1, c2, c3, c4, c5 })
            {
                cards.Delete(id);
            }
        }
    }

    [Fact]
    public async Task Door_Ingest_InvalidDirectionReturns400()
    {
        using var client = Client();

        var bad = await client.PostAsJsonAsync(
            "/api/door/events", new ApiEndpoints.DoorEventRequest(1, 1, "CARD-X", "sideways", true, null, DateTime.UtcNow));

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Smartwall_Board_ReturnsCriticalHighlightCell()
    {
        InsertMotion("wall-event", DateTime.UtcNow.AddSeconds(-2));
        var repo = Service<AlarmTriageRepository>();
        var recent = Service<AlarmEventRepository>().ListByRange(1, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow)
            .First(e => e.Detail == "wall-event");
        repo.SetTriage(recent.Id, "critical", null, "ops", DateTime.UtcNow);

        using var client = Client();
        var body = await ReadAsync<List<BoardCell>>(await client.GetAsync("/api/smartwall/board"));

        Assert.Contains(body, c => c.Priority == "critical" && c.Highlight);
    }

    [Fact]
    public async Task RecordingTimeline_ReturnsSegmentsAndMarkers()
    {
        var dayStart = DateTime.UtcNow.Date;
        var repo = Service<SegmentRepository>();
        var path = WriteRecordingFile("timeline");
        var segId = repo.BeginSegment(1, "main", path, dayStart.AddHours(9));
        repo.CompleteSegment(segId, dayStart.AddHours(10), 1024, 3600, "abc");
        var motionId = InsertMotion("timeline-event", dayStart.AddHours(9).AddMinutes(30));
        using var client = Client();

        var body = await ReadAsync<PlaybackTimeline>(await client.GetAsync(
            $"/api/recording/timeline?channelId=1&stream=main&day={HttpUtility(dayStart)}"));

        Assert.Single(body.Bars);
        Assert.Contains(body.Markers, m => m.EventId == motionId && m.Kind == "motion");
        Assert.True(body.GapFraction > 0 && body.GapFraction < 1, "day with one bar must not be fully gapped");
    }

    /// <summary>
    /// 檔案被刪掉之後，時間軸不得再畫出那一條 bar：日曆／時間軸是操作員判斷「這天有沒有錄影」
    /// 的第一個畫面，畫了 bar 卻點不出片，等於系統在說謊——而且他得逐格點才發現。
    /// </summary>
    [Fact]
    public async Task RecordingTimeline_檔案被刪除後不再畫出區段()
    {
        var dayStart = DateTime.UtcNow.Date.AddDays(2);
        var repo = Service<SegmentRepository>();
        var path = WriteRecordingFile("timeline-gone");
        var segId = repo.BeginSegment(1, "main", path, dayStart.AddHours(4));
        repo.CompleteSegment(segId, dayStart.AddHours(5), 1024, 3600, "abc");
        File.Delete(path);
        using var client = Client();

        var body = await ReadAsync<PlaybackTimeline>(await client.GetAsync(
            $"/api/recording/timeline?channelId=1&stream=main&day={HttpUtility(dayStart)}"));

        Assert.Empty(body.Bars);
        Assert.Equal(SegmentStatus.Missing, repo.Get(segId)!.Status);
    }

    [Fact]
    public async Task RecordingTimeline_EmptyDay_HasFullGap()
    {
        var dayStart = DateTime.UtcNow.Date.AddDays(30);
        using var client = Client();

        var body = await ReadAsync<PlaybackTimeline>(await client.GetAsync(
            $"/api/recording/timeline?channelId=1&stream=main&day={HttpUtility(dayStart)}"));

        Assert.Empty(body.Bars);
        Assert.Equal(1.0, body.GapFraction);
        Assert.Equal(1, body.GapCount);
    }

    [Fact]
    public async Task RecordingSegments_ReturnsWindowLedger()
    {
        var from = DateTime.UtcNow.Date.AddHours(7);
        var repo = Service<SegmentRepository>();
        var path = WriteRecordingFile("ledger");
        var segId = repo.BeginSegment(1, "main", path, from.AddMinutes(20));
        repo.CompleteSegment(segId, from.AddMinutes(50), 2048, 1800, "deadbeef");
        using var client = Client();

        var body = await ReadAsync<ApiEndpoints.Paged<SegmentRecord>>(await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from)}&to={HttpUtility(from.AddHours(3))}"));

        var seg = body.Items.FirstOrDefault(s => s.Id == segId);
        Assert.NotNull(seg);
        Assert.Equal("deadbeef", seg.Sha256);
        Assert.Equal(2048, seg.SizeBytes);
    }

    /// <summary>
    /// 檔案被刪掉之後，遠端區段清單不得再列出該段，索引也必須被就地改成 missing。
    ///
    /// <para>
    /// 這條路徑以前完全不對帳，於是遠端主控台會列出「有錄影」的時段，播放器取得清單後
    /// 才在 init/media 吃 404，播放停在一半。這裡同時釘住兩件事：清單要誠實，索引也要被修正。
    /// </para>
    /// </summary>
    [Fact]
    public async Task RecordingSegments_檔案被刪除後不再列出且索引標成遺失()
    {
        var from = DateTime.UtcNow.Date.AddHours(18);
        var repo = Service<SegmentRepository>();
        var path = WriteRecordingFile("deleted");
        var segId = repo.BeginSegment(1, "main", path, from.AddMinutes(20));
        repo.CompleteSegment(segId, from.AddMinutes(50), 2048, 1800, "deadbeef");
        File.Delete(path);
        using var client = Client();

        var body = await ReadAsync<ApiEndpoints.Paged<SegmentRecord>>(await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from)}&to={HttpUtility(from.AddHours(3))}"));

        Assert.DoesNotContain(body.Items, s => s.Id == segId);
        Assert.Equal(SegmentStatus.Missing, repo.Get(segId)!.Status);
    }

    [Fact]
    public async Task RecordingSegments_OutOfWindow_Excluded()
    {
        var from = DateTime.UtcNow.Date.AddHours(20);
        using var client = Client();

        var body = await ReadAsync<ApiEndpoints.Paged<SegmentRecord>>(await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from)}&to={HttpUtility(from.AddHours(2))}"));
        var far = await ReadAsync<ApiEndpoints.Paged<SegmentRecord>>(await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from.AddDays(1))}&to={HttpUtility(from.AddDays(1).AddHours(2))}"));

        Assert.Empty(body.Items);
        Assert.Empty(far.Items);
    }

    /// <summary>
    /// 查詢區段的時段不得超過 24 小時。
    ///
    /// 分段是 15 秒一檔，一個月就是 17 萬筆。沒有上限時遠端主控台一個
    /// 「查最近一個月」會讓服務端把整包序列化成 JSON，記憶體直接暴增——
    /// 而且回應慢到使用者以為是當機。
    /// 剛好 24 小時是要允許的（播放清單也用同一個窗口），所以這裡查 25 小時。
    /// </summary>
    [Fact]
    public async Task RecordingSegments_超過一天就拒絕()
    {
        var from = DateTime.UtcNow.Date;
        using var client = Client();

        var tooWide = await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from)}&to={HttpUtility(from.AddHours(25))}");
        var exactlyOneDay = await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from)}&to={HttpUtility(from.AddDays(1))}");

        Assert.Equal(HttpStatusCode.BadRequest, tooWide.StatusCode);
        Assert.Equal(HttpStatusCode.OK, exactlyOneDay.StatusCode);
    }

    /// <summary>下限晚於上限時要拒絕，而不是照資料庫查完回一包空的。</summary>
    [Fact]
    public async Task RecordingSegments_時段上下限相反就拒絕()
    {
        var from = DateTime.UtcNow.Date.AddHours(10);
        using var client = Client();

        var response = await client.GetAsync(
            $"/api/recording/segments?channelId=1&stream=main&from={HttpUtility(from.AddHours(2))}&to={HttpUtility(from)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Events_ForensicSearchWithoutQueryReturns400()
    {
        using var client = Client();

        var response = await client.GetAsync("/api/events/search");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AlertsWebSocket_StreamsTriageUpdate()
    {
        var id = InsertMotion("ws-trigger");
        using var client = Client();

        var wsClient = _factory.Server.CreateWebSocketClient();
        wsClient.ConfigureRequest = req => req.Headers["Authorization"] = $"Bearer {Key}";
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket = await wsClient.ConnectAsync(
            new Uri(_factory.Server.BaseAddress, "/api/alerts/ws"), cts.Token);

        var response = await client.PostAsJsonAsync(
            $"/api/events/{id}/triage", new ApiEndpoints.TriageRequest("high", null, "ops"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var buffer = new byte[4096];
        var result = await socket.ReceiveAsync(buffer.AsMemory(), cts.Token);
        var text = Encoding.UTF8.GetString(buffer, 0, result.Count);

        Assert.Contains("alarm.triage", text);
        Assert.Contains("high", text);
    }

    [Fact]
    public async Task AccessEventsWebSocket_StreamsNewDoorEvent()
    {
        using var client = Client();
        var wsClient = _factory.Server.CreateWebSocketClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var socket = await wsClient.ConnectAsync(
            new Uri(_factory.Server.BaseAddress, $"/api/access/events/ws?key={Uri.EscapeDataString(Key)}&pollMs=100"), cts.Token);

        var card = $"WS-{Guid.NewGuid():N}"[..20];
        var posted = await client.PostAsJsonAsync(
            "/api/door/events",
            new ApiEndpoints.DoorEventRequest(1, 888, card, "In", true, "ws-test", DateTime.UtcNow));
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);

        var buffer = new byte[4096];
        JsonElement? found = null;
        while (found is null)
        {
            var result = await socket.ReceiveAsync(buffer.AsMemory(), cts.Token);
            Assert.Equal(System.Net.WebSockets.WebSocketMessageType.Text, result.MessageType);
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count));
            if (doc.RootElement.TryGetProperty("cardId", out var c) && c.GetString() == card)
            {
                found = doc.RootElement.Clone();
            }
        }

        Assert.True(found!.Value.GetProperty("id").GetInt64() > 0);
        Assert.Equal(888, found.Value.GetProperty("doorId").GetInt32());
        Assert.Equal("In", found.Value.GetProperty("direction").GetString());
        Assert.True(found.Value.GetProperty("granted").GetBoolean());
        Assert.Equal("ws-test", found.Value.GetProperty("reason").GetString());
        Assert.False(string.IsNullOrEmpty(found.Value.GetProperty("occurredAtUtc").GetString()));
    }

    [Fact]
    public async Task AccessEventsWebSocket_WithoutKey_IsRefused()
    {
        var wsClient = _factory.Server.CreateWebSocketClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAnyAsync<Exception>(() => wsClient.ConnectAsync(
            new Uri(_factory.Server.BaseAddress, "/api/access/events/ws"), cts.Token));

        // 非 WebSocket 的一般 GET（帶 query key 通過授權）→ 400。
        using var probe = Client();
        var probeResponse = await probe.GetAsync($"/api/access/events/ws?key={Uri.EscapeDataString(Key)}");
        Assert.Equal(HttpStatusCode.BadRequest, probeResponse.StatusCode);
    }

    [Fact]
    public async Task AlertsWebSocket_WithoutKey_IsRefused()
    {
        var wsClient = _factory.Server.CreateWebSocketClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAnyAsync<Exception>(() => wsClient.ConnectAsync(
            new Uri(_factory.Server.BaseAddress, "/api/alerts/ws"), cts.Token));
    }

    [Fact]
    public async Task SpaIndex_IsServedWithoutApiKey()
    {
        using var client = Client(withKey: false);

        var response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("id=\"app\"", html);
        Assert.Contains("HeliVMS", html);
    }

    [Fact]
    public async Task SpaModule_IsServedAsStaticAsset()
    {
        using var client = Client(withKey: false);

        var response = await client.GetAsync("/lib.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var js = await response.Content.ReadAsStringAsync();
        Assert.Contains("export function", js);
    }

    [Fact]
    public async Task AlertsWebSocket_QueryKey_IsAccepted()
    {
        var wsClient = _factory.Server.CreateWebSocketClient();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        // Normal GET to the WS route must reach the handler (400), proving the key branch authorizes.
        using var probe = Client();
        var probeResponse = await probe.GetAsync($"/api/alerts/ws?key={Uri.EscapeDataString(Key)}");
        Assert.Equal(HttpStatusCode.BadRequest, probeResponse.StatusCode);

        using var socket = await wsClient.ConnectAsync(
            new Uri(_factory.Server.BaseAddress, $"/api/alerts/ws?key={Uri.EscapeDataString(Key)}"), cts.Token);

        Assert.Equal(System.Net.WebSockets.WebSocketState.Open, socket.State);
    }

    [Fact]
    public async Task Accounts_Authenticate_ReturnsRoleAndRejectsBadPassword()
    {
        var users = new UserRepository(Store);
        users.CreateUser("op1", PasswordHasher.Hash("s3cret"), "admin", "操作員一");
        users.CreateUser("view1", PasswordHasher.Hash("view"), "viewer", "觀看員");

        using var client = Client();
        var ok = await client.PostAsJsonAsync(
            "/api/accounts/authenticate", new { username = "op1", password = "s3cret" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ReadAsync<LoginBody>(ok);
        Assert.Equal("admin", body.Role);
        Assert.Equal("操作員一", body.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(body.Token), "登入成功必須簽發工作階段 token");

        // M306：無金鑰的瀏覽器也能登入——登入本身就是授權來源，之後以 token 當作 Bearer 憑證。
        using var noKey = Client(withKey: false);
        var noKeyOk = await noKey.PostAsJsonAsync(
            "/api/accounts/authenticate", new { username = "view1", password = "view" });
        Assert.Equal(HttpStatusCode.OK, noKeyOk.StatusCode);
        var viewBody = await ReadAsync<LoginBody>(noKeyOk);
        Assert.Equal("viewer", viewBody.Role);
        Assert.False(string.IsNullOrWhiteSpace(viewBody.Token));

        using var bad = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await bad.PostAsJsonAsync(
            "/api/accounts/authenticate", new { username = "view1", password = "wrong" })).StatusCode);

        using var none = Client();
        Assert.Equal(HttpStatusCode.BadRequest, (await none.PostAsJsonAsync(
            "/api/accounts/authenticate", new { username = "", password = "" })).StatusCode);
    }

    [Fact]
    public async Task Accounts_Crud_List_Create_Patch_Delete()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/accounts", new { username = "cashier1", password = "pw1", role = "viewer", displayName = "收銀一" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var dup = await client.PostAsJsonAsync(
            "/api/accounts", new { username = "CASHIER1", password = "pw2", role = "viewer" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var badRole = await client.PostAsJsonAsync(
            "/api/accounts", new { username = "nope", password = "pw", role = "superuser" });
        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);

        var list = await client.GetAsync("/api/accounts");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var json = await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("passwordHash", json, StringComparison.OrdinalIgnoreCase);
        var accounts = await ReadAsync<List<AccountItem>>(list);
        Assert.Contains(accounts, a => a.Username == "cashier1" && a.Role == "viewer");

        var target = accounts.First(a => a.Username == "cashier1");
        var patch = await client.PatchAsync(
            $"/api/accounts/{target.Id}", JsonContent.Create(new { role = "admin", enabled = false }));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var after = await ReadAsync<List<AccountItem>>(await client.GetAsync("/api/accounts"));
        var updated = after.First(a => a.Id == target.Id);
        Assert.Equal("admin", updated.Role);
        Assert.False(updated.Enabled);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/accounts/{target.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/accounts/{target.Id}")).StatusCode);
        var gone = await ReadAsync<List<AccountItem>>(await client.GetAsync("/api/accounts"));
        Assert.DoesNotContain(gone, a => a.Id == target.Id);
    }

    [Fact]
    public async Task Config_ReadsDefaultsAndAppliesAuthSettings()
    {
        using var client = Client();

        var get = await client.GetAsync("/api/config");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var defaults = await ReadAsync<ConfigBody>(get);
        Assert.False(defaults.AuthEnabled);
        Assert.Equal(5, defaults.LockoutThreshold);

        var put = await client.PutAsJsonAsync(
            "/api/config", new { authEnabled = true, lockoutThreshold = 3, lockoutMinutes = 30 });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var applied = await ReadAsync<ConfigBody>(await client.GetAsync("/api/config"));
        Assert.True(applied.AuthEnabled);
        Assert.Equal(3, applied.LockoutThreshold);
        Assert.Equal(30, applied.LockoutMinutes);

        var bad = await client.PutAsJsonAsync("/api/config", new { lockoutThreshold = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Config_RoundTripsRetentionSettings()
    {
        using var client = Client();
        var put = await client.PutAsJsonAsync(
            "/api/config",
            new { recordingRetentionDays = 90, recordingWatermarkGb = 200.5, auditRetentionDays = 45, accessRetentionDays = 60, accessHeartbeatMissed = 5 });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var got = await ReadAsync<ConfigBody2>(await client.GetAsync("/api/config"));
        Assert.Equal(90, got.RecordingRetentionDays);
        Assert.Equal(200.5, got.RecordingWatermarkGb);
        Assert.Equal(45, got.AuditRetentionDays);
        Assert.Equal(60, got.AccessRetentionDays);
        Assert.Equal(5, got.AccessHeartbeatMissed);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/config", new { recordingRetentionDays = 0 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/config", new { recordingWatermarkGb = -1 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/config", new { auditRetentionDays = -1 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/config", new { accessRetentionDays = -1 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/config", new { accessHeartbeatMissed = 0 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/config", new { accessHeartbeatMissed = 21 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PutAsJsonAsync("/api/config", new { accessHeartbeatMissed = 1 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PutAsJsonAsync("/api/config", new { accessHeartbeatMissed = 20 })).StatusCode);

        // 0＝永久保留，必須被接受（稽核是資安治理證據，門禁事件也允許留存不刪）。
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PutAsJsonAsync("/api/config", new { auditRetentionDays = 0, accessRetentionDays = 0 })).StatusCode);

        var usage = await ReadAsync<UsageBody>(await client.GetAsync("/api/config/usage"));
        Assert.True(usage.Bytes >= 0);
        Assert.Equal(0, usage.AuditRetentionDays);
        Assert.Equal(0, usage.AccessRetentionDays);

        // 工廠（與資料庫）在整個測試類別間共用，改回的設定不能外洩給其他測試。
        await client.PutAsJsonAsync("/api/config", new { auditRetentionDays = 365, accessRetentionDays = 365, accessHeartbeatMissed = 3 });
    }

    [Fact]
    public async Task Retention_RunPurgesByAgeAndWatermark()
    {
        var segments = Service<SegmentRepository>();
        var old = segments.BeginSegment(1, "main", "/tmp/old.mp4", new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        segments.CompleteSegment(old, new DateTime(2020, 1, 2, 1, 0, 0, DateTimeKind.Utc), 64 * 1024 * 1024, 3600, "sha-old");
        var fresh = segments.BeginSegment(1, "main", "/tmp/new.mp4", DateTime.UtcNow.AddMinutes(-5));
        segments.CompleteSegment(fresh, DateTime.UtcNow, 32 * 1024 * 1024, 600, "sha-new");
        Service<AlarmEventRepository>().Insert(1, "motion", new DateTime(2020, 1, 2, 2, 0, 0, DateTimeKind.Utc), detail: "x");
        Service<AlarmEventRepository>().Insert(1, "motion", DateTime.UtcNow.AddMinutes(-2), detail: "y");
        var audit = Service<AuditLogRepository>();
        audit.Record("system", "config.change", AuditCategories.Config, occurredAtUtc: new DateTime(2020, 1, 2, 3, 0, 0, DateTimeKind.Utc));
        audit.Record("system", "config.change", AuditCategories.Config, occurredAtUtc: DateTime.UtcNow.AddMinutes(-2));
        var audio = Service<EventAudioRepository>();
        audio.Save(9001, 1, new DateTime(2020, 1, 2, 4, 0, 0, DateTimeKind.Utc), 1000, "audio/opus", [1, 2, 3]);
        audio.Save(9002, 1, DateTime.UtcNow.AddMinutes(-2), 1000, "audio/opus", [4, 5, 6]);
        var doorEvents = Service<DoorEventRepository>();
        doorEvents.Insert(1, 1, "CARD-OLD", "In", true, "ok", DateTime.UtcNow.AddDays(-10));
        doorEvents.Insert(1, 1, "CARD-NEW", "In", true, "ok", DateTime.UtcNow.AddMinutes(-2));
        var heartbeats = Service<AccessHeartbeatRepository>();
        heartbeats.Record(AccessHeartbeatKind.Device, 9001, ok: true, DateTime.UtcNow.AddDays(-10));
        heartbeats.Record(AccessHeartbeatKind.Device, 9002, ok: true, DateTime.UtcNow.AddMinutes(-2));

        using var client = Client();
        await client.PutAsJsonAsync(
            "/api/config",
            new { recordingRetentionDays = 3, alarmRetentionDays = 3, auditRetentionDays = 3, accessRetentionDays = 3 });

        var run = await ReadAsync<RetentionRunBody>(await client.PostAsync("/api/retention/run", null));
        Assert.True(run.AgePurged >= 1, "old segments purged");
        Assert.True(run.AlarmPurged >= 1, "old alarms purged");
        Assert.True(run.AuditPurged >= 1, "old audit entries purged");
        Assert.True(run.AudioPurged >= 1, "old event audio purged");
        Assert.True(run.DoorEventPurged >= 1, "old door events purged");
        Assert.True(run.HeartbeatPurged >= 1, "stale access heartbeats purged");
        Assert.Empty(doorEvents.Query(new DoorEventQuery(CardId: "CARD-OLD")));
        Assert.Single(doorEvents.Query(new DoorEventQuery(CardId: "CARD-NEW")));
        Assert.Null(heartbeats.Get(AccessHeartbeatKind.Device, 9001));
        Assert.NotNull(heartbeats.Get(AccessHeartbeatKind.Device, 9002));
        Assert.NotNull(audio.GetByEvent(9002));
        Assert.Null(audio.GetByEvent(9001));

        await client.PutAsJsonAsync("/api/config", new { recordingRetentionDays = 3650, recordingWatermarkGb = 0.01 });
        var wm = await ReadAsync<RetentionRunBody>(await client.PostAsync("/api/retention/run", null));
        Assert.True(wm.WatermarkPurged >= 1);

        var usage = await ReadAsync<UsageBody>(await client.GetAsync("/api/config/usage"));
        Assert.True(usage.Bytes <= 0.011 * 1073741824, "usage under watermark after purge");
        await client.PutAsJsonAsync(
            "/api/config",
            new { recordingRetentionDays = 30, recordingWatermarkGb = 0, alarmRetentionDays = 365, auditRetentionDays = 365, accessRetentionDays = 365 });
    }

    private sealed record RetentionRunBody(int AgePurged, int WatermarkPurged, long BytesFreed, long AlarmPurged, long AuditPurged = 0, long AudioPurged = 0, long DoorEventPurged = 0, long HeartbeatPurged = 0);

    private sealed record UsageBody(long Bytes, double Gb, int RetentionDays, double WatermarkGb, int AlarmRetentionDays, int AuditRetentionDays = 365, int AccessRetentionDays = 365);

    private sealed record ConfigBody2(bool AuthEnabled, int LockoutThreshold, int LockoutMinutes, int RecordingRetentionDays, double RecordingWatermarkGb, int AlarmRetentionDays, int AuditRetentionDays = 365, int AccessRetentionDays = 365, int AccessHeartbeatMissed = 3, int AccessCardExpiryDays = 7, bool AccessDeniedNotify = false);

    [Fact]
    public async Task Evidence_PackagesVerifiesAndLists()
    {
        var work = Path.Combine(_factory.RootDir, "evidence");
        Directory.CreateDirectory(work);
        var src = Path.Combine(work, "frame.jpg");
        await File.WriteAllBytesAsync(src, new byte[] { 1, 2, 3, 4, 5 });
        try
        {
            using var client = Client();
            var bad = await client.PostAsJsonAsync(
                "/api/evidence/package",
                new { bundleName = "", files = new[] { src } });
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            var packaged = await client.PostAsJsonAsync(
                "/api/evidence/package",
                new { bundleName = "test-bundle", files = new[] { src } });
            Assert.Equal(HttpStatusCode.OK, packaged.StatusCode);
            var pkg = await ReadAsync<EvidencePackageResult>(packaged);
            Assert.True(File.Exists(pkg.BundlePath));
            Assert.Equal(1, pkg.Items);
            Assert.False(string.IsNullOrWhiteSpace(pkg.BundleSha256));

            var missing = await client.PostAsJsonAsync(
                "/api/evidence/package",
                new { bundleName = "x", files = new[] { Path.Combine(work, "nope.jpg") } });
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

            var verified = await client.PostAsJsonAsync(
                "/api/evidence/verify",
                new { bundlePath = pkg.BundlePath });
            Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
            var vr = await ReadAsync<EvidenceVerifyResult>(verified);
            Assert.True(vr.Valid);
            Assert.Empty(vr.Failures);
            Assert.Single(vr.Items);

            var listed = await client.GetAsync("/api/evidence");
            var rows = await ReadAsync<List<EvidenceListItem>>(listed);
            Assert.Contains(rows, r => r.Status == "packaged" && r.Items == 1);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public async Task Evidence_RejectsBundleNameTraversalAndPathsOutsideAllowedRoots()
    {
        var work = Path.Combine(_factory.RootDir, "evidence-guard");
        Directory.CreateDirectory(work);
        var inside = Path.Combine(work, "inside.jpg");
        await File.WriteAllBytesAsync(inside, new byte[] { 9 });
        var outside = Path.Combine(_factory.OutsideDir, "outside.jpg");
        await File.WriteAllBytesAsync(outside, new byte[] { 9 });
        var traversal = Path.Combine(work, "..", "..", Path.GetFileName(_factory.OutsideDir), Path.GetFileName(outside));
        try
        {
            using var client = Client();

            foreach (var badName in new[] { "../evil", "a/b", "..", "C:\\evil" })
            {
                var named = await client.PostAsJsonAsync(
                    "/api/evidence/package",
                    new { bundleName = badName, files = new[] { inside } });
                Assert.Equal(HttpStatusCode.BadRequest, named.StatusCode);
            }

            var rejected = await client.PostAsJsonAsync(
                "/api/evidence/package",
                new { bundleName = "outside", files = new[] { outside } });
            Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

            var escaped = await client.PostAsJsonAsync(
                "/api/evidence/package",
                new { bundleName = "traversal", files = new[] { traversal } });
            Assert.Equal(HttpStatusCode.Forbidden, escaped.StatusCode);

            var verifyDenied = await client.PostAsJsonAsync(
                "/api/evidence/verify",
                new { bundlePath = outside });
            Assert.Equal(HttpStatusCode.Forbidden, verifyDenied.StatusCode);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private sealed record EvidencePackageResult(string BundlePath, string BundleSha256, int Items, string CreatedUtc);

    private sealed record EvidenceVerifyResult(bool Valid, bool Expired, IReadOnlyList<string> Failures, IReadOnlyList<EvidenceItemBody> Items);

    private sealed record EvidenceItemBody(string RelativePath, string Sha256, long SizeBytes, string Kind);

    private sealed record EvidenceListItem(int Id, string Status, string CreatedAt, string? LastVerifiedAt, int Items);

    [Fact]
    public async Task Backup_RunsCopySegmentsAndAdvanceCheckpoint()
    {
        var root = Path.Combine(_factory.RootDir, "backup");
        var src = Path.Combine(root, "src");
        Directory.CreateDirectory(src);
        var dst = Path.Combine(root, "dst");
        var content = new byte[4096];
        new Random(7).NextBytes(content);
        var filePath = Path.Combine(src, "ch1", "2021-01-02_000000.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        await File.WriteAllBytesAsync(filePath, content);
        var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();

        var segments = Service<SegmentRepository>();
        var id = segments.BeginSegment(1, "main", filePath, new DateTime(2021, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        segments.CompleteSegment(id, new DateTime(2021, 1, 2, 0, 10, 0, DateTimeKind.Utc), content.Length, 600, sha);

        try
        {
            using var client = Client();
            var bad = await client.PostAsJsonAsync(
                "/api/backup/run",
                new { sourceRoot = Path.Combine(root, "missing"), targetRoot = dst });
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            var once = await client.PostAsJsonAsync(
                "/api/backup/run",
                new { sourceRoot = src, targetRoot = dst });
            Assert.Equal(HttpStatusCode.OK, once.StatusCode);
            var result = await ReadAsync<BackupRunResultBody>(once);
            Assert.Equal(1, result.Scanned);
            Assert.Equal(1, result.Copied);
            Assert.Equal(content.Length, result.CopiedBytes);
            Assert.True(result.Advanced);

            var targetFile = Path.Combine(dst, "ch1", Path.GetFileName(filePath));
            Assert.True(File.Exists(targetFile), "backup file on target with mirror rel path");
            Assert.Equal(sha, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(targetFile))).ToLowerInvariant());

            var two = await client.PostAsJsonAsync(
                "/api/backup/run",
                new { sourceRoot = src, targetRoot = dst });
            var again = await ReadAsync<BackupRunResultBody>(two);
            Assert.Equal(0, again.Copied);

            var runsResp = await client.GetAsync("/api/backup/runs");
            var runs = await ReadAsync<List<BackupRunRecordBody>>(runsResp);
            Assert.True(runs.Count >= 2);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Backup_RejectsRootsOutsideAllowedRoots()
    {
        var outsideSrc = Path.Combine(_factory.OutsideDir, "src");
        Directory.CreateDirectory(outsideSrc);
        var outsideDst = Path.Combine(_factory.OutsideDir, "dst");
        var insideSrc = Path.Combine(_factory.RootDir, "guard-src");
        Directory.CreateDirectory(insideSrc);
        var insideDst = Path.Combine(_factory.RootDir, "guard-dst");
        try
        {
            using var client = Client();

            var badSource = await client.PostAsJsonAsync(
                "/api/backup/run",
                new { sourceRoot = outsideSrc, targetRoot = insideDst });
            Assert.Equal(HttpStatusCode.Forbidden, badSource.StatusCode);

            var badTarget = await client.PostAsJsonAsync(
                "/api/backup/run",
                new { sourceRoot = insideSrc, targetRoot = outsideDst });
            Assert.Equal(HttpStatusCode.Forbidden, badTarget.StatusCode);
        }
        finally
        {
            Directory.Delete(outsideSrc, recursive: true);
            Directory.Delete(insideSrc, recursive: true);
        }
    }

    private sealed record BackupRunResultBody(int Scanned, int Copied, long CopiedBytes, int Failed, bool Advanced);

    [Fact]
    public async Task Door_EventsQueryFilters()
    {
        var doors = Service<DoorEventRepository>();
        doors.Insert(3, 1, "CARD-1", "In", true, "ok", new DateTime(2026, 1, 5, 8, 0, 0, DateTimeKind.Utc));
        doors.Insert(3, 2, "CARD-2", "Out", false, "denied", new DateTime(2026, 1, 5, 8, 5, 0, DateTimeKind.Utc), "T<05>DEADBEEF");

        using var client = Client();
        var allResp = await client.GetAsync("/api/door/events?from=2026-01-05T00:00:00Z&to=2026-01-06T00:00:00Z");
        Assert.Equal(HttpStatusCode.OK, allResp.StatusCode);
        var all = await ReadAsync<List<DoorEventItem>>(allResp);
        Assert.Equal(2, all.Count);
        Assert.Equal("CARD-2", all[0].CardId);
        // §163：查詢要帶回控制器原始回應（raw），Web 刷卡記錄頁才看得到原始 hex。
        Assert.Equal("T<05>DEADBEEF", all[0].Raw);

        // 依門過濾：只回 doorId=1 的那一筆（門 2 被排除）。
        var byDoor = await ReadAsync<List<DoorEventItem>>(
            await client.GetAsync("/api/door/events?from=2026-01-05T00:00:00Z&to=2026-01-06T00:00:00Z&doorId=1"));
        Assert.Single(byDoor);
        Assert.Equal("CARD-1", byDoor[0].CardId);
        Assert.Equal(string.Empty, byDoor[0].Raw);

        var denied = await ReadAsync<List<DoorEventItem>>(
            await client.GetAsync("/api/door/events?from=2026-01-05T00:00:00Z&to=2026-01-06T00:00:00Z&granted=false"));
        Assert.Single(denied);
        Assert.False(denied[0].Granted);

        var empty = await ReadAsync<List<DoorEventItem>>(
            await client.GetAsync("/api/door/events?from=2026-01-05T00:00:00Z&to=2026-01-06T00:00:00Z&card=CARD-9"));
        Assert.Empty(empty);
    }

    private sealed record DoorEventItem(long Id, int DeviceId, int DoorId, string CardId, string Direction, bool Granted, string Reason, string OccurredAtUtc, string Raw);

    [Fact]
    public async Task Detections_ListAndSummary()
    {
        var detects = Service<DetectionRepository>();
        try
        {
            detects.AddBatch(
            [
                new HeliVMS.Shared.Models.DetectionRecord { ChannelId = 1, Class = "person", Confidence = 0.95f, X = 0.1f, Y = 0.2f, W = 0.3f, H = 0.4f, DetectedUtc = new DateTime(2026, 3, 4, 8, 0, 0, DateTimeKind.Utc) },
                new HeliVMS.Shared.Models.DetectionRecord { ChannelId = 1, Class = "vehicle", Confidence = 0.4f, X = 0.5f, Y = 0.5f, W = 0.2f, H = 0.1f, DetectedUtc = new DateTime(2026, 3, 4, 8, 1, 0, DateTimeKind.Utc) },
            ]);

            using var client = Client();
            var listResp = await client.GetAsync("/api/detections?from=2026-03-04T07:00:00Z&to=2026-03-04T09:00:00Z");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var list = await ReadAsync<List<DetectionItem>>(listResp);
            Assert.Equal(2, list.Count);

            var high = await ReadAsync<List<DetectionItem>>(
                await client.GetAsync("/api/detections?from=2026-03-04T07:00:00Z&to=2026-03-04T09:00:00Z&minConfidence=0.9"));
            Assert.Single(high);
            Assert.Equal("person", high[0].Class);

            var summary = await ReadAsync<List<DetectionSummaryItem>>(
                await client.GetAsync("/api/detections/summary?from=2026-03-04T07:00:00Z&to=2026-03-04T09:00:00Z"));
            Assert.Contains(summary, s => s.Class == "person" && s.Count == 1);
            Assert.Contains(summary, s => s.Class == "vehicle" && s.Count == 1);
        }
        finally
        {
            detects.DeleteBefore(DateTime.MaxValue);
        }
    }

    private sealed record DetectionItem(long Id, int ChannelId, string Class, float Confidence, float X, float Y, float W, float H, string DetectedUtc);
    private sealed record DetectionSummaryItem(string Class, int Count);

    [Fact]
    public async Task Notifications_ListRecent()
    {
        var logs = Service<NotificationLogRepository>();
        logs.Add(1, "motion", "webhook", true, 1, "delivered");
        logs.Add(1, "siren", "smtp", false, 3, "retry exceeded");

        using var client = Client();
        var resp = await client.GetAsync("/api/notifications?limit=500");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var items = await ReadAsync<List<NotificationLogItem>>(resp);
        Assert.Equal(2, items.Count);
        Assert.Contains(items, n => n.EventType == "motion" && n.Route == "webhook" && n.Ok);
        Assert.Contains(items, n => n.EventType == "siren" && n.Route == "smtp" && !n.Ok && n.Attempts == 3);
    }

    private sealed record NotificationLogItem(long Id, string TsUtc, int ChannelId, string EventType, string Route, bool Ok, int Attempts, string? Detail);

    [Fact]
    public async Task Exports_EnqueueAndList()
    {
        using var client = Client();
        var bad = await client.PostAsJsonAsync(
            "/api/exports",
            new { channelId = 1, stream = "main", fromUtc = "2026-05-01T00:00:00Z", toUtc = "2026-04-01T00:00:00Z" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/exports",
            new { channelId = 1, stream = "main", fromUtc = "2026-05-01T00:00:00Z", toUtc = "2026-05-01T01:00:00Z" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var job = await ReadAsync<ExportJobItem>(created);
        Assert.Equal("queued", job.Status);

        var list = await ReadAsync<List<ExportJobItem>>(await client.GetAsync("/api/exports"));
        Assert.Contains(list, j => j.Id == job.Id && j.Status == "queued" && j.ChannelId == 1);
    }

    private sealed record ExportJobItem(long Id, int ChannelId, string Stream, string StartUtc, string EndUtc, string Status, string? OutputPath, long? FileSizeBytes, string? Sha256, string? Error, string CreatedUtc);

    private sealed record ExportVerifyItem(bool ReceiptExists, bool HashMatches, bool SignatureValid, bool SignerMatched, bool SelfAssertedKey, string? Signer, bool Valid, string? Detail);

    private sealed record SigningKeyHistoryItem(string Fingerprint, string PublicKeyPem, string RetiredUtc);

    private sealed record SigningKeyStatusItem(string CurrentFingerprint, string CurrentPublicKeyPem, IReadOnlyList<string> TrustedFingerprints, IReadOnlyList<SigningKeyHistoryItem> History);

    private sealed record SigningKeyRotateResult(string PreviousFingerprint, string NewFingerprint, string RotatedUtc);

    [Fact]
    public async Task SigningKeys_RotateKeepsOldReceiptsVerifiable_AndNeverExposesThePrivateKey()
    {
        using var client = Client();
        var receipts = Service<ExportReceiptService>();

        var before = await ReadAsync<SigningKeyStatusItem>(await client.GetAsync("/api/evidence/signing-keys"));
        Assert.Equal(64, before.CurrentFingerprint.Length);
        Assert.Contains("PUBLIC KEY", before.CurrentPublicKeyPem);
        Assert.DoesNotContain("PRIVATE KEY", before.CurrentPublicKeyPem);
        Assert.Empty(before.History);

        // 產出一個舊金鑰簽的收據。
        var clip = Path.Combine(Path.GetTempPath(), $"helivms-rotate-{Guid.NewGuid():N}.mp4");
        await File.WriteAllTextAsync(clip, "clip-bytes");
        try
        {
            receipts.Write(clip, ExportReceiptCodec.ComputeSha256(clip)!, 10, 1, 1, "main",
                new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 5, 1, 1, 0, 0, DateTimeKind.Utc),
                DateTime.UtcNow);

            var badActor = await client.PostAsJsonAsync("/api/evidence/signing-keys/rotate", new { actor = "  " });
            Assert.Equal(HttpStatusCode.BadRequest, badActor.StatusCode);

            var rotated = await client.PostAsJsonAsync("/api/evidence/signing-keys/rotate", new { actor = "operator-jane" });
            Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
            var rotation = await ReadAsync<SigningKeyRotateResult>(rotated);
            Assert.Equal(before.CurrentFingerprint, rotation.PreviousFingerprint);
            Assert.NotEqual(before.CurrentFingerprint, rotation.NewFingerprint);

            var after = await ReadAsync<SigningKeyStatusItem>(await client.GetAsync("/api/evidence/signing-keys"));
            Assert.Equal(rotation.NewFingerprint, after.CurrentFingerprint);
            Assert.Single(after.History);
            Assert.Equal(before.CurrentFingerprint, after.History[0].Fingerprint);
            Assert.Equal(2, after.TrustedFingerprints.Count);

            // 換發之後，舊收據仍可驗證——這是 M241 的核心保證。
            var raw = await (await client.GetAsync("/api/evidence/signing-keys")).Content.ReadAsStringAsync();
            Assert.DoesNotContain("PRIVATE KEY", raw);
            var report = ExportReceiptCodec.Verify(clip, new TrustedSignerSet(after.TrustedFingerprints));
            Assert.True(report.Valid);
            Assert.False(report.SelfAssertedKey);
        }
        finally
        {
            File.Delete(clip);
            File.Delete(ExportReceiptCodec.ReceiptPath(clip));
        }
    }

    [Fact]
    public async Task ExportVerify_DefaultsToTrustingHistoricalSigningKeys()
    {
        using var client = Client();
        var receipts = Service<ExportReceiptService>();
        var clip = Path.Combine(Path.GetTempPath(), $"helivms-verify-hist-{Guid.NewGuid():N}.mp4");
        await File.WriteAllTextAsync(clip, "clip-bytes");
        try
        {
            receipts.Write(clip, ExportReceiptCodec.ComputeSha256(clip)!, 10, 1, 1, "main",
                new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 5, 1, 1, 0, 0, DateTimeKind.Utc),
                DateTime.UtcNow);
            receipts.RotateSigningKey("operator-jane");

            var job = await client.PostAsJsonAsync(
                "/api/exports",
                new { channelId = 1, stream = "main", fromUtc = "2026-05-01T00:00:00Z", toUtc = "2026-05-01T01:00:00Z" });
            var created = await ReadAsync<ExportJobItem>(job);
            Store.Execute(
                "UPDATE export_jobs SET status = 'done', output_path = $o WHERE id = $id;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$o", clip);
                    cmd.Parameters.AddWithValue("$id", created.Id);
                });

            // 不帶 signer → 預設信任現行＋歷史，舊收據仍有效（不是 self-asserted）。
            var verified = await ReadAsync<ExportVerifyItem>(await client.GetAsync($"/api/exports/{created.Id}/verify"));
            Assert.True(verified.Valid);
            Assert.False(verified.SelfAssertedKey);

            // 明確給一個無關指紋 → 仍然拒絕。
            var wrong = await client.GetAsync($"/api/exports/{created.Id}/verify?signer={new string('a', 64)}");
            var rejected = await ReadAsync<ExportVerifyItem>(wrong);
            Assert.False(rejected.Valid);
            Assert.False(rejected.SignerMatched);
        }
        finally
        {
            File.Delete(clip);
            File.Delete(ExportReceiptCodec.ReceiptPath(clip));
        }
    }

    [Fact]
    public async Task ExportVerify_ReportsReceiptState_WithoutLeakingTheHostPath()
    {
        using var client = Client();

        var missing = await client.GetAsync("/api/exports/999999/verify");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var queued = await client.PostAsJsonAsync(
            "/api/exports",
            new { channelId = 1, stream = "main", fromUtc = "2026-05-01T00:00:00Z", toUtc = "2026-05-01T01:00:00Z" });
        var job = await ReadAsync<ExportJobItem>(queued);

        // 尚未完成、沒有輸出檔：明確拒絕，而不是回一份看起來像有效的報告。
        var notReady = await client.GetAsync($"/api/exports/{job.Id}/verify");
        Assert.Equal(HttpStatusCode.BadRequest, notReady.StatusCode);
        Assert.Contains("尚未產生匯出檔", await notReady.Content.ReadAsStringAsync());

        var clip = Path.Combine(Path.GetTempPath(), $"helivms-export-verify-{Guid.NewGuid():N}.mp4");
        await File.WriteAllTextAsync(clip, "clip-bytes");
        try
        {
            var sha = ExportReceiptCodec.ComputeSha256(clip)!;
            new ExportReceiptService(Store).Write(
                clip, sha, new FileInfo(clip).Length, 1, 1, "main",
                new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 5, 1, 1, 0, 0, DateTimeKind.Utc),
                DateTime.UtcNow);
            Store.Execute(
                "UPDATE export_jobs SET status = 'done', output_path = $o WHERE id = $id;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$o", clip);
                    cmd.Parameters.AddWithValue("$id", job.Id);
                });

            var verified = await ReadAsync<ExportVerifyItem>(await client.GetAsync($"/api/exports/{job.Id}/verify"));
            Assert.True(verified.ReceiptExists);
            Assert.True(verified.HashMatches);
            Assert.True(verified.SignatureValid);
            Assert.True(verified.Valid);

            // 不帶 signer → 預設信任本機簽章金鑰（現行＋歷史），所以不是 self-asserted。
            Assert.False(verified.SelfAssertedKey);
            Assert.Equal(64, verified.Signer!.Length);

            var signer = new ExportReceiptService(Store).SignerFingerprint();
            var matched = await client.GetAsync($"/api/exports/{job.Id}/verify?signer={signer}");
            Assert.False((await ReadAsync<ExportVerifyItem>(matched)).SelfAssertedKey);

            var wrong = await client.GetAsync($"/api/exports/{job.Id}/verify?signer={new string('a', 64)}");
            Assert.False((await ReadAsync<ExportVerifyItem>(wrong)).Valid);

            // 回應不得帶出主機絕對路徑。
            var raw = await (await client.GetAsync($"/api/exports/{job.Id}/verify")).Content.ReadAsStringAsync();
            Assert.DoesNotContain(clip, raw);

            File.WriteAllText(clip, "clip-bytes-tampered");
            var tampered = await ReadAsync<ExportVerifyItem>(await client.GetAsync($"/api/exports/{job.Id}/verify"));
            Assert.False(tampered.HashMatches);
            Assert.False(tampered.Valid);
        }
        finally
        {
            File.Delete(clip);
            File.Delete(ExportReceiptCodec.ReceiptPath(clip));
        }
    }

    [Fact]
    public async Task AuthProviders_Crud()
    {
        using var client = Client();
        var badKind = await client.PostAsJsonAsync(
            "/api/auth/providers",
            new { name = "saml", kind = "saml", configJson = "{}", enabled = true });
        Assert.Equal(HttpStatusCode.BadRequest, badKind.StatusCode);

        var badJson = await client.PostAsJsonAsync(
            "/api/auth/providers",
            new { name = "ad", kind = "ldap", configJson = "not json", enabled = true });
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/auth/providers",
            new { name = "corp-ad", kind = "ldap", configJson = "{\"host\":\"ldap.corp\",\"base\":\"dc=corp\"}", enabled = true });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var item = await ReadAsync<AuthProviderItem>(created);
        Assert.Equal("corp-ad", item.Name);
        Assert.Equal("ldap", item.Kind);

        var list = await ReadAsync<List<AuthProviderItem>>(await client.GetAsync("/api/auth/providers"));
        Assert.Contains(list, p => p.Name == "corp-ad" && p.Enabled);

        var toggle = await client.PutAsJsonAsync($"/api/auth/providers/{item.Id}", new { enabled = false });
        Assert.Equal(HttpStatusCode.OK, toggle.StatusCode);
        var after = await ReadAsync<List<AuthProviderItem>>(await client.GetAsync("/api/auth/providers"));
        Assert.Contains(after, p => p.Id == item.Id && !p.Enabled);

        var nf = await client.DeleteAsync("/api/auth/providers/999999");
        Assert.Equal(HttpStatusCode.NotFound, nf.StatusCode);

        var del = await client.DeleteAsync($"/api/auth/providers/{item.Id}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);
        var gone = await ReadAsync<List<AuthProviderItem>>(await client.GetAsync("/api/auth/providers"));
        Assert.DoesNotContain(gone, p => p.Id == item.Id);
    }

    private sealed record AuthProviderItem(int Id, string Name, string Kind, bool Enabled, string ConfigJson, string CreatedAt);

    [Fact]
    public async Task LegalHolds_AddRevoke()
    {
        using var client = Client();
        var bad = await client.PostAsJsonAsync(
            "/api/legal-holds",
            new { channelId = 1, fromUtc = "2026-06-01T00:00:00Z", toUtc = "2026-05-01T00:00:00Z", reason = "x", createdBy = "test" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/legal-holds",
            new { channelId = 1, fromUtc = "2026-06-01T00:00:00Z", toUtc = "2026-06-02T00:00:00Z", reason = "案件 A", createdBy = "auditor" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var hold = await ReadAsync<LegalHoldItem>(created);
        Assert.True(hold.Active);

        var active = await ReadAsync<List<LegalHoldItem>>(await client.GetAsync("/api/legal-holds/active"));
        Assert.Contains(active, h => h.Id == hold.Id);

        var revoke = await client.PutAsJsonAsync($"/api/legal-holds/{hold.Id}/revoke", new { by = "auditor", reason = "結案" });
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        var gone = await ReadAsync<List<LegalHoldItem>>(await client.GetAsync("/api/legal-holds/active"));
        Assert.DoesNotContain(gone, h => h.Id == hold.Id);

        var all = await ReadAsync<List<LegalHoldItem>>(await client.GetAsync("/api/legal-holds"));
        var after = Assert.Single(all, h => h.Id == hold.Id);
        Assert.False(after.Active);
        Assert.Equal("auditor", after.RevokedBy);
    }

    private sealed record LegalHoldItem(long Id, int ChannelId, string FromUtc, string ToUtc, string Reason, string CreatedBy, string CreatedAtUtc, string? RevokedAtUtc, string? RevokedBy, string? RevokedReason, bool Active);

    [Fact]
    public async Task AlertRules_Crud()
    {
        using var client = Client();
        var bad = await client.PostAsJsonAsync("/api/alert-rules", new { name = "" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/alert-rules",
            new { name = "夜間動態", eventType = "motion", channelId = 2, frames = 0, minEventsInWindow = 2 });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var rule = await ReadAsync<AlertRuleItem>(created);
        Assert.True(rule.Enabled);

        var list = await ReadAsync<List<AlertRuleItem>>(await client.GetAsync("/api/alert-rules"));
        Assert.Contains(list, r => r.Id == rule.Id && r.EventType == "motion");

        var toggle = await client.PutAsJsonAsync($"/api/alert-rules/{rule.Id}/enabled", new { enabled = false });
        Assert.Equal(HttpStatusCode.OK, toggle.StatusCode);
        var after = await ReadAsync<List<AlertRuleItem>>(await client.GetAsync("/api/alert-rules"));
        Assert.Contains(after, r => r.Id == rule.Id && !r.Enabled);

        var nf = await client.DeleteAsync("/api/alert-rules/999999");
        Assert.Equal(HttpStatusCode.NotFound, nf.StatusCode);

        var del = await client.DeleteAsync($"/api/alert-rules/{rule.Id}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);
        var gone = await ReadAsync<List<AlertRuleItem>>(await client.GetAsync("/api/alert-rules"));
        Assert.DoesNotContain(gone, r => r.Id == rule.Id);
    }

    private sealed record AlertRuleItem(long Id, string Name, string? EventType, int? ChannelId, string? Keyword, string? Channels, bool Enabled, string? MatchEventTypes, int FrameMinutes, int MinEventsInWindow);

    [Fact]
    public async Task Shares_CreateRevoke()
    {
        var resource = Path.Combine(_factory.RootDir, "share-source.mp4");
        await File.WriteAllBytesAsync(resource, new byte[] { 1, 2, 3 });
        try
        {
            using var client = Client();
            var bad = await client.PostAsJsonAsync(
                "/api/shares",
                new { kind = "bogus", resourcePath = resource });
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            var missing = await client.PostAsJsonAsync(
                "/api/shares",
                new { kind = "segment", resourcePath = Path.Combine(_factory.RootDir, "nope.mp4") });
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

            var created = await client.PostAsJsonAsync(
                "/api/shares",
                new { kind = "segment", resourcePath = resource, label = "深夜動態", maxUses = 3 });
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            var share = await ReadAsync<ShareItem>(created);
            Assert.True(share.Active);
            Assert.False(string.IsNullOrWhiteSpace(share.Token));

            var list = await ReadAsync<List<ShareItem>>(await client.GetAsync("/api/shares"));
            Assert.Contains(list, s => s.Id == share.Id && s.Kind == "segment");

            var revoke = await client.PutAsJsonAsync($"/api/shares/{share.Id}/revoke", new { });
            Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
            var after = await ReadAsync<List<ShareItem>>(await client.GetAsync("/api/shares"));
            Assert.Contains(after, s => s.Id == share.Id && !s.Active && s.Revoked);

            var del = await client.DeleteAsync($"/api/shares/{share.Id}");
            Assert.Equal(HttpStatusCode.OK, del.StatusCode);
            var gone = await ReadAsync<List<ShareItem>>(await client.GetAsync("/api/shares"));
            Assert.DoesNotContain(gone, s => s.Id == share.Id);
        }
        finally
        {
            File.Delete(resource);
        }
    }

    [Fact]
    public async Task Shares_RejectsResourceOutsideAllowedRoots()
    {
        var outside = Path.Combine(_factory.OutsideDir, "share.mp4");
        var traversal = Path.Combine(_factory.RootDir, "..", Path.GetFileName(_factory.OutsideDir), "share.mp4");
        await File.WriteAllBytesAsync(outside, new byte[] { 1, 2, 3 });
        try
        {
            using var client = Client();

            var denied = await client.PostAsJsonAsync(
                "/api/shares",
                new { kind = "segment", resourcePath = outside });
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

            var escaped = await client.PostAsJsonAsync(
                "/api/shares",
                new { kind = "segment", resourcePath = traversal });
            Assert.Equal(HttpStatusCode.Forbidden, escaped.StatusCode);

            var stored = Service<ShareLinkRepository>().List();
            Assert.DoesNotContain(stored, s => s.ResourcePath == outside || s.ResourcePath == traversal);
        }
        finally
        {
            File.Delete(outside);
        }
    }

    private sealed record ShareItem(int Id, string Token, string Kind, string ResourcePath, string? Label, string? CreatedBy, string? ExpiresAt, int MaxUses, int UseCount, bool Revoked, bool Active);

    [Fact]
    public async Task Redactions_AddListRemove()
    {
        using var client = Client();
        var bad = await client.PostAsJsonAsync(
            "/api/redactions",
            new { sourceType = "video", refId = 1, channelId = 1, occurredAtUtc = "2026-07-01T00:00:00Z", x = 0, y = 0, width = -5, height = 5, filled = true });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/redactions",
            new { sourceType = "clip", refId = 9, channelId = 1, occurredAtUtc = "2026-07-01T00:00:00Z", x = 10, y = 20, width = 50, height = 60, filled = true });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var item = await ReadAsync<RedactionItem>(created);
        Assert.Equal("clip", item.SourceType);

        var bySource = await ReadAsync<List<RedactionItem>>(
            await client.GetAsync("/api/redactions?sourceType=clip&refId=9"));
        Assert.Contains(bySource, r => r.Id == item.Id && r.Width == 50);

        var byTime = await ReadAsync<List<RedactionItem>>(
            await client.GetAsync("/api/redactions?from=2026-07-01T00:00:00Z&to=2026-07-02T00:00:00Z"));
        Assert.Contains(byTime, r => r.Id == item.Id);

        var nf = await client.DeleteAsync("/api/redactions/999999");
        Assert.Equal(HttpStatusCode.NotFound, nf.StatusCode);

        var del = await client.DeleteAsync($"/api/redactions/{item.Id}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);
        var gone = await ReadAsync<List<RedactionItem>>(
            await client.GetAsync("/api/redactions?sourceType=clip&refId=9"));
        Assert.DoesNotContain(gone, r => r.Id == item.Id);
    }

    private sealed record RedactionItem(long Id, string SourceType, long RefId, int ChannelId, string OccurredAtUtc, int X, int Y, int Width, int Height, bool Filled, string CreatedAtUtc);

    [Fact]
    public async Task Replication_StatusListsJobs()
    {
        using var client = Client();
        var repo = Service<OffsiteReplicationRepository>();
        var src = Path.Combine(Path.GetTempPath(), "helivms-src-" + Guid.NewGuid().ToString("N"));
        var dst = Path.Combine(Path.GetTempPath(), "helivms-dst-" + Guid.NewGuid().ToString("N"));
        var id = repo.Upsert(src, dst, 60, true);
        repo.SetRunResult(id, false, "複製失敗 1 檔");

        var rows = await ReadAsync<List<ReplicationItem>>(await client.GetAsync("/api/replication"));
        var job = Assert.Single(rows, j => j.Id == id);
        Assert.Equal(60, job.IntervalMinutes);
        Assert.True(job.Enabled);
        Assert.Equal("FAILED", job.LastResult);
        Assert.Equal("複製失敗 1 檔", job.LastError);
        Assert.Equal(1, job.ConsecutiveFailures);
        Assert.NotNull(job.LastRunUtc);
    }

    private sealed record ReplicationItem(long Id, string SourcePath, string DestinationPath, int IntervalMinutes, bool Enabled, string? LastRunUtc, string? LastResult, string? LastError, int ConsecutiveFailures, bool Due);

    [Fact]
    public async Task AlarmBoard_TriageAndDisposition()
    {
        using var client = Client();
        var events = Service<AlarmEventRepository>();
        var triage = Service<AlarmTriageRepository>();
        var evId = events.Insert(1, "motion", DateTime.UtcNow.AddHours(-1), null, "M146 面板測試");
        triage.SetTriage(evId, AlarmPriority.High, DateTime.UtcNow.AddMinutes(-5), "ops", DateTime.UtcNow);

        var summary0 = await ReadAsync<AlarmBoardSummaryItem>(await client.GetAsync("/api/alarm-board/summary"));
        Assert.True(summary0.Pending >= 1);

        var board = await ReadAsync<List<AlarmBoardItem>>(await client.GetAsync("/api/alarm-board?take=500"));
        var row = Assert.Single(board, b => b.EventId == evId);
        Assert.Equal("high", row.Priority);
        Assert.True(row.Overdue);
        Assert.Equal("ops", row.Owner);

        var bad = await client.PutAsJsonAsync(
            $"/api/alarm-board/{evId}/triage",
            new { priority = "omg" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var disp = await client.PutAsJsonAsync(
            $"/api/alarm-board/{evId}/disposition",
            new { status = "false_alarm", assignedTo = (string?)null, note = "誤報" });
        Assert.Equal(HttpStatusCode.OK, disp.StatusCode);

        var after = await ReadAsync<List<AlarmBoardItem>>(await client.GetAsync("/api/alarm-board?take=500"));
        Assert.DoesNotContain(after, b => b.EventId == evId);
        var summary1 = await ReadAsync<AlarmBoardSummaryItem>(await client.GetAsync("/api/alarm-board/summary"));
        Assert.True(summary1.FalseAlarm >= 1);
    }

    [Fact]
    public async Task Get_SystemMetrics_ReturnsProcessSnapshot()
    {
        var client = Client();
        var resp = await client.GetAsync("/api/system-metrics");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode     ); var snap = await ReadAsync<SystemMetricsItem>(resp);
        Assert.False(string.IsNullOrWhiteSpace(snap.CapturedAtUtc));
        Assert.True(snap.UptimeMinutes >= 0);
        Assert.True(snap.WorkingSetMb > 0);
        Assert.True(snap.ManagedHeapMb >= 0);
        Assert.InRange(snap.CpuPercent, 0, 100);


        var disks = snap.Disks ?? [];
        Assert.NotEmpty(disks);
        Assert.All(disks, d =>
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Name));
            Assert.True(d.TotalMb >= 0);
            Assert.True(d.FreeMb >= 0);
            Assert.False(string.IsNullOrWhiteSpace(d.Format));
            Assert.True(d.FreeMb <= d.TotalMb, $"{d.Name} 可用不得超過總量");
        });
    }

    [Fact]
    public async Task Get_SystemMetricsHistory_ReturnsTrendPoints()
    {
        var client = Client();
        var resp = await client.GetAsync("/api/system-metrics/history");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var history = await ReadAsync<List<SystemMetricsTrendItem>>(resp);
        Assert.NotNull(history);
        Assert.All(history, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.CapturedAtUtc));
            Assert.True(p.WorkingSetGb > 0);
        });
    }

    [Fact]
    public async Task Get_SystemMetricsDiskHistory_ReturnsDiskTrendPoints()
    {
        var client = Client();
        var resp = await client.GetAsync("/api/system-metrics/disks/history");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var history = await ReadAsync<List<SystemDiskCapacityItem>>(resp);
        Assert.NotNull(history);
        Assert.All(history, p =>
        {
            Assert.False(string.IsNullOrWhiteSpace(p.Name));
            Assert.True(p.FreeMb >= 0);
            Assert.True(p.TotalMb >= 0);
            Assert.True(p.FreeMb <= p.TotalMb, $"{p.Name} 可用不得超過總量");
        });
    }

    [Fact]
    public async Task Post_ClipSearch_ReturnsTopKHits()
    {
        var client = Client();
        var resp = await client.PostAsJsonAsync(
            "/api/clip/search",
            new { vector = new[] { 0.8f, 0.2f }, topK = 10 });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var hits = await ReadAsync<List<ClipHitItem>>(resp);
        Assert.NotNull(hits);
    }

    [Fact]
    public async Task Post_ClipSearch_EmptyVectorRejected()
    {
        var client = Client();
        var resp = await client.PostAsJsonAsync("/api/clip/search", new { vector = Array.Empty<float>() });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Get_Root_WithBasicAuth_ReturnsQctekDevicePage()
    {
        // QCC 的裝置探測：GET /＋Basic admin:admin（實測捕獲）——要回 QCV8001 的
        // root.html 逐位元組版本（445 bytes、UTF-8 BOM、title 就是型號）加上
        // Server 標頭；否則 QCC 報「無法確認型號與協定」，且畫面上無線索可診斷。
        var client = Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", "YWRtaW46YWRtaW4=");

        var resp = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(resp.Headers.TryGetValues("Server", out var serverValues), "裝置頁回應必須帶 Server 標頭");
        Assert.Equal("QCV8001", Assert.Single(serverValues!));
        var htmlBytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.Equal(445, htmlBytes.Length);                                             // 真機 root.html 的長度
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, htmlBytes.Take(3).ToArray());      // UTF-8 BOM（真機位元組）
        Assert.Contains("<title>QCV8001</title>", System.Text.Encoding.UTF8.GetString(htmlBytes));
    }

    [Fact]
    public async Task Get_DvrInfo_ReturnsQctekProductTags()
    {
        var resp = await Client().GetAsync("/DVR_Info.htm");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var html = await resp.Content.ReadAsStringAsync();
        Assert.Contains("<ProductName> QCV8001", html);
        Assert.Contains("<ProductVersion>", html);
    }

    [Fact]
    public async Task Get_Root_WithoutAuth_StillReturnsSpa()
    {
        // 瀏覽器開首頁（無 Basic）不受攔截影響——SPA 照常（不是裝置頁）。
        var resp = await Client().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var html = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("<title>QCV8001</title>", html);
    }

    [Fact]
    public async Task Post_ImageSearch_WithoutQuery_ReturnsBadRequest()
    {
        // 沒有查詢影像也沒有指紋：必須是 400 而不是「0 筆命中」——
        // 靜默空結果會讓操作員以為這段時間真的沒有相似畫面。
        var resp = await Client().PostAsJsonAsync("/api/image-search", new { channelId = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Post_ImageSearch_BadHash_ReturnsBadRequest()
    {
        var resp = await Client().PostAsJsonAsync("/api/image-search", new
        {
            channelId = 1,
            queryHashHex = "not-a-hash",
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Post_ImageSearch_RangeOver24h_ReturnsBadRequest()
    {
        var resp = await Client().PostAsJsonAsync("/api/image-search", new
        {
            channelId = 1,
            queryHashHex = "0123456789abcdef",
            fromUtc = "2026-11-01T00:00:00Z",
            toUtc = "2026-11-03T00:00:00Z",
        });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Post_ImageSearch_NoSegments_ReturnsEmptyHits()
    {
        // 合法請求、該頻道沒有錄影：200 ＋ 空清單（「這段時間沒有」是正常結果，不是錯誤）。
        var resp = await Client().PostAsJsonAsync("/api/image-search", new
        {
            channelId = 999,
            queryHashHex = "0123456789abcdef",
            fromUtc = "2026-11-01T00:00:00Z",
            toUtc = "2026-11-02T00:00:00Z",
        });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var result = await ReadAsync<ImageSearchResponse>(resp);
        Assert.NotNull(result);
        Assert.Empty(result!.Hits);
    }

    [Fact]
    public async Task Post_ClipSearch_DimensionMismatchReportsConflictInsteadOfEmptyResults()
    {
        // M242：模型換版後索引會停在舊維度。若這裡靜默回空陣列，
        // 使用者會誤判成「沒有相似影片」，而不是「索引需要重建」。
        var client = Client();
        var indexed = await client.PostAsJsonAsync("/api/clip/index", new { sourceType = "event", refId = 1, vector = new[] { 0.9f, 0.1f } });
        Assert.Equal(HttpStatusCode.OK, indexed.StatusCode);

        var resp = await client.PostAsJsonAsync("/api/clip/search", new { vector = new[] { 0.8f, 0.2f, 0.3f, 0.4f } });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Post_ClipIndex_TextIsEmbeddedOnServerAndSearchable()
    {
        // §14.1 #8：呼叫端沒有模型時，帶文字即可索引／檢索，伺服器端就地編碼。
        // 共用測試資料庫：先清空向量，免得與其他測試（2/4 維）的 StoredDimension 互相干擾。
        var client = Client();
        var vectors = Service<EmbeddingRepository>();
        vectors.Clear();
        try
        {
            var index = await client.PostAsJsonAsync(
                "/api/clip/index", new { sourceType = "event", refId = 55, text = "後門強行開啟" });
            Assert.Equal(HttpStatusCode.OK, index.StatusCode);

            var resp = await client.PostAsJsonAsync("/api/clip/search", new { text = "後門強行開啟" });

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var hits = await ReadAsync<List<ClipHitItem>>(resp);
            Assert.Contains(hits, h => h.RefId == 55 && h.SourceType == "event");
        }
        finally
        {
            vectors.Clear();
        }
    }

    [Fact]
    public async Task Post_SemanticSearch_TextQueryEmbedsOnServer()
    {
        // §14.7 #7＋§14.1 #8：語意端點只給文字時，伺服器端編碼查詢，向量命中仍要回查來源後設資料。
        var client = Client();
        var vectors = Service<EmbeddingRepository>();
        vectors.Clear();
        try
        {
            var doorId = Service<DoorEventRepository>().Insert(
                1, 1, "CARD-EMB", "In", true, "approved", new DateTime(2026, 9, 22, 8, 0, 0, DateTimeKind.Utc));
            var index = await client.PostAsJsonAsync(
                "/api/clip/index", new { sourceType = "door", refId = doorId, text = "後門強行開啟" });
            Assert.Equal(HttpStatusCode.OK, index.StatusCode);

            var resp = await client.PostAsJsonAsync("/api/events/search/semantic", new { q = "後門強行開啟" });

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var page = await ReadAsync<ApiEndpoints.Paged<SemanticSearchHit>>(resp);
            Assert.Contains(page.Items, h => h.Source == ForensicSource.Door && h.SourceId == doorId);
        }
        finally
        {
            vectors.Clear();
        }
    }

    [Fact]
    public async Task Device_Crud_ListUpdateDelete()
    {
        var client = Client();

        var add = await client.PostAsJsonAsync("/api/devices", new
        {
            name = "ApiCam",
            ip = "192.168.9.9",
            port = 8000,
            username = "admin",
            password = "pw",
            vendor = "V",
            enabled = true,
            actor = "apitest",
        });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var added = await ReadAsync<IdBody>(add);

        var list = await client.GetAsync("/api/devices");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var rows = await ReadAsync<List<DeviceItemBody>>(list);
        Assert.Contains(rows, r => r.Id == added.Id && r.Name == "ApiCam");

        var put = await client.PutAsJsonAsync($"/api/devices/{added.Id}", new
        {
            name = "ApiCam2",
            ip = "192.168.9.10",
            port = 554,
            vendor = "V2",
            enabled = false,
            actor = "apitest",
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        var del = await client.DeleteAsync($"/api/devices/{added.Id}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);

        var list2 = await client.GetAsync("/api/devices");
        var rows2 = await ReadAsync<List<DeviceItemBody>>(list2);
        Assert.DoesNotContain(rows2, r => r.Id == added.Id);
    }

    [Fact]
    public async Task Put_Device_UpdatesCredentials_ButPartialUpdateKeepsThem()
    {
        var client = Client();

        var add = await client.PostAsJsonAsync("/api/devices", new
        {
            name = "CredCam",
            ip = "192.168.7.77",
            port = 554,
            username = "olduser",
            password = "oldpass",
            vendor = "V",
            enabled = true,
            actor = "apitest",
        });
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var added = await ReadAsync<IdBody>(add);
        var devices = Service<DeviceRepository>();

        // 1) 只改名稱（不帶帳密）→ 既有憑證必須保留。
        //    若此處被清空，使用者單純改個名稱就會讓該頻道之後再也連不上。
        var rename = await client.PutAsJsonAsync($"/api/devices/{added.Id}", new
        {
            name = "CredCamRenamed",
            ip = "192.168.7.77",
            port = 554,
            vendor = "V",
            enabled = true,
            actor = "apitest",
        });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        var kept = devices.GetRtspCredentials(added.Id);
        Assert.Equal("olduser", kept.Username);
        Assert.Equal("oldpass", kept.Password);

        // 2) 明確帶入新帳密 → 應該真的更新。
        var withCreds = await client.PutAsJsonAsync($"/api/devices/{added.Id}", new
        {
            name = "CredCamRenamed",
            ip = "192.168.7.77",
            port = 554,
            username = "newuser",
            password = "newpass",
            vendor = "V",
            enabled = true,
            actor = "apitest",
        });
        Assert.Equal(HttpStatusCode.OK, withCreds.StatusCode);

        var updated = devices.GetRtspCredentials(added.Id);
        Assert.Equal("newuser", updated.Username);
        Assert.Equal("newpass", updated.Password);

        // 3) 只改密碼 → 使用者名稱應保留，不被清成空字串。
        var pwOnly = await client.PutAsJsonAsync($"/api/devices/{added.Id}", new
        {
            name = "CredCamRenamed",
            ip = "192.168.7.77",
            port = 554,
            password = "pw2",
            vendor = "V",
            enabled = true,
            actor = "apitest",
        });
        Assert.Equal(HttpStatusCode.OK, pwOnly.StatusCode);

        var pwOnlyCreds = devices.GetRtspCredentials(added.Id);
        Assert.Equal("newuser", pwOnlyCreds.Username);
        Assert.Equal("pw2", pwOnlyCreds.Password);

        // 4) 密碼不可出現在任何 API 回應中（清單回應不得洩漏憑證）。
        var list = await client.GetAsync("/api/devices");
        var raw = await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("newpass", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("pw2", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("oldpass", raw, StringComparison.Ordinal);

        await client.DeleteAsync($"/api/devices/{added.Id}");
    }

    [Fact]
    public async Task Clip_IndexRoundTrip_Delete()
    {
        var client = Client();

        var index = await client.PostAsJsonAsync("/api/clip/index", new
        {
            sourceType = "event",
            refId = 901,
            label = "motion",
            vector = new[] { 0.5f, 0.5f },
        });
        Assert.Equal(HttpStatusCode.OK, index.StatusCode);

        var get = await client.GetAsync("/api/clip/event/901");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var body = await ReadAsync<ClipVectorBody>(get);
        Assert.NotNull(body.Vector);
        Assert.Equal(2, body.Vector.Length);

        var del = await client.DeleteAsync("/api/clip/event/901");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);

        var miss = await client.GetAsync("/api/clip/event/901");
        Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);
    }

    [Fact]
    public async Task Post_SearchFuse_ReturnsMergedRanking()
    {
        var client = Client();
        var resp = await client.PostAsJsonAsync("/api/search/fuse", new
        {
            items = new[]
            {
                new { key = "alarm:1", textScore = 0.9, vectorScore = (double?)null },
                new { key = "alarm:2", textScore = 0.0, vectorScore = (double?)0.9 },
            },
        });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var fused = await ReadAsync<List<FuseResultBody>>(resp);
        Assert.Equal(2, fused.Count);
        Assert.Equal("alarm:2", fused[0].Key);
    }

    private sealed record FuseResultBody(string Key, double Score);

    [Fact]
    public async Task Post_SemanticSearch_RequiresTextOrVector()
    {
        var client = Client();
        var resp = await client.PostAsJsonAsync("/api/events/search/semantic", new { });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Post_SemanticSearch_VectorOnly_ResolvesIndexedDoorEvent()
    {
        // §14.7 #7：向量命中落在文字查詢之外，端點仍要回查出中文片段與來源。
        var client = Client();
        var doorId = Service<DoorEventRepository>().Insert(
            1, 1, "CARD-SEM", "In", true, "approved", new DateTime(2026, 9, 22, 8, 0, 0, DateTimeKind.Utc));
        Service<EmbeddingRepository>().Upsert("door", doorId, "snapshot", new[] { 1f, 0f });

        var resp = await client.PostAsJsonAsync(
            "/api/events/search/semantic", new { vector = new[] { 1f, 0f } });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var page = await ReadAsync<ApiEndpoints.Paged<SemanticSearchHit>>(resp);
        Assert.Contains(page.Items, h => h.Source == ForensicSource.Door && h.SourceId == doorId && h.Text.Contains("CARD-SEM"));
    }

    [Fact]
    public async Task Audio_RoundTrip_Delete()
    {
        var client = Client();
        var payload = Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5 });

        var post = await client.PostAsJsonAsync("/api/audio", new
        {
            eventId = 707,
            channelId = 3,
            startedAtUtc = DateTime.UtcNow,
            durationMs = 2500,
            mime = "audio/ogg",
            bytes = payload,
        });
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);

        var get = await client.GetAsync("/api/audio/event/707");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var body = await ReadAsync<AudioItemBody>(get);
        Assert.Equal(707, body.EventId);
        Assert.Equal(3, body.ChannelId);
        Assert.Equal(2500, body.DurationMs);
        Assert.Equal("audio/ogg", body.Mime);
        Assert.Equal(64, body.Sha256.Length);

        var list = await client.GetAsync($"/api/audio?from={DateTime.UtcNow.AddHours(-1):O}&to={DateTime.UtcNow.AddHours(1):O}");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Contains(await ReadAsync<List<AudioItemBody>>(list), a => a.EventId == 707);

        var del = await client.DeleteAsync("/api/audio/event/707");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);

        var miss = await client.GetAsync("/api/audio/event/707");
        Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);
    }

    private sealed record AudioItemBody(long EventId, long ChannelId, DateTime StartedAtUtc, int DurationMs, string Mime, string Sha256);

    private sealed record ClipVectorBody(float[] Vector);

    private sealed record IdBody(int Id);

    private sealed record LongIdBody(long Id);
    private sealed record DeviceItemBody(int Id, string Name, string Ip, int Port, string Vendor, bool Enabled);

    private sealed record ClipHitItem(long RefId, string SourceType, string? Label, double Score);

    private sealed record ImageSearchHitItem(long SegmentId, DateTime OccurredAtUtc, int Distance);
    private sealed record ImageSearchResponse(int Count, DateTime FromUtc, DateTime ToUtc, List<ImageSearchHitItem> Hits);

    private sealed record SystemMetricsTrendItem(string CapturedAtUtc, double WorkingSetGb);
    private sealed record SystemDiskCapacityItem(string CapturedAtUtc, string Name, long FreeMb, long TotalMb);

    private sealed record AlarmBoardItem(long EventId, int ChannelId, string EventType, string StartUtc, string Status, string Priority, string? DueUtc, string? Owner, string? AssignedTo, bool Overdue);
    private sealed record AlarmBoardSummaryItem(int Pending, int Acknowledged, int Actioned, int FalseAlarm, int Overdue);

    private sealed record BackupRunRecordBody(
        long Id,
        System.DateTime RunAt,
        string SourceRoot,
        string TargetRoot,
        System.DateTime? CheckpointUtc,
        int CopiedCount,
        long CopiedBytes,
        int FailedCount,
        string? Detail);

    [Fact]
    public async Task Audit_QueriesAndExportsCsv()
    {
        var ops = Service<AuditLogRepository>();
        ops.Record("tester", "login.ok", "auth", "user", 1, "role=admin", DateTime.UtcNow.AddHours(-2));
        ops.Record("admin", "settings.set", "config", "settings", null, "auth.enabled=1,包含,逗號", DateTime.UtcNow.AddMinutes(-5));

        using var client = Client();
        var list = await client.GetAsync("/api/audit?category=config");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = await ReadAsync<PagedBody<AuditEntry>>(list);
        Assert.Contains(page.Items, e => e.Category == "config" && e.Detail!.Contains(",逗號"));

        var noKey = await client.GetAsync("/api/audit?category=config&from=9999-01-01T00:00:00Z&to=2000-01-01T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);

        var csv = await client.GetAsync("/api/audit/export.csv?category=config");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8 BOM leading");
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("settings.set", text);
        Assert.Contains("\"auth.enabled=1,包含,逗號\"", text);
    }

    [Fact]
    public async Task DailyReport_AggregatesRecordingTrendAndEvents()
    {
        var dayFrom = new DateTime(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var dayTo = dayFrom.AddDays(1);
        var segments = Service<SegmentRepository>();
        var id = segments.BeginSegment(1, "main", "/tmp/a.mp4", dayFrom.AddHours(2));
        segments.CompleteSegment(id, dayFrom.AddHours(3), 64 * 1024 * 1024, 3600, "sha");
        Service<AlarmEventRepository>().Insert(1, "motion", dayFrom.AddHours(2).AddMinutes(10), detail: "x");
        Service<AlarmEventRepository>().Insert(1, "offline", dayFrom.AddHours(2).AddMinutes(20), detail: "y");

        using var client = Client();
        var response = await client.GetAsync(
            $"/api/reports/daily?from={HttpUtility(dayFrom)}&to={HttpUtility(dayTo)}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await ReadAsync<DailyReportBody>(response);
        Assert.Equal(2, report.Recording.Count);
        var seeded = report.Recording.First(r => r.ChannelId == 1);
        Assert.True(seeded.Hours > 0, "seeded one-hour segment");
        Assert.Contains(report.Events, e => e.EventType == "motion");
        Assert.Equal(1, report.Disconnects);

        var bad = await client.GetAsync(
            $"/api/reports/daily?from={HttpUtility(dayTo)}&to={HttpUtility(dayFrom)}");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task RecordingSchedules_CrudAndValidation()
    {
        using var client = Client();
        var created = await client.PostAsJsonAsync(
            "/api/recording/schedules",
            new ApiEndpoints.ScheduleUpsertRequest(1, 0b0111110, 9 * 60, 17 * 60, true));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var row = await ReadAsync<ScheduleBody>(created);
        Assert.True(row.Id > 0);
        Assert.Equal(0b0111110, row.DaysMask);
        // §237：錄影排程的位元是 bit0＝週日，62＝週一～週五；Days 一律 0＝週日…6＝週六。
        Assert.Equal([1, 2, 3, 4, 5], row.Days);
        Assert.Equal("週一～週五（5 天）", row.DaysText);

        var listResp = await client.GetAsync("/api/recording/schedules");
        var list = await ReadAsync<List<ScheduleBody>>(listResp);
        Assert.Single(list);

        var badMask = await client.PostAsJsonAsync(
            "/api/recording/schedules",
            new ApiEndpoints.ScheduleUpsertRequest(1, 128, 0, 60, true));
        Assert.Equal(HttpStatusCode.BadRequest, badMask.StatusCode);

        var badRange = await client.PostAsJsonAsync(
            "/api/recording/schedules",
            new ApiEndpoints.ScheduleUpsertRequest(1, 1, 120, 60, true));
        Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);

        var del = await client.DeleteAsync($"/api/recording/schedules/{row.Id}");
        Assert.Equal(HttpStatusCode.OK, del.StatusCode);
        var afterResp = await client.GetAsync("/api/recording/schedules");
        var after = await ReadAsync<List<ScheduleBody>>(afterResp);
        Assert.Empty(after);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/recording/schedules/{row.Id}")).StatusCode);
    }

    [Fact]
    public async Task Patrols_CrudAndValidation()
    {
        using var client = Client();
        var bad = await client.PostAsJsonAsync(
            "/api/patrols",
            new ApiEndpoints.PatrolUpsertRequest("", 1, true, "09:00", "17:00",
                [new ApiEndpoints.PatrolStepBody("P1", 5)]));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/patrols",
            new ApiEndpoints.PatrolUpsertRequest("日巡", 1, true, null, null,
                [
                    new ApiEndpoints.PatrolStepBody("P1", 5),
                    new ApiEndpoints.PatrolStepBody("P2", 8),
                ]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await ReadAsync<CreatedBody>(created)).Id;

        var listResp = await client.GetAsync("/api/patrols");
        var list = await ReadAsync<List<PatrolBody>>(listResp);
        var patrol = Assert.Single(list);
        Assert.Equal("日巡", patrol.Name);
        Assert.Equal(2, patrol.Steps.Count);
        Assert.Equal("00:00", patrol.WindowStart);

        var updated = await client.PutAsJsonAsync(
            $"/api/patrols/{id}",
            new ApiEndpoints.PatrolUpsertRequest("日巡", 1, false, "08:00", "18:00",
                [new ApiEndpoints.PatrolStepBody("P1", 5)]));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var afterResp = await client.GetAsync("/api/patrols");
        var after = await ReadAsync<List<PatrolBody>>(afterResp);
        Assert.False(after[0].Enabled);
        Assert.Equal("08:00-18:00", $"{after[0].WindowStart}-{after[0].WindowEnd}");

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/patrols/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/patrols/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync(
                $"/api/patrols/{id}",
                new ApiEndpoints.PatrolUpsertRequest("x", 2, true, null, null, null))).StatusCode);
    }

    private sealed record CreatedBody(long Id);

    private sealed record PatrolBody(
        long? Id,
        string Name,
        int ChannelId,
        bool Enabled,
        string WindowStart,
        string WindowEnd,
        IReadOnlyList<PrtStepBody> Steps);

    private sealed record PrtStepBody(string PresetName, int DwellSeconds);

    private sealed record DailyReportBody(
        IReadOnlyList<RecordingRow> Recording,
        IReadOnlyList<CapacityRow> Capacity,
        long Disconnects,
        IReadOnlyList<EventCountRow> Events);

    private sealed record RecordingRow(int ChannelId, string ChannelName, double Hours, long Bytes);

    private sealed record CapacityRow(string Day, long Bytes, double Hours);

    private sealed record EventCountRow(string EventType, long Count);

    private sealed record PagedBody<T>(IReadOnlyList<T> Items, int Count);

    private sealed record ScheduleBody(
        long Id,
        int ChannelId,
        int DaysMask,
        int StartMinute,
        int EndMinute,
        bool Enabled,
        IReadOnlyList<int>? Days = null,
        string? DaysText = null);

    private sealed record AuditEntry(long Id, string Actor, string Action, string Category, string? TargetType, long? TargetId, string? Detail);

    private sealed record ConfigBody(bool AuthEnabled, int LockoutThreshold, int LockoutMinutes);

    private sealed record AccountItem(int Id, string Username, string Role, string? DisplayName, bool Enabled, bool Locked);

    private sealed record LoginBody(string Role, string? DisplayName, string? Token);

    private sealed record SystemMetricsItem(
        string? CapturedAtUtc,
        int UptimeMinutes,
        double WorkingSetMb,
        double ManagedHeapMb,
        double CpuPercent,
        IReadOnlyList<SystemDiskItem> Disks);

    private sealed record SystemDiskItem(string Name, string Format, long TotalMb, long FreeMb, long? UsableMb);

    private static string HttpUtility(DateTime utc) =>
        Uri.EscapeDataString(utc.ToString("o"));
}