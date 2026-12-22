namespace HeliVMS.App.Tests;

/// <summary>
/// §36 高倍速只畫最新影格：主畫面與次畫面的 FrameDecoded 都先進 <c>LatestFrameMailbox</c>，
/// 由 Drain 迴圈一次取最新一張畫，畫完期間又來新影格才再排一次——不再每一張都排進 Dispatcher。
/// </summary>
public sealed class PlaybackFrameCoalescingContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 主畫面與次畫面都只畫最新一張影格()
    {
        var source = SourceContract.Read(Code);

        var onFrame = SourceContract.BodyOf(source, "OnFrame");
        Assert.Contains("_mainFrameMailbox.Post(new PendingMainFrame(version, seg, frame))", onFrame);
        Assert.DoesNotContain("Dispatcher.BeginInvoke(() =>", onFrame);

        var drainMain = SourceContract.BodyOf(source, "DrainMainFrames");
        Assert.Contains("_mainFrameMailbox.Take()", drainMain);
        Assert.Contains("RenderMainFrame(pending)", drainMain);
        Assert.Contains("_mainFrameMailbox.Complete()", drainMain);

        var playPane = SourceContract.BodyOf(source, "PlayPane");
        Assert.Contains("pane.Frames.Post(new PaneFrame(version, frame))", playPane);
        Assert.DoesNotContain("Dispatcher.BeginInvoke(() => OnPaneFrame(pane, version, frame))", playPane);

        var drainPane = SourceContract.BodyOf(source, "DrainPaneFrames");
        Assert.Contains("pane.Frames.Take()", drainPane);
        Assert.Contains("OnPaneFrame(pane, pending.Version, pending.Frame)", drainPane);
        Assert.Contains("pane.Frames.Complete()", drainPane);
    }
}
