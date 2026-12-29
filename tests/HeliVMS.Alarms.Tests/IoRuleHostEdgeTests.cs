using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// <see cref="IoRuleHost"/> 的 Reload／Reset／GetInputState／ConfigureIntegrations、
/// SOP 群組動作、Null 寫入器與輸出復歸計時器替換（§328）。
/// </summary>
public sealed class IoRuleHostEdgeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;
    private readonly AlarmEventRepository _events;
    private readonly IoSopRepository _sops;
    private readonly List<(long PortId, bool On)> _writes = [];

    public IoRuleHostEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-iohost-edge-{Guid.NewGuid():N}.db");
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
                cmd.Parameters.AddWithValue("$n", "IO 宿主邊界頻道");
                cmd.Parameters.AddWithValue("$m", "rtsp://127.0.0.1:8554/iohost");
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
    public async Task Reload與Reset會清空引擎狀態並可重新觸發()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        _rules.Add(di, IoActionKind.Alarm, null, "io_trigger");
        var host = new IoRuleHost(_ports, _rules, _events, Writer);

        await host.FeedAsync(di, physicalOn: true);
        Assert.Equal(true, host.GetInputState(di));
        Assert.Single(_events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));

        host.Reload();
        Assert.Null(host.GetInputState(di));
        Assert.Null(host.GetOutputState(di));

        await host.FeedAsync(di, physicalOn: true);
        Assert.Equal(2, _events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue).Count);

        host.Reset();
        Assert.Null(host.GetInputState(di));
    }

    [Fact]
    public async Task ExecuteSopGroupAsync群組Id非正數直接返回()
    {
        var host = new IoRuleHost(_ports, _rules, _events, Writer);

        await host.ExecuteSopGroupAsync(0, ruleId: 1, channelId: 1, eventType: "io_sop");
        await host.ExecuteSopGroupAsync(-5, ruleId: 1, channelId: 1, eventType: "io_sop");

        Assert.Empty(_events.ListByRange(null, DateTime.MinValue, DateTime.MaxValue));
        Assert.Empty(_writes);
    }

    [Fact]
    public async Task ConfigureIntegrations後SOP步驟的通知路由確認宿主與ToggleDo都生效()
    {
        var doPort = _ports.Add(1, IoPortKind.Do, 1, "警報燈", IoPolarity.NormallyOpen);
        var groupId = _sops.Add(
            "整合 SOP",
            null,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.Notify, EventType: "io_notify", Param: "gate open"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.RouteAlarm, EventType: "io_gate"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.AcknowledgeAlarms, EventType: "io_ack"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.BringToWall, TargetChannelId: 1, Param: "wall"),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: doPort),
            ]);

        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        var logs = new List<string>();
        var routed = new List<AlarmEventRecord>();
        var hosted = new List<IoActionKind>();
        var host = new IoRuleHost(_ports, _rules, _events, Writer);
        host.ConfigureIntegrations(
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
            () => 1);

        await host.ExecuteSopGroupAsync(groupId, ruleId: 3, channelId: 1, eventType: "io_sop");

        Assert.Equal(1, notifications.PendingCount);
        Assert.Single(routed);
        Assert.Contains(IoActionKind.BringToWall, hosted);
        Assert.Contains(logs, l => l.Contains("清除 1 筆", StringComparison.Ordinal));
        Assert.Equal([(doPort, true)], _writes);
        Assert.Equal(true, host.GetOutputState(doPort));
    }

    [Fact]
    public async Task 未提供輸出寫入器與SetOutputWriter傳null時使用空寫入器()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        var doPort = _ports.Add(1, IoPortKind.Do, 1, "空寫入器繼電器", IoPolarity.NormallyOpen);
        _rules.Add(di, IoActionKind.ToggleDo, doPort, null, retriggerSec: 0, enabled: true);
        var host = new IoRuleHost(_ports, _rules, _events, outputWriter: null);

        await host.FeedAsync(di, physicalOn: true);
        Assert.Equal(true, host.GetOutputState(doPort));

        host.SetOutputWriter(null!);
        await host.FeedAsync(di, physicalOn: false);
        await host.FeedAsync(di, physicalOn: true);
        Assert.Equal(false, host.GetOutputState(doPort));
    }

    [Fact]
    public async Task 同一埠再次排定復歸會取消前一個計時器()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "門磁", IoPolarity.NormallyOpen);
        var doPort = _ports.Add(1, IoPortKind.Do, 1, "閘門繼電器", IoPolarity.NormallyOpen);
        _rules.Add(di, IoActionKind.ToggleDo, doPort, null, retriggerSec: 0, enabled: true, outputSeconds: 30);
        var host = new IoRuleHost(_ports, _rules, _events, Writer);

        await host.FeedAsync(di, physicalOn: true);  // 第一次排定 30 秒復歸
        await host.FeedAsync(di, physicalOn: false);
        await host.FeedAsync(di, physicalOn: true);  // 第二次排定：前一個計時器要先取消（Dispose）

        Assert.Equal(2, _writes.Count);
        Assert.Equal((doPort, true), _writes[^1]);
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
