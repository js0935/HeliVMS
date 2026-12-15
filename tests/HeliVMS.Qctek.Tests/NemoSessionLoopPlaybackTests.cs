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
                NemoSessionLoop.RunSync(new NemoConnection(server, [], "test", s => logs.Enqueue(s)), context));

            var wire = client.GetStream();
            // OPENFILE 的第 5 個數字是本地小時；寫死 0 會在 UTC+8 開發機上查到
            // 前一天的 16Z，與段不相交而回 FAIL（CI 的 UTC runner 則恰好是 0）。
            var hour = TimeZoneInfo.ConvertTimeFromUtc(Start, TimeZoneInfo.Local).Hour;
            await SendAsync(
                wire, Encoding.ASCII.GetBytes($"OPENFILE 2026 11 10 2 {hour}\0"), timeout.Token);

            // 27 bytes 原始挑戰，無 NUL。
            var challenge = await ReadExactlyAsync(wire, QctekChallenge.TotalLength, timeout.Token);
            Assert.Equal(QctekChallenge.TotalLength, challenge.Length);

            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("QCV8001_AUTH_SENDCODE 0123456789abcdef0123456789abcdef\0"),
                timeout.Token);

            var ok = await ReadUntilNulAsync(wire, timeout.Token);
            Assert.StartsWith("OK ", ok, StringComparison.Ordinal);

            // 關鍵：OK 之後同一條連線是回放通道，但 QCC 每送一格 READFILE 才拿到一格
            // FRAM（dvrProxy_pb::ReadFile 設 pending，由 ReadFileResponseQCV8001 收到一格
            // 後清除）——不是留在命令狀態機，也不是命令一到就自己無限推播。
            var frames = new List<Frame>();
            await SendAsync(wire, "READFILE\0"u8.ToArray(), timeout.Token);
            frames.Add(await ReadFrameAsync(wire, timeout.Token));
            await SendAsync(wire, "READFILE\0"u8.ToArray(), timeout.Token);
            frames.Add(await ReadFrameAsync(wire, timeout.Token));

            Assert.Equal(2, frames.Count);
            Assert.All(frames, f => Assert.Equal(0, f.Status));
            AssertFrameInstant(frames[0], Start);
            AssertFrameInstant(frames[1], Start.AddSeconds(0.1));
            Assert.Contains((byte)0x67, frames[0].Payload); // SPS
            Assert.Contains((byte)0x65, frames[0].Payload); // IDR

            // 「已交棒回放通道」必須在日誌裡：黑屏時這是唯一能區分
            // 「開檔 OK 但沒交棒」與「交棒了但 ffmpeg 沒出影格」的證據。
            Assert.Contains(logs, s => s.Contains("回放通道", StringComparison.Ordinal));

            await SendAsync(wire, "CLOSEFILE\0"u8.ToArray(), timeout.Token);
            // 收檔不再關線（見「收檔後同一條連線會回到命令模式接下一道命令」）：
            // 這條測試只關心交棒與 pull 節奏，結尾由客戶端關閉結束連線。
            client.Close();
            await run.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 回放目錄的診斷行以攝影機名稱標示頻道()
    {
        // %TEMP%\helivms-qctek-playback.log 的 CATALOG 摘要原本寫「ch1=[8]」，
        // 而「這一天哪幾台有錄影」在 QCC 介面與監看牆上顯示的都是名稱——
        // 現場拿 ch1 去比對只能靠猜。名稱來自裝置資訊，查不到才退回 #序號。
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

            var logs = new ConcurrentQueue<string>();
            var server = accepted.GetStream();
            var run = Task.Run(() =>
                NemoSessionLoop.RunSync(new NemoConnection(server, [], "test", s => logs.Enqueue(s)), new CatalogContext()));

            var wire = client.GetStream();
            // CATALOG 不經 QCV8001_AUTH 挑戰（見 QctekCommandHandler.RequiresAuthorization）。
            await SendAsync(wire, Encoding.ASCII.GetBytes("CATALOG 2026 11 10 0\0"), timeout.Token);
            // 回應是 NEMO 框（框頭＋"OK"＋矩陣），不是裸的 "OK"。
            var reply = await ReadUntilNulAsync(wire, timeout.Token);
            Assert.Contains("OK", reply, StringComparison.Ordinal);

            // 日誌在回覆寫出之後才寫，客戶端讀到回覆不代表那行已進佇列。
            // 摘要行的特徵是 records=（"NEMO ← CATALOG …" 是請求行，不含它）。
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            while (DateTime.UtcNow < deadline &&
                   !logs.Any(l => l.Contains("records=", StringComparison.Ordinal)))
            {
                await Task.Delay(25, timeout.Token);
            }

            var catalog = logs.First(l => l.Contains("records=", StringComparison.Ordinal));
            Assert.Contains("CH2=[8]", catalog, StringComparison.Ordinal);
            Assert.DoesNotContain("ch1=", catalog, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// 段讀完之後必須接著播下一段，而不是把同一個檔案再排一次。實測（2026-11-22，
    /// 16:17:40 → 16:22:40 → 16:27:40）：段尾推進點取「檔案最後一格的時刻」，比索引的
    /// end_time（段長＝探測的檔案長度）早幾十毫秒，<c>FindSegmentCovering</c> 的半開
    /// 區間 [start, end) 於是又命中同一段——同一個檔案每 5 分鐘重播一次，QCC 的進度條
    /// 永遠走不出第一段，看起來像「回放卡住」。QCC 端的症狀：進度條回到開頭、畫面重播。
    /// </summary>
    [Fact]
    public async Task 段讀完會接著播下一段而不是重播同一個檔案()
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

            // 兩段錄影：A 60 秒、B 一小時後 60 秒。檔案自己的最後一格在 0.1 秒——
            // 比索引 end 早，這正是重播 bug 的縫隙。
            var nextHour = Start.AddHours(1);
            var context = new MultiSegmentContext(
            [
                new(2, Start, @"C:\rec\a.mp4", SizeBytes: 100, DurationSeconds: 60, FrameTimes: [0.0, 0.1]),
                new(2, nextHour, @"C:\rec\b.mp4", SizeBytes: 100, DurationSeconds: 60, FrameTimes: [0.0, 0.1]),
            ]);
            var logs = new ConcurrentQueue<string>();
            var server = accepted.GetStream();

            var run = Task.Run(() =>
                NemoSessionLoop.RunSync(new NemoConnection(server, [], "test", s => logs.Enqueue(s)), context));

            var wire = client.GetStream();
            var hour = TimeZoneInfo.ConvertTimeFromUtc(Start, TimeZoneInfo.Local).Hour;
            await SendAsync(
                wire, Encoding.ASCII.GetBytes($"OPENFILE 2026 11 10 2 {hour}\0"), timeout.Token);
            await ReadExactlyAsync(wire, QctekChallenge.TotalLength, timeout.Token);
            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("QCV8001_AUTH_SENDCODE 0123456789abcdef0123456789abcdef\0"),
                timeout.Token);
            await ReadUntilNulAsync(wire, timeout.Token);

            // A 兩格＋B 兩格：pull 協定，每一格前都要由 QCC 送一筆 READFILE。
            var frames = new List<Frame>();
            for (var i = 0; i < 4; i++)
            {
                await SendAsync(wire, "READFILE\0"u8.ToArray(), timeout.Token);
                frames.Add(await ReadFrameAsync(wire, timeout.Token));
            }

            // 最後一段播完後再也找不到段。REA QC_Server.dll FUN_18000bd90 (568c0ce2) /
            // QC_IPCAM_Aver.dll ReadFileResponseQCV8001 (13aaaaf5): 無資料回 NO DATA，
            // 客戶端清 pending 後可再送 CLOSEFILE/SEEKFILE；不能靜默卡住。
            await SendAsync(wire, "READFILE\0"u8.ToArray(), timeout.Token);
            var noData = await ReadExactlyAsync(wire, 8, timeout.Token);
            Assert.Equal("NO DATA\0"u8.ToArray(), noData);

            AssertFrameInstant(frames[2], nextHour);

            // 開檔序列必須是 a → b：修不好會再開一次 a.mp4（重播）。
            Assert.Equal([@"C:\rec\a.mp4", @"C:\rec\b.mp4"], context.Opened.ToArray());

            await SendAsync(wire, "CLOSEFILE\0"u8.ToArray(), timeout.Token);
            // 收檔之後連線仍在命令模式（見回歸測試），這條測試的結尾交給客戶端關閉。
            client.Close();
            await run.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
            Assert.Contains(logs, s => s.Contains("沒有錄影", StringComparison.Ordinal));
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// 多段假 context：段查詢比照 <c>QctekCompatHost</c>／<c>SegmentRepository</c> 的
    /// 半開區間（覆蓋＝start ≤ t &lt; start＋段長；「之後」＝end &gt; t 取起點最早者），
    /// 並記下每次實際開檔的路徑——重播 bug 只有開檔序列能直接看到。
    /// </summary>
    private sealed class MultiSegmentContext(IReadOnlyList<QctekPlaybackSegment> segments) : IQctekDeviceContext
    {
        /// <summary>
        /// 每個「檔案」的內容：SPS、PPS、IDR（關鍵影格）、P 影格——共 <b>2 個 AU</b>，
        /// 與 <c>FrameTimes: [0.0, 0.1]</c> 宣告的格數一致。
        /// </summary>
        /// <remarks>
        /// 刻意包含 P 影格：回放現在把每一格都送出去（真機 FRAM 流是連續影格，見
        /// <c>docs/qcc-qcv8001-golden.pcapng</c>）。fixture 若只放關鍵影格，AU 數會
        /// 與 <c>FrameTimes</c> 對不上，測出「這一段還沒播完」的假象。
        /// </remarks>
        private static readonly byte[] FileContent =
        [
            0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f,   // SPS
            0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80,   // PPS
            0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11,   // IDR（關鍵影格）
            0x00, 0x00, 0x00, 0x01, 0x41, 0x9a, 0x22, 0x33,   // P 影格
        ];

        /// <summary>每次 <c>CreatePlaybackSource</c> 實際開啟的檔案（按順序）。</summary>
        public ConcurrentQueue<string> Opened { get; } = new();

        private static DateTime EndOf(QctekPlaybackSegment s)
            => s.StartUtc.AddSeconds(s.DurationSeconds);

        public string ServerVersion => "QCV8001";
        public int ChannelCount => 3;
        public IReadOnlyList<string> ChannelNames => ["CH1", "CH2", "CH3"];
        public int MaxStreams => 2;
        public bool HasVnc => false;
        public bool TryAuthenticate(string user, string password) => true;
        public bool IsKnownUser(string user) => true;
        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream) => null;
        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month) => new bool[31];
        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day) => new byte[768];
        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit) => QctekEventPage.Empty;

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc)
            => segments.FirstOrDefault(s =>
                s.ChannelIndex == channelIndex &&
                s.StartUtc < fromUtc.AddDays(7) &&
                EndOf(s) > fromUtc);

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc)
            => segments.FirstOrDefault(s =>
                s.ChannelIndex == channelIndex &&
                s.StartUtc <= fromUtc &&
                EndOf(s) > fromUtc);

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc)
            => QctekPlaybackWindow.FirstInHour(
                segments.Where(s =>
                    s.ChannelIndex == channelIndex &&
                    s.StartUtc < hourStartUtc.AddHours(1)),
                hourStartUtc);

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds)
        {
            Opened.Enqueue(filePath);
            return new FakeSource(FileContent);
        }

        // epoch 救援（NemoSessionLoop 交棒層）要從這裡拿「最新一段」的起點——
        // 與產品端 SegmentRepository 的語意一致：該頻道最新的一段。
        public DateTime? LatestRecordingUtc(int channelIndex)
            => segments.Where(s => s.ChannelIndex == channelIndex)
                .OrderByDescending(s => s.StartUtc)
                .Select(s => (DateTime?)s.StartUtc)
                .FirstOrDefault();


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
        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day) => new byte[768];
        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit) => QctekEventPage.Empty;

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc)
            => channelIndex == segment.ChannelIndex && segment.StartUtc >= fromUtc ? segment : null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc)
            => channelIndex == segment.ChannelIndex && segment.StartUtc <= fromUtc ? segment : null;

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc)
            => channelIndex == segment.ChannelIndex
                ? QctekPlaybackWindow.FirstInHour([segment], hourStartUtc)
                : null;

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds)
            => new FakeSource(
            [
                // Frame 0: SPS, PPS, IDR (keyframe)
                0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f,
                0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80,
                0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11,
                // Frame 1: IDR (keyframe) - repeat for second READFILE
                0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f,
                0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80,
                0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11,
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
        public DateTime? LatestRecordingUtc(int channelIndex) => null;

    }

    private sealed record Frame(int Channel, ushort Status, long UnixSeconds, uint MicroSeconds, byte[] Payload);

    /// <summary>
    /// 只有第 2 台（CH2）在 08 時有錄影的裝置：用來驗 CATALOG 的診斷行標示的是名稱。
    /// </summary>
    private sealed class CatalogContext : IQctekDeviceContext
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

        /// <summary>索引 = 頻道×24＋小時（本機時間，與 QCC 選的小時同口徑）。</summary>
        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day)
        {
            var matrix = new byte[768];
            matrix[(1 * 24) + 8] = 1;
            return matrix;
        }

        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit)
            => QctekEventPage.Empty;

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc) => null;
        public DateTime? LatestRecordingUtc(int channelIndex) => null;


        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => null;
    }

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

    private static async Task<(string Header, byte[] Payload)> ReadNemoFrameAsync(
        Stream stream, CancellationToken ct)
    {
        var header = await ReadExactlyAsync(stream, NemoMessage.HeaderLength, ct);
        var text = Encoding.ASCII.GetString(header);
        Assert.StartsWith("NEMO ", text, StringComparison.Ordinal);
        var length = int.Parse(text[5..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        var payload = await ReadExactlyAsync(stream, length, ct);
        return (text, payload);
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

    private static void AssertFrameInstant(Frame frame, DateTime expected)
    {
        // 回放 FRAM 的時戳是「錄影時刻」：QCC 的 playhead／SEEKFILE／OSD 全部以錄影時刻
        // 運算。2026-11-28 實機：蓋牆鐘時（playhead 在 19:53:40、幀戳在 20:04）QCC 對每條
        // 回放連線收一格就 RST、12 格全黑——live 的「對牆鐘調速」不適用於回放通道。
        var ts = DateTimeOffset.FromUnixTimeSeconds(frame.UnixSeconds).AddTicks(frame.MicroSeconds * 10);
        Assert.Equal(new DateTimeOffset(expected).ToUnixTimeMilliseconds(), ts.ToUnixTimeMilliseconds());
    }

    private static Task SendAsync(Stream stream, byte[] bytes, CancellationToken ct)
        => stream.WriteAsync(bytes.AsMemory(), ct).AsTask();
    [Fact]
    public async Task epoch日期的開檔OK之後必須交棒到最新一段()
    {
        // 2026-12-05 03:49 本機實測：QCC 沒選日期時送 OPENSECOND <ch> 1970 1 1 9，
        // HandleOpenFile 的 epoch 救援回了 OK（內部改查最新一段），但交棒這一層用
        // 「原始的 1970 年」再找一次 → 找不到段 → 不交棒 → 之後的 SEEKFILE/READFILE
        // 全被當未知命令丟掉（日誌：回放開檔已回 OK 但找不到段…不交棒回放通道），
        // QCC 的格子定格在探測幀上不會動。這條釘住：epoch 的 OK 之後必須真的交棒，
        // 而且送出來的影格是「最新一段」的內容。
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

            var latest = Start.AddHours(6);
            var segment = new QctekPlaybackSegment(
                2, latest, @"C:\rec\seg-latest.mp4", SizeBytes: 1234, DurationSeconds: 60,
                FrameTimes: [0.0, 0.1]);
            var context = new MultiSegmentContext([segment]);
            var logs = new ConcurrentQueue<string>();
            var server = accepted.GetStream();

            var run = Task.Run(() =>
                NemoSessionLoop.RunSync(new NemoConnection(server, [], "test", s => logs.Enqueue(s)), context));

            var wire = client.GetStream();
            await SendAsync(
                wire, Encoding.ASCII.GetBytes("OPENSECOND 2 1970 1 1 9 admin QCV8001_AUTH\0"),
                timeout.Token);

            var challenge = await ReadExactlyAsync(wire, QctekChallenge.TotalLength, timeout.Token);
            Assert.Equal(QctekChallenge.TotalLength, challenge.Length);

            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("QCV8001_AUTH_SENDCODE 0123456789abcdef0123456789abcdef\0"),
                timeout.Token);

            var ok = await ReadUntilNulAsync(wire, timeout.Token);
            Assert.StartsWith("OK ", ok, StringComparison.Ordinal);

            await SendAsync(wire, "SEEKFILE 0ms\0"u8.ToArray(), timeout.Token);
            var frame = await ReadFrameAsync(wire, timeout.Token);
            Assert.Equal(0, frame.Status);
            Assert.NotEmpty(frame.Payload);

            // 交棒必須真的發生（沒有這一行就回到「OK 之後不交棒」的缺陷）。
            Assert.Contains(logs, s => s.Contains("回放通道", StringComparison.Ordinal));

            // 收檔後同一條連線回到命令模式，而且 CLOSEFILE 本身不回任何位元組：
            // 把 CLOSEFILE 與下一道 CATALOG 寫在同一個封包（QCC 就是這樣送的），
            // 讀到的第一段文字必須直接是 CATALOG 的 NEMO 回應，而不是 "OK "。
            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("CLOSEFILE\0CATALOG 2026 11 10 0\0"),
                timeout.Token);
            var catalog = await ReadUntilNulAsync(wire, timeout.Token);
            Assert.StartsWith("NEMO ", catalog, StringComparison.Ordinal);
            Assert.Contains("OK", catalog, StringComparison.Ordinal);
            Assert.Contains(logs, s => s.Contains("回到命令模式", StringComparison.Ordinal));

            client.Close();
            await run.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task 收檔後同一條連線會回到命令模式接下一道命令()
    {
        // 2026-12-15 現場（A7）：按下「結尾」之後再按「播放」，那一格不會恢復；日誌裡
        // 是 OPENSECOND 回 FAIL → 同一封包內 CLOSEFILE →「未知命令，不回應」→ 再也沒有
        // 任何命令。REA（QC_IPCAM_Aver 五個送出點）證明 CLOSEFILE 是「送出後立刻作廢
        // handle、接著送下一道命令」的射後不理命令，真機不回任何位元組、也不關線——
        // 舊版回 "OK \0" 後直接關線，等於叫 QCC 重新連線。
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
            var context = new MultiSegmentContext([segment]);
            var logs = new ConcurrentQueue<string>();
            var server = accepted.GetStream();

            var run = Task.Run(() =>
                NemoSessionLoop.RunSync(new NemoConnection(server, [], "test", s => logs.Enqueue(s)), context));

            var wire = client.GetStream();
            // 命令模式的基準線：CATALOG 直接回 NEMO 框（不經 QCV8001_AUTH）。
            await SendAsync(wire, "CATALOG 2026 11 10 0\0"u8.ToArray(), timeout.Token);
            var baseline = await ReadNemoFrameAsync(wire, timeout.Token);
            Assert.Contains("OK", Encoding.ASCII.GetString(baseline.Payload), StringComparison.Ordinal);

            // 開一條回放（epoch 日期由 HandleOpenFile 救援到最新一段）。
            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("OPENSECOND 2 1970 1 1 9 admin QCV8001_AUTH\0"),
                timeout.Token);
            await ReadExactlyAsync(wire, QctekChallenge.TotalLength, timeout.Token);
            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("QCV8001_AUTH_SENDCODE 0123456789abcdef0123456789abcdef\0"),
                timeout.Token);
            var reopened = await ReadUntilNulAsync(wire, timeout.Token);
            Assert.StartsWith("OK ", reopened, StringComparison.Ordinal);

            await SendAsync(wire, "SEEKFILE 0ms\0"u8.ToArray(), timeout.Token);
            var frame = await ReadFrameAsync(wire, timeout.Token);
            Assert.Equal(0, frame.Status);

            // QCC 的實際順序：CLOSEFILE 與下一道查詢同一個封包，不等待 CLOSEFILE 的回應。
            await SendAsync(
                wire,
                Encoding.ASCII.GetBytes("CLOSEFILE\0GET_MONTH_DATE 2026 11 1 2026 12 1\0"),
                timeout.Token);
            var month = await ReadNemoFrameAsync(wire, timeout.Token);

            // 若 CLOSEFILE 被回了一個 "OK \0"，這裡的 16 bytes 會是 "OK " 而不是 NEMO 標頭。
            Assert.Contains("OK", Encoding.ASCII.GetString(month.Payload), StringComparison.Ordinal);
            Assert.Contains(logs, s => s.Contains("回到命令模式", StringComparison.Ordinal));
            Assert.DoesNotContain(logs, s => s.Contains("未知命令", StringComparison.Ordinal));

            client.Close();
            await run.WaitAsync(TimeSpan.FromSeconds(3), timeout.Token);
        }
        finally
        {
            listener.Stop();
        }
    }
}

