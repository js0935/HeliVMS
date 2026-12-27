using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// 序列埠傳輸（<see cref="PongeeSerialTransport"/>，§239）——用假埠做無硬體測試。
///
/// <para>
/// 真的 COM 埠、RS-422 的 PCP832-X 與 RS-485 的方向腳都要硬體才能驗，所以這一層把
/// <see cref="IPongeeSerialPort"/> 抽出來：測試注入假埠，驗「送收、分次讀、逾時、重試、
/// RS-485 方向切換、RS-422 開通道、參數驗證」。TCP 的路徑（<see cref="PongeeTcpTransport"/>）完全沒動。
/// </para>
/// </summary>
public class PongeeSerialTransportTests
{
    /// <summary>假序列埠：可排入要「分批」吐出的位元組，記錄送出的位元組與方向切換。</summary>
    private sealed class FakeSerialPort : IPongeeSerialPort
    {
        private readonly Queue<byte[]> _chunks = new();

        public bool IsOpen { get; private set; }

        public int OpenCount { get; private set; }

        public int DisposeCount { get; private set; }

        public int DiscardCount { get; private set; }

        public List<byte[]> Writes { get; } = [];

        public List<bool> Directions { get; } = [];

        /// <summary>每次 Read 的「沒有資料」次數（模擬分次讀／延遲）。</summary>
        public int EmptyReadsBeforeData { get; set; }

        public int EmptyReadsLeft { get; private set; }

        /// <summary>每次 Read 開始前呼叫（用來在讀取途中取消權杖）。</summary>
        public Action? OnRead { get; set; }

        /// <summary>Read 要丟的例外（模擬對端重設／埠被關）。</summary>
        public Exception? ReadError { get; set; }

        /// <summary>Dispose 要丟的例外（模擬關埠失敗）。</summary>
        public bool DisposeThrows { get; set; }

        public void Enqueue(string text) => _chunks.Enqueue(Encoding.ASCII.GetBytes(text));

        public void EnqueueRaw(byte[] bytes) => _chunks.Enqueue(bytes);

        public void Open()
        {
            IsOpen = true;
            OpenCount++;
        }

        public void DiscardInput() => DiscardCount++;

        public void Write(byte[] buffer)
        {
            Writes.Add(buffer.ToArray());
            EmptyReadsLeft = EmptyReadsBeforeData;
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            OnRead?.Invoke();
            if (ReadError is not null)
            {
                throw ReadError;
            }

            if (EmptyReadsLeft > 0)
            {
                EmptyReadsLeft--;
                return 0;
            }

            if (_chunks.Count == 0)
            {
                return 0;
            }

            var chunk = _chunks.Dequeue();
            var take = Math.Min(chunk.Length, count);
            Array.Copy(chunk, 0, buffer, offset, take);
            if (take < chunk.Length)
            {
                var rest = new byte[chunk.Length - take];
                Array.Copy(chunk, take, rest, 0, rest.Length);
                var remaining = _chunks.ToArray();
                _chunks.Clear();
                _chunks.Enqueue(rest);
                foreach (var item in remaining)
                {
                    _chunks.Enqueue(item);
                }
            }

            return take;
        }

        public void SetDirection(bool transmit) => Directions.Add(transmit);

        public void Dispose()
        {
            IsOpen = false;
            DisposeCount++;
            if (DisposeThrows)
            {
                throw new IOException("關埠失敗（測試）。");
            }
        }
    }

    private static PongeeSerialSettings Settings(string iface = PongeeSerialSettings.Rs232, int station = 0)
        => new("COM3", 4800, 8, "N", 1, iface, station);

    [Fact]
    public async Task RS232送命令並讀回一行回應()
    {
        var port = new FakeSerialPort();
        port.Enqueue("T\u000600\r\n");
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        var response = await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));

        Assert.Equal("T\u000600", response);
        Assert.Single(port.Writes);
        Assert.Equal("<06>DO01", Encoding.ASCII.GetString(port.Writes[0]));
        Assert.Equal(1, port.OpenCount);
        // RS-232 不做方向切換。
        Assert.Empty(port.Directions);
    }

    [Fact]
    public async Task 分次讀不會被當成逾時()
    {
        var port = new FakeSerialPort { EmptyReadsBeforeData = 3 };
        port.Enqueue("T\u0006");
        port.Enqueue("00\r");
        port.Enqueue("\n");
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        var response = await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(2));

        Assert.Equal("T\u000600", response);
    }

    [Fact]
    public async Task 逾時會丟逾時例外並關埠讓下一輪重開()
    {
        var port = new FakeSerialPort();
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        var ex = await Assert.ThrowsAsync<TimeoutException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromMilliseconds(50)));

        Assert.Contains("毫秒內沒有回應", ex.Message);
        Assert.Equal(1, port.DisposeCount);

        // 下一輪重開（Open 再叫一次）且照常收得到。
        port.Enqueue("T\u000600\r\n");
        var response = await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000600", response);
        Assert.Equal(2, port.OpenCount);
    }

    [Fact]
    public async Task RS485半雙工送出前切發送送出後切回接收()
    {
        var port = new FakeSerialPort();
        port.Enqueue("T\u000600\r\n");
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs485), () => port);

        await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));

        Assert.Equal([true, false], port.Directions);
    }

    [Fact]
    public async Task RS422先開通道再送命令且通道號由站號推得()
    {
        var port = new FakeSerialPort();
        // 站號 20 → 通道 01（每 16 站一組）。
        port.Enqueue("\u0006A001\r");
        port.Enqueue("T\u000600\r\n");
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs422, station: 20), () => port);

        var response = await transport.ExchangeAsync("<06>DO20"u8.ToArray(), TimeSpan.FromSeconds(1));

        Assert.Equal("T\u000600", response);
        Assert.Equal(2, port.Writes.Count);
        Assert.Equal(new byte[] { 0x06, (byte)'A', (byte)'0', (byte)'0', (byte)'1', 0x0D }, port.Writes[0]);
        Assert.Equal("<06>DO20", Encoding.ASCII.GetString(port.Writes[1]));
    }

    [Fact]
    public async Task RS422開通道沒有回應時丟逾時例外()
    {
        var port = new FakeSerialPort();
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs422), () => port);

        var ex = await Assert.ThrowsAsync<TimeoutException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1)));

        Assert.Contains("通道 00 開啟沒有回應", ex.Message);
        // 通道沒開就不該送命令。
        Assert.Single(port.Writes);
    }

    [Fact]
    public async Task 同一個傳輸只開一次通道()
    {
        var port = new FakeSerialPort();
        port.Enqueue("\u0006A000\r");
        port.Enqueue("T\u000600\r\n");
        port.Enqueue("T\u000600\r\n");
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs422), () => port);

        await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));
        await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));

        // 開通道一次 ＋ 兩次命令 = 3 次寫入。
        Assert.Equal(3, port.Writes.Count);
    }

    [Theory]
    [InlineData("COM0")]
    [InlineData("COM257")]
    [InlineData("TTY0")]
    [InlineData("")]
    public void 埠名不合法時建構即拒絕(string portName)
    {
        Assert.Throws<ArgumentException>(() => new PongeeSerialTransport(new PongeeSerialSettings(portName), () => new FakeSerialPort()));
    }

    [Fact]
    public void 鮑率與介面與站號只收合法值()
    {
        Assert.Throws<ArgumentException>(() => new PongeeSerialTransport(new PongeeSerialSettings("COM3", 12345), () => new FakeSerialPort()));
        Assert.Throws<ArgumentException>(() => new PongeeSerialTransport(new PongeeSerialSettings("COM3", InterfaceMode: "rs999"), () => new FakeSerialPort()));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PongeeSerialTransport(new PongeeSerialSettings("COM3", StationAddress: 100), () => new FakeSerialPort()));
        Assert.Throws<ArgumentException>(() => new PongeeSerialTransport(new PongeeSerialSettings("COM3", Parity: "X"), () => new FakeSerialPort()));
        Assert.Throws<ArgumentException>(() => new PongeeSerialTransport(new PongeeSerialSettings("COM3", DataBits: 6), () => new FakeSerialPort()));
        Assert.Throws<ArgumentException>(() => new PongeeSerialTransport(new PongeeSerialSettings("COM3", StopBits: 3), () => new FakeSerialPort()));
    }

    [Fact]
    public void 通道號每十六站一組且夾在零到十五()
    {
        Assert.Equal(0, new PongeeSerialSettings("COM3", StationAddress: 0).Rs422Channel);
        Assert.Equal(0, new PongeeSerialSettings("COM3", StationAddress: 15).Rs422Channel);
        Assert.Equal(1, new PongeeSerialSettings("COM3", StationAddress: 16).Rs422Channel);
        Assert.Equal(6, new PongeeSerialSettings("COM3", StationAddress: 99).Rs422Channel);
    }

    [Fact]
    public async Task 送出前會丟掉接收緩衝的殘留()
    {
        var port = new FakeSerialPort();
        port.Enqueue("T\u000600\r\n");
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));

        Assert.Equal(1, port.DiscardCount);
    }

    [Fact]
    public async Task 逾時必須大於零()
    {
        var port = new FakeSerialPort();
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromMilliseconds(-1)));
        Assert.Equal(0, port.OpenCount);
    }

    [Fact]
    public void 重複釋放不會出錯()
    {
        var port = new FakeSerialPort();
        var transport = new PongeeSerialTransport(Settings(), () => port);

        transport.Dispose();
        transport.Dispose();

        // 從未開過埠，所以一次 Dispose 也不會發生。
        Assert.Equal(0, port.DisposeCount);
    }

    [Fact]
    public async Task 埠讀取丟例外時會關埠並把例外往外拋()
    {
        var port = new FakeSerialPort { ReadError = new IOException("對端重設（測試）。") };
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        var ex = await Assert.ThrowsAsync<IOException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1)));
        Assert.Contains("對端重設", ex.Message);
        Assert.Equal(1, port.DisposeCount);

        // 例外之後埠被關掉，下一輪重開且照常收得到。
        port.ReadError = null;
        port.Enqueue("T\u000600\r\n");
        var response = await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000600", response);
        Assert.Equal(2, port.OpenCount);
    }

    [Fact]
    public async Task 讀取途中取消會關埠並拋取消例外()
    {
        using var cts = new CancellationTokenSource();
        var port = new FakeSerialPort { OnRead = () => cts.Cancel() };
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(5), cts.Token));

        Assert.Equal(1, port.DisposeCount);
    }

    [Fact]
    public async Task 關埠時丟例外不會擋住下一輪重開()
    {
        var port = new FakeSerialPort { DisposeThrows = true };
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        await Assert.ThrowsAsync<TimeoutException>(
            () => transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromMilliseconds(50)));
        Assert.Equal(1, port.DisposeCount);

        port.DisposeThrows = false;
        port.Enqueue("T\u000600\r\n");
        var response = await transport.ExchangeAsync("<06>DO01"u8.ToArray(), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000600", response);
        Assert.Equal(2, port.OpenCount);
    }
}
