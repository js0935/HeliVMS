using System.Text;
using HeliVMS.Media;

namespace HeliVMS.Media.Tests;

/// <summary>
/// RtspClient 的診斷、狀態日誌與生命週期錯誤路徑（§325）：以 cmd stub 取代 ffmpeg／ffprobe，
/// 不需攝影機或硬體。把守：來源尺寸可查、StartAsync 可重複呼叫、RestartAsync 會重開迴圈、
/// 狀態日誌寫入失敗與訂閱者丟例外不得影響拉流、重複 Dispose 不擲例外、無效進度行不算落後。
/// </summary>
[Collection(MediaIoCollection.Name)]
public sealed class RtspClientErrorPathTests
{
    private static readonly byte[] FrameBytes = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12];

    private const string EchoResolution =
        """
        @echo off
        echo {"streams":[{"codec_type":"video","codec_name":"h264","width":2,"height":2,"r_frame_rate":"1/1"}]}
        """;

    private const string Silent =
        """
        @echo off
        ping -n 60 127.0.0.1 >nul
        """;

    private static string EmitOneFrame(string framePath) =>
        $$"""
        @echo off
        type "{{framePath}}"
        ping -n 30 127.0.0.1 >nul
        """;

    private static string InvalidProgressThenFrame(string framePath) =>
        $$"""
        @echo off
        echo out_time_us=N/A 1>&2
        echo out_time_us=0 1>&2
        echo out_time_us= 1>&2
        echo progress=continue 1>&2
        type "{{framePath}}"
        ping -n 30 127.0.0.1 >nul
        """;

    private static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-rtsp-err-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string WriteFrame(string dir)
    {
        var path = Path.Combine(dir, "frame.bin");
        File.WriteAllBytes(path, FrameBytes);
        return path;
    }

    private static string WriteStub(string dir, string name, string body)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, body, Encoding.ASCII);
        return path;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutSeconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task 收到影格後來源尺寸回報探測結果()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var frame = WriteFrame(dir);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", EmitOneFrame(frame));

            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(10),
                FrameTimeout = TimeSpan.FromSeconds(10),
            };

            var got = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            client.FrameDecoded += (_, _) => got.TrySetResult();

            await client.StartAsync();
            await Task.WhenAny(got.Task, Task.Delay(TimeSpan.FromSeconds(20)));

            Assert.True(client.FramesRead >= 1, "應該至少讀到一幀");
            Assert.Equal((2, 2), client.FrameSize);
            Assert.Equal((2, 2), client.SourceSize);

            await client.StopAsync();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task 重複呼叫StartAsync不會重開迴圈()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", Silent);

            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(5),
            };

            await client.StartAsync();
            await client.StartAsync(); // 第二次必須是 no-op，不能多開一條重連迴圈

            await WaitUntilAsync(() => client.State == RtspState.Connecting, 10);
            await client.StopAsync();

            Assert.False(client.IsRunning);
            Assert.Equal(RtspState.Stopped, client.State);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task RestartAsync會停掉再重開迴圈()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var frame = WriteFrame(dir);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", EmitOneFrame(frame));

            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(10),
                FrameTimeout = TimeSpan.FromSeconds(10),
            };

            var got = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            client.FrameDecoded += (_, _) => got.TrySetResult();

            await client.StartAsync();
            await Task.WhenAny(got.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            Assert.True(client.FramesRead >= 1, "重啟前應該先讀到一幀");

            await client.RestartAsync();

            // IsRunning 在解碼行程真正開始串流後才為 true：等它出現再斷言。
            await WaitUntilAsync(() => client.IsRunning, 10);
            Assert.True(client.IsRunning, "RestartAsync 之後迴圈應重新啟動");
            await client.StopAsync();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task 狀態日誌會寫到指定檔案()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", Silent);
            var logPath = Path.Combine(dir, "state.log");

            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(5),
                StateLogPath = logPath,
                Tag = "ch7",
            };

            await client.StartAsync();
            await WaitUntilAsync(() => File.Exists(logPath) && new FileInfo(logPath).Length > 0, 10);
            await client.StopAsync();

            Assert.True(File.Exists(logPath), "狀態日誌應被建立");
            var text = File.ReadAllText(logPath);
            Assert.Contains("rtsp ch7", text, StringComparison.Ordinal);
            Assert.Contains("Connecting", text, StringComparison.Ordinal);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task 狀態日誌寫入失敗不影響拉流()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", Silent);

            // 路徑含 NUL 字元：File.AppendAllText 丟 ArgumentException（不是 BoundedFileLog 吞的
            // IOException／UnauthorizedAccessException），會傳到 AppendStateLog 的 catch，必須被吞掉。
            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(5),
                StateLogPath = Path.Combine(dir, "bad\0name.log"),
            };

            await client.StartAsync();
            await WaitUntilAsync(() => client.State == RtspState.Connecting, 10);
            await client.StopAsync();

            Assert.Equal(RtspState.Stopped, client.State);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task 狀態變更訂閱者丟例外不影響拉流()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", Silent);

            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(5),
            };

            client.StateChanged += (_, _) => throw new InvalidOperationException("訂閱者壞了");

            await client.StartAsync();
            await WaitUntilAsync(() => client.State == RtspState.Connecting, 10);
            await client.StopAsync();

            Assert.Equal(RtspState.Stopped, client.State);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task 重複DisposeAsync不會擲例外()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", Silent);

            var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(5),
            };

            await client.StartAsync();
            await client.DisposeAsync();
            await client.DisposeAsync(); // 第二次必須直接返回

            Assert.Equal(RtspState.Stopped, client.State);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task 進度行的N_A與零值不算落後()
    {
        var dir = NewDir();
        try
        {
            var probe = WriteStub(dir, "ffprobe.cmd", EchoResolution);
            var frame = WriteFrame(dir);
            var ffmpeg = WriteStub(dir, "ffmpeg.cmd", InvalidProgressThenFrame(frame));

            await using var client = new RtspClient("rtsp://10.0.0.1/live.sdp", ffmpeg, probe)
            {
                ProbeTimeout = TimeSpan.FromSeconds(5),
                FirstFrameTimeout = TimeSpan.FromSeconds(10),
                FrameTimeout = TimeSpan.FromSeconds(10),
            };

            var got = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            client.FrameDecoded += (_, _) => got.TrySetResult();

            await client.StartAsync();
            await Task.WhenAny(got.Task, Task.Delay(TimeSpan.FromSeconds(20)));

            Assert.True(client.FramesRead >= 1, "應該至少讀到一幀");
            Assert.Null(client.CurrentStreamBacklog); // N/A、0、空字串都不算進度錨點

            await client.StopAsync();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
