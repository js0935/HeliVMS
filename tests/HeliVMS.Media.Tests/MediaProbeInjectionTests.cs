using System.Diagnostics;
using System.Text;
using HeliVMS.Media;

namespace HeliVMS.Media.Tests;

/// <summary>
/// 媒體探測／取影的行程注入測試（§293）：不跑真 ffprobe／ffmpeg，覆蓋
/// <see cref="MediaDurationProbe"/>、<see cref="FrameTimestamps"/>、<see cref="SnapshotGrabber"/> 的成功／失敗／逾時／取消路徑。
/// </summary>
public sealed class MediaProbeInjectionTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    public void Dispose()
    {
        foreach (var file in _tempFiles)
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private sealed class FakeProcess : IMediaProcess
    {
        private readonly bool _neverExit;
        private readonly bool _waitResult;
        private readonly bool _throwOnKill;

        public FakeProcess(
            string stdout,
            string stderr,
            int exitCode,
            bool exited = true,
            bool neverExit = false,
            bool throwOnKill = false)
        {
            StandardOutput = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stdout)));
            StandardError = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)));
            ExitCode = exitCode;
            _neverExit = neverExit;
            _throwOnKill = throwOnKill;
            _waitResult = !neverExit && exited;
        }

        public StreamReader StandardOutput { get; }

        public StreamReader StandardError { get; }

        public bool HasExited => Killed || !_neverExit;

        public int ExitCode { get; }

        public bool Killed { get; private set; }

        public bool Disposed { get; private set; }

        public bool WaitForExit(int milliseconds)
        {
            if (!_neverExit)
            {
                return _waitResult;
            }

            Thread.Sleep(Math.Min(milliseconds, 10));
            return false;
        }

        public void Kill()
        {
            if (_throwOnKill)
            {
                throw new InvalidOperationException("kill failed");
            }

            Killed = true;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeFactory(FakeProcess? process = null, Exception? error = null, Action<ProcessStartInfo>? onStart = null)
        : IMediaProcessFactory
    {
        public List<IReadOnlyList<string>> Args { get; } = [];

        public IMediaProcess Start(ProcessStartInfo startInfo)
        {
            if (error is not null)
            {
                throw error;
            }

            Args.Add(startInfo.ArgumentList.ToList());
            onStart?.Invoke(startInfo);
            return process!;
        }
    }

    private string TempPath(string suffix)
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-media-{Guid.NewGuid():N}{suffix}");
        _tempFiles.Add(path);
        return path;
    }

    [Fact]
    public void 長度探測成功時解析秒數並帶正確參數()
    {
        var process = new FakeProcess("45.303220\n", string.Empty, 0);
        var factory = new FakeFactory(process);

        var seconds = MediaDurationProbe.ProbeSecondsCore("C:\\rec\\a.mp4", null, TimeSpan.FromSeconds(1), factory);

        Assert.Equal(45.303220, seconds!.Value, 6);
        var args = Assert.Single(factory.Args).ToList();
        Assert.Equal("-v", args[0]);
        Assert.Equal("error", args[1]);
        Assert.Equal("-show_entries", args[2]);
        Assert.Equal("format=duration", args[3]);
        Assert.Equal("-of", args[4]);
        Assert.Equal("default=noprint_wrappers=1:nokey=1", args[5]);
        Assert.Equal("C:\\rec\\a.mp4", args[^1]);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 長度探測非零結束或啟動失敗或空白路徑回null()
    {
        Assert.Null(MediaDurationProbe.ProbeSecondsCore(
            "a.mp4", null, TimeSpan.FromSeconds(1), new FakeFactory(new FakeProcess("45\n", string.Empty, 1))));
        Assert.Null(MediaDurationProbe.ProbeSecondsCore(
            "a.mp4", null, TimeSpan.FromSeconds(1), new FakeFactory(error: new InvalidOperationException("no ffprobe"))));
        Assert.Throws<ArgumentException>(() =>
            MediaDurationProbe.ProbeSecondsCore("  ", null, null, new FakeFactory(new FakeProcess("1\n", string.Empty, 0))));
    }

    [Fact]
    public void 長度探測逾時會砍掉程序並回null即使砍程序失敗()
    {
        var process = new FakeProcess(string.Empty, string.Empty, 0, neverExit: true);
        var result = MediaDurationProbe.ProbeSecondsCore(
            "a.mp4", null, TimeSpan.FromMilliseconds(20), new FakeFactory(process));

        Assert.Null(result);
        Assert.True(process.Killed);
        Assert.True(process.Disposed);

        var stubborn = new FakeProcess(string.Empty, string.Empty, 0, neverExit: true, throwOnKill: true);
        Assert.Null(MediaDurationProbe.ProbeSecondsCore(
            "a.mp4", null, TimeSpan.FromMilliseconds(20), new FakeFactory(stubborn)));
        Assert.False(stubborn.Killed);
    }

    [Fact]
    public void 影格時間戳成功時排序並帶正確參數()
    {
        var process = new FakeProcess("0.133\n0.000\n0.067\n", string.Empty, 0);
        var factory = new FakeFactory(process);

        var times = FrameTimestamps.ReadCore("C:\\rec\\a.mp4", null, TimeSpan.FromSeconds(1), factory);

        Assert.Equal([0.0, 0.067, 0.133], times);
        var args = Assert.Single(factory.Args).ToList();
        Assert.Equal("-select_streams", args[2]);
        Assert.Equal("v:0", args[3]);
        Assert.Equal("-show_entries", args[4]);
        Assert.Equal("packet=pts_time", args[5]);
        Assert.Equal("-of", args[6]);
        Assert.Equal("csv=p=0", args[7]);
        Assert.Equal("C:\\rec\\a.mp4", args[^1]);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 影格時間戳非零結束或啟動失敗或空白路徑回空清單()
    {
        Assert.Empty(FrameTimestamps.ReadCore(
            "a.mp4", null, TimeSpan.FromSeconds(1), new FakeFactory(new FakeProcess("0.1\n", string.Empty, 1))));
        Assert.Empty(FrameTimestamps.ReadCore(
            "a.mp4", null, TimeSpan.FromSeconds(1), new FakeFactory(error: new InvalidOperationException("no ffprobe"))));
        Assert.Throws<ArgumentException>(() =>
            FrameTimestamps.ReadCore("", null, null, new FakeFactory(new FakeProcess(string.Empty, string.Empty, 0))));
    }

    [Fact]
    public void 影格時間戳逾時會砍掉程序並回空清單()
    {
        var process = new FakeProcess(string.Empty, string.Empty, 0, neverExit: true);
        var times = FrameTimestamps.ReadCore("a.mp4", null, TimeSpan.FromMilliseconds(20), new FakeFactory(process));

        Assert.Empty(times);
        Assert.True(process.Killed);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 取影成功時建立輸出且只有RTSP來源加rtsp參數()
    {
        var fileOutput = TempPath(".jpg");
        var fileProcess = new FakeProcess(string.Empty, string.Empty, 0);
        var fileFactory = new FakeFactory(fileProcess, onStart: _ => File.WriteAllText(fileOutput, "jpg"));

        SnapshotGrabber.GrabCore("C:\\rec\\a.mp4", fileOutput, null, TimeSpan.FromSeconds(1), default, fileFactory);

        Assert.True(File.Exists(fileOutput));
        var fileArgs = Assert.Single(fileFactory.Args).ToList();
        Assert.Equal("-rw_timeout", fileArgs[0]);
        Assert.Equal("1000000", fileArgs[1]);
        Assert.DoesNotContain("-rtsp_transport", fileArgs);
        Assert.Equal("-frames:v", fileArgs[fileArgs.IndexOf("-frames:v")]);
        Assert.Equal("1", fileArgs[fileArgs.IndexOf("-frames:v") + 1]);
        Assert.Equal("2", fileArgs[fileArgs.IndexOf("-q:v") + 1]);
        Assert.Equal(fileOutput, fileArgs[^1]);

        var rtspOutput = TempPath(".jpg");
        var rtspProcess = new FakeProcess(string.Empty, string.Empty, 0);
        var rtspFactory = new FakeFactory(rtspProcess, onStart: _ => File.WriteAllText(rtspOutput, "jpg"));

        SnapshotGrabber.GrabCore("rtsp://host/stream", rtspOutput, null, TimeSpan.FromSeconds(1), default, rtspFactory);

        var rtspArgs = Assert.Single(rtspFactory.Args).ToList();
        Assert.Equal("tcp", rtspArgs[rtspArgs.IndexOf("-rtsp_transport") + 1]);
    }

    [Fact]
    public void 取影取消時砍掉程序並丟取消例外()
    {
        var output = TempPath(".jpg");
        var process = new FakeProcess(string.Empty, string.Empty, 0, neverExit: true);
        var factory = new FakeFactory(process);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            SnapshotGrabber.GrabCore("rtsp://host/stream", output, null, TimeSpan.FromSeconds(5), cts.Token, factory));

        Assert.True(process.Killed);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 取影逾時時砍掉程序且訊息不洩漏帳密()
    {
        var output = TempPath(".jpg");
        var process = new FakeProcess(string.Empty, string.Empty, 0, neverExit: true);
        var factory = new FakeFactory(process);

        var ex = Assert.Throws<TimeoutException>(() =>
            SnapshotGrabber.GrabCore("rtsp://admin:secret@host/stream", output, null, TimeSpan.FromMilliseconds(30), default, factory));

        Assert.Contains("取影逾時", ex.Message);
        Assert.Contains("rtsp://host/stream", ex.Message);
        Assert.DoesNotContain("secret", ex.Message);
        Assert.True(process.Killed);
        Assert.True(process.Disposed);

        var stubborn = new FakeProcess(string.Empty, string.Empty, 0, neverExit: true, throwOnKill: true);
        Assert.Throws<TimeoutException>(() =>
            SnapshotGrabber.GrabCore("rtsp://host/stream", output, null, TimeSpan.FromMilliseconds(30), default, new FakeFactory(stubborn)));
    }

    [Fact]
    public void 取影非零結束或沒有輸出檔或啟動失敗或空白路徑會丟例外()
    {
        var output = TempPath(".jpg");
        var failed = new FakeProcess(string.Empty, string.Empty, 2);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            SnapshotGrabber.GrabCore("rtsp://admin:secret@host/stream", output, null, TimeSpan.FromSeconds(1), default, new FakeFactory(failed)));
        Assert.Contains("取影失敗", ex.Message);
        Assert.DoesNotContain("secret", ex.Message);

        var noFile = new FakeProcess(string.Empty, string.Empty, 0);
        Assert.Throws<InvalidOperationException>(() =>
            SnapshotGrabber.GrabCore("C:\\rec\\a.mp4", output, null, TimeSpan.FromSeconds(1), default, new FakeFactory(noFile)));

        Assert.Throws<InvalidOperationException>(() =>
            SnapshotGrabber.GrabCore("C:\\rec\\a.mp4", output, null, TimeSpan.FromSeconds(1), default, new FakeFactory(error: new InvalidOperationException("boom"))));

        Assert.Throws<ArgumentException>(() =>
            SnapshotGrabber.GrabCore(" ", output, null, null, default, new FakeFactory(noFile)));
        Assert.Throws<ArgumentException>(() =>
            SnapshotGrabber.GrabCore("C:\\rec\\a.mp4", " ", null, null, default, new FakeFactory(noFile)));
    }
}
