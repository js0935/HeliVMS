using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §32 回放方向鍵步進：預設 10 秒、可設 1–600 秒（QCV8001 的 30 秒）；讀不懂一律回預設；
/// Ctrl（±60）與 Shift（±600）固定。
/// </summary>
public class PlaybackSeekStepsTests
{
    [Fact]
    public void 沒設定或讀不懂一律回預設十秒()
    {
        Assert.Equal(10, PlaybackSeekSteps.Resolve(null));
        Assert.Equal(10, PlaybackSeekSteps.Resolve(""));
        Assert.Equal(10, PlaybackSeekSteps.Resolve("   "));
        Assert.Equal(10, PlaybackSeekSteps.Resolve("abc"));
        Assert.Equal(10, PlaybackSeekSteps.Resolve("0"));
        Assert.Equal(10, PlaybackSeekSteps.Resolve("-5"));
        Assert.Equal(10, PlaybackSeekSteps.Resolve("601"));
    }

    [Fact]
    public void 合法值原樣採用且Ctrl與Shift固定()
    {
        Assert.Equal(30, PlaybackSeekSteps.Resolve("30"));
        Assert.Equal(15, PlaybackSeekSteps.Resolve(" 15 "));
        Assert.Equal(1, PlaybackSeekSteps.Resolve("1"));
        Assert.Equal(600, PlaybackSeekSteps.Resolve("600"));

        Assert.Equal(60, PlaybackSeekSteps.CtrlSeconds);
        Assert.Equal(600, PlaybackSeekSteps.ShiftSeconds);
        Assert.Equal("playback.step_seconds", PlaybackSeekSteps.SettingKey);
    }
}
