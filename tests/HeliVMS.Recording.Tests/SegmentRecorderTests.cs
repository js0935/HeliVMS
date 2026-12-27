using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 錄影工作單元（<see cref="SegmentRecorder"/>）的收尾行為。
///
/// 這個類別是錄影管道的核心，卻一直只有排程層的假替身被測到；真正的 ffmpeg
/// 啟停、fMP4 參數、暫存檔改名、SHA-256、索引回寫全靠人工驗證。
/// 這裡用可注入的行程工廠（<see cref="IProcessFactory"/>）與音訊探測委派，
/// 讓每一條收尾路徑都能被斷言，而不需要攝影機、RTSP 或 ffmpeg。
///
/// 最重要的兩條保證：正常結束的檔案一定要有正確的 SHA-256 且索引為 final；
/// ffmpeg 失敗時絕不能留下正式檔或 final 索引（否則時間軸會出現打不開的片段）。
///
/// 放在 <see cref="RecordingIoCollection"/>：這一類會用預設探測去跑真的 ffprobe
/// （成功收尾與「硬砍後收成正式檔」兩條路），而同一專案的
/// 「高倍速會追上排程而不是被Delay粒度綁住」只有 250ms 預算——兩者並行時後者會紅在
/// 332ms／578ms（實測），正是 AGENTS.md 記的那個形狀。
/// </summary>
[Collection(RecordingIoCollection.Name)]
public sealed class SegmentRecorderTests : IDisposable
{    private const string RtspUrl = "rtsp://example.invalid/live";
    private const int SegmentSeconds = 42;

    private readonly string _dbPath;
    private readonly string _recordingsRoot;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly int _channelId;

    public SegmentRecorderTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-rec-{Guid.NewGuid():N}.db");
        _recordingsRoot = Path.Combine(Path.GetTempPath(), $"helivms-rec-out-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_recordingsRoot);
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _channelId = new ChannelRepository(_store).Add("測試頻道", RtspUrl);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        if (Directory.Exists(_recordingsRoot))
        {
            Directory.Delete(_recordingsRoot, recursive: true);
        }
    }

    /// <summary>
    /// ffmpeg 正常結束（退出碼 0）時，暫存檔必須被改名為正式檔、SHA-256 必須與磁碟
    /// 上的位元組一致、索引必須是 final，並以 <see cref="SegmentRecorder.SegmentCompleted"/>
    /// 回報一段可用的錄影。
    ///
    /// SHA-256 是 §11.5 防竄改的依據；算錯或沒回寫，之後的證據驗證會把正常片段判成偽造。
    /// </summary>
    [Fact]
    public async Task 正常結束時會把暫存檔改名寫入索引並回報完成()
    {
        var (recorder, factory, first) = BeginFirstSegment(FirstCompletesThenPending);
        var segment = await first.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(recorder.IsRecording);
        Assert.Equal(_channelId, recorder.ChannelId);
        Assert.Equal("main", recorder.Stream);
        Assert.Equal(SegmentSeconds, recorder.SegmentSeconds);

        Assert.Equal(SegmentStatus.Final, segment.Status);
        Assert.False(segment.FilePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));

        var stored = Assert.IsType<SegmentRecord>(_segments.Get(segment.Id));
        Assert.Equal(SegmentStatus.Final, stored.Status);
        Assert.True(File.Exists(stored.FilePath));
        Assert.Equal(factory.Processes[0].Output.Length, (int)stored.SizeBytes);
        // 結束時間與長度取自真實收尾時刻（見 SegmentRecorder），不再固定等於設定秒數，
        // 兩者必須彼此一致。
        //
        // 比對前先對齊到索引的儲存精度：Iso() 只寫到毫秒，而同一個角落時間點算出的
        // DurationSec 帶次毫秒尾數，直接比會差 0.0002 秒而讓這個契約測試變得隨機
        // （收尾剛好跨毫秒邊界時才失敗）。量的是「兩者一致」，不是時鐘的解析度。
        Assert.NotNull(stored.EndUtc);
        Assert.Equal(
            Math.Round((stored.EndUtc!.Value - stored.StartUtc).TotalSeconds, 3),
            Math.Round(stored.DurationSec!.Value, 3),
            2);
        Assert.Equal(Sha256Of(factory.Processes[0].Output), stored.Sha256);

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// 每個區段結束後都必須釋放它的 ffmpeg 行程與管線控制代碼。
    ///
    /// 長期錄影是「一天 1,440 段 × 16 路」，若每段都漏一組 handle，程式會先耗盡控制代碼、
    /// 接著在完全無關的地方（例如開檔）以看似隨機的例外崩掉——而 log 只會指向崩潰點。
    /// </summary>
    [Fact]
    public async Task 區段收尾後會釋放ffmpeg行程()
    {
        var (recorder, factory, first) = BeginFirstSegment(FirstCompletesThenPending);
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(
            factory.Processes[0].Disposed,
            "區段結束後沒有釋放 ffmpeg 行程，控制代碼會隨每段累積外洩。");

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// 錄影參數是負載平衡的：`-c:v copy` 確保不轉碼、`-f mp4` 加
    /// `frag_keyframe+empty_moov+default_base_moof+faststart` 是 fMP4 分段與邊錄邊放的
    /// 前提，`-t` 決定區段長度。任一改動都會造成「有檔但時間軸壞掉」。
    ///
    /// 時鐘固定在同一小時的第 7 秒：接近整點時 `-t` 會依法縮短（見
    /// <see cref="RecordingSegmentPolicy.PlanSeconds"/>），用真實時鐘會讓這條斷言
    /// 每小時有 42 秒的隨機失敗窗口。
    /// </summary>
    [Fact]
    public async Task ffmpeg參數必須直拷畫面並輸出fMP4()
    {
        var start = new DateTime(2026, 1, 1, 12, 0, 7, DateTimeKind.Utc);
        // 這條斷言驗的是「沒有內建檔、沒有覆寫時回退到裸執行檔名 ffmpeg」；
        // 本機若設了 HELIVMS_FFMPEG（開發機常見）會解析成絕對路徑而誤紅（§217）。
        // 暫時清掉環境變數再還原，讓測試不依賴機器環境。
        var previousFfmpeg = Environment.GetEnvironmentVariable(FfmpegLocator.FfmpegVariable);
        Environment.SetEnvironmentVariable(FfmpegLocator.FfmpegVariable, null);
        SegmentRecorder recorder;
        FakeProcessFactory factory;
        Task<SegmentRecord> first;
        try
        {
            (recorder, factory, first) = BeginFirstSegment(FirstCompletesThenPending, clock: () => start);
            await first.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            Environment.SetEnvironmentVariable(FfmpegLocator.FfmpegVariable, previousFfmpeg);
        }

        var psi = factory.Processes[0].StartInfo;
        var args = psi.ArgumentList;

        Assert.Equal("ffmpeg", psi.FileName);
        Assert.Equal("tcp", ValueAfter(args, "-rtsp_transport"));
        Assert.Equal(RtspUrl, ValueAfter(args, "-i"));
        Assert.Equal("copy", ValueAfter(args, "-c:v"));
        Assert.Equal("mp4", ValueAfter(args, "-f"));
        Assert.Equal(
            "frag_keyframe+empty_moov+default_base_moof+faststart",
            ValueAfter(args, "-movflags"));
        Assert.Equal(SegmentSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture), ValueAfter(args, "-t"));
        Assert.Equal("0:v:0", ValueAfter(args, "-map"));
        Assert.EndsWith(".tmp", args[^1], StringComparison.OrdinalIgnoreCase);

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// 逼近整點的那一段必須在下一個整點前收檔。
    ///
    /// 段檔資料夾是「起點所屬的小時」，跨過整點的段會把上一小時的內容帶進下一小時的資料夾，
    /// 每小時合併因此只能產出 01:57–02:03，而不是現場要求的 01:00–02:00。
    /// 這裡讓設定的 42 秒大於「到整點只剩 30 秒」，就可以分辨「有沒有整點對齊」——
    /// 沒有對齊時這個斷言會拿到 42。
    /// </summary>
    [Fact]
    public async Task 逼近整點時段長會縮短到下一個整點()
    {
        var start = new DateTime(2026, 1, 1, 10, 59, 30, DateTimeKind.Utc);
        var (recorder, factory, first) = BeginFirstSegment(FirstCompletesThenPending, clock: () => start);
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(
            "30",
            ValueAfter(factory.Processes[0].StartInfo.ArgumentList, "-t"));

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// 來源有 AAC 音訊時必須映射音訊並以 copy 收錄，避免無謂轉碼。
    /// 少了 `-map 0:a:0?` 會變成靜音錄影，而畫面上完全看不出來。
    /// </summary>
    [Fact]
    public async Task 有音訊時加入對應的映射與編碼參數()
    {
        var (recorder, factory, first) = BeginFirstSegment(
            FirstCompletesThenPending,
            _ => "-c:a copy");
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        var args = factory.Processes[0].StartInfo.ArgumentList;
        Assert.Contains("0:a:0?", args);
        Assert.Equal("copy", ValueAfter(args, "-c:a"));

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// 來源無音訊時不得加入音訊映射與 `-c:a`，否則 ffmpeg 會因為找不到音訊流而整段失敗。
    /// </summary>
    [Fact]
    public async Task 無音訊時不加入音訊映射()
    {
        var (recorder, factory, first) = BeginFirstSegment(
            FirstCompletesThenPending,
            _ => string.Empty);
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        var args = factory.Processes[0].StartInfo.ArgumentList;
        Assert.DoesNotContain("0:a:0?", args);
        Assert.DoesNotContain("-c:a", args);

        await recorder.DisposeAsync();
    }

    // ===== 段的真正起點（第一張影格，而不是 ffmpeg 啟動）=====

    /// <summary>
    /// 索引起點必須是「第一張影格被寫進容器」的時刻，也就是讀到 <c>out_time</c> 的那一刻
    /// 減去內容時鐘——而且 <c>end_time</c> 要用同一個起點換算。
    ///
    /// <para>
    /// 現場症狀：每一段都比畫面早幾秒（慢相機 2–14 秒、攝影機11 整點重連後 86 秒）。
    /// 多路同步的每一格都宣稱比內容早，操作員看到的是「各自播不同的時刻」而不只是黑畫面，
    /// 而且日誌完全乾淨——檔案本身沒有 wall clock，這個偏移只能在錄的時候觀察。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 段起點會錨定在第一張影格到達的時刻()
    {
        var clock = new ManualClock();
        var launched = clock.Now;
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                // 剛啟動、還沒有影格：這一行出現時不能當成起點。
                process.EmitProgress("frame=0\nout_time_us=0\nprogress=continue\n");

                // 攝影機 3 秒後才送第一格。進度區塊每 0.5 秒一次，所以「讀到」時牆鐘是
                // 3.5 秒、內容時鐘是 3.0 秒 → 起點 = 3.5 − 3.0 = 0.5 秒。
                clock.Advance(TimeSpan.FromSeconds(3.5));
                process.EmitProgress("frame=45\nout_time_us=3000000\nprogress=continue\n");
                process.ProduceAndExit();
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments, factory, _ => string.Empty, clock: () => clock.Now, probeDuration: _ => 30);
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var anchored = launched.AddSeconds(0.5);
        Assert.Equal(anchored, segment.StartUtc, TimeSpan.FromMilliseconds(1));
        Assert.Equal(anchored.AddSeconds(30), segment.EndUtc);

        // 事件與索引必須是同一個起點：只改其中一邊，時間軸（讀索引）與 QCC/匯出（讀事件）
        // 就會對同一段影片給出不同的時刻。
        var row = Assert.IsType<SegmentRecord>(_segments.Get(segment.Id));
        Assert.Equal(anchored, row.StartUtc, TimeSpan.FromMilliseconds(1));
        Assert.Equal(anchored.AddSeconds(30), row.EndUtc!.Value);
        Assert.Equal(30d, row.DurationSec!.Value, 3);
    }

    /// <summary>
    /// 完全沒有進度輸出（ffmpeg 太舊、管線被關、行程秒退）時，起點退回啟動時刻——
    /// 也就是修正前的行為，而不是把起點丟成預設值或讓整段錄影失敗。
    /// </summary>
    [Fact]
    public async Task 沒有進度輸出時起點退回啟動時刻()
    {
        var clock = new ManualClock();
        var launched = clock.Now;
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(FirstCompletesThenPending);

        await using var recorder = new SegmentRecorder(
            _segments, factory, _ => string.Empty, clock: () => clock.Now, probeDuration: _ => 12);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(launched, segment.StartUtc, TimeSpan.FromMilliseconds(1));
        Assert.Equal(launched.AddSeconds(12), segment.EndUtc);
    }

    /// <summary>
    /// 攝影機連上後一次倒出積壓封包時，內容時鐘會超過「啟動至今」的時間；換算出來的起點
    /// 就跑到啟動之前——那個時刻根本還沒有這個檔案。夾回啟動時刻而不是照減。
    /// </summary>
    [Fact]
    public async Task 進度修正不會把起點推到錄影開始之前()
    {
        var clock = new ManualClock();
        var launched = clock.Now;
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                process.EmitProgress("out_time_us=50000000\nprogress=continue\n");
                process.ProduceAndExit();
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments, factory, _ => string.Empty, clock: () => clock.Now, probeDuration: _ => 30);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(launched, segment.StartUtc, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// 進度要寫到 stdout 並把統計從 stderr 關掉：stderr 的尾端是「為什麼失敗」的來源
    /// （<see cref="SegmentRecorder.LastFfError"/> → <c>SummarizeFailure</c>），
    /// 每秒十幾行 <c>out_time_us=…</c> 會把真正的錯誤（例如 401、Invalid data）擠掉。
    /// </summary>
    [Fact]
    public async Task 進度寫到stdout而統計不留在stderr()
    {
        var (recorder, factory, first) = BeginFirstSegment(FirstCompletesThenPending);
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        var psi = factory.Processes[0].StartInfo;
        Assert.Equal("pipe:1", ValueAfter(psi.ArgumentList, "-progress"));
        Assert.Contains("-nostats", psi.ArgumentList);
        Assert.True(psi.RedirectStandardOutput, "stdout 沒有重導時進度會寫到主控台，管線也讀不到");

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// ffmpeg 以非零退出碼結束時，絕不能留下正式檔或 final 索引：暫存檔要刪掉、
    /// 索引要標成 corrupt，而且不得發出 <see cref="SegmentRecorder.SegmentCompleted"/>。
    ///
    /// 若這裡漏了，時間軸會出現一個「看起來存在、實際打不開」的片段，
    /// 而且匯出／回放會拿到損壞檔案卻沒有任何錯誤來源。
    /// </summary>
    [Fact]
    public async Task ffmpeg非零退出時刪除暫存標記異常且不回報完成()
    {
        var completedFired = false;
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var p = new FakeProcess(psi, exitCode: 1);
            if (index == 0)
            {
                p.ProduceAndExit();
            }

            return p;
        });

        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);
        recorder.SegmentCompleted += (_, _) => completedFired = true;
        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        await WaitUntilAsync(() => _segments.ListByRange(
            _channelId,
            "main",
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5)).Any(s => s.Status == SegmentStatus.Corrupt));

        var corrupt = Assert.Single(
            _segments.ListByRange(
                _channelId,
                "main",
                DateTime.UtcNow.AddMinutes(-5),
                DateTime.UtcNow.AddMinutes(5)),
            s => s.Status == SegmentStatus.Corrupt);

        Assert.Equal(SegmentStatus.Corrupt, corrupt.Status);
        Assert.False(File.Exists(corrupt.FilePath));
        Assert.False(File.Exists(corrupt.FilePath + ".tmp"));
        Assert.Empty(_segments.ListAllFinal());
        Assert.False(completedFired);
    }

    /// <summary>
    /// 錄影失敗標成 corrupt 時，索引必須留下「為什麼」：時間軸上的洞要說得出是
    /// 「攝影機拒絕連線」還是「磁碟寫入失敗」。現場 ch107 一百多列 corrupt 沒有任何原因，
    /// 操作員只能拿 audit_log 兩萬多列裡撈出正確的那幾筆對時間。
    ///
    /// 原因也必須遮掉帳密：ffmpeg 的 stderr 會以輸入網址回顯帳密，直接寫進索引
    /// 等於把密碼存在資料庫裡（稽核欄遮了、索引欄沒遮，防護就白做了）。
    /// </summary>
    [Fact]
    public async Task 錄影失敗標成corrupt時會留下遮掉帳密的失敗原因()
    {
        const string password = "S3cretPass";
        var stderr = "ffmpeg version 8.0.1 Copyright (c) 2000-2025 the FFmpeg developers\n"
            + $"Input #0, rtsp, from 'rtsp://admin:{password}@203.0.113.7:554/stream'\n"
            + $"rtsp://admin:{password}@203.0.113.7:554/stream: Connection refused";
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var p = new FakeProcess(psi, exitCode: 1, stderr: stderr);
            if (index == 0)
            {
                p.ProduceAndExit();
            }

            return p;
        });

        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);
        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        await WaitUntilAsync(() => _segments.ListByRange(
            _channelId,
            "main",
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5)).Any(s => s.Status == SegmentStatus.Corrupt));

        var corrupt = Assert.Single(
            _segments.ListByRange(
                _channelId,
                "main",
                DateTime.UtcNow.AddMinutes(-5),
                DateTime.UtcNow.AddMinutes(5)),
            s => s.Status == SegmentStatus.Corrupt);

        // 摘要取 stderr 的最後一個非空行（ffmpeg 的致命錯誤印在尾端），遮蔽在索引層完成。
        Assert.Equal("rtsp://203.0.113.7:554/stream: Connection refused", corrupt.FailureReason);
        Assert.DoesNotContain(password, corrupt.FailureReason);
        Assert.DoesNotContain("admin", corrupt.FailureReason);
    }

    /// <summary>
    /// 失敗摘要的優先序：「人寫的診斷」（例外、收尾逾時）> ffmpeg stderr 尾行 > 退出碼兜底。
    /// 例外只取第一行——<c>ToString()</c> 的堆疊對時間軸上的洞沒有任何幫助。
    /// </summary>
    [Fact]
    public void 失敗原因摘要優先取人的診斷再取stderr尾行()
    {
        Assert.Equal(
            "System.IO.IOException: 磁碟空間不足",
            SegmentRecorder.SummarizeFailure(
                "System.IO.IOException: 磁碟空間不足\n   於 HeliVMS.Recording.SegmentRecorder.Write()",
                "Input #0, rtsp, from 'rtsp://cam/stream'",
                null));
        Assert.Equal(
            "rtsp://host: Connection refused",
            SegmentRecorder.SummarizeFailure(null, "banner\nInput #0 ...\nrtsp://host: Connection refused\n", null));
        Assert.Equal(
            "ffmpeg 以結束碼 -1073741510 結束，沒有產出",
            SegmentRecorder.SummarizeFailure(null, null, -1073741510));
        Assert.Equal(
            "ffmpeg 正常結束但沒有產出（連不上攝影機或沒有影像流）",
            SegmentRecorder.SummarizeFailure(null, "   ", 0));
    }

    /// <summary>
    /// 音訊探測（ffprobe）每場錄影只該做一次：它是慢的、且會佔攝影機的 RTSP session。
    /// 若每段都探測，長時間錄影會反覆擠掉主串流。
    /// </summary>
    [Fact]
    public async Task 音訊探測在整個錄影期間只執行一次()
    {
        var probeCalls = 0;
        var twoDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completedCount = 0;

        var factory = new FakeProcessFactory((index, psi) =>
        {
            var p = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                // 第一段延到下一秒才收尾，使下一段的開始時間跨秒，避免同日同秒的檔名碰撞
                // （正式每段 600 秒不會發生，但測試是即時收尾）。
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1100);
                    p.ProduceAndExit();
                });
            }
            else
            {
                p.ProduceAndExit();
            }

            return p;
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ =>
            {
                Interlocked.Increment(ref probeCalls);
                return "-c:a copy";
            });

        recorder.SegmentCompleted += (_, _) =>
        {
            if (Interlocked.Increment(ref completedCount) >= 2)
            {
                twoDone.TrySetResult();
            }
        };

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await twoDone.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, probeCalls);
    }

    /// <summary>
    /// 停止錄影時要「請 ffmpeg 收尾」，而且最後那一段必須真的留下來。
    ///
    /// <para>
    /// 現場症狀：每次關閉程式之後，資料夾裡躺著 <c>seg-HHmmssfff.mp4.tmp</c>，回放清單裡卻沒有
    /// 那一段。索引寫的是正式檔名，磁碟上只有暫存檔，索引對帳因此判成 missing；十分鐘後
    /// <see cref="RetentionService.PurgeStaleTmp"/> 再把 <c>.tmp</c> 刪掉，那段錄影就永久消失。
    /// </para>
    /// <para>
    /// 這裡用假行程模擬「收到 <c>q</c> 之後把檔案寫完並以退出碼 0 結束」，斷言三件事：
    /// 剛好送出一次收尾請求、完全沒有硬砍、多出一段可回放的 final。任一條不成立就代表
    /// 「關程式吃掉最後一段」又回來了。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 停止時會請ffmpeg收尾並留下可回放的最後一段()
    {
        // 兩段的開始／結束時間都不同：檔名帶到毫秒，撞名會讓第二段的 File.Move 失敗
        // （見「同一秒內起始的兩段不會因檔名碰撞而遺失」），那樣這個測試會紅在無關的地方。
        var t = new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var clockCalls = 0;
        Func<DateTime> clock = () => t.AddSeconds(Interlocked.Increment(ref clockCalls));

        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty, clock: clock);
        var completed = 0;
        recorder.SegmentCompleted += (_, _) => Interlocked.Increment(ref completed);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count >= 2);

        await recorder.StopAsync();

        Assert.Equal(1, factory.Processes[1].QuitRequestCount);
        Assert.Equal(0, factory.Processes[1].KillCount);
        Assert.False(recorder.IsRecording);

        // 第一段自己收尾、第二段靠收尾請求收檔。
        Assert.Equal(2, completed);
        Assert.Equal(2, _segments.ListAllFinal().Count);
        Assert.Empty(Directory.GetFiles(_recordingsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// 回放端正開著同一個 <c>.tmp</c> 時，收尾改名要等它放開，而不是把整段錄影刪掉。
    ///
    /// <para>
    /// 現場形狀：QCC 遠端回放用 ffmpeg 讀「正在錄的這一段」（索引的 <c>tmp</c> 列），
    /// 而 ffmpeg 開檔不帶 <c>FILE_SHARE_DELETE</c>——Windows 的 <c>File.Move</c> 因此以
    /// sharing violation（error 32）失敗（本機實測：ffmpeg 讀檔期間 <c>os.rename</c>
    /// 直接 <c>WinError 32</c>）。舊版一次就放棄：catch → TryCompleteMovedSegment
    /// （<c>.tmp</c> 還在 → false）→ TryDeleteTmp + MarkCorrupt。操作員只會看到
    /// 「回放看得到，但那段錄影不見了」，兩邊日誌沒有一行說檔案被誰鎖住。
    /// </para>
    /// <para>
    /// 播放器讀到檔案不再成長就會退開（readahead 只有幾秒），所以短暫的鎖只需要重試；
    /// 這裡模擬「檔案寫好、行程結束，但回放端還開著 400ms」。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 暫存檔被回放端開著時會等它放開再改名()
    {
        var lockReady = new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                process.ProduceAndExit();
                // 與 ffmpeg 相同的開檔方式：允許讀寫分享、不允許刪除／改名。
                lockReady.TrySetResult(
                    new FileStream(process.OutputPath, FileMode.Open, FileAccess.Read, FileShare.Read));
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stalls = 0;
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);
        recorder.RecordingStalled += (_, _) => Interlocked.Increment(ref stalls);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var held = await lockReady.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Task.Delay(TimeSpan.FromMilliseconds(400));
        held.Dispose();

        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(segment.FilePath.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(segment.FilePath));
        Assert.False(File.Exists(segment.FilePath + ".tmp"));
        Assert.Equal(SegmentStatus.Final, Assert.IsType<SegmentRecord>(_segments.Get(segment.Id)).Status);
        Assert.Empty(_segments.ListCorruptNewest(10));
        // 短暫的鎖是「等一下就放開」，不是失敗：走背景收尾會把它寫進 LastFailure，
        // 而現場就會看到一段「檔案被鎖住」的診斷，其實操作員只是看了兩秒鐘。
        Assert.Null(recorder.LastFailure);
        Assert.Equal(0, stalls);

        await recorder.StopAsync();
    }

    /// <summary>
    /// 檔案被鎖得比錄影端自己的重試窗還久時，要保留檔案並在背景完成，不能刪檔或記成 corrupt。
    ///
    /// <para>
    /// 為什麼不能一直等：多個操作員可以同時回放同一台攝影機，鎖住的時間無法預期，
    /// 而錄影迴圈不能因此停下來（後面的段全部延後）。為什麼不能刪：這是完整的一段錄影，
    /// 只因為有人正在看就被丟掉，代價是事件調查時少一段畫面。
    /// 索引列留在 <c>tmp</c> 狀態時 QCC 仍播得到它，<c>TemporarySegmentRecovery</c>
    /// 也有第三層兜底。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 暫存檔長時間被開著時會保留並在背景完成()
    {
        var lockReady = new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                process.ProduceAndExit();
                lockReady.TrySetResult(
                    new FileStream(process.OutputPath, FileMode.Open, FileAccess.Read, FileShare.Read));
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var held = await lockReady.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // 超過錄影端的重試窗（5 × 200ms）：它應該放手交給背景，而不是刪檔。
        await Task.Delay(TimeSpan.FromSeconds(1.5));

        Assert.False(completed.Task.IsCompleted);
        Assert.Empty(_segments.ListCorruptNewest(10));
        Assert.Contains(_segments.ListTemporary(10), row => File.Exists(row.FilePath + ".tmp"));

        held.Dispose();

        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(File.Exists(segment.FilePath));
        Assert.False(File.Exists(segment.FilePath + ".tmp"));
        Assert.Equal(SegmentStatus.Final, Assert.IsType<SegmentRecord>(_segments.Get(segment.Id)).Status);

        await recorder.StopAsync();
    }

    /// <summary>
    /// 延後收尾不是錄影失敗：連續三段被回放端鎖住時，也不能發出「錄影停滯」警示。
    ///
    /// <para>
    /// <see cref="SegmentRecorder.FailureReportThreshold"/> 是 3：把「檔案被鎖住、等背景收尾」
    /// 也算進 <c>_consecutiveFailures</c>，三段就會觸發一次 <c>RecordingStalled</c>。現場看到
    /// 的是半夜一封「錄影停滯」通知，而 REC 一直亮著、三段檔案也都在（只是還沒改成正式檔），
    /// 操作員只能去查一台其實正常的機器——誤導的訊號比沒有訊號更貴。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 延後收尾不算連續失敗不會發出停滯警示()
    {
        var held = new List<FileStream>();
        var started = 0;
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            process.ProduceAndExit();

            // 每一段都持有超過改名重試窗（5 × 200ms），讓連續三段都走延後收尾。
            lock (held)
            {
                held.Add(new FileStream(
                    process.OutputPath, FileMode.Open, FileAccess.Read, FileShare.Read));
            }

            Interlocked.Increment(ref started);
            return process;
        });

        // 重試延遲是失敗後的退避；這裡只驗「延後收尾算不算失敗」，不要讓它拖慢測試。
        await using var recorder = new SegmentRecorder(
            _segments, factory, _ => string.Empty, retryDelay: _ => TimeSpan.Zero);
        var stalls = 0;
        recorder.RecordingStalled += (_, _) => Interlocked.Increment(ref stalls);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        try
        {
            // 第四個行程開始＝第三段已經延後收尾且錄影迴圈繼續（不是停在那裡等）。
            await WaitUntilAsync(() => Volatile.Read(ref started) >= 4, TimeSpan.FromSeconds(20));

            Assert.Equal(0, stalls);
            Assert.Empty(_segments.ListCorruptNewest(10));
        }
        finally
        {
            // 斷言失敗時也要放開檔案，否則測試類別的 Dispose 會因為目錄刪不掉而多報一個
            // 完全無關的 IOException（真正的失敗原因被蓋掉）。
            await recorder.StopAsync();
            lock (held)
            {
                foreach (var stream in held)
                {
                    stream.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// 收尾請求逾時（ffmpeg 卡在攝影機或慢磁碟）時仍然要結束，而且不能把「裡面沒有可播畫面」
    /// 的半截檔當成可回放的正式段。
    ///
    /// 判準是 ffprobe 說不說得出長度，不是檔案大小：連不上攝影機時 ffmpeg 也會留下一個非零
    /// 檔案（實測 28 bytes 的 <c>ftyp</c>），照大小收下去會在時間軸上留一段點不開的錄影，
    /// 而索引對帳無從發現，因為檔案確實存在。寧可記一筆 corrupt，也不要給操作員一段假錄影。
    /// </summary>
    [Fact]
    public async Task 收尾請求被忽略時會強制結束ffmpeg且不留下半截正式檔()
    {
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                process.ProduceAndExit();
            }
            else
            {
                // 真的 ffmpeg 在被砍之前已經寫了半個檔案：這正是「被硬砍的半截檔不能被當成
                // 正常收尾」要防的形狀。
                process.WritePartialOutput();
                process.IgnoreQuit = true;
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(200),
            // 「裡面沒有可播畫面」用注入的探測代表：否則這條測試會為了一個假檔案去跑真的
            // ffprobe，而同專案的 `高倍速會追上排程而不是被Delay粒度綁住` 對額外行程很敏感
            // （AGENTS.md 的實測：多一個會碰真實行程的測試類就讓它紅在 332ms／上限 250ms）。
            probeDuration: _ => null);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count >= 2);

        await recorder.StopAsync();

        Assert.Equal(1, factory.Processes[1].QuitRequestCount);
        Assert.True(factory.Processes[1].KillCount >= 1, "逾時之後必須硬砍，否則行程永遠收不掉");
        Assert.False(recorder.IsRecording);

        Assert.Single(_segments.ListAllFinal());
        Assert.Empty(Directory.GetFiles(_recordingsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// 停滯被硬砍的段，只要檔案裡還有可播的畫面就必須收成正式檔，而不是連同索引一起丟掉。
    ///
    /// 現場症狀：攝影機串流停頓（畫面不再進來）時，ffmpeg 卡在讀 RTSP socket 上讀不到收尾
    /// 請求，逾時後只能硬砍。舊行為是「砍掉就整段丟棄」，停頓前已經錄好的幾分鐘畫面因此
    /// 連索引一起消失——2026-12-04 實測攝影機05／11／12 一天就有數十段 corrupt，時間軸上
    /// 是整片空白，而磁碟上那些 <c>.tmp</c> 其實播得出來：fMP4（<c>frag_keyframe+empty_moov</c>）
    /// 每寫完一個 fragment 就是完整可讀單位，被砍掉的只有最後那個沒寫完的。
    /// 這裡用「ffprobe 說得出 42 秒」代表「檔案裡有畫面」。
    /// </summary>
    [Fact]
    public async Task 停滯被硬砍的段只要還有可播畫面就收成正式檔()
    {
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                process.ProduceAndExit();
            }
            else if (index == 1)
            {
                // 真的 ffmpeg 被砍之前已經寫了好幾分鐘的畫面。
                process.WritePartialOutput();
                process.IgnoreQuit = true;
            }
            else
            {
                process.IgnoreQuit = true;
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(200),
            probeDuration: _ => 42);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count >= 2);

        await recorder.StopAsync();

        Assert.True(factory.Processes[1].KillCount >= 1, "收尾請求被忽略時仍必須硬砍");

        // 被硬砍的那一段必須是第二個 final（而不是一筆 corrupt），段長取檔案自己的長度。
        var rows = _segments.ListByRange(
            _channelId,
            "main",
            DateTime.UtcNow.AddMinutes(-10),
            DateTime.UtcNow.AddMinutes(10));

        Assert.Equal(2, rows.Count);
        Assert.All(rows, s => Assert.Equal(SegmentStatus.Final, s.Status));
        Assert.All(rows, s => Assert.Equal(42d, s.DurationSec ?? 0, 3));
        Assert.Empty(Directory.GetFiles(_recordingsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// 被硬砍、但檔案裡沒有可播畫面時（連不上攝影機，只寫了 28 bytes 的容器標頭），
    /// 仍然只能記 corrupt——這一條與上一條合起來才是完整的規則：收不收成正式檔由 ffprobe 決定，
    /// 不是「被砍了就丟」也不是「有檔案就收」。
    /// </summary>
    [Fact]
    public async Task 被硬砍的段沒有可播畫面時不會收成正式檔()
    {
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 0);
            if (index == 0)
            {
                process.ProduceAndExit();
            }
            else
            {
                process.WritePartialOutput();
                process.IgnoreQuit = true;
            }

            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(200),
            probeDuration: _ => null);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count >= 2);

        await recorder.StopAsync();

        Assert.Single(_segments.ListAllFinal());

        var rows = _segments.ListByRange(
            _channelId,
            "main",
            DateTime.UtcNow.AddMinutes(-10),
            DateTime.UtcNow.AddMinutes(10));
        var corrupt = Assert.Single(rows, s => s.Status == SegmentStatus.Corrupt);

        Assert.False(File.Exists(corrupt.FilePath));
        Assert.Empty(Directory.GetFiles(_recordingsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// 硬砍後的暫存檔要不要收成正式檔，唯一的判準是「ffprobe 說得出合理長度」。
    /// 直接測這個判斷，是因為它只有兩種結果、但沒有執行期錯誤可看：收錯方向的症狀是
    /// 時間軸上多一段點不開的錄影（收太寬），或停頓前的畫面全部消失（收太嚴）。
    /// </summary>
    [Fact]
    public void 硬砍後的暫存檔要有可播長度才值得收成正式檔()
    {
        var path = Path.Combine(_recordingsRoot, "probe.mp4.tmp");
        File.WriteAllBytes(path, [0x00, 0x01, 0x02]);

        Assert.True(SegmentRecorder.CanAdoptKilledSegment(path, _ => 12.5));
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(path, _ => null));
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(path, _ => 0));
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(path, _ => 0.2));
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(path, _ => 90000));
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(path, _ => double.NaN));

        File.Delete(path);
        Assert.False(SegmentRecorder.CanAdoptKilledSegment(path, _ => 12.5));
    }

    /// <summary>
    /// 上一次嘗試的「停滯」診斷不能蓋掉這一段真正的失敗原因。
    ///
    /// 實測 2026-12-04：攝影機06／12 的 <c>recording.stalled</c> 寫著「超過牆鐘上限 330s」，
    /// 而同一筆的 ffmpeg 節錄是「Invalid data found（連不上）」——前者是上一個停滯段留下的
    /// <see cref="SegmentRecorder.LastFailure"/>，留著就讓稽核把「連不上」寫成「停滯」，
    /// 照著去查攝影機停頓會查錯方向。
    /// </summary>
    [Fact]
    public async Task 上一次的停滯診斷不會蓋掉這一段的失敗原因()
    {
        var gate = new ManualResetEventSlim(false);
        var factory = new FakeProcessFactory((index, psi) =>
        {
            if (index == 0)
            {
                // 第一次嘗試：串流停滯，不理收尾請求 → 逾時被硬砍，診斷寫入「牆鐘上限」。
                return new FakeProcess(psi, exitCode: 0) { IgnoreQuit = true };
            }

            if (index == 1)
            {
                // 第二次嘗試：連線直接被拒（現場是「Invalid data found」這一類）。
                var refused = new FakeProcess(
                    psi,
                    exitCode: 1,
                    stderr: "rtsp://cam/live: Connection refused\n");
                refused.ProduceAndExit();
                return refused;
            }

            // 之後停在原地：這一條只在意前兩次嘗試留下的兩列 corrupt。
            gate.Wait(TimeSpan.FromSeconds(15));
            return new FakeProcess(psi, exitCode: 0);
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(200),
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.Zero,
            segmentOverrunGrace: TimeSpan.Zero);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 1);

        try
        {
            await WaitUntilAsync(() => _segments.ListByRange(
                _channelId,
                "main",
                DateTime.UtcNow.AddMinutes(-10),
                DateTime.UtcNow.AddMinutes(10)).Count(s => s.Status == SegmentStatus.Corrupt) >= 2);
        }
        finally
        {
            gate.Set();
        }

        await recorder.StopAsync();

        var corrupt = _segments.ListByRange(
                _channelId,
                "main",
                DateTime.UtcNow.AddMinutes(-10),
                DateTime.UtcNow.AddMinutes(10))
            .Where(s => s.Status == SegmentStatus.Corrupt)
            .OrderBy(s => s.Id)
            .ToList();

        Assert.Equal(2, corrupt.Count);
        Assert.Contains("牆鐘上限", corrupt[0].FailureReason);
        Assert.Equal("rtsp://cam/live: Connection refused", corrupt[1].FailureReason);
    }

    /// <summary>
    /// ffmpeg 的 stderr 會回顯輸入網址，其中含攝影機帳密；診斷緩衝（<see cref="SegmentRecorder.LastFfError"/>）
    /// 可能被顯示在 UI 或寫進日誌，因此必須先遮蔽。同時保留退出碼，否則「連線被拒」與
    /// 「格式錯誤」在診斷上無法區分。
    /// </summary>
    [Fact]
    public async Task ffmpeg的stderr診斷會遮蔽帳密且保留退出碼()
    {
        // 第一段立刻以退出碼 1 結束；之後的行程停住，避免下一段把診斷緩衝清掉而產生競態。
        var gate = new ManualResetEventSlim(false);
        var factory = new FakeProcessFactory((index, psi) =>
        {
            if (index == 0)
            {
                var failed = new FakeProcess(
                    psi,
                    exitCode: 1,
                    stderr: "Input #0, rtsp, from 'rtsp://admin:s3cret@10.0.0.5/live':\n");
                failed.ProduceAndExit();
                return failed;
            }

            gate.Wait(TimeSpan.FromSeconds(15));
            return new FakeProcess(psi, exitCode: 0);
        });

        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);
        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        try
        {
            await WaitUntilAsync(() => recorder.LastExitCode is not null);

            Assert.Equal(1, recorder.LastExitCode);
            Assert.DoesNotContain("s3cret", recorder.LastFfError);
            Assert.DoesNotContain("admin", recorder.LastFfError);
            Assert.Contains("rtsp://10.0.0.5/live", recorder.LastFfError);
        }
        finally
        {
            gate.Set();
        }
    }

    /// <summary>
    /// 錄影用的 ffmpeg 啟動時必須登錄到全域行程登錄表，非零退出要標記為失敗（§13-2）。
    ///
    /// 現場症狀：機器變慢時，維運沒有任何單一地方看得出「此刻開著幾條錄影 ffmpeg」，
    /// 只能逐頻道點開。少了這個登錄，健康度面板的 ffmpeg 總數會永遠偏低，
    /// 真正失控的來源就被掩蓋。
    /// </summary>
    [Fact]
    public async Task 錄影行程會登錄到全域登錄表且失敗會被標記()
    {
        var registry = new FfmpegProcessRegistry();

        // 第一段立刻以退出碼 1 結束；之後的行程停住，避免競態。
        var gate = new ManualResetEventSlim(false);
        var factory = new FakeProcessFactory((index, psi) =>
        {
            if (index == 0)
            {
                var failed = new FakeProcess(psi, exitCode: 1, stderr: "boom");
                failed.ProduceAndExit();
                return failed;
            }

            gate.Wait(TimeSpan.FromSeconds(15));
            return new FakeProcess(psi, exitCode: 0);
        });

        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty, registry: registry);
        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        try
        {
            await WaitUntilAsync(() => registry.Snapshot().TotalFailed == 1);

            var snapshot = registry.Snapshot();
            Assert.True(snapshot.TotalStarted >= 1, "啟動錄影 ffmpeg 時必須登錄");
            Assert.Equal(1, snapshot.TotalFailed);
            Assert.Equal($"ch{_channelId:000}/main", snapshot.LastFailureKey);
        }
        finally
        {
            gate.Set();
        }
    }

    /// <summary>
    /// 音訊探測（ffprobe）失敗時，錄影迴圈必須活下來、把原因記進 <see cref="SegmentRecorder.LastFailure"/>，
    /// 且不得啟動 ffmpeg。若這裡讓例外逃逸，整台頻道的錄影會永久停擺而沒有任何提示。
    /// </summary>
    [Fact]
    public async Task 音訊探測失敗會記錄原因且不啟動ffmpeg()
    {
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => throw new InvalidOperationException("ffprobe 爆炸"));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => recorder.LastFailure is not null);

        Assert.Contains("ffprobe 爆炸", recorder.LastFailure);
        Assert.Empty(factory.Processes);
    }

    /// <summary>
    /// 停止與釋放都可能被重複觸發（DI 容器與 using 各釋放一次）。第二次不得因為已釋放的
    /// <see cref="CancellationTokenSource"/> 而丟出 <see cref="ObjectDisposedException"/>，
    /// 否則應用程式關閉時會被非預期例外打斷。
    /// </summary>
    [Fact]
    public async Task 重複停止與重複釋放不會丟出例外()
    {
        var (recorder, factory, first) = BeginFirstSegment(FirstCompletesThenPending);
        await first.WaitAsync(TimeSpan.FromSeconds(10));
        await WaitUntilAsync(() => factory.Processes.Count >= 2);

        await recorder.StopAsync();
        await recorder.StopAsync();
        await recorder.DisposeAsync();
        await recorder.DisposeAsync();

        Assert.False(recorder.IsRecording);
    }

    /// <summary>
    /// 失敗重試的退避要指數成長並且有上限。
    ///
    /// 固定 5 秒重試的後果不是「比較勤勞」，而是每次失敗都往 segments 表寫一筆
    /// corrupt：一台拔掉網路線的攝影機一天 17,280 筆，16 台就是 27 萬筆，
    /// 而 segments 同時是回放時間軸與用量統計會掃的表。這裡釘住成長與上限，
    /// 順便確保上限之後不再繼續長（否則長時間離線會把退避推到小時級）。
    /// </summary>
    [Fact]
    public void 失敗重試的退避會指數成長並停在上限()
    {
        Assert.Equal(SegmentRecorder.BaseRetryDelay, SegmentRecorder.RetryDelayFor(1));
        Assert.Equal(
            SegmentRecorder.BaseRetryDelay * 2,
            SegmentRecorder.RetryDelayFor(2));
        Assert.Equal(
            SegmentRecorder.BaseRetryDelay * 4,
            SegmentRecorder.RetryDelayFor(3));

        // 超過上限後維持不變。
        Assert.Equal(SegmentRecorder.MaxRetryDelay, SegmentRecorder.RetryDelayFor(20));
        Assert.Equal(SegmentRecorder.MaxRetryDelay, SegmentRecorder.RetryDelayFor(500));
    }

    /// <summary>
    /// 退避要讓「壞掉的攝影機一天寫幾筆 corrupt 記錄」降到可接受範圍。
    ///
    /// 一天 288 筆是上限退避（5 分鐘一次）下的量級；原本的固定 5 秒是 17,280 筆。
    /// 這個測試把改善幅度寫成陳述句，因為「大概有變少」不足以阻止有人改回固定間隔。
    /// </summary>
    [Fact]
    public void 退避上限讓離線攝影機每天的失敗記錄降到五百筆以內()
    {
        var perDay = TimeSpan.FromDays(1).Ticks / SegmentRecorder.MaxRetryDelay.Ticks;
        Assert.True(perDay <= 500, $"每天 {perDay} 筆 corrupt 記錄，超出可接受範圍。");
    }

    /// <summary>失敗次數很大時不能因為位元位移溢出而算出負的間隔。</summary>
    [Fact]
    public void 失敗次數極大時退避不會溢出成負值()
    {
        Assert.True(SegmentRecorder.RetryDelayFor(int.MaxValue) > TimeSpan.Zero);
    }

    /// <summary>
    /// 多磁碟錄影的核心：每個區段都要重新問一次「這一段寫哪一顆碟」。
    ///
    /// 若只在啟動時決定一次根目錄，主要碟寫滿之後仍會一直往同一顆寫，每次 ffmpeg 都失敗、
    /// 退避到 5 分鐘一次，而畫面照常——這正是「磁碟滿了自動續錄下一顆」要修掉的無聲失效。
    /// 這裡用會依序回兩個目錄的選擇器，確認兩個連續區段真的落在不同磁碟。
    /// </summary>
    [Fact]
    public async Task 多磁碟選擇器會讓連續區段寫到不同磁碟()
    {
        var rootA = Path.Combine(Path.GetTempPath(), $"helivms-rec-a-{Guid.NewGuid():N}");
        var rootB = Path.Combine(Path.GetTempPath(), $"helivms-rec-b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(rootA);
        Directory.CreateDirectory(rootB);
        try
        {
            var factory = new FakeProcessFactory(FirstTwoCompleteThenPending);
            var completed = new List<SegmentRecord>();
            var bothDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var picked = 0;

            var recorder = new SegmentRecorder(
                _segments,
                factory,
                _ => string.Empty,
                rootSelector: () => picked++ == 0 ? rootA : rootB);
            recorder.SegmentCompleted += (_, segment) =>
            {
                lock (completed)
                {
                    completed.Add(segment);
                    if (completed.Count == 2)
                    {
                        bothDone.TrySetResult();
                    }
                }
            };

            _ = recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
            await bothDone.Task.WaitAsync(TimeSpan.FromSeconds(10));

            lock (completed)
            {
                Assert.StartsWith(rootA, completed[0].FilePath, StringComparison.OrdinalIgnoreCase);
                Assert.StartsWith(rootB, completed[1].FilePath, StringComparison.OrdinalIgnoreCase);
            }

            await recorder.DisposeAsync();
        }
        finally
        {
            Directory.Delete(rootA, recursive: true);
            Directory.Delete(rootB, recursive: true);
        }
    }

    /// <summary>
    /// 錄影資料夾要使用注入的頻道名稱，而不是舊制 <c>ch{id}</c>：這是操作員在磁碟上認得出
    /// 「哪個資料夾是哪台攝影機」的唯一依據（M311）。名稱由排程／監看牆以同一套規則算出。
    /// </summary>
    [Fact]
    public async Task 錄影資料夾會使用注入的頻道名稱()
    {
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            folderNameFor: _ => "前門");
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.StartsWith(
            Path.Combine(_recordingsRoot, "前門") + Path.DirectorySeparatorChar,
            segment.FilePath,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 沒有提供頻道名稱時退回舊制 <c>ch{id:000}</c>，確保未接上命名規則的呼叫端仍能錄影，
    /// 而不是因為拿不到名稱就寫到根目錄或直接失敗。
    /// </summary>
    [Fact]
    public async Task 未提供資料夾名稱時退回頻道編號目錄()
    {
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.StartsWith(
            Path.Combine(_recordingsRoot, $"ch{_channelId:000}") + Path.DirectorySeparatorChar,
            segment.FilePath,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 同一秒內起始的兩段錄影必須各寫成不同檔名，否則後段會因為 <c>File.Move</c> 撞名而整段遺失。
    ///
    /// 現場症狀：攝影機 RTSP 串流突然 EOF、ffmpeg 迅速以退出碼 0 結束時，下一段會在同一秒內開錄。
    /// 秒級檔名（<c>seg-HHmmss</c>）讓第二段的 <c>File.Move</c> 擲 IOException，被 catch 當成損壞段
    /// 刪掉——該段影片直接消失，log 只有一筆 corrupt，操作員從時間軸只看到一個缺口。
    /// 這裡用注入時鐘把兩段壓進同一秒、固定同一個 <c>HHmmss</c>，確定檔名帶毫秒且兩段都寫成 final。
    /// </summary>
    [Fact]
    public async Task 同一秒內起始的兩段不會因檔名碰撞而遺失()
    {
        var t = new DateTime(2026, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var clockCalls = 0;
        // 每段會呼叫時鐘兩次（開始、結束）。這裡讓兩段的「開始」落在同一秒、相差 50 毫秒，
        // 這正是正式環境的碰撞場景：秒級檔名相同、毫秒級不同。舊的 HHmmss 會撞名，
        // 新的 HHmmssfff 不會。
        Func<DateTime> clock = () =>
        {
            var n = Interlocked.Increment(ref clockCalls);
            return n switch
            {
                1 => t,                              // 第一段開始（10:00:00.000）
                2 => t.AddMilliseconds(10),          // 第一段結束
                3 => t.AddMilliseconds(50),          // 第二段開始（10:00:00.050，同一秒）
                4 => t.AddMilliseconds(60),          // 第二段結束
                _ => t.AddMilliseconds(60 + n),      // 之後（行程停住，不再收尾）
            };
        };

        var twoDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completedCount = 0;
        var factory = new FakeProcessFactory(FirstTwoCompleteThenPending);
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            clock: clock);
        recorder.SegmentCompleted += (_, _) =>
        {
            if (Interlocked.Increment(ref completedCount) >= 2)
            {
                twoDone.TrySetResult();
            }
        };

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await twoDone.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var finals = _segments.ListAllFinal();
        Assert.Equal(2, finals.Count);
        Assert.Equal(2, finals.Select(s => s.FilePath).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(
            finals,
            s => Assert.Matches(@"seg-\d{9}\.mp4$", s.FilePath));
    }

    /// <summary>
    /// 區段的結束時間與長度必須反映真實收尾時刻，不能固定等於設定的分段秒數。
    ///
    /// 現場症狀：攝影機 RTSP 串流中斷時，ffmpeg 會提早以退出碼 0 結束，檔案只有幾秒，
    /// 索引卻記成整整一段（例如 60 秒）。回放時間軸因此畫出一段沒有畫面的區塊，HLS 的
    /// EXTINF 也宣稱 60 秒，播放器在檔案真正結尾之後空等。
    /// 這裡用注入時鐘模擬「只錄了 5 秒就結束」，確定索引記的是 5 秒而不是設定值。
    /// </summary>
    [Fact]
    public async Task 提早結束時區段長度取真實收尾時刻而非設定秒數()
    {
        var t = new DateTime(2026, 3, 4, 9, 0, 0, DateTimeKind.Utc);
        var clockCalls = 0;
        Func<DateTime> clock = () =>
        {
            var n = Interlocked.Increment(ref clockCalls);
            return n == 1 ? t : t.AddSeconds(5);
        };

        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            clock: clock);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(t.AddSeconds(5), segment.EndUtc!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(5d, segment.DurationSec!.Value, 1);
        Assert.NotEqual(SegmentSeconds, segment.DurationSec!.Value);

        var stored = Assert.IsType<SegmentRecord>(_segments.Get(segment.Id));
        Assert.Equal(5d, stored.DurationSec!.Value, 1);
    }

    /// <summary>
    /// 段長取檔案自己的長度，不是 ffmpeg 行程的牆鐘時間。
    ///
    /// 現場症狀：時間軸上出現幾個小時長的色塊，方向鍵一跳就落在沒有影像的地方。原因是索引
    /// 記的是「這台機器被排程了多久」——Windows 睡眠或校時一次，同一段的牆鐘差就膨脹到
    /// 幾千秒（實測 68 段有 15 段與檔案實際長度差超過 60 秒，最壞 6853 秒對 250 秒的檔案）。
    /// 這裡用注入時鐘模擬「牆鐘 60 秒、檔案 42.5 秒」，確定索引記的是 42.5，而且結束時刻
    /// 與段長同一個口徑（時間軸用起點＋長度換算，兩者不一致就會出現點不到的色塊）。
    /// </summary>
    [Fact]
    public async Task 錄影段長取檔案自身長度而不是牆鐘()
    {
        var t = new DateTime(2026, 3, 4, 9, 0, 0, DateTimeKind.Utc);
        var calls = 0;
        Func<DateTime> clock = () =>
        {
            var n = Interlocked.Increment(ref calls);
            return n == 1 ? t : t.AddSeconds(60);
        };

        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            clock: clock,
            probeDuration: _ => 42.5);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(42.5, segment.DurationSec!.Value, 6);
        Assert.Equal(t.AddSeconds(42.5), segment.EndUtc!.Value, TimeSpan.FromMilliseconds(1));

        var stored = Assert.IsType<SegmentRecord>(_segments.Get(segment.Id));
        Assert.Equal(42.5, stored.DurationSec!.Value, 6);
        Assert.Equal(t.AddSeconds(42.5), stored.EndUtc!.Value, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// 探測不到檔案長度時退回牆鐘時間，而不是記 0 或讓收尾失敗。
    ///
    /// ffprobe 可能不在（精簡安裝）、檔案可能正被防毒鎖住。這條路徑在錄影收尾的關鍵時刻
    /// 執行：寧可回到舊口徑（誤差 0.2～1 秒），也不能把一段已經寫完的錄影丢掉。
    /// </summary>
    [Fact]
    public async Task 探測失敗時段長退回牆鐘()
    {
        var t = new DateTime(2026, 3, 4, 9, 30, 0, DateTimeKind.Utc);
        var calls = 0;
        Func<DateTime> clock = () =>
        {
            var n = Interlocked.Increment(ref calls);
            return n == 1 ? t : t.AddSeconds(7);
        };

        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            clock: clock,
            probeDuration: _ => null);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(7d, segment.DurationSec!.Value, 6);
        Assert.Equal(t.AddSeconds(7), segment.EndUtc!.Value, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// 收尾途中出錯的那一段也要用同一份段長口徑。
    ///
    /// 這條補救路徑（改名成功、寫索引失敗）如果繼續用檔案最後寫入時間，修正就只覆蓋正常
    /// 路徑——碰到時鐘被調整的那一段仍然留著幾千秒的假長度，而且是它最容易被忽略的時候。
    /// </summary>
    [Fact]
    public void 補救收尾也用檔案長度而不是最後寫入時間()
    {
        var t = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var finalPath = Path.Combine(_recordingsRoot, "seg-100000500.mp4");
        File.WriteAllBytes(finalPath, Encoding.UTF8.GetBytes("fake-mp4-payload"));
        File.SetLastWriteTimeUtc(finalPath, t.AddSeconds(3));
        var id = _segments.BeginSegment(_channelId, "main", finalPath, t);

        Assert.True(SegmentRecorder.TryCompleteMovedSegment(
            _segments, id, finalPath, finalPath + ".tmp", t, _ => 95.25));

        var row = Assert.IsType<SegmentRecord>(_segments.Get(id));
        Assert.Equal(95.25, row.DurationSec!.Value, 6);
        Assert.Equal(t.AddSeconds(95.25), row.EndUtc!.Value, TimeSpan.FromMilliseconds(1));
    }

    /// <summary>
    /// 收尾途中失敗（這裡讓「取收尾時間」擲例外）但正式檔已經在磁碟上時，這一段仍然算錄成了。
    ///
    /// 現場症狀：資料夾裡躺著完整的 <c>seg-*.mp4</c>，索引卻記成 corrupt，回放清單裡沒有它，
    /// 而日誌只說「corrupt」。使用者看到的是「有錄影檔、回放沒有」，怎麼找都找不到原因。
    /// 這裡用注入時鐘在「改名之後」擲例外，驗證補救路徑真的被接上：不得留下 corrupt。
    /// </summary>
    [Fact]
    public async Task 收尾途中失敗但正式檔已在時不會被記成corrupt()
    {
        var t = new DateTime(2026, 6, 7, 8, 0, 0, DateTimeKind.Utc);
        var calls = 0;
        Func<DateTime> clock = () => Interlocked.Increment(ref calls) == 2
            ? throw new InvalidOperationException("模擬取收尾時間時失敗")
            : t.AddSeconds(5 * calls);

        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        await using var recorder = new SegmentRecorder(
            _segments, factory, _ => string.Empty, clock: clock, probeDuration: _ => null);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        // 等「這一段已經收成 final」而不是等 LastFailure 出現：LastFailure 是在例外當下就寫的，
        // 那時補救路徑（TryCompleteMovedSegment）還沒跑完，輪詢剛好停在那一刻就會看到仍在
        // tmp 的列——這條測試因此在負載下偶爾紅在無關的地方（實測 5 次中有 2 次）。
        await WaitUntilAsync(() => _segments.ListByRange(_channelId, "main", t.AddMinutes(-1), t.AddMinutes(30))
            .Any(r => r.Status == SegmentStatus.Final && r.SizeBytes > 0));

        Assert.NotNull(recorder.LastFailure);

        var rows = _segments.ListByRange(_channelId, "main", t.AddMinutes(-1), t.AddMinutes(30));

        Assert.DoesNotContain(rows, r => r.Status == SegmentStatus.Corrupt);
        Assert.Contains(rows, r => r.Status == SegmentStatus.Final && r.SizeBytes > 0);
        Assert.Empty(Directory.GetFiles(_recordingsRoot, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// 改名成功、後續失敗時，用磁碟上的事實（大小、最後寫入時間、SHA-256）把這一段補完。
    ///
    /// 這條路徑只在收尾途中出錯時才會走到，用真實行程模擬不出來，所以直接測這個接縫。
    /// </summary>
    [Fact]
    public void 改名成功後才失敗的段會用磁碟上的事實收尾()
    {
        var t = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var finalPath = Path.Combine(_recordingsRoot, "seg-100000000.mp4");
        var bytes = Encoding.UTF8.GetBytes("fake-mp4-payload");
        File.WriteAllBytes(finalPath, bytes);
        File.SetLastWriteTimeUtc(finalPath, t.AddSeconds(12));
        var id = _segments.BeginSegment(_channelId, "main", finalPath, t);

        Assert.True(SegmentRecorder.TryCompleteMovedSegment(
            _segments, id, finalPath, finalPath + ".tmp", t, _ => null));

        var row = Assert.IsType<SegmentRecord>(_segments.Get(id));
        Assert.Equal(SegmentStatus.Final, row.Status);
        Assert.Equal(bytes.Length, row.SizeBytes);
        Assert.Equal(Sha256Of(bytes), row.Sha256);
        Assert.Equal(t.AddSeconds(12), row.EndUtc!.Value, TimeSpan.FromSeconds(1));
        Assert.Equal(12d, row.DurationSec!.Value, 1);
    }

    /// <summary>
    /// 按下回放時要求收檔：對正在錄的那一段送出 <c>q</c>，等它變成 final 再回報成功。
    ///
    /// 現場症狀是「回放清單裡永遠少最後一分鐘」——錄影一段一個檔，正在寫的那一段
    /// 在分段時間到期前根本不存在於索引裡，而畫面上沒有任何線索說明少了什麼。
    /// 收檔必須沿用分段的收尾路徑（<c>q</c> → 寫完 fragment → 改名 → 雜湊 → 索引），
    /// 不能另闢第三種檔案狀態。
    /// </summary>
    [Fact]
    public async Task 按回放要求收檔會把正在錄的那一段收成正式檔()
    {
        var clock = new ManualClock();
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty, clock: () => clock.Now);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count == 1);

        clock.Advance(TimeSpan.FromSeconds(30));

        Assert.True(await recorder.CutAsync(TimeSpan.FromSeconds(10)));

        // 收檔就是「請 ffmpeg 收尾」一次，不是砍掉行程再重開。
        Assert.Equal(1, factory.Processes[0].QuitRequestCount);

        var reported = await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var stored = Assert.IsType<SegmentRecord>(_segments.Get(reported.Id));
        Assert.Equal(SegmentStatus.Final, stored.Status);
        Assert.True(File.Exists(stored.FilePath));
        Assert.Empty(Directory.GetFiles(_recordingsRoot, "*.tmp", SearchOption.AllDirectories));

        // 錄影沒有停：下一段要立刻接上，否則「看最新畫面」會變成「停止錄影」。
        Assert.True(recorder.IsRecording);
        await WaitUntilAsync(() => factory.Processes.Count == 2);

        await recorder.DisposeAsync();
    }

    /// <summary>
    /// 連按回放不會讓錄影一直換段：同一台 30 秒內只收一次檔。
    ///
    /// 每次收檔都是一次 RTSP 重連（掉約 0.5～2 秒畫面）並多一個檔案。
    /// 沒有這道冷卻，操作員連按回放或兩個視窗輪流開同一台，就會換出一堆
    /// 十幾秒的碎片檔，而錄影本身反而殘破——比看不到最後一段更糟。
    /// </summary>
    [Fact]
    public async Task 同一台錄影機在冷卻時間內只會收檔一次()
    {
        var clock = new ManualClock();
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty, clock: () => clock.Now);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count == 1);

        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(await recorder.CutAsync(TimeSpan.FromSeconds(10)));
        await WaitUntilAsync(() => factory.Processes.Count == 2);

        // 第二段已經錄了 15 秒（超過 MinCutAge），但第一次收檔才過 15 秒：
        // 冷卻還沒到，這次回放不該再切。
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.False(await recorder.CutAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, factory.Processes[1].QuitRequestCount);
        Assert.Equal(2, factory.Processes.Count);

        // 冷卻過後才允許再收一次。
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.True(await recorder.CutAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, factory.Processes[1].QuitRequestCount);
    }

    /// <summary>
    /// 沒有在錄影時要求收檔必須立刻回報「沒收到」，不能讓回放視窗等滿逾時。
    /// 排程與監看牆兩條路徑都會對「可能沒在錄」的頻道問一次，這是常態而不是例外。
    /// </summary>
    [Fact]
    public async Task 沒有在錄影時收檔會立刻回報沒有收到()
    {
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty);

        var stopwatch = Stopwatch.StartNew();
        Assert.False(await recorder.CutAsync(TimeSpan.FromSeconds(10)));

        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(1),
            $"沒在錄時收檔等了 {stopwatch.Elapsed.TotalSeconds:F1} 秒，回放視窗會被拖住。");
        Assert.Empty(factory.Processes);
    }

    /// <summary>
    /// 錄不到五秒的段不為了一次回放而截斷：截斷只會在索引留下一段長度趨近 0 的錄影
    /// （時間軸上幾乎點不到，卻多一列索引、多一個檔案），而操作員連按兩次回放時
    /// 本來也沒有新內容可看。
    ///
    /// 這裡故意用固定的 4 秒而不是 <see cref="SegmentRecorder.MinCutAge"/> 推算：
    /// 用常數推算的測試會跟著常數一起改壞，永遠都是綠的。
    /// </summary>
    [Fact]
    public async Task 錄不到五秒的段不會為了回放被截斷()
    {
        var clock = new ManualClock();
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        await using var recorder = new SegmentRecorder(_segments, factory, _ => string.Empty, clock: () => clock.Now);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count == 1);

        clock.Advance(TimeSpan.FromSeconds(4));

        Assert.False(await recorder.CutAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, factory.Processes[0].QuitRequestCount);
        Assert.True(recorder.IsRecording);
    }

    /// <summary>
    /// ffmpeg 不理會收尾請求時，收檔要在逾時後回報失敗而不是無限等：
    /// 一台卡住的攝影機不能讓「按回放」變成等半分鐘。停止錄影仍要能正常收掉它。
    /// </summary>
    [Fact]
    public async Task 收檔逾時會回報失敗而不是卡住回放()
    {
        var clock = new ManualClock();
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            clock: () => clock.Now,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(200));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        await WaitUntilAsync(() => factory.Processes.Count == 1);
        factory.Processes[0].IgnoreQuit = true;
        clock.Advance(TimeSpan.FromSeconds(30));

        var stopwatch = Stopwatch.StartNew();
        Assert.False(await recorder.CutAsync(TimeSpan.FromMilliseconds(250)));
        Assert.InRange(stopwatch.ElapsedMilliseconds, 200, 5000);

        // 收尾請求被忽略之後，停止錄影仍必須收得掉（關程式不能卡在這裡）。
        factory.Processes[0].IgnoreQuit = false;
        await recorder.StopAsync();
    }

    /// <summary>
    /// 錄影機被收掉時必須解除停滯——它永遠不會再成功錄出任何東西。
    /// </summary>
    /// <remarks>
    /// 現場症狀：畫面完全正常，格位下方的色條卻一直紅著。原因是
    /// <see cref="SegmentRecorder.RecordingResumed"/> 原本只在「整段成功錄完」時才發，
    /// 而停止錄影／品質協調換串流／關閉程式都是「收掉錄影機」——那之後不會再有任何成功紀錄，
    /// 於是紅線活得比它所描述的那個故障還久。清除訊號因此必須在迴圈結束時發。
    /// </remarks>
    [Fact]
    public async Task 錄影機被收掉時會解除停滯()
    {
        // 每一次都失敗，且重試延遲壓到 20ms：3 次失敗就會達到停滯門檻。
        var factory = new FakeProcessFactory((_, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: 1, stderr: "Connection refused");
            process.ProduceAndExit();
            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            retryDelay: _ => TimeSpan.FromMilliseconds(20));

        var stalls = 0;
        var resumed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.RecordingStalled += (_, _) => Interlocked.Increment(ref stalls);
        recorder.RecordingResumed += (_, id) => resumed.TrySetResult(id);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        await WaitUntilAsync(() => Volatile.Read(ref stalls) >= 1, TimeSpan.FromSeconds(15));

        // 收掉錄影機。之後它不會再有任何成功紀錄，所以解除訊號只能在這裡發。
        await recorder.StopAsync();

        var channelId = await resumed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(_channelId, channelId);
    }

    /// <summary>
    /// 停滯之後成功錄回一段也要解除停滯（不是只有「被收掉」才解除）。
    /// </summary>
    [Fact]
    public async Task 停滯後成功錄回一段會解除停滯()
    {
        // 前三次失敗（達到停滯門檻），第四次成功收尾。
        var factory = new FakeProcessFactory((index, psi) =>
        {
            var process = new FakeProcess(psi, exitCode: index < 3 ? 1 : 0, stderr: "Connection refused");
            process.ProduceAndExit();
            return process;
        });

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            retryDelay: _ => TimeSpan.FromMilliseconds(20));

        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        recorder.RecordingStalled += (_, _) => stalled.TrySetResult();
        recorder.RecordingResumed += (_, id) => resumed.TrySetResult(id);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        await stalled.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(_channelId, await resumed.Task.WaitAsync(TimeSpan.FromSeconds(15)));
    }

    /// <summary>
    /// 暫存檔還在就代表改名根本沒成功（最常見的原因是目的地撞名），正式檔是<b>別人</b>的段；
    /// 這時候把它的資訊抄進這一列，就是把 A 台的錄影記到 B 台名下。
    ///
    /// 證據錯置比看不到更糟：回放會指著錯的攝影機，而索引上看不出任何異狀。
    /// </summary>
    [Fact]
    public void 暫存檔還在時不會把撞名的正式檔收進索引()
    {
        var t = new DateTime(2026, 4, 5, 10, 0, 0, DateTimeKind.Utc);
        var finalPath = Path.Combine(_recordingsRoot, "seg-100500000.mp4");
        var tmpPath = finalPath + ".tmp";
        File.WriteAllBytes(finalPath, Encoding.UTF8.GetBytes("別人的段"));
        File.WriteAllBytes(tmpPath, Encoding.UTF8.GetBytes("自己的段"));
        var id = _segments.BeginSegment(_channelId, "main", finalPath, t);

        Assert.False(SegmentRecorder.TryCompleteMovedSegment(_segments, id, finalPath, tmpPath, t));

        Assert.Equal(SegmentStatus.Temporary, Assert.IsType<SegmentRecord>(_segments.Get(id)).Status);
    }

    // ===== 開錄前的音訊決策（探測失敗不能讓整台攝影機停止錄影）=====

    /// <summary>
    /// 錄影前的音訊探測逾時必須比一般探測寬：攝影機的 RTSP DESCRIBE 不保證在 10 秒內回來。
    ///
    /// <para>
    /// 現場症狀：某台 VIVOTEK IP9167-HP（1080p、公網）即時監看完全正常，錄影卻一段都沒有，
    /// 稽核只寫著「ffprobe 探測逾時（10 秒）」。實測同一支攝影機的 DESCRIBE 要
    /// 19.1／29.3／46.7／24.2 秒，而錄影走的 <see cref="StreamProbe.DefaultTimeout"/> 是 10 秒、
    /// 即時監看走的 <c>RtspClient.ProbeTimeout</c> 是 60 秒——差別就在這裡。把這個值改回
    /// 預設，症狀會一模一樣地回來：畫面正常、錄影全空、日誌只有探測逾時。
    /// </para>
    /// </summary>
    [Fact]
    public void 錄影音訊探測的逾時比一般探測寬()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), SegmentRecorder.AudioProbeTimeout);
        Assert.True(
            SegmentRecorder.AudioProbeTimeout > StreamProbe.DefaultTimeout,
            "錄影探測若沿用一般探測的 10 秒，慢速攝影機會永遠開不了錄");
    }

    /// <summary>
    /// 探測擲出逾時時仍要回傳 AAC 轉碼參數，而不是空字串——空字串等於「這台沒有音軌」，
    /// 猜錯就是這支攝影機從此沒有聲音。
    /// </summary>
    [Fact]
    public void 音訊探測失敗時退回AAC而不是當成沒有音軌()
    {
        var args = SegmentRecorder.AudioEncoderArgsFor(
            RtspUrl,
            _ => throw new TimeoutException("ffprobe 探測逾時"));

        Assert.Equal(SegmentRecorder.FallbackAudioEncoderArgs, args);
        Assert.Contains("-c:a", args);
        Assert.Contains("aac", args);
    }

    /// <summary>
    /// 探測得到「真的有音軌」時不能把它當成沒有音軌（靜音也是資料遺失）；
    /// G.711 這類進不了 MP4 的編碼則必須轉 AAC，不能 copy。
    /// </summary>
    [Fact]
    public void 音訊決策會依探測到的編碼選擇copy或轉碼()
    {
        static StreamProbeInfo Info(string? audio) => new(1920, 1080, "h264", audio);

        Assert.Equal(string.Empty, SegmentRecorder.AudioEncoderArgsFor(RtspUrl, _ => Info(null)));
        Assert.Equal("-c:a copy", SegmentRecorder.AudioEncoderArgsFor(RtspUrl, _ => Info("aac")));
        Assert.Equal(
            SegmentRecorder.FallbackAudioEncoderArgs,
            SegmentRecorder.AudioEncoderArgsFor(RtspUrl, _ => Info("pcm_mulaw")));
    }

    /// <summary>
    /// 端到端：探測失敗（逾時）時錄影仍要真的開得起來，而且 ffmpeg 命令列帶著 AAC 參數。
    ///
    /// <para>
    /// 這一條刻意走真正的 <see cref="SegmentRecorder"/> 錄影迴圈，因為要釘住的是「決策失敗
    /// 不會中斷開錄」——只測純函式會漏掉呼叫端把例外吞掉、或把空字串當成 fatal 的寫法。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 音訊探測逾時仍會以AAC轉碼開始錄影()
    {
        var factory = new FakeProcessFactory(FirstCompletesThenPending);
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            url => SegmentRecorder.AudioEncoderArgsFor(
                url,
                _ => throw new TimeoutException("ffprobe 探測逾時（10 秒）")),
            gracefulStopTimeout: TimeSpan.FromMilliseconds(200));
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);

        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(_channelId, segment.ChannelId);

        await recorder.StopAsync();

        var args = factory.Processes[0].StartInfo.ArgumentList;
        Assert.Contains("0:a:0?", args);
        Assert.Equal("aac", ValueAfter(args, "-c:a"));
    }

    /// <summary>可推進的時鐘：分段長度、結束時間與 <see cref="SegmentRecorder.MinCutAge"/> 都由它決定。</summary>
    private sealed class ManualClock
    {
        private long _ticks = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks;

        public DateTime Now => new(Interlocked.Read(ref _ticks), DateTimeKind.Utc);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    /// <summary>第一、第二段立即成功收尾；之後的行程停住，直到被停止或取消。</summary>
    private static FakeProcess FirstTwoCompleteThenPending(int index, ProcessStartInfo psi)
    {
        var process = new FakeProcess(psi, exitCode: 0);
        if (index < 2)
        {
            process.ProduceAndExit();
        }

        return process;
    }

    // ===== 區段牆鐘上限（串流停滯時仍要換段）=====

    /// <summary>
    /// ffmpeg 自己不會結束時，這一段必須被<b>牆鐘上限</b>切斷，而且仍然要以 final 落地。
    ///
    /// <para>
    /// 這正是 2026-12-02 09:17Z 的現場：24 個錄影 ffmpeg 卡了 9 小時以上（攝影機01/02/05…
    /// 全部停在 <c>seg-0917xxxxx.mp4</c>），索引最後一筆 <c>final</c> 停在 09:15:40，
    /// 之後完全沒有新錄影——QCC 回放「今天」自然什麼都看不到。
    /// </para>
    /// <para>
    /// 成因是 <c>-t</c> 數的是<b>輸出時長</b>：RTSP 停滯時收不到新畫面，輸出時長不再前進，
    /// <c>-t</c> 就永遠不會到，迴圈也就永遠不會開下一段。這裡把寬限縮到 300ms 驗證
    /// 「到點 → 送 q → 這一段仍是 final → 開下一段」整條路徑。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 串流停滯時區段會被牆鐘上限切斷並開下一段()
    {
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory((_, psi) => new FakeProcess(psi, exitCode: 0));
        await using var recorder = new SegmentRecorder(
            _segments,
            factory,
            _ => string.Empty,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(500),
            segmentOverrunGrace: TimeSpan.FromMilliseconds(300));
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", segmentSeconds: 1);

        // 這一段永遠不會自己結束：上限（1s + 300ms）到點後必須送 q 收尾。
        var segment = await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(SegmentStatus.Final, segment.Status);
        Assert.Equal(1, factory.Processes[0].QuitRequestCount);
        Assert.Equal(0, factory.Processes[0].KillCount);

        // 而且迴圈要繼續：第二段已經被叫起來了（不是卡在原地等一個永遠不結束的行程）。
        await WaitUntilAsync(() => factory.Processes.Count >= 2, TimeSpan.FromSeconds(10));

        await recorder.StopAsync();
    }

    private (SegmentRecorder Recorder, FakeProcessFactory Factory, Task<SegmentRecord> First) BeginFirstSegment(
        Func<int, ProcessStartInfo, FakeProcess> make,
        Func<string, string>? audioProbe = null,
        Func<DateTime>? clock = null)
    {
        var completed = new TaskCompletionSource<SegmentRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = new FakeProcessFactory(make);
        var recorder = new SegmentRecorder(_segments, factory, audioProbe ?? (_ => string.Empty), clock: clock);
        recorder.SegmentCompleted += (_, segment) => completed.TrySetResult(segment);
        _ = recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", SegmentSeconds);
        return (recorder, factory, completed.Task);
    }

    /// <summary>第一段立即成功收尾；之後的行程停住，直到被停止或取消。</summary>
    private static FakeProcess FirstCompletesThenPending(int index, ProcessStartInfo psi)
    {
        var process = new FakeProcess(psi, exitCode: 0);
        if (index == 0)
        {
            process.ProduceAndExit();
        }

        return process;
    }

    private static string? ValueAfter(IList<string> args, string flag)
    {
        var index = args.IndexOf(flag);
        return index >= 0 && index + 1 < args.Count ? args[index + 1] : null;
    }

    private static string Sha256Of(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("等待條件成立逾時。");
            }

            await Task.Delay(20);
        }
    }

    private sealed class FakeProcessFactory : IProcessFactory
    {
        private readonly Func<int, ProcessStartInfo, FakeProcess> _make;

        public FakeProcessFactory(Func<int, ProcessStartInfo, FakeProcess> make) => _make = make;

        public List<FakeProcess> Processes { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
        {
            var process = _make(Processes.Count, startInfo);
            Processes.Add(process);
            return process;
        }
    }

    private sealed class FakeProcess : IProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _outputPath;
        private readonly FakeProgressStream _stdout = new();

        public FakeProcess(ProcessStartInfo startInfo, int exitCode, string stderr = "")
        {
            StartInfo = startInfo;
            _outputPath = startInfo.ArgumentList[^1];
            Output = Encoding.UTF8.GetBytes($"fake-mp4-{Guid.NewGuid():N}");
            ExitCode = exitCode;
            StandardError = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)));

            // stdout 是「邊寫邊讀」的串流：`-progress` 的觀察是「影格出現的時刻」，
            // 預先寫好再讀的 MemoryStream 測不出「還沒有影格」與「N 秒後才有影格」的差別。
            StandardOutput = new StreamReader(_stdout);
        }

        public ProcessStartInfo StartInfo { get; }

        /// <summary>這個假行程會寫出的暫存檔路徑（<c>seg-*.mp4.tmp</c>）。</summary>
        public string OutputPath => _outputPath;

        public byte[] Output { get; }

        public StreamReader StandardOutput { get; }

        public StreamReader StandardError { get; }

        /// <summary>模擬 ffmpeg 把一個 <c>-progress</c> 區塊寫到 stdout。</summary>
        public void EmitProgress(string text) => _stdout.Write(text);

        private void CloseStdout() => _stdout.Complete();

        public bool HasExited { get; private set; }

        public int ExitCode { get; }

        public int KillCount { get; private set; }

        /// <summary>
        /// 送出收尾請求（<c>q</c>）的次數。停止錄影必須「請它收尾」而不是直接砍掉，
        /// 因為硬砍會留下 <c>seg-*.mp4.tmp</c>——那正是要修的症狀。
        /// </summary>
        public int QuitRequestCount { get; private set; }

        /// <summary>模擬「ffmpeg 不理會收尾請求」（卡在攝影機或慢磁碟），用來驗證逾時兜底。</summary>
        public bool IgnoreQuit { get; set; }

        /// <summary>模擬 ffmpeg 寫出（部分）檔案後結束；失敗情境也會留下暫存檔供驗證刪除。</summary>
        public void ProduceAndExit()
        {
            File.WriteAllBytes(_outputPath, Output);
            HasExited = true;
            CloseStdout();
            _exited.TrySetResult();
        }

        /// <summary>
        /// 模擬「已經開始寫檔但還沒結束」。被硬砍的 ffmpeg 就是這個樣子：暫存檔裡有半截影片，
        /// 尾端缺一個 fragment。這種檔案改名成正式檔會變成「看得到、播到一半卡住」。
        /// </summary>
        public void WritePartialOutput() => File.WriteAllBytes(_outputPath, Output);

        public async Task WaitForExitAsync(CancellationToken cancellationToken = default)
            => await _exited.Task.WaitAsync(cancellationToken);

        /// <summary>
        /// 模擬 ffmpeg 收到 <c>q</c>：把這段寫完（fragment＋trailer）再以退出碼 0 結束。
        ///
        /// 已經結束的行程不再寫檔：真的 ffmpeg 不會在結束後冒出檔案，而測試裡的
        /// <see cref="Kill"/> 之後若再寫一次檔，就會把「已刪掉的暫存檔」復活，
        /// 讓「強制結束不留半截正式檔」的斷言失去意義。
        /// </summary>
        public void RequestQuit()
        {
            QuitRequestCount++;
            if (IgnoreQuit || HasExited)
            {
                return;
            }

            ProduceAndExit();
        }

        public void Kill()
        {
            KillCount++;
            HasExited = true;
            CloseStdout();
            _exited.TrySetCanceled();
        }

        /// <summary>行程是否已被釋放；用來確認錄影收尾會歸還管線控制代碼。</summary>
        public bool Disposed { get; private set; }

        public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            CloseStdout();
            StandardOutput.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// 假 ffmpeg 的 stdout：可以先寫進度、之後才結束，讓「第一張影格什麼時候到」真的可測。
    ///
    /// <para>
    /// 為什麼不用 <see cref="System.IO.Pipes.AnonymousPipeServerStream"/> 或真的行程：同一行程
    /// 裡的匿名管線共用控制代碼，關閉寫入端時讀取端一起失效，緩衝中的進度行會跟著消失
    /// （實測：假行程寫出的 <c>out_time_us</c> 一行都沒讀到，段被記成「Pipe is broken」）。
    /// 這裡只做「有資料就回、沒有就等」兩件事，關閉＝EOF，與真的 ffmpeg 結束時的形狀相同。
    /// </para>
    /// </summary>
    private sealed class FakeProgressStream : Stream
    {
        private readonly object _gate = new();
        private readonly Queue<byte> _pending = new();
        private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _completed;

        public void Write(string text)
        {
            TaskCompletionSource signal;
            lock (_gate)
            {
                foreach (var b in Encoding.UTF8.GetBytes(text))
                {
                    _pending.Enqueue(b);
                }

                signal = _signal;
            }

            signal.TrySetResult();
        }

        /// <summary>模擬行程結束：讀到緩衝用完之後回 EOF。</summary>
        public void Complete()
        {
            TaskCompletionSource signal;
            lock (_gate)
            {
                _completed = true;
                signal = _signal;
            }

            signal.TrySetResult();
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (true)
            {
                Task wait;
                lock (_gate)
                {
                    if (_pending.Count > 0)
                    {
                        var read = 0;
                        while (read < buffer.Length && _pending.Count > 0)
                        {
                            buffer.Span[read++] = _pending.Dequeue();
                        }

                        return read;
                    }

                    if (_completed)
                    {
                        return 0;
                    }

                    wait = _signal.Task;
                }

                await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            // 讀取端還掛在那裡時關閉：先讓它看到 EOF，否則收尾會等滿逾時。
            Complete();
            base.Dispose(disposing);
        }
    }
}
