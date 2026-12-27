using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面進出報表子頁（§192，對齊 §179／§180）：唯讀日明細＋依卡彙總，查詢與 CSV 匯出都用 Storage
/// 的共用政策（AccessAttendancePolicy／AccessAttendanceCsv），區間上限 92 天，三語齊備。
/// </summary>
public sealed class AccessDesktopAttendanceContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] Keys =
    [
        "Settings.AccessSubAttendance",
        "Settings.AccessAttendanceHeading",
        "Settings.AccessAttendanceFromLabel",
        "Settings.AccessAttendanceToLabel",
        "Settings.AccessAttendanceQuery",
        "Settings.AccessAttendanceExport",
        "Settings.AccessAttendanceRangeInvalid",
        "Settings.AccessAttendanceLoaded",
        "Settings.AccessAttendanceEmpty",
        "Settings.AccessAttendanceExported",
        "Settings.AccessAttendanceFailed",
        "Settings.AccessColAttDate",
        "Settings.AccessColAttFirstIn",
        "Settings.AccessColAttLastOut",
        "Settings.AccessColAttIn",
        "Settings.AccessColAttOut",
        "Settings.AccessColAttDenied",
        "Settings.AccessColAttSpan",
        "Settings.AccessColAttTotalSpan",
        "Settings.AccessColAttDays",
    ];

    [Fact]
    public void 門禁頁有進出報表子頁與查詢匯出接線()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"AccessSubAttendanceButton\"", xaml);
        Assert.Contains("Tag=\"9\" Click=\"OnAccessSubPageClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessAttendancePanel\"", xaml);
        Assert.Contains("x:Name=\"AccessAttendanceFromBox\"", xaml);
        Assert.Contains("x:Name=\"AccessAttendanceToBox\"", xaml);
        Assert.Contains("Click=\"OnAccessQueryAttendanceClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessExportAttendanceClicked\"", xaml);
        Assert.Contains("x:Name=\"AccessAttendanceDayList\"", xaml);
        Assert.Contains("x:Name=\"AccessAttendanceCardList\"", xaml);
        Assert.Contains("x:Name=\"AccessAttendanceStatusText\"", xaml);

        var code = SourceContract.Read(Code);
        var sub = SourceContract.BodyOf(code, "ShowAccessSubPage");
        Assert.Contains("AccessAttendancePanel.Visibility = page == 9", sub);
        Assert.Contains("AccessSubAttendanceButton.Background = page == 9", sub);
        Assert.Contains("ReloadAccessAttendancePage();", SourceContract.BodyOf(code, "ReloadAccessPage"));
        Assert.Contains("ReloadAccessAttendancePage();", SourceContract.BodyOf(code, "OnAccessQueryAttendanceClicked"));
        Assert.Contains("TryResolveAttendanceRange()", SourceContract.BodyOf(code, "OnAccessExportAttendanceClicked"));
    }

    [Fact]
    public void 進出報表用共用政策算日明細與依卡彙總並可匯出CSV()
    {
        var code = SourceContract.Read(Code);
        var reload = SourceContract.BodyOf(code, "ReloadAccessAttendancePage");
        Assert.False(string.IsNullOrEmpty(reload));
        Assert.Contains("_accessEvents.Query(new DoorEventQuery(FromUtc: range.FromUtc, ToUtc: range.ToUtc, Limit: 50_000))", reload);
        Assert.Contains("AccessAttendancePolicy.Build(rows, range.Offset)", reload);
        Assert.Contains("AccessAttendancePolicy.BuildCardSummary(days)", reload);
        Assert.Contains("Settings.AccessAttendanceLoaded", reload);
        Assert.Contains("Settings.AccessAttendanceEmpty", reload);
        Assert.Contains("Settings.AccessAttendanceFailed", reload);

        var range = SourceContract.BodyOf(code, "TryResolveAttendanceRange");
        Assert.Contains("AccessAttendancePolicy.MaxRangeDays", range);
        Assert.Contains("DateTime.SpecifyKind(fromDate, DateTimeKind.Local).ToUniversalTime()", range);
        Assert.Contains("toDate.AddDays(1)", range);
        Assert.Contains("Settings.AccessAttendanceRangeInvalid", range);

        var export = SourceContract.BodyOf(code, "OnAccessExportAttendanceClicked");
        Assert.Contains("AccessAttendanceCsv.Render(days, cards, \"all\")", export);
        Assert.Contains("new UTF8Encoding(true)", export);
        Assert.Contains("Path.Combine(_dataRoot, \"attendance\")", export);
        Assert.Contains("Settings.AccessAttendanceExported", export);

        var localize = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.AccessSubAttendance", localize);
        Assert.Contains("Settings.AccessAttendanceHeading", localize);
        Assert.Contains("Settings.AccessColAttTotalSpan", localize);
    }

    [Fact]
    public void 進出報表子頁字串三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in Keys)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
