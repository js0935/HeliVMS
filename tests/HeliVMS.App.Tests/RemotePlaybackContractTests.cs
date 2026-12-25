using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §30 遠端節點回放的契約：設定中心有三個欄位（開關／節點網址／API 金鑰）寫
/// <c>remote.playback.*</c>；回放視窗在開關打開且網址合法時改用 <c>RemotePlaybackSource</c>，
/// 其餘一律回到本機來源。
/// </summary>
public sealed class RemotePlaybackContractTests
{
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string PlaybackCode = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 設定中心可設遠端節點回放()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        foreach (var name in new[]
                 {
                     "RemotePlaybackSectionTitle", "RemotePlaybackEnabledBox",
                     "RemotePlaybackBaseUrlLabel", "RemotePlaybackBaseUrlBox",
                     "RemotePlaybackApiKeyLabel", "RemotePlaybackApiKeyBox", "RemotePlaybackHintText",
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        var code = SourceContract.Read(SettingsCode);

        var reload = SourceContract.BodyOf(code, "ReloadRemotePlayback");
        Assert.Contains("_suppressRemotePlayback = true;", reload);
        Assert.Contains("RemotePlaybackSettings.EnabledKey", reload);
        Assert.Contains("RemotePlaybackSettings.BaseUrlKey", reload);
        Assert.Contains("RemotePlaybackSettings.ApiKeyKey", reload);

        var changed = SourceContract.BodyOf(code, "OnRemotePlaybackChanged");
        Assert.Contains("_suppressRemotePlayback || !IsLoaded", changed);
        Assert.Contains("RemotePlaybackEnabledBox.IsChecked == true ? \"1\" : \"0\"", changed);
        Assert.Contains("RemotePlaybackSettings.BaseUrlKey", changed);
        Assert.Contains("RemotePlaybackSettings.ApiKeyKey", changed);

        Assert.Contains("ReloadRemotePlayback();", code);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.RemotePlaybackTitle", apply);
        Assert.Contains("Settings.RemotePlaybackHint", apply);
    }

    [Fact]
    public void 回放視窗在開啟遠端節點時改用遠端來源()
    {
        var code = SourceContract.Read(PlaybackCode);
        var source = SourceContract.BodyOf(code, "CreateDefaultSource");

        Assert.Contains("RemotePlaybackSettings.IsActive(enabled, baseUrl)", source);
        Assert.Contains("RemotePlaybackSettings.BaseUriOf(baseUrl) is { } baseUri", source);
        Assert.Contains("new RemotePlaybackSource(", source);
        Assert.Contains("RemotePlaybackSettings.CacheRoot(System.IO.Path.GetTempPath())", source);
        Assert.Contains("RemotePlaybackSettings.ApiKeyKey", source);
        Assert.Contains("return new LocalPlaybackSource(segments);", source);

        var shared = SourceContract.Read("src/HeliVMS.Shared/RemotePlaybackSource.cs");
        Assert.Contains(": IPlaybackSource", shared);
        Assert.Contains("public string Kind => PlaybackSourceKinds.Hls;", shared);
    }

    [Fact]
    public void 回放視窗關閉時釋放遠端來源()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("Closed=\"OnClosed\"", xaml);
        var code = SourceContract.Read(PlaybackCode);
        var closed = SourceContract.BodyOf(code, "OnClosed");
        Assert.Contains("_ownsSource && _source is IDisposable disposable", closed);
        Assert.Contains("disposable.Dispose();", closed);
    }

    [Fact]
    public void 遠端節點回放三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Settings.RemotePlaybackTitle", "Settings.RemotePlaybackEnabled",
                     "Settings.RemotePlaybackBaseUrl", "Settings.RemotePlaybackApiKey",
                     "Settings.RemotePlaybackHint",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }
}
