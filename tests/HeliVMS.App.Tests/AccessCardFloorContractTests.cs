using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 樓層權限矩陣（§274）：桌面控制項、code-behind 接線與三語字串。
/// </summary>
public sealed class AccessCardFloorContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 樓層權限控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessCardFloorHeading", "AccessCardFloorHint", "AccessCardFloorCardLabel",
                     "AccessCardFloorCardCombo", "AccessCardFloorRelayList",
                     "AccessCardFloorSaveButton", "AccessCardFloorClearButton", "AccessCardFloorStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("SelectionChanged=\"OnAccessCardFloorCardChanged\"", xaml);
        Assert.Contains("Click=\"OnAccessCardFloorSaveClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessCardFloorClearClicked\"", xaml);
        Assert.Contains("SelectionMode=\"Multiple\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private readonly AccessCardFloorRepository _accessCardFloors;", code);
        Assert.Contains("_accessCardFloors = new AccessCardFloorRepository(store);", code);
        Assert.Contains("void ReloadAccessCardFloors()", code);
        Assert.Contains("_accessCardFloors.List()", code);
        Assert.Contains("_accessCardFloors.ReplaceForCard(card, relays)", code);
        Assert.Contains("_accessCardFloors.ClearCard(card)", code);
        Assert.Contains("AccessCardFloorPolicy.AllowedRelays(", code);
        Assert.Contains("void OnAccessCardFloorCardChanged(", code);
        Assert.Contains("void OnAccessCardFloorSaveClicked(", code);
        Assert.Contains("void OnAccessCardFloorClearClicked(", code);
        Assert.Contains("\"access.card_floor.replace\"", code);
        Assert.Contains("\"access.card_floor.clear\"", code);
        Assert.Contains("Settings.CardFloorSaved", code);
        Assert.Contains("Settings.CardFloorCleared", code);
        Assert.Contains("Settings.CardFloorNeedCard", code);
    }

    [Fact]
    public void 重新載入門禁頁會刷新樓層權限()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var pageStart = code.IndexOf("private void ReloadAccessPage()", StringComparison.Ordinal);
        Assert.True(pageStart > 0);
        var pageBody = code.Substring(pageStart, Math.Min(900, code.Length - pageStart));
        Assert.Contains("ReloadAccessCardFloors();", pageBody);
        Assert.Contains("AccessCardFloorSaveButton.Content = Localizer.T(\"Settings.CardFloorSave\");", code);
        Assert.Contains("AccessCardFloorHeading.Text = Localizer.T(\"Settings.CardFloorHeading\");", code);
    }

    [Fact]
    public void 三語都補齊樓層權限矩陣的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.CardFloorHeading",
                     "Settings.CardFloorHint",
                     "Settings.CardFloorCard",
                     "Settings.CardFloorSave",
                     "Settings.CardFloorClear",
                     "Settings.CardFloorNone",
                     "Settings.CardFloorSummary",
                     "Settings.CardFloorSaved",
                     "Settings.CardFloorCleared",
                     "Settings.CardFloorNeedCard",
                     "Settings.CardFloorFailed",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
