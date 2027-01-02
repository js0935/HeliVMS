---
軟體屬名：禾秝軟體開發團隊
代碼撰寫：
版本：v0.1.0
---

# HeliVMS

**智慧 32 路 NVR/VMS 錄影系統**（Windows 桌面＋內嵌 Web 主控台＋Windows 服務錄影）

即時監看 · 錄影 · 回放 · 事件警報 · IO 連動 · PTZ 巡邏 的一站式監控管理系統。
支援 ONVIF 相容設備與品牌設備（QCTek QCC／QCV8001 行為對齊），單機最多 32 路
（授權等級可到 64 路／客製至 1024 路）。

## 功能總覽

### 監看牆
- 分割 1／2／4／9／16／25／36／64 格、多頁籤群組、**單格展開**（F11／右鍵／快速列，自動升主流）
- 多螢幕：**鏡像牆**（第二面起，逐面設定分割與來源）＋**智慧牆拼接輸出**（跨螢幕方塊切割）
- 頻道快速按鈕列、**自動輪巡**（週期＋分割量推進＋夾頁，記住開關與週期）
- **時間 OSD**（兩種格式、字色字級）、**監看牆桌布**（鏡像牆沿用，可用 `wall.wallpaper.<i>` 每面覆寫）
- **牆上事件面板**（可拖曳浮動、記住位置）、**警報浮動彈窗**、每格連線狀態色條與錄影方式燈
- ePTZ 數位放大、單格滾輪縮放、**現場收音**（單路獨占播放、每台音量）與**雙向對講**
- 解碼策略：依格數自動縮放與降更新率、硬體解碼 `decode.hwaccel`（auto／d3d11va／cuda／dxva2）、
  **解碼上限設定**（`decode.live_max_width`／`decode.live_max_fps`，未設定＝自動策略不變）、
  **解封裝緩衝上限**（`decode.live_max_delay_ms`，0＝不帶 `-max_delay`，與原本相同）

### 錄影
- 模式：全時／排程（7×24 每週格子）／事件（偵測事件後 N 秒內）／手動
- H.264／H.265 主流直存、區段式存檔（`recording.segment_seconds`）、磁碟壓力與配額汰除、
  小時合併、完整性抽驗、孤兒 ffmpeg 清理
- **Windows 服務錄影**（`HeliVMS.Agent`）：單一擁有者租約仲裁，桌面與服務自動交接
- 錄影根目錄自動避開系統碟、NTP 校時、關機前收尾（有界等待＋看門狗）

### 回放
- 多路同步、**同步倒轉**、倍速（0.5×～16×）、時間軸縮放、書籤、片段無錄影區間提示
- **當日事件清單＋類型過濾**（選項由當日事件組出，N／P 只在過濾後清單跳）
- **方向鍵步進可設定**（`playback.step_seconds`，預設 10 秒、可選 30 秒對齊 QCV8001；Ctrl／Shift 固定）
- **遠端節點回放**（`remote.playback.*`）：把回放來源指到另一台 HeliVMS 的 WebApi（列段＋片段下載快取），關掉即回本機
- **視覺搜索**（感知雜湊相似畫面、框選比對）、遮蔽匯出、匯出中心（批次／佇列／進度／重試／取消）
- **匯出簽章收據**（RSA-2048 簽章＋產品端 `GET /api/exports/{id}/verify`；離線驗證工具 `Tools/HeliVmsVerify` 已於 2026-11-08 隨 `Tools/` 整批移除，見 `docs/ARCHITECTURE.md` §19）

### 事件與警報
- 13 種事件類型（`motion`、`ai_person`、`ai_vehicle`、`io_input`、`tamper`、`line_cross`、
  `intrusion`、`offline`、`online`、`smart_alert`、`audio_burst`、`audio_sustained`、`audio_break`）
- 複合事件規則：全部／任一多條件、計數窗、每日時段、每條規則 7×24 週排程、自動復歸（ResetTime）、
  嚴重度／標籤／通知開關／備註
- 規則動作：**DO 脈衝**（N 秒）與**跟隨模式**（運動事件跟隨起訖；非運動事件以自動復歸秒數當結束點）、
  **命中截圖**、**執行動作群組**（事件→IO 橋接）
- 通知平面：Webhook、SMTP 寄信、MQTT、SNMP Trap、Push、TeamPlus；安靜時段與重試

### IO 連動
- 接點：攝影機乾接點、Modbus DI／DO、ADAM-6250／6256、CHIYU HTTP IO（CYT133SC／BF1010）
- 規則：邊緣（edge）／持續（level・Follow）觸發、**有序多動作＋每動作延遲**、單一動作失敗隔離
- 12 種動作：產生警報、切換 DO、路由警報、帶畫面（全螢幕）、截圖、播音、地圖定位、佈局復歸、
  PTZ 預設點、通知、**SOP 動作群組**、確認警報；可重用 **SOP 動作群組**（含遞迴防護）

### 門禁（Pongee ELE）
- **Pongee 控制器協定**：`<05>DOaa` 讀取刷卡記錄、`<06>DOaa` 開門、回應 `T<cc>AA<CR><LF>`（無 checksum；PC-T100 走 TCP 4001／4002）
- **事件採集**：`PongeeDoorMonitor` 輪詢 → `door_events`（保留原始回應 `raw`、5 秒去重窗）
- **遠端開門**：`POST /api/access/doors/{id}/open`（只有 `T<06>00` 算成功，每次結果寫稽核；回應帶 `openSeconds`，§148）
- **DO 橋接**：`io_ports.terminal_token`＝`access-door:{id}` 的 DO 埠 → 開門（規則中心可「刷卡／警報 → 開門」）；脈衝秒數＝規則有設就用規則，規則沒設（0）才用門的**開門時間**（§147）
- **門禁管理**（桌面設定中心「門禁」頁七子頁 ＋ Web 主控台「門禁」主頁）：
  控制器與門（位址 00–99／方向／**開門時間 1–600 秒**／測試開門）、**卡號名冊**（有效期間）、**比對設定**（比對卡號／比對時間區／比對有效日期）、**時段群組**（8 段×7 週）、**假日**、**不管制時段**、**卡號↔門權限矩陣**（allow／deny）、**門連動**（lock／unlock）、**一進一出**（單門／多門）與**重複讀卡間隔**、**模擬判定**與**統計**（日／時分桶＋top 卡號）
- **Web 門禁頁**：控制器（新增／編輯／刪除）、門（新增／刪除／**開門鈕**（成功顯示「已開門，將於 N 秒後復歸」，§148）／綁定：名稱・方向・啟用・開門時間・比對旗標・時段群組・不管制時段）、時段群組（含時段歸屬）、時區與最多 8 段編輯、假日、卡號、權限矩陣、門連動、模擬判定、統計、解碼預覽（貼原始回應跑 `PongeeRecordParser`）、稽核記錄（`category=access`）
- **API**：`/api/access/*`（`devices` GET／POST、`devices/{id}` PATCH／DELETE、`doors` GET／POST、`doors/{id}` PATCH／DELETE、`doors/{id}/open`、`cards`、`cards/{id}/doors/{doorId}`、`time-groups`、`time-groups/{id}/zones`、`timezones`＋`PUT …/segments`、`holidays`、`door-links`、`stats`、`evaluate`、`decode-preview`），寫入需 admin 並寫 `access` 類別稽核
- **自動班別（AutoClass）**：勤務代碼、起迄時間（HH:mm）、使用星期別（週一～週日）、啟用；顯示 `AutoClass.txt` 行（`代碼,起始HHmm,結束HHmm,星期7位,啟用`）；API（`GET／POST／PATCH／DELETE /api/access/auto-classes`）、Web 門禁頁與桌面設定中心皆可 CRUD（§249；只存與顯示，`AutoClass` 下發與寫檔待實機封包）
- **電梯／樓層控制（Elevator／RelayDefine／Door.EID）**：樓層群組（編號、名稱、Access、UploadCode）、樓層名稱（繼電器 1–96）與門↔樓層群組綁定；API（`/api/access/elevators`、`/api/access/floor-relays`、`/api/access/door-elevators`）、Web 門禁頁與桌面設定中心皆可維護（§248；只存與顯示，`UploadElevator`／`VM` 下發待實機封包）
- **資料庫維護（frmDatabase）**：清除進出記錄（可指定「保留自」時間）、清除事件歷史、壓縮（VACUUM）、匯出／匯入進出記錄 CSV、匯入舊資料庫——匯入皆有列數上限（10,000）與乾跑（預檢），全部是本機 DB 動作；API（`/api/maintenance/database/*`）、Web 設定頁「維護」與桌面設定中心「備份」頁皆有區塊（§247）
- **查詢卡機可通行卡（frmInquireReader）**：依控制器＋時間區群組（門綁定的時段群組）＋卡號前綴反查目前可通行的人員／卡號（唯讀查詢，`GET /api/access/reader-inquiry`，上限 500 筆）；Web 門禁頁與桌面設定中心都有查詢畫面（§246）
- **區段卡號（BlockID／SetBlockCardNo）**：block mode 卡號區段（起卡號、迄卡號、啟用、區段卡數上限 32,000）；API（`GET／POST／PATCH／DELETE /api/access/block-cards`）、Web 門禁頁與桌面設定中心皆可 CRUD（§245；只存與顯示，下發待實機封包）
- **個人門禁對應（Person）**：卡號（ID）↔門區（DoorNo）↔開門模式（Mode 00–99）；API（`GET／POST／PATCH／DELETE /api/access/person-doors`，另有 `DELETE /api/access/person-doors` 全部清除＝`DelPAM` 的資料層動作）、Web 門禁頁與桌面設定中心皆可 CRUD／全部清除（§244；只存與顯示、清除只清本機 DB，下發待實機封包）
- **告警時區（AlarmTZ／FrmAlarmTimer）**：時區代號 00–15、告警時段 1／2（tzData1／tzdata2）、持續時間（秒）；API（`GET／POST／PATCH／DELETE /api/access/alarm-timezones`）、Web 門禁頁與桌面設定中心皆可 CRUD（§243；只存與顯示，`alarmtz` 下發待實機封包）
- **人員基本資料與部門（Employee／Department）**：部門名冊與人員資料（卡號、密碼、人員編號、姓名、部門、發卡／啟用／失效日期、時間區群組、相片、ESD 測試方式）；API（`GET／POST／DELETE /api/access/departments`、`GET／POST／PATCH／DELETE /api/access/employees`）、Web 門禁頁與桌面設定中心皆可 CRUD（§242；只存與顯示，下發待實機封包）
- **定時切換讀卡模式（SwitchCard）**：排程＝切換時間（HH:mm）、刷卡模式（僅讀卡／讀卡加密碼／讀卡或個人密碼／純按密碼）、使用星期別（週一～週日＋國定假日）、啟用；API（`GET／POST／PATCH／DELETE /api/access/switch-cards`）、Web 門禁頁與桌面設定中心皆可 CRUD（§241；只存與顯示，下發待實機封包）
- **門密碼（DoorKey Pincode1..8）**：每道門最多 8 組 0001–9999 的 4 位門密碼，API（`GET／PATCH／DELETE /api/access/doors/{id}/pins`）、Web 門禁頁與桌面設定中心皆可設定與「全部清除」（§240；只存與顯示，`UploadPin`／`ClearPin` 下發待實機封包）
- **序列埠控制器**：控制器連線方式可選 TCP（PC-T100）或序列埠（COM1–COM256），支援 RS-232／RS-422（PCP832-X 開通道 `<06>A0n<CR>`）／RS-485（半雙工方向切換），鮑率 2400–115200（出廠預設 4800）、站號 00–99；API／Web／桌面設定中心皆可設定與驗證（§239；實機 COM／RS-422／RS-485 待硬體驗證）
- **協定命令封包建構器（C 組）**：12 個命令（`HM`／`PM`×2／`WS`／`WP`／`YS`／`FE`×2／`BC`／`PI`／`ZM`／`ZI`／`VM`）與 PCP832-X 開通道的封包建構器（`PongeeFrame`）及回應解析（`PongeeResponse.TryParseWire`／`IsSuccess`／`IsNoData`／`IsUnknownStatus`），純函式、不下發（§251；實機封包語意待硬體）
- **控制器管理命令下發**：`POST /api/access/devices/{id}/command` 把 §251 封包建構器接到控制器管理動作（校時 `WS`、假日 `HM`、全部假日 `HM All`（§261）、功能碼 `FE`／Setup、勤務代碼 `FC`、佇列計數 `BC`、查詢 `PI`、時區 `ZM`／`ZI`、樓層 `VM`、`PM`／`PM Over`、廣播 `WP`、日期調整 `YS`），走既有 TCP／序列埠傳輸並以 `PongeeResponse.TryParseWire` 判讀結果；因欄位語意待實機封包確認，**預設關閉**（設定 `access.command_dispatch=1` 才放行），每次下發寫 `access.controller.command` 稽核（§259）
- **控制器命令面板與下發開關**：Web 門禁頁與桌面設定中心「門禁」頁新增「控制器命令（實驗性）」面板（選控制器／命令／位址／value／first／second，送 `POST /api/access/devices/{id}/command` 並顯示 outcome／raw）；設定頁與 `/api/config` 新增 `accessCommandDispatch`（設定鍵 `access.command_dispatch`，預設關，開啟後才放行下發）（§260）
- **進階設定（frmAdvanced）**：Web 門禁頁與桌面設定中心「門禁」頁新增六項獨立表單（鍵盤鎖定設定／解除、自訂／固定訊息、反折返清除、N 小時後自動清除、LCD 顯示員工代號、報時），走既有 `PATCH /api/access/doors/{id}/params`（只改六欄、其餘保留）並寫 `access.door.params` 稽核（§266）
- **合併查詢（frmInquiry）**：依部門／人員姓名／員工編號／卡號／日期範圍／控制器／狀態／方向查詢進出記錄（`GET /api/access/inquiry`，唯讀、上限 500 筆、截斷旗標），Web 門禁頁與桌面設定中心都有查詢畫面與 CSV 匯出（`GET /api/access/inquiry/csv`，UTF-8 BOM）（§266）
- **報表自訂（frmSetReport／frmSaveAs）**：勾選輸出欄位（時間／卡號／結果／原因／門／控制器／員工編號／姓名／部門），匯出 CSV（`GET /api/access/report/csv`）或依本地日期分檔的每日日期檔（`GET /api/access/report/daily`，一天一個 `access-YYYYMMDD.txt`）；Web 門禁頁與桌面設定中心都有畫面（§267）
- **門禁設定整組備份（JSON）**：控制器／門／卡號／時段／群組／假日／權限／互鎖／緊急全開／樓層／樓層名稱／門密碼／切換卡／自動班別／告警時區／個人對應／區段卡號／人員／部門／讀卡機參數一次打包（`GET /api/access/config-backup`、`POST /api/access/config-backup/import`，含版本、白名單表／欄位、列數上限與乾跑）；Web 設定頁與桌面設定中心都有匯出／匯入（§267）；匯入可選衝突策略（覆蓋／略過／僅新增）、匯入前自動快照並可回滾、上傳大小上限與乾跑預檢（§268）；**自動備份排程**可設啟用、間隔小時或每日時間（UTC）、保留份數，由背景監看到期時自動存快照並清舊檔，可立即執行（§269）；自動備份失敗會累計連續次數並寫稽核，連續達門檻（預設 3 次）寫事件中心 `access_config_backup_failed`＋外送通知，成功即歸零（§270）
- **快照差異比對**：選兩份快照（或「目前設定」）比對門禁設定差異，列出各表新增／修改（含被改欄位）／刪除的列，供回滾前確認（`GET /api/access/config-backup/diff`，Web／桌面都有畫面；§270）；回滾前會先顯示差異並要求二次確認（Web 預覽＋確認鈕、桌面確認對話框），自動備份可設保留天數 `keep_days`（0＝不限，到期自動清除快照；§272）；**備份管理面板**列出每份快照的檔名／大小／時間／列數、可刪除單份（admin、寫稽核 `access.config.snapshot_delete`）、顯示總容量與 64 MiB 上限（超過提示；§273）
- **樓層權限矩陣（卡號 × 樓層繼電器）**：新表 `access_card_floors`（schema v84，卡號 × 1–96 樓層，同卡同樓層唯一）、權限判定純函式 `AccessCardFloorPolicy.IsAllowed`／`AllowedRelays`、API CRUD＋整卡取代＋判定端點（`/api/access/card-floors`）、Web 門禁頁選卡＋勾選樓層矩陣與桌面設定中心同卡片（只存與顯示，下發待實機封包；§274）；模擬判定（`POST /api/access/evaluate`）可帶 `relayId` 一併檢查樓層權限，無權限回 `floor-not-permitted`，Web 模擬判定加樓層下拉（§275）；**樓層群組 ↔ 繼電器樓層對應**（新表 `access_elevator_relays`，schema v85）讓樓層權限矩陣可按群組篩選；刷卡事件在門綁了樓層群組且群組有對應樓層時查 `access_card_floors`，無權限補寫 `floor-not-permitted` 拒絕事件＋事件中心 `access_floor_denied` 並通知（§276）
- **異常刷卡偵測**：唯讀掃描最近 N 天（1–31）的刷卡記錄，找出連續被拒、短時間多門放行、深夜刷卡、樓層權限不足四類異常（`GET /api/access/anomalies`、`anomalies/csv`），Web 門禁頁與桌面設定中心都有畫面與 CSV 匯出（§277）；**異常偵測排程**可設啟用、間隔小時（1–168）、掃描天數（1–31）與通知門檻（1–100），到期自動偵測、某類達門檻且當天未通知就寫事件中心 `access_anomaly_detected`＋外送（同類同一天只通知一次），可立即執行（§278）
- **解析器設定**：`access.record_parser`＝`raw`（預設）／`structured`（實驗），設定中心「門禁」→「控制器」子頁可切換
- **心跳**：輪詢同時判定控制器與刷卡機存活（成功歸零、連續失敗 3 次判離線、轉換寫 `access.heartbeat.*` 稽核），`GET /api/access/heartbeats` 與 Web／桌面清單的「心跳」欄顯示在線／離線／未知（§154）
- **心跳事件與通知**：控制器／刷卡機離線與恢復寫入事件中心（`access_device_offline`／`online`、`access_door_offline`／`online`）並走通知中心外送；`alarm_events.channel_id` 可空（schema v67，§155）
- **心跳輪詢與門檻**：Web 門禁頁開著時每 5 秒更新心跳欄；失聯門檻 `access.heartbeat_missed`（1–20、預設 3）可由設定中心／Web 設定頁調整並即時重套監看器（§158）
- **一週時段查詢**：`GET /api/access/doors/{id}/schedule`／`GET /api/access/time-groups/{id}/week` 把時段群組展開成星期＋起迄＋跨午夜標示的清單；Web 門禁頁選取門後顯示其一週時段（§159）
- **多門互鎖（mantrap）**：互鎖門組（`/api/access/interlock-groups`）內同一時間只允許一道門開啟；開門／DO 橋接前檢查同組其他門是否仍開著，被擋回 `InterlockBlocked`（API 409）且不送封包（§160）；Web 門禁頁與桌面設定中心門禁頁可管理互鎖門組與成員門（§162）
- **刷卡機對時**：每道門記錄時鐘偏移（±86400 秒）與上次對時時刻；Web 門禁頁有「對時」「全部對時」與偏移欄位，`POST /api/access/doors/{id}/time-sync`／`POST /api/access/time-sync` 以主機 UTC 對時（§161）
- **刷卡記錄查詢**：`GET /api/door/events` 帶回控制器原始回應（`raw`）；Web 門禁頁可依時間／門／卡號／放行篩選並匯出 CSV，表格含原始 hex（§163）
- **時段／時段群組刪除**：`DELETE /api/access/time-groups/{id}`（仍被門引用回 409）、`DELETE /api/access/timezones/{id}`（仍被群組引用回 409），寫稽核；Web 時段表與群組表有刪除鈕（§170）
- **卡號編輯**：`PATCH /api/access/cards/{id}` 可改卡號、姓名、有效起迄、啟用（未給沿用原值、空字串清空有效起迄）；Web 門禁頁與桌面設定中心卡號頁都有編輯表單（§164）
- **卡號批次匯入／匯出**：`POST /api/access/cards/import` 接受 CSV（卡號,姓名,有效起,有效迄,啟用；上限 1000 列／200,000 字元），逐列回報成功／失敗與原因並寫 `access.card.import` 稽核；Web 卡號區塊可選檔或貼上 CSV 匯入、匯出目前清單 CSV（§171）
- **刷卡被拒通知**：設定鍵 `access.denied_notify`（預設關；`/api/config` 或 Web 設定頁開關）開啟後，被拒的刷卡事件寫事件中心 `access_denied` 並走通知中心，同一卡／門 60 秒節流（§172）
- **門禁事件標籤與篩選**：事件中心／通知紀錄／Web 事件頁與即時警報流為 `access_*` 事件顯示三語類型名稱與在地化詳情；`/api/events/search` 警報命中帶 `eventType`，Web 來源下拉新增「門禁警報」（§173）
- **一進一出／重複讀卡**：門設定可設一進一出（關／單門／多門）與重複讀卡間隔（0–600 秒）；`/api/access/evaluate` 帶方向與「寫入進出狀態」時套用兩道規則並記錄進出狀態（`access_card_trails`）（§174）
- **門禁總覽／互鎖狀態**：`GET /api/access/overview`（控制器／門在線、作用中互鎖、緊急全開、自動開門中、卡片到期、今日放行／拒絕）與 `GET /api/access/interlock-status`；Web 門禁頁有總覽卡片列與互鎖表「開啟中（剩餘 N 秒）」（§178）
- **進出報表（考勤）**：`GET /api/access/attendance?from=&to=&utcOffsetMinutes=` 依本地日期＋卡號彙總首次進／最後出／進出次數／被拒／在場分鐘（上限 92 天）；Web 門禁頁有進出報表表單與表格（§179）
- **依卡彙總與 CSV 匯出**：`GET /api/access/attendance` 回應加 `cards`（同卡整段期間進出次數／首次進／最後出／總停留分鐘／天數）；`GET /api/access/attendance/csv?part=days|cards|all`（UTF-8 BOM、attachment）；Web 門禁頁有依卡彙總表與兩顆 CSV 匯出鈕（§180）
- **遠端開門原因註記**：`POST /api/access/doors/{id}/open` 可選 JSON `{ reason }`（上限 200 字元，不帶 body 的舊呼叫不變），原因寫進 `access.door.open` 稽核明細；Web 門清單上方有原因輸入框（§181）
- **卡片批次動作**：`POST /api/access/cards/batch`（enable／disable／delete／extend，cardIds ≤500、extend days 1–3650，逐筆回報成功與失敗並寫稽核）；Web 卡號表有勾選欄、全選與批次操作列（§183）
- **定期自動對時與時鐘偏差告警**：設定鍵 `access.timesync.enabled`／`interval_hours`（1–168）／`max_offset_seconds`（1–86400）；`AccessTimeSyncMonitor` 對到期的門記對時時刻、時鐘偏移超過門檻寫 `access_clock_drift` 事件＋通知（同門同日一次）並留 `access.timesync.auto` 稽核；`/api/config` 與 Web 設定頁可調（§184）
- **門禁統計圖表**：Web 門禁頁統計區用 `/api/access/stats` 分桶資料畫放行／拒絕比例條與最近 24 個分桶的堆疊長條圖（純前端，`textContent`＋`styles.css`，符合 CSP；§186）
- **即時門禁事件推播**：`GET /api/access/events/ws`（WebSocket，輪詢 `door_events` 新事件推 camelCase JSON 幀，`after` 續傳、`pollMs` 100–5000）；Web 刷卡記錄自動重連接收並即時插到最前面（§187）
- **桌面門禁頁對稱補齊**：設定中心門禁頁的門設定加一進一出模式與重複讀卡間隔、測試開門可填原因並寫 `access.door.open` 稽核、互鎖清單顯示「開啟中（剩餘 N 秒）」與作用中緊急全開數（§189）
- **桌面刷卡記錄子頁**：設定中心門禁頁第 9 個子頁「刷卡記錄」（唯讀查詢 `door_events`，門／卡號／放行／筆數上限 1–500，本地時間顯示）（§190）
- **桌面卡片批次操作**：卡號清單可多選（Ctrl／Shift），批次啟用／停用／延長到期日（1–3650 天）／刪除，逐筆與彙總 `access.card.batch` 稽核（§191）
- **桌面進出報表子頁**：設定中心門禁頁第 10 個子頁「進出報表」（唯讀日明細＋依卡彙總，起迄日上限 92 天），可匯出 CSV（與 Web 同格式，UTF-8 BOM）（§192）
- **桌面門禁總覽**：設定中心門禁頁頂端唯讀總覽（控制器／門在線、作用中互鎖、作用中緊急全開、自動開門中、卡片到期、今日放行／拒絕）＋重新整理鈕，與 Web `/api/access/overview` 共用 `AccessOverviewBuilder`（§194）
- **桌面門禁頁自動刷新**：門禁頁可見時每 10 秒重算總覽與互鎖狀態欄（離開頁面／關窗停掉，只動唯讀狀態）（§195）
- **桌面刷卡記錄即時更新**：刷卡記錄子頁「即時更新」勾選訂閱刷卡事件，新事件即時插到清單最前（上限 500 列，取消或關窗退訂）（§196）
- **桌面門禁統計圖表**：設定中心門禁頁第 11 個子頁「統計」（日／時分桶），Canvas 自繪最近 24 桶的放行／拒絕堆疊長條與總計文字（§197）
- **Web 帳號管理**：設定頁「帳號」次分頁——清單、新增帳號（帳號／密碼／顯示名稱／角色 viewer・admin）、編輯角色與顯示名稱、啟用、刪除，走既有 `/api/accounts`（寫入 admin-only）（§199）
- **Web 稽核日誌**：設定頁「稽核」次分頁——唯讀查詢稽核日誌（類別／操作者／動作／起迄／筆數上限 1–500）與 CSV 匯出，走既有 `/api/audit` 與 `/api/audit/export.csv`（§200）
- **Web 警報規則**：設定頁「警示規則」次分頁——規則清單、新增／編輯（名稱／事件類型／頻道／關鍵字／頻道清單／符合事件類型／彙整分鐘／最少事件數）、啟用切換、刪除，走既有 `/api/alert-rules`（§201）
- **Web 維護**：設定頁「維護」次分頁——立即執行保留清理（顯示各類清理筆數與釋放空間）、立即備份（來源／目標目錄）與最近備份紀錄，走既有 `/api/retention/run`、`/api/backup/run`、`/api/backup/runs`（§202）
- **Web 報表**：設定頁「報表」次分頁——通知紀錄（上限 1–500）與每日報表（起迄日查詢：離線次數、錄影摘要、容量趨勢、事件統計），走既有 `/api/notifications`、`/api/reports/daily`（§203）
- **Web 分享連結**：設定頁「分享」次分頁——清單、建立分享（segment／snapshot／evidence、路徑、標籤、到期、使用上限 0＝不限）、撤銷、刪除，走既有 `/api/shares`（§204）
- **Web 法務保留**：設定頁「法務保留」次分頁——清單、建立保留（頻道、起迄時間窗、原因、建立者）、撤銷，走既有 `/api/legal-holds`（§205）
- **Web 巡邏**：設定頁「巡邏」次分頁——清單、新增／編輯（名稱／頻道／時窗 HH:mm／啟用／步驟 preset,dwell秒）、刪除，走既有 `/api/patrols`（§206）
- **Web 證據中心**：設定頁「證據」次分頁——證據包清單、封裝（包名／來源檔／選填密碼）、驗證（有效／過期／失敗原因）、簽章金鑰現況與換發，走既有 `/api/evidence`、`/api/evidence/package`、`/api/evidence/verify`、`/api/evidence/signing-keys`（§207）
- **Web 認證提供者**：設定頁「認證提供者」次分頁——清單、新增（名稱／類型 ldap・oidc／設定 JSON／啟用）、啟用切換、刪除，走既有 `/api/auth/providers`（§208）
- **Web POS 對帳**：設定頁「POS 對帳」次分頁——交易查詢（裝置／收銀機／起迄／上限 1–1000）、交易對帳（總數／相符／未符／重複）、異常偵測（金額離群／短時連發），走既有 `/api/pos`、`/api/pos/recon`、`/api/pos/anomalies`（§209）
- **Web 偵測紀錄**：設定頁「偵測紀錄」次分頁——篩選（頻道／類別／最低信心度／起迄／上限 1–500）、類別統計與偵測明細（框 x,y,w,h），走既有 `/api/detections`、`/api/detections/summary`（§210）
- **Web 錄影排程**：設定頁「錄影排程」次分頁——清單、新增（頻道／星期七勾選／起迄 HH:mm／啟用）、刪除，走既有 `/api/recording/schedules`（§211）
- **Web 遮蔽區域**：設定頁「遮蔽區域」次分頁——篩選（類型／來源 ID／頻道／起迄／上限 1–500）、清單、新增（clip・snapshot／來源 ID／頻道／影像時間／x・y・寬・高／實心）、刪除，走既有 `/api/redactions`（§212）
- **Web 異地複寫**：設定頁「異地複寫」次分頁（唯讀）——來源／目標、間隔、到期、上次執行與結果、連續失敗、錯誤，走既有 `GET /api/replication`（§213）
- **Web 智慧牆看板**：設定頁「智慧牆」次分頁（唯讀）——看板快照表（順位／頻道／事件類型／優先序／高亮／停留時間），走既有 `GET /api/smartwall/board`（§214）
- **Web 中央節點**：設定頁「中央節點」次分頁——節點清單與探測狀態、新增／編輯（名稱／位址／API 金鑰／啟用）、刪除、跨機頻道、跨機警報，走既有 `/api/central/*`（§215）
- **星期遮罩呈現**：`days_mask` 改由共用 `WeekdayMask` 唸成人話（API 回 `days`／`daysText`、Web 與桌面設定中心同一套文字、數字只留 tooltip），並加工作日／週末／每天／自訂預設鈕（門禁 31/96、錄影 62/65）（§237）
- **門禁讀卡機參數（Pongee 第二波開工）**：新表 `access_door_params`（schema v74）＋`GET／PATCH /api/access/doors/{id}/params`＋Web／桌面表單，只存與顯示、不下發（§238）
- **效能**：Web／QCTek 相容服務延後到視窗顯示後啟動、啟動階段計時 log、門清單與自動開門監看 N+1 預載、門禁事件去重查詢加索引（§175）
- **效能（第二輪）**：頻道並行連線、音訊取樣率延後探測、檢索視窗不再全量重建 FTS、時段查詢 2 秒快取（寫入即失效）、分享連結服務延後啟動（§176）
- **卡片到期提醒**：啟動時與每日檢查即將到期（`access.card_expiry_days`，預設 7 天）與已過期卡片，寫事件中心（`access_card_expiring`／`access_card_expired`）＋通知中心＋稽核 `access.card.expiry_check`；Web 卡號表顯示到期狀態（§165）
- **自動開門排程**：門可綁定時段群組（`auto_open_group_id`），進入時段時自動送一次開門命令（每時段一次、假日不開、走互鎖檢查）並寫稽核 `access.door.autoopen`；Web 門表顯示「自動開門」欄與活動中標註，Web／桌面門設定可選群組（§166）
- **消防／緊急全開**：`POST /api/access/emergency`（`scope=all|group`）對全部或指定互鎖門組的啟用門送開門命令（跳過互鎖），寫事件中心與稽核 `access.emergency.trigger`；`POST /api/access/emergency/release` 解除；IO 規則新增「緊急全開（消防釋放）」動作（§167）；Web 門禁頁有「緊急全開」區塊可觸發、查看作用中與解除（§169）
- **保留期**：`access.retention.days`（預設 365 天、0＝永久保留）每小時清 `door_events` 與過期門禁心跳列；access 稽核沿用 `audit.retention.days`（§156）
- **刷卡事件連動錄影**：門可綁定攝影機頻道（`access_doors.camera_channel_id`）；刷卡事件新增時觸發該頻道的事件錄影、截圖（`access-door-…bmp`）與回放書籤（§157）
- **權限與錯誤訊息**：寫入端點需 admin；viewer 寫入回 403（`{ error: "forbidden", message }`）；Web 一律顯示可讀訊息——403 →「需要管理員權限」、401 →「未登入」，沒有具體訊息才顯示「請求失敗（狀態碼）」，不再把狀態碼直接給使用者（§149／§150）
- 已知限制：刷卡記錄欄位切法待實機封包（`raw`-only，見 `docs/PONGEE-DECODE-PLAYBOOK.md`；判定引擎已完成但尚未接進輪詢器）；序列埠傳輸已實作（RS-232／RS-422／RS-485，§239），實機 COM／RS-422／RS-485 與撥號待硬體驗證

### PTZ
- ONVIF PTZ 控制、預設點管理、巡航排程（預設點＋停留秒數＋每日時段，手動操作自動 Hold）
- **軌跡巡航**：巡航步驟可為「連續移動」（水平／垂直／變焦速度 −1～1＋秒數，經 ONVIF
  `ContinuousMove` 並保證 `Stop`）
- IO 連動的 PTZ 動作序列（多個預設點動作＋延遲依序前往）

### 電子地圖與其它
- 平面圖／**DXF 匯入**（LINE／聚合線／弧／樣條／剖面線／文字含中文）、攝影機圖釘、事件自動定位
- 備份中心、設定檔整份匯出／匯入（含稽核）、排程任務（重開機／定時截圖／重連，可立即執行）
- 稽核日誌（設定／操作／授權／裝置／IO／巡航）、多語（繁體中文／简体中文／English）

### Web 主控台
- 內嵌 **Web API ＋ SPA**（預設 `http://localhost:5080`）：事件搜尋、警報看板、門禁／POS 查詢、
  報表、排程、IO、PTZ、匯出、稽核、備份、遮蔽、證據簽章驗證
- **即時監看 WebRTC／WHEP**（H.264＋Opus 音軌）、**遠端回放 HLS VOD**
- RBAC（admin／viewer，寫入閘門與唯讀例外清單）、API 金鑰、授權閘門

### 授權
- RSA-2048 非對稱簽章序號（`HeliVMS-v2`）、機器綁定、等級矩陣（基本 4／標準 8／專業 16／進階 32／
  企業 64／客製 ≤1024）、時鐘回流防護、簽發端稽核（簽章鏈）

### 測試與覆蓋率
- **測試品質與覆蓋率**：coverlet 量測 11 個組件並補 `HeliVMS.Core`／`HeliVMS.Recording` 的錯誤路徑測試，修掉 ffmpeg 環境變數造成的假紅（§217）
- **覆蓋率第二輪**：補留存清理的檔案系統錯誤路徑（被占用檔案、舊根目錄、目錄連結）與小時合併開關解析，`HourlyMergePolicy` 100%、`RetentionService` 85.9%（§218）
- **覆蓋率第三輪**：補 QCTek 型別對映／頻道標籤／埠多工器／警報回報生命週期測試，順手修掉 `QctekAlarmClient` 啟動後立刻停止的競態，`QctekEventTypes` 與 `QctekChannelLabels` 皆 100%（§219）
- **覆蓋率第四輪**：補授權金鑰／授權字串的錯誤路徑測試，`LicenseSerializer` 與 `RsaPem` 皆 100%、Licensing 組件 94.4%（§220）
- **覆蓋率第五輪**：補媒體探測器（ffmpeg／ffprobe 不存在）的退回路徑與音訊接收器生命週期守門，Media 組件 89.7%（§221）
- **覆蓋率第六輪**：補 AI 併發排程（例外仍釋放配額）、模型檔尋找順序與截圖寫入失敗路徑，`DetectionModelResolver` 100%、Alarms 組件 90.1%（§222）
- **覆蓋率第七輪**：補 ONVIF PTZ 參數守門、既有主機集合與 SHA-384／SHA-512 摘要，`OnvifKnownDevices` 100%、Devices 組件 91.1%（§223）
- **覆蓋率第八輪**：補 RTP ingest 回呼韌性（訂閱者／診斷回呼丟例外不停擺）與 WHEP payload type 邊界，`WhepPayloadType` 100%、Rtc 組件 90.9%（§224）
- **覆蓋率第九輪**：補本機對外位址、關機看門狗、智慧警報全部重設與共用資料契約，`DeviceModels`／`RecordingHostContracts` 皆 100%、Shared 組件 92.6%（§225）
- **覆蓋率第十輪**：修掉暫存段救援把「被占用讀不到」當成壞檔而刪掉好錄影的缺陷（新增 `Mp4Signature.TryLooksLikeMp4`）與同列重複處理，補麥克風清單退路測試，`MicrophoneCatalog` 93.6%、Recording 組件 80.5%（§226）
- **覆蓋率第十一輪**：補磁碟壓力汰除出錯時保守停新錄＋節流、封包時刻探測失敗退路，`DiskPressureRelief` 100%、Recording 組件 81.0%（§227）
- **覆蓋率第十二輪**：補手動收檔（CutAsync）與關鍵影格探測失敗退路，`ContinuousSegmentRecorder` 87.5%、`KeyframeProbe` 82.4%、Recording 組件 81.4%（§228）
- **覆蓋率第十三輪**：補小時合併的探測失敗與孤兒合併檔刪不掉兩條失敗分支（皆不得換列），`HourlySegmentMerger` 74.3%、Recording 組件 81.5%（§229）
- **覆蓋率第十四輪**：補小時合併的輸入長度探測失敗（inputs=unknown 不換列）與匯出佇列單參數建構子，`ExportJobService` 90.7%、`HourlySegmentMerger` 75.7%、Recording 組件 81.7%（§230）
- **覆蓋率第十五輪**：補 QCTek Annex-B 存取單元分組的四種串流邊界（無 start code 前導、空 NAL、SEI 前綴、資料分割 B/C），`QctekH264AccessUnits` 98.1%、Qctek 組件 88.6%（§231）
- **覆蓋率第十六輪**：補連線第一包閘門 `InitialReadGate`（Data／Closed／TimedOut 三態與逾時還原），`InitialReadGate` 100%（§232）
- **覆蓋率第十七輪**：補 PTZ raw 分幀與 EOF 殘尾解析（`QctekPtzWire`：前導 NUL、空命令、Incomplete／Invalid／TooLong 邊界、殘尾斷線命令），`QctekPtzSession` 86.7%、Qctek 組件 88.7%（§233）
- **覆蓋率第十八輪**：補 PTZ 控制器邊界（剩餘動詞、對角線向量、預設點探測失敗、Snapshot、裝置執行例外不往上拋），`QctekPtz` 99.3%、Qctek 組件 89.3%（§234）
- **覆蓋率第十九輪**：補 NEMO 伺服器生命週期（重複 Start、未啟動 Stop、未送位元組就關閉）與 QCTek 探測請求判斷，`QctekHttpResponder` 99.0%、`NemoServer` 90.2%、Qctek 組件 89.6%（§235）
- **覆蓋率第二十輪**：補 PTZ 連線迴圈的三條結束路徑（無 PTZ 控制器、客戶端 DisConnect、讀取例外），`QctekPtzSession` 96.0%、Qctek 組件 89.8%（§236）
- **覆蓋率第二十一輪**：匯出主流程可注入行程工廠（`ExportService(store, IProcessFactory?)`，預設仍是 `DefaultProcessFactory`），補略過缺檔、進度回報、浮水印／遮蔽參數組合、SHA-256 與簽章收據、ffmpeg 失敗與取消；`ExportService.cs` 94.6% 行（158/167）、82.9% 分支（58/70）（§291）
- **覆蓋率第二十二輪**：`MediaIntegrityChecker` 的 ffprobe 探測與 `HourlySegmentMerger` 的 ffmpeg remuxer 都可注入行程工廠（逾時可調，正式路徑不變），補探測結果／非 JSON／等待例外／逾時砍程序、concat 清單與參數、診斷行截斷、失敗與逾時、合併後刪檔失敗與清理殘留；`MediaIntegrityChecker.cs` 96.7% 行／95.0% 分支、`HourlySegmentMerger.cs` 97.4% 行／89.9% 分支、Recording 組件 90.8% 行／86.1% 分支，11 專案合併 94.8% 行／85.5% 分支（§292）
- **覆蓋率第二十三輪**：`MediaDurationProbe`／`FrameTimestamps`／`SnapshotGrabber` 加可注入行程抽象（`IMediaProcessFactory`，正式路徑仍 `DefaultMediaProcessFactory`），補成功／非零結束／非 JSON／逾時砍程序／取消／缺輸出檔／RTSP 參數等路徑；`MediaDurationProbe.cs` 98.0% 行／96.4% 分支、`FrameTimestamps.cs` 92.6% 行／92.3% 分支、`SnapshotGrabber.cs` 100%／100%，Media 組件 91.5% 行／86.6% 分支，11 專案合併 94.8% 行／85.5% 分支（§293）
- **覆蓋率第二十四輪**：`KeyframeProbe.Probe` 改用 Media 的 `IMediaProcessFactory`（Media 加 `InternalsVisibleTo HeliVMS.Recording`／`HeliVMS.Recording.Tests`），補成功／非零結束／檔案不存在／啟動失敗／逾時砍程序與欄序無法辨識；`TemporarySegmentRecovery` 補 corrupt 列無檔跳過、丟棄非 MP4 時刪不掉（占用／唯讀）與 mtime 早於起點退回起點；`KeyframeProbe.cs` 100% 行／100% 分支、`TemporarySegmentRecovery.cs` 87.8% 行／100% 分支、Recording 組件 91.2% 行／86.4% 分支，11 專案合併 94.9% 行／85.5% 分支（§294）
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
- **UIAutomation 實機驗收（§455）**：對執行中的 App 以 UIA 驗收 `AccessWindow` 26 頁切換（26/26）與門禁 IO 角色／觸發器 21 個控制項（選門帶入 `DO DO 1（#71）`、觸發器清單 1 筆、套用與更新寫入狀態列），以及 `MapWindow` 的關聯線／分區／圖例切換、分區標籤渲染、時間軸 8 筆、搜尋＋Enter 縮放與資訊卡、DO 圖釘點擊（`PostMessage`，無硬體顯示切換失敗屬預期）皆通過、無例外；crash log 57,641 bytes 無新增、暫存資料已還原；無程式碼變更（§455）
- **合併覆蓋率重測（§454）**：以 §416 方式（coverlet `XPlat Code Coverage` 跑 11 個 .NET 測試專案、合併 12 份 cobertura）重測，合併覆蓋率 **96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；新程式碼：AccessIoMapRepository 96.3% 行／74.2% 分支、AccessIoTriggerMatcher 99.1%／95.8%、MapZonePolygon 100%／100%、MapLinkProjection 94.6%／88.9%、AccessIoTriggerEngine 95.1%／76.7%、AccessDoorIoMonitor 90.1%／80.0%、DoorEventBus 86.5%／75.0%、MapDoorSwipe 0%／0%（僅 WPF 使用）；首次量測 Recording 一條 `SegmentRecorderTests` 偶發紅，重跑全綠；無程式碼變更（§454）
- **全量回歸（§453）**：11 個 .NET 測試專案＋ Web vitest 全部通過（Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084 → .NET 7,912（乾淨 clone 7,907）＋ vitest 115 檔 783）；首次全量僅 `RecordingCapacityApiTests` 一條已知偶發紅，重跑全綠；無程式碼變更、覆蓋率沿用 §416（§453）
- **門禁 IO 角色與地圖表單（Web，§452）**：卡機管理頁新增門禁 IO 角色表單（五角色下拉、`active_low`、`pulse_seconds`，接 `/api/access/doors/{id}/io-links`）與觸發器表單（清單、新增、更新、刪除、試運行，接 `/api/access/io-triggers`）；新增「地圖卡機」頁（地圖選單、關聯線、分區、事件時間軸定時刷新，接 `/api/maps`）；WebApi 補 `GET /api/io/channels` 與 `GET /api/maps`；`i18n.js` 新增 97 個雙語鍵；`app.accessiomap.test.js` +4、`AccessIoMapApiTests` +1 → Api 632、.NET 7,912（乾淨 clone 7,907）、vitest 115 檔 783（§452）
- **門禁×IO×地圖 WebApi 端點（§451）**：新增 `/api/access/doors/{doorId}/io-links`（GET／PUT）、`/api/access/io-triggers`（GET／POST／PUT／DELETE＋`/{id}/test` 乾跑）、`/api/maps/{mapId}/links`（GET／POST／DELETE，唯一鍵 409）、`/api/maps/{mapId}/zones`（GET／POST／PUT／DELETE）、`/api/maps/{mapId}/timeline`（door_events＋alarm_events 合併）；`AccessIoMapApiTests` +8 → Api 631、.NET 7,911（乾淨 clone 7,906）（§451）
- **門禁 IO 對應與觸發器表單（§450）**：卡機管理抽屜新增五種 IO 角色設定（門磁／出口按鈕／電鎖／警報／蜂鳴的通道、`active_low`、`pulse_seconds`，套用／清除寫入 `access_door_io_links`）與刷卡觸發器表單（事件／動作／通道／脈衝／延遲／冷卻／啟用，新增／更新／刪除）；選取門自動帶入；`AccessDoorIoTriggerFormContractTests` +1 → App 1,423、.NET 7,903（乾淨 clone 7,898）（§450）
- **地圖編輯器關聯線與分區編輯（§449）**：`MapEditorWindow` 右欄新增關聯線區塊（來源／目標／類型下拉、新增／停用啟用／刪除，唯一鍵衝突提示）與分區區塊（畫布點擊繪製多邊形頂點、完成／取消、名稱／顏色／門與 DO 清單、新增／更新／刪除；寫入前驗證至少 3 點與座標 0–1）；`MapEditorLinkZoneContractTests` +1 → App 1,422、.NET 7,902（乾淨 clone 7,897）（§449）
- **地圖搜尋與圖例（§448）**：工具列新增搜尋框（門／IO／攝影機名稱不分大小寫篩選、下拉建議、Enter 縮放至圖釘 `_zoom=2.5` 並更新資訊卡）；圖例面板（門禁／DI／DO／攝影機／關聯線狀態色語意）可用 `map.legend.visible` 收合；`MapSearchLegendContractTests` +1 → App 1,421、.NET 7,901（乾淨 clone 7,896）（§448）
- **地圖事件脈衝與時間軸（§447）**：DI 觸發／DO 寫出時對圖釘脈衝一次（橘／藍）；地圖底部新增事件時間軸（最近 50 筆刷卡＋IO 事件，`HH:mm:ss 種類 名稱 狀態`），點一列選取圖釘、高亮關聯線並更新資訊卡，可暫停；`MapTimelineContractTests` +1 → App 1,420、.NET 7,900（乾淨 clone 7,895）（§447）
- **地圖選取資訊卡與統一狀態徽章（§446）**：點卡機／攝影機／IO／分區顯示右側下方資訊卡（標題、即時狀態、開門／看即時／回放／DO ON／DO OFF／區域全開鈕、最近 5 筆相關事件）；DI／DO 圖釘新增狀態徽章（觸發橘／ON 綠含剩餘秒／OFF 灰）；`MapInfoCardContractTests` +1 → App 1,419、.NET 7,899（乾淨 clone 7,894）（§446）
- **地圖分區多邊形與區域全開含 DO（§445）**：新增 `MapZonePolygon`（多邊形解析／內外判定含邊界／重心與標籤位置）；`MapWindow` 顯示 `map_zones` 分區（`map.zones.visible`、填色描邊標籤）、點分區選取區內圖釘、右鍵／工具列「區域全開（含 DO）」二次確認後逐台開門並觸發分區 DO 與各門 `lock_relay`；`MapZonePolygonTests` +9、`MapZoneLayerContractTests` +1 → App 1,418、Shared 840、.NET 7,898（乾淨 clone 7,893）（§445）
- **地圖關聯線投影與圖層（§444）**：新增 `MapLinkProjection`（門↔攝影機／門↔接點／DI→DO／事件→DO／互鎖五種線、狀態色、貝茲控制點）；`MapWindow` 畫關聯線並有 `map.links.visible` 圖層開關與 hover／選取高亮；`MapLinkProjectionTests` +9、`MapLinkLayerContractTests` +1 → App 1,417、Shared 831、.NET 7,888（乾淨 clone 7,883）（§444）
- **門禁×IO×地圖 App 接線（§443）**：桌面 `MainWindow` 建共用 `DoorEventBus`、`AccessIoTriggerEngine`（寫出接 `IoMonitorHost`）與 `AccessDoorIoMonitor`（出口按鈕開門、火警 DI 緊急全開），500ms 計時器輪詢 `IoMonitorHost.States` 餵 DI 再 `DrainDueAsync`；開關 `access.io_map.enabled`、狀態診斷、例外安全降級；`AccessIoMapWiringContractTests` +1 → App 1,416、.NET 7,878（乾淨 clone 7,873）（§443）
- **IO→門禁接線（§442）**：`PongeeDoorMonitor` 寫入刷卡事件後同時發佈 `DoorEventBus`；新增 `AccessDoorIoMonitor`（DI 狀態注入 → 門狀態機 → 觸發引擎；出口按鈕上升沿開門；火警 DI 上升沿緊急全開；`active_low`／`group:N` 範圍）；`AccessDoorIoMonitorTests` +9 → Alarms 718、.NET 7,877（App 1,415；乾淨 clone 7,872）（§442）
- **門禁×IO×地圖接線層（§441）**：`HeliVMS.Alarms` 新增 `DoorEventBus` 與 `AccessIoTriggerEngine`（`door_events` → 觸發器評估 → 注入寫出器執行脈衝／延遲／冷卻／toggle，脈衝到期寫回關閉、新脈衝世代蓋過舊排程）；`AccessIoTriggerEngineTests` +13 → Alarms 709、.NET 7,868（App 1,415；乾淨 clone 7,863）（§441）
- **門禁×IO×地圖連動邏輯核心（§440）**：`HeliVMS.Shared` 新增 `AccessIoTriggerMatcher`（事件／方向／卡號比對、冷卻、延遲佇列、深度上限、去重、每分鐘上限）與 `AccessDoorIoStateMachine`（DI 邊緣含 `active_low`、門開／關／門未關／防拆、出口按鈕授權）；Shared 測試 +19 → Shared 822、.NET 7,855（App 1,415；乾淨 clone 7,850）（§440）
- **門禁×IO×地圖整合資料層（§439）**：schema v94 新增 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers` 四表與對應 Repository（upsert、驗證、`ListMatching`、防自我觸發），FK 皆 `ON DELETE CASCADE`；`AccessIoMapRepositoryTests` +12 → Storage 2,084、.NET 7,836（App 1,415；乾淨 clone 7,831）（§439）
- **門禁×IO×地圖整合設計定稿（§438）**：新增 `docs/ACCESS-IO-MAP.md`（四張新表 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers`、門禁→IO／IO→門禁連動、防迴圈、區域全開含 DO、地圖 UI 與 API、§438–§452 施工表、`FakeIoMonitorHost` 模擬驗證）；`docs/ACCESS-REDESIGN.md` §12.39 摘要；`AccessIoMapDesignContractTests` +1 → App 1,415、.NET 7,824（乾淨 clone 7,819）（§438）
- **Web 門禁文字輸入最小寬度（§437）**：Web 門禁表單的無 type 文字輸入（卡號、姓名、代號等）與 text／password／search／email／tel／url 輸入加上 `min-width: 8ch` 與 `flex: 0 0 auto`，不再被 flex 壓成 0（checkbox／radio 不受影響）；`app.accessinputwidth.test.js` +3 → vitest 114 檔 779（§437）
- **Web 門禁下拉選單最小寬度（§436）**：Web 門禁表單的 `select` 加上 `min-width: 8ch` 與 `flex: 0 0 auto`，不再被 `.row-form` 壓到選項文字只看得到幾個字；`app.accessselectwidth.test.js` +3 → vitest 113 檔 776（§436）
- **Web 門禁日期／時間輸入寬度（§435）**：Web 門禁表單的 `type="date"`／`type="month"`／`type="time"` 欄位加上最小寬度（日期與月份 10ch、時間 7ch、`flex: 0 0 auto`），不再被 `.row-form` 壓到看不到 HH:mm 與年月日；`app.accesstimewidth.test.js` +3 → vitest 112 檔 773（§435）
- **門禁時間欄位樣式統一與窄欄位加寬（§434）**：新增 `Access.TimeCombo` 樣式（最小寬 110px）並套用到 7 個可編輯時間下拉（不再各處寫死寬度）；`Access.DatePicker` 最小寬 120px；時段群組與區段卡號起訖欄位加寬；`AccessTimeFieldWidthContractTests` +1 → App 1,414、.NET 7,823（乾淨 clone 7,818），覆蓋率沿用 §416 重測（§434）
- **門禁時間欄位加寬（§433）**：門禁視窗 7 個可編輯時間下拉由 80px 加寬到 110px，下拉內文字邊距縮小為 4,0,2,0，「08:30」可完整顯示；`AccessTimeFieldWidthContractTests` +1 → App 1,413、.NET 7,822（乾淨 clone 7,817），覆蓋率沿用 §416 重測（§433）
- **地圖 DO 圖釘點擊切換 ON／OFF（§432）**：地圖上的 DO 圖釘左鍵改為切換輸出（走 `IoMonitorHost.WriteOutputByIoChannelAsync`），右鍵仍開回放；成功後圖釘亮綠框、狀態列回報 ON／OFF，失敗顯示原因；主視窗開地圖時傳入 `_ioHost`；`MapDoToggleContractTests` +1 → App 1,412、.NET 7,821（乾淨 clone 7,816），覆蓋率沿用 §416 重測（§432）
- **圖釘清單顯示刷卡即時畫面狀態（§431）**：地圖編輯器的圖釘清單新增「刷卡畫面」欄，卡機圖釘顯示跟隨全域／開啟 N 秒／關閉，非卡機顯示「—」；存完設定會重畫清單並保留選取；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,411、.NET 7,820（乾淨 clone 7,815），覆蓋率沿用 §416 重測（§431）
- **地圖事件刷新後圖釘維持 EMap 圖示（§430）**：地圖攝影機／IO 圖釘的事件刷新改換 EMap 圖示變體（`camera_alarm`／`camera_normal`／`do_normal`／`di_normal`），事件狀態用外框橘色表示，不再把圖示蓋成綠色圓點／藍色方塊；`OnFlashTick` 改閃外框；`MapPinIconPersistenceContractTests` +1 → App 1,410、.NET 7,819（乾淨 clone 7,814），覆蓋率沿用 §416 重測（§430）
- **卡機圖釘可覆寫刷卡即時畫面設定（§429）**：每顆卡機圖釘可在選取後各自設定刷卡即時畫面開關與秒數（`map.door_live_on_swipe.pin{圖釘 id}`／`map.door_live_on_swipe_seconds.pin{圖釘 id}`），沒設定時跟隨全域（`MapDoorSwipe.PickValue`）；地圖編輯器右欄新增「此卡機刷卡即時畫面」區塊（跟隨全域設定／開關／秒數／套用）；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,409、.NET 7,818（乾淨 clone 7,813），覆蓋率沿用 §416 重測（§429）
- **地圖刷卡回放前 3 秒與刷卡即時畫面（§428）**：地圖卡機右鍵「看最近一次刷卡回放」改從刷卡前 3 秒開始（`MapDoorSwipe.ReplayFocusUtc`，無紀錄時 `MessageBox` 提示）；刷卡時可自動顯示綁定攝影機即時畫面（預設 5 秒後自動關閉，`LiveWindow.ShowForSeconds`），開關與秒數在地圖編輯器左欄「刷卡即時畫面」設定（`map.door_live_on_swipe`／`map.door_live_on_swipe_seconds`）；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,408、.NET 7,817（乾淨 clone 7,812），覆蓋率沿用 §416 重測（§428）
- **門禁人員密碼欄位預設 1111（§427）**：桌面人員基本資料密碼欄位預設 `1111`（選列無密碼帶 `1111`、空白補 `1111`），Web 人員表單 `employee-password`／`employee-edit-password` 預設 `1111`（選列無密碼帶 `1111`、新增後重設）；`AccessEmployeePasswordDefaultContractTests` +1 → App 1,407、.NET 7,816（乾淨 clone 7,811），覆蓋率沿用 §416 重測（§427）
- **門禁欄位深色配色與控制器預設帶入（§426）**：門禁表單下拉、日期與核取方塊改深色主題（下拉自訂 `ControlTemplate`、`Access.ComboItem`、`Access.DatePicker`、`Access.Check`），不再白底白字；卡機表單欄位有預設值，選擇控制器後自動帶入下一個可用位址、名稱預設與開門秒數／比對旗標／攝影機／時段群組／不管制／自動開門／一進一出／重複讀卡預設（選列帶入時不覆蓋）；`AccessThemeDarkInputsContractTests` +1 → App 1,406、.NET 7,815（乾淨 clone 7,810），覆蓋率沿用 §416 重測（§426）
- **Web 假日月曆年月改用月份選擇器（§425）**：Web 門禁假日月曆的年月數字輸入換成單一 `type="month"` 月份選擇器（`access-holiday-month`，預設當月、`change` 立即重載、上下月按鈕沿用），新增 `access.holidayMonthPicker` 三語鍵；`app.accessholidaymonth.test.js` +3 → vitest 111 檔 770，.NET 7,814（App 1,405）不變，覆蓋率沿用 §416 重測（§425）
- **門禁日期日曆選擇與時間下拉輸入（§424）**：門禁視窗日期欄位（假日、人員發卡／啟用／失效、預約起迄）改用 `DatePicker` 日曆選擇，時間欄位（定時切換、時段起迄、自動班別起迄、預約時間）改用可編輯下拉（00:00–23:30 每 30 分鐘，可自訂，預設 08:00／18:00）；新增 `AccessDateTimeInputContractTests` +1 → App 1,405、.NET 7,814（乾淨 clone 7,809），覆蓋率沿用 §416 重測（§424）
- **門禁下拉欄位預設選取（Web）（§423）**：Web 門禁 26 頁 34 個靜態下拉的第一選項補上 `selected`（tcp／rs232／3750／card_only／0／online／In／off／clock／day／overwrite／全部／不指定／自動／預設 0）；`fillAccessSelect` 無目前值且第一項非 placeholder 時選第一項，新增 `ensureAccessSelectDefaults()` 補選；`app.accessselectdefaults.test.js` +3 → vitest 110 檔 767，.NET 7,813（App 1,404）不變，覆蓋率沿用 §416 重測（§423）
- **門禁下拉欄位預設選取（§422）**：門禁視窗所有具名下拉在頁面載入時先選好預設值（部門／控制器／門／讀卡機門／模式控制器／時區／卡片／門／連動／電梯門／放行篩選／出勤格式／排程／工具門；連線方式 tcp、鮑率 9600、介面 rs232、讀卡機 card_only／0／online／型號 14 項；並修正讀卡機頁先填門下拉選第一扇門再載入參數）；`AccessComboDefaultsContractTests` +1 → App 1,404、.NET 7,813（乾淨 clone 7,808），覆蓋率沿用 §416 重測（§422）
- **移除舊版門禁頁與進階設定入口（§421）**：`SettingsWindow` 的舊版 `PageAccess`（11 個子面板）與 `ShowLegacyAccessPage` 及專用處理常式全部移除，`AccessWindow` 拿掉「進階設定」按鈕（`AdvancedSettingsButton`／`OpenAdvancedSettings`／`OnAdvancedSettingsClicked`）與不再使用的 `Access.AdvancedSettings*` 三語字串；舊版契約測試改為斷言舊入口不存在，新增 `AccessLegacyRemoval` 共用斷言與 1 條契約測試 → App 1,403、.NET 7,812（乾淨 clone 7,807），覆蓋率沿用 §416 重測（§421）
- **舊版進階設定剩餘缺項補齊（§420）**：§12.20 對照表 34 個舊版區塊全部「已涵蓋」：新版讀卡機頁補完整讀卡機參數與門密碼 Pin1–Pin8，人員頁補部門 CRUD 與進階欄位，訪客頁補匯出／自動巡檢／可通行門清單，卡片權限頁補卡片樓層權限，維護頁補自動備份排程／快照刪除／差異比對，總覽頁補統計長條圖；`AccessLegacyIntegrationContractTests` +1（共 2 條）→ App 1,402、.NET 7,811（乾淨 clone 7,806），覆蓋率沿用 §416 重測（§420）
- **舊版進階設定盤點與缺項補進（§419）**：`SettingsWindow` 舊版 `PageAccess` 的 34 個區塊逐項對照 26 頁（`docs/ACCESS-REDESIGN.md` §12.20）；新版控制器頁補序列埠欄位、parser、心跳失聯門檻、命令下發開關與命令面板，工具頁補測試開門與可通行卡查詢，記錄查詢頁補登入記錄；`AccessLegacyIntegrationContractTests` +1 → App 1,401、.NET 7,810（乾淨 clone 7,805），舊 `PageAccess` 本輪保留；覆蓋率沿用 §416 重測（§419）
- **地圖編輯器旋轉圖示按鈕（§418）**：地圖編輯器右欄角度欄旁新增 `MapRotatePinButton`（↻），選取圖釘後每按一次順時針旋轉 45 度，角度寫回 `map_devices` 並把圖釘圖示以 `RotateTransform` 轉到該角度；`I18n` 新增 `MapEditor.Rotate45` 三語；`MapPinRotateContractTests` +1（共 1 條）→ App 1,400、.NET 7,809（乾淨 clone 7,804），覆蓋率沿用 §416 重測（§418）
- **門禁視窗預設全畫面與進階設定復原（§417）**：`AccessWindow` 改無邊框全螢幕（`WindowStyle="None"`＋`ResizeMode="NoResize"`＋`WindowState.Maximized`），右上角新增全螢幕／視窗模式切換鈕；設定中心改單一實例，重複點「門禁」只把既有視窗帶到前景，不再開多個；復原「進階設定」按鈕與 `ShowLegacyAccessPage` 轉入舊版門禁「卡機」子頁；`AccessWindowContractTests` +1（共 43 條）→ App 1,399、.NET 7,808（乾淨 clone 7,803），覆蓋率沿用 §416 重測（§417）
- **門禁全量回歸與覆蓋率重測（§416）**：11 專案全量回歸全綠（.NET 7,806：Alarms 696／Api 623／App 1,397／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 803／Storage 2,072；乾淨 clone 7,801）＋ vitest 109 檔 764；合併覆蓋率重測 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；`AccessWindowContractTests` +1（共 42 條）後 App 1,398、.NET 7,807（乾淨 clone 7,802）；`docs/ACCESS-REDESIGN.md` 補 §406–§415 地圖卡機成果摘要，`docs/PERFORMANCE-BASELINE.md` 記 §416 基準狀態；App Release 重新建置並重啟（§416）
- **區域全開（§415）**：地圖可 Ctrl+點選或 Shift+拖曳框選多台卡機，按「開啟選取卡機」二次確認後逐台呼叫 `PongeeAccessHost.OpenDoorAsync`，狀態列顯示成功／失敗台數與失敗原因；`MapDoorPinContractTests` +1（共 10 條）；App 1,397、.NET 7,806，覆蓋率沿用 §400（§415）
- **卡機離線／心跳標記（§414）**：地圖卡機圖釘依 `AccessHeartbeatRepository.Get(Door, doorId)` 的 `Online=false` 顯示灰色半透明＋⚠ 標記，tooltip 與狀態列顯示最後心跳；沒有心跳資料時視為未知不誤判；`MapDoorPinContractTests` +1（共 9 條）；App 1,396、.NET 7,805，覆蓋率沿用 §400（§414）
- **進出紀錄視窗強化（§413）**：地圖卡機右鍵的最近 10 筆進出紀錄可依卡號／放行拒絕／日期範圍篩選，匯出 CSV（UTF-8 BOM、首行註解沿用 `access.eventsComment`），雙擊一列開綁定攝影機即時畫面（2 分鐘內）或該時間點回放；`MapDoorPinContractTests` +1（共 8 條）；App 1,395、.NET 7,804，覆蓋率沿用 §400（§413）
- **地圖卡機圖釘刷卡閃爍與資訊徽章（§412）**：收到新 `door_events` 時卡機圖釘白框＋放大閃一下（`_doorFlashTimer`）；圖釘旁徽章顯示卡機名稱／最後刷卡時間／最後卡號（放行綠／拒絕紅，無紀錄隱藏）；`MapDoorPinContractTests` +1（共 7 條）；App 1,394、.NET 7,803，覆蓋率沿用 §400（§412）
- **移除舊版門禁介面並補齊卡機表單（§411）**：AccessWindow 拿掉「進階設定」按鈕與舊版轉入回呼，舊 PageAccess 不再有入口；新版「卡機管理」抽屜補上攝影機綁定、開門秒數、比對旗標、時段／不管制／自動開門群組、一進一出與重複讀卡間隔；`AccessWindowContractTests` 更新 3 條測試，App 1,393、.NET 7,802，覆蓋率沿用 §400（§411）
- **門禁進階設定按鈕修正（§410）**：點「進階設定」改等新版視窗關閉後再切舊版頁，直接開「卡機」子頁並捲回頂端、暫時 Topmost 帶到前景；修正看不到卡機清單與「對應攝影機」下拉的問題；`AccessWindowContractTests` 更新 4 條斷言，App 1,393、.NET 7,802，覆蓋率沿用 §400（§410）
- **地圖卡機圖釘與攝影機連動（§409）**：左鍵點卡機圖釘開 `AccessDoor.CameraChannelId` 綁定的攝影機即時畫面（`LiveWindow.ShowFor`，未綁定在狀態列說明）；右鍵新增「看最近一次刷卡回放」，以最新 `door_events.occurred_at_utc` 開 `PlaybackWindow`，無紀錄顯示提示；`MapDoorPinContractTests` +1（共 6 條）；App 1,393、.NET 7,802，覆蓋率沿用 §400（§409）
- **地圖圖釘套用 EMap 圖示（§408）**：沿用 QCV8001 `EMap/obj` 的攝影機／ACC 卡機／DI／DO 圖示，複製到 `Assets/Map` 並以 `ImageBrush` 套在圖釘上，卡機圖釘依刷卡狀態切換 normal／granted／denied，缺檔退回色塊；`MapDoorPinContractTests` +1（共 5 條）；突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤；App 1,392、.NET 7,801，覆蓋率沿用 §400（§408）
- **地圖卡機圖釘資料庫約束升級（§407）**：修正舊 `map_devices` 的 CHECK 只允許 `camera`／`io` 造成放置卡機圖釘失敗；`SqliteStore.Initialize` 無條件檢查並交易內重建表，允許 `camera`／`io`／`di`／`do`／`door` 並保留既有圖釘；`MapRepositoryTests` +2；突變 3 處紅（已還原），Release 建置 0 警告／0 錯誤；.NET 7,800（App 1,391、Storage 2,072），覆蓋率沿用 §400（§407）
- **門禁視窗 UIAutomation 實機驗證（§403）**：對執行中的 App 以 UIAutomation 從設定中心側欄開新版 `AccessWindow`，逐一切 26 頁、抽屜開關、Esc／Enter、群組摺疊與導覽方向鍵；修正群組摺疊時方向鍵卡住（只巡覽可見按鈕）與表格 Enter 被視窗快捷鍵搶走（先排除焦點在表格內）；`AccessWindowContractTests` +2（共 41 條）；Release 建置 0 警告／0 錯誤，突變 3 處紅（已還原）；App 1,391、.NET 7,798，覆蓋率沿用 §400（§403）
- **門禁視窗尺寸夾入工作區（§404）**：`AccessWindow` 開窗時以共用 `WindowFit.ClampToWorkArea(Window)`（純計算 `HeliVMS.Shared.WindowFitPlanner`）夾進 `SystemParameters.WorkArea`，同步縮小 MinWidth／MinHeight 並置中，修正高 DPI 小螢幕（工作區 1128×704 DIP）被 1280×820 撐出畫面、標題列移不回來；`WindowFitPlannerTests` +9、`AccessWindowContractTests` +1（共 39 條）；App 1,383、.NET 7,790，覆蓋率沿用 §400（§404）
- **門禁視窗開啟修正（§402）**：`AccessWindow.xaml` 根元素改用 `DynamicResource` 解析 `Access.Bg`／`Access.Text`（原本 `StaticResource` 在 `Window.Resources` 載入前就解析，`new AccessWindow()` 丟 `XamlParseException`，被全域例外處理吞掉，症狀是設定中心點「門禁」沒反應）；`AccessWindowContractTests` +1；App 1,382、.NET 7,780，覆蓋率沿用 §400（§402）
- **門禁入口修正（§401）**：設定中心側欄「門禁」與工具卡都改開新版 `AccessWindow`（26 頁／3 分組），舊 `PageAccess` 降為新版標題列「進階設定」並保留心跳／解析器／攝影機綁定等設定；App 1,381、.NET 7,779，覆蓋率沿用 §400（§401）
- **門禁覆蓋率補強（§400）**：8 個 Access*／Pongee* 檔補 19 條不需硬體的測試，.NET 7,776（App 1,378）＋ vitest 109 檔 764；合併覆蓋率 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823），門禁範圍 98.8%／91.8%（§400）
- **門禁收尾重測（§399）**：11 專案全綠（.NET 7,756：App 1,377；vitest 109 檔 764）、合併覆蓋率 96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）；`bin` Release 輸出確認仍跟得上原始碼（§399）
- **Web 門禁頁首 i18n 與單塊整列（§398）**：頁首群組名改走 `t()`（語言切換即重繪）、單一可見區塊加 `is-single` 跨整列；vitest 109 檔 764（+1 檔 +4）（§398）
- **Web 門禁頁面結構收尾（§397）**：共用頁首工具列（群組名＋頁碼）與卡片網格包住 65 個 `.access-block`，區段標題與工具列統一樣式；vitest 108 檔 760（+1 檔 +4）（§397）
- **Web 門禁視覺重設計（§396）**：`styles.css` 新增 `#panel-access` 深色主題（底 `#0B1B2E`／面板 `#12233C`／主色 `#2660AA`）、導覽 active 與摺疊符號、`:focus-visible` 焦點框、卡片與表格 hover、輸入框樣式，與桌面 Brand 色票一致；vitest 107 檔 756（+1 檔 +4）（§396）
- **門禁建置輸出驗證（§395）**：Release 建置到暫存與正式 `bin`（`HeliVMS.App.dll` 更新為 2026/12/31 04:13:58），確認 `accesswindow.baml`／`accesstheme.baml` 在輸出、STA harness 實建 `AccessWindow`（26 頁／3 組／主題解析成功）；`docs/ACCESS-REDESIGN.md` 新增 §12.3 步驟與結果；App 1,377（+1）（§395）
- **門禁收尾全量回歸＋覆蓋率重測（§394）**：11 專案全綠（.NET 7,756：App 1,377；vitest 106 檔 752）、合併覆蓋率 96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）；`docs/ACCESS-REDESIGN.md` 階段成果摘要數字更新（§394）
- **門禁 Web／桌面操作對等表（§393）**：`docs/ACCESS-REDESIGN.md` 新增 §12.2 十列對照表（導覽上下鍵／跨組／群組摺疊／切頁焦點／Esc／Enter／aria／CSV 匯出／深連結／i18n，逐列附節次）；App 1,377（+1）；覆蓋率沿用 §386（§393）
- **門禁導覽摺疊代號跨端一致（§392）**：Web `data-nav-group` 與桌面 `NavGroupId` 共用 `overview-people`／`readers-rules`／`events-maintenance`，狀態分別存 `helivms.accessNavCollapsed`／`access.navCollapsed`（記在 `ACCESS-REDESIGN.md` §12.1）；桌面 `NavHintText` 補 tooltip；vitest 106 檔 752（+1 檔 +3）、App 1,373（+1）；覆蓋率沿用 §386（§392）
- **門禁導覽摺疊持久化與可聚焦標題（§391）**：桌面 `AccessWindow` 群組摺疊狀態寫進 `app_settings`（`access.navCollapsed`，代號與 Web `data-nav-group` 一致）、群組標題改可聚焦按鈕（Tab 可到、Enter／Space 切換）；App 1,372（+1）；覆蓋率沿用 §386（§391）
- **門禁導覽群組摺疊與跨組鍵盤（§390）**：Web 三個導覽群組標題可摺疊（`aria-expanded`，狀態記 localStorage）、左右鍵在 3 組間切換；WPF `AccessWindow` 導覽標題可點擊摺疊並加鍵盤提示列（↑↓ 換頁、←→ 換組）；vitest 105 檔 749（+1 檔 +4）、App 1,371（+1）；覆蓋率沿用 §386（§390）
- **門禁導覽方向鍵（§389）**：Web 左側欄加 roving tabindex（僅目前頁在 Tab 順序）與 ArrowUp／ArrowDown／Home／End 環狀移動；WPF `AccessWindow` 導覽鈕同樣支援 Up／Down／Home／End；vitest 104 檔 745（+1 檔 +2）、App 1,370（+1）；覆蓋率沿用 §386（§389）
- **Web 門禁鍵盤與無障礙對齊（§388）**：切頁後焦點移到頁面標題、Esc 收合深連結面板並還焦點給匯出鈕、匯出鈕加 `aria-keyshortcuts`、刷卡記錄表加 `aria-label`；門禁 i18n 雙語缺鍵檢查（0 缺）；vitest 103 檔 743（+1 檔 +4）；覆蓋率沿用 §386（§388）
- **門禁階段總結（§387）**：`docs/ACCESS-REDESIGN.md` 開頭改為「階段完成」並加階段成果摘要表（P1–P6＋§362–§386 桌面對齊、schema v92、.NET 7,747／vitest 739、覆蓋率 96.2%／87.8%、G1–G13 pending-hardware）；`docs/REMAINING-WORK.md` 門禁條目收斂成只剩 pending-hardware 清單；`AccessWindowContractTests` +1；App 1,369、.NET 7,748（乾淨 clone 7,743）（§387）
- **門禁最後收尾（§386）**：時間區多段時段編輯（`mask,HH:mm,HH:mm;…`）、卡片 CSV 匯入略過已存在卡號；11 專案全量回歸（.NET 7,747：App 1,368；vitest 102 檔 739）＋合併覆蓋率 96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）；`AccessWindowContractTests` +1（§386）
- **門禁未齊項收尾（§385）**：桌面「時間區與假日月曆」頁加時段區段取代（星期遮罩／起／迄 → `SetSegments`）與假日類型設定（holiday／flexible → `SetHolidayKind`）；報表欄位記在 `app_settings` 的 `access.reportCols`；三語各補 6 鍵；`AccessWindowContractTests` +1；App 1,367、.NET 7,746（乾淨 clone 7,741）（§385）
- **門禁主題收尾：報表欄位／匯入模式／監看間隔與桌面對照表（§384）**：報表每日檔可選欄位、備份匯入可選 overwrite／skip／addonly、即時監看輪詢間隔可調（1–60 秒）；`docs/ACCESS-REDESIGN.md` 新增 §12 桌面 vs Web 26 頁對照表與未對齊清單；三語各補 5 鍵；`AccessWindowContractTests` +1；App 1,366、.NET 7,745（乾淨 clone 7,740）（§384）
- **桌面門禁收尾二：卡片批次與即時監看＋覆蓋率重測（§383）**：卡片頁可對目前表格（過濾後）批次啟用／停用／刪除（二次確認）；「即時監看」頁改用每 2 秒輪詢本機 `door_events`（`ListAfterId`）把新事件插到表格最前面（桌面無 WebApi 位址，故不走 WebSocket）；11 專案全量回歸（.NET 7,744：App 1,365；vitest 102 檔 739）＋合併覆蓋率 96.2% 行（65,219/67,772）／87.8% 分支（20,907/23,823）；`AccessWindowContractTests` +1（§383）
- **桌面門禁最後兩塊：卡片 CSV 匯入與模擬判定／解碼器（§382）**：卡片頁可匯入 CSV（`AccessCardCsv.Parse` 後逐列新增並回報成功／錯誤列數）；工具頁加模擬刷卡判定（`AccessDecision.Evaluate` 卡／門／時間＋時段與假日）與解碼預覽（`PongeeRecordParser`）；三語各補 7 鍵；`AccessWindowContractTests` +1；App 1,364、.NET 7,743（乾淨 clone 7,738）（§382）
- **桌面門禁收尾：卡片展延與報表每日日期檔＋覆蓋率重測（§381）**：卡片頁可展延選取卡有效迄日 N 天；報表頁可把近 N 天查詢結果依日分檔（`access-YYYYMMDD.txt`）匯出到資料夾；11 專案全量回歸（.NET 7,742：App 1,363；vitest 102 檔 739）＋合併覆蓋率 96.2% 行（65,165/67,721）／87.8% 分支（20,906/23,823）；`AccessWindowContractTests` +1（§381）
- **桌面門禁出勤排程與備份匯入（§380）**：出勤記錄頁加接收格式／排程設定與立即執行；維護頁加設定備份乾跑匯入、匯入、快照回滾；表格雙擊列把焦點帶進抽屜；三語各補 19 鍵；`AccessWindowContractTests` +1；App 1,362、.NET 7,741（乾淨 clone 7,736）（§380）
- **桌面門禁表單抽屜與 Web 對齊三頁（§379）**：編輯表單改右側抽屜（標題＋關閉鈕、Esc 關閉、Enter 送出、表格 Enter 聚焦首欄）；記錄查詢可設天數／筆數／卡號／放行（存 `app_settings`）；異常偵測可設排程並立即執行；維護頁可匯出設定 JSON 與建立快照；三語各補 11 鍵；`AccessWindowContractTests` +1；App 1,361、.NET 7,740（乾淨 clone 7,735）（§379）
- **桌面門禁視窗 UI 重設計＋補齊 5 頁寫入（§378）**：新增 `AccessTheme.xaml`（色票／按鈕／輸入框／卡片／DataGrid／空狀態樣式），版面改為分組導覽＋頁標題列＋工具列（關鍵字過濾與列數徽章）＋卡片式表格＋空狀態；表單改成卡片式 WrapPanel；補上讀卡機參數與門密碼、定時切換讀卡模式、裝置模式、時間區類型、卡片↔門權限 5 頁寫入表單；三語各補 22 鍵；`AccessWindowContractTests` +1；App 1,360、.NET 7,739（乾淨 clone 7,734）（§378）
- **桌面匯出首行註解推廣與覆蓋率重測（§377）**：首行註解推廣到所有桌面頁面（`# helivms-access page=… rows=… exported=…Z`，刷卡記錄仍帶 days／limit），共用 `access.eventsComment` 開關；11 專案全量回歸（.NET 7,738：App 1,359；vitest 102 檔 739）＋合併覆蓋率 96.2% 行（64,969/67,553）／87.6% 分支（20,880/23,823）；`AccessWindowContractTests` +1（§377）
- **桌面刷卡記錄匯出首行註解（§376）**：桌面「刷卡記錄」頁加「匯出首行註解」勾選（存 `app_settings` 的 `access.eventsComment`，預設開），匯出時第一行寫 `# access-events days=… limit=… exported=…Z`，匯出提示標示是否含首行註解；三語各補 2 鍵；`AccessWindowContractTests` +1；App 1,358、.NET 7,737（乾淨 clone 7,732）（§376）
- **桌面刷卡記錄近 N 天條件（§375）**：桌面「刷卡記錄」頁加天數輸入（存 `app_settings` 的 `access.eventsDays`，夾 1–365），查詢改用 `FromUtc = 現在 − N 天`；匯出檔名為 `access-events-{days}d-limit{limit}.csv`；三語各補 2 鍵；`AccessWindowContractTests` +1；App 1,357、.NET 7,736（乾淨 clone 7,731）（§375）
- **桌面刷卡記錄上限與門檻設定檔（§374）**：桌面 `AccessWindow`「刷卡記錄」頁加筆數上限輸入（存 `app_settings` 的 `access.eventsLimit`，夾 1–500）與匯出前「將匯出 N 列」提示＋二次確認；`scripts\bench-compare.ps1` 門檻改讀 `benchmarks/thresholds.json`（`defaultPercent`／`overrides`）取代腳本硬編清單；三語各補 5 鍵；`AccessWindowContractTests` +1、`PerformanceBenchmarkContractTests` +1；App 1,356、.NET 7,735（乾淨 clone 7,730）（§374）
- **首行註解記憶確認與共用上限提示（§373）**：`access-events-comment` 確認沿用 §312 共用鍵（`helivms.export.comment`，與 `events-comment`／`settings-export-comment` 同步）並補 tooltip `access.eventsCommentHint`；`access-inquiry-limit`／`audit-limit` 共用 `access.eventsLimitHint` tooltip；zh-TW／en 各補 1 鍵；vitest 102 檔 739（+1 檔 +3）；覆蓋率沿用 §370（§373）
- **Web 筆數上限記憶與匯出清零（§372）**：`access-events-limit` 記入 localStorage（`helivms.accessEventsLimit`，只記 1–500，重整後沿用）、匯出成功後自動清除未讀計數、筆數上限輸入補 tooltip `access.eventsLimitHint`；zh-TW／en 各補 1 鍵；vitest 101 檔 736（+1 檔 +3）；覆蓋率沿用 §370（§372）
- **效能門檻校正（§371）**：`--quick` 重測 6 類別 10 條基準、`bench-compare.ps1 -UpdateBaseline` 重建基線並比較（OK 10／WARN 0／REGRESSION 0，exit 0）；`docs/PERFORMANCE-BASELINE.md` 更新 §371 基線表與門檻表；`PerformanceBenchmarkContractTests` +1；App 1,354、.NET 7,733（乾淨 clone 7,728）（§371）
- **全量回歸＋合併覆蓋率重測（§370）**：11 專案全量回歸（.NET 7,732：App 1,353；vitest 100 檔 733）；合併覆蓋率 96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）；`scripts/verify-all.ps1 -SkipBenchmarks` 實跑（11 專案＋vitest，兩條已知偶發失敗、腳本回結束碼 1 並列出失敗專案）（§370）
- **桌面門禁最後寫入（§369）**：「權限群組 TG」頁加門×時段矩陣格設定／清除（`SetMatrixCell`）；「電梯／樓層控制」頁加樓層繼電器對應新增／刪除（`AccessElevatorRelayRepository`）與繼電器名稱清除；三語各補 8 鍵；`AccessWindowContractTests` +1；App 1,353、.NET 7,732（乾淨 clone 7,727）（§369）
- **桌面門禁寫入收尾（§368）**：「緊急全開」頁（範圍／群組編號＋觸發與解除，皆二次確認）、「訪客／臨時卡」頁新增訪客預約區（新增／轉訪客卡／取消／刪除；表格加 Kind 欄同時列訪客卡與預約）；三語各補 20 鍵；`AccessWindowContractTests` +1；App 1,352、.NET 7,731（乾淨 clone 7,726）（§368）
- **桌面門禁寫入續補四（§367）**：「反脅迫／區段／個人對應」頁（脅迫碼設定／刪除、區段卡號新增／更新／刪除、個人門禁新增／更新／刪除／清空全部）、「訪客／臨時卡」頁（發卡／更新／報到／離場／撤銷／刪除）；三語各補 22 鍵；`AccessWindowContractTests` +1；App 1,351、.NET 7,730（乾淨 clone 7,725）（§367）
- **桌面門禁寫入續補三（§366）**：「電梯／樓層控制」頁（樓層群組新增／更新／刪除、樓層繼電器命名、門對應樓層）、「自動班別與告警時區」頁（自動班別與告警時區新增／更新／刪除）；三語各補 19 鍵；`AccessWindowContractTests` +1；App 1,350、.NET 7,729（乾淨 clone 7,724）（§366）
- **桌面門禁寫入續補二（§365）**：「權限群組 TG」頁（群組新增／更新／刪除＋成員新增／移除）、「連動與互鎖」頁（互鎖群組新增／刪除、門連動來源／目標門下拉＋模式新增／刪除）；三語各補 17 鍵；`AccessWindowContractTests` +1；App 1,349、.NET 7,728（乾淨 clone 7,723）（§365）
- **桌面門禁寫入續補（§364）**：「控制器」頁（新增／更新／刪除裝置）、「卡機管理」頁（門的新增／更新／刪除，控制器下拉＋方向）、「時段與假日」頁（群組／時間區／假日新增刪除）；三語各補 9 鍵；`AccessWindowContractTests` +1；App 1,348、.NET 7,727（乾淨 clone 7,722）（§364）
- **桌面門禁寫入操作（§363）**：「卡片與權限」頁與「人員基本資料」頁新增編輯表單（新增／更新／刪除，選列帶入、刪除前確認、更新保留既有有效期間與密碼等欄位），走 `AccessCardRepository.Add/Update/Delete`、`AccessEmployeeRepository.Add/Update/Delete`＋部門下拉；三語各補 9 鍵；`AccessWindowContractTests` +1；App 1,347、.NET 7,726（乾淨 clone 7,721）（§363）
- **桌面門禁管理視窗（§362）**：`src\HeliVMS.App\AccessWindow.xaml(.cs)`＋`AccessPageCatalog.cs` 把 Web 門禁左側欄 26 個頁面搬到 WPF（3 分組導覽、DataGrid 顯示、重新整理、匯出 CSV），資料直接走 HeliVMS.Storage 服務（免 HTTP／免金鑰）；設定中心「工具」卡新增 `AccessButton`；`I18n` 三語各補 95 鍵；`AccessWindowContractTests` +4、`WpfI18nContractTests` 棘輪清單加 AccessWindow；App 1,346、.NET 7,725（乾淨 clone 7,720）、vitest 100 檔 733（§362）
- **左側欄導覽標籤只用中文（§361）**：門禁左側欄的「人員基本資料」「定時切換讀卡模式」「電梯／樓層控制」「門禁設定備份」改用導覽專用鍵（`access.employeesNav`／`switchCardNav`／`elevatorNav`／`backupNav`），中文不含 `（Pongee …）`／`（JSON）` 英文字尾；頁面標題仍保留 Pongee／JSON 對照；vitest 100 檔 733（+1 檔 +2）；覆蓋率沿用 §360（§361）
- **全量回歸＋CSV 匯出快速鍵通用化（§360）**：11 專案全量回歸（.NET 7,718：App 1,339；vitest 99 檔 731）；合併覆蓋率 合併覆蓋率 96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）；10 顆 CSV 匯出鈕（刷卡記錄／卡片／出勤日明細與依卡彙總／查詢卡機可通行卡／異常／事件搜尋／訪客／稽核／資料庫維護）掛 `data-csv-export`，Ctrl+Shift+E 觸發目前可見區塊的那一顆（`visibleCsvExportButton`）；`app.csvshortcut.test.js` +2（§360）
- **Web 事件中心匯出範圍記憶與快速鍵（§359）**：`access-events-export-scope` 選擇記入 localStorage（`helivms.accessExportScope`，重整後沿用）、刷卡記錄頁可見時 Ctrl+Shift+E 觸發匯出、匯出鈕 tooltip 補 `access.eventsExportShortcut`；zh-TW／en 各補 1 鍵；vitest 98 檔 729（+1 檔 +3）；覆蓋率沿用 §358（§359）
- **全量回歸＋Web 事件中心匯出範圍選項（§358）**：11 專案全量回歸（.NET 7,718：App 1,339；vitest 97 檔 726）；合併覆蓋率 合併覆蓋率 96.2% 行（64,368/66,929）／87.8% 分支（20,905/23,823）；刷卡記錄頁新增 `access-events-export-scope` 下拉（匯出表格列／匯出未讀事件），暫停期間收到的即時事件保留在 `accessEventsUnread`（最近 200 筆），未讀匯出檔名附 `-unread`；zh-TW／en 各補 6 鍵；vitest +1 檔 +3（§358）
- **Web 事件中心匯出前檢查（§357）**：`accessEventsExportPrecheck()` 檢查表格列數與暫停未讀數；匯出前於 `access-events-export-hint` 顯示「將匯出 N 列」或「另有 N 筆未讀」提示；有未讀時檔名附 `pausedN`；zh-TW／en 各補 2 鍵；vitest 96 檔 723（+1 檔 +3）；覆蓋率沿用 §355（§357）
- **Web 事件中心狀態持久化與分頁標題未讀數（§356）**：`helivms.accessLiveCount`／`helivms.accessLivePaused` 寫入 localStorage（重整後保留暫停狀態與未讀計數）、`document.title` 顯示未讀事件數（恢復或按 `access-events-live-clear` 清零後還原為 `app.title`）、zh-TW／en 各補 2 鍵；vitest 95 檔 720（+1 檔 +3）；覆蓋率沿用 §355（§356）
- **全量回歸＋Web 事件中心暫停／恢復（§355）**：11 專案全量回歸（.NET 7,718：App 1,339；vitest 94 檔 717）；合併覆蓋率 合併覆蓋率 96.2% 行（64,372/66,929）／87.8% 分支（20,906/23,823）；刷卡記錄頁新增 `access-events-live-toggle`（暫停／恢復即時更新）與 `access-events-live-count` 事件計數徽章（暫停期間仍計數並提示、恢復時重新載入補齊）；zh-TW／en 各補 5 鍵；vitest +1 檔 +3（§355）
- **CI 工作流程對應（§354）**：`.github/workflows/ci.yml` 對齊 `verify-all.ps1` 步驟：新增 `workflow_dispatch` 的 `skip_benchmarks` 輸入、`Benchmark quick (--quick)` 與 `Benchmark compare`（`scripts/bench-compare.ps1`，CI 無基線結束碼 2 只提示、不失敗；`skip_benchmarks=true` 或 `SKIP_BENCHMARKS=true` 略過）；`docs/RELEASE-PROCESS.md` 新增 §3.3 CI 對應；App `CiWorkflowContractTests` +2；App 1,339、.NET 7,718（乾淨 clone 7,713）、vitest 93 檔 714；覆蓋率沿用 §353（§354）
- **一鍵驗證腳本（§353）**：新增 `scripts/verify-all.ps1`（一次跑 11 個 .NET 測試專案＋Web vitest＋`--quick` 基準＋`bench-compare.ps1` 門檻比較；支援 `-SkipBenchmarks`、`-ThresholdPercent`；無基線時提示 `-UpdateBaseline` 不視為失敗）；`docs/RELEASE-PROCESS.md` 新增 §3.2 用法；App `VerifyAllScriptContractTests` +2；App 1,337、.NET 7,716（乾淨 clone 7,711）、vitest 93 檔 714；覆蓋率 合併覆蓋率 96.2% 行（64,374/66,929）／87.8% 分支（20,907/23,823）（§353）
- **發布流程整合效能門檻（§352）**：`docs/RELEASE-PROCESS.md` 發布檢查清單加入 `--quick`＋`scripts/bench-compare.ps1` 步驟與 §3.1（首次 `-UpdateBaseline` 建立基線、結束碼 0／1／2 說明）；`CHANGELOG.md` 補 §344–§352 條目；`ReleaseVersionContractTests` 同步（涵蓋 §303–§352、門檻步驟斷言）；App 1,335、.NET 7,714（乾淨 clone 7,709）、vitest 93 檔 714；覆蓋率沿用 §350（§352）
- **效能基準回歸門檻與比較工具（§351）**：`BenchmarkEntry.NormalizeArgs` 支援 `--quick` 快速模式（in-process 短 job）；新增 `scripts/bench-compare.ps1`（解析 `*-report.csv` 的 ShortRun Mean、與基線比較、OK／WARN／REGRESSION／NEW、`-ThresholdPercent` 預設 25%（Media／WebApi 50%）、`-UpdateBaseline`、超門檻 exit 1）；`docs/PERFORMANCE-BASELINE.md` 新增快速模式、比較工具用法與回歸門檻表（10 項基準）；`.gitignore` 加 `benchmarks/results/`；App `PerformanceBenchmarkContractTests` +2；App 1,335、.NET 7,714（乾淨 clone 7,709）、vitest 93 檔 714；覆蓋率沿用 §350（§351）
- **全量回歸＋效能基準擴充（§350）**：11 專案全量回歸（.NET 7,712：App 1,333；vitest 93 檔 714）；合併覆蓋率 合併覆蓋率 96.2% 行（64,372/66,929）／87.8% 分支（20,907/23,823）；`benchmarks/HeliVMS.Benchmarks` 新增 `HealthDiagnosticsBenchmarks`（GetReport 1.65 ms）、`AccessEventStreamBenchmarks`（MaxId 36.8 µs／Idle 82.6 µs／Backlog100 498.0 µs）、`WebApiEndpointBenchmarks.GetHealth`（9.05 ms）；更新 `docs/PERFORMANCE-BASELINE.md`；App 契約測試 +1（§350）
- **Web 事件即時串流強化（§349）**：沿用 `/api/access/events/ws`，事件進來時即時更新「即時監看」表格（前插新列、上限 50 列）與明細欄位，新增 `access-monitor-live` 連線狀態與 `access.monitorLiveNew` 新事件提示（免輪詢）；zh-TW／en 各補 1 鍵；vitest +1 檔 +3（93 檔 714）；.NET 7,711 不變、覆蓋率沿用 §348（96.2% 行／87.8% 分支）（§349）
- **桌面系統健康診斷（§348）**：`SystemHealthWindow` 接上 `SystemHealthDiagnosticsService`（建構子可選 `SqliteStore?`，MainWindow／SettingsWindow 傳入 `_store`），新增 `HealthDiagnosticsText` 顯示 DB 大小／磁碟剩餘／錄影保留（檔數／段數）／最近錯誤事件（最多 3 筆）；`I18n.cs` 三語各補 5 鍵（`Health.Diagnostics*`）；App `SystemHealthDiagnosticsContractTests` +3；App 1,332、.NET 7,711（乾淨 clone 7,706）、vitest 92 檔 711；合併覆蓋率 合併覆蓋率 96.2% 行（64,387/66,944）／87.8% 分支（20,906/23,823）（§348）
- **系統健康檢查／診斷面板（§347）**：新增 `SystemHealthDiagnosticsService`（DB 大小、磁碟空間、錄影保留統計、最近錯誤事件）；`GET /api/health` 擴充 `databaseBytes`／`disk`／`recording`／`recentErrors`／`checkedAtUtc`（舊欄位相容、免金鑰）；Web 維護頁新增「系統健康檢查」區塊與錯誤事件表；Storage +3、Api +2、Web +3；.NET 7,708（乾淨 clone 7,703）、vitest 92 檔 711；合併覆蓋率 合併覆蓋率 96.2% 行（64,354/66,914）／87.8% 分支（20,905/23,823）（§347）
- **全量回歸＋Recording 真實 ffmpeg 匯出（§346）**：11 專案全量回歸（.NET 7,703：Recording 657→662，其餘不變；vitest 91 檔 708）；合併覆蓋率 合併覆蓋率 96.2% 行（64,187/66,723）／87.8% 分支（20,879/23,793）；新增 `ExportServiceFfmpegTests` +2（`SkippableFact`：真 ffmpeg 匯出 MP4／aac 音軌／SHA-256 附檔＋簽章收據、遮蔽濾鏡匯出）（§346）
- **Web 即時監看進出記錄輪詢（§345）**：Web「即時監看」頁新增「進出記錄（輪詢）」面板（接 `/api/access/login-records?limit=50`、自動更新開關 3 秒輪詢、重新整理鈕、新進出記錄提示、離開頁面自動停輪詢）；zh-TW／en 各 12 鍵；vitest +1 檔 +3（91 檔 708）；.NET 7,701 不變、覆蓋率沿用 §344（96.2% 行／87.8% 分支）（§345）
- **Media 濾鏡層真實路徑（§344）**：新增 `tests/HeliVMS.Recording.Tests/RedactionAndDewarpFfmpegTests.cs` +3（`SkippableFact`）：以真實 ffmpeg 驗證 `DewarpService` v360 矯正輸出（大小／SHA-256／ffprobe 時長）、`RedactionService` 區域模糊＋實心遮罩輸出、`RenderPreview` 產出 PNG 簽章；Recording 657 → 660、.NET 7,701（乾淨 clone 7,696）、vitest 90 檔 705；合併覆蓋率 合併覆蓋率 96.2% 行（64,178/66,723）／87.8% 分支（20,877/23,793）（§344）
- **發布流程（§343）**：新增 `CHANGELOG.md`（Keep a Changelog 1.1.0／SemVer，涵蓋 §303–§343）、`docs/RELEASE-PROCESS.md`（版本號單一來源、版本標籤與版本說明、安裝／升級／回滾路徑）、`scripts/release-tag.ps1`（檢查版本一致並輸出 release notes／可選 `-CreateTag`）；新增 `ReleaseVersionContractTests` +3；.NET 7,698（乾淨 clone 7,693）、vitest 90 檔 705；無 src 變更、覆蓋率沿用 §341（§343）
- **效能基準（§342）**：新增 `benchmarks/HeliVMS.Benchmarks`（BenchmarkDotNet 0.14.0、`[ShortRunJob]`，納入 `HeliVMS.slnx` 與 `packages.lock.json`）量測 Storage 查詢（2000 筆進出記錄 4.57 ms）／錄影段寫入（Begin+Complete 473.6 µs）／Media 探測解析（ParseDuration 139.6 ns、ParseFrameTimestamps 1.55 µs）／WebApi 端點（GET /api/access/models 7.22 ms）；新增 `docs/PERFORMANCE-BASELINE.md` 與 `benchmarks/run-benchmarks.ps1`；App `PerformanceBenchmarkContractTests` +3；.NET 7,695（乾淨 clone 7,690）、vitest 90 檔 705；基準專案不列入測試計數與覆蓋率（§342）
- **全量回歸與合併覆蓋率重測（§341）**：11 專案全綠（.NET 7,692：Alarms 689／Api 621／App 1,323／Devices 499／Licensing 82／Media 230／Qctek 553／Recording 657／Rtc 187／Shared 794／Storage 2,057；vitest 90 檔 705）；合併覆蓋率 96.2% 行（64,183/66,723）／87.8% 分支（20,875/23,793）；ARCHITECTURE §21.1 數字校正（§341）
- **門禁重設計控制器命令 Web 補齊（§340）**：Web「控制器」頁控制器命令區塊補齊 §333 全部 20 種佔位命令（時間設定／查詢、校時、遠端開門、讀取進出記錄、參數設定／查詢、樓層／人員門禁／群組／假日參數設定、三類時間區上傳、清除五項、重置離線模式），全部走 `parameter-apply` 並寫稽核；zh-TW／en 各補 14 鍵；vitest +1（90 檔 705）；.NET 7,692 不變、合併覆蓋率沿用 §338（96.2% 行／87.8% 分支）（§340）
- **門禁重設計控制器命令 Web 佔位（§339）**：Web「控制器」頁新增「控制器命令（待硬體）」區塊（控制器下拉＋六個佔位鈕：清除暫存筆數／人員門禁記錄／時間區／群組權限／假日／重置離線模式），逐項走 `POST /api/access/devices/{id}/parameter-apply`（pending-hardware，稽核 `access.parameter.apply`）；zh-TW／en 各 10 鍵；vitest +1 檔 +3（90 檔 704）；.NET 7,692 不變、合併覆蓋率沿用 §338（96.2% 行／87.8% 分支）（§339）
- **門禁重設計剩餘缺口追蹤與樓層佔位（§338）**：`docs/ACCESS-REDESIGN.md` §11 改為逐條追蹤對照表（缺口／影響／對應待辦／可否先做佔位端點，G1–G13）；`docs/REMAINING-WORK.md` 新增硬體待辦對照表；補不需硬體的佔位端點與 UI：`POST /api/access/elevators/upload`、`/floor-relays/upload`、`/door-elevators/upload`（pending-hardware）、`GET /api/access/devices/{id}/floor-plan`、`POST .../floor-plan/apply`（`floors` 草稿＋`set_floor_params` 工作 pending-hardware）；Web 電梯頁新增樓層參數上傳與樓層參數規劃區塊；Storage +3、Api +2、Web +3；.NET 7,692（乾淨 clone 7,687）、vitest 89 檔 701（§338）
- **門禁重設計總收尾（§337）**：11 專案全量回歸＋合併覆蓋率重測（.NET 7,687、vitest 88 檔 698）；`docs/ACCESS-REDESIGN.md` 補 P1–P6 總表（狀態／schema／後端／Web 分頁／桌面）與剩餘缺口（pending-hardware 清單）；新增 `AccessRedesignSummaryContractTests` +3；合併覆蓋率 96.2% 行（64,025/66,568）／87.8% 分支（20,865/23,783）
- **門禁重設計 P6 Web 頁**：Web 新增「出勤記錄與接收排程」頁（導覽目標 `attendance-records`，沿用 3 導覽群組與 `#access/<page>`）：出勤彙總、自訂文字檔格式清單／編輯、自動接續接收排程清單／新增／執行／刪除、進出記錄匯入／匯出；接上 §335 端點；zh-TW／en 各 40 鍵；vitest +1 檔 +3（88 檔 698）；.NET 7,684 不變（§336）
- **門禁重設計 P6**：schema v92 新增自訂文字檔格式 `access_record_formats` 與自動接續接收排程 `access_record_schedules`；`AccessRecordImport.cs`（欄位順序驗證、文字檔解析／輸出、出勤彙總、排程到期規則、匯入服務）；新端點記錄格式 CRUD、排程 CRUD 與執行（無文字回 pending-hardware 佔位）、`POST /api/access/login-records/import`、`GET .../export`（text/plain）、`GET .../attendance`；Storage +6、Api +5；.NET 7,684（乾淨 clone 7,679）、vitest 87 檔 695（§335）
- **門禁重設計 P5**：桌面設定中心門禁頁卡機清單加右鍵選單（新增／刪除／內容、重置離線、時間設定／查詢、校時、讀取進出記錄、參數設定／查詢、樓層／人員門禁／群組／假日、三類時間區上傳、遠端開門、清除五項），接 §333 命令下發引擎（逐筆 pending-hardware，不送硬體）、參數設定存草稿並寫稽核；新增即時進出記錄面板；`AccessCommandTypes` 補 `set_parameters`／`query_parameters` 共 20 種；App +3；.NET 7,673（乾淨 clone 7,668）、vitest 87 檔 695（§334）
- **門禁重設計 P4**：schema v91 新增參數草稿 `access_parameter_drafts`、命令下發 `access_download_jobs`／`access_download_job_items`、進出記錄 `access_login_records`；`AccessParameterDraftRepository`（版本遞增草稿）與 `AccessDownloadJobRepository`（18 種命令、逐筆結果與失敗原因、進出記錄匯入查詢）；新端點參數草稿 GET／PUT、參數套用（回 job id，逐筆 pending-hardware）、參數查詢、下發工作清單／明細／逐筆結果回報、進出記錄查詢；Storage +5、Api +5；.NET 7,670（乾淨 clone 7,665）、vitest 87 檔 695（§333）
- **門禁重設計 P3**：schema v90 時間區 `zone_type`（門禁／自動切換讀卡模式／卡鐘報時／不管制時段）、假日 `kind`（一般／彈性）與新表 `access_device_modes`（進出模式／讀卡模式／密碼管制／樓層管制／卡號比對模式）；新端點 `/api/access/time-zones*`、`/api/access/holidays/calendar`、`/api/access/holidays/{id}/kind`、`/api/access/devices/{id}/modes*`（上傳皆回 pending-hardware）；Web 新增「時間區與假日月曆」與「進出／讀卡／樓層管制」頁；Storage +4、Api +7、vitest +1 檔 +3；.NET 7,660（乾淨 clone 7,655）、vitest 87 檔 695（§332）
- **門禁重設計 P2**：schema v89 新增權限群組 TG 三表與 `AccessPermissionGroupRepository`；新端點群組 CRUD／成員／門×時段矩陣／上傳佔位（pending-hardware）；Web 新增「人員／卡片權限」與「權限群組 TG」頁；Storage +5、Api +4、vitest +1 檔 +3；.NET 7,649（乾淨 clone 7,644）、vitest 86 檔 692（§331）
- **門禁重設計 P1**：新增 `AccessDeviceModels` 型號能力表與 `GET /api/access/models`、`GET /api/access/records/query`（今日／全部＋卡號／部門／日期等篩選、openStatus）；Web 新增「即時監看」與「記錄查詢」頁（舊頁／舊 API 保留）；Storage +2、Api +3、vitest +1 檔 +3；.NET 7,640（乾淨 clone 7,635）、vitest 85 檔 689（§330）
- **卡號權限狀態中文顯示與 PC-T100 用語修正**：桌面設定中心「卡號↔卡機權限」清單的 allow／deny 改顯示「允許／拒絕」（新增 `Settings.AccessCardDoorModeAllow`／`Deny` 三語鍵，未知值原樣）；各處說明與註解改為「PC-T100 是 RS-485 轉 TCP/IP 介面，不是控制器」；新增 `AccessCardDoorModeLabelContractTests` +3；App 1,317、.NET 7,635（乾淨 clone 7,630）；vitest 84 檔 686 不變（§329）
- **Recording 排程／回放／保留邊界與 Alarms 引擎／宿主補測**：Recording +14（`PlaybackSessionEdgeTests` 5、`RetentionServiceEdgeTests` 2、`RecordingSchedulerTests` 7：預設工廠與碼率、停止後重入、LastError、事件窗口與搬移失敗、擁有權三態、單台收尾例外），Alarms +10（`MotionTamperEngineEdgeTests` 5：運動冷卻收尾與快照失敗、遮蔽同類累計／換類／太短／快照失敗；`IoRuleHostEdgeTests` 5：Reload／Reset、SOP Id 非正數、ConfigureIntegrations 全動作、空寫入器、復歸計時器替換）；Alarms 689、Recording 657；11 專案全綠（.NET 7,632、乾淨 clone 7,627；vitest 84 檔 686 不變）；合併覆蓋率 **96.1% 行（61,481/63,992）／87.8% 分支（20,318/23,154）**，Alarms 94.8%／88.3%、Recording 93.2%／88.8%（§328）
- **Recording 封包時刻邊界與 Alarms 監看／執行器／條件組裝補測**：Recording +3（`SegmentPacketTimesEdgeTests`：不合法路徑、ffprobe 逾時砍行程、快取超上限清空），Alarms +17（`AccessTimeSyncMonitorEdgeTests` 3：Start／Stop／Dispose 重複、計時器例外記日誌、對時與偏差事件失敗記日誌；`IoRuleExecutorEdgeTests` 7：未設定整合、無頻道不寫事件、SOP 不存在／深度上限／ToggleDo 後備與注入、`Configure` 生效；`RuleExpressionBuilderEdgeTests` 7：空條件、可滿足性邊界、壞 JSON 退回、`WithNotifyTo`、`TryParse` 預設、JSON null／無效週排程）；Alarms 679、Recording 643；11 專案全綠（.NET 7,608、乾淨 clone 7,603；vitest 84 檔 686 不變）；合併覆蓋率 **95.9% 行（61,377/63,992）／87.5% 分支（20,270/23,154）**，Alarms 94.1%／87.8%、Recording 91.7%／87.2%（§327）
- **Recording 收尾補救邊界與 Alarms 事件詳情在地化補測**：Recording +6（`SegmentRecorderEdgeTests` 5 條：補救收尾空檔、時鐘倒退夾回起點＋預設探測、鎖檔、`CanAdoptKilledSegment` 空檔與探測例外、未開錄收檔與 `LastExitCode`；`ContinuousSegmentRecorderTests` 1 條：`IsRecording` 起停），Alarms +8（`EventDetailTextMoreTests`：離線、設定備份失敗、訪客預約與四狀態、反脅迫、異常偵測、樓層權限、狗／貓與音訊／鏡頭異常代碼）；Recording 640、Alarms 662；11 專案全綠（.NET 7,588、乾淨 clone 7,583；vitest 84 檔 686 不變）；合併覆蓋率 **95.8% 行（61,287/63,992）／87.3% 分支（20,210/23,154）**，Alarms 92.8%／86.1%、Recording 91.5%／86.8%（§326）
- **Media 抽樣／RtspClient 錯誤路徑與 Rtc WhepPeer／ChannelRuntime 補測**：Media +12（`FrameSampleExtractorErrorTests` 4 條 cmd stub：無輸出、逾時砍樹、殘缺尾幀、stderr 卡住 2 秒上限；`RtspClientErrorPathTests` 8 條：來源尺寸、StartAsync 重複呼叫、RestartAsync、狀態日誌寫檔／失敗、訂閱者例外、重複 Dispose、無效進度行），Rtc +9（`WhepPeerErrorPathTests` 4 條：offer 過大／不合法 SDP／VP8 不相容／關閉釋放重複；`ChannelRuntimeFaultTests` 5 條：故障三態原因、停止後重建、音訊回呼）；Media 230、Rtc 187；11 專案全綠（.NET 7,574、乾淨 clone 7,569；vitest 84 檔 686 不變）；合併覆蓋率 **95.7% 行（61,227/63,992）／87.1% 分支（20,174/23,154）**，Media 93.6%／90.1%、Rtc 94.4%／89.5%（§325）
- **Qctek 消費執行緒收尾韌性與 Rtc 即時狀態補測**：修掉 reader 執行緒在 `Start` 前 CTS 被 `Dispose` 導致 `ObjectDisposedException` 中止行程的競速（先取 token 再公開 CTS、`StopReader` 容忍未啟動執行緒）；`ReadSourceSync` finally 加外層與診斷讀取守衛、來源釋放移內層 finally；Qctek 測試 +3、Rtc 測試 +5（`Status` 統計、`Sessions`／`Options`、個別觀看者轉送例外不影響他人）；Qctek 553、Rtc 178；11 專案全綠（.NET 7,553、乾淨 clone 7,548；vitest 84 檔 686 不變）；合併覆蓋率 **95.6% 行（61,192/63,992）／87.0% 分支（20,135/23,154）**，Rtc 92.9%／84.4%（§324）
- **Qctek 死碼清理與桌面匯出錯誤路徑契約**：清掉 `ApplyBitmap` 位圖外頻道迴圈與 `Resync` 後 `discarded == 0` 兩段不可達程式（`QctekLiveSession.cs` 705→693 可覆蓋行、`LiveRunSync` 未覆蓋 26→15 行）；新增 `AuditReportExportErrorContractTests.cs` 9 條契約測試（稽核查詢／匯出錯誤、範圍顛倒與無資料不寫檔、匯出不受上限、報表匯出／寄送錯誤與 SMTP 未啟用、UTF-8 BOM、錯誤鍵三語）；App 1,314、Qctek 550；11 專案全綠（.NET 7,545、乾淨 clone 7,540；vitest 84 檔 686 不變）；合併覆蓋率 **95.6% 行（61,152/63,972）／86.9% 分支（20,125/23,148）**（§323）
- **Qctek 即時通道來源例外與預備停止細節補測**：補 9 條 loopback 測試（預備來源建立丟例外寫日誌、切回主碼流時過期預備開啟落地被丟掉、預備佇列溢位與關鍵影格丟棄日誌、頻道離開位圖時預備來源連同 `DiagnosticDetail` 停止、來源 Read 丟 `IOException`／`OperationCanceledException` 只記來源結束、來源收尾丟例外不影響通道關閉、開流期間連線收掉時落地來源直接釋放、預備首幀到達時舊碼流已結束也能升級）；`QctekLiveSession.cs` 679/705、Qctek 95.7%／90.8%；11 專案全綠（.NET 7,536、乾淨 clone 7,531；Qctek 550；vitest 84 檔 686 不變）；合併覆蓋率 **95.6% 行（61,158/63,984）／86.9% 分支（20,130/23,168）**（§322）
- **Qctek 即時通道逾時／逾寬回收與重試補測**：新增測試用時序參數 `QctekLiveTuning`（internal 多載，正式預設不變）＋10 條 loopback 測試（首個 keepalive 寬限逾時、已同步後 keepalive 逾時、位圖離開逾寬限收掉來源、位圖解析時逾寬限直接收掉、來源建立失敗重試、開啟期間頻道被收掉時釋放來源、切換碼流中途切回停預備來源、預備首幀升級搬移剩餘佇列、佇列溢位與關鍵影格丟棄、預備來源建立失敗重試）；`QctekLiveSession.cs` 659/705、Qctek 95.1%／90.0%；11 專案全綠（.NET 7,527、乾淨 clone 7,522；Qctek 541；vitest 84 檔 686 不變）；合併覆蓋率 **95.5% 行（61,134/63,984）／86.8% 分支（20,111/23,168）**（§321）
- **Qctek 即時通道切換與音訊例外補測**：補 3 條 loopback 測試（開流中切換碼流先預備新來源、首幀到達後升級並停掉舊碼流；預備來源只有音訊時送預備音訊並在狀態幀帶 pending 診斷；音訊 Read 丟例外只中斷本輪抽取、tick 續跑）；`QctekLiveSession.cs` 610/693、Qctek 94.1%／88.5%；11 專案全綠（.NET 7,517、乾淨 clone 7,512；Qctek 531；vitest 84 檔 686 不變）；合併覆蓋率 **95.5% 行（61,087/63,970）／86.7% 分支（20,068/23,158）**（§320）
- **Qctek 回放／即時錯誤路徑補測**：`FrameReader` 改 internal（Qctek csproj 加 `InternalsVisibleTo HeliVMS.Qctek.Tests`），補 10 條不需硬體的路徑（交棒殘餘命令、續讀無錨點／來源建不起來、GrownBytes 檔案不存在、時戳外推 33ms、背景預讀例外、來源收尾例外、tmp 段長大未成形、只有參數集、LiveFrameQueue 溢位、TakeBroken）；`QctekPlaybackSession.cs` 428/430、`QctekLiveSession.cs` 500/693；11 專案全綠（.NET 7,514、乾淨 clone 7,509；Qctek 528；vitest 84 檔 686 不變）；合併覆蓋率 **95.3% 行（60,977/63,970）／86.4% 分支（20,011/23,158）**，Qctek 91.0%／85.9%（§319）
- **桌面設定中心匯出開關與 Qctek 通道測試**：`SettingsWindow` 一般頁新增「匯出設定」兩個核取方塊（寫同一組 `export.comment_header`／`export.filename_timestamp`）與套用按鈕、6 個三語系字串；補 Qctek 測試 5 條（非 NetworkStream 例外、非 keepalive 重新同步、對端關閉收尾、未知命令與讀不懂 SEEKFILE 忽略續用）；11 專案全綠（.NET 7,504、乾淨 clone 7,499；App 1,305、Qctek 518；vitest 84 檔 686 不變）；合併覆蓋率 **95.3% 行（60,950/63,970）／86.3% 分支（19,990/23,158）**，Qctek 90.2%／85.1%、`QctekLiveSession.cs` 490/693、`QctekPlaybackSession.cs` 409/430（§318）
- **時間炸彈測試修正與合併覆蓋率重測**：`AccessVisitorApiTests`／`AccessVisitorReservationApiTests` 的固定 `Now` 改相對現在整秒 -5 分鐘，`AccessConfigAutoBackupMonitorTests` 手動快照改用 Monitor 的固定時鐘，`AccessConfigBackupRepositoryTests` 卡片到期與 `AccessApiRemainingBranchTests` 卡片起迄改相對時間；11 專案全綠（.NET 7,495、乾淨 clone 7,490；vitest 84 檔 686 不變）；合併覆蓋率重測 **95.3% 行（60,916/63,952）／86.3% 分支（19,984/23,158）**，Storage 97.5%／86.8%、WebApi 96.3%／86.0%（§317）
- **匯出開關接進後端（Web＋桌面共用）**：新增 `export.comment_header`／`export.filename_timestamp` 設定鍵（`ExportPreferences`），`/api/config` 加 `exportCommentHeader`／`exportFilenameTimestamp`；Web 兩個開關讀寫後端（localStorage 作快取）；桌面 `AuditLogWindow`／`EventCenterWindow`／`ReportsWindow` 與 `--events-export` 的 CSV 匯出套用兩個開關（首行註解、檔名時間戳）；schema 維持 v88（無 DDL），設定備份清單已含 `app_settings`；契約測試 .NET +11（Storage +6／Api +2／App +3）、vitest +1 檔 +3；.NET 7,495、vitest 84 檔 686，合併覆蓋率未重測（沿用上次 95.2% 行／86.3% 分支）（§316）
- **匯出開關套到剩餘匯出（Web）**：新增 `stampedFileName` 讓時間戳開關也套用到每日報表檔名與設定備份 JSON 檔名（副檔名前插時間戳）；稽核／卡片／異常／報表／合併查詢／進出／維護／訪客 CSV 已於 §313／§314 覆蓋；桌面端 CSV 匯出維持自有實作不連 Web localStorage；後端無匯出偏好設定鍵，兩個開關只存 localStorage；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 83 檔 683，合併覆蓋率維持 95.2% 行／86.3% 分支（§315）
- **匯出檔名時間戳開關**：設定中心「匯出設定」新增「匯出檔名加時間戳」核取方塊（`#settings-export-stamp`，localStorage `helivms.export.timestamp`），狀態即時顯示並在切換語言時重繪；套用到 `exportFileName` 與稽核／卡片／異常偵測／報表／合併查詢／進出報表／資料庫維護／訪客 CSV 檔名；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 82 檔 680，合併覆蓋率維持 95.2% 行／86.3% 分支（§314）
- **首行註解開關套用全部 CSV 匯出＋匯出設定區塊**：`withCsvComment` 套用到稽核、卡片、異常偵測、報表、每日報表、合併查詢、進出報表、資料庫維護、訪客 CSV；設定中心新增「匯出設定」區塊（`#settings-export`）顯示目前狀態並與兩個匯出表單的核取方塊同步；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 81 檔 677，合併覆蓋率維持 95.2% 行／86.3% 分支（§313）
- **CSV 首行註解可選**：刷卡記錄與事件中心匯出旁加「匯出首行註解」核取方塊（`#access-events-comment`／`#events-comment`），狀態記在 localStorage `helivms.export.comment`；關閉時不加首行註解（欄位列仍為第一列），開啟時內容與 §311 相同；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 80 檔 674，合併覆蓋率維持 95.2% 行／86.3% 分支（§312）
- **CSV 首行註解 RFC 4180 跳脫**：`csvConditionsLine` 整行套 `csvField()`（含逗號／引號／換行一律包雙引號並雙寫引號），無條件時仍輸出連結與匯出時間；CSV 表頭欄位不變；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 79 檔 671，合併覆蓋率維持 95.2% 行／86.3% 分支（§311）
- **CSV 首行深連結 URL 與匯出時間**：`csvConditionsLine` 首行固定寫 `# 條件：… · 連結：<目前深連結> · 匯出時間：YYYY-MM-DD HH:MM:SS`（無條件時省略條件段）；刷卡記錄與事件中心結果匯出共用；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 78 檔 668，合併覆蓋率維持 95.2% 行／86.3% 分支（§310）
- **CSV 首行條件註解與帶時間戳的匯出**：刷卡記錄與事件中心結果匯出 CSV 首行加 `# 條件：<摘要>`；檔名附 `YYYYMMDD-HHMMSS` 時間戳；匯出時自動複製目前深連結並在訊息列提示；`copyDeepLink` 改回傳是否成功；契約測試 vitest +1 檔 +4；.NET 7,484 不變、vitest 77 檔 665，合併覆蓋率維持 95.2% 行／86.3% 分支（§309）
- **深連結條件摘要匯出與門禁條件列複製連結**：刷卡記錄與事件中心結果匯出 CSV 檔名帶目前深連結條件摘要（`access-events-<摘要>.csv`／`events-<摘要>.csv`，無條件維持原名）；事件中心新增結果 CSV 匯出；`copyDeepLink` 共用，門禁條件列加「複製連結」按鈕；契約測試 vitest +1 檔 +4；.NET 7,484 不變、vitest 76 檔 661，合併覆蓋率維持 95.2% 行／86.3% 分支（§308）
- **事件中心深連結與可複製條件**：事件中心搜尋表單支援 `#events?source=access&q=…&from=…&to=…`，開頁自動帶入並查詢；送出表單把 q／source／from／to 寫回 hash；條件列顯示目前條件並可「複製連結」／「清除條件」；從「查看刷卡記錄」跳轉後的條件在事件中心頁也看得到；契約測試 vitest +1 檔 +4；.NET 7,484 不變、vitest 75 檔 657，合併覆蓋率維持 95.2% 行／86.3% 分支（§307）
- **門禁頁常用篩選深連結與條件列**：事件中心 `source=access` 帶入 `#access/events?...`；卡片頁新增搜尋關鍵字並寫入 `#access/cards?q=`；異常偵測頁支援 `#access/anomaly?days=`；刷卡記錄頁顯示目前深連結條件並可一鍵清除；表單條件寫回 hash；契約測試 vitest +1 檔 +5；.NET 7,484 不變、vitest 74 檔 653，合併覆蓋率維持 95.2% 行／86.3% 分支（§306）
- **事件中心跳門禁刷卡記錄**：事件中心刷卡事件加「查看刷卡記錄」按鈕，帶事件時刻／卡號跳到 `#access/events?...`；門禁導覽改用 `pushState` 並監聽 `popstate`／`hashchange` 支援前進後退；刷卡記錄表單套用深連結篩選（door 選項延後補套用）；契約測試 vitest +1 檔 +3；.NET 7,484 不變、vitest 73 檔 648，合併覆蓋率維持 95.2% 行／86.3% 分支（§305）
- **門禁深連結**：左側導覽頁面寫入 URL hash（`#access/<page>`），重新載入或 `hashchange` 自動切到對應分頁與區塊；契約測試 vitest +1；.NET 7,484 不變、vitest 72 檔 645，合併覆蓋率維持 95.2% 行／86.3% 分支（§304）
- **門禁面板左側導覽分組**：Web 門禁頁改成 3 類分組（總覽與人員／卡機與規則／事件與維護）共 19 個頁面，既有 55 個區塊依頁面顯示／隱藏；補導覽切換、雙語鍵與契約測試；.NET 7,484 不變、vitest 72 檔 644，合併覆蓋率維持 95.2% 行／86.3% 分支（§303）
- **語言切換 ToolTip 重繪與帳號契約**：確認 `SetLang`→`ApplyI18n`→`ApplyFormatHints` 會更新提示、三語系實際字串不同；Web／桌面 URL／路徑提示文案一致；補桌面帳號建立／重複／角色／停用解鎖刪除與最後管理員保護契約；契約測試 .NET +4；App 1,298、.NET 7,484、vitest 71 檔 642，合併覆蓋率維持 95.2% 行／86.3% 分支（§302）
- **桌面設定中心自由欄位格式提示**：`SettingsWindow` 以 `ApplyFormatHints()` 為主機／URL／路徑欄位加上 ToolTip（URL、Host、Path 三組提示鍵），`I18n.cs` 補繁中／簡中／英文三語系；契約測試 .NET +2；App 1,294、.NET 7,480、vitest 71 檔 642，合併覆蓋率 95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）（§301）
- **設定中心自由欄位格式提示與前端驗證**：Web 主機／路徑／URL 欄位加 placeholder／title 提示與雙語訊息，URL 僅接受 http/https、路徑需絕對路徑；表單送出失敗保留輸入並顯示錯誤；契約測試 vitest +1 檔 +3；.NET 維持 7,478、vitest 71 檔 642，合併覆蓋率維持 95.2% 行／86.3% 分支（§300）
- **設定中心持久化表單 round-trip 與 App 建置檢查**：Web 9 個設定中心表單（告警規則／巡邏／分享／備份／認證提供者／法務保留／排程／遮蔽／中央節點）確認存檔後打同一 API 重載；桌面通知／規則／分享／備份／異地／儲存／認證／中繼資料表單成對檢查；`scripts/test-each.py` 納入 `HeliVMS.App` Release 建置；契約測試 .NET +3、vitest +1 檔 +2；.NET 7,478、vitest 70 檔 639，合併覆蓋率維持 95.2% 行／86.3% 分支（§299）
- **設定中心下拉 round-trip 回歸**：Web `/api/config` 表單 11 欄位確認選值→PUT→reload 同欄位；桌面抽查 19 個持久化控制項的 `.Text` 載入／存檔成對路徑，再補 5 個時間／數字欄位為可編輯 ComboBox，並修正 `ApplyMetadataRetentionDays` 的 ComboBox 參數；契約測試 .NET +1、vitest +1；.NET 7,475、vitest 69 檔 637，合併覆蓋率維持 95.2% 行／86.3% 分支（§298）
- **設定中心全面下拉化**：Web 設定中心全部子分頁 34 個可枚舉欄位改 `list`＋`datalist`，桌面 `SettingsWindow` 44 個可枚舉欄位改可編輯 `ComboBox`，保留自訂輸入與既有 `.Text` 取值；契約測試 .NET +2、vitest +1 檔 +2；.NET 7,474、vitest 69 檔 636，合併覆蓋率維持 95.2% 行／86.3% 分支（§297）
- **覆蓋率第二十六輪**：補 `ApiEndpoints.cs` 門禁與周邊端點剩餘分支（排程／巡邏／帳號／設定驗證、門設定與電梯更新、控制器命令與遠端開門 502、卡片批次與編輯、訪客更新／預約、告警規則／分享／遮蔽／處置、影音與裝置、證據備份），再補 `OnvifDeviceService` 認證模式建構、探測取消、SOAP 解析文案、串流 URI 例外、PTZ NodeToken 重試、DeviceIO 回退、HTTP 認證／時鐘偏差／逾時重試；`ApiEndpoints.cs` 98.6% 行／86.4% 分支、`OnvifDeviceService.cs` 97.6% 行／87.2% 分支，11 專案合併 95.2% 行／86.3% 分支（§296）
- **覆蓋率第二十五輪**：補門禁 API 錯誤驗證分支（400／404／409：訪客狀態篩選與 CSV、更新欄位錯誤、簽到簽離撤銷、預約轉簽發卡號過長、人員日期格式、卡號 CSV 列數與過長卡號、互鎖／時段／時區名稱、合併查詢 limit 與方向、卡機設定各欄位驗證）；再補 `OnvifDeviceService` 能力診斷快照、UTC 時間解析邊界、HTTP 狀態錯誤訊息與無帳號不採用 HTTP 認證挑戰；`ApiEndpoints.cs` 96.6% 行／80.4% 分支、`OnvifDeviceService.cs` 92.4% 行／80.8% 分支，11 專案合併 95.0% 行／85.7% 分支（§295）
- **門禁第二波覆蓋率**：`DatabaseMaintenanceRepository` 94.1→100%、`PongeeSerialTransport` 85.4→95.1%、`OpenDoorAsync` 86.1→100%、Storage 新檔全 100%（§250）
- **11 專案合併覆蓋率總表**：合計 55,226/59,070（93.5% 行）、18,179/21,601（84.2% 分支）（§254）
- **覆蓋率補強第一輪**：`SegmentReconcileService` 24→88.2%、`DiskHealthReader` 4→45.8%、`OrphanProcessCleanup` 13→42.4%、`RedactionService` 19→98.3%、`DewarpService` 20→78.4%（§255）
- **覆蓋率補強第二輪**：`AccountSessionStore` 74→100%、`DewarpService` 78.4→95.0%、`OnnxRuntimeCpuEngine` 0→31.1%；合併覆蓋率 **94.0% 行／84.6% 分支**（§256）
- **覆蓋率補強第三輪**：`AccessCardExpiryMonitor`／`AccessAutoOpenMonitor` 補計時器生命週期、例外與日誌路徑（兩檔 74→100%，Alarms 90.6%、合併 **94.1% 行／84.7% 分支**）（§258）
- **覆蓋率重測（§259–§278 後）**：11 專案合併 **94.3% 行／85.0% 分支**（58,730/62,305、19,309/22,710；§258 為 94.1%／84.7%），新檔多在 90% 以上（§279）
- **覆蓋率重測（§280–§284 後）**：11 專案合併 **94.3% 行／85.1% 分支**（59,813/63,397、19,610/23,046），兩支監看器補測後 `AccessConfigAutoBackupMonitor` 92.1% 分支、`AccessAnomalyMonitor` 87.5% 分支（§285）
- **監看器邊界路徑補測**：`AccessConfigAutoBackupMonitor`／`AccessAnomalyMonitor` 的通知外送例外、計時器例外、重複 Start／Stop／Dispose、空資料與成功後重設（§280）
- **反脅迫（脅迫碼）**：新表 `access_duress_codes`（schema v86，每卡最多一組 4–8 位數字脅迫碼）；模擬判定 `POST /api/access/evaluate` 可帶 `pin`，等於該卡啟用中脅迫碼時**照常放行、不顯示錯誤**但靜默寫事件中心 `access_coercion` 事件與稽核；`GET`／`PUT`／`DELETE /api/access/duress-codes` 管理（稽核不記密碼本身），Web 門禁頁與桌面設定中心都有設定畫面（§280）
- **訪客／臨時卡管理**：新表 `access_visitor_cards`（schema v87，訪客姓名／公司／被訪人／證件號／陪同人／備註／卡號／有效起迄／狀態／簽到簽離時刻）；簽發可一鍵建或更新 `access_cards` 臨時卡並套有效期（卡號留空自動 `V<yyMMddHHmmss>`）、簽到／簽離／撤銷（撤銷同步停用卡）、到期自動失效、清單查詢與 CSV 匯出（`/api/access/visitors*`），Web 門禁頁與桌面設定中心都有畫面（§281）；**訪客到期巡檢**（每日一次，可設到期前提醒 1–24 小時）：即將到期寫 `access_visitor_expiring`、已到期自動標 expired 寫 `access_visitor_expired` 並通知（同筆同日只提醒一次）；簽到／簽離各寫 `access_visitor_checkin`／`access_visitor_checkout` 事件中心事件（§282）；**發臨時卡可一併綁定可通行門**（`access_card_doors` allow，換發整批取代、門不存在先驗證不留半套）（§283）；訪客清單狀態在地化（含「已到期」）、事件頁「訪客」篩選（`access_visitor_` 前綴）、過期訪客記錄保留天數清理（`access.visitor.retain_days` 1–3650 預設 30，接每日巡檢）（§284）；**訪客預約（事前登記）**：新表 `access_visitor_reservations`（schema v88），可事前登記訪客與預定起迄，到場按「轉簽發」一鍵建臨時卡＋訪客記錄（可帶可通行門）、可取消（`/api/access/visitor-reservations*`），Web 門禁頁與桌面設定中心都有畫面（§286）；訪客每日巡檢一併**逾時未到預約自動取消**（寫 `access_visitor_reservation_expired` 事件＋通知）並清理超過保留天數的舊預約（§287）；事件中心新增「訪客預約」篩選（Web 事件頁與桌面事件中心都支援 `access_visitor_reservation_` 前綴，三語標籤；事件平面查詢加 `EventTypePrefix` 前綴條件），並補強 `PongeeAccessHost` 與 `AccessVisitorMonitor` 的錯誤路徑／空資料／例外測試（§288）；門禁頁與桌面門禁設定把「門」統一改稱「卡機」，可枚舉欄位（TCP 連接埠、序列埠 COM1–COM256、站號、卡機位址、開門秒數、時鐘偏移、重複讀卡間隔、命令位址／第一／第二參數、輪詢／逾時）改下拉選單，選項與標籤全面繁體中文（含資料位元／同位檢查／停止位元／方向／命令種類）（§289）；門禁設定頁其餘數字／密碼／進階欄位（讀卡機參數、進階自動清除、門密碼 1–8、告警時區、個人對應模式、樓層繼電器、訪客時數／保留、查詢與事件上限、異常偵測、自動備份等）比照改下拉建議（Web 用 `datalist`、桌面用可編輯 `ComboBox`，皆保留自訂輸入），選項依 SDK 合理範圍（§290）

### 相容層
- **QCTek QCC**（`HeliVMS.Qctek`）：NEMO 即時／回放／事件／備份協定、QCV8001 設定行為對齊
- 支援的未支援項目一律在 UI 與文件如實標示（見 `docs/QCV8001-BEHAVIOUR-SPEC.md` §11.2）

## 解決方案結構

```
HeliVMS.slnx
├─ src/
│  ├─ HeliVMS.App        WPF 桌面（監看牆／回放／事件／設定／地圖／IO／PTZ／匯出）
│  ├─ HeliVMS.Agent      Windows 服務錄影（租約、保留清理、完整性檢查、NTP）
│  ├─ HeliVMS.Core       核心領域（頻道／排程／事件）
│  ├─ HeliVMS.Licensing  RSA-2048 授權驗證與簽發核心
│  ├─ HeliVMS.Media      媒體管線（RTSP 拉流／解碼／硬解）
│  ├─ HeliVMS.Recording  錄影排程、區段管理、回放解碼會話
│  ├─ HeliVMS.Alarms     警報、事件規則、通知平面、IO 動作執行器
│  ├─ HeliVMS.Devices    ONVIF 探索／PTZ／韌體、IO 模組（Modbus／ADAM／CHIYU）
│  ├─ HeliVMS.Storage    SQLite 索引、儲存庫、遷移
│  ├─ HeliVMS.Shared     共用型別與純函式（時間軸、預算、對齊工具）
│  ├─ HeliVMS.WebApi     Web API（REST／WHEP／HLS／RBAC／稽核）
│  ├─ HeliVMS.Web        Web 主控台 SPA（零外部相依 JS）
│  ├─ HeliVMS.Rtc        WebRTC（SIPSorcery）即時串流
│  └─ HeliVMS.Qctek      QCTek QCC／QCV8001 相容層
├─ tests/                11 個測試專案（Alarms／Api／App／Devices／Licensing／Media／
│                        Qctek／Recording／Rtc／Shared／Storage）
├─ scripts/              發佈（publish-desktop.ps1）、安裝檔（build-installer.ps1）、
│                        孤兒 ffmpeg 清理、QCC 診斷工具
└─ docs/
   ├─ ARCHITECTURE.md             系統藍圖與各子系統設計
   ├─ QCV8001-BEHAVIOUR-SPEC.md   QCV8001 行為對齊（事實→設計→守門，§1～§93）
   ├─ REMAINING-WORK.md           剩餘工作表與施工順序
   ├─ FIELD-VERIFICATION-CHECKLISTS.md  現場驗證操作單（D-1～D-14）
   ├─ PONGEE-DECODE-PLAYBOOK.md   門禁 <05>DOaa 封包解碼待辦與操作單
   ├─ PONGEE-COMMAND-REVERSE-ENGINEERING.md  Acs.exe 封包反組譯工作單（B10 待確認命令，§263）
   ├─ WEB.md／BRAND.md             Web 主控台操作、品牌規範
   └─ QCC-*.md／PLAYBACK-*.md     QCTek 診斷、回放對齊與效能
```

## 建置

需要 .NET 10 SDK（Windows）。

```powershell
dotnet restore HeliVMS.slnx
dotnet build HeliVMS.slnx -c Release
dotnet test  HeliVMS.slnx -c Release
```

CI（`.github/workflows/ci.yml`）在每次 push 跑建置、全部測試專案、ffmpeg 驗證與自測腳本。

## 發佈（免安裝 .NET Runtime）

`scripts/publish-desktop.ps1` 以**自包含（self-contained）**方式發佈桌面程式：
.NET 10 Desktop Runtime 與 ASP.NET Core（內建 Web 服務用）直接烤進輸出資料夾，
**目標機器不需要安裝或下載任何 .NET 元件**——整包複製即可執行。

```powershell
powershell -ExecutionPolicy Bypass -File scripts/publish-desktop.ps1
# 輸出：publish/HeliVMS（約 250 MB，含 Runtime；腳本會驗證 hostfxr/coreclr 確實在包內）
# 自訂輸出位置： -Output D:\dist\HeliVMS
```

### ffmpeg／ffprobe 隨包

腳本**預設會隨包**：把 `ffmpeg.exe`／`ffprobe.exe` 複製進輸出的 `ffmpeg\` 子資料夾
（程式解析 ffmpeg 的第一順位就是這個資料夾——比環境變數與 PATH 優先，見 `FfmpegLocator`）。
隨包後輸出約 650 MB，目標機器完全零設定。

```powershell
# 指定來源資料夾（建議：官方 zip 解開的那份，內含授權檔會一併帶走）
powershell -ExecutionPolicy Bypass -File scripts/publish-desktop.ps1 -FfmpegDir D:\ffmpeg-8.0.1-full_build\bin

# 不隨包（輸出仍可用，目標機器自行提供 ffmpeg 到程式資料夾旁的 ffmpeg\ 或 PATH）
powershell -ExecutionPolicy Bypass -File scripts/publish-desktop.ps1 -NoFfmpeg
```

來源解析順序：`-FfmpegDir` → `HELIVMS_FFMPEG` 環境變數 → PATH。PATH 命中的若是
scoop／choco 的 shim（stub 行程），腳本會透過 `.shim` 檔解析到真正的 exe。
隨包時授權檔（來源資料夾的 `*.txt`）會一起複製；來源沒有授權檔時腳本會寫出
`NOTICE-ffmpeg.txt` 提醒補上——隨包 GPL 建置的 ffmpeg 散布時必須附授權聲明與
對應原始碼的取得方式。

### 打包成安裝檔（Inno Setup 6）

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1
# 輸出：publish/Setup/HeliVMS-Setup-<版本>.exe（約 180 MB，已壓縮）
```

安裝檔內含自包含輸出（.NET Runtime、ASP.NET Core、隨包 ffmpeg）——**目標機器什麼都不用再裝**，
執行 setup → 下一步 → 完成。**預設裝給目前使用者**（`%LOCALAPPDATA%\Programs\HeliVMS`，
不需要管理權、安裝精靈不詢問）；要裝給所有使用者（Program Files，含防火牆規則）用命令列
`/ALLUSERS`。解除安裝只刪程式，資料根目錄（`C:\HeliVMSData`）的錄影與索引不會被動到。
升級安裝時安裝器會關閉執行中的 HeliVMS 並原地升級。

> 使用者層級安裝沒有管理權，不會動防火牆——本機開 `http://localhost:5080` 不需要它；
> 別的機器要連過來看網頁時，請手動放行該埠或改用 `/ALLUSERS` 安裝。

> 建置安裝檔需要 Inno Setup 6（ISCC.exe）；腳本會自動找到它。版本號取自 `Directory.Build.props`。

## 產生授權

> 簽發工具（`Tools/HeliVMS.LicenseProducer`、`Tools/LicenseKeyGenUI` 等）已於 2026-11-08 隨 `Tools/` 整批移除（`d23b80a`）；
> 產品端保留且有效的權威實作是 `src/HeliVMS.Licensing` 的驗證／解析路徑。需要重新簽發或離線驗證時，
> 請自 git 歷史 `d23b80a^` 取回工具，或依 `docs/ARCHITECTURE.md` §19.5.1 的格式另行產生。

> 私鑰永不進入 repo（`.secrets/` 已加入 `.gitignore`）；測試授權檔位於 `%LOCALAPPDATA%\HeliVMS\license.lic`。

## 開發里程碑

| 里程碑 | 內容 |
|---|---|
| M1～M8 | 解決方案骨架／監看錄影閉環／回放匯出／多路排程／ONVIF／警報 AI／遠端存取（WebRTC／HLS）／地圖與證據包 |
| M9～M200 | 儲存對齊、授權體系（RSA v2／等級／稽核鏈）、Web 主控台 i18n、備份與分享、遮蔽、匯出中心、排程任務 |
| M201～M308 | Web 看板與搜尋、深色主題與可親和、ONVIF 診斷／韌體／重啟、中央節點聚合與跨機回放代理、雙向對講、QCTek 相容層 |
| 2026-12 | QCV8001 行為對齊：IO 連動多動作＋SOP（§17）、事件規則截圖／DO 跟隨／動作群組（§18／§19／§21）、PTZ 能力標示與軌跡巡航（§20／§26）、解碼上限（§23）、桌布（§24／§27）、事件面板浮動（§28） |
| 2026-12-26 | Pongee 門禁控制器整合：協定層／TCP 傳輸／設定資料（schema v58）／輪詢／遠端開門／設定中心「門禁」頁／DO 橋接（§81–§93） |
| 2026-12-26 | 門禁管理：卡號／時段／假日／權限矩陣／連動／判定引擎／統計／`/api/access/*`／Web 門禁主頁／解析器設定與解碼預覽／控制器與門的建立・編輯・刪除／門禁稽核檢視（§94–§121） |
| 2026-12-26 | 門禁開門時間與錯誤訊息：門的 `open_seconds`（schema v65，§146）、DO 橋接脈衝用開門時間（§147）、開門回應帶 `openSeconds`（§148）、403 權限不足訊息（§149）、Web 剩餘輪詢可讀錯誤（§150）、SQLite 查詢索引（schema v64，§145）、全量回歸 6,227／vitest 465（§151） |
| 2026-12-27～28 | 門禁第二波（§238–§251）：讀卡機／控制器參數、序列埠（RS-232／RS-422／RS-485）、門密碼、定時切換讀卡模式、人員與部門、告警時區、個人門禁對應、區段卡號、可通行卡查詢、資料庫維護、電梯／樓層、自動班別（schema v74–v83）、協定命令封包建構器；§254–§258 覆蓋率總表與補強（.NET 7,055／vitest 582，合併 94.1% 行／84.7% 分支）；§259 控制器管理命令下發接線（預設關閉、假傳輸＋loopback 測試）；§260 Web／桌面命令面板與 `access.command_dispatch` 開關；§261 SDK 再核對後補 `SetHolidayAll`（HM）並列出 B10 其餘命令待實機確認清單；§265 全量回歸（.NET 7,146／vitest 586 全綠）；§266 frmAdvanced 六項表單與合併查詢；§267 報表自訂與門禁設定整組備份；§268 備份匯入衝突策略與自動快照回滾；§269 自動備份排程；§270 備份失敗事件通知與快照差異比對；§271 全量回歸；§272 回滾前差異確認與快照保留天數；§273 備份管理面板；§274 樓層權限矩陣；§275 樓層權限接進模擬判定；§276 樓層群組↔樓層對應與刷卡樓層檢查；§277 異常刷卡偵測；§278 異常偵測排程；§279 全量回歸與覆蓋率重測；§280 監看器覆蓋補強與反脅迫脅迫碼；§281 訪客／臨時卡管理；§282 訪客到期巡檢與簽到簽離事件；§283 訪客卡可通行門自動綁定；§284 訪客清單狀態／事件篩選／過期記錄保留清理；§285 全量回歸與覆蓋率重測；§286 訪客預約（事前登記→一鍵轉簽發）；§287 訪客預約逾時自動取消與舊預約清理；§288 事件中心「訪客預約」篩選與監看器／主機錯誤路徑測試；§289 門禁頁「門」改「卡機」與欄位下拉化；§290 門禁設定頁數字／密碼／進階欄位下拉化＋全量回歸與覆蓋率重測；§291 匯出主流程可注入行程工廠與錯誤路徑補測；§292 錄影完整性探測與小時合併 remuxer 可注入化＋補測；§293 Media 探測／取影行程注入＋補測；§294 KeyframeProbe 行程注入＋TemporarySegmentRecovery 補測；§295 門禁 API 驗證分支與 OnvifDeviceService 邏輯補測（.NET 7,452／vitest 68 檔 634，合併 95.0% 行／85.7% 分支）；§296 門禁與周邊 API 剩餘分支及 OnvifDeviceService 認證重試補測（.NET 7,472／vitest 68 檔 634，合併 95.2% 行／86.3% 分支）；§297 設定中心全面下拉化（Web list+datalist、桌面可編輯 ComboBox，.NET 7,474／vitest 69 檔 636，合併覆蓋率維持 95.2% 行／86.3% 分支）；§298 設定中心下拉 round-trip 回歸與剩餘欄位補下拉（.NET 7,475／vitest 69 檔 637，合併覆蓋率維持 95.2% 行／86.3% 分支）；§299 設定中心其餘持久化表單 round-trip 與 App Release 建置檢查（.NET 7,478／vitest 70 檔 639，合併覆蓋率維持 95.2% 行／86.3% 分支）；§300 設定中心自由欄位格式提示與前端驗證（.NET 7,478／vitest 71 檔 642，合併覆蓋率維持 95.2% 行／86.3% 分支）；§301 桌面設定中心自由欄位格式提示同步（.NET 7,480／vitest 71 檔 642，合併 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152）；§302 語言切換 ToolTip 重繪與帳號契約（.NET 7,484／vitest 71 檔 642，合併覆蓋率維持 95.2% 行／86.3% 分支）；§303 門禁面板左側導覽分組（.NET 7,484／vitest 72 檔 644，合併覆蓋率維持 95.2% 行／86.3% 分支）；§304 門禁左側導覽 URL hash 深連結（.NET 7,484／vitest 72 檔 645，合併覆蓋率維持 95.2% 行／86.3% 分支）；§305 事件中心跳門禁深連結與瀏覽器前進／後退（.NET 7,484／vitest 73 檔 648，合併覆蓋率維持 95.2% 行／86.3% 分支）；§306 門禁頁常用篩選深連結與條件列（.NET 7,484／vitest 74 檔 653，合併覆蓋率維持 95.2% 行／86.3% 分支）；§307 事件中心搜尋表單深連結與可複製條件（.NET 7,484／vitest 75 檔 657，合併覆蓋率維持 95.2% 行／86.3% 分支）；§308 深連結條件摘要匯出與門禁條件列複製連結（.NET 7,484／vitest 76 檔 661，合併覆蓋率維持 95.2% 行／86.3% 分支）；§309 CSV 首行條件註解與帶時間戳的匯出（.NET 7,484／vitest 77 檔 665，合併覆蓋率維持 95.2% 行／86.3% 分支）；§310 CSV 首行深連結 URL 與匯出時間（.NET 7,484／vitest 78 檔 668，合併覆蓋率維持 95.2% 行／86.3% 分支）；§311 CSV 首行註解 RFC 4180 跳脫（.NET 7,484／vitest 79 檔 671，合併覆蓋率維持 95.2% 行／86.3% 分支）；§312 CSV 首行註解可選（.NET 7,484／vitest 80 檔 674，合併覆蓋率維持 95.2% 行／86.3% 分支）；§313 首行註解開關套用全部 CSV 匯出＋匯出設定區塊（.NET 7,484／vitest 81 檔 677，合併覆蓋率維持 95.2% 行／86.3% 分支）；§314 匯出檔名時間戳開關（.NET 7,484／vitest 82 檔 680，合併覆蓋率維持 95.2% 行／86.3% 分支）；§315 匯出開關套到剩餘匯出（Web）（.NET 7,484／vitest 83 檔 683，合併覆蓋率維持 95.2% 行／86.3% 分支）；§316 匯出開關接進後端（Web＋桌面共用）（.NET 7,495／vitest 84 檔 686，合併覆蓋率於 §317 重測）；§317 時間炸彈測試修正與合併覆蓋率重測（.NET 7,495／vitest 84 檔 686，合併覆蓋率 95.3% 行／86.3% 分支）；§318 桌面設定中心匯出開關與 Qctek 通道測試（.NET 7,504／vitest 84 檔 686，合併覆蓋率 95.3% 行／86.3% 分支）；§319 QctekPlaybackSession／QctekLiveSession 錯誤路徑補測（.NET 7,514／vitest 84 檔 686，合併覆蓋率 95.3% 行／86.4% 分支）；§320 QctekLiveSession LiveRunSync 剩餘路徑補測（.NET 7,517／vitest 84 檔 686，合併覆蓋率 95.5% 行／86.7% 分支）；§321 QctekLiveSession 逾時／逾寬回收／重試與溢位補測（.NET 7,527／vitest 84 檔 686，合併覆蓋率 95.5% 行／86.8% 分支）；§322 QctekLiveSession 來源例外、預備失敗與停止細節補測（.NET 7,536／vitest 84 檔 686，合併覆蓋率 95.6% 行／86.9% 分支）；§323 QctekLiveSession 死碼清理與桌面匯出錯誤路徑契約（.NET 7,545／vitest 84 檔 686，合併覆蓋率 95.6% 行／86.9% 分支）；§324 Qctek 消費執行緒收尾韌性與 Rtc 即時狀態補測（.NET 7,553／vitest 84 檔 686，合併覆蓋率 95.6% 行／87.0% 分支）；§325 Media 抽樣／RtspClient 錯誤路徑與 Rtc WhepPeer／ChannelRuntime 補測（.NET 7,574／vitest 84 檔 686，合併覆蓋率 95.7% 行／87.1% 分支）；§326 Recording 收尾補救邊界與 Alarms 事件詳情在地化補測（.NET 7,588／vitest 84 檔 686，合併覆蓋率 95.8% 行／87.3% 分支）；§327 Recording 封包時刻邊界與 Alarms 監看／執行器／條件組裝補測（.NET 7,608／vitest 84 檔 686，合併覆蓋率 95.9% 行／87.5% 分支）；§328 Recording 排程／回放／保留邊界與 Alarms 引擎／宿主補測（.NET 7,632／vitest 84 檔 686，合併覆蓋率 96.1% 行／87.8% 分支）；§329 卡號權限狀態中文顯示與 PC-T100 用語修正（.NET 7,635／vitest 84 檔 686）；§330 門禁重設計 P1（.NET 7,640／vitest 85 檔 689）；§331 門禁重設計 P2（.NET 7,649／vitest 86 檔 692） |

## 授權

MIT License（見 LICENSE）。
