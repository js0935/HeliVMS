namespace HeliVMS.Storage.Tests;

/// <summary>
/// §17 多動作／觸發語意的引擎契約：edge 只看上升沿、level 在邏輯值為真期間可重複觸發，
/// 一條規則可帶多個有序動作（多顆 DO 各自反相）。純引擎不做任何落地，這裡釘住的是
/// 「什麼時候該產生哪些動作」——錯了就是規則不觸發、重複觸發或驅動錯的繼電器。
/// </summary>
public sealed class IoRuleEngineAutomationTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;

    public IoRuleEngineAutomationTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ioengine-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _ports = new IoPortRepository(_store);
        _rules = new IoRuleRepository(_store);
    }

    private static DateTime Base() => new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private long AddDi(int number = 1, string name = "門磁")
        => _ports.Add(1, IoPortKind.Di, number, name, IoPolarity.NormallyOpen);

    private long AddDo(int number = 1, string name = "警報燈")
        => _ports.Add(1, IoPortKind.Do, number, name, IoPolarity.NormallyOpen);

    private IoRuleEngine MakeEngine() => new(_ports.List(), _rules.List());

    [Fact]
    public void 邊緣模式只在上升沿觸發()
    {
        var di = AddDi();
        _rules.Add(di, IoActionKind.Alarm, null, "io_trigger", retriggerSec: 0);
        var engine = MakeEngine();

        Assert.Empty(engine.OnInput(di, false, Base()));
        Assert.Single(engine.OnInput(di, true, Base().AddSeconds(1)));
        Assert.Empty(engine.OnInput(di, true, Base().AddSeconds(2)));
        Assert.Empty(engine.OnInput(di, false, Base().AddSeconds(3)));
        Assert.Single(engine.OnInput(di, true, Base().AddSeconds(4)));
    }

    [Fact]
    public void 持續模式在邏輯值為真期間會再觸發()
    {
        var di = AddDi();
        _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger")],
            IoTriggerMode.Level,
            retriggerSec: 0);
        var engine = MakeEngine();

        Assert.Single(engine.OnInput(di, true, Base()));
        Assert.Single(engine.OnInput(di, true, Base().AddSeconds(1)));
        Assert.Empty(engine.OnInput(di, false, Base().AddSeconds(2)));
    }

    [Fact]
    public void 持續模式的冷卻會節流重複饋入()
    {
        var di = AddDi();
        _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.Alarm, EventType: "io_trigger")],
            IoTriggerMode.Level,
            retriggerSec: 10);
        var engine = MakeEngine();

        Assert.Single(engine.OnInput(di, true, Base()));
        Assert.Empty(engine.OnInput(di, true, Base().AddSeconds(5)));
        Assert.Single(engine.OnInput(di, true, Base().AddSeconds(10)));
    }

    [Fact]
    public void 沒有輸出埠的動作冷卻也一致生效()
    {
        var di = AddDi();
        _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.Sound, SoundPath: "alarm.wav")],
            IoTriggerMode.Edge,
            retriggerSec: 60);
        var engine = MakeEngine();

        Assert.Single(engine.OnInput(di, true, Base()));
        Assert.Empty(engine.OnInput(di, false, Base().AddSeconds(1)));
        Assert.Empty(engine.OnInput(di, true, Base().AddSeconds(30)));
        Assert.Empty(engine.OnInput(di, false, Base().AddSeconds(60)));
        Assert.Single(engine.OnInput(di, true, Base().AddSeconds(61)));
    }

    [Fact]
    public void 一條規則可以驅動多個DO輸出()
    {
        var di = AddDi();
        var do1 = AddDo(1, "警報燈");
        var do2 = AddDo(2, "閘門繼電器");
        _rules.Add(
            di,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do1),
                new IoRuleActionRecord(0, 0, 0, IoActionKind.ToggleDo, OutputPortId: do2),
            ],
            IoTriggerMode.Edge,
            retriggerSec: 0);
        var engine = MakeEngine();

        var first = engine.OnInput(di, true, Base());
        Assert.Equal(2, first.Count);
        Assert.Equal(do1, first[0].OutputPortId);
        Assert.Equal(do2, first[1].OutputPortId);
        Assert.True(first[0].OutputOn);
        Assert.True(first[1].OutputOn);
        Assert.True(engine.GetOutputState(do1));
        Assert.True(engine.GetOutputState(do2));

        engine.OnInput(di, false, Base().AddSeconds(1));
        var second = engine.OnInput(di, true, Base().AddSeconds(2));
        Assert.Equal(2, second.Count);
        Assert.False(second[0].OutputOn);
        Assert.False(second[1].OutputOn);
        Assert.False(engine.GetOutputState(do1));
        Assert.False(engine.GetOutputState(do2));
    }

    [Fact]
    public void 多動作依序號順序產出而不是清單位置()
    {
        var di = AddDi();
        var port = _ports.Get(di)!;
        var rule = new IoRuleRecord(
            1,
            di,
            IoActionKind.Alarm,
            null,
            "io_trigger",
            RetriggerSec: 0,
            Enabled: true,
            Actions:
            [
                new IoRuleActionRecord(2, 1, 1, IoActionKind.Alarm, EventType: "second"),
                new IoRuleActionRecord(1, 1, 0, IoActionKind.Alarm, EventType: "first"),
            ]);
        var engine = new IoRuleEngine([port], [rule]);

        var actions = engine.OnInput(di, true, Base());

        Assert.Equal(2, actions.Count);
        Assert.Equal("first", actions[0].EventType);
        Assert.Equal("second", actions[1].EventType);
        Assert.Equal(0, actions[0].ActionSeq);
        Assert.Equal(1, actions[1].ActionSeq);
    }

    [Fact]
    public void 舊規則沒有子列時由舊欄位合成單一動作()
    {
        var di = AddDi();
        var port = _ports.Get(di)!;
        var rule = new IoRuleRecord(
            7,
            di,
            IoActionKind.Alarm,
            null,
            "legacy_event",
            RetriggerSec: 0,
            Enabled: true,
            LinkChannelId: 3,
            LinkFullscreen: true,
            LinkSnapshot: true,
            LinkSoundPath: "legacy.wav",
            LinkMap: true,
            ResetSeconds: 15,
            OutputSeconds: 9);
        var engine = new IoRuleEngine([port], [rule]);

        var action = Assert.Single(engine.OnInput(di, true, Base()));

        Assert.Equal(IoActionKind.Alarm, action.Kind);
        Assert.Equal(7, action.RuleId);
        Assert.Equal(3, action.LinkChannelId);
        Assert.True(action.LinkFullscreen);
        Assert.True(action.LinkSnapshot);
        Assert.Equal("legacy.wav", action.LinkSoundPath);
        Assert.True(action.LinkMap);
        Assert.Equal(15, action.ResetSeconds);
        Assert.Equal(9, action.OutputSeconds);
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
}
