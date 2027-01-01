namespace HeliVMS.Shared;

/// <summary>刷卡觸發器規則（§440；對應 <c>access_io_triggers</c> 的一列，純資料）。</summary>
public sealed record AccessIoTriggerRule(
    long Id,
    string Name,
    long? DoorId,
    string EventType,
    string Direction,
    string CardMatch,
    string Action,
    int? IoPortId,
    int? IoChannelId,
    int PulseSeconds,
    int DelayMs,
    int CooldownSec,
    bool Enabled);

/// <summary>餵給觸發器比對的門禁事件（§440；<paramref name="Depth"/> 是因果鏈深度，用於防迴圈）。</summary>
public sealed record AccessIoDoorEvent(
    long DoorId,
    string EventType,
    string Direction,
    string CardId,
    DateTime OccurredUtc,
    int Depth = 0);

/// <summary>命中後排入延遲佇列的 DO 動作（§440）。</summary>
public sealed record AccessIoScheduledAction(
    long TriggerId,
    string Name,
    string Action,
    int? IoPortId,
    int? IoChannelId,
    int PulseSeconds,
    DateTime DueUtc,
    int Depth);

/// <summary>比對被略過的原因（§440；測試與診斷用）。</summary>
public enum AccessIoTriggerSkip
{
    /// <summary>沒有被略過。</summary>
    None,

    /// <summary>規則停用。</summary>
    Disabled,

    /// <summary>不是這扇門的規則（也不是全域規則）。</summary>
    DoorMismatch,

    /// <summary>事件種類不符。</summary>
    EventTypeMismatch,

    /// <summary>進出方向不符。</summary>
    DirectionMismatch,

    /// <summary>卡號前綴不符。</summary>
    CardMismatch,

    /// <summary>因果鏈深度已達上限（防迴圈）。</summary>
    DepthExceeded,

    /// <summary>同一條規則仍在冷卻時間內。</summary>
    CoolingDown,

    /// <summary>同一個事件指紋在去重窗內重複出現。</summary>
    Duplicate,

    /// <summary>每分鐘動作數已達上限（防迴圈）。</summary>
    RateLimited,
}

/// <summary>
/// 門禁事件 → DO 動作的比對與排程（§440，設計見 docs/ACCESS-IO-MAP.md §4.1／§4.4）。
/// 純邏輯：不碰資料庫、不寫 IO，只回答「這個事件該排哪些動作、什麼時候到期」。
/// </summary>
/// <remarks>
/// 防迴圈四道：來源分離（只吃門禁事件）、因果鏈深度上限（<see cref="MaxDepth"/>）、
/// 單條規則冷卻（<see cref="AccessIoTriggerRule.CooldownSec"/>）、每分鐘動作上限
/// （<see cref="MaxPerMinute"/>）；再加上同事件指紋去重（<see cref="DedupeWindow"/>）。
/// </remarks>
public sealed class AccessIoTriggerMatcher
{
    /// <summary>因果鏈深度上限（設計 §3.5 的 <c>access.trigger.max_depth</c> 預設值）。</summary>
    public const int DefaultMaxDepth = 4;

    /// <summary>每分鐘動作上限（設計 §3.5 的 <c>access.trigger.max_per_minute</c> 預設值）。</summary>
    public const int DefaultMaxPerMinute = 60;

    /// <summary>同事件指紋的去重窗（同一事件被重送時不再重複排程）。</summary>
    public static readonly TimeSpan DedupeWindow = TimeSpan.FromSeconds(1);

    private readonly Dictionary<long, DateTime> _lastFiredUtc = new();
    private readonly Dictionary<string, DateTime> _lastSeenFingerprint = new();
    private readonly List<DateTime> _fireTimesUtc = new();
    private readonly List<AccessIoScheduledAction> _pending = new();

    public AccessIoTriggerMatcher(int maxDepth = DefaultMaxDepth, int maxPerMinute = DefaultMaxPerMinute)
    {
        if (maxDepth < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth), maxDepth, "maxDepth 不可小於 0");
        }

        if (maxPerMinute < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPerMinute), maxPerMinute, "maxPerMinute 必須大於 0");
        }

        MaxDepth = maxDepth;
        MaxPerMinute = maxPerMinute;
    }

    public int MaxDepth { get; }

    public int MaxPerMinute { get; }

    /// <summary>尚未到期的延遲動作（依到期時間、再依加入順序）。</summary>
    public IReadOnlyList<AccessIoScheduledAction> Pending => _pending;

    /// <summary>
    /// 比對一個門禁事件：回傳這次排入佇列的動作（含 <c>delay_ms</c> 換算的到期時間），
    /// 同時把沒命中的規則原因放進 <paramref name="skips"/>（可為 null）。
    /// </summary>
    public IReadOnlyList<AccessIoScheduledAction> Evaluate(
        AccessIoDoorEvent doorEvent,
        IReadOnlyList<AccessIoTriggerRule> rules,
        DateTime nowUtc,
        IDictionary<long, AccessIoTriggerSkip>? skips = null)
    {
        ArgumentNullException.ThrowIfNull(doorEvent);
        ArgumentNullException.ThrowIfNull(rules);

        var scheduled = new List<AccessIoScheduledAction>();
        foreach (var rule in rules.OrderBy(static r => r.Id))
        {
            var skip = Check(rule, doorEvent, nowUtc);
            if (skip != AccessIoTriggerSkip.None)
            {
                skips?.TryAdd(rule.Id, skip);
                continue;
            }

            var due = nowUtc.AddMilliseconds(Math.Max(0, rule.DelayMs));
            var action = new AccessIoScheduledAction(
                rule.Id,
                rule.Name,
                rule.Action,
                rule.IoPortId,
                rule.IoChannelId,
                Math.Max(0, rule.PulseSeconds),
                due,
                doorEvent.Depth + 1);
            _pending.Add(action);
            scheduled.Add(action);
            _lastFiredUtc[rule.Id] = nowUtc;
            _lastSeenFingerprint[Fingerprint(rule.Id, doorEvent)] = nowUtc;
            _fireTimesUtc.Add(nowUtc);
        }

        return scheduled;
    }

    /// <summary>取出所有已到期（<c>DueUtc &lt;= nowUtc</c>）的動作，並從佇列移除。</summary>
    public IReadOnlyList<AccessIoScheduledAction> DrainDue(DateTime nowUtc)
    {
        if (_pending.Count == 0)
        {
            return Array.Empty<AccessIoScheduledAction>();
        }

        var due = _pending
            .Where(a => a.DueUtc <= nowUtc)
            .OrderBy(static a => a.DueUtc)
            .ToList();
        foreach (var action in due)
        {
            _pending.Remove(action);
        }

        return due;
    }

    /// <summary>清空冷卻、去重與延遲佇列（規則全改或設定重載時呼叫）。</summary>
    public void Reset()
    {
        _lastFiredUtc.Clear();
        _lastSeenFingerprint.Clear();
        _fireTimesUtc.Clear();
        _pending.Clear();
    }

    private AccessIoTriggerSkip Check(AccessIoTriggerRule rule, AccessIoDoorEvent evt, DateTime nowUtc)
    {
        if (!rule.Enabled)
        {
            return AccessIoTriggerSkip.Disabled;
        }

        if (rule.DoorId is long door && door != evt.DoorId)
        {
            return AccessIoTriggerSkip.DoorMismatch;
        }

        if (!string.Equals(rule.EventType, evt.EventType ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            return AccessIoTriggerSkip.EventTypeMismatch;
        }

        if (!string.IsNullOrEmpty(rule.Direction)
            && !string.Equals(rule.Direction, evt.Direction, StringComparison.OrdinalIgnoreCase))
        {
            return AccessIoTriggerSkip.DirectionMismatch;
        }

        if (!string.IsNullOrEmpty(rule.CardMatch)
            && !(evt.CardId ?? string.Empty).StartsWith(rule.CardMatch, StringComparison.OrdinalIgnoreCase))
        {
            return AccessIoTriggerSkip.CardMismatch;
        }

        if (evt.Depth >= MaxDepth)
        {
            return AccessIoTriggerSkip.DepthExceeded;
        }

        if (rule.CooldownSec > 0
            && _lastFiredUtc.TryGetValue(rule.Id, out var last)
            && nowUtc - last < TimeSpan.FromSeconds(rule.CooldownSec))
        {
            return AccessIoTriggerSkip.CoolingDown;
        }

        var key = Fingerprint(rule.Id, evt);
        if (_lastSeenFingerprint.TryGetValue(key, out var seen) && nowUtc - seen < DedupeWindow)
        {
            return AccessIoTriggerSkip.Duplicate;
        }

        PruneRateWindow(nowUtc);
        if (_fireTimesUtc.Count >= MaxPerMinute)
        {
            return AccessIoTriggerSkip.RateLimited;
        }

        return AccessIoTriggerSkip.None;
    }

    private void PruneRateWindow(DateTime nowUtc)
    {
        var cutoff = nowUtc.AddMinutes(-1);
        _fireTimesUtc.RemoveAll(t => t <= cutoff);
    }

    private static string Fingerprint(long triggerId, AccessIoDoorEvent evt) =>
        $"{triggerId}|{evt.DoorId}|{evt.EventType}|{evt.Direction}|{evt.CardId}";
}
