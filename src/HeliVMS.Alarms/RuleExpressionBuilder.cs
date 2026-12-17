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
    /// 組出多條件 JSON（全部／任一，可帶時段）；空清單或任一條件缺事件類型時回 null。
    /// </summary>
    /// <remarks>
    /// 正規形狀是穩定的：單一條件一律收斂成葉節點；多條件全部符合是
    /// <c>all[葉...]</c>（有時段時把 <c>timeBetween</c> 插在最前）；多條件任一符合是
    /// <c>any[葉...]</c>（有時段時是 <c>all[timeBetween, any[...]]</c>）。
    /// </remarks>
    public static string? BuildGroup(
        IReadOnlyList<RuleConditionForm>? conditions,
        RuleMatchMode mode = RuleMatchMode.All,
        int? timeStartHhmm = null,
        int? timeEndHhmm = null)
    {
        if (conditions is null || conditions.Count == 0)
        {
            return null;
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

        var time = timeStartHhmm is int start && timeEndHhmm is int end
            ? new RuleExpressionNode
            {
                TimeBetween = new RuleTimeBetweenPredicate { StartHhmm = start, EndHhmm = end },
            }
            : null;

        RuleExpressionNode expression;
        if (leaves.Count == 1)
        {
            expression = time is null
                ? leaves[0]
                : new RuleExpressionNode { All = [time, leaves[0]] };
        }
        else if (mode == RuleMatchMode.Any)
        {
            var any = new RuleExpressionNode { Any = leaves };
            expression = time is null
                ? any
                : new RuleExpressionNode { All = [time, any] };
        }
        else
        {
            var all = new List<RuleExpressionNode>();
            if (time is not null)
            {
                all.Add(time);
            }

            all.AddRange(leaves);
            expression = new RuleExpressionNode { All = all };
        }

        return expression.ToJson();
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

    /// <summary>組出動作 JSON（severity／tag／notify／comment；全空時回空字串＝不變更）。</summary>
    /// <remarks>
    /// <c>notify=false</c> 必須真的寫進 JSON：它代表「操作員明確關閉通知」。
    /// 早期把 false 寫成 null（被 <see cref="RuleJson.Options"/> 的 WhenWritingNull 省略），
    /// 執行期讀不到就套預設值（要通知）——取消勾選被靜默忽略，通知照發，日誌乾淨無聲。
    /// </remarks>
    public static string BuildActions(string? severity, string? tag, bool notify, string? comment = null)
    {
        var actions = new RuleActions(
            Severity: NormalizeSeverity(severity),
            Tag: string.IsNullOrWhiteSpace(tag) ? null : tag.Trim(),
            Notify: notify ? true : false,
            Comment: string.IsNullOrWhiteSpace(comment) ? null : comment.Trim());

        // 全預設 → 空字串：ActionsJson 為空代表「不變更」，讀回來就是預設值。
        return actions.Severity is null && actions.Tag is null && actions.Notify is not false && actions.Comment is null
            ? string.Empty
            : actions.ToJson();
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
        int? TimeEndHhmm)
    {
        public string EventType => Conditions.Count > 0 ? Conditions[0].EventType : string.Empty;

        public int? ChannelId => Conditions.Count > 0 ? Conditions[0].ChannelId : null;

        public int? CountAtLeast => Conditions.Count > 0 ? Conditions[0].CountAtLeast : null;

        public int? CountSeconds => Conditions.Count > 0 ? Conditions[0].CountSeconds : null;
    }

    /// <summary>
    /// 把條件 JSON 解回簡易表單的值；形狀不是本組裝器會產生的就回 null（編輯器退回進階模式）。
    /// </summary>
    /// <remarks>
    /// 只認得 <see cref="BuildGroup"/> 會產生的形狀：單一葉節點、all[葉...]、
    /// any[葉...]、all[timeBetween, 葉...]、all[timeBetween, any[葉...]]（含舊的
    /// all[timeBetween, 主條件]）。其餘（not／within／巢狀組合、單葉 any）是進階模式的手寫
    /// JSON，硬解回表單會把規則改壞——寧可讓操作員在進階模式裡看到原始 JSON。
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

        // 形狀三／四／舊形狀：all[timeBetween, ...]。
        if (OnlyTimeBetween(allList[0]) && allList[0].TimeBetween is { } between)
        {
            var rest = allList.Skip(1).ToList();
            if (rest.Count == 1 && OnlyAny(rest[0]) && rest[0].Any is { Count: >= 2 } anyUnderTime)
            {
                var anyWithTime = ParseLeaves(anyUnderTime);
                return anyWithTime is null
                    ? null
                    : new RuleFormValues(anyWithTime, RuleMatchMode.Any, between.StartHhmm, between.EndHhmm);
            }

            var allWithTime = ParseLeaves(rest);
            return allWithTime is null
                ? null
                : new RuleFormValues(allWithTime, RuleMatchMode.All, between.StartHhmm, between.EndHhmm);
        }

        // 形狀五：all[葉, 葉, ...]（至少兩個葉）。
        var allConditions = ParseLeaves(allList);
        return allConditions is null
            ? null
            : new RuleFormValues(allConditions, RuleMatchMode.All, null, null);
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
            && node.Any is null && node.Not is null && node.Within is null)
        {
            return new RuleConditionForm(match.EventType!, match.ChannelId);
        }

        if (node.Count is { } count && !string.IsNullOrWhiteSpace(count.Match?.EventType)
            && node.Match is null && node.TimeBetween is null && node.All is null
            && node.Any is null && node.Not is null && node.Within is null)
        {
            return new RuleConditionForm(count.Match!.EventType!, count.Match.ChannelId, count.AtLeast, count.Seconds);
        }

        return null;
    }

    private static bool OnlyTimeBetween(RuleExpressionNode node) =>
        node.TimeBetween is not null
        && node.Match is null && node.Count is null && node.All is null
        && node.Any is null && node.Not is null && node.Within is null;

    private static bool OnlyAny(RuleExpressionNode node) =>
        node.Any is not null
        && node.Match is null && node.Count is null && node.All is null
        && node.Not is null && node.Within is null && node.TimeBetween is null;

    private static bool OnlyAll(RuleExpressionNode node) =>
        node.All is not null
        && node.Match is null && node.Count is null && node.Any is null
        && node.Not is null && node.Within is null && node.TimeBetween is null;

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
        if (form.TimeStartHhmm is int start && form.TimeEndHhmm is int end)
        {
            var time = string.Format(
                CultureInfo.InvariantCulture,
                "{0:00}:{1:00}-{2:00}:{3:00}",
                start / 100,
                start % 100,
                end / 100,
                end % 100);
            return parts.Count == 1 ? $"{time} {body}" : $"{time} ({body})";
        }

        return body;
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
