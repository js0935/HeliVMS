using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 樓層群組（電梯設定，§248）：對應 Pongee <c>Elevator</c> 表（<c>ID</c> 編號、<c>Name</c> 名稱、
/// <c>Access</c>、<c>UploadCode</c>），表單 <c>frmElevatorSet</c>（<c>Label1</c> 編號、<c>Label2</c> 名稱、
/// <c>UPDATE Door SET EID='' WHERE EID=</c>）。
///
/// <para>
/// <b>本表目前只存與顯示</b>：<c>UploadElevator</c>／<c>VM</c> 命令的實機封包尚未確認，
/// 所以樓層群組還不下發、也不參與門禁判定。
/// </para>
/// </summary>
public sealed record AccessElevator(
    long Id,
    string ElevatorNo,
    string Name,
    string Access,
    string UploadCode,
    DateTime? UpdatedAtUtc);

/// <summary>樓層名稱（繼電器，§248）：對應 Pongee <c>RelayDefine</c>（<c>RelayID</c> 1–96、<c>RelayName</c>），表單 <c>frmElevatorName</c>。</summary>
public sealed record AccessFloorRelay(int RelayId, string Name);

/// <summary>門與樓層群組的綁定（§248）：<c>Door.EID</c>（frmElevatorSet）。</summary>
public sealed record AccessDoorElevator(long DoorId, string DoorName, int DoorAddress, string? ElevatorNo);

/// <summary>電梯／樓層的欄位規則（§248）。</summary>
public static class AccessElevatorRules
{
    public const int MinRelayId = 1;
    public const int MaxRelayId = 96;
    public const int MaxNameLength = 100;
    public const int MaxAccessLength = 50;
    public const int MaxUploadCodeLength = 50;

    /// <summary>驗證樓層群組欄位；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void ValidateElevator(string? elevatorNo, string? name, string? access, string? uploadCode)
    {
        var no = AccessLimits.CheckLength(elevatorNo, AccessLimits.MaxCardNoLength, "樓層群組編號");
        if (no.Length == 0)
        {
            throw new ArgumentException("樓層群組編號不能是空白。", nameof(elevatorNo));
        }

        var normalizedName = AccessLimits.CheckLength(name, MaxNameLength, "樓層群組名稱");
        if (normalizedName.Length == 0)
        {
            throw new ArgumentException("樓層群組名稱不能是空白。", nameof(name));
        }

        AccessLimits.CheckLength(access, MaxAccessLength, "Access");
        AccessLimits.CheckLength(uploadCode, MaxUploadCodeLength, "UploadCode");
    }

    /// <summary>驗證繼電器編號（1–96）與名稱。</summary>
    public static void ValidateRelay(int relayId, string? name)
    {
        if (relayId is < MinRelayId or > MaxRelayId)
        {
            throw new ArgumentOutOfRangeException(nameof(relayId), relayId, $"樓層繼電器編號必須在 {MinRelayId}–{MaxRelayId} 之間。");
        }

        AccessLimits.CheckLength(name, MaxNameLength, "樓層名稱");
    }
}

/// <summary>
/// 電梯／樓層倉儲（§248，SqliteStore v82）：<c>access_elevators</c>（樓層群組）、
/// <c>access_floor_relays</c>（樓層名稱 1–96）、以及 <c>access_doors.elevator_no</c>（<c>Door.EID</c> 綁定）。
/// 只存與顯示、不下發。
/// </summary>
public sealed class AccessElevatorRepository
{
    private readonly SqliteStore _store;

    public AccessElevatorRepository(SqliteStore store) => _store = store;

    // ---- 樓層群組 ----

    /// <summary>全部樓層群組，依編號、再依 id 排序。</summary>
    public IReadOnlyList<AccessElevator> ListElevators() => _store.Query(
        """
        SELECT id, elevator_no, name, access, upload_code, updated_at_utc
        FROM access_elevators
        ORDER BY elevator_no, id;
        """,
        static r =>
        {
            var list = new List<AccessElevator>();
            while (r.Read())
            {
                list.Add(ReadElevator(r));
            }

            return list;
        });

    /// <summary>讀一筆樓層群組；不存在回 <c>null</c>。</summary>
    public AccessElevator? GetElevator(long id) => _store.Query(
        """
        SELECT id, elevator_no, name, access, upload_code, updated_at_utc
        FROM access_elevators WHERE id = $id;
        """,
        static r => r.Read() ? ReadElevator(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增樓層群組；不合法或編號重複丟 <see cref="ArgumentException"/>。</summary>
    public long AddElevator(string elevatorNo, string name, string? access = null, string? uploadCode = null)
    {
        var normalized = ValidateElevator(elevatorNo, name, access, uploadCode);
        EnsureElevatorNoUnique(normalized.No, excludeId: 0);

        _store.Execute(
            """
            INSERT INTO access_elevators (elevator_no, name, access, upload_code, updated_at_utc)
            VALUES ($no, $n, $a, $u, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$no", normalized.No);
                cmd.Parameters.AddWithValue("$n", normalized.Name);
                cmd.Parameters.AddWithValue("$a", normalized.Access);
                cmd.Parameters.AddWithValue("$u", normalized.UploadCode);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新樓層群組；不存在回 <c>false</c>，不合法或編號重複丟 <see cref="ArgumentException"/>。</summary>
    public bool UpdateElevator(long id, string elevatorNo, string name, string? access = null, string? uploadCode = null)
    {
        var normalized = ValidateElevator(elevatorNo, name, access, uploadCode);
        var current = GetElevator(id);
        if (current is null)
        {
            return false;
        }

        EnsureElevatorNoUnique(normalized.No, excludeId: id);

        _store.Execute(
            """
            UPDATE access_elevators
            SET elevator_no = $no, name = $n, access = $a, upload_code = $u, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$no", normalized.No);
                cmd.Parameters.AddWithValue("$n", normalized.Name);
                cmd.Parameters.AddWithValue("$a", normalized.Access);
                cmd.Parameters.AddWithValue("$u", normalized.UploadCode);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        // 編號換了：把綁在舊編號的門改綁新編號（對應 frmElevatorSet 的 UPDATE Door SET EID）。
        if (!string.Equals(current.ElevatorNo, normalized.No, StringComparison.Ordinal))
        {
            _store.Execute(
                "UPDATE access_doors SET elevator_no = $new WHERE elevator_no = $old;",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$new", normalized.No);
                    cmd.Parameters.AddWithValue("$old", current.ElevatorNo);
                });
        }

        return true;
    }

    /// <summary>刪除樓層群組；不存在回 <c>false</c>（綁在它的門自動解除綁定）。</summary>
    public bool DeleteElevator(long id)
    {
        var current = GetElevator(id);
        if (current is null)
        {
            return false;
        }

        _store.Execute(
            "UPDATE access_doors SET elevator_no = NULL WHERE elevator_no = $no;",
            cmd => cmd.Parameters.AddWithValue("$no", current.ElevatorNo));
        _store.Execute(
            "DELETE FROM access_elevators WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    // ---- 樓層名稱（RelayDefine 1–96）----

    /// <summary>全部 96 個樓層繼電器（沒命名過的回空字串）。</summary>
    public IReadOnlyList<AccessFloorRelay> ListRelays()
    {
        var stored = _store.Query(
            "SELECT relay_id, name FROM access_floor_relays;",
            static r =>
            {
                var dict = new Dictionary<int, string>();
                while (r.Read())
                {
                    dict[r.GetInt32(0)] = r.GetString(1);
                }

                return dict;
            });

        var list = new List<AccessFloorRelay>(AccessElevatorRules.MaxRelayId);
        for (var id = AccessElevatorRules.MinRelayId; id <= AccessElevatorRules.MaxRelayId; id++)
        {
            list.Add(new AccessFloorRelay(id, stored.TryGetValue(id, out var name) ? name : string.Empty));
        }

        return list;
    }

    /// <summary>設定某個樓層繼電器的名稱（upsert）；不合法丟 <see cref="ArgumentException"/>。</summary>
    public void SetRelayName(int relayId, string? name)
    {
        AccessElevatorRules.ValidateRelay(relayId, name);
        var normalized = AccessLimits.CheckLength(name, AccessElevatorRules.MaxNameLength, "樓層名稱");

        _store.Execute(
            """
            INSERT INTO access_floor_relays (relay_id, name, updated_at_utc)
            VALUES ($id, $n, $now)
            ON CONFLICT(relay_id) DO UPDATE SET
                name = excluded.name,
                updated_at_utc = excluded.updated_at_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", relayId);
                cmd.Parameters.AddWithValue("$n", normalized);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });
    }

    // ---- 門 ↔ 樓層群組（Door.EID）----

    /// <summary>全部門的樓層群組綁定（沒綁的回 null）。</summary>
    public IReadOnlyList<AccessDoorElevator> ListDoorElevators() => _store.Query(
        """
        SELECT id, name, address, elevator_no
        FROM access_doors
        ORDER BY device_id, address, id;
        """,
        static r =>
        {
            var list = new List<AccessDoorElevator>();
            while (r.Read())
            {
                list.Add(new AccessDoorElevator(
                    r.GetInt64(0),
                    r.GetString(1),
                    r.GetInt32(2),
                    r.IsDBNull(3) ? null : r.GetString(3)));
            }

            return list;
        });

    /// <summary>
    /// 把門綁到某個樓層群組（<paramref name="elevatorNo"/> 給 null／空白＝解除綁定）；
    /// 門或樓層群組不存在、樓層群組編號不存在都丟 <see cref="ArgumentException"/>。
    /// </summary>
    public bool SetDoorElevator(long doorId, string? elevatorNo)
    {
        var doorExists = _store.Query(
            "SELECT 1 FROM access_doors WHERE id = $id;",
            static r => r.Read(),
            cmd => cmd.Parameters.AddWithValue("$id", doorId));
        if (!doorExists)
        {
            throw new ArgumentException($"找不到門（id={doorId}）。", nameof(doorId));
        }

        var normalized = (elevatorNo ?? string.Empty).Trim();
        if (normalized.Length > 0)
        {
            var elevatorExists = _store.Query(
                "SELECT 1 FROM access_elevators WHERE elevator_no = $no;",
                static r => r.Read(),
                cmd => cmd.Parameters.AddWithValue("$no", normalized));
            if (!elevatorExists)
            {
                throw new ArgumentException($"找不到樓層群組「{normalized}」。", nameof(elevatorNo));
            }
        }

        _store.Execute(
            "UPDATE access_doors SET elevator_no = $no WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$no", normalized.Length == 0 ? DBNull.Value : normalized);
            });
        return true;
    }

    private (string No, string Name, string Access, string UploadCode) ValidateElevator(
        string? elevatorNo,
        string? name,
        string? access,
        string? uploadCode)
    {
        AccessElevatorRules.ValidateElevator(elevatorNo, name, access, uploadCode);
        return (
            AccessLimits.CheckLength(elevatorNo, AccessLimits.MaxCardNoLength, "樓層群組編號"),
            AccessLimits.CheckLength(name, AccessElevatorRules.MaxNameLength, "樓層群組名稱"),
            AccessLimits.CheckLength(access, AccessElevatorRules.MaxAccessLength, "Access"),
            AccessLimits.CheckLength(uploadCode, AccessElevatorRules.MaxUploadCodeLength, "UploadCode"));
    }

    private void EnsureElevatorNoUnique(string elevatorNo, long excludeId)
    {
        var exists = _store.Query(
            "SELECT 1 FROM access_elevators WHERE elevator_no = $no AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$no", elevatorNo);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (exists)
        {
            throw new ArgumentException($"樓層群組編號「{elevatorNo}」已經存在。", nameof(elevatorNo));
        }
    }

    private static AccessElevator ReadElevator(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.IsDBNull(5)
            ? null
            : DateTime.Parse(r.GetString(5), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
