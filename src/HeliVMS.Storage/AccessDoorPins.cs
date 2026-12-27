using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門密碼（§240）：對應 Pongee <c>DoorKey</c> 表的 <c>Pincode1..8</c>（第 8 碼由啟動時的
/// <c>alter table DoorKey add Pincode8 varchar(4)</c> 追加），一扇門最多 8 組、每組 4 位數字。
///
/// <para>
/// <b>本表目前只存與顯示</b>：<c>UploadPin</c>／<c>ClearPin</c> 的實機封包尚未逐位確認，
/// 所以這些值還不下發到卡機，也不參與門禁判定。等封包到位再接上下發。
/// </para>
/// <para>
/// 值域依 Pongee 訊息 1716（<c>frmDoorPin</c>）：「The pin code must be between 0001~9999」——
/// 未設定＝<c>null</c>，有設定就必須是 4 位數字且不能是 <c>0000</c>。
/// </para>
/// </summary>
public sealed record AccessDoorPins
{
    /// <summary>門密碼組數（<c>Pincode1..8</c>）。</summary>
    public const int PinCount = 8;

    /// <summary>每組位數（<c>varchar(4)</c>）。</summary>
    public const int PinLength = 4;

    public string? Pin1 { get; init; }

    public string? Pin2 { get; init; }

    public string? Pin3 { get; init; }

    public string? Pin4 { get; init; }

    public string? Pin5 { get; init; }

    public string? Pin6 { get; init; }

    public string? Pin7 { get; init; }

    public string? Pin8 { get; init; }

    /// <summary>最後儲存時間（UTC）。</summary>
    public DateTime? UpdatedUtc { get; init; }

    /// <summary>依序取出 8 組密碼（未設定為 <c>null</c>）。</summary>
    public IReadOnlyList<string?> Pins => [Pin1, Pin2, Pin3, Pin4, Pin5, Pin6, Pin7, Pin8];

    /// <summary>全部清除（8 組都是 <c>null</c>）。</summary>
    public bool IsEmpty => Pins.All(static p => p is null);

    /// <summary>已設定的組數。</summary>
    public int Count => Pins.Count(static p => p is not null);

    /// <summary>把 8 組密碼組成 <see cref="AccessDoorPins"/>（每組先正規化）。</summary>
    public static AccessDoorPins FromPins(IReadOnlyList<string?> pins)
    {
        ArgumentNullException.ThrowIfNull(pins);
        if (pins.Count != PinCount)
        {
            throw new ArgumentException($"門密碼必須剛好 {PinCount} 組。", nameof(pins));
        }

        return new AccessDoorPins
        {
            Pin1 = Normalize(pins[0]),
            Pin2 = Normalize(pins[1]),
            Pin3 = Normalize(pins[2]),
            Pin4 = Normalize(pins[3]),
            Pin5 = Normalize(pins[4]),
            Pin6 = Normalize(pins[5]),
            Pin7 = Normalize(pins[6]),
            Pin8 = Normalize(pins[7]),
        };
    }

    /// <summary>空白＝未設定；其餘去頭尾空白。</summary>
    public static string? Normalize(string? pin)
        => string.IsNullOrWhiteSpace(pin) ? null : pin.Trim();

    /// <summary>單組驗證：4 位數字且 0001–9999（Pongee 訊息 1716）。</summary>
    public static bool IsValidPin(string? pin)
    {
        if (pin is null || pin.Length != PinLength)
        {
            return false;
        }

        foreach (var ch in pin)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return pin != "0000";
    }

    /// <summary>驗證 8 組密碼；不合法時丟 <see cref="ArgumentException"/>（訊息直接給使用者看）。</summary>
    public void Validate()
    {
        for (var i = 0; i < PinCount; i++)
        {
            var pin = Pins[i];
            if (pin is not null && !IsValidPin(pin))
            {
                throw new ArgumentException($"門密碼第 {i + 1} 組必須是 0001–9999 的 4 位數字（留空＝未設定）。", nameof(Pins));
            }
        }
    }
}

/// <summary>
/// 門密碼倉儲（§240，SqliteStore v76）：一扇門一列（<c>access_door_pins</c>），
/// 沒存過時回預設值（全部未設定、不寫入）。只存與顯示，不下發。
/// </summary>
public sealed class AccessDoorPinsRepository
{
    private readonly SqliteStore _store;

    public AccessDoorPinsRepository(SqliteStore store) => _store = store;

    /// <summary>讀某扇門的門密碼；沒存過回全部未設定，門不存在回 <c>null</c>。</summary>
    public AccessDoorPins? Get(long doorId)
    {
        if (!DoorExists(doorId))
        {
            return null;
        }

        var rows = _store.Query(
            """
            SELECT pin1, pin2, pin3, pin4, pin5, pin6, pin7, pin8, updated_utc
            FROM access_door_pins
            WHERE door_id = $d;
            """,
            static r =>
            {
                var list = new List<AccessDoorPins>();
                while (r.Read())
                {
                    list.Add(Read(r));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$d", doorId));

        return rows.Count > 0 ? rows[0] : new AccessDoorPins();
    }

    /// <summary>儲存某扇門的門密碼（整列取代；先驗證）。門不存在回 <c>false</c>。</summary>
    public bool Save(long doorId, AccessDoorPins pins)
    {
        ArgumentNullException.ThrowIfNull(pins);
        pins.Validate();

        if (!DoorExists(doorId))
        {
            return false;
        }

        var now = DateTime.UtcNow;
        _store.Execute(
            """
            INSERT INTO access_door_pins (door_id, pin1, pin2, pin3, pin4, pin5, pin6, pin7, pin8, updated_utc)
            VALUES ($d, $p1, $p2, $p3, $p4, $p5, $p6, $p7, $p8, $now)
            ON CONFLICT(door_id) DO UPDATE SET
                pin1 = excluded.pin1,
                pin2 = excluded.pin2,
                pin3 = excluded.pin3,
                pin4 = excluded.pin4,
                pin5 = excluded.pin5,
                pin6 = excluded.pin6,
                pin7 = excluded.pin7,
                pin8 = excluded.pin8,
                updated_utc = excluded.updated_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", doorId);
                cmd.Parameters.AddWithValue("$p1", (object?)pins.Pin1 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p2", (object?)pins.Pin2 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p3", (object?)pins.Pin3 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p4", (object?)pins.Pin4 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p5", (object?)pins.Pin5 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p6", (object?)pins.Pin6 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p7", (object?)pins.Pin7 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$p8", (object?)pins.Pin8 ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$now", now.ToString("O"));
            });

        return true;
    }

    /// <summary>全部清除（對應 Pongee <c>ClearPin</c>）：刪掉該門的門密碼列。門不存在回 <c>false</c>。</summary>
    public bool Clear(long doorId)
    {
        if (!DoorExists(doorId))
        {
            return false;
        }

        _store.Execute(
            "DELETE FROM access_door_pins WHERE door_id = $d;",
            cmd => cmd.Parameters.AddWithValue("$d", doorId));
        return true;
    }

    private bool DoorExists(long doorId)
        => _store.Query(
            "SELECT 1 FROM access_doors WHERE id = $d;",
            static r => r.Read(),
            cmd => cmd.Parameters.AddWithValue("$d", doorId));

    private static AccessDoorPins Read(SqliteDataReader r) => new()
    {
        Pin1 = r.IsDBNull(0) ? null : r.GetString(0),
        Pin2 = r.IsDBNull(1) ? null : r.GetString(1),
        Pin3 = r.IsDBNull(2) ? null : r.GetString(2),
        Pin4 = r.IsDBNull(3) ? null : r.GetString(3),
        Pin5 = r.IsDBNull(4) ? null : r.GetString(4),
        Pin6 = r.IsDBNull(5) ? null : r.GetString(5),
        Pin7 = r.IsDBNull(6) ? null : r.GetString(6),
        Pin8 = r.IsDBNull(7) ? null : r.GetString(7),
        UpdatedUtc = r.IsDBNull(8) ? null : DateTime.Parse(r.GetString(8), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind),
    };
}
