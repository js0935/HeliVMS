using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 門禁設定頁其餘數字／密碼／進階欄位改可編輯下拉（§290）：控制項型別、選項來源、自訂輸入保留。
/// </summary>
public sealed class AccessNumericDropdownContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Controls =
    [
        "AccessReaderParamOpenSecCodeBox", "AccessReaderParamRepeatCardTimeBox", "AccessReaderParamTrialErrorBox",
        "AccessReaderParamAntiCollisionBox", "AccessReaderParamWatchSecondsBox", "AccessReaderParamCardDigitsBox",
        "AccessReaderParamChannelBox", "AccessReaderParamUploadTimeoutMsBox", "AccessReaderParamRevTimeoutMsBox",
        "AccessReaderParamAutoClearHoursBox", "AccessAdvancedAutoClearHoursBox",
        "AccessDoorPin1Box", "AccessDoorPin2Box", "AccessDoorPin3Box", "AccessDoorPin4Box",
        "AccessDoorPin5Box", "AccessDoorPin6Box", "AccessDoorPin7Box", "AccessDoorPin8Box",
        "AccessAlarmTzNoBox", "AccessAlarmTzDurationBox", "AccessPersonDoorModeBox", "AccessFloorRelayIdBox",
        "AccessVisitorHoursBox", "AccessVisitorWarnHoursBox", "AccessVisitorRetainDaysBox",
        "AccessInquiryLimitBox", "AccessEventsLimitBox", "AccessAnomalyDaysBox", "AccessAnomalyAutoIntervalBox",
        "AccessAnomalyAutoThresholdBox", "AccessAutoBackupIntervalBox", "AccessAutoBackupKeepBox",
        "AccessAutoBackupNotifyBox", "AccessAutoBackupKeepDaysBox", "AccessDuressCodeBox",
    ];

    [Fact]
    public void 門禁數字與密碼欄位改成可編輯下拉且保留自訂輸入()
    {
        var xaml = SourceContract.Read(Xaml);
        foreach (var name in Controls)
        {
            Assert.Contains($"<ComboBox x:Name=\"{name}\"", xaml);
            Assert.Contains($"x:Name=\"{name}\" AutomationProperties.AutomationId=\"{name}\" IsEditable=\"True\"", xaml);
            Assert.DoesNotContain($"<TextBox x:Name=\"{name}\"", xaml);
        }
        // PIN 欄位原本的 4 位數上限移到資料層驗證；XAML 改下拉後不再用 MaxLength。
        Assert.Contains("<ComboBox x:Name=\"AccessDoorPin1Box\"", xaml);
    }

    [Fact]
    public void 選項清單由程式依SDK範圍填入且PIN共用一份清單()
    {
        var code = SourceContract.Read(Code);
        var populate = SourceContract.BodyOf(code, "PopulateAccessSelectorChoices");
        Assert.False(string.IsNullOrEmpty(populate));
        foreach (var expected in new[]
                 {
                     "FillAccessCombo(AccessReaderParamOpenSecCodeBox, seconds);",
                     "FillAccessCombo(AccessReaderParamRepeatCardTimeBox, seconds);",
                     "FillAccessCombo(AccessReaderParamTrialErrorBox, seconds);",
                     "FillAccessCombo(AccessReaderParamAntiCollisionBox, Enumerable.Range(0, 81).Select(static n => n.ToString(CultureInfo.InvariantCulture)));",
                     "AccessReaderParamWatchSecondsBox,",
                     "[\"0\", \"1\", \"2\", \"3\", \"5\", \"10\", \"15\", \"20\", \"30\", \"45\", \"60\", \"90\", \"120\", \"180\", \"300\", \"600\", \"900\", \"1200\", \"1800\", \"3600\", \"7200\", \"9999\"]);",
                     "FillAccessCombo(AccessReaderParamCardDigitsBox, Enumerable.Range(1, 16).Select(static n => n.ToString(CultureInfo.InvariantCulture)));",
                     "FillAccessCombo(AccessReaderParamChannelBox, Enumerable.Range(0, 256).Select(static n => n.ToString(CultureInfo.InvariantCulture)));",
                     "FillAccessCombo(AccessReaderParamUploadTimeoutMsBox, timeouts);",
                     "FillAccessCombo(AccessReaderParamRevTimeoutMsBox, timeouts);",
                     "FillAccessCombo(AccessReaderParamAutoClearHoursBox, clearHours);",
                     "FillAccessCombo(AccessAdvancedAutoClearHoursBox, clearHours);",
                     "FillAccessCombo(AccessAlarmTzNoBox, Enumerable.Range(0, 16).Select(static n => n.ToString(CultureInfo.InvariantCulture)));",
                     "FillAccessCombo(AccessAlarmTzDurationBox, [\"0\", \"1\", \"5\", \"10\", \"30\", \"60\", \"120\", \"300\", \"600\", \"1800\", \"3600\", \"7200\", \"65535\"]);",
                     "FillAccessCombo(AccessPersonDoorModeBox, Enumerable.Range(0, 100).Select(static n => n.ToString(\"00\", CultureInfo.InvariantCulture)));",
                     "FillAccessCombo(AccessFloorRelayIdBox, Enumerable.Range(1, 96).Select(static n => n.ToString(CultureInfo.InvariantCulture)));",
                     "FillAccessCombo(AccessVisitorHoursBox, [\"1\", \"2\", \"4\", \"8\", \"12\", \"24\", \"48\", \"72\", \"168\", \"720\", \"2160\"]);",
                     "FillAccessCombo(AccessVisitorWarnHoursBox, Enumerable.Range(1, 24).Select(static n => n.ToString(CultureInfo.InvariantCulture)));",
                     "FillAccessCombo(AccessVisitorRetainDaysBox, [\"7\", \"14\", \"30\", \"60\", \"90\", \"180\", \"365\", \"3650\"]);",
                     "FillAccessCombo(AccessInquiryLimitBox, limits);",
                     "FillAccessCombo(AccessEventsLimitBox, limits);",
                     "FillAccessCombo(AccessAnomalyDaysBox, [\"1\", \"3\", \"7\", \"14\", \"30\", \"31\"]);",
                     "FillAccessCombo(AccessAnomalyAutoIntervalBox, intervals);",
                     "FillAccessCombo(AccessAutoBackupIntervalBox, intervals);",
                     "FillAccessCombo(AccessAnomalyAutoThresholdBox, [\"1\", \"2\", \"3\", \"5\", \"10\", \"20\", \"50\", \"100\"]);",
                     "FillAccessCombo(AccessAutoBackupKeepBox, [\"1\", \"2\", \"3\", \"5\", \"10\", \"20\", \"50\", \"100\"]);",
                     "FillAccessCombo(AccessAutoBackupNotifyBox, [\"1\", \"2\", \"3\", \"5\", \"10\"]);",
                     "FillAccessCombo(AccessAutoBackupKeepDaysBox, [\"0\", \"7\", \"14\", \"30\", \"60\", \"90\", \"180\", \"365\", \"3650\"]);",
                     "var pins = Enumerable.Range(1, 9999).Select(static n => n.ToString(\"0000\", CultureInfo.InvariantCulture)).ToArray();",
                     "AccessDoorPin1Box, AccessDoorPin2Box, AccessDoorPin3Box, AccessDoorPin4Box,",
                     "AccessDoorPin5Box, AccessDoorPin6Box, AccessDoorPin7Box, AccessDoorPin8Box,",
                     "AccessDuressCodeBox,",
                     "pinBox.ItemsSource = pins;",
                     "SetAccessComboDefault(AccessInquiryLimitBox, \"100\");",
                     "SetAccessComboDefault(AccessEventsLimitBox, \"100\");",
                     "SetAccessComboDefault(AccessAnomalyDaysBox, \"7\");",
                     "SetAccessComboDefault(AccessVisitorHoursBox, \"8\");",
                 })
        {
            Assert.Contains(expected, populate);
        }
        Assert.Contains("private ComboBox[] DoorPinBoxes() =>", code);
        Assert.Contains("private static int IntText(ComboBox box, int fallback)", code);
    }
}
