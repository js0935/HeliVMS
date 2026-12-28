using System.Text;
using HeliVMS.Devices.Pongee;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 門禁輪詢宿主（§86）：依 access_devices／access_doors 建立與停止監看；
/// 沒設定時什麼都不做（不建立連線），停用的控制器／沒有門的控制器都不建立監看。
/// </summary>
public class PongeeAccessHostTests : IDisposable
{
    private sealed class StubTransport(string line) : IPongeeTransport
    {
        public List<string> Requests { get; } = [];

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Requests.Add(Encoding.ASCII.GetString(request));
            return Task.FromResult(line);
        }

        public void Dispose()
        {
        }
    }

    private sealed class FailingTransport : IPongeeTransport
    {
        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
            => Task.FromException<string>(new TimeoutException("沒有回應"));

        public void Dispose()
        {
        }
    }

    private sealed class FixedParser(PongeeRecord record) : IPongeeRecordParser
    {
        public PongeeRecord Parse(string raw) => record;
    }

    private sealed class SequenceTransport(params string[] lines) : IPongeeTransport
    {
        private readonly Queue<string> _lines = new(lines);

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
            => Task.FromResult(_lines.Count > 0 ? _lines.Dequeue() : "T\u000400");

        public void Dispose()
        {
        }
    }

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public PongeeAccessHostTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-host-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public void RefreshAndStart會為每台啟用控制器建立監看()
    {
        var first = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(first, 1, "前門");
        var second = _devices.Add("二樓門禁", "192.168.1.51");
        _doors.Add(second, 2, "後門");
        var disabled = _devices.Add("停用控制器", "192.168.1.52", enabled: false);
        _doors.Add(disabled, 3, "側門");
        using var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000400"));

        host.RefreshAndStart();

        Assert.Equal(2, host.MonitorCount);
    }

    [Fact]
    public void 控制器沒有啟用中的門時不會建立監看()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(deviceId, 1, "前門", enabled: false);
        using var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000400"));

        host.RefreshAndStart();

        Assert.Equal(0, host.MonitorCount);
    }

    [Fact]
    public async Task 宿主注入的記錄解析器會傳給監看()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(deviceId, 3, "前門");
        var transport = new StubTransport("ABCDEFG695L");
        using var host = new PongeeAccessHost(_store, (_, _) => transport, recordParser: new PongeeRecordParser());
        host.RefreshAndStart();

        var monitor = host.GetMonitor(deviceId);
        Assert.NotNull(monitor);
        await monitor!.PollOnceAsync();

        var events = new DoorEventRepository(_store);
        var row = events.Query(new DoorEventQuery(DeviceId: (int)deviceId)).Single();
        Assert.Equal(PongeeRecordParser.ReasonOk, row.Reason);
    }

    [Fact]
    public void StopAll會停掉所有監看()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(deviceId, 1, "前門");
        using var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000400"));
        host.RefreshAndStart();

        host.StopAll();

        Assert.Equal(0, host.MonitorCount);
    }

    [Fact]
    public async Task 宿主接上通知服務時心跳離線會寫事件並排入通知佇列()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(deviceId, 1, "前門");
        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        using var host = new PongeeAccessHost(_store, (_, _) => new FailingTransport(), notifications: notifications);
        host.RefreshAndStart();
        var monitor = host.GetMonitor(deviceId);
        Assert.NotNull(monitor);

        // 連續失敗 3 次才離線（中間被退避跳過）：6 輪輪詢剛好達門檻。
        for (var i = 0; i < 6; i++)
        {
            await monitor!.PollOnceAsync();
        }

        Assert.Equal(2, notifications.PendingCount);
        var events = new AlarmEventRepository(_store).ListByRange(
            null,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5));
        Assert.Contains(events, e => e.EventType == AccessHeartbeatAlarm.DeviceOffline);
        Assert.Contains(events, e => e.EventType == AccessHeartbeatAlarm.DoorOffline);
        Assert.All(events, e => Assert.Equal(0, e.ChannelId));
    }

    [Fact]
    public async Task 宿主會轉送刷卡事件供門到攝影機連動使用()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 3, "前門");
        var raised = new List<DoorEvent>();
        using var host = new PongeeAccessHost(_store, (_, _) => new SequenceTransport("REC-HOST", "T\u000400"));
        host.DoorEventInserted += (_, e) => raised.Add(e);
        host.RefreshAndStart();

        await host.GetMonitor(deviceId)!.PollOnceAsync();

        var evt = Assert.Single(raised);
        Assert.Equal("REC-HOST", evt.CardId);
        Assert.Equal(doorId, evt.DoorId);
        Assert.Equal(deviceId, evt.DeviceId);
    }

    [Fact]
    public async Task 宿主會讀心跳門檻設定並套用到監視器()
    {
        var heartbeats = new AccessHeartbeatRepository(_store);
        var audit = new AuditLogRepository(_store);
        var settings = new SettingsRepository(_store);

        var device1 = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(device1, 1, "前門");
        settings.Set(AccessHeartbeatPolicy.MissedSettingKey, "1");
        using (var host = new PongeeAccessHost(_store, (_, _) => new FailingTransport()))
        {
            host.RefreshAndStart();
            await host.GetMonitor(device1)!.PollOnceAsync();
        }

        Assert.Equal(1, heartbeats.Get(AccessHeartbeatKind.Device, device1)!.Missed);
        Assert.Equal(2, audit.List(new AuditLogQuery { Action = "access.heartbeat.offline" }).Count);

        // 門檻 20：6 輪輪詢（3 次失敗，中間退避跳過）仍遠低於門檻 → 不寫離線稽核。
        var device2 = _devices.Add("二樓門禁", "192.168.1.51");
        _doors.Add(device2, 1, "後門");
        settings.Set(AccessHeartbeatPolicy.MissedSettingKey, "20");
        using (var host = new PongeeAccessHost(_store, (_, _) => new FailingTransport()))
        {
            host.RefreshAndStart();
            var monitor = host.GetMonitor(device2)!;
            for (var i = 0; i < 6; i++)
            {
                await monitor.PollOnceAsync();
            }
        }

        Assert.Equal(3, heartbeats.Get(AccessHeartbeatKind.Device, device2)!.Missed);
        Assert.Empty(audit.List(new AuditLogQuery { Action = "access.heartbeat.offline", TargetId = device2 }));
    }

    [Fact]
    public async Task 互鎖門仍開著時宿主拒絕開門且不送封包()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        var interlock = new AccessInterlockRepository(_store);
        var groupId = interlock.AddGroup("前室互鎖");
        interlock.AddDoor(groupId, doorA);
        interlock.AddDoor(groupId, doorB);

        var transports = new List<StubTransport>();
        using var host = new PongeeAccessHost(_store, (_, _) =>
        {
            var t = new StubTransport("T\u000612");
            transports.Add(t);
            return t;
        });

        var first = await host.OpenDoorAsync(doorA);
        Assert.True(first.Opened);
        Assert.Single(transports);

        var blocked = await host.OpenDoorAsync(doorB);
        Assert.Equal(PongeeDoorOpenOutcome.InterlockBlocked, blocked.Outcome);
        Assert.Contains("前門", blocked.Message);
        Assert.Single(transports); // 被互鎖擋下：沒有再開傳輸、沒有送 <06>DOaa
        Assert.Empty(transports[0].Requests.Skip(1));

        // 前一扇門的開門時間已過 → 放行。
        interlock.RecordOpening(doorA, DateTime.UtcNow.AddSeconds(-60), 5);
        var allowed = await host.OpenDoorAsync(doorB);
        Assert.True(allowed.Opened);
        Assert.Equal(2, transports.Count);
    }

    [Fact]
    public async Task OpenDoorAsync會用同一組傳輸送出開門封包()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 12, "前門");
        var transport = new StubTransport("T\u000612");
        using var host = new PongeeAccessHost(_store, (_, _) => transport);

        var result = await host.OpenDoorAsync(doorId);

        Assert.True(result.Opened);
        Assert.Equal(new[] { "\u0006DO12" }, transport.Requests);
    }

    [Fact]
    public async Task 送出控制器管理命令會走同一組傳輸並寫稽核()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50", stationAddress: 7);
        var transport = new StubTransport("T\u000600");
        using var host = new PongeeAccessHost(_store, (_, _) => transport);
        var audit = new AuditLogRepository(_store);

        var result = await host.SendControllerCommandAsync(deviceId, PongeeControllerCommand.Clock);

        Assert.Equal(PongeeControllerCommandOutcome.Sent, result.Outcome);
        Assert.Equal("\u0007WS007G\r\n", Assert.Single(transport.Requests));
        var row = Assert.Single(audit.List(new AuditLogQuery { Action = "access.controller.command" }));
        Assert.Equal(deviceId, row.TargetId);
        Assert.Contains("command=Clock", row.Detail);
        Assert.Contains("address=07", row.Detail);
        Assert.Contains("outcome=Sent", row.Detail);
        Assert.Contains("raw=T", row.Detail);
    }

    [Fact]
    public async Task 控制器管理命令失敗仍寫稽核且不丟例外()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        using var host = new PongeeAccessHost(_store, (_, _) => new FailingTransport());
        var audit = new AuditLogRepository(_store);

        var result = await host.SendControllerCommandAsync(deviceId, PongeeControllerCommand.FunctionCode, value: "3200");

        Assert.Equal(PongeeControllerCommandOutcome.Timeout, result.Outcome);
        var row = Assert.Single(audit.List(new AuditLogQuery { Action = "access.controller.command" }));
        Assert.Contains("command=FunctionCode", row.Detail);
        Assert.Contains("outcome=Timeout", row.Detail);
        Assert.Contains("raw=-", row.Detail);
    }

    [Fact]
    public async Task 找不到控制器與停用控制器都不建立傳輸()
    {
        var created = 0;
        using var host = new PongeeAccessHost(
            _store,
            (_, _) =>
            {
                created++;
                return new StubTransport("T\u000600");
            });

        var missing = await host.SendControllerCommandAsync(999, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.DeviceNotFound, missing.Outcome);

        var disabledId = _devices.Add("停用控制器", "192.168.1.60", enabled: false);
        var disabled = await host.SendControllerCommandAsync(disabledId, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.DeviceDisabled, disabled.Outcome);

        Assert.Equal(0, created);
        var audit = new AuditLogRepository(_store);
        Assert.Contains(audit.List(new AuditLogQuery { Action = "access.controller.command" }),
            a => a.Detail!.Contains("outcome=DeviceNotFound"));
        Assert.Contains(audit.List(new AuditLogQuery { Action = "access.controller.command" }),
            a => a.Detail!.Contains("outcome=DeviceDisabled"));
    }

    [Fact]
    public async Task 序列埠控制器的管理命令走序列埠工廠()
    {
        var deviceId = _devices.Add(
            "序列埠控制器",
            string.Empty,
            transport: "serial",
            serialPort: "COM7",
            stationAddress: 3);
        var transport = new StubTransport("T\u000600");
        PongeeSerialSettings? seen = null;
        using var host = new PongeeAccessHost(
            _store,
            (_, _) => throw new InvalidOperationException("不該走 TCP"),
            serialTransportFactory: settings =>
            {
                seen = settings;
                return transport;
            });

        var result = await host.SendControllerCommandAsync(deviceId, PongeeControllerCommand.Clock);

        Assert.Equal(PongeeControllerCommandOutcome.Sent, result.Outcome);
        Assert.NotNull(seen);
        Assert.Equal("COM7", seen!.PortName);
        Assert.Equal("\u0007WS003G\r\n", Assert.Single(transport.Requests));
    }

    [Fact]
    public async Task 緊急開門會略過互鎖且不存在的門回DoorNotFound()
    {
        var deviceId = _devices.Add("一號控制器", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        var interlock = new AccessInterlockRepository(_store);
        var groupId = interlock.AddGroup("前後互鎖");
        interlock.AddDoor(groupId, doorA);
        interlock.AddDoor(groupId, doorB);
        var transports = new List<StubTransport>();
        using var host = new PongeeAccessHost(_store, (_, _) =>
        {
            var t = new StubTransport("T\u000612");
            transports.Add(t);
            return t;
        });

        Assert.True((await host.OpenDoorAsync(doorA)).Opened);
        Assert.Equal(PongeeDoorOpenOutcome.InterlockBlocked, (await host.OpenDoorAsync(doorB)).Outcome);

        var emergency = await host.EmergencyOpenDoorAsync(doorB);

        Assert.True(emergency.Opened);
        Assert.Equal(2, transports.Count);
        Assert.Equal("\u0006DO02", Assert.Single(transports[1].Requests));
        Assert.Equal(PongeeDoorOpenOutcome.DoorNotFound, (await host.EmergencyOpenDoorAsync(999999)).Outcome);
    }

    [Fact]
    public async Task 開啟不存在停用或缺少控制器的門回對應結果()
    {
        var deviceId = _devices.Add("一號控制器", "192.168.1.50");
        var disabledDoor = _doors.Add(deviceId, 1, "停用門", enabled: false);
        var orphanDevice = _devices.Add("將刪除控制器", "192.168.1.51");
        var orphanDoor = _doors.Add(orphanDevice, 2, "孤兒門");
        _store.Execute("PRAGMA foreign_keys=OFF;");
        try
        {
            _devices.Delete(orphanDevice);
        }
        finally
        {
            _store.Execute("PRAGMA foreign_keys=ON;");
        }
        using var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000612"));

        Assert.Equal(PongeeDoorOpenOutcome.DoorNotFound, (await host.OpenDoorAsync(999999)).Outcome);
        Assert.Equal(PongeeDoorOpenOutcome.DoorDisabled, (await host.OpenDoorAsync(disabledDoor)).Outcome);
        Assert.Equal(PongeeDoorOpenOutcome.DeviceNotFound, (await host.OpenDoorAsync(orphanDoor)).Outcome);
    }

    [Fact]
    public async Task 互鎖阻擋門已不存在時訊息用井號編號顯示()
    {
        var deviceId = _devices.Add("一號控制器", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        var interlock = new AccessInterlockRepository(_store);
        var groupId = interlock.AddGroup("互鎖");
        interlock.AddDoor(groupId, doorA);
        interlock.AddDoor(groupId, doorB);
        interlock.RecordOpening(doorB, DateTime.UtcNow, 30);
        _store.Execute("PRAGMA foreign_keys=OFF;");
        try
        {
            _doors.Delete(doorB);
        }
        finally
        {
            _store.Execute("PRAGMA foreign_keys=ON;");
        }

        using var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000612"));
        var blocked = await host.OpenDoorAsync(doorA);

        Assert.Equal(PongeeDoorOpenOutcome.InterlockBlocked, blocked.Outcome);
        Assert.Contains($"#{doorB}", blocked.Message);
    }

    [Fact]
    public void 查不到監視器時回null且未啟動時計數為零()
    {
        using var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000600"));

        Assert.Null(host.GetMonitor(123456));
        host.StopAll();
        Assert.Equal(0, host.MonitorCount);
    }

    [Fact]
    public void 序列埠控制器啟動監視器時用裝置的序列埠設定()
    {
        var deviceId = _devices.Add(
            "序列埠控制器",
            string.Empty,
            transport: "serial",
            serialPort: "COM7",
            baudRate: 9600,
            dataBits: 7,
            parity: "E",
            stopBits: 2,
            interfaceMode: "rs485",
            stationAddress: 5);
        _doors.Add(deviceId, 3, "前門");
        PongeeSerialSettings? seen = null;
        using var host = new PongeeAccessHost(
            _store,
            (_, _) => throw new InvalidOperationException("序列埠裝置不應走 TCP"),
            serialTransportFactory: settings =>
            {
                seen = settings;
                return new StubTransport("T\u000400");
            });

        host.RefreshAndStart();

        Assert.Equal(1, host.MonitorCount);
        Assert.NotNull(seen);
        Assert.Equal("COM7", seen!.PortName);
        Assert.Equal(9600, seen.BaudRate);
        Assert.Equal(7, seen.DataBits);
        Assert.Equal("E", seen.Parity);
        Assert.Equal(2, seen.StopBits);
        Assert.Equal("rs485", seen.InterfaceMode);
        Assert.Equal(5, seen.StationAddress);
    }

    [Fact]
    public async Task Dispose後再啟動或送命令會丟ObjectDisposedException()
    {
        var host = new PongeeAccessHost(_store, (_, _) => new StubTransport("T\u000600"));
        host.Dispose();
        host.Dispose();

        Assert.Throws<ObjectDisposedException>(() => host.RefreshAndStart());
        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => host.SendControllerCommandAsync(1, PongeeControllerCommand.Clock));
    }

    [Fact]
    public async Task 送出命令可指定站號且裝置不存在時站號為00()
    {
        var deviceId = _devices.Add("一號控制器", "192.168.1.50", stationAddress: 7);
        var transport = new StubTransport("T\u000600");
        using var host = new PongeeAccessHost(_store, (_, _) => transport);
        var audit = new AuditLogRepository(_store);

        var result = await host.SendControllerCommandAsync(deviceId, PongeeControllerCommand.Clock, address: 5);

        Assert.Equal(PongeeControllerCommandOutcome.Sent, result.Outcome);
        Assert.Equal("\u0007WS005G\r\n", Assert.Single(transport.Requests));
        var row = Assert.Single(audit.List(new AuditLogQuery { Action = "access.controller.command" }));
        Assert.Contains("address=05", row.Detail);

        var missing = await host.SendControllerCommandAsync(424242, PongeeControllerCommand.Clock);
        Assert.Equal(PongeeControllerCommandOutcome.DeviceNotFound, missing.Outcome);
        var missingRow = audit.List(new AuditLogQuery { Action = "access.controller.command" })
            .Single(a => a.TargetId == 424242);
        Assert.Contains("address=00", missingRow.Detail);
    }
}
