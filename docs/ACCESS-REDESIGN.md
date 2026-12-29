# 門禁功能重設計（Web＋桌面）— 架構與分頁規劃

> 狀態：規劃稿（§330 起分階段實作）
> 原則：**舊資料直接沿用、舊 API 不刪、只加新端點／新頁面**；既有契約字串、三語系、CSV 匯出開關、深連結（`#access/<page>`）維持。

## 1. 目標

把原本 Pongee／Pegasus 門禁軟體的功能（見 2026-12-29 截圖盤點）完整對齊到 HeliVMS，並重新設計 Web 與桌面 UI：

- 卡機連線與型號（COM／TCP 經 PC-T100，型號能力表）
- 人員／卡片／部門／訪客
- 權限群組 TG1–TG10 矩陣（時段 1–8 × 門 1–4 × 樓層群組 × 多門一進一出）
- 時間區四類型（門禁／自動切換讀卡模式／卡鐘報時／不管制時段）＋假日月曆
- 卡機參數：**畫面先改草稿 → 按「參數設定」才逐筆下發**；參數查詢反向讀回
- 上傳動作：假日／時間區／自動切換讀卡模式時間區／不管制時段時間區／個人門禁資料
- 記錄查詢（今日／全部／依卡號／部門／日期／合併查詢／可通行卡／登入記錄）＋另存門禁記錄／考勤記錄＋自訂文字檔格式
- 即時進出記錄面板（卡號／員工代號／姓名／門名／開門狀態／進出狀況／日期／部門）
- 自動接收資料工作排程、自動校時、資料庫維護、事件與異常

## 2. 既有資源（沿用，不重寫）

- 資料層：`src/HeliVMS.Storage/Access*.cs`（`access_*` 表，schema 目前 v90）
- 傳輸／協定：`src/HeliVMS.Devices/Pongee/*`（ASCII 控制字元：`<05>DOaa`、`<06>DOaa`、`FE…G`、`HM…G` 等）
- 後端：`src/HeliVMS.WebApi/ApiEndpoints.cs` 的 `/api/access/*`
- Web：`src/HeliVMS.Web/index.html`、`app.js`、`i18n.js`（純靜態 SPA）
- 桌面：`src/HeliVMS.App/SettingsWindow.xaml(.cs)` 門禁分頁

## 3. 新增資料模型（只加表／欄位，不改舊表語意）

| 表／欄位 | 用途 |
|---|---|
| `access_device_models` | 卡機型號能力表（型號、卡號位數、卡號比對模式、支援時間區類型、讀頭進出、支援 F4 碼清單） |
| `access_time_zones` 加 `zone_type` | 時間區類型：`access`／`auto_switch`／`chime`／`free` |
| `access_permission_groups` + `access_permission_group_members` | TG1–TG10 權限群組與成員（卡號／員工／密碼） |
| `access_permission_group_matrix` | 群組 × 門 × 時段 1–8／全時段／合法／樓層群組／多門一進一出 |
| `access_parameter_drafts` | 卡機參數草稿（裝置、欄位、舊值、新值、狀態） |
| `access_download_jobs` + `access_download_job_items` | 下發工作與逐筆命令結果（命令、封包 hex、結果、原始回應、時間） |
| `access_login_records` | 登入記錄查詢（若既有稽核不足時） |

## 4. 新 API 端點草案（只加不刪）

- `GET /api/access/models`：型號能力表
- `GET/POST/PATCH/DELETE /api/access/permission-groups`、`.../{id}/members`、`.../{id}/matrix`、`POST .../{id}/upload`
- `GET /api/access/time-zones?type=`、`POST /api/access/time-zones/{id}/upload`
- `GET/PUT /api/access/devices/{id}/parameter-draft`、`POST /api/access/devices/{id}/parameter-apply`（回 job id）
- `GET /api/access/devices/{id}/parameter-query`（讀回現值）
- `GET /api/access/download-jobs/{id}`（逐筆結果）
- `GET /api/access/records/query`（今日／全部／卡號／部門／日期／合併）
- `POST /api/access/records/export`（門禁／考勤／自訂文字檔格式）
- `GET /api/access/login-records`
- `GET/PUT /api/access/polling-schedule`（自動接收資料工作排程）
- 舊 `/api/access/*` 全部保留。

## 5. 下發引擎（草稿 → 參數設定 → 逐筆送）

1. UI 編輯只改草稿（記憶體／`access_parameter_drafts`），不送封包。
2. 按「參數設定」→ 產生差異清單 → 轉命令計畫（每筆：命令、F4 code、逾時、重試次數）。
3. 執行器逐筆送出：半雙工一問一答，等回應（成功／無資料／逾時／未知），寫入 `access_download_job_items`。
4. 部分失敗：保留成功項目、失敗可重試；不把整批當成功。
5. 成功後才把草稿套回正式設定並寫稽核 `access.parameter.apply`。

## 6. 新 UI 分頁（Web 與桌面對齊）

1. **門禁總覽／即時監看**：即時進出記錄（卡號、員工代號、姓名、門名、開門狀態、進出狀況、日期、部門）＋右側明細
2. **人員與卡片**：人員、部門、卡號、有效期限、訪客、樓層權限
3. **權限群組**：TG 清單＋成員＋矩陣（全時段／時1–8／門1–4／樓層群組／多門一進一出）＋上傳個人門禁資料
4. **時間區與假日**：四類型時間區（時1–時8 × 星期勾選）＋假日月曆
5. **控制器與卡機**：連線設定（COM／TCP）、卡機清單、型號能力、參數設定（草稿→下發）、參數查詢、上傳假日／時間區／自動切換／不管制時段、重置／清除／開門／校時
6. **記錄查詢**：今日／全部／依卡號／部門／日期／合併查詢／可通行卡／登入記錄；另存門禁記錄／考勤記錄／自訂文字檔格式
7. **事件與異常**：事件記錄、異常刷卡、即時事件
8. **報表與考勤**：既有報表＋考勤記錄
9. **設定與維護**：自動接收資料工作排程、自動校時、資料庫維護、設定備份／匯入、使用者變更

## 7. 分階段實作

- **P1（§330）**：新導覽骨架＋門禁總覽／記錄查詢唯讀頁＋型號能力表端點＋記錄查詢端點（已完成：`AccessDeviceModels`、`/api/access/models`、`/api/access/records/query`、Web monitor／records-query 頁）
- **P2（§331）**：人員／卡片／部門＋權限群組 TG 矩陣（含上傳）（已完成：schema v89 權限群組三表、`/api/access/permission-groups*`、Web 人員卡片權限／權限群組頁；上傳目前回 pending-hardware）
- **P3（§332）**：時間區四類型＋假日月曆＋上傳（已完成：schema v90 時間區 `zone_type`、假日 `kind`、`access_device_modes` 表；`/api/access/time-zones*`、`/api/access/holidays/calendar`、`/api/access/holidays/{id}/kind`、`/api/access/devices/{id}/modes*`；Web 時間區與假日月曆／進出讀卡樓層管制頁；上傳皆回 pending-hardware）
- **P4（§333）**：卡機參數草稿＋下發引擎（逐筆結果）＋參數查詢
- **P5（§334）**：桌面新門禁視窗（同分頁）＋即時記錄面板
- **P6（§335）**：另存門禁／考勤記錄＋自訂文字檔格式＋自動接收排程＋登入記錄

## 8. 測試策略

- 每個新端點：Storage 測試（SQLite in-memory／temp）＋ Api 測試（WebApplicationFactory）
- 新 Web 頁：契約測試（原始碼契約＋既有 vitest 模式）＋i18n 三語鍵
- 下發引擎：假 `IPongeeTransport` 逐筆回應（成功／無資料／逾時／未知）＋部分失敗
- 新桌面視窗：原始碼契約＋i18n 棘輪；正式 WPF 仍需人工／實機
- 每階段跑受影響專案＋11 專案合併覆蓋率＋突變驗證
