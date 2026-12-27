using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 告警時區（§243）：對應 Pongee <c>AlarmTZ</c> 表（<c>TZno</c>／<c>tzData1</c>／<c>tzdata2</c>／<c>Duration</c>）
/// 與 <c>FrmAlarmTimer</c>（自動報時時區代號、持續時間）。
///
/// <para>
/// <b>本表目前只存與顯示</b>：<c>alarmtz</c> 上傳命令（<c>frmCtr</c>／<c>frmCtrProperty</c>）與
/// 卡機端的告警時區封包尚未確認，所以這些值還不下發、也不參與門禁判定。
/// </para>
/// <para>
/// <c>TZno</c> 依 Pongee 訊息 1575（<c>FrmAlarmTimer</c>）「The value must be 00~15.」限定 00–15；
/// <c>tzData1</c>／<c>tzData2</c> 是告警時段資料（SDK 未明寫格式，先當自由文字，上限 50 字）；
/// <c>Duration</c> 是持續時間（秒，0–65535）。
/// </para>
/// </summary>
public sealed record AccessAlarmTimezone(
    long Id,
    int TzNo,
    string TzData1,
    string TzData2,
    int Duration,
    DateTime? UpdatedAtUtc);

/// <summary>告警時區的欄位規則（§243）。</summary>
public static class AccessAlarmTimezoneRules
{
    public const int MinTzNo = 0;
    public const int MaxTzNo = 15;
    public const int MaxDataLength = 50;
    public const int MinDuration = 0;
    public const int MaxDuration = 65535;

    /// <summary>驗證時區代號、兩段時段資料與持續時間；不合法丟 <see cref="ArgumentException"/>。</summary>
    public static void Validate(int tzNo, string? tzData1, string? tzData2, int duration)
    {
        if (tzNo is < MinTzNo or > MaxTzNo)
        {
            throw new ArgumentOutOfRangeException(nameof(tzNo), tzNo, "時區代號必須在 00–15 之間。");
        }

        AccessLimits.CheckLength(tzData1, MaxDataLength, "告警時段 1");
        AccessLimits.CheckLength(tzData2, MaxDataLength, "告警時段 2");

        if (duration is < MinDuration or > MaxDuration)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "持續時間必須在 0–65535 秒之間。");
        }
    }
}

/// <summary>
/// 告警時區倉儲（§243，SqliteStore v79）：<c>access_alarm_timezones</c> 的 CRUD。
/// 同一個時區代號只能有一筆；只存與顯示，不下發。
/// </summary>
public sealed class AccessAlarmTimezoneRepository
{
    private readonly SqliteStore _store;

    public AccessAlarmTimezoneRepository(SqliteStore store) => _store = store;

    /// <summary>全部告警時區，依時區代號、再依 id 排序。</summary>
    public IReadOnlyList<AccessAlarmTimezone> List() => _store.Query(
        """
        SELECT id, tz_no, tz_data1, tz_data2, duration, updated_at_utc
        FROM access_alarm_timezones
        ORDER BY tz_no, id;
        """,
        static r =>
        {
            var list = new List<AccessAlarmTimezone>();
            while (r.Read())
            {
                list.Add(Read(r));
            }

            return list;
        });

    /// <summary>讀一筆告警時區；不存在回 <c>null</c>。</summary>
    public AccessAlarmTimezone? Get(long id) => _store.Query(
        """
        SELECT id, tz_no, tz_data1, tz_data2, duration, updated_at_utc
        FROM access_alarm_timezones WHERE id = $id;
        """,
        static r => r.Read() ? Read(r) : null,
        cmd => cmd.Parameters.AddWithValue("$id", id));

    /// <summary>新增一筆告警時區；不合法或時區代號重複丟 <see cref="ArgumentException"/>。</summary>
    public long Add(int tzNo, string? tzData1, string? tzData2, int duration)
    {
        AccessAlarmTimezoneRules.Validate(tzNo, tzData1, tzData2, duration);
        EnsureTzNoUnique(tzNo, excludeId: 0);

        _store.Execute(
            """
            INSERT INTO access_alarm_timezones (tz_no, tz_data1, tz_data2, duration, updated_at_utc)
            VALUES ($no, $d1, $d2, $dur, $now);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$no", tzNo);
                cmd.Parameters.AddWithValue("$d1", (tzData1 ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$d2", (tzData2 ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$dur", duration);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    /// <summary>更新一筆告警時區；不存在回 <c>false</c>，不合法或時區代號重複丟 <see cref="ArgumentException"/>。</summary>
    public bool Update(long id, int tzNo, string? tzData1, string? tzData2, int duration)
    {
        AccessAlarmTimezoneRules.Validate(tzNo, tzData1, tzData2, duration);
        if (Get(id) is null)
        {
            return false;
        }

        EnsureTzNoUnique(tzNo, excludeId: id);

        _store.Execute(
            """
            UPDATE access_alarm_timezones
            SET tz_no = $no, tz_data1 = $d1, tz_data2 = $d2, duration = $dur, updated_at_utc = $now
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$no", tzNo);
                cmd.Parameters.AddWithValue("$d1", (tzData1 ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$d2", (tzData2 ?? string.Empty).Trim());
                cmd.Parameters.AddWithValue("$dur", duration);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            });

        return true;
    }

    /// <summary>刪除一筆告警時區；不存在回 <c>false</c>。</summary>
    public bool Delete(long id)
    {
        if (Get(id) is null)
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_alarm_timezones WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));
        return true;
    }

    private void EnsureTzNoUnique(int tzNo, long excludeId)
    {
        var exists = _store.Query(
            "SELECT 1 FROM access_alarm_timezones WHERE tz_no = $no AND id <> $id;",
            static r => r.Read(),
            cmd =>
            {
                cmd.Parameters.AddWithValue("$no", tzNo);
                cmd.Parameters.AddWithValue("$id", excludeId);
            });
        if (exists)
        {
            throw new ArgumentException($"時區代號 {tzNo:00} 已經有一筆告警時區。", nameof(tzNo));
        }
    }

    private static AccessAlarmTimezone Read(SqliteDataReader r) => new(
        r.GetInt64(0),
        r.GetInt32(1),
        r.GetString(2),
        r.GetString(3),
        r.GetInt32(4),
        r.IsDBNull(5)
            ? null
            : DateTime.Parse(r.GetString(5), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind));
}
