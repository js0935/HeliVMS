using HeliVMS.Media;

namespace HeliVMS.Media.Tests;

/// <summary>
/// §31 解封裝緩衝上限（<c>decode.live_max_delay_ms</c> → ffmpeg <c>-max_delay</c>）：
/// 0＝不帶（與原本逐字相同）；&gt;0 時帶在 <c>-i</c> 之前、單位是微秒。
/// </summary>
public class LiveBufferDelayTests
{
    private static string? ValueAfter(IReadOnlyList<string> args, string flag)
    {
        var index = args.ToList().IndexOf(flag);
        return index >= 0 && index + 1 < args.Count ? args[index + 1] : null;
    }

    [Fact]
    public void 沒有設定緩衝上限時參數與原本相同()
    {
        var baseline = RtspClient.BuildDecodeArguments("rtsp://cam/live");
        var explicitZero = RtspClient.BuildDecodeArguments("rtsp://cam/live", maxDelayMs: 0);

        Assert.Equal(baseline, explicitZero);
        Assert.DoesNotContain("-max_delay", baseline);
    }

    [Fact]
    public void 設了緩衝上限時帶在輸入之前且換算成微秒()
    {
        var args = RtspClient.BuildDecodeArguments("rtsp://cam/live", maxDelayMs: 200);

        Assert.Equal("200000", ValueAfter(args, "-max_delay"));
        Assert.True(args.ToList().IndexOf("-max_delay") < args.ToList().IndexOf("-i"));
        Assert.Equal("rtsp://cam/live", ValueAfter(args, "-i"));
    }
}
