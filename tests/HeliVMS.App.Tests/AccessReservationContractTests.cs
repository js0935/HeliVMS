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
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var name in new[]
                 {
                     "AccessReservationHeading", "AccessReservationHint",
                     "AccessReservationNameLabel", "AccessReservationNameBox",
                     "AccessReservationCompanyLabel", "AccessReservationCompanyBox",
                     "AccessReservationHostLabel", "AccessReservationHostBox",
                     "AccessReservationFromLabel", "AccessReservationFromBox",
                     "AccessReservationToLabel", "AccessReservationToBox",
                     "AccessReservationAddButton", "AccessReservationConvertButton",
                     "AccessReservationCancelButton", "AccessReservationList", "AccessReservationStatus",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("Click=\"OnAccessReservationAddClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessReservationConvertClicked\"", xaml);
        Assert.Contains("Click=\"OnAccessReservationCancelClicked\"", xaml);

        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("private readonly AccessVisitorReservationRepository _reservations;", code);
        Assert.Contains("_reservations = new AccessVisitorReservationRepository(store);", code);
        Assert.Contains("void ReloadAccessReservations()", code);
        Assert.Contains("_reservations.Add(", code);
        Assert.Contains("_reservations.Convert(row.Id, cardNo: null, createCard: true, doorIds: doorIds)", code);
        Assert.Contains("_reservations.Cancel(row.Id)", code);
        Assert.Contains("\"access.visitor_reservation.create\"", code);
        Assert.Contains("\"access.visitor_reservation.convert\"", code);
        Assert.Contains("\"access.visitor_reservation.cancel\"", code);
        Assert.Contains("ReservationStatusLabel(", code);
        Assert.Contains("Settings.ReservationConverted", code);
        Assert.Contains("Settings.ReservationNeedSelect", code);
    }

    [Fact]
    public void 重新載入門禁頁會刷新預約清單且轉簽發帶可通行門()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var pageStart = code.IndexOf("private void ReloadAccessPage()", StringComparison.Ordinal);
        Assert.True(pageStart > 0);
        var pageBody = code.Substring(pageStart, Math.Min(1800, code.Length - pageStart));
        Assert.Contains("ReloadAccessReservations();", pageBody);

        var convertStart = code.IndexOf("private void OnAccessReservationConvertClicked(", StringComparison.Ordinal);
        Assert.True(convertStart > 0);
        var convertBody = code.Substring(convertStart, Math.Min(1600, code.Length - convertStart));
        Assert.Contains("AccessVisitorDoorsList.SelectedItems.OfType<AccessChoice>()", convertBody);
        Assert.Contains("ReloadAccessVisitors();", convertBody);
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
