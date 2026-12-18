namespace HeliVMS.Storage;

/// <summary>
/// 可重用的 SOP 動作群組（§17）：一組有序動作，規則可用 <see cref="IoActionKind.Sop"/> 動作展開。
/// </summary>
/// <remarks>
/// <see cref="Steps"/> 重用 <see cref="IoRuleActionRecord"/>，其中 <c>RuleId</c> 是群組 Id。
/// SOP 刻意不是腳本語言：沒有條件、迴圈或變數，只是把常用的動作序列存起來。
/// </remarks>
public sealed record IoSopGroupRecord(
    long Id,
    string Name,
    string Comment = "",
    IReadOnlyList<IoRuleActionRecord>? Steps = null);

/// <summary>SOP 動作群組與步驟存取（§17）。</summary>
public sealed class IoSopRepository
{
    private const string StepColumns =
        """
        id, group_id, seq, action_kind, output_port_id, event_type, target_channel_id,
        link_fullscreen, link_snapshot, link_map, sound_path, reset_seconds, output_seconds,
        delay_ms, param, sop_group_id
        """;

    private readonly SqliteStore _store;

    public IoSopRepository(SqliteStore store)
    {
        _store = store;
    }

    /// <summary>建立一個 SOP 群組與其有序步驟；回傳群組 Id。</summary>
    public long Add(string name, string? comment, IReadOnlyList<IoRuleActionRecord> steps)
    {
        Validate(name, steps);

        long groupId = 0;
        _store.InTransaction(() =>
        {
            groupId = _store.Query(
                """
                INSERT INTO io_sop_groups (name, comment) VALUES ($name, $comment);
                SELECT last_insert_rowid();
                """,
                static r =>
                {
                    r.Read();
                    return r.GetInt64(0);
                },
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$name", name.Trim());
                    cmd.Parameters.AddWithValue("$comment", comment?.Trim() ?? string.Empty);
                });

            InsertSteps(groupId, steps);
        });

        return groupId;
    }

    /// <summary>整批更新 SOP 群組名稱、備註與步驟；回傳是否實際存在。</summary>
    public bool Update(long id, string name, string? comment, IReadOnlyList<IoRuleActionRecord> steps)
    {
        Validate(name, steps);

        var updated = false;
        _store.InTransaction(() =>
        {
            updated = _store.Query(
                """
                UPDATE io_sop_groups SET name = $name, comment = $comment WHERE id = $id;
                SELECT changes();
                """,
                static r => r.Read() && r.GetInt32(0) > 0,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$id", id);
                    cmd.Parameters.AddWithValue("$name", name.Trim());
                    cmd.Parameters.AddWithValue("$comment", comment?.Trim() ?? string.Empty);
                });

            if (!updated)
            {
                return;
            }

            _store.Execute("DELETE FROM io_sop_steps WHERE group_id = $id;",
                cmd => cmd.Parameters.AddWithValue("$id", id));
            InsertSteps(id, steps);
        });

        return updated;
    }

    /// <summary>刪除 SOP 群組（連同步驟）；回傳是否實際存在。</summary>
    public bool Delete(long id)
    {
        var deleted = false;
        _store.InTransaction(() =>
        {
            _store.Execute("DELETE FROM io_sop_steps WHERE group_id = $id;",
                cmd => cmd.Parameters.AddWithValue("$id", id));
            deleted = _store.Query(
                "DELETE FROM io_sop_groups WHERE id = $id; SELECT changes();",
                static r => r.Read() && r.GetInt32(0) > 0,
                cmd => cmd.Parameters.AddWithValue("$id", id));
        });

        return deleted;
    }

    /// <summary>全部 SOP 群組（附有序步驟），按 Id 排序。</summary>
    public IReadOnlyList<IoSopGroupRecord> List()
    {
        var groups = _store.Query(
            "SELECT id, name, comment FROM io_sop_groups ORDER BY id;",
            static reader =>
            {
                var list = new List<IoSopGroupRecord>();
                while (reader.Read())
                {
                    list.Add(new IoSopGroupRecord(
                        reader.GetInt64(0),
                        reader.GetString(1),
                        reader.IsDBNull(2) ? string.Empty : reader.GetString(2)));
                }

                return list;
            });

        if (groups.Count == 0)
        {
            return groups;
        }

        var allSteps = _store.Query(
            $"SELECT {StepColumns} FROM io_sop_steps ORDER BY group_id, seq, id;",
            ReadSteps);
        var byGroup = allSteps.GroupBy(s => s.RuleId).ToDictionary(g => g.Key, g => (IReadOnlyList<IoRuleActionRecord>)g.ToList());
        return groups
            .Select(g => g with
            {
                Steps = byGroup.TryGetValue(g.Id, out var steps) ? steps : [],
            })
            .ToList();
    }

    /// <summary>取得單一 SOP 群組（附有序步驟）；不存在回 <c>null</c>。</summary>
    public IoSopGroupRecord? Get(long id)
    {
        var group = _store.Query(
            "SELECT id, name, comment FROM io_sop_groups WHERE id = $id;",
            static reader =>
            {
                if (!reader.Read())
                {
                    return null;
                }

                return new IoSopGroupRecord(
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? string.Empty : reader.GetString(2));
            },
            cmd => cmd.Parameters.AddWithValue("$id", id));
        if (group is null)
        {
            return null;
        }

        return group with { Steps = ListSteps(id) };
    }

    /// <summary>指定群組的有序步驟。</summary>
    public IReadOnlyList<IoRuleActionRecord> ListSteps(long groupId)
    {
        return _store.Query(
            $"SELECT {StepColumns} FROM io_sop_steps WHERE group_id = $gid ORDER BY seq, id;",
            ReadSteps,
            cmd => cmd.Parameters.AddWithValue("$gid", groupId));
    }

    private static void Validate(string name, IReadOnlyList<IoRuleActionRecord> steps)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("SOP 群組名稱不可空白。", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count == 0)
        {
            throw new ArgumentException("SOP 群組至少需要一個步驟。", nameof(steps));
        }

        foreach (var step in steps)
        {
            IoRuleRepository.ValidateAction(step);
        }
    }

    private void InsertSteps(long groupId, IReadOnlyList<IoRuleActionRecord> steps)
    {
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            _store.Execute(
                """
                INSERT INTO io_sop_steps (group_id, seq, action_kind, output_port_id, event_type, target_channel_id,
                                          link_fullscreen, link_snapshot, link_map, sound_path, reset_seconds, output_seconds,
                                          delay_ms, param, sop_group_id)
                VALUES ($gid, $seq, $ak, $op, $et, $tc, $lf, $ls, $lm, $sp, $rs, $os, $dm, $pa, $sg);
                """,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$gid", groupId);
                    cmd.Parameters.AddWithValue("$seq", index);
                    cmd.Parameters.AddWithValue("$ak", IoRuleRepository.ActionKindText(step.ActionKind));
                    cmd.Parameters.AddWithValue("$op", step.OutputPortId ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("$et", step.EventType ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("$tc", step.TargetChannelId ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("$lf", step.LinkFullscreen ? 1 : 0);
                    cmd.Parameters.AddWithValue("$ls", step.LinkSnapshot ? 1 : 0);
                    cmd.Parameters.AddWithValue("$lm", step.LinkMap ? 1 : 0);
                    cmd.Parameters.AddWithValue("$sp", step.SoundPath ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("$rs", step.ResetSeconds);
                    cmd.Parameters.AddWithValue("$os", step.OutputSeconds);
                    cmd.Parameters.AddWithValue("$dm", step.DelayMs);
                    cmd.Parameters.AddWithValue("$pa", step.Param ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("$sg", step.SopGroupId ?? (object)DBNull.Value);
                });
        }
    }

    private static IReadOnlyList<IoRuleActionRecord> ReadSteps(Microsoft.Data.Sqlite.SqliteDataReader reader)
    {
        var list = new List<IoRuleActionRecord>();
        while (reader.Read())
        {
            list.Add(new IoRuleActionRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt32(2),
                IoRuleRepository.ActionKindFromText(reader.GetString(3)),
                reader.IsDBNull(4) ? null : reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetInt32(6),
                reader.GetInt32(7) != 0,
                reader.GetInt32(8) != 0,
                reader.GetInt32(9) != 0,
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.GetInt32(11),
                reader.GetInt32(12),
                reader.GetInt32(13),
                reader.IsDBNull(14) ? null : reader.GetString(14),
                reader.IsDBNull(15) ? null : reader.GetInt64(15)));
        }

        return list;
    }
}
