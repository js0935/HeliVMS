using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 選項 1：即時監控／電子地圖／錄影回放的螢幕指派。
/// </summary>
/// <remarks>
/// <para>
/// 這是 QC8001 <c>QC_UsageHabit</c> Center/Playback/EMap monitor index 的對齊（REA 證據
/// 已記錄在任務 context）；找不到目標螢幕時必須退回主螢幕，否則視窗會開在看不到的地方，
/// 現場症狀是「按了沒反應」。
/// </para>
/// <para>
/// App.Tests 不參照 HeliVMS.App，故以原始碼契約釘接線；i18n 鍵由
/// <see cref="WpfI18nContractTests"/> 透過 Settings 前綴自動掃描，這裡額外確認三語值存在。
/// </para>
/// </remarks>
public sealed class ScreenAssignmentContractTests
{
    private static readonly string[] Keys =
    [
        "Settings.ScreenAssignmentHeading",
        "Settings.ScreenAssignmentDesc",
        "Settings.ScreenCenter",
        "Settings.ScreenPlayback",
        "Settings.ScreenEMap",
        "Settings.ScreenPrimaryRecommended",
        "Settings.ScreenNumber",
    ];

    [Fact]
    public void 螢幕指派文案具備三語且主螢幕標記為Recommended()
    {
        foreach (var lang in I18n.Languages)
        {
            foreach (var key in Keys)
            {
                var value = I18n.Get(lang, key);
                Assert.NotEqual(key, value);
            }
        }

        Assert.Contains("Recommended", I18n.Get("zh-TW", "Settings.ScreenPrimaryRecommended"));
        Assert.Contains("Recommended", I18n.Get("zh-CN", "Settings.ScreenPrimaryRecommended"));
        Assert.Contains("Recommended", I18n.Get("en", "Settings.ScreenPrimaryRecommended"));
    }

    [Fact]
    public void 設定頁有三個螢幕指派下拉並接上儲存()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml");
        Assert.Contains("ScreenAssignmentSection", xaml);
        Assert.Contains("ScreenCenterCombo", xaml);
        Assert.Contains("ScreenPlaybackCombo", xaml);
        Assert.Contains("ScreenEMapCombo", xaml);
        Assert.Contains("OnScreenAssignmentChanged", xaml);

        var cs = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        Assert.Contains("ScreenAssignment.CenterKey", cs);
        Assert.Contains("ScreenAssignment.PlaybackKey", cs);
        Assert.Contains("ScreenAssignment.EMapKey", cs);
        Assert.Contains("_settings.Set(key, value)", cs);
        Assert.Contains("_screenAssignmentChanged?.Invoke(key, value)", cs);
    }

    [Fact]
    public void 主視窗開啟回放與地圖會套用指派螢幕且即時監控有預設指派()
    {
        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");
        Assert.Contains("ScreenAssignment.PlaybackKey", main);
        Assert.Contains("ScreenAssignment.EMapKey", main);
        Assert.Contains("ScreenAssignment.CenterKey", main);
        Assert.Contains("ApplyAssignedScreen(window, ScreenAssignment.PlaybackKey)", main);
        Assert.Contains("ApplyAssignedScreen(window, ScreenAssignment.EMapKey)", main);
        Assert.Contains("ApplyAssignedScreen(this, ScreenAssignment.CenterKey)", main);
        Assert.Contains("screenAssignmentChanged: OnScreenAssignmentChanged", main);
        Assert.Contains("ReapplyScreenAssignments()", main);
        Assert.Contains("SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged", main);
        Assert.Contains("SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged", main);
    }

    [Fact]
    public void 螢幕指派服務會退回主螢幕且避免無謂搬移()
    {
        var src = SourceContract.Read("src/HeliVMS.App/Services/ScreenAssignment.cs");
        Assert.Contains("PrimaryValue = \"primary\"", src);
        Assert.Contains("CenterKey = \"ui.screen.center\"", src);
        Assert.Contains("PlaybackKey = \"ui.screen.playback\"", src);
        Assert.Contains("EMapKey = \"ui.screen.emap\"", src);
        Assert.Contains("Screen.PrimaryScreen", src);
        Assert.Contains("IsOnScreen(window, screen)", src);
        Assert.Contains("WindowStartupLocation.Manual", src);
        Assert.Contains("TransformFromDevice", src);
    }

    [Fact]
    public void 設定中心螢幕選項會跟著螢幕變動更新()
    {
        var cs = SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml.cs");
        Assert.Contains("SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged", cs);
        Assert.Contains("SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged", cs);
        Assert.Contains("ReloadScreenAssignmentOptions()", cs);
    }
}
