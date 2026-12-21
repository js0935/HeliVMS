namespace HeliVMS.Recording.Tests;

/// <summary>
/// 即時監看延遲量測腳本（<c>scripts/measure-live-latency.ps1</c>，LIVEVIEW §3.5）的契約：
/// 它要跟 <c>RtspClient</c> 用同一組參數、讀 <c>-progress pipe:2</c> 的 out_time_us、
/// 而且不能再用同步 ReadLine 卡住（PS 5.1 沒有 ArgumentList／Kill(bool) 這兩個坑）。
/// </summary>
public sealed class LiveLatencyScriptContractTests
{
    private const string Script = "scripts/measure-live-latency.ps1";

    private static string Read()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HeliVMS.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, Script));
    }

    [Fact]
    public void 延遲量測腳本與即時解碼用同一組參數並讀進度輸出()
    {
        var text = Read();

        Assert.Contains("-rtsp_transport", text);
        Assert.Contains("'-use_wallclock_as_timestamps', '1'", text);
        Assert.Contains("-progress", text);
        Assert.Contains("pipe:2", text);
        Assert.Contains("out_time_us", text);
        Assert.Contains("helivms-live-latency.txt", text);
    }

    [Fact]
    public void 延遲量測腳本有三個緩衝變體且避開PowerShell5的坑()
    {
        var text = Read();

        foreach (var variant in new[] { "'default'", "'max_delay'", "'nobuffer'" })
        {
            Assert.Contains(variant, text);
        }

        // Windows PowerShell 5.1（.NET Framework）：沒有 ArgumentList，只有 Arguments 字串；
        // 沒有 Kill(bool)，只有 Kill()；同步 ReadLine 會在 ffmpeg 不吐字時卡死。
        Assert.Contains("$psi.Arguments", text);
        Assert.DoesNotContain("$psi.ArgumentList", text);
        Assert.Contains("ReadLineAsync", text);
        Assert.DoesNotContain("$proc.Kill($true)", text);
    }
}
