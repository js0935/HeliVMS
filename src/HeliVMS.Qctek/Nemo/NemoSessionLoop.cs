using System.Net.Sockets;
using System.Text;
using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Nemo;

/// <summary>
/// 單一連線的 NEMO 讀寫迴圈（同步核心）：分幀交給 <see cref="QctekSession"/>，
/// 這裡只負責「讀進累積緩衝 → 消耗 → 寫回回應」。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼是<b>同步</b>I/O：QCC 的即時影像狀態機以 33ms 為週期輪詢，挑戰與 OK 的回應
/// 只要跨過一個週期（實測 >33ms 就會），QCC 便在授權成功後立刻關線（OK 之後 0.6ms 發
/// FIN），即時影像永遠黑屏。真機（QC_Live.exe，C++）的回應低於 1ms、每次成功；HeliVMS
/// 走 async＋執行緒池時回應 20–90ms、每次失敗——這台機器同時錄影與監看，執行緒池的
/// 工作佇列常年非空，每個 await 延續的喚醒都被排到幾十毫秒之外。連線處理改成
/// 「專用執行緒＋同步阻塞 socket」之後才與真機同一量級，而且這正是真機的核心模型
/// （每連線一條同步迴圈）。
/// </para>
/// <para>
/// 同一個 NEMO 對話有兩個入口——獨立埠的 <see cref="NemoServer"/>（遠端 CMS 用）與
/// Web 埠的前置多工器 <see cref="QctekPortMux"/>（QCC 用）；兩邊都必須走這一份，
/// 否則只會修好其中一份（症狀：「5170 可以、80 不行」或反過來，兩邊日誌都正常）。
/// </para>
/// <para>
/// <see cref="NemoSessionLoop.RunSync(System.IO.Stream,byte[],string,HeliVMS.Qctek.Nemo.IQctekDeviceContext,Action{string})"/>
/// 的 <c>initial</c> 是呼叫端為了分辨 NEMO／HTTP 而已經讀掉的位元組；這裡
/// 接手時必須先處理它們，否則連線的第一個命令會被吞掉。
/// </para>
/// </remarks>
public static class NemoSessionLoop
{
    /// <summary>
    /// 把 <paramref name="stream"/> 當 NEMO 對話處理（同步、阻塞），直到對端關閉、
    /// 串流不同步（直接關閉，不猜測重新同步點），或呼叫端關閉串流（取消）。
    /// </summary>
    /// <param name="stream">已連上的串流（呼叫端負責在取消時關閉它以打斷阻塞讀）。</param>
    /// <param name="initial">呼叫端已讀取、尚未處理的位元組（可為空）。</param>
    /// <param name="remote">診斷用的對端位址。</param>
    /// <param name="context">裝置資訊與憑證政策。</param>
    /// <param name="log">可選的訊息記錄。</param>
    public static void RunSync(
        Stream stream,
        byte[] initial,
        string remote,
        IQctekDeviceContext context,
        Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(initial);
        ArgumentNullException.ThrowIfNull(context);

        var pending = new FrameBuffer();
        pending.Append(initial);
        var read = new byte[8192];
        var session = new QctekSession(context, log: log);
        var heartbeatSeen = false;

        try
        {
            while (true)
            {
                // 先把緩衝裡完整的命令處理完（呼叫端讀掉的初始位元組也在裡面）。
                while (pending.Length > 0)
                {
                    var result = session.Advance(pending.Span);
                    if (result.Close)
                    {
                        // 串流不同步：直接關閉，不猜測重新同步點。傾印原始位元組——
                        // 實測時唯一能回答「對方送了什麼」的就是這一行。
                        log?.Invoke(
                            $"NEMO：非 NEMO 資料（{remote}），關閉連線。前 96 bytes：" +
                            QctekDiagnostics.DescribeBytes(pending.Span));
                        return;
                    }

                    if (result.Live && result.Reply is null)
                    {
                        // QCTEK_RM keepalive 直接送入的交棒：keepalive 本身就是訂閱證明
                        //（真機的 live 連線以它開場），帶著它交棒讓 live 通道立刻輸出。
                        // 這個結果刻意回報 Consumed = 0（位元組原樣帶給 QctekLiveSession），
                        // 所以必須排在「半個訊框」的 Consumed == 0 判斷之前——排到後面
                        // 就是死碼（2026-11-14 由新的 E2E 測試抓出）。
                        pending.Consume(result.Consumed);
                        QctekLiveSession.RunSync(
                            stream,
                            pending.ToArray(),
                            remote,
                            context,
                            log);
                        return;
                    }

                    if (result.Consumed == 0)
                    {
                        break; // 半個訊框：繼續讀
                    }

                    if (result.Reply is null)
                    {
                        if (result.Command is not null)
                        {
                            if (QctekCommandHandler.IsSilentHeartbeat(result.Command))
                            {
                                // ALARM_HELLO 每 5 秒一次，單一工作階段實測 1,341 次。這份
                                // 日誌是 512 KB 滾動檔，全部記下來會把真正的線索（連線失敗
                                // 原因、未知命令、live 診斷）整段擠掉——症狀會變成「日誌
                                // 乾淨」，那比沒有日誌更糟。只記第一次，足以證明警報通道活著。
                                if (!heartbeatSeen)
                                {
                                    heartbeatSeen = true;
                                    log?.Invoke(
                                        $"NEMO ← {QctekDiagnostics.Summarize(result.Command)}" +
                                        "（心跳；真機不回覆，同一連線後續不再記錄）");
                                }
                            }
                            else if (QctekCommandHandler.IsSilentNoReply(result.Command))
                            {
                                // CLOSEFILE／SEEKFILE 在命令模式（沒有交棒到回放通道）收到時
                                // 正確答案就是「0 bytes」：客戶端送出後立刻作廢 handle 並接著
                                // 送下一道命令，不會停下來等回應。寫成「未知命令」會讓現場
                                // 以為我們漏了一條命令，而實際上多回一個位元組才是缺陷。
                                log?.Invoke(
                                    $"NEMO ← {QctekDiagnostics.Summarize(result.Command)}" +
                                    "（檔案模式命令；真機不回覆）");
                            }
                            else
                            {
                                // 未知命令不回覆（維持 null 語意）——但一定要留痕：
                                // 這是「CMS 發了我們不認識的命令」唯一的證據。
                                log?.Invoke(
                                    $"NEMO ← {QctekDiagnostics.Summarize(result.Command)}（未知命令，不回應）");
                            }
                        }
                    }
                    else
                    {
                        log?.Invoke($"NEMO ← {QctekDiagnostics.Summarize(result.Command)}");
                        stream.Write(result.Reply, 0, result.Reply.Length);
                        log?.Invoke($"NEMO → {QctekDiagnostics.DescribeReply(result.Reply)}");
                        LogPlaybackReply(log, result.Command, result.Reply, context);

                        if (result.Live)
                        {
                            // GET_LIVE_START 的成功回覆（"OK "＋NUL）已寫出：從現在起同一條
                            // 連線是即時影像通道——客戶端不再送文字命令，改送 0x90-byte
                            // keepalive、收 FRAM。交棒時把尚未耗用的殘餘位元組（可能已是
                            // 半個 keepalive）一起帶過去，否則第一個 keepalive 會丟頭。
                            pending.Consume(result.Consumed);
                            QctekLiveSession.RunSync(
                                stream,
                                pending.ToArray(),
                                remote,
                                context,
                                log);
                            return;
                        }

                        if (result.Playback && result.Reply is { Length: >= 2 } playbackReply &&
                            playbackReply[0] == (byte)'O' && playbackReply[1] == (byte)'K')
                        {
                            // OPENFILE/OPENSECOND 的成功回覆（"OK <檔案資訊>"）已寫出：
                            // 從現在起同一條連線是回放通道——客戶端改送 SEEKFILE/CLOSEFILE、
                            // 收 FRAM（時戳＝錄影時刻）。QctekSession 在挑戰與「已授權重開」
                            // 兩條路徑都設了 Playback 旗標，但這一層一直只接 Live／Ptz：
                            // QCC 收到 OK 之後等不到任何影格，兩邊日誌都只有一條正常的
                            // 連線建立/關閉，症狀就是「點回放永遠黑屏」。
                            // 查不到段（HandleOpenFile 找到後到這裡之前檔案被汰除）時不
                            // 交棒，讓連線回到 NEMO 狀態機，不要開一條立刻結束的空回放。
                            //
                            // epoch 日期（QCC 沒選日期時送 1970-01-01）要在這裡「再套一次」
                            // HandleOpenFile 的救援：2026-12-05 03:49 本機實測，開檔已回 OK
                            // （HandleOpenFile 內部改查最新一段），這裡卻用原始的 1970 年
                            // 再找一次 → 找不到段 → 不交棒 → 之後的 SEEKFILE/READFILE 全被
                            // 當未知命令丟掉，QCC 的格子定格在探測幀上不會動。
                            var startUtc = result.PlaybackStartUtc;
                            if (startUtc.Year < 2000)
                            {
                                var latest = context.LatestRecordingUtc(result.PlaybackChannel);
                                if (latest is not null)
                                {
                                    startUtc = new DateTime(
                                        latest.Value.Year, latest.Value.Month, latest.Value.Day,
                                        latest.Value.Hour, 0, 0, DateTimeKind.Utc);
                                }
                            }

                            var first = context.FindSegmentCovering(result.PlaybackChannel, startUtc)
                                ?? context.FindSegmentFrom(result.PlaybackChannel, startUtc);
                            if (first is not null)
                            {
                                log?.Invoke(
                                    $"NEMO → 回放通道（{QctekChannelLabels.Of(QctekChannelLabels.Snapshot(context), first.ChannelIndex)}、" +
                                    $"起播={first.StartUtc:u}、檔={first.FilePath}）");
                                pending.Consume(result.Consumed);
                                var playback = QctekPlaybackSession.RunSync(
                                    stream,
                                    first,
                                    context,
                                    log,
                                    result.PlaybackStartUtc,
                                    initial: pending.ToArray());
                                if (playback.End != QctekPlaybackEnd.CloseFile)
                                {
                                    return; // 對端關閉：這條連線結束
                                }

                                // CLOSEFILE 只是離開「檔案模式」，不是關線。QCC 的
                                // dvrProxy_pb 五個送出路徑（解構子、GetMonthDate、GetCatalog、
                                // PlaybackAutuor、CheckFileOpened）都是「送出 CLOSEFILE 後
                                // 立刻把 handle 設成 -1，接著送下一道命令」，**從不為它設
                                // pending、也從不讀回應**——所以這裡不能回任何位元組（回一個
                                // OK 會讓下一道 CATALOG／OPENSECOND 的回應錯位一格），而是把
                                // 殘餘位元組接回命令迴圈。舊版回 OK 之後直接關線，QCC 那一格
                                // 就得重新連線：現場症狀是「按結尾再按播放那一格不會恢復」。
                                pending.Clear();
                                pending.Append(playback.Leftover);
                                log?.Invoke(
                                    $"NEMO：回放收檔，同一條連線回到命令模式" +
                                    $"（殘餘 {playback.Leftover.Length} bytes）");
                                continue;
                            }

                            // OK 已寫出但段不見了：這是「QCC 收到 OK 卻永遠黑屏」的另一種
                            // 形狀，沒有這一行就只剩一條正常的 OK 回覆，無從歸因。
                            log?.Invoke(
                                $"NEMO：回放開檔已回 OK 但找不到段（{QctekChannelLabels.Of(QctekChannelLabels.Snapshot(context), result.PlaybackChannel)}、" +
                                $"起播={result.PlaybackStartUtc:u}），不交棒回放通道");
                        }

                        if (result.Ptz)
                        {
                            // PTZ_Connect 的成功回覆（"OK …"＋NUL）已寫出：從現在起同一條
                            // 連線是 raw 文字 PTZ 通道（客戶端立刻送 PTZ_STOP，之後是
                            // 搖桿命令）。失敗（"FAILED"，無 NUL）刻意不交棒——客戶端看到
                            // 第一個字元不是 'O' 就自己關線，留給 NEMO 狀態機只會讓那條
                            // 連線卡著等資料。
                            pending.Consume(result.Consumed);
                            QctekPtzSession.RunSync(
                                stream,
                                pending.ToArray(),
                                remote,
                                context,
                                result.PtzChannel,
                                log);
                            return;
                        }
                    }

                    pending.Consume(result.Consumed);
                }

                // 一律無限等第一筆資料：靜默連線不是即時影像通道（真機的 live 連線
                // 以 GET_LIVE_START 開場，QCC 從不先沉默）。舊版把「視窗內沒有任何
                // 位元組」交棒給 live 通道——結果是自家警報回報器的連線（ALARM_HELLO
                // 每 20 秒一發、其餘時間靜默）被整條交棒、灌進 15MB 的影片
                //（2026-11-14 逐包實錄，docs/QCC-LIVE-DIAGNOSIS.md §8）。
                var count = stream.Read(read, 0, read.Length);
                if (count == 0)
                {
                    return; // 對方正常關閉
                }

                pending.Append(read.AsSpan(0, count));
            }
        }
        catch (Exception ex)
        {
            // 單一連線的例外（含寫入失敗、呼叫端關閉串流的取消）不影響伺服器本體。
            log?.Invoke($"NEMO 連線結束（{remote}）：{ex.Message}");
        }
    }

    /// <summary>
    /// 回放查詢的回應只會被 <see cref="QctekDiagnostics.DescribeReply"/> 摘要成
    /// "&lt;binary N bytes&gt;"；現場判讀「QCC 沒時段」時，光知道有回 788 bytes 不夠，
    /// 需要知道 dayCount/哪些小時有資料。只在有 log 且命令是回放查詢時解析。
    /// </summary>
    private static void LogPlaybackReply(
        Action<string>? log,
        string? command,
        ReadOnlySpan<byte> reply,
        IQctekDeviceContext context)
    {
        if (log is null || command is null) return;
        if (!command.StartsWith("CATALOG", StringComparison.Ordinal) &&
            !command.StartsWith("GET_MONTH_DATE", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            if (reply.Length < NemoMessage.HeaderLength || !reply.StartsWith("NEMO "u8) ||
                !NemoMessage.TryDecode(reply, out var payload, out _))
            {
                return;
            }

            var ok = System.Array.IndexOf(payload, (byte)'O');
            if (ok < 0 || ok + 1 >= payload.Length || payload[ok + 1] != (byte)'K') return;
            var p = payload.AsSpan(ok);
            if (command.StartsWith("GET_MONTH_DATE", StringComparison.Ordinal) && p.Length >= 0x40)
            {
                var marked = new System.Collections.Generic.List<int>();
                for (var mi = 0; mi < 12; mi++)
                {
                    var w = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(0x10 + mi * 4));
                    for (var b = 0; b < 31; b++)
                        if ((w & (1u << b)) != 0) marked.Add(mi * 31 + b + 1);
                }
                log($"NEMO → MONTH_DATE days=[{string.Join(',', marked)}]");
            }
            else if (command.StartsWith("CATALOG", StringComparison.Ordinal) && p.Length >= 0x314)
            {
                // 記錄索引是頻道（一次請求回當天所有頻道），不是日。標籤用攝影機名稱：
                // 這一行是「QCC 的日曆哪幾格有錄影」唯一的證據，而操作員認得的是名稱，
                // 「ch4」在現場對不出任何一台（QCC 介面顯示的也是名稱）。
                var names = QctekChannelLabels.Snapshot(context);
                var recordCount = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(0x10));
                var nz = new System.Collections.Generic.List<string>();
                for (var c = 0; c < recordCount && c < 32; c++)
                {
                    var hours = new System.Collections.Generic.List<int>();
                    for (var h = 0; h < 24; h++)
                        if (p[0x14 + c * 0x18 + h] != 0) hours.Add(h);
                    if (hours.Count > 0) nz.Add($"{QctekChannelLabels.Of(names, c)}=[{string.Join(',', hours)}]");
                }
                log($"NEMO → CATALOG {command} records={recordCount} {(nz.Count == 0 ? "noHours" : string.Join(' ', nz))}");
            }
        }
        catch (Exception ex)
        {
            log($"NEMO → playback reply detail failed: {ex.Message}");
        }
    }

    /// <summary>連線的累積緩衝：附加、取用、消耗前綴（量小，位移即可）。</summary>
    internal sealed class FrameBuffer
    {
        private byte[] _buffer = new byte[8192];
        private int _length;

        public int Length => _length;

        public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, _length);

        /// <summary>目前緩衝內容的複本（交棒給即時影像通道時用）。</summary>
        public byte[] ToArray() => _buffer.AsSpan(0, _length).ToArray();

        public void Append(ReadOnlySpan<byte> data)
        {
            if (_length + data.Length > _buffer.Length)
            {
                var grown = new byte[Math.Max(_buffer.Length * 2, _length + data.Length)];
                _buffer.AsSpan(0, _length).CopyTo(grown);
                _buffer = grown;
            }

            data.CopyTo(_buffer.AsSpan(_length));
            _length += data.Length;
        }

        public void Consume(int count)
        {
            if (count >= _length)
            {
                _length = 0;
                return;
            }

            _buffer.AsSpan(count, _length - count).CopyTo(_buffer);
            _length -= count;
        }

        /// <summary>整段丟掉（回放交棒回來的殘餘位元組要換成新內容時用）。</summary>
        public void Clear() => _length = 0;
    }
}
