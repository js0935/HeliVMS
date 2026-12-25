namespace HeliVMS.Storage;

/// <summary>
/// 重複讀卡間隔（§96）：同一張卡在間隔內重刷只算一次（Pongee 的 RepeatCardTime，預設 5 秒）。
/// 純函式：上一次的時間由呼叫端給，不碰資料庫也不看系統時間。
/// </summary>
public static class AccessRepeatCardGate
{
    public const string CodeRepeatCard = "repeat-card";

    /// <summary>判定這次刷卡是否落在重複讀卡間隔內。</summary>
    /// <param name="enabled">是否啟用重複讀卡比對。</param>
    /// <param name="interval">間隔（例如 5 秒）。</param>
    /// <param name="lastSeenUtc">這張卡上一次刷卡的時刻（null＝第一次）。</param>
    /// <param name="nowUtc">這次刷卡的時刻。</param>
    public static AccessDecisionResult Evaluate(
        bool enabled,
        TimeSpan interval,
        DateTime? lastSeenUtc,
        DateTime nowUtc)
    {
        if (!enabled || interval <= TimeSpan.Zero || lastSeenUtc is not { } last)
        {
            return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
        }

        if (nowUtc - last < interval)
        {
            return new AccessDecisionResult(false, AccessDenyReason.RepeatCard, CodeRepeatCard);
        }

        return new AccessDecisionResult(true, AccessDenyReason.None, AccessDecision.CodeGranted);
    }
}
