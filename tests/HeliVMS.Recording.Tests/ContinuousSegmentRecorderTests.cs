using System.Diagnostics;
using System.Text;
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
            retryDelay: _ => TimeSpan.FromMilliseconds(50));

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
            retryDelay: _ => TimeSpan.FromMilliseconds(50));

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
            retryDelay: _ => TimeSpan.FromMilliseconds(50));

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
            retryDelay: _ => TimeSpan.FromMilliseconds(50));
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
            retryDelay: _ => TimeSpan.FromMilliseconds(50));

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

        public ProcessStartInfo StartInfo { get; } = startInfo;

        public StreamReader StandardOutput { get; } = new(new MemoryStream());

        public StreamReader StandardError { get; } = new(new MemoryStream(Encoding.UTF8.GetBytes(string.Empty)));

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
            _exited.TrySetResult();
        }

        public void Kill()
        {
            HasExited = true;
            ExitCode = 137;
            _exited.TrySetResult();
        }

        /// <summary>模擬攝影機收掉連線：ffmpeg 以指定退出碼結束。</summary>
        public void ExitWith(int code)
        {
            HasExited = true;
            ExitCode = code;
            _exited.TrySetResult();
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
