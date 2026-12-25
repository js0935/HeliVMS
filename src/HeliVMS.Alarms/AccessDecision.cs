using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>放行判定的拒絕原因（§94）。</summary>
public enum AccessDenyReason
{
    /// <summary>沒有拒絕。</summary>
    None,

    /// <summary>比對卡號時，名冊裡找不到這張卡。</summary>
    UnknownCard,

    /// <summary>卡號存在但已停用。</summary>
    CardDisabled,

    /// <summary>還沒到有效起日。</summary>
    NotYetValid,

    /// <summary>已過有效迄日。</summary>
    Expired,

    /// <summary>門開啟了比對時間區，但目前沒有可用的時區規則（fail-closed）。</summary>
    TimezoneNotConfigured,
}

/// <summary>放行判定結果（§94）：<see cref="ReasonCode"/> 是寫進 <c>door_events.reason</c> 的穩定字串。</summary>
public sealed record AccessDecisionResult(bool Granted, AccessDenyReason Reason, string ReasonCode);

/// <summary>
/// 電腦端放行判定（§94）：依門的比對設定（比對卡號／比對有效日期／比對時間區）決定是否放行。
/// <para>
/// 這是純函式：不碰資料庫、不看時間（由呼叫端給 <c>atUtc</c>），所以每一條規則都能直接測。
/// 預設「全部不比對」＝沿用舊行為（放行），不會讓既有安裝在升級後突然全部拒刷。
/// </para>
/// </summary>
public static class AccessDecision
{
    public const string CodeNoCompare = "no-compare";
    public const string CodeGranted = "ok";
    public const string CodeUnknownCard = "unknown-card";
    public const string CodeCardDisabled = "card-disabled";
    public const string CodeNotYetValid = "not-yet-valid";
    public const string CodeExpired = "expired";
    public const string CodeTimezoneUnavailable = "timezone-unavailable";

    /// <summary>依門的比對設定判定這張卡在這個時刻是否放行。</summary>
    public static AccessDecisionResult Evaluate(AccessCard? card, AccessDoor door, DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(door);

        if (!door.CompareCard && !door.CompareValidity && !door.CompareTimezone)
        {
            return new AccessDecisionResult(true, AccessDenyReason.None, CodeNoCompare);
        }

        if (door.CompareCard || door.CompareValidity)
        {
            if (card is null)
            {
                return new AccessDecisionResult(false, AccessDenyReason.UnknownCard, CodeUnknownCard);
            }

            if (!card.Enabled)
            {
                return new AccessDecisionResult(false, AccessDenyReason.CardDisabled, CodeCardDisabled);
            }
        }

        if (door.CompareValidity && card is not null)
        {
            if (card.ValidFromUtc is { } from && atUtc < from)
            {
                return new AccessDecisionResult(false, AccessDenyReason.NotYetValid, CodeNotYetValid);
            }

            if (card.ValidToUtc is { } to && atUtc > to)
            {
                return new AccessDecisionResult(false, AccessDenyReason.Expired, CodeExpired);
            }
        }

        if (door.CompareTimezone)
        {
            // 時間區規則還沒實作（§94 只做 A1–A3）。已開啟比對卻沒有規則時一律拒絕——
            // 靜默放行會讓「有開比對」的門看起來有效，實際完全沒在擋。
            return new AccessDecisionResult(false, AccessDenyReason.TimezoneNotConfigured, CodeTimezoneUnavailable);
        }

        return new AccessDecisionResult(true, AccessDenyReason.None, CodeGranted);
    }
}
