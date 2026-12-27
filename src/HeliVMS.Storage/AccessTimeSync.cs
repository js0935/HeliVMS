namespace HeliVMS.Storage;

/// <summary>定期自動對時與時鐘偏差告警設定（§184）：開關、間隔小時（1–168）、偏差門檻秒（1–86400）。</summary>
public sealed record AccessTimeSyncSettings(bool Enabled, int IntervalHours, int MaxOffsetSeconds);

/// <summary>
/// 定期自動對時與偏差告警的純函式規則（§184）：設定讀寫與範圍檢查、判斷哪道門該對時、是否偏差超標。
/// <para>
/// Pongee 控制器沒有可用的「寫控制器時鐘」命令（§161 只記主機基準時刻與偏移），所以「對時」＝
/// 把主機目前 UTC 記為這道門的 <c>last_time_sync_utc</c>（沿用既有 <see cref="AccessDoorRepository.RecordTimeSync"/>）；
/// 偏差告警看的是門的 <c>clock_offset_seconds</c> 絕對值是否超過門檻。
/// </para>
/// </summary>
public static class AccessTimeSyncPolicy
{
    /// <summary>自動對時開關（<c>0</c>／<c>1</c>，預設 0＝關）。</summary>
    public const string EnabledSettingKey = "access.timesync.enabled";

    /// <summary>自動對時間隔小時（1–168，預設 24）。</summary>
    public const string IntervalHoursSettingKey = "access.timesync.interval_hours";

    /// <summary>時鐘偏差告警門檻秒（1–86400，預設 300）。</summary>
    public const string MaxOffsetSecondsSettingKey = "access.timesync.max_offset_seconds";

    public const int DefaultIntervalHours = 24;
    public const int MinIntervalHours = 1;
    public const int MaxIntervalHours = 168;

    public const int DefaultMaxOffsetSeconds = 300;
    public const int MinMaxOffsetSeconds = 1;
    public const int MaxMaxOffsetSeconds = 86400;

    /// <summary>間隔小時是否在允許範圍（1–168）。</summary>
    public static bool IsValidIntervalHours(int value) => value >= MinIntervalHours && value <= MaxIntervalHours;

    /// <summary>偏差門檻是否在允許範圍（1–86400 秒）。</summary>
    public static bool IsValidMaxOffsetSeconds(int value) => value >= MinMaxOffsetSeconds && value <= MaxMaxOffsetSeconds;

    /// <summary>讀設定；缺值或壞值用預設，超出範圍夾回邊界。</summary>
    public static AccessTimeSyncSettings ReadSettings(SettingsRepository settings) => new(
        settings.GetOrDefault(EnabledSettingKey, "0") == "1",
        ParseClamped(settings.Get(IntervalHoursSettingKey), DefaultIntervalHours, MinIntervalHours, MaxIntervalHours),
        ParseClamped(settings.Get(MaxOffsetSecondsSettingKey), DefaultMaxOffsetSeconds, MinMaxOffsetSeconds, MaxMaxOffsetSeconds));

    /// <summary>這道門該不該對時：從未對時，或距上次對時已達間隔小時。</summary>
    public static bool IsDue(AccessDoor door, DateTime nowUtc, int intervalHours) =>
        door.LastTimeSyncUtc is not { } last || (nowUtc - last).TotalHours >= intervalHours;

    /// <summary>這道門的時鐘偏差是否超過門檻（取絕對值，快或慢都算）。</summary>
    public static bool IsDrifted(AccessDoor door, int maxOffsetSeconds) =>
        Math.Abs(door.ClockOffsetSeconds) > maxOffsetSeconds;

    private static int ParseClamped(string? raw, int fallback, int min, int max) =>
        int.TryParse(raw, out var value) ? Math.Clamp(value, min, max) : fallback;
}
