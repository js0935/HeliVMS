using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HeliVMS.Agent;

/// <summary>
/// 保留清理迴圈（M316）。
///
/// Headless Agent 過去只錄不刪——沒有配額汰除、沒有暫存清理、沒有快照汰除、沒有中繼資料
/// 保管期限。以 Windows 服務（無桌面、無 WebApi 主機）模式部署時，錄影檔與警報／事件錄音／
/// 稽核日誌會無上限成長，直到磁碟被寫爆才被發現，而日誌上不會有任何錯誤。
///
/// 此 worker 每小時與桌面（<c>MainWindow</c>）走同一條清理路徑（<see cref="RetentionCoordinator"/>），
/// 設定每圈重讀，切換錄影磁碟後下一圈即改認新根（舊根仍可汰除，見 <c>RetentionService</c>）。
/// 清理失敗只記錄並於下一圈重試，不讓服務因單圈例外而停止錄影。
/// </summary>
internal sealed class RetentionWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly SqliteStore _store;
    private readonly ILogger<RetentionWorker> _logger;

    public RetentionWorker(SqliteStore store, ILogger<RetentionWorker> logger)
    {
        _store = store;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Retention worker starting (interval {Interval})", Interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            // 整輪清理（含小時合併的 remux／ffprobe）在背景執行緒跑：停止訊號一到就放手，
            // 不讓服務停機等一整輪 remux 做完（實測 `sc stop` 要 32–43 秒，超過 SCM／Host 的關機逾時，
            // 行程被硬砍、ffmpeg 變孤兒）。未做完的合併 tmp 由下一輪的合併覆寫或清理接手。
            var sweep = Task.Run(() => RunOnce(DateTime.UtcNow, stoppingToken), CancellationToken.None);
            var cancelled = Task.Delay(Timeout.Infinite, stoppingToken);
            if (await Task.WhenAny(sweep, cancelled).ConfigureAwait(false) != sweep)
            {
                break;
            }

            try
            {
                await sweep.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // 單圈清理失敗（磁碟暫時不可用、權限等）不該讓服務停擺而中斷錄影。
                _logger.LogWarning(ex, "Retention sweep failed; will retry next interval");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Retention worker stopped");
    }

    private void RunOnce(DateTime nowUtc, CancellationToken stoppingToken)
    {
        var dataRoot = DataRootLayout.ResolveRoot(v => Environment.GetEnvironmentVariable(v));

        // 錄影根目錄與桌面、WebApi 共用同一條規則：以設定中心寫進共用資料庫的 recording.root
        // 為準，未設定時才退回環境變數與「避開系統碟」的推導值。設定每圈重讀。
        // stoppingToken 傳下去讓小時合併在服務停止時於每個小時之間停下（否則 sc stop 要等整輪 remux）。
        var sweep = RetentionCoordinator.RunConfigured(_store, dataRoot, nowUtc, stoppingToken);

        if (sweep.AnythingRemoved)
        {
            _logger.LogInformation(
                "Retention sweep: {Segments} segments, {Tmp} tmp, {Snapshots} snapshots, {Alarms} alarms, {Audio} audio, {Audit} audit",
                sweep.DeletedSegments, sweep.PurgedTmp, sweep.SnapshotDeletedFiles,
                sweep.AlarmPurged, sweep.AudioPurged, sweep.AuditPurged);
        }

        // 小時合併失敗：服務模式沒有提示列，log 是唯一看得到的地方。只寫第一個資料夾與原因
        //（同一個小時可能每一輪都失敗，逐筆寫會把 log 洗掉），完整清單在 %TEMP%\helivms-merge.log。
        if (sweep.MergeFailures is { Count: > 0 } mergeFailures)
        {
            _logger.LogWarning(
                "小時合併失敗 {Failed} 個小時；第一個：{Folder} 原因 {Reason}（詳見 %TEMP%\\helivms-merge.log）",
                mergeFailures.Count,
                mergeFailures[0].FolderPath,
                mergeFailures[0].Reason);
        }

        // 磁碟滿策略第一階段（§11.1）：>85% 預警、低於寫入門檻告警。等級改變才寫稽核
        //（與桌面共用入口），並在這裡留下分級的 log 讓維運不必查稽核就看得到。
        var recordingsRoot = RecordingStorage.ResolveConfiguredRoot(
            dataRoot, new SettingsRepository(_store).Get(RecordingStorage.RootSettingKey));
        var level = DiskPressureCoordinator.RunConfigured(_store, recordingsRoot, nowUtc);
        if (level == DiskPressureLevel.Critical)
        {
            _logger.LogError(
                "錄影磁碟可用空間低於寫入門檻（{Root}）：已停止開新錄影，請清理或擴充磁碟。",
                recordingsRoot);
        }
        else if (level == DiskPressureLevel.Warning)
        {
            _logger.LogWarning("錄影磁碟已用超過 85%（{Root}），請預先清理或擴充。", recordingsRoot);
        }

        // 磁碟健康（S.M.A.R.T.）：「碟要壞了」與「碟滿了」是兩件事，處置也不同（換碟 vs 清檔）。
        // 與桌面共用入口、同一組磁碟；等級改變才寫稽核，這裡另外留分級 log 讓維運不必查稽核。
        // 讀不到（非管理員、控制器不外露）一律是未知，不影響錄影。
        try
        {
            var health = DiskHealthCoordinator.RunConfigured(_store, recordingsRoot, nowUtc);
            if (health.Worst == DiskHealthLevel.Failing)
            {
                _logger.LogError(
                    "錄影磁碟預測故障或有待重新配置磁區（{Root}）：請立刻備份並更換硬碟。",
                    recordingsRoot);
            }
            else if (health.Worst == DiskHealthLevel.Warning)
            {
                _logger.LogWarning("錄影磁碟已出現重新配置磁區或溫度偏高（{Root}），請準備更換。", recordingsRoot);
            }
        }
        catch (Exception ex)
        {
            // 健康查詢失敗（WMI 被停用／權限不足）不該讓保留清理停擺。
            _logger.LogDebug(ex, "Disk health check failed; will retry next interval");
        }
    }
}
