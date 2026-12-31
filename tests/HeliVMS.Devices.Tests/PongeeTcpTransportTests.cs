using System.Net.Sockets;
using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// Pongee TCP 傳輸層（§82）：一問一答、TCP 分段、逾時、斷線重連、連續問答不串包。
/// 這些行為沒有實機也能全部釘住——用 loopback 假控制器跑真正的 socket。
/// </summary>
public class PongeeTcpTransportTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static async Task<bool> WriteAsync(NetworkStream stream, string text, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(text), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        return true;
    }

    [Fact]
    public async Task 送出讀取命令會收到控制器的一行回應()
    {
        await using var server = new FakePongeeServer((_, stream, ct) => WriteAsync(stream, "T\u000400\r\n", ct));
        using var transport = new PongeeTcpTransport("127.0.0.1", server.Port);

        var line = await transport.ExchangeAsync(PongeeFrame.ReadRequest(3), Timeout);

        Assert.Equal("T\u000400", line);
        Assert.Equal(new[] { "\u0005DO03" }, server.Requests);
    }

    [Fact]
    public async Task 回應被拆成兩段送達時仍能拼成一行()
    {
        await using var server = new FakePongeeServer(async (_, stream, ct) =>
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes("T\u0004"), ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            await Task.Delay(80, ct).ConfigureAwait(false);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("00\r\n"), ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            return true;
        });
        using var transport = new PongeeTcpTransport("127.0.0.1", server.Port);

        var line = await transport.ExchangeAsync(PongeeFrame.ReadRequest(3), Timeout);

        Assert.Equal("T\u000400", line);
    }

    [Fact]
    public async Task 控制器沒有回應時會丟逾時例外()
    {
        await using var server = new FakePongeeServer(async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            return true;
        });
        using var transport = new PongeeTcpTransport("127.0.0.1", server.Port);

        await Assert.ThrowsAsync<TimeoutException>(
            () => transport.ExchangeAsync(PongeeFrame.ReadRequest(3), TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task 控制器關閉連線後下一次呼叫會重新連線()
    {
        var calls = 0;
        await using var server = new FakePongeeServer(async (_, stream, ct) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return false;
            }

            return await WriteAsync(stream, "T\u000400\r\n", ct).ConfigureAwait(false);
        });
        using var transport = new PongeeTcpTransport("127.0.0.1", server.Port);

        await Assert.ThrowsAsync<IOException>(() => transport.ExchangeAsync(PongeeFrame.ReadRequest(3), Timeout));
        var line = await transport.ExchangeAsync(PongeeFrame.ReadRequest(3), Timeout);

        Assert.Equal("T\u000400", line);
    }

    [Fact]
    public async Task 釋放後再呼叫會丟ObjectDisposedException且重複釋放不丟例外()
    {
        await using var server = new FakePongeeServer((_, stream, ct) => WriteAsync(stream, "T\u000400\r\n", ct));
        var transport = new PongeeTcpTransport("127.0.0.1", server.Port);
        transport.Dispose();
        transport.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => transport.ExchangeAsync(PongeeFrame.ReadRequest(0), Timeout));
    }

    [Fact]
    public async Task 連續兩次問答不會把上一筆回應留給下一筆()
    {
        var calls = 0;
        await using var server = new FakePongeeServer((_, stream, ct) =>
        {
            var response = Interlocked.Increment(ref calls) == 1 ? "T\u000400\r\n" : "T\u000612\r\n";
            return WriteAsync(stream, response, ct);
        });
        using var transport = new PongeeTcpTransport("127.0.0.1", server.Port);

        var first = await transport.ExchangeAsync(PongeeFrame.ReadRequest(0), Timeout);
        var second = await transport.ExchangeAsync(PongeeFrame.OpenDoor(12), Timeout);

        Assert.Equal("T\u000400", first);
        Assert.Equal("T\u000612", second);
    }

    [Fact]
    public async Task 建構參數與逾時非正數時會直接擋下()
    {
        Assert.Throws<ArgumentException>(() => new PongeeTcpTransport(" ", 4001));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PongeeTcpTransport("127.0.0.1", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PongeeTcpTransport("127.0.0.1", 70000));
        using var transport = new PongeeTcpTransport("127.0.0.1", 4001);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => transport.ExchangeAsync(PongeeFrame.ReadRequest(0), TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => transport.ExchangeAsync(PongeeFrame.ReadRequest(0), TimeSpan.FromMilliseconds(-1)));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => transport.ExchangeAsync(null!, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public async Task 呼叫端取消會被視為取消而不是逾時且下次可重連()
    {
        var calls = 0;
        await using var server = new FakePongeeServer(async (_, stream, ct) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                return true;
            }

            return await WriteAsync(stream, "T\u000400\r\n", ct).ConfigureAwait(false);
        });
        using var transport = new PongeeTcpTransport("127.0.0.1", server.Port);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => transport.ExchangeAsync(PongeeFrame.ReadRequest(3), Timeout, cts.Token));
        var line = await transport.ExchangeAsync(PongeeFrame.ReadRequest(3), Timeout);

        Assert.Equal("T\u000400", line);
    }

}
