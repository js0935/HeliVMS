using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 控制器模式設定（§332 門禁重設計）：進出模式、讀卡模式、密碼管制、樓層管制、卡號比對模式。
/// 只存與顯示；下發命令待實機封包確認（上傳端點回 pending-hardware）。
/// </summary>
public sealed record AccessDeviceModes(
    long DeviceId,
    string DirectionMode,
    string CardMode,
    bool PasswordControl,
    bool FloorControl,
    string CompareMode,
    DateTime? UpdatedAtUtc);

/// <summary>控制器模式欄位規則（§332）。</summary>
public static class AccessDeviceModesRules
{
    public const string DirectionCardInReaderExit = "card_in_reader_exit";
    public const string DirectionReaderInCardExit = "reader_in_card_exit";
    public const string DirectionBothIn = "both_in";

    public const string CardOnly = "card_only";
    public const string CardAndPassword = "card_and_password";

    public const string CompareDevice = "device";
    public const string CompareComputer = "computer";

    public static readonly IReadOnlyList<string> DirectionModes =
        [DirectionCardInReaderExit, DirectionReaderInCardExit, DirectionBothIn];

    public static readonly IReadOnlyList<string> CardModes = [CardOnly, CardAndPassword];

    public static readonly IReadOnlyList<string> CompareModes = [CompareDevice, CompareComputer];

    public static string NormalizeDirection(string? mode)
    {
        var value = (mode ?? string.Empty).Trim();
        if (!DirectionModes.Contains(value))
        {
            throw new ArgumentException("進出模式必須是 card_in_reader_exit／reader_in_card_exit／both_in。", nameof(mode));
        }

        return value;
    }

    public static string NormalizeCardMode(string? mode)
    {
        var value = (mode ?? string.Empty).Trim();
        if (!CardModes.Contains(value))
        {
            throw new ArgumentException("讀卡模式必須是 card_only 或 card_and_password。", nameof(mode));
        }

        return value;
    }

    public static string NormalizeCompareMode(string? mode)
    {
        var value = (mode ?? string.Empty).Trim();
        if (!CompareModes.Contains(value))
        {
            throw new ArgumentException("卡號比對模式必須是 device 或 computer。", nameof(mode));
        }

        return value;
    }
}

/// <summary>
/// 控制器模式倉儲（§332，schema v90）：<c>access_device_modes</c>。
/// 一台裝置一列；未設定時回預設值（不寫資料庫）。
/// </summary>
public sealed class AccessDeviceModesRepository
{
    private readonly SqliteStore _store;

    public AccessDeviceModesRepository(SqliteStore store) => _store = store;

    /// <summary>讀取模式；未設定回預設（device 比對、僅讀卡、卡機為 In／讀頭為 Exit、密碼與樓層不管制）。</summary>
    public AccessDeviceModes Get(long deviceId) => _store.Query(
        """
        SELECT device_id, direction_mode, card_mode, password_control, floor_control, compare_mode, updated_at_utc
        FROM access_device_modes WHERE device_id = $d;
        """,
        r => r.Read()
            ? new AccessDeviceModes(
                r.GetInt64(0),
                r.GetString(1),
                r.GetString(2),
                r.GetInt32(3) != 0,
                r.GetInt32(4) != 0,
                r.GetString(5),
                r.IsDBNull(6) ? null : SqliteStore.FromIso(r.GetString(6)))
            : new AccessDeviceModes(
                deviceId,
                AccessDeviceModesRules.DirectionCardInReaderExit,
                AccessDeviceModesRules.CardOnly,
                false,
                false,
                AccessDeviceModesRules.CompareDevice,
                null),
        cmd => cmd.Parameters.AddWithValue("$d", deviceId));

    /// <summary>設定模式；裝置不存在丟 <see cref="ArgumentException"/>。</summary>
    public AccessDeviceModes Set(
        long deviceId,
        string? directionMode,
        string? cardMode,
        bool passwordControl,
        bool floorControl,
        string? compareMode)
    {
        var direction = AccessDeviceModesRules.NormalizeDirection(directionMode);
        var card = AccessDeviceModesRules.NormalizeCardMode(cardMode);
        var compare = AccessDeviceModesRules.NormalizeCompareMode(compareMode);

        var exists = _store.Query(
            "SELECT COUNT(*) FROM access_devices WHERE id = $d;",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$d", deviceId)) > 0;
        if (!exists)
        {
            throw new ArgumentException($"找不到控制器 {deviceId}。", nameof(deviceId));
        }

        _store.Execute(
            """
            INSERT INTO access_device_modes
                (device_id, direction_mode, card_mode, password_control, floor_control, compare_mode, updated_at_utc)
            VALUES ($d, $dir, $card, $pwd, $floor, $cmp, $now)
            ON CONFLICT(device_id) DO UPDATE SET
                direction_mode = excluded.direction_mode,
                card_mode = excluded.card_mode,
                password_control = excluded.password_control,
                floor_control = excluded.floor_control,
                compare_mode = excluded.compare_mode,
                updated_at_utc = excluded.updated_at_utc;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$dir", direction);
                cmd.Parameters.AddWithValue("$card", card);
                cmd.Parameters.AddWithValue("$pwd", passwordControl ? 1 : 0);
                cmd.Parameters.AddWithValue("$floor", floorControl ? 1 : 0);
                cmd.Parameters.AddWithValue("$cmp", compare);
                cmd.Parameters.AddWithValue("$now", SqliteStore.Iso(DateTime.UtcNow));
            });

        return Get(deviceId);
    }
}
