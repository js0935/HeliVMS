using HeliVMS.Recording;
using HeliVMS.Shared.Models;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// §29 服務端事件偵測的對象挑選：只有 Event 模式、啟用、有串流位址的頻道要解碼偵測；
/// 次流優先、沒有次流才退回主流。
/// </summary>
public class EventDetectionPlanTests
{
    private static ChannelInfo Channel(
        int id,
        RecordingMode mode = RecordingMode.Event,
        bool enabled = true,
        string main = "rtsp://127.0.0.1:8554/main",
        string sub = "rtsp://127.0.0.1:8554/sub") =>
        new()
        {
            Id = id,
            Name = $"ch{id}",
            RecordingMode = mode,
            Enabled = enabled,
            MainStreamUrl = main,
            SubStreamUrl = sub,
        };

    [Fact]
    public void 只有事件模式且啟用有串流位址的頻道需要偵測()
    {
        Assert.True(EventDetectionPlan.ShouldWatch(Channel(1)));
        Assert.False(EventDetectionPlan.ShouldWatch(Channel(2, mode: RecordingMode.Always)));
        Assert.False(EventDetectionPlan.ShouldWatch(Channel(3, mode: RecordingMode.Scheduled)));
        Assert.False(EventDetectionPlan.ShouldWatch(Channel(4, mode: RecordingMode.Manual)));
        Assert.False(EventDetectionPlan.ShouldWatch(Channel(5, enabled: false)));
        Assert.False(EventDetectionPlan.ShouldWatch(Channel(6, main: string.Empty, sub: string.Empty)));

        // 只有次流（沒有主流）也算有串流位址；只有主流也一樣。
        Assert.True(EventDetectionPlan.ShouldWatch(Channel(7, main: string.Empty)));
        Assert.True(EventDetectionPlan.ShouldWatch(Channel(8, sub: string.Empty)));
    }

    [Fact]
    public void 清單保持原順序且只留需要偵測的頻道()
    {
        var channels = new[]
        {
            Channel(3),
            Channel(1, mode: RecordingMode.Always),
            Channel(2),
            Channel(4, enabled: false),
        };

        var watch = EventDetectionPlan.ChannelsToWatch(channels);

        Assert.Equal([3, 2], watch.Select(c => c.Id));
    }

    [Fact]
    public void 偵測解碼次流優先沒有次流才退回主流()
    {
        Assert.Equal("rtsp://127.0.0.1:8554/sub", EventDetectionPlan.DecodeUrlOf(Channel(1)));
        Assert.Equal("rtsp://127.0.0.1:8554/main", EventDetectionPlan.DecodeUrlOf(Channel(1, sub: string.Empty)));
        Assert.Null(EventDetectionPlan.DecodeUrlOf(Channel(1, main: string.Empty, sub: string.Empty)));
    }
}
