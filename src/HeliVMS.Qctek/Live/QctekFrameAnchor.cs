namespace HeliVMS.Qctek.Live;

/// <summary>
/// 回放通道「ffmpeg 實際從檔案的第幾格開始」的換算（純函式）。
/// </summary>
/// <param name="BaseUtc">
/// FRAM 時戳的基準（錄影時刻）。有關鍵影格表時是段起點；沒有時退回跳轉目標（舊口徑）。
/// </param>
/// <param name="FrameIndex">
/// 輸出第一格對應 <see cref="QctekPlaybackSegment.FrameTimes"/> 的索引。從段頭播時是 0。
/// </param>
/// <remarks>
/// <para>
/// <b>為什麼不能以「跳轉目標」當基準。</b><c>-ss</c> 排在 <c>-i</c> 之前時是 demuxer 索引
/// 尋找，實測（2026-11-29，<c>攝影機07\20261129\02\seg-025023891.mp4</c>：4499 封包／
/// 30 個關鍵影格、GOP≈10 秒）：<c>-ss 256.1</c> 的輸出是 749 個封包，剛好等於
/// 「封包總數 − 落點前最後一個關鍵影格的索引（250.130222）」——也就是 ffmpeg
/// <b>保留落點之前、從關鍵影格開始的封包</b>，不是從落點裁切。若時戳仍以落點為基準，
/// 每一格都會比真實錄影時刻晚「落點 − 關鍵影格」（最多一整個 GOP），而且第一格的時刻
/// 恰好等於 SEEKFILE 目標：QCC 的預捲（<c>QC_RM_Player.dll FUN_180002800</c>）要求
/// 「比這一格更早的一格」才啟動，第一格等於目標就永遠湊不出前一格，接著
/// <c>FUN_180002260</c> 回 0、<c>access_remote.cpp(L:75) program fail!</c>——
/// 畫面全黑，兩邊日誌只有那一行。
/// </para>
/// <para>
/// 沒有關鍵影格表時退回舊口徑（基準＝落點、索引 0）：時刻最多差一個 GOP，但至少
/// 不會把時戳指到落點之前而讓 QCC 的 playhead 倒退。這是「探測失敗不該讓回放開不起來」
/// 的同一條規則。
/// </para>
/// </remarks>
public readonly record struct QctekFrameAnchor(DateTime BaseUtc, int FrameIndex)
{
    /// <summary>浮點比較容差：兩份清單都來自同一次 ffprobe 的 <c>pts_time</c>。</summary>
    private const double Epsilon = 1e-6;

    /// <summary>
    /// 由段資訊與 <c>-ss</c> 的落點算出時戳基準與第一格索引。
    /// </summary>
    /// <param name="segment">目前回放的段（帶檔案時間戳與關鍵影格時刻）。</param>
    /// <param name="seekSeconds">交給 ffmpeg 的段內偏移（<see cref="QctekSourceArguments"/> 的 <c>-ss</c>）。</param>
    /// <param name="fromUtc">要求的落點（沒有關鍵影格資訊時的基準）。</param>
    public static QctekFrameAnchor Resolve(
        QctekPlaybackSegment segment,
        double seekSeconds,
        DateTime fromUtc)
    {
        ArgumentNullException.ThrowIfNull(segment);

        // 沒有跳轉（或小於 -ss 的門檻，見 QctekSourceArguments）：ffmpeg 從段首開始，
        // 輸出的第 0 格就是檔案的第 0 格。
        if (seekSeconds < QctekSourceArguments.SeekThresholdSeconds)
        {
            return new QctekFrameAnchor(segment.StartUtc, 0);
        }

        if (segment.FrameTimes is not { Count: > 0 } times
            || segment.KeyframeTimes is not { Count: > 0 } keyframes)
        {
            return new QctekFrameAnchor(fromUtc, 0);
        }

        // 落點前最後一個關鍵影格＝ffmpeg 的起點（AVSEEK_FLAG_BACKWARD 的語意）。
        if (LastIndexAtOrBefore(keyframes, seekSeconds) is not { } keyframeIndex)
        {
            // 落點在第一個關鍵影格之前：ffmpeg 從檔案開頭播，索引 0。
            return new QctekFrameAnchor(segment.StartUtc, 0);
        }

        var keyframeTime = keyframes[keyframeIndex];
        if (LastIndexAtOrBefore(times, keyframeTime) is not { } index)
        {
            return new QctekFrameAnchor(fromUtc, 0);
        }

        // 用「時刻」在封包清單裡定位而不是直接拿關鍵影格清單的序號：兩份清單各自是
        // ffprobe 的封包列舉（都只取 v:0、都排序），而 AU 分組的順序是 ffmpeg 的輸出順序。
        // 關鍵影格是 GOP 的第一格，呈現順序在它之前的影格在解碼順序上也一定在它之前，
        // 所以「時刻 ≤ 關鍵影格的最後一個封包」的位置就是它在輸出裡的位置——即使檔案
        // 含 B 影格也成立。
        return new QctekFrameAnchor(segment.StartUtc, index);
    }

    /// <summary>升冪清單裡「≤ <paramref name="value"/>」的最後一個索引；沒有則回 null。</summary>
    private static int? LastIndexAtOrBefore(IReadOnlyList<double> sorted, double value)
    {
        var low = 0;
        var high = sorted.Count - 1;
        int? found = null;
        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (sorted[mid] <= value + Epsilon)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return found;
    }
}
