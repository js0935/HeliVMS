using System.Diagnostics;
using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 關機看門狗（<see cref="ShutdownWatchdog"/>，§225）。
///
/// <para>
/// 它是「程式關不掉」的兜底：預算到了就執行 <c>onFire</c>（正式流程是清孤兒子行程後結束行程）。
/// 三個保證各自對應一種事故：時間到一定要觸發（不然視窗關了行程還在）、<c>onFire</c> 自己爆掉
/// 不能讓行程繼續掛著（要留日誌才知道它失敗）、正常收尾後 <c>Dispose</c> 了就不該再觸發
/// （不然已經關好的程式會被「強制結束」）。
/// </para>
/// </summary>
public class ShutdownWatchdogTests
{
    private static async Task<bool> WaitAsync(Func<bool> condition, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(10);
        }

        return condition();
    }

    [Fact]
    public async Task 預算到了會觸發一次並寫下日誌()
    {
        var logs = new List<string>();
        var fired = 0;
        using var watchdog = new ShutdownWatchdog(
            TimeSpan.FromMilliseconds(50),
            () => Interlocked.Increment(ref fired),
            log => { lock (logs) { logs.Add(log); } });

        Assert.True(await WaitAsync(() => watchdog.HasFired, TimeSpan.FromSeconds(5)));
        await Task.Delay(150);

        Assert.Equal(1, fired);
        lock (logs)
        {
            Assert.Single(logs);
            Assert.Contains("強制結束行程", logs[0]);
        }
    }

    /// <summary>看門狗自己的動作失敗也不能讓行程繼續掛著，但至少要知道它失敗了。</summary>
    [Fact]
    public async Task 觸發動作丟例外時不往外拋但會記下失敗日誌()
    {
        var logs = new List<string>();
        using var watchdog = new ShutdownWatchdog(
            TimeSpan.FromMilliseconds(50),
            () => throw new InvalidOperationException("清孤兒程序失敗"),
            log => { lock (logs) { logs.Add(log); } });

        Assert.True(await WaitAsync(() => watchdog.HasFired, TimeSpan.FromSeconds(5)));
        Assert.True(await WaitAsync(() =>
        {
            lock (logs)
            {
                return logs.Any(l => l.Contains("強制結束失敗"));
            }
        }, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task 正常收尾釋放後預算到了也不再觸發()
    {
        var fired = 0;
        var watchdog = new ShutdownWatchdog(
            TimeSpan.FromMilliseconds(50),
            () => Interlocked.Increment(ref fired));

        watchdog.Dispose();
        await Task.Delay(200);

        Assert.False(watchdog.HasFired);
        Assert.Equal(0, fired);
    }
}
