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

    [Fact]
    public void 基準快速模式與比較腳本齊備()
    {
        var program = Read("benchmarks", "HeliVMS.Benchmarks", "Program.cs");
        Assert.Contains("--quick", program);
        Assert.Contains("NormalizeArgs", program);
        Assert.Contains("--inProcess", program);

        Assert.True(Exists("scripts", "bench-compare.ps1"));
        var script = Read("scripts", "bench-compare.ps1");
        foreach (var needle in new[]
                 {
                     "ThresholdPercent",
                     "UpdateBaseline",
                     "REGRESSION",
                     "WARN",
                     "-report.csv",
                     "$overrides",
                     "exit 1",
                 })
        {
            Assert.Contains(needle, script);
        }

        var doc = Read("docs", "PERFORMANCE-BASELINE.md");
        Assert.Contains("--quick", doc);
        Assert.Contains("scripts/bench-compare.ps1", doc);
        Assert.Contains("benchmarks/results/", doc);
    }

    [Fact]
    public void 效能門檻表涵蓋各基準()
    {
        var doc = Read("docs", "PERFORMANCE-BASELINE.md");
        Assert.Contains("回歸門檻表", doc);
        Assert.Contains("25%", doc);
        Assert.Contains("50%", doc);
        foreach (var key in new[]
                 {
                     "StorageQueryBenchmarks.ListLoginRecords_2000Rows",
                     "RecordingSegmentWriteBenchmarks.BeginAndCompleteSegment",
                     "MediaProbeBenchmarks.ParseDuration",
                     "MediaProbeBenchmarks.ParseFrameTimestamps",
                     "WebApiEndpointBenchmarks.GetAccessModels",
                     "WebApiEndpointBenchmarks.GetHealth",
                     "HealthDiagnosticsBenchmarks.GetReport",
                     "AccessEventStreamBenchmarks.MaxId",
                     "AccessEventStreamBenchmarks.ListAfterId_Idle",
                     "AccessEventStreamBenchmarks.ListAfterId_Backlog100",
                 })
        {
            Assert.Contains(key, doc);
        }
    }

    [Fact]
    public void 效能基準文件記錄371重測基線與門檻校正()
    {
        var doc = Read("docs", "PERFORMANCE-BASELINE.md");
        foreach (var needle in new[]
                 {
                     "§371",
                     "--quick",
                     "OK 10／WARN 0／REGRESSION 0",
                     "4.56 ms",
                     "411.1 µs",
                     "173.0 ns",
                     "1.34 µs",
                     "2.22 ms",
                     "9.63 ms",
                     "1.79 ms",
                     "21.77 µs",
                     "72.93 µs",
                     "560.0 µs",
                     "§371 參考基線",
                 })
        {
            Assert.Contains(needle, doc);
        }

        // 門檻表十項：六項 25%、四項放寬 50%（Media／WebApi）。
        Assert.Equal(6, doc.Split("| 25% |").Length - 1);
        Assert.Equal(4, doc.Split("| 50% |").Length - 1);
    }

    [Fact]
    public void 門檻設定檔取代腳本內放寬清單()
    {
        Assert.True(Exists("benchmarks", "thresholds.json"));
        var thresholds = Read("benchmarks", "thresholds.json");
        foreach (var needle in new[]
                 {
                     "\"defaultPercent\": 25",
                     "\"MediaProbeBenchmarks.ParseDuration\": 50",
                     "\"MediaProbeBenchmarks.ParseFrameTimestamps\": 50",
                     "\"WebApiEndpointBenchmarks.GetAccessModels\": 50",
                     "\"WebApiEndpointBenchmarks.GetHealth\": 50",
                 })
        {
            Assert.Contains(needle, thresholds);
        }

        var script = Read("scripts", "bench-compare.ps1");
        foreach (var needle in new[]
                 {
                     "benchmarks\\thresholds.json",
                     "ThresholdsFile",
                     "ConvertFrom-Json",
                     "defaultPercent",
                     "overrides",
                 })
        {
            Assert.Contains(needle, script);
        }
        // 放寬清單已移到設定檔，腳本內不應再硬編個別基準。
        Assert.DoesNotContain("MediaProbeBenchmarks.ParseDuration", script);
        Assert.DoesNotContain("WebApiEndpointBenchmarks.GetHealth", script);

        var doc = Read("docs", "PERFORMANCE-BASELINE.md");
        Assert.Contains("thresholds.json", doc);
    }
}
