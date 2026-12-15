using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.WebApi;

/// <summary>
/// 遠端 Web 的回放來源（2-1c）：伺服器端的 HLS（fMP4），可選跨機代理前綴。
/// </summary>
/// <remarks>
/// <para>
/// 與 <c>LocalPlaybackSource</c> 讀同一份 <c>segments</c> 索引、用同一個對帳器，
/// 差別只在 <see cref="PlaybackSegmentInfo.Location"/> 是 URL 而不是檔案路徑：
/// 本機節點是 <c>HlsPlaylist.MediaUri</c>（<c>/api/stream/segment/{id}/media.m4s</c>），
/// 跨機代理是 <c>CentralPlayback.MediaPath</c>（<c>/api/central/playback/{nodeId}/…</c>）。
/// 兩者都是站內相對路徑——瀏覽器自己接上 origin，伺服器不必知道對外網址。
/// </para>
/// <para>
/// <c>OpenAsync</c> 不做事（HLS 是無狀態的 HTTP 拉取），<c>CloseAsync</c> 也不做事；
/// 保留它們是為了讓引擎不必分辨來源種類。
/// </para>
/// </remarks>
public sealed class HlsPlaybackSource : IPlaybackSource
{
    private readonly SegmentRepository _segments;
    private readonly SegmentIndexReconciler? _reconciler;
    private readonly long? _centralNodeId;

    /// <param name="segments">段索引（伺服器端同一份）。</param>
    /// <param name="reconciler">索引對帳器；<c>null</c> 時不驗檔案存在。</param>
    /// <param name="centralNodeId">
    /// 跨機代理的子節點編號；<c>null</c> 時是本機節點的路徑。
    /// </param>
    public HlsPlaybackSource(
        SegmentRepository segments,
        SegmentIndexReconciler? reconciler = null,
        long? centralNodeId = null)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (centralNodeId is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(centralNodeId), "子節點編號必須大於 0。");
        }

        _segments = segments;
        _reconciler = reconciler;
        _centralNodeId = centralNodeId;
    }

    /// <inheritdoc />
    public string Kind => PlaybackSourceKinds.Hls;

    /// <inheritdoc />
    public Task<IReadOnlyList<PlaybackSegmentInfo>> ListAsync(PlaybackRangeRequest request, CancellationToken token)
    {
        var segments = ListRows(request, token)
            .Select(row => new PlaybackSegmentInfo(
                row.Id,
                row.ChannelId,
                row.Stream,
                row.StartUtc,
                HlsPlaylist.DurationSeconds(row),
                LocationOf(row.Id)))
            .OrderBy(static segment => segment.StartUtc)
            .ThenBy(static segment => segment.Id)
            .ToList();

        return Task.FromResult<IReadOnlyList<PlaybackSegmentInfo>>(segments);
    }

    /// <summary>
    /// 列段（索引列的完整欄位）：<c>/api/recording/segments</c>、<c>/api/recording/timeline</c>
    /// 這種「帳本／時間軸」端點用。
    /// </summary>
    /// <remarks>
    /// 與 <see cref="ListAsync"/> 共用同一份查詢、對帳與排序，差別只在回傳型別——帳本要看
    /// <c>SizeBytes</c>／<c>Sha256</c>／<c>Format</c>，時間軸要看 <c>EndUtc</c>，而
    /// <see cref="PlaybackSegmentInfo"/> 只帶可播所需的欄位。端點仍然只認轉接器，不直接問索引。
    /// </remarks>
    public Task<IReadOnlyList<SegmentRecord>> ListRecordsAsync(PlaybackRangeRequest request, CancellationToken token)
    {
        var rows = ListRows(request, token)
            .OrderBy(static row => row.StartUtc)
            .ThenBy(static row => row.Id)
            .ToList();
        return Task.FromResult<IReadOnlyList<SegmentRecord>>(rows);
    }

    /// <summary>共用的列段本體：查詢 → 對帳（剔除磁碟上不存在的段並標 missing）→ 只留 final。</summary>
    private IReadOnlyList<SegmentRecord> ListRows(PlaybackRangeRequest request, CancellationToken token)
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

        return rows.Where(static row => row.Status == SegmentStatus.Final).ToList();
    }

    /// <inheritdoc />
    public Task<PlaybackStream> OpenAsync(PlaybackSegmentInfo segment, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(segment);
        token.ThrowIfCancellationRequested();

        // Location 是站內相對路徑（/api/…）；相對 Uri 保留它原樣，瀏覽器接 origin。
        return Task.FromResult(new PlaybackStream(
            PlaybackSourceKinds.Hls,
            localPath: null,
            url: new Uri(segment.Location, UriKind.Relative),
            segment.Id));
    }

    /// <inheritdoc />
    public Task CloseAsync(PlaybackStream stream, CancellationToken token)
    {
        // HLS 是無狀態的 HTTP 拉取：沒有要釋放的伺服器端資源。
        return Task.CompletedTask;
    }

    /// <summary>段的 HLS 媒體路徑（本機節點或跨機代理）。</summary>
    private string LocationOf(long segmentId)
        => _centralNodeId is { } nodeId
            ? CentralPlayback.MediaPath(nodeId, segmentId)
            : HlsPlaylist.MediaUri(segmentId);
}
