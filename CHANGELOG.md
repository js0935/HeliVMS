# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - 2026-12-30

### Added

- 門禁重設計 P1（§330）：型號能力表 `AccessDeviceModels`、`GET /api/access/models`、`GET /api/access/records/query`；Web 新增「即時監看」與「記錄查詢」頁（沿用 3 導覽群組與 `#access/<page>`）。
- 門禁重設計 P2（§331，schema v89）：權限群組 TG1–TG10 三表、`AccessPermissionGroupRepository`、`/api/access/permission-groups*`（含上傳 pending-hardware）；Web 新增「人員／卡片權限」與「權限群組 TG」頁。
- 門禁重設計 P3（§332，schema v90）：時間區四類型（access／auto_switch／chime／free）、假日類型（holiday／flexible）、`access_device_modes`；`/api/access/time-zones*`、`/api/access/holidays/calendar`、`/api/access/holidays/{id}/kind`、`/api/access/devices/{id}/modes*`；Web 新增「時間區與假日月曆」與「進出／讀卡／樓層管制」頁。
- 門禁重設計 P4（§333，schema v91）：`access_parameter_drafts`／`access_download_jobs`／`access_download_job_items`／`access_login_records`、`AccessCommandJobs.cs`（20 種命令、逐筆結果與失敗原因）、`/api/access/devices/{id}/parameter-*`、`/api/access/download-jobs*`、`/api/access/login-records`。
- 門禁重設計 P5（§334）：桌面 `SettingsWindow` 卡機清單右鍵選單（新增／刪除／內容、重置離線、時間設定／查詢、校時、讀取進出記錄、參數設定／查詢、樓層／人員門禁／群組／假日、三類時間區上傳、遠端開門、清除五項）＋即時進出記錄面板；`AccessCommandTypes` 補 `set_parameters`／`query_parameters` 共 20 種。
- 門禁重設計 P6（§335，schema v92）：自訂文字檔格式 `access_record_formats`、自動接續接收排程 `access_record_schedules`、`AccessRecordImport.cs`（文字檔解析／輸出、出勤彙總、排程規則）、`/api/access/record-formats*`、`/api/access/record-schedules*`、`/api/access/login-records/import`／`export`／`attendance`。
- 門禁重設計 P6 Web 頁（§336）：Web「出勤記錄與接收排程」頁（出勤彙總、文字檔格式編輯、接收排程管理、進出記錄匯入／匯出）。
- 門禁重設計總收尾（§337）：`docs/ACCESS-REDESIGN.md` P1–P6 總表與剩餘缺口（pending-hardware 清單）；`AccessRedesignSummaryContractTests`。
- 門禁重設計剩餘缺口追蹤與樓層佔位（§338）：`AccessFloorPlan.cs`、`/api/access/elevators/upload`、`/api/access/floor-relays/upload`、`/api/access/door-elevators/upload`、`/api/access/devices/{id}/floor-plan`、`/api/access/devices/{id}/floor-plan/apply`；Web 電梯頁樓層參數上傳與規劃區塊；`docs/ACCESS-REDESIGN.md` §11 G1–G13 對照表與 `docs/REMAINING-WORK.md` 硬體待辦對照。
- 門禁重設計控制器命令 Web 佔位與補齊（§339–§340）：Web「控制器」頁 20 種佔位命令按鈕（時間設定／查詢、校時、遠端開門、讀取進出記錄、參數設定／查詢、樓層／人員門禁／群組／假日參數設定、三類時間區上傳、清除五項、重置離線模式），全部走 `parameter-apply` 並寫稽核。
- 全量回歸與合併覆蓋率重測（§341）：11 專案 .NET 7,692／vitest 90 檔 705，合併覆蓋率 96.2% 行／87.7% 分支。
- 效能基準（§342）：`benchmarks/HeliVMS.Benchmarks`（BenchmarkDotNet、`[ShortRunJob]`）量測 Storage 查詢／錄影段寫入／Media 探測解析／WebApi 端點；`docs/PERFORMANCE-BASELINE.md` 與 `benchmarks/run-benchmarks.ps1`。
- 發布流程（§343）：`CHANGELOG.md`、`docs/RELEASE-PROCESS.md`、`scripts/release-tag.ps1`、版本一致性契約測試。
- Media 濾鏡層真實路徑（§344）：`DewarpService`／`RedactionService` 真 ffmpeg 測試（`SkippableFact`，v360 矯正、區域模糊＋實心遮罩、PNG 預覽）。
- Web 即時監看進出記錄輪詢（§345）：`/api/access/login-records` 輪詢面板（自動更新 3 秒、新記錄提示）。
- 全量回歸＋Recording 真實 ffmpeg 匯出（§346）：`ExportService` 真 ffmpeg 匯出（MP4／aac／SHA-256 附檔／簽章收據、遮蔽濾鏡）。
- 系統健康檢查擴充（§347）：`SystemHealthDiagnosticsService`（DB 大小／磁碟空間／錄影保留／最近錯誤事件）、`GET /api/health` 擴充欄位（舊欄位相容、免金鑰）、Web 維護頁「系統健康檢查」區塊與錯誤事件表。
- 桌面系統健康診斷（§348）：`SystemHealthWindow` 接上診斷服務顯示 DB／磁碟／錄影保留／最近錯誤事件，與 Web 健康檢查面板一致。
- Web 事件即時串流強化（§349）：沿用 `/api/access/events/ws`，事件進來時即時更新即時監看表格與明細（免輪詢）。
- 效能基準擴充（§350）：`HealthDiagnosticsBenchmarks`、`AccessEventStreamBenchmarks`、`WebApiEndpointBenchmarks.GetHealth`；更新 `docs/PERFORMANCE-BASELINE.md`。
- 效能基準回歸門檻與比較工具（§351）：`--quick` 快速模式、`scripts/bench-compare.ps1`（OK／WARN／REGRESSION／NEW、超門檻 exit 1）、回歸門檻表。
- **門禁人員清單選列部門轉型修正（§475）**：點選部門空白的人員列時 `EmployeeDeptBox.SelectedValue` 把空字串轉 long 拋 `FormatException`；改依部門名稱找回 `AccessDepartment` 後選 `Id`；新增 `AccessEmployeeSelectionContractTests` 1 條，突變 2 處皆紅→還原→綠；App 1,432、.NET 7,950（乾淨 clone 7,945）＋ vitest 117 檔 788（§475）
- **人員基本資料日期預設（§474）**：發卡日期與啟用日期預設當日、失效日期預設 2199/12/31；桌面新增 `ApplyEmployeeDateDefaults()`（切到人員頁／載入／選取員工後套用，空值才填）且 `OnEmployeeAddClicked` 新增時帶入三個日期；Web 新增 `applyEmployeeDateDefaults(prefix)`（載入／選取／重設後套用，`EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31'`）；新增 App 1 條＋vitest 2 條，突變 4 處皆紅→還原→綠；App 1,431、.NET 7,949（乾淨 clone 7,944）＋ vitest 117 檔 788（§474）
- **人員基本資料匯入匯出（相容原廠格式，§473）**：新增 `HeliVMS.Storage.AccessEmployeeCsv`——原廠表頭（尾逗號）、Big5（CP950）／UTF-8 自動判斷、依表頭名稱對應欄位（欄序可不同、支援引號值）、日期 `yyyy/M/d`、逐列錯誤回報；`AccessWindow` 人員編輯區新增 `EmployeeImportButton`／`EmployeeExportButton`（匯入同卡號更新、空白欄位保留原值、部門不存在自動建立、`ClassID` 對時間區群組；匯出全部人員成原廠相容 Big5 CSV）；Storage +4、App +1，突變 4 處皆紅→還原→綠；App 1,430、Storage 2,095、.NET 7,948（乾淨 clone 7,943）＋ vitest 116 檔 786（§473）
- **警報管理器類型欄與全域殘餘代碼在地化（§472）**：警報管理器類型欄改 `EventTypeText.Label`（online→上線、offline→離線）；稽核日誌的類別／動作／目標／詳情、容錯角色、匯出中心工作狀態、地圖資訊卡與時間軸、回放事件篩選、智慧牆看板、法證檢索狀態、系統健康診斷、事件中心 CSV 類型全部改在地化；`IdentifierText` 補 queued／running／cancelled／pending；新增 `LocalizationSweepContractTests` 1 條，突變 4 處皆紅→還原→綠；App 1,429、.NET 7,943（乾淨 clone 7,938）＋ vitest 116 檔 786（§472）
- **設定中心角色欄在地化（§471）**：角色下拉（`UserAddRoleCombo`／`EntDefaultRoleCombo`）選項改以 `Tag` 保留 `admin`／`viewer`、文字走 `Settings.RoleAdmin`／`RoleViewer`（管理員／監看者），使用者清單角色欄與新增成功訊息改 `RoleLabel`，讀值改讀 `Tag`；`IdentifierText` 補 `admin`／`viewer`（稽核詳情 `role=admin`→「角色：管理員」）；新增 `SettingsRoleLocalizationContractTests` 1 條，突變 4 處皆紅→還原→綠；App 1,428、.NET 7,942（乾淨 clone 7,937）＋ vitest 116 檔 786（§471）
- **事件中心說明欄剩餘英文補完（§470）**：`IdentifierText` 補 141 個詞條（`visible`／`verdict`／`corrupt`／`failures`／`path`／`channel`／`pid` 等），`map.links.visible` 等設定鍵全部翻得出來；`EventDetailText` 的 `key=value` 改容許值含空白且值也翻譯（`Corrupt`→損壞），新增備份檔案摘要（`backup.db; v12; 345 rows`→「檔案 backup.db；版本 v12；345 筆」）與多行 detail 只翻第一行（ffmpeg 錯誤原文保留）；Storage +1（掃描全部設定鍵）、Alarms +1，突變 4 處皆紅→還原→綠；Storage 2,091、Alarms 722、.NET 7,941（乾淨 clone 7,936）＋ vitest 116 檔 786（§470）
- **事件中心類型與說明欄在地化（§469）**：新增 `HeliVMS.Storage.IdentifierText`（識別碼逐段三語翻譯、任一段不認得整串原樣回傳），`EventTypeText.Label` 查不到警報事件時改走它，事件中心「類型」欄與類型篩選下拉改顯示「錄影開始」「設定變更」「門禁卡片到期檢查」等；`EventDetailText.Format` 新增錄影閘門／卡片到期檢查／設定鍵／一般 `key=value` 四種在地化格式（「來源 全時；模式 全時錄影；串流 主碼流；網址 …」、「提醒天數 7 天；即將到期 0 張；已過期 2 張」、「設定鍵：NTP請求UTC（ntp.request_utc）」），`I18n` 新增 18 個三語鍵；新增 Storage 2 條＋Alarms 3 條＋App 1 條（含掃描全部稽核動作代碼），突變 4 處皆紅→還原→綠；App 1,427、Storage 2,090、Alarms 721、.NET 7,939（乾淨 clone 7,934）＋ vitest 116 檔 786（§469）
- **設定中心事件類型下拉在地化（§468）**：告警規則與 IO 連動規則的事件類型下拉由英文代號改走 `EventTypeText.KnownTypes`／`Label`，顯示「動態」「AI 人員」「IO 輸入」等繁中名稱（`Tag` 保留 `motion`／`io_input` 等代號），新增 `FillEventTypeCombo`／`EventTypeKeyOf`（存檔寫回代號、載入轉回顯示名稱）；新增 `SettingsEventTypeLocalizationContractTests` 1 條，突變 4 處皆紅→還原→綠；App 1,426、.NET 7,933（乾淨 clone 7,928）＋ vitest 116 檔 786（§468）
- **設定中心可編輯下拉建議選項補回（§467）**：`SettingsWindow.PopulateSettingsSuggestionCombos` 被清成空方法（只剩沒用到的 `times`／`eventTypes`），所有可編輯下拉點開都是空白清單；補回 38 個 `FillAccessCombo` 建議清單與保留輸入值的實作，`eventTypes` 補 `io_input` 等 5 種，IO 規則延遲清單改毫秒級；新增 `SettingsComboSuggestionsContractTests` 1 條，突變 4 處皆紅→還原→綠；App 1,425、.NET 7,932（乾淨 clone 7,927）＋ vitest 116 檔 786（§467）
- **IO 連動規則欄位顯示異常修正（§466）**：`SettingsTheme.xaml` 可編輯下拉文字框留白 `12,0,30,0` → `10,0,26,0`；`SettingsWindow.xaml` 的 `IoRuleRetriggerBox`／`IoRuleOutputSecBox`／`IoRuleResetBox` 寬度 46 → 64、`IoRuleDelayBox` 60 → 64，並移除 7 處誤留的 `Foreground="Black"`；`SettingsEditableComboTemplateContractTests` 補斷言，突變 5 處皆紅→還原→綠；測試數維持 .NET 7,931（App 1,424、乾淨 clone 7,926）＋ vitest 116 檔 786（§466）
- **設定中心可編輯下拉空白修正（§465）**：`SettingsTheme.xaml`／`App.xaml` 隱式 `ComboBox` 範本補 `PART_EditableTextBox` 與 `IsEditable` 觸發器，修正 `IsEditable="True"` 下拉（`WebPortBox`／`QctekPortBox`／`SharePortBox`／`NotifySmtpPortBox`／`IoPortBox` 等）顯示空白、看不到也無法編輯的問題；新增 `SettingsEditableComboTemplateContractTests` 1 條，突變 3 處皆紅→還原→綠；App 1,424、.NET 7,931（乾淨 clone 7,926）＋ vitest 116 檔 786（§465）
- **地圖事件時間軸改成按鈕控制（§464）**：`MapWindow` 工具列新增 `MapTimelineToggleButton`，`MapTimelinePanel` 預設 `Visibility="Collapsed"`，只有按下按鈕（設定鍵 `map.timeline.visible` = "1"）才顯示；`_timelineVisible` 預設 false、`ApplyTimelineVisibility` 控制可見性、`RefreshTimeline` 收合時跳過、展開時立即重讀；`I18n` 新增 `Map.TimelineOn`／`Map.TimelineOff`／`Map.TimelineTip` 三語；`MapTimelineContractTests` 補斷言，突變 4 處皆紅→還原→綠；測試數維持 .NET 7,930（乾淨 clone 7,925）＋ vitest 116 檔 786（§464）
- **G10 軟體面：序列埠抽象與假序列埠測試（§463）**：`IPongeeSerialPort` 抽象（§239）已可注入，無產品程式碼變更；新增 `PongeeSerialPortContractTests` 11 條（假序列埠：埠不存在開埠失敗與重試恢復、傳輸中斷線自動重開、寫入斷線關埠並切回接收方向、位元組一位元組分段到達、半截回應逾時關埠、RS-485 送出前切發送／送出後切回接收順序、`PongeeFrame`→傳輸→`PongeeResponse` round-trip、RS-422 開通道封包；`Win32SerialPort` 未開埠防護／COM256 開埠例外／方向 hook 只在變化時觸發）；突變 3 處皆紅→還原→綠；Devices 512、.NET 7,930（乾淨 clone 7,925）＋ vitest 116 檔 786 不變（§463）
- **系列收尾（§462）**：重建 App Release（0 警告／0 錯誤，`HeliVMS.App.dll` 2,228,224 bytes／2027-01-02 09:17:31）並重啟（PID 1920、Responding=True、crash log 57,641 bytes 無新增）；工作樹僅未追蹤 `QctekBackupSystemApiTests.cs`、`main`＝`origin/main`（`f3801c76`）、D 槽 77.7 GB；§438–§462 全部完成；最終基線 .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786、覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）、schema v94；待決策：`QctekBackupSystemApiTests.cs` 未追蹤、G10 實機序列埠／WMI 與 G12 正式 WPF 視窗人工驗收維持 pending-hardware（§462）
- **合併覆蓋率重測（§461）**：以 §454 方式（coverlet `XPlat Code Coverage` 跑 11 個 .NET 測試專案、合併 11 份 cobertura）重測，合併覆蓋率 **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；§457–§459 新程式碼 `AccessConfigBackup.cs` 96.3% 行／86.6% 分支（四表白名單與外鍵失敗略過分支已覆蓋）、`AccessConfigSnapshots.cs` 92.5%／98.6%、`AccessConfigDiff.cs` 96.0%／91.5%、`ApiEndpoints.cs` 98.6%／86.5%、`WebApiHost.cs` 97.8%／76.3%；Web 備份表單為 JS 不在 .NET 覆蓋口徑（vitest 116 檔 786 守門）；無程式碼變更（§461）
- **全量回歸（§460）**：11 個 .NET 測試專案＋ Web vitest 全部通過（Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088 → .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786）；§457–§459 新程式碼全綠；首次全量 4 條偶發紅（Media `Start_WhenFfmpegFloodsStderr_StillDeliversFrames`、Recording `PlaybackCapacity16xTests.段中間跳轉後首幀快速到達`、Storage `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`、Api `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`），前三條重跑全綠，Api 那條因 `BasisMinutes` 容忍度 0.1 分鐘太緊（30.1318 > 30.1）改為依實測請求耗時放寬並讓速率與 `BasisMinutes` 互驗，修正後 Api 635 全綠；無產品程式碼變更、覆蓋率沿用 §454（§460）
- **Web 設定備份與維護頁接新表（§459）**：備份區塊新增「建立快照」鈕（`createAccessBackupSnapshot` → POST `/api/access/config-backup/auto/run`），差異報表以 `ACCESS_DIFF_TABLE_LABELS` 顯示 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones` 雙語名稱，`i18n.js` 新增 7 鍵並更新 `backup.hint`／`diff.hint`；新增 `app.accessbackupiomap.test.js` 3 條，突變 4 處皆紅→還原→綠；vitest 116 檔 786（+1 檔 +3）、.NET 7,919 不變（§459）
- **API 端點層備份測試（§458）**：新增 `AccessConfigIoMapBackupApiTests` 3 條，涵蓋 `GET /api/access/config-backup` 匯出→`POST /import` 匯入還原、`POST /auto/run` 快照→`POST /rollback` 回滾、`GET /api/access/config-backup/diff` 差異報表顯示 `map_links` 修改／`access_io_triggers` 新增／`map_zones` 刪除；端點沿用 §457 白名單無需改端點；突變 4 處皆紅→還原→綠；Api 635、.NET 7,919（乾淨 clone 7,914）＋ vitest 115 檔 783 不變（§458）
- **設定備份納入新表（§457）**：`AccessConfigBackupRepository.Tables` 新增 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones`（快照與差異比對沿用同一白名單），`InsertRow` 對外鍵失敗（白名單外的 `io_channels`／`io_ports`／`maps` 父列不存在）改為略過並計入 `SkippedRows`；新增 `AccessConfigIoMapBackupTests` 4 條，突變 3 處皆紅→還原→綠；Storage 2,088、.NET 7,916（乾淨 clone 7,911）＋ vitest 115 檔 783 不變（§457）
- **文件一致性巡檢（§456）**：逐項核對 9 份文件的基線數字與節次（.NET 7,912／App 1,423／vitest 115 檔 783、覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§455）；修正 README／CHANGELOG／REMAINING-WORK 共 94 處字面 `\n` 分隔符、REMAINING-WORK 基線列覆蓋率改 §454、ACCESS-REDESIGN／RELEASE-PROCESS／CHANGELOG 的 schema v92→v94、ACCESS-IO-MAP 進度表排序與重複字、PERFORMANCE-BASELINE 補 §455／§456 註記；`AccessConfigBackupRepository.Tables` 未含 §439 四表記為後續可補項；無程式碼與測試變更（§456）
- **UIAutomation 實機驗收（§455）**：對執行中的 App 以 UIA 驗收 `AccessWindow` 26 頁切換（26/26）與門禁 IO 角色／觸發器 21 個控制項（選門帶入 `DO DO 1（#71）`、觸發器清單 1 筆、套用與更新寫入狀態列），以及 `MapWindow` 的關聯線／分區／圖例切換、分區標籤渲染、時間軸 8 筆、搜尋＋Enter 縮放與資訊卡、DO 圖釘點擊（`PostMessage`，無硬體顯示切換失敗屬預期）皆通過、無例外；crash log 57,641 bytes 無新增、暫存資料已還原；無程式碼變更（§455）。
- **合併覆蓋率重測（§454）**：以 §416 方式（coverlet `XPlat Code Coverage` 跑 11 個 .NET 測試專案、合併 12 份 cobertura）重測，合併覆蓋率 **96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；新程式碼：AccessIoMapRepository 96.3% 行／74.2% 分支、AccessIoTriggerMatcher 99.1%／95.8%、MapZonePolygon 100%／100%、MapLinkProjection 94.6%／88.9%、AccessIoTriggerEngine 95.1%／76.7%、AccessDoorIoMonitor 90.1%／80.0%、DoorEventBus 86.5%／75.0%、MapDoorSwipe 0%／0%（僅 WPF 使用）；首次量測 Recording 一條 `SegmentRecorderTests` 偶發紅，重跑全綠；無程式碼變更（§454）。
- 全量回歸（§453）：11 個 .NET 測試專案＋ Web vitest 全部通過（Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084 → .NET 7,912（乾淨 clone 7,907）＋ vitest 115 檔 783）；首次全量僅 `RecordingCapacityApiTests` 一條已知偶發紅，重跑全綠；無程式碼變更、覆蓋率沿用 §416。
- 門禁 IO 角色與地圖表單（Web，§452）：卡機管理頁新增門禁 IO 角色表單（五角色下拉、`active_low`、`pulse_seconds`，接 `/api/access/doors/{id}/io-links`）與觸發器表單（清單、新增、更新、刪除、試運行，接 `/api/access/io-triggers`）；新增「地圖卡機」頁（地圖選單、關聯線、分區、事件時間軸定時刷新，接 `/api/maps`）；WebApi 補 `GET /api/io/channels` 與 `GET /api/maps`；`i18n.js` 新增 97 個雙語鍵；`app.accessiomap.test.js` +4、`AccessIoMapApiTests` +1 → Api 632、.NET 7,912（乾淨 clone 7,907）、vitest 115 檔 783。
- 門禁×IO×地圖 WebApi 端點（§451）：新增 `/api/access/doors/{doorId}/io-links`（GET／PUT）、`/api/access/io-triggers`（GET／POST／PUT／DELETE＋`/{id}/test` 乾跑）、`/api/maps/{mapId}/links`（GET／POST／DELETE，唯一鍵 409）、`/api/maps/{mapId}/zones`（GET／POST／PUT／DELETE）、`/api/maps/{mapId}/timeline`（door_events＋alarm_events 合併）；`AccessIoMapApiTests` +8 → Api 631、.NET 7,911（乾淨 clone 7,906）。
- 門禁 IO 對應與觸發器表單（§450）：卡機管理抽屜新增五種 IO 角色設定（門磁／出口按鈕／電鎖／警報／蜂鳴的通道、`active_low`、`pulse_seconds`，套用／清除寫入 `access_door_io_links`）與刷卡觸發器表單（事件／動作／通道／脈衝／延遲／冷卻／啟用，新增／更新／刪除）；選取門自動帶入；`AccessDoorIoTriggerFormContractTests` +1 → App 1,423、.NET 7,903（乾淨 clone 7,898）。
- 地圖編輯器關聯線與分區編輯（§449）：`MapEditorWindow` 右欄新增關聯線區塊（來源／目標／類型下拉、新增／停用啟用／刪除，唯一鍵衝突提示）與分區區塊（畫布點擊繪製多邊形頂點、完成／取消、名稱／顏色／門與 DO 清單、新增／更新／刪除；寫入前驗證至少 3 點與座標 0–1）；`MapEditorLinkZoneContractTests` +1 → App 1,422、.NET 7,902（乾淨 clone 7,897）。
- 地圖搜尋與圖例（§448）：工具列新增搜尋框（門／IO／攝影機名稱不分大小寫篩選、下拉建議、Enter 縮放至圖釘 `_zoom=2.5` 並更新資訊卡）；圖例面板（門禁／DI／DO／攝影機／關聯線狀態色語意）可用 `map.legend.visible` 收合；`MapSearchLegendContractTests` +1 → App 1,421、.NET 7,901（乾淨 clone 7,896）。
- 地圖事件脈衝與時間軸（§447）：DI 觸發／DO 寫出時對圖釘脈衝一次（橘／藍）；地圖底部新增事件時間軸（最近 50 筆刷卡＋IO 事件，`HH:mm:ss 種類 名稱 狀態`），點一列選取圖釘、高亮關聯線並更新資訊卡，可暫停；`MapTimelineContractTests` +1 → App 1,420、.NET 7,900（乾淨 clone 7,895）。
- 地圖選取資訊卡與統一狀態徽章（§446）：點卡機／攝影機／IO／分區顯示右側下方資訊卡（標題、即時狀態、開門／看即時／回放／DO ON／DO OFF／區域全開鈕、最近 5 筆相關事件）；DI／DO 圖釘新增狀態徽章（觸發橘／ON 綠含剩餘秒／OFF 灰）；`MapInfoCardContractTests` +1 → App 1,419、.NET 7,899（乾淨 clone 7,894）。
- 地圖分區多邊形與區域全開含 DO（§445）：新增 `MapZonePolygon`（多邊形解析／內外判定含邊界／重心與標籤位置）；`MapWindow` 顯示 `map_zones` 分區（`map.zones.visible`、填色描邊標籤）、點分區選取區內圖釘、右鍵／工具列「區域全開（含 DO）」二次確認後逐台開門並觸發分區 DO 與各門 `lock_relay`；`MapZonePolygonTests` +9、`MapZoneLayerContractTests` +1 → App 1,418、Shared 840、.NET 7,898（乾淨 clone 7,893）。
- 地圖關聯線投影與圖層（§444）：新增 `MapLinkProjection`（門↔攝影機／門↔接點／DI→DO／事件→DO／互鎖五種線、狀態色、貝茲控制點）；`MapWindow` 畫關聯線並有 `map.links.visible` 圖層開關與 hover／選取高亮；`MapLinkProjectionTests` +9、`MapLinkLayerContractTests` +1 → App 1,417、Shared 831、.NET 7,888（乾淨 clone 7,883）。
- 門禁×IO×地圖 App 接線（§443）：桌面 `MainWindow` 建共用 `DoorEventBus`、`AccessIoTriggerEngine`（寫出接 `IoMonitorHost`）與 `AccessDoorIoMonitor`（出口按鈕開門、火警 DI 緊急全開），500ms 計時器輪詢 `IoMonitorHost.States` 餵 DI 再 `DrainDueAsync`；開關 `access.io_map.enabled`、狀態診斷、例外安全降級；`AccessIoMapWiringContractTests` +1 → App 1,416、.NET 7,878（乾淨 clone 7,873）。
- IO→門禁接線（§442）：`PongeeDoorMonitor` 寫入刷卡事件後同時發佈 `DoorEventBus`；新增 `AccessDoorIoMonitor`（DI 狀態注入 → 門狀態機 → 觸發引擎；出口按鈕上升沿開門；火警 DI 上升沿緊急全開；`active_low`／`group:N` 範圍）；`AccessDoorIoMonitorTests` +9 → Alarms 718、.NET 7,877（App 1,415；乾淨 clone 7,872）。
- 門禁×IO×地圖接線層（§441）：`HeliVMS.Alarms` 新增 `DoorEventBus` 與 `AccessIoTriggerEngine`（`door_events` → 觸發器評估 → 注入寫出器執行脈衝／延遲／冷卻／toggle，脈衝到期寫回關閉、新脈衝世代蓋過舊排程）；`AccessIoTriggerEngineTests` +13 → Alarms 709、.NET 7,868（App 1,415；乾淨 clone 7,863）。
- 門禁×IO×地圖連動邏輯核心（§440）：`HeliVMS.Shared` 新增 `AccessIoTriggerMatcher`（事件／方向／卡號比對、冷卻、延遲佇列、深度上限、去重、每分鐘上限）與 `AccessDoorIoStateMachine`（DI 邊緣含 `active_low`、門開／關／門未關／防拆、出口按鈕授權）；Shared 測試 +19 → Shared 822、.NET 7,855（App 1,415；乾淨 clone 7,850）。
- 門禁×IO×地圖整合資料層（§439）：schema v94 新增 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers` 四表與對應 Repository（upsert、驗證、`ListMatching`、防自我觸發），FK 皆 `ON DELETE CASCADE`；`AccessIoMapRepositoryTests` +12 → Storage 2,084、.NET 7,836（App 1,415；乾淨 clone 7,831）。
- 門禁×IO×地圖整合設計定稿（§438）：新增 `docs/ACCESS-IO-MAP.md`（四張新表 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers`、門禁→IO／IO→門禁連動、防迴圈、區域全開含 DO、地圖 UI 與 API、§438–§452 施工表、`FakeIoMonitorHost` 模擬驗證）；`docs/ACCESS-REDESIGN.md` §12.39 摘要；`AccessIoMapDesignContractTests` +1 → App 1,415、.NET 7,824（乾淨 clone 7,819）。
- Web 門禁文字輸入最小寬度（§437）：Web 門禁表單的無 type 文字輸入（卡號、姓名、代號等）與 text／password／search／email／tel／url 輸入加上 `min-width: 8ch` 與 `flex: 0 0 auto`，不再被 flex 壓成 0（checkbox／radio 不受影響）；`app.accessinputwidth.test.js` +3 → vitest 114 檔 779。
- Web 門禁下拉選單最小寬度（§436）：Web 門禁表單的 `select` 加上 `min-width: 8ch` 與 `flex: 0 0 auto`，不再被 `.row-form` 壓到選項文字只看得到幾個字；`app.accessselectwidth.test.js` +3 → vitest 113 檔 776。
- Web 門禁日期／時間輸入寬度（§435）：Web 門禁表單的 `type="date"`／`type="month"`／`type="time"` 欄位加上最小寬度（日期與月份 10ch、時間 7ch、`flex: 0 0 auto`），不再被 `.row-form` 壓到看不到 HH:mm 與年月日；`app.accesstimewidth.test.js` +3 → vitest 112 檔 773。
- 門禁時間欄位樣式統一與窄欄位加寬（§434）：新增 `Access.TimeCombo` 樣式（最小寬 110px）並套用到 7 個可編輯時間下拉（不再各處寫死寬度）；`Access.DatePicker` 最小寬 120px；時段群組與區段卡號起訖欄位加寬；`AccessTimeFieldWidthContractTests` +1 → App 1,414、.NET 7,823（乾淨 clone 7,818），覆蓋率沿用 §416 重測。
- 門禁時間欄位加寬（§433）：門禁視窗 7 個可編輯時間下拉由 80px 加寬到 110px，下拉內文字邊距縮小為 4,0,2,0，「08:30」可完整顯示；`AccessTimeFieldWidthContractTests` +1 → App 1,413、.NET 7,822（乾淨 clone 7,817），覆蓋率沿用 §416 重測。
- 地圖 DO 圖釘點擊切換 ON／OFF（§432）：地圖上的 DO 圖釘左鍵改為切換輸出（走 `IoMonitorHost.WriteOutputByIoChannelAsync`），右鍵仍開回放；成功後圖釘亮綠框、狀態列回報 ON／OFF，失敗顯示原因；主視窗開地圖時傳入 `_ioHost`；`MapDoToggleContractTests` +1 → App 1,412、.NET 7,821（乾淨 clone 7,816），覆蓋率沿用 §416 重測。
- 圖釘清單顯示刷卡即時畫面狀態（§431）：地圖編輯器的圖釘清單新增「刷卡畫面」欄，卡機圖釘顯示跟隨全域／開啟 N 秒／關閉，非卡機顯示「—」；存完設定會重畫清單並保留選取；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,411、.NET 7,820（乾淨 clone 7,815），覆蓋率沿用 §416 重測。
- 地圖事件刷新後圖釘維持 EMap 圖示（§430）：地圖攝影機／IO 圖釘的事件刷新改換 EMap 圖示變體（`camera_alarm`／`camera_normal`／`do_normal`／`di_normal`），事件狀態用外框橘色表示，不再把圖示蓋成綠色圓點／藍色方塊；`OnFlashTick` 改閃外框；`MapPinIconPersistenceContractTests` +1 → App 1,410、.NET 7,819（乾淨 clone 7,814），覆蓋率沿用 §416 重測。
- 卡機圖釘可覆寫刷卡即時畫面設定（§429）：每顆卡機圖釘可在選取後各自設定刷卡即時畫面開關與秒數（`map.door_live_on_swipe.pin{圖釘 id}`／`map.door_live_on_swipe_seconds.pin{圖釘 id}`），沒設定時跟隨全域（`MapDoorSwipe.PickValue`）；地圖編輯器右欄新增「此卡機刷卡即時畫面」區塊（跟隨全域設定／開關／秒數／套用）；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,409、.NET 7,818（乾淨 clone 7,813），覆蓋率沿用 §416 重測。
- 地圖刷卡回放前 3 秒與刷卡即時畫面（§428）：地圖卡機右鍵「看最近一次刷卡回放」改從刷卡前 3 秒開始（`MapDoorSwipe.ReplayFocusUtc`，無紀錄時 `MessageBox` 提示）；刷卡時可自動顯示綁定攝影機即時畫面（預設 5 秒後自動關閉，`LiveWindow.ShowForSeconds`），開關與秒數在地圖編輯器左欄「刷卡即時畫面」設定（`map.door_live_on_swipe`／`map.door_live_on_swipe_seconds`）；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,408、.NET 7,817（乾淨 clone 7,812），覆蓋率沿用 §416 重測。
- 門禁人員密碼欄位預設 1111（§427）：桌面人員基本資料密碼欄位預設 `1111`（選列無密碼帶 `1111`、空白補 `1111`），Web 人員表單 `employee-password`／`employee-edit-password` 預設 `1111`（選列無密碼帶 `1111`、新增後重設）；`AccessEmployeePasswordDefaultContractTests` +1 → App 1,407、.NET 7,816（乾淨 clone 7,811），覆蓋率沿用 §416 重測。
- 門禁欄位深色配色與控制器預設帶入（§426）：門禁表單下拉、日期與核取方塊改深色主題（下拉自訂 `ControlTemplate`、`Access.ComboItem`、`Access.DatePicker`、`Access.Check`），不再白底白字；卡機表單欄位有預設值，選擇控制器後自動帶入下一個可用位址、名稱預設與開門秒數／比對旗標／攝影機／時段群組／不管制／自動開門／一進一出／重複讀卡預設（選列帶入時不覆蓋）；`AccessThemeDarkInputsContractTests` +1 → App 1,406、.NET 7,815（乾淨 clone 7,810），覆蓋率沿用 §416 重測。
- Web 假日月曆年月改用月份選擇器（§425）：Web 門禁假日月曆的年月數字輸入換成單一 `type="month"` 月份選擇器（`access-holiday-month`，預設當月、`change` 立即重載、上下月按鈕沿用），新增 `access.holidayMonthPicker` 三語鍵；`app.accessholidaymonth.test.js` +3 → vitest 111 檔 770，.NET 7,814（App 1,405）不變，覆蓋率沿用 §416 重測。
- 門禁日期日曆選擇與時間下拉輸入（§424）：門禁視窗日期欄位（假日、人員發卡／啟用／失效、預約起迄）改用 `DatePicker` 日曆選擇，時間欄位（定時切換、時段起迄、自動班別起迄、預約時間）改用可編輯下拉（00:00–23:30 每 30 分鐘，可自訂，預設 08:00／18:00）；新增 `AccessDateTimeInputContractTests` +1 → App 1,405、.NET 7,814（乾淨 clone 7,809），覆蓋率沿用 §416 重測。
- 門禁下拉欄位預設選取（Web）（§423）：Web 門禁 26 頁 34 個靜態下拉的第一選項補上 `selected`（tcp／rs232／3750／card_only／0／online／In／off／clock／day／overwrite／全部／不指定／自動／預設 0）；`fillAccessSelect` 無目前值且第一項非 placeholder 時選第一項，新增 `ensureAccessSelectDefaults()` 補選；`app.accessselectdefaults.test.js` +3 → vitest 110 檔 767，.NET 7,813（App 1,404）不變，覆蓋率沿用 §416 重測。
- 門禁下拉欄位預設選取（§422）：門禁視窗所有具名下拉在頁面載入時先選好預設值（部門／控制器／門／讀卡機門／模式控制器／時區／卡片／門／連動／電梯門／放行篩選／出勤格式／排程／工具門；連線方式 tcp、鮑率 9600、介面 rs232、讀卡機 card_only／0／online／型號 14 項；並修正讀卡機頁先填門下拉選第一扇門再載入參數）；`AccessComboDefaultsContractTests` +1 → App 1,404、.NET 7,813（乾淨 clone 7,808），覆蓋率沿用 §416 重測。
- 移除舊版門禁頁與進階設定入口（§421）：`SettingsWindow` 的舊版 `PageAccess`（11 個子面板）與 `ShowLegacyAccessPage` 及專用處理常式全部移除，`AccessWindow` 拿掉「進階設定」按鈕與不再使用的 `Access.AdvancedSettings*` 三語字串；舊版契約測試改為斷言舊入口不存在，新增 `AccessLegacyRemoval` 共用斷言與 1 條契約測試 → App 1,403、.NET 7,812（乾淨 clone 7,807），覆蓋率沿用 §416 重測。
- 舊版進階設定剩餘缺項補齊（§420）：§12.20 對照表 34 個舊版區塊全部「已涵蓋」：新版讀卡機頁補完整讀卡機參數與門密碼 Pin1–Pin8，人員頁補部門 CRUD 與進階欄位，訪客頁補匯出／自動巡檢／可通行門清單，卡片權限頁補卡片樓層權限，維護頁補自動備份排程／快照刪除／差異比對，總覽頁補統計長條圖；`AccessLegacyIntegrationContractTests` +1（共 2 條）→ App 1,402、.NET 7,811（乾淨 clone 7,806），覆蓋率沿用 §416 重測。
- 舊版進階設定盤點與缺項補進（§419）：`SettingsWindow` 舊版 `PageAccess` 34 個區塊逐項對照 26 頁（`docs/ACCESS-REDESIGN.md` §12.20）；新版控制器頁補序列埠欄位、parser、心跳失聯門檻、命令下發開關與命令面板，工具頁補測試開門與可通行卡查詢，記錄查詢頁補登入記錄；`AccessLegacyIntegrationContractTests` +1 → App 1,401、.NET 7,810（乾淨 clone 7,805），舊 `PageAccess` 本輪保留，覆蓋率沿用 §416 重測。
- 地圖編輯器旋轉圖示按鈕（§418）：地圖編輯器右欄角度欄旁新增 `MapRotatePinButton`（↻），選取圖釘後每按一次順時針旋轉 45 度，角度寫回 `map_devices` 並把圖釘圖示以 `RotateTransform` 轉到該角度；`I18n` 新增 `MapEditor.Rotate45` 三語；`MapPinRotateContractTests` +1 → App 1,400、.NET 7,809（乾淨 clone 7,804），覆蓋率沿用 §416 重測。
- 門禁視窗預設全畫面與進階設定復原（§417）：`AccessWindow` 改無邊框全螢幕（`WindowStyle="None"`＋`ResizeMode="NoResize"`＋`WindowState.Maximized`），右上角新增全螢幕／視窗模式切換鈕；設定中心改單一實例，重複點「門禁」只把既有視窗帶到前景；復原「進階設定」按鈕與 `ShowLegacyAccessPage` 轉入舊版門禁「卡機」子頁；`AccessWindowContractTests` +1（共 43 條）→ App 1,399、.NET 7,808（乾淨 clone 7,803），覆蓋率沿用 §416 重測。
- 門禁全量回歸與覆蓋率重測（§416）：11 專案全量回歸全綠（.NET 7,806：Alarms 696／Api 623／App 1,397／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 803／Storage 2,072；乾淨 clone 7,801）＋ vitest 109 檔 764，合併覆蓋率重測 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；`AccessWindowContractTests` +1（共 42 條）後 App 1,398、.NET 7,807（乾淨 clone 7,802）；`docs/ACCESS-REDESIGN.md` 補 §406–§415 地圖卡機成果摘要，`docs/PERFORMANCE-BASELINE.md` 記 §416 基準狀態；App Release 重新建置並重啟。
- 區域全開（§415）：地圖新增 `MapRegionOpenButton`、Ctrl+點選與 Shift+拖曳框選（`SelectRing`／`SelectDoorsInMarquee`），`OnRegionOpenClicked` 二次確認後逐台 `PongeeAccessHost.OpenDoorAsync`，狀態列顯示成功／失敗台數與失敗原因；`I18n` 新增 7 個 `Map.Region*` 三語鍵；`MapDoorPinContractTests` +1（共 10 條），突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,806（App 1,397、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 卡機離線／心跳標記（§414）：`MapWindow` 新增 `AccessHeartbeatRepository` 查詢與 `PinView.OfflineMark`，心跳 `Online=false` 時圖釘半透明 0.45＋⚠＋灰框，tooltip 與狀態列顯示最後心跳；`I18n` 新增 `Map.DoorOfflineTip`／`Map.DoorOfflineStatus` 三語；無心跳資料視為未知不誤判；`MapDoorPinContractTests` +1（共 9 條），突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,805（App 1,396、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 進出紀錄視窗強化（§413）：`MapWindow.ShowDoorRecords` 加卡號／放行拒絕／日期範圍篩選、`BuildDoorRecordsCsv` 匯出五欄 CSV（UTF-8 BOM、`access.eventsComment` 首行註解）、`OpenDoorRecord` 雙擊 2 分鐘內開 `LiveWindow.ShowFor` 否則以事件時間開 `PlaybackWindow`；`I18n` 新增 15 鍵三語；`MapDoorPinContractTests` +1（共 8 條），突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,804（App 1,395、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 地圖卡機圖釘刷卡閃爍與資訊徽章（§412）：`MapWindow` 新增 `_doorFlashTimer`／`FlashDoorPin`／`OnDoorFlashTick`／`StopDoorFlash`，新 `door_events` 白框＋放大閃爍；卡機圖釘旁新增徽章顯示卡機名稱／最後刷卡時間／卡號（放行綠／拒絕紅，無紀錄隱藏）；`I18n` 新增 `Map.DoorBadge` 三語；`MapDoorPinContractTests` +1（共 7 條），突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,803（App 1,394、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 移除舊版門禁介面並補齊卡機表單（§411）：`AccessWindow` 移除「進階設定」按鈕、`OpenAdvancedSettings`／`OnAdvancedSettingsClicked`；`SettingsWindow.OpenAccessWindow` 不再接舊頁、移除 `ShowLegacyAccessPage`；新版卡機管理抽屜補上攝影機綁定、開門秒數、比對旗標、時段／不管制／自動開門群組、一進一出與重複讀卡間隔；`AccessWindowContractTests` 更新 3 條測試，Release 建置 0 警告／0 錯誤，.NET 7,802（App 1,393、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 門禁進階設定按鈕修正（§410）：`OnAdvancedSettingsClicked` 關窗後以 `Dispatcher.BeginInvoke` 切舊版頁；`ShowLegacyAccessPage` 直接開「卡機」子頁、捲回頂端並暫時 Topmost 帶到前景，修正點「進階設定」看不到卡機清單與攝影機下拉；`AccessWindowContractTests` 更新 4 條斷言，突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,802（App 1,393、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 地圖卡機圖釘與攝影機連動（§409）：卡機圖釘左鍵以 `AccessDoor.CameraChannelId` 開 `LiveWindow.ShowFor` 即時畫面（未綁定／失敗在狀態列說明）；右鍵選單新增「看最近一次刷卡回放」，查最新 `door_events` 的 `occurred_at_utc` 開 `PlaybackWindow`（無紀錄／未綁攝影機顯示提示）；三語新增 8 鍵；`MapDoorPinContractTests` +1（共 6 條），突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,802（App 1,393、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 地圖圖釘套用 EMap 圖示（§408）：複製 QCV8001 `images1/EMap/obj` 的 camera／door／DI／DO 圖示到 `Assets/Map`，新增 `MapPinIcons` 以 `ImageBrush` 套在 `MapWindow`／`MapEditorWindow` 圖釘，卡機狀態切換 normal／granted／denied，缺檔退回色塊；`MapDoorPinContractTests` +1（共 5 條），突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,801（App 1,392、Shared 803、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 地圖卡機圖釘資料庫約束升級（§407）：修正舊 `map_devices` CHECK 只允許 `camera`／`io` 造成放置卡機圖釘 `SQLite Error 19`；`SqliteStore` 建表 CHECK 加入 `door`，`Initialize` 無條件呼叫 `EnsureMapDevicesSchema` 以交易重建表並保留既有圖釘；`MapRepositoryTests` +2，突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤，.NET 7,800（App 1,391、Storage 2,072）／vitest 109 檔 764，覆蓋率沿用 §400。
- 門禁視窗 UIAutomation 實機驗證與鍵盤修正（§403）：實際操作設定中心側欄開新版 `AccessWindow`、26 頁切換、抽屜開關、Esc／Enter、群組摺疊與導覽方向鍵；修正群組摺疊時上下鍵卡住（`VisibleNavButtons()` 只走可見按鈕）與表格 Enter 被視窗快捷鍵搶走（`OnWindowKeyDown` 先排除 `PageGrid.IsKeyboardFocusWithin`）；突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤；`AccessWindowContractTests` +2（共 41 條），.NET 7,798（App 1,391、Shared 803）／vitest 109 檔 764，覆蓋率沿用 §400。
- 門禁視窗尺寸夾入工作區（§404）：新增 `HeliVMS.Shared.WindowFitPlanner` 與桌面 `WindowFit.ClampToWorkArea(Window)`，在 `AccessWindow` 建構子把視窗寬高與最小尺寸夾進 `SystemParameters.WorkArea`、`WindowStartupLocation=Manual` 置中，修正 1128×704 DIP 工作區下 1280×820 視窗超出畫面、標題列無法操作；`WindowFitPlannerTests` +9、`AccessWindowContractTests` +1（共 39 條），.NET 7,790（App 1,383、Shared 803）／vitest 109 檔 764，覆蓋率沿用 §400。
- 門禁視窗開啟修正（§402）：`AccessWindow.xaml` 根元素改用 `{DynamicResource Access.Bg}`／`{DynamicResource Access.Text}`（原本 `{StaticResource}` 在 `<Window.Resources>` 合併 `AccessTheme.xaml` 前就解析，`new AccessWindow()` 丟 `XamlParseException` 被全域例外處理吞掉，現場症狀是設定中心點「門禁」沒反應）；`AccessWindowContractTests` +1（共 38 條），.NET 7,780（App 1,382）／vitest 109 檔 764，覆蓋率沿用 §400。
- 門禁入口修正（§401）：設定中心側欄「門禁」直接開啟新版 `AccessWindow`（26 頁／3 分組），舊 `PageAccess` 降為「進階設定」入口並保留心跳／解析器／攝影機綁定等設定；`AccessWindowContractTests` +3（共 37 條），.NET 7,779（App 1,381）／vitest 109 檔 764，覆蓋率沿用 §400。
- 門禁覆蓋率補強（§400）：8 個 Access*／Pongee* 檔補 19 條不需硬體的測試，.NET 7,776／vitest 109 檔 764，合併覆蓋率 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823），門禁範圍 98.8%／91.8%。
- 門禁收尾重測（§399）：11 專案全綠（.NET 7,756／vitest 109 檔 764）、合併覆蓋率 96.2% 行／87.8% 分支、`bin` 輸出確認跟得上原始碼。
- Web 門禁頁首 i18n 與單塊整列（§398）：頁首群組名改走 `t()`、語言切換重繪、單一可見區塊跨整列。
- Web 門禁頁面結構收尾（§397）：共用頁首工具列（群組名＋頁碼）與卡片網格包住 65 個 `.access-block`、區段標題與 `.row-form` 工具列統一樣式。
- Web 門禁視覺重設計（§396）：`styles.css` 新增 `#panel-access` 深色主題（Brand 色票）、導覽 active／摺疊／焦點框、卡片與表格 hover、輸入框樣式。
- 門禁建置輸出驗證（§395）：Release 建置更新正式 bin、確認 baml 與主題資源、STA harness 實建 AccessWindow（26 頁／3 組／摺疊可切換）。
- 門禁收尾全量回歸＋覆蓋率重測（§394）：11 專案全綠、合併覆蓋率 96.2% 行／87.7% 分支、成果摘要數字更新。
- 門禁 Web／桌面操作對等表（§393）：`docs/ACCESS-REDESIGN.md` §12.2 十列對照表與契約測試守門。
- 門禁導覽摺疊代號跨端一致（§392）：Web／桌面共用同一組群組代號與對應儲存鍵（§12.1 記明）、桌面鍵盤提示補 tooltip、跨端一致性契約測試。
- 門禁導覽摺疊持久化與可聚焦標題（§391）：桌面群組摺疊存 `app_settings`（access.navCollapsed）、群組標題改可聚焦按鈕（Enter／Space 切換）。
- 門禁導覽群組摺疊與跨組方向鍵（§390）：Web 導覽標題可摺疊（aria-expanded＋localStorage）與左右鍵跨組；WPF 導覽標題可點擊摺疊、加鍵盤提示列與左右鍵跨組。
- 門禁導覽方向鍵（§389）：Web 左側欄 roving tabindex＋ArrowUp／ArrowDown／Home／End 環狀移動；WPF `AccessWindow` 導覽鈕支援 Up／Down／Home／End。
- Web 門禁鍵盤與無障礙對齊（§388）：切頁後焦點移到頁面標題、Esc 收合深連結面板、匯出鈕加 `aria-keyshortcuts`、刷卡記錄表加 `aria-label`；門禁鍵雙語缺鍵檢查。
- 門禁階段總結（§387）：`docs/ACCESS-REDESIGN.md` 加階段成果摘要表、`docs/REMAINING-WORK.md` 門禁條目收斂成只剩 pending-hardware。
- 門禁最後收尾（§386）：時間區多段時段編輯、卡片 CSV 匯入略過已存在卡號；全量回歸與覆蓋率重測。
- 門禁未齊項收尾（§385）：時間區時段區段取代與假日類型設定、報表欄位記在 `access.reportCols`；`docs/ACCESS-REDESIGN.md` §12／§12.1 更新；三語補 6 鍵。
- 門禁主題收尾（§384）：報表每日檔可選欄位、備份匯入可選 overwrite／skip／addonly、即時監看輪詢間隔可調；`docs/ACCESS-REDESIGN.md` 新增桌面 vs Web 26 頁對照表；三語補 5 鍵。
- 桌面門禁收尾二（§383）：卡片批次啟用／停用／刪除（目前表格列）；即時監看改每 2 秒輪詢本機新事件並插到表格最前面；全量回歸與覆蓋率重測。
- 桌面門禁最後兩塊（§382）：卡片 CSV 匯入（逐列新增並回報成功／錯誤列數）、工具頁模擬刷卡判定與控制器回應解碼預覽；三語補 7 鍵。
- 桌面門禁收尾（§381）：卡片展延選取卡有效迄日、報表每日日期檔匯出（依日分檔 `access-YYYYMMDD.txt`）；全量回歸與覆蓋率重測。
- 桌面門禁出勤排程與備份匯入（§380）：出勤記錄頁可設接收格式與排程並立即執行；維護頁可乾跑匯入、匯入設定備份與回滾快照；表格雙擊列聚焦抽屜；三語補 19 鍵。
- 桌面門禁表單抽屜與 Web 對齊三頁（§379）：編輯表單改右側抽屜（Esc 關閉、Enter 送出、表格 Enter 聚焦）、記錄查詢可設天數／筆數／卡號／放行、異常偵測排程設定與立即執行、維護頁匯出設定 JSON 與建立快照；三語補 11 鍵。
- 桌面門禁視窗 UI 重設計與補齊 5 頁寫入（§378）：新增 `AccessTheme.xaml` 主題（色票、按鈕、輸入框、卡片、表格、空狀態）；版面改為分組導覽＋頁標題列＋工具列（關鍵字過濾、列數徽章）＋卡片式表格；補上讀卡機參數／門密碼、定時切換讀卡模式、裝置模式、時間區類型、卡片↔門權限寫入表單；三語補 22 鍵。
- 桌面匯出首行註解推廣（§377）：所有桌面頁面的 CSV 匯出都帶首行註解（頁面識別碼／列數／匯出時間），沿用同一開關；全量回歸與覆蓋率重測。
- 桌面刷卡記錄匯出首行註解（§376）：桌面刷卡記錄頁可勾選是否在 CSV 第一行寫查詢條件註解（記在 app_settings）、匯出提示標示是否含註解；三語補 2 鍵。
- 桌面刷卡記錄近 N 天條件（§375）：桌面刷卡記錄頁可設定「近 N 天」（存 app_settings）、查詢加時間下限、匯出檔名帶天數與筆數上限；三語補 2 鍵。
- 桌面刷卡記錄上限與門檻設定檔（§374）：桌面刷卡記錄頁可設定並記住筆數上限（app_settings）、匯出前顯示列數提示與二次確認；效能門檻改讀 `benchmarks/thresholds.json`。
- 首行註解記憶確認與共用上限提示（§373）：`access-events-comment` 沿用共用鍵持久化並補 tooltip、`access-inquiry-limit`／`audit-limit` 共用筆數上限 tooltip；zh-TW／en 各補 1 鍵。
- Web 筆數上限記憶與匯出清零（§372）：刷卡記錄筆數上限記入 localStorage、匯出成功後自動清除未讀計數、上限輸入補說明 tooltip；zh-TW／en 各補 1 鍵。
- 效能門檻校正（§371）：`--quick` 重測 10 條基準、重建基線（`bench-compare.ps1 -UpdateBaseline`）、比較 OK 10／REGRESSION 0；`docs/PERFORMANCE-BASELINE.md` 更新基線與門檻表。
- 全量回歸與合併覆蓋率重測（§370）：11 專案＋vitest 全量回歸、合併覆蓋率重測、`scripts/verify-all.ps1 -SkipBenchmarks` 實跑驗證。
- 桌面門禁最後寫入（§369）：權限群組矩陣格設定／清除、電梯樓層繼電器對應新增／刪除與繼電器名稱清除；三語補 8 鍵。
- 桌面門禁寫入收尾（§368）：緊急全開／解除（二次確認）與訪客預約（新增／轉訪客卡／取消／刪除）表單；訪客頁表格加 Kind 欄同時列訪客卡與預約；三語補 20 鍵。
- 桌面門禁寫入續補四（§367）：反脅迫／區段卡號／個人門禁（新增／更新／刪除／清空全部）與訪客／臨時卡（發卡／更新／報到／離場／撤銷／刪除）表單；三語補 22 鍵。
- 桌面門禁寫入續補三（§366）：電梯／樓層群組（新增／更新／刪除、樓層繼電器命名、門對應樓層）與自動班別／告警時區（新增／更新／刪除）表單；三語補 19 鍵。
- 桌面門禁寫入續補二（§365）：權限群組（群組新增／更新／刪除＋成員新增／移除）、互鎖群組與門連動（新增／刪除）表單；三語補 17 鍵。
- 桌面門禁寫入續補（§364）：控制器（新增／更新／刪除）、門（新增／更新／刪除，控制器與方向下拉）、時段與假日（群組／時間區／假日新增刪除）表單；三語補 9 鍵。
- 桌面門禁寫入操作（§363）：「卡片與權限」與「人員基本資料」頁新增編輯表單（新增／更新／刪除、選列帶入、刪除前確認），走 Storage 倉儲 API；三語補 9 鍵。
- 桌面門禁管理視窗（§362）：`AccessWindow`＋`AccessPageCatalog` 把 Web 門禁左側欄 26 個頁面搬到 WPF（3 分組導覽、DataGrid、重新整理、匯出 CSV），資料直接走 HeliVMS.Storage 服務；設定中心「工具」卡新增門禁入口；三語補 95 鍵。
- 左側欄導覽標籤只用中文（§361）：門禁左側欄「人員基本資料」「定時切換讀卡模式」「電梯／樓層控制」「門禁設定備份」改用導覽專用鍵，中文不含 Pongee／JSON 英文字尾（頁面標題仍保留對照）。
- CSV 匯出快速鍵通用化（§360）：10 顆 CSV 匯出鈕掛 `data-csv-export`，Ctrl+Shift+E 觸發目前可見區塊的匯出鈕（刷卡記錄／卡片／出勤／查詢／異常／事件搜尋／訪客／稽核／資料庫維護）。
- Web 事件中心匯出範圍記憶與快速鍵（§359）：匯出範圍下拉記入 localStorage、Ctrl+Shift+E 觸發匯出（僅刷卡記錄頁可見時）、匯出鈕 tooltip 補說明；zh-TW／en 各補 1 鍵。
- Web 事件中心匯出範圍選項（§358）：`access-events-export-scope` 下拉可選「匯出表格列」或「匯出未讀事件」；暫停期間收到的即時事件保留最近 200 筆，未讀匯出檔名附 `-unread`；zh-TW／en 各補 6 鍵。
- Web 事件中心匯出前檢查（§357）：匯出 CSV 前檢查表格列數與暫停期間未讀數，於 `access-events-export-hint` 顯示提示；有未讀時檔名附 `pausedN` 後綴；zh-TW／en 各補 2 鍵。
- Web 事件中心狀態持久化與分頁標題未讀數（§356）：暫停狀態與未讀計數寫入 localStorage（重整後保留）、`document.title` 顯示未讀事件數（恢復或清零後還原）、新增清零按鈕；zh-TW／en 各補 2 鍵。
- Web 事件中心暫停／恢復與事件計數徽章（§355）：刷卡記錄頁 `access-events-live-toggle`（暫停／恢復即時更新，`aria-pressed`）與 `access-events-live-count` 徽章；暫停期間仍計數並提示、恢復時重新載入補齊；zh-TW／en 各補 5 鍵。
- CI 工作流程對應（§354）：`.github/workflows/ci.yml` 加 `--quick` 基準與 `bench-compare.ps1` 步驟、`skip_benchmarks`／`SKIP_BENCHMARKS` 略過條件與 §3.3 文件。
- 一鍵驗證腳本（§353）：`scripts/verify-all.ps1`（11 專案測試＋vitest＋`--quick` 基準＋門檻比較；`-SkipBenchmarks`／`-ThresholdPercent`）。
- 發布流程效能門檻整合（§352）：`docs/RELEASE-PROCESS.md` 發布檢查清單加入 `--quick`＋`scripts/bench-compare.ps1` 步驟與首次建線注意；版本契約測試同步。
- Web 門禁導覽／深連結／CSV 匯出開關、桌面匯出設定（§303–§328）；QctekLiveSession／QctekPlaybackSession／Media／Rtc／Recording／Alarms 覆蓋率補測。
- 卡號權限 allow／deny 中文化（允許／拒絕）與 PC-T100 用語修正（§329）。

### Changed

- `AccessConfigBackup.Tables` 同步納入 §331–§335 新增表（權限群組三表、`access_device_modes`、`access_parameter_drafts`、`access_download_jobs`、`access_download_job_items`、`access_login_records`、`access_record_formats`、`access_record_schedules`）。
- 資料庫 schema 由 v88 逐版遷移至 **v94**（P1–P6 至 v92，§439 門禁×IO×地圖整合四表升 v94；舊資料沿用，舊 API 不刪只加新端點／新頁面）。
- Web 導覽維持 3 個 `.access-nav-group` 群組與 `#access/<page>` 深連結；所有 HTML 插值經 `esc()`；i18n 僅 zh-TW／en 兩語系。
- `docs/ACCESS-REDESIGN.md` 補 P1–P6 總表、剩餘缺口 G1–G13 與 §338–§340 佔位紀錄；`docs/ARCHITECTURE.md` §21.1 計數與覆蓋率表持續校正。
- 發布檢查清單新增效能基準門檻步驟（`--quick`＋`scripts/bench-compare.ps1`，首次以 `-UpdateBaseline` 建立基線）。

### Fixed

- 修正 `AlarmEventChannelNullableTests` 版本斷言未同步（88 → 90 → 91 → 92）。
- 修正 Web 頁重複元素 id 與 `innerHTML` 跳脫契約問題（§332、§336、§338）。
- 修正樓層參數基準 FK 失敗（seed 頻道）與 WebApi 基準內容根目錄定位（§342）。

### Notes

- 所有需實機封包者一律以 `pending-hardware` 佔位（不實際下發硬體）；硬體／現場項目（序列埠、實機封包、WMI、WPF 人工驗收）維持待辦，詳見 `docs/ACCESS-REDESIGN.md` §11 與 `docs/REMAINING-WORK.md`。
- 尚未提供簽章安裝包與自動升級器；安裝／升級步驟見 `docs/RELEASE-PROCESS.md`。

[Unreleased]: https://github.com/js0935/HeliVMS/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/js0935/HeliVMS/releases/tag/v0.1.0
