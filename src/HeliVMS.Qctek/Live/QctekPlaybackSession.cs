using System.Net.Sockets;
using System.Text;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Live;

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
/// SEEKFILE 的數字語意（相對／絕對）仍未定，不猜單位：維持「當日 00:00:00＋該數字秒」
/// 的舊口徑，等真機抓包驗證再改。FRAM 格式與 live 完全相同（QCC 端共用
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
/// SEEKFILE 之後的起點<b>不是跳轉目標</b>：<c>-ss</c> 的 copy 輸出從「落點前最後一個
/// 關鍵影格」開始（實測見 <see cref="QctekFrameAnchor"/>），所以第一格的索引與時戳都由
/// 關鍵影格表決定。少了這一步，每一格都比真實錄影時刻晚最多一整個 GOP，而且第一格
/// 恰好等於目標——QCC 的預捲因此永遠啟動不了（<c>access_remote.cpp(L:75)</c>）。
/// </para>
/// </remarks>
public static class QctekPlaybackSession
{
    /// <summary>主迴圈：一次處理一條文字命令；READFILE 回一格 FRAM，直到 CLOSEFILE／斷線。</summary>
    public static void RunSync(
        Stream stream,
        QctekPlaybackSegment first,
        IQctekDeviceContext context,
        Action<string>? log,
        DateTime? seekBaseUtc = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(context);

        if (stream is not NetworkStream network)
        {
            throw new ArgumentException("回放通道需要可輪詢的 NetworkStream。", nameof(stream));
        }

        var fromUtc = first.StartUtc;
        var seekBase = seekBaseUtc ?? first.StartUtc;
        var command = new NemoSessionLoop.FrameBuffer();
        var buffer = new byte[4096];

        // 剛讀完（或剛試過建立來源）的那一段。段尾推進點是「檔案最後一格的時刻」，
        // 比索引的 end_time 早幾十毫秒，FindNextSegment 會再找到同一段——那是重播 bug，
        // 由 streamed 越過它；SEEKFILE 之後清掉，跳轉回同一段是合法操作。
        QctekPlaybackSegment? streamed = null;
        FrameReader? reader = null;

        // 段尾／來源失敗時，把「這一個 READFILE」留著問下一段：QCC 的 pending 旗標
        // 只會在收到一格 FRAM 後清除，不回任何東西會讓它永遠等下去。
        var pendingRead = false;
        var sentFrames = 0L;

        Log(log, $"PB：開始回放 ch={first.ChannelIndex} from={fromUtc:O} seekBase={seekBase:O} file={first.FilePath}");

        try
        {
            while (true)
            {
                var text = pendingRead
                    ? "READFILE"
                    : ReadCommand(network, command, buffer, log);
                pendingRead = false;

                if (text is null)
                {
                    Log(log, $"PB：結束（對端關閉），已送 {sentFrames} 幀");
                    return; // 對端關閉（ReadCommand 已留原因是「連線結束」還是「對端關閉」）
                }

                if (text.StartsWith("CLOSEFILE", StringComparison.Ordinal))
                {
                    WriteOk(network);
                    Log(log, "PB：CLOSEFILE");
                    return;
                }

                if (text.StartsWith("SEEKFILE", StringComparison.Ordinal))
                {
                    if (TryParseSeekMilliseconds(text, out var milliseconds))
                    {
                        // 語意未定，沿用舊口徑：目前段的起點（第一段時就是 first.StartUtc）
                        // 加該數字秒。不改成 ms、不改成「距目前播放頭」——那是猜。
                        // QC_IPCAM_Aver.dll (REA 13aaaaf5, x86_64): SeekFile sends SEEKFILE %d ms,
                        // sets pending gate (+0x28/+0x2c=9). ReadFileResponseQCV8001 clears pending
                        // on FRAM. Reply with one FRAM for the seek target; without it QCC never
                        // sends READFILE again (153: SEEKFILE 2500000 got no FRAM, then timed out).
                        fromUtc = seekBase.AddMilliseconds(milliseconds);
                        streamed = null;
                        reader?.Dispose();
                        reader = null;
                        pendingRead = true;
                        log?.Invoke($"PB ← SEEKFILE {milliseconds}ms → {fromUtc:u}");
                    }
                    else
                    {
                        log?.Invoke($"PB ← {text}（讀不懂的 SEEKFILE，忽略）");
                    }

                    continue;
                }

                if (!text.StartsWith("READFILE", StringComparison.Ordinal))
                {
                    log?.Invoke($"PB ← {text}（未知命令，忽略）");
                    continue;
                }

                log?.Invoke($"PB ← {text}");

                // 1) 確保目前位置有可讀的段來源（跨段時在這裡換段，與命令同一個執行緒）。
                if (reader is null)
                {
                    var segment = FindNextSegment(context, first.ChannelIndex, fromUtc, streamed);
                    if (segment is null)
                    {
                        // QC_Server.dll FUN_18000bd90 (REA 568c0ce2, x86_64): 無資料時回 NO DATA，
                        // FUN_18000bb50 記錄 {QCV} OpenReadFile out 並結束回放處理。
                        // QC_IPCAM_Aver.dll dvrProxy_pb::ReadFileResponseQCV8001/readQCV8001frame
                        // (REA 13aaaaf5, x86_64): 讀到 "NO DATA" 會回傳 -200，清除 pending gate 並
                        // 回呼 no-data。這裡必須回應 pending READFILE/SEEKFILE，否則 QCC 端 pending
                        // 旗標卡住（153 實測 SEEKFILE 越界後 READFILE/CLOSEFILE 逾時）。
                        // 回 NO DATA 後繼續等命令：客戶端可再送 SEEKFILE/CLOSEFILE/READFILE。
                        WriteNoData(network);
                        Log(log, $"PB：{fromUtc:HH:mm:ss} 之後沒有錄影，回 NO DATA");
                        continue;
                    }

                    reader = FrameReader.TryCreate(context, segment, fromUtc, log);
                    if (reader is null)
                    {
                        // 來源打不開（ffmpeg 不在、檔案壞掉）時不能沉默：沿用 pendingRead，
                        // 跳過這一段繼續找下一段；若之後無段可播，由 no-segment 路徑回 NO DATA。
                        Log(log, $"PB：段來源建立失敗，跳過 {segment.FilePath}");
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
                    // 只丟掉開頭不帶參數集的影格，不再用時刻比較：時戳改成「段起點＋檔案 pts」
                    //（見 QctekFrameAnchor）之後，落點那一格的時刻本來就早於 SEEKFILE 目標，
                    // 照舊的 `fUtc >= fromUtc` 會把那一格與整個 GOP 的 P-frame 一起跳過，
                    // 第一個送出的變成下一個關鍵影格——畫面憑空少掉一個 GOP 的錄影。
                    AlignToKeyframe(reader);
                }

                // 2) 一個 READFILE 只回一格：多給一格就會撞上 QCC 的 frame slot lock。
                if (reader.TryNext(out var unit, out var frameUtc))
                {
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
                    if (sentFrames < 10 || sentFrames % 30 == 0)
                    {
                        Log(log, $"PB → FRAM #{sentFrames} {frameUtc:O} {packet.Length}B ch={first.ChannelIndex} b1={unit.Block1.Length}");
                    }

                    sentFrames++;
                    continue;
                }

                Log(log, $"PB：READFILE 無可送影格（seg={reader.Segment.FilePath}, sent={sentFrames}）");
                // 3) 段讀完：記住它、推進到實際結尾，再用同一個 READFILE 取下一段第一格。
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
            Log(log, $"PB：連線結束：{ex.Message}");
        }
        finally
        {
            reader?.Dispose();
        }
    }

    /// <summary>
    /// 目前段的一格一取reader：ffmpeg 輸出 → AU 分組 → 待發佇列。一次 <see cref="TryNext"/>
    /// 只交出一格；組不出新 AU 時才阻塞讀本機 ffmpeg 的輸出（QCC 那邊的 READFILE 節奏
    /// 自然成為回放速度，不需要額外 pacing）。
    /// </summary>
    private sealed class FrameReader : IDisposable
    {
        private readonly IQctekLiveSource _source;
        private readonly QctekH264AccessUnitGrouper _grouper = new();
        private readonly Queue<QctekAccessUnit> _ready = new();
        private readonly byte[] _buffer = new byte[64 * 1024];
        private bool _ended;
        private long _auIndex;
        private readonly DateTime _instantBaseUtc;
        private readonly int _frameIndexBase;
        private (QctekAccessUnit Unit, DateTime FrameUtc)? _pushed;

        private FrameReader(
            QctekPlaybackSegment segment,
            IQctekLiveSource source,
            DateTime instantBaseUtc,
            int frameIndexBase)
        {
            Segment = segment;
            _source = source;
            _instantBaseUtc = instantBaseUtc;
            _frameIndexBase = frameIndexBase;
        }

        public QctekPlaybackSegment Segment { get; }

        /// <summary>
        /// <paramref name="fromUtc"/> 落在段內時，交給 ffmpeg 的 <c>-ss</c> 做索引快轉；
        /// 之後每一格的錄影時刻由 <see cref="QctekFrameAnchor"/> 決定——<c>-ss</c> 的
        /// copy 輸出從「落點前最後一個關鍵影格」開始，所以基準是段起點、索引是那一格，
        /// 不是跳轉目標。從段頭播時索引就是 0。
        /// </summary>
        public static FrameReader? TryCreate(
            IQctekDeviceContext context,
            QctekPlaybackSegment segment,
            DateTime fromUtc,
            Action<string>? log)
        {
            var seekSeconds = Math.Max(0, (fromUtc - segment.StartUtc).TotalSeconds);
            var source = context.CreatePlaybackSource(segment.FilePath, seekSeconds);
            if (source is null)
            {
                log?.Invoke($"PB：錄影檔來源建立失敗（{segment.FilePath}）");
                return null;
            }

            var anchor = QctekFrameAnchor.Resolve(segment, seekSeconds, fromUtc);
            log?.Invoke(
                $"PB：段基準 {Path.GetFileName(segment.FilePath)} seek={seekSeconds:F3}s " +
                $"base={anchor.BaseUtc:HH:mm:ss.fff} pts[{anchor.FrameIndex}]");
            return new FrameReader(segment, source, anchor.BaseUtc, anchor.FrameIndex);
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

            while (_ready.Count == 0)
            {
                if (_ended)
                {
                    unit = null!;
                    frameUtc = default;
                    return false;
                }

                var count = _source.Output.Read(_buffer, 0, _buffer.Length);
                if (count == 0)
                {
                    _ended = true;
                    // 最後一格只看得到自己的第一個 slice，沒有「下一個 AU」能觸發分組完成；
                    // 不 Flush 就是每一段都少一格，而且沒有任何錯誤。
                    foreach (var last in _grouper.Flush())
                    {
                        _ready.Enqueue(last);
                    }
                }
                else
                {
                    foreach (var completed in _grouper.Append(_buffer.AsSpan(0, count)))
                    {
                        _ready.Enqueue(completed);
                    }
                }
            }

            unit = _ready.Dequeue();
            frameUtc = FrameInstant(_auIndex++);
            return true;
        }

        public void PushBack(QctekAccessUnit unit, DateTime frameUtc)
        {
            _pushed = (unit, frameUtc);
        }

        public void Dispose() => DisposeQuietly(_source);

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
    }

    /// <summary>
    /// 丟掉開頭不帶 SPS/PPS 的影格，讓送出的第一格是關鍵影格（見呼叫端的說明）。
    /// 正常情況（<c>-ss</c> 的 copy 輸出、或段首）第一格就是關鍵影格，這裡什麼都不做；
    /// 整段都沒有關鍵影格時會讀到檔尾，由上層走「段讀完」那條路。
    /// </summary>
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
            previous.DurationSeconds is > 0 and <= MaxSegmentSeconds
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
    /// 段的結束時刻。檔案自己的最後一格就是內容的真實長度，優先採用；沒有時間戳時才用
    /// 索引的段長（那是牆鐘，睡眠／校時之後會長成好幾小時——那種值一律當壞值，
    /// 退回 300 秒），兩者都沒有才回到舊的 5 分鐘假設。
    /// </summary>
    private static DateTime SegmentEndOf(QctekPlaybackSegment segment)
    {
        if (segment.FrameTimes is { Count: > 0 } times && times[^1] > 0)
        {
            return segment.StartUtc.AddSeconds(times[^1]);
        }

        if (segment.DurationSeconds is > 0 and <= MaxSegmentSeconds)
        {
            return segment.StartUtc.AddSeconds(segment.DurationSeconds);
        }

        return segment.StartUtc.AddSeconds(300);
    }

    /// <summary>合理的單段長度上限（小時合併檔約 3600 秒；再大的值只可能是索引壞掉）。</summary>
    private const double MaxSegmentSeconds = 3660;

    private static bool TryParseSeekMilliseconds(string text, out long milliseconds)
    {
        var number = System.Text.RegularExpressions.Regex.Match(
            text, @"-?\d+", System.Text.RegularExpressions.RegexOptions.Compiled);
        milliseconds = 0;
        return number.Success && long.TryParse(number.Value, out milliseconds);
    }

    private static void WriteOk(NetworkStream network)
    {
        var ok = "OK \0"u8.ToArray();
        network.Write(ok, 0, ok.Length);
    }

    /// <summary>
    /// QC_Server.dll <c>FUN_18000bd90</c>（REA 568c0ce2, x86_64）：讀檔/seek 無資料時，
    /// format==2 回 <c>1F \r\nMSG:</c>（0x26 bytes）；否則回 <c>NO DATA</c>（8 bytes，含 NUL），
    /// 並由 <c>FUN_18000bb50</c> 記錄 <c>{QCV} OpenReadFile out</c> 後結束讀檔處理。
    /// QCV8001 回放走 FRAM（format==1），因此這裡回 NO DATA。
    /// </summary>
    private static void WriteNoData(NetworkStream network)
    {
        var noData = "NO DATA\0"u8.ToArray();
        network.Write(noData, 0, noData.Length);
    }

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
