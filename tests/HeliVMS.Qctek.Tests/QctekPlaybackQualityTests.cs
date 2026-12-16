using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// QCC 遠端回放的輸出高度設定（<c>qctek.playback_max_height</c>）。
/// </summary>
/// <remarks>
/// <para>
/// 這個設定值決定 QCC 每一格要解多大的畫面：360（預設）＝640×360，十格同時播放
/// 每輪 35 ms；1080p 直送每輪 287 ms＝3.5 幀/秒（2026-12-16 現場實測 2.8 幀/秒、
/// 每 10 秒卡 45 秒）。寫壞的值不能悄悄變成 0（原畫質）——那等於回到卡頓。
/// </para>
/// </remarks>
public sealed class QctekPlaybackQualityTests
{
    [Fact]
    public void 沒設定時預設縮小到288()
    {
        Assert.Equal(288, QctekPlaybackQuality.DefaultMaxHeight);
        Assert.Equal(288, QctekPlaybackQuality.ResolveMaxHeight(null));
        Assert.Equal(288, QctekPlaybackQuality.ResolveMaxHeight(""));
        Assert.Equal(288, QctekPlaybackQuality.ResolveMaxHeight("   "));
        Assert.Equal("qctek.playback_max_height", QctekPlaybackQuality.MaxHeightKey);
    }

    [Fact]
    public void 設定值可以關掉縮小或改成其他高度()
    {
        Assert.Equal(0, QctekPlaybackQuality.ResolveMaxHeight("0"));
        Assert.Equal(480, QctekPlaybackQuality.ResolveMaxHeight("480"));
        Assert.Equal(720, QctekPlaybackQuality.ResolveMaxHeight(" 720 "));
    }

    [Fact]
    public void 看不懂或負數的設定值退回預設而不是原畫質()
    {
        // 退回 0 會讓「打錯字」變成「QCC 又開始卡」——那是同一個症狀、更難查。
        foreach (var raw in new[] { "-1", "abc", "360px", "99999999999999999999", "3.5" })
        {
            Assert.Equal(QctekPlaybackQuality.DefaultMaxHeight, QctekPlaybackQuality.ResolveMaxHeight(raw));
        }
    }
}
