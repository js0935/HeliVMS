namespace HeliVMS.Storage;

/// <summary>中繼資料保留清理結果（警報事件／事件錄音／稽核日誌／門禁事件／門禁心跳的刪除筆數）。</summary>
public readonly record struct MetadataRetentionResult(
    long AlarmPurged,
    long AudioPurged,
    long AuditPurged,
    long DoorEventPurged = 0,
    long HeartbeatPurged = 0);

/// <summary>
/// 中繼資料保管期限清理（不涉及錄影檔）：依保管天數刪除過期的警報事件、事件錄音與稽核日誌。
///
/// 抽成單一入口是因為桌面與 WebApi 兩條保留迴圈都要做這件事，而它們各自持有不同的
/// <see cref="SqliteStore"/> 執行個體。放在 Storage 是因為這裡只碰資料庫、不碰檔案系統。
///
/// 事件錄音（event_audio）掛在警報事件上卻沒有指向 alarm_events 的外鍵，刪事件不會連帶刪錄音，
/// 所以兩者共用同一條警報保管期限；稽核日誌另有自己的保管期限（0＝永久保留）。
/// </summary>
public static class MetadataRetentionPruner
{
    /// <summary>警報事件（連同事件錄音）保管天數設定鍵。WebApi 與桌面保留迴圈共用同一把鍵。</summary>
    public const string AlarmDaysKey = "alarm.retention.days";

    /// <summary>稽核日誌保管天數設定鍵。WebApi 與桌面保留迴圈共用同一把鍵。</summary>
    public const string AuditDaysKey = "audit.retention.days";

    /// <summary>
    /// 門禁資料（<c>door_events</c> 與過期的 <c>access_heartbeats</c>）保管天數設定鍵（§156）。
    /// WebApi 與桌面保留迴圈共用同一把鍵；access 類別的稽核仍沿用 <see cref="AuditDaysKey"/>。
    /// </summary>
    public const string DoorEventDaysKey = "access.retention.days";

    /// <summary>未設定時的預設保管天數（一年）。</summary>
    public const int DefaultDays = 365;

    /// <summary>門禁資料未設定時的預設保管天數（一年，與警報／稽核一致）。</summary>
    public const int DefaultAccessDays = 365;

    /// <summary>
    /// 依 <paramref name="alarmDays"/> 清警報事件與事件錄音、依 <paramref name="auditDays"/> 清稽核日誌、
    /// 依 <paramref name="accessDays"/> 清門禁刷卡事件與過期的門禁心跳列。
    /// 天數 &lt;= 0 時該項不清理（永久保留）；<paramref name="accessDays"/> 預設 0（未指定＝不動門禁資料）。
    /// </summary>
    public static MetadataRetentionResult Prune(
        SqliteStore store,
        DateTime nowUtc,
        int alarmDays,
        int auditDays,
        int accessDays = 0)
    {
        var alarmPurged = alarmDays > 0
            ? new AlarmEventRepository(store).DeleteOlderThan(nowUtc.AddDays(-alarmDays))
            : 0;

        // 事件錄音沒有外鍵，刪事件不會連帶刪錄音；用同一條保管期限按 started_at_utc 清，
        // 連事件早已汰除的孤兒錄音也一併帶走。
        var audioPurged = alarmDays > 0
            ? new EventAudioRepository(store).PruneOlderThan(nowUtc.AddDays(-alarmDays))
            : 0;

        var auditPurged = auditDays > 0
            ? new AuditLogRepository(store).PruneOlderThan(nowUtc.AddDays(-auditDays))
            : 0;

        // 門禁刷卡事件（door_events）與過期的門禁心跳列（access_heartbeats；已刪除的控制器／刷卡機留下的殘列）。
        // access 類別的稽核不在這裡，沿用稽核日誌的保管天數。
        var accessCutoff = accessDays > 0 ? nowUtc.AddDays(-accessDays) : default;
        var doorEventPurged = accessDays > 0
            ? new DoorEventRepository(store).DeleteOlderThan(accessCutoff)
            : 0;
        var heartbeatPurged = accessDays > 0
            ? new AccessHeartbeatRepository(store).PruneStaleBefore(accessCutoff)
            : 0;

        return new MetadataRetentionResult(alarmPurged, audioPurged, auditPurged, doorEventPurged, heartbeatPurged);
    }
}
