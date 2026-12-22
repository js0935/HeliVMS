namespace HeliVMS.App.Tests;

/// <summary>
/// §34 回放對時只在「真的需要等待」時才設等待：hold＝0 時呼叫 <c>HoldUntil(now)</c> 會讓
/// 解碼迴圈每一輪都走「解凍 → 重設節奏錨點」，同步計時器 150ms 一次等於每 150ms 把節奏歸零。
/// </summary>
public sealed class PlaybackHoldContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 對時只在真的要等待時才設等待()
    {
        var source = SourceContract.Read(Code);

        var sync = SourceContract.BodyOf(source, "SyncPanes");
        Assert.Contains("if (hold > TimeSpan.Zero)", sync);
        Assert.Contains("session.HoldUntil(now + hold);", sync);
        Assert.Contains("session.ReleaseHold();", sync);

        var mainHold = SourceContract.BodyOf(source, "ApplyMainHold");
        Assert.Contains("if (hold > TimeSpan.Zero)", mainHold);
        Assert.Contains("session.HoldUntil(now + hold);", mainHold);
        Assert.Contains("session.ReleaseHold();", mainHold);

        // 舊寫法：不管 hold 是不是 0 都直接 HoldUntil(now + ...)。
        Assert.DoesNotContain("session.HoldUntil(now + PlaybackSyncPlanner.AlignmentHold(", mainHold);
        Assert.DoesNotContain("session.HoldUntil(now + hold.TotalSeconds", sync);
    }
}
