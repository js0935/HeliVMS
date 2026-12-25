# 現場驗證清單（2-2／2-3／1-5／D-1～D-12）

> 2026-12-15。這幾項的程式都已完成並有測試，但**沒有實機／實人看過就不能收案**（見
> `docs/REMAINING-WORK.md` §3）。每張單都寫了：前置、步驟、成功信號、失敗時要抓什麼。
> 0-1（QCC 跳躍定格）的操作單在 `docs/QCC-A1-REPRO-PLAYBOOK.md`。
>
> **2026-12-16 操作員已完成**：§1（2-2 服務切換，含停止→桌面接手）、§2（2-3 雙螢幕拼接）、§3（1-5 音軌實聽）、§7（D-4 地圖編輯器）。
> 待完成：§4～§6（D-1 QCC 多分割目視、D-2 設定中心 v2、D-3 IO 頁）、§8～§15（D-5 事件規則截圖與 DO 跟隨、
> D-6 ADAM／CHIYU DO 實機、D-7 PTZ 巡航排程、D-8 事件規則執行動作群組、D-9 軌跡巡航、D-10 服務端事件錄影、D-11 桌面遠端節點回放，2026-12-19～21 新增；D-12 設備影像調整，2026-12-23 新增）。

---

## 1. 2-2 Windows 服務錄影切換（需管理員）

**前置**：同一台機器上有 `HeliVMS.App.exe` 與 `HeliVMS.Agent.exe`（同一個目錄，或發佈腳本放在
`agent\` 子目錄的那一份；`scripts/publish-desktop.ps1` 2026-12-15 起會一起發佈 Agent。
用 dev build 目錄時把 `src\HeliVMS.Agent\bin\Release\net10.0-windows\` 的內容複製到
`src\HeliVMS.App\bin\Release\net10.0-windows\agent\`——少了它按「安裝服務」會直接顯示
「找不到 HeliVMS.Agent.exe」，不會建出一條起不來的服務）；資料根目錄可寫。
**桌面 App 用一般權限開即可**（2026-12-16 起按「安裝／卸載／啟動／停止」會跳 UAC 由你按「是」；
按「否」顯示「已取消（未取得管理員確認）」；想避免每次跳 UAC 才用管理員身分開 App）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 0 | （一鍵自檢）系統管理員 PowerShell：`powershell -ExecutionPolicy Bypass -File scripts\verify-agent-service.ps1` | 腳本會做 1～4、6～7 步並把 `sc` 輸出與心跳寫到 `%TEMP%\helivms-agent-verify.txt`（注意：會真的開錄約 40 秒，結尾自動停用並卸載） |
| 1 | 設定中心 → 「Windows 服務（背景錄影）」→ 狀態列 | 顯示「服務狀態：未安裝（由桌面錄影）」或「已停止」 |
| 2 | 按「安裝服務」 | 狀態列出現「服務已安裝」；`sc query HeliVMS.Agent` 看得到 `STATE : 1 STOPPED`；`sc qc HeliVMS.Agent` 的 `BINARY_PATH_NAME` 指到 `HeliVMS.Agent.exe`、`START_TYPE : 2 AUTO_START` |
| 3 | 按「啟動服務」 | 狀態列「服務已啟動（已接管錄影）」＋「服務狀態：執行中」；`sc query HeliVMS.Agent` → `STATE : 4 RUNNING` |
| 4 | 等 1 分鐘，看錄影索引（`segments` 表） | 新段照常產生（`recording.heartbeat` 的 `ProcessId` 是服務的 PID，不是桌面） |
| 5 | **關閉桌面 App**，等 2–3 分鐘 | 索引仍持續長新段（＝關桌面仍錄）；`recording.heartbeat` 的 `UpdatedUtc` 仍在更新 |
| 6 | 重開桌面 → 設定中心按「停止服務」 | 狀態列「服務已停止（桌面將在下一輪接管錄影）」；30 秒內桌面開始錄（心跳 `ProcessId` 變回桌面） |
| 7 | 按「卸載服務」 | 狀態列「服務已卸載」；`sc query HeliVMS.Agent` 回 **1060** |

**失敗時要抓**：設定中心狀態列的代碼與文字（5＝非管理員、1073＝已存在、1060＝未安裝、1062＝未啟動）、
`sc query HeliVMS.Agent` 全文、`%TEMP%\helivms-*.log` 與服務的事件檢視簿（`HeliVMS.Agent` 來源）。
**注意**：桌面與服務**同時**在跑時只有一個擁有者（租約優先序：服務 2 ＞ 桌面 1）——若兩邊都在錄（索引出現重複段），
把 `segments` 該分鐘的列與兩個 `ProcessId` 一起抓回來。

### 1.1 服務停止後若還看到 ffmpeg 沒收（2026-12-16）

舊版服務停止時 `Task.Delay` 的取消例外會跳過收尾，留下孤兒 ffmpeg（父行程是已停掉的服務 PID，屬 LocalSystem，
一般帳號砍不掉）；新版（`96f65bb` 起停止收尾在 `finally`、`9714c42` 起啟動時清孤兒）不會再發生。
既有孤兒用管理員腳本收：

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 系統管理員 PowerShell：`powershell -ExecutionPolicy Bypass -File scripts\cleanup-orphan-ffmpeg.ps1`（只列出） | 列出 `pid=… parent=… ffmpeg.exe`；parent 是**已停掉**的服務 PID 才會列，服務／桌面正在錄的不列 |
| 2 | 同一支加 `-Kill`：`powershell -ExecutionPolicy Bypass -File scripts\cleanup-orphan-ffmpeg.ps1 -Kill` | 「已終止 N / N 個孤兒」；再跑一次第 1 步 → 「沒有孤兒 ffmpeg／ffprobe。」 |
| 3 | 等一輪調和（30 秒） | 服務的 12 路 ffmpeg 重新連上、`segments` 繼續長；`D:` 空間不再被孤兒佔用 |

**失敗時要抓**：腳本輸出與 `%TEMP%\helivms-orphan-ffmpeg.txt`、`Get-CimInstance Win32_Process -Filter "Name='ffmpeg.exe'"`
的 `ProcessId`／`ParentProcessId` 清單。

---

## 2. 2-3 智慧牆多螢幕拼接（需雙螢幕）

**前置**：Windows 顯示設定為「延伸這些顯示器」、兩台同解析度（或不同也行，但先記下來）；
智慧牆視窗裡有一個版面、至少一個方塊（其中**至少一個方塊跨兩欄**，例：2 欄 1 列、方塊 `colSpan=2`）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 智慧牆視窗 → 選版面 → 按「拼接輸出」 | 狀態列「已鋪到 N 面螢幕（每面只畫自己那一塊）」；每面螢幕各出現一個無邊框視窗、蓋滿整面 |
| 2 | 看跨兩欄的那個頻道 | 左螢幕是**左半**、右螢幕是**右半**，接縫處對得起來；**不是**兩邊各一份完整畫面、也不是一邊黑 |
| 3 | 看只落在單一螢幕的方塊 | 只在該螢幕出現，位置與大小正確 |
| 4 | 等 5 秒 | 每一格有影像在動（子碼流解碼）；同一頻道跨兩台時**只解一次**（工作管理員只有一條 ffmpeg 對應它） |
| 5 | 按任一面右上角 ✕（或 Esc） | 所有拼接視窗一起關掉（不留半份畫面） |
| 6 | 再按一次「拼接輸出」，然後關掉智慧牆視窗 | 拼接視窗跟著收掉 |

**失敗時要抓**：截圖（兩面各一張，含接縫）、Windows 顯示設定（縮放比例、解析度、排列）、
智慧牆狀態列文字、`%TEMP%\helivms-live.log`。**已知限制**：拼接牆只畫方塊位置與頻道名（沒有解碼來源時）。

---

## 3. 1-5 Web 即時監看音軌實聽

**前置**：一台有麥克風（或音源）的攝影機、瀏覽器（Chrome／Edge）、Web 主控台已登入、授權含對應功能。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 開即時監看 → 工具列「聲音」鈕 | 鈕變藍（`aria-pressed=true`） |
| 2 | 聽 | 有聲音、與畫面同步（延遲 < 1 秒可接受） |
| 3 | 再按一次「聲音」 | 靜音，鈕回白 |
| 4 | 換一台**沒有麥克風**的攝影機，按「聲音」 | 不出現破音／不卡住；可以正常靜音切回（`AudioPresenceProbe` 應該擋掉無音軌的） |
| 5 | 切到截圖頁的 `<video>` | 聲音狀態一致（預設靜音） |

**失敗時要抓**：瀏覽器 console（WebRTC／Opus 錯誤）、`/api/stream/{id}/whep` 的 answer SDP（是否含 `m=audio`／`a=sendonly`／`opus/48000/2`）、
`%TEMP%\helivms-live.log`。

---

## 4. D-1 QCC 多分割遠端回放目視

**前置**：QCC 連上 HeliVMS 的 NEMO 埠；索引裡該時段有錄影（`status='final'`）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | QCC 開 4 分割、每格選不同頻道 → 回放 → 播放 | 每一格都有畫面；各格 OSD 時刻一致 |
| 2 | 拖進度條往前／往後／跨段／跨小時 | 畫面跟著跳、**不定格**（若定格 → 走 `docs/QCC-A1-REPRO-PLAYBOOK.md` 0-1） |
| 3 | 播完一段 | 自動接下一段（不黑屏、不重播同一段） |
| 4 | 關掉一格再開 | 同一條連線回到命令模式後再播得起來（A7：收檔不回 OK） |

**失敗時要抓**：`%TEMP%\helivms-qctek-playback.log`（`PB #N` 速率行、`seek=`／`重開=`／`跳段=`、關閉行的「最後一格…最後命令=」）、
`%TEMP%\helivms-qctek.log`、QCC 端日誌、畫面截圖。

---

## 5. D-2 設定中心 v2 目視

**前置**：1366×768 與最大化各看一次；三語（繁中／簡中／英文）各切一次。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 每個分頁由上滾到下 | 沒有被視窗邊緣裁掉的按鈕／文字；右側或整頁可滾動（`SettingsContentScroll`） |
| 2 | 切三語 | 標題、標籤、提示、按鈕全部換語；沒有英文殘留或問號（`?key`） |
| 3 | 縮到 1366×768 | 表單欄位不被擠成一個字高；長標籤不截斷 |
| 4 | 「Windows 服務」卡片 | 狀態列與按鈕文字在三語都完整（2-2 新增） |

**失敗時要抓**：截圖（分頁＋語系）、視窗大小。

---

## 6. D-3 IO 頁目視

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 開 IO 頁 | 接點清單即時狀態（DI 有值、DO 有目前狀態） |
| 2 | 切方向過濾（全部／輸入／輸出） | 清單跟著過濾、不殘留上一輪的列 |
| 3 | 看模組連線欄 | 連線中／離線與實際一致（拔線 5 秒內變離線） |
| 4 | 唯讀帳號（viewer）登入 | 繼電器按鈕停用、訊息顯示「唯讀帳號：只能檢視」 |

**失敗時要抓**：截圖、`/api/io/*` 的回應（若有）、Modbus 連線日誌。

---

## 7. D-4 地圖編輯器目視

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 匯入 PNG／JPG／**DXF**（含 LINE／LWPOLYLINE／CIRCLE／ARC／BLOCK＋INSERT／**SPLINE／HATCH**） | 點陣圖出現、比例尺依 `$INSUNITS` 設定（未宣告時顯示「未標定」而不是猜公尺） |
| 2 | 縮放／平移 | 線條不糊、不歪；Y 軸方向正確（DXF 的 Y 往上） |
| 3 | 放圖釘、畫視角扇形 | 圖釘落點與圖面座標一致；扇形可拖 |
| 4 | 儲存 → 關掉視窗 → 重開 | 地圖、圖釘、比例尺、扇形全部一致 |

**失敗時要抓**：原始檔（DXF／PNG）、匯入後的 PNG（`MapDxfRasterizer` 輸出）、截圖、`MapDxfException` 的行號訊息。

---

## 8. D-5 事件規則命中時截圖與 DO 跟隨（2026-12-19 新增）

**前置**：一台已上牆、有畫面的頻道；`<dataRoot>\snapshots` 可寫（預設 `C:\HeliVMSData\snapshots`）；
一個可用的 DO 埠（ADAM／CHIYU，見 §9）。`<dataRoot>` 可用 `HELIVMS_DATA_ROOT` 或安裝時的路徑確認。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 規則視窗 → 新增 → 簡易表單：事件 `motion`、頻道選該台 → 勾「命中時截圖」→ 確認 | 規則清單的動作欄出現 `snapshot` |
| 2 | 到該台前走動 2～3 秒後離開，等 2 秒 | 事件列出現一筆 motion 事件 |
| 3 | 開 `<dataRoot>\snapshots` | 出現 `rule-<規則Id>-ch<頻道:000>-<yyyyMMdd-HHmmss>.bmp`，打開是走動當下的畫面；事件自帶的 `motion-…bmp` 也還在（兩張都留，不互相覆蓋） |
| 4 | 編輯同一條規則 → 勾「跟隨運動事件（運動期間 ON）」＋選 DO 埠 → 確認 | 動作欄出現 `do=#<埠>/follow`（不是 `/#N/5s`） |
| 5 | 人在畫面前持續走動約 10 秒再離開 | DO 在**開始走動時就 ON**（不用等事件寫入），離開畫面約 1 秒後 OFF；脈衝模式的舊行為（命中才 ON N 秒）不套用 |
| 6 | 停用該規則或把該台移出牆面後再走動 | DO 不會被留在 ON（沒有跟隨埠就不寫） |

**失敗時要抓**：規則清單動作欄文字、`<dataRoot>\snapshots` 目錄列表、`%TEMP%\helivms-iorules.log`、
IO 頁模組狀態、`HELIVMS_BUILD`。

---

## 9. D-6 ADAM／CHIYU DO 實機寫出（2026-12-19 新增）

**前置**：ADAM-6250 在 `192.168.1.168:502`（Unit 1、8 DI／7 DO；DO 線圈位址自 `0x10` 起＝16～22）；
CHIYU CYT133SC／BF1010 走 HTTP 埠 80（`GET /query.php` 讀 DI／DO、`GET /set_relay_N.php`／`clear_relay_N.php` 寫 DO，N 為 1-based）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 設定中心 → IO → 模組清單 → 選 ADAM-6250 | DO 埠位址顯示 **16～22**（不是 0～6） |
| 2 | 按其中一個 DO | 繼電器喀一聲、狀態列顯示已寫出；`%TEMP%\helivms-iorules.log` 沒有「寫出回應失敗」 |
| 3 | 新增 CHIYU 機型模組（IP、埠 80） | 機型清單有 CYT133SC（3 DI／3 DO）與 BF1010（10 DI／10 DO），協定記為 `chiyu_http` |
| 4 | 對 CHIYU 按 DO／觸發 DI | DO 繼電器動作（`set_relay_1.php`／`clear_relay_1.php`）；DI 狀態跟著變化 |
| 5 | 故意填錯 IP 後重新整理 | 狀態顯示離線，log 保留 HTTP 原因（不再一律寫 Modbus FC05） |

**失敗時要抓**：IO 頁模組狀態與錯誤文字、`%TEMP%\helivms-iorules.log`、CHIYU 回應
`curl -sS "http://<IP>/query.php"`、ADAM 以既有診斷工具確認線圈位址 16～22 可寫。

---

## 10. D-7 PTZ 巡航排程與動作序列實機（2026-12-19 新增）

**前置**：一台支援 ONVIF PTZ 的攝影機；在 PTZ 視窗存好至少兩個預設點（例：`入口`、`車道`）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | PTZ 視窗 → 轉到兩個位置各存一個預設點 | 預設點清單出現 `入口`、`車道` |
| 2 | 巡航視窗 → 名稱、頻道、時段設成接下來 2 分鐘（`HH:mm`）→ 新增步驟「入口 5 秒」「車道 5 秒」→ 儲存並勾啟用 | 狀態列顯示已儲存（N 個步驟、已啟用） |
| 3 | 等時段到 | 攝影機自己轉到入口、5 秒後轉車道、再 5 秒回入口（循環），狀態列顯示目前停留的預設點 |
| 4 | 手動拖 PTZ 一下 | 巡航暫停（Hold）不搶畫面；放手後從剩餘停留續走 |
| 5 | 時段外觀察 | 攝影機不動（狀態列顯示待命） |
| 6 | IO 連動規則：兩個 `PTZ 預設點` 動作（入口、車道），第二個延遲 3000 ms → 觸發 DI | 先到入口，等 3 秒再到車道（依序等待，不是同時送） |

**失敗時要抓**：巡航視窗狀態列文字、主視窗提示列（Patrol 失敗訊息）、攝影機 ONVIF 回應、
`%TEMP%\helivms-live.log`。

---

## 11. D-8 事件規則執行動作群組（事件→IO 橋接，2026-12-19 新增）

**前置**：一台會產生移動事件的攝影機（例：頻道 #3）；一個播得出來的 `.wav`；
在 IO 頁已經建好至少一個動作群組（例：`事件橋接`，步驟＝① `Alarm`（事件類型 `sop_test`）
② `Sound`（該 wav）延遲 2000 ms ③ `BringToWall`（頻道 #3））。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | IO 頁 → 動作群組 → 新增 `事件橋接` 並存好上面三個步驟 | 群組清單出現 `事件橋接`，步驟 3 筆且第 2 步延遲 2000 |
| 2 | 規則視窗 → 新增規則：事件類型「移動」、頻道 #3、勾「通知」、動作群組下拉選 `#N (事件橋接)` → 儲存 | 規則清單「動作」欄出現 `sop=#N`（與 `notify` 並列） |
| 3 | 關掉規則視窗再開 → 點該規則「編輯」 | 動作群組下拉回到 `#N (事件橋接)`（不是「不執行」） |
| 4 | 在攝影機前走動觸發移動事件 | 主視窗先出現移動事件；約 1 秒後 `alarm_events` 多一筆 `sop_test`（頻道 #3）、播音響、頻道 #3 被帶到牆上（三步依序，播音與帶畫面隔 2 秒） |
| 5 | 編輯該規則 → 動作群組改「（不執行）」→ 儲存，再觸發一次 | 移動事件照樣出現，但 `sop_test` 不再增加、不播音、不帶畫面 |
| 6 | 把群組其中一步改成壞的（例：`Sound` 指向不存在的 wav），再觸發一次 | 該步失敗只在 `%TEMP%\helivms-iorules.log` 留一行，後面的步驟照樣執行 |

**失敗時要抓**：規則清單「動作」欄文字、`%TEMP%\helivms-iorules.log`、
`%TEMP%\helivms-live.log`、`SELECT event_type, channel_id, start_time FROM alarm_events ORDER BY id DESC LIMIT 5;`
（規則的動作群組在 `rules.actions_json`，`SELECT id, name, actions_json FROM rules;`）。

---

## 12. D-9 軌跡巡航（PTZ 連續移動路徑，2026-12-21 新增）

**前置**：一台支援 ONVIF `ContinuousMove` 的 PTZ 攝影機（不支援時應如實回報失敗，不是沒反應）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 巡航視窗 → 步驟種類選「連續移動」→ 水平 `0.5`、垂直 `0`、變焦 `0`、秒數 `5` → 加入 | 清單出現一列「（連續移動）」、秒數 5 |
| 2 | 再加一個「預設點」步驟（例：`入口` 10 秒）→ 儲存並勾啟用 | 狀態列「已儲存巡航（2 個步驟、已啟用）」 |
| 3 | 等時段到 | 攝影機水平連續轉 5 秒後停（不是一下跳到位）、再轉到 `入口`、停留 10 秒後循環；狀態列顯示目前步驟（連續移動／入口） |
| 4 | 移動途中手動拖 PTZ | 巡航 Hold 不搶畫面；放手後從剩餘停留續走 |
| 5 | 對不支援 ContinuousMove 的攝影機加軌跡步驟 | 狀態列顯示巡邏失敗（含裝置錯誤訊息），不是安靜不動 |
| 6 | 中斷移動（關掉巡航或切離時段） | 攝影機停住不繼續轉（Stop 一定送出） |

**失敗時要抓**：巡航視窗狀態列、`%TEMP%\helivms-live.log`、攝影機 ONVIF `ContinuousMove`／`Stop` 回應、
`SELECT id, name, channel_id FROM patrols; SELECT patrol_id, seq, preset_name, dwell_seconds, pan, tilt, zoom FROM patrol_steps;`

---

## 13. D-10 服務端事件錄影（Agent 接管＋Event 模式頻道，2026-12-21 新增）

**前置**：Windows 服務（`HeliVMS.Agent`）已安裝並啟動（由服務錄影）；一台 Event 模式的頻道
（設定中心把該頻道的錄影模式設成「事件」）。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 設定中心 → 錄影模式改成「事件」→ 存檔 | 頻道清單顯示該頻道為事件模式 |
| 2 | 確認服務是錄影擁有者（服務啟動中、桌面可關） | 設定中心服務狀態「執行中」；桌面關掉後仍有人錄影 |
| 3 | 在攝影機前走動觸發移動事件 | `alarm_events` 多一筆 `motion`（該頻道）；幾秒內磁碟出現該頻道的錄影段（`Event` 模式開錄） |
| 4 | 停止走動超過 `recording.event_seconds`（預設 30 秒） | 錄影段收檔，之後不再新增（沒有事件就不錄） |
| 5 | 把該頻道改回「全時」再等 15 秒 | 服務日誌出現 `Detection session stopped for channel N`（全時頻道不跑偵測） |
| 6 | 停掉服務（桌面接手） | 桌面有開牆時由桌面偵測事件；桌面關掉時服務接管期間事件錄影照常 |

**失敗時要抓**：服務事件檢視簿（`HeliVMS.Agent` 來源：`Detection worker starting`／`Detection session started for channel N`／
`Detection reconcile failed`）、`alarm_events` 最近 5 筆、`SELECT id, recording_mode, enabled, main_rtsp, sub_rtsp FROM channels;`、
`%TEMP%\helivms-live.log`。

---

## 14. D-11 桌面遠端節點回放（2026-12-21 新增）

**前置**：另一台裝有 HeliVMS 且 WebApi 開著的機器（記下網址與 API 金鑰），那台有錄影。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 設定中心 →「遠端節點回放」勾啟用、填節點網址（例 `http://192.168.1.20:5080`）與 API 金鑰 | 設定已存（重開設定中心欄位還在） |
| 2 | 開回放視窗 → 選頻道與日期 → 載入 | 片段清單列出那台的段（不是本機的）；播放得出來 |
| 3 | 看 `%TEMP%\helivms-remote-playback` | 出現 `ch{頻道}-seg{編號}.mp4`（同一段再播一次不再重新下載） |
| 4 | 把節點網址改錯或金鑰改錯 → 載入 | 回放視窗顯示載入失敗（HTTP 401／連線失敗），不是空清單 |
| 5 | 取消勾選「遠端節點回放」→ 載入 | 回到本機錄影清單（行為與原本相同） |

**失敗時要抓**：回放視窗提示列文字、`%TEMP%\helivms-remote-playback` 內容、節點那台的 WebApi 日誌、
`SELECT key, value FROM app_settings WHERE key LIKE 'remote.playback.%';`

---

## 15. D-12 設備影像調整（ONVIF Imaging，2026-12-23 新增）

**前置**：一台支援 ONVIF Imaging 的攝影機（已加入攝影機管理並有主串流；建議先記下原始影像參數，可隨時調回）。
從攝影機管理選取該攝影機 →「設備工具」→ 下方「影像調整（ONVIF Imaging）」區塊。
不支援 Imaging 的攝影機也請至少跑第 8 步，確認如實回報。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 按「診斷」 | 報告有 Imaging 一行：支援時顯示端點網址，不支援時寫「不支援」與原因 |
| 2 | 按「讀取影像參數」 | 亮度／對比／飽和／銳利度（及設備有回報的白平衡模式、Cr／Cb 增益、寬動態模式與等級、日夜切換）欄位帶出目前值；下方顯示「設備可調範圍：…」（或「設備未回報可調範圍」） |
| 3 | 只改亮度（例如 +5）→ 按「套用影像參數」 | 提示只列有改動的欄位（例如 `brightness=55`，不列對比／白平衡等）；約 1.2 秒後自動開啟「前後對照」視窗左右並排，看得出亮度差異；`%TEMP%\helivms-imaging\` 多一組 `dev<id>-…-before.jpg`／`-after.jpg`；操作歷史多一列 `imaging` 成功 |
| 4 | 不改任何欄位直接再按「套用」 | 顯示「與上次讀取值相同，沒有需要套用的變更」；不送請求、操作歷史不多列 |
| 5 | 改白平衡（自動／手動）或寬動態／日夜切換（相機支援才做；切換當下畫面可能瞬黑 1～2 秒）→ 套用 | 提示與摘要帶出 `whiteBalance=…`／`wdr=…`／`irCut=…`；對照視窗看得出色彩或明暗變化 |
| 6 | 按「清空欄位」 | 七個數字欄清空、三個下拉回「不改」、範圍提示仍在；此時只填一個數字（不經讀取）按套用會照送該欄位 |
| 7 | 把亮度填成超出範圍的值（例如 999）→ 套用 | 顯示「亮度 999 超出設備可調範圍（…）」；不送請求、操作歷史不多列 |
| 8 | 換一台不支援 Imaging 的攝影機 → 按「讀取影像參數」 | 提示「影像調整失敗：設備不支援 ONVIF Imaging（影像調整）。」如實回報，不是空白或假成功 |
| 9 | 連續套用 11 次以上 | `%TEMP%\helivms-imaging\` 最多留 20 張（10 組前後照），最舊的自動刪除 |
| 10 | 看操作歷史與稽核 | 每次套用（成功或失敗）各一列 `imaging`；成功的 detail 只列實際送出的欄位 |

**失敗時要抓**：設備工具列的提示列與狀態列文字、操作歷史最近 10 列
（`SELECT * FROM device_operations WHERE operation='imaging' ORDER BY id DESC LIMIT 10;`）、
`%TEMP%\helivms-imaging` 檔案清單（含大小與修改時間）、設備的 GetCapabilities／GetServices／
GetImagingSettings／SetImagingSettings 回應（有 ONVIF Device Manager 或瀏覽器開發工具時存 XML）；
「超出範圍」要附上 `ImagingRangeText` 顯示的設備範圍。

---

## 16. D-13 門禁（Pongee）（2026-12-26 新增）

**前置**：一台 Pongee 門禁控制器（PC-T100 走 TCP 4001／4002；位址 `F4=88aa` 00–99；鮑率 `F4=990x` 與 PC-T100 一致）＋至少一張可刷的卡。
沒有硬體時第 1–4 步仍可在設定中心走完（測試開門會回 `Timeout`／`Offline`），第 7–8 步的封包才是本單的真正收案條件。

| 步 | 動作 | 成功信號 |
|---|---|---|
| 1 | 設定中心 →「門禁」→「控制器」：填名稱、位址（控制器 IP）、埠（預設 4001）→「新增控制器」 | 清單出現該列（啟用 ✓）；設定中心沒有例外對話框 |
| 2 | 「門」子頁：選控制器、位址 `03`、名稱「前門」、方向 `In` →「新增門」 | 清單出現該列（位址顯示 `03`）；位址填 `100` 會被拒絕 |
| 3 | 「測試」子頁：選該門 →「送出開門命令」 | 狀態文字 `Opened: 已送出開門命令。`（控制器回 `T<06>00<CR><LF>`）；實機同時聽到門鎖動作。失敗（`Timeout`／`Offline`／`Rejected`）也要如實記錄，不是空白 |
| 4 | 在控制器刷一張卡 → 等一個輪詢週期（預設 500 ms） | `door_events` 多一列：`device_id`／`door_id` 對應剛建的控制器／門、`raw` 是控制器原始回應、`direction`＝門的預設方向、`reason`＝`unparsed`、`granted`＝0。查詢：`SELECT id, device_id, door_id, card_id, direction, granted, reason, raw, occurred_at_utc FROM door_events ORDER BY id DESC LIMIT 5;` |
| 5 | DO 橋接：設定中心 → IO → 輸出接點，把某個 DO 埠的 `terminal_token` 設成 `access-door:<門id>` → 規則中心建「觸發 → 輸出該埠」→ 觸發 | 門鎖動作（控制器回 `T<06>00`）；輸出失敗時 `PongeeIoOutputWriter.LastError` 有原因，不拋例外 |
| 6 | （選）建一條「刷卡事件 → 輸出該埠」規則，再刷一張卡 | 刷卡後門鎖動作；`door_events` 與 `alarm_events`／稽核都看得到 |
| 7 | **實機封包（最重要）**：Wireshark 過濾 `tcp.port == 4001 || tcp.port == 4002`（或序列埠監控）抓 `<05>DOaa` **有資料**時的回應全文 | 一行以 `T` 開頭、以 CRLF 結尾、長度大於 8（不是 `T<04>00<CR><LF>`）；記下完整字串（含不可見字元，用 hex 表示）、當時刷的卡號、時間、門號、放行與否 |
| 8 | 失敗封包：刷未登錄卡／位址設錯 | 記下回應的狀態字元（`T<cc>AA` 的 `cc`）；目前只有 `04`（無資料）與 `06`（成功）是已確認的 |
| 9 | 重啟桌面程式 | 門禁頁清單仍在；輪詢自動恢復（不必再按新增）；關機日誌有「關閉門禁輪詢」一步 |

**失敗時要抓**：設定中心門禁頁的狀態文字、`door_events` 最近 5 列（含 `raw`）、
Wireshark／序列埠監控的完整 hex、PC-T100 的網頁設定（Socket Port、Baud rate、Interface）、
`F4=88aa` 與 `F4=990x` 的實際設定值。

**已知（無硬體可確認的）**：`PongeeRawRecordParser` 目前只保留 raw（`card_id`＝raw、`granted`＝0、`reason`＝`unparsed`）；
第 7 步拿到回應全文後，才是解鎖欄位切法（`ACCESS_CONTROL.md` §3.2：前 7 字元是前置段、第 8 字元起是資料段）的關鍵。

---

## 17. 收案規則

每張單跑完，在 `docs/REMAINING-WORK.md` §3 對應列打勾並寫上日期與版本（`HELIVMS_BUILD`）；
任何一格失敗 → 把「失敗時要抓」的清單一起帶回來，不要只寫「怪怪的」。
