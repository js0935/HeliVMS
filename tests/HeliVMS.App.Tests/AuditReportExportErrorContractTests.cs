using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 稽核日誌與報表視窗的查詢／匯出／寄送錯誤路徑契約（§323）。
/// 桌面端沒有 WPF 執行期測試，這裡把住：錯誤要顯示在狀態列而不是讓 UI 崩潰、
/// 範圍顛倒與無資料時不寫檔、匯出要建立目錄並寫 UTF-8 BOM、
/// SMTP 未啟用與寄送失敗只更新狀態列。
/// </summary>
public sealed class AuditReportExportErrorContractTests
{
    private const string AuditCode = "src/HeliVMS.App/AuditLogWindow.xaml.cs";
    private const string ReportsCode = "src/HeliVMS.App/ReportsWindow.xaml.cs";

    [Fact]
    public void 稽核查詢失敗與範圍顛倒都寫狀態列不丟例外()
    {
        var body = BodyOf(AuditCode, "Query");

        Assert.Contains("catch (Exception ex)", body);
        Assert.Contains("Audit.QueryFailed", body);
        Assert.Contains("ex.Message", body);
        Assert.Contains("Audit.RangeInvalid", body);
        Assert.Contains("return;", body);
    }

    [Fact]
    public void 稽核匯出範圍顛倒或無資料時不寫檔()
    {
        var body = BodyOf(AuditCode, "OnExportClicked");
        var invalid = body.IndexOf("Audit.RangeInvalid", StringComparison.Ordinal);
        var noData = body.IndexOf("Audit.NoData", StringComparison.Ordinal);
        var createDir = body.IndexOf("Directory.CreateDirectory", StringComparison.Ordinal);

        Assert.True(invalid > 0 && noData > 0 && createDir > 0);
        Assert.True(invalid < createDir && noData < createDir, "範圍顛倒／無資料要在建立目錄前就返回");
        Assert.Contains("return;", body);
    }

    [Fact]
    public void 稽核匯出失敗會把例外訊息寫進狀態列()
    {
        var body = BodyOf(AuditCode, "OnExportClicked");
        var tail = body[body.IndexOf("catch (Exception ex)", StringComparison.Ordinal)..];

        Assert.Contains("Audit.ExportFailed", tail);
        Assert.Contains("ex.Message", tail);
        Assert.Contains("AuditStatusText.Text", tail);
    }

    [Fact]
    public void 稽核匯出不受畫面筆數上限限制()
    {
        var body = BodyOf(AuditCode, "OnExportClicked");

        Assert.Contains("BuildQuery(limit: 0)", body);
        Assert.DoesNotContain("BuildQuery(limit: 100)", body);
    }

    [Fact]
    public void 報表匯出失敗會把例外訊息寫進狀態列()
    {
        var body = BodyOf(ReportsCode, "OnExportClicked");
        var tail = body[body.IndexOf("catch (Exception ex)", StringComparison.Ordinal)..];

        Assert.Contains("Report.ExportFailed", tail);
        Assert.Contains("ex.Message", tail);
        Assert.Contains("ReportStatusText.Text", tail);
    }

    [Fact]
    public void 報表匯出會建立目錄並寫UTF8BOM()
    {
        var body = BodyOf(ReportsCode, "WriteReportCsv");

        Assert.Contains("Path.Combine(_dataRoot, \"reports\")", body);
        Assert.Contains("Directory.CreateDirectory(dir)", body);
        Assert.Contains("File.WriteAllText(path, csv, new UTF8Encoding(true))", body);
    }

    [Fact]
    public void 報表寄送在SMTP未啟用時只更新狀態列()
    {
        var body = BodyOf(ReportsCode, "OnEmailClicked");

        Assert.Contains("NotificationSettings.Load(_settings)", body);
        Assert.Contains("if (!cfg.SmtpEnabled)", body);
        Assert.Contains("Report.SmtpNotEnabled", body);
        var guard = body[..body.IndexOf("WriteReportCsv", StringComparison.Ordinal)];
        Assert.Contains("return;", guard);
    }

    [Fact]
    public void 報表寄送失敗與例外都寫狀態列不讓UI崩潰()
    {
        var body = BodyOf(ReportsCode, "OnEmailClicked");

        Assert.Contains("Report.EmailFailed", body);
        var tail = body[body.IndexOf("catch (Exception ex)", StringComparison.Ordinal)..];
        Assert.Contains("Report.EmailFailedDetail", tail);
        Assert.Contains("ex.Message", tail);
        Assert.Contains("ReportStatusText.Text", tail);
    }

    [Fact]
    public void 錯誤狀態鍵在三語系都有定義()
    {
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        string[] keys =
        [
            "Audit.QueryFailed",
            "Audit.ExportFailed",
            "Audit.RangeInvalid",
            "Audit.NoData",
            "Report.ExportFailed",
            "Report.SmtpNotEnabled",
            "Report.EmailFailed",
            "Report.EmailFailedDetail",
        ];

        foreach (var key in keys)
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\"{Regex.Escape(key)}\"").Count);
        }
    }

    private static string BodyOf(string path, string method)
    {
        var body = SourceContract.BodyOf(SourceContract.Read(path), method);
        Assert.NotEqual(string.Empty, body);
        return body;
    }
}
