using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §87 設定中心「門禁」頁：控制器／門／測試三個子頁的接線、切頁重讀、改完設定通知輪詢宿主，
/// 以及三語字串齊備。缺任何一條，操作員就看不到自己剛加的控制器或按了沒反應。
/// </summary>
public sealed class AccessSettingsContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.NavAccess",
        "Settings.AccessTitle",
        "Settings.AccessDesc",
        "Settings.AccessSubDevice",
        "Settings.AccessSubDoor",
        "Settings.AccessSubTest",
        "Settings.AccessAddDevice",
        "Settings.AccessAddDoor",
        "Settings.AccessTestOpen",
        "Settings.AccessTestIdle",
        "Settings.AccessInvalid",
        "Settings.AccessSubCard",
        "Settings.AccessSubTime",
        "Settings.AccessSubHoliday",
        "Settings.AccessCardHeading",
        "Settings.AccessAddCard",
        "Settings.AccessTimeHeading",
        "Settings.AccessAddTimeGroup",
        "Settings.AccessAddTimezone",
        "Settings.AccessAddSegment",
        "Settings.AccessHolidayHeading",
        "Settings.AccessAddHoliday",
        "Settings.AccessCardDoorLabel",
        "Settings.AccessCardAllowDoor",
        "Settings.AccessCardRevokeDoor",
        "Settings.AccessDoorFreeAccessLabel",
        "Settings.AccessDoorFreeAccessNone",
        "Settings.AccessSubLink",
        "Settings.AccessLinkHeading",
        "Settings.AccessAddLink",
        "Settings.AccessParserLabel",
        "Settings.AccessParserRaw",
        "Settings.AccessParserStructured",
    ];

    [Fact]
    public void 設定中心有門禁頁與三個子頁的接線()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"NavAccess\"", xaml);
        Assert.Contains("x:Name=\"PageAccess\"", xaml);
        Assert.Contains("x:Name=\"AccessDevicePanel\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessTestPanel\"", xaml);
        Assert.Contains("Click=\"OnAccessSubPageClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessTestOpenClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessDoorFreeAccessCombo\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("PageAccess.Visibility = visible == Localizer.T(\"Settings.NavAccess\")", code);
        Assert.Contains("ShowAccessSubPage(0)", code);
        var body = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessDevicePanel.Visibility", body);
        Assert.Contains("AccessDoorPanel.Visibility", body);
        Assert.Contains("AccessTestPanel.Visibility", body);
    }

    [Fact]
    public void 門禁頁有卡號時段假日三個子頁()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessCardPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessTimePanel\"", xaml);
        Assert.Contains("x:Name=\"AccessHolidayPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessLinkPanel\"", xaml);
        Assert.Contains("x:Name=\"AccessSubLinkButton\"", xaml);
        Assert.Contains("x:Name=\"AccessSubCardButton\"", xaml);
        Assert.Contains("x:Name=\"AccessSubTimeButton\"", xaml);
        Assert.Contains("x:Name=\"AccessSubHolidayButton\"", xaml);
        Assert.Contains("Click=\"OnAccessAddCardClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAddHolidayClicked\"", xaml);

        var code = SourceContract.Read(Code);
        var body = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessCardPanel.Visibility", body);
        Assert.Contains("AccessTimePanel.Visibility", body);
        Assert.Contains("AccessHolidayPanel.Visibility", body);
    }

    [Fact]
    public void 卡號頁有門的權限清單與允許撤銷接線()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessCardDoorList\"", xaml);
        Assert.Contains("x:Name=\"AccessCardDoorCombo\"", xaml);
        Assert.Contains("Click=\"OnAccessAllowDoorClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessRevokeDoorClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessCardSelectionChanged\"", xaml);

        var code = SourceContract.Read(Code);
        var allow = SourceContract.BodyOf(code, "OnAccessAllowDoorClicked");
        Assert.Contains("_accessPermissions.Set(", allow);
        Assert.Contains("ReloadAccessCardDoors()", allow);
        var revoke = SourceContract.BodyOf(code, "OnAccessRevokeDoorClicked");
        Assert.Contains("_accessPermissions.Revoke(", revoke);
    }

    [Fact]
    public void 門禁頁有解析器下拉且主視窗依設定注入()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessParserCombo\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessParserChanged\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("AccessRecordParserSetting.Key", code);
        Assert.Contains("AccessRecordParserSetting.Structured", code);

        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");
        Assert.Contains("AccessRecordParserSetting.IsStructured", main);
        Assert.Contains("new HeliVMS.Devices.Pongee.PongeeRecordParser()", main);
        Assert.Contains("recordParser: accessParser", main);
    }

    [Fact]
    public void 門禁頁操作後會通知輪詢宿主重套設定()
    {
        var code = SourceContract.Read(Code);

        foreach (var method in new[]
                 {
                     "OnAccessAddDeviceClicked",
                     "OnAccessDeleteDeviceClicked",
                     "OnAccessAddDoorClicked",
                     "OnAccessDeleteDoorClicked",
                 })
        {
            var body = SourceContract.BodyOf(code, method);
            Assert.Contains("ReloadAccessPage()", body);
            Assert.Contains("AccessHost?.RefreshAndStart()", body);
        }
    }

    [Fact]
    public void 門禁頁三語字串齊備()
    {
        foreach (var key in Keys)
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
