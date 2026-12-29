namespace HeliVMS.Storage;

/// <summary>門禁心跳的對象種類（§154）：控制器（<c>access_devices</c>）或刷卡機（<c>access_doors</c>）。</summary>
public enum AccessHeartbeatKind
{
    /// <summary>控制器（經 PC-T100／TCP 或 COM 連線的 RS-485 匯流排；PC-T100 本身只是轉接介面）。</summary>
    Device,

    /// <summary>刷卡機（一道門＝控制器上的一個卡機位址 00–99）。</summary>
    Door,
}

/// <summary>一次心跳紀錄造成的狀態轉換（§154）；只有轉換發生時才寫稽核與日誌。</summary>
public enum AccessHeartbeatTransition
{
    /// <summary>狀態不變（持續在線或持續離線）。</summary>
    None,

    /// <summary>由離線／未知變成在線。</summary>
    CameOnline,

    /// <summary>由在線／未知變成離線（連續失敗達門檻）。</summary>
    WentOffline,
}

/// <summary>
/// 控制器或刷卡機的心跳狀態（§154，schema v66 <c>access_heartbeats</c>）。
/// <para>
/// 心跳不是 Pongee 協定裡另一個命令——已確認的只有 <c>&lt;05&gt;DOaa</c> 與 <c>&lt;06&gt;DOaa</c>。
/// 這裡用的是輪詢本身的回應：任何一次可辨識的回應（含 <c>T&lt;04&gt;00</c> 無資料）都證明對方活著；
/// 連續 <see cref="AccessHeartbeatPolicy.DefaultMissedThreshold"/> 次失敗（逾時／斷線／空白／未知回應）才判離線。
/// </para>
/// </summary>
public sealed record AccessHeartbeat(
    AccessHeartbeatKind Kind,
    long TargetId,
    bool Online,
    DateTime? LastOkUtc,
    DateTime? LastAttemptUtc,
    int Missed,
    string? LastError,
    DateTime? ChangedUtc);

/// <summary>
/// 心跳狀態機（§154，純函式）：把「這一次輪詢成功或失敗」套用到既有狀態，回傳新狀態與是否發生轉換。
/// 轉換判定集中在這裡，讓「連續失敗幾次算離線」「恢復時要清掉 Missed 與錯誤」只有一份定義。
/// </summary>
public static class AccessHeartbeatPolicy
{
    /// <summary>連續失敗幾次判離線（預設 3 次；單次逾時可能只是線路抖動）。</summary>
    public const int DefaultMissedThreshold = 3;

    /// <summary>心跳失聯門檻設定鍵（§158）：連續失敗幾次判離線，1–20；未設定或無法解析時用預設 3。</summary>
    public const string MissedSettingKey = "access.heartbeat_missed";

    /// <summary>門檻下限（§158）。</summary>
    public const int MinMissedThreshold = 1;

    /// <summary>門檻上限（§158）。</summary>
    public const int MaxMissedThreshold = 20;

    /// <summary>解析設定字串（§158）：無法解析回預設 3；可解析但超界夾到 1–20（與分段秒數同一套口徑）。</summary>
    public static int ParseMissedThreshold(string? raw)
    {
        if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return DefaultMissedThreshold;
        }

        return Math.Clamp(value, MinMissedThreshold, MaxMissedThreshold);
    }

    /// <summary>設定值是否在合法範圍（1–20）；供設定中心與 API 區分「合法套用」與「退件提示」。</summary>
    public static bool IsValidMissedThreshold(int value)
        => value >= MinMissedThreshold && value <= MaxMissedThreshold;

    /// <summary>從共用設定讀取心跳失聯門檻（§158）；未設定或無法解析回預設 3。</summary>
    public static int ReadMissedThreshold(SqliteStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return ParseMissedThreshold(new SettingsRepository(store).Get(MissedSettingKey));
    }

    /// <summary>錯誤訊息最長保留字元數；心跳列會被每次輪詢覆寫，錯誤字串不該無限長大。</summary>
    public const int MaxErrorLength = 200;

    /// <summary>
    /// 套用一次心跳結果。
    /// <list type="bullet">
    /// <item>成功：<see cref="AccessHeartbeat.Online"/>＝true、<see cref="AccessHeartbeat.Missed"/> 歸零、
    /// 錯誤清空、<see cref="AccessHeartbeat.LastOkUtc"/> 更新；先前不是在線就回 <see cref="AccessHeartbeatTransition.CameOnline"/>。</item>
    /// <item>失敗：<see cref="AccessHeartbeat.Missed"/> 加一；未達門檻時維持原在線狀態（單次失敗不判離線），
    /// 達門檻時轉為離線；只有「由非在線變成離線」的那一刻回 <see cref="AccessHeartbeatTransition.WentOffline"/>，
    /// 之後持續失敗不再重複回報。</item>
    /// <item><paramref name="missedThreshold"/> 小於 1 時視為 1。</item>
    /// </list>
    /// </summary>
    public static (AccessHeartbeat State, AccessHeartbeatTransition Transition) Apply(
        AccessHeartbeatKind kind,
        long targetId,
        AccessHeartbeat? current,
        bool ok,
        DateTime atUtc,
        string? error = null,
        int missedThreshold = DefaultMissedThreshold)
    {
        var threshold = Math.Max(1, missedThreshold);
        var wasOnline = current?.Online ?? false;

        if (ok)
        {
            var cameOnline = !wasOnline;
            var state = new AccessHeartbeat(
                kind,
                targetId,
                Online: true,
                LastOkUtc: atUtc,
                LastAttemptUtc: atUtc,
                Missed: 0,
                LastError: null,
                ChangedUtc: cameOnline ? atUtc : current?.ChangedUtc ?? atUtc);
            return (state, cameOnline ? AccessHeartbeatTransition.CameOnline : AccessHeartbeatTransition.None);
        }

        var missed = (current?.Missed ?? 0) + 1;
        var offlineNow = missed >= threshold;
        // 只有「從未回報過離線」（current 為 null 或 ChangedUtc 為 null）或在線者達門檻，才算一次離線轉換；
        // 已經離線的對象再失敗只是累加次數，不再重複回報。
        var wentOffline = offlineNow && (current is null || wasOnline || current.ChangedUtc is null);
        var failed = new AccessHeartbeat(
            kind,
            targetId,
            Online: wasOnline && !offlineNow,
            LastOkUtc: current?.LastOkUtc,
            LastAttemptUtc: atUtc,
            Missed: missed,
            LastError: NormalizeError(error),
            ChangedUtc: wentOffline ? atUtc : current?.ChangedUtc);
        return (failed, wentOffline ? AccessHeartbeatTransition.WentOffline : AccessHeartbeatTransition.None);
    }

    private static string? NormalizeError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return null;
        }

        var trimmed = error.Trim();
        return trimmed.Length <= MaxErrorLength ? trimmed : trimmed[..MaxErrorLength];
    }
}

/// <summary>
/// 門禁心跳倉儲（§154，schema v66）：<c>access_heartbeats</c> 每個對象（控制器／刷卡機）一列，
/// 主鍵 <c>(kind, target_id)</c>。輪詢器寫、API／UI 讀——桌面輪詢與 Web API 是兩個行程，
/// 狀態必須落在共用資料庫才看得到。
/// </summary>
public sealed class AccessHeartbeatRepository
{
    private const string Columns =
        "kind, target_id, online, last_ok_utc, last_attempt_utc, missed, last_error, changed_utc";

    private readonly SqliteStore _store;

    public AccessHeartbeatRepository(SqliteStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>讀取單一對象的心跳；從未輪詢過回 null（UI 顯示「未知」）。</summary>
    public AccessHeartbeat? Get(AccessHeartbeatKind kind, long targetId) =>
        _store.Query(
            $"SELECT {Columns} FROM access_heartbeats WHERE kind = $k AND target_id = $t;",
            static r => r.Read() ? Read(r) : null,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$k", Key(kind));
                cmd.Parameters.AddWithValue("$t", targetId);
            });

    /// <summary>全部心跳紀錄（控制器與刷卡機依 kind、target_id 排序）。</summary>
    public IReadOnlyList<AccessHeartbeat> List() =>
        _store.Query(
            $"SELECT {Columns} FROM access_heartbeats ORDER BY kind, target_id;",
            static r =>
            {
                var rows = new List<AccessHeartbeat>();
                while (r.Read())
                {
                    rows.Add(Read(r));
                }

                return rows;
            });

    /// <summary>
    /// 記錄一次心跳結果並回傳是否發生狀態轉換。轉換判定走 <see cref="AccessHeartbeatPolicy.Apply"/>，
    /// 呼叫端只在轉換時寫稽核與日誌。
    /// </summary>
    public AccessHeartbeatTransition Record(
        AccessHeartbeatKind kind,
        long targetId,
        bool ok,
        DateTime atUtc,
        string? error = null,
        int missedThreshold = AccessHeartbeatPolicy.DefaultMissedThreshold)
    {
        var current = Get(kind, targetId);
        var (state, transition) = AccessHeartbeatPolicy.Apply(kind, targetId, current, ok, atUtc, error, missedThreshold);
        _store.Execute(
            """
            INSERT OR REPLACE INTO access_heartbeats
                (kind, target_id, online, last_ok_utc, last_attempt_utc, missed, last_error, changed_utc)
            VALUES ($k, $t, $o, $lo, $la, $m, $e, $c);
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$k", Key(kind));
                cmd.Parameters.AddWithValue("$t", targetId);
                cmd.Parameters.AddWithValue("$o", state.Online ? 1 : 0);
                cmd.Parameters.AddWithValue("$lo", (object?)(state.LastOkUtc is { } lo ? SqliteStore.Iso(lo) : null) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$la", (object?)(state.LastAttemptUtc is { } la ? SqliteStore.Iso(la) : null) ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$m", state.Missed);
                cmd.Parameters.AddWithValue("$e", (object?)state.LastError ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$c", (object?)(state.ChangedUtc is { } ch ? SqliteStore.Iso(ch) : null) ?? DBNull.Value);
            });
        return transition;
    }

    /// <summary>
    /// 移除最後一次心跳早於截止點的列（§156 保留策略）：正常使用中的控制器／刷卡機每輪都會更新
    /// <c>last_attempt_utc</c>，會被清掉的只有已刪除對象留下的殘列或長期未再輪詢的對象。
    /// </summary>
    public long PruneStaleBefore(DateTime cutoffUtc)
    {
        return _store.Query(
            """
            DELETE FROM access_heartbeats
            WHERE COALESCE(last_attempt_utc, changed_utc, last_ok_utc, '') < $cut;
            SELECT changes();
            """,
            static r =>
            {
                r.Read();
                return r.GetInt64(0);
            },
            cmd => cmd.Parameters.AddWithValue("$cut", SqliteStore.Iso(cutoffUtc)));
    }

    private static string Key(AccessHeartbeatKind kind) => kind == AccessHeartbeatKind.Device ? "device" : "door";

    private static AccessHeartbeat Read(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(
            r.GetString(0) == "device" ? AccessHeartbeatKind.Device : AccessHeartbeatKind.Door,
            r.GetInt64(1),
            r.GetInt32(2) != 0,
            r.IsDBNull(3) ? null : SqliteStore.FromIso(r.GetString(3)),
            r.IsDBNull(4) ? null : SqliteStore.FromIso(r.GetString(4)),
            r.GetInt32(5),
            r.IsDBNull(6) ? null : r.GetString(6),
            r.IsDBNull(7) ? null : SqliteStore.FromIso(r.GetString(7)));
}
