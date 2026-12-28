namespace HeliVMS.Shared;

public static class EventTaxonomy
{
    public const string Manual = "manual";
    public const string Schedule = "schedule";
    public const string Motion = "motion";
    public const string Sensor = "sensor";
    public const string Shelter = "shelter";
    public const string Tripwire = "tripwire";
    public const string Perimeter = "perimeter";
    public const string SmartMotion = "smart_motion";
    public const string Offline = "offline";
    public const string Online = "online";
    public const string System = "system";

    /// <summary>門禁控制器離線（§155；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessDeviceOffline = "access_device_offline";

    /// <summary>門禁控制器恢復（§155）。</summary>
    public const string AccessDeviceOnline = "access_device_online";

    /// <summary>門禁刷卡機離線（§155）。</summary>
    public const string AccessDoorOffline = "access_door_offline";

    /// <summary>門禁刷卡機恢復（§155）。</summary>
    public const string AccessDoorOnline = "access_door_online";

    /// <summary>門禁卡片即將到期（§165；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessCardExpiring = "access_card_expiring";

    /// <summary>門禁卡片已過期（§165）。</summary>
    public const string AccessCardExpired = "access_card_expired";

    /// <summary>消防／緊急全開（§167；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessEmergencyRelease = "access_emergency_release";

    /// <summary>緊急全開解除（§167）。</summary>
    public const string AccessEmergencyClear = "access_emergency_clear";

    /// <summary>刷卡被拒（§172；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessDenied = "access_denied";

    /// <summary>刷卡機時鐘偏差超過門檻（§184；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessClockDrift = "access_clock_drift";

    /// <summary>門禁設定自動備份連續失敗達門檻（§270；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessConfigBackupFailed = "access_config_backup_failed";

    /// <summary>刷卡樓層權限不足（§276；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessFloorDenied = "access_floor_denied";

    /// <summary>門禁異常偵測發現異常（§278；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessAnomalyDetected = "access_anomaly_detected";

    /// <summary>反脅迫：刷卡帶入脅迫碼（§280；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessCoercion = "access_coercion";

    /// <summary>訪客臨時卡即將到期（§282；事件沒有頻道，channel_id 為 NULL）。</summary>
    public const string AccessVisitorExpiring = "access_visitor_expiring";

    /// <summary>訪客臨時卡已到期失效（§282）。</summary>
    public const string AccessVisitorExpired = "access_visitor_expired";

    /// <summary>訪客簽到（§282）。</summary>
    public const string AccessVisitorCheckIn = "access_visitor_checkin";

    /// <summary>訪客簽離（§282）。</summary>
    public const string AccessVisitorCheckOut = "access_visitor_checkout";

    /// <summary>訪客預約逾時未到自動取消（§287）。</summary>
    public const string AccessVisitorReservationExpired = "access_visitor_reservation_expired";

    /// <summary>訪客預約相關事件的代碼前綴（§288）：事件中心「訪客預約」篩選用。</summary>
    public const string AccessVisitorReservationPrefix = "access_visitor_reservation_";

    public static readonly IReadOnlyList<string> All =
        [Motion, Sensor, Tripwire, Perimeter, SmartMotion, Shelter, Offline, Online, Manual, Schedule, System];

    // ─────────────────────────────────────────────────────────────────────
    // 事件平面分類（參考機 eventlog.type 1–5：System／Operation／Network／Event／Alarm）
    //
    // 這是「事件中心的分類欄」與「CMS 的型別碼」共用的唯一一份口徑。分類<b>衍生自既有資料</b>
    // （警報事件的 event_type、稽核的 category），不新增一欄可以推導的重複值——那種欄位
    // 一定會有一天和來源不一致，而畫面上看不出來。
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>系統（參考機 type 1）。</summary>
    public const string BucketSystem = "system";

    /// <summary>操作（參考機 type 2；人做了什麼）。</summary>
    public const string BucketOperation = "operation";

    /// <summary>網路（參考機 type 3；離線／恢復連線）。</summary>
    public const string BucketNetwork = "network";

    /// <summary>事件（參考機 type 4；動作／智慧分析）。</summary>
    public const string BucketEvent = "event";

    /// <summary>警報（參考機 type 5；IO 乾接點）。</summary>
    public const string BucketAlarm = "alarm";

    /// <summary>分類清單（順序即 UI 與型別碼的順序）。</summary>
    public static readonly IReadOnlyList<string> Buckets =
        [BucketSystem, BucketOperation, BucketNetwork, BucketEvent, BucketAlarm];

    /// <summary>分類的在地化鍵（<c>EventTaxonomy.Bucket.event</c>…）。</summary>
    public static string BucketLabelKey(string bucket) => "EventTaxonomy.Bucket." + bucket;

    /// <summary>
    /// <c>alarm_events.event_type</c> → 事件平面分類。
    /// </summary>
    /// <remarks>
    /// 走 <see cref="CategoryOf"/> 再分組，前綴規則（<c>ai_</c>／<c>io_</c>／<c>smart_</c>）
    /// 因此仍只有一份實作；未來新增的別名只要 CategoryOf 認得，分類就跟著對。
    /// </remarks>
    public static string BucketOf(string? eventType) => CategoryOf(eventType) switch
    {
        Sensor => BucketAlarm,
        Offline or Online => BucketNetwork,
        Manual or Schedule => BucketOperation,
        Motion or Tripwire or Perimeter or SmartMotion or Shelter => BucketEvent,
        _ => BucketSystem,
    };

    /// <summary>
    /// <c>audit_log.category</c> → 事件平面分類。
    /// </summary>
    /// <remarks>
    /// 「誰做了什麼」是操作，「機器自己做的（保留清理／段長修正／磁碟狀態）」是系統。
    /// 稽核目前沒有網路類別——離線／上線是警報事件，由 <see cref="BucketOf"/> 決定。
    /// 未知類別歸系統：寧可放進「系統」讓它出現在清單裡，也不要因為分類看不懂就消失。
    /// </remarks>
    public static string BucketOfAuditCategory(string? category)
    {
        var c = (category ?? "").Trim().ToLowerInvariant();
        return c switch
        {
            "network" => BucketNetwork,
            "auth" or "config" or "export" or "share" or "evidence" or "legal_hold" => BucketOperation,
            _ => BucketSystem,
        };
    }

    /// <summary>事件平面分類 → CMS 型別碼（與 <c>QctekEventTypes</c> 的 1–5 相同口徑）。</summary>
    public static int BucketToCmsTypeCode(string? bucket) => bucket switch
    {
        BucketOperation => 2,
        BucketNetwork => 3,
        BucketEvent => 4,
        BucketAlarm => 5,
        _ => 1,
    };

    /// <summary>
    /// CMS 型別碼 → 事件平面分類；對不上任何分類時回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 只有 <see cref="Buckets"/> 的五個型別碼（1–5）有分類。CMS 的查詢型別 <c>0</c> 是
    /// 「不限」（＝全部），200–205 是 VTMS／POS 標籤，HeliVMS 沒有那批資料；兩者都回
    /// <c>null</c> 代表「不要加分類條件」，而不是「歸到系統」——把 0 當系統會讓 CMS 的
    /// 「全部事件」只剩系統事件。
    /// </remarks>
    public static string? BucketFromCmsTypeCode(int typeCode) => typeCode switch
    {
        1 => BucketSystem,
        2 => BucketOperation,
        3 => BucketNetwork,
        4 => BucketEvent,
        5 => BucketAlarm,
        _ => null,
    };

    public static string LabelKey(string category) => "EventTaxonomy." + category;

    public static string CategoryOf(string? eventType)
    {
        if (string.IsNullOrWhiteSpace(eventType))
            return System;

        var e = eventType.Trim().ToLowerInvariant();

        if (e is Motion or Manual or Schedule or Offline or Online or Sensor or Shelter or Tripwire or Perimeter or SmartMotion or System) return e;
        if (e is "schedule_start" or "schedule_recording") return Schedule;
        if (e.StartsWith("io_")) return Sensor;
        if (e is "tamper" or "shelter" or "signal_shelter") return Shelter;
        if (e is "line_cross" or "tripwire" or "smart_pass_line") return Tripwire;
        if (e is "intrusion" or "perimeter" or "smart_aoi_entry" or "smart_aoi_leave") return Perimeter;
        if (e.StartsWith("ai_") || e.StartsWith("smart_") || e is "analytics" or "audio") return SmartMotion;
        if (e is "disconnected" or "network" or "access_device_offline" or "access_door_offline") return Offline;
        if (e is "reconnected" or "access_device_online" or "access_door_online") return Online;
        return System;
    }

    /// <summary>
    /// 這一筆事件是否只是「連線狀態」（離線／上線），而不是偵測到的事件。
    /// </summary>
    /// <remarks>
    /// 兩者的下游完全不同：偵測事件要進事件錄影閘（Event 模式的頻道靠它開錄）、要能觸發
    /// 智慧聚合與通知；連線狀態事件只屬於事件平面（牆上事件面板、事件中心、CMS 回報）。
    /// 把它們混在一起，最明顯的代價是「攝影機離線」本身會讓 Event 模式的頻道開錄，
    /// 錄到的必然是 corrupt 段；其次是重連時的通知洗版。
    /// <para>
    /// 別名（<c>disconnected</c>／<c>reconnected</c>）也在這裡統一判定——各處自己寫
    /// <c>== "offline"</c> 的比對遲早漏掉其中一種寫法，而症狀只是「某些連線事件照樣去開錄」。
    /// </para>
    /// </remarks>
    public static bool IsConnectivity(string? eventType)
        => CategoryOf(eventType) is Offline or Online;

    public static string ToQccEventType(string category) => category switch
    {
        Motion => "motion", Sensor => "sensor", Tripwire => "tripwire",
        Perimeter => "perimeter", SmartMotion => "smart_motion", Shelter => "shelter",
        Offline or Online => "osc", Manual => "manual", Schedule => "schedule",
        _ => "manual",
    };

    public static int ToCmsTypeCode(string category) => category switch
    {
        Motion or SmartMotion or Tripwire or Perimeter or Shelter => 4,
        Sensor => 5,
        Offline or Online => 3,
        Manual or Schedule => 2,
        _ => 1,
    };
}