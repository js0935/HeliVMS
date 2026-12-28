using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// 語言切換與 ToolTip 重繪（§302）：SetLang → ApplyI18n → ApplyFormatHints 的順序與三語系實際字串，
/// 以及 Web／桌面格式提示字串一致。
/// </summary>
public sealed class SettingsLanguageTooltipContractTests
{
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";
    private const string WebI18n = "src/HeliVMS.Web/i18n.js";
    private const string DesktopI18n = "src/HeliVMS.Storage/I18n.cs";

    [Fact]
    public void 語言切換後重新套用I18n與格式提示()
    {
        var code = SourceContract.Read(Code);
        var onLang = SourceContract.BodyOf(code, "OnLangChanged");
        var setLangAt = onLang.IndexOf("Localizer.SetLang(_settings, tag);", StringComparison.Ordinal);
        var applyAt = onLang.IndexOf("ApplyI18n();", StringComparison.Ordinal);
        Assert.True(setLangAt >= 0, "OnLangChanged 應呼叫 Localizer.SetLang");
        Assert.True(applyAt > setLangAt, "SetLang 後才 ApplyI18n");
        Assert.Contains("ApplyFormatHints();", SourceContract.BodyOf(code, "ApplyI18n"));
        Assert.Contains("I18n.Get(Lang, key)", SourceContract.Read("src/HeliVMS.App/Localizer.cs"));

        var hints = SourceContract.BodyOf(code, "ApplyFormatHints");
        Assert.DoesNotContain("ToolTip = \"", hints);
        Assert.Contains("Localizer.T(\"Settings.FormatUrlHint\")", hints);
        Assert.Contains("Localizer.T(\"Settings.FormatHostHint\")", hints);
        Assert.Contains("Localizer.T(\"Settings.FormatPathHint\")", hints);

        var zhHant = I18n.Get("zh-Hant", "Settings.FormatPathHint");
        var zhHans = I18n.Get("zh-Hans", "Settings.FormatPathHint");
        var en = I18n.Get("en", "Settings.FormatPathHint");
        Assert.Contains("絕對路徑", zhHant);
        Assert.Contains("绝对路径", zhHans);
        Assert.Contains("absolute path", en);
        Assert.NotEqual(zhHant, en);
        Assert.NotEqual(zhHant, zhHans);
        Assert.Contains("http://", I18n.Get("zh-Hant", "Settings.FormatUrlHint"));
        Assert.Contains("http://", I18n.Get("en", "Settings.FormatUrlHint"));
        Assert.Contains("主機", I18n.Get("zh-Hant", "Settings.FormatHostHint"));
        Assert.Contains("host", I18n.Get("en", "Settings.FormatHostHint"));
    }

    [Fact]
    public void Web與桌面格式提示字串一致()
    {
        var web = SourceContract.Read(WebI18n);
        var desktop = SourceContract.Read(DesktopI18n);

        const string zhUrl = "請輸入 http:// 或 https:// 開頭的完整網址";
        const string enUrl = "Enter a full http:// or https:// URL";

        Assert.Contains($"'central.baseUrlHint': '{zhUrl}'", web);
        Assert.Contains($"'central.baseUrlHint': '{enUrl}'", web);
        Assert.Contains($"[\"Settings.FormatUrlHint\"] = \"{zhUrl}\"", desktop);
        Assert.Contains($"[\"Settings.FormatUrlHint\"] = \"{enUrl}\"", desktop);

        Assert.Contains(@"'maintenance.pathHint': '請輸入絕對路徑（例如 C:\\... 或 /...）'", web);
        Assert.Contains(@"'maintenance.pathHint': 'Enter an absolute path (for example C:\\... or /...)'", web);
        Assert.Contains("[\"Settings.FormatPathHint\"] = \"請輸入絕對路徑（例如 C:\\\\... 或 /...）\"", desktop);
        Assert.Contains("[\"Settings.FormatPathHint\"] = \"Enter an absolute path (for example C:\\\\... or /...)\"", desktop);

        // 主機提示只有桌面有；三個語系都要有。
        foreach (var lang in new[] { "zh-Hant", "zh-Hans", "en" })
        {
            Assert.False(string.IsNullOrWhiteSpace(I18n.Get(lang, "Settings.FormatHostHint")));
        }
    }
}
