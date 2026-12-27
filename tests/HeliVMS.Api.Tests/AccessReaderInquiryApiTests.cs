using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 查詢卡機可通行卡 API（§246，唯讀）：<c>GET /api/access/reader-inquiry</c>。
///
/// <para>
/// 對應 Pongee <c>frmInquireReader</c>；守的是依控制器／時間區群組／卡號前綴過濾、
/// 回應帶出人員資料與門／控制器、limit 驗證（1–500，其餘 400）、不存在的控制器／時間區群組 404，
/// 以及唯讀（查詢前後資料筆數不變）。
/// </para>
/// </summary>
public sealed class AccessReaderInquiryApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessReaderInquiryApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private static async Task<long> CreateId(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

    [Fact]
    public async Task 依控制器與卡號前綴查得回可通行的人員與門()
    {
        using var client = Client();

        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("查詢控制器1", "192.168.1.131"));
        var deviceId = await CreateId(device);
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 7, "查詢門"));
        await CreateId(door);
        await client.PostAsJsonAsync(
            "/api/access/employees",
            new ApiEndpoints.AccessEmployeeRequest("IQ-0001", "查詢人員", EmpId: "E-IQ1"));
        await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("IQ-0001", "7", "3"));

        var result = await client.GetFromJsonAsync<ApiEndpoints.AccessReaderInquiryBody>(
            $"/api/access/reader-inquiry?deviceId={deviceId}&cardNo=IQ-");
        Assert.NotNull(result);
        Assert.Equal(deviceId, result!.DeviceId);
        Assert.Equal("IQ-", result.CardNo);
        Assert.Equal(AccessReaderInquiryRepositoryLimitDefault, result.Limit);
        Assert.False(result.Truncated);

        var row = Assert.Single(result.Rows);
        Assert.Equal("IQ-0001", row.CardNo);
        Assert.Equal("查詢人員", row.EmployeeName);
        Assert.Equal("E-IQ1", row.EmpId);
        Assert.Equal("03", row.Mode);
        Assert.Equal("查詢門", row.DoorName);
        Assert.Equal(7, row.DoorAddress);
        Assert.Equal(deviceId, row.DeviceId);
        Assert.Equal("查詢控制器1", row.DeviceName);
    }

    [Fact]
    public async Task 依時間區群組過濾且查詢是唯讀的()
    {
        using var client = Client();

        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("查詢控制器2", "192.168.1.132"));
        var deviceId = await CreateId(device);
        var group = await client.PostAsJsonAsync(
            "/api/access/time-groups",
            new ApiEndpoints.AccessNameRequest("查詢時段群組"));
        var groupId = await CreateId(group);
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 8, "查詢門2"));
        var doorId = await CreateId(door);
        var bind = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}",
            new ApiEndpoints.AccessDoorSettingsRequest(TimeGroupId: groupId));
        Assert.Equal(HttpStatusCode.OK, bind.StatusCode);
        await client.PostAsJsonAsync(
            "/api/access/person-doors",
            new ApiEndpoints.AccessPersonDoorRequest("IQ-0002", "8", "1"));

        var before = await client.GetFromJsonAsync<List<ApiEndpoints.AccessPersonDoorBody>>("/api/access/person-doors");

        var result = await client.GetFromJsonAsync<ApiEndpoints.AccessReaderInquiryBody>(
            $"/api/access/reader-inquiry?deviceId={deviceId}&timeGroupId={groupId}");
        var row = Assert.Single(result!.Rows);
        Assert.Equal("IQ-0002", row.CardNo);
        Assert.Null(row.EmployeeName);

        // 唯讀：查詢不會改動任何資料。
        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessPersonDoorBody>>("/api/access/person-doors");
        Assert.Equal(before!.Count, after!.Count);
    }

    [Fact]
    public async Task limit不合法回400且不存在的控制器或時間區群組回404()
    {
        using var client = Client();

        var tooSmall = await client.GetAsync("/api/access/reader-inquiry?limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, tooSmall.StatusCode);
        var tooLarge = await client.GetAsync("/api/access/reader-inquiry?limit=501");
        Assert.Equal(HttpStatusCode.BadRequest, tooLarge.StatusCode);

        var missingDevice = await client.GetAsync("/api/access/reader-inquiry?deviceId=999999");
        Assert.Equal(HttpStatusCode.NotFound, missingDevice.StatusCode);
        var missingGroup = await client.GetAsync("/api/access/reader-inquiry?timeGroupId=999999");
        Assert.Equal(HttpStatusCode.NotFound, missingGroup.StatusCode);

        var ok = await client.GetAsync("/api/access/reader-inquiry?limit=500");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task 超過上限會截斷並標示truncated()
    {
        using var client = Client();

        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("查詢控制器3", "192.168.1.133"));
        var deviceId = await CreateId(device);
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 9, "查詢門3"));
        await CreateId(door);
        for (var i = 1; i <= 3; i++)
        {
            await client.PostAsJsonAsync(
                "/api/access/person-doors",
                new ApiEndpoints.AccessPersonDoorRequest($"IQ-T{i}", "9", "1"));
        }

        var result = await client.GetFromJsonAsync<ApiEndpoints.AccessReaderInquiryBody>(
            $"/api/access/reader-inquiry?deviceId={deviceId}&limit=2");
        Assert.Equal(2, result!.Rows.Count);
        Assert.True(result.Truncated);
        Assert.Equal(2, result.Limit);
    }

    private const int AccessReaderInquiryRepositoryLimitDefault = 100;
}
