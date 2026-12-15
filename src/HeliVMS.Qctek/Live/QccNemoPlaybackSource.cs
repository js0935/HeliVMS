using System.Net.Sockets;
using HeliVMS.Shared;

namespace HeliVMS.Qctek.Live;

/// <summary>
/// QCC 回放會話的把手：<see cref="QccNemoPlaybackSource.OpenAsync"/> 放進
/// <see cref="PlaybackStream.Context"/> 的物件。
/// </summary>
/// <remarks>
/// <para>
/// QCC 路徑的粒度是<b>連線會話</b>，不是段（見 <c>docs/PLAYBACK-SOURCE-ABSTRACTION.md</c> §3a）：
/// <see cref="QctekPlaybackSession.RunSync"/> 是伺服器端的整段命令迴圈，沒有
/// <see cref="CancellationToken"/>，也不是「一段一開一收」。所以把手只承載兩件事：
/// 這條會話的 socket，以及背景執行中的 <see cref="QctekPlaybackSession.RunSync"/>。
/// </para>
/// <para>
/// <see cref="Close"/> 只關 socket（阻塞在讀取的 RunSync 立刻結束並回
/// <see cref="QctekPlaybackEnd.PeerClosed"/>），<b>不寫任何位元組、也不等對端回應</b>——
/// A7 定案：<c>CLOSEFILE</c> 射後不理，回一個 OK 會讓同一條連線的下一道命令錯位一格。
/// </para>
/// </remarks>
public sealed class QccPlaybackHandle
{
    private int _closed;

    public QccPlaybackHandle(Stream socket, Task<QctekPlaybackResult> run)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(run);
        Socket = socket;
        Run = run;
    }

    /// <summary>會話的 socket（伺服器端的 <see cref="NetworkStream"/>）。</summary>
    public Stream Socket { get; }

    /// <summary>背景執行的 <see cref="QctekPlaybackSession.RunSync"/>。</summary>
    public Task<QctekPlaybackResult> Run { get; }

    /// <summary>socket 是否已被這把把手關掉。</summary>
    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    /// <summary>
    /// 關閉 socket。重複呼叫無事：第一次就把 socket 收掉，之後只是確認它已經關了。
    /// </summary>
    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        try
        {
            if (Socket is NetworkStream network)
            {
                // 先關底層 socket：另一執行緒正阻塞在 ReadCommand 的 Read 上，
                // 只 Dispose(NetworkStream) 在某些平台上要等到下一筆資料才醒。
                network.Socket.Close();
            }

            Socket.Dispose();
        }
        catch (Exception)
        {
            // 對端已經先關線：socket 本來就沒了，關閉的目的已經達成。
        }
    }
}

/// <summary>
/// QCC 遠端回放來源（2-1d）：把 QCC 的「連線會話」包成 <see cref="IPlaybackSource"/>。
/// </summary>
/// <remarks>
/// <para>
/// 三條回放路徑（本機索引、遠端 HLS、QCC NEMO）共用同一個介面（設計見
/// <c>docs/PLAYBACK-SOURCE-ABSTRACTION.md</c>）。QCC 與另外兩條路的差別在<b>粒度</b>：
/// <see cref="QctekPlaybackSession.RunSync"/> 從 <c>NetworkStream</c> 讀 QCC 的命令
/// （<c>OPENSECOND</c>／<c>SEEKFILE</c>／<c>READFILE</c>／<c>CLOSEFILE</c>），一路跑到對端
/// 關閉或 <c>CLOSEFILE</c> 才回傳，簽章裡沒有 <see cref="CancellationToken"/>。
/// </para>
/// <para>
/// 所以這個轉接器<b>不啟動 RunSync</b>（它需要那條連線與交棒時已讀掉的殘餘位元組，
/// 那是 NEMO 交棒那一端的責任），只把「已建立好的會話」包成
/// <see cref="QccPlaybackHandle"/> 放進 <see cref="PlaybackStream.Context"/>；
/// <see cref="CloseAsync"/> 關掉那條 socket 就結束，不等待任何回應（A7）。
/// </para>
/// <para>
/// <see cref="ListAsync"/> 不碰檔案路徑：QCC 的 <c>FilePath</c> 是伺服器端的實作細節，
/// 介面上的 <see cref="PlaybackSegmentInfo.Location"/> 用 QCC 端的識別碼
/// （<c>{channelIndex}@{startUtc:O}</c>），<see cref="PlaybackSegmentInfo.Id"/> 用起點時刻的
/// ticks（QCC 沒有段編號，起點就是它的識別）。
/// </para>
/// </remarks>
public sealed class QccNemoPlaybackSource : IPlaybackSource
{
    /// <summary>
    /// 查 QCC 端在 <c>[fromUtc, toUtc)</c> 內的段（<paramref name="channelIndex"/> 是 0-based）。
    /// 由裝置端以同一份索引組 <see cref="QctekPlaybackSegment"/> 清單。
    /// </summary>
    public delegate IReadOnlyList<QctekPlaybackSegment> SegmentLister(
        int channelIndex,
        DateTime fromUtc,
        DateTime toUtc);

    /// <summary>
    /// 取得一段的 QCC 回放會話（socket＋背景執行的 RunSync）。轉接器自己不建立連線、
    /// 也不啟動 RunSync：正式路徑由 NEMO 交棒那一端交出來。
    /// </summary>
    public delegate QccPlaybackHandle SessionOpener(int channelIndex, DateTime startUtc);

    private readonly SegmentLister _listSegments;
    private readonly SessionOpener _openSession;

    public QccNemoPlaybackSource(SegmentLister listSegments, SessionOpener openSession)
    {
        ArgumentNullException.ThrowIfNull(listSegments);
        ArgumentNullException.ThrowIfNull(openSession);
        _listSegments = listSegments;
        _openSession = openSession;
    }

    /// <inheritdoc />
    public string Kind => PlaybackSourceKinds.Qcc;

    /// <summary>QCC 端的段識別碼：<c>{channelIndex}@{startUtc:O}</c>（不是檔案路徑）。</summary>
    public static string LocationOf(int channelIndex, DateTime startUtc)
        => $"{channelIndex}@{startUtc:O}";

    /// <summary>QCC 端的段識別碼（<see cref="PlaybackSegmentInfo.Location"/> 的內容）。</summary>
    public static long SegmentIdOf(DateTime startUtc) => startUtc.Ticks;

    /// <summary>開流時放在 <see cref="PlaybackStream.Url"/> 的識別 URL：<c>qcc://{channelIndex}/{startUtc:O}</c>。</summary>
    public static Uri UrlOf(int channelIndex, DateTime startUtc)
        => new($"qcc://{channelIndex}/{startUtc:O}", UriKind.Absolute);

    /// <inheritdoc />
    public Task<IReadOnlyList<PlaybackSegmentInfo>> ListAsync(PlaybackRangeRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        token.ThrowIfCancellationRequested();

        // ChannelId 是 1-based（segments 表的 channel_id），QCC 的 ChannelIndex 是 0-based。
        var channelIndex = request.ChannelId - 1;
        var segments = _listSegments(channelIndex, request.FromUtc, request.ToUtc) ?? [];

        var list = segments
            .Where(segment => segment.ChannelIndex == channelIndex)
            .Where(segment => segment.StartUtc >= request.FromUtc && segment.StartUtc < request.ToUtc)
            .OrderBy(static segment => segment.StartUtc)
            .Select(segment => new PlaybackSegmentInfo(
                SegmentIdOf(segment.StartUtc),
                channelIndex + 1,
                request.Stream,
                segment.StartUtc,
                DurationOf(segment),
                LocationOf(channelIndex, segment.StartUtc)))
            .ToList();

        return Task.FromResult<IReadOnlyList<PlaybackSegmentInfo>>(list);
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">會話沒有建立起來（<see cref="SessionOpener"/> 回 null）。</exception>
    public Task<PlaybackStream> OpenAsync(PlaybackSegmentInfo segment, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(segment);
        token.ThrowIfCancellationRequested();

        var channelIndex = segment.ChannelId - 1;
        // 不啟動 RunSync：QCC 的 RunSync 是伺服器端的整段命令迴圈（沒有 CancellationToken，
        // 由 NEMO 交棒那一端在連線執行緒上跑），轉接器只把已建立好的會話包成把手。
        var handle = _openSession(channelIndex, segment.StartUtc)
            ?? throw new InvalidOperationException(
                $"QCC 回放會話沒有建立（ch={channelIndex}、{segment.StartUtc:O}）。");

        return Task.FromResult(new PlaybackStream(
            PlaybackSourceKinds.Qcc,
            localPath: null,
            url: UrlOf(channelIndex, segment.StartUtc),
            segment.Id,
            handle));
    }

    /// <inheritdoc />
    public Task CloseAsync(PlaybackStream stream, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(stream);

        // A7：CLOSEFILE 射後不理。收檔只關 socket（RunSync 讀到 stream 結束就退出），
        // 不往對端寫任何位元組、也不等對端回應——等回應會把關掉的那一格多拖住
        // 一整個 QCC 讀取逾時，而 QCC 根本不為 CLOSEFILE 設 pending。
        if (stream.Context is QccPlaybackHandle handle)
        {
            handle.Close();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 段長度：QCC 的 <c>DurationSeconds == 0</c> 是「未知」，照實回 0——
    /// <c>QctekPlaybackWindow</c> 內部的 300 秒 fallback 是回放端的取捨，不是這裡可以編的數字。
    /// </summary>
    private static double DurationOf(QctekPlaybackSegment segment)
        => double.IsFinite(segment.DurationSeconds) && segment.DurationSeconds > 0
            ? segment.DurationSeconds
            : 0;
}
