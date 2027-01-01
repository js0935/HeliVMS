using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// IO → 門禁的監看器（§442，設計見 docs/ACCESS-IO-MAP.md §4.2）：
/// 吃 DI 狀態（呼叫端傳入 <c>IoMonitorHost.States</c> 的結果或模擬值），餵給每扇門的
/// <see cref="AccessDoorIoStateMachine"/>，把 <c>door_open</c>／<c>door_closed</c>／
/// <c>door_held</c>／<c>tamper</c> 交給 <see cref="AccessIoTriggerEngine"/>；
/// 出口按鈕 DI 上升沿 → 開門；火警／緊急 DI 上升沿 → <see cref="AccessEmergencyService"/>。
/// </summary>
/// <remarks>
/// 這裡不直接讀硬體：<see cref="PollAsync"/> 的 <c>diStates</c> 由呼叫端從 <c>IoMonitorHost.States</c>
/// 或測試注入，因此 Modbus 不可用時也能完整驗證門磁／出口按鈕／門未關／防拆／火警全開。
/// </remarks>
public sealed class AccessDoorIoMonitor : IDisposable
{
    private sealed record DoorBinding(
        long DoorId,
        AccessDoorIoStateMachine Machine,
        int? SensorPort,
        int? ExitPort,
        bool ExitActiveLow);

    private sealed record EmergencyPort(int PortId, string Scope, long? GroupId);

    private readonly AccessDoorIoRepository _links;
    private readonly AccessIoTriggerRepository _triggers;
    private readonly Func<long, CancellationToken, Task<bool>>? _openDoor;
    private readonly AccessIoTriggerEngine? _engine;
    private readonly AccessEmergencyService? _emergency;
    private readonly Action<string>? _log;
    private readonly int _heldSeconds;
    private readonly int _tamperWindowSeconds;
    private readonly object _gate = new();
    private readonly Dictionary<long, DoorBinding> _doors = new();
    private readonly Dictionary<int, (long DoorId, string Role)> _portIndex = new();
    private readonly List<EmergencyPort> _emergencyPorts = new();
    private readonly Dictionary<int, bool> _lastDi = new();
    private bool _disposed;

    /// <param name="store">資料庫（讀 <c>access_door_io_links</c>／<c>access_io_triggers</c>）。</param>
    /// <param name="openDoor">出口按鈕要開門的委派（正式接線傳 <c>PongeeDoorCommandService.OpenDoorAsync</c> 的結果）。</param>
    /// <param name="engine">門禁事件→DO 觸發引擎（可為 null）。</param>
    /// <param name="emergency">緊急全開服務（火警 DI 用；可為 null）。</param>
    /// <param name="log">診斷日誌。</param>
    /// <param name="heldSeconds">門未關門檻（秒）。</param>
    /// <param name="tamperWindowSeconds">授權開門有效窗（秒）。</param>
    public AccessDoorIoMonitor(
        SqliteStore store,
        Func<long, CancellationToken, Task<bool>>? openDoor = null,
        AccessIoTriggerEngine? engine = null,
        AccessEmergencyService? emergency = null,
        Action<string>? log = null,
        int heldSeconds = AccessDoorIoStateMachine.DefaultHeldSeconds,
        int tamperWindowSeconds = AccessDoorIoStateMachine.DefaultTamperWindowSeconds)
    {
        ArgumentNullException.ThrowIfNull(store);
        _links = new AccessDoorIoRepository(store);
        _triggers = new AccessIoTriggerRepository(store);
        _openDoor = openDoor;
        _engine = engine;
        _emergency = emergency;
        _log = log;
        _heldSeconds = heldSeconds;
        _tamperWindowSeconds = tamperWindowSeconds;
        Reload();
    }

    /// <summary>目前有設定門磁／出口按鈕接點的門數（測試與診斷用）。</summary>
    public int DoorCount
    {
        get
        {
            lock (_gate)
            {
                return _doors.Count;
            }
        }
    }

    /// <summary>重新讀 <c>access_door_io_links</c> 與 <c>access_io_triggers</c>（設定改完呼叫）。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _doors.Clear();
            _portIndex.Clear();
            _emergencyPorts.Clear();

            var byDoor = _links.List()
                .Where(l => l.Enabled)
                .GroupBy(l => l.DoorId)
                .OrderBy(g => g.Key);
            foreach (var group in byDoor)
            {
                var doorId = group.Key;
                var sensor = group.FirstOrDefault(l => l.Role == "door_sensor" && l.IoPortId is not null);
                var exit = group.FirstOrDefault(l => l.Role == "exit_button" && l.IoPortId is not null);
                if (sensor is null && exit is null)
                {
                    continue;
                }

                var machine = new AccessDoorIoStateMachine(
                    doorId,
                    activeLow: sensor?.ActiveLow == true,
                    heldSeconds: _heldSeconds,
                    tamperWindowSeconds: _tamperWindowSeconds);
                _doors[doorId] = new DoorBinding(
                    doorId,
                    machine,
                    sensor?.IoPortId,
                    exit?.IoPortId,
                    exit?.ActiveLow == true);
                if (sensor?.IoPortId is int sensorPort)
                {
                    _portIndex[sensorPort] = (doorId, "door_sensor");
                }

                if (exit?.IoPortId is int exitPort)
                {
                    _portIndex[exitPort] = (doorId, "exit_button");
                }
            }

            foreach (var trigger in _triggers.List())
            {
                if (!trigger.Enabled
                    || trigger.EventType != "emergency"
                    || trigger.IoPortId is not int port)
                {
                    continue;
                }

                // 緊急全開的範圍：CardMatch 以 "group:N" 表示指定互鎖門組，其餘一律 all。
                var scope = "all";
                long? groupId = null;
                var match = trigger.CardMatch ?? string.Empty;
                if (match.StartsWith("group:", StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(match["group:".Length..], out var parsed)
                    && parsed > 0)
                {
                    scope = "group";
                    groupId = parsed;
                }

                _emergencyPorts.Add(new EmergencyPort(port, scope, groupId));
            }
        }
    }

    /// <summary>
    /// 餵一批 DI 狀態並處理邊緣：門磁 → 門狀態機 → 觸發引擎；出口按鈕 → 開門；
    /// 火警／緊急 DI → 緊急全開；最後對所有門做門未關檢查。回傳這次產生的門狀態事件。
    /// </summary>
    public async Task<IReadOnlyList<DoorIoEvent>> PollAsync(
        IReadOnlyDictionary<int, bool> diStates,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(diStates);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var events = new List<DoorIoEvent>();
        foreach (var (portId, raw) in diStates.OrderBy(static p => p.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            (long DoorId, string Role)? target;
            lock (_gate)
            {
                target = _portIndex.TryGetValue(portId, out var indexed) ? indexed : null;
            }

            if (target is { } binding)
            {
                if (binding.Role == "door_sensor")
                {
                    IReadOnlyList<DoorIoEvent> produced;
                    lock (_gate)
                    {
                        produced = _doors[binding.DoorId].Machine.OnDoorSensor(raw, nowUtc);
                    }

                    foreach (var evt in produced)
                    {
                        events.Add(evt);
                        await PublishAsync(binding.DoorId, evt, nowUtc, cancellationToken).ConfigureAwait(false);
                    }
                }
                else if (binding.Role == "exit_button")
                {
                    IReadOnlyList<DoorIoEvent> produced;
                    lock (_gate)
                    {
                        var doorBinding = _doors[binding.DoorId];
                        var pressed = doorBinding.ExitActiveLow ? !raw : raw;
                        produced = doorBinding.Machine.OnExitButton(pressed, nowUtc);
                    }

                    foreach (var evt in produced)
                    {
                        events.Add(evt);
                        await OpenDoorAsync(binding.DoorId, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            else
            {
                await HandleEmergencyPortAsync(portId, raw, cancellationToken).ConfigureAwait(false);
            }
        }

        events.AddRange(await TickAsync(nowUtc, cancellationToken).ConfigureAwait(false));
        return events;
    }

    /// <summary>
    /// 只做門未關檢查（不餵 DI）：門開超過門檻回一次 <c>door_held</c>，並送進觸發引擎。
    /// </summary>
    public async Task<IReadOnlyList<DoorIoEvent>> TickAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var events = new List<DoorIoEvent>();
        List<long> doorIds;
        lock (_gate)
        {
            doorIds = _doors.Keys.OrderBy(static id => id).ToList();
        }

        foreach (var doorId in doorIds)
        {
            IReadOnlyList<DoorIoEvent> produced;
            lock (_gate)
            {
                produced = _doors[doorId].Machine.Tick(nowUtc);
            }

            foreach (var evt in produced)
            {
                events.Add(evt);
                await PublishAsync(doorId, evt, nowUtc, cancellationToken).ConfigureAwait(false);
            }
        }

        return events;
    }

    public void Dispose() => _disposed = true;

    private async Task HandleEmergencyPortAsync(int portId, bool raw, CancellationToken cancellationToken)
    {
        bool rising;
        lock (_gate)
        {
            var previous = _lastDi.TryGetValue(portId, out var last) && last;
            _lastDi[portId] = raw;
            rising = raw && !previous;
        }

        if (!rising)
        {
            return;
        }

        List<EmergencyPort> matched;
        lock (_gate)
        {
            matched = _emergencyPorts.Where(p => p.PortId == portId).ToList();
        }

        foreach (var entry in matched)
        {
            if (_emergency is null)
            {
                _log?.Invoke($"火警 DI #{portId} 觸發，但沒有注入緊急全開服務");
                continue;
            }

            try
            {
                var result = await _emergency
                    .TriggerAsync(entry.Scope, entry.GroupId, "io_di", "io-monitor", cancellationToken)
                    .ConfigureAwait(false);
                _log?.Invoke(
                    $"火警 DI #{portId} 觸發緊急全開（{result.Scope}）：門 {result.Doors}、已開 {result.Opened}、失敗 {result.Failed}");
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                _log?.Invoke($"火警 DI #{portId} 觸發緊急全開失敗：{ex.Message}");
            }
        }
    }

    private async Task OpenDoorAsync(long doorId, CancellationToken cancellationToken)
    {
        if (_openDoor is null)
        {
            _log?.Invoke($"出口按鈕觸發門 #{doorId}，但沒有注入開門委派");
            return;
        }

        try
        {
            var ok = await _openDoor(doorId, cancellationToken).ConfigureAwait(false);
            _log?.Invoke(ok ? $"出口按鈕開門：門 #{doorId}" : $"出口按鈕開門失敗：門 #{doorId}");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or TimeoutException)
        {
            _log?.Invoke($"出口按鈕開門例外：門 #{doorId}：{ex.Message}");
        }
    }

    private async Task PublishAsync(long doorId, DoorIoEvent evt, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var eventType = evt.Type switch
        {
            DoorIoEventType.DoorOpen => "door_open",
            DoorIoEventType.DoorClosed => "door_closed",
            DoorIoEventType.DoorHeld => "door_held",
            DoorIoEventType.Tamper => "tamper",
            _ => null,
        };
        if (eventType is null || _engine is null)
        {
            return;
        }

        try
        {
            await _engine
                .HandleDoorIoEventAsync(doorId, eventType, direction: string.Empty, cardId: string.Empty, nowUtc: nowUtc)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _log?.Invoke($"門狀態事件 {eventType}（門 #{doorId}）送入觸發引擎失敗：{ex.Message}");
        }
    }

}
