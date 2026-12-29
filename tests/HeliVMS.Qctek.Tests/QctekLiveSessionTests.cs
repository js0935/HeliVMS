using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 即時影像通道：keepalive 解析、<c>GET_LIVE_START</c> 的交棒、以及 loopback 實測的
/// 「keepalive → 開來源 → FRAM 輸出」。
/// <para>
/// 端到端用 <see cref="NemoServer"/>（臨時埠、loopback）與假的記憶體來源跑完整條鏈：
/// 這是「線路位元組 + 狀態機 + 交棒」第一次真的接起來的地方——任何一段的長度差 1，
/// QCC 端的症狀都只是「連著但沒畫面」，只有這種測試能在出貨前抓到。
/// </para>
/// </summary>
public class QctekLiveSessionTests
{
    // ── 測試用的 H.264（NAL type 正確、內容隨意）────────────────────────────

    private static byte[] SpSc() => [0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f];
    private static byte[] PpSc() => [0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80];
    private static byte[] IdrSc() => [0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11];
    private static byte[] SliceSc() => [0x00, 0x00, 0x00, 0x01, 0x41, 0x9a, 0x22, 0x33];

    private static byte[] AnnexBStream() => [.. SpSc(), .. PpSc(), .. IdrSc(), .. SliceSc()];

    // ── keepalive 解析 ─────────────────────────────────────────────────────

    private static byte[] KeepAlive(int subStream, params int[] channelIndexes)
    {
        var packet = new byte[QctekLiveSession.KeepAliveLength];
        "QCTEK_RM"u8.CopyTo(packet);
        packet[8] = 0x01;
        packet[11] = 0x01; // +0x08 起的真機慣例 01 00 00 01
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(0x0c), subStream);
        foreach (var index in channelIndexes)
        {
            packet[0x10 + (index >> 3)] |= (byte)(1 << (index & 7));
        }

        return packet;
    }

    [Fact]
    public void keepalive解析讀出碼流與頻道位圖()
    {
        var ok = QctekLiveSession.TryParseKeepAlive(KeepAlive(1, 0, 2, 5), out var subStream, out var channels);

        Assert.True(ok);
        Assert.Equal(1, subStream); // 子碼流
        Assert.True(channels[0]);
        Assert.False(channels[1]);
        Assert.True(channels[2]);
        Assert.True(channels[5]);
        Assert.False(channels[1023]);
    }

    [Fact]
    public void keepalive開頭錯誤或碼流欄位為負時拒絕解析()
    {
        Assert.False(QctekLiveSession.TryParseKeepAlive(new byte[0x90], out _, out _));

        var badType = KeepAlive(-1);
        Assert.False(QctekLiveSession.TryParseKeepAlive(badType, out _, out _));

        // 位元組不夠 0x90：等下一包，不是錯誤。
        Assert.False(QctekLiveSession.TryParseKeepAlive(KeepAlive(0)[..0x8f], out _, out _));
    }

    // ── GET_LIVE_START 的交棒旗標（session 層）──────────────────────────────

    private static byte[] LiveStartRequest()
        => [.. Encoding.ASCII.GetBytes("GET_LIVE_START admin QCV8001_AUTH"), (byte)0];

    private static byte[] AuthCodeReply()
        => [.. Encoding.ASCII.GetBytes("QCV8001_AUTH_SENDCODE " + new string('a', 32)), (byte)0];

    [Fact]
    public void 即時影像開啟的成功回覆是剛好四個位元組()
    {
        var session = new QctekSession(new LiveContext());

        var challenge = session.Advance(LiveStartRequest());
        Assert.Equal(27, challenge.Reply!.Length);
        Assert.False(challenge.Live);

        var result = session.Advance(AuthCodeReply());

        // "OK "＋NUL（黃金抓包 4f4b2000）。多一個或少一個位元組，客戶端的
        // keepalive 解析就錯位——「即時影像永遠連不上」的最短解釋。
        Assert.Equal(new byte[] { 0x4f, 0x4b, 0x20, 0x00 }, result.Reply);
        Assert.True(result.Live);
    }

    [Fact]
    public void framed的即時影像開啟用FramedWithNul框法()
    {
        var session = new QctekSession(new LiveContext());

        var challenge = session.Advance(
            [.. NemoMessage.Encode(Encoding.ASCII.GetBytes("GET_LIVE_START admin QCV8001_AUTH"))]);
        Assert.NotNull(challenge.Reply);

        var result = session.Advance(AuthCodeReply());

        // 真機框法：標頭只宣告 "OK " 的 3 bytes，NUL 寫在宣告長度之外（實際 4 bytes）。
        var wire = result.Reply!;
        Assert.True(NemoMessage.TryDecode(wire, out var payload, out var consumed));
        Assert.Equal("OK "u8.ToArray(), payload);
        Assert.Equal(0, wire[consumed]); // 第 4 個位元組是 NUL
        Assert.True(result.Live);
    }

    [Fact]
    public void 已授權的連線再次開啟即時影像也會交棒()
    {
        var session = new QctekSession(new LiveContext());
        session.Advance(LiveStartRequest());
        var first = session.Advance(AuthCodeReply());
        Assert.True(first.Live);

        // 同一條連線重開即時影像（客戶端斷線重連會這樣）：命令已授權、不必再挑戰。
        var again = session.Advance(LiveStartRequest());
        Assert.Equal(new byte[] { 0x4f, 0x4b, 0x20, 0x00 }, again.Reply);
        Assert.True(again.Live);
    }

    // ── 端到端（loopback + 假來源）─────────────────────────────────────────

    private sealed class FakeLiveSource(byte[] payload, IQctekLiveAudio? audio = null, string? diagnosticDetail = null, bool throwOnDispose = false) : IQctekLiveSource
    {
        private readonly MemoryStream _stream = new(payload);

        public int Disposed { get; private set; }

        public Stream Output => _stream;

        public IQctekLiveAudio? Audio => audio;

        public string? DiagnosticDetail => diagnosticDetail;

        public ValueTask DisposeAsync()
        {
            Disposed++;
            _stream.Dispose();
            if (throwOnDispose)
            {
                throw new InvalidOperationException("dispose boom");
            }

            return ValueTask.CompletedTask;
        }
    }

    /// <summary>假的音訊來源：依固定大小的「datagram」吐出 µ-law 位元組，吐完回 0。</summary>
    private sealed class FakeLiveAudio(byte[] payload, int chunk = 200) : IQctekLiveAudio
    {
        private int _offset;

        public int Reads { get; private set; }

        public int Read(Span<byte> destination)
        {
            if (_offset >= payload.Length)
            {
                return 0;
            }

            var take = Math.Min(Math.Min(chunk, destination.Length), payload.Length - _offset);
            payload.AsSpan(_offset, take).CopyTo(destination);
            _offset += take;
            Reads++;
            return take;
        }
    }

    /// <summary>
    /// 影像讀不完的來源：先吐一次影像，之後阻塞到被釋放。
    /// </summary>
    /// <remarks>
    /// 音訊由 tick 執行緒從另一個來源讀，影像一旦 EOF，消費執行緒的收尾會把整個來源
    /// 釋放（連音訊一起），音訊測試就永遠等不到第二包。
    /// </remarks>
    private sealed class NeverEndingStream(byte[] payload) : Stream
    {
        private readonly MemoryStream _inner = new(payload);
        private readonly ManualResetEventSlim _released = new(false);

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _inner.Read(buffer, offset, count);
            if (read > 0)
            {
                return read;
            }

            _released.Wait(TimeSpan.FromSeconds(30));
            return 0;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _released.Set();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class EndlessLiveSource(byte[] payload, IQctekLiveAudio? audio) : IQctekLiveSource
    {
        private readonly NeverEndingStream _stream = new(payload);

        public Stream Output => _stream;

        public IQctekLiveAudio? Audio => audio;

        public ValueTask DisposeAsync()
        {
            _stream.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class LiveContext : IQctekDeviceContext
    {
        public Func<int, int, IQctekLiveSource?>? Factory { get; init; }

        public string ServerVersion => "QCV8001";

        /// <summary>頻道數；預設 1 路，多路位圖的測試（來源建立並行）需要 2 路以上。</summary>
        public int Channels { get; init; } = 1;

        public int ChannelCount => Channels;

        /// <summary>頻道名稱：預設一台。診斷行要以名稱為主，測試用它證明名稱真的被查出來用。</summary>
        public IReadOnlyList<string> Names { get; init; } = ["攝影機001"];

        public IReadOnlyList<string> ChannelNames => Names;

        public int MaxStreams => 2;

        public bool HasVnc => false;

        public bool TryAuthenticate(string user, string password) => user == "admin";

        public bool IsKnownUser(string user) => user == "admin";

        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream)
            => Factory?.Invoke(channelIndex, subStream);

        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month) => new bool[31];

        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day) => new byte[768];

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc) => null;
        public DateTime? LatestRecordingUtc(int channelIndex) => null;


        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit)
            => QctekEventPage.Empty;

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => null;
    }

    private sealed record FramPacket(int Channel, ushort Status, byte[] Media, byte[] Payload)
    {
        /// <summary>media 幀的 type（1＝視訊、2＝參數）；狀態幀為 0。</summary>
        public int Type => Media.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(Media) : 0;
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        // throwOnEndOfStream（預設 true）：對端提前關閉時拋錯，而不是讓後續斷言
        // 對著半包資料講出模糊的錯誤。
        await stream.ReadAtLeastAsync(buffer, buffer.Length, true, ct);
    }

    private static async Task<FramPacket> ReadFramAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[8];
        await ReadExactAsync(stream, header, ct);
        var channel = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(4));
        var status = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(6));
        if (status != 0)
        {
            return new FramPacket(channel, status, [], []);
        }

        var media = new byte[0x38];
        await ReadExactAsync(stream, media, ct);
        var video = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x08));
        var block1 = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x0c));
        var block2 = BinaryPrimitives.ReadInt32LittleEndian(media.AsSpan(0x10));
        var payload = new byte[block1 + block2 + video];
        await ReadExactAsync(stream, payload, ct);
        return new FramPacket(channel, status, media, payload);
    }

    /// <summary>模擬 QCC 的登入：GET_LIVE_START → 挑戰 → 認證碼 → "OK "＋NUL。</summary>
    private static async Task LoginAsync(Stream stream, CancellationToken ct)
    {
        await stream.WriteAsync(LiveStartRequest(), ct);

        var challenge = new byte[27];
        await ReadExactAsync(stream, challenge, ct);

        await stream.WriteAsync(AuthCodeReply(), ct);

        var ok = new byte[4];
        await ReadExactAsync(stream, ok, ct);
        Assert.Equal(new byte[] { 0x4f, 0x4b, 0x20, 0x00 }, ok);
    }

    /// <summary>等日誌出現指定片段（通道結束的結論行由連線執行緒寫入，測試端要等）。</summary>
    private static async Task WaitForLogAsync(
        System.Collections.Concurrent.ConcurrentQueue<string> logs, string fragment, CancellationToken ct)
    {
        // 10 秒在整機被別的負載吃滿時不夠（2026-12-05 00:47 實測：pb_rate 11 條併發把
        // box 推到 97%，這條在 10 秒線上偶發紅、單獨跑綠）。30 秒不改變斷言——
        // 日誌行該出現還是要出現，只是不再把「機器慢」誤判成「產品壞」。
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (logs.Any(line => line.Contains(fragment, StringComparison.Ordinal)))
            {
                return;
            }

            await Task.Delay(50, ct);
        }

        Assert.Fail($"日誌沒有出現「{fragment}」：{string.Join("／", logs)}");
    }

    [Fact]
    public async Task 位圖要求的頻道會輸出關鍵與非關鍵影格的FRAM()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        // 客戶端每 250ms 一個 keepalive（bit 0），像真 QCC 一樣。
        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            // 假來源一次讀完：AU 分組會交出 IDR AU 與 P AU 各一個，tick 逐個輸出。
            // 音訊幀（type=2，每頻道開流時一個）不算影像幀。
            var frames = new List<FramPacket>();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (frames.Count < 2 && DateTime.UtcNow < deadline)
            {
                var packet = await ReadFramAsync(stream, timeout.Token);
                if (packet.Status == 0 && packet.Type == 1)
                {
                    frames.Add(packet);
                }
            }

            Assert.Equal(2, frames.Count);

            var keyframe = frames[0];
            Assert.Equal(0, keyframe.Channel);
            Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(keyframe.Media.AsSpan(0x00)));
            Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(keyframe.Media.AsSpan(0x04)));

            // 關鍵影格：block1 = SPS＋4-byte start code，且在 video 之前。
            Assert.Equal(SpSc(), keyframe.Payload[..SpSc().Length]);
            Assert.Equal(PpSc(), keyframe.Payload.Skip(SpSc().Length).Take(PpSc().Length).ToArray());
            Assert.Equal(IdrSc(), keyframe.Payload[^IdrSc().Length..]);

            var pFrame = frames[1];
            Assert.Equal(0, pFrame.Channel);
            Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(pFrame.Media.AsSpan(0x0c))); // 非關鍵：block1 空
            Assert.Equal(SliceSc(), pFrame.Payload);
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 來源缺席的頻道每秒回八位元組狀態幀()
    {
        // 40 秒：這條在整機滿載時（11 條 pb_rate 併發把 box 推到 97%）曾於 10 秒線上
        // 偶發紅、單獨跑綠——延長的是容忍度，斷言不變。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource([], diagnosticDetail: "exit=1 stderr=Error opening input") }; // 來源立即結束，帶診斷
        await using var server = new NemoServer(context, IPAddress.Loopback, 0, logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            // 來源立即結束：狀態幀 0x8004（proxy 未建立/重試中），且診斷要寫進 log。
            // StartChannel 會先送一包初始音訊幀（type=2），所以要跳過非狀態幀。
            FramPacket packet;
            do
            {
                packet = await ReadFramAsync(stream, timeout.Token);
            }
            while (packet.Status == 0);

            Assert.Equal(0, packet.Channel);
            Assert.Equal(0x8004, packet.Status);
            Assert.Empty(packet.Media); // 狀態幀只有 8 bytes
            await WaitForLogAsync(logs, "無影格", timeout.Token);
            await WaitForLogAsync(logs, "來源結束", timeout.Token);
            Assert.Contains(logs, l => l.Contains("Error opening input", StringComparison.Ordinal));
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 診斷行以攝影機名稱標示頻道而不是序號()
    {
        // 現場調閱 %TEMP%\helivms-qctek.log 時，「頻道 4」對不出任何一台攝影機——
        // QCC 介面與監看牆顯示的都是名稱，而這幾行正是判斷「哪一台沒畫面、哪一台在丟影格」
        // 的唯一證據。名稱來自 SQLite，所以驗的是「查得到就用名稱」，而不是寫死的字串，
        // 因此刻意給一個不會出現在其他地方的名字。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Names = ["前門"],
            Factory = (_, _) => new FakeLiveSource([]), // 立即結束 → 每秒送狀態幀並記「無影格」
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, 0, logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            await WaitForLogAsync(logs, "無影格", timeout.Token);
            var noFrame = logs.First(line => line.Contains("無影格", StringComparison.Ordinal));
            Assert.Contains("前門", noFrame, StringComparison.Ordinal);
            Assert.DoesNotContain("頻道 0", noFrame, StringComparison.Ordinal);
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 位圖撤掉的頻道其來源會被收掉()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        FakeLiveSource? source = null;
        var context = new LiveContext { Factory = (_, _) => source = new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        // 先勾上 bit 0（等來源真的被建立），再送一個空白位圖的 keepalive。
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (source is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.NotNull(source);
        await stream.WriteAsync(KeepAlive(0), timeout.Token); // bit 全空

        deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (source.Disposed == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.Equal(1, source.Disposed);
    }

    [Fact]
    public async Task 自主模式從日誌就能看出頻道進出位圖()
    {
        // 自主模式不能靠目視驗證 QCC 的畫面，唯一能分辨「沒訂閱」與「訂了但沒推」的
        // 就是 %TEMP%\helivms-qctek.log。位圖進出的字串若被寫成一串問號，現場就只剩猜。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        FakeLiveSource? source = null;
        var context = new LiveContext { Factory = (_, _) => source = new FakeLiveSource(AnnexBStream()) };
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        await stream.WriteAsync(KeepAlive(0), timeout.Token); // 空位圖：QCC 還沒把頻道放上牆
        await WaitForLogAsync(logs, "keepalive 位圖有變", timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (source is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50, timeout.Token);
        }
        Assert.NotNull(source);

        await stream.WriteAsync(KeepAlive(0), timeout.Token);
        await WaitForLogAsync(logs, "頻道離開位圖", timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "頻道回到位圖", timeout.Token);

        Assert.DoesNotContain(logs, line => line.StartsWith("LIVE?", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 第一個keepalive到達前不會寫出任何位元組()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        // 真機逐包證據（黃金抓包 stream 48，2026-11-14 重析）：QCC 在 "OK " 後
        // +14.5ms 送第一個 keepalive、真機再 +30ms 才送第一個 FRAM。提早送
        //（舊版「連線即推流」）的失敗實錄（stream 163）：QCC 收到資料後 3.5ms
        // 就以 RST 拒絕——它還沒送出 keepalive、還沒進入讀取狀態。這裡故意不送
        // keepalive：600ms 內必須一個位元組都收不到（舊版 ~10ms 就寫出音訊幀）。
        client.ReceiveTimeout = 600;
        var byteBeforeKeepAlive = false;
        try
        {
            var n = stream.Read(new byte[1], 0, 1);
            byteBeforeKeepAlive = n > 0;
        }
        catch (IOException ex) when (ex.InnerException is SocketException)
        {
            // 逾時＝沒有位元組＝正確。
        }

        Assert.False(byteBeforeKeepAlive, "第一個 keepalive 之前不該寫出任何位元組");

        // 送出訂閱（bit 0）：通道才開始輸出，且輸出必須在寬限內到達。
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var gotVideo = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!gotVideo && DateTime.UtcNow < deadline)
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            gotVideo = packet.Status == 0 && packet.Type == 1;
        }

        Assert.True(gotVideo, "keepalive 之後應該開始輸出影像幀");
    }

    // ── 啟動突發（ffmpeg 把 RTSP 輸入緩衝一次倒出來）──────────────────────

    private static QctekAccessUnit KeyUnit(byte[] video) => new(true, SpSc(), PpSc(), video);

    private static QctekAccessUnit SliceUnit() => new(false, [], [], SliceSc());

    [Fact]
    public void 啟動突發不會把關鍵影格擠出佇列()
    {
        // 實測（VIVOTEK IP9164-HT、1080p15）：ffmpeg 建立 RTSP 工作階段後第一包是
        // SPS/PPS/IDR，1 毫秒後又一包 27 個 P-frame，兩包都遠早於第一個 33ms tick。
        // 容量小於這個突發量時，「滿了丟最舊」會先丟掉那張 IDR，QCC 從此只收到
        // 解不開的 P-frame——連線正常、畫面全黑、日誌乾淨，要等下一個 GOP。
        var queue = new LiveFrameQueue(QctekLiveSession.QueueCapacity);
        var keyframe = KeyUnit(IdrSc());
        queue.Push(keyframe);
        for (var i = 0; i < 27; i++)
        {
            queue.Push(SliceUnit());
        }

        Assert.Equal(0, queue.Dropped);
        Assert.True(queue.TryPop(out var first));
        Assert.Same(keyframe, first);
    }

    [Fact]
    public void 新的關鍵影格到達時會清掉積壓的舊影格()
    {
        // 積壓超過容量時，「丟最舊」會把唯一的解碼起點丟掉，剩下的 P-frame 解不開。
        // 新關鍵影格自己就帶著 SPS/PPS，整段舊積壓都已被它超越，直接從它重開。
        var queue = new LiveFrameQueue(4);
        for (var i = 0; i < 4; i++)
        {
            queue.Push(SliceUnit());
        }

        var keyframe = KeyUnit(IdrSc());
        queue.Push(keyframe);

        Assert.Equal(4, queue.Dropped);
        Assert.True(queue.TryPop(out var first));
        Assert.Same(keyframe, first);
    }

    [Fact]
    public async Task 啟動突發後的第一個資料幀是含SPS的關鍵影格()
    {
        // 端到端重現現場：來源一次吐出 IDR 加 27 個 P-frame（比佇列容量更早發生的
        // 那一種突發）。送給 QCC 的第一個資料幀必須是 block1 > 0 的關鍵影格——
        // QCC 只以 block1 判關鍵影格，缺 SPS 的 IDR 會被它當非關鍵丟棄，畫面永遠
        // 起不來，而且沒有任何錯誤訊息。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var burst = new List<byte>();
        burst.AddRange(AnnexBStream());
        burst.AddRange(Enumerable.Repeat(SliceSc(), 26).SelectMany(slice => slice));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource([.. burst]) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            FramPacket? first = null;
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (first is null && DateTime.UtcNow < deadline)
            {
                var packet = await ReadFramAsync(stream, timeout.Token);
                if (packet.Status == 0 && packet.Type == 1) // 跳過音訊幀（type=2）
                {
                    first = packet;
                }
            }

            Assert.NotNull(first);
            Assert.Equal(SpSc().Length, BinaryPrimitives.ReadInt32LittleEndian(first!.Media.AsSpan(0x0c)));
            Assert.Equal(SpSc(), first.Payload[..SpSc().Length]);
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public void 音訊幀與真機黃金抓包逐位元組一致()
    {
        // 黃金抓包的 type=2 幀（channel 0）：56B 頭 + 1000B µ-law payload。時戳欄位
        // 動態，這裡注入真機抓包同一瞬間的值做逐位元組比對。
        var unixSeconds = 0x6af5b212L; // 1773482693（抓包瞬間）
        var microSeconds = 525_000;     // 抓包瞬間的當秒微秒
        var frame = QctekLivePackets.AudioFrame(0, unixSeconds, microSeconds);

        Assert.Equal(8 + 0x38 + 1000, frame.Length);
        var media = frame.AsSpan(8, 0x38);
        Assert.Equal(2, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(media));
        Assert.Equal(200, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(media[0x04..]));
        Assert.Equal(1000, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(media[0x08..]));
        Assert.Equal(0, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(media[0x0c..]));
        Assert.Equal(0, System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(media[0x10..]));
        Assert.Equal(525_000u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(media[0x14..]));
        Assert.Equal(0x6af5b212u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(media[0x18..]));
        Assert.Equal(0L, System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(media[0x20..]));
        Assert.Equal(QctekLivePackets.SilentAudioPayload.ToArray(), frame[(8 + 0x38)..]);
    }

    [Fact]
    public async Task 不送keepalive不會有推流直接送keepalive才開啟通道()
    {
        // 舊契約（已推翻的 §5c）是「真機先推流、QCC 才發 keepalive」；逐包重析
        // 黃金抓包（docs/QCC-LIVE-DIAGNOSIS.md §8）的結論相反：真機在第一個
        // keepalive 之前一個位元組都不送，提早送的實測後果是 QCC 3.5ms 內 RST。
        // 這條連線走「raw keepalive 直接交棒」路徑（交棒時 keepalive 是初始
        // 殘餘、socket 不會再有新資料——解析必須不依賴 DataAvailable）。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();

        // 不 Login、不送 keepalive——1 秒內必須一個位元組都收不到。
        client.ReceiveTimeout = 1000;
        var streamedAnyway = false;
        try
        {
            var n = stream.Read(new byte[1], 0, 1);
            streamedAnyway = n > 0;
        }
        catch (IOException ex) when (ex.InnerException is SocketException)
        {
            // 逾時＝沒有位元組＝正確。
        }

        Assert.False(streamedAnyway, "不送 keepalive 之前不該有推流");

        // 直接送訂閱（raw QCTEK_RM keepalive）：通道才開始輸出。
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var gotVideo = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!gotVideo && DateTime.UtcNow < deadline)
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            gotVideo = packet.Status == 0 && packet.Type == 1 && packet.Channel == 0;
        }

        Assert.True(gotVideo, "keepalive 之後應該開始輸出頻道 0 的影像幀");
    }

    [Fact]
    public async Task 未收到keepalive的寬限內不會被逾時斷線()
    {
        // 啟動寬限（三倍逾時≈30 秒）內，即使一個 keepalive 都沒有，連線也不能
        // 被砍——但也不能寫任何位元組（真機在第一個 keepalive 前全程靜默）。
        // 這裡觀察 3 秒：無位元組、連線活著；訂閱一到立刻開始回應（狀態幀）。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => null }; // 沒有來源：只送狀態幀
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        client.ReceiveTimeout = 3000;
        var streamedAnyway = false;
        try
        {
            var n = stream.Read(new byte[1], 0, 1);
            streamedAnyway = n > 0;
        }
        catch (IOException ex) when (ex.InnerException is SocketException)
        {
            // 逾時＝沒有位元組＝正確。
        }

        Assert.False(streamedAnyway, "寬限內不該有任何位元組");

        // 寬限內連線仍活著：訂閱一到，狀態幀立刻開始（來源缺席＝0x8002）。
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var packet = await ReadFramAsync(stream, timeout.Token);
        Assert.Equal(0x8002, packet.Status);
    }

    // ── 通道結束時的結論行（探測 vs 真 live）───────────────────────────────

    [Fact]
    public async Task 授權後直接關線會判定為探測並指點把頻道放上牆()
    {
        // 2026-11-14 現場：%TEMP%\helivms-qctek.log 一整天只有五次 GET_LIVE_START，
        // 每次都在 20ms 內結束、且從未送出 keepalive——那就是 QCC 的探測連線（cfg=1）。
        // 反編譯定案（docs/QCC-LIVE-DIAGNOSIS.md §9.10）：探測後關線是 QCC 的設計
        // （AfterAuthorization 對 cfg≠0 一律 close），而串流鏈（cfg=0）有頻道位圖閘門
        // IsMemoryEmpty(+0x461ec, 0x80)——頻道沒被拖上 QCC 的監看牆，QCC 根本不會
        // 對這台發動串流。結論行必須把「先上牆、後重啟」的順序說對，否則操作員
        // 會一直重啟 QCC 而永遠不做那個真正缺的動作。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);

            // 不送 keepalive：QCC 的探測連線正是「拿到 OK 就關線」這個形狀。
        }

        await WaitForLogAsync(logs, "判定為探測連線", timeout.Token);

        var summary = Assert.Single(logs, line => line.Contains("即時影像通道結束", StringComparison.Ordinal));
        Assert.Contains("未訂閱", summary);
        Assert.Contains("影像 0 幀", summary);
        var verdict = Assert.Single(logs, line => line.Contains("判定為探測連線", StringComparison.Ordinal));
        // 順序是重點：上牆是第一步，重啟 QCC 只是「已上牆仍反覆探測」時的後備。
        Assert.Contains("監看牆", verdict);
        Assert.Contains("重新啟動 QCC", verdict);
        Assert.True(
            verdict.IndexOf("監看牆", StringComparison.Ordinal) < verdict.IndexOf("重新啟動 QCC", StringComparison.Ordinal),
            "結論行應先說上牆、再說重啟");
    }

    [Fact]
    public async Task 已訂閱但零影格時會指出是來源這一側的問題()
    {
        // 反面：真的收到訂閱（keepalive）卻一幀都沒送出，代表問題在我們這一側
        // （頻道位圖／ffmpeg／攝影機憑證），不能把責任推給 QCC 的槽。
        // 空位圖＝已訂閱但沒有任何頻道要推流，正是這個形狀。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);
            await stream.WriteAsync(KeepAlive(0), timeout.Token); // bit 全空：已訂閱、沒有頻道
        }

        await WaitForLogAsync(logs, "已訂閱但沒有送出任何影像幀", timeout.Token);

        var summary = Assert.Single(logs, line => line.Contains("即時影像通道結束", StringComparison.Ordinal));
        Assert.Contains("已訂閱", summary);
        Assert.Contains("影像 0 幀", summary);
        Assert.DoesNotContain(logs, line => line.Contains("判定為探測連線", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 結論行會計入真的送出的影像與音訊幀()
    {
        // 幀數是「我們這一側到底有沒有在推流」的唯一數字。計數漏加時，
        // 明明推了整場的影像仍然寫「影像 0 幀」，會把一次正常的連線診斷成來源壞掉。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);
            await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

            var packet = await ReadFramAsync(stream, timeout.Token);

            // 第一個 FRAM 是 type=2 音訊幀（真機的黃金抓包也一樣），要等到影像幀。
            while (packet.Status != 0 || packet.Type != 1)
            {
                packet = await ReadFramAsync(stream, timeout.Token);
            }

            Assert.Equal(0, packet.Channel);
        }

        await WaitForLogAsync(logs, "即時影像通道結束", timeout.Token);
        var summary = Assert.Single(logs, line => line.Contains("即時影像通道結束", StringComparison.Ordinal));
        Assert.Matches(@"影像 [1-9]\d* 幀", summary);
        Assert.Contains("音訊 1 幀", summary);
    }

    [Fact]
    public async Task 結論行會計入狀態幀()
    {
        // 沒有來源時每秒一個狀態幀（0x8002＝攝影機資訊無效）。這條數字漏加時，
        // 日誌會說「狀態 0 幀」，與 CMS 實際收到的畫面互相矛盾。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext { Factory = (_, _) => null };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);
            await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

            var packet = await ReadFramAsync(stream, timeout.Token);
            Assert.Equal(0x8002, packet.Status);
        }

        await WaitForLogAsync(logs, "即時影像通道結束", timeout.Token);
        var summary = Assert.Single(logs, line => line.Contains("即時影像通道結束", StringComparison.Ordinal));
        Assert.Matches(@"狀態 [1-9]\d* 幀", summary);
        Assert.Contains("影像 0 幀", summary);
    }

    [Fact]
    public async Task 有麥克風的頻道會持續送出µlaw音訊幀()
    {
        // 真機每個 tick 送 1–2 包 type=2（約 8 包/秒、每包 1000 bytes 的 G.711 µ-law）。
        // 這裡釘住三件事：payload 是來源真的聲音（不是近靜音樣板）、長度固定 1000、
        // 而且節奏是「每 125ms 一包」而不是一次倒完——一次倒完 QCC 的播放器追不上，
        // 聲音會斷斷續續，而畫面完全正常。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        // 注意：不要用「無限重播」的假麥克風——QctekLiveSession 的 PumpAudio 會把來源抽到讀不到為止，
        // 來源永遠讀得到就會把 33ms 的 tick 執行緒卡死在抽乾迴圈裡，反而一包音訊都送不出來。
        var samples = Enumerable.Repeat((byte)0x55, 4000).ToArray(); // 4 幀
        var source = new EndlessLiveSource(AnnexBStream(), new FakeLiveAudio(samples));
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            // §133 穩定化：原本的迴圈只有「整體期限」而沒有「每次讀取的期限」，
            // 封包不來時會卡在 ReadFramAsync 直到 30 秒權杖才炸，而且失敗時看不出收到什麼。
            // 現在每次讀取都用剩餘時間的連結權杖，到期限就跳出並把收到的封包列出來。
            var frames = new List<FramPacket>();
            var arrivals = new List<DateTime>();
            var others = new List<string>();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (frames.Count < 4)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                readCts.CancelAfter(remaining);
                FramPacket packet;
                try
                {
                    packet = await ReadFramAsync(stream, readCts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (packet.Status == 0 && packet.Type == 2 && packet.Payload.Length == 1000 && packet.Payload[0] == 0x55)
                {
                    frames.Add(packet);
                    arrivals.Add(DateTime.UtcNow);
                }
                else
                {
                    others.Add(
                        $"status={packet.Status} type={packet.Type} len={packet.Payload.Length} " +
                        $"first=0x{(packet.Payload.Length > 0 ? packet.Payload[0] : (byte)0):X2}");
                }
            }

            Assert.True(
                frames.Count == 4,
                $"15 秒內只收到 {frames.Count}/4 個 µ-law 音訊幀；其他封包：{string.Join("／", others)}");

            foreach (var frame in frames)
            {
                Assert.Equal(0, frame.Channel);
                Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(frame.Media.AsSpan(0x00)));
                Assert.Equal(200, BinaryPrimitives.ReadInt32LittleEndian(frame.Media.AsSpan(0x04)));
                Assert.Equal(1000, BinaryPrimitives.ReadInt32LittleEndian(frame.Media.AsSpan(0x08)));
                Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(frame.Media.AsSpan(0x0c)));
                Assert.Equal(0, BinaryPrimitives.ReadInt32LittleEndian(frame.Media.AsSpan(0x10)));
                Assert.All(frame.Payload, b => Assert.Equal(0x55, b));
            }

            // 三包之間至少 3 × 125ms；一次倒完時這個間隔是 0。
            var spacing = arrivals[^1] - arrivals[0];
            Assert.True(
                spacing >= TimeSpan.FromMilliseconds(250),
                $"四包音訊在 {spacing.TotalMilliseconds:F0}ms 內全部送完：QCC 的播放器追不上，聲音會斷斷續續。");
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>永遠讀得到資料的假麥克風（違反「沒資料回 0」的契約，用來驗 tick 不被卡死）。</summary>
    private sealed class EndlessAudio : IQctekLiveAudio
    {
        public int Read(Span<byte> destination)
        {
            destination.Fill(0x55);
            return destination.Length;
        }
    }

    [Fact]
    public async Task 音訊來源永遠讀得到資料時也不會卡住tick()
    {
        // §135：PumpAudio 原本「讀到回 0 才停」的抽乾迴圈，遇到一直有資料的來源（實作寫壞、
        // 或音訊洪流）會把 33ms 的 tick 執行緒卡死——keepalive、影像與逾時判定全部停擺，
        // 畫面上卻只看到「沒有聲音、也沒有畫面」。現在每次 tick 最多抽 MaxReadsPerTick 次。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var source = new EndlessLiveSource(AnnexBStream(), new EndlessAudio());
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            var gotAudio = false;
            var seen = new List<string>();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (!gotAudio)
            {
                var remaining = deadline - DateTime.UtcNow;
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }

                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
                readCts.CancelAfter(remaining);
                FramPacket packet;
                try
                {
                    packet = await ReadFramAsync(stream, readCts.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (packet.Status == 0 && packet.Type == 2 && packet.Payload.Length == 1000 && packet.Payload[0] == 0x55)
                {
                    gotAudio = true;
                }
                else
                {
                    seen.Add($"status={packet.Status} type={packet.Type} len={packet.Payload.Length}");
                }
            }

            Assert.True(gotAudio, "tick 被音訊抽乾迴圈卡死：15 秒內一個 µ-law 音訊幀都沒送出；其他封包：" + string.Join("／", seen));
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 沒有麥克風的頻道只在開流時送一包音訊()
    {
        // 加入音訊後的預設行為必須與之前完全相同：沒有音軌的來源不能反覆送出假的
        // 音訊幀（客戶端當成真的聲音播放，聽到的卻是一片安靜），但開流那一包要留著
        // ——真機的第一個封包就是 type=2，少了它客戶端認為這台裝置沒有音軌。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            var audioFrames = 0;
            using var window = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            window.CancelAfter(TimeSpan.FromMilliseconds(1500));
            try
            {
                while (true)
                {
                    var packet = await ReadFramAsync(stream, window.Token);
                    if (packet.Status == 0 && packet.Type == 2)
                    {
                        audioFrames++;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 觀察窗結束（資料流還在，只是這一秒沒有更多音訊幀）。
            }

            Assert.Equal(1, audioFrames);
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 音訊積壓丟棄只記第一次()
    {
        // 音訊沒有「補送」這回事，積壓超過半秒就丟最舊的整幀——但一次網路抖動會丟
        // 好幾幀，每幀一行日誌等於把真正的失敗洗掉（與影像積壓同一條規則）。
        // 這一行是現場「聲音斷斷續續、畫面完全正常」唯一能歸因的痕跡，所以既要有、
        // 也只能有一行。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();

        // 一個 tick 就讀進 8000 bytes＝8 幀，遠超過組帧器的 4 幀上限。
        var source = new EndlessLiveSource(AnnexBStream(), new FakeLiveAudio(new byte[8000], chunk: 8000));
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "音訊積壓超過", timeout.Token);

        // 再等一段時間讓後續的丟棄也發生：仍然只能有一行。
        await Task.Delay(500, timeout.Token);

        var lines = logs.Where(line => line.Contains("音訊積壓超過", StringComparison.Ordinal)).ToList();
        Assert.Single(lines);
        Assert.Contains("丟棄最舊的整幀", lines[0]);
    }

    // ── 來源建立在 tick 執行緒之外（2026-12-03：11 路新位圖逐一建立卡住 33ms 迴圈 30 秒）──

    [Fact]
    public async Task 子碼流位圖的頻道也會輸出FRAM()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(1, 0);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            var frames = 0;
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (frames < 2 && DateTime.UtcNow < deadline)
            {
                var packet = await ReadFramAsync(stream, timeout.Token);
                if (packet.Status == 0 && packet.Type == 1)
                {
                    frames++;
                }
            }

            Assert.Equal(2, frames);
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 某一路來源建立很慢時其他頻道照常輸出不會被卡住()
    {
        // 舊行為：StartChannel 在 tick 執行緒上「先建立來源再下一路」，一路的
        // ffprobe＋spawn 卡 1–3 秒，11 路新位圖就是 30 秒以上沒有任何 FRAM——
        // QCC 端的症狀「連線要很久」。這裡讓 ch0 的來源建立睡 4 秒，ch1 必須照常出幀。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var context = new LiveContext
        {
            Channels = 2,
            Factory = (channel, _) =>
            {
                if (channel == 0)
                {
                    Thread.Sleep(4000);
                }

                return new FakeLiveSource(AnnexBStream());
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = KeepAlive(0, 0, 1);
        var pacer = Task.Run(async () =>
        {
            try
            {
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(keepAlives, keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            var clock = Stopwatch.StartNew();
            var firstFrameByChannel = new Dictionary<int, long>();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(9);
            while (DateTime.UtcNow < deadline
                   && (!firstFrameByChannel.ContainsKey(0) || !firstFrameByChannel.ContainsKey(1)))
            {
                var packet = await ReadFramAsync(stream, timeout.Token);
                if (packet.Status == 0 && packet.Type == 1 && !firstFrameByChannel.ContainsKey(packet.Channel))
                {
                    firstFrameByChannel[packet.Channel] = clock.ElapsedMilliseconds;
                }
            }

            // ch1 的來源建立沒有被 ch0 的 4 秒卡住：它的第一幀遠早於 ch0 的建立完成。
            Assert.True(firstFrameByChannel.ContainsKey(1), "ch1 沒有輸出任何影像幀");
            Assert.True(
                firstFrameByChannel[1] < 2000,
                $"ch1 的第一幀在 {firstFrameByChannel[1]}ms 才到——來源建立被卡住了");

            // ch0 的來源建立（4 秒）完成後也要能正常出幀，證明開啟執行緒有落地。
            Assert.True(firstFrameByChannel.ContainsKey(0), "ch0 的來源建立完成後沒有輸出影像幀");
            Assert.True(firstFrameByChannel[0] >= 3500, "ch0 竟然比慢工廠更快出幀（工廠沒被走到）");
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    /// <summary>影像讀不完、又可追蹤釋放的來源：EOF 收尾救不了它，唯一會 Dispose 它的
    /// 就是被測的路徑（stale 落地收掉／StopChannel）。內容刻意放多個 AU（每個 slice 都
    /// 帶 first_mb_in_slice=0 的邊界位元）——組裝器要看到「下一個 AU 的開始」才交出
    /// 上一個 AU，單一 AU 的尾巴會一直留在 carry 裡，跟真機的連續流不一樣。</summary>
    private sealed class TrackedEndlessSource() : IQctekLiveSource
    {
        private static byte[] Payload()
        {
            var payload = new List<byte>(AnnexBStream());
            for (var i = 0; i < 8; i++)
            {
                payload.AddRange(SliceSc());
            }

            return [.. payload];
        }

        private readonly NeverEndingStream _stream = new(Payload());

        public int Disposed { get; private set; }

        public Stream Output => _stream;

        public IQctekLiveAudio? Audio => null;

        public ValueTask DisposeAsync()
        {
            Disposed++;
            _stream.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task 開流期間切換碼流不會把舊碼流來源掛上()
    {
        // 舊行為：建立與碼流都在 tick 執行緒上先後發生，不會交錯。建立移到開啟執行緒後，
        // 「sub=0 的來源還在建立」與「keepalive 把碼流切到 sub=1」會競速——落地時若碼流
        // 已變，這個來源必須直接收掉，不能掛上 Source（否則 CMS 看著舊碼流的畫面，
        // 切換流程卻以為已經在播新碼流）。來源刻意用「讀不完」的流：EOF 收尾救不了它，
        // 唯一會收掉它的就是 stale 落地的判斷。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var staleSource = new TrackedEndlessSource();
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (channel, subStream) =>
            {
                if (subStream == 0)
                {
                    Thread.Sleep(1200); // 讓 sub=1 的位圖在這個來源還在建立時就到達
                    return staleSource;
                }

                return new TrackedEndlessSource();
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        using var keepAliveCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var pacer = Task.Run(async () =>
        {
            try
            {
                await stream.WriteAsync(KeepAlive(0, 0), keepAliveCts.Token);
                await Task.Delay(250, keepAliveCts.Token);
                // 開流還在建立時把碼流切到子碼流，之後保持子碼流位圖。
                while (!keepAliveCts.IsCancellationRequested)
                {
                    await stream.WriteAsync(KeepAlive(1, 0), keepAliveCts.Token);
                    await Task.Delay(250, keepAliveCts.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            // 最終一定要有畫面（重試後以子碼流開成功）。
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(14);
            var gotFrame = false;
            while (DateTime.UtcNow < deadline && !gotFrame)
            {
                var packet = await ReadFramAsync(stream, timeout.Token);
                gotFrame = packet.Status == 0 && packet.Type == 1;
            }

            Assert.True(
                gotFrame,
                "切換碼流後一直沒有輸出影像幀。日誌：" + string.Join("／", logs));

            // 等 stale 的 sub=0 來源落地並被收掉（它自己讀不完，只有 stale 判斷會收它）。
            deadline = DateTime.UtcNow + TimeSpan.FromSeconds(6);
            while (DateTime.UtcNow < deadline && staleSource.Disposed == 0)
            {
                await Task.Delay(100, timeout.Token);
            }

            Assert.True(
                staleSource.Disposed > 0,
                "sub=0 的來源建立完成後沒有被收掉——舊碼流的來源被掛上了");
        }
        finally
        {
            keepAliveCts.Cancel();
            try
            {
                await pacer;
            }
            catch (Exception)
            {
            }
        }
    }

    // ── 通道邊界（§318）────────────────────────────────────────────────────

    [Fact]
    public void 即時影像通道收到非NetworkStream時回ArgumentException()
    {
        using var memory = new MemoryStream();
        var connection = new NemoConnection(memory, [], "test", null);
        var context = new LiveContext();

        var ex = Assert.Throws<ArgumentException>(() => QctekLiveSession.RunSync(connection, context));
        Assert.Contains("NetworkStream", ex.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => QctekLiveSession.RunSync(null!, context));
        Assert.Throws<ArgumentNullException>(() => QctekLiveSession.RunSync(connection, null!));
    }

    [Fact]
    public async Task 收到非keepalive資料時重新同步而不是斷線()
    {
        // 真機把 ALARM_HELLO（警報心跳）發到與預覽共用的連線上：非 keepalive 位元組
        // 要重新同步後繼續推流，斷線會讓 QCC 陷入「交棒→斷線→重連」。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        // 雜訊要 >= 一個 keepalive 長度（0x90）才會進入解析：真機的 ALARM_HELLO 也是
        // 整段 NEMO 框送進來，不會只有幾個位元組。
        var garbage = System.Text.Encoding.ASCII.GetBytes("ALARM_HELLO\0" + new string('X', 200));
        await stream.WriteAsync(garbage, timeout.Token);
        await WaitForLogAsync(logs, "非 keepalive 資料", timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var gotVideo = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!gotVideo && DateTime.UtcNow < deadline)
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            gotVideo = packet.Status == 0 && packet.Type == 1 && packet.Channel == 0;
        }

        Assert.True(gotVideo, "重新同步後仍應正常輸出影像幀");
    }

    [Fact]
    public async Task 對端關閉連線時通道記錄收尾()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var context = new LiveContext { Factory = (_, _) => new FakeLiveSource(AnnexBStream()) };
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);
            await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
            await WaitForLogAsync(logs, "keepalive 位圖有變", timeout.Token);
        }

        await WaitForLogAsync(logs, "對端關閉連線", timeout.Token);
    }

    // ── 佇列與緩衝邊界（§319）──────────────────────────────────────────────

    [Fact]
    public void 佇列滿時舊影格被丟棄且關鍵影格計數正確()
    {
        // 非關鍵影格進來而佇列已滿：丟最舊；最舊是關鍵影格時 DroppedKeyframes 也要計。
        var oldest = new LiveFrameQueue(2);
        oldest.Push(KeyUnit(IdrSc()));
        oldest.Push(SliceUnit());
        Assert.Equal(1, oldest.Push(SliceUnit()));
        Assert.Equal(1, oldest.Dropped);
        Assert.Equal(1, oldest.DroppedKeyframes);
        Assert.Equal(2, oldest.Count);

        // 關鍵影格進來而佇列已滿：整段舊積壓作廢，其中的關鍵影格一併計入。
        var evictAll = new LiveFrameQueue(2);
        evictAll.Push(KeyUnit(IdrSc()));
        evictAll.Push(SliceUnit());
        Assert.Equal(2, evictAll.Push(KeyUnit(IdrSc())));
        Assert.Equal(2, evictAll.Dropped);
        Assert.Equal(1, evictAll.DroppedKeyframes);
        Assert.Equal(1, evictAll.Count);
    }

    [Fact]
    public void TakeBroken會取出並清空解析失敗的緩衝()
    {
        var pending = new PendingKeepAlives([]);
        pending.Append("QCTEK_RM"u8.ToArray());
        Assert.False(pending.HasComplete);

        var broken = pending.TakeBroken();
        Assert.Equal("QCTEK_RM"u8.ToArray(), broken);
        Assert.Equal(0, pending.Peek.Length);
    }

    // ── 碼流切換預備來源與音訊例外（§320）────────────────────────────────

    /// <summary>每格都是關鍵影格的 Annex-B 流（§321：預備佇列搬移與溢位測試用）。</summary>
    private static byte[] AnnexBFrames(int frames)
    {
        var payload = new List<byte>(AnnexBStream());
        for (var i = 1; i < frames; i++)
        {
            payload.AddRange(IdrSc());
            payload.AddRange(SliceSc());
        }

        return [.. payload];
    }

    private sealed class EndlessPayloadSource(byte[] videoPayload, IQctekLiveAudio? audio = null, string? diagnosticDetail = null, bool throwOnDispose = false) : IQctekLiveSource
    {
        private readonly NeverEndingStream _stream = new(videoPayload);

        public int Disposed { get; private set; }

        public Stream Output => _stream;

        public IQctekLiveAudio? Audio => audio;

        public string? DiagnosticDetail => diagnosticDetail;

        public ValueTask DisposeAsync()
        {
            Disposed++;
            _stream.Dispose();
            if (throwOnDispose)
            {
                throw new InvalidOperationException("dispose boom");
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowingAudio : IQctekLiveAudio
    {
        public int Read(Span<byte> destination) => throw new IOException("audio pipe broken");
    }

    [Fact]
    public async Task 開流中切換碼流會先預備新來源_首幀到達後升級並停掉舊碼流()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var oldSource = new TrackedEndlessSource();
        // 預備來源要用讀不完的流：有限流會在 tick 升級前就 EOF，PendingSource 被清掉就升級不了。
        var pendingSource = new EndlessPayloadSource(AnnexBStream());
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0 ? oldSource : pendingSource,
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        // 主碼流開流並拿到第一格。
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var gotMain = false;
        using (var firstRead = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
        {
            firstRead.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                while (!gotMain)
                {
                    var packet = await ReadFramAsync(stream, firstRead.Token);
                    gotMain = packet.Status == 0 && packet.Type == 1 && packet.Channel == 0;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        Assert.True(gotMain, "主碼流沒有輸出影像幀。日誌：" + string.Join("／", logs));

        // 切到子碼流：舊碼流先續播，預備來源第一格到達才升級並停掉舊來源。
        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備切到 子碼流", timeout.Token);
        await WaitForLogAsync(logs, "預備 子碼流來源已啟動", timeout.Token);
        await WaitForLogAsync(logs, "切到 子碼流首幀已到，舊碼流停止", timeout.Token);

        var disposeDeadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < disposeDeadline && oldSource.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(oldSource.Disposed > 0, "升級後舊碼流來源沒有被收掉。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 預備來源只有音訊時會送預備音訊並在狀態幀帶上pending診斷()
    {
        // 預備來源沒有可送出的影像幀（只有參數集）、但有音訊與診斷字：tick 要走
        // PumpPendingAudio 送 type=2 音訊，狀態幀的 detail 也要標出 pending 的原因。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        byte[] noFrames = [.. SpSc(), .. PpSc()];
        var samples = Enumerable.Repeat((byte)0x55, 4000).ToArray(); // 4 幀
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new EndlessPayloadSource(noFrames)
                : new EndlessPayloadSource(noFrames, new FakeLiveAudio(samples), "pending-test"),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備 子碼流來源已啟動", timeout.Token);

        // 開流時本來就會先送一包初始音訊幀；預備來源的音訊要能持續送成第二包以後才算數。
        var audioFrames = 0;
        var sawPendingDetail = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
        while (DateTime.UtcNow < deadline && !(audioFrames >= 2 && sawPendingDetail))
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            if (packet.Status == 0 && packet.Type == 2)
            {
                audioFrames++;
            }

            if (logs.Any(line => line.Contains("pending:pending-test", StringComparison.Ordinal)))
            {
                sawPendingDetail = true;
            }
        }

        Assert.True(audioFrames >= 2, $"預備來源的音訊沒有持續送成 type=2 幀（只收到 {audioFrames} 包）。日誌：" + string.Join("／", logs));
        Assert.True(sawPendingDetail, "狀態幀的診斷行沒有帶 pending 的原因。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 音訊來源讀取丟例外時中斷本輪抽取而不會卡住tick()
    {
        // 音訊 Read 依契約是非阻塞的；實作丟例外時只中斷本輪音訊抽取，tick 要繼續跑
        // （否則 keepalive 與影像全部停擺）。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var context = new LiveContext
        {
            Channels = 1,
            // 來源要讀不完：有限流會在第一次 tick 前就 EOF，state.Source 變 null，PumpAudio 直接跳過。
            Factory = (_, _) => new EndlessPayloadSource(AnnexBStream(), new ThrowingAudio()),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        var sawVideo = false;
        var sawStatusAfterVideo = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(12);
        while (DateTime.UtcNow < deadline && !(sawVideo && sawStatusAfterVideo))
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            if (packet.Status == 0 && packet.Type == 1)
            {
                sawVideo = true;
            }
            else if (sawVideo && packet.Status != 0)
            {
                // 影格送完後仍要繼續出狀態幀：tick 沒有被音訊例外卡住。
                sawStatusAfterVideo = true;
            }
        }

        Assert.True(sawVideo, "音訊例外不該讓影像停擺");
        Assert.True(sawStatusAfterVideo, "音訊例外後 tick 沒有繼續送狀態幀");
    }

    // ── 逾時、逾寬回收、預備重試與溢位（§321）─────────────────────────────

    [Fact]
    public async Task 首個keepalive寬限逾時會關閉連線()
    {
        // 交棒後一直沒有第一個 keepalive（QCC 的探測連線）：寬限到了要關線並留下原因。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext();
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(StartupGraceTicks: 3),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        await WaitForLogAsync(logs, "沒有第一個 keepalive", timeout.Token);
    }

    [Fact]
    public async Task 已同步後keepalive逾時會關閉連線()
    {
        // 已收過 keepalive（已同步）之後對端不再送：逾時要關線並註明「已同步」。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext { Factory = (_, _) => new EndlessPayloadSource(AnnexBStream()) };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(KeepAliveTimeoutTicks: 3),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "沒有 keepalive（", timeout.Token);
        await WaitForLogAsync(logs, "已同步", timeout.Token);
    }

    [Fact]
    public async Task 頻道離開位圖逾寬限後tick會收掉來源()
    {
        // AutoScan 把位圖清空後短暫保留來源；寬限到了由 tick 收掉（StopChannel），不是永遠掛著。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var source = new EndlessPayloadSource(AnnexBStream());
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(BitmapRemovalGrace: TimeSpan.FromMilliseconds(100)),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(0), timeout.Token); // 空位圖：頻道離開位圖
        await WaitForLogAsync(logs, "離開位圖逾寬限", timeout.Token);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && source.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(source.Disposed > 0, "逾寬限後來源沒有被收掉。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 位圖解析時離開逾寬限會直接收掉來源()
    {
        // 兩包空位圖連在一起到達：第一包標記離開，第二包解析時寬限（0）已過 → ApplyBitmap 直接收掉來源。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var source = new EndlessPayloadSource(AnnexBStream());
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(BitmapRemovalGrace: TimeSpan.Zero),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        // 兩包空位圖同一次寫入：同一輪解析內第一包標記離開、第二包就逾寬限（0）。
        byte[] twoEmpty = [.. KeepAlive(0), .. KeepAlive(0)];
        await stream.WriteAsync(twoEmpty, timeout.Token);
        await WaitForLogAsync(logs, "頻道離開位圖", timeout.Token);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && source.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(source.Disposed > 0, "解析位圖時沒有收掉逾寬限的來源。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 來源建立失敗會寫日誌且重試時不重複開執行緒()
    {
        // 第一次建立丟例外：只記一行日誌，tick 依重試間隔再排；重試時上一條開啟執行緒還在跑，
        // TryBeginOpen 要擋掉第二條（否則同時兩條 ffmpeg）。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var calls = 0;
        var context = new LiveContext
        {
            Factory = (_, _) =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    throw new InvalidOperationException("probe boom");
                }

                Thread.Sleep(200);
                return new EndlessPayloadSource(AnnexBStream());
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(SourceRetryInterval: TimeSpan.FromMilliseconds(20)),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        // 重試是位圖更新時排的：要持續送 keepalive（真機也是每 ~33ms 一包）才會再 ApplyBitmap。
        using var pacer = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = Task.Run(async () =>
        {
            try
            {
                while (!pacer.IsCancellationRequested)
                {
                    await stream.WriteAsync(KeepAlive(0, 0), pacer.Token);
                    await Task.Delay(20, pacer.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            await WaitForLogAsync(logs, "來源建立失敗", timeout.Token);
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(6);
            while (DateTime.UtcNow < deadline && !logs.Any(l => l.Contains("開始輸出", StringComparison.Ordinal)))
            {
                await Task.Delay(50, timeout.Token);
            }

            Assert.True(
                logs.Any(l => l.Contains("開始輸出", StringComparison.Ordinal)),
                $"重試後沒有開始輸出（calls={calls}）：" + string.Join("／", logs));
            Assert.True(calls >= 2, $"來源沒有重試（calls={calls}）");
        }
        finally
        {
            pacer.Cancel();
            try
            {
                await keepAlives;
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public async Task 開啟期間頻道被收掉時來源直接釋放()
    {
        // 開流很慢、期間位圖把頻道收掉（逾寬限）：來源落地時頻道已 Closed，要直接 Dispose，不能掛上。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var source = new EndlessPayloadSource(AnnexBStream());
        var context = new LiveContext
        {
            Factory = (_, _) =>
            {
                Thread.Sleep(250);
                return source;
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(BitmapRemovalGrace: TimeSpan.FromMilliseconds(50)),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await Task.Delay(100, timeout.Token);
        await stream.WriteAsync(KeepAlive(0), timeout.Token); // 空位圖：頻道逾寬限被收掉

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline && source.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(source.Disposed > 0, "開啟期間被收掉的頻道，其來源沒有被釋放。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 切換碼流中途再切回會停止預備來源()
    {
        // 子碼流預備來源還沒出首幀就又切回主碼流：舊的預備來源要 StopPending 收掉（不能留在背景）。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        byte[] noFrames = [.. SpSc(), .. PpSc()];
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new EndlessPayloadSource(AnnexBStream())
                : new EndlessPayloadSource(noFrames, diagnosticDetail: "pending-sub"),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備 子碼流來源已啟動", timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備來源停止（重新切換碼流", timeout.Token);
    }

    [Fact]
    public async Task 預備來源首幀升級時會搬移剩餘佇列影格()
    {
        // 預備來源一次送出多格：tick 取走一格觸發升級，PromotePending 要把剩下的影格搬進主佇列，
        // 不能只留第一格、其餘丟掉。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new EndlessPayloadSource(AnnexBStream())
                : new EndlessPayloadSource(AnnexBFrames(4)),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);

        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);
        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "切到 子碼流首幀已到，舊碼流停止", timeout.Token);

        // 升級後仍要收得到後續影格（來自被搬過來的剩餘佇列）。
        var videos = 0;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline && videos < 2)
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            if (packet.Status == 0 && packet.Type == 1)
            {
                videos++;
            }
        }

        Assert.True(videos >= 2, $"升級後沒有收到後續影格（收到 {videos} 格）。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 累積超過佇列上限會記錄溢位與關鍵影格丟棄()
    {
        // 來源一次倒出遠超佇列上限（64）的關鍵影格：要各記一次溢位與關鍵影格丟棄日誌。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Factory = (_, _) => new FakeLiveSource(AnnexBFrames(80)),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "積壓超過", timeout.Token);
        await WaitForLogAsync(logs, "關鍵影格被積壓丟棄", timeout.Token);
    }

    [Fact]
    public async Task 預備來源建立失敗後在下一次位圖更新重試()
    {
        // 子碼流第一次預備失敗（Factory 回 null）：下一個位圖更新（重試間隔過後）要再排一次，
        // 第二次成功後照常升級。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var subCalls = 0;
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) =>
            {
                if (subStream == 0)
                {
                    return new EndlessPayloadSource([.. SpSc(), .. PpSc()]);
                }

                return Interlocked.Increment(ref subCalls) == 1
                    ? null
                    : new EndlessPayloadSource(AnnexBStream());
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(SourceRetryInterval: TimeSpan.FromMilliseconds(50)),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        using var pacer = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var keepAlives = Task.Run(async () =>
        {
            try
            {
                while (!pacer.IsCancellationRequested)
                {
                    await stream.WriteAsync(KeepAlive(1, 0), pacer.Token);
                    await Task.Delay(20, pacer.Token);
                }
            }
            catch (Exception)
            {
            }
        });

        try
        {
            await WaitForLogAsync(logs, "預備 子碼流來源已啟動", timeout.Token);
            Assert.True(subCalls >= 2, $"預備來源沒有重試（subCalls={subCalls}）");
        }
        finally
        {
            pacer.Cancel();
            try
            {
                await keepAlives;
            }
            catch (Exception)
            {
            }
        }
    }

    // ── 來源例外、預備失敗與停止細節（§322）─────────────────────────────

    /// <summary>讀取時丟出指定例外的影像來源（§322：ReadSourceSync 的兩個 catch）。</summary>
    private sealed class ThrowingOutputSource(Exception error, string? diagnosticDetail = null) : IQctekLiveSource
    {
        public int Disposed { get; private set; }

        public Stream Output { get; } = new ThrowingReadStream(error);

        public IQctekLiveAudio? Audio => null;

        public string? DiagnosticDetail => diagnosticDetail;

        public ValueTask DisposeAsync()
        {
            Disposed++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ThrowingReadStream(Exception error) : Stream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw error;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>先吐前段、等閘門再吐後段；<paramref name="endAfter"/>＝後段吐完回 0（EOF），否則阻塞（§322）。</summary>
    private sealed class GatedPayloadStream(byte[] before, ManualResetEventSlim gate, byte[] after, bool endAfter) : Stream
    {
        private readonly MemoryStream _first = new(before);
        private readonly MemoryStream _second = new(after);
        private readonly ManualResetEventSlim _blocked = new(false);

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = _first.Read(buffer, offset, count);
            if (read > 0)
            {
                return read;
            }

            gate.Wait(TimeSpan.FromSeconds(30));
            read = _second.Read(buffer, offset, count);
            if (read > 0)
            {
                return read;
            }

            if (endAfter)
            {
                return 0;
            }

            _blocked.Wait(TimeSpan.FromSeconds(30));
            return 0;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _blocked.Set();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class GatedLiveSource(Stream output, string? diagnosticDetail = null) : IQctekLiveSource
    {
        public int Disposed { get; private set; }

        public Stream Output => output;

        public IQctekLiveAudio? Audio => null;

        public string? DiagnosticDetail => diagnosticDetail;

        public ValueTask DisposeAsync()
        {
            Disposed++;
            output.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task 預備來源建立丟例外會寫日誌()
    {
        // 子碼流建立直接丟例外：只記一行「預備來源建立失敗」，舊碼流照常輸出。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new EndlessPayloadSource(AnnexBStream())
                : throw new InvalidOperationException("sub boom"),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備來源建立失敗：InvalidOperationException sub boom", timeout.Token);
    }

    [Fact]
    public async Task 切回主碼流時舊的預備開啟落地會被丟掉()
    {
        // 子碼流建立卡住時又切回主碼流：預備開啟單飛擋住第二次排程（TryBeginPendingOpen 回 false），
        // 舊的開啟落地時 PendingStream 已不是 1，來源要直接丟掉、不能掛上。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var gate = new ManualResetEventSlim(false);
        var subSource = new EndlessPayloadSource(AnnexBStream());
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) =>
            {
                if (subStream == 0)
                {
                    return new EndlessPayloadSource(AnnexBStream());
                }

                gate.Wait(TimeSpan.FromSeconds(10));
                return subSource;
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備切到 子碼流", timeout.Token);

        // 切回主碼流：PendingStream 變 0，StartPendingChannel 被單飛擋下（回 false）。
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "切換 子→主", timeout.Token);
        gate.Set();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline && subSource.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(subSource.Disposed > 0, "過期的預備來源沒有被丟掉。日誌：" + string.Join("／", logs));
        Assert.DoesNotContain(logs, l => l.Contains("預備 子碼流來源已啟動", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 預備碼流積壓超過上限會記溢位與關鍵影格丟棄()
    {
        // 預備來源一次倒出遠超佇列上限（64）的關鍵影格：預備佇列也要記溢位與關鍵影格丟棄。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new EndlessPayloadSource(AnnexBStream())
                : new EndlessPayloadSource(AnnexBFrames(80)),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備碼流積壓超過 64 幀", timeout.Token);
        await WaitForLogAsync(logs, "預備碼流關鍵影格被丟棄", timeout.Token);
    }

    [Fact]
    public async Task 頻道離開位圖時預備來源連同診斷一併停止()
    {
        // 預備來源還在（未升級）就離開位圖逾寬限：StopChannel 要收掉預備來源並把 DiagnosticDetail 寫進日誌。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var pendingSource = new EndlessPayloadSource([.. SpSc(), .. PpSc()], diagnosticDetail: "pending-detail");
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new EndlessPayloadSource(AnnexBStream())
                : pendingSource,
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue)
        {
            LiveTuning = new QctekLiveTuning(BitmapRemovalGrace: TimeSpan.FromMilliseconds(100)),
        };
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);
        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備 子碼流來源已啟動", timeout.Token);

        await stream.WriteAsync(KeepAlive(0), timeout.Token); // 空位圖
        await WaitForLogAsync(logs, "預備來源停止（離開位圖逾寬限", timeout.Token);
        await WaitForLogAsync(logs, "pending-detail", timeout.Token);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && pendingSource.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(pendingSource.Disposed > 0, "預備來源沒有被收掉。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 影像來源讀取丟例外時通道只記來源結束()
    {
        // 來源 Read 丟 IOException（ffmpeg 退出、管道斷）：消費執行緒吞掉並記「來源結束」，通道不跟著斷。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Factory = (_, _) => new ThrowingOutputSource(new IOException("pipe burst"), "burst-detail"),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "來源結束（主碼流", timeout.Token);
        await WaitForLogAsync(logs, "burst-detail", timeout.Token);
    }

    [Fact]
    public async Task 影像來源讀取被取消時通道只記來源結束()
    {
        // 來源 Read 丟 OperationCanceledException：由專屬 catch 吞掉，仍走 finally 記「來源結束」。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Factory = (_, _) => new ThrowingOutputSource(new OperationCanceledException("cancelled"), "cancel-detail"),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "來源結束（主碼流", timeout.Token);
        await WaitForLogAsync(logs, "cancel-detail", timeout.Token);
    }

    [Fact]
    public async Task 來源收尾丟例外不影響通道關閉()
    {
        // 來源 DisposeAsync 丟例外：DisposeQuietly 吞掉，StopChannel 照常記「來源停止」並結束通道。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var context = new LiveContext
        {
            Factory = (_, _) => new EndlessPayloadSource(AnnexBStream(), throwOnDispose: true),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);
            await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
            await WaitForLogAsync(logs, "開始輸出", timeout.Token);
        }

        await WaitForLogAsync(logs, "來源停止（連線結束", timeout.Token);
        await WaitForLogAsync(logs, "即時影像通道結束", timeout.Token);
    }

    [Fact]
    public async Task 開流期間連線收掉時落地來源直接釋放()
    {
        // 來源還在建立時連線就結束（StopAll 設 Closed）：落地時要直接 Dispose，不能掛到已收掉的頻道。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var gate = new ManualResetEventSlim(false);
        var source = new EndlessPayloadSource(AnnexBStream());
        var context = new LiveContext
        {
            Factory = (_, _) =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return source;
            },
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
            var stream = client.GetStream();
            await LoginAsync(stream, timeout.Token);
            await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
            await WaitForLogAsync(logs, "啟動 攝影機001 主碼流", timeout.Token);
        }

        await WaitForLogAsync(logs, "即時影像通道結束", timeout.Token);
        gate.Set();

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline && source.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(source.Disposed > 0, "連線收掉後落地的來源沒有被釋放。日誌：" + string.Join("／", logs));
        Assert.DoesNotContain(logs, l => l.Contains("開始輸出", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 預備來源首幀到達時舊碼流已結束也能升級()
    {
        // 舊碼流先自己結束（state.Source 變 null），之後預備來源才出首幀：升級時沒有舊來源可停，
        // 日誌只記「切到 子碼流首幀已到」、不能寫「舊碼流停止」。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var endMain = new ManualResetEventSlim(false);
        using var subFrame = new ManualResetEventSlim(false);
        byte[] noFrames = [.. SpSc(), .. PpSc()];
        var context = new LiveContext
        {
            Channels = 1,
            Factory = (_, subStream) => subStream == 0
                ? new GatedLiveSource(new GatedPayloadStream(noFrames, endMain, [], endAfter: true), "main-end")
                : new GatedLiveSource(new GatedPayloadStream(noFrames, subFrame, AnnexBStream(), endAfter: false), "sub-first"),
        };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "開始輸出", timeout.Token);

        // 子碼流預備來源先建立（前段只有 SPS/PPS，還沒有影像 AU）。
        await stream.WriteAsync(KeepAlive(1, 0), timeout.Token);
        await WaitForLogAsync(logs, "預備 子碼流來源已啟動", timeout.Token);

        // 讓舊碼流 EOF 結束（此時 _subStream 已是子碼流，日誌串流標籤跟著當前碼流），等它記「來源結束」。
        endMain.Set();
        await WaitForLogAsync(logs, "main-end", timeout.Token);

        // 再讓預備來源吐首幀：tick 升級時舊來源已是 null。
        subFrame.Set();
        await WaitForLogAsync(logs, "切到 子碼流首幀已到（", timeout.Token);
        Assert.DoesNotContain(logs, l => l.Contains("舊碼流停止", StringComparison.Ordinal));
    }

    // ── 消費執行緒收尾韌性（§324）─────────────────────────────────────────

    /// <summary>DiagnosticDetail 讀取會丟例外的來源（§324：收尾讀診斷不能讓執行緒炸掉）。</summary>
    private sealed class ThrowingDetailSource(byte[] payload) : IQctekLiveSource
    {
        private readonly MemoryStream _stream = new(payload);

        public int Disposed { get; private set; }

        public Stream Output => _stream;

        public IQctekLiveAudio? Audio => null;

        public string? DiagnosticDetail => throw new InvalidOperationException("diag boom");

        public ValueTask DisposeAsync()
        {
            Disposed++;
            _stream.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task 來源診斷讀取丟例外時收尾仍記來源結束並釋放()
    {
        // 來源結束時讀 DiagnosticDetail 丟例外：收尾要吞掉並記「來源診斷讀取失敗」，
        // 照常記「來源結束」與釋放來源，不能讓 reader 執行緒的例外中止行程。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var source = new ThrowingDetailSource(AnnexBStream());
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "來源診斷讀取失敗：InvalidOperationException diag boom", timeout.Token);
        await WaitForLogAsync(logs, "來源結束（主碼流", timeout.Token);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && source.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(source.Disposed > 0, "診斷讀取失敗後來源仍要被釋放。日誌：" + string.Join("／", logs));
    }

    [Fact]
    public async Task 收尾日誌丟例外時仍記收尾失敗並釋放來源()
    {
        // 日誌回呼在「來源結束」那一行丟例外：外層收尾守衛要接住、改記「消費執行緒收尾失敗」，
        // 來源照樣釋放，行程不能因此中止。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var source = new FakeLiveSource(AnnexBStream());
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: line =>
        {
            if (line.Contains("來源結束", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("log boom");
            }

            logs.Enqueue(line);
        });
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);

        await WaitForLogAsync(logs, "消費執行緒收尾失敗：InvalidOperationException log boom", timeout.Token);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && source.Disposed == 0)
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.True(source.Disposed > 0, "日誌失敗後來源仍要被釋放。日誌：" + string.Join("／", logs));
        Assert.DoesNotContain(logs, l => l.Contains("來源結束", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 來源收尾丟例外時通道仍可繼續送狀態幀()
    {
        // 來源自己讀完（EOF）後 DisposeAsync 丟例外：DisposeQuietly 吞掉，通道照常活著送狀態幀。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var source = new FakeLiveSource(AnnexBStream(), throwOnDispose: true);
        var context = new LiveContext { Factory = (_, _) => source };
        await using var server = new NemoServer(context, IPAddress.Loopback, log: logs.Enqueue);
        server.Start();

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, server.Port, timeout.Token);
        var stream = client.GetStream();
        await LoginAsync(stream, timeout.Token);
        await stream.WriteAsync(KeepAlive(0, 0), timeout.Token);
        await WaitForLogAsync(logs, "來源結束（主碼流", timeout.Token);

        // 開流時那包初始音訊幀（type=2）先讀掉；之後應該讀得到狀態幀（status != 0）。
        var sawStatus = false;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        while (DateTime.UtcNow < deadline && !sawStatus)
        {
            var packet = await ReadFramAsync(stream, timeout.Token);
            if (packet.Status != 0)
            {
                sawStatus = true;
            }
        }

        Assert.True(sawStatus, "來源收尾丟例外後通道沒有再送狀態幀。日誌：" + string.Join("／", logs));
        Assert.True(source.Disposed > 0, "來源沒有被釋放。日誌：" + string.Join("／", logs));
    }
}
