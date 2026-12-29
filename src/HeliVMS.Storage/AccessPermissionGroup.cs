using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門禁權限群組（§331 門禁重設計）：對應原 Pongee 軟體 TG1–TG10。
/// 欄位含 1 對 1 樓層群組（<see cref="FloorGroupNo"/>）、多門一進一出（<see cref="MultiDoorOneOut"/>）、
/// 合法（<see cref="Legal"/>）與全時段（<see cref="AllTime"/>）。
/// </summary>
public sealed record AccessPermissionGroup(
    long Id,
    string Code,
    string Name,
    string? FloorGroupNo,
    bool MultiDoorOneOut,
    bool Legal,
    bool AllTime,
    int MemberCount,
    int MatrixCount,
    DateTime? UpdatedAtUtc);

/// <summary>權限群組成員（§331）：卡號＋員工編號／姓名／部門／密碼（原軟體 TG 人員資料欄位）。</summary>
public sealed record AccessPermissionGroupMember(
    long GroupId,
    string CardNo,
    string? EmployeeNo,
    string? Name,
    string? Department,
    string? Password,
    DateTime? UpdatedAtUtc);

/// <summary>權限群組矩陣的一格（§331）：門 1–4 × 時段 0–8（0＝全時段、1–8＝時1–時8）。</summary>
public sealed record AccessPermissionGroupCell(long GroupId, int DoorNo, int Slot, bool Enabled);

/// <summary>權限群組欄位規則（§331）。</summary>
public static class AccessPermissionGroupRules
{
    public const int MaxGroups = 10;
    public const int MinDoorNo = 1;
    public const int MaxDoorNo = 4;
    public const int AllTimeSlot = 0;
    public const int MinSlot = 0;
    public const int MaxSlot = 8;
    public const int MaxCodeLength = 10;
    public const int MaxNameLength = 100;
    public const int MaxFloorGroupLength = 50;
    public const int MaxPasswordLength = 32;

    public static string NormalizeCode(string? code)
    {
        var value = (code ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new ArgumentException("群組代號不能是空白。", nameof(code));
        }

        if (value.Length > MaxCodeLength)
        {
            throw new ArgumentException($"群組代號最長 {MaxCodeLength} 個字元。", nameof(code));
        }

        return value;
    }

    public static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new ArgumentException("群組名稱不能是空白。", nameof(name));
        }

        if (value.Length > MaxNameLength)
        {
            throw new ArgumentException($"群組名稱最長 {MaxNameLength} 個字元。", nameof(name));
        }

        return value;
    }

    public static string? NormalizeOptional(string? text, int maxLength, string label)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim();
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"{label}最長 {maxLength} 個字元。", nameof(text));
        }

        return value;
    }

    public static void ValidateDoorAndSlot(int doorNo, int slot)
    {
        if (doorNo is < MinDoorNo or > MaxDoorNo)
        {
            throw new ArgumentOutOfRangeException(nameof(doorNo), doorNo, $"門編號必須在 {MinDoorNo}–{MaxDoorNo} 之間。");
        }

        if (slot is < MinSlot or > MaxSlot)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, $"時段必須在 {MinSlot}–{MaxSlot} 之間（0＝全時段）。");
        }
    }
}

/// <summary>
/// 門禁權限群組倉儲（§331，schema v89）：<c>access_permission_groups</c>、
/// <c>access_permission_group_members</c>、<c>access_permission_group_matrix</c>。
/// 只存與顯示，不下發（上傳命令待實機封包確認）。
/// </summary>
public sealed class AccessPermissionGroupRepository
{
    private const string GroupSelect =
        """
        SELECT g.id, g.code, g.name, g.floor_group_no, g.multi_door_mode, g.legal, g.all_time,
               (SELECT COUNT(*) FROM access_permission_group_members m WHERE m.group_id = g.id),
               (SELECT COUNT(*) FROM access_permission_group_matrix x WHERE x.group_id = g.id AND x.enabled = 1),
               g.updated_at_utc
        FROM access_permission_groups g
        """;

    private readonly SqliteStore _store;

    public AccessPermissionGroupRepository(SqliteStore store) => _store = store;

    public IReadOnlyList<AccessPermissionGroup> ListGroups() => _store.Query(
        GroupSelect + " ORDER BY g.code, g.id;",
        static r =>
        {
            var list = new List<AccessPermissionGroup>();
            while (r.Read())
            {
                list.Add(ReadGroup(r));
            }

            return list;
        });

    public AccessPermissionGroup? GetGroup(long id) => _store.Query(
        GroupSelect + " WHERE g.id = $id;",
        static r => r.Read() ? ReadGroup(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    public AccessPermissionGroup? GetByCode(string code)
    {
        var normalized = AccessPermissionGroupRules.NormalizeCode(code);
        return _store.Query(
            GroupSelect + " WHERE g.code = $c;",
            static r => r.Read() ? ReadGroup(r) : null,
            cmd => cmd.Parameters.AddWithValue("$c", normalized));
    }

    public long AddGroup(
        string? code,
        string? name,
        string? floorGroupNo = null,
        bool multiDoorOneOut = false,
        bool legal = true,
        bool allTime = false)
    {
        var normalizedCode = AccessPermissionGroupRules.NormalizeCode(code);
        var normalizedName = AccessPermissionGroupRules.NormalizeName(name);
        var normalizedFloor = AccessPermissionGroupRules.NormalizeOptional(
            floorGroupNo, AccessPermissionGroupRules.MaxFloorGroupLength, "樓層群組");

        var count = (int)_store.Query(
            "SELECT COUNT(*) FROM access_permission_groups;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            });
        if (count >= AccessPermissionGroupRules.MaxGroups)
        {
            throw new ArgumentException($"權限群組最多 {AccessPermissionGroupRules.MaxGroups} 個（TG1–TG10）。", nameof(code));
        }

        if (GetByCode(normalizedCode) is not null)
        {
            throw new ArgumentException($"群組代號 {normalizedCode} 已存在。", nameof(code));
        }

        try
        {
            _store.Execute(
                """
                INSERT INTO access_permission_groups
                    (code, name, floor_group_no, multi_door_mode, legal, all_time, updated_at_utc)
                VALUES ($code, $name, $floor, $multi, $legal, $all, $now);
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$code", normalizedCode);
                    cmd.Parameters.AddWithValue("$name", normalizedName);
                    cmd.Parameters.AddWithValue("$floor", (object?)normalizedFloor ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$multi", multiDoorOneOut ? 1 : 0);
                    cmd.Parameters.AddWithValue("$legal", legal ? 1 : 0);
                    cmd.Parameters.AddWithValue("$all", allTime ? 1 : 0);
                    cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
                });
        }
        catch (SqliteException ex) when (ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"群組代號 {normalizedCode} 已存在。", nameof(code));
        }

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public bool UpdateGroup(
        long id,
        string? code,
        string? name,
        string? floorGroupNo,
        bool multiDoorOneOut,
        bool legal,
        bool allTime)
    {
        var normalizedCode = AccessPermissionGroupRules.NormalizeCode(code);
        var normalizedName = AccessPermissionGroupRules.NormalizeName(name);
        var normalizedFloor = AccessPermissionGroupRules.NormalizeOptional(
            floorGroupNo, AccessPermissionGroupRules.MaxFloorGroupLength, "樓層群組");

        var existing = GetByCode(normalizedCode);
        if (existing is not null && existing.Id != id)
        {
            throw new ArgumentException($"群組代號 {normalizedCode} 已存在。", nameof(code));
        }

        try
        {
            _store.Execute(
                """
                UPDATE access_permission_groups
                SET code = $code, name = $name, floor_group_no = $floor,
                    multi_door_mode = $multi, legal = $legal, all_time = $all, updated_at_utc = $now
                WHERE id = $id;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$code", normalizedCode);
                    cmd.Parameters.AddWithValue("$name", normalizedName);
                    cmd.Parameters.AddWithValue("$floor", (object?)normalizedFloor ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$multi", multiDoorOneOut ? 1 : 0);
                    cmd.Parameters.AddWithValue("$legal", legal ? 1 : 0);
                    cmd.Parameters.AddWithValue("$all", allTime ? 1 : 0);
                    cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
                    cmd.Parameters.AddWithValue("$id", id);
                });
        }
        catch (SqliteException ex) when (ex.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"群組代號 {normalizedCode} 已存在。", nameof(code));
        }

        return GetGroup(id) is not null;
    }

    public bool DeleteGroup(long id)
    {
        _store.Execute(
            "DELETE FROM access_permission_group_members WHERE group_id = $id; DELETE FROM access_permission_group_matrix WHERE group_id = $id; DELETE FROM access_permission_groups WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return GetGroup(id) is null && _store.Query(
            "SELECT COUNT(*) FROM access_permission_groups WHERE id = $id;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$id", id)) == 0;
    }

    // ---- 成員 ----

    public IReadOnlyList<AccessPermissionGroupMember> ListMembers(long groupId) => _store.Query(
        """
        SELECT group_id, card_no, employee_no, name, department, password, updated_at_utc
        FROM access_permission_group_members
        WHERE group_id = $g
        ORDER BY card_no;
        """,
        static r =>
        {
            var list = new List<AccessPermissionGroupMember>();
            while (r.Read())
            {
                list.Add(new AccessPermissionGroupMember(
                    r.GetInt64(0),
                    r.GetString(1),
                    r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? null : r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetString(5),
                    r.IsDBNull(6) ? null : SqliteStore.FromIso(r.GetString(6))));
            }

            return list;
        },
        cmd => cmd.Parameters.AddWithValue("$g", groupId));

    public void UpsertMember(
        long groupId,
        string? cardNo,
        string? employeeNo = null,
        string? name = null,
        string? department = null,
        string? password = null)
    {
        if (GetGroup(groupId) is null)
        {
            throw new ArgumentException($"找不到權限群組 {groupId}。", nameof(groupId));
        }

        var normalizedCard = AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
        if (normalizedCard.Length == 0)
        {
            throw new ArgumentException("卡號不能是空白。", nameof(cardNo));
        }

        var emp = AccessPermissionGroupRules.NormalizeOptional(employeeNo, 50, "員工編號");
        var memberName = AccessPermissionGroupRules.NormalizeOptional(name, 100, "姓名");
        var dept = AccessPermissionGroupRules.NormalizeOptional(department, 100, "部門");
        var pwd = AccessPermissionGroupRules.NormalizeOptional(
            password, AccessPermissionGroupRules.MaxPasswordLength, "密碼");

        _store.Execute(
            """
            INSERT INTO access_permission_group_members
                (group_id, card_no, employee_no, name, department, password, updated_at_utc)
            VALUES ($g, $c, $e, $n, $d, $p, $now)
            ON CONFLICT(group_id, card_no) DO UPDATE SET
                employee_no = excluded.employee_no,
                name = excluded.name,
                department = excluded.department,
                password = excluded.password,
                updated_at_utc = excluded.updated_at_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$c", normalizedCard);
                cmd.Parameters.AddWithValue("$e", (object?)emp ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$n", (object?)memberName ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$d", (object?)dept ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p", (object?)pwd ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
            });
    }

    public bool RemoveMember(long groupId, string? cardNo)
    {
        var normalizedCard = AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
        if (normalizedCard.Length == 0)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_permission_group_members WHERE group_id = $g AND card_no = $c;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$c", normalizedCard);
            });
        return _store.Query(
            "SELECT COUNT(*) FROM access_permission_group_members WHERE group_id = $g AND card_no = $c;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$g", groupId);
                cmd.Parameters.AddWithValue("$c", normalizedCard);
            }) == 0;
    }

    // ---- 矩陣 ----

    public IReadOnlyList<AccessPermissionGroupCell> ListMatrix(long groupId) => _store.Query(
        """
        SELECT group_id, door_no, slot, enabled
        FROM access_permission_group_matrix
        WHERE group_id = $g AND enabled = 1
        ORDER BY door_no, slot;
        """,
        static r =>
        {
            var list = new List<AccessPermissionGroupCell>();
            while (r.Read())
            {
                list.Add(new AccessPermissionGroupCell(
                    r.GetInt64(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3) != 0));
            }

            return list;
        },
        cmd => cmd.Parameters.AddWithValue("$g", groupId));

    public void SetMatrixCell(long groupId, int doorNo, int slot, bool enabled)
    {
        if (GetGroup(groupId) is null)
        {
            throw new ArgumentException($"找不到權限群組 {groupId}。", nameof(groupId));
        }

        AccessPermissionGroupRules.ValidateDoorAndSlot(doorNo, slot);

        if (enabled)
        {
            _store.Execute(
                """
                INSERT INTO access_permission_group_matrix (group_id, door_no, slot, enabled)
                VALUES ($g, $d, $s, 1)
                ON CONFLICT(group_id, door_no, slot) DO UPDATE SET enabled = 1;
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$g", groupId);
                    cmd.Parameters.AddWithValue("$d", doorNo);
                    cmd.Parameters.AddWithValue("$s", slot);
                });
        }
        else
        {
            _store.Execute(
                "DELETE FROM access_permission_group_matrix WHERE group_id = $g AND door_no = $d AND slot = $s;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$g", groupId);
                    cmd.Parameters.AddWithValue("$d", doorNo);
                    cmd.Parameters.AddWithValue("$s", slot);
                });
        }

        _store.Execute(
            "UPDATE access_permission_groups SET updated_at_utc = $now WHERE id = $g;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
                cmd.Parameters.AddWithValue("$g", groupId);
            });
    }

    private static AccessPermissionGroup ReadGroup(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.IsDBNull(3) ? null : r.GetString(3),
        r.GetInt32(4) != 0,
        r.GetInt32(5) != 0,
        r.GetInt32(6) != 0,
        r.GetInt32(7),
        r.GetInt32(8),
        r.IsDBNull(9) ? null : SqliteStore.FromIso(r.GetString(9)));
}
