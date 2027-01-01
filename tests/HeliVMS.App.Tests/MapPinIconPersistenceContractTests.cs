namespace HeliVMS.App.Tests;

/// <summary>
/// §430 地圖事件刷新後圖釘仍顯示 EMap 圖示：原本 RefreshEventColors 每 15 秒把攝影機與 IO 圖釘的
/// Fill 換成純色色塊（攝影機符號變成綠色圓點），改成只換圖示變體（警報／正常）與外框顏色。
/// </summary>
public sealed class MapPinIconPersistenceContractTests
{
    [Fact]
    public void 地圖事件刷新後攝影機與IO圖釘仍顯示圖示而不是純色色塊()
    {
        var map = SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs");

        var refresh = SourceContract.BodyOf(map, "RefreshEventColors");
        Assert.False(string.IsNullOrWhiteSpace(refresh), "找不到 RefreshEventColors");
        foreach (var needle in new[]
                 {
                     "var icon = MapPinIcons.Brush(pin.Type == \"camera\"",
                     "(active ? \"camera_alarm\" : \"camera_normal\")",
                     "string.Equals(pin.IoKind, \"do\", StringComparison.OrdinalIgnoreCase) ? \"do_normal\" : \"di_normal\"",
                     "pin.Shape.Fill = icon ?? new SolidColorBrush(color);",
                     "pin.Shape.Stroke = new SolidColorBrush(active ? ColorOrange : Colors.White);",
                     "pin.Shape.StrokeThickness = active ? 3 : 2;",
                 })
        {
            Assert.Contains(needle, refresh);
        }
        Assert.DoesNotContain("pin.Shape.Fill = new SolidColorBrush(color);", refresh);

        var flash = SourceContract.BodyOf(map, "OnFlashTick");
        Assert.False(string.IsNullOrWhiteSpace(flash), "找不到 OnFlashTick");
        Assert.Contains("_flashPin.Shape.Stroke = new SolidColorBrush(_flashOn ? Colors.White : ColorOrange);", flash);
        Assert.DoesNotContain("_flashPin.Shape.Fill = new SolidColorBrush(", flash);

        Assert.Contains("string? IoKind = null);", map);
        Assert.Contains("return new PinView(root, box, \"io\", cameraId, d.X, d.Y, IoKind: ioKind);", map);
        Assert.Contains("var ioKind = d.DeviceType?.ToLowerInvariant() ?? \"di\";", map);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,819", doc);
            Assert.Contains("App 1,410", doc);
            Assert.Contains("§430", doc);
        }
        Assert.Contains("### 12.31 地圖事件刷新後圖釘維持 EMap 圖示（§430）", redesign);
        Assert.Contains("| 測試 | .NET **7,824**（App 1,415）＋ vitest **114 檔 779** | §438 |", redesign);
        Assert.Contains("§430 地圖事件刷新後圖釘維持 EMap 圖示", architecture);
        Assert.Contains("## 430. 地圖事件刷新後圖釘維持 EMap 圖示（schema 維持 v92，2027-01-02）", qcv);
        Assert.Contains("地圖事件刷新後圖釘維持 EMap 圖示（§430）", readme);
        Assert.Contains("地圖事件刷新後圖釘維持 EMap 圖示（§430）", changelog);
        Assert.Contains("地圖事件刷新後圖釘維持 EMap 圖示（§430）", remaining);
    }
}
