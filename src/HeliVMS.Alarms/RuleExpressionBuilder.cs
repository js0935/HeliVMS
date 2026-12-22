using System.Globalization;
using System.Text.Json;

namespace HeliVMS.Alarms;

/// <summary>規則的嚴重度（寫進通知的 Detail 前綴，事件中心照文字顯示）。</summary>
public static class RuleSeverity
{
    public const string Info = "info";
    public const string Warning = "warning";
    public const string Critical = "critical";

    /// <summary>全部合法值（規則編輯器的下拉來源）。</summary>
    public static IReadOnlyList<string> All { get; } = [Info, Warning, Critical];
}

/// <summary>多條件規則的組合方式（對齊 QCV8001 的 TriggerAll／TriggerAny）。</summary>
public enum RuleMatchMode
{
    All,
    Any,
}

/// <summary>簡易表單的一條條件（事件類型＋頻道＋可選計數窗）。</summary>
public sealed record RuleConditionForm(
    string EventType,
    int? ChannelId = null,
    int? CountAtLeast = null,
    int? CountSeconds = null);

/// <summary>
/// 「簡易規則表單 → 條件 JSON」的組裝（純函式）。
/// </summary>
/// <remarks>
/// <para>
/// 規則的邏輯條件全部走 <see cref="RuleExpressionNode"/>（JSON DSL）。之前的編輯器要操作員
/// 手寫 JSON——等於只有工程師能建規則。這個組裝器把常見形狀收斂成四個維度：
/// 事件比對（類型＋頻道）、計數窗（N 次／T 秒）、先前窗（T 秒內發生過）、時段（HHMM–HHMM）。
/// </para>
/// <para>
/// 組合順序是確定的（時段 → 主條件），同形狀的規則會產生同一份 JSON，
/// 迴歸才比得出來；單一條件時不包 <c>all</c>，讓 JSON 跟人想的結構一致。
/// 多條件支援全部符合（<c>all</c>）與任一符合（<c>any</c>）；時段在最外層包住整個組合，
/// 任一條件有時段時是 <c>all[timeBetween, any[...]]</c>。
/// </para>
/// </remarks>
public static class RuleExpressionBuilder
{
    /// <summary>組出單一條件 JSON；沒有任何條件時回 null（空的規則不該存）。</summary>
    public static string? Build(
        string eventType,
        int? channelId = null,
        int? countAtLeast = null,
        int? countSeconds = null,
        int? timeStartHhmm = null,
        int? timeEndHhmm = null)
        => BuildGroup(
            [new RuleConditionForm(eventType, channelId, countAtLeast, countSeconds)],
            RuleMatchMode.All,
            timeStartHhmm,
            timeEndHhmm);

    /// <summary>
    /// 組出多條件 JSON（全部／任一，可帶時段與每週排程）；空清單、任一條件缺事件類型或
    /// 週排程遮罩不合法時回 null。
    /// </summary>
    /// <remarks>
    /// 正規形狀是穩定的：單一條件一律收斂成葉節點；多條件全部符合是
    /// <c>all[葉...]</c>；多條件任一符合是 <c>any[葉...]</c>。閘門一律排在主體前面，
    /// 順序固定為 <c>weekSchedule</c> → <c>timeBetween</c>：有時段時是
    /// <c>all[timeBetween, 葉...]</c> 或 <c>all[timeBetween, any[...]]</c>；
    /// 有週排程時是 <c>all[weekSchedule, timeBetween?, 葉...]</c> 或
    /// <c>all[weekSchedule, timeBetween?, any[...]]</c>。沒有週排程時產生的 JSON 與舊版相同。
    /// </remarks>
    public static string? BuildGroup(
        IReadOnlyList<RuleConditionForm>? conditions,
        RuleMatchMode mode = RuleMatchMode.All,
        int? timeStartHhmm = null,
        int? timeEndHhmm = null,
        IReadOnlyList<int>? weekHours = null)
    {
        if (conditions is null || conditions.Count == 0)
        {
            return null;
        }

        int[]? week = null;
        if (weekHours is not null)
        {
            if (!IsValidWeekSchedule(weekHours))
            {
                return null;
            }

            week = weekHours.ToArray();
        }

        var leaves = new List<RuleExpressionNode>(conditions.Count);
        foreach (var condition in conditions)
        {
            if (condition is null || string.IsNullOrWhiteSpace(condition.EventType))
            {
                return null;
            }

            var match = new RuleEventPredicate
            {
                EventType = condition.EventType.Trim(),
                ChannelId = condition.ChannelId,
            };
            if (condition.CountAtLeast is int atLeast && atLeast > 0)
            {
                var seconds = condition.CountSeconds is int countSeconds && countSeconds > 0 ? countSeconds : 60;
                leaves.Add(new RuleExpressionNode
                {
                    Count = new RuleCountPredicate
                    {
                        AtLeast = atLeast,
                        Seconds = seconds,
                        Match = match,
                    },
                });
            }
            else
            {
                leaves.Add(new RuleExpressionNode { Match = match });
            }
        }

        var gates = new List<RuleExpressionNode>(2);
        if (week is not null)
        {
            gates.Add(new RuleExpressionNode
            {
                WeekSchedule = new RuleWeekSchedulePredicate { Hours = week },
            });
        }

        if (timeStartHhmm is int start && timeEndHhmm is int end)
        {
            gates.Add(new RuleExpressionNode
            {
                TimeBetween = new RuleTimeBetweenPredicate { StartHhmm = start, EndHhmm = end },
            });
        }

        RuleExpressionNode expression;
        if (leaves.Count == 1)
        {
            expression = gates.Count == 0
                ? leaves[0]
                : new RuleExpressionNode { All = [.. gates, leaves[0]] };
        }
        else if (mode == RuleMatchMode.Any)
        {
            var any = new RuleExpressionNode { Any = leaves };
            expression = gates.Count == 0
                ? any
                : new RuleExpressionNode { All = [.. gates, any] };
        }
        else
        {
            expression = new RuleExpressionNode { All = [.. gates, .. leaves] };
        }

        return expression.ToJson();
    }

    /// <summary>
    /// 每週排程遮罩是否合法：必須 7 天、每天 0..0xFFFFFF、且至少勾一個小時。
    /// </summary>
    /// <remarks>
    /// 全 0 的遮罩會讓規則永遠不命中；介面要在儲存前擋下，執行期也要 fail-closed，
    /// 不讓操作員以為規則建好了卻一輩子無聲。
    /// </remarks>
    public static bool IsValidWeekSchedule(IReadOnlyList<int>? hours)
    {
        if (hours is null || hours.Count != RuleWeekSchedulePredicate.DayCount)
        {
            return false;
        }

        var any = 0;
        foreach (var mask in hours)
        {
            if (mask < 0 || mask > RuleWeekSchedulePredicate.FullDayMask)
            {
                return false;
            }

            any |= mask;
        }

        return any != 0;
    }

    /// <summary>
    /// 全部模式的多個條件是否可能由同一筆事件成立（避免存出永遠不會觸發的規則）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>all</c> 的每個葉節點都對同一筆事件求值，所以兩個不同事件類型、或兩個互斥頻道的
    /// 直接比對永遠不可能同時為真。界面上要在儲存前就擋下，否則規則存得進去、清單看得到，
    /// 卻一輩子不會命中，而且沒有任何錯誤訊息。
    /// </para>
    /// <para>
    /// 計數窗葉節點（<see cref="RuleConditionForm.CountAtLeast"/> 大於 0）不在此限：它可由
    /// 滑動窗內先前的事件滿足，並不要求目前事件符合自己的事件類型；把它一起當成衝突會
    /// 誤擋「目前是 A 且最近有 N 次 B」這種真正可用的複合規則。
    /// </para>
    /// </remarks>
    public static bool IsSatisfiableOnSingleEvent(
        IReadOnlyList<RuleConditionForm>? conditions,
        RuleMatchMode mode)
    {
        if (conditions is null || conditions.Count == 0)
        {
            return true;
        }

        if (conditions.Any(c => c is null || string.IsNullOrWhiteSpace(c.EventType)))
        {
            return false;
        }

        if (mode != RuleMatchMode.All || conditions.Count <= 1)
        {
            return true;
        }

        var direct = conditions.Where(c => c.CountAtLeast is not > 0).ToList();
        if (direct.Count == 0)
        {
            return true;
        }

        var eventType = direct[0].EventType.Trim();
        if (direct.Skip(1).Any(c => !string.Equals(c.EventType.Trim(), eventType, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var channels = direct
            .Where(c => c.ChannelId is not null)
            .Select(c => c.ChannelId!.Value)
            .Distinct()
            .ToList();
        return channels.Count <= 1;
    }

    /// <summary>組出動作 JSON（severity／tag／notify／comment／reset／do／snapshot／sop；全空時回空字串＝不變更）。</summary>
    /// <remarks>
    /// <para>
    /// <c>notify=false</c> 必須真的寫進 JSON：它代表「操作員明確關閉通知」。
    /// 早期把 false 寫成 null（被 <see cref="RuleJson.Options"/> 的 WhenWritingNull 省略），
    /// 執行期讀不到就套預設值（要通知）——取消勾選被靜默忽略，通知照發，日誌乾淨無聲。
    /// </para>
    /// <para>
    /// <c>reset</c> 只在 value／unit 合法（1–8191、單位 0–3）時寫入；不合法視為未啟用，
    /// 不讓壞設定讓規則從此鎖死或永不復歸。
    /// </para>
    /// </remarks>
    public static string BuildActions(
        string? severity,
        string? tag,
        bool notify,
        string? comment = null,
        RuleResetSetting? reset = null,
        long? doPortId = null,
        int doSeconds = 0,
        bool snapshot = false,
        bool doFollow = false,
        long? sopGroupId = null)
    {
        var normalizedReset = reset is not null && RuleResetTime.IsValid(reset.Value, reset.Unit)
            ? reset
            : null;
        var follow = doFollow && doPortId is > 0;
        var normalizedDoPort = doPortId is > 0 && (follow || doSeconds is > 0 and <= 3600)
            ? doPortId
            : null;
        var normalizedDoSeconds = normalizedDoPort is null || follow ? 0 : doSeconds;
        var actions = new RuleActions(
            Severity: NormalizeSeverity(severity),
            Tag: string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(),
            Notify: notify ? true : false,
            Comment: string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
            Reset: normalizedReset,
            DoPortId: normalizedDoPort,
            DoSeconds: normalizedDoSeconds,
            Snapshot: snapshot ? true : null,
            DoMode: normalizedDoPort is not null && follow ? RuleActions.DoModeFollow : null,
            SopGroupId: sopGroupId is > 0 ? sopGroupId : null);

        // 全預設 → 空字串：ActionsJson 為空代表「不變更」，讀回來就是預設值。
        return actions.Severity is null && actions.Tag is null && actions.Notify is not false
            && actions.Comment is null && actions.Reset is null && actions.DoPortId is null
            && actions.Snapshot is not true && actions.SopGroupId is null
            ? string.Empty
            : actions.ToJson();
    }

    /// <summary>
    /// 在既有的動作 JSON 上掛（或換掉）SOP 動作群組（§21）；<paramref name="sopGroupId"/> 非正數＝原樣回傳。
    /// </summary>
    /// <remarks>
    /// 簡易表單先以 <see cref="BuildActions"/> 組出既有欄位，再補這一格——既有呼叫端與契約
    /// 不必為了多一個欄位改簽章。壞 JSON 原樣退回（不把操作員寫的內容吃掉）。
    /// </remarks>
    public static string WithSopGroup(string? actionsJson, long? sopGroupId)
    {
        if (sopGroupId is not > 0)
        {
            return actionsJson ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(actionsJson))
        {
            return new RuleActions(SopGroupId: sopGroupId).ToJson();
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(actionsJson, RuleJson.Options);
            return actions is null
                ? new RuleActions(SopGroupId: sopGroupId).ToJson()
                : (actions with { SopGroupId = sopGroupId }).ToJson();
        }
        catch (JsonException)
        {
            return actionsJson;
        }
    }

    /// <summary>
    /// 在既有的動作 JSON 上掛（或換掉）通知收件者覆寫（§43）；<paramref name="notifyTo"/>
    /// 空白＝原樣回傳（沿用全域 <c>notify.smtp.to</c>）。
    /// </summary>
    /// <remarks>
    /// 與 <see cref="WithSopGroup"/> 同一個做法：簡易表單先以 <see cref="BuildActions"/> 組出
    /// 既有欄位再補這一格，既有呼叫端不必改簽章；壞 JSON 原樣退回。
    /// </remarks>
    public static string WithNotifyTo(string? actionsJson, string? notifyTo)
    {
        var normalized = NormalizeNotifyTo(notifyTo);
        if (normalized is null)
        {
            return actionsJson ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(actionsJson))
        {
            return new RuleActions(NotifyTo: normalized).ToJson();
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(actionsJson, RuleJson.Options);
            return actions is null
                ? new RuleActions(NotifyTo: normalized).ToJson()
                : (actions with { NotifyTo = normalized }).ToJson();
        }
        catch (JsonException)
        {
            return actionsJson;
        }
    }

    /// <summary>
    /// 收件者覆寫正規化（§43）：逗號／分號分隔的 email，去空白、去空項、去重（不分大小寫），
    /// 用逗號接回去；全空回 <c>null</c>（＝不覆寫）。
    /// </summary>
    public static string? NormalizeNotifyTo(string? notifyTo)
    {
        if (string.IsNullOrWhiteSpace(notifyTo))
        {
            return null;
        }

        var list = notifyTo
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return list.Count == 0 ? null : string.Join(",", list);
    }

    /// <summary>嚴重度正規化：未列的值視為未指定（避免把亂字串寫進通知）。</summary>
    public static string? NormalizeSeverity(string? severity) =>
        severity is not null && RuleSeverity.All.Contains(severity.Trim(), StringComparer.OrdinalIgnoreCase)
            ? severity.Trim().ToLowerInvariant()
            : null;

    /// <summary>簡易表單的一組值（<see cref="TryParseExpression"/> 的回傳）。</summary>
    /// <remarks>
    /// <see cref="Conditions"/> 與 <see cref="Mode"/> 是主要形狀；<see cref="EventType"/>／
    /// <see cref="ChannelId"/>／<see cref="CountAtLeast"/>／<see cref="CountSeconds"/> 保留為
    /// 第一條條件的便利屬性，讓既有呼叫端與測試不必全部改寫。
    /// </remarks>
    public sealed record RuleFormValues(
        IReadOnlyList<RuleConditionForm> Conditions,
        RuleMatchMode Mode,
        int? TimeStartHhmm,
        int? TimeEndHhmm,
        int[]? WeekHours = null)
    {
        public string EventType => Conditions.Count > 0 ? Conditions[0].EventType : string.Empty;

        public int? ChannelId => Conditions.Count > 0 ? Conditions[0].ChannelId : null;

        public int? CountAtLeast => Conditions.Count > 0 ? Conditions[0].CountAtLeast : null;

        public int? CountSeconds => Conditions.Count > 0 ? Conditions[0].CountSeconds : null;

        public bool HasWeekSchedule => WeekHours is not null;
    }

    /// <summary>
    /// 把條件 JSON 解回簡易表單的值；形狀不是本組裝器會產生的就回 null（編輯器退回進階模式）。
    /// </summary>
    /// <remarks>
    /// 只認得 <see cref="BuildGroup"/> 會產生的形狀：單一葉節點、all[葉...]、
    /// any[葉...]、all[timeBetween, 葉...]、all[timeBetween, any[葉...]]（含舊的
    /// all[timeBetween, 主條件]），以及閘門在前的 all[weekSchedule, timeBetween?, 葉...]／
    /// all[weekSchedule, timeBetween?, any[葉...]]。其餘（not／within／巢狀組合、單葉 any、
    /// 週排程排在時段之後、只有閘門沒有主體）是進階模式的手寫 JSON，硬解回表單會把規則
    /// 改壞——寧可讓操作員在進階模式裡看到原始 JSON。
    /// </remarks>
    public static RuleFormValues? TryParseExpression(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        RuleExpressionNode? node;
        try
        {
            node = JsonSerializer.Deserialize<RuleExpressionNode>(json, RuleJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }

        if (node is null)
        {
            return null;
        }

        // 形狀一：單一葉節點（match 或 count）。
        if (ParseLeaf(node) is { } single)
        {
            return new RuleFormValues([single], RuleMatchMode.All, null, null);
        }

        // 形狀二：any[葉, 葉, ...]（至少兩個葉；單葉 any 不在正規形狀內）。
        if (OnlyAny(node) && node.Any is { Count: >= 2 } anyList)
        {
            var anyConditions = ParseLeaves(anyList);
            return anyConditions is null
                ? null
                : new RuleFormValues(anyConditions, RuleMatchMode.Any, null, null);
        }

        if (!OnlyAll(node) || node.All is not { Count: >= 2 } allList)
        {
            return null;
        }

        // 形狀三／四／舊形狀：all[weekSchedule?, timeBetween?, ...]（閘門順序固定）。
        var rest = allList;
        int[]? weekHours = null;
        if (OnlyWeekSchedule(rest[0]) && rest[0].WeekSchedule is { } week)
        {
            if (!IsValidWeekSchedule(week.Hours))
            {
                return null;
            }

            weekHours = week.Hours!.ToArray();
            rest = rest.Skip(1).ToList();
        }

        int? timeStart = null;
        int? timeEnd = null;
        if (rest.Count > 0 && OnlyTimeBetween(rest[0]) && rest[0].TimeBetween is { } between)
        {
            timeStart = between.StartHhmm;
            timeEnd = between.EndHhmm;
            rest = rest.Skip(1).ToList();
        }

        if (rest.Count == 0)
        {
            return null;
        }

        if (rest.Count == 1 && OnlyAny(rest[0]) && rest[0].Any is { Count: >= 2 } anyUnderGate)
        {
            var anyWithGate = ParseLeaves(anyUnderGate);
            return anyWithGate is null
                ? null
                : new RuleFormValues(anyWithGate, RuleMatchMode.Any, timeStart, timeEnd, weekHours);
        }

        // 形狀五：all[閘門..., 葉, 葉, ...]（至少一個葉）。
        var allConditions = ParseLeaves(rest);
        return allConditions is null
            ? null
            : new RuleFormValues(allConditions, RuleMatchMode.All, timeStart, timeEnd, weekHours);
    }

    private static List<RuleConditionForm>? ParseLeaves(IEnumerable<RuleExpressionNode> nodes)
    {
        var result = new List<RuleConditionForm>();
        foreach (var node in nodes)
        {
            var leaf = ParseLeaf(node);
            if (leaf is null)
            {
                return null;
            }

            result.Add(leaf);
        }

        return result.Count > 0 ? result : null;
    }

    /// <summary>把葉節點解回表單值；不是單一 match/count 就回 null。</summary>
    private static RuleConditionForm? ParseLeaf(RuleExpressionNode node)
    {
        if (node.Match is { } match && !string.IsNullOrWhiteSpace(match.EventType)
            && node.Count is null && node.TimeBetween is null && node.All is null
            && node.Any is null && node.Not is null && node.Within is null && node.WeekSchedule is null)
        {
            return new RuleConditionForm(match.EventType!, match.ChannelId);
        }

        if (node.Count is { } count && !string.IsNullOrWhiteSpace(count.Match?.EventType)
            && node.Match is null && node.TimeBetween is null && node.All is null
            && node.Any is null && node.Not is null && node.Within is null && node.WeekSchedule is null)
        {
            return new RuleConditionForm(count.Match!.EventType!, count.Match.ChannelId, count.AtLeast, count.Seconds);
        }

        return null;
    }

    private static bool OnlyWeekSchedule(RuleExpressionNode node) =>
        node.WeekSchedule is not null
        && node.Match is null && node.Count is null && node.All is null
        && node.Any is null && node.Not is null && node.Within is null && node.TimeBetween is null;

    private static bool OnlyTimeBetween(RuleExpressionNode node) =>
        node.TimeBetween is not null
        && node.Match is null && node.Count is null && node.All is null
        && node.Any is null && node.Not is null && node.Within is null && node.WeekSchedule is null;

    private static bool OnlyAny(RuleExpressionNode node) =>
        node.Any is not null
        && node.Match is null && node.Count is null && node.All is null
        && node.Not is null && node.Within is null && node.TimeBetween is null && node.WeekSchedule is null;

    private static bool OnlyAll(RuleExpressionNode node) =>
        node.All is not null
        && node.Match is null && node.Count is null && node.Any is null
        && node.Not is null && node.Within is null && node.TimeBetween is null && node.WeekSchedule is null;

    /// <summary>動作 JSON 解回 ResetTime（value／unit）；沒有、壞 JSON 或不合法回 null。</summary>
    public static RuleResetSetting? TryParseReset(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            return actions?.Reset is { } reset && RuleResetTime.IsValid(reset.Value, reset.Unit)
                ? reset
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>動作 JSON 解回驅動 DO 設定（doPortId／doSeconds）；未設定或非法回 null。</summary>
    public static (long PortId, int Seconds)? TryParseDoAction(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            return actions?.DoPortId is > 0 && (actions.IsDoFollow || actions.DoSeconds is > 0 and <= 3600)
                ? (actions.DoPortId.Value, actions.DoSeconds)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>動作 JSON 解回是否要在規則命中時截圖（snapshot=true）；沒有或壞 JSON 回 false。</summary>
    public static bool TryParseSnapshot(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            return actions?.Snapshot == true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>動作 JSON 解回 DO 是否為跟隨模式（doMode=follow）；沒有或壞 JSON 回 false（脈衝）。</summary>
    public static bool TryParseDoMode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            return actions?.IsDoFollow == true && actions.DoPortId is > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>動作 JSON 解回要執行的 SOP 動作群組 Id（sop=群組Id）；沒有或壞 JSON 回 null。</summary>
    public static long? TryParseSopGroup(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            return actions?.SopGroupId is > 0 ? actions.SopGroupId : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>動作 JSON 解回通知收件者覆寫（notifyTo）；沒有或壞 JSON 回 null（＝沿用全域）。</summary>
    public static string? TryParseNotifyTo(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            return NormalizeNotifyTo(actions?.NotifyTo);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>動作 JSON 解回表單值（severity／tag／notify／comment）；空字串或解析失敗＝預設值。</summary>
    public static (string? Severity, string? Tag, bool Notify, string? Comment) TryParseActions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, null, true, null);
        }

        try
        {
            var actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
            var comment = string.IsNullOrWhiteSpace(actions?.Comment) ? null : actions!.Comment!.Trim();
            return (actions?.Severity, actions?.Tag, actions?.Notify ?? true, comment);
        }
        catch (JsonException)
        {
            return (null, null, true, null);
        }
    }

    /// <summary>把「人看的條件」摘成一句（規則清單與通知 Detail 用）。</summary>
    public static string Describe(string eventType, int? channelId, int? countAtLeast, int? countSeconds)
    {
        var text = eventType;
        if (channelId is int channel)
        {
            text += $" @ch{channel}";
        }

        if (countAtLeast is int atLeast && atLeast > 1)
        {
            text += string.Format(
                CultureInfo.InvariantCulture,
                " x{0}/{1}s",
                atLeast,
                countSeconds ?? 60);
        }

        return text;
    }

    /// <summary>
    /// 條件 JSON 的可讀摘要（規則清單用）；解不回簡易形狀的進階 JSON 原樣退回。
    /// </summary>
    public static string DescribeExpression(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return string.Empty;
        }

        var form = TryParseExpression(json);
        if (form is null || form.Conditions.Count == 0)
        {
            return json;
        }

        var parts = form.Conditions
            .Select(c => Describe(c.EventType, c.ChannelId, c.CountAtLeast, c.CountSeconds))
            .ToList();
        var body = string.Join(form.Mode == RuleMatchMode.Any ? " OR " : " AND ", parts);
        var gates = new List<string>();
        if (form.WeekHours is not null)
        {
            gates.Add(DescribeWeekSchedule(form.WeekHours));
        }

        if (form.TimeStartHhmm is int start && form.TimeEndHhmm is int end)
        {
            gates.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0:00}:{1:00}-{2:00}:{3:00}",
                start / 100,
                start % 100,
                end / 100,
                end % 100));
        }

        if (gates.Count == 0)
        {
            return body;
        }

        var gateText = string.Join(" ", gates);
        return parts.Count == 1 ? $"{gateText} {body}" : $"{gateText} ({body})";
    }

    private static readonly string[] WeekDayNames = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    /// <summary>
    /// 每週排程遮罩的可讀摘要（連續同內容的星期合併、連續小時合併成 HH-HH，結束為下一個整點）。
    /// </summary>
    /// <remarks>
    /// 例：每天 08..17 時＝<c>Sun-Sat 08-18</c>；週一至週五 00..23 時、週六日關閉＝
    /// <c>Sun off, Mon-Fri 00-24, Sat off</c>。格式與 <see cref="BuildGroup"/> 的遮罩佈局一致
    /// （索引 0＝週日，bit h＝h 時）。
    /// </remarks>
    public static string DescribeWeekSchedule(int[]? hours)
    {
        if (hours is null || hours.Length != RuleWeekSchedulePredicate.DayCount)
        {
            return string.Empty;
        }

        var perDay = new string[RuleWeekSchedulePredicate.DayCount];
        for (var day = 0; day < perDay.Length; day++)
        {
            perDay[day] = DescribeDayHours(hours[day]);
        }

        var groups = new List<string>();
        var index = 0;
        while (index < perDay.Length)
        {
            var last = index;
            while (last + 1 < perDay.Length && string.Equals(perDay[last + 1], perDay[index], StringComparison.Ordinal))
            {
                last++;
            }

            var dayText = index == last
                ? WeekDayNames[index]
                : $"{WeekDayNames[index]}-{WeekDayNames[last]}";
            groups.Add($"{dayText} {perDay[index]}");
            index = last + 1;
        }

        return string.Join(", ", groups);
    }

    private static string DescribeDayHours(int mask)
    {
        mask &= RuleWeekSchedulePredicate.FullDayMask;
        if (mask == 0)
        {
            return "off";
        }

        var ranges = new List<string>();
        var hour = 0;
        while (hour < RuleWeekSchedulePredicate.HoursPerDay)
        {
            if ((mask & (1 << hour)) == 0)
            {
                hour++;
                continue;
            }

            var start = hour;
            while (hour < RuleWeekSchedulePredicate.HoursPerDay && (mask & (1 << hour)) != 0)
            {
                hour++;
            }

            ranges.Add(string.Format(CultureInfo.InvariantCulture, "{0:00}-{1:00}", start, hour));
        }

        return string.Join(",", ranges);
    }

    /// <summary>
    /// 動作 JSON 的可讀摘要（規則清單用）：依序列出 severity／tag／notify=off／comment，
    /// 空動作回空字串，壞 JSON 原樣退回。
    /// </summary>
    public static string DescribeActions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return string.Empty;
        }

        RuleActions? actions;
        try
        {
            actions = JsonSerializer.Deserialize<RuleActions>(json, RuleJson.Options);
        }
        catch (JsonException)
        {
            return json;
        }

        if (actions is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(actions.Severity))
        {
            parts.Add($"severity={actions.Severity}");
        }

        if (!string.IsNullOrWhiteSpace(actions.Tag))
        {
            parts.Add($"tag={actions.Tag}");
        }

        if (actions.Notify == false)
        {
            parts.Add("notify=off");
        }

        if (!string.IsNullOrWhiteSpace(actions.Comment))
        {
            parts.Add($"comment={actions.Comment.Trim()}");
        }

        if (actions.Reset is { } reset && RuleResetTime.IsValid(reset.Value, reset.Unit))
        {
            parts.Add($"reset={reset.Value}{RuleResetTime.UnitSuffix(reset.Unit)}");
        }

        if (actions.DoPortId is > 0 && actions.IsDoFollow)
        {
            parts.Add($"do=#{actions.DoPortId}/follow");
        }
        else if (actions.DoPortId is > 0 && actions.DoSeconds is > 0 and <= 3600)
        {
            parts.Add($"do=#{actions.DoPortId}/{actions.DoSeconds}s");
        }

        if (actions.Snapshot == true)
        {
            parts.Add("snapshot");
        }

        if (actions.SopGroupId is > 0)
        {
            parts.Add($"sop=#{actions.SopGroupId}");
        }

        if (NormalizeNotifyTo(actions.NotifyTo) is { } notifyTo)
        {
            parts.Add($"notifyTo={notifyTo}");
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// 規則動作的通知詳情前綴（severity;tag;comment）；空動作回空字串。
    /// </summary>
    /// <remarks>
    /// 主視窗套用事件規則時與 <see cref="DescribeActions"/> 共用同一組欄位，但通知詳情
    /// 前綴刻意不含 <c>notify=off</c>——被關掉通知的事件根本不會到通知平面。
    /// </remarks>
    public static string BuildDetailPrefix(RuleActions actions)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(actions.Severity))
        {
            parts.Add($"severity={actions.Severity.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(actions.Tag))
        {
            parts.Add($"tag={actions.Tag.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(actions.Comment))
        {
            parts.Add($"comment={actions.Comment.Trim()}");
        }

        return string.Join(";", parts);
    }
}
