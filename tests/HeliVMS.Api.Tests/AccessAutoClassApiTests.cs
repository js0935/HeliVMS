using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 自動班別 API（§249）：<c>/api/access/auto-classes</c> 的 GET／POST／PATCH／DELETE。
///
/// <para>
/// 只存與顯示、不下發；守的是 CRUD、代碼唯一、時間格式與星期遮罩驗證、顯示行與星期文字、
/// 不存在 404 與稽核 <c>access.auto_class.*</c>。
/// </para>
/// </summary>
public sealed class AccessAutoClassApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessAutoClassApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 新增後GET讀得回且帶顯示行與星期文字()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/auto-classes",
            new ApiEndpoints.AccessAutoClassRequest("AC-01", "08:00", "12:00", 31));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessAutoClassBody>>("/api/access/auto-classes");
        var saved = rows!.Single(c => c.Id == id);
        Assert.Equal("AC-01", saved.ClassCode);
        Assert.Equal("08:00", saved.StartTime);
        Assert.Equal("12:00", saved.EndTime);
        Assert.Equal(31, saved.WeekdayMask);
        Assert.Contains("週一～週五", saved.WeekdayText);
        Assert.Equal("AC-01,0800,1200,1111100,1", saved.Line);
        Assert.True(saved.Enabled);
    }

    [Fact]
    public async Task PATCH只改有給的欄位且可停用()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/auto-classes",
            new ApiEndpoints.AccessAutoClassRequest("AC-02", "13:00", "17:00", 62));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/auto-classes/{id}",
            new ApiEndpoints.AccessAutoClassUpdateRequest(EndTime: "18:00", Enabled: false));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessAutoClassBody>())!;
        Assert.Equal("AC-02", updated.ClassCode);
        Assert.Equal("13:00", updated.StartTime);
        Assert.Equal("18:00", updated.EndTime);
        Assert.Equal(62, updated.WeekdayMask);
        Assert.False(updated.Enabled);
        Assert.EndsWith(",0", updated.Line);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/auto-classes/999999",
            new ApiEndpoints.AccessAutoClassUpdateRequest(Enabled: true));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 不合法參數與重複代碼都回400且不改動資料()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/auto-classes",
            new ApiEndpoints.AccessAutoClassRequest("AC-03", "08:00", "12:00", 31));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        foreach (var bad in new[]
                 {
                     new ApiEndpoints.AccessAutoClassRequest("", "08:00", "12:00", 31),
                     new ApiEndpoints.AccessAutoClassRequest("AC-04", "8:00", "12:00", 31),
                     new ApiEndpoints.AccessAutoClassRequest("AC-04", "08:00", "24:00", 31),
                     new ApiEndpoints.AccessAutoClassRequest("AC-04", "08:00", "12:00", 0),
                     new ApiEndpoints.AccessAutoClassRequest("AC-04", "08:00", "12:00", 128),
                     new ApiEndpoints.AccessAutoClassRequest("AC-03", "13:00", "17:00", 31),
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/auto-classes", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var other = await client.PostAsJsonAsync(
            "/api/access/auto-classes",
            new ApiEndpoints.AccessAutoClassRequest("AC-05", "13:00", "17:00", 31));
        var otherId = (await other.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var clash = await client.PatchAsJsonAsync(
            $"/api/access/auto-classes/{otherId}",
            new ApiEndpoints.AccessAutoClassUpdateRequest(ClassCode: "AC-03"));
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessAutoClassBody>>("/api/access/auto-classes");
        Assert.Equal("AC-03", rows!.Single(c => c.Id == id).ClassCode);
        Assert.Equal("AC-05", rows!.Single(c => c.Id == otherId).ClassCode);
    }

    [Fact]
    public async Task DELETE會移除班別並寫稽核且不存在回404()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/auto-classes",
            new ApiEndpoints.AccessAutoClassRequest("AC-06", "07:00", "15:00", 127));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var deleted = await client.DeleteAsync($"/api/access/auto-classes/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/auto-classes/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessAutoClassBody>>("/api/access/auto-classes");
        Assert.DoesNotContain(rows!, c => c.Id == id);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.auto_class.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.auto_class.delete" && e.TargetId == id);
    }
}
