using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的告警時區表單（§243）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等實機封包），守門的重點是：控制項都在（清單、時區代號、
/// 兩段時段資料、持續時間、新增／儲存鈕、刪除鈕、狀態列）、走
/// <see cref="HeliVMS.Storage.AccessAlarmTimezoneRepository"/>、驗證失敗顯示在狀態列、
/// 不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class AlarmTzContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 告警時區表單的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessAlarmTzHeading", "AccessAlarmTzHint", "AccessAlarmTzList",
                     "AccessAlarmTzNoLabel", "AccessAlarmTzNoBox",
                     "AccessAlarmTzData1Label", "AccessAlarmTzData1Box",
                     "AccessAlarmTzData2Label", "AccessAlarmTzData2Box",
                     "AccessAlarmTzDurationLabel", "AccessAlarmTzDurationBox",
                     "AccessAlarmTzSaveButton", "AccessAlarmTzDeleteButton", "AccessAlarmTzStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessAlarmTzSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAlarmTzDeleteClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessAlarmTzSelectionChanged\"", xaml);
    }

    [Fact]
    public void 告警時區走倉儲且驗證失敗顯示在狀態列()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessAlarmTimezoneRepository(store)", code);
        Assert.Contains("_accessAlarmTimezones.Add(", code);
        Assert.Contains("_accessAlarmTimezones.Update(", code);
        Assert.Contains("_accessAlarmTimezones.Delete(", code);
        Assert.Contains("AccessAlarmTimezoneRules.MinTzNo", code);
        Assert.Contains("void OnAccessAlarmTzSaveClicked(", code);
        Assert.Contains("void OnAccessAlarmTzDeleteClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        Assert.Contains("AccessAlarmTzStatus.Text = ex.Message;", code);
        Assert.Contains("ReloadAccessAlarmTimezones();", code);
        // 不下發：這一頁不應呼叫任何上傳告警時區的服務。
        Assert.DoesNotContain("UploadAlarmTz", code);
        Assert.DoesNotContain("alarmtz", code);
    }

    [Fact]
    public void 三語都補齊告警時區表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AlarmTzHeading",
                     "Settings.AlarmTzHint",
                     "Settings.AlarmTzNo",
                     "Settings.AlarmTzData1",
                     "Settings.AlarmTzData2",
                     "Settings.AlarmTzDuration",
                     "Settings.AlarmTzSave",
                     "Settings.AlarmTzDelete",
                     "Settings.AlarmTzLoaded",
                     "Settings.AlarmTzAdded",
                     "Settings.AlarmTzUpdated",
                     "Settings.AlarmTzDeleted",
                     "Settings.AlarmTzNeedSelect",
                     "Settings.AlarmTzBadTzNo",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
