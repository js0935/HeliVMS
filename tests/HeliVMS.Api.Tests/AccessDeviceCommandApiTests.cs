using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HeliVMS.Alarms;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 控制器管理命令端點（§259）：<c>POST /api/access/devices/{id}/command</c>。
///
/// <para>
/// 欄位語意待實機封包確認，所以端點預設關閉（<c>access.command_dispatch</c> 未設＝409）；
/// 啟用後才驗命令名稱、參數、控制器存在／停用，成功路徑用 loopback 假控制器收封包回
/// <c>T&lt;06&gt;00</c>。不需要真控制器或硬體。
/// </para>
/// </summary>
public sealed class AccessDeviceCommandApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessDeviceCommandApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private void SetDispatch(bool enabled)
    {
        using var store = new SqliteStore(_factory.DbPath);
        store.Initialize();
        new SettingsRepository(store).Set(AccessCommandDispatchPolicy.SettingKey, enabled ? "1" : "0");
    }

    private async Task<long> AddDevice(HttpClient client, string host = "192.168.1.50", int port = 4001, bool enabled = true, int station = 7)
    {
        var response = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("命令測試控制器", host, port, Enabled: enabled, StationAddress: station));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
    }

    [Fact]
    public async Task 預設未啟用命令下發時回409且不送任何封包()
    {
        SetDispatch(false);
        using var client = Client();
        var id = await AddDevice(client);

        var response = await client.PostAsJsonAsync(
            $"/api/access/devices/{id}/command",
            new ApiEndpoints.AccessDeviceCommandRequest("clock"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("access.command_dispatch", json);
    }

    [Fact]
    public async Task 啟用後不認識的命令回400()
    {
        SetDispatch(true);
        using var client = Client();
        var id = await AddDevice(client);

        var response = await client.PostAsJsonAsync(
            $"/api/access/devices/{id}/command",
            new ApiEndpoints.AccessDeviceCommandRequest("openDoor"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("不支援", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task 啟用後控制器不存在回404且停用回409()
    {
        SetDispatch(true);
        using var client = Client();

        var missing = await client.PostAsJsonAsync(
            "/api/access/devices/999999/command",
            new ApiEndpoints.AccessDeviceCommandRequest("clock"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var disabledId = await AddDevice(client, enabled: false);
        var disabled = await client.PostAsJsonAsync(
            $"/api/access/devices/{disabledId}/command",
            new ApiEndpoints.AccessDeviceCommandRequest("clock"));
        Assert.Equal(HttpStatusCode.Conflict, disabled.StatusCode);
        var body = await disabled.Content.ReadFromJsonAsync<ApiEndpoints.AccessDeviceCommandResponse>();
        Assert.Equal("DeviceDisabled", body!.Outcome);
        Assert.False(body.Sent);
    }

    [Theory]
    [InlineData("functioncode", "12", null, null)]
    [InlineData("dutycode", "x", null, null)]
    [InlineData("floor", "123", null, null)]
    [InlineData("clock", null, 300, null)]
    [InlineData("clock", null, null, 300)]
    public async Task 啟用後參數不合法回400(string command, string? value, int? first, int? second)
    {
        SetDispatch(true);
        using var client = Client();
        var id = await AddDevice(client);

        var response = await client.PostAsJsonAsync(
            $"/api/access/devices/{id}/command",
            new ApiEndpoints.AccessDeviceCommandRequest(command, Value: value, First: first, Second: second));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task 位址超界回400並帶Invalid結果()
    {
        SetDispatch(true);
        using var client = Client();
        var id = await AddDevice(client);

        var response = await client.PostAsJsonAsync(
            $"/api/access/devices/{id}/command",
            new ApiEndpoints.AccessDeviceCommandRequest("clock", Address: 100));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiEndpoints.AccessDeviceCommandResponse>();
        Assert.Equal("Invalid", body!.Outcome);
    }

    [Fact]
    public async Task 啟用後命令會真的送到假控制器並回200與Sent()
    {
        SetDispatch(true);
        using var client = Client();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new List<byte>();
        var server = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buffer = new byte[64];
            var read = await stream.ReadAsync(buffer);
            received.AddRange(buffer.Take(read));
            var reply = Encoding.ASCII.GetBytes("T\u000600\r\n");
            await stream.WriteAsync(reply);
            await stream.FlushAsync();
        });
        try
        {
            var id = await AddDevice(client, host: "127.0.0.1", port: port, station: 7);

            var response = await client.PostAsJsonAsync(
                $"/api/access/devices/{id}/command",
                new ApiEndpoints.AccessDeviceCommandRequest("clock"));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<ApiEndpoints.AccessDeviceCommandResponse>();
            Assert.True(body!.Sent);
            Assert.Equal("Sent", body.Outcome);
            Assert.Equal("T\u000600", body.RawResponse);
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("\u0007WS007G\r\n", Encoding.ASCII.GetString(received.ToArray()));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 命令成功後會寫一筆access類別稽核()
    {
        SetDispatch(true);
        using var client = Client();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buffer = new byte[64];
            var read = await stream.ReadAsync(buffer);
            Assert.True(read > 0);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("T\u000600\r\n"));
            await stream.FlushAsync();
        });
        try
        {
            var id = await AddDevice(client, host: "127.0.0.1", port: port, station: 3);

            var response = await client.PostAsJsonAsync(
                $"/api/access/devices/{id}/command",
                new ApiEndpoints.AccessDeviceCommandRequest("functioncode", Value: "3200"));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            using var store = new SqliteStore(_factory.DbPath);
            var rows = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.controller.command" });
            Assert.Contains(rows, r => r.TargetId == id && r.Detail!.Contains("command=FunctionCode") && r.Detail.Contains("outcome=Sent"));
        }
        finally
        {
            listener.Stop();
        }
    }
}
