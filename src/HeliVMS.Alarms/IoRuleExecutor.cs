using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// App 端畫面／裝置動作（帶畫面、截圖、播音、地圖、復歸、PTZ 預設點）的處理器；
/// 由桌面端主視窗注入，未注入時安全略過。
/// </summary>
public delegate Task IoRuleHostActionHandler(IoAction action, CancellationToken cancellationToken);

/// <summary>
/// IO 規則動作執行器（§17）：把 <see cref="IoRuleEngine"/> 產出的有序動作逐項落地。
/// </summary>
/// <remarks>
/// <para>
/// 每個動作先依 <c>DelayMs</c> 等待再派送；單一動作拋例外只透過 <c>log</c> 留下痕跡，
/// 不中止後續動作——一顆壞掉的動作（例如相機離線導致 PTZ 失敗）不能吃掉整串連動。
/// </para>
/// <para>
/// Alarm／RouteAlarm 寫入 <c>alarm_events</c>（ChannelId &gt; 0 才寫，事件類型 fallback
/// <c>io_trigger</c>）；RouteAlarm 另交給注入的路由器（主視窗的 <c>RouteAlarm</c> 事件平面）。
/// ToggleDo 透過寫入器驅動硬體，<c>OutputSeconds &gt; 0</c> 先寫 ON 再排定自動復歸；
/// Notify 重用 <see cref="NotificationService.Enqueue"/>（非阻塞佇列）；SOP 以同一執行器
/// 遞迴展開群組步驟（限制深度並擋循環引用）。
/// </para>
/// </remarks>
public sealed class IoRuleExecutor
{
    /// <summary>SOP 群組巢狀展開深度上限（防止設定錯誤造成無界展開）。</summary>
    public const int MaxSopDepth = 8;

    private readonly AlarmEventRepository _events;
    private readonly Func<IIoOutputWriter> _writer;
    private readonly TimeProvider _clock;
    private IoSopRepository? _sops;
    private NotificationService? _notifications;
    private readonly Action<long, int>? _scheduleOutputReset;
    private readonly Func<long, bool>? _toggleOutputState;
    private readonly Func<long, int?>? _pulseSecondsFor;
    private Func<AlarmEventRecord, Task>? _routeAlarm;
    private IoRuleHostActionHandler? _hostAction;
    private Action<string>? _log;
    private Func<int>? _acknowledgeAlarms;
    private readonly Dictionary<long, bool> _fallbackOutputState = new();
    private readonly object _fallbackGate = new();

    public IoRuleExecutor(
        AlarmEventRepository events,
        Func<IIoOutputWriter> writer,
        TimeProvider? clock = null,
        IoSopRepository? sops = null,
        NotificationService? notifications = null,
        Action<long, int>? scheduleOutputReset = null,
        Func<long, bool>? toggleOutputState = null,
        Func<AlarmEventRecord, Task>? routeAlarm = null,
        IoRuleHostActionHandler? hostAction = null,
        Action<string>? log = null,
        Func<int>? acknowledgeAlarms = null,
        Func<long, int?>? pulseSecondsFor = null)
    {
        _events = events;
        _writer = writer;
        _clock = clock ?? TimeProvider.System;
        _sops = sops;
        _notifications = notifications;
        _scheduleOutputReset = scheduleOutputReset;
        _toggleOutputState = toggleOutputState;
        _pulseSecondsFor = pulseSecondsFor;
        _routeAlarm = routeAlarm;
        _hostAction = hostAction;
        _log = log;
        _acknowledgeAlarms = acknowledgeAlarms;
    }

    /// <summary>補上動作整合（給先建立宿主、後注入整合的模擬視窗使用）。</summary>
    public void Configure(
        IoSopRepository? sops,
        NotificationService? notifications,
        Func<AlarmEventRecord, Task>? routeAlarm,
        IoRuleHostActionHandler? hostAction,
        Action<string>? log,
        Func<int>? acknowledgeAlarms)
    {
        _sops = sops;
        _notifications = notifications;
        _routeAlarm = routeAlarm;
        _hostAction = hostAction;
        _log = log;
        _acknowledgeAlarms = acknowledgeAlarms;
    }

    /// <summary>依清單順序逐項執行動作（延遲、失敗隔離皆在此套用）。</summary>
    public async Task ExecuteAsync(IReadOnlyList<IoAction> actions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actions);
        foreach (var action in actions)
        {
            await ExecuteOneAsync(action, cancellationToken, depth: 0, activeSopGroups: null).ConfigureAwait(false);
        }
    }

    private async Task ExecuteOneAsync(
        IoAction action,
        CancellationToken cancellationToken,
        int depth,
        HashSet<long>? activeSopGroups)
    {
        try
        {
            if (action.DelayMs > 0)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(action.DelayMs),
                    _clock,
                    cancellationToken).ConfigureAwait(false);
            }

            await DispatchAsync(action, cancellationToken, depth, activeSopGroups).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"規則 {action.RuleId} 動作 {action.Kind} 失敗：{ex.Message}");
        }
    }

    private async Task DispatchAsync(
        IoAction action,
        CancellationToken cancellationToken,
        int depth,
        HashSet<long>? activeSopGroups)
    {
        switch (action.Kind)
        {
            case IoActionKind.Alarm:
                WriteAlarmEvent(action);
                break;

            case IoActionKind.RouteAlarm:
                await WriteRouteAlarmAsync(action).ConfigureAwait(false);
                break;

            case IoActionKind.ToggleDo:
                await ExecuteToggleDoAsync(action, cancellationToken).ConfigureAwait(false);
                break;

            case IoActionKind.Notify:
                EnqueueNotification(action);
                break;

            case IoActionKind.Sop:
                await ExecuteSopAsync(action, cancellationToken, depth, activeSopGroups).ConfigureAwait(false);
                break;

            case IoActionKind.AcknowledgeAlarms:
                ExecuteAcknowledgeAlarms(action);
                break;

            case IoActionKind.BringToWall:
            case IoActionKind.Snapshot:
            case IoActionKind.Sound:
            case IoActionKind.MapFocus:
            case IoActionKind.ResetLayout:
            case IoActionKind.PtzPreset:
            case IoActionKind.AccessEmergency:
                if (_hostAction is not null)
                {
                    await _hostAction(action, cancellationToken).ConfigureAwait(false);
                }

                break;

            default:
                _log?.Invoke($"規則 {action.RuleId} 出現未知動作種類 {action.Kind}。");
                break;
        }

        // 舊單動作規則（Alarm／ToggleDo）把畫面連動掛在同一筆動作的 legacy 欄位；
        // §17 起這些欄位也由宿主處理器執行，且必須在執行器內依序等待，
        // 不能再讓監視器的 LinkTriggered 事後重跑一次（會截兩張圖、播兩次音）。
        if (!IsHostUiAction(action.Kind)
            && _hostAction is not null
            && HasLegacyLinkEffects(action))
        {
            await _hostAction(action, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsHostUiAction(IoActionKind kind) => kind is
        IoActionKind.BringToWall or
        IoActionKind.Snapshot or
        IoActionKind.Sound or
        IoActionKind.MapFocus or
        IoActionKind.ResetLayout or
        IoActionKind.PtzPreset or
        IoActionKind.AccessEmergency;

    private static bool HasLegacyLinkEffects(IoAction action) =>
        action.LinkChannelId is not null
        || action.LinkSnapshot
        || !string.IsNullOrWhiteSpace(action.LinkSoundPath)
        || action.LinkMap
        || action.ResetSeconds > 0;

    private static string BuildDetail(IoAction action)
        => $"rule={action.RuleId};port={action.InputPortId};event={action.EventType}";

    private long WriteAlarmEvent(IoAction action)
    {
        if (action.ChannelId <= 0)
        {
            // Modbus 接點沒綁攝影機時沒有頻道可綁（alarm_events.channel_id 有 FK）；
            // 其他動作照常執行。
            return 0;
        }

        var eventType = string.IsNullOrWhiteSpace(action.EventType) ? "io_trigger" : action.EventType;
        return _events.Insert(
            (int)action.ChannelId,
            eventType,
            _clock.GetUtcNow().UtcDateTime,
            null,
            BuildDetail(action));
    }

    private async Task WriteRouteAlarmAsync(IoAction action)
    {
        if (action.ChannelId <= 0)
        {
            return;
        }

        var eventType = string.IsNullOrWhiteSpace(action.EventType) ? "io_trigger" : action.EventType;
        var now = _clock.GetUtcNow().UtcDateTime;
        var detail = BuildDetail(action);
        var id = _events.Insert((int)action.ChannelId, eventType, now, null, detail);

        if (_routeAlarm is not null)
        {
            var record = new AlarmEventRecord
            {
                Id = id,
                ChannelId = (int)action.ChannelId,
                EventType = eventType,
                StartUtc = now,
                Detail = detail,
            };
            await _routeAlarm(record).ConfigureAwait(false);
        }
    }

    private async Task ExecuteToggleDoAsync(IoAction action, CancellationToken cancellationToken)
    {
        if (action.OutputPortId is not { } outputId)
        {
            _log?.Invoke($"規則 {action.RuleId} 的 ToggleDo 動作沒有輸出埠。");
            return;
        }

        var writer = _writer();

        // 脈衝秒數（§147）：規則明確設定的 OutputSeconds 優先；規則沒設（0）而這個 DO 埠
        // 綁了門禁（access-door:{id}）→ 用該門的開門時間。只有「要打開」的動作才會套門的
        // 開門時間（OutputOn=false 的動作照舊只是寫入 false，不能反過來把門打開）。
        var seconds = action.OutputSeconds > 0
            ? action.OutputSeconds
            : action.OutputOn ? AccessDoorPulseResolver.Resolve(0, _pulseSecondsFor?.Invoke(outputId)) : 0;

        if (seconds > 0)
        {
            // 警報連動的「輸出秒數」：輸出 N 秒後自動放開（復歸與否不影響引擎的觸發狀態）。
            await writer.WriteAsync(outputId, true, cancellationToken).ConfigureAwait(false);
            _scheduleOutputReset?.Invoke(outputId, seconds);
        }
        else
        {
            await writer.WriteAsync(outputId, action.OutputOn, cancellationToken).ConfigureAwait(false);
        }
    }

    private void EnqueueNotification(IoAction action)
    {
        if (_notifications is null)
        {
            _log?.Invoke($"規則 {action.RuleId} 的通知動作未設定通知服務。");
            return;
        }

        var channelId = action.LinkChannelId is > 0
            ? action.LinkChannelId.Value
            : (int)action.ChannelId;
        _notifications.Enqueue(new AlarmEventRecord
        {
            ChannelId = channelId,
            EventType = string.IsNullOrWhiteSpace(action.EventType) ? "io_notify" : action.EventType,
            StartUtc = _clock.GetUtcNow().UtcDateTime,
            Detail = action.Param,
        });
    }

    private void ExecuteAcknowledgeAlarms(IoAction action)
    {
        if (_acknowledgeAlarms is null)
        {
            _log?.Invoke($"規則 {action.RuleId} 的確認警報動作未設定處理器。");
            return;
        }

        var cleared = _acknowledgeAlarms();
        _log?.Invoke($"規則 {action.RuleId} 確認警報：清除 {cleared} 筆鎖存或未確認事件。");
    }

    private async Task ExecuteSopAsync(
        IoAction action,
        CancellationToken cancellationToken,
        int depth,
        HashSet<long>? activeSopGroups)
    {
        if (action.SopGroupId is not { } groupId || groupId <= 0)
        {
            _log?.Invoke($"規則 {action.RuleId} 的 SOP 動作沒有指定群組。");
            return;
        }

        if (_sops is null)
        {
            _log?.Invoke($"規則 {action.RuleId} 的 SOP 動作未設定群組存取。");
            return;
        }

        if (depth >= MaxSopDepth)
        {
            _log?.Invoke($"SOP 群組 {groupId} 展開超過深度上限 {MaxSopDepth}，已停止。");
            return;
        }

        var active = activeSopGroups ?? [];
        if (!active.Add(groupId))
        {
            _log?.Invoke($"SOP 群組 {groupId} 形成循環引用，已略過。");
            return;
        }

        try
        {
            var group = _sops.Get(groupId);
            if (group is null)
            {
                _log?.Invoke($"SOP 群組 {groupId} 不存在。");
                return;
            }

            foreach (var step in (group.Steps ?? []).OrderBy(s => s.Seq))
            {
                await ExecuteOneAsync(ToStepAction(action, step), cancellationToken, depth + 1, active)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            active.Remove(groupId);
        }
    }

    private IoAction ToStepAction(IoAction parent, IoRuleActionRecord step)
    {
        var outputOn = false;
        if (step.ActionKind == IoActionKind.ToggleDo && step.OutputPortId is { } outputId)
        {
            outputOn = ToggleStepOutput(outputId);
        }

        return new IoAction(
            step.ActionKind,
            parent.RuleId,
            parent.ChannelId,
            parent.InputPortId,
            step.OutputPortId,
            step.EventType,
            step.TargetChannelId,
            step.LinkFullscreen,
            step.LinkSnapshot,
            step.SoundPath,
            step.LinkMap,
            step.ResetSeconds,
            step.OutputSeconds,
            step.DelayMs,
            step.Param,
            step.SopGroupId,
            step.Seq,
            outputOn);
    }

    private bool ToggleStepOutput(long outputPortId)
    {
        if (_toggleOutputState is not null)
        {
            return _toggleOutputState(outputPortId);
        }

        lock (_fallbackGate)
        {
            var next = !(_fallbackOutputState.TryGetValue(outputPortId, out var on) && on);
            _fallbackOutputState[outputPortId] = next;
            return next;
        }
    }
}
