using System.Text.RegularExpressions;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// Agent 停止時一定要收掉所有錄影機（<c>RecordingWorker</c>）。
/// </summary>
/// <remarks>
/// 現場（2026-12-16）：服務停止後 13 個 ffmpeg 還在跑（parent 是被停掉的服務 PID），
/// 沒有行程在管它們——繼續寫 .tmp、繼續佔磁碟。原因：停止時
/// <c>await Task.Delay(1s, stoppingToken)</c> 擲 OperationCanceledException，
/// 迴圈後面的 <c>_host.Stop()</c> 永遠不會執行。所以 <c>_host.Stop()</c> 必須在 finally 裡。
/// Agent 沒有測試專案，故以原始碼契約釘住（同 <see cref="AgentRetentionContractTests"/>）。
/// </remarks>
public sealed class AgentRecordingStopContractTests
{
    private const string WorkerCode = "src/HeliVMS.Agent/RecordingWorker.cs";

    [Fact]
    public void 服務停止時會在finally呼叫host的Stop收掉錄影機()
    {
        var worker = Read(WorkerCode);

        var finallyBlock = Regex.Match(worker, @"finally\s*\{(?<body>[^{}]*)\}", RegexOptions.Singleline);
        Assert.True(finallyBlock.Success, "RecordingWorker 必須有 finally 區塊收尾");
        Assert.Matches(@"(?m)^\s*_host\.Stop\(\);", finallyBlock.Groups["body"].Value);
    }

    [Fact]
    public void 服務停止的取消例外會被接住而不是讓收尾被跳過()
    {
        var worker = Read(WorkerCode);

        Assert.Contains("catch (OperationCanceledException)", worker);
    }

    private static string Read(string relativePath)
        => File.ReadAllText(Path.Combine(RepoRoot(), relativePath));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HeliVMS.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException("自測試輸出往上找不到 HeliVMS.slnx，無法驗證 Agent 契約。");
    }
}
