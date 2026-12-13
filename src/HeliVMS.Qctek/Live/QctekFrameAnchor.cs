namespace HeliVMS.Qctek.Live;

/// <summary>
/// 回放通道「ffmpeg 從哪一格開始、那一格的錄影時刻是什麼」的換算（純函式）。
/// </summary>
/// <param name="BaseUtc">
/// FRAM 時戳的基準（錄影時刻）。有關鍵影格表時是段起點；沒有時退回跳轉目標（舊口徑）。
/// </param>
/// <param name="FrameIndex">
/// 輸出第一格對應 <see cref="QctekPlaybackSegment.FrameTimes"/> 的索引。從段頭播時是 0。
/// </param>
/// <param name="SeekSeconds">
/// 實際交給 ffmpeg 的 <c>-ss</c>；有關鍵影格表時是<b>落點後的第一個關鍵影格</b>，
/// 不是呼叫端要求的落點。時戳與 ffmpeg 的輸出起點必須用同一個值，否則畫面與 OSD 差一個 GOP。
/// </param>
/// <param name="CanPrime">
/// 本段是否有能通過 QCC prime gate 的起點。false 時呼叫端必須略過本段改播下一段；
/// 照送只會得到 fall-back buffer 與永遠不變的畫面（見型別備註的 ch11）。
/// </param>
/// <remarks>
/// <para>
/// <b>為什麼不能沿用 ffmpeg 預設的「落點前最後一個關鍵影格」。</b><c>-ss</c> 排在 <c>-i</c>
/// 之前時是 demuxer 索引尋找，實測（2026-11-29，
/// <c>攝影機07\20261129\02\seg-025023891.mp4</c>：4499 封包／30 個關鍵影格、GOP≈10 秒）：
/// <c>-ss 256.1</c> 的輸出是 749 個封包＝從 250.130222 秒的關鍵影格開始，不是從落點裁切。
/// 看起來是合理的「往前找關鍵影格」，但 QCC 的預捲（<c>QC_RM_Player.dll FUN_180002800</c>）
/// 比較的是<b>傳入影格是否嚴格晚於 SEEKFILE stored 時刻</b>：落入目標前的關鍵影格只會走
/// <c>FUN_180002b80</c> 放進 fallback buffer，<b>不會</b>呼叫 <c>FUN_180002260</c> 啟動播放。
/// 實測（2026-11-30，00:31:22 那一輪）落點 06:31:56Z 的第一格是 06:31:51Z，
/// <c>preRollPass=false</c>、<c>gate LEAVE 0x1</c> 但沒有 <c>start#</c>，QCC 約 19 秒後關閉連線。
/// 因此改為明確把 <c>-ss</c> 設成落點後的第一個關鍵影格：第一格既帶 SPS/PPS，時刻也嚴格晚於
/// 目標，prime 才會真的呼叫 start。
/// </para>
/// <para>
/// <b>還要比到「秒」，不是毫秒。</b><c>FUN_180002800</c> 的 prime 條件
///（REA 反編譯第 53 行）是 <c>stored.min*60 + stored.sec &lt; incoming.min*60 + incoming.sec</c>：
/// QCC 從 SEEKFILE 的毫秒建立 <c>tm</c> 時只留整秒，FRAM 的微秒也不參與比較。例如落點
/// 06:12:00.500Z、關鍵影格 06:12:00.900Z 雖然毫秒較晚，gate 仍判定相等而只進 fallback；
/// 因此起點必須是<b>下一個整秒以後</b>的關鍵影格。本機 UTC+8 是整小時偏移，不影響分秒比較。
/// </para>
/// <para>
/// 沒有關鍵影格表時退回舊口徑（基準＝落點、索引 0、<c>-ss</c>＝原落點）：時刻最多差一個
/// GOP，但至少不會把時戳指到落點之前而讓 QCC 的 playhead 倒退。這是「探測失敗不該讓回放
/// 開不起來」的同一條規則。
/// </para>
/// <para>
/// <b>落點已過最後一個關鍵影格時，本段不可 prime，必須改播下一段。</b>實測（2026-11-30
/// 11:21 ch11）：要求 02:24:18、所在段 <c>seg-021920959.mp4</c> 的最後一個關鍵影格在
/// 296.466 秒＝02:24:17.425，之後到段尾只剩 P 影格。舊退回路徑仍把那一格當首幀送出去，
/// 時戳 02:24:17 小於 stored 02:24:18，hook 直接看到 <c>preRollPass=false</c> →
/// <c>FALLBACK prime(slot)</c> → 沒有 start，其後每一格 <c>block1=0</c>，操作員看到靜態畫面。
/// 與其送一永遠過不了 gate 的畫面，不如標 <see cref="CanPrime"/>＝false 讓呼叫端跳過本段；
/// 下一段的段首必是關鍵影格，時刻也一定更晚。
/// </para>
/// </remarks>
public readonly record struct QctekFrameAnchor(
    DateTime BaseUtc,
    int FrameIndex,
    double SeekSeconds,
    bool CanPrime = true)
{
    /// <summary>浮點比較容差：兩份清單都來自同一次 ffprobe 的 <c>pts_time</c>。</summary>
    private const double Epsilon = 1e-6;

    /// <summary>
    /// 由段資訊與要求的落點算出 <c>-ss</c>、時戳基準與第一格索引。
    /// </summary>
    /// <param name="segment">目前回放的段（帶檔案時間戳與關鍵影格時刻）。</param>
    /// <param name="seekSeconds">要求的段內偏移；有關鍵影格表時會被前移到落點後的下一個關鍵影格。</param>
    /// <param name="fromUtc">要求的落點（沒有關鍵影格資訊時的基準）。</param>
    public static QctekFrameAnchor Resolve(
        QctekPlaybackSegment segment,
        double seekSeconds,
        DateTime fromUtc)
    {
        ArgumentNullException.ThrowIfNull(segment);

        // 沒有跳轉（或小於 -ss 的門檻，見 QctekSourceArguments）：ffmpeg 從段首開始，
        // 輸出的第 0 格就是檔案的第 0 格。但「不跳轉」不代表 QCC 的 pre-roll gate
        // 會通過：落點（fromUtc）常是整點／整分鐘，而段起點就在同一秒（實測
        // 2026-11-30 09:38：落點 22:00:00、段首 22:00:00.675，requested 被
        // Math.Max(0,…) clamp 成 0），首格 gate 等於落點 → strict `<` 失敗 →
        // 只進 fallback buffer、QCC 永遠黑屏。所以只有段首 gate 已經嚴格晚於
        // 落點時才能早退；其餘交給下面的 gate 挑選找下一個可 prime 的關鍵影格。
        if (seekSeconds < QctekSourceArguments.SeekThresholdSeconds
            && (fromUtc >= segment.StartUtc || GateSeconds(segment.StartUtc) > GateSeconds(fromUtc)))
        {
            return new QctekFrameAnchor(segment.StartUtc, 0, seekSeconds);
        }

        if (segment.FrameTimes is not { Count: > 0 } times
            || segment.KeyframeTimes is not { Count: > 0 } keyframes)
        {
            return new QctekFrameAnchor(fromUtc, 0, seekSeconds);
        }

        // QCC 的 pre-roll 要「第一格的 gate 秒數嚴格晚於 stored」才呼叫 start（見型別備註），
        // 所以不能沿用 ffmpeg 預設的 AVSEEK_FLAG_BACKWARD：那樣第一格永遠早於（或等於）目標。
        // 明確把 -ss 設成落點後第一個符合 gate 的關鍵影格，ffmpeg 仍從關鍵影格輸出、仍帶 SPS/PPS。
        if (FirstPreRollIndexAfter(keyframes, seekSeconds, segment.StartUtc, fromUtc) is not { } keyframeIndex)
        {
            // 本段沒有 gate 認可的更晚起點（落點已過最後一個關鍵影格，或剩下的與落點
            // 同一秒／跨小時讓 QCC 的分秒比較迴繞）。舊版在這裡退回「最後一個關鍵影格」
            // 並照送，等於把一段過不了 gate 的 P 影格流交給 QCC（見型別備註的 ch11）。
            // 標成不可 prime，讓呼叫端改播下一段。
            return new QctekFrameAnchor(
                segment.StartUtc,
                LastIndexAtOrBefore(times, keyframes[^1]) ?? 0,
                seekSeconds,
                CanPrime: false);
        }

        var keyframeTime = keyframes[keyframeIndex];
        if (LastIndexAtOrBefore(times, keyframeTime) is not { } index)
        {
            // 關鍵影格表與封包時間表互相矛盾（探測到一半、檔案正在寫）：不知道那一格
            // 在哪裡，也不能保證送出的是關鍵影格，比照上面跳過本段。
            return new QctekFrameAnchor(fromUtc, 0, seekSeconds, CanPrime: false);
        }

        // 用「時刻」在封包清單裡定位而不是直接拿關鍵影格清單的序號：兩份清單各自是
        // ffprobe 的封包列舉（都只取 v:0、都排序），而 AU 分組的順序是 ffmpeg 的輸出順序。
        // 關鍵影格是 GOP 的第一格，呈現順序在它之前的影格在解碼順序上也一定在它之前，
        // 所以「時刻 ≤ 關鍵影格的最後一個封包」的位置就是它在輸出裡的位置——即使檔案
        // 含 B 影格也成立。
        return new QctekFrameAnchor(segment.StartUtc, index, keyframeTime);
    }

    /// <summary>
    /// 續讀一個<b>還在寫入</b>的段：從「已送出的最後一格之後」的第一格接著播，不套用
    /// QCC 的 prime gate。沒有新影格可播時回 <see langword="null"/>。
    /// </summary>
    /// <param name="segment">同一個 tmp 段重新查詢後的結果（檔案時間戳已重新探測）。</param>
    /// <param name="lastSentUtc">
    /// 這條連線已經送出的最後一格錄影時刻；<see langword="null"/>＝一格都還沒送
    ///（tmp 剛才還沒有內容，現在長出影格了）→ 從檔頭開始。
    /// </param>
    /// <remarks>
    /// <para>
    /// <b>為什麼不能沿用 <see cref="Resolve"/>。</b><see cref="Resolve"/> 的規則是為
    /// SEEKFILE 設計的：把落點<b>前移</b>到目標之後第一個符合 gate 的關鍵影格，否則 QCC
    /// 的預捲（<c>FUN_180002800</c>）不會呼叫 start。續讀不是跳轉——QCC 已經在播、
    /// 解碼器已經有參考影格，只要下一格晚於已送出的最後一格就好。套用 <see cref="Resolve"/>
    /// 會每次續讀都前移到下一個關鍵影格，等於每寫完一個 GOP 就丟掉 2–10 秒畫面。
    /// </para>
    /// <para>
    /// 起點仍必須落在關鍵影格上（ffmpeg 的 <c>-ss</c> 只從關鍵影格開始輸出），取的是
    /// 「目標所在位置的最後一個關鍵影格」。fMP4 的每個分片本來就以關鍵影格開頭，
    /// 所以正常情況下落點就是新寫進來的那一個關鍵影格，一格都不必丟（呼叫端仍會
    /// 丟掉 ≤ <paramref name="lastSentUtc"/> 的影格，當作保險）。
    /// </para>
    /// <para>
    /// 沒有封包時刻表或關鍵影格表時回 <see langword="null"/>：不知道新影格從哪裡開始、
    /// 也不知道該蓋哪個時刻，重開只會把已經播過的畫面再送一次（內容倒退、時間戳卻往前跳），
    /// 比回 <c>NO DATA</c> 更糟。
    /// </para>
    /// </remarks>
    public static QctekFrameAnchor? ResolveContinuation(
        QctekPlaybackSegment segment,
        DateTime? lastSentUtc)
    {
        ArgumentNullException.ThrowIfNull(segment);

        if (segment.FrameTimes is not { Count: > 0 } times)
        {
            return null;
        }

        if (lastSentUtc is null)
        {
            // 這個來源一格都還沒送出去（tmp 之前還是空的）：從檔頭播，時戳從第 0 格算。
            return new QctekFrameAnchor(segment.StartUtc, 0, 0);
        }

        if (segment.KeyframeTimes is not { Count: > 0 } keyframes)
        {
            return null;
        }

        var requested = Math.Max(0, (lastSentUtc.Value - segment.StartUtc).TotalSeconds);
        if (FirstIndexAfter(times, requested) is not { } first)
        {
            // 探測到的影格都已經送過了：檔案雖然變大，新資料還沒形成可讀的影格。
            return null;
        }

        if (LastIndexAtOrBefore(keyframes, times[first]) is not { } keyframe)
        {
            // 目標之前沒有關鍵影格（時間戳表壞掉）：不猜，讓呼叫端走原本的換段路徑。
            return null;
        }

        var seek = keyframes[keyframe];
        var index = LastIndexAtOrBefore(times, seek) ?? first;
        return new QctekFrameAnchor(segment.StartUtc, index, seek);
    }

    /// <summary>
    /// 升冪關鍵影格清單裡第一格「ffmpeg 會從它開始，而且 QCC 的 gate 也認得比較晚」的索引；
    /// 沒有則回 null。
    /// </summary>
    /// <remarks>
    /// 只比較 <c>keyframeTime &gt; seekSeconds</c> 還不夠：QCC 的 gate 用小數點前的
    /// 「分*60+秒」比較（見型別備註），所以同一秒內晚 100 ms 的關鍵影格照樣只進 fallback。
    /// 關鍵影格數量是每分鐘幾格，線性掃描比再維護一份二分搜尋更不容易寫錯口徑。
    /// </remarks>
    private static int? FirstPreRollIndexAfter(
        IReadOnlyList<double> sorted,
        double value,
        DateTime segmentStartUtc,
        DateTime storedUtc)
    {
        var storedGate = GateSeconds(storedUtc);
        for (var i = 0; i < sorted.Count; i++)
        {
            var time = sorted[i];
            if (time <= value + Epsilon)
            {
                continue;
            }

            if (GateSeconds(segmentStartUtc.AddSeconds(time)) <= storedGate)
            {
                continue;
            }

            return i;
        }

        return null;
    }

    /// <summary>QCC gate 用的「分*60+秒」；它不讀小時，也不讀毫秒。</summary>
    private static int GateSeconds(DateTime utc) => utc.Minute * 60 + utc.Second;

    /// <summary>升冪清單裡「&gt; <paramref name="value"/>」的第一個索引；沒有則回 null。</summary>
    private static int? FirstIndexAfter(IReadOnlyList<double> sorted, double value)
    {
        var low = 0;
        var high = sorted.Count - 1;
        int? found = null;
        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (sorted[mid] > value + Epsilon)
            {
                found = mid;
                high = mid - 1;
            }
            else
            {
                low = mid + 1;
            }
        }

        return found;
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
