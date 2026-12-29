using BenchmarkDotNet.Attributes;
using HeliVMS.Media;

namespace HeliVMS.Benchmarks;

/// <summary>Media 探測解析基準（§342）：ffprobe 輸出解析與影格時間戳解析（純 CPU，不啟動外部行程）。</summary>
[MemoryDiagnoser]
[ShortRunJob]
public class MediaProbeBenchmarks
{
    private const string DurationOutput = "123.456000\n";

    private const string FramesOutput =
        "frame_time=0.000000\nframe_time=0.033367\nframe_time=0.066733\nframe_time=0.100100\n" +
        "frame_time=0.133467\nframe_time=0.166833\nframe_time=0.200200\nframe_time=0.233567\n" +
        "frame_time=0.266933\nframe_time=0.300300\nframe_time=0.333667\nframe_time=0.367033\n";

    [Benchmark]
    public double? ParseDuration() => MediaDurationProbe.Parse(DurationOutput);

    [Benchmark]
    public int ParseFrameTimestamps() => FrameTimestamps.Parse(FramesOutput).Count;
}
