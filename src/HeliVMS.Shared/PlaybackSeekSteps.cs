using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>
/// 回放方向鍵的步進秒數（§32）：預設 ±10 秒（既有行為），可用設定改成 ±30 秒對齊 QCV8001。
/// </summary>
/// <remarks>
/// 只有「方向鍵」的步進可設定；Ctrl（±60 秒＝1 分鐘）與 Shift（±600 秒＝10 分鐘）維持固定，
/// 它們是「快轉一格」的語意，跟著改會讓操作員按著 Ctrl 也跳一大段。
/// 設定值讀不懂或超出 1–600 秒一律回預設 10 秒（設定是可被手改的文字）。
/// </remarks>
public static class PlaybackSeekSteps
{
    /// <summary>設定鍵（<c>app_settings</c>）。</summary>
    public const string SettingKey = "playback.step_seconds";

    /// <summary>預設步進（秒）。</summary>
    public const int DefaultSeconds = 10;

    public const int MinSeconds = 1;

    public const int MaxSeconds = 600;

    /// <summary>Ctrl＋方向鍵（秒）。</summary>
    public const int CtrlSeconds = 60;

    /// <summary>Shift＋方向鍵（秒）。</summary>
    public const int ShiftSeconds = 600;

    /// <summary>解析設定字串；空白、非數字、超出範圍一律回 <see cref="DefaultSeconds"/>。</summary>
    public static int Resolve(string? raw)
    {
        if (int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            && seconds >= MinSeconds && seconds <= MaxSeconds)
        {
            return seconds;
        }

        return DefaultSeconds;
    }
}
