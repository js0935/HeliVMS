using HeliVMS.Qctek.Live;
using Xunit;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 開流前「要不要等 ffprobe 探測」的決策（<see cref="QctekLiveProbePlanner"/>）。
/// 探測是阻塞的（1–3 秒、多開一條攝影機 RTSP 工作階段），決策寫錯方向的症狀很安靜：
/// 每路多等 1–3 秒、多開一條工作階段，畫面完全正常——只有第一次開流的延遲看得出來。
/// </summary>
public class QctekLiveProbePlanTests
{
    [Fact]
    public void 快取還在效期時直接用快取不再探測()
    {
        var plan = QctekLiveProbePlanner.Resolve(hasFreshCachedProbe: true, listenEnabled: false);

        Assert.Equal(QctekLiveProbePlan.UseCached, plan);
    }

    [Fact]
    public void 開了收音又沒有快取時必須等探測()
    {
        // 沒音軌的來源掛 -map 0:a:0 會讓 ffmpeg 直接結束——整路連畫面都沒有，
        // 所以這 1–3 秒省不得。
        var plan = QctekLiveProbePlanner.Resolve(hasFreshCachedProbe: false, listenEnabled: true);

        Assert.Equal(QctekLiveProbePlan.BlockAndProbe, plan);
    }

    [Fact]
    public void 沒快取又沒開收音時不等探測先fail_open開流()
    {
        // 影像編碼可以 fail-open（remux 失敗會在 stderr 留下明確訊息，重試時用
        // 背景補進快取的 codec 改轉碼）；換到的是第一次開流不必每路多等 1–3 秒、
        // 不必每路多開一條探測工作階段。
        var plan = QctekLiveProbePlanner.Resolve(hasFreshCachedProbe: false, listenEnabled: false);

        Assert.Equal(QctekLiveProbePlan.FailOpenAndProbeLater, plan);
    }

    [Fact]
    public void 有快取時即使開了收音也不用再探測()
    {
        // 快取裡已有音訊答案：BlockAndProbe 會多花 1–3 秒與一條工作階段重問同一台攝影機。
        var plan = QctekLiveProbePlanner.Resolve(hasFreshCachedProbe: true, listenEnabled: true);

        Assert.Equal(QctekLiveProbePlan.UseCached, plan);
    }
}
