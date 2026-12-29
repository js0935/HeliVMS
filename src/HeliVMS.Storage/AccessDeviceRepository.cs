using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門禁連線（§83）：一條連線（PC-T100 是 RS-485 轉 TCP/IP 介面，走 TCP 4001／4002；或 COM 序列埠）＋一組匯流排上的門／讀卡機位址（00–99）。
/// 與 <c>io_devices</c> 分開：接點模型是 DI/DO bit，Pongee 是一問一答的記錄流，混在一起會讓
/// IO 路由與設定視窗都要認得第三種硬體。
/// </summary>
public sealed record AccessDevice(
    long Id,
    string Name,
    string Protocol,
    string Host,
    int Port,
    int PollMs,
    int TimeoutMs,
    bool Enabled,
    string Transport = AccessDeviceRepository.TransportTcp,
    string? SerialPort = null,
    int BaudRate = AccessDeviceRepository.DefaultBaudRate,
    int DataBits = AccessDeviceRepository.DefaultDataBits,
    string Parity = AccessDeviceRepository.DefaultParity,
    int StopBits = AccessDeviceRepository.DefaultStopBits,
    string InterfaceMode = AccessDeviceRepository.InterfaceRs232,
    int StationAddress = 0);

/// <summary>
/// 門禁的門（§83）：<c>Address</c> 是卡機位址（<c>F4=88aa</c>，00–99），
/// <c>DefaultDirection</c> 是卡機回應沒給方向時採用的 In／Out。
/// </summary>
public sealed record AccessDoor(
    long Id,
    long DeviceId,
    int Address,
    string Name,
    string DefaultDirection,
    bool Enabled,
    bool CompareCard = false,
    bool CompareTimezone = false,
    bool CompareValidity = false,
    long? TimeGroupId = null,
    long? FreeAccessGroupId = null,
    int OpenSeconds = AccessDoorRepository.DefaultOpenSeconds,
    int? CameraChannelId = null,
    int ClockOffsetSeconds = 0,
    DateTime? LastTimeSyncUtc = null,
    long? AutoOpenGroupId = null,
    DateTime? AutoOpenLastSlotUtc = null,
    string AntiPassbackMode = "off",
    int RepeatCardSeconds = 0);

/// <summary>門禁控制器倉儲（§83，SqliteStore v58；§239 追加序列埠參數）。</summary>
public sealed class AccessDeviceRepository
{
    /// <summary>傳輸方式：TCP（經 PC-T100 轉接，預設）或序列埠（COM）。</summary>
    public const string TransportTcp = "tcp";

    /// <summary>傳輸方式：序列埠（COM）。</summary>
    public const string TransportSerial = "serial";

    /// <summary>介面：RS-232（點對點）。</summary>
    public const string InterfaceRs232 = "rs232";

    /// <summary>介面：RS-422（經 PCP832-X 開通道）。</summary>
    public const string InterfaceRs422 = "rs422";

    /// <summary>介面：RS-485（半雙工）。</summary>
    public const string InterfaceRs485 = "rs485";

    /// <summary>出廠鮑率（SDK §8：<c>F4=9901</c> 為 4800）。</summary>
    public const int DefaultBaudRate = 4800;

    public const int DefaultDataBits = 8;

    public const string DefaultParity = "N";

    public const int DefaultStopBits = 1;

    /// <summary>允許的鮑率（SDK §8 的 2400／4800／9600／19200，另加常見的 38400／57600／115200）。</summary>
    public static readonly int[] AllowedBaudRates = [2400, 4800, 9600, 19200, 38400, 57600, 115200];

    /// <summary>允許的介面模式。</summary>
    public static readonly string[] AllowedInterfaceModes = [InterfaceRs232, InterfaceRs422, InterfaceRs485];

    /// <summary>允許的傳輸方式。</summary>
    public static readonly string[] AllowedTransports = [TransportTcp, TransportSerial];

    private readonly SqliteStore _store;

    public AccessDeviceRepository(SqliteStore store) => _store = store;

    public long Add(
        string name,
        string host,
        int port = 4001,
        string protocol = "pongee_tcp",
        int pollMs = 500,
        int timeoutMs = 2000,
        bool enabled = true,
        string transport = TransportTcp,
        string? serialPort = null,
        int baudRate = DefaultBaudRate,
        int dataBits = DefaultDataBits,
        string parity = DefaultParity,
        int stopBits = DefaultStopBits,
        string interfaceMode = InterfaceRs232,
        int stationAddress = 0)
    {
        var normalized = Validate(
            name, host, port, pollMs, timeoutMs,
            transport, serialPort, baudRate, dataBits, parity, stopBits, interfaceMode, stationAddress);
        _store.Execute(
            """
            INSERT INTO access_devices (name, protocol, host, port, poll_ms, timeout_ms, enabled,
                                        transport, serial_port, baud_rate, data_bits, parity, stop_bits,
                                        interface_mode, station_address)
            VALUES ($n, $p, $h, $port, $poll, $timeout, $e,
                    $t, $sp, $baud, $bits, $par, $stop, $iface, $addr);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", normalized.Name);
                cmd.Parameters.AddWithValue("$p", protocol.Trim());
                cmd.Parameters.AddWithValue("$h", normalized.Host);
                cmd.Parameters.AddWithValue("$port", port);
                cmd.Parameters.AddWithValue("$poll", pollMs);
                cmd.Parameters.AddWithValue("$timeout", timeoutMs);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                BindSerial(cmd, normalized);
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public AccessDevice? Get(long id) =>
        _store.Query(
            """
            SELECT id, name, protocol, host, port, poll_ms, timeout_ms, enabled,
                   transport, serial_port, baud_rate, data_bits, parity, stop_bits, interface_mode, station_address
            FROM access_devices WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessDevice> List() =>
        _store.Query(
            """
            SELECT id, name, protocol, host, port, poll_ms, timeout_ms, enabled,
                   transport, serial_port, baud_rate, data_bits, parity, stop_bits, interface_mode, station_address
            FROM access_devices ORDER BY id;
            """,
            static r =>
            {
                var rows = new List<AccessDevice>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    public void Update(
        long id,
        string name,
        string host,
        int port = 4001,
        string protocol = "pongee_tcp",
        int pollMs = 500,
        int timeoutMs = 2000,
        bool enabled = true,
        string transport = TransportTcp,
        string? serialPort = null,
        int baudRate = DefaultBaudRate,
        int dataBits = DefaultDataBits,
        string parity = DefaultParity,
        int stopBits = DefaultStopBits,
        string interfaceMode = InterfaceRs232,
        int stationAddress = 0)
    {
        var normalized = Validate(
            name, host, port, pollMs, timeoutMs,
            transport, serialPort, baudRate, dataBits, parity, stopBits, interfaceMode, stationAddress);
        _store.Execute(
            """
            UPDATE access_devices
            SET name = $n, protocol = $p, host = $h, port = $port,
                poll_ms = $poll, timeout_ms = $timeout, enabled = $e,
                transport = $t, serial_port = $sp, baud_rate = $baud, data_bits = $bits,
                parity = $par, stop_bits = $stop, interface_mode = $iface, station_address = $addr
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$n", normalized.Name);
                cmd.Parameters.AddWithValue("$p", protocol.Trim());
                cmd.Parameters.AddWithValue("$h", normalized.Host);
                cmd.Parameters.AddWithValue("$port", port);
                cmd.Parameters.AddWithValue("$poll", pollMs);
                cmd.Parameters.AddWithValue("$timeout", timeoutMs);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                BindSerial(cmd, normalized);
            });
    }

    public void Delete(long id) =>
        _store.Execute("DELETE FROM access_devices WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    private static NormalizedDevice Validate(
        string name,
        string host,
        int port,
        int pollMs,
        int timeoutMs,
        string transport,
        string? serialPort,
        int baudRate,
        int dataBits,
        string parity,
        int stopBits,
        string interfaceMode,
        int stationAddress)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("控制器名稱不能是空白。", nameof(name));
        }

        if (pollMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pollMs), pollMs, "輪詢間隔必須大於 0。");
        }

        if (timeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutMs), timeoutMs, "逾時必須大於 0。");
        }

        var normalizedTransport = (transport ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedTransports.Contains(normalizedTransport, StringComparer.Ordinal))
        {
            throw new ArgumentException("傳輸方式必須是 tcp 或 serial。", nameof(transport));
        }

        var normalizedInterface = (interfaceMode ?? string.Empty).Trim().ToLowerInvariant();
        if (!AllowedInterfaceModes.Contains(normalizedInterface, StringComparer.Ordinal))
        {
            throw new ArgumentException("序列埠介面必須是 rs232／rs422／rs485。", nameof(interfaceMode));
        }

        if (!AllowedBaudRates.Contains(baudRate))
        {
            throw new ArgumentException($"鮑率必須是 {string.Join("／", AllowedBaudRates)} 之一。", nameof(baudRate));
        }

        if (dataBits is not (7 or 8))
        {
            throw new ArgumentException("資料位元必須是 7 或 8。", nameof(dataBits));
        }

        var normalizedParity = (parity ?? string.Empty).Trim().ToUpperInvariant();
        if (normalizedParity is not ("N" or "E" or "O"))
        {
            throw new ArgumentException("同位檢查必須是 N／E／O。", nameof(parity));
        }

        if (stopBits is not (1 or 2))
        {
            throw new ArgumentException("停止位元必須是 1 或 2。", nameof(stopBits));
        }

        if (stationAddress is < 0 or > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(stationAddress), stationAddress, "站號必須在 0–99 之間。");
        }

        string? normalizedSerialPort = null;
        var normalizedHost = (host ?? string.Empty).Trim();
        if (normalizedTransport == TransportSerial)
        {
            var candidate = (serialPort ?? string.Empty).Trim().ToUpperInvariant();
            if (!IsComPortName(candidate))
            {
                throw new ArgumentException("序列埠名稱必須是 COM1–COM256 的格式（例：COM3）。", nameof(serialPort));
            }

            normalizedSerialPort = candidate;
            if (normalizedHost.Length == 0)
            {
                normalizedHost = candidate;
            }
        }
        else
        {
            if (normalizedHost.Length == 0)
            {
                throw new ArgumentException("控制器位址不能是空白。", nameof(host));
            }

            if (port <= 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(nameof(port), port, "埠號必須在 1–65535 之間。");
            }
        }

        return new NormalizedDevice(
            AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "控制器名稱"),
            AccessLimits.CheckLength(normalizedHost, AccessLimits.MaxHostLength, "控制器位址"),
            normalizedTransport,
            normalizedSerialPort,
            baudRate,
            dataBits,
            normalizedParity,
            stopBits,
            normalizedInterface,
            stationAddress);
    }

    /// <summary>COM 埠名：<c>COM</c> ＋ 1–256（Windows 的序列埠命名）。</summary>
    private static bool IsComPortName(string text)
    {
        if (!text.StartsWith("COM", StringComparison.Ordinal) || text.Length <= 3)
        {
            return false;
        }

        return int.TryParse(text[3..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
            && number is >= 1 and <= 256;
    }

    private static void BindSerial(SqliteCommand cmd, NormalizedDevice normalized)
    {
        cmd.Parameters.AddWithValue("$t", normalized.Transport);
        cmd.Parameters.AddWithValue("$sp", (object?)normalized.SerialPort ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$baud", normalized.BaudRate);
        cmd.Parameters.AddWithValue("$bits", normalized.DataBits);
        cmd.Parameters.AddWithValue("$par", normalized.Parity);
        cmd.Parameters.AddWithValue("$stop", normalized.StopBits);
        cmd.Parameters.AddWithValue("$iface", normalized.InterfaceMode);
        cmd.Parameters.AddWithValue("$addr", normalized.StationAddress);
    }

    private sealed record NormalizedDevice(
        string Name,
        string Host,
        string Transport,
        string? SerialPort,
        int BaudRate,
        int DataBits,
        string Parity,
        int StopBits,
        string InterfaceMode,
        int StationAddress);

    private static AccessDevice Read(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetInt32(4),
            r.GetInt32(5),
            r.GetInt32(6),
            r.GetInt32(7) != 0,
            r.IsDBNull(8) ? TransportTcp : r.GetString(8),
            r.IsDBNull(9) ? null : r.GetString(9),
            r.GetInt32(10),
            r.GetInt32(11),
            r.GetString(12),
            r.GetInt32(13),
            r.GetString(14),
            r.GetInt32(15));
}

/// <summary>門禁的門倉儲（§83，SqliteStore v58）：(device_id,address) 唯一，address 00–99。</summary>
public sealed class AccessDoorRepository
{
    /// <summary>門的開門時間預設值（秒；§146）：沒有特別設定時電鎖保持 5 秒。</summary>
    public const int DefaultOpenSeconds = 5;

    /// <summary>開門時間下限（秒）。</summary>
    public const int MinOpenSeconds = 1;

    /// <summary>開門時間上限（秒）。</summary>
    public const int MaxOpenSeconds = 600;

    private readonly SqliteStore _store;

    public AccessDoorRepository(SqliteStore store) => _store = store;

    public long Add(
        long deviceId,
        int address,
        string name,
        string defaultDirection = "In",
        bool enabled = true,
        bool compareCard = false,
        bool compareTimezone = false,
        bool compareValidity = false,
        long? timeGroupId = null,
        long? freeAccessGroupId = null,
        int openSeconds = DefaultOpenSeconds,
        int? cameraChannelId = null,
        long? autoOpenGroupId = null,
        string antiPassbackMode = "off",
        int repeatCardSeconds = 0)
    {
        var (normalizedName, normalizedDirection) = Validate(address, name, defaultDirection);
        ValidateOpenSeconds(openSeconds);
        ValidateCameraChannel(cameraChannelId);
        var normalizedAp = ValidateAntiPassbackMode(antiPassbackMode);
        ValidateRepeatCardSeconds(repeatCardSeconds);
        _store.Execute(
            """
            INSERT INTO access_doors (device_id, address, name, default_direction, enabled,
                                      compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                                      camera_channel_id, auto_open_group_id, anti_passback_mode, repeat_card_seconds)
            VALUES ($d, $a, $n, $dir, $e, $cc, $ct, $cv, $tg, $fg, $os, $cam, $ao, $ap, $rc);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$a", address);
                cmd.Parameters.AddWithValue("$n", normalizedName);
                cmd.Parameters.AddWithValue("$dir", normalizedDirection);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cc", compareCard ? 1 : 0);
                cmd.Parameters.AddWithValue("$ct", compareTimezone ? 1 : 0);
                cmd.Parameters.AddWithValue("$cv", compareValidity ? 1 : 0);
                cmd.Parameters.AddWithValue("$tg", (object?)timeGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$fg", (object?)freeAccessGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$os", openSeconds);
                cmd.Parameters.AddWithValue("$cam", (object?)cameraChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ao", (object?)autoOpenGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ap", normalizedAp);
                cmd.Parameters.AddWithValue("$rc", repeatCardSeconds);
            });

        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public AccessDoor? Get(long id) =>
        _store.Query(
            """
            SELECT id, device_id, address, name, default_direction, enabled,
                   compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                   camera_channel_id, clock_offset_seconds, last_time_sync_utc,
                   auto_open_group_id, auto_open_last_slot_utc,
                   anti_passback_mode, repeat_card_seconds
            FROM access_doors WHERE id = $id;
            """,
            static r => r.Read() ? Read(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessDoor> List() =>
        _store.Query(
            """
            SELECT id, device_id, address, name, default_direction, enabled,
                   compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                   camera_channel_id, clock_offset_seconds, last_time_sync_utc,
                   auto_open_group_id, auto_open_last_slot_utc,
                   anti_passback_mode, repeat_card_seconds
            FROM access_doors ORDER BY device_id, address;
            """,
            static r =>
            {
                var rows = new List<AccessDoor>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    public IReadOnlyList<AccessDoor> ListByDevice(long deviceId) =>
        _store.Query(
            """
            SELECT id, device_id, address, name, default_direction, enabled,
                   compare_card, compare_timezone, compare_validity, time_group_id, free_access_group_id, open_seconds,
                   camera_channel_id, clock_offset_seconds, last_time_sync_utc,
                   auto_open_group_id, auto_open_last_slot_utc,
                   anti_passback_mode, repeat_card_seconds
            FROM access_doors WHERE device_id = $d ORDER BY address;
            """,
            static r =>
            {
                var rows = new List<AccessDoor>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            },
            cmd => cmd.Parameters.AddWithValue("$d", deviceId));

    public void Update(
        long id,
        int address,
        string name,
        string defaultDirection = "In",
        bool enabled = true,
        bool compareCard = false,
        bool compareTimezone = false,
        bool compareValidity = false,
        long? timeGroupId = null,
        long? freeAccessGroupId = null,
        int openSeconds = DefaultOpenSeconds,
        int? cameraChannelId = null,
        int? clockOffsetSeconds = null,
        long? autoOpenGroupId = null,
        string? antiPassbackMode = null,
        int? repeatCardSeconds = null)
    {
        var (normalizedName, normalizedDirection) = Validate(address, name, defaultDirection);
        ValidateOpenSeconds(openSeconds);
        ValidateCameraChannel(cameraChannelId);
        if (clockOffsetSeconds is { } offset)
        {
            ValidateClockOffset(offset);
        }

        string? normalizedAp = antiPassbackMode is null ? null : ValidateAntiPassbackMode(antiPassbackMode);
        if (repeatCardSeconds is { } repeatSeconds)
        {
            ValidateRepeatCardSeconds(repeatSeconds);
        }

        _store.Execute(
            """
            UPDATE access_doors
            SET address = $a, name = $n, default_direction = $dir, enabled = $e,
                compare_card = $cc, compare_timezone = $ct, compare_validity = $cv,
                time_group_id = $tg, free_access_group_id = $fg, open_seconds = $os,
                camera_channel_id = $cam,
                clock_offset_seconds = COALESCE($co, clock_offset_seconds),
                auto_open_group_id = CASE WHEN $ao IS NULL THEN auto_open_group_id
                                          WHEN $ao = 0 THEN NULL
                                          ELSE $ao END,
                anti_passback_mode = COALESCE($ap, anti_passback_mode),
                repeat_card_seconds = COALESCE($rc, repeat_card_seconds)
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$a", address);
                cmd.Parameters.AddWithValue("$n", normalizedName);
                cmd.Parameters.AddWithValue("$dir", normalizedDirection);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$cc", compareCard ? 1 : 0);
                cmd.Parameters.AddWithValue("$ct", compareTimezone ? 1 : 0);
                cmd.Parameters.AddWithValue("$cv", compareValidity ? 1 : 0);
                cmd.Parameters.AddWithValue("$tg", (object?)timeGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$fg", (object?)freeAccessGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$os", openSeconds);
                cmd.Parameters.AddWithValue("$cam", (object?)cameraChannelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$co", (object?)clockOffsetSeconds ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ao", (object?)autoOpenGroupId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ap", (object?)normalizedAp ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rc", (object?)repeatCardSeconds ?? DBNull.Value);
            });
    }

    /// <summary>
    /// 引用這個時段群組的門數（§170：時段群組／不管制時段／自動開門三種綁定都算）。
    /// </summary>
    public int CountDoorsUsingTimeGroup(long groupId) =>
        (int)_store.Query(
            """
            SELECT COUNT(*) FROM access_doors
            WHERE time_group_id = $g OR free_access_group_id = $g OR auto_open_group_id = $g;
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$g", groupId));

    /// <summary>
    /// 記錄某道門的自動開門已在這個時段起點觸發過（§166）：同一個時段不重複送開門命令。
    /// </summary>
    public void MarkAutoOpenTriggered(long doorId, DateTime slotStartUtc)
    {
        _store.Execute(
            "UPDATE access_doors SET auto_open_last_slot_utc = $t WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(slotStartUtc));
            });
    }

    /// <summary>設定某道門（刷卡機）的時鐘偏移（§161）；超出 ±86400 秒丟 <see cref="ArgumentOutOfRangeException"/>。</summary>
    /// <summary>
    /// 設定門的一進一出模式與重複讀卡間隔（§189，欄位與 §174 相同；驗證規則同 <see cref="Update"/>）。
    /// 桌面門禁頁用這支單獨套用，避免動到既有的 Update 呼叫形狀（既有契約測試釘住）。
    /// </summary>
    public void SetAntiPassback(long doorId, string antiPassbackMode, int repeatCardSeconds)
    {
        var normalized = ValidateAntiPassbackMode(antiPassbackMode);
        ValidateRepeatCardSeconds(repeatCardSeconds);
        _store.Execute(
            "UPDATE access_doors SET anti_passback_mode = $ap, repeat_card_seconds = $rc WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$ap", normalized);
                cmd.Parameters.AddWithValue("$rc", repeatCardSeconds);
            });
    }

    public void SetClockOffset(long doorId, int offsetSeconds)
    {
        ValidateClockOffset(offsetSeconds);
        _store.Execute(
            "UPDATE access_doors SET clock_offset_seconds = $o WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$o", offsetSeconds);
            });
    }

    /// <summary>
    /// 對時（§161）：把 <paramref name="syncedUtc"/> 記為這道門的上次對時時刻；
    /// 有給 <paramref name="offsetSeconds"/> 就同時更新時鐘偏移（沒給＝沿用目前偏移）。
    /// </summary>
    public void RecordTimeSync(long doorId, DateTime syncedUtc, int? offsetSeconds = null)
    {
        if (offsetSeconds is { } offset)
        {
            ValidateClockOffset(offset);
        }

        _store.Execute(
            """
            UPDATE access_doors
            SET last_time_sync_utc = $t,
                clock_offset_seconds = COALESCE($o, clock_offset_seconds)
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", doorId);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(syncedUtc));
                cmd.Parameters.AddWithValue("$o", (object?)offsetSeconds ?? DBNull.Value);
            });
    }

    /// <summary>全體對時（§161）：把所有門的上次對時時刻記為 <paramref name="syncedUtc"/>（各自偏移保留）；回更新筆數。</summary>
    public long RecordTimeSyncAll(DateTime syncedUtc)
    {
        return _store.Query(
            """
            UPDATE access_doors SET last_time_sync_utc = $t;
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(syncedUtc)));
    }

    public void Delete(long id) =>
        _store.Execute("DELETE FROM access_doors WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    private static (string Name, string Direction) Validate(int address, string name, string defaultDirection)
    {
        if (address < 0 || address > 99)
        {
            throw new ArgumentOutOfRangeException(nameof(address), address, "卡機位址必須在 00–99 之間（F4=88aa）。");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("門名稱不能是空白。", nameof(name));
        }

        var direction = defaultDirection?.Trim() ?? string.Empty;
        var normalized = direction.Equals("in", StringComparison.OrdinalIgnoreCase) ? "In"
            : direction.Equals("out", StringComparison.OrdinalIgnoreCase) ? "Out"
            : null;
        if (normalized is null)
        {
            throw new ArgumentException("預設方向只能是 In 或 Out。", nameof(defaultDirection));
        }

        return (AccessLimits.CheckLength(name, AccessLimits.MaxNameLength, "門名稱"), normalized);
    }

    /// <summary>門→攝影機頻道綁定（§157）須為正整數；null＝不連動，非正數丟 <see cref="ArgumentOutOfRangeException"/>。</summary>
    private static void ValidateCameraChannel(int? cameraChannelId)
    {
        if (cameraChannelId is { } channelId && channelId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cameraChannelId), cameraChannelId, "攝影機頻道必須是正整數（null＝不綁定）。");
        }
    }

    /// <summary>刷卡機時鐘偏移（§161）須在 ±86400 秒內；超界丟 <see cref="ArgumentOutOfRangeException"/>（API 轉 400）。</summary>
    private static void ValidateClockOffset(int offsetSeconds)
    {
        if (!AccessClockAlignment.IsValidOffset(offsetSeconds))
        {
            throw new ArgumentOutOfRangeException(
                nameof(offsetSeconds),
                offsetSeconds,
                $"時鐘偏移必須在 ±{AccessClockAlignment.MaxOffsetSeconds} 秒之間。");
        }
    }

    /// <summary>一進一出模式（§174）：off／single／multi（不分大小寫）；其餘丟 <see cref="ArgumentException"/>（API 轉 400）。</summary>
    private static string ValidateAntiPassbackMode(string mode)
    {
        var normalized = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized is not ("off" or "single" or "multi"))
        {
            throw new ArgumentException("一進一出模式必須是 off／single／multi。", nameof(mode));
        }

        return normalized;
    }

    /// <summary>重複讀卡間隔（§174）：0（關）或 1–600 秒；超界丟 <see cref="ArgumentOutOfRangeException"/>（API 轉 400）。</summary>
    private static void ValidateRepeatCardSeconds(int seconds)
    {
        if (seconds < 0 || seconds > 600)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "重複讀卡間隔必須在 0–600 秒之間（0＝關）。");
        }
    }

    /// <summary>開門時間必須在 1–600 秒之間（§146）；超界丟 <see cref="ArgumentOutOfRangeException"/>（API 轉 400）。</summary>
    private static void ValidateOpenSeconds(int openSeconds)
    {
        if (openSeconds < MinOpenSeconds || openSeconds > MaxOpenSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(openSeconds),
                openSeconds,
                $"開門時間必須在 {MinOpenSeconds}–{MaxOpenSeconds} 秒之間。");
        }
    }

    private static AccessDoor Read(SqliteDataReader r) =>
        new(
            r.GetInt64(0),
            r.GetInt64(1),
            r.GetInt32(2),
            r.GetString(3),
            r.GetString(4),
            r.GetInt32(5) != 0,
            r.GetInt32(6) != 0,
            r.GetInt32(7) != 0,
            r.GetInt32(8) != 0,
            r.IsDBNull(9) ? null : r.GetInt64(9),
            r.IsDBNull(10) ? null : r.GetInt64(10),
            r.GetInt32(11),
            r.IsDBNull(12) ? null : r.GetInt32(12),
            r.GetInt32(13),
            r.IsDBNull(14) ? null : SqliteStore.FromIso(r.GetString(14)),
            r.IsDBNull(15) ? null : r.GetInt64(15),
            r.IsDBNull(16) ? null : SqliteStore.FromIso(r.GetString(16)),
            r.GetString(17),
            r.GetInt32(18));
}
