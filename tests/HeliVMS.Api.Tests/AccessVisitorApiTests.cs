using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §281：訪客／臨時卡 API（簽發可建卡、簽到／簽離／撤銷／刪除、更新、驗證、稽核、CSV）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessVisitorApiTests
{
    private const string Key = "helivms-dev-key";
    /// <summary>
    /// 測試基準時刻（§317）：原本硬編 2026-12-28 09:00 UTC，有效迄＝基準＋8 小時，
    /// 真實時間一過 17:00 UTC 狀態就被判 expired（時間炸彈）。改成相對現在的整秒時刻往前 5 分鐘，
    /// 任何時候跑都落在有效期間內；截到整秒是為了讓 ISO（毫秒）往返後仍與基準時刻完全相等。
    /// </summary>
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

    private sealed record IssueBody(long Id, string CardNo);

    private sealed record VisitorBody(long Id, string VisitorName, string Company, string CardNo, string Status);

    [Fact]
    public async Task 簽發可同時建立臨時卡並可查詢與匯出CSV()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "王訪客",
            company = "甲公司",
            hostName = "李接待",
            idNumber = "A123456",
            escort = "陳陪同",
            note = "測試",
            validFromUtc = Now,
            validToUtc = Now.AddHours(8),
            createCard = true,
        });

        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);
        var body = await issue.Content.ReadFromJsonAsync<IssueBody>();
        Assert.True(body!.Id > 0);
        Assert.StartsWith("V", body.CardNo);

        using (var store = Store(factory))
        {
            Assert.NotNull(new AccessCardRepository(store).FindByCardNo(body.CardNo));
        }

        var list = await client.GetFromJsonAsync<List<VisitorBody>>("/api/access/visitors");
        var row = Assert.Single(list!);
        Assert.Equal("王訪客", row.VisitorName);
        Assert.Equal("甲公司", row.Company);
        Assert.Equal("issued", row.Status);

        var csv = await client.GetAsync("/api/access/visitors/csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("訪客姓名,公司,被訪人,證件號,陪同人,卡號,有效起(UTC),有效迄(UTC),狀態,簽到(UTC),簽離(UTC),備註", text);
        Assert.Contains("王訪客", text);
    }

    [Fact]
    public async Task 簽到簽離撤銷與刪除流程並寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "甲訪客",
            cardNo = "VIS200",
            validFromUtc = DateTime.UtcNow.AddMinutes(-1),
            validToUtc = DateTime.UtcNow.AddHours(8),
            createCard = true,
        });
        var id = (await issue.Content.ReadFromJsonAsync<IssueBody>())!.Id;

        var checkIn = await client.PostAsync($"/api/access/visitors/{id}/check-in", null);
        Assert.Equal(HttpStatusCode.OK, checkIn.StatusCode);
        Assert.Equal("checked-in", (await checkIn.Content.ReadFromJsonAsync<VisitorBody>())!.Status);

        var checkOut = await client.PostAsync($"/api/access/visitors/{id}/check-out", null);
        Assert.Equal(HttpStatusCode.OK, checkOut.StatusCode);
        Assert.Equal("checked-out", (await checkOut.Content.ReadFromJsonAsync<VisitorBody>())!.Status);

        var revoke = await client.PostAsync($"/api/access/visitors/{id}/revoke", null);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.Equal("revoked", (await revoke.Content.ReadFromJsonAsync<VisitorBody>())!.Status);
        var revokeAgain = await client.PostAsync($"/api/access/visitors/{id}/revoke", null);
        Assert.Equal(HttpStatusCode.Conflict, revokeAgain.StatusCode);

        var delete = await client.DeleteAsync($"/api/access/visitors/{id}");
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        var deleteAgain = await client.DeleteAsync($"/api/access/visitors/{id}");
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);

        using var store = Store(factory);
        var audit = new AuditLogRepository(store);
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor.issue" }));
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor.checkin" }));
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor.checkout" }));
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor.revoke" }));
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.visitor.delete" }));
        Assert.False(new AccessCardRepository(store).FindByCardNo("VIS200")!.Enabled);
    }

    [Fact]
    public async Task 驗證與狀態錯誤回400與404與409()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var bad in new object[]
                 {
                     new { visitorName = "", validFromUtc = Now, validToUtc = Now.AddHours(1) },
                     new { visitorName = "甲", validFromUtc = Now, validToUtc = Now },
                     new { visitorName = "甲", validFromUtc = Now, validToUtc = Now.AddDays(91) },
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/visitors", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var badStatus = await client.GetAsync("/api/access/visitors?status=unknown");
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);

        var unknown = await client.PostAsync("/api/access/visitors/999999/check-in", null);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "乙訪客",
            validFromUtc = DateTime.UtcNow.AddMinutes(-1),
            validToUtc = DateTime.UtcNow.AddHours(2),
            createCard = false,
        });
        var id = (await issue.Content.ReadFromJsonAsync<IssueBody>())!.Id;
        var earlyOut = await client.PostAsync($"/api/access/visitors/{id}/check-out", null);
        Assert.Equal(HttpStatusCode.Conflict, earlyOut.StatusCode);
    }

    [Fact]
    public async Task 更新訪客資料與查無資料回404()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "甲訪客",
            validFromUtc = Now,
            validToUtc = Now.AddHours(2),
            createCard = false,
        });
        var id = (await issue.Content.ReadFromJsonAsync<IssueBody>())!.Id;

        var patch = await client.PatchAsJsonAsync($"/api/access/visitors/{id}", new
        {
            visitorName = "甲訪客改",
            company = "乙公司",
            validFromUtc = Now,
            validToUtc = Now.AddHours(6),
        });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = await patch.Content.ReadFromJsonAsync<VisitorBody>();
        Assert.Equal("甲訪客改", updated!.VisitorName);
        Assert.Equal("乙公司", updated.Company);

        var missing = await client.PatchAsJsonAsync("/api/access/visitors/999999", new
        {
            visitorName = "x",
            validFromUtc = Now,
            validToUtc = Now.AddHours(1),
        });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var noRange = await client.PatchAsJsonAsync($"/api/access/visitors/{id}", new { visitorName = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, noRange.StatusCode);
    }


    [Fact]
    public async Task 簽發帶可通行門會綁定門權限並寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorA;
        long doorB;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            doorA = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
            doorB = new AccessDoorRepository(store).Add(deviceId, 2, "後門");
        }

        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "王訪客",
            validFromUtc = DateTime.UtcNow.AddMinutes(-1),
            validToUtc = DateTime.UtcNow.AddHours(4),
            createCard = true,
            doorIds = new[] { doorA, doorB },
        });

        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);
        var body = await issue.Content.ReadFromJsonAsync<IssueBody>();
        using var verify = Store(factory);
        var card = new AccessCardRepository(verify).FindByCardNo(body!.CardNo)!;
        var allowed = new AccessPermissionRepository(verify).AllowedDoorIds(card.Id).OrderBy(static id => id).ToList();
        Assert.Equal([doorA, doorB], allowed);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Action = "access.visitor.issue" });
        var entry = Assert.Single(audit);
        Assert.Contains("doors=2", entry.Detail);
    }

    [Fact]
    public async Task 簽發帶不存在的門回400且不留下記錄()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "甲訪客",
            validFromUtc = DateTime.UtcNow,
            validToUtc = DateTime.UtcNow.AddHours(2),
            createCard = true,
            doorIds = new[] { 999999L },
        });

        Assert.Equal(HttpStatusCode.BadRequest, issue.StatusCode);
        using var verify = Store(factory);
        Assert.Empty(new AccessVisitorCardRepository(verify).List());
        Assert.Empty(new AccessCardRepository(verify).List());
    }
}
