namespace HeliVMS.App.Tests;

/// <summary>
/// 桌面與服務的孤兒 ffmpeg 清掃契約（2026-12-16 現場：按名字全殺會殺到服務的錄影）。
/// </summary>
public sealed class OrphanProcessCleanupContractTests
{
    [Fact]
    public void 桌面清掃子行程改走只殺孤兒的共用實作()
    {
        var body = SourceContract.BodyOf(SourceContract.Read("src/HeliVMS.App/App.xaml.cs"), "KillOrphanChildren");
        Assert.NotEqual(string.Empty, body);
        Assert.Contains("OrphanProcessCleanup.KillOrphans(", body);
        Assert.DoesNotContain("GetProcessesByName", body);
    }

    [Fact]
    public void Agent啟動時會先清掉前一次留下的孤兒()
    {
        var worker = SourceContract.Read("src/HeliVMS.Agent/RecordingWorker.cs");
        var kill = worker.IndexOf("OrphanProcessCleanup.KillOrphans(", StringComparison.Ordinal);
        var start = worker.IndexOf("_host.Start()", StringComparison.Ordinal);
        Assert.True(kill >= 0, "RecordingWorker 啟動時要呼叫 OrphanProcessCleanup.KillOrphans");
        Assert.True(start > kill, "孤兒清掃要在 _host.Start() 之前");
    }

    /// <summary>孤兒屬 LocalSystem，一般帳號砍不掉：給管理員一支一鍵清除腳本（預設只列出，-Kill 才終止）。</summary>
    [Fact]
    public void 提供管理員清除孤兒ffmpeg的腳本()
    {
        var script = SourceContract.Read("scripts/cleanup-orphan-ffmpeg.ps1");
        Assert.Contains("Where-Object", script);
        // 判斷孤兒的關鍵：父 PID 不在存活清單裡（改成別的屬性就抓不到孤兒）。
        Assert.Contains("ContainsKey([int]$_.ParentProcessId)", script);
        Assert.Contains("-Kill", script);
        Assert.Contains("IsInRole", script);
        Assert.Contains("ffmpeg.exe", script);
        Assert.Contains("ffprobe.exe", script);
    }
}
