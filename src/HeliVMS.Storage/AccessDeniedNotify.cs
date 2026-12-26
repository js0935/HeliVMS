namespace HeliVMS.Storage;

/// <summary>
/// 刷卡被拒通知的設定與節流（§172，純函式）：設定鍵 <c>access.denied_notify</c>（1／true／on／yes＝開，
/// 其餘與未設定＝關，預設關）；同一張卡在同一道門的節流窗預設 60 秒（窗內不重複通知）。
/// </summary>
public static class AccessDeniedNotifyPolicy
{
    /// <summary>刷卡被拒通知開關的設定鍵。</summary>
    public const string EnabledSettingKey = "access.denied_notify";

    /// <summary>同一卡／門的節流秒數（預設 60 秒）。</summary>
    public const int DefaultThrottleSeconds = 60;

    /// <summary>設定字串是否代表開啟（不分大小寫；空白或未設定＝關）。</summary>
    public static bool IsEnabled(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return raw.Trim().ToLowerInvariant() is "1" or "true" or "on" or "yes";
    }

    /// <summary>由設定倉儲讀開關。</summary>
    public static bool IsEnabled(SettingsRepository settings) => IsEnabled(settings.Get(EnabledSettingKey));

    /// <summary>
    /// 距上次通知是否已過節流窗：從未通知（null）或時間倒退 → 可通知；
    /// 距上次未滿 <paramref name="throttle"/> → 不通知；滿了 → 可通知。
    /// </summary>
    public static bool ShouldNotify(DateTime? lastNotifiedUtc, DateTime nowUtc, TimeSpan throttle)
    {
        if (lastNotifiedUtc is not { } last)
        {
            return true;
        }

        if (nowUtc < last)
        {
            return true;
        }

        return nowUtc - last >= throttle;
    }
}
