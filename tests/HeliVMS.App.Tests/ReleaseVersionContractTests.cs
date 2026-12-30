using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §343 發布流程：版本號單一真相來源（Directory.Build.props）、CHANGELOG 版本段落與涵蓋範圍、
/// 發布流程文件與版本標籤腳本的一致性契約。
/// </summary>
public sealed class ReleaseVersionContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    private static bool Exists(params string[] parts)
        => File.Exists(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    private static string Version()
    {
        var props = Read("Directory.Build.props");
        var match = Regex.Match(props, "<Version>\\s*([^<\\s]+)\\s*</Version>");
        Assert.True(match.Success, "Directory.Build.props 找不到 <Version>");
        return match.Groups[1].Value;
    }

    [Fact]
    public void 版本號與CHANGELOG一致且為語意化版本()
    {
        var version = Version();
        Assert.Matches(@"^\d+\.\d+\.\d+$", version);

        var changelog = Read("CHANGELOG.md");
        Assert.StartsWith("# Changelog", changelog);
        Assert.Contains("Keep a Changelog", changelog);
        Assert.Contains("Semantic Versioning", changelog);
        Assert.Contains($"## [{version}]", changelog);
        Assert.Contains("## [Unreleased]", changelog);
    }

    [Fact]
    public void CHANGELOG涵蓋303到352與門禁重設計及效能基準()
    {
        var changelog = Read("CHANGELOG.md");
        foreach (var needle in new[]
                 {
                     "§303",
                     "§329",
                     "§330",
                     "§335",
                     "§336",
                     "§337",
                     "§338",
                     "§339",
                     "§340",
                     "§341",
                     "§342",
                     "§343",
                     "§344",
                     "§347",
                     "§348",
                     "§349",
                     "§350",
                     "§351",
                     "§352",
                     "門禁重設計",
                     "效能基準",
                     "bench-compare.ps1",
                     "效能基準回歸門檻",
                     "pending-hardware",
                     "schema",
                     "v92",
                 })
        {
            Assert.Contains(needle, changelog);
        }
    }

    [Fact]
    public void 發布流程文件與版本標籤腳本齊備()
    {
        Assert.True(Exists("docs", "RELEASE-PROCESS.md"));
        var doc = Read("docs", "RELEASE-PROCESS.md");
        foreach (var needle in new[]
                 {
                     "Directory.Build.props",
                     "Semantic Versioning",
                     "scripts/release-tag.ps1",
                     "vMAJOR.MINOR.PATCH",
                     "CHANGELOG.md",
                     "bench-compare.ps1",
                     "--quick",
                     "-UpdateBaseline",
                     "benchmarks/results",
                     "升級",
                     "回滾",
                     "pending-hardware",
                 })
        {
            Assert.Contains(needle, doc);
        }

        Assert.True(Exists("scripts", "release-tag.ps1"));
        var script = Read("scripts", "release-tag.ps1");
        foreach (var needle in new[]
                 {
                     "Directory.Build.props",
                     "CHANGELOG.md",
                     "git tag -a",
                     "-CreateTag",
                     "release-notes-v",
                 })
        {
            Assert.Contains(needle, script);
        }
    }
}
