using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 訪客／臨時卡（§281）：簽發（可一鍵建臨時卡）、簽到／簽離／撤銷、到期自動失效、
/// 欄位驗證與更新、CSV 輸出。
/// </summary>
public sealed class AccessVisitorCardTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessVisitorCardRepository _visitors;
    private readonly AccessCardRepository _cards;

    public AccessVisitorCardTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-visitor-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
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
    public void 簽發不建卡只寫訪客記錄()
    {
        var (id, cardNo) = _visitors.Issue(
            "王訪客", "甲公司", "李接待", "A123456", "陳陪同", "備註",
            "VIS001", Now, Now.AddHours(8), createCard: false, nowUtc: Now);

        Assert.True(id > 0);
        Assert.Equal("VIS001", cardNo);
        Assert.Empty(_cards.List());
        var row = _visitors.Get(id, Now)!;
        Assert.Equal("王訪客", row.VisitorName);
        Assert.Equal("甲公司", row.Company);
        Assert.Equal("李接待", row.HostName);
        Assert.Equal(AccessVisitorCardRules.StatusIssued, row.Status);
        Assert.True(AccessVisitorCardRules.IsActive(row, Now.AddHours(1)));
    }

    [Fact]
    public void 簽發同時建臨時卡會套有效期且卡號可自動產生()
    {
        var (_, firstCard) = _visitors.Issue("甲訪客", cardNo: null, validFromUtc: Now, validToUtc: Now.AddHours(4), createCard: true, nowUtc: Now);
        var (_, secondCard) = _visitors.Issue("乙訪客", cardNo: null, validFromUtc: Now, validToUtc: Now.AddHours(4), createCard: true, nowUtc: Now);

        Assert.StartsWith("V", firstCard);
        Assert.NotEqual(firstCard, secondCard);
        var card = _cards.FindByCardNo(firstCard)!;
        Assert.True(card.Enabled);
        Assert.Equal(Now, card.ValidFromUtc);
        Assert.Equal(Now.AddHours(4), card.ValidToUtc);
        Assert.Equal("甲訪客", card.Name);

        // 指定卡號且已存在 → 更新既有卡的有效期。
        _visitors.Issue("丙訪客", cardNo: firstCard, validFromUtc: Now, validToUtc: Now.AddHours(10), createCard: true, nowUtc: Now);
        Assert.Equal(Now.AddHours(10), _cards.FindByCardNo(firstCard)!.ValidToUtc);
        Assert.Equal(2, _cards.List().Count);
    }

    [Fact]
    public void 簽到簽離與撤銷狀態機()
    {
        var (id, cardNo) = _visitors.Issue("甲訪客", cardNo: "VIS100", validFromUtc: Now, validToUtc: Now.AddHours(8), createCard: true, nowUtc: Now);

        Assert.True(_visitors.CheckIn(id, Now.AddMinutes(5)));
        Assert.False(_visitors.CheckIn(id, Now.AddMinutes(6)));
        Assert.Equal(AccessVisitorCardRules.StatusCheckedIn, _visitors.Get(id, Now)!.Status);

        Assert.True(_visitors.CheckOut(id, Now.AddMinutes(30)));
        Assert.False(_visitors.CheckOut(id, Now.AddMinutes(31)));
        Assert.Equal(AccessVisitorCardRules.StatusCheckedOut, _visitors.Get(id, Now)!.Status);

        Assert.True(_visitors.Revoke(id, Now.AddMinutes(40)));
        Assert.False(_visitors.Revoke(id, Now.AddMinutes(41)));
        Assert.False(_cards.FindByCardNo(cardNo)!.Enabled);
    }

    [Fact]
    public void 到期自動失效且失效後不能簽到()
    {
        var (id, _) = _visitors.Issue("甲訪客", validFromUtc: Now.AddHours(-10), validToUtc: Now.AddHours(-2), createCard: false, nowUtc: Now.AddHours(-10));

        var rows = _visitors.List(Now);

        var row = Assert.Single(rows, v => v.Id == id);
        Assert.Equal(AccessVisitorCardRules.StatusExpired, row.Status);
        Assert.False(_visitors.CheckIn(id, Now));
        Assert.False(AccessVisitorCardRules.IsActive(row, Now));
        Assert.Equal(AccessVisitorCardRules.StatusExpired, AccessVisitorCardRules.EffectiveStatus(row, Now));

        // 還沒到有效迄的 issued 卡仍可簽到。
        var (liveId, _) = _visitors.Issue("乙訪客", validFromUtc: Now, validToUtc: Now.AddHours(2), createCard: false, nowUtc: Now);
        Assert.True(_visitors.CheckIn(liveId, Now));
    }

    [Fact]
    public void 欄位驗證與更新()
    {
        Assert.Throws<ArgumentException>(() => _visitors.Issue("", validFromUtc: Now, validToUtc: Now.AddHours(1)));
        Assert.Throws<ArgumentException>(() => _visitors.Issue("甲", validFromUtc: Now, validToUtc: Now));
        Assert.Throws<ArgumentException>(() => _visitors.Issue("甲", validFromUtc: Now, validToUtc: Now.AddDays(91)));
        Assert.Throws<ArgumentException>(() => AccessVisitorCardRules.Validate("甲", null, null, null, null, new string('x', 501), null, Now, Now.AddHours(1)));

        var (id, _) = _visitors.Issue("甲訪客", validFromUtc: Now, validToUtc: Now.AddHours(2), createCard: false, nowUtc: Now);
        Assert.True(_visitors.Update(id, "甲訪客改", "乙公司", "王接待", "B999", "李陪同", "改期", "", Now, Now.AddHours(5), Now));
        var updated = _visitors.Get(id, Now)!;
        Assert.Equal("甲訪客改", updated.VisitorName);
        Assert.Equal("乙公司", updated.Company);
        Assert.Equal(Now.AddHours(5), updated.ValidToUtc);
        Assert.False(_visitors.Update(999999, "x", null, null, null, null, null, null, Now, Now.AddHours(1)));
    }

    [Fact]
    public void CSV輸出含標題與狀態且跳脫逗號()
    {
        var rows = new List<AccessVisitorCard>
        {
            new(1, "王訪客", "甲,公司", "李接待", "A123", "陳陪同", "備註\"引號", "VIS001", Now, Now.AddHours(8),
                AccessVisitorCardRules.StatusIssued, null, null, Now, null),
        };

        var csv = AccessVisitorCardCsv.Render(rows, Now.AddHours(1));

        var lines = csv.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("訪客姓名,公司,被訪人,證件號,陪同人,卡號,有效起(UTC),有效迄(UTC),狀態,簽到(UTC),簽離(UTC),備註", lines[0]);
        Assert.Contains("\"甲,公司\"", lines[1]);
        Assert.Contains("\"備註\"\"引號\"", lines[1]);
        Assert.Contains(",issued,", lines[1]);
        Assert.Contains("2026-12-28T09:00:00.000Z", lines[1]);
    }


    [Fact]
    public void 簽發帶可通行門會綁門權限且換發整批取代()
    {
        var deviceId = new AccessDeviceRepository(_store).Add("控制器", "192.168.1.50");
        var doorA = new AccessDoorRepository(_store).Add(deviceId, 1, "前門");
        var doorB = new AccessDoorRepository(_store).Add(deviceId, 2, "後門");
        var permissions = new AccessPermissionRepository(_store);

        var (_, cardNo) = _visitors.Issue("甲訪客", validFromUtc: Now, validToUtc: Now.AddHours(8), createCard: true, doorIds: [doorA, doorB], nowUtc: Now);
        var card = _cards.FindByCardNo(cardNo)!;
        Assert.Equal(new HashSet<long> { doorA, doorB }, permissions.AllowedDoorIds(card.Id).ToHashSet());

        _visitors.Issue("甲訪客", cardNo: cardNo, validFromUtc: Now, validToUtc: Now.AddHours(8), createCard: true, doorIds: [doorB], nowUtc: Now);
        Assert.Equal([doorB], permissions.AllowedDoorIds(card.Id).OrderBy(static id => id).ToList());

        _visitors.Issue("甲訪客", cardNo: cardNo, validFromUtc: Now, validToUtc: Now.AddHours(8), createCard: true, doorIds: [], nowUtc: Now);
        Assert.Empty(permissions.AllowedDoorIds(card.Id));
    }

    [Fact]
    public void 沒建卡但卡號已存在時仍綁門權限()
    {
        var deviceId = new AccessDeviceRepository(_store).Add("控制器", "192.168.1.50");
        var doorId = new AccessDoorRepository(_store).Add(deviceId, 1, "前門");
        _cards.Add("VIS900", "既有卡");
        var card = _cards.FindByCardNo("VIS900")!;

        _visitors.Issue("乙訪客", cardNo: "VIS900", validFromUtc: Now, validToUtc: Now.AddHours(4), createCard: false, doorIds: [doorId], nowUtc: Now);

        Assert.Equal([doorId], new AccessPermissionRepository(_store).AllowedDoorIds(card.Id).OrderBy(static id => id).ToList());
    }

    [Fact]
    public void 不存在的門會丟例外且不留下卡片或訪客記錄()
    {
        Assert.Throws<ArgumentException>(() => _visitors.Issue(
            "丙訪客",
            validFromUtc: Now,
            validToUtc: Now.AddHours(4),
            createCard: true,
            doorIds: [999999],
            nowUtc: Now));

        Assert.Empty(_cards.List());
        Assert.Empty(_visitors.List(Now));
    }
}
