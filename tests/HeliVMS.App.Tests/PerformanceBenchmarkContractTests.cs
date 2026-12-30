namespace HeliVMS.App.Tests;

/// <summary>
/// §342 效能基準：確認 benchmarks/HeliVMS.Benchmarks 專案已納入方案、可建置、涵蓋四類基準（Storage 查詢／
/// 錄影段寫入／Media 探測／WebApi 端點），且 docs/PERFORMANCE-BASELINE.md 有對應說明與短 job 指令。
/// </summary>
public sealed class PerformanceBenchmarkContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    private static bool Exists(params string[] parts)
        => File.Exists(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 基準專案已納入方案並具備必要套件與參考()
    {
        var slnx = Read("HeliVMS.slnx");
        Assert.Contains("benchmarks/HeliVMS.Benchmarks/HeliVMS.Benchmarks.csproj", slnx);

        var csproj = Read("benchmarks", "HeliVMS.Benchmarks", "HeliVMS.Benchmarks.csproj");
        Assert.Contains("<OutputType>Exe</OutputType>", csproj);
        Assert.Contains("Include=\"BenchmarkDotNet\"", csproj);
        Assert.Contains("HeliVMS.Storage.csproj", csproj);
        Assert.Contains("HeliVMS.Media.csproj", csproj);
        Assert.Contains("HeliVMS.Recording.csproj", csproj);
        Assert.Contains("HeliVMS.WebApi.csproj", csproj);
        Assert.True(Exists("benchmarks", "HeliVMS.Benchmarks", "packages.lock.json"));
    }

    [Fact]
    public void 基準涵蓋Storage查詢錄影段寫入Media探測與WebApi端點()
    {
        var entry = Read("benchmarks", "HeliVMS.Benchmarks", "Program.cs");
        Assert.Contains("BenchmarkSwitcher.FromAssembly", entry);

        var storage = Read("benchmarks", "HeliVMS.Benchmarks", "StorageQueryBenchmarks.cs");
        Assert.Contains("[Benchmark]", storage);
        Assert.Contains("[ShortRunJob]", storage);
        Assert.Contains("ListLoginRecords_2000Rows", storage);
        Assert.Contains("ListLoginRecords", storage);

        var segment = Read("benchmarks", "HeliVMS.Benchmarks", "RecordingSegmentWriteBenchmarks.cs");
        Assert.Contains("[Benchmark]", segment);
        Assert.Contains("BeginAndCompleteSegment", segment);
        Assert.Contains("BeginSegment", segment);
        Assert.Contains("CompleteSegment", segment);

        var media = Read("benchmarks", "HeliVMS.Benchmarks", "MediaProbeBenchmarks.cs");
        Assert.Contains("[Benchmark]", media);
        Assert.Contains("MediaDurationProbe.Parse", media);
        Assert.Contains("FrameTimestamps.Parse", media);

        var api = Read("benchmarks", "HeliVMS.Benchmarks", "WebApiEndpointBenchmarks.cs");
        Assert.Contains("[Benchmark]", api);
        Assert.Contains("GetAccessModels", api);
        Assert.Contains("/api/access/models", api);
        Assert.Contains("WebApplicationFactory<Program>", api);
    }

    [Fact]
    public void 效能基準涵蓋健康診斷與事件串流()
    {
        var health = Read("benchmarks", "HeliVMS.Benchmarks", "HealthDiagnosticsBenchmarks.cs");
        Assert.Contains("[Benchmark]", health);
        Assert.Contains("SystemHealthDiagnosticsService", health);
        Assert.Contains("GetReport()", health);

        var stream = Read("benchmarks", "HeliVMS.Benchmarks", "AccessEventStreamBenchmarks.cs");
        Assert.Contains("[Benchmark]", stream);
        Assert.Contains("DoorEventRepository", stream);
        Assert.Contains("MaxId", stream);
        Assert.Contains("ListAfterId", stream);

        var api = Read("benchmarks", "HeliVMS.Benchmarks", "WebApiEndpointBenchmarks.cs");
        Assert.Contains("GetHealth", api);
        Assert.Contains("/api/health", api);

        var doc = Read("docs", "PERFORMANCE-BASELINE.md");
        foreach (var needle in new[] { "健康診斷", "事件串流", "/api/health", "/api/access/events/ws" })
        {
            Assert.Contains(needle, doc);
        }
    }

    [Fact]
    public void 效能基準文件存在且涵蓋四類與短job指令()
    {
        var doc = Read("docs", "PERFORMANCE-BASELINE.md");
        foreach (var needle in new[]
                 {
                     "benchmarks/HeliVMS.Benchmarks",
                     "Storage 查詢",
                     "錄影段寫入",
                     "Media 探測",
                     "WebApi 端點",
                     "ShortRunJob",
                     "--filter",
                     "dotnet run -c Release",
                 })
        {
            Assert.Contains(needle, doc);
        }
    }
}
