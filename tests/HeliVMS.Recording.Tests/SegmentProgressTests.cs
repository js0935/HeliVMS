using HeliVMS.Recording;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// ffmpeg <c>-progress</c> 的解析（<see cref="SegmentProgress"/>）。
///
/// <para>
/// 這一支純函式是「段的真正起點」的唯一定義：它只要讀錯一行，整條錄影的時間軸就再也不會被
/// 錨定——而錯的方式是安靜的（起點退回 ffmpeg 啟動時刻，畫面完全正常，只是每一段都早幾秒）。
/// 因此每一種出現在 <c>-progress</c> 輸出裡的形狀都在這裡釘住。
/// </para>
/// </summary>
public sealed class SegmentProgressTests
{
    /// <summary>正常的進度區塊：<c>out_time_us</c> 是 muxer 自己的內容時鐘。</summary>
    [Fact]
    public void 微秒欄位換算成秒()
    {
        Assert.True(SegmentProgress.TryReadElapsedSeconds("out_time_us=546000", out var seconds));
        Assert.Equal(0.546, seconds, 6);
    }

    /// <summary>
    /// 舊版 ffmpeg 沒有 <c>out_time_us</c>，只有 <c>out_time=HH:MM:SS.ffffff</c>；
    /// 少了這條後備，那些機器上的段永遠不會被錨定。
    /// </summary>
    [Fact]
    public void 舊版的時間欄位也能換算()
    {
        Assert.True(SegmentProgress.TryReadElapsedSeconds("out_time=00:00:01.146000", out var seconds));
        Assert.Equal(1.146, seconds, 6);
    }

    /// <summary>
    /// 行程剛啟動時這兩個欄位都是零／<c>N/A</c>，代表「還沒有任何封包」——把它們當成起點，
    /// 錨定就會落在連線之前，等於沒有修。
    /// </summary>
    [Theory]
    [InlineData("out_time_us=0")]
    [InlineData("out_time_us=-1")]
    [InlineData("out_time_us=N/A")]
    [InlineData("out_time=00:00:00.000000")]
    [InlineData("out_time=N/A")]
    [InlineData("frame=0")]
    [InlineData("frame=12")]
    [InlineData("bitrate=   0.4kbits/s")]
    [InlineData("progress=continue")]
    [InlineData("")]
    [InlineData(null)]
    public void 沒有內容時不算第一張影格(string? line)
        => Assert.False(SegmentProgress.TryReadElapsedSeconds(line, out _));

    /// <summary>
    /// <c>out_time_ms</c> 在 ffmpeg 裡其實是<b>微秒</b>（長年的相容性問題）。認了它就會
    /// 把起點往前推一千倍，整段錄影的時間軸瞬間跑到幾百秒之前。
    /// </summary>
    [Fact]
    public void 毫秒欄位不被採用()
    {
        Assert.False(SegmentProgress.TryReadElapsedSeconds("out_time_ms=546000", out var seconds));
        Assert.Equal(0d, seconds);
    }

    /// <summary>
    /// 同一行前後有空白（ffmpeg 的 <c>speed=</c> 會對齊補空白），仍要讀得懂；
    /// 讀不懂的欄位必須回 false 而不是擲例外——它在讀取迴圈裡，例外會讓整段錄影失敗。
    /// </summary>
    [Fact]
    public void 前後空白與看不懂的內容都不會擲例外()
    {
        Assert.True(SegmentProgress.TryReadElapsedSeconds("  out_time_us=2000000  ", out var seconds));
        Assert.Equal(2d, seconds, 6);

        Assert.False(SegmentProgress.TryReadElapsedSeconds("out_time_us=abc", out _));
        Assert.False(SegmentProgress.TryReadElapsedSeconds("out_time_us=", out _));
        Assert.False(SegmentProgress.TryReadElapsedSeconds("out_time=xx:yy", out _));
    }
}
