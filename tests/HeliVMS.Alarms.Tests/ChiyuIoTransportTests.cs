using System.Net;
using System.Text;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// CHIYU HTTP IO 傳輸契約：`/query.php` 的 DI／DO 解析與 1-based relay 端點。
/// </summary>
public sealed class ChiyuIoTransportTests
{
    [Fact]
    public void 查詢回應會解析DI與DO位元()
    {
        var (di, doBits) = ChiyuIoTransport.ParseStatus("noise DI=1,0,1,0&DO=0,1,0,1");

        Assert.Equal([true, false, true, false], di);
        Assert.Equal([false, true, false, true], doBits);
    }

    [Fact]
    public async Task 讀取DI與DO會走query端點並回傳指定位元()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("DI=1,0,1&DO=0,1,0", Encoding.UTF8),
        });
        using var http = new HttpClient(handler);
        var transport = new ChiyuIoTransport("127.0.0.1", 8080, http);

        var di = await transport.ReadDiscreteInputsAsync(unitId: 1, start: 0, count: 3);
        var doBits = await transport.ReadCoilsAsync(unitId: 1, start: 1, count: 2);

        Assert.Equal([true, false, true], di);
        Assert.Equal([true, false], doBits);
        Assert.All(handler.Requests, uri => Assert.Equal("http://127.0.0.1:8080/query.php", uri.ToString()));
    }

    [Fact]
    public async Task 寫出DO會走set或clear的1based端點()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(handler);
        var transport = new ChiyuIoTransport("127.0.0.1", 8080, http);

        Assert.True(await transport.WriteSingleCoilAsync(1, address: 0, on: true));
        Assert.True(await transport.WriteSingleCoilAsync(1, address: 2, on: false));

        Assert.Equal(
            ["http://127.0.0.1:8080/set_relay_1.php", "http://127.0.0.1:8080/clear_relay_3.php"],
            handler.Requests.Select(u => u.ToString()).ToArray());
    }

    [Fact]
    public async Task 寫出DO失敗會擲例外讓監視器保留原因()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var http = new HttpClient(handler);
        var transport = new ChiyuIoTransport("127.0.0.1", 80, http);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => transport.WriteSingleCoilAsync(1, address: 0, on: true));
        Assert.Contains("set_relay_1.php", ex.Message);
    }

    [Fact]
    public async Task 查詢失敗會擲例外讓監視器回報離線()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var http = new HttpClient(handler);
        var transport = new ChiyuIoTransport("127.0.0.1", 80, http);

        await Assert.ThrowsAsync<HttpRequestException>(
            () => transport.ReadDiscreteInputsAsync(1, 0, 3));
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }
}
