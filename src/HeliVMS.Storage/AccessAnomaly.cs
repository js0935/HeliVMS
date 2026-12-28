using System.Globalization;
using System.Text;

namespace HeliVMS.Storage;

/// <summary>
/// 異常刷卡偵測規則參數（§277）：查詢天數（1–31，預設 7）、連續被拒門檻（2–20 次／預設 3）、
/// 連續被拒時間窗（1–60 分鐘／預設 5）、短時間多門秒數（10–600 秒／預設 60）、深夜時段（預設 00:00–05:00 本地）。
/// </summary>
public sealed record AccessAnomalyOptions(
    int Days = 7,
    int RepeatedDenialsThreshold = 3,
    int RepeatedDenialsWindowMinutes = 5,
    int RapidDoorSeconds = 60,
    int AfterHoursStartHour = 0,
    int AfterHoursEndHour = 5);

/// <summary>異常刷卡偵測的規則常數與驗證（§277）。</summary>
public static class AccessAnomalyRules
{
    public const int MinDays = 1;
    public const int MaxDays = 31;
    public const int MinRepeatedDenials = 2;
    public const int MaxRepeatedDenials = 20;
    public const int MinRepeatedWindowMinutes = 1;
    public const int MaxRepeatedWindowMinutes = 60;
    public const int MinRapidSeconds = 10;
    public const int MaxRapidSeconds = 600;
    public const int MinUtcOffsetMinutes = -720;
    public const int MaxUtcOffsetMinutes = 840;

    public const string KindRepeatedDenials = "repeated-denials";
    public const string KindRapidDoorChange = "rapid-door-change";
    public const string KindAfterHours = "after-hours";
    public const string KindFloorDenied = "floor-denied";

    public static bool IsValidDays(int value) => value >= MinDays && value <= MaxDays;

    public static bool IsValidUtcOffset(int value) => value >= MinUtcOffsetMinutes && value <= MaxUtcOffsetMinutes;

    /// <summary>類型代碼的中文顯示名（CSV 與 UI 共用）。</summary>
    public static string KindLabel(string kind) => kind switch
    {
        KindRepeatedDenials => "連續被拒",
        KindRapidDoorChange => "短時間多門",
        KindAfterHours => "深夜刷卡",
        KindFloorDenied => "樓層權限不足",
        _ => kind,
    };
}

/// <summary>一筆異常刷卡發現（§277）：類型代碼、卡號、門、首次／最後時間（UTC）、次數與明細。</summary>
public sealed record AccessAnomalyFinding(
    string Kind,
    string CardId,
    int DoorId,
    string? DoorName,
    DateTime FirstAtUtc,
    DateTime LastAtUtc,
    int Count,
    string Detail);

/// <summary>異常刷卡偵測報告（§277）：查詢區間、參數與發現清單（依首次時間新到舊）。</summary>
public sealed record AccessAnomalyReport(
    DateTime FromUtc,
    DateTime ToUtc,
    AccessAnomalyOptions Options,
    IReadOnlyList<AccessAnomalyFinding> Findings);

/// <summary>
/// 異常刷卡偵測純函式（§277）：吃 <c>door_events</c>（唯讀），回異常清單。
/// <para>
/// 規則：<c>repeated-denials</c>（同一張卡在時間窗內連續被拒達門檻）、
/// <c>rapid-door-change</c>（同一張卡在秒數內於不同門放行）、
/// <c>after-hours</c>（本地時間落在深夜時段的放行）、
/// <c>floor-denied</c>（原因為 <c>floor-not-permitted</c> 的拒絕）。
/// </para>
/// </summary>
public static class AccessAnomalyDetector
{
    public static IReadOnlyList<AccessAnomalyFinding> Detect(
        IReadOnlyList<DoorEvent> events,
        IReadOnlyDictionary<int, string>? doorNames,
        TimeSpan utcOffset,
        AccessAnomalyOptions options)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(options);
        var findings = new List<AccessAnomalyFinding>();
        var ordered = events.OrderBy(static e => e.OccurredAtUtc).ThenBy(static e => e.Id).ToList();

        string? DoorNameOf(int doorId) => doorNames is not null && doorNames.TryGetValue(doorId, out var name) ? name : null;

        // 1) 同一張卡在時間窗內連續被拒達門檻。
        var denialWindow = TimeSpan.FromMinutes(options.RepeatedDenialsWindowMinutes);
        foreach (var group in ordered
                     .Where(static e => !e.Granted && !string.IsNullOrWhiteSpace(e.CardId))
                     .GroupBy(static e => e.CardId, StringComparer.OrdinalIgnoreCase))
        {
            var streak = new List<DoorEvent>();
            foreach (var evt in group)
            {
                streak.Add(evt);
                streak.RemoveAll(s => (evt.OccurredAtUtc - s.OccurredAtUtc) > denialWindow);
                if (streak.Count >= options.RepeatedDenialsThreshold)
                {
                    var first = streak[0];
                    var last = streak[^1];
                    var doors = streak.Select(static s => s.DoorId).Distinct().ToList();
                    findings.Add(new AccessAnomalyFinding(
                        AccessAnomalyRules.KindRepeatedDenials,
                        evt.CardId,
                        last.DoorId,
                        DoorNameOf(last.DoorId),
                        first.OccurredAtUtc,
                        last.OccurredAtUtc,
                        streak.Count,
                        $"doors={string.Join(",", doors)};windowMinutes={options.RepeatedDenialsWindowMinutes}"));
                    streak.Clear();
                }
            }
        }

        // 2) 同一張卡在秒數內於不同門放行。
        var rapidWindow = TimeSpan.FromSeconds(options.RapidDoorSeconds);
        foreach (var group in ordered
                     .Where(static e => e.Granted && !string.IsNullOrWhiteSpace(e.CardId))
                     .GroupBy(static e => e.CardId, StringComparer.OrdinalIgnoreCase))
        {
            var window = new List<DoorEvent>();
            foreach (var evt in group)
            {
                window.Add(evt);
                window.RemoveAll(s => (evt.OccurredAtUtc - s.OccurredAtUtc) > rapidWindow);
                var doors = window.Select(static s => s.DoorId).Distinct().ToList();
                if (doors.Count >= 2)
                {
                    var first = window[0];
                    findings.Add(new AccessAnomalyFinding(
                        AccessAnomalyRules.KindRapidDoorChange,
                        evt.CardId,
                        evt.DoorId,
                        DoorNameOf(evt.DoorId),
                        first.OccurredAtUtc,
                        evt.OccurredAtUtc,
                        window.Count,
                        $"doors={string.Join(",", doors)};seconds={options.RapidDoorSeconds}"));
                    window.Clear();
                }
            }
        }

        // 3) 深夜時段放行（本地時間 [AfterHoursStartHour, AfterHoursEndHour)）。
        foreach (var evt in ordered.Where(static e => e.Granted && !string.IsNullOrWhiteSpace(e.CardId)))
        {
            var local = evt.OccurredAtUtc + utcOffset;
            if (local.Hour >= options.AfterHoursStartHour && local.Hour < options.AfterHoursEndHour)
            {
                findings.Add(new AccessAnomalyFinding(
                    AccessAnomalyRules.KindAfterHours,
                    evt.CardId,
                    evt.DoorId,
                    DoorNameOf(evt.DoorId),
                    evt.OccurredAtUtc,
                    evt.OccurredAtUtc,
                    1,
                    $"localHour={local.Hour:00};window={options.AfterHoursStartHour:00}-{options.AfterHoursEndHour:00}"));
            }
        }

        // 4) 樓層權限不足的拒絕（§275／§276 寫入的 floor-not-permitted）。
        foreach (var evt in ordered.Where(static e =>
                     !e.Granted
                     && string.Equals(e.Reason, AccessDecision.CodeFloorNotPermitted, StringComparison.OrdinalIgnoreCase)))
        {
            findings.Add(new AccessAnomalyFinding(
                AccessAnomalyRules.KindFloorDenied,
                evt.CardId,
                evt.DoorId,
                DoorNameOf(evt.DoorId),
                evt.OccurredAtUtc,
                evt.OccurredAtUtc,
                1,
                $"reason={evt.Reason}"));
        }

        return findings
            .OrderByDescending(static f => f.FirstAtUtc)
            .ThenBy(static f => f.Kind, StringComparer.Ordinal)
            .ThenBy(static f => f.CardId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>異常刷卡偵測 CSV 輸出（§277）：含標題列、不含 BOM（與合併查詢 CSV 同口徑）。</summary>
public static class AccessAnomalyCsv
{
    /// <summary>欄位標題（繁體中文）。</summary>
    public static readonly string[] Header =
    [
        "類型", "卡號", "門", "首次時間(UTC)", "最後時間(UTC)", "次數", "明細",
    ];

    /// <summary>輸出完整 CSV（含標題列，不含 BOM）。</summary>
    public static string Render(IReadOnlyList<AccessAnomalyFinding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var sb = new StringBuilder();
        sb.Append(string.Join(",", Header.Select(Field))).Append("\r\n");
        foreach (var f in findings)
        {
            sb.Append(string.Join(",", new[]
            {
                AccessAnomalyRules.KindLabel(f.Kind),
                f.CardId,
                f.DoorName ?? f.DoorId.ToString(CultureInfo.InvariantCulture),
                SqliteStore.Iso(f.FirstAtUtc),
                SqliteStore.Iso(f.LastAtUtc),
                f.Count.ToString(CultureInfo.InvariantCulture),
                f.Detail,
            }.Select(Field))).Append("\r\n");
        }

        return sb.ToString();
    }

    private static string Field(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }
}

/// <summary>
/// 異常刷卡偵測倉儲（§277，唯讀）：讀取區間內的 <c>door_events</c>（上限 <see cref="MaxEvents"/> 筆）
/// 與門名，交給 <see cref="AccessAnomalyDetector"/> 產生報告。不寫任何資料、不下發。
/// </summary>
public sealed class AccessAnomalyRepository
{
    /// <summary>一次最多讀幾筆事件（超過視為截斷，不影響已讀到的判定）。</summary>
    public const int MaxEvents = 5000;

    private readonly SqliteStore _store;

    public AccessAnomalyRepository(SqliteStore store) => _store = store;

    /// <summary>查詢最近 <see cref="AccessAnomalyOptions.Days"/> 天的異常；<paramref name="nowUtc"/> 省略＝現在。</summary>
    public AccessAnomalyReport Query(AccessAnomalyOptions? options = null, TimeSpan? utcOffset = null, DateTime? nowUtc = null)
    {
        var opts = options ?? new AccessAnomalyOptions();
        var now = nowUtc ?? DateTime.UtcNow;
        var from = now.AddDays(-Math.Clamp(opts.Days, AccessAnomalyRules.MinDays, AccessAnomalyRules.MaxDays));
        var events = new DoorEventRepository(_store).Query(new DoorEventQuery(FromUtc: from, ToUtc: now, Limit: MaxEvents));
        var names = new AccessDoorRepository(_store).List().ToDictionary(static d => (int)d.Id, static d => d.Name);
        var findings = AccessAnomalyDetector.Detect(events, names, utcOffset ?? TimeSpan.Zero, opts);
        return new AccessAnomalyReport(from, now, opts, findings);
    }
}
