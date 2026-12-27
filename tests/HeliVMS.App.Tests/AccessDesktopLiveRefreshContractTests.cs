namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面門禁頁自動刷新（§195）：門禁頁可見時每 10 秒重算總覽與互鎖狀態欄，離開頁面與關窗停掉；
/// 刷新只動唯讀狀態，不重讀編輯區（避免洗掉操作員正在選／輸入的內容）。
/// </summary>
public sealed class AccessDesktopLiveRefreshContractTests
{
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void 門禁頁可見時啟動十秒節拍離開頁面與關窗停掉()
    {
        var code = SourceContract.Read(Code);
        Assert.Contains("private readonly System.Windows.Threading.DispatcherTimer _accessLiveTimer = new();", code);
        Assert.Contains("_accessLiveTimer.Interval = TimeSpan.FromSeconds(10);", code);
        Assert.Contains("_accessLiveTimer.Tick += OnAccessLiveTimerTick;", code);

        var nav = SourceContract.BodyOf(code, "OnNavChanged");
        Assert.Contains("_accessLiveTimer.Start();", nav);
        Assert.Contains("_accessLiveTimer.Stop();", nav);
        // 只有門禁頁可見的分支才啟動。
        Assert.Contains("if (PageAccess.Visibility == Visibility.Visible)", nav);

        var closed = SourceContract.BodyOf(code, "OnClosed");
        Assert.Contains("_accessLiveTimer.Stop();", closed);
        Assert.Contains("_ioStateTimer.Stop();", closed);
    }

    [Fact]
    public void 節拍只重算總覽與互鎖狀態列不動編輯區()
    {
        var code = SourceContract.Read(Code);

        var tick = SourceContract.BodyOf(code, "OnAccessLiveTimerTick");
        Assert.False(string.IsNullOrEmpty(tick));
        Assert.Contains("if (PageAccess.Visibility != Visibility.Visible)", tick);
        Assert.Contains("_accessLiveTimer.Stop();", tick);
        Assert.Contains("RefreshAccessLiveState();", tick);

        var refresh = SourceContract.BodyOf(code, "RefreshAccessLiveState");
        Assert.False(string.IsNullOrEmpty(refresh));
        Assert.Contains("ReloadAccessOverview();", refresh);
        Assert.Contains("AccessInterlockList.ItemsSource = BuildAccessInterlockRows();", refresh);
        Assert.DoesNotContain("ReloadAccessCardPage", refresh);
        Assert.DoesNotContain("AccessInterlockGroupCombo", refresh);
        Assert.DoesNotContain("AccessInterlockDoorCombo", refresh);

        var rows = SourceContract.BodyOf(code, "BuildAccessInterlockRows");
        Assert.False(string.IsNullOrEmpty(rows));
        Assert.Contains("_accessInterlock.ListGroups()", rows);
        Assert.Contains("InterlockStateText(members, now)", rows);
        Assert.Contains("_accessInterlock.ListDoorIds(g.Id)", rows);
    }
}
