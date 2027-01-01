using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// §440 刷卡觸發器比對核心：事件／方向／卡號比對、冷卻、延遲佇列、深度上限、去重與每分鐘上限。
/// </summary>
public sealed class AccessIoTriggerMatcherTests
{
    private static readonly DateTime T0 = new(2027, 1, 2, 9, 0, 0, DateTimeKind.Utc);

    private static AccessIoTriggerRule Rule(
        long id,
        string eventType = "granted",
        string action = "pulse",
        long? doorId = null,
        string direction = "",
        string cardMatch = "",
        int pulseSeconds = 3,
        int delayMs = 0,
        int cooldownSec = 0,
        bool enabled = true,
        int? ioPortId = 11) => new(
        id, $"規則{id}", doorId, eventType, direction, cardMatch, action,
        ioPortId, 5, pulseSeconds, delayMs, cooldownSec, enabled);

    private static AccessIoDoorEvent Event(
        string eventType = "granted",
        long doorId = 1,
        string direction = "In",
        string cardId = "A100",
        double offsetSeconds = 0,
        int depth = 0) => new(
        doorId, eventType, direction, cardId, T0.AddSeconds(offsetSeconds), depth);

    [Fact]
    public void 命中規則後排入延遲佇列並在到期時取出()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[] { Rule(1, delayMs: 250) };

        var scheduled = matcher.Evaluate(Event(), rules, T0);

        var action = Assert.Single(scheduled);
        Assert.Equal(1, action.TriggerId);
        Assert.Equal("pulse", action.Action);
        Assert.Equal(11, action.IoPortId);
        Assert.Equal(5, action.IoChannelId);
        Assert.Equal(3, action.PulseSeconds);
        Assert.Equal(T0.AddMilliseconds(250), action.DueUtc);
        Assert.Equal(1, action.Depth);
        Assert.Single(matcher.Pending);

        Assert.Empty(matcher.DrainDue(T0.AddMilliseconds(249)));
        var due = matcher.DrainDue(T0.AddMilliseconds(250));
        Assert.Single(due);
        Assert.Equal(1, due[0].TriggerId);
        Assert.Empty(matcher.Pending);
    }

    [Fact]
    public void 全域規則與門專屬規則都會命中並依規則編號排序()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[] { Rule(9, doorId: 1), Rule(3), Rule(5, doorId: 2) };
        var skips = new Dictionary<long, AccessIoTriggerSkip>();

        var scheduled = matcher.Evaluate(Event(doorId: 1), rules, T0, skips);

        Assert.Equal(new long[] { 3, 9 }, scheduled.Select(a => a.TriggerId).ToArray());
        Assert.Equal(AccessIoTriggerSkip.DoorMismatch, skips[5]);
    }

    [Fact]
    public void 停用與事件與方向與卡號不符的規則都會被略過並記原因()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[]
        {
            Rule(1, enabled: false),
            Rule(2, eventType: "denied"),
            Rule(3, direction: "Out"),
            Rule(4, cardMatch: "B9"),
            Rule(5),
        };
        var skips = new Dictionary<long, AccessIoTriggerSkip>();

        var scheduled = matcher.Evaluate(Event(direction: "In", cardId: "A100"), rules, T0, skips);

        Assert.Single(scheduled);
        Assert.Equal(5, scheduled[0].TriggerId);
        Assert.Equal(AccessIoTriggerSkip.Disabled, skips[1]);
        Assert.Equal(AccessIoTriggerSkip.EventTypeMismatch, skips[2]);
        Assert.Equal(AccessIoTriggerSkip.DirectionMismatch, skips[3]);
        Assert.Equal(AccessIoTriggerSkip.CardMismatch, skips[4]);
        Assert.False(skips.ContainsKey(5));
    }

    [Fact]
    public void 卡號前綴比對不分大小寫且空卡號不會命中指定前綴()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[] { Rule(1, cardMatch: "a1") };

        Assert.Single(matcher.Evaluate(Event(cardId: "A100"), rules, T0));
        Assert.Empty(matcher.Evaluate(Event(cardId: "B100", offsetSeconds: 2), rules, T0.AddSeconds(2)));
        Assert.Empty(matcher.Evaluate(Event(cardId: "", offsetSeconds: 4), rules, T0.AddSeconds(4)));
    }

    [Fact]
    public void 冷卻時間內同一規則不重複觸發而到期後可再觸發()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[] { Rule(1, cooldownSec: 10) };

        Assert.Single(matcher.Evaluate(Event(offsetSeconds: 0), rules, T0));
        var skips = new Dictionary<long, AccessIoTriggerSkip>();
        Assert.Empty(matcher.Evaluate(Event(offsetSeconds: 5, cardId: "B200"), rules, T0.AddSeconds(5), skips));
        Assert.Equal(AccessIoTriggerSkip.CoolingDown, skips[1]);
        Assert.Single(matcher.Evaluate(Event(offsetSeconds: 10, cardId: "C300"), rules, T0.AddSeconds(10)));
    }

    [Fact]
    public void 同一事件指紋在去重窗內只排一次()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[] { Rule(1) };

        Assert.Single(matcher.Evaluate(Event(), rules, T0));
        var skips = new Dictionary<long, AccessIoTriggerSkip>();
        Assert.Empty(matcher.Evaluate(Event(), rules, T0.AddMilliseconds(500), skips));
        Assert.Equal(AccessIoTriggerSkip.Duplicate, skips[1]);
        Assert.Single(matcher.Evaluate(Event(), rules, T0.AddSeconds(2)));
    }

    [Fact]
    public void 因果鏈深度達上限後不再延伸()
    {
        var matcher = new AccessIoTriggerMatcher(maxDepth: 4);
        var rules = new[] { Rule(1) };

        var fromDepth3 = matcher.Evaluate(Event(cardId: "D1", depth: 3), rules, T0);
        var action = Assert.Single(fromDepth3);
        Assert.Equal(4, action.Depth);

        var skips = new Dictionary<long, AccessIoTriggerSkip>();
        Assert.Empty(matcher.Evaluate(Event(cardId: "D2", depth: 4), rules, T0.AddSeconds(2), skips));
        Assert.Equal(AccessIoTriggerSkip.DepthExceeded, skips[1]);
    }

    [Fact]
    public void 每分鐘動作數上限會擋下超量並在窗過後恢復()
    {
        var matcher = new AccessIoTriggerMatcher(maxPerMinute: 2);
        var rules = new[] { Rule(1) };

        Assert.Single(matcher.Evaluate(Event(cardId: "A1", offsetSeconds: 0), rules, T0));
        Assert.Single(matcher.Evaluate(Event(cardId: "A2", offsetSeconds: 1), rules, T0.AddSeconds(1)));
        var skips = new Dictionary<long, AccessIoTriggerSkip>();
        Assert.Empty(matcher.Evaluate(Event(cardId: "A3", offsetSeconds: 2), rules, T0.AddSeconds(2), skips));
        Assert.Equal(AccessIoTriggerSkip.RateLimited, skips[1]);

        Assert.Single(matcher.Evaluate(Event(cardId: "A4", offsetSeconds: 62), rules, T0.AddSeconds(62)));
    }

    [Fact]
    public void 重置會清空冷卻去重與延遲佇列()
    {
        var matcher = new AccessIoTriggerMatcher();
        var rules = new[] { Rule(1, delayMs: 500, cooldownSec: 30) };

        Assert.Single(matcher.Evaluate(Event(), rules, T0));
        Assert.Single(matcher.Pending);

        matcher.Reset();

        Assert.Empty(matcher.Pending);
        Assert.Single(matcher.Evaluate(Event(), rules, T0));
    }

    [Fact]
    public void 建構子拒絕不合法的深度與每分鐘上限()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccessIoTriggerMatcher(maxDepth: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AccessIoTriggerMatcher(maxPerMinute: 0));
    }
}
