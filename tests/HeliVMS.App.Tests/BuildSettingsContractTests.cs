using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// §142 編譯警告棘輪：全 repo 的 <c>Directory.Build.props</c> 必須維持「警告視為錯誤」、
/// 可空性與 .NET 分析器開啟，而且唯一的 <c>NoWarn</c> 是缺 XML 註解的 CS1591。
/// 有人把它們關掉，警告就會靜默長回來；原始碼裡也不准用 <c>#pragma warning disable</c>
/// 或 <c>[SuppressMessage]</c> 壓警告（真要壓，請寫進這裡並說明理由）。
/// </summary>
public sealed class BuildSettingsContractTests
{
    private const string Props = "Directory.Build.props";

    [Fact]
    public void 全repo啟用可空與分析器且警告視為錯誤()
    {
        var props = SourceContract.Read(Props);

        Assert.Matches(@"<TreatWarningsAsErrors>true</TreatWarningsAsErrors>", props);
        Assert.Matches(@"<Nullable>enable</Nullable>", props);
        Assert.Matches(@"<EnableNETAnalyzers>true</EnableNETAnalyzers>", props);
        Assert.Matches(@"<AnalysisLevel>latest</AnalysisLevel>", props);
    }

    [Fact]
    public void 只有缺XML註解的CS1591被抑制()
    {
        var props = SourceContract.Read(Props);
        var noWarn = Regex.Match(props, @"<NoWarn>([^<]*)</NoWarn>");
        Assert.True(noWarn.Success, "Directory.Build.props 找不到 NoWarn");

        var codes = noWarn.Groups[1].Value
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(c => !c.StartsWith("$(", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(["CS1591"], codes);
    }

    [Fact]
    public void 原始碼沒有壓制警告的pragma或SuppressMessage()
    {
        var root = SourceContract.RepoRoot();
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = file.Replace('\\', '/');
            if (relative.Contains("/obj/", StringComparison.Ordinal) || relative.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("#pragma warning disable", StringComparison.Ordinal)
                    || lines[i].Contains("[SuppressMessage", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetRelativePath(root, file).Replace('\\', '/')}:{i + 1} {lines[i].Trim()}");
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            "src/ 出現壓制警告的寫法（要保留請在 BuildSettingsContractTests 說明理由）：\n" + string.Join("\n", offenders));
    }
}
