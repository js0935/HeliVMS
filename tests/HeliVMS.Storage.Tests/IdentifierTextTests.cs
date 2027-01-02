using System.Text.RegularExpressions;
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

    [Fact]
    public void 原始碼裡的設定鍵與稽核詳情鍵名都能逐段翻譯()
    {
        // §470：settings.set 的 detail 是設定鍵（map.links.visible、recording.integrity.batch…），
        // 事件中心「說明」欄會顯示它；每個設定鍵都要能被 IdentifierText 翻譯，新增設定鍵忘了加詞條就紅。
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var keyPattern = new Regex("(?:const string|static readonly string)\\s+\\w*Key\\w*\\s*=\\s*\"([a-z][a-z0-9_.]+)\"");
        var callPattern = new Regex("\\.(?:Get|Set|GetInt|GetBool|GetDouble|GetLong)\\(\\s*\"([a-z][a-z0-9_.]+)\"");
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (var pattern in new[] { keyPattern, callPattern })
            {
                foreach (Match match in pattern.Matches(text))
                {
                    var key = match.Groups[1].Value;
                    if (!seen.Add(key))
                    {
                        continue;
                    }

                    if (!IdentifierText.TryLabel("zh-Hant", key, out _))
                    {
                        missing.Add(key);
                    }
                }
            }
        }

        Assert.True(seen.Count >= 100, $"只掃到 {seen.Count} 個設定鍵，掃描規則可能失效");
        Assert.True(missing.Count == 0, "以下設定鍵翻不出來：" + string.Join("、", missing));
    }
}
