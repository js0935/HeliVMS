using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 訪客預約（§286）：新增與驗證、轉簽發（建卡＋門權限＋套預定起迄）、狀態機、刪除與備份。
/// </summary>
public sealed class AccessVisitorReservationTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessVisitorReservationRepository _reservations;
    private readonly AccessVisitorCardRepository _visitors;
    private readonly AccessCardRepository _cards;

    public AccessVisitorReservationTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-visitor-res-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _reservations = new AccessVisitorReservationRepository(_store);
        _visitors = new AccessVisitorCardRepository(_store);
        _cards = new AccessCardRepository(_store);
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
    public void 新增預約與欄位驗證()
    {
        var id = _reservations.Add("甲訪客", "甲公司", "李接待", "A123", "備註", Now, Now.AddHours(4), Now);

        var row = _reservations.Get(id)!;
        Assert.Equal("甲訪客", row.VisitorName);
        Assert.Equal("甲公司", row.Company);
        Assert.Equal("李接待", row.HostName);
        Assert.Equal(Now, row.ScheduledFromUtc);
        Assert.Equal(Now.AddHours(4), row.ScheduledToUtc);
        Assert.Equal(AccessVisitorReservationRules.StatusReserved, row.Status);
        Assert.Null(row.ConvertedVisitorId);

        Assert.Throws<ArgumentException>(() => _reservations.Add("", scheduledFromUtc: Now, scheduledToUtc: Now.AddHours(1)));
        Assert.Throws<ArgumentException>(() => _reservations.Add("甲", scheduledFromUtc: Now, scheduledToUtc: Now));
        Assert.Throws<ArgumentException>(() => _reservations.Add("甲", scheduledFromUtc: Now, scheduledToUtc: Now.AddDays(91)));
    }

    [Fact]
    public void 轉簽發會建立訪客記錄與臨時卡並套預定起迄與門權限()
    {
        var deviceId = new AccessDeviceRepository(_store).Add("控制器", "192.168.1.50");
        var doorId = new AccessDoorRepository(_store).Add(deviceId, 1, "前門");
        var id = _reservations.Add("乙訪客", "乙公司", "王接待", "B456", "轉簽發測試", Now, Now.AddHours(4), Now);

        var converted = _reservations.Convert(id, cardNo: null, createCard: true, doorIds: [doorId], nowUtc: Now);

        Assert.NotNull(converted);
        var (visitorId, cardNo) = converted!.Value;
        Assert.True(visitorId > 0);
        Assert.StartsWith("V", cardNo);

        var visitor = _visitors.Get(visitorId, Now)!;
        Assert.Equal("乙訪客", visitor.VisitorName);
        Assert.Equal(Now, visitor.ValidFromUtc);
        Assert.Equal(Now.AddHours(4), visitor.ValidToUtc);
        Assert.Equal(AccessVisitorCardRules.StatusIssued, visitor.Status);

        var card = _cards.FindByCardNo(cardNo)!;
        Assert.Equal(Now, card.ValidFromUtc);
        Assert.Equal(Now.AddHours(4), card.ValidToUtc);
        Assert.Equal([doorId], new AccessPermissionRepository(_store).AllowedDoorIds(card.Id).OrderBy(static d => d).ToList());

        var row = _reservations.Get(id)!;
        Assert.Equal(AccessVisitorReservationRules.StatusConverted, row.Status);
        Assert.Equal(visitorId, row.ConvertedVisitorId);
    }

    [Fact]
    public void 已轉簽發或已取消的預約不能再轉簽發也不能再取消()
    {
        var id = _reservations.Add("丙訪客", scheduledFromUtc: Now, scheduledToUtc: Now.AddHours(2), nowUtc: Now);
        Assert.NotNull(_reservations.Convert(id, cardNo: "VIS700", createCard: true, nowUtc: Now));

        Assert.Throws<InvalidOperationException>(() => _reservations.Convert(id, nowUtc: Now));
        Assert.False(_reservations.Cancel(id, Now));

        var second = _reservations.Add("丁訪客", scheduledFromUtc: Now, scheduledToUtc: Now.AddHours(2), nowUtc: Now);
        Assert.True(_reservations.Cancel(second, Now));
        Assert.False(_reservations.Cancel(second, Now));
        Assert.Throws<InvalidOperationException>(() => _reservations.Convert(second, nowUtc: Now));

        Assert.Null(_reservations.Convert(999999, nowUtc: Now));
    }

    [Fact]
    public void 刪除預約與備份匯出匯入()
    {
        var id = _reservations.Add("戊訪客", "戊公司", "趙接待", "", "備份", Now, Now.AddHours(3), Now);
        var json = new AccessConfigBackupRepository(_store).Export();
        Assert.Contains("access_visitor_reservations", json);
        Assert.Contains("\"visitor_name\":\"戊訪客\"", json);

        Assert.True(_reservations.Delete(id));
        Assert.False(_reservations.Delete(id));
        Assert.Empty(_reservations.List());

        var report = new AccessConfigBackupRepository(_store).Import(json, dryRun: false);
        Assert.True(report.Ok);
        Assert.Equal("戊訪客", Assert.Single(_reservations.List()).VisitorName);
    }


    [Fact]
    public void 逾時預約會列出並自動取消()
    {
        var overdue = _reservations.Add("逾時訪客", scheduledFromUtc: Now.AddHours(-4), scheduledToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-4));
        var future = _reservations.Add("未來訪客", scheduledFromUtc: Now.AddHours(1), scheduledToUtc: Now.AddHours(3), nowUtc: Now);
        var converted = _reservations.Add("已轉訪客", scheduledFromUtc: Now.AddHours(-4), scheduledToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-4));
        _reservations.Convert(converted, cardNo: "VIS950", createCard: true, nowUtc: Now.AddHours(-4));

        var list = _reservations.ListOverdueReservations(Now);
        Assert.Equal([overdue], list.Select(static r => r.Id).ToList());

        Assert.Equal(1, _reservations.CancelOverdue(Now));
        Assert.Equal(0, _reservations.CancelOverdue(Now));
        Assert.Equal(AccessVisitorReservationRules.StatusCancelled, _reservations.Get(overdue)!.Status);
        Assert.Equal(AccessVisitorReservationRules.StatusReserved, _reservations.Get(future)!.Status);
        Assert.Equal(AccessVisitorReservationRules.StatusConverted, _reservations.Get(converted)!.Status);
    }

    [Fact]
    public void 清理舊預約只刪已轉簽發或已取消且超過天數的()
    {
        var oldConverted = _reservations.Add("久轉", scheduledFromUtc: Now.AddDays(-41), scheduledToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));
        _reservations.Convert(oldConverted, cardNo: "VIS951", createCard: true, nowUtc: Now.AddDays(-41));
        var oldCancelled = _reservations.Add("久取消", scheduledFromUtc: Now.AddDays(-41), scheduledToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));
        _reservations.Cancel(oldCancelled, Now.AddDays(-41));
        var recentCancelled = _reservations.Add("剛取消", scheduledFromUtc: Now.AddDays(-2), scheduledToUtc: Now.AddDays(-1), nowUtc: Now.AddDays(-2));
        _reservations.Cancel(recentCancelled, Now.AddDays(-2));
        var oldReserved = _reservations.Add("久未到", scheduledFromUtc: Now.AddDays(-41), scheduledToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));

        Assert.Equal(0, _reservations.PurgeOld(Now, 0));
        var purged = _reservations.PurgeOld(Now, 30);

        Assert.Equal(2, purged);
        var remaining = _reservations.List().Select(static r => r.Id).ToHashSet();
        Assert.Contains(recentCancelled, remaining);
        Assert.Contains(oldReserved, remaining);
        Assert.DoesNotContain(oldConverted, remaining);
        Assert.DoesNotContain(oldCancelled, remaining);
    }
}
