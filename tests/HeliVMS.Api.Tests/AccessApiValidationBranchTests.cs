using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 門禁 API 錯誤驗證分支（§295）：400／404／409 的邊界（狀態篩選、簽到簽離撤銷、預約轉簽發、
/// 人員日期、CSV 匯入列數與欄位、互鎖／時段／時區名稱、合併查詢 limit／方向、卡機設定驗證）。
/// </summary>
public sealed class AccessApiValidationBranchTests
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

    private sealed record Created(long Id);

    private sealed record Issued(long Id, string CardNo);

    [Fact]
    public async Task 卡機設定更新找不到門回404與各欄位不合法回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync("/api/access/doors/999999/params", new { })).StatusCode);

        foreach (var body in new object[]
                 {
                     new { timeGroupId = 999999L },
                     new { freeAccessGroupId = 999999L },
                     new { cameraChannelId = 999999 },
                     new { clockOffsetSeconds = 999999 },
                     new { autoOpenGroupId = 999999L },
                 })
        {
            var response = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task 訪客清單與CSV的狀態篩選與不合法狀態回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var now = DateTime.UtcNow;
        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "甲訪客",
            validFromUtc = now.AddMinutes(-1),
            validToUtc = now.AddHours(8),
            createCard = true,
        });
        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);

        var filtered = await client.GetFromJsonAsync<List<Dictionary<string, object>>>("/api/access/visitors?status=issued");
        Assert.Single(filtered!);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/visitors?status=nope")).StatusCode);

        var csv = await client.GetAsync("/api/access/visitors/csv?status=issued");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/visitors/csv?status=nope")).StatusCode);
    }

    [Fact]
    public async Task 訪客更新欄位錯誤回400與簽到簽離撤銷不存在回404及衝突回409()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var now = DateTime.UtcNow;
        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "乙訪客",
            validFromUtc = now.AddMinutes(-1),
            validToUtc = now.AddHours(8),
            createCard = true,
        });
        var issued = await issue.Content.ReadFromJsonAsync<Issued>();

        var badName = await client.PatchAsJsonAsync($"/api/access/visitors/{issued!.Id}", new
        {
            visitorName = new string('甲', 101),
            validFromUtc = now.AddMinutes(-1),
            validToUtc = now.AddHours(8),
        });
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);

        var missingPatch = await client.PatchAsJsonAsync("/api/access/visitors/999999", new
        {
            visitorName = "丙",
            validFromUtc = now,
            validToUtc = now.AddHours(1),
        });
        Assert.Equal(HttpStatusCode.NotFound, missingPatch.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/access/visitors/999999/check-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/access/visitors/999999/check-out", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/access/visitors/999999/revoke", null)).StatusCode);

        // 尚未簽到就簽離 → 409
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/access/visitors/{issued.Id}/check-out", null)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/access/visitors/{issued.Id}/check-in", null)).StatusCode);
        // 已簽到再簽到 → 409
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/access/visitors/{issued.Id}/check-in", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/access/visitors/{issued.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/access/visitors/{issued.Id}/revoke", null)).StatusCode);
    }

    [Fact]
    public async Task 訪客預約轉簽發卡號過長回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var now = DateTime.UtcNow;
        var create = await client.PostAsJsonAsync("/api/access/visitor-reservations", new
        {
            visitorName = "丁訪客",
            scheduledFromUtc = now,
            scheduledToUtc = now.AddHours(2),
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<Created>())!.Id;

        var convert = await client.PostAsJsonAsync($"/api/access/visitor-reservations/{id}/convert", new
        {
            cardNo = new string('X', 100),
            createCard = true,
        });

        Assert.Equal(HttpStatusCode.BadRequest, convert.StatusCode);
    }

    [Fact]
    public async Task 人員建立與更新日期格式錯誤回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var body in new object[]
                 {
                     new { cardNo = "E100", name = "甲", issueDate = "bad-date" },
                     new { cardNo = "E101", name = "甲", enableDate = "bad-date" },
                     new { cardNo = "E102", name = "甲", disableDate = "bad-date" },
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/employees", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var created = await client.PostAsJsonAsync("/api/access/employees", new { cardNo = "E110", name = "乙" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Created>())!.Id;

        foreach (var body in new object[]
                 {
                     new { issueDate = "bad-date" },
                     new { enableDate = "bad-date" },
                     new { disableDate = "bad-date" },
                 })
        {
            var response = await client.PatchAsJsonAsync($"/api/access/employees/{id}", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task 卡號CSV匯入列數超過上限與單列卡號過長回報錯誤()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var tooManyRows = string.Join(
            "\n",
            Enumerable.Range(1, AccessCardCsv.MaxRows + 1).Select(i => $"9{i:0000000}"));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/access/cards/import", new { csv = tooManyRows })).StatusCode);

        var longCardNo = new string('8', 65);
        var response = await client.PostAsJsonAsync("/api/access/cards/import", new
        {
            csv = $"{longCardNo},過長卡號",
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.Equal(1, int.Parse(body!["failed"].ToString()!));
        Assert.Equal(0, int.Parse(body["imported"].ToString()!));
    }

    [Fact]
    public async Task 互鎖門組時段群組與時區名稱空白回400與互鎖移除不存在門組回404()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/access/interlock-groups", new { name = "   " })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.DeleteAsync("/api/access/interlock-groups/999999/doors/1")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/access/time-groups", new { name = "" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/access/timezones", new { name = "   " })).StatusCode);
    }

    [Fact]
    public async Task 合併查詢CSV的limit不合法與方向不合法回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/inquiry/csv?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/inquiry/csv?limit=501")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/inquiry/csv?direction=sideways")).StatusCode);
    }
}
