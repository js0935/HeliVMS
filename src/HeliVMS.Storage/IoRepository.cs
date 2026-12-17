using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>一筆網路 IO 模組（DI/DO 乾接點；§16.2）。protocol 目前僅 modbus_tcp。</summary>
public sealed record IoDevice(
    int Id,
    string Name,
    string Protocol,
    string Host,
    int Port,
    int UnitId,
    bool Enabled,
    int PollMs);

/// <summary>一條 IO 通道：DI（數位輸入）或 DO（數位輸出）。camera_id 為 DI 綁定鏡頭（可 null）。</summary>
public sealed record IoChannel(
    int Id,
    int DeviceId,
    string Direction,
    int IoIndex,
    string Name,
    bool Enabled,
    int DebounceMs,
    bool Polarity,
    int? CameraId,
    string AlarmPriority,
    string Comment = "");

/// <summary>
/// 警報 IO（§16.2）存取：網路 IO 模組與 DI/DO 通道的 CRUD。
/// </summary>
public sealed class IoRepository
{
    private readonly SqliteStore _store;
    private readonly AuditLogRepository _audit;

    /// <summary>預設自建 <see cref="AuditLogRepository"/>（同 <c>ChannelRepository</c>）：IO 模組／通道異動寫入稽核。</summary>
    public IoRepository(SqliteStore store, AuditLogRepository? audit = null)
    {
        _store = store;
        _audit = audit ?? new AuditLogRepository(store);
    }

    /// <summary>新增模組，回傳新 ID。</summary>
    public int AddDevice(string name, string host, int port = 502, int unitId = 1, int pollMs = 500, string? actor = null)
    {
        var id = _store.Query(
            """
            INSERT INTO io_devices (name, protocol, host, port, unit_id, enabled, poll_ms)
            VALUES ($n, 'modbus_tcp', $h, $p, $u, 1, $pm);
            SELECT last_insert_rowid();
            """,
            static r =>
            {
                r.Read();
                return (int)r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$h", host);
                cmd.Parameters.AddWithValue("$p", port);
                cmd.Parameters.AddWithValue("$u", unitId);
                cmd.Parameters.AddWithValue("$pm", pollMs);
            });
        _audit.Record(actor, "io.device.add", AuditCategories.Config, "io_device", id, $"{name}@{host}:{port}");
        return id;
    }

    /// <summary>列出全部模組（按 id）。</summary>
    public IReadOnlyList<IoDevice> ListDevices()
    {
        return _store.Query(
            """
            SELECT id, name, protocol, host, port, unit_id, enabled, poll_ms
            FROM io_devices ORDER BY id;
            """,
            static r =>
            {
                var list = new List<IoDevice>();
                while (r.Read())
                {
                    list.Add(ReadDevice(r));
                }

                return list;
            });
    }

    /// <summary>取得單一模組。</summary>
    public IoDevice? GetDevice(int id)
    {
        return _store.Query(
            """
            SELECT id, name, protocol, host, port, unit_id, enabled, poll_ms
            FROM io_devices WHERE id = $id;
            """,
            static r => r.Read() ? ReadDevice(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>啟用/停用模組（停用＝停止輪詢）。</summary>
    public void SetDeviceEnabled(int id, bool enabled, string? actor = null)
    {
        _store.Execute(
            "UPDATE io_devices SET enabled = $e WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", id);
            });

        if (Changes() > 0)
        {
            _audit.Record(actor, enabled ? "io.device.enable" : "io.device.disable",
                AuditCategories.Config, "io_device", id, $"enabled={enabled}");
        }
    }

    /// <summary>刪除模組（CASCADE 移除其通道）。</summary>
    public void DeleteDevice(int id, string? actor = null)
    {
        _store.Execute(
            "DELETE FROM io_devices WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));

        if (Changes() > 0)
        {
            _audit.Record(actor, "io.device.delete", AuditCategories.Config, "io_device", id);
        }
    }

    /// <summary>新增通道，回傳新 ID。</summary>
    public int AddChannel(
        int deviceId,
        string direction,
        int ioIndex,
        string name,
        int debounceMs = 200,
        bool polarity = false,
        int? cameraId = null,
        string comment = "",
        string alarmPriority = "normal",
        string? actor = null)
    {
        var id = _store.Query(
            """
            INSERT INTO io_channels (device_id, direction, io_index, name, comment, enabled, debounce_ms, polarity, camera_id, alarm_priority)
            VALUES ($d, $dir, $i, $n, $cmt, 1, $db, $pol, $cam, $prio);
            SELECT last_insert_rowid();
            """,
            static r =>
            {
                r.Read();
                return (int)r.GetInt64(0);
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$d", deviceId);
                cmd.Parameters.AddWithValue("$dir", direction);
                cmd.Parameters.AddWithValue("$i", ioIndex);
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$cmt", NormalizeComment(comment));
                cmd.Parameters.AddWithValue("$db", debounceMs);
                cmd.Parameters.AddWithValue("$pol", polarity ? 1 : 0);
                cmd.Parameters.AddWithValue("$cam", (object?)cameraId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$prio", alarmPriority);
            });
        _audit.Record(actor, "io.channel.add", AuditCategories.Config, "io_channel", id,
            $"device={deviceId} dir={direction} name={name}");
        return id;
    }

    /// <summary>列出通道（依模組、方向、啟用過濾可選；未指定則全部）。</summary>
    public IReadOnlyList<IoChannel> ListChannels(int? deviceId = null, string? direction = null, bool? enabledOnly = null)
    {
        var where = new List<string>();
        var bind = new Action<SqliteCommand>(_ => { });
        if (deviceId is int dv)
        {
            where.Add("device_id = $d");
            bind += cmd => cmd.Parameters.AddWithValue("$d", dv);
        }

        if (direction is not null)
        {
            where.Add("direction = $dir");
            bind += cmd => cmd.Parameters.AddWithValue("$dir", direction);
        }

        if (enabledOnly is bool eo)
        {
            where.Add("enabled = $e");
            bind += cmd => cmd.Parameters.AddWithValue("$e", eo ? 1 : 0);
        }

        var sql = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
        return _store.Query(
            $"""
            SELECT id, device_id, direction, io_index, name, enabled, debounce_ms, polarity, camera_id, alarm_priority, comment
            FROM io_channels{sql}
            ORDER BY device_id, io_index;
            """,
            static r =>
            {
                var list = new List<IoChannel>();
                while (r.Read())
                {
                    list.Add(ReadChannel(r));
                }

                return list;
            },
            bind);
    }

    /// <summary>取得單一通道。</summary>
    public IoChannel? GetChannel(int id)
    {
        return _store.Query(
            """
            SELECT id, device_id, direction, io_index, name, enabled, debounce_ms, polarity, camera_id, alarm_priority, comment
            FROM io_channels WHERE id = $id;
            """,
            static r => r.Read() ? ReadChannel(r) : null,
            cmd => cmd.Parameters.AddWithValue("$id", id));
    }

    /// <summary>啟用/停用通道。</summary>
    public void SetChannelEnabled(int id, bool enabled, string? actor = null)
    {
        _store.Execute(
            "UPDATE io_channels SET enabled = $e WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", id);
            });

        if (Changes() > 0)
        {
            _audit.Record(actor, enabled ? "io.channel.enable" : "io.channel.disable",
                AuditCategories.Config, "io_channel", id, $"enabled={enabled}");
        }
    }

    /// <summary>
    /// 更新既有通道的可編輯欄位（名稱、去抖、極性、綁定攝影機）；回傳是否真的有這一列。
    /// </summary>
    /// <remarks>
    /// <b>刻意不接受 direction／io_index</b>：那是實體接線，改了等於換掉一個硬體接點，該走刪除重加。
    /// 而名稱／去抖／極性／綁定是設定，走更新——<b>id 不變，io_rules 對接點的參照才不會斷</b>：
    /// 刪除重加會讓接點（與其鏡射的 io_ports）消失，規則默默失效，症狀是「規則還在但永遠不觸發」。
    /// io_ports 的名稱與極性由 <c>IoPortMirror.Sync</c> 在下一次 RefreshAndStart 跟上。
    /// 啟用／停用走 <see cref="SetChannelEnabled"/>（表單裡沒有這個欄位，不能被更新蓋掉）。
    /// </remarks>
    public bool UpdateChannel(int id, string name, int debounceMs, bool polarity, int? cameraId, string comment = "", string? actor = null)
    {
        var affected = _store.Query(
            """
            UPDATE io_channels
            SET name = $n, debounce_ms = $db, polarity = $pol, camera_id = $cam, comment = $cmt
            WHERE id = $id;
            SELECT changes();
            """,
            static r => r.Read() ? r.GetInt32(0) : 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$db", debounceMs);
                cmd.Parameters.AddWithValue("$pol", polarity ? 1 : 0);
                cmd.Parameters.AddWithValue("$cam", (object?)cameraId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$cmt", NormalizeComment(comment));
            });

        if (affected > 0)
        {
            _audit.Record(actor, "io.channel.update", AuditCategories.Config, "io_channel", id,
                $"name={name} debounce={debounceMs} nc={polarity} camera={cameraId?.ToString() ?? "-"}");
        }

        return affected > 0;
    }

    /// <summary>刪除通道。</summary>
    public void DeleteChannel(int id, string? actor = null)
    {
        _store.Execute(
            "DELETE FROM io_channels WHERE id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", id));

        if (Changes() > 0)
        {
            _audit.Record(actor, "io.channel.delete", AuditCategories.Config, "io_channel", id);
        }
    }

    private int Changes()
        => _store.Query("SELECT changes();", static r => r.Read() ? r.GetInt32(0) : 0);

    private static IoDevice ReadDevice(SqliteDataReader r)
        => new(
            r.GetInt32(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetInt32(4),
            r.GetInt32(5),
            r.GetInt32(6) != 0,
            r.GetInt32(7));

    private static string NormalizeComment(string? comment) => comment?.Trim() ?? string.Empty;

    private static IoChannel ReadChannel(SqliteDataReader r)
    {
        var cam = r.IsDBNull(8) ? (int?)null : r.GetInt32(8);
        return new IoChannel(
            r.GetInt32(0),
            r.GetInt32(1),
            r.GetString(2),
            r.GetInt32(3),
            r.GetString(4),
            r.GetInt32(5) != 0,
            r.GetInt32(6),
            r.GetInt32(7) != 0,
            cam,
            r.GetString(9),
            r.IsDBNull(10) ? string.Empty : r.GetString(10));
    }
}