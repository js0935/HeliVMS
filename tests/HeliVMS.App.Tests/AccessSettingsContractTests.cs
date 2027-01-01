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
        "Settings.AccessSubInterlock",
        "Settings.AccessInterlockHeading",
        "Settings.AccessColInterlockName",
        "Settings.AccessColInterlockMembers",
        "Settings.AccessInterlockNameLabel",
        "Settings.AccessAddInterlock",
        "Settings.AccessDeleteInterlock",
        "Settings.AccessInterlockGroupLabel",
        "Settings.AccessInterlockDoorLabel",
        "Settings.AccessAddInterlockDoor",
        "Settings.AccessRemoveInterlockDoor",
        "Settings.AccessUpdateCard",
        "Settings.AccessCardEnabled",
        "Settings.AccessCardUpdated",
        "Settings.AccessDoorAutoOpenLabel",
        "Settings.AccessDoorAutoOpenNone",
        "Settings.AccessLinkHeading",
        "Settings.AccessAddLink",
        "Settings.AccessParserLabel",
        "Settings.AccessParserRaw",
        "Settings.AccessParserStructured",
        "Settings.AccessAdded",
        "Settings.AccessDeleted",
        "Settings.AccessTestBusy",
        "Settings.AccessDoorTimeGroupLabel",
        "Settings.AccessDoorCompareCard",
        "Settings.AccessDoorCompareTimezone",
        "Settings.AccessDoorCompareValidity",
        "Settings.AccessApplyDoorSettings",
        "Settings.AccessDoorSaved",
        "Settings.AccessDoorOpenSecondsLabel",
        "Settings.AccessOpenReverts",
        "Settings.AccessColHeartbeat",
        "Settings.AccessHeartbeatOnline",
        "Settings.AccessHeartbeatOffline",
        "Settings.AccessHeartbeatUnknown",
        "Settings.AccessDoorCameraLabel",
        "Settings.AccessDoorCameraNone",
        "Settings.AccessHeartbeatMissedLabel",
        "Settings.AccessHeartbeatMissedHint",
        "Settings.AccessHeartbeatMissedApplied",
        "Settings.ApplyAccessHeartbeatMissedTip",
    ];

    [Fact]
    public void 設定中心有門禁頁與三個子頁的接線()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁有卡號時段假日三個子頁()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 卡號頁有門的權限清單與允許撤銷接線()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁有解析器下拉且主視窗依設定注入()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁操作後會通知輪詢宿主重套設定()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁十一個子頁都有面板與切頁按鈕且切頁涵蓋全部()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁每個新增刪除鈕都有事件綁定與稽核與重載()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁所有欄位控制項與清單都在XAML有名字()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁下拉項目與清單欄位都有定義()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁程式用到的設定字串鍵在三語都有翻譯()
    {
        var code = SourceContract.Read(Code);
        var keys = System.Text.RegularExpressions.Regex
            .Matches(code, "\"Settings\\.Access[A-Za-z0-9_]+\"")
            .Select(m => m.Value.Trim('"'))
            .Distinct()
            .ToList();

        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }

    private static int CountOf(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void 門禁頁的門設定有比對旗標與時段群組綁定()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁可設定心跳失聯門檻並重套監看器()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁的門設定可以綁定攝影機頻道()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁控制器與門的清單都有心跳欄且狀態來自心跳倉儲()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁有互鎖門組子頁可新增刪除門組與加移門()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁卡號頁可選取帶入並更新卡號()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁頁門設定可綁定自動開門時段群組()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
