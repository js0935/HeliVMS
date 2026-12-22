using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §43 事件規則覆寫通知收件者：動作 JSON 的 notifyTo 往返、正規化（去重／去空白／逗號分號）、
/// 摘要顯示，以及 SMTP 收件者解析（有覆寫只寄那些、沒有就沿用全域）。
/// </summary>
public class EventRuleNotifyToTests
{
    private static NotificationSettings Settings(params string[] to) => new(
        Enabled: true,
        WebhookUrl: null,
        SmtpEnabled: true,
        SmtpHost: "smtp.local",
        SmtpPort: 25,
        SmtpFrom: "from@example.com",
        SmtpTo: to,
        SmtpUser: null,
        SmtpPassword: null,
        QuietStart: null,
        QuietEnd: null);

    [Fact]
    public void 通知收件者覆寫可寫入動作JSON並讀回()
    {
        var json = RuleExpressionBuilder.WithNotifyTo(null, " a@x.com ; B@x.com, a@x.com ,, ");

        Assert.Contains("\"notifyTo\":\"a@x.com,B@x.com\"", json);
        Assert.Equal("a@x.com,B@x.com", RuleExpressionBuilder.TryParseNotifyTo(json));
        Assert.Contains("notifyTo=a@x.com,B@x.com", RuleExpressionBuilder.DescribeActions(json));

        // 空白＝不覆寫：原樣回傳、解析回 null。
        Assert.Equal(string.Empty, RuleExpressionBuilder.WithNotifyTo(null, "  "));
        Assert.Null(RuleExpressionBuilder.TryParseNotifyTo("{\"notifyTo\":\"  \"}"));
        Assert.Null(RuleExpressionBuilder.TryParseNotifyTo("not json"));
        Assert.Null(RuleExpressionBuilder.NormalizeNotifyTo(null));
    }

    [Fact]
    public void 沒有覆寫時收件者沿用全域()
    {
        var cfg = Settings("global@example.com");
        var records = new[] { new AlarmEventRecord { ChannelId = 1, EventType = "motion", StartUtc = DateTime.UtcNow } };

        Assert.Equal(["global@example.com"], SmtpNotifier.ResolveRecipients(cfg, records));
    }

    [Fact]
    public void 有覆寫時只寄覆寫的收件者且跨事件合併去重()
    {
        var cfg = Settings("global@example.com");
        var records = new[]
        {
            new AlarmEventRecord { ChannelId = 1, EventType = "motion", StartUtc = DateTime.UtcNow, NotifyTo = "a@x.com" },
            new AlarmEventRecord { ChannelId = 2, EventType = "line_cross", StartUtc = DateTime.UtcNow, NotifyTo = "B@x.com; a@x.com" },
            new AlarmEventRecord { ChannelId = 3, EventType = "tamper", StartUtc = DateTime.UtcNow },
        };

        var recipients = SmtpNotifier.ResolveRecipients(cfg, records);

        Assert.Equal(["a@x.com", "B@x.com"], recipients);
        Assert.DoesNotContain("global@example.com", recipients);
    }
}
