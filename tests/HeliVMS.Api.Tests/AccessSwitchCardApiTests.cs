using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 定時切換讀卡模式 API（§241）：<c>/api/access/switch-cards</c> 的 GET／POST／PATCH／DELETE。
///
/// <para>
/// 只存與顯示、不下發；守的是 CRUD、排序、驗證（時間 HH:mm、模式清單、遮罩 1–255）、
/// 重複時間 400、找不到 404、寫稽核 <c>access.switch_card.*</c>，以及回應帶出
/// <c>holiday</c> 與 <c>weekdayText</c>。
/// </para>
/// </summary>
public sealed class AccessSwitchCardApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessSwitchCardApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 新增後GET讀得回且依時間排序()
    {
        using var client = Client();

        var late = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("22:45", "pin_only", 31 | 0x80));
        Assert.Equal(HttpStatusCode.Created, late.StatusCode);
        var lateId = (await late.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var early = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("06:10", "card_password", 31));
        Assert.Equal(HttpStatusCode.Created, early.StatusCode);
        var earlyId = (await early.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessSwitchCardBody>>("/api/access/switch-cards");
        var mine = rows!.Where(r => r.Id == lateId || r.Id == earlyId).ToList();
        Assert.Equal([earlyId, lateId], mine.Select(r => r.Id).ToArray());

        var lateRow = mine.Single(r => r.Id == lateId);
        Assert.Equal("22:45", lateRow.SwitchTime);
        Assert.Equal("pin_only", lateRow.CardMode);
        Assert.Equal(31 | 0x80, lateRow.WeekdayMask);
        Assert.True(lateRow.Holiday);
        Assert.Contains("國定假日", lateRow.WeekdayText);
        Assert.True(lateRow.Enabled);

        var earlyRow = mine.Single(r => r.Id == earlyId);
        Assert.False(earlyRow.Holiday);
        Assert.DoesNotContain("國定假日", earlyRow.WeekdayText);
    }

    [Fact]
    public async Task PATCH只改有給的欄位且可停用()
    {
        using var client = Client();

        var create = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("07:30", "card_only", 31));
        var id = (await create.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/switch-cards/{id}",
            new ApiEndpoints.AccessSwitchCardUpdateRequest(CardMode: "card_or_pin", Enabled: false));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessSwitchCardBody>())!;
        Assert.Equal("07:30", updated.SwitchTime);
        Assert.Equal("card_or_pin", updated.CardMode);
        Assert.Equal(31, updated.WeekdayMask);
        Assert.False(updated.Enabled);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/switch-cards/999999",
            new ApiEndpoints.AccessSwitchCardUpdateRequest(Enabled: true));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 不合法參數與重複時間都回400且不改動資料()
    {
        using var client = Client();

        var create = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("11:30", "card_only", 31));
        var id = (await create.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        // 時間格式、模式、遮罩不合法。
        foreach (var bad in new[]
                 {
                     new ApiEndpoints.AccessSwitchCardRequest("7:30", "card_only", 31),
                     new ApiEndpoints.AccessSwitchCardRequest("24:00", "card_only", 31),
                     new ApiEndpoints.AccessSwitchCardRequest("15:00", "magic", 31),
                     new ApiEndpoints.AccessSwitchCardRequest("15:00", "card_only", 0),
                     new ApiEndpoints.AccessSwitchCardRequest("15:00", "card_only", 256),
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/switch-cards", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // 重複時間（含自己改到別人的時間）。
        var duplicate = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("11:30", "pin_only", 31));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var other = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("14:00", "pin_only", 31));
        var otherId = (await other.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var clash = await client.PatchAsJsonAsync(
            $"/api/access/switch-cards/{otherId}",
            new ApiEndpoints.AccessSwitchCardUpdateRequest(SwitchTime: "11:30"));
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessSwitchCardBody>>("/api/access/switch-cards");
        Assert.Equal("11:30", rows!.Single(r => r.Id == id).SwitchTime);
        Assert.Equal("14:00", rows!.Single(r => r.Id == otherId).SwitchTime);
    }

    [Fact]
    public async Task DELETE會移除排程並寫稽核且不存在回404()
    {
        using var client = Client();

        var create = await client.PostAsJsonAsync(
            "/api/access/switch-cards",
            new ApiEndpoints.AccessSwitchCardRequest("13:05", "card_password", 62));
        var id = (await create.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var deleted = await client.DeleteAsync($"/api/access/switch-cards/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/switch-cards/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessSwitchCardBody>>("/api/access/switch-cards");
        Assert.DoesNotContain(rows!, r => r.Id == id);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.switch_card.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.switch_card.delete" && e.TargetId == id);
    }
}
