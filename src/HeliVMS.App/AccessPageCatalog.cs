using System.Data;
using System.Globalization;
using System.IO;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>門禁頁面定義（§362）：左側導覽分組與頁面識別碼，順序與 Web 門禁頁一致。</summary>
public sealed record AccessPage(string Id, string GroupKey, string TitleKey);

/// <summary>
/// 門禁頁面資料載入（§362）：全部走 <see cref="HeliVMS.Storage"/> 的存取服務（與 Web 同一份資料），
/// 唯讀整理成 <see cref="DataTable"/> 交給 <see cref="AccessWindow"/> 的 DataGrid 顯示。
/// </summary>
public static class AccessPageCatalog
{
    /// <summary>刷卡記錄筆數上限的 app_settings 鍵（§374）。</summary>
    public const string EventsLimitKey = "access.eventsLimit";

    /// <summary>刷卡記錄筆數上限預設值（§374）。</summary>
    public const int DefaultEventsLimit = 200;

    /// <summary>筆數上限允許範圍（§374）。</summary>
    public const int MinEventsLimit = 1;
    public const int MaxEventsLimit = 500;

    /// <summary>報表欄位清單的 app_settings 鍵（§385）：空字串＝全部欄位。</summary>
    public const string ReportColsKey = "access.reportCols";

    /// <summary>桌面導覽群組摺疊狀態的 app_settings 鍵（§391）：逗號分隔的群組代號。</summary>
    public const string NavCollapsedKey = "access.navCollapsed";

    /// <summary>群組鍵對應的穩定代號（§391）：與 Web 的 data-nav-group 一致，存進 app_settings。</summary>
    public static string NavGroupId(string groupKey) => groupKey switch
    {
        GroupOverviewPeople => "overview-people",
        GroupReadersRules => "readers-rules",
        GroupEventsMaintenance => "events-maintenance",
        _ => groupKey,
    };

    /// <summary>讀取桌面導覽群組摺疊狀態（§391）：app_settings 的 <see cref="NavCollapsedKey"/>，逗號分隔。</summary>
    public static HashSet<string> ReadNavCollapsed(SqliteStore store)
    {
        var raw = new SettingsRepository(store).GetOrDefault(NavCollapsedKey, string.Empty);
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>寫入桌面導覽群組摺疊狀態（§391）：去重排序後以逗號分隔存進 app_settings。</summary>
    public static void SaveNavCollapsed(SqliteStore store, IEnumerable<string> ids)
    {
        var text = string.Join(
            ",",
            ids.Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal));
        new SettingsRepository(store).Set(NavCollapsedKey, text);
    }

    /// <summary>記錄查詢條件（§379）：天數／筆數／卡號／放行篩選，存 app_settings。</summary>
    public const string RecordsDaysKey = "access.recordsDays";
    public const string RecordsLimitKey = "access.recordsLimit";
    public const string RecordsCardKey = "access.recordsCard";
    public const string RecordsGrantedKey = "access.recordsGranted";
    public const int DefaultRecordsDays = 7;
    public const int DefaultRecordsLimit = 100;

    /// <summary>刷卡記錄匯出首行註解的 app_settings 鍵（§376）：預設開。</summary>
    public const string EventsCommentKey = "access.eventsComment";

    /// <summary>刷卡記錄「近 N 天」的 app_settings 鍵與範圍（§375）。</summary>
    public const string EventsDaysKey = "access.eventsDays";
    public const int DefaultEventsDays = 7;
    public const int MinEventsDays = 1;
    public const int MaxEventsDays = 365;

    public const string GroupOverviewPeople = "Access.GroupOverviewPeople";
    public const string GroupReadersRules = "Access.GroupReadersRules";
    public const string GroupEventsMaintenance = "Access.GroupEventsMaintenance";

    /// <summary>左側導覽的 26 個頁面（3 個分組），順序與 Web 門禁左側欄相同。</summary>
    public static IReadOnlyList<AccessPage> Pages { get; } =
    [
        new("overview", GroupOverviewPeople, "Access.PageOverview"),
        new("monitor", GroupOverviewPeople, "Access.PageMonitor"),
        new("emergency", GroupOverviewPeople, "Access.PageEmergency"),
        new("cards", GroupOverviewPeople, "Access.PageCards"),
        new("visitors", GroupOverviewPeople, "Access.PageVisitors"),
        new("employees", GroupOverviewPeople, "Access.PageEmployees"),
        new("people-advanced", GroupOverviewPeople, "Access.PagePeopleAdvanced"),
        new("cards-permissions", GroupOverviewPeople, "Access.PageCardsPermissions"),
        new("permission-groups", GroupOverviewPeople, "Access.PagePermissionGroups"),
        new("devices", GroupReadersRules, "Access.PageDevices"),
        new("doors", GroupReadersRules, "Access.PageDoors"),
        new("reader", GroupReadersRules, "Access.PageReader"),
        new("access-modes", GroupReadersRules, "Access.PageModes"),
        new("switchcard", GroupReadersRules, "Access.PageSwitchCard"),
        new("time", GroupReadersRules, "Access.PageTime"),
        new("time-calendar", GroupReadersRules, "Access.PageTimeCalendar"),
        new("rules", GroupReadersRules, "Access.PageRules"),
        new("elevator", GroupReadersRules, "Access.PageElevator"),
        new("auto", GroupReadersRules, "Access.PageAuto"),
        new("events", GroupEventsMaintenance, "Access.PageEvents"),
        new("records-query", GroupEventsMaintenance, "Access.PageRecordsQuery"),
        new("attendance-records", GroupEventsMaintenance, "Access.PageAttendance"),
        new("anomaly", GroupEventsMaintenance, "Access.PageAnomaly"),
        new("reports", GroupEventsMaintenance, "Access.PageReports"),
        new("tools", GroupEventsMaintenance, "Access.PageTools"),
        new("maintenance", GroupEventsMaintenance, "Access.PageMaintenance"),
    ];

    /// <summary>讀取指定頁面的資料表；未知頁面回空表。</summary>
    public static DataTable Load(SqliteStore store, string id) => id switch
    {
        "overview" => Overview(store),
        "monitor" => Events(store, includeRaw: false),
        "emergency" => Emergency(store),
        "cards" => Cards(store),
        "visitors" => Visitors(store),
        "employees" => Employees(store),
        "people-advanced" => PeopleAdvanced(store),
        "cards-permissions" => CardsPermissions(store),
        "permission-groups" => PermissionGroups(store),
        "devices" => Devices(store),
        "doors" => Doors(store),
        "reader" => Reader(store),
        "access-modes" => Modes(store),
        "switchcard" => SwitchCard(store),
        "time" => Time(store),
        "time-calendar" => TimeCalendar(store),
        "rules" => Rules(store),
        "elevator" => Elevator(store),
        "auto" => Auto(store),
        "events" => Events(store, includeRaw: true),
        "records-query" => RecordsQuery(store, report: false),
        "attendance-records" => Attendance(store),
        "anomaly" => Anomaly(store),
        "reports" => RecordsQuery(store, report: true),
        "tools" => Events(store, includeRaw: true),
        "maintenance" => Maintenance(store),
        _ => Empty(),
    };

    private static DataTable Empty() => new();

    private static DataTable Table(params string[] columnKeys)
    {
        var table = new DataTable();
        foreach (var key in columnKeys)
        {
            table.Columns.Add(Localizer.T(key), typeof(string));
        }
        return table;
    }

    private static void Row(DataTable table, params object?[] values)
    {
        var row = table.NewRow();
        for (var i = 0; i < values.Length && i < table.Columns.Count; i++)
        {
            row[i] = Text(values[i]);
        }
        table.Rows.Add(row);
    }

    private static string Text(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        bool b => Localizer.T(b ? "Access.Yes" : "Access.No"),
        DateTime dt => dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static DataTable Overview(SqliteStore store)
    {
        var o = AccessOverviewBuilder.Build(store, DateTime.UtcNow);
        var table = Table("AccessColItem", "AccessColCount");
        Row(table, Localizer.T("AccessOvDevices"), o.Devices);
        Row(table, Localizer.T("AccessOvDevicesOnline"), o.DevicesOnline);
        Row(table, Localizer.T("AccessOvDoors"), o.Doors);
        Row(table, Localizer.T("AccessOvDoorsOnline"), o.DoorsOnline);
        Row(table, Localizer.T("AccessOvActiveInterlocks"), o.ActiveInterlocks);
        Row(table, Localizer.T("AccessOvActiveEmergencyReleases"), o.ActiveEmergencyReleases);
        Row(table, Localizer.T("AccessOvAutoOpenActive"), o.AutoOpenActive);
        Row(table, Localizer.T("AccessOvCards"), o.Cards);
        Row(table, Localizer.T("AccessOvCardsExpiringSoon"), o.CardsExpiringSoon);
        Row(table, Localizer.T("AccessOvCardsExpired"), o.CardsExpired);
        Row(table, Localizer.T("AccessOvGrantedToday"), o.GrantedToday);
        Row(table, Localizer.T("AccessOvDeniedToday"), o.DeniedToday);
        return table;
    }

    private static DataTable Emergency(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColKind", "AccessColEnabled", "AccessColTime", "AccessColDetail");
        foreach (var release in new AccessEmergencyRepository(store).ListRecent(20))
        {
            Row(table, release.Id, release.Scope, release.Active, release.TriggeredUtc, release.Detail ?? release.Source);
        }
        return table;
    }

    private static DataTable Cards(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColCardNo", "AccessColName", "AccessColValidFrom", "AccessColValidTo", "AccessColEnabled");
        foreach (var card in new AccessCardRepository(store).List())
        {
            Row(table, card.Id, card.CardNo, card.Name, card.ValidFromUtc, card.ValidToUtc, card.Enabled);
        }
        return table;
    }

    private static DataTable Visitors(SqliteStore store)
    {
        // §368：訪客頁同時列訪客卡與訪客預約（第一欄 Kind 區分），桌面才能在這一頁處理預約。
        var table = Table("AccessColKind", "AccessColId", "AccessColName", "AccessColCompany", "AccessColHost", "AccessColCardNo", "AccessColStatus", "AccessColValidTo");
        foreach (var visitor in new AccessVisitorCardRepository(store).List(DateTime.UtcNow))
        {
            Row(table, Localizer.T("AccessKindVisitor"), visitor.Id, visitor.VisitorName, visitor.Company, visitor.HostName, visitor.CardNo, visitor.Status, visitor.ValidToUtc);
        }
        foreach (var reservation in new AccessVisitorReservationRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindReservation"), reservation.Id, reservation.VisitorName, reservation.Company, reservation.HostName, string.Empty, reservation.Status, reservation.ScheduledToUtc);
        }
        return table;
    }

    private static DataTable Employees(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColCardNo", "AccessColEmpId", "AccessColName", "AccessColDept");
        foreach (var employee in new AccessEmployeeRepository(store).List())
        {
            Row(table, employee.Id, employee.CardNo, employee.EmpId, employee.Name, employee.DepartmentName);
        }
        return table;
    }

    private static DataTable PeopleAdvanced(SqliteStore store)
    {
        var table = Table("AccessColKind", "AccessColCardNo", "AccessColDoor", "AccessColDetail", "AccessColUpdated");
        foreach (var duress in new AccessDuressCodeRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindDuress"), duress.CardNo, string.Empty, duress.Enabled, duress.UpdatedAtUtc);
        }
        foreach (var block in new AccessBlockCardRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindBlock"), block.StartCard, string.Empty, $"{block.StartCard}–{block.EndCard}", block.UpdatedAtUtc);
        }
        foreach (var personDoor in new AccessPersonDoorRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindPersonDoor"), personDoor.CardNo, personDoor.DoorNo, personDoor.Mode, personDoor.UpdatedAtUtc);
        }
        return table;
    }

    private static DataTable CardsPermissions(SqliteStore store)
    {
        var table = Table("AccessColCardNo", "AccessColDoor", "AccessColDetail");
        var permissions = new AccessPermissionRepository(store);
        var doors = new AccessDoorRepository(store).List().ToDictionary(static d => d.Id, static d => d.Name);
        foreach (var card in new AccessCardRepository(store).List().Take(200))
        {
            foreach (var permission in permissions.ListByCard(card.Id))
            {
                var door = doors.TryGetValue(permission.DoorId, out var name)
                    ? name
                    : permission.DoorId.ToString(CultureInfo.InvariantCulture);
                Row(table, card.CardNo, door, permission.Mode);
            }
        }
        return table;
    }

    private static DataTable PermissionGroups(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColName", "AccessColCardNo", "AccessColCount", "AccessColDetail");
        foreach (var group in new AccessPermissionGroupRepository(store).ListGroups())
        {
            Row(table, group.Id, group.Name, group.Code, group.MemberCount, group.MatrixCount);
        }
        return table;
    }

    private static DataTable Devices(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColName", "AccessColProtocol", "AccessColAddress", "AccessColPort", "AccessColEnabled");
        foreach (var device in new AccessDeviceRepository(store).List())
        {
            Row(table, device.Id, device.Name, device.Protocol, device.Host, device.Port, device.Enabled);
        }
        return table;
    }

    private static DataTable Doors(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColDevice", "AccessColAddress", "AccessColName", "AccessColDirection", "AccessColEnabled");
        foreach (var door in new AccessDoorRepository(store).List())
        {
            Row(table, door.Id, door.DeviceId, door.Address, door.Name, door.DefaultDirection, door.Enabled);
        }
        return table;
    }

    private static DataTable Reader(SqliteStore store)
    {
        var table = Table("AccessColDoor", "AccessColValue", "AccessColDetail");
        var parameters = new AccessReaderParamsRepository(store);
        var pins = new AccessDoorPinsRepository(store);
        foreach (var door in new AccessDoorRepository(store).List())
        {
            var p = parameters.Get(door.Id);
            var pin = pins.Get(door.Id);
            var count = pin is null
                ? 0
                : new[] { pin.Pin1, pin.Pin2, pin.Pin3, pin.Pin4, pin.Pin5, pin.Pin6, pin.Pin7, pin.Pin8 }
                    .Count(static x => !string.IsNullOrWhiteSpace(x));
            Row(
                table,
                door.Name,
                p?.OpenSecCode,
                count == 0
                    ? Localizer.T("Access.No")
                    : string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.PinsCount"), count));
        }
        return table;
    }

    private static DataTable Modes(SqliteStore store)
    {
        var table = Table("AccessColDevice", "AccessColDirection", "AccessColDetail", "AccessColStatus");
        var modes = new AccessDeviceModesRepository(store);
        foreach (var device in new AccessDeviceRepository(store).List())
        {
            var mode = modes.Get(device.Id);
            Row(table, device.Name, mode.DirectionMode, mode.CardMode, mode.CompareMode);
        }
        return table;
    }

    private static DataTable SwitchCard(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColTime", "AccessColDetail", "AccessColEnabled");
        foreach (var item in new AccessSwitchCardRepository(store).List())
        {
            Row(table, item.Id, item.SwitchTime, item.CardMode, item.Enabled);
        }
        return table;
    }

    private static DataTable Time(SqliteStore store)
    {
        var table = Table("AccessColKind", "AccessColId", "AccessColName", "AccessColTime", "AccessColCount");
        var repo = new AccessTimeRepository(store);
        foreach (var group in repo.ListGroups())
        {
            Row(table, Localizer.T("AccessKindTimeGroup"), group.Id, group.Name, string.Empty, repo.ListZoneIdsForGroup(group.Id).Count);
        }
        foreach (var zone in repo.ListTimezoneInfos())
        {
            Row(table, Localizer.T("AccessKindTimezone"), zone.Id, zone.Name, zone.ZoneType, zone.Windows.Count);
        }
        foreach (var holiday in repo.ListHolidayInfos())
        {
            Row(table, Localizer.T("AccessKindHoliday"), holiday.Id, holiday.Kind, holiday.Day, string.Empty);
        }
        return table;
    }

    private static DataTable TimeCalendar(SqliteStore store)
    {
        var table = Table("AccessColId", "AccessColName", "AccessColDetail", "AccessColCount");
        foreach (var zone in new AccessTimeRepository(store).ListTimezoneInfos())
        {
            Row(table, zone.Id, zone.Name, zone.ZoneType, zone.Windows.Count);
        }
        return table;
    }

    private static DataTable Rules(SqliteStore store)
    {
        var table = Table("AccessColKind", "AccessColId", "AccessColName", "AccessColDoor", "AccessColDetail");
        var doors = new AccessDoorRepository(store).List().ToDictionary(static d => d.Id, static d => d.Name);
        foreach (var link in new AccessDoorLinkRepository(store).List())
        {
            Row(
                table,
                Localizer.T("AccessKindDoorLink"),
                link.Id,
                doors.GetValueOrDefault(link.SourceDoorId, link.SourceDoorId.ToString(CultureInfo.InvariantCulture)),
                doors.GetValueOrDefault(link.TargetDoorId, link.TargetDoorId.ToString(CultureInfo.InvariantCulture)),
                link.Mode);
        }
        foreach (var group in new AccessInterlockRepository(store).ListGroups())
        {
            Row(table, Localizer.T("AccessKindInterlockGroup"), group.Id, group.Name, string.Empty, new AccessInterlockRepository(store).ListDoorIds(group.Id).Count);
        }
        return table;
    }

    private static DataTable Elevator(SqliteStore store)
    {
        var table = Table("AccessColKind", "AccessColId", "AccessColName", "AccessColDetail", "AccessColUpdated");
        var repo = new AccessElevatorRepository(store);
        foreach (var elevator in repo.ListElevators())
        {
            Row(table, Localizer.T("AccessKindElevator"), elevator.Id, elevator.Name, elevator.ElevatorNo, elevator.UpdatedAtUtc);
        }
        foreach (var relay in repo.ListRelays())
        {
            Row(table, Localizer.T("AccessKindFloorRelay"), relay.RelayId, relay.Name, string.Empty, null);
        }
        foreach (var door in repo.ListDoorElevators())
        {
            Row(table, Localizer.T("AccessKindDoorElevator"), door.DoorId, door.DoorName, door.ElevatorNo, null);
        }
        foreach (var mapping in new AccessElevatorRelayRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindElevatorRelay"), mapping.RelayId, mapping.ElevatorNo, string.Empty, mapping.UpdatedAtUtc);
        }
        return table;
    }

    private static DataTable Auto(SqliteStore store)
    {
        var table = Table("AccessColKind", "AccessColId", "AccessColName", "AccessColTime", "AccessColDetail");
        foreach (var item in new AccessAutoClassRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindAutoClass"), item.Id, item.ClassCode, $"{item.StartTime}–{item.EndTime}", item.Enabled);
        }
        foreach (var zone in new AccessAlarmTimezoneRepository(store).List())
        {
            Row(table, Localizer.T("AccessKindAlarmTimezone"), zone.Id, zone.TzNo, string.Empty, zone.Duration);
        }
        return table;
    }

    /// <summary>讀取刷卡記錄筆數上限（§374）：app_settings 的 <see cref="EventsLimitKey"/>，夾在 1–500。</summary>
    public static int ReadEventsLimit(SqliteStore store)
    {
        var raw = new SettingsRepository(store).GetOrDefault(EventsLimitKey, DefaultEventsLimit.ToString(CultureInfo.InvariantCulture));
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, MinEventsLimit, MaxEventsLimit)
            : DefaultEventsLimit;
    }

    /// <summary>寫入刷卡記錄筆數上限（§374）：夾在 1–500 後存進 app_settings。</summary>
    public static int SaveEventsLimit(SqliteStore store, int value)
    {
        var clamped = Math.Clamp(value, MinEventsLimit, MaxEventsLimit);
        new SettingsRepository(store).Set(EventsLimitKey, clamped.ToString(CultureInfo.InvariantCulture));
        return clamped;
    }

    /// <summary>讀取刷卡記錄「近 N 天」（§375）：app_settings 的 <see cref="EventsDaysKey"/>，夾在 1–365。</summary>
    public static int ReadEventsDays(SqliteStore store)
    {
        var raw = new SettingsRepository(store).GetOrDefault(EventsDaysKey, DefaultEventsDays.ToString(CultureInfo.InvariantCulture));
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, MinEventsDays, MaxEventsDays)
            : DefaultEventsDays;
    }

    /// <summary>寫入刷卡記錄「近 N 天」（§375）：夾在 1–365 後存進 app_settings。</summary>
    public static int SaveEventsDays(SqliteStore store, int value)
    {
        var clamped = Math.Clamp(value, MinEventsDays, MaxEventsDays);
        new SettingsRepository(store).Set(EventsDaysKey, clamped.ToString(CultureInfo.InvariantCulture));
        return clamped;
    }

    /// <summary>讀取刷卡記錄匯出首行註解開關（§376）：預設開（`1`），只有明確存 `0` 才關。</summary>
    public static bool ReadEventsComment(SqliteStore store)
        => new SettingsRepository(store).GetOrDefault(EventsCommentKey, "1") != "0";

    /// <summary>寫入刷卡記錄匯出首行註解開關（§376）：存 `1`／`0`。</summary>
    public static bool SaveEventsComment(SqliteStore store, bool enabled)
    {
        new SettingsRepository(store).Set(EventsCommentKey, enabled ? "1" : "0");
        return enabled;
    }

    /// <summary>刷卡記錄匯出首行註解（§376）：帶近 N 天、筆數上限與匯出時間（UTC）。</summary>
    public static string EventsCommentLine(SqliteStore store)
        => string.Format(
            CultureInfo.InvariantCulture,
            "# access-events days={0} limit={1} exported={2}",
            ReadEventsDays(store),
            ReadEventsLimit(store),
            DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

    /// <summary>一般頁面的匯出首行註解（§377）：頁面識別碼、列數與匯出時間（UTC），與刷卡記錄共用同一個開關。</summary>
    public static string ExportCommentLine(string pageId, int rows)
        => string.Format(
            CultureInfo.InvariantCulture,
            "# helivms-access page={0} rows={1} exported={2}",
            pageId,
            rows,
            DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

    /// <summary>刷卡記錄匯出檔名（§375）：把近 N 天與筆數上限一起寫進檔名。</summary>
    public static string EventsExportFileName(SqliteStore store)
        => $"access-events-{ReadEventsDays(store)}d-limit{ReadEventsLimit(store)}.csv";

    private static DataTable Events(SqliteStore store, bool includeRaw)
    {
        var table = includeRaw
            ? Table("AccessColTime", "AccessColDoor", "AccessColCardNo", "AccessColDirection", "AccessColGranted", "AccessColReason", "AccessColDetail")
            : Table("AccessColTime", "AccessColDoor", "AccessColCardNo", "AccessColDirection", "AccessColGranted", "AccessColReason");
        var doors = new AccessDoorRepository(store).List().ToDictionary(static d => d.Id, static d => d.Name);
        var limit = ReadEventsLimit(store);
        var from = DateTime.UtcNow.AddDays(-ReadEventsDays(store));
        foreach (var e in new DoorEventRepository(store).Query(new DoorEventQuery(FromUtc: from, Limit: limit)))
        {
            var door = doors.TryGetValue(e.DoorId, out var name)
                ? name
                : e.DoorId.ToString(CultureInfo.InvariantCulture);
            if (includeRaw)
            {
                Row(table, e.OccurredAtUtc, door, e.CardId, e.Direction, e.Granted, e.Reason, e.Raw);
            }
            else
            {
                Row(table, e.OccurredAtUtc, door, e.CardId, e.Direction, e.Granted, e.Reason);
            }
        }
        return table;
    }

    /// <summary>記錄查詢天數（§379）：1–365，預設 7。</summary>
    public static int ReadRecordsDays(SqliteStore store) => ReadClampedInt(store, RecordsDaysKey, DefaultRecordsDays, 1, 365);

    /// <summary>記錄查詢天數寫入（§379）。</summary>
    public static int SaveRecordsDays(SqliteStore store, int value) => WriteClampedInt(store, RecordsDaysKey, value, 1, 365);

    /// <summary>記錄查詢筆數上限（§379）：1–500，預設 100。</summary>
    public static int ReadRecordsLimit(SqliteStore store) => ReadClampedInt(store, RecordsLimitKey, DefaultRecordsLimit, 1, 500);

    /// <summary>記錄查詢筆數上限寫入（§379）。</summary>
    public static int SaveRecordsLimit(SqliteStore store, int value) => WriteClampedInt(store, RecordsLimitKey, value, 1, 500);

    /// <summary>記錄查詢卡號條件（§379）：空字串＝不限。</summary>
    public static string ReadRecordsCard(SqliteStore store)
        => new SettingsRepository(store).GetOrDefault(RecordsCardKey, string.Empty).Trim();

    /// <summary>記錄查詢卡號條件寫入（§379）。</summary>
    public static void SaveRecordsCard(SqliteStore store, string? card)
        => new SettingsRepository(store).Set(RecordsCardKey, (card ?? string.Empty).Trim());

    /// <summary>記錄查詢放行條件（§379）：all／true／false。</summary>
    public static string ReadRecordsGranted(SqliteStore store)
    {
        var raw = new SettingsRepository(store).GetOrDefault(RecordsGrantedKey, "all");
        return raw is "true" or "false" ? raw : "all";
    }

    /// <summary>記錄查詢放行條件寫入（§379）。</summary>
    public static void SaveRecordsGranted(SqliteStore store, string? granted)
    {
        var value = granted is "true" or "false" ? granted : "all";
        new SettingsRepository(store).Set(RecordsGrantedKey, value);
    }

    /// <summary>讀取報表欄位清單（§385）：逗號分隔，空＝全部。</summary>
    public static string ReadReportCols(SqliteStore store)
        => new SettingsRepository(store).GetOrDefault(ReportColsKey, string.Empty).Trim();

    /// <summary>寫入報表欄位清單（§385）。</summary>
    public static void SaveReportCols(SqliteStore store, string? cols)
        => new SettingsRepository(store).Set(ReportColsKey, (cols ?? string.Empty).Trim());

    private static int ReadClampedInt(SqliteStore store, string key, int fallback, int min, int max)
    {
        var raw = new SettingsRepository(store).GetOrDefault(key, fallback.ToString(CultureInfo.InvariantCulture));
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;
    }

    private static int WriteClampedInt(SqliteStore store, string key, int value, int min, int max)
    {
        var clamped = Math.Clamp(value, min, max);
        new SettingsRepository(store).Set(key, clamped.ToString(CultureInfo.InvariantCulture));
        return clamped;
    }

    private static DataTable RecordsQuery(SqliteStore store, bool report)
    {
        var table = Table("AccessColTime", "AccessColCardNo", "AccessColDoor", "AccessColDirection", "AccessColGranted", "AccessColReason", "AccessColName");
        var repo = new AccessEventInquiryRepository(store);
        var granted = ReadRecordsGranted(store) switch
        {
            "true" => (bool?)true,
            "false" => (bool?)false,
            _ => null,
        };
        var card = ReadRecordsCard(store);
        var query = new AccessInquiryQuery(
            CardNo: card.Length == 0 ? null : card,
            FromUtc: DateTime.UtcNow.AddDays(-ReadRecordsDays(store)),
            Granted: granted,
            Limit: report ? AccessEventInquiryRepository.ReportMaxLimit : ReadRecordsLimit(store));
        var result = report ? repo.SearchReport(query) : repo.Search(query);
        foreach (var row in result.Rows)
        {
            Row(table, row.OccurredAtUtc, row.CardNo, row.DoorName ?? row.DoorId.ToString(CultureInfo.InvariantCulture), row.Direction, row.Granted, row.Reason, row.EmployeeName ?? row.EmpId);
        }
        return table;
    }

    private static DataTable Attendance(SqliteStore store)
    {
        var table = Table("AccessColTime", "AccessColCardNo", "AccessColCount", "AccessColDetail");
        var events = new DoorEventRepository(store).Query(new DoorEventQuery(FromUtc: DateTime.UtcNow.AddDays(-7), Limit: 5000));
        foreach (var day in AccessAttendancePolicy.Build(events, TimeSpan.Zero))
        {
            Row(
                table,
                day.Date,
                day.CardId,
                day.InCount,
                string.Format(CultureInfo.InvariantCulture, Localizer.T("Access.AttendanceDetail"), day.OutCount, day.DeniedCount));
        }
        return table;
    }

    private static DataTable Anomaly(SqliteStore store)
    {
        var table = Table("AccessColKind", "AccessColCardNo", "AccessColDoor", "AccessColCount", "AccessColTime", "AccessColDetail");
        var report = new AccessAnomalyRepository(store).Query();
        foreach (var finding in report.Findings)
        {
            Row(
                table,
                AccessAnomalyRules.KindLabel(finding.Kind),
                finding.CardId,
                finding.DoorName ?? finding.DoorId.ToString(CultureInfo.InvariantCulture),
                finding.Count,
                finding.FirstAtUtc,
                finding.Detail);
        }
        return table;
    }

    private static DataTable Maintenance(SqliteStore store)
    {
        var table = Table("AccessColName", "AccessColTime", "AccessColCount", "AccessColValue");
        var dir = Path.Combine(
            Path.GetDirectoryName(store.DatabasePath) ?? Path.GetTempPath(),
            Path.GetFileNameWithoutExtension(store.DatabasePath) + "-snapshots");
        foreach (var snapshot in new AccessConfigSnapshotStore(dir).ListDetailed())
        {
            Row(table, snapshot.Name, snapshot.CreatedAtUtc, snapshot.RowCount, snapshot.SizeBytes);
        }
        return table;
    }
}
