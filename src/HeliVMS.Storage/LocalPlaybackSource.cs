using HeliVMS.Shared;
using HeliVMS.Shared.Models;

namespace HeliVMS.Storage;

/// <summary>
/// 本機索引的回放來源（2-1b）：<c>segments</c> 表 ＋ 磁碟檔案。
/// </summary>
/// <remarks>
/// <para>
/// 這是 <see cref="IPlaybackSource"/> 的第一個轉接器。它刻意只做「列段／開流／收檔」，
/// 解碼仍由 <c>PlaybackSession</c>（<c>HeliVMS.Recording</c>）負責——來源抽象不碰 ffmpeg。
/// </para>
/// <para>
/// <b>可播的段＝<c>status='final'</c></b>：<c>ListByRange</c> 也會回 tmp／corrupt（時間軸要顯示
/// 「正在錄」），但那不是可以開流的段；把它們列進來源，引擎會在播放時才發現檔案打不開。
/// 有注入對帳器時再多一道 <c>VerifyExisting</c>：磁碟上被刪掉的 final 段會被剔除並標 missing
/// （與遠端 HLS 查詢當下驗檔同一個口徑）。
/// </para>
/// </remarks>
public sealed class LocalPlaybackSource : IPlaybackSource
{
    private readonly SegmentRepository _segments;
    private readonly SegmentIndexReconciler? _reconciler;

    /// <param name="segments">段索引。</param>
    /// <param name="reconciler">
    /// 索引對帳器；<c>null</c> 時不驗檔案存在（掃描畫面／單元測試用）。
    /// </param>
    public LocalPlaybackSource(SegmentRepository segments, SegmentIndexReconciler? reconciler = null)
    {
        ArgumentNullException.ThrowIfNull(segments);
        _segments = segments;
        _reconciler = reconciler;
    }

    /// <inheritdoc />
    public string Kind => PlaybackSourceKinds.Local;

    /// <inheritdoc />
    public Task<IReadOnlyList<PlaybackSegmentInfo>> ListAsync(PlaybackRangeRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        token.ThrowIfCancellationRequested();

        IReadOnlyList<SegmentRecord> rows = _segments.ListByRange(
            request.ChannelId,
            request.Stream,
            request.FromUtc,
            request.ToUtc);

        if (_reconciler is not null && rows.Count > 0)
        {
            rows = _reconciler.VerifyExisting(rows).Playable;
        }

        var segments = rows
            .Where(static row => row.Status == SegmentStatus.Final)
            .Select(static row => new PlaybackSegmentInfo(
                row.Id,
                row.ChannelId,
                row.Stream,
                row.StartUtc,
                DurationOf(row),
                row.FilePath))
            .OrderBy(static segment => segment.StartUtc)
            .ThenBy(static segment => segment.Id)
            .ToList();

        return Task.FromResult<IReadOnlyList<PlaybackSegmentInfo>>(segments);
    }

    /// <inheritdoc />
    /// <exception cref="FileNotFoundException">段檔案不在磁碟上（索引與磁碟不一致時要立刻說清楚）。</exception>
    public Task<PlaybackStream> OpenAsync(PlaybackSegmentInfo segment, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(segment);
        token.ThrowIfCancellationRequested();

        if (!File.Exists(segment.Location))
        {
            throw new FileNotFoundException(
                $"段檔案不存在：{segment.Location}（索引列 #{segment.Id}）。",
                segment.Location);
        }

        return Task.FromResult(new PlaybackStream(
            PlaybackSourceKinds.Local,
            segment.Location,
            url: null,
            segment.Id));
    }

    /// <inheritdoc />
    public Task CloseAsync(PlaybackStream stream, CancellationToken token)
    {
        // 本機檔案沒有要釋放的資源：解碼器（PlaybackSession）自己關它的 ffmpeg 行程。
        return Task.CompletedTask;
    }

    /// <summary>
    /// 段的長度：優先 <c>duration_sec</c>，沒有時用 <c>end_time - start_time</c>，兩者都沒有回 0
    /// （與 <c>PlaybackSegmentTiming</c> 同一個口徑：沒有證據就不要編一個長度）。
    /// </summary>
    private static double DurationOf(SegmentRecord row)
    {
        if (row.DurationSec is { } duration && double.IsFinite(duration) && duration >= 0)
        {
            return duration;
        }

        if (row.EndUtc is { } end && end > row.StartUtc)
        {
            return (end - row.StartUtc).TotalSeconds;
        }

        return 0;
    }
}
