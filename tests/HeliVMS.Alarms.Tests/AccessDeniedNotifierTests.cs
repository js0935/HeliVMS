using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 刷卡被拒通知（§172）：預設關閉不寫事件不通知；開啟後被拒事件寫事件中心（channel NULL）＋通知，
/// 放行事件不處理；同一卡／門在節流窗內不重複通知、不同卡或門不受影響、窗滿後再通知；關閉設定後停止。
/// </summary>
public sealed class AccessDeniedNotifierTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;

    public AccessDeniedNotifierTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-denied-mon-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static DoorEvent Event(int doorId, string cardId, bool granted = false, string reason = "denied") =>
        new(1, 1, doorId, cardId, "In", granted, reason, T0);

    private AccessDeniedNotifier Notifier(List<AlarmEventRecord> sent, Func<DateTime>? now = null)
        => new(_store, sent.Add, clock: now ?? (() => T0));

    private IReadOnlyList<AlarmEventRecord> DeniedEvents()
        => _alarmEvents.ListByRange(null, T0.AddDays(-1), T0.AddDays(1))
            .Where(e => e.EventType == AccessDeniedAlarm.EventType)
            .ToList();

    [Fact]
    public void 預設關閉時不寫事件也不通知()
    {
        var sent = new List<AlarmEventRecord>();
        var notifier = Notifier(sent);

        Assert.False(notifier.Notify(Event(1, "00090001")));
        Assert.Empty(sent);
        Assert.Empty(DeniedEvents());
    }

    [Fact]
    public void 開啟後被拒事件寫事件中心並通知而放行事件不處理()
    {
        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        var sent = new List<AlarmEventRecord>();
        var notifier = Notifier(sent);

        Assert.True(notifier.Notify(Event(3, "00090002", reason: "unknown-card")));
        Assert.False(notifier.Notify(Event(3, "00090003", granted: true)));

        var evt = Assert.Single(DeniedEvents());
        Assert.Contains("kind=denied", evt.Detail);
        Assert.Contains("doorId=3", evt.Detail);
        Assert.Contains("cardId=00090002", evt.Detail);
        Assert.Contains("direction=In", evt.Detail);
        Assert.Contains("reason=unknown-card", evt.Detail);

        var notified = Assert.Single(sent);
        Assert.True(notified.Id > 0);
        Assert.Equal(AccessDeniedAlarm.EventType, notified.EventType);
        Assert.Equal(0, notified.ChannelId);
    }

    [Fact]
    public void 同一卡同一門在節流窗內不重複通知不同卡或門不受影響()
    {
        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        var sent = new List<AlarmEventRecord>();
        var now = T0;
        var notifier = Notifier(sent, () => now);

        Assert.True(notifier.Notify(Event(1, "00090010")));
        // 30 秒後同一卡同一門 → 節流。
        now = T0.AddSeconds(30);
        Assert.False(notifier.Notify(Event(1, "00090010")));
        Assert.Single(sent);

        // 同一門不同卡、同一卡不同門 → 不節流。
        Assert.True(notifier.Notify(Event(1, "00090011")));
        Assert.True(notifier.Notify(Event(2, "00090010")));
        Assert.Equal(3, sent.Count);

        // 窗滿（60 秒）→ 再通知。
        now = T0.AddSeconds(60);
        Assert.True(notifier.Notify(Event(1, "00090010")));
        Assert.Equal(4, sent.Count);
        Assert.Equal(4, DeniedEvents().Count);
    }

    [Fact]
    public void 關閉設定後不再通知()
    {
        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        var sent = new List<AlarmEventRecord>();
        var now = T0;
        var notifier = Notifier(sent, () => now);
        Assert.True(notifier.Notify(Event(1, "00090020")));

        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "0");
        now = T0.AddMinutes(5);
        Assert.False(notifier.Notify(Event(1, "00090020")));
        Assert.Single(sent);
    }

    [Fact]
    public void 通知回呼丟例外時會記下日誌且在節流窗內不重試()
    {
        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        var logs = new List<string>();
        var calls = 0;
        var notifier = new AccessDeniedNotifier(
            _store,
            _ =>
            {
                calls++;
                throw new IOException("通知外送失敗");
            },
            () => T0,
            log: logs.Add);

        Assert.False(notifier.Notify(Event(1, "00090030")));
        Assert.False(notifier.Notify(Event(1, "00090030")));
        var log = Assert.Single(logs);
        Assert.Contains("通知外送失敗", log);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void 沒有通知回呼時仍會寫事件中心()
    {
        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        var notifier = new AccessDeniedNotifier(_store, notify: null, clock: () => T0);

        Assert.True(notifier.Notify(Event(2, "00090040")));
        Assert.Single(DeniedEvents());
    }

    [Fact]
    public void 卡號為空的事件會寫入事件中心並以空字串節流()
    {
        _settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        var sent = new List<AlarmEventRecord>();
        var notifier = Notifier(sent);
        var evt = new DoorEvent(1, 1, 4, null!, "In", false, "denied", T0);

        Assert.True(notifier.Notify(evt));
        Assert.False(notifier.Notify(evt));
        Assert.Single(sent);
    }

}
