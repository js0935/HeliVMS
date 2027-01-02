using System.Runtime.Versioning;
using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// §463（G10 軟體面）：<see cref="IPongeeSerialPort"/> 抽象邊界與假序列埠測試。
/// <para>
/// 補齊 <see cref="PongeeSerialTransport"/> 在真實 COM 埠之外的失敗與邊界路徑：埠不存在（開埠失敗）、
/// 傳輸中斷線（<c>IsOpen</c> 變 false 或寫入丟例外）、回應位元組一位元組分段到達、半截回應逾時、
/// RS-485 方向切換時序（送前切發送、送後切回接收，寫入失敗也切回），以及以
/// <see cref="PongeeFrame"/> 建封包→送出→<see cref="PongeeResponse"/> 解析的 round-trip；
/// 另以 <see cref="Win32SerialPort"/> 驗證未開埠防護、開不存在埠的例外與方向 hook。
/// </para>
/// </summary>
public class PongeeSerialPortContractTests
{
    /// <summary>假序列埠：可指定開埠失敗、斷線、寫入失敗，並記錄呼叫順序（方向切換時序）。</summary>
    private sealed class RecordingSerialPort : IPongeeSerialPort
    {
        private readonly Queue<byte[]> _chunks = new();

        public bool IsOpen { get; set; }

        public bool OpenThrows { get; set; }

        public Exception? OpenError { get; set; }

        public Exception? WriteError { get; set; }

        /// <summary>每次 Read 先回 0 幾次（模擬非阻塞讀的空輪詢）。</summary>
        public int EmptyReadsBeforeData { get; set; }

        public int EmptyReadsLeft { get; private set; }

        /// <summary>第一次 Write 之後把 <see cref="IsOpen"/> 設為 false（模擬 USB 拔線）。</summary>
        public bool CloseAfterFirstWrite { get; set; }

        public int OpenCount { get; private set; }

        public int DisposeCount { get; private set; }

        public int ReadCalls { get; private set; }

        public List<string> Events { get; } = [];

        public List<bool> Directions { get; } = [];

        public List<byte[]> Writes { get; } = [];

        public void Enqueue(string text) => _chunks.Enqueue(Encoding.ASCII.GetBytes(text));

        public void EnqueueRaw(params byte[] bytes) => _chunks.Enqueue(bytes);

        public void Open()
        {
            OpenCount++;
            Events.Add("open");
            if (OpenThrows)
            {
                throw OpenError ?? new IOException("無法開啟序列埠 COM3（Win32 錯誤 2）。");
            }

            IsOpen = true;
        }

        public void DiscardInput()
        {
            if (!IsOpen)
            {
                throw new InvalidOperationException("序列埠尚未開啟。");
            }

            Events.Add("discard");
        }

        public void Write(byte[] buffer)
        {
            if (!IsOpen)
            {
                throw new InvalidOperationException("序列埠尚未開啟。");
            }

            Writes.Add(buffer.ToArray());
            Events.Add($"write:{Encoding.ASCII.GetString(buffer)}");
            EmptyReadsLeft = EmptyReadsBeforeData;
            if (WriteError is not null)
            {
                throw WriteError;
            }

            if (CloseAfterFirstWrite)
            {
                IsOpen = false;
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            ReadCalls++;
            if (Events.Count == 0 || !Events[^1].StartsWith("read", StringComparison.Ordinal))
            {
                Events.Add("read");
            }

            if (!IsOpen)
            {
                throw new IOException("讀取序列埠 COM3 失敗（Win32 錯誤 22）。");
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

        public void SetDirection(bool transmit)
        {
            Directions.Add(transmit);
            Events.Add(transmit ? "dir:tx" : "dir:rx");
        }

        public void Dispose()
        {
            DisposeCount++;
            IsOpen = false;
        }
    }

    private static PongeeSerialSettings Settings(string iface = PongeeSerialSettings.Rs232, int station = 0)
        => new("COM3", 4800, 8, "N", 1, iface, station);

    [Fact]
    public async Task 序列埠不存在時開埠失敗會往外拋且下一次重試可恢復()
    {
        var port = new RecordingSerialPort { OpenThrows = true };
        var factoryCalls = 0;
        using var transport = new PongeeSerialTransport(Settings(), () =>
        {
            factoryCalls++;
            return port;
        });

        var ex = await Assert.ThrowsAsync<IOException>(
            () => transport.ExchangeAsync(PongeeFrame.OpenDoor(1), TimeSpan.FromSeconds(1)));
        Assert.Contains("無法開啟序列埠", ex.Message);
        Assert.Equal(1, factoryCalls);
        Assert.Equal(1, port.OpenCount);
        Assert.Empty(port.Writes);

        // 埠恢復（例如轉接器重新插上）後，下一次問答會再建一次埠並成功。
        port.OpenThrows = false;
        port.Enqueue("T\u000601\r\n");
        var response = await transport.ExchangeAsync(PongeeFrame.OpenDoor(1), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000601", response);
        Assert.Equal(2, factoryCalls);
        Assert.Equal(2, port.OpenCount);
        Assert.Single(port.Writes);
    }

    [Fact]
    public async Task 傳輸中斷線後下一次問答會自動重開埠()
    {
        // 先建立第一條連線，然後把它的 IsOpen 設為 false（模擬 USB 拔線）。
        var first = new RecordingSerialPort();
        first.Enqueue("T\u000601\r\n");
        var second = new RecordingSerialPort();
        second.Enqueue("T\u000602\r\n");
        var next = 0;
        using var transport = new PongeeSerialTransport(Settings(), () =>
        {
            next++;
            return next == 1 ? first : second;
        });

        var r1 = await transport.ExchangeAsync(PongeeFrame.OpenDoor(1), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000601", r1);

        first.IsOpen = false;
        var r2 = await transport.ExchangeAsync(PongeeFrame.OpenDoor(2), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000602", r2);
        Assert.Equal(2, next);
        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, second.OpenCount);
    }

    [Fact]
    public async Task 寫入時斷線會關埠並切回接收方向且下一次重開()
    {
        var first = new RecordingSerialPort
        {
            WriteError = new IOException("寫入序列埠 COM3 失敗（Win32 錯誤 22）。"),
        };
        var second = new RecordingSerialPort();
        second.Enqueue("T\u000603\r\n");
        var next = 0;
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs485), () =>
        {
            next++;
            return next == 1 ? first : second;
        });

        var ex = await Assert.ThrowsAsync<IOException>(
            () => transport.ExchangeAsync(PongeeFrame.OpenDoor(3), TimeSpan.FromSeconds(1)));
        Assert.Contains("寫入序列埠", ex.Message);
        // RS-485：送前切發送、寫入失敗仍要在 finally 切回接收。
        Assert.Equal([true, false], first.Directions);
        Assert.Equal(1, first.DisposeCount);

        var r = await transport.ExchangeAsync(PongeeFrame.OpenDoor(3), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000603", r);
        Assert.Equal(2, next);
        Assert.Equal([true, false], second.Directions);
    }

    [Fact]
    public async Task 回應一位元組一位元組分段到達仍能拼出完整一行()
    {
        var port = new RecordingSerialPort { EmptyReadsBeforeData = 1 };
        foreach (var b in Encoding.ASCII.GetBytes("T\u000605\r\n"))
        {
            port.EnqueueRaw(b);
        }

        using var transport = new PongeeSerialTransport(Settings(), () => port);

        var response = await transport.ExchangeAsync(PongeeFrame.OpenDoor(5), TimeSpan.FromSeconds(2));

        Assert.Equal("T\u000605", response);
        // 寫入後先 1 次空讀取，再 6 個位元組各一次 Read → 至少 7 次 Read。
        Assert.True(port.ReadCalls >= 7, $"ReadCalls={port.ReadCalls}");
    }

    [Fact]
    public async Task 半截回應逾時會關埠並丟逾時例外()
    {
        var port = new RecordingSerialPort();
        port.Enqueue("T\u000606");
        using var transport = new PongeeSerialTransport(Settings(), () => port);

        var ex = await Assert.ThrowsAsync<TimeoutException>(
            () => transport.ExchangeAsync(PongeeFrame.OpenDoor(6), TimeSpan.FromMilliseconds(60)));

        Assert.Contains("沒有回應", ex.Message);
        Assert.Equal(1, port.DisposeCount);

        port.Enqueue("\r\n");
        port.Enqueue("T\u000606\r\n");
        var response = await transport.ExchangeAsync(PongeeFrame.OpenDoor(6), TimeSpan.FromSeconds(1));
        Assert.Equal("T\u000606", response);
        Assert.Equal(2, port.OpenCount);
    }

    [Fact]
    public async Task RS485送出前切發送送出後切回接收且順序正確()
    {
        var port = new RecordingSerialPort();
        port.Enqueue("T\u000612\r\n");
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs485), () => port);

        await transport.ExchangeAsync(PongeeFrame.OpenDoor(12), TimeSpan.FromSeconds(1));

        Assert.Equal([true, false], port.Directions);
        var writeIndex = port.Events.FindIndex(e => e.StartsWith("write:", StringComparison.Ordinal));
        var txIndex = port.Events.IndexOf("dir:tx");
        var rxIndex = port.Events.IndexOf("dir:rx");
        var firstReadIndex = port.Events.IndexOf("read");
        Assert.True(txIndex >= 0 && writeIndex > txIndex, string.Join(",", port.Events));
        Assert.True(rxIndex > writeIndex && rxIndex < firstReadIndex, string.Join(",", port.Events));
        Assert.Equal("write:\u0006DO12", port.Events[writeIndex]);
    }

    [Fact]
    public async Task 封包送出與回應解析往返一致()
    {
        var port = new RecordingSerialPort();
        port.Enqueue("T\u000612\r\n");
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs485), () => port);

        var request = PongeeFrame.OpenDoor(12);
        var wire = await transport.ExchangeAsync(request, TimeSpan.FromSeconds(1));
        var response = PongeeResponse.TryParse(wire);

        Assert.Equal(request, Assert.Single(port.Writes));
        Assert.Equal(Encoding.ASCII.GetString(request), Encoding.ASCII.GetString(port.Writes[0]));
        Assert.NotNull(response);
        Assert.Equal(PongeeResponseKind.Ack, response!.Kind);
        Assert.Equal(12, response.Address);
        Assert.True(response.IsSuccess);
    }

    [Fact]
    public async Task RS422開通道與命令送出封包內容正確()
    {
        var port = new RecordingSerialPort();
        port.Enqueue("\u0006A001\r");
        port.Enqueue("T\u000612\r\n");
        using var transport = new PongeeSerialTransport(Settings(PongeeSerialSettings.Rs422, station: 20), () => port);

        var wire = await transport.ExchangeAsync(PongeeFrame.OpenDoor(20), TimeSpan.FromSeconds(1));

        Assert.Equal("T\u000612", wire);
        Assert.Equal(2, port.Writes.Count);
        Assert.Equal(PongeeFrame.Pcp832ChannelOpen(1), port.Writes[0]);
        Assert.Equal(PongeeFrame.OpenDoor(20), port.Writes[1]);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Win32序列埠未開啟時讀寫與清除輸入都會丟例外()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var port = new Win32SerialPort(Settings());
        Assert.False(port.IsOpen);
        Assert.Throws<InvalidOperationException>(() => port.Write([0x06]));
        Assert.Throws<InvalidOperationException>(() => port.Read(new byte[4], 0, 4));
        Assert.Throws<InvalidOperationException>(() => port.DiscardInput());
        port.Dispose();
        port.Dispose();
        Assert.False(port.IsOpen);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Win32序列埠開啟不存在的埠會丟出含埠名的例外()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var port = new Win32SerialPort(new PongeeSerialSettings("COM256"));
        var ex = Assert.Throws<IOException>(() => port.Open());
        Assert.Contains("COM256", ex.Message);
        Assert.False(port.IsOpen);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Win32序列埠方向切換只在變化時呼叫方向hook()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var calls = new List<bool>();
        using var port = new Win32SerialPort(Settings(PongeeSerialSettings.Rs485)) { DirectionHook = calls.Add };

        port.SetDirection(true);
        port.SetDirection(true);
        port.SetDirection(false);
        port.SetDirection(false);
        port.SetDirection(true);

        Assert.Equal([true, false, true], calls);
        Assert.True(port.IsTransmitting);
    }
}
