using HeliVMS.Devices.Pongee;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 門禁輪詢宿主（§86）：依 <c>access_devices</c>／<c>access_doors</c> 為每台啟用中的控制器
/// 建立一個 <see cref="PongeeDoorMonitor"/> 並啟動；設定改完呼叫 <see cref="RefreshAndStart"/> 重套。
/// <para>
/// 沒有任何設定的機器上它等於沒做任何事（不建立連線、不輪詢），所以桌面程式可以無條件建立。
/// </para>
/// </summary>
public sealed class PongeeAccessHost : IDisposable
{
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly DoorEventRepository _events;
    private readonly AccessHeartbeatRepository _heartbeats;
    private readonly AccessInterlockRepository _interlock;
    private readonly AccessCardFloorRepository _cardFloors;
    private readonly AccessElevatorRelayRepository _elevatorRelays;
    private readonly AccessElevatorRepository _elevators;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<string, int, IPongeeTransport> _transportFactory;
    private readonly Func<PongeeSerialSettings, IPongeeTransport> _serialTransportFactory;
    private readonly IPongeeRecordParser? _recordParser;
    private readonly DoorEventBus? _bus;
    private readonly Dictionary<long, PongeeDoorMonitor> _monitors = [];
    private readonly object _gate = new();
    private bool _disposed;

    // serialTransportFactory（§239）：序列埠控制器的傳輸工廠；null 時用真的 PongeeSerialTransport（Win32 COM 埠）。
    public PongeeAccessHost(
        SqliteStore store,
        Func<string, int, IPongeeTransport>? transportFactory = null,
        IPongeeRecordParser? recordParser = null,
        NotificationService? notifications = null,
        Func<PongeeSerialSettings, IPongeeTransport>? serialTransportFactory = null,
        DoorEventBus? bus = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _recordParser = recordParser;
        _bus = bus;
        _devices = new AccessDeviceRepository(store);
        _doors = new AccessDoorRepository(store);
        _events = new DoorEventRepository(store);
        _heartbeats = new AccessHeartbeatRepository(store);
        _interlock = new AccessInterlockRepository(store);
        _cardFloors = new AccessCardFloorRepository(store);
        _elevatorRelays = new AccessElevatorRelayRepository(store);
        _elevators = new AccessElevatorRepository(store);
        _audit = new AuditLogRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _notify = notifications is null ? null : notifications.Enqueue;
        _transportFactory = transportFactory ?? ((host, port) => new PongeeTcpTransport(host, port));
        _serialTransportFactory = serialTransportFactory ?? (static settings => new PongeeSerialTransport(settings));
    }

    /// <summary>輪詢日誌（接到既有的 IO 動作日誌即可）。</summary>
    public Action<string>? Log { get; set; }

    /// <summary>刷卡事件實際新增後引發（§157；由各監看器轉送，供門→攝影機連動使用）。</summary>
    public event EventHandler<DoorEvent>? DoorEventInserted;

    /// <summary>目前執行中的監看數（診斷／測試用）。</summary>
    public int MonitorCount
    {
        get
        {
            lock (_gate)
            {
                return _monitors.Count;
            }
        }
    }

    /// <summary>
    /// 重讀設定並重啟所有監看：先全部停掉再依資料庫現況建立。
    /// 沒有啟用中的門的控制器不建立監看（避免對著不存在的門一直送封包）。
    /// </summary>
    public void RefreshAndStart()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            StopAllLocked();
            // §158：心跳失聯門檻每次重套設定都重讀（設定中心／Web 改完呼叫 RefreshAndStart 即生效）。
            var missedThreshold = AccessHeartbeatPolicy.ReadMissedThreshold(_store);
            foreach (var device in _devices.List())
            {
                if (!device.Enabled)
                {
                    continue;
                }

                var doors = _doors.ListByDevice(device.Id).Where(d => d.Enabled).ToList();
                if (doors.Count == 0)
                {
                    continue;
                }

                var monitor = new PongeeDoorMonitor(
                    device,
                    doors,
                    CreateTransport(device),
                    _events,
                    parser: _recordParser,
                    log: Log,
                    heartbeats: _heartbeats,
                    audit: _audit,
                    missedThreshold: missedThreshold,
                    alarmEvents: _alarmEvents,
                    notify: _notify,
                    bus: _bus);
                monitor.EventInserted += (_, doorEvent) => OnDoorEventInserted(doorEvent);
                monitor.Start();
                _monitors[device.Id] = monitor;
            }
        }
    }

    /// <summary>
    /// 依控制器的傳輸方式建立傳輸（§239）：<c>serial</c> 走序列埠（RS-232／RS-422／RS-485），
    /// 其餘（預設 <c>tcp</c>）沿用原本的 TCP 工廠——既有行為不變。
    /// </summary>
    private IPongeeTransport CreateTransport(AccessDevice device)
        => string.Equals(device.Transport, AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
            ? _serialTransportFactory(SerialSettingsOf(device))
            : _transportFactory(device.Host, device.Port);

    private IPongeeTransport CreateTransportFromEndpoint(PongeeDeviceEndpoint endpoint)
        => string.Equals(endpoint.Transport, AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
            ? _serialTransportFactory(new PongeeSerialSettings(
                endpoint.SerialPort ?? endpoint.Host,
                endpoint.BaudRate,
                endpoint.DataBits,
                endpoint.Parity,
                endpoint.StopBits,
                endpoint.InterfaceMode,
                endpoint.StationAddress))
            : _transportFactory(endpoint.Host, endpoint.Port);

    private static PongeeSerialSettings SerialSettingsOf(AccessDevice device)
        => new(
            device.SerialPort ?? device.Host,
            device.BaudRate,
            device.DataBits,
            device.Parity,
            device.StopBits,
            device.InterfaceMode,
            device.StationAddress);

    /// <summary>取得某台控制器的監看器（診斷／測試用）；沒有建立時回 null。</summary>
    public PongeeDoorMonitor? GetMonitor(long deviceId)
    {
        lock (_gate)
        {
            return _monitors.TryGetValue(deviceId, out var monitor) ? monitor : null;
        }
    }

    /// <summary>
    /// 刷卡事件新增後的處理（§157 連動＋§276 樓層權限）：先轉送 <see cref="DoorEventInserted"/>，
    /// 再檢查門若綁了樓層群組且群組有對應樓層，這張卡在群組樓層裡沒有任何通行權限時，
    /// 補寫一筆 <c>floor-not-permitted</c> 拒絕事件＋事件中心事件（<c>access_floor_denied</c>）並通知。
    /// </summary>
    private void OnDoorEventInserted(DoorEvent doorEvent)
    {
        DoorEventInserted?.Invoke(this, doorEvent);
        try
        {
            CheckFloorPermission(doorEvent);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"樓層權限檢查例外：{ex.Message}");
        }
    }

    private void CheckFloorPermission(DoorEvent doorEvent)
    {
        // 控制器記錄的放行位尚未確認（PongeeRecordParser 一律回 false），所以只要解析成功（reason=ok）或已放行就檢查。
        var isSwipe = doorEvent.Granted || string.Equals(doorEvent.Reason, PongeeRecordParser.ReasonOk, StringComparison.OrdinalIgnoreCase);
        if (!isSwipe || string.IsNullOrWhiteSpace(doorEvent.CardId))
        {
            return;
        }

        var door = _doors.Get(doorEvent.DoorId);
        if (door is null)
        {
            return;
        }

        var elevatorNo = _elevators.ListDoorElevators()
            .FirstOrDefault(d => d.DoorId == door.Id)?.ElevatorNo;
        if (string.IsNullOrWhiteSpace(elevatorNo))
        {
            return;
        }

        var relays = _elevatorRelays.RelayIdsForElevator(elevatorNo);
        if (relays.Count == 0)
        {
            return;
        }

        if (AccessElevatorRelayPolicy.IsCardAllowedForGroup(relays, _cardFloors.List(), doorEvent.CardId))
        {
            return;
        }

        var now = DateTime.UtcNow;
        _events.Insert(
            (int)door.DeviceId,
            (int)door.Id,
            doorEvent.CardId,
            doorEvent.Direction,
            granted: false,
            AccessDecision.CodeFloorNotPermitted,
            now);
        var detail = $"kind=floor;doorId={door.Id};name={door.Name};cardNo={doorEvent.CardId};group={elevatorNo}";
        var id = _alarmEvents.Insert(null, EventTaxonomy.AccessFloorDenied, now, null, detail);
        _notify?.Invoke(new AlarmEventRecord
        {
            Id = id,
            ChannelId = 0,
            EventType = EventTaxonomy.AccessFloorDenied,
            StartUtc = now,
            Detail = detail,
        });
        Log?.Invoke($"樓層權限不足：卡 {doorEvent.CardId} 在門 {door.Name}（群組 {elevatorNo}）");
    }

    /// <summary>停掉所有監看（不改設定）。</summary>
    public void StopAll()
    {
        lock (_gate)
        {
            StopAllLocked();
        }
    }

    /// <summary>遠端開門（§85）：沿用同一組傳輸工廠，查門／查控制器後送 <c>&lt;06&gt;DOaa</c>。</summary>
    public Task<PongeeDoorOpenResult> OpenDoorAsync(long doorId, CancellationToken cancellationToken = default)
    {
        var service = new PongeeDoorCommandService(
            id =>
            {
                var door = _doors.Get(id);
                return door is null
                    ? null
                    : new PongeeDoorTarget(door.Id, door.Name, door.Enabled, door.DeviceId, door.Address, door.OpenSeconds);
            },
            id =>
            {
                var device = _devices.Get(id);
                return device is null
                    ? null
                    : new PongeeDeviceEndpoint(
                        device.Id,
                        device.Name,
                        device.Enabled,
                        device.Host,
                        device.Port,
                        device.TimeoutMs,
                        device.Transport,
                        device.SerialPort,
                        device.BaudRate,
                        device.DataBits,
                        device.Parity,
                        device.StopBits,
                        device.InterfaceMode,
                        device.StationAddress);
            },
            _transportFactory,
            deviceTransportFactory: CreateTransportFromEndpoint,
            // §160：多門互鎖（開門／DO 橋接都走這裡）——同組其他門仍開著就拒絕，不送封包。
            interlockCheck: id =>
            {
                var block = _interlock.FindBlock(id, DateTime.UtcNow);
                if (block is null)
                {
                    return null;
                }

                var blocking = _doors.Get(block.BlockingDoorId);
                return new PongeeInterlockBlock(
                    block.BlockingDoorId,
                    blocking?.Name ?? $"#{block.BlockingDoorId}",
                    block.RemainingSeconds);
            },
            onOpened: (id, atUtc, openSeconds) => _interlock.RecordOpening(id, atUtc, openSeconds));
        return service.OpenDoorAsync(doorId, cancellationToken);
    }

    /// <summary>
    /// 緊急全開（§167）：與 <see cref="OpenDoorAsync"/> 相同送 <c>&lt;06&gt;DOaa</c>，但**跳過互鎖檢查**、
    /// 不記錄互鎖開門狀態（消防全開必須不受互鎖阻擋）。
    /// </summary>
    public Task<PongeeDoorOpenResult> EmergencyOpenDoorAsync(long doorId, CancellationToken cancellationToken = default)
    {
        var service = new PongeeDoorCommandService(
            id =>
            {
                var door = _doors.Get(id);
                return door is null
                    ? null
                    : new PongeeDoorTarget(door.Id, door.Name, door.Enabled, door.DeviceId, door.Address, door.OpenSeconds);
            },
            id =>
            {
                var device = _devices.Get(id);
                return device is null
                    ? null
                    : new PongeeDeviceEndpoint(
                        device.Id,
                        device.Name,
                        device.Enabled,
                        device.Host,
                        device.Port,
                        device.TimeoutMs,
                        device.Transport,
                        device.SerialPort,
                        device.BaudRate,
                        device.DataBits,
                        device.Parity,
                        device.StopBits,
                        device.InterfaceMode,
                        device.StationAddress);
            },
            _transportFactory,
            deviceTransportFactory: CreateTransportFromEndpoint);
        return service.OpenDoorAsync(doorId, cancellationToken);
    }

    /// <summary>
    /// 送出一個控制器管理命令（§259）：查控制器 → 用 §251 的封包建構器組封包 →
    /// 走同一組傳輸（TCP／序列埠）→ 解析回應，並寫一筆 <c>access.controller.command</c> 稽核。
    /// 失敗一律回結果不丟例外；只有呼叫端取消才往外拋。
    /// </summary>
    /// <param name="deviceId">控制器 id。</param>
    /// <param name="command">命令。</param>
    /// <param name="address">位址 00–99；省略時用控制器站號。</param>
    /// <param name="value">字串參數（依命令）。</param>
    /// <param name="first">PmCommand／PmCommandOver 的第一個參數。</param>
    /// <param name="second">PmCommand 的第二個參數。</param>
    /// <param name="cancellationToken">取消權杖。</param>
    public async Task<PongeeControllerCommandResult> SendControllerCommandAsync(
        long deviceId,
        PongeeControllerCommand command,
        int? address = null,
        string? value = null,
        byte first = 0,
        byte second = 0,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var service = new PongeeControllerCommandService(
            id =>
            {
                var device = _devices.Get(id);
                return device is null
                    ? null
                    : new PongeeDeviceEndpoint(
                        device.Id,
                        device.Name,
                        device.Enabled,
                        device.Host,
                        device.Port,
                        device.TimeoutMs,
                        device.Transport,
                        device.SerialPort,
                        device.BaudRate,
                        device.DataBits,
                        device.Parity,
                        device.StopBits,
                        device.InterfaceMode,
                        device.StationAddress);
            },
            CreateTransportFromEndpoint);
        var result = await service
            .SendAsync(deviceId, command, address, value, first, second, cancellationToken)
            .ConfigureAwait(false);
        var station = address ?? _devices.Get(deviceId)?.StationAddress ?? 0;
        _audit.Record(
            null,
            "access.controller.command",
            AuditCategories.Access,
            "access_device",
            deviceId,
            $"command={command} address={station:00} outcome={result.Outcome} raw={result.RawResponse ?? "-"}");
        return result;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopAll();
    }

    private void StopAllLocked()
    {
        foreach (var monitor in _monitors.Values)
        {
            monitor.Dispose();
        }

        _monitors.Clear();
    }
}
