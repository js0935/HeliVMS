using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// M74 動作鏈的 DO 輸出寫入抽象。引擎只決定「邏輯狀態應為何」，實際打到哪種硬體
/// （攝影機 ONVIF 繼電器、Modbus 模組、GPIO…）由實作決定，讓 Storage 層維持純粹、可測。
/// </summary>
public interface IIoOutputWriter
{
    /// <summary>把輸出埠的邏輯狀態寫到實際硬體；<paramref name="logicalOn"/>＝true 表示閉合／通電。</summary>
    Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default);
}

/// <summary>
/// 感測器動作鏈收尾（M74 落地層；§17 改由 <see cref="IoRuleExecutor"/> 執行有序多動作）：
/// 把 <see cref="IoRuleEngine"/> 接上真實效果。
/// <para>
/// M74 只交付純 BCL 引擎、M75 只交付手動模擬視窗，兩者都沒有把引擎產出的動作落到任何地方——
/// 規則「觸發」後 alarm_events 沒有事件、DO 也沒有真的切換，畫面看起來有反應、系統卻什麼都沒記。
/// 這個宿主補上這一段：DI 變化餵入引擎後，所有產出的動作交給執行器落地
/// （Alarm／RouteAlarm 寫入 <c>alarm_events</c>、ToggleDo 交給 <see cref="IIoOutputWriter"/>、
/// Notify 排入通知佇列、SOP 展開步驟、畫面／裝置動作交給注入的處理器）。
/// </para>
/// </summary>
public sealed class IoRuleHost
{
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;
    private readonly AlarmEventRepository _events;
    private IIoOutputWriter _writer;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();
    private IoRuleEngine _engine;
    private readonly IoRuleExecutor _executor;

    /// <summary>輸出秒數的復歸計時器（每埠一個；新的觸發先取消舊的，避免先開後關互相覆寫）。</summary>
    private readonly Dictionary<long, ITimer> _outputResets = new();

    public IoRuleHost(
        IoPortRepository ports,
        IoRuleRepository rules,
        AlarmEventRepository events,
        IIoOutputWriter? outputWriter = null,
        TimeProvider? clock = null,
        IoSopRepository? sops = null,
        NotificationService? notifications = null,
        Func<AlarmEventRecord, Task>? routeAlarm = null,
        IoRuleHostActionHandler? hostAction = null,
        Action<string>? log = null,
        Func<int>? acknowledgeAlarms = null,
        Func<long, int?>? pulseSecondsFor = null)
    {
        _ports = ports;
        _rules = rules;
        _events = events;
        _writer = outputWriter ?? NullIoOutputWriter.Instance;
        _clock = clock ?? TimeProvider.System;
        _engine = new IoRuleEngine(_ports.List(), _rules.List());
        _executor = new IoRuleExecutor(
            events,
            () => _writer,
            _clock,
            sops,
            notifications,
            scheduleOutputReset: ScheduleOutputReset,
            toggleOutputState: ToggleOutputState,
            routeAlarm: routeAlarm,
            hostAction: hostAction,
            log: log,
            acknowledgeAlarms: acknowledgeAlarms,
            pulseSecondsFor: pulseSecondsFor);
    }

    /// <summary>補上動作整合（給先建立宿主、後注入整合的模擬視窗使用）。</summary>
    public void ConfigureIntegrations(
        IoSopRepository? sops,
        NotificationService? notifications,
        Func<AlarmEventRecord, Task>? routeAlarm,
        IoRuleHostActionHandler? hostAction,
        Action<string>? log,
        Func<int>? acknowledgeAlarms)
        => _executor.Configure(sops, notifications, routeAlarm, hostAction, log, acknowledgeAlarms);

    /// <summary>設定變更後重建引擎（埠／規則重載；引擎狀態歸零，等同重新上電）。</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _engine = new IoRuleEngine(_ports.List(), _rules.List());
        }
    }

    /// <summary>
    /// 換輸出寫入器（兩個宿主的建立順序互為前後時，路由要等對方就緒才能補上）。
    /// </summary>
    public void SetOutputWriter(IIoOutputWriter writer)
    {
        _writer = writer ?? NullIoOutputWriter.Instance;
    }

    /// <summary>目前邏輯輸入狀態；尚未收過該埠任何訊號→null。</summary>
    public bool? GetInputState(long portId)
    {
        lock (_gate)
        {
            return _engine.GetInputState(portId);
        }
    }

    /// <summary>目前邏輯輸出狀態；尚未被任何規則切換過→null。</summary>
    public bool? GetOutputState(long portId)
    {
        lock (_gate)
        {
            return _engine.GetOutputState(portId);
        }
    }

    /// <summary>清空所有引擎狀態（等同重新上電；不停用規則或埠）。</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _engine.Reset();
        }
    }

    /// <summary>
    /// 餵入一個實體 DI 變化並落地其動作，回傳本次觸發的動作（供介面顯示）。
    /// 動作依序交 <see cref="IoRuleExecutor"/> 執行：單一動作失敗只留痕，不中止後續動作。
    /// </summary>
    public async Task<IReadOnlyList<IoAction>> FeedAsync(
        long diPortId,
        bool physicalOn,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        IReadOnlyList<IoAction> actions;
        lock (_gate)
        {
            actions = _engine.OnInput(diPortId, physicalOn, now);
        }

        await _executor.ExecuteAsync(actions, cancellationToken).ConfigureAwait(false);
        return actions;
    }

    /// <summary>
    /// 直接執行一個 SOP 動作群組（事件規則的「執行動作群組」＝事件→IO 橋接）。
    /// </summary>
    /// <remarks>
    /// 走的還是 <see cref="IoRuleExecutor"/> 那一份：群組步驟依 <c>Seq</c> 展開、
    /// 每步延遲、深度上限與循環引用防護、單一動作失敗隔離全部相同。
    /// <paramref name="ruleId"/> 是事件規則 Id（只進日誌與事件 Detail），
    /// <paramref name="channelId"/> 是觸發事件所屬頻道，群組內未指定目標頻道的步驟會用它。
    /// </remarks>
    public async Task ExecuteSopGroupAsync(
        long groupId,
        long ruleId,
        long channelId,
        string? eventType,
        CancellationToken cancellationToken = default)
    {
        if (groupId <= 0)
        {
            return;
        }

        var action = new IoAction(
            IoActionKind.Sop,
            ruleId,
            channelId,
            InputPortId: 0,
            OutputPortId: null,
            EventType: eventType,
            SopGroupId: groupId);

        await _executor.ExecuteAsync([action], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 排定輸出埠 N 秒後自動復歸（同一埠再觸發時先取消前一次，順序才不會亂）。
    /// </summary>
    /// <remarks>
    /// 現場的閘門與警燈多半要「響一下就停」：繼電器閉合之後沒人記得去放開，
    /// 就是現場回報「警報響了停不下來」的那一種。
    /// </remarks>
    private void ScheduleOutputReset(long outputPortId, int seconds)
    {
        lock (_gate)
        {
            if (_outputResets.Remove(outputPortId, out var previous))
            {
                previous.Dispose();
            }

            // 計時器走注入的時鐘（TimeProvider）而不是直接 new Timer：正式路徑兩者等價，
            // 但測試能用手動時鐘把「1 秒後復歸」推進過去，不必真的等——CI 慢機上真的等
            // 會變成「Expected 2 / Actual 1」的假紅（程式其實是對的，只是 Timer 慢到）。
            var timer = _clock.CreateTimer(_ =>
            {
                lock (_gate)
                {
                    _outputResets.Remove(outputPortId);
                }

                _ = _writer.WriteAsync(outputPortId, logicalOn: false);
            }, null, TimeSpan.FromSeconds(seconds), Timeout.InfiniteTimeSpan);
            _outputResets[outputPortId] = timer;
        }
    }

    /// <summary>SOP 步驟的 ToggleDo 與規則的 ToggleDo 共用同一份引擎輸出狀態。</summary>
    private bool ToggleOutputState(long outputPortId)
    {
        lock (_gate)
        {
            return _engine.ToggleOutput(outputPortId);
        }
    }

    /// <summary>未提供輸出寫入器時使用：DO 動作仍計入引擎狀態，但不寫任何硬體。</summary>
    private sealed class NullIoOutputWriter : IIoOutputWriter
    {
        public static readonly NullIoOutputWriter Instance = new();

        public Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
