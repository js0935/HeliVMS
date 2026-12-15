namespace HeliVMS.Rtc;

/// <summary>
/// 啟動 publisher 的委派：拿到已備好的 publisher 與 RTP 目標埠後啟動 ffmpeg。
/// </summary>
/// <remarks>
/// 抽成委派的理由只有一個——測試時不能真的去拉攝影機與 ffmpeg。
/// 回傳非 <c>null</c> 表示啟動失敗，端點層據此回 502 並附上遮蔽過的原因。
/// </remarks>
public delegate Task<PublisherStartException?> PublisherStarter(
    LivePublisher publisher,
    System.Net.IPEndPoint rtpTarget,
    ChannelSource source,
    CancellationToken token);

/// <summary>
/// 一條通道的執行期狀態：一個 ingest socket + 一個 ffmpeg publisher + 觀看者集合。
/// <para>
/// 刻意做成<b>每通道一個</b>的獨立物件而非散在字典裡的欄位：publisher 的啟動是
/// 非同步且需要等待就緒的，這種狀態機放在共用的類別裡必然出現「A 通道等 B 通道
/// 的鎖」這種難查的問題。
/// </para>
/// </summary>
internal sealed class ChannelRuntime : IAsyncDisposable
{
    private readonly int _channelId;
    private readonly WhepOptions _options;
    private readonly SemaphoreSlim _startGate = new(1, 1);
    private readonly HashSet<string> _attached = [];
    private readonly Action<int, RtpHeader, ReadOnlyMemory<byte>> _sink;
    private readonly Action<int, RtpHeader, ReadOnlyMemory<byte>>? _audioSink;
    private readonly Func<long> _clock;
    private RtpIngest? _ingest;
    private RtpIngest? _audioIngest;
    private LivePublisher? _publisher;
    private TaskCompletionSource<bool>? _firstPacket;
    private long _lastViewerTicks;
    private bool _disposed;

    /// <summary>建立通道執行期。</summary>
    /// <param name="channelId">通道 ID。</param>
    /// <param name="options">設定。</param>
    /// <param name="sink">收到視訊 RTP 封包時的回呼（轉發給觀看者）。</param>
    /// <param name="clock">
    /// 取「現在」的 UTC ticks。<b>必須與呼叫 <see cref="Attach"/>／<see cref="Detach"/> 時用的是同一個時鐘</b>：
    /// 閒置判斷是拿「現在」減去 <c>_lastViewerTicks</c>，若這裡偷偷用系統時間而那邊用注入時鐘，
    /// 測試會得到一個差了好幾十年的區間，於是閒置回收的行為變成無法驗證。
    /// </param>
    /// <param name="audioSink">
    /// 收到音訊 RTP 封包時的回呼；<c>null</c> 時只計數不轉送（沒有觀看者的測試情境）。
    /// </param>
    public ChannelRuntime(
        int channelId,
        WhepOptions options,
        Action<int, RtpHeader, ReadOnlyMemory<byte>> sink,
        Func<long>? clock = null,
        Action<int, RtpHeader, ReadOnlyMemory<byte>>? audioSink = null)
    {
        _channelId = channelId;
        _options = options;
        _sink = sink;
        _audioSink = audioSink;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow.UtcTicks);
    }

    /// <summary>
    /// publisher 現況。
    /// <para>
    /// 刻意<b>由本類別維護</b>而不是直接看 <see cref="LivePublisher.State"/>：publisher
    /// 的狀態機是 ffmpeg 專屬的細節，而這裡要回答的是「這條通道有沒有在發佈」。
    /// 把兩者綁死會讓協調層無法在沒有 ffmpeg 的環境下測試。
    /// </para>
    /// </summary>
    public PublisherState PublisherState
    {
        get
        {
            if (_publisher is null) return PublisherState.Stopped;

            // ffmpeg 真的退出是唯一的故障來源，交由 publisher 回報。
            if (_publisher.State == PublisherState.Faulted) return PublisherState.Faulted;

            return _firstPacketSeen ? PublisherState.Streaming : PublisherState.Starting;
        }
    }

    /// <summary>是否已收到過 RTP 封包。</summary>
    private volatile bool _firstPacketSeen;

    /// <summary>已收到的 RTP 封包數。</summary>
    public long PacketsReceived => _ingest?.PacketCount ?? 0;

    /// <summary>已收到的音訊 RTP 封包數（沒有音軌的攝影機永遠是 0）。</summary>
    public long AudioPacketsReceived => _audioIngest?.PacketCount ?? 0;

    /// <summary>
    /// 依序號推算「ffmpeg 送了但 ingest 沒收到」的封包數。
    /// <para>
    /// 與 <see cref="PacketsReceived"/> 配著看，就能把「WHEP 沒有畫面」分成兩類：
    /// 這個數字在長，表示封包掉在 ffmpeg→本機這一段；這個數字不動而瀏覽器仍然
    /// 一直送 PLI，表示掉在轉送出去之後（或瀏覽器自己解不開）。
    /// </para>
    /// </summary>
    public long PacketsMissed => _ingest?.PacketsMissed ?? 0;

    /// <summary>
    /// 收到但被丟棄的非本串流封包數（實測是別條通道的 RTCP 落到這個埠，見 <see cref="RtpIngest"/>）。
    /// 它既不算收包也不算漏包，只在診斷時回答「這個埠上是不是還有別人在講話」。
    /// </summary>
    public long PacketsForeign => _ingest?.ForeignPackets ?? 0;

    /// <summary>publisher 的錯誤描述（已遮蔽）；正常時為 <c>null</c>。</summary>
    public string? Problem => PublisherState switch
    {
        PublisherState.Faulted when !string.IsNullOrWhiteSpace(_publisher?.LastError) => _publisher!.LastError,
        PublisherState.Faulted when _publisher?.ExitCode is { } code => $"ffmpeg 已結束（代碼 {code}）。",
        PublisherState.Faulted => "ffmpeg 已結束。",
        _ => null,
    };

    /// <summary>記得有人正在看這條通道。</summary>
    public void Attach(WhepSession session, long nowTicks)
    {
        lock (_attached)
        {
            _attached.Add(session.Id);
        }

        Interlocked.Exchange(ref _lastViewerTicks, nowTicks);
    }

    /// <summary>移除一位觀看者。</summary>
    /// <remarks>
    /// <b>最後一位離開時刻意不把 <c>_lastViewerTicks</c> 推回現在</b>：閒置計時要量的是
    /// 「距離上一次真的有人在看多久」，不是「距離我們處理到這筆移除多久」。
    /// 逾時回收正是反例——會話是在超過 <c>SessionIdleTimeout</c> 之後才被撿走的，
    /// 若 Detach 把時鐘設成回收當下，publisher 的閒置倒數就被重啟，得多等一個
    /// <c>PublisherIdleTimeout</c> 才關得掉。
    /// </remarks>
    public void Detach(string sessionId, long nowTicks)
    {
        lock (_attached)
        {
            _attached.Remove(sessionId);

            // 還有別人在看就重新起算；沒人看就保留「最後一次有人在看」的時間。
            if (_attached.Count > 0) Interlocked.Exchange(ref _lastViewerTicks, nowTicks);
        }
    }

    /// <summary>
    /// 確保 publisher 已啟動且就緒。
    /// <para>
    /// 第一次呼叫會真的啟動 ffmpeg 並<b>等到第一個 RTP 封包</b>才回傳：沒有這一步，
    /// API 端點會在 ffmpeg 還在連線時就回 201，瀏覽器拿到一個不會有畫面的 200。
    /// 後續呼叫則直接共用同一個 publisher——這正是「每通道一次編碼」的重點。
    /// </para>
    /// </summary>
    public async Task EnsurePublisherAsync(
        ChannelSource source,
        PublisherStarter starter,
        CancellationToken token)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ChannelRuntime));

        // 有人正在要求這條通道：從這裡到第一個 RTP 封包到達（最長 PublisherStartTimeout，預設 30 秒）
        // 之間，這位觀眾還不會被登記成會話，所以對維護迴圈而言與「沒有人在看」一模一樣。
        // 若閒置時鐘還停在「從未有人看過」（0），一輪維護就會把正在等首包的 ffmpeg 收掉——
        // 症狀是格子在「連線建立中」卡到請求逾時，而日誌看起來只是「回收了閒置的 publisher」。
        // 先把「有人要來看」記下來，維護迴圈的判準就與實際情況一致。
        Interlocked.Exchange(ref _lastViewerTicks, _clock());

        // 快速路徑：已經在串流就不要再搶鎖。
        if (_publisher is not null && PublisherState == PublisherState.Streaming) return;

        TaskCompletionSource<bool> firstPacket;

        await _startGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_publisher is not null && PublisherState == PublisherState.Streaming) return;

            if (_publisher is { State: PublisherState.Faulted or PublisherState.Stopped })
            {
                await TeardownAsync().ConfigureAwait(false);
            }

            _ingest = new RtpIngest();
            _ingest.OnPacket = OnPacket;
            // 一次幾千個「漏包」幾乎都是序號跳號（publisher 重啟、攝影機端重建串流）而不是掉包：
            // 有了這一行，現場問「packetsMissed 三萬多是不是掉包」時不必再猜。
            _ingest.OnLargeGap = (gap, from, to) => WhepDiagnostics.Write(
                $"channel={_channelId} ingest-seq-jump gap={gap} from={from} to={to}");

            // 這條 socket 只該有一個發送者；第二個 SSRC 出現就是「兩個 ffmpeg 同時在送」。
            _ingest.OnSourceChange = (previous, current, seq) => WhepDiagnostics.Write(
                $"channel={_channelId} ingest-source-change from=0x{previous:x8} to=0x{current:x8} seq={seq}");

            // 落到這個埠的 RTCP（ffmpeg 把 RTCP 送到 port+1，而那個號碼常常是別條通道的 ingest）：
            // 一次就寫一行，說明「這個埠上還有別人在講話」，它不算收包也不算漏包。
            _ingest.OnForeignPacket = (payloadType, seq) => WhepDiagnostics.Write(
                $"channel={_channelId} ingest-foreign-packet pt={payloadType} seq-field={seq}"
                + "（不是本串流的 RTP：實測是別條通道 ffmpeg 的 RTCP 落到 port+1）");
            _ingest.Start();

            // 音訊走第二條 socket：ffmpeg 的 RTP muxer 一個輸出只能帶一條串流，
            // 而兩條 ingest 用不同的 payload type（96／97）互相過濾。
            _audioIngest = new RtpIngest(LiveEncodeOptions.AudioPayloadType);
            _audioIngest.OnPacket = OnAudioPacket;
            _audioIngest.Start();

            // 這次啟動自己的首包訊號。等待發生在鎖外（見下方），而 TeardownAsync 會把
            // _firstPacket 清成 null——若那時才去讀欄位，拆除動作會被誤讀成「已經有畫面」，
            // 讓 OpenAsync 成功回應，瀏覽器拿到 201 卻永遠沒畫面而且 log 乾淨。
            // 帶著自己這份快照進去等，別人的拆除就取消不到它。
            _firstPacket = firstPacket =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var publisher = new LivePublisher(_options, LiveEncodeOptions.Default);

            // 告訴 publisher 音訊要送去哪個埠；攝影機沒有音軌時它會自己略過（見 AudioPresenceProbe）。
            publisher.AudioTarget = _audioIngest.Target;

            // 先掛上再啟動：啟動失敗時 Teardown 才會連 publisher 一起收乾淨。
            _publisher = publisher;

            var failure = await starter(publisher, _ingest.Target, source, token).ConfigureAwait(false);
            if (failure is not null)
            {
                await TeardownAsync().ConfigureAwait(false);
                throw failure;
            }
        }
        finally
        {
            _startGate.Release();
        }

        // 等第一個封包（含逾時）。放在鎖外，避免 30 秒的等待卡住其他觀看者。
        await WaitForFirstPacketAsync(firstPacket, token).ConfigureAwait(false);
    }

    private void OnPacket(RtpHeader header, ReadOnlyMemory<byte> payload)
    {
        // 每個 publisher 的第一個封包記一行：publisher 被重啟（逾時、ffmpeg 掛掉後重建）
        // 時，這一行是唯一能看出「這條通道的序號為什麼跳了」的地方。
        if (!_firstPacketSeen)
        {
            WhepDiagnostics.Write(
                $"channel={_channelId} first-rtp seq={header.SequenceNumber} ssrc={header.Ssrc}");
        }

        _firstPacketSeen = true;
        _publisher?.MarkStreaming();
        _firstPacket?.TrySetResult(true);
        _sink(_channelId, header, payload);
    }

    private void OnAudioPacket(RtpHeader header, ReadOnlyMemory<byte> payload)
    {
        // 音訊封包不參與「首包就緒」判定：publisher 的狀態是「有沒有畫面」，
        // 若讓音訊先到就把狀態翻成 Streaming，瀏覽器會在沒有影像時被宣告成功。
        _audioSink?.Invoke(_channelId, header, payload);
    }

    private async Task WaitForFirstPacketAsync(
        TaskCompletionSource<bool> firstPacket,
        CancellationToken token)
    {
        try
        {
            // 逾時有兩種後果要分清楚：ffpeg 自己退出（該回 502 並附上遮蔽過的 stderr），
            // 或只是還沒出畫面（回 504，讓 UI 有機會重試）。
            var completed = await Task.WhenAny(firstPacket.Task, Task.Delay(_options.PublisherStartTimeout, token))
                .ConfigureAwait(false);

            if (completed == firstPacket.Task)
            {
                await firstPacket.Task.ConfigureAwait(false);
                return;
            }

            token.ThrowIfCancellationRequested();

            if (PublisherState == PublisherState.Faulted)
            {
                var reason = string.IsNullOrWhiteSpace(_publisher?.LastError)
                    ? $"ffmpeg 已結束（代碼 {_publisher?.ExitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "未知"}）。"
                    : _publisher!.LastError;

                throw new PublisherStartException($"ffmpeg 無法從此攝影機串流：{reason}");
            }

            // 逾時時 ffmpeg 通常「還活著、而且什麼都沒印」：它對連不上或認證失敗的 RTSP 會
            // 無聲地無限重連（連 -loglevel info 都沒有輸出，實測確認）。所以這裡不能只說
            // 「沒收到封包」——那等於叫維運自己去猜；直接列出這個形狀最常見的三個原因。
            throw new PublisherStartException(
                $"超過 {_options.PublisherStartTimeout.TotalSeconds:0} 秒仍未收到 RTP 封包"
                + "（ffmpeg 仍在重試連線）。常見原因：RTSP 位址不可達、連接埠被防火牆擋下，或帳密錯誤。");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new PublisherStartException("等待第一個 RTP 封包時逾時。");
        }
    }

    /// <summary>沒有觀看者且閒置逾時時關掉 publisher，省下 32 路的無謂 CPU。</summary>
    public async Task StopPublisherIfIdleAsync(TimeSpan idle, CancellationToken token)
    {
        if (_publisher is null) return;

        lock (_attached)
        {
            if (_attached.Count > 0) return;
        }

        if (_clock() - Interlocked.Read(ref _lastViewerTicks) < idle.Ticks) return;

        await _startGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            lock (_attached)
            {
                if (_attached.Count > 0) return;
            }

            if (_clock() - Interlocked.Read(ref _lastViewerTicks) < idle.Ticks) return;
            await TeardownAsync().ConfigureAwait(false);
        }
        finally
        {
            _startGate.Release();
        }
    }

    /// <summary>
    /// 收掉 publisher 與 ingest，並清掉首包訊號。
    /// <para>
    /// 對測試開放（internal 而非 private）是為了讓「等待首包期間被拆除」這個競態
    /// 能被確定性地驗證：<see cref="DisposeAsync"/> 走這條路時不會經過 <c>_startGate</c>，
    /// 所以它是唯一能在 <see cref="EnsurePublisherAsync"/> 等封包的同時清掉首包訊號的入口。
    /// 靠時序去撞這個交錯會得到一個偶發綠的測試，那等於沒有測試。
    /// </para>
    /// </summary>
    internal async Task TeardownAsync()
    {
        if (_ingest is not null)
        {
            _ingest.OnPacket = null;
            await _ingest.DisposeAsync().ConfigureAwait(false);
            _ingest = null;
        }

        if (_audioIngest is not null)
        {
            _audioIngest.OnPacket = null;
            await _audioIngest.DisposeAsync().ConfigureAwait(false);
            _audioIngest = null;
        }

        if (_publisher is not null)
        {
            await _publisher.DisposeAsync().ConfigureAwait(false);
            _publisher = null;
        }

        _firstPacket = null;
        _firstPacketSeen = false;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await TeardownAsync().ConfigureAwait(false);
        _startGate.Dispose();
    }
}
