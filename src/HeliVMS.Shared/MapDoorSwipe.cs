namespace HeliVMS.Shared;

/// <summary>
/// §428 地圖卡機刷卡連動的共用規則：右鍵「看最近一次刷卡回放」從刷卡前 3 秒開始；
/// 刷卡即時畫面的開關與顯示秒數（地圖編輯器設定、地圖視窗讀取）。
/// </summary>
public static class MapDoorSwipe
{
    /// <summary>回放起點比刷卡時間早幾秒（§428：刷卡前 3 秒）。</summary>
    public const double ReplayLeadSeconds = 3;

    /// <summary>地圖編輯器「刷卡時顯示即時畫面」開關的設定鍵（"1"／"0"）。</summary>
    public const string LiveOnSwipeSettingKey = "map.door_live_on_swipe";

    /// <summary>刷卡即時畫面顯示秒數的設定鍵。</summary>
    public const string LiveSecondsSettingKey = "map.door_live_on_swipe_seconds";

    /// <summary>刷卡即時畫面預設顯示 5 秒。</summary>
    public const int DefaultLiveSeconds = 5;

    public const int MinLiveSeconds = 1;

    public const int MaxLiveSeconds = 60;

    /// <summary>回放起點：刷卡時間往前 3 秒。</summary>
    public static DateTime ReplayFocusUtc(DateTime occurredUtc) => occurredUtc.AddSeconds(-ReplayLeadSeconds);

    /// <summary>開關設定值是否開啟（只認 "1"）。</summary>
    public static bool LiveEnabled(string? value) => string.Equals(value?.Trim(), "1", StringComparison.Ordinal);

    /// <summary>§429 每顆卡機圖釘的覆寫鍵（map_devices.Id）；null 代表全域鍵。</summary>
    public static string LiveOnSwipeKey(int? mapDeviceId)
        => mapDeviceId is int id ? $"{LiveOnSwipeSettingKey}.pin{id}" : LiveOnSwipeSettingKey;

    /// <summary>§429 每顆卡機圖釘的秒數覆寫鍵（map_devices.Id）；null 代表全域鍵。</summary>
    public static string LiveSecondsKey(int? mapDeviceId)
        => mapDeviceId is int id ? $"{LiveSecondsSettingKey}.pin{id}" : LiveSecondsSettingKey;

    /// <summary>§429 圖釘覆寫值（非空白）優先，否則用全域值。</summary>
    public static string? PickValue(string? pinValue, string? globalValue)
        => string.IsNullOrWhiteSpace(pinValue) ? globalValue : pinValue;

    /// <summary>§429 開關：圖釘有設定就用圖釘的，沒設定跟隨全域。</summary>
    public static bool LiveEnabled(string? pinValue, string? globalValue)
        => LiveEnabled(PickValue(pinValue, globalValue));

    /// <summary>§429 秒數：圖釘有設定就用圖釘的，沒設定跟隨全域。</summary>
    public static int LiveSeconds(string? pinValue, string? globalValue)
        => LiveSeconds(PickValue(pinValue, globalValue));

    /// <summary>把設定字串解析成顯示秒數；空白／壞值／越界一律夾回 1–60，解析不到用預設 5。</summary>
    public static int LiveSeconds(string? value)
    {
        if (int.TryParse(value?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var seconds))
        {
            return Math.Clamp(seconds, MinLiveSeconds, MaxLiveSeconds);
        }

        return DefaultLiveSeconds;
    }
}
