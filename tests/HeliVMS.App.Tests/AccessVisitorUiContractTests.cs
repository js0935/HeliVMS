using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客卡清單「到期」狀態顯示、簽發流程與保留天數設定（§284）：桌面契約測試。
/// </summary>
public sealed class AccessVisitorUiContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 訪客清單狀態改顯示在地化文字且簽發流程不變()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("VisitorStatusLabel(v.Status)", code);
        Assert.Contains("private static string VisitorStatusLabel(string status)", code);
        Assert.Contains("\"Settings.VisitorStatusExpired\"", code);
        Assert.Contains("\"Settings.VisitorStatusIssued\"", code);
        Assert.Contains("AccessVisitorCardRules.StatusCheckedOut => \"Settings.VisitorStatusCheckedOut\"", code);

        // 簽發流程：驗證時數、建立（可選門權限）、寫稽核、重載清單。
        Assert.Contains("_visitors.Issue(", code);
        Assert.Contains("doorIds: doorIds)", code);
        Assert.Contains("\"access.visitor.issue\"", code);
        Assert.Contains("ReloadAccessVisitors();", code);
        Assert.Contains("Settings.VisitorIssued", code);
    }

    [Fact]
    public void 保留天數控制項與稽核清理數齊備且三語鍵完整()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        Assert.Contains("x:Name=\"AccessVisitorRetainDaysLabel\"", xaml);
        Assert.Contains("x:Name=\"AccessVisitorRetainDaysBox\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("AccessVisitorSchedulePolicy.IsValidRetainDays(retainDays)", code);
        Assert.Contains("AccessVisitorSchedulePolicy.RetainDaysSettingKey", code);
        Assert.Contains("AccessVisitorRetainDaysBox.Text = schedule.RetainDays.ToString(CultureInfo.InvariantCulture);", code);
        Assert.Contains("result.Purged", code);

        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.VisitorRetainDays",
                     "Settings.VisitorStatusIssued",
                     "Settings.VisitorStatusCheckedIn",
                     "Settings.VisitorStatusCheckedOut",
                     "Settings.VisitorStatusRevoked",
                     "Settings.VisitorStatusExpired",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        // 巡檢結果訊息三語都要帶清理數。
        Assert.Equal(3, Regex.Matches(i18n, "清理 \\{3\\} 筆過期記錄|清理 \\{3\\} 笔过期记录|expired records purged").Count);
    }
}
