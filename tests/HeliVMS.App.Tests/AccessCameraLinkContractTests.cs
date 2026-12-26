namespace HeliVMS.App.Tests;

/// <summary>
/// 刷卡事件→攝影機連動的桌面接線契約（§157）：門綁定攝影機頻道時，刷卡事件要真的
/// 觸發事件錄影、截圖與回放書籤。三段接線漏任何一段，症狀都是「設定綁了、事件來了、
/// 但沒有錄影也沒有圖」而日誌乾淨，所以以原始碼契約釘住。
/// </summary>
public sealed class AccessCameraLinkContractTests
{
    [Fact]
    public void 主視窗把刷卡事件接到攝影機連動()
    {
        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");

        Assert.Contains("_accessHost.DoorEventInserted += (_, doorEvent) => OnAccessDoorEvent(doorEvent)", main);

        var body = SourceContract.BodyOf(main, "OnAccessDoorEvent");
        Assert.False(string.IsNullOrEmpty(body));
        Assert.Contains("CameraChannelId", body);
        Assert.Contains("AccessDoorEventLinker", body);
        Assert.Contains("RegisterEvent(", body);
        Assert.Contains("AccessEventSnapshotWriter.TrySave(", body);
        Assert.Contains("BookmarkRepository", body);
    }
}
