using System.Text.RegularExpressions;
using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §126 設定中心左側導覽：13 個頁面各有導覽項目、各有 Content 文字、各有 <c>OnNavChanged</c> 的顯示分支，
/// 而且導覽文字與頁面判斷用的是同一段字串（否則點下去那頁永遠不出來）。
/// </summary>
public sealed class SettingsNavContractTests
{
    private const string Xaml = "src/HeliVMS.App/SettingsWindow.xaml";
    private const string Code = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    private static readonly string[] NavNames =
    [
        "General", "System", "Launch", "Devices", "Map", "Io", "Access",
        "Storage", "Backup", "Rules", "Notify", "Users", "License",
    ];

    [Fact]
    public void 設定中心每個導覽項目都有對應頁面與文字指派()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);
        var navContent = Assignments(code, @"Nav(\w+)\.Content = Localizer\.T\(""(Settings\.[\w]+)""\)");
        var pageShown = Assignments(code, @"Page(\w+)\.Visibility = visible == Localizer\.T\(""(Settings\.[\w]+)""\)");

        foreach (var name in NavNames)
        {
            Assert.Contains($"x:Name=\"Nav{name}\"", xaml);
            Assert.True(navContent.ContainsKey(name), $"Nav{name} 沒有 Content 指派");
            if (name == "Access")
            {
                // §421：側欄「門禁」直接開新版 AccessWindow，沒有 SettingsWindow 的 PageAccess。
                Assert.DoesNotContain("x:Name=\"PageAccess\"", xaml);
                Assert.Contains("if (visible == Localizer.T(\"Settings.NavAccess\"))", SourceContract.BodyOf(code, "OnNavChanged"));
                Assert.Contains("OpenAccessWindow();", SourceContract.BodyOf(code, "OnNavChanged"));
                continue;
            }
            Assert.Contains($"x:Name=\"Page{name}\"", xaml);
            Assert.True(pageShown.ContainsKey(name), $"Page{name} 沒有在 OnNavChanged 裡切換");
        }

        // 導覽文字與頁面判斷必須同字串（三語都要一致），否則點選後該頁不會出現。
        foreach (var name in NavNames)
        {
            if (name == "Access")
            {
                continue;
            }
            foreach (var lang in I18n.Languages)
            {
                Assert.Equal(
                    I18n.Get(lang, navContent[name]),
                    I18n.Get(lang, pageShown[name]));
            }
        }
    }

    [Fact]
    public void 設定中心導覽列沒有漏接的頁面()
    {
        var xaml = SourceContract.Read(Xaml);
        var code = SourceContract.Read(Code);

        var xamlPages = Regex.Matches(xaml, @"x:Name=""(Page\w+)""")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();
        var pageShown = Assignments(code, @"Page(\w+)\.Visibility = visible == Localizer\.T\(""(Settings\.[\w]+)""\)");

        Assert.NotEmpty(xamlPages);
        Assert.DoesNotContain("PageAccess", xamlPages);
        foreach (var page in xamlPages)
        {
            var suffix = page["Page".Length..];
            Assert.True(pageShown.ContainsKey(suffix), $"{page} 沒有在 OnNavChanged 裡出現");
        }

        // XAML 的 Nav* 清單（不含標題與群組標題）＝ NavNames，沒有多也沒有少。
        var xamlNavs = Regex.Matches(xaml, @"x:Name=""Nav(?!Heading|Group)(\w+)""")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(NavNames.OrderBy(n => n, StringComparer.Ordinal).ToList(), xamlNavs);
    }

    [Fact]
    public void 設定中心導覽鍵三語齊備()
    {
        var code = SourceContract.Read(Code);
        var keys = Regex.Matches(code, @"""Settings\.(?:Nav[A-Za-z0-9_]+|SystemTitle)""")
            .Select(m => m.Value.Trim('"'))
            .Distinct()
            .ToList();

        Assert.NotEmpty(keys);
        foreach (var key in keys)
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }
    }

    private static Dictionary<string, string> Assignments(string code, string pattern)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(code, pattern))
        {
            map[m.Groups[1].Value] = m.Groups[2].Value;
        }

        return map;
    }
}
