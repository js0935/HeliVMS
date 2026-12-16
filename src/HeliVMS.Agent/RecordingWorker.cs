using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HeliVMS.Agent;

internal sealed class RecordingWorker : BackgroundService
{
    private readonly ILogger<RecordingWorker> _logger;
    private readonly IRecordingHost _host;

    public RecordingWorker(ILogger<RecordingWorker> logger, IRecordingHost host)
    {
        _logger = logger;
        _host = host;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Recording agent starting");

        // 前一次服務被硬砍／逾時終止時留下的 ffmpeg 孤兒：父行程已死、沒有行程收尾，會一直寫 .tmp
        // 佔磁碟（現場 2026-12-16：服務停止後留下 13 個孤兒，重啟後仍與新錄影並行寫檔）。
        // 只清父行程已不存在的；桌面 App 正在錄的 ffmpeg（父行程＝App，還活著）不動。
        OrphanProcessCleanup.KillOrphans("ffmpeg", "ffprobe");

        _host.Start();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _host.Reconcile();
                if (sw.ElapsedMilliseconds > 2000)
                {
                    StopDiag($"reconcile slow {sw.ElapsedMilliseconds}ms");
                }

                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止：停止訊號會讓上面的 Task.Delay 擲取消例外，下面的 finally 才是收尾的地方。
        }
        finally
        {
            // 收尾一定要在 finally：以前寫在迴圈後面，停止時 Task.Delay 一擲 OperationCanceledException
            // 就跳過這裡——服務停了，但所有 ffmpeg 都還活著（沒有行程在管它們、繼續寫 .tmp、繼續佔磁碟）。
            // 現場 2026-12-16：服務停止後留下 13 個孤兒 ffmpeg（parent 是被停掉的服務 PID）。
            var sw = System.Diagnostics.Stopwatch.StartNew();
            StopDiag("recording stop begin");
            _host.Stop();
            StopDiag("recording stop end " + sw.Elapsed.TotalSeconds.ToString("0.0") + "s");
            _logger.LogInformation("Recording agent stopped");
        }
    }

    /// <summary>停止流程的診斷（資料根目錄的 helivms-agent-stop.log）：服務停止過慢時要知道卡在哪一段。</summary>
    private static void StopDiag(string line)
    {
        try
        {
            var root = DataRootLayout.ResolveRoot(v => Environment.GetEnvironmentVariable(v));
            BoundedFileLog.Append(
                Path.Combine(root, "helivms-agent-stop.log"),
                $"{DateTime.UtcNow:O} {line}{Environment.NewLine}",
                64 * 1024);
        }
        catch (Exception)
        {
            // 診斷失敗不影響停止。
        }
    }
}
