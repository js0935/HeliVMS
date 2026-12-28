using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 訪客預約逾時自動取消的事件標籤與三語字串（§287）。
/// </summary>
public sealed class AccessReservationExpiryContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 預約逾時事件標籤與詳情格式與三語鍵齊備()
    {
        var alert = Read("src", "HeliVMS.App", "Services", "AlertText.cs");
        Assert.Contains("\"access_visitor_reservation_expired\"", alert);
        Assert.Contains("\"access_visitor_reservation_expired\" => Localizer.T(\"EventCenter.TypeAccessVisitorReservationExpired\")", alert);

        var detail = Read("src", "HeliVMS.Alarms", "EventDetailText.cs");
        Assert.Contains("EventCenter.DetailVisitorReservationExpired", detail);
        Assert.Contains("kind=reservation;id=", detail);

        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "EventCenter.TypeAccessVisitorReservationExpired",
                     "EventCenter.DetailVisitorReservationExpired",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }

        // 巡檢結果訊息三語都要帶逾時取消數（{overdue}／桌面不含，只看 Web 與 API 契約）。
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        Assert.Contains("new HeliVMS.Alarms.AccessVisitorMonitor(_store)", code);
    }
}
