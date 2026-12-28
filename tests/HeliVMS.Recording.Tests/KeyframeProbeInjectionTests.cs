using System.Diagnostics;
using System.Text;
using HeliVMS.Media;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 關鍵幀探測的行程注入測試（§294）：不跑真 ffprobe，覆蓋
/// <see cref="KeyframeProbe.ProbeCore"/> 的成功／非零結束／逾時／啟動失敗與欄序解析邊界。
/// </summary>
public sealed class KeyframeProbeInjectionTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"helivms-kf-inj-{Guid.NewGuid():N}.mp4");

    public KeyframeProbeInjectionTests()
    {
        File.WriteAllBytes(_file, [0, 1, 2, 3]);
    }

    public void Dispose()
    {
        try { File.Delete(_file); } catch (IOException) { }
    }

    private sealed class FakeProcess : IMediaProcess
    {
        private readonly bool _neverExit;
        private readonly bool _throwOnKill;

        public FakeProcess(string stdout, int exitCode, bool neverExit = false, bool throwOnKill = false)
        {
            StandardOutput = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(stdout)));
            StandardError = new StreamReader(new MemoryStream());
            ExitCode = exitCode;
            _neverExit = neverExit;
            _throwOnKill = throwOnKill;
        }

        public StreamReader StandardOutput { get; }

        public StreamReader StandardError { get; }

        public bool HasExited => Killed || !_neverExit;

        public int ExitCode { get; }

        public bool Killed { get; private set; }

        public bool Disposed { get; private set; }

        public bool WaitForExit(int milliseconds) => !_neverExit;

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

    private sealed class FakeFactory(FakeProcess? process = null, Exception? error = null) : IMediaProcessFactory
    {
        public List<IReadOnlyList<string>> Args { get; } = [];

        public IMediaProcess Start(ProcessStartInfo startInfo)
        {
            if (error is not null)
            {
                throw error;
            }

            Args.Add(startInfo.ArgumentList.ToList());
            return process!;
        }
    }

    [Fact]
    public void 關鍵幀探測成功時解析並帶正確參數()
    {
        var process = new FakeProcess("0.0,K,512\n2.0,K,8192\n", 0);
        var factory = new FakeFactory(process);

        var rows = KeyframeProbe.ProbeCore(_file, null, TimeSpan.FromSeconds(1), factory);

        Assert.Equal([0.0, 2.0], rows.Select(r => r.TimeSec).ToArray());
        Assert.Equal([512, 8192], rows.Select(r => r.MoofOffset).ToArray());
        var args = Assert.Single(factory.Args).ToList();
        Assert.Equal("-show_entries", args[4]);
        Assert.Equal("packet=pts_time,pos,flags", args[5]);
        Assert.Equal("-of", args[6]);
        Assert.Equal("csv=p=0", args[7]);
        Assert.Equal(_file, args[^1]);
        Assert.True(process.Disposed);
    }

    [Fact]
    public void 關鍵幀探測非零結束或檔案不存在或啟動失敗回空清單()
    {
        Assert.Empty(KeyframeProbe.ProbeCore(
            _file, null, TimeSpan.FromSeconds(1), new FakeFactory(new FakeProcess("0.0,K,512\n", 1))));
        Assert.Empty(KeyframeProbe.ProbeCore(
            Path.Combine(Path.GetTempPath(), $"helivms-kf-none-{Guid.NewGuid():N}.mp4"),
            null,
            TimeSpan.FromSeconds(1),
            new FakeFactory(new FakeProcess("0.0,K,512\n", 0))));
        Assert.Empty(KeyframeProbe.ProbeCore(
            _file, null, TimeSpan.FromSeconds(1), new FakeFactory(error: new InvalidOperationException("no ffprobe"))));
    }

    [Fact]
    public void 關鍵幀探測逾時會砍掉程序並回空清單即使砍程序失敗()
    {
        var process = new FakeProcess(string.Empty, 0, neverExit: true);
        var rows = KeyframeProbe.ProbeCore(_file, null, TimeSpan.FromMilliseconds(20), new FakeFactory(process));

        Assert.Empty(rows);
        Assert.True(process.Killed);
        Assert.True(process.Disposed);

        var stubborn = new FakeProcess(string.Empty, 0, neverExit: true, throwOnKill: true);
        Assert.Empty(KeyframeProbe.ProbeCore(_file, null, TimeSpan.FromMilliseconds(20), new FakeFactory(stubborn)));
        Assert.False(stubborn.Killed);
    }

    [Fact]
    public void 封包欄序無法辨識時回false且位移與旗標歸零()
    {
        Assert.False(KeyframeProbe.TryReadPacketColumns("K__", "K__", out var pos, out var flags));
        Assert.Equal(0, pos);
        Assert.Equal(string.Empty, flags);
        Assert.False(KeyframeProbe.TryReadPacketColumns("123", "456", out _, out _));
    }
}
