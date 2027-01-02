using System.Globalization;
using System.Text.RegularExpressions;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 事件中心「詳情」欄的在地化顯示：把事件引擎寫入的機器可讀 detail（例如
/// <c>person conf=0.92 bbox=(...)</c>）轉成使用者看得懂的語言。
///
/// <para>
/// 儲存層的格式刻意不動：<see cref="DetectionDetail.TryParse"/> 與快照遮蔽靠它解析，
/// 改了會讓遮蔽畫面「無框可拉」；因此只在顯示時轉換，資料庫內容與解析器完全不受影響。
/// </para>
///
/// <para>
/// 認不出的格式原樣回傳（含分析模組已是中文的 detail），上游新增事件類型不會讓視窗顯示空白。
/// </para>
/// </summary>
public static class EventDetailText
{
    /// <summary>把單筆事件的 detail 轉成 <paramref name="lang"/> 語言的顯示字串。</summary>
    public static string Format(string lang, string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return I18n.Get(lang, "EventCenter.DetailNone");
        }

        // §470 多行 detail（例如 recording.stalled 第一行是 key=value、其後是 ffmpeg 原始錯誤）：
        // 只在地化第一行，其餘原樣附在後面，錯誤原文不能丟。
        var newline = detail.IndexOf('\n');
        if (newline > 0)
        {
            var head = detail[..newline].TrimEnd('\r');
            var rest = detail[(newline + 1)..].TrimStart('\r', '\n');
            var localizedHead = FormatSingleLine(lang, head);
            return rest.Length == 0 ? localizedHead : localizedHead + "\n" + rest;
        }

        return FormatSingleLine(lang, detail);
    }

    private static string FormatSingleLine(string lang, string detail)
    {
        if (DetectionDetail.TryParse(detail, out var det))
        {
            return Build(
                lang,
                "EventCenter.DetailAi",
                ClassLabel(lang, det.Class),
                det.Confidence);
        }

        var motion = Regex.Match(detail, @"^duration=(?<d>\d+)ms peak=(?<p>\d+)%$");
        if (motion.Success)
        {
            return Build(lang, "EventCenter.DetailMotion", motion.Groups["d"].Value, motion.Groups["p"].Value);
        }

        var audio = Regex.Match(
            detail,
            @"^kind=(?<k>[a-z_]+);peak_db=(?<pk>-?[0-9.]+);mean_db=(?<mn>-?[0-9.]+);duration=(?<d>\d+)ms$");
        if (audio.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailAudio",
                AudioKindLabel(lang, audio.Groups["k"].Value),
                audio.Groups["pk"].Value,
                audio.Groups["mn"].Value,
                audio.Groups["d"].Value);
        }

        var tamper = Regex.Match(
            detail,
            @"^kind=(?<k>[a-z_]+);brightness=(?<b>\d+);edge=(?<e>\d+);duration=(?<d>\d+)ms$");
        if (tamper.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailTamper",
                TamperKindLabel(lang, tamper.Groups["k"].Value),
                tamper.Groups["b"].Value,
                tamper.Groups["e"].Value,
                tamper.Groups["d"].Value);
        }

        var io = Regex.Match(
            detail,
            @"^device=(?<dev>.*?);io=(?<io>.*?);index=(?<idx>\d+);priority=(?<pri>.*?);state=(?<st>\w+)$");
        if (io.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailIo",
                io.Groups["dev"].Value,
                io.Groups["io"].Value,
                io.Groups["idx"].Value,
                io.Groups["pri"].Value);
        }

        if (string.Equals(detail, "connection lost", StringComparison.Ordinal))
        {
            return I18n.Get(lang, "EventCenter.DetailOfflineLost");
        }

        // 門禁心跳（§155）：kind=device|door;id=N;name=…;state=offline|online[;error=…]
        var accessHeartbeat = Regex.Match(
            detail,
            @"^kind=(?<k>device|door);id=(?<id>\d+);name=(?<n>.*?);state=(?<st>offline|online)(?:;error=(?<err>.*))?$");
        if (accessHeartbeat.Success)
        {
            var kindLabel = I18n.Get(lang, accessHeartbeat.Groups["k"].Value == "device" ? "EventCenter.AccessKindDevice" : "EventCenter.AccessKindDoor");
            var stateLabel = I18n.Get(lang, accessHeartbeat.Groups["st"].Value == "online" ? "EventCenter.AccessStateOnline" : "EventCenter.AccessStateOffline");
            var err = accessHeartbeat.Groups["err"].Success ? accessHeartbeat.Groups["err"].Value : string.Empty;
            return Build(
                lang,
                "EventCenter.DetailAccessHeartbeat",
                kindLabel,
                accessHeartbeat.Groups["id"].Value,
                accessHeartbeat.Groups["n"].Value,
                stateLabel,
                err.Length == 0 ? string.Empty : $" ({err})");
        }

        // 刷卡被拒（§172）：kind=denied;doorId=N;cardId=…;direction=In|Out;reason=…
        var accessDenied = Regex.Match(
            detail,
            @"^kind=denied;doorId=(?<d>\d+);cardId=(?<c>.*?);direction=(?<dir>.*?);reason=(?<r>.*)$");
        if (accessDenied.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailAccessDenied",
                accessDenied.Groups["d"].Value,
                accessDenied.Groups["c"].Value,
                accessDenied.Groups["dir"].Value,
                accessDenied.Groups["r"].Value);
        }

        // 緊急全開（§167）：kind=emergency;releaseId=N;scope=all|group;group=…;doors=N;opened=M;failed=K;source=…
        var emergencyRelease = Regex.Match(
            detail,
            @"^kind=emergency;releaseId=(?<id>\d+);scope=(?<s>all|group);group=(?<g>.*?);doors=(?<n>\d+);opened=(?<o>\d+);failed=(?<f>\d+);source=(?<src>.*)$");
        if (emergencyRelease.Success)
        {
            var scopeLabel = I18n.Get(lang, emergencyRelease.Groups["s"].Value == "group" ? "EventCenter.AccessScopeGroup" : "EventCenter.AccessScopeAll");
            return Build(
                lang,
                "EventCenter.DetailEmergencyRelease",
                emergencyRelease.Groups["id"].Value,
                scopeLabel,
                emergencyRelease.Groups["g"].Value,
                emergencyRelease.Groups["n"].Value,
                emergencyRelease.Groups["o"].Value,
                emergencyRelease.Groups["f"].Value,
                emergencyRelease.Groups["src"].Value);
        }

        // 緊急全開解除（§167）：kind=emergency;released=N;source=…
        var emergencyClear = Regex.Match(detail, @"^kind=emergency;released=(?<n>\d+);source=(?<src>.*)$");
        if (emergencyClear.Success)
        {
            return Build(lang, "EventCenter.DetailEmergencyClear", emergencyClear.Groups["n"].Value, emergencyClear.Groups["src"].Value);
        }

        // 卡片到期（§165）：kind=card;id=N;cardNo=…;name=…;state=expiring|expired;validTo=…;days=N;warnDays=N
        var cardExpiry = Regex.Match(
            detail,
            @"^kind=card;id=(?<id>\d+);cardNo=(?<c>.*?);name=(?<n>.*?);state=(?<st>expiring|expired);validTo=(?<v>.*?);days=(?<d>-?\d+);warnDays=(?<w>\d+)$");
        if (cardExpiry.Success)
        {
            return cardExpiry.Groups["st"].Value == "expired"
                ? Build(lang, "EventCenter.DetailCardExpired", cardExpiry.Groups["c"].Value, cardExpiry.Groups["n"].Value, cardExpiry.Groups["v"].Value)
                : Build(lang, "EventCenter.DetailCardExpiring", cardExpiry.Groups["c"].Value, cardExpiry.Groups["n"].Value, cardExpiry.Groups["v"].Value, cardExpiry.Groups["d"].Value);
        }

        // 時鐘偏差（§184）：kind=drift;doorId=N;name=…;offset=N;max=N
        var clockDrift = Regex.Match(
            detail,
            @"^kind=drift;doorId=(?<id>\d+);name=(?<n>.*?);offset=(?<o>-?\d+);max=(?<m>\d+)$");
        if (clockDrift.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailClockDrift",
                clockDrift.Groups["id"].Value,
                clockDrift.Groups["n"].Value,
                clockDrift.Groups["o"].Value,
                clockDrift.Groups["m"].Value);
        }

        // 門禁設定自動備份連續失敗（§270）：kind=config_backup;consecutive=N;threshold=M;error=…
        var configBackup = Regex.Match(
            detail,
            @"^kind=config_backup;consecutive=(?<c>\d+);threshold=(?<t>\d+);error=(?<e>.*)$");
        if (configBackup.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailConfigBackupFailed",
                configBackup.Groups["c"].Value,
                configBackup.Groups["t"].Value,
                configBackup.Groups["e"].Value);
        }

        // 訪客預約逾時（§287）：kind=reservation;id=N;name=…;scheduledTo=…
        var reservation = Regex.Match(
            detail,
            @"^kind=reservation;id=(?<id>\d+);name=(?<n>.*?);scheduledTo=(?<t>.*)$");
        if (reservation.Success)
        {
            return Build(lang, "EventCenter.DetailVisitorReservationExpired", reservation.Groups["n"].Value, reservation.Groups["t"].Value);
        }

        // 訪客卡（§282）：kind=visitor;id=N;name=…;cardNo=…;state=expiring|expired|checkin|checkout
        var visitor = Regex.Match(
            detail,
            @"^kind=visitor;id=(?<id>\d+);name=(?<n>.*?);cardNo=(?<c>.*?);state=(?<s>expiring|expired|checkin|checkout)$");
        if (visitor.Success)
        {
            var key = visitor.Groups["s"].Value switch
            {
                "expiring" => "EventCenter.DetailVisitorExpiring",
                "expired" => "EventCenter.DetailVisitorExpired",
                "checkin" => "EventCenter.DetailVisitorCheckIn",
                _ => "EventCenter.DetailVisitorCheckOut",
            };
            return Build(lang, key, visitor.Groups["n"].Value, visitor.Groups["c"].Value);
        }

        // 反脅迫（§280）：kind=coercion;doorId=N;name=…;cardNo=…
        var coercion = Regex.Match(
            detail,
            @"^kind=coercion;doorId=(?<d>\d+);name=(?<n>.*?);cardNo=(?<c>.*)$");
        if (coercion.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailAccessCoercion",
                coercion.Groups["d"].Value,
                coercion.Groups["n"].Value,
                coercion.Groups["c"].Value);
        }

        // 門禁異常偵測（§278）：kind=anomaly;type=…;count=N;threshold=M;days=D
        var anomaly = Regex.Match(
            detail,
            @"^kind=anomaly;type=(?<t>.*?);count=(?<c>\d+);threshold=(?<th>\d+);days=(?<d>\d+)$");
        if (anomaly.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailAccessAnomalyDetected",
                anomaly.Groups["t"].Value,
                anomaly.Groups["c"].Value,
                anomaly.Groups["th"].Value,
                anomaly.Groups["d"].Value);
        }

        // 刷卡樓層權限不足（§276）：kind=floor;doorId=N;name=…;cardNo=…;group=…
        var floorDenied = Regex.Match(
            detail,
            @"^kind=floor;doorId=(?<d>\d+);name=(?<n>.*?);cardNo=(?<c>.*?);group=(?<g>.*)$");
        if (floorDenied.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailAccessFloorDenied",
                floorDenied.Groups["d"].Value,
                floorDenied.Groups["n"].Value,
                floorDenied.Groups["c"].Value,
                floorDenied.Groups["g"].Value);
        }

        var offlineDur = Regex.Match(detail, @"^offline_duration=(?<d>\d{2}:\d{2}:\d{2})$");
        if (offlineDur.Success)
        {
            return Build(lang, "EventCenter.DetailOfflineDuration", offlineDur.Groups["d"].Value);
        }

        // 卡片到期檢查稽核摘要（access.card.expiry_check）：warnDays=7 expiring=0 expired=0
        var expiryCheck = Regex.Match(detail, @"^warnDays=(?<w>\d+) expiring=(?<e>\d+) expired=(?<x>\d+)$");
        if (expiryCheck.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailCardExpiryCheck",
                expiryCheck.Groups["w"].Value,
                expiryCheck.Groups["e"].Value,
                expiryCheck.Groups["x"].Value);
        }

        // 錄影開始／停止稽核（recording.start／recording.stop）：source=always mode=Always [stream=main url=…]
        var recordingGate = Regex.Match(
            detail,
            @"^source=(?<src>\w+)(?: mode=(?<mode>\w+))?(?: stream=(?<stream>\w+))?(?: url=(?<url>.+))?$");
        if (recordingGate.Success)
        {
            var sourceLabel = RecordingSourceLabel(lang, recordingGate.Groups["src"].Value);
            if (recordingGate.Groups["mode"].Success && recordingGate.Groups["stream"].Success)
            {
                return Build(
                    lang,
                    "EventCenter.DetailRecordingStart",
                    sourceLabel,
                    RecordingModeLabel(lang, recordingGate.Groups["mode"].Value),
                    RecordingStreamLabel(lang, recordingGate.Groups["stream"].Value),
                    recordingGate.Groups["url"].Success ? recordingGate.Groups["url"].Value : string.Empty);
            }

            return recordingGate.Groups["mode"].Success
                ? Build(lang, "EventCenter.DetailRecordingStop", sourceLabel, RecordingModeLabel(lang, recordingGate.Groups["mode"].Value))
                : Build(lang, "EventCenter.DetailRecordingStopUnknown", sourceLabel);
        }

        // 設定鍵（settings.set 的 detail，例如 ntp.request_utc）：逐段翻成看得懂的設定名稱，括號附原始鍵。
        if (Regex.IsMatch(detail, @"^[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)+$")
            && IdentifierText.TryLabel(lang, detail, out var settingLabel))
        {
            return Build(lang, "EventCenter.DetailSettingKey", settingLabel, detail);
        }

        // 設定備份檔案摘要（settings.export／settings.snapshot）：{檔名}; v{版本}; {N} rows
        var backupSummary = Regex.Match(detail, @"^(?<file>[^;]+); v(?<ver>\d+); (?<rows>\d+) rows$");
        if (backupSummary.Success)
        {
            return Build(
                lang,
                "EventCenter.DetailBackupFile",
                backupSummary.Groups["file"].Value.Trim(),
                backupSummary.Groups["ver"].Value,
                backupSummary.Groups["rows"].Value);
        }

        // 其餘 key=value 稽核詳情（action=delete／channel=118 verdict=Corrupt path=…／failures=3 url=…）：
        // 鍵與值都認得才逐段在地化，任一不認得就原樣顯示；值可含空白（路徑、錯誤訊息）。
        if (Regex.IsMatch(detail, @"^[A-Za-z][A-Za-z0-9_]*=(?:.*?)(?: [A-Za-z][A-Za-z0-9_]*=.*)*$"))
        {
            var pairs = new List<string>();
            var allKnown = true;
            var matched = 0;
            foreach (Match pair in Regex.Matches(detail, @"(?<k>[A-Za-z][A-Za-z0-9_]*)=(?<v>.*?)(?= [A-Za-z][A-Za-z0-9_]*=|$)"))
            {
                matched++;
                if (!IdentifierText.TryTokenLabel(lang, pair.Groups["k"].Value, out var keyLabel))
                {
                    allKnown = false;
                    break;
                }

                var rawValue = pair.Groups["v"].Value.Trim();
                var valueLabel = IdentifierText.TryLabel(lang, rawValue, out var translated) ? translated : rawValue;
                pairs.Add(Build(lang, "EventCenter.DetailKeyValue", keyLabel, valueLabel));
            }

            if (allKnown && matched > 0 && pairs.Count == matched)
            {
                return string.Join(I18n.Get(lang, "EventCenter.DetailPairSeparator"), pairs);
            }
        }

        return detail;
    }

    /// <summary>偵測類別代碼（person/car…）的顯示名；未列者原樣回傳。</summary>
    public static string ClassLabel(string lang, string cls) => cls switch
    {
        "person" => I18n.Get(lang, "EventCenter.ClassPerson"),
        "car" => I18n.Get(lang, "EventCenter.ClassCar"),
        "bus" => I18n.Get(lang, "EventCenter.ClassBus"),
        "truck" => I18n.Get(lang, "EventCenter.ClassTruck"),
        "motorcycle" => I18n.Get(lang, "EventCenter.ClassMotorcycle"),
        "bicycle" => I18n.Get(lang, "EventCenter.ClassBicycle"),
        "dog" => I18n.Get(lang, "EventCenter.ClassDog"),
        "cat" => I18n.Get(lang, "EventCenter.ClassCat"),
        _ => cls,
    };

    private static string AudioKindLabel(string lang, string kind) => kind switch
    {
        "burst" => I18n.Get(lang, "EventCenter.KindBurst"),
        "sustained" => I18n.Get(lang, "EventCenter.KindSustained"),
        "silence" => I18n.Get(lang, "EventCenter.KindSilence"),
        _ => kind,
    };

    private static string TamperKindLabel(string lang, string kind) => kind switch
    {
        "blackout" => I18n.Get(lang, "EventCenter.KindBlackout"),
        "whiteout" => I18n.Get(lang, "EventCenter.KindWhiteout"),
        "covered" => I18n.Get(lang, "EventCenter.KindCovered"),
        _ => kind,
    };

    /// <summary>錄影閘門來源（<c>RecordingGateSources</c>）的顯示名；未列者原樣回傳。</summary>
    private static string RecordingSourceLabel(string lang, string source) => source switch
    {
        "always" => I18n.Get(lang, "EventCenter.RecordingSourceAlways"),
        "schedule" => I18n.Get(lang, "EventCenter.RecordingSourceSchedule"),
        "manual" => I18n.Get(lang, "EventCenter.RecordingSourceManual"),
        "unknown" => I18n.Get(lang, "EventCenter.RecordingSourceUnknown"),
        _ => source,
    };

    /// <summary>錄影模式（<c>RecordingMode</c>）的顯示名；未列者原樣回傳。</summary>
    private static string RecordingModeLabel(string lang, string mode) => mode switch
    {
        "Always" => I18n.Get(lang, "EventCenter.RecordingModeAlways"),
        "Scheduled" => I18n.Get(lang, "EventCenter.RecordingModeScheduled"),
        "Event" => I18n.Get(lang, "EventCenter.RecordingModeEvent"),
        "Manual" => I18n.Get(lang, "EventCenter.RecordingModeManual"),
        _ => mode,
    };

    /// <summary>錄影串流（main／sub）的顯示名；未列者原樣回傳。</summary>
    private static string RecordingStreamLabel(string lang, string stream) => stream switch
    {
        "main" => I18n.Get(lang, "EventCenter.RecordingStreamMain"),
        "sub" => I18n.Get(lang, "EventCenter.RecordingStreamSub"),
        _ => stream,
    };

    /// <summary>
    /// 取翻譯後格式化（三語鍵由 WpfI18nContractTests 的棘輪釘住，正常不會缺）。
    /// 數字一律用 <see cref="CultureInfo.InvariantCulture"/>，小數點不隨系統地區變動。
    /// </summary>
    private static string Build(string lang, string key, params object[] args)
        => string.Format(CultureInfo.InvariantCulture, I18n.Get(lang, key), args);
}
