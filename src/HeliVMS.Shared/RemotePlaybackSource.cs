using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using HeliVMS.Shared.Models;

namespace HeliVMS.Shared;

/// <summary>
/// 遠端節點（另一台 HeliVMS 的 WebApi）的回放來源（§30）：列段與抓片段都走 HTTP，
/// 片段下載到本機快取後交給解碼器（解碼器只吃本機檔）。
/// </summary>
/// <remarks>
/// <para>
/// 為什麼需要它：桌面的 <c>PlaybackWindow</c> 只認本機索引（<c>LocalPlaybackSource</c>），
/// 想看另一台 HeliVMS 錄的內容就只能遠端登入那台的網頁。這條來源把「列段」對到
/// <c>GET /api/recording/segments</c>、「取段」對到
/// <c>GET /api/stream/segment/{id}/init.mp4</c>＋<c>/media.m4s</c>（fMP4 的初始化段＋媒體段，
/// 串接起來就是一段可解碼的 mp4）。
/// </para>
/// <para>
/// 認證沿用 WebApi 的 API 金鑰：<c>Authorization: Bearer &lt;key&gt;</c>（與
/// <c>ApiKeyAuthMiddleware</c> 同一個 Scheme）。
/// </para>
/// <para>
/// 快取：同一段抓過就重用（檔名 <c>ch{頻道}-seg{編號}.mp4</c>）；先寫 <c>.part</c> 再改名，
/// 中途失敗不會留下半個檔案被當成完整的段。下一次開流時會順手清掉超過 7 天未使用的
/// 片段與超過 1 小時的 <c>.part</c> 殘檔（best-effort；清理失敗不影響播放）。
/// </para>
/// </remarks>
public sealed class RemotePlaybackSource : IPlaybackSource, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>片段快取保留多久（依最後寫入時間）。</summary>
    private static readonly TimeSpan CacheMaxAge = TimeSpan.FromDays(7);

    /// <summary>中斷下載留下的 <c>.part</c> 保留多久。</summary>
    private static readonly TimeSpan PartialMaxAge = TimeSpan.FromHours(1);

    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly string _cacheRoot;

    /// <param name="baseUri">遠端節點根網址（例：<c>http://192.168.1.20:5080/</c>）。</param>
    /// <param name="cacheRoot">片段下載後放哪（資料夾，不存在會建）。</param>
    /// <param name="apiKey">API 金鑰（可空：遠端關閉金鑰時）。</param>
    /// <param name="handler">測試注入的假 HTTP 處理器；<c>null</c>＝真的 HttpClientHandler。</param>
    public RemotePlaybackSource(
        Uri baseUri,
        string cacheRoot,
        string? apiKey = null,
        HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        if (!baseUri.IsAbsoluteUri)
        {
            throw new ArgumentException("遠端節點網址必須是絕對網址。", nameof(baseUri));
        }

        if (string.IsNullOrWhiteSpace(cacheRoot))
        {
            throw new ArgumentException("快取資料夾不可為空白。", nameof(cacheRoot));
        }

        _baseUri = baseUri.AbsoluteUri.EndsWith('/') ? baseUri : new Uri(baseUri.AbsoluteUri + "/");
        _cacheRoot = cacheRoot;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }
    }

    /// <inheritdoc />
    public string Kind => PlaybackSourceKinds.Hls;

    /// <inheritdoc />
    public async Task<IReadOnlyList<PlaybackSegmentInfo>> ListAsync(PlaybackRangeRequest request, CancellationToken token)
    {
        var url = new Uri(
            _baseUri,
            "api/recording/segments"
            + $"?channelId={request.ChannelId}"
            + $"&stream={Uri.EscapeDataString(request.Stream)}"
            + $"&from={Uri.EscapeDataString(request.FromUtc.ToString("O"))}"
            + $"&to={Uri.EscapeDataString(request.ToUtc.ToString("O"))}");

        using var response = await _http.GetAsync(url, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        var paged = JsonSerializer.Deserialize<PagedSegments>(json, JsonOptions);
        if (paged?.Items is null)
        {
            return [];
        }

        return paged.Items
            .Where(i => i.Status == SegmentStatus.Final && i.ChannelId == request.ChannelId)
            .Select(i => new PlaybackSegmentInfo(
                i.Id,
                i.ChannelId,
                i.Stream,
                i.StartUtc,
                i.DurationSec is { } duration && duration > 0 ? duration : 0,
                i.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .OrderBy(i => i.StartUtc)
            .ThenBy(i => i.Id)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<PlaybackStream> OpenAsync(PlaybackSegmentInfo segment, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(segment);
        Directory.CreateDirectory(_cacheRoot);

        var cached = CachePath(segment.ChannelId, segment.Id);
        PruneCache(keepPath: cached);
        if (!File.Exists(cached) || new FileInfo(cached).Length == 0)
        {
            var part = cached + ".part";
            try
            {
                await using (var output = File.Create(part))
                {
                    await CopySegmentPartAsync($"api/stream/segment/{segment.Id}/init.mp4", output, token).ConfigureAwait(false);
                    await CopySegmentPartAsync($"api/stream/segment/{segment.Id}/media.m4s", output, token).ConfigureAwait(false);
                }

                File.Move(part, cached, overwrite: true);
            }
            catch
            {
                // 中途失敗不留半個檔案：下次再開時重抓，而不是把殘檔當成完整的段。
                try { File.Delete(part); } catch { }
                throw;
            }
        }

        return new PlaybackStream(PlaybackSourceKinds.Hls, cached, url: null, segmentId: segment.Id);
    }

    /// <inheritdoc />
    public Task CloseAsync(PlaybackStream stream, CancellationToken token) => Task.CompletedTask;

    /// <summary>釋放內部 <see cref="HttpClient"/>（回放視窗關閉時呼叫；可重複呼叫）。</summary>
    public void Dispose() => _http.Dispose();

    /// <summary>片段快取路徑（同一段重用）。</summary>
    public string CachePath(int channelId, long segmentId)
        => Path.Combine(_cacheRoot, $"ch{channelId}-seg{segmentId}.mp4");

    /// <summary>
    /// 清掉超過 <see cref="CacheMaxAge"/> 的片段與超過 <see cref="PartialMaxAge"/> 的
    /// <c>.part</c> 殘檔，但保留 <paramref name="keepPath"/>（這次要用的片段，即使它很舊）。
    /// best-effort：檔案正被解碼器使用或權限不足時略過，不能讓播放失敗。
    /// </summary>
    private void PruneCache(string? keepPath = null)
    {
        try
        {
            var now = DateTime.UtcNow;
            var keep = keepPath is null ? null : Path.GetFullPath(keepPath);
            foreach (var path in Directory.EnumerateFiles(_cacheRoot))
            {
                if (keep is not null && string.Equals(Path.GetFullPath(path), keep, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = Path.GetFileName(path);
                TimeSpan? maxAge = name.EndsWith(".mp4.part", StringComparison.OrdinalIgnoreCase)
                    ? PartialMaxAge
                    : name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? CacheMaxAge : null;
                if (maxAge is null)
                {
                    continue;
                }

                try
                {
                    if (now - File.GetLastWriteTimeUtc(path) > maxAge.Value)
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                    // 正在播放／解碼的檔案刪不掉是正常的；留給下一次開流再試。
                }
            }
        }
        catch
        {
            // 清理是附加工作，不能把播放失敗的原因從網路錯誤變成清理錯誤。
        }
    }

    private async Task CopySegmentPartAsync(string relative, Stream output, CancellationToken token)
    {
        using var response = await _http.GetAsync(new Uri(_baseUri, relative), token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await body.CopyToAsync(output, token).ConfigureAwait(false);
    }

    private sealed record PagedSegments(IReadOnlyList<SegmentItem>? Items, int Count);

    private sealed record SegmentItem(
        long Id,
        int ChannelId,
        string Stream,
        DateTime StartUtc,
        DateTime? EndUtc,
        long SizeBytes,
        double? DurationSec,
        string Format,
        SegmentStatus Status,
        string? Sha256);
}
