using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §138：門禁文字欄位的長度上限（名稱 200／卡號 64／控制器位址 255）。
/// 沒有上限時，一個請求就能把幾 MB 的字串塞進 SQLite 與稽核日誌。
/// </summary>
public sealed class AccessInputLimitsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public AccessInputLimitsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-limits-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
        }
    }

    private static string Chars(int n) => new('a', n);

    [Fact]
    public void 卡號與姓名超過上限會被拒絕()
    {
        var cards = new AccessCardRepository(_store);

        Assert.Throws<ArgumentException>(() => cards.Add(Chars(AccessLimits.MaxCardNoLength + 1)));
        Assert.Throws<ArgumentException>(() => cards.Add("00012345", Chars(AccessLimits.MaxNameLength + 1)));

        // 剛好在上限內要過。
        var id = cards.Add(Chars(AccessLimits.MaxCardNoLength), Chars(AccessLimits.MaxNameLength));
        Assert.True(id > 0);
    }

    [Fact]
    public void 控制器名稱與位址超過上限會被拒絕()
    {
        var devices = new AccessDeviceRepository(_store);

        Assert.Throws<ArgumentException>(() => devices.Add(Chars(AccessLimits.MaxNameLength + 1), "192.168.1.10"));
        Assert.Throws<ArgumentException>(() => devices.Add("控制器", Chars(AccessLimits.MaxHostLength + 1)));

        var id = devices.Add(Chars(AccessLimits.MaxNameLength), Chars(AccessLimits.MaxHostLength));
        Assert.True(id > 0);
    }

    [Fact]
    public void 門名稱超過上限會被拒絕()
    {
        var devices = new AccessDeviceRepository(_store);
        var doors = new AccessDoorRepository(_store);
        var deviceId = devices.Add("控制器", "192.168.1.10");

        Assert.Throws<ArgumentException>(() => doors.Add(deviceId, 1, Chars(AccessLimits.MaxNameLength + 1)));
        Assert.True(doors.Add(deviceId, 1, Chars(AccessLimits.MaxNameLength)) > 0);
    }

    [Fact]
    public void 時段群組與時區名稱超過上限會被拒絕()
    {
        var time = new AccessTimeRepository(_store);

        Assert.Throws<ArgumentException>(() => time.AddGroup(Chars(AccessLimits.MaxNameLength + 1)));
        Assert.Throws<ArgumentException>(() => time.AddTimezone(Chars(AccessLimits.MaxNameLength + 1)));

        Assert.True(time.AddGroup(Chars(AccessLimits.MaxNameLength)) > 0);
        Assert.True(time.AddTimezone(Chars(AccessLimits.MaxNameLength)) > 0);
    }
}
