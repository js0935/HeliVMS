using System.Diagnostics;
using System.Security.Cryptography;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording;

/// <summary>
/// 連續錄影：一個長跑 ffmpeg ＋ segment muxer，換段不重連 RTSP。
/// </summary>
/// <remarks>
/// <para>
/// <b>為什麼不是「一段一個 ffmpeg」。</b>舊的 <see cref="SegmentRecorder"/> 每段重開一次
/// ffmpeg，換段就等於重連 RTSP：實測（2026-12-14 12:43 本機，攝影機03）舊段內容停在
/// 04:43:35、新段 04:43:42.7 才起、新段<b>第一格到 04:43:56</b> 才出現——每五分鐘、
/// 每台攝影機都有一段 13–21 秒沒有內容的洞，回放只能誠實地定格。
/// </para>
/// <para>
/// <b>為什麼不能「下一段提前起跑」。</b>這些攝影機只給一條 RTSP session：錄影機佔用時
/// 第二個 ffmpeg 開不起來（實測三個不同 URL 都是 <c>Invalid data found when processing
/// input</c>，停掉錄影後同一個 URL 立刻可開）。所以只能「一條連線、多個檔案」。
/// </para>
/// <para>
/// <b>運作方式。</b>ffmpeg 以 <c>-f segment -strftime 1</c> 直接寫
/// <c>seg-HHMMSS.mp4.tmp</c>；muxer 每到 <c>-segment_time</c> 就在下一個關鍵影格換檔。
/// 這裡每 250ms 看一次目錄：出現新檔就把前一個改名成正式檔、探測長度、算雜湊、寫索引，
/// 並替新檔插一列 <c>tmp</c>（起點取檔案建立時刻）。整點重開行程（換目錄），所以
/// 一個小時只有一次重連。
/// </para>
/// <para>
/// 與 <see cref="SegmentRecorder"/> 的契約相同（<see cref="ISegmentRecorder"/>），
/// 差別只在換段的方式；索引欄位、資料夾結構、<c>.tmp</c> 慣例都不變，回放端與
/// <see cref="TemporarySegmentRecovery"/> 不需要改。
/// </para>
/// </remarks>
public sealed class ContinuousSegmentRecorder : ISegmentRecorder
{
    /// <summary>看目錄與看檔案大小的節奏。250ms 讓換段後的新檔幾乎立刻被索引到。</summary>
    public const int PollIntervalMs = 250;

    /// <summary>
    /// 分段容器的選項：fMP4、每個關鍵影格切一個 fragment，再加上固定的 fragment 上限。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>frag_duration=2000000</c>（微秒）讓「有時間戳的串流」在關鍵影格之間也落地，
    /// 檔案長度因此每 6–8 秒跳一次，而不是只在關鍵影格跳（實測長 GOP 來源：
    /// 只有 <c>frag_keyframe</c> 時 0–30 秒停在 28 bytes，加上之後 8／16／22 秒各有一次成長）。
    /// 停滯判定因此可以退回它原本的意思：真的沒有資料。
    /// </para>
    /// <para>
    /// <b>但它救不了「封包沒有 DTS」的串流，所以停滯判定不能只看檔案大小。</b>
    /// 2026-12-15 現場：攝影機02／04／08／12 的暫存檔整段停在 28 bytes（＝只有
    /// <c>ftyp</c>＋空的 <c>moov</c>），30 秒後被判停滯收掉；重連、再停滯，一小時一輪一輪地跑，
    /// 索引只有 50% 的時間有畫面。原因不是相機不送——<c>ffmpeg -progress</c> 的
    /// <c>out_time_us</c> 在同一段時間內照常走到 42 秒，stderr 只有一行
    /// <c>Timestamps are unset in a packet for stream 0</c>：muxer 沒有可信的 DTS 就無法決定
    /// fragment 邊界，於是把整個小時積在記憶體裡、直到收尾才一次寫出。
    /// 所以真正的存活判定是 <see cref="ContinuousSegmentRecorder"/> 讀的 <c>-progress</c>
    /// 輸出（媒體時間有沒有前進），檔案大小只是輔助訊號。
    /// </para>
    /// </remarks>
    public const string SegmentFormatOptions =
        "movflags=frag_keyframe+empty_moov+default_base_moof:frag_duration=2000000";

    /// <summary>
    /// 多久沒有任何進展（檔案沒長大、<c>-progress</c> 的媒體時間也沒前進）就當成串流停滯。
    /// </summary>
    /// <remarks>
    /// 判準必須是「兩個訊號都沒有」，不能只看檔案長度：有些相機的封包沒有 DTS，muxer 因此
    /// 不切 fragment，檔案就一直是 28 bytes 的 header（見 <see cref="SegmentFormatOptions"/>），
    /// 而畫面和資料其實都正常。只看檔案大小會在這種鏡頭上一小時重連上百次。
    /// </remarks>
    public static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 行程啟動後多久還沒出現任何檔案就當成「這條連線沒有開始」，收掉重連。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 沒有這道閘，一個「連得上但送不出影像」的鏡頭會讓這一輪一路掛到整點：沒有檔案就沒有
    /// 停滯判定（<c>currentLive is null</c>），一小時後才由整點換目錄收掉。現場的症狀是
    /// 那一格一小時完全沒有錄影、沒有任何警示，索引上只是一個洞。
    /// </para>
    /// <para>
    /// <b>門檻必須高於這一隊攝影機最慢的啟動時間，而 90 秒不是。</b>2026-12-15 量測
    /// （本機 5171 現場索引＋<c>ffprobe -read_intervals %+#1</c> 逐台量第一格）：
    /// 攝影機11（<c>61.220.52.50</c>）每一個整點重連後的第一個檔案都在啟動後
    /// <b>86.5／86.8／100.1 秒</b>才出現（12-15 00／01／02 時），而 90 秒的閘在
    /// 10:01:41.788 收掉了 10:00:10 啟動的那一輪——檔案在 1.7 秒後就落地，日誌於是有
    /// <c>produced=0 exit=0 stalled=True 原因=90 秒內沒有收到任何影像</c>，接著再花 90 秒
    /// 重連一次（同一台 ffprobe 現在連 60 秒都拿不到第一個封包；攝影機12 要 43 秒）。
    /// 也就是說：門檻訂得比相機的啟動時間短，閘本身就把「快開始錄了」的那一輪殺掉，
    /// 每小時固定丟掉一個半到兩分鐘的畫面，而且日誌說的原因是錯的（相機有畫面）。
    /// 180 秒＝最慢實測值（100 秒）的兩倍；這道閘要抓的是「連上了但一片都不送」，
    /// 不是催一台慢相機。
    /// </para>
    /// </remarks>
    public static readonly TimeSpan SessionStartTimeout = TimeSpan.FromSeconds(180);

    /// <summary>請 ffmpeg 收尾後等它寫完的長度。</summary>
    public static readonly TimeSpan DefaultGracefulStopTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// 停止時等迴圈收尾的上限；超過就強制砍掉目前的 ffmpeg 再等一小段。
    /// </summary>
    /// <remarks>
    /// SCM／Host 的關機逾時只有約 30 秒：舊版 StopAsync 等 30 秒、DisposeAsync 又再等 30 秒，
    /// 加上收尾時的 ffprobe（最長 30 秒）與雜湊，服務停止時行程被硬砍、ffmpeg 全變孤兒
    /// （現場 2026-12-16：停止後留下 10 個孤兒）。停止要有預算：等不到就砍行程，讓 QuitAsync 立刻返回。
    /// </remarks>
    public static readonly TimeSpan DefaultStopWaitTimeout = TimeSpan.FromSeconds(10);

    /// <summary>強制砍掉 ffmpeg 之後再等迴圈收尾的上限。</summary>
    public static readonly TimeSpan DefaultStopForceWaitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>連續幾次失敗才發停滯警示（與 <see cref="SegmentRecorder"/> 同一個門檻）。</summary>
    public const int FailureReportThreshold = 3;

    /// <summary>
    /// 正常結束（攝影機收掉連線）之後，等這麼久再重連。
    /// </summary>
    /// <remarks>
    /// 攝影機只給少數幾條 RTSP session（錄影一條、即時監看再一條）。舊的 session 在相機端
    /// 不會立刻釋放：實測（2026-12-14 18:32–18:45）連線結束後<b>馬上</b>重連會拿到
    /// <c>DESCRIBE failed: 503 Service Unavailable</c> 或
    /// <c>Invalid data found when processing input</c>，接著每一次重試都再吃一次 503，
    /// 洞就從「相機斷線」變成「我們自己把相機鎖住」。等兩秒再連，503 幾乎消失。
    /// </remarks>
    public static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan BaseRetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 退避上限：相機恢復之後最多等這麼久就會重連。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="SegmentRecorder"/> 用 5 分鐘，理由在那裡成立：它每失敗一次就往
    /// <c>segments</c> 寫一筆 <c>corrupt</c>，一台拔掉線的攝影機一天 17,280 筆。
    /// <b>連續錄影沒有這個代價</b>——它只在檔案真的出現時才建列（<c>BeginSegment</c>），
    /// 失敗一輪只寫一行日誌（<c>FfmpegProcessRegistry.RecordFailure</c> 是記憶體計數）。
    /// 所以這裡唯一要付的是「相機回來後多久才開始錄」。
    /// </para>
    /// <para>
    /// 2026-12-15 現場：攝影機12 在整點換段後連續 4 輪 <c>Invalid data found</c>
    /// （時間戳 10:00:03／10:00:10／10:00:22／10:00:42，就是 5→10→20 秒的退避階梯），
    /// 第 4 輪才成功，索引上因此是一個 51.7 秒的洞；同一台 ffprobe 現在量到第一個封包
    /// 要 43 秒。上限留在 5 分鐘時，一次二十分鐘的斷線會讓相機回來後<b>再黑五分鐘</b>，
    /// 而每一輪只是一次 TCP 連線＋<c>DESCRIBE</c>：一分鐘一次對相機沒有負擔。
    /// </para>
    /// </remarks>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(200);
    private const int MoveRetryAttempts = 5;

    private readonly SegmentRepository _repo;
    private readonly IProcessFactory _processFactory;
    private readonly FfmpegProcessRegistry _registry;
    private readonly Func<string>? _rootSelector;
    private readonly Func<int, string?>? _folderNameFor;
    private readonly Func<DateTime> _clock;
    private readonly Func<string, double?> _probeDuration;
    private readonly Func<int, TimeSpan> _retryDelay;
    private readonly TimeSpan _gracefulStopTimeout;
    private readonly TimeSpan _stopWaitTimeout;
    private readonly TimeSpan _stopForceWaitTimeout;
    private readonly string _rtspTransport;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _cts = new();

    private Task? _loop;
    private string? _root;
    private int _consecutiveFailures;
    private bool _stallReported;
    private bool _disposed;
    private volatile bool _cutRequested;
    private volatile bool _stopRequested;
    private volatile IProcess? _activeProcess;

    public ContinuousSegmentRecorder(
        SegmentRepository repo,
        IProcessFactory? processFactory = null,
        FfmpegProcessRegistry? registry = null,
        Func<string>? rootSelector = null,
        Func<int, string?>? folderNameFor = null,
        Func<DateTime>? clock = null,
        Func<string, double?>? probeDuration = null,
        Func<int, TimeSpan>? retryDelay = null,
        TimeSpan? gracefulStopTimeout = null,
        Action<string>? log = null,
        string rtspTransport = "tcp",
        TimeSpan? stopWaitTimeout = null,
        TimeSpan? stopForceWaitTimeout = null)
    {
        _repo = repo;
        _processFactory = processFactory ?? new DefaultProcessFactory();
        _registry = registry ?? FfmpegProcessRegistry.Shared;
        _rootSelector = rootSelector;
        _folderNameFor = folderNameFor;
        _clock = clock ?? (static () => DateTime.UtcNow);
        _probeDuration = probeDuration ?? new Func<string, double?>(static path => MediaDurationProbe.ProbeSeconds(path));
        _retryDelay = retryDelay ?? RetryDelayFor;
        _gracefulStopTimeout = gracefulStopTimeout ?? DefaultGracefulStopTimeout;
        _stopWaitTimeout = stopWaitTimeout ?? DefaultStopWaitTimeout;
        _stopForceWaitTimeout = stopForceWaitTimeout ?? DefaultStopForceWaitTimeout;
        _rtspTransport = string.Equals(rtspTransport, "udp", StringComparison.OrdinalIgnoreCase) ? "udp" : "tcp";
        _log = log ?? DefaultLog;
    }

    public int ChannelId { get; private set; }

    public string Stream { get; private set; } = "main";

    public string? RtspUrl { get; private set; }

    public bool IsRecording => _loop is { IsCompleted: false };

    public int SegmentSeconds { get; private set; } = RecordingSegmentPolicy.DefaultSeconds;

    /// <summary>最近一次失敗的描述（沒有失敗時為 <see langword="null"/>）。</summary>
    public string? LastFailure { get; private set; }

    /// <summary>ffmpeg 最近的 stderr（已遮蔽帳密）。</summary>
    public string LastFfError { get; private set; } = string.Empty;

    public event EventHandler<SegmentRecord>? SegmentCompleted;

    public event EventHandler<RecordingStallInfo>? RecordingStalled;

    public event EventHandler<int>? RecordingResumed;

    public Task StartAsync(
        int channelId,
        string rtspUrl,
        string recordingsRoot,
        string stream = "main",
        int? segmentSeconds = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rtspUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(recordingsRoot);
        ObjectDisposedException.ThrowIf(_disposed, this);

        ChannelId = channelId;
        RtspUrl = rtspUrl;
        Stream = stream;
        _root = recordingsRoot;
        SegmentSeconds = Math.Clamp(
            segmentSeconds ?? RecordingSegmentPolicy.DefaultSeconds,
            RecordingSegmentPolicy.MinSeconds,
            RecordingSegmentPolicy.MaxSeconds);

        _loop = Task.Run(() => LoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_loop is null)
        {
            return;
        }

        _stopRequested = true;
        _cts.Cancel();

        // 停止要有預算：等不到迴圈收尾（可能卡在 ffprobe 30 秒或雜湊大檔）就強制砍掉目前的 ffmpeg，
        // 讓迴圈的 QuitAsync 立刻返回，再給一小段時間收尾；無論如何要在 SCM／Host 的關機逾時前返回，
        // 否則行程被硬砍、ffmpeg 全變孤兒（現場 2026-12-16：停止後留下 10 個孤兒）。
        if (!await CompletesWithinAsync(_loop, _stopWaitTimeout).ConfigureAwait(false))
        {
            ForceKillActiveProcess();
            await CompletesWithinAsync(_loop, _stopForceWaitTimeout).ConfigureAwait(false);
        }
    }

    /// <summary>等 <paramref name="task"/> 完成，逾時回 <c>false</c>；完成（含失敗）回 <c>true</c>。</summary>
    private static async Task<bool> CompletesWithinAsync(Task task, TimeSpan timeout)
    {
        try
        {
            await task.WaitAsync(timeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (Exception)
        {
            // 迴圈以例外結束也算結束（停不下來不該讓呼叫端炸）。
            return true;
        }
    }

    /// <summary>強制砍掉目前這一輪的 ffmpeg（停止逾時用）。</summary>
    private void ForceKillActiveProcess()
    {
        var proc = _activeProcess;
        if (proc is null)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill();
            }
        }
        catch (Exception)
        {
            // 已經結束或無權限：下面仍會回報停止完成。
        }
    }

    /// <summary>
    /// 要求「現在這一段」立刻變成可回放的正式檔。
    /// </summary>
    /// <remarks>
    /// segment muxer 不能「當場切檔」，所以這裡請 ffmpeg 收尾（等於換段一次，含一次重連）。
    /// 手動收檔很少發生（操作員按回放），代價可以接受；正常換段完全不重連。
    /// </remarks>
    public async Task<bool> CutAsync(TimeSpan timeout)
    {
        if (_loop is not { IsCompleted: false })
        {
            return false;
        }

        _cutRequested = true;
        var deadline = _clock().Add(timeout);
        while (_clock() < deadline)
        {
            if (!_cutRequested)
            {
                // 迴圈處理完（收尾並重開）會清掉旗標。
                return true;
            }

            await Task.Delay(PollIntervalMs).ConfigureAwait(false);
        }

        return false;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_stopRequested)
        {
            await StopAsync().ConfigureAwait(false);
        }

        // 迴圈還沒結束（停止逾時）時不 dispose CTS：迴圈還在讀 token，dispose 會讓它擲 ObjectDisposedException。
        if (_loop is null || _loop.IsCompleted)
        {
            _cts.Dispose();
        }
    }

    private async Task LoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                bool clean;
                try
                {
                    clean = await RunHourAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LastFailure = ex.ToString();
                    _log($"ch{ChannelId} 例外：{ex.Message}");
                    clean = false;
                }

                if (clean)
                {
                    _consecutiveFailures = 0;
                    if (_stallReported)
                    {
                        _stallReported = false;
                        RecordingResumed?.Invoke(this, ChannelId);
                    }

                    // 讓相機有時間釋放上一條 session（見 ReconnectDelay）。
                    try
                    {
                        await Task.Delay(ReconnectDelay, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    continue;
                }

                if (token.IsCancellationRequested)
                {
                    break;
                }

                _consecutiveFailures++;
                if (!_stallReported && _consecutiveFailures >= FailureReportThreshold)
                {
                    _stallReported = true;
                    RecordingStalled?.Invoke(this, new RecordingStallInfo(
                        ChannelId, _consecutiveFailures, LastFailure ?? string.Empty, LastFfError));
                }

                try
                {
                    await Task.Delay(_retryDelay(_consecutiveFailures), token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            if (_stallReported)
            {
                _stallReported = false;
                RecordingResumed?.Invoke(this, ChannelId);
            }
        }
    }

    /// <summary>
    /// 跑「一個小時」：一條連線、多個檔案。回 true＝正常換小時（或停止），false＝失敗要重試。
    /// </summary>
    private async Task<bool> RunHourAsync(CancellationToken token)
    {
        // LastFailure 描述的是「這一輪」為什麼失敗，所以每一輪開始都要清掉。
        // 不清的後果與 SegmentRecorder 同一個病灶：前一輪的「串流停滯」會留在欄位上，
        // 而這一輪其實是相機連不上（stderr 空白、沒有任何線索），於是 UI 與稽核
        // 用一個已經不存在的理由說明現在的問題。

        LastFailure = null;
        var hourStart = _clock();

        // 整點才重新挑碟（多磁碟溢出）：一個小時只換一次根目錄，換段不換。
        var root = _rootSelector?.Invoke();
        if (string.IsNullOrWhiteSpace(root))
        {
            root = _root!;
        }

        var dir = Path.Combine(
            root,
            string.IsNullOrWhiteSpace(_folderNameFor?.Invoke(ChannelId))
                ? RecordingFolderNaming.LegacyName(ChannelId)
                : _folderNameFor!(ChannelId)!,
            hourStart.ToString("yyyyMMdd"),
            hourStart.ToString("HH"));
        Directory.CreateDirectory(dir);
        _log($"ch{ChannelId} 開始 {dir}");

        // 上一個行程留下的孤兒暫存檔（程式被砍、相機斷流時 ffmpeg 先結束但索引還沒寫）：
        // 先收編成正式檔，否則它們永遠不會進索引，保留清理也刪不到——只會一直佔磁碟。
        await AdoptOrphanTemporariesAsync(dir).ConfigureAwait(false);

        var psi = BuildStartInfo(dir, SegmentSeconds);
        var proc = _processFactory.Start(psi);
        _activeProcess = proc;
        _log($"ch{ChannelId} 行程啟動（segment {SegmentSeconds}s）");
        using var job = _registry.Register(FfmpegJobKind.Record, $"ch{ChannelId:000}/{Stream}");
        var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);
        var mediaClock = new MediaProgressClock();
        var progressTask = ReadProgressAsync(proc.StandardOutput, mediaClock);

        long currentId = -1;
        string? currentLive = null;
        DateTime currentStart = default;
        long lastLength = -1;
        long lastProgressUs = -1;
        var lastGrowth = _clock();
        var produced = 0;
        var exitCode = 0;
        var stalled = false;
        var cut = false;

        try
        {
            while (true)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (_cutRequested)
                {
                    // 手動收檔：請 ffmpeg 收尾，這一段就變成 final，接著重開一條連線。
                    await QuitAsync(proc, job).ConfigureAwait(false);
                    _cutRequested = false;
                    cut = true;
                    break;
                }

                if (proc.HasExited)
                {
                    // 「這台攝影機有沒有錄到東西」才是失敗與否的判準，不是 ffmpeg 的退出碼：
                    // 串流被攝影機收掉時 ffmpeg 常以非零碼結束，但這一段其實寫得好好的。
                    // 照退出碼算失敗，會讓「每 30 秒斷流一次」的攝影機永遠掛著
                    // 「錄影異常·連續 3 段未寫入」——而磁碟上明明每一段都在（2026-12-14 18:01 現場）。
                    exitCode = proc.ExitCode;
                    break;
                }

                if (_clock().Hour != hourStart.Hour)
                {
                    // 整點換目錄：一個小時重連一次，換來每段都不必重連。
                    await QuitAsync(proc, job).ConfigureAwait(false);
                    break;
                }

                if (currentLive is null && _clock() - hourStart > SessionStartTimeout)
                {
                    // 連得上但一張畫面都沒來（相機不送、或工作階段卡在 PLAY）：收掉重連，
                    // 否則這一輪會一路掛到整點，那一格一小時完全沒有錄影。
                    LastFailure =
                        $"{SessionStartTimeout.TotalSeconds:0} 秒內沒有收到任何影像（連線沒有開始）";
                    job.Fail(LastFailure);
                    await QuitAsync(proc, job).ConfigureAwait(false);
                    stalled = true;
                    break;
                }

                var live = NewestLiveFile(dir);
                if (live is not null && !string.Equals(live, currentLive, StringComparison.OrdinalIgnoreCase))
                {
                    if (currentLive is not null && await FinalizeLiveAsync(currentId, currentLive, currentStart).ConfigureAwait(false))
                    {
                        produced++;
                    }

                    currentLive = live;
                    currentStart = StartOfLiveFile(live);
                    // 同一個檔案可能已經有列（收編時改名失敗、或上一次執行留下的 tmp 列）：
                    // 重用那一列，不要再插第二筆。
                    currentId = _repo.FindIdByPath(FinalPathFor(live))
                        ?? _repo.BeginSegment(ChannelId, Stream, FinalPathFor(live), currentStart);
                    _log($"ch{ChannelId} 新檔 {Path.GetFileName(live)} → 索引 #{currentId}（起點 {currentStart:HH:mm:ss.fff}Z）");
                    lastLength = -1;
                    lastProgressUs = -1;
                    lastGrowth = _clock();
                }

                if (currentLive is not null)
                {
                    // 進展有兩個來源：檔案真的長大了，或 ffmpeg 把更多媒體時間寫進輸出。
                    // 後者是必要的（見 SegmentFormatOptions）：封包沒有 DTS 的相機不會切
                    // fragment，檔案會一直停在 28 bytes 的 header，但 out_time_us 照常前進。
                    var length = SafeLength(currentLive);
                    var progressUs = mediaClock.OutTimeMicroseconds;
                    if (length != lastLength || progressUs != lastProgressUs)
                    {
                        lastLength = length;
                        lastProgressUs = progressUs;
                        lastGrowth = _clock();
                    }
                    else if (_clock() - lastGrowth > StallAfter)
                    {
                        LastFailure =
                            $"{Path.GetFileName(currentLive)} 已 {StallAfter.TotalSeconds:0} 秒沒有新畫面（串流停滯）";
                        job.Fail(LastFailure);
                        await QuitAsync(proc, job).ConfigureAwait(false);
                        stalled = true;
                        break;
                    }
                }

                await Task.Delay(PollIntervalMs, token).ConfigureAwait(false);
            }
        }
        finally
        {
            // 行程還在跑就先把 ffmpeg 收掉：下面的 stderrTask 要等 stderr 關閉（＝行程結束）
            // 才會完成，不收它就一路卡到攝影機下一次斷流——實測（2026-12-14 23:09）關機因此
            // 超過 25 秒被強制清除。先收行程，檔案的鎖也才會放掉，後面的改名才改得成。
            if (!proc.HasExited)
            {
                await QuitAsync(proc, job).ConfigureAwait(false);
            }

            if (currentLive is not null && await FinalizeLiveAsync(currentId, currentLive, currentStart).ConfigureAwait(false))
            {
                produced++;
            }

            var stderr = RtspUri.RedactText(await stderrTask.ConfigureAwait(false));
            // 失敗原因一定要寫在同一行：相機連不上時 stderr 常常是空的（ffmpeg 還卡在 TCP
            // 連線，一行都還沒印），2026-12-15 現場的日誌就只有
            // 「produced=0 exit=-1 stalled=True」——看得到失敗、看不到為什麼。
            _log($"ch{ChannelId} 本輪結束 produced={produced} exit={proc.ExitCode} stalled={stalled} cut={cut}"
                 + (LastFailure is null ? string.Empty : $" 原因={LastFailure}"));
            LastFfError = stderr;
            if ((produced == 0 || exitCode != 0) && !string.IsNullOrWhiteSpace(stderr))
            {
                // 沒有錄到東西時，ffmpeg 的 stderr 是唯一能分辨「相機主動關線」與
                // 「我們這邊逾時」的線索。只留尾巴，避免日誌被長訊息洗掉。
                var tail = stderr.Length > 300 ? stderr[^300..] : stderr;
                _log($"ch{ChannelId} stderr: {tail.Replace('\r', ' ').Replace('\n', ' ')}");
            }
            try
            {
                await proc.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 行程收不掉不影響已經寫好的檔案。
            }

            // 行程結束＝stdout 關閉，讀取器會自己收尾。給它一個上限，避免管線沒關時拖住這一輪。
            try
            {
                await progressTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 進度輸出只是診斷訊號，讀不到不影響收檔。
            }

            _activeProcess = null;
        }

        if (token.IsCancellationRequested || cut)
        {
            return true;
        }

        // 停滯不再單獨算失敗：停滯之前常常已經寫完一整段（攝影機送完一段就停），
        // 那時 UI 的「連續 N 段未寫入」是假的——磁碟上明明有。停滯本身仍會結束這一輪
        // 並重開行程；真的錄不到東西時，後面幾輪 produced=0 自然會累積成警示。

        // 其餘看「這一輪有沒有錄到東西」，不看 ffmpeg 的退出碼：攝影機收掉連線時
        // ffmpeg 常以非零碼結束，但這一段其實寫得好好的（2026-12-14 18:01 現場：
        // 每一段都在磁碟上，UI 卻掛著「錄影異常·連續 3 段未寫入」）。
        //
        // 但「停滯」例外：它是我們自己判定「串流不再送資料」而收掉的，算乾淨結束就永遠不會
        // 累積失敗、也永遠不會亮「錄影異常」——現場於是一邊每 33 秒斷一次、一邊完全沒有警示
        // （2026-12-14，索引只有 31–44% 的時間有畫面）。
        return !stalled && (produced > 0 || exitCode == 0);
    }

    /// <summary>
    /// 讀 ffmpeg 的 <c>-progress</c> 管線（每 0.5 秒一個區塊，<c>key=value</c> 一行）。
    /// </summary>
    /// <remarks>
    /// 為什麼非讀不可：這個管線沒有讀取端時，64 KB 的緩衝填滿就會讓 ffmpeg 阻塞在寫入，
    /// 錄影跟著停住——症狀會是「每一小時剛好停在同一秒」。這裡只關心媒體時間，
    /// 其餘欄位（bitrate／speed）留給人看。
    /// </remarks>
    private static async Task ReadProgressAsync(StreamReader output, MediaProgressClock clock)
    {
        try
        {
            while (await output.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                clock.Feed(line);
            }
        }
        catch (IOException)
        {
            // 行程結束時管線直接關閉，這是正常收尾的一部分。
        }
        catch (ObjectDisposedException)
        {
            // 同上：行程物件已釋放。
        }
    }

    /// <summary>
    /// ffmpeg <c>-progress</c> 的媒體時間。單位微秒，只前進不後退。
    /// </summary>
    /// <remarks>
    /// <c>out_time_us</c> 是新版欄位名，舊版是 <c>out_time_ms</c>（名字誤導，值也是微秒）。
    /// 兩者都接受，任一個讀到就更新：這台機器的 ffmpeg 換版本時不必再改一次。
    /// 值可能是 <c>N/A</c>（還沒有任何封包），解析失敗就維持原值。
    /// </remarks>
    private sealed class MediaProgressClock
    {
        private long _microseconds = -1;

        /// <summary>目前已寫進輸出的媒體時間（微秒）；還沒收到任何回報時是 -1。</summary>
        public long OutTimeMicroseconds => Interlocked.Read(ref _microseconds);

        public void Feed(string line)
        {
            if (!line.StartsWith("out_time_us=", StringComparison.Ordinal)
                && !line.StartsWith("out_time_ms=", StringComparison.Ordinal))
            {
                return;
            }

            if (long.TryParse(
                    line.AsSpan(line.IndexOf('=') + 1),
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var value)
                && value > Interlocked.Read(ref _microseconds))
            {
                Interlocked.Exchange(ref _microseconds, value);
            }
        }
    }

    private ProcessStartInfo BuildStartInfo(string dir, int segmentSeconds)
    {
        var psi = new ProcessStartInfo
        {
            FileName = FfmpegLocator.Ffmpeg,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in new[]
                 {
                     "-hide_banner", "-loglevel", "error",
                     // 錄影的存活判定不只靠檔案大小（見 SegmentFormatOptions）：
                     // 這個管線每 0.5 秒回報一次媒體時間，封包沒有 DTS、muxer 不切 fragment 時
                     // 仍然能分辨「相機還在送」與「串流真的停了」。
                     "-progress", "pipe:1", "-nostats",
                     "-rtsp_transport", _rtspTransport,
                     "-i", RtspUrl!,
                     "-map", "0:v:0",
                     "-c:v", "copy",
                     "-f", "segment",
                     "-segment_time", segmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                     "-segment_format", "mp4",
                     "-segment_format_options", SegmentFormatOptions,
                     "-reset_timestamps", "1",
                     "-strftime", "1",
                     "-y",
                 })
        {
            psi.ArgumentList.Add(arg);
        }

        // ffmpeg 的 -strftime 1 用的是「行程的本地時區」，而資料夾（yyyyMMdd\HH）是 UTC
        // （hourStart = _clock()）。不指定時區時，UTC+8 的機器上 seg-155950 會出現在 UTC 07
        // 的資料夾裡；StartOfLiveFile 把檔名當 UTC 解析就得到 +8 小時的未來時間，而它與
        // 檔案建立時刻的交叉檢查（±10 秒）會因為差 8 小時而失敗，正確的建立時刻反被丟掉。
        // TZ=UTC 讓檔名與資料夾同一個時區（Windows 的 UCRT 與 Linux 的 glibc 都吃這個變數）。
        psi.Environment["TZ"] = "UTC";

        psi.ArgumentList.Add(Path.Combine(dir, "seg-%H%M%S.mp4.tmp"));
        return psi;
    }

    private async Task QuitAsync(IProcess proc, FfmpegProcessRegistry.FfmpegJob job)
    {
        try
        {
            proc.RequestQuit();
            await proc.WaitForExitAsync(CancellationToken.None)
                .WaitAsync(_gracefulStopTimeout)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            job.Fail("錄影收尾逾時，強制結束 ffmpeg");
            try
            {
                proc.Kill();
            }
            catch (Exception)
            {
                // 已經結束了。
            }
        }
    }

    /// <summary>
    /// 把「沒有索引列」的孤兒 <c>.tmp</c> 收編成正式檔。
    /// </summary>
    /// <remarks>
    /// 只有「這台錄影器還沒開始寫」的時候會呼叫（每次開段之前）。判斷依據是檔案建立時刻：
    /// 一分鐘內的檔案可能是別的實例正在寫，不動；更舊的一定是上一個行程留下的。
    /// 收編＝建索引列＋改名＋探測＋雜湊，與正常收尾同一條路徑。
    /// </remarks>
    private async Task AdoptOrphanTemporariesAsync(string dir)
    {
        try
        {
            foreach (var path in Directory.EnumerateFiles(dir, "seg-*.mp4.tmp"))
            {
                var created = SafeCreationTime(path);
                if (created is null || _clock() - created.Value < TimeSpan.FromSeconds(60))
                {
                    continue;
                }

                var start = StartOfLiveFile(path);
                var finalPath = FinalPathFor(path);
                if (_repo.FindIdByPath(finalPath) is not null)
                {
                    // 已經有列了（上一次收編改名失敗、檔案還被鎖著）：不要重插第二列。
                    continue;
                }

                var id = _repo.BeginSegment(ChannelId, Stream, finalPath, start);
                await FinalizeLiveAsync(id, path, start).ConfigureAwait(false);
                _log($"ch{ChannelId} 收編孤兒 {Path.GetFileName(path)} → 索引 #{id}");
            }
        }
        catch (IOException)
        {
            // 目錄被鎖住或檔案剛好被搬走：下一輪再試。
        }
    }

    /// <summary>目錄裡最新的 <c>seg-*.mp4.tmp</c>（＝muxer 正在寫的那一個）。</summary>
    private static string? NewestLiveFile(string dir)
    {
        try
        {
            string? newest = null;
            foreach (var path in Directory.EnumerateFiles(dir, "seg-*.mp4.tmp"))
            {
                if (newest is null || string.CompareOrdinal(path, newest) > 0)
                {
                    newest = path;
                }
            }

            return newest;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>段的起點：檔名的秒級時刻為主，毫秒取檔案的建立時刻（muxer 開檔那一刻）。</summary>
    private DateTime StartOfLiveFile(string livePath)
    {
        var name = Path.GetFileNameWithoutExtension(livePath); // seg-HHMMSS.mp4
        name = Path.GetFileNameWithoutExtension(name);          // seg-HHMMSS
        var seconds = name.Length > 4 ? name[4..] : string.Empty;
        var dir = Path.GetDirectoryName(livePath)!;
        var hourDir = Path.GetFileName(dir);
        var dayDir = Path.GetFileName(Path.GetDirectoryName(dir)!);

        var parsed = _clock();
        if (seconds.Length == 6 &&
            int.TryParse(seconds[..2], out var hh) &&
            int.TryParse(seconds[2..4], out var mm) &&
            int.TryParse(seconds[4..], out var ss) &&
            int.TryParse(dayDir, out var day) &&
            int.TryParse(hourDir, out var hour) &&
            day >= 20000101 && hour is >= 0 and <= 23)
        {
            parsed = new DateTime(
                day / 10000, day / 100 % 100, day % 100, hour, mm, ss, DateTimeKind.Utc);
        }

        var created = SafeCreationTime(livePath);
        if (created is { } c && Math.Abs((c - parsed).TotalSeconds) < 10)
        {
            return c;
        }

        return parsed;
    }

    private static DateTime? SafeCreationTime(string path)
    {
        try
        {
            var utc = File.GetCreationTimeUtc(path);
            return utc.Year > 2000 ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static long SafeLength(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch (IOException)
        {
            return -1;
        }
    }

    /// <summary>
    /// 正式檔名＝暫存檔名去掉 <c>.tmp</c>。
    /// </summary>
    /// <remarks>
    /// <b>不能用帶毫秒的名字。</b>回放端（<c>AppendTemporarySegments</c>）找正在寫的檔案時
    /// 用的是「索引路徑 + <c>.tmp</c>」；segment muxer 的 <c>-strftime</c> 只有秒級，
    /// 索引若記 <c>seg-082648968.mp4</c>，它會去找 <c>seg-082648968.mp4.tmp</c>——
    /// 而磁碟上是 <c>seg-082648.mp4.tmp</c>，於是「正在錄的那一段」永遠找不到，
    /// 回放拖到最右邊就是 NO DATA（實測 2026-12-14 16:28 本機 5171，攝影機03）。
    /// 段起點仍以檔案建立時刻的毫秒寫進索引，只是檔名不帶毫秒。
    /// </remarks>
    private static string FinalPathFor(string livePath)
        => livePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
            ? livePath[..^".tmp".Length]
            : livePath;

    /// <summary>把寫完的 <c>.mp4.tmp</c> 改名成正式檔並寫進索引。</summary>
    private async Task<bool> FinalizeLiveAsync(long segmentId, string livePath, DateTime startUtc)
    {
        if (segmentId < 0)
        {
            return false;
        }

        var finalPath = FinalPathFor(livePath);
        if (!await TryMoveAsync(livePath, finalPath).ConfigureAwait(false))
        {
            // 改名被回放端開著（sharing violation）：索引那一列維持 tmp、檔案留在原處，
            // 回放照樣讀得到，下一次啟動的 TemporarySegmentRecovery 會接手收尾。
            LastFailure = $"收尾時 {Path.GetFileName(livePath)} 仍被開著，暫存段保留。";
            return false;
        }

        var probed = _probeDuration(finalPath);
        var wall = Math.Max(0, (_clock() - startUtc).TotalSeconds);
        var durationSec = RecordedSegmentLength.Resolve(probed, wall);
        var endUtc = durationSec > 0 ? startUtc.AddSeconds(durationSec) : _clock();
        var size = SafeLength(finalPath);
        var sha = ComputeSha256(finalPath);

        _repo.CompleteSegment(segmentId, endUtc, size, durationSec, sha);
        SegmentCompleted?.Invoke(
            this,
            new SegmentRecord
            {
                Id = segmentId,
                ChannelId = ChannelId,
                Stream = Stream,
                StartUtc = startUtc,
                EndUtc = endUtc,
                FilePath = finalPath,
                SizeBytes = size,
                DurationSec = durationSec,
                Format = "mp4",
                Status = SegmentStatus.Final,
                Sha256 = sha,
            });
        return true;
    }

    private static async Task<bool> TryMoveAsync(string livePath, string finalPath)
    {
        for (var attempt = 0; attempt < MoveRetryAttempts; attempt++)
        {
            try
            {
                File.Move(livePath, finalPath, overwrite: false);
                return true;
            }
            catch (IOException)
            {
                await Task.Delay(MoveRetryDelay).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                await Task.Delay(MoveRetryDelay).ConfigureAwait(false);
            }
        }

        return false;
    }

    private static string ComputeSha256(string path)
    {
        try
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>預設診斷日誌的大小上限（與其他 <c>%TEMP%\helivms-*.log</c> 相同）。</summary>
    internal const long DefaultLogMaxBytes = 512 * 1024;

    /// <summary>
    /// 預設診斷輸出：<c>%TEMP%\helivms-continuous.log</c>。
    /// </summary>
    /// <remarks>
    /// 這個錄影器沒有 UI，出錯時（索引寫不進去、改名被鎖、行程提前結束）只能靠這一條線索。
    /// 實測「大部分頻道沒有索引列」時，就是靠它一眼看出「新檔 → 索引 #」根本沒印出來。
    /// 但它不是「一天一行」：2026-12-15 本機量到 17 小時 11,531 行、874 KB，一台相機
    /// 拔線時每 5–60 秒就寫 2–4 行。其餘 <c>%TEMP%\helivms-*.log</c> 都停在 512 KB；
    /// 沒有上限的診斷檔最後會變成幾十 MB，而真正需要的只有最近的尾巴。
    /// </remarks>
    private static void DefaultLog(string line)
    {
        try
        {
            AppendLog(Path.Combine(Path.GetTempPath(), "helivms-continuous.log"), line);
        }
        catch (Exception)
        {
            // 診斷寫不進去不能影響錄影。
        }
    }

    /// <summary>把一行寫進有上限的診斷檔（測試直接呼叫以釘住上限）。</summary>
    internal static void AppendLog(string path, string line)
        => BoundedFileLog.Append(
            path,
            $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}",
            DefaultLogMaxBytes);

    /// <summary>
    /// 連續失敗的退避時間：<see cref="BaseRetryDelay"/> 起指數成長，到
    /// <see cref="MaxRetryDelay"/> 為止。
    /// </summary>
    /// <remarks>
    /// 公開是刻意的：上限（一分鐘）是「相機回來後多久開始錄」的唯一參數，
    /// 突變它不會有任何測試變紅，除非測試直接讀這個函式（<c>退避上限是一分鐘</c>）。
    /// </remarks>
    public static TimeSpan RetryDelayFor(int consecutiveFailures)
    {
        var seconds = BaseRetryDelay.TotalSeconds * Math.Pow(2, Math.Max(0, consecutiveFailures - 1));
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryDelay.TotalSeconds));
    }
}
