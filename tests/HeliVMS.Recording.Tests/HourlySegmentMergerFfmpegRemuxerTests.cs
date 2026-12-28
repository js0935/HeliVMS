using System.Diagnostics;
using System.Text;
using HeliVMS.Recording;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// ffmpeg remuxer 實作（§292）：以注入行程工廠測 concat 清單、參數、診斷行、失敗與逾時，
/// 不執行真的 ffmpeg。
/// </summary>
public sealed class HourlySegmentMergerFfmpegRemuxerTests : IDisposable
{
    private readonly List<string> _tempDirs = [];

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    private string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-remux-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private sealed class FakeProcess : IProcess
    {
        private readonly TaskCompletionSource _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _neverExit;

        public FakeProcess(string stdout, string stderr, int exitCode, bool hasExited = true, bool neverExit = false)
        {
            StandardOutput = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stdout)));
            StandardError = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stderr)));
            ExitCode = exitCode;
            _neverExit = neverExit;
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

    private sealed class FakeFactory(FakeProcess? process = null, Exception? error = null, Action<ProcessStartInfo>? onStart = null)
        : IProcessFactory
    {
        public List<IReadOnlyList<string>> Args { get; } = [];

        public IProcess Start(ProcessStartInfo startInfo)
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

    [Fact]
    public void Remux會寫concat清單並帶正確參數且清掉清單檔()
    {
        var outputTmp = Path.Combine(TempDir(), "merged.mp4.tmp");
        var listPath = outputTmp + ".concat.txt";
        string? listContent = null;
        var process = new FakeProcess(string.Empty, "\n  first error line  \nsecond\n", 0);
        var factory = new FakeFactory(process, onStart: startInfo =>
        {
            var args = startInfo.ArgumentList.ToList();
            var i = args.IndexOf("-i");
            if (i >= 0 && File.Exists(args[i + 1]))
            {
                listContent = File.ReadAllText(args[i + 1]);
            }
        });
        var remuxer = new HourlySegmentMerger.FfmpegRemuxer(factory, _ => 12.5, TimeSpan.FromSeconds(5));

        remuxer.Remux([@"C:\rec\cam's\a.mp4", @"C:\rec\b.mp4"], outputTmp);

        Assert.NotNull(listContent);
        Assert.Contains("file 'C:\\rec\\cam'\\''s\\a.mp4'", listContent);
        Assert.Contains("file 'C:\\rec\\b.mp4'", listContent);
        Assert.False(File.Exists(listPath));
        var args = Assert.Single(factory.Args).ToList();
        Assert.Equal("concat", args[args.IndexOf("-f") + 1]);
        Assert.Equal("0", args[args.IndexOf("-safe") + 1]);
        Assert.Equal(listPath, args[args.IndexOf("-i") + 1]);
        Assert.Equal("copy", args[args.IndexOf("-c") + 1]);
        Assert.Equal("mp4", args[args.IndexOf("-f", args.IndexOf("-f") + 1) + 1]);
        Assert.Equal(outputTmp, args[^1]);
        Assert.Equal("first error line", remuxer.LastDiagnostics);
        Assert.Equal(12.5, remuxer.ProbeDurationSeconds("whatever"));
        Assert.True(process.Disposed);
    }

    [Fact]
    public void Remux在空輸入時丟例外且不啟動ffmpeg()
    {
        var outputTmp = Path.Combine(TempDir(), "merged.mp4.tmp");
        var factory = new FakeFactory(new FakeProcess(string.Empty, string.Empty, 0));
        var remuxer = new HourlySegmentMerger.FfmpegRemuxer(factory, _ => null, TimeSpan.FromSeconds(5));

        Assert.Throws<InvalidOperationException>(() => remuxer.Remux([], outputTmp));
        Assert.Empty(factory.Args);
    }

    [Fact]
    public void Remux在ffmpeg失敗時帶結束碼與截斷stderr()
    {
        var outputTmp = Path.Combine(TempDir(), "merged.mp4.tmp");
        var stderr = new string('x', 500) + "\n";
        var process = new FakeProcess(string.Empty, stderr, 2);
        var factory = new FakeFactory(process);
        var remuxer = new HourlySegmentMerger.FfmpegRemuxer(factory, _ => null, TimeSpan.FromSeconds(5));

        var ex = Assert.Throws<InvalidOperationException>(() => remuxer.Remux([@"C:\rec\a.mp4"], outputTmp));

        Assert.Contains("ffmpeg merge failed (2)", ex.Message);
        Assert.Contains(new string('x', 400), ex.Message);
        Assert.DoesNotContain(new string('x', 401), ex.Message);
        Assert.Equal(new string('x', 200), remuxer.LastDiagnostics);
        Assert.False(File.Exists(outputTmp + ".concat.txt"));
    }

    [Fact]
    public void Remux在stderr只有空白時診斷為null()
    {
        var outputTmp = Path.Combine(TempDir(), "merged.mp4.tmp");
        var factory = new FakeFactory(new FakeProcess(string.Empty, "\n   \n", 0));
        var remuxer = new HourlySegmentMerger.FfmpegRemuxer(factory, _ => null, TimeSpan.FromSeconds(5));

        remuxer.Remux([@"C:\rec\a.mp4"], outputTmp);

        Assert.Null(remuxer.LastDiagnostics);
    }

    [Fact]
    public void Remux逾時會砍掉程序並丟例外且清掉清單()
    {
        var outputTmp = Path.Combine(TempDir(), "merged.mp4.tmp");
        var process = new FakeProcess(string.Empty, string.Empty, 0, hasExited: false, neverExit: true);
        var factory = new FakeFactory(process);
        var remuxer = new HourlySegmentMerger.FfmpegRemuxer(factory, _ => null, TimeSpan.FromMilliseconds(50));

        var ex = Assert.Throws<InvalidOperationException>(() => remuxer.Remux([@"C:\rec\a.mp4"], outputTmp));

        Assert.Contains("timed out", ex.Message);
        Assert.True(process.Killed);
        Assert.True(process.Disposed);
        Assert.False(File.Exists(outputTmp + ".concat.txt"));
    }

    [Fact]
    public void Remux啟動失敗時例外往上丟且清掉清單()
    {
        var outputTmp = Path.Combine(TempDir(), "merged.mp4.tmp");
        var factory = new FakeFactory(error: new InvalidOperationException("ffmpeg boom"));
        var remuxer = new HourlySegmentMerger.FfmpegRemuxer(factory, _ => null, TimeSpan.FromSeconds(5));

        var ex = Assert.Throws<InvalidOperationException>(() => remuxer.Remux([@"C:\rec\a.mp4"], outputTmp));

        Assert.Contains("ffmpeg boom", ex.Message);
        Assert.False(File.Exists(outputTmp + ".concat.txt"));
    }
}
