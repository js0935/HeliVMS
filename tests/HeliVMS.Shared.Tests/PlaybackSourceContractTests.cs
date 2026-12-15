using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 回放來源抽象（2-1a：<see cref="IPlaybackSource"/> 與它的值型別）。
///
/// <para>
/// 這一層只釘形狀與不變量：三個方法、三種 Kind、<see cref="PlaybackStream"/> 剛好有路徑或 URL
/// 其中一個。不變量要在建構時擋（像 <see cref="ClockTime"/> 一樣）：範圍猜錯或來源空的，
/// 在畫面上的症狀是「看不到錄影」或「匯出一整天」，兩者都不會有例外。
/// </para>
/// </summary>
public sealed class PlaybackSourceContractTests
{
    private static readonly DateTime T0 = new(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc);

    // ── 介面形狀 ────────────────────────────────────────────────────────────────

    /// <summary>介面只有三個非同步方法＋Kind；多出來的成員代表抽象被滲透。</summary>
    [Fact]
    public void 介面有三個方法與Kind()
    {
        var type = typeof(IPlaybackSource);
        var methods = type.GetMethods()
            .Where(m => m.DeclaringType == type && !m.IsSpecialName)
            .Select(m => m.Name)
            .OrderBy(n => n)
            .ToArray();

        Assert.Equal(["CloseAsync", "ListAsync", "OpenAsync"], methods);
        Assert.NotNull(type.GetProperty("Kind"));
        Assert.Equal(typeof(string), type.GetProperty("Kind")!.PropertyType);
    }

    /// <summary>列段回傳段清單、開流回傳串流、收檔回傳 Task。</summary>
    [Fact]
    public void 介面的回傳型別固定()
    {
        var list = typeof(IPlaybackSource).GetMethod("ListAsync")!;
        Assert.Equal(typeof(Task<IReadOnlyList<PlaybackSegmentInfo>>), list.ReturnType);
        Assert.Equal(typeof(PlaybackRangeRequest), list.GetParameters()[0].ParameterType);

        var open = typeof(IPlaybackSource).GetMethod("OpenAsync")!;
        Assert.Equal(typeof(Task<PlaybackStream>), open.ReturnType);
        Assert.Equal(typeof(PlaybackSegmentInfo), open.GetParameters()[0].ParameterType);

        var close = typeof(IPlaybackSource).GetMethod("CloseAsync")!;
        Assert.Equal(typeof(Task), close.ReturnType);
        Assert.Equal(typeof(PlaybackStream), close.GetParameters()[0].ParameterType);
    }

    /// <summary>三個方法都收 CancellationToken（取消要能傳到底，否則收檔會卡住）。</summary>
    [Fact]
    public void 每個方法都收CancellationToken()
    {
        foreach (var name in new[] { "ListAsync", "OpenAsync", "CloseAsync" })
        {
            var method = typeof(IPlaybackSource).GetMethod(name)!;
            Assert.Contains(method.GetParameters(), p => p.ParameterType == typeof(CancellationToken));
        }
    }

    // ── Kind ────────────────────────────────────────────────────────────────────

    /// <summary>Kind 只認三種（不分大小寫），其餘一律不是已知種類。</summary>
    [Theory]
    [InlineData("local", true)]
    [InlineData("hls", true)]
    [InlineData("qcc", true)]
    [InlineData("LOCAL", true)]
    [InlineData("Local", true)]
    [InlineData("", false)]
    [InlineData("rtsp", false)]
    [InlineData(null, false)]
    public void Kind只認三種(string? kind, bool known)
    {
        Assert.Equal(known, PlaybackSourceKinds.IsKnown(kind));
    }

    // ── 列段請求 ────────────────────────────────────────────────────────────────

    /// <summary>合法的範圍請求要保留原值。</summary>
    [Fact]
    public void 範圍請求保留原值()
    {
        var request = new PlaybackRangeRequest(3, "sub", T0, T0.AddHours(1));

        Assert.Equal(3, request.ChannelId);
        Assert.Equal("sub", request.Stream);
        Assert.Equal(T0, request.FromUtc);
        Assert.Equal(T0.AddHours(1), request.ToUtc);
    }

    /// <summary>非法範圍在建立時就擋：頻道 0、空白碼流、結束不晚於開始。</summary>
    [Fact]
    public void 範圍請求拒絕非法值()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackRangeRequest(0, "main", T0, T0.AddHours(1)));
        Assert.Throws<ArgumentException>(() => new PlaybackRangeRequest(1, " ", T0, T0.AddHours(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackRangeRequest(1, "main", T0, T0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackRangeRequest(1, "main", T0, T0.AddSeconds(-1)));
    }

    // ── 段資訊 ──────────────────────────────────────────────────────────────────

    /// <summary>段資訊的結束時刻由起點加長度算出來，不接受另一個欄位（兩份時間會漂）。</summary>
    [Fact]
    public void 段資訊的結束時刻由起點加長度算出()
    {
        var segment = new PlaybackSegmentInfo(7, 1, "main", T0, 20, @"D:\rec\seg.mp4");

        Assert.Equal(T0.AddSeconds(20), segment.EndUtc);
        Assert.Equal(7, segment.Id);
        Assert.Equal("main", segment.Stream);
        Assert.Equal(@"D:\rec\seg.mp4", segment.Location);
    }

    /// <summary>負長度、NaN、空位置、頻道 0 都要在建構時擋下來。</summary>
    [Fact]
    public void 段資訊拒絕非法值()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackSegmentInfo(1, 1, "main", T0, -1, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackSegmentInfo(1, 1, "main", T0, double.NaN, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackSegmentInfo(1, 1, "main", T0, double.PositiveInfinity, "x"));
        Assert.Throws<ArgumentException>(() => new PlaybackSegmentInfo(1, 1, "main", T0, 1, " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackSegmentInfo(1, 0, "main", T0, 1, "x"));
        Assert.Throws<ArgumentException>(() => new PlaybackSegmentInfo(1, 1, "", T0, 1, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new PlaybackSegmentInfo(-1, 1, "main", T0, 1, "x"));
    }

    // ── 串流 ────────────────────────────────────────────────────────────────────

    /// <summary>本機來源給路徑、HLS 給 URL：兩者剛好有一個。</summary>
    [Fact]
    public void 串流剛好有路徑或URL()
    {
        var local = new PlaybackStream(PlaybackSourceKinds.Local, @"D:\rec\seg.mp4", null, 7);
        Assert.Equal(@"D:\rec\seg.mp4", local.LocalPath);
        Assert.Null(local.Url);

        var hls = new PlaybackStream(PlaybackSourceKinds.Hls, null, new Uri("http://nvr/api/stream/segment/7/media.m4s"), 7);
        Assert.Null(hls.LocalPath);
        Assert.Equal(new Uri("http://nvr/api/stream/segment/7/media.m4s"), hls.Url);
    }

    /// <summary>兩個都給或兩個都不給都要擋：解碼器不知道該開哪一個。</summary>
    [Fact]
    public void 串流拒絕兩個都給或兩個都不給()
    {
        Assert.Throws<ArgumentException>(() =>
            new PlaybackStream(PlaybackSourceKinds.Local, @"D:\x.mp4", new Uri("http://nvr/x"), 1));
        Assert.Throws<ArgumentException>(() => new PlaybackStream(PlaybackSourceKinds.Local, null, null, 1));
        Assert.Throws<ArgumentException>(() => new PlaybackStream(PlaybackSourceKinds.Hls, " ", null, 1));
    }

    /// <summary>未知的 Kind 不能進來；Context 原樣保留（引擎不讀它）。</summary>
    [Fact]
    public void 串流拒絕未知Kind並保留Context()
    {
        Assert.Throws<ArgumentException>(() => new PlaybackStream("rtsp", "x", null, 1));

        var context = new object();
        var stream = new PlaybackStream(PlaybackSourceKinds.Qcc, null, new Uri("qcc://session/1"), 1, context);
        Assert.Same(context, stream.Context);
        Assert.Equal(PlaybackSourceKinds.Qcc, stream.Kind);
    }
}
