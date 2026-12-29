namespace HeliVMS.App.Tests;

/// <summary>
/// §337 門禁重設計總收尾：規劃稿 P1–P6 總表、剩餘缺口（pending-hardware）與 Web 分頁對照的守門測試。
/// </summary>
public sealed class AccessRedesignSummaryContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 規劃稿含P1到P6總表且每階段都標已完成()
    {
        var doc = Read("docs", "ACCESS-REDESIGN.md");
        Assert.Contains("## 10. 門禁重設計 P1–P6 總表", doc);
        foreach (var phase in new[] { "P1", "P2", "P3", "P4", "P5", "P6" })
        {
            var row = doc.Split('\n').FirstOrDefault(l => l.StartsWith($"| {phase} |", StringComparison.Ordinal));
            Assert.NotNull(row);
            Assert.Contains("已完成", row);
        }

        Assert.Contains("schema", doc);
        Assert.Contains("v92", doc);
    }

    [Fact]
    public void 規劃稿含剩餘缺口清單並標出待硬體佔位項目()
    {
        var doc = Read("docs", "ACCESS-REDESIGN.md");
        Assert.Contains("## 11. 剩餘缺口", doc);
        Assert.Contains("pending-hardware", doc);
        foreach (var needle in new[]
                 {
                     "命令下發引擎 20 種命令",
                     "時間區上傳、假日上傳、控制器模式上傳",
                     "權限群組上傳",
                     "參數查詢",
                     "自動接續接收排程",
                     "fetch_records",
                     "Win32SerialPort",
                 })
        {
            Assert.Contains(needle, doc);
        }
    }

    [Fact]
    public void 規劃稿分頁對照與Web導覽目標一致()
    {
        var doc = Read("docs", "ACCESS-REDESIGN.md");
        var index = Read("src", "HeliVMS.Web", "index.html");
        foreach (var target in new[]
                 {
                     "monitor", "records-query", "cards-permissions", "permission-groups",
                     "time-calendar", "access-modes", "attendance-records",
                 })
        {
            Assert.Contains(target, doc);
            Assert.Contains($"data-access-target=\"{target}\"", index);
            Assert.Contains($"data-access-page=\"{target}\"", index);
        }
    }
}
