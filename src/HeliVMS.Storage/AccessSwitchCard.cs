using HeliVMS.Shared;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 定時切換讀卡模式（§241）：對應 Pongee <c>SwitchCard</c> 表
/// （<c>ttime</c> 切換時間 HHmm、<c>CardMode</c> 刷卡模式、<c>Weekday</c> 使用星期別含國定假日，
/// 見 <c>frmSwitchCard</c>）。
///
/// <para>
/// <b>本表目前只存與顯示</b>：自動切換讀卡模式的實機封包（<c>F4=3803</c> 與下發流程）尚未確認，
/// 所以這些排程還不下發到卡機、也不參與門禁判定。等封包到位再接上下發。
/// </para>
/// <para>
/// <c>CardMode</c> 在 Pongee 是 <c>varchar(50)</c> 自由字串，實機填入的字樣尚未由封包確認，
/// 這裡先沿用 <see cref="AccessReaderParams.OpenModes"/> 的同一組代碼（僅讀卡／讀卡加密碼／
/// 讀卡或個人密碼／純按密碼），之後對到實機字串只要改這一份清單。
/// </para>
/// <para>
/// <c>Weekday</c> 是 <c>varchar(8)</c>：7 個星期幾＋國定假日。這裡存成 8 位遮罩
/// （bit0＝週一 … bit6＝週日＝ISO 順序、bit7＝國定假日），沿用門禁時段的位元順序，
/// 避免與錄影排程的「週日開頭」混用（見 <see cref="WeekdayBitOrder"/>）。
/// </para>
/// </summary>
public sealed record AccessSwitchCard(
    long Id,
    string SwitchTime,
    string CardMode,
    int WeekdayMask,
    bool Enabled,
    DateTime? UpdatedAtUtc);

/// <summary>定時切換讀卡模式的欄位規則（§241）：時間 HH:mm、模式清單、星期遮罩 1–255。</summary>
public static class AccessSwitchCardRules
{
    /// <summary>國定假日的位元（bit7）。</summary>
    public const int HolidayBit = 1 << 7;

    /// <summary>週一到週日的位元（bit0–bit6）。</summary>
    public const int WeekdaysMask = 0x7F;

    /// <summary>遮罩上限（8 位全開）。</summary>
    public const int MaxMask = 0xFF;

    /// <summary>刷卡模式清單（暫用與 <c>OpCard</c> 同一組代碼，待實機字串確認）。</summary>
    public static readonly string[] CardModes = AccessReaderParams.OpenModes;

    /// <summary>遮罩有沒有含國定假日。</summary>
    public static bool HasHoliday(int mask) => (mask & HolidayBit) != 0;

    /// <summary>把切換時間正規化成 <c>HH:mm</c>；格式不對丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeTime(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length != 5 || value[2] != ':'
            || !char.IsAsciiDigit(value[0]) || !char.IsAsciiDigit(value[1])
            || !char.IsAsciiDigit(value[3]) || !char.IsAsciiDigit(value[4]))
        {
            throw new ArgumentException("切換時間必須是 HH:mm 格式（例：07:30）。", nameof(text));
        }

        var hour = (value[0] - '0') * 10 + (value[1] - '0');
        var minute = (value[3] - '0') * 10 + (value[4] - '0');
        if (hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            throw new ArgumentException("切換時間必須在 00:00–23:59 之間。", nameof(text));
        }

        return value;
    }

    /// <summary>把遮罩唸成中文（週一～週五＋國定假日）；給 API 與 UI 共用同一份說法。</summary>
    public static string WeekdayTextZh(int mask)
    {
        var weekdays = mask & WeekdaysMask;
        var text = weekdays == 0
            ? "未選星期"
            : WeekdayMask.TextZh(weekdays, WeekdayBitOrder.MondayFirstIso);
        return HasHoliday(mask) ? $"{text}＋國定假日" : text;
    }

    /// <summary>驗證時間、模式與星期遮罩；不合法丟 <see cref="ArgumentException"/>（訊息直接給使用者看）。</summary>
    public static void Validate(string switchTime, string cardMode, int weekdayMask)
    {
        _ = NormalizeTime(switchTime);

        if (!CardModes.Contains(cardMode, StringComparer.Ordinal))
        {
            throw new ArgumentException($"刷卡模式必須是 {string.Join("／", CardModes)} 之一。", nameof(cardMode));
        }

        if (weekdayMask is < 1 or > MaxMask)
        {
            throw new ArgumentOutOfRangeException(nameof(weekdayMask), weekdayMask, "使用星期別必須至少選一天（遮罩 1–255）。");
        }
    }
}

/// <summary>
/// 定時切換讀卡模式倉儲（§241，SqliteStore v77）：<c>access_switch_cards</c> 的 CRUD。
/// 同一個切換時間只能有一筆（避免同一分鐘兩套模式互搶）；只存與顯示，不下發。
/// </summary>
public sealed class AccessSwitchCardRepository
{
    private readonly SqliteStore _store;

    public AccessSwitchCardRepository(SqliteStore store) => _store = store;

    /// <summary>全部排程，依切換時間、再依 id 排序。</summary>
    public IReadOnlyList<AccessSwitchCard> List() => _store.Query(
        """
        SELECT id, switch_time, card_mode, weekday_mask, enabled, updated_at_utc
        FROM access_switch_cards
        ORDER BY switch_time, id;
        """,
        static r =>
        {
            var list = new List<AccessSwitchCard>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一筆排程；不存在回 <c>null</c>。</summary>
    public AccessSwitchCard? Get(long id) => _store.Query(
        """
        SELECT id, switch_time, card_mode, weekday_mask, enabled, updated_at_utc
        FROM access_switch_cards WHERE id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增一筆排程；不合法或時間重複丟 <see cref="ArgumentException"/>。</summary>
    public long Add(string switchTime, string cardMode, int weekdayMask, bool enabled = true)
    {
        var time = AccessSwitchCardRules.NormalizeTime(switchTime);
        AccessSwitchCardRules.Validate(time, cardMode, weekdayMask);
        EnsureTimeUnique(time, excludeId: 0);

        _store.Execute(
            """
            INSERT INTO access_switch_cards (switch_time, card_mode, weekday_mask, enabled, updated_at_utc)
            VALUES ($t, $m, $w, $e, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$t", time);
                cmd.Parameters.AddWithValue("$m", cardMode);
                cmd.Parameters.AddWithValue("$w", weekdayMask);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新一筆排程；不存在回 <c>false</c>，不合法或時間重複丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(long id, string switchTime, string cardMode, int weekdayMask, bool enabled)
    {
        var time = AccessSwitchCardRules.NormalizeTime(switchTime);
        AccessSwitchCardRules.Validate(time, cardMode, weekdayMask);
        if (Get(id) is null)
        {
            return false;
        }

        EnsureTimeUnique(time, excludeId: id);

        _store.Execute(
            """
            UPDATE access_switch_cards
            SET switch_time = $t, card_mode = $m, weekday_mask = $w, enabled = $e, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$t", time);
                cmd.Parameters.AddWithValue("$m", cardMode);
                cmd.Parameters.AddWithValue("$w", weekdayMask);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return true;
    }

    /// <summary>刪除一筆排程；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_switch_cards WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private void EnsureTimeUnique(string time, long excludeId)
    {
        var exists = _store.Query(
            "SELECT 1 FROM access_switch_cards WHERE switch_time = $t AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$t", time);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (exists)
        {
            throw new ArgumentException($"切換時間 {time} 已經有一筆排程。", nameof(time));
        }
    }

    private static AccessSwitchCard Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetInt32(3),
        r.GetInt32(4) != 0,
        r.IsDBNull(5)
            ? null
            : DateTime.Parse(r.GetString(5), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
