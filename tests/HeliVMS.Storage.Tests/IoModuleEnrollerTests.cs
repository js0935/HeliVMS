using HeliVMS.Shared;
using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 「新增一顆 ADAM-6250」＝一次呼叫就要把模組與它的 8 DI／7 DO 全部建好。
/// </summary>
/// <remarks>
/// 現場需求是「我加一顆 ADAM-6250，要在 IO 裡看到 DI/DO 接點、要能掛規則、要能放上地圖」。
/// 模組（<c>io_devices</c>）與通道（<c>io_channels</c>）是兩張表，只寫一張的症狀是
/// 「模組加好了，接點一條都沒有」——兩邊都寫入成功，所以沒有任何錯誤訊息。
/// </remarks>
public sealed class IoModuleEnrollerTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-iomod-{Guid.NewGuid():N}.db");
    private readonly SqliteStore _store;
    private readonly IoRepository _io;

    public IoModuleEnrollerTests()
    {
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _io = new IoRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public void CHIYU機型記錄HTTP協定與點數()
    {
        var result = IoModuleEnroller.Enroll(_io, IoModuleProfile.ChiyuCyt133sc, "192.168.0.60");
        var device = _io.GetDevice(result.DeviceId)!;
        Assert.Equal("chiyu_http", device.Protocol);
        Assert.Equal("chiyu_cyt133sc", device.Model);
        Assert.Equal(3, result.DiCount);
        Assert.Equal(3, result.DoCount);
        Assert.Equal(80, device.Port);
    }

    [Fact]
    public void ADAM模組記錄機型且DO線圈位址從16起算()
    {
        var result = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.50");
        var device = _io.GetDevice(result.DeviceId)!;
        Assert.Equal("adam6250", device.Model);
        Assert.Equal(0x10, IoModuleProfile.DoCoilOffsetFor(device.Model, device.Name));
        Assert.Equal(0x10, IoModuleProfile.DoCoilOffsetFor("", "ADAM-6250"));
        Assert.Equal(0, IoModuleProfile.DoCoilOffsetFor("modbus", "Modbus/TCP 模組"));
    }

    [Fact]
    public void 新增ADAM6250會建立八個DI與七個DO()
    {
        var result = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.50");

        Assert.True(result.DeviceCreated);
        Assert.Equal(8, result.DiCount);
        Assert.Equal(7, result.DoCount);
        Assert.Equal(15, result.ChannelsCreated);

        var channels = _io.ListChannels(deviceId: result.DeviceId);
        Assert.Equal(["DI 1", "DI 2", "DI 3", "DI 4", "DI 5", "DI 6", "DI 7", "DI 8"],
            channels.Where(c => c.Direction == "DI").OrderBy(c => c.IoIndex).Select(c => c.Name));
        Assert.Equal(["DO 1", "DO 7"],
            new[] { channels.Where(c => c.Direction == "DO").OrderBy(c => c.IoIndex).First().Name,
                    channels.Where(c => c.Direction == "DO").OrderBy(c => c.IoIndex).Last().Name });
    }

    [Fact]
    public void 機型表的點數與QCV8001能力表一致()
    {
        // QCV8001 的 GetIODevModuleInfo 靜態表：ADAM-6250 是 8 DI／7 DO，6251 是 16 DI／0 DO，
        // 6256 是 0 DI／16 DO。抄型錄寫成 8/8 會讓操作員多接一個永遠不動作的繼電器。
        Assert.Equal((8, 7, 502, 1), (
            IoModuleProfile.Adam6250.DefaultDiCount,
            IoModuleProfile.Adam6250.DefaultDoCount,
            IoModuleProfile.Adam6250.DefaultPort,
            IoModuleProfile.Adam6250.DefaultUnitId));
        Assert.Equal((16, 0), (IoModuleProfile.Adam6251.DefaultDiCount, IoModuleProfile.Adam6251.DefaultDoCount));
        Assert.Equal((0, 16), (IoModuleProfile.Adam6256.DefaultDiCount, IoModuleProfile.Adam6256.DefaultDoCount));
        Assert.Equal((8, 8), (IoModuleProfile.GenericModbus.DefaultDiCount, IoModuleProfile.GenericModbus.DefaultDoCount));

        Assert.Equal("adam6251", IoModuleProfile.FromKind("adam6251").Kind);
        Assert.Equal("adam6256", IoModuleProfile.FromKind("adam6256").Kind);

        // CHIYU 走 HTTP（不是 Modbus），但已是支援的 IO 機型；Moxa／DFU 仍不混進機型表。
        Assert.Equal((3, 3, 80, "chiyu_http"), (
            IoModuleProfile.ChiyuCyt133sc.DefaultDiCount,
            IoModuleProfile.ChiyuCyt133sc.DefaultDoCount,
            IoModuleProfile.ChiyuCyt133sc.DefaultPort,
            IoModuleProfile.ChiyuCyt133sc.Protocol));
        Assert.Equal((10, 10, 80, "chiyu_http"), (
            IoModuleProfile.ChiyuBf1010.DefaultDiCount,
            IoModuleProfile.ChiyuBf1010.DefaultDoCount,
            IoModuleProfile.ChiyuBf1010.DefaultPort,
            IoModuleProfile.ChiyuBf1010.Protocol));
        Assert.DoesNotContain(IoModuleProfile.All, p => p.Kind is "moxa" or "dfu");
        Assert.Equal(
            ["adam6250", "adam6251", "adam6256", "chiyu_cyt133sc", "chiyu_bf1010", "modbus"],
            IoModuleProfile.All.Select(p => p.Kind));
    }

    [Fact]
    public void 連線參數沿用機型預設值()
    {
        var result = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, " 192.168.0.51 ");
        var device = _io.GetDevice(result.DeviceId)!;

        Assert.Equal("ADAM-6250", device.Name);
        Assert.Equal("192.168.0.51", device.Host);   // 前後空白不該變成位址的一部分
        Assert.Equal(502, device.Port);
        Assert.Equal(1, device.UnitId);
        Assert.Equal(500, device.PollMs);
    }

    [Fact]
    public void 兩顆同名模組會帶上位址以便在規則與地圖上分辨()
    {
        var first = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.60");

        // 表單預填的名字就是機型顯示名，所以第二顆十之八九也叫「ADAM-6250」。
        var second = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.61", name: "ADAM-6250");

        Assert.NotEqual(first.DeviceId, second.DeviceId);
        Assert.Equal(
            ["ADAM-6250", "ADAM-6250 (192.168.0.61)"],
            _io.ListDevices().OrderBy(d => d.Id).Select(d => d.Name).ToArray());

        // 同一台再一次（補點數）不該把名字改成帶位址的版本——那會讓已存的規則描述忽然換名字。
        var again = IoModuleEnroller.Enroll(
            _io, IoModuleProfile.Adam6250, "192.168.0.61", name: "ADAM-6250", diCount: 16);
        Assert.Equal("ADAM-6250 (192.168.0.61)", _io.GetDevice(again.DeviceId)!.Name);
    }

    [Fact]
    public void 同一個位址再新增一次只補缺的通道且不動既有設定()
    {
        var first = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.52");
        var di = _io.ListChannels(deviceId: first.DeviceId, direction: "DI");
        var di3 = di.Single(c => c.IoIndex == 2);
        var di5 = di.Single(c => c.IoIndex == 4);

        // 操作員把第 3 點改名、停用第 5 點，然後發現自己其實有 16 個 DI 而重新新增。
        _store.Execute("UPDATE io_channels SET name = $n WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", "大門磁簧");
                cmd.Parameters.AddWithValue("$id", di3.Id);
            });
        _io.SetChannelEnabled(di5.Id, enabled: false);

        var again = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.52", diCount: 16);

        Assert.Equal(
            ["192.168.0.52:502"],
            _io.ListDevices().Select(d => $"{d.Host}:{d.Port}").ToArray());
        Assert.False(again.DeviceCreated);           // 同一台模組，不是第二台
        Assert.Equal(first.DeviceId, again.DeviceId);
        Assert.Equal(8, again.ChannelsCreated);      // 只補了 8 個新的 DI
        Assert.Equal(16, again.DiCount);
        Assert.Equal(7, again.DoCount);

        var after = _io.ListChannels(deviceId: first.DeviceId, direction: "DI");
        Assert.Equal("大門磁簧", after.Single(c => c.IoIndex == 2).Name);   // 名字不被重建蓋掉
        Assert.False(after.Single(c => c.IoIndex == 4).Enabled);            // 停用狀態保留
    }

    [Fact]
    public void 同一台模組補點時提供新帳密會更新而空白不會清掉()
    {
        var first = IoModuleEnroller.Enroll(
            _io, IoModuleProfile.Adam6250, "192.168.0.70", username: "operator", password: "first-secret");
        Assert.Equal(("operator", "first-secret"), _io.GetDeviceCredentials(first.DeviceId));

        // 只為了補點數而重按新增（表單帳密留白）：既有憑證保留，不能被清成空字串。
        var toppedUp = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.70", diCount: 16);
        Assert.False(toppedUp.DeviceCreated);
        Assert.Equal(first.DeviceId, toppedUp.DeviceId);
        Assert.Equal(("operator", "first-secret"), _io.GetDeviceCredentials(first.DeviceId));

        // 只填一半也不算提供新帳密，避免只換帳號卻把密碼清掉的半套狀態。
        var half = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.70", username: "only-user");
        Assert.Equal(("operator", "first-secret"), _io.GetDeviceCredentials(half.DeviceId));

        // 完整填了新帳密才更新，而且仍然只有一台模組。
        var updated = IoModuleEnroller.Enroll(
            _io, IoModuleProfile.Adam6250, "192.168.0.70", username: "admin2", password: "second-secret");
        Assert.Equal(("admin2", "second-secret"), _io.GetDeviceCredentials(updated.DeviceId));
        Assert.Single(_io.ListDevices());
    }

    [Fact]
    public void 點數可以依表單覆寫()
    {
        var result = IoModuleEnroller.Enroll(_io, IoModuleProfile.Adam6250, "192.168.0.53", diCount: 4, doCount: 2);

        Assert.Equal(4, result.DiCount);
        Assert.Equal(2, result.DoCount);
    }

    [Fact]
    public void 認不得的機型退回一般Modbus而不是失敗()
    {
        // 舊資料或手動改過的 kind 不該讓模組打不開：預設 8/8 至少是能用的起點。
        var profile = IoModuleProfile.FromKind("adam-9999");

        Assert.Equal(IoModuleProfile.GenericModbus.Kind, profile.Kind);

        var result = IoModuleEnroller.Enroll(_io, profile, "192.168.0.54");
        Assert.Equal(8, result.DiCount);
        Assert.Equal(8, result.DoCount);
    }

    [Fact]
    public void 點數被夾在上限之內()
    {
        // 表單填 10000 不該讓伺服器嘗試讀 10000 個位元（Modbus 單次讀取上限 2000，而且會把 UI 卡住）。
        var profile = IoModuleProfile.Adam6250;

        Assert.Equal(IoModuleProfile.MaxChannelCount, profile.ResolveDiCount(10_000));
        Assert.Equal(profile.DefaultDiCount, profile.ResolveDiCount(0));
        Assert.Equal(profile.DefaultDiCount, profile.ResolveDiCount(null));
    }
}
