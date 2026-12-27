using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心的資料庫維護區塊（§247）。
///
/// <para>
/// 對應 Pongee <c>frmDatabase</c>：守門的重點是控制項都在（摘要、保留自、清除進出記錄／歷史、
/// 壓縮、匯出、匯入 CSV＋乾跑、匯入舊資料庫＋乾跑、狀態列）、走
/// <see cref="HeliVMS.Storage.DatabaseMaintenanceRepository"/>、匯入一律有乾跑選項、
/// 不呼叫任何下發，以及三語字串齊備。
/// </para>
/// </summary>
public sealed class DatabaseMaintenanceContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 資料庫維護區塊的控制項齊備()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        foreach (var name in new[]
                 {
                     "DbMaintHeading", "DbMaintHint", "DbMaintSummaryButton", "DbMaintStatus",
                     "DbMaintBeforeLabel", "DbMaintBeforeBox",
                     "DbMaintClearEventsButton", "DbMaintClearHistoryButton",
                     "DbMaintVacuumButton", "DbMaintExportButton",
                     "DbMaintCsvLabel", "DbMaintCsvBox", "DbMaintDryRunCheck", "DbMaintImportButton",
                     "DbMaintLegacyPathLabel", "DbMaintLegacyPathBox", "DbMaintLegacyDryRunCheck",
                     "DbMaintLegacyImportButton",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnDbMaintSummaryClicked\"", xaml);
        Assert.Contains("Click=\"OnDbMaintClearEventsClicked\"", xaml);
        Assert.Contains("Click=\"OnDbMaintClearHistoryClicked\"", xaml);
        Assert.Contains("Click=\"OnDbMaintVacuumClicked\"", xaml);
        Assert.Contains("Click=\"OnDbMaintExportClicked\"", xaml);
        Assert.Contains("Click=\"OnDbMaintImportClicked\"", xaml);
        Assert.Contains("Click=\"OnDbMaintLegacyImportClicked\"", xaml);
        // 兩個匯入的乾跑預設都要勾。
        Assert.Contains("x:Name=\"DbMaintDryRunCheck\" AutomationProperties.AutomationId=\"DbMaintDryRunCheck\" Content=\"\" IsChecked=\"True\"", xaml);
        Assert.Contains("x:Name=\"DbMaintLegacyDryRunCheck\" AutomationProperties.AutomationId=\"DbMaintLegacyDryRunCheck\" Content=\"\" IsChecked=\"True\"", xaml);
    }

    [Fact]
    public void 資料庫維護走倉儲且匯入有乾跑()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");

        Assert.Contains("new DatabaseMaintenanceRepository(store)", code);
        Assert.Contains("_dbMaint.Summary()", code);
        Assert.Contains("_dbMaint.ClearDoorEvents(", code);
        Assert.Contains("_dbMaint.ClearAuditLog(", code);
        Assert.Contains("_dbMaint.Vacuum()", code);
        Assert.Contains("_dbMaint.ExportDoorEventsCsv()", code);
        Assert.Contains("_dbMaint.ImportDoorEventsCsv(DbMaintCsvBox.Text, DbMaintDryRunCheck.IsChecked == true)", code);
        Assert.Contains("_dbMaint.ImportLegacyDatabase(DbMaintLegacyPathBox.Text, DbMaintLegacyDryRunCheck.IsChecked == true)", code);
        Assert.Contains("void OnDbMaintSummaryClicked(", code);
        Assert.Contains("void OnDbMaintClearEventsClicked(", code);
        Assert.Contains("void OnDbMaintClearHistoryClicked(", code);
        Assert.Contains("void OnDbMaintVacuumClicked(", code);
        Assert.Contains("void OnDbMaintExportClicked(", code);
        Assert.Contains("void OnDbMaintImportClicked(", code);
        Assert.Contains("void OnDbMaintLegacyImportClicked(", code);
        Assert.Contains("catch (ArgumentException ex)", code);
        // 不下發：這一頁不應呼叫任何卡機命令。
        Assert.DoesNotContain("UploadDatabase", code);
    }

    [Fact]
    public void 三語都補齊資料庫維護的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.DbMaintHeading",
                     "Settings.DbMaintHint",
                     "Settings.DbMaintSummary",
                     "Settings.DbMaintSummaryText",
                     "Settings.DbMaintBefore",
                     "Settings.DbMaintBadTime",
                     "Settings.DbMaintClearEvents",
                     "Settings.DbMaintClearHistory",
                     "Settings.DbMaintVacuum",
                     "Settings.DbMaintExport",
                     "Settings.DbMaintExportDone",
                     "Settings.DbMaintCsv",
                     "Settings.DbMaintDryRun",
                     "Settings.DbMaintImport",
                     "Settings.DbMaintLegacyPath",
                     "Settings.DbMaintImportLegacy",
                     "Settings.DbMaintClearDone",
                     "Settings.DbMaintVacuumDone",
                     "Settings.DbMaintImportDone",
                     "Settings.DbMaintFailed",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, Regex.Escape($"[\"{key}\"]")).Count);
        }
    }
}
