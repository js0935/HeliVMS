using System.Text.Json;
using System.Text.Json.Serialization;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>自動復歸設定（對齊 QCV8001 ResetTime 的 value／unit 兩欄）。</summary>
/// <param name="Value">數值（QCV8001 bits1–13，0–8191；有效值 1–8191）。</param>
/// <param name="Unit">單位（QCV8001 bits14–15）：0＝秒、1＝分、2＝時、3＝日。</param>
public sealed record RuleResetSetting(
    [property: JsonPropertyName("value")] int Value,
    [property: JsonPropertyName("unit")] int Unit);

/// <summary>
/// QCV8001 ResetTime（<c>+0x1270</c> ushort <c>__INTERVAL_SET2</c>）的編碼與換算（純函式）。
/// </summary>
/// <remarks>
/// bit0 啟用、bits1–13 數值（0x1FFF）、bits14–15 單位；換算與 <c>QC_Setting!GetIntervalSec</c>
/// 一致：單位 0＝×1 秒、1＝×60、2＝×3600、3＝×86400。UI 與 JSON 只存 value／unit，
/// 執行期才換成秒數，編輯時不會被單位換算吃掉原本的選擇。
/// </remarks>
public static class RuleResetTime
{
    public const int MaxValue = 0x1FFF;

    public const int UnitSeconds = 0;

    public const int UnitMinutes = 1;

    public const int UnitHours = 2;

    public const int UnitDays = 3;

    public const int UnitCount = 4;

    /// <summary>把 value／unit 編成 QCV8001 的 ushort（disabled 時只寫 value／unit、bit0 為 0）。</summary>
    public static ushort Encode(bool enabled, int value, int unit)
    {
        if (!IsValid(value, unit))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "ResetTime value/unit out of range");
        }

        return (ushort)((enabled ? 1 : 0) | (value << 1) | ((unit & 3) << 14));
    }

    /// <summary>解出 QCV8001 的 ushort：啟用、數值、單位。</summary>
    public static (bool Enabled, int Value, int Unit) Decode(ushort raw) =>
        ((raw & 1) != 0, (raw >> 1) & MaxValue, (raw >> 14) & 3);

    /// <summary>單位換算成秒（與 <c>GetIntervalSec</c> 相同的乘數）。</summary>
    public static int ToSeconds(int value, int unit) => unit switch
    {
        UnitMinutes => value * 60,
        UnitHours => value * 3600,
        UnitDays => value * 86400,
        _ => value,
    };

    /// <summary>數值 1–8191、單位 0–3 才合法（0 或超出 13 bits 不寫進規則）。</summary>
    public static bool IsValid(int value, int unit) =>
        value is >= 1 and <= MaxValue && unit is >= 0 and < UnitCount;

    /// <summary>摘要用的短單位（s／m／h／d）；非法單位回空字串。</summary>
    public static string UnitSuffix(int unit) => unit switch
    {
        UnitSeconds => "s",
        UnitMinutes => "m",
        UnitHours => "h",
        UnitDays => "d",
        _ => string.Empty,
    };
}

/// <summary>規則觸發後行為（M62；actions_json，可選，缺省即不變更）。</summary>
public sealed record RuleActions(
    string? Severity = null,
    string? Tag = null,
    bool? Notify = null,
    string? Comment = null,
    [property: JsonPropertyName("reset")] RuleResetSetting? Reset = null,
    [property: JsonPropertyName("doPortId")] long? DoPortId = null,
    [property: JsonPropertyName("doSeconds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int DoSeconds = 0,
    [property: JsonPropertyName("snapshot")] bool? Snapshot = null,
    [property: JsonPropertyName("doMode")] string? DoMode = null,
    [property: JsonPropertyName("sop")] long? SopGroupId = null,
    [property: JsonPropertyName("notifyTo")] string? NotifyTo = null)
{
    public const string DoModePulse = "pulse";

    public const string DoModeFollow = "follow";

    /// <summary>跟隨模式：事件開始 ON、事件結束 OFF（脈衝模式為預設，N 秒後自動 OFF）。</summary>
    public bool IsDoFollow => string.Equals(DoMode, DoModeFollow, StringComparison.OrdinalIgnoreCase);

    public string ToJson() => JsonSerializer.Serialize(this, RuleJson.Options);

    internal static RuleActions FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new RuleActions();
        }

        try
        {
            return JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options) ?? new RuleActions();
        }
        catch (JsonException)
        {
            return new RuleActions();
        }
    }
}

/// <summary>單一事件比對（葉節點：eventType／channelId）。</summary>
public sealed class RuleEventPredicate
{
    [JsonPropertyName("eventType")]
    public string? EventType { get; set; }

    [JsonPropertyName("channelId")]
    public int? ChannelId { get; set; }
}

/// <summary>「先前窗內」：於最近 seconds 秒內發生過符合 match 之事件（不含目前事件本身）。</summary>
public sealed class RuleWindowPredicate
{
    [JsonPropertyName("seconds")]
    public int Seconds { get; set; }

    [JsonPropertyName("match")]
    public RuleEventPredicate? Match { get; set; }
}

/// <summary>「計數窗」：最近 seconds 秒內（含目前事件）符合 match 之事件數 ≥ atLeast。</summary>
public sealed class RuleCountPredicate
{
    [JsonPropertyName("atLeast")]
    public int AtLeast { get; set; }

    [JsonPropertyName("seconds")]
    public int Seconds { get; set; }

    [JsonPropertyName("match")]
    public RuleEventPredicate? Match { get; set; }
}

/// <summary>時段（本機時區當地時間之 HHMM，跨午夜會包夜）：[start, end)。</summary>
public sealed class RuleTimeBetweenPredicate
{
    [JsonPropertyName("start")]
    public int StartHhmm { get; set; }

    [JsonPropertyName("end")]
    public int EndHhmm { get; set; }
}

/// <summary>
/// 每週排程（對齊 QCV8001 警報規則的 7x24 時段表，+0x108）：7 個 24-bit 遮罩，
/// 索引 0＝週日 … 6＝週六，bit h＝該日 h 時（本機時間）。
/// </summary>
public sealed class RuleWeekSchedulePredicate
{
    public const int DayCount = 7;

    public const int HoursPerDay = 24;

    public const int FullDayMask = (1 << HoursPerDay) - 1;

    [JsonPropertyName("hours")]
    public int[]? Hours { get; set; }
}

/// <summary>規則條件樹（M62，§5.10）：葉 match、組合 all／any／not、窗 within／count、時段 timeBetween。</summary>
public sealed class RuleExpressionNode
{
    [JsonPropertyName("match")]
    public RuleEventPredicate? Match { get; set; }

    [JsonPropertyName("all")]
    public List<RuleExpressionNode>? All { get; set; }

    [JsonPropertyName("any")]
    public List<RuleExpressionNode>? Any { get; set; }

    [JsonPropertyName("not")]
    public RuleExpressionNode? Not { get; set; }

    [JsonPropertyName("within")]
    public RuleWindowPredicate? Within { get; set; }

    [JsonPropertyName("count")]
    public RuleCountPredicate? Count { get; set; }

    [JsonPropertyName("timeBetween")]
    public RuleTimeBetweenPredicate? TimeBetween { get; set; }

    [JsonPropertyName("weekSchedule")]
    public RuleWeekSchedulePredicate? WeekSchedule { get; set; }

    public static RuleExpressionNode? Parse(string json)
        => string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<RuleExpressionNode>(json, RuleJson.Options);

    public string ToJson() => JsonSerializer.Serialize(this, RuleJson.Options);
}

/// <summary>規則命中結果（M62）。</summary>
public sealed record RuleMatch(int RuleId, string Name, RuleActions Actions);

/// <summary>
/// 規則的警報鎖存狀態（active／到期）：對應 QCV8001 的 active 旗標與 ResetTime。
/// </summary>
public readonly record struct RuleAlarmState(DateTime LastTriggerUtc, DateTime ResetAtUtc)
{
    /// <summary>在 <paramref name="nowUtc"/> 這一刻是否仍鎖存（尚未到期）。</summary>
    public bool IsActiveAt(DateTime nowUtc) => nowUtc < ResetAtUtc;
}

internal static class RuleJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>
/// 複合事件規則求值器（M62，§5.10）：自啟用規則（ai_rules 設定層）建構，逐事件 <see cref="Feed"/>，
/// 以滑動窗（<c>_buffer</c>）支援 within／count 窗條件。純邏輯、離線可測。
/// </summary>
public sealed class RuleEvaluator
{
    private readonly List<(AiRuleRecord Rule, RuleExpressionNode Expr)> _rules = new();
    private readonly List<AlarmEventRecord> _buffer = new();
    private readonly Dictionary<(int RuleId, int ChannelId), RuleAlarmState> _alarms = new();
    private readonly object _gate = new();
    private readonly TimeSpan _bufferSpan;

    public RuleEvaluator(IEnumerable<AiRuleRecord> enabledRules, TimeSpan? bufferSpan = null)
    {
        _bufferSpan = bufferSpan ?? TimeSpan.FromHours(2);
        if (enabledRules is null)
        {
            return;
        }

        foreach (var rule in enabledRules)
        {
            if (!rule.Enabled)
            {
                continue;
            }

            try
            {
                var expr = RuleExpressionNode.Parse(rule.ExpressionJson);
                if (expr is not null)
                {
                    _rules.Add((rule, expr));
                }
            }
            catch (JsonException)
            {
                // 規則 JSON 損壞則略過該規則，不影響其他規則
            }
        }
    }

    /// <summary>目前緩衝事件數（供測試／診斷）。</summary>
    public int BufferCount
    {
        get
        {
            lock (_gate)
            {
                return _buffer.Count;
            }
        }
    }

    /// <summary>目前鎖存中的規則數（供測試／診斷）。</summary>
    public int ActiveAlarmCount
    {
        get
        {
            lock (_gate)
            {
                return _alarms.Count;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _buffer.Clear();
            _alarms.Clear();
        }
    }

    /// <summary>清掉所有已到期的鎖存狀態（事件時刻或牆鐘皆可傳入）。</summary>
    public void AutoReset(DateTime nowUtc)
    {
        lock (_gate)
        {
            if (_alarms.Count == 0)
            {
                return;
            }

            var expired = _alarms
                .Where(pair => nowUtc >= pair.Value.ResetAtUtc)
                .Select(pair => pair.Key)
                .ToList();
            foreach (var key in expired)
            {
                _alarms.Remove(key);
            }
        }
    }

    /// <summary>手動確認（對應 QCV8001 的 Reset 按鈕）：提前解除該規則在該頻道的鎖存。</summary>
    public bool Acknowledge(int ruleId, int channelId)
    {
        lock (_gate)
        {
            return _alarms.Remove((ruleId, channelId));
        }
    }

    /// <summary>手動確認整條規則（所有頻道）；回傳清除的鎖存筆數。</summary>
    public int AcknowledgeRule(int ruleId)
    {
        lock (_gate)
        {
            var keys = _alarms.Keys.Where(key => key.RuleId == ruleId).ToList();
            foreach (var key in keys)
            {
                _alarms.Remove(key);
            }

            return keys.Count;
        }
    }

    /// <summary>手動確認全部規則；回傳清除的鎖存筆數。</summary>
    public int AcknowledgeAll()
    {
        lock (_gate)
        {
            var count = _alarms.Count;
            _alarms.Clear();
            return count;
        }
    }

    /// <summary>目前鎖存中的規則彙總（規則 Id → 鎖存中的頻道數）；到期狀態不算。</summary>
    public IReadOnlyDictionary<int, int> ActiveCountsByRule(DateTime nowUtc)
    {
        lock (_gate)
        {
            var counts = new Dictionary<int, int>();
            foreach (var pair in _alarms)
            {
                if (!pair.Value.IsActiveAt(nowUtc))
                {
                    continue;
                }

                counts[pair.Key.RuleId] = counts.GetValueOrDefault(pair.Key.RuleId) + 1;
            }

            return counts;
        }
    }

    /// <summary>查詢某條規則在該頻道此刻是否鎖存中。</summary>
    public bool IsLatched(int ruleId, int channelId, DateTime nowUtc)
    {
        lock (_gate)
        {
            return _alarms.TryGetValue((ruleId, channelId), out var state) && state.IsActiveAt(nowUtc);
        }
    }

    /// <summary>
    /// 跟隨模式查詢：回傳此刻在 (<paramref name="channelId"/>, <paramref name="eventType"/>) 應跟隨的 DO 埠。
    /// </summary>
    /// <remarks>
    /// 只認靜態條件（事件比對／時段／週排程）；<c>within</c>／<c>count</c> 這類要看事件窗的條件
    /// 在跟隨模式下不成立——跟隨的意義是「事件持續期間保持 ON」，而事件開始那一刻還沒有計數窗
    /// 可以算，硬算會讓「3 次才觸發」的規則在第一次走動就把繼電器吸住。
    /// </remarks>
    public IReadOnlyList<long> FollowDoPorts(int channelId, string eventType, DateTime nowUtc)
    {
        if (channelId <= 0 || string.IsNullOrWhiteSpace(eventType))
        {
            return [];
        }

        var evt = new AlarmEventRecord
        {
            ChannelId = channelId,
            EventType = eventType,
            StartUtc = nowUtc,
        };

        lock (_gate)
        {
            var ports = new List<long>();
            foreach (var (rule, expr) in _rules)
            {
                var actions = RuleActions.FromJson(rule.ActionsJson);
                if (!actions.IsDoFollow || actions.DoPortId is not > 0)
                {
                    continue;
                }

                if (Matches(expr, evt, windows: false) && !ports.Contains(actions.DoPortId.Value))
                {
                    ports.Add(actions.DoPortId.Value);
                }
            }

            return ports;
        }
    }

    public IReadOnlyList<RuleMatch> Feed(AlarmEventRecord evt)
    {
        lock (_gate)
        {
            return FeedLocked(evt);
        }
    }

    private IReadOnlyList<RuleMatch> FeedLocked(AlarmEventRecord evt)
    {
        Prune(evt.StartUtc);
        AutoReset(evt.StartUtc);
        var matches = new List<RuleMatch>();
        foreach (var (rule, expr) in _rules)
        {
            if (!Matches(expr, evt))
            {
                continue;
            }

            var actions = RuleActions.FromJson(rule.ActionsJson);
            if (actions.Reset is { } reset && RuleResetTime.IsValid(reset.Value, reset.Unit))
            {
                var key = (rule.Id, evt.ChannelId);
                var resetAt = evt.StartUtc.AddSeconds(
                    RuleResetTime.ToSeconds(reset.Value, reset.Unit));
                if (_alarms.TryGetValue(key, out var state) && state.IsActiveAt(evt.StartUtc))
                {
                    // 鎖存期間重複命中：不重複發出，但把最後觸發與到期往後延
                    //（事件持續期間維持 active，最後一次事件後才開始倒數）。
                    _alarms[key] = new RuleAlarmState(evt.StartUtc, resetAt);
                    continue;
                }

                _alarms[key] = new RuleAlarmState(evt.StartUtc, resetAt);
            }

            matches.Add(new RuleMatch(rule.Id, rule.Name, actions));
        }

        _buffer.Add(evt);
        return matches;
    }

    private void Prune(DateTime now)
    {
        var cutoff = now - _bufferSpan;
        _buffer.RemoveAll(e => e.StartUtc < cutoff);
    }

    private bool Matches(RuleExpressionNode node, AlarmEventRecord evt, bool windows = true)
    {
        if (node.Match is { } m)
        {
            return MatchEvent(m, evt);
        }

        if (node.All is { Count: > 0 } all)
        {
            return all.All(x => Matches(x, evt, windows));
        }

        if (node.Any is { Count: > 0 } any)
        {
            return any.Any(x => Matches(x, evt, windows));
        }

        if (node.Not is { } not)
        {
            return !Matches(not, evt, windows);
        }

        if (node.Within is { } w)
        {
            return windows && WindowHit(w, evt);
        }

        if (node.Count is { } c)
        {
            return windows && CountHit(c, evt);
        }

        if (node.TimeBetween is { } tb)
        {
            return TimeBetweenHit(tb, evt);
        }

        if (node.WeekSchedule is { } ws)
        {
            return WeekScheduleHit(ws, evt);
        }

        return false;
    }

    private static bool MatchEvent(RuleEventPredicate p, AlarmEventRecord evt)
    {
        if (p.EventType is { } et
            && !string.Equals(et, evt.EventType, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (p.ChannelId is { } c && c != evt.ChannelId)
        {
            return false;
        }

        return true;
    }

    private bool WindowHit(RuleWindowPredicate w, AlarmEventRecord evt)
    {
        if (w.Match is null)
        {
            return false;
        }

        var cutoff = evt.StartUtc - TimeSpan.FromSeconds(Math.Max(0, w.Seconds));
        return _buffer.Any(e => !ReferenceEquals(e, evt) && e.StartUtc >= cutoff && MatchEvent(w.Match, e));
    }

    private bool CountHit(RuleCountPredicate c, AlarmEventRecord evt)
    {
        if (c.Match is null)
        {
            return false;
        }

        var cutoff = evt.StartUtc - TimeSpan.FromSeconds(Math.Max(0, c.Seconds));
        var count = _buffer
            .Where(e => e.StartUtc >= cutoff && MatchEvent(c.Match, e))
            .Concat(new[] { evt }.Where(e => MatchEvent(c.Match, e)))
            .Count();
        return count >= Math.Max(1, c.AtLeast);
    }

    private static bool TimeBetweenHit(RuleTimeBetweenPredicate tb, AlarmEventRecord evt)
    {
        var local = LocalTime(evt);
        var hhmm = (local.Hour * 100) + local.Minute;
        var start = tb.StartHhmm;
        var end = tb.EndHhmm;
        if (start == end)
        {
            return true;
        }

        return start < end
            ? hhmm >= start && hhmm < end
            : hhmm >= start || hhmm < end;
    }

    private static bool WeekScheduleHit(RuleWeekSchedulePredicate ws, AlarmEventRecord evt)
    {
        if (ws.Hours is not { Length: RuleWeekSchedulePredicate.DayCount } hours)
        {
            return false;
        }

        foreach (var value in hours)
        {
            if (value < 0 || value > RuleWeekSchedulePredicate.FullDayMask)
            {
                return false;
            }
        }

        var local = LocalTime(evt);
        var mask = hours[(int)local.DayOfWeek];
        return (mask & (1 << local.Hour)) != 0;
    }

    private static DateTime LocalTime(AlarmEventRecord evt) =>
        evt.StartUtc.Kind == DateTimeKind.Unspecified
            ? evt.StartUtc
            : evt.StartUtc.ToLocalTime();
}