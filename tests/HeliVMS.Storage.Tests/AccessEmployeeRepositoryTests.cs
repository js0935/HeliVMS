using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 人員基本資料與部門倉儲（<see cref="AccessEmployeeRepository"/>，§242）。
///
/// <para>
/// 對應 Pongee <c>Employee</c>／<c>Department</c>（<c>frmEmployeeEdit</c>）：卡號唯一、姓名必填、
/// 日期 yyyy-MM-dd 且順序要對（發卡 ≤ 啟用 ≤ 失效）、部門與時間區群組要存在、刪部門／刪群組時
/// 人員的自動變未指定。只存與顯示、不下發。
/// </para>
/// </summary>
public sealed class AccessEmployeeRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessEmployeeRepository _employees;
    private readonly AccessTimeRepository _time;

    public AccessEmployeeRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-employee-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _employees = new AccessEmployeeRepository(_store);
        _time = new AccessTimeRepository(_store);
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
    public void 一開始沒有部門也沒有人員()
    {
        Assert.Empty(_employees.ListDepartments());
        Assert.Empty(_employees.List());
        Assert.Null(_employees.Get(1));
    }

    [Fact]
    public void 部門新增後讀得回且依名稱排序()
    {
        var b = _employees.AddDepartment("業務部");
        var a = _employees.AddDepartment("管理部");

        var list = _employees.ListDepartments();
        Assert.Equal(2, list.Count);
        Assert.Contains(list, d => d.Id == a && d.Name == "管理部");
        Assert.Contains(list, d => d.Id == b && d.Name == "業務部");
        Assert.Equal(list.OrderBy(d => d.Name, StringComparer.Ordinal).Select(d => d.Id), list.Select(d => d.Id));
    }

    [Fact]
    public void 部門名稱空白過長或重複都會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _employees.AddDepartment(""));
        Assert.Throws<ArgumentException>(() => _employees.AddDepartment("   "));
        Assert.Throws<ArgumentException>(() => _employees.AddDepartment(new string('部', 101)));

        _employees.AddDepartment("管理部");
        var ex = Assert.Throws<ArgumentException>(() => _employees.AddDepartment("管理部"));
        Assert.Contains("管理部", ex.Message);
        Assert.Single(_employees.ListDepartments());
    }

    [Fact]
    public void 刪除部門後人員的部門自動變未指定()
    {
        var depId = _employees.AddDepartment("管理部");
        var empId = _employees.Add("C001", "王小明", departmentId: depId);

        Assert.True(_employees.DeleteDepartment(depId));

        var emp = _employees.Get(empId)!;
        Assert.Null(emp.DepartmentId);
        Assert.Null(emp.DepartmentName);
        Assert.False(_employees.DeleteDepartment(depId));
    }

    [Fact]
    public void 新增人員後讀得回全部欄位含部門與時間區群組名稱()
    {
        var depId = _employees.AddDepartment("管理部");
        var groupId = _time.AddGroup("上班時段");

        var id = _employees.Add(
            "C001",
            "王小明",
            "1234",
            "E001",
            depId,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 1, 2),
            new DateOnly(2026, 12, 31),
            groupId,
            @"C:\photos\a.jpg",
            "手腕");

        var emp = _employees.Get(id)!;
        Assert.Equal("C001", emp.CardNo);
        Assert.Equal("1234", emp.Password);
        Assert.Equal("E001", emp.EmpId);
        Assert.Equal("王小明", emp.Name);
        Assert.Equal(depId, emp.DepartmentId);
        Assert.Equal("管理部", emp.DepartmentName);
        Assert.Equal(new DateOnly(2026, 1, 1), emp.IssueDate);
        Assert.Equal(new DateOnly(2026, 1, 2), emp.EnableDate);
        Assert.Equal(new DateOnly(2026, 12, 31), emp.DisableDate);
        Assert.Equal(groupId, emp.TimeGroupId);
        Assert.Equal("上班時段", emp.TimeGroupName);
        Assert.Equal(@"C:\photos\a.jpg", emp.PhotoPath);
        Assert.Equal("手腕", emp.EsdMode);
        Assert.NotNull(emp.CreatedAtUtc);
        Assert.NotNull(emp.UpdatedAtUtc);
    }

    [Fact]
    public void 只填必填欄位其他是未設定()
    {
        var id = _employees.Add("C002", "李小華");

        var emp = _employees.Get(id)!;
        Assert.Null(emp.Password);
        Assert.Equal(string.Empty, emp.EmpId);
        Assert.Null(emp.DepartmentId);
        Assert.Null(emp.IssueDate);
        Assert.Null(emp.EnableDate);
        Assert.Null(emp.DisableDate);
        Assert.Null(emp.TimeGroupId);
        Assert.Null(emp.PhotoPath);
        Assert.Null(emp.EsdMode);
    }

    [Fact]
    public void 空字串的選填欄位正規化成未設定()
    {
        var id = _employees.Add("C003", "陳大文", "  ", " E003 ", null, null, null, null, null, "  ", " ");

        var emp = _employees.Get(id)!;
        Assert.Null(emp.Password);
        Assert.Equal("E003", emp.EmpId);
        Assert.Null(emp.PhotoPath);
        Assert.Null(emp.EsdMode);
    }

    [Fact]
    public void 卡號重複會被擋下()
    {
        _employees.Add("C004", "甲");

        var ex = Assert.Throws<ArgumentException>(() => _employees.Add("C004", "乙"));
        Assert.Contains("C004", ex.Message);
        Assert.Single(_employees.List());
    }

    [Fact]
    public void 卡號與姓名不能是空白()
    {
        Assert.Throws<ArgumentException>(() => _employees.Add("", "王小明"));
        Assert.Throws<ArgumentException>(() => _employees.Add("   ", "王小明"));
        Assert.Throws<ArgumentException>(() => _employees.Add("C005", ""));
        Assert.Throws<ArgumentException>(() => _employees.Add("C005", "  "));
        Assert.Empty(_employees.List());
    }

    [Fact]
    public void 欄位長度超過上限會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _employees.Add(new string('9', 65), "王小明"));
        Assert.Throws<ArgumentException>(() => _employees.Add("C006", new string('名', 201)));
        Assert.Throws<ArgumentException>(() => _employees.Add("C006", "王小明", new string('p', 65)));
        Assert.Throws<ArgumentException>(() => _employees.Add("C006", "王小明", empId: new string('e', 65)));
        Assert.Throws<ArgumentException>(() => _employees.Add("C006", "王小明", photoPath: new string('p', 501)));
        Assert.Throws<ArgumentException>(() => _employees.Add("C006", "王小明", esdMode: new string('s', 51)));
    }

    [Fact]
    public void 日期順序不對會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _employees.Add(
            "C007", "王小明", issueDate: new DateOnly(2026, 6, 1), enableDate: new DateOnly(2026, 5, 31)));
        Assert.Throws<ArgumentException>(() => _employees.Add(
            "C007", "王小明", enableDate: new DateOnly(2026, 6, 1), disableDate: new DateOnly(2026, 5, 31)));
        Assert.Throws<ArgumentException>(() => _employees.Add(
            "C007", "王小明", issueDate: new DateOnly(2026, 6, 1), disableDate: new DateOnly(2026, 5, 31)));
        Assert.Empty(_employees.List());

        // 同一天可以（發卡＝啟用＝失效）。
        var id = _employees.Add(
            "C007", "王小明", issueDate: new DateOnly(2026, 6, 1), enableDate: new DateOnly(2026, 6, 1), disableDate: new DateOnly(2026, 6, 1));
        Assert.Equal(new DateOnly(2026, 6, 1), _employees.Get(id)!.DisableDate);
    }

    [Fact]
    public void 部門或時間區群組不存在會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _employees.Add("C008", "王小明", departmentId: 999));
        Assert.Throws<ArgumentException>(() => _employees.Add("C008", "王小明", timeGroupId: 999));
        Assert.Empty(_employees.List());
    }

    [Fact]
    public void 更新後欄位改變且卡號可以換()
    {
        var depId = _employees.AddDepartment("管理部");
        var id = _employees.Add("C009", "舊名", departmentId: depId);

        Assert.True(_employees.Update(
            id,
            "C010",
            "新名",
            "9999",
            "E010",
            null,
            new DateOnly(2026, 2, 1),
            null,
            null,
            null,
            @"D:\new.jpg",
            "離子風"));

        var emp = _employees.Get(id)!;
        Assert.Equal("C010", emp.CardNo);
        Assert.Equal("新名", emp.Name);
        Assert.Equal("9999", emp.Password);
        Assert.Equal("E010", emp.EmpId);
        Assert.Null(emp.DepartmentId);
        Assert.Equal(new DateOnly(2026, 2, 1), emp.IssueDate);
        Assert.Equal(@"D:\new.jpg", emp.PhotoPath);
        Assert.Equal("離子風", emp.EsdMode);
    }

    [Fact]
    public void 更新成別人的卡號會被擋下但自己的卡號可以()
    {
        var first = _employees.Add("C011", "甲");
        var second = _employees.Add("C012", "乙");

        Assert.Throws<ArgumentException>(() => _employees.Update(second, "C011", "乙"));

        Assert.True(_employees.Update(first, "C011", "甲改名"));
        Assert.Equal("甲改名", _employees.Get(first)!.Name);
    }

    [Fact]
    public void 更新與刪除不存在的人員回false()
    {
        Assert.False(_employees.Update(999, "C013", "王小明"));
        Assert.False(_employees.Delete(999));
    }

    [Fact]
    public void 刪除人員後清單少一筆()
    {
        var id = _employees.Add("C014", "王小明");

        Assert.True(_employees.Delete(id));
        Assert.Empty(_employees.List());
        Assert.Null(_employees.Get(id));
    }

    [Fact]
    public void 刪除時間區群組後人員的時間區群組自動變未指定()
    {
        var groupId = _time.AddGroup("臨時群組");
        var id = _employees.Add("C015", "王小明", timeGroupId: groupId);

        _store.Execute(
            "DELETE FROM access_time_groups WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", groupId));

        var emp = _employees.Get(id)!;
        Assert.Null(emp.TimeGroupId);
        Assert.Null(emp.TimeGroupName);
    }

    [Fact]
    public void 清單依序號排序()
    {
        var a = _employees.Add("C016", "甲");
        var b = _employees.Add("C017", "乙");

        Assert.Equal([a, b], _employees.List().Select(e => e.Id).ToArray());
    }
}
