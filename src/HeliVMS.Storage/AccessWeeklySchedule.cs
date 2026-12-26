using System.Globalization;

namespace HeliVMS.Storage;

/// <summary>
/// 一週時段清單中的一格（§159）：某星期（0＝週一 … 6＝週日，與 <c>DaysMask</c> 的位元一致）的起迄時間。
/// <c>CrossesMidnight</c>＝這個時段跨過午夜（Start &gt; End）；
/// <c>ContinuesFromPreviousDay</c>＝這一格是前一天跨午夜時段延續到今天的 [00:00, End) 部分。
/// </summary>
public sealed record AccessWeeklyWindow(
    int Weekday,
    int StartMinute,
    int EndMinute,
    bool CrossesMidnight,
    bool ContinuesFromPreviousDay);

/// <summary>
/// 把時段群組的時段（<see cref="AccessTimeWindow"/>）展開成人看得懂的一週清單（§159）。
/// <para>
/// 規則與 <see cref="AccessDecision"/> 的 <c>IsWithin</c> 一致：非跨午夜（Start &lt; End）只在遮罩的當天出現；
/// 跨午夜（Start &gt; End）在遮罩當天出現「Start–End（跨午夜）」，並在隔天補一格「00:00–End（承接前一日）」；
/// 空時段（Start == End）略過；完全重複的時段只列一次。
/// </para>
/// </summary>
public static class AccessWeeklySchedule
{
    /// <summary>展開成一週清單（依星期、開始時間排序）。null 或空集合回空清單。</summary>
    public static IReadOnlyList<AccessWeeklyWindow> Expand(IReadOnlyList<AccessTimeWindow>? windows)
    {
        if (windows is null || windows.Count == 0)
        {
            return [];
        }

        var result = new List<AccessWeeklyWindow>();
        var seen = new HashSet<(int, int, int, bool, bool)>();

        void Add(int day, int start, int end, bool cross, bool continued)
        {
            if (seen.Add((day, start, end, cross, continued)))
            {
                result.Add(new AccessWeeklyWindow(day, start, end, cross, continued));
            }
        }

        foreach (var w in windows)
        {
            if (w.StartMinute == w.EndMinute)
            {
                continue;
            }

            for (var day = 0; day < 7; day++)
            {
                if ((w.DaysMask & (1 << day)) == 0)
                {
                    continue;
                }

                if (w.StartMinute < w.EndMinute)
                {
                    Add(day, w.StartMinute, w.EndMinute, cross: false, continued: false);
                }
                else
                {
                    Add(day, w.StartMinute, w.EndMinute, cross: true, continued: false);
                    Add((day + 1) % 7, 0, w.EndMinute, cross: false, continued: true);
                }
            }
        }

        return result
            .OrderBy(static x => x.Weekday)
            .ThenBy(static x => x.StartMinute)
            .ThenBy(static x => x.EndMinute)
            .ToList();
    }

    /// <summary>分鐘數 → "HH:mm"（0 → "00:00"、1440 → "24:00"）。</summary>
    public static string FormatMinute(int minute)
    {
        var clamped = Math.Clamp(minute, 0, 1440);
        return string.Create(CultureInfo.InvariantCulture, $"{clamped / 60:00}:{clamped % 60:00}");
    }
}
