using BenchmarkDotNet.Running;

namespace HeliVMS.Benchmarks;

/// <summary>
/// 效能基準入口（§342；§351 加 --quick 快速模式）：以 BenchmarkDotNet 執行 benchmarks/ 下的各類基準。
/// <c>--quick</c> 會展開成 in-process 短 job（Warmup 1／Iteration 3／Launch 1），未指定 <c>--filter</c> 時預設跑全部。
/// </summary>
public static class BenchmarkEntry
{
    public static void Main(string[] args) =>
        BenchmarkSwitcher.FromAssembly(typeof(BenchmarkEntry).Assembly).Run(NormalizeArgs(args));

    /// <summary>命令列正規化（§351）：把 <c>--quick</c> 展開成短 job 參數。</summary>
    public static string[] NormalizeArgs(string[] args)
    {
        var list = new List<string>(args);
        var quick = list.Remove("--quick");
        if (quick)
        {
            if (!list.Contains("--filter"))
            {
                list.Add("--filter");
                list.Add("*");
            }

            list.AddRange(["--inProcess", "--warmupCount", "1", "--iterationCount", "3", "--launchCount", "1"]);
        }

        return list.ToArray();
    }
}
