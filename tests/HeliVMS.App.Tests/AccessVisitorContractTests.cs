using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客／臨時卡（§281）：桌面控制項、code-behind 接線與三語字串。
/// </summary>
public sealed class AccessVisitorContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 訪客控制項與事件齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessVisitorHeading", "AccessVisitorHint",
                     "AccessVisitorNameLabel", "AccessVisitorNameBox",
                     "AccessVisitorCompanyLabel", "AccessVisitorCompanyBox",
                     "AccessVisitorHostLabel", "AccessVisitorHostBox",
                     "AccessVisitorCardLabel", "AccessVisitorCardBox",
                     "AccessVisitorHoursLabel", "AccessVisitorHoursBox",
                     "AccessVisitorCreateCardCheck", "AccessVisitorIssueButton",
                     "AccessVisitorDoorsLabel", "AccessVisitorDoorsList",
                     "AccessVisitorCheckInButton", "AccessVisitorCheckOutButton",
                     "AccessVisitorRevokeButton", "AccessVisitorDeleteButton",
                     "AccessVisitorExportButton", "AccessVisitorList", "AccessVisitorStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        foreach (var handler in new[]
                 {
                     "OnAccessVisitorIssueClicked", "OnAccessVisitorCheckInClicked", "OnAccessVisitorCheckOutClicked",
                     "OnAccessVisitorRevokeClicked", "OnAccessVisitorDeleteClicked", "OnAccessVisitorExportClicked",
                 })
        {
            Assert.Contains($"Click=\"{handler}\"", xaml);
        }

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private readonly AccessVisitorCardRepository _visitors;", code);
        Assert.Contains("_visitors = new AccessVisitorCardRepository(store);", code);
        Assert.Contains("void ReloadAccessVisitors()", code);
        Assert.Contains("_visitors.Issue(", code);
        Assert.Contains("_visitors.CheckIn(id)", code);
        Assert.Contains("_visitors.CheckOut(id)", code);
        Assert.Contains("_visitors.Revoke(id)", code);
        Assert.Contains("_visitors.Delete(id)", code);
        Assert.Contains("AccessVisitorCardCsv.Render(_visitors.List())", code);
        Assert.Contains("\"access.visitor.issue\"", code);
        Assert.Contains("\"access.visitor.checkin\"", code);
        Assert.Contains("Settings.VisitorIssued", code);
        Assert.Contains("Settings.VisitorNeedSelect", code);
        Assert.Contains("AccessVisitorDoorsList.SelectedItems.OfType<AccessChoice>()", code);
        Assert.Contains("doorIds: doorIds)", code);
        Assert.Contains("Settings.VisitorDoors", code);
    }

    [Fact]
    public void 重新載入門禁頁會刷新訪客清單且匯出寫到報表資料夾()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var pageStart = code.IndexOf("private void ReloadAccessPage()", StringComparison.Ordinal);
        Assert.True(pageStart > 0);
        var pageBody = code.Substring(pageStart, Math.Min(1600, code.Length - pageStart));
        Assert.Contains("ReloadAccessVisitors();", pageBody);

        var exportStart = code.IndexOf("private void OnAccessVisitorExportClicked(", StringComparison.Ordinal);
        Assert.True(exportStart > 0);
        var exportBody = code.Substring(exportStart, Math.Min(1200, code.Length - exportStart));
        Assert.Contains("Path.Combine(_dataRoot, \"reports\")", exportBody);
        Assert.Contains("access-visitors-", exportBody);
        Assert.Contains("encoderShouldEmitUTF8Identifier: true", exportBody);
    }

    [Fact]
    public void 三語都補齊訪客管理的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.VisitorHeading",
                     "Settings.VisitorHint",
                     "Settings.VisitorName",
                     "Settings.VisitorCompany",
                     "Settings.VisitorHost",
                     "Settings.VisitorCard",
                     "Settings.VisitorHours",
                     "Settings.VisitorCreateCard",
                     "Settings.VisitorIssue",
                     "Settings.VisitorCheckIn",
                     "Settings.VisitorCheckOut",
                     "Settings.VisitorRevoke",
                     "Settings.VisitorDelete",
                     "Settings.VisitorExport",
                     "Settings.VisitorNone",
                     "Settings.VisitorRow",
                     "Settings.VisitorIssued",
                     "Settings.VisitorUpdated",
                     "Settings.VisitorNeedSelect",
                     "Settings.VisitorInvalid",
                     "Settings.VisitorFailed",
                     "Settings.VisitorExported",
                     "Settings.VisitorDoors",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
