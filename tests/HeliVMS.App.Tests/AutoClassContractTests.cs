using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的自動班別表單（§249）。
///
/// <para>
/// 對應 Pongee <c>frmAutoClass</c>：守門的重點是控制項都在（清單、勤務代碼、起迄、七天勾選、
/// 啟用、新增／儲存鈕、刪除鈕、狀態列）、走
/// <see cref="HeliVMS.Storage.AccessAutoClassRepository"/>、驗證失敗顯示在狀態列、
/// 不呼叫下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class AutoClassContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 自動班別表單的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessAutoClassHeading", "AccessAutoClassHint", "AccessAutoClassList",
                     "AccessAutoClassCodeLabel", "AccessAutoClassCodeBox",
                     "AccessAutoClassStartLabel", "AccessAutoClassStartBox",
                     "AccessAutoClassEndLabel", "AccessAutoClassEndBox",
                     "AccessAutoClassEnabledCheck", "AccessAutoClassSaveButton",
                     "AccessAutoClassDeleteButton", "AccessAutoClassStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        for (var d = 0; d <= 6; d++)
        {
            Assert.Contains($"x:Name=\"AccessAutoClassDay{d}Check\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessAutoClassSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAutoClassDeleteClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessAutoClassSelectionChanged\"", xaml);
    }

    [Fact]
    public void 自動班別走倉儲且不下發()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessAutoClassRepository(store)", code);
        Assert.Contains("_accessAutoClasses.Add(", code);
        Assert.Contains("_accessAutoClasses.Update(", code);
        Assert.Contains("_accessAutoClasses.Delete(", code);
        Assert.Contains("AccessAutoClassRules.FormatLine(", code);
        Assert.Contains("AccessAutoClassRules.WeekdayTextZh(", code);
        Assert.Contains("void OnAccessAutoClassSaveClicked(", code);
        Assert.Contains("void OnAccessAutoClassDeleteClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        Assert.Contains("AccessAutoClassStatus.Text = ex.Message;", code);
        Assert.Contains("ReloadAccessAutoClasses();", code);
        // 不下發：這一頁不應呼叫 AutoClass 命令。
        Assert.DoesNotContain("UploadAutoClass", code);
        Assert.DoesNotContain("AutoClass.txt", code);
    }

    [Fact]
    public void 三語都補齊自動班別表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AutoClassHeading",
                     "Settings.AutoClassHint",
                     "Settings.AutoClassCode",
                     "Settings.AutoClassStart",
                     "Settings.AutoClassEnd",
                     "Settings.AutoClassLine",
                     "Settings.AutoClassSave",
                     "Settings.AutoClassDelete",
                     "Settings.AutoClassLoaded",
                     "Settings.AutoClassAdded",
                     "Settings.AutoClassUpdated",
                     "Settings.AutoClassDeleted",
                     "Settings.AutoClassNeedSelect",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
