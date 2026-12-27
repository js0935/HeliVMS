using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using HeliVMS.Recording;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 遮蔽（<see cref="RedactionService"/>）與魚眼矯正（<see cref="DewarpService"/>）的 ffmpeg 路徑（§255）。
///
/// <para>
/// §217 的守門測試只釘了「開始跑 ffmpeg 之前」的拒絕條件；本節把兩支服務的行程啟動改成注入
/// <see cref="IProcessFactory"/>（尾端可選參數，正式路徑仍是 <see cref="DefaultProcessFactory"/>），
/// 用假行程驗成功、ffmpeg 失敗（exit != 0 與 stderr 進訊息）、取消（砍行程後丟取消例外）、
/// 部分缺檔時略過並回報進度，以及 SHA-256／輸出檔大小的回傳。不需要真的 ffmpeg 或任何硬體。
/// </para>
/// </summary>
public sealed class RedactionAndDewarpProcessTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly List<string> _tempFiles = [];

    public RedactionAndDewarpProcessTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-redactproc-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _store.Execute(
            "INSERT OR IGNORE INTO channels (id, name, main_rtsp, recording_mode) VALUES (1, 'ch-1', 'rtsp://test/1', 0);");
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        foreach (var file in _tempFiles)
        {
            try { File.Delete(file); } catch { }
        }
    }

    private long FinalSegment(DateTime start, TimeSpan duration, string filePath)
    {
        var id = _segments.BeginSegment(1, "main", filePath, start);
        _segments.CompleteSegment(id, start + duration, 1024, duration.TotalSeconds, "deadbeef");
        return id;
    }

    private string TempFile(string content = "x")
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-proc-{Guid.NewGuid():N}.mp4");
        // 不寫 BOM：檔案大小要剛好等於內容位元組數。
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(content));
        _tempFiles.Add(path);
        return path;
    }

    private sealed class FakeProcess : IProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _autoExit;

        public FakeProcess(bool autoExit, int exitCode, string stderr)
        {
            _autoExit = autoExit;
            ExitCode = exitCode;
            StandardError = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)));
            StandardOutput = new StreamReader(new MemoryStream());
        }

        /// <summary>
        /// 在行程被啟動之後才開始計時（不是建構時）：確保服務的迴圈至少看得到一次「還在跑」，
        /// 進度 50 才會被回報；否則建構到啟動之間的準備時間可能先把假行程「跑完」。
        /// </summary>
        public void StartAutoExit(TimeSpan delay)
        {
            if (!_autoExit)
            {
                return;
            }

            Task.Run(async () =>
            {
                await Task.Delay(delay);
                _exited.TrySetResult();
            });
        }

        public StreamReader StandardOutput { get; }

        public StreamReader StandardError { get; }

        public bool HasExited => Killed || _exited.Task.IsCompleted;

        public int ExitCode { get; }

        public bool Killed { get; private set; }

        public bool Disposed { get; private set; }

        public void RequestQuit()
        {
        }

        public void Kill()
        {
            Killed = true;
            _exited.TrySetResult();
        }

        public Task WaitForExitAsync(CancellationToken cancellationToken = default) => _exited.Task;

        public void Dispose()
        {
            Disposed = true;
            Killed = Killed || _autoExit;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeFactory(FakeProcess process) : IProcessFactory
    {
        public List<ProcessStartInfo> StartInfos { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
        {
            StartInfos.Add(startInfo);
            process.StartAutoExit(TimeSpan.FromMilliseconds(100));
            return process;
        }
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private static RedactionRequest Redaction(string output, DateTime start, bool hash = true)
        => new(
            ChannelId: 1,
            StartUtc: start,
            EndUtc: start.AddMinutes(5),
            OutputPath: output,
            RoIs: [new RedactionRoi(0, 0, 10, 10)],
            GenerateHash: hash);

    private static DewarpRequest Dewarp(string output, DateTime start, bool hash = true)
        => new(
            ChannelId: 1,
            StartUtc: start,
            EndUtc: start.AddMinutes(5),
            OutputPath: output,
            Settings: DewarpSettings.Default,
            GenerateHash: hash);

    // ---- 遮蔽 ----

    [Fact]
    public async Task 遮蔽成功會啟動ffmpeg並回傳大小與SHA256()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("REDACTED");
        var process = new FakeProcess(autoExit: true, exitCode: 0, stderr: string.Empty);
        var factory = new FakeFactory(process);
        var service = new RedactionService(_segments, factory);
        var progress = new List<ExportProgress>();

        var result = await service.RedactAsync(
            Redaction(output, start),
            new SyncProgress<ExportProgress>(progress.Add));

        Assert.Equal(output, result.OutputPath);
        Assert.Equal(8, result.FileSizeBytes);
        Assert.Equal(60, result.DurationSeconds);
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("REDACTED"))).ToLowerInvariant();
        Assert.Equal(expectedHash, result.Sha256);
        Assert.Contains(progress, p => p.Percent == 50);
        Assert.Contains(progress, p => p.Percent == 85);
        Assert.Contains(progress, p => p.Percent == 100);
        var args = Assert.Single(factory.StartInfos).ArgumentList;
        Assert.Contains("-filter_complex", args);
        Assert.Contains(output, args);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task 遮蔽不產生雜湊時不回SHA256()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("REDACTED");
        var service = new RedactionService(_segments, new FakeFactory(new FakeProcess(true, 0, string.Empty)));

        var result = await service.RedactAsync(Redaction(output, start, hash: false));

        Assert.Null(result.Sha256);
        Assert.Equal(8, result.FileSizeBytes);
    }

    [Fact]
    public async Task 遮蔽ffmpeg失敗時訊息帶exit與stderr()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("REDACTED");
        var service = new RedactionService(
            _segments,
            new FakeFactory(new FakeProcess(true, exitCode: 1, stderr: "boom: invalid filter\n")));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.RedactAsync(Redaction(output, start)));

        Assert.Contains("ffmpeg 遮蔽失敗（exit=1）", ex.Message);
        Assert.Contains("boom: invalid filter", ex.Message);
    }

    [Fact]
    public async Task 遮蔽已取消時砍掉行程並丟取消例外()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("REDACTED");
        var process = new FakeProcess(autoExit: false, exitCode: 0, stderr: string.Empty);
        var service = new RedactionService(_segments, new FakeFactory(process));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.RedactAsync(Redaction(output, start), ct: cts.Token));

        Assert.True(process.Killed);
    }

    [Fact]
    public async Task 遮蔽部分缺檔時略過並回報進度後照常成功()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        FinalSegment(start.AddSeconds(60), TimeSpan.FromSeconds(60), Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var output = TempFile("REDACTED");
        var service = new RedactionService(_segments, new FakeFactory(new FakeProcess(true, 0, string.Empty)));
        var progress = new List<ExportProgress>();

        var result = await service.RedactAsync(
            Redaction(output, start),
            new SyncProgress<ExportProgress>(progress.Add));

        Assert.Contains(progress, p => p.Status.Contains("已略過 1 段不存在的錄影。"));
        Assert.Equal(60, result.DurationSeconds);
    }

    // ---- 魚眼矯正 ----

    [Fact]
    public async Task 矯正成功會啟動ffmpeg並回傳大小與SHA256()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("DEWARPED");
        var process = new FakeProcess(autoExit: true, exitCode: 0, stderr: string.Empty);
        var factory = new FakeFactory(process);
        var service = new DewarpService(_segments, factory);
        var progress = new List<ExportProgress>();

        var result = await service.DewarpAsync(
            Dewarp(output, start),
            new SyncProgress<ExportProgress>(progress.Add));

        Assert.Equal(output, result.OutputPath);
        Assert.Equal(8, result.FileSizeBytes);
        Assert.Equal(60, result.DurationSeconds);
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("DEWARPED"))).ToLowerInvariant();
        Assert.Equal(expectedHash, result.Sha256);
        Assert.Contains(progress, p => p.Percent == 50);
        Assert.Contains(progress, p => p.Percent == 85);
        Assert.Contains(progress, p => p.Percent == 100);
        var args = Assert.Single(factory.StartInfos).ArgumentList;
        Assert.Contains("-vf", args);
        Assert.Contains(output, args);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task 矯正不產生雜湊時不回SHA256()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("DEWARPED");
        var service = new DewarpService(_segments, new FakeFactory(new FakeProcess(true, 0, string.Empty)));

        var result = await service.DewarpAsync(Dewarp(output, start, hash: false));

        Assert.Null(result.Sha256);
    }

    [Fact]
    public async Task 矯正ffmpeg失敗時訊息帶exit與stderr()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("DEWARPED");
        var service = new DewarpService(
            _segments,
            new FakeFactory(new FakeProcess(true, exitCode: 2, stderr: "v360: bad params\n")));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.DewarpAsync(Dewarp(output, start)));

        Assert.Contains("ffmpeg 矯正失敗（exit=2）", ex.Message);
        Assert.Contains("v360: bad params", ex.Message);
    }

    [Fact]
    public async Task 矯正已取消時砍掉行程並丟取消例外()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        var output = TempFile("DEWARPED");
        var process = new FakeProcess(autoExit: false, exitCode: 0, stderr: string.Empty);
        var service = new DewarpService(_segments, new FakeFactory(process));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DewarpAsync(Dewarp(output, start), ct: cts.Token));

        Assert.True(process.Killed);
    }

    [Fact]
    public async Task 矯正部分缺檔時略過並回報進度後照常成功()
    {
        var start = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        FinalSegment(start, TimeSpan.FromSeconds(60), TempFile("seg"));
        FinalSegment(start.AddSeconds(60), TimeSpan.FromSeconds(60), Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.mp4"));
        var output = TempFile("DEWARPED");
        var service = new DewarpService(_segments, new FakeFactory(new FakeProcess(true, 0, string.Empty)));
        var progress = new List<ExportProgress>();

        var result = await service.DewarpAsync(
            Dewarp(output, start),
            new SyncProgress<ExportProgress>(progress.Add));

        Assert.Contains(progress, p => p.Status.Contains("已略過 1 段不存在的錄影。"));
        Assert.Equal(60, result.DurationSeconds);
    }

    // ---- 魚眼預覽（RenderPreview，§256） ----

    [Fact]
    public void 預覽成功會啟動ffmpeg並套用矯正filter()
    {
        var output = Path.Combine(Path.GetTempPath(), $"helivms-preview-{Guid.NewGuid():N}.png");
        var process = new FakeProcess(autoExit: true, exitCode: 0, stderr: string.Empty);
        var factory = new FakeFactory(process);

        DewarpService.RenderPreview("C:\\rec\\seg.mp4", DewarpSettings.Default, output, factory);

        var args = Assert.Single(factory.StartInfos).ArgumentList;
        Assert.Contains("-vf", args);
        Assert.Contains("-frames:v", args);
        Assert.Contains(output, args);
        Assert.Contains("C:\\rec\\seg.mp4", args);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 預覽ffmpeg失敗時訊息帶exit與stderr()
    {
        var output = Path.Combine(Path.GetTempPath(), $"helivms-preview-{Guid.NewGuid():N}.png");
        var service = new FakeFactory(new FakeProcess(autoExit: true, exitCode: 3, stderr: "preview boom\n"));

        var ex = Assert.Throws<InvalidOperationException>(
            () => DewarpService.RenderPreview("C:\\rec\\seg.mp4", DewarpSettings.Default, output, service));

        Assert.Contains("ffmpeg 預覽失敗（exit=3）", ex.Message);
        Assert.Contains("preview boom", ex.Message);
    }
}
