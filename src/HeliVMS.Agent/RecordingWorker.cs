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
        _host.Start();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                _host.Reconcile();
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
            _host.Stop();
            _logger.LogInformation("Recording agent stopped");
        }
    }
}
