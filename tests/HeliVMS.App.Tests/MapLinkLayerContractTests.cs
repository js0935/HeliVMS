namespace HeliVMS.App.Tests;

/// <summary>
/// §444 地圖關聯線圖層：MapWindow 依 MapLinkProjection 畫五種線、狀態色、hover／選取高亮，
/// 並有 map.links.visible 圖層開關。
/// </summary>
public sealed class MapLinkLayerContractTests
{
    [Fact]
    public void 地圖關聯線圖層依投影畫線且有可見性開關與高亮()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml");
        Assert.Contains("x:Name=\"MapLinkToggleButton\"", xaml);
        Assert.Contains("Click=\"OnMapLinkToggleClicked\"", xaml);

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "public const string MapLinksVisibleSettingKey = \"map.links.visible\";",
                     "_linksVisible = new SettingsRepository(store).Get(MapLinksVisibleSettingKey) is not \"0\";",
                     "private readonly List<(MapLinkEdge Edge, Path Path)> _linkVisuals = new();",
                     "MapLinkToggleButton.Content = Localizer.T(_linksVisible ? \"Map.LinksOn\" : \"Map.LinksOff\");",
                     "RefreshMapLinks();",
                     "LayoutMapLinks();",
                     "ApplyLinkHighlight();",
                 })
        {
            Assert.Contains(needle, map);
        }

        var refresh = SourceContract.BodyOf(map, "RefreshMapLinks");
        Assert.False(string.IsNullOrWhiteSpace(refresh), "找不到 RefreshMapLinks");
        foreach (var needle in new[]
                 {
                     "if (!_linksVisible || _store is null || _pins.Count == 0)",
                     "var edges = BuildMapLinkEdges();",
                     "(Color)ColorConverter.ConvertFromString(edge.StateColorHex)",
                     "Tag = $\"link:{edge.Key}\"",
                     "ToolTip = $\"{MapLinkProjection.KindLabel(edge.Kind)}：{edge.Label}\"",
                     "Canvas.SetZIndex(path, 1);",
                     "path.MouseEnter += (_, _) =>",
                     "path.MouseLeave += (_, _) =>",
                 })
        {
            Assert.Contains(needle, refresh);
        }

        var build = SourceContract.BodyOf(map, "BuildMapLinkEdges");
        Assert.False(string.IsNullOrWhiteSpace(build), "找不到 BuildMapLinkEdges");
        foreach (var needle in new[]
                 {
                     "new MapDoorCameraLink(d.Id, d.CameraChannelId!.Value)",
                     "new MapDoorIoLink(link.DoorId, link.Role, channel)",
                     "new MapIoRuleLink(inputChannel, outputChannel)",
                     "new MapTriggerLink(trigger.DoorId!.Value, channel, trigger.EventType)",
                     "new MapInterlockGroupLink(group.Id, doorIds)",
                     "MapLinkProjection.Project(doorCameras, doorIos, ioRules, triggers, interlock)",
                     "action.ActionKind != IoActionKind.ToggleDo",
                 })
        {
            Assert.Contains(needle, build);
        }

        var layout = SourceContract.BodyOf(map, "LayoutMapLinks");
        Assert.False(string.IsNullOrWhiteSpace(layout), "找不到 LayoutMapLinks");
        Assert.Contains("MapLinkProjection.ControlPoint(from.X, from.Y, to.X, to.Y)", layout);
        Assert.Contains("new QuadraticBezierSegment(new Point(cx, cy), new Point(to.X, to.Y), isStroked: true)", layout);

        var highlight = SourceContract.BodyOf(map, "ApplyLinkHighlight");
        Assert.False(string.IsNullOrWhiteSpace(highlight), "找不到 ApplyLinkHighlight");
        Assert.Contains("_hoveredLinkKey == edge.Key", highlight);
        Assert.Contains("_selectedDoorIds.Any(id => MapLinkProjection.TouchesDoor(edge, id))", highlight);
        Assert.Contains("path.StrokeThickness = related ? 3.0 : 1.5;", highlight);
        Assert.Contains("path.Opacity = related ? 1.0 : 0.55;", highlight);

        var toggle = SourceContract.BodyOf(map, "OnMapLinkToggleClicked");
        Assert.False(string.IsNullOrWhiteSpace(toggle), "找不到 OnMapLinkToggleClicked");
        Assert.Contains("_linksVisible = !_linksVisible;", toggle);
        Assert.Contains("new SettingsRepository(_store).Set(MapLinksVisibleSettingKey, _linksVisible ? \"1\" : \"0\");", toggle);
        Assert.Contains("RefreshMapLinks();", toggle);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[] { "Map.LinksOn", "Map.LinksOff", "Map.LinksTip" })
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
            Assert.Contains("7,888", doc);
            Assert.Contains("App 1,417", doc);
            Assert.Contains("§444", doc);
        }
        Assert.Contains("### 12.45 地圖關聯線投影與圖層（§444）", redesign);
        Assert.Contains("| 測試 | .NET **7,930**（App 1,423）＋ vitest **116 檔 786** | §463 |", redesign);
        Assert.Contains("§444 地圖關聯線投影與圖層", architecture);
        Assert.Contains("## 444. 地圖關聯線投影與圖層（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("地圖關聯線投影與圖層（§444）", readme);
        Assert.Contains("地圖關聯線投影與圖層（§444）", changelog);
        Assert.Contains("地圖關聯線投影與圖層（§444）", remaining);
    }
}
