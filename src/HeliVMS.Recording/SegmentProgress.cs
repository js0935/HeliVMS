using System.Globalization;

namespace HeliVMS.Recording;

/// <summary>
/// 讀 ffmpeg <c>-progress</c> 的輸出，算出「第一張影格被寫進容器」的時刻。
/// </summary>
/// <remarks>
/// <para>
/// 錄影段的索引起點過去是 ffmpeg 的<b>啟動</b>時刻，而檔案第一格要等 RTSP 工作階段建立後
/// 才到——實測健康相機 0.6–0.9 秒、慢相機 2–14 秒（攝影機11 整點重連後的第一段是
/// 86.5–100.1 秒）。檔案本身沒有 wall clock（PTS 從 0 起、沒有 <c>creation_time</c>），
/// 所以這個偏移只能在錄的時候觀察下來。
/// </para>
/// <para>
/// 為什麼看 <c>-progress</c> 而不是輪詢檔案大小：容器是 <c>frag_keyframe</c>，第一個
/// fragment 要等第一個<b>關鍵影格</b>寫完才落地，輪詢長度會晚一整個 GOP（長 GOP 相機可達
/// 數秒）；進度區塊裡 <c>out_time</c> 是 muxer 自己的內容時鐘，封包一寫進去就前進。
/// </para>
/// <para>
/// 為什麼是 <c>out_time</c> 而不是 <c>frame=</c>：進度區塊每 0.5 秒才寫一次，而
/// <see cref="SegmentRecorder"/> 只能在讀到那一刻取時鐘——直接拿「讀到的時刻」當起點，
/// 等於把起點推遲最多半秒（時間軸尾端因此多出半秒沒有畫面的區間）。<c>out_time</c> 是
/// 「到目前為止寫進了多少內容秒數」，所以<b>起點＝現在 − out_time</b>，誤差只剩管線與排程
/// 延遲。相機中途停頓不影響：只取第一個非零區塊，那時內容時鐘還跟著牆鐘走。
/// </para>
/// </remarks>
public static class SegmentProgress
{
    /// <summary>這個欄位的名稱長度（<c>out_time_us=</c>）。</summary>
    private const int MicrosecondsPrefixLength = 12;

    /// <summary><c>out_time=</c> 的長度。</summary>
    private const int TimePrefixLength = 9;

    /// <summary>
    /// 解析一行進度輸出中的「已寫入內容秒數」。
    /// </summary>
    /// <param name="line">一行 <c>key=value</c>。</param>
    /// <param name="seconds">已寫入的內容秒數（大於零）。</param>
    /// <returns>這一行是否代表「已經有影格被寫進輸出」。</returns>
    /// <remarks>
    /// 只認<a href="https://ffmpeg.org/ffmpeg.html#Main-options">內容時鐘</a>：<c>frame=0</c>
    /// 是行程剛啟動、<c>out_time=N/A</c> 是還沒有任何封包，兩者都不能當成起點。
    /// <c>out_time_ms</c> 刻意不認——那個欄位歷史上其實是微秒，拿它換算會得到一千倍的偏移。
    /// </remarks>
    public static bool TryReadElapsedSeconds(string? line, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var span = line.AsSpan().Trim();

        if (span.StartsWith("out_time_us=", StringComparison.Ordinal))
        {
            if (!long.TryParse(
                    span[MicrosecondsPrefixLength..],
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var microseconds) ||
                microseconds <= 0)
            {
                return false;
            }

            seconds = microseconds / 1_000_000d;
            return true;
        }

        // 舊版 ffmpeg 沒有 out_time_us：退回 HH:MM:SS.ffffff。
        if (span.StartsWith("out_time=", StringComparison.Ordinal))
        {
            if (!TimeSpan.TryParse(
                    span[TimePrefixLength..], CultureInfo.InvariantCulture, out var elapsed) ||
                elapsed <= TimeSpan.Zero)
            {
                return false;
            }

            seconds = elapsed.TotalSeconds;
            return true;
        }

        return false;
    }
}
