namespace HeliVMS.App.Tests;

/// <summary>
/// §354 CI 工作流程對應：<c>.github/workflows/ci.yml</c> 與 <c>scripts/verify-all.ps1</c> 步驟對齊
/// （11 個 .NET 測試專案、Web vitest、<c>--quick</c> 基準與 <c>bench-compare.ps1</c>、略過條件）。
/// </summary>
public sealed class CiWorkflowContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void CI工作流程涵蓋11專案vitest與基準步驟()
    {
        var ci = Read(".github", "workflows", "ci.yml");
        foreach (var project in new[]
                 {
                     "tests/HeliVMS.Api.Tests/HeliVMS.Api.Tests.csproj",
                     "tests/HeliVMS.Alarms.Tests/HeliVMS.Alarms.Tests.csproj",
                     "tests/HeliVMS.App.Tests/HeliVMS.App.Tests.csproj",
                     "tests/HeliVMS.Devices.Tests/HeliVMS.Devices.Tests.csproj",
                     "tests/HeliVMS.Licensing.Tests/HeliVMS.Licensing.Tests.csproj",
                     "tests/HeliVMS.Media.Tests/HeliVMS.Media.Tests.csproj",
                     "tests/HeliVMS.Qctek.Tests/HeliVMS.Qctek.Tests.csproj",
                     "tests/HeliVMS.Rtc.Tests/HeliVMS.Rtc.Tests.csproj",
                     "tests/HeliVMS.Recording.Tests/HeliVMS.Recording.Tests.csproj",
                     "tests/HeliVMS.Shared.Tests/HeliVMS.Shared.Tests.csproj",
                     "tests/HeliVMS.Storage.Tests/HeliVMS.Storage.Tests.csproj",
                 })
        {
            Assert.Contains(project, ci);
        }

        foreach (var needle in new[]
                 {
                     "npm ci",
                     "npm test",
                     "--locked-mode",
                     "dotnet build HeliVMS.slnx -c Release",
                     "--quick",
                     "bench-compare.ps1",
                     "-SkipBenchmarks",
                     "skip_benchmarks",
                     "SKIP_BENCHMARKS",
                 })
        {
            Assert.Contains(needle, ci);
        }
    }

    [Fact]
    public void CI工作流程與發布流程文件一致()
    {
        var doc = Read("docs", "RELEASE-PROCESS.md");
        foreach (var needle in new[]
                 {
                     ".github/workflows/ci.yml",
                     "--quick",
                     "bench-compare.ps1",
                     "skip_benchmarks",
                     "-SkipBenchmarks",
                 })
        {
            Assert.Contains(needle, doc);
        }

        var readme = Read("README.md");
        Assert.Contains(".github/workflows/ci.yml", readme);
    }
}
