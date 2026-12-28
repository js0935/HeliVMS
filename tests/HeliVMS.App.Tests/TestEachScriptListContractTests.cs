using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 守門 <c>scripts/test-each.py</c> 的預設測試清單。
///
/// 這個腳本是本機逐一跑所有測試專案的入口；它曾經仍列著已刪除的
/// <c>HeliVMS.ExportVerify.Tests</c> 與 <c>HeliVMS.LicenseProducer.Tests</c>，
/// 每次執行都印「no csproj, skipped」讓人誤以為那兩個專案還在、只是本機缺檔。
/// 清單必須與 <c>HeliVMS.slnx</c> 宣告的測試專案一致，否則新專案會被默默漏跑、
/// 已刪專案會繼續留下假訊號。
/// </summary>
public sealed class TestEachScriptListContractTests
{
    [Fact]
    public void 逐專案測試清單與解決方案的測試專案一致()
    {
        var script = SourceContract.Read("scripts/test-each.py");
        var defaultBlock = Regex.Match(
            script,
            @"DEFAULT_PROJECTS\s*=\s*\[(.*?)\]",
            RegexOptions.Singleline);
        Assert.True(defaultBlock.Success, "scripts/test-each.py 找不到 DEFAULT_PROJECTS 清單。");

        var listed = Regex.Matches(defaultBlock.Groups[1].Value, "\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var slnx = SourceContract.Read("HeliVMS.slnx");
        var declared = Regex.Matches(slnx, @"Path\s*=\s*""tests/([^/""]+)/[^""]+\.csproj""")
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var stale = listed.Except(declared).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var missing = declared.Except(listed).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.True(
            stale.Count == 0 && missing.Count == 0,
            $"scripts/test-each.py 的 DEFAULT_PROJECTS 與 HeliVMS.slnx 不一致："
            + $"多列了 [{string.Join("、", stale)}]；漏列了 [{string.Join("、", missing)}]。");

        var root = SourceContract.RepoRoot();
        var absent = listed
            .Where(name => !File.Exists(Path.Combine(root, "tests", name, $"{name}.csproj")))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            absent.Count == 0,
            $"scripts/test-each.py 列出的測試專案在磁碟上沒有 csproj：[{string.Join("、", absent)}]。");
    }

    [Fact]
    public void 批次測試腳本納入HeliVMS_App_Release建置檢查()
    {
        var script = SourceContract.Read("scripts/test-each.py");
        Assert.Contains("HeliVMS.App", script);
        Assert.Contains("\"dotnet\", \"build\"", script);
        Assert.Contains("\"-c\", \"Release\"", script);
        Assert.Contains("HeliVMS.App (Release build check)", script);
    }
}
