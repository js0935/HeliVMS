using System.Globalization;

namespace HeliVMS.Shared;

/// <summary>
/// 星期遮罩的位元順序（§237）。兩個模組的位元順序<b>不同</b>，必須明講才不會把同一個數字讀成兩件事：
/// <list type="bullet">
/// <item><see cref="SundayFirst"/>：bit0＝週日 … bit6＝週六（<see cref="DayOfWeek"/> 順序；錄影排程用）。</item>
/// <item><see cref="MondayFirstIso"/>：bit0＝週一 … bit6＝週日（ISO 8601 順序；門禁時段用）。</item>
/// </list>
/// 同一個數字在兩邊意思不一樣：31 在門禁是「週一～週五」、在錄影排程是「週日～週四」；
/// 62 在錄影排程是「週一～週五」、在門禁是「週二～週六」；連「週末」都不同數字——
/// 門禁（ISO）是 96（bit5＝週六、bit6＝週日），錄影排程（週日開頭）是 65（bit0＝週日、bit6＝週六）。
/// 只有 127（每天）兩邊相同。
/// </summary>
public enum WeekdayBitOrder
{
    /// <summary>bit0＝週日 … bit6＝週六（錄影排程）。</summary>
    SundayFirst,

    /// <summary>bit0＝週一 … bit6＝週日（門禁時段，ISO 8601）。</summary>
    MondayFirstIso,
}

/// <summary>
/// 星期遮罩的人類可讀呈現（§237）：把 <c>days_mask</c> 數字換成「週日～週四（5 天）」這種句子。
///
/// <para>
/// 為什麼要抽成一份：API、Web 主控台與桌面設定中心都要顯示同一件事。各自拼字串遲早漂移，
/// 而漂移的症狀是「同一個時段在 API 叫週日～週四、在畫面上叫週一到週五」——兩邊都沒有錯誤訊息。
/// 這一層<b>不改判定邏輯</b>，只負責把既有遮罩唸出來。
/// </para>
/// </summary>
public static class WeekdayMask
{
    /// <summary>每天（兩邊同一個數字）。</summary>
    public const int Everyday = 127;

    /// <summary>週末（週六＋週日），<see cref="WeekdayBitOrder.MondayFirstIso"/> 下的值（bit5＋bit6）。</summary>
    public const int WeekendMondayFirstIso = 96;

    /// <summary>週末（週六＋週日），<see cref="WeekdayBitOrder.SundayFirst"/> 下的值（bit0＋bit6）。</summary>
    public const int WeekendSundayFirst = 65;

    /// <summary>工作日（週一～週五），<see cref="WeekdayBitOrder.SundayFirst"/> 下的值。</summary>
    public const int WorkdaysSundayFirst = 62;

    /// <summary>工作日（週一～週五），<see cref="WeekdayBitOrder.MondayFirstIso"/> 下的值。</summary>
    public const int WorkdaysMondayFirst = 31;

    private static readonly string[] ZhDayNames = ["週日", "週一", "週二", "週三", "週四", "週五", "週六"];

    /// <summary>這個遮罩有沒有包含 <paramref name="day"/>。</summary>
    public static bool Has(int mask, DayOfWeek day, WeekdayBitOrder order)
        => (mask & (1 << BitOf(day, order))) != 0;

    /// <summary>
    /// 遮罩對應的星期陣列：<b>一律 0＝週日 … 6＝週六</b>（與 <see cref="DayOfWeek"/> 同序），由小到大。
    /// 這個順序與位元順序無關，呼叫端不必再猜哪個 bit 是哪一天。
    /// </summary>
    public static int[] Days(int mask, WeekdayBitOrder order)
    {
        var days = new List<int>(7);
        for (var day = 0; day < 7; day++)
        {
            if (Has(mask, (DayOfWeek)day, order))
            {
                days.Add(day);
            }
        }

        return [.. days];
    }

    /// <summary>中文呈現（API 的 <c>daysText</c> 與後台訊息用）。</summary>
    public static string TextZh(int mask, WeekdayBitOrder order)
        => Text(mask, order, ZhDayNames, "每天", "未選", "～", "、", "（{0} 天）");

    /// <summary>
    /// 以呼叫端提供的語系字串組出呈現文字：連續 3 天以上壓成「起～迄」，其餘以頓號並列，
    /// 最後附上總天數。整天回 <paramref name="everyday"/>、整天沒選回 <paramref name="none"/>。
    /// </summary>
    /// <param name="mask">星期遮罩。</param>
    /// <param name="order">位元順序（見 <see cref="WeekdayBitOrder"/>）。</param>
    /// <param name="dayNames">7 個名稱，索引 0＝週日 … 6＝週六。</param>
    /// <param name="everyday">全選時的文字（「每天」）。</param>
    /// <param name="none">全未選時的文字（「未選」）。</param>
    /// <param name="rangeSep">連續區間的連接字（「～」）。</param>
    /// <param name="listSep">並列項目的分隔字（「、」）。</param>
    /// <param name="countFormat">天數格式，含 <c>{0}</c>（「（{0} 天）」）。</param>
    public static string Text(
        int mask,
        WeekdayBitOrder order,
        IReadOnlyList<string> dayNames,
        string everyday,
        string none,
        string rangeSep,
        string listSep,
        string countFormat)
    {
        ArgumentNullException.ThrowIfNull(dayNames);
        if (dayNames.Count < 7)
        {
            throw new ArgumentException("dayNames 必須有 7 個名稱（0＝週日 … 6＝週六）。", nameof(dayNames));
        }

        var days = Days(mask, order);
        if (days.Length == 0)
        {
            return none;
        }

        if (days.Length == 7)
        {
            return everyday;
        }

        var parts = new List<string>();
        var i = 0;
        while (i < days.Length)
        {
            var start = i;
            while (i + 1 < days.Length && days[i + 1] == days[i] + 1)
            {
                i++;
            }

            var run = i - start + 1;
            if (run >= 3)
            {
                parts.Add(dayNames[days[start]] + rangeSep + dayNames[days[i]]);
            }
            else
            {
                for (var k = start; k <= i; k++)
                {
                    parts.Add(dayNames[days[k]]);
                }
            }

            i++;
        }

        return string.Join(listSep, parts)
            + string.Format(CultureInfo.InvariantCulture, countFormat, days.Length);
    }

    /// <summary>星期在遮罩裡的位元位置（0–6）。</summary>
    private static int BitOf(DayOfWeek day, WeekdayBitOrder order)
        => order == WeekdayBitOrder.SundayFirst ? (int)day : (((int)day) + 6) % 7;
}
