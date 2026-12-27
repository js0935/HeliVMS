using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次自動對時檢查的結果（§184）：是否啟用、對了幾道門、偏差超標幾道、寫了幾筆事件。</summary>
public sealed record AccessTimeSyncCheckResult(bool Enabled, int DoorsSynced, int Drifted, int EventsWritten);

/// <summary>
/// 時鐘偏差事件（§184）：把偏差超標的門轉成事件中心事件（<c>access_clock_drift</c>，channel_id NULL）。
/// 明細固定格式：<c>kind=drift;doorId=N;name=…;offset=N;max=N</c>（offset 為門的時鐘偏移秒數，正＝比主機快）。
/// </summary>
public static class AccessClockDriftAlarm
{
    /// <summary>事件類型。</summary>
    public const string EventType = EventTaxonomy.AccessClockDrift;

    /// <summary>組一筆偏差事件記錄。</summary>
    public static AlarmEventRecord Build(AccessDoor door, DateTime atUtc, int maxOffsetSeconds, long id = 0) =>
        new()
        {
            Id = id,
            ChannelId = 0,
            EventType = EventType,
            StartUtc = atUtc,
            Detail = $"kind=drift;doorId={door.Id};name={door.Name};offset={door.ClockOffsetSeconds};max={maxOffsetSeconds}",
        };
}

/// <summary>
/// 定期自動對時與偏差告警監看（§184）：開關與間隔讀設定鍵（<see cref="AccessTimeSyncPolicy"/>）。
/// <para>
/// 每次 <see cref="CheckOnce"/>：到期的門（從未對時或超過間隔小時）記錄對時時刻；時鐘偏移絕對值超過門檻的門
/// 寫一筆事件中心事件＋外送（同一道門同一天只報一次），最後寫一筆 <c>access.timesync.auto</c> 稽核摘要。
/// </para>
/// </summary>
public sealed class AccessTimeSyncMonitor : IDisposable
{
    private readonly AccessDoorRepository _doors;
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _tick;
    private readonly object _gate = new();
    private readonly Dictionary<long, DateTime> _driftAlertDates = [];
    private Timer? _timer;
    private DateTime? _lastRunUtc;
    private bool _disposed;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessTimeSyncMonitor(
        SqliteStore store,
        Action<AlarmEventRecord>? notify = null,
        Func<DateTime>? clock = null,
        TimeSpan? interval = null,
        Action<string>? log = null)
    {
        _doors = new AccessDoorRepository(store);
        _settings = new SettingsRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _audit = new AuditLogRepository(store);
        _notify = notify;
        _clock = clock ?? (() => DateTime.UtcNow);
        _tick = interval ?? TimeSpan.FromMinutes(15);
        Log = log;
    }

    /// <summary>啟動背景計時器：立即檢查一次，之後每 <c>interval</c>（預設 15 分鐘）確認是否到間隔。</summary>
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

    private void Tick()
    {
        try
        {
            RunIfDue();
        }
        catch (Exception ex)
        {
            Log?.Invoke($"自動對時檢查例外：{ex.Message}");
        }
    }

    /// <summary>
    /// 到間隔才跑：未啟用回 null；距上次執行未滿設定的間隔小時回 null；否則跑 <see cref="CheckOnce"/>。
    /// </summary>
    public AccessTimeSyncCheckResult? RunIfDue()
    {
        var now = _clock();
        var settings = AccessTimeSyncPolicy.ReadSettings(_settings);
        if (!settings.Enabled)
        {
            return null;
        }

        lock (_gate)
        {
            if (_lastRunUtc is { } last && (now - last).TotalHours < settings.IntervalHours)
            {
                return null;
            }

            _lastRunUtc = now;
        }

        return CheckOnce(now);
    }

    /// <summary>
    /// 立即檢查一次：對到期的門記對時時刻、對偏差超標的門寫事件＋通知（同門同日一次），最後寫一筆稽核摘要。
    /// 未啟用時什麼都不做、不寫稽核。
    /// </summary>
    public AccessTimeSyncCheckResult CheckOnce(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? _clock();
        var settings = AccessTimeSyncPolicy.ReadSettings(_settings);
        if (!settings.Enabled)
        {
            return new AccessTimeSyncCheckResult(false, 0, 0, 0);
        }

        var synced = 0;
        var drifted = 0;
        var written = 0;
        foreach (var door in _doors.List())
        {
            if (AccessTimeSyncPolicy.IsDue(door, now, settings.IntervalHours))
            {
                try
                {
                    _doors.RecordTimeSync(door.Id, now);
                    synced++;
                }
                catch (Exception ex)
                {
                    Log?.Invoke($"門 {door.Id} 記錄對時失敗：{ex.Message}");
                }
            }

            if (!AccessTimeSyncPolicy.IsDrifted(door, settings.MaxOffsetSeconds))
            {
                continue;
            }

            drifted++;
            lock (_gate)
            {
                if (_driftAlertDates.TryGetValue(door.Id, out var alerted) && alerted == now.Date)
                {
                    continue;
                }

                _driftAlertDates[door.Id] = now.Date;
            }

            try
            {
                var record = AccessClockDriftAlarm.Build(door, now, settings.MaxOffsetSeconds);
                var id = _alarmEvents.Insert(null, record.EventType, record.StartUtc, null, record.Detail);
                _notify?.Invoke(AccessClockDriftAlarm.Build(door, now, settings.MaxOffsetSeconds, id));
                written++;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"門 {door.Id} 時鐘偏差事件寫入失敗：{ex.Message}");
            }
        }

        _audit.Record(
            null,
            "access.timesync.auto",
            AuditCategories.Access,
            "access_door",
            null,
            $"intervalHours={settings.IntervalHours} maxOffset={settings.MaxOffsetSeconds} synced={synced} drifted={drifted} events={written}");
        return new AccessTimeSyncCheckResult(true, synced, drifted, written);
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
