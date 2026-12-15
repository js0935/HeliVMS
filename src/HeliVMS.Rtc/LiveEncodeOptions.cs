using System.Globalization;

namespace HeliVMS.Rtc;

/// <summary>M244 即時串流的編碼參數（決定延遲與相容性的取捨）。</summary>
/// <param name="FrameRate">來源影格率；決定 RTP 時脈與 GOP 長度。</param>
/// <param name="BitrateKbps">視訊碼率（kbps）。</param>
/// <param name="GopSeconds">關鍵幀間隔秒數。</param>
public readonly record struct LiveEncodeOptions(int FrameRate, int BitrateKbps, double GopSeconds)
{
    /// <summary>預設值：720p30 / 2 Mbps / 1 秒 GOP。</summary>
    public static LiveEncodeOptions Default { get; } = new(30, 2000, 1.0);

    /// <summary>RTP 動態 payload type；必須與 SDP answer 廣告的一致。</summary>
    public const byte PayloadType = 96;

    /// <summary>
    /// 音訊 RTP 的動態 payload type。
    /// <para>
    /// 與視訊分開（96／97）是為了讓兩條 ingest 只收自己的封包：RTP muxer 一個輸出只能帶一條
    /// 串流，所以音訊是第二個輸出、第二個埠，而 <see cref="RtpIngest"/> 靠 payload type
    /// 過濾掉落到同一埠的別條串流（含 ffmpeg 的 RTCP）。兩條都用 96 就分不出來了。
    /// </para>
    /// </summary>
    public const byte AudioPayloadType = 97;

    /// <summary>音訊編碼器名稱（Opus，瀏覽器 WebRTC 唯一共通的音訊編碼）。</summary>
    public const string AudioEncoder = "libopus";

    /// <summary>音訊碼率（kbps）；語音 64k 在 Opus 已是透明等級，再高只是浪費頻寬。</summary>
    public const int AudioBitrateKbps = 64;

    /// <summary>
    /// 視訊編碼器名稱。
    /// <para>
    /// 刻意做成常數：啟動前的可用性探測（<see cref="FfmpegEncoderProbe"/>）要問的是
    /// <b>同一個</b>編碼器。兩邊各寫一次字串，就會在某次修改後變成「探測 libx265、
    /// 實際用 libx264」，症狀是缺 libx264 的部署照樣通過檢查。
    /// </para>
    /// </summary>
    public const string VideoEncoder = "libx264";

    /// <summary>
    /// 組出 ffmpeg 參數。
    /// <para>刻意做成純函式：這串參數決定了「低延遲」是否真的成立，屬於可驗證的契約，
    /// 不該埋在 <c>ProcessStartInfo</c> 裡靠人工 review。實測延遲與相容性都取決於它。</para>
    /// </summary>
    /// <param name="rtspUrl">攝影機 RTSP 位址（含帳密）。</param>
    /// <param name="rtpTarget">視訊 RTP 目標（loopback）。</param>
    /// <param name="audioTarget">
    /// 音訊 RTP 目標（loopback）；<c>null</c> 或空白＝這個頻道沒有麥克風，只輸出視訊。
    /// <para>
    /// 為什麼是呼叫端決定而不是這裡一律帶上：第二個輸出的 <c>-map 0:a:0</c> 在沒有音軌的
    /// 攝影機上會讓 ffmpeg 以「Output file does not contain any stream」整個結束——連畫面都
    /// 沒了。所以先由 <see cref="AudioPresenceProbe"/> 問過，沒有音軌就別開這個輸出。
    /// </para>
    /// </param>
    public IReadOnlyList<string> BuildArguments(string rtspUrl, string rtpTarget, string? audioTarget = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rtspUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(rtpTarget);

        // GOP 以影格數表示，並同時鎖住 keyint_min 與關閉 sc_threshold：
        // 沒有這三項，ffmpeg 會因場景切換插入額外關鍵幀，讓「最壞恢復時間」變成未知，
        // 而我們又不能靠瀏覽器的 PLI 救回（見 docs/milestones/M244-webrtc-live.md §7）。
        var gopFrames = Math.Max(1, (int)Math.Round(FrameRate * GopSeconds, MidpointRounding.AwayFromZero));

        var arguments = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
            // 與 SegmentRecorder 一致：走 TCP 夾帶，避免 UDP 遺失在真實網路下難以重連。
            "-rtsp_transport", "tcp",
            "-i", rtspUrl,
            // 第一個輸出純視訊：攝影機音軌編碼多樣，帶上會讓 Safari 相容性變複雜，
            // 音訊另外走第二個輸出（Opus）。
            "-an",
            "-c:v", VideoEncoder,
            "-preset", "veryfast",
            "-tune", "zerolatency",
            // baseline profile 不含 B 影格，這是「不做重排」的前提。
            "-profile:v", "baseline",
            "-pix_fmt", "yuv420p",
            "-b:v", $"{BitrateKbps}k",
            "-maxrate", $"{BitrateKbps}k",
            "-bufsize", $"{BitrateKbps}k",
            "-g", gopFrames.ToString(CultureInfo.InvariantCulture),
            "-keyint_min", gopFrames.ToString(CultureInfo.InvariantCulture),
            "-sc_threshold", "0",
            // ffmpeg 的 RTP 輸出 muxer 名字就叫 "rtp"（ffmpeg -muxers 顯示 "rtp  RTP output"）。
            //
            // 這裡曾經寫成 "rte"，而那個 muxer 根本不存在：ffmpeg 會以
            // "Requested output format 'rte' is not known" 拒絕啟動，於是每一路
            // publisher 都立刻掛掉，整個即時串流功能 100% 不能用——而且症狀看起來
            // 只是「攝影機連不上」。參見 tests/HeliVMS.Rtc.Tests/PublishPipelineTests.cs。
            "-f", "rtp",
            // H.264 over RTP 的負載型別；必須與 WhepPeer 宣告的 PT 一致。
            "-payload_type", PayloadType.ToString(CultureInfo.InvariantCulture),
            rtpTarget,
        };

        if (!string.IsNullOrWhiteSpace(audioTarget))
        {
            arguments.AddRange(BuildAudioOutputArguments(audioTarget));
        }

        return arguments;
    }

    /// <summary>
    /// 第二個輸出的參數：Opus over RTP（<see cref="AudioPayloadType"/>）。
    /// </summary>
    /// <remarks>
    /// 單獨公開是為了讓「真的 ffmpeg」的管線測試直接用同一份參數：測試自己再抄一份
    /// 選項清單時，正式碼改了測試不會跟著變，那條測試就只剩自我確認。
    /// <para>
    /// Opus 48 kHz 立體聲、20 ms 訊框、lowdelay：三個選項都是為了 WebRTC 的預設值——
    /// 瀏覽器的 opus 解碼器期待 20 ms 封包，而 lowdelay 讓編碼器不做前瞻（延遲少 5–10 ms）。
    /// </para>
    /// <para>
    /// <c>-vn</c> 與 <c>-map 0:a:0</c> 一起寫：只靠 -vn 時 ffmpeg 會自己挑「最佳音軌」，
    /// 而 <c>-map 0:a:0</c> 明確指出第一條音軌——攝影機有多條音軌時行為才固定。
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> BuildAudioOutputArguments(string audioTarget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioTarget);

        return
        [
            "-map", "0:a:0",
            "-vn",
            "-c:a", AudioEncoder,
            "-b:a", $"{AudioBitrateKbps}k",
            "-application", "lowdelay",
            "-frame_duration", "20",
            "-ar", "48000",
            "-ac", "2",
            "-f", "rtp",
            "-payload_type", AudioPayloadType.ToString(CultureInfo.InvariantCulture),
            audioTarget,
        ];
    }
}
