using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §276：電梯樓層群組 ↔ 繼電器樓層對應 API（整群組取代、查詢、清除、驗證、稽核）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessElevatorRelayApiTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private sealed record LinkRow(long Id, string ElevatorNo, int RelayId);

    private sealed record ReplaceBody(string ElevatorNo, int Count, List<int> RelayIds);

    [Fact]
    public async Task 整群組取代查詢與清除()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var put = await client.PutAsJsonAsync("/api/access/elevator-relays/E1", new { relayIds = new[] { 5, 1, 5 } });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var body = await put.Content.ReadFromJsonAsync<ReplaceBody>();
        Assert.Equal("E1", body!.ElevatorNo);
        Assert.Equal(2, body.Count);
        Assert.Equal([1, 5], body.RelayIds);

        await client.PutAsJsonAsync("/api/access/elevator-relays/E2", new { relayIds = new[] { 7 } });

        var all = await client.GetFromJsonAsync<List<LinkRow>>("/api/access/elevator-relays");
        Assert.Equal(3, all!.Count);
        var e1 = await client.GetFromJsonAsync<List<LinkRow>>("/api/access/elevator-relays?elevator=E1");
        Assert.Equal([1, 5], e1!.Select(static l => l.RelayId).OrderBy(static id => id).ToList());

        var cleared = await client.DeleteAsync("/api/access/elevator-relays/E1");
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var clearedAgain = await client.DeleteAsync("/api/access/elevator-relays/E1");
        Assert.Equal(HttpStatusCode.NotFound, clearedAgain.StatusCode);
        Assert.Single((await client.GetFromJsonAsync<List<LinkRow>>("/api/access/elevator-relays"))!);
    }

    [Fact]
    public async Task 不合法樓層與空白群組回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var bad in new object[]
                 {
                     new { relayIds = new[] { 0 } },
                     new { relayIds = new[] { 97 } },
                     new { relayIds = new[] { 1, 97 } },
                 })
        {
            var response = await client.PutAsJsonAsync("/api/access/elevator-relays/E1", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var blank = await client.PutAsJsonAsync("/api/access/elevator-relays/%20", new { relayIds = new[] { 1 } });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
    }

    [Fact]
    public async Task 樓層群組對應操作會寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        await client.PutAsJsonAsync("/api/access/elevator-relays/E1", new { relayIds = new[] { 1, 5 } });
        await client.DeleteAsync("/api/access/elevator-relays/E1");

        using var store = new SqliteStore(factory.DbPath);
        store.Initialize();
        var audit = new AuditLogRepository(store);
        var replaced = Assert.Single(audit.List(new AuditLogQuery { Action = "access.elevator_relay.replace" }));
        Assert.Contains("elevatorNo=E1;count=2;relays=1,5", replaced.Detail);
        var cleared = Assert.Single(audit.List(new AuditLogQuery { Action = "access.elevator_relay.clear" }));
        Assert.Contains("elevatorNo=E1;deleted=2", cleared.Detail);
    }
}
