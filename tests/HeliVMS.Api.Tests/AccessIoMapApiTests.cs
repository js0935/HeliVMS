using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §451 門禁×IO×地圖整合 API：門↔IO 角色（GET／PUT）、刷卡觸發器（CRUD＋乾跑 /test）、
/// 地圖關聯線與分區（CRUD、唯一鍵 409）、時間軸（door_events＋alarm_events 合併排序）。
/// </summary>
public sealed class AccessIoMapApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessIoMapApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private async Task<long> CreateDoorAsync(HttpClient client, int address)
    {
        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest($"控制器{address}", $"192.168.1.{100 + address}"));
        var deviceId = (await device.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, address, $"門{address}"));
        return (await door.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
    }

    private int SeedIoChannel(string direction = "DO")
    {
        using var store = new SqliteStore(_factory.DbPath);
        store.Initialize();
        var io = new IoRepository(store);
        var deviceId = io.AddDevice($"模組{Guid.NewGuid():N}", "127.0.0.1");
        return io.AddChannel(deviceId, direction, 1, $"{direction} 1");
    }

    private int SeedMap()
    {
        using var store = new SqliteStore(_factory.DbPath);
        store.Initialize();
        return new MapRepository(store).AddMap("一樓", "floor1.png", 100, 100);
    }

    private static Dictionary<string, long> IdOf(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long>>(json)!;

    [Fact]
    public async Task 表單選項端點回傳IO通道與地圖清單()
    {
        using var client = Client();
        var channel = SeedIoChannel("DI");
        var mapId = SeedMap();

        var channels = await client.GetFromJsonAsync<List<ApiEndpoints.IoChannelOptionBody>>("/api/io/channels");
        Assert.Contains(channels!, c => c.Id == channel && c.Direction == "DI");

        var maps = await client.GetFromJsonAsync<List<ApiEndpoints.MapSummaryBody>>("/api/maps");
        Assert.Contains(maps!, m => m.Id == mapId && m.Name == "一樓");
    }

    [Fact]
    public async Task 門IO角色未設定時回空清單且找不到門回404()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 1);

        var body = await client.GetFromJsonAsync<ApiEndpoints.DoorIoLinksBody>($"/api/access/doors/{doorId}/io-links");
        Assert.Equal(doorId, body!.DoorId);
        Assert.Empty(body.Links);

        var missing = await client.GetAsync("/api/access/doors/999999/io-links");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var putMissing = await client.PutAsJsonAsync(
            "/api/access/doors/999999/io-links",
            new ApiEndpoints.AccessDoorIoLinksRequest(new List<ApiEndpoints.AccessDoorIoLinkRequest>()));
        Assert.Equal(HttpStatusCode.NotFound, putMissing.StatusCode);
    }

    [Fact]
    public async Task 門IO角色PUT寫入更新清除並寫稽核()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 2);
        var sensorChannel = SeedIoChannel("DI");
        var lockChannel = SeedIoChannel("DO");

        var first = await client.PutAsJsonAsync(
            $"/api/access/doors/{doorId}/io-links",
            new ApiEndpoints.AccessDoorIoLinksRequest(new List<ApiEndpoints.AccessDoorIoLinkRequest>
            {
                new("door_sensor", IoChannelId: sensorChannel, ActiveLow: true),
                new("lock_relay", IoChannelId: lockChannel, PulseSeconds: 5, Comment: "電鎖"),
            }));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var saved = await first.Content.ReadFromJsonAsync<ApiEndpoints.DoorIoLinksBody>();
        Assert.Equal(2, saved!.Links.Count);
        var sensor = saved.Links.Single(l => l.Role == "door_sensor");
        Assert.Equal(sensorChannel, sensor.IoChannelId);
        Assert.True(sensor.ActiveLow);
        var lockRelay = saved.Links.Single(l => l.Role == "lock_relay");
        Assert.Equal(5, lockRelay.PulseSeconds);
        Assert.Equal("電鎖", lockRelay.Comment);

        // 只留 lock_relay：其他角色被清除。
        var second = await client.PutAsJsonAsync(
            $"/api/access/doors/{doorId}/io-links",
            new ApiEndpoints.AccessDoorIoLinksRequest(new List<ApiEndpoints.AccessDoorIoLinkRequest>
            {
                new("lock_relay", IoChannelId: lockChannel, PulseSeconds: 8),
            }));
        var reduced = await second.Content.ReadFromJsonAsync<ApiEndpoints.DoorIoLinksBody>();
        Assert.Single(reduced!.Links);
        Assert.Equal(8, reduced.Links[0].PulseSeconds);

        using var store = new SqliteStore(_factory.DbPath);
        var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.door.io_links" });
        Assert.True(audit.Count >= 2);
    }

    [Fact]
    public async Task 門IO角色PUT未知角色回400()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 3);
        var channel = SeedIoChannel("DO");

        var response = await client.PutAsJsonAsync(
            $"/api/access/doors/{doorId}/io-links",
            new ApiEndpoints.AccessDoorIoLinksRequest(new List<ApiEndpoints.AccessDoorIoLinkRequest>
            {
                new("unknown_role", IoChannelId: channel),
            }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 觸發器CRUD與驗證錯誤及找不到回404()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 4);
        var channel = SeedIoChannel("DO");

        var created = await client.PostAsJsonAsync(
            "/api/access/io-triggers",
            new ApiEndpoints.AccessIoTriggerRequest("放行電鎖", doorId, "granted", "pulse", IoChannelId: channel, PulseSeconds: 3, DelayMs: 100, CooldownSec: 5));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var trigger = await created.Content.ReadFromJsonAsync<ApiEndpoints.IoTriggerBody>();
        Assert.Equal("pulse", trigger!.Action);
        Assert.Equal(3, trigger.PulseSeconds);
        Assert.Equal(100, trigger.DelayMs);

        var listed = await client.GetFromJsonAsync<List<ApiEndpoints.IoTriggerBody>>($"/api/access/io-triggers?doorId={doorId}");
        Assert.Single(listed!);

        var updated = await client.PutAsJsonAsync(
            $"/api/access/io-triggers/{trigger.Id}",
            new ApiEndpoints.AccessIoTriggerRequest("放行電鎖", doorId, "granted", "on", IoChannelId: channel));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var afterUpdate = await updated.Content.ReadFromJsonAsync<ApiEndpoints.IoTriggerBody>();
        Assert.Equal("on", afterUpdate!.Action);

        var badAction = await client.PostAsJsonAsync(
            "/api/access/io-triggers",
            new ApiEndpoints.AccessIoTriggerRequest("壞動作", doorId, "granted", "blink", IoChannelId: channel));
        Assert.Equal(HttpStatusCode.BadRequest, badAction.StatusCode);

        var noTarget = await client.PostAsJsonAsync(
            "/api/access/io-triggers",
            new ApiEndpoints.AccessIoTriggerRequest("沒目標", doorId, "granted", "pulse"));
        Assert.Equal(HttpStatusCode.BadRequest, noTarget.StatusCode);

        var putMissing = await client.PutAsJsonAsync(
            "/api/access/io-triggers/999999",
            new ApiEndpoints.AccessIoTriggerRequest("不存在", doorId, "granted", "pulse", IoChannelId: channel));
        Assert.Equal(HttpStatusCode.NotFound, putMissing.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/io-triggers/{trigger.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var deletedAgain = await client.DeleteAsync($"/api/access/io-triggers/{trigger.Id}");
        Assert.Equal(HttpStatusCode.NotFound, deletedAgain.StatusCode);

        using var store = new SqliteStore(_factory.DbPath);
        var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.io_trigger.create" });
        Assert.NotEmpty(audit);
    }

    [Fact]
    public async Task 觸發器乾跑匹配回傳命中與略過原因且不寫DO()
    {
        using var client = Client();
        var doorA = await CreateDoorAsync(client, 5);
        var doorB = await CreateDoorAsync(client, 6);
        var channel = SeedIoChannel("DO");
        var created = await client.PostAsJsonAsync(
            "/api/access/io-triggers",
            new ApiEndpoints.AccessIoTriggerRequest("乾跑", doorA, "granted", "pulse", IoChannelId: channel, PulseSeconds: 2));
        var trigger = (await created.Content.ReadFromJsonAsync<ApiEndpoints.IoTriggerBody>())!;

        var matched = await client.PostAsJsonAsync(
            $"/api/access/io-triggers/{trigger.Id}/test",
            new ApiEndpoints.AccessIoTriggerTestRequest(doorA, "A100", "In"));
        Assert.Equal(HttpStatusCode.OK, matched.StatusCode);
        var matchedBody = System.Text.Json.JsonDocument.Parse(await matched.Content.ReadAsStringAsync()).RootElement;
        Assert.True(matchedBody.GetProperty("matched").GetBoolean());
        Assert.Equal("None", matchedBody.GetProperty("skip").GetString());
        Assert.True(matchedBody.GetProperty("dryRun").GetBoolean());

        var mismatch = await client.PostAsJsonAsync(
            $"/api/access/io-triggers/{trigger.Id}/test",
            new ApiEndpoints.AccessIoTriggerTestRequest(doorB, "A100", "In"));
        var mismatchBody = System.Text.Json.JsonDocument.Parse(await mismatch.Content.ReadAsStringAsync()).RootElement;
        Assert.False(mismatchBody.GetProperty("matched").GetBoolean());
        Assert.Equal("DoorMismatch", mismatchBody.GetProperty("skip").GetString());

        var missing = await client.PostAsJsonAsync(
            "/api/access/io-triggers/999999/test",
            new ApiEndpoints.AccessIoTriggerTestRequest(doorA));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 地圖關聯線CRUD與唯一鍵回409及刪除找不到回404()
    {
        using var client = Client();
        var mapId = SeedMap();

        var created = await client.PostAsJsonAsync(
            $"/api/maps/{mapId}/links",
            new ApiEndpoints.MapLinkRequest("door", 7, "io_port", 9, "door_io", "電鎖"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var link = await created.Content.ReadFromJsonAsync<ApiEndpoints.MapLinkBody>();
        Assert.Equal("door_io", link!.LinkType);

        var duplicate = await client.PostAsJsonAsync(
            $"/api/maps/{mapId}/links",
            new ApiEndpoints.MapLinkRequest("door", 7, "io_port", 9, "door_io"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var badKind = await client.PostAsJsonAsync(
            $"/api/maps/{mapId}/links",
            new ApiEndpoints.MapLinkRequest("door", 7, "io_port", 9, "not_a_type"));
        Assert.Equal(HttpStatusCode.BadRequest, badKind.StatusCode);

        var listed = await client.GetFromJsonAsync<List<ApiEndpoints.MapLinkBody>>($"/api/maps/{mapId}/links");
        Assert.Single(listed!);

        var wrongMap = await client.DeleteAsync($"/api/maps/{mapId + 100}/links/{link.Id}");
        Assert.Equal(HttpStatusCode.NotFound, wrongMap.StatusCode);

        var deleted = await client.DeleteAsync($"/api/maps/{mapId}/links/{link.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/maps/{mapId}/links/{link.Id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var missingMap = await client.GetAsync("/api/maps/999999/links");
        Assert.Equal(HttpStatusCode.NotFound, missingMap.StatusCode);
    }

    [Fact]
    public async Task 地圖分區CRUD與驗證錯誤回400()
    {
        using var client = Client();
        var mapId = SeedMap();

        var created = await client.PostAsJsonAsync(
            $"/api/maps/{mapId}/zones",
            new ApiEndpoints.MapZoneRequest("機房", "[[0.1,0.1],[0.5,0.1],[0.5,0.5]]", Kind: "restricted", DoorIdsJson: "[1]", IoPortIdsJson: "[5]"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var zone = await created.Content.ReadFromJsonAsync<ApiEndpoints.MapZoneBody>();
        Assert.Equal("restricted", zone!.Kind);
        Assert.Equal("[1]", zone.DoorIdsJson);

        var updated = await client.PutAsJsonAsync(
            $"/api/maps/{mapId}/zones/{zone.Id}",
            new ApiEndpoints.MapZoneRequest("機房二", "[[0,0],[1,0],[1,1]]", Kind: "evacuation"));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var badPolygon = await client.PostAsJsonAsync(
            $"/api/maps/{mapId}/zones",
            new ApiEndpoints.MapZoneRequest("兩點", "[[0,0],[1,1]]"));
        Assert.Equal(HttpStatusCode.BadRequest, badPolygon.StatusCode);

        var missingZone = await client.PutAsJsonAsync(
            "/api/maps/999999/zones/999999",
            new ApiEndpoints.MapZoneRequest("不存在", "[[0,0],[1,0],[1,1]]"));
        Assert.Equal(HttpStatusCode.NotFound, missingZone.StatusCode);

        var listed = await client.GetFromJsonAsync<List<ApiEndpoints.MapZoneBody>>($"/api/maps/{mapId}/zones");
        Assert.Single(listed!);

        var deleted = await client.DeleteAsync($"/api/maps/{mapId}/zones/{zone.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/maps/{mapId}/zones/{zone.Id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
    }

    [Fact]
    public async Task 地圖時間軸合併刷卡與警報事件並依時間新到舊()
    {
        using var client = Client();
        var mapId = SeedMap();
        var doorId = await CreateDoorAsync(client, 7);
        using var store = new SqliteStore(_factory.DbPath);
        store.Initialize();
        var now = DateTime.UtcNow;
        new DoorEventRepository(store).Insert(1, (int)doorId, "A100", "In", true, "ok", now.AddMinutes(-10));
        new DoorEventRepository(store).Insert(1, (int)doorId, "B200", "In", false, "unknown-card", now.AddMinutes(-1));
        new AlarmEventRepository(store).Insert(null, "io_input", now.AddMinutes(-5), null, "DI 觸發");

        var response = await client.GetAsync($"/api/maps/{mapId}/timeline?since={Uri.EscapeDataString(now.AddHours(-1).ToString("O"))}&limit=10");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(3, root.GetProperty("count").GetInt32());
        var items = root.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("door", items[0].GetProperty("kind").GetString());
        Assert.Equal("denied", items[0].GetProperty("status").GetString());
        Assert.Equal("alarm", items[1].GetProperty("kind").GetString());
        Assert.Equal("door", items[2].GetProperty("kind").GetString());
        Assert.Equal("granted", items[2].GetProperty("status").GetString());

        var limited = await client.GetAsync($"/api/maps/{mapId}/timeline?limit=1");
        var limitedRoot = System.Text.Json.JsonDocument.Parse(await limited.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(1, limitedRoot.GetProperty("count").GetInt32());

        var missing = await client.GetAsync("/api/maps/999999/timeline");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
