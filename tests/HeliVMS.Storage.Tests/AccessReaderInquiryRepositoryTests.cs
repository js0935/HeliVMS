using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 查詢卡機可通行卡（<see cref="AccessReaderInquiryRepository"/>，§246）。
///
/// <para>
/// 對應 Pongee <c>frmInquireReader</c>：把 <c>Person</c>（人員↔門對應）、<c>Employee</c>（人員資料）、
/// 門、控制器與門綁定的時間區群組兜起來，依控制器／時間區群組／卡號前綴反查。
/// 唯讀查詢，守的是過濾、排序、截斷上限與找不到人員時的空值。
/// </para>
/// </summary>
public sealed class AccessReaderInquiryRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessTimeRepository _time;
    private readonly AccessEmployeeRepository _employees;
    private readonly AccessPersonDoorRepository _personDoors;
    private readonly AccessReaderInquiryRepository _inquiry;

    public AccessReaderInquiryRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-inquiry-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _time = new AccessTimeRepository(_store);
        _employees = new AccessEmployeeRepository(_store);
        _personDoors = new AccessPersonDoorRepository(_store);
        _inquiry = new AccessReaderInquiryRepository(_store);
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
    public void 沒有對應時查詢回空()
    {
        var result = _inquiry.Search();

        Assert.Empty(result.Rows);
        Assert.False(result.Truncated);
        Assert.Equal(AccessReaderInquiryRepository.DefaultLimit, result.Limit);
    }

    [Fact]
    public void 查詢會帶出卡號人員模式門與控制器()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 5, "機房門");
        _employees.Add("00010001", "王小明", empId: "E001");
        _personDoors.Add("00010001", "5", "2");

        var result = _inquiry.Search();

        var row = Assert.Single(result.Rows);
        Assert.Equal("00010001", row.CardNo);
        Assert.Equal("王小明", row.EmployeeName);
        Assert.Equal("E001", row.EmpId);
        Assert.Equal("02", row.Mode);
        Assert.Equal(doorId, row.DoorId);
        Assert.Equal("機房門", row.DoorName);
        Assert.Equal(5, row.DoorAddress);
        Assert.Equal(deviceId, row.DeviceId);
        Assert.Equal("一樓控制器", row.DeviceName);
        Assert.Null(row.DepartmentName);
    }

    [Fact]
    public void 對應的卡號沒有建人員資料時姓名等為null()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        _doors.Add(deviceId, 5, "機房門");
        _personDoors.Add("99990000", "5", "1");

        var row = Assert.Single(_inquiry.Search().Rows);

        Assert.Equal("99990000", row.CardNo);
        Assert.Null(row.EmployeeName);
        Assert.Null(row.EmpId);
        Assert.Null(row.DepartmentName);
        Assert.Equal("01", row.Mode);
    }

    [Fact]
    public void 部門名稱也會帶出來()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        _doors.Add(deviceId, 5, "機房門");
        var depId = _employees.AddDepartment("管理部");
        _employees.Add("00020001", "李小華", departmentId: depId);
        _personDoors.Add("00020001", "5", "1");

        var row = Assert.Single(_inquiry.Search().Rows);

        Assert.Equal("管理部", row.DepartmentName);
    }

    [Fact]
    public void 依控制器過濾()
    {
        var devA = _devices.Add("控制器A", "192.168.1.50");
        var devB = _devices.Add("控制器B", "192.168.1.51");
        _doors.Add(devA, 1, "A門");
        _doors.Add(devB, 1, "B門");
        _personDoors.Add("00030001", "1", "1");

        var all = _inquiry.Search();
        Assert.Equal(2, all.Rows.Count);

        var onlyB = _inquiry.Search(deviceId: devB);
        var row = Assert.Single(onlyB.Rows);
        Assert.Equal(devB, row.DeviceId);
        Assert.Equal("B門", row.DoorName);
    }

    [Fact]
    public void 依時間區群組過濾()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var groupA = _time.AddGroup("上班時段");
        var groupB = _time.AddGroup("下班時段");
        _doors.Add(deviceId, 1, "上班門", timeGroupId: groupA);
        _doors.Add(deviceId, 2, "下班門", timeGroupId: groupB);
        _personDoors.Add("00040001", "1", "1");
        _personDoors.Add("00040001", "2", "1");

        var onlyA = _inquiry.Search(timeGroupId: groupA);
        var row = Assert.Single(onlyA.Rows);
        Assert.Equal("上班門", row.DoorName);

        var none = _inquiry.Search(timeGroupId: 999);
        Assert.Empty(none.Rows);
    }

    [Fact]
    public void 依卡號前綴過濾()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        _doors.Add(deviceId, 1, "機房門");
        _personDoors.Add("00050001", "1", "1");
        _personDoors.Add("00060001", "1", "1");

        var rows = _inquiry.Search(cardNo: "0005").Rows;

        var row = Assert.Single(rows);
        Assert.Equal("00050001", row.CardNo);

        // 空字串＝不過濾。
        Assert.Equal(2, _inquiry.Search(cardNo: "  ").Rows.Count);
    }

    [Fact]
    public void 清單依卡號控制器與門地址排序()
    {
        var devA = _devices.Add("控制器A", "192.168.1.50");
        var devB = _devices.Add("控制器B", "192.168.1.51");
        _doors.Add(devA, 1, "A1");
        _doors.Add(devA, 2, "A2");
        _doors.Add(devB, 1, "B1");
        _personDoors.Add("00080001", "2", "1");
        _personDoors.Add("00080001", "1", "1");
        _personDoors.Add("00070001", "1", "1");

        var rows = _inquiry.Search().Rows;

        // door_no "1" 同時對到 devA 與 devB 的 address 1 門：同卡會多出控制器那列（依控制器 id 排）。
        Assert.Equal(5, rows.Count);
        Assert.Equal("00070001", rows[0].CardNo);
        Assert.Equal("A1", rows[0].DoorName);
        Assert.Equal("00070001", rows[1].CardNo);
        Assert.Equal("B1", rows[1].DoorName);
        Assert.Equal("00080001", rows[2].CardNo);
        Assert.Equal("A1", rows[2].DoorName);
        Assert.Equal("00080001", rows[3].CardNo);
        Assert.Equal("A2", rows[3].DoorName);
        Assert.Equal("00080001", rows[4].CardNo);
        Assert.Equal("B1", rows[4].DoorName);
    }

    [Fact]
    public void 超過上限會截斷並標示()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        _doors.Add(deviceId, 1, "機房門");
        for (var i = 1; i <= 5; i++)
        {
            _personDoors.Add($"0009{i:0000}", "1", "1");
        }

        var result = _inquiry.Search(limit: 2);

        Assert.Equal(2, result.Rows.Count);
        Assert.True(result.Truncated);
        Assert.Equal(2, result.Limit);

        var all = _inquiry.Search(limit: 10);
        Assert.Equal(5, all.Rows.Count);
        Assert.False(all.Truncated);
    }

    [Fact]
    public void 上限會被夾在最大值內且零用預設值()
    {
        var result = _inquiry.Search(limit: 99999);
        Assert.Equal(AccessReaderInquiryRepository.MaxLimit, result.Limit);

        var defaulted = _inquiry.Search(limit: 0);
        Assert.Equal(AccessReaderInquiryRepository.DefaultLimit, defaulted.Limit);

        var negative = _inquiry.Search(limit: -5);
        Assert.Equal(AccessReaderInquiryRepository.DefaultLimit, negative.Limit);
    }

    [Fact]
    public void 控制器與時間區群組存在檢查()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var groupId = _time.AddGroup("上班時段");

        Assert.True(_inquiry.DeviceExists(deviceId));
        Assert.False(_inquiry.DeviceExists(999));
        Assert.True(_inquiry.TimeGroupExists(groupId));
        Assert.False(_inquiry.TimeGroupExists(999));
    }
}
