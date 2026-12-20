using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §21 事件→IO 橋接：事件規則的動作 JSON 帶 <c>sop</c>（SOP 動作群組 Id），
/// 命中時由 <see cref="IoRuleHost.ExecuteSopGroupAsync"/> 交 §17 的執行器展開群組步驟。
/// 少了這一段，智慧分析事件做不到帶畫面／播音／地圖／PTZ／通知／SOP／確認警報。
/// </summary>
public sealed class EventRuleSopBridgeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;
    private readonly AlarmEventRepository _events;
    private readonly IoSopRepository _sops;
    private readonly int _channelId = 1;

    public EventRuleSopBridgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-sopbridge-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _ports = new IoPortRepository(_store);
        _rules = new IoRuleRepository(_store);
        _events = new AlarmEventRepository(_store);
        _sops = new IoSopRepository(_store);
        _store.Execute(
            """
            INSERT INTO channels (device_id, name, main_rtsp, sub_rtsp, codec, audio_enabled, audio_encoder)
            VALUES (NULL, $n, $m, NULL, 'h264', 1, 'copy');
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", "事件橋接頻道");
                cmd.Parameters.AddWithValue("$m", "rtsp://127.0.0.1:8554/sopbridge");
            });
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
    public void 事件規則可執行動作群組()
    {
        var json = RuleExpressionBuilder.BuildActions(
            severity: null,
            tag: null,
            notify: true,
            comment: null,
            reset: null,
            doPortId: null,
            doSeconds: 0,
            snapshot: false,
            doFollow: false,
            sopGroupId: 7);

        Assert.Contains("\"sop\":7", json);
        Assert.Equal(7L, RuleExpressionBuilder.TryParseSopGroup(json));
        Assert.Equal("sop=#7", RuleExpressionBuilder.DescribeActions(json));

        // 舊欄位不受影響，可以同時帶截圖與動作群組。
        var both = RuleExpressionBuilder.BuildActions(null, null, true, null, null, null, 0, true, false, 7);
        Assert.Equal(7L, RuleExpressionBuilder.TryParseSopGroup(both));
        Assert.True(RuleExpressionBuilder.TryParseSnapshot(both));
        Assert.Equal("snapshot sop=#7", RuleExpressionBuilder.DescribeActions(both));

        // 非正數＝未設定：不寫進 JSON、全預設仍回空字串。
        Assert.Equal(string.Empty, RuleExpressionBuilder.BuildActions(null, null, true, null, null, null, 0, false, false, 0));
        Assert.Null(RuleExpressionBuilder.TryParseSopGroup("{\"sop\":0}"));
        Assert.Null(RuleExpressionBuilder.TryParseSopGroup("not json"));

        // 簡易表單的實際路徑：先組既有欄位，再掛動作群組（既有欄位不丟）。
        var baseActions = RuleExpressionBuilder.BuildActions(
            "warning", "火警", notify: true, comment: null, reset: null, doPortId: null, doSeconds: 0, snapshot: true);
        var merged = RuleExpressionBuilder.WithSopGroup(baseActions, 9);
        Assert.Equal(9L, RuleExpressionBuilder.TryParseSopGroup(merged));
        Assert.True(RuleExpressionBuilder.TryParseSnapshot(merged));
        Assert.Contains("severity=warning", RuleExpressionBuilder.DescribeActions(merged));
        Assert.Equal(baseActions, RuleExpressionBuilder.WithSopGroup(baseActions, null));
        var onlySop = RuleExpressionBuilder.WithSopGroup(string.Empty, 5);
        Assert.Contains("\"sop\":5", onlySop);
        Assert.Equal(5L, RuleExpressionBuilder.TryParseSopGroup(onlySop));
        Assert.Equal("sop=#5", RuleExpressionBuilder.DescribeActions(onlySop));
    }

    [Fact]
    public async Task 執行動作群組會依序跑完步驟並套用事件頻道()
    {
        var groupId = _sops.Add(
            "火警廣播",
            null,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "sop_first"),
                new IoRuleActionRecord(0, 0, 1, IoActionKind.Sound, SoundPath: "ding.wav", DelayMs: 2000),
            ]);

        var order = new List<string>();
        var delays = new List<TimeSpan>();
        var host = new IoRuleHost(
            _ports,
            _rules,
            _events,
            new NoopWriter(),
            clock: new FastTimeProvider(delays),
            sops: _sops,
            hostAction: (action, _) =>
            {
                lock (order)
                {
                    order.Add($"{action.Kind}@{action.ChannelId}");
                }

                return Task.CompletedTask;
            });

        await host.ExecuteSopGroupAsync(groupId, ruleId: 42, channelId: _channelId, eventType: "motion");

        // 步驟 1（Alarm）用事件頻道寫進 alarm_events。
        var row = Assert.Single(_events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal("sop_first", row.EventType);
        Assert.Equal(_channelId, row.ChannelId);

        // 步驟 2（Sound）經宿主處理器，且帶著觸發事件的頻道。
        Assert.Equal([$"Sound@{_channelId}"], order);
        Assert.Contains(TimeSpan.FromMilliseconds(2000), delays);
    }

    [Fact]
    public void 同一條規則的動作群組不會重疊執行()
    {
        var guard = new SopGroupRunGuard();

        // 第一輪進來 → 放行；還沒結束前第二筆 → 擋下。
        Assert.True(guard.TryEnter(7));
        Assert.False(guard.TryEnter(7));
        Assert.True(guard.IsRunning(7));

        // 別的規則各跑各的，互不影響。
        Assert.True(guard.TryEnter(8));
        Assert.True(guard.IsRunning(8));

        // 跑完（或失敗）釋放後才准下一輪。
        guard.Exit(7);
        Assert.False(guard.IsRunning(7));
        Assert.True(guard.TryEnter(7));
        Assert.True(guard.IsRunning(8));

        // 多條執行緒同時搶同一條規則：只會有一個進去。
        var gate = new SopGroupRunGuard();
        var winners = 0;
        Parallel.For(0, 16, _ =>
        {
            if (gate.TryEnter(9))
            {
                Interlocked.Increment(ref winners);
            }
        });
        Assert.Equal(1, winners);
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
