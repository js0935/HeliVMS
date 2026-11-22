using System.Net.Sockets;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Live;

/// <summary>
/// QCC 遠端回放的通道：OPENFILE 授權成功後，從錄影檔讀幀包 FRAM（時戳＝錄影時刻），
/// 同時輪詢 SEEKFILE／CLOSEFILE 文字命令。
/// </summary>
/// <remarks>
/// <para>
/// 幀流與 live 完全相同的 FRAM 格式（QCC 端直接重用
/// <c>dvrProxy_live::readQCV8001frame</c>）；差異在時戳——回放的時戳是<b>錄影時刻</b>
/// （過去的時間），QCC 的回放進度條靠它排程，與 live 的「寫出時牆鐘」刻意不同。
/// </para>
/// <para>
/// SEEKFILE/CLOSEFILE 是文字命令（NUL 結尾），與幀流共用同一條連線——以
/// <see cref="NetworkStream.DataAvailable"/> 輪詢，與 live 的 keepalive 同一模型。
/// SEEKFILE 的秒數語意（相對/絕對）待真機抓包驗證，目前以「檔案起點的絕對秒」實作。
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
    /// <summary>主迴圈：從 <paramref name="first"/> 開始逐段輸出幀流，直到對端關閉或 CLOSEFILE。</summary>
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

        // 剛播完（或剛試過建立來源）的那一段。段尾推進點是「檔案最後一格的時刻」，
        // 比索引的 end_time 晚了會再命中同一段（見 <see cref="FindNextSegment"/>）；
        // SEEKFILE 之後清掉——跳轉回同一段是合法操作，不是重播 bug。
        QctekPlaybackSegment? streamed = null;

        try
        {
            while (true)
            {
                // 1) 輪詢 SEEKFILE／CLOSEFILE（文字命令，NUL 結尾）。
                while (network.DataAvailable)
                {
                    var n = network.Read(buffer, 0, buffer.Length);
                    if (n == 0)
                    {
                        Log(log, $"PB：對端關閉連線");
                        return;
                    }

                    command.Append(buffer.AsSpan(0, n));
                    while (TryTakeCommand(command, out var text))
                    {
                        log?.Invoke($"PB ← {text}");
                        if (text.StartsWith("CLOSEFILE", StringComparison.Ordinal))
                        {
                            WriteOk(network);
                            Log(log, "PB：CLOSEFILE");
                            return;
                        }

                        if (text.StartsWith("SEEKFILE", StringComparison.Ordinal) &&
                            TryParseSeekSeconds(text, out var seconds))
                        {
                            fromUtc = first.StartUtc.AddSeconds(seconds);
                            streamed = null;
                            log?.Invoke($"PB ← SEEKFILE {seconds}s");
                        }
                    }
                }

                // 2) 從 fromUtc 的段開始輸出幀流（段尾自動接下一段）。
                var segment = FindNextSegment(context, first.ChannelIndex, fromUtc, streamed);
                if (segment is null)
                {
                    Log(log, $"PB：{fromUtc:HH:mm:ss} 之後沒有錄影，結束回放");
                    return;
                }

                StreamSegment(
                    network, context, segment, log,
                    () => network.DataAvailable,
                    () =>
                    {
                        var n = network.Read(buffer, 0, buffer.Length);
                        if (n == 0)
                        {
                            return (string?)null;
                        }

                        command.Append(buffer.AsSpan(0, n));
                        return TryTakeCommand(command, out var t) ? t : string.Empty;
                    },
                    out var nextFrom,
                    out var seeked);

                if (nextFrom is null)
                {
                    return; // CLOSEFILE 或對端關閉
                }

                fromUtc = nextFrom.Value;
                streamed = seeked ? null : segment;
            }
        }
        catch (Exception ex)
        {
            Log(log, $"PB：連線結束：{ex.Message}");
        }
    }

    /// <summary>
    /// 輸出一個段的幀流：ffmpeg 讀錄影檔 → AU → FRAM（時戳＝段起始＋檔案自己的封包時刻）；
    /// 段讀完回下一個起點；途中偵測 SEEK/CLOSE 回控制訊號。
    /// </summary>
    private static DateTime? StreamSegment(
        NetworkStream network,
        IQctekDeviceContext context,
        QctekPlaybackSegment segment,
        Action<string>? log,
        Func<bool> dataAvailable,
        Func<string?> readCommand,
        out DateTime? nextFrom,
        out bool seeked)
    {
        nextFrom = null;
        seeked = false;
        var source = context.CreatePlaybackSource(segment.FilePath);
        if (source is null)
        {
            log?.Invoke($"PB：錄影檔來源建立失敗（{segment.FilePath}）");

            // 往前推進到這一段的結尾，不要回 segment.StartUtc：那會讓外層重新找到
            // 同一段、再一次建立失敗，形成沒有輸出的忙迴圈（日誌每毫秒一行）。
            // 索引 end_time 比檔案內容晚而再次命中同一段時，由外層的
            // FindNextSegment 越過索引覆蓋範圍，這裡維持「檔案內容為準」。
            nextFrom = SegmentEndOf(segment);
            return nextFrom;
        }

        try
        {
            var output = source.Output;
            var grouper = new QctekH264AccessUnitGrouper();
            var buffer = new byte[64 * 1024];
            var auIndex = 0L;

            void Emit(List<QctekAccessUnit> units)
            {
                foreach (var unit in units)
                {
                    var frameUtc = FrameInstant(segment, auIndex++);
                    var packet = QctekLivePackets.Data(
                        segment.ChannelIndex,
                        unit.Block1,
                        unit.Block2,
                        unit.Video,
                        new DateTimeOffset(frameUtc).ToUnixTimeSeconds(),
                        QctekTimestamps.MicrosecondOfSecond(frameUtc));
                    network.Write(packet, 0, packet.Length);
                }
            }

            while (true)
            {
                // 命令優先：幀流中每個 AU 之間檢查一次 SEEK/CLOSE。
                if (dataAvailable())
                {
                    var text = readCommand();
                    if (text is null)
                    {
                        return null; // 對端關閉
                    }

                    if (text.Length > 0)
                    {
                        log?.Invoke($"PB ← {text}");
                        if (text.StartsWith("CLOSEFILE", StringComparison.Ordinal))
                        {
                            WriteOk(network);
                            Log(log, "PB：CLOSEFILE（幀流中）");
                            return null;
                        }

                        if (text.StartsWith("SEEKFILE", StringComparison.Ordinal) &&
                            TryParseSeekSeconds(text, out var seconds))
                        {
                            nextFrom = segment.StartUtc.AddSeconds(seconds);
                            seeked = true; // 跳轉回同一段是合法操作，外層不得當成重播
                            return nextFrom; // 重定位：回呼端以新時刻重找段
                        }
                    }
                }

                var count = output.Read(buffer, 0, buffer.Length);
                if (count == 0)
                {
                    break; // 段讀完
                }

                Emit(grouper.Append(buffer.AsSpan(0, count)));
            }

            // 最後一個 AU 只看得到自己的第一個 slice，沒有「下一個 AU」能觸發分組完成；
            // 不 Flush 就是每一段都少一格，而且沒有任何錯誤。
            Emit(grouper.Flush());

            // 段讀完：下一段從這一段的<b>實際</b>結尾開始（舊版硬寫 5 分鐘，分段設 60 秒時
            // 每接一次就跳過四分鐘的錄影）。段長未知才退回 300 秒。
            // 索引 end_time（段長＝探測的檔案長度）比檔案最後一格晚幾十毫秒（muxer
            // 收尾開銷）而讓下一輪查找再次命中同一段時，由外層的 FindNextSegment
            // 越過索引覆蓋範圍——推進點本身維持「檔案內容為準」，索引段長可能是
            // 牆鐘壞值（實測 6853 秒），拿它推進會整段跳過後面的錄影。
            nextFrom = SegmentEndOf(segment);
            seeked = false;
            return nextFrom;
        }
        finally
        {
            DisposeQuietly(source);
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

    /// <summary>從累積緩衝取一條 NUL 結尾的文字命令；不足時回 false。</summary>
    private static bool TryTakeCommand(NemoSessionLoop.FrameBuffer buffer, out string text)
    {
        var span = buffer.Span;
        var nul = span.IndexOf((byte)0);
        if (nul < 0)
        {
            text = string.Empty;
            return false;
        }

        text = System.Text.Encoding.ASCII.GetString(span[..nul]).TrimEnd('\r', '\n');
        buffer.Consume(nul + 1);
        return true;
    }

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
