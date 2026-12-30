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

- 註：`--inProcess` 會額外產生一個 `InProcessEmitToolchain` job（數字偏高，例如 WebApi 約 29.8 ms、Storage 約 4.92 ms），表中採用 `ShortRun` job 的數字；正式比較請固定同一 job 與機器。
- WebApi 基準以 `WebApplicationFactory<Program>` 啟動測試主機，內容根目錄自動定位到 `src/HeliVMS.WebApi`，使用暫存 DB 與測試金鑰授權，結束即刪檔。

## 已知限制

- 僅量測不需硬體的軟體路徑；序列埠、實機封包、真實 RTSP 串流與 WPF 視窗不在範圍。
- Media 基準只量測純解析（不啟動 ffprobe/ffmpeg 外部行程）。
- 事件串流基準（§350）量測 `/api/access/events/ws` 每個輪詢週期在 DB 端的工作（`MaxId`／`ListAfterId`），**不含 WebSocket 握手、幀傳輸與網路 I/O**；WebSocket 端對端成本需以實際連線量測。
- 基準數字受機器負載影響（Windows Defender、其他建置）；重跑時請避免同時跑測試或建置。
