using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>部門（§242）：對應 Pongee <c>Department</c> 表的 <c>Dep</c> 欄位。</summary>
public sealed record AccessDepartment(long Id, string Name);

/// <summary>
/// 人員基本資料（§242）：對應 Pongee <c>Employee</c> 表（<c>frmEmployeeEdit</c>：卡號、密碼、
/// 人員編號、姓名、部門、發卡日期、啟用日期、失效日期、時間區群組、相片、ESD 測試方式）。
///
/// <para>
/// <b>本表目前只存與顯示</b>：人員資料下發（<c>EncodeSelect</c>／<c>EncodeAll</c>／<c>EncodeTG</c>）
/// 與卡機端的人員寫入封包尚未確認，所以這些值還不下發到卡機、也不參與門禁判定。
/// </para>
/// <para>
/// 部門存在獨立表 <c>access_departments</c>（<see cref="AccessEmployeeRepository"/> 管），
/// 刪部門時人員的 <c>DepartmentId</c> 由 FK <c>ON DELETE SET NULL</c> 自動變未指定；
/// 時間區群組指向既有的 <c>access_time_groups</c>，刪群組時同樣變未指定。
/// </para>
/// </summary>
public sealed record AccessEmployee(
    long Id,
    string CardNo,
    string? Password,
    string EmpId,
    string Name,
    long? DepartmentId,
    string? DepartmentName,
    DateOnly? IssueDate,
    DateOnly? EnableDate,
    DateOnly? DisableDate,
    long? TimeGroupId,
    string? TimeGroupName,
    string? PhotoPath,
    string? EsdMode,
    DateTime? CreatedAtUtc,
    DateTime? UpdatedAtUtc);

/// <summary>
/// 人員基本資料與部門倉儲（§242，SqliteStore v78）：<c>access_employees</c>／<c>access_departments</c>。
/// 只存與顯示、不下發。
/// </summary>
public sealed class AccessEmployeeRepository
{
    private const int MaxDepartmentLength = 100;
    private const int MaxPasswordLength = 64;
    private const int MaxEmpIdLength = 64;
    private const int MaxPhotoPathLength = 500;
    private const int MaxEsdModeLength = 50;

    private readonly SqliteStore _store;

    public AccessEmployeeRepository(SqliteStore store) => _store = store;

    // ---- 部門 ----

    /// <summary>全部部門（依名稱、再依 id 排序）。</summary>
    public IReadOnlyList<AccessDepartment> ListDepartments() => _store.Query(
        "SELECT id, name FROM access_departments ORDER BY name, id;",
        static r =>
        {
            var list = new List<AccessDepartment>();
            while (r.Read())
            {
                list.Add(new AccessDepartment(r.GetInt64(0), r.GetString(1)));
            }

            return list;
        });

    /// <summary>新增部門；名稱空白、過長或重複丟 <see cref="ArgumentException"/>。</summary>
    public long AddDepartment(string name)
    {
        var normalized = AccessLimits.CheckLength(name, MaxDepartmentLength, "部門名稱");
        if (normalized.Length == 0)
        {
            throw new ArgumentException("部門名稱不能是空白。", nameof(name));
        }

        var exists = _store.Query(
            "SELECT 1 FROM access_departments WHERE name = $n;",
            static r => r.Read(),
            cmd => cmd.Parameters.AddWithValue("$n", normalized));
        if (exists)
        {
            throw new ArgumentException($"部門「{normalized}」已經存在。", nameof(name));
        }

        _store.Execute(
            "INSERT INTO access_departments (name) VALUES ($n);",
            cmd => cmd.Parameters.AddWithValue("$n", normalized));
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>刪除部門；不存在回 <c>false</c>（人員的部門由 FK SET NULL 自動變未指定）。</summary>
    public bool DeleteDepartment(long id)
    {
        if (!_store.Query(
                "SELECT 1 FROM access_departments WHERE id = $id;",
                static r => r.Read(),
                cmd => cmd.Parameters.AddWithValue("$id", id)))
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_departments WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    // ---- 人員 ----

    /// <summary>全部人員（依 id 排序）。</summary>
    public IReadOnlyList<AccessEmployee> List() => _store.Query(
        """
        SELECT e.id, e.card_no, e.password, e.emp_id, e.name, e.department_id, d.name,
               e.issue_date, e.enable_date, e.disable_date, e.time_group_id, g.name,
               e.photo_path, e.esd_mode, e.created_at, e.updated_at
        FROM access_employees e
        LEFT JOIN access_departments d ON d.id = e.department_id
        LEFT JOIN access_time_groups g ON g.id = e.time_group_id
        ORDER BY e.id;
        """,
        static r =>
        {
            var list = new List<AccessEmployee>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一位人員；不存在回 <c>null</c>。</summary>
    public AccessEmployee? Get(long id) => _store.Query(
        """
        SELECT e.id, e.card_no, e.password, e.emp_id, e.name, e.department_id, d.name,
               e.issue_date, e.enable_date, e.disable_date, e.time_group_id, g.name,
               e.photo_path, e.esd_mode, e.created_at, e.updated_at
        FROM access_employees e
        LEFT JOIN access_departments d ON d.id = e.department_id
        LEFT JOIN access_time_groups g ON g.id = e.time_group_id
        WHERE e.id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>
    /// 新增人員；卡號空白／過長／重複、姓名空白、日期順序不對、部門或時間區群組不存在都丟
    /// <see cref="ArgumentException"/>。
    /// </summary>
    public long Add(
        string cardNo,
        string name,
        string? password = null,
        string? empId = null,
        long? departmentId = null,
        DateOnly? issueDate = null,
        DateOnly? enableDate = null,
        DateOnly? disableDate = null,
        long? timeGroupId = null,
        string? photoPath = null,
        string? esdMode = null)
    {
        var normalized = Validate(
            cardNo, name, password, empId, departmentId, issueDate, enableDate, disableDate, timeGroupId, photoPath, esdMode, excludeId: 0);

        var now = DateTime.UtcNow.ToString("O");
        _store.Execute(
            """
            INSERT INTO access_employees (
                card_no, password, emp_id, name, department_id, issue_date, enable_date, disable_date,
                time_group_id, photo_path, esd_mode, created_at, updated_at)
            VALUES ($c, $p, $e, $n, $d, $i, $en, $di, $t, $ph, $esd, $now, $now);
            """,
            cmd =>
            {
                Bind(cmd, normalized);
                cmd.Parameters.AddWithValue("$now", now);
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新人員；不存在回 <c>false</c>，不合法丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(
        long id,
        string cardNo,
        string name,
        string? password = null,
        string? empId = null,
        long? departmentId = null,
        DateOnly? issueDate = null,
        DateOnly? enableDate = null,
        DateOnly? disableDate = null,
        long? timeGroupId = null,
        string? photoPath = null,
        string? esdMode = null)
    {
        var normalized = Validate(
            cardNo, name, password, empId, departmentId, issueDate, enableDate, disableDate, timeGroupId, photoPath, esdMode, excludeId: id);
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            """
            UPDATE access_employees
            SET card_no = $c, password = $p, emp_id = $e, name = $n, department_id = $d,
                issue_date = $i, enable_date = $en, disable_date = $di, time_group_id = $t,
                photo_path = $ph, esd_mode = $esd, updated_at = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                Bind(cmd, normalized);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return true;
    }

    /// <summary>刪除人員；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_employees WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private NormalizedEmployee Validate(
        string cardNo,
        string name,
        string? password,
        string? empId,
        long? departmentId,
        DateOnly? issueDate,
        DateOnly? enableDate,
        DateOnly? disableDate,
        long? timeGroupId,
        string? photoPath,
        string? esdMode,
        long excludeId)
    {
        var normalizedCard = AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
        if (normalizedCard.Length == 0)
        {
            throw new ArgumentException("卡號不能是空白。", nameof(cardNo));
        }

        var normalizedName = AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "姓名");
        if (normalizedName.Length == 0)
        {
            throw new ArgumentException("姓名不能是空白。", nameof(name));
        }

        var duplicate = _store.Query(
            "SELECT 1 FROM access_employees WHERE card_no = $c AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", normalizedCard);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (duplicate)
        {
            throw new ArgumentException($"卡號「{normalizedCard}」已經有人使用。", nameof(cardNo));
        }

        if (issueDate is { } issue && enableDate is { } enable && enable < issue)
        {
            throw new ArgumentException("啟用日期不可早於發卡日期。", nameof(enableDate));
        }

        if (enableDate is { } enableDate2 && disableDate is { } disable && disable < enableDate2)
        {
            throw new ArgumentException("失效日期不可早於啟用日期。", nameof(disableDate));
        }

        if (issueDate is { } issueDate2 && disableDate is { } disable2 && disable2 < issueDate2)
        {
            throw new ArgumentException("失效日期不可早於發卡日期。", nameof(disableDate));
        }

        if (departmentId is { } depId && !_store.Query(
                "SELECT 1 FROM access_departments WHERE id = $id;",
                static r => r.Read(),
                cmd => cmd.Parameters.AddWithValue("$id", depId)))
        {
            throw new ArgumentException("指定的部門不存在。", nameof(departmentId));
        }

        if (timeGroupId is { } groupId && !_store.Query(
                "SELECT 1 FROM access_time_groups WHERE id = $id;",
                static r => r.Read(),
                cmd => cmd.Parameters.AddWithValue("$id", groupId)))
        {
            throw new ArgumentException("指定的時間區群組不存在。", nameof(timeGroupId));
        }

        return new NormalizedEmployee(
            normalizedCard,
            NullIfBlank(AccessLimits.CheckLength(password, MaxPasswordLength, "密碼")),
            AccessLimits.CheckLength(empId, MaxEmpIdLength, "人員編號"),
            normalizedName,
            departmentId,
            issueDate,
            enableDate,
            disableDate,
            timeGroupId,
            NullIfBlank(AccessLimits.CheckLength(photoPath, MaxPhotoPathLength, "相片路徑")),
            NullIfBlank(AccessLimits.CheckLength(esdMode, MaxEsdModeLength, "ESD 測試方式")));
    }

    private static string? NullIfBlank(string value) => value.Length == 0 ? null : value;

    private static string? FormatDate(DateOnly? date)
        => date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static void Bind(SqliteCommand cmd, NormalizedEmployee e)
    {
        cmd.Parameters.AddWithValue("$c", e.CardNo);
        cmd.Parameters.AddWithValue("$p", (object?)e.Password ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$e", e.EmpId);
        cmd.Parameters.AddWithValue("$n", e.Name);
        cmd.Parameters.AddWithValue("$d", (object?)e.DepartmentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$i", (object?)FormatDate(e.IssueDate) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$en", (object?)FormatDate(e.EnableDate) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$di", (object?)FormatDate(e.DisableDate) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$t", (object?)e.TimeGroupId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ph", (object?)e.PhotoPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$esd", (object?)e.EsdMode ?? DBNull.Value);
    }

    private static DateOnly? ParseDate(SqliteDataReader r, int index)
        => r.IsDBNull(index)
            ? null
            : DateOnly.ParseExact(r.GetString(index), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static DateTime? ParseTime(SqliteDataReader r, int index)
        => r.IsDBNull(index)
            ? null
            : DateTime.Parse(r.GetString(index), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);

    private static AccessEmployee Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.IsDBNull(2) ? null : r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.IsDBNull(5) ? null : r.GetInt64(5),
        r.IsDBNull(6) ? null : r.GetString(6),
        ParseDate(r, 7),
        ParseDate(r, 8),
        ParseDate(r, 9),
        r.IsDBNull(10) ? null : r.GetInt64(10),
        r.IsDBNull(11) ? null : r.GetString(11),
        r.IsDBNull(12) ? null : r.GetString(12),
        r.IsDBNull(13) ? null : r.GetString(13),
        ParseTime(r, 14),
        ParseTime(r, 15));

    private sealed record NormalizedEmployee(
        string CardNo,
        string? Password,
        string EmpId,
        string Name,
        long? DepartmentId,
        DateOnly? IssueDate,
        DateOnly? EnableDate,
        DateOnly? DisableDate,
        long? TimeGroupId,
        string? PhotoPath,
        string? EsdMode);
}
