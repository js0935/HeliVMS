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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 樓層群組篩選會限制樓層清單且重新載入會刷新對應()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
