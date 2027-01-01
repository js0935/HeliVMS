namespace HeliVMS.App.Tests;

/// <summary>
/// §438 門禁×IO×地圖整合設計定稿：`docs/ACCESS-IO-MAP.md` 要涵蓋四張新表、連動規則、
/// 防迴圈、地圖 UI、API、§438–§452 施工表，且 `docs/ACCESS-REDESIGN.md` §12.39 摘要指向它。
/// </summary>
public sealed class AccessIoMapDesignContractTests
{
    [Fact]
    public void 門禁IO地圖整合設計文件涵蓋資料模型連動規則施工表()
    {
        var ioMap = SourceContract.Read("docs/ACCESS-IO-MAP.md");
        foreach (var needle in new[]
                 {
                     "# 門禁 × IO × 地圖整合設計（§438 定稿）",
                     "access_door_io_links",
                     "map_links",
                     "map_zones",
                     "access_io_triggers",
                     "door_sensor",
                     "exit_button",
                     "lock_relay",
                     "alarm_relay",
                     "reader_beep",
                     "pulse_seconds",
                     "delay_ms",
                     "cooldown_sec",
                     "防迴圈",
                     "| §452 |",
                     "/api/maps/{mapId}/zones",
                     "FakeIoMonitorHost",
                     "pending-hardware",
                 })
        {
            Assert.Contains(needle, ioMap);
        }

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,824", doc);
            Assert.Contains("App 1,415", doc);
            Assert.Contains("§438", doc);
            Assert.Contains("ACCESS-IO-MAP.md", doc);
        }
        Assert.Contains("### 12.39 門禁×IO×地圖整合設計（§438）", redesign);
        Assert.Contains("| 測試 | .NET **7,888**（App 1,417）＋ vitest **114 檔 779** | §444 |", redesign);
        Assert.Contains("§438 門禁×IO×地圖整合設計定稿", architecture);
        Assert.Contains("## 438. 門禁×IO×地圖整合設計定稿（schema 草案 v93，2027-01-02）", qcv);
        Assert.Contains("門禁×IO×地圖整合設計定稿（§438）", readme);
        Assert.Contains("門禁×IO×地圖整合設計定稿（§438）", changelog);
        Assert.Contains("門禁×IO×地圖整合設計定稿（§438）", remaining);
    }
}
