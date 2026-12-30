namespace HeliVMS.App.Tests;

/// <summary>
/// §353 一鍵驗證腳本：確認 <c>scripts/verify-all.ps1</c> 涵蓋 11 個 .NET 測試專案、Web vitest、
/// 效能基準（<c>--quick</c>）與門檻比較，且發布流程與 README 有記載。
/// </summary>
public sealed class VerifyAllScriptContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    private static bool Exists(params string[] parts)
        => File.Exists(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 驗證腳本涵蓋11專案測試vitest與基準比較()
    {
        Assert.True(Exists("scripts", "verify-all.ps1"));
        var script = Read("scripts", "verify-all.ps1");

        foreach (var name in new[]
                 {
                     "HeliVMS.Alarms.Tests",
                     "HeliVMS.Api.Tests",
                     "HeliVMS.App.Tests",
                     "HeliVMS.Devices.Tests",
                     "HeliVMS.Licensing.Tests",
                     "HeliVMS.Media.Tests",
                     "HeliVMS.Qctek.Tests",
                     "HeliVMS.Recording.Tests",
                     "HeliVMS.Rtc.Tests",
                     "HeliVMS.Shared.Tests",
                     "HeliVMS.Storage.Tests",
                 })
        {
            Assert.Contains(name, script);
        }

        foreach (var needle in new[]
                 {
                     "dotnet test",
                     "npm test -- --run",
                     "--quick",
                     "bench-compare.ps1",
                     "-UpdateBaseline",
                     "SkipBenchmarks",
                     "ThresholdPercent",
                     "$LASTEXITCODE",
                     "exit 1",
                 })
        {
            Assert.Contains(needle, script);
        }
    }

    [Fact]
    public void 發布流程與README記載驗證腳本()
    {
        var release = Read("docs", "RELEASE-PROCESS.md");
        foreach (var needle in new[] { "scripts/verify-all.ps1", "-SkipBenchmarks", "--quick", "bench-compare.ps1" })
        {
            Assert.Contains(needle, release);
        }

        var readme = Read("README.md");
        Assert.Contains("scripts/verify-all.ps1", readme);
    }
}
