using System.Diagnostics;
using System.Text;
using HeliVMS.Recording;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// ffprobe 探測（§292）：以注入行程工廠測 <see cref="MediaIntegrityChecker"/> 的預設探測器
/// （串流有無、非零結束、非 JSON、等待例外、逾時砍程序）與不掛稽核時的 Run。
/// </summary>
public sealed class MediaIntegrityCheckerProbeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _root;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;

    public MediaIntegrityCheckerProbeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-integrity-probe-{Guid.NewGuid():N}.db");
        _root = Path.Combine(Path.GetTempPath(), $"helivms-integrity-probe-files-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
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

        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class FakeProcess : IProcess
    {
        private readonly TaskCompletionSource _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _neverExit;
        private readonly bool _throwOnWait;

        public FakeProcess(
            string stdout,
            string stderr,
            int exitCode,
            bool hasExited = true,
            bool neverExit = false,
            bool throwOnWait = false)
        {
            StandardOutput = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stdout)));
            StandardError = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)));
            ExitCode = exitCode;
            _neverExit = neverExit;
            _throwOnWait = throwOnWait;
            if (hasExited)
            {
                _exit.TrySetResult();
            }
        }

        public StreamReader StandardOutput { get; }

        public StreamReader StandardError { get; }

        public bool HasExited => Killed || _exit.Task.IsCompleted;

        public int ExitCode { get; }

        public bool Killed { get; private set; }

        public bool Disposed { get; private set; }

        public void RequestQuit()
        {
        }

        public void Kill()
        {
            Killed = true;
            _exit.TrySetResult();
        }

        public async Task WaitForExitAsync(CancellationToken cancellationToken = default)
        {
            if (_throwOnWait)
            {
                throw new IOException("wait boom");
            }

            if (_exit.Task.IsCompleted)
            {
                return;
            }

            if (_neverExit)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return;
            }

            await _exit.Task.WaitAsync(cancellationToken);
        }

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeFactory(FakeProcess? process = null, Exception? error = null) : IProcessFactory
    {
        public IProcess Start(ProcessStartInfo startInfo)
        {
            if (error is not null)
            {
                throw error;
            }

            return process!;
        }
    }

    private static bool? Probe(
        string stdout,
        int exitCode = 0,
        bool neverExit = false,
        bool throwOnWait = false,
        Exception? factoryError = null,
        TimeSpan? timeout = null)
    {
        var process = new FakeProcess(stdout, string.Empty, exitCode, hasExited: !neverExit, neverExit: neverExit, throwOnWait: throwOnWait);
        return MediaIntegrityChecker.DefaultIsPlayable(
            "C:\\rec\\a.mp4",
            new FakeFactory(process, factoryError),
            timeout ?? TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void 預設探測器有視訊串流回true而無串流或非陣列回false()
    {
        Assert.True(Probe("{\"streams\":[{\"codec_type\":\"video\"}]}"));
        Assert.False(Probe("{\"streams\":[]}"));
        Assert.False(Probe("{}"));
        Assert.False(Probe("{\"streams\":\"video\"}"));
    }

    [Fact]
    public void 預設探測器非零結束回false()
    {
        Assert.False(Probe("{\"streams\":[{\"codec_type\":\"video\"}]}", exitCode: 1));
    }

    [Fact]
    public void 預設探測器啟動失敗或輸出非JSON或等待例外回null()
    {
        Assert.Null(Probe("{}", factoryError: new InvalidOperationException("no ffprobe")));
        Assert.Null(Probe("not json"));
        Assert.Null(Probe("{}", throwOnWait: true));
    }

    [Fact]
    public void 預設探測器逾時會砍掉探測程序並回null()
    {
        var process = new FakeProcess(string.Empty, string.Empty, 0, hasExited: false, neverExit: true);

        var result = MediaIntegrityChecker.DefaultIsPlayable(
            "C:\\rec\\a.mp4",
            new FakeFactory(process),
            TimeSpan.FromMilliseconds(50));

        Assert.Null(result);
        Assert.True(process.Killed);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 不掛稽核時Run仍會標記已檢查且不寫稽核()
    {
        var now = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
        var file = Path.Combine(_root, "seg.mp4");
        File.WriteAllBytes(file, new byte[16]);
        var id = _segments.BeginSegment(1, "main", file, now);
        _segments.CompleteSegment(id, now.AddSeconds(60), 16, 60, "sha");

        var report = new MediaIntegrityChecker(_segments, _ => false).Run(now, 10);

        Assert.Equal(1, report.Checked);
        Assert.Equal(1, report.Corrupt);
        Assert.True(report.AnySuspicious);
        Assert.Empty(new AuditLogRepository(_store).List(new AuditLogQuery { Action = "recording.integrity" }));
        Assert.Empty(_segments.ListFinalUnchecked(10));
    }
}
