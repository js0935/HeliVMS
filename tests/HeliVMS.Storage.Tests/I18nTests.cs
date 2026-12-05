namespace HeliVMS.Storage.Tests;

/// <summary>M57（§14.7 P1 多國語言）：字串表、fallback 與 ui.lang 持久化。</summary>
public class I18nTests : IDisposable
{
    private readonly string _dbPath;
    private SqliteStore _store;

    public I18nTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-i18n-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        _store.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    [Fact]
    public void Normalize_UnknownOrBlank_FallsBackToTraditionalChinese()
    {
        Assert.Equal(I18n.DefaultLang, I18n.Normalize(null));
        Assert.Equal(I18n.DefaultLang, I18n.Normalize(""));
        Assert.Equal(I18n.DefaultLang, I18n.Normalize("fr"));
        Assert.Equal(I18n.DefaultLang, I18n.Normalize("zh"));
    }

    [Fact]
    public void Get_TraditionalChinese_ReturnsBrandTitle()
    {
        Assert.Equal("HeliVMS 監控中心", I18n.Get("zh-Hant", "Brand.Title"));
        Assert.Contains("設定中心", I18n.Get("zh-Hant", "Settings.Title"));
    }

    [Fact]
    public void Get_English_ReturnsLocalizedValue()
    {
        Assert.Equal("HeliVMS Surveillance Center", I18n.Get("en", "Brand.Title"));
        Assert.Equal("Refresh", I18n.Get("en", "EventCenter.Refresh"));
        Assert.Equal("Export CSV", I18n.Get("en", "EventCenter.ExportCsv"));
    }

    [Fact]
    public void Get_Simplified_ReturnsSimplifiedValue()
    {
        Assert.Equal("HeliVMS 监控中心", I18n.Get("zh-Hans", "Brand.Title"));
        Assert.Equal("刷新", I18n.Get("zh-Hans", "EventCenter.Refresh"));
        Assert.NotEqual(
            I18n.Get("zh-Hant", "EventCenter.Apply"),
            I18n.Get("zh-Hans", "EventCenter.Apply"));
    }

    [Fact]
    public void Get_MissingKey_ReturnsKeyItself()
    {
        Assert.Equal("Brand.MissingKey", I18n.Get("en", "Brand.MissingKey"));
        Assert.Equal("Nope", I18n.Get("zh-Hant", "Nope"));
    }

    [Fact]
    public void ForLang_EveryLanguageCoversTraditionalKeys()
    {
        var baseKeys = new HashSet<string>(I18n.ForLang("zh-Hant").Keys);
        foreach (var lang in I18n.Languages)
        {
            var langKeys = new HashSet<string>(I18n.ForLang(lang).Keys);
            Assert.Superset(baseKeys, langKeys);
        }
    }

    // ── 語言塊放反的守門 ──────────────────────────────────────────────────
    // 2026-12-05 事故：33 個 MapEditor.* 鍵新增時把英文值放進 zhHant、繁中值放進 en，
    // 只有 zhHans 是對的。WpfI18n 契約只檢查「鍵存在於三個語言」，所以 CI 全綠，
    // 症狀是操作員回報「整個地圖編輯器都是英文」。下面兩條讓放反在建置時就紅。

    /// <summary>中文特徵：表意文字或 CJK 標點（「」。、）。全形 ＋／（）：不算——英文按鈕也用「＋Add rule」。</summary>
    private static bool LooksChinese(string value) => value.Any(c =>
        c is >= '\u4E00' and <= '\u9FFF' or >= '\u3000' and <= '\u303F');

    /// <summary>語言選單的語言名永遠用該語言自己的文字書寫（en 也顯示「繁體中文」），屬刻意例外。</summary>
    private static readonly HashSet<string> LanguageNameKeys = new()
    {
        "Settings.LangZhHans",
        "Settings.LangZhHant",
        "Settings.LangEn",
    };

    [Fact]
    public void 英文語系的字串不會包含中文字()
    {
        var wrong = I18n.ForLang("en")
            .Where(kv => LooksChinese(kv.Value) && !LanguageNameKeys.Contains(kv.Key))
            .Select(kv => $"{kv.Key} = {kv.Value}")
            .ToList();
        Assert.Empty(wrong);
    }

    [Fact]
    public void 繁中與英文同值而簡中不同時視為語言塊放反()
    {
        var hant = I18n.ForLang("zh-Hant");
        var hans = I18n.ForLang("zh-Hans");
        var en = I18n.ForLang("en");

        // 合法同值的是 DI／SMTP 這類技術名詞——三個語言全都一樣；
        // 「繁中跟英文一樣、簡中卻不一樣」只會發生在其中一塊被放錯時。
        var wrong = hant
            .Where(kv => !LanguageNameKeys.Contains(kv.Key)
                         && en.TryGetValue(kv.Key, out var enVal) && enVal == kv.Value
                         && hans.TryGetValue(kv.Key, out var hansVal) && hansVal != kv.Value)
            .Select(kv => kv.Key)
            .ToList();
        Assert.Empty(wrong);
    }

    [Fact]
    public void UiLang_PersistsViaSettingsRepository()
    {
        var settings = new SettingsRepository(_store);
        Assert.Equal(I18n.DefaultLang, I18n.Load(settings));
        settings.Set(I18n.SettingKey, "en");
        Assert.Equal("en", I18n.Load(settings));
        settings.Set(I18n.SettingKey, "zh-Hans");
        Assert.Equal("zh-Hans", I18n.Load(settings));
    }
}