using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// QCC 遠端回放通道：段與段的接續、以及 FRAM 上的錄影時刻。
/// </summary>
/// <remarks>
/// <para>
/// 這兩件事在畫面上都不會報錯——QCC 只會「播完一段就停住」或「進度條走的時間和畫面
/// 對不上」，兩邊日誌都乾淨。所以用 loopback 的 <see cref="TcpListener"/> 真的跑一次
/// <see cref="QctekPlaybackSession.RunSync"/>，把寫出去的 FRAM 讀回來驗時戳。
/// </para>
/// <para>
/// 假的 H.264 素材只需要 NAL 型別正確：SPS／PPS 建立參數集，接著 N 個 slice 的第一個
/// macroblock bit（<c>content[1] &amp; 0x80</c>）成立，分組器才會把上一格收成一個 AU。
/// </para>
/// </remarks>
public sealed class QctekPlaybackSessionTests
{
    // ── 測試素材 ────────────────────────────────────────────────────────────

    private static byte[] SpSc() => [0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f];
    private static byte[] PpSc() => [0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80];
    private static byte[] IdrSc() => [0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11];
    private static byte[] SliceSc() => [0x00, 0x00, 0x00, 0x01, 0x41, 0x9a, 0x22, 0x33];

    /// <summary>
    /// 產生 Annex-B 流：每 <paramref name="keyframeInterval"/> 幀一個 IDR（關鍵影格），
    /// 其餘為 P 影格。預設 interval=10 對應 KeyframeTimes [0,10,20,30] 等測試場景。
    /// </summary>
    private static byte[] AnnexB(int frames, int keyframeInterval = 10)
    {
        var payload = new List<byte>();
        payload.AddRange(SpSc());
        payload.AddRange(PpSc());
        for (var i = 0; i < frames; i++)
        {
            payload.AddRange(i % keyframeInterval == 0 ? IdrSc() : SliceSc());
        }
        return [.. payload];
    }

    private sealed class FakeSource(byte[] annexB) : IQctekLiveSource
    {
        private readonly MemoryStream _stream = new(annexB);

        public int Disposed { get; private set; }

        public Stream Output => _stream;

        public ValueTask DisposeAsync()
        {
            Disposed++;
            _stream.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// 像真的 ffmpeg 一樣「一次只寫一格、隔一段時間再寫下一格」的來源。
    /// Windows 匿名管線預設 4 KB、360p 一格約 2–4 KB，所以沒有預讀時每一個 READFILE
    /// 都可能撞上一次寫入（實測伺服器端每格平均「做」3 ms 就是這個等待）。
    /// </summary>
    private sealed class PacedSource(byte[] annexB, TimeSpan interval) : IQctekLiveSource
    {
        private readonly PacedStream _stream = new(annexB, interval);

        public Stream Output => _stream;

        public ValueTask DisposeAsync()
        {
            _stream.Dispose();
            return ValueTask.CompletedTask;
        }

        private sealed class PacedStream(byte[] data, TimeSpan interval) : Stream
        {
            private const int FrameBytes = 12;
            private int _offset;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => data.Length;

            public override long Position
            {
                get => _offset;
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_offset >= data.Length)
                {
                    return 0;
                }

                Thread.Sleep(interval);
                var n = Math.Min(Math.Min(count, FrameBytes), data.Length - _offset);
                Array.Copy(data, _offset, buffer, offset, n);
                _offset += n;
                return n;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    private sealed class PlaybackContext : IQctekDeviceContext
    {
        public IReadOnlyList<QctekPlaybackSegment> Segments { get; init; } = [];

        /// <summary>回放通道實際問過的「從這一刻找段」（依序）。</summary>
        public ConcurrentQueue<DateTime> CoverLookups { get; } = new();

        public ConcurrentQueue<DateTime> FromLookups { get; } = new();

        public Func<string, double, IQctekLiveSource?>? SourceFactory { get; init; }

        /// <summary>
        /// 「從這一刻找段」的另一個來源（測試用）。正式查詢是對索引的即時查詢，
        /// 續讀需要的正是「同一段重新探測後的版本」——用 <see cref="Segments"/> 快照
        /// 模擬會讓測試只能驗第一次查詢，驗不到檔案長大後的新影格清單。
        /// </summary>
        public Func<int, DateTime, QctekPlaybackSegment?>? CoverLookup { get; init; }

        public string ServerVersion => "QCV8001";

        public int ChannelCount => 1;

        public IReadOnlyList<string> ChannelNames => ["攝影機001"];

        public int MaxStreams => 2;

        public bool HasVnc => false;

        public bool TryAuthenticate(string user, string password) => true;

        public bool IsKnownUser(string user) => true;

        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream) => null;

        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month) => new bool[31];

        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day) => new byte[768];

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc)
        {
            CoverLookups.Enqueue(fromUtc);
            return CoverLookup?.Invoke(channelIndex, fromUtc)
                ?? Segments.FirstOrDefault(segment => segment.StartUtc <= fromUtc && fromUtc < EndOf(segment));
        }

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc)
        {
            FromLookups.Enqueue(fromUtc);
            return Segments.FirstOrDefault(segment => segment.StartUtc >= fromUtc);
        }

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc)
            => QctekPlaybackWindow.FirstInHour(
                Segments.Where(segment => segment.StartUtc < hourStartUtc.AddHours(1)),
                hourStartUtc);

        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit)
            => QctekEventPage.Empty;

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => SourceFactory?.Invoke(filePath, seekSeconds);

        /// <summary>
        /// 段尾的口徑必須與產品程式碼的 <c>SegmentEndOf</c> 一致（檔案時間戳優先、
        /// 索引段長只接受合理值）——這個 stub 就是測試的判準，寫成「永遠相信索引」
        /// 會讓壞值測試變成無限迴圈（測到的其實是 stub 自己）。
        /// </summary>
        private static DateTime EndOf(QctekPlaybackSegment segment)
        {
            if (segment.FrameTimes is { Count: > 0 } times && times[^1] > 0)
            {
                return segment.StartUtc.AddSeconds(times[^1]);
            }

            return segment.StartUtc.AddSeconds(segment.DurationSeconds is > 0 and <= 3660
                ? segment.DurationSeconds
                : 300);
        }
        public DateTime? LatestRecordingUtc(int channelIndex) => null;

    }

    /// <summary>可觀察模擬牆鐘的 pacing：Sleep 直接推進時鐘並累加等待量，不真正等待。</summary>
    private sealed class SimulatedPacing
    {
        private readonly object _gate = new();
        private DateTime _now = new(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);
        private int _sleptMs;
        private int _sleepCalls;

        public int LeadMs { get; init; } = QctekPlaybackPacer.DefaultLeadMs;

        public int MaxWaitMs { get; init; } = QctekPlaybackPacer.DefaultMaxWaitMs;

        public QctekPlaybackPacing Pacing => new()
        {
            LeadMs = LeadMs,
            MaxWaitMs = MaxWaitMs,
            Clock = () =>
            {
                lock (_gate)
                {
                    return _now;
                }
            },
            Sleep = ms =>
            {
                lock (_gate)
                {
                    _now = _now.AddMilliseconds(ms);
                    _sleptMs += ms;
                    _sleepCalls++;
                }
            },
        };

        public int SleptMs
        {
            get
            {
                lock (_gate)
                {
                    return _sleptMs;
                }
            }
        }

        public int SleepCalls
        {
            get
            {
                lock (_gate)
                {
                    return _sleepCalls;
                }
            }
        }
    }

    /// <summary>
    /// 第一次 Sleep 就通知測試並等放行：讓測試在伺服器正卡在 pacing 等待時送命令，
    /// 驗證等待能被命令打斷而不是等滿才處理。
    /// </summary>
    private sealed class GatedPacing : IDisposable
    {
        private DateTime _now = new(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);

        public TaskCompletionSource EnteredSleep { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim ReleaseSleep { get; } = new(false);

        public QctekPlaybackPacing Pacing => new()
        {
            Clock = () => _now,
            Sleep = ms =>
            {
                EnteredSleep.TrySetResult();
                ReleaseSleep.Wait(TimeSpan.FromSeconds(5));
                _now = _now.AddMilliseconds(ms);
            },
        };

        public void Dispose()
        {
            ReleaseSleep.Dispose();
        }
    }

    // ── 通道測試工具 ────────────────────────────────────────────────────────

    /// <summary>真的跑一次回放通道（loopback TCP），每一格先用 READFILE 索取，讀回 <paramref name="expectedFrames"/> 個 FRAM。</summary>
    private static async Task<List<Frame>> PlayAsync(
        PlaybackContext context,
        int expectedFrames,
        Action<string>? log = null,
        QctekPlaybackPacing? pacing = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var serverStream = accepted.GetStream();
            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    serverStream, context.Segments[0], context, log,
                    pacing: pacing ?? NoWaitPlaybackPacing.Create()));

            var wire = client.GetStream();
            var frames = new List<Frame>();
            while (frames.Count < expectedFrames)
            {
                await SendReadFileAsync(wire, timeout.Token);
                frames.Add(await ReadFrameAsync(wire, timeout.Token));
            }

            await SendCloseFileAsync(wire, timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
            return frames;
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>送一筆 demand：<c>READFILE\0</c>。QCC 的 dvrProxy_pb::ReadFile 就是發這個命令等一格 FRAM。</summary>
    private static Task SendReadFileAsync(Stream wire, CancellationToken ct)
        => wire.WriteAsync("READFILE\0"u8.ToArray(), ct).AsTask();

    private static Task SendSeekFileAsync(Stream wire, long milliseconds, CancellationToken ct)
        => wire.WriteAsync(Encoding.ASCII.GetBytes($"SEEKFILE {milliseconds}\0"), ct).AsTask();

    private static Task SendCloseFileAsync(Stream wire, CancellationToken ct)
        => wire.WriteAsync("CLOSEFILE\0"u8.ToArray(), ct).AsTask();

    /// <summary>
    /// 真的跑一次回放通道，每格先用 READFILE 索取，把幀流<b>讀到對端關閉</b>為止——用來驗
    /// 「最後一格有沒有送出去」：少送一格時迴圈不會報錯，只是少一幀，等固定幀數的版本會卡到逾時才紅。
    /// </summary>
    private static async Task<List<Frame>> PlayToEndAsync(
        PlaybackContext context,
        int liveEdgeHoldMs = 20_000,
        Action<string>? log = null,
        Func<DateTime>? clock = null,
        QctekPlaybackPacing? pacing = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();

        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
            {
                try
                {
                    QctekPlaybackSession.RunSync(
                        accepted.GetStream(), context.Segments[0], context, log,
                        liveEdgeHoldMs: liveEdgeHoldMs, clock: clock,
                        pacing: pacing ?? NoWaitPlaybackPacing.Create());
                }
                finally
                {
                    // 回放結束就關閉伺服器端：客戶端才看得到 EOF（測試要讀到「沒有下一幀」）。
                    accepted.GetStream().Dispose();
                }
            });

            var frames = new List<Frame>();
            try
            {
                var wire = client.GetStream();
                while (true)
                {
                    // pull ????? READFILE ??????
                    await SendReadFileAsync(wire, timeout.Token);
                    var f = await ReadFrameAsync(wire, timeout.Token);
                    // QC_Server FUN_18000bd90 (REA 568c0ce2): 無資料回 NO DATA。
                    // 回 NO DATA 後通道仍存活，客戶端可送 CLOSEFILE 結束。
                    if (f.Status == 0xFFFF)
                    {
                        await SendCloseFileAsync(wire, timeout.Token);
                        break;
                    }
                    frames.Add(f);
                }
            }
            catch (EndOfStreamException)
            {
                // 對端播完（再也找不到段）並關閉連線：正常的結束方式。
            }

            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
            return frames;
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed record Frame(int Channel, ushort Status, byte[] Media, byte[] Payload)
    {
        public long UnixSeconds => BinaryPrimitives.ReadInt64LittleEndian(Media.AsSpan(0x18));

        public uint MicroSeconds => BinaryPrimitives.ReadUInt32LittleEndian(Media.AsSpan(0x14));
    }

    private static async Task<Frame> ReadFrameAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        await stream.ReadExactlyAsync(header, ct);
        // QC_Server FUN_18000bd90 (REA 568c0ce2): 無資料回 "NO DATA\0"（8 bytes），不是 FRAM。
        if (header.AsSpan().StartsWith("NO DATA"u8))
        {
            return new Frame(0, 0xFFFF, [], []);
        }

        var channel = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4));
        var status = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6));
        if (status != 0)
        {
            return new Frame(channel, status, [], []);
        }

        var media = new byte[QctekLivePackets.MediaHeaderLength];
        await stream.ReadExactlyAsync(media, ct);
        var video = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x08));
        var block1 = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x0c));
        var block2 = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x10));
        var payload = new byte[block1 + block2 + video];
        await stream.ReadExactlyAsync(payload, ct);
        return new Frame(channel, status, media, payload);
    }

    /// <summary>
    /// 開一條 loopback 回放通道跑 <paramref name="script"/>，結束後送 CLOSEFILE 收尾。
    /// </summary>
    private static async Task WithPlaybackSessionAsync(
        PlaybackContext context,
        DateTime? seekBaseUtc,
        Func<Stream, CancellationToken, Task> script,
        Action<string>? log = null,
        int liveEdgeHoldMs = 20_000,
        Func<DateTime>? clock = null,
        QctekPlaybackPacing? pacing = null)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), context.Segments[0], context, log, seekBaseUtc,
                    liveEdgeHoldMs, clock, pacing: pacing ?? NoWaitPlaybackPacing.Create()));

            var wire = client.GetStream();
            await script(wire, timeout.Token);

            await SendCloseFileAsync(wire, timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static DateTime InstantOf(Frame frame)
        => DateTimeOffset.FromUnixTimeSeconds(frame.UnixSeconds)
            .AddTicks(frame.MicroSeconds * 10)
            .UtcDateTime;

    private static void AssertFrameInstant(Frame frame, DateTime segmentStart, int auIndex, IReadOnlyList<double>? frameTimes = null)
    {
        // 回放 FRAM 的時戳是「錄影時刻」：QCC 的 playhead／SEEKFILE／OSD 全部以錄影時刻
        // 運算。2026-11-28 實機：蓋牆鐘時（playhead 在 19:53:40、幀戳在 20:04）QCC 對每條
        // 回放連線收一格就 RST、12 格全黑——live 的「對牆鐘調速」不適用於回放通道。
        var expected = frameTimes is { Count: > 0 } && auIndex < frameTimes.Count
            ? segmentStart.AddSeconds(frameTimes[auIndex])
            : segmentStart.AddMilliseconds(auIndex * 33);
        var ts = DateTimeOffset.FromUnixTimeSeconds(frame.UnixSeconds).AddTicks(frame.MicroSeconds * 10);
        Assert.Equal(new DateTimeOffset(expected).ToUnixTimeMilliseconds(), ts.ToUnixTimeMilliseconds());
    }

    private static readonly DateTime Start = new(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);

    // ── 預讀 ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task 背景預讀讓一次要五格不必等管線()
    {
        // 現場（2026-12-17）：QCC 十格同時回放，每一輪讀十格；伺服器日誌每格平均
        // 「做」3 ms 就是卡在等 ffmpeg 的 stdout（Windows 匿名管線 4 KB，一次寫入
        // 常常只有一格）。預讀執行緒先把資料讀進來之後，QCC 要的格應該已經是現成的。
        // 來源每 150 ms 才產出一格：等 1500 ms 讓預讀先跑（約 10 格），再一次要 5 格——
        // 有預讀是立刻（量到 2 ms，門檻留到 200 ms 以耐 CI 負載），沒有預讀是
        // 4 × 150 = 600 ms 起跳。
        var context = new PlaybackContext
        {
            Segments = [new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60)],
            SourceFactory = (_, _) => new PacedSource(
                AnnexB(frames: 30, keyframeInterval: 30), TimeSpan.FromMilliseconds(150)),
        };

        await WithPlaybackSessionAsync(context, null, async (wire, ct) =>
        {
            await SendReadFileAsync(wire, ct);
            _ = await ReadFrameAsync(wire, ct);      // 第一格：等來源產出

            await Task.Delay(1500, ct);              // 預讀先跑約 10 格

            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < 5; i++)
            {
                await SendReadFileAsync(wire, ct);
                _ = await ReadFrameAsync(wire, ct);
            }

            watch.Stop();
            Assert.True(
                watch.ElapsedMilliseconds < 200,
                $"五格花了 {watch.ElapsedMilliseconds} ms：READFILE 仍在等管線（預讀沒有生效）。");
        });
    }

    // ── 段與段 ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task 段尾以段自己的長度接下一段而不是固定五分鐘()
    {
        // 分段長度可設 5–600 秒（預設 300）。舊版把「下一段從哪裡接」硬寫成 300 秒：
        // 設 60 秒時每播完一段就往前跳 4 分鐘，被跳過的整段錄影永遠播不到，
        // 而畫面上只看到「跳到別的時刻」。
        var first = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60);
        var second = new QctekPlaybackSegment(0, Start.AddSeconds(60), @"C:\rec\b.mp4", DurationSeconds: 60);
        var context = new PlaybackContext
        {
            Segments = [first, second],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: 2);

        Assert.Equal(2, frames.Count);
        Assert.Contains(Start.AddSeconds(60), context.CoverLookups);
        Assert.DoesNotContain(Start.AddSeconds(300), context.CoverLookups);
        AssertFrameInstant(frames[1], Start.AddSeconds(60), auIndex: 0);
    }

    [Fact]
    public async Task 段長未知時退回五分鐘接段()
    {
        // 舊索引／沒有 end_time 的段：沒有段長可用時維持原本的 5 分鐘假設，
        // 不要讓「不知道」變成「留在同一段重播」。
        var first = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4");
        var second = new QctekPlaybackSegment(0, Start.AddSeconds(300), @"C:\rec\b.mp4");
        var context = new PlaybackContext
        {
            Segments = [first, second],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: 2);

        Assert.Equal(2, frames.Count);
        Assert.Contains(Start.AddSeconds(300), context.CoverLookups);
    }

    [Fact]
    public async Task 段長是壞掉的牆鐘值時退回五分鐘而不是跳到好幾小時後()
    {
        // 索引的 duration_sec 曾是牆鐘（程序排程時間）：睡眠或校時之後會長成 6853 秒
        // 這種值（實測存在）。照它接段的話，下一段直接跳到好幾個小時之後——
        // QCC 的時間軸上是一大片空白，而且「跳過去」的那一段其實存在。
        var first = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 6853);
        var second = new QctekPlaybackSegment(0, Start.AddSeconds(300), @"C:\rec\b.mp4", DurationSeconds: 60);
        var context = new PlaybackContext
        {
            Segments = [first, second],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: 2);

        Assert.Equal(2, frames.Count);
        Assert.Contains(Start.AddSeconds(300), context.CoverLookups);
        Assert.DoesNotContain(Start.AddSeconds(6853), context.CoverLookups);
    }

    [Fact]
    public async Task 段尾以檔案最後一格為準而不是索引的段長()
    {
        // 索引段長是牆鐘（含連線暖機與攝影機停頓），檔案時間戳才是內容：
        // 實測健康攝影機差 0.6 秒，停頓過的可差到 12 秒。用索引接段會讓下一段的
        // FRAM 時戳憑空往前跳，QCC 的進度條與 OSD 都與畫面不一致。
        var first = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 400, FrameTimes: [0.0, 2.0]);
        var second = new QctekPlaybackSegment(0, Start.AddSeconds(2), @"C:\rec\b.mp4", DurationSeconds: 60);
        var context = new PlaybackContext
        {
            Segments = [first, second],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: 2);

        Assert.Equal(2, frames.Count);
        Assert.Contains(Start.AddSeconds(2), context.CoverLookups);
        Assert.DoesNotContain(Start.AddSeconds(400), context.CoverLookups);
    }

    // ── 正在錄的 tmp 段 ────────────────────────────────────────────────────

    /// <summary>在暫存檔尾端追加位元組（模擬 ffmpeg 還在寫）；持有寫入權。</summary>
    private static void Grow(string path, int bytes)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        stream.Write(new byte[bytes]);
    }

    private static string NewTemporarySegmentPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "helivms-qctek-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "seg-184014453.mp4.tmp");
    }

    [Fact]
    public async Task tmp段讀到現在寫到的位置後會在檔案長大時續讀而不是回NO_DATA()
    {
        // 現場形狀（2026-12-14 02:40 探針，ch4＝頻道119）：一段 seg-183513110.mp4 播到尾端，
        // 下一個 seg-184014453.mp4.tmp 18:40:14Z 才開始寫，中間連續三次 READFILE 都拿到
        // NO DATA。QCC 的讀檔器把 NO DATA 當讀檔失敗（QC_IPCAM_Aver.dll 回 -200 →
        // access_remote.cpp(L:536) program fail!），操作員看到的是「播到最近的一段就停住」，
        // 而 REC 一直正常、兩邊日誌只有 NO DATA 那一行。
        //
        // 續讀不是跳轉：不套 QCC 的 prime gate（QCC 已經在播），落點是「已送出時刻之前的
        // 最後一個關鍵影格」，重開的 ffmpeg 會從那裡開始輸出，送過的影格由 FrameReader 丟掉。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            var times = new[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5 };
            var keyframes = new[] { 0.0, 0.2 };
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60, FrameTimes: times[..4], KeyframeTimes: keyframes);
            var refreshed = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60, FrameTimes: times, KeyframeTimes: keyframes);

            var sourceCalls = new ConcurrentQueue<(string Path, double Seek)>();
            var sources = new Queue<byte[]>(
            [
                // 第一次：檔案目前有 0.0–0.3 四格（每兩格一個關鍵影格）。
                AnnexB(frames: 4, keyframeInterval: 2),
                // 續讀：ffmpeg 從 0.2 的關鍵影格開始，重播 0.2／0.3，再給新寫入的 0.4／0.5。
                AnnexB(frames: 4, keyframeInterval: 2),
            ]);
            var context = new PlaybackContext
            {
                Segments = [opened],
                // 只攔「續讀時重新查段」那一次（落點已離開段首）；開場的查詢要交回
                // Segments，否則測試會直接從「重新探測後」的段開始播，驗不到續讀。
                CoverLookup = (_, from) => from > Start ? refreshed : null,
                SourceFactory = (path, seek) =>
                {
                    sourceCalls.Enqueue((path, seek));
                    if (sourceCalls.Count == 1)
                    {
                        // ffmpeg 還在寫：開啟來源之後檔案又長大了（GrownBytes 的判準）。
                        Grow(tmpPath, 64);
                    }

                    return new FakeSource(sources.Dequeue());
                },
            };

            var frames = await PlayAsync(context, expectedFrames: 6);

            var expected = new[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5 };
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.Equal(Start.AddSeconds(expected[i]), InstantOf(frames[i]));
            }

            var calls = sourceCalls.ToArray();
            Assert.Equal(2, calls.Length);
            // 第二次是同一個暫存檔、從「已送出時刻之前的最後一個關鍵影格」0.2 秒續讀。
            Assert.Equal(tmpPath, calls[1].Path);
            Assert.Equal(0.2, calls[1].Seek, 3);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task tmp段沒有長大時不會重開來源而是回NO_DATA()
    {
        // 檔案沒有新位元組時重開只會空轉：ffmpeg 從同一個關鍵影格再輸出一次，
        // 續讀的丟棄規則把它全部吃掉，然後又是一次 EOF——每一格 READFILE 都重開一個
        // ffmpeg 行程，畫面卻永遠停在原地。判準必須是「現在比開啟時大」。
        //
        // 這裡刻意讓「重新查到的段」已經有 0.4／0.5 兩格（探測快取、或另一條路徑剛好
        // 看到更晚的內容）：拿掉成長判準就會照著那份清單重開，測試因此會紅。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 0.1, 0.2, 0.3], KeyframeTimes: [0.0, 0.2]);
            var refreshed = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 0.1, 0.2, 0.3, 0.4, 0.5], KeyframeTimes: [0.0, 0.2]);

            var sourceCalls = 0;
            var context = new PlaybackContext
            {
                Segments = [opened],
                CoverLookup = (_, from) => from > Start ? refreshed : null,
                SourceFactory = (_, _) =>
                {
                    Interlocked.Increment(ref sourceCalls);
                    return new FakeSource(AnnexB(frames: 4, keyframeInterval: 2));
                },
            };

            // 掛著等內容的上限刻意縮短：這條測的是「等夠了要收斂回 NO DATA」，
            // 正式路徑的 20 秒會讓它撞上測試自己的 20 秒逾時而看起來像卡死。
            var started = DateTime.UtcNow;
            var frames = await PlayToEndAsync(context, liveEdgeHoldMs: 300);
            var waitedMs = (DateTime.UtcNow - started).TotalMilliseconds;

            Assert.Equal(4, frames.Count);
            Assert.Equal(1, sourceCalls);
            // 「先等一輪再回 NO DATA」是這條的重點：拿掉等待會立刻收斂，
            // 而現場的檔案還在長大，那一格本來會自己好起來。
            Assert.True(waitedMs >= 200, $"沒有等內容就回 NO DATA（{waitedMs:F0}ms）。");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 舊段停住但下一段已經在錄時直接換段而不是等舊段收尾()
    {
        // 實測（2026-12-14 10:12 本機 5171，攝影機03）：舊段 seg-020726993 的內容停在
        // 02:12:26，下一段 seg-021233898 早在 02:12:33 就開始錄，但舊段的 ffmpeg 要到
        // 02:12:50 才收尾（索引列還是 tmp、檔案也不再長大）。那 24 秒裡 session 一直掛在
        // 「tmp 段讀到目前寫到的位置」，操作員看到的是每五分鐘一次、每次兩三秒的定格
        //（探針量到 gap 6.95 秒）。判準：還在等舊段時，只要下一段已經可以播就直接換過去。
        var tmpPath = NewTemporarySegmentPath();
        var nextPath = Path.Combine(Path.GetDirectoryName(tmpPath)!, "seg-120200030.mp4");
        File.WriteAllBytes(tmpPath, new byte[128]);
        File.WriteAllBytes(nextPath, new byte[128]);

        try
        {
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 4,
                FrameTimes: [0.0, 1.0, 2.0], KeyframeTimes: [0.0]);
            var next = new QctekPlaybackSegment(
                0, Start.AddSeconds(5), nextPath, DurationSeconds: 60,
                FrameTimes: [0.0, 0.1], KeyframeTimes: [0.0]);

            var lines = new ConcurrentQueue<string>();
            var calls = new ConcurrentQueue<string>();
            var context = new PlaybackContext
            {
                Segments = [opened, next],
                // 續讀查到的永遠是舊段（索引列還是 tmp、內容停在 2 秒）：這就是卡住的那一段。
                CoverLookup = (_, from) => from <= Start.AddSeconds(2) ? opened : null,
                SourceFactory = (path, _) =>
                {
                    calls.Enqueue(path);
                    return new FakeSource(
                        AnnexB(frames: path == tmpPath ? 3 : 2, keyframeInterval: 3));
                },
            };

            var started = DateTime.UtcNow;
            var frames = await PlayToEndAsync(context, liveEdgeHoldMs: 5_000, log: lines.Enqueue);
            var waitedMs = (DateTime.UtcNow - started).TotalMilliseconds;

            // 舊段三格 + 新段兩格；沒有等舊段收尾（沒有等待日誌，也沒有等到上限）。
            Assert.Equal(5, frames.Count);
            Assert.Equal(Start.AddSeconds(5), InstantOf(frames[3]));
            Assert.DoesNotContain(lines, line => line.Contains("掛著這個 READFILE", StringComparison.Ordinal));
            Assert.True(waitedMs < 3_000, $"等了 {waitedMs:F0}ms 才換段。");
            Assert.Contains(nextPath, calls);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task tmp段改名成正式檔後不會再開同一個暫存檔而是換到下一段()
    {
        // 錄影收尾成功時 .tmp 會改名成正式檔，索引那一段也換成正式檔名。續讀的判準
        // 若只看「重新查到的段」，就會拿舊的暫存檔路徑再開一次——檔案已經不在了，
        // 結果是一段 NO DATA（QCC 的 program fail!），或更糟：同名的舊檔被重播。
        // 判準是「路徑完全相同」，不同就交給既有的換段路徑（它會用索引段長重新定位）。
        var tmpPath = NewTemporarySegmentPath();
        var finalPath = tmpPath[..^".tmp".Length];
        var nextPath = Path.Combine(Path.GetDirectoryName(tmpPath)!, "seg-120200000.mp4");
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            // 秒級的內容：續讀的目標（6 秒）必須超過 -ss 門檻，才會走關鍵影格表那條路
            // ——否則會命中「不跳轉就從段首播」的早退，換段路徑這段就驗不到。
            var content = new[] { 0.0, 1, 2, 3, 4, 5, 6 };
            var keyframes = new[] { 0.0, 5.0 };
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60, FrameTimes: content, KeyframeTimes: keyframes);
            var renamed = new QctekPlaybackSegment(
                0, Start, finalPath, DurationSeconds: 60,
                FrameTimes: [.. content, 6.5], KeyframeTimes: keyframes);
            var next = new QctekPlaybackSegment(
                0, Start.AddSeconds(12), nextPath, DurationSeconds: 60,
                FrameTimes: [0.0], KeyframeTimes: [0.0]);

            var sourceCalls = new ConcurrentQueue<string>();
            var logLines = new ConcurrentQueue<string>();
            var context = new PlaybackContext
            {
                Segments = [opened, next],
                // 續讀的重新查段就落在「已送出的最後一格」（6 秒）：索引裡那一段已經是
                // 正式檔名。開場（段首）與換段（6.5 秒之後）都交回 Segments。
                CoverLookup = (_, from) => from == Start.AddSeconds(6) ? renamed : null,
                SourceFactory = (path, _) =>
                {
                    sourceCalls.Enqueue(path);
                    if (sourceCalls.Count == 1)
                    {
                        // 錄影端還在寫：檔案在來源開啟之後又長大了。沒有這一步，
                        // 續讀的成長判準會先擋下來，路徑比對就永遠驗不到。
                        Grow(tmpPath, 64);
                    }

                    // 第一次是暫存段目前的 0–6 秒；之後（下一段）只有一格。
                    return new FakeSource(
                        sourceCalls.Count == 1 ? AnnexB(frames: content.Length) : AnnexB(frames: 1));
                },
            };

            var frames = await PlayAsync(context, expectedFrames: 8, logLines.Enqueue);

            Assert.Equal(8, frames.Count);
            // 換到下一段的段首，而不是從舊暫存檔續讀（那會是 7 秒）。
            Assert.Equal(Start.AddSeconds(12), InstantOf(frames[7]));
            var calls = sourceCalls.ToArray();
            var detail = string.Join("\n", logLines) + "\nCALLS=" + string.Join(" | ", calls);
            Assert.False(calls.Contains(finalPath), detail);
            Assert.True(
                calls.Length == 2 && calls[0] == tmpPath && calls[1] == nextPath, detail);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 落點還沒寫到的tmp段會掛著等內容寫進來而不是回NO_DATA()
    {
        // 2026-12-14 03:52 本機 5171（四路多分割）：四路同時 SEEKFILE 到「現在 − 3 秒」，
        // 4/4 都在五次 READFILE 內拿到 NO DATA、送出 0 格；同一時刻這台攝影機的錄影內容
        // 比牆鐘晚 16 秒（該段 RTSP 建鏈的延遲）——操作員把播放頭拖到最右邊，等於要求
        // 一個還沒錄到的時刻。NO DATA 會被 QCC 的讀檔器當成讀檔失敗
        //（access_remote.cpp(L:536) program fail!），那一格就黑到重新開檔。
        // 正確行為：還在寫的 tmp 段把這個 READFILE 掛著等內容長過落點，等到就送第一格 FRAM
        //（與 live「等第一個 RTP 封包才回 201」同一條規則）。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 1.0], KeyframeTimes: [0.0]);
            // 內容後來寫到 12 秒：12.0 的關鍵影格在 gate（分*60+秒）上嚴格晚於 stored 10 秒，
            // 所以它既是落點之後的第一個關鍵影格，也是 QCC 預捲認得的第一格。
            var refreshed = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 1.0, 10.0, 11.9, 12.0, 12.1],
                KeyframeTimes: [0.0, 12.0]);

            var grown = 0;
            var seeks = new ConcurrentQueue<double>();
            var lines = new ConcurrentQueue<string>();
            var context = new PlaybackContext
            {
                Segments = [opened],
                // 正式查詢是「索引說這一段正在寫、涵蓋這個時刻」，但探測到的內容還停在 1 秒：
                // 所以要交回 opened（CanPrime=false），而不是讓測試的 EndOf 判成「沒這段」。
                // 檔案長大後才換成已含 12 秒的 refreshed。
                CoverLookup = (_, from) => from <= Start
                    ? null
                    : Volatile.Read(ref grown) == 1 ? refreshed : opened,
                SourceFactory = (_, seek) =>
                {
                    seeks.Enqueue(seek);
                    return new FakeSource(AnnexB(frames: 2));
                },
            };

            await WithPlaybackSessionAsync(
                context,
                seekBaseUtc: Start,
                liveEdgeHoldMs: 5_000,
                log: lines.Enqueue,
                script: async (wire, ct) =>
                {
                    await SendSeekFileAsync(wire, 10_000, ct);

                    // 先讓伺服器真的卡在「等內容」那一輪：500ms 後才補到落點之後。
                    var grow = Task.Run(async () =>
                    {
                        await Task.Delay(500, ct);
                        Grow(tmpPath, 64);
                        Volatile.Write(ref grown, 1);
                    });

                    var frame = await ReadFrameAsync(wire, ct);
                    await grow;

                    Assert.NotEqual((ushort)0xFFFF, frame.Status);
                    Assert.Equal(Start.AddSeconds(12), InstantOf(frame));
                    // ffmpeg 也必須從同一個關鍵影格開始，否則畫面與 FRAM 時戳差一個 GOP。
                    Assert.Contains(12.0, seeks);
                    // 「等」只記一次：一輪一行會把 512KB 的日誌在幾十秒內洗掉。
                    Assert.Single(lines, line => line.Contains("掛著這個 READFILE", StringComparison.Ordinal));
                });
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 掛著等內容時對端關閉會立刻結束而不是等滿上限()
    {
        // QCC 在 READFILE 掛住時可能直接關線（不送任何命令位元組）。TryHoldForLiveEdge
        // 以 network.DataAvailable 輪詢命令；但 FIN 不帶資料位元組時 DataAvailable 可能
        // 一直是 false（QctekLiveSession 有同一個註解），若只靠它會等到 liveEdgeHoldMs
        //（30 秒）才發現對端已關。實測 2026-12-17 14:05–14:07 的 playback log 有 QCC 在
        // 掛住約 5.5 秒後關線的樣本，這裡釘住「關線要立刻被看到」。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);
        try
        {
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 1.0], KeyframeTimes: [0.0]);
            var lines = new ConcurrentQueue<string>();
            var context = new PlaybackContext
            {
                Segments = [opened],
                CoverLookup = (_, _) => opened,
                SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2)),
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                using var client = new TcpClient();
                var connecting = client.ConnectAsync(
                    IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
                using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
                await connecting;

                var run = Task.Run(() => QctekPlaybackSession.RunSync(
                    accepted.GetStream(), opened, context, lines.Enqueue,
                    seekBaseUtc: Start, liveEdgeHoldMs: 30_000, clock: () => Start,
                    pacing: NoWaitPlaybackPacing.Create()));

                var wire = client.GetStream();
                await SendSeekFileAsync(wire, 10_000, timeout.Token);
                await SendReadFileAsync(wire, timeout.Token);
                var entered = DateTime.UtcNow;
                while (!lines.Any(l => l.Contains("掛著這個 READFILE", StringComparison.Ordinal)))
                {
                    if (DateTime.UtcNow - entered > TimeSpan.FromSeconds(5))
                        throw new TimeoutException("伺服器沒有進入等待狀態：" + string.Join(" | ", lines));
                    await Task.Delay(50, timeout.Token);
                }

                client.Close();
                await run.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
            }
            finally
            {
                listener.Stop();
            }

            Assert.Contains(lines, l => l.Contains("對端關閉", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 等待到期時仍會再探測一次而不是直接放棄()
    {
        // 實測（2026-12-14 04:18 本機 5171）：攝影機04 在 17.5 秒那一次探測還差 2 秒才追上落點，
        // 20 秒整內容就到了——若「等到上限」直接回 NO DATA、不再看一次，這一格就白等 20 秒
        // 換來一個黑畫面（NO DATA → access_remote.cpp(L:536) program fail!）。
        // 等待上限是「掛著多久」而不是「最後一次要看哪個時刻」，所以到期的那一輪仍要
        // 用新的檔案長度重新 Resolve 一次；真的還不行，才在下一次呼叫放棄。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 1.0], KeyframeTimes: [0.0]);
            var refreshed = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 1.0, 10.0, 11.9, 12.0, 12.1],
                KeyframeTimes: [0.0, 12.0]);

            var grown = 0;
            var seeks = new ConcurrentQueue<double>();
            var lines = new ConcurrentQueue<string>();
            var context = new PlaybackContext
            {
                Segments = [opened],
                CoverLookup = (_, from) => from <= Start
                    ? null
                    : Volatile.Read(ref grown) == 1 ? refreshed : opened,
                SourceFactory = (_, seek) =>
                {
                    seeks.Enqueue(seek);
                    return new FakeSource(AnnexB(frames: 2));
                },
            };

            // 上限 2 秒、重新探測間隔 2.5 秒（LiveEdgeReprobeMs）：這一段等待中間不會探測，
            // 只有到期前那一次。內容在 1 秒時才寫進來，正好落在「中間沒有探測」的空窗裡，
            // 所以只有「到期再探測一次」才能拿到它。
            await WithPlaybackSessionAsync(
                context,
                seekBaseUtc: Start,
                liveEdgeHoldMs: 2_000,
                log: lines.Enqueue,
                script: async (wire, ct) =>
                {
                    await SendSeekFileAsync(wire, 10_000, ct);

                    var grow = Task.Run(async () =>
                    {
                        await Task.Delay(1_000, ct);
                        Grow(tmpPath, 64);
                        Volatile.Write(ref grown, 1);
                    });

                    var frame = await ReadFrameAsync(wire, ct);
                    await grow;

                    Assert.NotEqual((ushort)0xFFFF, frame.Status);
                    Assert.Equal(Start.AddSeconds(12), InstantOf(frame));
                    Assert.Contains(12.0, seeks);
                    Assert.Contains(lines, line => line.Contains("掛著這個 READFILE", StringComparison.Ordinal));
                });
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 等滿仍不可prime時會留下落點與內容尾端的診斷()
    {
        // 現場「多分割拖到最右邊，那一格是黑的」有三種完全不同的原因：內容還沒寫到落點
        //（等就會追上）、落點卡在兩個關鍵影格之間（下一個關鍵影格幾秒後才寫進來）、
        // 以及攝影機自己落後幾十秒（等再久也沒用）。少了這一行，日誌只剩「略過這一段」
        // 與 NO DATA，三種分不出來——實測 2026-12-14 09:01 攝影機05 就是第三種
        //（stored=01:01:45、contentEnd=01:01:33）。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            var segment = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: [0.0, 1.0, 2.0], KeyframeTimes: [0.0]);
            var lines = new ConcurrentQueue<string>();
            var context = new PlaybackContext
            {
                Segments = [segment],
                CoverLookup = (_, from) => from <= Start ? null : segment,
                SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2)),
            };

            await WithPlaybackSessionAsync(
                context,
                seekBaseUtc: Start,
                liveEdgeHoldMs: 0,
                log: lines.Enqueue,
                script: async (wire, ct) =>
                {
                    await SendSeekFileAsync(wire, 10_000, ct);
                    var frame = await ReadFrameAsync(wire, ct);
                    Assert.Equal((ushort)0xFFFF, frame.Status);
                });

            Assert.Contains(
                lines,
                line => line.Contains("仍不可prime", StringComparison.Ordinal)
                    && line.Contains("contentEnd=", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public void 等待上限蓋得住實測的內容落後加上一個GOP()
    {
        // 2026-12-14 本機 5171 實測：12 路錄影＋解碼同時跑時內容比牆鐘晚 10–21 秒，
        // 而攝影機05 的關鍵影格間隔 6–10 秒（seg-202259561.mp4.tmp：78.1/88.1/98.1/104.3/110.6）。
        // 「落點剛過內容尾端」最壞要等 21＋10 秒；20 秒上限下攝影機05 等滿仍是 NO DATA
        //（04:24:11 實測），30 秒則讓 08:59 那次四路全部出第一格（最慢 35.9 秒）。
        var field = typeof(QctekPlaybackSession).GetField(
            "LiveEdgeHoldDefaultMs", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(field);
        Assert.True(
            (int)field!.GetRawConstantValue()! >= 30_000,
            "等待上限短於實測的內容落後（10–21 秒）加一個 GOP（6–10 秒），慢攝影機拖到最右邊就會回 NO DATA。");
    }

    [Fact]
    public async Task 下一段還沒建檔時落點在現在附近會掛著等而不是回NO_DATA()
    {
        // 實測（2026-12-14 10:00 本機 5171，攝影機06）：02 時第一段的索引列
        // start=02:00:00.651，磁碟上的 seg-020000651.mp4.tmp 到 02:00:05 才出現
        //（ffmpeg 先連 RTSP 才開檔）。那 4.4 秒內沒有任何可播段——索引有列、檔案還沒有，
        // 缺檔的 tmp 會被跳過——舊路徑回 NO DATA，QCC 判讀檔失敗（access_remote.cpp L:536），
        // 那一格黑到重新開檔。換段每五分鐘一次，十幾格同時看時幾乎隨時有一格正在換段，
        // 所以這不是罕見邊界：落點離牆鐘很近就掛著等下一段建檔。
        var first = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60,
            FrameTimes: [0.0, 1.0, 1.9], KeyframeTimes: [0.0]);
        var second = new QctekPlaybackSegment(
            0, Start.AddSeconds(2), @"C:\rec\b.mp4", DurationSeconds: 60,
            FrameTimes: [0.0, 0.1], KeyframeTimes: [0.0]);

        var appeared = 0;
        var lines = new ConcurrentQueue<string>();
        var context = new PlaybackContext
        {
            Segments = [first],
            // 換段空窗：新段還沒建檔 → 兩個查詢都落空；建檔後才交回第二段。
            CoverLookup = (_, _) => Volatile.Read(ref appeared) == 1 ? second : null,
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 3, keyframeInterval: 3)),
        };

        await WithPlaybackSessionAsync(
            context,
            seekBaseUtc: Start,
            liveEdgeHoldMs: 5_000,
            log: lines.Enqueue,
            clock: () => Start.AddSeconds(2),
            script: async (wire, ct) =>
            {
                foreach (var expected in new[] { 0.0, 1.0, 1.9 })
                {
                    await SendReadFileAsync(wire, ct);
                    var frame = await ReadFrameAsync(wire, ct);
                    Assert.Equal(Start.AddSeconds(expected), InstantOf(frame));
                }

                var grow = Task.Run(async () =>
                {
                    await Task.Delay(400, ct);
                    Volatile.Write(ref appeared, 1);
                });

                await SendReadFileAsync(wire, ct);
                var next = await ReadFrameAsync(wire, ct);
                await grow;

                Assert.NotEqual((ushort)0xFFFF, next.Status);
                Assert.Equal(Start.AddSeconds(2), InstantOf(next));
                Assert.Contains(lines, line => line.Contains("下一段還沒建檔", StringComparison.Ordinal));
            });
    }

    [Fact]
    public async Task 落點在舊空檔時不會多等一輪才回NO_DATA()
    {
        // 「查不到段」有兩種：換段空窗（下一段幾秒後就來）與真的沒有錄影（操作員跳到
        // 昨天沒錄影的時段）。後者若也掛著等，跳一次空白就要等滿上限，而它等再久也不會有
        // 畫面——QCC 那五格 READFILE 全部被拖住。門檻是「落點離牆鐘 60 秒內」。
        var first = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60,
            FrameTimes: [0.0, 0.1], KeyframeTimes: [0.0]);
        var lines = new ConcurrentQueue<string>();
        var context = new PlaybackContext
        {
            Segments = [first],
            CoverLookup = (_, _) => null,
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2)),
        };

        var started = DateTime.UtcNow;
        var frames = await PlayToEndAsync(
            context,
            liveEdgeHoldMs: 5_000,
            log: lines.Enqueue,
            clock: () => Start.AddMinutes(30));
        var waitedMs = (DateTime.UtcNow - started).TotalMilliseconds;

        Assert.Equal(2, frames.Count);
        Assert.DoesNotContain(lines, line => line.Contains("掛著這個 READFILE", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("之後沒有錄影", StringComparison.Ordinal));
        Assert.True(waitedMs < 2_000, $"舊空檔也等了 {waitedMs:F0}ms 才回 NO DATA。");
    }

    [Fact]
    public void 只有tmp結尾的段被視為還在寫入()
    {
        var tmp = new QctekPlaybackSegment(0, Start, @"C:\rec\seg-1.mp4.tmp");
        var final = new QctekPlaybackSegment(0, Start, @"C:\rec\seg-1.mp4");

        Assert.True(tmp.IsTemporary);
        Assert.False(final.IsTemporary);
    }

    // ── pull 協定 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task 一格的READFILE只回一格FRAM不會自己一直推()
    {
        // REA（QC_IPCAM_Aver.dll）：dvrProxy_pb::ReadFile 送 READFILE 並設 pending，
        // ReadFileResponseQCV8001 收到一格 FRAM 才清 pending——這是一格一命令的 pull。
        // 舊版 OPENSECOND 之後 tight loop 推完整段，QCC 還在處理上一格時下一格就到了，
        // access_remote.cpp(L:75) 的 frame slot lock 連發六次，畫面卻完全不出來。
        // 守門：送一格 READFILE 只會拿到一格；等一會兒也不該有第二格自己冒出來。
        var times = new[] { 0.0, 0.1, 0.2 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1)),
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), context.Segments[0], context, null,
                    pacing: NoWaitPlaybackPacing.Create()));

            var wire = client.GetStream();
            await SendReadFileAsync(wire, timeout.Token);
            var first = await ReadFrameAsync(wire, timeout.Token);
            AssertFrameInstant(first, Start, auIndex: 0, times);

            await Task.Delay(300, timeout.Token);
            Assert.False(wire.DataAvailable, "沒送 READFILE 就收到下一格 FRAM——回放又變成推播，QCC 的 frame slot 會被撞鎖。");

            await SendReadFileAsync(wire, timeout.Token);
            var second = await ReadFrameAsync(wire, timeout.Token);
            AssertFrameInstant(second, Start, auIndex: 1, times);

            await SendCloseFileAsync(wire, timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 回放的診斷行以攝影機名稱標示頻道()
    {
        // 現場調閱 %TEMP%\helivms-qctek-playback.log 時，「PB：開始回放 ch=9」對不出
        // 任何一台攝影機（QCC 介面與監看牆顯示的都是名稱），而回放黑屏時這一行正是
        // 第一個分流點：「連到哪一台」「哪一台找不到段」都靠它。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0]);
        var context = new PlaybackContext { Segments = [segment] };
        var logs = new ConcurrentQueue<string>();

        await WithPlaybackSessionAsync(
            context,
            seekBaseUtc: null,
            script: (_, _) => Task.CompletedTask,
            log: logs.Enqueue);

        var start = logs.First(line => line.Contains("開始回放", StringComparison.Ordinal));
        Assert.Contains("攝影機001", start, StringComparison.Ordinal);
        Assert.DoesNotContain("ch=", start, StringComparison.Ordinal);
        // 同一個小時有十條連線共寫一份日誌，行首的 #n 是唯一的歸屬依據：
        // 沒有它，「只有一格在動」時分不出是「QCC 沒來拉」還是「我們沒影格可回」。
        Assert.Matches(@"^PB #\d+：開始回放", start);
    }

    [Fact]
    public async Task 停住的回放連線每五秒仍會留下速率行()
    {
        // 現場「多分割只有一格在動」時，日誌要能一次回答「那幾格是 QCC 沒來拉，還是
        // 我們沒有影格可回」。速率行原本只在送出影格之後寫，於是卡住的那條連線
        // 永遠不會留下任何一行——正好是要查的那條。改成每一輪命令都檢查之後，
        // 沒有影格可回但仍被索取的連線會留下 0.0 幀/s（QCC 根本沒來拉的那條則連
        // 命令都沒有，所以也不會有任何速率行）。
        var hour = new DateTime(2026, 12, 4, 4, 0, 0, DateTimeKind.Utc);
        var segment = new QctekPlaybackSegment(
            0, hour.AddMinutes(10), @"C:\rec\a.mp4", DurationSeconds: 300,
            FrameTimes: [0.0, 1.0], KeyframeTimes: [0.0]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2, keyframeInterval: 2)),
        };
        var logs = new ConcurrentQueue<string>();

        await WithPlaybackSessionAsync(
            context,
            hour,
            async (wire, ct) =>
            {
                // 5.4 秒的量測窗（門檻 5 秒）；每一次都落在段後的空檔 → 一律 NO DATA、
                // 一格都沒送出去——就是「連線在、命令在、畫面不動」的樣子。
                for (var i = 0; i < 18; i++)
                {
                    await SendSeekFileAsync(wire, 3_000_000 + (i * 1000), ct);
                    var reply = await ReadFrameAsync(wire, ct);
                    Assert.Equal((ushort)0xFFFF, reply.Status);
                    await Task.Delay(300, ct);
                }
            },
            logs.Enqueue);

        var rate = logs.First(line => line.Contains("幀/s", StringComparison.Ordinal));
        Assert.Contains("攝影機001", rate, StringComparison.Ordinal);
        Assert.Contains("已送=0", rate, StringComparison.Ordinal);
        Assert.Contains("seek=", rate, StringComparison.Ordinal);
        Assert.Matches(@"^PB #\d+ 攝影機001 0\.0 幀/s", rate);
    }

    [Fact]
    public async Task 回放送連續影格而不是只挑關鍵影格()
    {
        // 真機的 FRAM 流是連續影格，不是「一個 GOP 一張」：
        // docs/qcc-qcv8001-golden.pcapng 的 1475 格／113.87 秒（≈13 fps、間隔 p50 76 ms）
        // 裡多數是 1064 B 的 P 影格，關鍵影格才 24–55 KB。本機錄影同樣如此
        // （攝影機02\20261202\09\seg-091505237.mp4：1856 格中只有 13 個 I 影格）。
        //
        // 回放若只挑關鍵影格，換算下來每 23 秒才送一張，QCC 端看到的是定格幻燈片——
        // 那正是操作員說的「不夠流暢」。這裡把「每一格都要送」釘住：4 格裡只有第 0 格
        // 是 IDR，其餘 3 格是 P 影格，四個 READFILE 必須換回四格。
        var times = new[] { 0.0, 0.1, 0.2, 0.3 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) =>
                new FakeSource(AnnexB(frames: times.Length, keyframeInterval: times.Length)),
        };

        var frames = await PlayToEndAsync(context);

        Assert.Equal(times.Length, frames.Count);
        for (var i = 0; i < frames.Count; i++)
        {
            AssertFrameInstant(frames[i], Start, auIndex: i, times);
        }

        // block1 > 0 是 QCC 判關鍵影格的唯一依據，也只有第一格該帶 SPS/PPS：
        // SPS 跟著 P 影格走會讓每一格都被當關鍵影格，客戶端時鐘永遠重設。
        Assert.True(Block1Length(frames[0]) > 0, "第一格必須是帶 SPS/PPS 的關鍵影格");
        for (var i = 1; i < frames.Count; i++)
        {
            Assert.Equal(0, Block1Length(frames[i]));
        }
    }

    private static int Block1Length(Frame frame)
        => BinaryPrimitives.ReadInt32LittleEndian(frame.Media.AsSpan(0x0c));

    // ── FRAM 時戳 ───────────────────────────────────────────────────────────

    [Fact]
    public async Task 回放時戳取自檔案自己的封包時間而不是影格序號乘33毫秒()
    {
        // 實測：宣稱 15fps 的錄影檔實際只送 12.5fps（間隔 67ms 與 100ms 混用）。
        // 用「影格序號 × 33ms」蓋章，第 4 格的宣稱時刻比真實內容慢 2.4 倍——
        // QCC 的進度條與 OSD 都在騙人，而畫面本身完全正常。
        var times = new[] { 0.0, 0.067, 0.1, 0.4 };
        var segment = new QctekPlaybackSegment(
            0,
            Start.AddMilliseconds(789),
            @"C:\rec\a.mp4",
            DurationSeconds: 60,
            FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: times.Length);

        Assert.Equal(times.Length, frames.Count);
        for (var i = 0; i < times.Length; i++)
        {
            AssertFrameInstant(frames[i], Start.AddMilliseconds(789), i, times);
        }
    }

    [Fact]
    public async Task 重複或倒退的影格時戳不會原樣送上線路()
    {
        // 2026-12-05 00:14 遠端實測：攝影機02 的 seg-160050017.mp4 前兩個封包同一個 PTS
        // （16:00:50.017000／.017011，差 11 微秒）。QCC 的 QC_StreamDec::DecProc 以
        // 「秒＋微秒」推進播放時鐘，收到不晚於上一格的時戳時那一格既不能播也不會被丟——
        // 時鐘停住、畫面定格而連線還活著，操作員只說得出「有畫面但不會動」。
        // 檔案是錄影端產生的（不能改），所以 FrameReader 在落後或相等時補 33 ms。
        // 拿掉 Monotonic，第三格會等於第一格，本測試會紅。
        var times = new[] { 0.0, 0.0, 0.0, 0.1 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: times.Length);

        Assert.Equal(times.Length, frames.Count);
        Assert.Equal(Start, InstantOf(frames[0]));
        Assert.Equal(Start.AddMilliseconds(33), InstantOf(frames[1]));
        Assert.Equal(Start.AddMilliseconds(66), InstantOf(frames[2]));
        // 第四格的檔案時間戳（0.1 秒）已經晚於補償後的前一格，照原值送。
        Assert.Equal(Start.AddMilliseconds(100), InstantOf(frames[3]));
        for (var i = 1; i < frames.Count; i++)
        {
            Assert.True(InstantOf(frames[i]) > InstantOf(frames[i - 1]),
                $"第 {i} 格的時戳沒有嚴格遞增：{InstantOf(frames[i - 1]):O} → {InstantOf(frames[i]):O}");
        }
    }

    [Fact]
    public async Task 讀不到影格時間時退回三三毫秒節奏()
    {
        // ffprobe 不在、檔案壞掉：回放照播，只是時刻退回近似值——
        // 寧可時刻粗略，也不要整個回放開不起來。
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2, keyframeInterval: 1)),
        };

        var frames = await PlayAsync(context, expectedFrames: 2);

        AssertFrameInstant(frames[0], Start, auIndex: 0);
        AssertFrameInstant(frames[1], Start, auIndex: 1);
    }

    // ── 段尾與收尾 ──────────────────────────────────────────────────────────

    [Fact]
    public async Task 每段的最後一格也會送出去()
    {
        // 分組器要看到「下一個 AU 的 slice」才知道上一個 AU 結束；檔案最後一格的
        // 後面沒有東西，只能靠 Flush 收尾。少了它每一段都少一格，而且沒有任何錯誤：
        // 60 秒的段只少 1 幀看不出來，但 QCC 每到段尾就停半拍，接段時畫面會頓一下。
        var times = new[] { 0.0, 0.1, 0.2 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1)),
        };

        var frames = await PlayToEndAsync(context);

        Assert.Equal(times.Length, frames.Count);
        AssertFrameInstant(frames[^1], Start, auIndex: times.Length - 1, times);
    }

    // ── 失敗路徑 ────────────────────────────────────────────────────────────

    [Fact]
    public async Task 來源建不起來時不會卡在同一段重試()
    {
        // ffmpeg 不在 PATH 或檔案被鎖住：舊版回 segment.StartUtc，外層重新找到同一段、
        // 再一次建立失敗——沒有輸出的忙迴圈，一整顆 CPU 就這樣燒著，日誌每毫秒一行。
        var context = new PlaybackContext
        {
            Segments = [new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60)],
            SourceFactory = (_, _) => null,
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), context.Segments[0], context, null,
                    pacing: NoWaitPlaybackPacing.Create()));

            // 一格 READFILE 就該讓「建立失敗 → 往前推進 → 找不到下一段」收斂。
            // REA QC_Server.dll FUN_18000bd90 (568c0ce2) / QC_IPCAM_Aver.dll ReadFileResponseQCV8001
            // (13aaaaf5): 無資料回 NO DATA，客戶端清 pending 後可再送 CLOSEFILE。
            var wire = client.GetStream();
            await SendReadFileAsync(wire, timeout.Token);
            var noData = await ReadFrameAsync(wire, timeout.Token);
            Assert.Equal((ushort)0xFFFF, noData.Status);

            await SendCloseFileAsync(wire, timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);

            Assert.True(context.CoverLookups.Count <= 2, "來源建立失敗後回放迴圈仍在同一段打轉。");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task SEEKFILE會回一格FRAM且值是毫秒而不是秒()
    {
        // REA：dvrProxy_pb::ProcessCallback state 9 對 SEEKFILE 與 READFILE 都走
        // ReadFileResponseQCV8001 → 等一格 FRAM 才清 pending。舊版 SEEKFILE 只設
        // fromUtc 就 continue，QCC 永遠等不到 FRAM、也不會再送 READFILE，畫面黑屏。
        // Wire 證據：OPENSECOND hour=23，SEEKFILE 1257000ms 對齊 23:20:57。
        // 這一條段<b>沒有關鍵影格表</b>（模擬探測失敗），走的是 fail-open 口徑：以跳轉
        // 目標為基準。有關鍵影格表時第一格必須是「落點後且 QCC gate 也認得比較晚」的
        // 關鍵影格，由 <c>跳轉後第一格是落點後的關鍵影格而且ffmpeg也從那一格開始</c>
        // 與同一秒的守門測試釘住。
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60,
            FrameTimes: [0.0, 0.5, 1.0, 1.5, 2.0]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 5, keyframeInterval: 1)),
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), context.Segments[0], context, null,
                    seekBaseUtc: Start, pacing: NoWaitPlaybackPacing.Create()));

            var wire = client.GetStream();
            await SendReadFileAsync(wire, timeout.Token);
            var first = await ReadFrameAsync(wire, timeout.Token);
            AssertFrameInstant(first, Start, auIndex: 0, [0.0, 0.5, 1.0, 1.5, 2.0]);

            // 跳到 1000ms = 1.0 秒；若被當成秒會跳到 1000 秒後（遠超段尾）。
            // 沒有關鍵影格表時時刻基準是跳轉目標（fail-open，見上）。
            await SendSeekFileAsync(wire, 1000, timeout.Token);
            var seeked = await ReadFrameAsync(wire, timeout.Token);
            AssertFrameInstant(seeked, Start.AddSeconds(1), auIndex: 0, [0.0, 0.5, 1.0, 1.5, 2.0]);

            // SEEKFILE 清了 pending 後，下一格 READFILE 仍正常。
            await SendReadFileAsync(wire, timeout.Token);
            var next = await ReadFrameAsync(wire, timeout.Token);
            AssertFrameInstant(next, Start.AddSeconds(1), auIndex: 1, [0.0, 0.5, 1.0, 1.5, 2.0]);

            await SendCloseFileAsync(wire, timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 空檔裡的SEEKFILE不會重開來源而讓畫面定格()
    {
        // 2026-11-30 19:15 實機（QCC 日期方格 → 攝影機11）：SEEKFILE 6000/12000/18000ms
        // 都是 QCC 從要求的小時（02:00:00Z）起算的，而該小時第一筆錄影在 02:08:47Z。
        // 舊版為了不讓畫面定格，把 seekBase 搬到段起點——代價是十條連線各自偏移：
        // 同一個 SEEKFILE 在每一路解讀成不同時刻（2026-12-04 18:09 實測：1666000ms 在
        // 十路是 04:27:46 到 04:34:02），多分割因此永遠不可能同步。
        // 現在的規則：基準永遠是 OPENSECOND 的整點；目標落在目前段之前（空檔）時
        // 「繼續往前播、不重開來源」——重開只會再回同一張段首關鍵影格，那才是定格。
        var requestedHour = new DateTime(2026, 11, 30, 2, 0, 0, DateTimeKind.Utc);
        var segmentStart = requestedHour.AddSeconds(8 * 60 + 47);
        var times = Enumerable.Range(0, 61).Select(i => i * 0.5).ToArray();
        var segment = new QctekPlaybackSegment(
            0, segmentStart, @"C:\rec\gap.mp4", DurationSeconds: 30,
            FrameTimes: times, KeyframeTimes: [0.0, 10.0, 20.0, 30.0]);
        var opens = 0;
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) =>
            {
                opens++;
                // times 有 61 格（0.5 秒間隔），關鍵影格在 0/10/20/30 秒（索引 0,20,40,60）
                return new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 20));
            },
        };

        await WithPlaybackSessionAsync(context, requestedHour, async (wire, ct) =>
        {
            // 02:00:06 落在空檔（錄影從 02:08:47 才開始）→ 從段首起播。
            await SendSeekFileAsync(wire, 6000, ct);
            var first = await ReadFrameAsync(wire, ct);
            AssertFrameInstant(first, segmentStart, 0, times);

            // 02:00:12 仍在段起點之前：不能重開來源回同一張段首影格，要接著往前播。
            await SendSeekFileAsync(wire, 12000, ct);
            var second = await ReadFrameAsync(wire, ct);
            AssertFrameInstant(second, segmentStart, 1, times);
            Assert.NotEqual(InstantOf(first), InstantOf(second));
        });

        Assert.Equal(1, opens);
    }

    [Fact]
    public async Task SEEKFILE的毫秒一律從OPENSECOND整點起算而不是各段的起點()
    {
        // 2026-12-04 18:09 實機（十路多分割）：QCC 對所有連線同時送 SEEKFILE 1666000ms，
        // 而各路 OPEN 到的小時首段起點不同（04:00:01.289 ～ 04:06:16.405）。舊版把
        // seekBase 夾成段起點，同一個數字因此在十路解讀成 04:27:46 ～ 04:34:02；更糟的是
        // 落點剛好落在段尾時又把基準搬到下一段的起點，一次再跳五分鐘以上（實測某一路
        // 被解讀成 04:55:46）——各路各播各的，多分割在數學上不可能同步。
        // 這條測試把整條路徑釘住：1666000ms 就是 04:00:00Z + 1666 秒 = 04:27:46Z。
        var hour = new DateTime(2026, 12, 4, 4, 0, 0, DateTimeKind.Utc);
        var opened = hour.AddSeconds(1.744);      // 該小時第一段（OPENFILE 回報的段）
        var covered = hour.AddSeconds(22 * 60 + 48); // 涵蓋 04:27:46 的段，最後關鍵影格在 290 秒
        var following = hour.AddSeconds(27 * 60 + 49); // 下一段（04:27:49 起）

        var seconds = Enumerable.Range(0, 301).Select(i => (double)i).ToArray();
        var first = new QctekPlaybackSegment(
            0, opened, @"C:\rec\a.mp4", DurationSeconds: 300,
            FrameTimes: seconds, KeyframeTimes: Enumerable.Range(0, 31).Select(i => i * 10.0).ToArray());
        var tail = new QctekPlaybackSegment(
            0, covered, @"C:\rec\b.mp4", DurationSeconds: 300,
            FrameTimes: seconds, KeyframeTimes: Enumerable.Range(0, 30).Select(i => i * 10.0).ToArray());
        var next = new QctekPlaybackSegment(
            0, following, @"C:\rec\c.mp4", DurationSeconds: 300,
            FrameTimes: seconds, KeyframeTimes: Enumerable.Range(0, 61).Select(i => i * 5.0).ToArray());
        var context = new PlaybackContext
        {
            Segments = [first, tail, next],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 61, keyframeInterval: 5)),
        };

        await WithPlaybackSessionAsync(context, hour, async (wire, ct) =>
        {
            await SendSeekFileAsync(wire, 1666000, ct);
            var head = await ReadFrameAsync(wire, ct);
            Assert.NotEqual((ushort)0xFFFF, head.Status);
            Assert.Equal(following, InstantOf(head));

            // 再 6 秒：QCC 的下一輪 SEEKFILE 仍是「整點 + 毫秒」。
            // 舊版此時的基準已被搬到 04:27:49，同一個數字會變成 04:55:41（超出整個小時）。
            await SendSeekFileAsync(wire, 1672000, ct);
            var seeked = await ReadFrameAsync(wire, ct);
            Assert.NotEqual((ushort)0xFFFF, seeked.Status);
            Assert.Equal(following.AddSeconds(5), InstantOf(seeked));
        });

        Assert.DoesNotContain(context.CoverLookups, lookup => lookup >= hour.AddMinutes(50));
    }

    [Fact]
    public async Task 跳轉後第一格是落點後的關鍵影格而且ffmpeg也從那一格開始()
    {
        // 實測（2026-11-29，攝影機07 的 seg-025023891.mp4：4499 封包／30 個關鍵影格、
        // GOP≈10 秒）：ffmpeg 的 -ss 在 -i 之前且 -c:v copy 時，原本往回找關鍵影格
        //（-ss 256.1 從 250.130222 秒開始，共 749 包）。但 QCC 的 pre-roll
        //（QC_RM_Player.dll FUN_180002800）比較的是「傳入影格是否嚴格晚於 stored 時刻」：
        // 2026-11-30 實測落點 06:31:56Z、第一格 06:31:51Z 時只有 fallback buffer，
        // 沒有 start，QCC 約 19 秒後關掉連線。因此 -ss 與 FRAM 時戳要一起前移到落點後
        // 的第一個關鍵影格；分開改會讓畫面與 OSD 差一個 GOP。
        // 假來源不能真的 seek，所以「ffmpeg 從第 K 格開始」由基準索引與傳入的 seek 模擬。
        var times = new[] { 0.0, 0.5, 1.0, 1.5, 2.0, 2.5, 3.0 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60,
            FrameTimes: times, KeyframeTimes: [0.0, 1.0, 2.5]);
        double? requestedSeek = null;
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, seek) =>
            {
                requestedSeek = seek;
                return new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1));
            },
        };

        await WithPlaybackSessionAsync(context, Start, async (wire, ct) =>
        {
            await SendReadFileAsync(wire, ct);
            var first = await ReadFrameAsync(wire, ct);
            AssertFrameInstant(first, Start, auIndex: 0, times);

            // 落點 1.2 秒 → -ss 改成 2.5 秒的關鍵影格（檔案第 5 格），不是 1.0 秒那一格。
            await SendSeekFileAsync(wire, 1200, ct);
            var seeked = await ReadFrameAsync(wire, ct);
            Assert.True(requestedSeek is not null, "SEEKFILE 必須重新建立來源並帶新的 -ss。");
            Assert.Equal(2.5, requestedSeek.Value, 6);
            AssertFrameInstant(seeked, Start, auIndex: 5, times);
            Assert.True(
                InstantOf(seeked) > Start.AddSeconds(1.2),
                "第一格時刻必須嚴格晚於 SEEKFILE 目標，QCC 才會呼叫 start 而不是只進 fallback。");

            await SendReadFileAsync(wire, ct);
            var next = await ReadFrameAsync(wire, ct);
            AssertFrameInstant(next, Start, auIndex: 6, times);
            Assert.True(InstantOf(next) > InstantOf(seeked), "跳轉後的影格時刻必須單調前進。");
        });
    }

    [Fact]
    public async Task 同一秒內的關鍵影格不會被拿來prime而是用下一秒那一格()
    {
        // FUN_180002800 的 gate 比的是 stored/frame 的 min*60+sec，毫秒被丟掉。
        // 落點 12:00:00.800Z 與 0.9 秒關鍵影格同在第 0 秒：即使 -ss 真的從 0.9 秒開始，
        // QCC 仍只會進 fallback、不呼叫 start。ffmpeg 的 -ss 與 FRAM 都必須前移到
        // 1.2 秒（下一秒）那一格，畫面才有機會出來。
        var times = new[] { 0.0, 0.9, 1.2, 1.5, 2.0 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60,
            FrameTimes: times, KeyframeTimes: [0.9, 1.2]);
        double? requestedSeek = null;
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, seek) =>
            {
                requestedSeek = seek;
                return new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1));
            },
        };

        await WithPlaybackSessionAsync(context, Start, async (wire, ct) =>
        {
            await SendReadFileAsync(wire, ct);
            var first = await ReadFrameAsync(wire, ct);
            AssertFrameInstant(first, Start, auIndex: 0, times);

            await SendSeekFileAsync(wire, 800, ct);
            var seeked = await ReadFrameAsync(wire, ct);
            Assert.True(requestedSeek is not null, "SEEKFILE 必須重新建立來源並帶新的 -ss。");
            Assert.Equal(1.2, requestedSeek.Value, 6);
            AssertFrameInstant(seeked, Start, auIndex: 2, times);
            Assert.True(
                InstantOf(seeked).Second > Start.AddMilliseconds(800).Second,
                "第一格的 gate 秒數必須比 SEEKFILE stored 大，同秒毫秒較晚不算。");
        });
    }

    [Fact]
    public async Task 落點已過最後一個關鍵影格時改播下一段而不是送落點前的靜態畫面()
    {
        // 2026-11-30 11:21 ch11：SEEKFILE 02:24:18 落在 seg-021920959 的尾端，該段最後
        // 一個關鍵影格 02:24:17.425 比 stored 早一秒。hook 實測 gate#80 preRollPass=false
        // → FALLBACK prime(slot) → 沒有 start#，其後每格 b1=0，操作員只看到靜態畫面。
        // 本段應整段略過；下一段的段首是關鍵影格、時刻也更晚，gate 才會通過。
        var firstStart = new DateTime(2026, 11, 30, 2, 19, 20, 959, DateTimeKind.Utc);
        var firstTimes = Enumerable.Range(0, 301).Select(i => (double)i).ToArray();
        var first = new QctekPlaybackSegment(
            0, firstStart, @"C:\rec\a.mp4", DurationSeconds: 300,
            FrameTimes: firstTimes, KeyframeTimes: [0.0, 10.0, 200.0, 290.0]);
        var secondStart = firstStart.AddSeconds(320);
        var secondTimes = new[] { 0.0, 0.5, 1.0 };
        var second = new QctekPlaybackSegment(
            0, secondStart, @"C:\rec\b.mp4", DurationSeconds: 60,
            FrameTimes: secondTimes, KeyframeTimes: [0.0]);
        var opened = new List<string>();
        var context = new PlaybackContext
        {
            Segments = [first, second],
            SourceFactory = (path, _) =>
            {
                opened.Add(path);
                return new FakeSource(AnnexB(frames: secondTimes.Length, keyframeInterval: 1));
            },
        };

        await WithPlaybackSessionAsync(context, firstStart, async (wire, ct) =>
        {
            await SendSeekFileAsync(wire, 297041, ct);
            var frame = await ReadFrameAsync(wire, ct);

            Assert.DoesNotContain(@"C:\rec\a.mp4", opened);
            Assert.Contains(@"C:\rec\b.mp4", opened);
            AssertFrameInstant(frame, secondStart, auIndex: 0, secondTimes);

            var stored = firstStart.AddMilliseconds(297041);
            var instant = InstantOf(frame);
            Assert.True(
                (instant.Minute * 60 + instant.Second) > (stored.Minute * 60 + stored.Second),
                "改播的下一段首幀必須讓 QCC 的 gate（分*60+秒）嚴格通過。");
        });
    }

    [Fact]
    public async Task 找不到段時回NO_DATA後收檔不回任何位元組()
    {
        // 153 實測：SEEKFILE 越界後沒有 FRAM，後續 READFILE/CLOSEFILE 逾時。
        // REA QC_Server.dll FUN_18000bd90 (568c0ce2, x86_64): 無資料時回 "NO DATA"。
        // REA QC_IPCAM_Aver.dll ReadFileResponseQCV8001/readQCV8001frame (13aaaaf5, x86_64):
        // "NO DATA" 使 pending gate 清除，客戶端可再送 SEEKFILE/CLOSEFILE。
        // 而 CLOSEFILE 本身**不回任何位元組**（客戶端五個送出點都沒有為它設 pending），
        // 回 "OK \0" 會被當成下一道命令的回應，整條連線之後全部錯位一格。
        var context = new PlaybackContext
        {
            Segments = [],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 1)),
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var start = new DateTime(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);
            var first = new QctekPlaybackSegment(0, start, @"C:\rec\none.mp4", DurationSeconds: 60);
            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), first, context, null, seekBaseUtc: start,
                    pacing: NoWaitPlaybackPacing.Create()));

            var wire = client.GetStream();
            await SendReadFileAsync(wire, timeout.Token);
            var noData = await ReadFrameAsync(wire, timeout.Token);
            Assert.Equal((ushort)0xFFFF, noData.Status);

            await SendCloseFileAsync(wire, timeout.Token);
            var result = await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
            Assert.Equal(QctekPlaybackEnd.CloseFile, result.End);
            Assert.Empty(result.Leftover);

            // 「完全沒有位元組」才是正確答案：用短逾時讀一格，讀不到（取消）才算通過。
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            quiet.CancelAfter(TimeSpan.FromMilliseconds(400));
            var extra = new byte[1];
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await wire.ReadExactlyAsync(extra, quiet.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    // ── 1× pacing ───────────────────────────────────────────────────────────

    [Fact]
    public async Task 初始領先讓前十三格不用等之後每格按錄影時刻放行()
    {
        // 2026-12-17 實測：縮小轉碼拿掉 -re 後 QCC 單路回放 172–224 幀/秒。
        // 規則：每輪第一格記 (牆鐘, 錄影時刻) 錨點，前 3 秒內容（此處每 0.25 秒一格
        // 共 13 格）一次放行讓 QCC 填滿 48 格預緩衝池；之後每格以 1× 放行。
        var times = Enumerable.Range(0, 30).Select(i => i * 0.25).ToArray();
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 10)),
        };
        var pacing = new SimulatedPacing();

        await WithPlaybackSessionAsync(
            context,
            seekBaseUtc: null,
            script: async (wire, ct) =>
            {
                for (var i = 0; i < 13; i++)
                {
                    await SendReadFileAsync(wire, ct);
                    var frame = await ReadFrameAsync(wire, ct);
                    AssertFrameInstant(frame, Start, i, times);
                }

                Assert.Equal(0, pacing.SleptMs);

                await SendReadFileAsync(wire, ct);
                AssertFrameInstant(await ReadFrameAsync(wire, ct), Start, 13, times);
                Assert.Equal(250, pacing.SleptMs);

                await SendReadFileAsync(wire, ct);
                AssertFrameInstant(await ReadFrameAsync(wire, ct), Start, 14, times);
                Assert.Equal(500, pacing.SleptMs);
            },
            pacing: pacing.Pacing);
    }

    [Fact]
    public async Task SEEKFILE之後重新取得初始領先不必追舊錨點()
    {
        // SEEKFILE 是操作員拖時間軸：QCC 會重新預緩衝。新落點的第一格必須重新錨定
        // （等待 0），而不是拿舊錨點去算「跳了 10 秒要等 10−3 秒」把畫面掛住。
        var times = Enumerable.Range(0, 121).Select(i => i * 0.25).ToArray();
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 10)),
        };
        var pacing = new SimulatedPacing();

        await WithPlaybackSessionAsync(
            context,
            seekBaseUtc: Start,
            script: async (wire, ct) =>
            {
                for (var i = 0; i < 14; i++)
                {
                    await SendReadFileAsync(wire, ct);
                    AssertFrameInstant(await ReadFrameAsync(wire, ct), Start, i, times);
                }

                Assert.Equal(250, pacing.SleptMs);

                // 跳到 10 秒處：沒有關鍵影格表時 fail-open 以落點為基準，第一格＝10.0 秒。
                await SendSeekFileAsync(wire, 10_000, ct);
                var seeked = await ReadFrameAsync(wire, ct);
                AssertFrameInstant(seeked, Start.AddSeconds(10), auIndex: 0, times);
                Assert.Equal(250, pacing.SleptMs);

                // 新輪的 3 秒領先內：下一格不必等。
                await SendReadFileAsync(wire, ct);
                AssertFrameInstant(await ReadFrameAsync(wire, ct), Start.AddSeconds(10), auIndex: 1, times);
                Assert.Equal(250, pacing.SleptMs);
            },
            pacing: pacing.Pacing);
    }

    [Fact]
    public async Task 換段後重新取得初始領先而不沿用上一段的錨點()
    {
        // 一段播完自動接下一段時 QCC 不會重開連線（同一個讀檔迴圈），新的段等於新一輪：
        // 錨點若沿用上一段，兩段之間的空檔會被算成「落後」或「跳躍」，第一格白白等一輪。
        // 領先縮成 100ms（模擬時鐘），讓兩段的差異表現在等待量上。
        var first = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", FrameTimes: [0.0, 1.0]);
        var second = new QctekPlaybackSegment(
            0, Start.AddSeconds(1.5), @"C:\rec\b.mp4", FrameTimes: [0.0, 1.0]);
        var context = new PlaybackContext
        {
            Segments = [first, second],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2, keyframeInterval: 2)),
        };
        var pacing = new SimulatedPacing { LeadMs = 100 };

        await WithPlaybackSessionAsync(
            context,
            seekBaseUtc: null,
            script: async (wire, ct) =>
            {
                for (var i = 0; i < 2; i++)
                {
                    await SendReadFileAsync(wire, ct);
                    var frame = await ReadFrameAsync(wire, ct);
                    Assert.Equal(Start.AddSeconds(i), InstantOf(frame));
                }

                Assert.Equal(900, pacing.SleptMs);

                // 第二段第一格（Start+1.5s）：重新錨定 → 不等。
                await SendReadFileAsync(wire, ct);
                var switched = await ReadFrameAsync(wire, ct);
                Assert.Equal(Start.AddSeconds(1.5), InstantOf(switched));
                Assert.Equal(900, pacing.SleptMs);

                // 第二段第二格（+1 秒）：只等 1 秒減領先 100ms＝900ms（不是舊錨點的 1000ms）。
                await SendReadFileAsync(wire, ct);
                var next = await ReadFrameAsync(wire, ct);
                Assert.Equal(Start.AddSeconds(2.5), InstantOf(next));
                Assert.Equal(1800, pacing.SleptMs);
            },
            pacing: pacing.Pacing);
    }

    [Fact]
    public async Task tmp續讀後重新取得初始領先而不沿用舊錨點()
    {
        // tmp 段讀到目前寫到的位置後重開來源續讀：QCC 沒重開連線，但對我們來說是
        // 新的 ffmpeg／新的影格序號，必須重新錨定；沿用舊錨點會把續讀的第一格多等一輪。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);
        try
        {
            var times = new[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5 };
            var keyframes = new[] { 0.0, 0.2 };
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: times[..4], KeyframeTimes: keyframes);
            var refreshed = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60,
                FrameTimes: times, KeyframeTimes: keyframes);

            var sourceCalls = 0;
            var sources = new Queue<byte[]>(
            [
                AnnexB(frames: 4, keyframeInterval: 2),
                AnnexB(frames: 4, keyframeInterval: 2),
            ]);
            var context = new PlaybackContext
            {
                Segments = [opened],
                CoverLookup = (_, from) => from > Start ? refreshed : null,
                SourceFactory = (_, _) =>
                {
                    if (Interlocked.Increment(ref sourceCalls) == 1)
                    {
                        Grow(tmpPath, 64);
                    }

                    return new FakeSource(sources.Dequeue());
                },
            };
            var pacing = new SimulatedPacing { LeadMs = 100 };

            var frames = await PlayAsync(context, expectedFrames: 6, pacing: pacing.Pacing);

            for (var i = 0; i < times.Length; i++)
            {
                Assert.Equal(Start.AddSeconds(times[i]), InstantOf(frames[i]));
            }

            // 前 0.0/0.1/0.2/0.3：0.2 與 0.3 各等 100ms。續讀（0.4／0.5）重新錨定後都在
            // 新領先 100ms 內＝不再等；沿用舊錨點會再多等 200ms。
            Assert.Equal(2, sourceCalls);
            Assert.Equal(200, pacing.SleptMs);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 大幅跳躍的影格在等滿上限後重錨且後續只等正常間隔()
    {
        // 攝影機停頓造成相鄰影格錄影時刻差 60 秒：不能等 57 秒，上限 5 秒；
        // 等滿後錨點要移到「這一格剛好到期」的位置，下一格（只晚 0.25 秒）才恢復 250ms，
        // 而不是因牆鐘仍落後再等第二次 5 秒或連環全送。
        var times = new[] { 0.0, 60.0, 60.25 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 120, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 2)),
        };
        var pacing = new SimulatedPacing();

        var frames = await PlayAsync(context, expectedFrames: 3, pacing: pacing.Pacing);

        Assert.Equal(Start, InstantOf(frames[0]));
        Assert.Equal(Start.AddSeconds(60), InstantOf(frames[1]));
        Assert.Equal(Start.AddSeconds(60.25), InstantOf(frames[2]));
        Assert.Equal(5000 + 250, pacing.SleptMs);
        // 預設每 50ms 輪詢一次：5000/50 + 250/50 = 105 次。
        Assert.Equal(105, pacing.SleepCalls);
    }

    [Fact]
    public async Task 等待pacing時收到CLOSEFILE會打斷等待且不送出該格()
    {
        // 操作員按停止時 QCC 送 CLOSEFILE；如果伺服器正卡在 pacing 等待裡，
        // 不能等滿才處理（畫面多定格），也不能先把那一格送出去（多出一格）。
        var times = Enumerable.Range(0, 20).Select(i => i * 0.25).ToArray();
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 10)),
        };
        using var pacing = new GatedPacing();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), segment, context, null, pacing: pacing.Pacing));

            var wire = client.GetStream();
            for (var i = 0; i < 13; i++)
            {
                await SendReadFileAsync(wire, timeout.Token);
                AssertFrameInstant(await ReadFrameAsync(wire, timeout.Token), Start, i, times);
            }

            Assert.False(pacing.EnteredSleep.Task.IsCompleted);

            // 第 14 格（3.25 秒）要等 250ms；等伺服器進到 Sleep 之後才送 CLOSEFILE。
            await SendReadFileAsync(wire, timeout.Token);
            await pacing.EnteredSleep.Task.WaitAsync(timeout.Token);
            await SendCloseFileAsync(wire, timeout.Token);
            await Task.Delay(100, timeout.Token);
            pacing.ReleaseSleep.Set();

            var result = await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
            Assert.Equal(QctekPlaybackEnd.CloseFile, result.End);
            Assert.Empty(result.Leftover);

            // 那一格不能送出來：等待被打斷後直接回去讀 CLOSEFILE 並結束。
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            quiet.CancelAfter(TimeSpan.FromMilliseconds(400));
            var probe = new byte[8];
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                async () => await wire.ReadExactlyAsync(probe, quiet.Token));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 等待pacing時收到往前繼續的SEEKFILE會把該格放回而不漏一格()
    {
        // SEEKFILE 落在目前段之前時「繼續往前播、不重開來源」：等待被打斷的那一格
        // 必須 PushBack 回 reader，否則下一次 READFILE 會直接拿下一格——畫面不知不覺
        // 少了一格，而且錨點還在原處。這裡用負毫秒讓 SEEKFILE 落到段起點之前。
        var times = new[] { 0.0, 3.25, 3.5 };
        var segment = new QctekPlaybackSegment(
            0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 2)),
        };
        using var pacing = new GatedPacing();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), segment, context, null,
                    seekBaseUtc: Start, pacing: pacing.Pacing));

            var wire = client.GetStream();
            await SendReadFileAsync(wire, timeout.Token);
            Assert.Equal(Start, InstantOf(await ReadFrameAsync(wire, timeout.Token)));

            // 第 2 格（3.25 秒）要等 250ms；等伺服器進到 Sleep 之後送落在段前的 SEEKFILE。
            await SendReadFileAsync(wire, timeout.Token);
            await pacing.EnteredSleep.Task.WaitAsync(timeout.Token);
            await SendSeekFileAsync(wire, -1000, timeout.Token);
            await Task.Delay(100, timeout.Token);
            pacing.ReleaseSleep.Set();

            // 收到的是被打斷的 3.25 秒那一格，不是被跳過的 3.5 秒。
            var kept = await ReadFrameAsync(wire, timeout.Token);
            Assert.Equal(Start.AddSeconds(3.25), InstantOf(kept));

            await SendCloseFileAsync(wire, timeout.Token);
            var result = await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
            Assert.Equal(QctekPlaybackEnd.CloseFile, result.End);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 兩條回放連線的節奏錨點各自獨立不會互相拖累()
    {
        // 十條連線共用一份日誌、同一個行程：錨點只能是每次 RunSync 的區域狀態。
        // 若意外共用，第二條連線（不同小時的段）第一格會被第一條的錨點判成跳了一小時。
        QctekPlaybackSegment SegmentAt(DateTime start) => new(
            0, start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0, 4.0]);

        var firstStart = Start;
        var firstContext = new PlaybackContext
        {
            Segments = [SegmentAt(firstStart)],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2, keyframeInterval: 2)),
        };
        var firstPacing = new SimulatedPacing();
        var firstFrames = await PlayAsync(firstContext, expectedFrames: 2, pacing: firstPacing.Pacing);
        Assert.Equal(firstStart, InstantOf(firstFrames[0]));
        Assert.Equal(firstStart.AddSeconds(4), InstantOf(firstFrames[1]));
        Assert.Equal(1000, firstPacing.SleptMs);

        var secondStart = Start.AddHours(1);
        var secondContext = new PlaybackContext
        {
            Segments = [SegmentAt(secondStart)],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2, keyframeInterval: 2)),
        };
        var secondPacing = new SimulatedPacing();
        var secondFrames = await PlayAsync(secondContext, expectedFrames: 2, pacing: secondPacing.Pacing);
        Assert.Equal(secondStart, InstantOf(secondFrames[0]));
        Assert.Equal(secondStart.AddSeconds(4), InstantOf(secondFrames[1]));
        // 自己的第一格重新錨定（不等），4 秒處才等 1 秒；若共用前一條的錨點會多等 5 秒上限。
        Assert.Equal(1000, secondPacing.SleptMs);
    }

    // ── 通道邊界（§318）────────────────────────────────────────────────────

    [Fact]
    public void 回放通道收到非NetworkStream時回ArgumentException()
    {
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60);
        var context = new PlaybackContext { Segments = [segment] };
        using var memory = new MemoryStream();

        var ex = Assert.Throws<ArgumentException>(() => QctekPlaybackSession.RunSync(memory, segment, context, null));
        Assert.Contains("NetworkStream", ex.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => QctekPlaybackSession.RunSync(null!, segment, context, null));
        Assert.Throws<ArgumentNullException>(() => QctekPlaybackSession.RunSync(memory, null!, context, null));
        Assert.Throws<ArgumentNullException>(() => QctekPlaybackSession.RunSync(memory, segment, null!, null));
    }

    [Fact]
    public async Task 未知命令與讀不懂的SEEKFILE會被忽略而通道仍可續用()
    {
        // 真機同一條線會混進別的命令：讀不懂的 SEEKFILE 與未知命令都只記一行日誌後忽略，
        // 不能把整條回放連線收掉。
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0, 0.1]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 2, keyframeInterval: 1)),
        };
        var logs = new ConcurrentQueue<string>();

        await WithPlaybackSessionAsync(context, seekBaseUtc: null, async (wire, ct) =>
        {
            await wire.WriteAsync("WHAT\0"u8.ToArray(), ct);
            await wire.WriteAsync("SEEKFILE nope\0"u8.ToArray(), ct);
            await SendReadFileAsync(wire, ct);
            var frame = await ReadFrameAsync(wire, ct);
            Assert.NotEqual(0xFFFF, frame.Status);
        }, log: logs.Enqueue);

        Assert.Contains(logs, line => line.Contains("未知命令", StringComparison.Ordinal));
        Assert.Contains(logs, line => line.Contains("讀不懂的 SEEKFILE", StringComparison.Ordinal));
    }

    // ── 錯誤路徑與邊界（§319）─────────────────────────────────────────────

    [Fact]
    public async Task 回放通道會先處理交棒時帶進來的殘餘命令()
    {
        // QCC 會把 OPENSECOND 與下一道命令（READFILE／CLOSEFILE）寫在同一個封包裡；
        // 交棒殘餘沒接回命令緩衝，那道命令就永遠不會被處理。
        var times = new[] { 0.0, 0.1 };
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: times);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: times.Length, keyframeInterval: 1)),
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var run = Task.Run(() =>
                QctekPlaybackSession.RunSync(
                    accepted.GetStream(), context.Segments[0], context, null,
                    initial: "READFILE\0"u8.ToArray(),
                    pacing: NoWaitPlaybackPacing.Create()));

            var wire = client.GetStream();
            // 不送 READFILE：殘餘命令本身就要觸發第一格。
            var first = await ReadFrameAsync(wire, timeout.Token);
            AssertFrameInstant(first, Start, auIndex: 0, times);

            await SendCloseFileAsync(wire, timeout.Token);
            await run.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void 續讀時沒有錨點或來源建不起來會回null()
    {
        // 沒有 FrameTimes：錨點解析不出來（沒有可對齊的影格時刻）。
        var noTimes = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60);
        var context = new PlaybackContext { Segments = [noTimes] };
        Assert.Null(QctekPlaybackSession.FrameReader.TryCreateContinuation(
            context, noTimes, lastSentUtc: null, log: null, tag: "#t"));

        // 錨點有（尚未送出＝從檔頭續讀），但來源建立失敗：只記一行日誌、回 null 讓呼叫端掛著等。
        var withTimes = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0, 0.1]);
        var logs = new ConcurrentQueue<string>();
        var noSource = new PlaybackContext { Segments = [withTimes], SourceFactory = (_, _) => null };
        Assert.Null(QctekPlaybackSession.FrameReader.TryCreateContinuation(
            noSource, withTimes, lastSentUtc: null, logs.Enqueue, "#t"));
        Assert.Contains(logs, line => line.Contains("續讀來源建立失敗", StringComparison.Ordinal));
    }

    [Fact]
    public void 檔案不存在時GrownBytes回0()
    {
        // 開檔前量不到長度（-1）＝沒有證據說檔案長大，不續讀。
        var missing = Path.Combine(Path.GetTempPath(), $"helivms-pb-missing-{Guid.NewGuid():N}.mp4");
        var segment = new QctekPlaybackSegment(0, Start, missing, DurationSeconds: 60, FrameTimes: [0.0]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 1, keyframeInterval: 1)),
        };

        using var reader = QctekPlaybackSession.FrameReader.TryCreate(context, segment, Start, null, "#t", out _);
        Assert.NotNull(reader);
        Assert.Equal(0, reader!.GrownBytes());
    }

    [Fact]
    public void 時間戳清單比影格短時從最後已知時刻往後推33毫秒()
    {
        // 探測被截斷或分組多出一格：維持單調（+33ms/格），回頭或跳躍會讓 QCC 進度條抖動。
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0, 0.1]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource(AnnexB(frames: 4, keyframeInterval: 1)),
        };

        using var reader = QctekPlaybackSession.FrameReader.TryCreate(context, segment, Start, null, "#t", out _);
        Assert.NotNull(reader);
        var instants = new List<DateTime>();
        while (reader!.TryNext(out _, out var frameUtc))
        {
            instants.Add(frameUtc);
        }

        Assert.True(instants.Count >= 4, $"應讀到 4 格，實際 {instants.Count}");
        Assert.Equal(Start, instants[0]);
        Assert.Equal(Start.AddSeconds(0.1), instants[1]);
        Assert.Equal(Start.AddSeconds(0.1).AddMilliseconds(33), instants[2]);
        Assert.Equal(Start.AddSeconds(0.1).AddMilliseconds(66), instants[3]);
    }

    [Fact]
    public void 背景預讀來源丟例外時視為讀完而不是卡住()
    {
        // 來源被收掉或管線斷了：預讀執行緒收尾並讓 TryNext 回 false，不能讓 READFILE 永遠等下去。
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new ThrowingReadSource(),
        };

        using var reader = QctekPlaybackSession.FrameReader.TryCreate(context, segment, Start, null, "#t", out _);
        Assert.NotNull(reader);
        Assert.False(reader!.TryNext(out _, out _));
    }

    [Fact]
    public void 來源收尾丟例外時不會讓回放通道崩潰()
    {
        // DisposeQuietly 吞掉 DisposeAsync 的例外：收尾失敗不該讓整個回放通道失敗。
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new ThrowingDisposeSource(),
        };

        var reader = QctekPlaybackSession.FrameReader.TryCreate(context, segment, Start, null, "#t", out _);
        Assert.NotNull(reader);
        reader!.Dispose();
    }

    private sealed class ThrowingReadSource : IQctekLiveSource
    {
        public Stream Output { get; } = new ThrowingReadStream();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private sealed class ThrowingReadStream : Stream
        {
            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new IOException("pipe broken");

            public override long Position
            {
                get => 0;
                set => throw new NotSupportedException();
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new IOException("pipe broken");

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    private sealed class ThrowingDisposeSource : IQctekLiveSource
    {
        public Stream Output { get; } = new MemoryStream(AnnexB(frames: 1, keyframeInterval: 1));

        public ValueTask DisposeAsync() => ValueTask.FromException(new IOException("dispose failed"));
    }

    [Fact]
    public async Task tmp段長大但新內容還不成形時掛著等而不是重開來源()
    {
        // 檔案長大了（GrownBytes > 0）但重新探測的段沒有任何晚於已送出時刻的影格：
        // 續讀錨點解析不出來（TryCreateContinuation 回 null）→ 掛著等下一輪，而不是重開來源空轉。
        var tmpPath = NewTemporarySegmentPath();
        File.WriteAllBytes(tmpPath, new byte[128]);

        try
        {
            var times = new[] { 0.0, 0.1, 0.2, 0.3 };
            var keyframes = new[] { 0.0, 0.2 };
            var opened = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60, FrameTimes: times, KeyframeTimes: keyframes);
            // 重新探測到的段：時刻表與開啟時相同（新位元組還沒形成可讀的影格）。
            var refreshed = new QctekPlaybackSegment(
                0, Start, tmpPath, DurationSeconds: 60, FrameTimes: times, KeyframeTimes: keyframes);

            var sourceCalls = 0;
            var context = new PlaybackContext
            {
                Segments = [opened],
                CoverLookup = (_, from) => from > Start ? refreshed : null,
                SourceFactory = (_, _) =>
                {
                    if (Interlocked.Increment(ref sourceCalls) == 1)
                    {
                        // ffmpeg 還在寫：開啟來源之後檔案又長大了（GrownBytes 的判準）。
                        Grow(tmpPath, 64);
                    }

                    return new FakeSource(AnnexB(frames: 4, keyframeInterval: 2));
                },
            };

            var started = DateTime.UtcNow;
            var frames = await PlayToEndAsync(context, liveEdgeHoldMs: 300);
            var waitedMs = (DateTime.UtcNow - started).TotalMilliseconds;

            Assert.Equal(4, frames.Count);
            Assert.Equal(1, sourceCalls);
            Assert.True(waitedMs >= 200, $"沒有等內容就收斂（{waitedMs:F0}ms）。");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(tmpPath)!, recursive: true);
        }
    }

    [Fact]
    public async Task 來源只有參數集沒有影格時對齊讀到段尾而不是卡住()
    {
        // 來源只吐 SPS/PPS、沒有任何可送出的 AU：AlignToKeyframe 讀到段尾就結束，
        // 上層走「段讀完」路徑，不會讓 READFILE 永遠等不到回應。
        var segment = new QctekPlaybackSegment(0, Start, @"C:\rec\a.mp4", DurationSeconds: 60, FrameTimes: [0.0]);
        var context = new PlaybackContext
        {
            Segments = [segment],
            SourceFactory = (_, _) => new FakeSource([.. SpSc(), .. PpSc()]),
        };

        var frames = await PlayToEndAsync(context, liveEdgeHoldMs: 300);
        Assert.Empty(frames);
    }
}