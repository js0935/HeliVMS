using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.App.Tests;

/// <summary>
/// 智慧牆拼接輸出的接線契約（2-3）：智慧牆視窗有「拼接輸出」入口，把版面鋪到每一面實體螢幕上。
/// </summary>
/// <remarks>
/// 幾何本身（方塊怎麼切給兩台螢幕、座標怎麼換算）在 <c>SmartwallSpliceTests</c> 與
/// <c>SmartwallSplicePlanTests</c> 逐塊釘住；這裡只釘「入口存在、走同一份 planner、關窗一起收」。
/// 桌面沒有 WPF 執行期測試環境，也沒有雙螢幕的 CI 機器。
/// </remarks>
public sealed class SmartwallSpliceWiringContractTests
{
    private const string WallXaml = "src/HeliVMS.App/SmartwallWindow.xaml";
    private const string WallCode = "src/HeliVMS.App/SmartwallWindow.xaml.cs";
    private const string Host = "src/HeliVMS.App/Services/SpliceWallHost.cs";
    private const string WindowXaml = "src/HeliVMS.App/SpliceWallWindow.xaml";
    private const string WindowCode = "src/HeliVMS.App/SpliceWallWindow.xaml.cs";

    [Fact]
    public void 智慧牆有拼接輸出按鈕且走SpliceWallHost()
    {
        var xaml = SourceContract.Read(WallXaml);
        Assert.Contains("x:Name=\"SpliceWallButton\"", xaml);
        Assert.Contains("Click=\"OnSpliceWallClicked\"", xaml);

        var code = SourceContract.Read(WallCode);
        var handler = SourceContract.BodyOf(code, "OnSpliceWallClicked");
        Assert.Contains("SpliceWallHost.OpenLayout(", handler);
        Assert.Contains("Smartwall.SpliceWallOpened", handler);
        Assert.Contains("Smartwall.SpliceWallEmpty", handler);

        // 關掉智慧牆時一起收掉拼接視窗，否則螢幕上留著沒有主人的牆。
        Assert.Contains("SpliceWallHost.CloseAll()", code);
        Assert.Contains("SpliceWallButton.Content", code);
    }

    /// <summary>
    /// 拼接輸出用實體螢幕的整面矩形（<c>Bounds</c>，不是扣除工作列的 <c>WorkingArea</c>），
    /// 並走 <c>SmartwallSplicePlan.Plan</c> 那一份換算。
    /// </summary>
    [Fact]
    public void 拼接輸出用整面螢幕矩形並走共用planner()
    {
        var host = SourceContract.Read(Host);

        Assert.Contains("SmartwallSplicePlan.Plan(", host);
        Assert.Contains("System.Windows.Forms.Screen.AllScreens", host);
        Assert.Contains("screen.Bounds", host);
        Assert.Contains("new SpliceWallWindow()", host);
        Assert.Contains("window.PlaceOn(", host);
        Assert.Contains("window.Render(", host);
    }

    /// <summary>拼接視窗是無邊框的，必須自帶關閉（✕ 與 Esc）。</summary>
    [Fact]
    public void 拼接視窗自帶關閉且逐塊放置()
    {
        var xaml = SourceContract.Read(WindowXaml);
        Assert.Contains("Click=\"OnCloseClicked\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"SpliceWallCloseButton\"", xaml);

        var code = SourceContract.Read(WindowCode);
        Assert.Contains("Key.Escape", code);
        Assert.Contains("Canvas.SetLeft(", code);
        Assert.Contains("Canvas.SetTop(", code);
        Assert.Contains("placement.Dest.", code);
    }

    /// <summary>拼接輸出的文案三語齊備。</summary>
    [Fact]
    public void 拼接輸出文案三語齊備()
    {
        string[] keys = ["Smartwall.SpliceWall", "Smartwall.SpliceWallOpened", "Smartwall.SpliceWallEmpty"];
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
