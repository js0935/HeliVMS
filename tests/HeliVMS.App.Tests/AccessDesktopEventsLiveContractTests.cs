using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面刷卡記錄即時更新（§196）：勾選「即時更新」訂閱 PongeeAccessHost.DoorEventInserted，新事件切回 UI
/// 執行緒插到清單最前面（重複 id 忽略、上限 500 列）；取消或關窗退訂；三語齊備。
/// </summary>
public sealed class AccessDesktopEventsLiveContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void 刷卡記錄子頁有即時更新勾選並接上刷卡事件()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessEventsLiveCheck\"", xaml);
        Assert.Contains("Checked=\"OnAccessEventsLiveChanged\"", xaml);
        Assert.Contains("Unchecked=\"OnAccessEventsLiveChanged\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("private bool _accessEventsLiveSubscribed;", code);
        Assert.Contains("private List<AccessEventRow> _accessEventRows = [];", code);

        var toggle = SourceContract.BodyOf(code, "OnAccessEventsLiveChanged");
        Assert.Contains("SetAccessEventsLive(AccessEventsLiveCheck.IsChecked == true)", toggle);

        var subscribe = SourceContract.BodyOf(code, "SetAccessEventsLive");
        Assert.Contains("host.DoorEventInserted += OnAccessHostDoorEvent;", subscribe);
        Assert.Contains("subscribed.DoorEventInserted -= OnAccessHostDoorEvent;", subscribe);
        Assert.Contains("_accessEventsLiveSubscribed = true;", subscribe);
        Assert.Contains("_accessEventsLiveSubscribed = false;", subscribe);

        var closed = SourceContract.BodyOf(code, "OnClosed");
        Assert.Contains("SetAccessEventsLive(false);", closed);

        var reload = SourceContract.BodyOf(code, "ReloadAccessEventsPage");
        Assert.Contains("_accessEventRows = rows.Select(ToAccessEventRow).ToList();", reload);
        Assert.Contains("if (AccessEventsLiveCheck.IsChecked == true)", reload);

        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessEventsLive", localize);
    }

    [Fact]
    public void 新事件切回UI執行緒插最前面並去重與限制五百列()
    {
        var code = SourceContract.Read(Code);
        var handler = SourceContract.BodyOf(code, "OnAccessHostDoorEvent");
        Assert.False(string.IsNullOrEmpty(handler));
        Assert.Contains("Dispatcher.BeginInvoke(new Action(() =>", handler);
        Assert.Contains("if (!_accessEventsLiveSubscribed)", handler);
        Assert.Contains("_accessEventRows.Any(r => r.Id == doorEvent.Id)", handler);
        Assert.Contains("_accessEventRows.Insert(0, ToAccessEventRow(doorEvent));", handler);
        Assert.Contains("if (_accessEventRows.Count > 500)", handler);
        Assert.Contains("_accessEventRows.RemoveAt(_accessEventRows.Count - 1);", handler);
        Assert.Contains("AccessEventsList.ItemsSource = _accessEventRows;", handler);
        Assert.Contains("Settings.AccessEventsLoaded", handler);
    }

    [Fact]
    public void 即時更新字串三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            Assert.NotEqual("Settings.AccessEventsLive", I18n.Get(lang, "Settings.AccessEventsLive"));
        }
    }
}
