using System.Globalization;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 反脅迫／脅迫碼（§280）：每張卡最多一組脅迫碼（4–8 位數字）。刷卡時若帶入的密碼等於該卡的
/// 啟用中脅迫碼，判定結果維持原樣（照常放行、不顯示錯誤），但系統靜默寫一筆 <c>access_coercion</c>
/// 事件中心事件。只存本機 DB、不下發。
/// </summary>
public sealed record AccessDuressCode(
    long Id,
    string CardNo,
    string DuressCode,
    bool Enabled,
    DateTime? UpdatedAtUtc);

/// <summary>脅迫碼的欄位規則與判定純函式（§280）。</summary>
public static class AccessCoercionRules
{
    public const int MinCodeLength = 4;
    public const int MaxCodeLength = 8;

    /// <summary>正規化脅迫碼（4–8 位數字、不可空白）；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeCode(string? code)
    {
        var value = (code ?? string.Empty).Trim();
        if (value.Length is < MinCodeLength or > MaxCodeLength)
        {
            throw new ArgumentException($"脅迫碼必須是 {MinCodeLength}–{MaxCodeLength} 位數字。", nameof(code));
        }

        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
            {
                throw new ArgumentException($"脅迫碼必須是 {MinCodeLength}–{MaxCodeLength} 位數字。", nameof(code));
            }
        }

        return value;
    }

    /// <summary>正規化卡號（去空白、驗長度、不可空白）；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeCardNo(string? cardNo)
    {
        var normalized = AccessLimits.CheckLength(cardNo, AccessLimits.MaxCardNoLength, "卡號");
        if (normalized.Length == 0)
        {
            throw new ArgumentException("卡號不能是空白。", nameof(cardNo));
        }

        return normalized;
    }

    /// <summary>
    /// 判定純函式：這張卡帶入的密碼是不是啟用中的脅迫碼（卡號不分大小寫、密碼完全相符）。
    /// </summary>
    public static bool IsDuressCode(IEnumerable<AccessDuressCode> entries, string? cardNo, string? code)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var card = (cardNo ?? string.Empty).Trim();
        var value = (code ?? string.Empty).Trim();
        if (card.Length == 0 || value.Length == 0)
        {
            return false;
        }

        return entries.Any(e =>
            e.Enabled
            && string.Equals(e.CardNo, card, StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.DuressCode, value, StringComparison.Ordinal));
    }
}

/// <summary>脅迫碼倉儲（§280，SqliteStore v86）：<c>access_duress_codes</c> 的 CRUD（同卡唯一）。</summary>
public sealed class AccessDuressCodeRepository
{
    private readonly SqliteStore _store;

    public AccessDuressCodeRepository(SqliteStore store) => _store = store;

    /// <summary>全部脅迫碼，依卡號排序。</summary>
    public IReadOnlyList<AccessDuressCode> List() => _store.Query(
        """
        SELECT id, card_no, duress_code, enabled, updated_at_utc
        FROM access_duress_codes
        ORDER BY card_no, id;
        """,
        static r =>
        {
            var list = new List<AccessDuressCode>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>某張卡的脅迫碼；沒有回 <c>null</c>。</summary>
    public AccessDuressCode? GetByCard(string? cardNo)
    {
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return null;
        }

        return _store.Query(
            """
            SELECT id, card_no, duress_code, enabled, updated_at_utc
            FROM access_duress_codes
            WHERE card_no = $c COLLATE NOCASE
            LIMIT 1;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$c", card));
    }

    /// <summary>新增或更新一張卡的脅迫碼（同卡 upsert）；不合法丟 <see cref="ArgumentException"/>，回傳列 id。</summary>
    public long Set(string? cardNo, string? code, bool enabled = true)
    {
        var card = AccessCoercionRules.NormalizeCardNo(cardNo);
        var normalized = AccessCoercionRules.NormalizeCode(code);
        _store.Execute(
            """
            INSERT INTO access_duress_codes (card_no, duress_code, enabled, updated_at_utc)
            VALUES ($c, $d, $e, $now)
            ON CONFLICT(card_no) DO UPDATE SET duress_code = $d, enabled = $e, updated_at_utc = $now;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", card);
                cmd.Parameters.AddWithValue("$d", normalized);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });
        return _store.Query(
            "SELECT id FROM access_duress_codes WHERE card_no = $c COLLATE NOCASE;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$c", card));
    }

    /// <summary>刪除一張卡的脅迫碼；不存在回 <c>false</c>。</summary>
    public bool Delete(string? cardNo)
    {
        var card = (cardNo ?? string.Empty).Trim();
        if (card.Length == 0)
        {
            return false;
        }

        var before = _store.Query(
            "SELECT COUNT(*) FROM access_duress_codes WHERE card_no = $c COLLATE NOCASE;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$c", card));
        if (before == 0)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_duress_codes WHERE card_no = $c COLLATE NOCASE;",
            cmd => cmd.Parameters.AddWithValue("$c", card));
        return true;
    }

    private static AccessDuressCode Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetInt32(3) != 0,
        r.IsDBNull(4)
            ? null
            : DateTime.Parse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}
