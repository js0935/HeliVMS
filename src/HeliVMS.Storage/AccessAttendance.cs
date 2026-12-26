using System.Globalization;

namespace HeliVMS.Storage;

/// <summary>
/// 每人每日的進出彙總（§179）：本地日期＋卡號為一列；首次進／最後出取 UTC 時刻，
/// 次數只算放行事件，被拒另計；在場分鐘＝最後出 − 首次進（兩者都有且順序合理才算，否則 null）。
/// </summary>
public sealed record AccessAttendanceDay(
    string Date,
    string CardId,
    DateTime? FirstInUtc,
    DateTime? LastOutUtc,
    int InCount,
    int OutCount,
    int DeniedCount,
    int? SpanMinutes);

/// <summary>
/// 依卡彙總（§180）：同一卡在查詢區間內的進出次數、首次進、最後出、被拒次數、
/// 總停留分鐘（各日有算出的在場分鐘加總；沒有任何一天算得出時為 null）與有紀錄的天數。
/// </summary>
public sealed record AccessAttendanceCardSummary(
    string CardId,
    DateTime? FirstInUtc,
    DateTime? LastOutUtc,
    int InCount,
    int OutCount,
    int DeniedCount,
    int? TotalSpanMinutes,
    int Days);

/// <summary>
/// 進出報表（考勤）彙總（§179，純函式）：把 <c>door_events</c> 依「本地日期＋卡號」分組，
/// 算出首次進、最後出、進出次數、被拒次數與在場分鐘。查詢區間上限 <see cref="MaxRangeDays"/> 天。
/// </summary>
public static class AccessAttendancePolicy
{
    /// <summary>一次查詢最多幾天（§179）。</summary>
    public const int MaxRangeDays = 92;

    /// <summary>分組彙總；<paramref name="utcOffset"/> 決定「本地日期」的切日點。</summary>
    public static IReadOnlyList<AccessAttendanceDay> Build(IEnumerable<DoorEvent> events, TimeSpan utcOffset)
    {
        var groups = new Dictionary<(string Date, string CardId), Accumulator>();
        foreach (var e in events)
        {
            var local = e.OccurredAtUtc + utcOffset;
            var date = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var cardId = e.CardId ?? string.Empty;
            var key = (date, cardId);
            if (!groups.TryGetValue(key, out var acc))
            {
                acc = new Accumulator();
                groups[key] = acc;
            }

            if (!e.Granted)
            {
                acc.Denied++;
                continue;
            }

            if (string.Equals(e.Direction, "In", StringComparison.OrdinalIgnoreCase))
            {
                acc.In++;
                if (acc.FirstIn is null || e.OccurredAtUtc < acc.FirstIn)
                {
                    acc.FirstIn = e.OccurredAtUtc;
                }
            }
            else if (string.Equals(e.Direction, "Out", StringComparison.OrdinalIgnoreCase))
            {
                acc.Out++;
                if (acc.LastOut is null || e.OccurredAtUtc > acc.LastOut)
                {
                    acc.LastOut = e.OccurredAtUtc;
                }
            }
        }

        return groups
            .OrderBy(static kv => kv.Key.Date, StringComparer.Ordinal)
            .ThenBy(static kv => kv.Key.CardId, StringComparer.Ordinal)
            .Select(static kv => new AccessAttendanceDay(
                kv.Key.Date,
                kv.Key.CardId,
                kv.Value.FirstIn,
                kv.Value.LastOut,
                kv.Value.In,
                kv.Value.Out,
                kv.Value.Denied,
                kv.Value.FirstIn is { } first && kv.Value.LastOut is { } last && last >= first
                    ? (int)Math.Round((last - first).TotalMinutes)
                    : null))
            .ToList();
    }

    /// <summary>
    /// 依卡彙總（§180）：把日明細再依卡號合併，算出整段查詢區間的進出次數、首次進、最後出、
    /// 被拒次數、總停留分鐘與天數；輸出依卡號排序。
    /// </summary>
    public static IReadOnlyList<AccessAttendanceCardSummary> BuildCardSummary(IReadOnlyList<AccessAttendanceDay> days)
    {
        var groups = new Dictionary<string, CardAccumulator>(StringComparer.Ordinal);
        foreach (var day in days)
        {
            if (!groups.TryGetValue(day.CardId, out var acc))
            {
                acc = new CardAccumulator();
                groups[day.CardId] = acc;
            }

            acc.Days++;
            acc.In += day.InCount;
            acc.Out += day.OutCount;
            acc.Denied += day.DeniedCount;
            if (day.FirstInUtc is { } first && (acc.FirstIn is null || first < acc.FirstIn))
            {
                acc.FirstIn = first;
            }

            if (day.LastOutUtc is { } last && (acc.LastOut is null || last > acc.LastOut))
            {
                acc.LastOut = last;
            }

            if (day.SpanMinutes is { } span)
            {
                acc.TotalSpan = (acc.TotalSpan ?? 0) + span;
            }
        }

        return groups
            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
            .Select(static kv => new AccessAttendanceCardSummary(
                kv.Key,
                kv.Value.FirstIn,
                kv.Value.LastOut,
                kv.Value.In,
                kv.Value.Out,
                kv.Value.Denied,
                kv.Value.TotalSpan,
                kv.Value.Days))
            .ToList();
    }

    private sealed class Accumulator
    {
        public DateTime? FirstIn;
        public DateTime? LastOut;
        public int In;
        public int Out;
        public int Denied;
    }

    private sealed class CardAccumulator
    {
        public DateTime? FirstIn;
        public DateTime? LastOut;
        public int In;
        public int Out;
        public int Denied;
        public int? TotalSpan;
        public int Days;
    }
}

/// <summary>
/// 進出報表 CSV 產生器（§180）：日明細與依卡彙總兩段，欄位順序固定；沿用
/// <see cref="AuditLogCsv.Escape"/> 的 RFC 4180 跳脫。呼叫端負責寫 UTF-8 BOM。
/// </summary>
public static class AccessAttendanceCsv
{
    /// <summary>日明細欄位順序（§180）。</summary>
    public const string DaysHeader = "date,card_id,first_in_utc,last_out_utc,in_count,out_count,denied_count,span_minutes";

    /// <summary>依卡彙總欄位順序（§180）。</summary>
    public const string CardsHeader = "card_id,first_in_utc,last_out_utc,in_count,out_count,denied_count,total_span_minutes,days";

    /// <summary>日明細一段（不含 BOM）；每列以 <c>\n</c> 結尾。</summary>
    public static string RenderDays(IEnumerable<AccessAttendanceDay> days)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(DaysHeader).Append('\n');
        foreach (var d in days)
        {
            sb.Append(AuditLogCsv.Escape(d.Date)).Append(',')
              .Append(AuditLogCsv.Escape(d.CardId)).Append(',')
              .Append(d.FirstInUtc is { } first ? SqliteStore.Iso(first) : string.Empty).Append(',')
              .Append(d.LastOutUtc is { } last ? SqliteStore.Iso(last) : string.Empty).Append(',')
              .Append(d.InCount).Append(',')
              .Append(d.OutCount).Append(',')
              .Append(d.DeniedCount).Append(',')
              .Append(d.SpanMinutes?.ToString() ?? string.Empty).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>依卡彙總一段（不含 BOM）。</summary>
    public static string RenderCards(IEnumerable<AccessAttendanceCardSummary> cards)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(CardsHeader).Append('\n');
        foreach (var c in cards)
        {
            sb.Append(AuditLogCsv.Escape(c.CardId)).Append(',')
              .Append(c.FirstInUtc is { } first ? SqliteStore.Iso(first) : string.Empty).Append(',')
              .Append(c.LastOutUtc is { } last ? SqliteStore.Iso(last) : string.Empty).Append(',')
              .Append(c.InCount).Append(',')
              .Append(c.OutCount).Append(',')
              .Append(c.DeniedCount).Append(',')
              .Append(c.TotalSpanMinutes?.ToString() ?? string.Empty).Append(',')
              .Append(c.Days).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>依 <paramref name="part"/>（<c>days</c>／<c>cards</c>／<c>all</c>）輸出；<c>all</c> 為兩段以空行分隔。</summary>
    public static string Render(
        IReadOnlyList<AccessAttendanceDay> days,
        IReadOnlyList<AccessAttendanceCardSummary> cards,
        string part) => part switch
    {
        "days" => RenderDays(days),
        "cards" => RenderCards(cards),
        _ => RenderDays(days) + "\n" + RenderCards(cards),
    };
}
