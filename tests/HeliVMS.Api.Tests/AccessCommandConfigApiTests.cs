using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// <c>/api/config</c> 的控制器命令下發開關（§260）：<c>accessCommandDispatch</c> 預設 false、
/// PUT 可開可關、開啟後命令端點才不再回 409。用獨立 factory，避免改動共用資料庫的設定。
/// </summary>
public sealed class AccessCommandConfigApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessCommandConfigApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private sealed record ConfigBody(bool AccessCommandDispatch);

    [Fact]
    public async Task 命令下發開關預設關閉並可透過config開啟與關閉()
    {
        using var client = Client();

        var initial = await client.GetFromJsonAsync<ConfigBody>("/api/config");
        Assert.False(initial!.AccessCommandDispatch);

        var on = await client.PutAsJsonAsync("/api/config", new { accessCommandDispatch = true });
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        var onBody = await on.Content.ReadFromJsonAsync<ConfigBody>();
        Assert.True(onBody!.AccessCommandDispatch);
        Assert.True((await client.GetFromJsonAsync<ConfigBody>("/api/config"))!.AccessCommandDispatch);

        var off = await client.PutAsJsonAsync("/api/config", new { accessCommandDispatch = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.False((await client.GetFromJsonAsync<ConfigBody>("/api/config"))!.AccessCommandDispatch);
    }

    [Fact]
    public async Task 開啟開關後命令端點不再回409而是進到命令驗證()
    {
        using var client = Client();
        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("開關測試控制器", "192.168.1.50", 4001));
        Assert.Equal(HttpStatusCode.Created, device.StatusCode);
        var id = (await device.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var blocked = await client.PostAsJsonAsync(
            $"/api/access/devices/{id}/command",
            new ApiEndpoints.AccessDeviceCommandRequest("clock"));
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);

        await client.PutAsJsonAsync("/api/config", new { accessCommandDispatch = true });
        try
        {
            var invalid = await client.PostAsJsonAsync(
                $"/api/access/devices/{id}/command",
                new ApiEndpoints.AccessDeviceCommandRequest("no-such-command"));
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        finally
        {
            await client.PutAsJsonAsync("/api/config", new { accessCommandDispatch = false });
        }
    }
}
