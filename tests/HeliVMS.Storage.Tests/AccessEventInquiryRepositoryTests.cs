using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 合併查詢（<see cref="AccessEventInquiryRepository"/>，§266，對應 Pongee <c>frmInquiry</c>）。
///
/// <para>
/// 把刷卡事件與門／控制器／人員／部門兜起來，依部門、人員姓名、員工編號、卡號、日期範圍、
/// 控制器、放行狀態、方向過濾；守的是 JOIN 欄位、各條件、排序、上限與截斷、方向驗證，
/// 以及 CSV 輸出（欄位順序、逗號／引號跳脫）。
/// </para>
/// </summary>
public sealed class AccessEventInquiryRepositoryTests : IDisposable
{
    private static readonly DateTime Base = new(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessEmployeeRepository _employees;
    private readonly DoorEventRepository _events;
    private readonly AccessEventInquiryRepository _inquiry;

    public AccessEventInquiryRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-event-inquiry-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _employees = new AccessEmployeeRepository(_store);
        _events = new DoorEventRepository(_store);
        _inquiry = new AccessEventInquiryRepository(_store);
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
    public void 沒有事件時查詢回空()
    {
        var result = _inquiry.Search(new AccessInquiryQuery());

        Assert.Empty(result.Rows);
        Assert.False(result.Truncated);
        Assert.Equal(AccessEventInquiryRepository.DefaultLimit, result.Limit);
    }

    [Fact]
    public void 查詢會帶出事件與門控制器人員部門欄位()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 5, "機房門");
        var deptId = _employees.AddDepartment("資訊部");
        _employees.Add("00010001", "王小明", empId: "E001", departmentId: deptId);
        _events.Insert((int)deviceId, (int)doorId, "00010001", "In", true, "ok", Base, "RAW1");

        var result = _inquiry.Search(new AccessInquiryQuery());

        var row = Assert.Single(result.Rows);
        Assert.Equal("00010001", row.CardNo);
        Assert.Equal("In", row.Direction);
        Assert.True(row.Granted);
        Assert.Equal("ok", row.Reason);
        Assert.Equal(Base, row.OccurredAtUtc);
        Assert.Equal(doorId, row.DoorId);
        Assert.Equal("機房門", row.DoorName);
        Assert.Equal(deviceId, row.DeviceId);
        Assert.Equal("一樓控制器", row.DeviceName);
        Assert.Equal("E001", row.EmpId);
        Assert.Equal("王小明", row.EmployeeName);
        Assert.Equal("資訊部", row.DepartmentName);
    }

    [Fact]
    public void 對不到人員的事件仍回傳且人員欄位為空()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");
        _events.Insert((int)deviceId, (int)doorId, "99999999", "Out", false, "unknown-card", Base);

        var row = Assert.Single(_inquiry.Search(new AccessInquiryQuery()).Rows);

        Assert.Equal("99999999", row.CardNo);
        Assert.Null(row.EmpId);
        Assert.Null(row.EmployeeName);
        Assert.Null(row.DepartmentName);
        Assert.False(row.Granted);
    }

    [Fact]
    public void 依部門人員員工編號卡號日期控制器狀態方向過濾()
    {
        var deviceA = _devices.Add("一樓控制器", "192.168.1.50");
        var deviceB = _devices.Add("二樓控制器", "192.168.1.51");
        var doorA = _doors.Add(deviceA, 1, "前門");
        var doorB = _doors.Add(deviceB, 2, "後門");
        var deptA = _employees.AddDepartment("資訊部");
        var deptB = _employees.AddDepartment("業務部");
        _employees.Add("1001", "王小明", empId: "E001", departmentId: deptA);
        _employees.Add("2002", "陳大文", empId: "E002", departmentId: deptB);
        _events.Insert((int)deviceA, (int)doorA, "1001", "In", true, "ok", Base);
        _events.Insert((int)deviceA, (int)doorA, "2002", "Out", false, "expired", Base.AddMinutes(1));
        _events.Insert((int)deviceB, (int)doorB, "1001", "Out", true, "ok", Base.AddMinutes(2));

        Assert.Single(_inquiry.Search(new AccessInquiryQuery(DepartmentId: deptB)).Rows);
        Assert.Equal(2, _inquiry.Search(new AccessInquiryQuery(Employee: "小明")).Rows.Count);
        Assert.Single(_inquiry.Search(new AccessInquiryQuery(EmpId: "E002")).Rows);
        Assert.Equal(2, _inquiry.Search(new AccessInquiryQuery(CardNo: "1001")).Rows.Count);
        Assert.Single(_inquiry.Search(new AccessInquiryQuery(Granted: false)).Rows);
        Assert.Equal(2, _inquiry.Search(new AccessInquiryQuery(Direction: "out")).Rows.Count);
        Assert.Equal(2, _inquiry.Search(new AccessInquiryQuery(DeviceId: deviceA)).Rows.Count);
        Assert.Single(_inquiry.Search(new AccessInquiryQuery(DoorId: doorB)).Rows);
        Assert.Equal(2, _inquiry.Search(new AccessInquiryQuery(FromUtc: Base.AddMinutes(1))).Rows.Count);
        Assert.Equal(2, _inquiry.Search(new AccessInquiryQuery(ToUtc: Base.AddMinutes(2))).Rows.Count);
        Assert.Single(_inquiry.Search(new AccessInquiryQuery(FromUtc: Base.AddMinutes(1), ToUtc: Base.AddMinutes(2))).Rows);
    }

    [Fact]
    public void 結果依時間新到舊排序且超過上限時截斷()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");
        for (var i = 0; i < 5; i++)
        {
            _events.Insert((int)deviceId, (int)doorId, "1001", "In", true, "ok", Base.AddMinutes(i));
        }

        var result = _inquiry.Search(new AccessInquiryQuery(Limit: 2));

        Assert.Equal(2, result.Rows.Count);
        Assert.True(result.Truncated);
        Assert.Equal(Base.AddMinutes(4), result.Rows[0].OccurredAtUtc);
        Assert.Equal(Base.AddMinutes(3), result.Rows[1].OccurredAtUtc);
    }

    [Fact]
    public void 上限超過最大值會被夾到五百()
    {
        var result = _inquiry.Search(new AccessInquiryQuery(Limit: 9999));

        Assert.Equal(AccessEventInquiryRepository.MaxLimit, result.Limit);
    }

    [Fact]
    public void 不合法的方向會丟ArgumentException()
    {
        var ex = Assert.Throws<ArgumentException>(() => _inquiry.Search(new AccessInquiryQuery(Direction: "Sideways")));
        Assert.Contains("In 或 Out", ex.Message);
    }

    [Fact]
    public void 人員姓名與卡號的百分比底線字元會被當字面值跳脫()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");
        _employees.Add("1001", "王_小明");
        _employees.Add("1002", "王小明");
        _events.Insert((int)deviceId, (int)doorId, "1001", "In", true, "ok", Base);
        _events.Insert((int)deviceId, (int)doorId, "1002", "In", true, "ok", Base.AddMinutes(1));

        var result = _inquiry.Search(new AccessInquiryQuery(Employee: "_"));

        var row = Assert.Single(result.Rows);
        Assert.Equal("1001", row.CardNo);
    }

    [Fact]
    public void CSV輸出含標題列與欄位且會跳脫逗號與引號()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門,東側");
        _events.Insert((int)deviceId, (int)doorId, "1001", "In", true, "ok", Base);
        _events.Insert((int)deviceId, (int)doorId, "1002", "Out", false, "say \"no\"", Base.AddMinutes(1));

        var rows = _inquiry.Search(new AccessInquiryQuery()).Rows;
        var csv = AccessInquiryCsv.Render(rows);

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("時間(UTC),卡號,方向,結果,原因,門,控制器,員工編號,姓名,部門", lines[0]);
        // 依時間新到舊：lines[1] 是 1002（拒絕、原因含引號），lines[2] 是 1001（放行、門名含逗號）。
        Assert.Contains("\"say \"\"no\"\"\"", lines[1]);
        Assert.Contains("拒絕", lines[1]);
        Assert.Contains("\"前門,東側\"", lines[2]);
        Assert.Contains("放行", lines[2]);
    }
}
