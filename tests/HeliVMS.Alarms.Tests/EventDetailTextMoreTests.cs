using HeliVMS.Alarms;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// <see cref="EventDetailText"/> 其餘事件格式的在地化（§326）：門禁心跳以外的新事件
/// （設定備份失敗、訪客預約／訪客卡、反脅迫、異常偵測、樓層權限、離線時長）與
/// 類別／音訊／鏡頭異常的其餘代碼。認不出的一律原樣顯示，不能變成空白。
/// </summary>
public sealed class EventDetailTextMoreTests
{
    [Fact]
    public void 離線事件與離線時長會在地化()
    {
        Assert.Equal("連線中斷", EventDetailText.Format("zh-Hant", "connection lost"));
        Assert.Equal("離線持續時間 01:02:03", EventDetailText.Format("zh-Hant", "offline_duration=01:02:03"));
    }

    [Fact]
    public void 設定備份失敗與訪客預約逾時會在地化()
    {
        Assert.Equal(
            "門禁設定自動備份連續失敗 3 次（門檻 5 次）：disk full",
            EventDetailText.Format("zh-Hant", "kind=config_backup;consecutive=3;threshold=5;error=disk full"));

        Assert.Equal(
            "訪客預約 王小明 已逾時未到（預定迄 2026-12-31T10:00:00Z），已自動取消",
            EventDetailText.Format("zh-Hant", "kind=reservation;id=1;name=王小明;scheduledTo=2026-12-31T10:00:00Z"));
    }

    [Theory]
    [InlineData("expiring", "訪客 王小明（卡 00012345）臨時卡即將到期")]
    [InlineData("expired", "訪客 王小明（卡 00012345）臨時卡已到期失效")]
    [InlineData("checkin", "訪客 王小明（卡 00012345）已簽到")]
    [InlineData("checkout", "訪客 王小明（卡 00012345）已簽離")]
    public void 訪客卡四種狀態都會在地化(string state, string expected)
    {
        Assert.Equal(
            expected,
            EventDetailText.Format("zh-Hant", $"kind=visitor;id=1;name=王小明;cardNo=00012345;state={state}"));
    }

    [Fact]
    public void 反脅迫異常偵測與樓層權限不足會在地化()
    {
        Assert.Equal(
            "門 5（後門）刷卡 00012345 帶入脅迫碼（照常放行，靜默警報）",
            EventDetailText.Format("zh-Hant", "kind=coercion;doorId=5;name=後門;cardNo=00012345"));

        Assert.Equal(
            "門禁異常偵測（late-entry）：4 筆（門檻 3，最近 7 天）",
            EventDetailText.Format("zh-Hant", "kind=anomaly;type=late-entry;count=4;threshold=3;days=7"));

        Assert.Equal(
            "門 5（後門）刷卡 00012345 沒有樓層群組 G1 的通行權限",
            EventDetailText.Format("zh-Hant", "kind=floor;doorId=5;name=後門;cardNo=00012345;group=G1"));
    }

    [Fact]
    public void 動物類別音訊與鏡頭異常的其餘代碼會在地化()
    {
        Assert.Equal("狗", EventDetailText.ClassLabel("zh-Hant", "dog"));
        Assert.Equal("貓", EventDetailText.ClassLabel("zh-Hant", "cat"));

        Assert.Contains(
            "持續",
            EventDetailText.Format("zh-Hant", "kind=sustained;peak_db=-10.0;mean_db=-20.0;duration=500ms"),
            StringComparison.Ordinal);
        Assert.Contains(
            "靜音",
            EventDetailText.Format("zh-Hant", "kind=silence;peak_db=-60.0;mean_db=-70.0;duration=500ms"),
            StringComparison.Ordinal);

        Assert.Contains(
            "全白",
            EventDetailText.Format("zh-Hant", "kind=whiteout;brightness=250;edge=2;duration=800ms"),
            StringComparison.Ordinal);
        Assert.Contains(
            "遮蔽",
            EventDetailText.Format("zh-Hant", "kind=covered;brightness=3;edge=1;duration=900ms"),
            StringComparison.Ordinal);
    }
}
