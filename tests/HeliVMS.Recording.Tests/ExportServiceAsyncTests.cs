using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using HeliVMS.Recording;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 匯出主流程（§291）：用可注入的 <see cref="IProcessFactory"/> 取代真的 ffmpeg，覆蓋略過缺檔、
/// 進度回報、浮水印／遮蔽參數組合、SHA-256 與簽章收據、ffmpeg 失敗與取消路徑。
/// </summary>
public sealed class ExportServiceAsyncTests : IDisposable
{
    private static readonly DateTime Base = new(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly List<string> _tempFiles = [];
    private readonly List<string> _tempDirs = [];

    public ExportServiceAsyncTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-export-async-{Guid.NewGuid():N}.db");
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
            foreach (var path in new[] { file, file + ".sha256", file + ".receipt.json" })
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        foreach (var dir in _tempDirs)
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    private long FinalSegment(DateTime start, double seconds, string filePath)
    {
        var id = _segments.BeginSegment(1, "main", filePath, start);
        _segments.CompleteSegment(id, start.AddSeconds(seconds), 1024, seconds, "deadbeef");
        return id;
    }

    private string TempFile(string content = "x")
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-exp-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(content));
        _tempFiles.Add(path);
        return path;
    }

    private string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-expdir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private sealed class FakeProcess : IProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeProcess(int exitCode, string stderr, bool hasExited = true)
        {
            ExitCode = exitCode;
            StandardError = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)));
            StandardOutput = new StreamReader(new MemoryStream());
            if (hasExited)
            {
                _exited.TrySetResult();
            }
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

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeFactory(FakeProcess process, Action<ProcessStartInfo>? onStart = null) : IProcessFactory
    {
        public List<IReadOnlyList<string>> Args { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
        {
            Args.Add(startInfo.ArgumentList.ToList());
            onStart?.Invoke(startInfo);
            return process;
        }
    }

    private sealed class SyncProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    [Fact]
    public async Task 匯出成功時會略過缺檔建立輸出與SHA256與收據並回報進度()
    {
        var segA = TempFile("A");
        var missing = Path.Combine(Path.GetTempPath(), $"helivms-missing-{Guid.NewGuid():N}.mp4");
        var segB = TempFile("B");
        FinalSegment(Base, 10, segA);
        FinalSegment(Base.AddSeconds(10), 10, missing);
        FinalSegment(Base.AddSeconds(20), 10, segB);
        var output = Path.Combine(TempDir(), "out.mp4");
        var process = new FakeProcess(0, string.Empty);
        var factory = new FakeFactory(process, _ => File.WriteAllText(output, "EXPORTED"));
        var service = new ExportService(_store, factory);
        var progress = new List<ExportProgress>();

        var result = await service.ExportAsync(
            new ExportRequest(1, Base.AddSeconds(5), Base.AddSeconds(25), output, null, true),
            new SyncProgress<ExportProgress>(progress.Add));

        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("EXPORTED"))).ToLowerInvariant();
        Assert.Equal(output, result.OutputPath);
        Assert.Equal(expectedHash, result.Sha256Hash);
        Assert.Equal(8, result.FileSizeBytes);
        Assert.Equal(10, result.DurationSeconds, 3);
        Assert.True(File.Exists(output));
        Assert.Equal($"{expectedHash}  out.mp4{Environment.NewLine}", File.ReadAllText(output + ".sha256"));
        Assert.True(File.Exists(ExportReceiptCodec.ReceiptPath(output)));
        Assert.Contains(progress, p => p.Percent == 4 && p.Status.Contains("已略過 1 段"));
        Assert.Contains(progress, p => p.Percent == 5);
        Assert.Contains(progress, p => p.Percent == 10 && p.Status.Contains("2 段"));
        Assert.Contains(progress, p => p.Percent == 85);
        Assert.Contains(progress, p => p.Percent == 95);
        Assert.Contains(progress, p => p.Percent == 100);

        var args = Assert.Single(factory.Args).ToList();
        var ss = args.IndexOf("-ss");
        var t = args.IndexOf("-t");
        var i = args.IndexOf("-i");
        Assert.True(ss > 0 && t > 0 && i > 0);
        Assert.Equal("5", args[ss + 1]);
        Assert.Equal("10", args[t + 1]);
        Assert.True(ss < i);
        Assert.Equal("concat", args[args.IndexOf("-f") + 1]);
        Assert.DoesNotContain("-vf", args);
        Assert.DoesNotContain("-filter_complex", args);
        Assert.Equal(output, args[^1]);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task 匯出依浮水印與遮蔽選項組合ffmpeg參數()
    {
        FinalSegment(Base, 10, TempFile("A"));

        var output1 = Path.Combine(TempDir(), "wm.mp4");
        var process1 = new FakeProcess(0, string.Empty);
        var factory1 = new FakeFactory(process1, _ => File.WriteAllText(output1, "X"));
        var result1 = await new ExportService(_store, factory1).ExportAsync(
            new ExportRequest(1, Base, Base.AddSeconds(10), output1, "機密", false));
        Assert.Null(result1.Sha256Hash);
        Assert.False(File.Exists(output1 + ".sha256"));
        Assert.False(File.Exists(ExportReceiptCodec.ReceiptPath(output1)));
        var args1 = string.Join(" ", Assert.Single(factory1.Args));
        Assert.Contains("-vf drawtext=", args1);
        Assert.Contains("text='機密'", args1);
        Assert.DoesNotContain("-filter_complex", args1);

        var output2 = Path.Combine(TempDir(), "roi.mp4");
        var process2 = new FakeProcess(0, string.Empty);
        var factory2 = new FakeFactory(process2, _ => File.WriteAllText(output2, "X"));
        await new ExportService(_store, factory2).ExportAsync(
            new ExportRequest(1, Base, Base.AddSeconds(10), output2, "機密", false, [new RedactionRoi(1, 2, 3, 4)]));
        var args2 = Assert.Single(factory2.Args).ToList();
        var fc2 = args2[args2.IndexOf("-filter_complex") + 1];
        Assert.Contains("[redact]drawtext=", fc2);
        Assert.Equal("[vout]", args2[args2.IndexOf("-map") + 1]);
        Assert.Equal("0:a?", args2[args2.IndexOf("-map", args2.IndexOf("-map") + 1) + 1]);
        Assert.DoesNotContain("-vf", args2);

        var output3 = Path.Combine(TempDir(), "roi-only.mp4");
        var process3 = new FakeProcess(0, string.Empty);
        var factory3 = new FakeFactory(process3, _ => File.WriteAllText(output3, "X"));
        await new ExportService(_store, factory3).ExportAsync(
            new ExportRequest(1, Base, Base.AddSeconds(10), output3, null, false, [new RedactionRoi(1, 2, 3, 4)]));
        var args3 = Assert.Single(factory3.Args).ToList();
        Assert.Equal(
            RedactionFilter.Build([new RedactionRoi(1, 2, 3, 4)]),
            args3[args3.IndexOf("-filter_complex") + 1]);
    }

    [Fact]
    public async Task ffmpeg失敗時例外帶出結束碼與去識別化stderr()
    {
        FinalSegment(Base, 10, TempFile("A"));
        var output = Path.Combine(TempDir(), "fail.mp4");
        var process = new FakeProcess(3, "rtsp://admin:secret@cam/stream failed\n");
        var factory = new FakeFactory(process);
        var progress = new List<ExportProgress>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExportService(_store, factory).ExportAsync(
                new ExportRequest(1, Base, Base.AddSeconds(10), output, null, true),
                new SyncProgress<ExportProgress>(progress.Add)));

        Assert.Contains("exit=3", ex.Message);
        Assert.Contains("failed", ex.Message);
        Assert.DoesNotContain("secret", ex.Message);
        Assert.DoesNotContain(progress, p => p.Percent >= 85);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task 取消時會砍掉匯出程序並丟出取消例外()
    {
        FinalSegment(Base, 10, TempFile("A"));
        var output = Path.Combine(TempDir(), "cancel.mp4");
        var process = new FakeProcess(0, string.Empty, hasExited: false);
        var factory = new FakeFactory(process);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ExportService(_store, factory).ExportAsync(
                new ExportRequest(1, Base, Base.AddSeconds(10), output, null, false),
                ct: cts.Token));

        Assert.True(process.Killed);
        Assert.True(process.Disposed);
    }

    [Fact]
    public async Task 所有錄影檔都不在磁碟時丟例外且不啟動ffmpeg()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"helivms-missing-{Guid.NewGuid():N}.mp4");
        FinalSegment(Base, 10, missing);
        var output = Path.Combine(TempDir(), "none.mp4");
        var process = new FakeProcess(0, string.Empty);
        var factory = new FakeFactory(process);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new ExportService(_store, factory).ExportAsync(
                new ExportRequest(1, Base, Base.AddSeconds(10), output, null, true)));

        Assert.Contains("已不存在於磁碟", ex.Message);
        Assert.Empty(factory.Args);
    }
}
