using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>IO 規則的緊急全開動作（§167）：參數（all／group:N）驗證與持久化。</summary>
public sealed class IoRuleAccessEmergencyActionTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly IoRuleRepository _rules;

    public IoRuleAccessEmergencyActionTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ioemerg-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _ports = new IoPortRepository(_store);
        _rules = new IoRuleRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void 緊急全開動作接受all與group參數並可讀回()
    {
        var di = _ports.Add(1, IoPortKind.Di, 1, "消防 DI", IoPolarity.NormallyOpen);
        var ruleId = _rules.Add(
            di,
            [
                new IoRuleActionRecord(0, 0, 0, IoActionKind.AccessEmergency, Param: "all"),
                new IoRuleActionRecord(0, 0, 1, IoActionKind.AccessEmergency, Param: "group:3"),
                new IoRuleActionRecord(0, 0, 2, IoActionKind.AccessEmergency),
            ]);

        var actions = _rules.ListActions(ruleId);
        Assert.Equal(3, actions.Count);
        Assert.All(actions, a => Assert.Equal(IoActionKind.AccessEmergency, a.ActionKind));
        Assert.Equal(["all", "group:3", null], actions.Select(a => a.Param));
    }

    [Fact]
    public void 緊急全開動作拒絕無法解析的參數()
    {
        var di = _ports.Add(1, IoPortKind.Di, 2, "消防 DI2", IoPolarity.NormallyOpen);

        Assert.Throws<ArgumentException>(() => _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.AccessEmergency, Param: "bogus")]));
        Assert.Throws<ArgumentException>(() => _rules.Add(
            di,
            [new IoRuleActionRecord(0, 0, 0, IoActionKind.AccessEmergency, Param: "group:0")]));
        Assert.Empty(_rules.List());
    }
}
