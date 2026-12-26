using System.Net;
using System.Net.Sockets;
using HeliVMS.Core.Ntp;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §153 覆蓋率量測後的補強：<see cref="NtpClient"/> 與 <see cref="SystemClock"/> 的邊界與錯誤路徑。
///
/// <para>
/// 量測時 <c>HeliVMS.Core</c> 是 line／branch 覆蓋率最低的組件（70.4%／50.0%）。
/// <see cref="SystemClock.TrySetUtcNow"/> 會真的改系統時鐘、需要 <c>SeSystemtimePrivilege</c>，
/// 測試不可呼叫（會把跑測試的機器時鐘設歪）；因此補的是可安全釘住的純函式邊界：
/// 逾時預算、外部取消傳播、NTP 紀元零點、分數欄位、閏日與日末毫秒。
/// </para>
/// </summary>
public sealed class NtpClientEdgeTests
{
    private static readonly DateTime NtpEpoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime UnixEpoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task 逾時預算為零或負數時查詢直接回空()
    {
        var client = new NtpClient();

        Assert.Null(await client.QueryAsync("127.0.0.1", 123, TimeSpan.Zero));
        Assert.Null(await client.QueryAsync("127.0.0.1", 123, TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public async Task 外部取消會向上傳播而不是被當成逾時()
    {
        // 逾時的 catch 有 `when (!ct.IsCancellationRequested)`：呼叫端自己取消不能被吞成「沒有樣本」。
        var client = new NtpClient();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.QueryAsync("127.0.0.1", 123, TimeSpan.FromSeconds(3), cts.Token));
    }

    [Fact]
    public async Task 本機沒有監聽的埠在短逾時後回空()
    {
        // 綁一個埠再立刻釋放，確保沒有人在聽；UDP 可能收到 ICMP 不可達（SocketException）
        // 或單純逾時——兩條路徑都必須收斂成 null，不能把例外丟給校時迴圈。
        int port;
        using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        }

        var client = new NtpClient();
        var result = await client.QueryAsync("127.0.0.1", port, TimeSpan.FromMilliseconds(200));

        Assert.Null(result);
    }

    [Fact]
    public void NTP紀元零秒對應1900年元旦()
    {
        Assert.Equal(NtpEpoch, NtpClient.NtpSecondsToDateTime(0, 0));
    }

    [Fact]
    public void Unix紀元在NTP紀元中是已知偏移()
    {
        var (seconds, fraction) = NtpClient.DateTimeToNtp(UnixEpoch);

        Assert.Equal(2_208_988_800u, seconds);
        Assert.Equal(0u, fraction);
    }

    [Fact]
    public void 分數欄位最高位元代表半秒()
    {
        // 0x80000000 / 2^32 = 0.5 秒，換算成 ticks 必須剛好是 5,000,000，不能因浮點截斷少一個 tick。
        var at = NtpClient.NtpSecondsToDateTime(2_208_988_800u, 0x8000_0000u);

        Assert.Equal(UnixEpoch.AddMilliseconds(500), at);
    }

    [Fact]
    public void 系統時間轉換保留閏日與日末毫秒()
    {
        var utc = new DateTime(2024, 2, 29, 23, 59, 59, 999, DateTimeKind.Utc);

        var st = SystemClock.ToSystemTime(utc);

        Assert.Equal(2024, st.Year);
        Assert.Equal(2, st.Month);
        Assert.Equal((ushort)DayOfWeek.Thursday, st.DayOfWeek);
        Assert.Equal(29, st.Day);
        Assert.Equal(23, st.Hour);
        Assert.Equal(59, st.Minute);
        Assert.Equal(59, st.Second);
        Assert.Equal(999, st.Milliseconds);
    }
}
