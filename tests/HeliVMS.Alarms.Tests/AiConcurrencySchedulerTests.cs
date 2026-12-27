using HeliVMS.Alarms;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// AI 推理全域限併發（<see cref="AiConcurrencyScheduler"/>，§222）。
///
/// <para>
/// 這一層決定「同時最多幾路推理在跑」：沒限住，16 路一起推會把 CPU 吃滿、每一路都變慢；
/// 限住了但配額沒還（work 丟例外時），排程器會從此卡死、AI 事件整批不再出。所以除了上限
/// 本身，最要緊的是「例外之後配額一定還得回來」。
/// </para>
/// </summary>
public class AiConcurrencySchedulerTests
{
    [Theory]
    [InlineData(3, 3)]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(99, 16)]
    public void 併發上限夾在一到十六之間(int requested, int expected)
    {
        using var scheduler = new AiConcurrencyScheduler(requested);

        Assert.Equal(expected, scheduler.MaxConcurrency);
    }

    [Fact]
    public void 執行期間才計入活動數且結束後歸零()
    {
        using var scheduler = new AiConcurrencyScheduler(2);
        Assert.Equal(0, scheduler.ActiveCount);

        int? inside = null;
        scheduler.RunSync(() => inside = scheduler.ActiveCount);

        Assert.Equal(1, inside);
        Assert.Equal(0, scheduler.ActiveCount);
    }

    [Fact]
    public void 工作丟例外時仍會釋放配額()
    {
        using var scheduler = new AiConcurrencyScheduler(1);

        Assert.Throws<InvalidOperationException>(() => scheduler.RunSync(() => throw new InvalidOperationException("boom")));

        Assert.Equal(0, scheduler.ActiveCount);
        // 配額真的回來了：下一次還跑得起來（不是卡在 Wait）。
        var ran = false;
        Assert.True(scheduler.TryRun(() => ran = true));
        Assert.True(ran);
    }

    [Fact]
    public async Task 立即嘗試在配額已滿時回false且不執行工作()
    {
        using var scheduler = new AiConcurrencyScheduler(1);
        var held = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        var holder = Task.Run(() => scheduler.RunSync(() =>
        {
            held.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        }));
        Assert.True(held.Wait(TimeSpan.FromSeconds(5)));

        try
        {
            var ran = 0;
            Assert.False(scheduler.TryRun(() => ran++), "配額被佔滿時仍回報取得成功");
            Assert.Equal(0, ran);
        }
        finally
        {
            release.Set();
        }

        await holder.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, scheduler.ActiveCount);
    }

    [Fact]
    public void 立即嘗試的工作丟例外時仍會釋放配額()
    {
        using var scheduler = new AiConcurrencyScheduler(1);

        Assert.Throws<InvalidOperationException>(() => scheduler.TryRun(() => throw new InvalidOperationException("boom")));

        Assert.Equal(0, scheduler.ActiveCount);
        Assert.True(scheduler.TryRun(() => { }));
    }

    /// <summary>
    /// 配額被佔滿時，第二條執行緒要「等」而不是直接跑；佔用的那一條放開後才輪到它。
    /// </summary>
    [Fact]
    public async Task 配額滿時第二條工作會等待直到配額釋放()
    {
        using var scheduler = new AiConcurrencyScheduler(1);
        var held = new ManualResetEventSlim(false);
        var release = new ManualResetEventSlim(false);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var holder = Task.Run(() => scheduler.RunSync(() =>
        {
            held.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        }));

        Assert.True(held.Wait(TimeSpan.FromSeconds(5)));
        var waiter = Task.Run(() => scheduler.RunSync(() => secondStarted.TrySetResult()));

        await Task.Delay(200);
        Assert.False(secondStarted.Task.IsCompleted, "配額還在被佔用時第二條工作就開跑了");

        release.Set();
        await Task.WhenAll(holder, waiter).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(secondStarted.Task.IsCompleted);
        Assert.Equal(0, scheduler.ActiveCount);
    }

    [Fact]
    public void 全域共享實例的上限落在允許範圍內()
    {
        Assert.InRange(AiConcurrencyScheduler.Shared.MaxConcurrency, 1, 16);
    }
}
