using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 本機索引的回放來源（<see cref="LocalPlaybackSource"/>，2-1b）。
///
/// <para>
/// 守的失效是「列得出段、開不了檔」與「把正在錄的暫存段當成可播」：前者讓回放停在
/// 錯誤訊息，後者讓引擎去解一個還沒收尾的檔案。另外對帳器（<c>VerifyExisting</c>）要在
/// 查詢當下就把磁碟上被刪掉的段剔除——否則「索引有、磁碟沒有」會一路帶到解碼器。
/// </para>
/// </summary>
public sealed class LocalPlaybackSourceTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _dir;
    private readonly string _root;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly int _channelId;

    public LocalPlaybackSourceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"helivms-psrc-{Guid.NewGuid():N}");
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

    /// <summary>寫一個 final 段（真的檔案）並回傳索引列。</summary>
    private SegmentRecord AddFinalSegment(DateTime startUtc, double durationSeconds, string stream = "main", bool writeFile = true)
    {
        var path = Path.Combine(_root, $"seg-{startUtc:HHmmss}.mp4");
        if (writeFile)
        {
            Directory.CreateDirectory(_root);
            File.WriteAllBytes(path, new byte[2048]);
        }

        var id = _segments.BeginSegment(_channelId, stream, path, startUtc);
        _segments.CompleteSegment(id, startUtc.AddSeconds(durationSeconds), 2048, durationSeconds, "sha");
        return _segments.ListByRange(_channelId, stream, startUtc.AddMinutes(-1), startUtc.AddMinutes(1))
            .Single(r => r.Id == id);
    }

    private PlaybackRangeRequest Range(DateTime from, DateTime to, string stream = "main")
        => new(_channelId, stream, from, to);

    /// <summary>範圍內的 final 段會被列出、依起點排序，位置是本機檔案路徑。</summary>
    [Fact]
    public async Task 列出範圍內的段並依起點排序()
    {
        // 刻意用不同的起點但晚一點才寫入，確保排序來自 StartUtc 而不是索引順序。
        AddFinalSegment(T0.AddMinutes(2), 20);
        AddFinalSegment(T0, 20);

        var source = new LocalPlaybackSource(_segments);
        var list = await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        Assert.Equal(2, list.Count);
        Assert.Equal(T0, list[0].StartUtc);
        Assert.Equal(T0.AddMinutes(2), list[1].StartUtc);
        Assert.Equal(PlaybackSourceKinds.Local, source.Kind);
        Assert.All(list, s => Assert.Equal(_channelId, s.ChannelId));
        Assert.All(list, s => Assert.EndsWith(".mp4", s.Location, StringComparison.OrdinalIgnoreCase));
        Assert.All(list, s => Assert.Equal(20, s.DurationSeconds, 3));
    }

    /// <summary>範圍外的段不會被列出（窗起含、窗迄不含）。</summary>
    [Fact]
    public async Task 範圍外的段不會被列出()
    {
        AddFinalSegment(T0.AddHours(2), 20);

        var source = new LocalPlaybackSource(_segments);
        var list = await source.ListAsync(Range(T0, T0.AddMinutes(10)), CancellationToken.None);

        Assert.Empty(list);
    }

    /// <summary>tmp（還沒收尾）與 corrupt 的段不可播，不能出現在來源清單裡。</summary>
    [Fact]
    public async Task 未完成的段不會被列出()
    {
        AddFinalSegment(T0, 20);
        var tmpId = _segments.BeginSegment(_channelId, "main", Path.Combine(_root, "seg-tmp.mp4"), T0.AddMinutes(1));

        var source = new LocalPlaybackSource(_segments);
        var list = await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        Assert.Single(list);
        Assert.NotEqual(tmpId, list[0].Id);
    }

    /// <summary>磁碟上被刪掉的 final 段要被對帳器剔除（有注入對帳器時）。</summary>
    [Fact]
    public async Task 磁碟上被刪掉的段會被對帳器剔除()
    {
        AddFinalSegment(T0, 20);
        AddFinalSegment(T0.AddMinutes(1), 20, writeFile: false);

        var reconciler = new SegmentIndexReconciler(_segments);
        var source = new LocalPlaybackSource(_segments, reconciler);
        var list = await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        Assert.Single(list);
        Assert.Equal(T0, list[0].StartUtc);
    }

    /// <summary>沒有對帳器時不驗檔（掃描畫面／測試）：清單就是索引裡的全部 final 段。</summary>
    [Fact]
    public async Task 沒有對帳器時以索引為準()
    {
        AddFinalSegment(T0, 20);
        AddFinalSegment(T0.AddMinutes(1), 20, writeFile: false);

        var source = new LocalPlaybackSource(_segments);
        var list = await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(10)), CancellationToken.None);

        Assert.Equal(2, list.Count);
    }

    /// <summary>開流回傳本機檔案路徑，收檔不做事也不丟例外。</summary>
    [Fact]
    public async Task 開流回傳本機路徑且收檔無事()
    {
        var row = AddFinalSegment(T0, 20);
        var source = new LocalPlaybackSource(_segments);
        var segment = Assert.Single(await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(1)), CancellationToken.None));

        var stream = await source.OpenAsync(segment, CancellationToken.None);

        Assert.Equal(PlaybackSourceKinds.Local, stream.Kind);
        Assert.Equal(row.FilePath, stream.LocalPath);
        Assert.Null(stream.Url);
        Assert.Equal(segment.Id, stream.SegmentId);

        await source.CloseAsync(stream, CancellationToken.None);
    }

    /// <summary>段檔案不在磁碟上時開流要立刻失敗（索引與磁碟不一致要說清楚，不要留給解碼器）。</summary>
    [Fact]
    public async Task 開啟不存在的檔案會丟出檔案不存在()
    {
        AddFinalSegment(T0, 20, writeFile: false);
        var source = new LocalPlaybackSource(_segments);
        var segment = Assert.Single(await source.ListAsync(Range(T0.AddMinutes(-1), T0.AddMinutes(1)), CancellationToken.None));

        await Assert.ThrowsAsync<FileNotFoundException>(() => source.OpenAsync(segment, CancellationToken.None));
    }

    /// <summary>已取消的權杖在列段前就該生效（不要查完資料庫才發現被取消）。</summary>
    [Fact]
    public async Task 已取消的權杖會立即停止()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var source = new LocalPlaybackSource(_segments);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => source.ListAsync(Range(T0, T0.AddMinutes(1)), cts.Token));
    }
}
