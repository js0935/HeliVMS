using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 個人門禁對應（§244）：對應 Pongee <c>Person</c> 表（<c>ID</c> 卡號、<c>DoorNo</c> 門區、<c>Mode</c> 開門模式；
/// 見 <c>frmPerson</c>：<c>select * from person where id= and doorno=</c>、<c>Delete from Person</c>）。
///
/// <para>
/// <b>本表目前只存與顯示</b>：個人門禁對應的下發（<c>EncodeSelect</c>／<c>EncodeAll</c>／<c>EncodeTG</c>）
/// 與 <c>DelPAM</c> 清除命令的實機封包尚未確認，所以這些值還不下發到卡機、也不參與門禁判定；
/// 「全部清除」只清本機 DB（<see cref="AccessPersonDoorRepository.ClearAll"/>），不送任何命令。
/// </para>
/// <para>
/// <c>Mode</c> 在 Pongee 是 <c>varchar(2)</c>，實際對應的開門模式代碼表尚未由封包確認，
/// 這裡只驗 1–2 位數字（00–99）並原樣保存，等實機確認後再換成列舉。
/// </para>
/// </summary>
public sealed record AccessPersonDoor(
    long Id,
    string CardNo,
    string DoorNo,
    string Mode,
    DateTime? UpdatedAtUtc);

/// <summary>個人門禁對應的欄位規則（§244）。</summary>
public static class AccessPersonDoorRules
{
    public const int MaxDoorNoLength = 50;

    /// <summary>把開門模式正規化成兩位數字字串（0–99）；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeMode(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return "00";
        }

        if (value.Length > 2)
        {
            throw new ArgumentException("開門模式必須是 00–99 的 1–2 位數字。", nameof(text));
        }

        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
            {
                throw new ArgumentException("開門模式必須是 00–99 的 1–2 位數字。", nameof(text));
            }
        }

        return value.PadLeft(2, '0');
    }

    /// <summary>驗證卡號、門區與模式；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void Validate(string cardNo, string? doorNo, string? mode)
    {
        var normalizedCard = AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
        if (normalizedCard.Length == 0)
        {
            throw new ArgumentException("卡號不能是空白。", nameof(cardNo));
        }

        AccessLimits.CheckLength(doorNo, MaxDoorNoLength, "門區");
        _ = NormalizeMode(mode);
    }
}

/// <summary>
/// 個人門禁對應倉儲（§244，SqliteStore v80）：<c>access_person_doors</c> 的 CRUD 與
/// 「全部清除」（<c>DelPAM</c> 的資料層動作，只清本機 DB、不送命令）。
/// 同一張卡同一道門只能有一筆（<c>frmPerson</c> 以 <c>id</c>＋<c>doorno</c> 當鍵）。
/// </summary>
public sealed class AccessPersonDoorRepository
{
    private readonly SqliteStore _store;

    public AccessPersonDoorRepository(SqliteStore store) => _store = store;

    /// <summary>全部對應，依卡號、門區、再依 id 排序。</summary>
    public IReadOnlyList<AccessPersonDoor> List() => _store.Query(
        """
        SELECT id, card_no, door_no, mode, updated_at_utc
        FROM access_person_doors
        ORDER BY card_no, door_no, id;
        """,
        static r =>
        {
            var list = new List<AccessPersonDoor>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一筆對應；不存在回 <c>null</c>。</summary>
    public AccessPersonDoor? Get(long id) => _store.Query(
        """
        SELECT id, card_no, door_no, mode, updated_at_utc
        FROM access_person_doors WHERE id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增一筆對應；不合法或同卡同門重複丟 <see cref="ArgumentException"/>。</summary>
    public long Add(string cardNo, string? doorNo, string? mode)
    {
        var normalized = Validate(cardNo, doorNo, mode);
        EnsureUnique(normalized.CardNo, normalized.DoorNo, excludeId: 0);

        _store.Execute(
            """
            INSERT INTO access_person_doors (card_no, door_no, mode, updated_at_utc)
            VALUES ($c, $d, $m, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", normalized.CardNo);
                cmd.Parameters.AddWithValue("$d", normalized.DoorNo);
                cmd.Parameters.AddWithValue("$m", normalized.Mode);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新一筆對應；不存在回 <c>false</c>，不合法或同卡同門重複丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(long id, string cardNo, string? doorNo, string? mode)
    {
        var normalized = Validate(cardNo, doorNo, mode);
        if (Get(id) is null)
        {
            return false;
        }

        EnsureUnique(normalized.CardNo, normalized.DoorNo, excludeId: id);

        _store.Execute(
            """
            UPDATE access_person_doors
            SET card_no = $c, door_no = $d, mode = $m, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$c", normalized.CardNo);
                cmd.Parameters.AddWithValue("$d", normalized.DoorNo);
                cmd.Parameters.AddWithValue("$m", normalized.Mode);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return true;
    }

    /// <summary>刪除一筆對應；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_person_doors WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    /// <summary>
    /// 全部清除（對應 Pongee <c>DelPAM</c> 的資料層動作：<c>frmPerson</c> 的 <c>Delete from Person</c>）——
    /// 只清本機 DB，不送任何卡機命令。回傳刪掉幾筆。
    /// </summary>
    public int ClearAll()
    {
        var before = _store.Query(
            "SELECT COUNT(*) FROM access_person_doors;",
            static r => r.Read() ? r.GetInt32(0) : 0);
        if (before == 0)
        {
            return 0;
        }

        _store.Execute("DELETE FROM access_person_doors;");
        return before;
    }

    private static (string CardNo, string DoorNo, string Mode) Validate(string cardNo, string? doorNo, string? mode)
    {
        AccessPersonDoorRules.Validate(cardNo, doorNo, mode);
        return (
            AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號"),
            AccessLimits.CheckLength(doorNo, AccessPersonDoorRules.MaxDoorNoLength, "門區"),
            AccessPersonDoorRules.NormalizeMode(mode));
    }

    private void EnsureUnique(string cardNo, string doorNo, long excludeId)
    {
        var exists = _store.Query(
            "SELECT 1 FROM access_person_doors WHERE card_no = $c AND door_no = $d AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", cardNo);
                cmd.Parameters.AddWithValue("$d", doorNo);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (exists)
        {
            throw new ArgumentException($"卡號「{cardNo}」在門區「{doorNo}」已經有一筆對應。", nameof(cardNo));
        }
    }

    private static AccessPersonDoor Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.IsDBNull(4)
            ? null
            : DateTime.Parse(r.GetString(4), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
