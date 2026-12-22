using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §41 移動偵測區域遮罩的接線契約：靈敏度與遮罩從頻道設定帶進桌面與 Agent 的偵測引擎；
/// 頻道編輯有「偵測區域…」按鈕開 16×16 網格視窗，儲存寫 <c>channels.motion_mask</c>。
/// </summary>
public sealed class MotionMaskContractTests
{
    private const string Session = "src/HeliVMS.App/Services/ChannelSession.cs";
    private const string Manager = "src/HeliVMS.App/Services/ChannelManager.cs";
    private const string Agent = "src/HeliVMS.Agent/DetectionWorker.cs";
    private const string Window = "src/HeliVMS.App/MotionMaskWindow.xaml.cs";
    private const string WindowXaml = "src/HeliVMS.App/MotionMaskWindow.xaml";
    private const string EditXaml = "src/HeliVMS.App/ChannelManagerWindow.xaml";
    private const string EditCode = "src/HeliVMS.App/ChannelManagerWindow.xaml.cs";

    [Fact]
    public void 桌面與服務的偵測引擎都套用靈敏度與遮罩()
    {
        var session = SourceContract.Read(Session);
        Assert.Contains("double motionSensitivity = 0.5, string? motionMask = null", session);
        Assert.Contains("motionMask: HeliVMS.Shared.MotionMask.Parse(motionMask)", session);

        var manager = SourceContract.Read(Manager);
        Assert.Contains("motionSensitivity: ch.MotionSensitivity", manager);
        Assert.Contains("motionMask: ch.MotionMask", manager);

        var agent = SourceContract.Read(Agent);
        Assert.Contains("channel.MotionSensitivity", agent);
        Assert.Contains("motionMask: HeliVMS.Shared.MotionMask.Parse(channel.MotionMask)", agent);
    }

    [Fact]
    public void 頻道編輯可開遮罩視窗且儲存會寫回頻道()
    {
        var editXaml = SourceContract.Read(EditXaml);
        Assert.Contains("x:Name=\"ChannelEditMaskButton\"", editXaml);
        Assert.Contains("Click=\"OnEditMotionMaskClicked\"", editXaml);

        var editCode = SourceContract.Read(EditCode);
        var handler = SourceContract.BodyOf(editCode, "OnEditMotionMaskClicked");
        Assert.Contains("new MotionMaskWindow(_store, id)", handler);
        // 套用整列更新時要原值帶回遮罩（否則編輯其他欄位會把遮罩清掉）。
        Assert.Contains("MotionMask = current.MotionMask,", editCode);

        var xaml = SourceContract.Read(WindowXaml);
        Assert.Contains("x:Name=\"MaskGrid\"", xaml);
        Assert.Contains("Rows=\"16\" Columns=\"16\"", xaml);

        var code = SourceContract.Read(Window);
        Assert.Contains("MotionMask.Parse(", code);
        Assert.Contains("MotionMask.Format(flags)", code);
        Assert.Contains("_channels.SetMotionMask(_channelId, MotionMask.IsAllOn(flags) ? null : MotionMask.Format(flags));", code);
    }

    [Fact]
    public void 移動偵測遮罩三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Channels.MotionMask", "Channels.MotionMaskTip",
                     "MotionMask.Title", "MotionMask.Hint",
                     "MotionMask.AllOn", "MotionMask.AllOff", "MotionMask.Save", "MotionMask.Cancel",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
