using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 區段卡號 API（§245）：<c>/api/access/block-cards</c> 的 GET／POST／PATCH／DELETE。
///
/// <para>
/// 只存與顯示、不下發；守的是 CRUD、依起卡號排序、<c>cardCount</c> 計算、驗證（空白、起 &gt; 迄、
/// 超過 32,000 張、重複起迄 400）、不存在 404 與稽核 <c>access.block_card.*</c>。
/// </para>
/// </summary>
public sealed class AccessBlockCardApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessBlockCardApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 新增後GET讀得回卡數且依起卡號排序()
    {
        using var client = Client();

        var late = await client.PostAsJsonAsync(
            "/api/access/block-cards",
            new ApiEndpoints.AccessBlockCardRequest("00020000", "00020009"));
        Assert.Equal(HttpStatusCode.Created, late.StatusCode);
        var lateId = (await late.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var early = await client.PostAsJsonAsync(
            "/api/access/block-cards",
            new ApiEndpoints.AccessBlockCardRequest("00010000", "00010004", Enabled: false));
        Assert.Equal(HttpStatusCode.Created, early.StatusCode);
        var earlyId = (await early.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessBlockCardBody>>("/api/access/block-cards");
        var mine = rows!.Where(b => b.Id == lateId || b.Id == earlyId).ToList();
        Assert.Equal([earlyId, lateId], mine.Select(b => b.Id).ToArray());

        var lateRow = mine.Single(b => b.Id == lateId);
        Assert.Equal("00020000", lateRow.StartCard);
        Assert.Equal("00020009", lateRow.EndCard);
        Assert.Equal(10, lateRow.CardCount);
        Assert.True(lateRow.Enabled);
        Assert.NotNull(lateRow.UpdatedAtUtc);

        var earlyRow = mine.Single(b => b.Id == earlyId);
        Assert.Equal(5, earlyRow.CardCount);
        Assert.False(earlyRow.Enabled);
    }

    [Fact]
    public async Task PATCH只改有給的欄位且可停用()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/block-cards",
            new ApiEndpoints.AccessBlockCardRequest("00030000", "00030010"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/block-cards/{id}",
            new ApiEndpoints.AccessBlockCardUpdateRequest(EndCard: "00030019", Enabled: false));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessBlockCardBody>())!;
        Assert.Equal("00030000", updated.StartCard);
        Assert.Equal("00030019", updated.EndCard);
        Assert.Equal(20, updated.CardCount);
        Assert.False(updated.Enabled);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/block-cards/999999",
            new ApiEndpoints.AccessBlockCardUpdateRequest(Enabled: true));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 不合法區段與重複起迄都回400且不改動資料()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/block-cards",
            new ApiEndpoints.AccessBlockCardRequest("00040000", "00040010"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        foreach (var bad in new[]
                 {
                     new ApiEndpoints.AccessBlockCardRequest("", "00040020"),
                     new ApiEndpoints.AccessBlockCardRequest("00040020", "   "),
                     new ApiEndpoints.AccessBlockCardRequest("00050010", "00050000"),
                     new ApiEndpoints.AccessBlockCardRequest("00000001", "00032001"),
                     new ApiEndpoints.AccessBlockCardRequest("00040000", "00040010"),
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/block-cards", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var other = await client.PostAsJsonAsync(
            "/api/access/block-cards",
            new ApiEndpoints.AccessBlockCardRequest("00060000", "00060010"));
        var otherId = (await other.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var clash = await client.PatchAsJsonAsync(
            $"/api/access/block-cards/{otherId}",
            new ApiEndpoints.AccessBlockCardUpdateRequest(StartCard: "00040000", EndCard: "00040010"));
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessBlockCardBody>>("/api/access/block-cards");
        Assert.Equal("00040010", rows!.Single(b => b.Id == id).EndCard);
        Assert.Equal("00060000", rows!.Single(b => b.Id == otherId).StartCard);
    }

    [Fact]
    public async Task DELETE會移除區段並寫稽核且不存在回404()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/block-cards",
            new ApiEndpoints.AccessBlockCardRequest("00070000", "00070010"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var deleted = await client.DeleteAsync($"/api/access/block-cards/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/block-cards/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessBlockCardBody>>("/api/access/block-cards");
        Assert.DoesNotContain(rows!, b => b.Id == id);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.block_card.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.block_card.delete" && e.TargetId == id);
    }
}
