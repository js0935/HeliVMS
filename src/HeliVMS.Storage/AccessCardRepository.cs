using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門禁卡號名冊（§94，SqliteStore v59）：電腦端比對用的白名單。
/// <c>ValidFromUtc</c>／<c>ValidToUtc</c> 為 null 表示該端不設限（比對有效日期時才用到）。
/// </summary>
public sealed record AccessCard(
    long Id,
    string CardNo,
    string Name,
    DateTime? ValidFromUtc,
    DateTime? ValidToUtc,
    bool Enabled);

/// <summary>門禁卡號倉儲（§94，SqliteStore v59）：Add／Get／FindByCardNo／List／Update／Delete。</summary>
public sealed class AccessCardRepository
{
    private readonly SqliteStore _store;

    public AccessCardRepository(SqliteStore store) => _store = store;

    public long Add(
        string cardNo,
        string name = "",
        DateTime? validFromUtc = null,
        DateTime? validToUtc = null,
        bool enabled = true)
    {
        var normalized = Validate(cardNo, validFromUtc, validToUtc);
        _store.Execute(
            """
            INSERT INTO access_cards (card_no, name, valid_from, valid_to, enabled)
            VALUES ($c, $n, $f, $t, $e);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", normalized);
                cmd.Parameters.AddWithValue("$n", AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "姓名"));
                cmd.Parameters.AddWithValue("$f", (object?)ToIso(validFromUtc) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", (object?)ToIso(validToUtc) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public AccessCard? Get(long id) =>
        _store.Query(
            """
            SELECT id, card_no, name, valid_from, valid_to, enabled
            FROM access_cards WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public AccessCard? FindByCardNo(string cardNo)
    {
        if (string.IsNullOrWhiteSpace(cardNo))
        {
            return null;
        }

        return _store.Query(
            """
            SELECT id, card_no, name, valid_from, valid_to, enabled
            FROM access_cards WHERE card_no = $c;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$c", cardNo.Trim()));
    }

    public IReadOnlyList<AccessCard> List() =>
        _store.Query(
            """
            SELECT id, card_no, name, valid_from, valid_to, enabled
            FROM access_cards ORDER BY card_no;
            """,
            static r =>
            {
                var rows = new List<AccessCard>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    public void Update(
        long id,
        string cardNo,
        string name = "",
        DateTime? validFromUtc = null,
        DateTime? validToUtc = null,
        bool enabled = true)
    {
        var normalized = Validate(cardNo, validFromUtc, validToUtc);
        _store.Execute(
            """
            UPDATE access_cards
            SET card_no = $c, name = $n, valid_from = $f, valid_to = $t, enabled = $e
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$c", normalized);
                cmd.Parameters.AddWithValue("$n", AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "姓名"));
                cmd.Parameters.AddWithValue("$f", (object?)ToIso(validFromUtc) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", (object?)ToIso(validToUtc) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
            });
    }

    public void Delete(long id) =>
        _store.Execute("DELETE FROM access_cards WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    private static string Validate(string cardNo, DateTime? validFromUtc, DateTime? validToUtc)
    {
        if (string.IsNullOrWhiteSpace(cardNo))
        {
            throw new ArgumentException("卡號不能是空白。", nameof(cardNo));
        }

        if (validFromUtc is { } from && validToUtc is { } to && to < from)
        {
            throw new ArgumentException("有效迄日不能早於有效起日。", nameof(validToUtc));
        }

        return AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
    }

    private static string? ToIso(DateTime? value) => value is { } v ? SqliteStore.Iso(v) : null;

    private static AccessCard Read(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.IsDBNull(3) ? null : SqliteStore.FromIso(r.GetString(3)),
            r.IsDBNull(4) ? null : SqliteStore.FromIso(r.GetString(4)),
            r.GetInt32(5) != 0);
}
