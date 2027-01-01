using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 門禁頁「門 → 卡機」與下拉式選單（§289）：桌面控制項型別、選項來源、三語標籤。
/// </summary>
public sealed class AccessSelectorsContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void 門禁可枚舉欄位改成可編輯下拉並由程式填入選項()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁下拉選項文字不再硬寫英文且走三語Localizer()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 門禁標籤改用卡機且新選項鍵三語齊備()
    {
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        Assert.Contains("[\"Settings.AccessSubDoor\"] = \"卡機\"", i18n);
        Assert.Contains("[\"Settings.AccessDoorHeading\"] = \"卡機\"", i18n);
        Assert.Contains("[\"Settings.AccessAddDoor\"] = \"新增卡機\"", i18n);
        Assert.Contains("[\"Settings.AccessPortLabel\"] = \"連接埠\"", i18n);
        Assert.Contains("[\"Settings.AccessCommandFirstLabel\"] = \"第一參數\"", i18n);
        Assert.Contains("[\"Settings.AccessCommandSecondLabel\"] = \"第二參數\"", i18n);
        Assert.Contains("[\"Settings.AccessDirectionIn\"] = \"進\"", i18n);
        Assert.Contains("[\"Settings.AccessTransportTcp\"] = \"TCP（網路）\"", i18n);
        foreach (var key in new[]
                 {
                     "Settings.AccessTransportTcp",
                     "Settings.AccessTransportSerial",
                     "Settings.AccessDirectionIn",
                     "Settings.AccessDirectionOut",
                     "Settings.AccessLinkModeUnlock",
                     "Settings.AccessLinkModeLock",
                     "Settings.AccessCommandKindClock",
                     "Settings.AccessCommandKindHoliday",
                     "Settings.AccessCommandKindHolidayAll",
                     "Settings.AccessCommandKindFunction",
                     "Settings.AccessCommandKindDuty",
                     "Settings.AccessCommandKindCounter",
                     "Settings.AccessCommandKindInquiry",
                     "Settings.AccessCommandKindTimezone",
                     "Settings.AccessCommandKindInquiryTimezone",
                     "Settings.AccessCommandKindFloor",
                     "Settings.AccessCommandKindPm",
                     "Settings.AccessCommandKindPmOver",
                     "Settings.AccessCommandKindBroadcast",
                     "Settings.AccessCommandKindDateAdjust",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
