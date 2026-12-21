using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §28 牆上事件面板浮動化：標題列可拖曳、位置夾在監看區內、放開存 <c>wall.event_panel.pos</c>、
/// 開機還原；沉浸模式收起面板不影響位置。
/// </summary>
public sealed class WallEventPanelFloatContractTests
{
    private const string Xaml = "src/HeliVMS.App/MainWindow.xaml";
    private const string Code = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 事件面板標題列可拖曳成浮動面板()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"EventPanelHeader\"", xaml);
        Assert.Contains("MouseLeftButtonDown=\"OnEventPanelHeaderMouseDown\"", xaml);
        Assert.Contains("MouseMove=\"OnEventPanelHeaderMouseMove\"", xaml);
        Assert.Contains("MouseLeftButtonUp=\"OnEventPanelHeaderMouseUp\"", xaml);

        var code = SourceContract.Read(Code);
        Assert.Contains("\"wall.event_panel.pos\"", code);

        var down = SourceContract.BodyOf(code, "OnEventPanelHeaderMouseDown");
        Assert.Contains("EventPanel.VerticalAlignment = VerticalAlignment.Top;", down);
        Assert.Contains("EventPanelHeader.CaptureMouse();", down);

        var move = SourceContract.BodyOf(code, "OnEventPanelHeaderMouseMove");
        Assert.Contains("WallOverlayPlacement.Clamp(", move);
        Assert.Contains("EventPanel.Margin = new Thickness(x, y, 0, 0);", move);

        var up = SourceContract.BodyOf(code, "OnEventPanelHeaderMouseUp");
        Assert.Contains("EventPanelHeader.ReleaseMouseCapture();", up);
        Assert.Contains("WallOverlayPlacement.Format(EventPanel.Margin.Left, EventPanel.Margin.Top)", up);
        Assert.Contains("EventPanelPosKey", up);

        var restore = SourceContract.BodyOf(code, "RestoreEventPanelPosition");
        Assert.Contains("WallOverlayPlacement.Parse(", restore);
        Assert.Contains("EventPanelPosKey", restore);
        Assert.Contains("EventPanel.Margin = new Thickness(position.Value.X, position.Value.Y, 0, 0);", restore);

        Assert.Contains("RestoreEventPanelPosition();", code);
        Assert.Contains("Main.EventPanelDragTip", SourceContract.BodyOf(code, "ApplyI18n"));

        // 監看區變小時浮動面板要夾回區內（貼左側整條的 Stretch 模式不用夾）。
        var clamp = SourceContract.BodyOf(code, "ClampEventPanelToArea");
        Assert.Contains("WallOverlayPlacement.Clamp(", clamp);
        Assert.Contains("if (EventPanel.VerticalAlignment != VerticalAlignment.Top)", clamp);
        Assert.Contains("ClampEventPanelToArea();", SourceContract.BodyOf(code, "OnMonitorAreaSizeChanged"));
    }

    [Fact]
    public void 事件面板浮動提示三語齊備()
    {
        foreach (var lang in I18n.Languages)
        {
            Assert.NotEqual("Main.EventPanelDragTip", I18n.Get(lang, "Main.EventPanelDragTip"));
        }
    }
}
