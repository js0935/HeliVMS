using System.Diagnostics;
using System.Text;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 連續錄影（<see cref="ContinuousSegmentRecorder"/>）：一條 RTSP 連線、多個檔案。
///
/// 為什麼要這一類：舊的「一段一個 ffmpeg」在換段時重連 RTSP，實測每五分鐘就有
/// 13–21 秒沒有內容（2026-12-14 12:43 攝影機03）。改成 segment muxer 之後，
/// 換段只是 muxer 換檔，**不能重連**——而「有沒有重連」在畫面上完全看不出來，
/// 只能靠「一個小時內行程只啟動一次」與「前一個檔案有收尾」來釘住。
/// </summary>
[Collection(RecordingIoCollection.Name)]
public sealed class ContinuousSegmentRecorderTests : IDisposable
{
    private const string RtspUrl = "rtsp://example.invalid/live";

    /// <summary>
    /// 測試一律用自己的空日誌：不注入時 <see cref="ContinuousSegmentRecorder"/> 會走
    /// <c>%TEMP%\helivms-continuous.log</c>，也就是**現場操作員的診斷檔**。
    /// 2026-12-15 實際發生：一次全專案測試寫進幾百行 <c>ch1 行程啟動</c>，而那個檔案
    /// 剛加上 512 KB 上限，於是測試把真正的錄影線索裁掉了。
    /// </summary>
    private static readonly Action<string> SilentLog = _ => { };

    private readonly string _dbPath;
    private readonly string _recordingsRoot;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly int _channelId;
    private readonly MutableClock _clock = new(new DateTime(2026, 12, 14, 4, 38, 0, DateTimeKind.Utc));

    public ContinuousSegmentRecorderTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-cont-{Guid.NewGuid():N}.db");
        _recordingsRoot = Path.Combine(Path.GetTempPath(), $"helivms-cont-out-{Guid.NewGuid():N}");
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

    [Fact]
    public async Task 換段時前一個檔案會收尾成正式檔而行程不必重開()
    {
        // 實測（2026-12-14 12:43 本機 5171，攝影機03）：舊段內容停在 04:43:35、下一段
        // 04:43:42.7 才起、第一格到 04:43:56 才出現——因為每段都重連 RTSP。改成
        // segment muxer 之後，換段只是換檔：行程只能有一個，前一個檔必須已經收尾。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var startInfo = factory.Processes[0].StartInfo;
        var pattern = startInfo.ArgumentList[^1];
        Assert.EndsWith("seg-%H%M%S.mp4.tmp", pattern, StringComparison.Ordinal);
        Assert.Contains("-f", startInfo.ArgumentList);
        Assert.Contains("segment", startInfo.ArgumentList);
        var dir = Path.GetDirectoryName(pattern)!;

        // 第一段：muxer 開檔。
        WriteSegment(dir, "seg-043800.mp4.tmp", 4096);
        await WaitUntilAsync(() => Rows().Count == 1, "第一段沒有進索引");
        Assert.Equal(SegmentStatus.Temporary, Rows()[0].Status);

        // 第二段：muxer 換檔 → 第一段收尾成正式檔，行程不能重開。
        WriteSegment(dir, "seg-043900.mp4.tmp", 8192);
        await WaitUntilAsync(
            () => Rows().Count(r => r.Status == SegmentStatus.Final) == 1,
            "換段後前一段沒有收尾");

        var finals = Rows().Where(r => r.Status == SegmentStatus.Final).ToArray();
        Assert.Single(finals);
        Assert.True(File.Exists(finals[0].FilePath), finals[0].FilePath);
        Assert.False(File.Exists(Path.Combine(dir, "seg-043800.mp4.tmp")), "舊的暫存檔沒有被改名");
        Assert.Single(factory.Processes);

        // 停止：最後一段也要收尾。
        await recorder.StopAsync();
        await WaitUntilAsync(
            () => Rows().Count(r => r.Status == SegmentStatus.Final) == 2,
            "停止時最後一段沒有收尾");
        Assert.False(File.Exists(Path.Combine(dir, "seg-043900.mp4.tmp")));
    }

    /// <summary>
    /// 行程環境的時區必須固定成 UTC：ffmpeg 的 <c>-strftime</c> 用行程本地時區命名，而資料夾
    /// （<c>yyyyMMdd\HH</c>）是 UTC。不指定時 UTC+8 的機器上檔名會比資料夾晚 8 小時，
    /// <c>StartOfLiveFile</c> 解析出未來時間，連帶讓它與建立時刻的 ±10 秒交叉檢查失敗、
    /// 把正確的建立時刻丟掉。
    /// </summary>
    [Fact]
    public async Task 行程環境的時區固定為UTC()
    {
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var env = factory.Processes[0].StartInfo.Environment;
        Assert.True(env.TryGetValue("TZ", out var tz), "行程環境沒有設定 TZ：ffmpeg 會用本地時區命名");
        Assert.Equal("UTC", tz);
        await recorder.StopAsync();
    }

    /// <summary>
    /// 真的 ffmpeg 要照 <c>TZ</c> 環境變數命名：<c>TZ=XYZ-5</c>（POSIX 寫法＝UTC+5）時，
    /// 檔名必須是 UTC+5 的時刻。守的是「設了 TZ 真的有用」——Windows 靠 UCRT 讀這個變數，
    /// 若某個 ffmpeg 建置不認得，固定 <c>TZ=UTC</c> 就只是一個沒人看的變數。
    /// </summary>
    [SkippableFact]
    public async Task ffmpeg的strftime會照TZ環境變數命名()
    {
        var outDir = Path.Combine(_recordingsRoot, "tzprobe");
        Directory.CreateDirectory(outDir);

        var psi = new ProcessStartInfo
        {
            FileName = FfmpegLocator.Ffmpeg,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[]
                 {
                     "-hide_banner", "-loglevel", "error", "-y",
                     "-f", "lavfi", "-i", "testsrc=size=64x64:rate=5",
                     "-t", "1", "-c:v", "libx264", "-preset", "ultrafast",
                     "-f", "segment", "-segment_time", "1", "-strftime", "1",
                 })
        {
            psi.ArgumentList.Add(arg);
        }

        psi.ArgumentList.Add(Path.Combine(outDir, "seg-%H%M%S.mp4"));
        psi.Environment["TZ"] = "XYZ-5"; // POSIX TZ：UTC+5（任何本機時區都能分辨）

        Process? proc;
        try
        {
            proc = Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Skip.If(true, "PATH 上沒有可啟動的 ffmpeg，略過 TZ 命名檢查。");
            return;
        }

        Assert.NotNull(proc);
        using var ffmpeg = proc!;
        var stderrTask = ffmpeg.StandardError.ReadToEndAsync();
        var stdoutTask = ffmpeg.StandardOutput.ReadToEndAsync();
        if (!ffmpeg.WaitForExit(60_000))
        {
            ffmpeg.Kill(entireProcessTree: true);
        }

        var stderr = await stderrTask;
        _ = await stdoutTask;
        Assert.True(ffmpeg.ExitCode == 0, $"ffmpeg 失敗（exit={ffmpeg.ExitCode}）：{stderr}");

        var produced = Directory.EnumerateFiles(outDir, "seg-*.mp4").Select(Path.GetFileName).ToList();
        Assert.NotEmpty(produced);

        var expected = DateTime.UtcNow.AddHours(5);
        var name = produced[0]!;
        var hh = int.Parse(name.AsSpan(4, 2));
        var mm = int.Parse(name.AsSpan(6, 2));
        var ss = int.Parse(name.AsSpan(8, 2));
        var actual = new TimeSpan(hh, mm, ss);
        var delta = Math.Abs((actual - expected.TimeOfDay).TotalMinutes);
        // 跨日時分秒只比時刻：用 12 小時制的圓距離容忍跨午夜。
        if (delta > 720)
        {
            delta = 1440 - delta;
        }

        Assert.True(
            delta < 5,
            $"檔名 {name} 不是 UTC+5 的時刻（UTC+5 現在約 {expected:HH:mm:ss}）：TZ 環境變數沒有生效。");
    }

    [Fact]
    public async Task 整點會收尾並重開行程換到新的小時資料夾()
    {
        // 一個小時重連一次（換目錄）是可接受的取捨；若整點不重開，之後每一段都會
        // 寫進舊小時的資料夾，回放的「每小時一個資料夾」就不成立。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var dir = Path.GetDirectoryName(factory.Processes[0].StartInfo.ArgumentList[^1])!;
        WriteSegment(dir, "seg-043800.mp4.tmp", 4096);
        await WaitUntilAsync(() => Rows().Count == 1, "第一段沒有進索引");

        _clock.Now = new DateTime(2026, 12, 14, 5, 0, 1, DateTimeKind.Utc);
        await WaitUntilAsync(() => factory.Processes.Count == 2, "整點沒有重開行程");

        Assert.True(factory.Processes[0].QuitRequestCount >= 1, "舊行程沒有被要求收尾");
        var secondDir = Path.GetDirectoryName(factory.Processes[1].StartInfo.ArgumentList[^1])!;
        Assert.NotEqual(dir, secondDir);
        Assert.EndsWith(Path.Combine("20261214", "05"), secondDir, StringComparison.Ordinal);
        await WaitUntilAsync(
            () => Rows().Count(r => r.Status == SegmentStatus.Final) == 1,
            "整點收尾沒有寫進索引");
    }

    [Fact]
    public async Task 開段前會把沒有索引列的孤兒暫存檔收編成正式檔()
    {
        // 程式被砍或相機斷流時，ffmpeg 先結束、索引還沒寫，磁碟上就留下沒有列名的
        // seg-*.mp4.tmp。它們永遠不會進索引，保留清理也刪不到——只會一直佔磁碟。
        // 開段之前先收編（建列＋改名＋探測＋雜湊），與正常收尾同一條路徑。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        var dir = Path.Combine(_recordingsRoot, "測試頻道", "20261214", "04");
        Directory.CreateDirectory(dir);
        var orphan = Path.Combine(dir, "seg-043000.mp4.tmp");
        File.WriteAllBytes(orphan, new byte[2048]);
        // 建立時刻要比「現在」早一分鐘以上，才不會被當成別的實例正在寫的檔案。
        File.SetCreationTimeUtc(orphan, _clock.Now.AddMinutes(-8));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);

        await WaitUntilAsync(
            () => Rows().Any(r => r.Status == SegmentStatus.Final && r.FilePath.EndsWith("seg-043000.mp4", StringComparison.Ordinal)),
            "孤兒暫存檔沒有被收編");
        Assert.False(File.Exists(orphan));
        await recorder.StopAsync();
    }

    [Fact]
    public async Task ffmpeg以非零碼結束但有寫出片段時不算停滯()
    {
        // 現場（2026-12-14 18:01）：多台攝影機掛著「錄影異常·連續 3 段未寫入」，但磁碟上
        // 每一段都在。原因是我把 ffmpeg 的退出碼當成失敗判準——攝影機每 30 秒收掉連線時
        // ffmpeg 以非零碼結束，於是連續三次就發停滯，而畫面與檔案其實都正常。
        // 判準改成「這一輪有沒有寫出任何一段」。
        var factory = new FakeFactory();
        var stalls = new List<RecordingStallInfo>();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);
        recorder.RecordingStalled += (_, info) => stalls.Add(info);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);

        for (var i = 0; i < 3; i++)
        {
            var index = i;
            await WaitUntilAsync(() => factory.Processes.Count == index + 1, $"第 {index + 1} 個行程沒有啟動");
            var dir = Path.GetDirectoryName(factory.Processes[index].StartInfo.ArgumentList[^1])!;
            WriteSegment(dir, $"seg-0438{index}0.mp4.tmp", 4096);
            await WaitUntilAsync(
                () => Rows().Count == index + 1,
                $"第 {index + 1} 段沒有進索引");

            // 攝影機收掉連線：ffmpeg 以非零碼結束。
            factory.Processes[index].ExitWith(1);
            await WaitUntilAsync(
                () => Rows().Count(r => r.Status == SegmentStatus.Final) == index + 1,
                $"第 {index + 1} 段沒有收尾");
        }

        await Task.Delay(400);
        Assert.Empty(stalls);
        await recorder.StopAsync();
    }

    [Fact]
    public async Task 同一個檔案已經有索引列時不會重複插列()
    {
        // 孤兒收編會重試（改名時檔案被回放端鎖住就失敗、下一輪再來），而收編與「新檔出現」
        // 兩條路都會替檔案插列——沒有「先查有沒有列」就會同一個檔案兩列，時間軸上同一段
        // 出現兩次，其中一列永遠是 tmp。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        var dir = Path.Combine(_recordingsRoot, "測試頻道", "20261214", "04");
        Directory.CreateDirectory(dir);
        var orphan = Path.Combine(dir, "seg-043000.mp4.tmp");
        File.WriteAllBytes(orphan, new byte[2048]);
        // 建立時刻在 60 秒內：不會走「孤兒收編」，而是被當成目前正在寫的檔案（NewestLiveFile）。
        File.SetCreationTimeUtc(orphan, _clock.Now.AddSeconds(-10));

        var finalPath = Path.Combine(dir, "seg-043000.mp4");
        _segments.BeginSegment(_channelId, "main", finalPath, _clock.Now.AddMinutes(-8));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await Task.Delay(800);

        var rows = Rows().Where(r => r.FilePath.EndsWith("seg-043000.mp4", StringComparison.Ordinal)).ToArray();
        Assert.Single(rows);
        await recorder.StopAsync();
    }

    [Fact]
    public async Task 停止時會先收掉行程再收尾而不是卡在等待stderr()
    {
        // 真實的 ffmpeg 的 stderr 是管線：要等行程結束才會 EOF。取消時若直接進 finally
        // 去 await stderrTask，就會一路卡到攝影機下一次斷流（實測 2026-12-14 23:09 關機
        // 超過 25 秒被強制清除）。這裡用「只有行程結束才 EOF」的假管線釘住這個順序。
        var factory = new BlockingFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(300));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var dir = Path.GetDirectoryName(factory.Processes[0].StartInfo.ArgumentList[^1])!;
        WriteSegment(dir, "seg-043800.mp4.tmp", 4096);
        await WaitUntilAsync(() => Rows().Count == 1, "第一段沒有進索引");

        var stop = recorder.StopAsync();
        var finished = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5))) == stop;

        Assert.True(finished, "StopAsync 卡住了（沒有先收掉行程就去等 stderr）");
        Assert.True(factory.Processes[0].QuitRequestCount >= 1, "停止時沒有要求行程收尾");
        await WaitUntilAsync(
            () => Rows().Count(r => r.Status == SegmentStatus.Final) == 1,
            "停止後那一段沒有收尾");
    }

    /// <summary>
    /// 停止時行程不收尾超過預算：要強制砍掉目前的 ffmpeg 並在期限內返回。
    /// </summary>
    /// <remarks>
    /// 現場（2026-12-16）：服務停止後 10 個 ffmpeg 全留下變孤兒——停止流程（StopAsync 等 30 秒、
    /// DisposeAsync 又等 30 秒）超過 SCM／Host 的關機逾時，行程被硬砍，ffmpeg 沒人收。
    /// 停止必須有預算：等不到就砍行程（讓 QuitAsync 立刻返回），再給一小段時間收尾。
    /// </remarks>
    [Fact]
    public async Task 停止時行程不收尾超過預算會強制砍掉並在期限內返回()
    {
        var factory = new StuckQuitFactory(respondToQuit: false);
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog,
            gracefulStopTimeout: TimeSpan.FromSeconds(30),
            stopWaitTimeout: TimeSpan.FromMilliseconds(200),
            stopForceWaitTimeout: TimeSpan.FromMilliseconds(300));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var sw = Stopwatch.StartNew();
        var stop = recorder.StopAsync();
        var finished = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(5))) == stop;
        sw.Stop();

        Assert.True(finished, "StopAsync 卡住了（沒有在停止預算內返回）");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"StopAsync 花了 {sw.Elapsed.TotalSeconds:0.0} 秒");
        Assert.True(factory.Processes[0].KillCount >= 1, "迴圈卡住時沒有強制砍掉 ffmpeg");
    }

    /// <summary>行程正常回應收尾時，停止不應該動到強制砍殺（KillCount 為 0）。</summary>
    [Fact]
    public async Task 停止時行程正常收尾不會被強制砍掉()
    {
        var factory = new StuckQuitFactory(respondToQuit: true);
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog,
            gracefulStopTimeout: TimeSpan.FromMilliseconds(300),
            stopWaitTimeout: TimeSpan.FromMilliseconds(300),
            stopForceWaitTimeout: TimeSpan.FromMilliseconds(300));

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        await recorder.StopAsync();

        Assert.Equal(0, factory.Processes[0].KillCount);
    }

    /// <summary>
    /// 沒有在錄影時手動收檔要立刻回 false（不等待、不開行程）：操作員在沒錄的頻道按「收檔」
    /// 不該看到轉圈圈（§228）。
    /// </summary>
    [Fact]
    public async Task 未啟動時手動收檔直接回false()
    {
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        var cut = await recorder.CutAsync(TimeSpan.FromSeconds(5));

        Assert.False(cut);
        Assert.Empty(factory.Processes);
    }

    /// <summary>
    /// 錄影中手動收檔：要請 ffmpeg 收尾（RequestQuit）讓這一段變成 final，然後重開一條連線，
    /// 並且在期限內回 true——只設旗標不請 ffmpeg 收尾的話，那一段會一直是 .tmp（§228）。
    /// </summary>
    [Fact]
    public async Task 錄影中手動收檔會請ffmpeg收尾並換新行程()
    {
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var cut = await recorder.CutAsync(TimeSpan.FromSeconds(10));

        Assert.True(cut, "手動收檔在期限內沒有完成");
        Assert.True(factory.Processes[0].QuitRequestCount >= 1, "沒有請 ffmpeg 收尾（RequestQuit）");
        await WaitUntilAsync(() => factory.Processes.Count == 2, "收檔之後沒有重開新連線");

        await recorder.StopAsync();
    }

    /// <summary>RequestQuit 沒反應（模擬 ffmpeg 卡在 RTSP 握手）或正常回應，只有 Kill 一定結束。</summary>
    private sealed class StuckQuitFactory(bool respondToQuit) : IProcessFactory
    {
        public List<StuckQuitProcess> Processes { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
        {
            var process = new StuckQuitProcess(startInfo, respondToQuit);
            Processes.Add(process);
            return process;
        }
    }

    private sealed class StuckQuitProcess(ProcessStartInfo startInfo, bool respondToQuit) : IProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProcessStartInfo StartInfo { get; } = startInfo;

        public StreamReader StandardOutput { get; } = new(new MemoryStream());

        public StreamReader StandardError { get; } = new(new MemoryStream());

        public bool HasExited { get; private set; }

        public int ExitCode { get; private set; }

        public int KillCount { get; private set; }

        public Task WaitForExitAsync(CancellationToken cancellationToken = default)
            => _exited.Task.WaitAsync(cancellationToken);

        public void RequestQuit()
        {
            if (!respondToQuit || HasExited)
            {
                return;
            }

            HasExited = true;
            ExitCode = 0;
            _exited.TrySetResult();
        }

        public void Kill()
        {
            KillCount++;
            HasExited = true;
            ExitCode = 137;
            _exited.TrySetResult();
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class BlockingFactory : IProcessFactory
    {
        public List<BlockingProcess> Processes { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
        {
            var process = new BlockingProcess(startInfo);
            Processes.Add(process);
            return process;
        }
    }

    /// <summary>stderr 只有在行程結束時才 EOF，模擬真實管線。</summary>
    private sealed class BlockingProcess(ProcessStartInfo startInfo) : IProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProcessStartInfo StartInfo { get; } = startInfo;

        public StreamReader StandardOutput { get; } = new(new MemoryStream());

        private readonly BlockingStderr _stderr = new();

        public StreamReader StandardError => _standardError ??= new StreamReader(_stderr);

        private StreamReader? _standardError;

        public bool HasExited { get; private set; }

        public int ExitCode { get; private set; }

        public int QuitRequestCount { get; private set; }

        public Task WaitForExitAsync(CancellationToken cancellationToken = default)
            => _exited.Task.WaitAsync(cancellationToken);

        public void RequestQuit()
        {
            QuitRequestCount++;
            HasExited = true;
            ExitCode = 0;
            _stderr.Release();
            _exited.TrySetResult();
        }

        public void Kill()
        {
            HasExited = true;
            ExitCode = 137;
            _stderr.Release();
            _exited.TrySetResult();
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>行程結束前不會 EOF 的假管線（每個行程一個，不能用 static 共用）。</summary>
    private sealed class BlockingStderr : Stream
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _gate.TrySetResult();

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => 0;

        public override long Position { get; set; }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _gate.Task.GetAwaiter().GetResult();
            return 0;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => 0;

        public override void SetLength(long value)
        {
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
        }
    }

    [Fact]
    public async Task 錄影行程會帶上固定分割片段選項()
    {
        // `frag_duration` 是「檔案會不會在關鍵影格之間成長」的唯一開關，而停滯判定看的就是
        // 檔案有沒有長大。少了它，30 秒 GOP 的鏡頭每一輪都會被判停滯（見 SegmentFormatOptions）。
        // 這裡釘的是「錄影器真的把選項交給 muxer」，效果由 長GOP串流在停滯門檻之前就會讓檔案成長 驗。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var args = factory.Processes[0].StartInfo.ArgumentList;
        var index = args.IndexOf("-segment_format_options");
        Assert.True(index >= 0, "沒有 -segment_format_options");
        Assert.Equal(ContinuousSegmentRecorder.SegmentFormatOptions, args[index + 1]);
        Assert.Contains("frag_duration=2000000", args[index + 1], StringComparison.Ordinal);

        await recorder.StopAsync();
    }

    /// <summary>
    /// 真實 ffmpeg：長 GOP 來源在 30 秒停滯門檻之前就必須讓暫存檔長大。
    /// </summary>
    /// <remarks>
    /// 量測（本機 ffmpeg 8.0.1、640×360 15fps、GOP 30 秒、300 kbps）：
    /// 只有 <c>frag_keyframe+empty_moov</c> 時，檔案 0–30 秒一直停在 28 bytes，30 秒才跳 1 MB；
    /// 加上 <c>frag_duration=2000000</c> 之後 8／16／22 秒各有一次成長。
    /// 現場的後果不是「檔案少一點」而是「每一輪都在 33 秒被自己判停滯、重連、再等相機下一個 IDR」——
    /// 2026-12-14 的索引因此只有 31–44% 的時間有畫面，而日誌只有乾淨的
    /// <c>stalled=True produced=1 exit=0</c>。這條測試是唯一會在下一次有人動 muxer 選項時變紅的東西。
    /// </remarks>
    [SkippableFact]
    public async Task 長GOP串流在停滯門檻之前就會讓檔案成長()
    {
        var dir = Path.Combine(_recordingsRoot, "長GOP");
        Directory.CreateDirectory(dir);
        var source = Path.Combine(dir, "src.mp4");

        // GOP 30 秒（15fps × 450），片段只有 14 秒：整段來源只有第一個關鍵影格，
        // 所以「檔案有沒有在關鍵影格之外成長」一眼看得出來。
        var encoded = await RunFfmpegAsync(
            [
                "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "testsrc=size=320x180:rate=15",
                "-t", "14",
                "-c:v", "libx264", "-preset", "ultrafast",
                "-g", "450", "-keyint_min", "450", "-sc_threshold", "0",
                "-b:v", "300k", source,
            ],
            TimeSpan.FromSeconds(90));
        Skip.If(encoded is null, "PATH 上沒有可啟動的 ffmpeg，略過檔案成長檢查。");
        Assert.True(File.Exists(source), "來源檔沒有產生：" + encoded);

        var outDir = Path.Combine(dir, "out");
        Directory.CreateDirectory(outDir);
        using var ffmpeg = Process.Start(BuildSegmentProbeStartInfo(source, outDir));
        Assert.NotNull(ffmpeg);

        var stderrTask = ffmpeg!.StandardError.ReadToEndAsync();
        var clock = Stopwatch.StartNew();
        var grewAfterSeconds = -1;
        while (clock.Elapsed < TimeSpan.FromSeconds(12))
        {
            var tmp = Directory.EnumerateFiles(outDir, "*.tmp").FirstOrDefault();
            if (tmp is not null && new FileInfo(tmp).Length > 4096)
            {
                grewAfterSeconds = (int)clock.Elapsed.TotalSeconds;
                break;
            }

            await Task.Delay(200);
        }

        try
        {
            ffmpeg.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // 已經自己結束。
        }

        var stderr = await stderrTask;
        Assert.True(
            grewAfterSeconds >= 0,
            $"暫存檔在 12 秒內完全沒有成長（只有 header）：停滯判定會在 30 秒把它收掉。stderr={stderr}");
    }

    private static ProcessStartInfo BuildSegmentProbeStartInfo(string source, string outDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = FfmpegLocator.Ffmpeg,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in new[]
                 {
                     "-hide_banner", "-loglevel", "error", "-y",
                     "-re", "-i", source,
                     "-map", "0:v:0", "-c:v", "copy",
                     "-f", "segment",
                     "-segment_time", "300",
                     "-segment_format", "mp4",
                     "-segment_format_options", ContinuousSegmentRecorder.SegmentFormatOptions,
                     "-reset_timestamps", "1",
                     "-strftime", "1",
                 })
        {
            psi.ArgumentList.Add(arg);
        }

        psi.ArgumentList.Add(Path.Combine(outDir, "seg-%H%M%S.mp4.tmp"));
        return psi;
    }

    private static async Task<string?> RunFfmpegAsync(IReadOnlyList<string> args, TimeSpan timeout)
    {
        var psi = new ProcessStartInfo
        {
            FileName = FfmpegLocator.Ffmpeg,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        try
        {
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var stderr = proc.StandardError.ReadToEndAsync();
            var stdout = proc.StandardOutput.ReadToEndAsync();
            if (!proc.WaitForExit((int)timeout.TotalMilliseconds))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                    // 已經結束。
                }

                return "ffmpeg timeout";
            }

            return stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    [Fact]
    public async Task 連得上卻沒有影像時會在逾時後換一條連線()
    {
        // 一個「接受連線但一張畫面都不送」的鏡頭：沒有檔案就沒有停滯判定，舊版會一路掛到整點
        // （一小時完全沒有錄影、也沒有任何警示，索引上只是一個洞）。門檻見 SessionStartTimeout。
        var log = new List<string>();
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: line =>
            {
                lock (log)
                {
                    log.Add(line);
                }
            });

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        _clock.Now = _clock.Now.Add(ContinuousSegmentRecorder.SessionStartTimeout).AddSeconds(5);

        await WaitUntilAsync(
            () => factory.Processes[0].QuitRequestCount >= 1,
            "逾時後沒有要求行程收尾");
        await WaitUntilAsync(() => factory.Processes.Count == 2, "逾時後沒有換一條連線");

        // 原因要在日誌裡看得到：這個形狀的 stderr 是空的（ffmpeg 還卡在 TCP 連線），
        // 沒有這句話就只剩「produced=0 exit=-1」，看得到失敗、看不到要修什麼。
        Assert.Contains("沒有收到任何影像", Logged(log, "本輪結束")[0]);

        await recorder.StopAsync();
    }

    [Fact]
    public async Task 啟動慢的相機在逾時之前就開始寫檔不會被收掉()
    {
        // 2026-12-15 現場（攝影機11，61.220.52.50）：整點重連後的第一個檔案總是在啟動後
        // 86.5／86.8／100.1 秒才出現——它只是慢，整段時間都在建立 RTSP 工作階段。舊的 90 秒
        // 閘在檔案落地前 1.7 秒把它收掉，日誌寫「90 秒內沒有收到任何影像」（相機其實有畫面），
        // 然後再花 90 秒重連一次，每小時固定丟掉近兩分鐘。這條測試把「慢」與「死」分開：
        // 100 秒沒有任何檔案但行程還在跑＝不能收。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        _clock.Now = _clock.Now.AddSeconds(100);
        // 讓錄影器繞好幾輪：這段時間什麼都不該發生（沒有檔案、也還沒到 180 秒）。
        await Task.Delay(ContinuousSegmentRecorder.PollIntervalMs * 6);

        Assert.Single(factory.Processes);
        Assert.Equal(0, factory.Processes[0].QuitRequestCount);

        var dir = Path.GetDirectoryName(factory.Processes[0].StartInfo.ArgumentList[^1])!;
        WriteSegment(dir, "seg-043940.mp4.tmp", 4096);
        await WaitUntilAsync(() => Rows().Count == 1, "慢相機開始寫檔後沒有進索引");
        Assert.Single(factory.Processes);
        Assert.Equal(0, factory.Processes[0].QuitRequestCount);

        await recorder.StopAsync();
    }

    [Fact]
    public void 退避上限是一分鐘所以相機恢復後不會等五分鐘()
    {
        // SegmentRecorder 的五分鐘上限是為了「每失敗一次寫一筆 corrupt 列」；連續錄影沒有
        // 那種列可寫，唯一的代價就是相機回來後多久開始錄。2026-12-15 攝影機12 整點換段後
        // 連續失敗四輪（時間戳差正好是 5→10→20 秒的階梯），第 4 輪才成功，索引於是一個
        // 51.7 秒的洞；上限留在 5 分鐘時，一次二十分鐘的斷線會讓它回來後再黑五分鐘。
        Assert.Equal(ContinuousSegmentRecorder.BaseRetryDelay, ContinuousSegmentRecorder.RetryDelayFor(1));
        Assert.Equal(
            ContinuousSegmentRecorder.BaseRetryDelay * 2,
            ContinuousSegmentRecorder.RetryDelayFor(2));
        Assert.Equal(TimeSpan.FromSeconds(60), ContinuousSegmentRecorder.MaxRetryDelay);
        Assert.Equal(ContinuousSegmentRecorder.MaxRetryDelay, ContinuousSegmentRecorder.RetryDelayFor(20));
        Assert.Equal(ContinuousSegmentRecorder.MaxRetryDelay, ContinuousSegmentRecorder.RetryDelayFor(500));

        // 上限不是零：退避算到極端值時仍要是一個真的會被排進去的等待。
        Assert.True(ContinuousSegmentRecorder.RetryDelayFor(int.MaxValue) > TimeSpan.Zero);
    }

    [Fact]
    public async Task 停滯重開算失敗所以連續停滯會回報錄影異常()
    {
        // 2026-12-14 現場的形狀：每一輪都是 stalled=True produced=1 exit=0，而舊版的
        // clean 判準只看「有沒有寫出東西」→ 每次都算乾淨 → 從來不累積失敗，
        // 於是「每 33 秒斷一次、索引只有 31–44% 有畫面」完全沒有警示。
        var factory = new FakeFactory();
        var stalls = new List<RecordingStallInfo>();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);
        recorder.RecordingStalled += (_, info) => stalls.Add(info);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);

        for (var i = 0; i < ContinuousSegmentRecorder.FailureReportThreshold; i++)
        {
            var index = i;
            await WaitUntilAsync(
                () => factory.Processes.Count == index + 1,
                $"第 {index + 1} 個行程沒有啟動");

            var dir = Path.GetDirectoryName(factory.Processes[index].StartInfo.ArgumentList[^1])!;
            WriteSegment(dir, $"seg-0438{index}0.mp4.tmp", 4096);
            await WaitUntilAsync(() => Rows().Count == index + 1, $"第 {index + 1} 段沒有進索引");

            // 檔案不再長大，超過停滯門檻：錄影器請 ffmpeg 收尾、重連。
            //
            // 時鐘要持續往前撥，不能只撥一次：基準點（lastGrowth）是錄影器「看到這個
            // 檔案」的同一輪才記下來的，而索引列一出現測試就醒了——CI 上真的發生過
            // 一次，`_log` 寫檔負載下慢了幾個 poll，基準點因此落在撥鐘之後，只撥一次
            // 就永遠等不到「超過 30 秒」，測試紅在逾時而不是判準。
            // 持續撥鐘不影響這條測試守的東西：stall 判定若壞掉，ffmpeg 永遠不會收到
            // 收尾請求，這裡照樣逾時。
            _clock.Now = _clock.Now.Add(ContinuousSegmentRecorder.StallAfter).AddSeconds(2);

            await WaitUntilAsync(
                () =>
                {
                    if (factory.Processes[index].QuitRequestCount == 0)
                    {
                        _clock.Now = _clock.Now.AddSeconds(1);
                    }

                    return factory.Processes[index].QuitRequestCount >= 1;
                },
                $"第 {index + 1} 輪沒有在停滯後收掉行程");
            await WaitUntilAsync(
                () => Rows().Count(r => r.Status == SegmentStatus.Final) == index + 1,
                $"第 {index + 1} 段沒有收尾");
        }

        await WaitUntilAsync(() => stalls.Count == 1, "連續停滯沒有回報錄影異常");
        Assert.Equal(ContinuousSegmentRecorder.FailureReportThreshold, stalls[0].ConsecutiveFailures);

        await recorder.StopAsync();
    }

    [Fact]
    public async Task 有進度但檔案沒長大時不會被判停滯()
    {
        // 2026-12-15 現場：攝影機02／04／08／12 的暫存檔整段停在 28 bytes（只有 ftyp＋空 moov），
        // 舊版只看檔案大小，於是每 30 秒判一次停滯、重連，索引只有一半的時間有畫面。
        // 真相是那些封包沒有 DTS，muxer 無從決定 fragment 邊界，資料全積在記憶體裡等收尾；
        // 而 ffmpeg 的 -progress 在同一段時間照常前進（實測 out_time_us 走到 42 秒）。
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        var proc = factory.Processes[0];
        var progressArg = proc.StartInfo.ArgumentList.ToList().IndexOf("-progress");
        Assert.True(progressArg >= 0, "沒有 -progress：停滯判定只能看檔案大小");
        Assert.Equal("pipe:1", proc.StartInfo.ArgumentList[progressArg + 1]);

        var dir = Path.GetDirectoryName(proc.StartInfo.ArgumentList[^1])!;
        WriteSegment(dir, "seg-0438.mp4.tmp", 28);
        await WaitUntilAsync(() => Rows().Count == 1, "段沒有進索引");

        // 檔案一個位元組都不長，但每 3 秒都有新的媒體時間：這條串流是活的。
        // 一步步推進而不是一次跳過門檻，是因為錄影器每 250ms 才看一次——
        // 一次跳 60 秒會讓「有沒有看到進度」變成排程競賽，測到的就不是判準本身。
        for (var i = 0; i < 20; i++)
        {
            proc.EmitProgress(seconds: 3 * (i + 1));
            _clock.Now = _clock.Now.AddSeconds(3);
            await Task.Delay(ContinuousSegmentRecorder.PollIntervalMs * 2);
        }

        Assert.Equal(0, proc.QuitRequestCount);
        Assert.Null(recorder.LastFailure);
        Assert.Single(Rows());

        await recorder.StopAsync();
    }

    /// <summary>
    /// 連不上的相機要說得出「為什麼」，而下一輪不能沿用上一輪的原因。
    /// </summary>
    /// <remarks>
    /// 現場（2026-12-15 02:21–02:29，攝影機01）：日誌只有
    /// <c>本輪結束 produced=0 exit=-1 stalled=True</c>，四輪一模一樣。真正的線索是
    /// 「90 秒內沒有收到任何影像」——那台相機的 TCP 連線根本沒有建立（手動 ffprobe
    /// 也掛了兩分鐘），stderr 因此完全是空的。原因只寫在 <c>LastFailure</c> 而沒有寫進
    /// 日誌，等於看得到失敗、看不到要修什麼。
    /// <para>
    /// 第二段是同一課的另一半：<c>LastFailure</c> 描述的是「這一輪」，不在每輪開頭清掉就會
    /// 留著上一輪的病名，讓下一輪的失敗被解釋成別的原因。
    /// </para>
    /// </remarks>
    [Fact]
    public async Task 連不上的相機會在日誌裡說出原因且下一輪不會沿用()
    {
        var log = new List<string>();
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: line =>
            {
                lock (log)
                {
                    log.Add(line);
                }
            });

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");

        // 第一輪：連接建立中，逾時門檻內一個檔案都沒有 → 工作階段逾時。
        _clock.Now = _clock.Now.AddSeconds(ContinuousSegmentRecorder.SessionStartTimeout.TotalSeconds + 5);
        await WaitUntilAsync(
            () => Logged(log, "本輪結束 produced=0").Count > 0,
            "沒有等到第一輪結束");

        Assert.Contains(
            $"{ContinuousSegmentRecorder.SessionStartTimeout.TotalSeconds:0} 秒內沒有收到任何影像",
            string.Join('\n', log));

        // 第二輪：相機連上又立刻收線（ffmpeg 以非零碼結束、一個檔都沒有）。
        await WaitUntilAsync(() => factory.Processes.Count == 2, "第二輪沒有重開行程");
        factory.Processes[1].ExitWith(1);
        await WaitUntilAsync(
            () => Logged(log, "本輪結束").Count >= 2,
            "沒有等到第二輪結束");

        var second = Logged(log, "本輪結束")[1];
        Assert.DoesNotContain("沒有收到任何影像", second);

        await recorder.StopAsync();
    }

    [Fact]
    public void 預設診斷日誌有大小上限()
    {
        // 2026-12-15 本機實測：這個檔案 17 小時長到 874 KB（11,531 行），而其他
        // %TEMP%\helivms-*.log 都停在 512 KB。一台相機拔線時每 5–60 秒寫 2–4 行，
        // 一個月可以到幾十 MB——診斷檔不該是那個樣子。
        var path = Path.Combine(Path.GetTempPath(), $"helivms-continuous-{Guid.NewGuid():N}.log");
        try
        {
            // 100 bytes 一行 × 6,000 行 ＝ 600 KB，已超過上限。
            var old = string.Concat(Enumerable.Repeat(new string('x', 99) + Environment.NewLine, 6_000));
            File.WriteAllText(path, old);

            ContinuousSegmentRecorder.AppendLog(path, "最後一行");

            var length = new FileInfo(path).Length;
            Assert.True(
                length <= ContinuousSegmentRecorder.DefaultLogMaxBytes,
                $"預設日誌沒有上限：{length} bytes");
            Assert.Contains("最後一行", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }


    [Fact]
    public async Task 開始後IsRecording為true停止後為false()
    {
        var factory = new FakeFactory();
        await using var recorder = new ContinuousSegmentRecorder(
            _segments,
            factory,
            folderNameFor: _ => "測試頻道",
            clock: () => _clock.Now,
            probeDuration: _ => null,
            retryDelay: _ => TimeSpan.FromMilliseconds(50),
            log: SilentLog);

        Assert.False(recorder.IsRecording);

        await recorder.StartAsync(_channelId, RtspUrl, _recordingsRoot, "main", 60);
        await WaitUntilAsync(() => factory.Processes.Count == 1, "行程沒有啟動");
        Assert.True(recorder.IsRecording);

        await recorder.StopAsync();
        Assert.False(recorder.IsRecording);
    }

    private static List<string> Logged(List<string> log, string needle)
    {
        lock (log)
        {
            return log.Where(l => l.Contains(needle, StringComparison.Ordinal)).ToList();
        }
    }

    private IReadOnlyList<SegmentRecord> Rows()
        => _segments.ListByRange(
            _channelId, "main", _clock.Now.AddHours(-2), _clock.Now.AddHours(2));

    private static void WriteSegment(string dir, string name, int bytes)
        => File.WriteAllBytes(Path.Combine(dir, name), new byte[bytes]);

    private static async Task WaitUntilAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException(message);
    }

    private sealed class MutableClock(DateTime now)
    {
        public DateTime Now { get; set; } = now;
    }

    private sealed class FakeFactory : IProcessFactory
    {
        public List<FakeProcess> Processes { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
        {
            var process = new FakeProcess(startInfo);
            Processes.Add(process);
            return process;
        }
    }

    private sealed class FakeProcess(ProcessStartInfo startInfo) : IProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly WritableStdout _stdout = new();

        public ProcessStartInfo StartInfo { get; } = startInfo;

        public StreamReader StandardOutput => _standardOutput ??= new StreamReader(_stdout);

        private StreamReader? _standardOutput;

        public StreamReader StandardError { get; } = new(new MemoryStream(Encoding.UTF8.GetBytes(string.Empty)));

        /// <summary>模擬 ffmpeg 每隔幾秒吐出的 <c>-progress</c> 區塊。</summary>
        public void EmitProgress(long seconds)
            => _stdout.Write(
                $"out_time_us={seconds * 1000000}\n"
                + $"out_time_ms={seconds * 1000000}\n"
                + "progress=continue\n");

        public bool HasExited { get; private set; }

        public int ExitCode { get; private set; }

        public int QuitRequestCount { get; private set; }

        public Task WaitForExitAsync(CancellationToken cancellationToken = default)
            => _exited.Task.WaitAsync(cancellationToken);

        public void RequestQuit()
        {
            QuitRequestCount++;
            if (HasExited)
            {
                return;
            }

            HasExited = true;
            ExitCode = 0;
            _stdout.End();
            _exited.TrySetResult();
        }

        public void Kill()
        {
            HasExited = true;
            ExitCode = 137;
            _stdout.End();
            _exited.TrySetResult();
        }

        /// <summary>模擬攝影機收掉連線：ffmpeg 以指定退出碼結束。</summary>
        public void ExitWith(int code)
        {
            HasExited = true;
            ExitCode = code;
            _stdout.End();
            _exited.TrySetResult();
        }

        public void Dispose()
        {
            _stdout.End();
        }

        public ValueTask DisposeAsync()
        {
            _stdout.End();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// 可即時寫入的 stdout：ffmpeg 的 <c>-progress</c> 是長駐管線，
    /// 用 <see cref="MemoryStream"/> 寫一次就 EOF，測不到「後續有沒有進度」。
    /// </summary>
    private sealed class WritableStdout : Stream
    {
        private readonly Queue<byte> _buffer = new();
        private readonly SemaphoreSlim _available = new(0);
        private readonly object _gate = new();
        private bool _ended;

        public void Write(string text)
        {
            lock (_gate)
            {
                if (_ended)
                {
                    return;
                }

                foreach (var b in Encoding.UTF8.GetBytes(text))
                {
                    _buffer.Enqueue(b);
                }
            }

            _available.Release();
        }

        /// <summary>行程結束＝管線關閉，讀取端才不會一直等。</summary>
        public void End()
        {
            _ended = true;
            _available.Release();
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                var read = Math.Min(count, _buffer.Count);
                for (var i = 0; i < read; i++)
                {
                    buffer[offset + i] = _buffer.Dequeue();
                }

                return read;
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
