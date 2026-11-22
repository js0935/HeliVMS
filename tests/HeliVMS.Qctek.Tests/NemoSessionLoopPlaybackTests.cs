using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 回放交棒的端到端守門：QCC 點回放時，OPENFILE 成功回覆之後<b>同一條連線</b>必須
/// 立刻改成 FRAM 幀流。之前 <see cref="NemoSessionLoop"/> 只處理 Live／Ptz 的交棒，
/// <see cref="QctekSessionResult.Playback"/> 被丟掉——QCC 收到 OK 之後等不到任何影格，
/// 兩邊日誌都乾淨，症狀就是「點回放永遠黑屏」。
/// </summary>
public sealed class NemoSessionLoopPlaybackTests
{
    private static readonly DateTime Start = new(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task 回放開檔成功後同一條連線會改送FRAM而不是留在命令狀態機()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var segment = new QctekPlaybackSegment(
                2, Start, @"C:\rec\a.mp4", SizeBytes: 1234, DurationSeconds: 60,
                FrameTimes: [0.0, 0.1]);
            var context = new PlaybackContext(segment);
            var logs = new ConcurrentQueue<string>();
            var server = accepted.GetStream();

            var run = Task.Run(() =>
                NemoSessionLoop.RunSync(server, [], "test", context, s => logs.Enqueue(s)));

            var wire = client.GetStream();
            await SendAsync(wire, "OPENFILE 2026 11 10 2\0"u8.ToArray(), timeout.Token);

            // 27 bytes 原始挑戰，無 NUL。
            var challenge = await ReadExactlyAsync(wire, QctekChallenge.TotalLength, timeout.Token);
            Assert.Equal(QctekChallenge.TotalLength, challenge.Length);

            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("QCV8001_AUTH_SENDCODE 0123456789abcdef0123456789abcdef\0"),
                timeout.Token);

            var ok = await ReadUntilNulAsync(wire, timeout.Token);
            Assert.StartsWith("OK ", ok, StringComparison.Ordinal);

            // 關鍵：OK 之後同一條連線必須開始送回放影格（不是等下一條文字命令）。
            var frames = new List<Frame>();
            frames.Add(await ReadFrameAsync(wire, timeout.Token));
            frames.Add(await ReadFrameAsync(wire, timeout.Token));

            Assert.Equal(2, frames.Count);
            Assert.All(frames, f => Assert.Equal(0, f.Status));
            Assert.Equal(new DateTimeOffset(Start).ToUnixTimeSeconds(), frames[0].UnixSeconds);
            Assert.Equal(0u, frames[0].MicroSeconds);
            Assert.Equal(100_000u, frames[1].MicroSeconds);
            Assert.Contains((byte)0x67, frames[0].Payload); // SPS
            Assert.Contains((byte)0x65, frames[0].Payload); // IDR

            // 「已交棒回放通道」必須在日誌裡：黑屏時這是唯一能區分
            // 「開檔 OK 但沒交棒」與「交棒了但 ffmpeg 沒出影格」的證據。
            Assert.Contains(logs, s => s.Contains("回放通道", StringComparison.Ordinal));

            await SendAsync(wire, "CLOSEFILE\0"u8.ToArray(), timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class PlaybackContext(QctekPlaybackSegment segment) : IQctekDeviceContext
    {
        public string ServerVersion => "QCV8001";
        public int ChannelCount => 3;
        public IReadOnlyList<string> ChannelNames => ["CH1", "CH2", "CH3"];
        public int MaxStreams => 2;
        public bool HasVnc => false;
        public bool TryAuthenticate(string user, string password) => true;
        public bool IsKnownUser(string user) => true;
        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream) => null;
        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month) => new bool[31];
        public IReadOnlyList<byte> GetRecordingHourMatrix(int channelIndex, int year, int month) => new byte[768];
        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit) => QctekEventPage.Empty;

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc)
            => channelIndex == segment.ChannelIndex && segment.StartUtc >= fromUtc ? segment : null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc)
            => channelIndex == segment.ChannelIndex && segment.StartUtc <= fromUtc ? segment : null;

        public IQctekLiveSource? CreatePlaybackSource(string filePath)
            => new FakeSource(
            [
                0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f,
                0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80,
                0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11,
                0x00, 0x00, 0x00, 0x01, 0x41, 0x9a, 0x22, 0x33,
            ]);

        private sealed class FakeSource(byte[] annexB) : IQctekLiveSource
        {
            private readonly MemoryStream _stream = new(annexB);
            public Stream Output => _stream;
            public ValueTask DisposeAsync()
            {
                _stream.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed record Frame(int Channel, ushort Status, long UnixSeconds, uint MicroSeconds, byte[] Payload);

    private static async Task<Frame> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, ct);
        var channel = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4));
        var status = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6));
        if (status != 0)
        {
            return new Frame(channel, status, 0, 0, []);
        }

        var media = new byte[QctekLivePackets.MediaHeaderLength];
        await stream.ReadExactlyAsync(media, ct);
        var video = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x08));
        var block1 = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x0c));
        var block2 = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x10));
        var payload = new byte[block1 + block2 + video];
        await stream.ReadExactlyAsync(payload, ct);
        return new Frame(
            channel,
            status,
            BinaryPrimitives.ReadInt64LittleEndian(media.AsSpan(0x18)),
            BinaryPrimitives.ReadUInt32LittleEndian(media.AsSpan(0x14)),
            payload);
    }

    private static async Task<byte[]> ReadExactlyAsync(Stream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer, ct);
        return buffer;
    }

    private static async Task<string> ReadUntilNulAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            await stream.ReadExactlyAsync(one, ct);
            if (one[0] == 0)
            {
                return Encoding.ASCII.GetString([.. bytes]);
            }

            bytes.Add(one[0]);
        }
    }

    private static Task SendAsync(Stream stream, byte[] bytes, CancellationToken ct)
        => stream.WriteAsync(bytes.AsMemory(), ct).AsTask();
}
