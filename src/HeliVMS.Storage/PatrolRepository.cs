namespace HeliVMS.Storage;

/// <summary>
/// 巡航步驟（M72，§47）：預設點步驟＝名稱＋停留秒數；
/// 軌跡步驟（§26，<see cref="Pan"/>／<see cref="Tilt"/>／<see cref="Zoom"/> 任一非 null）＝速度向量持續
/// <see cref="DwellSeconds"/> 秒（<see cref="PresetName"/> 留空）。
/// </summary>
public sealed record PatrolStepRow(
    string PresetName,
    int DwellSeconds,
    double? Pan = null,
    double? Tilt = null,
    double? Zoom = null)
{
    /// <summary>這一步是連續移動（軌跡巡航）而不是前往預設點。</summary>
    public bool IsMove => Pan is not null || Tilt is not null || Zoom is not null;
}

/// <summary>一筆巡航排程（M72，§47）：每通道單一套；聯欄 window 為每日巡航時窗（HH:mm），範本排程 M69 用。</summary>
public sealed record StoredPatrol(
    long? Id,
    string Name,
    int ChannelId,
    bool Enabled,
    string WindowStart,
    string WindowEnd,
    DateTime UpdatedAtUtc,
    IReadOnlyList<PatrolStepRow> Steps);

/// <summary>
/// 巡航排程存取（M72，§47）。時間戳一律 ISO8601 UTC；整存整覆：儲存時重建步驟序（seq 0..n-1），
/// 同頻道第二次儲存即覆寫該套（取原 Id），不致多套巡航。UI（PatrolWindow）與引擎共用。
/// </summary>
public sealed class PatrolRepository
{
    private readonly SqliteStore _store;
    private readonly AuditLogRepository _audit;

    /// <summary>預設自建 <see cref="AuditLogRepository"/>（同 <c>ChannelRepository</c>）：巡航排程異動寫入稽核。</summary>
    public PatrolRepository(SqliteStore store, AuditLogRepository? audit = null)
    {
        _store = store;
        _audit = audit ?? new AuditLogRepository(store);
    }

    /// <summary>
    /// 儲存一套巡航：<paramref name="id"/> 為 null 則新增，否則覆寫該筆與其步驟；回傳實際 Id。
    /// 條件：名稱不可空白、window 前提（start/end 可相等＝全天候通訊處理）、通道須為正。
    /// </summary>
    public long Save(
        long? id,
        string name,
        int channelId,
        bool enabled,
        string windowStart,
        string windowEnd,
        DateTime updatedAtUtc,
        IReadOnlyList<PatrolStepRow> steps,
        string? actor = null)
    {
        if (id is not null && id.Value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(id), "巡航 Id 須為正整數。");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("巡航名稱不可為空。", nameof(name));
        }

        if (channelId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channelId), "頻道須為正整數。");
        }

        string start = string.IsNullOrWhiteSpace(windowStart) ? "00:00" : windowStart.Trim();
        string end = string.IsNullOrWhiteSpace(windowEnd) ? "23:59" : windowEnd.Trim();
        var normalizedSteps = steps?.ToList() ?? new List<PatrolStepRow>();
        if (normalizedSteps.Any(s => !s.IsMove && string.IsNullOrWhiteSpace(s.PresetName)))
        {
            throw new ArgumentException("預設點名稱不可為空。", nameof(steps));
        }

        if (normalizedSteps.Any(s => s.DwellSeconds < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(steps), "停留秒數不可為負。");
        }

        // 軌跡步驟（§26）：秒數必須大於 0（沒有秒數的連續移動等於一直轉），
        // 向量各軸 -1～1 且至少一軸非 0（全 0 的移動沒有任何效果）。
        foreach (var step in normalizedSteps.Where(s => s.IsMove))
        {
            if (step.DwellSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(steps), "軌跡步驟的移動秒數必須大於 0。");
            }

            var pan = step.Pan ?? 0;
            var tilt = step.Tilt ?? 0;
            var zoom = step.Zoom ?? 0;
            if (Math.Abs(pan) > 1 || Math.Abs(tilt) > 1 || Math.Abs(zoom) > 1
                || double.IsNaN(pan) || double.IsNaN(tilt) || double.IsNaN(zoom))
            {
                throw new ArgumentException("軌跡步驟的速度向量須在 -1～1。", nameof(steps));
            }

            if (pan == 0 && tilt == 0 && zoom == 0)
            {
                throw new ArgumentException("軌跡步驟至少須有一軸速度非 0。", nameof(steps));
            }
        }

        long actualId;
        if (id is null)
        {
            actualId = GetByChannel(channelId)?.Id ?? _store.Query(
                """
                INSERT INTO patrols (name, channel_id, enabled, window_start, window_end, created_at, updated_at)
                VALUES ($n, $c, $e, $s, $x, $t, $t);
                SELECT last_insert_rowid();
                """,
                static r =>
                {
                    r.Read();
                    return r.GetInt64(0);
                },
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$n", name);
                    cmd.Parameters.AddWithValue("$c", channelId);
                    cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                    cmd.Parameters.AddWithValue("$s", start);
                    cmd.Parameters.AddWithValue("$x", end);
                    cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(updatedAtUtc));
                });
        }
        else
        {
            actualId = id.Value;
        }

        _store.Execute(
            """
            UPDATE patrols
            SET name = $n, channel_id = $c, enabled = $e, window_start = $s, window_end = $x, updated_at = $t
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$c", channelId);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
                cmd.Parameters.AddWithValue("$s", start);
                cmd.Parameters.AddWithValue("$x", end);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(updatedAtUtc));
                cmd.Parameters.AddWithValue("$id", actualId);
            });

        _store.Execute(
            "DELETE FROM patrol_steps WHERE patrol_id = $id;",
            cmd => cmd.Parameters.AddWithValue("$id", actualId));

        for (var i = 0; i < normalizedSteps.Count; i++)
        {
            var step = normalizedSteps[i];
            _store.Execute(
                """
                INSERT INTO patrol_steps (patrol_id, seq, preset_name, dwell_seconds, pan, tilt, zoom)
                VALUES ($p, $s, $n, $d, $pan, $tilt, $zoom);
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$p", actualId);
                    cmd.Parameters.AddWithValue("$s", i);
                    cmd.Parameters.AddWithValue("$n", step.PresetName);
                    cmd.Parameters.AddWithValue("$d", step.DwellSeconds);
                    cmd.Parameters.AddWithValue("$pan", (object?)step.Pan ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$tilt", (object?)step.Tilt ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$zoom", (object?)step.Zoom ?? DBNull.Value);
                });
        }

        _audit.Record(actor, "patrol.save", AuditCategories.Config, "patrol", actualId,
            $"name={name} channel={channelId} enabled={enabled} steps={normalizedSteps.Count}");

        return actualId;
    }

    /// <summary>全部巡航（含步驟），按通道升序。</summary>
    public IReadOnlyList<StoredPatrol> ListAll()
    {
        return _store.Query(
            """
            SELECT id, name, channel_id, enabled, window_start, window_end, updated_at
            FROM patrols
            ORDER BY channel_id;
            """,
            ReadPatrolsWithSteps);
    }

    /// <summary>指定通道之巡航；不存在→null。</summary>
    public StoredPatrol? GetByChannel(int channelId)
    {
        var list = _store.Query(
            """
            SELECT id, name, channel_id, enabled, window_start, window_end, updated_at
            FROM patrols
            WHERE channel_id = $c
            ORDER BY id LIMIT 1;
            """,
            ReadPatrolsWithSteps,
            cmd => cmd.Parameters.AddWithValue("$c", channelId));
        return list.Count > 0 ? list[0] : null;
    }

    /// <summary>刪除巡航與其步驟；回傳是否實際存在。</summary>
    public bool Delete(long id, string? actor = null)
    {
        var exists = _store.Query(
            "SELECT EXISTS(SELECT 1 FROM patrols WHERE id = $id);",
            static r =>
            {
                r.Read();
                return r.GetInt32(0) == 1;
            },
            cmd => cmd.Parameters.AddWithValue("$id", id));
        if (!exists)
        {
            return false;
        }

        _store.Execute("DELETE FROM patrol_steps WHERE patrol_id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        _store.Execute("DELETE FROM patrols WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        _audit.Record(actor, "patrol.delete", AuditCategories.Config, "patrol", id);
        return true;
    }

    private IReadOnlyList<StoredPatrol> ReadPatrolsWithSteps(Microsoft.Data.Sqlite.SqliteDataReader reader)
    {
        var list = new List<StoredPatrol>();
        while (reader.Read())
        {
            var steps = _store.Query(
                """
                SELECT preset_name, dwell_seconds, pan, tilt, zoom
                FROM patrol_steps
                WHERE patrol_id = $p
                ORDER BY seq;
                """,
                static r =>
                {
                    var rows = new List<PatrolStepRow>();
                    while (r.Read())
                    {
                        rows.Add(new PatrolStepRow(
                            r.GetString(0),
                            r.GetInt32(1),
                            r.IsDBNull(2) ? null : r.GetDouble(2),
                            r.IsDBNull(3) ? null : r.GetDouble(3),
                            r.IsDBNull(4) ? null : r.GetDouble(4)));
                    }

                    return rows;
                },
                cmd => cmd.Parameters.AddWithValue("$p", reader.GetInt64(0)));

            list.Add(new StoredPatrol(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetInt32(3) == 1,
                reader.GetString(4),
                reader.GetString(5),
                SqliteStore.FromIso(reader.GetString(6)),
                steps));
        }

        return list;
    }
}