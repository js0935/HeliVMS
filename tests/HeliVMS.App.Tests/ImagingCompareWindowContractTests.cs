using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §50 影像調整前後對照視窗：before／after 左右並排、圖片 OnLoad＋Freeze、載入失敗只改標籤；
/// 設備工具列套用成功自動開啟、之後可用「前後對照」鈕重開、沒有兩張快照時鈕不可按。
/// </summary>
public sealed class ImagingCompareWindowContractTests
{
    private const string WindowXaml = "src/HeliVMS.App/ImagingCompareWindow.xaml";
    private const string WindowCode = "src/HeliVMS.App/ImagingCompareWindow.xaml.cs";
    private const string ToolsXaml = "src/HeliVMS.App/DeviceToolsWindow.xaml";
    private const string ToolsCode = "src/HeliVMS.App/DeviceToolsWindow.xaml.cs";

    [Fact]
    public void 對照視窗左右並排並安全載入圖片()
    {
        var xaml = SourceContract.Read(WindowXaml);
        foreach (var name in new[] { "HeaderText", "BeforeLabel", "AfterLabel", "BeforeImage", "AfterImage", "CloseButton" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(WindowCode);
        Assert.Contains("public ImagingCompareWindow(string beforePath, string afterPath)", code);
        Assert.Contains("bitmap.CacheOption = BitmapCacheOption.OnLoad;", code);
        Assert.Contains("bitmap.Freeze();", code);
        Assert.Contains("Localizer.T(\"ImagingCompare.LoadFailed\")", code);
        Assert.Contains("Localizer.T(\"ImagingCompare.Before\")", code);
        Assert.Contains("Localizer.T(\"ImagingCompare.After\")", code);
        Assert.Contains("=> Close();", code);
    }

    [Fact]
    public void 套用成功自動開對照且可由按鈕重開()
    {
        var xaml = SourceContract.Read(ToolsXaml);
        Assert.Contains("x:Name=\"ImagingCompareButton\"", xaml);
        Assert.Contains("Click=\"OnImagingCompareClicked\"", xaml);
        Assert.Contains("IsEnabled=\"False\"", xaml);

        var code = SourceContract.Read(ToolsCode);
        Assert.Contains("private string? _compareBefore;", code);
        Assert.Contains("private string? _compareAfter;", code);

        var apply = SourceContract.BodyOf(code, "OnImagingApplyClicked");
        Assert.Contains("_compareBefore = beforeShot;", apply);
        Assert.Contains("_compareAfter = afterShot;", apply);
        Assert.Contains("ShowImagingCompare();", apply);

        var show = SourceContract.BodyOf(code, "ShowImagingCompare");
        Assert.Contains("new ImagingCompareWindow(_compareBefore, _compareAfter) { Owner = this }", show);
        Assert.Contains("window.Show();", show);

        var setEnabled = SourceContract.BodyOf(code, "SetCommandsEnabled");
        Assert.Contains("ImagingCompareButton.IsEnabled = enabled && _compareBefore is not null && _compareAfter is not null;", setEnabled);

        var i18n = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("DeviceTools.ImagingCompareButton", i18n);
        Assert.Contains("DeviceTools.ImagingCompareButtonTip", i18n);
    }

    [Fact]
    public void 對照視窗三語字串齊備()
    {
        foreach (var key in new[]
        {
            "DeviceTools.ImagingCompareButton", "DeviceTools.ImagingCompareButtonTip",
            "ImagingCompare.Title", "ImagingCompare.Before", "ImagingCompare.After", "ImagingCompare.LoadFailed",
        })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
