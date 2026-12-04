namespace HeliVMS.Qctek.Live;

/// <summary>
/// 一段 QCC 遠端回放錄影的<b>可播視窗</b>（純函式）：段尾換算與「是否落在要求小時」只有這一份規則。
/// </summary>
/// <remarks>
/// <para>
/// <see cref="QctekPlaybackSegment.DurationSeconds"/> 在舊索引裡可能是牆鐘壞值（睡眠／校時後
/// 實測 6853 秒），所以段尾優先用檔案自己的最後一格時間戳；小时合併檔約 3600 秒，上限
/// <see cref="MaxSegmentSeconds"/> 之外的值一律當壞值退回 300 秒。
/// </para>
/// <para>
/// 為什麼 OPENFILE 一定要擋「不相交」：装置端的 <c>FindSegmentFrom</c> 會往後找 7 天，
/// 現場（2026-11-30 ch3）選本地 08 時方格但仍拿到 02:36Z（本地 10:36）的段，回覆的
/// <c>ft1=02:36Z</c> 反而晚於 <c>ft2=01:00Z</c>。QCC 拿這組矛盾範圍去預捲，第一幀就關連線，
/// 畫面全黑而兩邊日誌乾淨。要求小時內沒有錄影必須回 FAIL，不能「找一段附近的來播」。
/// </para>
/// </remarks>
public static class QctekPlaybackWindow
{
    /// <summary>合理的單段長度上限（小時合併檔約 3600 秒；再大的值只可能是索引壞掉）。</summary>
    public const double MaxSegmentSeconds = 3660;

    /// <summary>沒有檔案時間戳與合理段長時的舊 5 分鐘假設。</summary>
    private const double FallbackSegmentSeconds = 300;

    /// <summary>段的結束時刻：檔案最後一格 &gt; 索引段長 &gt; 5 分鐘。</summary>
    public static DateTime EndOf(QctekPlaybackSegment segment)
    {
        if (segment.FrameTimes is { Count: > 0 } times && times[^1] > 0)
        {
            return segment.StartUtc.AddSeconds(times[^1]);
        }

        if (segment.DurationSeconds is > 0 and <= MaxSegmentSeconds)
        {
            return segment.StartUtc.AddSeconds(segment.DurationSeconds);
        }

        return segment.StartUtc.AddSeconds(FallbackSegmentSeconds);
    }

    /// <summary>
    /// 段是否與半開區間 <c>[hourStartUtc, hourStartUtc + 1h)</c> 相交。段起點早於整點但
    /// 仍播到小時內是合法的（SEEKFILE 落點可以早於 ft1，prime gate 會挑第一個符合的關鍵影格）；
    /// 段起點在小時之後就不合法，哪怕它只晚幾分鐘也不行。
    /// </summary>
    public static bool IntersectsHour(QctekPlaybackSegment segment, DateTime hourStartUtc)
        => segment.StartUtc < hourStartUtc.AddHours(1)
           && EndOf(segment) > hourStartUtc;

    /// <summary>
    /// 依序取第一個真正與要求小時相交的段（<c>OPENFILE/OPENSECOND</c> 的可播起點）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 為什麼不能「取含蓋整點的那一段」就收工：<see cref="EndOf"/> 的優先序是
    /// 檔案最後一格 → 索引段長 → 5 分鐘，而索引的段尾是「起點＋探測長度」，
    /// 會比檔案內容多出幾十毫秒。實測 攝影機10 2026-12-04 04:00Z：
    /// <c>seg-035526980.mp4</c> 索引 03:55:26.980 → 04:00:00.056（273.075889 秒），
    /// 檔案最後一格卻是 03:59:59.989。只問「含蓋整點」會拿到這一段，而
    /// <see cref="IntersectsHour"/> 用實際內容判定後回 false ⇒ 整個 04 時回
    /// <c>FAIL</c>。QCC 的目錄照樣是藍色方格，點下去永遠沒有畫面，兩邊日誌乾淨；
    /// 同一小時其實有 14 段 final 錄影（下一段 04:00:02.795 就開始）。
    /// </para>
    /// <para>
    /// 反過來也不能「跳過前一段就回 null」：整點前才開錄、內容真的越過整點的段
    /// 必須照舊入選（現場有段是 -38 秒開錄、播到整點後）。判定一律交給
    /// <see cref="IntersectsHour"/>，呼叫端不要自己再寫第二份規則。
    /// </para>
    /// </remarks>
    public static QctekPlaybackSegment? FirstInHour(
        IEnumerable<QctekPlaybackSegment> segments, DateTime hourStartUtc)
    {
        foreach (var segment in segments)
        {
            if (IntersectsHour(segment, hourStartUtc))
            {
                return segment;
            }
        }

        return null;
    }
}
