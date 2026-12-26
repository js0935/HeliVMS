namespace HeliVMS.Storage;

/// <summary>卡片到期狀態（§165）：正常／即將到期／已過期。</summary>
public enum AccessCardExpiryState
{
    /// <summary>未到期或沒有有效迄日（或已停用）。</summary>
    None,

    /// <summary>有效迄日在 warnDays 天內（含當下）。</summary>
    ExpiringSoon,

    /// <summary>有效迄日已過（validTo &lt; now）。</summary>
    Expired,
}

/// <summary>
/// 卡片到期判定（§165）：純函式，設定鍵 <see cref="DaysSettingKey"/> 控制提前幾天提醒（1–365，預設 7）。
/// <para>
/// 規則：停用卡或沒有有效迄日 → None；<c>validTo &lt; now</c> → Expired；
/// <c>validTo &lt;= now + warnDays</c> → ExpiringSoon；其餘 None。
/// </para>
/// </summary>
public static class AccessCardExpiryPolicy
{
    /// <summary>卡片到期提醒天數設定鍵（1–365，預設 7）。</summary>
    public const string DaysSettingKey = "access.card_expiry_days";

    /// <summary>預設提前提醒天數。</summary>
    public const int DefaultWarnDays = 7;

    /// <summary>提醒天數下限。</summary>
    public const int MinWarnDays = 1;

    /// <summary>提醒天數上限。</summary>
    public const int MaxWarnDays = 365;

    /// <summary>提醒天數是否在 1–365。</summary>
    public static bool IsValidWarnDays(int days) => days is >= MinWarnDays and <= MaxWarnDays;

    /// <summary>設定字串解析：無效或未設定回 <see cref="DefaultWarnDays"/>。</summary>
    public static int ParseWarnDays(string? raw)
        => int.TryParse(raw, out var days) && IsValidWarnDays(days) ? days : DefaultWarnDays;

    /// <summary>由設定倉儲讀目前提醒天數。</summary>
    public static int ReadWarnDays(SettingsRepository settings) => ParseWarnDays(settings.Get(DaysSettingKey));

    /// <summary>依主機 UTC 與提醒天數判定一張卡的到期狀態。</summary>
    public static AccessCardExpiryState Evaluate(AccessCard card, DateTime nowUtc, int warnDays)
    {
        if (!card.Enabled || card.ValidToUtc is not { } to)
        {
            return AccessCardExpiryState.None;
        }

        if (to < nowUtc)
        {
            return AccessCardExpiryState.Expired;
        }

        return to <= nowUtc.AddDays(warnDays) ? AccessCardExpiryState.ExpiringSoon : AccessCardExpiryState.None;
    }

    /// <summary>距離有效迄日的天數（向下取整；已過期為負數；沒有有效迄日回 null）。</summary>
    public static int? DaysLeft(AccessCard card, DateTime nowUtc)
    {
        if (card.ValidToUtc is not { } to)
        {
            return null;
        }

        return (int)Math.Floor((to - nowUtc).TotalDays);
    }

    /// <summary>狀態代碼（API／UI 用）：none／expiring／expired。</summary>
    public static string StateCode(AccessCardExpiryState state) => state switch
    {
        AccessCardExpiryState.Expired => "expired",
        AccessCardExpiryState.ExpiringSoon => "expiring",
        _ => "none",
    };
}
