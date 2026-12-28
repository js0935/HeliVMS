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
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in new[]
                 {
                     "AccessDevicePortBox", "AccessDeviceSerialPortBox", "AccessDeviceStationBox",
                     "AccessCommandAddressBox", "AccessCommandFirstBox", "AccessCommandSecondBox",
                     "AccessDoorAddressBox", "AccessDoorOpenSecondsBox", "AccessDoorRepeatCardBox",
                 })
        {
            Assert.Contains($"<ComboBox x:Name=\"{name}\"", xaml);
            Assert.Contains($"x:Name=\"{name}\" AutomationProperties.AutomationId=\"{name}\" IsEditable=\"True\"", xaml);
            Assert.DoesNotContain($"<TextBox x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(Code);
        Assert.Contains("InitializeComponent();", code);
        Assert.Contains("PopulateAccessSelectorChoices();", code);
        var populate = SourceContract.BodyOf(code, "PopulateAccessSelectorChoices");
        Assert.False(string.IsNullOrEmpty(populate));
        Assert.Contains("FillAccessCombo(AccessDevicePortBox, [\"4001\", \"4002\", \"4003\", \"4004\", \"5000\", \"8000\", \"8080\", \"9000\"]);", populate);
        Assert.Contains("Enumerable.Range(1, 64).Select(static n => $\"COM{n}\")", populate);
        Assert.Contains("Enumerable.Range(0, 100).Select(static n => n.ToString(\"00\", CultureInfo.InvariantCulture))", populate);
        Assert.Contains("FillAccessCombo(AccessDoorRepeatCardBox, Enumerable.Range(0, 61).Select(static n => n.ToString(CultureInfo.InvariantCulture)));", populate);
        Assert.Contains("AccessDeviceTransportCombo.SelectedIndex = 0;", populate);
    }

    [Fact]
    public void 門禁下拉選項文字不再硬寫英文且走三語Localizer()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"TCP\"", xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"Serial\"", xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"In\"/>", xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"Out\"/>", xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"unlock\"/>", xaml);
        Assert.DoesNotContain("<ComboBoxItem Content=\"lock\"/>", xaml);
        Assert.DoesNotContain("Content=\"WS (clock)\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("ApplyAccessComboI18n();", code);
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
            Assert.Contains($"\"{key}\"", code);
        }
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
