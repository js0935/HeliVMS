using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HeliVMS.Rtc;

namespace HeliVMS.Rtc.Tests;

/// <summary>
/// <see cref="ChannelRuntime"/> 的故障回報與音訊回呼路徑（§325）：以反射注入 publisher 狀態，
/// 不拉 ffmpeg；音訊回呼走真的 loopback RTP 封包。
/// </summary>
[Collection(RtcIoCollection.Name)]
public sealed class ChannelRuntimeFaultTests
{
    private static readonly FieldInfo PublisherField =
        typeof(ChannelRuntime).GetField("_publisher", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly FieldInfo StateField =
        typeof(LivePublisher).GetField("<State>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly FieldInfo ExitCodeField =
        typeof(LivePublisher).GetField("_exitCode", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly FieldInfo StderrField =
        typeof(LivePublisher).GetField("_stderr", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo WaitForFirstPacketMethod =
        typeof(ChannelRuntime).GetMethod("WaitForFirstPacketAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static LivePublisher FaultedPublisher(int? exitCode, string? lastError)
    {
        var publisher = new LivePublisher(new WhepOptions(), LiveEncodeOptions.Default);
        StateField.SetValue(publisher, PublisherState.Faulted);
        if (exitCode is { } code)
        {
            ExitCodeField.SetValue(publisher, code);
        }

        if (!string.IsNullOrEmpty(lastError))
        {
            ((RedactingErrorBuffer)StderrField.GetValue(publisher)!).Append(lastError);
        }

        return publisher;
    }

    private static byte[] Packet(byte payloadType, ushort sequenceNumber, uint ssrc = 0x03E8CAFE)
    {
        var packet = new byte[RtpHeader.FixedHeaderSize + 5];
        packet[0] = 0x80;
        packet[1] = (byte)(0x80 | payloadType);
        packet[2] = (byte)(sequenceNumber >> 8);
        packet[3] = (byte)sequenceNumber;
        packet[8] = (byte)(ssrc >> 24);
        packet[9] = (byte)(ssrc >> 16);
        packet[10] = (byte)(ssrc >> 8);
        packet[11] = (byte)ssrc;
        packet[16] = 0x65;
        return packet;
    }

    [Fact]
    public async Task 等待首包時publisher故障會回報ffmpeg結束原因()
    {
        // 有 LastError → 用最後一行 stderr 當原因（遮蔽後的內容）。
        await using var runtime = new ChannelRuntime(
            7,
            new WhepOptions { PublisherStartTimeout = TimeSpan.FromMilliseconds(50) },
            (_, _, _) => { });
        var publisher = FaultedPublisher(exitCode: 1, lastError: "rtsp auth failed");
        PublisherField.SetValue(runtime, publisher);

        Assert.Equal("rtsp auth failed", runtime.Problem);

        var firstPacket = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = (Task)WaitForFirstPacketMethod.Invoke(runtime, [firstPacket, CancellationToken.None])!;
        var ex = await Assert.ThrowsAsync<PublisherStartException>(() => task);

        Assert.Contains("rtsp auth failed", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 等待首包時publisher故障沒有stderr會回報結束碼()
    {
        // 沒有 stderr 但有結束碼 → 訊息帶結束碼。
        await using var runtime = new ChannelRuntime(
            7,
            new WhepOptions { PublisherStartTimeout = TimeSpan.FromMilliseconds(50) },
            (_, _, _) => { });
        var publisher = FaultedPublisher(exitCode: 7, lastError: null);
        PublisherField.SetValue(runtime, publisher);

        Assert.Equal("ffmpeg 已結束（代碼 7）。", runtime.Problem);

        var firstPacket = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = (Task)WaitForFirstPacketMethod.Invoke(runtime, [firstPacket, CancellationToken.None])!;
        var ex = await Assert.ThrowsAsync<PublisherStartException>(() => task);

        Assert.Contains("代碼 7", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 等待首包時publisher故障且沒有結束碼會回報未知()
    {
        // 沒有 stderr、也沒有結束碼 → 明確說「未知」，不能空字串。
        await using var runtime = new ChannelRuntime(
            7,
            new WhepOptions { PublisherStartTimeout = TimeSpan.FromMilliseconds(50) },
            (_, _, _) => { });
        var publisher = FaultedPublisher(exitCode: null, lastError: null);
        PublisherField.SetValue(runtime, publisher);

        Assert.Equal("ffmpeg 已結束。", runtime.Problem);

        var firstPacket = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = (Task)WaitForFirstPacketMethod.Invoke(runtime, [firstPacket, CancellationToken.None])!;
        var ex = await Assert.ThrowsAsync<PublisherStartException>(() => task);

        Assert.Contains("未知", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 既有publisher已停止時再次開流會先拆除再重建()
    {
        // 第一次啟動的 publisher 從未進入串流（狀態停在 Stopped）：第二次要求開流時
        // 必須先 TeardownAsync 收掉舊的 ingest／publisher，再重新排一次 starter。
        var starts = 0;
        await using var runtime = new ChannelRuntime(
            7,
            new WhepOptions { PublisherStartTimeout = TimeSpan.FromMilliseconds(50) },
            (_, _, _) => { });

        PublisherStarter starter = (_, _, _, _) =>
        {
            Interlocked.Increment(ref starts);
            return Task.FromResult<PublisherStartException?>(null);
        };

        await Assert.ThrowsAsync<PublisherStartException>(
            () => runtime.EnsurePublisherAsync(new ChannelSource(7, "rtsp://camera/stream"), starter, CancellationToken.None));
        Assert.Equal(1, starts);

        // 第二次：舊 publisher 狀態 Stopped → 走 TeardownAsync 分支後再啟動。
        var second = await Assert.ThrowsAsync<PublisherStartException>(
            () => runtime.EnsurePublisherAsync(new ChannelSource(7, "rtsp://camera/stream"), starter, CancellationToken.None));
        Assert.Equal(2, starts);
        Assert.Contains("RTP", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 音訊封包會送進音訊回呼()
    {
        var audioSeen = new TaskCompletionSource<(int Channel, RtpHeader Header)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await using var runtime = new ChannelRuntime(
            7,
            new WhepOptions { PublisherStartTimeout = TimeSpan.FromSeconds(5) },
            (_, _, _) => { },
            audioSink: (channel, header, _) => audioSeen.TrySetResult((channel, header)));

        await runtime.EnsurePublisherAsync(
            new ChannelSource(7, "rtsp://camera/stream"),
            async (publisher, rtpTarget, _, token) =>
            {
                using var udp = new UdpClient();
                await udp.SendAsync(Packet(LiveEncodeOptions.PayloadType, 1), rtpTarget, token);
                await udp.SendAsync(
                    Packet(LiveEncodeOptions.AudioPayloadType, 1),
                    publisher.AudioTarget!,
                    token);
                return null;
            },
            CancellationToken.None);

        var (channel, header) = await audioSeen.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(7, channel);
        Assert.Equal(1, header.SequenceNumber);
        Assert.True(runtime.AudioPacketsReceived >= 1, "音訊 ingest 應計到至少一個封包");
    }
}
