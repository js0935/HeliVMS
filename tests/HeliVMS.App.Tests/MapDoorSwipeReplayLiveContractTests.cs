namespace HeliVMS.App.Tests;

/// <summary>
/// §428 地圖刷卡回放與即時畫面：右鍵「看最近一次刷卡回放」從刷卡前 3 秒開始（無紀錄時明確提示），
/// 刷卡時可依地圖編輯器的設定顯示綁定攝影機即時畫面並在設定秒數後自動關閉。
/// </summary>
public sealed class MapDoorSwipeReplayLiveContractTests
{
    [Fact]
    public void 地圖刷卡回放從刷卡前3秒開始且刷卡即時畫面可在地圖編輯器設定()
    {
        var helper = SourceContract.Read("src/HeliVMS.Shared/MapDoorSwipe.cs");
        foreach (var needle in new[]
                 {
                     "public const double ReplayLeadSeconds = 3;",
                     "public const string LiveOnSwipeSettingKey = \"map.door_live_on_swipe\";",
                     "public const string LiveSecondsSettingKey = \"map.door_live_on_swipe_seconds\";",
                     "public const int DefaultLiveSeconds = 5;",
                     "public static DateTime ReplayFocusUtc(DateTime occurredUtc) => occurredUtc.AddSeconds(-ReplayLeadSeconds);",
                     "public static bool LiveEnabled(string? value)",
                     "public static int LiveSeconds(string? value)",
                 })
        {
            Assert.Contains(needle, helper);
        }

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        Assert.Contains("MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc)", map);
        Assert.Contains("MessageBox.Show(this, noRecord", map);
        Assert.Contains("ShowSwipeLiveIfEnabled(doorId, name);", map);
        Assert.Contains("LiveWindow.ShowForSeconds(_store, channelId, seconds, _manager, this, _playbackFinalizer);", map);
        var swipe = SourceContract.BodyOf(map, "ShowSwipeLiveIfEnabled");
        Assert.False(string.IsNullOrWhiteSpace(swipe), "找不到 ShowSwipeLiveIfEnabled");
        Assert.Contains("MapDoorSwipe.LiveEnabled(settings.Get(MapDoorSwipe.LiveOnSwipeSettingKey))", swipe);
        Assert.Contains("MapDoorSwipe.LiveSeconds(settings.Get(MapDoorSwipe.LiveSecondsSettingKey))", swipe);
        Assert.Contains("_accessDoors.Get(doorId)?.CameraChannelId is not int channelId", swipe);

        var live = SourceContract.Read("src/HeliVMS.App/LiveWindow.xaml.cs");
        Assert.Contains("public static void ShowForSeconds(", live);
        Assert.Contains("public void ScheduleAutoClose(double seconds)", live);
        Assert.Contains("_autoCloseTimer?.Stop();", live);
        Assert.Contains("_autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };", live);

        var editorXaml = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapDoorLiveCheck\"",
                     "Checked=\"OnDoorLiveSettingChanged\" Unchecked=\"OnDoorLiveSettingChanged\"",
                     "x:Name=\"MapDoorLiveSecondsBox\"",
                     "x:Name=\"MapDoorLiveApplyButton\"",
                     "Click=\"OnDoorLiveApplyClicked\"",
                 })
        {
            Assert.Contains(needle, editorXaml);
        }

        var editorCode = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml.cs");
        Assert.Contains("LoadDoorLiveSettings();", editorCode);
        Assert.Contains("private void LoadDoorLiveSettings()", editorCode);
        Assert.Contains("private void SaveDoorLiveSettings()", editorCode);
        Assert.Contains("private void OnDoorLiveSettingChanged(object sender, RoutedEventArgs e)", editorCode);
        Assert.Contains("private void OnDoorLiveApplyClicked(object sender, RoutedEventArgs e) => SaveDoorLiveSettings();", editorCode);
        Assert.Contains("settings.Set(MapDoorSwipe.LiveOnSwipeSettingKey, enabled ? \"1\" : \"0\");", editorCode);
        Assert.Contains("settings.Set(MapDoorSwipe.LiveSecondsSettingKey, seconds.ToString(CultureInfo.InvariantCulture));", editorCode);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "MapEditor.DoorLiveHeading",
                     "MapEditor.DoorLiveEnable",
                     "MapEditor.DoorLiveSeconds",
                     "MapEditor.DoorLiveApply",
                     "MapEditor.DoorLiveOn",
                     "MapEditor.DoorLiveOff",
                     "MapEditor.DoorLiveSaved",
                     "Map.DoorLiveAutoOpened",
                 })
        {
            var occurrences = i18n.Split($"[\"{key}\"]").Length - 1;
            Assert.True(occurrences == 3, $"{key} 應有 zh-TW／zh-CN／en 三語，實際 {occurrences}");
        }

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,817", doc);
            Assert.Contains("App 1,408", doc);
            Assert.Contains("§428", doc);
        }
        Assert.Contains("### 12.29 地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", redesign);
        Assert.Contains("| 測試 | .NET **7,817**（App 1,408）＋ vitest **111 檔 770** | §428 |", redesign);
        Assert.Contains("§428 地圖刷卡回放前 3 秒與刷卡即時畫面", architecture);
        Assert.Contains("## 428. 地圖刷卡回放前 3 秒與刷卡即時畫面（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", readme);
        Assert.Contains("地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", changelog);
        Assert.Contains("地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", remaining);
    }
}
