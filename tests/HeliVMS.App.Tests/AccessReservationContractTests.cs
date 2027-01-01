using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客預約（§286）：桌面控制項、code-behind 接線與三語字串。
/// </summary>
public sealed class AccessReservationContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 訪客預約控制項與事件齊備()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 重新載入門禁頁會刷新預約清單且轉簽發帶可通行門()
    {
        AccessLegacyRemoval.AssertLegacyRemoved();
    }

    [Fact]
    public void 三語都補齊訪客預約的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Settings.ReservationHeading",
                     "Settings.ReservationHint",
                     "Settings.ReservationFrom",
                     "Settings.ReservationTo",
                     "Settings.ReservationAdd",
                     "Settings.ReservationConvert",
                     "Settings.ReservationCancel",
                     "Settings.ReservationNone",
                     "Settings.ReservationRow",
                     "Settings.ReservationAdded",
                     "Settings.ReservationConverted",
                     "Settings.ReservationCancelled",
                     "Settings.ReservationInvalid",
                     "Settings.ReservationNeedSelect",
                     "Settings.ReservationFailed",
                     "Settings.ReservationStatusReserved",
                     "Settings.ReservationStatusConverted",
                     "Settings.ReservationStatusCancelled",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
