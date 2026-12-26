using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次緊急全開的結果（§167）：已作用中（不重送）時 Doors／Opened／Failed 為 0。</summary>
public sealed record AccessEmergencyTriggerResult(
    long ReleaseId,
    string Scope,
    long? GroupId,
    bool AlreadyActive,
    int Doors,
    int Opened,
    int Failed);

/// <summary>解除結果（§167）：解除的紀錄筆數。</summary>
public sealed record AccessEmergencyReleaseResult(int Released);

/// <summary>
/// 消防／緊急全開（§167）：對全部啟用門（<c>scope=all</c>）或指定互鎖門組內的啟用門（<c>scope=group</c>）
/// 送開門命令——**不受互鎖阻擋**（開門委派由呼叫端注入，App 用 <see cref="PongeeAccessHost.EmergencyOpenDoorAsync"/>，
/// Web API 用跳過互鎖的 <c>PongeeDoorCommandService</c>）。
/// <para>
/// 觸發：寫 <c>access_emergency_releases</c>（同範圍已作用中則不重送）、事件中心（<c>access_emergency_release</c>，
/// channel NULL）、通知外送（有注入時）與稽核 <c>access.emergency.trigger</c>；
/// 解除：把作用中紀錄標為解除、寫事件中心（<c>access_emergency_clear</c>）與稽核 <c>access.emergency.release</c>。
/// </para>
/// </summary>
public sealed class AccessEmergencyService
{
    private readonly AccessDoorRepository _doors;
    private readonly AccessInterlockRepository _interlock;
    private readonly AccessEmergencyRepository _releases;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;
    private readonly Func<long, CancellationToken, Task<bool>>? _openDoor;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<DateTime> _clock;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessEmergencyService(
        SqliteStore store,
        Func<long, CancellationToken, Task<bool>>? openDoor = null,
        Action<AlarmEventRecord>? notify = null,
        Func<DateTime>? clock = null,
        Action<string>? log = null)
    {
        _doors = new AccessDoorRepository(store);
        _interlock = new AccessInterlockRepository(store);
        _releases = new AccessEmergencyRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _audit = new AuditLogRepository(store);
        _openDoor = openDoor;
        _notify = notify;
        _clock = clock ?? (() => DateTime.UtcNow);
        Log = log;
    }

    /// <summary>目前作用中的緊急全開紀錄（新到舊）。</summary>
    public IReadOnlyList<AccessEmergencyRelease> ListActive() => _releases.ListActive();

    /// <summary>
    /// 觸發緊急全開。<paramref name="scope"/> 必須是 <c>all</c> 或 <c>group</c>（group 需存在的互鎖門組），
    /// 否則丟 <see cref="ArgumentException"/>（API 轉 400）。同範圍已作用中時不重送，回 <c>AlreadyActive=true</c>。
    /// </summary>
    public async Task<AccessEmergencyTriggerResult> TriggerAsync(
        string? scope,
        long? groupId,
        string source,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var normalized = AccessEmergencyPolicy.NormalizeScope(scope)
            ?? throw new ArgumentException("scope 必須是 all 或 group。", nameof(scope));
        if (normalized == AccessEmergencyPolicy.ScopeGroup)
        {
            if (groupId is not { } gid || gid <= 0 || _interlock.GetGroup(gid) is null)
            {
                throw new ArgumentException("找不到互鎖門組。", nameof(groupId));
            }
        }
        else
        {
            groupId = null;
        }

        var now = _clock();
        var (releaseId, created) = _releases.Trigger(normalized, groupId, source ?? string.Empty, null, now);
        if (!created)
        {
            return new AccessEmergencyTriggerResult(releaseId, normalized, groupId, true, 0, 0, 0);
        }

        var enabledDoorIds = _doors.List().Where(static d => d.Enabled).Select(static d => d.Id);
        var groupDoorIds = normalized == AccessEmergencyPolicy.ScopeGroup
            ? _interlock.ListDoorIds(groupId!.Value)
            : [];
        var doorIds = AccessEmergencyPolicy.ResolveDoorIds(normalized, groupId, enabledDoorIds, groupDoorIds);
        var opened = 0;
        var failed = 0;
        foreach (var doorId in doorIds)
        {
            if (_openDoor is null)
            {
                failed++;
                continue;
            }

            try
            {
                if (await _openDoor(doorId, cancellationToken).ConfigureAwait(false))
                {
                    opened++;
                }
                else
                {
                    failed++;
                }
            }
            catch (Exception ex)
            {
                failed++;
                Log?.Invoke($"緊急全開：門 {doorId} 開門例外：{ex.Message}");
            }
        }

        var record = AccessEmergencyAlarm.BuildRelease(releaseId, normalized, groupId, doorIds.Count, opened, failed, source ?? string.Empty, now);
        var eventId = _alarmEvents.Insert(null, record.EventType, record.StartUtc, null, record.Detail);
        record = AccessEmergencyAlarm.BuildRelease(releaseId, normalized, groupId, doorIds.Count, opened, failed, source ?? string.Empty, now, eventId);
        _notify?.Invoke(record);
        _audit.Record(
            actor,
            AccessEmergencyPolicy.AuditTrigger,
            AuditCategories.Access,
            "access_emergency_release",
            releaseId,
            $"scope={normalized} group={groupId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"} doors={doorIds.Count} opened={opened} failed={failed} source={source}");
        return new AccessEmergencyTriggerResult(releaseId, normalized, groupId, false, doorIds.Count, opened, failed);
    }

    /// <summary>
    /// 解除緊急全開：<paramref name="releaseId"/> 有給只解除該筆、沒給解除全部作用中；寫事件中心（解除筆數 &gt; 0 時）
    /// 與稽核 <c>access.emergency.release</c>。
    /// </summary>
    public AccessEmergencyReleaseResult Release(long? releaseId, string source, string actor, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? _clock();
        var released = _releases.ReleaseActive(releaseId, now);
        if (released > 0)
        {
            var record = AccessEmergencyAlarm.BuildClear(released, source ?? string.Empty, now);
            var eventId = _alarmEvents.Insert(null, record.EventType, record.StartUtc, null, record.Detail);
            record = AccessEmergencyAlarm.BuildClear(released, source ?? string.Empty, now, eventId);
            _notify?.Invoke(record);
        }

        _audit.Record(
            actor,
            AccessEmergencyPolicy.AuditRelease,
            AuditCategories.Access,
            "access_emergency_release",
            releaseId,
            $"released={released} source={source}");
        return new AccessEmergencyReleaseResult(released);
    }
}
