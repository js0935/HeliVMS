# HeliVMS 效能基準（§342）

> 本檔記錄 `benchmarks/HeliVMS.Benchmarks`（BenchmarkDotNet）的可重跑基準與本機基線數字。基準只覆蓋不需硬體的路徑（Storage 查詢／錄影段寫入／Media 探測解析／WebApi 端點），硬體與現場項目一律跳過。

## 專案與指令

- 專案：`benchmarks/HeliVMS.Benchmarks/HeliVMS.Benchmarks.csproj`（已納入 `HeliVMS.slnx` 的 `/benchmarks/` 資料夾，附 `packages.lock.json`）。
- 套件：`BenchmarkDotNet` 0.14.0、`Microsoft.AspNetCore.Mvc.Testing` 10.0.5。
- 所有基準類別皆標 `[ShortRunJob]`（WarmupCount=3、IterationCount=3、LaunchCount=1）與 `[MemoryDiagnoser]`，避免跑太久。
- 目前類別：`StorageQueryBenchmarks`、`RecordingSegmentWriteBenchmarks`、`MediaProbeBenchmarks`、`WebApiEndpointBenchmarks`（`/api/access/models`、`/api/health`）、`HealthDiagnosticsBenchmarks`（§350）、`AccessEventStreamBenchmarks`（§350，`/api/access/events/ws` 每輪詢週期的 DB 工作）。
- 重跑（短 job；`--inProcess` 可避開 BenchmarkDotNet 產生暫存專案重建的等待）：

```powershell
dotnet build benchmarks\HeliVMS.Benchmarks\HeliVMS.Benchmarks.csproj -c Release
dotnet run -c Release --no-build --project benchmarks\HeliVMS.Benchmarks -- --filter "*" --inProcess
```

- 單類別重跑：`--filter "*StorageQueryBenchmarks*"`、`--filter "*RecordingSegmentWriteBenchmarks*"`、`--filter "*MediaProbeBenchmarks*"`、`--filter "*WebApiEndpointBenchmarks*"`、`--filter "*HealthDiagnosticsBenchmarks*"`、`--filter "*AccessEventStreamBenchmarks*"`。
- **快速模式（§351）**：`--quick` 會由 `BenchmarkEntry.NormalizeArgs` 展開成 in-process 短 job（`--inProcess --warmupCount 1 --iterationCount 3 --launchCount 1`），未指定 `--filter` 時預設跑全部：

```powershell
dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick
dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick --filter "*HealthDiagnosticsBenchmarks*"
```

- **比較工具（§351）**：`scripts/bench-compare.ps1` 解析 BenchmarkDotNet 產生的 `*-report.csv`（每個基準取 `ShortRun` job 的 `Mean`，自動換算成奈秒），與基線逐項比較；超過門檻回傳結束碼 1（CI 可據此擋下）：

```powershell
# 跑一次快速基準（產出 BenchmarkDotNet.Artifacts\results\*-report.csv）
dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick

# 第一次或確認要更新基線時（預設存到 benchmarks\results\baseline）
powershell -ExecutionPolicy Bypass -File scripts\bench-compare.ps1 -UpdateBaseline

# 之後比較目前結果與基線（預設 Baseline=benchmarks\results\baseline、Current=BenchmarkDotNet.Artifacts\results）
powershell -ExecutionPolicy Bypass -File scripts\bench-compare.ps1
```

  - 參數：`-Baseline <dir|file>`、`-Current <dir|file>`、`-ThresholdPercent <預設 25>`、`-UpdateBaseline`、`-ThresholdsFile <預設 benchmarks/thresholds.json>`（§374）。
  - **門檻設定檔（§374）**：放寬清單已從腳本移到 `benchmarks/thresholds.json`（`defaultPercent` 與 `overrides`，目前 4 項 Media／WebApi 放寬 50%），可版控調整；檔案不存在時全部走 `-ThresholdPercent`，明確指定 `-ThresholdPercent` 時覆蓋設定檔的 `defaultPercent`。
  - 狀態：`OK`（增幅 ≤ 門檻一半）、`WARN`（> 門檻一半且 ≤ 門檻）、`REGRESSION`（> 門檻或 `MISSING`）、`NEW`（基線沒有、目前新增）；結束碼 `0`＝無回歸、`1`＝有回歸／缺項、`2`＝找不到輸入。
  - 基線結果目錄 `benchmarks/results/` 已列入 `.gitignore`，不進版控。
- 較長的端點／DB 基準可加 `--warmupCount 1 --iterationCount 3 --launchCount 1` 縮短時間（§350 的量測即用此參數）。
- 也可用 `benchmarks/run-benchmarks.ps1` 一鍵重跑（預設 `--inProcess`；不加 `-InProcess` 時走標準 out-of-process，首次會多花 2–3 分鐘重建，可用 `--buildTimeout 600` 放寬）。
- 基準專案**不列入** .NET 測試方法計數與合併覆蓋率（不是測試專案，也不收集覆蓋率）；契約測試在 `tests/HeliVMS.App.Tests/PerformanceBenchmarkContractTests.cs`（確認專案納入方案、可建置、涵蓋清單與文件齊備）。

## 基線數字（本機，2026-12-30，`--inProcess`、ShortRunJob）

環境：Windows 11（10.0.26300），.NET SDK 10.0.201，.NET 10.0.5 X64 RyuJIT；BenchmarkDotNet 0.14.0。以下為 ShortRunJob 的 Mean（單次執行，僅供趨勢比較，非絕對保證）。

| 類別 | 基準 | Mean | Allocated | 備註 |
|---|---|---:|---:|---|
| Storage 查詢 | `StorageQueryBenchmarks.ListLoginRecords_2000Rows` | 4.57 ms | 37.6 KB | 2000 筆 `access_login_records`，查詢前 100 筆（排序＋limit） |
| 錄影段寫入 | `RecordingSegmentWriteBenchmarks.BeginAndCompleteSegment` | 473.6 µs | 3.98 KB | `SegmentRepository.BeginSegment`＋`CompleteSegment` 各一次（暫存 SQLite） |
| Media 探測 | `MediaProbeBenchmarks.ParseDuration` | 139.6 ns | 48 B | `MediaDurationProbe.Parse`（ffprobe 輸出解析，純 CPU） |
| Media 探測 | `MediaProbeBenchmarks.ParseFrameTimestamps` | 1.55 µs | 928 B | `FrameTimestamps.Parse`（12 行 `frame_time`） |
| WebApi 端點 | `WebApiEndpointBenchmarks.GetAccessModels` | 3.47 ms | 2.56 MB | 測試主機 GET `/api/access/models`（含測試授權與暫存 DB；§342 首次量測 7.22 ms，機器負載影響大） |
| WebApi 端點 | `WebApiEndpointBenchmarks.GetHealth` | 9.05 ms | 2.41 MB | 測試主機 GET `/api/health`（§347 擴充後的完整健康診斷，免金鑰） |
| 健康診斷 | `HealthDiagnosticsBenchmarks.GetReport` | 1.65 ms | 8.01 KB | `SystemHealthDiagnosticsService.GetReport()`：200 筆 alarm_events＋1 個錄影檔＋暫存 DB（磁碟／DB 大小／錄影保留／最近錯誤） |
| 事件串流 | `AccessEventStreamBenchmarks.MaxId` | 36.8 µs | 712 B | `DoorEventRepository.MaxId()`（1000 筆 door_events；`/api/access/events/ws` 每輪詢週期用） |
| 事件串流 | `AccessEventStreamBenchmarks.ListAfterId_Idle` | 82.6 µs | 1.36 KB | 無新事件時的 `ListAfterId(maxId, 100)`（回 0 列） |
| 事件串流 | `AccessEventStreamBenchmarks.ListAfterId_Backlog100` | 498.0 µs | 28.3 KB | 積壓 100 筆時的 `ListAfterId(maxId - 100, 100)` |

### 回歸門檻表（§351）

門檻為「目前 Mean 相對基線 Mean 的允許增幅」；`scripts/bench-compare.ps1` 預設 25%，下列四項機器雜訊較大放寬為 50%（腳本內 `$overrides`）。

| 基準 | 門檻 | §371 參考基線 | 備註 |
|---|---:|---:|---|
| `StorageQueryBenchmarks.ListLoginRecords_2000Rows` | 25% | 4.56 ms（§350 4.57 ms） | 2000 筆查詢前 100 筆 |
| `RecordingSegmentWriteBenchmarks.BeginAndCompleteSegment` | 25% | 411.1 µs（§350 473.6 µs） | Begin＋Complete 各一次 |
| `MediaProbeBenchmarks.ParseDuration` | 50% | 173.0 ns（§350 139.6 ns） | 奈秒級解析，雜訊大 |
| `MediaProbeBenchmarks.ParseFrameTimestamps` | 50% | 1.34 µs（§350 1.55 µs） | 同上 |
| `WebApiEndpointBenchmarks.GetAccessModels` | 50% | 2.22 ms（§350 3.47 ms、§342 7.22 ms） | HTTP／測試主機負載影響大 |
| `WebApiEndpointBenchmarks.GetHealth` | 50% | 9.63 ms（§350 9.05 ms） | 完整健康診斷 |
| `HealthDiagnosticsBenchmarks.GetReport` | 25% | 1.79 ms（§350 1.65 ms） | DB／磁碟／錄影／錯誤事件彙整 |
| `AccessEventStreamBenchmarks.MaxId` | 25% | 21.77 µs（§350 36.8 µs） | 串流每輪詢週期 |
| `AccessEventStreamBenchmarks.ListAfterId_Idle` | 25% | 72.93 µs（§350 82.6 µs） | 無新事件 |
| `AccessEventStreamBenchmarks.ListAfterId_Backlog100` | 25% | 560.0 µs（§350 498.0 µs） | 積壓 100 筆 |

- 註：`--inProcess` 會額外產生一個 `InProcessEmitToolchain` job（數字偏高，例如 WebApi 約 29.8 ms、Storage 約 4.92 ms），表中採用 `ShortRun` job 的數字；正式比較請固定同一 job 與機器。
- WebApi 基準以 `WebApplicationFactory<Program>` 啟動測試主機，內容根目錄自動定位到 `src/HeliVMS.WebApi`，使用暫存 DB 與測試金鑰授權，結束即刪檔。

## §371 效能門檻校正（2026-12-30，`--quick` 重測）

- 指令：`dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick`（等價 `--inProcess --warmupCount 1 --iterationCount 3 --launchCount 1`，未給 `--filter` 時跑全部 6 個類別、10 條基準；實測 20 個 job 約 6 分 21 秒）。
- 環境：Windows 11（10.0.26300.10253），.NET SDK 10.0.201，.NET 10.0.5 X64 RyuJIT AVX-512；BenchmarkDotNet 0.14.0；`ShortRun` job 的 Mean（單次執行，僅供趨勢比較）。
- 基線更新與比較：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\bench-compare.ps1 -UpdateBaseline
powershell -ExecutionPolicy Bypass -File scripts\bench-compare.ps1
```

  - `-UpdateBaseline`：已更新基線（6 個 CSV）到 `benchmarks/results/baseline`（該目錄在 `.gitignore`，各環境自行建立）。
  - 比較結果：**OK 10／WARN 0／REGRESSION 0**，結束碼 0（十項 Delta 皆 0.0%，因基線即本次結果）。

### §371 重測基線（`--quick`、ShortRunJob）

| 類別 | 基準 | Mean | Allocated | 與 §350 差異 |
|---|---|---:|---:|---|
| Storage 查詢 | `StorageQueryBenchmarks.ListLoginRecords_2000Rows` | 4.56 ms | 36.7 KB | 持平（4.57 → 4.56 ms） |
| 錄影段寫入 | `RecordingSegmentWriteBenchmarks.BeginAndCompleteSegment` | 411.1 µs | 3.98 KB | 較快（473.6 → 411.1 µs） |
| Media 探測 | `MediaProbeBenchmarks.ParseDuration` | 173.0 ns | 48 B | 較慢（139.6 → 173.0 ns，奈秒級雜訊） |
| Media 探測 | `MediaProbeBenchmarks.ParseFrameTimestamps` | 1.34 µs | 928 B | 較快（1.55 → 1.34 µs） |
| WebApi 端點 | `WebApiEndpointBenchmarks.GetAccessModels` | 2.22 ms | 2.42 MB | 較快（3.47 → 2.22 ms） |
| WebApi 端點 | `WebApiEndpointBenchmarks.GetHealth` | 9.63 ms | 2.44 MB | 略慢（9.05 → 9.63 ms） |
| 健康診斷 | `HealthDiagnosticsBenchmarks.GetReport` | 1.79 ms | 8.01 KB | 略慢（1.65 → 1.79 ms） |
| 事件串流 | `AccessEventStreamBenchmarks.MaxId` | 21.77 µs | 712 B | 較快（36.8 → 21.77 µs） |
| 事件串流 | `AccessEventStreamBenchmarks.ListAfterId_Idle` | 72.93 µs | 1.36 KB | 較快（82.6 → 72.93 µs） |
| 事件串流 | `AccessEventStreamBenchmarks.ListAfterId_Backlog100` | 560.0 µs | 28.3 KB | 略慢（498.0 → 560.0 µs，+12.4%，仍在 25% 門檻內） |

- 全部十項都在門檻內（最大變動是 `ListAfterId_Backlog100` 的 +12.4%，未達 25%）；門檻值與放寬項目（Media／WebApi 50%）未調整。
- 注意：`--quick` 的 `InProcessEmitToolchain` job 數字與 `ShortRun` 差異大（例如 GetHealth 3.33 ms vs 9.63 ms、GetAccessModels 2.22 ms vs 2.22 ms），比較時務必固定同一 job（`bench-compare.ps1` 只取 `ShortRun`）。

## §416 全量回歸與覆蓋率重測狀態（2027-01-01）

- §416 為門禁地圖卡機 §406–§415 收尾，變更集中在 WPF `MapWindow`／`MapEditorWindow`、`Assets/Map` 圖示與 `map_devices` CHECK 升級，未更動本基準專案量測的 Storage 查詢／錄影段寫入／Media 探測／WebApi 端點／健康診斷／事件串流路徑。
- 效能基準數字沿用 §371 重測（10 條基準、門檻表不變）；本次未重跑 BenchmarkDotNet。
- 全量回歸與覆蓋率（非效能基準口徑）：11 專案全綠、.NET 7,806（App 1,397；乾淨 clone 7,801）＋ vitest 109 檔 764；合併覆蓋率重測 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；本節契約測試 +1 後 App 1,398、.NET 7,807（乾淨 clone 7,802）。

## §454 合併覆蓋率重測狀態（2027-01-02）

- §454 只重測 .NET 合併覆蓋率（§438–§452 門禁×IO×地圖整合與 §453 全量回歸之後），未更動效能基準量測的 Storage 查詢／錄影段寫入／Media 探測／WebApi 端點／健康診斷／事件串流路徑。
- 效能基準數字沿用 §371 重測（10 條基準、門檻表不變）；本次未重跑 BenchmarkDotNet。
- 合併覆蓋率重測（非效能基準口徑）：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；量測口徑同 §400／§416（coverlet `XPlat Code Coverage` 11 專案合併 cobertura，App／Web JS 不計）。
- 測試計數維持 §453：.NET 7,912（Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084；乾淨 clone 7,907）＋ vitest 115 檔 783。
- §455 為 UIAutomation 實機驗收（無程式碼與效能變更）、§456 為文件一致性巡檢（無程式碼變更）、§457 把門禁×IO×地圖整合四表納入設定備份（Storage +4 測試 → Storage 2,088、.NET 7,916、乾淨 clone 7,911；效能路徑未變）；§458 為 API 端點層備份測試（Api +3 → Api 635、.NET 7,919、乾淨 clone 7,914；無效能變更）；§459 為 Web 設定備份頁接新表（vitest +1 檔 +3 → 116 檔 786；無效能變更）；§460 為全量回歸（11 專案＋vitest 116 檔 786 全綠、無產品程式碼變更、僅修 `RecordingCapacityApiTests` 時序容忍度；效能基準與覆蓋率數字沿用本節與 §454）。
- §461 合併覆蓋率重測（同 §454 方式、11 專案 11 份 cobertura）：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；§457–§459 新程式碼 `AccessConfigBackup.cs` 237/246（96.3%）／84/97（86.6%）、`AccessConfigSnapshots.cs` 92.5%／98.6%、`AccessConfigDiff.cs` 96.0%／91.5%、`ApiEndpoints.cs` 98.6%／86.5%、`WebApiHost.cs` 97.8%／76.3%；無程式碼與效能變更，測試計數維持 .NET 7,919 ＋ vitest 116 檔 786。
- §462 為系列收尾（重建／重啟 App 與文件收尾，無程式碼與效能變更）；效能基準與覆蓋率數字沿用本節與 §461。
- §475 門禁人員清單選列部門轉型修正（錯誤修正，無效能基準變更）；測試計數更新為 .NET 7,950（App 1,432）＋ vitest 117 檔 788。
- §474 人員基本資料日期預設（UI 預設值，無效能基準變更）；測試計數更新為 .NET 7,949（App 1,431）＋ vitest 117 檔 788。
- §473 人員基本資料匯入匯出（CSV 解析／編碼，無效能基準變更）；測試計數更新為 .NET 7,948（App 1,430、Storage 2,095）＋ vitest 116 檔 786。
- §472 警報管理器類型欄與全域殘餘代碼在地化（顯示字串對照，無效能基準變更）；測試計數更新為 .NET 7,943（App 1,429）＋ vitest 116 檔 786。
- §471 設定中心角色欄在地化（字串對照，無效能基準變更）；測試計數更新為 .NET 7,942（App 1,428）＋ vitest 116 檔 786。
- §470 事件中心說明欄剩餘英文補完（詞條與詳情格式，無效能基準變更）；測試計數更新為 .NET 7,941（App 1,427、Storage 2,091、Alarms 722）＋ vitest 116 檔 786。
- §469 事件中心類型與說明欄在地化（顯示字串對照，無效能基準變更）；測試計數更新為 .NET 7,939（App 1,427、Storage 2,090、Alarms 721）＋ vitest 116 檔 786。
- §468 設定中心事件類型下拉在地化（字串對照，無效能基準變更）；測試計數更新為 .NET 7,933（App 1,426）＋ vitest 116 檔 786。
- §467 設定中心可編輯下拉建議選項補回（下拉清單補值，無效能基準變更）；測試計數更新為 .NET 7,932（App 1,425）＋ vitest 116 檔 786。
- §466 IO 連動規則欄位顯示異常修正（UI 寬度與前景調整，無效能變更）；測試數維持 .NET 7,931（App 1,424）＋ vitest 116 檔 786。
- §465 設定中心可編輯下拉空白修正（UI 範本修正，無效能變更）；測試計數更新為 .NET 7,931（App 1,424）＋ vitest 116 檔 786。
- §464 地圖事件時間軸改成按鈕控制（UI 調整，無效能基準變更）；測試數維持 .NET 7,930 ＋ vitest 116 檔 786。
- §463 G10 序列埠軟體面：新增 `PongeeSerialPortContractTests` 11 條（Devices 512、.NET 7,930、乾淨 clone 7,925；無產品程式碼與效能變更）；效能基準與覆蓋率數字沿用本節與 §461。

## 已知限制

- 僅量測不需硬體的軟體路徑；序列埠、實機封包、真實 RTSP 串流與 WPF 視窗不在範圍。
- Media 基準只量測純解析（不啟動 ffprobe/ffmpeg 外部行程）。
- 事件串流基準（§350）量測 `/api/access/events/ws` 每個輪詢週期在 DB 端的工作（`MaxId`／`ListAfterId`），**不含 WebSocket 握手、幀傳輸與網路 I/O**；WebSocket 端對端成本需以實際連線量測。
- 基準數字受機器負載影響（Windows Defender、其他建置）；重跑時請避免同時跑測試或建置。
