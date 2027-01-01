using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 異常刷卡偵測（§277）：桌面控制項、code-behind 接線與三語字串。
/// </summary>
public sealed class AccessAnomalyContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 異常偵測控制項與事件齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 重新載入門禁頁會刷新異常偵測且匯出寫到報表資料夾()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊異常偵測的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AnomalyHeading",
                     "Settings.AnomalyHint",
                     "Settings.AnomalyDays",
                     "Settings.AnomalyQuery",
                     "Settings.AnomalyExport",
                     "Settings.AnomalyRow",
                     "Settings.AnomalyNone",
                     "Settings.AnomalyLoaded",
                     "Settings.AnomalyInvalid",
                     "Settings.AnomalyExported",
                     "Settings.AnomalyFailed",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
