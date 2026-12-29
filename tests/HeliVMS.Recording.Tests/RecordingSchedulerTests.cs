using System.Security.Cryptography;
using HeliVMS.Licensing;
using HeliVMS.Licensing.Crypto;
using HeliVMS.Recording;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 排程錄影的啟停決策。這些規則以前沒有任何測試能碰到：
/// <see cref="RecordingScheduler.ReconcileAsync"/> 會直接 <c>new SegmentRecorder</c>()
/// 並啟動 ffmpeg，於是「該不該開錄」只能在真的開了錄影機之後才看得到。
///
/// 這裡用假的錄影工作單元（<see cref="FakeSegmentRecorder"/>）驅動排程，
/// 規則本身被驗證，不需要攝影機、不需要 RTSP、也不需要 ffmpeg。
/// 真正的錄影行程封裝（<see cref="SegmentRecorder"/>）要靠 integration 測試，那是另一層問題。
///
/// 注意：排程的啟停狀態存在 <c>RecordingScheduler._active</c>，是<b>實例狀態</b>。
/// 因此同一組 arrange/act 必須用同一個排程實例走完，不能每次呼叫
/// <c>ReconcileAsync</c> 都新建一個——否則第二個實例的 <c>_active</c> 是空的，
/// 測試會測到一個不存在於正式程式的情境。
///
/// 決策規則本身在 <c>RecordingIntentTests</c>，這裡只驗「規則有沒有真的被執行」。
/// 兩邊都要有：規則寫對但沒接上，跟規則沒寫，是同樣嚴重的失效。
/// </summary>
public sealed class RecordingSchedulerTests : IDisposable
{
    // 測試金鑰對：注入對應的 LicenseManager，故不需動 EmbeddedPublicKey。
    private static readonly RSA TestKey = RSA.Create(2048);
    private static readonly string TestPublicPem = RsaPem.ToPublicPem(TestKey);

    private readonly string _dbPath;
    private readonly string _recordingsRoot;
    private readonly SqliteStore _store;
    private readonly LicenseService _license;
    private readonly ChannelRepository _channels;
    private readonly RecordingScheduleRepository _schedules;
    private readonly List<FakeSegmentRecorder> _started = [];

    public RecordingSchedulerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-sched-{Guid.NewGuid():N}.db");
        _recordingsRoot = Path.Combine(Path.GetTempPath(), $"helivms-sched-rec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_recordingsRoot);
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _license = new LicenseService(_store, new LicenseManager(TestPublicPem));
        _channels = new ChannelRepository(_store);
        _schedules = new RecordingScheduleRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();

        // 與其他測試類別同一條規則：暫存檔清不掉不影響測試結果。
        //
        // 這裡特別容易踩到：計時器回呼是 async void（OnTick），Timer.Dispose 不會等
        // 已經在跑的那一輪結束，它可能還在用這條連線寫庫；SqliteStore 關閉時正有一筆
        // 查詢在別的執行緒上，檔案句柄就會晚一點才放掉，File.Delete 於是丟
        // IOException「being used by another process」。排程本身的行為已經在測試裡
        // 驗證過了，清理失敗不該讓整個測試類別紅掉（負載高時尤其明顯）。
        try
        {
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
        catch (IOException)
        {
            // 暫存目錄清不掉不影響測試結果。
        }
    }

    /// <summary>
    /// 回放前要求收檔：排程正在錄的每一台都要被問到。
    ///
    /// 排程與監看牆是兩條獨立的錄影路徑（排程會跳過已被監看畫面錄影的頻道），
    /// 只問一邊的結果是「同一顆按鈕，因為鏡頭剛好在牆上而看到不同長度的錄影」。
    /// </summary>
    [Fact]
    public async Task 回放前收檔會問到排程正在錄的每一台()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);
        AddChannel("車道 2", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        Assert.Equal(2, _started.Count);
        foreach (var recorder in _started)
        {
            recorder.CutResult = true;
        }

        var timeout = TimeSpan.FromSeconds(3);
        Assert.Equal(2, await scheduler.CutActiveAsync(null, timeout));

        Assert.All(_started, recorder =>
        {
            Assert.Equal(1, recorder.CutCount);
            Assert.Equal(timeout, recorder.LastCutTimeout);
        });
    }

    /// <summary>
    /// 指定頻道收檔時不能動到其他台：回放只關心它要看的那一台，
    /// 順手截斷全部頻道的錄影會讓其他操作員的時間軸多出一堆短段。
    /// </summary>
    [Fact]
    public async Task 指定頻道收檔不會動到其他台的錄影()
    {
        ApplyLicense(cameras: 32);
        var untouched = AddChannel("車道 1", RecordingMode.Always);
        var target = AddChannel("車道 2", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        foreach (var recorder in _started)
        {
            recorder.CutResult = true;
        }

        Assert.Equal(1, await scheduler.CutActiveAsync(target, TimeSpan.FromSeconds(3)));
        Assert.Equal(0, _started.Single(r => r.ChannelId == untouched).CutCount);
        Assert.Equal(1, _started.Single(r => r.ChannelId == target).CutCount);
    }

    /// <summary>
    /// 多台收檔必須並行：逐台等會變成「台數 × 每台收尾時間」，32 台就是半分鐘，
    /// 而這段時間回放視窗是空的。這裡讓兩台的收檔互相等待對方已經開始，
    /// 序列化的實作會在第一台等到逾時，收到 0 段。
    /// </summary>
    [Fact]
    public async Task 多台收檔是並行進行的()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);
        AddChannel("車道 2", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var entered = 0;
        var bothEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var recorder in _started)
        {
            recorder.CutResult = true;
            recorder.OnCutAsync = async () =>
            {
                if (Interlocked.Increment(ref entered) == 2)
                {
                    bothEntered.TrySetResult();
                }

                await bothEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            };
        }

        Assert.Equal(2, await scheduler.CutActiveAsync(null, TimeSpan.FromSeconds(5)));
        Assert.Equal(2, Volatile.Read(ref entered));
    }

    /// <summary>
    /// 排程沒有在錄的頻道回報 0 段而不是擲例外；呼叫端（回放視窗）靠這個數字決定要不要重讀索引。
    /// </summary>
    [Fact]
    public async Task 排程沒有在錄影時收檔回報零段()
    {
        using var scheduler = NewScheduler();

        Assert.Equal(0, await scheduler.CutActiveAsync(null, TimeSpan.FromSeconds(1)));
        Assert.Equal(0, await scheduler.CutActiveAsync(12345, TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// 排程不得對「監看畫面已經在錄」的頻道再開一台錄影機。
    ///
    /// 現場症狀：同一頻道兩個 ffmpeg 行程搶同一批區段檔——磁碟用量翻倍、
    /// 區段互相覆蓋、索引與磁碟上的實際檔案對不上，而且沒有任何錯誤或例外。
    /// 這是排程最容易犯、又最難從畫面上看出來的錯。
    /// </summary>
    [Fact]
    public async Task 監看中已在錄影的頻道不會被排程再開一台錄影機()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1");
        AddSchedule(channel, ActiveNow());
        var busy = new HashSet<int> { channel };

        using var scheduler = NewScheduler(isCellRecording: busy.Contains);
        await scheduler.ReconcileAsync();

        Assert.Empty(_started);
    }

    /// <summary>
    /// 全時模式的頻道必須真的被開錄，就算完全沒有排程。
    ///
    /// 這是「長期監控錄影」最直接的失效：<c>recording_mode</c> 的預設值是 Always，
    /// 設定頁預設也顯示「全時」，但排程器從來不讀這個欄位。
    /// 現場症狀是操作員看著畫面上的「全時」以為在錄影，實際上一段都沒有——
    /// 沒有錯誤、沒有警告、log 乾淨，等到他要調閱影像時才發現。
    /// 這裡守的是「規則有沒有真的接上執行」，規則本身的細節在 RecordingIntentTests。
    /// </summary>
    [Fact]
    public async Task 全時模式的頻道不需要排程就會被排程器開錄()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal(channel, recorder.ChannelId);
        Assert.Contains(channel, scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 全時頻道被停用後，排程要真的把錄影機收掉。
    ///
    /// 只驗證「會開」不夠：開了卻停不掉，操作員按了停用，磁碟照樣被吃滿，
    /// 而且畫面顯示已經停用、實際上沒有——比不開更難查。
    /// </summary>
    [Fact]
    public async Task 全時頻道被停用後排程會停止錄影()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        var recorder = Assert.Single(_started);
        Assert.False(recorder.Stopped);

        DisableChannel(channel);
        await scheduler.ReconcileAsync();

        Assert.True(recorder.Stopped);
        Assert.True(recorder.Disposed);
        Assert.Empty(scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 全時模式的開錄要寫下 always 這個來源，不能混在 schedule 裡。
    ///
    /// 出事要追的是「誰開的」：使用者自己設的全時，和排程把它拉起來的，
    /// 該走的處理完全不同。混成同一個標籤，這個問題就永遠查不出來。
    /// </summary>
    [Fact]
    public async Task 全時模式開錄寫下always而非schedule來源()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var starts = RecordingAudits("recording.start");
        var entry = Assert.Single(starts);
        Assert.Contains($"source={RecordingGateSources.Always}", entry.Detail ?? string.Empty);
    }

    /// <summary>
    /// 排程要把「錄影分段長度」設定真的傳給錄影機，而不是沿用寫死的秒數。
    ///
    /// 分段長度決定檔數：設定頁寫入後若排程仍固定某個值，操作員把值改成別的也不會有任何效果，
    /// 磁碟上照樣一天數千個檔，而畫面上一切正常。
    /// </summary>
    [Fact]
    public async Task 排程會把設定的分段長度傳給錄影機()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);
        new SettingsRepository(_store).Set(
            RecordingSegmentPolicy.SettingKey,
            42.ToString(System.Globalization.CultureInfo.InvariantCulture));

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal(42, recorder.SegmentSeconds);
    }

    /// <summary>
    /// 未設定分段長度時，排程要採用政策預設值，而不是任何寫死的舊值。
    /// </summary>
    [Fact]
    public async Task 未設定分段長度時排程採用政策預設()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal(RecordingSegmentPolicy.DefaultSeconds, recorder.SegmentSeconds);
    }

    /// <summary>排程模式的開錄要寫下 schedule，與全時區隔開。</summary>
    [Fact]
    public async Task 排程模式開錄寫下schedule來源()
    {
        ApplyLicense(cameras: 32);
        AddSchedule(AddChannel("車道 1"), ActiveNow());

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var entry = Assert.Single(RecordingAudits("recording.start"));
        Assert.Contains($"source={RecordingGateSources.Schedule}", entry.Detail ?? string.Empty);
    }

    /// <summary>停錄也要留下紀錄，否則查不到「這台攝影機最後一次有錄影是什麼時候」。</summary>
    [Fact]
    public async Task 停止錄影會寫下稽核()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        DisableChannel(channel);
        await scheduler.ReconcileAsync();

        Assert.Single(RecordingAudits("recording.stop"));
    }

    /// <summary>
    /// 稽核記錄不得含 RTSP 帳密。
    ///
    /// 稽核查詢會顯示在稽核視窗、也能經 API 讀取與匯出，所以寫進去等於把憑證散播到
    /// 每一份稽核備份。診斷上只需要知道「連的是哪一台」，主機與路徑足以回推問題，
    /// 帳密沒有任何診斷價值。
    /// </summary>
    [Fact]
    public async Task 稽核記錄不會寫出串流帳密()
    {
        ApplyLicense(cameras: 32);
        var channelId = _channels.Add(
            "車道 1",
            "rtsp://operator:s3cr3t@cam-7.example.invalid:554/live",
            recordingMode: RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var detail = Assert.Single(RecordingAudits("recording.start")).Detail ?? string.Empty;
        Assert.DoesNotContain("s3cr3t", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("operator", detail, StringComparison.Ordinal);
        // 遮罩之後仍要留得住足以回推問題的主機。
        Assert.Contains("cam-7.example.invalid", detail, StringComparison.Ordinal);
        Assert.Equal(channelId, Assert.Single(RecordingAudits("recording.start")).TargetId);
    }

    /// <summary>
    /// 錄影機連續錄不成時要留下稽核。
    ///
    /// 這是「攝影機離線但系統看起來正常」的唯一出路：ffmpeg 連不上時錄影迴圈
    /// 仍在跑（IsRecording 為 true）、稽核也已寫過 recording.start，
    /// 磁碟上卻沒有檔案。沒有這筆紀錄，無人值守的現場可以離線好幾天沒人發現。
    /// </summary>
    [Fact]
    public async Task 錄影連續失敗會寫下停滯稽核()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        _started[0].SimulateStall(failures: 3);

        var entry = Assert.Single(RecordingAudits("recording.stalled"));
        Assert.Contains("failures=3", entry.Detail ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// 停滯稽核不得帶出串流帳密。
    ///
    /// ffmpeg 的 stderr 幾乎一定包含
    /// <c>Input #0, rtsp, from 'rtsp://user:pass@host/...'</c>，
    /// 那是整段文字而不是合法 URI，只能用 RedactText 逐段取代。
    /// 稽核會被匯出，所以這裡漏一次就是憑證外洩一次。
    /// </summary>
    [Fact]
    public async Task 停滯稽核會遮蔽ffmpeg輸出裡的帳密()
    {
        ApplyLicense(cameras: 32);
        _channels.Add(
            "車道 1",
            "rtsp://operator:s3cr3t@cam-7.example.invalid/live",
            recordingMode: RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        _started[0].SimulateStall(
            failures: 3,
            ffError: "Input #0, rtsp, from 'rtsp://operator:s3cr3t@cam-7.example.invalid/live': Invalid data");

        var detail = Assert.Single(RecordingAudits("recording.stalled")).Detail ?? string.Empty;
        Assert.DoesNotContain("s3cr3t", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("operator", detail, StringComparison.Ordinal);
        Assert.Contains("cam-7.example.invalid", detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// 啟動 ffmpeg 失敗時的例外訊息裡會帶著完整命令行參數，其中就有含帳密的 RTSP URL。
    /// 稽核會被匯出，所以這裡漏一次就是憑證外洩一次。
    /// </summary>
    [Fact]
    public async Task 停滯稽核會遮蔽啟動例外裡的帳密()
    {
        ApplyLicense(cameras: 32);
        _channels.Add(
            "車道 1",
            "rtsp://operator:s3cr3t@cam-7.example.invalid/live",
            recordingMode: RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        _started[0].SimulateStall(
            failures: 3,
            failure: "System.ComponentModel.Win32Exception: 找不到指定的檔案"
                + "\n命令列: ffmpeg -rtsp_transport tcp -i rtsp://operator:s3cr3t@cam-7.example.invalid/live ...");

        var detail = Assert.Single(RecordingAudits("recording.stalled")).Detail ?? string.Empty;
        Assert.DoesNotContain("s3cr3t", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("operator", detail, StringComparison.Ordinal);
        Assert.Contains("cam-7.example.invalid", detail, StringComparison.Ordinal);
    }

    /// <summary>停止錄影後就不能再收到事件，否則已釋放的錄影機會被排程器一直引用。</summary>
    [Fact]
    public async Task 停止錄影後不再收到停滯事件()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        DisableChannel(channel);
        await scheduler.ReconcileAsync();

        var recorder = _started[0];
        recorder.SimulateStall(failures: 5);

        Assert.Empty(RecordingAudits("recording.stalled"));
    }

    private IReadOnlyList<AuditLogEntry> RecordingAudits(string action)
        => new AuditLogRepository(_store).List(new AuditLogQuery
        {
            Category = AuditCategories.Recording,
            Action = action,
            FromUtc = DateTime.UtcNow.AddHours(-1),
            ToUtc = DateTime.UtcNow.AddHours(1),
        });

    /// <summary>時段命中且沒有別人正在錄，就該開錄。</summary>
    [Fact]
    public async Task 時段命中時排程會啟動錄影()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1");
        AddSchedule(channel, ActiveNow());

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal(channel, recorder.ChannelId);
        Assert.Equal("rtsp://example.invalid/live", recorder.RtspUrl);
        Assert.False(recorder.Stopped);
        Assert.Contains(channel, scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 沒有匯入授權時排程不得啟動錄影。
    ///
    /// 排程是遠端可寫入的路徑（POST /api/recording/schedules），
    /// 閘門漏掉等於有人能從網路開免費錄影。
    /// </summary>
    [Fact]
    public async Task 沒有授權時排程不啟動錄影()
    {
        var channel = AddChannel("車道 1");
        AddSchedule(channel, ActiveNow());

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        Assert.Empty(_started);
    }

    /// <summary>
    /// 額度用完時排程不得啟動錄影，且事件中心要留得下痕跡。
    ///
    /// 閘門是以「頻道 ID 是否超過授權路數」判定（見 <c>LicenseService.CheckRecording</c>），
    /// 所以這裡給 1 路授權卻對第 2 個頻道排程。
    ///
    /// 只擋不報的話，操作員只會看到「排程沒生效」，不會知道是額度用完了。
    /// </summary>
    [Fact]
    public async Task 額度用盡時排程不啟動錄影且寫下事件()
    {
        ApplyLicense(cameras: 1);
        AddChannel("車道 1");
        var overQuota = AddChannel("車道 2");
        AddSchedule(overQuota, ActiveNow());

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        Assert.Empty(_started);
        var limitEvents = new AlarmEventRepository(_store).ListByQuery(new AlarmEventRepository.QueryArgs
        {
            ChannelId = overQuota,
            EventType = "license_limit",
            // 查詢預設的 FromUtc/ToUtc 是 DateTime.MinValue，不給範圍等於查不到任何東西。
            FromUtc = DateTime.UtcNow.AddHours(-1),
            ToUtc = DateTime.UtcNow.AddHours(1),
        });
        Assert.NotEmpty(limitEvents);
    }

    /// <summary>停用的排程不該開錄——停用是操作員唯一的關閉手段。</summary>
    [Fact]
    public async Task 停用的排程不會啟動錄影()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1");
        AddSchedule(channel, ActiveNow(), enabled: false);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        Assert.Empty(_started);
    }

    /// <summary>時段外的排程不該開錄。</summary>
    [Fact]
    public async Task 時段外的排程不會啟動錄影()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1");
        AddSchedule(channel, WindowThatIsClosedRightNow());

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        Assert.Empty(_started);
    }

    /// <summary>
    /// 排程不能指向不存在的頻道。
    ///
    /// 原本以為要靠 <c>ReconcileAsync</c> 裡的 <c>TryGetValue</c> 擋，
    /// 實測發現 <c>recording_schedule</c> 有指向 <c>channels</c> 的外鍵，
    /// 在資料庫層就被擋掉了。真正保護系統的是這個外鍵，排程裡的檢查只是縱深防禦。
    /// </summary>
    [Fact]
    public void 排程不能指向不存在的頻道()
    {
        var error = Assert.Throws<SqliteException>(() => AddSchedule(channelId: 987654, ActiveNow()));

        // 19 = SQLITE_CONSTRAINT（外鍵違規）。
        Assert.Equal(19, error.SqliteErrorCode);
    }

    /// <summary>
    /// 時段結束後必須真的把錄影機停下來，否則會 24 小時錄下去——
    /// 使用者設了「只在營業時間錄影」卻發現磁碟被吃滿。
    /// </summary>
    [Fact]
    public async Task 時段結束後排程會停止錄影()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1");
        var record = AddSchedule(channel, ActiveNow());

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        var recorder = Assert.Single(_started);
        Assert.False(recorder.Stopped);

        // 同一筆排程改成已經結束的時段，排程應把錄影機收掉。
        var closed = WindowThatIsClosedRightNow();
        _schedules.Upsert(record with { StartMinute = closed.Start, EndMinute = closed.End });
        await scheduler.ReconcileAsync();

        Assert.True(recorder.Stopped);
        Assert.True(recorder.Disposed);
        Assert.Empty(scheduler.ActiveChannelIds);
    }

    /// <summary>應用程式關閉時要把所有排程錄影收乾淨，否則會留下孤兒 ffmpeg 行程。</summary>
    [Fact]
    public async Task 停止全部會停下並釋放每一台錄影機()
    {
        ApplyLicense(cameras: 32);
        foreach (var name in new[] { "車道 1", "車道 2", "車道 3" })
        {
            AddSchedule(AddChannel(name), ActiveNow());
        }

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        Assert.Equal(3, _started.Count);

        await scheduler.StopAllAsync();

        Assert.All(_started, r => Assert.True(r.Stopped));
        Assert.All(_started, r => Assert.True(r.Disposed));
        Assert.Empty(scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 停止全部必須排在進行中的調和之後：先立停止旗標、等調和閘，再收掉所有錄影機。
    ///
    /// <para>
    /// 現場症狀（2026-12-24）：Agent 停止時日誌寫「scheduler stop end」，
    /// 但同一秒有 11 個 ffmpeg 才剛被進行中的調和啟動，沒有被停止快照收到——
    /// 服務行程結束後它們變成孤兒，繼續寫 .tmp、佔攝影機連線。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 停止全部會等進行中的調和收完且不再留下晚開的錄影機()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        var startEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scheduler = NewScheduler(recorderFactory: () =>
        {
            var fake = new FakeSegmentRecorder
            {
                OnStartAsync = async () =>
                {
                    startEntered.TrySetResult();
                    await releaseStart.Task.WaitAsync(TimeSpan.FromSeconds(5));
                },
            };
            _started.Add(fake);
            return fake;
        });

        var reconcile = scheduler.ReconcileAsync();
        await startEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var stop = scheduler.StopAllAsync();

        // 停止不能繞過進行中的調和先返回：先返回就代表晚開的 ffmpeg 沒人收。
        await Task.Delay(100);
        Assert.False(stop.IsCompleted, "StopAllAsync 必須等進行中的調和結束，不能先返回。");

        releaseStart.TrySetResult();
        await reconcile.WaitAsync(TimeSpan.FromSeconds(5));
        await stop.WaitAsync(TimeSpan.FromSeconds(5));

        var recorder = Assert.Single(_started);
        Assert.True(recorder.Stopped);
        Assert.True(recorder.Disposed);
        Assert.Empty(scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 停止全部時必須「先對每一台送出收尾，再一起等」，不能一台等完再換下一台。
    ///
    /// <para>
    /// 現場症狀：16 路錄影時，每台 ffmpeg 收尾要幾百毫秒到 8 秒
    /// （見 <see cref="SegmentRecorder.DefaultGracefulStopTimeout"/>）。逐一等待讓關機等待時間等於
    /// 全部相加，主視窗等不住就被系統砍掉——而「被砍掉」正是關程式時留下
    /// <c>seg-*.mp4.tmp</c>（最後一段錄影播不出來）的原因。並行之後總時間只等於最慢的那一台。
    /// </para>
    /// <para>
    /// 這裡讓第一台的 StopAsync 只有「第二台也開始收尾」才放行：序列化實作會卡到逾時。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 停止全部會同時對所有錄影機送出收尾()
    {
        ApplyLicense(cameras: 32);
        foreach (var name in new[] { "車道 1", "車道 2" })
        {
            AddSchedule(AddChannel(name), ActiveNow());
        }

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        Assert.Equal(2, _started.Count);

        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _started[0].OnStopAsync = async () =>
        {
            firstStarted.TrySetResult();
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        };
        _started[1].OnStopAsync = () =>
        {
            secondStarted.TrySetResult();
            return Task.CompletedTask;
        };

        await scheduler.StopAllAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(firstStarted.Task.IsCompleted);
        Assert.All(_started, r => Assert.True(r.Stopped));
        Assert.All(_started, r => Assert.True(r.Disposed));
    }

    /// <summary>
    /// 排程開錄必須帶入設備憑證。
    ///
    /// 現場症狀：攝影機憑證存成 DPAPI 加密的設備欄位、頻道只存裸位址；
    /// 全時錄影若對裸位址的 ffprobe 收到 401，會連續三次失敗後發出「錄影異常」，
    /// 但同一台機器拖進方格的手動監看（走 ChannelManager 已解析的位址）畫面完全正常。
    /// 使用者看到的是「一拖進來就說錄影壞了、畫面卻好好的」。
    /// </summary>
    [Fact]
    public async Task 排程開錄會帶入設備憑證()
    {
        ApplyLicense(cameras: 8);
        var devices = new DeviceRepository(_store, new AuditLogRepository(_store));
        var deviceId = devices.Add("大門", "10.0.0.9", 554, "admin", "s3cret", "generic");
        var channelId = _channels.Add("大門", "rtsp://10.0.0.9:554/live", deviceId: deviceId);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Contains("admin:s3cret@10.0.0.9", recorder.RtspUrl);
        Assert.Contains(channelId, scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 操作員修正攝影機密碼後，下一次調和要用新憑證重開錄影。
    ///
    /// 現場症狀（2026-12-16）：服務以 LocalSystem 解不開舊 DPAPI 密文，12 路全 401；
    /// 把密碼重新封裝後，停滯重試中的錄影機仍拿著啟動時解析的舊 URL（<c>RtspUrl</c> 只在
    /// <c>StartAsync</c> 解析一次），一直 401 到服務重啟。密碼一改，排程就該收掉舊錄影機、用新 URL 重開。
    /// </summary>
    [Fact]
    public async Task 攝影機密碼變更後下一次調和會用新憑證重開錄影()
    {
        ApplyLicense(cameras: 8);
        var devices = new DeviceRepository(_store, new AuditLogRepository(_store));
        var deviceId = devices.Add("大門", "10.0.0.9", 554, "admin", "oldpass", "generic");
        var channelId = _channels.Add("大門", "rtsp://10.0.0.9:554/live", deviceId: deviceId);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        var first = Assert.Single(_started);
        Assert.Contains("admin:oldpass@10.0.0.9", first.RtspUrl);

        devices.SetRtspCredentials(deviceId, "admin", "newpass");
        await scheduler.ReconcileAsync();

        Assert.Equal(2, _started.Count);
        Assert.True(first.Stopped);
        Assert.Contains("admin:newpass@10.0.0.9", _started[1].RtspUrl);
        Assert.Contains(channelId, scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 設了總頻寬上限且主碼流需求超載時，排程要改用子碼流錄影並指向子碼流位址。
    ///
    /// 這是 §14.7 #12「跨設備協調」在排程端唯一可見的效果：錄影管線是 -c:v copy，
    /// 執行中改不了碼率，唯一能少佔頻寬的手段就是換成攝影機的低碼率子碼流。
    /// 只算了配額卻沒有換串流，等於整個治理沒有出口。
    /// </summary>
    [Fact]
    public async Task 設定頻寬上限後超載頻道會改用子碼流錄影()
    {
        ApplyLicense(cameras: 32);
        var channelId = _channels.Add(
            "車道 1",
            "rtsp://example.invalid/main",
            subRtsp: "rtsp://example.invalid/sub",
            recordingMode: RecordingMode.Always);
        new SettingsRepository(_store).Set(RecordingQualityCoordinator.BudgetSettingKey, "1000000");

        using var scheduler = NewScheduler(observedBps: _ => 5_000_000);
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal("sub", recorder.Stream);
        Assert.Equal("rtsp://example.invalid/sub", recorder.RtspUrl);
        Assert.Contains(channelId, scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 沒設上限時一律主碼流——這是預設路徑，治理功能必須是 opt-in，不得改變既有站台行為。
    /// </summary>
    [Fact]
    public async Task 未設頻寬上限時維持主碼流()
    {
        ApplyLicense(cameras: 32);
        _channels.Add(
            "車道 1",
            "rtsp://example.invalid/main",
            subRtsp: "rtsp://example.invalid/sub",
            recordingMode: RecordingMode.Always);

        using var scheduler = NewScheduler(observedBps: _ => 5_000_000);
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal("main", recorder.Stream);
        Assert.Equal("rtsp://example.invalid/main", recorder.RtspUrl);
    }

    /// <summary>設了上限但配額充足時仍用主碼流，不會無條件降級。</summary>
    [Fact]
    public async Task 上限充足時維持主碼流()
    {
        ApplyLicense(cameras: 32);
        _channels.Add(
            "車道 1",
            "rtsp://example.invalid/main",
            subRtsp: "rtsp://example.invalid/sub",
            recordingMode: RecordingMode.Always);
        new SettingsRepository(_store).Set(RecordingQualityCoordinator.BudgetSettingKey, "100000000");

        using var scheduler = NewScheduler(observedBps: _ => 5_000_000);
        await scheduler.ReconcileAsync();

        Assert.Equal("main", Assert.Single(_started).Stream);
    }

    /// <summary>沒有子碼流的頻道即使超載也不降級，維持主碼流位址。</summary>
    [Fact]
    public async Task 沒有子碼流的頻道即使超載仍用主碼流()
    {
        ApplyLicense(cameras: 32);
        _channels.Add("車道 1", "rtsp://example.invalid/main", recordingMode: RecordingMode.Always);
        new SettingsRepository(_store).Set(RecordingQualityCoordinator.BudgetSettingKey, "1000000");

        using var scheduler = NewScheduler(observedBps: _ => 5_000_000);
        await scheduler.ReconcileAsync();

        var recorder = Assert.Single(_started);
        Assert.Equal("main", recorder.Stream);
        Assert.Equal("rtsp://example.invalid/main", recorder.RtspUrl);
    }

    /// <summary>
    /// 上限是在錄影途中才設定的：既有錄影必須被切換到子碼流，而不是等它自然停掉才生效。
    ///
    /// 切換＝停掉舊錄影機、用子碼流位址重開一台（會少一小段），這是 -c:v copy 下
    /// 換串流的必然代價；不切的話操作員設了上限卻看不到任何效果。
    /// </summary>
    [Fact]
    public async Task 設定上限後既有錄影會被切換到子碼流()
    {
        ApplyLicense(cameras: 32);
        var channelId = _channels.Add(
            "車道 1",
            "rtsp://example.invalid/main",
            subRtsp: "rtsp://example.invalid/sub",
            recordingMode: RecordingMode.Always);

        using var scheduler = NewScheduler(observedBps: _ => 5_000_000);
        await scheduler.ReconcileAsync();
        Assert.Equal("main", Assert.Single(_started).Stream);

        new SettingsRepository(_store).Set(RecordingQualityCoordinator.BudgetSettingKey, "1000000");
        await scheduler.ReconcileAsync();

        Assert.True(_started[0].Stopped);
        Assert.True(_started[0].Disposed);
        var switched = _started[1];
        Assert.Equal(channelId, switched.ChannelId);
        Assert.Equal("sub", switched.Stream);
        Assert.Contains(channelId, scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 排程啟動時要把舊制 <c>ch{id}</c> 錄影資料夾搬成頻道名稱並回寫索引（M311）。
    ///
    /// <para>
    /// 搬移器本身有 Storage 層的測試，但「排程有沒有真的接上它」是另一回事：漏接的話
    /// 舊站台升級後同一路錄影會在磁碟上分成兩個目錄（舊的看得到、新錄的在另一個），
    /// 沒有任何錯誤訊息。用假錄影機（不碰 ffmpeg）＋真實檔案系統驗證這條接線。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 調和時會把舊制資料夾搬成頻道名稱並回寫索引()
    {
        ApplyLicense(cameras: 32);
        var channelId = AddChannel("前門", RecordingMode.Always);
        var segments = new SegmentRepository(_store);
        var legacyFolder = RecordingFolderNaming.LegacyName(channelId);
        var legacyPath = Path.Combine(_recordingsRoot, legacyFolder, "20260101", "seg-a.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);
        File.WriteAllText(legacyPath, "x");
        var segmentId = segments.BeginSegment(channelId, "main", legacyPath, DateTime.UtcNow.AddMinutes(-1));
        segments.CompleteSegment(segmentId, DateTime.UtcNow, 1, 15, new string('a', 64));

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        var expected = Path.Combine(_recordingsRoot, "前門", "20260101", "seg-a.mp4");
        Assert.True(File.Exists(expected));
        Assert.False(Directory.Exists(Path.Combine(_recordingsRoot, legacyFolder)));
        Assert.Equal(expected, segments.Get(segmentId)!.FilePath);
    }

    /// <summary>
    /// 排程調和必須序列化：兩輪不得同時進行。
    ///
    /// <para>
    /// <see cref="System.Threading.Timer"/> 不會等上一輪回呼結束。調和如果因為資料庫鎖住而拖過
    /// 30 秒的間隔，就會有兩輪同時在讀寫 <c>_active</c>、同時啟動／停止錄影機，甚至同時搬同一個
    /// 資料夾。現場症狀是同一頻道開了兩台 ffmpeg 搶區段檔、磁碟用量翻倍，而且 log 乾淨。
    /// </para>
    /// <para>
    /// 這裡讓第一輪卡在「錄影機啟動中」，再從另一條執行緒發起第二輪：第二輪必須停在閘門上
    /// （尚未完成），且最終只啟動一台錄影機。少了閘門，第二輪會因為 <c>_active</c> 還沒被寫入
    /// 而再開一台，<c>_started</c> 會變成 2。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 兩輪調和不會重疊啟動同一頻道的兩台錄影機()
    {
        ApplyLicense(cameras: 32);
        var channel = AddChannel("車道 1", RecordingMode.Always);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;

        using var scheduler = NewScheduler(recorderFactory: () =>
        {
            var fake = new FakeSegmentRecorder
            {
                OnStartAsync = () =>
                {
                    Interlocked.Increment(ref starts);
                    entered.TrySetResult();
                    return release.Task;
                },
            };
            _started.Add(fake);
            return fake;
        });

        var first = scheduler.ReconcileAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // 第一輪仍卡在啟動中、閘門被握著；第二輪必須排隊而不是並行。
        // 若沒有閘門，第二輪會在這個同步階段就走到 StartAsync，把 starts 加到 2。
        var second = scheduler.ReconcileAsync();
        Assert.Equal(1, Volatile.Read(ref starts));

        release.TrySetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, starts);
        Assert.Single(_started);
    }

    /// <summary>
    /// 磁碟全部低於寫入門檻時不得開新錄影，且要留下一筆 transition 稽核。
    ///
    /// <para>
    /// 現場症狀：磁碟寫不下時排程仍不斷開新錄影機，每台一開就失敗、log 被灌滿，
    /// 操作員卻看不出是磁碟的問題；反過來若擋了卻沒有紀錄，磁碟滿這件事就完全不留痕跡。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 磁碟全部低於門檻時不開新錄影並寫下稽核()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler(diskFull: () => true);
        await scheduler.ReconcileAsync();

        Assert.Empty(_started);
        Assert.Single(RecordingAudits("recording.disk_full"));
    }

    /// <summary>
    /// 空間恢復後下一輪要恢復開錄並寫下「已恢復」稽核——否則停了就永遠不會再開，
    /// 而且「危機解除」不留痕跡。
    /// </summary>
    [Fact]
    public async Task 磁碟恢復後下一輪恢復開錄並寫下恢復稽核()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);
        var full = true;

        using var scheduler = NewScheduler(diskFull: () => full);
        await scheduler.ReconcileAsync();
        Assert.Empty(_started);

        full = false;
        await scheduler.ReconcileAsync();

        Assert.Single(_started);
        Assert.Single(RecordingAudits("recording.disk_full"));
        Assert.Single(RecordingAudits("recording.disk_full_cleared"));
    }

    /// <summary>
    /// 讀取磁碟狀態失敗時不得擋錄影：取不到容量資訊與真的沒空間是兩回事，
    /// 不該讓前者停掉整個站台的錄影。
    /// </summary>
    [Fact]
    public async Task 磁碟狀態讀取失敗時不擋錄影()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler(diskFull: () => throw new IOException("磁碟查詢失敗"));
        await scheduler.ReconcileAsync();

        Assert.Single(_started);
    }

    /// <summary>
    /// 磁碟轉危急時只停「開新」，不停「進行中」——既有錄影要留下來收尾，不能從中間砍斷。
    /// </summary>
    [Fact]
    public async Task 磁碟轉危急時既有錄影不受影響()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);
        var full = false;

        using var scheduler = NewScheduler(diskFull: () => full);
        await scheduler.ReconcileAsync();
        var recorder = Assert.Single(_started);

        full = true;
        await scheduler.ReconcileAsync();

        Assert.False(recorder.Stopped);
        Assert.Single(scheduler.ActiveChannelIds);
    }

    /// <summary>
    /// 每輪調和成功後要更新心跳，且內容反映當前實際錄影路數（M320）。
    ///
    /// <para>
    /// 現場症狀：錄影行程整個卡死或崩潰時，外觀上毫無異狀，直到有人要調閱才發現好幾天沒錄。
    /// 心跳是唯一能從行程外分辨「還活著」的訊號；寫的時機錯了（例如卡住時也寫）看門狗就形同虛設。
    /// </para>
    /// </summary>
    [Fact]
    public async Task 調和後寫下反映實際路數的心跳()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);
        var heartbeatRoot = Path.Combine(Path.GetTempPath(), $"helivms-hb-{Guid.NewGuid():N}");

        try
        {
            using var scheduler = NewScheduler(heartbeatRoot: heartbeatRoot);
            await scheduler.ReconcileAsync();

            var heartbeat = RecordingHeartbeat.TryRead(heartbeatRoot);
            Assert.NotNull(heartbeat);
            Assert.Equal(1, heartbeat!.ActiveChannels);
            Assert.Equal(Environment.ProcessId, heartbeat.ProcessId);
            Assert.Equal(
                RecordingHeartbeatStatus.Fresh,
                RecordingHeartbeat.Evaluate(heartbeat, DateTime.UtcNow, TimeSpan.FromMinutes(2)));
        }
        finally
        {
            if (Directory.Exists(heartbeatRoot))
            {
                Directory.Delete(heartbeatRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// 未設定心跳根目錄時完全不寫檔——這是明確的 op-in，避免測試或非監控用途莫名在磁碟上留檔。
    /// </summary>
    [Fact]
    public async Task 未設定心跳根目錄時不寫心跳()
    {
        ApplyLicense(cameras: 32);
        AddChannel("車道 1", RecordingMode.Always);

        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();

        Assert.Null(RecordingHeartbeat.TryRead(_recordingsRoot));
    }


    [Fact]
    public async Task 預設工廠依設定回傳分段或連續錄影機且預設碼率在無區段時為零()
    {
        using var scheduler = new RecordingScheduler(
            _store, _recordingsRoot, reconcileInterval: TimeSpan.FromHours(1), license: _license);
        var factory = typeof(RecordingScheduler).GetMethod(
            "DefaultRecorderFactory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

        var legacy = (ISegmentRecorder)factory.Invoke(scheduler, null)!;
        Assert.IsType<SegmentRecorder>(legacy);
        await legacy.DisposeAsync();

        new SettingsRepository(_store).Set(RecordingSegmentPolicy.ContinuousSettingKey, "1");
        var continuous = (ISegmentRecorder)factory.Invoke(scheduler, null)!;
        Assert.IsType<ContinuousSegmentRecorder>(continuous);
        await continuous.DisposeAsync();

        var bps = typeof(RecordingScheduler).GetMethod(
            "DefaultObservedBps", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Assert.Equal(0L, (long)bps.Invoke(scheduler, [1])!);
    }

    [Fact]
    public async Task 停止後再調和登記事件與重複釋放都安全()
    {
        var scheduler = NewScheduler();
        scheduler.Dispose();
        scheduler.Dispose(); // 第二次直接返回

        await scheduler.ReconcileAsync(); // _stopping → 直接返回
        scheduler.RegisterEvent(1);       // _stopping → 直接返回
        await scheduler.StopAllAsync();   // 計時器已釋放 → 吞 ObjectDisposedException

        Assert.Empty(_started);
    }

    [Fact]
    public async Task 調和拋例外會寫進LastError()
    {
        ApplyLicense(cameras: 8);
        AddChannel("工廠失敗", RecordingMode.Always);
        using var scheduler = NewScheduler(recorderFactory: () => throw new InvalidOperationException("factory boom"));

        var onTick = typeof(RecordingScheduler).GetMethod(
            "OnTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        onTick.Invoke(scheduler, [null]);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && scheduler.LastError is null)
        {
            await Task.Delay(50);
        }

        Assert.Equal("factory boom", scheduler.LastError);
    }

    [Fact]
    public void 事件窗口設定讀取失敗會退回預設且搬移失敗只記活動()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"helivms-sched-dead-{Guid.NewGuid():N}.db");
        var store = new SqliteStore(dbPath);
        store.Initialize();
        try
        {
            using var scheduler = new RecordingScheduler(
                store, _recordingsRoot, reconcileInterval: TimeSpan.FromHours(1), license: _license);
            var activity = new List<string>();
            scheduler.Activity += (_, message) => activity.Add(message);
            store.Dispose();

            var window = (TimeSpan)typeof(RecordingScheduler).GetMethod(
                "EventWindow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(scheduler, null)!;
            Assert.Equal(TimeSpan.FromSeconds(30), window);

            typeof(RecordingScheduler).GetMethod(
                "MigrateRecordingFoldersOnce", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(scheduler, null);
            Assert.Contains(activity, a => a.Contains("錄影資料夾搬移失敗", StringComparison.Ordinal));
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = dbPath + suffix;
                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch (IOException) { }
                }
            }
        }
    }

    [Fact]
    public async Task 失去錄影擁有權會停止開錄並寫稽核_取得後恢復()
    {
        ApplyLicense(cameras: 8);
        AddChannel("擁有權", RecordingMode.Always);
        var owns = false;
        using var scheduler = NewScheduler(ownsRecording: () => owns);

        await scheduler.ReconcileAsync();
        Assert.Empty(_started);
        var audit = new AuditLogRepository(_store);
        Assert.Single(audit.List(new AuditLogQuery { Action = "recording.ownership_lost" }));

        owns = true;
        await scheduler.ReconcileAsync();
        Assert.Single(_started);
        Assert.Single(audit.List(new AuditLogQuery { Action = "recording.ownership_acquired" }));
    }

    [Fact]
    public async Task 擁有權查詢失敗時視為擁有者繼續錄()
    {
        ApplyLicense(cameras: 8);
        AddChannel("擁有權失敗", RecordingMode.Always);
        using var scheduler = NewScheduler(
            ownsRecording: () => throw new InvalidOperationException("lease boom"));

        await scheduler.ReconcileAsync();

        Assert.Single(_started);
    }

    [Fact]
    public async Task 停止全部遇到單台收尾丟例外仍完成其他台()
    {
        ApplyLicense(cameras: 8);
        AddChannel("收尾失敗", RecordingMode.Always);
        using var scheduler = NewScheduler();
        await scheduler.ReconcileAsync();
        var recorder = Assert.Single(_started);
        recorder.StopFailure = new InvalidOperationException("stop boom");

        await scheduler.StopAllAsync();

        Assert.True(recorder.Stopped);
        Assert.True(recorder.Disposed);
    }

    private RecordingScheduler NewScheduler(
        Func<int, bool>? isCellRecording = null,
        Func<int, long>? observedBps = null,
        Func<ISegmentRecorder>? recorderFactory = null,
        Func<bool>? diskFull = null,
        string? heartbeatRoot = null,
        Func<bool>? ownsRecording = null)
        => new(
            _store,
            _recordingsRoot,
            isCellRecording,
            reconcileInterval: TimeSpan.FromHours(1),
            license: _license,
            recorderFactory: recorderFactory ?? (() =>
            {
                var fake = new FakeSegmentRecorder();
                _started.Add(fake);
                return fake;
            }),
            observedBps: observedBps,
            diskFull: diskFull,
            heartbeatRoot: heartbeatRoot,
            ownsRecording: ownsRecording);

    private int AddChannel(string name, RecordingMode mode = RecordingMode.Scheduled)
        => _channels.Add(name, "rtsp://example.invalid/live", recordingMode: mode);

    /// <summary>
    /// 事件錄影接線（§15.1）：Event 模式的頻道以偵測事件為錄影閘。
    /// 症狀背景：Event 模式自建立以來沒有任何行為消費者——設了「事件錄影」的頻道
    /// 靜靜地什麼都沒錄（BlockReason.EventOnly），log 乾淨、磁碟乾淨。
    /// 這組測試釘住三件事：事件登記後立刻開錄、窗口過後停錄、非 Event 模式忽略事件。
    /// </summary>
    [Fact]
    public async Task 事件錄影頻道登記事件後調和會開錄()
    {
        ApplyLicense(cameras: 32);
        var id = AddChannel("事件攝影機", RecordingMode.Event);
        using var scheduler = NewScheduler();

        // 沒有事件時：EventOnly，不開錄（這正是原本「靜靜地什麼都沒錄」的狀態）。
        await scheduler.ReconcileAsync();
        Assert.Empty(_started);
        Assert.Equal(RecordingBlockReason.EventOnly, scheduler.BlockReasonFor(id));

        // 事件觸發：登記後立即調和，錄影機開起來；BlockReason 清空（該錄的不再報擋）。
        scheduler.RegisterEvent(id, DateTime.UtcNow);
        await scheduler.ReconcileAsync();
        Assert.Single(_started);
        Assert.Null(scheduler.BlockReasonFor(id));
    }

    [Fact]
    public async Task 事件窗口過後調和會停錄()
    {
        ApplyLicense(cameras: 32);
        var id = AddChannel("事件攝影機", RecordingMode.Event);
        using var scheduler = NewScheduler();

        // 用「過去的時間戳」模擬窗口已過：register 的時間早於窗口起算點。
        scheduler.RegisterEvent(id, DateTime.UtcNow - RecordingIntent.DefaultEventWindow * 2);
        await scheduler.ReconcileAsync();
        Assert.Empty(_started);
    }

    [Fact]
    public async Task 連續事件刷新窗口不會切段()
    {
        ApplyLicense(cameras: 32);
        var id = AddChannel("事件攝影機", RecordingMode.Event);
        using var scheduler = NewScheduler();

        scheduler.RegisterEvent(id, DateTime.UtcNow);
        await scheduler.ReconcileAsync();
        Assert.Single(_started);

        // 窗口過半再觸發一次：仍在錄同一台錄影機，不會重開新檔。
        scheduler.RegisterEvent(id, DateTime.UtcNow);
        await scheduler.ReconcileAsync();
        Assert.Single(_started);
    }

    [Fact]
    public async Task 非事件模式的頻道忽略事件觸發()
    {
        // 全時本來就錄、排程看時段、手動看按鈕：事件呼叫對它們是無害的 no-op，
        // 不會把排程外的頻道悄悄開錄。授權要先套用，否則「沒開錄」只是因為授權擋下，
        // 這個測試就變成永遠綠的空殼。
        ApplyLicense(cameras: 32);
        var always = AddChannel("全時", RecordingMode.Always);
        var scheduled = AddChannel("排程", RecordingMode.Scheduled);
        var eventMode = AddChannel("事件", RecordingMode.Event);
        using var scheduler = NewScheduler();

        scheduler.RegisterEvent(always, DateTime.UtcNow);
        scheduler.RegisterEvent(scheduled, DateTime.UtcNow);
        await scheduler.ReconcileAsync();

        // 只有全時那台開錄；排程（無時段）與事件（未觸發）都維持不錄。
        var recorder = Assert.Single(_started);
        Assert.Equal(always, recorder.ChannelId);
        Assert.Equal(RecordingBlockReason.OutsideSchedule, scheduler.BlockReasonFor(scheduled));
        Assert.Equal(RecordingBlockReason.EventOnly, scheduler.BlockReasonFor(eventMode));
    }

    /// <summary>停用頻道。停用是操作員在設定頁關閉錄影的手段，必須真的生效。</summary>
    private void DisableChannel(int channelId)
    {
        var current = _channels.Get(channelId);
        Assert.NotNull(current);
        _channels.Update(new ChannelInfo
        {
            Id = current.Id,
            DeviceId = current.DeviceId,
            Name = current.Name,
            MainStreamUrl = current.MainStreamUrl,
            SubStreamUrl = current.SubStreamUrl,
            Codec = current.Codec,
            AudioEnabled = current.AudioEnabled,
            AudioEncoder = current.AudioEncoder,
            MotionEnabled = current.MotionEnabled,
            MotionSensitivity = current.MotionSensitivity,
            RecordingMode = current.RecordingMode,
            Enabled = false,
        });
    }

    private RecordingScheduleRecord AddSchedule(int channelId, (int Start, int End) window, bool enabled = true)
        => _schedules.Upsert(new RecordingScheduleRecord
        {
            ChannelId = channelId,
            DaysMask = AllDays,
            StartMinute = window.Start,
            EndMinute = window.End,
            Enabled = enabled,
        });

    /// <summary>涵蓋整週的位元遮罩（Sun=0 … Sat=6），避免測試跨日時不穩。</summary>
    private const int AllDays = 0b1111111;

    /// <summary>「現在一定命中」的時段：從現在起 30 分鐘、跨 2 小時。</summary>
    private static (int Start, int End) ActiveNow()
    {
        var start = MinuteOf(DateTime.Now) - 30;
        return (Wrap(start), Wrap(start + 120));
    }

    /// <summary>「現在一定不命中」的時段：4 小時前那一小時的頭 30 分鐘。</summary>
    private static (int Start, int End) WindowThatIsClosedRightNow()
    {
        var start = MinuteOf(DateTime.Now.AddHours(-4));
        return (Wrap(start), Wrap(start + 30));
    }

    private static int MinuteOf(DateTime local) => (local.Hour * 60) + local.Minute;

    private static int Wrap(int minuteOfDay) => ((minuteOfDay % 1440) + 1440) % 1440;

    private void ApplyLicense(int cameras)
        => _license.Apply(
            LicenseSerializer.Sign(
                new LicensePayload
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Machine = string.Empty,
                    IssuedUtc = DateTime.UtcNow.AddDays(-1),
                    ExpiresUtc = DateTime.UtcNow.AddDays(30),
                    Cameras = cameras,
                    Features = ["core"],
                    Issuer = "測試",
                },
                TestKey),
            "admin",
            DateTime.UtcNow);

    /// <summary>
    /// 假的錄影工作單元。只記錄被呼叫了什麼，不碰 ffmpeg、不碰 RTSP。
    /// <see cref="RecordingScheduler"/> 需要的只有「啟動、停止、釋放」三個動作。
    /// </summary>
    private sealed class FakeSegmentRecorder : ISegmentRecorder
    {
        public int ChannelId { get; private set; }

        public string RtspUrl { get; private set; } = string.Empty;

        /// <summary>排程實際要求使用的串流（<c>main</c>／<c>sub</c>）。</summary>
        public string Stream { get; private set; } = string.Empty;

        public bool Stopped { get; private set; }

        /// <summary>錄影迴圈是否還在跑；排程只用它回答「這台是不是已經在錄」。</summary>
        public bool IsRecording => !Stopped;

        public bool Disposed { get; private set; }

        /// <summary>排程實際要求的分段秒數；用來確認設定值真的有傳到錄影機。</summary>
        public int? SegmentSeconds { get; private set; }

        /// <summary>
        /// 選用的非同步啟動鉤子：讓測試在「錄影機啟動中」停住。
        /// 用來驗證排程的調和是序列化的——兩輪重疊時，第二輪會卡在閘門上而不是也去開一台。
        /// </summary>
        public Func<Task>? OnStartAsync { get; set; }

        /// <summary>
        /// 選用的非同步停止鉤子：讓測試把某台錄影機的收尾「卡住」，驗證關機是並行收尾
        /// 而不是一台等完再換下一台。
        /// </summary>
        public Func<Task>? OnStopAsync { get; set; }

        public event EventHandler<RecordingStallInfo>? RecordingStalled;

        public event EventHandler<int>? RecordingResumed;

        /// <summary>模擬這台錄影機一直錄不成（攝影機離線）。</summary>
        public void SimulateStall(int failures = 3, string ffError = "", string failure = "")
            => RecordingStalled?.Invoke(
                this,
                new RecordingStallInfo(ChannelId, failures, failure, ffError));

        /// <summary>模擬壞掉之後又真的寫出片段了。</summary>
        public void SimulateResume()
            => RecordingResumed?.Invoke(this, ChannelId);

        public async Task StartAsync(
            int channelId,
            string rtspUrl,
            string recordingsRoot,
            string stream = "main",
            int? segmentSeconds = null)
        {
            ChannelId = channelId;
            RtspUrl = rtspUrl;
            Stream = stream;
            SegmentSeconds = segmentSeconds;
            if (OnStartAsync is not null)
            {
                await OnStartAsync();
            }
        }

        /// <summary>模擬收尾時丟例外（驗證 StopQuietlyAsync 吞例外）。</summary>
        public Exception? StopFailure { get; set; }

        public async Task StopAsync()
        {
            Stopped = true;
            if (OnStopAsync is not null)
            {
                await OnStopAsync();
            }

            if (StopFailure is not null)
            {
                throw StopFailure;
            }
        }

        /// <summary>被要求提前收檔的次數（回放前收檔要問到每一台）。</summary>
        public int CutCount { get; private set; }

        /// <summary>收檔時收到的等待上限；用來確認呼叫端有傳逾時，不會無限等。</summary>
        public TimeSpan? LastCutTimeout { get; private set; }

        /// <summary>收檔結果；預設 false 代表「沒在錄或收不出一段 final」。</summary>
        public bool CutResult { get; set; }

        /// <summary>選用的收檔鉤子：讓測試把收檔「卡住」，驗證多台是並行收而不是一台等完再換下一台。</summary>
        public Func<Task>? OnCutAsync { get; set; }

        public async Task<bool> CutAsync(TimeSpan timeout)
        {
            CutCount++;
            LastCutTimeout = timeout;
            if (OnCutAsync is not null)
            {
                await OnCutAsync();
            }

            return CutResult;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}