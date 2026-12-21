using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HeliVMS.Agent;

public class Program
{
    public static void Main(string[] args)
    {
        var host = Host.CreateDefaultBuilder(args)
            .UseWindowsService()
            .ConfigureServices((ctx, services) =>
            {
                var db = DataRootLayout.ResolveDatabasePath(v => Environment.GetEnvironmentVariable(v));
                var dataRoot = DataRootLayout.ResolveRoot(v => Environment.GetEnvironmentVariable(v));
                // 錄影根目錄與桌面、WebApi 共用同一條規則（見 RecordingStorage）：以設定中心寫進共用
                // 資料庫的 recording.root 為準，未設定時才退回環境變數與「避開系統碟」的推導值。
                // 服務於啟動時讀一次；桌面切換磁碟後，服務下次啟動就會跟著切換。
                services.AddSingleton(sp => new SqliteStore(db));
                // 錄影單一擁有者仲裁（M321，§11.1 進程分離）：服務為優先角色，會搶下桌面持有的租約。
                // 服務關閉後不需主動 Release：同級搶佔已讓下次啟動立即取回，不必等租約逾時。
                services.AddSingleton(sp => RecordingOwnership.CreateService(sp.GetRequiredService<SqliteStore>()));
                services.AddSingleton(sp =>
                {
                    var store = sp.GetRequiredService<SqliteStore>();
                    var ownership = sp.GetRequiredService<RecordingOwnershipCoordinator>();
                    string? configured = null;
                    try
                    {
                        configured = new SettingsRepository(store).Get(RecordingStorage.RootSettingKey);
                    }
                    catch (Exception)
                    {
                        // 資料庫尚未由桌面／WebApi 初始化時退回推導值，不讓服務因讀不到設定而啟動失敗。
                    }

                    var recordingsRoot = RecordingStorage.ResolveConfiguredRoot(dataRoot, configured);
                    // 磁碟滿策略（§11.1）：可用空間低於寫入門檻時，**先淘汰最舊的錄影**再回答
                    // 能不能開新錄影。純查詢版只在每小時的保留迴圈刪檔，磁碟一滿就整台機器
                    // 停止錄影直到下一輪（現場實測停了 39 分鐘）。
                    // 每次調和即時重算，設定中心切換磁碟後下一個週期即依新根判斷。
                    var diskRelief = new DiskPressureRelief();
                    return new RecordingScheduler(
                        store,
                        recordingsRoot,
                        diskFull: () => diskRelief.ShouldStopNewRecording(store, recordingsRoot),
                        // 錄影心跳寫進資料根目錄（M320）；看門狗 WatchdogWorker 讀同一份。
                        heartbeatRoot: dataRoot,
                        // 每輪調和續約；非持有者不錄影（M321）。同級搶佔讓服務重啟後立即取回。
                        ownsRecording: () => ownership.AcquireOrRenew(DateTime.UtcNow));
                });
                services.AddSingleton<IRecordingHost>(sp => new RecordingHostBridge(sp.GetRequiredService<RecordingScheduler>()));
                services.AddHostedService<RecordingWorker>();

                // 關機寬限：SCM 給服務的停止時間有限，而停止流程（收掉 12 路 ffmpeg＋收尾探測／雜湊）
                // 可能超過預設 30 秒；預設值一到，Host 會用取消例外把行程砍掉、ffmpeg 變孤兒
                // （現場 2026-12-16：`sc stop` 後留下 12 個孤兒）。拉長讓有界的停止流程跑完。
                services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(90));
                // M310：服務以 LocalSystem 執行時預設持有校時權限，代桌面校正系統時鐘。
                services.AddHostedService<NtpSyncWorker>();
                // M316：Headless Agent 過去只錄不刪；補上與桌面／WebApi 共用的保留清理迴圈。
                services.AddHostedService<RetentionWorker>();
                // M318：定期以 ffprobe 抽查已封檔區段，把損壞／遺失寫進稽核（§11.1 寫盤保護）。
                services.AddHostedService<IntegrityWorker>();
                // M320：監看錄影心跳，停擺時告警並（選配）重新拉起錄影程式（§11.1 看門狗）。
                services.AddHostedService<WatchdogWorker>();
                // §29：服務接管錄影時，Event 模式的頻道要自己解碼跑移動偵測才錄得到
                //（事件寫進 alarm_events 後呼叫 RecordingScheduler.RegisterEvent 開錄）。
                services.AddSingleton(sp => new DetectionWorker(
                    sp.GetRequiredService<SqliteStore>(),
                    sp.GetRequiredService<RecordingScheduler>(),
                    Path.Combine(dataRoot, "snapshots"),
                    sp.GetRequiredService<ILogger<DetectionWorker>>()));
                services.AddHostedService(sp => sp.GetRequiredService<DetectionWorker>());
            })
            .Build();

        // 服務沒有系統匣、也沒有 NEMO 埠：發佈副本默默變舊時，唯一的痕跡就是啟動這一行
        // （Windows 服務的預設記錄器會寫進事件檢視簿）。身分與桌面系統匣、NEMO 的
        // HELIVMS_BUILD 共用 BuildIdentity——三處各讀一次檔案時間，遲早有一處寫出舊的。
        host.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger("HeliVMS.Agent")
            .LogInformation("HeliVMS Agent 身分 {Identity}", BuildIdentity.Describe());

        host.Run();
    }
}
