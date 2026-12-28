using System.Net.Sockets;
using System.Text;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Live;

/// <summary>回放通道結束的原因：決定同一條連線要關閉還是回到 NEMO 命令模式。</summary>
public enum QctekPlaybackEnd
{
    /// <summary>對端關閉或連線失敗（含呼叫端關閉串流的取消）：連線直接結束。</summary>
    PeerClosed = 0,

    /// <summary>
    /// 收到 <c>CLOSEFILE</c>，且已回覆 <c>"OK \0"</c>：同一條連線要回到 NEMO 命令模式。
    /// </summary>
    /// <remarks>
    /// 真機的「檔案模式」是同一條 NEMO 連線上的一個狀態，不是另一條連線：收檔之後
    /// QCC 會在這條連線上接著送 CATALOG／OPENSECOND（換日期、換頻道）。我們舊版在
    /// 交棒後直接關線，QCC 那一格就得重新連線；而它送出的收檔命令若沒有人回覆，
    /// 那一條連線之後不會再出現任何命令（實測 16 筆「CLOSEFILE（未知命令，不回應）」）。
    /// </remarks>
    CloseFile = 1,
}

/// <summary>
/// <see cref="QctekPlaybackSession.RunSync"/> 的結果。
/// </summary>
/// <param name="End">回放通道結束的原因（決定連線要關閉還是回到命令模式）。</param>
/// <param name="Leftover">
/// 已經讀進緩衝、還沒處理的位元組（CLOSEFILE 之後黏在同一段 TCP 資料裡的下一道命令）。
/// 呼叫端必須把它接回自己的命令迴圈——舊版把交棒前的殘餘位元組直接丟掉，
/// QCC 把 OPENSECOND 與 CLOSEFILE 寫在同一個封包時，收檔命令就消失了。
/// </param>
public readonly record struct QctekPlaybackResult(QctekPlaybackEnd End, byte[] Leftover)
{
    /// <summary>對端關閉：沒有殘餘命令要交回。</summary>
    public static QctekPlaybackResult PeerClosed { get; } = new(QctekPlaybackEnd.PeerClosed, []);
}

/// <summary>
/// QCC 遠端回放的通道：OPENFILE 授權成功後，<b>每收到一格 READFILE 才回一格 FRAM</b>
/// （時戳＝錄影時刻），直到 CLOSEFILE 或對端關閉。
/// </summary>
/// <remarks>
/// <para>
/// 這是<b>一格一命令的 pull 協定</b>，不是「OPENSECOND 之後就無限推播」。REA 事證
/// （<c>QC_IPCAM_Aver.dll</c>）：<c>dvrProxy_pb::ReadFile</c> 送出 <c>READFILE</c> 文字命令
/// 並把 <c>this+0x28</c> 設成 1（pending）；<c>dvrProxy_pb::ProcessCallback</c> 在 state 9
/// 把收到的每一格交給 <c>ReadFileResponseQCV8001</c>，後者解析出<b>一格</b> FRAM 才清掉
/// pending。<c>SEEKFILE</c> 也設 state 9、等一格 FRAM；兩者都經由
/// <c>PlayerProxy::ReadFile/SeekFile</c> 的 virtual call 觸發。
/// </para>
/// <para>
/// 舊版在 OPENSECOND 之後用 tight loop 把整段檔案的 FRAM 全部推出去，完全不理 READFILE：
/// QCC 的 QC_RM_Player 還在處理上一格時下一格就到了，
/// <c>access_remote.cpp(L:75) program fail!</c>（frame slot 已被 lock）連續六發，接著
/// <c>Unable to write data to the transport connection</c>——TCP 連得上、開檔回 OK、
/// ffmpeg 也讀到檔案，兩邊日誌都沒有解碼錯誤，但畫面永遠不出來。改成一格一 READFILE
/// 之後，節奏由 QCC 自己的取格速度決定，不必在這裡猜 fps 或插入與真機無關的 Sleep。
/// </para>
/// <para>
/// SEEKFILE 的毫秒是<b>從 OPENSECOND 那個小時的整點起算</b>：QCC 對十條連線同時送
/// 同一個值（實測 2026-12-04 18:09，十路都是 <c>1666000ms</c>），而各路的段起點相差
/// 0–374 秒；只要基準跟著段起點跑，同一個數字在十路就解讀成相差五分鐘以上的時刻，
/// 多分割的同步在數學上不可能成立。所以基準固定是
/// <c>QctekCommandHandler.PlaybackStartUtc</c>（＝OPENSECOND 的 <c>HH:00:00</c>），
/// 任何路徑都不得改寫它。FRAM 格式與 live 完全相同（QCC 端共用
/// <c>dvrProxy_live::readQCV8001frame</c>）。
/// </para>
/// <para>
/// 時戳<b>不猜</b>：段與段的界線用段自己的長度（<see cref="QctekPlaybackSegment.DurationSeconds"/>），
/// 段內每一格的時刻用檔案的封包時間戳（<see cref="QctekPlaybackSegment.FrameTimes"/>）。
/// 兩者都讀不到才退回舊假設（5 分鐘接段、33ms/幀）——實測攝影機的檔案常常不是名目幀率
/// （宣稱 15fps、實際 12.5fps），用「影格序號 × 33ms」會讓 QCC 的進度條與 OSD 時刻
/// 比內容慢 2.4 倍，而且在畫面上完全看不出來。
/// </para>
/// <para>
/// SEEKFILE 之後的起點<b>不是跳轉目標</b>，而是目標<b>後</b>的第一個關鍵影格
///（實測見 <see cref="QctekFrameAnchor"/>）。ffmpeg 原本的 <c>-ss</c> 會往回找關鍵影格，
/// 但 QCC 的 pre-roll（<c>QC_RM_Player.dll FUN_180002800</c>）只在第一格影格的 gate 秒數
///（<c>min*60+sec</c>，毫秒不參與）<b>嚴格晚於</b> SEEKFILE stored 時刻時呼叫
/// <c>FUN_180002260</c> 啟動播放；落在目標前、同一秒或跨小時比較迴繞的關鍵影格只會進
/// fallback buffer，<c>gate LEAVE 0x1</c> 看起來成功但永遠沒有 start，接著
/// <c>access_remote.cpp(L:75) program fail!</c>、全黑。把 <c>-ss</c> 與 FRAM 時戳
/// 都改成同一個「下一個符合 gate 的關鍵影格」口徑，QCC 才會真的 prime。
/// </para>
/// </remarks>
public static class QctekPlaybackSession
{
    /// <summary>每 5 秒一行速率：足以看出「有沒有在動」，又不會把 512 KB 的日誌洗掉。</summary>
    private const int RateReportIntervalMs = 5000;

    /// <summary>
    /// 落點還沒寫到時，最多把一個 <c>READFILE</c> 掛著等多久。實測（2026-12-14 本機 5171，
    /// 12 路錄影＋解碼同時跑）內容比牆鐘晚 10–21 秒（RTSP 建鏈＋分段起點），而且這台攝影機的
    /// 關鍵影格間隔約 10 秒（<c>seg-202259561.mp4.tmp</c>：78.1/88.1/98.1/104.3/110.6 秒），
    /// 落點剛過內容尾端時還要再等「下一個關鍵影格被寫進來」，最壞就是 21＋10 秒。
    /// 30 秒蓋得住這個組合（2026-12-14 08:59 實測四路出第一格、最慢 35.9 秒），再短則涵蓋
    /// 不到最慢的那台＋一個 GOP。2026-12-17 14:05–14:07 的 playback log 另有 QCC 對掛住的
    /// READFILE 約 5.5 秒就關線重試的樣本（PB #10～#25，5.25–6.02 秒）；那與 08:59 樣本情境
    /// 尚未對齊，不能據此縮短上限——實際關線仍由 network.DataAvailable／EOF 提前結束。
    /// </summary>
    private const int LiveEdgeHoldDefaultMs = 30_000;

    /// <summary>掛著等內容時檢查 socket 命令的節奏（關閉那一格不必等滿一輪探測）。</summary>
    private const int LiveEdgePollMs = 250;

    /// <summary>
    /// 掛著等內容時重新查段／重新探測的節奏。不能跟命令檢查同一個節奏：檔案一直在長大，
    /// 每 250ms 查一次就等於每 250ms 跑一次 ffprobe（實測大檔 0.1–1.4 秒），十路同時
    /// 拖到 live edge 會跟錄影搶 CPU，而內容本來就要十幾秒才追上。
    /// </summary>
    private const int LiveEdgeReprobeMs = 2500;

    /// <summary>
    /// 「落點還在現在附近」的容許量：查不到下一段時，只有落點離牆鐘這麼近才當成
    /// 「錄影端正在換段」而掛著等。
    /// </summary>
    /// <remarks>
    /// 換段的空窗只有幾秒（索引列先寫、ffmpeg 連上 RTSP 才開檔，實測 4.4 秒），
    /// 但這條界線要蓋得住「播放頭拖到最右邊」與「剛播完一段、下一段還沒建檔」這兩種
    /// 情況下的時鐘抖動與段尾捨入。舊空檔（操作員跳到昨天沒錄影的時段）差好幾小時，
    /// 這個門檻會直接讓它走原本的 NO DATA，不會多等。
    /// </remarks>
    private const int LiveEdgeSegmentSlackMs = 60_000;

    /// <summary>回放連線序號（僅診斷用）：十條連線共寫一份日誌，沒有它無法分辨哪一條在拉。</summary>
    private static long _sessionCount;

    /// <summary>主迴圈：一次處理一條文字命令；READFILE 回一格 FRAM，直到 CLOSEFILE／斷線。</summary>
    /// <param name="stream">已連線的 NEMO 通道（必須是可輪詢的 <see cref="NetworkStream"/>）。</param>
    /// <param name="first">已由 OPENSECOND 選定的第一段（起播時刻的基準）。</param>
    /// <param name="context">裝置端查詢介面（段、來源、頻道名稱）。</param>
    /// <param name="log">診斷輸出入（正式路徑是 <c>%TEMP%\helivms-qctek-playback.log</c>）。</param>
    /// <param name="seekBaseUtc">SEEKFILE 毫秒的基準（OPENSECOND 的整點；null＝第一段起點）。</param>
    /// <param name="liveEdgeHoldMs">
    /// 落點還沒寫到時最多等多久（毫秒）。測試用它把等待縮短——正式路徑一律用預設值。
    /// </param>
    /// <param name="clock">
    /// 牆鐘（測試用）。只用來判斷「落點是不是還在現在附近」（換段空窗 vs 舊空檔）；
    /// 正式路徑一律用 <see cref="DateTime.UtcNow"/>。
    /// </param>
    /// <param name="initial">
    /// 呼叫端交棒時已經讀掉的位元組（可能已是半個命令，或 CLOSEFILE 之後的下一個命令）。
    /// </param>
    /// <param name="pacing">
    /// 節奏控制（正式路徑一律 <see cref="QctekPlaybackPacing.RealTime"/>；測試注入不真正等待的
    /// 牆鐘與睡眠）。每輪第一格記錨點後，以 1× 把 FRAM 相對錄影時刻放行。
    /// </param>
    public static QctekPlaybackResult RunSync(
        Stream stream,
        QctekPlaybackSegment first,
        IQctekDeviceContext context,
        Action<string>? log,
        DateTime? seekBaseUtc = null,
        int liveEdgeHoldMs = LiveEdgeHoldDefaultMs,
        Func<DateTime>? clock = null,
        byte[]? initial = null,
        QctekPlaybackPacing? pacing = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(context);

        var pace = pacing ?? QctekPlaybackPacing.RealTime;

        if (stream is not NetworkStream network)
        {
            throw new ArgumentException("回放通道需要可輪詢的 NetworkStream。", nameof(stream));
        }

        var fromUtc = first.StartUtc;
        // QCC 的 SEEKFILE 毫秒一律從 OPENSECOND 的整點起算（見型別備註），所以這個基準
        // 是「所有連線共用的同一個時鐘」。它不得被任何段起點覆寫：舊版在該小時第一段
        // 錄影比整點晚時（幾乎每一台都是，實測 +1.3 秒到 +6 分 16 秒）把基準換成段起點，
        // 之後每一次 SEEKFILE 都各自偏移，十路因此各播各的（2026-12-04 18:09 實測：
        // 同一個 1666000ms 在十路解讀出 04:27:46 到 04:34:02）。
        var seekBase = seekBaseUtc ?? first.StartUtc;
        var nowUtc = clock ?? (() => DateTime.UtcNow);
        var command = new NemoSessionLoop.FrameBuffer();
        // 交棒的殘餘位元組：QCC 會把 OPENSECOND 與下一道命令（實測是 CLOSEFILE）
        // 寫在同一個封包裡。不接回來，那道命令就永遠不會被處理。
        if (initial is { Length: > 0 })
        {
            command.Append(initial);
        }

        var buffer = new byte[4096];

        // 診斷行一律用攝影機名稱（規則在 QctekChannelLabels，與即時監看同一份）：
        // 「PB：開始回放 ch=9」在現場對不出任何一台，而回放黑屏時這一行就是唯一線索。
        // 名稱先快照——FRAM 那行每 30 格就寫一次，不能每格去查資料庫。
        var channelLabel = QctekChannelLabels.Of(QctekChannelLabels.Snapshot(context), first.ChannelIndex);

        // 連線識別碼：回放診斷是十條連線共寫一份 512 KB 的檔案，沒有這個數字時
        // 「哪一條在拉、哪一條在等」只能靠時間戳猜——現場回報「只有一格在動」時，
        // 第一個要回答的就是這件事。
        var session = System.Threading.Interlocked.Increment(ref _sessionCount);

        // 剛讀完（或剛試過建立來源）的那一段。段尾推進點是「檔案最後一格的時刻」，
        // 比索引的 end_time 早幾十毫秒，FindNextSegment 會再找到同一段——那是重播 bug，
        // 由 streamed 越過它；SEEKFILE 之後清掉，跳轉回同一段是合法操作。
        QctekPlaybackSegment? streamed = null;
        FrameReader? reader = null;

        // 1× pacing 的這一輪錨點。新來源（換段／SEEKFILE 正常重置）與 tmp 續讀時歸零，
        // 讓該輪第一格重新取得 3 秒初始領先（QCC 每次重開都重新預緩衝）。
        QctekPlaybackPaceAnchor? paceAnchor = null;

        // 段尾／來源失敗時，把「這一個 READFILE」留著問下一段：QCC 的 pending 旗標
        // 只會在收到一格 FRAM 後清除，不回任何東西會讓它永遠等下去。
        var pendingRead = false;

        // 「落點還沒寫到」累計掛著的時間（毫秒）。送出一格或換落點就歸零：
        // 判準是「這一個落點已經等多久」，不是「這條連線總共等多久」。
        var idleHoldMs = 0;
        var sentFrames = 0L;
        var seekCount = 0L;
        var restartCount = 0L;
        var skipCount = 0L;
        var resumeCount = 0L;
        var loggedFirstRead = false;

        // 結束時說出「最後一格是什麼時刻、距關閉多久」：QCC 拉了幾格就自己關（2026-12-05
        // 遠端實測 4 格後 CLOSEFILE）時，操作員看到的定格畫面就是最後那一格——知道它是
        // 錄影裡的哪一刻、QCC 隔了多久才關，才能分辨「解碼失敗後放棄」與「閒置逾時」。
        var lastFrameUtc = DateTime.MinValue;
        var lastFrameAtMs = -1L;
        string? lastCommand = null;

        // 每 5 秒一行速率：這是「一格有沒有在動」唯一能歸因的證據——QCC 停止索取
        // （READFILE 變慢）與我們沒有影格可回（ffmpeg 卡住）在畫面上長得一樣。
        var rateWatch = System.Diagnostics.Stopwatch.StartNew();
        var lastReportMs = 0L;
        var framesAtLastReport = 0L;

        // 「QCC 沒來拉」與「我們沒有影格可回」在畫面上長得一樣，速率行只看得到兩者的
        // 合成值。分開計時才分得出來：等＝卡在 ReadCommand（對端還沒送下一道命令，
        // 客戶端解不動），做＝從命令進來到寫出 FRAM（我們找段／等 ffmpeg／寫 socket）。
        var waitSumMs = 0.0;
        var waitCount = 0L;
        var workSumMs = 0.0;
        var workCount = 0L;

        void ReportRate()
        {
            var now = rateWatch.ElapsedMilliseconds;
            var elapsed = now - lastReportMs;
            if (elapsed < RateReportIntervalMs)
            {
                return;
            }

            var fps = (sentFrames - framesAtLastReport) * 1000.0 / elapsed;
            lastReportMs = now;
            framesAtLastReport = sentFrames;
            var waitAvg = waitCount == 0 ? 0 : waitSumMs / waitCount;
            var workAvg = workCount == 0 ? 0 : workSumMs / workCount;
            Log(
                log,
                $"PB #{session} {channelLabel} {fps:F1} 幀/s 已送={sentFrames} " +
                $"seek={seekCount} 重開={restartCount} 跳段={skipCount} 續讀={resumeCount} " +
                $"等={waitAvg:F0}ms 做={workAvg:F1}ms");
            waitSumMs = 0;
            waitCount = 0;
            workSumMs = 0;
            workCount = 0;
        }

        string CloseDetail()
        {
            var frame = lastFrameAtMs < 0
                ? "未送出任何影格"
                : $"最後一格 {lastFrameUtc:HH:mm:ss.fff}（{(rateWatch.ElapsedMilliseconds - lastFrameAtMs) / 1000.0:F1}s 前）";
            // QCC 在「開檔 OK 之後、還沒送 SEEKFILE」就中止（2026-12-05 03:24 遠端與本機
            // 實測：開始回放後 1ms 內 RST）時，最後一道命令就是分辨「授權後放棄」與
            // 「取格途中放棄」的唯一線索。
            return frame + (lastCommand is null ? "" : $"，最後命令={lastCommand}");
        }

        // 對端 FIN 不帶任何資料位元組時 NetworkStream.DataAvailable 可能一直是 false
        //（QctekLiveSession 有同一個註解）；用 Poll(SelectRead)＋Available==0 才是可靠 EOF。
        static bool HasPendingCommandOrEof(NetworkStream network) =>
            network.DataAvailable
            || (network.Socket.Poll(0, SelectMode.SelectRead) && network.Socket.Available == 0);

        // 落點超過「現在寫到哪裡」時，把這一個 READFILE 掛著等內容寫進來；
        // 回 false＝等夠了，照舊走「沒有影格可回」的路徑。
        //
        // QCC 的預捲（QC_RM_Player.dll FUN_180002800）要求第一格「嚴格晚於」SEEKFILE 的
        // 時刻（只比分與秒），所以「落點之後還沒有任何關鍵影格」時，我們沒有任何合法的
        // FRAM 可回。實測（2026-12-14 03:52 本機 5171）：四路同時 seek 到「現在 − 3 秒」
        // 全部回 NO DATA，而同一時刻的錄影尾巴晚了牆鐘 16 秒（RTSP 建鏈＋段起點）——
        // 操作員把播放頭拖到最右邊，就等於要求一個還沒錄到的時刻；而 NO DATA 會被
        // dvrProxy_pb::ReadFileResponseQCV8001 當成讀檔失敗
        //（access_remote.cpp(L:536) program fail!），那一格就黑到重新開檔為止。
        //
        // 與 live「等第一個 RTP 封包才回 WHEP 201」同一個道理：內容會來，就不要先用一個
        // 看起來成功、其實沒有畫面的答案結束它。等待期間仍會看 socket 有沒有命令
        //（CLOSEFILE／SEEKFILE），不讓操作員的「關閉回放」被多拖幾十秒。
        bool TryHoldForLiveEdge(string why)
        {
            // 進入時已經用滿上限＝上一次呼叫已經在到期點探測過了。再掛下去等於沒有上限，
            // 而現場那台內容落後 45 秒的攝影機不會因為多等幾秒就追上。
            if (idleHoldMs >= liveEdgeHoldMs)
            {
                return false;
            }

            if (idleHoldMs == 0)
            {
                Log(
                    log,
                    $"PB #{session}：{why}，掛著這個 READFILE 等內容寫進來" +
                    $"（最多 {liveEdgeHoldMs / 1000.0:F1} 秒）");
            }

            // 睡到下一次探測為止，但每 LiveEdgePollMs 檢查一次命令或 EOF：探測要 2.5 秒一次
            // （見 LiveEdgeReprobeMs），而操作員可能在這段時間關掉那一格。
            var nextProbeAtMs = idleHoldMs + LiveEdgeReprobeMs;
            while (idleHoldMs < liveEdgeHoldMs)
            {
                if (HasPendingCommandOrEof(network))
                {
                    // 有命令或對端已關線就先回去處理：等待中的玩家關掉那一格時，不該再等滿一輪。
                    pendingRead = false;
                    return true;
                }

                if (idleHoldMs >= nextProbeAtMs)
                {
                    break;
                }

                Thread.Sleep(LiveEdgePollMs);
                idleHoldMs += LiveEdgePollMs;
            }

            // 這一輪剛好用完等待時，仍要讓呼叫端做最後一次探測：實測（2026-12-14 04:18 本機
            // 5171）攝影機04 在 17.5 秒那一次還差 2 秒，20 秒整內容就追上了——少這一次探測，
            // 那一格就白等 20 秒再回 NO DATA。下一次呼叫（idleHoldMs 已是上限）才會放棄，
            // 所以總等待最多比上限多一個探測（不是多一個重新探測間隔：睡眠仍停在期限上）。
            pendingRead = true;
            return true;
        }

        Log(log, $"PB #{session}：開始回放 {channelLabel} from={fromUtc:O} seekBase={seekBase:O} file={first.FilePath}");

        try
        {
            while (true)
            {
                var waitStartMs = rateWatch.ElapsedMilliseconds;
                var text = pendingRead
                    ? "READFILE"
                    : ReadCommand(network, command, buffer, log);
                var commandMs = rateWatch.ElapsedMilliseconds;
                if (text is not null)
                {
                    lastCommand = text.Length > 24 ? text.Substring(0, 24) : text;
                }
                if (!pendingRead)
                {
                    waitSumMs += commandMs - waitStartMs;
                    waitCount++;
                }

                pendingRead = false;

                // 速率行寫在「每一輪命令進來時」而不是「每一格送出時」：卡住的那條
                // 正是沒有影格可送的那條，寫在送出的地方等於它永遠不會留下證據，
                // 而現場要分辨的就是「QCC 沒來拉（連命令都沒有）」與「我們沒影格可回
                //（命令一直來、送出 0 格）」——後者會看到 0.0 幀/s 加上 seek/重開次數。
                ReportRate();

                if (text is null)
                {
                    Log(log, $"PB #{session}：結束（對端關閉），已送 {sentFrames} 幀，{CloseDetail()}");
                    return QctekPlaybackResult.PeerClosed; // 對端關閉（ReadCommand 已留原因是「連線結束」還是「對端關閉」）
                }

                if (text.StartsWith("CLOSEFILE", StringComparison.Ordinal))
                {
                    Log(log, $"PB #{session}：CLOSEFILE 已送 {sentFrames} 幀，{CloseDetail()}");
                    // 收檔只是離開「檔案模式」：**不能回任何位元組**。QCC 的
                    // dvrProxy_pb 送出 CLOSEFILE 之後立刻作廢 handle 並接著送下一道命令
                    // （CATALOG／OPENSECOND），並不為它設 pending——回一個 OK 會被當成
                    // 下一道命令的回應，之後每一道命令都錯位一格。同一條連線上可能已經
                    // 有下一道命令（QCC 常把它們寫在同一個封包），交給 NemoSessionLoop
                    // 接回命令狀態機。
                    return new QctekPlaybackResult(QctekPlaybackEnd.CloseFile, command.ToArray());
                }

                if (text.StartsWith("SEEKFILE", StringComparison.Ordinal))
                {
                    if (TryParseSeekMilliseconds(text, out var milliseconds))
                    {
                        // QC_IPCAM_Aver.dll (REA 13aaaaf5, x86_64): SeekFile sends SEEKFILE %d ms,
                        // sets pending gate (+0x28/+0x2c=9). ReadFileResponseQCV8001 clears pending
                        // on FRAM. Reply with one FRAM for the seek target; without it QCC never
                        // sends READFILE again (153: SEEKFILE 2500000 got no FRAM, then timed out).
                        var target = seekBase.AddMilliseconds(milliseconds);
                        // epoch 基準（QCC 沒選日期）時，毫秒對映出來的目標在 1970 年——
                        // FindNextSegment 一定找不到段，於是回 NO DATA，QCC 的格子定格。
                        // 這裡重錨到「最新一段」的整點（與交棒層、HandleOpenFile 同一規則）。
                        if (target.Year < 2000)
                        {
                            var latest = context.LatestRecordingUtc(first.ChannelIndex);
                            if (latest is not null)
                            {
                                target = new DateTime(
                                    latest.Value.Year, latest.Value.Month, latest.Value.Day,
                                    latest.Value.Hour, 0, 0, DateTimeKind.Utc);
                            }
                        }

                        seekCount++;

                        // 目標落在「正在播的這一段起點」之前：那是空檔（或那一段已被汰除）。
                        // 往後播是唯一有內容的方向，而重開來源只會再回同一張段首關鍵影格
                        // ——實測 2026-11-30 19:15 ch11：QCC 的播放頭還在 02:00:0x 的空檔，
                        // 每 6 秒一次 SEEKFILE 都各自重開一次段首，畫面定格。
                        // 這裡刻意「不改基準、不重開」：同一串遞增的 SEEKFILE 讓畫面繼續
                        // 往前播，QCC 的 gate 也因為送出的影格時刻更晚而通過。
                        if (reader is not null && target < reader.Segment.StartUtc)
                        {
                            log?.Invoke(
                                $"PB #{session} ← SEEKFILE {milliseconds}ms（{target:HH:mm:ss} 在目前段 " +
                                $"{reader.Segment.StartUtc:HH:mm:ss} 之前，繼續往前播）");
                            pendingRead = true;
                            continue;
                        }

                        fromUtc = target;
                        streamed = null;
                        reader?.Dispose();
                        reader = null;
                        paceAnchor = null;
                        idleHoldMs = 0;
                        restartCount++;
                        pendingRead = true;
                        log?.Invoke($"PB #{session} ← SEEKFILE {milliseconds}ms → {fromUtc:u}");
                    }
                    else
                    {
                        log?.Invoke($"PB #{session} ← {text}（讀不懂的 SEEKFILE，忽略）");
                    }

                    continue;
                }

                if (!text.StartsWith("READFILE", StringComparison.Ordinal))
                {
                    log?.Invoke($"PB #{session} ← {text}（未知命令，忽略）");
                    continue;
                }

                // 每一格都寫一行 READFILE 會把同一份 512 KB 的日誌在幾十秒內洗掉
                //（15 幀/秒 × 10 路 = 每秒 150 行，還要各寫兩次檔案），真正解釋
                // 失敗的那幾行反而留不住。流量改由每 5 秒的速率行承擔；這裡只留第一筆。
                if (!loggedFirstRead)
                {
                    loggedFirstRead = true;
                    log?.Invoke($"PB #{session} ← {text}");
                }

                // 1) 確保目前位置有可讀的段來源（跨段時在這裡換段，與命令同一個執行緒）。
                if (reader is null)
                {
                    var segment = FindNextSegment(context, first.ChannelIndex, fromUtc, streamed);
                    if (segment is null)
                    {
                        // 錄影端換段時，索引列比檔案早寫：實測（2026-12-14 10:00 本機 5171）
                        // 攝影機06 的 02 時第一段索引 start=02:00:00.651，磁碟上的
                        // seg-020000651.mp4.tmp 到 02:00:05 才出現（ffmpeg 先連 RTSP 才開檔）。
                        // 那 4 秒內 FindSegmentFrom 找不到任何可播段（缺檔的 tmp 會被跳過），
                        // 於是回 NO DATA——QCC 判讀檔失敗，那一格黑到重新開檔。換段每五分鐘
                        // 一次，十幾格同時看時幾乎隨時都有一格正在換段。
                        // 落點就在「現在」附近＝這是換段的空窗，不是真的沒有錄影：掛著等下一段
                        // 建檔。真的在舊空檔（操作員跳到昨天沒錄影的時段）則立刻回 NO DATA，
                        // 不要讓那種查詢也多等一輪。
                        if (fromUtc >= nowUtc() - TimeSpan.FromMilliseconds(LiveEdgeSegmentSlackMs)
                            && TryHoldForLiveEdge($"{fromUtc:HH:mm:ss} 之後的下一段還沒建檔"))
                        {
                            continue;
                        }

                        // QC_Server.dll FUN_18000bd90 (REA 568c0ce2, x86_64): 無資料時回 NO DATA，
                        // FUN_18000bb50 記錄 {QCV} OpenReadFile out 並結束回放處理。
                        // QC_IPCAM_Aver.dll dvrProxy_pb::ReadFileResponseQCV8001/readQCV8001frame
                        // (REA 13aaaaf5, x86_64): 讀到 "NO DATA" 會回傳 -200，清除 pending gate 並
                        // 回呼 no-data。這裡必須回應 pending READFILE/SEEKFILE，否則 QCC 端 pending
                        // 旗標卡住（153 實測 SEEKFILE 越界後 READFILE/CLOSEFILE 逾時）。
                        // 回 NO DATA 後繼續等命令：客戶端可再送 SEEKFILE/CLOSEFILE/READFILE。
                        WriteNoData(network);
                        Log(log, $"PB #{session}：{fromUtc:HH:mm:ss} 之後沒有錄影，回 NO DATA");
                        continue;
                    }

                    if (fromUtc < segment.StartUtc)
                    {
                        // 跨段接續與 SEEKFILE 落在空檔時，都是要從新段頭開始播：留著舊落點會
                        // 讓沒有關鍵影格表的 fail-open 把首幀蓋成舊時刻，畫面與 OSD 對不上索引。
                        //
                        // 只移動「這次要播哪裡」，不移動 seekBase：QCC 的毫秒是從 OPENSECOND
                        // 的整點起算的，那個基準是十條連線共用的同一個時鐘。舊版連基準一起
                        // 搬到段起點，於是同一串遞增的 SEEKFILE 在每條連線解讀成不同的時刻
                        //（2026-12-04 18:09 實測：同一個 1666000ms 在十路差了 5 分鐘以上）。
                        // 空檔造成的定格改由 SEEKFILE 那條「目標在目前段之前就繼續往前播」處理。
                        fromUtc = segment.StartUtc;
                    }

                    reader = FrameReader.TryCreate(context, segment, fromUtc, log, $"#{session}", out var anchor);
                    if (reader is null)
                    {
                        // 落點在「現在寫到哪裡」之後（或探測剛好撞上檔案正在長大）：還在寫的
                        // tmp 段會馬上把那個時刻錄進來，先掛著這個 READFILE 等它，不要回
                        // NO DATA 讓 QCC 判讀檔失敗（見 TryHoldForLiveEdge）。
                        if (segment.IsTemporary && !anchor.CanPrime && TryHoldForLiveEdge($"落點 {fromUtc:HH:mm:ss} 還沒寫到"))
                        {
                            continue;
                        }

                        // 來源打不開（ffmpeg 不在、檔案壞掉）或本段沒有可 prime 的關鍵影格
                        // 時不能沉默：沿用 pendingRead，跳過這一段繼續找下一段；若之後無段
                        // 可播，由 no-segment 路徑回 NO DATA。
                        if (segment.IsTemporary && !anchor.CanPrime)
                        {
                            // 等滿了還是不可 prime：把「要求哪裡」與「內容到哪裡」寫在同一行。
                            // 兩者差很多＝這一台真的落後（等再久也沒用）；內容已過落點＝
                            // 落點卡在兩個關鍵影格之間，只是下一個關鍵影格還沒被寫進來。
                            // 少了這一行，現場只看到「略過這一段」與 NO DATA，分不出是哪一種。
                            Log(
                                log,
                                $"PB #{session}：等了 {liveEdgeHoldMs / 1000.0:F0} 秒仍不可prime" +
                                $"（{Path.GetFileName(segment.FilePath)} stored={fromUtc:HH:mm:ss}" +
                                $" contentEnd={SegmentEndOf(segment):HH:mm:ss}）");
                        }

                        Log(log, $"PB #{session}：略過這一段改找下一段（{segment.FilePath}）");
                        skipCount++;
                        streamed = segment;
                        fromUtc = SegmentEndOf(segment);
                        pendingRead = true;
                        continue;
                    }

                    // SEEKFILE 會把 fromUtc 前移；QCC 期望下一個 READFILE 回到目標附近的 FRAM。
                    // 落點必須是「關鍵影格」：QCC 只以 block1 > 0 認定關鍵影格
                    //（dvrProxy_live::readQCV8001frame/Decode 路徑，REA），P-frame 先到等於
                    // 解碼器沒有起點——實測（2026-11-28 20:04）快轉落點是 133B 的 P-frame 時，
                    // QCC 收到那一格就立刻關掉回放連線，12 格全黑。與 live 的佇列同一條
                    // 不變量：送出的第一個 FRAM 必帶 SPS/PPS。
                    // 只丟掉開頭不帶參數集的影格，不再用時刻比較：ffmpeg 現在直接從「落點後的
                    // 關鍵影格」輸出（見 QctekFrameAnchor），那一格的時刻一定晚於 SEEKFILE 目標，
                    // 照舊的 `fUtc >= fromUtc` 會多餘地再跳一格；而且它會把第一個 FRAM 的
                    // 時戳留給 P-frame，pre-roll 反而湊不出關鍵影格。
                    AlignToKeyframe(reader);
                    paceAnchor = null;
                }

                // 2) 一個 READFILE 只回一格：多給一格就會撞上 QCC 的 frame slot lock。
                if (reader.TryNext(out var unit, out var frameUtc))
                {
                    // 1× 節奏：QCC 的預緩衝池（48 格）先靠初始領先填滿，之後每一格的
                    // FRAM 不得早於「錨點牆鐘 + (錄影時刻 − 錨點錄影時刻) − 3 秒」。
                    var paced = QctekPlaybackPacer.Decide(
                        frameUtc, pace.Clock(), paceAnchor, pace.LeadMs, pace.MaxWaitMs);
                    paceAnchor = paced.Anchor;
                    if (paced.WaitMs > 0)
                    {
                        var remaining = paced.WaitMs;
                        var interrupted = false;
                        while (remaining > 0)
                        {
                            var slice = Math.Min(pace.PollMs, remaining);
                            pace.Sleep(slice);
                            remaining -= slice;
                            if (HasPendingCommandOrEof(network))
                            {
                                interrupted = true;
                                break;
                            }
                        }

                        if (interrupted)
                        {
                            // 等待期間對端送了下一道命令（操作員按停止／拖時間軸）：這一格
                            // 不能先送出去，放回 reader 讓命令立刻被處理（CLOSEFILE 不打斷
                            // 就等滿才發現，畫面多定格一次；SEEKFILE 則要先用新落點）。
                            reader.PushBack(unit, frameUtc);
                            pendingRead = false;
                            continue;
                        }
                    }

                    // 時戳蓋「錄影時刻」而不是牆鐘（2026-11-28 實機改回）：QCC 的 playhead／
                    // SEEKFILE／OSD 全部以錄影時刻運算，實測蓋牆鐘時（playhead 在 19:53:40、
                    // 幀戳在 20:04）QCC 對每一條回放連線收一格就 RST，12 格全黑且兩邊日誌
                    // 乾淨。live 模式的 DecProc 容差是「現在的畫面」用的；回放與 live edge
                    // 重疊時錄影時刻本來就貼著牆鐘，歷史回放則由 playhead 對時。
                    var packet = QctekLivePackets.Data(
                        first.ChannelIndex,
                        unit.Block1,
                        unit.Block2,
                        unit.Video,
                        new DateTimeOffset(frameUtc).ToUnixTimeSeconds(),
                        QctekTimestamps.MicrosecondOfSecond(frameUtc));
                    network.Write(packet, 0, packet.Length);
                    workSumMs += rateWatch.ElapsedMilliseconds - commandMs;
                    workCount++;
                    lastFrameUtc = frameUtc;
                    lastFrameAtMs = rateWatch.ElapsedMilliseconds;
                    if (sentFrames < 10 || sentFrames % 30 == 0)
                    {
                        Log(log, $"PB #{session} → FRAM #{sentFrames} {frameUtc:O} {packet.Length}B {channelLabel} b1={unit.Block1.Length}");
                    }

                    sentFrames++;
                    idleHoldMs = 0;
                    continue;
                }

                // 3) 正在錄的 tmp 段「讀完」只是「現在寫到這裡」，不是段尾：檔案一長大就要
                //    接著讀。回 NO DATA 會讓 QCC 的讀檔器直接判讀檔失敗
                //    （access_remote.cpp(L:536) program fail!），畫面停住而兩邊日誌乾淨。
                var resume = TryResumeTemporary(context, reader, log, session, out var resumed);
                if (resume == ResumeOutcome.Resumed)
                {
                    reader.Dispose();
                    reader = resumed;
                    paceAnchor = null;
                    resumeCount++;
                    idleHoldMs = 0;
                    pendingRead = true;
                    continue;
                }

                // 3b) 還是同一個 tmp 段，但新位元組還沒形成可播的影格（攝影機停頓、muxer
                //     還在下一個分片）：內容會來，先掛著這一格，不要讓 QCC 把 NO DATA 當成
                //     讀檔失敗。段落改名成正式檔時 resume=NotTemporary，立刻走下面的換段。
                if (resume == ResumeOutcome.Waiting && TryHoldForLiveEdge("tmp 段讀到目前寫到的位置"))
                {
                    continue;
                }

                Log(log, $"PB #{session}：READFILE 無可送影格（seg={reader.Segment.FilePath}, sent={sentFrames}）");
                // 4) 段讀完：記住它、推進到實際結尾，再用同一個 READFILE 取下一段第一格。
                //    推進點以檔案內容為準（見 SegmentEndOf），索引段長可能是牆鐘壞值。
                streamed = reader.Segment;
                fromUtc = SegmentEndOf(reader.Segment);
                reader.Dispose();
                reader = null;
                pendingRead = true;
            }
        }
        catch (Exception ex)
        {
            Log(log, $"PB #{session}：連線結束：{ex.Message}，{CloseDetail()}");
            return QctekPlaybackResult.PeerClosed;
        }
        finally
        {
            reader?.Dispose();
        }
    }

    /// <summary>
    /// 目前段的一格一取 reader：ffmpeg 輸出 → AU 分組 → 待發佇列。一次 <see cref="TryNext"/>
    /// 只交出一格；組不出新 AU 時才阻塞讀本機 ffmpeg 的輸出（QCC 那邊的 READFILE 節奏
    /// 決定何時來要下一格，回放的 1× 節奏由 <see cref="QctekPlaybackPacer"/> 在命令迴圈放行）。
    /// </summary>
    internal sealed class FrameReader : IDisposable
    {
        private readonly IQctekLiveSource _source;
        private readonly QctekH264AccessUnitGrouper _grouper = new();
        private readonly Queue<QctekAccessUnit> _ready = new();
        private readonly byte[] _buffer = new byte[64 * 1024];
        private bool _ended;
        private long _auIndex;

        /// <summary>
        /// 預先讀取的緩衝上限（格）。120 格＝288p 約 0.5 MB、8 秒內容：夠讓 QCC 的
        /// 每一輪 READFILE 都拿到現成的格，又不會把記憶體拖到無上限。
        /// </summary>
        private const int MaxQueuedUnits = 120;

        /// <summary>
        /// 預讀執行緒與 <see cref="TryNext"/> 之間的閘。ffmpeg 的 stdout 是一次幾 KB
        /// 的寫入（Windows 匿名管線預設 4 KB），舊版在 TryNext 裡才讀：QCC 每一輪讀十格，
        /// 每一格都可能撞上「等下一個 4 KB」的阻塞——日誌的 `做` 平均 3 ms 就是它。
        /// </summary>
        private readonly object _gate = new();
        private Thread? _pump;
        private volatile bool _stopped;

        /// <summary>上一格送出的錄影時刻（單調性檢查用；每條連線各自一份）。</summary>
        private DateTime _lastInstant = DateTime.MinValue;
        private readonly DateTime _instantBaseUtc;
        private readonly int _frameIndexBase;
        private (QctekAccessUnit Unit, DateTime FrameUtc)? _pushed;

        /// <summary>
        /// 開啟這個來源<b>之前</b>的檔案長度（-1＝不知道）。續讀的判準是「現在比這個大」：
        /// 只要檔案長大就可能有新影格，而 ffmpeg 已經在讀同一份成長中的檔案。
        /// </summary>
        private readonly long _openedLength;

        /// <summary>
        /// 續讀時要丟掉的舊影格上限：重開的 ffmpeg 會從落點前的關鍵影格開始輸出，
        /// 那些已經送過的影格再送一次會讓畫面往回跳（時間戳卻只能是「現在」）。
        /// <see cref="DateTime.MinValue"/>＝一般來源，不丟任何影格。
        /// </summary>
        private readonly DateTime _dropThroughUtc;

        private FrameReader(
            QctekPlaybackSegment segment,
            IQctekLiveSource source,
            DateTime instantBaseUtc,
            int frameIndexBase,
            long openedLength,
            DateTime dropThroughUtc)
        {
            Segment = segment;
            _source = source;
            _instantBaseUtc = instantBaseUtc;
            _frameIndexBase = frameIndexBase;
            _openedLength = openedLength;
            _dropThroughUtc = dropThroughUtc;

            _pump = new Thread(PumpLoop)
            {
                IsBackground = true,
                Name = $"qctek-pb-{segment.StartUtc:HHmmss}",
            };
            _pump.Start();
        }

        /// <summary>
        /// 背景預讀：ffmpeg 的 stdout 一有資料就讀進來、分組後放進 <see cref="_ready"/>，
        /// 讓 <see cref="TryNext"/> 不必在 QCC 的 READFILE 當下等管線（見 <see cref="_gate"/>）。
        /// 佇列滿了就等 TryNext 取走再讀——反壓一路傳回 ffmpeg（管線滿了它自己停）。
        /// </summary>
        private void PumpLoop()
        {
            try
            {
                while (true)
                {
                    lock (_gate)
                    {
                        while (!_stopped && _ready.Count >= MaxQueuedUnits)
                        {
                            Monitor.Wait(_gate, 50);
                        }

                        if (_stopped)
                        {
                            return;
                        }
                    }

                    var count = _source.Output.Read(_buffer, 0, _buffer.Length);
                    if (count <= 0)
                    {
                        lock (_gate)
                        {
                            foreach (var last in _grouper.Flush())
                            {
                                _ready.Enqueue(last);
                            }

                            _ended = true;
                            Monitor.PulseAll(_gate);
                        }

                        return;
                    }

                    var completed = _grouper.Append(_buffer.AsSpan(0, count));
                    lock (_gate)
                    {
                        foreach (var unit in completed)
                        {
                            _ready.Enqueue(unit);
                        }

                        Monitor.PulseAll(_gate);
                    }
                }
            }
            catch (Exception)
            {
                // 來源被收掉（Dispose／行程結束）或管線斷了：當成讀完，讓 TryNext 走收尾。
                lock (_gate)
                {
                    _ended = true;
                    Monitor.PulseAll(_gate);
                }
            }
        }

        public QctekPlaybackSegment Segment { get; }

        /// <summary>這條來源已經送出的最後一格錄影時刻；一格都沒送過時是 null。</summary>
        public DateTime? LastSent => _lastInstant == DateTime.MinValue ? null : _lastInstant;

        /// <summary>
        /// 開啟這個來源之後檔案又長大了多少位元組。檔案不見了或量不到時回 0
        /// （＝不要續讀：沒有證據說還有新內容）。
        /// </summary>
        public long GrownBytes()
        {
            if (_openedLength < 0)
            {
                return 0;
            }

            var now = FileLength(Segment.FilePath);
            return now < 0 ? 0 : now - _openedLength;
        }

        /// <summary>
        /// <paramref name="fromUtc"/> 落在段內時，先由 <see cref="QctekFrameAnchor"/> 把
        /// <c>-ss</c> 前移到「落點後第一個符合 QCC gate 的關鍵影格」，再把同一個值交給 ffmpeg
        /// 與 FRAM 時戳：gate 只比到秒，毫秒較晚但同一秒的關鍵影格仍不算（見型別備註）。
        /// 從段頭播時索引就是 0。
        /// </summary>
        public static FrameReader? TryCreate(
            IQctekDeviceContext context,
            QctekPlaybackSegment segment,
            DateTime fromUtc,
            Action<string>? log,
            string tag,
            out QctekFrameAnchor anchor)
        {
            var requestedSeconds = Math.Max(0, (fromUtc - segment.StartUtc).TotalSeconds);
            anchor = QctekFrameAnchor.Resolve(segment, requestedSeconds, fromUtc);
            if (!anchor.CanPrime)
            {
                // 本段剩下的都是落點前／同秒的關鍵影格：送出去 QCC 也只會進 fallback、
                // 永遠不呼叫 start，操作員看到的就是定格或全黑（實測 ch11 02:24:18）。
                // 在這裡就放棄，讓呼叫端沿用「來源建不起來」的既有路徑往前找下一段，
                // 不要白開一條 ffmpeg 再把錯誤的畫面送出去。
                //
                // tmp 段是例外：呼叫端會把它當成「內容還沒寫到」掛著等（TryHoldForLiveEdge），
                // 每 2.5 秒重試一次。這裡要是照樣寫一行，十幾秒的等待會寫出五、六行同一句
                // 「改找下一段」，把真正有用的那一行擠掉。
                if (!segment.IsTemporary)
                {
                    log?.Invoke(
                        $"PB {tag}：本段沒有可prime的關鍵影格，改找下一段（{Path.GetFileName(segment.FilePath)} " +
                        $"requested={requestedSeconds:F3}s stored={fromUtc:HH:mm:ss}）");
                }

                return null;
            }

            var openedLength = FileLength(segment.FilePath);
            var source = context.CreatePlaybackSource(segment.FilePath, anchor.SeekSeconds);
            if (source is null)
            {
                log?.Invoke($"PB {tag}：錄影檔來源建立失敗（{segment.FilePath}）");
                return null;
            }

            var gate = anchor.BaseUtc.AddSeconds(anchor.SeekSeconds);
            log?.Invoke(
                $"PB {tag}：段基準 {Path.GetFileName(segment.FilePath)} " +
                $"requested={requestedSeconds:F3}s seek={anchor.SeekSeconds:F3}s " +
                $"stored={fromUtc:HH:mm:ss} gate={gate:HH:mm:ss} " +
                $"base={anchor.BaseUtc:HH:mm:ss.fff} pts[{anchor.FrameIndex}] " +
                $"gate比stored晚={(gate - fromUtc).TotalSeconds:F1}s");
            return new FrameReader(
                segment, source, anchor.BaseUtc, anchor.FrameIndex,
                openedLength: openedLength, dropThroughUtc: DateTime.MinValue);
        }

        /// <summary>
        /// 續讀同一個<b>還在寫入</b>的段：從已送出的最後一格之後接著播。沒有新影格可播時回 null。
        /// </summary>
        /// <remarks>
        /// 與 <see cref="TryCreate"/> 的差別有三個，每一個都是「不能沿用跳轉路徑」的理由：
        /// 落點不前移到 QCC 的 prime gate（QCC 已在播，前移等於每個 GOP 丟 2–10 秒）；
        /// 不做 <see cref="AlignToKeyframe"/>（第一格不保證帶 SPS/PPS，但 QCC 的解碼器
        /// 已經有參考影格，為了等關鍵影格反而會停住）；丟掉已送出時刻以前的影格
        /// （重開的 ffmpeg 從落點前的關鍵影格開始輸出）。
        /// </remarks>
        public static FrameReader? TryCreateContinuation(
            IQctekDeviceContext context,
            QctekPlaybackSegment segment,
            DateTime? lastSentUtc,
            Action<string>? log,
            string tag)
        {
            if (QctekFrameAnchor.ResolveContinuation(segment, lastSentUtc) is not { } anchor)
            {
                return null;
            }

            var openedLength = FileLength(segment.FilePath);
            var source = context.CreatePlaybackSource(segment.FilePath, anchor.SeekSeconds);
            if (source is null)
            {
                log?.Invoke($"PB {tag}：續讀來源建立失敗（{segment.FilePath}）");
                return null;
            }

            log?.Invoke(
                $"PB {tag}：續讀 {Path.GetFileName(segment.FilePath)} " +
                $"after={(lastSentUtc is { } sent ? sent.ToString("HH:mm:ss.fff") : "（尚未送出）")} " +
                $"seek={anchor.SeekSeconds:F3}s base={anchor.BaseUtc:HH:mm:ss.fff} pts[{anchor.FrameIndex}]");
            return new FrameReader(
                segment, source, anchor.BaseUtc, anchor.FrameIndex,
                openedLength: openedLength,
                dropThroughUtc: lastSentUtc ?? DateTime.MinValue);
        }

        public bool TryNext(out QctekAccessUnit unit, out DateTime frameUtc)
        {
            if (_pushed is { } p)
            {
                _pushed = null;
                unit = p.Unit;
                frameUtc = p.FrameUtc;
                return true;
            }

            while (true)
            {
                // 每一格都回，關鍵影格與 P 影格一視同仁。
                //
                // 真機 live 的 FRAM 流就是這個形狀（docs/qcc-qcv8001-golden.pcapng：
                // 1475 格／113.87 秒 ≈ 13 fps，間隔 p50 76 ms，其中多數是 1064 B 的
                // P 影格，關鍵影格才 24–55 KB）。回放若只挑關鍵影格，等於每 GOP 才送
                // 一格——本機錄影實測 1856 格裡只有 13 個 I 影格（攝影機02\20261202\09\
                // seg-091505237.mp4），換算下來約每 23 秒一張，操作員看到的必然是
                // 定格幻燈片而不是影片。
                //
                // 唯一的例外是「跳轉後的第一格」：QCC 的 pre-roll 需要帶 SPS/PPS 的
                // 關鍵影格才會呼叫 start（見 QctekFrameAnchor 與 AlignToKeyframe），
                // 那一格由呼叫端先對齊，不在這裡處理。
                QctekAccessUnit? next = null;
                lock (_gate)
                {
                    while (_ready.Count == 0 && !_ended && !_stopped)
                    {
                        Monitor.Wait(_gate, 50);
                    }

                    if (_ready.Count > 0)
                    {
                        next = _ready.Dequeue();
                        Monitor.PulseAll(_gate);
                    }
                }

                if (next is null)
                {
                    unit = null!;
                    frameUtc = default;
                    return false;
                }

                var instant = FrameInstant(_auIndex++);
                if (instant <= _dropThroughUtc)
                {
                    // 續讀時 ffmpeg 從「落點前」的關鍵影格開始輸出：那些影格上一輪已經
                    // 送過，再送一次會讓 QCC 的畫面往回跳（時間戳卻只能往前），
                    // 所以直接吃掉、不推進單調時鐘。
                    continue;
                }

                unit = next;
                frameUtc = Monotonic(instant);
                return true;
            }
        }

        public void PushBack(QctekAccessUnit unit, DateTime frameUtc)
        {
            _pushed = (unit, frameUtc);
        }

        public void Dispose()
        {
            _stopped = true;
            lock (_gate)
            {
                Monitor.PulseAll(_gate);
            }

            DisposeQuietly(_source);
        }

        /// <summary>
        /// 送出去的時戳一定嚴格遞增。實測（2026-12-05 00:14，遠端 192.168.1.153 的
        /// <c>seg-160050017.mp4</c>）檔案的<b>前兩個封包同一個 PTS</b>：
        /// <c>16:00:50.017000</c> 與 <c>16:00:50.017011</c>（差 11 微秒）。QCC 的
        /// <c>QC_StreamDec::DecProc</c> 以「秒＋微秒」推進播放時鐘，收到不晚於上一格的
        /// 時戳時那一格既不能播也不會被丟——時鐘就停住，畫面定格而連線還活著。
        /// 這種檔案是錄影端（攝影機或分段收尾）產生的，我們不能改它，只能不把重複的
        /// 時戳送上線路：落後或相等時補一個名目間隔（33 ms）。
        /// </summary>
        private DateTime Monotonic(DateTime instant)
        {
            if (_lastInstant != DateTime.MinValue && instant <= _lastInstant)
            {
                instant = _lastInstant.AddMilliseconds(33);
            }

            _lastInstant = instant;
            return instant;
        }

        /// <summary>
        /// 一格畫面的錄影時刻：基準時刻（段起點）＋檔案自己的封包時間戳，索引從
        /// <see cref="QctekFrameAnchor.FrameIndex"/> 起算；沒有時間戳（或索引超出）時退回
        /// 「影格序號 × 33ms」。
        /// </summary>
        private DateTime FrameInstant(long auIndex)
        {
            var index = _frameIndexBase + auIndex;
            if (Segment.FrameTimes is { Count: > 0 } times)
            {
                if (index >= 0 && index < times.Count && times[(int)index] >= 0)
                {
                    return _instantBaseUtc.AddSeconds(times[(int)index]);
                }

                // 檔案比時間戳清單長（探測被截斷、或分組多出一格）：從最後一個已知時刻
                // 續推，維持單調——回頭或跳躍都會讓 QCC 的進度條抖動。
                if (index >= times.Count && times[^1] >= 0)
                {
                    return _instantBaseUtc
                        .AddSeconds(times[^1])
                        .AddMilliseconds((index - times.Count + 1) * 33);
                }
            }

            return _instantBaseUtc.AddMilliseconds(auIndex * 33);
        }

        /// <summary>檔案目前長度；檔案不在或讀不到時回 -1（「不知道」，不是「零」）。</summary>
        private static long FileLength(string path)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.Length : -1;
            }
            catch (Exception)
            {
                // 錄影端正在寫、防毒掃描中：量不到就不續讀，等下一次 READFILE 再試。
                return -1;
            }
        }
    }

    /// <summary>
    /// 正在錄的 tmp 段讀到 EOF 時，判斷要不要「重新查一次段、從新影格接著讀」。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>為什麼不能只把 EOF 當成段尾。</b>錄影端每分鐘寫幾十 MB 到一個 <c>.tmp</c>，
    /// ffmpeg 讀到「現在寫到哪裡」就會結束；這不是播完，只是位元組還沒進來。原本這裡
    /// 直接回 <c>NO DATA</c>，而 QCC 的讀檔器把 <c>NO DATA</c> 當成讀檔失敗
    /// （<c>QC_IPCAM_Aver.dll dvrProxy_pb::ReadFileResponseQCV8001</c> 回 -200 →
    /// <c>access_remote.cpp(L:536) program fail!</c>），操作員看到「播幾格就停住」，
    /// 兩邊日誌只有一行 NO DATA。
    /// </para>
    /// <para>
    /// 三個條件缺一不可：①檔案真的變大了（沒有新位元組就重開只會空轉）；②重新查到的段
    /// 還是<b>同一個檔名</b>（已改名成 final 時走既有的換段路徑，那條會用索引段長重新定位）；
    /// ③新的封包時刻表裡有「晚於最後送出時刻」的影格（只有檔案長大、影格還沒成形時不要重開）。
    /// </para>
    /// </remarks>
    /// <summary>
    /// 續讀一個還在寫入的 tmp 段：三種結果決定呼叫端下一步（成功／再等／換段）。
    /// </summary>
    private enum ResumeOutcome
    {
        /// <summary>
        /// 不是 tmp 段，或段落已經換掉（改名成正式檔、被汰除）：走既有的換段路徑。
        /// </summary>
        NotTemporary,

        /// <summary>
        /// 還是同一個 tmp 段，但新位元組還沒形成「晚於最後送出時刻」的影格。
        /// </summary>
        Waiting,

        /// <summary>已重新開啟來源，接著播。</summary>
        Resumed,
    }

    /// <summary>
    /// 這一段之後還有沒有「下一段」已經可以播（索引有列、檔案也在）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 錄影端換段時，舊的 tmp 段不會立刻收尾：ffmpeg 停在那裡等 RTSP 逾時才結束，
    /// 索引列還是 <c>tmp</c>、檔案也不再長大，而<b>下一段已經開始寫了</b>。實測
    ///（2026-12-14 10:12 本機 5171，攝影機03）：舊段 <c>seg-020726993</c> 的內容停在
    /// 02:12:26，下一段 <c>seg-021233898</c> 早在 02:12:33 就開始錄，但舊段直到 02:12:50
    /// 才改名；這 24 秒裡 session 一直掛在「tmp 段讀到目前寫到的位置」等舊段長大，
    /// 操作員看到的就是每五分鐘一次、每次兩三秒的定格。
    /// </para>
    /// <para>
    /// 判準用既有的 <see cref="FindNextSegment"/>（它會排除「同一段」），所以不會把
    /// 自己當成下一段；<c>FrameTimes</c> 有快取（路徑＋長度＋mtime），檔案沒長大時
    /// 每 2.5 秒的這一問不會重跑 ffprobe。
    /// </para>
    /// </remarks>
    private static bool HasNewerSegment(IQctekDeviceContext context, QctekPlaybackSegment segment)
        => FindNextSegment(context, segment.ChannelIndex, SegmentEndOf(segment), segment) is not null;

    /// <summary>
    /// 續讀一個還在寫入的 tmp 段：從「已送出的最後一格之後」的第一格接著播。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 三個條件缺一不可：①檔案真的變大了（沒有新位元組就重開只會空轉）；②重新查到的段
    /// 還是<b>同一個檔名</b>（已改名成 final 時走既有的換段路徑，那條會用索引段長重新定位）；
    /// ③新的封包時刻表裡有「晚於最後送出時刻」的影格（只有檔案長大、影格還沒成形時不要重開）。
    /// </para>
    /// <para>
    /// ②③沒有成立時不是「段尾」：影格隨時會寫進來，呼叫端要掛著 READFILE 再等一輪
    /// （<see cref="ResumeOutcome.Waiting"/>），而不是回 <c>NO DATA</c>。
    /// </para>
    /// </remarks>
    private static ResumeOutcome TryResumeTemporary(
        IQctekDeviceContext context,
        FrameReader reader,
        Action<string>? log,
        long session,
        out FrameReader resumed)
    {
        resumed = null!;
        var segment = reader.Segment;
        if (!segment.IsTemporary)
        {
            return ResumeOutcome.NotTemporary;
        }

        var lastSent = reader.LastSent;
        var refreshed = context.FindSegmentCovering(segment.ChannelIndex, lastSent ?? segment.StartUtc);
        if (refreshed is null ||
            !refreshed.IsTemporary ||
            !string.Equals(refreshed.FilePath, segment.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            // 改名成正式檔（或整段被汰除）＝這一段真的結束了，交給換段路徑用索引段長定位。
            return ResumeOutcome.NotTemporary;
        }

        var grown = reader.GrownBytes();
        if (grown <= 0)
        {
            return HasNewerSegment(context, segment) ? ResumeOutcome.NotTemporary : ResumeOutcome.Waiting;
        }

        var next = FrameReader.TryCreateContinuation(
            context, refreshed, lastSent, log, $"#{session}");
        if (next is null)
        {
            return HasNewerSegment(context, segment) ? ResumeOutcome.NotTemporary : ResumeOutcome.Waiting;
        }

        resumed = next;
        Log(
            log,
            $"PB #{session}：tmp 段又長大了 {grown} bytes，" +
            $"從 {(lastSent is { } sent ? sent.ToString("HH:mm:ss.fff") : "（尚未送出）")} 之後續讀");
        return ResumeOutcome.Resumed;
    }

    /// <summary>
    /// 丟掉開頭不帶 SPS/PPS 的影格，讓送出的第一格是關鍵影格（見呼叫端的說明）。
    /// 正常情況（<c>-ss</c> 的 copy 輸出、或段首）第一格就是關鍵影格，這裡什麼都不做；
    /// 整段都沒有關鍵影格時會讀到檔尾，由上層走「段讀完」那條路。
    /// </summary>
    /// <remarks>
    /// 只影響<b>第一格</b>。<see cref="FrameReader.TryNext"/> 之後會照常交出 P 影格——
    /// 真機的 FRAM 流本來就是連續影格，只送關鍵影格會讓畫面變成每 GOP 一張的幻燈片。
    /// </remarks>
    private static void AlignToKeyframe(FrameReader reader)
    {
        while (reader.TryNext(out var unit, out var frameUtc))
        {
            if (unit.Block1.Length > 0)
            {
                reader.PushBack(unit, frameUtc);
                return;
            }
        }
    }

    /// <summary>一直讀到一條 NUL 結尾的文字命令；對端關閉回 null。</summary>
    private static string? ReadCommand(
        NetworkStream network,
        NemoSessionLoop.FrameBuffer command,
        byte[] buffer,
        Action<string>? log)
    {
        while (true)
        {
            var nul = command.Span.IndexOf((byte)0);
            if (nul >= 0)
            {
                var text = Encoding.ASCII.GetString(command.Span[..nul]).TrimEnd('\r', '\n');
                command.Consume(nul + 1);
                return text;
            }

            var count = network.Read(buffer, 0, buffer.Length);
            if (count == 0)
            {
                Log(log, "PB：對端關閉連線");
                return null;
            }

            command.Append(buffer.AsSpan(0, count));
        }
    }

    /// <summary>
    /// 找 <paramref name="fromUtc"/> 起的可播放段。<paramref name="previous"/>（剛播完或
    /// 剛試過的那一段）再被找回來時，改用<b>索引覆蓋範圍之外</b>的位置再找一次——還是
    /// 同一段就回 null，絕不重播同一個檔案。
    /// </summary>
    /// <remarks>
    /// 為什麼不在段尾推進點直接越過索引 end_time：推進點以檔案內容為準（
    /// <see cref="SegmentEndOf"/>），索引段長在舊索引上可能是牆鐘壞值（實測 6853 秒），
    /// 拿它推進會把後面整段錄影跳過。而索引的 end_time（段長＝探測的檔案長度）比
    /// 檔案最後一格晚幾十毫秒（muxer 收尾開銷），<c>FindSegmentCovering</c> 的半開
    /// 區間 [start, end) 會再命中同一段——實測（2026-11-22）16:17:40 → 16:22:40 →
    /// 16:27:40 同檔重啟，QCC 的進度條永遠走不出第一段，看起來像「回放卡住」。
    /// 所以推進點維持檔案內容，同一段再回來時才以索引覆蓋之外重找；索引段長是
    /// 壞值時最多往前跳到下一個合理位置，仍比重播同一個檔案好。
    /// </remarks>
    private static QctekPlaybackSegment? FindNextSegment(
        IQctekDeviceContext context,
        int channelIndex,
        DateTime fromUtc,
        QctekPlaybackSegment? previous)
    {
        var segment = context.FindSegmentCovering(channelIndex, fromUtc)
            ?? context.FindSegmentFrom(channelIndex, fromUtc);
        if (segment is null || previous is null || !SameSegment(segment, previous))
        {
            return segment;
        }

        var afterEnd = previous.StartUtc.AddSeconds(
            previous.DurationSeconds is > 0 and <= QctekPlaybackWindow.MaxSegmentSeconds
                ? previous.DurationSeconds
                : 300).AddMilliseconds(1);
        var next = context.FindSegmentCovering(channelIndex, afterEnd)
            ?? context.FindSegmentFrom(channelIndex, afterEnd);
        return SameSegment(next, previous) ? null : next;
    }

    private static bool SameSegment(QctekPlaybackSegment? a, QctekPlaybackSegment? b)
        => a is not null
           && b is not null
           && a.StartUtc == b.StartUtc
           && string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 段的結束時刻。口徑與 OPENFILE 的「是否在要求小時內」共用
    /// <see cref="QctekPlaybackWindow.EndOf"/>，避免回放與開檔對同一段長出兩種答案。
    /// </summary>
    private static DateTime SegmentEndOf(QctekPlaybackSegment segment)
        => QctekPlaybackWindow.EndOf(segment);

    private static bool TryParseSeekMilliseconds(string text, out long milliseconds)
    {
        var number = System.Text.RegularExpressions.Regex.Match(
            text, @"-?\d+", System.Text.RegularExpressions.RegexOptions.Compiled);
        milliseconds = 0;
        return number.Success && long.TryParse(number.Value, out milliseconds);
    }

    /// <summary>
    /// QC_Server.dll <c>FUN_18000bd90</c>（REA 568c0ce2, x86_64）：讀檔/seek 無資料時，
    /// format==2 回 <c>1F \r\nMSG:</c>（0x26 bytes）；否則回 <c>NO DATA</c>（8 bytes，含 NUL），
    /// 並由 <c>FUN_18000bb50</c> 記錄 <c>{QCV} OpenReadFile out</c> 後結束讀檔處理。
    /// QCV8001 回放走 FRAM（format==1），因此這裡回 NO DATA。
    /// </summary>
    private static readonly byte[] NoDataBytes = "NO DATA\0"u8.ToArray();

    private static void WriteNoData(NetworkStream network)
        => network.Write(NoDataBytes, 0, NoDataBytes.Length);

    private static void DisposeQuietly(IQctekLiveSource source)
    {
        try
        {
            source.DisposeAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
        }
    }

    private static void Log(Action<string>? log, string message) => log?.Invoke(message);
}
