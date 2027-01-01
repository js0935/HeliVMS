namespace HeliVMS.App.Tests;

/// <summary>
/// 地圖編輯器的旋轉圖示按鈕（§418）：選取圖釘後按一下順時針旋轉 45 度，
/// 角度寫回 map_devices 並把圖釘圖示一起轉過去；連續按不必重新選取。
/// </summary>
public sealed class MapPinRotateContractTests
{
    private const string EditorXaml = "src/HeliVMS.App/MapEditorWindow.xaml";
    private const string EditorCode = "src/HeliVMS.App/MapEditorWindow.xaml.cs";
    private const string I18nPath = "src/HeliVMS.Storage/I18n.cs";

    [Fact]
    public void 地圖編輯器有旋轉圖示按鈕且每按一次順時針旋轉四十五度()
    {
        var xaml = SourceContract.Read(EditorXaml);
        foreach (var needle in new[]
                 {
                     "x:Name=\"MapRotatePinButton\"",
                     "AutomationProperties.AutomationId=\"MapRotatePinButton\"",
                     "Click=\"OnMapRotatePinClicked\"",
                     "Content=\"↻\"",
                 })
        {
            Assert.Contains(needle, xaml);
        }

        var code = SourceContract.Read(EditorCode);
        Assert.Contains("Localizer.T(\"MapEditor.Rotate45\")", SourceContract.BodyOf(code, "ApplyI18n"));

        var dots = SourceContract.BodyOf(code, "CreateMapPinDots");
        Assert.Contains("RenderTransformOrigin = new Point(0.5, 0.5)", dots);
        Assert.Contains("RenderTransform = new RotateTransform(p.Angle)", dots);

        var rotate = SourceContract.BodyOf(code, "OnMapRotatePinClicked");
        Assert.False(string.IsNullOrWhiteSpace(rotate), "找不到 OnMapRotatePinClicked 的實作");
        Assert.Contains("angle + 45", rotate);
        Assert.Contains("MapGeometry.NormalizeAngle(", rotate);
        Assert.Contains("UpdateDeviceGeometry(row.Id, rotated, fovDeg, fovDepth)", rotate);
        Assert.Contains("ReloadMapPins();", rotate);
        Assert.Contains("SelectPinRow(row.Id)", rotate);
        Assert.Contains("Settings.SelectPinFirst", rotate);
        Assert.Contains("MapGeometry.Bearing(rotated)", rotate);

        var select = SourceContract.BodyOf(code, "SelectPinRow");
        Assert.Contains("MapPinList.SelectedItem = match;", select);

        var i18n = SourceContract.Read(I18nPath);
        Assert.Equal(3, i18n.Split("\"MapEditor.Rotate45\"").Length - 1);
        Assert.Contains("\"順時針旋轉 45 度\"", i18n);
        Assert.Contains("\"顺时针旋转 45 度\"", i18n);
        Assert.Contains("\"Rotate 45 degrees clockwise\"", i18n);

        var redesign = SourceContract.Read("docs/ACCESS-REDESIGN.md");
        var architecture = SourceContract.Read("docs/ARCHITECTURE.md");
        var readme = SourceContract.Read("README.md");
        var changelog = SourceContract.Read("CHANGELOG.md");
        var qcv = SourceContract.Read("docs/QCV8001-BEHAVIOUR-SPEC.md");
        var remaining = SourceContract.Read("docs/REMAINING-WORK.md");
        foreach (var doc in new[] { redesign, architecture, readme, changelog, qcv, remaining })
        {
            Assert.Contains("7,809", doc);
            Assert.Contains("App 1,400", doc);
            Assert.Contains("§418", doc);
        }
        Assert.Contains("### 12.19 地圖編輯器旋轉圖示按鈕（§418）", redesign);
        Assert.Contains("| 測試 | .NET **7,919**（App 1,423）＋ vitest **115 檔 783** | §458 |", redesign);
        Assert.Contains("§418 地圖編輯器旋轉圖示按鈕", architecture);
        Assert.Contains("## 418. 地圖編輯器旋轉圖示按鈕（schema 維持 v92，2027-01-01）", qcv);
        Assert.Contains("地圖編輯器旋轉圖示按鈕（§418）", readme);
        Assert.Contains("地圖編輯器旋轉圖示按鈕（§418）", changelog);
        Assert.Contains("地圖編輯器旋轉圖示按鈕（§418）", remaining);
    }
}
