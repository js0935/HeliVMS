using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §32 回放方向鍵步進的接線契約：<c>PlaybackWindow</c> 方向鍵步進讀
/// <c>playback.step_seconds</c>（Ctrl／Shift 固定 60／600）；設定中心有下拉寫同一個鍵。
/// </summary>
public sealed class PlaybackSeekStepContractTests
{
    private const string PlaybackCode = "src/HeliVMS.App/PlaybackWindow.xaml.cs";
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void 回放方向鍵步進依設定切換且Ctrl與Shift固定()
    {
        var code = SourceContract.Read(PlaybackCode);
        var keys = SourceContract.BodyOf(code, "OnPreviewKeyDown");

        Assert.Contains("PlaybackSeekSteps.Resolve(new SettingsRepository(_store).Get(PlaybackSeekSteps.SettingKey))", keys);
        Assert.Contains("SeekBy(ctrl ? -PlaybackSeekSteps.CtrlSeconds : shift ? -PlaybackSeekSteps.ShiftSeconds : -step)", keys);
        Assert.Contains("SeekBy(ctrl ? PlaybackSeekSteps.CtrlSeconds : shift ? PlaybackSeekSteps.ShiftSeconds : step)", keys);
        Assert.DoesNotContain("SeekBy(ctrl ? -60", keys);
    }

    [Fact]
    public void 設定中心可設回放方向鍵步進()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        foreach (var name in new[] { "PlaybackStepSectionTitle", "PlaybackStepLabel", "PlaybackStepCombo", "PlaybackStepHintText" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("SelectionChanged=\"OnPlaybackStepChanged\"", xaml);

        var code = SourceContract.Read(SettingsCode);

        var reload = SourceContract.BodyOf(code, "ReloadPlaybackStep");
        Assert.Contains("_suppressPlaybackStep = true;", reload);
        Assert.Contains("PlaybackSeekSteps.SettingKey", reload);
        Assert.Contains("PlaybackSeekSteps.Resolve(", reload);

        var changed = SourceContract.BodyOf(code, "OnPlaybackStepChanged");
        Assert.Contains("_suppressPlaybackStep || !IsLoaded", changed);
        Assert.Contains("_settings.Set(HeliVMS.Shared.PlaybackSeekSteps.SettingKey, tag);", changed);

        Assert.Contains("ReloadPlaybackStep();", code);
        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.PlaybackStepTitle", apply);
        Assert.Contains("Settings.PlaybackStepHint", apply);
    }

    [Fact]
    public void 回放步進三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Settings.PlaybackStepTitle", "Settings.PlaybackStep", "Settings.PlaybackStepHint",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
