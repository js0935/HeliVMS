using System.Net;
using System.Text;
using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §30 遠端節點回放來源：列段走 <c>/api/recording/segments</c>（只留 final、依起點排序）、
/// 開流把 init＋media 抓成本機快取檔（第二次重用）、認證用 Bearer。
/// </summary>
public class RemotePlaybackSourceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), $"helivms-remote-pb-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Respond(request));
        }
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Bytes(byte[] body) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(body),
    };

    [Fact]
    public async Task 列段只留已封檔的段並依起點排序()
    {
        var handler = new FakeHandler
        {
            Respond = _ => Json(
                """
                {"items":[
                  {"id":7,"channelId":3,"stream":"main","startUtc":"2026-12-21T10:01:00Z","endUtc":"2026-12-21T10:02:00Z","sizeBytes":10,"durationSec":60,"format":"mp4","status":1,"sha256":null},
                  {"id":5,"channelId":3,"stream":"main","startUtc":"2026-12-21T10:00:00Z","endUtc":"2026-12-21T10:01:00Z","sizeBytes":10,"durationSec":60,"format":"mp4","status":1,"sha256":null},
                  {"id":6,"channelId":3,"stream":"main","startUtc":"2026-12-21T10:00:30Z","endUtc":null,"sizeBytes":0,"durationSec":null,"format":"mp4","status":0,"sha256":null},
                  {"id":8,"channelId":9,"stream":"main","startUtc":"2026-12-21T10:00:00Z","endUtc":"2026-12-21T10:01:00Z","sizeBytes":10,"durationSec":60,"format":"mp4","status":1,"sha256":null}
                ],"count":4}
                """),
        };
        var source = new RemotePlaybackSource(new Uri("http://node.local:5080"), _cache, apiKey: "secret", handler);

        var list = await source.ListAsync(
            new PlaybackRangeRequest(3, "main", new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 21, 11, 0, 0, DateTimeKind.Utc)),
            CancellationToken.None);

        Assert.Equal([5L, 7L], list.Select(s => s.Id));
        Assert.Equal("main", list[0].Stream);
        Assert.Equal(60, list[0].DurationSeconds);
        Assert.Equal("5", list[0].Location);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal("secret", request.Headers.Authorization?.Parameter);
        Assert.Contains("/api/recording/segments?", request.RequestUri!.ToString());
        Assert.Contains("channelId=3", request.RequestUri!.ToString());
        Assert.Contains("stream=main", request.RequestUri!.ToString());
    }

    [Fact]
    public async Task 開流把初始化段與媒體段串成本機快取並重用()
    {
        var handler = new FakeHandler();
        handler.Respond = request => request.RequestUri!.AbsolutePath.EndsWith("init.mp4", StringComparison.Ordinal)
            ? Bytes([1, 2])
            : Bytes([3, 4, 5]);
        var source = new RemotePlaybackSource(new Uri("http://node.local:5080/"), _cache, apiKey: null, handler);
        var segment = new PlaybackSegmentInfo(5, 3, "main", DateTime.UtcNow, 60, "5");

        var stream = await source.OpenAsync(segment, CancellationToken.None);

        Assert.Equal(PlaybackSourceKinds.Hls, stream.Kind);
        Assert.Equal(source.CachePath(3, 5), stream.LocalPath);
        Assert.Equal([1, 2, 3, 4, 5], await File.ReadAllBytesAsync(stream.LocalPath!));
        Assert.Equal(2, handler.Requests.Count);
        Assert.EndsWith("/api/stream/segment/5/init.mp4", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.EndsWith("/api/stream/segment/5/media.m4s", handler.Requests[1].RequestUri!.AbsolutePath);

        // 第二次同一段：直接用快取，不再打 HTTP。
        var again = await source.OpenAsync(segment, CancellationToken.None);
        Assert.Equal(stream.LocalPath, again.LocalPath);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task 遠端回錯誤時列段與開流都會失敗而不是回空()
    {
        var handler = new FakeHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) };
        var source = new RemotePlaybackSource(new Uri("http://node.local:5080"), _cache, apiKey: "wrong", handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => source.ListAsync(
            new PlaybackRangeRequest(1, "main", DateTime.UtcNow.AddHours(-1), DateTime.UtcNow),
            CancellationToken.None));
        await Assert.ThrowsAsync<HttpRequestException>(() => source.OpenAsync(
            new PlaybackSegmentInfo(1, 1, "main", DateTime.UtcNow, 60, "1"),
            CancellationToken.None));

        // 失敗不該留下半個快取檔（.part 也要清掉）。
        Assert.False(File.Exists(source.CachePath(1, 1)));
        Assert.False(File.Exists(source.CachePath(1, 1) + ".part"));
    }

    [Fact]
    public async Task 開流時清除超過七天的片段與超過一小時的殘檔()
    {
        var handler = new FakeHandler
        {
            Respond = request => request.RequestUri!.AbsolutePath.EndsWith("init.mp4", StringComparison.Ordinal)
                ? Bytes([1])
                : Bytes([2]),
        };
        var source = new RemotePlaybackSource(new Uri("http://node.local:5080/"), _cache, apiKey: null, handler);
        Directory.CreateDirectory(_cache);

        var oldSegment = source.CachePath(3, 5);
        var freshSegment = source.CachePath(3, 6);
        var oldPart = source.CachePath(3, 7) + ".part";
        var freshPart = source.CachePath(3, 8) + ".part";
        File.WriteAllBytes(oldSegment, [1]);
        File.WriteAllBytes(freshSegment, [2]);
        File.WriteAllBytes(oldPart, [3]);
        File.WriteAllBytes(freshPart, [4]);
        File.SetLastWriteTimeUtc(oldSegment, DateTime.UtcNow.AddDays(-8));
        File.SetLastWriteTimeUtc(freshSegment, DateTime.UtcNow.AddMinutes(-5));
        File.SetLastWriteTimeUtc(oldPart, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(freshPart, DateTime.UtcNow.AddMinutes(-5));

        // 開流本身用現成的 freshSegment（不應再打 HTTP）；順手清掉過期檔。
        var stream = await source.OpenAsync(
            new PlaybackSegmentInfo(6, 3, "main", DateTime.UtcNow, 60, "6"), CancellationToken.None);

        Assert.Equal(freshSegment, stream.LocalPath);
        Assert.Empty(handler.Requests);
        Assert.True(File.Exists(freshSegment));
        Assert.False(File.Exists(oldSegment));
        Assert.False(File.Exists(oldPart));
        Assert.True(File.Exists(freshPart));

        // 這次要用的片段即使超過 7 天也不清：遠端離線時舊快取仍能播，不能先刪掉再重抓。
        var requestedOld = source.CachePath(3, 9);
        File.WriteAllBytes(requestedOld, [9]);
        File.SetLastWriteTimeUtc(requestedOld, DateTime.UtcNow.AddDays(-8));
        var reused = await source.OpenAsync(
            new PlaybackSegmentInfo(9, 3, "main", DateTime.UtcNow, 60, "9"), CancellationToken.None);
        Assert.Equal(requestedOld, reused.LocalPath);
        Assert.True(File.Exists(requestedOld));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void 遠端來源實作IDisposable以釋放HttpClient()
    {
        var source = new RemotePlaybackSource(new Uri("http://node.local:5080"), _cache, apiKey: null, handler: new FakeHandler());
        var disposable = Assert.IsAssignableFrom<IDisposable>(source);
        disposable.Dispose();
        disposable.Dispose(); // HttpClient.Dispose 可重複呼叫
    }
}
