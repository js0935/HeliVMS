namespace HeliVMS.App.Tests;

/// <summary>
/// §448 地圖搜尋與圖例：工具列搜尋框（不分大小寫、下拉建議、Enter 縮放至圖釘並更新資訊卡）、
/// 圖例面板（狀態色語意、map.legend.visible 可收合）。
/// </summary>
public sealed class MapSearchLegendContractTests
{
    [Fact]
    public void 地圖有搜尋框可縮放至圖釘且圖例可收合()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml");
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapSearchBox\"",
                     "TextChanged=\"OnMapSearchTextChanged\"",
                     "KeyDown=\"OnMapSearchKeyDown\"",
                     "x:Name=\"MapSearchCombo\"",
                     "SelectionChanged=\"OnMapSearchSelectionChanged\"",
                     "x:Name=\"MapLegendToggleButton\"",
                     "Click=\"OnMapLegendToggleClicked\"",
                     "x:Name=\"MapLegendPanel\"",
                     "x:Name=\"MapLegendTitle\"",
                     "x:Name=\"MapLegendDoor\"",
                     "x:Name=\"MapLegendDi\"",
                     "x:Name=\"MapLegendDo\"",
                     "x:Name=\"MapLegendCamera\"",
                     "x:Name=\"MapLegendLink\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");
        foreach (var needle in new[]
                 {
                     "public const string MapLegendVisibleSettingKey = \"map.legend.visible\";",
                     "_legendVisible = new SettingsRepository(store).Get(MapLegendVisibleSettingKey) is not \"0\";",
                     "private readonly List<PinView> _searchMatches = new();",
                     "MapLegendToggleButton.Content = Localizer.T(_legendVisible ? \"Map.LegendOn\" : \"Map.LegendOff\");",
                     "MapLegendTitle.Text = Localizer.T(\"Map.LegendTitle\");",
                     "MapLegendDoor.Text = Localizer.T(\"Map.LegendDoor\");",
                     "MapLegendDi.Text = Localizer.T(\"Map.LegendDi\");",
                     "MapLegendDo.Text = Localizer.T(\"Map.LegendDo\");",
                     "MapLegendCamera.Text = Localizer.T(\"Map.LegendCamera\");",
                     "MapLegendLink.Text = Localizer.T(\"Map.LegendLink\");",
                     "private void OnMapSearchTextChanged(object sender, TextChangedEventArgs e)",
                     "private void OnMapSearchKeyDown(object sender, KeyEventArgs e)",
                     "private void OnMapSearchSelectionChanged(object sender, SelectionChangedEventArgs e)",
                     "private string PinDisplayName(PinView pin)",
                     "private void ZoomToPin(PinView pin)",
                     "private void ApplyLegendVisibility()",
                     "private void OnMapLegendToggleClicked(object sender, RoutedEventArgs e)",
                 })
        {
            Assert.Contains(needle, map);
        }

        var search = SourceContract.BodyOf(map, "OnMapSearchTextChanged");
        Assert.False(string.IsNullOrWhiteSpace(search), "找不到 OnMapSearchTextChanged");
        foreach (var needle in new[]
                 {
                     "var keyword = MapSearchBox?.Text?.Trim() ?? string.Empty;",
                     "!name.Contains(keyword, StringComparison.OrdinalIgnoreCase)",
                     "if (_searchMatches.Count >= 8)",
                     "MapSearchCombo.SelectedIndex = 0;",
                     "Localizer.T(\"Map.SearchNoMatch\")",
                 })
        {
            Assert.Contains(needle, search);
        }

        var keyDown = SourceContract.BodyOf(map, "OnMapSearchKeyDown");
        Assert.False(string.IsNullOrWhiteSpace(keyDown), "找不到 OnMapSearchKeyDown");
        Assert.Contains("if (e.Key == Key.Escape)", keyDown);
        Assert.Contains("if (e.Key != Key.Enter || _searchMatches.Count == 0)", keyDown);
        Assert.Contains("ZoomToPin(_searchMatches[index]);", keyDown);

        var zoom = SourceContract.BodyOf(map, "ZoomToPin");
        Assert.False(string.IsNullOrWhiteSpace(zoom), "找不到 ZoomToPin");
        foreach (var needle in new[]
                 {
                     "_zoom = Math.Clamp(2.5, Math.Min(minZoom, 8.0), 8.0);",
                     "_fitToWindow = false;",
                     "ApplyZoom();",
                     "MapScroll.ScrollToHorizontalOffset(cx - MapScroll.ViewportWidth / 2);",
                     "MapScroll.ScrollToVerticalOffset(cy - MapScroll.ViewportHeight / 2);",
                     "UpdateDoorSelectionVisuals();",
                     "ApplyLinkHighlight();",
                     "FlashDoorPin(pin);",
                     "ShowInfoCard(pin, zoneId: null);",
                     "Localizer.T(\"Map.ZoomedTo\")",
                 })
        {
            Assert.Contains(needle, zoom);
        }

        var names = SourceContract.BodyOf(map, "PinDisplayName");
        Assert.False(string.IsNullOrWhiteSpace(names), "找不到 PinDisplayName");
        Assert.Contains("tag.StartsWith(\"door:\", StringComparison.Ordinal)", names);
        Assert.Contains("tag.StartsWith(\"camera:\", StringComparison.Ordinal)", names);
        Assert.Contains("tag.StartsWith(\"io:\", StringComparison.Ordinal)", names);

        var legend = SourceContract.BodyOf(map, "OnMapLegendToggleClicked");
        Assert.False(string.IsNullOrWhiteSpace(legend), "找不到 OnMapLegendToggleClicked");
        Assert.Contains("_legendVisible = !_legendVisible;", legend);
        Assert.Contains("new SettingsRepository(_store).Set(MapLegendVisibleSettingKey, _legendVisible ? \"1\" : \"0\");", legend);
        Assert.Contains("ApplyLegendVisibility();", legend);

        var apply = SourceContract.BodyOf(map, "ApplyLegendVisibility");
        Assert.False(string.IsNullOrWhiteSpace(apply), "找不到 ApplyLegendVisibility");
        Assert.Contains("MapLegendPanel.Visibility = _legendVisible ? Visibility.Visible : Visibility.Collapsed;", apply);

        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        foreach (var key in new[]
                 {
                     "Map.SearchTip", "Map.SearchNoMatch", "Map.ZoomedTo",
                     "Map.LegendTitle", "Map.LegendOn", "Map.LegendOff", "Map.LegendTip",
                     "Map.LegendDoor", "Map.LegendDi", "Map.LegendDo", "Map.LegendCamera", "Map.LegendLink",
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
            Assert.Contains("7,901", doc);
            Assert.Contains("App 1,421", doc);
            Assert.Contains("§448", doc);
        }
        Assert.Contains("### 12.49 地圖搜尋與圖例（§448）", redesign);
        Assert.Contains("| 測試 | .NET **7,903**（App 1,423）＋ vitest **114 檔 779** | §450 |", redesign);
        Assert.Contains("§448 地圖搜尋與圖例", architecture);
        Assert.Contains("## 448. 地圖搜尋與圖例（schema 維持 v94，2027-01-02）", qcv);
        Assert.Contains("地圖搜尋與圖例（§448）", readme);
        Assert.Contains("地圖搜尋與圖例（§448）", changelog);
        Assert.Contains("地圖搜尋與圖例（§448）", remaining);
    }
}
