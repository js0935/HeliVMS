using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>一次到期檢查的結果（§165）：即將到期張數、已過期張數、實際寫入的事件數。</summary>
public sealed record AccessCardExpiryCheckResult(int ExpiringSoon, int Expired, int EventsWritten);

/// <summary>
/// 卡片到期提醒監看（§165）：每日（或啟動時）檢查一次即將到期與已過期的卡片，
/// 各寫一筆事件中心事件（<c>access_card_expiring</c>／<c>access_card_expired</c>，channel_id 為 NULL）
/// 並走 <see cref="NotificationService.Enqueue"/> 外送，另寫一筆 <c>access.card.expiry_check</c> 稽核摘要。
/// <para>
/// 提醒天數讀設定鍵 <see cref="AccessCardExpiryPolicy.DaysSettingKey"/>（1–365，預設 7）；
/// <see cref="RunIfDue"/> 以 UTC 日期去重，同一天只跑一次（啟動時先跑一次）。
/// </para>
/// </summary>
public sealed class AccessCardExpiryMonitor : IDisposable
{
    private readonly AccessCardRepository _cards;
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _tick;
    private readonly object _gate = new();
    private Timer? _timer;
    private DateTime? _lastRunDate;
    private bool _disposed;

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessCardExpiryMonitor(
        SqliteStore store,
        Action<AlarmEventRecord>? notify = null,
        Func<DateTime>? clock = null,
        TimeSpan? interval = null,
        Action<string>? log = null)
    {
        _cards = new AccessCardRepository(store);
        _settings = new SettingsRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _audit = new AuditLogRepository(store);
        _notify = notify;
        _clock = clock ?? (() => DateTime.UtcNow);
        _tick = interval ?? TimeSpan.FromHours(1);
        Log = log;
    }

    /// <summary>啟動背景計時器：立即檢查一次，之後每 <c>interval</c>（預設 1 小時）確認是否跨日。</summary>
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
            Log?.Invoke($"卡片到期檢查例外：{ex.Message}");
        }
    }

    /// <summary>
    /// 每日一次：同一個 UTC 日期已跑過就回 null；否則跑 <see cref="CheckOnce"/>。
    /// </summary>
    public AccessCardExpiryCheckResult? RunIfDue()
    {
        var now = _clock();
        lock (_gate)
        {
            if (_lastRunDate == now.Date)
            {
                return null;
            }

            _lastRunDate = now.Date;
        }

        return CheckOnce(now);
    }

    /// <summary>
    /// 立即檢查一次：對每張符合條件的卡寫事件中心事件＋通知，最後寫一筆稽核摘要。
    /// 單張卡寫入失敗只記日誌，不中斷其他卡與稽核。
    /// </summary>
    public AccessCardExpiryCheckResult CheckOnce(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? _clock();
        var warnDays = AccessCardExpiryPolicy.ReadWarnDays(_settings);
        var expiring = 0;
        var expired = 0;
        var written = 0;

        foreach (var card in _cards.List())
        {
            var state = AccessCardExpiryPolicy.Evaluate(card, now, warnDays);
            if (state == AccessCardExpiryState.None)
            {
                continue;
            }

            if (state == AccessCardExpiryState.Expired)
            {
                expired++;
            }
            else
            {
                expiring++;
            }

            try
            {
                var daysLeft = AccessCardExpiryPolicy.DaysLeft(card, now);
                var record = AccessCardExpiryAlarm.Build(card, state, now, warnDays, daysLeft);
                var id = _alarmEvents.Insert(null, record.EventType, record.StartUtc, null, record.Detail);
                record = AccessCardExpiryAlarm.Build(card, state, now, warnDays, daysLeft, id);
                _notify?.Invoke(record);
                written++;
            }
            catch (Exception ex)
            {
                Log?.Invoke($"卡片 {card.CardNo} 到期事件寫入失敗：{ex.Message}");
            }
        }

        _audit.Record(
            null,
            "access.card.expiry_check",
            AuditCategories.Access,
            "access_card",
            null,
            $"warnDays={warnDays} expiring={expiring} expired={expired}");
        return new AccessCardExpiryCheckResult(expiring, expired, written);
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
