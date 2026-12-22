using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>
/// 回放除錯用：每格 OSD 後面附上「離母鐘多少秒」（§40）。
/// </summary>
/// <remarks>
/// 預設關（設定鍵 <c>playback.debug_drift</c>＝<c>1</c> 才開）。現場回報「不順」時，
/// 打開就能直接從畫面上看到是哪一格落後（正＝超前母鐘、負＝落後），不必等 5 秒一行的
/// <c>%TEMP%\helivms-playback.log</c>。
/// </remarks>
public static class PlaybackDriftLabel
{
    /// <summary>設定鍵。</summary>
    public const string SettingKey = "playback.debug_drift";

    /// <summary>把落後秒數格式化成 OSD 後綴（例：<c> Δ+0.42s</c>、<c> Δ-1.05s</c>、<c> Δ0.00s</c>）。</summary>
    public static string Format(double seconds)
    {
        if (!double.IsFinite(seconds))
        {
            seconds = 0;
        }

        return string.Create(CultureInfo.InvariantCulture, $" Δ{seconds:+0.00;-0.00;0.00}s");
    }
}
