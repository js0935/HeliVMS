using System.Collections.Concurrent;
using System.Diagnostics;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;

namespace HeliVMS.Recording;

/// <summary>回放結束事件承載。</summary>
public sealed class PlaybackEndedEventArgs : EventArgs
{
    public PlaybackEndedEventArgs(SegmentRecord segment, bool completed)
    {
        Segment = segment;
        Completed = completed;
    }

    public SegmentRecord Segment { get; }

    /// <summary>是否正常播放到尾。</summary>
    public bool Completed { get; }
}

/// <summary>
/// 錄影回放（M3）：以 ffmpeg 自 fMP4 區段解碼 to BGR24 原始影格。
/// 支援從段內偏移起始、倍速（0.5×–8×，依目標速率跳/複用幀）與段結束通知。
/// </summary>
public sealed class PlaybackSession : IAsyncDisposable
{
    private readonly string _ffmpeg;
    private readonly string _ffprobe;
    private readonly IProcessFactory _processFactory;
    private readonly Func<string, StreamProbeInfo> _probe;
    private readonly Func<string, IReadOnlyList<double>> _frameTimes;
    private CancellationTokenSource? _cts;
    private IProcess? _process;
    private bool _disposed;

    public PlaybackSession(
        SegmentRecord segment,
        string? ffmpegPath = null,
        string? ffprobePath = null,
        IProcessFactory? processFactory = null,
        Func<string, StreamProbeInfo>? probe = null,
        Func<string, IReadOnlyList<double>>? frameTimes = null)
    {
        Segment = segment;
        _ffmpeg = ffmpegPath ?? FfmpegLocator.Ffmpeg;
        _ffprobe = ffprobePath ?? FfmpegLocator.Ffprobe;
        _processFactory = processFactory ?? new DefaultProcessFactory();
        _probe = probe ?? (path => StreamProbe.Probe(path, _ffprobe));
        _frameTimes = frameTimes ?? (path => FrameTimestamps.Read(path, _ffprobe));
    }

    // 探測結果快取：每次 PlayAsync 都跑一次 ffprobe 會讓每次跳轉多背一個行程啟動（數十至上百毫秒），
    // 直接吃掉「拖拽跳轉 < 300ms 出畫」的預算（§8.5 驗收）。以「檔案路徑 + 長度 + 最後寫入時間」為簽章，
    // 區段定稿後檔案不再變動即命中；仍在寫入的檔案簽章會變，自動重探。
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Mtime, StreamProbeInfo Info)> ProbeCache = new();

    public SegmentRecord Segment { get; }

    /// <summary>播放速率：0.5 / 1 / 2 / 4 / 8。</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>
    /// 解碼後縮到這個寬度（0＝保持原樣）。
    /// </summary>
    /// <remarks>
    /// 由多格回放依格子大小設定（見 <c>PlaybackWallBudget</c>）：一格只有幾百像素寬時，
    /// 照錄影的 1920 解碼等於每一格都在搬 6MB 原始影格只為了畫縮圖，
    /// 而 64 路時那條算術根本無解。超過來源寬度時不縮（不上採樣）。
    /// </remarks>
    public int DisplayWidth { get; set; }

    /// <summary>
    /// 顯示上限（0＝不限）：超過就丟棄（先讀進來才丟，管線永遠抽乾）。
    /// </summary>
    /// <remarks>
    /// 大格數時同時播放 64 條解碼行程，每一格的來源仍是 15–30fps；把每一格壓到 4–8fps
    /// 換來的是「所有格都有畫面」而不是「幾格很順、其他格黑掉」。
    /// </remarks>
    public int MaxFramesPerSecond { get; set; }

    /// <summary>解碼執行緒數（0＝由 ffmpeg 決定）。</summary>
    /// <remarks>
    /// 大量並行時必須限制：64 路各開 8 條執行緒＝512 條在 8 核心上打架，
    /// 總吞吐比每路 1–2 條還差，而且每一路的首張影格都變慢。
    /// </remarks>
    public int DecodeThreads { get; set; }

    /// <summary>
    /// 硬體解碼設定（<c>Settings → 硬體解碼</c>，與即時監看共用）；<c>null</c>／<c>off</c>＝軟解。
    /// </summary>
    /// <remarks>
    /// 64 路時這一項是關鍵：解碼成本移到 GPU 之後，CPU 才有餘裕同時維持錄影與即時監看。
    /// 與即時監看同一條原則——先問本機 ffmpeg 支不支援，不支援就不用；決策本體是
    /// <see cref="HardwareDecodePolicy"/>（<c>auto</c> 解析成明確的方法名，且只在這一格真的
    /// 縮尺寸解碼時啟用——原生尺寸時實測沒有好處）；而且**一次「帶了 -hwaccel 卻一幀都沒出」
    /// 就全域停用五分鐘**：64 格各自重試同一件壞事（驅動被佔用、GPU 不支援這個 profile）
    /// 只會讓操作員多等 64 次黑畫面。
    /// </remarks>
    public string? HwAccel { get; set; }

    /// <summary>
    /// 這一輪**實際下給 ffmpeg** 的硬體解碼方式（診斷用；<c>off</c>＝軟解、
    /// <c>off(cooldown)</c>＝本來要用但正在失敗後的冷卻期）。
    /// </summary>
    /// <remarks>
    /// 設定值與生效值不是同一件事：<see cref="HwAccel"/> 寫 <c>auto</c> 時，這一格可能是原生尺寸
    /// 的 H.264（政策判不值得）、也可能剛好在一次「帶了 -hwaccel 卻一幀都沒出」之後的五分鐘冷卻裡。
    /// 少了這個值，現場問「明明設了硬解，多路回放還是吃滿 CPU」只能靠猜；而日誌照設定值寫，
    /// 會與事實相反。與即時監看的 <c>RtspClient.HwAccelInUse</c> 同一個口徑。
    /// </remarks>
    public string? HwAccelInUse { get; private set; }

    /// <summary>
    /// 診斷欄位 <c>hw=</c> 的字樣：方法名／<c>off</c>／<c>off(cooldown)</c>。
    /// </summary>
    public static string HardwareDecodeToken(string? method, bool cooldownActive)
        => method ?? (cooldownActive ? "off(cooldown)" : "off");

    /// <summary>
    /// 只解關鍵影格（<c>-skip_frame nokey</c>）：大格數「總覽牆」用的模式。
    /// </summary>
    /// <remarks>
    /// 64 格時操作員要的是「每一格現在大概長什麼樣」，不是每一格的流暢播放——而解完整串
    /// 1080p 影格在 64 路同時是算不出來的（實測：軟解每格 1fps、硬解 2.5fps，而且 64 條行程
    /// 把錄影的 CPU 搶光）。只解關鍵影格（每個 GOP 一張，約 2–4 秒一張）的成本降到
    /// 1/GOP 以下，而且是**跳著解**：連 seek 都變快（不必解中間的 P/B 影格）。
    /// 代價是那幾格以「每幾秒換一張」的節奏更新——這正是 64 宮格該有的語意，
    /// 要看清細節就點那一格放大成單格（單格用原生解析度、完整帧率）。
    /// </remarks>
    public bool KeyframesOnly { get; set; }

    /// <summary>
    /// 多路對時：暫停讀取（＝凍結這一格的媒體位置）直到這個牆鐘時刻（UTC ticks，0＝沒有暫停）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 這是參考機「快的那幾格停下來等最慢的一格」的落地方式（見
    /// <see cref="PlaybackSyncPlanner.AlignmentHold"/>）。刻意做成<b>停止讀取</b>而不是丟棄影格：
    /// 不讀，ffmpeg 的輸出管線就會填滿並阻塞，行程停在原地，媒體位置跟著凍結；解凍之後管線裡
    /// 的下一張仍然是接在最後一張之後，<b>不掉格、不跳時間</b>。丟棄超前影格則相反——丟掉的是
    /// 中間的內容，解凍時畫面會往前跳一段，等於自己製造一次 seek。
    /// </para>
    /// <para>
    /// 停在「哪一個時刻」由對時迴圈每 150ms 重算（<c>PlaybackWindow.SyncPanes</c>），所以領先量
    /// 縮小時期限會跟著提前，不會過衝。
    /// </para>
    /// </remarks>
    private long _holdUntilUtcTicks;

    /// <summary>
    /// 要求這一格先不要顯示新影格，直到 <paramref name="deadlineUtc"/>。
    /// </summary>
    /// <remarks>
    /// 由多路對時迴圈設定：這一格比群組時刻（最慢的那一格）超前時，它先停下來等。
    /// 傳入過去或現在的時刻等同解除等待。
    /// </remarks>
    public void HoldUntil(DateTime deadlineUtc)
        => Interlocked.Exchange(ref _holdUntilUtcTicks, deadlineUtc.ToUniversalTime().Ticks);

    /// <summary>解除等待（停止、跳轉、改速率時呼叫：那時整組會重新對時）。</summary>
    public void ReleaseHold() => Interlocked.Exchange(ref _holdUntilUtcTicks, 0L);

    /// <summary>這一格現在是否正在等待（診斷用）。</summary>
    public bool IsHolding => Interlocked.Read(ref _holdUntilUtcTicks) > DateTime.UtcNow.Ticks;

    /// <summary>上一次「帶了硬體解碼卻一幀都沒出」之後，停用它的期限。</summary>
    private static DateTime _hwAccelDisabledUntil = DateTime.MinValue;

    /// <summary>硬體解碼失敗後的冷卻時間。</summary>
    private static readonly TimeSpan HwAccelCooldown = TimeSpan.FromMinutes(5);

    public bool IsPlaying { get; private set; }

    /// <summary>已播出幀數（供時間標記）。</summary>
    public long FrameIndex { get; private set; }

    /// <summary>已自管道讀入之總幀數（未節流，診斷用）。</summary>
    public int FramesRead { get; private set; }

    /// <summary>因顯示上限而丟棄的影格數（丟棄發生在讀取之後，管線永遠被抽乾）。</summary>
    public long FramesDropped { get; private set; }

    /// <summary>解碼出一幀（已依速率節奏）。</summary>
    public event EventHandler<VideoFrame>? FrameDecoded;

    /// <summary>區段播放結束（正常 or 異常）。</summary>
    public event EventHandler<PlaybackEndedEventArgs>? Ended;

    /// <summary>解碼錯誤（可忽略，僅供提示）。</summary>
    public event EventHandler<Exception>? PlaybackError;

    /// <summary>
    /// 回放解碼參數（純函式，只依檔案、段內起點與要播的長度組出引數）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 抽成純函式是為了讓選項相容性測試（<c>PlaybackDecodeArgumentsFfmpegTests</c>）能逐項問
    /// 實際安裝的 ffmpeg「這個選項你認得嗎」。ffmpeg 9.0 移除了 <c>-vsync</c>（9.0.2 會直接以
    /// <c>Unrecognized option 'vsync'</c> 結束且不輸出任何影格），本機 8.0 仍接受，所以這種回歸
    /// 在本機全綠、只有 CI 或現場才會炸。
    /// </para>
    /// <para>
    /// <paramref name="durationSeconds"/> ≤ 0 表示索引沒寫這段有多長：此時不給 <c>-t</c>，
    /// 讓 ffmpeg 播到檔尾。若照舊送 <c>-t 0</c>，ffmpeg 一幀都不輸出、行程正常結束，
    /// 播放器收到「播放完成」卻全黑——與解碼失敗在畫面上長得一模一樣。
    /// </para>
    /// <para>
    /// 每次都新建一份引數：<see cref="ProcessStartInfo.ArgumentList"/> 由呼叫端逐項填入，
    /// 純函式回新清單才不會有共享狀態。
    /// </para>
    /// </remarks>
    /// <param name="filePath">錄影檔路徑。</param>
    /// <param name="seekSeconds">段內起始偏移（<c>-ss</c>；輸入端快速跳轉）。</param>
    /// <param name="durationSeconds">播放長度上限；0＝播到檔尾（索引沒寫段長時）。</param>
    /// <param name="audioPort">
    /// 大於 0 時多掛一個 PCM 輸出到這個本機 UDP 埠（與即時監看共用同一份參數，見
    /// <see cref="AudioOutputArguments"/>）。只有檔案確實有音訊軌時才會傳入。
    /// </param>
    /// <param name="audioSampleRate">音訊輸出取樣率；須等於播放裝置協商出的值。</param>
    /// <param name="displayWidth">解碼後縮到這個寬度（0＝不縮）；見 <see cref="DisplayWidth"/>。</param>
    /// <param name="decodeThreads">解碼執行緒數（0＝由 ffmpeg 決定）；見 <see cref="DecodeThreads"/>。</param>
    /// <param name="sourceWidth">來源寬度（<paramref name="displayWidth"/> 有值時用來算高度）。</param>
    /// <param name="sourceHeight">來源高度。</param>
    /// <param name="hwAccel">硬體解碼方式（<c>null</c>＝軟解）；須置於 <c>-i</c> 之前。</param>
    /// <param name="keyframesOnly">只解關鍵影格（大格數總覽牆）；須置於 <c>-i</c> 之前。</param>
    public static IReadOnlyList<string> BuildDecodeArguments(
        string filePath,
        double seekSeconds,
        double durationSeconds,
        int audioPort = 0,
        int audioSampleRate = AudioStreamReceiver.DefaultSampleRate,
        int displayWidth = 0,
        int decodeThreads = 0,
        int sourceWidth = 0,
        int sourceHeight = 0,
        string? hwAccel = null,
        bool keyframesOnly = false)
    {
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
        };

        // 與即時監看同一條規則：-hwaccel 必須在 -i 之前（對解碼器生效）。
        if (!string.IsNullOrWhiteSpace(hwAccel))
        {
            args.Add("-hwaccel");
            args.Add(hwAccel);
        }

        // 同樣是解碼器選項，必須在 -i 之前：只解關鍵影格（大格數的總覽牆）。
        if (keyframesOnly)
        {
            args.Add("-skip_frame");
            args.Add("nokey");
        }

        // 多格回放的每一格在畫面上只有一兩百像素寬，連解環濾波器一起跳過（約 −15% 總 CPU）；
        // 只在「真的縮小」時才跳，單格與 1–4 格仍是完整解環（操作員放大看細節的那條路）。
        // 量測與完整理由在 VideoScaling.ShouldSkipLoopFilter。與 -skip_frame nokey 併用已驗過。
        if (VideoScaling.ShouldSkipLoopFilter(sourceWidth, displayWidth))
        {
            args.AddRange(VideoScaling.SkipLoopFilterArguments);
        }

        // 解碼執行緒數必須在 -i 之前（對解碼器生效）。大量並行時要限制：64 路各開 8 條執行緒
        // 就是 512 條在 8 核心上打架，總吞吐反而比每路 1 條差。
        if (decodeThreads > 0)
        {
            args.Add("-threads");
            args.Add(decodeThreads.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        args.Add("-ss");
        args.Add(seekSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        args.Add("-i");
        args.Add(filePath);

        if (durationSeconds > 0)
        {
            args.Add("-t");
            args.Add(durationSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // 多格回放的每一格在畫面上只有幾百（甚至一百多）像素寬，卻照 1920 解碼：
        // 解碼後的 6MB 原始影格要經過管線、複製、再寫進 WPF 點陣圖，全部只是為了畫縮圖。
        // 在解碼端就縮到顯示需要的寬度，管線與 UI 成本等比下降（64 路時是唯一可行的做法）。
        // -2 讓高度自動取偶數（yuv420p 需要）；呼叫端已確認來源比目標寬，這裡不上採樣。
        if (displayWidth > 0)
        {
            // 高度自己算（不用 -2 讓 ffmpeg 算）：解碼端吐出來的影格尺寸必須與這裡算的一模一樣，
            // 差一個像素就是每一張影格都錯位（畫面全黑或斜切）。算完取偶數（yuv420p 需要）。
            var height = ScaledHeight(displayWidth, sourceWidth, sourceHeight);
            args.Add("-vf");
            // 縮小濾鏡的字串（含 flags=area）只有一份：swscale 預設的 bicubic 在 3:1 以上的
            // 縮小要多花約 23% CPU 卻沒有換到品質（量測見 VideoScaling.DownscaleFilter）。
            args.Add(VideoScaling.DownscaleFilter(displayWidth, height));
        }

        args.AddRange(
        [
            "-f", "rawvideo",
            "-pix_fmt", "bgr24",
            // 不因時間戳重複或跳動而複製／丟棄影格（等同舊的 -vsync 0）。
            // 不可用 -vsync：ffmpeg 9.0 已移除該選項，9.0.2 會直接以 "Unrecognized option 'vsync'"
            // 結束且完全不輸出影格——CI（choco 安裝的 ffmpeg 9）上就是這樣「0 幀、日誌乾淨」，
            // 本機 8.0 仍接受，所以只有 CI 會炸。-fps_mode 自 5.1 起可用。
            "-fps_mode", "passthrough",
            "pipe:1",
        ]);

        // 回放的聲音與即時監看同一份參數：不佔新連線、不與 stdout 的 rawvideo 混流。
        if (audioPort > 0)
        {
            args.AddRange(AudioOutputArguments.Build(audioPort, audioSampleRate));
        }

        return args;
    }

    /// <summary>
    /// 縮放後的偶數高度（與 <see cref="BuildDecodeArguments"/> 送進 ffmpeg 的數字完全相同）。
    /// </summary>
    /// <remarks>
    /// 呼叫端要用它算影格大小：解碼端吐出來的尺寸與這裡算的必須一致，差一個像素就是每一張
    /// 影格都錯位（畫面全黑或斜切），而症狀在日誌上完全看不出來。來源尺寸未知時回 0
    /// （呼叫端就不縮放）。
    /// </remarks>
    public static int ScaledHeight(int displayWidth, int sourceWidth, int sourceHeight)
        // 口徑只有一份（<see cref="HeliVMS.Shared.VideoScaling"/>）：即時監看牆也用同一份，
        // 兩邊各算一次遲早差一個像素，而那個症狀是「畫面全黑或斜切、日誌乾淨」。
        => HeliVMS.Shared.VideoScaling.EvenHeight(displayWidth, sourceWidth, sourceHeight);

    /// <summary>
    /// 開始播放；<paramref name="seekSeconds"/> 為段內起始偏移。
    /// 播放為背景工作；結束以 <see cref="Ended"/> 事件通知。
    /// </summary>
    public async Task PlayAsync(double seekSeconds = 0, CancellationToken cancellationToken = default)
    {
        if (IsPlaying)
        {
            return;
        }

        if (!File.Exists(Segment.FilePath))
        {
            Ended?.Invoke(this, new PlaybackEndedEventArgs(Segment, false));
            return;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        FrameIndex = 0;

        try
        {
            var info = await Task.Run(() => ProbeCached(Segment.FilePath), cancellationToken);
            SourceHasAudio = info.AudioCodec is not null;
            await StreamFramesAsync(info, seekSeconds, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            Ended?.Invoke(this, new PlaybackEndedEventArgs(Segment, false));
        }
        catch (Exception ex)
        {
            PlaybackError?.Invoke(this, ex);
            Ended?.Invoke(this, new PlaybackEndedEventArgs(Segment, false));
        }
        finally
        {
            IsPlaying = false;
        }
    }

    /// <summary>停止目前播放。</summary>
    public void Stop()
    {
        _cts?.Cancel();
        KillProcess();
    }

    /// <summary>
    /// 現場收音要用的本機 UDP 埠（0＝不掛音訊輸出）。
    /// 埠在 <see cref="PlayAsync"/> 之前就要設好：參數是啟動 ffmpeg 時寫定的。
    /// </summary>
    public int AudioPort { get; set; }

    /// <summary>音訊輸出取樣率（須與裝置一致）。</summary>
    public int AudioSampleRate { get; set; } = AudioStreamReceiver.DefaultSampleRate;

    /// <summary>這一段檔案是否量到音訊軌（null＝還沒探測到）。</summary>
    public bool? SourceHasAudio { get; private set; }

    /// <summary>
    /// 每一格的呈現時刻（秒）的快取，簽章與 <see cref="ProbeCache"/> 相同。
    /// </summary>
    /// <remarks>
    /// 多路回放時四格同時開播，可能同一個檔案被四個 session 同時要求；用 <see cref="Lazy{T}"/>
    /// 讓同一份（路徑＋長度＋最後寫入時間）只跑一次 ffprobe，否則每格各噴一個行程。
    /// </remarks>
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Mtime, Lazy<IReadOnlyList<double>> Times)> TimesCache = new();

    /// <summary>關鍵影格時刻的快取，簽章與 <see cref="TimesCache"/> 相同。</summary>
    private static readonly ConcurrentDictionary<string, (long Length, DateTime Mtime, Lazy<IReadOnlyList<double>> Times)> KeyframeTimesCache = new();

    /// <summary>
    /// 檔案的封包時間戳（秒），與解碼路徑共用同一份快取。
    /// </summary>
    /// <remarks>
    /// 逐幀要踩真的相鄰兩格（見 <see cref="PlaybackFrameTiming.IndexAtOrBefore"/>）：名目 15fps
    /// 實送 12.5fps 的檔案上固定 1/15 秒會落在同一格，按了像沒反應。讀不到時回空清單，
    /// 呼叫端退回固定步長。
    /// </remarks>
    public static IReadOnlyList<double> FrameTimes(string path)
        => TimesCached(TimesCache, path, path2 => FrameTimestamps.Read(path2));

    /// <summary>
    /// 檔案關鍵影格的封包時刻（秒，升冪），快取簽章與 <see cref="FrameTimes"/> 相同。
    /// </summary>
    /// <remarks>
    /// <para>
    /// QCC 遠端回放跳轉時要知道「<c>-ss</c> 實際從哪一格開始」：ffmpeg 的輸入端快轉
    /// 落在落點前最後一個關鍵影格，FRAM 時戳必須以那一格的檔案時間起算（見
    /// <c>HeliVMS.Qctek.Live.QctekFrameAnchor</c>）。少了它，跳轉後每一格都比真實錄影
    /// 時刻晚最多一個 GOP，而第一格恰好等於跳轉目標——QCC 的預捲需要「更早的一格」
    /// 才會啟動，畫面因此全黑且兩邊日誌只有 <c>access_remote.cpp(L:75)</c>。
    /// </para>
    /// <para>
    /// 讀不到（ffprobe 不在、檔案正在寫、沒有影片軌）回空清單，呼叫端退回舊口徑；
    /// 探測失敗不該讓回放開不起來。
    /// </para>
    /// </remarks>
    public static IReadOnlyList<double> KeyframeTimes(string path)
        => TimesCached(KeyframeTimesCache, path, KeyframeTimesOf);

    private static IReadOnlyList<double> KeyframeTimesOf(string path)
    {
        var rows = KeyframeProbe.Probe(path);
        if (rows.Count == 0)
        {
            return [];
        }

        var times = new List<double>(rows.Count);
        foreach (var row in rows)
        {
            times.Add(row.TimeSec);
        }

        return times;
    }

    /// <summary>
    /// 讀檔案的封包時間戳（快取）；探測委派可在測試注入。
    /// 讀不到（ffprobe 失敗、檔案不存在）回空清單，呼叫端退回固定幀率節奏。
    /// </summary>
    private static IReadOnlyList<double> TimesCached(
        ConcurrentDictionary<string, (long Length, DateTime Mtime, Lazy<IReadOnlyList<double>> Times)> cache,
        string path,
        Func<string, IReadOnlyList<double>> read)
    {
        long length;
        DateTime mtime;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                // 檔案不在＝沒有任何時間戳可讀，不必白跑一個 ffprobe（PlayAsync 會立刻回報未完成）。
                return [];
            }

            length = file.Length;
            mtime = file.LastWriteTimeUtc;
        }
        catch (Exception)
        {
            return read(path);
        }

        if (cache.TryGetValue(path, out var hit) && hit.Length == length && hit.Mtime == mtime)
        {
            return hit.Times.Value;
        }

        var times = new Lazy<IReadOnlyList<double>>(() => read(path));
        if (cache.Count > 4096)
        {
            // 對齊 ProbeCache 的上限策略：檔案不會無限多，但長跑的機器會換代。
            cache.Clear();
        }

        cache[path] = (length, mtime, times);
        return times.Value;
    }

    /// <summary>解碼路徑用的時間戳（走這個 session 的探測委派）。</summary>
    private IReadOnlyList<double> TimesCached(string path) => TimesCached(TimesCache, path, _frameTimes);

    /// <summary>
    /// 以檔案簽章快取 ffprobe 結果（見 <see cref="ProbeCache"/> 說明）。
    /// 檔案不存在或無法取得資訊時退回直接探測——快取永不改變「探不到就是探不到」的結果語意。
    /// </summary>
    private StreamProbeInfo ProbeCached(string path)
    {
        long length;
        DateTime mtime;
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                return _probe(path);
            }

            length = file.Length;
            mtime = file.LastWriteTimeUtc;
        }
        catch (Exception)
        {
            return _probe(path);
        }

        if (ProbeCache.TryGetValue(path, out var hit) && hit.Length == length && hit.Mtime == mtime)
        {
            return hit.Info;
        }

        var info = _probe(path);
        if (ProbeCache.Count > 4096)
        {
            ProbeCache.Clear();
        }

        ProbeCache[path] = (length, mtime, info);
        return info;
    }

    private async Task StreamFramesAsync(StreamProbeInfo info, double seekSeconds, CancellationToken token)
    {
        // 索引沒寫段長（DurationSec 為 null／0）時不能當成「剩 0 秒」：舊寫法會直接回報
        // 播放完成，播放器全黑、日誌乾淨，操作員只看到「這段壞了」。改成不給 -t 播到檔尾。
        var duration = Segment.DurationSec ?? 0;
        var remaining = duration - seekSeconds;
        if (duration > 0 && remaining <= 0.1)
        {
            Ended?.Invoke(this, new PlaybackEndedEventArgs(Segment, true));
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpeg,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // 有音訊軌才掛：舊錄影（或當初沒開音訊的攝影機）的檔案沒有音訊串流，
        // 對它下 `-map 0:a:0` 會讓 ffmpeg 直接失敗，連畫面都沒有。
        var audioPort = AudioOutputArguments.ResolvePort(AudioPort, info.AudioCodec is not null);

        // 只有來源真的比目標寬才縮：比來源還寬的 scale 會放大（更貴、更糊），而且
        // 解析度小的舊錄影（或子碼流錄影）本來就不需要縮。
        var displayWidth = DisplayWidth > 0 && info.Width > DisplayWidth ? DisplayWidth : 0;

        // 硬體解碼：先問本機 ffmpeg 支不支援（不支援就不用），避開前次失敗的冷卻期，
        // 並由政策決定要不要、用哪一個（auto 在這一輪真的縮尺寸、或編碼格式在原生尺寸
        // 也划算時才啟用）。回放與即時監看共用同一份政策，輸入也必須一致：少了 info.VideoCodec，
        // 單格回放 HEVC 錄影會一律軟解，與即時監看的 CPU 差 12–45%，而兩邊畫面都正常。
        var hwAccelCooldown = DateTime.UtcNow < _hwAccelDisabledUntil;
        var hwAccel = hwAccelCooldown
            ? null
            : HardwareDecodePolicy.Resolve(
                HwAccel,
                FfmpegHwAccel.ProbeCached(_ffmpeg, TimeSpan.FromSeconds(5)),
                displayWidth > 0,
                info.VideoCodec);

        // 診斷寫的是這一輪真的生效的方式（設定值另外記在 HwAccel）。
        HwAccelInUse = HardwareDecodeToken(hwAccel, hwAccelCooldown);

        foreach (var arg in BuildDecodeArguments(
            Segment.FilePath, seekSeconds, remaining, audioPort, AudioSampleRate,
            displayWidth, DecodeThreads, info.Width, info.Height, hwAccel, KeyframesOnly))
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = _processFactory.Start(psi);
        _process = proc;
        IsPlaying = true;

        var stream = proc.StandardOutput.BaseStream;

        // 同時抽乾 stderr：管線填滿會讓 ffmpeg 阻塞，而且失敗原因（例如「Unrecognized option」）
        // 只在這裡，是診斷「0 幀、日誌乾淨」的唯一線索。
        var stderr = proc.StandardError.ReadToEndAsync();

        // 縮放後每一格的影格尺寸＝送進 ffmpeg 的那組數字（見 ScaledHeight 的說明）。
        var width = displayWidth > 0 ? displayWidth : info.Width;
        var height = displayWidth > 0 ? ScaledHeight(displayWidth, info.Width, info.Height) : info.Height;
        var frameSize = width * height * 3;
        var buffer = new byte[frameSize];
        var gate = new FrameRateGate();
        double lastDecisionMs = 0;
        var fps = info.Fps > 0 ? info.Fps : 25;
        var sw = Stopwatch.StartNew();

        // 這一輪的時間基準：檔案自己的封包時間戳（見 FrameTimestamps）。讀不到時退回
        // 「影格序號 ÷ 名目幀率」的舊節奏，回放照播不誤。
        var times = TimesCached(Segment.FilePath);
        var startIndex = PlaybackFrameTiming.StartIndex(times, seekSeconds);
        var fallbackStepMs = 1000.0 / fps;
        double scheduledMs = 0;
        long emitted = 0;
        long lastContentMs = 0;

        // 落後上限（毫秒）：排程落後超過這個量就放棄追趕，避免長時間停頓（例如磁碟卡住）
        // 之後以爆量補送吃光 CPU／畫格塞爆 UI 執行緒。
        const long MaxCatchUpLagMs = 250;

        try
        {
            while (!token.IsCancellationRequested)
            {
                // 多路對時：比群組時刻（最慢的那一格）超前時先停下來等——不讀取＝媒體位置凍結
                // （見 _holdUntilUtcTicks）。睡一小段就重新評估，對時迴圈隨時可以縮短或解除。
                var holdUntil = Interlocked.Read(ref _holdUntilUtcTicks);
                if (holdUntil != 0)
                {
                    var nowTicks = DateTime.UtcNow.Ticks;
                    if (holdUntil > nowTicks)
                    {
                        var waitMs = (int)Math.Ceiling(new TimeSpan(holdUntil - nowTicks).TotalMilliseconds);
                        await Task.Delay(Math.Clamp(waitMs, 1, 50), token);
                        continue;
                    }

                    // 解凍：把節奏錨點重設到當下（「時鐘位移」），否則等待期間累積的排程落後
                    // 會被後續影格連續補送，畫面在解凍瞬間快轉一段。
                    Interlocked.Exchange(ref _holdUntilUtcTicks, 0L);
                    scheduledMs = sw.Elapsed.TotalMilliseconds;
                }

                var offset = 0;
                while (offset < frameSize)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(offset, frameSize - offset), token);
                    if (read == 0)
                    {
                        break;
                    }

                    offset += read;
                }

                if (offset < frameSize)
                {
                    break;
                }

                FramesRead++;

                // 顯示上限：讀進來才丟（管線永遠抽乾，時間軸不會愈拖愈舊）。與即時監看同一套
                // 令牌桶：攝影機錄下來的影格也不是等間距的，嚴格等間距會吃掉每一批的第二張。
                var decisionMs = sw.Elapsed.TotalMilliseconds;
                // 上限是「每秒畫幾張」的絕對值（牆鐘），不隨倍速放大：它的用途是保護 UI，
                // 而每一張的繪製成本與倍速無關。大格數時操作員要的是「每一格都有畫面」，
                // 不是「幾格很順、其他格黑掉」。
                if (!gate.Admit(TimeSpan.FromMilliseconds(decisionMs - lastDecisionMs), MaxFramesPerSecond))
                {
                    FramesDropped++;
                    lastDecisionMs = decisionMs;
                    continue;
                }

                lastDecisionMs = decisionMs;

                var currentSpeed = Speed;
                if (currentSpeed <= 0)
                {
                    currentSpeed = 1;
                }

                // 這一格的內容時刻＝檔案自己的時間戳（毫秒，相對起播點）。固定幀率的舊算法
                // （影格序號 ÷ 名目幀率）在送格速率會變的相機上會讓每一格都比實際早到，
                // 多路回放的各格因此以不同速率前進、OSD 時刻也跟著失真——見 FrameTimestamps。
                var contentMs = PlaybackFrameTiming.ContentMs(
                    times,
                    startIndex,
                    emitted,
                    lastContentMs,
                    fallbackStepMs);

                var nowMs = sw.Elapsed.TotalMilliseconds;
                if (emitted == 0)
                {
                    scheduledMs = nowMs;
                }
                else
                {
                    // 依「排定時刻」累加（＝上一格到這一格的內容時間差 ÷ 倍速），落後時靠後續
                    // 影格連續補送（catch-up），而不是把錨點重設到當下。舊寫法 Math.Max(nextEmitAt, now)
                    // 一旦 Delay 粒度（Windows 上約 15.6ms）超過影格間隔，每格都會被量化並重新落後，
                    // 永遠追不上：16× 實測只有約 2.5×（10 秒素材花 4 秒）。排定時刻用 double 累加，
                    // 不把量化誤差帶進下一格。
                    scheduledMs += (contentMs - lastContentMs) / currentSpeed;
                    if (nowMs < scheduledMs)
                    {
                        await Task.Delay((int)Math.Ceiling(scheduledMs - nowMs), token);
                    }
                }

                var afterEmitMs = sw.Elapsed.TotalMilliseconds;
                if (afterEmitMs - scheduledMs > MaxCatchUpLagMs)
                {
                    scheduledMs = afterEmitMs - MaxCatchUpLagMs;
                }

                FrameIndex++;
                emitted++;
                lastContentMs = contentMs;
                FrameDecoded?.Invoke(this, new VideoFrame
                {
                    // 縮放後的尺寸（不是探測到的來源尺寸）：宣告錯一級，UI 就會用錯的行距
                    // 複製整張圖——畫面全黑或斜切，而日誌乾淨。
                    Width = width,
                    Height = height,
                    Pixels = (byte[])buffer.Clone(),
                    TimestampUtc = Segment.StartUtc.AddSeconds(seekSeconds + (contentMs / 1000.0)),
                    PtsMs = contentMs,
                });
            }
        }
        finally
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // 進程已結束
            }

            IsPlaying = false;
        }

        // ffmpeg 非零結束＝解碼失敗（參數不支援、檔案毀損、解碼器缺失）。舊寫法把「一個影格都
        // 沒解出」當成播放完成：播放器收到 Ended(completed: true)、畫面全黑、日誌乾淨，正是
        // ffmpeg 9 移除 -vsync 後在 CI 上的樣子（3 條驗收全 0 幀卻沒有半點錯誤訊息）。
        // 取消（Stop／換段）不走這裡，是由上面的 OperationCanceledException 直接結束。
        if (!token.IsCancellationRequested && proc.HasExited && proc.ExitCode != 0)
        {
            var detail = TryRead(stderr);
            PlaybackError?.Invoke(
                this,
                new InvalidOperationException($"ffmpeg 解碼失敗（結束碼 {proc.ExitCode}）：{detail}"));
            Ended?.Invoke(this, new PlaybackEndedEventArgs(Segment, false));
            return;
        }

        // 帶了硬體解碼卻一幀都沒出＝這個加速方式在本機不可用（驅動被佔用、GPU 不支援這個
        // profile）：全域停用一段冷卻時間，讓後續每一格（64 路時是其他 63 格）直接走軟解，
        // 而不是各自再撞一次同樣的牆。
        if (hwAccel is not null && FrameIndex == 0)
        {
            _hwAccelDisabledUntil = DateTime.UtcNow + HwAccelCooldown;
        }

        // 取消也可能從「讀取迴圈的上緣」離開（讀取還沒開始就被停止）：那時它不是播完，
        // 回報 completed: true 會讓 PlaybackWindow 把「停止」記成「已播畢」，按播放變成從段首重播。
        Ended?.Invoke(this, new PlaybackEndedEventArgs(Segment, !token.IsCancellationRequested));
    }

    /// <summary>取出已完成之 stderr 文字（未結束或已釋放時回空字串）。</summary>
    private static string TryRead(Task<string> stderr)
    {
        try
        {
            if (!stderr.IsCompleted)
            {
                _ = stderr.Wait(TimeSpan.FromSeconds(1));
            }

            return stderr.IsCompletedSuccessfully ? stderr.Result.Trim() : string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private void KillProcess()
    {
        lock (_gate)
        {
            if (_process is not null)
            {
                try
                {
                    if (!_process.HasExited)
                    {
                        _process.Kill();
                    }
                }
                catch (InvalidOperationException)
                {
                    // 已結束
                }

                _process = null;
            }
        }
    }

    private readonly object _gate = new();

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _cts?.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
        await Task.CompletedTask;
    }
}