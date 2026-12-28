using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面設定中心匯出偏好（§318）：一般頁新增「匯出設定」兩個核取方塊（首行註解、檔名時間戳），
/// 寫的是與 Web 設定中心共用的 <c>export.comment_header</c>／<c>export.filename_timestamp</c> 設定鍵
/// （<see cref="ExportPreferences"/>），三語系字串齊全。
/// </summary>
public sealed class SettingsExportPreferencesContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.ExportPreferencesSection",
        "Settings.ExportCommentHeaderLabel",
        "Settings.ExportFilenameTimestampLabel",
        "Settings.ApplyExportPreferencesTip",
        "Settings.ExportPreferencesHint",
        "Settings.ExportPreferencesApplied",
    ];

    [Fact]
    public void 設定中心有兩個匯出開關核取方塊與套用按鈕()
    {
        var xaml = SourceContract.Read(Xaml);

        Assert.Contains("x:Name=\"ExportCommentHeaderCheck\"", xaml);
        Assert.Contains("x:Name=\"ExportFilenameTimestampCheck\"", xaml);
        Assert.Contains("x:Name=\"ApplyExportPreferencesButton\"", xaml);
        Assert.Contains("Click=\"OnApplyExportPreferencesClicked\"", xaml);
        Assert.Contains("x:Name=\"ExportPreferencesStatusText\"", xaml);
        Assert.Contains("x:Name=\"GeneralExportSectionTitle\"", xaml);
    }

    [Fact]
    public void 載入與套用都走ExportPreferences共用設定鍵()
    {
        var code = SourceContract.Read(Code);

        var reload = SourceContract.BodyOf(code, "ReloadExportPreferences");
        Assert.Contains("ExportPreferences.CommentHeaderEnabled(_settings)", reload);
        Assert.Contains("ExportPreferences.FilenameTimestampEnabled(_settings)", reload);

        var apply = SourceContract.BodyOf(code, "OnApplyExportPreferencesClicked");
        Assert.Contains("ExportPreferences.Save(", apply);
        Assert.Contains("ExportCommentHeaderCheck.IsChecked == true", apply);
        Assert.Contains("ExportFilenameTimestampCheck.IsChecked == true", apply);
        Assert.Contains("Localizer.T(\"Settings.ExportPreferencesApplied\")", apply);

        // 切到一般頁時重讀目前值（方法定義不含分號，出現分號即呼叫點）。
        Assert.Contains("ReloadExportPreferences();", code);
    }

    [Fact]
    public void 匯出設定的標題與提示都套用三語系字串()
    {
        var code = SourceContract.Read(Code);
        var applyI18n = SourceContract.BodyOf(code, "ApplyI18n");

        Assert.Contains("Localizer.T(\"Settings.ExportPreferencesSection\")", applyI18n);
        Assert.Contains("Localizer.T(\"Settings.ExportCommentHeaderLabel\")", applyI18n);
        Assert.Contains("Localizer.T(\"Settings.ExportFilenameTimestampLabel\")", applyI18n);
        Assert.Contains("Localizer.T(\"Settings.ApplyExportPreferencesTip\")", applyI18n);
        Assert.Contains("Localizer.T(\"Settings.ExportPreferencesHint\")", applyI18n);

        foreach (var key in Keys)
        {
            var zhHant = I18n.Get("zh-Hant", key);
            var zhHans = I18n.Get("zh-Hans", key);
            var en = I18n.Get("en", key);
            Assert.NotEqual(key, zhHant);
            Assert.NotEqual(key, zhHans);
            Assert.NotEqual(key, en);
            Assert.NotEqual(zhHant, en);
        }
    }

    [Fact]
    public void 匯出偏好鍵與桌面匯出讀的是同一組設定()
    {
        Assert.Equal("export.comment_header", ExportPreferences.CommentHeaderKey);
        Assert.Equal("export.filename_timestamp", ExportPreferences.FilenameTimestampKey);

        // 桌面三個 CSV 匯出視窗都吃同一份 ExportPreferences（§316 契約已釘，這裡再確認鍵沒被改名）。
        var audit = SourceContract.Read("src/HeliVMS.App/AuditLogWindow.xaml.cs");
        Assert.Contains("ExportPreferences.WithCommentHeader(_settings, AuditLogCsv.Render(rows))", audit);
        Assert.Contains("ExportPreferences.StampedName(_settings, \"audit\", DateTime.UtcNow)", audit);
    }
}
