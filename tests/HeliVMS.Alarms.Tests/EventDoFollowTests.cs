using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 事件規則 DO 跟隨模式（QCV8001 Follow）：動作 JSON 往返、求值器只挑跟隨規則、
/// 脈衝器 HoldOn／HoldOff、以及運動窗口關閉會發出 MotionEnded。
/// </summary>
public sealed class EventDoFollowTests
{
    private static AiRuleRecord Rule(int id, string expr, string actions) =>
        new(id, $"rule-{id}", expr, actions, true, "2026-12-19T00:00:00Z");

    [Fact]
    public void 跟隨模式動作JSON可往返跟隨旗標()
    {
        var json = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 12, doSeconds: 0, doFollow: true);

        Assert.Contains("\"doPortId\":12", json);
        Assert.Contains("\"doMode\":\"follow\"", json);
        Assert.DoesNotContain("\"doSeconds\":", json);
        Assert.True(RuleExpressionBuilder.TryParseDoMode(json));
        Assert.Contains("do=#12/follow", RuleExpressionBuilder.DescribeActions(json));
        var parsed = RuleExpressionBuilder.TryParseDoAction(json);
        Assert.NotNull(parsed);
        Assert.Equal(12, parsed!.Value.PortId);

        // 脈衝模式不寫 doMode。
        var pulse = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 12, doSeconds: 5);
        Assert.DoesNotContain("doMode", pulse);
        Assert.False(RuleExpressionBuilder.TryParseDoMode(pulse));

        // 沒有 DO 埠時跟隨旗標不算數。
        Assert.False(RuleExpressionBuilder.TryParseDoMode(
            RuleExpressionBuilder.BuildActions(null, null, notify: true, doPortId: 0, doFollow: true)));
    }

    [Fact]
    public void 事件規則DO跟隨模式只挑跟隨規則且比對事件類型與頻道()
    {
        var follow = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 12, doFollow: true);
        var pulse = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 15, doSeconds: 5);
        var followCh4 = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 13, doFollow: true);
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, """{"match":{"eventType":"motion","channelId":3}}""", follow),
            Rule(2, """{"match":{"eventType":"motion","channelId":3}}""", pulse),
            Rule(3, """{"match":{"eventType":"motion","channelId":4}}""", followCh4),
        });
        var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);

        Assert.Equal([12L], eval.FollowDoPorts(3, "motion", now));
        Assert.Empty(eval.FollowDoPorts(3, "ai_person", now));
        Assert.Equal([13L], eval.FollowDoPorts(4, "motion", now));
        Assert.Empty(eval.FollowDoPorts(9, "motion", now));

        // 帶計數窗的規則在跟隨模式下不成立（事件開始時還沒有窗可算）。
        var counted = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 20, doFollow: true);
        var eval2 = new RuleEvaluator(new[]
        {
            Rule(4, """{"count":{"match":{"eventType":"motion"},"seconds":10,"atLeast":3}}""", counted),
        });
        Assert.Empty(eval2.FollowDoPorts(3, "motion", now));
    }

    [Fact]
    public async Task 跟隨模式HoldOn與HoldOff會寫出ON與OFF()
    {
        var writes = new List<(long PortId, bool On)>();
        var pulser = new EventDoPulser(() => new RecordingWriter(writes));

        pulser.HoldOn(7);
        await WaitUntilAsync(() => writes.Count >= 1);
        Assert.Equal((7L, true), writes[0]);

        pulser.HoldOff(7);
        await WaitUntilAsync(() => writes.Count >= 2);
        Assert.Equal((7L, false), writes[1]);
    }

    [Fact]
    public async Task 非運動事件的跟隨以自動復歸秒數結束()
    {
        var writes = new List<(long PortId, bool On)>();
        var delays = new List<TimeSpan>();
        var pulser = new EventDoPulser(() => new RecordingWriter(writes), new ImmediateTimeProvider(delays));

        // 非運動事件沒有結束訊號：跟隨的結束點是規則的自動復歸秒數（HoldFor＝ON 後 N 秒 OFF）。
        pulser.HoldFor(9, 30);

        await WaitUntilAsync(() => writes.Count >= 2);
        Assert.Equal((9L, true), writes[0]);
        Assert.Equal((9L, false), writes[1]);
        Assert.Contains(TimeSpan.FromSeconds(30), delays);

        // 非正秒數＝不驅動（沒有結束依據就不該把繼電器吸住）。
        var noopWrites = new List<(long PortId, bool On)>();
        var noop = new EventDoPulser(() => new RecordingWriter(noopWrites), new ImmediateTimeProvider([]));
        noop.HoldFor(9, 0);
        await Task.Delay(60);
        Assert.Empty(noopWrites);
    }

    [Fact]
    public void 運動窗口關閉會引發MotionEnded()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"helivms-follow-{Guid.NewGuid():N}.db");
        var snapRoot = Path.Combine(Path.GetTempPath(), $"helivms-follow-snap-{Guid.NewGuid():N}");
        Directory.CreateDirectory(snapRoot);
        var store = new SqliteStore(dbPath);
        store.Initialize();
        try
        {
            var repo = new AlarmEventRepository(store);
            var engine = new MotionEventEngine(1, repo, snapRoot, utcNow: () => DateTime.UtcNow);
            var ended = 0;
            engine.MotionEnded += (_, _) => ended++;

            engine.OnFrame(Frame(80));
            engine.OnFrame(Frame(80));
            engine.OnFrame(Frame(150));
            // 冷卻 800ms 以上才會關窗：Flush 直接把進行中的窗口收掉。
            engine.Flush();
            Assert.Equal(1, ended);

            // Reset 丟棄進行中的窗口也要回報，否則跟隨的繼電器會留在 ON。
            engine.OnFrame(Frame(220));
            engine.Reset();
            Assert.Equal(2, ended);

            // 沒有運動時不應多發。
            engine.Reset();
            Assert.Equal(2, ended);
        }
        finally
        {
            store.Dispose();
            if (File.Exists(dbPath))
            {
                File.Delete(dbPath);
            }

            if (Directory.Exists(snapRoot))
            {
                Directory.Delete(snapRoot, recursive: true);
            }
        }
    }

    private static VideoFrame Frame(byte value)
    {
        var px = new byte[160 * 120 * 3];
        Array.Fill(px, value);
        return new VideoFrame
        {
            Width = 160,
            Height = 120,
            Pixels = px,
            TimestampUtc = DateTime.UtcNow,
            PtsMs = 0,
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20);
        }
    }

    /// <summary>計時器立即到期的 TimeProvider（記下被要求的延遲，讓 HoldFor 的秒數可斷言）。</summary>
    private sealed class ImmediateTimeProvider(List<TimeSpan> delays) : TimeProvider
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
}
