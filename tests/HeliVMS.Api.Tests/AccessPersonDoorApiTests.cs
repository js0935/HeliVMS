using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 個人門禁對應 API（§244）：<c>/api/access/person-doors</c> 的 GET／POST／PATCH／DELETE
/// 與全部清除（<c>DelPAM</c> 的資料層動作）。
///
/// <para>
/// 只存與顯示、不下發；守的是 CRUD、排序、模式正規化、重複與不合法 400、不存在 404、
/// 全部清除回傳筆數，以及稽核 <c>access.person_door.*</c>。
/// </para>
/// </summary>
public sealed class AccessPersonDoorApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessPersonDoorApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 新增後GET讀得回且模式正規化成兩位()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("PD-001", "D01", "7"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessPersonDoorBody>>("/api/access/person-doors");
        var saved = rows!.Single(p => p.Id == id);
        Assert.Equal("PD-001", saved.CardNo);
        Assert.Equal("D01", saved.DoorNo);
        Assert.Equal("07", saved.Mode);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task PATCH只改有給的欄位()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("PD-002", "D01", "1"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/person-doors/{id}",
            new ApiEndpoints.AccessPersonDoorUpdateRequest(Mode: "9"));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessPersonDoorBody>())!;
        Assert.Equal("PD-002", updated.CardNo);
        Assert.Equal("D01", updated.DoorNo);
        Assert.Equal("09", updated.Mode);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/person-doors/999999",
            new ApiEndpoints.AccessPersonDoorUpdateRequest(Mode: "1"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 不合法參數與重複組合都回400且不改動資料()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("PD-003", "D01", "1"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        foreach (var bad in new[]
                 {
                     new ApiEndpoints.AccessPersonDoorRequest("", "D01", "1"),
                     new ApiEndpoints.AccessPersonDoorRequest("PD-004", "D01", "abc"),
                     new ApiEndpoints.AccessPersonDoorRequest("PD-004", "D01", "123"),
                     new ApiEndpoints.AccessPersonDoorRequest("PD-003", "D01", "2"),
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/person-doors", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var other = await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("PD-005", "D02", "1"));
        var otherId = (await other.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var clash = await client.PatchAsJsonAsync(
            $"/api/access/person-doors/{otherId}",
            new ApiEndpoints.AccessPersonDoorUpdateRequest(CardNo: "PD-003", DoorNo: "D01"));
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessPersonDoorBody>>("/api/access/person-doors");
        Assert.Equal("01", rows!.Single(p => p.Id == id).Mode);
        Assert.Equal("PD-005", rows!.Single(p => p.Id == otherId).CardNo);
    }

    [Fact]
    public async Task 單筆刪除與全部清除都會寫稽核()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("PD-006", "D01", "1"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("PD-007", "D02", "2"));

        var deleted = await client.DeleteAsync($"/api/access/person-doors/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/person-doors/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        // 全部清除：只清本機 DB，回傳刪掉幾筆。
        var cleared = await client.DeleteAsync("/api/access/person-doors");
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var result = (await cleared.Content.ReadFromJsonAsync<Dictionary<string, int>>())!;
        Assert.True(result["deleted"] >= 1);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessPersonDoorBody>>("/api/access/person-doors");
        Assert.DoesNotContain(rows!, p => p.CardNo == "PD-006" || p.CardNo == "PD-007");

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.person_door.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.person_door.delete" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.person_door.clear_all");
    }
}
