using System.Globalization;

namespace HeliVMS.Storage;

/// <summary>門禁設定自動備份排程設定（§269）：開關、間隔小時、每日時間（UTC，HH:mm，空＝用間隔）、保留份數。</summary>
public sealed record AccessConfigAutoBackupSettings(
    bool Enabled,
    int IntervalHours,
    string DailyTime,
    int KeepCount,
    int NotifyAfterFailures = AccessConfigAutoBackupPolicy.DefaultFailNotifyThreshold,
    int KeepDays = AccessConfigAutoBackupPolicy.DefaultKeepDays);

/// <summary>
/// 門禁設定自動備份排程的純函式規則（§269）：設定鍵讀寫、範圍檢查、每日時間解析、到期判斷。
/// <para>
/// 設定鍵：<c>access.config_backup.auto_enabled</c>（0／1，預設 0）、
/// <c>access.config_backup.interval_hours</c>（1–168，預設 24）、
/// <c>access.config_backup.daily_time</c>（UTC 的 HH:mm，空＝依間隔）、
/// <c>access.config_backup.keep_count</c>（1–100，預設 20）。
/// 執行狀態（不記設定稽核）：<c>access.config_backup.last_run_utc</c>／<c>last_file</c>。
/// </para>
/// </summary>
public static class AccessConfigAutoBackupPolicy
{
    /// <summary>自動備份開關（<c>0</c>／<c>1</c>，預設 0＝關）。</summary>
    public const string EnabledSettingKey = "access.config_backup.auto_enabled";

    /// <summary>自動備份間隔小時（1–168，預設 24；daily_time 有值時改看每日時間）。</summary>
    public const string IntervalHoursSettingKey = "access.config_backup.interval_hours";

    /// <summary>自動備份每日時間（UTC 的 HH:mm；空＝依間隔小時）。</summary>
    public const string DailyTimeSettingKey = "access.config_backup.daily_time";

    /// <summary>自動備份保留份數（1–100，預設 20）。</summary>
    public const string KeepCountSettingKey = "access.config_backup.keep_count";

    /// <summary>快照保留天數（0–3650，預設 0＝不依天數清除；§272）。</summary>
    public const string KeepDaysSettingKey = "access.config_backup.keep_days";

    /// <summary>上次自動備份時刻（UTC ISO；純狀態，不記設定稽核）。</summary>
    public const string LastRunSettingKey = "access.config_backup.last_run_utc";

    /// <summary>上次自動備份的檔名（純狀態）。</summary>
    public const string LastFileSettingKey = "access.config_backup.last_file";

    /// <summary>連續失敗幾次才寫事件中心＋外送通知（1–10，預設 3；§270）。</summary>
    public const string FailNotifyThresholdSettingKey = "access.config_backup.notify_after_failures";

    /// <summary>目前連續失敗次數（純狀態；成功一次歸零）。</summary>
    public const string FailCountSettingKey = "access.config_backup.fail_count";

    /// <summary>這一波連續失敗是否已通知過（0／1，純狀態；避免每次失敗重複外送）。</summary>
    public const string FailNotifiedSettingKey = "access.config_backup.fail_notified";

    public const int DefaultFailNotifyThreshold = 3;
    public const int MinFailNotifyThreshold = 1;
    public const int MaxFailNotifyThreshold = 10;

    public const int DefaultIntervalHours = 24;
    public const int MinIntervalHours = 1;
    public const int MaxIntervalHours = 168;
    public const int DefaultKeepCount = AccessConfigSnapshotStore.MaxSnapshots;
    public const int MinKeepCount = 1;
    public const int MaxKeepCount = 100;

    public const int DefaultKeepDays = 0;
    public const int MinKeepDays = 0;
    public const int MaxKeepDays = 3650;

    /// <summary>間隔小時是否在允許範圍（1–168）。</summary>
    public static bool IsValidIntervalHours(int value) => value >= MinIntervalHours && value <= MaxIntervalHours;

    /// <summary>保留份數是否在允許範圍（1–100）。</summary>
    public static bool IsValidKeepCount(int value) => value >= MinKeepCount && value <= MaxKeepCount;

    /// <summary>連續失敗通知門檻是否在允許範圍（1–10）。</summary>
    public static bool IsValidFailNotifyThreshold(int value) => value >= MinFailNotifyThreshold && value <= MaxFailNotifyThreshold;

    /// <summary>保留天數是否在允許範圍（0–3650；0＝不依天數清除）。</summary>
    public static bool IsValidKeepDays(int value) => value >= MinKeepDays && value <= MaxKeepDays;

    /// <summary>解析每日時間（HH:mm 或 H:mm，24 小時制）；空白或格式錯誤回 <c>false</c>。</summary>
    public static bool TryParseDailyTime(string? raw, out TimeSpan time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var parts = raw.Trim().Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            || hours is < 0 or > 23
            || minutes is < 0 or > 59)
        {
            return false;
        }

        time = new TimeSpan(hours, minutes, 0);
        return true;
    }

    /// <summary>每日時間是否合法（空白＝不設定，也算合法）。</summary>
    public static bool IsValidDailyTime(string? raw)
        => string.IsNullOrWhiteSpace(raw) || TryParseDailyTime(raw, out _);

    /// <summary>正規化每日時間：合法回 <c>HH:mm</c>，其餘回空字串（＝依間隔）。</summary>
    public static string NormalizeDailyTime(string? raw)
        => TryParseDailyTime(raw, out var time) ? $"{time.Hours:00}:{time.Minutes:00}" : string.Empty;

    /// <summary>讀設定；缺值或壞值用預設，超出範圍夾回邊界。</summary>
    public static AccessConfigAutoBackupSettings ReadSettings(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new(
            settings.GetOrDefault(EnabledSettingKey, "0") == "1",
            ParseClamped(settings.Get(IntervalHoursSettingKey), DefaultIntervalHours, MinIntervalHours, MaxIntervalHours),
            NormalizeDailyTime(settings.Get(DailyTimeSettingKey)),
            ParseClamped(settings.Get(KeepCountSettingKey), DefaultKeepCount, MinKeepCount, MaxKeepCount),
            ParseClamped(
                settings.Get(FailNotifyThresholdSettingKey),
                DefaultFailNotifyThreshold,
                MinFailNotifyThreshold,
                MaxFailNotifyThreshold),
            ParseClamped(settings.Get(KeepDaysSettingKey), DefaultKeepDays, MinKeepDays, MaxKeepDays));
    }

    /// <summary>讀目前連續失敗次數（沒設或壞值回 0）。</summary>
    public static int ReadFailCount(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ParseClamped(settings.Get(FailCountSettingKey), 0, 0, int.MaxValue);
    }

    /// <summary>這一波連續失敗是否已通知過。</summary>
    public static bool ReadFailNotified(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Get(FailNotifiedSettingKey) == "1";
    }

    /// <summary>讀上次自動備份時刻；沒跑過或解析失敗回 <c>null</c>。</summary>
    public static DateTime? ReadLastRunUtc(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var raw = settings.Get(LastRunSettingKey);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            return SqliteStore.FromIso(raw);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>讀上次自動備份的檔名；沒跑過回空字串。</summary>
    public static string ReadLastFile(SettingsRepository settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Get(LastFileSettingKey) ?? string.Empty;
    }

    /// <summary>
    /// 現在該不該自動備份：有每日時間時看「今天是否已跑過且已過該時刻（UTC）」，
    /// 否則看「從未跑過或距上次已達間隔小時」。
    /// </summary>
    public static bool IsDue(AccessConfigAutoBackupSettings settings, DateTime nowUtc, DateTime? lastRunUtc)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return false;
        }

        if (TryParseDailyTime(settings.DailyTime, out var daily))
        {
            if (nowUtc.TimeOfDay < daily)
            {
                return false;
            }

            return lastRunUtc is not { } last || last.Date < nowUtc.Date;
        }

        return lastRunUtc is not { } prev || (nowUtc - prev).TotalHours >= settings.IntervalHours;
    }

    private static int ParseClamped(string? raw, int fallback, int min, int max) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;
}
