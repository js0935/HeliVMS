namespace HeliVMS.Storage;

/// <summary>放行判定的拒絕原因（§94／§95）。</summary>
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

    /// <summary>門開啟了比對時間區，但沒有可用的時段規則（fail-closed）。</summary>
    TimezoneNotConfigured,

    /// <summary>當日是假日（比對時間區時整天不算在時段內）。</summary>
    Holiday,

    /// <summary>不在任何時段內。</summary>
    OutsideTimeWindow,

    /// <summary>一進一出／反潛回：同一個範圍內連續同方向。</summary>
    AntiPassback,

    /// <summary>重複讀卡間隔內的重刷。</summary>
    RepeatCard,

    /// <summary>卡號↔門權限矩陣不允許（這張卡不在這道門的允許清單內）。</summary>
    NotPermitted,

    /// <summary>樓層權限矩陣不允許（§275：這張卡沒有這個樓層的通行權限）。</summary>
    FloorNotPermitted,
}

/// <summary>放行判定結果（§94）：<see cref="ReasonCode"/> 是寫進 <c>door_events.reason</c> 的穩定字串。</summary>
public sealed record AccessDecisionResult(bool Granted, AccessDenyReason Reason, string ReasonCode);

/// <summary>
/// 電腦端放行判定（§94／§95）：依門的比對設定（比對卡號／比對有效日期／比對時間區）決定是否放行。
/// <para>
/// 這是純函式：不碰資料庫、不看系統時間（由呼叫端給 <c>atUtc</c> 與可選的 <c>utcOffset</c>），
/// 所以每一條規則都能直接測。預設「全部不比對」＝沿用舊行為（放行），
/// 不會讓既有安裝在升級後突然全部拒刷。
/// </para>
/// <para>
/// 時間區判定（§95）：<c>windows</c> 是門的時段群組攤平後的時段清單（<see cref="AccessTimeWindow"/>）。
/// 開啟比對時間區卻沒有時段（或門沒綁時段群組）→ 一律拒絕（fail-closed），不靜默放行。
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
    public const string CodeHoliday = "holiday";
    public const string CodeOutsideTimeWindow = "outside-time-window";
    public const string CodeNotPermitted = "not-permitted";

    /// <summary>樓層權限不允許（§275）。</summary>
    public const string CodeFloorNotPermitted = "floor-not-permitted";

    /// <summary>不管制時段內（§102）：一律放行，不再看卡號／權限／時段。</summary>
    public const string CodeFreeAccess = "free-access";

    /// <summary>依門的比對設定判定這張卡在這個時刻是否放行。</summary>
    /// <param name="card">名冊裡的卡；比對卡號或有效日期時為 null 代表未知卡。</param>
    /// <param name="door">門（帶比對設定與時段群組）。</param>
    /// <param name="atUtc">判定時刻（UTC）。</param>
    /// <param name="windows">門的時段群組攤平後的時段；比對時間區時必須有值。</param>
    /// <param name="holidays">假日集合（當地日期）；比對時間區時，假日整天不算在時段內。</param>
    /// <param name="utcOffset">當地時區相對 UTC 的偏移（預設 0＝以 UTC 判定）。</param>
    /// <param name="cardDoorAllowed">
    /// 卡號↔門權限矩陣的結果：<c>true</c>＝明確允許、<c>false</c>＝不允許（拒絕 <c>not-permitted</c>）、
    /// <c>null</c>＝這張卡沒有權限資料（不套用矩陣）。
    /// </param>
    /// <param name="freeAccessWindows">
    /// 門的不管制時段（§102）：這段時間內一律放行並回 <c>free-access</c>，不再看卡號／權限／時段；
    /// <c>null</c> 或空集合＝沒有不管制時段。
    /// </param>
    /// <param name="cardFloorAllowed">
    /// 樓層權限矩陣的結果（§275）：<c>true</c>＝有這個樓層的通行權限、<c>false</c>＝沒有（拒絕
    /// <c>floor-not-permitted</c>）、<c>null</c>＝這次判定不檢查樓層（沒帶樓層參數）。
    /// </param>
    public static AccessDecisionResult Evaluate(
        AccessCard? card,
        AccessDoor door,
        DateTime atUtc,
        IReadOnlyList<AccessTimeWindow>? windows = null,
        IReadOnlySet<DateOnly>? holidays = null,
        TimeSpan? utcOffset = null,
        bool? cardDoorAllowed = null,
        IReadOnlyList<AccessTimeWindow>? freeAccessWindows = null,
        bool? cardFloorAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(door);

        if (freeAccessWindows is { Count: > 0 })
        {
            var localNow = atUtc + (utcOffset ?? TimeSpan.Zero);
            if (IsWithin(localNow, freeAccessWindows))
            {
                return new AccessDecisionResult(true, AccessDenyReason.None, CodeFreeAccess);
            }
        }

        if (cardDoorAllowed is false)
        {
            return new AccessDecisionResult(false, AccessDenyReason.NotPermitted, CodeNotPermitted);
        }

        if (cardFloorAllowed is false)
        {
            return new AccessDecisionResult(false, AccessDenyReason.FloorNotPermitted, CodeFloorNotPermitted);
        }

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
            if (windows is null || windows.Count == 0)
            {
                return new AccessDecisionResult(false, AccessDenyReason.TimezoneNotConfigured, CodeTimezoneUnavailable);
            }

            var local = atUtc + (utcOffset ?? TimeSpan.Zero);
            if (holidays is not null && holidays.Contains(DateOnly.FromDateTime(local)))
            {
                return new AccessDecisionResult(false, AccessDenyReason.Holiday, CodeHoliday);
            }

            if (!IsWithin(local, windows))
            {
                return new AccessDecisionResult(false, AccessDenyReason.OutsideTimeWindow, CodeOutsideTimeWindow);
            }
        }

        return new AccessDecisionResult(true, AccessDenyReason.None, CodeGranted);
    }

    private static bool IsWithin(DateTime local, IReadOnlyList<AccessTimeWindow> windows)
    {
        var minutes = (local.Hour * 60) + local.Minute;
        // ISO 星期：0=週一 … 6=週日（與 DaysMask 的位元一致）。
        var today = ((int)local.DayOfWeek + 6) % 7;
        var yesterday = (today + 6) % 7;

        foreach (var w in windows)
        {
            if (w.StartMinute == w.EndMinute)
            {
                continue;
            }

            if (w.StartMinute < w.EndMinute)
            {
                if ((w.DaysMask & (1 << today)) != 0 && minutes >= w.StartMinute && minutes < w.EndMinute)
                {
                    return true;
                }
            }
            else
            {
                // 跨午夜：今天 [StartMinute, 24:00) 或昨天 [00:00, EndMinute)。
                if ((w.DaysMask & (1 << today)) != 0 && minutes >= w.StartMinute)
                {
                    return true;
                }

                if ((w.DaysMask & (1 << yesterday)) != 0 && minutes < w.EndMinute)
                {
                    return true;
                }

            }
        }

        return false;
    }
}
