using System.Net;
using System.Net.Sockets;
using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;
using HeliVMS.Shared;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// QCC 遠端回放來源（<see cref="QccNemoPlaybackSource"/>，2-1d）。
/// </summary>
/// <remarks>
/// <para>
/// 守的三件事：①<see cref="PlaybackRangeRequest.ChannelId"/> 是 1-based、QCC 的
/// <see cref="QctekPlaybackSegment.ChannelIndex"/> 是 0-based，換算出錯時整條清單會是空的
/// 或指向隔壁那台，而兩邊日誌乾淨；②<see cref="PlaybackSegmentInfo.Location"/> 是 QCC 端
/// 識別碼（<c>{channelIndex}@{startUtc:O}</c>）而不是伺服器端的檔案路徑；③收檔是
/// <b>關 socket、射後不理</b>（A7）：若改成送 <c>CLOSEFILE</c> 等對端回應，那一格會被
/// QCC 的讀取逾時拖住，而 QCC 根本不為 CLOSEFILE 設 pending。
/// </para>
/// </remarks>
public sealed class QccNemoPlaybackSourceTests
{
    private static readonly DateTime T0 = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>只夠讓 RunSync 通過開場（頻道標籤快照）的最小裝置端：它一等命令就停住。</summary>
    private sealed class SilentContext : IQctekDeviceContext
    {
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

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc) => null;

        public DateTime? LatestRecordingUtc(int channelIndex) => null;

        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit)
            => QctekEventPage.Empty;

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => null;
    }

    /// <summary>
    /// 列段：1-based 的 ChannelId 換成 0-based 的 ChannelIndex 去問裝置端，回來的清單只留
    /// 該頻道、落在半開區間 [from, to) 的段，依起點排序；位置是 QCC 識別碼，長度未知照實回 0。
    /// </summary>
    [Fact]
    public async Task 列段會把1based頻道換算成0based並用QCC識別碼當位置()
    {
        int? askedChannel = null;
        var askedFrom = default(DateTime);
        var askedTo = default(DateTime);
        var source = new QccNemoPlaybackSource(
            (channelIndex, fromUtc, toUtc) =>
            {
                askedChannel = channelIndex;
                askedFrom = fromUtc;
                askedTo = toUtc;
                return
                [
                    new QctekPlaybackSegment(2, T0.AddSeconds(30), @"D:\rec\b.mp4", DurationSeconds: 20),
                    new QctekPlaybackSegment(2, T0, @"D:\rec\a.mp4", DurationSeconds: 0),
                    new QctekPlaybackSegment(1, T0, @"D:\rec\other-channel.mp4", DurationSeconds: 20),
                    new QctekPlaybackSegment(2, T0.AddHours(2), @"D:\rec\late.mp4", DurationSeconds: 20),
                ];
            },
            (_, _) => throw new InvalidOperationException("列段不該開會話"));

        var list = await source.ListAsync(
            new PlaybackRangeRequest(3, "main", T0.AddMinutes(-1), T0.AddMinutes(10)),
            CancellationToken.None);

        Assert.Equal(PlaybackSourceKinds.Qcc, source.Kind);
        Assert.Equal(2, askedChannel);
        Assert.Equal(T0.AddMinutes(-1), askedFrom);
        Assert.Equal(T0.AddMinutes(10), askedTo);

        Assert.Equal(2, list.Count);
        Assert.Equal(T0, list[0].StartUtc);
        Assert.Equal(T0.AddSeconds(30), list[1].StartUtc);
        Assert.All(list, segment => Assert.Equal(3, segment.ChannelId));
        Assert.All(list, segment => Assert.Equal("main", segment.Stream));
        Assert.Equal("2@2026-12-15T08:00:00.0000000Z", list[0].Location);
        Assert.Equal("2@2026-12-15T08:00:30.0000000Z", list[1].Location);
        Assert.Equal(QccNemoPlaybackSource.LocationOf(2, T0), list[0].Location);

        // DurationSeconds == 0 是「未知」，照實回 0（不編 300 秒）。
        Assert.Equal(0, list[0].DurationSeconds);
        Assert.Equal(20, list[1].DurationSeconds, 3);

        // Id 是 QCC 端識別碼（起點 ticks），非負且穩定。
        Assert.Equal(T0.Ticks, list[0].Id);
        Assert.Equal(QccNemoPlaybackSource.SegmentIdOf(T0), list[0].Id);
    }

    /// <summary>已取消的權杖在列段前就該生效（不要問完裝置端才發現被取消）。</summary>
    [Fact]
    public async Task 已取消的權杖會立即停止()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var source = new QccNemoPlaybackSource(
            (_, _, _) => throw new InvalidOperationException("已取消不該查段"),
            (_, _) => throw new InvalidOperationException("已取消不該開會話"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => source.ListAsync(new PlaybackRangeRequest(1, "main", T0, T0.AddMinutes(1)), cts.Token));
    }

    /// <summary>
    /// 開流回傳 <c>qcc://{channelIndex}/{startUtc:O}</c> 與會話把手，而且<b>不啟動 RunSync</b>：
    /// 把手裡的 Task 還是呼叫端交進來的那一個（未啟動），socket 上也沒有任何位元組。
    /// </summary>
    [Fact]
    public async Task 開流回傳qcc識別碼與把手但不自己啟動RunSync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            using var accepted = await listener.AcceptTcpClientAsync();
            await connecting;

            var notStarted = new Task<QctekPlaybackResult>(() => QctekPlaybackResult.PeerClosed);
            var handle = new QccPlaybackHandle(accepted.GetStream(), notStarted);
            var source = new QccNemoPlaybackSource(
                (_, _, _) => [new QctekPlaybackSegment(2, T0, @"D:\rec\a.mp4", DurationSeconds: 20)],
                (_, _) => handle);
            var segment = Assert.Single(await source.ListAsync(
                new PlaybackRangeRequest(3, "main", T0.AddMinutes(-1), T0.AddMinutes(1)),
                CancellationToken.None));

            var stream = await source.OpenAsync(segment, CancellationToken.None);

            Assert.Equal(PlaybackSourceKinds.Qcc, stream.Kind);
            Assert.Null(stream.LocalPath);
            Assert.Equal("qcc://2/2026-12-15T08:00:00.0000000Z", stream.Url!.OriginalString);
            Assert.Equal(QccNemoPlaybackSource.UrlOf(2, T0), stream.Url);
            Assert.Equal(segment.Id, stream.SegmentId);
            Assert.Same(handle, stream.Context);

            // 轉接器沒有自己啟動 RunSync，也沒有往 socket 寫任何位元組。
            Assert.Equal(TaskStatus.Created, notStarted.Status);
            Assert.False(handle.IsClosed);
            Assert.False(client.GetStream().DataAvailable);
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>
    /// 收檔只關 socket：對端保持沉默（不送 CLOSEFILE、不回任何位元組）時，CloseAsync 必須
    /// 立刻完成，RunSync 讀到 stream 結束就退出，而且我們沒有往對端寫任何東西（A7：射後不理）。
    /// </summary>
    /// <remarks>
    /// 突變：把 <see cref="QccNemoPlaybackSource.CloseAsync"/> 改成「送 CLOSEFILE 並等對端回應」
    /// → 這裡的對端永遠不回應，CloseAsync 逾時 → 紅。
    /// </remarks>
    [Fact]
    public async Task 收檔只關socket不送CLOSEFILE也不等對端回應()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new TcpClient();
            var connecting = client.ConnectAsync(
                IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
            using var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
            await connecting;

            var first = new QctekPlaybackSegment(2, T0, @"D:\rec\a.mp4", DurationSeconds: 20);
            var serverSocket = accepted.GetStream();
            var handle = new QccPlaybackHandle(
                serverSocket,
                Task.Run(() => QctekPlaybackSession.RunSync(
                    serverSocket, first, new SilentContext(), null,
                    pacing: NoWaitPlaybackPacing.Create())));

            var source = new QccNemoPlaybackSource((_, _, _) => [first], (_, _) => handle);
            var segment = Assert.Single(await source.ListAsync(
                new PlaybackRangeRequest(3, "main", T0.AddMinutes(-1), T0.AddMinutes(1)),
                CancellationToken.None));
            var stream = await source.OpenAsync(segment, CancellationToken.None);

            // A7：收檔只關 socket。對端沉默時，等回應的實作會在這裡逾時（紅）——
            // 放到 Task.Run 裡是為了讓突變（同步阻塞的實作）變成乾淨的逾時失敗而不是卡住整個測試行程。
            await Task.Run(() => source.CloseAsync(stream, CancellationToken.None))
                .WaitAsync(TimeSpan.FromSeconds(2), timeout.Token);

            Assert.True(handle.IsClosed);

            // RunSync 讀到 stream 結束就退出（不是等對端送 CLOSEFILE）。
            await handle.Run.WaitAsync(TimeSpan.FromSeconds(5), timeout.Token);

            // 我們沒有往對端寫任何位元組（沒有 CLOSEFILE、沒有 OK）：對端讀到的是 EOF。
            // 本機關線是 FIN（讀到 0 bytes）；Windows 上有時是 RST → SocketException／IOException，
            // 同樣代表「對端沒有送任何資料」，兩種都算通過。
            var wire = client.GetStream();
            Assert.Equal(0, client.Available);
            var received = new byte[64];
            try
            {
                var count = await wire.ReadAsync(received, timeout.Token);
                Assert.Equal(0, count);
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                // RST：連線被重設，沒有讀到任何位元組。
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    /// <summary>會話沒有建立起來時開流要立刻說清楚，不要回一個沒有 context 的串流。</summary>
    [Fact]
    public async Task 會話沒建立起來時開流會失敗()
    {
        var source = new QccNemoPlaybackSource(
            (_, _, _) => [new QctekPlaybackSegment(0, T0, @"D:\rec\a.mp4", DurationSeconds: 20)],
            (_, _) => null!);
        var segment = Assert.Single(await source.ListAsync(
            new PlaybackRangeRequest(1, "main", T0.AddMinutes(-1), T0.AddMinutes(1)),
            CancellationToken.None));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => source.OpenAsync(segment, CancellationToken.None));
    }
}
