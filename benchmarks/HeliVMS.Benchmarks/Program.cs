using BenchmarkDotNet.Running;

namespace HeliVMS.Benchmarks;

/// <summary>效能基準入口（§342）：以 BenchmarkDotNet 執行 benchmarks/ 下的各類基準。</summary>
public static class BenchmarkEntry
{
    public static void Main(string[] args) =>
        BenchmarkSwitcher.FromAssembly(typeof(BenchmarkEntry).Assembly).Run(args);
}
