using System.Buffers.Binary;
using System.Net.Sockets;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Live;

/// <summary>
/// <c>GET_LIVE_START</c> 之後的即時影像通道：讀 0x90-byte keepalive（<c>QCTEK_RM</c>）、
/// 依頻道位圖啟停每頻道來源、每 tick 每頻道寫至多一個 FRAM；無影格時每秒回狀態幀。
/// 第一個 keepalive（＝客戶端的訂閱）到達前<b>不寫出任何位元組</b>——真機的因果方向
/// 是 QCC 先訂閱、伺服器才推流（見 <see cref="LiveRunSync.RunSync"/> 的逐包證據）。
/// </summary>
/// <remarks>
/// <para>
/// 線路事實由真機兩端核對：伺服器 live 迴圈（<c>QC_Server</c> 的 <c>FUN_18001eb80</c>）
/// 每 tick 對每個「已要求」頻道寫至多一個 type=1 封包、逾 0x130（304）個 tick 沒有
/// keepalive 就斷線（33ms tick ≈ 10 秒）、對「已要求但沒影格」的頻道約每秒回一個
/// 0x8000 系狀態碼；客戶端（<c>dvrProxy_live::GetLiveSend</c>）每 250ms 送一個
/// 0x90-byte keepalive：<c>QCTEK_RM</c>＋<c>01 00 00 01</c>＋u32 stream type
/// （0=主碼流、1=子碼流，signed）＋0x10–0x8f 的 1024-bit 頻道位圖（bit i＝頻道 i，
/// LSB-first）。頻道選擇<b>只</b>透過這張位圖——命令本身不帶頻道。
/// </para>
/// <para>
/// 為什麼是<b>同步單執行緒輪詢</b>：真機的核心就是這個形狀（每連線一條同步迴圈，
/// 阻塞 socket＋短逾時輪詢）；而 async＋執行緒池的每個 await 延續在這台同時錄影的
/// 機器上有 20–90ms 的排隊延遲，QCC 的啟動狀態機以 33ms 為週期，回應跨過一個週期它
/// 就在授權成功後立刻關線（OK 之後 0.6ms 發 FIN、從不送 keepalive、永遠黑屏）。
/// 執行緒池的排隊延遲無法靠提高優先級消除，只能離開它。
/// <b>例外是來源建立</b>：<see cref="IQctekDeviceContext.CreateLiveSource"/> 會 ffprobe
/// （1–3 秒）並 spawn ffmpeg，11 路新位圖逐一建立在 tick 執行緒上就是 30 秒以上的
/// 全域停擺——那部分放到每頻道一條開啟執行緒上（見 <see cref="LiveRunSync.StartChannel"/>），
/// tick 迴圈本身仍是同步單執行緒。
/// </para>
/// <para>
/// 為什麼「有界佇列、滿了丟最舊」：CMS 只看「現在」，解碼端的輸出節奏由客戶端
/// （DecProc 對牆鐘調速）決定；我們積壓再久它也不會補播，只會看到愈來愈舊的畫面。
/// 與即時監看「丟棄發生在讀取之後（管線抽乾）」同一取捨：消費任務總是把 ffmpeg
/// 讀乾淨，積壓只在佇列端發生。但丟棄<b>不能丟掉解碼起點</b>：容量必須大於啟動
/// 突發（見 <see cref="QueueCapacity"/>），而且新的關鍵影格到達時寧可整段作廢
/// （見 <see cref="LiveFrameQueue"/>）——否則 QCC 收到的是一串解不開的 P-frame，
/// 表現成「連線正常、畫面全黑、日誌乾淨」。
/// </para>
/// </remarks>
public static class QctekLiveSession
{
    /// <summary>keepalive（<c>QCTEK_RM</c>）封包長度。</summary>
    public const int KeepAliveLength = 0x90;

    /// <summary>超過這個 tick 數沒有 keepalive 就斷線（真機 live 迴圈的 break3 條件）。</summary>
    public const int KeepAliveTimeoutTicks = 0x130;

    /// <summary>啟動寬限：交棒後等第一個 keepalive（＝訂閱）的上限（三倍嚴格值）。
    /// 真機的第一個 keepalive 在 "OK " 後約 15ms 就到；寬限只是防呆，讓
    /// 「永遠不訂閱的連線」不會無限佔用一條執行緒，不是預期路徑。</summary>
    public const int StartupKeepAliveGraceTicks = KeepAliveTimeoutTicks * 3;

    /// <summary>tick 週期：真機 live 迴圈的輸出節奏（≈30fps 的寫出上限）。</summary>
    public const int TickMilliseconds = 33;

    /// <summary>
    /// 每頻道的 AU 積壓上限（滿了丟最舊），約等於 2 秒（33ms tick ＝ 30fps 的寫出上限）。
    /// </summary>
    /// <remarks>
    /// 這個值必須<b>大於啟動突發</b>，否則連線成功卻永遠沒有畫面。實測（VIVOTEK
    /// IP9164-HT、1080p15）：ffmpeg 建立 RTSP 工作階段後把輸入緩衝一次倒出來——
    /// 第一包 10279 bytes＝SPS/PPS/SPS/PPS/IDR，1 毫秒後又一包 2201 bytes＝27 個
    /// P-frame；兩包都遠早於第一個 33ms tick，所以佇列會先收到 28 個 AU 才開始被
    /// 消費。舊值 8 讓排在後面的 27 個 P-frame 把 IDR 擠出去，QCC 之後只收到解不開的
    /// P-frame，症狀是「連線正常、畫面全黑、日誌乾淨」，要等下一個 GOP 才有畫面
    /// （實測第 91 幀、約 7.5 秒）。
    /// </remarks>
    public const int QueueCapacity = 64;

    /// <summary>主迴圈的輪詢步長（毫秒）：tick 節奏的粒度，也是 keepalive 的讀取延遲上限。</summary>
    public const int PollMilliseconds = 5;

    /// <summary>頻道離開位圖後仍保留來源的寬限：QCC AutoScan 短暫清空／重設位圖時不拆掉正在解的 RTSP/ffmpeg，避免自主模式下每輪輪巡都重連。</summary>
    public static readonly TimeSpan BitmapRemovalGrace = TimeSpan.FromSeconds(15);

    /// <summary>來源建立失敗後的重試間隔（攝影機短暫離線後能自動恢復，又不必每 tick 撞一次 ffmpeg）。</summary>
    public static readonly TimeSpan SourceRetryInterval = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(TickMilliseconds);

    /// <summary>無影格狀態幀的間隔（真機約每秒一個）。</summary>
    public static readonly TimeSpan StatusInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// 接手一條已回覆 <c>GET_LIVE_START</c> 的連線（同步、單執行緒），直到對端關閉、
    /// 逾時，或呼叫端關閉串流。
    /// </summary>
    /// <param name="connection">連線本身（<c>OK </c>＋NUL 已由呼叫端寫出）。串流必須是
    /// 可輪詢的 <see cref="NetworkStream"/>（非阻塞讀 keepalive、33ms tick 共用一條迴圈）。</param>
    /// <param name="context">裝置資訊（頻道數、即時影像來源工廠）。</param>
    public static void RunSync(NemoConnection connection, IQctekDeviceContext context)
        => RunSyncCore(connection, context, QctekLiveTuning.Default);

    /// <summary>測試用多載（§321）：以自訂時序參數執行，避免等 15 秒寬限／5 秒重試。</summary>
    internal static void RunSync(NemoConnection connection, IQctekDeviceContext context, QctekLiveTuning tuning)
        => RunSyncCore(connection, context, tuning);

    private static void RunSyncCore(NemoConnection connection, IQctekDeviceContext context, QctekLiveTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(context);

        if (connection.Stream is not NetworkStream network)
        {
            throw new ArgumentException(
                "即時影像通道需要可輪詢的 NetworkStream（阻塞讀會讓 33ms tick 停擺）。",
                nameof(connection));
        }

        var run = new LiveRunSync(network, connection.Remote, context, connection.Log, tuning);
        run.RunSync(connection.Initial);
    }

    /// <summary>
    /// 解析一個 0x90-byte keepalive。開頭不是 <c>QCTEK_RM</c>、或 stream type 為負
    /// （真機要求 signed ≥ 0）都視為串流錯位，呼叫端應關閉連線。
    /// </summary>
    /// <param name="packet">待解析的位元組（至少 <see cref="KeepAliveLength"/> 個）。</param>
    /// <param name="subStream">0＝主碼流、1＝子碼流（keepalive <c>+0x0c</c>）。</param>
    /// <param name="channels">1024-bit 頻道位圖展開成布林陣列（bit i＝頻道 i，LSB-first）。</param>
    public static bool TryParseKeepAlive(ReadOnlySpan<byte> packet, out int subStream, out bool[] channels)
    {
        subStream = 0;
        channels = [];
        if (packet.Length < KeepAliveLength || !packet.StartsWith("QCTEK_RM"u8))
        {
            return false;
        }

        var type = BinaryPrimitives.ReadInt32LittleEndian(packet[0x0c..]);
        if (type < 0)
        {
            return false;
        }

        subStream = type;
        channels = new bool[1024];
        for (var i = 0; i < channels.Length; i++)
        {
            channels[i] = (packet[0x10 + (i >> 3)] & (1 << (i & 7))) != 0;
        }

        return true;
    }
}

/// <summary>一次即時影像對話的執行狀態（單一輪詢執行緒＋每頻道消費執行緒）。</summary>
/// <summary>
/// 即時通道時序參數（§321）：正式路徑用預設常數；測試以內部多載縮短寬限與重試間隔，
/// 不必真的等 15 秒位圖寬限或 5 秒來源重試。
/// </summary>
internal sealed record QctekLiveTuning(
    int KeepAliveTimeoutTicks = QctekLiveSession.KeepAliveTimeoutTicks,
    int StartupGraceTicks = QctekLiveSession.StartupKeepAliveGraceTicks,
    TimeSpan? BitmapRemovalGrace = null,
    TimeSpan? SourceRetryInterval = null)
{
    public static QctekLiveTuning Default { get; } = new();

    public TimeSpan BitmapGrace => BitmapRemovalGrace ?? QctekLiveSession.BitmapRemovalGrace;

    public TimeSpan RetryInterval => SourceRetryInterval ?? QctekLiveSession.SourceRetryInterval;
}

internal sealed class LiveRunSync
{
    private readonly NetworkStream _stream;
    private readonly string _remote;
    private readonly IQctekDeviceContext _context;
    private readonly Action<string>? _log;
    private readonly ChannelState?[] _channels;

    /// <summary>頻道名稱快照（診斷用的顯示名稱；見 <see cref="ChannelLabel"/>）。</summary>
    private readonly string[] _channelLabels;
    private readonly long _startedAt = Environment.TickCount64;
    private int _subStream;

    // 影像／狀態幀計數只由輪詢執行緒寫；音訊幀計數另外由開啟執行緒寫（開流那包），
    // 所以用 Interlocked——診斷數字，寧可原子也不要偶發少一。
    private long _videoFrames;
    private long _statusFrames;
    private long _audioFrames;
    private long _keepAliveCount;
    private long _firstKeepAliveAtMs = -1;
    private long _firstVideoFrameAtMs = -1;
    private int _lastBitmapOn;
    private int _lastBitmapHash;
    private bool _bitmapLogged;
    private int _lastRawKeepAliveHash;
    private bool _rawKeepAliveLogged;

    /// <summary>寫出互斥：影像／狀態幀由輪詢執行緒寫，開流時的那包音訊幀由開啟執行緒寫。
    /// 兩個執行緒同時寫同一條 NetworkStream 會把封包交錯，客戶端的 FRAM 解析整包作廢
    /// （症狀：畫面偶發整格凍住、日誌乾淨）。</summary>
    private readonly object _writeLock = new();

    private readonly QctekLiveTuning _tuning;

    public LiveRunSync(
        NetworkStream stream,
        string remote,
        IQctekDeviceContext context,
        Action<string>? log,
        QctekLiveTuning? tuning = null)
    {
        _stream = stream;
        _remote = remote;
        _context = context;
        _log = log;
        _tuning = tuning ?? QctekLiveTuning.Default;
        // 位圖以「我們宣告的頻道數」為界：超出頻道數的 bit 直接忽略——QCC 的頻道數
        // 來自我們自己的 GET_NCHANNEL，正常情況勾不出這種 bit。
        _channels = new ChannelState?[Math.Clamp(context.ChannelCount, 0, 1024)];
        // 名稱在連線建立時快照一次（見 QctekChannelLabels）：逐幀／每秒的行情不能去查 SQLite。
        _channelLabels = QctekChannelLabels.Snapshot(context);
    }

    /// <summary>診斷用的頻道標籤（規則在 <see cref="QctekChannelLabels.Of"/>，即時與回放共用一份）。</summary>
    private string ChannelLabel(int channel) => QctekChannelLabels.Of(_channelLabels, channel);

    /// <summary>主迴圈：非阻塞抽乾 keepalive、每 33ms 一個輸出 tick、逾時斷線。</summary>
    public void RunSync(byte[] initial)
    {
        Log($"LIVE：即時影像通道開始（{_remote}）");
        var pending = new PendingKeepAlives(initial);
        var read = new byte[8192];
        var sinceKeepAlive = 0;
        // 逐包證據（2026-11-14，docs/QCC-LIVE-DIAGNOSIS.md §8）：GET_LIVE_START 收到
        // "OK " 之後，是 QCC 先送第一個 keepalive（+14.5ms）、真機才送出第一個 FRAM
        // （再 +30ms）。反過來做（舊版「連線即推流」立即送音訊幀）的失敗實錄（同一次
        // 抓包 stream 163）：QCC 收到 1064 bytes 後 3.5ms 就 RST，連 keepalive 都沒
        // 送出——QCC 在送出它自己的 keepalive、進入讀取狀態之前，把任何先到的位元組
        // 當成協定錯誤。所以第一個 keepalive 到達前，這裡一個位元組都不寫（連狀態幀
        // 也不送）：對端眼中與真機完全一致。
        var sawKeepAlive = false;
        var nextTickAt = Environment.TickCount64 + QctekLiveSession.TickMilliseconds;
        try
        {
            while (true)
            {
                // 0) 對端 FIN 不帶任何資料位元組：DataAvailable 永遠是 false，輪詢看不到
                //    它——實測（QCC 的探針連線在 OK 後 7–12ms FIN）會讓連線空轉到寬限
                //    逾時，日誌還把原因記成「沒有第一個 keepalive」。用
                //    Poll(SelectRead)＋Available==0 才是可靠的 EOF 偵測。
                if (_stream.Socket.Poll(0, SelectMode.SelectRead) && _stream.Socket.Available == 0)
                {
                    Log($"LIVE：對端關閉連線（{_remote}）");
                    return;
                }

                // 1) 非阻塞抽乾已到達的資料（Available 為 0 時不等待），再解析所有完整
                //    的 keepalive——交棒時帶進來的殘餘（直接 keepalive 交棒時可能是
                //    完整的第一個 keepalive）也在 pending 裡，只靠 socket 有沒有新資料
                //    會把它餓死。
                while (_stream.DataAvailable)
                {
                    var count = _stream.Read(read, 0, read.Length);
                    if (count == 0)
                    {
                        Log($"LIVE：對端關閉連線（{_remote}）");
                        return;
                    }

                    pending.Append(read.AsSpan(0, count));
                }

                while (pending.HasComplete)
                {
                    // Peek 是 span：直接傳給記錄器，不要再切一份陣列（每個 keepalive 都配一次
                    // 長度 256 的 byte[]，25 路就是每秒幾十 KB 的垃圾）。
                    var rawKa = pending.Peek;
                    if (!pending.TryParseNext(out var subStream, out var bits))
                    {
                        // 運行時實錄：QCC 把 ALARM_HELLO（警報心跳，NEMO 框）發到與
                        // 預覽共用的連線上。真機的 live 通道忽略這些資料繼續推流；
                        // 在這裡斷線會同時殺掉警報與預覽，並讓 QCC 陷入「交棒→斷線→
                        // 重連→再交棒」的循環。
                        var discarded = pending.Resync();
                        _log?.Invoke(
                            $"LIVE：非 keepalive 資料 {discarded} bytes（{_remote}），已重新同步。前 96 bytes：" +
                            QctekDiagnostics.DescribeBytes(pending.Peek));
                        continue;
                    }

                    sinceKeepAlive = 0;
                    sawKeepAlive = true;
                    _keepAliveCount++;
                    if (_firstKeepAliveAtMs < 0)
                    {
                        _firstKeepAliveAtMs = Environment.TickCount64 - _startedAt;
                    }
                    LogRawKeepAliveIfChanged(rawKa, subStream, bits);
                    ApplyBitmap(subStream, bits);
                }

                // 2) tick 到點：逾時判定＋（已訂閱後）每頻道至多一個 FRAM／狀態幀。
                var now = Environment.TickCount64;
                if (now >= nextTickAt)
                {
                    nextTickAt = now + QctekLiveSession.TickMilliseconds;
                    sinceKeepAlive++;
                    if (!sawKeepAlive)
                    {
                        // 等待第一個 keepalive（＝客戶端的訂閱）。真機 <15ms 就到；
                        // 寬限（約 30 秒）內沒有就當作不是即時影像客戶端，收掉連線。
                        // 全程沒有寫出任何位元組，對端看到的是一條安靜的連線。
                        if (sinceKeepAlive > _tuning.StartupGraceTicks)
                        {
                            _log?.Invoke(
                                $"LIVE：{sinceKeepAlive} 個 tick 沒有第一個 keepalive（{_remote}），關閉連線");
                            return;
                        }
                    }
                    else if (sinceKeepAlive > _tuning.KeepAliveTimeoutTicks)
                    {
                        _log?.Invoke(
                            $"LIVE：{sinceKeepAlive} 個 tick 沒有 keepalive（{_remote}，已同步），關閉連線");
                        return;
                    }
                    else
                    {
                        Tick(now);
                    }
                }

                // 3) 輪詢步長：keepalive 的讀取延遲與 tick 節奏的粒度都在這裡。
                Thread.Sleep(QctekLiveSession.PollMilliseconds);
            }
        }
        catch (Exception ex)
        {
            // 對端斷線、呼叫端關閉串流（伺服器停用）：與真機的「連線斷」同一處理。
            Log($"LIVE：連線結束（{_remote}）：{ex.Message}");
        }
        finally
        {
            StopAll();
            LogSummary(sawKeepAlive);
        }
    }

    /// <summary>
    /// 通道結束時的結論行：這一次到底是「探測」還是「真的推流」，以及推了幾幀。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 為什麼要在結束時給一句結論：QCC 的即時影像有兩種連線（<c>docs/QCC-LIVE-DIAGNOSIS.md</c> §9）
    /// ——探測（cfg=1）授權後就關線、真 live（cfg=0）會送 keepalive 訂閱。畫面不出來時，
    /// 「我們這一側到底有沒有收到訂閱」是唯一能分辨兩端責任的事實，而日誌原本只有
    /// 「通道開始／結束」，看起來完全一樣。
    /// </para>
    /// <para>
    /// 2026-11-14 現場：<c>%TEMP%\helivms-qctek.log</c> 一整天只有五次
    /// <c>GET_LIVE_START</c>，每次都在 20ms 內結束、且從未送出 keepalive——那就是探測。
    /// 探測後關線是 <b>QCC 的設計</b>（<c>AfterAuthorization</c> 對 cfg≠0 一律 close；
    /// 真機同一情況也是 7–12ms 後 FIN），每台裝置開機都會做一次，不是失敗。
    /// 真正的串流鏈（cfg=0）在 QCC 的 <c>FUN_180012d10</c> 裡有頻道位圖閘門
    /// （<c>IsMemoryEmpty(+0x461ec, 0x80)</c>）——<b>頻道沒被拖上 QCC 的監看牆，
    /// QCC 根本不會對這台發動串流</b>（docs/QCC-LIVE-DIAGNOSIS.md §9.10）。
    /// </para>
    /// </remarks>
    private void LogSummary(bool subscribed)
    {
        var seconds = Math.Max(0, Environment.TickCount64 - _startedAt) / 1000d;
        var firstKeepAlive = _firstKeepAliveAtMs < 0 ? "?" : $"{_firstKeepAliveAtMs}ms";
        var firstVideo = _firstVideoFrameAtMs < 0 ? "?" : $"{_firstVideoFrameAtMs}ms";
        Log(
            $"LIVE：即時影像通道結束（{_remote}）：{(subscribed ? "已訂閱" : "未訂閱")}、" +
            $"影像 {_videoFrames} 幀、狀態 {_statusFrames} 幀、音訊 {_audioFrames} 幀、" +
            $"{seconds:0.0} 秒、keepalive {_keepAliveCount}、首KA {firstKeepAlive}、首影格 {firstVideo}、" +
            $"最後碼流 {(_subStream == 0 ? "主" : "子")}、最後位圖 {_lastBitmapOn} 路(hash={_lastBitmapHash})");

        if (!subscribed)
        {
            Log(
                "LIVE：判定為探測連線（未送出 keepalive，QCC 的 cfg=1）。" +
                "探測後關線是 QCC 的設計，每台裝置開機都會做一次；真正的串流鏈只對" +
                "「頻道已被拖上 QCC 監看牆」的裝置發動——請先在 QCC 的 live view 把" +
                "HeliVMS 的頻道拖上牆；若已在牆上仍反覆出現探測，才需重新啟動 QCC" +
                "或把裝置移除後重新加入");
            return;
        }

        if (_videoFrames == 0)
        {
            Log(
                "LIVE：已訂閱但沒有送出任何影像幀——" +
                "檢查頻道位圖與即時影像來源（ffmpeg／攝影機憑證），CMS 只會看到 0x8001/0x8002 狀態幀");
        }
    }

    /// <summary>每 tick 對每個頻道送出至多一個 FRAM；無影格時送狀態幀。</summary>
    private void Tick(long now)
    {
        var wallClock = DateTimeOffset.UtcNow;
        for (var i = 0; i < _channels.Length; i++)
        {
            var state = _channels[i];
            if (state is null)
            {
                continue;
            }

            if (!state.InBitmap)
            {
                if ((state.Source is not null || state.PendingSource is not null)
                    && wallClock - state.BitmapRemovedAt >= _tuning.BitmapGrace)
                {
                    _channels[i] = null;
                    StopChannel(state, "離開位圖逾寬限");
                }
                continue;
            }

            if (state.PendingSource is not null && state.PendingStream == _subStream && state.PendingQueue.TryPop(out var pendingUnit) && pendingUnit is not null)
            {
                PromotePending(state, wallClock);
                WriteVideo(state, pendingUnit, wallClock);
                continue;
            }

            PumpAudio(state, now, wallClock, pending: false);
            if (state.PendingSource is not null && state.PendingStream == _subStream)
            {
                PumpPendingAudio(state, now, wallClock);
            }
            if (state.Queue.TryPop(out var unit) && unit is not null)
            {
                WriteVideo(state, unit, wallClock);
                continue;
            }

            if (wallClock - state.LastStatusAt < QctekLiveSession.StatusInterval)
            {
                continue;
            }

            var pendingStarting = state.PendingSource is not null && state.PendingStream == _subStream;
            var status = state.Source is not null || pendingStarting
                ? QctekLivePackets.StatusNoFrameYet
                : state.HadSource
                    ? QctekLivePackets.StatusNoProxy
                    : QctekLivePackets.StatusNoSource;

            var detail = state.Source?.DiagnosticDetail;
            if (pendingStarting)
            {
                var pendingDetail = state.PendingSource?.DiagnosticDetail;
                if (!string.IsNullOrWhiteSpace(pendingDetail))
                {
                    detail = string.IsNullOrWhiteSpace(detail) ? $"pending:{pendingDetail}" : $"{detail} pending:{pendingDetail}";
                }
            }

            var startedAgo = state.SourceStartedAt == DateTimeOffset.MinValue
                ? "never"
                : $"{Math.Max(0, (int)(wallClock - state.SourceStartedAt).TotalSeconds)}s";
            var videoAgo = state.LastVideoAt == DateTimeOffset.MinValue
                ? "never"
                : $"{Math.Max(0, (int)(wallClock - state.LastVideoAt).TotalSeconds)}s";
            var signature =
                $"status=0x{status:X4}|q={state.Queue.Count}|pq={state.PendingQueue.Count}|src={(state.Source is null ? "no" : "yes")}|had={state.HadSource}|pend={(pendingStarting ? "yes" : "no")}|{detail}";
            var message =
                $"LIVE：{ChannelLabel(state.Channel)} 無影格（{(_subStream == 0 ? "主" : "子")}碼流，{_remote}）" +
                $" status=0x{status:X4} queued={state.Queue.Count} pendingQueued={state.PendingQueue.Count} startedAgo={startedAgo} videoAgo={videoAgo}" +
                $"{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $" detail={detail}")}";
            var changed = !string.Equals(state.LastNoFrameDetail, signature, StringComparison.Ordinal);
            if (changed || wallClock - state.LastNoFrameLogAt >= TimeSpan.FromSeconds(30))
            {
                state.LastNoFrameLogAt = wallClock;
                state.LastNoFrameDetail = signature;
                _log?.Invoke(message);
            }

            Write(QctekLivePackets.Status(state.Channel, status));
            _statusFrames++;
            state.LastStatusAt = wallClock;
        }
    }

    private void WriteVideo(ChannelState state, QctekAccessUnit unit, DateTimeOffset wallClock)
    {
        Write(
            QctekLivePackets.Data(
                state.Channel,
                unit.Block1,
                unit.Block2,
                unit.Video,
                wallClock.ToUnixTimeSeconds(),
                QctekTimestamps.MicrosecondOfSecond(wallClock)));
        _videoFrames++;
        state.LastVideoAt = wallClock;
        if (_firstVideoFrameAtMs < 0)
        {
            _firstVideoFrameAtMs = Environment.TickCount64 - _startedAt;
        }
        state.LastStatusAt = wallClock;
    }

    /// <summary>
    /// 抽乾來源的音訊並每 125ms 寫出一個 <c>type=2</c> 幀；來源沒有音訊時什麼都不做。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 先讀、再（到點才）送：位元組留在 socket 裡不會變多，但留著只會讓聲音比自己
    /// 蓋的時戳更舊。讀取是非阻塞的（<see cref="IQctekLiveAudio.Read"/>），所以每
    /// 33ms 的 tick 可以放心走一圈。
    /// </para>
    /// <para>
    /// 為什麼是固定 125ms 而不是「有幾幀送幾幀」：客戶端把每包當成 125ms 的音訊播放，
    /// 長度與節奏要一致才是原速；積壓時 <see cref="AudioFrameAssembler"/> 丟最舊的整幀，
    /// 我們也仍然一次只送一幀，避免一次灌三包讓播放端追不上。
    /// </para>
    /// </remarks>
    private void PumpAudio(ChannelState state, long now, DateTimeOffset wallClock, bool pending)
    {
        var source = pending ? state.PendingSource : state.Source;
        var assembler = pending ? state.PendingAudio : state.Audio;
        var audio = source?.Audio;
        if (audio is null || assembler is null)
        {
            return;
        }

        var readBuffer = pending ? state.PendingAudioReadBuffer : state.AudioReadBuffer;
        var frame = pending ? state.PendingAudioFrame : state.AudioFrame;
        var nextAudioAtMs = pending ? state.PendingNextAudioAtMs : state.NextAudioAtMs;
        var dropLogged = pending ? state.PendingAudioDropLogged : state.AudioDropLogged;

        // 有界抽乾（§135）：來源的 Read 依契約是非阻塞的（沒資料回 0），但實作寫壞時
        // 這個迴圈會把 33ms 的 tick 執行緒卡死（keepalive、影像與逾時判定一起停擺）。
        // 每個 tick 最多抽 MaxReadsPerTick 次，超出的留給下一個 tick。
        for (var reads = 0; reads < QctekAudioArguments.MaxReadsPerTick; reads++)
        {
            int count;
            try
            {
                count = audio.Read(readBuffer);
            }
            catch (Exception)
            {
                break;
            }

            if (count <= 0)
            {
                break;
            }

            assembler.Append(readBuffer.AsSpan(0, count));
        }

        if (assembler.DroppedFrames > 0 && !dropLogged)
        {
            dropLogged = true;
            Log(
                $"LIVE：{ChannelLabel(state.Channel)} {(pending ? "預備碼流" : "音訊")}積壓超過 " +
                $"{QctekAudioArguments.MaxQueuedFrames} 幀，開始丟棄最舊的整幀（{_remote}）");
        }

        if (nextAudioAtMs == 0)
        {
            nextAudioAtMs = now;
        }

        if (now < nextAudioAtMs || !assembler.TryTakeFrame(frame))
        {
            if (pending) { state.PendingNextAudioAtMs = nextAudioAtMs; state.PendingAudioDropLogged = dropLogged; }
            else { state.NextAudioAtMs = nextAudioAtMs; state.AudioDropLogged = dropLogged; }
            return;
        }

        Write(QctekLivePackets.AudioFrame(
            state.Channel,
            wallClock.ToUnixTimeSeconds(),
            QctekTimestamps.MicrosecondOfSecond(wallClock),
            frame));
        _audioFrames++;
        nextAudioAtMs = now + QctekAudioArguments.FrameIntervalMilliseconds;
        if (pending) { state.PendingNextAudioAtMs = nextAudioAtMs; state.PendingAudioDropLogged = dropLogged; }
        else { state.NextAudioAtMs = nextAudioAtMs; state.AudioDropLogged = dropLogged; }
    }

    private void PumpPendingAudio(ChannelState state, long now, DateTimeOffset wallClock)
        => PumpAudio(state, now, wallClock, pending: true);



    private void Write(byte[] packet)
    {
        try
        {
            lock (_writeLock)
            {
                _stream.Write(packet, 0, packet.Length);
            }
        }
        catch (Exception ex)
        {
            throw new IOException($"輸出失敗：{ex.Message}", ex);
        }
    }

    /// <summary>依最新位圖啟停頻道；stream type 變更時重建所有來源。</summary>
    private void ApplyBitmap(int subStream, bool[] bits)
    {
        var bitmapOn = 0;
        var bitmapHash = 17;
        var active = new List<int>();
        for (var i = 0; i < bits.Length && i < _channels.Length; i++)
        {
            if (!bits[i]) continue;
            bitmapOn++;
            bitmapHash = unchecked((bitmapHash * 31) + i);
            if (active.Count < 16) active.Add(i);
        }

        var changed = !_bitmapLogged || bitmapHash != _lastBitmapHash || bitmapOn != _lastBitmapOn || subStream != _subStream;
        var activeNames = new List<string>(Math.Min(active.Count, 16));
        foreach (var index in active)
        {
            activeNames.Add(ChannelLabel(index));
        }

        var activeList = $"[{string.Join(',', activeNames)}{(bitmapOn > active.Count ? ",..." : "")}]";
        if (subStream != _subStream)
        {
            _log?.Invoke($"LIVE：{_remote} 碼流切換 {(_subStream == 0 ? "主" : "子")}→{(subStream == 0 ? "主" : "子")}，{bitmapOn} 路(hash={bitmapHash}) {activeList}");
            _subStream = subStream;
            for (var i = 0; i < bits.Length && i < _channels.Length; i++)
            {
                if (!bits[i]) continue;
                var st = _channels[i] ??= new ChannelState(i);
                BeginPendingStreamSwitch(st, subStream, changed);
            }
        }
        else if (changed)
        {
            _log?.Invoke($"LIVE：keepalive 位圖有變（{_remote}，{(_subStream == 0 ? "主" : "子")}）：{bitmapOn} 路(hash={bitmapHash}) {activeList}");
        }
        _bitmapLogged = true;
        _lastBitmapOn = bitmapOn;
        _lastBitmapHash = bitmapHash;

        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < bits.Length; i++)
        {
            if (i >= _channels.Length) continue;
            if (!bits[i])
            {
                if (_channels[i] is { } removed)
                {
                    if (removed.InBitmap)
                    {
                        removed.InBitmap = false;
                        removed.BitmapRemovedAt = now;
                        removed.LastStatusAt = DateTimeOffset.MinValue;
                        if (changed) _log?.Invoke($"LIVE：頻道離開位圖（{_remote}）：{ChannelLabel(removed.Channel)}");
                    }
                    else if (removed.Source is not null && now - removed.BitmapRemovedAt >= _tuning.BitmapGrace)
                    {
                        _channels[i] = null;
                        if (changed) _log?.Invoke($"LIVE：頻道離開位圖逾寬限，收掉來源（{_remote}）：{ChannelLabel(removed.Channel)}");
                        StopChannel(removed, "頻道離開位圖");
                    }
                }
                continue;
            }

            var channel = _channels[i] ??= new ChannelState(i);
            if (!channel.InBitmap)
            {
                channel.InBitmap = true;
                channel.BitmapRemovedAt = DateTimeOffset.MaxValue;
                if (changed) _log?.Invoke($"LIVE：頻道回到位圖（{_remote}）：{ChannelLabel(channel.Channel)}");
            }
            if (channel.PendingSource is null && channel.PendingStream != _subStream)
            {
                channel.PendingStream = -1;
            }
            if (channel.Source is null && channel.PendingSource is null && now - channel.SourceAttemptAt >= _tuning.RetryInterval)
            {
                if (changed) _log?.Invoke($"LIVE：{_remote} 啟動 {ChannelLabel(channel.Channel)} {(_subStream == 0 ? "主" : "子")}碼流");
                StartChannel(channel);
            }
            else if (channel.Source is not null && channel.PendingSource is null && channel.PendingStream == _subStream
                     && now - channel.PendingSourceAttemptAt >= _tuning.RetryInterval)
            {
                StartPendingChannel(channel, _subStream);
            }
        }

    }

    private void BeginPendingStreamSwitch(ChannelState state, int stream, bool changed)
    {
        if (state.Source is null)
        {
            state.PendingStream = -1;
            return;
        }

        if (state.PendingStream == stream && (state.PendingSource is not null || DateTimeOffset.UtcNow - state.PendingSourceAttemptAt < _tuning.RetryInterval))
        {
            return;
        }

        StopPending(state, "重新切換碼流");
        state.PendingStream = stream;
        state.PendingSourceAttemptAt = DateTimeOffset.MinValue;
        if (changed)
        {
            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 預備切到 {(stream == 0 ? "主" : "子")}碼流，舊碼流先續播（{_remote}）");
        }
        StartPendingChannel(state, stream);
    }

    /// <summary>
    /// 排程一路來源的建立。<b>不在 tick 執行緒上建立</b>：<see cref="IQctekDeviceContext.CreateLiveSource"/>
    /// 會 ffprobe（1–3 秒、第一次開流時每頻道都要）並 spawn ffmpeg——把 11 路新位圖放在
    /// tick 執行緒上逐一建立，33ms 的迴圈會被卡住 30 秒以上：keepalive 讀不到、所有頻道的
    /// FRAM 一起停擺，QCC 端就是「連線要很久」這個症狀（2026-12-03 現場回報）。每頻道一條
    /// 開啟執行緒，探測與攝影機連線自然並行，tick 迴圈全程保持節奏。
    /// </summary>
    private void StartChannel(ChannelState state)
    {
        state.SourceAttemptAt = DateTimeOffset.UtcNow;
        if (!state.TryBeginOpen())
        {
            return; // 已有開啟執行緒在跑：成功則 Source 非 null，失敗由重試間隔再排。
        }

        var opener = new Thread(() => OpenChannelSource(state))
        {
            IsBackground = true,
            Name = $"qctek-live-open-{state.Channel}",
        };
        opener.Start();
    }

    private void OpenChannelSource(ChannelState state)
    {
        try
        {
            OpenChannelSourceCore(state);
        }
        finally
        {
            state.EndOpen();
        }
    }

    private void OpenChannelSourceCore(ChannelState state)
    {
        var capturedStream = _subStream;
        IQctekLiveSource? source = null;
        try
        {
            source = _context.CreateLiveSource(state.Channel, capturedStream);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 來源建立失敗：{ex.GetType().Name} {ex.Message}");
        }

        if (source is null)
        {
            return; // state 留著：tick 每秒回 0x8002，重試間隔過後再試
        }

        if (state.Closed)
        {
            // 開啟期間頻道已被收掉（位圖離開／連線結束）：來源沒有消費者，直接收掉，
            // 不收的話 ffmpeg 與攝影機的 RTSP 工作階段會一直掛著。
            DisposeQuietly(source);
            return;
        }

        if (capturedStream != _subStream)
        {
            // 開啟期間碼流切換了（主↔子）：舊碼流來源直接收掉。tick 看見 Source 仍是
            // null，會用新碼流重新排程——比把舊碼流掛上之後再靠切換流程換掉少一次來回。
            DisposeQuietly(source);
            return;
        }

        state.SetSource(source);
        if (state.Closed)
        {
            // SetSource 與 StopChannel 的 TakeSource 競速：交換保證只有一方拿到、
            // 只有那一方 Dispose，不會雙重釋放也不會漏。
            var taken = state.TakeSource();
            if (ReferenceEquals(taken, source))
            {
                DisposeQuietly(source);
            }

            return;
        }

        state.SourceStartedAt = DateTimeOffset.UtcNow;
        state.LastVideoAt = DateTimeOffset.MinValue;
        state.Queue.Clear();
        state.Audio = source.Audio is null ? null : new AudioFrameAssembler();
        state.NextAudioAtMs = 0;
        state.AudioDropLogged = false;
        state.OverflowLogged = false;
        state.KeyframeDropLogged = false;
        // 先把 token 取出來再公開 CTS：StopChannel 可能在 Start 前就 Dispose 它，
        // 執行緒起步時才讀 cts.Token 會丟 ObjectDisposedException（未處理 → 行程中止）。
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        state.ReaderCts = cts;
        state.Reader = new Thread(() => ReadSourceSync(state, state.Queue, source, token, pending: false))
        {
            IsBackground = true,
            Name = $"qctek-live-src-{state.Channel}",
        };
        state.Reader.Start();

        try
        {
            var wallClock = DateTimeOffset.UtcNow;
            Write(QctekLivePackets.AudioFrame(
                state.Channel,
                wallClock.ToUnixTimeSeconds(),
                QctekTimestamps.MicrosecondOfSecond(wallClock)));
            Interlocked.Increment(ref _audioFrames);
        }
        catch (Exception ex)
        {
            Log($"LIVE：{ChannelLabel(state.Channel)} 音訊幀送出失敗：{ex.Message}");
        }

        Log($"LIVE：{ChannelLabel(state.Channel)}（{(capturedStream == 0 ? "主" : "子")}碼流）開始輸出（{_remote}，audio={(source.Audio is null ? "no" : "yes")}）");
    }

    private void StartPendingChannel(ChannelState state, int stream)
    {
        state.PendingSourceAttemptAt = DateTimeOffset.UtcNow;
        state.PendingStream = stream;
        if (!state.TryBeginPendingOpen())
        {
            return; // 上一條預備開啟還在跑：它落地時若代號已過期會自己收掉，下一個 tick 再排新的。
        }

        var generation = state.NextPendingGeneration();
        var opener = new Thread(() => OpenPendingChannelSource(state, stream, generation))
        {
            IsBackground = true,
            Name = $"qctek-live-openp-{state.Channel}",
        };
        opener.Start();
    }

    private void OpenPendingChannelSource(ChannelState state, int stream, int generation)
    {
        try
        {
            OpenPendingChannelSourceCore(state, stream, generation);
        }
        finally
        {
            state.EndPendingOpen();
        }
    }

    private void OpenPendingChannelSourceCore(ChannelState state, int stream, int generation)
    {
        IQctekLiveSource? source = null;
        try
        {
            source = _context.CreateLiveSource(state.Channel, stream);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 預備來源建立失敗：{ex.GetType().Name} {ex.Message}");
        }

        if (source is null)
        {
            return;
        }

        if (state.Closed || state.PendingStream != stream || state.PendingGeneration != generation)
        {
            // 建立期間這次嘗試已經作廢（碼流又切了一次、或頻道已收掉）：直接收掉，
            // 不能掛上 PendingSource——PromotePending 會把舊碼流的影格當成新碼流送出。
            DisposeQuietly(source);
            return;
        }

        state.SetPendingSource(source);
        if (state.Closed || state.PendingStream != stream || state.PendingGeneration != generation)
        {
            var taken = state.TakePendingSource();
            if (ReferenceEquals(taken, source))
            {
                DisposeQuietly(source);
            }

            return;
        }

        state.PendingSourceStartedAt = DateTimeOffset.UtcNow;
        state.PendingQueue.Clear();
        state.PendingAudio = source.Audio is null ? null : new AudioFrameAssembler();
        state.PendingNextAudioAtMs = 0;
        state.PendingAudioDropLogged = false;
        state.PendingOverflowLogged = false;
        state.PendingKeyframeDropLogged = false;
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        state.PendingReaderCts = cts;
        state.PendingReader = new Thread(() => ReadSourceSync(state, state.PendingQueue, source, token, pending: true))
        {
            IsBackground = true,
            Name = $"qctek-live-pending-{state.Channel}",
        };
        state.PendingReader.Start();
        _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 預備 {(stream == 0 ? "主" : "子")}碼流來源已啟動（{_remote}，audio={(source.Audio is null ? "no" : "yes")}）");
    }

    /// <summary>消費執行緒：把來源的 Annex-B 流切成 AU 推進佇列。來源結束時清掉登記。</summary>
    private void ReadSourceSync(ChannelState state, LiveFrameQueue queue, IQctekLiveSource source, CancellationToken cancellationToken, bool pending)
    {
        var buffer = new byte[64 * 1024];
        var grouper = new QctekH264AccessUnitGrouper();
        try
        {
            var output = source.Output;
            while (!cancellationToken.IsCancellationRequested)
            {
                var count = output.Read(buffer, 0, buffer.Length);
                if (count == 0)
                {
                    break;
                }

                foreach (var unit in grouper.Append(buffer.AsSpan(0, count)))
                {
                    var dropped = queue.Push(unit);
                    if (dropped > 0)
                    {
                        if (pending && !state.PendingOverflowLogged)
                        {
                            state.PendingOverflowLogged = true;
                            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 預備碼流積壓超過 {QctekLiveSession.QueueCapacity} 幀，開始丟棄較舊影格（{_remote}）");
                        }
                        else if (!pending && !state.OverflowLogged)
                        {
                            state.OverflowLogged = true;
                            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 積壓超過 {QctekLiveSession.QueueCapacity} 幀，開始丟棄較舊的影格（{_remote}）");
                        }
                    }

                    if (queue.DroppedKeyframes > 0)
                    {
                        if (pending && !state.PendingKeyframeDropLogged)
                        {
                            state.PendingKeyframeDropLogged = true;
                            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 預備碼流關鍵影格被丟棄（{_remote}）");
                        }
                        else if (!pending && !state.KeyframeDropLogged)
                        {
                            state.KeyframeDropLogged = true;
                            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 的關鍵影格被積壓丟棄，CMS 的畫面會凍住直到下一個 GOP（{_remote}）");
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // 來源錯誤（ffmpeg 退出、管道斷、被 StopChannel 關閉）：吞掉。
        }
        finally
        {
            // 收尾跑在背景執行緒上：這裡的例外沒有人接，冒出去就是整個行程中止。
            // 外層吞掉所有例外並記一行日誌，來源釋放放在 finally 裡確保一定跑到。
            IQctekLiveSource? ended = null;
            try
            {
                foreach (var unit in grouper.Flush())
                {
                    queue.Push(unit);
                }

                if (pending)
                {
                    ended = ReferenceEquals(state.PendingSource, source) ? state.TakePendingSource() : null;
                }
                else
                {
                    ended = ReferenceEquals(state.Source, source) ? state.TakeSource() : null;
                }

                if (ended is not null)
                {
                    string? detail = null;
                    try
                    {
                        detail = ended.DiagnosticDetail;
                    }
                    catch (Exception ex)
                    {
                        _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 來源診斷讀取失敗：{ex.GetType().Name} {ex.Message}");
                    }

                    var streamLabel = pending
                        ? (state.PendingStream == 0 ? "主" : "子")
                        : (_subStream == 0 ? "主" : "子");
                    _log?.Invoke(
                        $"LIVE：{ChannelLabel(state.Channel)} {(pending ? "預備來源" : "來源")}結束（{streamLabel}碼流，{_remote}）" +
                        $"{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $"：{detail}")}");
                }
            }
            catch (Exception ex)
            {
                try
                {
                    _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 消費執行緒收尾失敗：{ex.GetType().Name} {ex.Message}");
                }
                catch (Exception)
                {
                    // 日誌本身也失敗（例如呼叫端關閉）：收尾不能因此中斷。
                }
            }
            finally
            {
                if (ended is not null)
                {
                    DisposeQuietly(ended);
                }
            }
        }
    }

    private void PromotePending(ChannelState state, DateTimeOffset wallClock)
    {
        var pending = state.TakePendingSource();
        if (pending is null)
        {
            return;
        }

        var old = state.TakeSource();
        StopReader(state.ReaderCts, state.Reader);
        state.ReaderCts = state.PendingReaderCts;
        state.Reader = state.PendingReader;
        state.PendingReaderCts = null;
        state.PendingReader = null;

        state.SetSource(pending);
        state.SourceStartedAt = state.PendingSourceStartedAt == DateTimeOffset.MinValue ? wallClock : state.PendingSourceStartedAt;
        state.LastVideoAt = DateTimeOffset.MinValue;
        state.Queue.Clear();
        while (state.PendingQueue.TryPop(out var queued) && queued is not null)
        {
            state.Queue.Push(queued);
        }
        state.Audio = state.PendingAudio;
        state.NextAudioAtMs = state.PendingNextAudioAtMs;
        state.AudioDropLogged = state.PendingAudioDropLogged;
        state.OverflowLogged = state.PendingOverflowLogged;
        state.KeyframeDropLogged = state.PendingKeyframeDropLogged;
        state.PendingAudio = null;
        state.PendingQueue.Clear();
        state.PendingStream = -1;
        state.PendingSourceAttemptAt = DateTimeOffset.MinValue;
        state.PendingSourceStartedAt = DateTimeOffset.MinValue;

        if (old is not null)
        {
            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 切到 {(_subStream == 0 ? "主" : "子")}碼流首幀已到，舊碼流停止（{_remote}）");
            DisposeQuietly(old);
        }
        else
        {
            _log?.Invoke($"LIVE：{ChannelLabel(state.Channel)} 切到 {(_subStream == 0 ? "主" : "子")}碼流首幀已到（{_remote}）");
        }
    }

    private void StopPending(ChannelState state, string reason)
    {
        var pending = state.TakePendingSource();
        StopReader(state.PendingReaderCts, state.PendingReader);
        state.PendingReaderCts = null;
        state.PendingReader = null;
        state.PendingQueue.Clear();
        state.PendingAudio = null;
        state.PendingNextAudioAtMs = 0;
        state.PendingStream = -1;
        state.PendingSourceAttemptAt = DateTimeOffset.MinValue;
        state.PendingSourceStartedAt = DateTimeOffset.MinValue;
        if (pending is not null)
        {
            var detail = pending.DiagnosticDetail;
            _log?.Invoke(
                $"LIVE：{ChannelLabel(state.Channel)} 預備來源停止（{reason}，{_remote}）" +
                $"{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $"：{detail}")}");
            DisposeQuietly(pending);
        }
    }

    private static void StopReader(CancellationTokenSource? cts, Thread? reader)
    {
        cts?.Cancel();
        if (reader is not null && Thread.CurrentThread != reader)
        {
            try
            {
                reader.Join(TimeSpan.FromSeconds(2));
            }
            catch (ThreadStateException)
            {
                // 執行緒還沒 Start 就被收掉：沒有東西可等，交給呼叫端繼續收尾。
            }
        }
        cts?.Dispose();
    }

    private void StopChannel(ChannelState state, string reason)
    {
        // 先立旗再收：來源建立移到開啟執行緒後，「收掉」與「建立完成」會競速，
        // 開啟執行緒在落地前後都會看這面旗，避免把來源掛到已收掉的頻道。
        state.Closed = true;
        var source = state.TakeSource();
        var pending = state.TakePendingSource();
        state.LastStatusAt = DateTimeOffset.MinValue;
        state.Queue.Clear();
        state.Audio = null;
        state.NextAudioAtMs = 0;
        StopReader(state.ReaderCts, state.Reader);
        state.ReaderCts = null;
        state.Reader = null;
        StopPendingReaderOnly(state);

        if (source is not null)
        {
            var detail = source.DiagnosticDetail;
            _log?.Invoke(
                $"LIVE：{ChannelLabel(state.Channel)} 來源停止（{reason}，{(_subStream == 0 ? "主" : "子")}碼流，{_remote}）" +
                $"{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $"：{detail}")}");
            DisposeQuietly(source);
        }
        if (pending is not null)
        {
            var detail = pending.DiagnosticDetail;
            _log?.Invoke(
                $"LIVE：{ChannelLabel(state.Channel)} 預備來源停止（{reason}，{_remote}）" +
                $"{(string.IsNullOrWhiteSpace(detail) ? string.Empty : $"：{detail}")}");
            DisposeQuietly(pending);
        }
    }

    private static void StopPendingReaderOnly(ChannelState state)
    {
        StopReader(state.PendingReaderCts, state.PendingReader);
        state.PendingReaderCts = null;
        state.PendingReader = null;
        state.PendingQueue.Clear();
        state.PendingAudio = null;
        state.PendingNextAudioAtMs = 0;
        state.PendingStream = -1;
        state.PendingSourceAttemptAt = DateTimeOffset.MinValue;
        state.PendingSourceStartedAt = DateTimeOffset.MinValue;
    }

    private void StopAll()
    {
        for (var i = 0; i < _channels.Length; i++)
        {
            var state = _channels[i];
            if (state is null)
            {
                continue;
            }

            _channels[i] = null;
            StopChannel(state, "連線結束");
        }
    }

    private static void DisposeQuietly(IQctekLiveSource source)
    {
        try
        {
            source.DisposeAsync().GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // 來源收尾失敗（行程已死等）不影響通道本身的關閉。
        }
    }


    private void LogRawKeepAliveIfChanged(ReadOnlySpan<byte> raw, int subStream, bool[] bits)
    {
        if (raw.Length < QctekLiveSession.KeepAliveLength) return;
        var hash = 17;
        for (var i = 0; i < QctekLiveSession.KeepAliveLength; i++) hash = unchecked((hash * 31) + raw[i]);
        if (_rawKeepAliveLogged && hash == _lastRawKeepAliveHash) return;
        _rawKeepAliveLogged = true;
        _lastRawKeepAliveHash = hash;
        var bitmapHex = Convert.ToHexString(raw.Slice(0x10, 16));
        var on = 0;
        for (var i = 0; i < bits.Length && i < _channels.Length; i++) if (bits[i]) on++;
        Log($"LIVE：keepalive 原始位圖（{_remote}）sub={subStream} on={on} hash={hash} bmap16={bitmapHex}");
    }
    private void Log(string message) => _log?.Invoke(message);
}

/// <summary>
/// keepalive 的累積與解析緩衝：以 0x90 為界逐包解析；不合格的內容原樣交出供傾印。
/// </summary>
public sealed class PendingKeepAlives
{
    private readonly NemoSessionLoop.FrameBuffer _buffer = new();

    public PendingKeepAlives(byte[] initial) => _buffer.Append(initial);

    public void Append(ReadOnlySpan<byte> data) => _buffer.Append(data);

    public bool HasComplete => _buffer.Length >= QctekLiveSession.KeepAliveLength;

    /// <summary>目前緩衝的內容（診斷傾印用；不消耗）。</summary>
    public ReadOnlySpan<byte> Peek => _buffer.Span;

    public bool TryParseNext(out int subStream, out bool[] channels)
        => QctekLiveSession.TryParseKeepAlive(
            _buffer.Span[..QctekLiveSession.KeepAliveLength], out subStream, out channels)
            && ConsumeOne();

    /// <summary>
    /// 重新同步：丟掉位元組流中第一個 <c>QCTEK_RM</c> 頭之前的所有非 keepalive
    /// 資料（QCC 的警報心跳 ALARM_HELLO 是 NEMO 框，會與預覽共用同一條連線——
    /// 真機的 live 通道忽略它們繼續推流，斷線反而殺掉警報與預覽）。
    /// 回傳丟棄的位元組數；連下一個頭都不完整時丟到只剩尾端可能半個頭。
    /// </summary>
    public int Resync()
    {
        var span = _buffer.Span;
        var searchFrom = 1; // 開頭就是頭的情況在 TryParseNext 已被處理（格式錯才會到這）
        while (searchFrom <= span.Length - 8)
        {
            var at = span[searchFrom..].IndexOf("QCTEK_RM"u8);
            if (at < 0)
            {
                break;
            }

            var head = searchFrom + at;
            if (head + QctekLiveSession.KeepAliveLength <= span.Length)
            {
                // 後面夠一個完整 keepalive：丟掉頭之前的雜訊，讓下一輪 TryParseNext 解它。
                _buffer.Consume(head);
                return head;
            }

            // 頭之後不完整：丟到這個頭為止（半個頭留給下一輪 Append 補完）。
            _buffer.Consume(head);
            return head;
        }

        // 沒有任何頭：保留尾端 7 bytes（可能是被切斷的半個頭），其餘全丟。
        var keep = Math.Min(7, span.Length);
        var discard = span.Length - keep;
        if (discard > 0)
        {
            _buffer.Consume(discard);
        }

        return discard;
    }

    /// <summary>取走一個已解析的 keepalive；解析失敗時交出全部（呼叫端傾印後關線）。</summary>
    public byte[] TakeBroken()
    {
        var copy = _buffer.ToArray();
        _buffer.Consume(_buffer.Length);
        return copy;
    }

    private bool ConsumeOne()
    {
        _buffer.Consume(QctekLiveSession.KeepAliveLength);
        return true;
    }
}

/// <summary>單一頻道的即時影像狀態（來源、消費執行緒、積壓佇列、狀態幀節流）。</summary>
internal sealed class ChannelState
{
    private IQctekLiveSource? _source;
    private IQctekLiveSource? _pendingSource;

    public ChannelState(int channel) => Channel = channel;

    public int Channel { get; }

    /// <summary>目前來源；<c>null</c>＝未建立或已結束（tick 會回 0x8002）。</summary>
    /// <remarks>
    /// 讀取原子；<b>釋放一律走 <see cref="TakeSource"/></b>：消費執行緒的清理
    /// （來源自己讀完）與 bitmap 停用（<see cref="LiveRunSync.StopChannel"/>）兩條路
    /// 都可能先到，用交換保證只有一方釋放，不會雙重 Dispose。
    /// </remarks>
    public IQctekLiveSource? Source => _source;

    public IQctekLiveSource? TakeSource() => Interlocked.Exchange(ref _source, null);

    public void SetSource(IQctekLiveSource? source)
    {
        Interlocked.Exchange(ref _source, source);
        if (source is not null)
        {
            HadSource = true;
        }
    }

    /// <summary>切主/子碼流時的預備來源：舊來源繼續播，直到預備來源產出第一幀再切換。</summary>
    public IQctekLiveSource? PendingSource => _pendingSource;
    public IQctekLiveSource? TakePendingSource() => Interlocked.Exchange(ref _pendingSource, null);
    public void SetPendingSource(IQctekLiveSource? source) => Interlocked.Exchange(ref _pendingSource, source);
    public Thread? PendingReader { get; set; }
    public CancellationTokenSource? PendingReaderCts { get; set; }
    public LiveFrameQueue PendingQueue { get; } = new(QctekLiveSession.QueueCapacity);
    public AudioFrameAssembler? PendingAudio { get; set; }
    public long PendingNextAudioAtMs { get; set; }
    public byte[] PendingAudioReadBuffer { get; } = new byte[4096];
    public byte[] PendingAudioFrame { get; } = new byte[QctekAudioArguments.FrameLength];
    public bool PendingAudioDropLogged { get; set; }
    public bool PendingOverflowLogged { get; set; }
    public bool PendingKeyframeDropLogged { get; set; }
    public DateTimeOffset PendingSourceStartedAt { get; set; } = DateTimeOffset.MinValue;
    public DateTimeOffset PendingSourceAttemptAt { get; set; } = DateTimeOffset.MinValue;
    public int PendingStream { get; set; } = -1;

    /// <summary>是否曾成功建立過來源（區分「proxy 未建立」與「攝影機資訊無效」）。</summary>
    public bool HadSource { get; private set; }

    public Thread? Reader { get; set; }

    public CancellationTokenSource? ReaderCts { get; set; }

    public LiveFrameQueue Queue { get; } = new(QctekLiveSession.QueueCapacity);

    /// <summary>音訊組帧器；來源沒有音軌時是 <c>null</c>（tick 什麼都不做）。</summary>
    public AudioFrameAssembler? Audio { get; set; }

    /// <summary>下一個音訊幀可以送出的時刻（<see cref="Environment.TickCount64"/>）。</summary>
    public long NextAudioAtMs { get; set; }

    /// <summary>一次從來源讀取的暫存（非阻塞讀，一個 datagram 遠小於此）。</summary>
    public byte[] AudioReadBuffer { get; } = new byte[4096];

    /// <summary>要寫出的那一幀（固定 1000 bytes，避免每幀配置）。</summary>
    public byte[] AudioFrame { get; } = new byte[QctekAudioArguments.FrameLength];

    /// <summary>是否已記錄過「音訊積壓丟棄」（只記第一次，避免每丟一幀就洗版）。</summary>
    public bool AudioDropLogged { get; set; }

    /// <summary>上次狀態幀（或影格）送出的時刻；狀態幀靠它節流到每秒一個。</summary>
    public DateTimeOffset LastStatusAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>上次嘗試建立來源的時刻（重試節流）。</summary>
    public DateTimeOffset SourceAttemptAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>最近一次來源啟動的時刻（診斷：判斷是新建來源還是卡在舊來源）。</summary>
    public DateTimeOffset SourceStartedAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>最近一次送出影像幀的時刻（診斷：區分「來源沒影格」與「送不出去」）。</summary>
    public DateTimeOffset LastVideoAt { get; set; } = DateTimeOffset.MinValue;

    /// <summary>上次無影格診斷的時刻/內容（避免每秒洗版，但狀態變化要即時記）。</summary>
    public DateTimeOffset LastNoFrameLogAt { get; set; } = DateTimeOffset.MinValue;
    public string LastNoFrameDetail { get; set; } = string.Empty;

    /// <summary>是否已記錄過「積壓丟棄」（只記第一次，避免每丟一幀就洗版）。</summary>
    public bool OverflowLogged { get; set; }

    /// <summary>是否已記錄過「關鍵影格被積壓丟棄」（同上，只記第一次）。</summary>
    public bool KeyframeDropLogged { get; set; }

    /// <summary>此頻道目前是否在 keepalive 位圖中；false 代表 QCC 已取消訂閱但仍在寬限內。</summary>
    public bool InBitmap { get; set; } = true;
    public DateTimeOffset BitmapRemovedAt { get; set; } = DateTimeOffset.MaxValue;

    /// <summary>
    /// 此頻道已被收掉（<see cref="LiveRunSync.StopChannel"/> 跑過）。來源建立移到開啟執行緒後，
    /// 「建立完成」與「頻道收掉」會競速：落地前與落地後都要檢查，落敗的一方自己收掉來源，
    /// 否則 ffmpeg 與攝影機的 RTSP 工作階段會掛在沒有消費者的頻道上直到來源自己結束。
    /// </summary>
    public volatile bool Closed;

    private int _opening;
    private int _pendingOpening;
    private int _pendingGeneration;

    /// <summary>開啟執行緒的單飛閘：同一頻道同時只有一條建立執行緒。沒有它，探測超過
    /// 重試間隔（1–3 秒 vs 5 秒邊界）時 tick 會再排一條，兩條同時落地就是重複的
    /// ffmpeg 行程與攝影機工作階段。</summary>
    public bool TryBeginOpen() => Interlocked.CompareExchange(ref _opening, 1, 0) == 0;

    public void EndOpen() => Volatile.Write(ref _opening, 0);

    public bool TryBeginPendingOpen() => Interlocked.CompareExchange(ref _pendingOpening, 1, 0) == 0;

    public void EndPendingOpen() => Volatile.Write(ref _pendingOpening, 0);

    /// <summary>預備來源的嘗試代號：碼流切換會 StopPending 之後重排，落地時以代號判斷
    /// 這次建立還是不是「當前」的那一次——舊嘗試（例如 sub→main→sub 後第一條才回來）
    /// 的碼流可能與當前相同，只比 stream 欄位擋不住。</summary>
    public int PendingGeneration => Volatile.Read(ref _pendingGeneration);

    public int NextPendingGeneration() => Interlocked.Increment(ref _pendingGeneration);
}

/// <summary>每頻道的 AU 佇列：有界、滿了丟最舊（單寫單讀，鎖只是為了 Clear 的安全性）。</summary>
/// <remarks>
/// 溢位的處理原則是「寧可跳段，也不要送解不開的影格」：關鍵影格是解碼器唯一的起點
/// （SPS/PPS 就在它的 block1 裡），把關鍵影格留在積壓裡卻丟掉它後面的影格，或反過來，
/// 結果都是讓 CMS 停在黑畫面直到下一個 GOP。所以新的關鍵影格到達而佇列已滿時，整段
/// 舊積壓直接作廢，從這張關鍵影格重新開始。
/// </remarks>
public sealed class LiveFrameQueue
{
    private readonly object _lock = new();
    private readonly Queue<QctekAccessUnit> _items;
    private readonly int _capacity;

    public LiveFrameQueue(int capacity)
    {
        _capacity = Math.Max(capacity, 1);
        _items = new Queue<QctekAccessUnit>(_capacity);
    }

    /// <summary>累計丟棄的 AU 數（診斷用：這個數字不為 0 就代表曾經積壓到跳段）。</summary>
    public long Dropped { get; private set; }

    /// <summary>累計丟棄的關鍵影格數（不為 0 代表 CMS 曾因此等了一個 GOP）。</summary>
    public long DroppedKeyframes { get; private set; }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _items.Count;
            }
        }
    }

    /// <summary>推入一個 AU；回傳這次為了讓位而丟棄的 AU 數（0 ＝ 沒有丟）。</summary>
    public int Push(QctekAccessUnit unit)
    {
        ArgumentNullException.ThrowIfNull(unit);
        lock (_lock)
        {
            var dropped = 0;
            if (_items.Count >= _capacity)
            {
                if (unit.Keyframe)
                {
                    // 新的解碼起點到了：積壓裡的每一幀都比它舊，而且解不開的機率很高。
                    dropped = EvictAll();
                }
                else
                {
                    dropped = EvictOldest();
                }
            }

            _items.Enqueue(unit);
            return dropped;
        }
    }

    public bool TryPop(out QctekAccessUnit? unit)
    {
        lock (_lock)
        {
            if (_items.Count == 0)
            {
                unit = null;
                return false;
            }

            unit = _items.Dequeue();
            return true;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _items.Clear();
        }
    }

    private int EvictOldest()
    {
        var dropped = _items.Dequeue();
        Dropped++;
        if (dropped.Keyframe)
        {
            DroppedKeyframes++;
        }

        return 1;
    }

    private int EvictAll()
    {
        foreach (var unit in _items)
        {
            if (unit.Keyframe)
            {
                DroppedKeyframes++;
            }
        }

        var count = _items.Count;
        _items.Clear();
        Dropped += count;
        return count;
    }
}
