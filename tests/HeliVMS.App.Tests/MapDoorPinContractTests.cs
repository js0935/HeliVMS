namespace HeliVMS.App.Tests;

/// <summary>
/// 地圖上的卡機圖釘（§406）：編輯器可放卡機、地圖檢視依刷卡狀態上色、
/// 右鍵可開門與查最近 10 筆進出紀錄。
/// </summary>
public sealed class MapDoorPinContractTests
{
    private const string EditorCode = "src/HeliVMS.App/MapEditorWindow.xaml.cs";
    private const string EditorXaml = "src/HeliVMS.App/MapEditorWindow.xaml";
    private const string MapCode = "src/HeliVMS.App/MapWindow.xaml.cs";
    private const string I18n = "src/HeliVMS.Storage/I18n.cs";

    [Fact]
    public void 地圖編輯器種類下拉含卡機且可放置門禁卡機()
    {
        var xaml = SourceContract.Read(EditorXaml);
        Assert.Contains("Tag=\"door\"", xaml);

        var source = SourceContract.Read(EditorCode);
        Assert.Contains("AccessDoorRepository", source);
        Assert.Contains("kind == \"door\"", source);

        var kinds = SourceContract.BodyOf(source, "ApplyPinKindItemTexts");
        Assert.Contains("Settings.MapPinKindDoor", kinds);
    }

    [Fact]
    public void 地圖檢視建立卡機圖釘並依刷卡狀態上色()
    {
        var source = SourceContract.Read(MapCode);

        var loadPins = SourceContract.BodyOf(source, "LoadPins");
        Assert.Contains("CreateDoorPin", loadPins);

        var refresh = SourceContract.BodyOf(source, "RefreshDoorPins");
        Assert.Contains("DoorEventQuery", refresh);
        Assert.Contains("Granted", refresh);
        Assert.Contains("ColorDoorGranted", refresh);
        Assert.Contains("ColorDoorDenied", refresh);
        Assert.Contains("ColorDoorIdle", refresh);
    }

    [Fact]
    public void 卡機圖釘右鍵可開門與查最近十筆進出紀錄()
    {
        var source = SourceContract.Read(MapCode);

        var menu = SourceContract.BodyOf(source, "OnDoorPinRightClick");
        Assert.Contains("Map.DoorOpen", menu);
        Assert.Contains("Map.DoorRecentRecords", menu);

        var open = SourceContract.BodyOf(source, "OpenDoorFromMapAsync");
        Assert.Contains("PongeeAccessHost", open);
        Assert.Contains("OpenDoorAsync", open);

        var records = SourceContract.BodyOf(source, "ShowDoorRecords");
        Assert.Contains("Limit: 10", records);
        Assert.Contains("DoorEventQuery", records);
    }

    [Fact]
    public void 地圖圖釘使用EMap圖示且缺檔可退回色塊()
    {
        var csproj = SourceContract.Read("src/HeliVMS.App/HeliVMS.App.csproj");
        Assert.Contains("Assets\\Map\\**\\*", csproj);
        foreach (var file in new[]
                 {
                     "camera_normal.png", "camera_alarm.png", "door_normal.png",
                     "door_granted.png", "door_denied.png", "di_normal.png", "do_normal.png",
                 })
        {
            var path = Path.Combine(SourceContract.RepoRoot(), "Assets", "Map", file);
            Assert.True(File.Exists(path), $"缺少圖示 {file}");
            Assert.True(new FileInfo(path).Length > 0);
        }

        var icons = SourceContract.Read("src/HeliVMS.App/MapPinIcons.cs");
        Assert.Contains("Assets", icons);
        Assert.Contains("ImageBrush", icons);
        Assert.Contains("return null", icons);

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var method in new[] { "CreateCameraPin", "CreateIoPin", "CreateDoorPin", "RefreshDoorPins" })
        {
            Assert.Contains("MapPinIcons.Brush", SourceContract.BodyOf(map, method));
        }

        var editor = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml.cs");
        Assert.Contains("MapPinIcons.Brush", SourceContract.BodyOf(editor, "CreateMapPinDots"));
        Assert.Contains("TryParsePinTag", SourceContract.BodyOf(editor, "OnLayerFilterChanged"));
    }

    [Fact]
    public void 地圖卡機圖釘左鍵開綁定攝影機且右鍵可回放最近刷卡()
    {
        var source = SourceContract.Read(MapCode);

        var click = SourceContract.BodyOf(source, "OnDoorPinClick");
        Assert.Contains("_accessDoors.Get(doorId)", click);
        Assert.Contains("CameraChannelId", click);
        Assert.Contains("LiveWindow.ShowFor", click);
        Assert.Contains("Map.DoorLiveOpened", click);
        Assert.Contains("Map.DoorNoCamera", click);

        var menu = SourceContract.BodyOf(source, "OnDoorPinRightClick");
        Assert.Contains("Map.DoorReplayRecent", menu);
        Assert.Contains("ReplayLatestDoorEvent", menu);

        var replay = SourceContract.BodyOf(source, "ReplayLatestDoorEvent");
        Assert.Contains("DoorEventQuery(DoorId: doorId, Limit: 1)", replay);
        Assert.Contains("latest.OccurredAtUtc", replay);
        Assert.Contains("new PlaybackWindow(", replay);
        Assert.Contains("Map.DoorReplayNoRecord", replay);
        Assert.Contains("Map.DoorReplayNoCamera", replay);
        Assert.Contains("Map.DoorReplayOpened", replay);

        var i18n = SourceContract.Read(I18n);
        foreach (var key in new[]
                 {
                     "Map.DoorLiveOpened", "Map.DoorLiveFailed", "Map.DoorNoCamera",
                     "Map.DoorReplayRecent", "Map.DoorReplayOpened", "Map.DoorReplayNoRecord",
                     "Map.DoorReplayNoCamera", "Map.DoorReplayFailed",
                 })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(
                i18n, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"").Count);
        }
    }

    [Fact]
    public void 地圖卡機圖釘收到新事件會閃爍並顯示徽章()
    {
        var source = SourceContract.Read(MapCode);
        foreach (var needle in new[]
                 {
                     "_doorFlashTimer", "FlashDoorPin", "OnDoorFlashTick", "StopDoorFlash",
                     "Map.DoorBadge", "latest.CardId", "latest.OccurredAtUtc > previous",
                 })
        {
            Assert.Contains(needle, source);
        }

        var create = SourceContract.BodyOf(source, "CreateDoorPin");
        Assert.Contains("new Border", create);
        Assert.Contains("BadgeText", create);
        Assert.Contains("Visibility = Visibility.Collapsed", create);

        var refresh = SourceContract.BodyOf(source, "RefreshDoorPins");
        Assert.Contains("FlashDoorPin(pin)", refresh);
        Assert.Contains("latest.OccurredAtUtc > previous", refresh);
        Assert.Contains("Map.DoorBadge", refresh);
        Assert.Contains("latest.CardId", refresh);
        Assert.Contains("pin.Badge.Visibility = Visibility.Visible", refresh);
        Assert.Contains("pin.Badge.Visibility = Visibility.Collapsed", refresh);

        var layout = SourceContract.BodyOf(source, "LayoutPins");
        Assert.Contains("p.Badge", layout);
        Assert.Contains("Canvas.SetLeft(badge", layout);

        var load = SourceContract.BodyOf(source, "LoadPins");
        Assert.Contains("p.Badge", load);
        Assert.Contains("MapCanvas.Children.Add(pin.Badge)", load);

        var tick = SourceContract.BodyOf(source, "OnDoorFlashTick");
        Assert.Contains("Brushes.White", tick);
        Assert.Contains("ScaleTransform(1.35, 1.35)", tick);

        var i18n = SourceContract.Read(I18n);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(
            i18n, "\"" + System.Text.RegularExpressions.Regex.Escape("Map.DoorBadge") + "\"").Count);
    }

    [Fact]
    public void 卡機進出紀錄視窗可篩選匯出並雙擊開即時或回放()
    {
        var source = SourceContract.Read(MapCode);
        var records = SourceContract.BodyOf(source, "ShowDoorRecords");
        foreach (var needle in new[]
                 {
                     "DoorEventQuery(DoorId: doorId, Limit: 10)",
                     "CardId.Contains(card, StringComparison.OrdinalIgnoreCase)",
                     "ev.Granted == granted",
                     "ev.OccurredAtUtc >= fromUtc",
                     "ev.OccurredAtUtc < toUtc",
                     "DatePicker",
                     "BuildDoorRecordsCsv(current)",
                     "new UTF8Encoding(true)",
                     "list.MouseDoubleClick",
                     "OpenDoorRecord(doorId, ev, statusText)",
                 })
        {
            Assert.Contains(needle, records);
        }

        var csv = SourceContract.BodyOf(source, "BuildDoorRecordsCsv");
        foreach (var needle in new[]
                 {
                     "AccessPageCatalog.ReadEventsComment(_store)",
                     "AccessPageCatalog.ExportCommentLine(\"map-door-records\", events.Count)",
                     "Map.DoorCsvTime", "Map.DoorCsvCard", "Map.DoorCsvDirection",
                     "Map.DoorCsvResult", "Map.DoorCsvReason",
                 })
        {
            Assert.Contains(needle, csv);
        }

        var open = SourceContract.BodyOf(source, "OpenDoorRecord");
        foreach (var needle in new[]
                 {
                     "TotalMinutes <= 2",
                     "LiveWindow.ShowFor",
                     "new PlaybackWindow(",
                     "ev.OccurredAtUtc",
                     "Map.DoorNoCamera",
                 })
        {
            Assert.Contains(needle, open);
        }

        var i18n = SourceContract.Read(I18n);
        foreach (var key in new[]
                 {
                     "Map.DoorFilterCard", "Map.DoorFilterResult", "Map.DoorFilterAll",
                     "Map.DoorFilterGranted", "Map.DoorFilterDenied", "Map.DoorFilterFrom",
                     "Map.DoorFilterTo", "Map.DoorFilterApply", "Map.DoorExportCsv",
                     "Map.DoorCsvExported", "Map.DoorCsvTime", "Map.DoorCsvCard",
                     "Map.DoorCsvDirection", "Map.DoorCsvResult", "Map.DoorCsvReason",
                 })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(
                i18n, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"").Count);
        }
    }

    [Fact]
    public void 卡機圖釘依心跳顯示離線樣式與資訊()
    {
        var source = SourceContract.Read(MapCode);
        foreach (var needle in new[]
                 {
                     "_accessHeartbeats", "AccessHeartbeatKind.Door",
                     "heartbeat is { Online: false }", "Map.DoorOfflineTip",
                     "Map.DoorOfflineStatus", "OfflineMark",
                     "pin.Root.Opacity = offline ? 0.45 : 1.0", "_doorOffline",
                 })
        {
            Assert.Contains(needle, source);
        }

        var create = SourceContract.BodyOf(source, "CreateDoorPin");
        Assert.Contains("offlineMark", create);
        Assert.Contains("Text = \"⚠\"", create);
        Assert.Contains("OfflineMark: offlineMark", create);

        var refresh = SourceContract.BodyOf(source, "RefreshDoorPins");
        Assert.Contains("AccessHeartbeatKind.Door", refresh);
        Assert.Contains("heartbeat is { Online: false }", refresh);
        Assert.Contains("Map.DoorOfflineTip", refresh);
        Assert.Contains("Map.DoorOfflineStatus", refresh);
        Assert.Contains("_doorOffline.Add(doorId)", refresh);

        var i18n = SourceContract.Read(I18n);
        foreach (var key in new[] { "Map.DoorOfflineTip", "Map.DoorOfflineStatus" })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(
                i18n, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"").Count);
        }
    }

    [Fact]
    public void 地圖可框選或Ctrl點選卡機並批次開門()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml");
        Assert.Contains("x:Name=\"MapRegionOpenButton\"", xaml);
        Assert.Contains("Click=\"OnRegionOpenClicked\"", xaml);

        var source = SourceContract.Read(MapCode);
        foreach (var needle in new[]
                 {
                     "_selectedDoorIds", "SelectRing", "OnRegionOpenClicked",
                     "SelectDoorsInMarquee", "_marqueeSelecting", "Map.RegionConfirm",
                     "Map.RegionResult", "Map.RegionFailureLine", "PongeeAccessHost",
                     "OpenDoorAsync", "MessageBox.Show",
                 })
        {
            Assert.Contains(needle, source);
        }

        var click = SourceContract.BodyOf(source, "OnDoorPinClick");
        Assert.Contains("Keyboard.Modifiers & ModifierKeys.Control", click);
        Assert.Contains("_selectedDoorIds.Add(doorId)", click);
        Assert.Contains("UpdateDoorSelectionVisuals()", click);

        var region = SourceContract.BodyOf(source, "OnRegionOpenClicked");
        Assert.Contains("MessageBox.Show", region);
        Assert.Contains("new PongeeAccessHost(_store)", region);
        Assert.Contains("await host.OpenDoorAsync(id)", region);
        Assert.Contains("Map.RegionFailureLine", region);
        Assert.Contains("Map.RegionResult", region);
        Assert.Contains("RefreshDoorPins()", region);

        var marquee = SourceContract.BodyOf(source, "SelectDoorsInMarquee");
        Assert.Contains("cx >= x1", marquee);
        Assert.Contains("_selectedDoorIds.Add(doorId)", marquee);

        var pan = SourceContract.BodyOf(source, "OnPanStart");
        Assert.Contains("_marqueeSelecting = true", pan);
        Assert.Contains("ModifierKeys.Shift | ModifierKeys.Control", pan);

        var i18n = SourceContract.Read(I18n);
        foreach (var key in new[]
                 {
                     "Map.RegionOpen", "Map.RegionOpenTip", "Map.RegionNone",
                     "Map.RegionConfirm", "Map.RegionSelected", "Map.RegionResult",
                     "Map.RegionFailureLine",
                 })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(
                i18n, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"").Count);
        }
    }

    [Fact]
    public void 卡機相關語系鍵三語齊全()
    {
        var source = SourceContract.Read(I18n);
        foreach (var key in new[]
                 {
                     "Settings.MapPinKindDoor",
                     "Map.DoorTip",
                     "Map.DoorOpen",
                     "Map.DoorRecentRecords",
                     "Map.DoorGranted",
                     "Map.DoorDenied",
                     "Map.DoorNoRecords",
                 })
        {
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(source, "\"" + System.Text.RegularExpressions.Regex.Escape(key) + "\"").Count);
        }
    }
}
