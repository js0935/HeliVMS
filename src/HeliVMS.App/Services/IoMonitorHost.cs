using HeliVMS.Alarms;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App.Services;

/// <summary>Modbus DO 寫出失敗的原因（設定中心 ON/OFF 測試顯示用）。</summary>
public enum IoOutputWriteFailure
{
    None,
    ModuleMissing,
    ModuleDisabled,
    ModuleNotRunning,
    ChannelMissing,
    NotDo,
    ModuleOffline,
    WriteFailed,
}

/// <summary>
/// M40：警報 IO（§16.2）服務宿主——替每個啟用中的 io_devices 建立一個
/// <see cref="IoDeviceMonitor"/> 並承接其 io_input 事件（可接通知平面）；
/// 同時提供 DO 寫出介面（設定中心 DO 測試用）。
/// </summary>
public sealed class IoMonitorHost : IDisposable
{
    private readonly IoRepository _io;
    private readonly AlarmEventRepository _events;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _ioRules;
    private readonly IoRuleHost _ruleHost;
    private IIoOutputWriter? _cameraWriter;
    private IIoOutputWriter? _accessWriter;
    private readonly Dictionary<int, IoDeviceMonitor> _monitors = [];
    private readonly object _gate = new();
    private bool _disposed;

    public IoMonitorHost(
        SqliteStore store,
        IIoOutputWriter? outputWriter = null,
        IoSopRepository? sops = null,
        NotificationService? notifications = null,
        Func<AlarmEventRecord, Task>? routeAlarm = null,
        IoRuleHostActionHandler? hostAction = null,
        Action<string>? log = null,
        Func<int>? acknowledgeAlarms = null,
        Func<long, int?>? pulseSecondsFor = null)
    {
        _io = new IoRepository(store);
        _events = new AlarmEventRepository(store);
        _ports = new IoPortRepository(store);
        _ioRules = new IoRuleRepository(store);

        // 連動規則與攝影機乾接點共用同一套引擎；DO 依接點來源路由（Modbus 線圈 / 攝影機繼電器）。
        _ruleHost = new IoRuleHost(
            _ports,
            _ioRules,
            _events,
            outputWriter ?? new ModbusIoOutputWriter(_ports, WriteOutputByIoChannelAsync),
            sops: sops,
            notifications: notifications,
            routeAlarm: routeAlarm,
            hostAction: hostAction,
            log: log,
            acknowledgeAlarms: acknowledgeAlarms,
            pulseSecondsFor: pulseSecondsFor);
    }

    /// <summary>讓警報中心剛改完的 IO 連動規則立即生效（重建引擎）。</summary>
    public void ReloadRules() => _ruleHost.Reload();

    /// <summary>
    /// 執行一個 SOP 動作群組（事件規則的「執行動作群組」＝事件→IO 橋接，§21）。
    /// </summary>
    /// <remarks>
    /// 主視窗的事件規則命中後呼叫：群組步驟走 §17 同一份執行器（延遲、失敗隔離、深度上限）。
    /// </remarks>
    public Task RunSopGroupAsync(
        long groupId,
        long ruleId,
        long channelId,
        string? eventType,
        CancellationToken cancellationToken = default)
        => _ruleHost.ExecuteSopGroupAsync(groupId, ruleId, channelId, eventType, cancellationToken);

    /// <summary>
    /// 換上含攝影機繼電器的路由寫入器：Modbus 接點的連動也能驅動攝影機繼電器（反之亦然）。
    /// </summary>
    /// <remarks>
    /// 兩個宿主的建立順序互為前後，這裡在兩者都就緒後補上路由；
    /// 引擎持有的是寫入器介面，換實作不需要重建規則。
    /// </remarks>
    public void SetCameraWriter(IIoOutputWriter cameraWriter)
    {
        _cameraWriter = cameraWriter;
        ApplyRouter();
    }

    /// <summary>
    /// 換上含門禁開門的路由寫入器（§88）：<c>terminal_token</c> 綁了 <c>access-door:{{id}}</c> 的 DO 埠
    /// 會走門禁控制器，讓「刷卡放行 → 開門」「警報 → 開門」在規則中心可用。
    /// </summary>
    public void SetAccessWriter(IIoOutputWriter accessWriter)
    {
        _accessWriter = accessWriter;
        ApplyRouter();
    }

    private void ApplyRouter()
    {
        var modbus = new ModbusIoOutputWriter(_ports, WriteOutputByIoChannelAsync);
        _ruleHost.SetOutputWriter(new RoutingIoOutputWriter(_ports, _cameraWriter ?? modbus, modbus, _accessWriter));
    }

    /// <summary>任一監視器寫入 io_input 事件（與 motion/tamper 相同接法餵給通知平面）。</summary>
    public event EventHandler<AlarmEventRecord>? EventInserted;

    /// <summary>
    /// 任一監視器的規則動作鏈產出（帶畫面／截圖／播音／地圖／復歸；由主視窗執行）。
    /// </summary>
    /// <remarks>
    /// 與 <c>CameraDiHost.LinkTriggered</c> 同一個接法。缺了它，Modbus 模組 DI 的連動只會
    /// 落到事件與繼電器，畫面側（帶畫面／截圖／播音／地圖／復歸）整段沒有出口。
    /// </remarks>
    public event EventHandler<IReadOnlyList<IoAction>>? LinkTriggered;

    /// <summary>依資料庫現況同步監視器集合：新增啟用模組、移除停用/刪除的模組、重載通道。</summary>
    public void RefreshAndStart()
    {
        if (_disposed)
        {
            return;
        }

        var devices = _io.ListDevices();

        // Modbus 通道同步登記為接點（io_ports）：連動規則只認接點，
        // 通道改名／改極性／改綁定攝影機都要跟著，否則規則指向舊的硬體。
        SyncPortsForChannels();

        lock (_gate)
        {
            var keep = new HashSet<int>(devices.Where(d => d.Enabled).Select(d => d.Id));
            foreach (var stale in _monitors.Keys.Except(keep).ToList())
            {
                _monitors[stale].Dispose();
                _monitors.Remove(stale);
            }

            foreach (var dev in devices)
            {
                if (!dev.Enabled)
                {
                    continue;
                }

                if (_monitors.TryGetValue(dev.Id, out var existing))
                {
                    existing.RefreshChannels();
                }
                else
                {
                    var transport = string.Equals(dev.Protocol, "chiyu_http", StringComparison.OrdinalIgnoreCase)
                        ? new ChiyuIoTransport(dev.Host, dev.Port)
                        : null;
                    var monitor = new IoDeviceMonitor(dev, _io, _events, _ruleHost, _ports, transport: transport);
                    monitor.EventInserted += OnEventInserted;
                    monitor.LinkTriggered += OnLinkTriggered;
                    monitor.Start();
                    _monitors[dev.Id] = monitor;
                }
            }
        }
    }

    /// <summary>
    /// 某模組目前各 DI 通道的狀態（設定中心 IO 頁的「狀態」欄）。
    /// 沒有監視器（停用中、剛刪除）回空清單——UI 顯示「還不知道」而不是「全部斷開」。
    /// </summary>
    public IReadOnlyList<IoChannelState> States(int deviceId)
    {
        lock (_gate)
        {
            return _disposed || !_monitors.TryGetValue(deviceId, out var monitor)
                ? []
                : monitor.SnapshotStates();
        }
    }

    /// <summary>
    /// 某模組最近一次輪詢的結果（設定中心 IO 頁的「連線」欄）。
    /// <c>null</c>＝這個模組沒有在輪詢（停用中或不存在）。
    /// </summary>
    public (bool LastPollSucceeded, DateTimeOffset? LastPollUtc)? PollStatus(int deviceId)
    {
        lock (_gate)
        {
            if (_disposed || !_monitors.TryGetValue(deviceId, out var monitor))
            {
                return null;
            }

            return (monitor.LastPollSucceeded, monitor.LastPollUtc);
        }
    }

    /// <summary>DO 寫出（依 io_ports 的接點；連動規則的輸出路由走這裡）。</summary>
    public async Task<bool> WriteOutputByIoChannelAsync(int ioChannelId, bool on)
    {
        var ch = _io.GetChannel(ioChannelId);
        if (ch is null)
        {
            return false;
        }

        return await WriteOutputAsync(ch.DeviceId, ioChannelId, on).ConfigureAwait(false);
    }

    /// <summary>DO 寫出（任一監視器；依通道 ID；失敗或不存在回 false）。</summary>
    public async Task<bool> WriteOutputAsync(int deviceId, int channelId, bool on)
    {
        IoDeviceMonitor? monitor;
        lock (_gate)
        {
            if (_disposed || !_monitors.TryGetValue(deviceId, out monitor))
            {
                return false;
            }
        }

        return await monitor.WriteOutputByChannelAsync(channelId, on).ConfigureAwait(false);
    }

    /// <summary>最近一次 DO 寫出失敗的詳細原因（無錯誤回 null）。</summary>
    public string? LastOutputError(int deviceId)
    {
        lock (_gate)
        {
            return !_disposed && _monitors.TryGetValue(deviceId, out var monitor)
                ? monitor.LastWriteError
                : null;
        }
    }

    /// <summary>
    /// 診斷最近一次 DO 寫出失敗的原因：把「模組停用／監視未啟動／通道不是 DO／模組離線」
    /// 分開，避免操作員只看到一句合併訊息而無從查起。
    /// </summary>
    public IoOutputWriteFailure DiagnoseOutputFailure(int deviceId, int channelId)
    {
        if (_disposed)
        {
            return IoOutputWriteFailure.ModuleNotRunning;
        }

        var device = _io.GetDevice(deviceId);
        if (device is null)
        {
            return IoOutputWriteFailure.ModuleMissing;
        }

        if (!device.Enabled)
        {
            return IoOutputWriteFailure.ModuleDisabled;
        }

        IoDeviceMonitor? monitor;
        lock (_gate)
        {
            _monitors.TryGetValue(deviceId, out monitor);
        }

        if (monitor is null)
        {
            return IoOutputWriteFailure.ModuleNotRunning;
        }

        var channel = _io.GetChannel(channelId);
        if (channel is null)
        {
            return IoOutputWriteFailure.ChannelMissing;
        }

        if (channel.Direction != "DO")
        {
            return IoOutputWriteFailure.NotDo;
        }

        return monitor.LastPollSucceeded
            ? IoOutputWriteFailure.WriteFailed
            : IoOutputWriteFailure.ModuleOffline;
    }

    /// <summary>
    /// 把 Modbus 通道同步登記為接點（io_ports）；通道被刪除時連接點與其規則一起清掉。
    /// </summary>
    /// <remarks>
    /// 放在 RefreshAndStart（啟動與每次 IO 設定變更都會跑）：設定頁怎麼改都不會漏，
    /// 也不必在設定頁再接一次同步。
    /// </remarks>
    /// <summary>
    /// 把模組通道映到接點表。實作在 <see cref="IoPortMirror"/>：那是資料層的恆等式，
    /// 純 Web／Agent 部署也需要，寫在桌面端會讓它無法被測試（App 專案沒有執行期測試）。
    /// </summary>
    private void SyncPortsForChannels() => IoPortMirror.Sync(_io, _ports);


    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            foreach (var m in _monitors.Values)
            {
                m.Dispose();
            }

            _monitors.Clear();
        }
    }

    private void OnEventInserted(object? sender, AlarmEventRecord record)
    {
        if (!_disposed)
        {
            EventInserted?.Invoke(this, record);
        }
    }

    private void OnLinkTriggered(object? sender, IReadOnlyList<IoAction> actions)
    {
        if (!_disposed)
        {
            LinkTriggered?.Invoke(this, actions);
        }
    }
}