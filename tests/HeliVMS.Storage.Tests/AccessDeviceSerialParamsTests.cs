using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁控制器的序列埠參數（<see cref="AccessDeviceRepository"/>，§239）。
///
/// <para>
/// 預設仍是 TCP（既有行為不變）；序列埠欄位只在 <c>transport=serial</c> 時要求埠名，
/// 而且埠名（COM1–COM256）、鮑率白名單、介面（rs232／rs422／rs485）、站號（0–99）、
/// 資料格式都要在寫入前擋下來——這些值之後會直接變成 COM 埠設定，錯了就是連不上。
/// </para>
/// </summary>
public sealed class AccessDeviceSerialParamsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;

    public AccessDeviceSerialParamsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-devserial-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    [Fact]
    public void 預設仍是TCP且序列欄位有預設值()
    {
        var id = _devices.Add("預設控制器", "192.168.1.50");

        var device = _devices.Get(id)!;

        Assert.Equal("tcp", device.Transport);
        Assert.Null(device.SerialPort);
        Assert.Equal(4800, device.BaudRate);
        Assert.Equal(8, device.DataBits);
        Assert.Equal("N", device.Parity);
        Assert.Equal(1, device.StopBits);
        Assert.Equal("rs232", device.InterfaceMode);
        Assert.Equal(0, device.StationAddress);
    }

    [Fact]
    public void 序列埠控制器的每個欄位都存得進去讀得回來()
    {
        var id = _devices.Add(
            "序列控制器",
            host: string.Empty,
            port: 4001,
            transport: AccessDeviceRepository.TransportSerial,
            serialPort: "COM7",
            baudRate: 9600,
            dataBits: 7,
            parity: "E",
            stopBits: 2,
            interfaceMode: AccessDeviceRepository.InterfaceRs485,
            stationAddress: 42);

        var device = _devices.Get(id)!;

        Assert.Equal("serial", device.Transport);
        Assert.Equal("COM7", device.SerialPort);
        Assert.Equal(9600, device.BaudRate);
        Assert.Equal(7, device.DataBits);
        Assert.Equal("E", device.Parity);
        Assert.Equal(2, device.StopBits);
        Assert.Equal("rs485", device.InterfaceMode);
        Assert.Equal(42, device.StationAddress);
        // 序列埠沒有 IP，host 以埠名補上（欄位 NOT NULL）。
        Assert.Equal("COM7", device.Host);
    }

    [Fact]
    public void 更新可以把TCP改成序列埠再改回來()
    {
        var id = _devices.Add("切換控制器", "192.168.1.51");

        _devices.Update(
            id,
            "切換控制器",
            "192.168.1.51",
            4001,
            transport: AccessDeviceRepository.TransportSerial,
            serialPort: "COM2",
            interfaceMode: AccessDeviceRepository.InterfaceRs422,
            stationAddress: 16);
        var serial = _devices.Get(id)!;
        Assert.Equal("serial", serial.Transport);
        Assert.Equal("COM2", serial.SerialPort);
        Assert.Equal("rs422", serial.InterfaceMode);
        Assert.Equal(16, serial.StationAddress);

        _devices.Update(id, "切換控制器", "192.168.1.51", 4001);
        var tcp = _devices.Get(id)!;
        Assert.Equal("tcp", tcp.Transport);
        Assert.Null(tcp.SerialPort);
    }

    [Theory]
    [InlineData("COM0")]
    [InlineData("COM257")]
    [InlineData("TTY0")]
    [InlineData("")]
    [InlineData("COM")]
    public void 序列埠名稱不合法會被擋下(string portName)
    {
        Assert.Throws<ArgumentException>(() => _devices.Add(
            "壞埠", string.Empty, transport: AccessDeviceRepository.TransportSerial, serialPort: portName));
    }

    [Fact]
    public void 序列埠模式沒給埠名會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _devices.Add(
            "沒埠名", "192.168.1.52", transport: AccessDeviceRepository.TransportSerial, serialPort: null));
    }

    [Fact]
    public void 鮑率必須在白名單內()
    {
        Assert.Throws<ArgumentException>(() => _devices.Add("壞鮑率", "192.168.1.53", baudRate: 12345));

        var id = _devices.Add("好鮑率", "192.168.1.53", baudRate: 19200);
        Assert.Equal(19200, _devices.Get(id)!.BaudRate);
    }

    [Fact]
    public void 介面站號與資料格式都要合法()
    {
        Assert.Throws<ArgumentException>(() => _devices.Add("壞介面", "192.168.1.54", interfaceMode: "rs999"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _devices.Add("壞站號", "192.168.1.54", stationAddress: 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => _devices.Add("負站號", "192.168.1.54", stationAddress: -1));
        Assert.Throws<ArgumentException>(() => _devices.Add("壞資料位", "192.168.1.54", dataBits: 6));
        Assert.Throws<ArgumentException>(() => _devices.Add("壞同位", "192.168.1.54", parity: "X"));
        Assert.Throws<ArgumentException>(() => _devices.Add("壞停止位", "192.168.1.54", stopBits: 3));
        Assert.Throws<ArgumentException>(() => _devices.Add("壞傳輸", "192.168.1.54", transport: "usb"));
    }

    [Fact]
    public void 介面與傳輸的大小寫會正規化()
    {
        var id = _devices.Add(
            "大小寫", "192.168.1.55", transport: "SERIAL", serialPort: "com3", interfaceMode: "RS485", parity: "n");

        var device = _devices.Get(id)!;
        Assert.Equal("serial", device.Transport);
        Assert.Equal("COM3", device.SerialPort);
        Assert.Equal("rs485", device.InterfaceMode);
        Assert.Equal("N", device.Parity);
    }
}
