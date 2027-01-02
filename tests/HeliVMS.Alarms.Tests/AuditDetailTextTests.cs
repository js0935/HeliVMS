using HeliVMS.Alarms;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §469 稽核列（事件中心的系統／操作事件）詳情的在地化：錄影開始／停止、卡片到期檢查、
/// 設定鍵（<c>settings.set</c>）與一般 <c>key=value</c> 摘要；認不得的仍原樣顯示。
/// </summary>
public sealed class AuditDetailTextTests
{
    [Fact]
    public void 錄影開始與停止的稽核詳情會在地化()
    {
        Assert.Equal(
            "來源 全時；模式 全時錄影；串流 主碼流；網址 rtsp://cam/stream",
            EventDetailText.Format("zh-Hant", "source=always mode=Always stream=main url=rtsp://cam/stream"));
        Assert.Equal(
            "來源 排程；模式 排程錄影",
            EventDetailText.Format("zh-Hant", "source=schedule mode=Scheduled"));
        Assert.Equal("來源 未知", EventDetailText.Format("zh-Hant", "source=unknown"));
        Assert.Equal(
            "Source Always; mode Always record; stream Main stream; url rtsp://cam/stream",
            EventDetailText.Format("en", "source=always mode=Always stream=main url=rtsp://cam/stream"));
    }

    [Fact]
    public void 卡片到期檢查與設定鍵詳情會在地化()
    {
        Assert.Equal(
            "提醒天數 7 天；即將到期 0 張；已過期 2 張",
            EventDetailText.Format("zh-Hant", "warnDays=7 expiring=0 expired=2"));
        Assert.Equal(
            "設定鍵：NTP請求UTC（ntp.request_utc）",
            EventDetailText.Format("zh-Hant", "ntp.request_utc"));
        Assert.Equal(
            "動作：刪除",
            EventDetailText.Format("zh-Hant", "action=delete"));
    }

    [Fact]
    public void 認不得的稽核詳情原樣顯示()
    {
        Assert.Equal("something=weird", EventDetailText.Format("zh-Hant", "something=weird"));
        Assert.Equal("custom.key", EventDetailText.Format("zh-Hant", "custom.key"));
    }

    [Fact]
    public void 設定鍵與其餘稽核詳情與多行錯誤訊息會在地化()
    {
        Assert.Equal(
            "設定鍵：地圖關聯顯示（map.links.visible）",
            EventDetailText.Format("zh-Hant", "map.links.visible"));
        Assert.Equal(
            "設定鍵：地圖區域顯示（map.zones.visible）",
            EventDetailText.Format("zh-Hant", "map.zones.visible"));
        Assert.Equal(
            "頻道：118；判定：損壞；路徑：D:\\rec\\ch118\\seg-1.mp4",
            EventDetailText.Format("zh-Hant", "channel=118 verdict=Corrupt path=D:\\rec\\ch118\\seg-1.mp4"));
        Assert.Equal(
            "失敗次數：3；網址：rtsp://220.130.2.10/live",
            EventDetailText.Format("zh-Hant", "failures=3 url=rtsp://220.130.2.10/live"));
        Assert.Equal(
            "檔案 backup.db；版本 v12；345 筆",
            EventDetailText.Format("zh-Hant", "backup.db; v12; 345 rows"));
        Assert.Equal(
            "角色：管理員",
            EventDetailText.Format("zh-Hant", "role=admin"));

        // 多行（recording.stalled）：只翻第一行，ffmpeg 錯誤原文保留。
        var multiline = EventDetailText.Format(
            "zh-Hant",
            "failures=3 url=rtsp://220.130.2.10/live\n[in#0 @ 0000027c] Error opening input file");
        Assert.StartsWith("失敗次數：3；網址：rtsp://220.130.2.10/live\n", multiline, StringComparison.Ordinal);
        Assert.Contains("[in#0 @ 0000027c] Error opening input file", multiline, StringComparison.Ordinal);
    }
}
