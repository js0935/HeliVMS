using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §469 識別碼在地化：稽核動作代碼（<c>recording.start</c>…）與設定鍵（<c>ntp.request_utc</c>…）
/// 逐段翻成看得懂的語言；認不得的整串原樣回傳（不翻半套）。
/// </summary>
public sealed class IdentifierTextTests
{
    [Fact]
    public void 稽核動作代碼與設定鍵會逐段翻成在地化文字()
    {
        Assert.Equal("錄影開始", IdentifierText.Label("zh-Hant", "recording.start"));
        Assert.Equal("設定變更", IdentifierText.Label("zh-Hant", "settings.set"));
        Assert.Equal("門禁卡片到期檢查", IdentifierText.Label("zh-Hant", "access.card.expiry_check"));
        Assert.Equal("登入失敗", IdentifierText.Label("zh-Hant", "login.fail"));
        Assert.Equal("NTP請求UTC", IdentifierText.Label("zh-Hant", "ntp.request_utc"));
        Assert.Equal("门禁卡片到期检查", IdentifierText.Label("zh-Hans", "access.card.expiry_check"));
        Assert.Equal("Recording Start", IdentifierText.Label("en", "recording.start"));
        Assert.Equal("Access Card Expiry Check", IdentifierText.Label("en", "access.card.expiry_check"));

        // 駝峰鍵名（warnDays）與詳情鍵名（source／mode）也拆得開。
        Assert.True(IdentifierText.TryTokenLabel("zh-Hant", "warnDays", out var warnDays));
        Assert.Equal("提醒天", warnDays);
        Assert.True(IdentifierText.TryTokenLabel("zh-Hant", "source", out var source));
        Assert.Equal("來源", source);
    }

    [Fact]
    public void 認不得的識別碼整串原樣回傳()
    {
        Assert.Equal("something.weird", IdentifierText.Label("zh-Hant", "something.weird"));
        Assert.False(IdentifierText.TryLabel("zh-Hant", "something.weird", out _));
        Assert.False(IdentifierText.TryLabel("zh-Hant", "recording.something", out _));
        Assert.False(IdentifierText.TryTokenLabel("zh-Hant", "something", out _));
        Assert.Equal("something", IdentifierText.Label("zh-Hant", "something"));
        Assert.Equal(string.Empty, IdentifierText.Label("zh-Hant", null));
    }
}
