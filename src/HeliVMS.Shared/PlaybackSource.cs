namespace HeliVMS.Shared;

/// <summary>
/// 回放來源的種類（<see cref="IPlaybackSource.Kind"/>）。只用三個字串：診斷與測試都靠它，
/// 不能出現第四種寫法（見 <see cref="PlaybackSourceKinds.IsKnown"/>）。
/// </summary>
public static class PlaybackSourceKinds
{
    /// <summary>本機桌面：<c>segments</c> 索引 ＋ 磁碟檔案（<c>PlaybackSession</c> 解碼）。</summary>
    public const string Local = "local";

    /// <summary>遠端 Web：伺服器端的 HLS（fMP4）與跨機代理。</summary>
    public const string Hls = "hls";

    /// <summary>QCC 相容層：NEMO 的 <c>SEARCH</c>／<c>READFILE</c>／<c>CLOSEFILE</c>。</summary>
    public const string Qcc = "qcc";

    /// <summary>是否是已知的來源種類（不分大小寫）。</summary>
    public static bool IsKnown(string? kind)
        => kind is not null
           && (kind.Equals(Local, StringComparison.OrdinalIgnoreCase)
               || kind.Equals(Hls, StringComparison.OrdinalIgnoreCase)
               || kind.Equals(Qcc, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// 列段請求：某頻道某碼流在 <c>[FromUtc, ToUtc)</c> 內可播的段。
/// </summary>
/// <remarks>
/// 建構時就擋掉非法值，理由與 <see cref="ClockTime"/> 相同：範圍猜錯會讓操作員拿到
/// 「匯出一整天」或「一段都看不到」，而兩種都不會有例外。
/// </remarks>
public sealed record PlaybackRangeRequest
{
    public PlaybackRangeRequest(int channelId, string stream, DateTime fromUtc, DateTime toUtc)
    {
        if (channelId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channelId), "頻道編號必須大於 0。");
        }

        if (string.IsNullOrWhiteSpace(stream))
        {
            throw new ArgumentException("碼流名稱不可為空白（main／sub）。", nameof(stream));
        }

        if (toUtc <= fromUtc)
        {
            throw new ArgumentOutOfRangeException(nameof(toUtc), "結束時間必須晚於開始時間。");
        }

        ChannelId = channelId;
        Stream = stream;
        FromUtc = fromUtc;
        ToUtc = toUtc;
    }

    public int ChannelId { get; }

    public string Stream { get; }

    public DateTime FromUtc { get; }

    public DateTime ToUtc { get; }
}

/// <summary>
/// 一個可播的段。
/// </summary>
/// <remarks>
/// <see cref="Id"/> 是索引列編號（本機／HLS＝<c>segments.id</c>；QCC＝來源端識別碼）；
/// <see cref="StartUtc"/> 是 1-1 錨定後的實際起點（不是檔名）；
/// <see cref="Location"/> 的意義由來源種類決定（<c>local</c>＝檔案路徑、<c>hls</c>＝URL 路徑、
/// <c>qcc</c>＝QCC 端識別碼）。
/// </remarks>
public sealed record PlaybackSegmentInfo
{
    public PlaybackSegmentInfo(
        long id,
        int channelId,
        string stream,
        DateTime startUtc,
        double durationSeconds,
        string location)
    {
        if (id < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), "段編號不可為負。");
        }

        if (channelId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channelId), "頻道編號必須大於 0。");
        }

        if (string.IsNullOrWhiteSpace(stream))
        {
            throw new ArgumentException("碼流名稱不可為空白（main／sub）。", nameof(stream));
        }

        if (!double.IsFinite(durationSeconds) || durationSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), "段長度必須是非負的有限數值。");
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            throw new ArgumentException("段的位置不可為空白。", nameof(location));
        }

        Id = id;
        ChannelId = channelId;
        Stream = stream;
        StartUtc = startUtc;
        DurationSeconds = durationSeconds;
        Location = location;
    }

    public long Id { get; }

    public int ChannelId { get; }

    public string Stream { get; }

    public DateTime StartUtc { get; }

    public double DurationSeconds { get; }

    public string Location { get; }

    /// <summary>結束時刻（<see cref="StartUtc"/> ＋ <see cref="DurationSeconds"/>）。</summary>
    public DateTime EndUtc => StartUtc.AddSeconds(DurationSeconds);
}

/// <summary>
/// 已打開的一段：解碼器吃的那一端。
/// </summary>
/// <remarks>
/// <see cref="LocalPath"/> 與 <see cref="Url"/> 剛好有一個（本機檔案路徑或 URL）；
/// <see cref="Context"/> 是轉接器的私有狀態（例如 QCC 的會話物件），引擎不讀它，
/// 只在 <see cref="IPlaybackSource.CloseAsync"/> 原樣交回。
/// </remarks>
public sealed record PlaybackStream
{
    public PlaybackStream(string kind, string? localPath, Uri? url, long segmentId, object? context = null)
    {
        if (!PlaybackSourceKinds.IsKnown(kind))
        {
            throw new ArgumentException($"未知的回放來源種類「{kind}」。", nameof(kind));
        }

        var hasPath = !string.IsNullOrWhiteSpace(localPath);
        var hasUrl = url is not null;
        if (hasPath == hasUrl)
        {
            throw new ArgumentException("回放串流必須剛好有本機路徑或 URL 其中一個。", nameof(localPath));
        }

        if (segmentId < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(segmentId), "段編號不可為負。");
        }

        Kind = kind;
        LocalPath = hasPath ? localPath : null;
        Url = hasUrl ? url : null;
        SegmentId = segmentId;
        Context = context;
    }

    public string Kind { get; }

    public string? LocalPath { get; }

    public Uri? Url { get; }

    public long SegmentId { get; }

    public object? Context { get; }
}

/// <summary>
/// 回放來源抽象（2-1）：三條回放路徑（本機索引、遠端 HLS、QCC NEMO）共用同一個介面。
/// </summary>
/// <remarks>
/// <para>
/// 這個介面只回答三件事：<b>列段</b>（<see cref="ListAsync"/>）、<b>開流</b>（<see cref="OpenAsync"/>）、
/// <b>收檔</b>（<see cref="CloseAsync"/>）。解碼、seek 計畫、時間軸與 UI 都不在來源裡——
/// 它們是引擎與純函式（<c>PlaybackSeekPlanner</c>、<c>PlaybackSegmentTiming</c> 等）的事。
/// </para>
/// <para>
/// 設計文件：<c>docs/PLAYBACK-SOURCE-ABSTRACTION.md</c>（事實 → 設計 → 2-1a～2-1e 施工步驟）。
/// 介面刻意放在 <c>HeliVMS.Shared</c>：三個專案（Recording／WebApi／Qctek）都參考它，
/// 而它不參考任何一個，才不會讓其中一條路變成其他兩條的相依。
/// </para>
/// </remarks>
public interface IPlaybackSource
{
    /// <summary>來源種類（<see cref="PlaybackSourceKinds"/>）。</summary>
    string Kind { get; }

    /// <summary>列出範圍內可播的段，依 <see cref="PlaybackSegmentInfo.StartUtc"/> 排序。</summary>
    Task<IReadOnlyList<PlaybackSegmentInfo>> ListAsync(PlaybackRangeRequest request, CancellationToken token);

    /// <summary>把一段打開成可解碼的位元組來源。</summary>
    Task<PlaybackStream> OpenAsync(PlaybackSegmentInfo segment, CancellationToken token);

    /// <summary>收檔：釋放 <see cref="OpenAsync"/> 拿到的資源（QCC 送 <c>CLOSEFILE</c>，其餘通常無事）。</summary>
    Task CloseAsync(PlaybackStream stream, CancellationToken token);
}
