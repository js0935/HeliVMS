using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次自動異常偵測的結果（§278）：是否啟用、有沒有跑、發現筆數、通知了幾類、執行時刻。</summary>
public sealed record AccessAnomalyMonitorResult(
    bool Enabled,
    bool Ran,
    int Findings,
    int NotifiedKinds,
    DateTime? LastRunUtc);

/// <summary>
/// 異常刷卡偵測排程監看（§278）：開關、間隔小時、掃描天數與通知門檻讀設定鍵
/// （<see cref="AccessAnomalySchedulePolicy"/>）。
/// <para>
/// 每次到期時跑一次 <see cref="AccessAnomalyRepository.Query"/>：依類型分組，某類發現數達門檻且
/// 今天（UTC 日）尚未通知過，就寫事件中心事件（<c>access_anomaly_detected</c>）＋外送通知；
/// 同類異常同一天只通知一次。最後更新狀態鍵（<c>last_run_utc</c>／<c>last_count</c>，不記設定稽核）
/// 並寫一筆 <c>access.anomaly.auto</c> 稽核摘要。
/// </para>
/// </summary>
public sealed class AccessAnomalyMonitor : IDisposable
{
    private readonly AccessAnomalyRepository _anomalies;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _tick;
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _disposed;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessAnomalyMonitor(
        SqliteStore store,
        Action<AlarmEventRecord>? notify = null,
        Func<DateTime>? clock = null,
        TimeSpan? interval = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _anomalies = new AccessAnomalyRepository(store);
        _settings = new SettingsRepository(store);
        _audit = new AuditLogRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _notify = notify;
        _clock = clock ?? (() => DateTime.UtcNow);
        _tick = interval ?? TimeSpan.FromMinutes(15);
        Log = log;
    }

    /// <summary>啟動背景計時器：立即檢查一次，之後每 <c>interval</c>（預設 15 分鐘）確認是否到期。</summary>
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
            Log?.Invoke($"自動異常偵測例外：{ex.Message}");
        }
    }

    /// <summary>到期才跑：未啟用或未到期回 <c>null</c>；到期則跑 <see cref="RunOnce"/>。</summary>
    public AccessAnomalyMonitorResult? RunIfDue()
    {
        var now = _clock();
        var settings = AccessAnomalySchedulePolicy.ReadSettings(_settings);
        if (!settings.Enabled)
        {
            return null;
        }

        var last = AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings);
        if (!AccessAnomalySchedulePolicy.IsDue(settings, now, last))
        {
            return null;
        }

        lock (_gate)
        {
            var current = AccessAnomalySchedulePolicy.ReadSettings(_settings);
            var lastNow = AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings);
            if (!AccessAnomalySchedulePolicy.IsDue(current, now, lastNow))
            {
                return null;
            }

            return RunOnce(now, current, manual: false);
        }
    }

    /// <summary>立即跑一次（手動觸發，不受啟用開關與到期判斷限制）。</summary>
    public AccessAnomalyMonitorResult RunNow()
        => RunOnce(_clock(), AccessAnomalySchedulePolicy.ReadSettings(_settings), manual: true);

    /// <summary>跑一次偵測：達門檻且今天未通知的類型寫事件＋通知，最後寫稽核並更新狀態鍵。</summary>
    public AccessAnomalyMonitorResult RunOnce(DateTime nowUtc, AccessAnomalyScheduleSettings settings, bool manual)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var report = _anomalies.Query(
            new AccessAnomalyOptions(Days: settings.Days),
            TimeZoneInfo.Local.GetUtcOffset(nowUtc),
            nowUtc);
        var groups = report.Findings
            .GroupBy(static f => f.Kind, StringComparer.Ordinal)
            .OrderBy(static g => g.Key, StringComparer.Ordinal)
            .ToList();
        var notified = 0;
        foreach (var group in groups)
        {
            var count = group.Count();
            if (count < settings.NotifyThreshold)
            {
                continue;
            }

            if (AccessAnomalySchedulePolicy.WasNotifiedOn(_settings, group.Key, nowUtc))
            {
                continue;
            }

            var detail = $"kind=anomaly;type={group.Key};count={count};threshold={settings.NotifyThreshold};days={settings.Days}";
            try
            {
                var id = _alarmEvents.Insert(null, EventTaxonomy.AccessAnomalyDetected, nowUtc, null, detail);
                AccessAnomalySchedulePolicy.MarkNotified(_settings, group.Key, nowUtc);
                _notify?.Invoke(new AlarmEventRecord
                {
                    Id = id,
                    ChannelId = 0,
                    EventType = EventTaxonomy.AccessAnomalyDetected,
                    StartUtc = nowUtc,
                    Detail = detail,
                });
                notified++;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"異常偵測事件寫入失敗（{group.Key}）：{ex.Message}");
            }
        }

        _settings.SetWithoutAudit(AccessAnomalySchedulePolicy.LastRunSettingKey, SqliteStore.Iso(nowUtc));
        _settings.SetWithoutAudit(
            AccessAnomalySchedulePolicy.LastCountSettingKey,
            report.Findings.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _audit.Record(
            "system",
            "access.anomaly.auto",
            AuditCategories.Access,
            "access_anomaly",
            null,
            $"days={settings.Days};findings={report.Findings.Count};kinds={groups.Count};notified={notified};manual={(manual ? 1 : 0)}");
        return new AccessAnomalyMonitorResult(settings.Enabled, true, report.Findings.Count, notified, nowUtc);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
