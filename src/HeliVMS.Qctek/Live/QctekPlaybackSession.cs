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
/// </remarks>
public static class QctekPlaybackSession
{
    /// <summary>主迴圈：一次處理一條文字命令；READFILE 回一格 FRAM，直到 CLOSEFILE／斷線。</summary>
    public static void RunSync(
        Stream stream,
        QctekPlaybackSegment first,
        IQctekDeviceContext context,
        Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(context);

        if (stream is not NetworkStream network)
        {
            throw new ArgumentException("回放通道需要可輪詢的 NetworkStream。", nameof(stream));
        }

        var fromUtc = first.StartUtc;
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
                    if (TryParseSeekSeconds(text, out var seconds))
                    {
                        // 語意未定，沿用舊口徑：目前段的起點（第一段時就是 first.StartUtc）
                        // 加該數字秒。不改成 ms、不改成「距目前播放頭」——那是猜。
                        var seekBase = reader?.Segment.StartUtc ?? first.StartUtc;
                        fromUtc = seekBase.AddSeconds(seconds);
                        streamed = null;
                        reader?.Dispose();
                        reader = null;
                        log?.Invoke($"PB ← SEEKFILE {seconds}s");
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
                        Log(log, $"PB：{fromUtc:HH:mm:ss} 之後沒有錄影，結束回放");
                        return;
                    }

                    reader = FrameReader.TryCreate(context, segment, log);
                    if (reader is null)
                    {
                        // ffmpeg 不在 PATH 或檔案被鎖住：往前推進到這一段的結尾，
                        // 不要用同一個 fromUtc 無限重試（舊版曾每毫秒建立一次來源）。
                        streamed = segment;
                        fromUtc = SegmentEndOf(segment);
                        pendingRead = true;
                        continue;
                    }
                }

                // 2) 一個 READFILE 只回一格：多給一格就會撞上 QCC 的 frame slot lock。
                if (reader.TryNext(out var unit, out var frameUtc))
                {
                    var packet = QctekLivePackets.Data(
                        first.ChannelIndex,
                        unit.Block1,
                        unit.Block2,
                        unit.Video,
                        new DateTimeOffset(frameUtc).ToUnixTimeSeconds(),
                        QctekTimestamps.MicrosecondOfSecond(frameUtc));
                    network.Write(packet, 0, packet.Length);
                    continue;
                }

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

        private FrameReader(QctekPlaybackSegment segment, IQctekLiveSource source)
        {
            Segment = segment;
            _source = source;
        }

        public QctekPlaybackSegment Segment { get; }

        public static FrameReader? TryCreate(
            IQctekDeviceContext context, QctekPlaybackSegment segment, Action<string>? log)
        {
            var source = context.CreatePlaybackSource(segment.FilePath);
            if (source is null)
            {
                log?.Invoke($"PB：錄影檔來源建立失敗（{segment.FilePath}）");
                return null;
            }

            return new FrameReader(segment, source);
        }

        public bool TryNext(out QctekAccessUnit unit, out DateTime frameUtc)
        {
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
            frameUtc = FrameInstant(Segment, _auIndex++);
            return true;
        }

        public void Dispose() => DisposeQuietly(_source);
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
    /// 一格畫面的錄影時刻：段起始＋檔案自己的封包時間戳；沒有時間戳（或索引超出）時
    /// 退回「影格序號 × 33ms」的舊節奏。
    /// </summary>
    private static DateTime FrameInstant(QctekPlaybackSegment segment, long auIndex)
    {
        if (segment.FrameTimes is { Count: > 0 } times && auIndex >= 0 && auIndex < times.Count)
        {
            var offset = times[(int)auIndex];
            if (offset >= 0)
            {
                return segment.StartUtc.AddSeconds(offset);
            }
        }

        return segment.StartUtc.AddMilliseconds(auIndex * 33);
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

    private static bool TryParseSeekSeconds(string text, out long seconds)
    {
        var number = System.Text.RegularExpressions.Regex.Match(
            text, @"-?\d+", System.Text.RegularExpressions.RegexOptions.Compiled);
        seconds = 0;
        return number.Success && long.TryParse(number.Value, out seconds);
    }

    private static void WriteOk(NetworkStream network)
    {
        var ok = "OK \0"u8.ToArray();
        network.Write(ok, 0, ok.Length);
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
