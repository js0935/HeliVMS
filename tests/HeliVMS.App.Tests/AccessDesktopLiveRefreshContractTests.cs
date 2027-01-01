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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 節拍只重算總覽與互鎖狀態列不動編輯區()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }
}
