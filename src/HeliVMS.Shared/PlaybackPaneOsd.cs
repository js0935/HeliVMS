namespace HeliVMS.Shared;

/// <summary>
/// 次畫面 OSD（頻道名＋錄影時刻）的更新節拍（§33）。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼要分級：OSD 文字含毫秒（與主畫面同一個格式），每一張影格文字都不一樣。2–4 格
/// （最常用的比對版面）只有 2–4 個 TextBlock，每張影格更新一次完全付得起，而且和主畫面
/// 一樣順；9 格以上同時跑幾十格時，每格每秒幾十次重排是白工——那裡維持 250ms 節流。
/// </para>
/// <para>
/// 另一個關鍵是「文字沒變就不寫」：暫停或重複影格時文字一模一樣，寫進去只會讓 WPF
/// 白白重排一次。
/// </para>
/// </remarks>
public static class PlaybackPaneOsd
{
    /// <summary>這個格數以內每一張影格都更新 OSD（與主畫面同一個節奏）。</summary>
    public const int SmoothMaxPanes = 4;

    /// <summary>格數多於 <see cref="SmoothMaxPanes"/> 時的更新間隔。</summary>
    public static readonly TimeSpan ThrottleInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>這個格數下的 OSD 更新間隔（<see cref="TimeSpan.Zero"/>＝每張影格都可更新）。</summary>
    public static TimeSpan IntervalFor(int paneCount)
        => paneCount <= SmoothMaxPanes ? TimeSpan.Zero : ThrottleInterval;

    /// <summary>這一張影格要不要重寫 OSD 文字。</summary>
    /// <param name="paneCount">目前回放牆的格數（含主畫面）。</param>
    /// <param name="sinceLastUpdate">距上次更新多久。</param>
    /// <param name="textChanged">這次算出來的字和上次顯示的不同嗎。</param>
    public static bool ShouldUpdate(int paneCount, TimeSpan sinceLastUpdate, bool textChanged)
    {
        if (!textChanged)
        {
            return false;
        }

        var interval = IntervalFor(paneCount);
        return interval <= TimeSpan.Zero || sinceLastUpdate >= interval;
    }
}
