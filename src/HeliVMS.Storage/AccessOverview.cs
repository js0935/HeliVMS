namespace HeliVMS.Storage;

/// <summary>
/// 門禁總覽的彙總數字（§178 規則；§194 抽成 Storage 共用）：Web /api/access/overview 與桌面門禁頁總覽
/// 用同一份計算，避免兩邊口徑漂移。
/// </summary>
public sealed record AccessOverview(
    int Devices,
    int DevicesOnline,
    int Doors,
    int DoorsOnline,
    int ActiveInterlocks,
    int ActiveEmergencyReleases,
    int AutoOpenActive,
    int Cards,
    int CardsExpiringSoon,
    int CardsExpired,
    int GrantedToday,
    int DeniedToday);

/// <summary>
/// 門禁總覽彙總（§194）：控制器／門數與在線數（心跳表）、作用中互鎖（成員門有門開著）、作用中緊急全開、
/// 自動開門中（與門清單同一套規則：一次預載群組／時段／假日）、卡片總數與到期狀態（提醒天數讀設定）、
/// 今日放行／拒絕（<see cref="AccessStatsRepository"/> 當日彙總）。
/// </summary>
public static class AccessOverviewBuilder
{
    /// <summary>以 <paramref name="nowUtc"/> 為基準算一次總覽。</summary>
    public static AccessOverview Build(SqliteStore store, DateTime nowUtc)
    {
        var devices = new AccessDeviceRepository(store);
        var doors = new AccessDoorRepository(store);
        var heartbeats = new AccessHeartbeatRepository(store);
        var interlock = new AccessInterlockRepository(store);
        var emergency = new AccessEmergencyRepository(store);
        var cards = new AccessCardRepository(store);
        var time = new AccessTimeRepository(store);
        var stats = new AccessStatsRepository(store);
        var settings = new SettingsRepository(store);

        var deviceList = devices.List();
        var doorList = doors.List();
        var heartbeatList = heartbeats.List();
        var onlineDevices = heartbeatList
            .Where(static h => h.Kind == AccessHeartbeatKind.Device && h.Online)
            .Select(static h => h.TargetId)
            .ToHashSet();
        var onlineDoors = heartbeatList
            .Where(static h => h.Kind == AccessHeartbeatKind.Door && h.Online)
            .Select(static h => h.TargetId)
            .ToHashSet();

        var activeInterlocks = interlock.ListGroups().Count(g =>
            interlock.ListDoorIds(g.Id).Any(id => interlock.GetOpening(id)?.IsOpenAt(nowUtc) == true));

        var offset = TimeZoneInfo.Local.GetUtcOffset(nowUtc);
        var groupIds = time.ListGroups().Select(static g => g.Id).ToHashSet();
        var holidays = time.HolidaySet();
        var windowsByGroup = new Dictionary<long, IReadOnlyList<AccessTimeWindow>>();
        IReadOnlyList<AccessTimeWindow> WindowsOf(long groupId)
        {
            if (!windowsByGroup.TryGetValue(groupId, out var cached))
            {
                cached = time.ListWindowsForGroup(groupId);
                windowsByGroup[groupId] = cached;
            }

            return cached;
        }

        var autoOpenActive = doorList.Count(d => d.Enabled
            && d.AutoOpenGroupId is { } gid
            && groupIds.Contains(gid)
            && AccessAutoOpenPolicy.IsActive(WindowsOf(gid), nowUtc, offset, holidays));

        var warnDays = AccessCardExpiryPolicy.ReadWarnDays(settings);
        var cardList = cards.List();
        var expiring = 0;
        var expired = 0;
        foreach (var card in cardList)
        {
            switch (AccessCardExpiryPolicy.Evaluate(card, nowUtc, warnDays))
            {
                case AccessCardExpiryState.ExpiringSoon:
                    expiring++;
                    break;
                case AccessCardExpiryState.Expired:
                    expired++;
                    break;
            }
        }

        var today = nowUtc.Date;
        var statsToday = stats.Query(today, today.AddDays(1), hourly: false, top: 0);

        return new AccessOverview(
            deviceList.Count,
            deviceList.Count(d => onlineDevices.Contains(d.Id)),
            doorList.Count,
            doorList.Count(d => onlineDoors.Contains(d.Id)),
            activeInterlocks,
            emergency.ListActive().Count,
            autoOpenActive,
            cardList.Count,
            expiring,
            expired,
            statsToday.Granted,
            statsToday.Denied);
    }
}
