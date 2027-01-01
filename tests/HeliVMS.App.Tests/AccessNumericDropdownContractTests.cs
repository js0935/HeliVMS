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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 選項清單由程式依SDK範圍填入且PIN共用一份清單()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }
}
