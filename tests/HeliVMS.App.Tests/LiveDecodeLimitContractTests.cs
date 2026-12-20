using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// F6 live 解碼策略設定化的契約：設定中心有兩個上限下拉（寬度／更新率）、載入時回填並抑制回寫、
/// 監看牆讀 <c>decode.live_max_width</c>／<c>decode.live_max_fps</c> 交給 <c>LiveWallBudget</c>。
/// </summary>
public sealed class LiveDecodeLimitContractTests
{
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string Manager = "src/HeliVMS.App/Services/ChannelManager.cs";

    [Fact]
    public void 設定中心可設監看解碼上限()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        foreach (var name in new[]
                 {
                     "LiveMaxWidthLabel", "LiveMaxWidthCombo", "LiveMaxWidthHintText",
                     "LiveMaxFpsLabel", "LiveMaxFpsCombo", "LiveMaxFpsHintText",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("SelectionChanged=\"OnLiveDecodeLimitChanged\"", xaml);

        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("\"decode.live_max_width\"", code);
        Assert.Contains("\"decode.live_max_fps\"", code);

        var reload = SourceContract.BodyOf(code, "ReloadLiveDecodeLimits");
        Assert.Contains("_suppressLiveLimitChanged = true;", reload);
        Assert.Contains("LiveMaxWidthKey", reload);
        Assert.Contains("LiveMaxFpsKey", reload);

        var changed = SourceContract.BodyOf(code, "OnLiveDecodeLimitChanged");
        Assert.Contains("_suppressLiveLimitChanged || !IsLoaded", changed);
        Assert.Contains("_settings.Set(LiveMaxWidthKey", changed);
        Assert.Contains("_settings.Set(LiveMaxFpsKey", changed);

        Assert.Contains("ReloadLiveDecodeLimits();", code);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.LiveMaxWidth", apply);
        Assert.Contains("Settings.LiveMaxFps", apply);
    }

    [Fact]
    public void 監看牆會套用設定好的解碼上限()
    {
        var manager = SourceContract.Read(Manager);

        var policy = SourceContract.BodyOf(manager, "ApplyDisplayPolicyAsync");
        Assert.Contains("LiveWallBudget.For(cellCount, HardwareDecodeEnabled(), LiveDecodeLimit())", policy);

        var limit = SourceContract.BodyOf(manager, "LiveDecodeLimit");
        Assert.Contains("decode.live_max_width", limit);
        Assert.Contains("decode.live_max_fps", limit);
        Assert.Contains("LiveWallBudget.ParseLimit(", limit);
    }

    [Fact]
    public void 監看解碼上限三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Settings.LiveMaxWidth", "Settings.LiveMaxWidthHint",
                     "Settings.LiveMaxFps", "Settings.LiveMaxFpsHint",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
