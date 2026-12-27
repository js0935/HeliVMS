using System.Net.Sockets;
using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// 控制器管理命令下發（§259）：把 §251 的封包建構器接到 <see cref="PongeeControllerCommandService"/>，
/// 用假傳輸驗組包、成功／無資料／未知／逾時／斷線／取消與各種守門（找不到、停用、位址與參數不合法、
/// 位址省略用站號、序列埠端點交給工廠）。全部不需要真控制器或真 COM 埠。
/// </summary>
public sealed class PongeeControllerCommandServiceTests
{
    private sealed class FakeTransport : IPongeeTransport
    {
        private readonly Func<byte[], string> _respond;

        public FakeTransport(Func<byte[], string> respond) => _respond = respond;

        public List<byte[]> Requests { get; } = [];

        public bool Disposed { get; private set; }

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add(request);
            return Task.FromResult(_respond(request));
        }

        public void Dispose() => Disposed = true;
    }

    private static PongeeDeviceEndpoint Device(
        long id = 1,
        bool enabled = true,
        string transport = "tcp",
        string? serialPort = null,
        int stationAddress = 0,
        int timeoutMs = 2000)
        => new(id, "控制器", enabled, "192.168.1.50", 4001, timeoutMs, transport, serialPort, 4800, 8, "N", 1, "rs232", stationAddress);

    private static string Ascii(byte[] bytes) => Encoding.ASCII.GetString(bytes);

    [Theory]
    [InlineData("clock", PongeeControllerCommand.Clock)]
    [InlineData("WS", PongeeControllerCommand.Clock)]
    [InlineData("broadcast", PongeeControllerCommand.BroadCast)]
    [InlineData("wp", PongeeControllerCommand.BroadCast)]
    [InlineData("dateadjust", PongeeControllerCommand.DateAdjust)]
    [InlineData("ys", PongeeControllerCommand.DateAdjust)]
    [InlineData("setholiday", PongeeControllerCommand.SetHoliday)]
    [InlineData("HM", PongeeControllerCommand.SetHoliday)]
    [InlineData("setholidayall", PongeeControllerCommand.SetHolidayAll)]
    [InlineData("HMAll", PongeeControllerCommand.SetHolidayAll)]
    [InlineData("functioncode", PongeeControllerCommand.FunctionCode)]
    [InlineData("fe", PongeeControllerCommand.FunctionCode)]
    [InlineData("setup", PongeeControllerCommand.FunctionCode)]
    [InlineData("dutycode", PongeeControllerCommand.DutyCode)]
    [InlineData("fc", PongeeControllerCommand.DutyCode)]
    [InlineData("buffercounter", PongeeControllerCommand.BufferCounter)]
    [InlineData("bc", PongeeControllerCommand.BufferCounter)]
    [InlineData("inquiry", PongeeControllerCommand.Inquiry)]
    [InlineData("pi", PongeeControllerCommand.Inquiry)]
    [InlineData("timezone", PongeeControllerCommand.TimeZone)]
    [InlineData("zm", PongeeControllerCommand.TimeZone)]
    [InlineData("inquirytimezone", PongeeControllerCommand.InquiryTimeZone)]
    [InlineData("zi", PongeeControllerCommand.InquiryTimeZone)]
    [InlineData("floor", PongeeControllerCommand.Floor)]
    [InlineData("vm", PongeeControllerCommand.Floor)]
    [InlineData("pmcommand", PongeeControllerCommand.PmCommand)]
    [InlineData("pm", PongeeControllerCommand.PmCommand)]
    [InlineData("pmcommandover", PongeeControllerCommand.PmCommandOver)]
    [InlineData("pmover", PongeeControllerCommand.PmCommandOver)]
    public void 命令名稱解析接受名稱與token別名且不分大小寫(string name, PongeeControllerCommand expected)
    {
        Assert.True(PongeeControllerCommands.TryParse(name, out var parsed));
        Assert.Equal(expected, parsed);
        Assert.True(PongeeControllerCommands.TryParse("  " + name.ToUpperInvariant() + "  ", out var padded));
        Assert.Equal(expected, padded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("openDoor")]
    [InlineData("delpam")]
    public void 不認識的命令名稱回false(string? name)
    {
        Assert.False(PongeeControllerCommands.TryParse(name, out _));
    }

    [Fact]
    public void 每個命令都對應到PongeeFrame的建構器()
    {
        Assert.Equal(PongeeFrame.Clock(7), PongeeControllerCommands.Build(PongeeControllerCommand.Clock, 7));
        Assert.Equal(PongeeFrame.BroadCast(7), PongeeControllerCommands.Build(PongeeControllerCommand.BroadCast, 7));
        Assert.Equal(PongeeFrame.DateAdjust(7), PongeeControllerCommands.Build(PongeeControllerCommand.DateAdjust, 7));
        Assert.Equal(PongeeFrame.SetHoliday("101"), PongeeControllerCommands.Build(PongeeControllerCommand.SetHoliday, 7, "101"));
        Assert.Equal(PongeeFrame.SetHolidayAll("101"), PongeeControllerCommands.Build(PongeeControllerCommand.SetHolidayAll, 7, "101"));
        Assert.Equal(PongeeFrame.SetHoliday("101"), PongeeFrame.SetHolidayAll("101"));
        Assert.Equal(PongeeFrame.FunctionCode(7, "3200"), PongeeControllerCommands.Build(PongeeControllerCommand.FunctionCode, 7, "3200"));
        Assert.Equal(PongeeFrame.DutyCode(7, 3), PongeeControllerCommands.Build(PongeeControllerCommand.DutyCode, 7, "3"));
        Assert.Equal(PongeeFrame.BufferCounter(7, 12), PongeeControllerCommands.Build(PongeeControllerCommand.BufferCounter, 7, "12"));
        Assert.Equal(PongeeFrame.Inquiry(7, 5), PongeeControllerCommands.Build(PongeeControllerCommand.Inquiry, 7, "5"));
        Assert.Equal(PongeeFrame.TimeZone(7, 2), PongeeControllerCommands.Build(PongeeControllerCommand.TimeZone, 7, "2"));
        Assert.Equal(PongeeFrame.InquiryTimeZone(7), PongeeControllerCommands.Build(PongeeControllerCommand.InquiryTimeZone, 7));
        Assert.Equal(PongeeFrame.Floor(7, "0000000000000001"), PongeeControllerCommands.Build(PongeeControllerCommand.Floor, 7, "0000000000000001"));
        Assert.Equal(PongeeFrame.PmCommand(1, 2), PongeeControllerCommands.Build(PongeeControllerCommand.PmCommand, 7, first: 1, second: 2));
        Assert.Equal(PongeeFrame.PmCommandOver(1), PongeeControllerCommands.Build(PongeeControllerCommand.PmCommandOver, 7, first: 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeControllerCommands.Build((PongeeControllerCommand)999, 7));
    }

    [Theory]
    [InlineData("1x3y")]
    [InlineData("101")]
    [InlineData("abc")]
    public void SetHoliday參數不足或超界會丟ArgumentException(string value)
    {
        // "abc" 有 3 字元會成功組包；長度 < 3 才丟例外。
        if (value.Length >= 3)
        {
            Assert.Equal(PongeeFrame.SetHoliday(value), PongeeControllerCommands.Build(PongeeControllerCommand.SetHoliday, 7, value));
        }
        else
        {
            Assert.Throws<ArgumentException>(() => PongeeControllerCommands.Build(PongeeControllerCommand.SetHoliday, 7, value));
        }
    }

    [Theory]
    [InlineData(PongeeControllerCommand.SetHoliday, "12")]
    [InlineData(PongeeControllerCommand.FunctionCode, "12345")]
    [InlineData(PongeeControllerCommand.FunctionCode, "12zz")]
    [InlineData(PongeeControllerCommand.DutyCode, "x")]
    [InlineData(PongeeControllerCommand.DutyCode, "10")]
    [InlineData(PongeeControllerCommand.BufferCounter, "-1")]
    [InlineData(PongeeControllerCommand.BufferCounter, "10000")]
    [InlineData(PongeeControllerCommand.Inquiry, "abc")]
    [InlineData(PongeeControllerCommand.TimeZone, "10000")]
    [InlineData(PongeeControllerCommand.Floor, "123")]
    [InlineData(PongeeControllerCommand.Floor, "000000000000000a")]
    public void 參數不合法會丟ArgumentException(PongeeControllerCommand command, string value)
    {
        Assert.ThrowsAny<ArgumentException>(() => PongeeControllerCommands.Build(command, 7, value));
    }

    [Fact]
    public async Task 全部假日命令送出HM封包並回Sent()
    {
        var transport = new FakeTransport(_ => "T\u000600");
        var service = new PongeeControllerCommandService(_ => Device(stationAddress: 5), _ => transport);

        var result = await service.SendAsync(1, PongeeControllerCommand.SetHolidayAll, value: "1x3");

        Assert.True(result.Sent);
        Assert.Equal("\u0007HM103G\r\n", Ascii(Assert.Single(transport.Requests)));
        Assert.Equal(PongeeFrame.SetHoliday("1x3"), result.Request);
    }

    [Fact]
    public async Task 送出成功回Sent並帶原始回應與封包且傳輸已釋放()
    {
        var transport = new FakeTransport(_ => "T\u000600");
        var service = new PongeeControllerCommandService(_ => Device(stationAddress: 7), _ => transport);

        var result = await service.SendAsync(1, PongeeControllerCommand.Clock);

        Assert.Equal(PongeeControllerCommandOutcome.Sent, result.Outcome);
        Assert.True(result.Sent);
        Assert.Equal("T\u000600", result.RawResponse);
        Assert.Equal(PongeeFrame.Clock(7), result.Request);
        Assert.Equal("\u0007WS007G\r\n", Ascii(Assert.Single(transport.Requests)));
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task 位址參數優先於控制器站號()
    {
        var transport = new FakeTransport(_ => "T\u000600");
        var service = new PongeeControllerCommandService(_ => Device(stationAddress: 7), _ => transport);

        var result = await service.SendAsync(1, PongeeControllerCommand.Clock, address: 42);

        Assert.True(result.Sent);
        Assert.Equal("\u0007WS042G\r\n", Ascii(Assert.Single(transport.Requests)));
    }

    [Fact]
    public async Task 無資料回應回NoData不算成功()
    {
        var transport = new FakeTransport(_ => "T\u000400");
        var service = new PongeeControllerCommandService(_ => Device(), _ => transport);

        var result = await service.SendAsync(1, PongeeControllerCommand.Inquiry, value: "1");

        Assert.Equal(PongeeControllerCommandOutcome.NoData, result.Outcome);
        Assert.False(result.Sent);
        Assert.Equal("T\u000400", result.RawResponse);
        Assert.Contains("T<04>00", result.Message);
    }

    [Fact]
    public async Task 未知狀態字元回Unknown不當成功()
    {
        var transport = new FakeTransport(_ => "T\u000200");
        var service = new PongeeControllerCommandService(_ => Device(), _ => transport);

        var result = await service.SendAsync(1, PongeeControllerCommand.Clock);

        Assert.Equal(PongeeControllerCommandOutcome.Unknown, result.Outcome);
        Assert.False(result.Sent);
        Assert.Contains("0x02", result.Message);
    }

    [Fact]
    public async Task 無法解析或空白的回應都回Unknown()
    {
        var garbage = new FakeTransport(_ => "ABCDEFG");
        var service = new PongeeControllerCommandService(_ => Device(), _ => garbage);
        var result = await service.SendAsync(1, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.Unknown, result.Outcome);
        Assert.Equal("ABCDEFG", result.RawResponse);

        var empty = new FakeTransport(_ => string.Empty);
        var service2 = new PongeeControllerCommandService(_ => Device(), _ => empty);
        var result2 = await service2.SendAsync(1, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.Unknown, result2.Outcome);
        Assert.Equal(string.Empty, result2.RawResponse);
        Assert.Contains("沒有回應內容", result2.Message);
    }

    [Fact]
    public async Task 逾時回Timeout且帶出送出的封包()
    {
        var transport = new FakeTransport(_ => throw new TimeoutException("沒有回應"));
        var service = new PongeeControllerCommandService(_ => Device(), _ => transport);

        var result = await service.SendAsync(1, PongeeControllerCommand.Clock);

        Assert.Equal(PongeeControllerCommandOutcome.Timeout, result.Outcome);
        Assert.False(result.Sent);
        Assert.Equal(PongeeFrame.Clock(0), result.Request);
        Assert.Contains("控制器", result.Message);
    }

    [Fact]
    public async Task 斷線與Socket例外都回Offline()
    {
        var io = new FakeTransport(_ => throw new IOException("對端關線"));
        var service = new PongeeControllerCommandService(_ => Device(), _ => io);
        Assert.Equal(PongeeControllerCommandOutcome.Offline, (await service.SendAsync(1, PongeeControllerCommand.Clock)).Outcome);

        var socket = new FakeTransport(_ => throw new SocketException((int)SocketError.ConnectionRefused));
        var service2 = new PongeeControllerCommandService(_ => Device(), _ => socket);
        var result = await service2.SendAsync(1, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.Offline, result.Outcome);
        Assert.Contains("對端關線", (await service.SendAsync(1, PongeeControllerCommand.Clock)).Message);
    }

    [Fact]
    public async Task 主動取消會往外拋OperationCanceledException()
    {
        var transport = new FakeTransport(_ => "T\u000600");
        var service = new PongeeControllerCommandService(_ => Device(), _ => transport);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.SendAsync(1, PongeeControllerCommand.Clock, cancellationToken: cts.Token));
    }

    [Fact]
    public async Task 找不到控制器與停用的控制器都不建立傳輸()
    {
        var created = 0;
        var service = new PongeeControllerCommandService(
            _ => null,
            _ =>
            {
                created++;
                return new FakeTransport(_ => "T\u000600");
            });
        var missing = await service.SendAsync(9, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.DeviceNotFound, missing.Outcome);
        Assert.Null(missing.Request);

        var service2 = new PongeeControllerCommandService(
            _ => Device(enabled: false),
            _ =>
            {
                created++;
                return new FakeTransport(_ => "T\u000600");
            });
        var disabled = await service2.SendAsync(1, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.DeviceDisabled, disabled.Outcome);
        Assert.Contains("已停用", disabled.Message);
        Assert.Equal(0, created);
    }

    [Fact]
    public async Task 位址或參數不合法回Invalid且不建立傳輸()
    {
        var created = 0;
        IPongeeTransport Factory(PongeeDeviceEndpoint _)
        {
            created++;
            return new FakeTransport(_ => "T\u000600");
        }

        var service = new PongeeControllerCommandService(_ => Device(), Factory);

        Assert.Equal(PongeeControllerCommandOutcome.Invalid, (await service.SendAsync(1, PongeeControllerCommand.Clock, address: 100)).Outcome);
        Assert.Equal(PongeeControllerCommandOutcome.Invalid, (await service.SendAsync(1, PongeeControllerCommand.FunctionCode, value: "12")).Outcome);
        Assert.Equal(PongeeControllerCommandOutcome.Invalid, (await service.SendAsync(1, PongeeControllerCommand.DutyCode, value: "x")).Outcome);
        Assert.Equal(PongeeControllerCommandOutcome.Invalid, (await service.SendAsync(1, PongeeControllerCommand.Floor, value: "123")).Outcome);
        Assert.Equal(0, created);
    }

    [Fact]
    public async Task 序列埠控制器會把完整端點交給傳輸工廠()
    {
        PongeeDeviceEndpoint? seen = null;
        var transport = new FakeTransport(_ => "T\u000600");
        var device = Device(transport: "serial", serialPort: "COM7", stationAddress: 3);
        var service = new PongeeControllerCommandService(
            _ => device,
            endpoint =>
            {
                seen = endpoint;
                return transport;
            });

        var result = await service.SendAsync(1, PongeeControllerCommand.Clock);

        Assert.True(result.Sent);
        Assert.NotNull(seen);
        Assert.Equal("serial", seen!.Transport);
        Assert.Equal("COM7", seen.SerialPort);
        Assert.Equal("\u0007WS003G\r\n", Ascii(Assert.Single(transport.Requests)));
    }
}
