using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的個人門禁對應表單（§244）。
///
/// <para>
/// 這一塊目前只存與顯示（下發等實機封包），守門的重點是：控制項都在（清單、卡號／門區／
/// 開門模式輸入、新增／儲存鈕、刪除鈕、全部清除鈕、狀態列）、走
/// <see cref="HeliVMS.Storage.AccessPersonDoorRepository"/>（含 <c>ClearAll</c>）、
/// 驗證失敗顯示在狀態列、不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class PersonDoorContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 個人門禁對應表單的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessPersonDoorHeading", "AccessPersonDoorHint", "AccessPersonDoorList",
                     "AccessPersonDoorCardNoLabel", "AccessPersonDoorCardNoBox",
                     "AccessPersonDoorDoorNoLabel", "AccessPersonDoorDoorNoBox",
                     "AccessPersonDoorModeLabel", "AccessPersonDoorModeBox",
                     "AccessPersonDoorSaveButton", "AccessPersonDoorDeleteButton",
                     "AccessPersonDoorClearAllButton", "AccessPersonDoorStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessPersonDoorSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessPersonDoorDeleteClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessPersonDoorClearAllClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessPersonDoorSelectionChanged\"", xaml);
    }

    [Fact]
    public void 個人門禁對應走倉儲且全部清除只清本機()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessPersonDoorRepository(store)", code);
        Assert.Contains("_accessPersonDoors.Add(", code);
        Assert.Contains("_accessPersonDoors.Update(", code);
        Assert.Contains("_accessPersonDoors.Delete(", code);
        Assert.Contains("_accessPersonDoors.ClearAll()", code);
        Assert.Contains("void OnAccessPersonDoorSaveClicked(", code);
        Assert.Contains("void OnAccessPersonDoorDeleteClicked(", code);
        Assert.Contains("void OnAccessPersonDoorClearAllClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        Assert.Contains("AccessPersonDoorStatus.Text = ex.Message;", code);
        Assert.Contains("ReloadAccessPersonDoors();", code);
        // 不下發：這一頁不應呼叫任何 DelPAM／Encode 命令。
        Assert.DoesNotContain("DelPAM(", code);
        Assert.DoesNotContain("EncodeAll(", code);
    }

    [Fact]
    public void 三語都補齊個人門禁對應表單的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.PersonDoorHeading",
                     "Settings.PersonDoorHint",
                     "Settings.PersonDoorCardNo",
                     "Settings.PersonDoorDoorNo",
                     "Settings.PersonDoorMode",
                     "Settings.PersonDoorSave",
                     "Settings.PersonDoorDelete",
                     "Settings.PersonDoorClearAll",
                     "Settings.PersonDoorLoaded",
                     "Settings.PersonDoorAdded",
                     "Settings.PersonDoorUpdated",
                     "Settings.PersonDoorDeleted",
                     "Settings.PersonDoorCleared",
                     "Settings.PersonDoorNeedSelect",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
