using HeliVMS.Qctek.Live;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 回放通道 1× pacing（<see cref="QctekPlaybackPacer"/>）的純函式守門：
/// 初始領先、之後依影格錄影時刻放行、落後不補等、大跳躍上限與重錨。
/// </summary>
/// <remarks>
/// 現場（2026-12-17）：縮小轉碼拿掉 <c>-re</c> 後 QCC 單路回放 172–224 幀/秒
/// （內容約 20× 快轉）。這些規則錯了在畫面上只像「有點頓」或「跳一段」，
/// 必須用確定的毫秒數釘住。
/// </remarks>
public sealed class QctekPlaybackPacerTests
{
    private static readonly DateTime Wall0 = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Frame0 = new(2026, 12, 17, 11, 0, 0, DateTimeKind.Utc);

    private static QctekPlaybackPaceAnchor Anchor() => new(Wall0, Frame0);

    [Fact]
    public void 初始領先三秒內的影格立即放行且第一格建立錨點()
    {
        // 第一格還沒有錨點：用「現在牆鐘＋這一格錄影時刻」建立，該格不必等。
        var first = QctekPlaybackPacer.Decide(Frame0, Wall0, anchor: null);
        Assert.Equal(0, first.WaitMs);
        Assert.Equal(new QctekPlaybackPaceAnchor(Wall0, Frame0), first.Anchor);

        // 同一輪 1 秒、2 秒、3 秒後的影格都還在 3 秒領先內：牆鐘沒動也立即放行，
        // 讓 QCC 的 48 格預緩衝池一次填滿。
        Assert.Equal(0, QctekPlaybackPacer.Decide(Frame0.AddSeconds(1), Wall0, first.Anchor).WaitMs);
        Assert.Equal(0, QctekPlaybackPacer.Decide(Frame0.AddSeconds(2), Wall0, first.Anchor).WaitMs);
        Assert.Equal(0, QctekPlaybackPacer.Decide(Frame0.AddSeconds(3), Wall0, first.Anchor).WaitMs);
    }

    [Fact]
    public void 超過初始領先後依影格與錨點的時刻差放行()
    {
        var anchor = Anchor();
        // 4 秒處的影格：到期＝錨點牆鐘 + 4 秒 − 3 秒領先 = 牆鐘 + 1 秒。
        var at4 = QctekPlaybackPacer.Decide(Frame0.AddSeconds(4), Wall0, anchor);
        Assert.Equal(1000, at4.WaitMs);
        Assert.Equal(anchor, at4.Anchor);

        // 錄影時刻 12.5fps 不整齊也照實際時刻差（不是名目 fps）。
        var at4500 = QctekPlaybackPacer.Decide(Frame0.AddSeconds(4.5), Wall0, anchor);
        Assert.Equal(1500, at4500.WaitMs);
    }

    [Fact]
    public void 等待毫秒向上取整不會少睡()
    {
        var anchor = Anchor();
        // 到期差 1001.5 ms → 等 1002 ms，少睡 1 ms 會讓下一輪再算一次白多迴圈。
        var decision = QctekPlaybackPacer.Decide(
            Frame0.AddMilliseconds(4001.5), Wall0, anchor);
        Assert.Equal(1002, decision.WaitMs);
    }

    [Fact]
    public void 牆鐘已晚於到期時刻時不再補等()
    {
        var anchor = Anchor();
        // 4 秒處的影格到期是 Wall0+1s；現在已經 Wall0+2s：慢了一拍就直接送，不補等。
        var late = QctekPlaybackPacer.Decide(Frame0.AddSeconds(4), Wall0.AddSeconds(2), anchor);
        Assert.Equal(0, late.WaitMs);
        Assert.Equal(anchor, late.Anchor);
    }

    [Fact]
    public void 大跳躍最多等上限五秒並重新錨定讓後續恢復一倍速()
    {
        var anchor = Anchor();
        // 攝影機停頓 60 秒：照公式要等 57 秒；上限 5 秒，等完這一格就送。
        var jumped = QctekPlaybackPacer.Decide(Frame0.AddSeconds(60), Wall0, anchor);
        Assert.Equal(QctekPlaybackPacer.DefaultMaxWaitMs, jumped.WaitMs);
        Assert.Equal(5000, jumped.WaitMs);
        Assert.NotEqual(anchor, jumped.Anchor);

        // 等滿 5 秒後（牆鐘走到 Wall0+5s），下一格只晚 0.25 秒：
        // 重錨後應恢復 250 ms 的一倍速，而不是因牆鐘仍落後而連環全送或再等 5 秒。
        var next = QctekPlaybackPacer.Decide(
            Frame0.AddSeconds(60.25), Wall0.AddSeconds(5), jumped.Anchor);
        Assert.Equal(250, next.WaitMs);
        Assert.Equal(jumped.Anchor, next.Anchor);
    }

    [Fact]
    public void 重複或倒退的影格時刻不會等待()
    {
        var anchor = Anchor();
        // Monotonic 已保證送出時戳嚴格遞增；即使這裡收到重複／倒退的時刻，
        // 算出的到期時刻在過去，一律 0 等待，不把連線掛住。
        Assert.Equal(0, QctekPlaybackPacer.Decide(Frame0, Wall0, anchor).WaitMs);
        Assert.Equal(0, QctekPlaybackPacer.Decide(Frame0.AddSeconds(-1), Wall0, anchor).WaitMs);
    }
}
