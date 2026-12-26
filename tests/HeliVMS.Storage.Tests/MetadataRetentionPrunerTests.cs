using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 中繼資料保管期限清理（警報事件／事件錄音／稽核日誌）：桌面與 WebApi 兩條保留迴圈共用。
/// 這些表過去只寫不刪（事件錄音又因沒有外鍵而成為孤兒），必須能依天數汰除、且天數為 0 時不動。
/// </summary>
public sealed class MetadataRetentionPrunerTests
{
    private static SqliteStore NewStore()
    {
        var store = new SqliteStore(Path.Combine(Path.GetTempPath(), $"hv-mrp-{Guid.NewGuid():N}.db"));
        store.Initialize();
        store.Execute(
            """
            INSERT INTO channels (device_id, name, main_rtsp, sub_rtsp, codec, audio_enabled, audio_encoder)
            VALUES (NULL, 'ch1', 'rtsp://127.0.0.1:8554/ch1', NULL, 'h264', 0, 'copy');
            """);
        return store;
    }

    private static long Count(SqliteStore store, string table)
        => store.Query<long>($"SELECT COUNT(*) FROM {table};", r => r.Read() ? r.GetInt64(0) : 0);

    [Fact]
    public void 設定鍵與預設值是不可變的持久化契約()
    {
        // 這些鍵會寫進 settings 表成為持久資料；若被悄悄改名，既有部署的保管天數會被默默忽略
        // （改回預設值），而且不會有任何錯誤。改動必須是有意識的，並同步 WebApi 的驗證與文件。
        Assert.Equal("alarm.retention.days", MetadataRetentionPruner.AlarmDaysKey);
        Assert.Equal("audit.retention.days", MetadataRetentionPruner.AuditDaysKey);
        Assert.Equal("access.retention.days", MetadataRetentionPruner.DoorEventDaysKey);
        Assert.Equal(365, MetadataRetentionPruner.DefaultDays);
        Assert.Equal(365, MetadataRetentionPruner.DefaultAccessDays);
    }

    [Fact]
    public void Prune_依天數清除中繼資料並保留近期項()
    {
        using var store = NewStore();
        var alarms = new AlarmEventRepository(store);
        var audio = new EventAudioRepository(store);
        var audit = new AuditLogRepository(store);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        var oldAlarm = alarms.Insert(1, "motion", now.AddDays(-100), detail: "old");
        var newAlarm = alarms.Insert(1, "motion", now.AddMinutes(-5), detail: "new");
        audio.Save(oldAlarm, 1, now.AddDays(-100), 1000, "audio/ogg", [1, 2, 3]);
        audio.Save(newAlarm, 1, now.AddMinutes(-5), 1000, "audio/ogg", [4, 5, 6]);
        audit.Record("system", "config.change", AuditCategories.Config, occurredAtUtc: now.AddDays(-100));
        audit.Record("system", "config.change", AuditCategories.Config, occurredAtUtc: now.AddMinutes(-5));

        var result = MetadataRetentionPruner.Prune(store, now, alarmDays: 30, auditDays: 30);

        Assert.Equal(1, result.AlarmPurged);
        Assert.Equal(1, result.AudioPurged);
        Assert.Equal(1, result.AuditPurged);
        Assert.Null(audio.GetByEvent(oldAlarm));
        Assert.NotNull(audio.GetByEvent(newAlarm));
        Assert.Equal(1, audit.Count(new AuditLogQuery { Action = "config.change" }));
    }

    [Fact]
    public void Prune_天數為零時不清除任何項目()
    {
        using var store = NewStore();
        var alarms = new AlarmEventRepository(store);
        var audio = new EventAudioRepository(store);
        var audit = new AuditLogRepository(store);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        var oldAlarm = alarms.Insert(1, "motion", now.AddDays(-3650), detail: "old");
        audio.Save(oldAlarm, 1, now.AddDays(-3650), 1000, "audio/ogg", [7, 8, 9]);
        audit.Record("system", "config.change", AuditCategories.Config, occurredAtUtc: now.AddDays(-3650));

        var result = MetadataRetentionPruner.Prune(store, now, alarmDays: 0, auditDays: 0);

        Assert.Equal(0, result.AlarmPurged);
        Assert.Equal(0, result.AudioPurged);
        Assert.Equal(0, result.AuditPurged);
        Assert.Equal(1, Count(store, "alarm_events"));
        Assert.Equal(1, Count(store, "event_audio"));
        Assert.Equal(1, audit.Count(new AuditLogQuery { Action = "config.change" }));
    }

    [Fact]
    public void Prune_依門禁天數清除刷卡事件與過期心跳並保留近期項()
    {
        using var store = NewStore();
        var doors = new DoorEventRepository(store);
        var heartbeats = new AccessHeartbeatRepository(store);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        doors.Insert(1, 1, "OLD-CARD", "In", true, "ok", now.AddDays(-100));
        doors.Insert(1, 1, "NEW-CARD", "In", true, "ok", now.AddMinutes(-5));
        heartbeats.Record(AccessHeartbeatKind.Device, 1, ok: true, now.AddDays(-100));
        heartbeats.Record(AccessHeartbeatKind.Door, 1, ok: true, now.AddDays(-100));
        heartbeats.Record(AccessHeartbeatKind.Device, 2, ok: true, now.AddMinutes(-5));

        var result = MetadataRetentionPruner.Prune(store, now, alarmDays: 0, auditDays: 0, accessDays: 30);

        Assert.Equal(1, result.DoorEventPurged);
        Assert.Equal(2, result.HeartbeatPurged);
        Assert.Empty(doors.Query(new DoorEventQuery(CardId: "OLD-CARD")));
        Assert.Single(doors.Query(new DoorEventQuery(CardId: "NEW-CARD")));
        Assert.Null(heartbeats.Get(AccessHeartbeatKind.Device, 1));
        Assert.Null(heartbeats.Get(AccessHeartbeatKind.Door, 1));
        Assert.NotNull(heartbeats.Get(AccessHeartbeatKind.Device, 2));
    }

    [Fact]
    public void Prune_門禁天數為零時不清門禁資料()
    {
        using var store = NewStore();
        var doors = new DoorEventRepository(store);
        var heartbeats = new AccessHeartbeatRepository(store);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        doors.Insert(1, 1, "ANCIENT", "In", true, "ok", now.AddDays(-3650));
        heartbeats.Record(AccessHeartbeatKind.Device, 1, ok: true, now.AddDays(-3650));

        var result = MetadataRetentionPruner.Prune(store, now, alarmDays: 0, auditDays: 0, accessDays: 0);

        Assert.Equal(0, result.DoorEventPurged);
        Assert.Equal(0, result.HeartbeatPurged);
        Assert.Single(doors.Query(new DoorEventQuery(CardId: "ANCIENT")));
        Assert.NotNull(heartbeats.Get(AccessHeartbeatKind.Device, 1));
    }

    [Fact]
    public void access類別的稽核沿用稽核日誌天數而不是門禁天數()
    {
        using var store = NewStore();
        var doors = new DoorEventRepository(store);
        var audit = new AuditLogRepository(store);
        var now = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

        doors.Insert(1, 1, "OLD-DOOR", "In", true, "ok", now.AddDays(-100));
        audit.Record("system", "access.door.create", AuditCategories.Access, occurredAtUtc: now.AddDays(-100));

        // 門禁天數 30、稽核天數 0：門禁事件要清，access 稽核必須留著（它歸稽核日誌管）。
        var first = MetadataRetentionPruner.Prune(store, now, alarmDays: 0, auditDays: 0, accessDays: 30);
        Assert.Equal(1, first.DoorEventPurged);
        Assert.Equal(0, first.AuditPurged);
        Assert.Equal(1, audit.Count(new AuditLogQuery { Category = AuditCategories.Access }));

        // 反過來：稽核天數 30、門禁天數 0 → 只清 access 稽核，門禁資料不動。
        doors.Insert(1, 1, "OLD-DOOR-2", "In", true, "ok", now.AddDays(-100));
        var second = MetadataRetentionPruner.Prune(store, now, alarmDays: 0, auditDays: 30, accessDays: 0);
        Assert.Equal(1, second.AuditPurged);
        Assert.Equal(0, second.DoorEventPurged);
        Assert.Single(doors.Query(new DoorEventQuery(CardId: "OLD-DOOR-2")));
        Assert.Equal(0, audit.Count(new AuditLogQuery { Category = AuditCategories.Access }));
    }
}
