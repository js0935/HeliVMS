using System.Globalization;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>M239（§14.3 串流 P0）：HLS VOD 播放清單的文字內容。</summary>
public sealed class HlsPlaylistTests
{
    [Fact]
    public void Build_EmptyList_StillEmitsValidVodPlaylist()
    {
        var text = HlsPlaylist.Build([]);

        Assert.StartsWith("#EXTM3U\n", text);
        Assert.Contains("#EXT-X-PLAYLIST-TYPE:VOD", text);
        Assert.Contains("#EXT-X-ENDLIST", text);
        Assert.DoesNotContain("#EXT-X-MAP", text);
        Assert.DoesNotContain("#EXTINF", text);
    }

    [Fact]
    public void Build_ReferencesFirstInitMapThenEveryMediaSegmentInOrder()
    {
        var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);
        var text = HlsPlaylist.Build(
        [
            Segment(7, start, start.AddSeconds(15)),
            Segment(9, start.AddSeconds(15), start.AddSeconds(30)),
        ]);

        Assert.Contains($"#EXT-X-MAP:URI=\"{HlsPlaylist.InitUri(7)}\"", text);
        Assert.Contains($"#EXTINF:15.000,\n{HlsPlaylist.MediaUri(7)}\n", text);
        Assert.Contains($"#EXT-X-PROGRAM-DATE-TIME:2026-09-30T12:00:00.000Z", text);
        Assert.Contains($"#EXT-X-PROGRAM-DATE-TIME:2026-09-30T12:00:15.000Z", text);
        Assert.Equal(1, text.Split("#EXT-X-MAP").Length - 1);
        Assert.True(
            text.IndexOf(HlsPlaylist.MediaUri(7), StringComparison.Ordinal)
            < text.IndexOf(HlsPlaylist.MediaUri(9), StringComparison.Ordinal),
            "媒體段必須依索引順序");
    }

    [Fact]
    public void Build_TargetDuration_IsCeilingOfLongestSegment()
    {
        var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(16, HlsPlaylist.TargetDuration([Segment(1, start, start.AddSeconds(15.4))]));
        Assert.Equal(15, HlsPlaylist.TargetDuration([Segment(1, start, start.AddSeconds(15))]));
        Assert.Equal(1, HlsPlaylist.TargetDuration([]));
    }

    [Fact]
    public void DurationSeconds_FallsBackToDurationSecWhenEndMissing()
    {
        var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(12.5, HlsPlaylist.DurationSeconds(new SegmentRecord
        {
            Id = 1,
            StartUtc = start,
            EndUtc = null,
            DurationSec = 12.5,
        }));
    }

    /// <summary>
    /// 段長完全未知時，HLS 清單上的長度必須是正的，而且與桌面回放用同一個估算值。
    /// </summary>
    /// <remarks>
    /// 舊寫法回 0，清單就出現 <c>#EXTINF:0.000</c>。EXTINF 是分段長度，播放器拿到 0 會把這一段
    /// 當成不存在跳過——磁碟上有檔案、桌機回放看得到，只有遠端播放少一段，而且沒有任何錯誤訊息。
    /// 這條刻意比對 <see cref="PlaybackSegmentTiming.FallbackDurationSeconds"/> 而不是「10」：
    /// 兩邊各寫一份常數，改了一邊就會出現「桌機 10 秒、遠端 15 秒」的無聲分歧。
    /// </remarks>
    [Fact]
    public void 段長完全未知時HLS清單上的長度仍是正值且與回放同一估算()
    {
        var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);
        var segment = new SegmentRecord { Id = 1, ChannelId = 1, StartUtc = start, Format = "mp4" };

        var seconds = HlsPlaylist.DurationSeconds(segment);
        Assert.Equal(PlaybackSegmentTiming.FallbackDurationSeconds, seconds);
        Assert.True(seconds > 0);

        var text = HlsPlaylist.Build([segment]);
        Assert.Contains("#EXTINF:10.000,", text);
        Assert.DoesNotContain("#EXTINF:0.000,", text);
        Assert.Contains(
            $"#EXT-X-TARGETDURATION:{(int)PlaybackSegmentTiming.FallbackDurationSeconds}",
            text);
    }

    [Fact]
    public void DurationSeconds_IgnoresEndNotAfterStart()
    {
        var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(7d, HlsPlaylist.DurationSeconds(new SegmentRecord
        {
            Id = 1,
            StartUtc = start,
            EndUtc = start,
            DurationSec = 7,
        }));
    }

    [Fact]
    public void Build_UsesInvariantDecimalsUnderCommaCulture()
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);

            var text = HlsPlaylist.Build([Segment(3, start, start.AddSeconds(9.5))]);

            Assert.Contains("#EXTINF:9.500,", text);
            Assert.DoesNotContain("9,500", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    /// <summary>
    /// 由 <c>IPlaybackSource</c> 的段資訊建清單要與索引列那條路逐字相同（2-1e 接線）：
    /// 兩條路只要有一個欄位的換算不同（例如 EXTINF 的 10 秒 fallback），同一段影片在端點
    /// 改走轉接器之後就會悄悄換長度，而播放器只會「某一段變短」。
    /// </summary>
    [Fact]
    public void 由來源段資訊建清單與索引列逐字相同()
    {
        var start = new DateTime(2026, 9, 30, 12, 0, 0, DateTimeKind.Utc);
        var records = new[]
        {
            Segment(7, start, start.AddSeconds(15)),
            Segment(9, start.AddSeconds(15), start.AddSeconds(30.4)),
        };
        var infos = records
            .Select(record => new PlaybackSegmentInfo(
                record.Id,
                record.ChannelId,
                record.Stream,
                record.StartUtc,
                HlsPlaylist.DurationSeconds(record),
                HlsPlaylist.MediaUri(record.Id)))
            .ToArray();

        Assert.Equal(HlsPlaylist.Build(records), HlsPlaylist.BuildFromSource(infos));
    }

    private static SegmentRecord Segment(long id, DateTime start, DateTime end) => new()
    {
        Id = id,
        ChannelId = 1,
        Stream = "main",
        StartUtc = start,
        EndUtc = end,
        Format = "mp4",
    };
}
