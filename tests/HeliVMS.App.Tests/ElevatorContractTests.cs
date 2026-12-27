using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的電梯／樓層控制卡片（§248）。
///
/// <para>
/// 對應 Pongee <c>Elevator</c>／<c>RelayDefine</c>／<c>Door.EID</c>：守門的重點是控制項都在
/// （樓層群組清單與四個欄位、樓層繼電器編號／名稱、門↔樓層群組下拉與綁定鈕、狀態列）、走
/// <see cref="HeliVMS.Storage.AccessElevatorRepository"/>、驗證失敗顯示在狀態列、不呼叫下發，
/// 以及三語字串齊備。
/// </para>
/// </summary>
public sealed class ElevatorContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 電梯樓層表單的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "AccessElevatorHeading", "AccessElevatorHint", "AccessElevatorList",
                     "AccessElevatorNoLabel", "AccessElevatorNoBox",
                     "AccessElevatorNameLabel", "AccessElevatorNameBox",
                     "AccessElevatorAccessLabel", "AccessElevatorAccessBox",
                     "AccessElevatorUploadCodeLabel", "AccessElevatorUploadCodeBox",
                     "AccessElevatorSaveButton", "AccessElevatorDeleteButton", "AccessElevatorStatus",
                     "AccessFloorRelayIdLabel", "AccessFloorRelayIdBox",
                     "AccessFloorRelayNameLabel", "AccessFloorRelayNameBox",
                     "AccessFloorRelaySaveButton", "AccessFloorRelayStatus",
                     "AccessDoorElevatorDoorLabel", "AccessDoorElevatorDoorCombo",
                     "AccessDoorElevatorElevatorLabel", "AccessDoorElevatorElevatorCombo",
                     "AccessDoorElevatorBindButton", "AccessDoorElevatorStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessElevatorSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessElevatorDeleteClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessFloorRelaySaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessDoorElevatorBindClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessElevatorSelectionChanged\"", xaml);
    }

    [Fact]
    public void 電梯樓層走倉儲且不下發()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new AccessElevatorRepository(store)", code);
        Assert.Contains("_accessElevators.AddElevator(", code);
        Assert.Contains("_accessElevators.UpdateElevator(", code);
        Assert.Contains("_accessElevators.DeleteElevator(", code);
        Assert.Contains("_accessElevators.SetRelayName(", code);
        Assert.Contains("_accessElevators.SetDoorElevator(", code);
        Assert.Contains("void OnAccessElevatorSaveClicked(", code);
        Assert.Contains("void OnAccessElevatorDeleteClicked(", code);
        Assert.Contains("void OnAccessFloorRelaySaveClicked(", code);
        Assert.Contains("void OnAccessDoorElevatorBindClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        Assert.Contains("AccessElevatorStatus.Text = ex.Message;", code);
        Assert.Contains("AccessFloorRelayStatus.Text = ex.Message;", code);
        Assert.Contains("AccessDoorElevatorStatus.Text = ex.Message;", code);
        // 不下發：這一頁不應呼叫 UploadElevator／VM 命令。
        Assert.DoesNotContain("UploadElevator(", code);
    }

    [Fact]
    public void 三語都補齊電梯樓層的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.ElevatorHeading",
                     "Settings.ElevatorHint",
                     "Settings.ElevatorNo",
                     "Settings.ElevatorName",
                     "Settings.ElevatorAccess",
                     "Settings.ElevatorUploadCode",
                     "Settings.ElevatorSave",
                     "Settings.ElevatorDelete",
                     "Settings.ElevatorLoaded",
                     "Settings.ElevatorAdded",
                     "Settings.ElevatorUpdated",
                     "Settings.ElevatorDeleted",
                     "Settings.ElevatorNeedSelect",
                     "Settings.ElevatorRelayId",
                     "Settings.ElevatorRelayName",
                     "Settings.ElevatorRelaySave",
                     "Settings.ElevatorRelaySaved",
                     "Settings.ElevatorBadRelayId",
                     "Settings.ElevatorDoor",
                     "Settings.ElevatorElevator",
                     "Settings.ElevatorNone",
                     "Settings.ElevatorBind",
                     "Settings.ElevatorBound",
                     "Settings.ElevatorNeedDoor",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
