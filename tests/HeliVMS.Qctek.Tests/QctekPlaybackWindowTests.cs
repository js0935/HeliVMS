using HeliVMS.Qctek.Live;
using Xunit;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 遠端回放「哪一段屬於這一小時」的判定（<see cref="QctekPlaybackWindow.FirstInHour"/>）。
/// </summary>
/// <remarks>
/// 這條規則同時決定 QCC 的 OPENSECOND 是回 <c>OK ft1 ft2</c> 還是 <c>FAIL</c>：判錯的
/// 症狀不是當機，而是「目錄有藍色方格、點下去永遠黑屏」，而且兩邊日誌乾淨——只有
/// 逐段比對索引段尾與檔案最後一格才看得出來。
/// </remarks>
public sealed class QctekPlaybackWindowTests
{
    /// <summary>2026-12-04 本地 12 時＝04:00Z（現場事件的那一小時）。</summary>
    private static readonly DateTime HourStart = TimeZoneInfo.ConvertTimeToUtc(
        new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Unspecified));

    [Fact]
    public void 索引段尾越過整點但內容在整點前播完的段不算這一小時()
    {
        // 現場實測（攝影機10，2026-12-04 04:00Z）：上一段 seg-035526980 的索引段尾是
        // 04:00:00.056（起點＋探測長度 273.075889），檔案最後一格卻是 03:59:59.989。
        // 只取「含蓋整點的那一段」就會拿到它，而 IntersectsHour 用實際內容判定後回
        // false ⇒ 整個小時被當成沒有錄影，該小時的 14 段 final 一段都播不到。
        var previous = new QctekPlaybackSegment(
            ChannelIndex: 8,
            StartUtc: HourStart.AddSeconds(-273.075889),
            FilePath: @"C:\recordings\seg-035526980.mp4",
            DurationSeconds: 273.075889,
            FrameTimes: [0, 273.009222]);
        var firstInHour = new QctekPlaybackSegment(
            ChannelIndex: 8,
            StartUtc: HourStart.AddSeconds(2.795),
            FilePath: @"C:\recordings\seg-040002795.mp4",
            DurationSeconds: 300.02195);

        var chosen = QctekPlaybackWindow.FirstInHour([previous, firstInHour], HourStart);

        Assert.Same(firstInHour, chosen);
    }

    [Fact]
    public void 整點前開錄而內容真的播過整點的段仍算這一小時()
    {
        // 不能把修正簡化成「起點早於整點就跳過」：現場有整點前 38.7 秒開錄、內容播到
        // 整點後 6 秒的段，跳過它等於把整點後的前幾秒畫面連同上一段一起丟掉
        // （QCC 的 SEEKFILE 落點早於 ft1 時，預捲會挑第一個符合的關鍵影格）。
        var previous = new QctekPlaybackSegment(
            ChannelIndex: 2,
            StartUtc: HourStart.AddSeconds(-38.725),
            FilePath: @"C:\recordings\seg-075922275.mp4",
            DurationSeconds: 300,
            FrameTimes: [0, 45.0]);

        var chosen = QctekPlaybackWindow.FirstInHour([previous], HourStart);

        Assert.Same(previous, chosen);
    }

    [Fact]
    public void 這一小時完全沒有錄影時回null()
    {
        // 前一段在整點前就播完、下一段是兩小時後：這一小時真的沒有錄影，必須回 null
        // （HandleOpenFile 據此回 FAIL）。回一段別小時的段會讓 QCC 收到 ft1 晚於 ft2
        // 的矛盾範圍，第一幀就關連線。
        var earlier = new QctekPlaybackSegment(
            ChannelIndex: 3,
            StartUtc: HourStart.AddMinutes(-10),
            FilePath: @"C:\recordings\seg-earlier.mp4",
            DurationSeconds: 60);
        var later = new QctekPlaybackSegment(
            ChannelIndex: 3,
            StartUtc: HourStart.AddHours(2),
            FilePath: @"C:\recordings\seg-later.mp4",
            DurationSeconds: 60);

        Assert.Null(QctekPlaybackWindow.FirstInHour([earlier, later], HourStart));
    }
}
