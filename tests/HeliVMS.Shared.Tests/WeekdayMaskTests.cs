using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 星期遮罩的人類可讀呈現（<see cref="WeekdayMask"/>，§237）。
///
/// <para>
/// 兩個模組的位元順序<b>相反</b>：錄影排程 bit0＝週日（<see cref="WeekdayBitOrder.SundayFirst"/>）、
/// 門禁時段 bit0＝週一（<see cref="WeekdayBitOrder.MondayFirstIso"/>）。同一個數字在兩邊意思不同
/// （31 在門禁是週一～週五、在錄影排程是週日～週四；62 在錄影排程是週一～週五、在門禁是週二～週六），
/// 所以每個數字都要用「它自己的順序」唸出來。
/// </para>
/// </summary>
public class WeekdayMaskTests
{
    [Fact]
    public void 錄影排程的三十一是週日到週四()
    {
        Assert.Equal("週日～週四（5 天）", WeekdayMask.TextZh(31, WeekdayBitOrder.SundayFirst));
        Assert.Equal([0, 1, 2, 3, 4], WeekdayMask.Days(31, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 錄影排程的六十二是週一到週五()
    {
        Assert.Equal("週一～週五（5 天）", WeekdayMask.TextZh(62, WeekdayBitOrder.SundayFirst));
        Assert.Equal([1, 2, 3, 4, 5], WeekdayMask.Days(62, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 門禁的三十一是週一到週五而六十二是週二到週六()
    {
        Assert.Equal("週一～週五（5 天）", WeekdayMask.TextZh(31, WeekdayBitOrder.MondayFirstIso));
        Assert.Equal([1, 2, 3, 4, 5], WeekdayMask.Days(31, WeekdayBitOrder.MondayFirstIso));

        Assert.Equal("週二～週六（5 天）", WeekdayMask.TextZh(62, WeekdayBitOrder.MondayFirstIso));
        Assert.Equal([2, 3, 4, 5, 6], WeekdayMask.Days(62, WeekdayBitOrder.MondayFirstIso));
    }

    [Fact]
    public void 連週末在兩種順序下都是不同數字()
    {
        // 門禁（ISO）：bit5＝週六、bit6＝週日 → 96。
        Assert.Equal(96, WeekdayMask.WeekendMondayFirstIso);
        Assert.Equal("週日、週六（2 天）", WeekdayMask.TextZh(96, WeekdayBitOrder.MondayFirstIso));
        // 錄影排程（週日開頭）：bit0＝週日、bit6＝週六 → 65；96 在這個順序下是「週五、週六」。
        Assert.Equal(65, WeekdayMask.WeekendSundayFirst);
        Assert.Equal("週日、週六（2 天）", WeekdayMask.TextZh(65, WeekdayBitOrder.SundayFirst));
        Assert.Equal("週五、週六（2 天）", WeekdayMask.TextZh(96, WeekdayBitOrder.SundayFirst));
        // 只有 127（每天）兩邊相同。
        Assert.Equal(127, WeekdayMask.Everyday);
        Assert.Equal("每天", WeekdayMask.TextZh(127, WeekdayBitOrder.SundayFirst));
        Assert.Equal("每天", WeekdayMask.TextZh(127, WeekdayBitOrder.MondayFirstIso));
        Assert.Equal("未選", WeekdayMask.TextZh(0, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 不連續的三天以頓號並列而不是硬壓成範圍()
    {
        // 週一、週三、週五（錄影排程 bit0＝週日 → bit1+bit3+bit5 = 2+8+32 = 42）。
        Assert.Equal("週一、週三、週五（3 天）", WeekdayMask.TextZh(42, WeekdayBitOrder.SundayFirst));
        Assert.Equal([1, 3, 5], WeekdayMask.Days(42, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 兩天不壓成範圍而四天以上壓成範圍()
    {
        // 週日＋週一（兩天）：並列。
        Assert.Equal("週日、週一（2 天）", WeekdayMask.TextZh(0b0000011, WeekdayBitOrder.SundayFirst));
        // 週日～週三（四天）：範圍。
        Assert.Equal("週日～週三（4 天）", WeekdayMask.TextZh(0b0001111, WeekdayBitOrder.SundayFirst));
        // 週日～週四（五天）：範圍。
        Assert.Equal("週日～週四（5 天）", WeekdayMask.TextZh(0b0011111, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 混合範圍與單日時兩者都出現()
    {
        // 週日、週二～週四（4 天）：bit0(日)+bit2,3,4(二三四) = 1+4+8+16 = 29。
        Assert.Equal("週日、週二～週四（4 天）", WeekdayMask.TextZh(29, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 有無包含某一天依位元順序判定()
    {
        Assert.True(WeekdayMask.Has(31, DayOfWeek.Monday, WeekdayBitOrder.MondayFirstIso));
        Assert.False(WeekdayMask.Has(31, DayOfWeek.Sunday, WeekdayBitOrder.MondayFirstIso));
        Assert.True(WeekdayMask.Has(31, DayOfWeek.Sunday, WeekdayBitOrder.SundayFirst));
        Assert.False(WeekdayMask.Has(31, DayOfWeek.Friday, WeekdayBitOrder.SundayFirst));
    }

    [Fact]
    public void 語系字串由呼叫端注入所以英文也組得出來()
    {
        string[] en = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

        var text = WeekdayMask.Text(
            62, WeekdayBitOrder.SundayFirst, en, "Every day", "None", "–", ", ", " ({0} days)");

        Assert.Equal("Mon–Fri (5 days)", text);
    }

    [Fact]
    public void 名稱不足七天時明確拒絕()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            WeekdayMask.Text(1, WeekdayBitOrder.SundayFirst, ["Sun", "Mon"], "每天", "未選", "～", "、", "（{0} 天）"));

        Assert.Equal("dayNames", ex.ParamName);
    }
}
