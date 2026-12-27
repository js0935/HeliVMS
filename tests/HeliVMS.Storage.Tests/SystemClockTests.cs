using System.Runtime.InteropServices;
using HeliVMS.Core.Ntp;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// <see cref="SystemClock"/> 的 <c>SYSTEMTIME</c> 轉換與結構佈局。
/// </summary>
/// <remarks>
/// 現場事故（2026-12-16）：結構漏了 <c>Day</c> 欄位（只有 7 個 ushort＝14 位元組），
/// <c>SetSystemTime</c> 讀到的是一整排位移的欄位——服務第一次把時鐘設成錯的時間（快 9 小時），
/// 之後每次又因毫秒被當成秒（>59）回「參數錯誤」，錄影時鐘與稽核時序全亂。
/// 這裡釘住：結構必須是 16 位元組、八個欄位的位移與 Win32 定義相同、轉換時每一欄都放對位置。
/// </remarks>
public class SystemClockTests
{
    [Fact]
    public void 系統時間結構與Win32SYSTEMTIME同大小且欄位順序相同()
    {
        var type = typeof(SystemClock.SystemTime);

        Assert.Equal(16, Marshal.SizeOf(type));
        Assert.Equal(0, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Year)));
        Assert.Equal(2, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Month)));
        Assert.Equal(4, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.DayOfWeek)));
        Assert.Equal(6, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Day)));
        Assert.Equal(8, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Hour)));
        Assert.Equal(10, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Minute)));
        Assert.Equal(12, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Second)));
        Assert.Equal(14, (int)Marshal.OffsetOf(type, nameof(SystemClock.SystemTime.Milliseconds)));
    }

    [Fact]
    public void 轉換會把日期中的日放進Day欄位()
    {
        var utc = new DateTime(2026, 12, 16, 14, 2, 28, 123, DateTimeKind.Utc);

        var st = SystemClock.ToSystemTime(utc);

        Assert.Equal(2026, st.Year);
        Assert.Equal(12, st.Month);
        Assert.Equal((ushort)DayOfWeek.Wednesday, st.DayOfWeek);
        Assert.Equal(16, st.Day);
        Assert.Equal(14, st.Hour);
        Assert.Equal(2, st.Minute);
        Assert.Equal(28, st.Second);
        Assert.Equal(123, st.Milliseconds);
    }

    /// <summary>每個欄位都填不同的值：任何欄位位移或漏填都會被抓到。</summary>
    [Fact]
    public void 每個欄位都照輸入時間填且不會互相位移()
    {
        var utc = new DateTime(2025, 3, 7, 11, 23, 41, 59, DateTimeKind.Utc);

        var st = SystemClock.ToSystemTime(utc);

        Assert.Equal(2025, st.Year);
        Assert.Equal(3, st.Month);
        Assert.Equal((ushort)DayOfWeek.Friday, st.DayOfWeek);
        Assert.Equal(7, st.Day);
        Assert.Equal(11, st.Hour);
        Assert.Equal(23, st.Minute);
        Assert.Equal(41, st.Second);
        Assert.Equal(59, st.Milliseconds);
    }

    /// <summary>
    /// 系統時鐘設定失敗時必須「回 false 並帶原因」，而不是丟例外或靜默什麼都沒發生（§217）。
    /// 用 <see cref="DateTime.MinValue"/>（西元 1 年）當輸入：Win32 的 <c>SYSTEMTIME</c> 只接受
    /// 1601–30827 年，所以這條一定被系統拒絕——順便保證測試本身<b>不會真的改到機器時鐘</b>。
    /// </summary>
    [Fact]
    public void 設定系統時鐘失敗時回傳false並帶出原因且不擲例外()
    {
        var ok = SystemClock.TrySetUtcNow(DateTime.MinValue, out var error);

        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
