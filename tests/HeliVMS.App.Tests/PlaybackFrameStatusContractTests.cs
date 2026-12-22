namespace HeliVMS.App.Tests;

/// <summary>
/// §35 主畫面每張影格只做必要的事：狀態列文字（「播放中（N×）」）在播放期間不變，
/// 不可以每張影格都 string.Format＋重寫 TextBlock（每秒 25 次白工）。
/// </summary>
public sealed class PlaybackFrameStatusContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 播放中狀態列文字沒變就不重寫()
    {
        var frame = SourceContract.BodyOf(SourceContract.Read(Code), "RenderMainFrame");

        Assert.Contains("var playingText = string.Format(Localizer.T(\"Playback.Playing\")", frame);
        Assert.Contains("if (!string.Equals(playingText, StatusText.Text, StringComparison.Ordinal))", frame);
        Assert.Contains("StatusText.Text = playingText;", frame);

        // 舊寫法：每張影格直接指派 StatusText.Text。
        Assert.DoesNotContain("StatusText.Text = string.Format(Localizer.T(\"Playback.Playing\")", frame);
    }
}
