using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>§40 回放除錯的落後秒數後綴：正負號、兩位小數、非有限值當 0。</summary>
public class PlaybackDriftLabelTests
{
    [Fact]
    public void 落後秒數格式化成帶正負號的後綴()
    {
        Assert.Equal(" Δ+0.42s", PlaybackDriftLabel.Format(0.42));
        Assert.Equal(" Δ-1.05s", PlaybackDriftLabel.Format(-1.05));
        Assert.Equal(" Δ0.00s", PlaybackDriftLabel.Format(0));
        Assert.Equal(" Δ0.00s", PlaybackDriftLabel.Format(double.NaN));
        Assert.Equal("playback.debug_drift", PlaybackDriftLabel.SettingKey);
    }
}
