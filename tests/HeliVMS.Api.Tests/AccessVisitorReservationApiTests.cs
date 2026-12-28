using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §286：訪客預約 API（新增、查詢、轉簽發、取消、刪除、驗證與稽核）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessVisitorReservationApiTests
{
    private const string Key = "helivms-dev-key";
    /// <summary>測試基準時刻（§317）：相對現在的整秒時刻往前 5 分鐘，避免硬編日期過期（時間炸彈）。</summary>
    private static readonly DateTime Now = TruncateToSecond(DateTime.UtcNow).AddMinutes(-5);

    private static DateTime TruncateToSecond(DateTime value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Kind);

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

    private sealed record Created(long Id);

    private sealed record Converted(long VisitorId, string CardNo);

    private sealed record ReservationBody(long Id, string VisitorName, string Status, long? ConvertedVisitorId);

    [Fact]
    public async Task 新增查詢轉簽發取消與刪除流程並寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var create = await client.PostAsJsonAsync("/api/access/visitor-reservations", new
        {
            visitorName = "甲訪客",
            company = "甲公司",
            hostName = "李接待",
            note = "預約測試",
            scheduledFromUtc = Now,
            scheduledToUtc = Now.AddHours(4),
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<Created>())!.Id;

        var list = await client.GetFromJsonAsync<List<ReservationBody>>("/api/access/visitor-reservations");
        var row = Assert.Single(list!);
        Assert.Equal("reserved", row.Status);

        var convert = await client.PostAsJsonAsync($"/api/access/visitor-reservations/{id}/convert", new { });
        Assert.Equal(HttpStatusCode.OK, convert.StatusCode);
        var converted = await convert.Content.ReadFromJsonAsync<Converted>();
        Assert.True(converted!.VisitorId > 0);
        Assert.StartsWith("V", converted.CardNo);

        var convertedList = await client.GetFromJsonAsync<List<ReservationBody>>("/api/access/visitor-reservations?status=converted");
        Assert.Equal(id, Assert.Single(convertedList!).Id);
        var cancelConverted = await client.PostAsync($"/api/access/visitor-reservations/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelConverted.StatusCode);

        var second = await client.PostAsJsonAsync("/api/access/visitor-reservations", new
        {
            visitorName = "乙訪客",
            scheduledFromUtc = Now,
            scheduledToUtc = Now.AddHours(2),
        });
        var secondId = (await second.Content.ReadFromJsonAsync<Created>())!.Id;
        var cancel = await client.PostAsync($"/api/access/visitor-reservations/{secondId}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("cancelled", (await cancel.Content.ReadFromJsonAsync<ReservationBody>())!.Status);

        var delete = await client.DeleteAsync($"/api/access/visitor-reservations/{secondId}");
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/access/visitor-reservations/{secondId}")).StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify);
        Assert.Equal(2, audit.List(new AuditLogQuery { Action = "access.visitor_reservation.create" }).Count);
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor_reservation.convert" }));
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor_reservation.cancel" }));
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor_reservation.delete" }));
        var visitor = new AccessVisitorCardRepository(verify).List().Single(v => v.Id == converted.VisitorId);
        Assert.Equal("甲訪客", visitor.VisitorName);
        Assert.Equal(Now.AddHours(4), visitor.ValidToUtc);
    }

    [Fact]
    public async Task 驗證錯誤回400與404與409()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var bad in new object[]
                 {
                     new { visitorName = "甲" },
                     new { visitorName = "", scheduledFromUtc = Now, scheduledToUtc = Now.AddHours(1) },
                     new { visitorName = "甲", scheduledFromUtc = Now, scheduledToUtc = Now },
                     new { visitorName = "甲", scheduledFromUtc = Now, scheduledToUtc = Now.AddDays(91) },
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/visitor-reservations", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/visitor-reservations?status=nope")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync("/api/access/visitor-reservations/999999/convert", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/access/visitor-reservations/999999/cancel", null)).StatusCode);

        var create = await client.PostAsJsonAsync("/api/access/visitor-reservations", new
        {
            visitorName = "丙訪客",
            scheduledFromUtc = Now,
            scheduledToUtc = Now.AddHours(1),
        });
        var id = (await create.Content.ReadFromJsonAsync<Created>())!.Id;
        await client.PostAsync($"/api/access/visitor-reservations/{id}/cancel", null);
        var convertCancelled = await client.PostAsJsonAsync($"/api/access/visitor-reservations/{id}/convert", new { });
        Assert.Equal(HttpStatusCode.Conflict, convertCancelled.StatusCode);
    }

    [Fact]
    public async Task 轉簽發可帶可通行門與指定卡號()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        var create = await client.PostAsJsonAsync("/api/access/visitor-reservations", new
        {
            visitorName = "丁訪客",
            scheduledFromUtc = DateTime.UtcNow,
            scheduledToUtc = DateTime.UtcNow.AddHours(3),
        });
        var id = (await create.Content.ReadFromJsonAsync<Created>())!.Id;

        var convert = await client.PostAsJsonAsync(
            $"/api/access/visitor-reservations/{id}/convert",
            new { cardNo = "VIS800", createCard = true, doorIds = new[] { doorId } });

        Assert.Equal(HttpStatusCode.OK, convert.StatusCode);
        var converted = await convert.Content.ReadFromJsonAsync<Converted>();
        Assert.Equal("VIS800", converted!.CardNo);
        using var verify = Store(factory);
        var card = new AccessCardRepository(verify).FindByCardNo("VIS800")!;
        Assert.Equal([doorId], new AccessPermissionRepository(verify).AllowedDoorIds(card.Id).OrderBy(static d => d).ToList());
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Action = "access.visitor_reservation.convert" });
        var entry = Assert.Single(audit);
        Assert.Contains("cardNo=VIS800;createCard=1;doors=1", entry.Detail);
    }
}
