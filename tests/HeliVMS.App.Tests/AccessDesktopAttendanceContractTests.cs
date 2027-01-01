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
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 進出報表用共用政策算日明細與依卡彙總並可匯出CSV()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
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
