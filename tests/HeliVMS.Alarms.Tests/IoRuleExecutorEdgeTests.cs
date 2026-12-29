using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// <see cref="IoRuleExecutor"/> 的設定缺漏、未知動作、SOP 展開失敗與 ToggleDo 後備狀態（§327）。
/// 全部用真實 SqliteStore 與假寫入器，不需硬體。
/// </summary>
public sealed class IoRuleExecutorEdgeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AlarmEventRepository _events;
    private readonly IoSopRepository _sops;
    private readonly List<(long PortId, bool On)> _writes = [];

    public IoRuleExecutorEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ioexec-edge-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new AlarmEventRepository(_store);
        _sops = new IoSopRepository(_store);
        _store.Execute(
            """
            INSERT INTO channels (device_id, name, main_rtsp, sub_rtsp, codec, audio_enabled, audio_encoder)
            VALUES (NULL, $n, $m, NULL, 'h264', 1, 'copy');
            """,
            cmd =>
            {
                cmd.Parameters.AddWithValue("$n", "IO 邊界測試頻道");
                cmd.Parameters.AddWithValue("$m", "rtsp://127.0.0.1:8554/edge");
            });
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

    private IIoOutputWriter Writer => new RecordingWriter(_writes);

    [Fact]
    public async Task 未設定整合時各動作只記日誌而不擲例外()
    {
        var logs = new List<string>();
        var executor = new IoRuleExecutor(_events, () => Writer, log: logs.Add);

        await executor.ExecuteAsync(
        [
            new IoAction(IoActionKind.Notify, RuleId: 5, ChannelId: 1, InputPortId: 2, OutputPortId: null, EventType: "io_notify"),
            new IoAction(IoActionKind.AcknowledgeAlarms, RuleId: 6, ChannelId: 1, InputPortId: 2, OutputPortId: null, EventType: "io_ack"),
            new IoAction(IoActionKind.ToggleDo, RuleId: 7, ChannelId: 1, InputPortId: 2, OutputPortId: null, EventType: "io_toggle"),
            new IoAction(IoActionKind.Sop, RuleId: 8, ChannelId: 1, InputPortId: 2, OutputPortId: null, EventType: "io_sop"),
            new IoAction(IoActionKind.Sop, RuleId: 9, ChannelId: 1, InputPortId: 2, OutputPortId: null, EventType: "io_sop", SopGroupId: 3),
            new IoAction((IoActionKind)9999, RuleId: 10, ChannelId: 1, InputPortId: 2, OutputPortId: null, EventType: "io_unknown"),
        ]);

        Assert.Contains(logs, l => l.Contains("通知動作未設定通知服務", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("確認警報動作未設定處理器", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("ToggleDo 動作沒有輸出埠", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("SOP 動作沒有指定群組", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("SOP 動作未設定群組存取", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("未知動作種類", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 沒有頻道的警報與路由動作不寫事件()
    {
        var routed = 0;
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            routeAlarm: _ =>
            {
                Interlocked.Increment(ref routed);
                return Task.CompletedTask;
            });

        await executor.ExecuteAsync(
        [
            new IoAction(IoActionKind.Alarm, RuleId: 1, ChannelId: 0, InputPortId: 1, OutputPortId: null, EventType: "io_trigger"),
            new IoAction(IoActionKind.RouteAlarm, RuleId: 2, ChannelId: 0, InputPortId: 1, OutputPortId: null, EventType: "io_gate"),
        ]);

        Assert.Empty(_events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Equal(0, routed);
    }

    [Fact]
    public async Task SOP群組不存在會記日誌且不展開()
    {
        var logs = new List<string>();
        var executor = new IoRuleExecutor(_events, () => Writer, sops: _sops, log: logs.Add);

        await executor.ExecuteAsync(
            [new IoAction(IoActionKind.Sop, RuleId: 1, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_sop", SopGroupId: 999)]);

        Assert.Contains(logs, l => l.Contains("SOP 群組 999 不存在", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SOP巢狀超過深度上限會停止展開()
    {
        var logs = new List<string>();
        // 由深往淺建：g8 是空群組，g7 指向 g8，…，g0 指向 g1。
        var deepest = _sops.Add("g8", null, [new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1)]);
        var next = deepest;
        for (var level = 7; level >= 0; level--)
        {
            next = _sops.Add(
                $"g{level}",
                null,
                [new IoRuleActionRecord(0, 0, 0, IoActionKind.Sop, SopGroupId: next)]);
        }

        var executor = new IoRuleExecutor(_events, () => Writer, sops: _sops, log: logs.Add);

        await executor.ExecuteAsync(
            [new IoAction(IoActionKind.Sop, RuleId: 1, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_sop", SopGroupId: next)]);

        Assert.Contains(logs, l => l.Contains("展開超過深度上限 8", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SOP的ToggleDo步驟未注入狀態時使用後備切換狀態()
    {
        var groupId = _sops.Add(
            "toggle SOP",
            null,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: 5)]);
        var executor = new IoRuleExecutor(_events, () => Writer, sops: _sops);

        var action = new IoAction(IoActionKind.Sop, RuleId: 1, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_sop", SopGroupId: groupId);

        await executor.ExecuteAsync([action]);
        await executor.ExecuteAsync([action]);

        // 後備狀態第一次 false→true、第二次 true→false。
        Assert.Equal([(5L, true), (5L, false)], _writes);
    }

    [Fact]
    public async Task SOP的ToggleDo步驟有注入狀態時以注入者為準()
    {
        var groupId = _sops.Add(
            "toggle SOP injected",
            null,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: 5)]);
        var calls = 0;
        var executor = new IoRuleExecutor(
            _events,
            () => Writer,
            sops: _sops,
            toggleOutputState: _ =>
            {
                Interlocked.Increment(ref calls);
                return true;
            });

        await executor.ExecuteAsync(
            [new IoAction(IoActionKind.Sop, RuleId: 1, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_sop", SopGroupId: groupId)]);

        Assert.Equal(1, calls);
        Assert.Equal([(5L, true)], _writes);
    }

    [Fact]
    public async Task Configure之後通知路由確認與宿主動作都會生效()
    {
        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        var logs = new List<string>();
        var routed = new List<AlarmEventRecord>();
        var hosted = new List<IoActionKind>();
        var acknowledged = 0;

        var executor = new IoRuleExecutor(_events, () => Writer);
        executor.Configure(
            _sops,
            notifications,
            record =>
            {
                routed.Add(record);
                return Task.CompletedTask;
            },
            (action, _) =>
            {
                hosted.Add(action.Kind);
                return Task.CompletedTask;
            },
            logs.Add,
            () =>
            {
                Interlocked.Increment(ref acknowledged);
                return 2;
            });

        await executor.ExecuteAsync(
        [
            new IoAction(IoActionKind.Notify, RuleId: 1, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_notify", Param: "gate"),
            new IoAction(IoActionKind.RouteAlarm, RuleId: 2, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_gate"),
            new IoAction(IoActionKind.AcknowledgeAlarms, RuleId: 3, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_ack"),
            new IoAction(IoActionKind.BringToWall, RuleId: 4, ChannelId: 1, InputPortId: 1, OutputPortId: null, EventType: "io_wall", LinkChannelId: 1),
        ]);

        Assert.Equal(1, notifications.PendingCount);
        Assert.Single(routed);
        Assert.Equal(1, acknowledged);
        Assert.Contains(logs, l => l.Contains("清除 2 筆", StringComparison.Ordinal));
        Assert.Contains(IoActionKind.BringToWall, hosted);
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
