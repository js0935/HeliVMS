namespace HeliVMS.App.Tests;

/// <summary>
/// §445 地圖分區多邊形：MapWindow 讀 map_zones 畫分區（map.zones.visible 圖層開關、填色／描邊／標籤），
/// 點分區選取區內圖釘，右鍵／工具列「區域全開（含 DO）」走二次確認並逐台開門＋觸發 DO。
/// </summary>
public sealed class MapZoneLayerContractTests
{
    [Fact]
    public void 地圖分區圖層可顯示選取並區域全開含DO()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapZoneToggleButton\"",
                     "Click=\"OnMapZoneToggleClicked\"",
                     "x:Name=\"MapZoneOpenButton\"",
                     "Click=\"OnZoneOpenClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "public const string MapZonesVisibleSettingKey = \"map.zones.visible\";",
                     "_zonesVisible = new SettingsRepository(store).Get(MapZonesVisibleSettingKey) is not \"0\";",
                     "private readonly List<(MapZone Zone, IReadOnlyList<MapZonePoint> Points, Path Shape, TextBlock Label)> _zoneVisuals = new();",
                     "MapZoneToggleButton.Content = Localizer.T(_zonesVisible ? \"Map.ZonesOn\" : \"Map.ZonesOff\");",
                     "MapZoneOpenButton.Content = Localizer.T(\"Map.ZoneOpen\");",
                     "RefreshMapZones();",
                     "LayoutMapZones();",
                 })
        {
            Assert.Contains(needle, map);
        }

        var refresh = SourceContract.BodyOf(map, "RefreshMapZones");
        Assert.False(string.IsNullOrWhiteSpace(refresh), "找不到 RefreshMapZones");
        foreach (var needle in new[]
                 {
                     "if (!_zonesVisible || _store is null || _currentMapId <= 0)",
                     "new MapZoneRepository(_store).List(_currentMapId).Where(static z => z.Enabled)",
                     "var points = MapZonePolygon.Parse(zone.PolygonJson);",
                     "Tag = $\"zone:{zone.Id}\"",
                     "shape.MouseLeftButtonUp += OnZoneShapeClick;",
                     "shape.MouseRightButtonUp += OnZoneShapeRightClick;",
                     "Tag = $\"zone-label:{zone.Id}\"",
                     "Canvas.SetZIndex(shape, 0);",
                 })
        {
            Assert.Contains(needle, refresh);
        }

        var layout = SourceContract.BodyOf(map, "LayoutMapZones");
        Assert.False(string.IsNullOrWhiteSpace(layout), "找不到 LayoutMapZones");
        Assert.Contains("IsClosed = true", layout);
        Assert.Contains("MapZonePolygon.LabelPosition(points)", layout);

        var select = SourceContract.BodyOf(map, "SelectZone");
        Assert.False(string.IsNullOrWhiteSpace(select), "找不到 SelectZone");
        Assert.Contains("MapZonePolygon.Contains(entry.Points, pin.X, pin.Y)", select);
        Assert.Contains("ParseZoneIdList(entry.Zone.DoorIdsJson)", select);
        Assert.Contains("UpdateZoneOpenButton();", select);
        Assert.Contains("Localizer.T(\"Map.ZoneSelected\")", select);

        var open = SourceContract.BodyOf(map, "OpenZoneAllAsync");
        Assert.False(string.IsNullOrWhiteSpace(open), "找不到 OpenZoneAllAsync");
        foreach (var needle in new[]
                 {
                     "MapZonePolygon.Parse(zone.PolygonJson)",
                     "ParseZoneIdList(zone.DoorIdsJson)",
                     "MapZonePolygon.Contains(points, pin.X, pin.Y)",
                     "ParseZoneIdList(zone.IoPortIdsJson)",
                     "doorIos.Get(doorId, \"lock_relay\")",
                     "Localizer.T(\"Map.ZoneOpenConfirm\")",
                     "MessageBoxButton.YesNo",
                     "var result = await host.OpenDoorAsync(id);",
                     "await _ioHost.WriteOutputByIoChannelAsync(channelId, true)",
                     "_ = PulseZoneDoOffAsync(channelId, pulseSeconds);",
                     "Localizer.T(\"Map.ZoneOpenResult\")",
                     "RefreshDoorPins();",
                 })
        {
            Assert.Contains(needle, open);
        }

        var toggle = SourceContract.BodyOf(map, "OnMapZoneToggleClicked");
        Assert.False(string.IsNullOrWhiteSpace(toggle), "找不到 OnMapZoneToggleClicked");
        Assert.Contains("_zonesVisible = !_zonesVisible;", toggle);
        Assert.Contains("new SettingsRepository(_store).Set(MapZonesVisibleSettingKey, _zonesVisible ? \"1\" : \"0\");", toggle);
        Assert.Contains("RefreshMapZones();", toggle);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Map.ZonesOn", "Map.ZonesOff", "Map.ZonesTip",
                     "Map.ZoneOpen", "Map.ZoneOpenTip", "Map.ZoneOpenConfirm",
                     "Map.ZoneOpenResult", "Map.ZoneSelected", "Map.ZoneOpenNothing",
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
            Assert.Contains("7,898", doc);
            Assert.Contains("App 1,418", doc);
            Assert.Contains("§445", doc);
        }
        Assert.Contains("### 12.46 地圖分區多邊形與區域全開含 DO（§445）", redesign);
        Assert.Contains("| 測試 | .NET **7,943**（App 1,429）＋ vitest **116 檔 786** | §472 |", redesign);
        Assert.Contains("§445 地圖分區多邊形與區域全開含 DO", architecture);
        Assert.Contains("## 445. 地圖分區多邊形與區域全開含 DO（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("地圖分區多邊形與區域全開含 DO（§445）", readme);
        Assert.Contains("地圖分區多邊形與區域全開含 DO（§445）", changelog);
        Assert.Contains("地圖分區多邊形與區域全開含 DO（§445）", remaining);
    }
}
