using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的 frmAdvanced 六項表單與合併查詢（§266）。
/// 守門重點：控制項與事件齊備、六項存回 <c>AccessReaderParamsRepository</c> 並寫稽核、
/// 合併查詢走 <c>AccessEventInquiryRepository</c> 與 CSV、三語字串齊備。
/// </summary>
public sealed class AccessAdvancedInquiryContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 進階設定六項控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessAdvancedHeading", "AccessAdvancedHint", "AccessAdvancedDoorLabel",
                     "AccessAdvancedDoorCombo", "AccessAdvancedSaveButton", "AccessAdvancedStatus",
                     "AccessAdvancedKeypadLabel", "AccessAdvancedKeypadCombo",
                     "AccessAdvancedKeypadOffItem", "AccessAdvancedKeypadOnItem",
                     "AccessAdvancedCustomMessageLabel", "AccessAdvancedCustomMessageCombo",
                     "AccessAdvancedMessageOriginalItem", "AccessAdvancedMessageCustomItem",
                     "AccessAdvancedAutoClearHoursLabel", "AccessAdvancedAutoClearHoursBox",
                     "AccessAdvancedAntiPassbackClearCheck", "AccessAdvancedLcdShowEmpIdCheck",
                     "AccessAdvancedTimeSignalCheck",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessAdvancedSaveClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessAdvancedDoorChanged\"", xaml);
    }

    [Fact]
    public void 進階設定存回讀卡機參數並寫稽核()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("void OnAccessAdvancedSaveClicked(", code);
        Assert.Contains("_accessReaderParams.Save(doorId, next)", code);
        Assert.Contains("KeypadLock = ComboTag(AccessAdvancedKeypadCombo)", code);
        Assert.Contains("CustomMessage = ComboTag(AccessAdvancedCustomMessageCombo)", code);
        Assert.Contains("AntiPassbackClear = AccessAdvancedAntiPassbackClearCheck.IsChecked", code);
        Assert.Contains("AutoClearHours = hours", code);
        Assert.Contains("LcdShowEmpId = AccessAdvancedLcdShowEmpIdCheck.IsChecked", code);
        Assert.Contains("AdvancedTimeSignal = AccessAdvancedTimeSignalCheck.IsChecked", code);
        Assert.Contains("\"access.door.params\"", code);
        Assert.Contains("advanced keypad=", code);
        Assert.Contains("ReloadAccessAdvancedDoors();", code);
    }

    [Fact]
    public void 合併查詢控制項與查詢匯出接線齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessInquiryHeading", "AccessInquiryHint", "AccessInquiryDepartmentCombo",
                     "AccessInquiryEmployeeBox", "AccessInquiryEmpIdBox", "AccessInquiryCardNoBox",
                     "AccessInquiryFromBox", "AccessInquiryToBox", "AccessInquiryDeviceCombo",
                     "AccessInquiryGrantedCombo", "AccessInquiryDirectionCombo", "AccessInquiryLimitBox",
                     "AccessInquiryQueryButton", "AccessInquiryExportButton", "AccessInquiryStatus",
                     "AccessInquiryList",
                     "AccessColEventInquiryTime", "AccessColEventInquiryCard", "AccessColEventInquiryDirection",
                     "AccessColEventInquiryResult", "AccessColEventInquiryReason", "AccessColEventInquiryDoor",
                     "AccessColEventInquiryDevice", "AccessColEventInquiryEmpId", "AccessColEventInquiryEmployee",
                     "AccessColEventInquiryDepartment",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessInquiryQueryClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessInquiryExportClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("_accessInquiry.Search(query)", code);
        Assert.Contains("AccessInquiryCsv.Render(result.Rows)", code);
        Assert.Contains("ReloadAccessInquirySelects();", code);
        Assert.Contains("AccessEventInquiryRepository.MaxLimit", code);
        Assert.Contains("Settings.AccessInquiryTruncated", code);
        Assert.Contains("Settings.AccessInquiryEmpty", code);
    }

    [Fact]
    public void 三語都補齊進階設定與合併查詢的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessAdvancedHeading",
                     "Settings.AccessAdvancedHint",
                     "Settings.AccessAdvancedDoor",
                     "Settings.AccessAdvancedSave",
                     "Settings.AccessAdvancedKeypad",
                     "Settings.AccessAdvancedLockOff",
                     "Settings.AccessAdvancedLockOn",
                     "Settings.AccessAdvancedCustomMessage",
                     "Settings.AccessAdvancedMessageOriginal",
                     "Settings.AccessAdvancedMessageCustom",
                     "Settings.AccessAdvancedAntiPassbackClear",
                     "Settings.AccessAdvancedAutoClearHours",
                     "Settings.AccessAdvancedLcdShowEmpId",
                     "Settings.AccessAdvancedTimeSignal",
                     "Settings.AccessAdvancedNeedDoor",
                     "Settings.AccessAdvancedInvalid",
                     "Settings.AccessAdvancedSaved",
                     "Settings.AccessInquiryHeading",
                     "Settings.AccessInquiryHint",
                     "Settings.AccessInquiryDepartment",
                     "Settings.AccessInquiryEmployee",
                     "Settings.AccessInquiryEmpId",
                     "Settings.AccessInquiryCardNo",
                     "Settings.AccessInquiryFrom",
                     "Settings.AccessInquiryTo",
                     "Settings.AccessInquiryDevice",
                     "Settings.AccessInquiryGranted",
                     "Settings.AccessInquiryAll",
                     "Settings.AccessInquiryGrantedYes",
                     "Settings.AccessInquiryGrantedNo",
                     "Settings.AccessInquiryDirection",
                     "Settings.AccessInquiryLimit",
                     "Settings.AccessInquiryQuery",
                     "Settings.AccessInquiryExport",
                     "Settings.AccessInquiryLoaded",
                     "Settings.AccessInquiryTruncated",
                     "Settings.AccessInquiryEmpty",
                     "Settings.AccessInquiryInvalid",
                     "Settings.AccessInquiryFailed",
                     "Settings.AccessInquiryExported",
                     "Settings.AccessInquiryColTime",
                     "Settings.AccessInquiryColCard",
                     "Settings.AccessInquiryColDirection",
                     "Settings.AccessInquiryColResult",
                     "Settings.AccessInquiryColReason",
                     "Settings.AccessInquiryColDoor",
                     "Settings.AccessInquiryColDevice",
                     "Settings.AccessInquiryColEmpId",
                     "Settings.AccessInquiryColEmployee",
                     "Settings.AccessInquiryColDepartment",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
