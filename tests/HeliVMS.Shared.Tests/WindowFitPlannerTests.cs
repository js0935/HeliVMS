using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 視窗尺寸夾進工作區（<see cref="WindowFitPlanner"/>）。
///
/// <para>
/// 每一條都對應一個現場會看到的形狀：高 DPI 小螢幕上寫死的 1280×820 超出 1128×704 工作區、
/// 更小的工作區被 MinWidth／MinHeight 撐開、指定位置在右下或左上越界，以及工作區尚未就緒時
/// 不能算出 NaN。桌面端沒有 WPF 執行期測試，所以決策放在純函式裡以行為測試釘住。
/// </para>
/// </summary>
public sealed class WindowFitPlannerTests
{
    private static WindowFitResult Fit(
        double workWidth,
        double workHeight,
        double width,
        double height,
        double minWidth = 0,
        double minHeight = 0,
        double left = double.NaN,
        double top = double.NaN,
        bool center = false,
        double workLeft = 0,
        double workTop = 0)
        => WindowFitPlanner.Fit(
            workLeft,
            workTop,
            workWidth,
            workHeight,
            new WindowFitRequest(width, height, minWidth, minHeight, left, top, center));

    /// <summary>
    /// 現場的 1128×704 工作區（2256×1504、200% 縮放）遇上 1280×820：兩軸都要縮到工作區，
    /// 位置回到工作區原點，標題列與右上關閉鈕才不會被推到畫面外。
    /// </summary>
    [Fact]
    public void 視窗比工作區大時會被夾進工作區並置中()
    {
        var fitted = Fit(1128, 704, 1280, 820, 1080, 640, center: true);

        Assert.Equal(1128, fitted.Width, 3);
        Assert.Equal(704, fitted.Height, 3);
        Assert.Equal(1080, fitted.MinWidth, 3);
        Assert.Equal(640, fitted.MinHeight, 3);
        Assert.Equal(0, fitted.Left, 3);
        Assert.Equal(0, fitted.Top, 3);
    }

    /// <summary>大螢幕上維持原尺寸並置中，不因為有夾限邏輯就任意縮小。</summary>
    [Fact]
    public void 視窗小於工作區時維持原尺寸並置中()
    {
        var fitted = Fit(1920, 1040, 1280, 820, 1080, 640, center: true);

        Assert.Equal(1280, fitted.Width, 3);
        Assert.Equal(820, fitted.Height, 3);
        Assert.Equal(320, fitted.Left, 3);
        Assert.Equal(110, fitted.Top, 3);
    }

    /// <summary>
    /// 工作區比原本的最小尺寸還小：只夾 Width 還不夠，MinWidth／MinHeight 也要一起縮到
    /// 工作面大小，否則 WPF 會照 Min 把視窗再撐出去。
    /// </summary>
    [Fact]
    public void 工作區比最小尺寸還小時最小尺寸會跟著縮小()
    {
        var fitted = Fit(800, 500, 1280, 820, 1080, 640, center: true);

        Assert.Equal(800, fitted.MinWidth, 3);
        Assert.Equal(500, fitted.MinHeight, 3);
        Assert.Equal(800, fitted.Width, 3);
        Assert.Equal(500, fitted.Height, 3);
        Assert.Equal(0, fitted.Left, 3);
        Assert.Equal(0, fitted.Top, 3);
    }

    /// <summary>要求的尺寸小於最小尺寸時要抬回最小尺寸，不能開出比允許更小的窗。</summary>
    [Fact]
    public void 要求的尺寸小於最小尺寸時會抬回最小尺寸()
    {
        var fitted = Fit(1920, 1040, 500, 300, 1080, 640, center: true);

        Assert.Equal(1080, fitted.Width, 3);
        Assert.Equal(640, fitted.Height, 3);
        Assert.Equal(420, fitted.Left, 3);
        Assert.Equal(200, fitted.Top, 3);
    }

    /// <summary>指定位置超出右邊或下邊時往左上移回工作區內，尺寸不變。</summary>
    [Fact]
    public void 指定位置在右下角越界時會移回工作區內()
    {
        var fitted = Fit(1128, 704, 500, 400, left: 1000, top: 600);

        Assert.Equal(500, fitted.Width, 3);
        Assert.Equal(400, fitted.Height, 3);
        Assert.Equal(628, fitted.Left, 3);
        Assert.Equal(304, fitted.Top, 3);
    }

    /// <summary>指定位置在左上角越界（負座標）時夾回工作區左上緣，非零原點也一樣。</summary>
    [Fact]
    public void 指定位置在左上角越界時會夾回工作區左上緣()
    {
        var fitted = Fit(1000, 700, 500, 400, left: 20, top: 10, workLeft: 100, workTop: 50);

        Assert.Equal(100, fitted.Left, 3);
        Assert.Equal(50, fitted.Top, 3);
    }

    /// <summary>工作區原點不是 (0,0)（副螢幕或系統列在上方）時，置中要加回工作區原點。</summary>
    [Fact]
    public void 非零原點的工作區會以工作區原點置中()
    {
        var fitted = Fit(1920, 1040, 1280, 820, 1080, 640, center: true, workLeft: 1920, workTop: 40);

        Assert.Equal(2240, fitted.Left, 3);
        Assert.Equal(150, fitted.Top, 3);
    }

    /// <summary>
    /// 視窗尚未顯示時 Left／Top 可能是 NaN（或系統回報無限大）：這時候不能把 NaN 當座標
    /// 夾進 Math.Clamp，而是直接置中。
    /// </summary>
    [Fact]
    public void 位置不是有限值時會改為在工作區置中()
    {
        var nan = Fit(1128, 704, 800, 600, left: double.NaN, top: double.NaN);
        var infinite = Fit(1128, 704, 800, 600, left: double.NegativeInfinity, top: double.PositiveInfinity);

        foreach (var fitted in new[] { nan, infinite })
        {
            Assert.Equal(800, fitted.Width, 3);
            Assert.Equal(600, fitted.Height, 3);
            Assert.Equal(164, fitted.Left, 3);
            Assert.Equal(52, fitted.Top, 3);
        }
    }

    /// <summary>
    /// 工作區無效（螢幕尚未就緒或遠端工作階段回報 0）：維持原值退回，不產生 NaN／負數，
    /// 讓呼叫端至少還能照原本的方式開窗。
    /// </summary>
    [Fact]
    public void 工作區無效時會維持原始尺寸與位置()
    {
        var zero = Fit(0, 704, 1280, 820, 1080, 640, left: 50, top: 60, center: true);
        var notFinite = Fit(double.NaN, 704, 1280, 820, 1080, 640, left: 50, top: 60, center: true);

        foreach (var fitted in new[] { zero, notFinite })
        {
            Assert.Equal(1280, fitted.Width, 3);
            Assert.Equal(820, fitted.Height, 3);
            Assert.Equal(1080, fitted.MinWidth, 3);
            Assert.Equal(640, fitted.MinHeight, 3);
            Assert.Equal(50, fitted.Left, 3);
            Assert.Equal(60, fitted.Top, 3);
        }
    }
}
