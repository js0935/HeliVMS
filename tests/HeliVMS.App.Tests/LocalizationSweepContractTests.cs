using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §472 全域代碼在地化巡檢：警報管理器的「類型」欄、稽核日誌的類別／動作／目標／詳情、
/// 容錯視窗角色、匯出中心工作狀態、地圖資訊卡與時間軸事件類型、播放事件類型篩選、
/// 智慧牆看板事件類型與優先序、法證檢索狀態、系統健康診斷事件類型與優先序，
/// 全部改走 <c>EventTypeText.Label</c>／<c>IdentifierText</c>／<c>EventDetailText</c>／Alarm 狀態與優先序對照。
/// </summary>
public sealed class LocalizationSweepContractTests
{
    [Fact]
    public void 各視窗殘餘原始代碼都改走在地化對照()
    {
        var alarmManager = SourceContract.Read("src/HeliVMS.App/AlarmManagerWindow.xaml.cs");
        Assert.Contains("TypeLabel = EventTypeText.Label(r.EventType),", alarmManager);

        var audit = SourceContract.Read("src/HeliVMS.App/AuditLogWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "CategoryLabel(e.Category),",
                     "ActionLabel(e.Action),",
                     "TargetLabel(e.TargetType, e.TargetId),",
                     "DetailLabel(e.Detail));",
                     "IdentifierText.Label(Localizer.Lang, action)",
                     "EventDetailText.Format(Localizer.Lang, detail)",
                 })
        {
            Assert.Contains(needle, audit);
        }

        var failover = SourceContract.Read("src/HeliVMS.App/FailoverWindow.xaml.cs");
        Assert.Contains("RoleLabel(status.Role),", failover);
        Assert.Contains("FailoverRole.Leader => Localizer.T(\"Failover.RoleLeader\")", failover);

        var exportCenter = SourceContract.Read("src/HeliVMS.App/ExportCenterWindow.xaml.cs");
        Assert.Contains("JobStatusLabel(j.Status)", exportCenter);
        Assert.Contains("IdentifierText.TryLabel(Localizer.Lang, status, out var label) ? label : status", exportCenter);

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        Assert.Contains("EventTypeText.Label(e.EventType),", map);
        Assert.Contains("EventDetailText.Format(Localizer.Lang, e.Detail)", map);
        Assert.Contains("EventTypeText.Label(alarm.EventType));", map);

        var playback = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml.cs");
        Assert.Contains("Content = EventTypeText.Label(type), Tag = type", playback);
        Assert.Contains("EventTypeText.Label(e.EventType),", playback);

        var smartwall = SourceContract.Read("src/HeliVMS.App/SmartwallWindow.xaml.cs");
        Assert.Contains("EventType = EventTypeText.Label(c.EventType),", smartwall);
        Assert.Contains("Priority = PriorityLabel(c.Priority),", smartwall);
        Assert.Contains("Localizer.T(\"AlarmPriority.\" + priority)", smartwall);

        var search = SourceContract.Read("src/HeliVMS.App/SearchWindow.xaml.cs");
        Assert.Contains("StatusLabel(h.Status))).ToList();", search);
        Assert.Contains("Localizer.T(\"AlarmStatus.\" + status)", search);

        var health = SourceContract.Read("src/HeliVMS.App/SystemHealthWindow.xaml.cs");
        Assert.Contains("EventTypeText.Label(e.EventType),", health);
        Assert.Contains("PriorityLabel(e.Priority),", health);
        Assert.Contains("EventDetailText.Format(Localizer.Lang, e.Detail)", health);

        var center = SourceContract.Read("src/HeliVMS.App/EventCenterWindow.xaml.cs");
        Assert.Contains("var type = EventTypeText.Label(ev.Code);", center);
        Assert.DoesNotContain("ev.IsAudit ? ev.Code", center);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[] { "Failover.RoleNone", "Failover.RoleLeader", "Failover.RoleStandby", "ExportCenter.JobSha", "ExportCenter.JobError" })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(i18n, $"\\[\"{key}\"\\]").Count);
        }

        foreach (var token in new[] { "queued", "running", "cancelled", "pending" })
        {
            Assert.True(IdentifierText.TryLabel("zh-Hant", token, out _), token);
        }
    }
}
