using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 一進一出／反潛回（§96）：同一張卡在同一個範圍內不能連續同方向——上一次是 In 就要先 Out 才能再 In。
/// <para>
/// 純函式：狀態（上一次的方向與門）由呼叫端給，不碰資料庫。
/// 單門模式只看同一道門的上一筆；多門模式（Pongee 的 MultiController）全範圍共用一筆狀態。
/// </para>
/// </summary>
public static class AccessAntiPassback
{
    public const string CodeAntiPassback = "anti-passback";

    /// <summary>正規化方向字串（大小寫不拘）；不是 In／Out 回 null。</summary>
    public static string? NormalizeDirection(string? direction)
    {
        var text = direction?.Trim();
        if (string.Equals(text, "in", StringComparison.OrdinalIgnoreCase))
        {
            return "In";
        }

        if (string.Equals(text, "out", StringComparison.OrdinalIgnoreCase))
        {
            return "Out";
        }

        return null;
    }

    /// <summary>
    /// 判定這次刷卡是否被反潛回擋下。
    /// </summary>
    /// <param name="enabled">門是否開啟一進一出。</param>
    /// <param name="lastDirection">這張卡上一次的方向（null＝沒有紀錄，第一次刷）。</param>
    /// <param name="requestedDirection">這次的方向（In／Out，大小寫不拘）。</param>
    /// <param name="lastScope">上一次的門識別（單門模式比對用；null 代表不知道）。</param>
    /// <param name="currentScope">這次的門識別。</param>
    /// <param name="multiDoor">true＝多門一進一出（全範圍共用狀態）；false＝單門（只看同一道門）。</param>
    public static AccessDecisionResult Evaluate(
        bool enabled,
        string? lastDirection,
        string requestedDirection,
        string? lastScope = null,
        string? currentScope = null,
        bool multiDoor = false)
    {
        if (!enabled)
        {
            return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
        }

        var requested = NormalizeDirection(requestedDirection);
        if (requested is null)
        {
            // 方向不明時無從比較，不擋（記錄層會用門的預設方向）。
            return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
        }

        var previous = NormalizeDirection(lastDirection);
        if (previous is null)
        {
            return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
        }

        if (!multiDoor && !string.Equals(lastScope, currentScope, StringComparison.Ordinal))
        {
            // 單門模式：不同門的紀錄不算同一個範圍。
            return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
        }

        if (string.Equals(previous, requested, StringComparison.Ordinal))
        {
            return new AccessDecisionResult(false, AccessDenyReason.AntiPassback, CodeAntiPassback);
        }

        return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
    }
}
