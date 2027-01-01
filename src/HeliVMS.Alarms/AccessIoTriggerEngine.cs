using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 門禁事件 → DO 動作的接線引擎（§441，設計見 docs/ACCESS-IO-MAP.md §4.1）。
/// 把 <c>door_events</c>（<see cref="DoorEvent"/>）轉成 <see cref="AccessIoDoorEvent"/>，
/// 交給 <see cref="AccessIoTriggerMatcher"/> 評估（冷卻／延遲／深度／去重），
/// 再由 <see cref="DrainDueAsync"/> 把到期動作寫到 IO 通道（脈衝到期後寫回 false）。
/// </summary>
/// <remarks>
/// 寫出透過注入的委派（正式接線傳 <c>IoMonitorHost.WriteOutputByIoChannelAsync</c>，
/// 測試傳假寫入器），因此 Modbus 實機不可用時仍可完整驗證脈衝／延遲／冷卻／防迴圈。
/// </remarks>
public sealed class AccessIoTriggerEngine : IDisposable
{
    private readonly SqliteStore _store;
    private readonly AccessIoTriggerRepository _triggers;
    private readonly IoPortRepository _ports;
    private readonly Func<int, bool, Task<bool>> _writeOutput;
    private readonly AccessIoTriggerMatcher _matcher;
    private readonly Action<string>? _log;
    private readonly object _gate = new();
    private readonly Dictionary<long, AccessIoTriggerRule> _rules = new();
    private readonly Dictionary<int, bool> _outputState = new();
    private readonly Dictionary<int, int> _pulseGeneration = new();
    private readonly List<PulseOff> _pulseOffs = new();
    private IDisposable? _subscription;
    private bool _disposed;

    private sealed record PulseOff(DateTime DueUtc, int ChannelId, int Generation);

    /// <param name="store">資料庫（讀 <c>access_io_triggers</c>／<c>io_ports</c>）。</param>
    /// <param name="writeOutput">DO 寫出（ioChannelId, on）→ 是否成功；null 時寫出視為失敗並記日誌。</param>
    /// <param name="bus">門禁事件匯流排；有給就自動訂閱（<see cref="Dispose"/> 時退訂）。</param>
    /// <param name="maxDepth">因果鏈深度上限（設計預設 4）。</param>
    /// <param name="maxPerMinute">每分鐘動作上限（設計預設 60）。</param>
    /// <param name="log">診斷日誌（可為 null）。</param>
    public AccessIoTriggerEngine(
        SqliteStore store,
        Func<int, bool, Task<bool>>? writeOutput = null,
        DoorEventBus? bus = null,
        int maxDepth = AccessIoTriggerMatcher.DefaultMaxDepth,
        int maxPerMinute = AccessIoTriggerMatcher.DefaultMaxPerMinute,
        Action<string>? log = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _triggers = new AccessIoTriggerRepository(store);
        _ports = new IoPortRepository(store);
        _writeOutput = writeOutput ?? (static (_, _) => Task.FromResult(false));
        _matcher = new AccessIoTriggerMatcher(maxDepth, maxPerMinute);
        _log = log;
        Reload();
        if (bus is not null)
        {
            _subscription = bus.Subscribe(evt => _ = HandleDoorEventAsync(evt));
        }
    }

    /// <summary>尚未到期的延遲動作數（測試與診斷用）。</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _matcher.Pending.Count + _pulseOffs.Count;
            }
        }
    }

    /// <summary>重新載入觸發器規則並清空冷卻／去重／延遲佇列。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _rules.Clear();
            foreach (var trigger in _triggers.List())
            {
                _rules[trigger.Id] = new AccessIoTriggerRule(
                    trigger.Id,
                    trigger.Name,
                    trigger.DoorId,
                    trigger.EventType,
                    trigger.Direction,
                    trigger.CardMatch,
                    trigger.Action,
                    trigger.IoPortId,
                    trigger.IoChannelId,
                    trigger.PulseSeconds,
                    trigger.DelayMs,
                    trigger.CooldownSec,
                    trigger.Enabled);
            }

            _matcher.Reset();
        }
    }

    /// <summary>
    /// 把一筆 <c>door_events</c> 事件轉成觸發器事件並評估（不寫 IO；寫出交給 <see cref="DrainDueAsync"/>）。
    /// </summary>
    public Task<IReadOnlyList<AccessIoScheduledAction>> HandleDoorEventAsync(
        DoorEvent doorEvent,
        int depth = 0,
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(doorEvent);
        var occurred = nowUtc ?? doorEvent.OccurredAtUtc;
        var evt = new AccessIoDoorEvent(
            doorEvent.DoorId,
            EventTypeOf(doorEvent),
            doorEvent.Direction,
            doorEvent.CardId,
            doorEvent.OccurredAtUtc,
            depth);
        return EvaluateAsync(evt, occurred, cancellationToken);
    }

    /// <summary>
    /// 直接以事件種類評估（門狀態機的 <c>door_open</c>／<c>door_closed</c>／<c>door_held</c>／<c>tamper</c>、
    /// 緊急 <c>emergency</c> 等非刷卡事件走這條）。
    /// </summary>
    public Task<IReadOnlyList<AccessIoScheduledAction>> HandleDoorIoEventAsync(
        long doorId,
        string eventType,
        string direction = "",
        string cardId = "",
        int depth = 0,
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var evt = new AccessIoDoorEvent(doorId, eventType, direction, cardId, now, depth);
        return EvaluateAsync(evt, now, cancellationToken);
    }

    /// <summary>
    /// 把已到期的動作寫到 IO 通道：<c>pulse</c> 寫 true 並排入 pulse-off（到期寫回 false）、
    /// <c>on</c>／<c>off</c> 直接寫、<c>toggle</c> 依上次狀態反相。回傳這次成功寫出的次數。
    /// </summary>
    public async Task<int> DrainDueAsync(DateTime? nowUtc = null, CancellationToken cancellationToken = default)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        IReadOnlyList<AccessIoScheduledAction> due;
        lock (_gate)
        {
            due = _matcher.DrainDue(now);
        }

        var written = 0;
        foreach (var action in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ResolveChannel(action) is not int channelId)
            {
                _log?.Invoke($"觸發器 #{action.TriggerId}（{action.Name}）找不到目標通道，略過");
                continue;
            }

            var ok = action.Action switch
            {
                "pulse" => await WriteAsync(channelId, true, now, action, cancellationToken).ConfigureAwait(false),
                "on" => await WriteAsync(channelId, true, now, action, cancellationToken).ConfigureAwait(false),
                "off" => await WriteAsync(channelId, false, now, action, cancellationToken).ConfigureAwait(false),
                "toggle" => await WriteAsync(channelId, !CurrentState(channelId), now, action, cancellationToken).ConfigureAwait(false),
                _ => false,
            };

            if (ok)
            {
                written++;
                if (action.Action == "pulse")
                {
                    SchedulePulseOff(channelId, now, action);
                }
            }
        }

        written += await DrainPulseOffsAsync(now, cancellationToken).ConfigureAwait(false);
        return written;
    }

    /// <summary>把 <c>door_events</c> 的一筆事件映射成觸發器事件種類（放行／拒絕；脅迫相關 reason 視為 tamper）。</summary>
    public static string EventTypeOf(DoorEvent doorEvent)
    {
        ArgumentNullException.ThrowIfNull(doorEvent);
        var reason = doorEvent.Reason ?? string.Empty;
        if (reason.Contains("coercion", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("duress", StringComparison.OrdinalIgnoreCase)
            || reason.Contains("tamper", StringComparison.OrdinalIgnoreCase))
        {
            return "tamper";
        }

        return doorEvent.Granted ? "granted" : "denied";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _subscription?.Dispose();
        _subscription = null;
    }

    private async Task<IReadOnlyList<AccessIoScheduledAction>> EvaluateAsync(
        AccessIoDoorEvent evt,
        DateTime now,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AccessIoTriggerRule[] rules;
        lock (_gate)
        {
            rules = _rules.Values.ToArray();
        }

        var skips = new Dictionary<long, AccessIoTriggerSkip>();
        IReadOnlyList<AccessIoScheduledAction> scheduled;
        lock (_gate)
        {
            scheduled = _matcher.Evaluate(evt, rules, now, skips);
        }

        foreach (var pair in skips)
        {
            if (pair.Value is AccessIoTriggerSkip.CoolingDown
                or AccessIoTriggerSkip.DepthExceeded
                or AccessIoTriggerSkip.RateLimited
                or AccessIoTriggerSkip.Duplicate)
            {
                _log?.Invoke($"觸發器 #{pair.Key} 略過：{pair.Value}");
            }
        }

        return scheduled;
    }

    private async Task<int> DrainPulseOffsAsync(DateTime now, CancellationToken cancellationToken)
    {
        List<PulseOff> due;
        lock (_gate)
        {
            due = _pulseOffs.Where(p => p.DueUtc <= now).ToList();
            foreach (var entry in due)
            {
                _pulseOffs.Remove(entry);
            }
        }

        var written = 0;
        foreach (var entry in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // 期間若同一通道又收到新的 ON（世代不同），舊的 pulse-off 不能把它關掉。
            lock (_gate)
            {
                if (_pulseGeneration.TryGetValue(entry.ChannelId, out var current) && current != entry.Generation)
                {
                    continue;
                }
            }

            var ok = await WriteOutputAsync(entry.ChannelId, false, "pulse-off", cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                written++;
            }
        }

        return written;
    }

    private void SchedulePulseOff(int channelId, DateTime now, AccessIoScheduledAction action)
    {
        int generation;
        int widthSeconds;
        lock (_gate)
        {
            generation = _pulseGeneration.TryGetValue(channelId, out var g) ? g + 1 : 1;
            _pulseGeneration[channelId] = generation;
            // pulse_seconds 0 時用該條規則的 cooldown_sec 當脈衝寬度（設計 §3.4），都 0 就至少 1 秒。
            var cooldown = _rules.TryGetValue(action.TriggerId, out var rule) ? rule.CooldownSec : 0;
            widthSeconds = action.PulseSeconds > 0 ? action.PulseSeconds : Math.Max(1, cooldown);
            _pulseOffs.Add(new PulseOff(now.AddSeconds(widthSeconds), channelId, generation));
        }

        _log?.Invoke($"DO ch{channelId} 脈衝 {widthSeconds} 秒（觸發器 #{action.TriggerId} {action.Name}）");
    }

    private bool CurrentState(int channelId)
    {
        lock (_gate)
        {
            return _outputState.TryGetValue(channelId, out var on) && on;
        }
    }

    private Task<bool> WriteAsync(
        int channelId,
        bool on,
        DateTime now,
        AccessIoScheduledAction action,
        CancellationToken cancellationToken)
        => WriteOutputAsync(channelId, on, $"觸發器 #{action.TriggerId} {action.Name}", cancellationToken);

    private async Task<bool> WriteOutputAsync(int channelId, bool on, string reason, CancellationToken cancellationToken)
    {
        bool ok;
        try
        {
            ok = await _writeOutput(channelId, on).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"DO ch{channelId} 寫出例外（{reason}）：{ex.Message}");
            return false;
        }

        if (ok)
        {
            lock (_gate)
            {
                _outputState[channelId] = on;
            }
        }

        _log?.Invoke(ok
            ? $"DO ch{channelId} → {(on ? "ON" : "OFF")}（{reason}）"
            : $"DO ch{channelId} 寫出失敗（{(on ? "ON" : "OFF")}，{reason}）");
        return ok;
    }

    private int? ResolveChannel(AccessIoScheduledAction action)
    {
        if (action.IoChannelId is int channelId)
        {
            return channelId;
        }

        if (action.IoPortId is int portId)
        {
            return _ports.Get(portId)?.IoChannelId;
        }

        return null;
    }
}
