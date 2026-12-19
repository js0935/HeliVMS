using HeliVMS.Alarms;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 簡易表單 ↔ JSON 的往返（規則編輯器的「編輯」靠它）：組裝器產生的形狀必須能無損解回表單，
/// 而進階模式的手寫形狀（not／within／巢狀）必須拒解——硬解回表單會把規則改壞，
/// 編輯器寧可退回進階模式讓操作員看到原始 JSON。
/// </summary>
public class RuleExpressionParseTests
{
    [Fact]
    public void 組裝的單一比對能無損解回表單值()
    {
        var json = RuleExpressionBuilder.Build("motion", channelId: 7);

        var form = RuleExpressionBuilder.TryParseExpression(json);

        Assert.NotNull(form);
        Assert.Equal("motion", form!.EventType);
        Assert.Equal(7, form.ChannelId);
        Assert.Null(form.CountAtLeast);
        Assert.Null(form.TimeStartHhmm);
    }

    [Fact]
    public void 組裝的計數窗能無損解回表單值()
    {
        var json = RuleExpressionBuilder.Build("ai_person", channelId: null, countAtLeast: 3, countSeconds: 45);

        var form = RuleExpressionBuilder.TryParseExpression(json);

        Assert.NotNull(form);
        Assert.Equal("ai_person", form!.EventType);
        Assert.Null(form.ChannelId);
        Assert.Equal(3, form.CountAtLeast);
        Assert.Equal(45, form.CountSeconds);
    }

    [Fact]
    public void 組裝的時段加條件能無損解回表單值()
    {
        var json = RuleExpressionBuilder.Build("motion", channelId: 2, timeStartHhmm: 800, timeEndHhmm: 1800);

        var form = RuleExpressionBuilder.TryParseExpression(json);

        Assert.NotNull(form);
        Assert.Equal("motion", form!.EventType);
        Assert.Equal(2, form.ChannelId);
        Assert.Equal(800, form.TimeStartHhmm);
        Assert.Equal(1800, form.TimeEndHhmm);
    }

    [Fact]
    public void 舊的單一條件與時段形狀JSON不變()
    {
        // 既有規則存在資料庫裡；形狀一變，舊規則就不再能被表單編輯，或執行期解讀不同。
        Assert.Equal(
            """{"match":{"eventType":"motion","channelId":7}}""",
            RuleExpressionBuilder.Build("motion", channelId: 7));
        Assert.Equal(
            """{"match":{"eventType":"motion"}}""",
            RuleExpressionBuilder.Build("motion"));
        Assert.Equal(
            """{"count":{"atLeast":3,"seconds":45,"match":{"eventType":"ai_person"}}}""",
            RuleExpressionBuilder.Build("ai_person", countAtLeast: 3, countSeconds: 45));
        Assert.Equal(
            """{"all":[{"timeBetween":{"start":800,"end":1800}},{"match":{"eventType":"motion","channelId":2}}]}""",
            RuleExpressionBuilder.Build("motion", channelId: 2, timeStartHhmm: 800, timeEndHhmm: 1800));
    }

    [Fact]
    public void 組裝的任一多條件能無損解回表單值()
    {
        var json = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("tamper", 1),
            new RuleConditionForm("ai_intrusion", 2),
        ],
            RuleMatchMode.Any);

        var form = RuleExpressionBuilder.TryParseExpression(json);

        Assert.NotNull(form);
        Assert.Equal(RuleMatchMode.Any, form!.Mode);
        Assert.Equal(2, form.Conditions.Count);
        Assert.Equal("tamper", form.Conditions[0].EventType);
        Assert.Equal(1, form.Conditions[0].ChannelId);
        Assert.Equal("ai_intrusion", form.Conditions[1].EventType);
        Assert.Equal(2, form.Conditions[1].ChannelId);
        Assert.Null(form.TimeStartHhmm);
    }

    [Fact]
    public void 組裝的全部多條件與時段能無損解回表單值()
    {
        var json = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("motion", 5),
            new RuleConditionForm("ai_vehicle"),
        ],
            RuleMatchMode.All,
            timeStartHhmm: 800,
            timeEndHhmm: 1800);

        var form = RuleExpressionBuilder.TryParseExpression(json);

        Assert.NotNull(form);
        Assert.Equal(RuleMatchMode.All, form!.Mode);
        Assert.Equal(2, form.Conditions.Count);
        Assert.Equal("motion", form.Conditions[0].EventType);
        Assert.Equal(5, form.Conditions[0].ChannelId);
        Assert.Equal("ai_vehicle", form.Conditions[1].EventType);
        Assert.Null(form.Conditions[1].ChannelId);
        Assert.Equal(800, form.TimeStartHhmm);
        Assert.Equal(1800, form.TimeEndHhmm);
    }

    [Fact]
    public void 時段包任一條件與時段包全部條件的形狀都能往返()
    {
        // 任一＋時段的形狀是 all[timeBetween, any[...]]，不是 any[..., timeBetween] 或巢狀 any。
        var anyJson = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("tamper", 2),
        ],
            RuleMatchMode.Any,
            timeStartHhmm: 2200,
            timeEndHhmm: 600);
        Assert.Equal(
            """{"all":[{"timeBetween":{"start":2200,"end":600}},{"any":[{"match":{"eventType":"motion","channelId":1}},{"match":{"eventType":"tamper","channelId":2}}]}]}""",
            anyJson);

        var anyForm = RuleExpressionBuilder.TryParseExpression(anyJson);
        Assert.NotNull(anyForm);
        Assert.Equal(RuleMatchMode.Any, anyForm!.Mode);
        Assert.Equal(2, anyForm.Conditions.Count);
        Assert.Equal(2200, anyForm.TimeStartHhmm);
        Assert.Equal(600, anyForm.TimeEndHhmm);

        var allJson = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("ai_person", 1, CountAtLeast: 2, CountSeconds: 30),
        ],
            RuleMatchMode.All,
            timeStartHhmm: 900,
            timeEndHhmm: 1700);
        var allForm = RuleExpressionBuilder.TryParseExpression(allJson);
        Assert.NotNull(allForm);
        Assert.Equal(RuleMatchMode.All, allForm!.Mode);
        Assert.Equal(2, allForm.Conditions.Count);
        Assert.Equal(2, allForm.Conditions[1].CountAtLeast);
        Assert.Equal(30, allForm.Conditions[1].CountSeconds);
        Assert.Equal(900, allForm.TimeStartHhmm);
        Assert.Equal(1700, allForm.TimeEndHhmm);
    }

    [Theory]
    [InlineData("{\"any\":[{\"match\":{\"eventType\":\"motion\"}}]}")]
    [InlineData("{\"not\":{\"match\":{\"eventType\":\"motion\"}}}")]
    [InlineData("{\"within\":{\"seconds\":30,\"match\":{\"eventType\":\"motion\"}}}")]
    [InlineData("not json at all")]
    [InlineData("")]
    [InlineData(null)]
    public void 進階形狀與壞JSON拒絕解回表單(string? json)
    {
        Assert.Null(RuleExpressionBuilder.TryParseExpression(json));
    }

    [Theory]
    [InlineData("{\"any\":[{\"any\":[{\"match\":{\"eventType\":\"motion\"}},{\"match\":{\"eventType\":\"tamper\"}}]},{\"match\":{\"eventType\":\"offline\"}}]}")]
    [InlineData("{\"all\":[{\"match\":{\"eventType\":\"motion\"}},{\"not\":{\"match\":{\"eventType\":\"tamper\"}}}]}")]
    [InlineData("{\"all\":[{\"timeBetween\":{\"start\":800,\"end\":1800}},{\"any\":[{\"match\":{\"eventType\":\"motion\"}}]}]}")]
    [InlineData("{\"all\":[{\"any\":[{\"match\":{\"eventType\":\"motion\"}},{\"match\":{\"eventType\":\"tamper\"}}]},{\"match\":{\"eventType\":\"offline\"}}]}")]
    public void 巢狀與混合形狀仍拒絕解回表單(string json)
    {
        Assert.Null(RuleExpressionBuilder.TryParseExpression(json));
    }

    [Fact]
    public void 全部符合的不同事件類型會被判定為不可能成立()
    {
        // 「全部符合」對同一筆事件求值：motion 與 ai_intrusion 不可能同時是同一筆事件。
        Assert.False(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("ai_intrusion", 1),
        ],
            RuleMatchMode.All));

        Assert.False(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("motion", 2),
        ],
            RuleMatchMode.All));

        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("ai_intrusion", 1),
        ],
            RuleMatchMode.Any));

        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("motion", 1),
        ],
            RuleMatchMode.All));

        // 計數窗葉節點可由先前事件滿足，不要求目前事件符合自己的事件類型。
        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("ai_person", 1, CountAtLeast: 3, CountSeconds: 60),
        ],
            RuleMatchMode.All));
    }

    [Fact]
    public void 條件摘要會把多條件與時段寫成可讀文字()
    {
        Assert.Equal(
            "motion @ch7",
            RuleExpressionBuilder.DescribeExpression(RuleExpressionBuilder.Build("motion", channelId: 7)));
        Assert.Equal(
            "ai_person x3/45s",
            RuleExpressionBuilder.DescribeExpression(
                RuleExpressionBuilder.Build("ai_person", countAtLeast: 3, countSeconds: 45)));
        Assert.Equal(
            "08:00-18:00 motion @ch2",
            RuleExpressionBuilder.DescribeExpression(
                RuleExpressionBuilder.Build("motion", channelId: 2, timeStartHhmm: 800, timeEndHhmm: 1800)));
        Assert.Equal(
            "motion @ch1 OR ai_vehicle",
            RuleExpressionBuilder.DescribeExpression(RuleExpressionBuilder.BuildGroup(
            [
                new RuleConditionForm("motion", 1),
                new RuleConditionForm("ai_vehicle"),
            ],
                RuleMatchMode.Any)));
        Assert.Equal(
            "08:00-18:00 (motion @ch1 AND tamper @ch2)",
            RuleExpressionBuilder.DescribeExpression(RuleExpressionBuilder.BuildGroup(
            [
                new RuleConditionForm("motion", 1),
                new RuleConditionForm("tamper", 2),
            ],
                RuleMatchMode.All,
                timeStartHhmm: 800,
                timeEndHhmm: 1800)));
        Assert.Equal(string.Empty, RuleExpressionBuilder.DescribeExpression(""));
        Assert.Equal(string.Empty, RuleExpressionBuilder.DescribeExpression(null));
    }

    [Fact]
    public void 進階形狀的條件摘要退回原始JSON()
    {
        const string json = """{"not":{"match":{"eventType":"motion"}}}""";
        Assert.Equal(json, RuleExpressionBuilder.DescribeExpression(json));

        const string anySingle = """{"any":[{"match":{"eventType":"motion"}}]}""";
        Assert.Equal(anySingle, RuleExpressionBuilder.DescribeExpression(anySingle));
    }

    [Fact]
    public void 動作摘要會列出嚴重度標籤通知與備註()
    {
        var json = RuleExpressionBuilder.BuildActions("critical", "夜班", notify: false, comment: "請注意");

        Assert.Equal(
            "severity=critical tag=夜班 notify=off comment=請注意",
            RuleExpressionBuilder.DescribeActions(json));
        Assert.Equal(
            "severity=warning",
            RuleExpressionBuilder.DescribeActions(RuleExpressionBuilder.BuildActions("warning", null, notify: true)));
        Assert.Equal(string.Empty, RuleExpressionBuilder.DescribeActions(string.Empty));
        Assert.Equal("{broken", RuleExpressionBuilder.DescribeActions("{broken"));
    }

    [Fact]
    public void 動作JSON解回嚴重度標籤通知開關與備註()
    {
        var json = RuleExpressionBuilder.BuildActions("critical", "夜班", notify: false, comment: "請注意");

        var (severity, tag, notify, comment) = RuleExpressionBuilder.TryParseActions(json);

        Assert.Equal("critical", severity);
        Assert.Equal("夜班", tag);
        Assert.False(notify);
        Assert.Equal("請注意", comment);
    }

    [Fact]
    public void 空白備註不會寫進動作JSON()
    {
        Assert.Equal(string.Empty, RuleExpressionBuilder.BuildActions(null, null, notify: true, comment: "   "));
        Assert.DoesNotContain(
            "comment",
            RuleExpressionBuilder.BuildActions("info", null, notify: true, comment: "   "));
    }

    [Fact]
    public void 事件規則會把備註放進通知詳情前綴()
    {
        Assert.Equal(
            "severity=critical;tag=夜班;comment=請注意",
            RuleExpressionBuilder.BuildDetailPrefix(new RuleActions("critical", "夜班", false, "請注意")));
        Assert.Equal(
            "comment=僅備註",
            RuleExpressionBuilder.BuildDetailPrefix(new RuleActions(Comment: " 僅備註 ")));
        Assert.Equal(string.Empty, RuleExpressionBuilder.BuildDetailPrefix(new RuleActions()));
    }

    [Fact]
    public void 空動作與壞動作JSON回預設值不擲例外()
    {
        var (emptySeverity, emptyTag, emptyNotify, emptyComment) = RuleExpressionBuilder.TryParseActions(string.Empty);
        Assert.Null(emptySeverity);
        Assert.Null(emptyTag);
        Assert.True(emptyNotify);
        Assert.Null(emptyComment);

        var (badSeverity, badTag, badNotify, badComment) = RuleExpressionBuilder.TryParseActions("{broken");
        Assert.Null(badSeverity);
        Assert.Null(badTag);
        Assert.True(badNotify);
        Assert.Null(badComment);
    }

    [Fact]
    public void 每週排程與條件能無損解回表單值()
    {
        var week = new[] { 0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0 };

        var json = RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion", 3)],
            RuleMatchMode.All,
            weekHours: week);

        Assert.Equal(
            """{"all":[{"weekSchedule":{"hours":[0,255,255,255,255,255,0]}},{"match":{"eventType":"motion","channelId":3}}]}""",
            json);

        var form = RuleExpressionBuilder.TryParseExpression(json);

        Assert.NotNull(form);
        Assert.True(form!.HasWeekSchedule);
        Assert.Equal(week, form.WeekHours);
        Assert.Equal(RuleMatchMode.All, form.Mode);
        Assert.Single(form.Conditions);
        Assert.Equal("motion", form.Conditions[0].EventType);
        Assert.Equal(3, form.Conditions[0].ChannelId);
        Assert.Null(form.TimeStartHhmm);
    }

    [Fact]
    public void 每週排程與時段並存時正規形狀固定且能往返()
    {
        var week = new[] { 1 << 8, 0, 0, 0, 0, 0, 1 << 8 };

        var anyJson = RuleExpressionBuilder.BuildGroup(
        [
            new RuleConditionForm("motion", 1),
            new RuleConditionForm("tamper", 2),
        ],
            RuleMatchMode.Any,
            timeStartHhmm: 800,
            timeEndHhmm: 1800,
            weekHours: week);

        Assert.Equal(
            """{"all":[{"weekSchedule":{"hours":[256,0,0,0,0,0,256]}},{"timeBetween":{"start":800,"end":1800}},{"any":[{"match":{"eventType":"motion","channelId":1}},{"match":{"eventType":"tamper","channelId":2}}]}]}""",
            anyJson);

        var anyForm = RuleExpressionBuilder.TryParseExpression(anyJson);
        Assert.NotNull(anyForm);
        Assert.Equal(RuleMatchMode.Any, anyForm!.Mode);
        Assert.Equal(2, anyForm.Conditions.Count);
        Assert.Equal(800, anyForm.TimeStartHhmm);
        Assert.Equal(1800, anyForm.TimeEndHhmm);
        Assert.Equal(week, anyForm.WeekHours);

        var leafJson = RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion", 1)],
            RuleMatchMode.All,
            timeStartHhmm: 800,
            timeEndHhmm: 1800,
            weekHours: week);
        Assert.Equal(
            """{"all":[{"weekSchedule":{"hours":[256,0,0,0,0,0,256]}},{"timeBetween":{"start":800,"end":1800}},{"match":{"eventType":"motion","channelId":1}}]}""",
            leafJson);

        var leafForm = RuleExpressionBuilder.TryParseExpression(leafJson);
        Assert.NotNull(leafForm);
        Assert.Equal(RuleMatchMode.All, leafForm!.Mode);
        Assert.Single(leafForm.Conditions);
        Assert.Equal(800, leafForm.TimeStartHhmm);
        Assert.Equal(1800, leafForm.TimeEndHhmm);
        Assert.Equal(week, leafForm.WeekHours);
    }

    [Theory]
    [InlineData("""{"all":[{"timeBetween":{"start":800,"end":1800}},{"weekSchedule":{"hours":[1,0,0,0,0,0,0]}},{"match":{"eventType":"motion"}}]}""")]
    [InlineData("""{"weekSchedule":{"hours":[1,0,0,0,0,0,0]}}""")]
    [InlineData("""{"all":[{"weekSchedule":{"hours":[1,0,0,0,0,0,0]}}]}""")]
    [InlineData("""{"all":[{"weekSchedule":{"hours":[1,0,0,0,0,0,0]}},{"timeBetween":{"start":800,"end":1800}}]}""")]
    [InlineData("""{"match":{"eventType":"motion"},"weekSchedule":{"hours":[1,0,0,0,0,0,0]}}""")]
    public void 非正規順序的週排程形狀拒絕解回表單(string json)
    {
        Assert.Null(RuleExpressionBuilder.TryParseExpression(json));
    }

    [Fact]
    public void 不合法的每週排程會被拒絕()
    {
        Assert.False(RuleExpressionBuilder.IsValidWeekSchedule(null));
        Assert.False(RuleExpressionBuilder.IsValidWeekSchedule(new[] { 1, 0, 0, 0, 0, 0 }));
        Assert.False(RuleExpressionBuilder.IsValidWeekSchedule(new[] { 0, 0, 0, 0, 0, 0, 0 }));
        Assert.False(RuleExpressionBuilder.IsValidWeekSchedule(new[] { 1 << 24, 0, 0, 0, 0, 0, 0 }));
        Assert.False(RuleExpressionBuilder.IsValidWeekSchedule(new[] { -1, 0, 0, 0, 0, 0, 0 }));
        Assert.True(RuleExpressionBuilder.IsValidWeekSchedule(new[] { 0, 0, 0, 0, 0, 0, 1 }));

        Assert.Null(RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion")],
            RuleMatchMode.All,
            weekHours: new[] { 0, 0, 0, 0, 0, 0, 0 }));
        Assert.Null(RuleExpressionBuilder.BuildGroup(
            [new RuleConditionForm("motion")],
            RuleMatchMode.All,
            weekHours: new[] { 1, 0, 0 }));
    }

    [Fact]
    public void 每週排程的摘要會合併連續的星期與小時()
    {
        var full = RuleWeekSchedulePredicate.FullDayMask;

        Assert.Equal(
            "Sun-Sat 08-18",
            RuleExpressionBuilder.DescribeWeekSchedule(Enumerable.Repeat(0x3FF00, 7).ToArray()));
        Assert.Equal(
            "Sun off, Mon-Fri 00-24, Sat off",
            RuleExpressionBuilder.DescribeWeekSchedule(new[] { 0, full, full, full, full, full, 0 }));
        Assert.Equal(
            "Sun 00-02,22-24, Mon-Sat off",
            RuleExpressionBuilder.DescribeWeekSchedule(
                new[] { (1 << 22) | (1 << 23) | 1 | 2, 0, 0, 0, 0, 0, 0 }));
        Assert.Equal(string.Empty, RuleExpressionBuilder.DescribeWeekSchedule(null));

        var week = Enumerable.Repeat(0x3FF00, 7).ToArray();
        Assert.Equal(
            "Sun-Sat 08-18 motion @ch2",
            RuleExpressionBuilder.DescribeExpression(RuleExpressionBuilder.BuildGroup(
                [new RuleConditionForm("motion", 2)],
                RuleMatchMode.All,
                weekHours: week)));
        Assert.Equal(
            "Sun-Sat 08-18 08:00-18:00 (motion @ch1 AND tamper @ch2)",
            RuleExpressionBuilder.DescribeExpression(RuleExpressionBuilder.BuildGroup(
            [
                new RuleConditionForm("motion", 1),
                new RuleConditionForm("tamper", 2),
            ],
                RuleMatchMode.All,
                timeStartHhmm: 800,
                timeEndHhmm: 1800,
                weekHours: week)));
    }

    [Fact]
    public void ResetTime的編碼解碼與QCV8001位元佈局一致()
    {
        Assert.Equal((false, 0, 0), RuleResetTime.Decode(0));
        Assert.Equal((ushort)0x000B, RuleResetTime.Encode(true, 5, RuleResetTime.UnitSeconds));
        Assert.Equal((true, 5, 0), RuleResetTime.Decode(0x000B));
        Assert.Equal((ushort)0xC00B, RuleResetTime.Encode(true, 5, RuleResetTime.UnitDays));
        Assert.Equal((true, 0x1FFF, 3), RuleResetTime.Decode(0xFFFF));
        Assert.Equal((false, 3, 1), RuleResetTime.Decode((ushort)((3 << 1) | (1 << 14))));
    }

    [Fact]
    public void ResetTime的單位換算與GetIntervalSec一致()
    {
        Assert.Equal(5, RuleResetTime.ToSeconds(5, RuleResetTime.UnitSeconds));
        Assert.Equal(180, RuleResetTime.ToSeconds(3, RuleResetTime.UnitMinutes));
        Assert.Equal(7200, RuleResetTime.ToSeconds(2, RuleResetTime.UnitHours));
        Assert.Equal(86400, RuleResetTime.ToSeconds(1, RuleResetTime.UnitDays));
        Assert.Equal("s", RuleResetTime.UnitSuffix(RuleResetTime.UnitSeconds));
        Assert.Equal("m", RuleResetTime.UnitSuffix(RuleResetTime.UnitMinutes));
        Assert.Equal("h", RuleResetTime.UnitSuffix(RuleResetTime.UnitHours));
        Assert.Equal("d", RuleResetTime.UnitSuffix(RuleResetTime.UnitDays));
    }

    [Fact]
    public void 不合法的ResetTime會被拒絕()
    {
        Assert.False(RuleResetTime.IsValid(0, RuleResetTime.UnitSeconds));
        Assert.False(RuleResetTime.IsValid(8192, RuleResetTime.UnitSeconds));
        Assert.False(RuleResetTime.IsValid(1, 4));
        Assert.False(RuleResetTime.IsValid(1, -1));
        Assert.True(RuleResetTime.IsValid(8191, RuleResetTime.UnitDays));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => RuleResetTime.Encode(true, 0, RuleResetTime.UnitSeconds));

        // 不合法的 reset 不寫進動作 JSON（規則照常運作，不會被壞設定鎖死）。
        Assert.Equal(
            string.Empty,
            RuleExpressionBuilder.BuildActions(null, null, notify: true, reset: new RuleResetSetting(0, 0)));
        Assert.Null(RuleExpressionBuilder.TryParseReset(
            RuleExpressionBuilder.BuildActions(null, null, notify: true, reset: new RuleResetSetting(9000, 0))));
        Assert.Null(RuleExpressionBuilder.TryParseReset("{broken"));
    }

    [Fact]
    public void 動作JSON可往返驅動DO埠與秒數()
    {
        var json = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, doPortId: 12, doSeconds: 5);

        Assert.Contains("\"doPortId\":12", json);
        Assert.Contains("\"doSeconds\":5", json);

        var parsed = RuleExpressionBuilder.TryParseDoAction(json);
        Assert.NotNull(parsed);
        Assert.Equal(12, parsed!.Value.PortId);
        Assert.Equal(5, parsed.Value.Seconds);
        Assert.Contains("do=#12/5s", RuleExpressionBuilder.DescribeActions(json));

        Assert.Null(RuleExpressionBuilder.TryParseDoAction(
            RuleExpressionBuilder.BuildActions(null, null, notify: true, doPortId: 0, doSeconds: 5)));
        Assert.Null(RuleExpressionBuilder.TryParseDoAction(
            RuleExpressionBuilder.BuildActions(null, null, notify: true, doPortId: 12, doSeconds: 0)));
        Assert.Null(RuleExpressionBuilder.TryParseDoAction(
            RuleExpressionBuilder.BuildActions(null, null, notify: true, doPortId: 12, doSeconds: 3601)));
        Assert.DoesNotContain(
            "doSeconds",
            RuleExpressionBuilder.BuildActions("info", null, notify: true));
    }

    [Fact]
    public void 動作JSON可往返ResetTime且摘要會列出()
    {
        var json = RuleExpressionBuilder.BuildActions(
            "warning",
            "夜班",
            notify: true,
            reset: new RuleResetSetting(3, RuleResetTime.UnitMinutes));

        Assert.Contains("\"reset\":{\"value\":3,\"unit\":1}", json);

        var reset = RuleExpressionBuilder.TryParseReset(json);
        Assert.NotNull(reset);
        Assert.Equal(3, reset!.Value);
        Assert.Equal(RuleResetTime.UnitMinutes, reset.Unit);
        Assert.Equal("severity=warning tag=夜班 reset=3m", RuleExpressionBuilder.DescribeActions(json));
        Assert.Equal(
            "reset=5s",
            RuleExpressionBuilder.DescribeActions(
                RuleExpressionBuilder.BuildActions(null, null, notify: true, reset: new RuleResetSetting(5, 0))));
    }
}
