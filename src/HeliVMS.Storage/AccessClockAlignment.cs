namespace HeliVMS.Storage;

/// <summary>
/// 刷卡機對時（§161）：以主機 UTC 為基準，每道門（刷卡機）可記錄自己的時鐘偏移
/// （正值＝刷卡機比主機快幾秒），事件與判定一律以主機時間為準。
/// <para>
/// Pongee 尚未解出「寫入控制器時鐘」的命令（13 個未解命令之一），所以對時目前是軟體端的
/// 對齊與補償：<see cref="DeviceUtc"/> 算刷卡機此刻顯示的時間、<see cref="NormalizeDeviceUtc"/>
/// 把刷卡機回報的時間換算回主機時間（待 D1–D4 解出記錄內的設備時間後即可直接套用）。
/// </para>
/// </summary>
public static class AccessClockAlignment
{
    /// <summary>允許的時鐘偏移上限（±86400 秒＝±1 天）；超過視為設定錯誤。</summary>
    public const int MaxOffsetSeconds = 86_400;

    /// <summary>偏移是否在合法範圍（−86400..86400）。</summary>
    public static bool IsValidOffset(int offsetSeconds)
        => offsetSeconds is >= -MaxOffsetSeconds and <= MaxOffsetSeconds;

    /// <summary>刷卡機此刻顯示的時間 ＝ 主機 UTC ＋ 偏移（正值＝刷卡機比主機快）。</summary>
    public static DateTime DeviceUtc(DateTime hostUtc, int offsetSeconds)
        => hostUtc.AddSeconds(offsetSeconds);

    /// <summary>把刷卡機回報的時間換算回主機 UTC（減去偏移），讓不同刷卡機的事件時間一致。</summary>
    public static DateTime NormalizeDeviceUtc(DateTime deviceUtc, int offsetSeconds)
        => deviceUtc.AddSeconds(-offsetSeconds);
}
