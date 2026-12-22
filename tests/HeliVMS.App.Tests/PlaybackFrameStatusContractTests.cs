namespace HeliVMS.App.Tests;

/// <summary>
/// §35 主畫面每張影格只做必要的事：狀態列文字（「播放中（N×）」）在播放期間不變，
/// 不可以每張影格都 string.Format＋重寫 TextBlock（每秒 25 次白工）。
/// </summary>
public sealed class PlaybackFrameStatusContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 高倍速播放時狀態列標示只顯示最新畫面()
    {
        var frame = SourceContract.BodyOf(SourceContract.Read(Code), "RenderMainFrame");

        Assert.Contains("var speed = GetSpeed();", frame);
        Assert.Contains("speed >= 4", frame);
        Assert.Contains("string.Format(Localizer.T(\"Playback.PlayingFast\"), speed.ToString(\"0.##\"))", frame);

        foreach (var lang in HeliVMS.Storage.I18n.Languages)
        {
            Assert.NotEqual("Playback.PlayingFast", HeliVMS.Storage.I18n.Get(lang, "Playback.PlayingFast"));
        }
    }

    [Fact]
    public void 播放中狀態列文字沒變就不重寫()
    {
        var frame = SourceContract.BodyOf(SourceContract.Read(Code), "RenderMainFrame");

        Assert.Contains("var playingText = speed >= 4", frame);
        Assert.Contains("if (!string.Equals(playingText, StatusText.Text, StringComparison.Ordinal))", frame);
        Assert.Contains("StatusText.Text = playingText;", frame);

        // 舊寫法：每張影格直接指派 StatusText.Text。
        Assert.DoesNotContain("StatusText.Text = string.Format(Localizer.T(\"Playback.Playing\")", frame);
    }
}
