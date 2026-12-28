using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 異常刷卡偵測（§277）：連續被拒、短時間多門、深夜刷卡、樓層權限不足、CSV 輸出、
/// 倉儲查詢帶門名與區間。
/// </summary>
public sealed class AccessAnomalyTests : IDisposable
{
    private static readonly DateTime Base = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessAnomalyRepository _anomalies;
    private readonly DoorEventRepository _events;

    public AccessAnomalyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-anomaly-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _anomalies = new AccessAnomalyRepository(_store);
        _events = new DoorEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private static DoorEvent Evt(
        long id,
        int doorId,
        string card,
        bool granted,
        string reason,
        DateTime atUtc) => new(id, 1, doorId, card, "In", granted, reason, atUtc, string.Empty);

    [Fact]
    public void 連續被拒達門檻會產生發現且未達門檻不算()
    {
        var events = new List<DoorEvent>
        {
            Evt(1, 1, "001", false, "unknown-card", Base),
            Evt(2, 1, "001", false, "unknown-card", Base.AddMinutes(1)),
            Evt(3, 1, "001", false, "unknown-card", Base.AddMinutes(2)),
            Evt(4, 2, "002", false, "expired", Base),
            Evt(5, 2, "002", false, "expired", Base.AddMinutes(1)),
        };

        var findings = AccessAnomalyDetector.Detect(events, new Dictionary<int, string> { [1] = "前門" }, TimeSpan.Zero, new AccessAnomalyOptions());

        var finding = Assert.Single(findings);
        Assert.Equal(AccessAnomalyRules.KindRepeatedDenials, finding.Kind);
        Assert.Equal("001", finding.CardId);
        Assert.Equal(3, finding.Count);
        Assert.Equal("前門", finding.DoorName);
        Assert.Equal(Base, finding.FirstAtUtc);
        Assert.Equal(Base.AddMinutes(2), finding.LastAtUtc);
        Assert.Contains("windowMinutes=5", finding.Detail);
    }

    [Fact]
    public void 短時間內不同門放行會產生發現而同門不算()
    {
        var events = new List<DoorEvent>
        {
            Evt(1, 1, "001", true, "ok", Base),
            Evt(2, 2, "001", true, "ok", Base.AddSeconds(30)),
            Evt(3, 3, "002", true, "ok", Base),
            Evt(4, 3, "002", true, "ok", Base.AddSeconds(20)),
        };

        var findings = AccessAnomalyDetector.Detect(events, null, TimeSpan.Zero, new AccessAnomalyOptions());

        var finding = Assert.Single(findings);
        Assert.Equal(AccessAnomalyRules.KindRapidDoorChange, finding.Kind);
        Assert.Equal("001", finding.CardId);
        Assert.Equal(2, finding.Count);
        Assert.Contains("doors=1,2", finding.Detail);
    }

    [Fact]
    public void 深夜時段放行會產生發現並套用時區偏移()
    {
        var events = new List<DoorEvent>
        {
            Evt(1, 1, "001", true, "ok", new DateTime(2026, 12, 28, 2, 30, 0, DateTimeKind.Utc)),
            Evt(2, 1, "002", true, "ok", Base),
            Evt(3, 1, "003", true, "ok", new DateTime(2026, 12, 28, 22, 0, 0, DateTimeKind.Utc)),
        };

        var utcFindings = AccessAnomalyDetector.Detect(events, null, TimeSpan.Zero, new AccessAnomalyOptions());
        var afterHours = Assert.Single(utcFindings, f => f.Kind == AccessAnomalyRules.KindAfterHours);
        Assert.Equal("001", afterHours.CardId);
        Assert.Contains("localHour=02", afterHours.Detail);

        // +8 時區：22:00 UTC 是隔天 06:00（不算深夜），02:30 UTC 是 10:30（不算）。
        var shifted = AccessAnomalyDetector.Detect(events, null, TimeSpan.FromHours(8), new AccessAnomalyOptions());
        Assert.DoesNotContain(shifted, f => f.Kind == AccessAnomalyRules.KindAfterHours);
    }

    [Fact]
    public void 樓層權限不足的拒絕會產生發現()
    {
        var events = new List<DoorEvent>
        {
            Evt(1, 1, "001", false, AccessDecision.CodeFloorNotPermitted, Base),
            Evt(2, 1, "001", false, "unknown-card", Base.AddMinutes(1)),
        };

        var findings = AccessAnomalyDetector.Detect(events, new Dictionary<int, string> { [1] = "前門" }, TimeSpan.Zero, new AccessAnomalyOptions());

        var finding = Assert.Single(findings, f => f.Kind == AccessAnomalyRules.KindFloorDenied);
        Assert.Equal("001", finding.CardId);
        Assert.Equal("前門", finding.DoorName);
        Assert.Contains("reason=floor-not-permitted", finding.Detail);
    }

    [Fact]
    public void CSV輸出含標題與中文類型且跳脫逗號()
    {
        var findings = new List<AccessAnomalyFinding>
        {
            new(AccessAnomalyRules.KindRepeatedDenials, "001", 1, "前門,東側", Base, Base.AddMinutes(2), 3, "doors=1;windowMinutes=5"),
        };

        var csv = AccessAnomalyCsv.Render(findings);

        var lines = csv.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("類型,卡號,門,首次時間(UTC),最後時間(UTC),次數,明細", lines[0]);
        Assert.Contains("連續被拒", lines[1]);
        Assert.Contains("前門,東側", lines[1]);
        Assert.Contains("2026-12-28T12:00:00.000Z", lines[1]);
        Assert.Contains(",3,", lines[1]);
    }

    [Fact]
    public void 查詢倉儲會讀取事件並帶門名與區間()
    {
        var deviceId = new AccessDeviceRepository(_store).Add("控制器", "192.168.1.50");
        var doorId = new AccessDoorRepository(_store).Add(deviceId, 1, "前門");
        for (var i = 0; i < 3; i++)
        {
            _events.Insert((int)deviceId, (int)doorId, "001", "In", granted: false, "unknown-card", Base.AddMinutes(-i));
        }

        var report = _anomalies.Query(new AccessAnomalyOptions(Days: 7), TimeSpan.Zero, Base.AddHours(1));

        Assert.Equal(7, report.Options.Days);
        Assert.Equal(Base.AddHours(1), report.ToUtc);
        Assert.Equal(Base.AddHours(1).AddDays(-7), report.FromUtc);
        var finding = Assert.Single(report.Findings);
        Assert.Equal(AccessAnomalyRules.KindRepeatedDenials, finding.Kind);
        Assert.Equal("前門", finding.DoorName);
        Assert.Equal((int)doorId, finding.DoorId);
    }
}
