using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §33 次畫面 OSD 更新節拍：2–4 格每張影格都更新（與主畫面同節奏）、9 格以上 250ms 節流、
/// 文字沒變就不寫。
/// </summary>
public class PlaybackPaneOsdTests
{
    [Fact]
    public void 四格以內每張影格都更新()
    {
        Assert.Equal(TimeSpan.Zero, PlaybackPaneOsd.IntervalFor(1));
        Assert.Equal(TimeSpan.Zero, PlaybackPaneOsd.IntervalFor(4));

        Assert.True(PlaybackPaneOsd.ShouldUpdate(2, TimeSpan.Zero, textChanged: true));
        Assert.True(PlaybackPaneOsd.ShouldUpdate(4, TimeSpan.FromMilliseconds(1), textChanged: true));
    }

    [Fact]
    public void 九格以上維持兩百五十毫秒節流()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(250), PlaybackPaneOsd.IntervalFor(9));
        Assert.Equal(TimeSpan.FromMilliseconds(250), PlaybackPaneOsd.IntervalFor(64));

        Assert.False(PlaybackPaneOsd.ShouldUpdate(9, TimeSpan.FromMilliseconds(100), textChanged: true));
        Assert.True(PlaybackPaneOsd.ShouldUpdate(9, TimeSpan.FromMilliseconds(250), textChanged: true));
    }

    [Fact]
    public void 文字沒變就不寫()
    {
        Assert.False(PlaybackPaneOsd.ShouldUpdate(2, TimeSpan.FromSeconds(5), textChanged: false));
        Assert.False(PlaybackPaneOsd.ShouldUpdate(64, TimeSpan.FromSeconds(5), textChanged: false));
    }
}
