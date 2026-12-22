using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 監看牆桌布的契約：設定中心有路徑欄與選擇／清除鈕、寫 <c>wall.wallpaper</c> 並立刻通知主視窗、
/// 主視窗把它鋪在 <c>MonitorArea</c> 背景（檔案不在或載入失敗退回深色底）。
/// </summary>
public sealed class WallWallpaperContractTests
{
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string Main = "src/HeliVMS.App/MainWindow.xaml.cs";

    [Fact]
    public void 設定中心可選監看牆桌布()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        foreach (var name in new[]
                 {
                     "WallWallpaperLabel", "WallWallpaperBox", "WallWallpaperBrowseButton",
                     "WallWallpaperClearButton", "WallWallpaperHintText",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(SettingsCode);

        var reload = SourceContract.BodyOf(code, "ReloadWallWallpaper");
        Assert.Contains("_suppressWallWallpaper = true;", reload);
        Assert.Contains("WallWallpaper.SettingKey", reload);

        var save = SourceContract.BodyOf(code, "SaveWallWallpaper");
        Assert.Contains("WallWallpaper.SettingKey", save);
        Assert.Contains("NotifyWallWallpaperChanged();", save);

        var changed = SourceContract.BodyOf(code, "OnWallWallpaperChanged");
        Assert.Contains("_suppressWallWallpaper || !IsLoaded", changed);
        Assert.Contains("SaveWallWallpaper();", changed);

        Assert.Contains("ReloadWallWallpaper();", code);
        Assert.Contains("OpenFileDialog", SourceContract.BodyOf(code, "OnWallWallpaperBrowseClicked"));
        Assert.Contains("WallWallpaperBox.Text = string.Empty;", SourceContract.BodyOf(code, "OnWallWallpaperClearClicked"));

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.WallWallpaper", apply);
        Assert.Contains("Settings.WallWallpaperBrowse", apply);
    }

    [Fact]
    public void 主視窗把桌布鋪在監看區背景並在壞掉時退回深色底()
    {
        var main = SourceContract.Read(Main);

        var apply = SourceContract.BodyOf(main, "ApplyWallWallpaper");
        Assert.Contains("WallWallpaper.Resolve(", apply);
        Assert.Contains("WallWallpaper.SettingKey", apply);
        Assert.Contains("MonitorArea.Background = new ImageBrush(bitmap)", apply);
        Assert.Contains("Stretch = Stretch.UniformToFill", apply);
        // 沒設定／載入失敗都要回到原本的深色底，不能留著上一張桌布。
        Assert.Contains("MonitorArea.Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F));", apply);

        Assert.Contains("ApplyWallWallpaper();", main);
    }

    [Fact]
    public void 鏡像牆沿用主牆桌布並可每面覆寫()
    {
        var main = SourceContract.Read(Main);
        var apply = SourceContract.BodyOf(main, "ApplyWallWallpaper");

        // 主視窗套完之後，逐面鏡像牆套桌布：有 wall.wallpaper.<index> 用覆寫，否則沿用主牆。
        Assert.Contains("foreach (var mirror in _mirrors.ToArray())", apply);
        Assert.Contains("mirror.ApplyWallWallpaper(WallWallpaper.Choose(", apply);
        Assert.Contains("settings.Get(WallWallpaper.MirrorKey(mirror.Index))", apply);
        Assert.Contains("mainPath));", apply);

        // 新開的鏡像牆也要立刻套一次（不然要等下次改設定才從深色底變成桌布）。
        Assert.Contains("ApplyWallWallpaper();", main);

        var mirror = SourceContract.Read("src/HeliVMS.App/WallMirrorWindow.xaml.cs");
        var mirrorApply = SourceContract.BodyOf(mirror, "ApplyWallWallpaper");
        Assert.Contains("WallWallpaper.Resolve(path)", mirrorApply);
        Assert.Contains("Background = new ImageBrush(bitmap)", mirrorApply);
        Assert.Contains("Stretch = Stretch.UniformToFill", mirrorApply);
        Assert.Contains("Background = new SolidColorBrush(Color.FromRgb(0x06, 0x09, 0x0F));", mirrorApply);
    }

    [Fact]
    public void 鏡像牆每面桌布可在設定中心設定()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        Assert.Contains("x:Name=\"MirrorWallpaperPanel\"", xaml);

        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("private const int MirrorWallpaperRows = 4;", code);
        Assert.Contains("RebuildMirrorWallpaperRows();", code);

        var rebuild = SourceContract.BodyOf(code, "RebuildMirrorWallpaperRows");
        Assert.Contains("WallWallpaper.MirrorKey(row)", rebuild);
        Assert.Contains("OnMirrorWallpaperChanged(row, box)", rebuild);
        Assert.Contains("Settings.WallWallpaperBrowse", rebuild);
        Assert.Contains("Settings.WallWallpaperClear", rebuild);

        var changed = SourceContract.BodyOf(code, "OnMirrorWallpaperChanged");
        Assert.Contains("_suppressMirrorWallpaper || !IsLoaded", changed);
        Assert.Contains("_settings.Set(HeliVMS.Shared.WallWallpaper.MirrorKey(index)", changed);
        Assert.Contains("NotifyWallWallpaperChanged();", changed);

        var notify = SourceContract.BodyOf(code, "NotifyWallWallpaperChanged");
        Assert.Contains("mw.ApplyWallWallpaper();", notify);

        foreach (var lang in I18n.Languages)
        {
            Assert.NotEqual("Settings.MirrorWallpaperRow", I18n.Get(lang, "Settings.MirrorWallpaperRow"));
        }
    }

    [Fact]
    public void 監看牆桌布三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Settings.WallWallpaper", "Settings.WallWallpaperHint",
                     "Settings.WallWallpaperBrowse", "Settings.WallWallpaperClear",
                     "Settings.WallWallpaperFileFilter",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
