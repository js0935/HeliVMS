namespace HeliVMS.Storage;

/// <summary>動作鏈動作類型（M74，§14.1 #16；§17 擴充為 QCV8001 Action 語意的有序多動作）。</summary>
public enum IoActionKind
{
    /// <summary>產生警報事件（App 端落 alarm_events）。</summary>
    Alarm,

    /// <summary>切換一顆 DO 輸出的邏輯狀態（反相）。</summary>
    ToggleDo,

    /// <summary>產生警報事件並交主視窗的 RouteAlarm 進入事件平面與通知政策。</summary>
    RouteAlarm,

    /// <summary>把指定攝影機帶到監看牆（可全螢幕）。</summary>
    BringToWall,

    /// <summary>對指定攝影機截圖存證。</summary>
    Snapshot,

    /// <summary>主機播放警報音檔。</summary>
    Sound,

    /// <summary>開啟電子地圖（可定位到指定攝影機）。</summary>
    MapFocus,

    /// <summary>N 秒後還原畫面佈局。</summary>
    ResetLayout,

    /// <summary>移動指定攝影機到 PTZ 預設點。</summary>
    PtzPreset,

    /// <summary>送出通知（沿用 NotificationService）。</summary>
    Notify,

    /// <summary>展開可重用的 SOP 動作群組。</summary>
    Sop,

    /// <summary>確認目前未確認警報並清除事件規則鎖存（實體復歸按鈕）。</summary>
    AcknowledgeAlarms,

    /// <summary>消防／緊急全開（§167）：對全部或指定互鎖門組的門送開門命令（Param：all 或 group:N）。</summary>
    AccessEmergency,
}

/// <summary>IO 連動規則的觸發語意（§17）。</summary>
public enum IoTriggerMode
{
    /// <summary>只在邏輯值上升沿（false→true）觸發（舊行為，預設）。</summary>
    Edge,

    /// <summary>邏輯值為真期間每次饋入都視為可觸發（Follow；受冷卻節流）。</summary>
    Level,
}

/// <summary>
/// 一筆動作鏈規則（M74）：DI 邏輯上昇沿滿足冷卻→產生 Alarm 事件或切換指定 DO。
/// </summary>
/// <remarks>
/// <para>
/// 「觸發後要做什麼」的警報動作（Link* 欄位）由警報中心設定；接點本身在設定中心 → IO 登記。
/// 這是對照 Home Assistant「裝置／實體」與「自動化」分離的設計：接點頁不兼管規則。
/// </para>
/// <para>
/// <see cref="LinkChannelId"/>／<see cref="LinkFullscreen"/>／<see cref="LinkSnapshot"/>／
/// <see cref="LinkSoundPath"/>／<see cref="LinkMap"/> 是畫面側的連動（由 App 層執行）；
/// <see cref="OutputSeconds"/> 是繼電器輸出秒數（>0 ＝輸出 N 秒後自動復歸，由宿主層計時）；
/// <see cref="ResetSeconds"/> 是畫面復歸秒數（0＝不自動恢復）。
/// </para>
/// <para>
/// §17 起 <see cref="Actions"/> 為有序動作清單（來源 <c>io_rule_actions</c>）；舊資料列
/// （沒有子列）由舊欄位合成一筆 legacy 動作，呼叫端不必分辨新舊。
/// </para>
/// </remarks>
public sealed record IoRuleRecord(
    long Id,
    long InputPortId,
    IoActionKind ActionKind,
    long? OutputPortId,
    string? EventType,
    int RetriggerSec,
    bool Enabled,
    int? LinkChannelId = null,
    bool LinkFullscreen = false,
    bool LinkSnapshot = false,
    string? LinkSoundPath = null,
    bool LinkMap = false,
    int ResetSeconds = 0,
    int OutputSeconds = 0,
    IoTriggerMode TriggerMode = IoTriggerMode.Edge,
    IReadOnlyList<IoRuleActionRecord>? Actions = null);

/// <summary>
/// 規則（或 SOP 群組）底下的一個有序動作（§17）。
/// </summary>
/// <remarks>
/// <see cref="RuleId"/> 在規則動作時是 <c>io_rules.id</c>，在 SOP 步驟時是 <c>io_sop_groups.id</c>。
/// <see cref="Seq"/> 由儲存層依清單順序重編（0 起算）。<see cref="DelayMs"/> 是執行此動作前等待的毫秒數。
/// </remarks>
public sealed record IoRuleActionRecord(
    long Id,
    long RuleId,
    int Seq,
    IoActionKind ActionKind,
    long? OutputPortId = null,
    string? EventType = null,
    int? TargetChannelId = null,
    bool LinkFullscreen = false,
    bool LinkSnapshot = false,
    bool LinkMap = false,
    string? SoundPath = null,
    int ResetSeconds = 0,
    int OutputSeconds = 0,
    int DelayMs = 0,
    string? Param = null,
    long? SopGroupId = null);

/// <summary>感測器動作鏈規則存取（M74，§14.1 #16；§17 多動作與觸發語意）。</summary>
public sealed class IoRuleRepository
{
    private const string RuleColumns =
        """
        id, input_port_id, action_kind, output_port_id, event_type, retrigger_sec, enabled,
        link_channel_id, link_fullscreen, link_snapshot, link_sound_path, link_map,
        reset_seconds, output_seconds, trigger_mode
        """;

    private const string ActionColumns =
        """
        id, rule_id, seq, action_kind, output_port_id, event_type, target_channel_id,
        link_fullscreen, link_snapshot, link_map, sound_path, reset_seconds, output_seconds,
        delay_ms, param, sop_group_id
        """;

    private readonly SqliteStore _store;

    public IoRuleRepository(SqliteStore store)
    {
        _store = store;
    }

    /// <summary>建立一條舊式單動作規則；輸入埠須存在。回傳 Id。</summary>
    /// <remarks>
    /// §17 相容入口：除了寫入 <c>io_rules</c> 舊欄位，也會同步寫入一筆對應的
    /// <c>io_rule_actions</c> 子列（保留原動作與所有 Link* 欄位），讓新舊讀取路徑看到同一件事。
    /// </remarks>
    public long Add(
        long inputPortId,
        IoActionKind actionKind,
        long? outputPortId,
        string? eventType,
        int retriggerSec = 30,
        bool enabled = true,
        int? linkChannelId = null,
        bool linkFullscreen = false,
        bool linkSnapshot = false,
        string? linkSoundPath = null,
        bool linkMap = false,
        int resetSeconds = 0,
        int outputSeconds = 0)
    {
        Validate(inputPortId, actionKind, outputPortId, eventType, retriggerSec);

        long ruleId = 0;
        _store.InTransaction(() =>
        {
            ruleId = _store.Query(
                """
                INSERT INTO io_rules (input_port_id, action_kind, output_port_id, event_type, retrigger_sec, enabled,
                                      link_channel_id, link_fullscreen, link_snapshot, link_sound_path, link_map,
                                      reset_seconds, output_seconds)
                VALUES ($i, $a, $o, $e, $r, $n, $lc, $lf, $ls, $lsp, $lm, $rs, $os);
                SELECT last_insert_rowid();
                """,
                static r =>
                {
                    r.Read();
                    return r.GetInt64(0);
                },
                cmd =>
                {
                    Fill(cmd, inputPortId, actionKind, outputPortId, eventType, retriggerSec, enabled,
                        linkChannelId, linkFullscreen, linkSnapshot, linkSoundPath, linkMap, resetSeconds, outputSeconds);
                });

            var legacy = new IoRuleActionRecord(
                0, ruleId, 0, actionKind, outputPortId, eventType, linkChannelId,
                linkFullscreen, linkSnapshot, linkMap, linkSoundPath, resetSeconds, outputSeconds);
            InsertAction(ruleId, 0, legacy);
        });

        return ruleId;
    }

    /// <summary>建立一條含有序多動作的新式規則；回傳 Id。</summary>
    public long Add(
        long inputPortId,
        IReadOnlyList<IoRuleActionRecord> actions,
        IoTriggerMode triggerMode = IoTriggerMode.Edge,
        int retriggerSec = 30,
        bool enabled = true)
    {
        ValidateRuleHeader(inputPortId, retriggerSec);
        ArgumentNullException.ThrowIfNull(actions);
        ValidateActions(actions);

        var primary = actions[0];
        long ruleId = 0;
        _store.InTransaction(() =>
        {
            ruleId = _store.Query(
                """
                INSERT INTO io_rules (input_port_id, action_kind, output_port_id, event_type, retrigger_sec, enabled,
                                      link_channel_id, link_fullscreen, link_snapshot, link_sound_path, link_map,
                                      reset_seconds, output_seconds, trigger_mode)
                VALUES ($i, $a, $o, $e, $r, $n, $lc, $lf, $ls, $lsp, $lm, $rs, $os, $tm);
                SELECT last_insert_rowid();
                """,
                static r =>
                {
                    r.Read();
                    return r.GetInt64(0);
                },
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$i", inputPortId);
                    cmd.Parameters.AddWithValue("$r", retriggerSec);
                    cmd.Parameters.AddWithValue("$n", enabled ? 1 : 0);
                    cmd.Parameters.AddWithValue("$tm", TriggerModeText(triggerMode));
                    FillActionColumns(cmd, primary);
                });

            InsertActions(ruleId, actions);
        });

        return ruleId;
    }

    /// <summary>全部規則，按輸入埠排序；每筆都帶有序動作清單（舊列由舊欄位合成）。</summary>
    public IReadOnlyList<IoRuleRecord> List()
    {
        var rules = _store.Query(
            $"SELECT {RuleColumns} FROM io_rules ORDER BY input_port_id, id;",
            ReadRecords);
        return WithActions(rules);
    }

    /// <summary>指定 DI 埠之規則，按 Id 排序；每筆都帶有序動作清單。</summary>
    public IReadOnlyList<IoRuleRecord> ListByInput(long inputPortId)
    {
        var rules = _store.Query(
            $"SELECT {RuleColumns} FROM io_rules WHERE input_port_id = $i ORDER BY id;",
            ReadRecords,
            cmd => cmd.Parameters.AddWithValue("$i", inputPortId));
        return WithActions(rules);
    }

    /// <summary>指定規則實際儲存的動作子列（按 seq 排序；沒有子列時回空清單）。</summary>
    public IReadOnlyList<IoRuleActionRecord> ListActions(long ruleId)
    {
        return _store.Query(
            $"SELECT {ActionColumns} FROM io_rule_actions WHERE rule_id = $rid ORDER BY seq, id;",
            ReadActions,
            cmd => cmd.Parameters.AddWithValue("$rid", ruleId));
    }

    /// <summary>
    /// 整批取代某規則的動作子列（依傳入清單順序重編 seq），同步把第一筆寫回舊欄位。
    /// </summary>
    public IReadOnlyList<IoRuleActionRecord> ReplaceActions(
        long ruleId,
        IReadOnlyList<IoRuleActionRecord> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ValidateActions(actions);

        var saved = Array.Empty<IoRuleActionRecord>();
        _store.InTransaction(() =>
        {
            var exists = _store.Query(
                "SELECT EXISTS(SELECT 1 FROM io_rules WHERE id = $id);",
                static r =>
                {
                    r.Read();
                    return r.GetInt32(0) == 1;
                },
                cmd => cmd.Parameters.AddWithValue("$id", ruleId));
            if (!exists)
            {
                throw new InvalidOperationException($"規則 {ruleId} 不存在。");
            }

            _store.Execute("DELETE FROM io_rule_actions WHERE rule_id = $rid;",
                cmd => cmd.Parameters.AddWithValue("$rid", ruleId));
            InsertActions(ruleId, actions);
            SyncPrimaryActionColumns(ruleId, actions[0]);
            saved = ListActions(ruleId).ToArray();
        });

        return saved;
    }

    /// <summary>刪除規則（連同動作子列）；回傳是否實際存在。</summary>
    public bool Delete(long id)
    {
        _store.InTransaction(() =>
        {
            _store.Execute("DELETE FROM io_rule_actions WHERE rule_id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
            _store.Execute("DELETE FROM io_rules WHERE id = $id;", cmd => cmd.Parameters.AddWithValue("$id", id));
        });
        return true;
    }

    /// <summary>
    /// 更新一條舊式單動作規則（整列覆寫）；回傳是否實際存在。
    /// </summary>
    /// <remarks>
    /// 規則在警報中心編輯，引擎由 <c>IoRuleHost.Reload</c> 重建——這裡只管存取，
    /// 不負責讓執行中的監視器生效。§17 起同步以這筆 legacy 動作取代子表內容。
    /// </remarks>
    public bool Update(
        long id,
        long inputPortId,
        IoActionKind actionKind,
        long? outputPortId,
        string? eventType,
        int retriggerSec,
        bool enabled,
        int? linkChannelId = null,
        bool linkFullscreen = false,
        bool linkSnapshot = false,
        string? linkSoundPath = null,
        bool linkMap = false,
        int resetSeconds = 0,
        int outputSeconds = 0)
    {
        Validate(inputPortId, actionKind, outputPortId, eventType, retriggerSec);

        var updated = false;
        _store.InTransaction(() =>
        {
            updated = _store.Query(
                """
                UPDATE io_rules
                SET input_port_id = $i, action_kind = $a, output_port_id = $o,
                    event_type = $e, retrigger_sec = $r, enabled = $n,
                    link_channel_id = $lc, link_fullscreen = $lf, link_snapshot = $ls,
                    link_sound_path = $lsp, link_map = $lm, reset_seconds = $rs, output_seconds = $os
                WHERE id = $id;
                SELECT changes();
                """
                ,static r => r.Read() && r.GetInt32(0) > 0,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$id", id);
                    Fill(cmd, inputPortId, actionKind, outputPortId, eventType, retriggerSec, enabled,
                        linkChannelId, linkFullscreen, linkSnapshot, linkSoundPath, linkMap, resetSeconds, outputSeconds);
                });

            if (!updated)
            {
                return;
            }

            var legacy = new IoRuleActionRecord(
                0, id, 0, actionKind, outputPortId, eventType, linkChannelId,
                linkFullscreen, linkSnapshot, linkMap, linkSoundPath, resetSeconds, outputSeconds);
            _store.Execute("DELETE FROM io_rule_actions WHERE rule_id = $rid;",
                cmd => cmd.Parameters.AddWithValue("$rid", id));
            InsertAction(id, 0, legacy);
        });

        return updated;
    }

    /// <summary>更新一條新式規則（有序多動作與觸發語意）；回傳是否實際存在。</summary>
    public bool Update(
        long id,
        long inputPortId,
        IReadOnlyList<IoRuleActionRecord> actions,
        IoTriggerMode triggerMode = IoTriggerMode.Edge,
        int retriggerSec = 30,
        bool enabled = true)
    {
        ValidateRuleHeader(inputPortId, retriggerSec);
        ArgumentNullException.ThrowIfNull(actions);
        ValidateActions(actions);

        var primary = actions[0];
        var updated = false;
        _store.InTransaction(() =>
        {
            updated = _store.Query(
                """
                UPDATE io_rules
                SET input_port_id = $i, action_kind = $a, output_port_id = $o,
                    event_type = $e, retrigger_sec = $r, enabled = $n,
                    link_channel_id = $lc, link_fullscreen = $lf, link_snapshot = $ls,
                    link_sound_path = $lsp, link_map = $lm, reset_seconds = $rs, output_seconds = $os,
                    trigger_mode = $tm
                WHERE id = $id;
                SELECT changes();
                """,
                static r => r.Read() && r.GetInt32(0) > 0,
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$id", id);
                    cmd.Parameters.AddWithValue("$i", inputPortId);
                    cmd.Parameters.AddWithValue("$r", retriggerSec);
                    cmd.Parameters.AddWithValue("$n", enabled ? 1 : 0);
                    cmd.Parameters.AddWithValue("$tm", TriggerModeText(triggerMode));
                    FillActionColumns(cmd, primary);
                });

            if (!updated)
            {
                return;
            }

            _store.Execute("DELETE FROM io_rule_actions WHERE rule_id = $rid;",
                cmd => cmd.Parameters.AddWithValue("$rid", id));
            InsertActions(id, actions);
        });

        return updated;
    }

    /// <summary>只切換啟用／停用（警報中心列表的開關；不動其他欄位）。</summary>
    public bool SetEnabled(long id, bool enabled)
    {
        return _store.Query(
            "UPDATE io_rules SET enabled = $n WHERE id = $id; SELECT changes();",
            static r => r.Read() && r.GetInt32(0) > 0,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$n", enabled ? 1 : 0);
            });
    }

    /// <summary>Add／Update 共用的參數填法（同一口徑，兩邊不會漂移）。</summary>
    private static void Fill(
        Microsoft.Data.Sqlite.SqliteCommand cmd,
        long inputPortId,
        IoActionKind actionKind,
        long? outputPortId,
        string? eventType,
        int retriggerSec,
        bool enabled,
        int? linkChannelId,
        bool linkFullscreen,
        bool linkSnapshot,
        string? linkSoundPath,
        bool linkMap,
        int resetSeconds,
        int outputSeconds)
    {
        cmd.Parameters.AddWithValue("$i", inputPortId);
        cmd.Parameters.AddWithValue("$a", ActionKindText(actionKind));
        cmd.Parameters.AddWithValue("$o", outputPortId ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$e", eventType ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$r", retriggerSec);
        cmd.Parameters.AddWithValue("$n", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$lc", (object?)linkChannelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lf", linkFullscreen ? 1 : 0);
        cmd.Parameters.AddWithValue("$ls", linkSnapshot ? 1 : 0);
        cmd.Parameters.AddWithValue("$lsp", (object?)linkSoundPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lm", linkMap ? 1 : 0);
        cmd.Parameters.AddWithValue("$rs", resetSeconds);
        cmd.Parameters.AddWithValue("$os", outputSeconds);
    }

    /// <summary>把一筆動作的主要欄位綁進舊欄位參數（$a/$o/$e/$lc/$lf/$ls/$lsp/$lm/$rs/$os）。</summary>
    private static void FillActionColumns(Microsoft.Data.Sqlite.SqliteCommand cmd, IoRuleActionRecord action)
    {
        cmd.Parameters.AddWithValue("$a", ActionKindText(action.ActionKind));
        cmd.Parameters.AddWithValue("$o", action.OutputPortId ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$e", action.EventType ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$lc", (object?)action.TargetChannelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lf", action.LinkFullscreen ? 1 : 0);
        cmd.Parameters.AddWithValue("$ls", action.LinkSnapshot ? 1 : 0);
        cmd.Parameters.AddWithValue("$lsp", (object?)action.SoundPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lm", action.LinkMap ? 1 : 0);
        cmd.Parameters.AddWithValue("$rs", action.ResetSeconds);
        cmd.Parameters.AddWithValue("$os", action.OutputSeconds);
    }

    /// <summary>規則欄位的共同檢查（Add／Update 同一口徑，不合法就擋在儲存之前）。</summary>
    private static void Validate(
        long inputPortId,
        IoActionKind actionKind,
        long? outputPortId,
        string? eventType,
        int retriggerSec)
    {
        ValidateRuleHeader(inputPortId, retriggerSec);
        ValidateActionKind(actionKind, outputPortId, eventType);
    }

    private static void ValidateRuleHeader(long inputPortId, int retriggerSec)
    {
        if (inputPortId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(inputPortId), "輸入埠 Id 須為正整數。");
        }

        if (retriggerSec < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(retriggerSec), "冷卻秒數不可為負。");
        }
    }

    private static void ValidateActionKind(IoActionKind actionKind, long? outputPortId, string? eventType)
    {
        if (actionKind == IoActionKind.ToggleDo && outputPortId is null)
        {
            throw new ArgumentException("ToggleDo 動作須指定輸出埠。", nameof(outputPortId));
        }

        if (actionKind == IoActionKind.Alarm && string.IsNullOrWhiteSpace(eventType))
        {
            throw new ArgumentException("Alarm 動作須指定事件類型。", nameof(eventType));
        }
    }

    private static void ValidateActions(IReadOnlyList<IoRuleActionRecord> actions)
    {
        if (actions.Count == 0)
        {
            throw new ArgumentException("規則至少需要一個動作。", nameof(actions));
        }

        foreach (var action in actions)
        {
            ValidateAction(action);
        }
    }

    /// <summary>單一動作驗證（規則動作與 SOP 步驟共用同一口徑）。</summary>
    internal static void ValidateAction(IoRuleActionRecord action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (action.DelayMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(action), "動作延遲不可為負。");
        }

        if (action.OutputSeconds < 0 || action.ResetSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(action), "輸出與復歸秒數不可為負。");
        }

        switch (action.ActionKind)
        {
            case IoActionKind.Alarm:
                if (string.IsNullOrWhiteSpace(action.EventType))
                {
                    throw new ArgumentException("Alarm 動作須指定事件類型。", nameof(action.EventType));
                }

                break;

            case IoActionKind.RouteAlarm:
                if (string.IsNullOrWhiteSpace(action.EventType))
                {
                    throw new ArgumentException("RouteAlarm 動作須指定事件類型。", nameof(action.EventType));
                }

                break;

            case IoActionKind.ToggleDo:
                if (action.OutputPortId is null)
                {
                    throw new ArgumentException("ToggleDo 動作須指定輸出埠。", nameof(action.OutputPortId));
                }

                break;

            case IoActionKind.BringToWall:
                if (action.TargetChannelId is not > 0)
                {
                    throw new ArgumentException("帶畫面動作須指定攝影機頻道。", nameof(action.TargetChannelId));
                }

                break;

            case IoActionKind.Snapshot:
                if (action.TargetChannelId is not > 0)
                {
                    throw new ArgumentException("截圖動作須指定攝影機頻道。", nameof(action.TargetChannelId));
                }

                break;

            case IoActionKind.Sound:
                if (string.IsNullOrWhiteSpace(action.SoundPath))
                {
                    throw new ArgumentException("播音動作須指定音訊檔路徑。", nameof(action.SoundPath));
                }

                break;

            case IoActionKind.MapFocus:
                break;

            case IoActionKind.ResetLayout:
                if (action.ResetSeconds <= 0)
                {
                    throw new ArgumentException("復歸動作的秒數須大於 0。", nameof(action.ResetSeconds));
                }

                break;

            case IoActionKind.PtzPreset:
                if (action.TargetChannelId is not > 0 || string.IsNullOrWhiteSpace(action.Param))
                {
                    throw new ArgumentException("PTZ 預設點動作須指定攝影機頻道與預設點名稱。", nameof(action));
                }

                break;

            case IoActionKind.Notify:
                if (string.IsNullOrWhiteSpace(action.Param))
                {
                    throw new ArgumentException("通知動作須指定訊息內容。", nameof(action.Param));
                }

                break;

            case IoActionKind.Sop:
                if (action.SopGroupId is not > 0)
                {
                    throw new ArgumentException("SOP 動作須指定動作群組。", nameof(action.SopGroupId));
                }

                break;

            case IoActionKind.AcknowledgeAlarms:
                break;

            case IoActionKind.AccessEmergency:
                if (!string.IsNullOrWhiteSpace(action.Param) && AccessEmergencyPolicy.ParseParam(action.Param) is null)
                {
                    throw new ArgumentException("緊急全開動作的參數須為 all 或 group:<互鎖門組 id>。", nameof(action.Param));
                }

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(action), action.ActionKind, "未知動作種類。");
        }
    }

    private IReadOnlyList<IoRuleRecord> WithActions(IReadOnlyList<IoRuleRecord> rules)
    {
        if (rules.Count == 0)
        {
            return rules;
        }

        var byRule = new Dictionary<long, List<IoRuleActionRecord>>();
        var all = _store.Query(
            $"SELECT {ActionColumns} FROM io_rule_actions ORDER BY rule_id, seq, id;",
            ReadActions);
        foreach (var action in all)
        {
            if (!byRule.TryGetValue(action.RuleId, out var list))
            {
                list = [];
                byRule[action.RuleId] = list;
            }

            list.Add(action);
        }

        return rules
            .Select(r => r with
            {
                Actions = byRule.TryGetValue(r.Id, out var stored) && stored.Count > 0
                    ? stored
                    : [LegacyAction(r)],
            })
            .ToList();
    }

    private static IoRuleActionRecord LegacyAction(IoRuleRecord rule) => new(
        0,
        rule.Id,
        0,
        rule.ActionKind,
        rule.OutputPortId,
        rule.EventType,
        rule.LinkChannelId,
        rule.LinkFullscreen,
        rule.LinkSnapshot,
        rule.LinkMap,
        rule.LinkSoundPath,
        rule.ResetSeconds,
        rule.OutputSeconds);

    private void InsertActions(long ruleId, IReadOnlyList<IoRuleActionRecord> actions)
    {
        for (var index = 0; index < actions.Count; index++)
        {
            InsertAction(ruleId, index, actions[index]);
        }
    }

    private void InsertAction(long ruleId, int seq, IoRuleActionRecord action)
    {
        _store.Execute(
            """
            INSERT INTO io_rule_actions (rule_id, seq, action_kind, output_port_id, event_type, target_channel_id,
                                         link_fullscreen, link_snapshot, link_map, sound_path, reset_seconds, output_seconds,
                                         delay_ms, param, sop_group_id)
            VALUES ($rid, $seq, $ak, $op, $et, $tc, $lf, $ls, $lm, $sp, $rs, $os, $dm, $pa, $sg);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$rid", ruleId);
                cmd.Parameters.AddWithValue("$seq", seq);
                cmd.Parameters.AddWithValue("$ak", ActionKindText(action.ActionKind));
                cmd.Parameters.AddWithValue("$op", action.OutputPortId ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("$et", action.EventType ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("$tc", action.TargetChannelId ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("$lf", action.LinkFullscreen ? 1 : 0);
                cmd.Parameters.AddWithValue("$ls", action.LinkSnapshot ? 1 : 0);
                cmd.Parameters.AddWithValue("$lm", action.LinkMap ? 1 : 0);
                cmd.Parameters.AddWithValue("$sp", action.SoundPath ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("$rs", action.ResetSeconds);
                cmd.Parameters.AddWithValue("$os", action.OutputSeconds);
                cmd.Parameters.AddWithValue("$dm", action.DelayMs);
                cmd.Parameters.AddWithValue("$pa", action.Param ?? (object)DBNull.Value);
                cmd.Parameters.AddWithValue("$sg", action.SopGroupId ?? (object)DBNull.Value);
            });
    }

    private void SyncPrimaryActionColumns(long ruleId, IoRuleActionRecord primary)
    {
        _store.Execute(
            """
            UPDATE io_rules
            SET action_kind = $a, output_port_id = $o, event_type = $e,
                link_channel_id = $lc, link_fullscreen = $lf, link_snapshot = $ls,
                link_sound_path = $lsp, link_map = $lm, reset_seconds = $rs, output_seconds = $os
            WHERE id = $id;
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$id", ruleId);
                FillActionColumns(cmd, primary);
            });
    }

    private static IReadOnlyList<IoRuleRecord> ReadRecords(Microsoft.Data.Sqlite.SqliteDataReader reader)
    {
        var list = new List<IoRuleRecord>();
        while (reader.Read())
        {
            list.Add(new IoRuleRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                ActionKindFromText(reader.GetString(2)),
                reader.IsDBNull(3) ? null : reader.GetInt64(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetInt32(5),
                reader.GetInt32(6) == 1,
                reader.IsDBNull(7) ? null : reader.GetInt32(7),
                reader.GetInt32(8) != 0,
                reader.GetInt32(9) != 0,
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.GetInt32(11) != 0,
                reader.GetInt32(12),
                reader.GetInt32(13),
                TriggerModeFromText(reader.IsDBNull(14) ? null : reader.GetString(14))));
        }

        return list;
    }

    private static IReadOnlyList<IoRuleActionRecord> ReadActions(Microsoft.Data.Sqlite.SqliteDataReader reader)
    {
        var list = new List<IoRuleActionRecord>();
        while (reader.Read())
        {
            list.Add(new IoRuleActionRecord(
                reader.GetInt64(0),
                reader.GetInt64(1),
                reader.GetInt32(2),
                ActionKindFromText(reader.GetString(3)),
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

    internal static string ActionKindText(IoActionKind kind) => kind switch
    {
        IoActionKind.Alarm => "alarm",
        IoActionKind.ToggleDo => "toggle_do",
        IoActionKind.RouteAlarm => "route_alarm",
        IoActionKind.BringToWall => "bring_to_wall",
        IoActionKind.Snapshot => "snapshot",
        IoActionKind.Sound => "sound",
        IoActionKind.MapFocus => "map_focus",
        IoActionKind.ResetLayout => "reset_layout",
        IoActionKind.PtzPreset => "ptz_preset",
        IoActionKind.Notify => "notify",
        IoActionKind.Sop => "sop",
        IoActionKind.AcknowledgeAlarms => "acknowledge_alarms",
        IoActionKind.AccessEmergency => "access_emergency",
        _ => "alarm",
    };

    internal static IoActionKind ActionKindFromText(string text) => text switch
    {
        "alarm" => IoActionKind.Alarm,
        "toggle_do" => IoActionKind.ToggleDo,
        "route_alarm" => IoActionKind.RouteAlarm,
        "bring_to_wall" => IoActionKind.BringToWall,
        "snapshot" => IoActionKind.Snapshot,
        "sound" => IoActionKind.Sound,
        "map_focus" => IoActionKind.MapFocus,
        "reset_layout" => IoActionKind.ResetLayout,
        "ptz_preset" => IoActionKind.PtzPreset,
        "notify" => IoActionKind.Notify,
        "sop" => IoActionKind.Sop,
        "acknowledge_alarms" => IoActionKind.AcknowledgeAlarms,
        "access_emergency" => IoActionKind.AccessEmergency,
        _ => IoActionKind.ToggleDo,
    };

    internal static string TriggerModeText(IoTriggerMode mode) => mode == IoTriggerMode.Level ? "level" : "edge";

    internal static IoTriggerMode TriggerModeFromText(string? text) =>
        text == "level" ? IoTriggerMode.Level : IoTriggerMode.Edge;
}
