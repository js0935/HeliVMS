using HeliVMS.Licensing;
using HeliVMS.Licensing.Crypto;
using HeliVMS.Recording;
using HeliVMS.Rtc;
using HeliVMS.Shared;
using HeliVMS.Storage;
using Microsoft.Extensions.FileProviders;

namespace HeliVMS.WebApi;

/// <summary>建立 WebApi 主機的選項。</summary>
public sealed record WebApiHostOptions
{
    /// <summary>
    /// 是否註冊背景服務（保留清理、即時串流維護）。
    ///
    /// 桌面程式內嵌主機時設為 <c>false</c>：桌面程序本身已經有保留迴圈
    /// （<c>MainWindow.RunRetentionLoopAsync</c>），再掛一份 <see cref="RetentionService"/>
    /// 會讓同一份資料庫與同一個 recordings 目錄被兩個清理器同時掃，白白重工又可能互搶刪檔。
    /// 獨立執行的 WebApi 仍維持 <c>true</c>（與過去行為一致）。
    /// </summary>
    public bool IncludeHostedServices { get; init; } = true;
}

/// <summary>
/// WebApi 的組態與啟動邏輯（M305）。抽成這個型別是為了讓桌面程式能用同一份程式碼在行程內
/// 啟停 Web 服務（設定中心「網路」頁），不必另外帶一顆 WebApi 執行檔、猜它裝在哪，也不必
/// 處理子行程的生命週期。頂層 <c>Program.cs</c> 只是呼叫它，獨立執行路徑維持不變。
/// </summary>
public static class WebApiHost
{
    /// <summary>
    /// 建立（尚未啟動）的 Web 主機。
    /// </summary>
    /// <param name="args">命令列引數；內嵌時用來傳入 <c>--urls</c>、資料庫路徑與金鑰開關。</param>
    /// <param name="options">主機選項。</param>
    /// <param name="contentRoot">
    /// 內容根目錄；<c>null</c> 時沿用 <see cref="WebApplication.CreateBuilder(string[])"/> 的預設
    /// （目前工作目錄），讓獨立執行與測試的行為與過去完全一致。內嵌時傳入應用程式基底目錄。
    /// </param>
    public static WebApplication Create(string[] args, WebApiHostOptions? options = null, string? contentRoot = null)
    {
        options ??= new WebApiHostOptions();
        var builder = contentRoot is null
            ? WebApplication.CreateBuilder(args)
            : WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = args,
                ContentRootPath = contentRoot,
            });
        builder.Logging.SetMinimumLevel(LogLevel.Warning);

        RegisterServices(builder, options);

        var app = builder.Build();
        Configure(app, builder.Configuration);
        return app;
    }

    private static void RegisterServices(WebApplicationBuilder builder, WebApiHostOptions options)
    {
        // 資料庫預設與桌面程式指向同一個檔案（§2.1）。
        //
        // 這裡以前落到 %TEMP%\helivms-webapi.db，於是同一台機器上的桌面程式與 Web 服務各看各的：
        // Web 寫的錄影排程進不了桌面排程器讀的那份資料庫，設定頁顯示儲存成功但機器一台都沒錄；
        // 兩邊的保留清理也各拿一份區段索引，卻對同一個 recordings 目錄下手。
        // 路徑規則的單一來源是 DataRootLayout，兩邊不會再各自漂移。
        var dbPath = DataRootLayout.ResolveDatabasePath(name => builder.Configuration[name]);

        builder.Services.AddSingleton(sp =>
        {
            var store = new SqliteStore(dbPath);
            store.Initialize();
            new ChannelRepository(store).EnsureSeedChannels();
            return store;
        });

        builder.Services.AddSingleton(static sp => new ChannelRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AlarmEventRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AlarmTriageRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new POSEventRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new EventSearchRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new UnifiedEventSearch(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new SegmentRepository(sp.GetRequiredService<SqliteStore>()));
        // 錄影索引對帳器：遠端回放的清單／時間軸／播放清單在查詢當下驗證檔案還在不在
        //（與桌面回放同一個類別、同一條判定），讓「磁碟上的錄影被刪掉但索引還在」不會
        // 在任何一個介面繼續謊報。背景每小時對帳見 SegmentReconcileService。
        builder.Services.AddSingleton(static sp => new SegmentIndexReconciler(sp.GetRequiredService<SegmentRepository>()));
        // 以圖搜圖（QCV8001 QCJpegSearch 對應功能）：查詢影像的感知雜湊 × 時間範圍 →
        // 掃描錄影段抽樣比對。無狀態，單例即可。
        builder.Services.AddSingleton(static sp => new FrameSimilarityScanner(sp.GetRequiredService<SegmentRepository>()));
        builder.Services.AddSingleton(static sp => new ExportReceiptService(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new UserRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new SettingsRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AuditLogRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new ReportRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new RecordingScheduleRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new PatrolRepository(sp.GetRequiredService<SqliteStore>()));

        builder.Services.AddSingleton(sp =>
        {
            // 錄影根目錄與桌面端、Agent 共用同一條規則：以設定中心（共用資料庫的 recording.root）為準，
            // 未設定時依序退回 HELIVMS_RECORDINGS_ROOT 與「避開系統碟」的推導值（見 RecordingStorage）。
            // Web 端於啟動時讀一次；桌面切換磁碟後，Web 下次啟動就會跟著切換。
            var config = sp.GetRequiredService<IConfiguration>();
            var dataRoot = DataRootLayout.ResolveRoot(name => config[name]);
            string? configured = null;
            try
            {
                configured = sp.GetRequiredService<SettingsRepository>().Get(RecordingStorage.RootSettingKey);
            }
            catch (Exception)
            {
                // 資料庫尚未初始化時退回推導值，不讓 Web 服務因讀不到設定而啟動失敗。
            }

            var recordingsRoot = RecordingStorage.ResolveConfiguredRoot(dataRoot, configured, name => config[name]);
            return new RetentionService(
                sp.GetRequiredService<SqliteStore>(),
                sp.GetRequiredService<LegalHoldRepository>(),
                recordingsRoot,
                logger: sp.GetRequiredService<ILogger<RetentionService>>());
        });

        // 保留清理的單例永遠註冊（API 的 /config/usage、/retention/run 需要解析它），
        // 只有背景執行本身受 IncludeHostedServices 控制。
        if (options.IncludeHostedServices)
        {
            builder.Services.AddHostedService(sp => sp.GetRequiredService<RetentionService>());

            // 純 Web 部署沒有桌面也沒有 Agent，索引對帳必須自己跑（見 SegmentReconcileService）。
            // 內嵌主機（IncludeHostedServices=false）由桌面的保留迴圈負責，不會重複。
            builder.Services.AddSingleton<SegmentReconcileService>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<SegmentReconcileService>());
        }

        builder.Services.AddSingleton(static sp => new EvidenceManifestRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new BackupService(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new BackupRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new DoorEventRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDeviceRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDoorRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessReaderParamsRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDoorPinsRepository(sp.GetRequiredService<SqliteStore>()));
        // §451 門禁×IO×地圖整合端點用倉儲。
        builder.Services.AddSingleton(static sp => new AccessDoorIoRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new IoRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessIoTriggerRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new MapRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new MapLinkRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new MapZoneRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessSwitchCardRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessEmployeeRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessAlarmTimezoneRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessPersonDoorRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessBlockCardRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessCardFloorRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessPermissionGroupRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDeviceModesRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessParameterDraftRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDownloadJobRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessRecordFormatsRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessRecordSchedulesRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessRecordImportService(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessFloorPlanService(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new SystemHealthDiagnosticsService(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessElevatorRelayRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessAnomalyRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDuressCodeRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessVisitorCardRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessVisitorReservationRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessReaderInquiryRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessEventInquiryRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessConfigBackupRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new DatabaseMaintenanceRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessElevatorRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessAutoClassRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessCardTrailRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessCardRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessTimeRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessPermissionRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessStatsRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessDoorLinkRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessHeartbeatRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessInterlockRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AccessEmergencyRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new HeliVMS.Alarms.AccessDeniedNotifier(sp.GetRequiredService<SqliteStore>()));
        // 消防／緊急全開（§167）：開門服務跳過互鎖檢查（消防全開不受互鎖阻擋）。
        builder.Services.AddSingleton(static sp =>
        {
            var store = sp.GetRequiredService<SqliteStore>();
            var doors = sp.GetRequiredService<AccessDoorRepository>();
            var devices = sp.GetRequiredService<AccessDeviceRepository>();
            var doorService = new HeliVMS.Devices.Pongee.PongeeDoorCommandService(
                id =>
                {
                    var d = doors.Get(id);
                    return d is null
                        ? null
                        : new HeliVMS.Devices.Pongee.PongeeDoorTarget(d.Id, d.Name, d.Enabled, d.DeviceId, d.Address, d.OpenSeconds);
                },
                id =>
                {
                    var d = devices.Get(id);
                    return d is null
                        ? null
                        : new HeliVMS.Devices.Pongee.PongeeDeviceEndpoint(d.Id, d.Name, d.Enabled, d.Host, d.Port, d.TimeoutMs);
                },
                (host, port) => new HeliVMS.Devices.Pongee.PongeeTcpTransport(host, port));
            return new HeliVMS.Alarms.AccessEmergencyService(
                store,
                async (doorId, ct) => (await doorService.OpenDoorAsync(doorId, ct)).Opened);
        });
        // 門禁遠端開門（§85）：查門 → 查控制器 → 開一條 TCP 傳輸送 <06>DOaa。
        builder.Services.AddSingleton(static sp =>
        {
            var doors = sp.GetRequiredService<AccessDoorRepository>();
            var devices = sp.GetRequiredService<AccessDeviceRepository>();
            var interlock = sp.GetRequiredService<AccessInterlockRepository>();
            return new HeliVMS.Devices.Pongee.PongeeDoorCommandService(
                id =>
                {
                    var d = doors.Get(id);
                    return d is null
                        ? null
                        : new HeliVMS.Devices.Pongee.PongeeDoorTarget(d.Id, d.Name, d.Enabled, d.DeviceId, d.Address, d.OpenSeconds);
                },
                id =>
                {
                    var d = devices.Get(id);
                    return d is null
                        ? null
                        : new HeliVMS.Devices.Pongee.PongeeDeviceEndpoint(d.Id, d.Name, d.Enabled, d.Host, d.Port, d.TimeoutMs);
                },
                (host, port) => new HeliVMS.Devices.Pongee.PongeeTcpTransport(host, port),
                // §160：多門互鎖——同組其他門仍開著就拒絕（不送 <06>DOaa）；成功才記錄開門狀態。
                id =>
                {
                    var block = interlock.FindBlock(id, DateTime.UtcNow);
                    if (block is null)
                    {
                        return null;
                    }

                    var blocking = doors.Get(block.BlockingDoorId);
                    return new HeliVMS.Devices.Pongee.PongeeInterlockBlock(
                        block.BlockingDoorId,
                        blocking?.Name ?? $"#{block.BlockingDoorId}",
                        block.RemainingSeconds);
                },
                (id, atUtc, openSeconds) => interlock.RecordOpening(id, atUtc, openSeconds));
        });
        builder.Services.AddSingleton(static sp => new DetectionRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new NotificationLogRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new ExportJobRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AuthProviderRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new LegalHoldRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AlertRuleRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new ShareLinkRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new ShareLinkService(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new PathAccessPolicy(sp.GetRequiredService<IConfiguration>()));
        builder.Services.AddSingleton(sp =>
        {
            // 遠端回放路徑政策要涵蓋「所有」錄影磁碟：桌面在設定中心新增多顆碟後，影像可能落在
            // 主要碟以外的磁碟；政策若只看設定的單一根目錄，Web 端播放次要碟上的片段會被判成
            // 不在允許範圍而 404。與 RetentionService 一樣於啟動時讀一次。
            var config = sp.GetRequiredService<IConfiguration>();
            var store = sp.GetRequiredService<SqliteStore>();
            var dataRoot = DataRootLayout.ResolveRoot(name => config[name]);
            string? configured = null;
            try
            {
                configured = sp.GetRequiredService<SettingsRepository>().Get(RecordingStorage.RootSettingKey);
            }
            catch (Exception)
            {
                // 資料庫尚未初始化時退回推導值，不讓 Web 服務因讀不到設定而啟動失敗。
            }

            var fallback = RecordingStorage.ResolveConfiguredRoot(dataRoot, configured, name => config[name]);
            return new RecordedSegmentPolicy(RecordingStorage.ConfiguredRoots(store, fallback));
        });
        builder.Services.AddSingleton(static sp => new RedactionRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new OffsiteReplicationRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new OffsiteReplicationService(sp.GetRequiredService<OffsiteReplicationRepository>()));

        // §14.1 #10 中央/多機集群管理（M295）。真實 HTTP 用戶端以 SocketsHttpHandler 為底，
        // 逾時 5 秒；測試改注入假 ICentralNodeClient，因此不需真的連上子節點。
        builder.Services.AddSingleton(static sp => new CentralNodeRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton<ICentralNodeClient>(
            static _ => new HttpCentralNodeClient(new SocketsHttpHandler(), TimeSpan.FromSeconds(5)));
        builder.Services.AddSingleton(static sp => new CentralNodeService(
            sp.GetRequiredService<CentralNodeRepository>(),
            sp.GetRequiredService<ICentralNodeClient>(),
            sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(static sp => new EmbeddingRepository(sp.GetRequiredService<SqliteStore>()));

        // §14.1 #8：伺服器端就地產生嵌入。真機可換成 CLIP/ONNX 實作（同一介面），
        // 預設用決定性雜湊嵌入器，讓只帶文字的查詢／索引也能走向量路徑而無需外部模型。
        builder.Services.AddSingleton<IEmbeddingProvider>(static _ => HashingEmbeddingProvider.Default);
        builder.Services.AddSingleton(static sp => new ForensicSemanticSearch(
            sp.GetRequiredService<SqliteStore>(),
            sp.GetRequiredService<IEmbeddingProvider>()));
        builder.Services.AddSingleton(static sp => new DeviceRepository(
            sp.GetRequiredService<SqliteStore>(),
            sp.GetRequiredService<AuditLogRepository>()));
        builder.Services.AddSingleton(static sp => new EventAudioRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AlarmTriageRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton(static sp => new AlarmEventRepository(sp.GetRequiredService<SqliteStore>()));
        builder.Services.AddSingleton<AlertBroadcastHub>();
        builder.Services.AddSingleton<AuthService>();

        // QCC 遠端設定頁的帳號寫入（/QCRemoveAccount.bin、/QCUpdateAccount.bin、
        // /QCCopyAccount.bin）：與 RMCL／RMUL 同一頁，但走的是寫入而不是清單。
        builder.Services.AddSingleton(static sp => new QctekAccountService(
            sp.GetRequiredService<UserRepository>(),
            sp.GetRequiredService<AuthService>()));

        // M306：網頁帳號登入的工作階段暫存區（登入成功簽發 token、ApiKeyAuthMiddleware 認可）。
        builder.Services.AddSingleton<AccountSessionStore>();

        // Web 端 PTZ（M25 桌機 PTZ 的遠端對應）。預設實作只是 OnvifDeviceService 的薄配接；
        // 測試可覆寫成假 gateway，避免在 API 測試裡再養一份 ONVIF 假伺服器。
        builder.Services.AddSingleton<IOnvifPtzGateway, OnvifPtzGateway>();

        // Web 端攝影機 IO（乾接點）：列出 DI/DO、切換繼電器。與 PTZ 同一條薄配接路徑。
        builder.Services.AddSingleton<IOnvifIoGateway, OnvifIoGateway>();

        // M244 WebRTC 即時監看。設定解析放在這裡（WhepOptions 刻意不依賴
        // IConfiguration），讓領域層維持純粹且設定解析仍可單元測試。
        builder.Services.AddSingleton(sp => WhepOptions.FromLookup(
            key => sp.GetRequiredService<IConfiguration>()[key],
            (category, message) => Console.Error.WriteLine($"[{category}] {message}")));
        builder.Services.AddSingleton<WhepSessionStore>();
        builder.Services.AddSingleton<LiveStreamService>(sp => new LiveStreamService(
            sp.GetRequiredService<WhepOptions>(),
            sp.GetRequiredService<WhepSessionStore>(),
            PublisherStarters.StartFfmpeg));

        // M244 的即時串流維護迴圈：<b>不受</b> IncludeHostedServices 控制。
        //
        // 那個旗標的語意是「桌面端已經有自己的大迴圈，不要再掛一份重複的清理」，而它列舉的是
        // 保留清理與索引對帳——桌面確實各有一條。但 WHEP 的會話與 publisher 回收<b>沒有任何
        // 桌面對應</b>：內嵌主機不掛它就沒有人回收逾時會話、沒有人關掉沒有觀眾的 publisher，
        // 而那些會話也不會自己逾時（媒體還在流，每一包都刷新活動時間）。實測桌面版
        // （IncludeHostedServices=false）：瀏覽器關掉之後 publisher 永久活著（90 秒後仍
        // 是 Streaming）、觀看名額一直被佔，最後每個人拿到 429。所以它無條件註冊。
        builder.Services.AddHostedService<LiveStreamMaintenance>();

        // 遠程與本機共用同一份授權結論（M210／§19.4「合併檢查」）。公鑰可由
        // HELIVMS_LICENSE_PUBLIC_KEY 覆寫以支援金鑰輪替；未設定時用內嵌公鑰。
        // HELIVMS_LICENSE 可把授權檔路徑指到別處：測試必須靠它隔離開發機上真正的
        // %LOCALAPPDATA%\HeliVMS\license.lic，否則「未匯入授權」的情境會讀到人家已匯入的授權。
        builder.Services.AddSingleton(sp =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var publicKeyPem = config["HELIVMS_LICENSE_PUBLIC_KEY"];
            var licensePath = config["HELIVMS_LICENSE"];
            var tokenSource = string.IsNullOrWhiteSpace(licensePath)
                ? (Func<string>?)null
                : () => File.Exists(licensePath) ? File.ReadAllText(licensePath) : string.Empty;
            var manager = string.IsNullOrWhiteSpace(publicKeyPem)
                ? new LicenseManager(EmbeddedPublicKey.Value, tokenSource)
                : new LicenseManager(publicKeyPem, tokenSource);
            return new LicenseService(sp.GetRequiredService<SqliteStore>(), manager);
        });
        builder.Services.AddSingleton(TimeProvider.System);
    }

    private static void Configure(WebApplication app, IConfiguration configuration)
    {
        // 啟動時重新驗證授權列（M213，§19.4「合併檢查」）：桌面端與遠端服務共用同一條 RefreshDefault，
        // 兩邊都做才不會出現「UI 端驗過、API 端信任舊列」的缺口。
        app.Services.GetRequiredService<LicenseService>()
            .RefreshDefault("startup", app.Services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);

        var webRoot = FindWebRoot(configuration["HELIVMS_WEB"]);

        app.Use(ApiEndpoints.ErrorFilter);

        // QCTek 裝置探測（QCC 的裝置精靈用「裝置的 HTTP 埠」——QCV8001 的 NEMO 與
        // HTTP 同埠多工、預設 80）：GET /（帶 Basic）與 /DVR_Info.htm 等要回「裝置
        // 資訊頁」，否則 QCC 拿到 SPA 會報「無法確認監控系統的型號與協定」。
        // 只攔探測特徵；SPA、API 與金鑰驗證完全不受影響。
        app.Use(QctekProbeMiddleware.Handle);

        if (webRoot is not null)
        {
            var provider = new PhysicalFileProvider(webRoot);
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = provider,
                // SPA 是直接由原始碼目錄供應的檔案，而 StaticFileMiddleware 預設只送
                // ETag／Last-Modified、不送 Cache-Control，瀏覽器便改用啟發式新鮮度
                // （約「檔案年齡的 10%」）自己判斷「這份還很新」，於是修好的 JS 可能被
                // 舊快取蓋掉。現場症狀是「明明修好了，瀏覽器還在跑舊版」——例如瀏覽器
                // 用舊的 live.js（sendonly）去協商，就得到 Incompatible receive direction，
                // 但伺服器與原始碼其實都是對的，很難從畫面看出是快取。
                // no-cache 不是不快取，是每次都回伺服器驗證：沒變仍回 304，負擔很小。
                OnPrepareResponse = ctx =>
                    ctx.Context.Response.Headers.CacheControl = "no-cache",
            });
        }

        app.UseWebSockets();
        app.UseMiddleware<ApiKeyAuthMiddleware>();
        // 角色閘門：viewer 的寫入（POST／PUT／PATCH／DELETE）回 403，讀取與觀看照常。
        app.UseMiddleware<WebRbacMiddleware>();
        app.UseMiddleware<LicenseGateMiddleware>();
        ApiEndpoints.MapAll(app);
        PtzEndpoints.Map(app);
        IoEndpoints.Map(app);
        WhepEndpoints.Map(app);

        app.MapFallback(async context =>
        {
            if (context.Request.Path.StartsWithSegments("/api") || webRoot is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.ContentType = "text/html; charset=utf-8";
            // index.html 也一樣要每次驗證：它決定瀏覽器載入哪一版 JS／CSS。
            context.Response.Headers.CacheControl = "no-cache";
            await context.Response.SendFileAsync(Path.Combine(webRoot, "index.html"));
        });
    }

    /// <summary>Resolves the HeliVMS.Web SPA root (config override, else walk up to src/HeliVMS.Web).</summary>
    public static string? FindWebRoot(string? configured)
    {
        if (!string.IsNullOrEmpty(configured) && File.Exists(Path.Combine(configured, "index.html")))
        {
            return configured;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 14 && dir is not null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "HeliVMS.Web");
            if (File.Exists(Path.Combine(candidate, "index.html")))
            {
                return candidate;
            }
        }

        return null;
    }
}
