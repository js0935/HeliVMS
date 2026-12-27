using HeliVMS.Media;

namespace HeliVMS.Media.Tests;

/// <summary>
/// 探測器在「執行檔不存在／無法啟動」時的守門（§221）。
///
/// <para>
/// 這四支（<see cref="FfmpegHwAccel"/>、<see cref="FrameTimestamps"/>、
/// <see cref="MediaDurationProbe"/>、<see cref="SnapshotGrabber"/>）都是「有就用、沒有就退回」
/// 的最佳化路徑：精簡安裝沒有 ffmpeg、防毒把執行檔擋掉、路徑設錯——一律要回空值／空集合，
/// 只有取影（單發截圖，本身就是 ffmpeg 呼叫）才允許把例外往上丟。這些分支過去從沒被走到，
/// 而它們壞掉的症狀是「整台機器一開監看就掛」而不是一行清楚的錯誤。
/// </para>
/// <para>全部用不存在的執行檔路徑，因此不依賴本機有沒有裝 ffmpeg。</para>
/// </summary>
public sealed class MediaProbeFailureTests
{
    /// <summary>刻意不存在的執行檔名稱（不帶目錄，Windows 會在 PATH 上找不到）。</summary>
    private const string MissingExe = "helivms-no-such-ffmpeg-or-ffprobe.exe";

    [Fact]
    public void 加速探測在執行檔不存在時回空集合而不是拋例外()
    {
        var accelerations = FfmpegHwAccel.Probe(MissingExe, TimeSpan.FromSeconds(5));

        Assert.Empty(accelerations);
    }

    [Fact]
    public void 加速探測快取對不存在的執行檔也只回空集合()
    {
        var first = FfmpegHwAccel.ProbeCached(MissingExe, TimeSpan.FromSeconds(5));
        var second = FfmpegHwAccel.ProbeCached(MissingExe, TimeSpan.FromSeconds(5));

        Assert.Empty(first);
        Assert.Empty(second);
    }

    [Fact]
    public void 影格時間戳探測在ffprobe不存在時回空清單()
    {
        var times = FrameTimestamps.Read("helivms-never-existed.mp4", ffprobePath: MissingExe);

        Assert.Empty(times);
    }

    [Fact]
    public void 長度探測在ffprobe不存在時回空值()
    {
        var seconds = MediaDurationProbe.ProbeSeconds("helivms-never-existed.mp4", ffprobePath: MissingExe);

        Assert.Null(seconds);
    }

    /// <summary>
    /// 取影是排程截圖，抓不到就該讓排程任務記一筆失敗；但**不能留下半張圖**，
    /// 否則下一次任務會以為「已經有截圖了」。
    /// </summary>
    [Fact]
    public void 取影在ffmpeg不存在時直接丟例外且不留下輸出檔()
    {
        var output = Path.Combine(Path.GetTempPath(), $"helivms-snap-{Guid.NewGuid():N}.jpg");

        try
        {
            Assert.ThrowsAny<Exception>(() => SnapshotGrabber.Grab(
                "rtsp://203.0.113.1:554/live",
                output,
                ffmpegPath: MissingExe));

            Assert.False(File.Exists(output));
        }
        finally
        {
            if (File.Exists(output))
            {
                File.Delete(output);
            }
        }
    }
}
