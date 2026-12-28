using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁設定整組匯出／匯入（§267）：JSON 版本、白名單資料表／欄位、列數上限、乾跑不寫入、
/// 實際匯入整批取代與 FK 順序。
/// </summary>
public sealed class AccessConfigBackupRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessConfigBackupRepository _backup;

    public AccessConfigBackupRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-backup-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _backup = new AccessConfigBackupRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private void Seed()
    {
        var devices = new AccessDeviceRepository(_store);
        var doors = new AccessDoorRepository(_store);
        var time = new AccessTimeRepository(_store);
        var employees = new AccessEmployeeRepository(_store);
        var cards = new AccessCardRepository(_store);
        var deviceId = devices.Add("備份控制器", "192.168.1.50");
        var zoneId = time.AddTimezone("上班");
        time.SetSegments(zoneId, [new AccessTimeWindow(DaysMask: 31, StartMinute: 480, EndMinute: 1080)]);
        var groupId = time.AddGroup("上班群組");
        time.AddZoneToGroup(groupId, zoneId);
        time.AddHoliday(new DateOnly(2026, 12, 25));
        var doorId = doors.Add(deviceId, 1, "前門", timeGroupId: groupId);
        var dept = employees.AddDepartment("資訊部");
        employees.Add("1001", "王小明", empId: "E001", departmentId: dept);
        cards.Add("1001", "王小明", validToUtc: DateTime.UtcNow.AddYears(1)); // §317：相對時間，避免 2027-01-01 之後變成過期卡
        new AccessReaderParamsRepository(_store).Save(doorId, new AccessReaderParams { OpenSecCode = 12, KeypadLock = 1 });
        new AccessDoorPinsRepository(_store).Save(doorId, new AccessDoorPins { Pin1 = "1234" });
        new AccessSwitchCardRepository(_store).Add("08:00", "card_only", 31, enabled: true);
        new AccessAutoClassRepository(_store).Add("A1", "08:00", "17:00", 31, enabled: true);
        new AccessAlarmTimezoneRepository(_store).Add(1, "0001", "0002", 10);
        new AccessPersonDoorRepository(_store).Add("1001", "01", "02");
        new AccessBlockCardRepository(_store).Add("00000001", "00000099", enabled: true);
        var elevators = new AccessElevatorRepository(_store);
        elevators.AddElevator("1", "客梯", "1", "1");
        elevators.SetRelayName(1, "一樓");
        elevators.SetDoorElevator(doorId, "1");
        var interlock = new AccessInterlockRepository(_store);
        var interlockGroup = interlock.AddGroup("前室互鎖");
        interlock.AddDoor(interlockGroup, doorId);
        new AccessEmergencyRepository(_store).Trigger("all", null, "test", null, DateTime.UtcNow);
    }

    [Fact]
    public void 空資料庫匯出後乾跑匯入回報零列且不報錯()
    {
        var json = _backup.Export();

        var report = _backup.Import(json, dryRun: true);

        Assert.True(report.Ok);
        Assert.True(report.DryRun);
        Assert.Equal(1, report.Version);
        Assert.Equal(0, report.TotalRows);
        Assert.Equal(0, report.ImportedRows);
        Assert.Equal(AccessConfigBackupRepository.Tables.Length, report.Tables.Count);
        Assert.Contains("\"version\":1", json);
    }

    [Fact]
    public void 匯出再匯入可完整還原且乾跑不寫入()
    {
        Seed();
        var json = _backup.Export();

        // 匯入後再多加一筆，乾跑匯入不得改動它。
        var devices = new AccessDeviceRepository(_store);
        devices.Add("多出來的控制器", "192.168.1.99");
        var dry = _backup.Import(json, dryRun: true);
        Assert.True(dry.Ok);
        Assert.True(dry.TotalRows > 0);
        Assert.Equal(0, dry.ImportedRows);
        Assert.Equal(2, devices.List().Count);

        // 實際匯入：整批取代，多出來的那台被清掉。
        var real = _backup.Import(json, dryRun: false);
        Assert.True(real.Ok);
        Assert.False(real.DryRun);
        Assert.Equal(real.TotalRows, real.ImportedRows);
        var restored = devices.List();
        var device = Assert.Single(restored);
        Assert.Equal("備份控制器", device.Name);
        Assert.Single(new AccessDoorRepository(_store).List());
        Assert.Single(new AccessTimeRepository(_store).ListGroups());
        Assert.Single(new AccessTimeRepository(_store).ListHolidays());
        Assert.Single(new AccessEmployeeRepository(_store).ListDepartments());
        Assert.Single(new AccessEmployeeRepository(_store).List());
        Assert.Equal(12, new AccessReaderParamsRepository(_store).Get(1)!.OpenSecCode);
        Assert.Equal("1234", new AccessDoorPinsRepository(_store).Get(1)!.Pin1);
        Assert.Single(new AccessSwitchCardRepository(_store).List());
        Assert.Single(new AccessAutoClassRepository(_store).List());
        Assert.Single(new AccessAlarmTimezoneRepository(_store).List());
        Assert.Single(new AccessPersonDoorRepository(_store).List());
        Assert.Single(new AccessBlockCardRepository(_store).List());
        Assert.Single(new AccessElevatorRepository(_store).ListElevators());
        Assert.Single(new AccessInterlockRepository(_store).ListGroups());
        Assert.Single(new AccessEmergencyRepository(_store).ListActive());
    }

    [Fact]
    public void 空白與格式錯誤與版本錯誤的JSON都會回報錯誤且不寫入()
    {
        Assert.Contains("空白", Assert.Single(_backup.Import("  ", false).Errors));
        Assert.Contains("JSON 格式錯誤", Assert.Single(_backup.Import("{oops", false).Errors));
        Assert.Contains("版本", Assert.Single(_backup.Import("{\"version\":9,\"tables\":{}}", false).Errors));
        Assert.Contains("tables", Assert.Single(_backup.Import("{\"version\":1}", false).Errors));
        Assert.Contains("最外層", Assert.Single(_backup.Import("[]", false).Errors));
    }

    [Fact]
    public void 未知資料表未知欄位巢狀值與超量列數都會被擋下()
    {
        var unknownTable = _backup.Import("{\"version\":1,\"tables\":{\"access_evil\":[]}}", true);
        Assert.False(unknownTable.Ok);
        Assert.Contains("不支援的資料表", unknownTable.Errors[0]);

        var unknownColumn = _backup.Import("{\"version\":1,\"tables\":{\"access_block_cards\":[{\"nope\":1}]}}", true);
        Assert.False(unknownColumn.Ok);
        Assert.Contains("沒有欄位 nope", unknownColumn.Errors[0]);

        var nested = _backup.Import("{\"version\":1,\"tables\":{\"access_block_cards\":[{\"start_card\":{\"a\":1}}]}}", true);
        Assert.False(nested.Ok);
        Assert.Contains("巢狀", nested.Errors[0]);

        var rows = string.Join(",", Enumerable.Repeat("{}", AccessConfigBackupRepository.MaxRowsPerTable + 1));
        var tooMany = _backup.Import($"{{\"version\":1,\"tables\":{{\"access_block_cards\":[{rows}]}}}}", true);
        Assert.False(tooMany.Ok);
        Assert.Contains("上限", string.Join(" ", tooMany.Errors));
    }
}
