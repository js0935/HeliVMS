# HeliVMS 剩餘工作清單與施工順序

> 2026-12-15。本檔是「還沒做」的權威清單，取代散落在 `ARCHITECTURE.md` §13／§14、
> `PLAYBACK-ALIGNMENT.md` §4、`QCTEK-CORE-ALIGNMENT-IMPACT.md` 的零散待辦。
> 每一項都寫了**為什麼還沒做**——這裡大多數項目不是忘了，而是缺前置條件（目視、量測、硬體、決策）。

狀態定義：

| 狀態 | 意思 |
|---|---|
| **可施工** | 現在就能寫碼，且能用測試／突變驗證守門 |
| **待量測** | 先有現場數字才知道值不值得做（沒有數字就動它＝赌博） |
| **待決策** | 需要操作員選一個行為，程式無法代替 |
| **外部** | 不是這個 repo 能完成（硬體、第三方、別的產品） |

---

## 0. 結論

- **可施工 9 項全部完成**（2026-12-15）：第 1 批 1-1～1-5；第 2 批 2-1（`IPlaybackSource`，2-1a～2-1e）、2-2（Windows 服務錄影切換入口）、2-3（智慧牆多螢幕拼接）、2-4（多路同步倒轉，A2 決策 A）。只剩 2-6（GPU 管線，需有 GPU 的機器）與 2-5（遠端回放快取，等 0-1 量測）。
- **刻意暫緩 4 項**（遠端回放快取先量、TLS 由反向代理負責、TURN 是部署、.NET 層 i18n 刻意不翻），每一項都有量測結果或明確理由，不是遺漏。
- **2026-12-19～21 的第 4、5 批全部完成**：第 4 批（F8 事件過濾、F6 解碼上限、監看牆桌布、非運動事件 DO 跟隨、軌跡巡航）、第 5 批（鏡像牆桌布、事件面板浮動、服務端事件偵測、遠端節點回放）；剩下可施工的只剩需 GPU 的 2-6 與需量測的 2-5／5-3。
- **現場／維運 6 項**，程式寫完也不能收案（2-2 需管理員驗一次安裝→啟動→關閉桌面仍錄；2-3 需雙螢幕目視）。
- **外部依賴 5 項**。
- **2026-12-23 第 6 批（§37～§44）全部完成**，續補 §45 設備影像調整（ONVIF Imaging：亮度／對比／飽和／銳利度）與 §46 白平衡（Auto／Manual／Cr／Cb 增益）與 §47 寬動態／IR 日夜切換、§48 影像調整前後快照對比與 §49 診斷回報 Imaging 能力、§50 前後對照視窗、§51 可調範圍（GetOptions）、§52 對照快照自動清理、§53 欄位清空回「不改」、§54 Imaging 服務端點行為測試、§55 收尾全量回歸、§56 只送有變動的欄位、§57 D-12 實機驗證操作單、§58 套用成功後更新比對基準、§59 錄影看門狗停擺轉折外送通知、§60 整合測試封包欄位先寫後計數、§61 §8 多螢幕牆備註過時修正。
- **程式面可自主施工清單已清空（2026-12-23）**：§45～§60 完成後，`docs/REMAINING-WORK.md` 已無「可施工」項目；剩餘全為現場驗證（D-1～D-12 等）、硬體（GPU 管線）、量測（遠端回放快取、QCC A1／A4）與外部依賴（行動端／雲端／GPS／真機模型／廠牌專有 API）。§55 以全部測試專案回歸（本機排除 `SolutionCoverageTests` 與需 `HELIVMS_FFMPEG` 的錄影測試，CI 全量）釘住這個狀態。
- 沒有任何一項是「現有功能壞掉」。現場已知的三台故障相機與 QCC 端的預覽解析器都不在本 repo。

---

## 1. 可施工的功能缺口

| # | 項目 | 現況 | 缺口 | 風險 |
|---|---|---|---|---|
| 1 | ~~**段起點錨定**~~ ✅ 2026-12-15 | 已修：錄影端以 `-progress` 的 muxer 時鐘即時錨定 `start_time`（見 §5「已完成」）；殘留的 `RecordingDiskImporter` 起點改以檔案建立時刻補毫秒，連續錄影行程環境固定 `TZ=UTC`（見 §5「已完成」） | — | — |
| 2 | ~~**三螢幕以上逐窗佈局**~~ ✅ 2026-12-15 | 已修：多面鏡像牆（`wall.mirror.count`）＋`MirrorWindowPlanner` 統籌派置（見 §5「已完成」）。殘留：每窗沉浸模式（本來就不需要） | — | — |
| 3 | ~~**智慧牆多螢幕拼接**~~ ✅ 2026-12-15 | 版面資料模型＋幾何校驗＋看板時間常數已做（M105 v39） | 已修：`HeliVMS.Shared.SmartwallSplice`（螢幕幾何校驗＋方塊切片）＋`SmartwallSplicePlan`（版面→每面螢幕的來源／目的矩形）＋`SpliceWallWindow`／`SpliceWallHost`（每面螢幕一個無邊框視窗、只畫自己那一塊；每個頻道只解一次、`ImageBrush` 以 `Source/Tile` 比例裁切；智慧牆視窗「拼接輸出」按鈕，關窗一起收）。雙螢幕實機目視已於 2026-12-16 由操作員完成 | — |
| 4 | ~~**地圖 DXF 匯入**~~ ✅ 2026-12-15 | 已修：`MapDxfParser`／`MapDxfProjection`／`MapDxfRasterizer`（`HeliVMS.Shared`）解析 ASCII DXF（LINE／LWPOLYLINE／POLYLINE／CIRCLE／ARC／BLOCK＋INSERT）並點陣化成 PNG，`MapEditorWindow.AddDxfMap` 接線並依 `$INSUNITS` 自動設比例尺（見 §5「已完成」）。**SPLINE、HATCH、聚合線 bulge、TEXT／MTEXT（ASCII）已補（2026-12-15／16）**：`MapDxfSpline`（de Boor 取樣 → 折線）、`MapDxfHatch`（邊界迴圈畫線，實心 `70 bit 0` 以掃描線填滿；圖案線不畫）、`MapDxfBulge`（群組碼 42 展開成圓弧）、`MapDxfTextFont`（5×7 ASCII 點陣字型，非 ASCII 略過）；`TEXT` 對齊 72／73＋11／21 對齊點（2026-12-16）、`MTEXT` 附著點 71 與 `\P` 多行（2026-12-16）、非 ASCII（中文）由桌面端 GDI+ 字型引擎點陣化（`MapDxfTextRenderer` 接縫，無字型時退回只畫 ASCII，2026-12-16）。殘留：非 Windows 或無中文字型的機器只畫 ASCII | — | — |
| 5 | ~~**回放來源抽象 `IPlaybackSource`**~~ ✅ 2026-12-15 | 本機走索引、遠端 HLS、QCC 走 NEMO，三條路各自成路；新功能要接三處 | 已修：`IPlaybackSource`（`HeliVMS.Shared`）＋三個轉接器（`LocalPlaybackSource`／`HlsPlaybackSource`／`QccNemoPlaybackSource`）＋`PlaybackWindow` 接線（2-1a～2-1e 全部完成，見 `docs/PLAYBACK-SOURCE-ABSTRACTION.md` 與 §5「已完成」）。殘留：桌面只注入本機轉接器（HLS／QCC 的轉接器已具備，宿主接線時再注入） | — |
| 6 | **Windows Service 錄影切換** | `HeliVMS.Agent` 已具備 `RecordingWorker`、`RecordingLeaseRepository` 單一擁有者仲裁、心跳檔、看門狗、保留清理、NTP | 已補（2-2，2026-12-15）：設定中心有「安裝／卸載服務＋啟動／停止（＝切換誰錄）＋重新查詢」入口，命令組字與 `sc query` 解析在 `HeliVMS.Shared.AgentServicePlan`。**2026-12-16 實機驗證**：安裝→啟動→關閉桌面仍錄→停止（8 秒收完、零孤兒）→桌面約 57 秒（租約到期）接手錄影→啟動服務接管（`recording.ownership_acquired`／`recording.start` ×12） | — |
| 7 | ~~**Web 後端 RBAC**~~ ✅ 2026-12-15 | 已修：`WebRbac`＋`WebRbacMiddleware` 依工作階段角色擋寫入（viewer 的 POST／PUT／PATCH／DELETE 回 403；唯讀查詢與 WHEP 會話例外；API 金鑰不受限），SPA 把 `forbidden` 換成「需要管理員權限」（見 §5「已完成」） | — | — |
| 8 | ~~**Web 即時監看音軌**~~ ✅ 2026-12-15 | 已修：publisher 第二個 RTP 輸出（Opus／PT 97）、`AudioPresenceProbe` 先問有無音軌、`WhepPeer` 只對有 `m=audio` 的 offer 加音軌、SPA 音訊 transceiver 與「聲音」鈕（見 §5「已完成」）。2026-12-16 操作員實聽確認 | — | — |
| 9 | **GPU 管線（解碼→縮放→合成→一次顯示）** | 只有 CPU 解碼＋硬解下載回系統記憶體；`d3d11va` 在縮小情境已量到 −52%～−62% | 真正的 GPU 紋理管線（NV12 → GPU 縮放／色轉 → 整面牆合成）未做 | 高（需 GPU 機器才量得到） |
| 10 | **QCC 跳躍後定格（A1）** | `CLOSEFILE` 射後不理已定案並修好；跳躍後仍會出現 `L:75` slot lock，之後 QCC 停止送 `READFILE` 超過 100 秒 | 需 QCC 實機重現＋目視；目前 `QC_Live` 按播放會自身崩潰重啟（`20261214.err`：`Stop NVR 3: Player Crash`，非 OOM） | 中（外部行為） |
| 11 | **QCC 讀取逾時（A4）** | 探針量到 34 秒；QCC 端還沒量到 | 需要同一時段兩邊的日誌與畫面 | 低 |
| 12 | ~~**QCC 多分割回放卡頓（十格同時回放）**~~ ✅ 2026-12-17 | 已修：QCC 十格同時回放由 2.8 幀/秒（每 10 秒卡 45 秒）→ 13.2 幀/秒、無停頓（OSD 0.88–0.90 倍速）。設定 `qctek.playback_max_height`（預設 288，0＝原畫質）把解碼成本搬回伺服器＋回放通道背景預讀，見 §5「已完成」 | 殘留：QCC 自己的迴圈上限約 13 幀/秒（十格），要 1.0 倍速得減格數或換更快的機器 | 低 |

---

## 2. 刻意暫緩（附理由）

| # | 項目 | 為什麼暫緩 |
|---|---|---|
| 1 | **遠端回放快取**（`RemoteCache` 等價物） | **沒有現場證據說它是瓶頸**。遠端 HLS 每次 seek 重抓 manifest／片段，但量到的等待來源是換段空窗與 RTSP 建立，不是 manifest。先量再改 |
| 2 | ~~**多路同步下的倒轉**~~ ✅ 2026-12-15 | 已做（2-4）：**A2 決策 A（全體變慢但對齊）**——母鐘退一步後等每一格都顯示到落點附近才再退一步，倒轉時不補啟動延遲、同步計時器不重開等首幀的格，等待上限沿用總覽牆的 30 秒容差（見 §5「已完成」） |
| 3 | **TLS** | 設計上就是反向代理的責任（`Program.cs` 不呼叫 `UseHttps`）。自己做憑證管理只會多一個要維護的失敗點 |
| 4 | **內建 TURN 伺服器** | 用戶端**已支援**（`HELIVMS_WHEP_TURN`＋`TurnServers`＋帳密驗證）。缺的是「部署一台 TURN 並發憑證」，那是維運工作，不是程式缺口 |
| 5 | **.NET 層全面 i18n** | 使用者可見字串已全部走 `Localizer`／`t()`；`Recording`／`Storage`／`Devices` 裡的英文是**日誌與稽核**，翻譯它們會讓現場比對文件時對不上 |
| 6 | ~~**桌面回放來源注入（遠端 HLS／QCC）**~~ ✅ 2026-12-21（§30） | 已補：`RemotePlaybackSource`（HTTP 列段＋片段下載快取）＋`RemotePlaybackSettings`（`remote.playback.enabled`／`base_url`／`api_key`）＋`PlaybackWindow.CreateDefaultSource`＋設定中心「遠端節點回放」卡片。已知限制：列段仍同步等（開著遠端回放時 UI 會短暫卡住）；快取不自動清。QCC 的 `QccNemoPlaybackSource` 仍由相容層自己用，桌面不注入 |
| 7 | ~~**F6 補：解碼緩衝長度／頻寬限制**~~ ✅ 2026-12-22（§31，opt-in） | 已補「解封裝緩衝上限」：`decode.live_max_delay_ms`（0＝auto 不帶 `-max_delay`，與原本逐字相同）→ `RtspClient.MaxDelayMs` → `BuildDecodeArguments(..., maxDelayMs)`；設定中心下拉＋三語。**頻寬限制不做**（攝影機／網路端的事）。量測腳本 `scripts/measure-live-latency.ps1`（`docs/LIVEVIEW.md` §3.5）用來決定現場要不要調、調多少 | 實機量測決定數值 |

---

## 3. 現場驗證／維運（寫完程式也不能收案）

> 逐步操作單與「失敗時要抓什麼」：`docs/FIELD-VERIFICATION-CHECKLISTS.md`（2-2 管理員驗證、2-3 雙螢幕拼接、
> 1-5 音軌實聽、D-1～D-4 目視、D-5～D-10 事件規則與 IO／PTZ／服務端事件錄影實機）。QCC 跳躍定格（0-1）另見 `docs/QCC-A1-REPRO-PLAYBOOK.md`。

| # | 項目 | 收案條件 |
|---|---|---|
| 1 | QCC 多分割遠端回放目視 | 操作員在 QCC 看到畫面，且跳躍／換段後不定格 |
| 2 | 設定中心 v2 目視 | 版面、字級、內距、三語在 1366×768 與最大化都不裁切 |
| 3 | IO 頁目視 | 接點清單即時狀態、方向過濾、模組連線欄正確 |
| 4 | ~~地圖編輯器目視~~ ✅ 2026-12-16 | 操作員已完成：匯入 `dxf-demo.dxf`（LINE／封閉聚合線／圓／弧／樣條／實心剖面線／TEXT 中文置中＋ROOM 101／MTEXT 三行置中）→ maps id 16（2048×1236，比例尺 0.004921 m/px＝0.001 m/unit ÷ 0.2032 px/unit）、放置 6 個攝影機圖釘（ch 115–121）、儲存重開一致 |
| 5 | 相機 115／119／126 查修 | 攝影機01 完全不通（TCP 不通）、05 逾時、11 常態 `DESCRIBE 503`／`Invalid data`。需現場查電源／網路 |
| 6 | 遠端 192.168.1.153 換版 | 只開 TCP 5170、無檔案通道；`HELIVMS_BUILD` 可判版本，但換版仍需人到現場 |
| 7 | D-5 事件規則命中截圖與 DO 跟隨 | 依 `FIELD-VERIFICATION-CHECKLISTS.md` §8：規則命中時產生 `rule-<id>-ch<nnn>-<時間>.bmp`，跟隨模式在運動開始即 ON、結束即 OFF |
| 8 | D-6 ADAM／CHIYU DO 實機寫出 | 依 §9：ADAM-6250 DO 位址 16～22 可寫、CHIYU CYT133SC／BF1010 走 HTTP 寫出與讀 DI、錯誤訊息保留真實原因 |
| 9 | D-7 PTZ 巡航排程與動作序列 | 依 §10：巡航在時段內循環走預設點、手動操作會 Hold、時段外待命；IO 連動兩個 `PTZ 預設點` 動作依序等待 |
| 10 | D-8 事件規則執行動作群組（事件→IO 橋接） | 依 §11：規則「動作」欄顯示 `sop=#N`、編輯回填、走動觸發後三步依序執行（`alarm_events` 多一筆、播音、帶畫面隔 2 秒）、改「不執行」後不再觸發 |
| 11 | D-9 軌跡巡航（PTZ 連續移動路徑） | 依 §12：巡航視窗可加「連續移動」步驟（速度 -1～1、秒數 > 0）、儲存後攝影機連續轉滿秒數才停、與預設點步驟混排循環、不支援的機型如實顯示失敗 |
| 12 | D-10 服務端事件錄影（Agent 接管＋Event 模式頻道） | 依 §13：Event 模式頻道由服務錄影時，走動觸發 `motion` 事件後幾秒內出現錄影段、停走超過 `recording.event_seconds` 收檔、改回全時後服務日誌出現偵測會話停止 |
| 13 | D-11 桌面遠端節點回放 | 依 §14：設定中心填另一台 HeliVMS 的節點網址與 API 金鑰並勾啟用→回放視窗列段與播放都來自那台、片段下載到 `%TEMP%\helivms-remote-playback`；網址／金鑰改錯顯示載入失敗；取消勾選回到本機 |
| 14 | D-12 設備影像調整（ONVIF Imaging） | 依 `FIELD-VERIFICATION-CHECKLISTS.md` §15：支援的相機讀取回填、只改一項時只送改動欄位、前後對照視窗看得出差異、範圍外先擋下、清空欄位回「不改」、不支援如實回報、快照最多留 20 張、操作歷史有 `imaging` 列 |

---

## 4. 外部依賴（不是本 repo 的缺口）

| # | 項目 | 阻塞原因 |
|---|---|---|
| 1 | 行動端 App | 另一個產品線 |
| 2 | 雲端整合（遠端集中管理／推播） | 需雲端基礎設施與帳號體系 |
| 3 | GPS／移動載具 | 需硬體 |
| 4 | 真機 CLIP／ONNX 模型與影片摘要推論 | 目前是 ONNX Runtime 介面＋可替換模型；真機模型與精度驗收需硬體與資料集 |
| 5 | 廠牌專有 API／ONVIF Media2 | 需各廠設備與文件；Media2 對現有 Profile S 沒有新增能力 |

---

## 5. 施工順序表

四個批次。**批內順序就是建議施工順序**；跨批不跳隊，因為後面批次的前置幾乎都在前面。

### 第 0 批：解鎖（不寫產品碼，或只寫診斷）

| 順序 | 項目 | 為什麼排這裡 | 需操作員 |
|---|---|---|---|
| 0-1 | QCC 實機重現 A1（確認 `QC_Live` 崩潰不是 OOM，且能穩定重現跳躍定格） | 沒有可重現的畫面，A1／A4 寫任何碼都是猜。**操作單：`docs/QCC-A1-REPRO-PLAYBOOK.md`**（要抄的版本／要記的時間／要交的日誌與封包／判準與判讀表） | 是 |
| 0-2 | **A2 決策：多路同步要「全體變慢但對齊」還是「各自貼 live edge」** | **已決策（2026-12-15）：A＝全體變慢但對齊**——母鐘落後時每一格一起等，畫面同步優先、可接受頓。解鎖 2-4（多路同步倒轉）與 2-5 的設計前提 | 已決 |
| 0-3 | 相機 115／119／126 現場查修 | 三台故障相機會污染所有「錄影不穩」的量測結論 | 是 |
| 0-4 | 設定中心／IO／地圖目視 | 前幾輪的 UI 重設計還沒有人看過實機 | 是 |
| 0-5 | QC_Live 預覽解析器 REA（`nvr_live.cpp`／`remote_channel.cpp`） | QCC live 最後一個未知變數；與產品碼無關，可並行 | 否 |
| 0-6 | 遠端換版（現場） | 遠端跑的是哪一輪建置已可判（`HELIVMS_BUILD`），但換版要人到 | 是 |

### 第 1 批：低風險、高回報（可立即開工）

| 順序 | 項目 | 價值 | 驗收 |
|---|---|---|---|
| 1-1 ✅ | **段起點錨定**（已於 2026-12-15 完成，見下方「已完成」） | — | — |
| 1-2 ✅ | **三螢幕以上逐窗佈局**（已於 2026-12-15 完成，見下方「已完成」） | — | — |
| 1-3 ✅ | **地圖 DXF 匯入**（已於 2026-12-15 完成，見下方「已完成」） | — | — |
| 1-4 ✅ | **Web 後端 RBAC**（已於 2026-12-15 完成，見下方「已完成」） | — | — |
| 1-5 ✅ | **Web 即時監看音軌**（已於 2026-12-15 完成，見下方「已完成」） | — | — |

### 第 2 批：架構級（每一項都要獨立提交＋獨立守門）

| 順序 | 項目 | 前置 | 驗收 |
|---|---|---|---|
| 2-1 | **`IPlaybackSource` 來源抽象** | 1-1 完成（錨定是「列段」的一部分）；設計見 `docs/PLAYBACK-SOURCE-ABSTRACTION.md`（2-1a～2-1e） | 本機與遠端同一介面；既有回放行為零變化（回歸測試全綠） |
| 2-2 ◐ | **Windows Service 錄影切換** | 無（Agent 與 lease 已具備） | 設定中心入口與 `AgentServicePlan`／`AgentServiceControl` 完成（2026-12-15）；`sc query` 狀態解析與退出碼換算有測試；實機管理員驗證（桌面關閉仍錄）待操作員 |
| 2-3 ✅ | **智慧牆多螢幕拼接** | 1-2（逐窗佈局） | 已於 2026-12-15 完成（見下方「已完成」）：`SmartwallSplice`＋`SmartwallSplicePlan`＋`SpliceWallWindow`／`SpliceWallHost`（智慧牆視窗「拼接輸出」）；雙螢幕實機目視待操作員 |
| 2-4 ✅ | **多路同步倒轉** | **A2 已決策 A（全體變慢但對齊）**；同步語意：母鐘落後時全部格子一起等，不接受「各自貼 live edge」 | 已於 2026-12-15 完成（見下方「已完成」）：母鐘倒退時每一格同步後退；等待上限沿用 30 秒總覽容差 |
| 2-5 | **遠端回放快取** | 0-1 量測 | 只有在量到 manifest／片段重抓是主要等待時才做；命中率與 seek 延遲前後對比 |
| 2-6 | **GPU 管線** | 有 GPU 的機器 | 與 CPU 路徑 A/B 交錯配對 ≥5 輪取中位數；畫面正確性優先於效能 |

### 第 3 批：外部依賴（排最後，因為不能獨立驗收）

| 順序 | 項目 | 前置 |
|---|---|---|
| 3-1 | 內建 TURN 部署自動化 | 現場真的有對稱 NAT 跨網段需求 |
| 3-2 | 行動端 App | 產品決策 |
| 3-3 | 雲端整合／GPS | 基礎設施／硬體 |
| 3-4 | 真機 CLIP／ONNX 與影片摘要推論 | 模型與資料集 |
| 3-5 | 廠牌專有 API／ONVIF Media2 | 設備與文件 |

### 已完成（本輪起算）

| 項目 | 完成日 | 實作＋守門 |
|---|---|---|
| **§8 多螢幕牆備註過時修正（規格 §61）** | 2026-12-23 | **事實**：`QCV8001-BEHAVIOUR-SPEC.md` §8 仍寫「per-window 佈局、同頻道跨窗 multicast、拔插處理仍待做」，與 2026-12-15 多面鏡像牆完成實作（`MirrorWindowPlanner`、`OnCellFrame` 逐面轉發）不符。**設計**：純文件修正 §8 該列，行為碼不變。**守門**：既有 `MirrorWindowPlannerTests` 9 條、`WallMirrorContractTests` 10 條。 |
| **整合測試封包欄位先寫後計數（規格 §60）** | 2026-12-23 | **事實**：`RecordingPeer.Forward` 先遞增計數才寫欄位，CI 偶發讀到 `LastPayloadType == null`（同一輪 Rtc 測試 168/169）。**設計**：欄位先寫、`Interlocked.Increment` 當發布點（影音皆改）。**守門**：原本失敗的 `正式啟動器必須讓第一個封包到達觀看者` 本機連跑 3 次通過。 |
| **錄影看門狗停擺轉折外送通知（規格 §59）** | 2026-12-23 | **事實**：看門狗偵測錄影停擺只寫稽核與 Event Log，沒人盯事件檢視簿等於沒告警。**設計**：`RecordingWatchdogNotification.BuildDown`／`BuildRecovered`（純函式）；`RecordingWatchdogMonitor` 可選 `notify` 只在停擺／恢復轉折各呼叫一次；`WatchdogWorker` 在 `NotificationSettings.Enabled && AnyChannelConfigured` 時延遲建立 `NotificationService` 並 `Enqueue`，未設定不建服務也不堆佇列，停止時釋放。**守門**：`RecordingWatchdogTests` 2 條、`AgentWatchdogContractTests` 新增 1 條；突變：通知移出轉折分支 → 通知測試紅；拿掉 `notify: Notify` → 契約紅（皆已還原）。 |
| **影像參數套用成功後更新比對基準（規格 §58）** | 2026-12-23 | **事實**：套用成功後 `_imagingBaseline` 仍停在讀取值，同一份表單再按一次「套用」會把剛送過的欄位重送並多寫一列成功紀錄。**設計**：`SetImagingSettingsAsync(token, effective)` 成功後把 `_imagingBaseline` 換成目前表單的 `settings`（失敗維持原基準）；第二次套用走 `ImagingNoChanges` 不送、不改歷史。**守門**：`DeviceImagingContractTests` 比對 `OnImagingApplyClicked` 內兩個語句先後；突變：拿掉成功後的 `_imagingBaseline = settings;` → 紅（已還原）。 |
| **設備影像調整實機驗證操作單（D-12，規格 §57）** | 2026-12-23 | **事實**：§45～§56 影像調整沒有實機驗證步驟，清單只到 D-11。**設計**：`FIELD-VERIFICATION-CHECKLISTS.md` 新增 §15 D-12（前置、10 步成功信號、失敗要抓的操作歷史／快照／SOAP 回應），原收案規則改 §16；`REMAINING-WORK.md` §3 新增第 14 列 D-12。**守門**：文件對照（清單 §15、剩餘工作表 §3 第 14 列）。 |
| **影像調整只送有變動的欄位（規格 §56）** | 2026-12-23 | **事實**：讀取後全部欄位都有值，只改亮度也會把白平衡／寬動態／日夜切換一起重送（部分相機整筆退件，重送 Auto 會覆蓋手動增益）。**設計**：`OnvifImagingDiff.SelectChanges`／`IsEmpty`（純函式；基準 null 原樣送出、只留與讀取值不同的欄位、數值以三位小數比較、字串不分大小寫）；`DeviceToolsWindow._imagingBaseline` 於讀取記下、清空欄位時清掉；套用時 `effective` 為空顯示 `DeviceTools.ImagingNoChanges` 不送，否則 Set 與摘要都用 `effective`；三語 1 鍵。**守門**：`OnvifImagingDiffTests` 4 條、`DeviceImagingContractTests` 擴充；突變：Contrast 不依 baseline 篩選 → 1 條紅；拿掉 `_imagingBaseline = settings;` → 契約紅（皆已還原）。 |
| **收尾：剩餘工作表結論與全量回歸（規格 §55）** | 2026-12-23 | **事實**：§45～§54 完成後 §0 結論未明說「程式面已清空」、也沒有一輪全量回歸。**設計**：§0 補結論（剩餘＝現場／硬體／量測／外部依賴）；本機全量回歸 11 個測試專案 5,940 條全綠（`HELIVMS_FFMPEG` 清空、App 排除本機 `SolutionCoverageTests`），CI 跑全量。**守門**：§0 結論與 §5 已完成表；全量回歸結果。 |
| **Imaging 服務端點行為測試（規格 §54）** | 2026-12-23 | **事實**：Imaging 測試只到純函式 XML，服務層的 XAddr／Action URI／token 沒有守門。**設計**：`OnvifImagingServiceTests` 4 條以 `ScriptedHandler` 走真的 `OnvifDeviceService`：GetImagingSettings／SetImagingSettings（只送有值欄位）／GetOptions 打到 Imaging XAddr 且 Action URI 正確、帶 token；不支援時丟 `OnvifException(NotSupported)`、`HasImaging=false`；用獨立 IP 避開靜態能力快取。**守門**：4 條行為測試；突變：GetOptions action 改 `/GetImagingOptions` → 紅（已還原）。 |
| **影像調整欄位清空回「不改」（規格 §53）** | 2026-12-23 | **事實**：欄位留著上次回填／填的值，下次只想調一項會把其他欄位一起送出去。**設計**：`ImagingResetButton`＋`ResetImagingInputs`（七個數字欄 `Clear()`、三個下拉 `SelectedIndex = 0`、保留範圍提示、提示「已清空影像調整欄位」）；`SetCommandsEnabled` 一併處理；三語 3 鍵。**守門**：`DeviceImagingContractTests` 擴充；突變：拿掉 `ImagingIrCutCombo.SelectedIndex = 0` → 紅（已還原）。 |
| **影像對照快照自動清理（規格 §52）** | 2026-12-23 | **事實**：`%TEMP%\helivms-imaging` 每次套用多兩張、永久累積。**設計**：`HeliVMS.Shared.ImagingSnapshotRetention`（`FolderName`／`KeepFiles = 20`／`SelectObsolete` 依最後寫入時間新→舊、同時間依路徑降冪、負數視同 0）；`DeviceToolsWindow.PruneImagingSnapshots` 列舉 `*.jpg` 交 `SelectObsolete` 後刪除（IO／權限錯誤吞掉）；抓完快照即清一次；資料夾路徑改用 `FolderName`。**守門**：`ImagingSnapshotRetentionTests` 2 條、`DeviceImagingContractTests` 擴充；突變：`Skip(keep)` 改 `Skip(keep + 1)` → 2 條紅（已還原）。 |
| **影像參數可調範圍（規格 §51，GetOptions）** | 2026-12-23 | **事實**：欄位範圍全靠猜，超界被設備退件還看不出哪一欄。**設計**：`OnvifImagingRange`／`OnvifImagingOptions`／`BuildGetOptions`／`ParseOptions`（相容 ImagingOptions20、WDR 取 Level、IrCutFilterModes 正規化）；`GetImagingOptionsAsync`；設備工具列讀取時順手取範圍並顯示 `ImagingRangeText`、套用前 `ValidateImagingRanges` 超界擋下；三語 3 鍵。**守門**：`OnvifImagingTests.讀取可調範圍請求與解析`、`DeviceImagingContractTests` 擴充；突變：`Brightness` 改回 null → 紅（已還原）。 |
| **影像調整前後對照視窗（規格 §50）** | 2026-12-23 | **事實**：§48 只存路徑，要比對得自己開兩次看圖程式。**設計**：新 `ImagingCompareWindow`（左右兩欄 `Stretch=Uniform`、`BitmapCacheOption.OnLoad`＋`Freeze`、載入失敗只改標籤、關閉鈕）；設備工具列記 `_compareBefore`／`_compareAfter`、套用成功自動 `ShowImagingCompare()`（`Owner=this`、`Show()` 非模態）；`ImagingCompareButton` 依有無兩張快照決定可按否；三語 6 鍵。**守門**：`ImagingCompareWindowContractTests` 3 條；突變：`Show()` 改 `ShowDialog()` → 紅（已還原）。 |
| **ONVIF 診斷回報 Imaging 能力（規格 §49）** | 2026-12-23 | **事實**：診斷只探 PTZ／IO／Events／Snapshot，看不出設不支援影像調整。**設計**：`OnvifCapabilityDiagnostics` 加 `ImagingXAddr`／`HasImaging`／`ImagingProbeError`；`ProbeCapabilityDiagnosticsAsync` 加 Imaging 探測；兩個快照建立函式帶入；設備工具列診斷報告加 `DeviceTools.DiagImaging` 一行（三語）。**守門**：`OnvifImagingTests.能力診斷回報Imaging端點`、`DeviceImagingContractTests` 擴充；突變：`HasImaging = null` → 紅（已還原）。 |
| **影像調整前後快照對比（規格 §48）** | 2026-12-23 | **事實**：影像調整只能改數字，改完看不出效果（`ARCHITECTURE` §7.3 最後一項）。**設計**：`OnImagingApplyClicked` 套用前抓 `before`、套用後等 `ImagingSnapshotDelayMs = 1200`ms 抓 `after`；`CaptureImagingSnapshotAsync` 走 `ResolveStreamUrlAsync`＋`GetRtspCredentials`＋`SnapshotGrabber.Grab`（12 秒逾時），存 `%TEMP%\helivms-imaging\dev<id>-<時間>-before/after.jpg`；抓圖失敗只記原因不推翻已套用；`ReportText` 顯示前後路徑；三語 5 鍵。**守門**：`DeviceImagingContractTests` 擴充；突變：`Task.Delay(ImagingSnapshotDelayMs)` 改 0 → 紅（已還原）。 |
| **設備寬動態與日夜切換（規格 §47）** | 2026-12-23 | **事實**：§45／§46 之後寬動態與 IR 日夜切換仍要另開瀏覽器。**設計**：`OnvifImagingSettings` 尾端加 `WideDynamicRangeMode`／`WideDynamicRangeLevel`／`IrCutFilter`；`BuildSetSettings` 有指定才放 `WideDynamicRange`／`IrCutFilter`；`ParseSettings` 讀兩者；`NormalizeOnOff`／`NormalizeIrCutFilter`；設備工具列第三列（WDR 下拉＋等級＋日夜切換下拉，讀取回填、套用帶入、摘要 `wdr=…, irCut=…`）；三語 5 鍵。**守門**：`OnvifImagingTests.寬動態與日夜切換可寫入並解析`、`DeviceImagingContractTests` 擴充；突變：不寫 `IrCutFilter` → 紅（已還原）。 |
| **設備白平衡調整（規格 §46）** | 2026-12-23 | **事實**：§45 只做亮度／對比／飽和／銳利度，白平衡仍要另開瀏覽器。**設計**：`OnvifImagingSettings` 尾端加 `WhiteBalanceMode`／`CrGain`／`CbGain`；`BuildSetSettings` 有指定才放 `WhiteBalance`（Mode 正規化 Auto／Manual）；`ParseSettings` 讀 WhiteBalance 並相容 `RGain`／`BGain` 別名＋改 `DescendantsAndSelf()`；設備工具列第二列白平衡下拉＋Cr／Cb 增益（讀取回填、套用帶入、摘要 `whiteBalance=…`）；三語 6 鍵。**守門**：`OnvifImagingTests.白平衡模式與增益可寫入並解析`、`DeviceImagingContractTests` 擴充；突變：不寫 `Mode` → 紅（已還原）。 |
| **設備影像調整（規格 §45，ONVIF Imaging）** | 2026-12-23 | **事實**：`ARCHITECTURE` 把 ONVIF Imaging 列未實作，設備工具列只能診斷／探測／重啟／升級。**設計**：`OnvifImagingXml`（`BuildGetSettings`／`BuildSetSettings` 只送有值欄位、`ParseSettings` 相容 ImagingSettings20 與舊版）；`OnvifDeviceService.EnsureImagingCapabilityAsync`（GetCapabilities／GetServices，解析不到丟 NotSupported）＋`GetImagingSettingsAsync`／`SetImagingSettingsAsync`（吃影像來源 token）；`DeviceToolsWindow` 影像調整區塊（亮度／對比／飽和／銳利度＋讀取＋套用，空白不改、全空不送、寫 `device_operations` 型別 `imaging`）；`DeviceOperationTypes.Imaging`；三語 17 鍵。**守門**：`OnvifImagingTests` 3 條、`DeviceImagingContractTests` 2 條；突變：`BuildSetSettings` 把 null 對比寫成 0 → 紅（已還原）。 |
| **監看牆每格顯示目前碼流（規格 §44）** | 2026-12-23 | **事實**：牆上格子沒有主／次碼流標示（切流視窗才看得到）。**設計**：`RebuildCells` 建 `streamTag`（右上角、燈左邊、`IsHitTestVisible=false`）存 `_cellStreamTags[i]`；`UpdateBadges` 每秒依 `_manager?.GetStreamKind(id)` 切 `Monitor.StreamMain`／`Monitor.StreamSub`＋tooltip `Monitor.StreamTip`；無頻道與 `ClearCellsBeyondChannels` 收起；三語 3 鍵。**守門**：`MonitorStreamTagContractTests` 2 條；突變：標籤固定「主」→ 紅（已還原）。 |
| **事件規則覆寫通知收件者（規格 §43）** | 2026-12-23 | **事實**：SMTP 收件者只有全域 `notify.smtp.to`，規則不能指定寄給誰。**設計**：`RuleActions.NotifyTo`（`notifyTo`）；`RuleExpressionBuilder.NormalizeNotifyTo`／`WithNotifyTo`／`TryParseNotifyTo`／`DescribeActions` 加 `notifyTo=`；`AlarmEventRecord.NotifyTo`（暫態）＋`MainWindow.ApplyEventRules` 掛上；`SmtpNotifier.ResolveRecipients`（有覆寫只寄那些、跨事件合併去重、前置條件改成解析後非空）；規則表單 `RulesSimpleNotifyToBox` 回填／寫入／清空；三語 3 鍵。**守門**：`EventRuleNotifyToTests` 3 條、`EventRuleNotifyToContractTests` 3 條；突變：`ResolveRecipients` 恆回全域 → 紅（已還原）。 |
| **排程匯出（規格 §42）** | 2026-12-23 | **事實**：排程任務只有重開機／截圖／重連／重啟，匯出中心只能人工按。**設計**：`MaintenanceTaskKind.Export`；`MaintenanceTaskPlanner.ExportRange`（上次執行→現在、最多 24h、無效回 null）；`MaintenanceTaskHost.RunExport`（頻道必填、`ExportJobRepository.Enqueue(channelId, "main", from, to)`、結果 `queued export #id`、稽核 `task.export`）；規則視窗任務種類下拉 `TaskKindExportItem`＋三語 `Tasks.KindExport`。**守門**：`排程匯出的範圍是上次執行到現在且最多回看一天`、`ScheduledExportContractTests` 2 條；突變：`ExportMaxWindow` 改 1h → 紅（已還原）。 |
| **移動偵測區域遮罩（規格 §41，VMD 16×16）** | 2026-12-23 | **事實**：`FrameDifferenceMotionDetector` 只看全幅；且 `channels.motion_sensitivity` 從未傳進 `MotionEventEngine`（桌面與 Agent 都是預設 0.5）。**設計**：`HeliVMS.Shared.MotionMask`（64 hex、MSB 先、壞字回 null＝全幅）；偵測器 `(sensitivity, mask)` 比例＝遮罩內變動／遮罩內格數、全關回 0、無遮罩與原本相同；`MotionEventEngine` optional `motionMask`；`ChannelSession` 新增 optional `motionSensitivity`／`motionMask`，`ChannelManager` 與 Agent `DetectionWorker` 都傳頻道值；`channels.motion_mask`（EnsureColumn）＋`ChannelInfo.MotionMask`＋`ChannelRepository.Update`／`SetMotionMask`；頻道編輯「偵測區域…」→ `MotionMaskWindow`（16×16 網格、點切換／拖曳塗亮／全選全清／儲存寫回）；三語 8 鍵。**守門**：`MotionMaskTests`（3）、`MotionMaskDetectionTests`（3）、`移動偵測區域遮罩會存得住且預設沒有遮罩`、`MotionMaskContractTests`（3）；突變：偵測器不跳過遮罩外格 → 紅（已還原）。 |
| **回放落後母鐘秒數除錯開關（規格 §40）** | 2026-12-23 | **事實**：落後母鐘只有 5 秒一行的 `helivms-playback.log`，畫面上看不到。**設計**：`HeliVMS.Shared.PlaybackDriftLabel`（`SettingKey = "playback.debug_drift"`、`Format`：` Δ+0.42s`／` Δ-1.05s`／` Δ0.00s`）；`PlaybackWindow` 建構讀一次＋`WritePaneDiagnostics` 每 5 秒重讀；`OnPaneFrame` 開關開著才附上（關著與原本完全相同）。**守門**：`PlaybackDriftLabelTests`、`PlaybackDriftDebugContractTests`（突變：`if (_showDriftDebug)` 改 `if (false && _showDriftDebug)` → 紅，已還原）。 |
| **高倍速跳格透明化（規格 §39，§36 後續）** | 2026-12-23 | **事實**：§36 高倍速只畫最新影格（會跳格），狀態列仍只寫「播放中（16×）」。**設計**：`RenderMainFrame` 的狀態列文字倍速 ≥ 4 改用 `Playback.PlayingFast`（「播放中（16×，高倍速只顯示最新畫面）」），其餘 `Playback.Playing`（§35 文字沒變不重寫不變）；金鑰字面寫死避免 i18n 掃描誤報；三語。**守門**：`PlaybackFrameStatusContractTests.高倍速播放時狀態列標示只顯示最新畫面`（突變：`PlayingFast` 改回 `Playing` → 紅，已還原）。 |
| **鏡像牆每面桌布設定 UI（規格 §38，§27 後續）** | 2026-12-23 | **事實**：§27 的覆寫鍵 `wall.wallpaper.<index>` 只能在 `app_settings` 手改。**設計**：設定中心 `MirrorWallpaperPanel` 動態 4 列（`MirrorWallpaperRows = 4`；標籤「鏡像牆 N」＋路徑欄＋選擇＋清除，沿用桌布按鈕文案）；`OnMirrorWallpaperChanged` 寫 `WallWallpaper.MirrorKey(index)` → `NotifyWallWallpaperChanged()`（主視窗 `ApplyWallWallpaper()` 一併套鏡像牆）；`SaveWallWallpaper` 改走同一通知；三語 `Settings.MirrorWallpaperRow`。**守門**：`WallWallpaperContractTests.鏡像牆每面桌布可在設定中心設定`；突變：`MirrorWallpaperRows` 改 0 → 紅（已還原）。 |
| **時間軸事件刻度跟隨類型過濾（規格 §37，§22 後續）** | 2026-12-22 | **事實**：§22 的事件類型過濾只作用在事件清單與 N／P 跳事件；時間軸刻度（`RenderMarkers`）仍畫全部類型。**設計**：`RenderMarkers` 先問 `PlaybackEventFilter.Matches(_eventTypeFilter, marker.Kind)` 不符就跳過；`OnEventTypeFilterChanged` 在 `BindEventList()` 後呼叫 `RenderBlocks()` 重畫（清舊刻度保留播放頭）；`PlaybackTimelineBuilder` 不動（覆蓋率／缺口算錄影段）。**守門**：`PlaybackEventFilterContractTests.時間軸事件刻度跟隨類型過濾`（突變：拿掉 `RenderBlocks()` → 紅，已還原）。 |
| **高倍速回放只畫最新影格（規格 §36，2× 與 16× 無差別修正）** | 2026-12-22 | **事實**：`PlaybackSession` 一張不丟（`PlaybackCapacity16xTests` 的契約），但 UI 每張要複製約 6MB 再畫，舊寫法每張都 `Dispatcher.BeginInvoke` → 16× 的 250 張在 0.6 秒內全排進佇列，UI 照序慢慢畫，畫完整段的時間由 UI 決定（約 2×）→ 與倍速無關。**設計**：`HeliVMS.Shared.LatestFrameMailbox<T>`（`Post`／`Take`／`Complete`，最新影格優先）；主畫面 `OnFrame`→`DrainMainFrames`→`RenderMainFrame`（本體原封搬移）、次畫面 `Pane.Frames`＋`DrainPaneFrames`→`OnPaneFrame`；`PlaybackSession` 不動（不丟幀契約保留）。**守門**：`LatestFrameMailboxTests`（3 條）、`PlaybackFrameCoalescingContractTests`（1 條）、既有 4 條契約測試改掃 `RenderMainFrame`；突變：`Post` 恆回 true → 2 條紅（已還原）。 |
| **主畫面每張影格不重寫狀態列文字（規格 §35）** | 2026-12-22 | **事實**：`OnFrame` 每張影格都 `string.Format`＋指派 `StatusText.Text`（播放期間文字不變，每秒 25 次白工；同段的 `UpdatePlaybackAudioIcon` 已有狀態比對）。**設計**：先算 `playingText`，比對 `StatusText.Text` 目前的字，不同才寫（比 TextBlock 而非自記快取，暫停／停止後回到同一句才不會漏寫）。**守門**：`PlaybackFrameStatusContractTests.播放中狀態列文字沒變就不重寫`（突變：改回直接指派 → 紅，已還原）。 |
| **回放對時只在真的要等待時才設等待（規格 §34）** | 2026-12-22 | **事實**：`SyncPanes`／`ApplyMainHold` 在 `AlignmentHold` 回 0 時也呼叫 `HoldUntil(now)`，而 `PlaybackSession` 的迴圈把非 0 的 `_holdUntilUtcTicks` 當成「等待中」，到期就走「解凍 → 重設節奏錨點」——等於每秒重設 6.7 次，畫面微頓。**設計**：`hold > TimeSpan.Zero` 才 `HoldUntil(now + hold)`，否則 `ReleaseHold()`（兩處同一個改法）。**守門**：`PlaybackHoldContractTests.對時只在真的要等待時才設等待`（突變：拿掉 guard 改回直接 HoldUntil → 紅，已還原）。 |
| **次畫面 OSD 更新節拍（規格 §33，多路回放「只有第一路秒數順」修正）** | 2026-12-22 | **事實**：主畫面 OSD 每張影格更新，次畫面被 `PaneOsdInterval`（250ms）節流，而 OSD 文字含毫秒（`HH:mm:ss:fff`）→ 次畫面的毫秒位一次跳 250ms 以上，看起來「只有第一路順」；2–4 格最常用版面也被節流。**設計**：`HeliVMS.Shared.PlaybackPaneOsd`（`SmoothMaxPanes = 4`、`ThrottleInterval = 250ms`、`IntervalFor`、`ShouldUpdate`）；`Pane.LastOsdText` 文字沒變不寫；`OnPaneFrame` 改走 `ShouldUpdate`；移除 `PaneOsdInterval` 常數（`WallMirrorWindow` 註解同步）。**守門**：`PlaybackPaneOsdTests`（3 條）、更新 `PlaybackWallScaleContractTests.次畫面OSD更新依格數分級且文字沒變不寫`；突變：`SmoothMaxPanes` 改 0 → 紅（已還原）。 |
| **回放方向鍵步進可設定（規格 §32，F8 補）** | 2026-12-22 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §32。**設計**：`HeliVMS.Shared.PlaybackSeekSteps`（`SettingKey = "playback.step_seconds"`、`Resolve` 1–600 秒、其餘回 10、`CtrlSeconds = 60`、`ShiftSeconds = 600`）；`PlaybackWindow.OnPreviewKeyDown` 每次按鍵讀設定，方向鍵用設定步進、Ctrl／Shift 固定；設定中心新卡片「回放」`PlaybackStepCombo`（10／15／30／60 秒）＋`ReloadPlaybackStep`（抑制回寫）＋`OnPlaybackStepChanged`；三語 3 鍵。**守門**：`PlaybackSeekStepsTests`（2 條）、`PlaybackSeekStepContractTests`（3 條）；突變：`Resolve` 合法值改回 10 → 紅（已還原）。 |
| **即時監看解封裝緩衝上限（規格 §31，F6 補）** | 2026-12-22 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §31。**設計**：`RtspClient.BuildDecodeArguments(..., int maxDelayMs = 0)`（`>0` 時在 `-i` 前加 `-max_delay <ms*1000>`，0 不帶＝逐字不變）；`RtspClient.MaxDelayMs`；設定鍵 `decode.live_max_delay_ms`；`ChannelSession.ReadMaxDelayMs()` 建子流與主流解碼器時都讀；設定中心「解碼」卡 `LiveMaxDelayCombo`（0／50／100／200／500 ms）共用 `OnLiveDecodeLimitChanged`；三語 `Settings.LiveMaxDelay`／`LiveMaxDelayHint`。**守門**：`LiveBufferDelayTests`（2 條）、`LiveBufferDelayContractTests`（3 條）；突變：`maxDelayMs > 0` 改 `>= 0` → 紅（已還原）。頻寬限制不做；數值待現場用 `scripts/measure-live-latency.ps1` 量測決定。 |
| **桌面遠端節點回放（規格 §30）** | 2026-12-21 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §30。**設計**：`HeliVMS.Shared.RemotePlaybackSource`（`ListAsync`→`GET /api/recording/segments` 只留 final、依起點排序；`OpenAsync`→`init.mp4`＋`media.m4s` 串接寫快取 `ch{頻道}-seg{編號}.mp4`，`.part` 原子改名、失敗刪除；Bearer 認證；HTTP 錯誤丟例外）；`RemotePlaybackSettings`（`remote.playback.enabled`／`base_url`／`api_key`、`BaseUriOf` 只收 http/https、`IsActive`、`CacheRoot`）；`PlaybackWindow.CreateDefaultSource`（沒注入時依設定選遠端或本機）；設定中心「遠端節點回放」卡片（`RemotePlaybackEnabledBox`／`BaseUrlBox`／`ApiKeyBox`／`HintText`，`ReloadRemotePlayback` 抑制回寫、`OnRemotePlaybackChanged` 寫三鍵）；三語 5 鍵。**守門**：`RemotePlaybackSourceTests`（3 條）、`RemotePlaybackSettingsTests`（3 條）、`RemotePlaybackContractTests`（3 條）、更新 `PlaybackSourceWiringContractTests`；突變：`IsActive` 恆 true → 紅（已還原）。已知限制：`ListSourceSegments` 同步等 `ListAsync`（開著遠端回放時 UI 會短暫卡住，三條列段路徑改非同步為後續）；快取不自動清。 |
| **即時監看延遲量測腳本（`scripts/measure-live-latency.ps1`，LIVEVIEW §3.5）** | 2026-12-21 | **事實**：`REMAINING-WORK` §2 列 7 的 F6「緩衝長度／頻寬限制」缺實機量測才能決定要不要做設定，現場卻沒有工具能量。**設計**：PowerShell 腳本，用與 `RtspClient` 同一組參數（`-rtsp_transport tcp`、`-use_wallclock_as_timestamps 1`、`-progress pipe:2`）跑三個變體（`default`／`max_delay`（`-MaxDelayMs`）／`nobuffer`），延遲＝現在牆鐘 − `out_time_us`，輸出幀數／fps／延遲中位數與最大並寫 `%TEMP%\helivms-live-latency.txt`；判準寫在 `docs/LIVEVIEW.md` §3.5（差異在噪音內就維持現狀、不加設定）。實作踩到三個 PowerShell 5.1（.NET Framework）的坑並修正：沒有 `ProcessStartInfo.ArgumentList`（改組 `Arguments` 字串）、沒有 `Kill(bool)`（改 `Kill()`）、同步 `ReadLine()` 會在 ffmpeg 不吐字時卡死（改 `ReadLineAsync()`＋`Wait(500)` 輪詢逾時）。**守門**：`LiveLatencyScriptContractTests` 2 條（參數與進度欄位、三個變體、避開三個坑）；突變：`-use_wallclock_as_timestamps` 值改 `'0'` → 紅（已還原）。 |
| **Windows 服務端事件偵測與事件錄影（§29）** | 2026-12-21 | **事實**：`RecordingScheduler.RegisterEvent` 只有桌面 `MainWindow` 呼叫，偵測只在桌面跑——服務接管錄影時 Event 模式不會錄（`ARCHITECTURE` §3.4.1 原限制）。**設計**：`HeliVMS.Recording.EventDetectionPlan`（`ShouldWatch`／`ChannelsToWatch`／`DecodeUrlOf`：只挑 Event 模式、啟用、有串流位址；次流優先）；`HeliVMS.Agent.DetectionWorker`（每 15 秒對齊頻道表；每頻道 `RtspClient` 次流 320 寬 4fps → 250ms 節流 `MotionEventEngine.OnFrame` → `EventInserted` → `RecordingScheduler.RegisterEvent(channel.Id, record.StartUtc)`；單頻道失敗只影響那一台；停止時 Flush＋Stop＋Dispose）；`Program.cs` 註冊 `DetectionWorker`（`snapshotsRoot = dataRoot/snapshots`）。**守門**：`EventDetectionPlanTests`（3 條）、`AgentDetectionContractTests`（3 條）；突變：`ShouldWatch` 拿掉 `RecordingMode.Event` 判斷 → 2 條紅（已還原）。範圍限移動偵測（AI 事件仍只在桌面跑）。 |
| **文件更正：Event 錄影模式早已接線，並註明服務端沒有偵測的限制** | 2026-12-21 | **事實**：`RecordingScheduler.RegisterEvent` → `RecordingIntent.ShouldRecordEvent`（窗口 `recording.event_seconds`，預設 30 秒）早已接線（桌面 `MainWindow` 收到偵測事件時呼叫），但 `docs/ARCHITECTURE.md` §3.4.1 的 `Event` 列仍寫「尚無移動／警報觸發管線，UI 應明示未實作」，`RecordingIntent.ShouldRecord` 的註解也還寫「等偵測觸發真的接上」——兩者都是過時敘述。查證時順帶確認一個真限制：`RegisterEvent` 只有桌面呼叫、偵測只在桌面跑，**Windows 服務（Agent）接管錄影時 Event 模式不會錄**。**設計**：§3.4.1 的 `Event` 列改寫成實況（含服務端限制與 `REMAINING-WORK` §9 列 W 的連結）；`ShouldRecord` 的 remarks 改成「Event 由 `ShouldRecordEvent` 決定，這裡回 false 是不把事件錄影當常開」。 |
| **能力標示更正：Mail（SMTP 寄信）早已支援，FTP 改列由通知平面取代** | 2026-12-21 | **事實**：通知平面（`NotificationService`）早已支援 SMTP 寄信（`SmtpNotifier`，`notify.smtp.*`），QCV8001 的 Mail 動作＝事件觸發寄信；`Rules.SupportHint` 三語與 §11.2／`REMAINING-WORK` §8.3 卻把 Mail 列在「未支援」。FTP（事件上傳 FTP）仍沒有，但通知平面已有 Webhook／MQTT／SMTP 取代。**設計**：三語 `Rules.SupportHint` 的「通知（沿用通知服務）」補上「Webhook／SMTP 寄信／MQTT／SNMP Trap／Push／TeamPlus，事件觸發寄信＝QCV8001 的 Mail 動作」，未支援清單把 Mail 拿掉、FTP 改註「改由通知平面的 Webhook／MQTT／SMTP 取代」；§11.2 與 §8.3 同步。**守門**：`PtzCapabilityContractTests.通知能力標示含SMTP寄信且不再把Mail列為未支援`（突變：en 字串拿掉「SMTP mail」→ 紅，已還原）。 |
| **牆上事件面板浮動化（規格 §28）** | 2026-12-21 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §28。**設計**：`HeliVMS.Shared.WallOverlayPlacement`（`Clamp`／`Parse`／`Format`）；`EventPanelHeader` 掛 `MouseLeftButtonDown`／`Move`／`Up`，按下從 `Stretch` 換成 `Top`＋高度 260 並 `CaptureMouse`，移動經 `Clamp` 設 `Margin`，放開寫 `wall.event_panel.pos`；`RestoreEventPanelPosition()` 讀設定後還原；三語 `Main.EventPanelDragTip`。**守門**：`WallOverlayPlacementTests`（3 條）、`WallEventPanelFloatContractTests`（2 條）；突變：`Clamp` 不夾取 → 2 條紅（已還原）。 |
| **鏡像牆桌布（規格 §27，§24 延伸）** | 2026-12-21 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §27。**設計**：`WallWallpaper.MirrorKey(index)`＝`wall.wallpaper.<index>`、`Choose(mirrorPath, mainPath)`（覆寫空白沿用主牆）；`MainWindow.ApplyWallWallpaper()` 套完主視窗後逐一對 `_mirrors` 呼叫 `mirror.ApplyWallWallpaper(Choose(settings.Get(MirrorKey(i)), mainPath))`，新開鏡像牆（`_mirrors.Add` 後）也立刻套一次；`WallMirrorWindow.ApplyWallWallpaper(path)` 以凍結 `BitmapImage`＋`ImageBrush{UniformToFill}` 設 `Window.Background`，壞掉退回 `#06090F`；三語 `Settings.WallWallpaperHint` 改寫。**守門**：`WallWallpaperTests.鏡像牆可每面覆寫桌布否則沿用主牆`、`WallWallpaperContractTests.鏡像牆沿用主牆桌布並可每面覆寫`；突變：`Choose` 恆回主牆 → 紅（已還原）。每面各自的 UI 欄位未做（用設定鍵覆寫）。 |
| **軌跡巡航（PTZ 連續移動路徑，規格 §26）** | 2026-12-21 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §26（§11.2、`Rules.SupportHint` 三語同步改列已支援並註明需攝影機支援 ONVIF ContinuousMove）。**設計**：`PatrolMove(Pan,Tilt,Zoom)`（-1～1、至少一軸非 0、`IsValid`／`Normalize`）；`PatrolStep(..., Move)`＋`IsMove`；`PatrolActionKind.Move`／`PatrolAction.Move`；`IPtzExecutor.ContinuousMoveAsync(move, duration)`；`PatrolRunner` 對 Move 呼叫；`OnvifPtzExecutor`＝ContinuousMove → Delay → `finally` Stop；`patrol_steps` 純加欄 `pan`/`tilt`/`zoom`（`EnsureAdditiveColumns` 無條件補，不動 schema 版號）；`PatrolRepository.Save` 驗秒數 >0、各軸 -1～1、至少一軸非 0；`PatrolHostService` 轉 `PatrolMove.Normalize` 並在狀態列顯示「（連續移動）」；`PatrolWindow` 加 `PatrolStepKindCombo`＋`PatrolMovePanel`（Pan/Tilt/Zoom 欄）＋`OnStepKindChanged`；三語 11 鍵。**守門**：`PatrolMoveTests` 4 條、`PatrolRepositoryTests` 2 條、`PatrolMoveContractTests` 4 條；突變：`PatrolRunner` 不呼叫 ContinuousMove → 2 條紅、`OnvifPtzExecutor` 的 Stop 換成 `Task.Yield()` → 契約紅（皆已還原）。實機驗證列 D-9（清單 §12）。 |
| **事件規則 DO 跟隨：非運動事件的結束點（規格 §25）** | 2026-12-19 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §25（§11.2 同步）。**設計**：`EventDoPulser.HoldFor(portId, seconds)`＝`Trigger`（ON 後 N 秒 OFF、同埠再觸發先取消前一次）；`MainWindow.ApplyEventRules` 對「跟隨＋非運動事件＋規則有合法 ResetTime」呼叫 `HoldFor(doPortId, RuleResetTime.ToSeconds(...))`，沒設自動復歸就不驅動（沒有結束依據）；運動事件維持由運動起訖訊號驅動；三語 `Rules.SimpleDoFollowHint` 改寫說明。**守門**：`EventDoFollowTests.非運動事件的跟隨以自動復歸秒數結束`、`EventRuleDoFollowContractTests.非運動事件的跟隨以自動復歸秒數驅動`；突變：`HoldFor` 秒數改 0 → 紅、`HoldFor` 改 `HoldOn` → 契約紅（皆已還原）。 |
| **監看牆桌布（規格 §24）** | 2026-12-19 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §24。**設計**：`HeliVMS.Shared.WallWallpaper`（`SettingKey = "wall.wallpaper"`、`Resolve` 只認存在且副檔名為 PNG/JPG/JPEG/BMP/GIF/TIF/TIFF 的圖檔，其餘回 null）；`MainWindow.ApplyWallWallpaper()` 把圖載成凍結 `BitmapImage` 以 `ImageBrush{UniformToFill}` 鋪在 `MonitorArea` 背景，沒設定／檔案不在／載入失敗退回 `#06090F`，啟動讀設定後呼叫一次；設定中心「解碼」卡新增 `WallWallpaperBox`＋選擇（`OpenFileDialog`）／清除鈕，`ReloadWallWallpaper` 抑制回寫、`SaveWallWallpaper` 寫設定並立刻叫 `MainWindow.ApplyWallWallpaper()`；三語 5 鍵。**守門**：`WallWallpaperTests`（3 條）、`WallWallpaperContractTests`（3 條）；突變：`Resolve` 不看副檔名 → 紅、`Stretch` 改 `None` → 紅（皆已還原）。範圍限主視窗監看區（鏡像牆每螢幕各一張留待需求）。 |
| **監看解碼上限設定化（F6，規格 §23）** | 2026-12-19 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §23（§7 的 F6 列同步更新）。**設計**：`LiveWallBudget.Limit(MaxWidth, MaxFramesPerSecond)`／`ApplyLimit`／`ParseLimit`，`For(cells, hardwareDecode, limit = default)` 尾端可選參數（沒給時結果與原本逐位元相同）；上限只往下壓不放大、寬度 0 取上限、更新率取較小值（`1`＝`LimitOneFPS`）；設定鍵 `decode.live_max_width`（0／320／480／640／960／1280）、`decode.live_max_fps`（0／1／5／10／15／25）；`ChannelManager.LiveDecodeLimit()` 每次 `ApplyDisplayPolicyAsync` 重讀（不快取）；設定中心「解碼」卡新增 `LiveMaxWidthCombo`／`LiveMaxFpsCombo`＋`ReloadLiveDecodeLimits`（`_suppressLiveLimitChanged` 抑制回寫）＋`OnLiveDecodeLimitChanged`；三語 `Settings.LiveMaxWidth`／`LiveMaxWidthHint`／`LiveMaxFps`／`LiveMaxFpsHint`。**守門**：`LiveDecodeLimitTests`（4 條）、`LiveDecodeLimitContractTests`（3 條）；突變：`ApplyLimit` 恆回原值 → 2 條紅、`ChannelManager` 不傳上限 → 契約紅（皆已還原）。 |
| **回放事件清單類型過濾（F8，規格 §22）** | 2026-12-19 | **事實→設計→守門**寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §22（§7 的 F8 列同步更新）。**設計**：`HeliVMS.Shared.PlaybackEventFilter`（`Matches`／`TypeChoices`／`Apply`／`KeepFilter`，空白＝全部、大小寫無關、選項去重字母序、換日選的類型不在當天退回全部）；`PlaybackWindow.xaml` 事件列標頭旁新增 `EventTypeFilterCombo`（第一項「全部」＋當日實際出現的類型）；`ReloadEventTypeChoices` 在每次載入日事件後重建並回填；`BindEventList` 以 `Apply` 綁清單、有過濾時顯示 `Playback.EventCountFiltered`（顯示 N／共 M 條）；`StepEvent` 改走 `EventList.Items.Count`（N／P 只在過濾後清單跳）；`ShowEmptyState` 把過濾與下拉一起清掉；三語 `Playback.EventTypeAll`／`EventTypeFilterTip`／`EventCountFiltered`。**守門**：`PlaybackEventFilterTests`（4 條）＋`PlaybackEventFilterContractTests`（2 條）；突變：`Matches` 恆 true → 紅、`BindEventList` 綁回 `_events` → 紅（皆已還原）。`Shared.Tests` 4/4（本類）、`App.Tests` 198/198（Playback＋WpfI18n）。 |
| **事件規則執行動作群組（事件→IO 橋接，§21）** | 2026-12-19 | **事實**：事件規則（`rules.actions_json`）只有 severity／tag／notify／comment／reset／DO／截圖，智慧分析事件做不到帶畫面／播音／開地圖／PTZ 預設點／通知／SOP／確認警報；IO 連動（§17）有 12 種動作＋可重用動作群組，執行出口是 `IoRuleExecutor`。**設計**：`RuleActions` 加 `[JsonPropertyName("sop")] long? SopGroupId`（可空，`RuleJson.Options` 有 `WhenWritingNull`，既有 JSON 形狀不變）；`RuleExpressionBuilder.BuildActions` 尾端加 `long? sopGroupId`（>0 才寫、全預設仍回空字串）、新增 `WithSopGroup(actionsJson, sopGroupId)`（簡易表單實際路徑：在既有動作 JSON 上掛／換這一格，既有 `BuildActions(...doFollow)` 呼叫端與契約字串不必改）、`TryParseSopGroup`（<=0／壞 JSON 回 null）、`DescribeActions` 輸出 `sop=#N`；`IoRuleHost.ExecuteSopGroupAsync(groupId, ruleId, channelId, eventType, ct)` 組一筆 `IoAction(IoActionKind.Sop, …, SopGroupId: groupId)` 交 `_executor.ExecuteAsync`（群組步驟展開／延遲／深度上限／循環防護／失敗隔離全部沿用 §17）；`IoMonitorHost.RunSopGroupAsync` 轉出；`MainWindow.ApplyEventRules` 命中且 `actions.SopGroupId is > 0` 時 `_ = RunEventRuleSopAsync(match.RuleId, record.ChannelId, record.EventType, sopGroupId)`（背景執行、例外寫 `%TEMP%\helivms-iorules.log`、事件頻道當群組內未指定目標頻道步驟的預設頻道）；`RulesWindow` 加 `RulesSimpleSopLabel`／`RulesSimpleSopCombo`（第一項「不執行」＋`IoSopRepository.List()`）／`RulesSimpleSopHintText`，編輯以 `TryParseSopGroup` 回填、新增後歸零；三語 `Rules.SimpleSopLabel`／`SimpleSopNone`／`SimpleSopHint`／`SimpleSopTip`，`Rules.SupportHint` 三語同步加「事件規則執行動作群組（事件→IO 橋接）」，§11.2 缺口描述改為「IO 連動本身的觸發來源仍是乾接點與 Modbus DI」。**守門**：`EventRuleSopBridgeTests`（`事件規則可執行動作群組`、`執行動作群組會依序跑完步驟並套用事件頻道`、`同一條規則的動作群組不會重疊執行`）、`EventRuleSopBridgeContractTests`（`事件規則表單可選動作群組`、`事件規則命中時執行所選動作群組`、`事件規則的動作群組不會重疊執行`、`動作群組清單在重新整理時重載`、`動作群組三語字串齊備`）；突變：`SopGroupId` 恆 null → 紅、`ExecuteSopGroupAsync` 送空清單 → 紅、`WithSopGroup(actions, null)` → 紅、`_ = Task.CompletedTask` 取代呼叫 → 紅、en 字串改字 → 紅，皆已還原。`Alarms.Tests` 443/443、`App.Tests` 1034/1034（排除 `SolutionCoverageTests`）、`Storage.Tests` 1572/1572。 |
| **IO 連動規則升級（§17）＋事件規則截圖（§18）／DO 跟隨（§19）／PTZ 能力標示校正（§20）** | 2026-12-19 | **事實→設計→守門**全寫在 `docs/QCV8001-BEHAVIOUR-SPEC.md` §17～§20。§17：`io_rules` 改為「觸發→有序動作清單」（`io_rule_actions`、`IoRuleExecutor` 單一執行出口、`edge`／`level` 觸發、12 種動作含 `RouteAlarm`／`AcknowledgeAlarms`／`PtzPreset`／`Sop`、`io_sop_groups`／`io_sop_steps`），ADAM DO 線圈位址修正為 `0x10` 起（`IoModuleProfile.DoCoilOffset`），新增 `IIoTransport`／`ChiyuIoTransport`（CHIYU CYT133SC／BF1010 走 HTTP `query.php`／`set_relay_N.php`），DO 寫出失敗改保留真實原因。§18：事件規則 `RuleActions.Snapshot`、`ChannelSession.LastFrame`、`RuleSnapshotWriter`（`rule-<規則Id>-ch<頻道>-<時間>.bmp`），事件自帶快照保留不覆蓋。§19：`RuleActions.DoMode`（`pulse`／`follow`）、`RuleEvaluator.FollowDoPorts`（只認靜態條件）、`EventDoPulser.HoldOn`／`HoldOff`、`MotionEventEngine.MotionEnded` 於窗口關閉與 Reset 引發、`MainWindow` 以運動起訖訊號驅動（事件成立時不重複 HoldOn）。§20：巡檢排程其實早已完成並接線（`PatrolController`／`PatrolRunner`／`OnvifPtzExecutor`／`PatrolRepository`／`PatrolHostService`／`PatrolWindow`），PTZ 動作序列即多個 `PtzPreset`＋`DelayMs` 依序等待，校正三語 `Rules.SupportHint` 與 §11.2，未支援改列「軌跡巡航（連續移動路徑）」。**守門**：`IoRuleExecutorTests`／`IoRuleHostTests`／`IoRuleHostPulseTests`／`ChiyuIoContractTests`／`EventRuleSnapshotContractTests`／`RuleSnapshotTests`／`EventDoFollowTests`／`EventRuleDoFollowContractTests`／`PtzActionSequenceTests`／`PtzCapabilityContractTests`（皆做突變驗證：改壞→紅→還原→綠）。`Alarms.Tests` 441/441、`App.Tests` 1031/1031（排除 `SolutionCoverageTests`）、`Storage.Tests` 1572/1572。實機驗證清單見 `docs/FIELD-VERIFICATION-CHECKLISTS.md` §8～§10（D-5～D-7）。 |
| **QCC 單路回放沒有 pace：縮小轉碼拿掉 `-re` 後被拉成約 20 倍速** | 2026-12-17 | **事實**：`qctek.playback_max_height=288` 的縮小轉碼路徑刻意不帶 `-re`（`-ss` 從前一個關鍵影格解到落點，帶 `-re` 首格會等 8.6 秒），於是伺服器完全沒有節奏：QCC 單路解碼很便宜，一輪接一輪送 `READFILE`，12:52–12:54 實測 `PB #7/#8` 為 172.5／145.8 幀/秒、5 秒送 864 格、內容推進 112 秒（約 22× 快轉）；十格因為 QCC 自己每格解碼／迴圈上限約 13 幀/秒才剛好落在正常速度附近，所以問題只在單路（或少格）出現。**設計**：`QctekPlaybackPacer` 依「錄影時刻」相對錨點放行 FRAM：每輪（新來源／SEEKFILE 正常重置／換段／續讀）第一格記 `(牆鐘, 影格時刻)` 為錨點，初始領先 `LeadMs=3000`（約 48 格＝QCC 的 `PlayerCache` 深度，先讓它的預緩衝池填滿），之後每格不得早於 `錨點牆鐘 + (影格時刻 − 錨點時刻) − 3 秒`；牆鐘已晚於到期就直接送（不補等），時戳大跳躍（攝影機停頓）單格等待上限 `MaxWaitMs=5000` 並把錨點一起往後移以恢復後續正常間隔；等待每 `PollMs=50` 檢查 `network.DataAvailable`，有命令（CLOSEFILE／SEEKFILE）就把未送出的格 `PushBack`、`pendingRead=false` 回命令迴圈處理。`RunSync` 加可注入 `QctekPlaybackPacing? pacing`（正式路徑預設 `QctekPlaybackPacing.RealTime`：UTC 牆鐘／`Thread.Sleep`，參數 `LeadMs`/`MaxWaitMs`/`PollMs`），TRYCREATE 成功後（涵蓋新來源、SEEKFILE 正常重置、換段）與續讀 `Resumed` 重置錨點。**守門**：`QctekPlaybackPacerTests` 6 條（純函式：初始領先建立錨點、3 秒內不等、之後依影格時刻差放行、向上取整、落後不等待、大跳躍等 5000ms 並重錨後恢復 1×、重複／倒退不等待）、`QctekPlaybackSessionTests` 8 條（行為：初始領先前 13 格 0 等待之後每格 250ms、SEEKFILE／換段／tmp 續讀後重新錨定不追舊錨點、大跳躍等 5000+250ms 且等待次數 105、等待可被 CLOSEFILE 打斷且不送出該格、往前繼續的 SEEKFILE 打斷後 `PushBack` 不漏該格、兩條連線錨點各自獨立）；`HeliVMS.Qctek.Tests` 433/433。突變驗證（皆紅後還原）：拿掉 `TryCreate` 後重置 → 換段測試紅（多等 500ms）；拿掉續讀重置 → tmp 續讀測試紅（多等 200ms）；拿掉 `PushBack` → 往前繼續 SEEKFILE 測試送成 3.5s 漏掉 3.25s 紅；停用 `network.DataAvailable` 檢查 → CLOSEFILE 測試改收到那一格而紅；停用大跳躍上限 → 純函式與行為測試都變 57000ms 紅；`Ceiling` 改截斷 → 1002 變 1001 紅；`DefaultLeadMs` 改 0 → 4 條紅。 |
| **QCC 多分割回放卡頓：縮小轉碼（解碼預算搬回伺服器）** | 2026-12-17 | **事實**：QCC（`QC_Playback`）十格同時回放時 `helivms-qctek-playback.log` 顯示每格每 45–50 秒只拉到約 150 幀（10 秒內容）→ 平均 2.8 幀/秒、每 10 秒停 45 秒；同一時間 `scripts/qcc-playback-probe.py` 以同一協定拉同十格是 15.4 幀/秒、零停頓（日誌的 `等`／`做` 分開計時：`等` 40 秒＝QCC 沒送 READFILE，`做` 36 ms＝我們沒慢）→ 慢的是 QCC 自己的解碼。本 repo 量過 1080p 解碼＋色轉 28.7 ms/幀 × 十格＝3.5 幀/秒，與實測同數量級；十格 640×360 只要 35 ms/輪。**設計**：`QctekPlaybackQuality`（設定 `qctek.playback_max_height`，預設 288，0＝原畫質）→ `QctekCompatHost.CreatePlaybackSource` → `QctekLiveStreamSource.TryOpen` → `QctekSourceArguments.Build(..., maxHeight)`：大於 0 時 `-vf scale=-2:min(ih\,H)`＋libx264 ultrafast／baseline／無 B 框／`-g 15`／`-skip_loop_filter all`；**不帶 `-re`**（`-ss` 之後 ffmpeg 要從前一個關鍵影格解到落點，`-re` 會把丟棄影格按即時速度等：落點 1718.420s 首格 8.6 秒 → 0.39 秒）。即時影像不套這個設定。**守門**：`QctekSourceArgumentsTests` 4 條（縮小轉碼不是 copy、`-vf` 在 `-i` 之後、`-skip_loop_filter` 在 `-i` 之前、高度 0 時逐項等於舊行為、負數擋下、`ScaleFilter` 字面）、`QctekPlaybackQualityTests` 3 條（預設 288、可設 0／其他、壞值退回預設）、`QctekSourceArgumentsFfmpegTests` 2 條（真的 ffmpeg：320×240 → 160×120、上限 480 不放大、GOP 中間跳轉首格 < 2 秒而加 `-re` 時明顯更慢（CI 的 ffmpeg 量不出差異時略過反向對照））、`QctekPlaybackSessionTests.背景預讀讓一次要五格不必等管線`（每 150 ms 才產出一格的假來源：預讀後一次要 5 格 < 200 ms；突變：`MaxQueuedUnits` 改 1 → 309 ms 紅，已還原）、`QctekCompatContractTests.遠端回放會把縮小高度設定一路帶進ffmpeg引數`（突變：`maxHeight: maxHeight` 改成 `0` → 紅、`-re` 條件改回一律加 → 2 條紅、`ScaleFilter` 改成 `scale=-2:H` → 紅，皆已還原）。**實機**（本機 127.0.0.1:5171，QCC 十格）：2.8 幀/秒（每 10 秒停 45 秒）→ 13.2 幀/秒、無停頓、OSD 前進 0.88–0.90 倍速；探針十格 15.4→15.6 幀/秒、首格 1.7–3.5 秒；伺服器端「做」由平均 3 ms 降到 0.1–0.2 ms（預讀執行緒，`FrameReader.PumpLoop`，佇列上限 120 格）。殘留：QCC 自己每格約 7.5 ms 的迴圈（十格 → 75 ms／輪 → 13.2 幀/秒）是它那一側的上限，要 1.0 倍速得減格數或換更快的機器。`Qctek.Tests` 419/419、`App.Tests` Qctek 19/19。 |
| **2-2 補：停止診斷改寫資料根目錄（LocalSystem 的 `%TEMP%` 不存在）＋實測停止 10 秒零孤兒** | 2026-12-16 | **事實**：`StopDiag` 寫 `Path.GetTempPath()`——LocalSystem 的 `%TEMP%` 指向不存在的目錄，`BoundedFileLog` 吞掉 `DirectoryNotFoundException`，日誌從未產生。**設計**：改寫到資料根目錄（`DataRootLayout.ResolveRoot`）的 `helivms-agent-stop.log`。**實測**（服務啟動 20 秒後 `sc stop`）：10.1 秒 STOPPED；`recording stop begin`（停止請求後約 2 秒）→ `scheduler stop whenAll done 8.0s`（＝ 12 路 ffmpeg 收尾 8 秒上限後強制砍）→ `recording stop end 8.1s`；`ffmpeg after stop = 0`（零孤兒）。 |
| **2-2 補：關機寬限拉長＋清理迴圈背景化（停止不再砍出孤兒）** | 2026-12-16 | **事實**：`sc stop` 實測 50–54 秒且先前常把行程砍成孤兒（20:23 事件檢視簿：`WindowsServiceLifetime.StopAsync` 擲 `OperationCanceledException` 未處理 → 行程終止、ffmpeg 全留）。根因：`HostOptions.ShutdownTimeout` 預設 30 秒一到 Host 直接以取消例外中止行程，而 `RetentionWorker` 的整輪清理（含失敗小時的 30 秒 ffprobe）是同步的、停止時還在跑。**設計**：`Program.cs` `services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(90))`；`RetentionWorker.ExecuteAsync` 把整輪 `RunOnce` 丟到 `Task.Run`，以 `Task.WhenAny(sweep, cancelled)` 等——停止訊號一到就放手（未完成的合併 tmp 由下一輪接手）；`RecordingWorker`／`RecordingScheduler.StopAllAsync` 加 `%TEMP%\helivms-agent-stop.log` 診斷（停止開始／結束秒數、reconcile 超過 2 秒時記一筆）。**守門**：`AgentRetentionContractTests.清理迴圈在背景執行且停止時不等整輪做完`（`Task.Run(() => RunOnce(`＋`Task.WhenAny(sweep, cancelled)`；突變：拿掉 cancelled → 紅已還原）。**實機驗證**：停止後 `ffmpeg=0`（不再留孤兒；先前為 12 個）。 |
| **2-2 補：小時合併在單一小時內也可取消（remux 後不進 30 秒探測）** | 2026-12-16 | **事實**：`sc stop` 仍要 32.6 秒（20:22 實測）——服務一啟動 `RetentionWorker` 就跑小時合併，失敗的小時（`DurationProbeFailed`）每個要 30 秒 ffprobe；只在「每小時之間」檢查取消不夠。**設計**：`HourlySegmentMerger.MergeOne` 收 `CancellationToken`：進入時、`Remux` 前、`Remux` 後（清 tmp 回 Skipped，不進探測）、`TrySumInputSeconds` 前後與每個輸入前都檢查；取消時回 `Skipped`（不記失敗、不冷卻）。**守門**：`HourlySegmentMergerTests.合併途中被取消不會探測也不會換列`（`FakeRemuxer.OnRemux` 取消 → `MergedHours=0`、無失敗、tmp 已刪；突變：停用 remux 後的取消檢查 → 紅已還原）。`Recording.Tests` 516/516。 |
| **2-2 補：保留清理的合併可取消（服務停止不再被 remux 卡住）** | 2026-12-16 | **事實**：`sc stop HeliVMS.Agent` 實測 43 秒才停（20:16 現場）——停止時 `RetentionWorker` 正跑每小時合併（remux＋ffprobe＋SHA-256，一小時數秒到數十秒），`RunOnce` 是同步的、不看取消，Host 等它做完才停；連帶讓 ffmpeg 收尾拖過關機預算。**設計**：`HourlySegmentMerger.Run(nowUtc, CancellationToken cancellationToken = default)` 在每個小時之間檢查取消即停；`RetentionCoordinator.Run`／`RunConfigured` 增 `CancellationToken`（預設 `default`）傳下去；`RetentionWorker.RunOnce(nowUtc, stoppingToken)` 由 `ExecuteAsync` 傳入。**守門**：`HourlySegmentMergerTests.取消時不會合併任何小時`（已取消的 token → `MergedHours=0`、原檔與索引不動；突變：停用取消檢查 → 紅已還原）。`Recording.Tests` 515/515、`App.Tests` 988/988。 |
| **2-2 補：停止有預算（逾時強制砍 ffmpeg，不再讓服務停不掉留下孤兒）** | 2026-12-16 | **事實**：服務停止時 10 個 ffmpeg 全部留下變孤兒（20:08 實測 `sc stop` 49 秒才 STOPPED、ffmpeg 仍活著）——舊版 `StopAsync` 等迴圈 30 秒、`DisposeAsync` 又再等 30 秒，加上收尾時的 ffprobe（最長 30 秒）與雜湊大檔，超過 SCM／Host 的關機逾時（約 30 秒），行程被硬砍、ffmpeg 沒人收。**設計**：`ContinuousSegmentRecorder` 新增 `DefaultStopWaitTimeout`（10 秒）／`DefaultStopForceWaitTimeout`（5 秒）與可注入的 `stopWaitTimeout`／`stopForceWaitTimeout`；記錄目前 ffmpeg `_activeProcess`；`StopAsync` 取消後等 10 秒，逾時就 `ForceKillActiveProcess()`（讓迴圈的 `QuitAsync` 立刻返回）再等 5 秒；`DisposeAsync` 在已 `StopAsync` 過時不重複等待，且迴圈未結束時不 dispose CTS（避免 ObjectDisposedException）。**守門**：`ContinuousSegmentRecorderTests` 新增 2 條（行程不收尾超過預算會強制砍掉並在 2 秒內返回、行程正常收尾不會被砍；突變：等待上限改回 30 秒 → 紅已還原）。`Recording.Tests` 514/514。 |
| **2-2 補：卸載服務前先停止執行中的服務** | 2026-12-16 | **事實**：對執行中的服務直接 `sc delete` 只會「標記為刪除」——服務其實還在跑（繼續錄影），而 `sc query` 已經回 1060，設定中心就再也停不掉它（現場 2026-12-16：卸載後服務行程仍寫心跳、停止時又漏出 11 個孤兒 ffmpeg）。**設計**：`OnUninstallAgentServiceClicked` 先 `QueryAsync`，狀態為 `Running`／`Pending` 就先 `RunAsync(StopArgs())` 等 2 秒再 `UninstallArgs()`（已停止／未安裝時 stop 只會回 1062／1060，忽略）。**守門**：`AgentServiceSwitchContractTests.卸載服務前會先停止執行中的服務`（檢查 `QueryAsync`、`StopArgs()` 在 `UninstallArgs()` 之前；突變：還原成一行 `UninstallArgs()` → 紅已還原）。`App.Tests` 988/988。 |
| **維運：管理員一鍵清除孤兒 ffmpeg 腳本** | 2026-12-16 | **事實**：服務留下的孤兒 ffmpeg 屬 LocalSystem，一般帳號砍不掉（`Stop-Process` 存取被拒）；現場 13 個孤兒（parent 6072／9396）持續寫 `.tmp`、佔磁碟。**設計**：`scripts/cleanup-orphan-ffmpeg.ps1`（UTF-8 BOM、需管理員）：`Get-CimInstance Win32_Process` 取全部 PID 存活集合，挑出 `ffmpeg.exe`／`ffprobe.exe` 中父 PID ≤0 或不在存活集合者；預設只列出，加 `-Kill` 才 `Stop-Process -Force`；輸出同時寫 `%TEMP%\helivms-orphan-ffmpeg.txt`；父行程還活著的（服務／桌面正在錄）不動。**守門**：`OrphanProcessCleanupContractTests.提供管理員清除孤兒ffmpeg的腳本`（檢查 `Where-Object`、`ContainsKey([int]$_.ParentProcessId)`、`-Kill`、`IsInRole`、ffmpeg／ffprobe；突變：把 `ParentProcessId` 改成 `ParentId` → 紅已還原）。實測（非管理員）：腳本正確擋下並寫報告；同一段列舉邏輯在現場找到 13 個孤兒（parent 6072×2、9396×11），12 個服務 ffmpeg（parent 24312）未列入。 |
| **桌面／服務的孤兒 ffmpeg 清掃改為「只殺孤兒」** | 2026-12-16 | **事實**：桌面 `App.KillOrphanChildren()` 在啟動／結束時按名字殺掉機器上所有 ffmpeg／ffprobe——服務（HeliVMS.Agent）正在錄影時開關桌面，服務的 12 路 ffmpeg 被一起砍掉（現場 2026-12-16）；而服務被終止／硬砍時留下的孤兒 ffmpeg（父行程已死）卻沒有行程清（實測服務停止後 13 個孤兒繼續寫 `.tmp`，重啟後仍與新錄影並行寫檔）。**設計**：`HeliVMS.Shared.OrphanProcessCleanup`：`ShouldKill(parentPid, currentPid, alivePids)` 純函式（父行程已死或為 0＝孤兒、父行程＝本行程＝自己的子行程 → 殺；父行程還活著的別人的子行程 → 不殺）＋`KillOrphans(names)`（Toolhelp32 快照取 PID／父 PID／檔名，`Process.Kill(entireProcessTree: true)`）；`App.KillOrphanChildren` 改呼叫它；Agent `RecordingWorker.ExecuteAsync` 在 `_host.Start()` 前清一次孤兒（服務重啟即可自動清掉前一次留下的孤兒）。**守門**：`OrphanProcessCleanupTests` 5 條（別人的子行程不殺、父已死要殺、自己的子行程要殺、父 PID 0 視為孤兒、空名稱不清掃；突變：`ShouldKill` 恆 true → 紅已還原）、`OrphanProcessCleanupContractTests` 2 條（桌面改走共用實作、Agent 啟動先清孤兒；突變：拿掉呼叫 → 紅已還原）。`Shared.Tests` 717/717、`App.Tests` 986/986。現場：目前服務（PID 24312）跑的是舊二進位（啟動時未清孤兒），13 個孤兒仍在；改指發佈版重啟後會自動清掉。 |
| **2-2 補：服務停止時收掉所有錄影機（`RecordingWorker` 的 `finally`）** | 2026-12-16 | **事實**：服務停止後留下 13 個孤兒 ffmpeg（parent 是被停掉的服務 PID 6072／9396，無行程管理、繼續寫 `.tmp`、繼續佔磁碟；D: 掉到 27.9 GB）。根因：`RecordingWorker.ExecuteAsync` 的 `await Task.Delay(1s, stoppingToken)` 在停止時擲 `OperationCanceledException`，迴圈後面的 `_host.Stop()` 永遠不會執行。**設計**：把迴圈包進 `try { … } catch (OperationCanceledException) { } finally { _host.Stop(); log("Recording agent stopped"); }`——`_host.Stop()` 走 `StopAllAsync`（對每台送 `q` 收尾、並行等 8 秒上限）。**守門**：`AgentRecordingStopContractTests` 2 條（`_host.Stop();` 必須在 `finally` 區塊內、取消例外要被接住；突變：把 `_host.Stop()` 移回迴圈後面 → 紅已還原）。`Recording.Tests` 512/512、Agent Release build 0 警告 0 錯誤。現場：13 個孤兒 ffmpeg 屬 LocalSystem，需管理員 `taskkill /F /IM ffmpeg.exe` 清除；服務目前為 STOPPED，重啟後即恢復錄影。 |
| **1-3 補：非 ASCII 文字裁到墨跡再對齊＋多行逐行對齊** | 2026-12-16 | **事實**：GDI+ 的字型框上下有行距與 descender 空間，用整塊字型框對齊會讓「垂直居中」的文字偏下（實測錨點 107.2、墨跡中心 113，差約 6 px）；多行置中時每一行都貼左邊（只有整塊置中）。**設計**：`MapDxfTextBitmap.CropToInk()`（純函式：裁掉四周空白、回傳墨跡點陣並調整 `OffsetX`／`TopY`；全空白回 null）；`DxfTextRenderer` 逐行量寬並在自己的行框內依水平對齊放置、整塊畫完後 `CropToInk()` 再依墨跡尺寸算對齊位移。**守門**：`MapDxfTextTests` 新增 3 條（裁掉四周空白並保留墨跡與位移調整、全空白回 null、沒有空白時不變；突變：不調整 OffsetX／TopY → 紅已還原）、`MapDxfImportContractTests` 檢查渲染器呼叫 `CropToInk()`。實機驗證：置中墨跡中心 (256,107) vs 錨點 (256,107.2)、多行置中中心 X=256 vs 錨點 256、頂端 33 vs 32.8。`Shared.Tests` 712/712、`App.Tests` 984/984。 |
| **1-3 殘留：DXF 非 ASCII 文字（中文）以 GDI+ 字型引擎繪製** | 2026-12-16 | **事實**：Shared 的 5×7 點陣字型只有 ASCII，平面圖上的中文房間名整段消失（匯入後的圖只有牆、沒有字）。**設計**：`MapDxfRasterizer` 新增文字點陣化接縫 `MapDxfTextRenderer(MapDxfText, heightPixels) → MapDxfTextBitmap(Width, Height, Coverage, OffsetX, TopY)`，`Render(..., MapDxfTextRenderer? textRenderer = null)`；`DrawText` 遇非 ASCII 且有點陣化器時整段交給它，再以 `BlitBitmap` 依旋轉角逐格蓋章（`Canvas.Dot`）；引擎回 null 或沒接縫時退回舊行為（只畫 ASCII）。桌面端 `Services/DxfTextRenderer.cs`（GDI+）：字型優先序 `Microsoft JhengHei`→`Microsoft YaHei`→`SimSun`→`PMingLiU`（都沒有回 null，不畫方框）、`GenericTypographic`＋`AntiAliasGridFit`、逐行 `\n`、依對齊算相對錨點位移、GDI+ 例外回 null 不讓整張圖匯不進來；`MapEditorWindow.AddDxfMap` 傳入 `textRenderer: Services.DxfTextRenderer.Render`。**守門**：`MapDxfTextTests` 新增 3 條（有點陣化器時非 ASCII 畫出墨點、點陣化器回 null 時不畫、點陣依旋轉角旋轉；突變：關掉非 ASCII 分支 → 2 條紅）、`MapDxfImportContractTests` 新增 1 條（`AddDxfMap` 傳入 `DxfTextRenderer.Render`、渲染器含字型優先序與例外退回；突變：拿掉 `textRenderer:` → 紅）。實機驗證：GDI+ 渲染「會議室」得 79×20 點陣（446 墨點）、整條管線 512×165 圖 3252 墨點、無接縫時 0 墨點；旋轉 90° 變成直向（38×140）、兩行 `\n` 高度 61px。`Shared.Tests` 709/709、`App.Tests` 984/984、App Release build 0 警告 0 錯誤。殘留：非 Windows 或無中文字型的機器退回只畫 ASCII。 |
| **1-3 殘留：DXF MTEXT 換行（`\P`）多行繪製** | 2026-12-16 | **事實**：MTEXT 的 `\P` 是換行，原本被轉成空白擠成一行（多行備註在平面圖上變成一長串、超出房間範圍）。**設計**：`CleanMText` 的 `\P` 改輸出 `\n`（`MapDxfText.Text` 可含換行）；`MapDxfRasterizer.DrawText` 依 `\n` 分行、行距＝字高＋2 格字元格，逐行算墨跡寬度與水平對齊，垂直對齊以整塊文字為準（底部／居中／頂部；單行時位移與舊版相同）；`Measure` 以最長一行乘 0.7、高度乘 `1 + (行數-1)*1.3`。**守門**：`MapDxfTextTests` 更新既有 MTEXT 分段測試為 `"ROOM\n101 2F"`、新增 `MTEXT的換行會畫成多行`（墨跡高度 > 單行 1.5 倍、頂端落在錨點；突變：`\P` 改回空白 → 2 條紅，已還原）。`Shared.Tests` 706/706。 |
| **1-3 殘留：DXF MTEXT 附著點（71）** | 2026-12-16 | **事實**：`MTEXT` 的群組碼 71 是附著點（1 左上、2 中上、3 右上、4 左中、5 正中、6 右中、7 左下、8 中下、9 右下），DXF 預設是 1（左上）——文字掛在插入點下方；原本一律照 TEXT 的左下角畫，每段 MTEXT 都往上偏了一個字高。**設計**：`AddText` 對 `MTEXT` 讀 71（缺省 1、超出 1–9 視同 1），換算成與 TEXT 相同的 `HorizontalAlign`／`VerticalAlign`（1/4/7→左、2/5/8→中、3/6/9→右；1/2/3→頂、4/5/6→中、7/8/9→底）；TEXT 的 72／73＋11／21 路徑不變。**守門**：`MapDxfTextTests` 新增 2 條（71 換算、預設左上附著墨跡頂端落在錨點；突變：缺省改 7 → 2 條紅，已還原）。`Shared.Tests` 705/705。 |
| **CI 偶發紅：共用診斷日誌的兩個測試** | 2026-12-16 | ①`QctekAccountApiTests.帳號端點的查詢不會把base64帳密寫進診斷日誌`：`File.ReadAllTextAsync` 以 `FileShare.Read` 開 `%TEMP%\helivms-qctek.log`，碰上其他測試類別正在 `AppendAllText`（Write）就 sharing violation；改以 `FileShare.ReadWrite | FileShare.Delete` 讀。②`BoundedFileLogTests.日誌被別人佔用時會重試而不是直接丟掉`：用 `await Task.Delay(40)` 放行獨佔檔，續行要排進執行緒池，CI 滿載時晚到 >180ms，重試 4 次（20／40／60ms）已放棄（實測檔案只剩 `first`）；改在測試執行緒 `Thread.Sleep(40)` 後同步 `Dispose`，append 跑在專屬 `Thread` 上以 `Join(5s)` 等（xUnit1031 不允許 `.Wait()`）。兩者皆為測試端競態，不動產品碼。`Api.Tests` 380/380、`App.Tests` 983/983。 |
| **2-2 補：服務指到不同執行檔時提示重新安裝** | 2026-12-16 | **事實**：現場服務裝在開發目錄副本（`src\HeliVMS.App\bin\Release\net10.0-windows\agent\HeliVMS.Agent.exe`），發佈目錄更新後服務仍跑舊版，而設定中心只顯示「執行中」。**設計**：`AgentServicePlan.ConfigArgs()`（`sc qc`）＋`ParseBinaryPath`（讀 `BINARY_PATH_NAME`、去引號）＋`IsDifferentExecutable`（任一邊讀不到不誤報）；`AgentServiceControl.QueryBinaryPathAsync()` 走不提升的 `RunDirectAsync`；`SettingsWindow.RefreshAgentServiceStatusAsync` 在服務已安裝且 `AgentServiceExecutablePath()` 存在時比對，不同就附加 `Settings.AgentServicePathMismatch`（三語）。**守門**：`AgentServicePlanTests.服務設定會解析執行檔路徑並判斷是否與目前程式不同`、`AgentServiceSwitchContractTests.服務指向不同執行檔時會提示重新安裝`（突變：拿掉 `QueryBinaryPathAsync` 呼叫 → 紅，已還原）、三語文案清單新增該鍵。 |
| **DPAPI 密文解不開時不再當成密碼送出** | 2026-12-16 | **事實**：`DeviceRepository.SafeUnprotect` 解密失敗時原樣回傳（為了相容舊版明文密碼）；但若字串本身是解不開的 DPAPI 密文（換 Windows 帳號、跨機器搬 DB），它會被當成密碼送給攝影機——現場 12 路 401 的畫面與稽核都像「密碼錯了」，真正原因是「這個行程解不開」。**設計**：`SafeUnprotect` 失敗時若字串以 DPAPI blob 開頭（`AQAAANCMnd8BFdERjHoAwE/Cl+sB`）回空字串，其餘（舊版明文）照舊原樣回傳；呼叫端（`GetRtspCredentials`／`RtspStreamResolver`）拿到空密碼就退回裸位址，不再送 Base64 亂碼。**守門**：`DeviceSecretMigrationTests` 新增 2 條（解不開的 DPAPI 密文回空字串、舊版明文仍原樣回傳；突變：一律回原字串 → 紅，已還原）。`Storage.Tests` 全綠。 |
| **1-3 殘留：DXF TEXT 對齊（72／73＋11／21 對齊點）** | 2026-12-16 | **事實**：`TEXT` 的 72（水平：0 左／1 中／2 右／4 正中）與 73（垂直：0 基線／1 底／2 中／3 頂）非 0 時，DXF 規格以 11／21 的對齊點定位（10／20 的插入點不參與放置）；原本一律畫在 10／20 左下角，置中的房間標註整段往右上偏。**設計**：`MapDxfText` 多帶 `HorizontalAlign`／`VerticalAlign`（預設 0）；`AddText` 在 72／73 非 0 且有 11／21 時改用對齊點；`TransformFigure`／`Measure` 同步（量測邊界依對齊往左／往下延伸）；`MapDxfRasterizer.DrawText` 以墨跡寬高（`((n-1)*Advance+GlyphWidth)*cell`、`GlyphHeight*cell`）算偏移：置中 `-w/2`、靠右 `-w`、垂直居中 `-(h-cell)/2`、頂部 `-(h-cell/2)`。**守門**：`MapDxfTextTests` 新增 5 條（對齊碼非零改用 11／21、對齊碼為零仍用插入點、置中＋垂直居中墨跡以錨點為中心、靠右右緣落在錨點、靠左左緣落在錨點；突變：垂直居中改 0 → 置中測試紅；`aligned = false` → 置中／靠右測試紅，皆已還原）。`Shared.Tests` 702/702。殘留：非 ASCII 文字仍不畫。 |
| **服務讀不到裝置密碼（DPAPI CurrentUser→LocalMachine）＋密碼修正後重開錄影** | 2026-12-16 | **事實**：服務（LocalSystem）重啟後 12 路全 `DESCRIBE failed: 401 Unauthorized`；`devices.password_encrypted` 是舊版 CurrentUser 範圍密文，LocalSystem 解不開 → `SafeUnprotect` 退回原密文（Base64）當密碼。**設計**：`DeviceRepository.ReencryptSecretsToLocalMachine()`（能解舊密文就改以 LocalMachine 重新封裝寫回，解不開的列原樣保留；`MainWindow.OnLoaded` 啟動時呼叫，失敗不影響啟動）；`RecordingScheduler` 新增 `_activeUrls`，每輪調和比對實際 RTSP URL，變更就收掉舊錄影機重開（否則 `RtspUrl` 只在 `StartAsync` 解析一次，改密碼後停滯重試仍拿舊密碼）。**守門**：`DeviceSecretMigrationTests` 3 條、`DeviceSecretScopeContractTests` 2 條、`RecordingSchedulerTests.攝影機密碼變更後下一次調和會用新憑證重開錄影`（突變：改寫成原密文／拿掉 `OnLoaded` 呼叫／`urlChanged = false` 皆紅，已還原）。`Storage.Tests` 1542/1542、`Recording.Tests` 510/510、`App.Tests` 982/982（不含 `SolutionCoverageTests`）。現場已把 `C:\HeliVMSData\index.db` 的 23 台裝置密碼改寫完成（`reencrypted=23`）。 |
| **NTP 校時把時鐘設到錯的時間（SYSTEMTIME 漏 `Day`）** | 2026-12-16 | **事實**：2026-12-16 現場稽核看到 `ntp.clock_set_utc=2026-12-16T14:02:28Z`（實際 UTC 約 05:02，快 9 小時），之後每 2–3 分鐘 `ntp.clock_error=參數錯誤。`，錄影在 14:02、14:21、14:49 等時間點反覆重啟，`recording.ownership_lost` 連發。**根因**：`SystemClock.ToSystemTime`／`SystemTime` 只有 7 個 `ushort`（14 位元組）——漏了 `wDay`，`SetSystemTime` 讀到的是整排位移的欄位（`wDay←Hour`、`wHour←Minute`、`wMinute←Second`、`wSecond←Millisecond`），毫秒 ≤59 時「成功」但把時鐘設成錯的日期時間，毫秒 >59 時 `wSecond` 超出 0–59 → `ERROR_INVALID_PARAMETER`（參數錯誤）。**設計**：補上 `Day` 欄位（8 個 `ushort`＝16 位元組）並在 `ToSystemTime` 填入 `Day`；`SystemTime` 與 `ToSystemTime` 改 `public` 讓測試釘住佈局與轉換（呼叫端 `TrySetUtcNow` 不變）。**守門**：`HeliVMS.Storage.Tests/SystemClockTests`（3 條：結構大小 16 與八欄位移 0/2/4/6/8/10/12/14 符合 Win32 `SYSTEMTIME`、轉換會把日期中的日放進 `Day`、欄位值互不相同時不互相位移；突變：拿掉 `Day = (ushort)utc.Day` → 2 條紅、把 `Day` 與 `Hour` 欄位對調 → 佈局測試紅，皆已還原）。`Storage.Tests` 1539/1539。**部署**：現行服務二進位仍是舊版（未提升權限無法重啟服務），需以管理員重新發佈並重啟 `HeliVMS.Agent` 後才生效。 |
| **1-1 段起點錨定** | 2026-12-15 | `SegmentRecorder` 加 `-progress pipe:1 -nostats`、以 `SegmentProgress.TryReadElapsedSeconds` 讀 muxer 自己的內容時鐘，起點 = 讀到進度的時刻 − 內容時鐘（夾回啟動時刻）；`SegmentRepository.AnchorStart` 即時改寫 **tmp** 列的 `start_time`，`RecordOneSegmentAsync` 以錨定值貫穿 `FinalizeSegment`、延後收尾與 `TryCompleteMovedSegment`。舊行為（無進度輸出）退回啟動時刻。守門：`SegmentProgressTests`、`段起點會錨定在第一張影格到達的時刻`、`沒有進度輸出時起點退回啟動時刻`、`進度修正不會把起點推到錄影開始之前`、`進度寫到stdout而統計不留在stderr`、`AnchorStart只會搬動暫存中的段`、`AnchorStart寫入的值與BeginSegment同一種格式`（突變：不套用錨定／不夾回／UPDATE 去掉 `status='tmp'` 皆紅）。已知殘留：`RecordingDiskImporter` 仍由 `seg-HHmmssfff` 檔名推起點。 |
| **1-2 多面鏡像牆** | 2026-12-15 | `WallMirrorWindow(int index)` 帶序號，每面記 `wall.mirror.{i}.split/group/screen`（第 0 面沿用舊鍵）；「＋」在任一牆右上角開下一面（沒有空閒非主螢幕就收起按鈕），`wall.mirror.count` 記住開幾面並於開機（ApplicationIdle）還原；派置集中到 `HeliVMS.Shared.MirrorWindowPlanner`（記住的 `DeviceName` 優先、重複讓開、拔螢幕遞補、沒有空位就關窗、上限 4），主視窗在 `ReapplyScreenAssignments` 一次重排全部窗；`OnCellFrame`／`PushMirrorBadges` 逐面 fan-out，解碼執行緒讀 `_mirrorSnapshot` 換手快照；設定頁勾選＝還有沒有鏡像牆，取消收掉每一面，關機不寫 count。守門：`MirrorWindowPlannerTests`（9 條）、`WallMirrorContractTests`（10 條；突變：`OnCellFrame` 改 `_mirrors.Take(1)` 紅、移除 `ReplanMirrorWindows()` 紅）。三螢幕目視待操作員。 |
| **1-3 地圖 DXF 匯入** | 2026-12-15 | `HeliVMS.Shared` 新增 `MapDxfDocument`／`MapDxfParser`／`MapDxfRasterizer`：ASCII DXF 取 LINE／LWPOLYLINE／舊式 POLYLINE＋VERTEX／CIRCLE／ARC 與 BLOCK＋INSERT（旋轉、等比例縮放、鏡射、圖塊陣列、遞迴巢狀，深度上限 16、展開圖形上限 50 萬），邊界由實際圖形量測並對退化軸對稱撐開，`$INSUNITS` 換算「每單位公尺」（0＝未宣告→比例尺未標定，不猜公尺），投影長邊固定 2048 px、留白 8 px、Y 軸翻轉，點陣化為白底深灰線（線寬 2、Bresenham）。`MapEditorWindow.OnMapAddClicked` 遇 `.dxf` 走 `AddDxfMap`：解析→投影→點陣化→`SavePng`（WPF `PngBitmapEncoder`，BGRA32）→`AddMap`→有宣告單位時 `SetMapScale(id, MetersPerUnit / PixelsPerUnit)`；解析錯誤顯示 `Settings.MapDxfFailed`（含行號訊息），建列失敗刪掉剛寫的 PNG。`Settings.MapFileFilter` 三語加 `*.dxf`。守門：`MapDxfParserTests`（25 條：線段／閉合旗標／bulge 近似／圓弧邊界與跨 0°／圖塊旋轉縮放／缺圖塊跳過／遞迴圖塊／鏡射弧方向／單位換算 6 組／退化邊界／投影長邊／每像素公尺／二進位 DXF／截斷行號／非整數群組碼／無圖形／不支援圖形計數）、`MapDxfRasterizerTests`（12 條：尺寸／線落點／Y 翻轉／線寬 1・2・4／四周留白／閉合線／弧只畫掃過段／整圓四方位／線寬越界），`MapDxfImportContractTests`（9 條：三語 filter、`.dxf` 分支、解析→投影→點陣化→存檔→建列、單位換算除法、未宣告不設比例尺、錯誤處理、建列失敗刪檔）。突變驗證：`YToPixel` 不翻轉 → `圖片上下翻轉以對應DXF的Y軸` 紅；停用 INSERT → `圖塊插入會展開並套用旋轉與縮放` 紅；還原後 37/37 綠。`Shared.Tests` 632/632、`App.Tests`（MapDxf＋WpfI18n）144/144、`Storage.Tests` I18n 9/9。App `verify-bin` 建置 0 警告 0 錯誤。地圖編輯器匯入目視待操作員。 |
| **1-4 Web 後端 RBAC** | 2026-12-15 | `HeliVMS.WebApi.WebRbac`（純函式政策）＋`WebRbacMiddleware`（排在 `ApiKeyAuthMiddleware` 之後、`LicenseGateMiddleware` 之前）：`ApiKeyAuthMiddleware` 認可帳號工作階段時把 `AccountSession` 放進 `HttpContext.Items[WebRbac.SessionItemKey]`（API 金鑰不設，維持完全權限；`HELIVMS_API_KEY_DISABLED=1` 亦同）；非 admin 角色（含未知／空白，fail-closed）的 POST／PUT／PATCH／DELETE 在 `/api/*` 回 403 `{error:"forbidden", role, requiredRole:"admin"}`；唯讀角色例外逐條列在 `ViewerPostPaths`（`/api/events/search/semantic`、`/api/clip/search`、`/api/search/fuse`、`/api/image-search`、`/api/evidence/verify`）與 WHEP 會話（`POST /api/stream/{整數>0}/whep`、`DELETE /api/stream/whep/{id}`）；GET／HEAD 一律放行；`/api/accounts/authenticate`、`logout` 是開放路徑，不受閘門影響。SPA：`lib.js` 新增 `errorLine(info, status, fallback)` 把 403 `forbidden` 換成 `state.forbidden`（`ptzReport`／PTZ 連線／IO 繼電器／匯出建立／設定儲存五處改用它），`i18n.js` 兩語系加 `state.forbidden`。守門：`WebRbacTests`（62 條：政策表 23 條寫入拒絕／6 條可讀／5 條 POST 查詢放行／4 條 WHEP 放行／7 條例外不外溢／admin 4／未知角色 3／API 金鑰 1／大小寫 2；端到端 7 條：viewer PUT 403 且回應含 forbidden/role/requiredRole、viewer POST 與 DELETE 403、viewer GET 200、viewer 查詢與 WHEP 建立（404）與關閉（204）、admin 與 API 金鑰 200、登出後 401 不是 403、登入端點 401 不是 403）；`lib.test.js` 的 `errorLine`。突變驗證：拿掉 `WebRbacMiddleware` 註冊 → `viewer改設定會回403並說明需要管理員` 紅（拿到 200）；從 `ViewerPostPaths` 拿掉 `/api/search/fuse` → `viewer仍然可以查詢與建立觀看會話` 紅（拿到 403）；還原後 62/62 綠。`Api.Tests` 371/371、SPA vitest 403/403。 |
| **1-5 Web 即時監看音軌** | 2026-12-15 | `LiveEncodeOptions`：`AudioPayloadType = 97`、`AudioEncoder = libopus`、`BuildAudioOutputArguments(audioTarget)`（`-map 0:a:0 -vn -c:a libopus -b:a 64k -application lowdelay -frame_duration 20 -ar 48000 -ac 2 -f rtp -payload_type 97`），`BuildArguments(rtspUrl, rtpTarget, audioTarget = null)` 只有在有音訊目標時才加第二個輸出。`AudioPresenceProbe`（ffprobe `-rtsp_transport tcp -select_streams a -show_entries stream=codec_type -of csv=p=0`，5 秒逾時，任何失敗回 false）：沒有麥克風卻帶 `-map 0:a:0` 時 ffmpeg 會以「Output file does not contain any stream」整個結束（實測 `0:a:0?` 也一樣），所以先問再組參數；`LivePublisher.AudioTarget` + 可注入的 `probeAudio`。`RtpIngest(expectedPayloadType)`：音訊 ingest 用 97，與視訊 96 互不混收。`ChannelRuntime` 多一條 `_audioIngest`（`OnAudioPacket` 不參與首包就緒判定）、`_audioSink`；`LiveStreamService.ForwardAudio` 走獨立入口；`ChannelLiveStatus.AudioPackets`、狀態端點加 `audioPackets`／`audioCodec`。`WhepPeer`：`WhepCodec.Opus`（opus/48000/2，111）、只在 offer 有 `m=audio` 時 `AddAudioTrackIfOffered`（RFC 3264：answer 的 m-line 數量必須與 offer 一致，舊 SPA 會被多出的 m=audio 拒絕整份 answer）、`AudioPayloadType`（0＝對端沒要，`ForwardAudio` 是 no-op）、`WhepPayloadType.OffersMedia` 與 `FromAnswerSdp(sdp, media, codec)`（`m=audio 0` 被拒絕回 null）。SPA：`live.js` 加 `addTransceiver('audio', { direction: 'recvonly' })`；`index.html` 工具列「聲音」鈕（`#live-sound`、`aria-pressed`、`data-i18n="action.sound"`）；`app.js` `setLiveSound` 套用到格線與截圖頁的 `<video>`（預設靜音）；`i18n.js` 兩語系 `action.sound`。守門：`WhepAudioTests`（10 條：無音訊目標不產生第二輸出／有音訊目標多一個 Opus RTP 輸出（順序與選項）／answer 取 Opus PT／`m=audio 0` 回 null／沒有音訊 m-line 回 null／ffprobe 同目錄優先／探測失敗視為沒有音軌／有要求音訊的瀏覽器協商出 Opus 軌（真的 SIPSorcery，音訊 m-line 必須 sendonly＋opus/48000/2＋可連上＋`ForwardAudio` 不丟例外）／沒有要求音訊的瀏覽器仍然只有視訊（`AudioPayloadType == 0`）／真的 ffmpeg 把 Opus 送進音訊 ingest（選項取自 `BuildAudioOutputArguments`））；`LiveStreamServiceTests.音訊轉送只送給該通道的觀看者`；`live.test.js` 改為兩條 transceiver 皆 recvonly；`app.a11y.test.js` 聲音鈕契約。突變驗證：`NegotiateAsync` 不加音訊軌 → `有要求音訊的瀏覽器會協商出Opus軌` 紅（answer 音訊段沒有 `a=sendonly`，SIPSorcery 自回的 recvonly m-line 不是我們的軌）；`BuildArguments` 忽略 `audioTarget` → `有音訊目標時會多一個OpusRtp輸出` 紅；還原後 10/10 綠。`Rtc.Tests` 168/168、`Api.Tests` 371/371、`Media.Tests` 198/198（ffmpeg 選項字面值守門含新增的 `-select_streams`／`-show_entries`／`-of`）、SPA vitest 404/404。實聽與實機麥克風待操作員。 |
| **1-1 殘留：連續錄影時區與匯入起點** | 2026-12-15 | ①`ContinuousSegmentRecorder.BuildStartInfo` 設 `psi.Environment["TZ"] = "UTC"`：ffmpeg `-strftime 1` 用行程本地時區命名，而小時資料夾是 UTC（`hourStart = _clock()`）；不設時 UTC+8 機器上 `seg-155950` 會落在 UTC 07 的資料夾，`StartOfLiveFile` 當 UTC 解析得到 +8 小時的未來時間，且它與檔案建立時刻的 ±10 秒交叉檢查會失敗、把正確的建立時刻丟掉。②`RecordingDiskImporter.PreferCreatedUtc(parsedUtc, createdUtc)`：檔名推得時間與 `FileInfo.CreationTimeUtc` 相差 < 10 秒（`CreationTimeToleranceSeconds`，與 `StartOfLiveFile` 同一口徑）時採用建立時刻（`seg-HHMMSS` 沒有毫秒，建立時刻正是 muxer 開檔那一刻），差很遠（複製／FAT／網路磁碟）維持檔名時間。守門：`ContinuousSegmentRecorderTests.行程環境的時區固定為UTC`（突變：拿掉 TZ 設定 → 紅）、`ffmpeg的strftime會照TZ環境變數命名`（真的 ffmpeg，`TZ=XYZ-5` 必須產出 UTC+5 檔名，證明 TZ 在這台機器上真的有效）、`RecordingDiskImporterTests.檔名只有秒級時以建立時刻補上毫秒`（突變：`PreferCreatedUtc` 一律回 parsed → 紅）、`建立時刻與檔名差很遠時維持檔名時間`。`Recording.Tests` 509/509、`Storage.Tests`（importer）23/23。既有本機已錄的連續段（舊檔名為本地時間）仍維持檔名推得的時間，不回溯改寫。 |
| **1-4 殘留：SPA 唯讀閘門** | 2026-12-15 | `lib.js` 新增 `isReadOnly(session)`（有 session 且 `!canAct(role)`；API 金鑰沒有 session 不受限；未知角色視為唯讀，與後端 fail-closed 同向）。`app.js` 的 `applyRoleGate()` 在 `wire()` 開頭呼叫：停用 `ptz-stop`／`ptz-home`／`ptz-preset-save`／`ptz-preset-update`／`ptz-preset-goto`／`ptz-preset-delete`、`#ptz-pad` 內全部按鈕、`export-form`／`settings-form` 的送出鈕、`#io-outputs` 的 `[data-io-relay]`（`renderIoOutputs` 依 `readOnly` 加 `disabled`，插值走 `esc()` 以過 security 契約），並在 `ptz-msg`／`io-msg`／`export-msg`／`settings-msg` 顯示 `state.readOnly`（唯讀帳號：只能檢視，三語中英）；`switchIoRelay` 開頭 `if (readOnly) return;`。守門：`lib.test.js` 的 `treats only non-admin sessions as read-only`（突變：`isReadOnly` 一律回 false → 紅）、`app.a11y.test.js` 的 `disables write controls for read-only sessions`（突變：`wire()` 不呼叫 `applyRoleGate()` → 紅）。SPA vitest 406/406。 |
| **診斷日誌被佔用時重試（CI 偶發紅）** | 2026-12-16 | `BoundedFileLog.Append` 對 `IOException`／`UnauthorizedAccessException` 重試 4 次（20／40／60ms 退避）才交給 `onError`：多條連線與多個測試類別共用同一份 `%TEMP%\helivms-*.log`，舊寫法一次分享違規就把那一行吞掉（CI 上 `QctekAccountApiTests.帳號端點的查詢不會把base64帳密寫進診斷日誌` 因此偶發紅：刪掉日誌後那一次 append 撞到別的類別在寫）。守門：`BoundedFileLogTests.日誌被別人佔用時會重試而不是直接丟掉`（突變：改回一次就放棄 → 紅）。`App.Tests` 980/980。 |
| **2-2 補：Agent 要自己的 ffmpeg\** | 2026-12-16 | 服務以 LocalSystem 跑（工作目錄 `C:\WINDOWS\system32`、PATH 沒有登入使用者的 scoop／PATH），`HeliVMS.Agent.exe` 在 `agent\` 子資料夾旁又沒有 `ffmpeg\` → `FfmpegLocator` 找不到 ffmpeg，每一路都 `recording.stalled`（`Win32Exception (2): 無法啟動 'ffmpeg'… 系統找不到指定的檔案`）→ 索引沒有新段、`D:\HeliVMSRecordings` 是空的。修正：把 `ffmpeg\`（ffmpeg.exe／ffprobe.exe）放進 `agent\ffmpeg\`（`FfmpegLocator` 第一順位是 `<AppContext.BaseDirectory>\ffmpeg\`），`scripts/publish-desktop.ps1` 發佈時一併複製到 `$agentOutput\ffmpeg`。守門：`AgentServiceSwitchContractTests.服務執行檔會找agent子資料夾且發佈腳本會發佈Agent` 加比對 `Join-Path $agentOutput 'ffmpeg'`。 |
| **2-2 補：非管理員按服務鈕跳 UAC** | 2026-12-16 | 以前非管理員按「安裝／啟動／停止／卸載」直接跑 `sc.exe` → 回 5（需要管理員身分執行）。現在 `AgentServiceControl.RunAsync`：已提升 → 直接跑（`ArgumentList`、可導向輸出）；未提升 → `ProcessStartInfo.Verb = "runas"` 跳 UAC（`WindowStyle = Hidden`），使用者按「是」才執行、按「否」回 1223 → `AgentServiceFailure.Cancelled`（不是失敗）。`sc query`（`QueryAsync`）走 `RunDirectAsync`，不跳 UAC。`SettingsWindow`：Cancelled 顯示「已取消（未取得管理員確認）」、無輸出時只顯示代碼（`Settings.AgentServiceFailedNoDetail`）。守門：`AgentServicePlanTests`（1223→Cancelled）、`AgentServiceSwitchContractTests.非管理員時用UAC提升且查詢不跳UAC`（突變：`Verb = "runas",` 改成 `"open",` → 紅；第一版比對被註解的 `<c>Verb = "runas"</c>` 滿足而假綠，已改成比對整句指派）。`App.Tests` 979/979。**1056（已在執行中）／1062（已停止）不是失敗**（2026-12-16 補）：`AgentServiceFailure.AlreadyRunning`→顯示「服務已在執行中（由服務錄影）」、`NotRunning`→「服務已經停止（由桌面錄影）」（三語 2 鍵；突變：1056 改 `Unknown` → 紅）。 |
| **2-2 補：Agent 執行檔要跟著發佈** | 2026-12-15 | 桌面發佈不含 `HeliVMS.Agent.exe`（`scripts/publish-desktop.ps1` 只發佈 App），設定中心安裝服務時 `binPath` 會指到不存在的檔案（`sc create` 成功、啟動回 error 2）。修正：發佈腳本加一段把 `src/HeliVMS.Agent` 自包含發佈到 `<輸出>\agent\`；`SettingsWindow.AgentServiceExecutablePath` 先找桌面同目錄、再找 `agent\`；`OnInstallAgentServiceClicked` 找不到執行檔就顯示 `Settings.AgentServiceAgentMissing`（三語）而不是建服務。守門：`AgentServiceSwitchContractTests.服務執行檔會找agent子資料夾且發佈腳本會發佈Agent`＋安裝 handler 的 `File.Exists(exe)` 檢查（突變：守衛改成 `if (false)` → 紅）。`App.Tests` 978/978。 |
| **2-2 Windows Service 錄影切換（入口）** | 2026-12-15 | `HeliVMS.Shared/AgentServicePlan.cs`（純）：`InstallArgs`（`binPath=`／`start=` 後面的空白是 sc 的語法，路徑是獨立參數）、`UninstallArgs`／`StartArgs`／`StopArgs`／`QueryArgs`／`DescribeArgs`、`ParseQuery`（只看 `STATE` 後的數字：1 停止／4 執行中／2·3·5·6·7 未定；1060＝未安裝；讀不懂回 `Unknown`）、`ClassifyExitCode`（5＝需要管理員、1073＝已存在、1060＝未安裝、1062＝未啟動）、`StatusKey`。`HeliVMS.App/Services/AgentServiceControl.cs`：`sc.exe` 以 `ArgumentList` 逐項傳參數（含空白的路徑與 `binPath=` 同時正確）。`SettingsWindow` 新增「Windows 服務」卡片（安裝／卸載／啟動／停止／重新查詢＋狀態列，載入時非同步查一次）；「切換誰錄」＝啟動／停止服務（租約仲裁：服務優先序 2 搶下桌面 1，停止後桌面下一輪接管），沒有第三個開關。三語 17 個鍵。守門：`AgentServicePlanTests`（4 條；突變：`binPath=` 少等號 → 紅）、`AgentServiceSwitchContractTests`（3 條：XAML 入口、`AgentServicePlan` 呼叫、`ArgumentList`、三語齊備）。`Shared.Tests` 4/4、`App.Tests` 969/969（除本機 `SolutionCoverageTests`）。殘留：實機以管理員驗「安裝→啟動→關閉桌面仍錄」。 |
| **2-3 智慧牆多螢幕拼接（解碼接線）** | 2026-12-15 | `SmartwallPlacement` 多帶 `Tile`（方塊在畫布上的整塊矩形）供比例裁切；`Services/SpliceFeed.cs`：一個頻道一條 `RtspClient`（子碼流優先、`decode.hwaccel` 設定）＋共用 `WriteableBitmap`＋各螢幕的 `ImageBrush` 清單；`SpliceWallHost` 開版面時為每個頻道建 feed、`FrameDecoded` 切回 UI 執行緒 `WritePixels`、任何一面關閉即 `CloseAll`（收視窗＋`DisposeAsync` 解碼）；`SpliceWallWindow.Render` 以 `ImageBrush{ViewboxUnits=RelativeToBoundingBox, Viewbox=Source/Tile}` 裁自己那一半。守門：`SmartwallSpliceWiringContractTests.拼接牆每個頻道只解一次並用比例裁切`（突變：`ViewboxUnits` 改成 `Absolute` → 紅；測試比對整句指派，避免被說明註解的型別名滿足）。`App.Tests` 974/974（除本機 `SolutionCoverageTests`）、`Shared.Tests` 拼接 16/16。殘留：雙螢幕實機目視。 |
| **2-3 智慧牆多螢幕拼接（接線）** | 2026-12-15 | `HeliVMS.Shared/SmartwallSplicePlan.cs`（`SmartwallTileInput`／`SmartwallPlacement`／`SmartwallScreenOutput`；`CanvasOf`＝螢幕外接矩形、`Plan`＝版面→每面螢幕的來源／目的矩形，輸出依螢幕序號與列欄編號穩定排序，只列有方塊的螢幕）。`HeliVMS.App/SpliceWallWindow.xaml(.cs)`：一面螢幕一個無邊框視窗，`Render` 依 `Dest` 放方塊（Canvas.SetLeft/Top），`PlaceOn` 用螢幕矩形定位，✕ 與 Esc 關閉。`Services/SpliceWallHost.cs`：`ScreensNow()` 取 `Screen.AllScreens` 的 `Bounds`（整面螢幕，非工作區）、`OpenLayout` 讀版面＋方塊→`SmartwallSplicePlan.Plan`→每面開一個視窗（重開先 `CloseAll`）。`SmartwallWindow` 新增「拼接輸出」按鈕（`SpliceWallButton`→`OnSpliceWallClicked`）並在關窗時 `CloseAll`；三語鍵 `Smartwall.SpliceWall`／`SpliceWallOpened`／`SpliceWallEmpty`。守門：`SmartwallSplicePlanTests`（6 條：跨兩台各半、單台、上下堆疊、空版面、輸出順序、非法輸入；突變：`byScreen` 固定 key 0 → 2 條紅）、`SmartwallSpliceWiringContractTests`（4 條：按鈕與 handler、`SpliceWallHost.OpenLayout(`、`Bounds` 與 `SmartwallSplicePlan.Plan`、✕/Esc、三語；突變：handler 拿掉 `OpenLayout(` → 紅）。`Shared.Tests` 16/16（拼接）、`App.Tests` 973/973（除本機 `SolutionCoverageTests`）。殘留：拼接牆只畫方塊位置與頻道名（智慧牆各格解碼未接）；雙螢幕實機目視待操作員。 |
| **2-3 智慧牆多螢幕拼接（幾何模型）** | 2026-12-15 | `HeliVMS.Shared/SmartwallSplice.cs`：`SmartwallScreen(Index, DeviceName, X, Y, Width, Height)`／`SmartwallRect`／`SmartwallScreenSlice(ScreenIndex, SourceX, SourceY, Width, Height, DestX, DestY)`；`ValidateScreens`（負座標／零或負尺寸／重複序號／任兩面重疊一律 `ArgumentException`，訊息指出哪兩面重疊）、`CellRect`（網格方塊→拼接畫布像素矩形，越界與非法格數擋下）、`Slice`（方塊切成每面螢幕的來源與目的矩形，依螢幕序號排序，半開區間、只擦到邊界不算）、`SliceTile`（`CellRect`→`Slice`）。守門：`SmartwallSpliceTests`（10 條：跨左右兩台各半、單台、網格跨兩欄、上下堆疊、不在螢幕上／只擦邊界、三台只切碰到的、負座標、重疊、零尺寸與重複序號、網格越界）。突變驗證：`Overlaps` 恆 false → `重疊的螢幕會被擋下` 紅；`SourceX` 用 `left - screen.X` → 3 條紅；還原後 10/10 綠。`Shared.Tests` 全綠。殘留：實際跨螢幕牆面視窗（把切片畫到兩台實體螢幕上）待有雙螢幕的機器。 |
| **2-4 多路同步倒轉（A2 決策 A）** | 2026-12-15 | `PlaybackReversePump` 新增 `GroupArrived(paneInstants, targetUtc, toleranceSeconds)`（每一格都顯示到落點附近才算到齊；`null`＝還沒有影格）、`WaitSeconds(tolerance)`（至少 2 秒、總覽牆沿用 30 秒容差）與 `ShouldGiveUp(beats, tolerance)`。`PlaybackWindow.OnReverseTick`：節拍閘在主畫面之外再問 `PanesArrived(playheadUtc)`（判準與 `GroupInstant` 同一份：`StartedAtUtc is null` 才算有影格；沒有 session 的格不算未到），容差與等待上限都取自 `ToleranceForBudget(PaneBudget())`；`SyncPanes` 倒轉時把 `PlaybackSyncPlanner.ShouldRestart` 停掉（否則每 150ms 就把等關鍵影格的格重開，畫面永遠起不來）並以 `compensate: !_reversing` 呼叫 `PlayPane`（倒轉是「停著等每一格到齊」，補啟動延遲會讓每一格超前落點）。守門：`PlaybackReversePumpTests.多路同步倒轉要等每一格都到齊才再退一步`、`倒轉等待上限沿用版面容差`、`PlaybackReverseSyncContractTests`（2 條；突變：`OnReverseTick` 的 `PanesArrived(` 改名 → 紅、`GroupArrived` 的容差判定放寬 → 純函式測試紅）；既有 `PlaybackReverseContractTests` 的放棄門檻改指 `ShouldGiveUp(_reverseSkippedBeats, waitSeconds)`。`Shared.Tests` 9/9（倒轉）、`App.Tests` 966/966（除本機 `SolutionCoverageTests` 的未入版控 `Tools/`）。 |
| **2-1e `PlaybackWindow` 只認 `IPlaybackSource`** | 2026-12-15 | `PlaybackWindow` 建構式新增 `IPlaybackSource? playbackSource = null`（預設 `new LocalPlaybackSource(_segments)`，刻意不帶對帳器——`ReconcileSegments` 要的 `Missing`／`Unverified` 計數只有它算得出來）；三條列段路徑（`LoadSegments`／`SegmentsForDay`／`LoadPaneSegments`）改走 `ListSourceSegments` → `_source.ListAsync`，再以 `ToSegmentRecord` 轉回 `SegmentRecord`（長度未知時 `DurationSec`／`EndUtc` 保持 null，維持 10 秒 fallback）；開流 `CreateSession` → `OpenSourceStream` → `_source.OpenAsync`（解碼器只吃 `LocalPath`，來源開不了時照舊交給 `PlaybackSession` 回報失敗）；收檔 `DisposeQuietly` → `_source.CloseAsync`（不 await，UI 收尾路徑）。corrupt 段的提示列改問新增的 `SegmentRepository.ListCorruptByRange`（只回 corrupt 列＋索引讀取錯誤原因），`PlaybackWindow` 自此不再呼叫 `_segments.ListByRange`。守門：`PlaybackSourceWiringContractTests`（2 條：注入點／三條列段路徑／開流收檔入口／不含 `_segments.ListByRange(`／三個轉接器都實作介面；突變：`LoadSegments` 改回 `_segments.ListByRange(` → 紅）、`SegmentRepositoryTests.ListCorruptByRange只回corrupt段並帶回失敗原因`、既有 `PlaybackWindowContractTests` 的 corrupt 守門改指到新接縫（`ListCorruptByRange(` ＋ 索引端 `row.Status == SegmentStatus.Corrupt`）。`HeliVMS.App.Tests` 964/964（`SolutionCoverageTests` 因本機未入版控的 `Tools/` 紅，與本次無關）、`Storage.Tests` 53/53（SegmentRepository＋LocalPlaybackSource）。 |
| **1-3 殘留：DXF TEXT／MTEXT（ASCII）** | 2026-12-16 | `MapDxfDocument.MapDxfText(Position, Height, RotationDegrees, Text)`；`HeliVMS.Shared/MapDxfTextFont.cs`（5×7 點陣字型：0–9、A–Z、`. , - / : ( ) #`、空白；小寫轉大寫；非 ASCII 無字形 → 略過）；`MapDxfParser.AddText`（TEXT／MTEXT：10／20 插入點、40 字高、50 旋轉、1＋3 文字分段；`CleanMText` 清掉 `\P`→空白、`{}`、`~`→空白、`\A1;`／`\f…;` 參數碼；空文字或字高非正計入 `SkippedEntities`）；`TransformFigure`（圖塊內文字：位置轉換、字高按比例、旋轉加角度）與 `Measure` 同步支援；`MapDxfRasterizer.DrawText`（依字高縮放、繞插入點旋轉、`Canvas.Block` 畫點陣格）。守門：`MapDxfTextTests`（6 條：解析 TEXT、MTEXT 分段串接＋清格式碼、空文字／零字高計入跳過、ASCII 畫出墨點、非 ASCII 無墨點、旋轉 90 度變豎向；突變：`TryGetGlyph` 只認空白 → 2 條紅）。`Shared.Tests` 697/697。殘留：中文等非 ASCII 不畫。 |
| **1-3 殘留：聚合線 bulge（弧段）** | 2026-12-15 | `HeliVMS.Shared/MapDxfBulge.cs`：`Expand(vertices, bulges, closed)` 依 `bulge = tan(θ/4)`（正＝逆時針、負＝順時針、0＝直線）把每一段展開成圓弧（圓心在弦中垂線距中點 `r·cos(θ/2)`，每 5° 一點、上限 256 段）；封閉聚合線最後一點也管回第一點那一段。`MapDxfParser`：`AddLightWeightPolyline` 讀 42（跟在該點 20 之後）＋`PendingPolyline.Add` 讀 VERTEX 的 42，兩條都改走 `Expand`。守門：`MapDxfBulgeTests`（7 條：無 bulge 不變、正／負 bulge 的半圓方向、90° 弧展開點都在圓上、封閉最後一段也展開、LWPOLYLINE 與舊式 POLYLINE 的 42 都展開；突變：`theta` 取負 → 5 條紅）；既有 `MapDxfParserTests.聚合線的凸度以弦線近似` 改為 `聚合線的凸度會展開成圓弧`（行為已改）。`Shared.Tests` 691/691。 |
| **1-3 殘留：DXF 剖面線（HATCH）** | 2026-12-15 | `MapDxfDocument.MapDxfHatch(Loops, Solid)`；`MapDxfParser.AddHatch`：第一個 91 之後逐條 92 邊界路徑——92 bit 1＝聚合線路徑（10／20 頂點），否則為邊緣路徑（72 邊型別 1＝直線 10/20→11/21、2＝圓弧 10/20 圓心＋40 半徑＋50/51 起迄角＋73 逆時針，展成 5° 折線）；實心＝70 bit 0；沒有可用迴圈計入 `SkippedEntities`。`TransformFigure`／`Measure` 也支援（圖塊內的剖面線會跟著轉換）。`MapDxfRasterizer.DrawHatch`：邊界一律畫（圖案線不畫），`Solid` 時 `Canvas.FillPolygon`（掃描線奇偶填滿）。守門：`MapDxfHatchTests`（5 條：聚合線邊界解析、非實心只畫邊界內部留白、實心整塊填滿、邊緣路徑直線＋圓弧接成一圈、沒有邊界計入跳過；突變：`FillPolygon` 停用 → 實心測試紅）。`Shared.Tests` 684/684。殘留：`TEXT`／`MTEXT` 仍只計數（需字型）。 |
| **1-3 殘留：DXF 樣條曲線（SPLINE）** | 2026-12-15 | `HeliVMS.Shared/MapDxfSpline.cs`：`Sample(controlPoints, degree, knots, samplesPerSpan)`（de Boor 取樣成折線；節點向量長度不對／非遞增時退回 clamped uniform，而不是丟例外讓整張圖匯不進來；每段 16 點、上限 2048 點）。`MapDxfParser.AddSpline`：控制點 10／20（沒有時退回 fit points 11／21）＋次數 71＋節點 40＋封閉旗標 70 bit 0 → `MapDxfPolyline`；控制點不足兩個計入 `SkippedEntities`。守門：`MapDxfSplineTests`（7 條：三次樣條端點與中點 (P0+3P1+3P2+P3)/8、壞節點退回 clamped、一次樣條＝折線、取樣上限、解析成折線且不計跳過、只有 fit points、控制點不足計入跳過；突變：`alpha` 固定 0 → 中點測試紅）。`Shared.Tests` 679/679。殘留：文字與剖面線仍不畫（只計數）。 |
| **2-1 殘留：Web HLS 端點接線** | 2026-12-15 | `/api/stream/{id}/playlist.m3u8` → `HlsPlaybackSource.ListAsync`＋`HlsPlaylist.BuildFromSource`；`/api/recording/segments` 與 `/api/recording/timeline` → `HlsPlaybackSource.ListRecordsAsync`（與 `ListAsync` 共用 `ListRows`：查詢→對帳→只留 final）。三個端點不再自己呼叫 `ListPlayableByRange`／`VerifyExisting`。守門：`HlsPlaylistTests.由來源段資訊建清單與索引列逐字相同`（突變：`BuildFromSource` 用 10 秒 fallback → 紅）、`HlsPlaybackSourceTests.列段紀錄保留帳本欄位且與清單同一份對帳`、`PlaybackSourceSingleEntryContractTests.Web回放端點只透過HlsPlaybackSource列段`（突變：時間軸改回 `ListPlayableByRange(` → 紅）。`Api.Tests` 380/380。 |
| **2-1 收口守門** | 2026-12-15 | `PlaybackSourceSingleEntryContractTests`（2 條，掃 `src/**/*.cs`）：`SegmentRepository.ListByRange` 只由 `LocalPlaybackSource`／`HlsPlaybackSource` 呼叫、`QctekPlaybackSession.RunSync` 只由 `NemoSessionLoop` 啟動（突變：白名單拿掉 `HlsPlaybackSource.cs` → 紅）。 |
| **2-1d QCC NEMO 回放來源** | 2026-12-15 | `src/HeliVMS.Qctek/Live/QccNemoPlaybackSource.cs`（`HeliVMS.Qctek` 加 `ProjectReference` → `HeliVMS.Shared`）：`QccNemoPlaybackSource : IPlaybackSource`（`Kind=qcc`）＋`QccPlaybackHandle`（socket＋背景 `Run` Task＋`Close()`）。`ListAsync`：`ChannelId - 1` 換成 0-based `ChannelIndex` 問注入的 `SegmentLister`，只留同頻道且起點在 `[from, to)` 的段、依起點排序，`Location = {channelIndex}@{startUtc:O}`、`Id = startUtc.Ticks`（QCC 沒有段編號），`DurationSeconds <= 0` 照實回 0（不編 300 秒）。`OpenAsync`：**不啟動 `RunSync`**（`RunSync` 是伺服器端整段命令迴圈、無 `CancellationToken`，由 NEMO 交棒端啟動），只向 `SessionOpener` 取回把手，回 `PlaybackStream{Kind=qcc, Url=qcc://{channelIndex}/{startUtc:O}, Context=handle}`；opener 回 null 丟 `InvalidOperationException`。`CloseAsync`：只關 socket、**不寫位元組、不等回應**（A7：`CLOSEFILE` 射後不理；阻塞在 `ReadCommand` 的 `RunSync` 立刻以 `PeerClosed` 結束）。守門：`QccNemoPlaybackSourceTests`（5 條：換算／`Location`／未知長度 0／範圍與頻道過濾／排序；開流回識別碼與同一個把手且 Task 仍 `Created`、socket 無位元組；收檔 2 秒內完成、`RunSync` 5 秒內結束、對端讀到 EOF；取消權杖；opener null 失敗）。突變驗證：`CloseAsync` 改成「寫 `CLOSEFILE` 並 `ReadExactly` 等回應」→ 收檔測試紅（2 秒 `TimeoutException`，測試放在 `Task.Run` 裡才不會卡死整個 testhost）；`ChannelId - 1` 改成 `ChannelId` → 4 條紅；還原後 5/5 綠。`HeliVMS.Qctek.Tests` 409/409。 |

---

## 6. 已確認不是缺口（不要再列進待辦）

以下每一項都被誤列過，已在文件或現場量測中結案：

- **QCC 音訊**（µ-law 第二輸出）、**PTZ**（能力快取＋共用 HttpClient）、**`QCBackupSystem.bin`**、
  **`QCCamList.bin`／`QCUserList.bin`**、**帳號寫入三端點**、**`SEARCH_EVENT` 分頁**。
- **批次匯出**：`ExportCenterWindow` 已有批次與停止。
- **QCC P3 裝置模型**：黃金抓包證實真機 `GET_CONFIG_QCTEK` 回當時實際頻道數，
  `SET_CONFIG_QCTEK` 在 QCC 實際使用的命令中出現 0 次。原 P3 計畫作廢。
- **等首包期間被維護回收**、**無 DELETE 的瀏覽器**、**RTCP 被當成 RTP**：三者皆已修並有守門。
- **`packetsMissed` 三萬多**：是別條通道的 RTCP，不是掉包。

---

## 7. 施工守則（沿用 `AGENTS.md`）

1. 每項獨立提交、獨立 push，`gh run view <id>` 確認 success 才算完成。
2. 只 `git add` 明確路徑；禁用 `git add -A`／`git commit -a`。
3. 新守門要**突變驗證**：改壞 → 確認紅 → 還原 → 確認綠；還原用複製時要 `touch`，否則建置跳過。
4. 測試一律注入 `log:`（`SilentLog`），不得寫進現場診斷檔。
5. 動到錄影／回放的測試類別要進 `recording-io`／`rtc-io` collection。
6. 文件先行：動工前在本檔或對應 alignment 文件補「事實 → 設計 → 守門」三塊。

---

## 8. 剩餘功能總表與施工順序（2026-12-19 盤點）

盤點依據：`docs/QCV8001-BEHAVIOUR-SPEC.md` §7（F 系列結論）、§11.2（能力對照）、§21；
本檔 §1～§4；程式碼現況掃描（`src/**` 全 repo grep）。

### 8.1 可施工（不需硬體、不需現場）

| # | 項目 | 現況（掃描證據） | 前置 |
|---|---|---|---|
| A | ~~**F5 單格全螢幕＋自動主/子碼流**~~ ✅ 已存在（2026-12-19 複查更正） | 單格展開＝`ToggleExpandCell`（F11／右鍵 `Main.CtxCellExpand`／快速列）把 `LayoutCombo` 切到 1 分割並記 `_pendingSingleCell`，`ApplyWallAsync(startIndex)` → `ReconcileAsync` → `ChannelManager.ApplyDisplayPolicyAsync(1)`：`cellCount <= 1 && session.Cell == 0` 升主流，退出回原佈局即回次流，錄影恆主流。**不是缺口**，原本誤列 | — |
| B | ~~**F8 回放事件型別過濾**~~ ✅ 2026-12-19（§22） | 已補：`PlaybackEventFilter`（純函式）＋`EventTypeFilterCombo`（選項由當日事件組出）＋`BindEventList`／`StepEvent` 走過濾後清單＋`Playback.EventCountFiltered` 三語 | — |
| C | ~~**F6 live 解碼策略設定化**~~ ✅ 2026-12-19（§23） | 已補：`LiveWallBudget.Limit`／`ApplyLimit`／`ParseLimit`＋`For(..., limit)` 尾端可選參數、`decode.live_max_width`／`decode.live_max_fps`、`ChannelManager.LiveDecodeLimit()`、設定中心兩個下拉＋三語；未設定＝自動策略不變 | — |
| D | ~~**桌面回放來源注入（HLS／QCC）**~~ ✅ 2026-12-21（§30） | 已補：`RemotePlaybackSource`＋`RemotePlaybackSettings`（`remote.playback.*`）＋`PlaybackWindow.CreateDefaultSource`＋設定中心「遠端節點回放」卡片 | 已知限制：列段仍同步等（UI 短暫卡住）、快取不自動清 |
| E | ~~**多螢幕桌布**（QCV8001 每螢幕桌布）~~ ✅ 2026-12-19（§24，最小可用版） | 已補：`WallWallpaper`＋設定鍵 `wall.wallpaper`＋`MainWindow.ApplyWallWallpaper`（鋪在 `MonitorArea` 背景、壞掉退回深色底）＋設定中心路徑欄與選擇／清除鈕＋三語。**範圍**：只套主視窗監看區（鏡像牆與每螢幕各一張留待實際需求） | — |
| F | ~~**軌跡巡航（PTZ 連續移動路徑）**~~ ✅ 2026-12-21（§26） | 已補：`PatrolMove`＋`PatrolStep.Move`、`PatrolActionKind.Move`、`IPtzExecutor.ContinuousMoveAsync`（ONVIF ContinuousMove＋`finally` Stop）、`patrol_steps` 加 `pan`/`tilt`/`zoom`（無條件補欄）、巡航視窗「連續移動」步驟、`Rules.SupportHint` 三語與 §11.2 改列已支援（註明需攝影機支援） | 實機驗證 D-9（清單 §12） |
| G | ~~**事件規則 DO 跟隨對非運動事件的語意**~~ ✅ 2026-12-19（§25） | 決策＝以規則的自動復歸（ResetTime）秒數當結束點：`EventDoPulser.HoldFor`＋`ApplyEventRules` 非運動事件分支，沒設自動復歸則不驅動；三語提示改寫 | — |
| H | ~~**F8 回放 ±30 秒步進**~~ ✅ 2026-12-22（§32） | 已補（預設不變、opt-in）：`playback.step_seconds`（10／15／30／60 秒）→ 方向鍵步進；Ctrl ±60／Shift ±600 固定；設定中心「回放」卡片＋三語 | — |
| I | **M5 磁碟格式對齊**（`YYYY_MM_DD\HH_mm\ChannelNNNN\`＋每小時 idx） | 未動；影響 Storage／Recording 約 1,656 條測試與既有錄影相容 | **單獨估價**，不排進一般批次 |
| J | **遠端回放快取** | §2 刻意暫緩：沒有現場證據說 manifest 重抓是瓶頸 | 先量測 |

### 8.2 需硬體／現場（寫完也不能在這裡收案）

| # | 項目 | 阻塞 |
|---|---|---|
| K | GPU 紋理管線（NV12 → GPU 縮放／色轉 → 整面牆合成） | 需 GPU 機器量測（`d3d11va` 已量到 −52%～−62%） |
| L | QCC 跳躍後定格（A1） | 需 QCC 實機重現＋目視；`QC_Live` 自身會崩潰重啟 |
| M | QCC 讀取逾時（A4，探針 34 秒） | 需同一時段兩邊日誌與畫面 |
| N | 現場驗證 D-1～D-3、D-5～D-8 | 操作員目視（`docs/FIELD-VERIFICATION-CHECKLISTS.md` §4～§6、§8～§11） |
| O | 攝影機 01／05／11 查修、`192.168.1.153` 換版 | 現場網路／人 |
| P | 真機 CLIP／ONNX 模型與影片摘要推論 | 需硬體與資料集 |

### 8.3 外部依賴／不做（不是本 repo 的缺口）

- 行動端 App、雲端整合（遠端集中管理／推播）、GPS／移動載具（§4 外部依賴）。
- 廠牌專有 API（Hikvision ISAPI、Dahua CGI）、ONVIF Media2／Events／Imaging／Analytics 服務。
- QCV8001 專有且 HeliVMS 沒有資料源：KBRO、Program、Alarm Button、NetCGI、Keyword、VisionAI、
  CamWin、FTP（改由通知平面的 Webhook／MQTT／SMTP 取代）、LED、SOP 腳本語言、9 條件分頁專屬條件、事件型別補滿 23 種（§11.2 未支援）。
- 刻意暫緩且已有理由：TLS（反向代理負責）、內建 TURN（部署工作，用戶端已支援）、
  .NET 層 i18n（英文是日誌／稽核，翻譯反而對不上文件）、遠端回放快取（先量）。

### 8.4 第 4 批施工順序（可施工者，依序）

| 順序 | 項目 | 為什麼排這裡 | 風險 | 驗收（守門方向） |
|---|---|---|---|---|
| 4-1 | ~~**B：F8 回放事件型別過濾**~~ ✅ 2026-12-19（§22） | 已做：純函式 `PlaybackEventFilter`＋下拉＋過濾後清單／N-P＋三語；`PlaybackEventFilterTests` 4 條、`PlaybackEventFilterContractTests` 2 條（突變驗證過） | — | 已完成 |
| 4-2 | ~~**C：F6 live 解碼策略設定化**~~ ✅ 2026-12-19（§23） | 已做：`LiveWallBudget.Limit`／`ApplyLimit`／`ParseLimit`＋設定中心兩個下拉＋`ChannelManager.LiveDecodeLimit()`；`LiveDecodeLimitTests` 4 條、`LiveDecodeLimitContractTests` 3 條（突變驗證過） | — | 已完成 |
| 4-3 | ~~**D：桌面回放來源注入（HLS／QCC）**~~ ✅ 2026-12-21（§30） | 已做（決策＝做成「桌面可切換到遠端節點」的設定）：`RemotePlaybackSource`＋`RemotePlaybackSettings`＋`PlaybackWindow.CreateDefaultSource`＋設定中心新卡片；`RemotePlaybackSourceTests` 3 條、`RemotePlaybackSettingsTests` 3 條、`RemotePlaybackContractTests` 3 條（突變驗證過） | — | 已完成 |
| 4-4 | ~~**E：多螢幕桌布**~~ ✅ 2026-12-19（§24） | 已做：`WallWallpaper`＋`wall.wallpaper`＋設定中心入口＋`ApplyWallWallpaper`；`WallWallpaperTests` 3 條、`WallWallpaperContractTests` 3 條（突變驗證過）。範圍限主視窗監看區 | — | 已完成 |
| 4-5 | ~~**G：事件規則 DO 跟隨非運動事件語意**~~ ✅ 2026-12-19（§25） | 已做（決策＝自動復歸秒數當結束點）：`EventDoPulser.HoldFor`＋`ApplyEventRules` 非運動分支＋三語提示；`非運動事件的跟隨以自動復歸秒數結束`、`非運動事件的跟隨以自動復歸秒數驅動`（突變驗證過） | — | 已完成 |
| 4-6 | ~~**F：軌跡巡航（PTZ 連續路徑）**~~ ✅ 2026-12-21（§26） | 已做：`PatrolMove`／`PatrolStep.Move`／`PatrolActionKind.Move`／`IPtzExecutor.ContinuousMoveAsync`＋儲存三軸＋巡航視窗「連續移動」＋三語；`PatrolMoveTests` 4 條、`PatrolRepositoryTests` 2 條、`PatrolMoveContractTests` 4 條（突變驗證過）。實機列 D-9 | — | 已完成（實機驗證列 D-9） |
| — | H（±30 秒，§32 已補）、J（遠端快取）、I（M5 磁碟格式） | 先量／另估，**不排進本批** | — | — |

### 8.5 現場批（與第 4 批並行，不佔施工順序）

| 順序 | 項目 | 收案條件 |
|---|---|---|
| S-1 | D-5／D-6／D-7／D-8（§8～§11） | 依各單成功信號逐格打勾並寫日期與 `HELIVMS_BUILD` |
| S-2 | D-1～D-3（§4～§6） | 同上 |
| S-3 | QCC A1／A4（L／M） | 同一時段兩邊日誌＋畫面 |
| S-4 | 攝影機 01／05／11、`192.168.1.153` | 現場查修與換版 |
| S-5 | GPU 管線（K） | 有 GPU 機器時做 A/B ≥5 輪取中位數 |

---

## 9. 剩餘功能與第 5 批施工順序（2026-12-21 盤點，第 4 批完成後）

盤點依據：`docs/QCV8001-BEHAVIOUR-SPEC.md` §4（對照表，2026-12-21 校正）、§7（F 系列）、§11.2、
§22～§26；本檔 §1～§3、§8；`src/**` 全 repo grep。

### 9.1 可施工（不需硬體、不需現場）

| # | 項目 | 現況（掃描證據） | 前置 |
|---|---|---|---|
| P | ~~**監看牆桌布擴充到鏡像牆**（每螢幕各一張）~~ ✅ 2026-12-21（§27） | 已補：`WallWallpaper.MirrorKey(i)`／`Choose`＋`MainWindow` 逐面鏡像牆套桌布＋`WallMirrorWindow.ApplyWallWallpaper`（壞掉退回深色底）；每面 UI 欄位未做（用 `wall.wallpaper.<i>` 覆寫，文件已寫） | — |
| Q | ~~**牆上事件浮動窗**（QCV8001 §4 列 8：牆上事件檢視＋警報對話浮動化）~~ ✅ 2026-12-21（§28） | 已補：牆上事件面板（早已存在，貼左緣）改為可拖標題列浮到牆上任何位置、位置夾在監看區內並記住（`wall.event_panel.pos`）、開機還原；警報彈窗與 e-map 自動開（`MapFocus`）本來就有 | — |
| R | **F6 補：解碼緩衝長度／頻寬限制** | 只有 `decode.hwaccel`、`decode.live_max_width`、`decode.live_max_fps`；沒有緩衝長度（QCV8001 有緩衝長度與頻寬限制） | 需先量 jitter buffer 的實際效果（RTSP 延遲／掉幀對比） |
| S | ~~**回放 ±30 秒步進**（§8 列 H）~~ ✅ 2026-12-22（§32） | 已補（預設不變、opt-in）：`playback.step_seconds` → 方向鍵步進；Ctrl ±60／Shift ±600 固定 | — |
| T | **M5 磁碟格式對齊**（§8 列 I） | 未動；影響 Storage／Recording 約 1,656 條測試與既有錄影相容 | **單獨估價**，不排進一般批次 |
| U | **遠端回放快取**（§8 列 J） | 沒有現場量測證據說 manifest 重抓是瓶頸 | 先量測 |
| V | ~~**桌面遠端節點回放**（§8 列 D，§2 列 6）~~ ✅ 2026-12-21（§30） | 已補：`RemotePlaybackSource`（HTTP 列段＋片段下載快取）＋`remote.playback.enabled`／`base_url`／`api_key`＋設定中心卡片。已知限制：列段仍同步等（UI 短暫卡住）、快取不自動清 | 實機驗證（需另一台 HeliVMS WebApi） |
| W | ~~**Windows 服務（`HeliVMS.Agent`）端的偵測與事件錄影**~~ ✅ 2026-12-21（§29） | 已補：`EventDetectionPlan`（只挑 Event 模式、啟用、有串流位址的頻道；次流優先）＋`DetectionWorker`（`RtspClient` 320 寬 4fps → `MotionEventEngine` → `alarm_events` → `RegisterEvent` 開錄）＋`Program.cs` 註冊；`ARCHITECTURE` §3.4.1 已改寫。範圍：移動偵測（AI 事件仍只在桌面跑） | 實機驗證（服務模式＋Event 模式頻道，需現場） |

### 9.2 需硬體／現場（同 §8.2，另加 D-9）

| # | 項目 | 阻塞 |
|---|---|---|
| K | GPU 紋理管線 | 需 GPU 機器量測 |
| L | QCC 跳躍後定格（A1） | 需 QCC 實機重現＋目視 |
| M | QCC 讀取逾時（A4） | 需同一時段兩邊日誌與畫面 |
| N | 現場驗證 D-1～D-3、D-5～D-9 | 操作員目視（`docs/FIELD-VERIFICATION-CHECKLISTS.md` §4～§6、§8～§12） |
| O | 攝影機 01／05／11 查修、`192.168.1.153` 換版 | 現場網路／人 |
| P2 | 真機 CLIP／ONNX 模型與影片摘要推論 | 需硬體與資料集 |

### 9.3 第 5 批施工順序（可施工者，依序）

| 順序 | 項目 | 為什麼排這裡 | 風險 | 驗收（守門方向） |
|---|---|---|---|---|
| 5-1 | ~~**P：桌布擴充到鏡像牆**~~ ✅ 2026-12-21（§27） | 已做：`WallWallpaper.MirrorKey`／`Choose`＋`MainWindow` 逐面套＋`WallMirrorWindow.ApplyWallWallpaper`；`鏡像牆可每面覆寫桌布否則沿用主牆`、`鏡像牆沿用主牆桌布並可每面覆寫`（突變驗證過） | — | 已完成 |
| 5-2 | ~~**Q：牆上事件浮動窗**~~ ✅ 2026-12-21（§28） | 已做：`WallOverlayPlacement`（Clamp／Parse／Format）＋`EventPanelHeader` 拖曳（`OnEventPanelHeaderMouseDown/Move/Up`）＋`wall.event_panel.pos` 記住＋`RestoreEventPanelPosition`＋三語 tooltip；`WallOverlayPlacementTests` 3 條、`WallEventPanelFloatContractTests` 2 條（突變驗證過） | — | 已完成 |
| 5-3 | ~~**R：F6 補緩衝長度／頻寬限制**~~ ✅ 2026-12-22（§31） | 已做（opt-in，預設 0＝逐字不變）：`decode.live_max_delay_ms` → `RtspClient.MaxDelayMs` → `-max_delay <ms*1000>`（在 `-i` 前）；設定中心下拉（0／50／100／200／500 ms）＋三語；`LiveBufferDelayTests` 2 條、`LiveBufferDelayContractTests` 3 條（突變驗證過）。頻寬限制不做；實際數值用 `scripts/measure-live-latency.ps1` 量過再定 | 低 | 已完成（數值待量測） |
| 5-4 | ~~**S：回放 ±30 秒步進**~~ ✅ 2026-12-22（§32） | 已做（預設 10 不變、opt-in 可選 30）：`PlaybackSeekSteps`＋`playback.step_seconds`＋設定中心「回放」卡片；`PlaybackSeekStepsTests` 2 條、`PlaybackSeekStepContractTests` 3 條（突變驗證過） | — | 已完成 |
| 5-5 | ~~**W：Windows 服務端的偵測與事件錄影**~~ ✅ 2026-12-21（§29） | 已做：`EventDetectionPlan`（純函式挑頻道）＋`DetectionWorker`（次流 320 寬 4fps → `MotionEventEngine` → `RegisterEvent`）＋`Program.cs` 註冊；`EventDetectionPlanTests` 3 條、`AgentDetectionContractTests` 3 條（突變驗證過）。範圍限移動偵測（AI 事件仍只在桌面） | 中 | 已完成（實機驗證待現場） |
| 5-6 | ~~**V：桌面遠端節點回放**~~ ✅ 2026-12-21（§30） | 已做：`RemotePlaybackSource`／`RemotePlaybackSettings`／`CreateDefaultSource`／設定中心卡片；`RemotePlaybackSourceTests` 3 條、`RemotePlaybackSettingsTests` 3 條、`RemotePlaybackContractTests` 3 條（突變驗證過） | — | 已完成（實機驗證需另一台 HeliVMS） |
| — | T（M5 磁碟格式）、U（遠端快取）、V（桌面遠端節點回放） | 另估／先量／需產品決策，**不排進本批** | — | — |

### 9.4 現場批（與第 5 批並行，不佔施工順序）

| 順序 | 項目 | 收案條件 |
|---|---|---|
| S-1 | D-9（§12）、D-10（§13） | 巡航視窗加「連續移動」步驟→攝影機連續轉滿秒數才停；服務接管錄影＋Event 模式頻道走動觸發後出現錄影段 |
| S-2 | D-5～D-8（§8～§11） | 依各單成功信號逐格打勾並寫日期與 `HELIVMS_BUILD` |
| S-3 | D-1～D-3（§4～§6） | 同上 |
| S-4 | QCC A1／A4 | 同一時段兩邊日誌＋畫面 |
| S-5 | 攝影機 01／05／11、`192.168.1.153` | 現場查修與換版 |
| S-6 | GPU 管線 | 有 GPU 機器時做 A/B ≥5 輪取中位數 |

---

## 10. 還可以加入的功能與第 6 批順序（2026-12-22 盤點）

盤點依據：`docs/QCV8001-BEHAVIOUR-SPEC.md` §4（對照表）、§11.2（能力對照）、§22～§36；
本檔 §2（刻意暫緩）、§8、§9；`src/**` grep。**這些都是不需硬體、不需現場、可自主施工的候選**；
需要硬體／現場／決策的仍列在 §8.2、§9.2。

### 10.1 可加入的功能（候選）

| # | 項目 | 現況 | 前置 |
|---|---|---|---|
| A | ~~**回放時間軸事件刻度跟隨類型過濾**（§22 後續）~~ ✅ 2026-12-22（§37） | 已補：`RenderMarkers` 依 `PlaybackEventFilter.Matches` 跳過不符類型；`OnEventTypeFilterChanged` 之後呼叫 `RenderBlocks()` 重畫時間軸 | — |
| B | ~~**鏡像牆每面桌布設定 UI**（§27 後續）~~ ✅ 2026-12-23（§38） | 已補：設定中心 `MirrorWallpaperPanel` 動態 4 列（標籤＋路徑＋選擇＋清除），寫 `wall.wallpaper.<i>` 並立刻通知主視窗重套 | — |
| C | ~~**高倍速跳格透明化**（§36 後續）~~ ✅ 2026-12-23（§39） | 已補：倍速 ≥ 4 時狀態列改用 `Playback.PlayingFast`（「播放中（16×，高倍速只顯示最新畫面）」）＋三語 | — |
| D | ~~**移動偵測區域遮罩（VMD 16×16 網格）**~~ ✅ 2026-12-23（§41） | 已補：`MotionMask`（64 hex 16×16）＋`FrameDifferenceMotionDetector` 遮罩＋`channels.motion_mask`＋`MotionMaskWindow` 網格 UI；順帶修「`motion_sensitivity` 沒傳進偵測引擎」（桌面與 Agent 都接上） | — |
| E | ~~**排程匯出**（定時自動匯出某頻道某區間）~~ ✅ 2026-12-23（§42） | 已補：`MaintenanceTaskKind.Export`＋`MaintenanceTaskPlanner.ExportRange`（上次執行→現在，最多 24h）＋宿主 `RunExport`（`ExportJobRepository.Enqueue`、頻道必填、稽核 `task.export`）＋規則視窗下拉＋三語 | — |
| F | ~~**事件規則可覆寫通知收件者（SMTP to）**~~ ✅ 2026-12-23（§43） | 已補：`RuleActions.NotifyTo`（`notifyTo`）＋`WithNotifyTo`／`TryParseNotifyTo`／`NormalizeNotifyTo`＋`AlarmEventRecord.NotifyTo`＋`SmtpNotifier.ResolveRecipients`（有覆寫只寄那些人）＋規則表單欄位＋三語 | — |
| G | ~~**回放每格 OSD 顯示落後母鐘秒數（除錯開關）**~~ ✅ 2026-12-23（§40） | 已補：`playback.debug_drift`＝1 時每格 OSD 附上 `PlaybackDriftLabel.Format(LastDriftSeconds)`；預設關、每 5 秒重讀 | — |
| H | ~~**即時監看牆每格顯示目前碼流（主／次）**~~ ✅ 2026-12-23（§44） | 已補：每格右上角「主／次」小標（`UpdateBadges` 每秒依 `GetStreamKind` 更新、空格收起）＋三語 | — |

### 10.2 第 6 批施工順序（依序，低風險先做）

| 順序 | 項目 | 為什麼排這裡 | 風險 | 驗收（守門方向） |
|---|---|---|---|---|
| 6-1 | ~~**A：時間軸事件刻度跟隨類型過濾**~~ ✅ 2026-12-22（§37） | 已做：`RenderMarkers` 依過濾跳過、換過濾 `RenderBlocks()` 重畫；`時間軸事件刻度跟隨類型過濾`（突變驗證過） | — | 已完成 |
| 6-2 | ~~**B：鏡像牆每面桌布 UI**~~ ✅ 2026-12-23（§38） | 已做：`MirrorWallpaperPanel` 動態 4 列＋`RebuildMirrorWallpaperRows`／`OnMirrorWallpaperChanged`／`NotifyWallWallpaperChanged`；`鏡像牆每面桌布可在設定中心設定`（突變驗證過） | — | 已完成 |
| 6-3 | ~~**C：高倍速跳格透明化**~~ ✅ 2026-12-23（§39） | 已做：倍速 ≥ 4 狀態列改用 `Playback.PlayingFast`＋三語；`高倍速播放時狀態列標示只顯示最新畫面`（突變驗證過） | — | 已完成 |
| 6-4 | ~~**G：回放落後母鐘秒數（除錯開關）**~~ ✅ 2026-12-23（§40） | 已做：`PlaybackDriftLabel`＋`playback.debug_drift`＋`OnPaneFrame` 條件附加＋`WritePaneDiagnostics` 重讀；`PlaybackDriftLabelTests` 1 條、`PlaybackDriftDebugContractTests` 1 條（突變驗證過） | — | 已完成 |
| 6-5 | ~~**D：移動偵測區域遮罩**~~ ✅ 2026-12-23（§41） | 已做：`MotionMask`＋偵測器遮罩＋`channels.motion_mask`＋`MotionMaskWindow`＋靈敏度接線；`MotionMaskTests` 3 條、`MotionMaskDetectionTests` 3 條、`移動偵測區域遮罩會存得住且預設沒有遮罩`、`MotionMaskContractTests` 3 條（突變驗證過） | — | 已完成 |
| 6-6 | ~~**E：排程匯出**~~ ✅ 2026-12-23（§42） | 已做：`MaintenanceTaskKind.Export`＋`ExportRange`（最多 24h）＋`MaintenanceTaskHost.RunExport`（Enqueue＋稽核）＋規則視窗下拉＋三語；`排程匯出的範圍是上次執行到現在且最多回看一天`、`ScheduledExportContractTests` 2 條（突變驗證過） | — | 已完成 |
| 6-7 | ~~**F：事件規則覆寫通知收件者**~~ ✅ 2026-12-23（§43） | 已做：`notifyTo` 動作欄位＋`ResolveRecipients`＋`AlarmEventRecord.NotifyTo`＋規則表單欄位＋三語；`EventRuleNotifyToTests` 3 條、`EventRuleNotifyToContractTests` 3 條（突變驗證過） | — | 已完成 |
| 6-8 | ~~**H：牆上每格顯示碼流**~~ ✅ 2026-12-23（§44） | 已做：`_cellStreamTags`＋`UpdateBadges` 依 `GetStreamKind` 切「主／次」＋空格收起＋三語；`MonitorStreamTagContractTests` 2 條（突變驗證過） | — | 已完成 |

### 10.3 仍然不列進本批（需硬體／現場／決策）

- §8.2／§9.2：GPU 管線、QCC A1／A4、D-1～D-11 現場驗證、攝影機查修、`192.168.1.153` 換版、真機 CLIP／ONNX。
- §8.3／§2：M5 磁碟格式（另估）、遠端回放快取（先量）、TLS／TURN／.NET i18n（刻意暫緩）、
  QCV8001 專有且無資料源項目（KBRO／Program／Alarm Button／NetCGI／Keyword／VisionAI／CamWin／
  FTP／LED／SOP 腳本語言／事件型別補滿 23 種）、行動端 App／雲端／GPS／廠牌專有 API。
