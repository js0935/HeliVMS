using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次訪客卡巡檢的結果（§282）：是否啟用、有沒有跑、即將到期數、已到期失效數、寫了幾筆事件。</summary>
public sealed record AccessVisitorMonitorResult(
    bool Enabled,
    bool Ran,
    int Expiring,
    int Expired,
    int EventsWritten,
    int Purged = 0,
    int OverdueReservationsCancelled = 0);

/// <summary>
/// 訪客／臨時卡到期巡檢監看（§282）：每日（UTC 日）一次——把即將到期的訪客卡（有效迄在
/// <see cref="AccessVisitorSchedulePolicy"/> 的提醒小時內）寫 <c>access_visitor_expiring</c> 事件＋通知
/// （同一天同一筆只提醒一次）；把已過有效迄的 issued／checked-in 卡自動標成 expired（
/// <see cref="AccessVisitorCardRepository.ExpireDue"/>）並各寫一筆 <c>access_visitor_expired</c> 事件＋通知；
/// 最後寫一筆 <c>access.visitor.sweep</c> 稽核摘要。未啟用時什麼都不做。
/// </summary>
public sealed class AccessVisitorMonitor : IDisposable
{
    private readonly AccessVisitorCardRepository _visitors;
    private readonly AccessVisitorReservationRepository _reservations;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _tick;
    private readonly object _gate = new();
    private readonly HashSet<long> _warnedIds = [];
    private Timer? _timer;
    private DateTime? _lastRunDate;
    private bool _disposed;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessVisitorMonitor(
        SqliteStore store,
        Action<AlarmEventRecord>? notify = null,
        Func<DateTime>? clock = null,
        TimeSpan? interval = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _visitors = new AccessVisitorCardRepository(store);
        _reservations = new AccessVisitorReservationRepository(store);
        _settings = new SettingsRepository(store);
        _audit = new AuditLogRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _notify = notify;
        _clock = clock ?? (() => DateTime.UtcNow);
        _tick = interval ?? TimeSpan.FromMinutes(15);
        Log = log;
    }

    /// <summary>啟動背景計時器：立即檢查一次，之後每 <c>interval</c>（預設 15 分鐘）確認是否跨日。</summary>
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
            Log?.Invoke($"訪客卡到期巡檢例外：{ex.Message}");
        }
    }

    /// <summary>每日一次：同一個 UTC 日期已跑過或未啟用回 <c>null</c>；否則跑 <see cref="RunOnce"/>。</summary>
    public AccessVisitorMonitorResult? RunIfDue()
    {
        var now = _clock();
        var settings = AccessVisitorSchedulePolicy.ReadSettings(_settings);
        if (!settings.Enabled)
        {
            return null;
        }

        lock (_gate)
        {
            if (_lastRunDate == now.Date)
            {
                return null;
            }

            _lastRunDate = now.Date;
            _warnedIds.Clear();
            return RunOnceCore(now, settings, manual: false);
        }
    }

    /// <summary>立即巡檢一次（手動觸發，不受啟用開關與每日一次限制）。</summary>
    public AccessVisitorMonitorResult RunNow()
        => RunOnceCore(_clock(), AccessVisitorSchedulePolicy.ReadSettings(_settings), manual: true);

    /// <summary>跑一次巡檢（外部給時刻與設定）。</summary>
    public AccessVisitorMonitorResult RunOnce(DateTime nowUtc, AccessVisitorScheduleSettings settings, bool manual)
    {
        lock (_gate)
        {
            return RunOnceCore(nowUtc, settings, manual);
        }
    }

    private AccessVisitorMonitorResult RunOnceCore(DateTime now, AccessVisitorScheduleSettings settings, bool manual)
    {
        var written = 0;
        var expiring = _visitors.ListExpiringWithin(now, settings.WarnHours);
        foreach (var card in expiring)
        {
            if (!_warnedIds.Add(card.Id))
            {
                continue;
            }

            try
            {
                var id = _visitors.RecordVisitorEvent(EventTaxonomy.AccessVisitorExpiring, card, "expiring", now);
                _notify?.Invoke(new AlarmEventRecord
                {
                    Id = id,
                    ChannelId = 0,
                    EventType = EventTaxonomy.AccessVisitorExpiring,
                    StartUtc = now,
                    Detail = $"kind=visitor;id={card.Id};name={card.VisitorName};cardNo={card.CardNo};state=expiring",
                });
                written++;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"訪客到期提醒事件寫入失敗（{card.Id}）：{ex.Message}");
            }
        }

        var due = _visitors.ListDueForExpiry(now);
        if (due.Count > 0)
        {
            _visitors.ExpireDue(now);
        }

        foreach (var card in due)
        {
            try
            {
                var id = _visitors.RecordVisitorEvent(EventTaxonomy.AccessVisitorExpired, card, "expired", now);
                _notify?.Invoke(new AlarmEventRecord
                {
                    Id = id,
                    ChannelId = 0,
                    EventType = EventTaxonomy.AccessVisitorExpired,
                    StartUtc = now,
                    Detail = $"kind=visitor;id={card.Id};name={card.VisitorName};cardNo={card.CardNo};state=expired",
                });
                written++;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"訪客到期事件寫入失敗（{card.Id}）：{ex.Message}");
            }
        }

        // §287：逾時未到的訪客預約自動取消（寫事件中心＋通知），並清掉超過保留天數的舊預約。
        var overdue = _reservations.ListOverdueReservations(now);
        if (overdue.Count > 0)
        {
            _reservations.CancelOverdue(now);
        }

        foreach (var reservation in overdue)
        {
            try
            {
                var detail = $"kind=reservation;id={reservation.Id};name={reservation.VisitorName};scheduledTo={SqliteStore.Iso(reservation.ScheduledToUtc)}";
                var id = _alarmEvents.Insert(null, EventTaxonomy.AccessVisitorReservationExpired, now, null, detail);
                _notify?.Invoke(new AlarmEventRecord
                {
                    Id = id,
                    ChannelId = 0,
                    EventType = EventTaxonomy.AccessVisitorReservationExpired,
                    StartUtc = now,
                    Detail = detail,
                });
                written++;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"訪客預約逾時事件寫入失敗（{reservation.Id}）：{ex.Message}");
            }
        }

        // §284：清掉超過保留天數的過期／已簽離／已撤銷訪客記錄（§287 一併清舊預約）。
        var purged = _visitors.PurgeExpired(now, settings.RetainDays);
        var purgedReservations = _reservations.PurgeOld(now, settings.RetainDays);
        _audit.Record(
            "system",
            "access.visitor.sweep",
            AuditCategories.Access,
            "access_visitor_card",
            null,
            $"expiring={expiring.Count};expired={due.Count};events={written};purged={purged};overdue={overdue.Count};resPurged={purgedReservations};manual={(manual ? 1 : 0)}");
        return new AccessVisitorMonitorResult(
            settings.Enabled,
            true,
            expiring.Count,
            due.Count,
            written,
            purged,
            overdue.Count);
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
