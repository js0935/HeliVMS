using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage;

/// <summary>
/// 門連鎖／聯動（§103，Pongee 的 <c>DoorConnect</c>）：來源門發生事件時，對目標門下 <c>lock</c> 或 <c>unlock</c>。
/// 同一組 (source, target, mode) 唯一。
/// </summary>
public sealed record AccessDoorLink(long Id, long SourceDoorId, long TargetDoorId, string Mode, bool Enabled);

/// <summary>連動要下的一道命令（§103）：對哪道門、下什麼模式。</summary>
public sealed record AccessDoorLinkCommand(long TargetDoorId, string Mode);

/// <summary>門連鎖／聯動倉儲（§103，SqliteStore v63）。</summary>
public sealed class AccessDoorLinkRepository
{
    private readonly SqliteStore _store;

    public AccessDoorLinkRepository(SqliteStore store) => _store = store;

    public long Add(long sourceDoorId, long targetDoorId, string mode = "unlock", bool enabled = true)
    {
        if (sourceDoorId == targetDoorId)
        {
            throw new ArgumentException("來源門與目標門不能是同一道門。", nameof(targetDoorId));
        }

        var normalizedMode = NormalizeMode(mode);
        _store.Execute(
            """
            INSERT INTO access_door_links (source_door_id, target_door_id, mode, enabled)
            VALUES ($s, $t, $m, $e);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", sourceDoorId);
                cmd.Parameters.AddWithValue("$t", targetDoorId);
                cmd.Parameters.AddWithValue("$m", normalizedMode);
                cmd.Parameters.AddWithValue("$e", enabled ? 1 : 0);
            });
        return _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
    }

    public void Delete(long id) =>
        _store.Execute("DELETE FROM access_door_links WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));

    public IReadOnlyList<AccessDoorLink> List() =>
        _store.Query(
            "SELECT id, source_door_id, target_door_id, mode, enabled FROM access_door_links ORDER BY id;",
            static r =>
            {
                var rows = new List<AccessDoorLink>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    /// <summary>某道來源門的連動（預設只回啟用中的）。</summary>
    public IReadOnlyList<AccessDoorLink> ListBySource(long sourceDoorId, bool onlyEnabled = true) =>
        _store.Query(
            """
            SELECT id, source_door_id, target_door_id, mode, enabled
            FROM access_door_links
            WHERE source_door_id = $s AND ($all = 1 OR enabled = 1)
            ORDER BY id;
            """,
            static r =>
            {
                var rows = new List<AccessDoorLink>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            },
            cmd =>
            {
                cmd.Parameters.AddWithValue("$s", sourceDoorId);
                cmd.Parameters.AddWithValue("$all", onlyEnabled ? 0 : 1);
            });

    internal static string NormalizeMode(string? mode)
    {
        var text = mode?.Trim().ToLowerInvariant();
        if (text is "lock" or "unlock")
        {
            return text;
        }

        throw new ArgumentException("連動模式只能是 lock 或 unlock。", nameof(mode));
    }

    private static AccessDoorLink Read(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetInt32(4) != 0);
}

/// <summary>
/// 門連動解析（§103，純函式）：來源門發生事件時要對哪些門下什麼命令。
/// 只回啟用中的連動、依 id 排序（決定性，測試可比對）；實際執行（送命令）等接上輪詢器再做。
/// </summary>
public static class AccessDoorLinkResolver
{
    public static IReadOnlyList<AccessDoorLinkCommand> Resolve(IReadOnlyList<AccessDoorLink> links, long sourceDoorId)
    {
        ArgumentNullException.ThrowIfNull(links);
        var result = new List<AccessDoorLinkCommand>();
        foreach (var link in links)
        {
            if (link.Enabled && link.SourceDoorId == sourceDoorId)
            {
                result.Add(new AccessDoorLinkCommand(link.TargetDoorId, link.Mode));
            }
        }

        return result;
    }
}
