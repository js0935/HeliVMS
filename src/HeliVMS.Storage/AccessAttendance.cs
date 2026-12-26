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

    private sealed class Accumulator
    {
        public DateTime? FirstIn;
        public DateTime? LastOut;
        public int In;
        public int Out;
        public int Denied;
    }
}
