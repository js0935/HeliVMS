namespace HeliVMS.Qctek.Live;

/// <summary>
/// 一路影像來源的 ffmpeg 引數（純函式：輸入來源字串，輸出完整的引數清單）。
/// </summary>
/// <remarks>
/// <para>
/// 抽成純函式只為了讓「<c>-re</c> 在不在、在不在 <c>-i</c> 之前」這種順序
/// 有行為測試可釘——即時影像與遠端回放共用同一份引數，兩邊的差別只有「來源是
/// 網路串流還是磁碟上的錄影檔」。實際啟動行程與 stderr 記錄留在 App 端
/// （<c>QctekLiveStreamSource</c>）。
/// </para>
/// <para>
/// <b>檔案來源一定要 <c>-re</c></b>：少了它 ffmpeg 會用磁碟的速度把整段 mp4 灌進
/// stdout，QCC 的回放進度條瞬間跑到尾端、畫面跳格；而且它必須是<b>輸入選項</b>，
/// 也就是排在 <c>-i</c> 之前——排到後面 ffmpeg 會以「cannot be applied to output」
/// 直接結束，症狀變成「回放連得上但沒有畫面」。
/// </para>
/// <para>
/// 網路串流（RTSP／HTTP 等）不加 <c>-re</c>：那些來源本身就是即時速率，
/// 再加一次只會多一層節流。
/// </para>
/// <para>
/// <b>錄影檔的位元流濾鏡一定要帶 <c>h264_mp4toannexb</c>，而且在 <c>dump_extra</c> 之前。</b>
/// mp4／fMP4 的 H.264 是 AVCC（長度前綴）封裝，ffmpeg 對 <c>-f h264</c> 會自動插入
/// <c>h264_mp4toannexb</c> 轉成 Annex-B——<b>但只要操作員自己指定了 <c>-bsf:v</c>，那個自動插入就
/// 不會發生</b>。實測（本機 ffmpeg 8.0.1，mp4 與 fMP4 皆同）：只寫 <c>dump_extra</c> 時
/// ffmpeg 立刻以 <c>Invalid data found when processing input</c> 結束、stdout 零位元組，
/// 症狀與其他「連得上但沒畫面」的故障一模一樣，而 QCC 端與伺服器端日誌都只有這一行。
/// 加上 <c>h264_mp4toannexb</c> 後輸出才以 start code 開頭並帶著 SPS/PPS。
/// 即時影像（RTSP）不能加：那裡的封包本來就是 Annex-B，再轉一次會把 NAL 弄壞。
/// </para>
/// <para>
/// <b>只有 H.264 來源能 <c>-c:v copy</c></b>：QCC 的影像輸出固定是 <c>-f h264</c>，
/// 對 MJPEG／MPEG-4 之類的來源下 <c>copy</c>，ffmpeg 會在寫 header 時以
/// 「h264 muxer supports only codec h264 for type video」直接結束，stdout 零位元組。
/// 現場症狀是該頻道一直重連、CMS 只看到狀態幀沒有畫面，兩端日誌都只有那一行。
/// 呼叫端用 <see cref="CanRemux"/> 判定：<see langword="true"/> 維持原本零成本 remux；
/// 其餘編碼即時轉成 H.264（<see cref="TranscodeVideoArguments"/>）。
/// </para>
/// </remarks>
public static class QctekSourceArguments
{
    /// <summary>
    /// 落點大於這個秒數才會加 <c>-ss</c>。小於它的偏移交給上層逐格前進就好——
    /// 一個 <c>-ss</c> 就是一次 demuxer 索引尋找，而且會把輸出起點吸附到前一個關鍵影格，
    /// 只為了幾百毫秒換一次跳轉並不划算。<see cref="QctekFrameAnchor"/> 用同一個門檻，
    /// 兩邊不一致時「有跳轉但時戳當成沒跳轉」會讓整段時刻平移。
    /// </summary>
    public const double SeekThresholdSeconds = 0.5;

    /// <summary>組出 <c>-f h264</c> 輸出到 stdout 的完整 ffmpeg 引數。</summary>
    /// <param name="source">RTSP／HTTP 位址或錄影檔路徑。</param>
    /// <param name="audioPort">
    /// 已綁定的本機 UDP 埠；大於 0 時在影像輸出<b>之後</b>追加一個 µ-law 音訊輸出
    /// （<see cref="QctekAudioArguments.Build"/>）。0＝只有影像（既有行為）。
    /// </param>
    /// <param name="videoCodec">
    /// ffprobe 探測到的 <c>codec_name</c>。<see cref="CanRemux"/> 為真（含 <see langword="null"/>／
    /// 空字串＝沒探測到）時維持 <c>-c:v copy</c>；其餘編碼（例如 MJPEG）即時轉碼成 H.264，
    /// 否則 <c>h264</c> muxer 會直接結束，該頻道只會送狀態幀沒有畫面（見型別說明）。
    /// </param>
    /// <param name="seekSeconds">
    /// 段內起始偏移（秒）。呼叫端是 <see cref="QctekPlaybackSession"/>：它先用
    /// <see cref="QctekFrameAnchor"/> 把 SEEKFILE 落點前移到「之後的第一個關鍵影格」再傳進來，
    /// 因為 QCC 只有在第一格嚴格晚於 stored 時刻時才會 pre-roll 啟動。大於 0.5 時在 <c>-i</c>
    /// 之前加 <c>-ss</c>（輸入端索引快轉）。<b>一定要排在 <c>-i</c> 之前</b>——
    /// 放後面是輸出選項，ffmpeg 會直接拒絕；而且沒有它，跳轉要靠上層一格一格解碼跳過，
    /// <c>-re</c> 把那個跳等於即時長度（實測 2026-11-28：SEEK 2477 秒等了 4.7 分鐘才有
    /// 第一格，QCC 早就放棄了）。
    /// </param>
    /// <param name="maxHeight">
    /// 輸出影像的最大高度（像素）；0＝不縮小（維持 <c>-c:v copy</c> 或原本的轉碼判定）。
    /// 大於 0 時一律縮小轉碼（見 <see cref="ScaleFilter"/> 與 QCC 多分割回放的解碼預算）。
    /// </param>
    public static IReadOnlyList<string> Build(
        string source,
        int audioPort = 0,
        string? videoCodec = null,
        double seekSeconds = 0,
        int maxHeight = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentOutOfRangeException.ThrowIfNegative(audioPort);
        ArgumentOutOfRangeException.ThrowIfNegative(seekSeconds);
        ArgumentOutOfRangeException.ThrowIfNegative(maxHeight);

        var live = IsLiveSource(source);
        var remux = CanRemux(videoCodec);
        var arguments = new List<string>
        {
            "-loglevel",
            "error",
        };

        if (live)
        {
            if (source.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ||
                source.StartsWith("rtsps://", StringComparison.OrdinalIgnoreCase))
            {
                // RTSP 專用 demuxer 選項：對檔案來源會「Option not found」（與取影同一規則）。
                arguments.Add("-rtsp_transport");
                arguments.Add("tcp");
            }
        }
        else
        {
            if (seekSeconds >= SeekThresholdSeconds)
            {
                // 輸入端快轉：-ss 在 -i 之前是 demuxer 索引尋找（keyframe 對齊），
                // 上層的 frame-time 快轉只剩不到一個 GOP 的殘餘。
                arguments.Add("-ss");
                arguments.Add(seekSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            // 檔案來源：依時間戳的速率讀，不要用磁碟速度一次倒完（見型別說明）。
            // pull 協定下 QCC 的 READFILE 決定節奏；-re 同時也是記憶體的擋土牆
            // （ffmpeg 輸出管線 64KB 滿了就會阻塞，佇列不會無上限）。
            //
            // 縮小轉碼時<b>不能</b>加 -re：-ss 之後 ffmpeg 要從前一個關鍵影格解到落點
            // （本機 GOP 8 秒，落點在 GOP 中間），-re 會把那段「丟棄影格」也按即時速度
            // 等——實測（2026-12-16，merged-090005708.mp4 落點 1718.420s）首格
            // 8.6 秒才出來，拿掉 -re 是 0.39 秒。QCC 等不到首格就是黑格或直接關線。
            // 沒有 -re 也不會倒太多：伺服器只在 QCC 送 READFILE 時才讀 stdout，
            // 管線滿了 ffmpeg 自己會停（64KB ≈ 21 格 360p ≈ 1.4 秒）。
            if (maxHeight == 0)
            {
                arguments.Add("-re");
            }
            else
            {
                // 解碼器層的省工：跳過去塊濾波（deblocking）。縮小轉碼的瓶頸是 1080p
                // 解碼（這台 i5-1035G1 十路同時只剩 12 幀/秒/格），跳過迴圈濾波實測
                // 由 14.2 → 15.9 幀/秒/格（2026-12-17 十路並行），畫面在 288p 幾乎看不出差別。
                arguments.Add("-skip_loop_filter");
                arguments.Add("all");
            }
        }

        arguments.Add("-i");
        arguments.Add(source);
        arguments.Add("-an");              // CMS 端只要視訊
        if (maxHeight > 0)
        {
            // 舊 CMS（QCC）一次解十幾格：1080p 在它那邊是 28.7 ms/幀，十格就是 3.5 幀/秒
            // （實測 2026-12-16 多分割回放平均 2.8 幀/秒、每 10 秒卡 45 秒）。把解碼成本
            // 搬回伺服器（ffmpeg 多執行緒、1080p→360p 約 150 幀/秒／行程）並把畫面縮小，
            // QCC 每格只剩 640×360（3.5 ms/幀）——成本與畫面大小成正比，這是唯一能讓
            // 十格同時順跑的槓桿。
            arguments.Add("-vf");
            arguments.Add(ScaleFilter(maxHeight));
            arguments.AddRange(TranscodeVideoArguments);
        }
        else if (remux)
        {
            arguments.Add("-c:v");
            arguments.Add("copy");         // H.264 純 remux，不解碼、不花 CPU
        }
        else
        {
            // 非 H.264 來源（MJPEG 等）：QCC 只收 Annex-B H.264，必須即時轉碼。
            // libx264 的 raw h264 輸出本來就在每個 IDR 前寫 SPS/PPS，dump_extra 再補一層
            // 以確保 QCC 的 block1 判準永遠成立（實測兩者輸出位元組相同，留著是保險）。
            arguments.AddRange(TranscodeVideoArguments);
        }

        arguments.Add("-bsf:v");
        arguments.Add(live
            ? "dump_extra"                    // 關鍵影格前補 SPS/PPS（QCC 以 block1 判關鍵影格）
            : "h264_mp4toannexb,dump_extra"); // 檔案是 AVCC：先轉 Annex-B 再補參數集（見型別說明）
        arguments.Add("-f");
        arguments.Add("h264");
        arguments.Add("-");                // stdout

        if (audioPort > 0)
        {
            // 第二個輸出路徑：`-an` 只屬於前一個輸出（ffmpeg 的選項是「下一個輸出」的），
            // 所以影像仍舊沒有音軌，音訊只從這一個 udp:// 出去。
            foreach (var argument in QctekAudioArguments.Build(audioPort))
            {
                arguments.Add(argument);
            }
        }

        return arguments;
    }

    /// <summary>
    /// 影像編碼能不能直接 <c>-c:v copy</c> 餵給 <c>-f h264</c>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只有 H.264 可以：<c>h264</c> 是 ffprobe 的 <c>codec_name</c>，<c>avc1</c>／
    /// <c>avc3</c> 是 MP4 的 codec tag（有些探測路徑會回 tag）。白名單而不是黑名單：
    /// 清單外的編碼一律轉碼，轉錯只是多花 CPU，漏判則是整個頻道黑屏。
    /// </para>
    /// <para>
    /// <b>沒探測到（<see langword="null"/>／空字串）當作可以</b>：探測失敗（ffprobe 不在、
    /// 攝影機忙線、逾時）時讓原本正常的 H.264 攝影機突然開始吃 CPU 轉碼是更大的 regression；
    /// 代價是 MJPEG 來源在探測失敗時仍送不出畫面，但那是單一頻道而不是全部。
    /// </para>
    /// </remarks>
    public static bool CanRemux(string? videoCodec) =>
        string.IsNullOrWhiteSpace(videoCodec) || RemuxableCodecs.Contains(videoCodec);

    /// <summary>非 H.264 來源轉成 QCC 可收的 H.264 Annex-B 所需的影片編碼引數。</summary>
    /// <remarks>
    /// <para>
    /// <c>ultrafast</c>＋無 B 框：一台 NVR 同時解十幾路，轉碼不能把畫面拖慢；畫質在此
    /// 不是重點（相容層的目標是讓舊 CMS 有畫面，不是取代主流錄影）。
    /// </para>
    /// <para>
    /// <c>-g 15</c> 讓關鍵影格間隔約一秒：QCC 只能從關鍵影格開始解，GOP 太長時它會
    /// 等完整一個 GOP 才出畫面（現場感受就是「開流後十幾秒都黑著」）。
    /// </para>
    /// </remarks>
    private static readonly string[] TranscodeVideoArguments =
    [
        "-c:v", "libx264",
        "-preset", "ultrafast",
        "-profile:v", "baseline",   // 無 CABAC／B 框：舊解碼器（QCC）每幀的算術最省
        "-bf", "0",
        "-pix_fmt", "yuv420p",
        "-g", "15",
    ];

    /// <summary>
    /// 把輸出高度限制在 <paramref name="maxHeight"/> 以內的縮放濾鏡（寬度依比例、取偶數）。
    /// </summary>
    /// <remarks>
    /// <c>min(ih,H)</c> 而不是固定 <c>H</c>：比 H 小的來源（sub stream 320×240）不放大，
    /// 放大只會多花位元與解碼又不增加資訊。濾鏡圖裡 <c>,</c> 是濾鏡分隔符，所以
    /// <c>min()</c> 的逗號必須以反斜線跳脫（<c>\,</c>）——引數走 ArgumentList，
    /// 沒有 shell 會幫忙吃掉引號，這一點在 ffmpeg 8.0.1 實測過（兩種寫法都可用，
    /// 反斜線寫法不依賴 shell 引號規則）。
    /// </remarks>
    public static string ScaleFilter(int maxHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHeight, 1);
        return $"scale=-2:min(ih\\,{maxHeight})";
    }

    private static readonly HashSet<string> RemuxableCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "h264",
        "avc1",
        "avc3",
    };

    /// <summary>
    /// 來源是否為「本身即時」的網路串流（不加 <c>-re</c>）。看不懂的來源字串一律
    /// 當檔案處理——多一層節流只會讓它變慢，少一層則會讓回放全速灌幀。
    /// </summary>
    public static bool IsLiveSource(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        foreach (var scheme in LiveSchemes)
        {
            if (source.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>ffmpeg 會自己掌握速率的來源協定。</summary>
    private static readonly string[] LiveSchemes =
    [
        "rtsp://",
        "rtsps://",
        "http://",
        "https://",
        "rtmp://",
        "rtmps://",
        "udp://",
        "tcp://",
        "srt://",
    ];
}
