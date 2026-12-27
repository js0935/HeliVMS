using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 告警時區 API（§243）：<c>/api/access/alarm-timezones</c> 的 GET／POST／PATCH／DELETE。
///
/// <para>
/// 只存與顯示、不下發；守的是 CRUD、依時區代號排序、驗證（代號 00–15、時段資料 ≤50 字、
/// 持續時間 0–65535、代號重複 400）、不存在 404 與稽核 <c>access.alarm_timezone.*</c>。
/// </para>
/// </summary>
public sealed class AccessAlarmTimezoneApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessAlarmTimezoneApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 新增後GET讀得回且依時區代號排序()
    {
        using var client = Client();

        var late = await client.PostAsJsonAsync(
            "/api/access/alarm-timezones",
            new ApiEndpoints.AccessAlarmTimezoneRequest(15, "23:00-23:30", "23:30-24:00", 30));
        Assert.Equal(HttpStatusCode.Created, late.StatusCode);
        var lateId = (await late.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var early = await client.PostAsJsonAsync(
            "/api/access/alarm-timezones",
            new ApiEndpoints.AccessAlarmTimezoneRequest(0, "00:00-01:00", "", 10));
        Assert.Equal(HttpStatusCode.Created, early.StatusCode);
        var earlyId = (await early.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessAlarmTimezoneBody>>("/api/access/alarm-timezones");
        var mine = rows!.Where(z => z.Id == lateId || z.Id == earlyId).ToList();
        Assert.Equal([earlyId, lateId], mine.Select(z => z.Id).ToArray());

        var lateRow = mine.Single(z => z.Id == lateId);
        Assert.Equal(15, lateRow.TzNo);
        Assert.Equal("23:00-23:30", lateRow.TzData1);
        Assert.Equal("23:30-24:00", lateRow.TzData2);
        Assert.Equal(30, lateRow.Duration);
        Assert.NotNull(lateRow.UpdatedAtUtc);

        var earlyRow = mine.Single(z => z.Id == earlyId);
        Assert.Equal(0, earlyRow.TzNo);
        Assert.Equal(string.Empty, earlyRow.TzData2);
    }

    [Fact]
    public async Task PATCH只改有給的欄位且可換代號()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/alarm-timezones",
            new ApiEndpoints.AccessAlarmTimezoneRequest(4, "08:00-12:00", "13:00-17:00", 60));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/alarm-timezones/{id}",
            new ApiEndpoints.AccessAlarmTimezoneUpdateRequest(Duration: 120, TzData2: ""));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessAlarmTimezoneBody>())!;
        Assert.Equal(4, updated.TzNo);
        Assert.Equal("08:00-12:00", updated.TzData1);
        Assert.Equal(string.Empty, updated.TzData2);
        Assert.Equal(120, updated.Duration);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/alarm-timezones/999999",
            new ApiEndpoints.AccessAlarmTimezoneUpdateRequest(Duration: 1));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 不合法參數與重複代號都回400且不改動資料()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/alarm-timezones",
            new ApiEndpoints.AccessAlarmTimezoneRequest(6, "a", "b", 10));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        foreach (var bad in new[]
                 {
                     new ApiEndpoints.AccessAlarmTimezoneRequest(-1, "a", "b", 10),
                     new ApiEndpoints.AccessAlarmTimezoneRequest(16, "a", "b", 10),
                     new ApiEndpoints.AccessAlarmTimezoneRequest(7, new string('a', 51), "b", 10),
                     new ApiEndpoints.AccessAlarmTimezoneRequest(7, "a", new string('b', 51), 10),
                     new ApiEndpoints.AccessAlarmTimezoneRequest(7, "a", "b", -1),
                     new ApiEndpoints.AccessAlarmTimezoneRequest(7, "a", "b", 65536),
                     new ApiEndpoints.AccessAlarmTimezoneRequest(6, "c", "d", 20),
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/alarm-timezones", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var other = await client.PostAsJsonAsync(
            "/api/access/alarm-timezones",
            new ApiEndpoints.AccessAlarmTimezoneRequest(8, "e", "f", 30));
        var otherId = (await other.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var clash = await client.PatchAsJsonAsync(
            $"/api/access/alarm-timezones/{otherId}",
            new ApiEndpoints.AccessAlarmTimezoneUpdateRequest(TzNo: 6));
        Assert.Equal(HttpStatusCode.BadRequest, clash.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessAlarmTimezoneBody>>("/api/access/alarm-timezones");
        Assert.Equal("a", rows!.Single(z => z.Id == id).TzData1);
        Assert.Equal(8, rows!.Single(z => z.Id == otherId).TzNo);
    }

    [Fact]
    public async Task DELETE會移除告警時區並寫稽核且不存在回404()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/alarm-timezones",
            new ApiEndpoints.AccessAlarmTimezoneRequest(12, "x", "y", 5));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var deleted = await client.DeleteAsync($"/api/access/alarm-timezones/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/alarm-timezones/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessAlarmTimezoneBody>>("/api/access/alarm-timezones");
        Assert.DoesNotContain(rows!, z => z.Id == id);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.alarm_timezone.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.alarm_timezone.delete" && e.TargetId == id);
    }
}
