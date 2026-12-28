namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面 CSV 匯出契約（§316）：稽核、事件中心、報表三個視窗都吃後端共用的兩個匯出開關
/// （<c>ExportPreferences</c> 的 <c>export.comment_header</c>／<c>export.filename_timestamp</c>），
/// 不能各自寫死檔名或漏掉首行註解。
/// </summary>
public sealed class ExportPreferencesContractTests
{
    [Fact]
    public void 稽核視窗匯出套用時間戳與首行註解開關()
    {
        var body = BodyOf("src/HeliVMS.App/AuditLogWindow.xaml.cs", "OnExportClicked");

        Assert.Contains("ExportPreferences.StampedName(", body);
        Assert.Contains("ExportPreferences.WithCommentHeader(", body);
        Assert.Contains("AuditLogCsv.Render(", body);
    }

    [Fact]
    public void 事件中心匯出套用兩個開關並把註解旗標傳進WriteCsv()
    {
        const string code = "src/HeliVMS.App/EventCenterWindow.xaml.cs";

        var exportBody = BodyOf(code, "OnExportCsvClicked");
        Assert.Contains("ExportPreferences.FilenameTimestampEnabled(", exportBody);
        Assert.Contains("ExportPreferences.CommentHeaderEnabled(", exportBody);
        Assert.Contains("WriteCsv(dlg.FileName, list, _channels.List(), commentHeader)", exportBody);

        Assert.Contains("bool commentHeader = false", SourceContract.Read(code));
        var writeBody = BodyOf(code, "WriteCsv");
        Assert.Contains("ExportPreferences.CommentLine(", writeBody);
    }

    [Fact]
    public void 報表視窗匯出套用兩個開關()
    {
        var body = BodyOf("src/HeliVMS.App/ReportsWindow.xaml.cs", "WriteReportCsv");

        Assert.Contains("ExportPreferences.WithCommentHeader(", body);
        Assert.Contains("ExportPreferences.FilenameTimestampEnabled(", body);
        Assert.Contains("ReportCsv.Build(", body);
    }

    private static string BodyOf(string path, string method)
    {
        var body = SourceContract.BodyOf(SourceContract.Read(path), method);
        Assert.NotEqual(string.Empty, body);
        return body;
    }
}
