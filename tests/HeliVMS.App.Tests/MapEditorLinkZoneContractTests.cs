namespace HeliVMS.App.Tests;

/// <summary>
/// §449 地圖編輯器關聯線與分區編輯：右欄關聯線清單（新增／停用啟用／刪除，唯一鍵衝突提示）、
/// 分區繪製（畫布點擊加頂點、完成／取消）與 map_zones 新增／更新／刪除、寫入前驗證。
/// </summary>
public sealed class MapEditorLinkZoneContractTests
{
    [Fact]
    public void 地圖編輯器可新增關聯線與繪製分區並在寫入前驗證()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapLinkHeading\"",
                     "x:Name=\"MapLinkSourceCombo\"",
                     "x:Name=\"MapLinkTargetCombo\"",
                     "x:Name=\"MapLinkTypeCombo\"",
                     "x:Name=\"MapLinkAddButton\" Content=\"\" Click=\"OnMapLinkAddClicked\"",
                     "x:Name=\"MapLinkList\"",
                     "x:Name=\"MapLinkToggleButton\" Content=\"\" Click=\"OnMapLinkToggleClicked\"",
                     "x:Name=\"MapLinkDeleteButton\" Content=\"\" Click=\"OnMapLinkDeleteClicked\"",
                     "x:Name=\"MapZoneHeading\"",
                     "x:Name=\"MapZoneDrawButton\" Content=\"\" Click=\"OnMapZoneDrawClicked\"",
                     "x:Name=\"MapZoneFinishButton\" Content=\"\" Click=\"OnMapZoneFinishClicked\"",
                     "x:Name=\"MapZoneCancelButton\" Content=\"\" Click=\"OnMapZoneCancelClicked\"",
                     "x:Name=\"MapZoneNameBox\"",
                     "x:Name=\"MapZoneColorBox\"",
                     "x:Name=\"MapZoneDoorIdsBox\"",
                     "x:Name=\"MapZoneIoPortIdsBox\"",
                     "x:Name=\"MapZoneList\"",
                     "SelectionChanged=\"OnMapZoneSelectionChanged\"",
                     "x:Name=\"MapZoneAddButton\" Content=\"\" Click=\"OnMapZoneAddClicked\"",
                     "x:Name=\"MapZoneUpdateButton\" Content=\"\" Click=\"OnMapZoneUpdateClicked\"",
                     "x:Name=\"MapZoneDeleteButton\" Content=\"\" Click=\"OnMapZoneDeleteClicked\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = SourceContract.Read("src/HeliVMS.App/MapEditorWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "private sealed record LinkNodeOption(string Kind, long Id, string Display);",
                     "private readonly List<MapLink> _editorLinks = new();",
                     "private readonly List<MapZone> _editorZones = new();",
                     "private bool _zoneDrawing;",
                     "private readonly List<(double X, double Y)> _zoneVertices = new();",
                     "private int? _editingZoneId;",
                     "private void ReloadMapLinks(int mapId)",
                     "private void OnMapLinkAddClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapLinkToggleClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapLinkDeleteClicked(object sender, RoutedEventArgs e)",
                     "private void ReloadMapZones(int mapId)",
                     "private void OnMapZoneDrawClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapZoneCancelClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapZoneFinishClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapZoneAddClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapZoneUpdateClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapZoneDeleteClicked(object sender, RoutedEventArgs e)",
                     "private void OnMapZoneSelectionChanged(object sender, SelectionChangedEventArgs e)",
                     "private void DrawZonePreview()",
                 })
        {
            Assert.Contains(needle, code);
        }

        var reload = SourceContract.BodyOf(code, "ReloadMapPins");
        Assert.False(string.IsNullOrWhiteSpace(reload), "找不到 ReloadMapPins");
        Assert.Contains("ReloadMapLinks(map.Id);", reload);
        Assert.Contains("ReloadMapZones(map.Id);", reload);

        var canvasClick = SourceContract.BodyOf(code, "OnMapPinCanvasClick");
        Assert.False(string.IsNullOrWhiteSpace(canvasClick), "找不到 OnMapPinCanvasClick");
        Assert.Contains("if (_zoneDrawing)", canvasClick);
        Assert.Contains("_zoneVertices.Add((", canvasClick);
        Assert.Contains("DrawZonePreview();", canvasClick);
        Assert.Contains("Localizer.T(\"MapEditor.ZoneVertexAdded\")", canvasClick);

        var addLink = SourceContract.BodyOf(code, "OnMapLinkAddClicked");
        Assert.False(string.IsNullOrWhiteSpace(addLink), "找不到 OnMapLinkAddClicked");
        foreach (var needle in new[]
                 {
                     "Localizer.T(\"MapEditor.LinkPickBoth\")",
                     "new MapLinkRepository(_store).Add(map.Id, source.Kind, source.Id, target.Kind, target.Id, linkType);",
                     "catch (Microsoft.Data.Sqlite.SqliteException)",
                     "Localizer.T(\"MapEditor.LinkDuplicate\")",
                     "catch (ArgumentException ex)",
                     "ReloadMapLinks(map.Id);",
                 })
        {
            Assert.Contains(needle, addLink);
        }

        var reloadLinks = SourceContract.BodyOf(code, "ReloadMapLinks");
        Assert.False(string.IsNullOrWhiteSpace(reloadLinks), "找不到 ReloadMapLinks");
        Assert.Contains("new MapLinkRepository(_store).List(mapId)", reloadLinks);
        Assert.Contains("MapLinkTypeCombo.ItemsSource = MapLinkRepository.LinkTypes;", reloadLinks);

        var finish = SourceContract.BodyOf(code, "OnMapZoneFinishClicked");
        Assert.False(string.IsNullOrWhiteSpace(finish), "找不到 OnMapZoneFinishClicked");
        foreach (var needle in new[]
                 {
                     "if (_zoneVertices.Count < 3)",
                     "Localizer.T(\"MapEditor.ZoneNeedThree\")",
                     "Localizer.T(\"MapEditor.ZoneInvalid\")",
                     "var polygon = \"[\" + string.Join(\",\", _zoneVertices.Select(",
                     "repo.Update(",
                     "repo.Add(",
                     "Localizer.T(\"MapEditor.ZoneAdded\")",
                     "Localizer.T(\"MapEditor.ZoneUpdated\")",
                     "catch (ArgumentException ex)",
                     "Localizer.T(\"MapEditor.ZoneInvalidDetail\")",
                     "ReloadMapZones(map.Id);",
                 })
        {
            Assert.Contains(needle, finish);
        }

        var selectZone = SourceContract.BodyOf(code, "OnMapZoneSelectionChanged");
        Assert.False(string.IsNullOrWhiteSpace(selectZone), "找不到 OnMapZoneSelectionChanged");
        Assert.Contains("MapZonePolygon.Parse(zone.PolygonJson)", selectZone);
        Assert.Contains("_editingZoneId = (int)zone.Id;", selectZone);

        var preview = SourceContract.BodyOf(code, "DrawZonePreview");
        Assert.False(string.IsNullOrWhiteSpace(preview), "找不到 DrawZonePreview");
        Assert.Contains("Tag = \"zone-preview:shape\",", preview);
        Assert.Contains("Tag = $\"zone-vertex:{i}\",", preview);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "MapEditor.LinkHeading", "MapEditor.LinkDuplicate", "MapEditor.LinkPickBoth",
                     "MapEditor.ZoneHeading", "MapEditor.ZoneNeedThree", "MapEditor.ZoneInvalid",
                     "MapEditor.ZoneAdded", "MapEditor.ZoneVertexAdded", "MapEditor.ZoneDrawing",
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
            Assert.Contains("7,902", doc);
            Assert.Contains("App 1,422", doc);
            Assert.Contains("§449", doc);
        }
        Assert.Contains("### 12.50 地圖編輯器關聯線與分區編輯（§449）", redesign);
        Assert.Contains("| 測試 | .NET **7,912**（App 1,423）＋ vitest **115 檔 783** | §453 |", redesign);
        Assert.Contains("§449 地圖編輯器關聯線與分區編輯", architecture);
        Assert.Contains("## 449. 地圖編輯器關聯線與分區編輯（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("地圖編輯器關聯線與分區編輯（§449）", readme);
        Assert.Contains("地圖編輯器關聯線與分區編輯（§449）", changelog);
        Assert.Contains("地圖編輯器關聯線與分區編輯（§449）", remaining);
    }
}
