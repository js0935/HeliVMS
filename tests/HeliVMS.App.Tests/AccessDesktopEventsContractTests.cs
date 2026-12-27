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
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessSubEventsButton\"", xaml);
        Assert.Contains("Tag=\"8\" Click=\"OnAccessSubPageClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsList\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsDoorCombo\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsCardBox\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsGrantedCombo\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsLimitBox\"", xaml);
        Assert.Contains("Click=\"OnAccessQueryEventsClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessEventsStatusText\"", xaml);
        foreach (var col in new[] { "AccessColEventTime", "AccessColEventDoor", "AccessColEventCard", "AccessColEventDirection", "AccessColEventGranted", "AccessColEventReason" })
        {
            Assert.Contains($"x:Name=\"{col}\"", xaml);
        }

        var code = SourceContract.Read(Code);
        var sub = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessEventsPanel.Visibility = page == 8", sub);
        Assert.Contains("AccessSubEventsButton.Background = page == 8", sub);
        var reload = SourceContract.BodyOf(code, "ReloadAccessPage");
        Assert.Contains("ReloadAccessEventsPage();", reload);
        var click = SourceContract.BodyOf(code, "OnAccessQueryEventsClicked");
        Assert.Contains("ReloadAccessEventsPage();", click);
    }

    [Fact]
    public void 刷卡記錄查詢走既有倉儲並帶門卡放行與上限()
    {
        var code = SourceContract.Read(Code);
        Assert.Contains("private readonly DoorEventRepository _accessEvents;", code);
        var body = SourceContract.BodyOf(code, "ReloadAccessEventsPage");
        Assert.False(string.IsNullOrEmpty(body));
        Assert.Contains("_accessEvents.Query(new DoorEventQuery(", body);
        Assert.Contains("DoorId: selectedDoor > 0 ? (int)selectedDoor : null", body);
        Assert.Contains("CardId: card.Length > 0 ? card : null", body);
        Assert.Contains("Granted: granted", body);
        Assert.Contains("Limit: limit", body);
        Assert.Contains("Math.Clamp(parsedLimit, 1, 500)", body);
        Assert.Contains("rows.Select(ToAccessEventRow)", body);
        Assert.Contains("Settings.AccessEventsLoaded", body);
        Assert.Contains("Settings.AccessEventsEmpty", body);
        Assert.Contains("Settings.AccessEventsFailed", body);

        // §196：列格式化抽到 ToAccessEventRow（即時插入共用），時間仍是本地時區、放行欄在地化。
        var row = SourceContract.BodyOf(code, "ToAccessEventRow");
        Assert.Contains("e.OccurredAtUtc.ToLocalTime()", row);
        Assert.Contains("Settings.AccessEventsGrantedYes", row);
        Assert.Contains("_accessDoors.Get(e.DoorId)", row);

        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessSubEvents", localize);
        Assert.Contains("Settings.AccessEventsQuery", localize);
        Assert.Contains("Settings.AccessEventsGrantedAll", localize);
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
