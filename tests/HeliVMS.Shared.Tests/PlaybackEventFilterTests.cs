using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §22 回放事件清單的類型過濾（純函式）：全部＝不過濾、只看某一種、選項去重排序、
/// 換日後選的類型不在當天就退回全部。
/// </summary>
public sealed class PlaybackEventFilterTests
{
    [Fact]
    public void 空白過濾代表全部事件()
    {
        var events = new[] { "motion", "ai_person", "motion" };

        Assert.True(PlaybackEventFilter.Matches(null, "motion"));
        Assert.True(PlaybackEventFilter.Matches(string.Empty, "anything"));
        Assert.True(PlaybackEventFilter.Matches("  ", "anything"));
        Assert.Equal(events, PlaybackEventFilter.Apply(events, null, e => e));
    }

    [Fact]
    public void 只留下指定類型的事件並保持原順序()
    {
        var events = new[] { "motion", "ai_person", "motion", "tamper" };

        var visible = PlaybackEventFilter.Apply(events, "motion", e => e);

        Assert.Equal(["motion", "motion"], visible);
        Assert.True(PlaybackEventFilter.Matches("MOTION", "motion"));
        Assert.Empty(PlaybackEventFilter.Apply(events, "io_input", e => e));
    }

    [Fact]
    public void 選項去重去空白並依字母序()
    {
        var choices = PlaybackEventFilter.TypeChoices(["tamper", "motion", " ", null, "Motion", "ai_person"]);

        Assert.Equal(["ai_person", "motion", "tamper"], choices);
    }

    [Fact]
    public void 換日後當天沒有的類型會退回全部()
    {
        Assert.Equal("motion", PlaybackEventFilter.KeepFilter("motion", ["ai_person", "motion"]));
        Assert.Null(PlaybackEventFilter.KeepFilter("motion", ["ai_person"]));
        Assert.Null(PlaybackEventFilter.KeepFilter(null, ["motion"]));
        Assert.Null(PlaybackEventFilter.KeepFilter("  ", ["motion"]));
    }
}
