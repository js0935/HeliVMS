using HeliVMS.Shared.Models;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 事件規則層級截圖（QCV8001 Action 索引 10）：動作 JSON 往返、摘要、以及規則截圖寫檔。
/// </summary>
public sealed class RuleSnapshotTests
{
    [Fact]
    public void 動作JSON可往返截圖旗標()
    {
        var json = RuleExpressionBuilder.BuildActions(
            "warning", null, notify: true, snapshot: true);

        Assert.Contains("\"snapshot\":true", json);
        Assert.True(RuleExpressionBuilder.TryParseSnapshot(json));
        Assert.False(RuleExpressionBuilder.TryParseSnapshot(null));
        Assert.False(RuleExpressionBuilder.TryParseSnapshot("not json"));
    }

    [Fact]
    public void 未勾選截圖不寫進動作JSON()
    {
        Assert.Equal(string.Empty, RuleExpressionBuilder.BuildActions(null, null, notify: true));
        Assert.DoesNotContain(
            "snapshot",
            RuleExpressionBuilder.BuildActions("warning", null, notify: true));
        Assert.False(RuleExpressionBuilder.TryParseSnapshot(
            RuleExpressionBuilder.BuildActions("warning", null, notify: true)));
    }

    [Fact]
    public void 動作摘要會標示截圖動作()
    {
        var json = RuleExpressionBuilder.BuildActions("info", null, notify: true, snapshot: true);

        Assert.Contains("snapshot", RuleExpressionBuilder.DescribeActions(json));
        Assert.DoesNotContain(
            "snapshot",
            RuleExpressionBuilder.DescribeActions(
                RuleExpressionBuilder.BuildActions("info", null, notify: true)));
    }

    [Fact]
    public void 規則截圖會以規則與頻道命名並寫出檔案()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-rulesnap-{Guid.NewGuid():N}");
        try
        {
            var frame = new VideoFrame
            {
                Width = 2,
                Height = 2,
                Pixels = new byte[2 * 2 * 3],
                TimestampUtc = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc),
            };

            var path = RuleSnapshotWriter.TrySave(
                frame, dir, ruleId: 7, channelId: 3, new DateTime(2026, 12, 19, 18, 5, 9));

            Assert.NotNull(path);
            Assert.Equal("rule-7-ch003-20261219-180509.bmp", Path.GetFileName(path));
            Assert.True(File.Exists(path));
            Assert.True(new FileInfo(path!).Length > 54);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void 規則截圖沒有影格時不產生檔案()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-rulesnap-{Guid.NewGuid():N}");
        try
        {
            var path = RuleSnapshotWriter.TrySave(
                null, dir, ruleId: 7, channelId: 3, new DateTime(2026, 12, 19, 18, 5, 9));

            Assert.Null(path);
            Assert.False(Directory.Exists(dir));

            // 像素不足的壞影格也不能寫出半張圖。
            var broken = new VideoFrame
            {
                Width = 4,
                Height = 4,
                Pixels = new byte[3],
                TimestampUtc = DateTime.UtcNow,
            };
            Assert.Null(RuleSnapshotWriter.TrySave(broken, dir, 7, 3, DateTime.Now));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
