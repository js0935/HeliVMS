using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 讀卡機參數倉儲（<see cref="AccessReaderParamsRepository"/>，§238）。
///
/// <para>
/// 這一層只存與讀（下發等實機封包到位才接），所以守門的重點是：沒存過回預設值、
/// 門不存在回 null、存進去的每個欄位讀得回來、以及 Pongee 的範圍（開門秒數碼 0–99、
/// 重複卡號 0–99、防碰撞 ≤80、機型清單）在寫入前就擋下來——否則等於把錯誤值留給未來的下發。
/// </para>
/// </summary>
public sealed class AccessReaderParamsRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDoorRepository _doors;
    private readonly AccessReaderParamsRepository _params;
    private readonly long _doorId;

    public AccessReaderParamsRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-readerparams-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        var deviceId = new AccessDeviceRepository(_store).Add("控制器 1", "127.0.0.1");
        _doors = new AccessDoorRepository(_store);
        _doorId = _doors.Add(deviceId, 1, "大門");
        _params = new AccessReaderParamsRepository(_store);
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
    public void 沒存過時回預設值而不寫入資料列()
    {
        var p = _params.Get(_doorId);

        Assert.NotNull(p);
        Assert.Equal(10, p!.OpenSecCode);
        Assert.Equal(5, p.RepeatCardTime);
        Assert.Equal("card_only", p.OpCard);
        Assert.Equal("online", p.ConnectMode);
        Assert.Equal(10, p.CardDigits);
        Assert.Null(p.UpdatedUtc);

        var count = _store.Query("SELECT COUNT(*) FROM access_door_params;", static r => r.Read() ? r.GetInt32(0) : -1);
        Assert.Equal(0, count);
    }

    [Fact]
    public void 門不存在時回空值()
    {
        Assert.Null(_params.Get(999_999));
        Assert.False(_params.Save(999_999, new AccessReaderParams()));
    }

    [Fact]
    public void 每個欄位存進去都讀得回來()
    {
        var saved = new AccessReaderParams
        {
            OpenSecCode = 20,
            Watch = 1,
            WatchSeconds = 30,
            Safety = 1,
            TrialError = 3,
            RepeatCardTime = 8,
            Polling = 1,
            Support24G = 1,
            AntiCollision = 80,
            OpCard = "card_password",
            PersonMode = 1,
            DuressPerson = 1,
            DuressDoor = 1,
            NoAutoClear8700 = 1,
            ErrorSave = 1,
            CardSwitchTimezone = "TG1",
            AutoTimeSignal = 1,
            SavePushButton = 1,
            ShowName = 1,
            MultiController = 1,
            ConnectMode = "offline",
            UploadTimeoutMs = 1500,
            RevTimeoutMs = 800,
            CardDigits = 8,
            ReaderType = "6750",
            Channel = 2,
            IpPhone = "192.168.1.50",
            IpAddress = "192.168.1.60",
            CardFormat = "Wiegand26",
            KeypadLock = 1,
            CustomMessage = 1,
            AntiPassbackClear = 1,
            AutoClearHours = 12,
            LcdShowEmpId = 1,
            AdvancedTimeSignal = 1,
        };

        Assert.True(_params.Save(_doorId, saved));
        var loaded = _params.Get(_doorId)!;

        Assert.Equal(20, loaded.OpenSecCode);
        Assert.Equal(1, loaded.Watch);
        Assert.Equal(30, loaded.WatchSeconds);
        Assert.Equal(1, loaded.Safety);
        Assert.Equal(3, loaded.TrialError);
        Assert.Equal(8, loaded.RepeatCardTime);
        Assert.Equal(1, loaded.Polling);
        Assert.Equal(1, loaded.Support24G);
        Assert.Equal(80, loaded.AntiCollision);
        Assert.Equal("card_password", loaded.OpCard);
        Assert.Equal(1, loaded.PersonMode);
        Assert.Equal(1, loaded.DuressPerson);
        Assert.Equal(1, loaded.DuressDoor);
        Assert.Equal(1, loaded.NoAutoClear8700);
        Assert.Equal(1, loaded.ErrorSave);
        Assert.Equal("TG1", loaded.CardSwitchTimezone);
        Assert.Equal(1, loaded.AutoTimeSignal);
        Assert.Equal(1, loaded.SavePushButton);
        Assert.Equal(1, loaded.ShowName);
        Assert.Equal(1, loaded.MultiController);
        Assert.Equal("offline", loaded.ConnectMode);
        Assert.Equal(1500, loaded.UploadTimeoutMs);
        Assert.Equal(800, loaded.RevTimeoutMs);
        Assert.Equal(8, loaded.CardDigits);
        Assert.Equal("6750", loaded.ReaderType);
        Assert.Equal(2, loaded.Channel);
        Assert.Equal("192.168.1.50", loaded.IpPhone);
        Assert.Equal("192.168.1.60", loaded.IpAddress);
        Assert.Equal("Wiegand26", loaded.CardFormat);
        Assert.Equal(1, loaded.KeypadLock);
        Assert.Equal(1, loaded.CustomMessage);
        Assert.Equal(1, loaded.AntiPassbackClear);
        Assert.Equal(12, loaded.AutoClearHours);
        Assert.Equal(1, loaded.LcdShowEmpId);
        Assert.Equal(1, loaded.AdvancedTimeSignal);
        Assert.NotNull(loaded.UpdatedUtc);
    }

    [Fact]
    public void 再存一次是整列取代而不是多一列()
    {
        _params.Save(_doorId, new AccessReaderParams { OpenSecCode = 20, TrialError = 5 });
        _params.Save(_doorId, new AccessReaderParams { OpenSecCode = 4 });

        var loaded = _params.Get(_doorId)!;
        Assert.Equal(4, loaded.OpenSecCode);
        Assert.Equal(0, loaded.TrialError);
        var count = _store.Query("SELECT COUNT(*) FROM access_door_params;", static r => r.Read() ? r.GetInt32(0) : -1);
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100)]
    public void 開門秒數碼超出零到九十九會被擋下(int code)
    {
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { OpenSecCode = code }));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100)]
    public void 重複卡號秒數超出零到九十九會被擋下(int seconds)
    {
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { RepeatCardTime = seconds }));
    }

    [Fact]
    public void 防碰撞卡片數超過八十會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { AntiCollision = 81 }));
    }

    [Fact]
    public void 開門方式與連線模式與機型只收已知值()
    {
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { OpCard = "magic" }));
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { ConnectMode = "sometimes" }));
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { ReaderType = "9999" }));
        Assert.Throws<ArgumentException>(() => _params.Save(_doorId, new AccessReaderParams { CardDigits = 0 }));
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(1, 0.5)]
    [InlineData(10, 5.0)]
    [InlineData(98, 49.0)]
    [InlineData(99, null)]
    public void 開門秒數碼換算成秒且九十九代表持續(int code, double? expected)
    {
        Assert.Equal(expected, AccessReaderParams.OpenSecondsFromCode(code));
    }
}
