using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 門禁控制器的序列埠 API（§239）：<c>/api/access/devices</c> 的 GET／POST／PATCH
/// 要能收下並驗證 <c>transport</c> 與六個序列參數（埠名、鮑率、資料格式、介面、站號）。
///
/// <para>
/// 沒有硬體也能測：這裡只驗 API 層的收送與驗證，真正的 COM 埠傳輸在
/// HeliVMS.Devices.Tests 的 PongeeSerialTransportTests 用假埠驗。
/// </para>
/// </summary>
public sealed class AccessDeviceSerialApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessDeviceSerialApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 序列埠控制器透過API新增後讀得回所有序列欄位()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest(
                "序列埠控制器",
                string.Empty,
                4001,
                "pongee_tcp",
                500,
                2000,
                true,
                "serial",
                "COM7",
                9600,
                7,
                "E",
                2,
                "rs485",
                42));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var devices = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDeviceBody>>("/api/access/devices");
        var saved = devices!.Single(d => d.Id == id);
        Assert.Equal("serial", saved.Transport);
        Assert.Equal("COM7", saved.SerialPort);
        Assert.Equal(9600, saved.BaudRate);
        Assert.Equal(7, saved.DataBits);
        Assert.Equal("E", saved.Parity);
        Assert.Equal(2, saved.StopBits);
        Assert.Equal("rs485", saved.InterfaceMode);
        Assert.Equal(42, saved.StationAddress);
    }

    [Fact]
    public async Task 既有TCP控制器讀回時仍是tcp與出廠序列預設值()
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("純TCP控制器", "192.168.1.99", 4001));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var id = (await response.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var devices = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDeviceBody>>("/api/access/devices");
        var saved = devices!.Single(d => d.Id == id);
        Assert.Equal("tcp", saved.Transport);
        Assert.Null(saved.SerialPort);
        Assert.Equal(4800, saved.BaudRate);
        Assert.Equal(8, saved.DataBits);
        Assert.Equal("N", saved.Parity);
        Assert.Equal(1, saved.StopBits);
        Assert.Equal("rs232", saved.InterfaceMode);
        Assert.Equal(0, saved.StationAddress);
    }

    [Theory]
    [InlineData("COM0", 4800, "rs232", 0)]
    [InlineData("COM3", 12345, "rs232", 0)]
    [InlineData("COM3", 9600, "rs999", 0)]
    [InlineData("COM3", 9600, "rs485", 100)]
    public async Task 序列參數不合法時API回四百(string port, int baud, string iface, int station)
    {
        using var client = Client();

        var response = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest(
                "壞序列控制器",
                string.Empty,
                4001,
                "pongee_tcp",
                500,
                2000,
                true,
                "serial",
                port,
                baud,
                8,
                "N",
                1,
                iface,
                station));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PATCH可把TCP控制器改成序列埠並保留未給的欄位()
    {
        using var client = Client();

        var create = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("改序列", "192.168.1.60", 4002, "pongee_tcp", 500, 2000, true));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/devices/{id}",
            new ApiEndpoints.AccessDeviceUpdateRequest(
                Transport: "serial",
                SerialPort: "COM4",
                BaudRate: 19200,
                InterfaceMode: "rs422",
                StationAddress: 16));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessDeviceBody>();
        Assert.Equal("serial", updated!.Transport);
        Assert.Equal("COM4", updated.SerialPort);
        Assert.Equal(19200, updated.BaudRate);
        Assert.Equal("rs422", updated.InterfaceMode);
        Assert.Equal(16, updated.StationAddress);
        // 未給的欄位沿用原值。
        Assert.Equal("改序列", updated.Name);
        Assert.Equal(500, updated.PollMs);
        Assert.Equal(4002, updated.Port);

        // 不合法埠名會被擋下（400），且不改動既有資料。
        var bad = await client.PatchAsJsonAsync(
            $"/api/access/devices/{id}",
            new ApiEndpoints.AccessDeviceUpdateRequest(SerialPort: "COM0"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var devices = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDeviceBody>>("/api/access/devices");
        Assert.Equal("COM4", devices!.Single(d => d.Id == id).SerialPort);
    }
}
