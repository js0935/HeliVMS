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
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessReportHeading", "AccessReportHint", "AccessReportFromLabel", "AccessReportFromBox",
                     "AccessReportToLabel", "AccessReportToBox", "AccessReportExportButton", "AccessReportDailyButton",
                     "AccessReportColTimeCheck", "AccessReportColCardCheck", "AccessReportColResultCheck",
                     "AccessReportColReasonCheck", "AccessReportColDoorCheck", "AccessReportColDeviceCheck",
                     "AccessReportColEmpIdCheck", "AccessReportColEmployeeCheck", "AccessReportColDepartmentCheck",
                     "AccessReportStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessReportExportClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessReportDailyClicked\"", xaml);
    }

    [Fact]
    public void 報表自訂走合併查詢與欄位勾選並輸出每日日期檔()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("AccessReportColumns BuildReportColumns()", code);
        Assert.Contains("_accessInquiry.SearchReport(", code);
        Assert.Contains("AccessEventInquiryRepository.ReportMaxLimit", code);
        Assert.Contains("AccessReportCsv.Render(rows, BuildReportColumns())", code);
        Assert.Contains("AccessDailyReport.Build(rows, BuildReportColumns(),", code);
        Assert.Contains("void OnAccessReportExportClicked(", code);
        Assert.Contains("void OnAccessReportDailyClicked(", code);
        Assert.Contains("Path.Combine(_dataRoot, \"reports\")", code);
        Assert.Contains("Settings.AccessReportEmpty", code);
    }

    [Fact]
    public void 備份控制項與匯出匯入稽核齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessBackupHeading", "AccessBackupHint", "AccessBackupExportButton",
                     "AccessBackupDryRunCheck", "AccessBackupImportButton", "AccessBackupStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessBackupExportClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessBackupImportClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("_accessBackup.Export()", code);
        Assert.Contains("_accessBackup.Import(json, dryRun, mode)", code);
        Assert.Contains("\"access.config.import\"", code);
        Assert.Contains("Settings.AccessBackupDryRunOk", code);
        Assert.Contains("Settings.AccessBackupImported", code);
        Assert.Contains("Settings.AccessBackupInvalid", code);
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
