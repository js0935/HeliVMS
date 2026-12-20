using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// PTZ 動作序列（QCV8001 Action 索引 7）：IO 連動以多個 PtzPreset 動作＋延遲依序前往預設點。
/// 驗證執行器會照序號順序逐點等待，不是同時射出去。
/// </summary>
public sealed class PtzActionSequenceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AlarmEventRepository _events;

    public PtzActionSequenceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ptzseq-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new AlarmEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task PTZ動作序列會依序前往多個預設點並尊重延遲()
    {
        var delays = new List<TimeSpan>();
        var order = new List<string>();
        var executor = new IoRuleExecutor(
            _events,
            () => new NoopWriter(),
            clock: new FastTimeProvider(delays),
            hostAction: (action, _) =>
            {
                lock (order)
                {
                    order.Add(action.Param!);
                }

                return Task.CompletedTask;
            });

        var actions = new[]
        {
            new IoAction(IoActionKind.PtzPreset, 1, 1, 1, null, null, LinkChannelId: 1, Param: "入口"),
            new IoAction(IoActionKind.PtzPreset, 1, 1, 1, null, null, LinkChannelId: 1, DelayMs: 3000, Param: "車道"),
            new IoAction(IoActionKind.PtzPreset, 1, 1, 1, null, null, LinkChannelId: 1, DelayMs: 5000, Param: "大門"),
        };

        await executor.ExecuteAsync(actions);

        Assert.Equal(["入口", "車道", "大門"], order);
        Assert.Contains(TimeSpan.FromMilliseconds(3000), delays);
        Assert.Contains(TimeSpan.FromMilliseconds(5000), delays);
    }

    private sealed class NoopWriter : IIoOutputWriter
    {
        public Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FastTimeProvider(List<TimeSpan> delays) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                lock (delays)
                {
                    delays.Add(dueTime);
                }

                ThreadPool.QueueUserWorkItem(_ => callback(state));
            }

            return new NoopTimer();
        }

        private sealed class NoopTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
