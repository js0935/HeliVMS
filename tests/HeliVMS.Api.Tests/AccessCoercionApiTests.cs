using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §280：反脅迫脅迫碼 API（CRUD、驗證、稽核）與模擬判定帶脅迫碼時的靜默警報。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessCoercionApiTests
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

    private sealed record EvalBody(bool Granted, string Reason, string ReasonCode, bool Recorded, bool? FloorAllowed);

    private static readonly DateTime At = new(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task 脅迫碼CRUD與驗證與稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var put = await client.PutAsJsonAsync("/api/access/duress-codes/001", new { code = "4321", enabled = true });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var list = await client.GetStringAsync("/api/access/duress-codes");
        Assert.Contains("\"cardNo\":\"001\"", list);
        Assert.Contains("\"duressCode\":\"4321\"", list);

        foreach (var bad in new object[]
                 {
                     new { code = "123" },
                     new { code = "123456789" },
                     new { code = "abcd" },
                     new { code = "" },
                 })
        {
            var response = await client.PutAsJsonAsync("/api/access/duress-codes/001", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var delete = await client.DeleteAsync("/api/access/duress-codes/001");
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        var deleteAgain = await client.DeleteAsync("/api/access/duress-codes/001");
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);

        using var store = Store(factory);
        var audit = new AuditLogRepository(store);
        var set = Assert.Single(audit.List(new AuditLogQuery { Action = "access.duress_code.set" }));
        Assert.Contains("cardNo=001;enabled=1;code=****", set.Detail);
        Assert.DoesNotContain("4321", set.Detail);
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.duress_code.delete" }));
    }

    [Fact]
    public async Task 模擬判定帶脅迫碼時照常放行但靜默寫事件()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("一樓門禁", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門", "In", true, compareCard: true);
            new AccessCardRepository(store).Add("00012345", "王小明");
            new AccessDuressCodeRepository(store).Set("00012345", "4321");
        }

        var response = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "00012345", atUtc = At, pin = "4321" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<EvalBody>();
        // 照常放行、不顯示錯誤（回應與一般放行相同）。
        Assert.True(body!.Granted);
        Assert.Equal("ok", body.ReasonCode);
        Assert.Equal("None", body.Reason);

        using var verify = Store(factory);
        var events = new AlarmEventRepository(verify).ListByRange(null, At.AddMinutes(-1), At.AddMinutes(1));
        var coercion = Assert.Single(events, e => e.EventType == EventTaxonomy.AccessCoercion);
        Assert.Equal(0, coercion.ChannelId);
        Assert.Contains($"kind=coercion;doorId={doorId};name=前門;cardNo=00012345", coercion.Detail);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Action = "access.coercion" });
        Assert.Single(audit);
    }

    [Fact]
    public async Task 密碼不符或未帶密碼時不寫脅迫事件()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("一樓門禁", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門", "In", true, compareCard: true);
            new AccessCardRepository(store).Add("00012345", "王小明");
            new AccessDuressCodeRepository(store).Set("00012345", "4321");
        }

        var wrong = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "00012345", atUtc = At, pin = "9999" });
        var none = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "00012345", atUtc = At });

        Assert.True((await wrong.Content.ReadFromJsonAsync<EvalBody>())!.Granted);
        Assert.True((await none.Content.ReadFromJsonAsync<EvalBody>())!.Granted);
        using var verify = Store(factory);
        var events = new AlarmEventRepository(verify).ListByRange(null, At.AddMinutes(-1), At.AddMinutes(1));
        Assert.DoesNotContain(events, e => e.EventType == EventTaxonomy.AccessCoercion);
        Assert.Empty(new AuditLogRepository(verify).List(new AuditLogQuery { Action = "access.coercion" }));
    }
}
