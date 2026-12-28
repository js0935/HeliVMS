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
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessAnomalyHeading", "AccessAnomalyHint", "AccessAnomalyDaysLabel", "AccessAnomalyDaysBox",
                     "AccessAnomalyQueryButton", "AccessAnomalyExportButton", "AccessAnomalyList", "AccessAnomalyStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessAnomalyQueryClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessAnomalyExportClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private readonly AccessAnomalyRepository _accessAnomalies;", code);
        Assert.Contains("_accessAnomalies = new AccessAnomalyRepository(store);", code);
        Assert.Contains("void ReloadAccessAnomalies()", code);
        Assert.Contains("_accessAnomalies.Query(options, TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow))", code);
        Assert.Contains("AccessAnomalyRules.KindLabel(f.Kind)", code);
        Assert.Contains("AccessAnomalyCsv.Render(report.Findings)", code);
        Assert.Contains("void OnAccessAnomalyQueryClicked(", code);
        Assert.Contains("void OnAccessAnomalyExportClicked(", code);
        Assert.Contains("Settings.AnomalyLoaded", code);
        Assert.Contains("Settings.AnomalyNone", code);
        Assert.Contains("Settings.AnomalyInvalid", code);
        Assert.Contains("Settings.AnomalyExported", code);
    }

    [Fact]
    public void 重新載入門禁頁會刷新異常偵測且匯出寫到報表資料夾()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var pageStart = code.IndexOf("private void ReloadAccessPage()", StringComparison.Ordinal);
        Assert.True(pageStart > 0);
        var pageBody = code.Substring(pageStart, Math.Min(1200, code.Length - pageStart));
        Assert.Contains("ReloadAccessAnomalies();", pageBody);

        var exportStart = code.IndexOf("private void OnAccessAnomalyExportClicked(", StringComparison.Ordinal);
        Assert.True(exportStart > 0);
        var exportBody = code.Substring(exportStart, Math.Min(1500, code.Length - exportStart));
        Assert.Contains("Path.Combine(_dataRoot, \"reports\")", exportBody);
        Assert.Contains("access-anomalies-", exportBody);
        Assert.Contains("encoderShouldEmitUTF8Identifier: true", exportBody);
        Assert.Contains("AccessAnomalyRules.IsValidDays(days)", code);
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
