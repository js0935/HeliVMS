using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §31 解封裝緩衝上限的接線契約：設定中心有下拉（0／50／100／200／500 ms）寫
/// <c>decode.live_max_delay_ms</c>；<c>ChannelSession</c> 建子流與主流解碼器時都讀這個設定，
/// 交給 <c>RtspClient.MaxDelayMs</c>。
/// </summary>
public sealed class LiveBufferDelayContractTests
{
    private const string SettingsXaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string Session = "src/HeliVMS.App/Services/ChannelSession.cs";

    [Fact]
    public void 設定中心可設解封裝緩衝上限()
    {
        var xaml = SourceContract.Read(SettingsXaml);
        foreach (var name in new[] { "LiveMaxDelayLabel", "LiveMaxDelayCombo", "LiveMaxDelayHintText" })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
        }

        Assert.Contains("SelectionChanged=\"OnLiveDecodeLimitChanged\"", xaml);

        var code = SourceContract.Read(SettingsCode);
        Assert.Contains("\"decode.live_max_delay_ms\"", code);

        var reload = SourceContract.BodyOf(code, "ReloadLiveDecodeLimits");
        Assert.Contains("SelectLiveLimitCombo(LiveMaxDelayCombo, _settings.Get(LiveMaxDelayKey));", reload);

        var changed = SourceContract.BodyOf(code, "OnLiveDecodeLimitChanged");
        Assert.Contains("_settings.Set(LiveMaxDelayKey", changed);

        var apply = SourceContract.BodyOf(code, "ApplyI18n");
        Assert.Contains("Settings.LiveMaxDelay", apply);
    }

    [Fact]
    public void 子流與主流解碼器都套用緩衝上限()
    {
        var session = SourceContract.Read(Session);

        Assert.Contains("MaxDelayMs = ReadMaxDelayMs()", session);
        Assert.Equal(2, CountOccurrences(session, "MaxDelayMs = ReadMaxDelayMs()"));

        var reader = SourceContract.BodyOf(session, "ReadMaxDelayMs");
        Assert.Contains("decode.live_max_delay_ms", reader);
        Assert.Contains("&& ms > 0", reader);
    }

    [Fact]
    public void 解封裝緩衝上限三語字串齊備()
    {
        foreach (var key in new[] { "Settings.LiveMaxDelay", "Settings.LiveMaxDelayHint" })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
