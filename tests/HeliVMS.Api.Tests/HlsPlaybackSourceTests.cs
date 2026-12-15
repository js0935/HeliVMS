using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Xunit;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 遠端 Web 的回放來源（<see cref="HlsPlaybackSource"/>，2-1c）。
///
/// <para>
/// 守的失效是「清單裡的 URL 打到錯的節點」：本機節點的段要用 <c>/api/stream/segment/{id}/…</c>，
/// 跨機代理的段要用 <c>/api/central/playback/{nodeId}/segment/{id}/…</c>；寫錯時瀏覽器
/// 拿到的是一個 404（上層 NVR 上沒有那個檔案），而伺服器端日誌乾乾淨淨。
/// </para>
/// </summary>
public sealed class HlsPlaybackSourceTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _dir;
    private readonly string _root;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly int _channelId;

    public HlsPlaybackSourceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"helivms-hlssrc-{Guid.NewGuid():N}");
        _root = Path.Combine(_dir, "recordings");
        Directory.CreateDirectory(_root);
        _store = new SqliteStore(Path.Combine(_dir, "index.db"));
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _channelId = new ChannelRepository(_store).Add("攝影機1", "rtsp://127.0.0.1/live");
    }

    public void Dispose()
    {
        _store.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private long AddFinalSegment(DateTime startUtc, double durationSeconds, bool writeFile = true)
    {
        var path = Path.Combine(_root, $"seg-{startUtc:HHmmss}.mp4");
        if (writeFile)
        {
            Directory.CreateDirectory(_root);
            File.WriteAllBytes(path, new byte[2048]);
        }

        var id = _segments.BeginSegment(_channelId, "main", path, startUtc);
        _segments.CompleteSegment(id, startUtc.AddSeconds(durationSeconds), 2048, durationSeconds, "sha");
        return id;
    }

    private PlaybackRangeRequest Range(DateTime from, DateTime to)
        => new(_channelId, "main", from, to);

    /// <summary>本機節點的段位置是 <c>/api/stream/segment/{id}/media.m4s</c>。</summary>
    [Fact]
    public async Task 本機節點的段位置是stream路徑()
    {
        var id = AddFinalSegment(T0, 20);
        var source = new HlsPlaybackSource(_segments);

        var segment = Assert.Single(await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(1)), CancellationToken.None));

        Assert.Equal(PlaybackSourceKinds.Hls, source.Kind);
        Assert.Equal($"/api/stream/segment/{id}/media.m4s", segment.Location);
        Assert.Equal(T0, segment.StartUtc);
        Assert.Equal(20, segment.DurationSeconds, 3);
    }

    /// <summary>跨機代理的段位置是 <c>/api/central/playback/{nodeId}/segment/{id}/media.m4s</c>。</summary>
    [Fact]
    public async Task 跨機代理的段位置是central路徑()
    {
        var id = AddFinalSegment(T0, 20);
        var source = new HlsPlaybackSource(_segments, centralNodeId: 5);

        var segment = Assert.Single(await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(1)), CancellationToken.None));

        Assert.Equal($"/api/central/playback/5/segment/{id}/media.m4s", segment.Location);
        Assert.Equal(CentralPlayback.MediaPath(5, id), segment.Location);
    }

    /// <summary>tmp 段不可播，不能出現在清單裡（與本機來源同一條規則）。</summary>
    [Fact]
    public async Task 未完成的段不會被列出()
    {
        AddFinalSegment(T0, 20);
        _segments.BeginSegment(_channelId, "main", Path.Combine(_root, "seg-tmp.mp4"), T0.AddMinutes(1));

        var source = new HlsPlaybackSource(_segments);
        var list = await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        Assert.Single(list);
    }

    /// <summary>有對帳器時磁碟上被刪掉的段會被剔除。</summary>
    [Fact]
    public async Task 磁碟上被刪掉的段會被對帳器剔除()
    {
        AddFinalSegment(T0, 20);
        AddFinalSegment(T0.AddMinutes(1), 20, writeFile: false);

        var source = new HlsPlaybackSource(_segments, new SegmentIndexReconciler(_segments));
        var list = await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        Assert.Single(list);
    }

    /// <summary>開流回傳相對 URL（站內路徑），不帶本機路徑；收檔無事。</summary>
    [Fact]
    public async Task 開流回傳相對URL且收檔無事()
    {
        var id = AddFinalSegment(T0, 20);
        var source = new HlsPlaybackSource(_segments);
        var segment = Assert.Single(await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(1)), CancellationToken.None));

        var stream = await source.OpenAsync(segment, CancellationToken.None);

        Assert.Equal(PlaybackSourceKinds.Hls, stream.Kind);
        Assert.Null(stream.LocalPath);
        Assert.NotNull(stream.Url);
        Assert.False(stream.Url!.IsAbsoluteUri);
        Assert.Equal($"/api/stream/segment/{id}/media.m4s", stream.Url.OriginalString);
        Assert.Equal(segment.Id, stream.SegmentId);

        await source.CloseAsync(stream, CancellationToken.None);
    }

    /// <summary>
    /// 帳本端點用的 <c>ListRecordsAsync</c>（2-1e）：欄位完整（SizeBytes／Sha256）而且與
    /// <c>ListAsync</c> 同一份對帳——只回 final、磁碟上被刪掉的段剔除。
    /// </summary>
    [Fact]
    public async Task 列段紀錄保留帳本欄位且與清單同一份對帳()
    {
        var id = AddFinalSegment(T0, 20);
        AddFinalSegment(T0.AddMinutes(1), 20, writeFile: false);

        var source = new HlsPlaybackSource(_segments, new SegmentIndexReconciler(_segments));
        var rows = await source.ListRecordsAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        var row = Assert.Single(rows);
        Assert.Equal(id, row.Id);
        Assert.Equal(2048, row.SizeBytes);
        Assert.Equal("sha", row.Sha256);
    }

    /// <summary>子節點編號必須大於 0：0 或負數是呼叫端的錯，不能靜默當成本機節點。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 非法的子節點編號會被擋下(long nodeId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new HlsPlaybackSource(_segments, centralNodeId: nodeId));
    }
}
