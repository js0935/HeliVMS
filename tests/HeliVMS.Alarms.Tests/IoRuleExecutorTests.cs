using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §17 動作執行器契約：有序多動作、動作延遲、單一動作失敗隔離、多 DO、SOP 展開、
/// 通知入列與路由事件。這些都是「規則觸發之後」才會走到的路徑——少了任何一條，
/// 規則清單看起來設定完成、觸發也成功，畫面或硬體卻少做了一件事。
/// </summary>
public sealed class IoRuleExecutorTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;
    private readonly AlarmEventRepository _events;
    private readonly IoSopRepository _sops;
    private readonly List<(long PortId, bool On)> _writes = [];

    public IoRuleExecutorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ioexec-{Guid.NewGuid():N}.db");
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
                cmd.Parameters.AddWithValue("$n", "IO 執行測試頻道");
                cmd.Parameters.AddWithValue("$m", "rtsp://127.0.0.1:8554/exec");
            });
    }

    private IIoOutputWriter Writer => new RecordingWriter(_writes);

    [Fact]
    public async Task 多動作依序號順序且尊重延遲執行()
    {
        var delays = new List<TimeSpan>();
        var order = new List<string>();
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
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
            new IoAction(IoActionKind.BringToWall, 1, 1, 1, null, null, LinkChannelId: 1, Param: "first"),
            new IoAction(IoActionKind.Snapshot, 1, 1, 1, null, null, LinkChannelId: 1, DelayMs: 250, Param: "second"),
            new IoAction(IoActionKind.Sound, 1, 1, 1, null, null, LinkSoundPath: "alarm.wav", DelayMs: 500, Param: "third"),
        };

        await executor.ExecuteAsync(actions);

        Assert.Equal(["first", "second", "third"], order);
        Assert.Contains(TimeSpan.FromMilliseconds(250), delays);
        Assert.Contains(TimeSpan.FromMilliseconds(500), delays);
    }

    [Fact]
    public async Task 單一動作失敗不會中止後續動作()
    {
        var order = new List<string>();
        var logs = new List<string>();
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            log: logs.Add,
            hostAction: (action, _) =>
            {
                lock (order)
                {
                    order.Add(action.Param!);
                }

                if (action.Param == "explode")
                {
                    throw new InvalidOperationException("boom");
                }

                return Task.CompletedTask;
            });

        var actions = new[]
        {
            new IoAction(IoActionKind.BringToWall, 1, 1, 1, null, null, LinkChannelId: 1, Param: "explode"),
            new IoAction(IoActionKind.Snapshot, 1, 1, 1, null, null, LinkChannelId: 1, Param: "after"),
        };

        await executor.ExecuteAsync(actions);

        Assert.Equal(["explode", "after"], order);
        Assert.Contains(logs, line => line.Contains("boom"));
    }

    [Fact]
    public async Task SOP動作群組會依序展開步驟()
    {
        var order = new List<string>();
        var groupId = _sops.Add(
            "開門 SOP",
            null,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1, Param: "step1"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Snapshot, TargetChannelId: 1, Param: "step2"),
            ]);
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            sops: _sops,
            hostAction: (action, _) =>
            {
                lock (order)
                {
                    order.Add(action.Param!);
                }

                return Task.CompletedTask;
            });

        await executor.ExecuteAsync(
        [
            new IoAction(
                IoActionKind.Sop,
                RuleId: 9,
                ChannelId: 1,
                InputPortId: 2,
                OutputPortId: null,
                EventType: null,
                SopGroupId: groupId),
        ]);

        Assert.Equal(["step1", "step2"], order);
    }

    [Fact]
    public async Task SOP循環引用不會無限展開()
    {
        var order = new List<string>();
        var logs = new List<string>();
        var groupId = _sops.Add(
            "循環 SOP",
            null,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1, Param: "before")]);
        _sops.Update(
            groupId,
            "循環 SOP",
            null,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1, Param: "before"),
                new IoRuleActionRecord(0, 0, 1, IoActionKind.Sop, SopGroupId: groupId),
            ]);
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            sops: _sops,
            hostAction: (action, _) =>
            {
                lock (order)
                {
                    order.Add(action.Param!);
                }

                return Task.CompletedTask;
            },
            log: logs.Add);

        await executor.ExecuteAsync(
        [
            new IoAction(
                IoActionKind.Sop,
                RuleId: 9,
                ChannelId: 1,
                InputPortId: 2,
                OutputPortId: null,
                EventType: null,
                SopGroupId: groupId),
        ]);

        Assert.Equal(["before"], order);
        Assert.Contains(logs, line => line.Contains("循環"));
    }

    [Fact]
    public async Task 通知動作會排入通知佇列而不是同步等待()
    {
        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            notifications: notifications);

        await executor.ExecuteAsync(
        [
            new IoAction(
                IoActionKind.Notify,
                RuleId: 5,
                ChannelId: 1,
                InputPortId: 2,
                OutputPortId: null,
                EventType: "io_notify",
                Param: "gate open"),
        ]);

        Assert.Equal(1, notifications.PendingCount);
    }

    [Fact]
    public async Task 路由警報會寫入事件並交給路由處理器()
    {
        AlarmEventRecord? routed = null;
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            routeAlarm: record =>
            {
                routed = record;
                return Task.CompletedTask;
            });

        await executor.ExecuteAsync(
        [
            new IoAction(IoActionKind.RouteAlarm, 11, 1, 2, null, "io_gate"),
        ]);

        var row = Assert.Single(_events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal("io_gate", row.EventType);
        Assert.NotNull(routed);
        Assert.Equal(row.Id, routed!.Id);
        Assert.Equal(1, routed.ChannelId);
        Assert.Equal("io_gate", routed.EventType);
        Assert.Contains("rule=11", routed.Detail);
    }

    [Fact]
    public async Task 宿主餵入訊號會把通知動作排入通知服務()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.Notify, EventType: "io_notify", Param: "door")],
            IoTriggerMode.Edge,
            retriggerSec: 0);
        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        var host = new IoRuleHost(_ports, _rules, _events, Writer, notifications: notifications);

        await host.FeedAsync(di, physicalOn: true);

        Assert.Equal(1, notifications.PendingCount);
    }

    [Fact]
    public async Task 宿主會把規則的多個DO動作都寫到硬體()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        var do1 = _ports.Add(1, IoPortKind.Do, 1, "警報燈", IoPolarity.NormallyOpen);
        var do2 = _ports.Add(1, IoPortKind.Do, 2, "閘門繼電器", IoPolarity.NormallyOpen);
        _rules.Add(
            di,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do1),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do2),
            ],
            IoTriggerMode.Edge,
            retriggerSec: 0);
        var host = new IoRuleHost(_ports, _rules, _events, Writer);

        await host.FeedAsync(di, physicalOn: true);

        Assert.Equal(2, _writes.Count);
        Assert.Equal((do1, true), _writes[0]);
        Assert.Equal((do2, true), _writes[1]);
        Assert.True(host.GetOutputState(do1));
        Assert.True(host.GetOutputState(do2));
    }

    [Fact]
    public async Task 確認警報動作會呼叫確認處理器()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "復歸按鈕", IoPolarity.NormallyOpen);
        _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.AcknowledgeAlarms)],
            IoTriggerMode.Edge,
            retriggerSec: 0);

        var calls = 0;
        var logs = new List<string>();
        var host = new IoRuleHost(
            _ports,
            _rules,
            _events,
            Writer,
            log: logs.Add,
            acknowledgeAlarms: () =>
            {
                calls++;
                return 3;
            });

        await host.FeedAsync(di, physicalOn: true);

        Assert.Equal(1, calls);
        Assert.Contains(logs, line => line.Contains("清除 3 筆"));
    }

    [Fact]
    public async Task 舊規則的畫面連動欄位交給宿主處理器執行一次()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        _rules.Add(
            di,
            IoActionKind.Alarm,
            null,
            "motion",
            retriggerSec: 0,
            linkChannelId: 1,
            linkFullscreen: true,
            linkSnapshot: true,
            linkMap: true,
            resetSeconds: 5);

        var handled = new List<IoAction>();
        var host = new IoRuleHost(
            _ports,
            _rules,
            _events,
            Writer,
            hostAction: (action, _) =>
            {
                lock (handled)
                {
                    handled.Add(action);
                }

                return Task.CompletedTask;
            });

        await host.FeedAsync(di, physicalOn: true);

        var action = Assert.Single(handled);
        Assert.Equal(IoActionKind.Alarm, action.Kind);
        Assert.Equal(1, action.LinkChannelId);
        Assert.True(action.LinkFullscreen);
        Assert.True(action.LinkSnapshot);
        Assert.True(action.LinkMap);
        Assert.Equal(5, action.ResetSeconds);
        Assert.Single(_events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
    }

    [Fact]
    public async Task 新式帶畫面動作只交給宿主處理器一次()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1, LinkFullscreen: true)],
            IoTriggerMode.Edge,
            retriggerSec: 0);

        var handled = new List<IoAction>();
        var host = new IoRuleHost(
            _ports,
            _rules,
            _events,
            Writer,
            hostAction: (action, _) =>
            {
                lock (handled)
                {
                    handled.Add(action);
                }

                return Task.CompletedTask;
            });

        await host.FeedAsync(di, physicalOn: true);

        var action = Assert.Single(handled);
        Assert.Equal(IoActionKind.BringToWall, action.Kind);
        Assert.Equal(1, action.LinkChannelId);
        Assert.True(action.LinkFullscreen);
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch (IOException)
        {
        }
    }

    /// <summary>立即觸發的時鐘：記錄要求延遲多長，但不真的等，避免 CI 被牆鐘拖慢。</summary>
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

    [Fact]
    public async Task 緊急全開動作交給宿主處理器執行()
    {
        var seen = new List<IoAction>();
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            hostAction: (action, _) =>
            {
                lock (seen)
                {
                    seen.Add(action);
                }

                return Task.CompletedTask;
            });

        await executor.ExecuteAsync(
            [new IoAction(IoActionKind.AccessEmergency, 1, 1, 1, null, null, Param: "group:3")]);

        var action = Assert.Single(seen);
        Assert.Equal(IoActionKind.AccessEmergency, action.Kind);
        Assert.Equal("group:3", action.Param);
        Assert.Empty(_writes);
        Assert.Empty(_events.ListByRange(null, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1)));
    }
}
