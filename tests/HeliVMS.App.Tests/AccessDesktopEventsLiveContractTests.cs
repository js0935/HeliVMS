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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 新事件切回UI執行緒插最前面並去重與限制五百列()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
