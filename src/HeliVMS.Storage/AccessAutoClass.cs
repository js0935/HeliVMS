using HeliVMS.Shared;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 自動班別（§249）：對應 Pongee <c>frmAutoClass</c>（<c>Label1</c> 勤務代碼、<c>lblstime</c>／<c>lbletime</c>
/// 起始／結束時間、<c>lblw1</c>..<c>lblw7</c> 週一..週日）與 <c>frmCtr</c> 的 <c>AutoClass</c> 上傳命令；
/// 對應檔案格式為 <c>AutoClass.txt</c> 的每一行：<c>代碼,起始HHmm,結束HHmm,星期7位,啟用</c>
/// （SDK 範例：<c>11,0800,1200,0000000,1</c>）。
///
/// <para>
/// <b>本表目前只存與顯示</b>：<c>AutoClass</c> 上傳命令與檔案寫入的實機流程尚未確認，
/// 所以這些班別還不下發、也不參與門禁判定；<see cref="AccessAutoClassRules.FormatLine"/> 只拿來顯示。
/// </para>
/// </summary>
public sealed record AccessAutoClass(
    long Id,
    string ClassCode,
    string StartTime,
    string EndTime,
    int WeekdayMask,
    bool Enabled,
    DateTime? UpdatedAtUtc);

/// <summary>自動班別的欄位規則（§249）。</summary>
public static class AccessAutoClassRules
{
    public const int MaxCodeLength = 16;

    /// <summary>週一到週日的位元（bit0＝週一 … bit6＝週日，ISO 順序）。</summary>
    public const int WeekdaysMask = 0x7F;

    /// <summary>把時間正規化成 <c>HH:mm</c>；格式不對丟 <see cref="ArgumentException"/>。</summary>
    public static string NormalizeTime(string? text, string fieldName)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length != 5 || value[2] != ':'
            || !char.IsAsciiDigit(value[0]) || !char.IsAsciiDigit(value[1])
            || !char.IsAsciiDigit(value[3]) || !char.IsAsciiDigit(value[4]))
        {
            throw new ArgumentException($"{fieldName}必須是 HH:mm 格式（例：08:00）。", fieldName);
        }

        var hour = (value[0] - '0') * 10 + (value[1] - '0');
        var minute = (value[3] - '0') * 10 + (value[4] - '0');
        if (hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            throw new ArgumentException($"{fieldName}必須在 00:00–23:59 之間。", fieldName);
        }

        return value;
    }

    /// <summary>驗證勤務代碼、起迄時間與星期遮罩；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void Validate(string? classCode, string? startTime, string? endTime, int weekdayMask)
    {
        var code = AccessLimits.CheckLength(classCode, MaxCodeLength, "勤務代碼");
        if (code.Length == 0)
        {
            throw new ArgumentException("勤務代碼不能是空白。", nameof(classCode));
        }

        _ = NormalizeTime(startTime, "起始時間");
        _ = NormalizeTime(endTime, "結束時間");

        if (weekdayMask is < 1 or > WeekdaysMask)
        {
            throw new ArgumentOutOfRangeException(nameof(weekdayMask), weekdayMask, "使用星期別必須至少選一天（遮罩 1–127）。");
        }
    }

    /// <summary>
    /// 顯示用的 Pongee <c>AutoClass.txt</c> 行（只顯示、不寫檔）：
    /// <c>代碼,起始HHmm,結束HHmm,星期7位(週一..週日),啟用(1/0)</c>。
    /// </summary>
    public static string FormatLine(string classCode, string startTime, string endTime, int weekdayMask, bool enabled)
    {
        var startHmm = startTime.Replace(":", string.Empty, StringComparison.Ordinal);
        var endHmm = endTime.Replace(":", string.Empty, StringComparison.Ordinal);
        var days = new char[7];
        for (var i = 0; i < 7; i++)
        {
            days[i] = (weekdayMask & (1 << i)) != 0 ? '1' : '0';
        }

        return $"{classCode},{startHmm},{endHmm},{new string(days)},{(enabled ? 1 : 0)}";
    }

    /// <summary>中文星期呈現（與門禁時段同一套說法）。</summary>
    public static string WeekdayTextZh(int weekdayMask)
        => WeekdayMask.TextZh(weekdayMask & WeekdaysMask, WeekdayBitOrder.MondayFirstIso);
}

/// <summary>
/// 自動班別倉儲（§249，SqliteStore v83）：<c>access_auto_classes</c> 的 CRUD。
/// 勤務代碼唯一；只存與顯示，不下發。
/// </summary>
public sealed class AccessAutoClassRepository
{
    private readonly SqliteStore _store;

    public AccessAutoClassRepository(SqliteStore store) => _store = store;

    /// <summary>全部班別，依勤務代碼、再依 id 排序。</summary>
    public IReadOnlyList<AccessAutoClass> List() => _store.Query(
        """
        SELECT id, class_code, start_time, end_time, weekday_mask, enabled, updated_at_utc
        FROM access_auto_classes
        ORDER BY class_code, id;
        """,
        static r =>
        {
            var list = new List<AccessAutoClass>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一筆班別；不存在回 <c>null</c>。</summary>
    public AccessAutoClass? Get(long id) => _store.Query(
        """
        SELECT id, class_code, start_time, end_time, weekday_mask, enabled, updated_at_utc
        FROM access_auto_classes WHERE id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增班別；不合法或勤務代碼重複丟 <see cref="ArgumentException"/>。</summary>
    public long Add(string classCode, string startTime, string endTime, int weekdayMask, bool enabled = true)
    {
        var normalized = Validate(classCode, startTime, endTime, weekdayMask);
        EnsureCodeUnique(normalized.Code, excludeId: 0);

        _store.Execute(
            """
            INSERT INTO access_auto_classes (class_code, start_time, end_time, weekday_mask, enabled, updated_at_utc)
            VALUES ($c, $s, $e, $w, $en, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", normalized.Code);
                cmd.Parameters.AddWithValue("$s", normalized.Start);
                cmd.Parameters.AddWithValue("$e", normalized.End);
                cmd.Parameters.AddWithValue("$w", weekdayMask);
                cmd.Parameters.AddWithValue("$en", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新班別；不存在回 <c>false</c>，不合法或代碼重複丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(long id, string classCode, string startTime, string endTime, int weekdayMask, bool enabled)
    {
        var normalized = Validate(classCode, startTime, endTime, weekdayMask);
        if (Get(id) is null)
        {
            return false;
        }

        EnsureCodeUnique(normalized.Code, excludeId: id);

        _store.Execute(
            """
            UPDATE access_auto_classes
            SET class_code = $c, start_time = $s, end_time = $e, weekday_mask = $w, enabled = $en, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$c", normalized.Code);
                cmd.Parameters.AddWithValue("$s", normalized.Start);
                cmd.Parameters.AddWithValue("$e", normalized.End);
                cmd.Parameters.AddWithValue("$w", weekdayMask);
                cmd.Parameters.AddWithValue("$en", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return true;
    }

    /// <summary>刪除班別；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_auto_classes WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private static (string Code, string Start, string End) Validate(
        string? classCode,
        string? startTime,
        string? endTime,
        int weekdayMask)
    {
        AccessAutoClassRules.Validate(classCode, startTime, endTime, weekdayMask);
        return (
            AccessLimits.CheckLength(classCode, AccessAutoClassRules.MaxCodeLength, "勤務代碼"),
            AccessAutoClassRules.NormalizeTime(startTime, "起始時間"),
            AccessAutoClassRules.NormalizeTime(endTime, "結束時間"));
    }

    private void EnsureCodeUnique(string code, long excludeId)
    {
        var exists = _store.Query(
            "SELECT 1 FROM access_auto_classes WHERE class_code = $c AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", code);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (exists)
        {
            throw new ArgumentException($"勤務代碼「{code}」已經有一筆班別。", nameof(code));
        }
    }

    private static AccessAutoClass Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetInt32(4),
        r.GetInt32(5) != 0,
        r.IsDBNull(6)
            ? null
            : DateTime.Parse(r.GetString(6), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
