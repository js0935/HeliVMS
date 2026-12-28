using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 電梯樓層群組 ↔ 繼電器樓層對應（§276）：桌面控制項、code-behind 接線、三語字串與樓層拒絕事件標籤。
/// </summary>
public sealed class AccessElevatorRelayContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 樓層群組對應控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessElevatorRelayHeading", "AccessElevatorRelayHint", "AccessElevatorRelayGroupLabel",
                     "AccessElevatorRelayGroupCombo", "AccessElevatorRelayIdsLabel", "AccessElevatorRelayIdsBox",
                     "AccessElevatorRelaySaveButton", "AccessElevatorRelayClearButton", "AccessElevatorRelayStatus",
                     "AccessCardFloorGroupLabel", "AccessCardFloorGroupCombo",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("SelectionChanged=\"OnAccessElevatorRelayGroupChanged\"", xaml);
        Assert.Contains("Click=\"OnAccessElevatorRelaySaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessElevatorRelayClearClicked\"", xaml);
        Assert.Contains("SelectionChanged=\"OnAccessCardFloorGroupChanged\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private readonly AccessElevatorRelayRepository _elevatorRelays;", code);
        Assert.Contains("_elevatorRelays = new AccessElevatorRelayRepository(store);", code);
        Assert.Contains("void ReloadAccessElevatorRelays()", code);
        Assert.Contains("_elevatorRelays.ReplaceForElevator(group, relays)", code);
        Assert.Contains("_elevatorRelays.ClearElevator(group)", code);
        Assert.Contains("_elevatorRelays.RelayIdsForElevator(group)", code);
        Assert.Contains("void OnAccessElevatorRelayGroupChanged(", code);
        Assert.Contains("void OnAccessElevatorRelaySaveClicked(", code);
        Assert.Contains("void OnAccessElevatorRelayClearClicked(", code);
        Assert.Contains("void OnAccessCardFloorGroupChanged(", code);
        Assert.Contains("\"access.elevator_relay.replace\"", code);
        Assert.Contains("\"access.elevator_relay.clear\"", code);
        Assert.Contains("Settings.ElevatorFloorMapSaved", code);
        Assert.Contains("Settings.ElevatorFloorMapNeedGroup", code);
    }

    [Fact]
    public void 樓層群組篩選會限制樓層清單且重新載入會刷新對應()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var checksStart = code.IndexOf("private void ReloadAccessCardFloorChecks()", StringComparison.Ordinal);
        Assert.True(checksStart > 0);
        var checksBody = code.Substring(checksStart, Math.Min(1200, code.Length - checksStart));
        Assert.Contains("groupRelays = string.IsNullOrEmpty(group) ? null : _elevatorRelays.RelayIdsForElevator(group).ToHashSet()", checksBody);
        Assert.Contains("if (groupRelays is not null && !groupRelays.Contains(choice.RelayId))", checksBody);

        var floorsStart = code.IndexOf("private void ReloadAccessCardFloors()", StringComparison.Ordinal);
        Assert.True(floorsStart > 0);
        var floorsBody = code.Substring(floorsStart, Math.Min(3000, code.Length - floorsStart));
        Assert.Contains("ReloadAccessElevatorRelays();", floorsBody);
    }

    [Fact]
    public void 三語都補齊樓層群組對應與樓層拒絕事件的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.CardFloorGroup",
                     "Settings.CardFloorGroupAll",
                     "Settings.ElevatorFloorMapHeading",
                     "Settings.ElevatorFloorMapHint",
                     "Settings.ElevatorFloorMapGroup",
                     "Settings.ElevatorFloorMapIds",
                     "Settings.ElevatorFloorMapSave",
                     "Settings.ElevatorFloorMapClear",
                     "Settings.ElevatorFloorMapSummary",
                     "Settings.ElevatorFloorMapSaved",
                     "Settings.ElevatorFloorMapCleared",
                     "Settings.ElevatorFloorMapNeedGroup",
                     "Settings.ElevatorFloorMapNone",
                     "Settings.ElevatorFloorMapFailed",
                     "EventCenter.TypeAccessFloorDenied",
                     "EventCenter.DetailAccessFloorDenied",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        var alert = Read("src", "HeliVMS.App", "Services", "AlertText.cs");
        Assert.Contains("\"access_floor_denied\"", alert);
        Assert.Contains("\"access_floor_denied\" => Localizer.T(\"EventCenter.TypeAccessFloorDenied\")", alert);
        var detail = Read("src", "HeliVMS.Alarms", "EventDetailText.cs");
        Assert.Contains("EventCenter.DetailAccessFloorDenied", detail);
        Assert.Contains("kind=floor;doorId=", detail);
    }
}
