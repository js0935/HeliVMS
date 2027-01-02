# HeliVMS 發布流程與安裝／升級路徑（§343）

> 本檔說明版本號來源、版本標籤與版本說明、發布檢查清單，以及安裝／升級／回滾步驟。硬體與現場項目（實機封包、序列埠、WMI、WPF 人工驗收）不在自動化範圍，發布前需人工確認。

## 1. 版本號與單一真相來源

- 版本號唯一來源：`Directory.Build.props` 的 `<Version>`（目前 **0.1.0**，Semantic Versioning `MAJOR.MINOR.PATCH`）。
- 所有 `.csproj` 繼承該版本（`src/`、`tests/`、`benchmarks/`），不要在各專案另外寫 `<Version>`。
- `CHANGELOG.md` 必須有對應版本段落（`## [x.y.z] - YYYY-MM-DD`），且與 `Directory.Build.props` 一致；由契約測試 `tests/HeliVMS.App.Tests/ReleaseVersionContractTests.cs` 把關。
- 版本標籤格式：`vMAJOR.MINOR.PATCH`（例如 `v0.1.0`），annotated tag，說明取自 `CHANGELOG.md` 對應段落。

## 2. 版本標籤與版本說明

使用 `scripts/release-tag.ps1`（預設只做檢查與輸出，不建立標籤）：

```powershell
# 檢查版本一致性並輸出此版本的 CHANGELOG 段落（不建標籤）
pwsh scripts/release-tag.ps1

# 確認無誤後建立 annotated tag（不 push）
pwsh scripts/release-tag.ps1 -CreateTag

# 推送標籤
git push origin v0.1.0
```

- 腳本會讀 `Directory.Build.props` 的 `<Version>`、比對 `CHANGELOG.md` 是否有 `## [<version>]` 段落，並把該段落輸出成版本說明（release notes）檔 `artifacts/release-notes-v<version>.md`（`artifacts/` 已在 `.gitignore`）。
- 版本說明格式：標題 `HeliVMS v<version>`＋`CHANGELOG.md` 對應段落（Added／Changed／Fixed／Notes）。

## 3. 發布檢查清單

1. `git status` 乾淨（除刻意未追蹤的本機檔案）；`QctekBackupSystemApiTests.cs` 等未追蹤檔案不得進版控。
2. 更新 `CHANGELOG.md`：把 `## [Unreleased]` 內容整理到新版本段落（Keep a Changelog 格式），補日期與比較連結。
3. 更新 `Directory.Build.props` 的 `<Version>`（與 CHANGELOG 一致）。
4. 跑 11 專案全量回歸＋合併覆蓋率（見 `docs/ARCHITECTURE.md` §21.1）與 `npm test -- --run`（Web vitest）；確認無失敗（已知偶發：`RecordingCapacityApiTests`、`Smartwall_Board_ReturnsCriticalHighlightCell`、`i18n.test.js` 逾時等，單獨重跑會過）。可用一鍵腳本 `scripts/verify-all.ps1`（見 §3.2）一次跑完 11 專案＋vitest＋基準比較。
5. 跑效能基準門檻檢查（見 §3.1）：`--quick` 快速模式＋`scripts/bench-compare.ps1` 比較基線，無 REGRESSION 才繼續。
6. 更新 `docs/ARCHITECTURE.md` §21.1 計數／覆蓋率、`docs/QCV8001-BEHAVIOUR-SPEC.md` 對應節、`README.md`、`docs/REMAINING-WORK.md`。
7. 建置發佈產物（見 §4）。
8. `pwsh scripts/release-tag.ps1 -CreateTag` 後 `git push origin v<version>`；push 後直接回報，不輪詢 CI。
9. 人工驗收：桌面 WPF 啟動、門禁頁右鍵選單（pending-hardware 佔位）、Web 門禁頁（3 導覽群組、深連結）。

### 3.1 效能基準門檻檢查（§351–§352）

1. 跑快速基準（in-process 短 job，產出 `BenchmarkDotNet.Artifactsesults\*-report.csv`）：

```powershell
dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick
```

2. 比較基線（預設 `Baseline=benchmarks\results\baseline`、`Current=BenchmarkDotNet.Artifacts\results`）：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\bench-compare.ps1
```

3. 首次建置注意：`benchmarks/results/` 已列入 `.gitignore`，新環境第一次沒有基線（結束碼 2）；先跑一次 `--quick`，再以 `-UpdateBaseline` 建立基線，之後才做比較：

```powershell
powershell -ExecutionPolicy Bypass -File scripts\bench-compare.ps1 -UpdateBaseline
```

4. 結束碼：`0`＝無回歸（OK／WARN／NEW）、`1`＝有 REGRESSION 或 MISSING（需檢查變更，確認合理後再 `-UpdateBaseline`）、`2`＝找不到輸入（尚未跑 `--quick` 或沒有基線）。門檻表與放寬項目（Media／WebApi 50%）見 `docs/PERFORMANCE-BASELINE.md`。

### 3.2 一鍵驗證腳本（§353）

```powershell
# 11 個 .NET 測試專案 → Web vitest → --quick 基準 → bench-compare 門檻比較
powershell -ExecutionPolicy Bypass -File scripts\verify-all.ps1

# 略過效能基準（例如只跑測試）
powershell -ExecutionPolicy Bypass -File scripts\verify-all.ps1 -SkipBenchmarks

# 自訂門檻（預設 25；Media／WebApi 仍以 bench-compare 內放寬 50% 為準）
powershell -ExecutionPolicy Bypass -File scripts\verify-all.ps1 -ThresholdPercent 20
```

- 依序跑 `HeliVMS.Alarms.Tests`、`HeliVMS.Api.Tests`、`HeliVMS.App.Tests`、`HeliVMS.Devices.Tests`、`HeliVMS.Licensing.Tests`、`HeliVMS.Media.Tests`、`HeliVMS.Qctek.Tests`、`HeliVMS.Recording.Tests`、`HeliVMS.Rtc.Tests`、`HeliVMS.Shared.Tests`、`HeliVMS.Storage.Tests`（`dotnet test -c Release`），再跑 `npm test -- --run`。
- 未加 `-SkipBenchmarks` 時跑 `benchmarks\HeliVMS.Benchmarks -- --quick` 後呼叫 `scripts\bench-compare.ps1`；若尚無基線（結束碼 2）會提示先執行 `-UpdateBaseline` 並略過門檻判定，不視為失敗。
- 任何步驟失敗（測試紅、vitest 紅、基準或門檻回歸）最後列出失敗項目並回結束碼 1；全部通過回 0。

### 3.3 CI 工作流程對應（§354）

`.github/workflows/ci.yml` 的步驟與 `scripts/verify-all.ps1` 對齊：

1. **Web unit tests**：`src/HeliVMS.Web` 下 `npm ci` → `npm test`（等價本機 `npm test -- --run`）。
2. **Setup ffmpeg／Verify ffmpeg**：安裝 ffmpeg 並確認 libx264（真實 ffmpeg 測試需要）。
3. **Probe self-tests**：`scripts/qcc-playback-probe.py --self-test`、`scripts/qcc-ui-selftest.ps1`。
4. **Restore (locked)／Build**：`dotnet restore HeliVMS.slnx --locked-mode`、`dotnet build HeliVMS.slnx -c Release --no-restore`。
5. **Test**：逐個跑 11 個測試專案（Api／Alarms／App／Devices／Licensing／Media／Qctek／Rtc／Recording／Shared／Storage）。
6. **Benchmark quick (--quick)**：`dotnet run -c Release --no-build --project benchmarks/HeliVMS.Benchmarks/HeliVMS.Benchmarks.csproj -- --quick`。
7. **Benchmark compare**：`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/bench-compare.ps1`；`benchmarks/results/` 不進版控，CI 首次沒有基線（結束碼 2）只提示並略過門檻判定，不視為失敗；結束碼 1 才讓 job 失敗。
8. **Upload test results**：上傳 `**/TestResults/**`（`if: always()`）。

- 略過基準條件：`workflow_dispatch` 的 `skip_benchmarks=true`，或 repo variable `SKIP_BENCHMARKS=true`；本機等價為 `scripts/verify-all.ps1 -SkipBenchmarks`。

## 4. 建置與發佈產物

```powershell
# 還原（CI 用鎖定模式）
dotnet restore HeliVMS.slnx --locked-mode

# 建置（警告視為錯誤）
dotnet build HeliVMS.slnx -c Release --nologo

# 發佈 WebApi（獨立 Kestrel 主機）
dotnet publish src\HeliVMS.WebApi\HeliVMS.WebApi.csproj -c Release -o artifacts\publish\webapi

# 發佈桌面（WPF，win-x64；未簽章）
dotnet publish src\HeliVMS.App\HeliVMS.App.csproj -c Release -r win-x64 --self-contained false -o artifacts\publish\desktop

# 發佈 Agent 服務
dotnet publish src\HeliVMS.Agent\HeliVMS.Agent.csproj -c Release -r win-x64 --self-contained false -o artifacts\publish\agent
```

- 目前**沒有簽章安裝包與自動升級器**（見 `docs/REMAINING-WORK.md` 發布流程條目）；以上為手動部署用發佈資料夾。
- 產物不含硬體驅動；序列埠／實機封包功能維持佔位（`pending-hardware`）。

## 5. 安裝路徑（首次安裝）

1. 解壓 `webapi`／`desktop`／`agent` 發佈資料夾到安裝目錄（例：`C:\Program Files\HeliVMS\`），資料目錄另設（例：`D:\HeliVMSData\`，含 `recordings/`、`snapshots/`、`backup/`）。
2. 設定資料庫路徑（`HELIVMS_DB`）與 WebApi 金鑰（依 `src/HeliVMS.WebApi` 既有設定；測試預設 dev key 不應用於正式環境）。
3. 匯入授權檔（設定中心→授權，或 WebApi 授權設定）。
4. 啟動 Agent 服務與桌面程式；桌面設定中心→儲存設定選擇錄影磁碟與保留空間。
5. 首次啟動會自動建立／遷移 SQLite schema 至 **v94**（舊庫沿用，`user_version` 自動升級；`EnsureAdditiveColumns` 補欄）。
6. 以 Web 門禁頁（3 導覽群組）與桌面門禁頁確認可登入；硬體命令一律 pending-hardware 佔位。

## 6. 升級路徑

1. 停止 Agent 服務與桌面程式（避免寫入中升級）。
2. 備份資料：`helivms.db`（含 `-wal`／`-shm`）與 `backup/`、`snapshots/`；可用桌面「設定備份與維護」或直接複製檔案。
3. 記下目前版本（`Directory.Build.props` 或發佈資料夾版本）與 DB schema 版本（`PRAGMA user_version`，v94）。
4. 以新發佈資料夾覆蓋程式檔（保留資料目錄與設定）。
5. 啟動程式：schema 由舊版自動遷移到 v94（新增表／欄皆為 additive；備份表清單同步新增 §331–§335 與 §439 的表——`access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones` 已於 §457 納入 `AccessConfigBackupRepository.Tables`；還原到新庫時參照 `io_channels`／`io_ports`／`maps` 的列會略過並計入 `SkippedRows`）。
6. 檢查 `docs/ACCESS-REDESIGN.md` §11 與 `CHANGELOG.md` 的 Notes：需實機封包項目仍為 pending-hardware。
7. 驗證：跑桌面與 Web 門禁頁、檢查稽核記錄、確認排程與自動備份設定仍生效。

## 7. 回滾路徑

1. 停止程式與 Agent。
2. 還原升級前備份的 `helivms.db`（與 `-wal`／`-shm`；先刪除現有 DB 檔再複製備份）。
3. 還原上一版程式檔（發佈資料夾備份）。
4. 啟動並確認 `PRAGMA user_version` 回到舊值（例如 v91／v92 之前）。
5. 若升級後已寫入新資料，回滾會遺失該段期間資料；請先匯出需要保留的記錄（Web／桌面報表或 `/api/access/login-records/export`）。

## 8. 版本歷史對照

- 目前版本：**0.1.0**（2026-12-30），涵蓋 §303–§475（門禁重設計 P1–P6、總收尾與佔位、全量回歸、效能基準、發布流程、門禁×IO×地圖整合 §438–§452、收尾 §453–§462、G10 序列埠軟體面 §463、地圖時間軸按鈕化 §464、設定中心可編輯下拉修正 §465、IO 連動規則欄位顯示修正 §466、可編輯下拉建議選項補回 §467、事件類型下拉在地化 §468、事件中心類型與說明欄在地化 §469、說明欄剩餘英文補完 §470、設定中心角色欄在地化 §471、全域殘餘代碼在地化巡檢 §472、人員基本資料匯入匯出 §473、人員日期預設 §474 與人員清單選列修正 §475）；目前基線 .NET 7,950（App 1,432、Storage 2,095、Api 635、Devices 512）＋ vitest 117 檔 788、合併覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）（§461 重測）、schema v94；§457 已把門禁×IO×地圖整合四表納入設定備份、§458 於 API 層驗證往返。
- 詳細條目見 `CHANGELOG.md`。
