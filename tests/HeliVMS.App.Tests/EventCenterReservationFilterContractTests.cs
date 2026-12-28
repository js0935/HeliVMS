using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 事件中心「訪客預約」篩選（§288）：前綴常數、事件平面 SQL、桌面事件中心下拉與三語字串。
/// </summary>
public sealed class EventCenterReservationFilterContractTests
{
    [Fact]
    public void 事件中心類型下拉有訪客預約選項且走前綴查詢()
    {
        var taxonomy = SourceContract.Read("src/HeliVMS.Shared/EventTaxonomy.cs");
        Assert.Contains("AccessVisitorReservationPrefix = \"access_visitor_reservation_\"", taxonomy);

        var repo = SourceContract.Read("src/HeliVMS.Storage/EventLogRepository.cs");
        Assert.Contains("public string? EventTypePrefix { get; init; }", repo);
        Assert.Contains("substr(a.event_type, 1, length($evtpfx)) = $evtpfx", repo);
        Assert.Contains("cmd.Parameters.AddWithValue(\"$evtpfx\", q.EventTypePrefix);", repo);
        Assert.Contains("!string.IsNullOrWhiteSpace(q.EventTypePrefix)", repo);

        var code = SourceContract.Read("src/HeliVMS.App/EventCenterWindow.xaml.cs");
        var types = SourceContract.BodyOf(code, "RefreshTypes");
        Assert.Contains("Localizer.T(\"EventCenter.TypeVisitorReservation\")", types);
        Assert.Contains("Tag = EventTaxonomy.AccessVisitorReservationPrefix", types);

        Assert.Contains("private (string? EventType, string? EventTypePrefix) SelectedTypeFilter()", code);
        Assert.Contains("tag == EventTaxonomy.AccessVisitorReservationPrefix ? (null, tag) : (tag, null)", code);

        var query = SourceContract.BodyOf(code, "BuildQuery");
        Assert.Contains("SelectedTypeFilter()", query);
        Assert.Contains("EventTypePrefix = eventTypePrefix", query);
        var refresh = SourceContract.BodyOf(code, "DoRefresh");
        Assert.Contains("SelectedTypeFilter()", refresh);
        Assert.Contains("EventTypePrefix = eventTypePrefix", refresh);
    }

    [Fact]
    public void 訪客預約篩選標籤三語齊備()
    {
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        Assert.Equal(3, Regex.Matches(i18n, "\\[\"EventCenter\\.TypeVisitorReservation\"\\]").Count);
        Assert.Contains("[\"EventCenter.TypeVisitorReservation\"] = \"訪客預約\"", i18n);
        Assert.Contains("[\"EventCenter.TypeVisitorReservation\"] = \"访客预约\"", i18n);
        Assert.Contains("[\"EventCenter.TypeVisitorReservation\"] = \"Visitor reservations\"", i18n);
    }
}
