using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次自動開門檢查的結果（§166）：時段內的門數、成功開門數、已觸發或無法觸發而略過數。</summary>
public sealed record AccessAutoOpenCheckResult(int Due, int Triggered, int Skipped);

/// <summary>
/// 自動開門排程監看（§166）：門綁定時段群組（<c>access_doors.auto_open_group_id</c>）後，
/// 進入時段時送一次開門命令（沿用 <see cref="PongeeAccessHost.OpenDoorAsync"/> 的互鎖檢查與開門記錄），
/// 每個時段只嘗試一次（<c>auto_open_last_slot_utc</c> 去重），並寫 <c>access.door.autoopen</c> 稽核。
/// <para>
/// 假日（<c>access_holidays</c>）不自動開門；時段判定走 <see cref="AccessAutoOpenPolicy.DueSlot"/>，
/// 本地時鐘偏移預設取系統時區（可注入以便測試）。真正的「持續解鎖」命令 Pongee 尚未解出（見 §81／§166），
/// 所以這裡送的是開門脈衝，門依開門時間復歸。
/// </para>
/// </summary>
public sealed class AccessAutoOpenMonitor : IDisposable
{
    private readonly AccessDoorRepository _doors;
    private readonly AccessTimeRepository _time;
    private readonly AuditLogRepository _audit;
    private readonly Func<long, CancellationToken, Task<bool>>? _openDoor;
    private readonly Func<DateTime> _clock;
    private readonly Func<DateTime, TimeSpan> _utcOffset;
    private readonly TimeSpan _tick;
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _disposed;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessAutoOpenMonitor(
        SqliteStore store,
        Func<long, CancellationToken, Task<bool>>? openDoor = null,
        Func<DateTime>? clock = null,
        Func<DateTime, TimeSpan>? utcOffset = null,
        TimeSpan? interval = null,
        Action<string>? log = null)
    {
        _doors = new AccessDoorRepository(store);
        _time = new AccessTimeRepository(store);
        _audit = new AuditLogRepository(store);
        _openDoor = openDoor;
        _clock = clock ?? (() => DateTime.UtcNow);
        _utcOffset = utcOffset ?? (now => TimeZoneInfo.Local.GetUtcOffset(now));
        _tick = interval ?? TimeSpan.FromSeconds(30);
        Log = log;
    }

    /// <summary>啟動背景計時器：立即檢查一次，之後每 <c>interval</c>（預設 30 秒）檢查一次。</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _timer is not null)
            {
                return;
            }

            _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, _tick);
        }
    }

    /// <summary>停止背景計時器。</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Tick() => _ = Task.Run(TickAsync);

    private async Task TickAsync()
    {
        try
        {
            await CheckOnceAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log?.Invoke($"自動開門檢查例外：{ex.Message}");
        }
    }

    /// <summary>同步版檢查一次（測試／關機前用）。</summary>
    public AccessAutoOpenCheckResult CheckOnce(DateTime? nowUtc = null)
        => CheckOnceAsync(nowUtc).GetAwaiter().GetResult();

    /// <summary>
    /// 檢查一次：對每道綁定自動開門群組的啟用門判定是否在時段內；在時段內且這個時段尚未觸發過就送一次開門。
    /// 不論開門成敗都記下這個時段（避免每輪重送）並寫稽核（outcome=opened／failed／error:…）。
    /// </summary>
    public async Task<AccessAutoOpenCheckResult> CheckOnceAsync(
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        var now = nowUtc ?? _clock();
        var offset = _utcOffset(now);
        var holidays = _time.HolidaySet();
        var groups = _time.ListGroups().Select(static g => g.Id).ToHashSet();
        // §175：同一個群組的時段只查一次（原本每道門各查一次 DB）。
        var windowsByGroup = new Dictionary<long, IReadOnlyList<AccessTimeWindow>>();
        var due = 0;
        var triggered = 0;
        var skipped = 0;

        foreach (var door in _doors.List())
        {
            if (!door.Enabled || door.AutoOpenGroupId is not { } groupId || !groups.Contains(groupId))
            {
                continue;
            }

            if (!windowsByGroup.TryGetValue(groupId, out var windows))
            {
                windows = _time.ListWindowsForGroup(groupId);
                windowsByGroup[groupId] = windows;
            }

            var slot = AccessAutoOpenPolicy.DueSlot(windows, now, offset, holidays);
            if (slot is null)
            {
                continue;
            }

            due++;
            if (door.AutoOpenLastSlotUtc == slot || _openDoor is null)
            {
                skipped++;
                continue;
            }

            var opened = false;
            var outcome = "opened";
            try
            {
                opened = await _openDoor(door.Id, cancellationToken).ConfigureAwait(false);
                if (!opened)
                {
                    outcome = "failed";
                }
            }
            catch (Exception ex)
            {
                outcome = $"error:{ex.Message}";
                Log?.Invoke($"門 {door.Name} 自動開門例外：{ex.Message}");
            }

            _doors.MarkAutoOpenTriggered(door.Id, slot.Value);
            _audit.Record(
                null,
                AccessAutoOpenPolicy.AuditAction,
                AuditCategories.Access,
                "access_door",
                door.Id,
                $"slot={SqliteStore.Iso(slot.Value)} group={groupId} outcome={outcome}");
            if (opened)
            {
                triggered++;
            }
        }

        return new AccessAutoOpenCheckResult(due, triggered, skipped);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
