namespace HeliVMS.App.Tests;

/// <summary>
/// §348 桌面系統健康視窗：接上 <c>SystemHealthDiagnosticsService</c> 顯示 DB 大小／磁碟／錄影保留／最近錯誤事件，
/// 與 Web 健康檢查面板一致；三語鍵與資料庫連線傳遞皆由契約測試守門。
/// </summary>
public sealed class SystemHealthDiagnosticsContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 系統健康視窗接上診斷服務並傳入資料庫連線()
    {
        var xaml = Read("src", "HeliVMS.App", "SystemHealthWindow.xaml");
        Assert.Contains("x:Name=\"HealthDiagnosticsText\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"HealthDiagnosticsText\"", xaml);

        var code = Read("src", "HeliVMS.App", "SystemHealthWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "public SystemHealthWindow(SqliteStore? store = null)",
                     "new SystemHealthDiagnosticsService(store)",
                     "void RefreshDiagnostics()",
                     "GetReport()",
                     "Health.Diagnostics",
                     "Health.DiagnosticsError",
                     "Health.DiagnosticsNone",
                     "Health.DiagnosticsFailed",
                     "Health.DiagnosticsUnavailable",
                     "r.DatabaseBytes",
                     "r.Disk.FreeBytes",
                     "r.Disk.FreePercent",
                     "r.Recording.RecordingsBytes",
                     "r.Recording.RecordingsFiles",
                     "r.Recording.FinalSegments",
                     "r.RecentErrors",
                 })
        {
            Assert.Contains(needle, code);
        }

        var main = Read("src", "HeliVMS.App", "MainWindow.xaml.cs");
        Assert.Contains("new SystemHealthWindow(_store)", main);
        var settings = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("new SystemHealthWindow(_store)", settings);
    }

    [Fact]
    public void 三語都補齊健康診斷的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Health.Diagnostics",
                     "Health.DiagnosticsError",
                     "Health.DiagnosticsNone",
                     "Health.DiagnosticsFailed",
                     "Health.DiagnosticsUnavailable",
                 })
        {
            Assert.Equal(3, i18n.Split($"\"{key}\"").Length - 1);
        }
    }

    [Fact]
    public void 桌面與Web健康檢查欄位一致()
    {
        var desktop = Read("src", "HeliVMS.App", "SystemHealthWindow.xaml.cs");
        var web = Read("src", "HeliVMS.Web", "app.js");
        Assert.Contains("/api/health", web);
        Assert.Contains("access.healthSummary", web);
        Assert.Contains("recentErrors", web);

        foreach (var field in new[] { "DatabaseBytes", "Disk", "Recording", "RecentErrors" })
        {
            Assert.Contains(field, desktop);
        }

        var api = Read("src", "HeliVMS.WebApi", "ApiEndpoints.cs");
        Assert.Contains("record HealthResponse", api);
        Assert.Contains("DatabaseBytes", api);
        Assert.Contains("HealthDiskBody", api);
        Assert.Contains("HealthRetentionBody", api);
        Assert.Contains("HealthErrorBody", api);
    }
}
