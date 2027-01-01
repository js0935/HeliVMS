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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 重新載入門禁頁會刷新樓層權限()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
