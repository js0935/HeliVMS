namespace HeliVMS.Storage;

/// <summary>
/// 自動開門排程判定（§166）：純函式。門綁定一個時段群組（<c>access_doors.auto_open_group_id</c>）後，
/// 進入該時段群組的任一時段即應自動開門一次；同一時段內回同一個「時段起點」當去重鍵。
/// <para>
/// 規則與 <see cref="AccessDecision"/> 的 <c>IsWithin</c> 一致（星期遮罩、<c>Start &lt; End</c> 當天、
/// 跨午夜視為前一天的時段）；當天是假日（<c>access_holidays</c>）則不自動開門。
/// </para>
/// </summary>
public static class AccessAutoOpenPolicy
{
    /// <summary>自動開門觸發時的稽核動作代碼。</summary>
    public const string AuditAction = "access.door.autoopen";

    /// <summary>此刻是否在自動開門時段內（true＝門應處於自動開門中）。</summary>
    public static bool IsActive(
        IReadOnlyList<AccessTimeWindow>? windows,
        DateTime atUtc,
        TimeSpan utcOffset,
        IReadOnlySet<DateOnly>? holidays = null)
        => DueSlot(windows, atUtc, utcOffset, holidays) is not null;

    /// <summary>
    /// 回傳包含 <paramref name="atUtc"/> 的自動開門時段起點（UTC；同一時段內恆為同一個值，用來去重）；
    /// 不在任何時段內、沒有時段、或當地日期是假日時回 null。
    /// 多個時段重疊時取「最近開始」的那個（最晚的起點），避免一次開門被拆成兩個時段。
    /// </summary>
    public static DateTime? DueSlot(
        IReadOnlyList<AccessTimeWindow>? windows,
        DateTime atUtc,
        TimeSpan utcOffset,
        IReadOnlySet<DateOnly>? holidays = null)
    {
        if (windows is null || windows.Count == 0)
        {
            return null;
        }

        var local = atUtc + utcOffset;
        if (holidays is not null && holidays.Contains(DateOnly.FromDateTime(local)))
        {
            return null;
        }

        var minutes = (local.Hour * 60) + local.Minute;
        var today = ((int)local.DayOfWeek + 6) % 7;
        var yesterday = (today + 6) % 7;
        DateTime? best = null;

        foreach (var w in windows)
        {
            if (w.StartMinute == w.EndMinute)
            {
                continue;
            }

            DateTime? slotLocal = null;
            if (w.StartMinute < w.EndMinute)
            {
                if ((w.DaysMask & (1 << today)) != 0 && minutes >= w.StartMinute && minutes < w.EndMinute)
                {
                    slotLocal = local.Date.AddMinutes(w.StartMinute);
                }
            }
            else
            {
                if ((w.DaysMask & (1 << today)) != 0 && minutes >= w.StartMinute)
                {
                    slotLocal = local.Date.AddMinutes(w.StartMinute);
                }
                else if ((w.DaysMask & (1 << yesterday)) != 0 && minutes < w.EndMinute)
                {
                    slotLocal = local.Date.AddDays(-1).AddMinutes(w.StartMinute);
                }
            }

            if (slotLocal is { } slot && (best is null || slot > best.Value))
            {
                best = slot;
            }
        }

        if (best is null)
        {
            return null;
        }

        // local = atUtc + offset → 時段起點的 UTC = 本地起點 − offset。
        return DateTime.SpecifyKind(best.Value - utcOffset, DateTimeKind.Utc);
    }
}
