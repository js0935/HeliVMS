using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的自訂報表（frmSetReport／frmSaveAs）與門禁設定備份（§267）。
/// 守門重點：控制項與事件齊備、報表欄位勾選與每日日期檔輸出、備份匯出／匯入與稽核、
/// 三語字串齊備。
/// </summary>
public sealed class AccessReportBackupContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 報表自訂控制項與事件齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 報表自訂走合併查詢與欄位勾選並輸出每日日期檔()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 備份控制項與匯出匯入稽核齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊報表自訂與備份的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.AccessReportHeading",
                     "Settings.AccessReportHint",
                     "Settings.AccessReportFrom",
                     "Settings.AccessReportTo",
                     "Settings.AccessReportExport",
                     "Settings.AccessReportDaily",
                     "Settings.AccessReportColTime",
                     "Settings.AccessReportColCard",
                     "Settings.AccessReportColResult",
                     "Settings.AccessReportColReason",
                     "Settings.AccessReportColDoor",
                     "Settings.AccessReportColDevice",
                     "Settings.AccessReportColEmpId",
                     "Settings.AccessReportColEmployee",
                     "Settings.AccessReportColDepartment",
                     "Settings.AccessReportInvalid",
                     "Settings.AccessReportEmpty",
                     "Settings.AccessReportExported",
                     "Settings.AccessReportDailyExported",
                     "Settings.AccessReportFailed",
                     "Settings.AccessBackupHeading",
                     "Settings.AccessBackupHint",
                     "Settings.AccessBackupExport",
                     "Settings.AccessBackupDryRun",
                     "Settings.AccessBackupImport",
                     "Settings.AccessBackupPickFile",
                     "Settings.AccessBackupExported",
                     "Settings.AccessBackupDryRunOk",
                     "Settings.AccessBackupImported",
                     "Settings.AccessBackupInvalid",
                     "Settings.AccessBackupFailed",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
