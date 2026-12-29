using HeliVMS.Alarms;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// <see cref="RuleExpressionBuilder"/> 的邊界與壞 JSON 退回路徑（§327）：空條件、缺事件類型、
/// 不可滿足的單事件組合、動作 JSON 解析失敗、null JSON 與各 TryParse 的預設值。
/// </summary>
public sealed class RuleExpressionBuilderEdgeTests
{
    [Fact]
    public void BuildGroup空條件或條件缺事件類型回null()
    {
        Assert.Null(RuleExpressionBuilder.BuildGroup(null));
        Assert.Null(RuleExpressionBuilder.BuildGroup([]));
        Assert.Null(RuleExpressionBuilder.BuildGroup([new RuleConditionForm("  ")]));
        Assert.Null(RuleExpressionBuilder.BuildGroup([new RuleConditionForm("motion"), null!]));
    }

    [Fact]
    public void 單一事件可滿足性的邊界()
    {
        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(null, RuleMatchMode.All));
        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent([], RuleMatchMode.All));

        Assert.False(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
            [new RuleConditionForm("  ")], RuleMatchMode.All));

        // 全部都是計數窗條件（CountAtLeast > 0）：可由先前事件滿足，不算衝突。
        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
            [
                new RuleConditionForm("motion", CountAtLeast: 2, CountSeconds: 10),
                new RuleConditionForm("line", CountAtLeast: 3, CountSeconds: 20),
            ],
            RuleMatchMode.All));

        // 任一模式：不同事件類型本來就可能任一成立。
        Assert.True(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
            [
                new RuleConditionForm("motion"),
                new RuleConditionForm("line"),
            ],
            RuleMatchMode.Any));

        // 全部模式、兩個不同事件類型的直接比對：同一筆事件不可能同時成立。
        Assert.False(RuleExpressionBuilder.IsSatisfiableOnSingleEvent(
            [
                new RuleConditionForm("motion"),
                new RuleConditionForm("line"),
            ],
            RuleMatchMode.All));
    }

    [Fact]
    public void 動作JSON壞掉時原樣退回()
    {
        Assert.Equal("{bad", RuleExpressionBuilder.WithSopGroup("{bad", 3));
        Assert.Equal("{bad", RuleExpressionBuilder.WithNotifyTo("{bad", "a@b.c"));
        Assert.Equal("{bad", RuleExpressionBuilder.DescribeActions("{bad"));
    }

    [Fact]
    public void WithNotifyTo會保留既有欄位並支援null與空JSON()
    {
        var existing = RuleExpressionBuilder.BuildActions("warning", "t1", notify: true, comment: "c");

        var updated = RuleExpressionBuilder.WithNotifyTo(existing, "ops@example.com");
        Assert.Equal("ops@example.com", RuleExpressionBuilder.TryParseNotifyTo(updated));
        var parsed = RuleExpressionBuilder.TryParseActions(updated);
        Assert.Equal("warning", parsed.Severity);
        Assert.Equal("t1", parsed.Tag);

        // JSON 字面 null：反序列化得到 null → 重新組一份只有 NotifyTo 的動作。
        var fromNull = RuleExpressionBuilder.WithNotifyTo("null", "ops@example.com");
        Assert.Equal("ops@example.com", RuleExpressionBuilder.TryParseNotifyTo(fromNull));

        // 空白 JSON 也組得出新動作。
        var fromBlank = RuleExpressionBuilder.WithNotifyTo("   ", "ops@example.com");
        Assert.Equal("ops@example.com", RuleExpressionBuilder.TryParseNotifyTo(fromBlank));
    }

    [Fact]
    public void TryParse系列遇到空值回預設()
    {
        Assert.Null(RuleExpressionBuilder.TryParseDoAction(null));
        Assert.Null(RuleExpressionBuilder.TryParseDoAction("   "));
        Assert.False(RuleExpressionBuilder.TryParseSnapshot(null));
        Assert.False(RuleExpressionBuilder.TryParseDoMode(""));
        Assert.Null(RuleExpressionBuilder.TryParseSopGroup(""));
        Assert.Null(RuleExpressionBuilder.TryParseNotifyTo("  "));
        Assert.Equal((null, null, true, null), RuleExpressionBuilder.TryParseActions(" "));
        Assert.Null(RuleExpressionBuilder.TryParseExpression("  "));
    }

    [Fact]
    public void TryParse系列遇到壞JSON回預設()
    {
        Assert.Null(RuleExpressionBuilder.TryParseDoAction("{bad"));
        Assert.False(RuleExpressionBuilder.TryParseSnapshot("{bad"));
        Assert.False(RuleExpressionBuilder.TryParseDoMode("{bad"));
        Assert.Null(RuleExpressionBuilder.TryParseSopGroup("{bad"));
        Assert.Null(RuleExpressionBuilder.TryParseNotifyTo("{bad"));
        Assert.Equal((null, null, true, null), RuleExpressionBuilder.TryParseActions("{bad"));
        Assert.Null(RuleExpressionBuilder.TryParseExpression("{bad"));
    }

    [Fact]
    public void JSONnull與無效週排程會回null或空字串()
    {
        Assert.Null(RuleExpressionBuilder.TryParseExpression("null"));
        Assert.Equal(string.Empty, RuleExpressionBuilder.DescribeActions("null"));

        // 週排程全 0（不合法）：TryParseExpression 要退回 null，不能把壞遮罩帶進表單。
        const string invalidWeek =
            """{"all":[{"weekSchedule":{"hours":[0,0,0,0,0,0,0]}},{"match":{"eventType":"motion"}}]}""";
        Assert.Null(RuleExpressionBuilder.TryParseExpression(invalidWeek));
    }
}
