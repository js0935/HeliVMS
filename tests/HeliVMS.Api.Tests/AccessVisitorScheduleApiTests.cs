using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §282：訪客到期巡檢排程 API、簽到／簽離寫事件中心、立即巡檢會寫提醒與失效事件。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessVisitorScheduleApiTests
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

    private sealed record Status(bool Enabled, int WarnHours, int RetainDays);

    private sealed record RunBody(bool Ran, int Expiring, int Expired, int EventsWritten, int Purged, int OverdueReservationsCancelled);

    private sealed record IssueBody(long Id, string CardNo);

    [Fact]
    public async Task 排程狀態預設停用且儲存回讀與不合法值回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var initial = await client.GetFromJsonAsync<Status>("/api/access/visitors/schedule");
        Assert.False(initial!.Enabled);
        Assert.Equal(2, initial.WarnHours);

        foreach (var bad in new object[] { new { warnHours = 0 }, new { warnHours = 25 } })
        {
            var response = await client.PutAsJsonAsync("/api/access/visitors/schedule", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var ok = await client.PutAsJsonAsync("/api/access/visitors/schedule", new { enabled = true, warnHours = 6 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var saved = await ok.Content.ReadFromJsonAsync<Status>();
        Assert.True(saved!.Enabled);
        Assert.Equal(6, saved.WarnHours);
        Assert.Equal(6, (await client.GetFromJsonAsync<Status>("/api/access/visitors/schedule"))!.WarnHours);
    }

    [Fact]
    public async Task 立即巡檢會寫到期提醒與失效事件並更新狀態()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            var visitors = new AccessVisitorCardRepository(store);
            var now = DateTime.UtcNow;
            visitors.Issue("快到期", cardNo: "VIS500", validFromUtc: now.AddHours(-6), validToUtc: now.AddHours(1), nowUtc: now);
            visitors.Issue("已過期", cardNo: "VIS501", validFromUtc: now.AddHours(-10), validToUtc: now.AddHours(-1), nowUtc: now.AddHours(-10));
        }

        var run = await client.PostAsync("/api/access/visitors/schedule/run", null);

        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<RunBody>();
        Assert.True(body!.Ran);
        Assert.Equal(1, body.Expiring);
        Assert.Equal(1, body.Expired);
        Assert.Equal(2, body.EventsWritten);

        using var verify = Store(factory);
        var events = new AlarmEventRepository(verify).ListByRange(null, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
        Assert.Contains(events, e => e.EventType == EventTaxonomy.AccessVisitorExpiring && e.Detail!.Contains("cardNo=VIS500"));
        Assert.Contains(events, e => e.EventType == EventTaxonomy.AccessVisitorExpired && e.Detail!.Contains("cardNo=VIS501"));
        var expired = new AccessVisitorCardRepository(verify).List().Single(v => v.CardNo == "VIS501");
        Assert.Equal(AccessVisitorCardRules.StatusExpired, expired.Status);
        Assert.Single(new AuditLogRepository(verify).List(new AuditLogQuery { Action = "access.visitor.sweep" }));
    }

    [Fact]
    public async Task 簽到與簽離會寫訪客事件()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "甲訪客",
            cardNo = "VIS502",
            validFromUtc = DateTime.UtcNow.AddMinutes(-1),
            validToUtc = DateTime.UtcNow.AddHours(4),
            createCard = false,
        });
        var id = (await issue.Content.ReadFromJsonAsync<IssueBody>())!.Id;

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/access/visitors/{id}/check-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/access/visitors/{id}/check-out", null)).StatusCode);

        using var verify = Store(factory);
        var events = new AlarmEventRepository(verify).ListByRange(null, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
        Assert.Contains(events, e => e.EventType == EventTaxonomy.AccessVisitorCheckIn && e.Detail!.Contains("cardNo=VIS502;state=checkin"));
        Assert.Contains(events, e => e.EventType == EventTaxonomy.AccessVisitorCheckOut && e.Detail!.Contains("state=checkout"));
    }


    [Fact]
    public async Task 排程可設保留天數且不合法值回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var initial = await client.GetFromJsonAsync<Status>("/api/access/visitors/schedule");
        Assert.Equal(30, initial!.RetainDays);

        foreach (var bad in new object[] { new { retainDays = 0 }, new { retainDays = 3651 } })
        {
            var response = await client.PutAsJsonAsync("/api/access/visitors/schedule", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var ok = await client.PutAsJsonAsync("/api/access/visitors/schedule", new { retainDays = 7 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(7, (await ok.Content.ReadFromJsonAsync<Status>())!.RetainDays);
    }

    [Fact]
    public async Task 立即巡檢會清理超過保留天數的過期訪客記錄()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long oldId;
        long recentId;
        using (var store = Store(factory))
        {
            var visitors = new AccessVisitorCardRepository(store);
            var now = DateTime.UtcNow;
            (oldId, _) = visitors.Issue("久過期", validFromUtc: now.AddDays(-41), validToUtc: now.AddDays(-40), nowUtc: now.AddDays(-41));
            (recentId, _) = visitors.Issue("剛過期", validFromUtc: now.AddDays(-2), validToUtc: now.AddDays(-1), nowUtc: now.AddDays(-2));
        }

        var run = await client.PostAsync("/api/access/visitors/schedule/run", null);

        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<RunBody>();
        Assert.Equal(1, body!.Purged);
        using var verify = Store(factory);
        var remaining = new AccessVisitorCardRepository(verify).List().Select(static v => v.Id).ToHashSet();
        Assert.DoesNotContain(oldId, remaining);
        Assert.Contains(recentId, remaining);
    }


    [Fact]
    public async Task 立即巡檢會自動取消逾時未到的訪客預約()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long overdueId;
        using (var store = Store(factory))
        {
            var now = DateTime.UtcNow;
            overdueId = new AccessVisitorReservationRepository(store).Add(
                "逾時訪客",
                scheduledFromUtc: now.AddHours(-4),
                scheduledToUtc: now.AddHours(-1),
                nowUtc: now.AddHours(-4));
        }

        var run = await client.PostAsync("/api/access/visitors/schedule/run", null);

        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var body = await run.Content.ReadFromJsonAsync<RunBody>();
        Assert.Equal(1, body!.OverdueReservationsCancelled);
        using var verify = Store(factory);
        Assert.Equal(
            AccessVisitorReservationRules.StatusCancelled,
            new AccessVisitorReservationRepository(verify).Get(overdueId)!.Status);
        var events = new AlarmEventRepository(verify).ListByRange(null, DateTime.UtcNow.AddMinutes(-5), DateTime.UtcNow.AddMinutes(5));
        Assert.Contains(events, e => e.EventType == EventTaxonomy.AccessVisitorReservationExpired && e.Detail!.Contains("name=逾時訪客"));
    }
}
