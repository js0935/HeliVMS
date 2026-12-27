using HeliVMS.Recording;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 一段錄影的封包時刻只有一份探測結果：影格時刻與關鍵影格必須出自同一道 ffprobe。
/// </summary>
/// <remarks>
/// 為什麼要釘住「同一份」而不是只各自驗內容：QCC 多分割回放一次開 12 路時，每一路都會
/// 同時要這兩份表；兩份表若各掃一次檔案，就是 24 個 ffprobe 讀整檔（實測開放延遲 6.7 秒）。
/// 掃出來的兩份表更不可以對不起來——<c>QctekFrameAnchor</c> 是拿關鍵影格的**時刻**去影格
/// 時刻表裡找索引，兩份不同次探測的結果只要差一列，跳轉後的第一格就不是關鍵影格，
/// QCC 收到 FRAM 仍黑畫面且兩邊日誌乾淨。
/// </remarks>
[Collection(RecordingIoCollection.Name)]
public sealed class SegmentPacketTimesTests
{
    [Fact]
    public void 同一份輸出同時給出影格時刻與關鍵影格()
    {
        var stdout =
            "0.000000,6334,K__\n" +
            "0.041000,110628,___\n" +
            "0.082000,120000,___\n" +
            "2.000000,8192,K__\n";

        var times = SegmentPacketTimes.Parse(stdout);

        Assert.Equal([0.0, 0.041, 0.082, 2.0], times.FrameTimes.ToArray());
        Assert.Equal([0.0, 2.0], times.KeyframeTimes.ToArray());
        Assert.Equal([6334, 8192], times.Keyframes.Select(k => k.MoofOffset).ToArray());
    }

    /// <summary>
    /// 舊版 ffprobe 的欄序是 <c>pts_time,flags,pos</c>：判別只有
    /// <see cref="KeyframeProbe.TryReadPacketColumns(string, string, out long, out string)"/> 一份，
    /// 這裡若另寫一份，兩邊遲早對「哪一列是關鍵影格」有不同答案。
    /// </summary>
    [Fact]
    public void 舊版欄序的關鍵影格也認得()
    {
        var stdout = "1.000000,K__,1024\n1.500000,___,2048\n";

        var times = SegmentPacketTimes.Parse(stdout);

        Assert.Equal([1.0, 1.5], times.FrameTimes.ToArray());
        Assert.Equal([1.0], times.KeyframeTimes.ToArray());
        Assert.Equal(1024, times.Keyframes[0].MoofOffset);
    }

    /// <summary>
    /// 影格時刻保留負值（B 影格或 edit list 會讓解碼順序的第一格在時間原點之前），
    /// 但關鍵影格表只收非負時刻——那是索引的既有口徑，負值寫進
    /// <c>segment_keyframes</c> 會讓時間軸畫到段外。
    /// </summary>
    [Fact]
    public void 負的影格時刻保留但關鍵影格不收()
    {
        var stdout = "-0.033000,512,K__\n0.000000,1024,K__\n";

        var times = SegmentPacketTimes.Parse(stdout);

        Assert.Equal([-0.033, 0.0], times.FrameTimes.ToArray());
        Assert.Equal([0.0], times.KeyframeTimes.ToArray());
    }

    [Fact]
    public void 無法解析的列靜默跳過()
    {
        var stdout = "N/A,N/A,___\n0.5,256,K__\nBROKEN_LINE\n\n";

        var times = SegmentPacketTimes.Parse(stdout);

        Assert.Equal([0.5], times.FrameTimes.ToArray());
        Assert.Single(times.Keyframes);
    }

    [Fact]
    public void 空輸出回空的兩份表()
    {
        Assert.Empty(SegmentPacketTimes.Parse(string.Empty).FrameTimes);
        Assert.Empty(SegmentPacketTimes.Parse("\n\n").Keyframes);
        Assert.Empty(SegmentPacketTimes.For(
            Path.Combine(Path.GetTempPath(), "helivms-not-a-segment-" + Guid.NewGuid().ToString("N") + ".mp4")).FrameTimes);
    }

    /// <summary>
    /// 「只探測一次」是可觀測的：同一個檔案兩次要求必須拿到同一個結果物件，
    /// 否則 QCC 的 12 路就是 24 個 ffprobe（或更多）。
    /// </summary>
    [SkippableFact]
    public void 同一份檔案只探測一次()
    {
        Skip.IfNot(
            RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available,
            "ffmpeg/libx264 不在 PATH 上，略過真實探測。");

        var first = SegmentPacketTimes.For(PlaybackClipFixture.Path);
        var second = SegmentPacketTimes.For(PlaybackClipFixture.Path);

        Assert.Same(first, second);

        // 兩個公開入口都必須是同一份結果的兩個視圖；各自再探測一次就會回到
        // 「12 路 = 24 個 ffprobe」的開放延遲。
        Assert.Same(first.FrameTimes, PlaybackSession.FrameTimes(PlaybackClipFixture.Path));
        Assert.Same(first.KeyframeTimes, PlaybackSession.KeyframeTimes(PlaybackClipFixture.Path));
    }

    /// <summary>
    /// 真實 ffprobe 的端到端驗收：兩份表出自同一次掃描，關鍵影格的時刻一定能在影格表裡
    /// 找到（<c>QctekFrameAnchor</c> 就是這樣定位第一格的）。
    /// </summary>
    [SkippableFact]
    public void 真實探測的關鍵影格時刻都在影格表裡()
    {
        Skip.IfNot(
            RecordingVideoProbe.FfmpegAvailable && RecordingVideoProbe.Libx264Available,
            "ffmpeg/libx264 不在 PATH 上，略過真實探測。");

        var times = SegmentPacketTimes.For(PlaybackClipFixture.Path);

        Assert.InRange(
            times.FrameTimes.Count,
            PlaybackClipFixture.ExpectedFrames - 5,
            PlaybackClipFixture.ExpectedFrames + 5);
        Assert.NotEmpty(times.Keyframes);
        Assert.True(times.Keyframes[0].TimeSec < 0.5, $"第一個關鍵影格在 {times.Keyframes[0].TimeSec:0.###}s，不是段首。");
        Assert.All(times.Keyframes, row => Assert.Contains(row.TimeSec, times.FrameTimes));
    }

    /// <summary>
    /// ffprobe 不在（精簡安裝、被防毒擋掉）時要回空結果而不是丟例外：這是回放的最佳化路徑，
    /// 探測失敗只該讓時間軸退回舊口徑，不該讓回放開不起來（§227）。
    /// </summary>
    [Fact]
    public void ffprobe不存在時回空結果而不是丟例外()
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-spt-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(path, [0, 1, 2, 3]);
        try
        {
            var result = SegmentPacketTimes.Read(path, ffprobePath: "helivms-no-such-ffprobe.exe");

            Assert.Empty(result.FrameTimes);
            Assert.Empty(result.Keyframes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>檔案根本不存在時也不必白跑一個 ffprobe。</summary>
    [Fact]
    public void 檔案不存在時回空結果()
    {
        var result = SegmentPacketTimes.Read(
            Path.Combine(Path.GetTempPath(), $"helivms-spt-missing-{Guid.NewGuid():N}.mp4"),
            ffprobePath: "helivms-no-such-ffprobe.exe");

        Assert.Empty(result.FrameTimes);
        Assert.Empty(result.Keyframes);
    }

}
