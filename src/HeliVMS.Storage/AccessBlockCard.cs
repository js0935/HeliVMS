using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 區段卡號（§245）：對應 Pongee 的「block mode」卡號區段——起卡號（Lang 1347 Start Card No.）、
/// 迄卡號（Lang 1348 End Card No.）、加卡（1346 Add Card No. in block mode）／刪卡
/// （1356 Delete Card No. in block mode），下發命令是 <c>BlockID</c>／<c>SetBlockCardNo</c>。
///
/// <para>
/// <b>本表目前只存與顯示</b>：<c>BlockID</c>／<c>SetBlockCardNo</c> 的實機封包尚未確認，
/// 所以這些區段還不下發到卡機、也不參與門禁判定。
/// </para>
/// <para>
/// 卡號可比對時（兩端都是十進位數字）會檢查起 ≤ 迄，且區段卡數不得超過 32,000
/// （Pongee 訊息 1712「More than 32,000 card numbers !!」）。
/// </para>
/// </summary>
public sealed record AccessBlockCard(
    long Id,
    string StartCard,
    string EndCard,
    bool Enabled,
    DateTime? UpdatedAtUtc);

/// <summary>區段卡號的欄位規則（§245）。</summary>
public static class AccessBlockCardRules
{
    /// <summary>單一區段最多卡數（Pongee 訊息 1712）。</summary>
    public const int MaxCardsPerBlock = 32000;

    /// <summary>
    /// 區段卡數：兩端都是十進位數字時回 <c>迄 − 起 + 1</c>；否則回 <c>null</c>（無法計算）。
    /// </summary>
    public static int? CardCount(string? startCard, string? endCard)
    {
        if (!TryParseDecimal(startCard, out var start) || !TryParseDecimal(endCard, out var end))
        {
            return null;
        }

        if (end < start)
        {
            return null;
        }

        var span = end - start + 1;
        return span > int.MaxValue ? int.MaxValue : (int)span;
    }

    /// <summary>驗證起迄卡號；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void Validate(string? startCard, string? endCard)
    {
        var start = AccessLimits.CheckLength(startCard, AccessLimits.MaxCardNoLength, "起卡號");
        var end = AccessLimits.CheckLength(endCard, AccessLimits.MaxCardNoLength, "迄卡號");
        if (start.Length == 0)
        {
            throw new ArgumentException("起卡號不能是空白。", nameof(startCard));
        }

        if (end.Length == 0)
        {
            throw new ArgumentException("迄卡號不能是空白。", nameof(endCard));
        }

        if (TryParseDecimal(start, out var startNumber) && TryParseDecimal(end, out var endNumber))
        {
            if (startNumber > endNumber)
            {
                throw new ArgumentException("起卡號不可大於迄卡號。", nameof(startCard));
            }

            if (endNumber - startNumber + 1 > MaxCardsPerBlock)
            {
                throw new ArgumentException($"區段卡數不可超過 {MaxCardsPerBlock} 張（Pongee 上限）。", nameof(endCard));
            }
        }
    }

    private static bool TryParseDecimal(string? text, out ulong number)
        => ulong.TryParse(
            (text ?? string.Empty).Trim(),
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out number);
}

/// <summary>
/// 區段卡號倉儲（§245，SqliteStore v81）：<c>access_block_cards</c> 的 CRUD。
/// 同一個起迄組合只能有一筆；只存與顯示，不下發。
/// </summary>
public sealed class AccessBlockCardRepository
{
    private readonly SqliteStore _store;

    public AccessBlockCardRepository(SqliteStore store) => _store = store;

    /// <summary>全部區段，依起卡號、再依 id 排序。</summary>
    public IReadOnlyList<AccessBlockCard> List() => _store.Query(
        """
        SELECT id, start_card, end_card, enabled, updated_at_utc
        FROM access_block_cards
        ORDER BY start_card, id;
        """,
        static r =>
        {
            var list = new List<AccessBlockCard>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一筆區段；不存在回 <c>null</c>。</summary>
    public AccessBlockCard? Get(long id) => _store.Query(
        """
        SELECT id, start_card, end_card, enabled, updated_at_utc
        FROM access_block_cards WHERE id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增一筆區段（加卡）；不合法或起迄重複丟 <see cref="ArgumentException"/>。</summary>
    public long Add(string? startCard, string? endCard, bool enabled = true)
    {
        var normalized = Validate(startCard, endCard);
        EnsureUnique(normalized.StartCard, normalized.EndCard, excludeId: 0);

        _store.Execute(
            """
            INSERT INTO access_block_cards (start_card, end_card, enabled, updated_at_utc)
            VALUES ($s, $e, $en, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", normalized.StartCard);
                cmd.Parameters.AddWithValue("$e", normalized.EndCard);
                cmd.Parameters.AddWithValue("$en", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新一筆區段；不存在回 <c>false</c>，不合法或起迄重複丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(long id, string? startCard, string? endCard, bool enabled)
    {
        var normalized = Validate(startCard, endCard);
        if (Get(id) is null)
        {
            return false;
        }

        EnsureUnique(normalized.StartCard, normalized.EndCard, excludeId: id);

        _store.Execute(
            """
            UPDATE access_block_cards
            SET start_card = $s, end_card = $e, enabled = $en, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$s", normalized.StartCard);
                cmd.Parameters.AddWithValue("$e", normalized.EndCard);
                cmd.Parameters.AddWithValue("$en", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return true;
    }

    /// <summary>刪除一筆區段（刪卡）；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_block_cards WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private static (string StartCard, string EndCard) Validate(string? startCard, string? endCard)
    {
        AccessBlockCardRules.Validate(startCard, endCard);
        return (
            AccessLimits.CheckLength(startCard, AccessLimits.MaxCardNoLength, "起卡號"),
            AccessLimits.CheckLength(endCard, AccessLimits.MaxCardNoLength, "迄卡號"));
    }

    private void EnsureUnique(string startCard, string endCard, long excludeId)
    {
        var exists = _store.Query(
            "SELECT 1 FROM access_block_cards WHERE start_card = $s AND end_card = $e AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", startCard);
                cmd.Parameters.AddWithValue("$e", endCard);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (exists)
        {
            throw new ArgumentException($"區段 {startCard}–{endCard} 已經存在。", nameof(startCard));
        }
    }

    private static AccessBlockCard Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetInt32(3) != 0,
        r.IsDBNull(4)
            ? null
            : DateTime.Parse(r.GetString(4), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
