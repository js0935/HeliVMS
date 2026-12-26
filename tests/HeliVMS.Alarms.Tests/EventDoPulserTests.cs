namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 事件規則驅動 DO 的脈衝契約：事件命中時 ON，N 秒後 OFF；新事件先取消舊計時。
/// </summary>
public sealed class EventDoPulserTests
{
    [Fact]
    public async Task 事件命中後DO會ON並在秒數後OFF()
    {
        var clock = new ManualTimeProvider();
        var writes = new List<(long PortId, bool On)>();
        var pulser = new EventDoPulser(() => new RecordingWriter(writes), clock);

        pulser.Trigger(7, 5);
        await WaitUntilAsync(() => writes.Count >= 1);
        Assert.Equal((7L, true), writes[0]);

        clock.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(30);
        Assert.Single(writes);

        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => writes.Count >= 2);
        Assert.Equal((7L, false), writes[1]);
    }

    [Fact]
    public async Task 同一埠新事件會取消舊計時不讓舊OFF關掉新ON()
    {
        var clock = new ManualTimeProvider();
        var writes = new List<(long PortId, bool On)>();
        var pulser = new EventDoPulser(() => new RecordingWriter(writes), clock);

        pulser.Trigger(7, 5);
        await WaitUntilAsync(() => writes.Count >= 1);
        clock.Advance(TimeSpan.FromSeconds(3));
        pulser.Trigger(7, 5);
        await WaitUntilAsync(() => writes.Count >= 2);
        Assert.Equal((7L, true), writes[1]);

        // 舊計時原本在 5 秒到期：推進到 5 秒不應該寫 OFF（已被取消）。
        clock.Advance(TimeSpan.FromSeconds(2));
        await Task.Delay(30);
        Assert.Equal(2, writes.Count);

        // 新計時在第二次觸發後 5 秒到期才寫 OFF。
        clock.Advance(TimeSpan.FromSeconds(3));
        await WaitUntilAsync(() => writes.Count >= 3);
        Assert.Equal((7L, false), writes[2]);
    }

    [Fact]
    public async Task 規則沒給秒數時門禁埠改用門的開門時間當脈衝()
    {
        // §147：事件規則沒設 DoSeconds（0）而該埠綁了門禁 → 用門的開門時間。
        var clock = new ManualTimeProvider();
        var writes = new List<(long PortId, bool On)>();
        var pulser = new EventDoPulser(
            () => new RecordingWriter(writes),
            clock,
            pulseSecondsFor: portId => portId == 9 ? 12 : null);

        pulser.Trigger(9, 0);
        await WaitUntilAsync(() => writes.Count >= 1);
        Assert.Equal((9L, true), writes[0]);

        clock.Advance(TimeSpan.FromSeconds(11));
        await Task.Delay(30);
        Assert.Single(writes);

        clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntilAsync(() => writes.Count >= 2);
        Assert.Equal((9L, false), writes[1]);
    }

    [Fact]
    public async Task 規則給了秒數時門的開門時間不會蓋過規則()
    {
        var clock = new ManualTimeProvider();
        var writes = new List<(long PortId, bool On)>();
        var pulser = new EventDoPulser(
            () => new RecordingWriter(writes),
            clock,
            pulseSecondsFor: _ => 12);

        pulser.Trigger(9, 2);
        await WaitUntilAsync(() => writes.Count >= 1);

        clock.Advance(TimeSpan.FromSeconds(2));
        await WaitUntilAsync(() => writes.Count >= 2);
        Assert.Equal((9L, false), writes[1]);

        clock.Advance(TimeSpan.FromSeconds(20));
        await Task.Delay(30);
        Assert.Equal(2, writes.Count);
    }

    [Fact]
    public async Task 規則沒給秒數且埠沒綁門禁時不動作()
    {
        var clock = new ManualTimeProvider();
        var writes = new List<(long PortId, bool On)>();
        var pulser = new EventDoPulser(
            () => new RecordingWriter(writes),
            clock,
            pulseSecondsFor: _ => null);

        pulser.Trigger(9, 0);
        await Task.Delay(30);
        Assert.Empty(writes);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("等待條件逾時。");
            }

            await Task.Delay(10);
        }
    }

    private sealed class RecordingWriter(List<(long PortId, bool On)> writes) : IIoOutputWriter
    {
        public Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default)
        {
            lock (writes)
            {
                writes.Add((outputPortId, logicalOn));
            }

            return Task.CompletedTask;
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _now;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            lock (_gate)
            {
                _timers.Add(timer);
            }

            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            List<ManualTimer> due;
            lock (_gate)
            {
                _now += delta;
                due = _timers.Where(t => t.DueAt is { } d && d <= _now).ToList();
                foreach (var timer in due)
                {
                    _timers.Remove(timer);
                }
            }

            foreach (var timer in due)
            {
                timer.Fire();
            }
        }

        private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset? DueAt { get; private set; }

            public void Fire()
            {
                DueAt = null;
                callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._gate)
                {
                    DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
                }

                return true;
            }

            public void Dispose()
            {
                lock (owner._gate)
                {
                    owner._timers.Remove(this);
                    DueAt = null;
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
