using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 刷卡被拒通知（§172）：把 <c>door_events</c> 中被拒絕（<c>granted=false</c>）的事件轉成事件中心事件
/// （<c>access_denied</c>，channel NULL）並走 <see cref="NotificationService.Enqueue"/> 外送。
/// <para>
/// 開關讀設定鍵 <see cref="AccessDeniedNotifyPolicy.EnabledSettingKey"/>（每次呼叫重讀，改設定立即生效，預設關）；
/// 節流以「門＋卡號」為鍵（<see cref="AccessDeniedNotifyPolicy.DefaultThrottleSeconds"/> 秒，可注入），
/// 窗內同一卡在同一道門的後續拒絕不重複寫事件與通知。
/// </para>
/// </summary>
public sealed class AccessDeniedNotifier
{
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly Func<DateTime> _clock;
    private readonly TimeSpan _throttle;
    private readonly object _gate = new();
    private readonly Dictionary<(int DoorId, string CardId), DateTime> _lastNotified = [];

    /// <summary>日誌輸出（預設 null＝不輸出）。</summary>
    public Action<string>? Log { get; set; }

    public AccessDeniedNotifier(
        SqliteStore store,
        Action<AlarmEventRecord>? notify = null,
        Func<DateTime>? clock = null,
        TimeSpan? throttle = null,
        Action<string>? log = null)
    {
        _settings = new SettingsRepository(store);
        _alarmEvents = new AlarmEventRepository(store);
        _notify = notify;
        _clock = clock ?? (() => DateTime.UtcNow);
        _throttle = throttle ?? TimeSpan.FromSeconds(AccessDeniedNotifyPolicy.DefaultThrottleSeconds);
        Log = log;
    }

    /// <summary>
    /// 處理一筆門禁事件：只有被拒（<c>Granted=false</c>）、開關開啟且未被節流時才寫事件中心＋通知並回 true；
    /// 其餘（放行、關閉、節流中、寫入失敗）回 false。
    /// </summary>
    public bool Notify(DoorEvent doorEvent)
    {
        if (doorEvent.Granted)
        {
            return false;
        }

        if (!AccessDeniedNotifyPolicy.IsEnabled(_settings))
        {
            return false;
        }

        var now = _clock();
        var key = (doorEvent.DoorId, doorEvent.CardId ?? string.Empty);
        lock (_gate)
        {
            var last = _lastNotified.TryGetValue(key, out var at) ? at : (DateTime?)null;
            if (!AccessDeniedNotifyPolicy.ShouldNotify(last, now, _throttle))
            {
                return false;
            }

            // 先記下時間（失敗也不重試風暴）；窗內不再重複通知。
            _lastNotified[key] = now;
        }

        try
        {
            var record = AccessDeniedAlarm.Build(doorEvent, now);
            var id = _alarmEvents.Insert(null, record.EventType, record.StartUtc, null, record.Detail);
            record = AccessDeniedAlarm.Build(doorEvent, now, id);
            _notify?.Invoke(record);
            return true;
        }
        catch (Exception ex)
        {
            Log?.Invoke($"刷卡被拒通知寫入失敗（門 {doorEvent.DoorId}、卡 {doorEvent.CardId}）：{ex.Message}");
            return false;
        }
    }
}
