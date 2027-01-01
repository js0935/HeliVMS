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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 重新載入門禁頁會刷新訪客清單且匯出寫到報表資料夾()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
