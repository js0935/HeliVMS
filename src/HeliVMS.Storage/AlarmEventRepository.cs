using Microsoft.Data.Sqlite;
using HeliVMS.Shared.Models;

namespace HeliVMS.Storage;

/// <summary>一筆尚未結束的離線事件（M29：斷線補送）。</summary>
public sealed record OpenOfflineEvent(long Id, DateTime StartUtc);

/// <summary>事件處置狀態代碼（M38 §14.4 事件回應工作流）。</summary>
public static class AlarmEventStatus
{
    public const string Pending = "pending";
    public const string Acknowledged = "acknowledged";
    public const string Actioned = "actioned";
    public const string FalseAlarm = "false_alarm";

    /// <summary>固定四態（順序即 UI 呈現順序）。</summary>
    public static readonly IReadOnlyList<string> All =
        [Pending, Acknowledged, Actioned, FalseAlarm];

    /// <summary>中文標籤（未知值原樣回傳）。</summary>
    public static string Label(string? status) => status switch
    {
        Pending or null or "" => "待處理",
        Acknowledged => "已確認",
        Actioned => "已處理",
        FalseAlarm => "誤報",
        _ => status,
    };

    /// <summary>是否為有效狀態代碼。</summary>
    public static bool IsValid(string? status) => status is Pending or Acknowledged or Actioned or FalseAlarm;
}

/// <summary>一筆處置軌跡（M38；append-only）。</summary>
public sealed record EventDispositionEntry(
    long Id,
    long EventId,
    string Status,
    string? AssignedTo,
    string? Note,
    DateTime ChangedAt);

/// <summary>
/// 事件（警報/運動/斷線）存取（§4 alarm_events 表）。
/// </summary>
public sealed class AlarmEventRepository
{
    private readonly SqliteStore _store;

    public AlarmEventRepository(SqliteStore store)
    {
        _store = store;
    }

    /// <summary>
    /// 寫入一筆事件，回傳新 ID。<paramref name="channelId"/> 為 <c>null</c> 表示沒有頻道的系統事件
    /// （§155 門禁控制器／刷卡機離線；schema v67 起 <c>channel_id</c> 可空）。
    /// </summary>
    public long Insert(int? channelId, string eventType, DateTime startUtc, string? snapshotPath = null, string? detail = null)
    {
        _store.Execute(
            """
            INSERT INTO alarm_events (channel_id, event_type, start_time, snapshot_path, detail)
            VALUES ($c, $t, $s, $snap, $d);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$c", (object?)channelId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", eventType);
                cmd.Parameters.AddWithValue("$s", SqliteStore.Iso(startUtc));
                cmd.Parameters.AddWithValue("$snap", (object?)snapshotPath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
            });

        return _store.Query(
            "SELECT last_insert_rowid();",
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            });
    }

    /// <summary>更新事件的結束時間與快照路徑（運動事件收尾）。</summary>
    public void UpdateEnd(long id, DateTime endUtc, string? snapshotPath)
    {
        _store.Execute(
            """
            UPDATE alarm_events
            SET end_time = $e, snapshot_path = $s
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(endUtc));
                cmd.Parameters.AddWithValue("$s", (object?)snapshotPath ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>依時間範圍（與可選頻道）列出事件，由新到舊。包含事件之間隔，以 start_time 倒序。</summary>
    public IReadOnlyList<AlarmEventRecord> ListByRange(int? channelId, DateTime fromUtc, DateTime toUtc)
    {
        var where = new List<string> { "a.start_time >= $from", "a.start_time <= $to" };
        if (channelId is int c)
        {
            where.Add("a.channel_id = $c");
        }

        var sql = string.Join(" AND ", where);
        return _store.Query(
            $"""
            SELECT a.id, a.channel_id, a.event_type, a.start_time, a.end_time, a.snapshot_path, a.detail, a.acknowledged,
                   COALESCE(d.status, 'pending'), d.assigned_to, d.note
            FROM alarm_events a
            LEFT JOIN event_dispositions d ON d.event_id = a.id
            WHERE {sql}
            ORDER BY a.start_time DESC;
            """,
            static r =>
            {
                var list = new List<AlarmEventRecord>();
                while (r.Read())
                {
                    list.Add(ReadRecord(r));
                }

                return list;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                if (channelId is int c2)
                {
                    cmd.Parameters.AddWithValue("$c", c2);
                }
            });
    }

    /// <summary>
    /// 寫回事件快照的感知雜湊（視覺搜索的索引；QC_Live 的 <c>PopupVisualSearch</c> 對齊）。
    /// ulong 以 long 儲存（unchecked）：SQLite INTEGER 是 64 位有號，讀回時同樣 unchecked 轉回。
    /// </summary>
    public void SetSnapshotHash(long id, ulong hash)
    {
        _store.Execute(
            "UPDATE alarm_events SET snapshot_hash = $h WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$h", unchecked((long)hash));
                cmd.Parameters.AddWithValue("$id", id);
            });
    }

    /// <summary>
    /// 列出「有快照檔但還沒算雜湊」的舊事件（最舊優先），供索引補算；上限防止一次掃整個資料庫。
    /// </summary>
    public IReadOnlyList<(long Id, string SnapshotPath)> ListSnapshotHashBacklog(int max)
    {
        return _store.Query(
            """
            SELECT id, snapshot_path
            FROM alarm_events
            WHERE snapshot_path IS NOT NULL AND snapshot_path != '' AND snapshot_hash IS NULL
            ORDER BY id
            LIMIT $max;
            """,
            static r =>
            {
                var list = new List<(long, string)>();
                while (r.Read())
                {
                    list.Add((r.GetInt64(0), r.GetString(1)));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$max", max));
    }

    /// <summary>
    /// 視覺搜索的候選：時間範圍內、已有雜湊的事件（id/頻道/時間/雜湊），由新到舊。
    /// </summary>
    public IReadOnlyList<(long Id, int ChannelId, DateTime StartUtc, ulong Hash)> ListHashCandidates(
        DateTime fromUtc, DateTime toUtc, int max)
    {
        return _store.Query(
            """
            SELECT id, channel_id, start_time, snapshot_hash
            FROM alarm_events
            WHERE snapshot_hash IS NOT NULL
              AND start_time >= $from AND start_time <= $to
            ORDER BY start_time DESC
            LIMIT $max;
            """,
            static r =>
            {
                var list = new List<(long, int, DateTime, ulong)>();
                while (r.Read())
                {
                    list.Add((
                        r.GetInt64(0),
                        r.IsDBNull(1) ? 0 : r.GetInt32(1),
                        SqliteStore.FromIso(r.GetString(2)),
                        unchecked((ulong)r.GetInt64(3))));
                }

                return list;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                cmd.Parameters.AddWithValue("$max", max);
            });
    }

    /// <summary>
    /// 框選搜索的候選：時間範圍內、有快照檔的事件（id／快照路徑），由新到舊。
    /// </summary>
    /// <remarks>
    /// 框選比對要對每張快照<b>重算</b>框內雜湊——索引裡的 <c>snapshot_hash</c> 是整張圖的，
    /// 拿它跟框內樣本比等於比兩個不同的東西（沒有錯誤訊息，只會「找出來的都不像」）。
    /// 所以這裡回路徑而不是雜湊；沒有快照的事件無從比對，直接排除。
    /// </remarks>
    public IReadOnlyList<(long Id, string SnapshotPath)> ListSnapshotCandidates(
        DateTime fromUtc, DateTime toUtc, int max)
    {
        return _store.Query(
            """
            SELECT id, snapshot_path
            FROM alarm_events
            WHERE snapshot_path IS NOT NULL
              AND TRIM(snapshot_path) != ''
              AND start_time >= $from AND start_time <= $to
            ORDER BY start_time DESC
            LIMIT $max;
            """,
            static r =>
            {
                var list = new List<(long, string)>();
                while (r.Read())
                {
                    list.Add((r.GetInt64(0), r.GetString(1)));
                }

                return list;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(fromUtc));
                cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(toUtc));
                cmd.Parameters.AddWithValue("$max", max);
            });
    }

    /// <summary>確認／取消確認事件（舊 API；同步處置狀態與軌跡，指派/備註保留）。</summary>
    public void Acknowledge(long id, bool acknowledged)
    {
        var status = acknowledged ? AlarmEventStatus.Acknowledged : AlarmEventStatus.Pending;
        var at = DateTime.UtcNow;
        _store.Execute(
            "UPDATE alarm_events SET acknowledged = $a WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$a", acknowledged ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", id);
            });
        _store.Execute(
            """
            INSERT INTO event_dispositions (event_id, status, updated_at)
            VALUES ($id, $s, $t)
            ON CONFLICT(event_id) DO UPDATE SET status = $s, updated_at = $t;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$s", status);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(at));
            });
        AppendTrail(id, status, null, null, at);
    }

    /// <summary>
    /// 確認目前所有未確認（pending）的事件；回傳確認筆數。
    /// </summary>
    /// <remarks>
    /// 實體復歸按鈕（DI）走這條路徑：只把 pending 的事件改成已確認並寫處置軌跡，
    /// 已處置（actioned／false_alarm）的事件不動，避免復歸按鈕把人工判定結果洗掉。
    /// </remarks>
    public int AcknowledgeAllPending(DateTime? changedAtUtc = null)
    {
        var at = changedAtUtc ?? DateTime.UtcNow;
        var ids = _store.Query(
            """
            SELECT a.id
            FROM alarm_events a
            LEFT JOIN event_dispositions d ON d.event_id = a.id
            WHERE COALESCE(d.status, 'pending') = $pending
            ORDER BY a.id;
            """,
            static r =>
            {
                var list = new List<long>();
                while (r.Read())
                {
                    list.Add(r.GetInt64(0));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$pending", AlarmEventStatus.Pending));

        if (ids.Count == 0)
        {
            return 0;
        }

        _store.InTransaction(() =>
        {
            foreach (var id in ids)
            {
                _store.Execute(
                    "UPDATE alarm_events SET acknowledged = 1 WHERE id = $id;",
                    cmd => cmd.Parameters.AddWithValue("$id", id));
                _store.Execute(
                    """
                    INSERT INTO event_dispositions (event_id, status, updated_at)
                    VALUES ($id, $s, $t)
                    ON CONFLICT(event_id) DO UPDATE SET status = $s, updated_at = $t;
                    """,
                    cmd =>
                    {
                        cmd.Parameters.AddWithValue("$id", id);
                        cmd.Parameters.AddWithValue("$s", AlarmEventStatus.Acknowledged);
                        cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(at));
                    });
                AppendTrail(id, AlarmEventStatus.Acknowledged, null, null, at);
            }
        });

        return ids.Count;
    }

    /// <summary>
    /// 設定事件處置（M38 §14.4）：狀態＋指派＋備註，並寫入一筆軌跡。
    /// status 非 pending 時同步 legacy acknowledged=1（LiveView 未確認計數相容）。
    /// </summary>
    public void SetDisposition(long id, string status, string? assignedTo, string? note, DateTime changedAtUtc)
    {
        if (!AlarmEventStatus.IsValid(status))
        {
            throw new ArgumentException($"無效的處置狀態：{status}", nameof(status));
        }

        _store.Execute(
            "UPDATE alarm_events SET acknowledged = $a WHERE id = $id;",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$a", status == AlarmEventStatus.Pending ? 0 : 1);
                cmd.Parameters.AddWithValue("$id", id);
            });
        _store.Execute(
            """
            INSERT INTO event_dispositions (event_id, status, assigned_to, note, updated_at)
            VALUES ($id, $s, $a, $n, $t)
            ON CONFLICT(event_id) DO UPDATE SET
                status = $s, assigned_to = $a, note = $n, updated_at = $t;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$s", status);
                cmd.Parameters.AddWithValue("$a", (object?)assignedTo ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$n", (object?)note ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(changedAtUtc));
            });
        AppendTrail(id, status, assignedTo, note, changedAtUtc);
    }

    private void AppendTrail(long id, string status, string? assignedTo, string? note, DateTime atUtc)
    {
        _store.Execute(
            """
            INSERT INTO event_disposition_trail (event_id, status, assigned_to, note, changed_at)
            VALUES ($id, $s, $a, $n, $t);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$s", status);
                cmd.Parameters.AddWithValue("$a", (object?)assignedTo ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$n", (object?)note ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$t", SqliteStore.Iso(atUtc));
            });
    }

    /// <summary>指定事件的處置軌跡（M38；由舊到新）。</summary>
    public IReadOnlyList<EventDispositionEntry> ListDispositionTrail(long eventId)
    {
        return _store.Query(
            """
            SELECT id, event_id, status, assigned_to, note, changed_at
            FROM event_disposition_trail
            WHERE event_id = $id
            ORDER BY changed_at ASC, id ASC;
            """,
            static r =>
            {
                var list = new List<EventDispositionEntry>();
                while (r.Read())
                {
                    list.Add(new EventDispositionEntry(
                        r.GetInt64(0),
                        r.GetInt64(1),
                        r.GetString(2),
                        r.IsDBNull(3) ? null : r.GetString(3),
                        r.IsDBNull(4) ? null : r.GetString(4),
                        SqliteStore.FromIso(r.GetString(5))));
                }

                return list;
            },
            cmd => cmd.Parameters.AddWithValue("$id", eventId));
    }

    /// <summary>未確認事件筆數。</summary>
    public int CountUnacknowledged()
    {
        return _store.Query(
            "SELECT COUNT(1) FROM alarm_events WHERE acknowledged = 0;",
            static r =>
            {
                r.Read();
                return r.GetInt32(0);
            });
    }

    /// <summary>事件中心查詢參數（M28：類型篩選＋分頁）。</summary>
    public sealed class QueryArgs
    {
        public int? ChannelId { get; init; }

        public string? EventType { get; init; }

        /// <summary>處置狀態篩選（M38；null／空＝不限）。</summary>
        public string? Status { get; init; }

        /// <summary>關鍵字（M56；對 detail 做 LIKE，大小寫不敏感；null／空＝不限）。</summary>
        public string? Keyword { get; init; }

        /// <summary>
        /// 事件 id 白名單（視覺搜索命中集；null 或空＝不過濾）。用 IN 參數，不串 SQL。
        /// </summary>
        public IReadOnlyList<long>? EventIds { get; init; }

        public DateTime FromUtc { get; init; }

        public DateTime ToUtc { get; init; }

        public int Limit { get; init; } = 200;

        public int Offset { get; init; }
    }

    /// <summary>組出共用 WHERE 子句（時間窗＋可選頻道＋可選類型＋可選處置狀態）。</summary>
    private List<string> BuildWhere(QueryArgs q)
    {
        var where = new List<string> { "a.start_time >= $from", "a.start_time <= $to" };
        if (q.ChannelId is int c)
        {
            where.Add("a.channel_id = $c");
        }

        if (!string.IsNullOrWhiteSpace(q.EventType))
        {
            where.Add("a.event_type = $et");
        }

        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            where.Add("COALESCE(d.status, 'pending') = $st");
        }

        if (!string.IsNullOrWhiteSpace(q.Keyword))
        {
            where.Add("a.detail LIKE $kw");
        }

        // 視覺搜索的結果集過濾（QC_Live 的 PopupVisualSearch 對齊）：比對命中的事件 id 白名單。
        // 用 IN + 參數（不串字串），空白名單＝不過濾。
        if (q.EventIds is { Count: > 0 } ids)
        {
            var names = new List<string>(ids.Count);
            for (var i = 0; i < ids.Count; i++)
            {
                names.Add($"$vid{i}");
            }

            where.Add($"a.id IN ({string.Join(", ", names)})");
        }

        return where;
    }

    private void BindWhere(QueryArgs q, SqliteCommand cmd)
    {
        cmd.Parameters.AddWithValue("$from", SqliteStore.Iso(q.FromUtc));
        cmd.Parameters.AddWithValue("$to", SqliteStore.Iso(q.ToUtc));
        if (q.ChannelId is int c)
        {
            cmd.Parameters.AddWithValue("$c", c);
        }

        if (!string.IsNullOrWhiteSpace(q.EventType))
        {
            cmd.Parameters.AddWithValue("$et", q.EventType);
        }

        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            cmd.Parameters.AddWithValue("$st", q.Status);
        }

        if (!string.IsNullOrWhiteSpace(q.Keyword))
        {
            cmd.Parameters.AddWithValue("$kw", $"%{q.Keyword}%");
        }

        if (q.EventIds is { Count: > 0 } ids)
        {
            for (var i = 0; i < ids.Count; i++)
            {
                cmd.Parameters.AddWithValue($"$vid{i}", ids[i]);
            }
        }
    }

    private static AlarmEventRecord ReadRecord(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        // §155：系統事件（門禁心跳）的 channel_id 為 NULL；對外一律呈現為頻道 0。
        ChannelId = r.IsDBNull(1) ? 0 : r.GetInt32(1),
        EventType = r.GetString(2),
        StartUtc = SqliteStore.FromIso(r.GetString(3)),
        EndUtc = r.IsDBNull(4) ? null : SqliteStore.FromIso(r.GetString(4)),
        SnapshotPath = r.IsDBNull(5) ? null : r.GetString(5),
        Detail = r.IsDBNull(6) ? null : r.GetString(6),
        Acknowledged = r.GetInt32(7) != 0,
        Status = r.IsDBNull(8) ? AlarmEventStatus.Pending : r.GetString(8),
        AssignedTo = r.IsDBNull(9) ? null : r.GetString(9),
        Note = r.IsDBNull(10) ? null : r.GetString(10),
    };

    /// <summary>依 QueryArgs（類型／頻道／時間窗／頁）列出事件，由新到舊。</summary>
    public IReadOnlyList<AlarmEventRecord> ListByQuery(QueryArgs q)
    {
        var where = BuildWhere(q);
        var sql = string.Join(" AND ", where);
        return _store.Query(
            $"""
            SELECT a.id, a.channel_id, a.event_type, a.start_time, a.end_time, a.snapshot_path, a.detail, a.acknowledged,
                   COALESCE(d.status, 'pending'), d.assigned_to, d.note
            FROM alarm_events a
            LEFT JOIN event_dispositions d ON d.event_id = a.id
            WHERE {sql}
            ORDER BY a.start_time DESC
            LIMIT {Math.Max(1, q.Limit)} OFFSET {Math.Max(0, q.Offset)};
            """,
            r =>
            {
                var list = new List<AlarmEventRecord>();
                while (r.Read())
                {
                    list.Add(ReadRecord(r));
                }

                return list;
            },
            cmd => BindWhere(q, cmd));
    }

    /// <summary>同 ListByQuery 條件的總筆數（分頁計數用；忽略 Limit/Offset）。</summary>
    public int CountByQuery(QueryArgs q)
    {
        var where = BuildWhere(q);
        var sql = string.Join(" AND ", where);
        return _store.Query(
            $"""
            SELECT COUNT(1)
            FROM alarm_events a
            LEFT JOIN event_dispositions d ON d.event_id = a.id
            WHERE {sql};
            """,
            static r =>
            {
                r.Read();
                return r.GetInt32(0);
            },
            cmd => BindWhere(q, cmd));
    }

    /// <summary>既有事件類型清單（去重、排序）。</summary>
    public IReadOnlyList<string> ListEventTypes()
    {
        return _store.Query(
            "SELECT DISTINCT event_type FROM alarm_events ORDER BY event_type;",
            static r =>
            {
                var list = new List<string>();
                while (r.Read())
                {
                    list.Add(r.GetString(0));
                }

                return list;
            });
    }

    /// <summary>指定頻道最新一筆尚未結束（end_time IS NULL）的離線事件。</summary>
    public OpenOfflineEvent? FindOpenOffline(int channelId)
    {
        return _store.Query(
            """
            SELECT id, start_time
            FROM alarm_events
            WHERE channel_id = $c AND event_type = 'offline' AND end_time IS NULL
            ORDER BY id DESC
            LIMIT 1;
            """,
            static r =>
            {
                if (!r.Read())
                {
                    return null;
                }

                return new OpenOfflineEvent(r.GetInt64(0), SqliteStore.FromIso(r.GetString(1)));
            },
            cmd => cmd.Parameters.AddWithValue("$c", channelId));
    }

    /// <summary>收斂所有尚未結束的事件（App 啟動時呼叫；上次離線已因關閉而結束）。</summary>
    public void CloseOpenEvents(DateTime endUtc)
    {
        _store.Execute(
            "UPDATE alarm_events SET end_time = $e WHERE end_time IS NULL;",
            cmd => cmd.Parameters.AddWithValue("$e", SqliteStore.Iso(endUtc)));
    }

    /// <summary>移除早於截止點之警報事件（M133 保留策略；子表 CASCADE、FTS trigger 同步）。</summary>
    public long DeleteOlderThan(DateTime cutoffUtc)
    {
        return _store.Query(
            """
            DELETE FROM alarm_events WHERE start_time < $cut;
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$cut", SqliteStore.Iso(cutoffUtc)));
    }
}