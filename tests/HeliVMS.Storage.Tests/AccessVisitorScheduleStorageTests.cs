using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 訪客到期巡檢的資料層（§282）：排程設定、到期前提醒名單、待失效名單、簽到／簽離寫事件中心。
/// </summary>
public sealed class AccessVisitorScheduleStorageTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AccessVisitorCardRepository _visitors;
    private readonly AlarmEventRepository _events;

    public AccessVisitorScheduleStorageTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-visitor-sched-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _visitors = new AccessVisitorCardRepository(_store);
        _events = new AlarmEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    [Fact]
    public void 排程設定預設停用且提醒小時夾回邊界()
    {
        var defaults = AccessVisitorSchedulePolicy.ReadSettings(_settings);
        Assert.False(defaults.Enabled);
        Assert.Equal(2, defaults.WarnHours);

        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, "1");
        _settings.Set(AccessVisitorSchedulePolicy.WarnHoursSettingKey, "99");
        var clamped = AccessVisitorSchedulePolicy.ReadSettings(_settings);
        Assert.True(clamped.Enabled);
        Assert.Equal(24, clamped.WarnHours);

        _settings.Set(AccessVisitorSchedulePolicy.WarnHoursSettingKey, "0");
        Assert.Equal(1, AccessVisitorSchedulePolicy.ReadSettings(_settings).WarnHours);
        Assert.True(AccessVisitorSchedulePolicy.IsValidWarnHours(1));
        Assert.True(AccessVisitorSchedulePolicy.IsValidWarnHours(24));
        Assert.False(AccessVisitorSchedulePolicy.IsValidWarnHours(25));
    }

    [Fact]
    public void 到期前提醒與待失效名單只挑對的卡()
    {
        var (expiringId, _) = _visitors.Issue("快到期", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        var (laterId, _) = _visitors.Issue("還很久", validFromUtc: Now, validToUtc: Now.AddHours(10), nowUtc: Now);
        var (expiredId, _) = _visitors.Issue("已過期", validFromUtc: Now.AddHours(-10), validToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-10));

        var expiring = _visitors.ListExpiringWithin(Now, 2);
        Assert.Equal([expiringId], expiring.Select(static v => v.Id).ToList());

        var due = _visitors.ListDueForExpiry(Now);
        Assert.Equal([expiredId], due.Select(static v => v.Id).ToList());
        Assert.DoesNotContain(due, v => v.Id == laterId);
    }

    [Fact]
    public void 簽到與簽離會寫事件中心事件()
    {
        var (id, _) = _visitors.Issue("甲訪客", cardNo: "VIS300", validFromUtc: Now, validToUtc: Now.AddHours(8), nowUtc: Now);

        Assert.True(_visitors.CheckIn(id, Now.AddMinutes(5)));
        Assert.True(_visitors.CheckOut(id, Now.AddMinutes(30)));

        var events = _events.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(31));
        var checkIn = Assert.Single(events, e => e.EventType == EventTaxonomy.AccessVisitorCheckIn);
        Assert.Equal(0, checkIn.ChannelId);
        Assert.Contains($"kind=visitor;id={id};name=甲訪客;cardNo=VIS300;state=checkin", checkIn.Detail);
        var checkOut = Assert.Single(events, e => e.EventType == EventTaxonomy.AccessVisitorCheckOut);
        Assert.Contains("state=checkout", checkOut.Detail);
    }

    [Fact]
    public void 訪客事件寫入可指定類型與狀態()
    {
        var (id, _) = _visitors.Issue("乙訪客", cardNo: "VIS301", validFromUtc: Now, validToUtc: Now.AddHours(8), nowUtc: Now);
        var card = _visitors.Get(id, Now)!;

        var eventId = _visitors.RecordVisitorEvent(EventTaxonomy.AccessVisitorExpiring, card, "expiring", Now);

        Assert.True(eventId > 0);
        var stored = Assert.Single(_events.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1)));
        Assert.Equal(EventTaxonomy.AccessVisitorExpiring, stored.EventType);
        Assert.Equal(eventId, stored.Id);
        Assert.Contains("state=expiring", stored.Detail);
    }


    [Fact]
    public void 保留天數清理只刪過期且超過天數的記錄()
    {
        var (oldExpired, _) = _visitors.Issue("久過期", validFromUtc: Now.AddDays(-41), validToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));
        var (recentExpired, _) = _visitors.Issue("剛過期", validFromUtc: Now.AddDays(-2), validToUtc: Now.AddDays(-1), nowUtc: Now.AddDays(-2));
        var (active, _) = _visitors.Issue("還有效", validFromUtc: Now.AddHours(-1), validToUtc: Now.AddHours(4), nowUtc: Now);
        var (oldCheckedOut, _) = _visitors.Issue("已簽離很久", validFromUtc: Now.AddDays(-41), validToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));
        _visitors.CheckIn(oldCheckedOut, Now.AddDays(-41));
        _visitors.CheckOut(oldCheckedOut, Now.AddDays(-40));
        _visitors.ExpireDue(Now);

        Assert.Equal(0, _visitors.PurgeExpired(Now, 0));
        var purged = _visitors.PurgeExpired(Now, 30);

        Assert.Equal(2, purged);
        var remaining = _visitors.List(Now).Select(static v => v.Id).ToHashSet();
        Assert.Contains(recentExpired, remaining);
        Assert.Contains(active, remaining);
        Assert.DoesNotContain(oldExpired, remaining);
        Assert.DoesNotContain(oldCheckedOut, remaining);
    }

    [Fact]
    public void 保留天數設定預設三十並夾回邊界()
    {
        Assert.Equal(30, AccessVisitorSchedulePolicy.ReadSettings(_settings).RetainDays);
        _settings.Set(AccessVisitorSchedulePolicy.RetainDaysSettingKey, "9999");
        Assert.Equal(3650, AccessVisitorSchedulePolicy.ReadSettings(_settings).RetainDays);
        _settings.Set(AccessVisitorSchedulePolicy.RetainDaysSettingKey, "0");
        Assert.Equal(1, AccessVisitorSchedulePolicy.ReadSettings(_settings).RetainDays);
        Assert.True(AccessVisitorSchedulePolicy.IsValidRetainDays(1));
        Assert.True(AccessVisitorSchedulePolicy.IsValidRetainDays(3650));
        Assert.False(AccessVisitorSchedulePolicy.IsValidRetainDays(0));
        Assert.False(AccessVisitorSchedulePolicy.IsValidRetainDays(3651));
    }
}
