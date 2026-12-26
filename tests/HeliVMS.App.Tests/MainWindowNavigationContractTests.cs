using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §127 主視窗的入口：頂欄七顆按鈕各自真的有做事、離開選單的全螢幕項目與授權橫幅的動作鈕有接線、
/// 這幾顆用到的字串鍵三語齊備。缺一節的症狀都是「按鈕在、按了沒反應」。
/// </summary>
public sealed class MainWindowNavigationContractTests
{
    private const string MainXaml = "src/HeliVMS.App/MainWindow.xaml";
    private const string MainCode = "src/HeliVMS.App/MainWindow.xaml.cs";

    private static readonly (string Control, string Handler, string Token)[] HeaderEntries =
    [
        ("HeaderImmersiveButton", "OnImmersiveClicked", "SetMonitorImmersive(!_monitorImmersive)"),
        ("HeaderPlaybackButton", "OnPlaybackClicked", "new PlaybackWindow("),
        ("WallSequenceToggle", "OnWallSequenceToggled", "WallSequenceEnabledKey"),
        ("HeaderEventButton", "OnEventClicked", "OpenEventCenter()"),
        ("MapButton", "OnMapClicked", "OpenMapWindow()"),
        ("HeaderSettingsButton", "OnSettingsClicked", "OpenSettingsWindow()"),
        ("HeaderExitButton", "OnExitClicked", "ExitChoiceWindow.Ask("),
    ];

    [Fact]
    public void 主視窗頂欄七顆入口的處理常式各自都有動作()
    {
        var xaml = SourceContract.Read(MainXaml);
        var code = SourceContract.Read(MainCode);

        foreach (var (control, handler, token) in HeaderEntries)
        {
            Assert.Contains($"x:Name=\"{control}\"", xaml);
            Assert.Contains($"Click=\"{handler}\"", xaml);
            var body = SourceContract.BodyOf(code, handler);
            Assert.False(string.IsNullOrEmpty(body), handler);
            Assert.Contains(token, body);
        }
    }

    [Fact]
    public void 離開選單的全螢幕項目與授權橫幅動作鈕都有接線()
    {
        var xaml = SourceContract.Read(MainXaml);
        var code = SourceContract.Read(MainCode);

        Assert.Contains("x:Name=\"ExitButtonContextMenu\"", xaml);
        Assert.Contains("x:Name=\"ExitFullScreenMenuItem\"", xaml);
        Assert.Contains("Click=\"OnToggleFullScreenClicked\"", xaml);
        Assert.Contains("x:Name=\"LicenseBanner\"", xaml);
        Assert.Contains("x:Name=\"LicenseBannerAction\"", xaml);
        Assert.Contains("Click=\"OnLicenseBannerActionClicked\"", xaml);

        var fullScreen = SourceContract.BodyOf(code, "OnToggleFullScreenClicked");
        Assert.Contains("SetWindowFullScreen(!_isWindowFullScreen)", fullScreen);

        var bannerAction = SourceContract.BodyOf(code, "OnLicenseBannerActionClicked");
        Assert.Contains("OpenSettingsWindow()", bannerAction);

        // 離開選單的項目文字會跟著全螢幕狀態換，橫幅的按鈕文字與提示在本地化流程裡指派。
        Assert.Contains("ExitFullScreenMenuItem.Header = ", code);
        Assert.Contains("LicenseBannerAction.Content = Localizer.T(\"Main.GoSettings\")", code);
        Assert.Contains("LicenseBannerAction.ToolTip = Localizer.T(\"Main.LicenseBannerTip\")", code);
        Assert.Contains("LicenseBannerText.Text = Localizer.T(\"Main.LicenseExpiring\")", code);
    }

    [Fact]
    public void 主視窗橫幅與授權提示用到的字串鍵三語齊備()
    {
        foreach (var key in new[]
                 {
                     "Main.LicenseExpiring",
                     "Main.GoSettings",
                     "Main.LicenseBannerTip",
                     "Main.FeatureNotLicensed",
                     "Main.RecordingNotLicensed",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
