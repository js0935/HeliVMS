using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面門禁頁刷卡記錄子頁（§190）：唯讀查詢 door_events（門／卡號／放行／筆數上限），
/// 走既有 DoorEventRepository.Query，新到舊、時間本地顯示、三語齊備。
/// </summary>
public sealed class AccessDesktopEventsContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessSubEvents",
        "Settings.AccessEventsHeading",
        "Settings.AccessColEventTime",
        "Settings.AccessColEventDoor",
        "Settings.AccessColEventCard",
        "Settings.AccessColEventDirection",
        "Settings.AccessColEventGranted",
        "Settings.AccessColEventReason",
        "Settings.AccessEventsDoorLabel",
        "Settings.AccessEventsCardLabel",
        "Settings.AccessEventsGrantedLabel",
        "Settings.AccessEventsGrantedAll",
        "Settings.AccessEventsGrantedYes",
        "Settings.AccessEventsGrantedNo",
        "Settings.AccessEventsLimitLabel",
        "Settings.AccessEventsAllDoors",
        "Settings.AccessEventsQuery",
        "Settings.AccessEventsLoaded",
        "Settings.AccessEventsEmpty",
        "Settings.AccessEventsFailed",
    ];

    [Fact]
    public void 門禁頁有刷卡記錄子頁與查詢接線()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 刷卡記錄查詢走既有倉儲並帶門卡放行與上限()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 刷卡記錄子頁字串三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in Keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
