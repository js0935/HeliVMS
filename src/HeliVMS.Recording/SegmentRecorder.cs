using System.Diagnostics;
using System.Security.Cryptography;
using HeliVMS.Media;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording;

/// <summary>
/// 錄影服務（§3.2 錄影管道：fMP4、`-c copy`、AAC 轉碼規則）。
/// ffmpeg 直拉 RTSP 主流寫烘時暫存檔，區段收尾後改成正式檔並計算 SHA-256。
/// </summary>
public sealed class SegmentRecorder : ISegmentRecorder
{
    /// <summary>
    /// 未指定分段秒數時的後備值。正式路徑（排程與監看牆錄影）一律傳入
    /// <see cref="RecordingSegmentPolicy.Read"/> 的設定值，此常數僅供直接建構
    /// <see cref="SegmentRecorder"/> 時使用；與政策預設共用同一個數字，避免兩處分歧。
    /// </summary>
    public const int DefaultSegmentSeconds = RecordingSegmentPolicy.DefaultSeconds;

    /// <summary>
    /// 送出收尾請求後等 ffmpeg 自己結束的上限。
    ///
    /// <para>
    /// ffmpeg 收到 <c>q</c> 之後要把當前 fragment 與 moov 寫完才會結束，正常是幾百毫秒；
    /// 8 秒是「攝影機卡住、磁碟很慢」的兜底。不能無限等，也不能太短：太短就退回硬砍，
    /// 得到的正是要修掉的 <c>seg-*.mp4.tmp</c>。
    /// </para>
    /// </summary>
    public static readonly TimeSpan DefaultGracefulStopTimeout = TimeSpan.FromSeconds(8);

    /// <summary>
    /// 區段在 <c>-t</c> 之外還能多跑多久才判定「串流停滯、要求收尾」。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>-t</c> 數的是<b>輸出時長</b>，不是牆鐘。RTSP 停滯時 ffmpeg 收不到新畫面，
    /// 輸出時長就不再前進，<c>-t</c> 也就永遠不會到——這一段永遠不結束，迴圈不會開
    /// 下一段，索引與磁碟都停在同一個 <c>.tmp</c> 上。
    /// </para>
    /// <para>
    /// 實測（2026-12-02 09:17Z）：24 個錄影 ffmpeg 卡了 9 小時以上，索引最後一筆
    /// <c>final</c> 停在 09:15:40，之後完全沒有新錄影；QCC 回放「今天」因此什麼都
    /// 看不到。寬限給 30 秒是為了讓正常的關鍵影格間隔（GOP ≈ 10 秒）不會被誤判。
    /// </para>
    /// </remarks>
    public static readonly TimeSpan SegmentOverrunGrace = TimeSpan.FromSeconds(30);

    private readonly SegmentRepository _repo;
    private readonly IProcessFactory _processFactory;
    private readonly Func<string, string> _audioEncoderArgsFor;
    private readonly Func<string>? _rootSelector;
    private readonly Func<int, string?>? _folderNameFor;
    private readonly FfmpegProcessRegistry _registry;
    private readonly Func<DateTime> _clock;
    private readonly Func<string, double?> _probeDuration;
    private readonly Func<int, TimeSpan> _retryDelay;
    private readonly TimeSpan _gracefulStopTimeout;
    private readonly TimeSpan _segmentOverrunGrace;
    private readonly CancellationTokenSource _cts = new();
    private Process? _process;
    private IProcess? _testProcess;
    private long _activeSegmentId = -1;
    private string? _folderName;
    private Task? _loop;
    private bool _disposed;

    /// <summary>目前這一段開始錄的時間；null 表示沒有在錄（含正介於兩段之間）。</summary>
    private DateTime? _activeSegmentStartUtc;

    /// <summary>
    /// 正在等目前這一段收尾的呼叫者（回放視窗）。用集合而不是單一欄位：
    /// 兩個回放視窗同時開在同一個頻道上時，兩邊都該在檔案出現後立刻看到它。
    /// </summary>
    private readonly List<TaskCompletionSource<bool>> _cutWaiters = [];

    private readonly object _cutGate = new();

    /// <summary>
    /// 短於此長度的段不值得為了一次回放而截斷：剛起的段本來就沒有內容，
    /// 截斷只會在索引裡留下一段長度趨近 0 的錄影（時間軸上幾乎點不到，
    /// 卻多一列索引、多一個檔案），而操作員連按兩次回放時也根本沒有新的畫面可看。
    /// </summary>
    public static readonly TimeSpan MinCutAge = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 同一台錄影機兩次收檔之間的最小間隔。
    /// </summary>
    /// <remarks>
    /// 收檔＝提前換段＝重新連一次 RTSP 並等第一個 IDR，中間會掉約 0.5～2 秒畫面。
    /// 沒有這道冷卻，操作員連按回放（或兩個回放視窗輪流開同一個頻道）就會讓錄影
    /// 一直在重連：多出一堆長度十幾秒的碎片檔，而錄影本身反而殘破。
    /// 30 秒的意義是「一次回放最多換掉半個正常分段」，最壞情況只多約 10% 檔案。
    /// </remarks>
    public static readonly TimeSpan CutCooldown = TimeSpan.FromSeconds(30);

    /// <summary>上一次收檔的時間；<see cref="CutCooldown"/> 用它避免連續截斷。</summary>
    private DateTime? _lastCutUtc;

    public SegmentRecorder(
        SegmentRepository repo,
        IProcessFactory? processFactory = null,
        Func<string, string>? audioEncoderArgsFor = null,
        Func<string>? rootSelector = null,
        FfmpegProcessRegistry? registry = null,
        Func<int, string?>? folderNameFor = null,
        Func<DateTime>? clock = null,
        TimeSpan? gracefulStopTimeout = null,
        Func<string, double?>? probeDuration = null,
        Func<int, TimeSpan>? retryDelay = null,
        TimeSpan? segmentOverrunGrace = null)
    {
        _repo = repo;
        _processFactory = processFactory ?? new DefaultProcessFactory();
        _audioEncoderArgsFor = audioEncoderArgsFor ?? (static url => AudioEncoderArgsFor(url));
        _rootSelector = rootSelector;
        _registry = registry ?? FfmpegProcessRegistry.Shared;
        _folderNameFor = folderNameFor;
        _clock = clock ?? (static () => DateTime.UtcNow);
        _retryDelay = retryDelay ?? RetryDelayFor;
        _probeDuration = probeDuration ?? (static path => MediaDurationProbe.ProbeSeconds(path));
        _gracefulStopTimeout = gracefulStopTimeout ?? DefaultGracefulStopTimeout;
        _segmentOverrunGrace = segmentOverrunGrace ?? SegmentOverrunGrace;
    }

    public int ChannelId { get; private set; }

    public string Stream { get; private set; } = "main";

    public string? RtspUrl { get; private set; }

    public bool IsRecording => _loop is { IsCompleted: false };

    /// <summary>
    /// 設定的分段上限（秒）。實際每段的 <c>-t</c> 由 <see cref="RecordingSegmentPolicy.PlanSeconds"/>
    /// 依起點決定：逼近整點的那一段會縮短，其餘等於這個值。
    /// </summary>
    public int SegmentSeconds { get; private set; } = DefaultSegmentSeconds;

    /// <summary>區段完成時觸發（已改名為正式檔且索引已回寫）。</summary>
    public event EventHandler<SegmentRecord>? SegmentCompleted;

    /// <summary>
    /// 連續失敗達 <see cref="FailureReportThreshold"/> 次時觸發一次。
    ///
    /// 存在的理由是「離線的攝影機看起來跟正常的一模一樣」：ffmpeg 連不上時
    /// <see cref="IsRecording"/> 仍然是 true（背景迴圈在跑，只是每段都失敗），
    /// 稽核裡也已經寫過 recording.start。使用者從稽核看是「有在錄」，
    /// 磁碟上卻沒有檔案，沒有任何地方會說話。這種失效在無人值守的現場
    /// 可以持續幾天沒人發現，所以它必須自己開口。
    /// </summary>
    public event EventHandler<RecordingStallInfo>? RecordingStalled;

    /// <summary>
    /// 停滯解除了：曾經停滯、如今又成功錄回檔，<b>或這個錄影機已經不再存在</b>
    /// （停止錄影、被替換、關閉）。參數為頻道 ID。
    /// </summary>
    /// <remarks>
    /// 沒有這條訊號，UI 上的「錄影異常」只能靠逾時猜測要不要清掉。但不能用逾時判斷：
    /// 顯示串流（<c>ChannelSession.Client</c>）與錄影串流（<c>SegmentRecorder</c>）是兩條
    /// 獨立連線，停滯時顯示畫面照常有幀、<see cref="IsRecording"/> 也仍是 true，
    /// 任何「畫面有在動就算好了」的判斷都會立刻把警示清掉——正好在最該警示的時候。
    /// 唯一可信的恢復證據是這裡真的寫出了一段。
    /// <para>
    /// 另一半同樣重要：錄影機被收掉之後再也不會成功錄出任何東西，所以「它不存在了」也是
    /// 一個解除訊號。少了這一半，紅線會活得比它描述的那個故障還久，而畫面看起來一切正常。
    /// </para>
    /// </remarks>
    public event EventHandler<int>? RecordingResumed;

    /// <summary>連續失敗幾次後發出一次停滯通知。</summary>
    public const int FailureReportThreshold = 3;

    /// <summary>退避上限：離線的攝影機不可能靠更频繁重試就连上线。</summary>
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(5);

    /// <summary>首次失敗後的退避基準。</summary>
    public static readonly TimeSpan BaseRetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 連續失敗的退避時間，指數成長到 <see cref="MaxRetryDelay"/> 為止。
    ///
    /// 固定 5 秒重試看起來很勤勞，實際後果是每次失敗都往 segments 表寫一筆
    /// corrupt：一台拔掉網路線的攝影機一天 17,280 筆，16 台就是 27 萬筆，
    /// 而 segments 是回放時間軸與用量統計都會掃的表。指數退避把它降到
    /// 每天每頻道 288 筆以內，重連的反應時間最多只犧牲到 5 分鐘。
    /// </summary>
    public static TimeSpan RetryDelayFor(int consecutiveFailures)
        => FfmpegBackoff.DelayFor(consecutiveFailures, BaseRetryDelay, MaxRetryDelay);

    private int _consecutiveFailures;
    private bool _stallReported;

    /// <summary>開始錄影（背景分段迴圈）。</summary>
    public Task StartAsync(
        int channelId,
        string rtspUrl,
        string recordingsRoot,
        string stream = "main",
        int? segmentSeconds = null)
    {
        ChannelId = channelId;
        RtspUrl = rtspUrl;
        Stream = stream;
        SegmentSeconds = segmentSeconds ?? DefaultSegmentSeconds;

        // 資料夾名稱在開錄時決定一次並固定：頻道名稱之後若被改動，這次錄影的所有區段仍留在同一目錄，
        // 不會同一段錄影被拆到兩個資料夾。
        _folderName = _folderNameFor?.Invoke(channelId);

        _loop = Task.Run(() => RecordLoopAsync(recordingsRoot, _cts.Token), _cts.Token);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 停止錄影：請 ffmpeg 正常收尾（送出 <c>q</c>）並等它把當前區段寫完、改成正式檔。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 這裡以前是「取消 → 立刻 <c>Kill()</c>」。被硬砍的 ffmpeg 留下
    /// <c>seg-HHmmssfff.mp4.tmp</c>，而索引寫的是正式檔名，於是索引對帳把它判成 missing：
    /// 每次關閉程式都吃掉最後一段錄影，畫面完全看不出來（.tmp 就靜靜躺在資料夾裡）。
    /// </para>
    /// <para>
    /// 收尾仍然有上限（<see cref="_gracefulStopTimeout"/>）：關機不能無限等一台卡住的攝影機，
    /// 等不到才硬砍。改成寫 <c>q</c> 之後，正常情況這一段會被完整收檔並寫進索引。
    /// </para>
    /// </remarks>
    public async Task StopAsync()
    {
        if (_disposed)
        {
            return;
        }

        _cts.Cancel();

        if (_loop is not null)
        {
            try
            {
                // 多給一點餘裕：區段收尾＝ffmpeg 寫檔 ＋ SHA-256 ＋ 索引回寫。
                await _loop.WaitAsync(_gracefulStopTimeout + TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException)
            {
                LastFailure = "錄影收尾逾時，已強制結束 ffmpeg。";
                KillProcess();
                try
                {
                    await _loop;
                }
                catch (OperationCanceledException)
                {
                    // 預期
                }
                catch (Exception)
                {
                    // 收尾已經失敗，不該讓關閉流程再爆一次
                }
            }
            catch (OperationCanceledException)
            {
                // 預期
            }

            _loop = null;
        }
    }

    /// <summary>
    /// 要求目前在錄的這一段立刻收尾，並等它成為可回放的正式檔。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 收檔＝對 ffmpeg 送出 <c>q</c>：它會把當前 fragment 寫完、關閉檔案再以退出碼 0 結束，
    /// 也就是與「<c>-t</c> 到期」完全相同的收尾路徑。背景迴圈接著就開下一段，
    /// 錄影沒有停止，只是提前換段。
    /// </para>
    /// <para>
    /// 不切剛起的段（<see cref="MinCutAge"/>）：那會在索引留下一段長度趨近 0 的錄影，
    /// 而下一次按回放本來也沒有新內容。
    /// </para>
    /// <para>
    /// 同一台 30 秒內只切一次（<see cref="CutCooldown"/>）：收檔是一次換段，
    /// 每個來回會掉一小段畫面，連按回放不該讓錄影一直在重連。
    /// </para>
    /// <para>
    /// 逾時一定要回 false 而不是無限等：呼叫端是回放視窗的載入流程，
    /// 一台卡住的攝影機不能讓回放開不起來。
    /// </para>
    /// </remarks>
    public async Task<bool> CutAsync(TimeSpan timeout)
    {
        if (_disposed || !IsRecording)
        {
            return false;
        }

        if (_activeSegmentStartUtc is not { } started || _clock() - started < MinCutAge)
        {
            return false;
        }

        if (_lastCutUtc is { } lastCut && _clock() - lastCut < CutCooldown)
        {
            return false;
        }

        var waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_cutGate)
        {
            _cutWaiters.Add(waiter);
        }

        try
        {
            // 介於兩段之間（ffmpeg 已結束、下一台還沒起來）時沒有任何東西可切：
            // 那一段的收尾已經在跑，等它反而會多等一個逾時。
            if (!TryRequestQuitForCut())
            {
                return false;
            }

            // 冷卻從「真的送出收尾請求」起算：介於兩段之間或送不出去時，
            // 不該害下一次回放被冷卻擋掉。
            _lastCutUtc = _clock();
            return await waiter.Task.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            // 2026-11-17/18 現場的 %TEMP%\helivms-playback.log 仍出現
            // 「回放前收檔失敗（監看牆）：TaskCanceledException」。源碼裡既沒有人對這個 waiter
            // 呼叫 TrySetCanceled，也沒有人把取消權杖傳進 WaitAsync，但取消仍會從底層等待或
            // 行程收尾冒出來。收檔是 best-effort：對呼叫端就是「這次沒切成」，不能讓取消冒成
            // 回放的失敗日誌——那會讓操作員以為回放壞了，實際上回放照常開啟，只是少最新的段。
            return false;
        }
        finally
        {
            lock (_cutGate)
            {
                _cutWaiters.Remove(waiter);
            }
        }
    }

    /// <summary>對目前這一段的 ffmpeg 送出收尾請求；沒有行程可送時回 false。</summary>
    private bool TryRequestQuitForCut()
    {
        var proc = _testProcess;
        if (proc is null)
        {
            return false;
        }

        try
        {
            if (proc.HasExited)
            {
                return false;
            }

            proc.RequestQuit();
            return true;
        }
        catch (InvalidOperationException)
        {
            // 行程物件剛被釋放（ObjectDisposedException 是它的子類）：這一段正在自己收尾。
            return false;
        }
    }

    /// <summary>這一段有結果了：放行正在等它收尾的回放視窗。</summary>
    private void CompleteCutWaiters(bool completed)
    {
        TaskCompletionSource<bool>[] waiters;
        lock (_cutGate)
        {
            waiters = [.. _cutWaiters];
            _cutWaiters.Clear();
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetResult(completed);
        }
    }

    private async Task RecordLoopAsync(string recordingsRoot, CancellationToken token)
    {
        try
        {
            await RecordLoopCoreAsync(recordingsRoot, token);
        }
        finally
        {
            // 迴圈結束（停止錄影、例外）時不能讓等收檔的人等到逾時。
            CompleteCutWaiters(completed: false);

            // 停滯警示必須跟著這個錄影機一起結束，**無論它是怎麼結束的**。
            // RecordingResumed 原本只在「整段成功錄完」時才發，所以被收掉的錄影機（停止錄影、
            // 換串流／品質協調把錄影機替換掉、關閉程式）永遠不會再發任何訊號——牆上那一格就
            // 一直留著紅線，即使錄影早就沒在跑了，畫面本身也完全正常（現場回報的
            // 「畫面正常顯示但下方的線是紅色的」）。清除訊號放在這裡而不是逐一補在每個
            // 收檔點，是因為「錄影機不再存在」本身就已經是解除停滯的充分理由。
            if (_stallReported)
            {
                _stallReported = false;
                RecordingResumed?.Invoke(this, ChannelId);
            }
        }
    }

    private async Task RecordLoopCoreAsync(string recordingsRoot, CancellationToken token)
    {
        string? audioEncoderArgs = null;
        while (!token.IsCancellationRequested)
        {
            SegmentOutcome outcome;
            try
            {
                audioEncoderArgs ??= _audioEncoderArgsFor(RtspUrl!);

                // 每個區段都重新挑碟（多磁碟溢出）：主要碟滿了自然換下一顆；沒有選擇器時
                // 沿用啟動時給的單一根目錄。選擇器回空字串視為「挑不到」，同樣退回原根目錄。
                var root = _rootSelector?.Invoke();
                if (string.IsNullOrWhiteSpace(root))
                {
                    root = recordingsRoot;
                }

                outcome = await RecordOneSegmentAsync(root, audioEncoderArgs, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                // 連目錄都開不出來、索引寫不進去這種層級的失敗：不會有區段記錄可標記。
                LastFailure = ex.ToString();
                outcome = SegmentOutcome.Failed;
            }

            if (outcome == SegmentOutcome.Completed)
            {
                // 重連成功後歸零，否則一次早年的斷線會讓之後每次失敗都重新「通知」一次。
                _consecutiveFailures = 0;
                if (_stallReported)
                {
                    _stallReported = false;
                    RecordingResumed?.Invoke(this, ChannelId);
                }

                // 這一段已經成為 final：按回放而要求收檔的視窗可以載入時間軸了。
                CompleteCutWaiters(completed: true);
                continue;
            }

            // 這一段沒錄成（或還在等回放端放開檔案），等它的人都不會立刻看到新檔案
            // ——但不能讓他們等到逾時。
            CompleteCutWaiters(completed: false);

            // 延後收尾不是「錄影失敗」：畫面與檔案都在，只是改名被回放端鎖住。
            // 把它算成失敗會讓連續觀看現場的機器每隔幾段就發一次「錄影停滯」，
            // 而操作員看到的 REC 其實一直正常——誤導的訊號比沒有訊號更貴。
            if (outcome == SegmentOutcome.Failed)
            {
                _consecutiveFailures++;
                if (!_stallReported && _consecutiveFailures >= FailureReportThreshold)
                {
                    _stallReported = true;
                    RecordingStalled?.Invoke(this, new RecordingStallInfo(
                        ChannelId,
                        _consecutiveFailures,
                        LastFailure ?? string.Empty,
                        LastFfError));
                }
            }

            try
            {
                await Task.Delay(_retryDelay(_consecutiveFailures), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>本段是否真的錄成正式檔。</summary>
    private async Task<SegmentOutcome> RecordOneSegmentAsync(string recordingsRoot, string audioEncoderArgs, CancellationToken token)
    {
        var startUtc = _clock();
        _activeSegmentStartUtc = startUtc;
        // 以頻道名稱命名資料夾（使用者看得懂）；名稱從缺或未提供時退回舊制 ch{id}。
        var folder = string.IsNullOrWhiteSpace(_folderName)
            ? RecordingFolderNaming.LegacyName(ChannelId)
            : _folderName!;
        var dir = Path.Combine(recordingsRoot, folder, startUtc.ToString("yyyyMMdd"), startUtc.ToString("HH"));
        Directory.CreateDirectory(dir);

        // 檔名帶毫秒：秒級（`HHmmss`）在「攝影機 RTSP 串流突然 EOF、ffmpeg 迅速以 0 結束」
        // 這種情況下會出包——同一秒內就開始下一段，`File.Move` 撞到同名檔會擲 IOException，
        // 被 catch 當成損壞段刪掉，該段錄影直接消失，log 只有一筆 corrupt。逐段錄影是循序阻塞的，
        // 毫秒級足以保證唯一（跨串流／跨頻道另有資料夾與單一錄影器規則擋住）。
        var finalPath = Path.Combine(dir, $"seg-{startUtc:HHmmssfff}.mp4");
        var tmpPath = finalPath + ".tmp";

        _activeSegmentId = _repo.BeginSegment(ChannelId, Stream, finalPath, startUtc);

        // 每段的長度不是固定值：逼近整點的那一段會縮短到下一個整點，這樣每一段的內容都
        // 留在它自己的小時資料夾裡，每小時合併才能產出 01:00–02:00 這種整點區間。
        var segmentSeconds = RecordingSegmentPolicy.PlanSeconds(SegmentSeconds, startUtc);

        // 段的真正起點＝第一張影格到達的時刻（見 SegmentProgress）。ffmpeg 啟動到第一格
        // 之間是 RTSP 工作階段建立與解碼器探測，健康相機 0.6–0.9 秒、慢相機 2–14 秒；
        // 用啟動時刻當起點，時間軸、事件跳轉與多路同步就一起早這麼多。
        var anchorUtc = startUtc;

        try
        {
            var run = await RunSegmentAsync(tmpPath, audioEncoderArgs, segmentSeconds, startUtc, token);
            if (run.FirstFrameUtc is { } firstFrameUtc && firstFrameUtc > startUtc)
            {
                anchorUtc = firstFrameUtc;
            }

            if (run.Ok)
            {
                // 結束時間取真實收尾時刻，而不是 `start + 設定分段秒數`：攝影機 RTSP 突然中斷時，
                // ffmpeg 會提早以退出碼 0 結束，檔案只有幾秒，卻被記成完整一段——時間軸與 HLS
                // 都宣稱有整整 60 秒影片，播放器一到檔案真正結尾就卡住。
                //
                // 條件刻意不再加「且未被取消」：取消時是「請 ffmpeg 收尾」，不是「這段不要了」。
                // 被取消就丟掉的話，關程式前錄的那一段會永遠離開索引（正是要修的症狀）。
                //
                // 先改名再看時間：改名是這段錄影「已經成為正式檔」的分界點。放在取時間之前，
                // 是為了讓「改名成功、後面任何一步失敗」都落在同一條補救路徑上（見 catch）。
                //
                // 但是改名會失敗：回放端（QCC 遠端回放）用 ffmpeg 讀同一個 .tmp 時，
                // Windows 以 sharing violation 擋住 File.Move（實測 ffmpeg 開檔不帶
                // FILE_SHARE_DELETE，error 32）。一次就放棄的代價是整段錄影被刪掉——
                // catch 會走 TryCompleteMovedSegment（.tmp 還在 → false）→ TryDeleteTmp
                // + MarkCorrupt，而畫面上只是「有人剛好在看這一段」。播放器讀到檔案
                // 不再成長就會退開，所以先重試幾秒；還鎖著就留給背景完成，絕不在此刪檔。
                if (!await TryMoveTemporaryAsync(tmpPath, finalPath, token))
                {
                    LastFailure = "收尾時暫存檔仍被回放端開著，已保留暫存段並在背景完成。";
                    var deferredStopUtc = _clock();
                    _ = FinalizeWhenReleasedAsync(
                        _activeSegmentId, anchorUtc, deferredStopUtc, tmpPath, finalPath);
                    return SegmentOutcome.FinalizeDeferred;
                }

                // 收尾時刻要在探測與雜湊之前取：ffprobe 與 SHA-256 都要讀檔，算進牆鐘長度就白多一段。
                // （重試改名的那幾秒只會落在「探測失敗」的牆鐘後備裡；段長以檔案自身長度為準。）
                var stoppedUtc = _clock();
                FinalizeSegment(_activeSegmentId, anchorUtc, stoppedUtc, finalPath);
                return SegmentOutcome.Completed;
            }

            // ffmpeg 收工但沒有可用輸出（連不上、無資料流、容器不合）：不能算成功，
            // 否則上層會以為這台攝影機一切正常。
            TryDeleteTmp(tmpPath);
            _repo.MarkCorrupt(_activeSegmentId, SummarizeFailure(LastFailure, LastFfError, _lastExitCode));
            return SegmentOutcome.Failed;
        }
        catch (Exception ex)
        {
            LastFailure = ex.ToString();

            // 改名成功、但後面（取時間、算雜湊、寫索引）失敗：磁碟上是一段完整的錄影，
            // 不是壞檔。以前這裡一律 TryDeleteTmp + MarkCorrupt，而 .tmp 早就被搬走了，
            // 結果是「檔案好好地在資料夾裡、索引記成 corrupt」，回放只讀 final 所以看不到，
            // 磁碟匯入又會把它當成「已索引」跳過——那段影片就永遠消失了。
            if (TryCompleteMovedSegment(_repo, _activeSegmentId, finalPath, tmpPath, anchorUtc, _probeDuration))
            {
                return SegmentOutcome.Completed;
            }

            TryDeleteTmp(tmpPath);
            // 這條路的失敗者是例外本身（磁碟滿、檔案被鎖……），訊息比 stderr 準。
            // 帳密遮蔽與截斷由 MarkCorrupt 統一處理（必須先遮再截，見 NormalizeFailureReason）。
            _repo.MarkCorrupt(_activeSegmentId, ex.Message);
            return SegmentOutcome.Failed;
        }
        finally
        {
            _activeSegmentId = -1;
            _activeSegmentStartUtc = null;
        }
    }

    /// <summary>
    /// 把已經改名完成的段寫進索引並回報：段長取自檔案本身，牆鐘只是後備。
    /// </summary>
    /// <remarks>
    /// 正常收尾與「改名被回放端鎖住、稍後在背景完成」共用這一份——兩邊各寫一次
    /// 段長換算遲早會漂移，而段長正是時間軸、跳轉與多路同步的共同口徑。
    /// </remarks>
    private void FinalizeSegment(long segmentId, DateTime startUtc, DateTime stoppedUtc, string finalPath)
    {
        // 段長改用檔案自己的長度（見 RecordedSegmentLength）。牆鐘時間只是後備：
        // 它量的是「這台機器被排程了多久」，Windows 睡眠或校時一次就會膨脹幾千秒，
        // 時間軸因此長出幾個小時的假區塊，而同步與跳轉都會落在沒有影像的時刻。
        var probedSeconds = _probeDuration(finalPath);
        var wallSeconds = Math.Max(0, (stoppedUtc - startUtc).TotalSeconds);
        var durationSec = RecordedSegmentLength.Resolve(probedSeconds, wallSeconds);

        // 索引的結束時刻必須與段長同一個口徑：時間軸用 EndOf（起點＋長度）換算，
        // 兩個數字各自獨立就會出現「色帶到 45 秒、點下去回報沒有錄影」。
        var endUtc = durationSec > 0 ? startUtc.AddSeconds(durationSec) : stoppedUtc;
        var size = new FileInfo(finalPath).Length;
        var sha256 = ComputeSha256(finalPath);
        _repo.CompleteSegment(segmentId, endUtc, size, durationSec, sha256);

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
                Sha256 = sha256,
            });
    }

    /// <summary>改名重試的總長度：夠等到播放器的讀取緩衝用完，又不會讓錄影迴圈停太久。</summary>
    private static readonly TimeSpan MoveRetryDelay = TimeSpan.FromMilliseconds(200);

    private const int MoveRetryAttempts = 5;

    /// <summary>
    /// 把暫存段改名成正式檔，遇到「檔案被回放端開著」時短暫重試；仍然鎖著就回 false。
    /// </summary>
    private static async Task<bool> TryMoveTemporaryAsync(
        string tmpPath, string finalPath, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(tmpPath, finalPath);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 檔案已經不在（別的流程收走了）或是最後一次：交回呼叫端決定怎麼保留。
                if (attempt + 1 >= MoveRetryAttempts || !File.Exists(tmpPath))
                {
                    return false;
                }
            }

            try
            {
                await Task.Delay(MoveRetryDelay, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    /// <summary>背景收尾的重試間隔與上限；超過就交給 <c>TemporarySegmentRecovery</c>。</summary>
    private static readonly TimeSpan DeferredRetryDelay = TimeSpan.FromSeconds(1);

    private const int DeferredRetryAttempts = 180;

    /// <summary>
    /// 錄好的暫存段在回放端放開之後改名、探測、寫索引。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 為什麼不就地刪掉重錄：這一段是完整錄影，刪掉就是為了「播放器剛好開著」而丟掉
    /// 真實畫面（現場的每一段都對應事件調查）。為什麼不在錄影迴圈裡等：一台機器
    /// 可能同時被多個操作員回放，暫存檔被鎖住的時間無法預期，而錄影不能因此停下來。
    /// </para>
    /// <para>
    /// 三分鐘後仍搬不動就放棄這一輪：<c>TemporarySegmentRecovery</c>（保留清理迴圈）
    /// 會在檔案閒置 30 秒後接手，索引列留在 <c>tmp</c> 狀態，QCC 也還播得到它。
    /// </para>
    /// </remarks>
    private async Task FinalizeWhenReleasedAsync(
        long segmentId, DateTime startUtc, DateTime stoppedUtc, string tmpPath, string finalPath)
    {
        for (var attempt = 0; attempt < DeferredRetryAttempts; attempt++)
        {
            try
            {
                await Task.Delay(DeferredRetryDelay, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            // 回收流程或磁碟匯入已經把它收成 final：不要再寫一次。
            if (File.Exists(finalPath) || !File.Exists(tmpPath))
            {
                return;
            }

            try
            {
                File.Move(tmpPath, finalPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            try
            {
                FinalizeSegment(segmentId, startUtc, stoppedUtc, finalPath);
            }
            catch (Exception ex)
            {
                // 磁碟滿、索引寫不進去：檔案已經在正式路徑上，留給 TemporarySegmentRecovery
                // （它認得「正式檔在、索引還是 tmp」這個形狀）。
                LastFailure = ex.ToString();
            }

            return;
        }
    }

    /// <summary>
    /// 一次錄影的結果：是否正常收尾，以及第一張影格到達的時刻（沒觀察到時為 <c>null</c>）。
    /// </summary>
    private readonly record struct SegmentRunResult(bool Ok, DateTime? FirstFrameUtc);

    /// <summary>一段錄影的收尾結果。</summary>
    private enum SegmentOutcome
    {
        /// <summary>正式檔已在，索引已寫入。</summary>
        Completed,

        /// <summary>這段沒有可用的錄影。</summary>
        Failed,

        /// <summary>錄好了，但改名被回放端鎖住，已排入背景完成。</summary>
        FinalizeDeferred,
    }

    /// <summary>
    /// 把一次錄影失敗的證據（例外描述、ffmpeg stderr、退出碼）濃縮成一行，
    /// 供索引 <c>failure_reason</c> 使用。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 優先序是「人寫的診斷 > 機器的診斷」：<see cref="LastFailure"/> 是收尾逾時這種
    /// 自己給的結論，或例外的 <c>ToString()</c>（第一行就是型別＋訊息，堆疊是雜訊）；
    /// stderr 的<b>最後一個非空行</b>才是 ffmpeg 的致命錯誤（開頭是 banner 與輸入網址回顯，
    /// 資訊量最低）；都沒有才用退出碼與「沒有產出」兜底。
    /// </para>
    /// <para>
    /// 這裡不做遮蔽與截斷——那是 <c>SegmentRepository.NormalizeFailureReason</c> 的事，
    /// 兩處做同一件事遲早有一處先遮後截的順序會錯。
    /// </para>
    /// </remarks>
    internal static string? SummarizeFailure(string? failure, string? stderr, int? exitCode)
    {
        var failureLine = FirstMeaningfulLine(failure);
        if (failureLine is not null)
        {
            return failureLine;
        }

        var stderrLine = LastMeaningfulLine(stderr);
        if (stderrLine is not null)
        {
            return stderrLine;
        }

        return exitCode is int code && code != 0
            ? $"ffmpeg 以結束碼 {code} 結束，沒有產出"
            : "ffmpeg 正常結束但沒有產出（連不上攝影機或沒有影像流）";
    }

    /// <summary>取多行文字的第一個非空行（例外的型別＋訊息，不要堆疊）。</summary>
    private static string? FirstMeaningfulLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return null;
    }

    /// <summary>取多行文字的最後一個非空行（ffmpeg 的致命錯誤印在 stderr 尾端）。</summary>
    private static string? LastMeaningfulLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lines = text.Split('\n');
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return null;
    }

    /// <summary>
    /// 改名成功、後續步驟失敗時，用磁碟上的事實（大小、最後寫入時間、SHA-256）補完這一段。
    /// </summary>
    /// <param name="repo">區段索引。</param>
    /// <param name="segmentId">要收尾的列。</param>
    /// <param name="finalPath">正式檔路徑。</param>
    /// <param name="tmpPath">暫存檔路徑（用來確認改名真的發生過）。</param>
    /// <param name="startUtc">段開始時間；檔案時間比它舊（時鐘被調整）時退回它，長度記 0 而不是負值。</param>
    /// <param name="probeDuration">讀檔長的委派（<c>null</c> 時只用檔案最後寫入時間）；預設走真實的 ffprobe。</param>
    /// <returns>是否已把這段收尾成 final。</returns>
    /// <remarks>
    /// 「暫存檔還在」就一律不動：那只代表 <see cref="File.Move(string, string)"/> 根本沒成功（最常見的原因是
    /// 目的地撞名），而 <paramref name="finalPath"/> 上那個檔案是<b>別人</b>的段。把別人的錄影
    /// 記到這個頻道名下就是證據錯置，比看不到更糟。
    /// 抽成 static 是為了能直接測：這個路徑只在「收尾途中出錯」時才會走到，用真實行程模擬不出來。
    /// </remarks>
    internal static bool TryCompleteMovedSegment(
        SegmentRepository repo,
        long segmentId,
        string finalPath,
        string tmpPath,
        DateTime startUtc,
        Func<string, double?>? probeDuration = null)
    {
        if (segmentId <= 0 || File.Exists(tmpPath) || !File.Exists(finalPath))
        {
            return false;
        }

        try
        {
            var size = new FileInfo(finalPath).Length;
            if (size <= 0)
            {
                return false;
            }

            var stoppedUtc = File.GetLastWriteTimeUtc(finalPath);
            if (stoppedUtc < startUtc)
            {
                stoppedUtc = startUtc;
            }

            // 這裡與正常收尾用同一份口徑：檔案長度優先，最後寫入時間只是後備。
            // 少見但真的會發生（改名成功後索引寫入失敗）的這條路徑若繼續用牆鐘時間，
            // 修正就只覆蓋正常路徑，出錯的那一段仍然是幾千秒的假長度。
            var durationSec = RecordedSegmentLength.Resolve(
                (probeDuration ?? (static path => MediaDurationProbe.ProbeSeconds(path)))(finalPath),
                Math.Max(0, (stoppedUtc - startUtc).TotalSeconds));
            var endUtc = durationSec > 0 ? startUtc.AddSeconds(durationSec) : stoppedUtc;
            var sha256 = ComputeSha256(finalPath);
            repo.CompleteSegment(segmentId, endUtc, size, durationSec, sha256);
            return true;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // 檔案仍被佔用或索引寫不進去：留給啟動／每小時的暫存救援（TemporarySegmentRecovery），
            // 它會看到「正式檔已存在」而把這段補完。
            return false;
        }
    }

    /// <summary>
    /// 硬砍掉的 ffmpeg 留下的 <c>.tmp</c> 還剩下多少可播內容——有就值得收成正式檔。
    /// </summary>
    /// <param name="tmpPath">被硬砍之後留在磁碟上的暫存檔。</param>
    /// <param name="probeDuration">讀檔長的委派（<c>null</c> 時走真實 ffprobe）。</param>
    /// <returns>這段暫存檔能當成一段可回放的錄影時為 <c>true</c>。</returns>
    /// <remarks>
    /// <para>
    /// 之所以可以救：串流停頓時 ffmpeg 卡在讀 RTSP socket 上，收尾請求（<c>q</c>）根本
    /// 讀不到，<see cref="SegmentOverrunGrace"/> 加收尾逾時之後只能硬砍。而 fMP4
    /// （<c>frag_keyframe+empty_moov</c>）每寫完一個 fragment 就是一個完整可讀單位，
    /// 被砍掉的只有最後那個沒寫完的 fragment——前面的畫面完全正常。
    /// </para>
    /// <para>
    /// 判準刻意是「ffprobe 說得出長度」而不是「檔案大小大於 0」。連不上攝影機的那種失敗
    /// 也會留下一個非零檔案（實測 28 bytes 的 <c>ftyp</c>＋空 <c>moov</c>），照大小收下去
    /// 會在時間軸上留一段點不開的錄影，比看不到更難解釋。長度上限沿用
    /// <see cref="RecordedSegmentLength.MaxPlausibleSeconds"/>；探測失敗（ffprobe 不在、
    /// 檔案被鎖、剛好讀到半個 fragment）一律當成救不回來，維持原本「丟棄＋記 corrupt」。
    /// </para>
    /// </remarks>
    internal static bool CanAdoptKilledSegment(string tmpPath, Func<string, double?>? probeDuration = null)
    {
        if (!File.Exists(tmpPath))
        {
            return false;
        }

        try
        {
            if (new FileInfo(tmpPath).Length <= 0)
            {
                return false;
            }

            var seconds = (probeDuration ?? (static path => MediaDurationProbe.ProbeSeconds(path)))(tmpPath);
            return seconds is { } value
                && double.IsFinite(value)
                && value >= MinimumAdoptableSeconds
                && value <= RecordedSegmentLength.MaxPlausibleSeconds;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 硬砍後可收成正式檔的最短內容。<see cref="MinCutAge"/> 是「不值得為回放截斷」，
    /// 這裡是「不值得留在索引裡」：一秒以下幾乎只有容器標頭，時間軸上點不到、也沒有畫面可看。
    /// </summary>
    private const double MinimumAdoptableSeconds = 1;

    /// <summary>
    /// 錄影前音訊探測的逾時上限。
    ///
    /// <para>
    /// 刻意比 <see cref="StreamProbe.DefaultTimeout"/>（10 秒）寬、又比即時監看的
    /// <c>RtspClient.ProbeTimeout</c>（60 秒）窄：攝影機的 RTSP DESCRIBE 不保證在 10 秒內
    /// 回來——實測 VIVOTEK IP9167-HP（1080p，公網）同一支攝影機量到 19.1／29.3／46.7／24.2 秒。
    /// 用 10 秒時每一次錄影都在開錄前擲出逾時，整段錄影永遠開不起來（現場症狀：即時監看正常、
    /// 錄影完全沒有檔案，只有 `recording.stalled` 寫著「ffprobe 探測逾時（10 秒）」）。
    /// </para>
    /// </summary>
    public static readonly TimeSpan AudioProbeTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// 探測失敗（逾時、連不上、ffprobe 不在）時的音訊參數：一律轉 AAC。
    ///
    /// <para>
    /// 失敗時不能讓整段錄影開不起來，也不能猜「沒有音軌」——猜錯等於這台攝影機從此沒有聲音。
    /// 轉成 AAC 對任何音訊編碼都成立（G.711／G.726／AAC 都吃得下），而 <c>-map 0:a:0?</c> 是
    /// optional，真的沒有音軌時不會產生第二條串流、也不會失敗。代價只是失敗那一次的 CPU，
    /// 換到的是「錄影一定開得起來」。
    /// </para>
    /// </summary>
    public const string FallbackAudioEncoderArgs = "-c:a aac -b:a 128k -ac 1 -ar 44100";

    /// <summary>
    /// 音訊參數決策：探測一次，依結果決定 copy／AAC 轉碼／不錄音；探測失敗一律退回
    /// <see cref="FallbackAudioEncoderArgs"/>（fail-open）。
    ///
    /// <para>
    /// 探測只是「音訊能不能直接 copy」的最佳化，不是錄影的前提。把它做成純函式
    /// （探測以委派注入）是為了讓「探測擲出逾時 → 仍然錄得下去」這件事可以在不連攝影機、
    /// 不跑 ffprobe 的情況下被測試釘住。
    /// </para>
    /// </summary>
    /// <param name="rtspUrl">要探測的串流位址。</param>
    /// <param name="probe">探測實作；null 表示走真實 ffprobe（逾時 <see cref="AudioProbeTimeout"/>）。</param>
    public static string AudioEncoderArgsFor(string rtspUrl, Func<string, StreamProbeInfo>? probe = null)
    {
        try
        {
            var info = (probe ?? (static url => StreamProbe.Probe(url, timeout: AudioProbeTimeout)))(rtspUrl);
            return info.AudioCodec switch
            {
                null => string.Empty,
                "aac" => "-c:a copy",
                _ => FallbackAudioEncoderArgs,
            };
        }
        catch (Exception)
        {
            // 任何探測失敗都只影響「音訊要不要轉碼」，不能影響錄影本身；見上方摘要。
            return FallbackAudioEncoderArgs;
        }
    }

    /// <summary>執行一段錄影，回傳是否正常收尾與第一張影格到達的時刻。</summary>
    /// <param name="tmpPath">暫存檔路徑。</param>
    /// <param name="audioEncoderArgs">音訊參數（空字串＝不錄音）。</param>
    /// <param name="segmentSeconds">這一段的長度；已由 <see cref="RecordingSegmentPolicy.PlanSeconds"/> 整點對齊。</param>
    /// <param name="startUtc">ffmpeg 的啟動時刻；第一張影格的錨定不得早於它。</param>
    /// <param name="token">停止訊號（收到時請 ffmpeg 收尾，不硬砍）。</param>
    private async Task<SegmentRunResult> RunSegmentAsync(
        string tmpPath, string audioEncoderArgs, int segmentSeconds, DateTime startUtc, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = FfmpegLocator.Ffmpeg,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            // 收尾要靠 stdin 的 'q'：取消時不是砍掉行程，而是請它把這段寫完。
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");

        // 段的真正起點只能靠進度輸出觀察（見 SegmentProgress）：`frame=` 是封包交給
        // muxer 的計數，比輪詢檔案大小早一整個 GOP。stdout 必須被讀掉——管線沒有人讀，
        // 緩衝滿了之後 ffmpeg 會卡在寫入，與 stderr 是同一個病灶。
        // `-nostats` 讓 stderr 維持乾淨：它同時是失敗原因的來源（SummarizeFailure）。
        psi.ArgumentList.Add("-progress");
        psi.ArgumentList.Add("pipe:1");
        psi.ArgumentList.Add("-nostats");

        psi.ArgumentList.Add("-rtsp_transport");
        psi.ArgumentList.Add("tcp");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(RtspUrl!);
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add("0:v:0");

        if (audioEncoderArgs.Length > 0)
        {
            psi.ArgumentList.Add("-map");
            psi.ArgumentList.Add("0:a:0?");
        }

        psi.ArgumentList.Add("-c:v");
        psi.ArgumentList.Add("copy");
        if (audioEncoderArgs.Length > 0)
        {
            foreach (var arg in audioEncoderArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                psi.ArgumentList.Add(arg);
            }
        }

        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("mp4");
        psi.ArgumentList.Add("-movflags");
        psi.ArgumentList.Add("frag_keyframe+empty_moov+default_base_moof+faststart");
        psi.ArgumentList.Add("-t");
        psi.ArgumentList.Add(segmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add(tmpPath);

        var proc = _processFactory.Start(psi);
        _process = proc as Process;
        _testProcess = proc;
        LastUtfError.Clear();
        _lastExitCode = null;

        // 登錄到全域行程表：錄影 ffmpeg 是每頻道一個的常駐子行程，健康視窗要能一眼看到總量。
        // 處置即代表此行程結束；非零退出另計為失敗。
        using var job = _registry.Register(FfmpegJobKind.Record, $"ch{ChannelId:000}/{Stream}");

        // ffmpeg 的 stderr 必須「邊跑邊讀」：管線緩衝區滿了會讓 ffmpeg 卡在寫入而不結束，
        // WaitForExitAsync 就永遠等不到——畫面看起來有在錄，磁碟卻一個檔都沒有，log 也乾淨。
        // 因此在等待結束之前就先啟動讀取，結束後再取結果。（-loglevel error 讓輸出通常很小，
        // 但一台反覆連不上的攝影機足以把緩衝區塞滿。）
        var stderrTask = proc.StandardError.ReadToEndAsync(CancellationToken.None);

        // 第一張影格的觀察工作與 stderr 一樣必須「邊跑邊讀」：`-progress` 每 0.5 秒寫一個
        // 區塊，沒有人讀就會把 stdout 管線塞滿，ffmpeg 接著卡在寫入而不結束。
        using var progressCts = new CancellationTokenSource();
        var firstFrameTask = ReadFirstFrameAsync(proc.StandardOutput, _activeSegmentId, startUtc, progressCts.Token);

        try
        {
            var exitTask = proc.WaitForExitAsync(CancellationToken.None);
            var killed = false;
            var overran = false;

            // 牆鐘上限：`-t` 只數輸出時長，串流停滯時它永遠不會到（見 SegmentOverrunGrace）。
            // 到點後走與「要求收檔」完全相同的優雅路徑——送 'q' 讓 ffmpeg 寫完 moov 再退出，
            // 這一段照樣是 final，只是短一點。沒有這道閘，一次 RTSP 停滯就會讓錄影永久停擺。
            var deadline = TimeSpan.FromSeconds(segmentSeconds) + _segmentOverrunGrace;
            using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadlineCts.CancelAfter(deadline);

            try
            {
                await exitTask.WaitAsync(deadlineCts.Token);
            }
            catch (OperationCanceledException)
            {
                if (!token.IsCancellationRequested)
                {
                    // 不是「停止錄影」，是這一段超時：留下現場證據給 recording.stalled。
                    overran = true;
                    LastFailure =
                        $"區段超過牆鐘上限 {deadline.TotalSeconds:0}s 仍未結束（串流停滯），要求 ffmpeg 收尾";
                }

                // 取消＝「請它收尾」，不是「砍掉它」。硬砍的後果是 seg-*.mp4.tmp：索引寫的是
                // 正式檔名，磁碟上卻只有暫存檔，對帳因此判成 missing——那段錄影永遠播不出來。
                proc.RequestQuit();

                try
                {
                    await exitTask.WaitAsync(_gracefulStopTimeout);
                }
                catch (TimeoutException)
                {
                    job.Fail("錄影收尾逾時，強制結束 ffmpeg");
                    KillProcess();
                    killed = true;
                    try
                    {
                        await exitTask;
                    }
                    catch (Exception)
                    {
                        // 被砍掉的行程不一定會「正常」結束；收尾失敗已經記在 registry。
                    }
                }
            }

            _lastExitCode = proc.ExitCode;

            // ffmpeg 的 stderr 會以 "Input #0, rtsp, from 'rtsp://user:pass@host/...'" 回顯輸入網址；
            // 整段不是合法 URI，必須用 RedactText 逐段移除 userinfo，Redact 對此無效。
            var stderr = RtspUri.RedactText(await stderrTask);
            lock (LastUtfError)
            {
                LastUtfError.Append(stderr);
            }

            // 硬砍之後 ffmpeg 不會再寫任何東西，但「砍掉」不等於「沒有內容」：輸出是 fMP4
            // （frag_keyframe+empty_moov），每寫完一個 fragment 就是一個完整可讀單位，
            // 被砍掉的只有最後那個沒寫完的 fragment。實測（2026-12-04，複製正在寫的
            // .tmp 再 ffprobe）長度 63.07 秒、945 個封包，只有尾端被回報 partial file。
            //
            // 舊行為一律回 false（刪 .tmp＋記 corrupt），停頓前已經錄好的幾分鐘畫面因此
            // 連索引一起消失——現場 2026-12-04 攝影機05／11／12 一天數十段 corrupt 就是這樣。
            // 能不能收成 final 交給 ffprobe 決定（見 CanAdoptKilledSegment）：連不上攝影機時
            // .tmp 只有 28 bytes 的 ftyp，收下去會是一段點不開的假錄影。
            var ok = killed
                ? CanAdoptKilledSegment(tmpPath, _probeDuration)
                : proc.ExitCode == 0;

            if (!killed && proc.ExitCode != 0)
            {
                job.Fail(stderr);

                // 這一段的失敗原因就是退出碼＋stderr。LastFailure 只在「牆鐘上限／收尾逾時」時
                // 寫入，若不清掉，上一次嘗試留下的「330s 串流停滯」會蓋掉這一次真正的死因：
                // 實測 2026-12-04 攝影機06／12 的 recording.stalled 寫著「超過牆鐘上限」，
                // 而同一筆的 ffmpeg 節錄是「Invalid data found（連不上）」——照前者去查
                // 「攝影機停頓」會查錯方向。
                if (!overran)
                {
                    LastFailure = null;
                }
            }

            // 第一張影格的觀察結果必須在收尾之前拿到：索引起點與結束時刻都由它換算。
            // 管線在行程結束後通常立刻 EOF；沒關（理論上不該發生）最多等 2 秒再退回啟動時刻。
            var firstFrameUtc = await AwaitFirstFrameAsync(firstFrameTask).ConfigureAwait(false);
            progressCts.Cancel();
            return new SegmentRunResult(ok, firstFrameUtc);
        }
        finally
        {
            _process = null;
            _testProcess = null;
            // 明確釋放行程與管線控制代碼；否則每個區段、每次重試都漏一組 handle 直到 GC 回收。
            await proc.DisposeAsync();
        }
    }

    /// <summary>
    /// 讀 ffmpeg 的 <c>-progress</c> 管線，記下第一張影格被寫進容器的時刻。
    /// </summary>
    /// <param name="output">ffmpeg 的 stdout。</param>
    /// <param name="segmentId">索引列（<c>tmp</c>）的 ID；錨定要立刻寫回索引。</param>
    /// <param name="startUtc">ffmpeg 的啟動時刻；錨定不得早於它。</param>
    /// <param name="token">結束時用來收掉讀取。</param>
    /// <remarks>
    /// <para>
    /// 必須讀到 EOF：管線沒有人讀，緩衝滿了之後 ffmpeg 會卡在寫進度而不結束（與 stderr
    /// 同一個病灶）。取消只用在「行程已經結束、管線卻沒關」的異常情況。
    /// </para>
    /// <para>
    /// 起點是「現在 − 已寫入內容秒數」而不是「現在」：進度區塊每 0.5 秒才寫一次，直接拿
    /// 讀到的時刻當起點會把起點推遲最多半秒，時間軸尾端因此多出一段沒有畫面的區間。
    /// </para>
    /// </remarks>
    private async Task<DateTime?> ReadFirstFrameAsync(
        StreamReader output, long segmentId, DateTime startUtc, CancellationToken token)
    {
        DateTime? firstFrameUtc = null;
        try
        {
            while (await output.ReadLineAsync(token).ConfigureAwait(false) is { } line)
            {
                if (firstFrameUtc is not null || !SegmentProgress.TryReadElapsedSeconds(line, out var elapsed))
                {
                    continue;
                }

                // 攝影機若在連上後一次倒出積壓的封包，內容時鐘會超過「啟動至今」的時間，
                // 換算出來的起點就跑到啟動之前——那個時刻根本還沒有這個檔案，夾回啟動時刻。
                var seenAt = _clock();
                firstFrameUtc = elapsed < (seenAt - startUtc).TotalSeconds
                    ? seenAt.AddSeconds(-elapsed)
                    : startUtc;

                try
                {
                    _repo.AnchorStart(segmentId, firstFrameUtc.Value);
                }
                catch (Exception)
                {
                    // 索引寫不進去只會讓這一段的起點退回啟動時刻（收尾仍用記憶體裡的值算
                    // 結束時刻），不值得讓整段錄影失敗。
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 行程已結束而管線沒關：就用手上已有的觀察值。
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // 管線被關掉（行程被砍、控制代碼回收）：同上。
        }

        return firstFrameUtc;
    }

    /// <summary>等第一張影格的觀察結果；管線沒關時最多等 2 秒，之後退回啟動時刻。</summary>
    /// <remarks>
    /// 觀察失敗（管線異常、排程延遲）只會讓這一段的起點退回舊口徑——那是這一輪之前的行為，
    /// 不是錄影失敗，所以一律吞掉。
    /// </remarks>
    private static async Task<DateTime?> AwaitFirstFrameAsync(Task<DateTime?> task)
    {
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>最近一次 ffmpeg 之 stderr（診斷用）。</summary>
    public string LastFfError
    {
        get
        {
            lock (LastUtfError)
            {
                return LastUtfError.ToString().Trim();
            }
        }
    }

    /// <summary>最近一次錄影失敗之例外描述（診斷用）。</summary>
    public string? LastFailure { get; private set; }

    /// <summary>最近一次 ffmpeg 退出碼（診斷用）。</summary>
    public int? LastExitCode
    {
        get => _lastExitCode;
        set => _lastExitCode = value;
    }

    private int? _lastExitCode;
    private readonly System.Text.StringBuilder LastUtfError = new();

    private void KillProcess()
    {
        var tp = _testProcess;
        if (tp is not null)
        {
            try
            {
                if (!tp.HasExited)
                {
                    tp.Kill();
                }
            }
            catch
            {
            }

            return;
        }

        var p = _process;
        if (p is null)
        {
            return;
        }

        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 已結束
        }
    }

    private static void TryDeleteTmp(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // 保留暫存檔供啟動掃描
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync();
        _disposed = true;
        _cts.Dispose();
        GC.SuppressFinalize(this);
    }
}