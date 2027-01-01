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
        Assert.Contains("ShowSwipeLiveIfEnabled(doorId, name, pin.MapDeviceId);", map);
        Assert.Contains("LiveWindow.ShowForSeconds(_store, channelId, seconds, _manager, this, _playbackFinalizer);", map);
        var swipe = SourceContract.BodyOf(map, "ShowSwipeLiveIfEnabled");
        Assert.False(string.IsNullOrWhiteSpace(swipe), "找不到 ShowSwipeLiveIfEnabled");
        Assert.Contains("MapDoorSwipe.LiveEnabled(pinEnabled, settings.Get(MapDoorSwipe.LiveOnSwipeSettingKey))", swipe);
        Assert.Contains("MapDoorSwipe.LiveSeconds(pinSeconds, settings.Get(MapDoorSwipe.LiveSecondsSettingKey))", swipe);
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
        Assert.Contains("| 測試 | .NET **7,900**（App 1,420）＋ vitest **114 檔 779** | §447 |", redesign);
        Assert.Contains("§428 地圖刷卡回放前 3 秒與刷卡即時畫面", architecture);
        Assert.Contains("## 428. 地圖刷卡回放前 3 秒與刷卡即時畫面（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", readme);
        Assert.Contains("地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", changelog);
        Assert.Contains("地圖刷卡回放前 3 秒與刷卡即時畫面（§428）", remaining);
    }

    [Fact]
    public void 卡機圖釘可覆寫刷卡即時畫面設定且未設定時跟隨全域()
    {
        var helper = SourceContract.Read("src/HeliVMS.Shared/MapDoorSwipe.cs");
        foreach (var needle in new[]
                 {
                     "public static string LiveOnSwipeKey(int? mapDeviceId)",
                     "public static string LiveSecondsKey(int? mapDeviceId)",
                     "mapDeviceId is int id ? $\"{LiveOnSwipeSettingKey}.pin{id}\" : LiveOnSwipeSettingKey",
                     "mapDeviceId is int id ? $\"{LiveSecondsSettingKey}.pin{id}\" : LiveSecondsSettingKey",
                     "public static string? PickValue(string? pinValue, string? globalValue)",
                     "=> string.IsNullOrWhiteSpace(pinValue) ? globalValue : pinValue;",
                     "public static bool LiveEnabled(string? pinValue, string? globalValue)",
                     "public static int LiveSeconds(string? pinValue, string? globalValue)",
                 })
        {
            Assert.Contains(needle, helper);
        }

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        Assert.Contains("int? MapDeviceId = null,", map);
        Assert.Contains("MapDeviceId: d.Id);", map);
        Assert.Contains("ShowSwipeLiveIfEnabled(doorId, name, pin.MapDeviceId);", map);
        Assert.Contains("private void ShowSwipeLiveIfEnabled(int doorId, string name, int? mapDeviceId)", map);
        var swipe = SourceContract.BodyOf(map, "ShowSwipeLiveIfEnabled");
        Assert.False(string.IsNullOrWhiteSpace(swipe), "找不到 ShowSwipeLiveIfEnabled");
        Assert.Contains("settings.Get(MapDoorSwipe.LiveOnSwipeKey(pid))", swipe);
        Assert.Contains("settings.Get(MapDoorSwipe.LiveSecondsKey(pid2))", swipe);
        Assert.Contains("MapDoorSwipe.LiveEnabled(pinEnabled, settings.Get(MapDoorSwipe.LiveOnSwipeSettingKey))", swipe);
        Assert.Contains("MapDoorSwipe.LiveSeconds(pinSeconds, settings.Get(MapDoorSwipe.LiveSecondsSettingKey))", swipe);

        var editorXaml = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapPinDoorLiveFollowCheck\"",
                     "x:Name=\"MapPinDoorLiveCheck\"",
                     "x:Name=\"MapPinDoorLiveSecondsBox\"",
                     "x:Name=\"MapPinDoorLiveApplyButton\"",
                     "Checked=\"OnPinDoorLiveChanged\" Unchecked=\"OnPinDoorLiveChanged\"",
                     "Click=\"OnPinDoorLiveApplyClicked\"",
                 })
        {
            Assert.Contains(needle, editorXaml);
        }

        var editorCode = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml.cs");
        Assert.Contains("private void LoadPinDoorLiveSettings(MapPinRow row)", editorCode);
        Assert.Contains("private void ResetPinDoorLiveSettings()", editorCode);
        Assert.Contains("private void SavePinDoorLiveSettings()", editorCode);
        Assert.Contains("private void OnPinDoorLiveChanged(object sender, RoutedEventArgs e)", editorCode);
        Assert.Contains("private void OnPinDoorLiveApplyClicked(object sender, RoutedEventArgs e) => SavePinDoorLiveSettings();", editorCode);
        Assert.Contains("settings.Get(MapDoorSwipe.LiveOnSwipeKey(row.Id))", editorCode);
        Assert.Contains("settings.Set(MapDoorSwipe.LiveOnSwipeKey(pinId), string.Empty);", editorCode);
        Assert.Contains("settings.Set(MapDoorSwipe.LiveSecondsKey(pinId), string.Empty);", editorCode);
        Assert.Contains("settings.Set(MapDoorSwipe.LiveOnSwipeKey(pinId), enabled ? \"1\" : \"0\");", editorCode);
        Assert.Contains("settings.Set(MapDoorSwipe.LiveSecondsKey(pinId), seconds.ToString(CultureInfo.InvariantCulture));", editorCode);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "MapEditor.PinDoorLiveHeading",
                     "MapEditor.PinDoorLiveFollow",
                     "MapEditor.PinDoorLiveSaved",
                     "MapEditor.PinDoorLiveFollowSaved",
                 })
        {
            var literal = i18n.Split($"\"{key}\"").Length - 1;
            Assert.True(literal == 3, $"{key} 應有 zh-TW／zh-CN／en 三語，實際 {literal}");
        }

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,818", doc);
            Assert.Contains("App 1,409", doc);
            Assert.Contains("§429", doc);
        }
        Assert.Contains("### 12.30 卡機圖釘可覆寫刷卡即時畫面設定（§429）", redesign);
        Assert.Contains("| 測試 | .NET **7,900**（App 1,420）＋ vitest **114 檔 779** | §447 |", redesign);
        Assert.Contains("§429 卡機圖釘可覆寫刷卡即時畫面設定", architecture);
        Assert.Contains("## 429. 卡機圖釘可覆寫刷卡即時畫面設定（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("卡機圖釘可覆寫刷卡即時畫面設定（§429）", readme);
        Assert.Contains("卡機圖釘可覆寫刷卡即時畫面設定（§429）", changelog);
        Assert.Contains("卡機圖釘可覆寫刷卡即時畫面設定（§429）", remaining);
    }

    [Fact]
    public void 圖釘清單顯示每顆卡機的刷卡即時畫面設定狀態()
    {
        var editorXaml = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml");
        Assert.Contains("x:Name=\"MapPinColDoorLive\"", editorXaml);
        Assert.Contains("{Binding DoorLiveLabel}", editorXaml);

        var editorCode = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml.cs");
        Assert.Contains("string Name, string DoorLiveLabel);", editorCode);
        Assert.Contains("MapPinColDoorLive.Header = Localizer.T(\"MapEditor.ColDoorLive\");", editorCode);
        Assert.Contains("dt == \"door\" ? PinDoorLiveLabel(settings, p.Id) : \"—\");", editorCode);
        var helper = SourceContract.BodyOf(editorCode, "PinDoorLiveLabel");
        Assert.False(string.IsNullOrWhiteSpace(helper), "找不到 PinDoorLiveLabel");
        Assert.Contains("Localizer.T(\"MapEditor.PinDoorLiveFollowLabel\")", helper);
        Assert.Contains("Localizer.T(\"MapEditor.PinDoorLiveOnLabel\")", helper);
        Assert.Contains("Localizer.T(\"MapEditor.PinDoorLiveOffLabel\")", helper);
        Assert.Contains("MapDoorSwipe.LiveSeconds(settings.Get(MapDoorSwipe.LiveSecondsKey(pinId)))", helper);
        Assert.Contains("RefreshPinListKeepingSelection(pinId);", editorCode);
        var refresh = SourceContract.BodyOf(editorCode, "RefreshPinListKeepingSelection");
        Assert.False(string.IsNullOrWhiteSpace(refresh), "找不到 RefreshPinListKeepingSelection");
        Assert.Contains("ReloadMapPins();", refresh);
        Assert.Contains("SelectPinRow(pinId);", refresh);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "MapEditor.ColDoorLive",
                     "MapEditor.PinDoorLiveFollowLabel",
                     "MapEditor.PinDoorLiveOnLabel",
                     "MapEditor.PinDoorLiveOffLabel",
                 })
        {
            var literal = i18n.Split($"\"{key}\"").Length - 1;
            Assert.True(literal == 3, $"{key} 應有 zh-TW／zh-CN／en 三語，實際 {literal}");
        }

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,820", doc);
            Assert.Contains("App 1,411", doc);
            Assert.Contains("§431", doc);
        }
        Assert.Contains("### 12.32 圖釘清單顯示刷卡即時畫面狀態（§431）", redesign);
        Assert.Contains("| 測試 | .NET **7,900**（App 1,420）＋ vitest **114 檔 779** | §447 |", redesign);
        Assert.Contains("§431 圖釘清單顯示刷卡即時畫面狀態", architecture);
        Assert.Contains("## 431. 圖釘清單顯示刷卡即時畫面狀態（schema 維持 v92，2027-01-02）", qcv);
        Assert.Contains("圖釘清單顯示刷卡即時畫面狀態（§431）", readme);
        Assert.Contains("圖釘清單顯示刷卡即時畫面狀態（§431）", changelog);
        Assert.Contains("圖釘清單顯示刷卡即時畫面狀態（§431）", remaining);
    }
}
