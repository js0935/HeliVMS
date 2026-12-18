using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>M62（§5.10）：複合事件規則——match／all／any／not／within／count／timeBetween。</summary>
public class RuleEngineTests
{
    private static AiRuleRecord Rule(int id, string name, string expr, string actions = "{}", bool enabled = true)
        => new(id, name, expr, actions, enabled, "2026-01-01T00:00:00.000Z");

    private static AlarmEventRecord Evt(DateTime utc, string type, int channel = 1) => new()
    {
        StartUtc = utc,
        EventType = type,
        ChannelId = channel,
    };

    private static DateTime T(int second) =>
    new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc).AddSeconds(second);

    private static DateTime Local(int hour, int minute) => new(2026, 1, 2, hour, minute, 0);

    [Fact]
    public void Match_byEventType_And_Channel()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "motion on 3",
                """{"match":{"eventType":"motion","channelId":3}}"""),
        });

        Assert.Empty(eval.Feed(Evt(T(0), "motion", channel: 1)));
        Assert.Empty(eval.Feed(Evt(T(1), "ai_intrusion", channel: 3)));
        var hit = Assert.Single(eval.Feed(Evt(T(2), "motion", channel: 3)));
        Assert.Equal("motion on 3", hit.Name);
    }

    [Fact]
    public void All_RequiresEveryChild()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "both",
                """{"all":[{"match":{"eventType":"motion"}},{"match":{"channelId":5}}]}"""),
        });

        Assert.Empty(eval.Feed(Evt(T(0), "motion", channel: 1)));
        Assert.Single(eval.Feed(Evt(T(1), "motion", channel: 5)));
    }

    [Fact]
    public void Any_SatisfiedBySingleChild()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "either",
                """{"any":[{"match":{"eventType":"tamper"}},{"match":{"eventType":"ai_intrusion"}}]}"""),
        });

        Assert.Single(eval.Feed(Evt(T(0), "tamper")));
        Assert.Single(eval.Feed(Evt(T(1), "ai_intrusion")));
        Assert.Empty(eval.Feed(Evt(T(2), "motion")));
    }

    [Fact]
    public void 任一條件規則會對任一符合的事件命中()
    {
        var expr = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("tamper", 1),
            new RuleConditionForm("ai_intrusion", 2),
        ],
            RuleMatchMode.Any);
        var eval = new RuleEvaluator(new[] { Rule(1, "either", expr!) });

        // 兩條條件各自命中，但事件類型與頻道不符時不命中。
        Assert.Single(eval.Feed(Evt(T(0), "tamper", channel: 1)));
        Assert.Empty(eval.Feed(Evt(T(1), "tamper", channel: 2)));
        Assert.Single(eval.Feed(Evt(T(2), "ai_intrusion", channel: 2)));
        Assert.Empty(eval.Feed(Evt(T(3), "motion", channel: 1)));
    }

    [Fact]
    public void 時段加任一條件的規則只會在時段內符合任一事件時命中()
    {
        var expr = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("tamper", 1),
        ],
            RuleMatchMode.Any,
            timeStartHhmm: 800,
            timeEndHhmm: 1800);
        var eval = new RuleEvaluator(new[] { Rule(1, "daytime either", expr!) });

        Assert.Single(eval.Feed(new AlarmEventRecord { StartUtc = Local(9, 0), EventType = "motion", ChannelId = 1 }));
        Assert.Empty(eval.Feed(new AlarmEventRecord { StartUtc = Local(20, 0), EventType = "tamper", ChannelId = 1 }));
        Assert.Empty(eval.Feed(new AlarmEventRecord { StartUtc = Local(10, 0), EventType = "offline", ChannelId = 1 }));
    }

    [Fact]
    public void Not_Inverts()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "no motion",
                """{"not":{"match":{"eventType":"motion"}}}"""),
        });

        Assert.Empty(eval.Feed(Evt(T(0), "motion")));
        Assert.Single(eval.Feed(Evt(T(1), "offline")));
    }

    [Fact]
    public void Within_Fires_OnlyWhenPrecededInsideWindow()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "intrusion after motion",
                """{"all":[{"match":{"eventType":"ai_intrusion"}},{"within":{"seconds":30,"match":{"eventType":"motion"}}}]}"""),
        });

        Assert.Empty(eval.Feed(Evt(T(0), "motion")));
        var hit = Assert.Single(eval.Feed(Evt(T(20), "ai_intrusion")));
        Assert.Equal("intrusion after motion", hit.Name);
    }

    [Fact]
    public void Within_Misses_WhenPrecedingEventOutsideWindow()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "intrusion after motion",
                """{"all":[{"match":{"eventType":"ai_intrusion"}},{"within":{"seconds":30,"match":{"eventType":"motion"}}}]}"""),
        });

        eval.Feed(Evt(T(0), "motion"));
        Assert.Empty(eval.Feed(Evt(T(40), "ai_intrusion")));
    }

    [Fact]
    public void Count_RequiresAtLeastNWithinWindow()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "three motions",
                """{"count":{"atLeast":3,"seconds":60,"match":{"eventType":"motion"}}}"""),
        });

        Assert.Empty(eval.Feed(Evt(T(0), "motion")));
        Assert.Empty(eval.Feed(Evt(T(1), "motion")));
        Assert.Single(eval.Feed(Evt(T(2), "motion")));

        var eval2 = new RuleEvaluator(new[]
        {
            Rule(2, "two motions in 10s",
                """{"count":{"atLeast":2,"seconds":10,"match":{"eventType":"motion"}}}"""),
        });
        Assert.Empty(eval2.Feed(Evt(T(0), "motion")));
        Assert.Single(eval2.Feed(Evt(T(5), "motion")));
    }

    [Fact]
    public void CountWindow_DropsOldEvents_ByBufferSpan()
    {
        var eval = new RuleEvaluator(
            new[]
            {
                Rule(1, "within 8h",
                    """{"within":{"seconds":100000,"match":{"eventType":"motion"}}}"""),
            },
            bufferSpan: TimeSpan.FromSeconds(30));

        eval.Feed(Evt(T(0), "motion"));
        Assert.Empty(eval.Feed(Evt(T(120), "ai_intrusion")));
        Assert.Equal(1, eval.BufferCount);
    }

    [Fact]
    public void TimeBetween_HitsInWindow_AndMissesOutside()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "business hours", """{"timeBetween":{"start":930,"end":1800}}"""),
        });

        var un = new AlarmEventRecord { StartUtc = Local(10, 0), EventType = "motion" };
        Assert.Single(eval.Feed(un));
        var outside = new AlarmEventRecord { StartUtc = Local(20, 0), EventType = "motion" };
        Assert.Empty(eval.Feed(outside));
    }

    [Fact]
    public void TimeBetween_Overnight_IncludesEndOfDay()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "night window", """{"timeBetween":{"start":2200,"end":200}}"""),
        });

        Assert.Single(eval.Feed(new AlarmEventRecord { StartUtc = Local(23, 0), EventType = "motion" }));
        Assert.Single(eval.Feed(new AlarmEventRecord { StartUtc = Local(1, 0), EventType = "motion" }));
        Assert.Empty(eval.Feed(new AlarmEventRecord { StartUtc = Local(5, 0), EventType = "motion" }));
    }

    [Fact]
    public void Actions_SurfacedOnMatch()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "escalate", """{"match":{"eventType":"ai_tailgating"}}""",
                """{"severity":"critical","tag":"escalated","notify":true}"""),
        });

        var hit = Assert.Single(eval.Feed(Evt(T(0), "ai_tailgating")));
        Assert.Equal("critical", hit.Actions.Severity);
        Assert.Equal("escalated", hit.Actions.Tag);
        Assert.True(hit.Actions.Notify);
    }

    [Fact]
    public void DisabledAndInvalidRules_AreIgnored()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "disabled", """{"match":{"eventType":"motion"}}""", enabled: false),
            Rule(2, "broken", "not-json{{{{"),
        });

        Assert.Empty(eval.Feed(Evt(T(0), "motion")));
    }

    [Fact]
    public void Reset_ClearsWindow()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "intrusion after motion",
                """{"all":[{"match":{"eventType":"ai_intrusion"}},{"within":{"seconds":60,"match":{"eventType":"motion"}}}]}"""),
        });

        eval.Feed(Evt(T(0), "motion"));
        Assert.Equal(1, eval.BufferCount);
        eval.Reset();
        Assert.Equal(0, eval.BufferCount);
        Assert.Empty(eval.Feed(Evt(T(10), "ai_intrusion")));
    }

    [Fact]
    public void Expression_RoundTrips_ThroughJson()
    {
        const string json =
            """{"all":[{"match":{"eventType":"ai_intrusion"}},{"within":{"seconds":60,"match":{"eventType":"motion"}}},{"timeBetween":{"start":900,"end":2200}}]}""";
        var node = RuleExpressionNode.Parse(json);

        var reparsed = RuleExpressionNode.Parse(node!.ToJson());
        Assert.NotNull(reparsed);
        Assert.NotNull(reparsed!.All);
        Assert.Equal(3, reparsed.All!.Count);
        Assert.NotNull(reparsed.All[1].Within);
        Assert.Equal(60, reparsed.All[1].Within!.Seconds);
        Assert.NotNull(reparsed.All[1].Within!.Match);
        Assert.Equal("motion", reparsed.All[1].Within!.Match!.EventType);
    }

    private static AlarmEventRecord At(int year, int month, int day, int hour, string type = "motion", int channel = 1)
        => new()
        {
            StartUtc = new DateTime(year, month, day, hour, 30, 0, DateTimeKind.Unspecified),
            EventType = type,
            ChannelId = channel,
        };

    [Fact]
    public void 每週排程只會在勾選的星期與小時命中()
    {
        // 2026-01-04 是週日（QCV8001 的列 0）；遮罩只勾週日 10 時。
        Assert.Equal(DayOfWeek.Sunday, new DateTime(2026, 1, 4).DayOfWeek);

        var hours = new int[7];
        hours[0] = 1 << 10;
        var expr = RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion", 1)],
            RuleMatchMode.All,
            weekHours: hours);
        var eval = new RuleEvaluator(new[] { Rule(1, "sunday 10", expr!) });

        Assert.Single(eval.Feed(At(2026, 1, 4, 10)));
        Assert.Empty(eval.Feed(At(2026, 1, 4, 11)));
        Assert.Empty(eval.Feed(At(2026, 1, 5, 10)));
    }

    [Fact]
    public void 每週排程與時段同時存在時兩者都要成立()
    {
        var hours = Enumerable.Repeat(1 << 9, 7).ToArray();
        var expr = RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion", 1)],
            RuleMatchMode.All,
            timeStartHhmm: 800,
            timeEndHhmm: 1800,
            weekHours: hours);
        var eval = new RuleEvaluator(new[] { Rule(1, "nine only", expr!) });

        Assert.Single(eval.Feed(At(2026, 1, 5, 9)));
        Assert.Empty(eval.Feed(At(2026, 1, 5, 10)));

        var allDay = Enumerable.Repeat(RuleWeekSchedulePredicate.FullDayMask, 7).ToArray();
        var dayExpr = RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion", 1)],
            RuleMatchMode.All,
            timeStartHhmm: 800,
            timeEndHhmm: 1800,
            weekHours: allDay);
        var dayEval = new RuleEvaluator(new[] { Rule(2, "daytime", dayExpr!) });

        Assert.Single(dayEval.Feed(At(2026, 1, 5, 10)));
        Assert.Empty(dayEval.Feed(At(2026, 1, 5, 20)));
    }

    [Fact]
    public void 每週排程的遮罩無效時不命中()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "short", """{"weekSchedule":{"hours":[1,0,0]}}"""),
            Rule(2, "empty", """{"weekSchedule":{}}"""),
            Rule(3, "negative", """{"weekSchedule":{"hours":[-1,0,0,0,0,0,0]}}"""),
            Rule(4, "overflow", """{"weekSchedule":{"hours":[16777216,0,0,0,0,0,0]}}"""),
        });

        Assert.Empty(eval.Feed(At(2026, 1, 4, 0)));
        Assert.Empty(eval.Feed(At(2026, 1, 4, 10)));
    }

    private static string ResetActions(int value, int unit)
        => RuleExpressionBuilder.BuildActions(
            "critical",
            null,
            notify: true,
            reset: new RuleResetSetting(value, unit));

    [Fact]
    public void ResetTime鎖存期間不重複命中且到期後自動復歸()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion","channelId":1}}""",
                ResetActions(10, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion")));
        Assert.Empty(eval.Feed(Evt(T(5), "motion")));
        Assert.Empty(eval.Feed(Evt(T(9), "motion")));
        var again = Assert.Single(eval.Feed(Evt(T(19), "motion")));
        Assert.Equal("latch", again.Name);
        Assert.Equal(1, eval.ActiveAlarmCount);
    }

    [Fact]
    public void ResetTime鎖存期間重複命中會延後到期()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion","channelId":1}}""",
                ResetActions(10, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion")));
        Assert.Empty(eval.Feed(Evt(T(8), "motion")));
        Assert.Empty(eval.Feed(Evt(T(12), "motion")));
        Assert.Single(eval.Feed(Evt(T(22), "motion")));
    }

    [Fact]
    public void ResetTime的鎖存以規則與頻道為單位()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion"}}""",
                ResetActions(10, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion", channel: 1)));
        Assert.Single(eval.Feed(Evt(T(1), "motion", channel: 2)));
        Assert.Empty(eval.Feed(Evt(T(2), "motion", channel: 1)));
        Assert.Empty(eval.Feed(Evt(T(3), "motion", channel: 2)));
        Assert.Single(eval.Feed(Evt(T(12), "motion", channel: 1)));
        Assert.Single(eval.Feed(Evt(T(13), "motion", channel: 2)));
    }

    [Fact]
    public void ResetTime手動確認後可以再命中()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion","channelId":1}}""",
                ResetActions(60, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion")));
        Assert.Empty(eval.Feed(Evt(T(1), "motion")));
        Assert.True(eval.IsLatched(1, 1, T(2)));
        Assert.True(eval.Acknowledge(1, 1));
        Assert.False(eval.IsLatched(1, 1, T(2)));
        Assert.Single(eval.Feed(Evt(T(2), "motion")));

        eval.AcknowledgeAll();
        Assert.Equal(0, eval.ActiveAlarmCount);
        Assert.Single(eval.Feed(Evt(T(3), "motion")));
    }

    [Fact]
    public void 沒有ResetTime的規則每次命中都發出()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "plain", """{"match":{"eventType":"motion","channelId":1}}"""),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion")));
        Assert.Single(eval.Feed(Evt(T(1), "motion")));
        Assert.Equal(0, eval.ActiveAlarmCount);
    }

    [Fact]
    public void ResetTime的主動自動復歸會清掉到期狀態()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion","channelId":1}}""",
                ResetActions(5, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion")));
        eval.AutoReset(T(4));
        Assert.Equal(1, eval.ActiveAlarmCount);
        eval.AutoReset(T(5));
        Assert.Equal(0, eval.ActiveAlarmCount);
        Assert.Single(eval.Feed(Evt(T(5), "motion")));
    }

    [Fact]
    public void 規則鎖存狀態可依規則彙總並整條確認()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion"}}""", ResetActions(60, RuleResetTime.UnitSeconds)),
            Rule(2, "other", """{"match":{"eventType":"tamper"}}""", ResetActions(60, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion", channel: 1)));
        Assert.Single(eval.Feed(Evt(T(1), "motion", channel: 2)));
        Assert.Single(eval.Feed(Evt(T(2), "tamper", channel: 1)));

        var counts = eval.ActiveCountsByRule(T(3));
        Assert.Equal(2, counts[1]);
        Assert.Equal(1, counts[2]);

        Assert.Equal(2, eval.AcknowledgeRule(1));
        counts = eval.ActiveCountsByRule(T(4));
        Assert.False(counts.ContainsKey(1));
        Assert.Equal(1, counts[2]);
        Assert.Single(eval.Feed(Evt(T(5), "motion", channel: 1)));
        Assert.Empty(eval.Feed(Evt(T(6), "tamper", channel: 1)));
    }

    [Fact]
    public void 確認全部會回傳清除的鎖存筆數()
    {
        var eval = new RuleEvaluator(new[]
        {
            Rule(1, "latch", """{"match":{"eventType":"motion"}}""", ResetActions(60, RuleResetTime.UnitSeconds)),
        });

        Assert.Single(eval.Feed(Evt(T(0), "motion", channel: 1)));
        Assert.Single(eval.Feed(Evt(T(1), "motion", channel: 2)));
        Assert.Equal(2, eval.ActiveAlarmCount);

        Assert.Equal(2, eval.AcknowledgeAll());
        Assert.Equal(0, eval.ActiveAlarmCount);
        Assert.Empty(eval.ActiveCountsByRule(T(2)));
        Assert.Single(eval.Feed(Evt(T(2), "motion", channel: 1)));
    }
}