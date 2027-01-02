using HeliVMS.Storage;

namespace HeliVMS.App.Services;

/// <summary>
/// 事件類型的顯示名。
/// </summary>
/// <remarks>
/// 引擎寫進資料庫的是機器可讀識別碼（<c>motion</c>、<c>line_cross</c>…），直接顯示就是
/// 一串英文代號。這份對照原本只存在事件中心，通知紀錄因此把同一批代號原樣列出來——
/// 同一個事件在兩個視窗一個中文一個英文，而且新增類型時只會改到其中一邊。
/// 一律經過這裡，未列的類型原樣顯示（上游新增類型不會炸掉視窗）。
/// </remarks>
public static class EventTypeText
{
    /// <summary>
    /// 已知的事件類型識別碼（規則編輯器的下拉來源；顯示名用 <see cref="Label"/>）。
    /// 上游新增類型時這裡要跟著列，否則簡易表單選不到。
    /// </summary>
    public static IReadOnlyList<string> KnownTypes { get; } = 
    [
        "motion", "ai_person", "ai_vehicle", "io_input", "tamper",
        "line_cross", "intrusion", "offline", "online", "smart_alert",
        "audio_burst", "audio_sustained", "audio_break",
        "access_denied", "access_device_offline", "access_device_online",
        "access_door_offline", "access_door_online", "access_emergency_release",
        "access_emergency_clear", "access_card_expiring", "access_card_expired",
        "access_clock_drift", "access_config_backup_failed", "access_floor_denied",
        "access_anomaly_detected", "access_coercion",
        "access_visitor_expiring", "access_visitor_expired", "access_visitor_checkin", "access_visitor_checkout",
        "access_visitor_reservation_expired",
    ];

    /// <summary>
    /// §469 事件類型顯示名：先查警報事件對照表；查不到再當成稽核動作代碼逐段翻譯
    /// （<c>recording.start</c>→「錄影開始」、<c>settings.set</c>→「設定變更」）；都不認得才原樣顯示。
    /// </summary>
    public static string Label(string eventType)
        => KnownLabel(eventType)
           ?? (IdentifierText.TryLabel(Localizer.Lang, eventType, out var translated) ? translated : eventType);

    private static string? KnownLabel(string eventType) => eventType switch
    {
        "motion" => Localizer.T("EventCenter.TypeMotion"),
        "ai_person" => Localizer.T("EventCenter.TypeAiPerson"),
        "ai_vehicle" => Localizer.T("EventCenter.TypeAiVehicle"),
        "offline" => Localizer.T("EventCenter.TypeOffline"),
        "online" => Localizer.T("EventCenter.TypeOnline"),
        "tamper" => Localizer.T("EventCenter.TypeTamper"),
        "io_input" => Localizer.T("EventCenter.TypeIoInput"),
        "line_cross" => Localizer.T("EventCenter.TypeLineCross"),
        "intrusion" => Localizer.T("EventCenter.TypeIntrusion"),
        "license_limit" => Localizer.T("EventCenter.TypeLicenseLimit"),
        "smart_alert" => Localizer.T("EventCenter.TypeSmartAlert"),
        "audio_burst" => Localizer.T("EventCenter.TypeAudioBurst"),
        "audio_sustained" => Localizer.T("EventCenter.TypeAudioSustained"),
        "audio_break" => Localizer.T("EventCenter.TypeAudioBreak"),
        "access_denied" => Localizer.T("EventCenter.TypeAccessDenied"),
        "access_device_offline" => Localizer.T("EventCenter.TypeAccessDeviceOffline"),
        "access_device_online" => Localizer.T("EventCenter.TypeAccessDeviceOnline"),
        "access_door_offline" => Localizer.T("EventCenter.TypeAccessDoorOffline"),
        "access_door_online" => Localizer.T("EventCenter.TypeAccessDoorOnline"),
        "access_emergency_release" => Localizer.T("EventCenter.TypeAccessEmergencyRelease"),
        "access_emergency_clear" => Localizer.T("EventCenter.TypeAccessEmergencyClear"),
        "access_card_expiring" => Localizer.T("EventCenter.TypeAccessCardExpiring"),
        "access_card_expired" => Localizer.T("EventCenter.TypeAccessCardExpired"),
        "access_clock_drift" => Localizer.T("EventCenter.TypeAccessClockDrift"),
        "access_config_backup_failed" => Localizer.T("EventCenter.TypeAccessConfigBackupFailed"),
        "access_floor_denied" => Localizer.T("EventCenter.TypeAccessFloorDenied"),
        "access_anomaly_detected" => Localizer.T("EventCenter.TypeAccessAnomalyDetected"),
        "access_coercion" => Localizer.T("EventCenter.TypeAccessCoercion"),
        "access_visitor_expiring" => Localizer.T("EventCenter.TypeAccessVisitorExpiring"),
        "access_visitor_expired" => Localizer.T("EventCenter.TypeAccessVisitorExpired"),
        "access_visitor_checkin" => Localizer.T("EventCenter.TypeAccessVisitorCheckIn"),
        "access_visitor_checkout" => Localizer.T("EventCenter.TypeAccessVisitorCheckOut"),
        "access_visitor_reservation_expired" => Localizer.T("EventCenter.TypeAccessVisitorReservationExpired"),
        _ => null,
    };
}

/// <summary>
/// 通知外送通道（<c>notification_log.route</c>）的顯示名。
/// </summary>
/// <remarks>
/// 資料庫存的是通道代號，多個通道以 <c>+</c> 串接（例：<c>webhook+smtp</c>）。
/// 逐段翻譯再以在地化分隔符重組，才不會出現「已通知（webhook+smtp）」這種半英文訊息。
/// 通訊協定名（Webhook／SMTP／MQTT／SNMP）保留原文——那是維運人員用來對照設備設定的名字；
/// 而 push 與 teamplus 這種看不出意思的，直接寫成「瀏覽器推播」「team+ 訊息」。
/// </remarks>
public static class NotificationRouteText
{
    public static string Label(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return string.Empty;
        }

        var parts = route.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return route;
        }

        var labels = parts.Select(p => p switch
        {
            "webhook" => Localizer.T("NotifyLog.RouteWebhook"),
            "smtp" => Localizer.T("NotifyLog.RouteSmtp"),
            "mqtt" => Localizer.T("NotifyLog.RouteMqtt"),
            "push" => Localizer.T("NotifyLog.RoutePush"),
            "snmp" => Localizer.T("NotifyLog.RouteSnmp"),
            "teamplus" => Localizer.T("NotifyLog.RouteTeamPlus"),
            _ => p,
        });

        return string.Join(Localizer.T("NotifyLog.RouteSep"), labels);
    }
}
