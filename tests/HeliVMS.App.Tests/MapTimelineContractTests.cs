namespace HeliVMS.App.Tests;

/// <summary>
/// §447 地圖事件脈衝與時間軸：DI 觸發／DO 寫出時對圖釘脈衝一次（顏色依事件種類），
/// 底部時間軸列最近 50 筆 door_events＋alarm_events，點一列選取圖釘並高亮關聯線。
/// </summary>
public sealed class MapTimelineContractTests
{
    [Fact]
    public void 地圖有事件脈衝與底部時間軸且點列會選取圖釘()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapTimelinePanel\" Grid.Row=\"3\" Margin=\"0,8,0,0\" Padding=\"8,6\" Visibility=\"Collapsed\"",
                     "x:Name=\"MapTimelineToggleButton\"",
                     "Click=\"OnMapTimelineToggleClicked\"",
                     "x:Name=\"MapTimelineHeading\"",
                     "x:Name=\"MapTimelinePauseButton\"",
                     "Click=\"OnTimelinePauseClicked\"",
                     "x:Name=\"MapTimelineList\"",
                     "SelectionChanged=\"OnTimelineSelectionChanged\"",
                     "x:Name=\"MapHintText\" Grid.Row=\"4\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private sealed record TimelineRow(string Display, string PinTag, int? DoorId, int? ChannelId, bool IsDoor);",
                     "private readonly List<TimelineRow> _timelineRows = new();",
                     "private bool _timelinePaused;",
                     "public const string MapTimelineVisibleSettingKey = \"map.timeline.visible\";",
                     "private bool _timelineVisible;",
                     "new SettingsRepository(store).Get(MapTimelineVisibleSettingKey) == \"1\"",
                     "private void ApplyTimelineVisibility()",
                     "private void OnMapTimelineToggleClicked(object sender, RoutedEventArgs e)",
                     "MapTimelineToggleButton.Content = Localizer.T(_timelineVisible ? \"Map.TimelineOn\" : \"Map.TimelineOff\");",
                     "MapTimelineToggleButton.ToolTip = Localizer.T(\"Map.TimelineTip\");",
                     "ApplyTimelineVisibility();",
                     "private Color _flashColor = ColorOrange;",
                     "MapTimelineHeading.Text = Localizer.T(\"Map.TimelineHeading\");",
                     "private void RefreshTimeline()",
                     "private void OnTimelineSelectionChanged(object sender, SelectionChangedEventArgs e)",
                     "private void OnTimelinePauseClicked(object sender, RoutedEventArgs e)",
                     "new SolidColorBrush(_flashOn ? Colors.White : _flashColor);",
                 })
        {
            Assert.Contains(needle, map);
        }

        var loadPins = SourceContract.BodyOf(map, "LoadPins");
        Assert.False(string.IsNullOrWhiteSpace(loadPins), "找不到 LoadPins");
        Assert.Contains("RefreshTimeline();", loadPins);

        var badges = SourceContract.BodyOf(map, "RefreshIoBadges");
        Assert.False(string.IsNullOrWhiteSpace(badges), "找不到 RefreshIoBadges");
        Assert.Contains("_flashColor = Color.FromRgb(0x60, 0xA5, 0xFA);\n                    FlashPinFor(channelId, \"io\");", badges);
        Assert.Contains("_lastDoOn[channelId] = on;", badges);
        Assert.Contains("_flashColor = ColorOrange;\n                    FlashPinFor(channelId, \"io\");", badges);
        Assert.Contains("_lastDiActive[channelId] = active;", badges);

        var timeline = SourceContract.BodyOf(map, "RefreshTimeline");
        Assert.False(string.IsNullOrWhiteSpace(timeline), "找不到 RefreshTimeline");
        foreach (var needle in new[]
                 {
                     "if (_timelinePaused || !_timelineVisible)",
                     "new DoorEventQuery(Limit: 50)",
                     "_events.ListByRange(null, now.AddDays(-1), now).Take(50)",
                     "Localizer.T(\"Map.TimelineKindDoor\")",
                     "Localizer.T(\"Map.TimelineKindIo\")",
                     "Localizer.T(\"Map.TimelineLine\")",
                     "OrderByDescending(r => r.AtUtc)",
                     ".Take(50)",
                     "MapTimelineList.ItemsSource = _timelineRows.Select(r => r.Display).ToList();",
                     "Localizer.T(\"Map.TimelineHeadingCount\")",
                 })
        {
            Assert.Contains(needle, timeline);
        }

        var selection = SourceContract.BodyOf(map, "OnTimelineSelectionChanged");
        Assert.False(string.IsNullOrWhiteSpace(selection), "找不到 OnTimelineSelectionChanged");
        foreach (var needle in new[]
                 {
                     "var pin = _pins.FirstOrDefault(p => p.Root.Tag is string tag && tag == row.PinTag);",
                     "Localizer.T(\"Map.NotOnMap\")",
                     "_selectedDoorIds.Add(doorId);",
                     "UpdateDoorSelectionVisuals();",
                     "ApplyLinkHighlight();",
                     "FlashDoorPin(pin);",
                     "FlashPinFor(channelId, \"camera\");",
                     "ShowInfoCard(pin, zoneId: null);",
                 })
        {
            Assert.Contains(needle, selection);
        }

        var toggle = SourceContract.BodyOf(map, "OnMapTimelineToggleClicked");
        Assert.False(string.IsNullOrWhiteSpace(toggle), "找不到 OnMapTimelineToggleClicked");
        foreach (var needle in new[]
                 {
                     "_timelineVisible = !_timelineVisible;",
                     "new SettingsRepository(_store).Set(MapTimelineVisibleSettingKey, _timelineVisible ? \"1\" : \"0\");",
                     "ApplyTimelineVisibility();",
                     "RefreshTimeline();",
                 })
        {
            Assert.Contains(needle, toggle);
        }

        var visibility = SourceContract.BodyOf(map, "ApplyTimelineVisibility");
        Assert.False(string.IsNullOrWhiteSpace(visibility), "找不到 ApplyTimelineVisibility");
        Assert.Contains("MapTimelinePanel.Visibility = _timelineVisible ? Visibility.Visible : Visibility.Collapsed;", visibility);

        var pause = SourceContract.BodyOf(map, "OnTimelinePauseClicked");
        Assert.False(string.IsNullOrWhiteSpace(pause), "找不到 OnTimelinePauseClicked");
        Assert.Contains("_timelinePaused = !_timelinePaused;", pause);
        Assert.Contains("Localizer.T(_timelinePaused ? \"Map.TimelineResume\" : \"Map.TimelinePause\")", pause);
        Assert.Contains("RefreshTimeline();", pause);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Map.TimelineHeading", "Map.TimelineHeadingCount", "Map.TimelinePause",
                     "Map.TimelineResume", "Map.TimelineKindDoor", "Map.TimelineKindIo", "Map.TimelineLine",
                     "Map.TimelineOn", "Map.TimelineOff", "Map.TimelineTip",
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
            Assert.Contains("7,900", doc);
            Assert.Contains("App 1,420", doc);
            Assert.Contains("§447", doc);
        }
        Assert.Contains("### 12.48 地圖事件脈衝與時間軸（§447）", redesign);
        Assert.Contains("| 測試 | .NET **7,930**（App 1,423）＋ vitest **116 檔 786** | §463 |", redesign);
        Assert.Contains("§447 地圖事件脈衝與時間軸", architecture);
        Assert.Contains("## 447. 地圖事件脈衝與時間軸（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("地圖事件脈衝與時間軸（§447）", readme);
        Assert.Contains("地圖事件脈衝與時間軸（§447）", changelog);
        Assert.Contains("地圖事件脈衝與時間軸（§447）", remaining);
    }
}
