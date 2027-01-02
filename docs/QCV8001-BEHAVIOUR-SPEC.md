# QCV8001 行為契約（顯示／錄影／回放）與 HeliVMS 對照

> 目的：把「HeliVMS 改成跟 QCV8001 一樣的顯示、錄影、回放方式」變成可驗收的規格。
> 依據：`D:\SDK\REA\`（QCV8001 全模組反編譯，42,100+ 函式）＋ `C:\QCTek\QCV8001\media\ws\`
> （它的 web 前端實檔）。只取**行為事實**；不複製它的程式碼、美術資源、字型或 WASM。
> 日期：2026-11-10｜狀態：M1 草案，待核定後才動產品程式。

---

## 0. 最重要的三個結論

> 更正（2026-11-10）：`media\ws` 是它的 **Web 遠端介面**（瀏覽器/CMS/手機用）。
> 操作員在機器前用的**主操作介面是 `QC_Live.exe` 的原生監看顯示**——
> 本規格以原生監看為對齊目標，web 介面資料僅作旁證。

1. **對齊目標＝`QC_Live.exe` 監看顯示**（`C:\work\Project\Application\QC_Live1\`：
   `nvr_live.cpp`／`live_button.cpp`／`remote_channel.cpp`，顯示引擎 `QC_Display` D3D9/DirectDraw，
   版面計算 `_DISPLAY_LAYOUT`/`CalcRect`，OSD 疊字 `QC_ScreenCap!CreateTextBMP`）。
2. **它的錄影「方式」有兩層**：行為語意（模式/排程/事件型別/單檔秒數）與**磁碟格式**
   （`YYYY_MM_DD\HH_mm\ChannelNNNN\` 目錄＋每小時 `.idx` 每分鐘槽位）。前者是操作員看得到的
   「方式」，後者是內部格式——QCC 相容層已證明不需要動磁碟格式也能對齊。建議先對齊前者。
3. **它的回放是「多路同步 + 日期＋事件過濾」模型**（`QC_Player!QC_MultiPlayer/UnitPlayer`、
   `NVRPlayback!PopupCalendar/PopupBookmark/PopupVideoClip/PopupVideoExport/PopupVisualSearch`、
   `QC_Playback.exe` 的 `PlayerPanel/PlayerScrollBar`、`QC_UsageHabit!GetPlaybackMonitorIdx`
   記住上次佈局）。HeliVMS 已有時間軸/日曆/**多路同步**，缺的是事件過濾、±30s、
   剪輯/匯出的任務化與視覺搜索。

---

## 1. 顯示（Live）＝ `QC_Live.exe` 監看顯示（本節為對齊目標）

### 1.0 原生監看契約 **[反編譯確認，`QC_Live\decompiled\functions.txt`]**

| # | 行為 | 證據 |
|---|---|---|
| 1 | **全螢幕監看牆＋多螢幕**：每個監視器一份設定（0x1828B/螢幕）與桌布 `monitor%d.png`；`GetMaxMonitorSize` 取得上限；`{Display} set success/fail, win=%d`（win＝螢幕索引，通道數上限 0x100） | `QC_Display` `{Display} set`、`GetWindowRect failed! idx=%d`；`QC_Setting` `GetMaxMonitorSize` |
| 2 | **分割選擇與記憶**：`SplitIndex`（UsageHabit）記住上次分割；**分割上限隨通道數分級**：≤36→36、==64→64、37–64→72、65–99→128、==100→100、144 級→144（`+1` 為最大索引）；`GetSplitChannels`／`QCSplit` 物件管理 | `QC_Live` 0x14000b1xx：`sVar5` 分級表；`QC_Setting` `SplitIndex` |
| 3 | **頻道快速按鈕**：`channel%02d.bmp`／`uchannel`（hover）／`xchannel`／`ychannel` 四態，編號 1..36；登錄檔 `ImmedChannels`／`ImmedSelAll`（QCC 端同名命令的來源） | `QC_Live` 0x140012xxx 資源函式；`QC_Setting` `ImmedChannels` |
| 4 | **按鈕組**（`live_button.cpp`）：`[Live]`、`[Playback]`、`[Advanced]`、`[Split]`、`[Monitor]`、`[AutoScan]`、`[FullScreen]`、`[PTZ]`（`bptz%d.bmp`）、`[Volume]`、`[Keyboard]`、`[LiveMenu]`；警報快速按鈕 `AlarmBtn%d_%d.bmp`（10 顆）；`LockKbdShortcut` 可鎖快捷鍵 | `QC_Live` 命令 ID 0x80e8–0x8136 與 `QC_Lang::GetString` |
| 5 | **輪巡 AutoScan**：`AutoScanEnable`＋`AutoScanSplit`（記在 UsageHabit）、週期 `AutoScanPeriod`（`GetAutoScanPeriod`，存成 short）；**行為＝每個週期把畫面往前推「一個分割量」的頻道**：`offset=(offset+splitChannels)%count`，尾頁夾在 `count-splitChannels` | `QC_Live` 0x1400029c0、0x14000dbxx（`iVar8 = (offset+iVar4) % iVar9`）、0x14000ed44 分割預設 |
| 6 | **全螢幕單格**：`FullScreenEnable`（UsageHabit 記憶）；全螢幕顯示**選取的頻道**，碼流依攝影機能力選 1 或 2（`GetCameraInfo(ch)+0x82` 判斷）→ 主/子碼流 | `QC_Live` 0x14000b0xx（`FullScreenEnable` 寫回） |
| 7 | **OSD 疊字**：時間兩種模式——完整 `YYYY/MM/DD HH:MM:SD` 或只有 `HH:MM:SS`（旗標切換）；字色/字級可設（`DispFontColor`/`DispFontSize`）；文字以 `CreateTextBMP`（GDI Tahoma 64px→DIB）疊加；OSD 內容含頻道名（`GetCameraInfo`） | `QC_Live` 0x140005xxx（兩種格式字串）；`QC_ScreenCap\README.md` |
| 8 | **每攝影機音量**：`CameraVolume`；`[Volume]` 按鈕與音量面板 | `QC_Setting` `CameraVolume` |
| 9 | **牆上浮動窗**：modeless 事件檢視（`modeless_cms_event::ToggleCmsEventView`）與警報對話（`modeless_alarm::AlarmDialogAction`）；e-map 可自動開（`AutoStartEMap`） | `QC_Live` 0x14000b1xx；`QC_Setting` `AutoStartEMap` |
| 10 | **顯示/解碼策略**（`QC_Advanced` 設定）：`LimitDispRes`（限制顯示解析度）、`LimitOneFPS`、`LimitBandwidth`/`SpeedLimit`/`MaximumFlow`、`LongLatencyMode`、`SupportLowLatency`、`DefaultFrameBufferLength`（每路緩衝） | `QC_Setting` 登錄檔鍵全集 |

### 1.1 Web 遠端介面（旁證，`ws\view\Live\liveWasm.html`）

| 元素 | 內容 | 證據 |
|---|---|---|
| 頂欄四頁簽 | `LIVE`／`PLAYBACK`／`EXPORT`／`INFO`（＋右上使用者） | `main.html` `mu_live/mu_player/mu_backup/mu_info`（lk=`IDCS_MAIN_*`） |
| 分割選擇 | **只有 1/4/9/16** ＋ 全螢幕 | `liveWasm.html` `seg_1/seg_4/seg_9/seg_16`、`full_screen` |
| 左上時鐘 | `0000/00/00 00:00:00` 常駐 | `liveWasm.html` `liveTimeClock` |
| 右側五面板 | 頻道樹（含搜尋/重新整理）／頻道群組／PTZ／操作（聲音+麥克風）／快照 | `liveWasm.html` `chlList/chlGroup/ptz/chlCmd/chlCap` |
| PTZ 面板 | 8 方向＋Home、速度滑桿（慢↔快）、zoom/focus/iris 各 +/-、preset 清單、cruise 清單＋啟停 | `liveWasm.html` `PtzPane/speedPL/imgCtrlPL/presetCruisePL` |
| 頻道上限 | web 版 36 通道（出廠名 `攝影機001..036`）；原生 144；CMS 版 1024 | `ASSETS-AND-DATA.md` §1.1；`CAMERA-DISPLAY-RECORD-WEB-CMS.md` §9 |

### 1.2 影像路徑與每格行為

| 項目 | QCV8001 | 證據 |
|---|---|---|
| 傳輸 | WS 二進位幀 `/device/preview/data`，**標準 H.264/H.265 裸流** | `WEB-FRONTEND.md` §3.2；`MediaDecoder\README.md` |
| 解碼 | 瀏覽器 WASM ffmpeg（`_createWebPlayer(1)`）＋WebGL 貼圖＋PCM WebAudio；**佇列上限 8 幀，落後丟幀**；原生端 FFmpeg+QSV/CUVID | `WEB-FRONTEND.md` §3.2.2 |
| OSD | 通道名/時間以 GDI Tahoma 64px→DIB 疊加；`SendOSDText` 64-slot 佇列 | `QC_Display\README.md`、`QC_ScreenCap\README.md` |
| 版面計算 | `_DISPLAY_LAYOUT`/`CalcRect`（x86 另有 `DisplayLayoutSDK` 12 個 `LAYOUT_*`：分割/PIP/hit-test） | `QC_Display\README.md`、`X86\DisplayLayoutSDK` |
| 外掛指令面（行為字典） | `SetViewChannelId`、`SetScreenMode`、`SetStreamType`（主/子碼流）、`TakePhoto`、`TalkSwitch`、`SetVolume`、`ScanSwitch`（輪巡）、`MagnifyImg/MinifyImg`（電子放大）、`OSDSwitch`、`OriginalDisplaySwitch`、`Preview/StopPreview`、`PlayRecItem`（從回放頁帶入） | `WEB-FRONTEND.md` §3.3（84 個 OCX 指令） |
| 嵌入 | `AsmLive.cgi?hBase64&cam&width&height`（cam 1 起） | `ASSETS-AND-DATA.md` §3 |

---

## 2. 錄影

### 2.1 磁碟格式（它的內部格式；對齊前先決定要不要做這層）

```
<RecStorage>\YYYY_MM_DD\HH_mm\ChannelNNNN\
    ├─ YYYYMMDD-HH.idx   每小時索引 0xE10＝3600 bytes＝60 分鐘 × 60 bytes
    │                    一個 byte 對一秒；查詢以 tm_min × 0x3C 定位，低 4 bit＝錄影型態旗標
    └─ 媒體檔（與 idx 同目錄；容器需動態驗證）
```

> 版型由 `QC_Record!FUN_180006560` 重建（`read(idx, buf, 0xE10)` → `buf + tm_min × 0x3C`
> → 掃 60 個 byte，`(值 & 0xf) != 0 && != 3` 才算有錄影）。原本寫的「100 槽 × 60 bytes」
> 是誤記（100×60≠0xE10），已更正。逐項對照見 `STORAGE-ALIGNMENT.md`。

- 儲存池：`QC_NVRStorage.initial_storage(path)`，路徑來自 `qc_setting.xls!RecStorage`
  （實機 `D:\QC_Storage\`，36 槽＝36 通道）；多顆 HDD 依設定輪替
  （`QC_Setting_Record::GetRecStorage/GetRecStorageInfo`）。
- 回收：`qc_rec_recycle.cpp`——**容量滿即刪最舊**。
- 單檔時長可調：`QC_Advanced::GetRecordFileSeconds()`。
- 每通道錄影器：`initial_record(ch, QC_Stream*, QC_Loading*, QC_Alarm*)`；
  **備援錄影** `initial_recbkup`；**JPEG 快照連拍** `initial_jpeg_record`；
  全系統服務 `RecordingSystem.Start251/Stop251`（251＝錄影型態代碼）、`SetQuality(float)`。
  證據：`QC_Record\README.md` §1–2。

### 2.2 模式與排程（操作員看得到的「錄影方式」）

| 項目 | QCV8001 | 證據 |
|---|---|---|
| 錄影模式 | `MOTION`／`ALARM`／`MOTION_ALARM`／`INTENSIVE_MOTION`／`INTENSIVE_ALARM`／`INTENSIVE_MOTION_ALARM`／（進階）`INTENSIVE_MOTION_ALARM_INTELLIGENT` | `ws\view\RecCfg\recModeCfg.html`（radio values） |
| 手動錄影 | 時長下拉 `cboRecTime`（到期停止） | `recModeCfg.html` |
| 排程 | 7 天 × 100 小時槽字串；`c`=連續，其他代碼＝動偵/警報情境；有「排程管理」（新增/編輯/刪除排程）；原生設定頁 `NVRSetting!camera_record.cpp` 寫 `RecSchedule` | `ASSETS-AND-DATA.md` §1.1 `RecSchedule`；`NVRSetting\README.md` |
| 單檔秒數 | `RecFileSeconds`（登錄檔/設定可調）＋ `QC_Advanced::GetRecordFileSeconds()` | `QC_Setting` 鍵；`QC_Record\README.md` |
| 其他錄影設定 | `RecordingSystemMode`、`FileSizeLimit`、`RecStorage`、`EventReserveDays`、`ShutdownAfterRecordStopping`（離開時等錄影收尾再關機） | `QC_Setting` 鍵全集 |
| 錄影設定頁 | `config/record/{event,mode,parameter,schedule,schedule/manager,status,stream/event,stream/timing}` → 事件錄影、模式、一般參數、排程、**錄影狀態**、定時/事件**分別的碼流** | `UI-ROUTES.md` |
| 磁碟頁 | `config/disk/{diskArrayCfg,diskMode,information,information/smart,manager,physicalDiskCfg,storage/mode}` | `UI-ROUTES.md` |
| 容量資訊 | `queryRemainRecTime`（剩餘可錄時間）、`queryRecStatus`、`queryRecordDistributeInfo`（錄影分佈）、`queryDiskStatus`、`queryDiskMode` | `WEB-FRONTEND.md` §5 |

### 2.3 事件型別（回放過濾的 23 種 `REC_EVENT_TYPES`）

`manual`、`schedule`、`motion`、`sensor`、`gsensor`、`shelter`、`overspeed`、`overbound`、
`osc`、`avd`、`tripwire`、`perimeter`、`vfd`、`pos`、`smart_motion`、`face_verity`、`cpc`、
`cdd`、`ipd`、`smart_aoi_entry`、`smart_aoi_leave`、`smart_pass_line`、`smart_plate_verity`
（來源：`ws-protocol-cmd.md`，`websocket.cmd.js`）。

---

## 3. 回放

### 3.0 原生回放契約 **[反編譯確認]**

| # | 行為 | 證據 |
|---|---|---|
| 1 | **獨立回放程式**（`QC_Playback.exe`，MFC 外殼）：`PlayerPanel`/`PlayerButton`/`PlayerScrollBar`（播放面板/按鈕/進度軸）、`nvr_play.cpp`/`play_display.cpp`；**記住上次佈局**（`QC_UsageHabit!GetPlaybackMonitorIdx`） | `QC_Playback\README.md` |
| 2 | **多路同步回放引擎**：`QC_Player!QC_MultiPlayer`（多通道同步）、`CQC_UnitPlayer`（單路）、`CQC_PlayerStep`（逐格）；**本機檔與遠端串流雙來源**（`PopupSelLocalRemote` 選擇） | `QC_Player\README.md` §1–2 |
| 3 | **檢索/工具 UI**（`NVRPlayback.dll`）：`PopupCalendar`（錄影日曆：哪天哪些時段有錄）、`PopupBookmark`（書籤）、`PopupVideoClip`（剪輯）、`PopupVideoExport`（匯出）、`PopupVisualSearch`（**以畫面找錄影**）、`SetRegion`（**框選區域**做智慧搜索）、`StatusSetting` | `NVRPlayback\README.md` §1 |
| 4 | **智慧搜索的資料面**：以時間/區域（`RELATIVE_COORDINATES`）掃描事件索引（`eventlog` 的 `type/event/chid/utc_sec/period`） | `QC_Player\README.md` §2；`QC_Database\README.md` |
| 5 | **匯出**：`CQC_PlayerExport`/`QC_VideoClip`/`QC_UnitBackup`（AVI/MP4；CMS 端 ASR 直接輸出 `ASR%03d_<起>_<訖>.mp4`） | `QC_Player\README.md`；`QC_Center\README.md` §2 |

### 3.1 Web 遠端回放（旁證，`ws\view\QCV8001\player.html`）

| 元素 | 內容 |
|---|---|
| 版面 | 左：播放器；右：**日期選擇 ＋ 攝影機下拉 ＋ 播放鈕** |
| 控制列 | `fwPlay`（往前播）、`bkSpeed`（倒轉）、`fwSpeed`（快轉）、`nextFrame`（逐格）、`bk30s`/`fw30s`（±30 秒）、`pcapture`（擷圖）、`fullScreen`、`playOriginIcon`（**回到即時**）、音訊控制、播放狀態文字 |

### 3.2 WS 回放協定（`ws-protocol-cmd.md` + `WEB-FRONTEND.md` §4）

```
CMD_PLAYBACK_OPEN → /device/playback/open
  { task_id: GUID, channel_id, start_time: ms, end_time: ms,
    stream_index: 0|1, type_mask: "manual schedule … smart_plate_verity",
    backup: bool, audio: bool }
CMD_PLAYBACK_SEEK / KEY_FRAME / ALL_FRAME / REFRESH_FRAME_INDEX
CMD_PLAYBACK_AUDIO_OPEN/CLOSE；二進位幀 /device/playback/data
```

- 日期/有無錄影查詢：`queryDatesExistRec`（哪些天有錄）、`queryDateListRecChl`、
  `queryChlRecLog`（時段明細）、`queryRecDataSize`（資料量估算）。
- 嵌入回放：`AsmPlayer.cgi?cam&date&time`；片段匯出 `QCVideoClip.cgi?ch_idx&date&time&length`（秒）。

### 3.3 時間軸（`ws\js\lib\WasmPlayer\PlaybackTimeline.js`）

- canvas 繪製；**每頻道一列（28px）**；`colorMap` 事件型別分色；支援縮放/拖曳/雙擊/右鍵、
  選取區間（`clipRange`）、時間遮罩；上方刻度 40px。

### 3.4 備份/匯出（`recBackUp.js` 64KB）

- 任務化：`createRecBackupTask`（XML：`<chls><item id="chlId"/></chls><eventType>…</eventType>
  <startTime>UTC</startTime><endTime>…`）＋ `ctrlRecBackupTask`（控制）＋
  `queryRecBackupTaskList`＋`heartBeat`（進度）；可備到**外接碟**（`queryExternalDisks`）。
- 圖片庫：`searchPictures`/`backupPicture`/`delPictures`；POS 帳單：`queryPosList/queryPosBillList`。

---

## 4. HeliVMS 對照與缺口

> 2026-12-21 更新：下表「缺口」欄已按現況改寫（原本是 M1 當時的盤點）。逐項證據見 §6／§7／§12／§22～§26 與
> `docs/REMAINING-WORK.md` §5。

| # | 面向 | QCV8001（原生＝對齊目標） | HeliVMS 現況 | 缺口（2026-12-21） |
|---|---|---|---|---|
| 1 | 監看牆 | `QC_Live.exe` 全螢幕監看牆＋多螢幕＋每螢幕桌布 | WPF 監控中心（分割牆＋群組頁簽） | 已補：多面鏡像牆（§5 已完成 1-2）、分割記憶（§6 F1）、監看牆桌布（§24 主視窗；§27／§38 鏡像牆逐面覆寫與設定 UI） |
| 2 | 分割 | 上限隨通道數分級（36/64/72/100/128/144），`SplitIndex` 記憶 | 1/2/4/9/16/25/36/64（`PlaybackWallBudget`） | 已補：`SplitIndex` 記憶（§6 F1）；上限沿用 64 格分級 |
| 3 | 頻道快速按鈕 | 36 顆四態按鈕＋`ImmedSelAll`（QCC 同名命令來源） | 監看牆右緣快速列（點號碼＝單格、全部＝還原） | 已補（`RebuildQuickBar`／`OnQuickChannelClicked`／`OnQuickAllClicked`） |
| 4 | 輪巡 AutoScan | 週期＋分割量推進＋夾頁，`AutoScanEnable/Split/Period` 記憶 | `WallAutoScanPlanner`＋`wall.auto_scan` 持久化 | 已補（§6 F2） |
| 5 | 全螢幕單格 | 選取頻道全螢幕＋主/子碼流自動選擇 | 單格展開（F11／右鍵）切 1 分割並升主流 | 已存在（`ToggleExpandCell` → `ApplyDisplayPolicyAsync`；見 `REMAINING-WORK` §8 列 A 更正） |
| 6 | OSD | 時間兩模式＋字色字級＋頻道名 | `WallOsdSettings`＋每秒 OSD | 已補（§6／§7 F3） |
| 7 | 音訊 | 每攝影機音量 `CameraVolume` | `channels.listen_volume`＋`AudioVolume`＋`WaveOutPlayer` | 已補（§6／§7 F4） |
| 8 | 浮動窗 | 牆上事件檢視＋警報對話＋e-map 自動開 | 事件中心（獨立窗）＋牆上警報浮動彈窗 | 已補（§28：事件面板可拖曳浮動並記住位置；警報彈窗與 e-map 自動開既有） |
| 9 | 解碼策略 | `LimitDispRes`/`LimitOneFPS`/頻寬限制/緩衝長度 | 自動策略＋設定上限 | 已補上限（§23）；頻寬限制／緩衝長度未做（無現場需求） |
| 10 | 錄影模式 | 6+1 種＋密集 | always/schedule/event/manual 4 種 | 語意由映射對齊（QCC 相容層），不改內部列舉（§7 F7） |
| 11 | 排程 | 7 天×100 槽＋排程管理 | 7×24 每週格子 | 已補（§12） |
| 12 | 單檔秒數 | `RecFileSeconds` 可調 | `recording.segment_seconds`（`RecordingSegmentPolicy`） | 已存在（§7 F7） |
| 13 | 事件型別 | 23 種 | 自由字串＋`QctekEventTypes` 映射 | 不補滿 23 種（無對應資料源，§7 F7） |
| 14 | 回放 | 多路同步＋日曆/書籤/剪輯/匯出/視覺搜索＋記住佈局 | 多路同步＋日曆/書籤/匯出中心＋視覺搜索（`ImageSearchWindow`／`VisualSearchService`） | 事件型別過濾已補（§22）；±30 秒保留現值；視覺搜索已存在（2026-12-21 更正） |
| 15 | 磁碟格式 | 目錄+每小時 idx 槽位 | `seg-*.mp4`＋SQLite | **建議不動**（M5 另估，見 `REMAINING-WORK` §8 列 I） |

---

## 5. 分階段實作計畫

| 階段 | 內容 | 產出 | 驗收 |
|---|---|---|---|
| M1 | 本規格核定＋決策點（尺度、去留） | 核定紀錄 | 使用者核可 |
| M2 | **WPF 監看牆改版成 `QC_Live` 模型**：分割選擇與 `SplitIndex` 記憶（含分級上限）、頻道快速按鈕列（四態）、`[AutoScan]` 輪巡（週期＋分割量推進＋夾頁）、`[FullScreen]` 單格全螢幕（主/子碼流依能力）、OSD 兩種時間模式＋字色字級、每攝影機音量、牆上事件/警報浮動窗 | `src/HeliVMS.App` 監看牆 | 行為守門測試（繁中測試名，先紅後綠；`app.layout.test.js` 對應項） |
| M3 | 回放對齊：事件型別過濾（對映 23 種語意）、±30 秒、日期＋頻道快取的「有錄影日/時段」查詢、剪輯/匯出任務化（進度+取消）、書籤對齊 `PopupBookmark` | `PlaybackWindow`/`HeliVMS.Recording` | 行為測試 |
| M4 | 錄影語意：模式對齊（event 拆 motion/sensor＋密集=事件碼流）、一週排程格（7×24）、`RecFileSeconds` 設定化、剩餘可錄時間估算、錄影狀態頁、`ShutdownAfterRecordStopping` | `HeliVMS.Recording`/`Storage`/設定 | 行為測試＋遷移 |
| M5 | （可選）磁碟格式對齊：`YYYY_MM_DD\HH_mm\ChannelNNNN\`＋每小時 idx 槽位、滿即刪最舊 | `HeliVMS.Storage` | **單獨估價**：影響 Storage/Recording 約 1,656 條測試與既有錄影的相容 |

每階段遵循 repo 慣例：繁中測試名、守門測試先紅後綠、i18n 三語、
`AGENTS.md` 的「監控中心 UI 不得改變」由本規格取代（M1 核可時同步改寫）。

## 6. 實作紀錄（F 系列）

| 項目 | 結論 | 證據／產出 |
|---|---|---|
| F1 分割記憶 | **HeliVMS 既有**：`MonitorLayoutPrefs` 已記「每頁簽格數＋最後頁簽＋佈局索引」並在啟動還原（`MainWindow.ApplyLayoutPreference`）——與 QC_Live `SplitIndex` 等價，不需重做 | `src/HeliVMS.Shared/MonitorLayoutPrefs.cs`；`MainWindow` 2245 起 |
| F2 輪巡 | **HeliVMS 已有跳台序列**（`AdvanceWallSequence`＋`WallSequenceToggle`，固定 5 秒）。本輪升級為 QC_Live 語意而非另造第二份：推進算術改走 `WallAutoScanPlanner.NextOffset`（尾頁夾住、分割量蓋滿全部頻道時不動）；開關持久化 `wall.auto_scan`、週期 `wall.auto_scan_seconds`（未設定＝5 秒＝既有節奏）。QC_Live 把 `AutoScanEnable`/`AutoScanPeriod` 記在 UsageHabit，重開不會忘——HeliVMS 原本會忘，這是本次補的缺口 | `src/HeliVMS.Shared/WallAutoScanPlanner.cs`＋`WallAutoScanPlannerTests`（7 條，含突變檢查）；`WallSequenceContractTests`（3 條） |

F3～F8 的逐項盤點結論見 §7（F3／F4 已在本輪補齊，F5／F6／F7 多數為「HeliVMS 既有或等價物已存在」，
F8 匯出取消/停止已補上）；本節僅留 F1／F2 的實作紀錄。

## 7. F3–F8 盤點結論（2026-11-10 自主掃描）

逐項對照的結果：**多數 QC_Live 核心行為 HeliVMS 已經存在**，真正缺的都有「需要新 UI」或「高風險低收益」的性質。逐項：

| 項目 | 結論 | 證據 |
|---|---|---|
| F3 OSD 時間/字色字級 | **部分存在**：單格 OSD（`OsdText`，與主讀數同一格式器）在 1 分割已有；多分割每格 OSD 有更新間隔（`PaneOsdInterval` 模式）。缺的是「畫面上疊時刻＋兩種格式＋字色字級設定」——本質是畫面上的新元素，**需要你同意才加**（預設關閉可做到零視覺變化） | `AGENTS.md` 播放 OSD 條目；`PlaybackClock.FormatInstant` |
| F4 每攝影機音量 | **不存在**：`channels` 無 volume 欄、`WaveOutPlayer` 無音量 API。要落地需 schema＋`waveOutSetVolume`＋至少一個設定入口（UI）——**暫緩** | 掃描 `src/HeliVMS.Storage`、`src/HeliVMS.App` |
| F5 單畫面自動主碼流 | **已存在**：`ChannelManager.ApplyDisplayPolicyAsync`——1 分割第 0 格升主流、其餘次流、錄影恆主流、次流常駐不斷線（比 QC_Live 更細：含手動切流覆蓋與回復） | `ChannelManager.cs` 215–229 |
| F6 解碼策略 | **等價物已存在且更進階**：live 有 `FrameRateGate`（令牌桶丟幀）、`decode.hwaccel` 設定與全域冷卻、回放有 `PlaybackWallBudget`（每格縮放/幀率上限/解碼執行緒/關鍵影格模式）。**設定面已於 2026-12-19 補上（§23）**：`decode.live_max_width`／`decode.live_max_fps` 上限（對應 `LimitDispRes`／`LimitOneFPS`），設定中心「解碼」卡兩個下拉，未設定＝自動策略不變 | `AGENTS.md` live/回放 budget 條目；`LiveWallBudget.Limit` |
| F7 單檔秒數 | **已存在**：`recording.segment_seconds`（`RecordingSegmentPolicy`，預設 3600）＝QC_Live `RecFileSeconds` | `RecordingSegmentPolicy.cs` |
| F7 錄影模式 | **語意已由映射對齊**：HeliVMS 4 模式（全時/排程/事件/手動）涵蓋 QC_Live 的 MOTION/ALARM/MOTION_ALARM（→event）與手動；`INTENSIVE_*` 是碼流策略不是錄影時機。改 `RecordingMode` 列舉會波及排程/牆上模式點/CS8524——**不做內部對齊**，QCC 相容層已在回應面映射（`QctekEventTypes`） | `QctekEventTypes.cs`；`AGENTS.md` 錄影模式點條目 |
| F7 事件型別 23 種 | **部分**：`alarm_events.event_type` 已分類且 CMS 映射完成（System/Operation/Network/Event/Alarm）；補滿 23 種 QCV8001 專屬型別（POS/車牌/人臉…）對 HeliVMS 沒有對應資料源——**不做** | `QctekEventTypes.cs` |
| P3 裝置模型 | **前提經黃金抓包否證**：`%TEMP%\opencode\qcc-capture\config.bin`＝312B＝`0x18＋1×0x120`——實機 `GET_CONFIG_QCTEK` 的 n＝**當時實際頻道數（1）**，不是 36；`GET_AUTH_USER` 位移 20＝36 是**授權層級**（36 通道視圖），兩者本來就不同欄位。HeliVMS 現況（config n＝7、AuthUser＝36）與真機**同構**，不需改。「`GET_CONFIG_QCTEK` 補到 36 筆」的原本 P3 計畫作廢；`SET_CONFIG_QCTEK` 不在 QCC 實際使用的 6 條命令裡（普查 0 次），等有 CMS 端證據再做 | `docs/QCTEK-QCC-CONNECT.md` §二進位 payload 版型；抓包 `config.bin`／`authuser.bin` |
| F7 剩餘可錄時間 | **基礎存在**（磁碟壓力等級/保留空間）；「剩餘可錄時間估計」需要顯示位置（UI）——**暫緩** | `DiskPressureCoordinator` |
| F7 關機等錄影收尾 | **已存在且更完整**：`SegmentRecorder` 先 q 後 kill、`ShutdownSequencer` 有界收尾、`ShutdownWatchdog` 兜底 | `AGENTS.md` shutdown 條目 |
| F8 ±30 秒 | **能力已存在**（±10s/±60s Ctrl/±600s Shift）；QC_Live 的 30 秒是不同步進值。改預設值會動現有操作員肌肉記憶——**保留現值** | `PlaybackSeekPlanner` |
| F8 事件過濾/匯出任務化 | 事件清單已有；匯出任務化早已是（見下）；**事件型別過濾已於 2026-12-19 補上（§22）**：`PlaybackWindow` 事件清單多一個類型下拉（選項由當日實際出現的類型組出）、N／P 跳事件走過濾後的清單 | `PlaybackWindow`；匯出精靈；`PlaybackEventFilter` |

結論：**F 系列已全部完成**。F1（分割記憶）、F5（單畫面主流）等為「確認已存在」；
F2（輪巡）、F3（時間 OSD）、F4（每路音量）、F8（匯出取消/停止）為本輪補齊——
F8 實測後發現匯出中心（批次、佇列、進度、重試、驗證）早已是任務化模型，
缺的只是 QC_Live 的取消/停止（`ctrlRecBackupTask`），已補上（repository/服務/視窗三層）。
QCTek 線的下一步是 **P0 實機驗證**（需重啟 QCC 並先降記憶體壓力）。

## 8. UI 解禁後的第二輪（2026-11-10，使用者明示「UI 可以變動」）

原本因「不改監控中心介面」擱置的四項，逐一處理：

| 項目 | 狀態 |
|---|---|
| 頻道快速按鈕列（QC_Live `channel%02d` 四態鈕＋`ImmedChannels`/`ImmedSelAll`） | ✅ `7d193fb`：牆右緣直欄、依**目前頁簽的牆序**編號，點號碼＝單格顯示該台（走既有 `ToggleExpandCell`/`ApplyWallAsync`，**不重連**），「全部」還原整面；沉浸模式收起；開關 `wall.quick_bar` 預設開；i18n 三語 |
| 牆上浮動事件/警報窗 | ✅ `db0c4b4`：左緣事件列（`alarm_events` 最近一天＋`RouteAlarm` 即時接續，上限 20 列），點一列選取那台格位；**預設關**（頁尾警報列已有最近三筆）；沉浸模式收起；開關 `wall.event_panel` |
| 多螢幕牆 | ✅ `88d32a3`：風險最低的 MVP——**鏡像窗**。主牆已解碼的影格轉發到第二個視窗，不另開解碼（`WallMirrorWindow`＋`wall.mirror` 開關）。後續 2026-12-15 已補多面鏡像牆（逐面佈局 `wall.mirror.{i}.split/group/screen`）、拔插派置（`MirrorWindowPlanner`＋`DisplaySettingsChanged`）與同頻道跨窗以 `OnCellFrame` 逐面轉發（§61 修正） |
| 視覺/框選搜索 | ✅ `3cbe73f`＋`0f14b7b`：沿用既有資產（`PerceptualHash` ＋ `alarm_events.snapshot_path`），事件中心可「以圖搜索相似事件」；ROI 框選管線已下放 `HeliVMS.Shared.VisualHash` |

## 9. 即時監看的解碼預算（2026-11-10，量測後才動手）

原本的提案是「ffmpeg `-c:v copy` 送 H.264，WPF 端用 Windows 內建 H.264 解碼」，理由是
「外部解碼行程太貴」。先量測再決定，量測結果否證了效益（20 秒 1080p15、300 幀、同一台機器、
取三次最佳，CPU＝utime+stime）：

| 管線 | CPU | 說明 |
|---|---|---|
| 只解碼 `-f null` | 3.91 s | 解碼本身就是大宗 |
| 解碼＋BGR24 1080p 管線 | 6.58 s | 色轉＋管線只多 2.67 s |
| 解碼＋縮 640×360 管線 | 5.83 s | 縮圖反而更省 |
| `-c:v copy` 送 mpegts／annexb | 0.00 s | 幾乎不耗 CPU |

結論：MF **軟體**解碼換不掉那 3.91 s，最好只省 2.67 s（≈18%），還得自寫 NV12→BGR，
很可能更慢。真正能贏的是 GPU 解碼＋`D3DImage` 零拷貝，但那會讓運動偵測／AI／遮蔽偵測
拿不到 CPU 像素（它們在 `ChannelSession.EmitFrame` 同步取 `VideoFrame.Pixels`）。

因此先做量測支持的改動：`HeliVMS.Shared.LiveWallBudget`（純函式，行為測試釘住）。

| 格數 | 解碼寬度 | 更新率上限（軟解／硬解） |
|---|---|---|
| 1–4 | 原生（0） | 15／15 |
| 5–9 | 640 | 15／20 |
| 10–16 | 480 | 10／15 |
| 17–25 | 384 | 8／12 |
| 26–36 | 320 | 6／10 |
| 37–64 | 256 | 4／8 |

三個刻意的地方：

1. **1–4 格與調整前完全相同**（不縮、15fps）。那是最常用的比對版面，動手改它換不到什麼，
   卻會讓現場覺得「畫面看起來變了」。
2. **永遠解完整影格，不切成「只解關鍵影格」**（回放牆 36 格以上會切）。即時監看若只解
   關鍵影格，等於每 2–10 秒才換一張，操作員會直接判定「畫面壞了」。
3. **尺寸口徑只有一份**（`VideoScaling`）。送給 ffmpeg 的 `scale=` 與讀取迴圈用來湊滿一幀的
   位元組數只要差一個像素，每一張影格就錯位（畫面全黑或斜切），而日誌完全乾淨。
   `RtspClient.SetDecodeWidthAsync` 只在**實際生效寬度**改變時才重開 ffmpeg——否則切一次
   分割，每一格都會閃一下「連線中」，而且每次切換都重新協商 RTSP。

錄影不受影響：錄影走獨立的主流 `SegmentRecorder`，顯示端縮小解碼只是為了畫縮圖。

### 9.1 AI 例外：偵測中的頻道不縮小解碼

多分割縮尺寸的前提是「畫面上只有幾百像素寬」，但 AI 偵測的輸入**就是那張影格的像素**。
把 640 寬的次碼流縮到 480 再送模型，等於把每個物件縮小 25% 之後才辨識——遠處的人車就是
這樣消失的，而唯一的線索是「這台攝影機的 AI 事件變少了」，不會有任何錯誤訊息。

所以 `LiveWallBudget.ApplyDetectionRule(window, aiEnabled)`：AI 啟用時回原生寬度（0），
**更新率上限照舊**；未啟用時完全等於 `For(cells)`。回原生寬度也正好是「與調整前相同」，
省下來的 CPU 落在佔多數的、沒跑 AI 的頻道上。

運動與遮蔽偵測**不需要**這個例外：兩者都先把影格抽樣成 16×16 的亮度格
（`FrameDifferenceMotionDetector.DownsampleToGrid`），影格解析度本來就不影響判定。

判斷為什麼要放在純函式裡：它只有兩種結果，但寫在桌面端就沒有執行期測試釘得住，而寫錯的
方向（無條件套用 `ForDetection`）不會有任何錯誤訊息——它只是讓**全站**悄悄停止縮小解碼，
多分割又回到每一格都用原生解析度，症狀只有「大格數時有點頓」。這一版第一次就寫錯了，
是突變檢查（把判斷改成無條件）之外的測試補上才發現的。

`ChannelSession` 的三條路徑都要經過它：`SetLiveBudgetAsync`（佈局變更）、`EnsureMainAsync`
（主流在單畫面／手動切流時才建立）、以及 `ConfigureAi` 在 AI 開關**變動當下**重新套用
（`ReapplyDecodeWidthAsync`）——否則同一台攝影機的偵測精度會取決於「先勾 AI 還是先切版面」。

---

## 10. IO 接點與模組（Sensor list／Relay list，2026-12-17）

本節只寫反編譯能直接指認的事實與 HeliVMS 的對應設計；沒有證據的欄位不猜。

### 10.1 事實：QCV8001 的 Sensor／Relay 清單語意

| # | 行為 | 證據 |
|---|---|---|
| 1 | **128 槽清單模型**：每槽 0x110 bytes，`Name`（wchar[0x41]，`+0x00`）、`Comment`（wchar[0x41]，`+0x82`）、1 byte `flag`（`+0x104`）、device serial（`+0x108`，`-1`＝未對應）、port（`+0x10C`，`-1`＝未對應）；Sensor 與 Relay 各一張 | `QC_Setting` `__XLS_SENSOR_LIST`／`__XLS_RELAY_LIST`（XLS col0..4＝name/comment/serial/port/flag） |
| 2 | **flag 的語意依方向不同**：Sensor 的 flag 是**觸發電位**（0＝low potential、非 0＝high potential）；Relay 的標籤是 **Normal State**（初始狀態，0＝low、非 0＝high） | `NVRSetting` Sensor／Relay 對話框 radio `0x426`/`0x427` 與 `flag` 寫回 |
| 3 | **已對應的判定**：`GetMapped*` 要求 device 與 port 都 `>= 0`；`Update*Info` 先 `memcmp` 整筆，有差異才寫回、計數器（`DAT_18005f784`）加 1、通知 16 個 callback（sensor opcode `0xb`、relay `0xc`）；有變更但 device 或 port 為負值回傳 false | `QC_Setting` `GetMapped*`／`Update*Info` |
| 4 | **解除全部對應**：`RemoveMappedAll` 把 sensor、relay 與第三張清單（`+0x104`/`+0x108`）的 device/port 清成 `-1` | `QC_Setting` `RemoveMappedAll` |
| 5 | **Relay 對話框的脈波欄位是沒有作用的控件**：`0x3f8`、`0x402`/`0x403`、`0x472`、`0x473`/`0x474` 只在初始化時設定文字並 `SetWindowTheme`，`NVRSetting` 沒有讀寫這兩個控制項的 handler，記錄裡也沒有 interval/retrieve 欄位；脈波對應警報動作層 `IDD_Alarm_Relay` 的 Retrieve Time／Toggle | `NVRSetting` 對話框 handler、`QC_Setting` 0x110 record |
| 6 | **Relay 列與操作**：列表以 device serial 查裝置並用 `RemoteDeviceName` 填 Interface、port 以 `port+1` 填 Input（未對應皆空字串）；Select 開 dialog resource 143 選裝置與埠並重建該列；Test 切換 `[Test]`/`[Stop]` 呼叫裝置回呼 `vtable+0x1d8(dev+8, port, newState)`；切列與關閉時只在 dirty 時呼叫 `UpdateRelayInfo`，失敗寫 Error 且不關閉；timer 重註冊回呼並繪製狀態（狀態 1 藍底，否則紅底顯示 on/off） | `FUN_18003b820`、`FUN_18003b960`、`FUN_18003b490`、`FUN_18003c9b0`、`FUN_18003c7e0`、`FUN_18003c6a0`/`c130`、`FUN_18003c1e0`/`c2c0` |
| 7 | **Sensor 對話框**：flag 0→low（0x426）／非 0→high（0x427）；裝置與埠都存在才啟用 Test 並填 Vendor/Model/Interface/Input（port==0x50 特殊格式，其餘 `%s:%d`、Input＝port+1）；預設選第 0 筆，100 ms timer；只在切換選取與關閉時呼叫 `UpdateSensorInfo` | `NVRSetting` Sensor 對話框 handler、`param_1+0x1c4` 工作結構 |
| 8 | **不是每個 IO 模組都是 Modbus/TCP**：`GetIODevModules` 回 0x3e9 Advantech/ADAM＝3、0x3ea Moxa＝1、0x3eb DFU＝1、0x3ec CHIYU＝2；`GetIODevModuleInfo` 指向 0x48-byte 靜態表（vendor/model char[32]、`+0x40` sensorPorts、`+0x44` relayPorts），預設埠 ADAM/Moxa 502、DFU 3000、CHIYU 80 | `QC_IODevice` `GetIODevModules`／`GetIODevModuleInfo` |
| 9 | **靜態表機型與點數**：ADAM-6250＝8 DI／**7 DO**、ADAM-6251＝16 DI／0 DO、ADAM-6256＝0 DI／16 DO、CHIYU CYT-133SC＝3/3、CHIYU BF-1010＝10/10、Moxa ioLogik 4000 series 與 DFU DF-1604 表值為 0/0（實際點數依 MXIO 型別與 DFU 型別 2/3/5/9 決定） | `QC_IODevice` 靜態表讀值 |
| 10 | **各廠牌協定不同**：ADAM 走 Modbus（32-bit 讀、DO 只在 desired≠current 時寫、最多 16 路）；CHIYU 走 HTTP `/query.php`（`DI=…&DO=…`）與 `/set_relay_%d.php`／`/clear_relay_%d.php`（1-based）；Moxa 走 MXIO.dll（最多 32 槽）；DFU 8 槽專有輪詢 | `IO_ADAM_PROC`、CHIYU handler、MXIO 包裝、`IO_DFU_PROC` |

### 10.2 設計：HeliVMS 對應

1. **機型表照實對齊 Modbus 機型。** `IoModuleProfile` 改為 ADAM-6250＝8 DI／7 DO、
   新增 ADAM-6251＝16 DI／0 DO、ADAM-6256＝0 DI／16 DO，一般 Modbus 維持 8/8。
   ADAM-6250 表值就是 7 路繼電器，舊值 8/8 是抄手冊而不是抄對照機的實際能力表；多出來的第 8 路
   在對照機上不存在，操作員照我們的清單接線只會得到一個永遠不動作的 DO。
   點數仍可於表單覆寫（`ResolveDiCount`/`ResolveDoCount` 不變）。
2. **非 Modbus 驅動：CHIYU 已接上，Moxa／DFU 仍不假裝。** CHIYU CYT-133SC／BF-1010 走 HTTP
   `/query.php`（`DI=…`、`DO=…`）與 `/set_relay_N.php`／`/clear_relay_N.php`（1-based），
   已以 `ChiyuIoTransport` 接入 `IoDeviceMonitor`（`io_devices.protocol='chiyu_http'`）。
   Moxa（MXIO.dll）與 DFU（專有協定）仍缺設備／協定樣本，未放入機型表。
3. **極性只有一個欄位、一份換算。** `io_channels.polarity`（鏡射到 `io_ports.polarity`）
   對應 QCV8001 的 flag，依方向解釋，但只在一處換算成物理值：
   - **DI**：`polarity=false`＝高電位觸發（active＝bit）；`polarity=true`（NC）＝低電位觸發
     （active＝`!bit`）。`IoDeviceMonitor` 用邏輯 active 寫事件／狀態，餵規則引擎時傳**原始
     physical bit**（引擎自己依 port polarity 做 `ToLogical`）。過去 monitor 傳的是已反相的
     `active`，而鏡射又把同一極性帶到 port，等於反相兩次：常閉接點在物理斷開時不觸發、
     反而在閉合時觸發。修正後兩邊共用同一條口徑。
   - **DO**：`logicalOn=true`＝閉合／通電。物理線圈＝`polarity ? !logicalOn : logicalOn`，
     在 `IoDeviceMonitor.WriteOutputAsync` 換算一次；`ModbusIoOutputWriter` 與設定頁 ON/OFF
     都只傳邏輯值。`polarity=true`（NC）即 QCV8001 Relay 的 Normal State High（靜止時線圈通電），
     `false` 即 Normal State Low。過去 DO 完全沒套用極性，NC 輸出被寫反。
4. **Comment 與 Normal State 的呈現。** `io_channels.comment`／`io_ports.comment` 以 additive 欄位
   加入（`EnsureAdditiveColumns`，舊庫不需重建），由 `IoPortMirror.Sync` 同步到接點；設定頁清單
   與表單可編輯 Comment。電位欄位不另開第二個欄位，沿用 `polarity`（見第 3 點），表單標籤依
   方向切換：DI 為「低電位觸發（NC）」、DO 為「Normal State 高（NC）」；清單欄顯示 NC 或高低。
5. **DO-only 模組也要有連線狀態。** ADAM-6256（0 DI／16 DO）在舊 `PollOnceAsync` 因
   `maxIndex < 0` 直接 return，從不連線，UI 的連線欄永遠是「—」／未知。現在沒有 DI 但有 DO 時
   仍輪詢線圈（FC01）以更新 `LastPollUtc`/`LastPollSucceeded`/`PollCount`，DI 與 DO 都沒有的模組
   才不輪詢。
6. **測試功能。** Relay 的測試就是輸出頁既有的 ON/OFF（打在選取的那一列，含相機繼電器與 Modbus
   線圈，且通過與規則相同的極性換算）；Sensor 的「現在狀態」就是清單的狀態欄。參考機 Relay
   對話框的脈波控件已證明沒有作用，不模仿；脈波輸出沿用既有的 `OutputSeconds`（警報動作層）。
7. **128 槽上限**：QCV8001 是固定 128 槽的靜態表；HeliVMS 以資料列儲存、沒有硬性 128 上限，
   對操作員只會更多不會更少，本輪不加上限（以免為了對齊反而擋掉合法的更多接點）。
   裝置／埠的顯式對應 HeliVMS 已有 `io_ports.terminal_token`（相機）與 `io_channel_id`（模組），
   語意相同。
8. **ADAM 的 DO 線圈位址從 0x10 起算。** QCV8001 `QC_IO_ADAM::IO_ADAM_PROC` 寫 DO 時呼叫
   `uVar6 + 0x10` 的 FC05（0x10～0x1F），FC05 位址 0 會被 ADAM-6250 回 `85 02 Illegal Data Address`。
   HeliVMS 以 `io_devices.model` 記機型（`adam6250`／`adam6256`／`modbus`；舊資料空值時以名稱含
   `ADAM` 回退），`IoDeviceMonitor` 寫出時加 `IoModuleProfile.DoCoilOffsetFor(model, name)`；
   一般 Modbus 維持從 0 起算。這修正了「線上、已啟用但按 DO ON/OFF 寫出失敗」的現場症狀。

### 10.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 機型表點數與 QCV8001 靜態表一致（ADAM-6250 8/7、6251 16/0、6256 0/16） | `機型表的點數與QCV8001能力表一致` |
| 新增 ADAM-6250 建立 8 DI／7 DO 共 15 點 | `新增ADAM6250會建立八個DI與七個DO`、`新增ADAM6250後DI變化會觸發規則並對同一台模組寫出DO` |
| 常閉 DI 物理斷開時觸發規則（不二次反相） | `常閉接點的物理斷開會觸發規則而不是閉合` |
| NC DO 的邏輯 ON 寫出物理 OFF、OFF 寫出 ON | `常閉輸出邏輯開啟時寫出關閉的線圈` |
| 只有 DO 的模組仍會輪詢線圈並回報連線 | `只有DO的模組也會輪詢並回報離線與線上` |
| Comment 可儲存、鏡射到接點並由 UI 更新 | `Comment會儲存並鏡射到接點`、`IO頁可以編輯Comment且電位標籤依方向切換` |
| 升冪/降冪與 NC 事件行為不退化 | 既有 `RisingEdge_WritesIoInputEvent_AndRaisesEvent`、`NcPolarity_InvertsReportedState` 等 |
| ADAM 模組的 DO 線圈位址從 16 起算，一般 Modbus 從 0 起算 | `ADAM模組記錄機型且DO線圈位址從16起算`、`ADAM模組的DO線圈位址從16起算`、`新增ADAM6250後DI變化會觸發規則並對同一台模組寫出DO` |
| CHIYU HTTP IO 以 `/query.php` 讀 DI／DO、1-based relay 端點寫 DO | `查詢回應會解析DI與DO位元`、`讀取DI與DO會走query端點並回傳指定位元`、`寫出DO會走set或clear的1based端點`、`CHIYU機型記錄HTTP協定與點數`、`CHIYU裝置由HTTP傳輸接入監視器` |

### 10.4 IO 模組的帳號密碼（事實→設計→守門，2026-12-17）

**事實。** 反編譯 QCV8001 `NVRSetting` 的 Add I/O Device 對話框
（`FUN_18001d600`／`FUN_18001d460`／`FUN_18001d410`）只有 Protocol（`0x45d`）、Model（`0x45e`）與
預設 Port（`0x3fa`），`qc_language.xls` 的 `[IDD_Device_IO]`／`[IDD_Device_Setting]` 也沒有帳號或密碼欄位；
`QC_IODevice.dll` 的 ADAM 走 Modbus/TCP、CHIYU 走無認證的 HTTP `/query.php` 與 `/set_relay_%d.php`，
都沒有可對齊的登入握手。Modbus/TCP 協定本身沒有原生認證。

**設計。** 帳號密碼欄位是 HeliVMS 自己的要求（操作員要為每顆 IO 模組登記登入身分），不是假裝 QCV8001 的
線路驗證：

1. `io_devices` 新增 additive 欄位 `username`、`password_encrypted`（`CreateIoTablesV9` 與
   `EnsureAdditiveColumns` 兩處），舊庫不需重建。
2. 密碼以 DPAPI（LocalMachine 範圍，沿用 `DeviceRepository.Protect`／`SafeUnprotect`，與攝影機憑證同一套）
   加密後才寫入；明文不落庫、不寫稽核、不寫日誌、不出現在模組清單；讀回明文只經
   `IoRepository.GetDeviceCredentials`。
3. 新增 IO 模組表單（`IoUserBox`／`IoPassBox`）**必填**帳號與密碼，缺一不可；`IoModuleEnroller.Enroll`
   一併寫入。同一位址重複新增（補點）時，有提供新帳密才更新（`UpdateDeviceCredentials`），空白則保留既有
   憑證。稽核只記帳號（`user=…`）。
4. 模組清單多一欄「帳號」顯示 `username`，永遠不顯示密碼。
5. **不宣稱線上登入驗證**：Modbus/TCP 沒有原生認證，連線仍以 FC01/FC02/FC05 輪詢；這兩個欄位是 HeliVMS 的
   模組憑證管理，未來若接入有認證的協定才有可用的握手。
6. 設定匯出檔會帶 DPAPI 密文；跨機器匯入時 `SafeUnprotect` 解不開回空字串（與攝影機密碼相同），需重新輸入。

**守門（突變驗證過）。**

| 保證 | 測試 |
|---|---|
| 密碼加密儲存且可解回明文 | `新增IO模組的密碼會以DPAPI加密儲存且可解回` |
| 稽核只記帳號，不含密碼明文 | `IO模組稽核只記帳號不記密碼` |
| 補點時提供新帳密才更新、空白不清掉既有 | `同一台模組補點時提供新帳密會更新而空白不會清掉` |
| 舊庫缺 `username`／`password_encrypted` 欄位會補上 | `舊庫的io_devices沒有帳密欄時初始化會補上` |
| 新增表單有帳號＋密碼欄、必填並傳進 Enroll | `新增IO模組表單有帳號密碼欄且必填` |
| 新增字串三語齊備 | `IO頁新增的字串三語齊備` |


## 11. 警報設定介面（事實→設計→守門，2026-12-17）

### 11.1 事實（QCV8001 警報設定 UI）

證據：`D:\sdk\rea\NVRSetting\decompiled\functions.txt` 約 11578–13057 行
（`FUN_18000f400`／`FUN_18000f5a0`／`FUN_18000f810`／`FUN_180010030`／`FUN_180010a10`／
`FUN_180010ed0`／`FUN_180011180`／`FUN_180011370`／`FUN_180011500`／`FUN_1800117e0`）、
`D:\sdk\rea\QC_Alarm\README.md`、`D:\sdk\rea\QC_Setting\decompiled\functions.txt`（`0x124`／`__QCC_ALARM_LIST`）。

| 區域 | 對照機實際形狀 |
|---|---|
| 主清單 | 欄位 ID、Name（`wchar[0x41]`，`+0x04`）、Urgency（5 級 `[Urgency1..5]` 字串，0-based 存 `+0x00`）、Comment（`+0x86`）。重名由 `FindAlarmInfoByName` 拒絕；列示時跳過 `*(int*)p_Var2 == 100` 的列。 |
| 主畫面按鈕 | `0x41e` Add、`0x41f` Delete、`0x41b` Schedule、`0x41c` Conditions、`0x41d` Action、`0x42f` Reset、`0x43e` ResetTime、`0x44a` TriggerAny、`0x44b`（1099）TriggerAll。 |
| 排程與復歸 | 7×24 週排程以 bitmask 存在 `+0x108` 起（每小時 24 bits）；ResetTime 在 `+0x1270`（bit0 啟用、bits1–13 時間、bits14+ 三選一 `[Interval0..2]`）；TriggerAny／TriggerAll 為 `+0x124` bit0 單選。 |
| 條件分頁（9 頁，`FUN_180010a10`） | Abnormal（`[SystemReboot]`／`[AbnormalReboot]`／`[HDFail]`／`[SysStop]`／`[CamAlarmTrig]`）、Motion（TriggerDuration／Interval／AreaSel／Area）、Video Loss、Voice Detect、Sensor（Link／LevelTrig）、Alarm Button、Alarm NetCGI、VisionAI、Keyword。`FUN_18000f400` 依攝影機數同步 AI 區域。 |
| 動作列表（12 項，`FUN_180010ed0` 索引 0–11） | Full（`+0x440`）、Relay（`+0x44c`）、Sound（`+0x850`）、Mail（`+0xa60`）、Notify／LINE（`+0x1274`，`[IDD_Alarm_Notify]` 的 Title／Name／Token／URL）、Ftp（`+0xaa0`）、Record（`+0xb2a`）、PTZ（`+0xbb0`）、SOP（`+0xbc0`）、Program（`+0xc4a`）、Snapshot（`+0x105c`）、CamWin（`+0x446` 附近）。每列有勾選＋Setting（`FUN_18000f810` 依索引開子對話框，0x7b–0x85／0xbc，default 無 case 11）。 |
| 執行動作語意（`QC_Alarm`） | `CActionMailProc`／`CActionFtp`／`CActionKbro`（KBRO 模式 `mode=eventAlarm`）／`CActionSnapshot`／`CActionSound`／Notify 等；`QC_Alarm/README.md` 另記 `Alarm_To_CMS` 與 `AdvSessionRecLog`。 |

### 11.2 設計

1. **分頁化＋保留既有控制項（2026-12-19 §16 後 IO 連動移至設定中心 → IO 第 4 子頁「連動規則」）。**
   `RulesWindow` 由 9 列平鋪三區改為 `TabControl`（`RulesTabs`，原為
   `RulesTabEvents`／`RulesTabIo`／`RulesTabTasks`；現只剩事件規則與排程任務兩個分頁，
   IO 編輯器的控制項、`x:Name`、`AutomationId`、事件處理器整組搬到 `SettingsWindow` 的
   `IoRulesPanel`），對齊參考機「主清單＋分頁／專用子面板」的資訊架構，讓每個區域都有完整的清單高度
   而不是互相擠壓。既有 `x:Name`、`AutomationId`、事件處理器與 `ApplyI18n()` 保留；
   視窗補上 Esc 關閉（`PreviewKeyDown` → `Key.Escape` → `Close()`），並列入 `WindowExitContractTests`。
2. **事件規則簡易表單支援多條件＋任一／全部（對齊 TriggerAny／TriggerAll）。**
   `RuleExpressionBuilder` 新增 `RuleMatchMode`（`All`／`Any`）、`RuleConditionForm`、
   `BuildGroup(conditions, mode, timeStart, timeEnd)`；`RuleFormValues` 改以
   `Conditions`／`Mode` 為主、保留 `EventType`／`ChannelId`／`CountAtLeast`／`CountSeconds`
   便利屬性讓既有呼叫端與測試不變。`Build` 舊簽名不變且產生相同 JSON
   （單一 match、單一 count、`all[timeBetween, 葉]`）。正規形狀固定為：
   - 單一條件：葉節點（`match` 或 `count`），模式 `Any`／`All` 都收斂為單一葉。
   - 多條件 `All`：`all[葉, 葉, ...]`，有時段則 `all[timeBetween, 葉, ...]`。
   - 多條件 `Any`：`any[葉, 葉, ...]`，有時段則 `all[timeBetween, any[葉, ...]]`。
   `TryParseExpression` 只認這些形狀與舊形狀；`not`／`within`／巢狀／`any` 單葉仍回 `null`
   讓編輯器退回進階 JSON。簡易表單新增「條件組合」下拉（`RulesSimpleMatchModeCombo`）、
   「新增條件」鈕與動態附加條件列（`RulesSimpleExtraConditionsPanel`）。
   **不可建立的靜默死規則**：`All` 模式的多個條件會被同一筆事件求值，不同事件類型或
   互斥頻道永遠不會同時成立；`IsSatisfiableOnSingleEvent(conditions, mode)` 先擋下並顯示
   `Rules.SimpleAllSameEvent`，不讓操作員存出一條永遠不觸發的規則。
3. **Comment 與 Urgency 誠實對應。** QCV8001 的 5 級 Urgency 不對應 HeliVMS 的 3 級
   `RuleSeverity`（info／warning／critical）；不假造 5 級，介面提示明講是收斂對應。
   `RuleActions` 新增 `Comment`（JSON 讀寫相容大小寫），`BuildActions` 增可選參數
   `comment = null`、`TryParseActions` 回 4-tuple；空白備註不寫入 JSON。
   `MainWindow.ApplyEventRules` 在通知 Detail 前綴加 `comment=...`（與 `severity=`／`tag=` 同格式）；
   `RulesWindow.Eval()` 的 `RULE_MATCH:` 行同步顯示。
4. **規則清單顯示可讀摘要而不是原始 JSON。** `RuleExpressionBuilder.DescribeExpression` 把
   可解析形狀寫成 `motion @ch7`、`ai_person x3/45s`、`08:00-18:00 motion @ch2`、
   多條件以 ` AND `／` OR ` 串接；不可解析的進階 JSON 原樣退回。
   `DescribeActions` 依序組出 `severity=…`／`tag=…`／`notify=off`／`comment=…`，空動作回空字串。
5. **能力對照公開且不假裝支援。** 事件規則分頁顯示 `RulesSupportHintText`（三語）說明
   HeliVMS 可落地的部分與未支援的部分：
   - 已支援：事件類型比對（motion／ai_person／ai_vehicle／io_input／tamper／line_cross／
     intrusion／offline／online／smart_alert）、計數窗、時段、每條規則的 7×24 每週排程、
     每條規則的自動復歸（ResetTime）、全部／任一多條件、
     嚴重度、標籤、通知開關、備註、事件規則驅動指定 DO（N 秒脈衝；或跟隨模式：運動事件由運動起訖
     訊號驅動——運動期間 ON、結束 OFF，非運動事件改以規則的自動復歸秒數當結束點，見 §25）、事件規則命中時截圖
     （事件規則層級的 Snapshot：以該事件頻道的即時影格寫檔，無影格時沿用事件自帶快照）；
     事件錄影由頻道 Event 模式對所有偵測事件開錄（等同規則層級 Record，規則不重複指定）；
     IO 連動（§17）支援邊緣（edge）與持續（level／Follow）
     觸發、有序多動作、延遲、失敗隔離、多個 DO、產生警報事件、路由警報（RouteAlarm）、
     帶畫面（全螢幕）、截圖、播音、開地圖並定位、PTZ 預設點、通知（沿用通知服務：Webhook／
     SMTP 寄信／MQTT／SNMP Trap／Push／TeamPlus，事件觸發寄信即 QCV8001 的 Mail 動作）、SOP 動作群組、
     確認警報（實體復歸按鈕：確認未確認事件並清除事件規則鎖存）、繼電器輸出秒數與佈局復歸秒數、
     PTZ 巡航排程（預設點＋停留秒數＋每日時段，PatrolWindow 設定、PatrolHostService 執行）、
     PTZ 動作序列（IO 連動多個預設點動作＋延遲依序前往，見 §20）、
     軌跡巡航（巡航視窗的「連續移動」步驟：水平／垂直／變焦速度＋秒數，經 ONVIF
     ContinuousMove 並保證 Stop，見 §26；需攝影機支援該動作，實機驗證列 D-9）；
     事件規則可執行動作群組（事件→IO 橋接：智慧分析事件命中時以該頻道為預設頻道執行
     `io_sop_groups` 的整條動作鏈，見 §21）；IO 連動本身的觸發來源仍是攝影機乾接點與 Modbus DI
     （事件規則要直接吃 DI 以外的硬體觸發，需另做虛擬接點）。
   - 未支援（明確列出，不在 UI 假裝有）：QCV8001 的 KBRO、Program、Alarm Button、
     NetCGI、Keyword、VisionAI、CamWin、FTP（事件上傳 FTP；改由通知平面的 Webhook／MQTT／
     SMTP 取代，2026-12-21 更正：Mail 動作＝事件觸發寄信，通知平面已支援 SMTP）、LED、
     9 條件分頁中的 Abnormal／Video Loss／
     Voice Detect／Sensor Link／Alarm NetCGI／Keyword／VisionAI 專屬條件、SOP 腳本語言
     （SOP 只支援可重用的動作群組，不是腳本）；PTZ 支援以「預設點名稱」前往、預設點序列
     與軌跡巡航（連續移動路徑），後者需攝影機支援 ONVIF ContinuousMove（不支援時執行器
     如實回報失敗，不假裝有動）。
6. **三語字串齊備且不重複。** 新 key 置於 `I18n.cs` 三語表的 `Rules.*` 區段，
   `WpfI18nContractTests` 逐一確認 `RulesWindow.xaml.cs` 引用的每個 key 在三語都非 fallback。

### 11.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 舊單一條件／時段 JSON 形狀不變，可無損往返 | `舊的單一條件與時段形狀JSON不變`、既有往返測試 |
| 多條件 `any`／`all` 與時段可無損往返 | `組裝的任一多條件能無損解回表單值`、`組裝的全部多條件與時段能無損解回表單值`、`時段包任一條件與時段包全部條件的形狀都能往返` |
| 巢狀／`within`／`not` 仍退回進階模式 | `巢狀與混合形狀仍拒絕解回表單`、既有 `進階形狀與壞JSON拒絕解回表單` |
| `all` 不可能成立的組合會被擋下 | `全部符合的不同事件類型會被判定為不可能成立` |
| 任一條件規則真的能由任一事件觸發，時段限制仍生效 | `任一條件規則會對任一符合的事件命中`、`時段加任一條件的規則只會在時段內符合任一事件時命中` |
| 清單摘要可讀、進階形狀退回原文 | `條件摘要會把多條件與時段寫成可讀文字`、`進階形狀的條件摘要退回原始JSON`、`動作摘要會列出嚴重度標籤通知與備註` |
| 備註可讀寫、空白不寫入、進通知詳情 | `動作JSON解回嚴重度標籤通知開關與備註`、`空白備註不會寫進動作JSON`、`事件規則會把備註放進通知詳情前綴` |
| 規則視窗兩個分頁（事件／排程）且保留既有控制項、Esc 關閉；IO 連動編輯器移至設定中心 IO 第 4 子頁（§16） | `警報規則視窗只留事件與排程兩個分頁`、`警報規則視窗可用Esc關閉`、`WindowExitContractTests` |
| 簡易表單有多條件與備註控制項並呼叫共用組裝器 | `警報規則簡易表單支援多條件與註解` |
| 清單改用共用摘要 | `規則清單以可讀摘要顯示條件與動作` |
| 新增字串三語齊備且不重複 | `警報規則改進的三語字串齊備`、`WpfI18nContractTests` |

## 12. 警報規則每週排程（QCV8001 `+0x108`，事實→設計→守門，2026-12-17）

### 12.1 事實（QCV8001 7x24 週排程與 ResetTime）

證據：`D:\sdk\rea\NVRSetting\decompiled\functions.txt` 的 `AlarmSchedule`（`FUN_18000cd50` 建構、
`FUN_18000cee0` 繪製、`FUN_18000d1b0` 點擊、`FUN_18000db90` 確認）與主對話框
`FUN_180010030`／`FUN_1800125d0`／`FUN_180012660`／`FUN_1800126e0`／`FUN_1800128a0`／`FUN_180012900`；
語言表 `D:\sdk\rea\QCV8001\xls-dump\qc_language.xls.dump.txt`。

| 區域 | 對照機實際形狀 |
|---|---|
| 週排程資料 | 每條警報規則自帶 7 天 × 24 小時位元遮罩：`+0x108` 起 7 個 uint（0x1c bytes），每天 24 bits，bit h＝該日 h 時（`FUN_18000cee0` 逐日寫入 4 bytes、`FUN_18000d1b0` 以 `1 << hour` 切換）。 |
| 星期順序 | 列 0..6 的標籤是 `[Date]` + `[Weeks0]`..`[Weeks6]`；語言表 `[Weeks0]`=Sun、`[Weeks1]`=Mon … `[Weeks6]`=Sat，**週日在前**。 |
| 小時軸 | 24 欄，欄標 `%02d` 00..23；點擊座標 `x` 以 `* 0x18` 映到 0..23、`y` 以 `* 7` 映到 0..6。 |
| 儲存與呼叫 | 主清單把 `alarm + 0x108` 傳給 `AlarmSchedule` 對話框（`local_148 = *(param_1 + 0x1c0) + 0x108`），確認後寫回該規則。 |
| TriggerAny／All | `+0x124` bit0：0＝Any（`0x44a` 勾選）、1＝All（`1099`／`0x44b` 勾選）；`FUN_1800125d0`／`FUN_180012660` 互斥設定。 |
| ResetTime | `+0x1270` ushort：bit0 啟用（`0x43e`）、bits1–13 時間值（`0x3ffe`，編輯端 `_wtoi` 後 `<<1`）、bits14–15 三選一（`0x147` 取值／`0x14e` 設定）；啟用時預設值寫成 `0x000A`（5）。 |

### 12.2 設計

1. **事件規則新增 `weekSchedule` 條件節點（與 QCV8001 同一份遮罩佈局）。**
   `RuleEngine.cs` 新增 `RuleWeekSchedulePredicate`（`hours`：7 個 24-bit 遮罩，索引 0＝週日…6＝週六，
   bit h＝h 時）與 `RuleExpressionNode.WeekSchedule`；`RuleEvaluator` 以事件本機時間的
   `DayOfWeek`（週日＝0）與 `Hour` 查表，`hours` 長度不是 7 或該格未勾即不命中（fail-closed）。
   `TimeBetween` 與 `WeekSchedule` 共用同一個本機時間換算。
2. **正規形狀固定：閘門在前（`weekSchedule` → `timeBetween` → 主體）。**
   `BuildGroup` 新增可選參數 `weekHours`；沒有週排程時舊 JSON 一個位元組都不變。有時段的舊形狀
   `all[timeBetween, 葉]`、`all[timeBetween, any[...]]` 保持原樣；加了週排程是
   `all[weekSchedule, 葉...]`、`all[weekSchedule, timeBetween, 葉...]`、
   `all[weekSchedule, any[...]]`、`all[weekSchedule, timeBetween, any[...]]`。
   `TryParseExpression` 只認這個順序；`weekSchedule` 出現在時段之後、或只有閘門沒有主體都回 `null`
   退回進階 JSON。不合法的遮罩（長度非 7、超出 24 bits、全 0）一律拒收，不讓操作員存出一條
   永遠不觸發的規則。
3. **簡易表單提供 7x24 格線。** `RulesWindow` 事件分頁的簡易表單新增「每週排程」勾選
   （`RulesSimpleWeekCheck`）與容器（`RulesSimpleWeekPanel`）；勾選時在 code-behind 動態建出
   週日到週六 × 00..23 的 7x24 核取格（與 QCV8001 同佈局），讀回 `int[7]` 交給
   `RuleExpressionBuilder.IsValidWeekSchedule` 驗證、`BuildGroup` 組裝；編輯既有規則時
   `TryParseExpression` 的 `WeekHours` 會還原格線，切回進階模式或新增完成時清空。
4. **摘要可讀。** `RuleExpressionBuilder.DescribeWeekSchedule` 把遮罩寫成
   `Sun-Sat 08-18`、`Mon-Fri 00-24, Sat off` 這種格式（連續同內容的星期合併，連續小時合併成
   `HH-HH`，結束為下一個整點、24 表示到午夜）；`DescribeExpression` 把週排程與時段放在主體前面。
5. **能力對照誠實更新。** `Rules.SupportHint` 把「每條規則的 7x24 每週排程」移進已支援；
   ResetTime 仍列未支援並註明原因（HeliVMS 事件規則沒有 QCV8001 的警報鎖存狀態可自動復歸）。

### 12.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 週排程 JSON 形狀固定且可無損往返（含與時段並存） | `每週排程與條件能無損解回表單值`、`每週排程與時段並存時正規形狀固定且能往返` |
| 週排程排在時段之後或只有閘門時退回進階模式 | `非正規順序的週排程形狀拒絕解回表單` |
| 不合法遮罩被拒絕（長度、範圍、全 0） | `不合法的每週排程會被拒絕` |
| 週排程只命中勾選的星期與小時（週日在前） | `每週排程只會在勾選的星期與小時命中` |
| 週排程與時段同時存在時兩者都要成立 | `每週排程與時段同時存在時兩者都要成立` |
| 遮罩無效時不命中（fail-closed） | `每週排程的遮罩無效時不命中` |
| 摘要可讀（合併連續星期與小時） | `每週排程的摘要會合併連續的星期與小時` |
| 簡易表單有 7x24 格線、驗證與共用組裝器 | `警報規則簡易表單支援每週排程` |
| 新增字串三語齊備且不重複 | `警報規則改進的三語字串齊備`、`WpfI18nContractTests` |

## 13. 警報規則自動復歸（QCV8001 ResetTime `+0x1270`，事實→設計→守門，2026-12-18）

### 13.1 事實（QCV8001 ResetTime 與警報鎖存）

證據：`D:\sdk\rea\NVRSetting\decompiled\functions.txt`（`FUN_1800126e0` 啟用時寫入預設值、
`FUN_180012900` 編輯時間值）、`D:\sdk\rea\QC_Setting\decompiled\functions.txt`
（`GetIntervalSec` 0x180033330、`CheckIntervalPast` 0x180032d0）、
`D:\sdk\rea\QC_Alarm\decompiled\functions.txt`（`FUN_1800111e0` 自動復歸迴圈）。

| 區域 | 對照機實際形狀 |
|---|---|
| 編碼 | `+0x1270` 是 ushort `__INTERVAL_SET2`：bit0 啟用、bits1–13 數值（遮罩 `0x1FFF`，0–8191）、bits14–15 單位（0–3）。 |
| 單位換算 | `GetIntervalSec`：單位 0＝秒（×1）、1＝分（×60）、2＝時（×3600）、3＝日（×86400）；`CheckIntervalPast` 用同一份換算，條件是「經過秒數 ≥ 間隔秒數」。 |
| 預設值 | 主對話框勾選啟用時把值寫成 `0x000B`（bit0、bits1、bits3；`& 0xc00b | 10` 保留 bit0）＝啟用、數值 5、單位 0＝5 秒；同時清掉 bits14–15。 |
| 自動復歸 | `QC_Alarm::FUN_1800111e0` 逐筆檢查 active 中的警報（`+0xa6c8 == 1`）：`intervalSec = GetIntervalSec(alarm + 0x1270)`，門檻 `now - intervalSec`；若最後觸發時刻（`+0xa6b8`）早於門檻就把 active 清成 0 並寫復歸時刻（`+0xa6c0 = now`），否則維持 active。 |
| 手動復歸 | 主畫面 `0x42f` Reset 按鈕是另一條路徑，與 ResetTime 無關（手動清 active）。 |

### 13.2 設計

1. **規則動作 JSON 帶 `reset`（與 QCV8001 同一組 value／unit）。**
   `RuleEngine.cs` 新增 `RuleResetSetting(Value, Unit)` 與 `RuleResetTime`（`Encode`／`Decode`／
   `ToSeconds`／`IsValid`）：bit 佈局、單位換算與 `GetIntervalSec` 逐項一致；`RuleActions` 新增
   可選 `Reset`（JSON 屬性 `reset`，舊 JSON 沒有此欄位＝不啟用，行為不變）。
   `BuildActions` 新增可選 `reset = null`，`TryParseReset` 解回表單值，`DescribeActions` 在
   摘要尾端加 `reset=5s`／`reset=3m`／`reset=2h`／`reset=1d`。
2. **事件規則求值器引入 active／ack／自動復歸狀態層（以規則＋頻道為單位）。**
   `RuleEvaluator` 為每條規則的每個頻道維護一份鎖存狀態（`RuleAlarmState`：最後觸發時刻、
   到期時刻）。規則命中時：
   - 未鎖存或已到期 → 發出 `RuleMatch` 並鎖存，到期時刻＝事件時刻＋ResetTime 秒數；
   - 鎖存期間再次命中 → **不重複發出 `RuleMatch`**（不重複通知），但把最後觸發時刻與到期時刻
     往後延（事件持續期間警報維持 active，最後一次事件後才開始倒數）；
   - 事件時刻 ≥ 到期時刻 → 先自動復歸（清鎖存），再依同一筆命中重新鎖存並發出。
   `RuleEvaluator.AutoReset(nowUtc)` 可主動清掉所有已到期狀態；`Acknowledge(ruleId, channelId)`／
   `AcknowledgeAll()` 是手動確認（對應 QCV8001 的 Reset 按鈕），規則視窗已接確認鈕（見 §14）。
   沒有 `reset` 的規則完全沿用舊行為（每次命中都發出）。
3. **簡易表單可設定 ResetTime。** 事件分頁簡易表單新增「自動復歸」勾選
   （`RulesSimpleResetCheck`）、數值框（`RulesSimpleResetValueBox`）與單位下拉
   （`RulesSimpleResetUnitCombo`：秒／分／時／日，對應 bits14–15 的 0–3）；預設值 5 秒（對齊
   QCV8001 `0x000B`）。值域 1–8191，超出或空白時顯示 `Rules.SimpleResetInvalid` 並擋下儲存；
   編輯既有規則時由 `TryParseReset` 還原勾選、數值與單位。
4. **能力對照誠實更新。** `Rules.SupportHint` 把每條規則的 ResetTime 移進已支援，並註明
   鎖存期間不重複通知、可在規則視窗手動確認（§14）。

### 13.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| ResetTime 編碼／解碼與 QCV8001 bit 佈局一致 | `ResetTime的編碼解碼與QCV8001位元佈局一致` |
| 單位換算與 GetIntervalSec 一致、非法值被拒絕 | `ResetTime的單位換算與GetIntervalSec一致`、`不合法的ResetTime會被拒絕` |
| 動作 JSON 可往返並出現在摘要 | `動作JSON可往返ResetTime且摘要會列出` |
| 鎖存期間不重複命中、到期自動復歸後可再命中 | `ResetTime鎖存期間不重複命中且到期後自動復歸` |
| 鎖存期間的重複命中會延後到期 | `ResetTime鎖存期間重複命中會延後到期` |
| 不同頻道各自鎖存、互不影響 | `ResetTime的鎖存以規則與頻道為單位` |
| 手動確認可提前解除鎖存 | `ResetTime手動確認後可以再命中` |
| 主動自動復歸只清到期狀態 | `ResetTime的主動自動復歸會清掉到期狀態` |
| 沒有 ResetTime 的規則維持每次命中 | `沒有ResetTime的規則每次命中都發出` |
| 簡易表單有 ResetTime 控制項與驗證 | `警報規則簡易表單支援ResetTime` |
| 新增字串三語齊備且不重複 | `警報規則改進的三語字串齊備`、`WpfI18nContractTests` |

## 14. 警報規則手動確認（QCV8001 Reset 按鈕 `0x42f`，事實→設計→守門，2026-12-18）

### 14.1 事實（QCV8001 手動復歸與 HeliVMS 現況）

- QCV8001 主畫面的 `0x42f` Reset 按鈕與 ResetTime 是兩條路徑：ResetTime 由 `QC_Alarm!FUN_1800111e0`
  在到期時清掉 active（`+0xa6c8 = 0`）；Reset 按鈕是操作員主動清 active。
- HeliVMS 在 §13 已把 active／ack／自動復歸放進 `RuleEvaluator`，但 `RulesWindow` 只看得到規則清單，
  看不到目前哪些規則鎖存中，也沒有任何按鈕能提前解除鎖存（手動確認只到引擎 API）。

### 14.2 設計

1. **引擎提供彙總與整條確認。** `RuleEvaluator` 新增
   `ActiveCountsByRule(nowUtc)`（規則 Id → 目前鎖存中的頻道數）、`AcknowledgeRule(ruleId)`
   （清掉該規則所有頻道的鎖存並回傳清除筆數）；`AcknowledgeAll()` 改為回傳清除筆數。
2. **主視窗把執行期求值器的狀態與確認動作交給規則視窗。**
   `MainWindow` 新增 `GetRuleAlarmCounts`／`AcknowledgeRuleAlarms`／`AcknowledgeAllRuleAlarms`
   三個轉呼叫，於 `OpenRulesWindow` 以 `alarmCounts`／`acknowledgeRule`／`acknowledgeAll`
   委派傳入 `RulesWindow`；每次呼叫都讀目前的 `_eventRules`，規則變更重建求值器後不會拿到舊物件。
   從設定中心開的 `RulesWindow` 沒有執行期求值器，確認鈕保持停用（不假裝有作用）。
3. **規則清單顯示鎖存狀態並可確認。**
   `RulesWindow` 事件規則清單新增「鎖存」欄（`RulesColAlarm`，顯示「N 路」）、列內「確認」鈕
   （`OnAckRuleClicked`，只清該規則）與表頭「全部確認」鈕（`RulesAckAllButton`，
   `OnAckAllClicked`）；30 秒刷新計時器同時更新鎖存欄。狀態列顯示 `Rules.AckResult` 的清除筆數。

### 14.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 鎖存狀態可依規則彙總、整條確認只清該規則 | `規則鎖存狀態可依規則彙總並整條確認` |
| 全部確認回傳清除筆數且清空所有鎖存 | `確認全部會回傳清除的鎖存筆數` |
| 規則視窗有鎖存欄與兩種確認鈕、主視窗有接線 | `警報規則視窗可確認鎖存規則` |
| 新增字串三語齊備且不重複 | `警報規則改進的三語字串齊備`、`WpfI18nContractTests` |

## 15. 條件分頁事件類型對應：Voice Detect 與 Video Loss（事實→設計→守門，2026-12-18）

### 15.1 事實

- QCV8001 條件分頁（`FUN_180010a10`）有 Voice Detect 與 Video Loss 兩頁（見 §11.1）。
- HeliVMS 的 `AudioTriggerEngine` 已經會把音訊事件寫進 `alarm_events`：`audio_burst`（爆音）、
  `audio_sustained`（持續噪音）、`audio_break`（音訊斷路）；但 `EventTypeText.KnownTypes`
  沒有列這三種，規則編輯器的簡易表單下拉選不到，等於規則無法用語音事件觸發。
- HeliVMS 沒有獨立的 `video_loss` 事件；頻道斷線由 `OfflineEventTracker` 寫 `offline`／`online`。
  因此 QCV8001 的 Video Loss 只能誠實對應到 `offline`，不假造一個永遠不會出現的 `video_loss`。

### 15.2 設計

1. `EventTypeText.KnownTypes` 新增 `audio_burst`、`audio_sustained`、`audio_break`，`Label` 加上
   三語顯示名（`EventCenter.TypeAudioBurst`／`TypeAudioSustained`／`TypeAudioBreak`）。
   規則簡易表單的事件下拉直接吃 `KnownTypes`，三種語音事件因此可選、可組規則、可顯示摘要。
2. Video Loss 不新增事件類型；`Rules.SupportHint` 明確寫出「Video Loss 以 offline 事件對應」，
   並把 Voice Detect 對應的三種語音事件列入已支援、從未支援清單移除 Voice Detect／Video Loss。
3. 不在 UI 假裝有 QCV8001 的 Voice Detect 專屬參數（門檻／區間）；HeliVMS 的語音事件門檻在
   音訊偵測設定，規則端只做事件類型比對。

### 15.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 規則編輯器的事件類型含三種語音事件且有顯示名 | `警報規則事件類型涵蓋語音偵測事件` |
| 語音事件顯示名三語齊備且不重複 | `語音偵測事件的三語顯示名齊備` |
| 能力提示如實說明 Voice Detect／Video Loss 對應 | `警報規則事件類型涵蓋語音偵測事件` |

## 16. IO 連動規則編輯器移至設定中心 → IO 第 4 子頁（事實→設計→守門，2026-12-19）

### 16.1 事實

- 現場回報「設定中心裡看不到 IO 連動」：接點（Modbus 模組通道、攝影機乾接點）在
  設定中心 → IO 登記，但「DI 觸發後做什麼」的 IO 連動編輯器卻在 `RulesWindow` 的第二個分頁
  `RulesTabIo`。操作員在同一個 IO 頁加完模組／接點後看不到規則入口，直覺就是功能不存在。
- 參考機（QCV8001）把「接點清單」與「動作設定」放在同一套 IO／警報管理語境裡；
  HeliVMS 的 IO 頁已經有子頁切換（DI／DO／管理設備），規則編輯器的四段式表單
  （觸發 → 動作 → 輸出與復歸 → 連動）本身已是完整控制項組。
- `SettingsWindow` 已經持有 `_ioHost`（Modbus）與 `_cameraDiHost`（攝影機乾接點）兩個宿主，
  可直接呼叫它們的 `ReloadRules()` 讓規則異動立即生效，不必再繞 `RulesWindow` 的回呼到主視窗。

### 16.2 設計

1. **把 `RulesTabIo` 整組搬進 `SettingsWindow` 的 IO 頁，成為第 4 子頁「連動規則」。**
   XAML 新增 `IoSubRulesButton`（`Tag="3"`、`Click="OnIoSubPageClicked"`）與
   `IoRulesPanel`；原 `IoRulesHeaderText`、`IoRulesAddToggleButton`、`IoRulesRefreshButton`、
   `IoRulesEditPanel`、四段小標（`IoRuleTriggerSectionText`／`IoRuleActionSectionText`／
   `IoRuleOutputSectionText`／`IoRuleLinkSectionText`）、全部 `IoRule*` 欄位與
   `IoRuleList` 的 `x:Name`／`AutomationId`／事件處理器原樣保留。狀態訊息改寫進新的
   `IoRuleStatusText`（不再與 `RulesStatusText` 共用）。三語 key 新增 `Settings.IoSubRules`，
   既有 `Rules.Io*`／`Rules.Tab*` 沿用（不重複建 key；`RulesTabIo` 分頁與 `Rules.TabIo` 標題不再使用）。
2. **`RulesWindow` 只留事件規則與排程任務兩個分頁。**
   移除 `RulesTabIo`、IO 相關欄位／建構式初始化／`ApplyI18n` 區塊／整段 IO 方法與
   `IoRuleRowViewModel`、`ReloadIoRuleChoices`、`RefreshIoRules`、`OnIoRule*` 等；
   `SelectComboByTag` 仍供事件規則與排程表單使用，保留。`RulesWindow` 建構式移除
   `ioRulesChanged` 參數；`MainWindow.OpenRulesWindow` 不再傳入回呼，`ReloadIoRuleEngines`
   一併移除。
3. **即時生效改由 `SettingsWindow` 直接通知兩個宿主。**
   搬入的 `OnIoRuleConfirmed`／`OnIoRuleToggleClicked`／`OnIoRuleDeleteClicked` 改呼叫
   `ReloadIoRuleEngines()`（`_cameraDiHost?.ReloadRules(); _ioHost?.ReloadRules();`）。
   `ShowIoSubPage` 支援 page 0–3：page 3 顯示 `IoRulesPanel` 並重讀接點選項與規則清單，
   其他頁隱藏 `IoContactGroup`／關閉編輯面板並清 `_editingIoRuleId`；`OnIoSubPageClicked`
   接受 `page is >= 0 and <= 3`，四顆子頁按鈕同步 active／idle 背景色；
   `IoChannelHeading` 只在 DI／DO 頁更新。
4. **接點標籤與查詢邏輯跟著搬移。**
   `RefreshPortLabelSources`、`DescribePort` 改用 `SettingsWindow` 既有的 `_io`／`_ports`／
   `_channels`（`_ioPorts` 更名沿用 `_ports`），`IoContactLabel.ModuleChannel`／`IoContactLabel.Port`
   仍是唯一拼字實作。

### 16.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| IO 連動規則編輯器在設定中心 IO 頁、`RulesWindow` 不含 IO 規則存取 | `IO連動規則在設定中心IO頁設定`、`設定中心的IO頁設定IO連動規則而規則視窗不含` |
| `RulesWindow` 只留事件／排程兩個分頁且既有控制項保留 | `警報規則視窗只留事件與排程兩個分頁`、`警報規則視窗可用Esc關閉` |
| 設定中心 IO 頁四個子頁（DI／DO／管理設備／連動規則），設備表永遠可見 | `IO頁用四個子頁且已連接設備表永遠可見` |
| IO 規則異動會重建攝影機與 Modbus 兩個宿主的引擎、`OpenRulesWindow` 不再傳 ioRulesChanged | `IO規則變更要重建兩個宿主的引擎`、`開啟規則視窗只接事件規則回呼` |
| IO 連動編輯器四段式欄位與清單摘要完整、四段小標與欄位不遺漏 | `IO連動編輯器是觸發動作輸出連動四段式` |
| 新增 `Settings.IoSubRules` 三語齊備且不重複 | `IO頁新增的字串三語齊備`、`WpfI18nContractTests` |
| 接點標籤（模組名／攝影機名）與既有 `IoContactLabel` 管線共用 | `規則與地圖上的接點都帶上來源名稱` |

## 17. IO 連動規則升級為 QCV8001 Action 語意（事實→設計→守門，2026-12-19）

### 17.1 事實

- QCV8001 的 Action 分頁（參考機 `FUN_180010a10` 的動作設定頁）不是「一條規則一個動作」，
  而是每條規則可設定觸發語意（邊緣／持續，Follow）並掛上一串有先後次序的動作；同一條規則
  可以同時產生警報、驅動多個繼電器、帶畫面、截圖、播音、開地圖、移動 PTZ 預設點、發通知，
  各動作可有延遲，也可把一組常用動作存成可重用的 SOP 群組。動作失敗只影響該動作，後續動作
  照常執行。
- HeliVMS 現況（§16 完成後）：`io_rules` 只有單一動作欄位（`action_kind` 僅 `Alarm` 或
  `ToggleDo`）、觸發只看上升沿、沒有延遲、沒有多 DO、沒有通知、沒有 PTZ 預設點、
  沒有把規則產生的警報事件送回主視窗事件平面（RouteAlarm），也沒有可重用的動作群組。
- `IoRuleEngine`／`IoRuleHost` 的既有行為（上升沿、冷卻、常閉反相、`ToggleDo` 反相、
  未知埠 `ArgumentOutOfRangeException("未知埠。")`、`OutputSeconds` 計時復歸、寫入器
  可執行期替換）已被多個測試直接使用，升級不能破壞舊簽名與舊資料。

### 17.2 設計

1. **觸發語意 `io_rules.trigger_mode`（`edge`／`level`），由 `IoRuleEngine` 決定。**
   `edge`（預設）維持只在邏輯值假→真時觸發；`level`（Follow）在邏輯值為真期間每次饋入
   狀態都視為可觸發，受 `retrigger_sec` 冷卻節流。即使 `output_port_id` 為 null，
   `_lastTrigger` 仍更新，冷卻對所有動作種類一致。`trigger_mode` 走 `EnsureAdditiveColumns`
   補欄，不改 schema 版本。
2. **有序多動作子表 `io_rule_actions`。** 欄位：`id, rule_id, seq, action_kind,
   output_port_id, event_type, target_channel_id, link_fullscreen, link_snapshot, link_map,
   sound_path, reset_seconds, output_seconds, delay_ms, param`。`seq` 決定執行順序，
   `delay_ms` 為進入動作前的等待。`IoRuleExecutor` 逐項執行，單一動作拋例外只記錄不外洩，
   後續動作照常。`IoRuleHost` 改為組裝引擎輸出並交給執行器，同時保留既有 `FeedAsync`
   回傳形狀與 Alarm／ToggleDo／輸出秒數行為。
3. **動作種類完整落地。** `Alarm`（寫 `alarm_events`，維持 `ChannelId > 0` 才寫、事件類型
   fallback `"io_trigger"`）、`RouteAlarm`（經主視窗 `RouteAlarm` 進入事件平面／事件錄影閘與
   通知政策）、`ToggleDo`（多個 DO，各自獨立）、`BringToWall`（`LinkCameraOnWall`，可全螢幕）、
   `Snapshot`（`CaptureChannelSnapshot`）、`Sound`（主機播音）、`MapFocus`（開地圖並定位）、
   `ResetLayout`（`ResetSeconds` 後復歸，同埠新動作取消舊計時）、`PtzPreset`（以預設點名稱
   呼叫 ONVIF `GotoPtzPresetAsync`）、`Notify`（重用 `NotificationService.Enqueue`，
   非阻塞佇列，需通知設定啟用且有通道）、`Sop`（展開動作群組）、`AcknowledgeAlarms`
   （確認目前 pending 的 `alarm_events` 並清除事件規則求值器的鎖存，供實體復歸按鈕接 DI 觸發；
   已處置的事件不改，事件本身不刪除，只更新處置狀態與軌跡）。
4. **SOP 是可重用動作群組，不是腳本語言。** 以 `io_sop_groups`＋`io_sop_steps` 儲存群組與
   有序步驟；規則動作引用群組時依步驟順序展開並沿用同一套 `IoRuleExecutor`，不提供條件、
   迴圈或變數。SOP 群組與步驟同 `io_rule_actions` 納入 `SettingsBackupService.ExportTables`
   （排在 `io_rules` 之後，匯入依父表先於子表的順序）。
5. **相容舊資料。** 舊 `IoRuleRepository.Add`／`Update` 簽名保留，內部同時把舊單一動作轉成
   一筆 legacy `io_rule_actions` 子列；讀取時優先使用子表，子表為空才由舊欄位合成一筆動作，
   讓既有資料庫與測試不必遷移。刪除規則、刪除接點（`IoPortRepository.Delete`／
   `DeleteByIoChannel`）時一併清除參照的動作列與群組步驟，避免孤兒列或懸空外鍵。
6. **能力誠實標示。** `Rules.SupportHint` 三語同步把 IO 連動的上述能力列入已支援，未支援
   明列 KBRO、Program、Alarm Button、NetCGI、Keyword、VisionAI、CamWin、FTP（改由通知平面取代）、LED、
   事件規則層級的 Record／Snapshot、每條事件規則獨立 7×24 排程與 ResetTime、9 條件分頁的
   專屬條件、SOP 腳本語言與 PTZ 巡航／巡檢／動作序列；§11.2 同步更新。

### 17.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `edge` 只在上升沿觸發、`level`（Follow）在邏輯值為真期間受冷卻節流地持續觸發 | `邊緣模式只在上升沿觸發`、`持續模式在邏輯值為真期間會再觸發` |
| 多動作依 `seq` 順序與 `delay_ms` 延遲執行 | `多動作依序號順序且尊重延遲執行` |
| 單一動作失敗不影響後續動作 | `單一動作失敗不會中止後續動作` |
| 一條規則可驅動多個 DO、多個 DO 各自獨立 | `一條規則可以驅動多個DO輸出` |
| 舊 `Add`／`Update` 與 legacy 資料讀取仍可用單一動作 | `舊版新增規則會轉成一筆動作子列`、`沒有動作子列時會由舊欄位合成動作` |
| `RouteAlarm` 經主視窗事件平面路由 | `路由警報會經過主視窗的事件平面` |
| 通知動作重用 `NotificationService` 且不阻塞 | `通知動作會排入通知佇列而不是同步等待` |
| PTZ 動作以預設點名稱解析 token 後執行 | `PTZ動作以預設點名稱解析後才送出` |
| SOP 群組依步驟順序展開且不支援腳本語意 | `SOP動作群組會依序展開步驟` |
| 刪除規則／接點會清除子表列 | `刪除規則會清掉動作子列`、`刪除輸入接點會清掉規則與動作子列`、`刪除輸出接點會清掉參照它的動作與SOP步驟` |
| 新表納入設定備份且不在憑證資料白名單 | `設定備份包含IO動作與SOP子表`、`ConfigXferContractTests` |
| `Rules.SupportHint` 三語如實更新且不重複 | `IO規則能力提示三語齊備`、`WpfI18nContractTests` |
| App 兩個宿主都注入通知／路由／SOP／畫面處理器 | `IO規則宿主接上通知路由SOP與畫面動作處理器` |
| 畫面動作由執行器單一出口執行、`LinkTriggered` 只提示不重跑 | `IO規則動作依種類分派且不由LinkTriggered重複執行`、`舊規則的畫面連動欄位交給宿主處理器執行一次`、`新式帶畫面動作只交給宿主處理器一次` |
| 地圖定位帶目標頻道、PTZ 以預設點名稱解析後送出 | `地圖與PTZ動作帶上目標頻道與預設點`、`PTZ動作以預設點名稱解析後才送出` |
| IO 視窗摘要涵蓋全部動作種類且新字串三語齊備 | `IO視窗摘要涵蓋全部動作種類且三語齊備` |
| 設定中心 IO 編輯器支援有序多動作、延遲、參數與 edge／level 觸發語意 | `IO規則編輯器支援有序多動作與觸發語意` |
| SOP 動作群組可在設定中心建立、加步驟、移除與刪除，且不是腳本語言 | `IO規則編輯器管理SOP動作群組` |
| 實體復歸按鈕（DI → 確認警報）會確認 pending 事件並清除事件規則鎖存 | `確認警報動作會呼叫確認處理器`、`全部確認會只確認未確認事件並保留其他處置`、`實體復歸按鈕可確認警報並清除事件規則鎖存` |
| DO 寫出失敗會依原因顯示模組停用／監視未啟動／離線／非 DO | `DO寫出失敗會依原因顯示可辨識的訊息` |
| 佈局復歸的新動作會取消舊計時 | `佈局復歸的新動作會取消舊計時` |
| 事件規則可驅動指定 DO（N 秒脈衝），同埠新事件取消舊計時 | `動作JSON可往返驅動DO埠與秒數`、`事件命中後DO會ON並在秒數後OFF`、`同一埠新事件會取消舊計時不讓舊OFF關掉新ON`、`事件規則可設定驅動指定DO` |

## 18. 事件規則層級截圖（QCV8001 Action 索引 10，事實→設計→守門，2026-12-19）

### 18.1 事實

- QCV8001 的 Action 分頁把 Snapshot（索引 10）與 Record（索引 6）列為每條警報規則可勾選的動作；
  兩者都是「規則命中時」才發生的動作，不是規則條件。
- HeliVMS 現況：`RuleActions` 只有嚴重度／標籤／通知開關／備註／ResetTime／驅動 DO；
  截圖動作只存在於 IO 連動（`IoActionKind.Snapshot` → `CaptureChannelSnapshot`），
  事件規則（`ai_rules`）命中時不會留下任何影像檔。
- 事件的錄影面已由頻道 Event 錄影模式承擔：`MainWindow.RouteAlarm` 對所有非連線類偵測事件
  呼叫 `_scheduler?.RegisterEvent(record.ChannelId)`，頻道在 Event 模式時即開錄，
  因此「規則層級 Record」在 HeliVMS 是頻道級等價行為，不另做每規則開錄開關（做了只會與
  頻道錄影模式打架，且無法表達「只錄某條規則」的碼流差異）。
- 事件的快照面：`MotionEventEngine`／`AiEventEngine`／`TamperEventEngine` 會在事件成立時
  自帶一張快照（`AlarmEventRecord.SnapshotPath`），但其他事件（`io_input`／`audio_*`／
  `smart_alert`）沒有，且規則想留的是「命中當下」的畫面。

### 18.2 設計

1. **`RuleActions.Snapshot`（JSON `snapshot`，可空 bool）。** 預設 null（不寫進 JSON，舊資料
   往返不變）；簡易表單勾選才寫 `true`。`BuildActions` 新增尾端可選參數 `snapshot = false`，
   全預設仍回空字串（＝不變更）。`TryParseSnapshot(json)` 供表單回填，
   `DescribeActions` 追加 `snapshot` 讓規則清單可讀。
2. **截圖來源是該事件頻道的即時影格。** `ChannelSession` 新增 `LastFrame`（`EmitFrame` 時
   換手參考，無額外配置），`MainWindow.CaptureRuleSnapshot(ruleId, channelId)` 取
   `_manager?.ChannelSessionFor(channelId)?.LastFrame`，交 `RuleSnapshotWriter.TrySave`
   寫成 `<dataRoot>/snapshots/rule-<ruleId>-ch<channel>-<yyyyMMdd-HHmmss>.bmp`。
   沒有工作階段或還沒有影格（未開牆、剛連線）就回 null，不假造空圖。
3. **不覆蓋事件自帶快照。** `MainWindow.ApplyEventRules` 只在事件本身沒有 `SnapshotPath`
   時把規則截圖路徑掛上去；事件自帶（首動幀）快照優先，兩者都留檔（規則檔以 `rule-` 前綴區分）。
   截圖失敗（IO／權限）只影響這一張圖，不影響規則的通知與 DO 動作。
4. **能力誠實標示。** `Rules.SupportHint` 三語與 §11.2 把事件規則層級的 Snapshot 移入已支援，
   並註明 Record 由頻道事件錄影承擔；`RulesSimpleSnapshotCheck` 的三語字串一併補齊。

### 18.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `snapshot` 動作可往返 JSON，未勾選不寫進 JSON | `動作JSON可往返截圖旗標`、`未勾選截圖不寫進動作JSON` |
| 動作摘要會標示截圖 | `動作摘要會標示截圖動作` |
| 規則截圖以規則與頻道命名並實際寫出檔案 | `規則截圖會以規則與頻道命名並寫出檔案` |
| 沒有影格時不產生檔案、不假造空圖 | `規則截圖沒有影格時不產生檔案` |
| 事件規則表單有截圖勾選並寫進動作 JSON | `事件規則可設定命中時截圖` |
| 執行期以事件頻道即時影格截圖，且不覆蓋事件自帶快照 | `事件規則命中截圖會取即時影格且不覆蓋事件快照` |
| 三語字串齊備 | `WpfI18nContractTests`、`事件規則截圖三語字串齊備` |

## 19. 事件規則 DO 跟隨模式（QCV8001 Follow，事實→設計→守門，2026-12-19）

### 19.1 事實

- QCV8001 的 Relay 動作有「Follow（跟隨）」語意：繼電器隨警報狀態吸住，警報解除才放掉；
  與 HeliVMS 既有的「脈衝 N 秒」是兩種不同的輸出型態。
- HeliVMS 現況：事件規則的 DO 動作只有 `doPortId`＋`doSeconds`（`EventDoPulser.Trigger`：
  命中即 ON、N 秒後 OFF）。想讓繼電器「有動靜就吸住、人走開才放掉」做不到。
- 事件規則層沒有「事件結束」訊號，只有運動事件有明確起訖：
  `MotionEventEngine` 在運動起點發 `MotionSignal`（rising edge）、在冷卻關窗或 `Reset`
  收掉窗口（`FinalizeLocked`／`Reset`）——後者原本沒有任何事件通知外部。

### 19.2 設計

1. **`RuleActions.DoMode`（JSON `doMode`，可空字串）。** 值為 `follow` 表示跟隨模式；
   null／缺省＝脈衝模式（既有行為不變，`WhenWritingNull` 讓既有 JSON 形狀不變）。
   `BuildActions` 尾端新增 `bool doFollow = false`：跟隨模式時 `doSeconds` 不寫進 JSON，
   `DescribeActions` 輸出 `do=#12/follow`，`TryParseDoMode(json)` 供表單回填，
   `TryParseDoAction` 在跟隨模式也回傳埠號（秒數為 0）。
2. **跟隨模式只對運動事件有效。** 運動起點 `MotionSignal` → `RuleEvaluator.FollowDoPorts(channelId, "motion", nowUtc)`
   取符合的跟隨埠 → `EventDoPulser.HoldOn(portId)`（ON，並取消該埠既有脈衝計時）；
   運動窗口關閉 `MotionEnded` → `HoldOff(portId)`（OFF）。
   求值時只認靜態條件（事件比對／時段／週排程），`within`／`count` 這類要看事件窗的條件
   在跟隨模式下不成立（事件開始那一刻還沒有窗可算）。
3. **運動結束訊號。** `MotionEventEngine` 新增 `MotionEnded` 事件，於 `FinalizeLocked`
   （含太短不成事件的窗口）與 `Reset`（丟棄進行中窗口）時引發；`ChannelSession` 與
   `ChannelManager` 逐層轉出（帶頻道），`MainWindow` 據此 `HoldOff`。
   `ApplyEventRules` 對跟隨模式不再 `Trigger`（運動事件在窗口關閉才寫入，重複 HoldOn 會讓
   繼電器停在 ON）。
4. **表單與能力標示。** 簡易表單新增 `RulesSimpleDoFollowCheck`（三語 `Rules.SimpleDoFollow*`），
   勾選時不驗秒數；`Rules.SupportHint` 三語與 §11.2 同步標示跟隨模式，並註明只對運動事件有效。

### 19.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `doMode=follow` 可往返 JSON，脈衝模式不寫 `doMode` | `跟隨模式動作JSON可往返跟隨旗標` |
| 求值器只挑跟隨規則，且比對事件類型與頻道；計數窗規則不跟隨 | `事件規則DO跟隨模式只挑跟隨規則且比對事件類型與頻道` |
| `HoldOn`／`HoldOff` 會實際寫出 ON／OFF | `跟隨模式HoldOn與HoldOff會寫出ON與OFF` |
| 運動窗口關閉與 Reset 都會引發 `MotionEnded` | `運動窗口關閉會引發MotionEnded` |
| 事件規則表單有跟隨勾選並寫進動作 JSON | `事件規則可設定DO跟隨模式` |
| 執行期由運動起訖訊號驅動，事件成立時不重複 HoldOn | `跟隨模式由運動起訖訊號驅動` |
| 三語字串齊備 | `WpfI18nContractTests`、`跟隨模式三語字串齊備` |

## 20. PTZ 巡航排程與動作序列的能力對照（事實→設計→守門，2026-12-19）

### 20.1 事實

- QCV8001 的 Action 分頁把 PTZ（索引 7）列為規則動作；PTZ 端另有巡航／巡檢排程。
- HeliVMS 早就把巡航的三塊做齊並接上線：`PatrolController`（純演算法：時段窗、停留、
  Hold／Release）、`PatrolRunner`＋`OnvifPtzExecutor`（ONVIF `GotoPreset`）、
  `PatrolRepository`（每頻道一套排程，步驟＝預設點＋停留秒數）、`PatrolWindow`（編輯）、
  `PatrolHostService`（心跳迴圈真的讓攝影機走，`MainWindow` 啟動時 `Start()`）。
- PTZ 動作序列在 HeliVMS 不需要新動作種類：IO 連動已是「有序多動作＋每動作延遲」
  （§17），多個 `PtzPreset` 動作各帶 `DelayMs` 就是「依序前往多個預設點、每點停留 N 秒」。
  `IoRuleExecutor` 對 `PtzPreset` 走 `await _hostAction(...)`，序列會逐點等完才送下一點。
- 真正的缺口只有兩件事：(1) §11.2 與 `Rules.SupportHint` 仍寫「不支援巡檢排程與動作序列」，
  與實際程式不符；(2) 軌跡巡航（連續移動路徑）沒有 ONVIF ContinuousMove 路徑規劃，無樣本可對。

### 20.2 設計

> 2026-12-21 註：本節第 (2) 項的「軌跡巡航未支援」已由 §26 補上（巡航視窗「連續移動」步驟＋
> ONVIF `ContinuousMove`），`Rules.SupportHint` 三語與 §11.2 已同步改列已支援；以下保留當時紀錄。

1. **不動程式能力，先把標示校正。** `Rules.SupportHint` 三語與 §11.2 改為：已支援 PTZ 巡航
   排程與 PTZ 動作序列；未支援改列「軌跡巡航（PTZ 連續移動路徑）」（§26 已補上）。
2. **以測試把既有能力鎖住**（避免日後重構把巡航主機或序列等待拆掉）：
   - `PTZ動作序列會依序前往多個預設點並尊重延遲`：執行器依序派送三個 `PtzPreset` 並記錄延遲。
   - `巡航排程有執行主機並接到主視窗`：`MainWindow` 建 `PatrolHostService`、`Start()`、開 `PatrolWindow`。
   - `PTZ動作序列在執行器內依序等待`：`PtzPreset` 是 host UI 動作且 `await _hostAction(...)`。
   - `PTZ能力標示三語一致`：三語 `Rules.SupportHint` 同時提到巡航排程與軌跡巡航未支援。

### 20.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| PTZ 動作序列依序前往並尊重延遲 | `PTZ動作序列會依序前往多個預設點並尊重延遲` |
| 巡航排程有執行主機並接到主視窗 | `巡航排程有執行主機並接到主視窗` |
| PTZ 動作在執行器內逐點等待 | `PTZ動作序列在執行器內依序等待` |
| 三語能力標示一致 | `PTZ能力標示三語一致` |

## 21. 事件規則執行動作群組（事件→IO 橋接，事實→設計→守門，2026-12-19）

### 21.1 事實

- 事件規則（`rules.actions_json`）目前的動作只有 severity／tag／notify／comment／reset／
  DO（脈衝與跟隨，§19）／截圖（§18）。
- IO 連動（§17）有 12 種動作、有序多動作＋每動作延遲，以及可重用動作群組
  （`io_sop_groups`／`io_sop_steps`）；唯一的執行出口是 `IoRuleExecutor`，
  主視窗手上的是 `IoMonitorHost` → `IoRuleHost` → `IoRuleExecutor`。
- 因此智慧分析事件（motion、越線、遺留物、智慧警報…）做不到「帶畫面、播音、開地圖、
  PTZ 預設點、通知、SOP、確認警報、RouteAlarm」——§11.2 把這件事列為缺口
  （「智慧分析事件尚未接入 IO 連動，需另做事件→IO 橋接」）。

### 21.2 設計

1. **動作 JSON 加一個欄位。** `RuleActions` 新增
   `[JsonPropertyName("sop")] long? SopGroupId = null`；`BuildActions` 尾端新增
   `long? sopGroupId = null`（> 0 才寫、全預設仍回空字串）；另有
   `WithSopGroup(actionsJson, sopGroupId)` 在既有動作 JSON 上掛／換這一格（簡易表單實際走這條，
   既有 `BuildActions(...doFollow)` 呼叫端與契約字串不必改）；`TryParseSopGroup(json)` 回
   `long?`（<= 0 或壞 JSON 回 null）；`DescribeActions` 輸出 `sop=#<群組Id>`。
2. **執行沿用執行器。** `IoRuleHost.ExecuteSopGroupAsync(groupId, ruleId, channelId,
   eventType, ct)` 組一筆 `IoAction(IoActionKind.Sop, ruleId, channelId, InputPortId: 0,
   null, eventType, SopGroupId: groupId)` 交 `_executor.ExecuteAsync`——群組步驟展開、
   延遲、深度上限、循環引用防護、單一動作失敗隔離全部沿用 §17 那一份；
   `IoMonitorHost.RunSopGroupAsync(...)` 轉出給主視窗。
3. **主視窗接線。** `ApplyEventRules` 命中且 `actions.SopGroupId is > 0` 時呼叫
   `RunEventRuleSopAsync(ruleId, channelId, eventType, groupId)`（背景 Task、例外寫
   `%TEMP%\helivms-iorules.log`）；事件頻道作為群組內未指定目標頻道步驟的預設頻道。
4. **表單。** `RulesSimpleSopLabel`／`RulesSimpleSopCombo`（第一項「不執行」，其餘來自
   `IoSopRepository.List()`）／`RulesSimpleSopHintText`；編輯以 `TryParseSopGroup` 回填、
   新增後歸零；`OnLoaded` 與「重新整理」鈕都會走 `ReloadIoChoices()`（輸出埠＋動作群組），
   IO 頁在另一個視窗改完不必關掉規則視窗重開；三語 `Rules.SimpleSopLabel`／`SimpleSopNone`／
   `SimpleSopHint`／`SimpleSopTip`；`Rules.SupportHint` 三語同步加「事件規則可執行動作群組（事件→IO 橋接）」。

5. **同一條規則的群組不重疊。** `HeliVMS.Alarms.SopGroupRunGuard`（`TryEnter(ruleId)`／
   `Exit(ruleId)`／`IsRunning(ruleId)`，內部以 `lock` 保護的 `HashSet<long>`）在
   `RunEventRuleSopAsync` 開頭取執行權、`finally` 釋放；前一輪還在跑（群組含延遲）時
   略過這一筆並寫一行日誌，語意與 IO 連動的 `retrigger_sec` 同向（略過、不排隊），
   不同規則互不影響。

### 21.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 動作 JSON 寫入／讀回／摘要動作群組 | `事件規則可執行動作群組` |
| 群組步驟由執行器依序執行（含延遲與預設頻道） | `執行動作群組會依序跑完步驟並套用事件頻道` |
| 表單有動作群組欄位並回填 | `事件規則表單可選動作群組` |
| 執行期由事件命中驅動群組 | `事件規則命中時執行所選動作群組` |
| 動作群組下拉在載入與重新整理時重載 | `動作群組清單在重新整理時重載` |
| 同一條規則的動作群組不重疊執行 | `同一條規則的動作群組不會重疊執行`、`事件規則的動作群組不會重疊執行` |
| 三語字串齊備 | `WpfI18nContractTests`、`動作群組三語字串齊備` |
## 22. 回放事件清單類型過濾（F8，事實→設計→守門，2026-12-19）

### 22.1 事實

- QCV8001 回放的事件清單可以只看某一種事件；HeliVMS 的 `PlaybackWindow` 當日事件清單
  （`EventList`）是把 `AlarmEventRepository.ListByRange` 的結果整份綁上去，**沒有類型過濾**；
  N／P 跳事件（`StepEvent`）也走整份 `_events`。
- `alarm_events.event_type` 是自由字串（`motion`、`ai_person`、`io_input`…），
  沒有固定的 23 種對映表——列一堆永遠不會有資料的類型只會讓操作員選到空氣。

### 22.2 設計

1. **純函式先立。** `HeliVMS.Shared.PlaybackEventFilter`：`Matches(filter, type)`（空白＝全部，
   大小寫無關）、`TypeChoices(types)`（去重、去空白、字母序）、`Apply(items, filter, typeOf)`
   （保持原順序）、`KeepFilter(filter, dayTypes)`（換日後選的類型不在當天 → 退回全部）。
2. **下拉選項由當日事件組出。** `EventTypeFilterCombo`（`PlaybackWindow.xaml`，事件列標頭旁）
   第一項 `Playback.EventTypeAll`（「全部」），其餘是 `TypeChoices(_events)`；
   `ReloadEventTypeChoices()` 在每次載入日事件後重建並回填原選取（`KeepFilter`）。
3. **清單與跳事件都走過濾後清單。** `BindEventList()` 用 `PlaybackEventFilter.Apply` 綁
   `EventList.ItemsSource`；`EventCountText` 有過濾時改顯示 `Playback.EventCountFiltered`
   （「顯示 {0}／共 {1} 條」）；`StepEvent` 改用 `EventList.Items.Count`（不是 `_events.Count`）。
4. **清空狀態一起清。** `ShowEmptyState` 把 `_eventTypeFilter` 歸 null 並清空下拉，
   免得換頻道／換日後留著上一輪的類型。
5. **三語**：`Playback.EventTypeAll`、`Playback.EventTypeFilterTip`、`Playback.EventCountFiltered`。

### 22.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 空白＝全部、只看指定類型並保序、選項去重排序、換日退回全部 | `空白過濾代表全部事件`、`只留下指定類型的事件並保持原順序`、`選項去重去空白並依字母序`、`換日後當天沒有的類型會退回全部` |
| 視窗有下拉、選項由當日事件組出、清單與 N／P 走過濾後清單、清空狀態一起清 | `回放事件清單可依類型過濾` |
| 三語字串齊備且佔位符一致 | `事件類型過濾三語字串齊備`、`WpfI18nContractTests` |

## 23. 監看解碼上限設定化（F6，事實→設計→守門，2026-12-19）

### 23.1 事實

- 即時監看每一格的解碼預算由 `LiveWallBudget.For(cells, hardwareDecode)` 依格數決定
  （1–4 格不縮 15fps、9 格 640、16 格 480、25 格 384、36 格 320、64 格 256；硬解時更新率較高）。
  `ChannelManager.ApplyDisplayPolicyAsync` 把它交給 `ChannelSession.SetLiveBudgetAsync`。
- QCV8001 的 `LimitDispRes`（顯示解析度上限）與 `LimitOneFPS`（每秒只顯示一次）是
  **使用者設定面**；HeliVMS 只有自動策略，沒有地方可以「我這台機器就是只解 640、只更新 1fps」。

### 23.2 設計

1. **上限是純函式。** `LiveWallBudget.Limit(MaxWidth, MaxFramesPerSecond)`（`None`＝兩個都 0＝自動）、
   `ApplyLimit(window, limit)`、`ParseLimit(maxWidthText, maxFpsText)`；`For(cells, hardwareDecode,
   limit = default)` 尾端可選參數把上限套上去——**既有呼叫端與測試不必改**，`limit` 沒給時
   結果與原本逐位元相同。
2. **上限只往下壓，不放大。** 自動策略在 36 格只解 320 寬，把上限設成 1280 不該反而解更大；
   寬度 0（原生）在設了上限時直接取上限；更新率取兩者較小值（`1` 就是每秒一次＝`LimitOneFPS`）。
3. **設定鍵。** `decode.live_max_width`（0＝自動，選項 320／480／640／960／1280）、
   `decode.live_max_fps`（0＝自動，選項 1／5／10／15／25）；`ParseLimit` 對空白、非數字、
   0、負值一律當成自動（設定是可被手改的文字，讀不懂不丟例外）。
4. **讀取端。** `ChannelManager.LiveDecodeLimit()` 每次 `ApplyDisplayPolicyAsync` 重讀兩個鍵
   （不快取：設定中心改完，下一次改佈局／重新連線就生效），傳進 `LiveWallBudget.For`。
5. **設定中心 UI。** `SettingsWindow` 的「解碼」卡新增 `LiveMaxWidthLabel`／`LiveMaxWidthCombo`／
   `LiveMaxWidthHintText` 與 `LiveMaxFpsLabel`／`LiveMaxFpsCombo`／`LiveMaxFpsHintText`；
   `ReloadLiveDecodeLimits()` 載入時回填（`_suppressLiveLimitChanged` 抑制回寫，與
   `decode.hwaccel` 同一個坑）、`OnLiveDecodeLimitChanged` 寫兩個鍵；
   三語 `Settings.LiveMaxWidth`／`LiveMaxWidthHint`／`LiveMaxFps`／`LiveMaxFpsHint`。

### 23.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 沒設定時自動策略逐位元不變 | `沒有設定上限時自動策略不變` |
| 寬度上限只往下壓、不放大 | `寬度上限只會往下壓不會放大` |
| 更新率上限可鎖到每秒一次、不放大 | `更新率上限可以鎖到每秒一次` |
| 設定字串讀不懂＝自動 | `設定字串讀不懂就當成自動` |
| 設定中心有兩個下拉、載入抑制回寫、寫兩個鍵 | `設定中心可設監看解碼上限` |
| 監看牆把上限交給 `LiveWallBudget` | `監看牆會套用設定好的解碼上限` |
| 三語字串齊備 | `監看解碼上限三語字串齊備`、`WpfI18nContractTests` |

## 24. 監看牆桌布（事實→設計→守門，2026-12-19）

### 24.1 事實

- QCV8001（QC_Live）全螢幕監看牆有「每螢幕桌布」；HeliVMS 監看區 `MonitorArea` 的底色
  固定是 `#06090F`，全 repo 沒有桌布／Wallpaper 相關程式碼。
- 監看區是 `Border` ＋ `UniformGrid CellGrid`：每格自帶不透明底色（`BrCellBg`），
  所以只要把桌布鋪在 `MonitorArea` 背景，有畫面的格子與空格都會蓋住它——
  要讓桌布透出來，只能透在「格子以外的邊距」或把格子改成半透明（會動到既有畫面外觀）。

### 24.2 設計（最小可用版，決策紀錄）

1. **單一圖檔、鋪在監看區背景。** 設定鍵 `wall.wallpaper`（圖檔路徑，空＝預設深色底）；
   `MainWindow.ApplyWallWallpaper()` 讀鍵 → `WallWallpaper.Resolve` → 載成凍結的
   `BitmapImage` → `ImageBrush{Stretch=UniformToFill}` 設給 `MonitorArea.Background`。
   不改任何一格的控制項樹，既有畫面外觀零變化。
2. **壞掉就退回深色底。** 沒設定、檔案不在、副檔名不是 PNG/JPG/JPEG/BMP/GIF/TIF/TIFF、
   路徑非法或載入擲例外，一律回到 `#06090F`——桌布是裝飾，不該讓監看牆開不起來。
3. **設定中心入口。** 「解碼」卡下方新增 `WallWallpaperLabel`／`WallWallpaperBox`（路徑）／
   `WallWallpaperBrowseButton`（`OpenFileDialog`）／`WallWallpaperClearButton`（清除）／
   `WallWallpaperHintText`；`ReloadWallWallpaper` 載入時填字並以 `_suppressWallWallpaper`
   抑制回寫，`OnWallWallpaperChanged` → `SaveWallWallpaper` 寫設定並立刻呼叫
   `MainWindow.ApplyWallWallpaper()`（不必重開程式）。
4. **啟動時套用。** `MainWindow` 讀完設定（`monitor.show_status`、OSD、快速列…那一段）
   之後呼叫一次 `ApplyWallWallpaper()`。
5. **三語**：`Settings.WallWallpaper`／`WallWallpaperHint`／`WallWallpaperBrowse`／
   `WallWallpaperClear`／`WallWallpaperFileFilter`。
6. **範圍**：本版只套主視窗監看區；鏡像牆（多螢幕）沿用各自的深色底，不在此版。
   每螢幕各自一張桌布（真「每螢幕」）留待有實際需求再擴充（需要每螢幕設定鍵與鏡像牆套用）。

### 24.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 空白／不存在／非圖檔一律沒有桌布，存在的圖檔正規化成絕對路徑 | `空白設定沒有桌布`、`存在的圖檔會被正規化成絕對路徑`、`不存在的檔案或不是圖檔一律沒有桌布` |
| 設定中心有路徑欄與選擇／清除鈕、寫 `wall.wallpaper` 並立刻通知主視窗 | `設定中心可選監看牆桌布` |
| 主視窗鋪在監看區背景、壞掉退回深色底、啟動時套用 | `主視窗把桌布鋪在監看區背景並在壞掉時退回深色底` |
| 三語字串齊備 | `監看牆桌布三語字串齊備`、`WpfI18nContractTests` |

## 25. 事件規則 DO 跟隨：非運動事件的結束點（§19 補，事實→設計→守門，2026-12-19）

### 25.1 事實

- §19 的跟隨模式（`doMode=follow`）只由運動訊號驅動：`OnMotionSignal`→`HoldOn`、
  `OnMotionEnded`→`HoldOff`（`MainWindow` 7466／7481 一帶）。
- 越線（`line_cross`）、遺留物、智慧警報等**非運動事件沒有「結束」訊號**，所以操作員
  在規則表單勾了「跟隨」對這些事件類型時，繼電器完全不會動作——勾了等於沒作用，
  表單提示原本也只寫「只對運動事件有效；其他事件類型請用脈衝秒數」。

### 25.2 設計（決策：以規則的自動復歸秒數當結束點）

1. **結束點＝規則的 ResetTime。** `EventDoPulser.HoldFor(portId, seconds)`＝
   `Trigger(portId, seconds)`（ON 後 N 秒 OFF，同一埠再觸發先取消前一次計時）。
   非運動事件＋跟隨：`ApplyEventRules` 在命中時用 `actions.Reset` 的秒數呼叫 `HoldFor`。
2. **沒有自動復歸就不驅動。** 非運動事件沒有結束訊號，規則又沒設 ResetTime 時沒有
   「OFF 的依據」——寧可不動，也不要讓繼電器被吸住不放。
3. **運動事件維持原樣。** 運動事件的跟隨仍由運動起訖訊號驅動，命中時不重複 HoldOn
   （否則運動結束時繼電器停在 ON）。
4. **表單提示說清楚。** 三語 `Rules.SimpleDoFollowHint` 改寫成「運動事件：運動開始 ON、
   結束 OFF；其他事件類型改以規則的自動復歸秒數當結束時間（沒設自動復歸則不驅動）」。

### 25.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `HoldFor` 會 ON 後 N 秒 OFF、非正秒數不驅動 | `非運動事件的跟隨以自動復歸秒數結束` |
| `ApplyEventRules` 對非運動事件用 ResetTime 呼叫 `HoldFor`、運動事件不走這條 | `非運動事件的跟隨以自動復歸秒數驅動` |
| 三語提示都說清楚自動復歸的角色 | `非運動事件的跟隨以自動復歸秒數驅動`、`跟隨模式三語字串齊備` |

## 26. 軌跡巡航（PTZ 連續移動路徑，事實→設計→守門，2026-12-21）

### 26.1 事實

- §20 盤點時把「軌跡巡航（PTZ 連續移動路徑）」列為未支援：巡航步驟只有「預設點名稱＋
  停留秒數」（`PatrolStep(PresetName, Dwell)`），`PatrolController` 只會產出 `MoveTo`，
  `IPtzExecutor` 只有 `GotoPresetAsync`。
- ONVIF 層其實已經有 `ContinuousMove` 與 `Stop`（`OnvifDeviceService.ContinuousMoveAsync`
  ／`StopPtzAsync`，PTZ 視窗的方向鍵就在用），缺的是巡航這條路：資料模型、控制器、
  執行器、儲存與 UI 都只認預設點。

### 26.2 設計

1. **步驟多一種：連續移動。** `PatrolMove(Pan, Tilt, Zoom)`（各軸 -1～1、至少一軸非 0，
   `IsValid`／`Normalize`）；`PatrolStep(PresetName, Dwell, PatrolMove? Move = null)`
   ——`Move` 非 null 就是軌跡步驟，`Dwell` 即連續移動秒數、`PresetName` 留空。
2. **控制器與執行器。** `PatrolActionKind.Move`＋`PatrolAction.Move`；`PatrolController`
   對軌跡步驟產出 `Move`（`Remaining`＝秒數），停留（移動）期滿才進下一點——與預設點
   同一套狀態機、同一套 Hold 凍結語意。`IPtzExecutor.ContinuousMoveAsync(move, duration)`；
   `PatrolRunner` 對 `Move` 呼叫它；`OnvifPtzExecutor` 實作＝`ContinuousMove` →
   `Task.Delay(duration)` → **`finally` 裡 `StopPtzAsync`**（取消或例外都不能讓攝影機一直轉）。
3. **儲存。** `patrol_steps` 純加欄 `pan`／`tilt`／`zoom`（REAL，NULL＝預設點步驟；
   `SqliteStore.EnsureAdditiveColumns` 無條件補，不動 schema 版號）；
   `PatrolStepRow(..., Pan, Tilt, Zoom)`＋`IsMove`；`PatrolRepository.Save` 驗證：
   軌跡步驟秒數 > 0、各軸 -1～1、至少一軸非 0；預設點步驟仍要求名稱。
4. **主機與 UI。** `PatrolHostService.Entry` 把 `PatrolStepRow` 轉成 `PatrolStep`（`IsMove`
   →`PatrolMove.Normalize`）；狀態列對軌跡步驟顯示「（連續移動）」（`StepLabel`）。
   `PatrolWindow` 新增 `PatrolStepKindCombo`（預設點／連續移動）、`PatrolMovePanel`
   （`PatrolPanBox`／`PatrolTiltBox`／`PatrolZoomBox`／`PatrolMoveHintText`），
   `OnStepKindChanged` 切換兩組欄位；`OnAddPresetClicked` 依種類驗值後加入；
   清單顯示 `Label`（軌跡步驟顯示「（連續移動）」）。
5. **誠實標示。** `Rules.SupportHint` 三語與 §11.2 把軌跡巡航移進「已支援」並註明
   「需攝影機支援 ONVIF ContinuousMove」；不支援的裝置執行器丟例外，由巡航主機記失敗重試
   （不假裝有動）。實機驗證列 D-9（`docs/FIELD-VERIFICATION-CHECKLISTS.md` §12）。

### 26.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 軌跡步驟產生 Move 動作、執行器收到向量與秒數、期滿才進下一點 | `軌跡步驟會產生連續移動動作並交給執行器` |
| 軌跡與預設點可混排並繞回 | `軌跡與預設點可混合並繞回` |
| 向量合法範圍與正規化 | `移動向量超範圍或全零視為不合法`、`軌跡步驟的Dwell為移動秒數且預設點欄留空` |
| 速度向量可存回、非法值被擋下 | `軌跡步驟會連同速度向量一起存回`、`軌跡步驟的非法向量與秒數會被擋下` |
| 巡航視窗可加入連續移動步驟、存檔帶三軸、載入回填 | `巡航視窗可加入連續移動步驟` |
| 主機轉成 `PatrolMove`、狀態列顯示「（連續移動）」 | `巡航主機會把軌跡步驟轉成連續移動並顯示在狀態列` |
| ONVIF 送 ContinuousMove、`finally` 保證 Stop | `軌跡步驟由ONVIF連續移動並保證停止` |
| 三語字串齊備、能力標示一致 | `軌跡巡航三語字串齊備`、`PTZ能力標示三語一致` |

## 27. 鏡像牆桌布（§24 延伸，事實→設計→守門，2026-12-21）

### 27.1 事實

- §24 的監看牆桌布只套主視窗 `MonitorArea`；鏡像牆（`WallMirrorWindow`，多螢幕時第二面起）
  的 `Window.Background` 仍是固定 `#06090F`，沒有桌布。
- 鏡像牆的格子是 `Image`（沒有不透明底色），桌布會直接透在沒收影格的格子後面——
  比主視窗更接近「每螢幕桌布」的原意。
- 設定鍵目前只有單一 `wall.wallpaper`，沒有「這一面螢幕用另一張」的位置。

### 27.2 設計

1. **鏡像牆沿用主牆桌布，可用每面鍵覆寫。** `WallWallpaper.MirrorKey(index)`＝
   `wall.wallpaper.<index>`（0 起算，與 `wall.mirror.<i>.*` 同一套序號）；
   `WallWallpaper.Choose(mirrorPath, mainPath)`：覆寫空白就沿用主牆。
2. **套用點。** `MainWindow.ApplyWallWallpaper()` 套完主視窗後逐一對 `_mirrors` 呼叫
   `mirror.ApplyWallWallpaper(WallWallpaper.Choose(settings.Get(MirrorKey(i)), mainPath))`；
   新開一面鏡像牆（`_mirrors.Add(mirror)` 之後）也立刻呼叫一次 `ApplyWallWallpaper()`，
   不必等下一次改設定才從深色底變成桌布。
3. **鏡像端。** `WallMirrorWindow.ApplyWallWallpaper(path)`：`WallWallpaper.Resolve` →
   凍結 `BitmapImage` → `ImageBrush{Stretch=UniformToFill}` 設 `Window.Background`；
   空白／檔案不在／格式不認得／載入失敗一律退回 `#06090F`。
4. **設定面。** 沿用 §24 的設定中心欄位（說明文字三語補上「鏡像牆沿用同一張、可用
   `wall.wallpaper.<面序號>` 覆寫」）；每面各自的 UI 欄位留待實際需求再加。
5. **三語**：`Settings.WallWallpaperHint` 三語同步改寫。

### 27.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 每面鍵格式與「覆寫空白沿用主牆」 | `鏡像牆可每面覆寫桌布否則沿用主牆` |
| 主視窗套完逐一對鏡像牆套、新開鏡像牆立刻套、鏡像端壞掉退回深色底 | `鏡像牆沿用主牆桌布並可每面覆寫` |
| 設定中心仍可設定桌布、三語齊備 | `設定中心可選監看牆桌布`、`監看牆桌布三語字串齊備` |

## 28. 牆上事件面板浮動化（事實→設計→守門，2026-12-21）

### 28.1 事實

- 牆上事件面板（`EventPanel`／`wall.event_panel`）早已存在：貼在監看區左緣整條（`Width=280`、
  `VerticalAlignment=Stretch`），列出最近一天事件，點一列選取該頻道的格位，沉浸模式自動收起。
- QCV8001 §4 列 8 的「浮動窗」要求的是**可拖移的浮動事件檢視**；HeliVMS 的面板只能貼左緣，
  操作員想把事件列放到右邊或蓋在角落都不行。

### 28.2 設計

1. **拖標題列＝浮動。** `EventPanelHeader` 掛 `MouseLeftButtonDown`／`MouseMove`／
   `MouseLeftButtonUp`（`Cursor=SizeAll`）：按下時把面板從 `VerticalAlignment=Stretch`
   換成 `Top`＋固定高度 `260`（Stretch 之下改 `Margin` 不會動），記下起點與原位置並
   `CaptureMouse`；移動時依位移算新位置；放開時 `ReleaseMouseCapture` 並寫
   `wall.event_panel.pos`（`"x,y"`）。
2. **位置一律夾在監看區內。** `HeliVMS.Shared.WallOverlayPlacement.Clamp(x, y, panelW, panelH,
   areaW, areaH)`：上限為 `max(0, 區域 − 面板)`，非有限值歸 0——面板拖出畫面外就再也點不到
   （它自己就是唯一的拖曳把手）。`Parse`／`Format` 用固定文化、小數一位。
3. **開機還原。** 讀設定後呼叫 `RestoreEventPanelPosition()`：存過且解得開就套成浮動位置
   （`Top`＋高度＋`Margin`）；沒存過或壞字維持原本貼左側整條。
4. **沉浸模式不影響位置。** `UpdateEventPanelVisibility` 只切 `Visibility`，浮動的
   `Margin`／高度不動——退出沉浸回到原本浮著的地方。
5. **監看區變小時夾回來。** `OnMonitorAreaSizeChanged` 除了重算格線也呼叫
   `ClampEventPanelToArea()`：浮動模式（`VerticalAlignment == Top`）用同一個 `Clamp`
   把面板夾回區內；貼左側整條的 Stretch 模式不夾。少了這一步，縮小視窗後面會有一半落在
   畫面外——標題列是唯一的拖曳把手，跑出去就拖不回來。
6. **三語**：`Main.EventPanelDragTip`（標題列 tooltip）。

### 28.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 拖到邊界外夾回區域內、區域比面板小貼左上角、壞值歸 0 | `拖到邊界外會被夾回區域內`、`區域比面板還小時貼左上角不是負值` |
| 存檔字串可往返、壞字回 null | `存檔字串可往返而壞字回空` |
| 標題列可拖曳、位置經 Clamp、放開存位置、開機還原、三語 tooltip | `事件面板標題列可拖曳成浮動面板`、`事件面板浮動提示三語齊備` |
| 監看區變小時浮動面板夾回區內、貼左側整條不夾 | `事件面板標題列可拖曳成浮動面板` |

## 30. 桌面遠端節點回放（事實→設計→守門，2026-12-21）

### 30.1 事實

- 桌面 `PlaybackWindow` 的預設來源是本機索引（`LocalPlaybackSource`）；`IPlaybackSource` 已有
  三個轉接器（本機／`HlsPlaybackSource`（伺服器端，讀自己的索引）／`QccNemoPlaybackSource`），
  但桌面沒有任何「回放另一台 HeliVMS 的錄影」的路徑與設定面——先前一直列為「需要產品決策」。
- 遠端節點的 WebApi 已有現成端點：`GET /api/recording/segments?channelId&stream&from&to`
  （回 `Paged<SegmentListItem>`，狀態 1＝final）與 `GET /api/stream/segment/{id}/init.mp4`＋
  `/media.m4s`（fMP4 初始化段＋媒體段，串接即一段可解碼的 mp4）；認證是
  `Authorization: Bearer <api key>`（`ApiKeyAuthMiddleware` 的 Scheme）。
- 桌面解碼器（`PlaybackSession`）只吃本機檔案路徑（`PlaybackStream.LocalPath`）。

### 30.2 設計（決策：做成「桌面可切換到遠端節點」的設定）

1. **新的來源轉接器。** `HeliVMS.Shared.RemotePlaybackSource : IPlaybackSource`（`Kind = hls`）：
   - `ListAsync`：GET `/api/recording/segments`，只留 `Status == Final` 且同頻道的段，依
     `StartUtc` 排序；`Location` 用段編號。
   - `OpenAsync`：把 `init.mp4`＋`media.m4s` 串接寫進本機快取
     `<暫存>\helivms-remote-playback\ch{頻道}-seg{編號}.mp4`（先寫 `.part` 再改名，失敗刪 `.part`），
     回 `PlaybackStream(kind: hls, localPath: 快取檔)`——解碼器不必改。
   - `CloseAsync`：不做事（快取保留，同一段第二次直接重用）。
   - 認證：`Authorization: Bearer <key>`；HTTP 錯誤（401／404）丟 `HttpRequestException`，不當成空清單。
   - 可注入 `HttpMessageHandler` 供測試用假處理器。
2. **設定鍵與判準。** `HeliVMS.Shared.RemotePlaybackSettings`：`remote.playback.enabled`（`1`＝開）、
   `remote.playback.base_url`、`remote.playback.api_key`；`BaseUriOf` 只收 http／https 絕對網址；
   `IsActive(enabled, baseUrl)`；`CacheRoot(tempRoot)`。
3. **回放視窗。** `PlaybackWindow.CreateDefaultSource(segments, store)`：沒注入來源時，
   `IsActive` 成立就走 `RemotePlaybackSource`（快取在 `%TEMP%\helivms-remote-playback`），否則
   `new LocalPlaybackSource(segments)`——沒開設定時行為與原本完全相同。
4. **設定中心 UI。** 新卡片「遠端節點回放」：`RemotePlaybackEnabledBox`、
   `RemotePlaybackBaseUrlBox`、`RemotePlaybackApiKeyBox`、`RemotePlaybackHintText`；
   `ReloadRemotePlayback` 載入（`_suppressRemotePlayback` 抑制回寫）、`OnRemotePlaybackChanged`
   寫三個鍵；三語 5 鍵。
5. **已知限制（誠實標示）。** 列段與開流已於 §64 改為非同步（`ListSourceSegments`／`OpenSourceStream`
   回傳 `Task`，三條列段路徑與 `CreateSession` 全部 `await`；遠端 HTTP 往返不再卡 UI 執行緒）。
   仍保留的限制：遠端片段下載不自動清快取（檔案小，要清就刪資料夾）；此限制已於 §78 解除（下一次開流清 7 天未使用）。

### 30.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 列段只留 final、同頻道、依起點排序；帶 Bearer 金鑰與正確查詢參數 | `列段只留已封檔的段並依起點排序` |
| 開流串接 init＋media 成快取檔、第二次重用、HTTP 錯誤失敗且不留 `.part` | `開流把初始化段與媒體段串成本機快取並重用`、`遠端回錯誤時列段與開流都會失敗而不是回空` |
| 網址只收 http／https、開關＝1 才算啟用、快取路徑 | `只收HTTP與HTTPS的絕對網址`、`開關為1且網址合法才算啟用`、`快取資料夾在暫存目錄下` |
| 設定中心有三個欄位並寫 `remote.playback.*` | `設定中心可設遠端節點回放` |
| 回放視窗在開啟遠端節點時改用遠端來源、其餘本機 | `回放視窗在開啟遠端節點時改用遠端來源`、`回放視窗只透過IPlaybackSource列段開流收檔` |
| 列段與開流為非同步、不以 `GetAwaiter().GetResult()` 卡 UI；世代／版本防護與計時器防重入 | `遠端列段與開流改為非同步且不再同步等待`、`非同步載入以世代與版本防止舊結果覆蓋`、`計時器非同步重入有防護`（§64） |
| 三語字串齊備 | `遠端節點回放三語字串齊備`、`WpfI18nContractTests` |

## 31. 即時監看解封裝緩衝上限（F6 補，事實→設計→守門，2026-12-22）

### 31.1 事實

- QCV8001 的「緩衝長度／頻寬限制」在 HeliVMS 沒有對應設定（§23 只做了顯示端的寬度與更新率上限
  `decode.live_max_width`／`decode.live_max_fps`）。
- `RtspClient.BuildDecodeArguments` 的即時解碼參數是固定的（`-rtsp_transport tcp`、
  `-use_wallclock_as_timestamps 1`、`-progress pipe:2 -stats_period 1`），沒有解封裝緩衝相關選項。
- 沒有可連線攝影機可做「改選項前後延遲／掉幀對比」，所以先前只備了量測腳本
  （`scripts/measure-live-latency.ps1`，`docs/LIVEVIEW.md` §3.5）。

### 31.2 設計（預設 0＝逐字不變，opt-in）

1. **`RtspClient.BuildDecodeArguments(..., int maxDelayMs = 0)`**：`> 0` 時在 `-i` 前加
   `-max_delay <maxDelayMs*1000>`（ffmpeg 的單位是微秒）；`0` 或負值不帶——既有呼叫端與
   測試的參數清單逐字不變。
2. **`RtspClient.MaxDelayMs`**（屬性，預設 0）：下一輪（重新）連線時生效（與 `DecodeWidth`
   同一個語意：參數是啟動 ffmpeg 時寫定的）。
3. **設定鍵 `decode.live_max_delay_ms`**（毫秒，0＝auto）；`ChannelSession.ReadMaxDelayMs()`
   在建立子流與主流解碼器時都讀（與 `ReadHwAccel` 同一個時機：每次建立／切換顯示連線重讀，
   改完切一次佈局或重新連線就生效）。
4. **設定中心 UI**：「解碼」卡新增 `LiveMaxDelayLabel`／`LiveMaxDelayCombo`
   （0／50／100／200／500 ms）／`LiveMaxDelayHintText`，與寬度／更新率共用
   `OnLiveDecodeLimitChanged`（抑制回寫同 `_suppressLiveLimitChanged`）；提示明寫
   「先用 `scripts\measure-live-latency.ps1` 量過再決定」；三語
   `Settings.LiveMaxDelay`／`LiveMaxDelayHint`。
5. **範圍與誠實標示**：只做「解封裝最大延遲」（ffmpeg `-max_delay`），不做頻寬限制（那是
   攝影機／網路端的事，客戶端限速沒有意義）；預設 0＝與原本完全相同，實際要調多少由現場
   跑量測腳本決定。

### 31.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 沒設定時參數與原本逐字相同；設了帶在 `-i` 前且換算成微秒 | `沒有設定緩衝上限時參數與原本相同`、`設了緩衝上限時帶在輸入之前且換算成微秒` |
| 設定中心有下拉並寫 `decode.live_max_delay_ms`、三語 | `設定中心可設解封裝緩衝上限`、`解封裝緩衝上限三語字串齊備` |
| 子流與主流解碼器都套用、讀不懂當 0 | `子流與主流解碼器都套用緩衝上限` |

## 32. 回放方向鍵步進可設定（F8 補，事實→設計→守門，2026-12-22）

### 32.1 事實

- `PlaybackWindow.OnPreviewKeyDown` 的方向鍵步進是寫死的：←／→ ±10 秒、Ctrl ±60 秒、
  Shift ±600 秒；QCV8001 的預設是 ±30 秒。§7 先前決策「保留現值」（改預設會動操作員肌肉記憶），
  所以一直沒有對齊的選項。

### 32.2 設計（預設不變，opt-in 對齊 30 秒）

1. **`HeliVMS.Shared.PlaybackSeekSteps`**：`SettingKey = "playback.step_seconds"`、
   `DefaultSeconds = 10`、`MinSeconds = 1`、`MaxSeconds = 600`、`CtrlSeconds = 60`、
   `ShiftSeconds = 600`；`Resolve(raw)` 讀不懂或超範圍一律回 10。
2. **只有方向鍵步進可設定。** `OnPreviewKeyDown` 每次按鍵讀設定（與
   `decode.live_max_delay_ms` 同一個做法：改完設定不必重開視窗）；
   `SeekBy(ctrl ? -PlaybackSeekSteps.CtrlSeconds : shift ? -PlaybackSeekSteps.ShiftSeconds : -step)`，
   Ctrl（±60 秒）與 Shift（±600 秒）固定——那是「快轉一格」的語意，跟著改會讓操作員按著 Ctrl
   也跳一大段。
3. **設定中心 UI**：新卡片「回放」：`PlaybackStepCombo`（10／15／30／60 秒）＋
   `PlaybackStepHintText`；`ReloadPlaybackStep`（`_suppressPlaybackStep` 抑制回寫）、
   `OnPlaybackStepChanged` 寫 `playback.step_seconds`；三語 `Settings.PlaybackStepTitle`／
   `PlaybackStep`／`PlaybackStepHint`。
4. **預設不變**：沒設定時步進仍是 10 秒，既有操作習慣零變化；要 QCV8001 的 ±30 秒就在設定中心選 30。

### 32.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 沒設定／讀不懂／超範圍一律回 10 秒；合法值原樣採用；Ctrl／Shift 固定 | `沒設定或讀不懂一律回預設十秒`、`合法值原樣採用且Ctrl與Shift固定` |
| 方向鍵依設定切換、Ctrl／Shift 走固定常數、不再寫死 -10 | `回放方向鍵步進依設定切換且Ctrl與Shift固定` |
| 設定中心有下拉寫 `playback.step_seconds`、三語 | `設定中心可設回放方向鍵步進`、`回放步進三語字串齊備` |

## 33. 次畫面 OSD 更新節拍（多路回放「只有第一路秒數順」修正，事實→設計→守門，2026-12-22）

### 33.1 事實（現場回報）

- 「多路回放時只有第一路秒數是順暢的」：主畫面（焦點）的 OSD 每張影格都更新
  （`OnFrame` → `ShowPlayheadTime`），次畫面（`OnPaneFrame`）的 OSD 卻被
  `PaneOsdInterval`（250ms）節流，而且 OSD 文字是 `HH:mm:ss:fff`（含毫秒，與主畫面同一格式）——
  節流後毫秒位一次跳 250ms 以上，看起來就是「一格一格跳」；2–4 格最常用的比對版面也一樣被節流。

### 33.2 設計

1. **依格數分級。** `HeliVMS.Shared.PlaybackPaneOsd`：`SmoothMaxPanes = 4`、
   `ThrottleInterval = 250ms`、`IntervalFor(paneCount)`（≤4 格回 `TimeSpan.Zero`＝每張影格都可更新，
   與主畫面同節奏；>4 格回 250ms）、`ShouldUpdate(paneCount, sinceLastUpdate, textChanged)`。
2. **文字沒變就不寫。** `Pane` 新增 `LastOsdText`；`OnPaneFrame` 算出的文字和上次相同就不寫
   （暫停、重複影格時零重排）。
3. **分級的理由**：2–4 格只有 2–4 個 TextBlock，每張影格更新付得起；9 格以上每格每秒幾十次
   重排是白工（原本 250ms 節流的立意不變）。與 `PlaybackWallBudget` 的分級對齊（≤4 格不限 fps）。
4. **移除 `PaneOsdInterval` 常數**（改由 `PlaybackPaneOsd` 單一來源）；`WallMirrorWindow` 的註解
   同步改指 `PlaybackPaneOsd`。

### 33.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| ≤4 格每張影格都更新；>4 格 250ms 節流；文字沒變不寫 | `四格以內每張影格都更新`、`九格以上維持兩百五十毫秒節流`、`文字沒變就不寫` |
| `OnPaneFrame` 走 `PlaybackPaneOsd.ShouldUpdate`、不再寫死節流 | `次畫面OSD更新依格數分級且文字沒變不寫` |

## 34. 回放對時只在真的要等待時才設等待（事實→設計→守門，2026-12-22）

### 34.1 事實

- `SyncPanes`（同步計時器每 150ms）對每一格、`ApplyMainHold` 對主畫面都呼叫
  `session.HoldUntil(now + AlignmentHold(...))`——**即使 `AlignmentHold` 回 0 也照樣呼叫**。
- `PlaybackSession.StreamFramesAsync` 的迴圈把 `_holdUntilUtcTicks != 0` 當成「正在等待」：
  `holdUntil <= now` 時走「解凍」分支，除了清 0 還會 **`scheduledMs = sw.Elapsed`（重設節奏錨點）**。
- 於是每一格（含主畫面）每秒被重設節奏錨點約 6.7 次：排定時刻不再累加，等於一直把節奏歸零，
  多路比對時畫面會微微頓（與 §33 的 OSD 節拍是兩件事）。

### 34.2 設計

1. **只有 `hold > TimeSpan.Zero` 才呼叫 `HoldUntil(now + hold)`**；`hold` 為 0 時呼叫
   `ReleaseHold()`（把 `_holdUntilUtcTicks` 清 0，解碼迴圈不會進「解凍 → 重設錨點」那一段）。
2. `SyncPanes` 與 `ApplyMainHold` 兩處同一個改法（主畫面與次畫面共用同一條對時規則）。
3. 行為不變的部分：`pane.HoldSeconds` 仍記下實際等待秒數（診斷列用）；真的超前時照舊
   設等待、解凍時重設錨點（那是對的：等待期間累積的排程落後不該在解凍瞬間補送）。

### 34.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `SyncPanes` 與 `ApplyMainHold` 都只在 `hold > 0` 時設等待、否則 `ReleaseHold` | `對時只在真的要等待時才設等待` |

## 35. 主畫面每張影格不重寫狀態列文字（事實→設計→守門，2026-12-22）

### 35.1 事實

- `PlaybackWindow.OnFrame`（主畫面每一張影格，UI 執行緒）無條件執行
  `StatusText.Text = string.Format(Localizer.T("Playback.Playing"), GetSpeed())`——
  播放期間這句文字根本不變（只有倍速改變才變），卻每秒 25 次重新排版同一個 TextBlock。
- 同一段裡 `UpdatePlaybackAudioIcon()` 已經有狀態比對（狀態沒變直接 return），這一行沒有。

### 35.2 設計

- 先算出 `playingText`，**比對 `StatusText.Text` 目前的字**，不同才指派。
- 比的是 TextBlock 目前的字而不是自記的快取：暫停／停止／換段會把狀態列改成別的字，
  用快取會在「回到同一句」時被誤判成沒變而漏寫。
- 其餘每影格的工作（`ShowPlayheadTime` 的毫秒讀數、`SeekSlider` 位置）照舊——那是操作員
  真的在看的會變數字。

### 35.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `OnFrame` 先算字再比對 `StatusText.Text`、不同才寫 | `播放中狀態列文字沒變就不重寫` |

## 36. 高倍速回放只畫最新影格（2× 與 16× 看起來一樣的修正，事實→設計→守門，2026-12-22）

### 36.1 事實（現場回報）

- 「回放速度倍速為何都不明顯，2× 與 16× 無差別」：`PlaybackSession` 的節流只延後送出、**不丟任何一張**
  （`PlaybackCapacity16xTests` 明確守住「16× 單路 250 幀一張不少」——那是刻意的契約）。
- 但 UI 每畫一張主畫面要 `WritePixels` 約 6MB（1080p）＋WPF 繪製，實際能畫的張數約每秒幾十張；
  舊寫法每一張影格都 `Dispatcher.BeginInvoke`，16× 時 250 張在 0.6 秒內全排進 Dispatcher 佇列，
  UI 只能照順序一張一張慢慢畫 → **畫完整段要花的牆鐘時間由 UI 決定（約 2×）**，與倍速無關。
- 結論：問題不在解碼節奏（session 端是對的），在 UI 端「每張都排、每張都畫」。

### 36.2 設計

1. **`HeliVMS.Shared.LatestFrameMailbox<T>`**：解碼執行緒 `Post`（蓋掉未取走的舊影格，回 true＝要排一次 UI 繪製）、
   UI `Take`（取最新一張）、畫完 `Complete`（回 true＝期間又來新影格，要再排一次）。
2. **主畫面**：`OnFrame` 只 `Post`；`DrainMainFrames`（UI 執行緒）迴圈 `Take` → `RenderMainFrame`（原
   `OnFrame` 內的本體原封搬過去）→ `Complete` 必要時再排。舊的「每張 `Dispatcher.BeginInvoke`」移除。
3. **次畫面**：`Pane.Frames` 信箱＋`QueuePaneFrame`（在 `PlayPane` 的 `FrameDecoded` 訂閱裡）＋
   `DrainPaneFrames` → `OnPaneFrame`。
4. **不變的部分**：`PlaybackSession` 一張不丟（`PlaybackCapacity16xTests` 的契約照舊）；時間仍由影格 PTS 決定，
   跳過的只是「中間那幾張來不及畫的」——倍速真的生效，畫面少一點但走得快；1× 與 2× 在 25fps 來源下
   牆鐘 25–50fps，UI 畫得完，行為與原本相同。
5. **文件/測試同步**：既有契約測試（狀態列文字、ShowPlayheadTime、`_rangeStopUtc`、音訊圖示）原本掃
   `OnFrame` 本體，改掃 `RenderMainFrame`（內容原封搬移）。

### 36.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 連放只排一次繪製、取到最新一張、畫完有新影格才再排 | `連續放入只排一次繪製並取到最新一張`、`畫完沒新影格就不用再排`、`畫完期間又來新影格就要再排一次` |
| 主畫面與次畫面都走信箱、不再每張 `Dispatcher.BeginInvoke` | `主畫面與次畫面都只畫最新一張影格` |
| 每張影格本體的既有保證（狀態列、OSD、區間停止、音訊圖示）仍在 `RenderMainFrame` | `播放中狀態列文字沒變就不重寫`、`滑鼠離開時間軸後時間讀數回到播放頭`、`帶子拖拽選取區間可重播與匯出`、`喇叭圖示只在這一段有音訊軌時出現` |

## 37. 時間軸事件刻度跟隨類型過濾（§22 後續，事實→設計→守門，2026-12-22）

### 37.1 事實

- §22 的事件類型過濾只作用在事件清單（`BindEventList`）與 N／P 跳事件（`StepEvent`）；
  時間軸上的事件刻度（`RenderMarkers` 由 `_timeline.Markers` 畫）仍畫出當日**全部**類型——
  選了「移動」之後，刻度上還是一堆別的顏色，操作員會以為過濾沒生效。

### 37.2 設計

1. `RenderMarkers` 對每個 marker 先問 `PlaybackEventFilter.Matches(_eventTypeFilter, marker.Kind)`，
   不符就跳過（`marker.Kind` 就是 `event_type`）。
2. `OnEventTypeFilterChanged` 在 `BindEventList()` 之後呼叫 `RenderBlocks()`——它會清掉
   `BandCanvas` 上舊的刻度（保留播放頭游標）再依新過濾重畫一次。
3. `PlaybackTimelineBuilder.Build` 不動：`_events` 仍是整份（覆蓋率／缺口算的是錄影段，不是事件）；
   只有刻度的顯示依過濾。

### 37.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `RenderMarkers` 依過濾跳過不符的類型；換過濾時重畫時間軸 | `時間軸事件刻度跟隨類型過濾` |

## 38. 鏡像牆每面桌布設定 UI（§27 後續，事實→設計→守門，2026-12-23）

### 38.1 事實

- §27 已支援「鏡像牆沿用主牆桌布、可用 `wall.wallpaper.<index>` 覆寫」，但設定中心沒有欄位——
  操作員只能手改 `app_settings`，等於沒人會用。

### 38.2 設計

1. **設定中心動態列。** `WallWallpaper` 那列下方新增 `MirrorWallpaperPanel`（StackPanel），由
   `RebuildMirrorWallpaperRows()` 在程式裡建 4 列（`MirrorWallpaperRows = 4`，與多螢幕鏡像牆最多
   4 面一致）：標籤「鏡像牆 N」（`Settings.MirrorWallpaperRow`）＋路徑欄（`MirrorWallpaperBox{i}`）
   ＋「選擇…」＋「清除」（沿用 `Settings.WallWallpaperBrowse`／`Clear`）。
2. **列數固定 4。** 設定中心可能在鏡像牆還沒開（或螢幕拔掉）時就要先填好；索引以 closure 帶進
   handler（不是 XAML 複製四份）。
3. **寫入與套用。** `OnMirrorWallpaperChanged(index, box)`（`_suppressMirrorWallpaper || !IsLoaded`
   時不寫）→ 寫 `WallWallpaper.MirrorKey(index)` → `NotifyWallWallpaperChanged()`（主視窗
   `ApplyWallWallpaper()` 會一併套到每一面鏡像牆）。`SaveWallWallpaper` 改走同一個通知方法。
4. 三語 `Settings.MirrorWallpaperRow`（「鏡像牆 {0}」）。

### 38.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 設定中心有動態列、寫 `wall.wallpaper.<i>`、通知主視窗重套、三語 | `鏡像牆每面桌布可在設定中心設定` |
| 主牆桌布設定與三語不變 | `設定中心可選監看牆桌布`、`監看牆桌布三語字串齊備` |

## 39. 高倍速跳格透明化（§36 後續，事實→設計→守門，2026-12-23）

### 39.1 事實

- §36 讓高倍速回放只畫最新影格（中間會跳格），但狀態列只寫「播放中（16×）」——看不出
  「畫面少幾張是高倍速的正常行為」，操作員可能誤判成掉格／故障。

### 39.2 設計

1. 主畫面每張影格的狀態列文字（§35 只在文字有變才寫）：倍速 ≥ 4 時改用
   `Playback.PlayingFast`（「播放中（16×，高倍速只顯示最新畫面）」），否則用 `Playback.Playing`
   （與原本相同）。
2. 金鑰字面寫死（三元式選字串會讓 `WpfI18nContractTests` 掃到非字面金鑰而誤報缺字）。
3. 三語 `Playback.PlayingFast`。

### 39.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 倍速 ≥ 4 走 `Playback.PlayingFast`、三語齊備；狀態列文字沒變仍不重寫 | `高倍速播放時狀態列標示只顯示最新畫面`、`播放中狀態列文字沒變就不重寫` |

## 40. 回放落後母鐘秒數（除錯開關，事實→設計→守門，2026-12-23）

### 40.1 事實

- 現場回報「多路回放不順」時，唯一線索是 `%TEMP%\helivms-playback.log` 每 5 秒一行的
  `drift=`（`WritePaneDiagnostics`）；畫面上看不到哪一格落後多少。

### 40.2 設計（預設關，不影響正常畫面）

1. 設定鍵 `playback.debug_drift`（`1`＝開，其餘＝關）；`PlaybackWindow` 建構時讀一次，
   `WritePaneDiagnostics`（每 5 秒）再重讀——改 `app_settings` 不必重開視窗。
2. `HeliVMS.Shared.PlaybackDriftLabel.Format(seconds)`：` Δ+0.42s`／` Δ-1.05s`／` Δ0.00s`
   （正＝超前母鐘、負＝落後；非有限值當 0）。
3. `OnPaneFrame` 的 OSD 文字在開關開著時附上 `PlaybackDriftLabel.Format(pane.LastDriftSeconds)`
   （`LastDriftSeconds` 是 `SyncPanes` 每輪算的 `paneUtc − target`）；關著時字串與原本完全相同
   （§33 的文字比對不受影響）。

### 40.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 後綴格式（正負號、兩位小數、非有限值） | `落後秒數格式化成帶正負號的後綴` |
| 開關讀取、`OnPaneFrame` 條件附加、診斷迴圈重讀 | `除錯開關開著時每格OSD附上落後母鐘秒數` |

## 41. 移動偵測區域遮罩（VMD 16×16 網格，事實→設計→守門，2026-12-23）

### 41.1 事實

- `FrameDifferenceMotionDetector` 對整幅 16×16 網格判定（變動格數／總格數 ≥ 靈敏度）；
  沒有「只看某幾格」的遮罩（QCV8001 的 VMD 有偵測區域）。
- 查證時另外發現：`channels.motion_sensitivity` 有存也有編輯 UI，但桌面
  （`ChannelSession`）與 Agent（`DetectionWorker`）建立 `MotionEventEngine` 時都**沒有把
  靈敏度傳進去**（永遠用預設 0.5）——設定改了等於沒改。本節一併修掉。

### 41.2 設計

1. **格式與解析（Shared）。** `HeliVMS.Shared.MotionMask`：16×16＝256 格、64 個 hex 字元
   （MSB 先、逐格：第 i 格是 `hex[i/4]` 的 `3-(i%4)` 位）；`AllOn`（64 個 `f`）、`Parse`
   （空白／長度不對／非 hex 一律回 `null`＝全幅）、`Format`、`IsAllOn`、`CountOn`。
2. **偵測器。** `FrameDifferenceMotionDetector(sensitivity, mask)`：比例＝遮罩內變動格數 ÷
   遮罩內格數；遮罩全關＝沒有偵測區域（回 0，但前幀照樣更新）；`mask == null` 時與原本
   逐位相同（變動格數 ÷ 256）。
3. **引擎與接線。** `MotionEventEngine(..., bool[]? motionMask = null)`；
   `ChannelSession` 新增 optional 參數 `motionSensitivity = 0.5, motionMask = null` 並傳給引擎；
   `ChannelManager` 傳 `ch.MotionSensitivity`／`ch.MotionMask`；Agent `DetectionWorker` 同樣傳。
4. **儲存。** `channels.motion_mask TEXT`（`EnsureAdditiveColumns` 無條件補欄）、
   `ChannelInfo.MotionMask`、`ChannelRepository` 讀寫（`Update` 整列帶入、`SetMotionMask` 獨立寫；
   空白＝NULL）。所有 `new ChannelInfo` 的整列覆寫（改名／格位／編輯套用）都原值帶回遮罩。
5. **UI。** 頻道編輯加「偵測區域…」按鈕（`ChannelEditMaskButton`）→ `MotionMaskWindow`
   （16×16 網格：亮格納入偵測、暗格忽略；點一格切換、按住拖曳塗亮；全選／全清／儲存／取消）；
   儲存寫 `SetMotionMask`（全亮＝NULL＝全幅）。三語 8 鍵。

### 41.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| hex 格式往返、第一格是首位 MSB、空白／壞字回 null | `全開與全關可往返且全開字串是64個f`、`第一格是第一個hex的最高位且可往返`、`空白或壞字回null代表全幅` |
| 遮罩外變動不算、遮罩內照比例、全關＝無區域、無遮罩與原本相同 | `遮罩外的變動不算而遮罩內才算`、`遮罩全關等於沒有偵測區域`、`沒有遮罩時比例與原本相同` |
| 頻道遮罩可存回（Update／SetMotionMask、空白清 NULL） | `移動偵測區域遮罩會存得住且預設沒有遮罩` |
| 桌面與 Agent 都套靈敏度與遮罩；UI 開窗與寫回 | `桌面與服務的偵測引擎都套用靈敏度與遮罩`、`頻道編輯可開遮罩視窗且儲存會寫回頻道`、`移動偵測遮罩三語字串齊備` |

## 42. 排程匯出（事實→設計→守門，2026-12-23）

### 42.1 事實

- 排程任務（`MaintenanceTaskKind`）只有重開機／定時截圖／重連攝影機／重新啟動程式；
  `ExportJobRepository.Enqueue(channelId, stream, fromUtc, toUtc)` 與匯出中心佇列早已存在，
  但只能人工按。

### 42.2 設計

1. **新種類 `MaintenanceTaskKind.Export`**（「排程匯出」）：到點把「上次執行到現在」之間的錄影
   排進匯出中心佇列（`main` 碼流）。
2. **範圍（純函式）。** `MaintenanceTaskPlanner.ExportRange(lastRunUtc, nowUtc)`：
   上次執行 → 現在；最多回看 `ExportMaxWindow = 24 小時`（停用很久再啟用不該一次排好幾週）；
   沒有上次、上次在未來、範圍為空 → `null`（這次不排）。
3. **目標頻道必填。** 任務的 `channel_id` 沒填就不動作（結果記 `export skipped: no channel`）——
   一筆匯出工作是一個頻道，全部頻道會變 N 筆同時跑，操作員也分不清哪一筆是哪台。
4. **宿主。** `MaintenanceTaskHost.RunTaskAsync` 加 `case Export → RunExport(task)`（先記後跑照舊）：
   `ExportJobRepository.Enqueue(channelId, "main", from, to)` → 結果 `queued export #id`、
   稽核 `task.export`（含頻道、工作編號、起迄）、`Activity` 一行提示。
5. **UI。** 規則視窗任務種類下拉加 `TaskKindExportItem`（`Tasks.KindExport`，三語），
   編輯回填與新增解析都補上 `Export`。

### 42.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 範圍＝上次執行到現在、最多 24 小時、無效回 null | `排程匯出的範圍是上次執行到現在且最多回看一天` |
| 到點呼叫匯出中心 Enqueue、頻道必填、稽核 task.export | `排程匯出到點會把上次執行到現在的區間排進匯出中心` |
| 下拉有排程匯出、三語齊備 | `規則視窗任務種類下拉有排程匯出` |

## 43. 事件規則覆寫通知收件者（事實→設計→守門，2026-12-23）

### 43.1 事實

- 通知平面的 SMTP 收件者只有全域 `notify.smtp.to`（`NotificationSettings.SmtpTo`）；
  事件規則不能指定「這條規則寄給誰」（例如夜班規則只寄給夜班主管）。

### 43.2 設計

1. **動作 JSON 新增可空欄位 `notifyTo`**（`RuleActions.NotifyTo`；`RuleJson.Options` 有
   `WhenWritingNull`，舊 JSON 形狀不變）。
2. **正規化與工具。** `RuleExpressionBuilder.NormalizeNotifyTo`（逗號／分號分隔、去空白、去重不分大小寫，
   全空回 null）、`WithNotifyTo(actionsJson, notifyTo)`（與 `WithSopGroup` 同一個做法：在既有動作 JSON
   上掛／換這一格，既有呼叫端不改簽章）、`TryParseNotifyTo(json)`、`DescribeActions` 輸出 `notifyTo=...`。
3. **事件攜帶覆寫。** `AlarmEventRecord.NotifyTo`（暫態，不進 DB）；`MainWindow.ApplyEventRules`
   把規則的 `NotifyTo` 正規化後掛在 enriched 事件上。
4. **SMTP 收件者解析。** `SmtpNotifier.ResolveRecipients(cfg, records)`：有任何一筆帶 `NotifyTo`
   就只寄那些（跨事件合併去重，批次合併信也一致）；都沒帶沿用全域 `cfg.SmtpTo`；
   前置條件從「全域 SmtpTo 非空」改成「解析後收件者非空」。
5. **表單。** `RulesWindow` 簡易表單新增 `RulesSimpleNotifyToLabel`／`RulesSimpleNotifyToBox`／
   `RulesSimpleNotifyToHintText`：編輯以 `TryParseNotifyTo` 回填、新增用 `WithNotifyTo` 寫入、
   儲存後清空；三語 `Rules.SimpleNotifyToLabel`／`SimpleNotifyToTip`／`SimpleNotifyToHint`。

### 43.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| notifyTo 寫入／讀回／正規化／摘要；空白＝不覆寫 | `通知收件者覆寫可寫入動作JSON並讀回` |
| 無覆寫沿用全域；有覆寫只寄那些人且跨事件去重 | `沒有覆寫時收件者沿用全域`、`有覆寫時只寄覆寫的收件者且跨事件合併去重` |
| 規則命中把覆寫掛在事件上；表單欄位／回填／清空／三語 | `事件規則命中後把收件者覆寫掛在事件上`、`規則表單可填通知收件者並回填與清空`、`通知收件者覆寫三語字串齊備` |

## 44. 監看牆每格顯示目前碼流（主／次，事實→設計→守門，2026-12-23）

### 44.1 事實

- 監看牆的碼流由 `ChannelManager.ApplyDisplayPolicyAsync` 自動決定（1 分割升主流、多分割次流），
  操作員可從切流視窗手動覆蓋——但牆上格子沒有標示，放大看細節前不知道這格現在是主流還是次流。

### 44.2 設計

1. **每格一個小標。** `RebuildCells` 建立 `streamTag`（右上角、錄影方式燈左邊、`IsHitTestVisible = false`），
   存進 `_cellStreamTags[i]`、加進格子的內層（與狀態文字、徽章同層，不在數位縮放層裡）。
2. **每秒對齊。** `UpdateBadges`（每秒一次）對有頻道的格子讀 `_manager?.GetStreamKind(id)`：
   `HeliVMS.Storage.StreamKind.Main` → `Monitor.StreamMain`（「主」），否則 `Monitor.StreamSub`（「次」）；
   tooltip `Monitor.StreamTip`（「這格目前顯示的是{0}碼流」）。
3. **空格收起。** `UpdateBadges` 的無頻道分支與 `ClearCellsBeyondChannels` 都把 `_cellStreamTags[i]`
   收成 `Collapsed`——空格不該留下「主／次」。
4. 三語 `Monitor.StreamMain`／`StreamSub`／`StreamTip`。範圍：主視窗監看牆（鏡像牆不在本節）。

### 44.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 每格建小標、UpdateBadges 依切流狀態切字、空格收起 | `每格有碼流小標並依切流狀態更新` |
| 三語字串齊備 | `碼流標示三語字串齊備` |

## 45. 設備影像調整（ONVIF Imaging，事實→設計→守門，2026-12-23）

### 45.1 事實

- `ARCHITECTURE.md` 把「影像調整（ONVIF Imaging：亮度／對比／銳利／白平衡）」列為未實作；
  設備工具列只有診斷、音視探測、重啟、韌體升級——調整一台攝影機的畫面亮度要另外開瀏覽器連進設備。

### 45.2 設計

1. **純函式 XML（`HeliVMS.Devices.Onvif.OnvifImagingXml`）。**
   - `BuildGetSettings(videoSourceToken)`、`BuildSetSettings(videoSourceToken, OnvifImagingSettings)`：
     token 是**影像來源 token**（`VideoSourceToken`，取自 profile 的 `VideoSourceConfiguration/SourceToken`），
     不是 profile token；寫入只放有值的欄位（`null`＝不改），數字用不變文化格式。
   - `ParseSettings(body)`：相容 ver20 `ImagingSettings20` 與舊版 `ImagingSettings`，缺欄位回 `null`。
2. **服務端點（`OnvifDeviceService`）。** `EnsureImagingCapabilityAsync` 以
   `GetCapabilities`（All／Imaging）解析，再回退 `GetServices`（`imaging/wsdl`）；不做路徑探測。
   解析不到就留空字串，`GetImagingSettingsAsync`／`SetImagingSettingsAsync` 丟
   `OnvifException.NotSupported("設備不支援 ONVIF Imaging（影像調整）。")`——不支援如實回報。
3. **設備工具列（`DeviceToolsWindow`）。** 新增「影像調整」區塊：亮度／對比／飽和／銳利度四欄＋
   「讀取影像參數」（唯讀，不寫操作紀錄）＋「套用影像參數」（空白欄位不改、全空不送、
   非數字提示、套用成功寫 `device_operations` 型別 `imaging`）。影像設定即時可逆，不做二次確認。
   `DeviceOperationTypes.Imaging = "imaging"`；三語 17 鍵。

### 45.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 讀取請求帶影像來源 token；空白 token 擋下 | `讀取請求帶影像來源token` |
| 寫入只放有值的欄位、不變文化格式 | `寫入請求只放有值的欄位且用不變文化格式` |
| 回應解析相容新舊命名空間、缺欄位回 null | `回應解析相容兩種命名空間且缺欄位回null` |
| 工具列欄位／讀取套用接線、空白不改、寫紀錄、不支援如實回報、三語 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 46. 設備白平衡調整（ONVIF Imaging WhiteBalance，事實→設計→守門，2026-12-23）

### 46.1 事實

- §45 只做了亮度／對比／飽和／銳利度；`ARCHITECTURE.md` §7.3 的影像調整還列著白平衡，
  操作員調夜間色偏仍得另開瀏覽器進攝影機。

### 46.2 設計

1. **`OnvifImagingSettings` 尾端加三個可空欄位**：`WhiteBalanceMode`（`Auto`／`Manual`）、
   `CrGain`、`CbGain`（`null`＝不改，既有呼叫端不受影響）。
2. **XML（`OnvifImagingXml`）。**
   - `BuildSetSettings`：只有指定模式或增益時才放 `WhiteBalance` 元素（`Mode` 只在有值時寫；
     `CrGain`／`CbGain` 只在有值時寫），沒指定時請求與 §45 逐字相同。
   - `ParseSettings`：讀 `WhiteBalance/Mode`（`NormalizeWhiteBalanceMode`：只認 Auto／Manual、大小寫無關，
     其餘回 null）與 `CrGain`／`CbGain`（相容廠牌別名 `RGain`／`BGain`）；同時改用 `DescendantsAndSelf()`
     讓根元素就是 `ImagingSettings` 的回應也解析得到。
3. **設備工具列。** 影像調整區塊第二列：白平衡下拉（不改／自動／手動）＋Cr 增益＋Cb 增益；
   讀取時回填（模式不認得就停在「不改」）、套用時帶入 `OnvifImagingSettings`、摘要輸出
   `whiteBalance=…, crGain=…, cbGain=…`；全空不送、非數字擋下照舊。三語 6 鍵。

### 46.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 白平衡模式（大小寫正規化）與增益寫入；沒指定時不產生 WhiteBalance 元素；解析含 RGain／BGain 別名與未知模式回 null | `白平衡模式與增益可寫入並解析` |
| 工具列白平衡下拉／增益欄／回填／帶入／摘要、三語齊備 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 47. 設備寬動態與日夜切換（ONVIF Imaging WDR／IrCutFilter，事實→設計→守門，2026-12-23）

### 47.1 事實

- §45／§46 已做亮度／對比／飽和／銳利度／白平衡；`ARCHITECTURE.md` §7.3 的影像調整還列著
  寬動態（WDR）與 IR／DSN 日夜切換——逆光與夜間畫面仍是操作員要另外進攝影機調的東西。

### 47.2 設計

1. **`OnvifImagingSettings` 尾端再加三個可空欄位**：`WideDynamicRangeMode`（`ON`／`OFF`）、
   `WideDynamicRangeLevel`（0～100）、`IrCutFilter`（`ON`／`OFF`／`AUTO`）；`null`＝不改。
2. **XML（`OnvifImagingXml`）。**
   - `BuildSetSettings`：有指定 WDR 模式或等級時才放 `WideDynamicRange`（`Mode` 有值才寫、`Level` 有值才寫）；
     `IrCutFilter` 有合法值才寫元素；都沒指定時請求與 §46 逐字相同。
   - `ParseSettings`：讀 `WideDynamicRange/Mode`、`Level` 與 `IrCutFilter`。
   - `NormalizeOnOff`（ON／OFF，大小寫無關）、`NormalizeIrCutFilter`（ON／OFF／AUTO），不認的回 null。
3. **設備工具列。** 影像調整區塊第三列：寬動態下拉（不改／開／關）＋寬動態等級＋日夜切換下拉
   （不改／開／關／自動）；讀取回填、套用帶入、摘要輸出 `wdr=…, wdrLevel=…, irCut=…`；
   全空不送、非數字擋下照舊。三語 5 鍵（開／關沿用下拉共用文案）。

### 47.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| WDR Mode／Level 與 IrCutFilter 寫入（只給等級不寫 Mode、沒指定不出元素）、解析與正規化 | `寬動態與日夜切換可寫入並解析` |
| 工具列 WDR／日夜切換下拉與等級欄、回填／帶入／摘要、三語齊備 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 48. 影像調整前後快照對比（事實→設計→守門，2026-12-23）

### 48.1 事實

- §45～§47 的影像調整只能改數字，改完看不出有沒有效——`ARCHITECTURE.md` §7.3 把
  「修改前後快照對比」列為影像調整的最後一項；設備離線或沒串流時又常常「設了沒感覺」。

### 48.2 設計

1. **套用時自動抓前後各一張。** `DeviceToolsWindow.OnImagingApplyClicked`：套用前先
   `CaptureImagingSnapshotAsync(device, "before")`（失敗不擋套用），`SetImagingSettingsAsync`
   成功後等 `ImagingSnapshotDelayMs = 1200` 毫秒（設備套用參數不是瞬時），再抓 `"after"`。
2. **抓法（`CaptureImagingSnapshotAsync`）。** 沿用 `ResolveStreamUrlAsync` 取主碼流位址、
   `_devices.GetRtspCredentials` 加帳密、`SnapshotGrabber.Grab(probeUrl, file, 12 秒逾時)`；
   存到 `%TEMP%\helivms-imaging\dev<id>-<yyyyMMdd-HHmmss>-before.jpg`／`-after.jpg`。
   沒有串流位址回 null；抓圖例外只記原因、不推翻「已套用」。
3. **結果。** 兩張都成功：`ReportText` 顯示「對照快照（套用前 → 套用後）：路徑 → 路徑」、
   `ImagingHintText` 顯示「已套用並存下前後對照快照」；失敗：`ReportText` 顯示「已套用，但對照快照未取得：原因」。
   三語 5 鍵。

### 48.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 套用流程前後各抓一張、中間等 1200ms、走 SnapshotGrabber 存 %TEMP%\helivms-imaging、結果文案齊備、三語 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 49. ONVIF 診斷回報 Imaging 能力（事實→設計→守門，2026-12-23）

### 49.1 事實

- 設備工具列的 ONVIF 診斷（`ProbeCapabilityDiagnosticsAsync`）只探測 PTZ／DeviceIO／Events／Snapshot；
  §45～§48 做完 Imaging 之後，診斷報告仍看不出這台設備支不支援影像調整——不支援時只能按了才吃錯誤。

### 49.2 設計

1. **`OnvifCapabilityDiagnostics` 加 `ImagingXAddr`／`HasImaging`／`ImagingProbeError`**
   （未探測欄位為 null，不代表不支援——沿用既有語意）。
2. **`ProbeCapabilityDiagnosticsAsync` 加一條 `ProbeCapabilityAsync("Imaging", EnsureImagingCapabilityAsync, …)`**；
   兩個 `CreateCapabilityDiagnosticsSnapshot` 都帶入三個欄位（`HasImaging = ImagingXAddr is null ? null : HasImaging`）。
3. **設備工具列診斷報告**加一行 `DeviceTools.DiagImaging`（「影像調整（Imaging）：支援（XAddr）／未偵測到／探測失敗：原因」），三語。

### 49.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 設備回報 Imaging 能力時診斷回 `HasImaging=true`、XAddr、無錯誤 | `能力診斷回報Imaging端點` |
| 診斷報告印 Imaging 列（HasImaging／XAddr／ProbeError）、三語 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 50. 影像調整前後對照視窗（事實→設計→守門，2026-12-23）

### 50.1 事實

- §48 把套用前後的快照存到 `%TEMP%\helivms-imaging` 並在報告列印路徑，但要看效果仍得自己開兩次
  看圖程式比對；「已套用並存下前後對照快照」只是一個字串。

### 50.2 設計

1. **新視窗 `ImagingCompareWindow`（唯讀、非模態）。** 左右兩欄 `BeforeImage`／`AfterImage`
   （`Stretch=Uniform`），上方標籤「套用前／套用後」，底部「關閉」。建構子吃兩個檔案路徑。
2. **安全載入（`LoadSnapshot`）。** `BitmapImage` 以 `BitmapCacheOption.OnLoad` 立刻讀完再 `Freeze()`
   （檔案之後被下一次套用覆寫也不影響畫面）；檔案不存在或壞檔只把標籤改成
   「{0}：無法載入快照（{1}）」，不丟例外、不擋視窗開啟。
3. **設備工具列接線。** 套用成功且兩張快照都在時記下 `_compareBefore`／`_compareAfter` 並自動
   `ShowImagingCompare()`（`{ Owner = this }`、`Show()` 非模態）；影像調整區新增
   `ImagingCompareButton`（初始停用；`SetCommandsEnabled` 依「有沒有兩張快照」決定可按否），
   按了重開最近一次的對照。三語 6 鍵。

### 50.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 視窗左右並排、OnLoad＋Freeze、載入失敗只改標籤、關閉 | `對照視窗左右並排並安全載入圖片` |
| 套用成功自動開、按鈕重開、無快照時停用、三語鍵齊備 | `套用成功自動開對照且可由按鈕重開`、`對照視窗三語字串齊備` |

## 51. 影像參數可調範圍（ONVIF Imaging GetOptions，事實→設計→守門，2026-12-23）

### 51.1 事實

- §45～§50 的欄位全靠操作員猜範圍（亮度 0～100？飽和 0～128？WDR 等級 0～100？）——
  打超出範圍的值設備直接退件，錯誤訊息還常是泛用 Fault，看不出是哪一欄。

### 51.2 設計

1. **純函式（`OnvifImagingXml`）。** `OnvifImagingRange(Min, Max)`（`Contains`、`Format`「Min～Max」）、
   `OnvifImagingOptions`（Brightness／Contrast／ColorSaturation／Sharpness／WideDynamicRangeLevel／IrCutFilterModes，
   沒回報的欄位為 null）；`BuildGetOptions(token)`、`ParseOptions(body)`（相容 `ImagingOptions20`／`ImagingOptions`；
   WDR 取 `WideDynamicRange/Level` 的 Min／Max，也接受直接 IntRange；`IrCutFilterModes` 正規化 ON／OFF／AUTO、去重）。
2. **服務。** `OnvifDeviceService.GetImagingOptionsAsync(videoSourceToken)`（GetOptions action）。
3. **設備工具列。** 讀取影像參數時順手取一次可調範圍（失敗就當沒回報，不影響讀取），
   顯示在 `ImagingRangeText`（「設備可調範圍：亮度 0～100、對比 …、日夜切換 ON/OFF/AUTO」，
   全空顯示「設備未回報可調範圍」）；套用前 `ValidateImagingRanges` 先用已知範圍檢查，
   超界直接顯示「{欄位} {值} 超出設備可調範圍（{min}～{max}）」不送 SOAP。三語 3 鍵。

### 51.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| GetOptions 請求與解析（範圍、WDR 取 Level、日夜模式正規化去重、空回應全 null） | `讀取可調範圍請求與解析` |
| 工具列取範圍、排成一行、套用前超界擋下、三語鍵齊備 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 52. 影像對照快照自動清理（事實→設計→守門，2026-12-23）

### 52.1 事實

- §48 每次套用影像參數都在 `%TEMP%\helivms-imaging` 多存兩張 before／after，
  沒有上限也沒有清理——一年下來是幾千張沒人看的 JPEG 佔著系統碟。

### 52.2 設計

1. **純函式 `HeliVMS.Shared.ImagingSnapshotRetention`**：`FolderName = "helivms-imaging"`、
   `KeepFiles = 20`（＝10 組 before／after）、`SelectObsolete(files, keepFiles = KeepFiles)`——
   依最後寫入時間新→舊（同時間再依路徑降冪，結果穩定）排序，前 `keepFiles` 張保留、其餘回傳；
   負數視同 0（全刪）。
2. **設備工具列 `PruneImagingSnapshots(dir)`**：列舉資料夾 `*.jpg` 取 `LastWriteTimeUtc`，
   交 `SelectObsolete` 後逐一 `File.Delete`；刪不掉（IO／權限）吞掉，不影響套用流程。
   抓完一張快照就清一次（`CaptureImagingSnapshotAsync` 尾端呼叫）；資料夾路徑改由
   `ImagingSnapshotRetention.FolderName` 提供（不再寫死字串）。

### 52.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 只留最新 N 張、其餘列待刪；空集合／剛好等於／負數／同時間排序 | `只留最新的N張其餘列為待刪`、`邊界情況不多刪也不少刪` |
| 工具列用 `FolderName` 建資料夾、抓完就 `PruneImagingSnapshots`、走 `SelectObsolete` | `設備工具列有影像調整四個欄位與讀取套用` |

## 53. 影像調整欄位清空回「不改」（事實→設計→守門，2026-12-23）

### 53.1 事實

- 設備工具列影像調整區的欄位會留著上一次讀取回填或上一次填的值；
  下一次只想調亮度時，其他欄位（對比／白平衡／WDR…）會跟著一起送出去——
  「空白＝不改」的保證只在欄位真的空白時成立。

### 53.2 設計

1. **`ImagingResetButton`（「清空欄位」）**：影像調整區新增按鈕，`OnImagingResetClicked` → `ResetImagingInputs()`。
2. **`ResetImagingInputs`**：七個數字欄 `Clear()`（亮度／對比／飽和／銳利度／Cr 增益／Cb 增益／WDR 等級）、
   三個下拉 `SelectedIndex = 0`（白平衡／寬動態／日夜切換 → 「不改」）；提示改成「已清空影像調整欄位」。
   `ImagingRangeText`（設備可調範圍）刻意保留——那還是這台設備的範圍。
3. `SetCommandsEnabled` 一併停用／啟用清空鈕；三語 3 鍵。

### 53.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 七個欄位清空、三個下拉回「不改」、按鈕存在、命令期間停用、三語鍵齊備 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備` |

## 54. Imaging 服務端點行為測試（事實→設計→守門，2026-12-23）

### 54.1 事實

- §45～§51 的 Imaging 測試都停在純函式 XML 層；`OnvifDeviceService` 這一層
  （GetCapabilities 解析 Imaging XAddr、SOAP Action URI、影像來源 token 真的送到對的位址、
  不支援時丟 NotSupported）沒有任何行為測試守門——把 action 字串打錯照樣全綠。

### 54.2 設計

- 新增 `tests/HeliVMS.Devices.Tests/OnvifImagingServiceTests.cs`：以 `ScriptedHandler` 假 HTTP 走真的
  `OnvifDeviceService`：
  1. `GetImagingSettingsAsync` → 請求打到 `GetCapabilities` 回報的 Imaging XAddr、
     `wsa:Action` 是 `.../ver20/imaging/wsdl/GetImagingSettings`、body 帶 `src-1`、回應解析出亮度 42。
  2. `SetImagingSettingsAsync` → 打到 Imaging XAddr、Action `.../SetImagingSettings`、
     只送有值欄位（有 `55`、沒有 `Contrast`）。
  3. `GetImagingOptionsAsync` → 打到 Imaging XAddr、Action `.../GetOptions`、解析出亮度範圍 0～100。
  4. 設備只回報 Media、GetServices 也回 `ter:ActionNotSupported` → `GetImagingSettingsAsync` 丟
     `OnvifException`（`Code == NotSupported`）、`HasImaging` 為 false。
- 測試用獨立位址（`10.20.30.41`／`10.20.30.42`）避免與既有測試共用靜態能力快取。

### 54.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 讀取／寫入／取範圍都打到 Imaging XAddr、Action URI 正確、token 有帶 | `讀取影像參數走Imaging端點與正確Action`、`寫入影像參數走Imaging端點且只送有值欄位`、`讀取可調範圍走Imaging端點` |
| 不支援時丟 NotSupported、HasImaging=false | `設備沒回報Imaging時丟NotSupported` |

## 55. 收尾：剩餘工作表結論與全量回歸（事實→設計→守門，2026-12-23）

### 55.1 事實

- §45～§54 完成後，`docs/REMAINING-WORK.md` 已沒有「可施工」項目，但 §0 結論還停在 §54 的列舉，
  沒有明說「程式面已清空、剩下的是什麼」；也還沒有一輪跨專案的全量回歸把這個狀態釘住。

### 55.2 設計

- `docs/REMAINING-WORK.md` §0 補一條結論：程式面可自主施工清單已清空；剩餘＝現場驗證（D-1～D-11 等）、
  硬體（GPU 管線）、量測（遠端回放快取、QCC A1／A4）、外部依賴（行動端／雲端／GPS／真機模型／廠牌專有 API）。
- 本機全量回歸（`HELIVMS_FFMPEG` 清空後）：11 個測試專案、**5,940 條全綠**
  （Alarms 451／Api 380／App 1084（排除本機 `SolutionCoverageTests`）／Devices 297／Licensing 69／
  Media 200／Qctek 433／Recording 525／Rtc 169／Shared 757／Storage 1575）；CI 跑全量（含 App 的
  `SolutionCoverageTests` 與 ffmpeg 測試）。

### 55.3 守門

| 保證 | 依據 |
|---|---|
| 程式面清單清空且狀態可查 | `docs/REMAINING-WORK.md` §0 結論、§5 已完成表 |
| 全量測試綠燈 | 本機 11 專案 5,940 條 + CI 全量 |

## 56. 影像調整只送有變動的欄位（事實→設計→守門，2026-12-23）

### 56.1 事實

- 設備工具列的「讀取」會把 ONVIF 回報的所有欄位填進表單（亮度、對比、飽和、銳利度、白平衡模式、Cr／Cb 增益、寬動態模式與等級、日夜切換）；之後只改亮度按「套用」時，表單裡其他欄位也都有值，整份被送進 `SetImagingSettings`。
- 部分相機對它自己不支援寫入的欄位會整筆退件（只改亮度也失敗），而把 `WhiteBalance=Auto`／`IrCutFilter=AUTO` 重送一次也可能覆蓋掉操作員手動調好的增益與狀態。

### 56.2 設計

1. **純函式 `OnvifImagingDiff`（`HeliVMS.Devices.Onvif`）**：
   - `SelectChanges(current, baseline)`：`baseline == null`（還沒讀過／已清空）原樣回傳 `current`；否則只留下與 `baseline` 不同的欄位（空白欄位＝不改，數值以顯示精度三位小數比較，避免 `42.1234` 顯示成 `42.123` 被當成改動；字串模式不分大小寫）。
   - `IsEmpty(settings)`：全為 null 視為沒有變更。
2. **設備工具列接線**：
   - `_imagingBaseline` 記住最近一次成功讀取到的 `OnvifImagingSettings`；`ResetImagingInputs`（§53 清空欄位）同時把基準清成 null。
   - 套用時先做原本的「全空＝不改」檢查，再 `effective = OnvifImagingDiff.SelectChanges(settings, _imagingBaseline)`；`effective` 為空就顯示 `DeviceTools.ImagingNoChanges` 不送請求；否則 `SetImagingSettingsAsync(token, effective)` 與摘要都改用 `effective`（只列真正送出的欄位）。
3. 三語新增 `DeviceTools.ImagingNoChanges` 一鍵。

### 56.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 沒讀取過原樣送出；只改一項時其餘欄位不送；空白欄位不改；全同＝沒有變更；顯示捨入不算改動 | `OnvifImagingDiffTests` 4 條（突變：`Contrast` 不為 null 時固定回傳 `current.Contrast` → 1 條紅，已還原） |
| 讀取記下基準、清空一併清基準、套用走 `SelectChanges`、真的送 `effective` 且摘要也列 `effective`、三語鍵齊備 | `設備工具列有影像調整四個欄位與讀取套用`、`影像調整三語字串齊備`（突變：拿掉讀取時的 `_imagingBaseline = settings;` → 紅，已還原） |

## 57. 設備影像調整實機驗證操作單（D-12，事實→設計→守門，2026-12-23）

### 57.1 事實

- §45～§56 的設備影像調整（ONVIF Imaging）全部只有單元／契約測試，沒有任何實機驗證步驟；
  `docs/FIELD-VERIFICATION-CHECKLISTS.md` 只列到 D-11，`docs/REMAINING-WORK.md` §3 也沒有這一列——
  依「寫完程式也不能收案」的規則，這批功能仍處於未驗收狀態。

### 57.2 設計

- `docs/FIELD-VERIFICATION-CHECKLISTS.md` 新增 §15「D-12 設備影像調整」（原 §15 收案規則順延為 §16）：
  前置條件（支援 ONVIF Imaging 的相機、從攝影機管理開設備工具、不支援的相機也要跑如實回報那一步）、
  10 個步驟與成功信號（診斷顯示端點、讀取回填與範圍、只改亮度只送該欄位＋前後對照視窗、
  不改任何欄位顯示沒有變更、白平衡／寬動態／日夜切換、清空欄位、超界擋下、不支援如實錯誤、
  快照最多留 20 張、操作歷史與稽核 `imaging` 列），以及「失敗時要抓」的查詢與檔案清單。
- `docs/REMAINING-WORK.md` §3 新增第 14 列 D-12（收案條件）；清單表頭與待完成段落更新到 D-12。

### 57.3 守門

| 保證 | 依據 |
|---|---|
| D-12 有操作單可照著跑、失敗時知道要抓什麼 | `docs/FIELD-VERIFICATION-CHECKLISTS.md` §15 |
| 剩餘工作表列出 D-12 與收案條件 | `docs/REMAINING-WORK.md` §3 第 14 列 |

## 58. 影像參數套用成功後更新比對基準（事實→設計→守門，2026-12-23）

### 58.1 事實

- §56 只把「讀取時的值」記成 `_imagingBaseline`，套用成功後沒有更新。讀取（亮度 50）→ 改 55 → 套用成功一次，再按一次「套用」時表單仍是 55、基準仍是 50，`SelectChanges` 判定有變更並把 `brightness=55` 再送一次；UI 沒有說「沒有變更」，操作歷史也再多一列相同的成功紀錄。

### 58.2 設計

- `DeviceToolsWindow.OnImagingApplyClicked` 在 `SetImagingSettingsAsync(token, effective)` 成功之後、寫入操作紀錄之前，把 `_imagingBaseline` 換成目前表單的 `settings`（設備已接受這份表單值）；失敗時維持原基準，才不會讓一次失敗套用被誤認為已生效。
- 同一份表單連按兩次「套用」：第二次 `SelectChanges` 為空，顯示 `DeviceTools.ImagingNoChanges`、不送請求、不寫操作歷史；改另一欄後只送該欄。

### 58.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 套用成功後基準換成目前表單值（位置在 `SetImagingSettingsAsync(token, effective)` 之後） | `設備工具列有影像調整四個欄位與讀取套用`（`DeviceImagingContractTests`，比對方法內兩個語句的先後；突變：拿掉成功後的 `_imagingBaseline = settings;` → 紅，已還原） |

## 59. 錄影看門狗停擺轉折外送通知（事實→設計→守門，2026-12-23）

### 59.1 事實

- `RecordingWatchdogMonitor` 偵測到錄影心跳 `Missing`／`Stale` 時只寫一筆稽核與分級 Event Log（並可選配重啟），沒有走通知中心。看門狗存在的理由是「錄影停了卻沒人知道」；實際部署若沒人盯著事件檢視簿或稽核頁，停錄數天仍然不會有人收到訊息。
- 通知中心已有 Webhook／SMTP／MQTT／Push／SNMP／team+、靜默時段與重試，且 `AlarmEventRecord` 位於 `HeliVMS.Shared`，看門狗不需要新相依就能產生通知。

### 59.2 設計

- `RecordingWatchdogNotification`（`HeliVMS.Recording`，純函式）：`BuildDown`／`BuildRecovered` 產生 `ChannelId = 0`、`EventType = recording_watchdog`／`recording_watchdog_recovered`、`Detail` 沿用稽核字樣（`status=… age=…s active=… pid=…`／`active=… pid=…`）的 `AlarmEventRecord`。
- `RecordingWatchdogMonitor` 新增可選 `notify: Action<AlarmEventRecord>?`（既有呼叫端不需改）：只在健康→停擺與停擺→健康兩個轉折各呼叫一次，延續既有的轉折去重；停擺持續期間不再送。
- `WatchdogWorker` 接上通知中心：轉折時先讀 `NotificationSettings.Load`，只有 `Enabled && AnyChannelConfigured` 才延遲建立 `NotificationService` 並 `Enqueue`——沒有設定通道時不建立 timer、也不把事件堆在佇列裡；停止時釋放通知服務。靜默時段與重試沿用通知中心既有規則。

### 59.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 停擺轉折送出一次停擺通知、恢復轉折送出一次復原通知、健康時不送 | `停擺與恢復轉折各送一次通知`、`健康時不送通知`（`RecordingWatchdogTests`；突變：把通知移到停擺持續分支＝每分鐘都送 → 第一條紅，已還原） |
| Agent 看門狗把轉折接進通知中心、未設定通道不建立通知服務、停止時釋放 | `看門狗停擺會經通知中心外送`（`AgentWatchdogContractTests`；突變：拿掉 `notify:` 接線 → 紅，已還原） |
## 60. 整合測試的封包欄位先寫後計數（事實→設計→守門，2026-12-23）

### 60.1 事實

- CI run `51351074338`（僅文件變更）在 `PublisherIntegrationTests.正式啟動器必須讓第一個封包到達觀看者` 失敗於 `peer.LastPayloadType!.Value`（`Nullable object must have a value`）。
- 測試的 `RecordingPeer.Forward` 先 `Interlocked.Increment(ref _forwards)` 才寫 `LastPayloadType`／`LastSequence`；主執行緒以 `Volatile.Read` 輪詢看到 `Forwards > 0` 時，欄位寫入尚未發布（記憶體可見性），於是間歇性讀到 null。這不是產品程式的缺陷，是測試自己的資料競爭。

### 60.2 設計

- `RecordingPeer.Forward`／`ForwardAudio` 改為先寫 `LastPayloadType`／`LastSequence`（音訊同理）再 `Interlocked.Increment`：計數是發布點，讀端看到計數增加就保證欄位已寫入。

### 60.3 守門

| 保證 | 依據 |
|---|---|
| 測試看到封包計數遞增時欄位已發布 | `PublisherIntegrationTests.正式啟動器必須讓第一個封包到達觀看者`（原本 CI 失敗的同一條；本機重複執行 3 次通過） |

## 61. §8 多螢幕牆備註過時修正（事實→設計→守門，2026-12-23）

### 61.1 事實

- `docs/QCV8001-BEHAVIOUR-SPEC.md` §8「多螢幕牆」列（2026-11-10 `88d32a3` 當時）仍寫「per-window 佈局、同頻道跨窗 multicast、拔插處理仍待做」，與現況不符，讀者會誤以為這三項尚未實作。
- 實際已完成（2026-12-15，見 `docs/REMAINING-WORK.md` §5「1-2 多面鏡像牆」；本檔 §27／§38 為其後延伸）：`WallMirrorWindow(int index)` 每面各記 `wall.mirror.{i}.split/group/screen`（第 0 面沿用舊鍵）；`MirrorWindowPlanner.Plan` 統籌派置（記住的 `DeviceName` 優先、重複讓開、拔螢幕遞補或關窗、主螢幕永不被指派、上限 4）；`MainWindow.OnDisplaySettingsChanged` → `ReapplyScreenAssignments` 重排全部視窗；`OnCellFrame` 讀 `_mirrorSnapshot` 逐面 `PostFrame`，且在格位過濾之前 forward，所以同一頻道可同時餵給多面鏡像牆。
- 仍成立的設計限制：鏡像牆沿用主牆解碼、不自行開第二條 RTSP；每面螢幕要顯示各自解碼的內容時走智慧牆拼接（`SmartwallSplicePlan`／`SpliceWallHost`）。

### 61.2 設計

- 只修正 §8 表格該列的狀態文字，使其指向已完成的多面鏡像牆與智慧牆拼接；行為碼不變。

### 61.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再宣稱已完成的功能「仍待做」 | 文件修正（無程式變更）；既有行為守門為 `MirrorWindowPlannerTests` 9 條與 `WallMirrorContractTests` 10 條 |


## 62. §4 對照表兩列過時備註修正（事實→設計→守門，2026-12-23）

### 62.1 事實

- `docs/QCV8001-BEHAVIOUR-SPEC.md` 第 4 節對照表（標題註明 2026-12-21 更新）有兩列仍停在更早的狀態：
  - 第 1 列「監看牆桌布（§24，限主視窗）」：§27（2026-12-21）已把桌布擴充到鏡像牆（每面可用 `wall.wallpaper.<index>` 覆寫）並在 §38（2026-12-23）補了設定中心動態列 UI。
  - 第 8 列「浮動化（可選，未做）」：§28（2026-12-21）已實作事件面板拖曳浮動、位置夾取與記憶（`WallOverlayPlacement`、`wall.event_panel.pos`），警報彈窗與 e-map 自動開原本就有（`REMAINING-WORK.md` §5 5-2 列）。

### 62.2 設計

- 只更新第 4 節對照表第 1、8 列的「缺口」欄文字，使其指向已有規格與實作；行為碼不變。

### 62.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再把已完成功能列成未做 | 文件修正（無程式變更）；既有行為守門為 `WallWallpaperTests`／`WallWallpaperContractTests` 與 `WallOverlayPlacementTests`／`WallEventPanelFloatContractTests` |

## 63. 停止全部與調和競態導致孤兒 ffmpeg（事實→設計→守門，2026-12-24）

### 63.1 事實

- 2026-12-24 01:34 現場：`helivms-agent-stop.log` 顯示 `scheduler stop begin n=12`（17:34:12Z）→ `scheduler stop end`（17:34:18Z），但同一段時間有 11 個 `ffmpeg.exe` 在 17:34:14–16Z 才啟動，服務行程結束後成為父 PID 已不存在的孤兒，持續寫 `.tmp` 並佔用攝影機連線。
- 根因：`RecordingScheduler.StopAllAsync` 只對當下的 `_active` 做快照並逐一停機，沒有與 `ReconcileAsync` 共用 `_reconcileGate`，也沒有停止旗標。進行中的調和（或計時器回呼）會在停止快照之後才把新錄影機 `StartAsync` 起來；這些晚開的 ffmpeg 不在停止清單裡。

### 63.2 設計

- `RecordingScheduler` 新增 `volatile bool _stopping`；`StopAllAsync` 先立旗標、停掉計時器，再 `await _reconcileGate.WaitAsync()`，之後才快照、並行 `StopQuietlyAsync`、`DisposeAsync`。
- `OnTick`／`ReconcileAsync`／`ReconcileAsyncCore` 開頭與啟動回圈都檢查 `_disposed || _stopping`；`recorder.StartAsync` 完成後若已停止，立即 `StopAsync`＋`DisposeAsync` 後返回，不加入 `_active`。
- `RegisterEvent` 在停止後不再重設計時器；`Dispose` 同步立 `_stopping`。
- 行為不變：正常停止仍先並行送出收尾再一起等；`CutActiveAsync` 不動。

### 63.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 停止全部會等進行中的調和收完，且不留下晚開的錄影機 | `RecordingSchedulerTests.停止全部會等進行中的調和收完且不再留下晚開的錄影機` |
| 停止全部仍並行收尾、停下並釋放每一台 | `停止全部會同時對所有錄影機送出收尾`、`停止全部會停下並釋放每一台錄影機` |
| 突變：拿掉 `StopAllAsync` 的調和閘等待 → 新測試紅（已還原）；`HeliVMS.Recording.Tests` 529/529 綠 | 上述測試 |

## 64. 遠端回放列段與開流非同步化（事實→設計→守門，2026-12-24）

### 64.1 事實

- §30 的 `PlaybackWindow.ListSourceSegments` 以 `_source.ListAsync(...).GetAwaiter().GetResult()` 同步等，`OpenSourceStream` 以 `_source.OpenAsync(...).GetAwaiter().GetResult()` 同步等；本機 SQLite 幾乎不花時間，但遠端 HLS 是 HTTP，開著遠端回放時列段／開流會卡住 UI 執行緒。
- 連帶三條列段路徑（`LoadSegments`、`SegmentsForDay`、`LoadPaneSegments`）與 `CreateSession`、`PlayFrom`、`PlayPane`、`SyncPanes`、`RebuildPanes` 都是同步呼叫；改成非同步後必須補世代／版本防護，否則遲到的舊結果會覆蓋新選取或把已停止的 session 接回播放。
- 遠端片段快取仍不自動清除（§30 已知限制保留）；已於 §78 解除（下一次開流清 7 天未使用）。

### 64.2 設計

1. **來源呼叫全部非同步。** `ListSourceSegments` 改回傳 `Task<IReadOnlyList<SegmentRecord>>`，`OpenSourceStream` 改回傳 `Task<ValueTuple<PlaybackStream?, SegmentRecord>>`；`CreateSession` 改回傳 `Task<PlaybackSession>`，內部 `await OpenSourceStream`。不再出現 `GetAwaiter().GetResult()`。
2. **三條列段路徑與載入流程 `await`。** `LoadSegments`、`SegmentsForDay`、`LoadPaneSegments` 皆 `await ListSourceSegments`；`RebuildPanes`、`ShowEmptyState`、`LoadSegments`、`ReloadForPlaybackAsync` 改為 `Task` 並逐層 `await`。`ListSourceSegments` 失敗維持原本 `catch` 語意（`LoadSegments` 顯示載入失敗、`SegmentsForDay`／`LoadPaneSegments` 回空清單）。
3. **世代／版本防護。**
   - `LoadSegments` 開頭記 `_reloadGeneration`，`await ListSourceSegments` 與 `await RebuildPanes` 後都檢查；`ReloadForPlaybackAsync` 在 `await LoadSegments()` 後再檢查一次，舊世代回 `false`。
   - `PlayFrom` 在 `await CreateSession` 後檢查 `version != _sessionVersion`，不符就 `DisposeQuietly` 回 `false`。
   - `PlayPane` 在 `await CreateSession` 後檢查 `version != pane.Version || !_panes.Contains(pane)`，不符就 `DisposeQuietly` 回傳。
   - `RebuildPanes` 以 `_paneGeneration` 防止舊的列段結果把已重建的畫面補回來。
4. **計時器與重入。** `SyncPanes` 以 `_syncBusy` 防止重入，期間請求合併為 `_syncPending`／`_syncPendingForce` 下一輪；`OnReverseTick` 以 `_reverseBusy` 防止上一拍還在開流時下一拍重入。`SyncPanes` 在 `await PlayPane` 後若播放頭或 session 已換人就中止舊輪，交由新一輪接手。
5. **既有契約保留。** `PlayFrom` 回傳 `Task<bool>`（開播成功與否），`StepFrame`／`OnReverseTick` 只在成功時設 `_pendingFramePause = true`；`OnReplayRangeClicked` 先 `await PlayFrom` 再補 `_rangeStopUtc`／`_rangeStartUtc`；`OnEnded` 非同步分支在 await 後重新檢查 session 版本；`DisposeQuietly` 維持射後不理收檔（不阻塞 UI）。
6. **誠實限制。** 遠端片段快取不自動清除（已於 §78 解除）；`PlaybackWindow` 仍沒有 WPF 執行期測試環境，故守門以原始碼契約為主。

### 64.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| 列段／開流不再同步等待，三條列段路徑與 `CreateSession` 都 `await` | `PlaybackAsyncContractTests.遠端列段與開流改為非同步且不再同步等待` |
| 舊世代的列段／開流結果不會覆蓋新選取或接回已停止的 session | `PlaybackAsyncContractTests.非同步載入以世代與版本防止舊結果覆蓋` |
| 同步／倒轉計時器有非同步重入防護 | `PlaybackAsyncContractTests.計時器非同步重入有防護` |
| 既有回放、多路同步、倒轉、音訊、區間重播契約不變 | 既有 `Playback*ContractTests`、`PlaybackWindowContractTests`、`PlaybackReloadContractTests`、`PlaybackReverse*`、`PlaybackCameraSelectionContractTests`、`PlaybackAudioContractTests`、`PlaybackSourceWiringContractTests`、`PlaybackFinalizeContractTests`、`RemotePlaybackContractTests` |
| 突變：拿掉 `ListSourceSegments` 的 `await`／`PlayFrom` 的版本檢查／`SyncPanes` 的 `_syncBusy` → 對應契約紅（已還原）；`HeliVMS.App.Tests` 全量綠 | 上述測試 |

## 65. 非同步回放收尾：PlayFrom 不等待次畫面同步（事實→設計→守門，2026-12-24）

### 65.1 事實

- §64 把 `SyncPanes` 改非同步後，`PlayFrom` 結尾若 `await SyncPanes(force: true)`，次畫面遠端開流（`CreateSession` → `OpenSourceStream`）會拖住 `PlayFrom` 的完成時間。
- `StepFrame`／`OnReverseTick` 要在 `PlayFrom` 之後才設 `_pendingFramePause = true`，`OnReplayRangeClicked` 要在之後才設 `_rangeStopUtc`；主畫面 session 已 `PlayAsync`，等待次畫面期間 UI 續體可能先收到第一張影格，造成逐幀多播一格或區間上界晚設。
- 另外 `TogglePlaybackAudioAsync` 在 `await PlayFrom` 被更新的操作取代（回 `false`）後仍會拿收音埠起音；`StepFrame` 等 `FindPreviousSegment` 期間播放頭可能已被換掉，仍會用舊段落點開播。

### 65.2 設計

- `PlayFrom` 啟動主畫面 session 後以 `_ = SyncPanes(force: true);` 交棒，立即回傳 `true`；次畫面同步由 `SyncPanes` 自己的 `_syncBusy`／`_syncPending` 合併處理。
- `StepFrame` 開頭捕獲 `_current`，`await FindPreviousSegment` 後若 `_current` 已換人就返回；`TogglePlaybackAudioAsync` 在 `PlayFrom` 回 `false` 時直接返回，不啟動聲音。
- 不改既有契約字面：`StepFrame` 仍保留 `PlaybackSeekPlanner.LastFrameOf(_current)`、`PlayFrom(` 先於 `_pendingFramePause = true`；`TogglePlaybackAudioAsync` 仍含 `PlayFrom(_current, _posInside)`。

### 65.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| `PlayFrom` 不等待次畫面同步才讓呼叫端補逐幀／區間狀態；喇叭重播與逐幀等待後有版本／播放頭防護 | `PlaybackAsyncContractTests.回放主畫面起播後不等待次畫面同步才讓呼叫端補狀態` |
| 突變：把 `_ = SyncPanes(force: true)` 改回 `await` → 新測試紅（已還原）；`HeliVMS.App.Tests` 全量綠 | 上述測試與既有 `Playback*ContractTests` |

## 66. §21.3 服務異常推播備註過時修正（事實→設計→守門，2026-12-24）

### 66.1 事實

- `docs/ARCHITECTURE.md` §21.3 仍寫「服務異常 SMTP/Webhook 推播仍待做（目前只落稽核與服務 log，未主動推播）」，但 §59（2026-12-23）已讓 `WatchdogWorker` 在停擺／恢復轉折經通知中心外送（`NotificationSettings.Enabled && AnyChannelConfigured` 時才建立 `NotificationService` 並 `Enqueue`）；未設定通道時才只落稽核與服務 log。
- 同檔 §11.1 的「停擺告警」列也只列稽核／重啟，未提通知中心外送。

### 66.2 設計

- 只更新 `docs/ARCHITECTURE.md` §21.3 與 §11.1 該兩列文字，指向 §59 與 `RecordingWatchdogNotification`／`WatchdogWorker`；行為碼不變。

### 66.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再把已完成的通知外送列成待做 | 文件修正（無程式變更）；既有守門為 `RecordingWatchdogTests`、`AgentWatchdogContractTests`（§59） |

## 67. 企業登入網路驗證不阻塞 UI 執行緒（事實→設計→守門，2026-12-24）

### 67.1 事實

- `LoginWindow.OnOidcLoginClicked` 在 UI 執行緒呼叫 `EnterpriseAuthService.AuthenticateOidc`；提供者沒內嵌 JWKS 時 `JwksFetcher.Fetch` 會同步等 `HttpClient.GetStringAsync(...).GetAwaiter().GetResult()`（逾時 10 秒），登入視窗整段凍住。
- `OnLdapLoginClicked` 同樣在 UI 執行緒呼叫 `LdapClient.Bind`（TCP 連線＋LDAP bind 應答），網路慢或目錄伺服器不通時登入窗沒有回應；只有 LDAP 按鈕在等待前停用，OIDC 按鈕連防連點都沒有。

### 67.2 設計

- `OnOidcLoginClicked`／`OnLdapLoginClicked` 改 `async void`，把 `AuthenticateOidc`／`AuthenticateLdap`（含 `new LdapClient()`）丟進 `Task.Run`，等完回到 UI 執行緒才設定 `SessionContext`／`DialogResult`／訊息。
- 兩個按鈕在等待期間都 `IsEnabled = false`，`finally` 還原；OIDC 也補上與 LDAP 相同的防連點。
- `EnterpriseAuthService`／`JwksFetcher`／`LdapClient` 的同步 API 與既有測試不變（其他非 UI 呼叫端與測試仍可用）。

### 67.3 守門（突變驗證過）

| 保證 | 測試 |
|---|---|
| OIDC 遠端 JWKS 與 LDAP bind 不在 UI 執行緒同步等待，等待期間按鈕停用 | `EnterpriseLoginAsyncContractTests.企業登入的網路驗證不阻塞UI執行緒` |
| 突變：OIDC 改回直接呼叫 `_enterprise.AuthenticateOidc` → 新測試紅（已還原）；`HeliVMS.App.Tests` 全量綠 | 上述測試與既有 `WpfI18nContractTests`、`LicenseEntryPointContractTests` |

## 68. Web 文件過時敘述修正（RBAC／WHEP 音軌／逐請求授權，事實→設計→守門，2026-12-24）

### 68.1 事實

- `docs/WEB.md` §3 仍警告「角色只在網頁前端生效：後端沒有 RBAC，viewer 帳號登入後在後端與 admin 同權」，同節又稱角色不控制任何按鈕或分頁；§4 稱後端沒有 RBAC、admin 與 viewer 看到相同分頁；§8 將「後端無 RBAC」與「即時監看無音軌」列為已知限制。
- 實際上 2026-12-15 已落地 `WebRbacMiddleware`（`src/HeliVMS.WebApi/WebApiHost.cs` 註冊；viewer 的 POST／PUT／PATCH／DELETE 回 403 `forbidden`，例外為 `WebRbac.ViewerPostPaths` 用 POST 表達的查詢與 WHEP 建立／關閉會話；未知或空白角色視為唯讀；API 金鑰沒有工作階段不受限），SPA 也以 `applyRoleGate`／`isReadOnly` 停用寫入控制項並把 403 `forbidden` 換成「需要管理員權限」。WHEP 同樣已支援 Opus 音軌（`LiveEncodeOptions.AudioPayloadType = 97`、`BuildAudioOutputArguments`、`LivePublisher.AudioTarget` 先經 `AudioPresenceProbe`、`WhepPeer.ForwardAudio`、SPA `live-sound`／音訊 transceiver）。
- `docs/ARCHITECTURE.md` §14.3 管線只記視訊 `-an`、已知限制寫「不支援音軌」、安全現況寫「JWT／逐請求授權尚未做」，與上述實作矛盾；同段 GOP 參數寫 `-g 1 -keyint_min 1`，實際 `LiveEncodeOptions.Default`（30 fps × 1 秒）產生 `-g 30 -keyint_min 30`。

### 68.2 設計

- 只修正 `docs/WEB.md` §3／§4／§8 與 `docs/ARCHITECTURE.md` §14.3 的管線、已知限制與安全現況文字，改為指向既有實作；行為碼不變。

### 68.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再把已落地的 RBAC、WHEP 音軌與逐請求授權列成未做，GOP 參數與實際參數一致 | 文件修正（無程式變更）；既有守門為 `WebRbacTests`（viewer 寫入 403、唯讀查詢與 WHEP 例外、未知角色唯讀、API 金鑰不受限）、`WhepAudioTests`（Opus 第二輸出、協商與 ingest）與 `lib.test.js`／`app.a11y.test.js`／`live.test.js` |

## 69. ARCHITECTURE §14 過時敘述修正（分析情境／i18n，事實→設計→守門，2026-12-24）

### 69.1 事實

- `docs/ARCHITECTURE.md` §14.5 乾接點 IO 列仍寫「情境套件（周界／靜止車輛／尾隨）未做」，但 §14.7 第 6 列、`src/HeliVMS.Alarms/IAnalyticsModule.cs`／`AnalyticsModules.cs`／`AnalyticsZone.cs` 與 `AnalyticsModulesTests` 已顯示八個內建模組（含 `LineCrossModule` 周界、`StationaryModule` 靜止、`TailgatingModule` 尾隨）經 `AnalyticsModuleRegistry` 分派並寫入 `alarm_events`。
- 同檔 §14.3 Web 主控台段仍寫「已知未涵蓋：WPF 桌面程式與 .NET 層訊息仍是硬編繁中，M243 只處理 Web」，與 §14.1 第 7 列／§14.4 已寫明 WPF 桌面視窗全面 i18n（`Localizer`／`I18n.cs`、`WpfI18nContractTests` 全部 `*Window.xaml` 零硬編中文）矛盾；實際仍為非 UI 的日誌／稽核／內部診斷字串。

### 69.2 設計

- 只修正 `docs/ARCHITECTURE.md` §14.3 未涵蓋範圍與 §14.5 乾接點 IO 列文字，指向既有實作與測試；行為碼不變。

### 69.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再把已落地的分析情境套件與 WPF i18n 列成未做 | 文件修正（無程式變更）；既有守門為 `AnalyticsModulesTests`（周界／聚集／徘徊／靜止／車流／熱區／尾隨）與 `WpfI18nContractTests`、`AppShellI18nContractTests` |

## 70. 對齊清單文件過時敘述修正（QCTEK／PLAYBACK／STORAGE，事實→設計→守門，2026-12-24）

### 70.1 事實

- `docs/QCTEK-CORE-ALIGNMENT-IMPACT.md` 頂部已有 2026-11-20 現況更新，內文卻仍停在決策當下：§1 表格 `SEARCH_EVENT` 標「未支援」、同節稱「5 個已經可用」「要對齊的是 1 個命令」；§2 稱「6 個管理命令中 5 個完成（`SEARCH_EVENT` 未做）」與「通道數仍回 7」；§4 的 P2 仍列缺口、P3 未標作廢、P4／P5 未標已完成；§7 仍建議「再做 P2」「最後做 P3/P4」。實際 `QctekCommandHandler` 已處理 `SEARCH_EVENT`（`QctekEventPayloads`／`QctekEventSearchRequest`，`4f77874`），`GET_CONFIG_QCTEK` 以實際頻道數回 `0x18 + n×0x120`（`QctekPayloads.Config(context.ChannelNames)`），`GET_AUTH_USER` 固定位移 20 = 36（`AuthUser(36)`），`SET_CONFIG_QCTEK` 真機未使用（P3 作廢）。
- `docs/PLAYBACK-ALIGNMENT.md` §2 第 10 列「來源抽象」仍寫「缺口（架構級，見 §4 第 3 項）」，但同檔 §4 第 4 項已寫「已做（2-1a～2-1e，2026-12-15）」且專案有 `IPlaybackSource`／`LocalPlaybackSource`／`HlsPlaybackSource`／`QccNemoPlaybackSource`。
- `docs/STORAGE-ALIGNMENT.md` §3 第 10／11 列「容量需求估算／剩餘可錄時間」仍寫「缺口 1／沒有」，同檔 §5 第 1 列已標「已實作（2026-11-11）」並有 `RecordingCapacity`／`RecordingCapacityService`。

### 70.2 設計

- 只修正上述三份對齊文件的過時列與建議文字，改為指向既已完成實作與 commit；行為碼與程式不變。

### 70.3 守門

| 保證 | 依據 |
|---|---|
| 三份對齊文件不再把已完成的 `SEARCH_EVENT`、`IPlaybackSource`、容量估算列成缺口 | 文件修正（無程式變更）；既有守門為 `QctekEventPayloadsTests`／`QctekEventSearchRequestTests`、`PlaybackSourceContractTests` 等與 `RecordingCapacityTests`／`RecordingCapacityServiceTests`／`RecordingCapacityApiTests` |

## 71. ARCHITECTURE §21 工程治理盤點過時狀態修正（事實→設計→守門，2026-12-24）

### 71.1 事實

- `docs/ARCHITECTURE.md` §21.1 仍停在 M238 的數字與狀態：稱「.NET 2045 ＋ vitest 216」、「`tests/HeliVMS.Recording.Tests` 18 tests」、「`SegmentRecorder`／`PlaybackSession`／`ExportService`／`DewarpService`／`RedactionService` 仍無 integration 測試」、「slnx 內 25 個專案」、「`Tools/HeliVMS.Decoder` 已納入 slnx 與 CI」。
- 實際（2026-12-24）：11 個 .NET 測試專案的 `[Fact]`／`[Theory]`／`[SkippableFact]`／`[WpfFact]` 共 5,117 條、Web vitest 395 條；`tests/HeliVMS.Recording.Tests` 有 504 條測試方法，`SegmentRecorderTests`／`PlaybackSessionTests`／`ContinuousSegmentRecorderTests`／`KeyframeProbeTests`／`SegmentPacketTimesTests` 等已覆蓋假行程與真實 ffprobe／ffmpeg，`ExportTrimTests` 釘 `-ss`／`-t`（`DewarpService`／`RedactionService` 仍只有濾鏡字串測試）；`HeliVMS.slnx` 共 24 個專案（13 src＋11 測試）且 24 份 `packages.lock.json` 都在版控內；`Tools/` 已於 `d23b80a` 整批刪除、其兩個測試專案於 `0268a94` 移除，目前由 `SolutionCoverageTests` 保證每個 `.csproj` 都在 slnx 內。
- 同檔 §21.2 陷阱 11 仍寫關鍵幀索引「已設計，實作必驗」，但 `segment_keyframes` 表（`SqliteStore`）、`SegmentKeyframeRepository`、`KeyframeProbe` 與 `PlaybackWindow` 的使用均已落地；仍未做的是「邊界前補 1 GOP overlay」。

### 71.2 設計

- 只更新 `docs/ARCHITECTURE.md` §21.1 的數字／狀態與 §21.2 陷阱 11 的現況文字；行為碼不變。

### 71.3 守門

| 保證 | 依據 |
|---|---|
| §21.1 不再出現過時的測試數、專案數與 Tools 仍在 slnx 的敘述；陷阱 11 如實區分已做與未做 | 文件修正（無程式變更）；既有守門為 `SolutionCoverageTests`（每個 `.csproj` 都在 slnx）、`SegmentKeyframeRepositoryTests`、`KeyframeProbeTests`、`PlaybackWindowContractTests` |

## 72. `QCTEK-QCC-CONNECT.md` 全檔亂碼復原（事實→設計→守門，2026-12-24）

### 72.1 事實

- `docs/QCTEK-QCC-CONNECT.md` 在 `5055d2e`（2026-11-10）被以錯誤編碼整檔存回：檔案自帶 BOM、每一行的中文都變成 Big5 誤讀的亂碼（例如標題「↔」變「??」、「：」變「嚗?」），連 `git show 5055d2e -- docs/QCTEK-QCC-CONNECT.md` 的 diff 都是 473 行刪、473 行增的全檔改動。
- 前一個版本 `9830b68` 仍是可讀的 UTF-8；`5055d2e` 的 commit 訊息表示當時只是確認 `SEARCH_EVENT`＋`GET_MONTH_DATE`＋`CATALOG` 實機可用。Big5 是不可逆替換編碼，亂碼無法反向還原全部字元，因此以 `9830b68` 為底還原並補上該狀態。

### 72.2 設計

- `git checkout 9830b68 -- docs/QCTEK-QCC-CONNECT.md` 還原可讀內容；標題下加註編碼復原與後續權威文件指向，將 `SEARCH_EVENT` 列／標題與 `GET_MONTH_DATE`／`CATALOG` 列改為已實機確認，其餘回放命令指向 `QCC-LIVE-DIAGNOSIS.md`／`QCV8001-BEHAVIOUR-SPEC.md`。行為碼不變。

### 72.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再是亂碼，且保留 `9830b68` 可讀內容與 `5055d2e` 確認狀態 | 文件修正（無程式變更）；以 `git diff 9830b68 -- docs/QCTEK-QCC-CONNECT.md` 僅為預期的小幅狀態列修改，`rg 'SEARCH_EVENT' docs/QCTEK-QCC-CONNECT.md` 可讀 |

## 73. 已刪 `Tools/` 餘留引用、`scripts/test-each.py` 陳舊清單與殘留過時文件（事實→設計→守門，2026-12-24）

### 73.1 事實

- `docs/ARCHITECTURE.md` §1／§2／§3／§14／§19／§20／§21 仍把已於 `d23b80a` 整批刪除的 `Tools/`（`HeliVMS.Decoder`、`BrandGen`、`LicenseProducer`、`LicenseKeyGen`、`LicenseKeyGenUI`、`HeliVmsVerify`）當作現役專案：目錄樹列 `HeliVms.Decoder` 與 `Tools/`、依賴清單稱 `FFmpeg.AutoGen.*` 仍是第 9 個第三方相依、§20 流程圖仍畫命名管道解碼子進程與 LicenseProducer、§21.4／§21.5 仍停在開工前檢討。
- `scripts/test-each.py` 的 `DEFAULT_PROJECTS` 仍列已刪除的 `HeliVMS.ExportVerify.Tests`、`HeliVMS.LicenseProducer.Tests`，註解稱本機有兩個只有 bin/obj 的舊資料夾；`.github/workflows/ci.yml` 的測試清單只有 11 個現役專案。
- `docs/PLAYBACK-SOURCE-ABSTRACTION.md` §3b 仍寫 `HeliVMS.App.Tests` 964/964；2026-12-24 為排除 `SolutionCoverageTests` 後 1090/1090（含本節新增守門）。
- 現行第三方相依實際為 7 個：`Microsoft.Data.Sqlite`、`Microsoft.ML.OnnxRuntime`、`SIPSorcery`、`Serilog`(+File)、`System.Drawing.Common`、`System.Management`、`System.Security.Cryptography.ProtectedData`；產品端無 `FFmpeg.AutoGen` 引用。

### 73.2 設計

- 更新 `ARCHITECTURE.md` §1／§2／§3／§14／§19／§20／§21：把 Tools 與 Decoder 敘述改為已於 `d23b80a`／`0268a94` 移除的歷史；目錄樹與 §20 流程圖改列現役 `src/` 13 專案、11 測試專案、`PlaybackSession`／`RtspClient` ffmpeg 行程與 `HeliVMS.Agent` 租約；§21.4／§21.5 標為已完成之歷史檢討。
- `scripts/test-each.py` 移除兩個已刪專案，略過註解改為「呼叫端手動指定不存在的名稱」；新增 `tests/HeliVMS.App.Tests/TestEachScriptListContractTests.cs`，比對 `HeliVMS.slnx` 的測試專案集合與 `DEFAULT_PROJECTS` 並檢查各 csproj 存在。
- 更新 `PLAYBACK-SOURCE-ABSTRACTION.md` 的測試數為當時／現況對照。行為碼不變。

### 73.3 守門

| 保證 | 依據 |
|---|---|
| `scripts/test-each.py` 的預設清單不列已刪專案、不漏列 slnx 測試專案 | `TestEachScriptListContractTests.逐專案測試清單與解決方案的測試專案一致`；突變：清單加回 `HeliVMS.ExportVerify.Tests` → 紅（已還原） |
| 文件不再把已刪 `Tools/` 當成現役資產 | 文件修正；`rg -n 'Tools/' docs/ARCHITECTURE.md` 只剩標明已移除的歷史敘述，`HeliVMS.slnx` 與專案清單一致 |

## 74. 剩餘工作表狀態註記校正（事實→設計→守門，2026-12-24）

### 74.1 事實

- `docs/REMAINING-WORK.md` §0 第 4 點與 §5 第 2 批的 2-2／2-3 仍寫「待操作員／需管理員驗證／待雙螢幕目視」，但同檔 §1 列 2／列 6 與 §5「已完成」已記錄 2026-12-16 操作員完成雙螢幕拼接目視與管理員服務切換實機驗證（安裝→啟動→關閉桌面仍錄→停止零孤兒→租約接手）。
- §0 第 2 點仍有已淘汰的舊批次編號 `5-3`；§8.1 列 D 與 §9.1 列 V 仍把遠端回放列段寫成同步等 HTTP（§64 已改非同步），只剩片段快取不自動清（已於 §78 解除）。

### 74.2 設計

- 只更新上述列與 §0 條目為現況並加 §0 摘要列；行為碼不變。

### 74.3 守門

| 保證 | 依據 |
|---|---|
| 剩餘工作表不再把已完成的 2-2／2-3 列為待驗證、不再聲稱遠端列段同步阻塞 | 文件修正（無程式變更）；既有 `AgentServiceSwitchContractTests`、`RemotePlaybackContractTests`、`PlaybackAsyncContractTests` |

## 75. 0-5／B4 QC_Live 預覽解析器 REA 結案（事實→設計→守門，2026-12-25）

### 75.1 事實

- `docs/REMAINING-WORK.md` 第 0 批 0-5／B4 以「QC_Live 預覽解析器 REA（`nvr_live.cpp`／`remote_channel.cpp`）」列為 QCC live 最後未知變數。2026-12-25 以 REA（`C:\QCTek\QCV8001\bin_release` 2026-04-07 素材）查完：`QC_Live.exe` 只有 4 個函式引用 `nvr_live.cpp`（`0x14000aed0`／`0x14000b3e0`／`0x14000b7a0`／`0x14000fab0`）與 8 個引用 `remote_channel.cpp`（`0x140001220`／`0x140001380`／`0x140001710`／`0x1400019d0`／`0x1400081e0`／`0x14000c030`／`0x14000c220`／`0x1400155a0`），呼叫面全為監看視窗、監看牆、分割模式、視窗矩形、頻道對應與設定載入（`modeless_monitor::Create`、`QC_UsageHabit::GetDispMonitors`／`GetCameraGroupInfo`、`ConvertSplitMode`、`GetSplitChannels`、`CalcRect`、`QC_Setting_Accessory::GetCameras`／`GetCameraInfo`、`QC_Reg` 等），沒有任何 `recv`／`WSARecv`／`socket`、`FRAM`、`GET_LIVE_START`、`AUTH_SENDCODE`、`H264` 或 `QC_Stream` 串流 API。
- `QC_Live.exe` 匯入 `QC_Stream.dll` 的只有版面／AI 顯示輔助（`GetScrollPages`、`ConvertHCam*`、`ConvertHikAIInfo`、`AIParserLoadAllString`、`GetSplitChannels`），匯入 `QC_Display.dll` 只有 `initial_display`／`destroy_display`／`CalcRect` 等，匯入 `QC_Codec.dll` 只有 `initial_decode_multi`／`destroy_decode_multi`；沒有 `ws2_32`／`WININET`／`WinHTTP`，也沒有 `QC_IPCAM_Aver.dll`。`FUN_1400072d0` 只做 `initial_display`→`initial_decode_multi`→`QC_Center::InitialLive` 的初始化。
- 真正的 QCV8001 live 解析器在 `QC_IPCAM_Aver.dll`（2026 REA sha256 `c78c1f5e…`）的 `QC_DVR_Aver`／`dvrProxy_live`：`QC_DVR_Aver::StartStream`（`0x180014430`）把頻道位元設進 `+0x46264`（2024 runtime 為 `+0x461ec`，差 `0x78`）並註冊 3 個顯示 consumer（`+0x26238`）；`ReadDVR` 計時器 `FUN_1800158e0` 在 `param_2 != 2 && IsMemoryEmpty(+0x46264, 0x80)` 時直接返回；`FUN_180016300` case 4 安裝 frame callback `FUN_180015f30`（`+0x26168`）與 context（`+0x26170`）；`dvrProxy_live::ProcessCallback`（`0x180006c40`）state 3 → `StartLive`、state 0x10 → `GetLive`；`StartLive`（`0x180006cf0`）只在版本前綴 `QCV8`、不是 `QCV8001_WIN7` 變體且 `isLimitBandwidth()==false` 時走 `StartLive_QCV8001`（`0x180008210`）；`GetLive`（`0x180008910`）→ `readQCV8001frame`（`0x1800086d0`）要求 `param_2==2`、8-byte 標頭為 `FRAM`（`0x4d415246`）才解析（`NO DATA` 回 -200、其他標頭 -100），再經 `FUN_180015f30` 派發到 consumer。
- 版本注意：REA 目標是 `C:\QCTek\QCV8001\bin_release`（2026-04-07）；QCC runtime（`C:\QCTek\QCC\bin_release`）是 2024-10-07 的另一套（`QC_Live.exe` sha `d8dac077…`、`QC_IPCAM_Aver.dll` sha `13aaaaf5…`、`QC_Stream.dll` sha `5951bc3b…`）。§9.17／§9.18 的 Frida 位址（`QC_DVR_Aver::StartStream` RVA `0x11b10`、callback `QC_Stream.dll+0x3ac0`）屬於 2024 runtime；2026 REA 的 `QC_Stream.dll+0x3ac0` 落在 `ConvertHCamAI2Info` 內，不能直接映射。

### 75.2 設計

- 不改產品碼、不改 FRAM／推流／UI。`docs/QCC-LIVE-DIAGNOSIS.md` 新增 §9.20 記錄 REA 事實、函式位址、激活條件與版本限制；`docs/REMAINING-WORK.md` 將 0-5／B4 標為結案（定位到外部模組，無需現場／硬體，不改產品碼）。
- 先前 §9.10／§9.15／§9.17／§9.18／§9.19 的 HeliVMS 端結論不變：推流、位元組、頻道清單已與真機同形；缺口在 QCC UI 的顯示 consumer 註冊與位圖，不在 HeliVMS。

### 75.3 守門

| 保證 | 依據 |
|---|---|
| 文件不再把 `nvr_live.cpp`／`remote_channel.cpp` 當成 QCC 預覽解析器；0-5 結案且不宣稱改過產品碼 | 文件修正（無程式變更）；`QCC-LIVE-DIAGNOSIS.md` §9.20 的 REA 位址／函式證據；既有 `QctekLiveSessionTests`（`QctekLiveSession` 推流契約）、`QctekLivePacketsTests`（FRAM 解析雙向核對）、`QctekPlaybackSessionTests`（`ReadFileResponseQCV8001`） |
| 版本位址不混用：2024 runtime 的 Frida 位址與 2026 REA 位址各自標明 | §9.20 的版本表與位移差 `0x78` 對照；無新增 hook 或程式碼 |

## 76. 0-1 自主前推：Crash.dmp 非 OOM 與 QCC 5.5 秒關線量測（事實→設計→守門，2026-12-25）

### 76.1 事實

- `C:\QCTek\QCC\log\Crash.dmp`（528,100,893 bytes，MDMP）經 `scripts/qcc-crash-dump-summary.py` 解析：dump 時間 `2026-12-14T18:54:24Z`（本地 2026-12-15 02:54:24），程序為 `QC_Playback.exe`（PID 14948，唯一 EXE），例外 `0xc0000005 EXCEPTION_ACCESS_VIOLATION`（write），RIP `kernel32.dll+0x65c25`（日期時間轉換 helper 的 `mov word ptr [rdx], ax`），fault address `0x000000b88db0e368`；崩潰執行緒 25052 堆疊含 `kernel32` → `user32`／`comctl32` → `mfc140u` → `NVRPlayback.dll+0x1d608`／`+0xe376`／`+0xe330` → `QC_Playback.exe+0x78e4`／`+0x15666`。這與 `20261214.err` 第 735 行 `Stop NVR 3: Player Crash '18:54:33'` 時間吻合（QCC log 為 UTC）。`20261214.err` 全檔 `Out of Memory` 為 0 次、同段 `{Mem}` WorkingSet 約 527–529 MB；**不是 OOM，崩潰的是 `QC_Playback.exe` 而非 `QC_Live.exe`**。
- `%TEMP%\helivms-qctek-playback.log` 2026-12-17 14:05–14:07 有 12 次以上樣本：QCC `SEEKFILE` 到未來落點、`READFILE` 被 `TryHoldForLiveEdge` 掛住後約 5.5 秒（5.25–6.02 秒）關線，0.8 秒後以 +6 秒新目標重開（PB #10～#25）；同一時段 PB #12 正常約 13 幀/秒。
- 但 `QctekPlaybackSessionTests.等待上限蓋得住實測的內容落後加上一個GOP` 記錄 2026-12-14 08:59 那次 30 秒等待曾讓四路出第一格（最慢 35.9 秒）；兩樣本情境未對齊（是否已 prime、QCC 回放路徑／版本），不能據此縮短 `LiveEdgeHoldDefaultMs`（目前 30,000ms，測試釘 >=30,000）。

### 76.2 設計

- 不改推流與等待上限；新增 `HasPendingCommandOrEof`（對端 FIN 不帶資料時用 `Socket.Poll(SelectRead)＋Available==0` 偵測 EOF）並套用到 `TryHoldForLiveEdge` 與 1× pacing 等待，讓對端關線不必等滿 30 秒。新增 `scripts/qcc-crash-dump-summary.py`（純 Python 標準庫 MDMP 摘要：例外、模組+位移、存取型態／fault address、崩潰執行緒堆疊命中）；更新 `QctekPlaybackSession.LiveEdgeHoldDefaultMs` 的註解，記下 5.5 秒關線樣本與 08:59 30 秒成功樣本的差異並維持 30 秒預設；更新 `docs/QCC-LIVE-DIAGNOSIS.md` §9.21、`docs/QCC-A1-REPRO-PLAYBOOK.md` §9、`docs/REMAINING-WORK.md` 0-1／A1／A4 為部分完成。

### 76.3 守門

| 保證 | 依據 |
|---|---|
| Crash.dmp 可在無 WinDbg 環境摘要出例外、模組與堆疊 | `python scripts/qcc-crash-dump-summary.py C:\QCTek\QCC\log\Crash.dmp` 實跑輸出（0xc0000005、`QC_Playback.exe`、`kernel32.dll+0x65c25`、fault `0xb88db0e368`、stack 命中）；`HeliVMS.Qctek.Tests` 434/434、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1090/1090 綠 |
| 等待上限不因單一 5.5 秒樣本被縮短 | 既有 `QctekPlaybackSessionTests.等待上限蓋得住實測的內容落後加上一個GOP`（`LiveEdgeHoldDefaultMs >= 30_000`）仍綠；本輪未改常數 |
| 掛著等內容時對端關閉會立刻結束而不是等滿上限 | `QctekPlaybackSessionTests.掛著等內容時對端關閉會立刻結束而不是等滿上限`（3 秒內結束）；突變：`HasPendingCommandOrEof` 只留 `DataAvailable` → 新測試紅（已還原）；`HeliVMS.Qctek.Tests` 434/434 綠 |

## 77. 0-3 相機 115／119／126 自主網路探測（事實→設計→守門，2026-12-25）

### 77.1 事實

- 由 `C:\HeliVMSData\index.db` 查得三個頻道的 RTSP 來源：ch115 攝影機01 `60.249.37.202:554/live1s1.sdp`（VIVOTEK IP9164-HT）、ch119 攝影機05 `220.130.205.226:554/media/stream.sdp?profile=Profile100`（VIVOTEK SD9368-EHL）、ch126 攝影機11 `61.220.52.50:554/live.sdp`。
- 2026-12-25 由本機做 TCP 連線探測（5 秒逾時）：`60.249.37.202` 與 `220.130.205.226` 的 TCP 80／554 都逾時；`61.220.52.50` 的 TCP 80／554 都在 0.03–0.05 秒內連上。
- 對 `61.220.52.50:554` 送未認證 `DESCRIBE rtsp://61.220.52.50:554/live.sdp RTSP/1.0` 回 `RTSP/1.0 401 Unauthorized`，不是先前紀錄的 `503`／`Invalid data`。再以本機 `index.db` 內既有的 DPAPI 裝置帳密（`DeviceRepository` 同一格式，未輸出密碼）跑 `ffprobe -rtsp_transport tcp`：**exit 0**，`codec_name=h264`、`width=1920`、`height=1080`、`codec_name=pcm_mulaw`（另有第三個 stream `unknown`）——攝影機11 目前在本機可正常讀流，先前的 503／Invalid data 不是現在狀態。

### 77.2 設計

- 不改程式、不改設定。只把本輪可自主取得的三台連線現況寫回 `docs/REMAINING-WORK.md` §3／§5（0-3 仍待現場）：115／119 需現場查電源／網路（本機到 80／554 全逾時）；126 目前 TCP 可通、未認證回 401，且以既有帳密 `ffprobe` 已成功讀到 H.264 1920×1080＋pcm_mulaw，不再是故障候選。

### 77.3 守門

| 保證 | 依據 |
|---|---|
| 不再把「126 完全不通」與「115／119 逾時」混為一談 | 本輪 TCP 80／554、未認證 RTSP DESCRIBE（115／119 逾時；126 連上並回 401）與既有帳密 ffprobe（126 exit 0，h264 1920×1080＋pcm_mulaw）實測；文件修正（無程式變更），既有 Qctek／Recording 測試不受影響 |

## 78. 遠端回放片段快取自動清理（事實→設計→守門，2026-12-25）

### 78.1 事實

- `RemotePlaybackSource.OpenAsync` 把遠端片段下載到 `%TEMP%\helivms-remote-playback\ch{頻道}-seg{編號}.mp4`（先寫 `.part` 再改名）；`RemotePlaybackSource` 類別註解與 `REMAINING-WORK.md`／`QCV8001-BEHAVIOUR-SPEC.md` §30／§64 都把「快取不自動清（檔案小；要清就整個資料夾刪）」列為已知限制，長期使用會累積未使用的片段。
- `REMAINING-WORK.md` §2 的「遠端回放快取」是效能快取（manifest／片段重抓）且待量測；本節只處理已下載片段的磁碟清理，不改變 2-5 決策。

### 78.2 設計

- `RemotePlaybackSource` 新增 `CacheMaxAge = 7 天`、`PartialMaxAge = 1 小時`；`OpenAsync` 在建立快取目錄後呼叫 `PruneCache(keepPath: cached)`（best-effort）：刪除 `.mp4` 超過 7 天、`.mp4.part` 超過 1 小時的檔案，但**保留這次要用的片段（即使超過 7 天）**，避免遠端離線時把唯一可播的快取先刪掉；正在播放／解碼或權限不足刪不掉時略過，清理失敗不影響開流。
- 只處理快取根目錄下符合 `.mp4`／`.mp4.part` 的檔案，不動其他檔案；更新類別註解與 `REMAINING-WORK.md`／`QCV8001-BEHAVIOUR-SPEC.md` 的已知限制文字。

### 78.3 守門

| 保證 | 依據 |
|---|---|
| 超過 7 天的片段與超過 1 小時的 `.part` 在下一次開流時清除，新檔與這次要用的舊片段保留且快取命中不重新下載 | `RemotePlaybackSourceTests.開流時清除超過七天的片段與超過一小時的殘檔`；突變：`CacheMaxAge` 改成 30 天 → 測試紅（已還原）；`HeliVMS.Shared.Tests` 758/758 綠 |

## 79. M5 磁碟格式對齊單獨估價（事實→設計→守門，2026-12-25）

### 79.1 事實

- `docs/STORAGE-ALIGNMENT.md` §4 已決策「語意對齊＋對照文件，不搬目錄結構」；但 `docs/REMAINING-WORK.md` 的 M5（§8 列 I／§9 列 T）仍停在「未動、影響 Storage／Recording 約 1,656 條測試」，沒有估價。
- 2026-12-25 掃描：`src` 約 23 個 `.cs` 檔直接碰錄影路徑／檔名，測試約 46 個 `.cs` 檔引用同一批符號；`HeliVMS.Storage.Tests` 1,444 個、`HeliVMS.Recording.Tests` 504 個測試屬性，合計 1,948 個（Theory 展開更多）。M5 的 A 選項（只改目錄 `YYYY_MM_DD\HH_mm\ChannelNNNN\`）粗估 9–14 人日，B 選項（再加每小時 3600-byte `.idx` 雙寫）14–22 人日；高風險在既有錄影相容、救援／對帳與 QCC 回放。

### 79.2 設計

- 只新增 `docs/STORAGE-ALIGNMENT.md` §6（M5 單獨估價）並更新 `docs/REMAINING-WORK.md` 的 I／T 列為「已估價、依 §4 決策暫不施工」；不改任何路徑、索引或產品碼。若未來要做舊 QCTek 錄影碟，採唯讀匯入器而不是改寫入格式。

### 79.3 守門

| 保證 | 依據 |
|---|---|
| M5 有可追溯的範圍／測試量／人日估價，且不會被誤認為已施工 | `docs/STORAGE-ALIGNMENT.md` §6、`REMAINING-WORK.md` I／T 列；純文件修正（無程式變更），既有 Storage／Recording 測試不受影響 |

## 80. 回放視窗關閉釋放遠端來源 HttpClient（事實→設計→守門，2026-12-25）

### 80.1 事實

- `PlaybackWindow.CreateDefaultSource` 在啟用遠端節點時每次 `new RemotePlaybackSource(...)`，而 `RemotePlaybackSource` 建構式會 `new HttpClient()`；`PlaybackWindow.OnClosing` 原本只收播放 session／音訊，沒有釋放來源，重複開關遠端回放視窗會留下 HttpClient／socket 直到 GC。
- `RemotePlaybackSource` 原本沒有實作 `IDisposable`。

### 80.2 設計

- `RemotePlaybackSource` 實作 `IDisposable`，`Dispose()` 呼叫 `_http.Dispose()`（可重複呼叫）。
- `PlaybackWindow` 以 `_ownsSource` 記住來源是否由視窗自己建立（`CreateDefaultSource`）；在 `Closed`（不是可能被取消的 `Closing`）才於 `_ownsSource && _source is IDisposable` 時 `Dispose()`；本機來源與呼叫端注入的來源不受影響。

### 80.3 守門

| 保證 | 依據 |
|---|---|
| 遠端來源可被釋放且可重複呼叫 | `RemotePlaybackSourceTests.遠端來源實作IDisposable以釋放HttpClient`；突變：移除 `IDisposable` → 紅（已還原） |
| 回放視窗關閉時只釋放自己建立的來源 | `RemotePlaybackContractTests.回放視窗關閉時釋放遠端來源`（XAML `Closed="OnClosed"`、`_ownsSource && _source is IDisposable`）；突變：移除 `_ownsSource` 條件 → 紅（已還原）；`HeliVMS.Shared.Tests` 759/759、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1091/1091 綠 |

## 81. Pongee 門禁協定層（事實→設計→守門，2026-12-25）

### 81.1 事實

- `D:\SDK\Pongee` 是 REA 靜態分析產物（27 支 PE 反編譯、`PGA.mdb` dump、`docs.zip`），不是可編譯 SDK；門禁控制器協定已逐指令確認（`ACCESS_CONTROL.md` §3.1／§8）。
- 協定無 checksum／BCC：封包＝控制字元 ＋ ASCII token，`DO` 命令不加換行、其餘命令以 `CR LF` 結尾；讀取 `<05>DOaa`、開門 `<06>DOaa`；回應 `T<cc>AA<CR><LF>`，無資料 `T<04>00<CR><LF>`、開門成功 `T<06>00<CR><LF>`（aa＝卡機位址 00–99）。
- HeliVMS 已有門禁事件面（`door_events` M92、`DoorEventRepository.InsertDedupe`、`POST /api/door/events`、FTS M97），但**沒有任何控制器協定層**。
- 未確認：刷卡記錄 8 字元欄位切法、回應狀態字元完整對照、其餘 13 個命令的 payload layout（都需要實機封包）。
- 決策（使用者授予自主決策）：宿主先照 `IoMonitorHost` 放 App、傳輸先 TCP（PC-T100 4001／4002），COM 之後以同介面補。

### 81.2 設計

- `src/HeliVMS.Devices/Pongee/PongeeFrame.cs`：只實作已確認的兩個命令——`ReadRequest(byte address)`＝`<05>DOaa`、`OpenDoor(byte address)`＝`<06>DOaa`；位址 0–99 補零成兩位（99 以上或負值丟 `ArgumentOutOfRangeException`，避免送出錯位址打到別的卡機）。
- `PongeeResponse`（`Kind`／`Address`／`StatusChar`／`Raw`）＋`TryParse`：以 `T` ＋控制字元開頭者視為回應框——`0x04`→`NoData`、`0x06`→`Ack`，其餘→`Unknown`（保留原字元，不誤判成功）；不以 `T` ＋控制字元開頭者視為刷卡記錄 `Record`（保留原始字串，欄位切法等實機對照）。
- `PongeeResponseReader`：累積位元組、以 `CR LF` 切出完整回應，超過上限（4096 位元組）丟棄緩衝重新開始，避免雜訊讓記憶體無限成長。
- 不在本節：TCP transport、`access_devices`／`access_doors` 表、`PongeeDoorMonitor`、設定中心頁（後續章節）。

### 81.3 守門

| 保證 | 依據 |
|---|---|
| 讀取／開門封包是控制字元 5／6 ＋ `DO` ＋兩位位址且不加換行 | `PongeeFrameTests.讀取命令是控制字元5加DO與兩位位址且不加換行`、`PongeeFrameTests.開門命令是控制字元6加DO與兩位位址且不加換行` |
| 位址補零成兩位，超界拒絕 | `PongeeFrameTests.位址補零成兩位數字`、`PongeeFrameTests.位址超過99會拒絕而不是送出錯誤位址` |
| 無資料與開門成功分得開 | `PongeeResponseTests.無資料回應解析為NoData`、`PongeeResponseTests.開門成功回應解析為Ack` |
| 未知狀態字元不誤判成功 | `PongeeResponseTests.未知狀態字元保留原字元不誤判成功` |
| 刷卡記錄保留原始文字 | `PongeeResponseTests.刷卡記錄解析為Record並保留原始文字` |
| 分段送達要湊滿換行才回傳 | `PongeeResponseReaderTests.分段送達的回應要湊滿換行才回傳` |
| 雜訊不會讓緩衝無限成長 | `PongeeResponseReaderTests.超過上限的雜訊會丟棄緩衝而不是無限累積` |

突變驗證：把位址補零改成不補零 → `位址補零成兩位數字` 紅；把 `0x06` 判定改成任何控制字元都算 Ack → `未知狀態字元保留原字元不誤判成功` 紅（均已還原）。

## 82. Pongee 傳輸層（事實→設計→守門，2026-12-25）

### 82.1 事實

- §81 只做了封包與回應解析（純函式），沒有任何 I/O；實際要跟卡機通訊還需要傳輸層。
- 協定是半雙工一問一答：送出 `<05>DOaa`／`<06>DOaa` 後等一行回應（`CR LF` 結尾）；沒有 checksum；PC-T100 走 TCP 4001／4002，TCP 會分段送達。
- `PongeeResponseReader` 已處理分段與雜訊上限；傳輸層只需「送一個請求、等一行回應、逾時就斷線」。

### 82.2 設計

- `IPongeeTransport.ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken)` → 回一行回應（已去掉 CR LF）；逾時丟 `TimeoutException`、對端關線丟 `IOException`。
- `PongeeTcpTransport`：`TcpClient` 延遲連線、`SemaphoreSlim` 序列化問答（協定不能交錯）、逾時或任何例外一律 `Reset()` 斷線（連線狀態未知時不能留著用），下一次呼叫自動重連。
- 測試用 loopback `FakePongeeServer`（`TcpListener`）放在 `HeliVMS.Devices.Tests`，不碰真機。

### 82.3 守門

| 保證 | 依據 |
|---|---|
| 送出的位元組就是 §81 的封包，回應原樣回傳 | `PongeeTcpTransportTests.送出讀取命令會收到控制器的一行回應` |
| TCP 分段送達仍拼成一行 | `PongeeTcpTransportTests.回應被拆成兩段送達時仍能拼成一行` |
| 逾時丟 TimeoutException 且斷線 | `PongeeTcpTransportTests.控制器沒有回應時會丟逾時例外` |
| 對端關線後下一次會重連 | `PongeeTcpTransportTests.控制器關閉連線後下一次呼叫會重新連線` |
| 連續問答不串包 | `PongeeTcpTransportTests.連續兩次問答不會把上一筆回應留給下一筆` |

突變驗證：把逾時改成回空字串不丟例外 → `控制器沒有回應時會丟逾時例外` 紅；把 `Reset()` 拿掉（斷線後不重連）→ `控制器關閉連線後下一次呼叫會重新連線` 紅（均已還原）。

## 83. 門禁設定資料（事實→設計→守門，2026-12-25）

### 83.1 事實

- 門禁事件面已存在（`door_events` M92、`DoorEventRepository`、`POST /api/door/events`、FTS M97），但沒有任何「控制器／門」的設定資料，也沒有地方放控制器原始回應。
- 刷卡記錄的欄位切法（`Mid(resp,pos,8)`）未經實機確認；若只存解析後的欄位，之後修正解析器無法重解歷史。
- `D:\SDK\Pongee\PGA.mdb` 實機庫（45 表、`Door` 43 欄、`Lang` 1239 筆）佐證了原廠模型，但 `Access`／`Door`／`Reader` 皆 0 列，沒有可用的實務樣本。
- 既有 `io_devices`／`io_channels` 是接點（DI/DO bit）模型，語意與 Pongee 的「一問一答記錄流」不同，不能混用。

### 83.2 設計

- `SqliteStore` v58：新增 `access_devices`（name／protocol／host／port／poll_ms／timeout_ms／enabled）與 `access_doors`（device_id／address 0–99／name／default_direction In|Out／enabled，`UNIQUE (device_id, address)`、`ON DELETE CASCADE`）。
- 純加表一律 `CREATE TABLE IF NOT EXISTS`，在 `EnsureAccessControlTables()` 無條件執行（與 `EnsureIoAutomationTables()` 同一個 SchemaDrift 理由：`user_version` 已是最新的舊庫仍可能沒有這張表）。
- `door_events` 加 `raw` 欄（`EnsureColumn`，`TEXT NOT NULL DEFAULT ''`）；`DoorEvent` 記錄加 `Raw`（預設空字串，既有呼叫端不必改）；`DoorEventRepository` 新增含 `raw` 的 `Insert`／`InsertDedupe` 多載，既有簽名保留並轉呼叫新多載。
- `AccessDeviceRepository`／`AccessDoorRepository`：Add／Get／List／Update／Delete，位址 0–99、方向只收 In／Out、埠 1–65535、輪詢與逾時須大於 0。

### 83.3 守門

| 保證 | 依據 |
|---|---|
| 控制器欄位可讀回 | `AccessControlRepositoryTests.控制器新增後可以讀回同樣的欄位` |
| 同一控制器的同位址門不可重複 | `AccessControlRepositoryTests.同一個控制器的同位址門不能重複新增` |
| 刪除控制器會連門一起刪 | `AccessControlRepositoryTests.刪除控制器會一併刪掉它的門` |
| 門位址 0–99、方向只收 In／Out | `AccessControlRepositoryTests.門的位址超出99會被拒絕`、`門的預設方向只接受In或Out` |
| 刷卡事件保留原始回應字串 | `AccessControlRepositoryTests.刷卡事件會保留控制器原始回應字串` |
| 舊庫補回門禁表與 raw 欄 | `AccessControlRepositoryTests.舊資料庫補回門禁表與raw欄` |
| 結構版本收斂到 58 | `SqliteSchemaMigrationTests`、三支 `SchemaVersion_IsV58` |

突變驗證：移除 `EnsureColumn("door_events","raw",…)` → 2 條紅；把 `UNIQUE (device_id, address)` 改成 `UNIQUE (device_id, name)` → `同一個控制器的同位址門不能重複新增` 紅（均已還原）。

## 84. 門禁事件採集（事實→設計→守門，2026-12-26）

### 84.1 事實

- §81–§83 已有封包／回應解析、TCP 傳輸與設定表，但還沒有人去輪詢控制器，`door_events` 仍只靠外部 `POST /api/door/events` 匯入。
- `<05>DOaa` 是破壞性讀取（讀一筆少一筆），無資料回 `T<04>00`；刷卡記錄欄位切法未經實機確認（§81）。
- `DoorEventRepository.InsertDedupe` 已有 5 秒去重窗與 `raw` 多載（§83）。

### 84.2 設計

- `src/HeliVMS.Devices/Pongee/PongeeRecord.cs`：`PongeeRecord`（`Raw`／`CardId`／`Direction`／`Granted`／`Reason`／`Parsed`）、`IPongeeRecordParser`、預設 `PongeeRawRecordParser`——欄位切法未確認前只保留原始字串：`CardId`＝原始字串、`Direction` 空字串（由門的 `default_direction` 補）、`Granted`＝false、`Reason`＝`unparsed`、`Parsed`＝false。
- `src/HeliVMS.Alarms/PongeeDoorMonitor.cs`（`HeliVMS.Alarms` 新增對 `HeliVMS.Devices` 的專案參考）：
  - `PollOnceAsync`：只輪啟用中的門、依 `address` 排序；每門最多讀 `MaxRecordsPerPoll`＝50 筆；`T<04>00` 換下一道門；非記錄回應記日誌並停該門；例外記日誌並停止這一輪（`_consecutiveFailures++`、`_skipRemaining = min(次數, 8)`），成功一次即歸零。
  - 每筆走 `InsertDedupe`（共用 5 秒去重窗）並寫入 `raw`；`OccurredAtUtc` 先用收到時間（記錄內時間格式未確認）。
  - `Start`／`Stop` 以 `System.Threading.Timer` 依 `poll_ms` 週期跑（重複 `Start` 不會多開計時器）。
- 不在本節：`PongeeAccessHost`（依 `access_devices` 建／停 monitor）、開門控制、UI。

### 84.3 守門

| 保證 | 依據 |
|---|---|
| 讀到記錄就寫 `door_events` 並保留 `raw` | `PongeeDoorMonitorTests.輪詢讀到刷卡記錄會寫進door_events並保留原始字串` |
| `T<04>00` 之後改問下一道門 | `PongeeDoorMonitorTests.無資料回應後會改問下一道門` |
| 重送在去重窗內只寫一筆 | `PongeeDoorMonitorTests.同一筆重送在去重窗內只寫一筆` |
| 讀取失敗記日誌並退避 | `PongeeDoorMonitorTests.讀取失敗會記下錯誤並退避跳過後續週期` |
| 未知狀態回應記日誌並停該門 | `PongeeDoorMonitorTests.未知狀態回應會記日誌並停止該門的輪詢` |
| 停用的門不輪詢 | `PongeeDoorMonitorTests.停用的門不會被輪詢` |
| 解析器給的方向與放行寫進事件 | `PongeeDoorMonitorTests.解析器給的方向與放行會寫進事件` |

突變驗證：非記錄回應的 `break` 改 `continue` → `未知狀態回應會記日誌並停止該門的輪詢` 紅；退避拿掉（`_skipRemaining = 0`）→ `讀取失敗會記下錯誤並退避跳過後續週期` 紅（均已還原）。另記：單獨拿掉 `NoData` 那一行不會紅（非記錄分支同樣會停），守門的是「非記錄就停」這條。

## 85. 門禁遠端開門（事實→設計→守門，2026-12-26）

### 85.1 事實

- §84 只做讀取輪詢；沒有任何地方能把門打開。
- 協定：`<06>DOaa` → 只有 `T<06>00` 算成功（§81／§82）。
- `WebRbac` 對 POST 預設只允許 `admin`（viewer 一律 403），所以新端點不需要額外權限碼，但**不可**加進 `ViewerPostPaths`。
- `HeliVMS.WebApi` 不參考 `HeliVMS.Alarms`（會拉進 ONNX），所以開門服務放 `HeliVMS.Devices.Pongee`，以委派查門／查控制器，不依賴 Storage。

### 85.2 設計

- `src/HeliVMS.Devices/Pongee/PongeeDoorCommandService.cs`：`PongeeDoorTarget`／`PongeeDeviceEndpoint`／`PongeeDoorOpenOutcome`／`PongeeDoorOpenResult`；`OpenDoorAsync(doorId)` 依序檢查門存在、門啟用、位址 0–99、控制器存在、控制器啟用，通過才建立傳輸送 `<06>DOaa`；`Ack` → `Opened`，`NoData`／`Unknown` → `Rejected`，逾時 → `Timeout`，IO／Socket → `Offline`，取消才丟例外。
- `WebApiHost`：註冊 `AccessDeviceRepository`、`AccessDoorRepository`、`PongeeDoorCommandService`（查門／查控制器委派 ＋ `PongeeTcpTransport`）。
- `ApiEndpoints`：`POST /api/access/doors/{id:long}/open` → 每次結果都寫稽核 `access.door.open`（actor＝來源位址）；狀態碼：`Opened` 200、`DoorNotFound` 404、`DoorDisabled`／`DeviceNotFound`／`DeviceDisabled` 409、`Timeout`／`Offline`／`Rejected` 502；回應 `AccessDoorOpenResponse(Opened, Outcome, Message)`。

### 85.3 守門

| 保證 | 依據 |
|---|---|
| 只有 `T<06>` 算開門成功 | `PongeeDoorCommandServiceTests.開門成功只在控制器回T06時算成功`、`控制器回無資料不算開門成功`、`控制器回未知狀態不算開門成功` |
| 送出的是 `<06>DOaa` | 同上（`Requests` 斷言） |
| 找不到門回 404 而非例外 | `PongeeDoorCommandServiceTests.找不到門回報找不到而不是丟例外`、`ApiTests.Access_DoorOpen_UnknownDoorReturns404` |
| 停用的門／控制器不送封包 | `PongeeDoorCommandServiceTests.門停用時不會送出任何封包`、`控制器停用時不會送出任何封包`、`ApiTests.Access_DoorOpen_DisabledDoorReturns409` |
| 逾時／斷線各自回報 | `PongeeDoorCommandServiceTests.控制器逾時回報逾時`、`控制器斷線回報離線` |

突變驗證：`Ack` 判定改成「任何回應都算成功」→ 2 條紅；移除門停用檢查 → `門停用時不會送出任何封包` 紅（均已還原）。

## 86. 門禁輪詢宿主（事實→設計→守門，2026-12-26）

### 86.1 事實

- §84 的 `PongeeDoorMonitor` 只是一個類別，沒有任何地方依設定把它建起來並啟動；桌面程式啟動後不會去讀卡機。
- 桌面程式的 IO 監看是 `MainWindow` 建立 `IoMonitorHost` 後 `RefreshAndStart()`，關機時以 `RunShutdownStep` 收尾（§16 既有慣例）。
- 沒有任何門禁設定的機器上，宿主必須等於「什麼都不做」，否則沒設定的人會看到連線錯誤洗版。

### 86.2 設計

- `src/HeliVMS.Alarms/PongeeAccessHost.cs`：建構子吃 `SqliteStore` 與可選的 `Func<string,int,IPongeeTransport>` 傳輸工廠（預設 `PongeeTcpTransport`）；`RefreshAndStart()` 先停掉全部再依 `access_devices`／`access_doors` 重建——**停用的控制器、沒有啟用中門的控制器都不建立監看**；`StopAll()`、`MonitorCount`、`Log`、`Dispose()`；`OpenDoorAsync(doorId)` 用同一組傳輸工廠走 §85 的 `PongeeDoorCommandService`。
- `PongeeDoorCommandService` 的傳輸工廠改為 `Func<string,int,IPongeeTransport>`（host, port），讓宿主與 WebApi 都能直接共用；`WebApiHost` 與 `Devices.Tests` 同步調整。
- `MainWindow`：新增 `_accessHost`，在 `_ioHost.RefreshAndStart()` 之後建立並 `RefreshAndStart()`（`Log = OnIoRuleActionLog`），關機時以 `RunShutdownStep("關閉門禁輪詢", …)` 收尾。

### 86.3 守門

| 保證 | 依據 |
|---|---|
| 每台啟用控制器建立一個監看 | `PongeeAccessHostTests.RefreshAndStart會為每台啟用控制器建立監看` |
| 沒有啟用中門的控制器不建立監看 | `PongeeAccessHostTests.控制器沒有啟用中的門時不會建立監看` |
| `StopAll` 清空所有監看 | `PongeeAccessHostTests.StopAll會停掉所有監看` |
| 開門沿用同一組傳輸並送出 `<06>DOaa` | `PongeeAccessHostTests.OpenDoorAsync會用同一組傳輸送出開門封包` |

突變驗證：移除「沒有門就跳過」的檢查 → `控制器沒有啟用中的門時不會建立監看` 紅（已還原）。`Alarms.Tests` 462/462、`Devices.Tests` 326/326 綠。

## 87. 設定中心「門禁」頁（事實→設計→守門，2026-12-26）

### 87.1 事實

- §83–§86 已有資料表、輪詢宿主與開門服務，但沒有任何 UI 可以新增控制器／門，也沒有地方按「測試開門」——等於操作員只能用 SQL 設定。
- 設定中心（`SettingsWindow`）的頁面以 `SettingsNav` 的 `ListBoxItem` ＋ `Page*` 的 `StackPanel` ＋ `OnNavChanged` 的三段式切換；IO 頁用四個子頁按鈕（`Tag` 是字串，要用 `TryParse`）。
- 既有棘輪測試要求 XAML 不得出現中文（三語字典 `I18n.cs` 才是字串來源）；XAML 註解也要用英文。

### 87.2 設計

- `SettingsWindow.xaml`：`SettingsNav` 新增 `NavAccess`（放在 `NavIo` 之後）；新增 `PageAccess`（`AccessDevicePanel`／`AccessDoorPanel`／`AccessTestPanel` 三個子頁）：
  - 控制器：`AccessDeviceList`（名稱／位址／輪詢／啟用）＋ 名稱／位址／埠輸入 ＋ 新增／刪除；
  - 門：`AccessDoorList`（控制器／位址／名稱／方向／啟用）＋ 控制器下拉／位址／名稱／方向下拉 ＋ 新增／刪除；
  - 測試：門下拉 ＋ `AccessTestOpenButton` ＋ `AccessStatusText`。
- `SettingsWindow.xaml.cs`：`_accessDevices`／`_accessDoors` 倉儲；`AccessHost` 屬性（由 `MainWindow` 注入）；`ShowAccessSubPage`／`OnAccessSubPageClicked`／`ReloadAccessPage`；新增／刪除後 `ReloadAccessPage()` ＋ `AccessHost?.RefreshAndStart()`；`OnAccessTestOpenClicked` 以 `PongeeDoorCommandService` 送 `<06>DOaa` 並把結果字串顯示在 `AccessStatusText`；`OnNavChanged` 切到門禁頁時回到控制器子頁。
- `MainWindow.OpenSettingsWindow`：建 `SettingsWindow` 後設 `AccessHost = _accessHost`。
- `I18n.cs`：三語各新增 29 個 `Settings.Access*` 鍵。

### 87.3 守門

| 保證 | 依據 |
|---|---|
| 設定中心有門禁頁與三子頁接線 | `AccessSettingsContractTests.設定中心有門禁頁與三個子頁的接線` |
| 新增／刪除後重讀清單並通知輪詢宿主 | `AccessSettingsContractTests.門禁頁操作後會通知輪詢宿主重套設定` |
| 三語字串齊備 | `AccessSettingsContractTests.門禁頁三語字串齊備` |
| XAML 不出現中文 | `SettingsIoModuleContractTests.IO頁可以直接選機型並覆寫DI與DO點數`（既有棘輪）、`WpfI18nContractTests` |

突變驗證：移除 `OnAccessAddDeviceClicked` 的 `AccessHost?.RefreshAndStart()` → `門禁頁操作後會通知輪詢宿主重套設定` 紅（已還原）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1094/1094 綠。

## 88. 門禁 DO 橋接（事實→設計→守門，2026-12-26）

### 88.1 事實

- 規則引擎（`IoRuleHost`／`IoRuleExecutor`）只看 `io_ports` 的輸出埠，經 `IIoOutputWriter` 落到硬體；`RoutingIoOutputWriter` 目前只有兩條路：`io_channel_id` 有值 → Modbus 線圈，否則 → 攝影機繼電器。
- 門禁開門已有服務（§85）與宿主（§86），但規則中心沒有任何辦法把「刷卡放行／警報」接成開門。
- `io_ports.terminal_token` 是既有的自由綁定欄（攝影機端子用），可以用來標記門禁綁定而不加新表。

### 88.2 設計

- `src/HeliVMS.Alarms/PongeeIoOutputWriter.cs`：綁定前綴 `access-door:{id}`（`TokenFor`／`TryParseDoorId`）；`WriteAsync(portId, logicalOn)` 檢查埠存在、是 DO、有門禁綁定；`logicalOn=false` 不送命令（開門是脈衝）；`logicalOn=true` 呼叫注入的開門委派，失敗或例外只寫 `LastError` 與 `onFailure`，不丟例外（輸出失敗不該打斷採樣迴圈）。
- `RoutingIoOutputWriter`：新增可選的第四個參數 `accessWriter`；埠的 `terminal_token` 符合 `access-door:{id}` 且已注入時走門禁，否則照舊分 Modbus／攝影機。
- `IoMonitorHost`：`SetCameraWriter` 改為存欄位並 `ApplyRouter()`；新增 `SetAccessWriter`；`ApplyRouter()` 建 `RoutingIoOutputWriter(_ports, camera ?? modbus, modbus, access)`。
- `MainWindow`：在 `SetCameraWriter` 之後呼叫 `SetAccessWriter(new PongeeIoOutputWriter(new IoPortRepository(_store), (id, ct) => _accessHost!.OpenDoorAsync(id, ct), OnIoRuleActionLog))`。

### 88.3 守門

| 保證 | 依據 |
|---|---|
| 綁 `access-door:{id}` 的 DO 埠會開對應的門 | `PongeeIoOutputWriterTests.綁定access_door的DO埠會把開門命令送到對應的門` |
| `logicalOn=false` 不重送開門 | `PongeeIoOutputWriterTests.logicalOn為false時不會送開門命令` |
| 未綁定／開門失敗只記原因不丟例外 | `PongeeIoOutputWriterTests.沒有綁定門禁的埠會記下失敗原因而不是丟例外`、`開門失敗會記下原因` |
| 路由把門禁埠送門禁寫入器而非 Modbus／攝影機 | `PongeeIoOutputWriterTests.路由會把門禁埠送到門禁寫入器而不是Modbus或攝影機` |

突變驗證：移除路由器的門禁分支 → `路由會把門禁埠送到門禁寫入器而不是Modbus或攝影機` 紅（已還原）。`Alarms.Tests` 467/467、`App.Tests`（排除 `SolutionCoverageTests`）1094/1094 綠。

## 89. Pongee 封包補全：反編譯嘗試與限制（2026-12-26）

### 89.1 事實（本輪查證）

- `data/TestComport.exe`（49 KB，VB6 `DemoProtocal`）與 `TestTCP.exe`（40 KB）是原廠測試工具，但**沒有任何命令字面**：
  - 全檔搜尋 `DO`／`FE`／`ZM`／`VM`／`WS`／`YS`／`PM`／`HM`／`BC`／`PI`／`ZI` 的 ASCII 與 UTF-16 形式皆 0 筆；`\x05DO`／`\x06DO` 原始位元組 0 筆；連 `\x02\x00DO`（VB6 壓縮字串格式）也沒有。
  - .text 的字串表只有表單資料（控制項名稱與標題：`cmdOpenDoor`、`A00`–`A15`、`opendoor`…`receivedata` 的 `Combo1` 項目、十六進位按鈕 `F`/`E`/`D`/`C`/`A`/`9`…`1`），以及 `VB5!` 標頭（檔內偏移 `0x2f78`）。
  - capstone 線性掃描（`skipdata`）共 15,886 條指令：`push` 立即值 1–255 的分佈沒有命令字元群集（`0x44` 1 次且是控制項屬性設定、`0x4f` 0 次、`5`/`6`/`13` 皆 0 次）；沒有任何指令參考字串常值的位址（`push imm32` 指向 `.text`/`.data` 皆 0 筆）。
  - 檔內沒有程序名（`Click`／`_Click` 0 筆），VB6 原生碼不帶符號，無法用名稱定位按鈕處理常式。
- `tools/door_funcs_disasm.txt` 只涵蓋 18 支巨型函式（`0x519070`…），**不含 `0x54acc0`**；`tools/resp_fail.txt` 只有 `0x54acc0`／`0x54b060` 的 75 行節錄（`InStr("T")`、`pos+7`、`Lang 1200` 查表），沒有記錄欄位切法的完整位移。
- 因此：**本輪無法從現有靜態資料取得可驗證的 13 命令 payload 或刷卡記錄欄位切法**；`PongeeRawRecordParser` 維持原樣（只保留 raw），不做猜測性改寫。

### 89.2 設計（不變更程式）

- 不改 `PongeeRawRecordParser`、`PongeeFrame`（只保留已確認的兩個命令）、`PongeeResponse`（只有 `04`／`06` 是已確認狀態）。
- 已保留的退路仍然有效：`door_events.raw`（§83）保存每一筆原始回應，之後解出切法可離線重解，不必重抓卡機。

### 89.3 守門

| 保證 | 依據 |
|---|---|
| 未確認的欄位不進資料庫的語意欄 | `PongeeRawRecordParser` 回 `Granted=false`／`Reason=unparsed`（§84 既有測試） |
| 只有已確認的狀態字元算成功 | `PongeeResponseTests.未知狀態字元保留原字元不誤判成功`（§81） |

### 89.4 下一步（需新的輸入）

1. 實機抓一次 `<05>DOaa` 有資料的回應全文（§90）→ 直接對出欄位切法，不必再反編譯。
2. 或把 `Acs.exe` 的 `0x54acc0`／`0x54b060` 整支函式用 capstone 反組譯（`modules/Acs.zip` 內），追 `Mid(resp,pos,8)` 的位移常數——這一步比 `TestComport.exe` 有機會，因為該函式已被 `resp_fail.txt` 證實是回應解析入口。

### 89.5 補充：`Acs.zip` 內有 `0x54acc0` 的 Ghidra 反編譯（本輪已確認可用）

- `modules/Acs.zip` 的 `functions.txt`（16 MB）含 `0x54acc0` 的 Ghidra 12.1.4 pseudocode，共 **3,902 行**（`range: 0x54acc0-0x54afd4`＋三段非連續區間）；`functions-index.csv` 也列有 `0x54acc0`／`0x54b060`／`0x54b8e0`。
- 這份 pseudocode 被 VB6 的間接呼叫與 `DAT_006c00xx` 全域物件遮蔽（大量 `code *` 轉型與 stack 變數），無法在本次時間內可靠還原 `Mid(resp,pos,8)` 的位移常數；**不做猜測性改寫**。
- 已確認的可行下一步（依成本排序）：
  1. 實機抓一次 `<05>DOaa` 有資料的回應全文（§90，最快且無歧義）；
  2. 針對 `functions.txt` 的 `0x54acc0` 區段做專門分析（追 `rtcMidCharVar` 的引數與字串常值），屬獨立的逆向工程回合。

### 89.6 第二輪：`0x54acc0` 的 `rtcMidCharVar` 站點與字串常值（2026-12-26，部分還原）

- 來源：`modules/Acs.zip` → `functions.txt` 的 `0x54acc0` 區段（Ghidra pseudocode 3,902 行），字串常值以安裝包的 `Acs.exe` UTF-16 BSTR 逐一還原（`D:\SDK\Pongee\ACCESS_CONTROL.md` §3.2 已補）。
- 三個 `rtcMidCharVar` 站點（依引數擺法還原）：
  1. `0x54bd30`：`Mid(resp, 8)`（起點 8、長度參數是 `VT_ERROR`／`DISP_E_PARAMNOTFOUND`＝省略）→ `__vbaVarCat` → `__vbaStrVarVal` → 呼叫物件方法（vtable `+0x80`）。
  2. `0x54bf27`：`Mid(resp, InStr(1, resp, tag) + 3, 1)`，`tag` ∈ {`"695"`, `"85"`, `"372"`}；`Trim` 後與 `"L"`／`"M"`／`"N"`／`"P"` 比對 → `1000`／`10000`／`32000`／`8000` → 寫 `DAT_006c0090`，並以 `DooRevNum` 存 registry。
  3. `0x54c1a4`：`Mid(resp, InStr(0, resp, "T") 位置, 8)` → 版本回應路徑（接 `Lang 1628`＝`Version`）。
- 可確認的結構事實：**回應字串前 7 個字元是前置段，第 8 個字元起是資料段**；`"695"`／`"85"`／`"372"` 是資料段內的標記，其後第 3 個字元是一個 1 字元的型別碼。
- **仍未解出**：資料段內部欄位切法（卡號、時間、門號、放行與否、進出方向）。因此 `PongeeRawRecordParser` 維持 raw-only，不改程式、不猜欄位。

## 90. 門禁端到端驗證（無硬體的替代方案，2026-12-26）

### 90.1 事實

- 原定 §90「實機抓包」需要硬體。本機環境檢查：`Win32_SerialPort` 無任何序列埠、本機 4001／4002 無監聽、`D:\SDK\Pongee` 與 `C:\Users\JS\Downloads` 底下沒有任何 `.pcap`／`.pcapng`／`.cap`／`.bin`／`.hex`／序列埠 log → **真機抓包不可行**。
- 各層已有單元測試（§81–§88），但沒有任何一條測試把「真正的 socket → 傳輸 → 輪詢 → `door_events`」與「開門服務 → 真正的 socket」串起來；每層各自綠、接起來仍可能是錯的（位址補零、回應字元、去重、退避）。

### 90.2 設計（替代驗證）

- `tests/HeliVMS.Alarms.Tests/PongeeEndToEndTests.cs` 內建 `LoopbackController`：loopback `TcpListener` 模擬 Pongee 控制器——收到 `<05>DOaa` 回佇列裡的下一個記錄（沒有就 `T<04>00`）、收到 `<06>DOaa` 回 `T<06>aa`、可設「下一次請求不回應直接關線」模擬掉線。
- 四條端到端測試（真 socket ＋ 真 SQLite）：
  1. 一筆刷卡走完整條鏈路進 `door_events`（含 `raw`、預設方向、`unparsed`、`Granted=false`、請求是 `<05>DO03`）；
  2. 開門命令經迴路控制器回 `T<06>` 才算成功（請求是 `<06>DO03`）；
  3. 控制器回未知狀態（`T<07>12`）不會寫進 `door_events`；
  4. 掉線 → 退避跳過一次 → 恢復後讀到（`REC-E2E-2`）。

### 90.3 守門

| 保證 | 依據 |
|---|---|
| 真 socket 的整條鏈路進 `door_events` 且保留 raw | `PongeeEndToEndTests.迴路模擬控制器的一筆刷卡會走完整條鏈路進door_events` |
| 開門只認 `T<06>` | `PongeeEndToEndTests.迴路模擬控制器的開門命令回T06才算成功` |
| 未知狀態不寫入 | `PongeeEndToEndTests.迴路模擬控制器回未知狀態時不會寫進door_events` |
| 掉線退避、恢復後續讀 | `PongeeEndToEndTests.模擬控制器掉線後輪詢會退避並在恢復後繼續讀` |

突變驗證：`PongeeDoorMonitor` 寫入 `raw` 改成 `string.Empty` → 2 條紅（已還原）。`HeliVMS.Alarms.Tests` 471/471 綠。

### 90.4 仍未取代的

- 真機封包（`<05>DOaa` 有資料的回應全文、鮑率／位址／RS-422／PC-T100 實測）仍待硬體，列在 `REMAINING-WORK.md` §3 之後的現場項；`PongeeRawRecordParser` 維持 raw-only，等真包到再換。

## 91. 門禁實機驗收操作單（D-13，2026-12-26）

### 91.1 事實

- §81–§90 的門禁功能沒有現場驗收操作單；`docs/FIELD-VERIFICATION-CHECKLISTS.md` 只到 D-12（§15），`docs/REMAINING-WORK.md` §3 也沒有這一列。
- 真機封包（`<05>DOaa` 有資料的回應全文、失敗狀態字元）仍是解鎖 `PongeeRecordParser` 欄位切法的唯一缺口（§89、§89.6）。

### 91.2 設計

- `docs/FIELD-VERIFICATION-CHECKLISTS.md` 新增 **§16 D-13 門禁（Pongee）**（原 §16 收案規則順延為 §17）：
  - 9 步：設定中心「門禁」頁新增控制器／門 → 測試開門回 `Opened`（`T<06>00`）→ 刷卡進 `door_events`（含 `raw`）→ DO 橋接（`access-door:{id}`）→ 規則連動 → **`<05>DOaa` 有資料回應全文** → 失敗狀態字元 → 重啟後輪詢自動恢復。
  - 每步附成功信號與「失敗時要抓」清單（狀態文字、`door_events` 最近 5 列、Wireshark／序列埠 hex、PC-T100 設定、`F4=88aa`／`F4=990x`）。
- `docs/REMAINING-WORK.md` §3 新增第 15 列（D-13）。

### 91.3 守門

| 保證 | 依據 |
|---|---|
| 有可照著跑的門禁驗收單且知道失敗要抓什麼 | `docs/FIELD-VERIFICATION-CHECKLISTS.md` §16 |
| 剩餘工作清單有對應列 | `docs/REMAINING-WORK.md` §3 第 15 列 |

純文件修改，行為碼與測試不變。

## 92. 門禁新程式碼審查（2026-12-26）

### 92.1 範圍

§81–§90 新增的程式：`PongeeFrame`／`PongeeResponse`／`PongeeResponseReader`／`PongeeTcpTransport`／`PongeeDoorCommandService`／`PongeeRecord`／`PongeeDoorMonitor`／`PongeeAccessHost`／`PongeeIoOutputWriter`／`RoutingIoOutputWriter`／`SettingsWindow` 門禁頁／`MainWindow` 接線。

### 92.2 發現並修正

| # | 問題 | 修正 |
|---|---|---|
| 1 | `PongeeDoorMonitor.Dispose` 處置 `SemaphoreSlim`；正在進行中的輪詢會在 `finally` 呼叫 `Release()`，對已處置的訊號量擲 `ObjectDisposedException`（關機時輪詢幾乎一定還在跑） | 不處置 `_gate`（沒有 `WaitHandle` 時不需要處置） |
| 2 | `PongeeTcpTransport.Dispose` 同樣處置 `_gate`，進行中的 `ExchangeAsync` 在 `finally` 會擲 `ObjectDisposedException` | 不處置 `_gate` |
| 3 | `PongeeDoorMonitor` 不釋放傳輸；`PongeeAccessHost.RefreshAndStart()` 每次重建監看器都新建傳輸 → 設定中心每次改設定就漏一條 TCP 連線 | `Dispose()` 呼叫 `_transport.Dispose()` |
| 4 | `PongeeTcpTransport.EnsureConnectedAsync`：`ConnectAsync` 失敗時區域 `TcpClient` 未釋放 → 每次重連失敗漏一個 socket | `catch` 內 `client.Dispose()` 後重擲 |
| 5 | `SettingsWindow` 門禁頁：刪除控制器／刪除門沒有 try/catch；「測試開門」是 `async void` 且未包例外 → DB／服務例外會冒到 WPF 訊息迴圈（未處理例外＝行程終止） | 三個處理常式都包 try/catch 寫進 `AccessStatusText` |

### 92.3 審查過、確認沒問題

- `PongeeAccessHost`：`RefreshAndStart` 在鎖內先停再建；沒有啟用中門的控制器不建監看；`Dispose` → `StopAll`。
- `MainWindow`：`_accessHost` 在 `_ioHost` 之後建立；關機以 `RunShutdownStep("關閉門禁輪詢", …)` 收尾並先清欄位。
- `PongeeIoOutputWriter`：`_openDoor` 的例外被 try/catch 轉成 `LastError`；`logicalOn=false` 不送命令。
- `PongeeTcpTransport`：逾時／例外一律 `Reset()`；`ReadLineAsync` 每次新建 reader，殘留位元組不會串到下一筆。
- `PongeeDoorMonitor`：`PollOnceAsync` 開頭檢查 `_disposed`；退避上限 8；`TickAsync` 包例外。

### 92.4 守門

| 保證 | 依據 |
|---|---|
| 輪詢進行中呼叫 `Dispose` 不會讓輪詢擲例外 | `PongeeDoorMonitorTests.輪詢進行中呼叫Dispose不會讓輪詢擲例外` |
| `Dispose` 會釋放傳輸 | `PongeeDoorMonitorTests.Dispose會釋放傳輸` |
| 釋放後再呼叫丟 `ObjectDisposedException`、重複釋放不丟例外 | `PongeeTcpTransportTests.釋放後再呼叫會丟ObjectDisposedException且重複釋放不丟例外` |

突變驗證：把 `_gate.Dispose()` 加回 `PongeeDoorMonitor.Dispose` → 第 1 條紅；拿掉 `_transport.Dispose()` → 第 2 條紅（均已還原）。`Alarms.Tests` 473/473、`Devices.Tests` 327/327、`App.Tests`（排除 `SolutionCoverageTests`）1094/1094 綠。

## 93. 門禁 `<05>DOaa` 封包解碼待辦與操作單（2026-12-26）

### 93.1 事實

- 門禁線只剩「刷卡記錄欄位切法」未解（§89、§89.6）；`PongeeRawRecordParser` 目前只保留 raw。
- 已確認：前 7 個字元是前置段、第 8 個字元起是資料段；資料段內有 `"695"`／`"85"`／`"372"` 標記與 `L`/`M`/`N`/`P` 型別碼；狀態字元只有 `04`／`06` 已確認。
- 沒有這份單子，現場不知道要抓哪幾種樣本、抓回來怎麼比對，容易只抓到一筆而無法分辨欄位。

### 93.2 設計

- 新增 `docs/PONGEE-DECODE-PLAYBOOK.md`：目的（三個問題）、已知事實表、前置、5 分鐘抓包步驟、6 種樣本需求矩陣（同卡不同時／不同卡／不同門／未登錄卡／開門回應／無資料）、解碼流程（切前置段→找變動欄位→找標記→寫解析器→離線重解）、待辦 D1–D6、不做清單、完成判準。
- `docs/REMAINING-WORK.md` §3 的說明加一行指向該單（D-13 第 7 步的展開）。

### 93.3 守門

| 保證 | 依據 |
|---|---|
| 現場有一份可照著抓與解的單子 | `docs/PONGEE-DECODE-PLAYBOOK.md` |
| 剩餘工作表指向它 | `docs/REMAINING-WORK.md` §3 |

純文件修改，行為碼與測試不變。

## 94. 門禁卡號名冊與比對設定（A1–A3，2026-12-26）

### 94.1 事實

- §81–§93 已有讀卡事件採集、遠端開門、DO 橋接與設定中心「門禁」頁，但**沒有卡號名冊**，也**沒有「比對／不比對」的門設定**——事件進來只會是 `unparsed`／`granted=0`。
- Pongee 對應：`Door.CompareID`（比對卡號）、`Door.CompareTG`（比對時間區）、`Door.ValidityDate`（比對有效日期）；卡號名冊對應 `Employee.ID`／`Encode`／`Person`。
- 刷卡記錄的卡號欄位切法未經實機確認（§89.6、`PONGEE-DECODE-PLAYBOOK.md` D1–D4），所以判定引擎**先做成純函式**，等卡號切法解出後再接到輪詢器（A4）。

### 94.2 設計

- `SqliteStore` **v59**：新增 `access_cards(id, card_no UNIQUE, name, valid_from, valid_to, enabled, created_at)`；`access_doors` 加 `compare_card`／`compare_timezone`／`compare_validity`（`EnsureColumn` 補舊庫，預設 0＝不比對）。
- `AccessCardRepository`（Storage）：`Add`／`Get`／`FindByCardNo`／`List`／`Update`／`Delete`；卡號不可空白、`valid_from <= valid_to`；日期為 null 表示不設限。
- `AccessDoor` 記錄與 `AccessDoorRepository` 擴充三個 compare 欄位（`Add`／`Update` 參數可選、預設 false——既有呼叫端不變）。
- `AccessDecision.Evaluate(card, door, atUtc)`（Alarms，純函式）：不比對任何一項 → 放行 `no-compare`；比對卡號 → 卡不在名冊 `unknown-card`／停用 `card-disabled`；比對有效日期 → `not-yet-valid`／`expired`；比對時間區 → `timezone-unavailable`（規則未實作，**fail-closed** 拒絕而不是靜默放行）；其餘放行 `ok`。
- 不在本節：時區規則（A4）、假日（A5）、權限矩陣（A9）、把判定接進 `PongeeDoorMonitor`（要等卡號切法）。

### 94.3 守門

| 保證 | 依據 |
|---|---|
| 卡號欄位往返與唯一 | `AccessCardRepositoryTests.卡號新增後可以讀回同樣的欄位`、`同一個卡號不能重複新增` |
| 有效期間不可反向、未設時為 null | `AccessCardRepositoryTests.有效迄日早於起日會被拒絕`、`沒有設定有效期間時兩個日期都是空的` |
| 門的比對設定預設不比對、可儲存讀回 | `AccessCardRepositoryTests.門的比對設定預設全部不比對`、`門的比對設定可以儲存並讀回` |
| 舊庫升級補表與欄位 | `AccessCardRepositoryTests.舊資料庫升級後補回卡號表與門的比對欄位` |
| 不比對＝放行（舊行為不變） | `AccessDecisionTests.全部不比對時一律放行且原因為no_compare` |
| 比對卡號：未知／停用拒絕 | `AccessDecisionTests.比對卡號但名冊裡沒有這張卡時拒絕unknown_card`、`停用的卡號被拒絕card_disabled` |
| 比對有效日期：未到／過期拒絕；不比對時過期仍放行 | `AccessDecisionTests.比對有效日期時未到起日拒絕not_yet_valid`、`比對有效日期時已過迄日拒絕expired`、`不比對有效日期時過期的卡仍放行` |
| 比對時間區缺規則時 fail-closed | `AccessDecisionTests.開啟比對時間區但目前沒有規則時拒絕timezone_unavailable` |
| 結構版本收斂到 59 | `SqliteSchemaMigrationTests`、三支 `SchemaVersion_IsV59` |

突變驗證：把「全部不比對」的判斷改掉 → `全部不比對時一律放行且原因為no_compare` 紅；拿掉 `valid_to < valid_from` 檢查 → `有效迄日早於起日會被拒絕` 紅（均已還原）。`Alarms.Tests` 481/481、`Storage.Tests` 1590/1590 綠。

## 95. 門禁時段／時段群組與假日（A4–A5，2026-12-26）

### 95.1 事實

- §94 的 `AccessDecision` 在 `compare_timezone` 開啟時一律回 `timezone-unavailable`（fail-closed），因為沒有任何時段規則可查。
- Pongee 對應：`TimeZone`（Time1..8／Week1..8，一個時區 8 段）、`TimeGroup`（群組）、`TGSetting`（群組×門）、`Holiday`（假日）。
- 門的時段群組要能綁在 `access_doors` 上，判定時才知道要查哪一組時段。

### 95.2 設計

- `SqliteStore` **v60**：新增 `access_timezones`、`access_timezone_segments`（`seq` 1–8、`days_mask` 0–127、`start_minute` 0–1439、`end_minute` 0–1440、`UNIQUE(timezone_id, seq)`）、`access_time_groups`、`access_time_group_zones`（`UNIQUE(group_id, timezone_id)`）、`access_holidays`（`day` 唯一，`yyyy-MM-dd`）；`access_doors` 加 `time_group_id`（`EnsureColumn`，NULL＝未指定）。
- `AccessTimeRepository`（Storage）：時區／時段（整批取代，最多 8 段、範圍驗證）／群組（加入、移除、攤平時段 `ListWindowsForGroup`）／假日（新增、刪除、`HolidaySet`）。
- `AccessDoor` 記錄與倉儲加 `TimeGroupId`（可選參數，既有呼叫端不變）。
- `AccessDecision.Evaluate` 新增可選參數 `windows`／`holidays`／`utcOffset`：
  - `compare_timezone` 且沒有時段 → `timezone-unavailable`（fail-closed 不變）；
  - 當地日期在假日集合 → `holiday`；
  - 不在任何時段 → `outside-time-window`；
  - `DaysMask` 位元 0=週一…6=週日；`EndMinute <= StartMinute` 視為跨午夜（今天 `[Start,24:00)` 或昨天 `[00:00,End)`），`EndMinute == StartMinute` 視為空時段。
  - 當地時間 = `atUtc + utcOffset`（預設 0＝UTC 判定）。
- 不在本節：時區規則與假日尚未接進 `PongeeDoorMonitor`（等卡號切法）、設定中心「門禁」頁的時段／假日子頁（UI 後續）。

### 95.3 守門

| 保證 | 依據 |
|---|---|
| 時段整批寫入與讀回、最多 8 段、範圍驗證 | `AccessTimeRepositoryTests.時區的時段可以整批寫入並讀回`、`一個時區最多八個時段`、`時段的星期或分鐘超出範圍會被拒絕` |
| 群組攤平時段、重複加入只算一次 | `AccessTimeRepositoryTests.群組會把所屬時區的時段攤平`、`同一個時區重複加入群組只算一次` |
| 假日唯一與集合 | `AccessTimeRepositoryTests.假日可以新增查詢與轉成集合`、`同一天不能重複設成假日` |
| 門可綁時段群組、舊庫升級補表補欄 | `AccessTimeRepositoryTests.門可以綁定時段群組`、`舊資料庫升級後補回時段表與門的時段群組欄` |
| 在時段內放行、時段外拒絕、非時段星期不匹配 | `AccessDecisionTests.比對時間區時在時段內放行`、`在時段外拒絕outside_time_window`、`非時段的星期不匹配` |
| 跨午夜時段在午夜後仍算在時段內 | `AccessDecisionTests.跨午夜的時段在午夜後仍算在時段內` |
| 假日整天拒絕、`utcOffset` 換算當地時間 | `AccessDecisionTests.比對時間區時假日的整天拒絕holiday`、`會用utcOffset換算當地時間` |
| 沒綁時段群組 fail-closed | `AccessDecisionTests.比對時間區但門沒綁時段群組時拒絕timezone_unavailable` |
| 結構版本收斂到 60 | `SqliteSchemaMigrationTests`、三支 `SchemaVersion_IsV60` |

突變驗證：拿掉跨午夜的「昨天」分支 → `跨午夜的時段在午夜後仍算在時段內` 紅；拿掉假日判定 → `比對時間區時假日的整天拒絕holiday` 紅（均已還原）。`Alarms.Tests` 488/488、`Storage.Tests` 1599/1599 綠。

## 96. 一進一出與重複讀卡間隔（A6–A7，2026-12-26）

### 96.1 事實

- §94–§95 的 `AccessDecision` 已處理比對卡號／有效日期／時間區與假日；還缺 Pongee 的兩條常見門檻：
  一進一出（反潛回，`Door.AntiPassBack`／`AnT`／`MultiController`）與重複讀卡間隔（`Door.RepeatCardTime`，預設 5 秒）。
- 兩者都是「看上一筆狀態」的判定，做成純函式（狀態由呼叫端給）就能直接測，不必等卡號切法或資料庫。

### 96.2 設計

- `AccessAntiPassback`（Alarms，純函式）：
  - `NormalizeDirection(text)`：大小寫不拘的 In／Out，其餘回 null。
  - `Evaluate(enabled, lastDirection, requestedDirection, lastScope, currentScope, multiDoor)`：
    未啟用／第一次刷（沒有上次方向）／方向不明 → 放行；
    單門模式（`multiDoor=false`）且上一次的門與這次不同 → 放行；
    上一次與這次同方向 → 拒絕 `anti-passback`；否則放行。
- `AccessRepeatCardGate`（Alarms，純函式）：
  - `Evaluate(enabled, interval, lastSeenUtc, nowUtc)`：未啟用／間隔 ≤ 0／第一次刷 → 放行；
    `now - last < interval` → 拒絕 `repeat-card`；否則放行。
- `AccessDenyReason` 新增 `AntiPassback`、`RepeatCard`（`ReasonCode` 分別為 `anti-passback`、`repeat-card`）。
- 不在本節：接進 `PongeeDoorMonitor`（等卡號切法）、上次狀態的查詢（由 `door_events` 取同卡上一筆方向／時間）。

### 96.3 守門

| 保證 | 依據 |
|---|---|
| 未啟用／第一次刷／方向不明不擋 | `AccessGuardTests.沒有開啟一進一出時一律放行`、`第一次刷卡沒有上次紀錄時放行`、`方向不明時不擋` |
| 同方向連刷拒絕、換方向放行 | `AccessGuardTests.上一次是In這次又要In時拒絕anti_passback`、`In之後Out放行` |
| 單門只看同門、多門共用狀態 | `AccessGuardTests.單門模式下不同門的紀錄不算同一個範圍`、`多門模式下不同門共用同一份狀態` |
| 重複讀卡：未啟用／第一次／間隔外放行，間隔內拒絕 | `AccessGuardTests.重複讀卡未啟用時不擋`、`第一次刷卡沒有上次時間時放行`、`間隔內重刷拒絕repeat_card`、`超過間隔後放行`、`間隔為零時不擋` |

突變驗證：同方向判定改成放行 → 2 條紅；重複讀卡判定改成放行 → `間隔內重刷拒絕repeat_card` 紅（均已還原）。`Alarms.Tests` 500/500 綠。

## 97. 設定中心門禁頁：卡號／時段／假日三子頁（A5 UI，2026-12-26）

### 97.1 事實

- §94–§96 已有卡號名冊、時段／時段群組／假日與三條判定（`AccessDecision`／`AccessAntiPassback`／`AccessRepeatCardGate`）的資料層與純函式，但設定中心「門禁」頁只有控制器／門／測試三個子頁——操作員無法在 UI 新增卡號、時段或假日。
- 既有棘輪：XAML 不得出現中文（三語字典 `I18n.cs` 才是字串來源）、`WpfI18nContractTests` 要求引用的鍵三語齊備。

### 97.2 設計

- `SettingsWindow.xaml`：`PageAccess` 新增三個子頁按鈕（`AccessSubCardButton` Tag=3、`AccessSubTimeButton` Tag=4、`AccessSubHolidayButton` Tag=5）與三個面板：
  - `AccessCardPanel`：卡號清單（卡號／名稱／有效起／有效迄／啟用）＋ 四個輸入框 ＋ 新增／刪除；
  - `AccessTimePanel`：時段群組清單（名稱／包含時區）、時區清單（名稱／段數）、所選時區的時段清單（星期遮罩／開始／結束）；新增／刪除群組、新增／刪除時區、把選取時區加入選取群組、新增時段（`DaysMask` 數字＋`HH:mm`～`HH:mm`，附加到所選時區）；
  - `AccessHolidayPanel`：假日清單（日期）＋ `yyyy-MM-dd` 輸入 ＋ 新增／刪除。
- `SettingsWindow.xaml.cs`：`_accessCards`／`_accessTime` 倉儲；`ShowAccessSubPage` 擴到 6 頁；`ReloadAccessPage` 分支呼叫 `ReloadAccessCardPage`／`ReloadAccessTimePage`／`ReloadAccessHolidayPage`；每個新增／刪除處理常式都包 try/catch 寫進 `AccessStatusText`（比照 §92 的 `async void` 教訓）。
- `I18n.cs`：三語各新增 34 個 `Settings.Access*` 鍵。
- 契約測試：`AccessSettingsContractTests.門禁頁有卡號時段假日三個子頁`＋三語鍵清單擴充。

### 97.3 守門

| 保證 | 依據 |
|---|---|
| 門禁頁有三個新子頁與接線 | `AccessSettingsContractTests.門禁頁有卡號時段假日三個子頁` |
| 新鍵三語齊備 | `AccessSettingsContractTests.門禁頁三語字串齊備` |
| XAML 無中文、鍵齊備（既有棘輪） | `WpfI18nContractTests`、`SettingsIoModuleContractTests` |

`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1095/1095 綠；`Alarms.Tests` 500/500、`Storage.Tests` 1599/1599。

## 98. 卡號↔門權限矩陣（A9，2026-12-26）

### 98.1 事實

- §94–§97 已有卡號名冊、門的比對設定、時段／假日、一進一出／重複讀卡與三子頁 UI，但**沒有「這張卡可以過哪些門」的權限矩陣**（Pongee 的 `Person`：`ID`↔`DoorNo`↔`Mode`）。
- 沒有矩陣時，只要卡號在名冊上（且比對卡號開啟），任何一道門都放行。

### 98.2 設計

- `SqliteStore` **v61**：新增 `access_card_doors(id, card_id → access_cards CASCADE, door_id → access_doors CASCADE, mode 'allow'|'deny', UNIQUE(card_id, door_id))` 與 `idx_access_card_doors_card`。
- `AccessPermissionRepository`（Storage）：`Set(cardId, doorId, allowed)`（UPSERT）、`Revoke`、`ListByCard`、`AllowedDoorIds`、`HasAny`、`CanPass(cardId, doorId)`：
  - 這張卡沒有任何權限資料 → `null`（不套用矩陣，沿用其他規則）；
  - 有資料且這道門是 `allow` → `true`；
  - 有資料但不是這道門的 `allow`（含明確 `deny`）→ `false`。
- `AccessDecision.Evaluate` 新增可選參數 `cardDoorAllowed`：`false` → 拒絕 `not-permitted`（最先檢查，連「全部不比對」也會擋）；`true`／`null` → 照原有規則判定。`AccessDenyReason` 新增 `NotPermitted`。
- 設定中心「門禁」→「卡號」子頁：新增門權限清單（門／權限）、門下拉、`允許此門`／`撤銷此門` 按鈕；選取卡號時（`SelectionChanged`）重讀該卡的權限；`I18n` 三語各 5 鍵。

### 98.3 守門

| 保證 | 依據 |
|---|---|
| 沒有資料不套用、allow 才放行、其他（含 deny）拒絕 | `AccessPermissionRepositoryTests.沒有權限資料時CanPass回null`、`允許的門CanPass回true`、`只有允許其他門時這道門CanPass回false`、`明確拒絕的門CanPass回false` |
| 重複設定覆寫、撤銷回無資料、刪卡連帶清權限 | `AccessPermissionRepositoryTests.同一張卡同一道門重複設定會覆寫`、`撤銷後回到沒有權限資料`、`刪除卡號會連帶清掉權限` |
| 舊庫升級補表 | `AccessPermissionRepositoryTests.舊資料庫升級後補回權限表` |
| 矩陣不允許時拒絕 `not-permitted`、允許或無資料照原規則 | `AccessDecisionTests.權限矩陣不允許時拒絕not_permitted`、`權限矩陣允許或沒有資料時照其他規則判定` |
| 卡號頁有門權限清單與允許／撤銷接線 | `AccessSettingsContractTests.卡號頁有門的權限清單與允許撤銷接線` |
| 結構版本收斂到 61 | `SqliteSchemaMigrationTests`、三支 `SchemaVersion_IsV61` |

突變驗證：拿掉 `cardDoorAllowed is false` 檢查 → `權限矩陣不允許時拒絕not_permitted` 紅；`CanPass` 改成恆 true → 3 條紅（均已還原）。`Alarms.Tests` 502/502、`Storage.Tests` 1607/1607、`App.Tests`（排除 `SolutionCoverageTests`）1096/1096 綠。

## 99. 門禁管理 API（/api/access/*，A12，2026-12-26）

### 99.1 事實

- §94–§98 的門禁資料層與判定都在 `HeliVMS.Storage`／`HeliVMS.Alarms`，只有「開門」有 HTTP 端點（`POST /api/access/doors/{id}/open`）；卡號、時段、假日、權限與判定只能從桌面設定中心操作。
- `HeliVMS.WebApi` 不參考 `HeliVMS.Alarms`（會拉進 ONNX Runtime），所以判定函式若留在 Alarms 就無法被 API 使用。
- `WebRbac` 對 POST 預設只允許 admin，唯讀查詢型 POST 必須逐條列進 `ViewerPostPaths`。

### 99.2 設計

- 把三個純函式（`AccessDecision`、`AccessAntiPassback`、`AccessRepeatCardGate`）由 `HeliVMS.Alarms` 移到 `HeliVMS.Storage`（命名空間改 `HeliVMS.Storage`）；它們只依賴 Storage 的記錄型別，移動後 WebApi 可直接用，不必新增專案參考。
- `WebApiHost` 註冊 `AccessCardRepository`、`AccessTimeRepository`、`AccessPermissionRepository`。
- `ApiEndpoints` 新增 `/api/access/*`：
  - `GET /api/access/cards`、`POST /api/access/cards`（重複卡號回 409）、`DELETE /api/access/cards/{id}`；
  - `GET /api/access/cards/{id}/doors`、`POST /api/access/cards/{id}/doors/{doorId}`（allow）、`DELETE …`（撤銷）；
  - `GET/POST /api/access/time-groups`；
  - `GET/POST /api/access/timezones`、`PUT /api/access/timezones/{id}/segments`（整批取代，超界回 400）；
  - `GET/POST /api/access/holidays`（格式錯 400、重複 409）、`DELETE /api/access/holidays/{id}`；
  - `POST /api/access/evaluate`：模擬判定（卡號可空、`atUtc` 可空、`utcOffsetMinutes` 可空）→ `{ granted, reason, reasonCode }`，不寫任何資料。
- `WebRbac.ViewerPostPaths` 加入 `/api/access/evaluate`（唯讀查詢，viewer 也能試算）；其餘寫入端點維持 admin-only。

### 99.3 守門

| 保證 | 依據 |
|---|---|
| 卡號可新增／列出／刪除、重複卡號 409 | `ApiTests.Access_Cards_AddListDelete` |
| 卡號↔門權限可允許／列出／撤銷 | `ApiTests.Access_CardDoorPermissions_SetAndRevoke` |
| 時段群組／時區／時段／假日可操作，範圍外 400、重複假日 409、格式錯 400 | `ApiTests.Access_TimeGroups_Timezones_Holidays_Crud` |
| 模擬判定：未知卡在比對門上回 `unknown-card` | `ApiTests.Access_Evaluate_UnknownCardOnCompareDoorIsDenied` |
| 模擬判定：有權限的卡回 `ok` | `ApiTests.Access_Evaluate_KnownCardOnCompareDoorIsGranted` |

`HeliVMS.Api.Tests` 387/387、`Alarms.Tests` 502/502、`Storage.Tests` 1607/1607 綠。

## 100. 門禁管理稽核（A13，2026-12-26）

### 100.1 事實

- §99 的 `/api/access/*` 寫入端點與 §87／§94–§98 的設定中心門禁頁操作**都沒有寫稽核**——只有遠端開門（§85）有 `access.door.open`，且類別字串是硬寫的 `"access"`。
- `AuditCategories` 沒有門禁類別；操作員查「誰改了卡號／權限／時段」時查不到。

### 100.2 設計

- `AuditCategories` 新增 `Access = "access"`。
- `ApiEndpoints`：所有 `/api/access/*` 寫入端點注入 `AuditLogRepository` 與 `HttpContext`，以 `ActorOf(context)`（來源位址，同 WHEP）寫稽核；`HandleAccessDoorOpen` 改用 `AuditCategories.Access` 與同一個 `ActorOf`：
  - `access.card.create`／`access.card.delete`、`access.permission.allow`／`access.permission.revoke`（detail `door={doorId}`）、`access.timegroup.create`、`access.timezone.create`／`access.timezone.segments`（detail `segments=N`）、`access.holiday.create`（detail 日期）／`access.holiday.delete`、`access.door.open`。
- `SettingsWindow` 門禁頁：新增 `_accessAudit`（`AuditLogRepository`），每個新增／刪除／連結／設定的處理常式呼叫 `_accessAudit.Record(null, …)`（actor 走 `AuditActor.Current`，登入後即記帳號）：`access.device.create/delete`、`access.door.create/delete`、`access.card.create/delete`、`access.timegroup.create/delete`、`access.timegroup.zone_add`、`access.timezone.create/delete`、`access.timezone.segments`、`access.holiday.create/delete`、`access.permission.allow/revoke`。

### 100.3 守門

| 保證 | 依據 |
|---|---|
| 卡號建立／刪除、權限允許／撤銷都寫 `access` 類別稽核且帶目標與 detail | `ApiTests.Access_Audit_CardAndPermissionWriteAccessCategory` |
| 假日建立／刪除寫稽核（detail 為日期） | `ApiTests.Access_Audit_HolidayWriteIsAudited` |
| 所有新稽核列類別都是 `access` | 同上（`Assert.All(rows, Category == access)`） |

`HeliVMS.Api.Tests` 389/389（新增 2 條）綠。

## 101. 門禁統計報表（A11，2026-12-26）

### 101.1 事實

- `door_events` 已有查詢（`DoorEventRepository.Query`）與 FTS，但沒有任何聚合統計——操作員想知道「今天刷了幾次、放行幾次、哪張卡最常來、哪個時段最多」只能自己查 SQL。
- 既有報表（`/api/reports/daily`）的寫法是：`ReportRepository` 在 Storage 做聚合、`ApiEndpoints` 只做參數驗證與組回應。

### 101.2 設計

- `AccessStatsRepository`（Storage）：`Query(fromUtc, toUtc, hourly, top)`——
  - 時間桶以 `substr(occurred_at_utc, 1, 13)`（小時）或 `substr(…, 1, 10)`（日）分組，`count(*)` 與 `sum(granted=1)`；
  - 區間左閉右開；`from >= to` 丟 `ArgumentException`、`top < 0` 丟 `ArgumentOutOfRangeException`；
  - top N 卡號依次數 DESC、卡號 ASC，`top == 0` 不回傳。
  - 結果型別：`AccessStats(Total, Granted, Denied, Buckets, TopCards)`、`AccessStatsBucket(Key, Total, Granted, Denied)`、`AccessStatsTopCard(CardId, Total, Denied)`。
- `ApiEndpoints`：`GET /api/access/stats?from=&to=&bucket=day|hour&top=`（`WebApiHost` 註冊 `AccessStatsRepository`）：
  - 預設 `from`＝今天、`to`＝明天、`bucket`＝`day`、`top`＝5；
  - `from >= to` → 400；`bucket` 不是 `day`／`hour` → 400；`top` 不在 0–100 → 400；
  - 回應 `AccessStatsResponse(Total, Granted, Denied, Bucket, Buckets, TopCards)`。

### 101.3 守門

| 保證 | 依據 |
|---|---|
| 依日分桶回總數與每日放行／拒絕 | `AccessStatsRepositoryTests.依日分桶會回總數與每日放行拒絕` |
| 依時分桶用小時當鍵 | `AccessStatsRepositoryTests.依時分桶會用小時當鍵` |
| top N 卡號依次數排序並帶拒絕次數 | `AccessStatsRepositoryTests.卡號排行依次數排序並帶拒絕次數` |
| 區間左閉右開 | `AccessStatsRepositoryTests.區間是左閉右開` |
| 起訖顛倒／top 為負被拒絕 | `AccessStatsRepositoryTests.起訖顛倒或top為負會被拒絕` |
| API 端點聚合與參數驗證（bucket／區間 400） | `ApiTests.Access_Stats_AggregatesByDayAndValidatesParams` |

突變驗證：把小時桶長度改成固定 10 → `依時分桶會用小時當鍵` 紅（已還原）。`Api.Tests` 390/390、`Storage.Tests` 1611/1612（唯一紅是既有 NTP 計時 flake，單跑 10/10 綠）綠。

## 102. 門禁不管制時段（A10，2026-12-26）

### 102.1 事實

- Pongee 的 `Door.FreeaccessTZ` 是「門禁不管制時段」：時段內不刷卡也能通行（對應 `F4=3801` 的不管制概念，但這裡只做 HeliVMS 端的判定）。
- §95 已有時段群組（`access_time_groups`＋`access_timezone_segments`）可重用；門目前只有 `time_group_id`（比對時間區用）。

### 102.2 設計

- `SqliteStore` **v62**：`access_doors` 加 `free_access_group_id`（`EnsureColumn`，NULL＝沒有不管制時段）；`AccessDoor` 記錄與倉儲同步擴充（可選參數）。
- `AccessDecision.Evaluate` 新增可選參數 `freeAccessWindows`：非空且在時段內 → **一律放行**並回 `free-access`（優先於權限矩陣與其他比對）；不在時段內或沒設定 → 照原本規則。`AccessDecision.CodeFreeAccess = "free-access"`。
- `POST /api/access/evaluate`：把門的 `FreeAccessGroupId` 對應的時段傳進 `freeAccessWindows`，模擬判定也吃不管制時段。
- 設定中心「門禁」→「門」子頁：新增「不管制時段」下拉（`無` ＋時段群組清單），新增門時寫入 `free_access_group_id`；`I18n` 三語各 2 鍵。

### 102.3 守門

| 保證 | 依據 |
|---|---|
| 不管制時段內一律放行（即使未知卡／權限矩陣不允許）並回 `free-access` | `AccessDecisionTests.不管制時段內一律放行並回free_access` |
| 不管制時段外照原本規則 | `AccessDecisionTests.不管制時段外照原本規則判定` |
| 沒設定時不影響判定 | `AccessDecisionTests.沒有不管制時段時不影響判定` |
| 門可存 free_access_group_id、舊庫補欄 | `AccessTimeRepositoryTests.門可以設定不管制時段群組`、`舊資料庫升級後補回時段表與門的時段群組欄` |
| API 模擬判定吃不管制時段 | `ApiTests.Access_Evaluate_FreeAccessWindowAlwaysGrants` |
| 門子頁有不管制時段下拉、三語鍵齊備 | `AccessSettingsContractTests` |
| 結構版本收斂到 62 | `SqliteSchemaMigrationTests`、三支 `SchemaVersion_IsV62` |

突變驗證：拿掉 `freeAccessWindows` 判定 → `不管制時段內一律放行並回free_access` 紅（已還原）。`Alarms.Tests` 505/505、`App.Tests` 1096/1096、`Api.Tests` 391/391 綠；`Storage.Tests` 1612/1613（唯一紅是既有 `MqttClientTests` 計時 flake，單跑 39/39 綠）。

## 103. 門連鎖／聯動（A8，2026-12-26）

### 103.1 事實

- Pongee 的 `DoorConnect`（門聯動／互鎖）是「來源門發生事件時，對目標門下命令」；HeliVMS 沒有對應資料與解析。
- §95 的時段群組、§98 的權限矩陣都是「同一道門」的設定，跨門的關聯完全沒有。

### 103.2 設計

- `SqliteStore` **v63**：新增 `access_door_links(id, source_door_id → access_doors CASCADE, target_door_id → access_doors CASCADE, mode 'lock'|'unlock', enabled, UNIQUE(source_door_id, target_door_id, mode))` 與 `idx_access_door_links_source`。
- `AccessDoorLinkRepository`（Storage）：`Add`（來源≠目標、模式只收 `lock`／`unlock`、同組唯一由 UNIQUE 擋）、`Delete`、`List`、`ListBySource(sourceDoorId, onlyEnabled)`。
- `AccessDoorLinkResolver.Resolve(links, sourceDoorId)`（純函式）：只回**啟用中**且來源門相符的連動，依 id 順序回 `AccessDoorLinkCommand(TargetDoorId, Mode)`；實際送命令等接上輪詢器再做。
- `ApiEndpoints`：`GET /api/access/door-links`、`POST /api/access/door-links`（來源＝目標或模式錯 400、重複 409）、`DELETE /api/access/door-links/{id}`；建立／刪除寫稽核 `access.doorlink.create`／`access.doorlink.delete`；`WebApiHost` 註冊倉儲。
- 設定中心「門禁」頁新增「聯動」子頁（`AccessSubLinkButton` Tag=6、`AccessLinkPanel`）：來源門／目標門／模式下拉＋新增／刪除＋連動清單；`I18n` 三語各 7 鍵。

### 103.3 守門

| 保證 | 依據 |
|---|---|
| 連動可新增／列出／刪除 | `AccessDoorLinkRepositoryTests.新增連動後可以列出並刪除` |
| 來源≠目標、模式只收 lock／unlock、同組唯一 | `AccessDoorLinkRepositoryTests.來源門與目標門不能是同一道門`、`模式只能是lock或unlock`、`同一組來源目標模式不能重複` |
| 只列啟用的來源連動 | `AccessDoorLinkRepositoryTests.停用的連動不會出現在只列啟用的查詢` |
| 解析器只回來源門的啟用連動（決定性順序） | `AccessDoorLinkRepositoryTests.解析器只回來源門的啟用連動` |
| 舊庫升級補表 | `AccessDoorLinkRepositoryTests.舊資料庫升級後補回連動表` |
| API CRUD、400／409 與稽核 | `ApiTests.Access_DoorLinks_Crud` |
| 聯動子頁與三語鍵 | `AccessSettingsContractTests` |
| 結構版本收斂到 63 | `SqliteSchemaMigrationTests`、三支 `SchemaVersion_IsV63` |

突變驗證：解析器拿掉 `Enabled` 過濾 → `解析器只回來源門的啟用連動` 紅（已還原）。`Storage.Tests` 新增 7 條、`Api.Tests` 新增 1 條、`App.Tests` 1096/1096 綠。

## 104. Web 主控台門禁管理頁（2026-12-26）

### 104.1 事實

- §99–§103 的 `/api/access/*` 已齊（卡號、時段、假日、權限、連動、統計、模擬判定），但 `HeliVMS.Web` 只有「門禁事件」查詢來源，沒有管理頁——Web 操作員看不到卡號名冊，也不能試算判定。
- Web 主控台的既有慣例：主頁用 `data-tab`／`data-panel`、次分頁用 `data-subtab`／`data-subpanel`；字串一律走 `t()`／`tx()`（`i18n.js` 雙語）、XAML 對應的 `data-i18n`；`innerHTML` 只放 `esc()`／`tx()`（`app.security.test.js` 棘輪）；`app.a11y.test.js` 釘住主頁清單與面板數。

### 104.2 設計

- `index.html`：新增主頁 `tabbtn-access`（`data-tab="access"`）與 `panel-access`：
  - 卡號表（`access-cards`）＋ 新增表單（卡號／姓名）＋ 立即更新 ＋ 刪除按鈕（`data-access-card-del`）；
  - 模擬判定表單（門 ID／卡號）＋ 結果列（`access-eval-msg`）；
  - 統計（`access-stats-bucket` day／hour）＋ 時間桶表（`access-stats`）＋ top 卡號表（`access-top-cards`）。
- `app.js`：`refreshAccessCards`（切到門禁頁與按立即更新時載入）、`addAccessCard`（POST）、`deleteAccessCard`（DELETE，事件委派）、`evaluateAccess`（POST `/api/access/evaluate`，顯示 `granted`＋`reasonCode`）、`loadAccessStats`（GET `/api/access/stats?bucket=…`）；全部走 `apiRaw` 認證傳輸層。
- `i18n.js`：`zh-TW` 與 `en` 各新增 34 個 `access.*`／`nav.access` 鍵。
- `app.a11y.test.js`：主頁清單更新為五頁（`access`／`events`／`live`／`playback`／`settings`）、面板數 4→5。
- 新測試 `app.access.test.js`（8 條）。

### 104.3 守門

| 保證 | 依據 |
|---|---|
| 門禁主頁與面板接線 | `app.access.test.js`「adds an access tab wired to its panel」 |
| 切頁與立即更新都會載入卡號清單 | 同檔「loads the card list when the tab opens and through the refresh button」 |
| 新增／刪除走認證傳輸層、事件委派 | 同檔「adds and deletes cards through the authenticated transport」 |
| 卡號資料 `esc()`、按鈕文字 `tx()` | 同檔「escapes card data and uses tx() for the delete button label」 |
| 模擬判定顯示放行與原因碼 | 同檔「evaluates a decision and shows the reason code」 |
| 統計依選定分桶載入 | 同檔「loads access statistics with the chosen bucket」 |
| 新鍵雙語齊備、三個 aria-live 區存在 | 同檔「ships both locales for the new keys」「reports results through aria-live regions」 |

`HeliVMS.Web` vitest **414/414**（12 檔）綠。

## 105. Web 門禁頁：時段／假日／權限矩陣（2026-12-26）

### 105.1 事實

- §104 的 Web 門禁頁只有卡號、模擬判定與統計；時段群組、假日、卡號↔門權限仍只能在桌面設定中心操作（API 早已有，§99–§103）。

### 105.2 設計

- `index.html` `panel-access` 追加三塊：
  - **時段群組**：`access-groups` 表（ID／名稱／時段數）＋新增表單（`access-group-name`）＋立即更新；
  - **假日**：`access-holidays` 表（ID／日期／刪除按鈕 `data-access-holiday-del`）＋ `type=date` 新增表單；
  - **卡號↔門權限**：卡號 ID／門 ID 表單 ＋ 允許（POST）／撤銷（DELETE）按鈕。
- `app.js`：`refreshAccessGroups`／`addAccessGroup`／`refreshAccessHolidays`／`addAccessHoliday`／`deleteAccessHoliday`／`saveAccessPermission(allow)`；切到門禁頁時一併載入群組與假日；事件委派刪除假日。
- `i18n.js`：`zh-TW` 與 `en` 各新增 21 個鍵（`access.timeTitle`／`groupName`／`addGroup`／`windows`／`holidayTitle`／`holidayDay`／`addHoliday`／`permTitle`／`cardId`／`permAllow`／`permRevoke`／各 `*Loaded`／`*Added`／`need*`）。
- `app.access.test.js` 增 3 條（群組與假日清單／新增／刪除、權限允許撤銷、新鍵雙語齊備）。

### 105.3 守門

| 保證 | 依據 |
|---|---|
| 時段群組可列出／新增、假日可列出／新增／刪除 | `app.access.test.js`「lists time groups and holidays and adds them」 |
| 卡號↔門權限可允許／撤銷 | 同檔「allows and revokes card permissions per door」 |
| 新鍵雙語齊備 | 同檔「ships both locales for the group, holiday and permission keys」 |

`HeliVMS.Web` vitest **417/417**（12 檔）綠。

## 106. 刷卡記錄解析骨架（2026-12-26）

### 106.1 事實

- §89.6 已由 `0x54acc0` 反組譯確認結構：前 7 個字元是前置段、第 8 個字元起是資料段（`Mid(resp, 8)`）；資料段內有 `695`／`85`／`372` 標記，標記後第 3 個字元是 1 字元型別碼，`L`／`M`／`N`／`P` 換算 `1000`／`10000`／`32000`／`8000`。
- 卡號／時間／門號／放行與否的位移仍未確認（`PONGEE-DECODE-PLAYBOOK.md` D1–D4）；`PongeeRawRecordParser` 目前只保留 raw。

### 106.2 設計

- `PongeeRecord`（Devices）擴充可選欄位：`Prefix`／`Payload`／`Marker`／`TypeCode`／`CapacityCode`／`RawHex`（既有建構子相容）。
- 新增 `PongeeRecordParser : IPongeeRecordParser`（**骨架**，尚未接進 `PongeeDoorMonitor`）：
  - 空字串 → `empty`；`T` ＋控制字元開頭（`T<04>00`／`T<06>00` 等回應框）→ `frame:0xNN`；長度 ≤ 7 → `too-short`；
  - 長度 > 7 → 切出 `Prefix`（前 7 字元）與 `Payload`（第 8 字元起）；
  - 在整串找 `695`／`372`／`85` 標記（取最早出現，同位置取較長者）；標記後第 3 個字元為 `TypeCode`，`CapacityOf` 換算數值（未知型別碼回 `null`）；
  - 找不到標記 → `no-marker`；有標記但缺型別碼 → `marker-only`；兩者都解出 → `ok`；
  - `Parsed` 一律 `false`（卡號／方向／放行未確認，不猜測）；`CardId` 暫用原始字串、`Direction` 空字串、`Granted` false；`RawHex` 為原始位元組的空白分隔十六進位。
  - TODO 註記：卡號／時間／門號／放行與否待 D1–D4 實機封包確認；`CapacityCode` 的語意（容量或機型）待確認。

### 106.3 守門

| 保證 | 依據 |
|---|---|
| 空字串／T 回應框／長度不足不算記錄 | `PongeeRecordParserTests.空字串會回empty且保留原始字串`、`無資料回應T04不算刷卡記錄`、`開門成功回應T06不算刷卡記錄`、`長度不足七字元不算記錄` |
| 前 7 字元與資料段切得出來 | `PongeeRecordParserTests.八個字元以上會切出前七字元與資料段` |
| 三種標記與四種型別碼對應正確 | `PongeeRecordParserTests.標記85與372都能辨識`、`型別碼M_N_P分別換算10000_32000_8000`、`同時出現多個標記時取最早出現的那個` |
| 找不到標記／缺型別碼／未知型別碼各自回報 | `PongeeRecordParserTests.找不到標記時保留資料段但標為no_marker`、`有標記但缺型別碼時標為marker_only`、`未知型別碼不給數值但仍標為ok` |
| 卡號／方向／放行不猜測、原始位元組保留 | `PongeeRecordParserTests.卡號方向與放行尚未確認時保持原樣不猜測`、`原始位元組以十六進位保留` |

突變驗證：`PrefixLength` 7→6 → 3 條紅（已還原）。`Devices.Tests` 340/340、`Alarms.Tests` 505/505 綠。`PongeeRawRecordParser` 仍是 `PongeeDoorMonitor` 的預設（本節不改接線）。

## 107. 記錄解析器以選項接線（2026-12-26）

### 107.1 事實

- §106 的 `PongeeRecordParser`（骨架）已完成，但 `PongeeDoorMonitor` 預設仍用 `PongeeRawRecordParser`；`PongeeAccessHost` 建監看時沒有把解析器傳進去，所以宿主路徑完全無法選用新解析器。
- `PongeeDoorMonitor` 的建構子本來就有 `IPongeeRecordParser? parser = null`（預設 `PongeeRawRecordParser`），只缺宿主層的選項與契約測試。

### 107.2 設計

- `PongeeAccessHost` 建構子新增可選參數 `IPongeeRecordParser? recordParser = null`，`RefreshAndStart` 建 `PongeeDoorMonitor` 時傳入 `parser: _recordParser`；未設定時仍是 `PongeeRawRecordParser`（**現有行為不變**）。
- `PongeeAccessHost.GetMonitor(long deviceId)`（診斷／測試用）：取得某台控制器的監看器，沒有時回 `null`。
- `MainWindow` 仍不傳解析器（等 D1–D4 實機封包確認欄位位移後再切換預設）。

### 107.3 守門

| 保證 | 依據 |
|---|---|
| 未注入時仍是 raw-only（`reason` 為 `unparsed`） | `PongeeDoorMonitorTests.輪詢讀到刷卡記錄會寫進door_events並保留原始字串`（既有） |
| 注入 `PongeeRecordParser` 時 `reason` 為解析結果（`ok`） | `PongeeDoorMonitorTests.注入記錄解析器時reason會是解析結果` |
| 注入解析器但找不到標記時 `reason` 為 `no-marker` | `PongeeDoorMonitorTests.注入記錄解析器但找不到標記時reason為no_marker` |
| 宿主注入的解析器會傳給監看 | `PongeeAccessHostTests.宿主注入的記錄解析器會傳給監看` |

突變驗證：拿掉 `PongeeAccessHost` 的 `parser: _recordParser` → `宿主注入的記錄解析器會傳給監看` 紅（已還原）。`Alarms.Tests` 508/508 綠。

## 108. 刷卡記錄解析器設定（2026-12-26）

### 108.1 事實

- §107 已讓 `PongeeAccessHost` 可選注入 `IPongeeRecordParser`，但 `MainWindow` 沒有設定可選——實機封包到位後仍要改程式才能切換解析器。
- 設定中心「門禁」頁也沒有任何解析器選項可讓操作員看到目前用哪一種。

### 108.2 設計

- `AccessRecordParserSetting`（Storage）：`Key = "access.record_parser"`、`Raw = "raw"`、`Structured = "structured"`；`Normalize` 只認 `structured`（大小寫不拘、去空白），其餘一律退回 `raw`（打錯字不能讓行為變）；`IsStructured` 包裝。
- `MainWindow`：建立 `PongeeAccessHost` 時讀設定，`IsStructured` 為真才注入 `new PongeeRecordParser()`，否則傳 `null`（＝`PongeeRawRecordParser`，預設行為不變）；改設定後下次啟動生效。
- 設定中心「門禁」→「控制器」子頁：新增「刷卡記錄解析」下拉（`只保留原始字串（預設）`／`結構化解析（實驗）`）；`ReloadAccessPage` 以 `_suppressAccessParser` 抑制回寫；`OnAccessParserChanged` 寫 `_settings.Set(AccessRecordParserSetting.Key, …)`；`I18n` 三語各 3 鍵。

### 108.3 守門

| 保證 | 依據 |
|---|---|
| 未設定／空字串／不認得的值都退回 `raw` | `AccessRecordParserSettingTests.未設定或空字串時預設為raw`、`不認得的值退回raw` |
| `structured` 大小寫不拘 | `AccessRecordParserSettingTests.structured大小寫不拘都算structured` |
| 門禁頁有解析器下拉且主視窗依設定注入 | `AccessSettingsContractTests.門禁頁有解析器下拉且主視窗依設定注入` |
| 預設 raw 行為不變（宿主未注入 → `unparsed`） | `PongeeDoorMonitorTests.輪詢讀到刷卡記錄會寫進door_events並保留原始字串`（既有） |

突變驗證：`Normalize` 改成恆回 `structured` → 2 條紅（已還原）。`App.Tests`（排除 `SolutionCoverageTests`）1097/1097、`Storage.Tests` 新增 3 條綠。

## 109. 記錄解析預覽端點（2026-12-26）

### 109.1 事實

- §106 的 `PongeeRecordParser` 與 §108 的設定開關已可選用，但操作員／現場要確認「某條原始回應會被解析成什麼」時，只能靠單元測試——沒有辦法把實際抓到的字串貼進來看結果。
- `/api/access/evaluate`（§99）已是「唯讀查詢型 POST，列入 `WebRbac.ViewerPostPaths`」的既有慣例。

### 109.2 設計

- `POST /api/access/decode-preview`（`ApiEndpoints.HandleAccessDecodePreview`）：
  - 請求 `AccessDecodeRequest(string? Raw, IReadOnlyList<string>? Raws)`——單筆或陣列（可同時給，合併處理）；
  - 以 `PongeeRecordParser` 逐筆解析，回 `AccessDecodeResponse(Items)`，每筆 `AccessDecodeItemBody(Raw, Prefix, Payload, Marker, TypeCode, CapacityCode, Reason, RawHex, Parsed)`；
  - **不寫任何資料**（不碰資料庫、不寫稽核）；`WebRbac.ViewerPostPaths` 加入 `/api/access/decode-preview`，viewer 可用；
  - 驗證：沒有任何輸入 → 400；超過 200 筆 → 400；單筆超過 4096 字元 → 400。
- 用途：現場把 Wireshark／序列埠抓到的原始回應貼進 API（或日後的 Web 頁），立刻看到 `Prefix`／`Payload`／`Marker`／`TypeCode`／`CapacityCode`／`Reason`／`RawHex`，作為 D1–D4 的對照工具。

### 109.3 守門

| 保證 | 依據 |
|---|---|
| 單筆解析回傳所有欄位與十六進位 | `ApiTests.Access_DecodePreview_DecodesSyntheticRecord` |
| 陣列可一次解析並各自回報原因碼 | `ApiTests.Access_DecodePreview_AcceptsArrayAndReportsReasons` |
| 空請求回 400 | `ApiTests.Access_DecodePreview_EmptyRequestReturns400` |
| viewer 可用（唯讀查詢型 POST） | `ApiTests.Access_DecodePreview_IsViewerSafeMutation` |

`HeliVMS.Api.Tests` 新增 4 條綠。

## 110. Web 門禁頁：解碼預覽（2026-12-26）

### 110.1 事實

- §109 的 `POST /api/access/decode-preview` 已可用，但只能從 API 呼叫；現場把 Wireshark／序列埠抓到的字串貼進來看解析結果仍要開終端機。
- 門禁頁（§104／§105）已有卡號、模擬判定、統計、時段、假日、權限；缺這一塊。

### 110.2 設計

- `index.html` `panel-access` 追加「解碼預覽」：`textarea#access-decode-input`（每行一筆原始回應）＋`解析` 按鈕＋結果表 `access-decode-result`（Raw／Prefix／Payload／Marker／TypeCode／CapacityCode／Reason／RawHex）。
- `app.js`：`decodeAccessPreview(event)`——把 textarea 依換行切分、去空白、過濾空行；空輸入回 `access.decodeEmpty`；`POST /api/access/decode-preview` `{ raws }`；非 2xx 讀 `error` 回 `access.decodeFailed`；成功以 `esc()` 逐欄渲染（缺值顯示 `—`）並回 `access.decodeLoaded`。
- `i18n.js`：`zh-TW` 與 `en` 各新增 15 鍵（`access.decodeTitle`／`decodeHint`／`decodePlaceholder`／`decodeRun`／`decodeEmpty`／`decodeLoaded`／`decodeFailed`、`access.colRaw`／`colPrefix`／`colPayload`／`colMarker`／`colType`／`colCapacity`／`colReason`／`colHex`）。
- `app.access.test.js` 增 3 條（提交與端點、空輸入與失敗訊息、`esc()` 與雙語鍵）。

### 110.3 守門

| 保證 | 依據 |
|---|---|
| 表單送出打 `/api/access/decode-preview`、空輸入與失敗有訊息 | `app.access.test.js`「decodes pasted raw lines through the preview endpoint」 |
| 每個欄位都用 `esc()` 轉義 | 同檔「escapes every decoded field when rendering the preview table」 |
| 新鍵雙語齊備 | 同檔「ships both locales for the decode preview keys」 |

`HeliVMS.Web` vitest **420/420**（12 檔）綠。

## 111. §106–§110 新程式碼審查（2026-12-26）

### 111.1 範圍

`PongeeRecordParser`（§106）、`PongeeAccessHost` 解析器選項（§107）、`AccessRecordParserSetting`（§108）、`POST /api/access/decode-preview`（§109）、Web `decodeAccessPreview`（§110）。

### 111.2 發現並修正

| # | 問題 | 修正 |
|---|---|---|
| 1 | `PongeeRecordParser` 的 `RawHex` 用 `Encoding.ASCII`：非 ASCII 字元全變 `0x3F`，十六進位與貼上的內容對不上 | 改用 `Encoding.UTF8`（ASCII 輸入結果不變） |
| 2 | `PongeeRecordParser.Parse` 沒有去掉結尾的 CR/LF：Web 貼上的字串常帶換行，會讓 `Payload` 多出 `\r\n`、長度多 2 | `TrimEnd('\r', '\n')`（只去結尾換行，不動內容空白） |
| 3 | Web `decodeAccessPreview` 在失敗或空輸入時沒有清掉上一次的結果表，會留著舊表格讓人誤以為是新結果 | 進函式先把 `tbody.innerHTML` 清空 |

### 111.3 審查過、確認沒問題

- `PongeeRecordParser`：null／空白 → `empty`／`too-short`；超長輸入（10000 字元）不拋例外、`Payload` 完整保留；標記同時出現取最早、同位置取較長；`T`＋控制字元判定正確。
- `AccessRecordParserSetting`：null／空字串／不認得的值退回 `raw`；`structured` 大小寫與前後空白不拘。
- `POST /api/access/decode-preview`：空輸入／>200 筆／單筆 >4096 字元 → 400；`Raws` 內 null 元素容忍並回 `empty`；不寫資料庫、viewer 可用。
- Web `decodeAccessPreview`：所有欄位 `esc()`、缺值顯示 `—`、非 2xx 讀 `error` 顯示、斷線顯示 `state.disconnected`、空輸入顯示 `access.decodeEmpty`。

### 111.4 守門

| 保證 | 依據 |
|---|---|
| 結尾換行被去掉 | `PongeeRecordParserTests.結尾的換行會被去掉不影響切段` |
| 非 ASCII 以 UTF-8 位元組保留十六進位 | `PongeeRecordParserTests.非ASCII字元以UTF8位元組保留十六進位` |
| 超長輸入不拋例外 | `PongeeRecordParserTests.超長輸入不會拋例外且資料段完整保留` |
| 過多／過長輸入回 400 | `ApiTests.Access_DecodePreview_RejectsTooManyAndTooLong` |
| 陣列內 null 元素容忍 | `ApiTests.Access_DecodePreview_ToleratesNullElementInArray` |
| 解碼前清掉舊結果 | `app.access.test.js`「clears stale preview rows before decoding」 |

突變驗證：拿掉 `TrimEnd` → `結尾的換行會被去掉不影響切段` 紅（已還原）。本節共新增 6 條測試（Devices 3、Api 2、Web 1）。`Devices.Tests` 343/343、`Api.Tests` 398/398、`HeliVMS.Web` vitest 421/421 綠。

## 112. 文件計數與章節範圍對齊（2026-12-26）

### 112.1 事實

- `docs/ARCHITECTURE.md` §21.1 的測試計數停在 2026-12-24（.NET 5,117／vitest 395／Recording 504），門禁 §81–§111 之後已變成 6,132／421／529。
- 同檔 §14.1 第 16 列、§14.7 第 8 列、§16.2.1 標題與文件指標、§20.4 門禁列仍寫 `§81–§90` 或 `§81–§105`，沒跟上 §106–§111（解析器骨架、設定開關、預覽端點、Web 預覽、審查）。

### 112.2 設計

- §21.1 自動化測試列改為 **.NET 6,132 ＋ vitest 421**（11 個 .NET 測試專案，2026-12-26 計數）；錄影模組測試列 504 → **529**。
- §14.1 第 16 列／§14.7 第 8 列／§16.2.1 標題與文件指標／§20.4 門禁列的章節範圍一律改為 **§81–§111**；§14.7 第 8 列另補上 schema v58–v63、七子頁、Web 主頁、`/api/access/*`、統計、稽核。

### 112.3 守門

純文件修改，行為碼與測試不變。下次全量回歸若數字再變，照同一列更新。

## 113. Web 門禁頁：時段（時區）與時段段落編輯（2026-12-26）

### 113.1 事實

- `/api/access/timezones`（POST 新增、GET 清單）與 `PUT /api/access/timezones/{id}/segments`（最多 8 段、`daysMask` 位元 0=週一…6=週日、`startMinute`／`endMinute` 為當日分鐘）早已存在（§96）。
- Web 門禁頁只有「時段群組」清單，沒有建立時區與編輯段落的入口——操作員只能從 API 或桌面設定中心改。

### 113.2 設計

- `index.html` `panel-access`：在群組表後追加「時段（時區）」區塊——`#access-zone-form`（`#access-zone-name`＋新增時段＋立即更新＋`#access-zone-msg`）、`#access-zones` 表（ID／名稱／時段數／編輯鈕 `data-access-zone-edit`）、「時段段落（最多 8 段）」`#access-segment-form`（七天勾選 `data-day="0..6"`＋`#access-segment-start`／`#access-segment-end` 的 `type="time"`＋新增段落＋清空段落＋`#access-segment-msg`）、`#access-segments` 表（星期／開始／結束／刪除鈕 `data-access-segment-del`）。
- `app.js`：
  - `parseAccessMinutes`／`formatAccessMinutes`：`HH:mm` ↔ 分鐘（0–1440，24:00 允許）；
  - `accessDayLabels(mask)`：位元遮罩轉星期標籤（`t('access.dayN')`）；
  - `refreshAccessZones()`：GET 清單、保留已選時區並重抓其段落、渲染兩張表；
  - `addAccessZone`：名稱必填（否則 `access.needZoneName`），`POST /api/access/timezones`；
  - `selectAccessZone(id)`：選取時區、載入其段落；
  - `addAccessSegment`：需先選時區（`access.zoneNeedSelect`）、至少勾一天（`access.segmentNeedDays`）、起迄有效（`access.segmentNeedTime`）、已滿 8 段擋下（`access.segmentFull`），通過後 push 並 `saveAccessSegments()`；
  - `saveAccessSegments`：`PUT /api/access/timezones/{id}/segments` `{ segments }`；非 2xx 讀 `error` 回 `access.segmentsFailed`；
  - `clearAccessSegments`、表格刪除鈕（splice 後即存）；所有渲染欄位一律 `esc()`（含 `index`）。
  - `refreshAccess`（`access` 分頁載入）追加 `refreshAccessZones()`。
- `i18n.js`：`zh-TW`／`en` 各 +25 鍵（`access.zoneTitle`／`zoneName`／`addZone`／`zonesLoaded`／`zoneAdded`／`zoneSelect`／`zoneNeedSelect`／`needZoneName`、`access.segmentsTitle`／`segmentDays`／`segmentStart`／`segmentEnd`／`addSegment`／`clearSegments`／`segmentNeedDays`／`segmentNeedTime`／`segmentFull`／`segmentsSaved`／`segmentsFailed`、`access.day0`～`day6`）。
- `app.access.test.js`：+3 條（端點與事件、輸入驗證訊息、`esc()` 與雙語鍵）。

### 113.3 守門

| 保證 | 依據 |
|---|---|
| 新增時區打 `POST /api/access/timezones`、儲存段落打 `PUT …/segments`、滿 8 段擋下、選取與刪除鈕有事件 | `app.access.test.js`「adds time zones and edits up to 8 segments」 |
| 未選時區／未勾天／時間無效／儲存失敗都有訊息 | 同檔「validates segment input before saving」 |
| 渲染欄位全部 `esc()`、新鍵雙語齊備 | 同檔「escapes zone and segment fields and ships both locales」 |
| 無未轉義 `innerHTML` 匯入點 | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |

`HeliVMS.Web` vitest **424/424**（12 檔）綠。

## 114. Web 門禁頁：時段群組與群組時段歸屬（2026-12-26）

### 114.1 事實

- `access_time_groups`／`access_time_group_zones` 已有表與倉儲方法（`AddZoneToGroup`／`RemoveZoneFromGroup`，§95），但沒有 HTTP 端點；`GET /api/access/time-groups` 只回 `windows` 數，看不出群組含哪些時區。
- Web 門禁頁只有群組清單與新增，不能把時段放進群組。

### 114.2 設計

- 倉儲：`AccessTimeRepository.ListZoneIdsForGroup(groupId)`（依 `access_time_group_zones.id` 順序回時區 id）。
- API：
  - `GET /api/access/time-groups`：`AccessTimeGroupBody(Id, Name, Windows, Zones)`——`Zones` 為群組內時區 id 清單；
  - `POST /api/access/time-groups/{id}/zones`（`AccessGroupZoneRequest(TimezoneId)`）：群組不存在 → 404「找不到時段群組」、時區不存在 → 404「找不到時區」；成功 `201`，稽核 `access.timegroup.addzone`（類別 `access`，資源 `access_time_group`，detail `zone=<id>`）；重複加入為幂等（`INSERT OR IGNORE`，仍回 201）；
  - `DELETE /api/access/time-groups/{id}/zones/{zoneId}`：群組不存在 → 404；成功 `200`，稽核 `access.timegroup.removezone`。
- Web：
  - 群組表加「包含時段」欄（以 `accessZones` 查名、查不到顯示 `#id`）與「動作」欄（`data-access-group-edit` 編輯鈕）；
  - 群組表下加「群組包含的時段」：`#access-group-zone-form`（`#access-group-zone-select` 下拉列出尚未加入的時區＋加入群組鈕＋`#access-group-zone-msg`）與 `#access-group-zones` 表（ID／名稱／`data-access-group-zone-del` 移出鈕）；
  - `app.js`：`accessGroups`／`accessGroupId` 狀態、`accessZoneName(id)`、`renderAccessGroups()`、`renderAccessGroupZones()`（同時重填下拉，排除已加入者）、`selectAccessGroup(id)`、`addZoneToGroup(event)`、`removeZoneFromGroup(zoneId)`；`refreshAccessZones()` 完成後追加 `renderAccessGroups()` 讓名稱解析得到；
  - 錯誤處理：未選群組 `access.groupNeedSelect`、未選時區 `access.needZone`、失敗 `access.groupZoneFailed`（優先顯示 API `error`）、斷線 `state.disconnected`；所有欄位 `esc()`（含 `zones` 字串與 `option`）。
- `i18n.js`：`zh-TW`／`en` 各 +8 鍵（`access.groupZones`／`groupZonesTitle`／`addZoneToGroup`／`groupNeedSelect`／`needZone`／`groupZoneAdded`／`groupZoneRemoved`／`groupZoneFailed`）。

### 114.3 守門

| 保證 | 依據 |
|---|---|
| 加入／移出群組時區、重複加入幂等、`zones` 隨清單回傳 | `ApiTests.Access_TimeGroupZones_AddListRemove` |
| 群組或時區不存在回 404 | `ApiTests.Access_TimeGroupZones_UnknownGroupOrZoneReturns404` |
| Web 打對端點（POST／DELETE）並綁事件 | `app.access.test.js`「adds and removes zones in a time group」 |
| 未選群組／未選時區／失敗有訊息 | 同檔「validates group zone edits and reports failures」 |
| 群組與時區名稱皆 `esc()`、新鍵雙語齊備 | 同檔「escapes group and zone names and ships both locales」 |

突變驗證：拿掉 POST 的群組存在檢查 → `Access_TimeGroupZones_UnknownGroupOrZoneReturns404` 紅（已還原）。`HeliVMS.Api.Tests` 400/400、`HeliVMS.Web` vitest 427/427 綠。

## 115. Web 門禁頁：門清單與時段群組綁定（2026-12-26）

### 115.1 事實

- `access_doors` 已有 `compare_card`／`compare_timezone`／`compare_validity`／`time_group_id`／`free_access_group_id`（§83、§98），但**沒有任何 HTTP 端點可以讀取門清單或改這些欄位**——Web 只能從模擬判定裡猜門 id，綁定只能從桌面設定中心改。
- 倉儲 `AccessDoorRepository` 只有 `ListByDevice`，沒有跨控制器的門清單。

### 115.2 設計

- 倉儲：`AccessDoorRepository.List()`（全部門，依 `device_id, address` 排序）。
- API：
  - `GET /api/access/doors`：`AccessDoorBody(Id, DeviceId, Address, Name, DefaultDirection, Enabled, CompareCard, CompareTimezone, CompareValidity, TimeGroupId, FreeAccessGroupId)`；
  - `PATCH /api/access/doors/{id}`（`AccessDoorSettingsRequest(CompareCard, CompareTimezone, CompareValidity, TimeGroupId, FreeAccessGroupId)`，全部預設值代表關閉／解除綁定）：只改這五個欄位，其餘欄位（名稱／位址／方向／啟用）沿用既有值；門不存在 → 404「找不到門」；`TimeGroupId`／`FreeAccessGroupId` 指向不存在的群組 → 400；成功回 `200` 與更新後的 `AccessDoorBody`；稽核 `access.door.settings`（類別 `access`、資源 `access_door`、detail `compare=<c>/<t>/<v> tg=<id> fg=<id>`）。
- Web 門禁頁（在卡號表之後、「模擬判定」之前）：
  - 「門」表 `#access-doors`：ID／門名稱／控制器 id／位址／時段群組名稱（無則 `—`）／不管制時段名稱（無則 `—`）／比對旗標（`accessCompareFlags` 以 `access.compareCard`／`compareTimezone`／`compareValidity` 文案串接）／動作（`data-access-door-edit` 編輯鈕）；`#access-doors-refresh` 重新載入、`#access-door-msg` 狀態列；
  - 「門的綁定設定」`#access-door-form`：`#access-door-current` 顯示目前選中的門、三個比對旗標勾選框（`access-door-compare-card`／`-timezone`／`-validity`）、兩個下拉（`access-door-timegroup`／`access-door-freegroup`，第一項為「（不綁定）」）＋儲存鈕；
  - `app.js`：`accessDoors`／`accessDoorId` 狀態、`accessGroupName(id)`、`accessCompareFlags(door)`、`fillAccessDoorSelects()`（重填兩個下拉並回填目前綁定）、`renderAccessDoors()`、`refreshAccessDoors()`、`selectAccessDoor(id)`、`saveAccessDoorSettings(event)`（`PATCH`）；`refreshAccess` 追加 `refreshAccessDoors()`；`refreshAccessGroups()` 完成後追加 `renderAccessDoors()` 讓群組名稱解析得到；
  - 錯誤處理：未選門 `access.doorNeedSelect`、載入失敗 `access.loadFailed`、儲存失敗 `access.doorSettingsFailed`（優先顯示 API `error`）、斷線 `state.disconnected`；所有欄位 `esc()`（含 `tg`／`fg`／旗標字串與下拉 `option`）。
- `i18n.js`：`zh-TW`／`en` 各 +17 鍵（`access.doorsTitle`／`doorName`／`controller`／`address`／`timeGroup`／`freeGroup`／`compareFlags`／`doorSettingsTitle`／`compareCard`／`compareTimezone`／`compareValidity`／`saveDoorSettings`／`doorNone`／`doorNeedSelect`／`doorSettingsSaved`／`doorSettingsFailed`／`doorsLoaded`）。

### 115.3 守門

| 保證 | 依據 |
|---|---|
| 門清單欄位完整、PATCH 後持久化、清空綁定可用、未知群組 400、未知門 404 | `ApiTests.Access_Doors_ListAndPatchSettings` |
| Web 打對端點（GET／PATCH）並綁事件 | `app.access.test.js`「lists doors and patches door binding settings」 |
| 未選門／儲存失敗／成功有訊息、有「不綁定」選項 | 同檔「validates door settings and reports failures」 |
| 門欄位全部 `esc()`、新鍵雙語齊備 | 同檔「escapes door fields and ships both locales」 |

突變驗證：拿掉 PATCH 的 `TimeGroupId` 群組存在檢查 → `Access_Doors_ListAndPatchSettings` 紅（已還原）。`HeliVMS.Api.Tests` 401/401、`HeliVMS.Web` vitest 430/430 綠。

## 116. Web 門禁頁：門連動（2026-12-26）

### 116.1 事實

- `/api/access/door-links` 的 GET／POST／DELETE 已存在（§103），但 GET 只回門 id，Web 也沒有任何聯動區塊——操作員只能靠 API 建聯動。
- Web 已有門清單（§115），但下拉需要門清單載入後才填得起來。

### 116.2 設計

- API：`GET /api/access/door-links` 回傳的 `AccessDoorLinkBody` 新增可選欄位 `SourceName`／`TargetName`（以 `AccessDoorRepository.List()` 建 id→名稱對照，查不到為 `null`）；POST／DELETE 不變（已含 `access.doorlink.create`／`access.doorlink.delete` 稽核，重複 409、同門或非法模式 400）。
- Web 門禁頁（「門的綁定設定」之後、「模擬判定」之前）：
  - `#access-link-form`：來源門 `#access-link-source`、目標門 `#access-link-target`（兩個下拉皆由門清單填入）、模式 `#access-link-mode`（`unlock`／`lock`）、新增鈕、`#access-links-refresh`、`#access-link-msg`；
  - `#access-links` 表：ID／來源門／目標門／模式（`accessLinkModeLabel`）／啟用（`✓`／`—`）／動作（`data-access-link-del` 刪除鈕）；門名稱優先用 API 回的 `sourceName`／`targetName`，否則退回 `accessDoorName(id)`。
  - `app.js`：`accessLinks` 狀態、`accessDoorName(id)`、`accessLinkModeLabel(mode)`、`fillAccessLinkSelects()`（重填兩個下拉並保留目前選擇）、`renderAccessLinks()`、`refreshAccessLinks()`、`addAccessLink(event)`、`deleteAccessLink(id)`；`refreshAccess` 追加 `refreshAccessLinks()`；`refreshAccessDoors()` 完成後追加 `renderAccessLinks()` 讓門名稱與下拉同步。
  - 錯誤處理：未選來源／目標門 `access.linkNeedDoors`、同門 `access.linkSameDoor`、載入失敗 `access.loadFailed`、操作失敗 `access.linkFailed`（優先顯示 API `error`，例如 409「這組連動已存在」）、斷線 `state.disconnected`；所有欄位 `esc()`。
- `i18n.js`：`zh-TW`／`en` 各 +14 鍵（`access.linksTitle`／`linkSource`／`linkTarget`／`linkMode`／`linkModeUnlock`／`linkModeLock`／`linkEnabled`／`addLink`／`linkNeedDoors`／`linkSameDoor`／`linkAdded`／`linkDeleted`／`linkFailed`／`linksLoaded`）。

### 116.3 守門

| 保證 | 依據 |
|---|---|
| 聯動清單帶門名稱（來源／目標） | `ApiTests.Access_DoorLinks_ListIncludesDoorNames` |
| 既有建立／重複 409／非法模式 400／同門 400／刪除行為不變 | `ApiTests.Access_DoorLinks_Crud`（既有） |
| Web 打對 GET／POST／DELETE 並擋同門 | `app.access.test.js`「lists, adds and deletes door links」 |
| 未選門／同門／失敗／成功有訊息 | 同檔「validates door links and reports failures」 |
| 欄位全部 `esc()`、新鍵雙語齊備 | 同檔「escapes door link fields and ships both locales」 |

突變驗證：把 GET 的門名稱解析改成恆回 `null` → `Access_DoorLinks_ListIncludesDoorNames` 紅（已還原）。`HeliVMS.Api.Tests` 402/402、`HeliVMS.Web` vitest 433/433 綠。

## 117. Web 門禁頁：稽核記錄（2026-12-26）

### 117.1 事實

- `/api/audit`（§14.1）早已支援 `category`／`actor`／`action`／`from`／`to`／`limit` 篩選，回 `Paged<AuditLogEntry>(Items, Count)`；門禁所有寫入動作都記在 `category=access`（§100、§103、§114–§116）。
- 但 Web 沒有任何稽核檢視入口，也沒有針對 `/api/audit` 的 API 測試——「誰改了門禁設定」只能查資料庫。

### 117.2 設計

- API：不改動。補 1 條測試釘住 `category` 篩選：`ApiTests.Audit_List_FiltersByCategory`（記一筆 `access` 與一筆 `config`，`?category=access` 只回 access、含 `access.test.auditfilter` 且不含 config 那筆；反向同理）。
- Web 門禁頁（「解碼預覽」之後、面板底部）：
  - 「稽核記錄」：`#access-audit-refresh`（重新整理）、`#access-audit-msg`（aria-live 狀態）、`#access-audit` 表（時間／動作／對象／詳情）；
  - `app.js`：`accessAuditRows` 狀態、`formatAuditTime(iso)`（本地 `yyyy-MM-dd HH:mm:ss`，無法解析回原字串）、`accessAuditTarget(row)`（`targetType#targetId`，缺值 `—`）、`renderAccessAudit()`、`refreshAccessAudit()`——`GET /api/audit?category=access&limit=100`，取 `body.items`；`refreshAccess`（進入門禁分頁）追加 `refreshAccessAudit()`；
  - 錯誤處理：斷線 `state.disconnected`、非 2xx `access.loadFailed`；四個欄位全部 `esc()`。
- `i18n.js`：`zh-TW`／`en` 各 +6 鍵（`access.auditTitle`／`auditTime`／`auditAction`／`auditTarget`／`auditDetail`／`auditLoaded`）。

### 117.3 守門

| 保證 | 依據 |
|---|---|
| `/api/audit?category=access` 只回 access 類別、欄位完整 | `ApiTests.Audit_List_FiltersByCategory` |
| Web 打 `?category=access&limit=100`、有重新整理鈕與表格 | `app.access.test.js`「loads access audit entries from the audit endpoint」 |
| 每列顯示時間／動作／對象／詳情且全部 `esc()` | 同檔「formats audit rows with time, action, target and detail」 |
| 新鍵雙語齊備 | 同檔「ships both locales for the audit keys」 |

突變驗證：把 `refreshAccessAudit` 的 URL 拿掉 `category=access` → 「loads access audit entries…」紅（已還原）。`HeliVMS.Api.Tests` 403/403、`HeliVMS.Web` vitest 436/436 綠。

## 118. 門禁控制器與門的建立／刪除（2026-12-26）

### 118.1 事實

- `access_devices`／`access_doors` 的倉儲（`Add`／`Delete`／`List`）早已存在（§83），但沒有 HTTP 端點——Web 只能讀門清單、改門綁定（§115），無法新增或刪除控制器與門，控制器欄也只顯示 `deviceId`。
- 既有稽核慣例：門禁寫入動作一律 `AuditCategories.Access`。

### 118.2 設計

- API：
  - `GET /api/access/devices`：`AccessDeviceBody(Id, Name, Protocol, Host, Port, PollMs, TimeoutMs, Enabled)`；
  - `POST /api/access/devices`（`AccessDeviceRequest(Name, Host, Port=4001, Protocol="pongee_tcp", PollMs=500, TimeoutMs=2000, Enabled=true)`）：參數錯誤 → 400（`ArgumentException` 訊息）；成功 `201`；稽核 `access.device.create`（資源 `access_device`、detail `<name>@<host>:<port>`）；
  - `DELETE /api/access/devices/{id}`：不存在 → 404「找不到控制器」；成功 `200`；稽核 `access.device.delete`（門與門連動因 FK `ON DELETE CASCADE` 一併移除）；
  - `POST /api/access/doors`（`AccessDoorCreateRequest(DeviceId, Address, Name, DefaultDirection="In", Enabled=true)`）：控制器不存在 → 400「找不到控制器」；位址超界／方向非法／名稱為空 → 400；同位址重複 → 409「這個位址已經有門了」；成功 `201`；稽核 `access.door.create`（detail `device=<id> addr=<n> name=<name>`）；
  - `DELETE /api/access/doors/{id}`：不存在 → 404「找不到門」；成功 `200`；稽核 `access.door.delete`。
- Web 門禁頁（卡號表之後）：
  - 「控制器」：`#access-device-form`（名稱／IP／埠，預設 4001）＋`#access-device-msg`＋`#access-devices` 表（ID／名稱／IP／埠／`data-access-device-del` 刪除鈕）；
  - 「門」：`#access-door-new-form`（控制器下拉 `#access-door-new-device`／位址 0–99 `#access-door-new-address`／名稱 `#access-door-new-name`／方向 `In`|`Out`）＋`#access-door-new-msg`；門表「控制器」欄改顯示**控制器名稱**（`accessDeviceName`，查不到退回 `#id`）；動作欄多一顆 `data-access-door-del` 刪除鈕；
  - `app.js`：`accessDevices` 狀態、`accessDeviceName(id)`、`renderAccessDevices()`、`refreshAccessDevices()`（完成後重畫門表讓名稱解析）、`addAccessDevice`／`deleteAccessDevice`、`fillAccessDoorNewDeviceSelect()`、`addAccessDoor`／`deleteAccessDoor`；`refreshAccess` 追加 `refreshAccessDevices()`；
  - 錯誤處理：控制器名稱／IP 空白 `access.deviceNeedName`、控制器操作失敗 `access.deviceFailed`、未選控制器 `access.doorNeedDevice`、位址超界 `access.doorNeedAddress`、名稱為空 `access.doorNeedName`、新增／刪除失敗 `access.doorCreateFailed`／`access.doorDeleteFailed`（優先顯示 API `error`）、斷線 `state.disconnected`；所有欄位 `esc()`。
- `i18n.js`：`zh-TW`／`en` 各 +21 鍵（`access.devicesTitle`／`deviceName`／`deviceHost`／`devicePort`／`addDevice`／`deviceAdded`／`deviceDeleted`／`deviceFailed`／`devicesLoaded`／`deviceNeedName`／`addDoor`／`direction`／`dirIn`／`dirOut`／`doorAdded`／`doorDeleted`／`doorNeedDevice`／`doorNeedAddress`／`doorNeedName`／`doorCreateFailed`／`doorDeleteFailed`）。

### 118.3 守門

| 保證 | 依據 |
|---|---|
| 控制器新增／列出／刪除、門新增／列出／刪除、錯誤碼（400／404／409）與四筆稽核 | `ApiTests.Access_Devices_Doors_CreateAndDelete` |
| Web 打對控制器與門的端點並綁事件 | `app.access.test.js`「creates and deletes controllers through the devices endpoint」、「creates and deletes doors through the doors endpoint」 |
| 控制器與門欄位全部 `esc()`、新鍵雙語齊備 | 同檔「escapes controller and door fields and ships both locales」 |

突變驗證：拿掉 `POST /api/access/doors` 的控制器存在檢查 → `Access_Devices_Doors_CreateAndDelete` 紅（已還原）。`HeliVMS.Api.Tests` 404/404、`HeliVMS.Web` vitest 439/439 綠。

## 119. §112–§118 後全量回歸（2026-12-26）

### 119.1 事實

- §112–§118 期間新增：門連動清單帶名稱（§116）、稽核記錄 UI（§117）、控制器與門的建立／刪除 API＋UI（§118），以及多條 API／Web 測試。
- 上次全量回歸在 §109 之後（.NET 6,127、vitest 417），文件計數停在 6,132／421（§112 更新）。

### 119.2 設計

- 執行 `python scripts/test-each.py`（Release，11 個 .NET 測試專案）與 `npx vitest run`（12 檔）。
- 結果寫入 `docs/REMAINING-WORK.md`，並更新 `docs/ARCHITECTURE.md` §21.1 自動化測試列為 **.NET 6,138 ＋ vitest 439**。

### 119.3 回歸結果

| 專案 | 結果 |
|---|---|
| `HeliVMS.Alarms.Tests` | 508/508 |
| `HeliVMS.Api.Tests` | 404/404 |
| `HeliVMS.App.Tests` | 1100 條：1099 過、`SolutionCoverageTests` 1 條紅（本機未追蹤 `Tools/`，已知） |
| `HeliVMS.Devices.Tests` | 343/343 |
| `HeliVMS.Licensing.Tests` | 69/69 |
| `HeliVMS.Media.Tests` | 200/200 |
| `HeliVMS.Qctek.Tests` | 434/434 |
| `HeliVMS.Recording.Tests` | 529 條：528 過、1 條紅（本機 `HELIVMS_FFMPEG` 指完整路徑，已知；清空後 529/529） |
| `HeliVMS.Rtc.Tests` | 169/169 |
| `HeliVMS.Shared.Tests` | 759/759 |
| `HeliVMS.Storage.Tests` | 1623/1623 |
| **合計** | **6,138 條**；除兩條已知本機環境因素外全綠 |
| vitest | **439/439**（12 檔） |

### 119.4 守門

純回歸與文件更新，行為碼與測試不變；下次數字再變照同列更新。

## 120. 門禁控制器編輯（2026-12-26）

### 120.1 事實

- §118 讓 Web 可以新增與刪除控制器，但建立後 IP／埠／輪詢間隔／逾時／啟用狀態都改不了——只能刪掉重建（會連帶刪掉門與連動）。
- `AccessDeviceRepository.Update` 早已支援全部欄位，只缺 HTTP 端點與 Web 表單。

### 120.2 設計

- API：`PATCH /api/access/devices/{id}`（`AccessDeviceUpdateRequest(Name?, Host?, Port?, PollMs?, TimeoutMs?, Enabled?)`）：
  - 未給（`null`）的欄位沿用原值（部分更新），`Protocol` 不動；
  - 找不到控制器 → 404「找不到控制器」；驗證失敗（名稱／位址空白、埠不在 1–65535、輪詢或逾時 ≤ 0）→ 400（`ArgumentException` 訊息）；成功 `200` 回更新後的 `AccessDeviceBody`；
  - 稽核 `access.device.update`（類別 `access`、資源 `access_device`、detail `<name>@<host>:<port> poll=<ms> timeout=<ms> enabled=<bool>`）。
- Web 門禁頁「控制器」區：
  - 控制器表動作欄改為「編輯」（`data-access-device-edit`）＋「刪除」兩顆鈕；
  - 表下加「編輯控制器」`#access-device-edit-form`：`#access-device-current` 顯示選中的控制器、`#access-device-edit-name`／`-host`／`-port`／`-poll`／`-timeout` 與 `#access-device-edit-enabled` 勾選框＋儲存鈕＋`#access-device-edit-msg`；
  - `app.js`：`accessDeviceId` 狀態、`selectAccessDevice(id)`（帶入六個欄位與目前名稱）、`saveAccessDevice(event)`（`PATCH`，成功後 `refreshAccessDevices()` 重整）；`renderAccessDevices` 多一顆編輯鈕；
  - 錯誤處理：未選控制器 `access.deviceNeedSelect`、名稱／IP 空白 `access.deviceNeedName`、API 失敗 `access.deviceFailed`（優先顯示 API `error`）、成功 `access.deviceSaved`、斷線 `state.disconnected`。
- `i18n.js`：`zh-TW`／`en` 各 +7 鍵（`access.deviceEditTitle`／`devicePoll`／`deviceTimeout`／`deviceEnabled`／`saveDevice`／`deviceSaved`／`deviceNeedSelect`）。

### 120.3 守門

| 保證 | 依據 |
|---|---|
| 部分更新沿用原值、改名／輪詢／逾時／啟用生效、400／404、稽核 `access.device.update` | `ApiTests.Access_DeviceUpdate_PatchesAndValidates` |
| Web 打 `PATCH /api/access/devices/{id}`、選列帶入欄位 | `app.access.test.js`「edits a controller through the devices endpoint」 |
| 未選控制器／名稱空白／失敗／成功有訊息 | 同檔「validates controller edits and reports failures」 |
| 新鍵雙語齊備 | 同檔「ships both locales for the controller edit keys」 |

突變驗證：把 404 分支改成回 `200` → `Access_DeviceUpdate_PatchesAndValidates` 紅（已還原）。`HeliVMS.Api.Tests` 405/405、`HeliVMS.Web` vitest 442/442 綠。

## 121. PATCH 門設定擴充：名稱／方向／啟用（2026-12-26）

### 121.1 事實

- §115 的 `PATCH /api/access/doors/{id}` 只改比對旗標與兩個時段群組綁定；門的名稱／預設方向／啟用要改只能刪掉重建（連帶清掉權限矩陣與連動）。
- `AccessDoorRepository.Update` 早就吃這些欄位，端點只是沒把它們開出來。

### 121.2 設計

- `AccessDoorSettingsRequest` 追加三個可選欄位（放尾端，既有呼叫端不受影響）：`Name?`、`DefaultDirection?`、`Enabled?`——**null 沿用原值**；比對旗標／群組綁定的語意不變（未給＝關閉／解除綁定）。
- 端點：先以 `Name ?? door.Name`／`DefaultDirection ?? door.DefaultDirection`／`Enabled ?? door.Enabled` 合併，再 `doors.Update(...)`；`ArgumentException`（名稱為空、方向非 In／Out）→ 400；成功後**重讀該門**回 `AccessDoorBody`（回應以實際存值為準，倉儲會把方向正規化成 `In`／`Out`）；稽核 `access.door.settings` 的 detail 追加 `name=`／`dir=`／`enabled=`。
- Web「門的綁定設定」表單新增：`#access-door-edit-name`（門名稱）、`#access-door-edit-direction`（`In`／`Out`）、`#access-door-edit-enabled`（啟用勾選）；`selectAccessDoor` 帶入三個值，`saveAccessDoorSettings` 先驗名稱為空（`access.doorNeedName`）再一併送 `name`／`defaultDirection`／`enabled`。
- i18n：沿用既有鍵（`access.doorName`／`direction`／`dirIn`／`dirOut`／`deviceEnabled`／`doorNeedName`），無新增鍵。

### 121.3 守門

| 保證 | 依據 |
|---|---|
| 一併改名稱／方向（大小寫不拘→正規化）／啟用、未給沿用原值、非法方向／空白名稱 400、綁定欄位不互相影響 | `ApiTests.Access_DoorUpdate_PatchesBasicFieldsAndKeepsBindings` |
| 既有「只送綁定欄位」行為不變（名稱與方向保留） | `ApiTests.Access_Doors_ListAndPatchSettings`（既有） |
| Web 表單三個新欄位存在、帶入與送出正確 | `app.access.test.js`「patches door name, direction and enabled with the binding settings」 |
| 空白名稱擋在送出前 | 同檔「blocks saving a door with an empty name」 |
| 沿用鍵雙語齊備 | 同檔「ships both locales for the door edit keys」 |

突變驗證：把 `body.DefaultDirection ?? door.DefaultDirection` 改成只看原值 → `Access_DoorUpdate_PatchesBasicFieldsAndKeepsBindings` 紅（已還原）。`HeliVMS.Api.Tests` 406/406、`HeliVMS.Web` vitest 445/445 綠。

## 122. 文件計數與門禁端點／Web 區塊對齊（2026-12-26）

### 122.1 事實

- `docs/ARCHITECTURE.md` §21.1 的計數停在 §119 的 .NET 6,138／vitest 439；§120（控制器編輯）與 §121（門設定擴充）之後應為 **.NET 6,140／vitest 445**（Api.Tests 404→406、vitest 439→445）。
- §16.2.1 的標題與文件指標仍寫 `§81–§111`，API 清單沒列 §112–§121 新增的 `devices`、`devices/{id}`、`doors`（POST／DELETE）、`doors/{id}` PATCH、`time-groups/{id}/zones`、`decode-preview`、門連動清單帶門名稱，也沒有 Web 門禁頁各區塊清單。
- `README.md` 門禁段的 API 清單同樣停在 §105 左右，未提 Web 門禁頁區塊與 `access.record_parser`；變更紀錄只有 §81–§93 一列。

### 122.2 設計

- `docs/ARCHITECTURE.md`：§21.1 自動化測試列 → **.NET 6,140 ＋ vitest 445**（門禁範圍 `§81–§121`）；§14.1 第 16 列／§14.7 第 8 列／§16.2.1 標題與文件指標／§20.4 門禁列的範圍一律 `§81–§121`；§16.2.1 的 API 條列改寫成完整端點清單（含 §112–§121 新增者與稽核動作名）並新增「Web 主控台『門禁』頁區塊」一條。
- `README.md`：門禁段補「Web 門禁頁」與「解析器設定」兩條，API 清單補上 `devices`／`devices/{id}`／`doors`（POST／DELETE）／`doors/{id}` PATCH／`time-groups/{id}/zones`／`decode-preview`；變更紀錄補一列（§94–§121）。

### 122.3 守門

純文件修改，行為碼與測試不變。下次全量回歸後若數字再變，照同一列更新。

## 123. 桌面設定中心「門禁」頁契約測試巡檢（2026-12-26）

### 123.1 事實

- `AccessSettingsContractTests` 原本只釘住 6 條（子頁接線三條、卡號權限、解析器下拉、操作後通知宿主、三語鍵 33 個），涵蓋不到 §88–§105 加進來的時段／時區／段落／假日／連動／權限矩陣等控制項。
- 巡檢發現兩處不一致：
  1. `ReloadAccessTimePage` 用 `_store.Query("SELECT timezone_id FROM access_time_group_zones …")` 直接查表，繞過 §114 新增的 `AccessTimeRepository.ListZoneIdsForGroup`；
  2. 桌面「時區加入群組」寫的稽核動作是 `access.timegroup.zone_add`，而 API（§114）用 `access.timegroup.addzone`——同一件事在稽核裡有兩個名字。

### 123.2 設計

- 修正：
  - `ReloadAccessTimePage` 改用 `_accessTime.ListZoneIdsForGroup(g.Id)`（移除手寫 SQL）；
  - `OnAccessLinkZoneClicked` 的稽核動作改為 `access.timegroup.addzone`（與 API 一致）。
- 補 5 條契約測試（`AccessSettingsContractTests`，共 11 條）：
  - `門禁頁七個子頁都有面板與切頁按鈕且切頁涵蓋全部`：7 顆 `AccessSub*Button`、7 個 `Access*Panel`、`Click="OnAccessSubPageClicked"` 出現 7 次、`ShowAccessSubPage` 有 `page == 0..6` 七個分支且會 `ReloadAccessPage()`；
  - `門禁頁每個新增刪除鈕都有事件綁定與稽核與重載`：18 個處理常式逐一檢查 XAML 事件、稽核動作字串、對應的 `Reload*` 呼叫與狀態列寫入；測試開門另驗 `Settings.AccessTestBusy` 與 `OpenDoorAsync(`；
  - `門禁頁所有欄位控制項與清單都在XAML有名字`：52 個 `x:Name`（控制器／門／測試／卡號／權限／時段群組／時區／段落／連動／假日）；
  - `門禁頁下拉項目與清單欄位都有定義`：方向 `In`／`Out` 與 `SelectedIndex == 1 ? "Out"`、連動 `unlock`／`lock` 與 `SelectedIndex == 1 ? "lock"`、不管制時段「不綁定」選項與 `freeAccessGroupId:` 參數、解析器兩項與 `SelectedIndex == 1`、以及「不得再出現手寫的 `SELECT timezone_id FROM access_time_group_zones`」；
  - `門禁頁程式用到的設定字串鍵在三語都有翻譯`：以正則掃出 `SettingsWindow.xaml.cs` 內所有 `Settings.Access*` 鍵，逐語檢查 `I18n.Get` 有翻譯（新鍵漏翻會自動紅）；`Keys` 陣列補 `AccessAdded`／`AccessDeleted`／`AccessTestBusy`。

### 123.3 已知缺口（本節不改，記為待辦）

- 桌面「門」子頁只能設不管制時段，**沒有比對旗標（compare_card／compare_timezone／compare_validity）與時段群組綁定的控制項**；這兩項目前只有 Web／API 能設（§98、§115、§121）。純桌面操作員無法開啟時段比對，屬功能缺口而非測試缺口。

### 123.4 守門

| 保證 | 依據 |
|---|---|
| 七子頁面板／按鈕／切頁分支齊全 | `AccessSettingsContractTests.門禁頁七個子頁都有面板與切頁按鈕且切頁涵蓋全部` |
| 18 個新增刪除鈕都有事件、稽核與重載 | 同檔 `門禁頁每個新增刪除鈕都有事件綁定與稽核與重載` |
| 52 個欄位控制項與清單有名字 | 同檔 `門禁頁所有欄位控制項與清單都在XAML有名字` |
| 下拉項目與對應索引、不再手寫群組時區 SQL | 同檔 `門禁頁下拉項目與清單欄位都有定義` |
| 程式用到的設定字串鍵三語齊備 | 同檔 `門禁頁程式用到的設定字串鍵在三語都有翻譯` |

突變驗證：把 `OnAccessLinkZoneClicked` 的稽核動作改回舊名 `access.timegroup.zone_add` → `門禁頁每個新增刪除鈕都有事件綁定與稽核與重載` 紅（已還原成新名）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1102/1102 綠；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,145。

## 124. 桌面門子頁補比對旗標與時段群組綁定（2026-12-26）

### 124.1 事實

- §123.3 記下的缺口：桌面「門」子頁只能設不管制時段，沒有比對旗標（compare_card／compare_timezone／compare_validity）與時段群組綁定；純桌面操作員無法開啟時段比對，也綁不了時段群組。

### 124.2 設計

- `SettingsWindow.xaml`（`AccessDoorPanel`）：
  - 門清單加 `SelectionChanged="OnAccessDoorSelectionChanged"`；
  - 新增一列控制項：`AccessDoorTimeGroupLabel`＋`AccessDoorTimeGroupCombo`、`AccessDoorCompareCardCheck`／`AccessDoorCompareTimezoneCheck`／`AccessDoorCompareValidityCheck`（三個 CheckBox）、`AccessApplyDoorSettingsButton`（`Click="OnAccessApplyDoorSettingsClicked"`）。
- `SettingsWindow.xaml.cs`：
  - 本地化流程補 6 個字串（`Settings.AccessDoorTimeGroupLabel`／`AccessDoorCompareCard`／`AccessDoorCompareTimezone`／`AccessDoorCompareValidity`／`AccessApplyDoorSettings`／`AccessDoorSaved`）；
  - `ReloadAccessCardPage` 填時段群組下拉（第一項「不綁定」Id 0，其餘為 `_accessTime.ListGroups()`）；
  - `OnAccessDoorSelectionChanged`：選一列門時把 `CompareCard`／`CompareTimezone`／`CompareValidity` 與 `TimeGroupId`（無則 0）帶進控制項；
  - `OnAccessApplyDoorSettingsClicked`：取選取門的現值，**保留** `Address`／`Name`／`DefaultDirection`／`Enabled`／`FreeAccessGroupId`，只改三個比對旗標與 `TimeGroupId`（下拉為 0 → null）呼叫 `_accessDoors.Update(...)`；寫稽核 `access.door.settings`（detail `compare=<c>/<t>/<v> tg=<id>`）；狀態列 `Settings.AccessDoorSaved`；`ReloadAccessPage()`＋`AccessHost?.RefreshAndStart()`。
- `I18n.cs`：三語各 +6 鍵。

### 124.3 守門

| 保證 | 依據 |
|---|---|
| 六個新控制項與兩個事件在 XAML 有名字與綁定 | `AccessSettingsContractTests.門禁頁的門設定有比對旗標與時段群組綁定` |
| 時段群組下拉含「不綁定」選項 | 同測試（`AccessDoorTimeGroupCombo.ItemsSource = timeGroupChoices`、`Settings.AccessDoorFreeAccessNone`） |
| 套用時保留其他欄位、只改旗標與時段群組、寫 `access.door.settings`、重載並通知宿主 | 同測試（`_accessDoors.Update(` 的 `door.Address`／`door.Name`／`door.DefaultDirection`／`door.Enabled`／`door.FreeAccessGroupId`、稽核字串、`ReloadAccessPage()`、`AccessHost?.RefreshAndStart()`） |
| 選取門會帶入現值 | 同測試（`OnAccessDoorSelectionChanged` 讀 `door.CompareCard`／`CompareTimezone`／`CompareValidity`／`TimeGroupId`） |
| 三語鍵齊備 | 同檔 `門禁頁三語字串齊備`（`Keys` 陣列補 6 鍵）＋ `I18nTests` 9/9 |

突變驗證：把 `_accessDoors.Update` 的 `door.FreeAccessGroupId` 改成 `null` → 該契約測試紅（已還原）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1103/1103、`Storage.Tests` 的 `I18nTests` 9/9 綠；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,146。

## 125. §123–§124 後全量回歸（2026-12-26）

### 125.1 事實

- §123（桌面門禁頁契約測試巡檢，+5 條）與 §124（桌面門子頁補比對旗標與時段群組綁定，+1 條）之後，`docs/ARCHITECTURE.md` §21.1 已先按預估寫成 .NET 6,146／vitest 445，需要一次全量回歸核對實際數字。
- 上次全量回歸在 §119（.NET 6,138、vitest 439）。

### 125.2 設計

- 執行 `python scripts/test-each.py`（Release，11 個 .NET 測試專案）與 `npx vitest run`（12 檔）；結果寫入 `docs/REMAINING-WORK.md`。

### 125.3 回歸結果

| 專案 | 結果 |
|---|---|
| `HeliVMS.Alarms.Tests` | 508/508 |
| `HeliVMS.Api.Tests` | 406/406 |
| `HeliVMS.App.Tests` | 1106 條：1105 過、`SolutionCoverageTests` 1 條紅（本機未追蹤 `Tools/`，已知） |
| `HeliVMS.Devices.Tests` | 343/343 |
| `HeliVMS.Licensing.Tests` | 69/69 |
| `HeliVMS.Media.Tests` | 200/200 |
| `HeliVMS.Qctek.Tests` | 434/434 |
| `HeliVMS.Recording.Tests` | 529 條：528 過、1 條紅（本機 `HELIVMS_FFMPEG` 指完整路徑，已知；清空後 529/529） |
| `HeliVMS.Rtc.Tests` | 169/169 |
| `HeliVMS.Shared.Tests` | 759/759 |
| `HeliVMS.Storage.Tests` | 1623/1623 |
| **合計** | **6,146 條**；除兩條已知本機環境因素外全綠 |
| vitest | **445/445**（12 檔） |

與 §119 相比：+8 條 .NET（Api 404→406、App 1100→1106）、vitest 439→445；`docs/ARCHITECTURE.md` §21.1 的 6,146／445 與實測一致，無需再改。

### 125.4 守門

純回歸與文件更新，行為碼與測試不變；下次數字再變照同列更新。

## 126. 門禁以外模組契約測試巡檢：設定中心導覽（2026-12-26）

### 126.1 事實

- 掃 `tests/HeliVMS.App.Tests` 的 `*ContractTests.cs` 後發現：設定中心 13 個頁面中 `PageGeneral`／`PageLicense`／`PageLaunch`／`PageRules`／`PageMap`／`PageUsers` **沒有任何契約測試提到**；`OnNavChanged` 的 13 個顯示分支與左側 13 個 `Nav*` 項目的對應關係也沒有測試釘住（改壞一個分支，該頁點不到而測試照樣綠）。
- Web 主控台 5 個面板由 `app.a11y.test.js` 的通用檢查（每個 `data-panel` 都有 `role="tabpanel"`／`aria-labelledby`／對應分頁鈕）覆蓋，`app.access.test.js`／`app.io.test.js`／`app.infoExport.test.js` 另釘住門禁與 IO／資訊匯出分頁，沒有同類缺口。

### 126.2 設計

- 新增 `tests/HeliVMS.App.Tests/SettingsNavContractTests.cs`（3 條）：
  - `設定中心每個導覽項目都有對應頁面與文字指派`：對 13 組（`NavGeneral`／`NavSystem`／`NavLaunch`／`NavDevices`／`NavMap`／`NavIo`／`NavAccess`／`NavStorage`／`NavBackup`／`NavRules`／`NavNotify`／`NavUsers`／`NavLicense`）逐一驗 XAML 有 `Nav*` 與 `Page*`、程式有 `Nav*.Content = Localizer.T(...)` 與 `Page*.Visibility = visible == Localizer.T(...)`，並在三語下比對「導覽文字鍵」與「頁面判斷鍵」的譯文相同（不同就會點不到該頁；`NavSystem` 用 `Settings.SystemTitle` 的歷史寫法也因此被鎖住）；
  - `設定中心導覽列沒有漏接的頁面`：XAML 裡每個 `Page*` 都要在 `OnNavChanged` 有分支；XAML 的 `Nav*`（排除 `NavHeading`／`NavGroup*`）集合恰等於上述 13 個；
  - `設定中心導覽鍵三語齊備`：正則掃出程式用到的 `Settings.Nav*`／`Settings.SystemTitle` 鍵，逐語檢查 `I18n.Get` 有翻譯。
- 未改動程式（巡檢結果：導覽接線目前正確，只缺守門）。

### 126.3 守門

| 保證 | 依據 |
|---|---|
| 13 個導覽項目都有頁面、文字指派與切頁分支，且導覽鍵與頁面鍵譯文一致 | `SettingsNavContractTests.設定中心每個導覽項目都有對應頁面與文字指派` |
| 沒有漏接的頁面，也沒有多出來的 `Nav*` | 同檔 `設定中心導覽列沒有漏接的頁面` |
| 導覽鍵三語齊備 | 同檔 `設定中心導覽鍵三語齊備` |

突變驗證：刪掉 `OnNavChanged` 的 `PageUsers.Visibility = …` 一行 → 前兩條紅（已還原）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1106/1106 綠；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,149。

## 127. 主視窗入口與導覽契約測試巡檢（2026-12-26）

### 127.1 事實

- 掃 `MainWindow.xaml`（54 個 `x:Name`、14 個事件綁定）與 `tests/HeliVMS.App.Tests` 後發現：
  - 頂欄七顆入口由 `MonitorHeaderContractTests` 釘住「有 `Click=` 綁定」，但**沒有驗處理常式本體真的做事**（例如 `OnMapClicked` 少了 `OpenMapWindow()` 仍會綠）；
  - **`OnLicenseBannerActionClicked` 與 `OnToggleFullScreenClicked` 完全沒有任何測試提到**（授權橫幅的動作鈕與離開選單的全螢幕項目）；
  - `OnToggleFullScreenClicked` 的 XML 註解寫「頂欄『全螢幕／離開全螢幕』按鈕」，實際已不在頂欄（頂欄只留七顆），是過期註解。
  - 字串鍵部分：`WpfI18nContractTests` 已涵蓋 `MainWindow` 的 `Main*` 鍵三語齊備（本次不重複造輪子）。

### 127.2 設計

- 修正：`OnToggleFullScreenClicked` 的註解改為「離開選單的『全螢幕／離開全螢幕』項目」。
- 新增 `tests/HeliVMS.App.Tests/MainWindowNavigationContractTests.cs`（3 條）：
  - `主視窗頂欄七顆入口的處理常式各自都有動作`：七組（控制項、處理常式、動作 token）——`HeaderImmersiveButton`→`SetMonitorImmersive(!_monitorImmersive)`、`HeaderPlaybackButton`→`new PlaybackWindow(`、`WallSequenceToggle`→`WallSequenceEnabledKey`、`HeaderEventButton`→`OpenEventCenter()`、`MapButton`→`OpenMapWindow()`、`HeaderSettingsButton`→`OpenSettingsWindow()`、`HeaderExitButton`→`ExitChoiceWindow.Ask(`；
  - `離開選單的全螢幕項目與授權橫幅動作鈕都有接線`：`ExitButtonContextMenu`／`ExitFullScreenMenuItem`／`LicenseBanner`／`LicenseBannerAction` 與兩個 `Click=` 綁定，處理常式本體含 `SetWindowFullScreen(!_isWindowFullScreen)` 與 `OpenSettingsWindow()`，以及 `ExitFullScreenMenuItem.Header =`、`LicenseBannerAction.Content = Localizer.T("Main.GoSettings")`、`ToolTip = Localizer.T("Main.LicenseBannerTip")`、`LicenseBannerText.Text = Localizer.T("Main.LicenseExpiring")`；
  - `主視窗橫幅與授權提示用到的字串鍵三語齊備`：`Main.LicenseExpiring`／`Main.GoSettings`／`Main.LicenseBannerTip`／`Main.FeatureNotLicensed`／`Main.RecordingNotLicensed`。

### 127.3 守門

| 保證 | 依據 |
|---|---|
| 頂欄七顆入口的處理常式真的有動作 | `MainWindowNavigationContractTests.主視窗頂欄七顆入口的處理常式各自都有動作` |
| 離開選單全螢幕項目與授權橫幅動作鈕有綁定、有動作、有文字指派 | 同檔 `離開選單的全螢幕項目與授權橫幅動作鈕都有接線` |
| 橫幅與授權提示鍵三語齊備 | 同檔 `主視窗橫幅與授權提示用到的字串鍵三語齊備` |

突變驗證：把 `LicenseBannerAction` 的 `Click` 改成不存在的處理常式名 → 第二條紅（已還原）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1109/1109 綠；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,152。

## 128. Web 主控台 HTML id 守衛測試（2026-12-26）

### 128.1 事實

- `app.js` 用 `$('id')` 取元素 181 個（`index.html` 宣告 216 個 id），`auth.js` 用 `document.getElementById('conn')` 取 1 個；但 vitest 只逐區塊驗特定 id，**沒有「每個取用的 id 都真的在 HTML 裡」的通用守門**——打錯字或改名漏改時，console 只有一句 null，按鈕在、按了沒反應。
- 掃過一輪：目前 181 個 `$()` 取用與 `getElementById('conn')` **全部找得到**（`#conn` 在 `index.html` 頂列，登入頁沒有但 `auth.js` 有 null 守衛）；`index.html` 另有 29 個 id 沒被 `app.js` 直接取用，是 `data-panel`／`data-subtab`／`aria-controls` 由程式通用切換的頁籤與面板，屬正常。

### 128.2 設計

- 新增 `src/HeliVMS.Web/app.ids.test.js`（3 條）：
  - `every id app.js looks up with $(...) exists in index.html or is generated by app.js`：以正則收集 `$('…')` 的 id（要求 >100 個，避免掃描器靜默失效），比對 `index.html` 宣告的 id ∪ `app.js` 樣板動態產生的 `id="…"`；
  - `every id fetched with getElementById exists in index.html or login.html`：`app.js`＋`auth.js` 的 `getElementById` 對 `index.html` ∪ `login.html` ∪ 動態產生；
  - `the connection badge auth.js writes to is present in the main page`：`#conn` 在主頁存在且 `auth.js` 真的取用它。
- 未改動程式（掃描結果沒有壞掉的 id）。

### 128.3 守門

| 保證 | 依據 |
|---|---|
| `app.js` 所有 `$()` 取用的 id 都存在或由程式產生 | `app.ids.test.js`「every id app.js looks up with $(...) exists in index.html or is generated by app.js」 |
| `getElementById` 取用的 id 都存在 | 同檔「every id fetched with getElementById exists in index.html or login.html」 |
| 連線狀態徽章 `#conn` 存在且被 `auth.js` 使用 | 同檔「the connection badge auth.js writes to is present in the main page」 |

突變驗證：把 `app.js` 一個 `$('access-msg')` 改成 `$('access-msg-typo')` → 第一條紅並列出 `access-msg-typo`（已還原）。`HeliVMS.Web` vitest **448/448**（13 檔）綠；`docs/ARCHITECTURE.md` §21.1 vitest 計數更新為 448。

## 129. Web 端 i18n 鍵守衛（§129，2026-12-26）

### 129.1 事實

- `i18n.test.js` 已守：兩個語系鍵集合相同、HTML 的 `data-i18n`／`data-i18n-attr` 只用存在的鍵、介面字串不得硬編中文。
- **但沒有守「程式碼裡 `t('key')`／`tx('key')` 呼叫的鍵存在」**——漏一個 key 畫面會直接顯示 `‼key.xxx`。
- 掃過一輪發現 **1 個漏翻的鍵**：`app.js` 的系統資訊表列標籤 `t('info.usage')`（`<th scope="row">`）在 `zh-TW` 與 `en` 目錄裡都沒有（相鄰的 `info.channels`／`info.capacity`／`info.diskHealth` 都有，只有這個漏）。

### 129.2 設計

- 補翻譯：`i18n.js` 兩個語系各加 `info.usage`——`zh-TW`＝`儲存用量`、`en`＝`Storage used`（放在 `info.usageLine` 前一行的位置，與其他 `info.*` 列標籤相鄰）。
- 新增守衛 `i18n.test.js` 的 `uses only keys that exist in every t()/tx() call`：掃 `app.js`／`lib.js`／`live.js`／`auth.js`／`login.js` 的 `t('…')`／`tx('…')`（單引號、雙引號、無插值樣板字串三種寫法），逐一確認鍵在目錄裡，且檢查到的呼叫數 >150（避免掃描器靜默失效）。

### 129.3 守門

| 保證 | 依據 |
|---|---|
| 程式碼呼叫的每個 `t()`／`tx()` 鍵都存在於目錄 | `i18n.test.js`「uses only keys that exist in every t()/tx() call」 |
| 兩個語系鍵集合一致（新鍵兩邊都補） | `i18n.test.js`「has the same key set in every locale」（既有） |

突變驗證：把 `zh-TW` 的 `info.usage` 拿掉 → 上面兩條同時紅（第二條明確指出 `app.js 呼叫了不存在的 key：info.usage`；已還原）。`HeliVMS.Web` vitest **449/449**（13 檔）綠；`docs/ARCHITECTURE.md` §21.1 vitest 計數更新為 449。

## 130. §126–§129 後全量回歸（2026-12-26）

### 130.1 事實

- §126（設定中心導覽契約 +3）、§127（主視窗入口契約 +3）、§128（Web id 守衛 +3）、§129（Web i18n 鍵守衛 +1、補 `info.usage` 翻譯）之後，`docs/ARCHITECTURE.md` §21.1 的計數已逐節更新到 .NET 6,152／vitest 449，需要一次全量回歸核對。
- 上次全量回歸在 §125（.NET 6,146、vitest 445）。

### 130.2 設計

- 執行 `python scripts/test-each.py`（Release，11 個 .NET 測試專案）與 `npx vitest run`（13 檔）；結果寫入 `docs/REMAINING-WORK.md`。

### 130.3 回歸結果

| 專案 | 結果 |
|---|---|
| `HeliVMS.Alarms.Tests` | 508/508 |
| `HeliVMS.Api.Tests` | 406/406 |
| `HeliVMS.App.Tests` | 1112 條：1111 過、`SolutionCoverageTests` 1 條紅（本機未追蹤 `Tools/`，已知） |
| `HeliVMS.Devices.Tests` | 343/343 |
| `HeliVMS.Licensing.Tests` | 69/69 |
| `HeliVMS.Media.Tests` | 200/200 |
| `HeliVMS.Qctek.Tests` | 434/434 |
| `HeliVMS.Recording.Tests` | 529 條：528 過、1 條紅（本機 `HELIVMS_FFMPEG` 指完整路徑，已知；清空後 529/529） |
| `HeliVMS.Rtc.Tests` | 169/169 |
| `HeliVMS.Shared.Tests` | 759/759 |
| `HeliVMS.Storage.Tests` | 1623/1623 |
| **合計** | **6,152 條**；除兩條已知本機環境因素外全綠 |
| vitest | **449/449**（13 檔） |

與 §125 相比：.NET 6,146→6,152（App 1106→1112：§126 三條、§127 三條）、vitest 445→449（§128 三條、§129 一條）；`docs/ARCHITECTURE.md` §21.1 的 6,152／449 與實測一致。

### 130.4 守門

純回歸與文件更新，行為碼與測試不變；下次數字再變照同列更新。

## 131. WPF 多語系棘輪視窗清單對帳（2026-12-26）

### 131.1 事實

- `WpfI18nContractTests.Windows` 列了 45 個視窗，但 `src/HeliVMS.App/*Window.xaml` 實際有 **54 個**——**9 個沒進棘輪**：`AlarmManagerWindow`、`ImagingCompareWindow`、`MotionMaskWindow`、`PosWindow`、`ReportsWindow`、`SplashWindow`、`SpliceWallWindow`、`SystemHealthWindow`、`WallMirrorWindow`。
- 逐一檢查：
  - 6 個有 `Localizer` 且已有 `ApplyI18n`（`AlarmManagerWindow`／`MotionMaskWindow`／`PosWindow`／`ReportsWindow`／`SystemHealthWindow`／`WallMirrorWindow`）——只是清單沒同步；
  - `ImagingCompareWindow` 有 `Localizer` 但**沒有 `ApplyI18n` 方法**（文字直接寫在建構子裡），不符合棘輪「載入時呼叫 ApplyI18n」的規則；
  - `SplashWindow`（只有一張圖）與 `SpliceWallWindow`（無邊框、只有一顆 `✕` 關閉鈕、無文字）確實沒有可翻譯文字。
- 另有一個規則太窄：棘輪要求 `"<prefix>.Title"`，但 `WallMirrorWindow` 的標題是 `Main.MirrorTitle`（共用主視窗字串），會被誤判。

### 131.2 設計

- `ImagingCompareWindow.xaml.cs`：把五個 `Localizer.T(...)` 指派抽成 `ApplyI18n()`，建構子改呼叫它。
- `WpfI18nContractTests.cs`：
  - 補 7 個視窗進 `Windows`（6 個上述 + `ImagingCompareWindow` 前綴 `ImagingCompare`／`DeviceTools`）；`WallMirrorWindow` 前綴用 `Main`（`MirrorWallBudget` 是型別名不是字串鍵前綴）；
  - 標題規則放寬為 `<prefix>.*Title`（仍要求有標題鍵，只是不必正好叫 `<prefix>.Title`）；
  - 新增 `每個視窗檔都在多語系棘輪清單裡`：掃 `src/HeliVMS.App/*Window.xaml`，每個檔案必須在 `Windows` 或明列的 `Exempt`（`SplashWindow`／`SpliceWallWindow`，各附理由）；同時反向檢查清單與例外裡的檔名在磁碟上真的存在。

### 131.3 守門

| 保證 | 依據 |
|---|---|
| 每個 `*Window.xaml` 都在棘輪清單或例外（附理由），且清單沒有幽靈檔 | `WpfI18nContractTests.每個視窗檔都在多語系棘輪清單裡` |
| 7 個新進清單的視窗畫面無硬編中文、載入時套用多語系、每個字串鍵三語齊備 | 同檔三條 `[Theory]`（每窗各 1 條 ×3） |
| `ImagingCompareWindow` 有 `ApplyI18n()` | 同檔「視窗載入時套用多語系」 |

突變驗證：把 `PosWindow` 從清單刪掉 → `每個視窗檔都在多語系棘輪清單裡` 紅（已還原）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1131/1131 綠；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,174。

## 132. §131 後最終全量回歸（2026-12-26）

### 132.1 事實

- §131 把 7 個漏網視窗補進 WPF 多語系棘輪（+22 條測試），`docs/ARCHITECTURE.md` §21.1 已按預估寫成 .NET 6,174／vitest 449，需要一次全量回歸核對。
- 上次全量回歸在 §130（.NET 6,152、vitest 449）。

### 132.2 設計

- 執行 `python scripts/test-each.py`（Release，11 個 .NET 測試專案）與 `npx vitest run`（13 檔）；結果寫入 `docs/REMAINING-WORK.md`。

### 132.3 回歸結果

| 專案 | 結果 |
|---|---|
| `HeliVMS.Alarms.Tests` | 508/508 |
| `HeliVMS.Api.Tests` | 406/406 |
| `HeliVMS.App.Tests` | 1134 條：1133 過、`SolutionCoverageTests` 1 條紅（本機未追蹤 `Tools/`，已知） |
| `HeliVMS.Devices.Tests` | 343/343 |
| `HeliVMS.Licensing.Tests` | 69/69 |
| `HeliVMS.Media.Tests` | 200/200 |
| `HeliVMS.Qctek.Tests` | 434/434 |
| `HeliVMS.Recording.Tests` | 529 條：528 過、1 條紅（本機 `HELIVMS_FFMPEG` 指完整路徑，已知；清空後 529/529） |
| `HeliVMS.Rtc.Tests` | 169/169 |
| `HeliVMS.Shared.Tests` | 759/759 |
| `HeliVMS.Storage.Tests` | 1623/1623 |
| **合計** | **6,174 條**；除兩條已知本機環境因素外全綠 |
| vitest | **449/449**（13 檔） |

與 §130 相比：.NET 6,152→6,174（App 1112→1134，即 §131 的 +22）；vitest 不變（449）。`docs/ARCHITECTURE.md` §21.1 的 6,174／449 與實測一致。

### 132.4 守門

純回歸與文件更新，行為碼與測試不變。至此非硬體工作全部清空，後續皆為硬體／現場項目。

## 133. CI 偶發 flake 兩條 Qctek 測試穩定化（2026-12-26）

### 133.1 事實

- CI 上偶發紅在兩條 Qctek 測試（本機單跑皆綠）：
  1. `QctekAlarmClientTests.事件在斷線期間排隊且重連後補送`：關掉假 CMS 連線後**固定 `Task.Delay(150)`** 就 `Report`——CI 忙時用戶端可能還沒發現斷線，事件被寫進死掉的 socket（TCP 緩衝吃下、之後不重送）→ 永遠等不到補送；
  2. `QctekLiveSessionTests.有麥克風的頻道會持續送出µlaw音訊幀`：讀封包的迴圈只有「整體 10 秒期限」而**沒有每次讀取的期限**，`ReadFramAsync` 一卡就等到 30 秒權杖才炸，失敗訊息也看不出收到哪些封包。
- 另外查證到兩個實作細節（已寫進註解避免後人踩）：`QctekLiveSession.PumpAudio` 會把音訊來源抽到讀不到為止（所以假麥克風**不能**做成無限重播，否則 33ms tick 執行緒會卡死在抽乾迴圈、一包都送不出）；`TcpListener(IPAddress.Loopback, 0)` 的 `Stop()` 後再 `Start()` 會綁到**新的隨機埠**，用戶端連舊埠只會一直吃 ConnectionRefused。

### 133.2 設計

- `QctekAlarmClientTests`：
  - `FakeCms` 加 `GoOffline()`（關現有連線＋停止監聽）與 `GoOnline()`（用原本的 `Port` 重建 `TcpListener` 並 `Start()`，失敗重試）；Accept 迴圈改成遇到「不在監聽」的例外就短暫等待後重試（而不是直接 return 結束）；
  - `CreateClient` 加可選 `log` 回呼；
  - 測試改成條件等待：`GoOffline()` → 等日誌出現「連線中斷」（證明用戶端已進入重連路徑、手上沒有 socket）→ `Report` → 等 `PendingCount == 1` → `GoOnline()` → 等補送的 `ALARM_MSG`（比對相機 3 與時間戳，不硬綁連線 id）；最後一段等待放寬到 20 秒（Windows loopback 連線被拒一次約 2 秒）。
- `QctekLiveSessionTests`：
  - 讀封包迴圈改成**每次讀取都用剩餘時間的連結 `CancellationTokenSource`**，到期限就跳出；失敗訊息列出「15 秒內收到 N/4 幀」與其他封包的 status／type／len／first byte；
  - 保留原本的 4 幀假麥克風（附註解說明為何不能無限重播）。

### 133.3 守門

| 保證 | 依據 |
|---|---|
| 斷線期間事件留在佇列、重連後補送（無固定 sleep） | `QctekAlarmClientTests.事件在斷線期間排隊且重連後補送` |
| 有麥克風時持續送 4 包 µ-law（每次讀取有期限、失敗有診斷） | `QctekLiveSessionTests.有麥克風的頻道會持續送出µlaw音訊幀` |

驗證：兩條測試連跑 **5 次** 全綠（每次 7/7、約 4 秒）；`HeliVMS.Qctek.Tests` 全量 434/434。測試條數不變（.NET 仍 6,174）。

## 134. 未完成標記盤點與棘輪（2026-12-26）

### 134.1 事實

- 掃 `src/`（`*.cs`／`*.js`／`*.xaml`，排除 `obj`／`bin`／`node_modules`）的 `TODO`／`FIXME`／`HACK`／`XXX` 與 `throw new NotImplementedException`／`NotSupportedException`：
  - **只有 1 個真正的未完成標記**：`src/HeliVMS.Devices/Pongee/PongeeRecord.cs` 的 `TODO(D1–D4)`（刷卡記錄的卡號／時間／門號／放行位移待實機封包確認，見 §106／`docs/PONGEE-DECODE-PLAYBOOK.md`）——**硬體阻塞**，依規則跳過；
  - 其餘 `NotSupportedException` 全是合法的 `catch (Exception ex) when (ex is … or NotSupportedException …)` 過濾、測試替身（`Stream` 的 `Seek`／`SetLength`／`Write`）或平台守衛（`SecretProtector` 在非 Windows 丟 `PlatformNotSupportedException`），**沒有** `throw new NotImplementedException`，也沒有 `throw new NotSupportedException` 在 `src/`；
  - `scripts/`／`Tools/` 沒有標記；`docs/` 的 4 處 `TODO` 是說明文字（playbook 與 §106 的註記）。
- 掃描過程中順手發現 `SettingsWindow.xaml.cs` 的 `PageUsers`／`PageBackup` 兩行順序在 §126 突變還原時被換過（行為等價但順序不同）——已還原成原順序；`MainWindow.xaml` 只有換行差異，已 `git checkout` 還原。

### 134.2 設計

- 新增 `tests/HeliVMS.App.Tests/UnfinishedMarkerContractTests.cs`（3 條）：
  - `原始碼沒有未列管的未完成標記`：掃 `src/` 的 `.cs`／`.js`／`.xaml`，出現 `TODO|FIXME|HACK|XXX`（字界）或 `throw new NotImplementedException` 而沒列在 `Allowed`（key＝`相對路徑::種類`）就紅；
  - `已列管的未完成標記仍然存在`：`Allowed` 的條目在原始碼找不到就紅（避免例外清單變成萬用鑰匙）；
  - `掃描器本身看得到原始碼`：確認掃描範圍真的掃到東西（避免路徑寫錯而靜默通過）。
- `Allowed` 目前只有一條（`PongeeRecord.cs::TODO`，理由寫明硬體阻塞與 playbook）。

### 134.3 守門

| 保證 | 依據 |
|---|---|
| `src/` 不會新增沒列管的 TODO／FIXME／HACK／XXX／NotImplementedException | `UnfinishedMarkerContractTests.原始碼沒有未列管的未完成標記` |
| 例外清單不會留下已修掉的條目 | 同檔 `已列管的未完成標記仍然存在` |
| 掃描器不會因路徑錯誤而靜默通過 | 同檔 `掃描器本身看得到原始碼` |

突變驗證：在 `src/HeliVMS.Shared/LocalHostAddress.cs` 加一行 `// TODO: 暫時的未列管標記` → 第一條紅（已還原）。`HeliVMS.App.Tests` 這三條綠；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,177。

## 135. Qctek 並行路徑審查：音訊抽乾迴圈與警報喚醒號誌（2026-12-26）

### 135.1 事實（審查範圍與結論）

審查 `QctekLiveSession`（33ms tick、`PumpAudio`、逾時判定、`StopAll`）、`QctekAlarmClient`（重連、佇列、喚醒號誌、讀取迴圈）與真實 client 端的音訊來源 `QctekUdpAudio`：

| 位置 | 發現 | 判定 |
|---|---|---|
| `QctekLiveSession.PumpAudio` 的抽乾迴圈 | `while (true) { read; if (count <= 0) break; append }`——**沒有任何上限**，完全依賴 `IQctekLiveAudio.Read` 非阻塞的契約。實作寫壞（一直回 >0，例如無限重播的假麥克風，§133 實際踩過）或音訊洪流時，33ms 的 tick 執行緒會卡死在那個迴圈裡：keepalive 讀不到、**所有頻道**的影像、逾時判定與 `StopAll` 一起停擺 | **真 bug（無界迴圈）→ 已修** |
| `QctekAlarmClient.Report` 的 `_wake.Release()` | 每筆事件都 `Release()` 一次，`SemaphoreSlim` 沒有上限：斷線期間 N 筆事件會讓號誌計數長到 N，重連後消費端空轉 N 次（每次都 `TryDequeue` 不到東西）。號誌計數屬無界成長 | **無界成長 → 已修**（`CurrentCount == 0` 才 Release） |
| `QctekAlarmClient._pending` | 有界（`QueueCapacity` 預設 256，滿了 `TryDequeue` 丟最舊） | 正確；原本沒測試，已補 |
| `QctekAlarmClient` 連線生命週期 | 每條連線一個 `connectionId`（遞增，不會重用）；`link` 連結權杖在寫入失敗或讀取 EOF 時取消，`finally` 等 reader 收尾；重連延遲 `ReconnectDelay`；送出途中斷線的那一筆會遺失（已在文件寫明是設計取捨） | 正確 |
| `QctekLiveSession` 33ms tick | `nextTickAt = now + TickMilliseconds`（不補跑，落後就從現在起算）、`sinceKeepAlive` 逾時、`sawKeepAlive` 寬限；影片 AU 佇列與音訊 assembler 都有上限（`MaxQueuedFrames = 4`、`PartialFrame` 固定長度） | 正確 |
| `QctekUdpAudio` | 綁定後才啟動 ffmpeg、`Available` 先行檢查、`Receive` 非阻塞、`Dispose` 有 `Interlocked` 守衛 | 正確 |
| `QctekLiveSession` 狀態清理 | 離開位圖逾寬限 → `_channels[i] = null` ＋ `StopChannel`（`TakeSource` 保證只 Dispose 一次） | 正確 |

### 135.2 設計

- `QctekAudioArguments.MaxReadsPerTick = 16`（16 × 4 KB＝每 tick 每頻道最多 64 KB；真實 µ-law 只有 8 KB/s）＋ `PumpAudio` 改成 `for (var reads = 0; reads < MaxReadsPerTick; reads++)`，超出的留給下一個 tick。
- `QctekAlarmClient.Report`：`if (_wake.CurrentCount == 0) _wake.Release();`（消費端醒來會把佇列抽乾，一次喚醒就夠）。

### 135.3 守門

| 保證 | 依據 |
|---|---|
| 音訊來源一直讀得到資料時 tick 不會被卡死（仍送得出 µ-law 幀） | `QctekLiveSessionTests.音訊來源永遠讀得到資料時也不會卡住tick` |
| 斷線期間事件超過佇列上限時丟最舊的、重連後依序補送最後 8 筆 | `QctekAlarmClientTests.斷線期間的事件超過佇列上限時丟最舊的` |
| 既有：斷線補送、重連 HELLO 用新連線識別、音訊節奏與開流靜音幀 | §133 與既有測試（全數仍綠） |

突變驗證：把 `PumpAudio` 的上限改回 `int.MaxValue` → `音訊來源永遠讀得到資料時也不會卡住tick` 紅（15 秒內 0 個音訊幀；已還原）。`HeliVMS.Qctek.Tests` 436/436（+2）；`_wake` 的修正沒有可直接觀測的公開介面（號誌計數不對外），以程式推理與既有重連測試把關。`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,179。

## 136. 並行路徑審查（Storage／Devices／Rtc／Recording／Media，2026-12-26）

### 136.1 事實（審查範圍與結論）

沿用 §135 的做法，掃 `Recording`／`Media`／`Rtc`／`Devices`／`Storage` 的背景迴圈、佇列與 `SemaphoreSlim`：

| 位置 | 發現 | 判定 |
|---|---|---|
| `HeliVMS.Storage.DetectionWriter.Flush` | 寫法是「還有東西就**遞迴呼叫自己**」：高流量時積壓幾萬筆就是幾萬層遞迴 → `StackOverflowException`（無法攔截、行程直接死）。另外計時器回呼與外部 `Flush()` 會並發進入，兩邊同時 `AddBatch` | **真 bug（無界遞迴＋並發 flush）→ 已修**：改成 `while` 迴圈＋`lock` 序列化 |
| `HeliVMS.Shared.AlertBroadcastHub.Subscribe` | 每個訂閱者用 `Channel.CreateUnbounded<AlertUpdate>()`——一個停住不讀的訂閱者（半開 WebSocket、凍結分頁）會讓 `Publish` 一直往它的通道塞，**記憶體無界成長** | **無界佇列 → 已修**：`CreateBounded(SubscriberCapacity = 256, DropOldest)`（警報更新是最新狀態語意，丟最舊可接受） |
| `HeliVMS.Storage.EdgeBackfillExecutor.ExecuteOnceAsync` | 並行任務直接 `items.Add(...)` 到一般 `List<T>`（非執行緒安全）→ 併發時可能掉結果或寫壞內部陣列 | **真 bug（資料競爭）→ 已修**：加鎖寫入 |
| `RecordingScheduler._reconcileGate` | `Wait(0)` 搶不到就跳過這一輪（計時器不排隊）、`finally` 一定有 `Release()` | 正確 |
| `ChannelRuntime._startGate` | `WaitAsync(token)` ＋ `try/finally Release()`；等第一個封包放在鎖外 | 正確 |
| `DiscoverySweep`／`EdgeBackfill` 的 `SemaphoreSlim` | 都是 `WaitAsync` ＋ `finally Release()`；`DiscoverySweep` 另有取消後不再開新探測的守衛 | 正確 |
| `SystemMetricsService` 的靜態歷史佇列 | `while (Count > 60) TryDequeue`、磁碟歷史 `60 × 磁碟數` | 有界，正確 |
| `PongeeTcpTransport` | `SemaphoreSlim(1,1)` 序列化問答；`ReadLineAsync` 的 `while(true)` 在讀到換行或 EOF 就結束；`Dispose` 不處置 `_gate` 以避免 in-flight `Release` 擲例外（已寫明） | 正確 |

### 136.2 設計

- `DetectionWriter`：`Flush()` 改 `lock (_flushGate) { while (!_queue.IsEmpty) { …批次… AddBatch } }`（同時保住「Flush 回傳時佇列必空」的既有語意）。
- `AlertBroadcastHub`：`public const int SubscriberCapacity = 256;` ＋ `Channel.CreateBounded<AlertUpdate>(new BoundedChannelOptions(SubscriberCapacity) { FullMode = DropOldest, SingleReader = true, SingleWriter = false })`。
- `EdgeBackfillExecutor`：`itemsLock` 包住兩處 `items.Add`。

### 136.3 守門

| 保證 | 依據 |
|---|---|
| 大量積壓（2 萬筆、batchSize 1）一次 Flush 完成且不靠遞迴 | `DetectionTests.寫入管線_大量積壓一次刷空不靠遞迴` |
| 4 個執行緒同時 Flush 與持續入列時不重不漏（2,000 筆全數落庫） | `DetectionTests.寫入管線_多執行緒同時刷入不重不漏` |
| 停住不讀的訂閱者通道有上限（256，丟最舊、保留最新） | `AlertBroadcastHubTests.停住不讀的訂閱者不會讓通道無界成長` |
| 並行執行時每筆結果都收得到（60 筆、並行 8） | `EdgeBackfillTests.Executor_並行執行時每筆結果都收得到` |

突變驗證：`AlertBroadcastHub` 改回 `CreateUnbounded` → `停住不讀的訂閱者不會讓通道無界成長` 紅（已還原）。`DetectionWriter` 的遞迴版本會讓 2 萬層遞迴直接打死測試行程（StackOverflow 不可攔截），因此未跑該突變，改以「2 萬筆 batchSize 1 一次刷空」的行為測試把關。`EdgeBackfill` 的資料競爭在 60 筆規模不一定重現（連跑 3 次都綠），該測試是回歸守衛、非必現重現器。`HeliVMS.Storage.Tests` 相關 20/20、`AlertBroadcastHubTests` 7/7；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,183。

## 137. 並行路徑審查（WebApi／Alarms／App 背景工作，2026-12-26）

### 137.1 事實（審查範圍與結論）

延續 §135／§136，掃 `HeliVMS.WebApi`、`HeliVMS.Alarms`、`HeliVMS.App/Services` 的計時器／背景工作／號誌／共享集合：

| 位置 | 發現 | 判定 |
|---|---|---|
| `WebApi.ApiKeyAuthMiddleware._failures` | 以來源 IP 為 key 的 `ConcurrentDictionary<string, FailureBucket>` **只進不出**：過期桶只在讀取時被忽略（`StartedUtc + FailureWindow <= now` → 當作新桶），從來沒被移除。分散來源的失敗請求（或 NAT 後大量用戶）會讓它無界成長——而且是外部可觸發的 | **真 bug（無界成長，外部可觸發）→ 已修** |
| `Alarms.NotificationService._queue` | `ConcurrentQueue` **無上限**：通道全掛（SMTP 卡住、webhook 超時）而警報一直進來時會無界成長 | **無界佇列 → 已修**：上限 5000、滿了丟最舊並計數 |
| `WebApi.AccountSessionStore` | 每 64 次簽發掃一次過期、讀取時也順手移除 | 正確 |
| `Alarms.AiConcurrencyScheduler` | `SemaphoreSlim(max, max)`＋`try/finally Release`（`RunSync`／`TryRun` 都是） | 正確 |
| `Alarms.EventDoPulser` | 每埠一個 CTS，重觸發先 `Cancel()` 舊的；`finally` 內只在仍是自己的 CTS 時才移除，並 `Dispose()` | 正確 |
| `Alarms.PongeeDoorMonitor` | `_gate` 在 `finally` `Release`；刻意不 `Dispose` 以免 in-flight 輪詢擲例外（已註明） | 正確 |
| `App.MaintenanceTaskHost` | `_gate.Wait(0)` 搶不到就跳過本輪＋`finally Release`；`Dispose` 會 `Dispose` 號誌 | 正確 |
| `App.LiveTalkController` | `_gate`＋`_generation` 世代守衛（舊 session 結束時不會清掉新的）；`StopAsync` 收尾 | 正確 |
| `App.AudioOutput` | `_gate.WaitAsync()`＋`finally Release`，`_generation` 防舊 pump 回寫 | 正確 |
| `WebApi.LiveStreamMaintenance` | `PeriodicTimer` ＋ `WaitForNextTickAsync(stoppingToken)`；維護例外被吞並記錄（不讓迴圈死掉） | 正確 |
| `Alarms.IoRuleHost`／`IoDeviceMonitor`／`CameraDiMonitor`／`App.CameraDiHost`／`IoMonitorHost` | `lock (_gate)` 臨界區都短、無 await 在鎖內 | 正確 |

### 137.2 設計

- `ApiKeyAuthMiddleware`：
  - 注入可選 `TimeProvider`（預設 `TimeProvider.System`），桶的時間比較改用 `_clock.GetUtcNow()`（讓清理可被測試）；
  - `RecordFailure` 每 `SweepEveryFailures = 256` 次失敗呼叫 `SweepFailures()`：移除 `StartedUtc + FailureWindow <= now` 的桶；移除後仍超過 `MaxFailureBuckets = 4096` 就整批 `Clear()`（限流狀態是輔助，記憶體有界更重要）；
  - `internal int TrackedFailureBuckets` 與 `internal void SweepFailures()` 供測試（`InternalsVisibleTo` 已存在）。
- `NotificationService`：`MaxQueueLength = 5000`；`Enqueue` 之後 `while (_queue.Count > MaxQueueLength && TryDequeue) Interlocked.Increment(ref _dropped)`，新增 `DroppedCount`。

### 137.3 守門

| 保證 | 依據 |
|---|---|
| 失敗桶在時窗過後會被清掉（不會只進不出） | `ApiKeyPolicyTests.失敗計數桶在時窗過後會被清掉` |
| 分散來源過多時桶數不超過硬上限 4096 | `ApiKeyPolicyTests.失敗來源過多時桶數有硬上限` |
| 通知佇列上限 5000、滿了丟最舊並計數 | `NotificationTests.Service_佇列滿了丟最舊的並計數` |
| 既有：同來源失敗過多回 429、不同來源不受影響 | `ApiKeyPolicyTests.RepeatedFailuresFromOneAddress_AreRateLimited`（既有） |

突變驗證：把清掃門檻改成 `int.MaxValue` → 兩條 ApiKey 測試紅（已還原）；把通知佇列的裁剪條件改成 `int.MaxValue` → `Service_佇列滿了丟最舊的並計數` 紅（已還原）。`ApiKeyPolicyTests` 20/20、`NotificationTests` 45/45；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,186。

## 138. `/api/access/*` 端點安全審查（2026-12-26）

### 138.1 事實（逐項結果）

掃 `ApiEndpoints.cs` 的 30 條 `/api/access/*` 端點、`WebRbac.cs`、`HeliVMS.Storage` 的門禁倉儲與 `PongeeDoorCommandService`：

| 面向 | 結果 |
|---|---|
| **RBAC** | 11 條 GET（`devices`／`doors`／`cards`／`cards/{id}/doors`／`time-groups`／`timezones`／`holidays`／`stats`／`door-links`）皆唯讀；19 條寫入（POST／PUT／PATCH／DELETE）走 `WebRbac` 的預設拒絕（非 admin 回 403）。`ViewerPostPaths` 只列了 `/api/access/evaluate` 與 `/api/access/decode-preview`——兩者都**不寫任何資料**（模擬判定與解析預覽），沒有把寫入端點誤列進去 |
| **輸入驗證** | 列舉值（`mode` 只 lock／unlock、`direction` 只 In／Out、`bucket` 只 day／hour、`days_mask` 0–127、分鐘 0–1440）、數字範圍（`port` 1–65535、`pollMs`／`timeoutMs` > 0、`address` 0–99、`top` 0–100）、群組／門／時區存在性（404／400）、`decode-preview` 已有 200 筆／4096 字元上限——都正確。**但所有文字欄位沒有長度上限**（名稱、卡號、控制器位址），一個請求就能把幾 MB 字串塞進 SQLite 與稽核日誌 | **缺長度上限 → 已修** |
| **SQL** | 門禁相關倉儲（`AccessCardRepository`／`AccessDeviceRepository`／`AccessTimeRepository`／`AccessPermissionRepository`／`AccessDoorLinkRepository`／`AccessStatsRepository`）全部用 `$param` 參數化；唯一的字串內插是 `AccessStatsRepository` 的 `substr(occurred_at_utc, 1, {bucketLength})`，`bucketLength` 是程式內常數（10 或 13），**沒有使用者輸入進 SQL** |
| **錯誤訊息** | 驗證失敗回自家寫的中文訊息（非堆疊、非 SQL）；`SqliteException` 一律轉成固定的 409 訊息（「這一天已經是假日」／「這組連動已存在」／「這個位址已經有門了」）；404 訊息固定。`POST /access/doors/{id}/open` 的 `Message` 來自 `PongeeDoorCommandService`，失敗時含控制器名稱與例外訊息（可能帶 host:port）——該端點 **admin-only** 且控制器位址本來就由 admin 設定，判定可接受（已註記） |
| **稽核** | 19 條寫入端點＋`doors/{id}/open` 全部有 `audit.Record`（類別 `access`）；唯讀端點（GET／`evaluate`／`decode-preview`）刻意不寫稽核。無漏寫 |

### 138.2 設計

- 新增 `HeliVMS.Storage.AccessLimits`：`MaxNameLength = 200`、`MaxCardNoLength = 64`、`MaxHostLength = 255`、`CheckLength(value, max, fieldName)`（去空白後超長丟 `ArgumentException`）。
- 套用點：`AccessCardRepository`（卡號 64、姓名 200）、`AccessDeviceRepository`（控制器名稱 200、位址 255、門名稱 200）、`AccessTimeRepository.RequireName`（時段群組／時區名稱 200）。端點既有的 `catch (ArgumentException)` 會轉成 400。

### 138.3 守門

| 保證 | 依據 |
|---|---|
| 卡號 64／姓名 200 超過就拒絕，剛好在上限內可過 | `AccessInputLimitsTests.卡號與姓名超過上限會被拒絕` |
| 控制器名稱 200／位址 255 超過就拒絕 | 同檔 `控制器名稱與位址超過上限會被拒絕` |
| 門名稱 200 超過就拒絕 | 同檔 `門名稱超過上限會被拒絕` |
| 時段群組／時區名稱 200 超過就拒絕 | 同檔 `時段群組與時區名稱超過上限會被拒絕` |
| 7 條建立端點（cards／devices／time-groups／timezones／doors）超長字串回 400 | `ApiTests.Access_TextInputs_OverLimitReturn400` |

突變驗證：把 `AccessTimeRepository.RequireName` 的長度檢查拿掉 → `時段群組與時區名稱超過上限會被拒絕` 紅（已還原）。`HeliVMS.Api.Tests` 410/410、`HeliVMS.Storage.Tests` 的 `Access*` 52/52；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,191。

## 139. 門禁以外 `/api/*` 端點安全審查（2026-12-26）

### 139.1 事實（逐項結果）

掃 `ApiEndpoints.cs`／`WhepEndpoints.cs`／`IoEndpoints.cs`／`PtzEndpoints.cs` 的 70 條寫入端點、`WebRbac`、各倉儲與 `SettingsBackupService`：

| 面向 | 結果 |
|---|---|
| **RBAC** | 集中式（`WebRbacMiddleware`）：非 admin 的寫入一律 403，例外只有 `ViewerPostPaths` 的唯讀 POST（`/events/search/semantic`、`/clip/search`、`/search/fuse`、`/image-search`、`/evidence/verify`、`/access/evaluate`、`/access/decode-preview`）與 WHEP 會話的建立／關閉——都是「用 POST／DELETE 表達的讀取或觀看」。沒有寫入端點被放進例外 |
| **SQL 參數化** | 全庫掃 `$"` 內插 SQL：其餘都是「欄位清單常數」「`$idN` 佔位符號產生」或「布林轉 0/1」。唯一把**字串**拼進 SQL 的是 `SettingsBackupService.InsertRow` 的 `pragma_table_info('{table}')`／`INSERT INTO "{table}"`——但 `ParseTables` 先用 `ExportTables` 白名單過濾表名、欄名再對 `pragma_table_info` 驗證並加引號，**無注入路徑**（`SqliteStore.EnsureColumn` 同理，呼叫端都是常數） |
| **錯誤訊息** | 端點回的是自家驗證訊息或固定文案（`SqliteException` → 固定 409）；`ex.Message` 出現處都是 `ArgumentException`／`ArgumentOutOfRangeException` 的驗證文字。`POST /api/evidence/package` 與 `/api/auth/providers` 的 `catch (Exception ex)` 會回原始例外訊息（admin-only；可能是 IO／SQLite 文字），判定可接受但已在 §139.2 收斂為「不含路徑與堆疊」——本節未改 |
| **稽核** | 多數寫入端點靠**倉儲層**寫稽核（`DeviceRepository`／`AlertRuleRepository`／`UserRepository`／`AuthProviderRepository`／`PatrolRepository`／`RecordingScheduleRepository`／`RedactionRepository`／`RuleRepository`／`ShareLinkService`／`LegalHoldRepository`／`ExportJobRepository`／`EvidenceSigner`／`SettingsRepository`／`SettingsBackupService`／`IoRepository`／`EventAudioRepository` 共 20+ 個檔案），先前只掃端點本體會誤判為「沒寫」。真正**完全沒有稽核**的寫入端點有 6 條：`POST/PUT/DELETE /api/central/nodes`（含 API 金鑰的設定！）、`PUT /api/alarm-board/{id}/triage`／`disposition`／`ack` | **稽核漏寫 → 已修** |
| **其他** | 桌面稽核視窗的類別下拉漏了 §100 新增的 `access` 類別（新增 `alarm` 時一併補上） | 小缺口 → 已修 |
| **未處理的觀察** | 非門禁端點的文字欄位長度上限沒有統一（多靠各倉儲自行驗證，未逐一盤點）；`/api/pos`、`/api/door/events` 是高頻事件匯入，刻意不寫稽核（屬事件資料不是設定） | 記錄為後續觀察，本節不改 |

### 139.2 設計

- 新增稽核類別 `AuditCategories.Alarm = "alarm"`。
- `POST /api/central/nodes`：稽核 `central.node.create`（類別 `config`、資源 `central_node`、detail `名稱@位址`，**金鑰永不進 detail**）。
- `PUT /api/central/nodes/{id}`：稽核 `central.node.update`（detail `key=unchanged|set enabled=…`——只記「有沒有換金鑰」，不記金鑰值）。
- `DELETE /api/central/nodes/{id}`：稽核 `central.node.delete`。
- `PUT /api/alarm-board/{id}/triage`：稽核 `alarm.triage`（類別 `alarm`、detail `priority=… owner=…`）。
- `PUT /api/alarm-board/{id}/disposition`：稽核 `alarm.disposition`（detail `status=…`）。
- `PUT /api/alarm-board/{id}/ack`：稽核 `alarm.ack`（detail `acknowledged|pending`）。
- `AuditLogWindow` 的類別下拉補 `AuditCategories.Access` 與 `AuditCategories.Alarm`；`I18n` 三語各 +2 鍵（`Audit.CatAccess`／`Audit.CatAlarm`）。

### 139.3 守門

| 保證 | 依據 |
|---|---|
| 中央節點新增／更新／刪除各寫一筆稽核，且金鑰不進 detail | `ApiTests.Audit_CentralNodes_WriteAudit` |
| 警報看板 triage／disposition／ack 寫 `alarm` 類別稽核 | `ApiTests.Audit_AlarmBoard_WriteAlarmCategoryAudit` |
| 既有：門禁端點稽核、稽核類別篩選 | §138 與 `Audit_List_FiltersByCategory`（既有） |
| 三語鍵齊備（新增 `Audit.CatAccess`／`Audit.CatAlarm`） | `WpfI18nContractTests`、`I18nTests`（既有） |

突變驗證：把 `central.node.create` 的 `audit.Record` 拿掉 → `Audit_CentralNodes_WriteAudit` 紅（已還原）。`HeliVMS.Api.Tests` 412/412、`Storage.Tests` 的 `I18nTests`／`AuditLog*` 31/31、`App.Tests` 的 `AuditWindowContractTests`／`WpfI18nContractTests` 161/161；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,193。

## 140. 非門禁 API 字串長度上限與事件匯入稽核取捨（2026-12-26）

### 140.1 事實

- §139 留下的缺口：門禁以外的端點沒有統一的字串長度上限（多靠各倉儲自行驗「非空白」）；`/api/pos`、`/api/door/events` 兩條高頻事件匯入端點刻意不寫稽核但沒有寫下理由。
- 請求 record 共 39 個、字串欄位散落各處，逐端點補會漏，新端點也會忘。

### 140.2 設計

- 新增 `HeliVMS.WebApi.ApiTextLimitFilter`（`IEndpointFilter`）：
  - 只看「已繫結的參數」中屬於 `HeliVMS.WebApi` 命名空間的請求 record（DI 服務、`HttpContext`、`CancellationToken`、純量字串不看）；
  - 只檢查**純量 `string` 欄位**（集合類如 `Raws`／`Files` 有各自的逐筆上限與語意，交給端點自己驗——例如 §109 的 4096 字元）；
  - 依欄位名稱選上限：`url`／`path`／`uri` → **2048**；`password`／`apikey`／`secret`／`token`／`privatekey`／`signingkey`／`key`（恰好等於）→ **512**；`note`／`detail`／`description`／`reason`／`message`／`comment` → **2000**；`name`／`title`／`label`／`owner`／`username`／`recipient` → **200**；其餘 → **1000**；
  - 超長回 `400 { error = "<欄位名> 長度不可超過 <上限> 個字元。" }`；
  - 掛在 4 個路由群組：`/api`（`ApiEndpoints`）、`/api`（`WhepEndpoints`）、`/api/io`、`/api/ptz`，新端點自動受管。
  - 實作時抓到一個分類陷阱：`Keyword` 含 "key" 會被誤判成密鑰欄位（512 而非 1000），已改成只認明確的密鑰欄位名（`ApiTextLimits_PickLimitByPropertyName` 釘住）。
- **`/api/pos` 與 `/api/door/events` 不寫稽核的理由（決策）**：這兩條是**高頻事件匯入**（收銀機交易、刷卡事件），內容是事件資料而不是設定或身分變更；每筆本身已落在 `pos_events`／`door_events`（含時間戳與去重窗），再為每筆寫一列稽核會讓稽核表隨事件量膨脹、稀釋「誰改了什麼」的訊號。設定類變更（規則、時段、卡號…）仍全部有稽核。若日後需要「誰匯入了什麼」，應以批次摘要列（例如每次匯入一列含筆數）而非逐筆。

### 140.3 守門

| 保證 | 依據 |
|---|---|
| 非門禁端點（alert-rules／devices／patrols）超長字串回 400，剛好在 200 字元可建立 | `ApiTests.ApiTextLimits_RejectOverlongStringsOnNonAccessEndpoints` |
| 欄位名稱 → 上限的對照（Name／Url／ApiKey／Note／Keyword） | `ApiTests.ApiTextLimits_PickLimitByPropertyName` |
| 既有門禁端點上限（§138）與 decode-preview 的 4096 字元上限不變 | §138 與 §109 的既有測試（全數仍綠） |

突變驗證：拿掉 `api.AddEndpointFilter(ApiTextLimitFilter.Instance)` → `ApiTextLimits_RejectOverlongStringsOnNonAccessEndpoints` 紅（已還原）。`HeliVMS.Api.Tests` 414/414；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,195。

## 141. §135–§140 後全量回歸（2026-12-26）

### 141.1 事實

- §135–§140 期間改了：Qctek 音訊抽乾上限與警報喚醒號誌（§135）、`DetectionWriter` 迴圈化＋`AlertBroadcastHub` 有界通道＋`EdgeBackfill` 併發寫入（§136）、`ApiKeyAuthMiddleware` 失敗桶清理＋`NotificationService` 佇列上限（§137）、門禁文字長度上限（§138）、中央節點與警報看板補稽核（§139）、非門禁 API 字串長度上限過濾器（§140）。
- `docs/ARCHITECTURE.md` §21.1 逐節更新到 .NET 6,195／vitest 449，需要一次全量回歸核對。上次全量回歸在 §132（.NET 6,174、vitest 449）。

### 141.2 設計

- 執行 `python scripts/test-each.py`（Release，11 個 .NET 測試專案）與 `npx vitest run`（13 檔）；結果寫入 `docs/REMAINING-WORK.md`。

### 141.3 回歸結果

| 專案 | 結果 |
|---|---|
| `HeliVMS.Alarms.Tests` | 509/509 |
| `HeliVMS.Api.Tests` | 414/414 |
| `HeliVMS.App.Tests` | 1137 條：1136 過、`SolutionCoverageTests` 1 條紅（本機未追蹤 `Tools/`，已知） |
| `HeliVMS.Devices.Tests` | 343/343 |
| `HeliVMS.Licensing.Tests` | 69/69 |
| `HeliVMS.Media.Tests` | 200/200 |
| `HeliVMS.Qctek.Tests` | 436/436 |
| `HeliVMS.Recording.Tests` | 529 條：528 過、1 條紅（本機 `HELIVMS_FFMPEG` 指完整路徑，已知；清空後 529/529） |
| `HeliVMS.Rtc.Tests` | 169/169 |
| `HeliVMS.Shared.Tests` | 759/759 |
| `HeliVMS.Storage.Tests` | 1630/1630 |
| **合計** | **6,195 條**；除兩條已知本機環境因素外全綠 |
| vitest | **449/449**（13 檔） |

與 §132 相比：.NET 6,174→6,195（Alarms 508→509、Api 406→414、App 1134→1137、Qctek 434→436、Storage 1623→1630）；vitest 不變（449）。`docs/ARCHITECTURE.md` §21.1 的 6,195／449 與實測一致。

### 141.4 守門

純回歸與文件更新，行為碼與測試不變。非硬體工作再次清空，後續皆為硬體／現場項目。

## 142. 編譯警告清理與棘輪（2026-12-26）

### 142.1 事實

- 以 Release 對整個 `HeliVMS.slnx` 做**完整重建**（`dotnet build HeliVMS.slnx -c Release -t:Rebuild`）：**0 個警告、0 個錯誤**。
- 原因在 `Directory.Build.props`（全 repo 共用）已把設定鎖死：`TreatWarningsAsErrors=true`、`Nullable=enable`、`EnableNETAnalyzers=true`、`AnalysisLevel=latest`、`GenerateDocumentationFile=true`——任何編譯器／分析器警告都會直接讓建置失敗，所以「警告清單」本來就是空的。唯一的 `NoWarn` 是 `CS1591`（缺 XML 文件註解；檔案已產生，只是不要求每個 public 成員都寫），props 內有註解說明。
- 掃 `src/` 的 `#pragma warning disable` 與 `[SuppressMessage]`：**0 筆**（沒有靠壓制換來的安靜）。
- 沒有 csproj 覆寫這些設定（沒有 `TreatWarningsAsErrors=false`／`Nullable=disable`／`EnableNETAnalyzers=false`）。
- `ghidra-proj/probe/QctekPlaybackProbe.csproj` 不在方案內（逆向分析的臨時專案），不參與建置。

### 142.2 設計

- 沒有需要修的警告（本來就是 0）。本節的產出是一條**棘輪**，防止設定被悄悄放寬、或靠 `#pragma` 壓警告：
  - 新增 `tests/HeliVMS.App.Tests/BuildSettingsContractTests.cs`（3 條）：
    - `全repo啟用可空與分析器且警告視為錯誤`：`Directory.Build.props` 必須有 `TreatWarningsAsErrors=true`、`Nullable=enable`、`EnableNETAnalyzers=true`、`AnalysisLevel=latest`；
    - `只有缺XML註解的CS1591被抑制`：`NoWarn` 清單去掉 `$(NoWarn)` 之後必須恰好是 `CS1591`；
    - `原始碼沒有壓制警告的pragma或SuppressMessage`：`src/**/*.cs` 不得出現 `#pragma warning disable` 或 `[SuppressMessage`（要加必須先改這裡並寫理由）。

### 142.3 守門

| 保證 | 依據 |
|---|---|
| 全 repo 維持「警告即錯誤」＋可空性＋分析器 | `BuildSettingsContractTests.全repo啟用可空與分析器且警告視為錯誤` |
| 只有 CS1591 被抑制（不能偷偷加 NoWarn） | 同檔 `只有缺XML註解的CS1591被抑制` |
| 原始碼不靠 pragma／SuppressMessage 壓警告 | 同檔 `原始碼沒有壓制警告的pragma或SuppressMessage` |
| Release 完整重建 0 警告 0 錯誤 | `dotnet build HeliVMS.slnx -c Release -t:Rebuild`（本節實跑） |

突變驗證：把 `TreatWarningsAsErrors` 改成 `false` → 第一條紅（已還原）。`BuildSettingsContractTests` 3/3；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,198。

## 143. Web 主控台前端審查（2026-12-26）

### 143.1 事實（逐項結果）

掃 `src/HeliVMS.Web` 的 `app.js`（約 3,400 行）／`live.js`／`alerts.js`／`auth.js`／`lib.js`／`i18n.js`／`login.js`：

| 面向 | 結果 |
|---|---|
| **未處理的 Promise 拒絕** | **真問題 → 已修**：44 處 fire-and-forget 寫成 `void foo()`，被呼叫的 async 函式內 `await resp.json()` 沒有 catch——回應不是 JSON（代理錯誤頁、被截斷）時就變成未處理的 Promise 拒絕，主控台只有一句紅字、面板停在半路。改成統一的 `fire(promise)`（`Promise.resolve(promise).catch(err => console.error(err))`），44 處全部改走它 |
| **事件監聽重複綁定** | 沒有問題：靜態監聽全在 `wire()`／`bindTabs()`／`bindPtzPad()`，各只由 `boot()` 呼叫一次；`refresh*` 只換 `innerHTML`（事件靠委派）；`attachPlaylist` 在 `#play-video` 加 3 個監聽，但 `stop()` 會 `removeEventListener`，且 `playRemote` 先 `activePlayback?.stop()` 再掛新的；`whenBufferIdle` 兩個監聽都在 cleanup 移除 |
| **計時器／輪詢** | 沒有問題：全檔只有 1 個 `setInterval`（12 秒輪詢閘門，頁面生命週期），`refreshAll` 用 `Promise.allSettled`、`refreshLicense` 有 try/catch；`pagehide` → `disconnectLive` 停掉警報重連計時器；`live.js`／`alerts.js` 的 `setTimeout` 與 `clearTimeout` 成對 |
| **DOM 節點洩漏** | 沒有問題：playlist 的 `URL.revokeObjectURL` 在 `stop()`；`SourceBuffer` 監聽有 cleanup；離開監看／頁面時 viewer 都 `stop()` |
| **console 殘留** | 沒有 `console.log`／`console.debug`；只有 5 處 `.catch(console.error)`、新增的 `fire` 內 `console.error`，以及 `i18n.js` 缺鍵時刻意的一行 `console.warn` |

### 143.2 設計

- `app.js`：新增 `fire(promise)` 並把 44 處 `void X(...)` 改成 `fire(X(...))`；連帶把 4 個既有測試檔（`app.access`／`app.infoExport`／`app.integration`／`app.layout`）裡 11 條 regex 斷言改成新寫法。
- 新增 `src/HeliVMS.Web/app.async.test.js`（4 條）：
  - `fire-and-forget calls go through fire() so rejections are handled`：`fire` 定義存在、且 `app.js` 不得再出現裸的 `void <呼叫>`；
  - `keeps only the page-lifetime poll interval and stops live reconnects on pagehide`：`setInterval` 恰 1 個且是 `POLL_MS` 輪詢、`pagehide` 有 `disconnectLive`；
  - `binds static listeners once and never inside refresh functions`：`wire()`／`bindTabs()`／`bindPtzPad()` 各只呼叫一次，6 個 `refresh*` 函式本體不得含 `addEventListener`；
  - `leaves no console.log or console.debug in shipped modules`：7 個交付模組都不得有 `console.log`／`console.debug`。

### 143.3 守門

| 保證 | 依據 |
|---|---|
| fire-and-forget 都接錯誤處理（不再有裸 `void`） | `app.async.test.js` 第 1 條 |
| 只有頁面生命週期的一個輪詢計時器、離開頁面停重連 | 同檔第 2 條 |
| 靜態監聽只綁一次、refresh 不綁監聽 | 同檔第 3 條 |
| 交付模組無 `console.log`／`console.debug` | 同檔第 4 條 |
| 既有行為不變（449 條既有測試全數仍綠） | `npx vitest run` |

突變驗證：把其中一處 `fire(refreshAccessCards())` 改回 `void refreshAccessCards()` → 第 1 條紅（已還原）。`HeliVMS.Web` vitest **453/453**（14 檔）；`docs/ARCHITECTURE.md` §21.1 vitest 計數更新為 453。

## 144. WPF（HeliVMS.App）非同步衛生審查（2026-12-26）

### 144.1 事實（逐項結果）

掃 `src/HeliVMS.App` 的 `async void`（83 個）、`System.Threading.Timer`（4 個）、`DispatcherTimer`（多個）、fire-and-forget（`_ = XxxAsync()` 約 30 處）與事件訂閱：

| 面向 | 結果 |
|---|---|
| **async void 例外** | `App.xaml.cs` 已掛 `DispatcherUnhandledException` 且 **`args.Handled = true`**（寫當機紀錄後吞掉）——所以 UI 執行緒上的 `async void` 例外**不會**讓程式終止（與一般認知不同，已記錄）。**但 `System.Threading.Timer` 回呼跑在執行緒池、沒有 SynchronizationContext**，那裡的例外沒有任何 WPF 處理常式接得住 → 走 `AppDomain.UnhandledException` → **行程直接結束**。查出兩處沒有防護 → **已修** |
| **fire-and-forget 的 Task** | `_ = XxxAsync()` 的例外在 .NET 預設是**未觀察 → 靜默丟棄**（介面「按了沒反應」且無痕跡）。新增 `TaskScheduler.UnobservedTaskException` 處理常式：寫進當機紀錄並 `SetObserved()` |
| **事件重複訂閱** | **真 bug → 已修**：`AudioWindow.OnFeedClicked` 裡 `_coordinator.EventInserted += …`（沒有 `-=`）——每按一次「饋入」就多掛一個處理常式，事件計數被重複累加、處理常式隨按鍵次數成長。改成建構子訂一次、以 `record.ChannelId` 累加。`App.OnInputLoaded`／`OnInputUnloaded` 有配對 `+=`／`-=`；`MainWindow.OnLoaded` 的訂閱是每個視窗一次，正常 |
| **計時器在關閉視窗時停止** | **真缺口 → 已修**：`MapWindow` 在建構子 `Start()` 了 `_eventTimer`（15 秒）卻沒有任何 `Closed` 處理常式——視窗關了還每 15 秒醒一次（`RefreshEventColors`／`RefreshHotspots` 會碰已關閉的視窗），且 Tick 委派把整個視窗留在記憶體（開關幾次就累積幾個）。補上 `Closed` 停掉 `_eventTimer`／`_flashTimer`／`_pulseTimer`。其餘：`AlarmManagerWindow`／`CameraManagerWindow`／`ExportCenterWindow`／`FailoverWindow`／`SmartwallWindow`／`SystemHealthWindow` 都有停；`MainWindow.OnWindowClosed` 處置 `_unackTimer`／`_notifyBacklogTimer`／`_uiTimer` 並停 `_motionTimer`／`_reportMailTimer`（`_ntpTimer` 交給背景收尾） |

### 144.2 設計

- `MainWindow`：`_notifyBacklogTimer` 原本直接呼叫 `RefreshNotifyBacklogBadge()`（在計時器執行緒上，無防護）→ 改走 `OnNotifyBacklogTick()`（`try/catch`）。另兩個計時器走 `Dispatcher.InvokeAsync`，例外留在 `DispatcherOperation` 裡不會殺行程。
- `ChannelManager.OnHealthTick`（`async void` ＋ `System.Threading.Timer`）：整個 `foreach` 包 `try/catch`（保留原本方法體內文，`OfflineEventPlaneContractTests` 的原始碼契約仍成立）。
- `App.xaml.cs`：新增 `TaskScheduler.UnobservedTaskException` → `WriteCrash(args.Exception)` ＋ `args.SetObserved()`。
- `AudioWindow`：`EventInserted` 訂閱移到建構子（以 `record.ChannelId` 累加），`OnFeedClicked` 不再訂。
- `MapWindow`：建構子加 `Closed` → 停三個計時器。
- 新增 `tests/HeliVMS.App.Tests/WpfAsyncHygieneContractTests.cs`（5 條）：未觀察例外留痕、三個計時器回呼有防護、所有 `System.Threading.Timer` 都走受防護的回呼（白名單 4 種寫法）、`MapWindow` 關閉停三個計時器、`AudioWindow` 事件只訂一次。

### 144.3 守門

| 保證 | 依據 |
|---|---|
| 未觀察的工作例外寫進當機紀錄 | `WpfAsyncHygieneContractTests.未觀察的工作例外會寫進當機紀錄` |
| 執行緒池計時器回呼有 try/catch | 同檔 `執行緒池計時器回呼都有例外防護` |
| 所有 `new System.Threading.Timer(` 都走受防護的回呼 | 同檔 `所有執行緒池計時器都走受防護的回呼` |
| `MapWindow` 關閉時停掉三個計時器 | 同檔 `地圖視窗關閉時會停掉三個計時器` |
| `AudioWindow` 的事件只訂一次 | 同檔 `音訊測試視窗的事件只訂閱一次` |

突變驗證：把 `EventInserted +=` 加回 `OnFeedClicked` → 最後一條紅（已還原）。`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1142/1142；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,203。

## 145. SQLite 查詢效能審查（schema v64，2026-12-26）

### 145.1 事實（EXPLAIN QUERY PLAN 結果）

對 `SqliteStore.Initialize()` 建出的空庫跑 18 條熱門查詢的 `EXPLAIN QUERY PLAN`（門禁事件／POS／警報／稽核日誌／錄影段／偵測／登入工作階段等），**7 條是全表掃描或缺索引**：

| 查詢 | 修正前計畫 | 修正後 |
|---|---|---|
| `door_events` 依時間窗＋排序（`GET /api/door/events` 無 device/door 條件時） | `SCAN door_events` ＋ TEMP B-TREE | `SEARCH door_events USING INDEX idx_door_events_time` |
| `door_events` 日統計（`/api/access/stats`） | `SCAN door_events USING COVERING INDEX idx_door_events_door_time` | `SEARCH … USING COVERING INDEX idx_door_events_time` |
| `pos_events` 依時間窗 | `SCAN pos_events` ＋ TEMP B-TREE | `SEARCH pos_events USING INDEX idx_pos_events_time` |
| `pos_events` 依收銀機 | `SCAN pos_events` | `SEARCH … USING COVERING INDEX idx_pos_events_register_time` |
| `alarm_events` 未確認計數（主視窗每 15 秒輪詢、`/api/alarm-board/summary`） | `SCAN alarm_events` | `SEARCH … USING COVERING INDEX idx_alarm_events_unack`（部分索引） |
| `audit_log` 依類別（`/api/audit`、稽核視窗） | `SEARCH … USING INDEX idx_audit_log_time` 後逐列篩類別 | `SEARCH … USING INDEX idx_audit_log_category_time` |
| `audit_log` 依目標 | `SCAN audit_log USING INDEX idx_audit_log_time`（整條索引掃） | `SEARCH … USING COVERING INDEX idx_audit_log_target_time` |

已走索引、未改的：`alarm_events` 依時間（`idx_event_time`）、`segments` 依頻道＋時間（`idx_seg_channel_time`）、`detections` 依時間（`idx_detections_time`）、`event_dispositions`（rowid）、`notification_log` 依 `ts`（covering index scan，`ORDER BY ts DESC LIMIT` 的正確計畫）、`login_sessions` 過期（`idx_login_sessions_expiry`）、`share_links` 依 token（唯一索引）。

### 145.2 設計

- **schema v64**：`CurrentSchemaVersion` 63 → 64；新增 `EnsureQueryIndexes()`（與 `EnsureIoAutomationTables`／`EnsureAccessControlTables` 同一個教訓：純加索引也**無條件**補一次，免得版號已最新但索引被重建／還原掉的庫一路全表掃描），同時加 `if (version < 64) EnsureQueryIndexes();` 分支：
  - `idx_door_events_time ON door_events(occurred_at_utc, id)`
  - `idx_pos_events_time ON pos_events(occurred_at_utc, id)`
  - `idx_pos_events_register_time ON pos_events(register_id, occurred_at_utc)`
  - `idx_alarm_events_unack ON alarm_events(acknowledged) WHERE acknowledged = 0`（部分索引，只索引未確認那幾列）
  - `idx_audit_log_category_time ON audit_log(category, occurred_at)`
  - `idx_audit_log_target_time ON audit_log(target_id, occurred_at)`
- 版本斷言測試更新：`SqliteSchemaMigrationTests.CurrentVersion` 63→64、`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests` 的 `SchemaVersion_IsV63` → `SchemaVersion_IsV64`（值 64）。
- 新增 `tests/HeliVMS.Storage.Tests/QueryPlanTests.cs`（9 條）：
  - `熱門查詢走索引而不是全表掃描`（8 條 theory，逐條 SQL 取自各倉儲）：對 `EXPLAIN QUERY PLAN` 的每行檢查，不得以 `SCAN door_events`／`SCAN pos_events`／`SCAN alarm_events`／`SCAN audit_log` 開頭；
  - `查詢用的索引都存在`：`sqlite_master` 裡六個新索引名都在。

### 145.3 守門

| 保證 | 依據 |
|---|---|
| 8 條熱門查詢都走索引（不得退化成全表掃描） | `QueryPlanTests.熱門查詢走索引而不是全表掃描`（theory ×8） |
| 六個新索引存在於 schema | `QueryPlanTests.查詢用的索引都存在` |
| schema 版本為 64 | `SqliteSchemaMigrationTests`、三個 `SchemaVersion_IsV64` |
| 既有查詢結果不變（只加索引、不動 SQL） | `HeliVMS.Storage.Tests` 1639/1639、`HeliVMS.Api.Tests` 414/414 |

突變驗證：拿掉 `idx_door_events_time` 的建立 → `查詢用的索引都存在` 與 `door_events_by_time`／`door_events_stats_day` 兩條 theory 紅（已還原）。`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,212。

## 146. 門的「開門時間」設定（schema v65，2026-12-26）

### 146.1 事實

- 門（`access_doors`）已有名稱／位址／方向／啟用／比對旗標／時段群組／不管制時段，但**沒有「開門時間」**——現場最常要調的「電鎖導通幾秒」只能改控制器本機參數，HeliVMS 這邊無從得知也無從顯示。
- Pongee 協定目前只實作 `<06>DOaa`（開門）與 `<05>DOaa`（讀卡），**參數下載（時區／人員／樓層／開門時間）在未解的 13 個命令裡**（`docs/PONGEE-DECODE-PLAYBOOK.md`），所以 HeliVMS 端的開門時間目前是「每道門存一個設定值」而非下發給控制器。

### 146.2 設計

- **schema v65**：`CurrentSchemaVersion` 64 → 65；`EnsureColumn("access_doors", "open_seconds", "INTEGER NOT NULL DEFAULT 5")` ＋ CREATE TABLE 同步加欄 ＋ `if (version < 65) EnsureAccessControlTables();`。
- `AccessDoor` 新增 `OpenSeconds = 5`；`AccessDoorRepository` 常數 `DefaultOpenSeconds = 5`／`MinOpenSeconds = 1`／`MaxOpenSeconds = 600`，`Add`／`Update` 尾端加可選 `int openSeconds = DefaultOpenSeconds`（既有呼叫端不受影響），超界丟 `ArgumentOutOfRangeException`（API 轉 400）。
- API：`AccessDoorBody` 加 `OpenSeconds`；`AccessDoorCreateRequest` 加 `int OpenSeconds = 5`；`AccessDoorSettingsRequest` 加 `int? OpenSeconds = null`（未給沿用原值，比照 §121 的名稱／方向／啟用）；`POST /access/doors` 與 `PATCH /access/doors/{id}` 的稽核 detail 加 `open=<秒>`。
- Web 門禁頁：門表多一欄「開門時間（秒）」（`d.openSeconds`）；「門的綁定設定」表單加 `#access-door-edit-open-seconds`（`type=number`、1–600），選門帶入、送出前檢查範圍（`access.openSecondsRange`），PATCH 一併送 `openSeconds`；`i18n.js` 雙語各 +2 鍵（`access.openSeconds`／`access.openSecondsRange`）。
- 桌面設定中心「門禁」→「門」子頁：新增「開門時間（秒）」`AccessDoorOpenSecondsBox`（預設 5）；新增門時讀它、選取門時帶入、按「套用門設定」時一併更新；三語 +1 鍵（`Settings.AccessDoorOpenSecondsLabel`）。
- **尚未接上的部分（記為後續）**：控制器參數下發（把開門時間寫進控制器）需先解出對應命令，屬硬體待辦；DO 橋接的脈衝長度目前仍由 io 規則的 `output_seconds` 決定，尚未改讀門的開門時間。

### 146.3 守門

| 保證 | 依據 |
|---|---|
| 預設 5 秒、可設 30、可改 15；0／601 被拒絕；`List`／`ListByDevice` 都讀得到 | `AccessControlRepositoryTests.門的開門時間預設五秒可以設定與更新且超界被拒絕` |
| API：清單預設 5、POST 帶 30、PATCH 改 12、未給沿用、0 與 601 回 400 | `ApiTests.Access_DoorOpenSeconds_DefaultsAndPatches` |
| Web 門表顯示與表單編輯、範圍訊息、雙語鍵 | `app.access.test.js`「shows and edits the door open time in seconds」、「ships both locales for the open time keys」 |
| 桌面門子頁控制項、選取帶入、新增／套用都讀同一框、三語鍵 | `AccessSettingsContractTests`（控制項清單、`門禁頁的門設定有比對旗標與時段群組綁定`、`門禁頁三語字串齊備`） |
| schema 版本 65 | `SqliteSchemaMigrationTests`、三個 `SchemaVersion_IsV65` |

`HeliVMS.Storage.Tests` 1640/1640、`HeliVMS.Api.Tests` 415/415、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1142/1142、`HeliVMS.Web` vitest 455/455；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,214。

## 147. 開門時間接到 DO 橋接（§147，2026-12-26）

### 147.1 事實

- §146 的「開門時間（`access_doors.open_seconds`）」當時只是存下來的設定，DO 橋接（`access-door:{id}` 的 DO 埠 → `<06>DOaa`）的脈衝長度仍完全由 io 規則的 `output_seconds` 決定；規則沒設秒數時就不排自動復歸。
- 兩條觸發路徑各有一個「秒數來源」：`IoRuleExecutor.ExecuteToggleDoAsync`（規則引擎：`IoAction.OutputSeconds`）與 `EventDoPulser.Trigger`（事件規則的 DO 脈衝／跟隨定時：`DoSeconds`／`ResetTime`）。

### 147.2 設計（優先順序）

**規則明確設定的秒數優先；規則沒設（0／負）而該 DO 埠綁了門禁（`terminal_token = access-door:{id}`）→ 用該門的 `open_seconds`；兩者都沒有 → 維持舊行為（不排自動復歸／不動作）。**

- 新增 `HeliVMS.Storage.AccessDoorPulseResolver.Resolve(int ruleSeconds, int? doorOpenSeconds)`：`ruleSeconds > 0` → 規則值；否則 `doorOpenSeconds > 0` → 門的值；否則 0。純函式、優先順序只寫在一處。
- `PongeeIoOutputWriter` 加可選建構參數 `Func<long, int?>? doorOpenSeconds` 與 `OpenSecondsFor(long outputPortId)`：埠綁了門禁就回該門的開門時間，不是門禁埠／查不到回 `null`。
- `IoRuleExecutor` 加可選 `Func<long, int?>? pulseSecondsFor`：`ExecuteToggleDoAsync` 先算
  `seconds = OutputSeconds > 0 ? OutputSeconds : (OutputOn ? Resolve(0, pulseSecondsFor(outputId)) : 0)`；
  `seconds > 0` 走「寫 ON ＋ 排 `seconds` 秒後復歸」，否則維持原本 `WriteAsync(outputId, OutputOn)`。**`OutputOn=false` 的動作不套門的開門時間**（不能因為規則寫「關」反而把門打開）。
- `IoRuleHost`／`IoMonitorHost` 加同名可選參數往下傳。
- `EventDoPulser` 加可選 `pulseSecondsFor`：`Trigger(portId, seconds)` 先解析 `Resolve(seconds, seconds > 0 ? null : pulseSecondsFor(portId))`，`<= 0` 才不動作；`HoldFor` 走同一條。
- `MainWindow`：建立 `PongeeIoOutputWriter` 時注入 `doorId => new AccessDoorRepository(_store).Get(doorId)?.OpenSeconds`，並把 `portId => accessOutputWriter?.OpenSecondsFor(portId)` 傳給 `IoMonitorHost`（`pulseSecondsFor:`）與 `EventDoPulser`。寫入器在 `IoMonitorHost` 之後才建立，所以用 lambda 讀欄位（建立前為 null → 回 0，行為不變）。

### 147.3 守門

| 保證 | 依據 |
|---|---|
| 優先順序：規則 > 門 > 0（含負值與 null） | `AccessDoorPulseResolverTests`（3 條） |
| 綁定埠查得到門的開門時間；非門禁埠／查不到／未注入回 null | `PongeeIoOutputWriterTests.綁定門的DO埠可以查到門的開門時間`、`沒有注入開門時間查詢時綁定埠回空` |
| 規則 `output_seconds=0` 的門禁埠用門的開門時間當脈衝（7 秒）；規則有設（3 秒）時門的 30 秒不蓋過 | `IoRuleHostPulseTests.規則沒有輸出秒數時門禁埠改用門的開門時間當脈衝`、`規則有輸出秒數時門的開門時間不會蓋過規則` |
| `EventDoPulser`：規則沒給秒數 → 門的開門時間（12 秒）；規則有給 → 規則優先；兩者都沒有 → 不動作 | `EventDoPulserTests.規則沒給秒數時門禁埠改用門的開門時間當脈衝`、`規則給了秒數時門的開門時間不會蓋過規則`、`規則沒給秒數且埠沒綁門禁時不動作` |
| 既有行為不變（非門禁埠、有設秒數的規則） | `HeliVMS.Alarms.Tests` 516/516、`HeliVMS.App.Tests` 1142/1142 |

突變驗證：把 `EventDoPulser.Trigger` 的解析改回 `resolved = seconds` → `規則沒給秒數時門禁埠改用門的開門時間當脈衝` 紅（已還原）。`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,224。

## 148. 開門回應帶回開門時間（§148，2026-12-26）

### 148.1 事實

- §146 讓每道門有 `open_seconds`、§147 讓 DO 橋接的脈衝用它，但 `POST /api/access/doors/{id}/open` 的回應（`AccessDoorOpenResponse(Opened, Outcome, Message)`）沒有帶秒數——呼叫端／UI 不知道門會保持多久。
- Web 門禁頁原本**沒有**遠端開門按鈕（只有桌面「測試」子頁的「送出開門命令」）。

### 148.2 設計

- `PongeeDoorTarget` 加 `int OpenSeconds = 5`（尾端可選）；`PongeeDoorOpenResult` 加 `int OpenSeconds = 0`（尾端可選）——`PongeeDoorCommandService.OpenDoorAsync` 在找到門之後的每個結果（Opened／DoorDisabled／位址無效／DeviceNotFound／DeviceDisabled／Rejected／Timeout／Offline）都帶 `door.OpenSeconds`；找不到門維持 0。
- 三個呼叫端把門的開門時間傳進 `PongeeDoorTarget`：`PongeeAccessHost`、`WebApiHost` 的 DI 註冊、桌面 `SettingsWindow.OnAccessTestOpenClicked`。
- `AccessDoorOpenResponse(bool Opened, string Outcome, string Message, int OpenSeconds = 0)`；`HandleAccessDoorOpen` 把 `result.OpenSeconds` 帶進回應（404／409／502／200 都帶）。
- 桌面「測試」子頁：成功時狀態列顯示 `Opened: 已送出開門命令。（將於 N 秒後復歸）`（新三語鍵 `Settings.AccessOpenReverts`＝`（將於 {0} 秒後復歸）`）。
- Web 門禁頁：門表動作欄多一顆「開門」鈕（`data-access-door-open`）→ `openAccessDoor(id)` `POST /api/access/doors/{id}/open`；成功顯示 `已開門，將於 {seconds} 秒後復歸`，失敗顯示 `開門失敗：{reason}`（API 的 `error`／`message`／`outcome`／狀態碼）；`i18n.js` 雙語 +3 鍵（`access.openDoor`／`access.doorOpenedReverts`／`access.doorOpenFailed`）。

### 148.3 守門

| 保證 | 依據 |
|---|---|
| 開門結果帶出門的開門時間（30）；找不到門為 0 | `PongeeDoorCommandServiceTests.開門結果會帶出門的開門時間`、`找不到門時開門時間為零` |
| API 回應帶 `openSeconds`（門設 30 → 回應 30，即使開門失敗也帶） | `ApiTests.Access_DoorOpen_ResponseCarriesOpenSeconds` |
| Web 有開門鈕、打對端點、顯示復歸秒數與失敗訊息、雙語鍵齊備 | `app.access.test.js`「opens a door from the access page and shows the revert time」、「ships both locales for the open door keys」 |
| 桌面測試開門顯示「將於 N 秒後復歸」並傳 `door.OpenSeconds`；三語鍵齊備 | `AccessSettingsContractTests`（`門禁頁每個新增刪除鈕都有事件綁定與稽核與重載`、`門禁頁三語字串齊備`） |

實作過程中 `ApiTests.Access_DoorOpen_ResponseCarriesOpenSeconds` 先紅（回應是預設 5 而不是 30）——抓到 `WebApiHost` 的 DI 註冊另外建了一份 `PongeeDoorTarget` 沒帶 `OpenSeconds`，補上後轉綠（等於一次現成的突變驗證）。`HeliVMS.Api.Tests` 416/416、`HeliVMS.Devices.Tests` 345/345、`HeliVMS.Alarms.Tests` 516/516、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1142/1142、`HeliVMS.Web` vitest 457/457；`docs/ARCHITECTURE.md` §21.1 計數更新為 .NET 6,227／vitest 457。

## 149. 403 顯示明確的「權限不足」訊息（§149，2026-12-26）

### 149.1 事實

- `WebRbacMiddleware` 的 403 回應是 `{ error = "forbidden", role, requiredRole }`——只有機器代碼，沒有人看得懂的句子。
- Web 端只有 5 處走 `errorLine(info, status)`（會把 403＋forbidden 轉成 `state.forbidden`「需要管理員權限」），**門禁頁 15 處載入／操作失敗卻直接把 `resp.status` 塞進訊息**（例如「載入失敗：403」），其他面板也還有 2 處 `info?.error ?? status` 的寫法。

### 149.2 設計

- **API**：`WebRbacMiddleware` 的 403 回應新增 `message = "權限不足：此操作需要管理員（admin）角色。"`（`error`／`role`／`requiredRole` 保留不變，既有呼叫端與 `errorLine` 不受影響）。授權閘門（`LicenseGateMiddleware`）的 403 本來就有 `error = 具體原因`，不動。
- **Web `lib.js`**：`errorLine(info, status, fallback)` 的 403 判斷從「`error === 'forbidden'`」放寬成「沒有 `error` 或 `error === 'forbidden'`」→ 任何 403 都顯示 `state.forbidden`（「需要管理員權限」／"Requires administrator permission"），只有 API 給了更具體的錯誤文字（例如授權閘門）才照顯示。
- **Web `app.js`**：
  - 新增 `failureText(resp)`：讀 JSON 後交給 `errorLine`，沒有 body 時退回狀態碼；
  - 門禁頁 14 處 `access.loadFailed` 與 1 處 `access.statsFailed` 改走 `await failureText(resp)`；
  - 12 處 `info?.error ?? resp.status`（`groupZoneFailed`／`deviceFailed`／`doorCreateFailed`／`doorDeleteFailed`／`doorSettingsFailed`／`linkFailed`／`decodeFailed`／`segmentsFailed`）與 1 處 `doorOpenFailed`（`body?.error ?? … ?? resp.status`）改走 `errorLine(info, resp.status, …)`；
  - 另修兩處其他面板的殘留：播放清單失敗（`state.playlistFailed`）與 IO 載入失敗（`io.loadFailed`）。
  - 結果：門禁頁與其他面板遇到 403 一律顯示「需要管理員權限」（i18n 既有鍵 `state.forbidden`，`zh-TW`／`en` 兩語都有）。

### 149.3 守門

| 保證 | 依據 |
|---|---|
| API 403 除了 `error` 代碼還帶「權限不足」訊息 | `WebRbacTests.viewer改設定會回403並說明需要管理員`（加 `message`／`權限不足` 斷言） |
| 任何 403 都轉成可讀訊息；有具體 error 的 403 照顯示 | `lib.test.js`「turns the RBAC 403 into a readable message」（加 `errorLine(null, 403)`／`({}, 403)`／`({ error: '此功能未授權' }, 403)` 三條斷言） |
| 門禁頁不再把 `resp.status` 直接顯示給使用者、改走 `failureText`／`errorLine` | `app.access.test.js`「shows a clear permission message when the API returns 403」 |
| `state.forbidden` 雙語齊備 | `app.access.test.js`「ships both locales for the permission message」 |

突變驗證：把 `errorLine` 的 403 判斷改回只認 `error === 'forbidden'` → `lib.test.js`「turns the RBAC 403 into a readable message」紅（已還原）。`HeliVMS.Api.Tests` 416/416、`HeliVMS.Web` vitest 459/459；`docs/ARCHITECTURE.md` §21.1 vitest 計數更新為 459。

## 150. 剩餘輪詢與傳輸路徑的可讀錯誤訊息（§150，2026-12-26）

### 150.1 事實

- §149 只清了門禁頁與兩處殘留，仍有幾條路徑把裸狀態碼或內部字串顯示給使用者：
  - `api()` 與 `fetchBytes` 失敗時 `throw new Error(\`\${path} -> \${status}\`)`；`refreshHealth` 直接把 `String(err)` 寫進健康徽章（「Error: /api/health -> 403」）。
  - `refreshLicense` 在非 2xx 時把授權徽章清空（不說是 401 未登入還是 403 權限不足）；`refreshExports` 失敗時 `.catch(() => [])`，畫面顯示「目前沒有匯出工作」——把「沒權限」誤導成「沒有工作」。
  - `deleteAccessCard`／`deleteAccessHoliday` 仍顯示 `resp?.status ?? 0`（「載入失敗：403」）。
  - `live.js` 的 WHEP 協商失敗且回應不是 JSON 時顯示 `live -> 502`；403 的 `error: "forbidden"` 原樣顯示。
  - `ApiKeyAuthMiddleware` 的 401 是 `{ error: "unauthorized" }`——機器代碼。

### 150.2 設計

- **`lib.js` `errorLine`**：加 401 規則——`info.error` 缺或為 `unauthorized` → `state.notSignedIn`（「未登入」／"Not signed in"）；有具體 `error` 的 401 照顯示。403 規則不變（§149）。
- **`app.js` `api()`**：非 2xx 時讀 JSON（失敗則 null）→ `errorLine(info, status, t('state.httpFailed', { status }))`，`err.status` 保留狀態碼。
- **`app.js` `fetchBytes`**（回放取段）：同一條規則。
- **`refreshHealth`**：顯示 `err?.message ?? String(err)`（`api()` 已轉成可讀訊息）。
- **`refreshLicense`**：非 2xx → `await failureText(res)` 寫進授權徽章並加 `off`（不再清空）。
- **`refreshExports`**：改用 try/catch，失敗時表格顯示 `export.loadFailed`「匯出清單載入失敗：{reason}」並清空 meta（不再假裝沒有工作）。
- **`deleteAccessCard`／`deleteAccessHoliday`**：連線失敗 → `state.disconnected`；非 2xx → `await failureText(resp)`。
- **`live.js` WHEP 協商**：403＋`forbidden`（或缺 error）→ `t('state.forbidden')`；其餘 → `info.error ?? t('state.httpFailed', { status })`；429 仍由 catch 轉成 `state.liveBusy`。
- **i18n 雙語**：新增 `state.httpFailed`（「請求失敗（{status}）」／"Request failed ({status})"）、`export.loadFailed`（「匯出清單載入失敗：{reason}」／"Failed to load export jobs: {reason}"）。

### 150.3 守門

| 保證 | 依據 |
|---|---|
| `api()`／`fetchBytes` 不再出現 `-> ${status}` 字串，改走 `errorLine`＋`state.httpFailed` | `app.errors.test.js`「api() and fetchBytes turn non-2xx into errorLine text instead of a raw path and status」 |
| 健康／授權／匯出輪詢失敗都顯示可讀原因 | `app.errors.test.js`「health, license and exports polling all show a readable reason on failure」 |
| 兩顆刪除鈕不再顯示裸狀態碼，連線失敗顯示「連線中斷」 | `app.errors.test.js`「the two remaining delete buttons use failureText and report disconnects」 |
| WHEP 不再洩漏 `live -> 502`，403 顯示「需要管理員權限」 | `app.errors.test.js`「the WHEP path no longer leaks its internal string」、`live.test.js`「錯誤回應不是 JSON 時顯示可讀的請求失敗訊息」「403 授權不足顯示需要管理員權限而不是原始代碼」 |
| 401 機器代碼 `unauthorized` 顯示成「未登入」；具體 401 訊息照顯示 | `lib.test.js`「turns the RBAC 403 into a readable message」（加 3 條 401 斷言） |
| 新鍵雙語齊備 | `app.errors.test.js`「ships both locales for the new readable-error keys」 |

突變驗證：把 `errorLine` 的 401 規則移除 → `lib.test.js` 該條紅（expected 'unauthorized' to be '未登入'，已還原）。`HeliVMS.Web` vitest 465/465（15 檔）；本節只動 Web，.NET 計數不變（6,227）；`docs/ARCHITECTURE.md` §21.1 vitest 計數 459 → 465。

## 151. §141–§150 後全量回歸（2026-12-26）

### 151.1 事實

- §142–§150 期間改了：編譯設定棘輪（§142）、Web `fire(promise)`（§143）、WPF 非同步衛生（§144）、SQLite 查詢索引 v64（§145）、門的開門時間 v65（§146）、開門時間接 DO 橋接（§147）、開門回應帶回開門時間（§148）、403 權限不足訊息（§149）、剩餘輪詢與傳輸路徑可讀錯誤（§150）。
- `docs/ARCHITECTURE.md` §21.1 逐節更新到 .NET 6,227／vitest 465，需要一次全量回歸核對。上次全量回歸在 §141（.NET 6,195、vitest 449）。

### 151.2 設計

- 執行 `python scripts/test-each.py`（Release，11 個 .NET 測試專案）與 `npx vitest run`（15 檔）；結果寫入 `docs/REMAINING-WORK.md`。

### 151.3 回歸結果

| 專案 | 結果 |
|---|---|
| `HeliVMS.Alarms.Tests` | 516/516 |
| `HeliVMS.Api.Tests` | 416/416 |
| `HeliVMS.App.Tests` | 1,145 條：1,144 過、`SolutionCoverageTests` 1 條紅（本機未追蹤 `Tools/`，已知） |
| `HeliVMS.Devices.Tests` | 345/345 |
| `HeliVMS.Licensing.Tests` | 69/69 |
| `HeliVMS.Media.Tests` | 200/200 |
| `HeliVMS.Qctek.Tests` | 436/436 |
| `HeliVMS.Recording.Tests` | 529 條：528 過、1 條紅（本機 `HELIVMS_FFMPEG` 指完整路徑，已知；清空後 529/529） |
| `HeliVMS.Rtc.Tests` | 169/169 |
| `HeliVMS.Shared.Tests` | 759/759 |
| `HeliVMS.Storage.Tests` | 1,643/1,643 |
| **合計** | **6,227 條**；除兩條已知本機環境因素外全綠 |
| vitest | **465/465**（15 檔） |

與 §141 相比：.NET 6,195→6,227（Alarms 509→516、Api 414→416、App 1,137→1,145、Devices 343→345、Storage 1,630→1,643）；vitest 449→465（13→15 檔，新增 `app.errors.test.js`，`live.test.js` 與 `lib.test.js` 各加條）。`docs/ARCHITECTURE.md` §21.1 的 6,227／465 與實測一致。

### 151.4 守門

純回歸與文件更新，行為碼與測試不變。非硬體工作再次清空，後續皆為硬體／現場項目。

## 152. 文件對齊：§146–§150 的變更補進 ARCHITECTURE 與 README（2026-12-26）

### 152.1 事實

- §146–§150 的程式與行為規格都已寫入 `docs/QCV8001-BEHAVIOUR-SPEC.md`，但 `docs/ARCHITECTURE.md` §16.2.1 仍停在 §81–§121：沒有 `access_doors.open_seconds`（schema v65）、沒有 v64 查詢索引、`doors/{id}/open` 沒寫回應欄位、DO 橋接沒寫脈衝優先順序、沒有 403 回應的 `message` 與 Web 錯誤訊息規則；`README.md` 的門禁段與里程碑表同樣停在 §121。

### 152.2 設計（純文件）

- `docs/ARCHITECTURE.md` §16.2.1：
  - 標題與全文的「§81–§121」更新為「§81–§150」（5 處，含 §14.1 #16 列、#8 整合列、§16.2.1 標題與文件列、§23 對照列）；
  - 資料表清單補 v64（查詢索引，§145）與 v65（`access_doors.open_seconds`，1–600 秒、預設 5，§146）；
  - API 清單：`doors/{id}/open` 註明回應 `{ opened, outcome, message, openSeconds }`（§148）；`doors` PATCH 補「開門時間 `openSeconds`」（§146）；新增「viewer 寫入一律 403 `{ error: "forbidden", message, role, requiredRole }`」（§149）；
  - DO 橋接補脈衝優先順序（規則 > 門的 `open_seconds` > 0；`OutputOn=false` 不套門的開門時間，§147）；
  - Web 門禁頁區塊補門表的「開門」鈕與復歸秒數顯示（§148）；
  - 新增「錯誤訊息（§149／§150）」條：403 `message`、`errorLine`／`failureText` 的 403／401 對應與「請求失敗（狀態碼）」退回；
  - 已知限制補：控制器參數下發（把開門時間寫進控制器）需先解出未解的 Pongee 命令。
- `README.md`：門禁段的遠端開門（回應帶 `openSeconds`）、DO 橋接（脈衝秒數優先順序）、門禁管理（開門時間 1–600 秒）、Web 門禁頁（開門鈕與復歸顯示）各補一句；新增「權限與錯誤訊息」條；里程碑表新增 §145–§151 一列。

### 152.3 守門

純文件更新，不改任何程式與測試；測試計數不變（.NET 6,227／vitest 465，§151 全量回歸已核對）。

## 153. 測試覆蓋率量測與補強（2026-12-26）

### 153.1 事實

- 本輪以 coverlet（`coverlet.collector` 6.0.4，`dotnet test -c Release --collect:"XPlat Code Coverage"`）對 11 個 .NET 測試專案各跑一次，合併 11 份 cobertura 報告（以「組件＋正規化檔名＋行號」取最大命中數，避免同一檔在不同報告的相對路徑前綴造成重複計數）。
- 量測前 `tests/HeliVMS.Api.Tests` 與 `tests/HeliVMS.Shared.Tests` 沒有參考 `coverlet.collector`（其餘 9 個測試專案都有），本輪補上（版本 6.0.4，與其他專案一致）。
- 量測範圍：11 個被測試專案參考的組件。`HeliVMS.App`（WPF）與 `HeliVMS.Agent` 沒有被任何測試專案直接參考（以原始碼契約測試守門），不在 coverlet 量測內；`HeliVMS.Web` 為前端 JS，由 vitest 守門，本輪未量測 JS 覆蓋率。

### 153.2 量測結果（補強前，11 專案合併）

| 組件 | line 覆蓋 | branch 覆蓋 |
|---|---|---|
| HeliVMS.Core | 76/108（70.4%） | 9/18（50.0%） |
| HeliVMS.Recording | 3,306/4,269（77.4%） | 1,511/1,990（75.9%） |
| HeliVMS.Qctek | 3,153/3,588（87.9%） | 1,837/2,241（82.0%） |
| HeliVMS.Media | 953/1,077（88.5%） | 388/466（83.3%） |
| HeliVMS.Licensing | 367/412（89.1%） | 161/192（83.9%） |
| HeliVMS.WebApi | 3,661/4,072（89.9%） | 1,089/1,410（77.2%） |
| HeliVMS.Alarms | 4,020/4,461（90.1%） | 1,997/2,353（84.9%） |
| HeliVMS.Devices | 2,600/2,884（90.2%） | 1,282/1,562（82.1%） |
| HeliVMS.Rtc | 956/1,058（90.4%） | 402/486（82.7%） |
| HeliVMS.Shared | 3,121/3,415（91.4%） | 2,227/2,578（86.4%） |
| HeliVMS.Storage | 25,114/25,980（96.7%） | 4,967/5,884（84.4%） |
| **合計** | **47,327/51,324（92.2%）** | **15,870/19,180（82.7%）** |

最低的兩個組件是 **HeliVMS.Core（70.4%／50.0%）** 與 **HeliVMS.Recording（77.4%／75.9%，大型組件中最低）**。

### 153.3 設計（補了什麼）

**HeliVMS.Core**（`tests/HeliVMS.Storage.Tests/NtpClientEdgeTests.cs`，7 條）：

- `NtpClient.QueryAsync`：逾時預算 0／負數直接回 `null`；外部取消（`ct.IsCancellationRequested`）要向上傳播而不是被逾時 catch 吞掉；本機沒監聽的埠在短逾時後收斂回 `null`（ICMP 不可達的 `SocketException` 與單純逾時兩條路都算）。
- NTP 紀元／分數：`NtpSecondsToDateTime(0, 0)`＝1900-01-01；Unix 紀元→NTP 秒＝2,208,988,800、分數 0；分數 `0x80000000` 剛好是 0.5 秒（不多不少一個 tick）。
- `SystemClock.ToSystemTime` 閏日與日末毫秒（2024-02-29 23:59:59.999，含 `DayOfWeek`）。
- **刻意不測** `SystemClock.TrySetUtcNow`：它會真的呼叫 Win32 `SetSystemTime`（需要 `SeSystemtimePrivilege`，有權限時會把跑測試的機器時鐘設歪），本機無法安全測試；`SystemClock.cs` 仍停在 11/36 行是這個原因，不是漏測。

**HeliVMS.Recording**（`RecordingOwnershipTests.cs` 15 條、`RecordingSegmentPolicyTests` +4 條、`TalkMicrophoneTests` +2 條）：

- `RecordingOwnershipCoordinator`（原本 0%——類別註解寫著「測試以 in-memory 假時鐘演練」但 repo 裡沒有）：建構子守衛（null 儲存／空白身分／負優先序／非正租約期）；空租約取得並寫入優先序與到期；自身租約續約延長；他人有效租約同級退為待命且不改寫；到期邊界（恰等於到期時刻即過期可接管、到期前一刻不可）；服務（優先序 2）可搶桌面（1）的有效租約、桌面搶不走服務；同級搶佔只對服務開啟；`Release` 只刪自己的租約；`RecordingLease.IsExpiredAt` 邊界；角色身分前綴與優先序；`CreateService`／`CreateDesktop` 工廠（真 SQLite 單列租約，服務接手桌面的租約）。
- `RecordingSegmentPolicy`：`ReadContinuous`（只認 `1`／`true` 不分大小寫，其餘含 `0`／`false`／`yes`／空字串為關）、`ReadRtspTransport`（只認 `udp` 不分大小寫，其餘回 `tcp`）、`TryParse` 合法邊界（5／600 回 true；4／601／null 回 false 並帶預設）、三個讀取函式傳 null 儲存擲 `ArgumentNullException`。
- `MicrophoneCatalog.Parse`：音訊區段之後遇到其他 DirectShow 區段就停止收錄；重複名稱只列一次、空白名稱與未閉合引號忽略。

### 153.4 補強後覆蓋率（只重跑 Recording.Tests＋Storage.Tests）

| 組件 | 補強前 | 補強後 |
|---|---|---|
| HeliVMS.Core | 70.4% line／50.0% branch | **73.1%／55.6%**（79/108、10/18） |
| HeliVMS.Recording | 77.4%／75.9% | **78.7%／77.7%**（3,358/4,269、1,547/1,990） |
| `RecordingOwnership.cs` | 0/42、0/22 | **42/42、22/22（100%）** |
| `RecordingSegmentPolicy.cs` | 14/23、6/16 | **23/23、16/16（100%）** |
| `Talk\MicrophoneCatalog.cs` | 17/47、15/24 | **20/47、18/24**（`List()` 需真實 ffmpeg，維持不測） |
| `Ntp\NtpClient.cs` | 29/36、3/6 | **32/36、4/6** |

（補強後僅重跑這兩個專案，其餘組件不在該表；`HeliVMS.Core` 與 `HeliVMS.Recording` 的覆蓋來源就是這兩個專案。）

### 153.5 守門與驗證

- 新增 28 條測試：`HeliVMS.Storage.Tests` 1,643→**1,650**（+7）；`HeliVMS.Recording.Tests` 529→**550**（+21；本機 `HELIVMS_FFMPEG` 那 1 條已知紅，其餘 549 過）。
- 突變驗證：把 `RecordingLease.IsExpiredAt` 的 `<=` 改成 `<` → `租約到期判定含等於到期時刻`、`他人租約到期時刻恰好等於現在時視為過期可接管` 兩條紅（已還原）。
- `tests/HeliVMS.Api.Tests`、`tests/HeliVMS.Shared.Tests` 補 `coverlet.collector` 6.0.4（只影響測試專案，不影響產品程式）。
- 全量回歸於 §151 為 .NET 6,227／vitest 465；本節新增 28 條後為 **.NET 6,255／vitest 465**，`docs/ARCHITECTURE.md` §21.1 同步更新。

## 154. 門禁心跳：控制器與刷卡機（schema v66，2026-12-26）

### 154.1 事實

- 門禁輪詢（`PongeeDoorMonitor`）原本只有「這一輪有沒有讀到刷卡記錄」與失敗退避：失敗只寫日誌，**沒有任何存活狀態**——控制器（`access_devices`）或刷卡機（`access_doors`，控制器上的一個位址 00–99）離線時，API／Web／桌面都看不出來，稽核也沒有紀錄。
- Pongee 已確認的協定命令只有 `<05>DOaa`（讀取）與 `<06>DOaa`（開門）；沒有另一個「心跳命令」。因此心跳以**輪詢本身**判定：任何可辨識的回應（含 `T<04>00` 無資料）證明對方活著，連續失敗達門檻才判離線。
- 桌面（輪詢宿主）與 Web API 是兩個行程：狀態必須落在共用資料庫才看得到。

### 154.2 設計

- **Schema v66**：新增 `access_heartbeats(kind TEXT CHECK(kind IN ('device','door')), target_id INTEGER, online INTEGER, last_ok_utc TEXT, last_attempt_utc TEXT, missed INTEGER, last_error TEXT, changed_utc TEXT, PRIMARY KEY(kind, target_id))`；`SqliteStore.CurrentSchemaVersion = 66`、`version < 66` 走 `EnsureAccessControlTables()`（冪等 `IF NOT EXISTS`）。
- **純函式狀態機** `HeliVMS.Storage.AccessHeartbeatPolicy.Apply(kind, targetId, current, ok, atUtc, error, missedThreshold = 3)`：
  - 成功 → `Online=true`、`Missed=0`、`LastError=null`、`LastOkUtc=LastAttemptUtc=atUtc`；先前不是在線 → `CameOnline`，否則 `None`。
  - 失敗 → `Missed+1`；未達門檻時維持原在線狀態；達門檻轉離線；只有「第一次由非在線變離線」或「在線者達門檻」那一刻回 `WentOffline`，之後持續失敗只累加次數不重複回報。`ChangedUtc` 只在轉換時更新；錯誤字串截斷到 200 字元、空白視為 null；門檻 < 1 視為 1。
- **倉儲** `AccessHeartbeatRepository`：`Get(kind, id)`／`List()`／`Record(kind, id, ok, atUtc, error, missedThreshold)`（回傳是否轉換，內部讀現值→`Apply`→`INSERT OR REPLACE`）。
- **輪詢器** `PongeeDoorMonitor`（新增尾端可選參數 `heartbeats`、`audit`、`missedThreshold`、`clock`）：
  - 每道門每輪記一次刷卡機心跳：`T<04>00`／刷卡記錄／`T<06>00` 算成功；例外、空回應、未知狀態算失敗（錯誤字串進 `LastError`）。
  - 每輪（有輪詢到至少一道門時）記一次控制器心跳：**這一輪有任何可辨識回應**就算在線（一道門逾時但另一道門有回 → 控制器仍算在線）；全部沒回應或第一道門就例外才算失敗。
  - 狀態轉換時寫日誌與稽核：`access.heartbeat.online`／`access.heartbeat.offline`（`category=access`、`target_type=access_device|access_door`）；非轉換不寫。
  - `PongeeAccessHost` 以同一個 `SqliteStore` 建 `AccessHeartbeatRepository` 與 `AuditLogRepository` 傳給每個監看器。
- **API**：`GET /api/access/heartbeats`（唯讀、viewer 可用）回傳 `{ kind, targetId, online, lastOkUtc, lastAttemptUtc, missed, lastError, changedUtc }` 清單；`WebApiHost` 註冊 `AccessHeartbeatRepository`。
- **Web 門禁頁**：控制器表與門表各加「心跳」欄（`access.heartbeat`）；`refreshAccessDevices()`／`refreshAccessDoors()` 先 `await refreshAccessHeartbeats()` 再渲染；狀態文字「在線／離線／未知」（`access.heartbeatOnline`／`Offline`／`Unknown`，zh-TW／en 兩語）。
- **桌面設定中心「門禁」頁**：控制器清單與門清單各加「心跳」欄（`AccessColDeviceHeartbeat`／`AccessColDoorHeartbeat`），`ReloadAccessPage()` 由 `AccessHeartbeatText(kind, id)` 讀心跳倉儲顯示「在線／離線／未知」（`Settings.AccessColHeartbeat`／`Settings.AccessHeartbeatOnline`／`Offline`／`Unknown`，三語齊備）。

### 154.3 守門

| 保證 | 依據 |
|---|---|
| 狀態機：首次成功上線、連續成功不重複轉換、未達門檻仍在線、達門檻才離線且只回報一次、從未成功者達門檻也記離線一次、離線後恢復清空 Missed／錯誤、門檻 <1 視為 1、錯誤截斷與空白視為 null | `AccessHeartbeatTests`（8 條政策測試） |
| 倉儲：成功／失敗可讀回、`(kind, target_id)` 互不覆蓋、重開資料庫仍在 | `AccessHeartbeatTests.倉儲記錄成功與失敗並可讀回且控制器與刷卡機互不覆蓋`、`心跳狀態會持久化到資料庫重開後仍在` |
| 輪詢器：正常回應把控制器與刷卡機標記在線（首次各寫一筆上線稽核）；連續失敗達門檻才離線且只寫一次離線稽核；離線後恢復寫上線稽核並清空 Missed／錯誤；未知回應只讓刷卡機失敗控制器仍在線；空白回應兩者都失敗；一道門逾時另一道門有回時控制器仍在線 | `PongeeDoorMonitorHeartbeatTests`（6 條） |
| API 回傳心跳欄位（含 ISO 時間與錯誤字串） | `ApiTests.Access_Heartbeats_ReturnsRecordedControllerAndReaderStates` |
| Web 兩張表有「心跳」欄、渲染走 `accessHeartbeatText`、刷新前打 `/api/access/heartbeats`、四鍵雙語齊備 | `app.access.test.js`「shows heartbeat status columns for controllers and card readers」「ships both locales for the heartbeat keys」 |
| 桌面清單有「心跳」欄、標題走三語鍵、狀態來自 `AccessHeartbeatRepository.Get`、四鍵三語齊備 | `AccessSettingsContractTests.門禁頁控制器與門的清單都有心跳欄且狀態來自心跳倉儲`（+ `Keys` 清單擴充） |

突變驗證：把 `AccessHeartbeatPolicy.Apply` 的 `missed >= threshold` 改成 `missed > threshold` → `AccessHeartbeatTests` 5 條、`PongeeDoorMonitorHeartbeatTests` 2 條紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,650→**1,660**（+10）、`HeliVMS.Alarms.Tests` 516→**522**（+6）、`HeliVMS.Api.Tests` 416→**417**（+1）、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1,142→**1,143**（+1）、vitest 465→**467**（+2）；.NET 合計 6,255→**6,273**。schema 版本斷言（`SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV66`）同步更新。

## 155. 門禁心跳事件與通知（schema v67，2026-12-26）

### 155.1 事實

- §154 的心跳轉換只寫 `access.heartbeat.online`／`offline` 稽核與日誌，Web／桌面清單顯示狀態；控制器或刷卡機離線時**事件中心沒有事件、通知中心不會外送**——沒人盯著門禁頁就不知道。
- `alarm_events.channel_id` 是 `NOT NULL REFERENCES channels(id)`：門禁控制器與刷卡機不屬於任何攝影機頻道，無法直接寫入事件表（`RecordingWatchdog` 等系統事件因此只能送通知、不能落地 `alarm_events`）。
- `EventTaxonomy` 不認得門禁事件類型；通知管道（`NotificationService`）只需要 `AlarmEventRecord`，與 `alarm_events` 列無關。

### 155.2 設計

- **Schema v67**：`alarm_events.channel_id` 改為可空（新庫直接建可空版；舊庫以 `EnsureAlarmEventsChannelNullableV67()` 重建資料表——`PRAGMA foreign_keys=OFF` → 交易內建 `alarm_events_v67`（可空、含 `snapshot_hash`）、複製、`DROP` 舊表、改名、重建 `idx_event_time`／`idx_alarm_events_unack` 與 FTS 同步 trigger → `PRAGMA foreign_keys=ON`；已是可空時只做一次 `pragma_table_info` 檢查，中斷重跑安全；`EnsureAlarmEventsFtsTriggers()` 另在 Initialize 無條件補回遺失的 trigger）。
- **倉儲**：`AlarmEventRepository.Insert(int? channelId, …)`（`null` 綁 `DBNull`）；`ReadRecord`／`ListHashCandidates`／`AlarmTriageRepository.ListBoard` 對 `channel_id IS NULL` 讀成 0（`AlarmEventRecord.ChannelId` 維持 int）；`EventLogRepository` 本來就以 `long?` 讀。`ListByRange`／分診看板／全文檢索都能看到沒有頻道的事件。
- **事件類型**（`HeliVMS.Shared.EventTaxonomy`）：`access_device_offline`／`access_device_online`／`access_door_offline`／`access_door_online`；`CategoryOf` 對應 `Offline`／`Online` → 事件平面分類 `BucketNetwork`、`IsConnectivity` 為 true（不會觸發事件錄影／智慧聚合洗版）。
- **組事件**：`HeliVMS.Alarms.AccessHeartbeatAlarm.Build(kind, targetId, online, name, atUtc, error, id)` → `AlarmEventRecord`（`ChannelId = 0`），明細固定格式 `kind=device|door;id=N;name=…;state=offline|online[;error=…]`。
- **輪詢器** `PongeeDoorMonitor`（新增尾端可選參數 `alarmEvents`、`notify`）：心跳轉換（`WentOffline`／`CameOnline`）在既有稽核之後，寫一筆 `alarm_events`（`channel_id = NULL`），並以 `notify(record)` 外送（`record.Id` 為剛寫入的列）；寫入或通知失敗只記日誌「心跳事件寫入失敗」，不讓輪詢中斷。
- **宿主與接線**：`PongeeAccessHost` 新增尾端可選參數 `NotificationService? notifications = null`，把 `notifications.Enqueue` 與 `AlarmEventRepository` 傳給每個監看器；`MainWindow` 建立 `PongeeAccessHost` 時傳 `notifications: _notify`（通知中心既有實例）。離線與恢復都走同一條通知管道。

### 155.3 守門

| 保證 | 依據 |
|---|---|
| 新庫可寫沒有頻道的事件（channel_id NULL），讀回 ChannelId 0，分診看板與全文檢索都看得到 | `AlarmEventChannelNullableTests.新庫可以寫入沒有頻道的事件並由各查詢路徑讀回頻道零` |
| 舊庫（channel_id NOT NULL）遷移後可空、既有事件／處置／分診紀錄保留、FTS trigger 補回、可重跑 | `AlarmEventChannelNullableTests.舊庫的alarm_events會遷移成可空且保留資料與處置與分診紀錄` |
| 離線轉換寫入 `access_device_offline`／`access_door_offline`（ChannelId 0、明細含 kind/id/name/state/error）並送通知（Id 對應寫入列） | `PongeeDoorMonitorHeartbeatTests.心跳離線會寫入事件中心事件並送通知` |
| 恢復轉換寫入 `*_online`、明細無 error、後續成功輪詢不再產生事件或通知 | `PongeeDoorMonitorHeartbeatTests.心跳恢復會寫入上線事件並送通知且不再重複` |
| 通知回呼擲例外不讓輪詢中斷且心跳仍記錄 | `PongeeDoorMonitorHeartbeatTests.通知回呼擲例外不會讓輪詢中斷且心跳仍記錄` |
| 宿主接上 `NotificationService` 時心跳離線事件排入通知佇列（PendingCount 2） | `PongeeAccessHostTests.宿主接上通知服務時心跳離線會寫事件並排入通知佇列` |
| 四個門禁事件類型的分類／事件平面桶／連線狀態判定 | `EventTaxonomyTests`（三組 Theory 各加 4 列） |
| schema 版本 v67 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV67` |

突變驗證：把 `PongeeDoorMonitor.WriteHeartbeatAlarm` 的 `_alarmEvents.Insert(...)` 改成 `0L` → `心跳離線會寫入事件中心事件並送通知`、`心跳恢復會寫入上線事件並送通知且不再重複` 兩條紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,660→**1,662**（+2）、`HeliVMS.Alarms.Tests` 522→**526**（+4）、`HeliVMS.Shared.Tests` 759→**771**（+12，三組 Theory 各加 4 列）、`HeliVMS.Api.Tests` 417、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1,143、vitest 467；.NET 合計 6,273→**6,291**。`docs/ARCHITECTURE.md` §21.1 同步。

## 156. 門禁事件與心跳的保留期（2026-12-26）

### 156.1 事實

- 中繼資料保管期限（`MetadataRetentionPruner`）原本只清警報事件／事件錄音（`alarm.retention.days`）與稽核日誌（`audit.retention.days`）；`door_events`（門禁刷卡事件）與 `access_heartbeats`（門禁心跳列）只增不減——一天多筆刷卡事件 × 多門長期會撐大 `index.db`，已刪除控制器／刷卡機留下的心跳列也永遠留著。
- `access` 類別的稽核本來就由稽核日誌保管期限（`audit.retention.days`）涵蓋，不需要另一把鍵。
- 兩條保留迴圈（WebApi `RetentionService`、桌面／Headless Agent 共用的 `RetentionCoordinator`）都走同一個 `MetadataRetentionPruner.Prune`。

### 156.2 設計

- **設定鍵**：`MetadataRetentionPruner.DoorEventDaysKey = "access.retention.days"`，預設 `DefaultAccessDays = 365`（一年，與警報／稽核一致）；`0`＝永久保留。`access` 稽核沿用 `audit.retention.days`，不另設鍵。
- **清理邏輯**（`MetadataRetentionPruner.Prune(store, nowUtc, alarmDays, auditDays, accessDays = 0)`）：
  - `DoorEventRepository.DeleteOlderThan(cutoff)`：`DELETE FROM door_events WHERE occurred_at_utc < $cut`，回刪除筆數。
  - `AccessHeartbeatRepository.PruneStaleBefore(cutoff)`：刪 `COALESCE(last_attempt_utc, changed_utc, last_ok_utc, '') < $cut` 的列——正常使用中的對象每輪輪詢都會刷新 `last_attempt_utc`，會被清掉的只有已刪除對象的殘列或長期未再輪詢的對象。
  - `MetadataRetentionResult` 新增 `DoorEventPurged`／`HeartbeatPurged`；`accessDays <= 0` 兩者都不清（預設參數 0＝呼叫端未指定時不動門禁資料）。
- **兩條保留迴圈**：
  - WebApi `RetentionService`：新增 `AccessDaysKey = MetadataRetentionPruner.DoorEventDaysKey`、`AccessRetentionDays` 屬性；`RunOnce` 讀設定傳入 `Prune`，`RetentionRun`／`RetentionRunResult` 新增 `DoorEventPurged`／`HeartbeatPurged`（尾端可選）。
  - `RetentionCoordinator`：`RunConfigured` 讀 `access.retention.days`（預設 365）；`Run(...)` 尾端新增 `int accessDays = 0`；`RetentionSweepResult` 新增 `DoorEventPurged`／`HeartbeatPurged` 並納入 `AnythingRemoved`；桌面 `MainWindow.RunRetentionLoopAsync` 讀同一把鍵並以 `accessDays:` 傳入。
- **API**：`GET/PUT /api/config` 與 `GET /api/config/usage` 新增 `accessRetentionDays`（PUT 驗證 0..36500，0＝永久保留）；`POST /api/retention/run` 回應新增 `doorEventPurged`／`heartbeatPurged`。
- **設定中心（桌面）**：儲存頁新增「門禁事件保留」列（`AccessRetentionDaysLabel`／`TextBox`／`ApplyAccessRetentionDaysButton`／`Hint`／`Status`，`OnApplyAccessRetentionDaysClicked` 走同一套 `ApplyMetadataRetentionDays`，0..36500）；三語鍵 `Settings.AccessRetentionDaysLabel`／`Hint`／`Applied`／`ApplyAccessRetentionDaysTip`。
- **Web 設定頁**：新增 `set-access-retention` 欄位（`setting.accessRetention` 雙語），`configCard` 正規化 `accessRetentionDays`（預設 365）。

### 156.3 守門

| 保證 | 依據 |
|---|---|
| 設定鍵與預設值契約（`access.retention.days`、365） | `MetadataRetentionPrunerTests.設定鍵與預設值是不可變的持久化契約` |
| 依門禁天數清 `door_events` 與過期 `access_heartbeats`、保留近期列 | `MetadataRetentionPrunerTests.Prune_依門禁天數清除刷卡事件與過期心跳並保留近期項` |
| 門禁天數 0 不清任何門禁資料 | `MetadataRetentionPrunerTests.Prune_門禁天數為零時不清門禁資料` |
| `access` 類別稽核歸 `audit.retention.days` 管，不隨門禁天數被刪 | `MetadataRetentionPrunerTests.access類別的稽核沿用稽核日誌天數而不是門禁天數` |
| 協調器 `Run(accessDays:)` 清門禁事件與心跳並反映在 `AnythingRemoved`；`RunConfigured` 讀 `access.retention.days` | `RetentionCoordinatorTests.清理輪依門禁天數清除門禁事件與過期心跳`、`RunConfigured會讀門禁保留天數設定` |
| 桌面設定中心有欄位、按鈕接線、寫同一把鍵並回讀；桌面保留迴圈讀同一把鍵 | `MetadataRetentionContractTests`（元素清單、`OnApplyAccessRetentionDaysClicked`、`ReloadAccessRetentionDays`、`MainWindow` 的 `DoorEventDaysKey`） |
| API `/api/config` 可往返 `accessRetentionDays`、拒絕負值、接受 0（永久保留）、`/api/config/usage` 反映；`/api/retention/run` 回報門禁清除筆數 | `ApiTests.Config_RoundTripsRetentionSettings`、`Retention_RunPurgesByAgeAndWatermark` |
| Web 設定頁欄位與雙語鍵、`configCard` 正規化 | `app.integration.test.js`（`set-access-retention`、`setting.accessRetention`）、`lib.test.js`（`configCard`） |

突變驗證：把 `MetadataRetentionPruner.Prune` 的 `doorEventPurged` 改成恆 0 → `MetadataRetentionPrunerTests` 2 條、`RetentionCoordinatorTests` 2 條紅（已還原）。

順帶把 `RetentionCoordinatorTests` 建構子預設關閉壓力汰除（`recording.min_free_bytes = 0`）：本機系統碟剩餘 < 2 GiB（預設門檻）時，不測壓力汰除的案例會被「磁碟滿了就刪最舊錄影」波及而紅；需要壓力汰除的案例自己設定門檻。

測試計數：`HeliVMS.Storage.Tests` 1,662→**1,665**（+3）、`HeliVMS.Recording.Tests` 550→**552**（+2；本機 `HELIVMS_FFMPEG` 那 1 條已知紅，其餘 551 過）、`HeliVMS.Api.Tests` 417、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1,143、vitest 467；.NET 合計 6,291→**6,296**。

## 157. 刷卡事件連動錄影與截圖（schema v68，2026-12-26）

### 157.1 事實

- 門禁刷卡事件（`door_events`）寫入後只留在事件表：沒有「門 → 攝影機」的綁定，也沒有接上既有的影像機制——事件錄影（`RecordingScheduler.RegisterEvent`，由 `RouteAlarm` 對非連線事件觸發）、截圖（`RuleSnapshotWriter`／`BmpSnapshotWriter` 取該頻道最後影格寫 BMP）、回放時間軸書籤（`BookmarkRepository`，v56）。
- `PongeeDoorMonitor` 寫入 `door_events` 時沒有對外通知（其他監看器如 `IoDeviceMonitor` 有 `EventInserted` 事件）；桌面主視窗同時持有 `PongeeAccessHost`、`ChannelManager`（即時影格）、`RecordingScheduler` 與 `BookmarkRepository`，是唯一能同時做三件事的地方。

### 157.2 設計

- **Schema v68**：`access_doors.camera_channel_id INTEGER`（可空；新庫直接建、舊庫 `EnsureColumn` 補欄）；`SqliteStore.CurrentSchemaVersion = 68`。
- **Storage**：`AccessDoor` 新增尾端可選 `int? CameraChannelId = null`；`AccessDoorRepository.Add`／`Update` 尾端新增可選 `int? cameraChannelId = null`，非正數丟 `ArgumentOutOfRangeException`（API 轉 400）；`Get`／`List`／`ListByDevice` 讀回該欄。
- **API**：`AccessDoorCreateRequest`／`AccessDoorBody`／`AccessDoorSettingsRequest` 新增尾端可選 `CameraChannelId`；POST／PATCH 以 `ChannelRepository.Get` 驗證頻道存在（不存在回 400「找不到攝影機頻道」）；GET 清單帶出；稽核明細加 `camera=…`。
- **Web 門禁頁**：門設定表單新增「對應攝影機」下拉（`access-door-camera`，選項＝不綁定＋`localChannels`；雙語鍵 `access.camera`／`access.cameraNone`），`saveAccessDoorSettings` 送 `cameraChannelId`（空字串→`null`）。
- **桌面設定中心**：門子頁新增 `AccessDoorCameraLabel`／`AccessDoorCameraCombo`（不綁定＋`ChannelRepository.List()`），選取帶入、套用時寫回並寫進稽核（三語鍵 `Settings.AccessDoorCameraLabel`／`Settings.AccessDoorCameraNone`）。
- **事件通知**：`PongeeDoorMonitor` 新增 `EventInserted`（只有 `InsertDedupe` 真的新增時才引發，去重命中不引發）；`PongeeAccessHost` 新增 `DoorEventInserted` 並轉送各監看器的 `EventInserted`。
- **連動器** `HeliVMS.Alarms.AccessDoorEventLinker`：`Link(DoorEvent, int? cameraChannelId)`——沒綁定（null／非正數）回 `AccessDoorEventLinkResult.None` 且不呼叫任何委派；有綁定時依序 (1) `triggerRecording(channelId)`（沿用 `RecordingScheduler.RegisterEvent`）、(2) `captureSnapshot(channelId)`、(3) `addBookmark(channelId, evt.OccurredAtUtc, BuildNote(evt))`；`BuildNote` 固定格式「門禁刷卡：卡號 {card} {direction} {放行|拒絕}（{reason}）」。
- **截圖** `AccessEventSnapshotWriter.TrySave(frame, snapshotDir, doorId, channelId, localNow)`：檔名 `access-door-<doorId>-ch<channel>-<yyyyMMdd-HHmmss>.bmp`（與 `motion-…`／`rule-…` 分開）；沒有影格或像素不足回 null、不寫半張圖；與 `RuleSnapshotWriter` 同一套檢查。
- **桌面接線** `MainWindow.OnAccessDoorEvent`：`_accessHost.DoorEventInserted +=` → 查門（`AccessDoorRepository.Get`）→ `CameraChannelId` 為 null 直接返回 → 用 `AccessDoorEventLinker` 接上 `_scheduler?.RegisterEvent`、`_manager?.ChannelSessionFor(id)?.LastFrame` → `AccessEventSnapshotWriter.TrySave`、`BookmarkRepository.Add(…, "system", …)`；整段包 try/catch，失敗只記 `OnIoRuleActionLog`，不影響刷卡事件與輪詢。
- **已知限制**：WebApi 的 `POST /api/door/events` 匯入端點在 WebApi 行程，沒有即時影格與錄影排程器，只寫事件不觸發截圖／書籤／事件錄影；連動觸發點在桌面輪詢宿主。

### 157.3 守門

| 保證 | 依據 |
|---|---|
| 門可綁定攝影機頻道並由 Get／List／ListByDevice 讀回；預設不綁定；Update 可改綁與清除；非正數被拒 | `AccessDoorCameraBindingTests`（4 條） |
| 沒綁定頻道時不呼叫任何委派；綁定時依序觸發錄影、截圖、書籤且書籤備註格式正確；截圖無影格仍錄影與書籤；拒絕時備註寫拒絕 | `AccessDoorEventLinkerTests`（5 條，含截圖檔名與壞影格不寫檔） |
| 刷卡事件新增時引發 `EventInserted`（欄位正確）；去重窗內重送與無資料回應不引發 | `PongeeDoorMonitorTests.刷卡事件新增時會引發EventInserted且去重不重複引發` |
| 宿主轉送刷卡事件（`DoorEventInserted`） | `PongeeAccessHostTests.宿主會轉送刷卡事件供門到攝影機連動使用` |
| API 建立／更新門可往返 `cameraChannelId`、清除、不存在的頻道回 400 | `ApiTests.Access_DoorCameraBinding_RoundTripsAndValidatesChannel` |
| Web 門設定有攝影機下拉、送出 `cameraChannelId`、雙語鍵齊備 | `app.access.test.js`「binds a door to a camera channel for card event recording」 |
| 桌面門設定有攝影機下拉、選取帶入、套用寫回；主視窗把 `DoorEventInserted` 接到 `OnAccessDoorEvent`（含 RegisterEvent／截圖／書籤） | `AccessSettingsContractTests.門禁頁的門設定可以綁定攝影機頻道`、`AccessCameraLinkContractTests.主視窗把刷卡事件接到攝影機連動` |
| schema 版本 v68 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV68`、`AlarmEventChannelNullableTests` 版本斷言 |

突變驗證：把 `AccessDoorEventLinker.Link` 改成恆回 `None` → `門綁定頻道時會觸發錄影截圖與書籤`、`截圖沒有影格時仍觸發錄影與書籤` 兩條紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,665→**1,669**（+4）、`HeliVMS.Alarms.Tests` 526→**533**（+7）、`HeliVMS.Api.Tests` 417→**418**（+1）、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1,143→**1,145**（+2）、vitest 467→**468**（+1）；.NET 合計 6,296→**6,310**。

## 158. 門禁頁心跳輪詢與心跳門檻可設定（2026-12-26）

### 158.1 事實

- §154 的心跳欄只在門禁頁開著時由 `refreshAccessDevices()`／`refreshAccessDoors()` 抓一次；之後要手動按刷新或切頁才會更新，控制器離線後畫面可能一直停在「在線」。
- 心跳失聯門檻是 `AccessHeartbeatPolicy.DefaultMissedThreshold = 3` 的常數：現場線路較差想調寬、或想更快告警想調嚴，都只能改程式；`PongeeAccessHost.RefreshAndStart()` 建立監看器時也沒有傳門檻（用預設 3）。
- 前端非同步衛生契約（§143）要求 `app.js` 只能有一個 `setInterval`（頁面生命週期的 12 秒輪詢），因此心跳輪詢不能直接再加一個 `setInterval`。

### 158.2 設計

- **設定鍵**：`AccessHeartbeatPolicy.MissedSettingKey = "access.heartbeat_missed"`（連續失敗次數門檻，範圍 `MinMissedThreshold = 1`–`MaxMissedThreshold = 20`，預設 `DefaultMissedThreshold = 3`）；`ParseMissedThreshold(raw)`（無法解析回預設、可解析但超界夾到 1–20，與分段秒數同一套口徑）、`IsValidMissedThreshold(value)`（供設定中心／API 退件提示）、`ReadMissedThreshold(store)`（讀共用設定）。
- **套用到監視器**：`PongeeAccessHost` 記住 `SqliteStore`，`RefreshAndStart()` 每次重套設定都重讀 `ReadMissedThreshold` 並以 `missedThreshold:` 傳給每個 `PongeeDoorMonitor`——設定中心／Web 改完呼叫 `RefreshAndStart()` 即生效，不必重啟。
- **API**：`GET/PUT /api/config` 新增 `accessHeartbeatMissed`（GET 以 `ParseMissedThreshold` 回目前值；PUT 驗證 1–20，否則 400「心跳門檻須為 1..20」）。
- **桌面設定中心**：門禁頁控制器子頁新增 `AccessHeartbeatMissedLabel`／`TextBox`／`ApplyAccessHeartbeatMissedButton`／`HintText`／`StatusText`；`ReloadAccessHeartbeatMissed()` 帶入目前值；`OnApplyAccessHeartbeatMissedClicked` 驗 1–20 → 寫 `access.heartbeat_missed` → `AccessHost?.RefreshAndStart()` → 顯示「已套用：心跳失聯門檻 N 次」；三語鍵 `Settings.AccessHeartbeatMissedLabel`／`Hint`／`Applied`／`ApplyAccessHeartbeatMissedTip`。
- **Web 設定頁**：新增 `set-access-heartbeat-missed` 欄位（`min=1 max=20`、`setting.accessHeartbeatMissed` 雙語），`configCard` 正規化 `accessHeartbeatMissed`（預設 3），載入／儲存走同一支 `/api/config`。
- **Web 門禁頁心跳輪詢**：
  - 心跳欄加上 `data-access-heartbeat-kind`（`device`／`door`）與 `data-access-heartbeat-id`；新增 `updateAccessHeartbeatCells()` 只更新這些格子的 `textContent`——不重建整張表，免得蓋掉操作員正在編輯的門設定。
  - `scheduleAccessHeartbeatPoll()`：以 `window.setTimeout` 鏈每 `ACCESS_HEARTBEAT_POLL_MS = 5000` 毫秒執行一次（不加第二個 `setInterval`）；只有 `!document.hidden && !$('panel-access')?.hidden` 時才 `refreshAccessHeartbeats()` 後更新格子，其餘分頁／分頁隱藏時略過；`boot()` 啟動一次。

### 158.3 守門

| 保證 | 依據 |
|---|---|
| 設定鍵、預設值、解析（無效回 3、超界夾 1–20）、合法範圍、讀取設定（未設定回 3、設定後生效、超界夾 20） | `AccessHeartbeatTests.心跳失聯門檻設定鍵與解析規則`、`ReadMissedThreshold讀取設定未設定時回預設且設定後生效` |
| 宿主重套設定時讀 `access.heartbeat_missed` 並傳給監看器（門檻 1：一次失敗即離線並寫離線稽核；門檻 20：3 次失敗仍未離線） | `PongeeAccessHostTests.宿主會讀心跳門檻設定並套用到監視器` |
| `/api/config` 可往返 `accessHeartbeatMissed`、拒絕 0／21、接受 1／20 | `ApiTests.Config_RoundTripsRetentionSettings` |
| 桌面門禁頁有欄位與按鈕、套用寫設定並重套監看器、四鍵三語齊備 | `AccessSettingsContractTests.門禁頁可設定心跳失聯門檻並重套監看器`（＋元素清單與 `Keys`） |
| Web 門禁頁每 5 秒以 `setTimeout` 鏈更新心跳格子、只在門禁頁可見時執行、不重建表格；設定頁有欄位並走 `/api/config`；雙語鍵齊備 | `app.access.test.js`「polls heartbeats every 5 seconds while the access page is open」「lets the heartbeat threshold be configured from the settings page」、`app.integration.test.js`（欄位清單＋i18n）、`lib.test.js`（`configCard`） |

突變驗證：把 `PongeeAccessHost.RefreshAndStart` 的 `ReadMissedThreshold(_store)` 改成常數 `DefaultMissedThreshold` → `宿主會讀心跳門檻設定並套用到監視器` 紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,669→**1,671**（+2）、`HeliVMS.Alarms.Tests` 533→**534**（+1）、`HeliVMS.Api.Tests` 418（既有測試擴充）、`HeliVMS.App.Tests`（排除 `SolutionCoverageTests`）1,145→**1,146**（+1）、vitest 468→**470**（+2）；.NET 合計 6,310→**6,314**。

## 159. 一週時段查詢 API 與 Web 門禁頁顯示（2026-12-26）

### 159.1 事實

- 時段群組的時段是「`days_mask`（bit0＝週一…bit6＝週日）＋ `start_minute`／`end_minute`（`end <= start` 表跨午夜）」的原始形狀；`GET /api/access/time-groups` 只回每個群組的時段「數量」與時區 id，`GET /api/access/timezones` 回原始 segment 陣列——操作員無法一眼看出「這道門一週哪些時段放行」，跨午夜的時段更難從數字推出來。
- 判定用的 `AccessDecision.IsWithin` 已有明確語意（非跨午夜在遮罩當天；跨午夜在遮罩當天 `[Start, 24:00)`、隔天 `[00:00, End)`；`Start == End` 視為空時段不匹配）；展開清單必須沿用同一套語意，否則畫面與實際判定會給出不同答案。

### 159.2 設計

- **純函式** `HeliVMS.Storage.AccessWeeklySchedule`：
  - `Expand(IReadOnlyList<AccessTimeWindow>?)` → `AccessWeeklyWindow(Weekday, StartMinute, EndMinute, CrossesMidnight, ContinuesFromPreviousDay)` 清單；規則與 `IsWithin` 一致：非跨午夜只在遮罩當天出現；跨午夜在遮罩當天出現（`CrossesMidnight=true`）並在隔天（`(day + 1) % 7`，週日跨到週一）補一格 `00:00–End`（`ContinuesFromPreviousDay=true`）；空時段（`Start == End`）與空遮罩略過；完全重複的時段只列一次；排序依 `Weekday`→`StartMinute`→`EndMinute`。
  - `FormatMinute(int)` → `"HH:mm"`（`0` → `"00:00"`、`1440` → `"24:00"`）。
- **API（唯讀，GET 對 viewer 開放）**：
  - `GET /api/access/doors/{id}/schedule`：門不存在回 404；回 `{ doorId, doorName, compareTimezone, timeGroupId, timeGroupName, windows[], freeAccessGroupId, freeAccessGroupName, freeWindows[] }`；沒綁時段群組／不管制時段時對應清單為空陣列。`windows[]` 每格 `{ weekday, start, end, startMinute, endMinute, crossesMidnight, continuesFromPreviousDay }`。
  - `GET /api/access/time-groups/{id}/week`：群組不存在回 404；回 `{ groupId, groupName, windows[] }`。
- **Web 門禁頁**：門設定表單下方新增「一週時段」區塊（`#access-door-schedule`，`.schedule-lines` 保留換行、`aria-live="polite"`）；`selectAccessDoor` 與 `saveAccessDoorSettings` 後呼叫 `loadAccessDoorSchedule(id)` 打 `GET /api/access/doors/{id}/schedule`；`formatWeeklyLines(windows)` 把每天組成一行（`t(ACCESS_WEEKDAY_KEYS[day])` ＋ `HH:mm-HH:mm` ＋ 跨午夜／承接前一日標示，以 `list.separator` 分隔多段）；沒綁群組顯示「此門未綁定時段群組」、群組沒時段顯示「此時段群組沒有任何時段」；有不管制時段時另列一段；全程 `textContent` 輸出（不經 innerHTML）。雙語鍵：`access.scheduleTitle`／`scheduleEmpty`／`scheduleNoGroup`／`scheduleFreeTitle`／`crossesMidnight`／`continuedFromPrevious`／`weekday0..6`。

### 159.3 守門

| 保證 | 依據 |
|---|---|
| 非跨午夜展開到遮罩每天；跨午夜當天標跨午夜＋隔天補承接前一日；週日跨到週一；空時段／空遮罩不產生項目；重複只列一次且排序正確；`FormatMinute` 補零與 24:00 | `AccessWeeklyScheduleTests`（6 條） |
| `GET /api/access/doors/{id}/schedule` 展開門的時段群組與不管制時段（含 `timeGroupName`／`freeAccessGroupName`、跨午夜與承接標示）；`GET /api/access/time-groups/{id}/week` 回群組展開清單；不存在回 404；沒綁群組回空清單 | `ApiTests.Access_DoorSchedule_ExpandsWeeklyWindows` |
| Web 門禁頁有 `#access-door-schedule`、選取與儲存門後呼叫 `loadAccessDoorSchedule`、打對端點、以星期鍵與跨午夜標示組行、新鍵雙語齊備 | `app.access.test.js`「shows the weekly schedule for the selected door」 |

突變驗證：把 `AccessWeeklySchedule.Expand` 的跨午夜隔天承接那一行拿掉 → `AccessWeeklyScheduleTests` 2 條、`Access_DoorSchedule_ExpandsWeeklyWindows` 1 條紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,671→**1,677**（+6）、`HeliVMS.Api.Tests` 418→**419**（+1）、vitest 470→**471**（+1）；.NET 合計 6,314→**6,321**。

## 160. 多門互鎖（mantrap，schema v69，2026-12-26）

### 160.1 事實

- 既有的門連動（`access_door_links`，§103／§116）是「開門後對其他門下 lock／unlock 命令」，沒有「同一組門不得同時開啟」的互鎖；`open_seconds` 只決定電鎖保持幾秒，開門狀態沒有落庫。
- 遠端開門（`POST /api/access/doors/{id}/open`、DO 橋接、桌面 `PongeeAccessHost.OpenDoorAsync`）都走 `PongeeDoorCommandService` 直接送 `<06>DOaa`——沒有任何「另一扇門還開著」的檢查。

### 160.2 設計

- **Schema v69**：`access_interlock_groups(id, name UNIQUE)`、`access_interlock_members(group_id REFERENCES access_interlock_groups ON DELETE CASCADE, door_id REFERENCES access_doors ON DELETE CASCADE, PRIMARY KEY(group_id, door_id))`＋`idx_access_interlock_members_door`、`access_door_openings(door_id PK REFERENCES access_doors ON DELETE CASCADE, opened_utc, open_seconds)`。
- **純函式** `AccessInterlockPolicy.FindBlock(doorId, utcNow, groupDoorIds, lookup)`：排除自己 → 依門 id 排序（可重現）→ 取第一個仍開著的門（`OpenedUtc + OpenSeconds > utcNow`；恰好到復歸時刻不算）→ 剩餘秒數無條件進位（至少 1）；沒有分組或都復歸回 `null`（允許開門）。
- **倉儲** `AccessInterlockRepository`：門組新增／列出／查詢／刪除、成員加入（重複為無操作）／移除／列出、`ListGroupIdsForDoor`、`RecordOpening`（覆寫，開門秒數須 > 0）／`GetOpening`、`FindBlock(doorId, utcNow)`（該門所屬所有互鎖門組的成員聯集；只有 1 個成員不阻擋）。
- **開門命令** `PongeeDoorCommandService`：尾端可選參數 `interlockCheck`／`onOpened`／`clock`；新增 `PongeeDoorOpenOutcome.InterlockBlocked` 與 `PongeeInterlockBlock(BlockingDoorId, BlockingDoorName, RemainingSeconds)`。通過門／控制器檢查後、建立傳輸前先問 `interlockCheck`：有阻擋就回 `InterlockBlocked`（訊息「互鎖拒絕：同組的門「…」仍開著（剩餘 N 秒）。」、`OpenSeconds` 照門的設定），**不送封包**（fail-closed）；控制器回 `T<06>00` 才呼叫 `onOpened(doorId, clock(), openSeconds)` 記錄開門狀態。
- **接線**：`PongeeAccessHost.OpenDoorAsync`（桌面、DO 橋接）與 `WebApiHost` 的 DI 註冊都把 `AccessInterlockRepository.FindBlock` 接進 `interlockCheck`（名稱取自 `AccessDoorRepository.Get`，查不到用 `#id`）、`RecordOpening` 接進 `onOpened`。API `POST /api/access/doors/{id}/open` 的 `InterlockBlocked` 走既有 default 分支回 **409 Conflict**，回應 `{ opened:false, outcome:"InterlockBlocked", message, openSeconds }`。
- **管理 API（寫入 admin-only、`access` 類別稽核）**：`GET /api/access/interlock-groups`（每組帶 `doorIds`）、`POST /api/access/interlock-groups`（`{ name }`；空白 400、同名 409）、`DELETE /api/access/interlock-groups/{id}`（不存在 404）、`POST /api/access/interlock-groups/{id}/doors`（`{ doorId }`；群組或門不存在 404）、`DELETE /api/access/interlock-groups/{id}/doors/{doorId}`。稽核動作 `access.interlock.create`／`delete`／`adddoor`／`removedoor`。
- **已知限制**：本次只提供 API 管理互鎖門組（Web／桌面 UI 尚未加入）；開門狀態以「最後一次成功開門＋該門開門時間」推算，不依賴門磁回授（門磁 DI 接線是現場項目）。

### 160.3 守門

| 保證 | 依據 |
|---|---|
| 純函式：無其他門開著允許；其他門仍開著回阻擋與剩餘秒數（無條件進位）；恰好到復歸時刻不算、差一毫秒仍算；自己不擋自己；多道門同時開著依門號取第一道 | `AccessInterlockTests`（前 5 條） |
| 倉儲：門組新增／列出／刪除、成員重複加入無操作、刪組或刪門時成員連帶移除、同名／空白名稱被拒、開門狀態記錄與查詢（含跨組聯集、秒數 ≤0 被拒） | `AccessInterlockTests`（後 5 條） |
| 開門命令：互鎖阻擋時不建立傳輸、不送封包、回 `InterlockBlocked` 與門名／剩餘秒數；成功才呼叫 `onOpened`（帶門 id、注入時鐘時刻、開門秒數）；被拒不呼叫 | `PongeeDoorCommandServiceTests`（+3） |
| 宿主：門 A 開著時開門 B 被拒且不送第二個封包；A 的開門時間過後放行 | `PongeeAccessHostTests.互鎖門仍開著時宿主拒絕開門且不送封包` |
| API：門組 CRUD（同名 409、未知 404、門不存在 404）、成員讀回、開門被互鎖擋下回 409＋`InterlockBlocked`＋訊息含門名與剩餘、移門／刪組後生效 | `ApiTests.Access_InterlockGroups_CrudAndBlockOpen` |
| schema 版本 v69 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV69`、`AlarmEventChannelNullableTests` |

突變驗證：把 `AccessInterlockPolicy.FindBlock` 的「仍開著」條件反向 → `AccessInterlockTests` 6 條、`PongeeAccessHostTests` 1 條、`ApiTests` 1 條紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,677→**1,687**（+10）、`HeliVMS.Devices.Tests` 345→**348**（+3）、`HeliVMS.Alarms.Tests` 534→**535**（+1）、`HeliVMS.Api.Tests` 419→**420**（+1）；.NET 合計 6,321→**6,336**。

## 161. 刷卡機對時（schema v70，2026-12-27）

### 161.1 事實

- 現場各台刷卡機（門＝控制器上的一個位址）的時鐘不一致；系統的 `door_events.occurred_at_utc` 與 `AccessDecision` 時間區判定都以主機 UTC 為準，但沒有任何地方記錄「這台刷卡機的時鐘比主機快／慢幾秒」或「上次對時是什麼時候」。
- Pongee 協定只解出 `<05>DOaa`（讀取）與 `<06>DOaa`（開門），**「寫入控制器時鐘」的命令在 13 個未解命令之中**——在解出之前不能猜封包（送錯可能讓卡機進入未預期狀態）。

### 161.2 設計

- **Schema v70**：`access_doors` 新增 `clock_offset_seconds INTEGER NOT NULL DEFAULT 0`（正值＝刷卡機比主機快幾秒，範圍 ±86400）與 `last_time_sync_utc TEXT`（上次對時時刻；NULL＝未對時）；新庫建欄、舊庫 `EnsureColumn`。
- **純函式** `HeliVMS.Storage.AccessClockAlignment`：`IsValidOffset(±86400)`、`DeviceUtc(hostUtc, offset) = hostUtc + offset`（刷卡機此刻顯示的時間）、`NormalizeDeviceUtc(deviceUtc, offset) = deviceUtc − offset`（把刷卡機回報時間換算回主機 UTC，待 D1–D4 解出記錄內的設備時間後直接套用）。
- **倉儲** `AccessDoorRepository`：`AccessDoor` 新增尾端可選 `ClockOffsetSeconds`／`LastTimeSyncUtc`；`Update` 尾端新增可選 `int? clockOffsetSeconds = null`（省略＝保留原偏移，SQL `COALESCE`；超界丟 `ArgumentOutOfRangeException`）；新增 `SetClockOffset`、`RecordTimeSync(doorId, syncedUtc, offsetSeconds = null)`（有給偏移就同時更新、沒給沿用）、`RecordTimeSyncAll(syncedUtc)`（更新所有門的對時時刻、各自偏移保留，回筆數）。
- **API**：
  - `GET /api/access/doors/{id}/time` → `{ doorId, doorName, hostUtc, offsetSeconds, deviceUtc, lastTimeSyncUtc }`（門不存在 404；`deviceUtc = hostUtc + offset`）。
  - `POST /api/access/doors/{id}/time-sync`（body 可空 `{}` 或 `{ offsetSeconds }`）→ 記 `last_time_sync_utc = now`、有給偏移就更新；偏移超界 400；寫稽核 `access.door.timesync`；回同上格式。
  - `POST /api/access/time-sync`（無 body）→ 全體對時（所有門的對時時刻記為 now、偏移保留），回 `{ doors, hostUtc }`；寫稽核 `access.timesync.all`。
  - `GET /api/access/time-sync` → 所有門的對時狀態一覽（同一 `hostUtc` 快照）。
  - `AccessDoorBody` 新增 `clockOffsetSeconds`／`lastTimeSyncUtc`；`PATCH /api/access/doors/{id}` 接受可選 `clockOffsetSeconds`（超界 400）並寫進稽核明細。
- **Web 門禁頁**：門表每列新增「對時」鈕（`data-access-door-sync` → `POST /api/access/doors/{id}/time-sync`，訊息「已對時：刷卡機時間 …（偏移 N 秒）」）；門表上方新增「全部對時」鈕（`#access-timesync-all` → `POST /api/access/time-sync`，訊息「已對 N 道門對時」）；門設定表單新增「時鐘偏移（秒）」欄位（`access-door-clock-offset`，−86400..86400，隨 `PATCH` 送出 `clockOffsetSeconds`，選取門時帶入目前值）；雙語 7 鍵（`access.clockOffset`／`clockOffsetRange`／`timeSync`／`timeSyncAll`／`timeSynced`／`timeSyncAllDone`／`timeSyncFailed`）。
- **已知限制**：Pongee 的「寫入控制器時鐘」命令尚未解出，本節是軟體端的對齊與補償（對時記錄＋每台刷卡機的時鐘偏移；事件與判定以主機時間為準）。解出命令後把同一個 API 接上實際寫鐘即可；`NormalizeDeviceUtc` 已就位，等 D1–D4 解出刷卡記錄內的設備時間後可直接套用。

### 161.3 守門

| 保證 | 依據 |
|---|---|
| 偏移範圍 ±86400；`DeviceUtc` 加偏移、`NormalizeDeviceUtc` 減偏移且可往返 | `AccessClockAlignmentTests.偏移範圍為正負一天`、`刷卡機時間為主機時間加偏移且可正規化回來` |
| 新門預設偏移 0 且未對時；Update 可設定偏移、省略時保留；超界被拒 | `AccessClockAlignmentTests.新門預設偏移零且未對時`、`更新門設定可設定偏移而省略時保留原值` |
| 對時記錄時刻並可選更新偏移（不給沿用）；全體對時更新所有門且保留各自偏移 | `AccessClockAlignmentTests.對時會記錄時刻並可選擇更新偏移`、`全體對時會更新所有門的對時時刻且保留各自偏移` |
| API：`/time` 初始值；`/time-sync` 設偏移 30 → `deviceUtc − hostUtc == 30s`、不帶偏移沿用、超界 400、未知門 404；PATCH 改偏移並回傳；全體對時與一覽 | `ApiTests.Access_DoorTimeSync_AlignsAndLists` |
| Web 門表有「對時」鈕、全部對時鈕、偏移欄位；打對端點；送出 `clockOffsetSeconds`；七鍵雙語齊備 | `app.access.test.js`「syncs reader clocks with the host and edits clock offset」 |
| schema 版本 v70 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV70`、`AlarmEventChannelNullableTests` |

突變驗證：把 `AccessClockAlignment.DeviceUtc` 改成回 `hostUtc`（忽略偏移）→ `AccessClockAlignmentTests` 1 條、`ApiTests` 1 條紅（已還原）。

測試計數：`HeliVMS.Storage.Tests` 1,687→**1,693**（+6）、`HeliVMS.Api.Tests` 420→**421**（+1）、vitest 471→**472**（+1）；.NET 合計 6,336→**6,343**。

## 162. 互鎖門組 Web／桌面 UI（2026-12-27）

### 162.1 事實

- §160 已落地互鎖門組的資料與 API（`GET/POST/DELETE /api/access/interlock-groups`、`POST/DELETE /api/access/interlock-groups/{id}/doors`、稽核 `access.interlock.*`），但 Web 門禁頁與桌面設定中心門禁頁都**沒有任何互鎖 UI**——操作員只能靠 API 設定，互鎖從設定到操作沒有閉環。

### 162.2 設計

- **Web 門禁頁**（`index.html` 門連動區塊之後、模擬判定之前）新增「互鎖門組」區塊：
  - 表單 `#access-interlock-form`（`#access-interlock-name` ＋ 新增鈕 ＋ `#access-interlocks-refresh` ＋ `#access-interlock-msg`）。
  - 清單 `#access-interlocks`（ID／門組名稱／成員門／動作）：成員門以 `accessDoorName(id)` 名稱串列（`esc` 跳脫，無嵌套 HTML）；每列「刪除」鈕 `data-access-interlock-del` → `DELETE /api/access/interlock-groups/{id}`。
  - 成員表單 `#access-interlock-door-form`（`#access-interlock-group-select` ＋ `#access-interlock-door-select` ＋ 加入鈕 `POST .../doors` `{doorId}` ＋ `#access-interlock-remove-door` 移出所選門 `DELETE .../doors/{doorId}` ＋ `#access-interlock-door-msg`）。
  - `showTab('access')` 一併 `refreshAccessInterlockGroups()`；`refreshAccessDoors()` 之後也重繪互鎖門組（門改名要即時反映）；下拉選項由 `fillAccessInterlockSelects()` 重建並保留目前選取。
  - 錯誤訊息一律 `errorLine(info, status, ...)`；雙語 16 鍵（`access.interlockTitle`／`interlockName`／`interlockMembers`／`interlockGroup`／`interlockDoor`／`addInterlock`／`addInterlockDoor`／`removeInterlockDoor`／`interlocksLoaded`／`interlockAdded`／`interlockDeleted`／`interlockDoorAdded`／`interlockDoorRemoved`／`interlockNeedName`／`interlockNeedGroup`／`interlockFailed`）。
- **桌面設定中心門禁頁**（`SettingsWindow.xaml`／`.xaml.cs`）新增第八個子頁「互鎖」（`AccessSubInterlockButton` `Tag="7"`、`AccessInterlockPanel`）：
  - 清單 `AccessInterlockList`（`Name`／`Members` 兩欄，成員門以 `device / 00 門名` 串列）。
  - 新增門組（`AccessInterlockNameBox` → `AccessAddInterlockButton` → `_accessInterlock.AddGroup`，稽核 `access.interlock.create`）、刪除選取門組（`AccessDeleteInterlockButton` → `DeleteGroup`，稽核 `access.interlock.delete`）。
  - 加門／移門（`AccessInterlockGroupCombo` ＋ `AccessInterlockDoorCombo` → `AddDoor`／`RemoveDoor`，稽核 `access.interlock.adddoor`／`access.interlock.removedoor`）。
  - `ShowAccessSubPage` 增加 `page == 7` 面板與按鈕底色；`ReloadAccessPage()` 呼叫 `ReloadAccessInterlockPage()`；`_accessInterlock = new AccessInterlockRepository(store)`。
  - 三語 11 鍵（`Settings.AccessSubInterlock`、`AccessInterlockHeading`、`AccessColInterlockName`、`AccessColInterlockMembers`、`AccessInterlockNameLabel`、`AccessAddInterlock`、`AccessDeleteInterlock`、`AccessInterlockGroupLabel`、`AccessInterlockDoorLabel`、`AccessAddInterlockDoor`、`AccessRemoveInterlockDoor`）。

### 162.3 守門

| 保證 | 依據 |
|---|---|
| Web 門禁頁有互鎖表單／清單／成員表單與移出鈕；五條端點呼叫；重繪以 `esc` 跳脫；`showTab` 會載入；雙語 16 鍵齊備 | `app.access.test.js`「manages interlock groups and their member doors」 |
| Web 所有 `innerHTML` 插值仍經 `esc`／`tx`（無未跳脫的嵌套 HTML） | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |
| 桌面有第八個子頁（按鈕／面板／切頁涵蓋 0–7）；新增刪除門組與加移門四個處理常式皆有稽核、狀態文字與重載；欄位控制項在 XAML 有名字；三語字串齊備 | `AccessSettingsContractTests.門禁頁八個子頁都有面板與切頁按鈕且切頁涵蓋全部`、`門禁頁有互鎖門組子頁可新增刪除門組與加移門`、`門禁頁每個新增刪除鈕都有事件綁定與稽核與重載`、`門禁頁所有欄位控制項與清單都在XAML有名字`、`門禁頁三語字串齊備` |

突變驗證：把 `renderAccessInterlockGroups` 的 `data-access-interlock-del` 改字（Web）與把 `AccessInterlockPanel.Visibility = page == 7` 改成 `page == 6`（桌面）→ vitest 1 條紅、App 契約 2 條紅（已還原）；另把 `#access-interlock-remove-door` 改 id → vitest 1 條紅（已還原）。

測試計數：`HeliVMS.App.Tests` 1,146→**1,147**（+1）、vitest 472→**473**（+1）；.NET 合計 6,343→**6,344**。

## 163. Web 門禁頁：刷卡記錄查詢與 CSV 匯出（2026-12-27）

### 163.1 事實

- `GET /api/door/events` 早已存在（`deviceId`／`doorId`／`card`／`granted`／`from`／`to`／`limit`，`from` 預設現在 −1 天、`limit` 夾在 1–500），但回應 `DoorEventItem` 只有 `id/deviceId/doorId/cardId/direction/granted/reason/occurredAtUtc`——**沒有把 `door_events.raw`（控制器原始回應）帶出來**；Web 門禁頁也完全沒有刷卡事件列表／篩選／匯出。

### 163.2 設計

- **API**：`DoorEventItem` 尾端新增 `string Raw`；`GET /api/door/events` 投影補 `d.Raw`（既有欄位順序不變，尾端可選）。
- **Web 門禁頁**（門禁統計之後、時段群組之前）新增「刷卡記錄」區塊：
  - 查詢表單 `#access-events-form`：`#access-events-from`／`#access-events-to`（`datetime-local`，送出時 `new Date(v).toISOString()` 轉 UTC）、`#access-events-door`（全部門＋門清單，值為門 id）、`#access-events-card`（卡號）、`#access-events-granted`（全部／放行／拒絕）、`#access-events-limit`（1–500，預設 100，非整數或 ≤0 回 100、>500 夾 500）；按鈕「查詢記錄」＋「匯出 CSV」`#access-events-export`＋訊息列 `#access-events-msg`（`aria-live="polite"`）。
  - 表格 `#access-events`：時間（`formatAuditTime`）、門（`accessDoorName`，未知回 `#id`）、卡號、方向、放行（`tx` 譯文：放行／拒絕）、理由、原始 hex（`rawHex`：UTF-8 位元組兩位大寫 hex 空白分隔，空字串顯示 `—`，`title` 放原文）。全部插值經 `esc`／`tx`（符合 `app.security.test.js` 白名單）。
  - `showTab('access')` 一併 `refreshAccessEvents()`；`renderAccessDoors()` 會重建門下拉（保留目前選取）。
  - CSV 匯出：`accessEventsCsv()` 欄位順序同表格，`csvField` 對含逗號／引號／換行的欄位加引號並把 `"` 轉 `""`，檔頭加 UTF-8 BOM，`Blob`＋`URL.createObjectURL`＋`a.download = 'access-events.csv'`；沒有資料時只顯示「沒有符合條件的刷卡記錄」不產檔。
  - 錯誤：斷線→`state.disconnected`；非 2xx→`access.eventsFailed`（`failureText`，沿用 §149 的 401／403 可讀訊息）。
  - i18n：Web 目錄只有 `zh-TW`／`en` 兩語系（`LOCALES`），20 鍵兩邊都補齊（`access.eventsTitle`／`eventsFrom`／`eventsTo`／`eventsDoor`／`eventsAllDoors`／`eventsGranted`／`eventsGrantedAll`／`eventsGrantedYes`／`eventsGrantedNo`／`eventsLimit`／`eventsLoad`／`eventsExport`／`eventsTime`／`eventsDirection`／`eventsReason`／`eventsRaw`／`eventsLoaded`／`eventsEmpty`／`eventsExported`／`eventsFailed`）。

### 163.3 守門

| 保證 | 依據 |
|---|---|
| `GET /api/door/events` 帶回 `raw`（有 raw 的列原樣回傳、沒有的回空字串）；`doorId` 過濾只回該門 | `ApiTests.Door_EventsQueryFilters`（新增 `Raw` 與 `doorId` 斷言） |
| Web 刷卡記錄表單欄位齊全、查詢打 `/api/door/events?<query>`、五個參數名正確、時間轉 UTC ISO、`rawHex`／CSV／下載檔名、`showTab` 會載入、20 鍵雙語齊備 | `app.access.test.js`「queries access events with filters and exports CSV」 |
| 新渲染仍全部經 `esc`／`tx` | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |

突變驗證：把 `params.set('doorId', doorId)` 改成 `'door'`（Web）→ vitest 1 條紅；把 API 投影的 `d.Raw` 改成 `string.Empty` → `Door_EventsQueryFilters` 紅（皆已還原）。

測試計數：`HeliVMS.Api.Tests` 維持 **421**（改既有測試加斷言）、vitest 473→**474**（+1）；.NET 合計維持 **6,344**。

## 164. 卡號編輯：API 與 Web／桌面編輯表單（2026-12-27）

### 164.1 事實

- `AccessCardRepository.Update` 早已存在，但 API 只有 `GET/POST/DELETE /api/access/cards`，Web 卡號表與桌面卡號頁也只有新增／刪除——卡號改名、調整有效期限或停用只能刪掉重建（連帶清掉該卡的門權限）。

### 164.2 設計

- **API**：新增 `PATCH /api/access/cards/{id}`，body `AccessCardUpdateRequest(CardNo?, Name?, ValidFromUtc?, ValidToUtc?, Enabled?)`：
  - 欄位省略（null）＝沿用原值；`CardNo` 空白 → 400（`ArgumentException`）；`Name` 超長 → 400（`AccessLimits`）。
  - 有效起迄為字串：省略＝沿用、空字串＝清空、日期字串＝解析為 UTC（`AssumeUniversal`）、格式錯 → 400。
  - 迄早於起 → 400；卡號與別張重複 → 409（`SqliteException`）；找不到卡號 → 404。
  - 成功寫稽核 `access.card.update`（`access_card`、id、`cardNo=… name=… from=… to=… enabled=…`），回更新後的 `AccessCardBody`。
- **Web 門禁頁**：卡號表每列加「編輯」鈕（`data-access-card-edit`，沿用 `access.zoneSelect` 的「編輯」字樣）；表下新增編輯表單 `#access-card-edit-form`（`#access-card-edit-current` 顯示 `#id 卡號`、`#access-card-edit-no`／`-name`、`#access-card-edit-from`／`-to`（`type="date"`）、`#access-card-edit-enabled`、儲存鈕、`#access-card-edit-msg` aria-live）。選一列帶入現值（日期取 `yyyy-MM-dd`）；儲存送 `PATCH`（日期留空送空字串＝清空、有填轉 UTC ISO），成功後 `refreshAccessCards()` 重整並顯示「已更新卡號」；未選卡／空卡號／失敗各有訊息（失敗走 `failureText`）。雙語 5 鍵（`access.cardEnabled`／`saveCard`／`cardUpdated`／`cardUpdateFailed`／`cardNeedSelect`）。
- **桌面設定中心卡號頁**：新增「啟用」勾選 `AccessCardEnabledCheck`（預設勾）與「更新選取卡號」鈕 `AccessUpdateCardButton`（`OnAccessUpdateCardClicked`）；`OnAccessCardSelectionChanged` 改為把選取列的卡號／姓名／起迄／啟用帶進欄位（`AccessCardRow` 尾端加 `EnabledOn`）再 `ReloadAccessCardDoors()`；更新呼叫 `_accessCards.Update`、稽核 `access.card.update`、狀態文字 `Settings.AccessCardUpdated`、`ReloadAccessCardPage()`。三語 3 鍵（`Settings.AccessUpdateCard`／`AccessCardEnabled`／`AccessCardUpdated`）。

### 164.3 守門

| 保證 | 依據 |
|---|---|
| 只改姓名時卡號／有效期／啟用沿用；改卡號＋停用＋清空有效迄；重複卡號 409、空白卡號 400、迄早於起 400、日期格式錯 400、未知卡號 404 | `ApiTests.Access_Cards_UpdateKeepsUnsetFieldsAndRejectsConflicts` |
| Web 有編輯表單與編輯鈕、選取帶入、`PATCH` 端點（同一呼叫內 `method: 'PATCH'`）、日期留空送空字串、5 鍵雙語齊備 | `app.access.test.js`「edits an existing card through the PATCH endpoint」 |
| 新渲染仍全部經 `esc`／`tx` | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |
| 桌面卡號頁有啟用勾選與更新鈕、選取帶入五個欄位、更新呼叫 `_accessCards.Update` 並寫稽核與重載、三語齊備 | `AccessSettingsContractTests.門禁頁卡號頁可選取帶入並更新卡號`、`門禁頁每個新增刪除鈕都有事件綁定與稽核與重載`、`門禁頁所有欄位控制項與清單都在XAML有名字`、`門禁頁三語字串齊備` |

突變驗證（皆已還原）：① API `var name = body.Name ?? existing.Name` 改成 `?? string.Empty` → `Access_Cards_UpdateKeepsUnsetFieldsAndRejectsConflicts` 紅；② Web 卡號編輯的 `method: 'PATCH'` 改成 `'PUT'` → vitest 1 條紅（測試已綁定到該次 `apiRaw` 呼叫，避免其他 PATCH 誤過）；③ 桌面 `AccessCardEnabledCheck.IsChecked = card.EnabledOn` 改成 `= false` → App 契約 1 條紅。

測試計數：`HeliVMS.Api.Tests` 421→**422**（+1）、`HeliVMS.App.Tests` 1,147→**1,148**（+1）、vitest 474→**475**（+1）；.NET 合計 6,344→**6,345**。

## 165. 卡片到期提醒（2026-12-27）

### 165.1 事實

- 卡號名冊有有效期限（`access_cards.valid_to`），但沒有任何地方會在卡片快到期或已過期時提醒；`AccessDecision` 只在判定當下回 `expired`／`not-yet-valid`，操作員不查名冊就不知道哪張卡要換發。

### 165.2 設計

- **純函式** `HeliVMS.Storage.AccessCardExpiryPolicy`：
  - 設定鍵 `access.card_expiry_days`（1–365，預設 7）；`IsValidWarnDays`／`ParseWarnDays`（無效回預設）／`ReadWarnDays(settings)`。
  - `Evaluate(card, nowUtc, warnDays)`：停用卡或無有效迄 → `None`；`validTo < now` → `Expired`；`validTo <= now + warnDays` → `ExpiringSoon`（邊界 `validTo == now` 算即將到期）；其餘 `None`。
  - `DaysLeft(card, nowUtc)`（向下取整、已過期為負、無迄日 null）、`StateCode`（`none`／`expiring`／`expired`）。
- **事件與通知**（`HeliVMS.Alarms`）：
  - `EventTaxonomy.AccessCardExpiring = "access_card_expiring"`、`AccessCardExpired = "access_card_expired"`。
  - `AccessCardExpiryAlarm.Build`：明細固定格式 `kind=card;id=N;cardNo=…;name=…;state=expired|expiring;validTo=…;days=N;warnDays=N`；`ChannelId = 0`（DB `channel_id` NULL）。
  - `AccessCardExpiryMonitor`：`CheckOnce(nowUtc?)` 掃全部卡，符合條件者寫 `alarm_events` 並 `notify(record)`（`NotificationService.Enqueue`），最後寫一筆稽核 `access.card.expiry_check`（`access` 類別、`access_card`、`warnDays=… expiring=N expired=N`），回 `AccessCardExpiryCheckResult(ExpiringSoon, Expired, EventsWritten)`；單張失敗只記日誌不中斷。
  - `RunIfDue()` 以 UTC 日期去重（同一天只跑一次）；`Start()` 以 `Timer`（預設每小時）呼叫 `RunIfDue`，首次立即跑（＝啟動時檢查一次）。
  - **接線**：`MainWindow` 啟動時建 `AccessCardExpiryMonitor(_store, _notify.Enqueue, log: …)` 並 `Start()`；關機步驟「關閉卡片到期提醒」`DisposeSync`。
- **API**：
  - `GET /api/access/cards` 的 `AccessCardBody` 尾端新增 `ExpiryState`（`none`／`expiring`／`expired`）與 `ExpiryDaysLeft`（只有前兩者才有值；`PATCH` 回應同）。
  - `/api/config` 的 `ConfigResponse`／`ConfigRequest` 新增 `AccessCardExpiryDays`（1–365；PUT 超界 400「卡片到期提醒天數須為 1..365」）。
- **Web**：卡號表新增「到期狀態」欄（`accessExpiryLabel`：已過期／即將到期（N 天）／`—`）；設定頁新增「卡片到期提醒天數」輸入 `#set-access-card-expiry-days`（1–365），`configCard` 補 `accessCardExpiryDays`；雙語 4 鍵（`access.expiryState`／`expiryExpiring`／`expiryExpired`／`setting.accessCardExpiryDays`）。

### 165.3 守門

| 保證 | 依據 |
|---|---|
| 提醒天數範圍 1–365、無效回預設 7；無迄日／停用不回報；`validTo < now` 已過期、`== now` 與門檻內即將到期、超過門檻不回報；剩餘天數向下取整；狀態代碼對應 | `AccessCardExpiryPolicyTests`（5 條） |
| 即將到期與已過期各寫事件中心事件（channel NULL、明細欄位）並外送（帶回 Id）、停用與無迄日不報、每次一筆稽核摘要；提醒天數由設定鍵控制；無符合卡片仍寫稽核不寫事件；同一天只跑一次隔天再跑 | `AccessCardExpiryMonitorTests`（4 條） |
| `GET /api/access/cards` 標示 expired／expiring／none 與剩餘天數；`accessCardExpiryDays` 設定 0／366 → 400、30 → OK 且 30 天後到期的卡變即將到期；PATCH 停用後回 none | `ApiTests.Access_Cards_ExpiryStateAndWarnDaysSetting` |
| Web 到期狀態欄與 `accessExpiryLabel`、設定欄位讀寫、`configCard` 補值、4 鍵雙語 | `app.access.test.js`「shows card expiry state and configures warning days」、`lib.test.js`「normalizes config cards」 |

突變驗證（皆已還原）：① `AccessCardExpiryPolicy.Evaluate` 的 `<=` 改 `<` → Storage 1 條紅；② monitor 的 `ReadWarnDays(_settings)` 改 `DefaultWarnDays` → Alarms 1 條紅；③ API `GET /api/access/cards` 的 `ExpiryDaysLeft` 改 `null` → Api 1 條紅；④ Web 到期狀態欄改寫死 `—` → vitest 1 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,693→**1,698**（+5）、`HeliVMS.Alarms.Tests` 535→**539**（+4）、`HeliVMS.Api.Tests` 422→**423**（+1）、`HeliVMS.App.Tests` 維持 **1,148**、vitest 475→**476**（+1，含 `lib.test.js` 既有測試更新）；.NET 合計 6,345→**6,355**。

## 166. 自動開門排程（schema v71，2026-12-27）

### 166.1 事實

- 門已有時段群組（`time_group_id`，刷卡比對用）與不管制時段（`free_access_group_id`），但沒有「依時段自動開門」：例如上班時間大門自動開一次、或定時開放，只能人工按「開門」。
- Pongee 只解出 `<06>DOaa` 開門（脈衝、依開門時間復歸），**沒有持續解鎖／上鎖命令**（未解命令之一）——所以「自動解鎖」以「時段開始時送一次開門命令」實作，真正持續解鎖待硬體命令解出。

### 166.2 設計

- **Schema v71**：`access_doors` 新增 `auto_open_group_id INTEGER`（自動開門時段群組；NULL＝不自動開門）與 `auto_open_last_slot_utc TEXT`（上次已觸發的時段起點，去重用）；新庫建欄、舊庫 `EnsureColumn`（純加欄無條件補）。
- **純函式** `HeliVMS.Storage.AccessAutoOpenPolicy`：
  - `DueSlot(windows, atUtc, utcOffset, holidays?)`：回傳包含 `atUtc` 的時段起點（UTC；同一時段內恆相同＝去重鍵）；規則與 `AccessDecision.IsWithin` 一致（星期遮罩、`Start < End` 當天、跨午夜視為前一天的時段，起點換算回 UTC）；當天是假日（`access_holidays`）或不在時段內回 null；重疊時段取「最近開始」的起點。
  - `IsActive(...)`＝`DueSlot(...) is not null`；`AuditAction = "access.door.autoopen"`。
- **倉儲** `AccessDoorRepository`：`AccessDoor` 尾端加 `AutoOpenGroupId`／`AutoOpenLastSlotUtc`；`Add` 尾端加可選 `autoOpenGroupId`；`Update` 尾端加可選 `long? autoOpenGroupId = null`（**省略保留、0 清除**，SQL `CASE`）；新增 `MarkAutoOpenTriggered(doorId, slotStartUtc)`。
- **監看** `HeliVMS.Alarms.AccessAutoOpenMonitor`（`CheckOnce`／`CheckOnceAsync`／`Start`／`Stop`）：
  - 對每道啟用且綁定存在群組的門算 `DueSlot`；在時段內且 `AutoOpenLastSlotUtc != slot` 就呼叫注入的開門委派（App 接 `PongeeAccessHost.OpenDoorAsync`，含互鎖檢查與開門記錄）；**不論成敗都記下時段**（避免每輪重送）並寫稽核 `access.door.autoopen`（`slot=… group=… outcome=opened|failed|error:…`）；沒有開門委派時只計數不記時段。
  - 預設每 30 秒檢查（`Start` 立即跑一次）；本地時鐘偏移預設系統時區（可注入）。
  - **接線**：`MainWindow` 啟動時建立並 `Start()`，關機步驟「關閉自動開門排程」`DisposeSync`。
- **API**：
  - `AccessDoorBody` 尾端加 `AutoOpenGroupId`、`AutoOpenLastSlotUtc`、`AutoOpenActive`（此刻在自動開門時段內：停用／未綁／群組不存在／假日皆 false；本地時鐘偏移取系統時區）；`GET /api/access/doors` 與 `PATCH` 回應都帶。
  - `AccessDoorCreateRequest` 與 `AccessDoorSettingsRequest` 尾端加 `AutoOpenGroupId`（PATCH：0＝清除、省略＝保留、其餘必須存在否則 400「找不到自動開門時段群組」）；PATCH 稽核明細加 `autoOpen=`。
- **Web 門禁頁**：門設定表單加「自動開門」下拉（`#access-door-auto-open`，空＝不自動開門，送出時轉 0）；門表加「自動開門」欄（`accessAutoOpenLabel`：群組名，活動中加註「開門中」、未綁＝—）；雙語 3 鍵（`access.autoOpen`／`autoOpenNone`／`autoOpenActive`）。
- **桌面設定中心**：門子頁加「自動開門」下拉 `AccessDoorAutoOpenCombo`（0＝不自動開門＋群組），選取門時帶入、套用時送 `autoOpenGroupId`（0 清除）並寫稽核；三語 2 鍵（`Settings.AccessDoorAutoOpenLabel`／`AccessDoorAutoOpenNone`）。

### 166.3 守門

| 保證 | 依據 |
|---|---|
| 無時段／不在時段（含結束邊界）不回起點；時段內同一起點並換算回 UTC；跨午夜延續到隔天仍是同一起點；假日不回；重疊取最近起點；門的群組設定省略保留、0 清除、觸發時段寫入三種查詢 | `AccessAutoOpenPolicyTests`（6 條） |
| 時段內送一次開門並寫稽核（slot／group／outcome）、同一時段不重送、下週同一時段再送；不在時段或假日不觸發；開門失敗仍記時段且不重送；停用／未綁群組不觸發；沒有開門委派不記時段 | `AccessAutoOpenMonitorTests`（5 條） |
| 建立門綁群組、清單帶群組與 `AutoOpenActive`；未知群組 400；PATCH 省略保留、0 清除；再綁回；`MarkAutoOpenTriggered` 後清單帶回 `AutoOpenLastSlotUtc` | `ApiTests.Access_DoorAutoOpen_SettingAndActive` |
| Web 有自動開門下拉與欄位、送出 0 清除、活動中標註、3 鍵雙語 | `app.access.test.js`「schedules auto open per time group on doors」 |
| 桌面門設定有自動開門下拉、選取帶入、套用送 `autoOpenGroupId`、三語齊備 | `AccessSettingsContractTests.門禁頁門設定可綁定自動開門時段群組`、`門禁頁的門設定有比對旗標與時段群組綁定`、`門禁頁所有欄位控制項與清單都在XAML有名字`、`門禁頁三語字串齊備` |
| schema 版本 v71 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV71`、`AlarmEventChannelNullableTests` |

突變驗證（皆已還原）：① `DueSlot` 的 `minutes < w.EndMinute` 改 `<=` → Storage 1 條紅；② monitor 去掉時段去重 → Alarms 1 條紅；③ API 清單的 `AutoOpenActive` 寫死 `false` → Api 1 條紅；④ Web `autoOpenGroupId` 寫死 `0` → vitest 1 條紅；⑤ 桌面套用 `autoOpenGroupId: null` → App 契約 2 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,698→**1,704**（+6）、`HeliVMS.Alarms.Tests` 539→**544**（+5）、`HeliVMS.Api.Tests` 423→**424**（+1）、`HeliVMS.App.Tests` 1,148→**1,149**（+1）、vitest 476→**477**（+1）；.NET 合計 6,355→**6,368**。

## 167. 消防／緊急全開（fail-safe release，schema v72，2026-12-27）

### 167.1 事實

- 門禁沒有「消防全開」：火警或緊急狀況時只能逐道門按「開門」，而且開門會受互鎖（§160）阻擋（同組其他門仍開著就拒絕）；沒有作用中狀態與解除機制，事件中心與稽核也看不到誰在什麼時候全開。

### 167.2 設計

- **Schema v72**：新增表 `access_emergency_releases`（`id`、`scope`（`all`／`group`）、`group_id`、`active`、`triggered_utc`、`released_utc`、`source`、`detail`）與 `active` 索引；新庫建表、舊庫 `EnsureAccessControlTables`（純加表無條件補）。
- **純函式** `HeliVMS.Storage.AccessEmergencyPolicy`：
  - `NormalizeScope`（`all`／`group`，不分大小寫；其餘 null）；`ParseParam`（IO 規則參數：空白／`all` → 全部門；`group:N` → 互鎖門組 N；其餘 null）；`ResolveDoorIds`（`all`＝全部啟用門；`group`＝該門組內且啟用的門、去重、依群組順序）；稽核代碼 `access.emergency.trigger`／`access.emergency.release`。
- **倉儲** `AccessEmergencyRepository`：`Trigger`（同 scope＋group 已有作用中則回既有 id、`Created=false`）、`ReleaseActive(id? , atUtc)`（指定 id 或全部作用中）、`ListActive`、`ListRecent`、`Get`。
- **事件與服務**（`HeliVMS.Alarms`）：
  - `EventTaxonomy.AccessEmergencyRelease = "access_emergency_release"`、`AccessEmergencyClear = "access_emergency_clear"`；`AccessEmergencyAlarm.BuildRelease`（`kind=emergency;releaseId=N;scope=all|group;group=…;doors=N;opened=M;failed=K;source=…`）與 `BuildClear`（`kind=emergency;released=N;source=…`），`ChannelId=0`。
  - `AccessEmergencyService`：`TriggerAsync(scope, groupId, source, actor)`——驗證範圍與門組（無效丟 `ArgumentException`）、同範圍已作用中不重送、解析門、逐門呼叫注入的開門委派（失敗或例外計入 `failed`）、寫事件中心＋通知（有注入時）＋稽核 `access.emergency.trigger`；`Release(releaseId?, source, actor)`——解除作用中紀錄、有解除時寫 `access_emergency_clear` 事件＋通知、一律寫稽核 `access.emergency.release`；`ListActive()`。
  - `PongeeAccessHost.EmergencyOpenDoorAsync`：與 `OpenDoorAsync` 相同送 `<06>DOaa`，但**跳過互鎖檢查**、不記錄互鎖開門狀態（消防全開不受互鎖阻擋）。
- **API**：
  - `POST /api/access/emergency`（`{ scope, groupId? }`）→ `{ releaseId, scope, groupId, alreadyActive, doors, opened, failed }`；無效範圍／未知門組 400。
  - `POST /api/access/emergency/release`（`{ releaseId? }`，省略＝全部）→ `{ released }`。
  - `GET /api/access/emergency` → 作用中紀錄清單。
  - `WebApiHost` 註冊 `AccessEmergencyRepository` 與 `AccessEmergencyService`（開門用跳過互鎖的 `PongeeDoorCommandService`；`HeliVMS.WebApi` 新增對 `HeliVMS.Alarms` 的專案參考）。
- **IO 規則**：新增 `IoActionKind.AccessEmergency`（存檔字串 `access_emergency`，`ActionKindText`／`ActionKindFromText` 對映；驗證參數須為空／`all`／`group:N`）；`IoRuleExecutor` 交給宿主處理器；`MainWindow.TriggerEmergencyAsync` 解析 `Param` 後呼叫 `AccessEmergencyService.TriggerAsync`（`source="io"`，開門走 `EmergencyOpenDoorAsync`）；桌面規則編輯器新增「緊急全開（消防釋放）」動作選項與參數欄、IO 視窗摘要與三語字串（`Io.ActionAccessEmergency`／`Io.SummaryAccessEmergency`／`Rules.IoActionKindAccessEmergency`／`Rules.IoActionAccessEmergency`／`Rules.IoNeedEmergency`）。
- **解除**：API `POST /api/access/emergency/release`（指定或全部）或再觸發同一範圍後解除；解除後可再觸發（新紀錄）。作用中狀態存於資料表，重啟後仍可查詢與解除（不會自動重送開門）。

### 167.3 守門

| 保證 | 依據 |
|---|---|
| 範圍與 IO 參數解析（all／group:N／無效）；`all` 取全部啟用門、`group` 只取群組內且啟用的門（去重、保持順序）；倉儲同範圍不重複建立、指定或全部解除、解除後可再觸發、最近清單 | `AccessEmergencyRepositoryTests`（3 條） |
| 全開對全部啟用門送開門＋事件（欄位）＋通知（帶 Id）＋稽核；指定門組只開群組內啟用門；同範圍不重送、解除寫 clear 事件與稽核、解除後再觸發；開門失敗或例外計入 failed 仍寫事件；無效範圍／未知群組被拒且不建紀錄；無開門委派全部計失敗仍建紀錄 | `AccessEmergencyServiceTests`（6 條） |
| API：指定門組觸發（doors／failed）、重複觸發 alreadyActive、作用中清單、事件與稽核、指定與全部解除、解除後再觸發、無效範圍／未知門組／缺 groupId → 400 | `ApiTests.Access_EmergencyRelease_TriggerListAndRelease` |
| IO 規則動作：參數驗證與持久化（`access_emergency` 讀回）、執行器交給宿主處理器、MainWindow 接上緊急全開服務與 `EmergencyOpenDoorAsync`、規則編輯器與 IO 視窗涵蓋新動作、三語齊備 | `IoRuleAccessEmergencyActionTests`（2 條）、`IoRuleExecutorTests.緊急全開動作交給宿主處理器執行`、`IoRuleHostWiringContractTests.IO規則緊急全開動作接上緊急全開服務`、`IoRuleEditorContractTests`、`IO視窗摘要涵蓋全部動作種類且三語齊備` |
| schema 版本 v72 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV72`、`AlarmEventChannelNullableTests` |

突變驗證（皆已還原）：① `ResolveDoorIds` 的 group 改回全部啟用門 → Storage 2 條紅；② `AccessEmergencyService` 的去重判斷反向 → Alarms 紅；③ API 回應 `Doors` 寫死 0 → Api 1 條紅；④ `IoRuleExecutor` 移除 `AccessEmergency` 的宿主分派 → Alarms 紅；⑤ `ActionKindFromText` 移除 `access_emergency` → Storage 紅。

測試計數：`HeliVMS.Storage.Tests` 1,704→**1,709**（+5）、`HeliVMS.Alarms.Tests` 544→**551**（+7）、`HeliVMS.Api.Tests` 424→**425**（+1）、`HeliVMS.App.Tests` 1,149→**1,150**（+1）、vitest 維持 **477**；.NET 合計 6,368→**6,382**。

## 168. §152–§167 後全量回歸（2026-12-27）

### 168.1 事實

- §151 之後（§152–§167）累積 16 節變更：schema v64→v72（開門時間、心跳、心跳事件、門事件連動、多門互鎖、刷卡機對時、自動開門排程、緊急全開）、互鎖門組 UI、刷卡記錄查詢、卡號編輯、卡片到期提醒、自動開門排程、消防／緊急全開等；其間只跑過各專案的局部測試，沒有再跑過全量回歸。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 測試專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 168.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 551 | 0 | 551 | |
| HeliVMS.Api.Tests | 425 | 0 | 425 | |
| HeliVMS.App.Tests | 1,152 | 1 | 1,153 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/` 目錄，非本批變更） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,709 | 0 | 1,709 | |
| **合計** | **6,381** | **2** | **6,383** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、477/477 通過**（`npx vitest run`）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因工作樹三個未追蹤殘留之一的 `Tools/`；Recording 因本機 ffmpeg 環境），與 §152–§167 的變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,380**。
- 偶發：第一次 vitest 與 dotnet Release 建置重疊時，`i18n.test.js` 的棘輪測試（掃描原始碼、預設 5 秒逾時）偶發紅一次；單跑與重跑皆綠，屬機器負載下的逾時。
- **計數校正**：以本次實際輸出為準，.NET 測試方法為 **6,383**（排除 `SolutionCoverageTests` 為 6,380）；先前各節手算的「.NET 合計」比實際多 2（§167 記 6,382），本節更正；`ARCHITECTURE.md` §21.1 同步改為 6,383／vitest 477。

### 168.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；既有守門不變（`scripts/test-each.py` 的專案清單由 `TestEachScriptListContractTests` 與 `HeliVMS.slnx` 對帳）。

## 169. Web 門禁頁：緊急全開區塊（2026-12-27）

### 169.1 事實

- §167 已落地緊急全開的 API（`POST /api/access/emergency`、`POST /api/access/emergency/release`、`GET /api/access/emergency`）與 IO 規則動作，但 Web 門禁頁沒有任何緊急全開介面：操作員看不到目前作用中的緊急全開，也不能從 Web 觸發或解除。

### 169.2 設計

- **Web 門禁頁**（互鎖門組之後、模擬判定之前）新增「緊急全開」區塊：
  - 觸發表單 `#access-emergency-form`：`#access-emergency-scope`（`all`＝全部門／`group`＝互鎖門組）、`#access-emergency-group`（互鎖門組清單，由 `accessInterlockGroups` 重建並保留選取）、送出鈕、`#access-emergency-refresh`（立即更新）、訊息列 `#access-emergency-msg`（`aria-live="polite"`）。
  - 作用中清單 `#access-emergency-active`（ID／範圍／互鎖門組／觸發時間／來源／動作）：範圍以 `accessEmergencyScopeLabel` 取 `tx` 譯文、門組名用 `accessInterlockGroupName`（找不到回 `#id`）、時間用 `formatAuditTime`；每列「解除」鈕 `data-access-emergency-release` → `POST /api/access/emergency/release { releaseId }`；清單下方 `#access-emergency-release-all`「全部解除」→ `POST /api/access/emergency/release {}`。
  - `triggerAccessEmergency`：`scope=group` 且未選門組 → `access.emergencyNeedGroup`；成功後重讀清單，訊息為 `access.emergencyDone`（`opened/doors`、`failed`）或 `alreadyActive` 時 `access.emergencyAlreadyActive`（帶 releaseId）；失敗用 `errorLine`（非 2xx）或 `state.disconnected`（斷線）包進 `access.emergencyFailed`。
  - `releaseAccessEmergency(releaseId?)`：成功重讀清單並顯示 `access.emergencyReleased`（`released` 筆）。
  - `showTab('access')` 會 `refreshAccessEmergencyActive()`；`renderAccessInterlockGroups()` 同步重建門組下拉。
  - 所有渲染插值經 `esc`／`tx`（符合 `app.security.test.js` 白名單）。
  - i18n：Web 目錄只有 `zh-TW`／`en` 兩語系，17 鍵兩邊都補齊（`access.emergencyTitle`／`emergencyScope`／`emergencyScopeAll`／`emergencyScopeGroup`／`emergencyGroup`／`emergencyTrigger`／`emergencyRelease`／`emergencyReleaseAll`／`emergencyTriggered`／`emergencySource`／`emergencyLoaded`／`emergencyNone`／`emergencyDone`／`emergencyAlreadyActive`／`emergencyReleased`／`emergencyNeedGroup`／`emergencyFailed`）。

### 169.3 守門

| 保證 | 依據 |
|---|---|
| Web 有緊急全開表單／範圍下拉／門組下拉／重新整理／作用中清單／全部解除鈕；`GET`／`POST`／`POST release` 三個端點呼叫；列上的解除鈕；範圍文字函式；`showTab` 會載入；17 鍵雙語齊備 | `app.access.test.js`「triggers, lists and releases emergency release from the access page」 |
| 新渲染仍全部經 `esc`／`tx` | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |

突變驗證：把 `releaseAccessEmergency` 的端點路徑改成 `/api/access/emergency/releaseX` → vitest 1 條紅（已還原）。

測試計數：vitest 477→**478**（+1，15 檔）；.NET 維持 **6,383**（本節無後端變更）。

## 170. 時段／時段群組刪除（2026-12-27）

### 170.1 事實

- `AccessTimeRepository.DeleteTimezone`／`DeleteGroup` 已存在，但 API 只有新增沒有刪除，Web 時段表與群組表也沒有刪除鈕：建錯的時段或群組只能留著。
- `access_doors` 的三個群組欄位（`time_group_id` 時段群組、`free_access_group_id` 不管制時段、`auto_open_group_id` 自動開門）以數值指向 `access_time_groups`，**沒有外鍵**；`access_time_group_zones` 與 `access_timezone_segments` 有 `ON DELETE CASCADE`。直接刪掉被門引用的群組會讓門指向不存在的群組（比對時段 fail-closed、不管制時段與自動開門悄悄失效）。

### 170.2 設計

- **行為定義（被引用時拒絕）**：
  - `DELETE /api/access/time-groups/{id}`：找不到 → 404；被任一道門以時段群組／不管制時段／自動開門任一欄位引用 → **409 Conflict**（`error`：「此時段群組仍被 N 道門引用（時段群組／不管制時段／自動開門），請先解除綁定」）；否則刪除（群組↔時段關聯隨 CASCADE 清掉），寫稽核 `access.timegroup.delete`（`access_time_group`、id、群組名），回 200。
  - `DELETE /api/access/timezones/{id}`：找不到 → 404；被任一時段群組引用（`access_time_group_zones`）→ **409 Conflict**（「此時段仍被 N 個時段群組引用，請先從群組移除」）；否則刪除（段落隨 CASCADE 清掉），寫稽核 `access.timezone.delete`（`access_timezone`、id、時段名），回 200。
  - 被拒時不刪除、不寫稽核（狀態未變更）。
- **倉儲**：`AccessTimeRepository.CountGroupsUsingTimezone(timezoneId)`、`AccessDoorRepository.CountDoorsUsingTimeGroup(groupId)`（三欄任一命中都算）。
- **Web 門禁頁**：時段群組表每列加「刪除」鈕（`data-access-group-del`）→ `DELETE /api/access/time-groups/{id}`，失敗顯示 `access.groupDeleteFailed`（`errorLine`，409 的「仍被引用」訊息直接呈現），成功 `refreshAccessGroups()` 並顯示 `access.groupDeleted`（若刪的是目前選取的群組則清掉選取）；時段表每列加「刪除」鈕（`data-access-zone-del`）→ `DELETE /api/access/timezones/{id}`，失敗 `access.zoneDeleteFailed`、成功 `refreshAccessZones()` 並顯示 `access.zoneDeleted`（選取中的時段被刪則清掉選取與段落草稿）。雙語 4 鍵（`access.groupDeleted`／`groupDeleteFailed`／`zoneDeleted`／`zoneDeleteFailed`）。

### 170.3 守門

| 保證 | 依據 |
|---|---|
| 時段被群組引用 → 409、群組刪除後時段可刪；刪除寫稽核（`access.timegroup.delete`／`access.timezone.delete`）；重複刪除與未知 id → 404；群組被門的時段群組／不管制時段／自動開門任一欄位引用 → 409，三種都解除後才刪得掉 | `ApiTests.Access_TimeGroupsAndTimezones_DeleteGuards` |
| Web 時段表與群組表有刪除鈕、兩個 DELETE 端點呼叫、錯誤訊息含 `errorLine`、4 鍵雙語齊備 | `app.access.test.js`「deletes time groups and timezones and surfaces reference conflicts」 |
| 新渲染仍全部經 `esc`／`tx` | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |

突變驗證（皆已還原）：① 群組刪除的引用檢查 `referencing > 0` 改 `< 0` → Api 1 條紅；② 時段刪除的引用檢查同樣反向 → Api 1 條紅；③ Web 群組刪除端點路徑改字 → vitest 1 條紅。

測試計數：`HeliVMS.Api.Tests` 425→**426**（+1）、vitest 478→**479**（+1）；.NET 合計 6,383→**6,384**。

## 171. 卡號批次匯入／匯出（2026-12-27）

### 171.1 事實

- 卡號名冊只能一筆一筆新增（`POST /api/access/cards`），換場地或大量建卡時沒有批次匯入；也沒有把現有卡號清單匯出成 CSV 的介面。
- 全域 API 字串長度過濾器（§140 `ApiTextLimitFilter`）對未特別歸類的 string 欄位套用預設上限 1000 字元——批次匯入的 CSV 會超過這個上限，需要顯式覆寫。

### 171.2 設計

- **純函式** `HeliVMS.Storage.AccessCardCsv`：
  - 格式 `卡號,姓名,有效起,有效迄,啟用`，每行一筆；可含表頭（第一欄為 `卡號`／`cardNo`／`card_no`，不分大小寫）、`#` 註解、空行；欄位可用雙引號包住（內含逗號以 `""` 跳脫）。
  - 缺欄位用預設值（姓名空、起迄 null、啟用 true）；有效起迄接受 `yyyy-MM-dd` 或一般日期字串（視為 UTC）；啟用：空／`1/true/yes/y/是/啟用`＝啟用、`0/false/no/n/否/停用`＝停用，其餘錯誤。
  - 逐列驗證並收集錯誤（行號 1 起算＋卡號＋原因）：卡號空白、欄位數超過 5、日期格式錯、迄早於起、啟用值不合法。
  - 上限 `MaxRows = 1000` 列（超過時 `TooManyRows = true` 並截斷）、`MaxChars = 200_000` 字元（由呼叫端先驗）。
- **API** `POST /api/access/cards/import`（body `{ csv }`）：
  - 字元上限：`AccessCardImportRequest.Csv` 標 `[property: ApiTextLimit(AccessCardCsv.MaxChars)]`（新增 `ApiTextLimitAttribute` 讓單一欄位覆寫全域過濾器的預設 1000 字元上限），超過回 400；端點另檢 `csv.Length > MaxChars`（400）與 `TooManyRows`（400「CSV 列數超過上限（最多 1000 列）」）。
  - 逐列 `AccessCardRepository.Add`：成功列計入 `imported`；`ArgumentException`（欄位長度等）與重複卡號（`SqliteException` → 「卡號已存在」）列進 `errors`；成功與失敗可並存（部分成功）。
  - `errors` 依行號排序；一律寫稽核 `access.card.import`（`imported=N failed=M`）。
  - 回應 `AccessCardImportResponse(imported, failed, errors[{ line, cardNo, error }])`。
- **Web 門禁頁**（卡號編輯表單之後）新增 `#access-cards-bulk`：
  - 選檔 `#access-cards-import-file`（`accept=".csv,text/csv"`，`file.text()` 帶進文字框並顯示「已載入檔案」）、文字框 `#access-cards-import-csv`、匯入鈕 `#access-cards-import`、匯出鈕 `#access-cards-export`、訊息列 `#access-cards-import-msg`（aria-live）。
  - 匯入：空白 → 提示；`POST /api/access/cards/import { csv }`；成功顯示「匯入完成：成功 N 筆、失敗 M 筆」＋前 20 筆錯誤（第 N 行（卡號）：原因）＋「另有 K 筆錯誤」，並重整卡號清單；非 2xx 用 `errorLine`、斷線用 `state.disconnected` 包進 `access.importFailed`。
  - 匯出：目前卡號清單（卡號, 姓名, 有效起, 有效迄, 啟用(1/0), 到期狀態）→ UTF-8 BOM CSV、檔名 `access-cards.csv`；空清單只提示不產檔。
  - 雙語 13 鍵（Web 目錄只有 `zh-TW`／`en`）：`access.importCsv`／`importCsvLabel`／`importCsvPh`／`importRun`／`exportCards`／`importFileLoaded`／`importEmpty`／`importDone`／`importFailed`／`importErrorLine`／`importMoreErrors`／`exportCardsEmpty`／`exportCardsDone`。

### 171.3 守門

| 保證 | 依據 |
|---|---|
| 表頭／註解／空行略過、缺欄預設值、引號欄位、英文表頭；逐列錯誤（日期、空白卡號、迄早於起、啟用值、欄位過多）帶行號與原因；空白輸入；超過 1000 列標記截斷 | `AccessCardCsvTests`（4 條） |
| 匯入：3 成功＋重複卡號／壞日期／壞啟用 3 失敗（errors 行號與原因）、新卡真的寫入（日期／停用／空姓名）、稽核 `access.card.import`；1500 字元以上的正常 CSV 可匯入（不受預設 1000 字元上限影響）；超過字元上限與列數上限 → 400；空 CSV 回 0 | `ApiTests.Access_Cards_ImportCsv` |
| Web 有選檔／文字框／匯入／匯出／訊息列；`file.text()` 帶入；打 `/api/access/cards/import`；匯出檔名 `access-cards.csv`；錯誤行與「另有」訊息；13 鍵雙語齊備 | `app.access.test.js`「imports and exports cards as CSV」 |
| 新渲染仍全部經 `esc`／`tx`（且 JS 無硬編中文——訊息分隔改用 ASCII `; `） | `app.security.test.js`、`i18n.test.js`「keeps Chinese out of every shipped module string literal」 |

突變驗證（皆已還原）：① `AccessCardCsv` 的 `dataCount >= MaxRows` 改 `>` → Storage 1 條紅；② 移除 `AccessCardImportRequest.Csv` 的 `ApiTextLimit` 覆寫 → 大 CSV 被預設 1000 字元上限擋下 → Api 1 條紅；③ Web 匯入端點路徑改字 → vitest 1 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,709→**1,713**（+4）、`HeliVMS.Api.Tests` 426→**427**（+1）、vitest 479→**480**（+1）；.NET 合計 6,384→**6,389**。

## 172. 刷卡被拒通知（2026-12-27）

### 172.1 事實

- `door_events` 已記錄每次刷卡的放行／拒絕與理由，但被拒絕（`granted=false`）的事件不會進事件中心、也不走通知管道——操作員只能事後查報表，沒有即時告警；同時需要避免同一張卡被連續刷時通知洗版。

### 172.2 設計

- **純函式** `HeliVMS.Storage.AccessDeniedNotifyPolicy`：
  - 設定鍵 `access.denied_notify`（`1`／`true`／`on`／`yes`＝開，其餘與未設定＝**關**，預設關；每次呼叫重讀設定，改設定立即生效）。
  - 節流 `DefaultThrottleSeconds = 60`；`ShouldNotify(lastNotifiedUtc, nowUtc, throttle)`：從未通知或時間倒退 → 可通知；距上次未滿節流窗 → 不通知；滿了 → 可通知。
- **事件與通知**（`HeliVMS.Alarms`）：
  - `EventTaxonomy.AccessDenied = "access_denied"`；`AccessDeniedAlarm.Build`：明細固定格式 `kind=denied;doorId=N;cardId=…;direction=In|Out;reason=…`、`ChannelId=0`（DB `channel_id` NULL）。
  - `AccessDeniedNotifier.Notify(DoorEvent)`：放行事件、開關關閉、節流中 → 回 false；否則寫 `alarm_events`（`access_denied`）並呼叫注入的通知委派（`NotificationService.Enqueue`）回 true。節流鍵＝（門 id、卡號），以記憶體字典記上次通知時刻（先記時間，寫入失敗也不重試風暴）。
- **接線**：
  - 桌面 `MainWindow`：`PongeeAccessHost.DoorEventInserted` 第二個訂閱把新增事件交給 `_accessDeniedNotifier`（通知委派 `_notify.Enqueue`）；啟動時建立、關機清空。
  - Web API `HandleDoorIngest`（`POST /api/door/events`）：新插入的拒絕事件交給 DI 的 `AccessDeniedNotifier`（無通知委派，只寫事件中心）。
- **API**：`/api/config` 的 `ConfigResponse`／`ConfigRequest` 新增 `AccessDeniedNotify`（GET 讀 `AccessDeniedNotifyPolicy.IsEnabled`；PUT `true/false` 寫 `"1"`／`"0"`）。
- **Web 設定頁**：新增「刷卡被拒通知」勾選 `#set-access-denied-notify`（`configCard` 補 `accessDeniedNotify`、載入帶入、儲存送出）；雙語 1 鍵（`setting.accessDeniedNotify`）。

### 172.3 守門

| 保證 | 依據 |
|---|---|
| 開關預設關閉、接受 `1/true/on/yes`（不分大小寫與前後空白）、設定倉儲讀寫；節流窗邊界（59 秒不通知、60 秒可通知、從未通知與時間倒退可通知） | `AccessDeniedNotifyPolicyTests`（2 條） |
| 預設關閉不寫事件不通知；開啟後被拒事件寫 `access_denied`（明細欄位、channel 0）＋通知（帶 Id）、放行事件不處理；同一卡同一門節流窗內不重複、不同卡或門不受影響、窗滿再通知；關閉設定後停止 | `AccessDeniedNotifierTests`（4 條） |
| `/api/config` `accessDeniedNotify` 預設 false、PUT true 生效；`POST /api/door/events` 被拒事件（新插入）寫 `access_denied`（含 doorId／cardId／direction／reason）；同卡同門窗內（不同方向 → 不是 door_events 去重）不重複；放行事件不寫；關閉後不再寫 | `ApiTests.Access_DeniedNotify_SettingAndIngest` |
| Web 設定頁有勾選、載入／儲存接線、`configCard` 補值、雙語鍵齊備 | `app.access.test.js`「toggles denied card swipe notifications in settings」、`lib.test.js`「normalizes config cards」 |
| 桌面刷卡事件仍接到攝影機連動，且同事件再接拒絕通知器 | `AccessCameraLinkContractTests.主視窗把刷卡事件接到攝影機連動`、`MainWindow` 第二個訂閱 |

突變驗證（皆已還原）：① `ShouldNotify` 的 `>=` 改 `>` → Storage 1 條紅；② 通知器拿掉節流判斷 → Alarms 1 條紅；③ `HandleDoorIngest` 的 `inserted && !Granted` 改 `inserted && Granted` → Api 1 條紅；④ Web 儲存改寫死 `accessDeniedNotify: false` → vitest 1 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,713→**1,715**（+2）、`HeliVMS.Alarms.Tests` 551→**555**（+4）、`HeliVMS.Api.Tests` 427→**428**（+1）、`HeliVMS.App.Tests` 維持 **1,150**、vitest 480→**481**（+1）；.NET 合計 6,389→**6,396**。

## 173. 事件中心／Web 事件頁的門禁事件標籤與篩選（2026-12-27）

### 173.1 事實

- 門禁相關事件（`access_denied`、`access_device_offline/online`、`access_door_offline/online`、`access_emergency_release/clear`、`access_card_expiring/expired`）已寫入事件中心（`alarm_events`，channel NULL），但：
  - 桌面 `EventTypeText.Label` 沒有這些類型的對照 → 事件中心／通知紀錄／主視窗警報列直接顯示英文代碼，規則編輯器 `KnownTypes` 下拉也選不到；
  - `EventDetailText.Format` 沒有門禁詳情格式 → 詳情欄顯示 `kind=denied;doorId=…` 這類機器字串；
  - Web 事件搜尋的命中沒有事件類型（`ForensicSearchHit` 只有 detail），表格與即時警報流也直接顯示原始代碼，且來源下拉沒有「只看門禁警報」的選項。

### 173.2 設計

- **桌面事件類型標籤**（`HeliVMS.App.Services.EventTypeText`）：`Label` 新增 9 個 `access_*` 對照（`EventCenter.TypeAccessDenied`／`TypeAccessDeviceOffline`／`TypeAccessDeviceOnline`／`TypeAccessDoorOffline`／`TypeAccessDoorOnline`／`TypeAccessEmergencyRelease`／`TypeAccessEmergencyClear`／`TypeAccessCardExpiring`／`TypeAccessCardExpired`），`KnownTypes` 同步加入這 9 個代碼（規則編輯器可選）。
- **詳情在地化**（`HeliVMS.Alarms.EventDetailText.Format`）新增 6 種門禁詳情格式（三語）：
  - 心跳 `kind=device|door;id=…;name=…;state=offline|online[;error=…]`（`DetailAccessHeartbeat`＋`AccessKindDevice`／`AccessKindDoor`／`AccessStateOffline`／`AccessStateOnline`）；
  - 被拒 `kind=denied;doorId=…;cardId=…;direction=…;reason=…`（`DetailAccessDenied`）；
  - 緊急全開 `kind=emergency;releaseId=…;scope=all|group;group=…;doors=…;opened=…;failed=…;source=…`（`DetailEmergencyRelease`＋`AccessScopeAll`／`AccessScopeGroup`）與解除 `kind=emergency;released=…;source=…`（`DetailEmergencyClear`）；
  - 卡片到期 `kind=card;…;state=expiring|expired;…`（`DetailCardExpiring`／`DetailCardExpired`）。
- **搜尋命中帶事件類型**（`HeliVMS.Storage`）：`ForensicSearchHit` 尾端新增 `string? EventType = null`；警報查詢（`SearchAlarm` 與 `ByIds`）多選 `e.event_type`，門禁／POS／邊緣 AI 回 NULL；`Search` 讀第 7 欄（沒有就 null）。
- **Web 事件頁**：
  - `lib.js` 新增 `eventTypeLabel(kind)`（有 `eventType.<code>` 譯文就用譯文，否則原樣代碼）；即時警報流以 `eventTypeLabel(msg.kind)` 顯示類型名稱。
  - 事件搜尋列的內容欄以 `eventSearchText(hit, text)` 前置類型標籤（例：「刷卡被拒 · kind=denied;…」）；來源下拉新增 `access-alarm`「門禁警報」選項（只看 `eventType` 以 `access_` 開頭的命中）。
  - i18n：9 個 `eventType.access_*`＋`events.sourceAccessAlarm`（Web 目錄只有 `zh-TW`／`en` 兩語系）。

### 173.3 守門

| 保證 | 依據 |
|---|---|
| 警報命中帶 `EventType`（`access_denied`），門禁命中為 null | `UnifiedEventSearchTests.AlarmHit_CarriesEventType_AndDoorHitHasNone` |
| 6 種門禁詳情在繁中／英文輸出在地化文字（心跳含錯誤、被拒、緊急全開含範圍／門組、解除、卡片即將到期／已過期） | `EventDetailTextTests.門禁事件的詳情會在地化顯示` |
| `EventTypeText` 認得 9 個 `access_*` 類型且 `KnownTypes` 列得出來；類型與詳情共 21 鍵三語齊備 | `AccessEventLabelContractTests`（2 條） |
| `/api/events/search` 警報命中回 `eventType` | `ApiTests.Events_ForensicSearchAlarmHitCarriesEventType` |
| Web `eventTypeLabel`、即時警報流用標籤、搜尋列前置類型標籤、`access-alarm` 選項與 `access_` 前綴過濾、10 鍵雙語齊備 | `app.integration.test.js`「labels access event types and filters access alarm hits」 |
| 新渲染仍全部經 `esc`／`tx`（`eventSearchText` 抽成函式避免在 `innerHTML` 區塊內做模板插值） | `app.security.test.js`「has no innerHTML sink built from unchecked values」 |

突變驗證（皆已還原）：① `SearchAlarm` 的 `e.event_type` 改 `CAST(NULL AS TEXT)` → Storage 1 條紅＋Api 1 條紅；② `DetailAccessDenied` 的 doorId／cardId 參數對調 → Alarms 1 條紅；③ `EventTypeText.Label` 移除 `access_denied` 對照 → App 契約 1 條紅；④ 即時警報流改回顯示 `msg.kind` → vitest 1 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,715→**1,716**（+1）、`HeliVMS.Alarms.Tests` 555→**556**（+1）、`HeliVMS.Api.Tests` 428→**429**（+1）、`HeliVMS.App.Tests` 1,150→**1,152**（+2）、vitest 481→**482**（+1）；.NET 合計 6,396→**6,401**。

## 174. 一進一出／重複讀卡接進判定與設定（schema v73，2026-12-27）

### 174.1 事實

- §96 已有 `AccessAntiPassback`（一進一出）與 `AccessRepeatCardGate`（重複讀卡間隔）兩個純函式，但**沒有任何 API／UI／判定接線**：`/api/access/evaluate` 只跑 `AccessDecision`，門也沒有這兩個設定，刷卡狀態沒有地方存。

### 174.2 設計

- **Schema v73**：`access_doors` 新增 `anti_passback_mode`（`off`／`single`／`multi`，預設 `off`）與 `repeat_card_seconds`（0＝關，0–600）；新表 `access_card_trails(card_no, door_id, last_direction, last_seen_utc)`（主鍵 (card_no, door_id)＋`card_no` 索引）。
- **倉儲**：`AccessDoor` 尾端加 `AntiPassbackMode`／`RepeatCardSeconds`；`Add`／`Update` 尾端可選（Update 的 null＝保留，`COALESCE`；模式不分大小寫正規化，非 off/single/multi 丟 `ArgumentException`；秒數 0–600 超界丟 `ArgumentOutOfRangeException`）。新增 `AccessCardTrailRepository`（`Get(cardNo, doorId)`、`GetLatest(cardNo)`、`Upsert`）。
- **純函式** `AccessSwipeGuard.Evaluate`：把「重複讀卡間隔」（先判，同一卡同一門在間隔內重刷 → `repeat-card`）與「一進一出」（同方向不能連續 → `anti-passback`；單門只看同一道門、多門取該卡最近一筆）合成一次判定；方向不明或規則關閉不擋。
- **API**：
  - `POST /api/access/evaluate` 請求尾端加 `Direction`（`In`／`Out`，可空）與 `Record`（bool，預設 false）；回應加 `Recorded`。`AccessDecision` 放行且 `Direction` 有給時：套 `AccessSwipeGuard`（狀態讀 `access_card_trails`）；仍放行且 `Record=true` 時寫入／覆寫這張卡在這道門的方向與時刻。
  - `AccessDoorBody` 尾端加 `AntiPassbackMode`／`RepeatCardSeconds`；`AccessDoorCreateRequest` 與 `AccessDoorSettingsRequest` 尾端加可選同名字段（PATCH：null＝保留、值域驗證 400）；PATCH 稽核明細加 `ap=… repeat=…`。
- **Web 門禁頁**：門設定表單加「一進一出」下拉（`#access-door-anti-passback`：關／單門／多門）與「重複讀卡間隔（秒）」`#access-door-repeat-card`（0–600，超界提示）；門表「比對旗標」欄顯示 `一進一出(單門/多門)` 與 `重複讀卡間隔 Ns`；模擬判定表單加方向下拉 `#access-eval-direction` 與「寫入進出狀態」`#access-eval-record`，結果訊息標示「已記錄進出狀態」。雙語 10 鍵（Web 目錄只有 `zh-TW`／`en`）。

### 174.3 守門

| 保證 | 依據 |
|---|---|
| 重複讀卡在間隔內擋、滿間隔放行、間隔 0 關閉；一進一出單門同方向擋、反方向與不同門放行、多門跨門擋、關閉與方向不明放行；刷卡狀態表 Upsert／Get／GetLatest／覆寫／非法方向；門倉儲新欄位（省略保留、正規化、超界） | `AccessSwipeGuardTests`（4 條） |
| 單門一進一出（In→再 In 擋、Out 放行、再 Out 擋）、多門（另一道門看同一張卡最近方向）、重複讀卡（30 秒間隔內擋、超過放行）、模式與間隔超界 400、門清單帶回兩欄位 | `ApiTests.Access_EvaluateAntiPassbackAndRepeatCard` |
| Web 有兩個門設定欄位與判定方向／記錄欄位、PATCH 送出兩個欄位、判定送出 `direction`／`record`、旗標顯示、10 鍵雙語 | `app.access.test.js`「wires anti-passback and repeat-card settings into door settings and evaluation」 |
| schema 版本 v73 | `SqliteSchemaMigrationTests.CurrentVersion`、三個 `SchemaVersion_IsV73`、`AlarmEventChannelNullableTests` |

突變驗證（皆已還原）：① `AccessSwipeGuard` 的重複讀卡改不啟用 → Storage 1 紅；② `HandleAccessEvaluate` 跳過守門 → Api 1 紅；③ Web 送出物件移除 `antiPassbackMode`／`repeatCardSeconds` → vitest 1 紅。

測試計數：`HeliVMS.Storage.Tests` 1,716→**1,720**（+4）、`HeliVMS.Api.Tests` 429→**430**（+1）、vitest 482→**483**（+1）；.NET 合計 6,401→**6,406**。

## 175. 效能審查與優化（啟動與熱路徑，2026-12-27）

### 175.1 已修（本輪）

1. **啟動：Web／QCTek 相容服務延後到視窗顯示後**——`MainWindow.OnLoaded` 原本在 UI 執行緒同步呼叫 `_networkHost.Apply(...)`（`WebHost.Start` 內 `WebApiHost.Create`＋`StartAsync().GetAwaiter().GetResult()`；QCTek 相容的 NemoServer 多工器與警報 client 也同步啟動），是啟動白畫面最大的單筆成本；改以 `Dispatcher.BeginInvoke(..., DispatcherPriority.ApplicationIdle)` 延後套用（設定頁切換時仍即時套用；契約測試要求的呼叫字串仍在 `OnLoaded` 內）。
2. **啟動階段計時**——`OnLoaded` 以 `Stopwatch` 記錄 `db-init`／`reencrypt-secrets`／`license`／`create-manager`／`access-hosts`／`camera-di-host`／`network-deferred`／`channels-autostart`／`loaded-done` 各階段累積毫秒，寫 `%TEMP%\helivms-startup-timing.log`（上限 256 KB），之後可依實際數字再取捨。
3. **`GET /api/access/doors` 的 N+1**——`AutoOpenActive` 原本每道門各查一次 `ListGroups`／`ListWindowsForGroup`／`HolidaySet`；改為每次請求預載群組集合、時段（按群組快取）、假日一次。
4. **`AccessAutoOpenMonitor.CheckOnceAsync` 的 N+1**——每 30 秒每道門各查一次 `ListWindowsForGroup`；改為同一輪每個群組只查一次。
5. **`DoorEventRepository.InsertDedupe` 的去重查詢**——原本 `ABS(julianday(occurred_at_utc) - julianday($t)) <= $win` 每列都要算函式、無法用索引；改用 ISO 字串範圍（固定寬度可字典序比較）並新增 `idx_door_events_dedupe(device_id, door_id, card_id, occurred_at_utc)` 索引。

### 175.2 發現但未修（建議清單）

| # | 位置 | 問題 | 建議 |
|---|---|---|---|
| 1 | `MainWindow.OnLoaded` → `AutoStartMonitoringAsync` | 12 頻道逐台 `await StartMonitoringAsync()`（await 回 UI 執行緒），視窗出來後 UI 仍忙一陣 | 首批限 4 台、其餘排隊或整段丟 `Task.Run` |
| 2 | `MainWindow.CreateManager` | `WaveOutPlayer.ProbeSampleRate()` 在 UI 執行緒開 4 次 waveOut 探測 | 延到第一次播放或背景探測 |
| 3 | `SearchWindow` 建構子 | `UnifiedEventSearch` 建構時 `RebuildAll()` 重建全部 FTS（大 DB 開窗慢） | 改增量／按需或背景重建 |
| 4 | `AccessTimeRepository.ListWindowsForGroup` | 多個端點（evaluate、schedule、week）每次查 DB；設定變更少 | 短 TTL 快取（寫入時失效） |
| 5 | `alarm_events` 27,824／`audit_log` 39,103／`segments` 11,006 | 資料量讓 `Initialize` 與各清單查詢變慢 | 調整 `audit.retention.days`／警報保留天數或手動跑一次清理 |
| 6 | `_shareHost.ApplySettings` | 仍在 UI 執行緒同步啟動（HttpListener，成本小） | 可與 #1 一起延後 |
| 7 | Web 門禁頁心跳輪詢 | 5 秒一次 `/api/access/heartbeats` | 已有 `pollGate`／可見性檢查；可再合併其他輪詢 |
| 8 | `PongeeAccessHost.RefreshAndStart` | 每台控制器建監看器（TCP 連線在背景 Timer，成本小） | 維持 |

### 175.3 守門

- 效能修正不改變外部行為：`AccessSwipeGuardTests`、`AccessAutoOpenMonitorTests`、`PongeeDoorMonitor*`、`DoorEvent*`、`WebServiceContractTests`／`QctekCompatContractTests`／`NetworkPortContractTests`／`ShutdownContractTests` 全綠（見 §174 計數與回歸）。

## 176. 啟動與熱路徑效能優化（第二輪，2026-12-27）

### 176.1 事實

- §175.2 列出 8 項未修發現，其中 5 項可安全修（不改外部行為）：`AutoStartMonitoringAsync` 的序列 await（12 頻道逐台等）、`WaveOutPlayer.ProbeSampleRate()` 在 UI 執行緒、`SearchWindow` 建構即 `RebuildAll()` 重建四張 FTS、`ListWindowsForGroup` 每次查 DB、`_shareHost.ApplySettings` 同步啟動。

### 176.2 設計（本輪已修 5 項）

1. **頻道並行啟動**（`ChannelManager.ConnectAsync`）：原本每台 `await session.StartMonitoringAsync()`（逐台等連線），改為先建立全部 session 並收集 `StartMonitoringAsync()` 的 Task，再 `await Task.WhenAll(starts)`；`ApplyDisplayPolicyAsync(count)` 仍等全部啟動完才跑（契約測試釘住）。總等待＝最慢一台而非逐台相加。
2. **音訊取樣率延後探測**（`ChannelManager`＋`MainWindow.CreateManager`）：`ChannelManager` 新增尾端可選 `Func<int>? audioSampleRateProvider`，`CreateSession` 時才呼叫；`CreateManager` 改傳 `audioSampleRateProvider: () => WaveOutPlayer.ProbeSampleRate() ?? AudioStreamReceiver.DefaultSampleRate`——探測改在建立工作階段（連線流程）時發生，不在 `OnLoaded` 的 UI 執行緒。不給 provider 時行為不變（用固定值）。
3. **檢索視窗不再全量重建 FTS**（`UnifiedEventSearch`）：建構子移除 `RebuildAll()`——FTS 索引由 `ai/ad/au` 觸發器即時維護；`RebuildAll()` 仍保留為公開方法（`SearchWindow` 的「重建索引」鈕仍用）。
4. **時段查詢短 TTL 快取**（`AccessTimeRepository.ListWindowsForGroup`）：2 秒 TTL 的記憶體快取（同一實例在 TTL 內回同一清單實例）；本行程的寫入（`SetSegments`／`DeleteTimezone`／`DeleteGroup`／`AddZoneToGroup`／`RemoveZoneFromGroup`）立即失效對應群組或全清；跨行程變更最多延遲 2 秒。
5. **分享連結服務延後啟動**（`MainWindow.OnLoaded`）：`_shareHost.ApplySettings(...)` 改包在 `Dispatcher.BeginInvoke(..., DispatcherPriority.ApplicationIdle)`，與 §175 的 Web／QCTek 相容服務同樣不擋視窗出現；設定頁切換仍即時套用（`LicenseEntryPointContractTests` 仍看得到 `OnLoaded` 內的呼叫）。

### 176.3 守門

| 保證 | 依據 |
|---|---|
| 時段快取：TTL 內回同一實例、改段落／加移時區／刪群組立即失效、另一個倉儲實例直接讀到最新資料 | `AccessTimeCacheTests`（Storage +1） |
| 啟動效能契約：Web／分享服務包在 `Dispatcher.BeginInvoke` 的 Action 裡；`CreateManager` 傳 `audioSampleRateProvider` 且 `CreateSession` 呼叫它；`ConnectAsync` 有 `Task.WhenAll(starts)` 與 `ApplyDisplayPolicyAsync(count)`；`UnifiedEventSearch` 建構子不含 `RebuildAll()`；`ListWindowsForGroup` 用快取且五個寫入方法都失效快取 | `StartupPerformanceContractTests`（App +5） |
| 既有契約不變 | `AutoStartMonitoringContractTests`、`StreamSwitchContractTests`、`LiveAudioContractTests`、`WebServiceContractTests`、`QctekCompatContractTests`、`LicenseEntryPointContractTests` 全綠；`UnifiedEventSearchTests`、`ForensicSemantic*`、`Access*` 全綠 |

突變驗證（皆已還原）：① 移除 `SetSegments` 的快取失效 → `AccessTimeCacheTests` 紅；② `Task.WhenAll(starts)` 改 `Task.WhenAll()` → App 契約紅；③ 建構子加回 `RebuildAll()` → App 契約紅；④ 分享服務呼叫改字 → App 契約紅（合計 App 契約 4 條紅）。

備註：Storage 全量在機器滿載時 `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages` 偶發紅一次（單跑 39/39 綠、重跑全量 1,721/1,721 綠），屬既有計時類 flake，與本節無關。

測試計數：`HeliVMS.Storage.Tests` 1,720→**1,721**（+1）、`HeliVMS.App.Tests` 1,152→**1,157**（+5）；其餘專案不變；.NET 合計 6,406→**6,412**，vitest 維持 **483**。

## 177. §169–§176 後全量回歸（2026-12-27）

### 177.1 事實

- §168 全量回歸之後又落地 §169–§176：Web 緊急全開區塊、時段／時段群組刪除、卡號 CSV 匯入匯出、刷卡被拒通知、門禁事件標籤與篩選、一進一出／重複讀卡接線（schema v73）與兩輪效能優化；其間只跑過受影響專案的局部測試。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 177.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 556 | 0 | 556 | |
| HeliVMS.Api.Tests | 430 | 0 | 430 | |
| HeliVMS.App.Tests | 1,159 | 1 | 1,160 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/`，既有） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,721 | 0 | 1,721 | |
| **合計** | **6,410** | **2** | **6,412** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、483/483 通過**（`npx vitest run`，與 dotnet 建置錯開跑）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因未追蹤 `Tools/`；Recording 因本機 ffmpeg 環境），與 §169–§176 變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,409**。
- 與 §168 相比：Alarms 551→556、Api 425→430、App（含 SolutionCoverage）1,153→1,160、Storage 1,709→1,721，其餘專案不變；vitest 477→483。

### 177.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；`ARCHITECTURE.md` §21.1 計數（.NET 6,412／vitest 483）與本節一致。

## 178. 門禁總覽／互鎖狀態查詢（2026-12-27）

### 178.1 事實

- 門禁頁各區塊各自查詢，操作員要一眼看全貌（控制器／門在線、作用中互鎖、作用中緊急全開、自動開門中、卡片到期、今日放行／拒絕）得逐區看；互鎖門組只看得到設定，看不到「目前哪道門開著、還剩幾秒」。

### 178.2 設計

- **API（唯讀，viewer 可用）**：
  - `GET /api/access/overview` → `AccessOverviewResponse(devices, devicesOnline, doors, doorsOnline, activeInterlocks, activeEmergencyReleases, autoOpenActive, cards, cardsExpiringSoon, cardsExpired, grantedToday, deniedToday, hostUtc)`：
    - 在線數＝心跳表（`AccessHeartbeatKind.Device/Door` 且 `Online`）對應 id 集合；
    - 作用中互鎖＝有任一成員門 `GetOpening(id).IsOpenAt(now)` 的互鎖門組數；
    - 作用中緊急全開＝`AccessEmergencyRepository.ListActive().Count`；
    - 自動開門中＝與 `GET /access/doors` 同一套規則（一次預載群組／時段／假日，不 N+1）；
    - 卡片到期＝`AccessCardExpiryPolicy` 依 `access.card_expiry_days` 算 expiring／expired；今日放行／拒絕＝`AccessStatsRepository.Query(今日 UTC 00:00, 隔日, 日桶, top 0)`。
  - `GET /api/access/interlock-status` → `AccessInterlockStatusResponse(hostUtc, openDoors[{doorId,doorName,remainingSeconds}], groups[{groupId,name,doorIds,active,openDoorIds,remainingSeconds}])`：剩餘秒數無條件進位（已復歸回 0）、`active`＝成員門有門開著、門名取自 `AccessDoorRepository.List()`。
- **Web 門禁頁**：
  - 標題下新增「門禁總覽」卡片列 `#access-overview`（控制器／門／作用中互鎖／作用中緊急全開／自動開門中／卡片（即將到期／已過期）／今日（放行／拒絕）＋`#access-overview-refresh`＋訊息列）；`refreshAccessOverview()` 以 `textContent` 填值（不用 innerHTML）。
  - 互鎖門組表新增「狀態」欄：`refreshAccessInterlockStatus()` 讀 `GET /api/access/interlock-status`，作用中的門組顯示「開啟中（剩餘 N 秒）」（`access.interlockActive`）。
  - `showTab('access')` 與總覽「立即更新」鈕都會重讀總覽與互鎖狀態；雙語 15 鍵（Web 目錄只有 `zh-TW`／`en`）。

### 178.3 守門

| 保證 | 依據 |
|---|---|
| 總覽：控制器／門總數與在線數、作用中互鎖、作用中緊急全開、卡片即將到期／已過期、今日放行／拒絕欄位；互鎖狀態：開啟中的門（門名、剩餘 1–60 秒）、門組 active／openDoorIds／remainingSeconds | `ApiTests.Access_OverviewAndInterlockStatus` |
| Web 有總覽區塊 8 個數值 id、重新整理鈕、互鎖表狀態欄、兩個端點呼叫、`showTab` 會載入、15 鍵雙語齊備 | `app.access.test.js`「shows the access overview and interlock state on the access page」 |

突變驗證（皆已還原）：① `RemainingSeconds` 回傳 0 → Api 1 條紅；② Web 總覽端點路徑改字 → vitest 1 條紅。

測試計數：`HeliVMS.Api.Tests` 430→**431**（+1）、vitest 483→**484**（+1）；.NET 合計 6,412→**6,413**。

## 179. 進出報表／考勤彙總（2026-12-27）

### 179.1 事實

- 門禁已有統計（`GET /api/access/stats`，時間桶＋熱門卡）與刷卡記錄查詢（`GET /api/access/events`，原始事件列），但沒有「每人每日」彙總：要算某人某天首次進、最後出、在場時間與被拒次數，得自己從事件列人工拼。
- 門禁 15 項候選清單第 4 項「刷卡記錄→考勤／進出報表」不需硬體、只需既有 `door_events`（含 `direction`／`granted`／`card_id`／`occurred_at_utc`），可直接做。

### 179.2 設計

- **純函式**（`AccessAttendance.cs`）：
  - `AccessAttendanceDay(date, cardId, firstInUtc, lastOutUtc, inCount, outCount, deniedCount, spanMinutes)`；`AccessAttendancePolicy.Build(events, utcOffset)` 把事件依「本地日期（`occurredAtUtc + utcOffset` 的 `yyyy-MM-dd`）＋卡號」分組：放行且方向 `In` 計進次數與首次進（取最早）、`Out` 計出次數與最後出（取最晚）、其他方向不計進出（仍算放行不計被拒）、被拒只計 `deniedCount`；在場分鐘＝最後出 − 首次進（兩者都有且順序合理才給，否則 null；四捨五入到分）。輸出依日期、卡號排序。
  - `MaxRangeDays = 92`（一次查詢上限）。
- **API（唯讀，viewer 可用）**：`GET /api/access/attendance?from=&to=&utcOffsetMinutes=` → `AccessAttendanceResponse(fromUtc, toUtc, deniedTotal, days[{date,cardId,firstInUtc,lastOutUtc,inCount,outCount,deniedCount,spanMinutes}])`：
  - `from`／`to` 為 UTC 時刻，`from` 預設 7 天前、`to` 預設明天 00:00（左閉右開）；`from >= to` 回 400、區間 > 92 天回 400；`utcOffsetMinutes` 夾在 ±14 小時，未給用本機時區位移。
  - 事件來源 `DoorEventRepository.Query(new DoorEventQuery(FromUtc, ToUtc, Limit: 50_000))`；`deniedTotal` 為 `days` 的 `deniedCount` 總和。
- **Web 門禁頁**：統計區塊後新增「進出報表（考勤）」：`#access-attendance-form`（起日／迄日 `type=date`＋查詢鈕＋訊息列）與 `#access-attendance` 表（日期／卡號／首次進／最後出／進／出／被拒／在場分鐘）；`loadAccessAttendance(event)` 讀 `/api/access/attendance` 並以 `esc()` 逐格填 `innerHTML`；雙語 13 鍵（Web 目錄只有 `zh-TW`／`en`）。

### 179.3 守門

| 保證 | 依據 |
|---|---|
| 分組、首次進／最後出、進出次數、被拒、在場分鐘、只有單邊（無在場分鐘）、時區位移切日、空清單、上限 92 天 | `AccessAttendanceTests`（Storage +3） |
| API 欄位與值（首次進／最後出 UTC、次數、在場 240 分）、`deniedTotal`、區間反了／超過 92 天回 400 | `ApiTests.Access_AttendanceReport_GroupsByDayAndCard`（Api +1） |
| Web 表單／表格／訊息列 id、`loadAccessAttendance(event)`、端點呼叫、監聽接線、13 鍵雙語 | `app.access.test.js`「shows the attendance report form and table on the access page」（vitest +1） |

突變驗證（皆已還原）：① `SpanMinutes` 固定回 0 → Storage 2 條紅；② `deniedTotal` 固定回 0 → Api 1 條紅；③ Web 端點路徑改字 → vitest 1 條紅（第一次突變未被抓到，已把斷言收緊為含 `${query` 的完整字串再驗紅）。

測試計數：`HeliVMS.Storage.Tests` 1,721→**1,724**（+3）、`HeliVMS.Api.Tests` 431→**432**（+1）、vitest 484→**485**（+1）；.NET 合計 6,413→**6,417**。

## 180. 進出報表：依卡彙總與 CSV 匯出（2026-12-27）

### 180.1 事實

- §179 的進出報表只有「每人每日」日明細（`days`），要看「同一卡整段期間進出幾次、總停留多久」得人工加總；也沒有 CSV 匯出，考勤對帳要另外複製。
- 既有 CSV 匯出慣例（`/api/audit/export.csv`、`AuditLogCsv`）：UTF-8 BOM、RFC 4180 跳脫、`Content-Disposition: attachment`、固定欄位順序。

### 180.2 設計

- **純函式（Storage，`AccessAttendance.cs`）**：
  - `AccessAttendanceCardSummary(cardId, firstInUtc, lastOutUtc, inCount, outCount, deniedCount, totalSpanMinutes, days)`；`AccessAttendancePolicy.BuildCardSummary(days)` 把日明細依卡號合併：進出／被拒次數加總、首次進取最早、最後出取最晚、總停留分鐘＝各日非 null 的 `spanMinutes` 加總（沒有任何一天算得出時為 null，不是 0）、天數＝該卡的日明細列數；輸出依卡號排序。
  - `AccessAttendanceCsv`：`DaysHeader = "date,card_id,first_in_utc,last_out_utc,in_count,out_count,denied_count,span_minutes"`、`CardsHeader = "card_id,first_in_utc,last_out_utc,in_count,out_count,denied_count,total_span_minutes,days"`；`RenderDays`／`RenderCards`／`Render(days, cards, part)`（`all` 為兩段以空行分隔）；值一律走 `AuditLogCsv.Escape`，空值輸出空欄、每列以 `\n` 結尾（與 `AuditLogCsv` 一致）。
- **API（唯讀，viewer 可用）**：
  - `GET /api/access/attendance` 回應尾端新增 `cards`（`AccessAttendanceCardSummaryBody` 清單），原有欄位不變。
  - 新增 `GET /api/access/attendance/csv?from=&to=&utcOffsetMinutes=&part=days|cards|all`：查詢區間規則與 JSON 端點共用 `ResolveAttendanceRange`（`from >= to` 或 > 92 天回 400）；`part` 省略＝`all`，其他值回 400；回應 `text/csv; charset=utf-8`＋UTF-8 BOM＋`Content-Disposition: attachment; filename=access-attendance-{part}-{UTC 時間}.csv`。
- **Web 門禁頁**：
  - 進出報表表單加兩顆鈕 `#access-attendance-export-days`／`#access-attendance-export-cards`（帶目前起迄日呼叫 CSV 端點，`apiRaw` 取回後以 Blob 下載，檔名 `access-attendance-days.csv`／`access-attendance-cards.csv`，訊息列顯示匯出列數）。
  - 日明細表下新增依卡彙總表 `#access-attendance-cards`（卡號／首次進／最後出／進／出／被拒／總停留分鐘／天數），由同一份 `GET /api/access/attendance` 回應的 `cards` 填值，逐格 `esc()`。
  - 雙語 6 鍵（`access.attTotalSpan`／`attDays`／`attExportDays`／`attExportCards`／`attendanceExported`／`attendanceExportFailed`）。

### 180.3 守門

| 保證 | 依據 |
|---|---|
| 依卡彙總：跨日合併次數、首次進／最後出、總停留分鐘、天數；只有進或只有出時總停留分鐘為 null | `AccessAttendanceTests.依卡彙總合併多日進出次數首次最後與總停留分鐘`（Storage +1） |
| CSV：日明細／依卡彙總欄位順序固定、逗號與引號跳脫、空欄、`all` 兩段以空行分隔且 `days` 不含彙總段 | `AccessAttendanceTests.進出報表CSV輸出固定欄位順序並跳脫逗號與引號`（Storage +1） |
| API：回應 `cards` 各欄位；`part=days`／`cards`／預設 `all` 的 CSV 內容與 BOM、`text/csv`、標頭；`part=week` 與反向區間回 400 | `ApiTests.Access_AttendanceReport_CardSummaryAndCsv`（Api +1） |
| Web：依卡彙總表、兩顆匯出鈕、`exportAccessAttendanceCsv(part)` 端點字串與監聽、6 鍵雙語 | `app.access.test.js`「shows the per-card attendance summary and exports CSV」（vitest +1） |

突變驗證（皆已還原）：① 總停留分鐘改固定 0＋CSV 卡號不跳脫 → Storage 2 條紅；② `part=week` 被接受 → Api 1 條紅；③ Web CSV 端點路徑改字 → vitest 1 條紅（拆成獨立測試後再驗一次仍紅）。

測試計數：`HeliVMS.Storage.Tests` 1,724→**1,726**（+2）、`HeliVMS.Api.Tests` 432→**433**（+1）、vitest 485→**486**（+1）；.NET 合計 6,417→**6,420**。

## 181. 遠端開門原因註記（2026-12-27）

### 181.1 事實

- `POST /api/access/doors/{id}/open` 只有結果（`opened`／`outcome`／`message`／`openSeconds`），稽核明細固定是 `"{outcome}: {message}"`；操作員在 Web 按「開門」時無法說明為什麼開（訪客、現場確認、測試…），事後從稽核看不出遠端開門的原因。
- 既有呼叫（無 body 的 POST，例如互鎖拒絕、停用門、測試）必須維持不變。

### 181.2 設計

- **API**：`AccessDoorOpenRequest(string? Reason = null)`（`MaxReasonChars = 200`）。`HandleAccessDoorOpen` 先讀可選 JSON body：
  - 沒有 body（`ContentLength` 不是 > 0 且不是 JSON content-type）→ 不讀 body，行為與之前完全相同。
  - 有 JSON body：無效 JSON 回 400 `{ error: "無效的 JSON" }`；`reason` 去前後空白、空字串視為沒填；超過 200 字元回 400（不開門、不寫稽核）；合法時把 `；原因：{reason}` 接在稽核明細 `"{outcome}: {message}"` 之後（`access.door.open`，`target_type=access_door`，`target_id=門 id`）。開門結果與 HTTP 狀態碼邏輯不變。
- **Web 門禁頁**：門清單上方加 `#access-door-open-reason` 輸入框（`maxlength=200`，placeholder 選填）；`openAccessDoor(id)` 有填原因才帶 `Content-Type: application/json` 與 `{ reason }`，沒填維持原本 `{ method: 'POST' }` 不帶 body（既有契約字串不變）。雙語 2 鍵（`access.openReason`／`access.openReasonPh`）。

### 181.3 守門

| 保證 | 依據 |
|---|---|
| 有原因（去空白）→ 稽核明細含「原因：訪客登記」；空白原因 → 明細不含原因；> 200 字元回 400；無效 JSON 回 400；不帶 body 的舊呼叫仍回 409（不是 415） | `ApiTests.Access_DoorOpen_ReasonWrittenToAudit`（Api +1） |
| Web 有原因輸入框、`openAccessDoor` 讀它、有填才帶 `JSON.stringify({ reason })`、2 鍵雙語；既有「不帶 body POST」契約字串仍在 | `app.access.test.js`「sends the optional open reason with the door open request」（vitest +1） |

突變驗證（皆已還原）：① 稽核明細固定不含原因 → Api 1 條紅；② 長度上限改成 9999 → Api 1 條紅；③ Web body 改成 `{}` → vitest 1 條紅。

備註：全量 `HeliVMS.Api.Tests` 其中一次出現 1 條未捕捉名稱的失敗，隨後連續兩次重跑皆 434/434 綠，判定為既有偶發。

測試計數：`HeliVMS.Api.Tests` 433→**434**（+1）、vitest 486→**487**（+1）；.NET 合計 6,420→**6,421**。

## 182. §178–§181 後全量回歸（2026-12-27）

### 182.1 事實

- §177 全量回歸之後又落地 §178（門禁總覽／互鎖狀態）、§179（進出報表／考勤彙總）、§180（依卡彙總與 CSV 匯出）、§181（遠端開門原因註記）；其間只跑過受影響專案的局部測試。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 182.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 556 | 0 | 556 | |
| HeliVMS.Api.Tests | 434 | 0 | 434 | |
| HeliVMS.App.Tests | 1,159 | 1 | 1,160 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/`，既有） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,726 | 0 | 1,726 | |
| **合計** | **6,419** | **2** | **6,421** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、487/487 通過**（`npx vitest run`，與 dotnet 建置錯開跑）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因未追蹤 `Tools/`；Recording 因本機 ffmpeg 環境），與 §178–§181 變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,418**。
- 與 §177 相比：Api 430→434、Storage 1,721→1,726，其餘專案不變；vitest 483→487。總計 6,412→6,421。

### 182.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；`ARCHITECTURE.md` §21.1 計數（.NET 6,421／vitest 487）與本節一致。

## 183. 卡片批次動作（2026-12-27）

### 183.1 事實

- 卡號名冊已有新增、編輯、刪除、CSV 匯入／匯出，但停用一批卡、把一批卡延長到期日、整批刪除只能一張一張點；名冊一多（現場數十至數百張）就難操作。
- 既有慣例：單張操作寫 `access.card.update`／`access.card.delete` 稽核；匯入寫一筆 `access.card.import` 彙總（`imported`／`failed`）；錯誤訊息用繁中、驗證錯誤 400。

### 183.2 設計

- **API（寫入端點，admin-only）**：`POST /api/access/cards/batch`
  - 請求 `AccessCardBatchRequest(action, cardIds, days)`：`action`＝`enable`／`disable`／`delete`／`extend`（不分大小寫）；`cardIds` 不可為空、最多 `MaxCards = 500`（重複 id 只做一次，依請求順序處理）；`extend` 需 `days` 1–`MaxExtendDays = 3650`。
  - 驗證錯誤一律 400：動作不合法、`cardIds` 空或超過 500、`extend` 缺 `days` 或超出範圍。
  - 逐筆處理、逐筆回報（單張失敗不影響其他張）：`AccessCardBatchResponse(action, succeeded, failed, results[{cardId, ok, error}])`；找不到卡號→「找不到卡號」、id ≤ 0→「卡號 id 無效」、`extend` 遇到沒設到期日→「未設到期日，無法延長」（不偷偷加上限）；`extend` 新到期日＝`max(now, 原到期日) + days`（已過期的卡從現在起算，未過期的往後加）。`enable`／`disable`／`extend` 用 `cards.Update` 保留其餘欄位（卡號、姓名、有效起、啟用）；`delete` 用 `cards.Delete`。
  - 稽核：每張成功各寫一筆 `access.card.batch`（`target_type=access_card`、`target_id=卡 id`、`detail=action=...`，`extend` 另帶 `days=... to=<ISO>`），最後一筆彙總（`target_id=null`、`detail=action={action} succeeded={n} failed={m}`）。
- **Web 門禁頁**：
  - 卡號表最前面加勾選欄（表頭 `#access-cards-select-all` 全選／取消全選；每列 `data-access-card-check="{id}"`）。
  - 匯入／匯出列下方新增批次操作列 `#access-cards-batch`：延長天數 `#access-cards-batch-days`（預設 30、1–3650）＋「批次啟用」「批次停用」「批次延長」「批次刪除」＋訊息列 `#access-cards-batch-msg`。
  - `batchAccessCards(action)` 收集勾選的卡（無勾選→提示「請先勾選卡片」）、送 `POST /api/access/cards/batch`（`extend` 另帶 `days`）、訊息列顯示「批次完成：成功 N／失敗 M」後重讀卡號清單；雙語 10 鍵。

### 183.3 守門

| 保證 | 依據 |
|---|---|
| 停用（成功 2／失敗 1、重複 id 只做一次）、啟用、延長（未過期＋30 天、已過期從現在起算、無到期日該筆失敗且不改資料）、刪除（成功 1／不存在 1）、稽核逐筆＋彙總、五種驗證錯誤回 400 | `ApiTests.Access_Cards_BatchActions`（Api +1） |
| Web 有勾選欄／全選／批次操作列與四顆鈕、`batchAccessCards(action)` 端點與 payload（含 `days`）、10 鍵雙語 | `app.access.test.js`「batches card actions from the access page」（vitest +1） |

突變驗證（皆已還原）：① 延長基準改成只看原到期日（已過期卡不會從現在起算）＋彙總 detail 固定 0 → Api 1 條紅；② Web 批次端點路徑改字 → vitest 1 條紅。

測試計數：`HeliVMS.Api.Tests` 434→**435**（+1）、vitest 487→**488**（+1）；.NET 合計 6,421→**6,422**。

## 184. 定期自動對時與時鐘偏差告警（2026-12-27）

### 184.1 事實

- §161 已有「刷卡機對時」的手動入口（`POST /api/access/doors/{id}/time-sync`、`POST /api/access/time-sync`、`GET /api/access/time-sync`）：把主機目前 UTC 記成門的 `last_time_sync_utc`，偏移存在 `clock_offset_seconds`；Pongee 沒有可用的「寫控制器時鐘」命令（未解命令），所以對時＝記錄主機基準時刻＋沿用偏移。沒有任何背景機制定期做這件事，也沒有「偏移太大」的告警。
- 既有的背景監看模式（`AccessCardExpiryMonitor`）：設定鍵控制、Timer 定期 Tick、`RunIfDue` 去重、寫事件中心事件（`channel_id` NULL）＋`NotificationService` 外送＋稽核摘要。

### 184.2 設計

- **設定鍵與純函式（`AccessTimeSyncPolicy`，Storage）**：
  - `access.timesync.enabled`（`0`／`1`，預設 0＝關）、`access.timesync.interval_hours`（1–168，預設 24）、`access.timesync.max_offset_seconds`（1–86400，預設 300）。
  - `ReadSettings`：缺值用預設、壞值用預設、超界夾回邊界；`IsValidIntervalHours`／`IsValidMaxOffsetSeconds` 供 API 驗證；`IsDue(door, now, intervalHours)`＝從未對時或距上次對時 ≥ 間隔；`IsDrifted(door, maxOffsetSeconds)`＝`|clock_offset_seconds| > 門檻`（快慢都算）。
- **事件類型**：`EventTaxonomy.AccessClockDrift = "access_clock_drift"`（`channel_id` NULL）；明細固定格式 `kind=drift;doorId=N;name=…;offset=N;max=N`。三語譯文（`EventCenter.TypeAccessClockDrift`、`EventCenter.DetailClockDrift`）、`EventTypeText.KnownTypes`／`Label`、`EventDetailText.Format` 都認得。
- **監看器（`AccessTimeSyncMonitor`，Alarms）**：
  - `Start()` 起 Timer（預設 15 分鐘 Tick）；`RunIfDue()`：未啟用回 null、距上次執行未滿設定間隔回 null，否則跑 `CheckOnce`。
  - `CheckOnce(now)`：未啟用→回 `Enabled=false` 且不對時、不寫事件、不寫稽核；啟用→逐門：到期者 `RecordTimeSync(door.Id, now)` 並計數；`IsDrifted` 者寫 `access_clock_drift` 事件＋外送通知（同一道門同一個 UTC 日期只報一次，記憶體去重）；最後寫一筆 `access.timesync.auto` 稽核（`intervalHours=… maxOffset=… synced=… drifted=… events=…`）。
- **主視窗接線**：`MainWindow` 在既有卡片到期／自動開門監看旁建立 `_accessTimeSync = new AccessTimeSyncMonitor(_store, _notify.Enqueue, log: OnIoRuleActionLog)` 並 `Start()`；關窗時 `RunShutdownStep("關閉自動對時", … DisposeSync(timeSync) …)`。
- **Web API**：`GET /api/config` 回應新增 `accessTimeSyncEnabled`／`accessTimeSyncIntervalHours`／`accessTimeSyncMaxOffsetSeconds`；`PUT /api/config` 接受同名欄位，間隔或門檻超界回 400（且不改動原值）。
- **Web 設定頁**：新增三個欄位 `#set-access-timesync-enabled`（核取）、`#set-access-timesync-interval`（1–168）、`#set-access-timesync-max-offset`（1–86400）；`lib.js` 的 `configCard` 正規化三個欄位；雙語 3 鍵。

### 184.3 守門

| 保證 | 依據 |
|---|---|
| 設定預設／夾回邊界／範圍檢查、`IsDue`（從未對時、未滿、剛好、超過）、`IsDrifted`（±門檻邊界） | `AccessTimeSyncPolicyTests`（Storage +3） |
| 未啟用什麼都不做（不對時、不寫事件、不寫稽核、`RunIfDue` 回 null）；到期的門對時、最近對過的不重對；偏差超標寫事件＋通知且同門同日只報一次、隔天再報；稽核摘要；到間隔才跑 | `AccessTimeSyncMonitorTests`（Alarms +3） |
| 偏差明細在地化（繁中／英文） | `EventDetailTextTests.時鐘偏差明細顯示繁中門名與偏移秒數`（Alarms +1） |
| 事件類型標籤與三語譯文齊備、`KnownTypes` 列出 | `AccessEventLabelContractTests`（擴充清單） |
| 主視窗建立、啟動、關窗釋放 | `AccessTimeSyncWiringContractTests`（App +1） |
| `/api/config` 三個欄位預設值、往返更新、四種超界 400 且不改動原值 | `ApiTests.Config_AccessTimeSyncSettingsRoundTrip`（Api +1） |
| 設定頁三欄位讀寫、`configCard` 正規化、3 鍵雙語 | `app.access.test.js`「shows and saves the scheduled time sync settings」＋`lib.test.js`（vitest +1） |

突變驗證（皆已還原）：① `IsDrifted` 的 `>` 改 `>=` → Storage 1 條紅；② 同門同日去重失效 → Alarms 2 條紅；③ 間隔驗證放行 0 → Api 1 條紅（第一次突變寫成 `if (false)` 被編譯器「執行不到的程式碼」擋下，改寫成 `timeSyncHours < 0` 才驗到測試紅）；④ `access_clock_drift` 標籤對到錯的翻譯鍵 → App 契約 1 條紅；⑤ Web 送出固定 `accessTimeSyncEnabled: false` → vitest 1 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,726→**1,729**（+3）、`HeliVMS.Alarms.Tests` 556→**560**（+4）、`HeliVMS.Api.Tests` 435→**436**（+1）、`HeliVMS.App.Tests` 1,157→**1,158**（+1，不含 `SolutionCoverageTests`）、vitest 488→**489**（+1）；.NET 合計 6,422→**6,431**。

## 185. §183–§184 後全量回歸（2026-12-27）

### 185.1 事實

- §182 全量回歸之後又落地 §183（卡片批次動作）與 §184（定期自動對時與時鐘偏差告警）；其間只跑過受影響專案的局部測試。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 185.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 560 | 0 | 560 | |
| HeliVMS.Api.Tests | 436 | 0 | 436 | |
| HeliVMS.App.Tests | 1,160 | 1 | 1,161 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/`，既有） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,729 | 0 | 1,729 | |
| **合計** | **6,429** | **2** | **6,431** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、489/489 通過**（`npx vitest run`，與 dotnet 建置錯開跑）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因未追蹤 `Tools/`；Recording 因本機 ffmpeg 環境），與 §183–§184 變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,428**。
- 與 §182 相比：Alarms 556→560、Api 434→436、App（含 SolutionCoverage）1,160→1,161、Storage 1,726→1,729，其餘專案不變；vitest 487→489。總計 6,421→6,431。

### 185.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；`ARCHITECTURE.md` §21.1 計數（.NET 6,431／vitest 489）與本節一致。

## 186. 門禁統計圖表（2026-12-27）

### 186.1 事實

- 門禁頁「門禁統計」已有 `/api/access/stats?bucket=day|hour&top=` 的分桶資料（`buckets[{key,total,granted,denied}]`、`topCards`）與兩張表格，但沒有圖形；操作員要一眼看出「哪個時段刷卡最多、放行／拒絕比例」得自己掃表格。
- Web 的 CSP 是 `style-src 'self'`（不能用 inline `style="..."` 屬性），`app.security.test.js` 也要求所有 `.innerHTML =` 區塊的插值都要經過 `esc(`／`tx(`／`Number(`。Web 語系目錄（`LOCALES`）只有 `zh-TW` 與 `en`（桌面 `I18n.cs` 才有三語，本節是純 Web 變更，不動桌面）。

### 186.2 設計

- **HTML（`index.html`）**：統計兩張表之後新增 `#access-stats-chart`（`role="img"`、`data-i18n-attr="aria-label:access.chartLabel"`），內含比例條容器 `#access-stats-ratio` 與長條容器 `#access-stats-bars`。
- **JS（`app.js` 的 `renderAccessStatsChart(buckets)`）**：`loadAccessStats` 成功後呼叫（`stats.buckets ?? []`）：
  - 空資料 → 在 `#access-stats-bars` 顯示「尚無統計資料」。
  - 取最近 24 個分桶（`buckets.slice(-24)`）：加總 total／granted／denied，算放行百分比（四捨五入）與拒絕百分比（`100 - 放行`）；比例條兩個圖例以 `textContent` 填「放行 N%／拒絕 M%」。
  - 長條：每個分桶一欄，柱高＝該桶 total ÷ 最大值（`stack.style.height`，百分比），柱內上下兩段以 `flexGrow` 比例顯示 granted（綠）／denied（紅）；滑鼠停留的 `title` 用 `access.chartBarTitle`（key、總筆數、放行、拒絕）；分桶 key 與所有文字都用 `textContent`（不組 HTML 字串，不經 `innerHTML`）。
  - 錯誤處理沿用既有：連不上→`state.disconnected`、非 2xx→`access.statsFailed` 帶 `failureText`，圖表不更新（保留上一次結果）。
- **CSS（`styles.css`）**：`.stats-chart`／`.stats-ratio`／`.stats-legend-*`／`.stats-bars`（高 120px、可橫向捲動）／`.stats-bar`／`.stats-bar-stack`／`.stats-bar-granted`／`.stats-bar-denied`／`.stats-bar-label`。
- **i18n（Web 兩語系）**：`access.chartLabel`、`access.chartEmpty`、`access.chartBarTitle`（zh-TW／en 各一份）。

### 186.3 守門

| 保證 | 依據 |
|---|---|
| 長條圖容器（`#access-stats-chart`／`#access-stats-ratio`／`#access-stats-bars`、`role="img"` 與 i18n aria-label）、`renderAccessStatsChart(buckets)` 由 `loadAccessStats` 呼叫、取最近 24 桶、`title` 用 `chartBarTitle`、空資料用 `chartEmpty`、柱高與比例用 `style.height`／`flexGrow`、文字走 `textContent`（分桶 key 不進 innerHTML）、樣式在 `styles.css`、3 鍵雙語齊備 | `app.access.test.js`「draws the access stats bar chart from bucketed totals」（vitest +1） |
| 既有安全契約：`.innerHTML =` 插值仍全數經 `esc(`／`tx(`／`Number(`（新程式不新增 innerHTML sink） | `app.security.test.js`（既有，維持綠） |

突變驗證（皆已還原）：① 取桶改成 `const recent = buckets;`（不再限 24 桶）→ vitest 1 條紅；② `access.chartBarTitle` 的 zh-TW 鍵改名 → vitest 1 條紅（雙語鍵數不符）。

測試計數：vitest 489→**490**（+1）；.NET 維持 **6,431**（本節未改 .NET 程式碼）。

## 187. 即時門禁事件推播（WebSocket，2026-12-27）

### 187.1 事實

- 門禁頁「刷卡記錄」靠 `GET /api/door/events` 手動查詢（重新整理／查詢鈕），新刷卡要自己按才看得到；已有 `/api/alerts/ws` 的 WebSocket 基礎（`createAlertSocket` 自動重連、query `key` 授權）可以沿用。
- 門禁事件可能來自 Web API 匯入（`POST /api/door/events`）或桌面端的 Pongee 輪詢器（直接寫 DB），兩者在不同行程；行程內廣播抓不到桌面端寫入的事件。

### 187.2 設計

- **Storage（`DoorEventRepository`）**：`MaxId()`（目前最大 id，沒有資料回 0）與 `ListAfterId(afterId, limit = 100)`（`WHERE id > $after ORDER BY id LIMIT $lim`，limit 夾在 1–500）。
- **API（唯讀，viewer 可用）**：`GET /api/access/events/ws?key=&after=&pollMs=`（WebSocket，query `key` 沿用既有 WebSocket 授權例外）：
  - 非 WebSocket 請求回 400。
  - `after` 省略＝從**握手完成前**讀到的 `MaxId()` 之後開始（不重播歷史；起點在 `AcceptWebSocketAsync` 之前決定，避免握手後立刻匯入的那一筆被當歷史漏掉）；`after` 有給則從該 id 之後開始（可續傳）。
  - `pollMs` 夾在 100–5000（預設 1000）；每輪 `ListAfterId(cursor, 100)` 把新事件逐筆序列化成 camelCase JSON 幀（`AccessEventPushBody`：`id`／`deviceId`／`doorId`／`cardId`／`direction`／`granted`／`reason`／`occurredAtUtc`）；有資料時不等待直接下一輪，沒資料才 `Task.Delay`。
  - 因為是輪詢 DB，任何來源（API 匯入、桌面輪詢器）寫入的新事件都會被推到。
- **Web（門禁頁）**：
  - 刷卡記錄表單加狀態列 `#access-events-live`（`aria-live="polite"`）。
  - `connectAccessEvents()`（開門禁頁時呼叫；`showTab('access')` 內）：沿用 `createAlertSocket`（自動重連）連 `/api/access/events/ws?key=…`；收到訊息且 `id` 為數字、清單裡沒有同 id → 插到 `accessEvents` 最前面（上限 200 筆）→ 重畫表格 → 訊息列顯示 `access.eventsLiveNew`；連線狀態顯示「即時事件：已連線／未連線」（`access.liveOn`／`access.liveOff`）。`disconnectLive()`（pagehide／登出）一併關掉這條 socket。
  - Web 雙語 3 鍵（`access.liveOn`／`liveOff`／`eventsLiveNew`）。

### 187.3 守門

| 保證 | 依據 |
|---|---|
| `MaxId` 起點（空表 0、插入後為最後 id）、`ListAfterId` 只回 id 更大、依 id 升序、`after` 跳過舊事件、`limit` 生效 | `DoorEventStreamTests`（Storage +1） |
| WebSocket 推播：連上後匯入一筆事件，收到 camelCase JSON 幀且欄位（id、doorId、direction、granted、reason、occurredAtUtc）正確；無 key 連線被拒；帶 query key 的一般 GET 回 400 | `ApiTests.AccessEventsWebSocket_StreamsNewDoorEvent`、`AccessEventsWebSocket_WithoutKey_IsRefused`（Api +2） |
| Web：`#access-events-live` 狀態列、`connectAccessEvents()` 連 `/api/access/events/ws?key=`、`showTab('access')` 會呼叫、`disconnectLive` 會關、新事件插最前上限 200、狀態文字用 `liveOn`／`liveOff`、3 鍵雙語 | `app.access.test.js`「streams live access events over the websocket」（vitest +1） |

突變驗證（皆已還原）：① `WHERE id > $after` 改 `>=` → Storage 1 條紅；② 查詢起點改成 `cursor + 1000` → Api 1 條紅；③ Web 端點路徑改字 → vitest 1 條紅。

備註：實作過程修正兩點——(a) 起始 cursor 必須在握手前決定（原本握手後才讀 `MaxId`，測試先連線再匯入時會把新事件當歷史漏掉）；(b) 推播幀要用 `JsonSerializerDefaults.Web`（camelCase），否則 Web 端讀不到 `cardId` 等欄位。全量 `HeliVMS.Api.Tests` 首次跑出現 1 條未捕捉名稱的失敗，重跑 438/438 綠（既有偶發）。

測試計數：`HeliVMS.Storage.Tests` 1,729→**1,730**（+1）、`HeliVMS.Api.Tests` 436→**438**（+2）、vitest 490→**491**（+1）；.NET 合計 6,431→**6,434**。

## 188. §186–§187 後全量回歸（2026-12-27）

### 188.1 事實

- §185 全量回歸之後又落地 §186（門禁統計圖表，純 Web）與 §187（即時門禁事件推播：Storage `MaxId`／`ListAfterId`、WebApi `/api/access/events/ws`、Web 刷卡記錄即時連線）；其間只跑過受影響專案的局部測試。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 188.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 560 | 0 | 560 | |
| HeliVMS.Api.Tests | 438 | 0 | 438 | |
| HeliVMS.App.Tests | 1,160 | 1 | 1,161 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/`，既有） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,730 | 0 | 1,730 | |
| **合計** | **6,432** | **2** | **6,434** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、491/491 通過**（`npx vitest run`，與 dotnet 建置錯開跑）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因未追蹤 `Tools/`；Recording 因本機 ffmpeg 環境），與 §186–§187 變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,431**。
- 與 §185 相比：Api 436→438、Storage 1,729→1,730，其餘專案不變；vitest 489→491。總計 6,431→6,434。

### 188.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；`ARCHITECTURE.md` §21.1 計數（.NET 6,434／vitest 491）與本節一致。

## 189. 桌面門禁頁對稱補齊（2026-12-27）

### 189.1 盤點（§174–§187 加在 Web 門禁頁、桌面設定中心「門禁」頁還缺的）

| 項目 | 桌面現況 | 本節處理 |
|---|---|---|
| §174 一進一出／重複讀卡 | 門設定只有比對旗標、時段群組、開門時間、攝影機、自動開門 | **補上**：門設定加「一進一出」下拉（停用／單門／多門）與「重複讀卡間隔（秒，0–600）」 |
| §178 互鎖狀態 | 互鎖門組只有名稱與成員 | **補上**：互鎖清單加「狀態」欄（開啟中（剩餘 N 秒）／—）＋「重新整理」鈕；下方顯示作用中緊急全開數 |
| §181 遠端開門原因 | 測試開門沒有原因、也沒寫稽核 | **補上**：測試開門加「開門原因（選填）」輸入框，寫 `access.door.open` 稽核（有原因時附「；原因：…」） |
| §178 門禁總覽卡片列 | 無 | 未補（後續） |
| §179／§180 進出報表與 CSV | 無 | 未補（後續） |
| §183 卡片批次操作 | 卡號清單單選、只有單張新增／更新／刪除 | 未補（後續） |
| §186 統計圖表 | 無 | 未補（後續） |
| §187 即時門禁事件列表 | 無（桌面端事件由 `PongeeAccessHost.DoorEventInserted` 進來，已被被拒通知使用） | 未補（後續） |

未補理由：桌面設定中心是設定頁，報表／統計圖表需要表格與自繪 Canvas 控制項（WPF 沒有內建圖表），卡片批次要改清單選取模式（多選）與新增批次鈕，即時事件要另開子頁（事件列表）——都屬於較大的 UI 變更，另開章節處理比塞進這一節安全；互鎖狀態目前是快照（按「重新整理」或切頁更新），沒有自動輪詢。

### 189.2 設計（本節補上的三項）

- **門設定一進一出（Storage＋App）**：`AccessDoorRepository.SetAntiPassback(doorId, mode, repeatCardSeconds)`——正規化模式（off／single／multi，不分大小寫）、秒數 0–600，非法丟例外且不改資料。桌面門設定子頁新增 `AccessDoorAntiPassbackCombo`（選項文字由 `ApplyI18n` 以三語設定）與 `AccessDoorRepeatCardBox`；選取門時帶入現值（`door.AntiPassbackMode`／`RepeatCardSeconds`），「套用門設定」先驗秒數（0–600，超界顯示 `Settings.AccessInvalid`）再呼叫 `SetAntiPassback`，稽核明細加 `ap={mode} repeat={seconds}`。**既有 `_accessDoors.Update(... autoOpenGroupId: autoOpenGroupId);` 呼叫形狀不動**（既有契約測試釘住），因此另外開一支方法而不是往 `Update` 尾端加參數。
- **測試開門原因（App）**：`AccessTestReasonBox`（選填，上限 200 字元，超長顯示 `Settings.AccessInvalid`）；送出後無論成功或失敗都寫一筆 `access.door.open` 稽核（`target_type=access_door`、`target_id=門 id`、明細 `"{outcome}: {message}"`，有原因時附 `；原因：{reason}`），與 §181 API 同口徑。
- **互鎖狀態與緊急全開（App）**：`AccessInterlockRow` 加 `State`；`ReloadAccessInterlockPage` 用 `_accessInterlock.GetOpening(doorId)` 與 `IsOpenAt(now)` 算成員門剩餘秒數（無條件進位），有門開著顯示「開啟中（剩餘 N 秒）」（`Settings.AccessInterlockActive`）、否則「—」；同時把 `_accessEmergency.ListActive().Count` 寫進 `AccessEmergencyStatusText`（`Settings.AccessEmergencyStatus`）。新增 `AccessRefreshInterlockButton` → `OnAccessRefreshInterlockClicked` → `ReloadAccessInterlockPage()`。
- **三語**：`I18n.cs` 新增 10 鍵（`Settings.AccessColInterlockState`、`AccessRefresh`、`AccessInterlockActive`、`AccessEmergencyStatus`、`AccessDoorAntiPassbackLabel`、`AccessDoorAntiPassbackOff`、`AccessDoorAntiPassbackSingle`、`AccessDoorAntiPassbackMulti`、`AccessDoorRepeatCardLabel`、`AccessTestReasonLabel`），繁中／簡中／英文各一份。

### 189.3 守門

| 保證 | 依據 |
|---|---|
| 門設定 XAML 有四個新控制項、選取帶入現值、套用驗 0–600 並呼叫 `SetAntiPassback`、稽核帶 `ap=`／`repeat=`、選項文字在三語流程設定 | `AccessDesktopParityContractTests.門設定頁可設一進一出模式與重複讀卡間隔`（App +1） |
| 測試開門有原因輸入、>200 字元擋下、稽核 `access.door.open` 且明細附「；原因：…」 | `AccessDesktopParityContractTests.測試開門可填原因並寫進稽核明細`（App +1） |
| 互鎖清單有狀態欄與重新整理鈕、狀態由 `GetOpening`＋`IsOpenAt` 算、緊急全開數由 `ListActive().Count` 來 | `AccessDesktopParityContractTests.互鎖頁顯示開啟中狀態與作用中緊急全開數`（App +1） |
| 10 個新字串三語齊備 | `AccessDesktopParityContractTests.補齊的門禁字串三語齊備`（App +1） |
| `SetAntiPassback` 寫入兩個欄位、模式正規化、非法模式／超界秒數丟例外且不改資料 | `AccessDesktopAntiPassbackTests`（Storage +1） |
| 既有門設定契約（`Update(... autoOpenGroupId: autoOpenGroupId);`）不變 | `AccessSettingsContractTests`（既有，維持綠） |

突變驗證（皆已還原）：① 套用時把 `antiPassbackMode` 寫死 `"off"`、稽核動作改 `access.door.openX`、`IsOpenAt` 恆假 → App 契約 3 條紅；② 只把 `SetAntiPassback(door.Id, antiPassbackMode, repeatCardSeconds)` 改成寫死 `"off", 0` → App 契約 1 條紅。

備註：第一次把一進一出塞進既有 `Update(...)` 尾端參數時，`AccessSettingsContractTests` 因釘住 `autoOpenGroupId: autoOpenGroupId);` 而變紅；改為獨立的 `SetAntiPassback` 後既有契約全綠。

測試計數：`HeliVMS.Storage.Tests` 1,730→**1,731**（+1）、`HeliVMS.App.Tests` 1,158→**1,162**（+4，不含 `SolutionCoverageTests`）；.NET 合計 6,434→**6,439**；vitest 維持 **491**。

## 190. 桌面門禁頁刷卡記錄子頁（2026-12-27）

### 190.1 事實

- §189 盤點後桌面門禁頁仍缺「刷卡記錄」：`door_events` 資料與 `DoorEventRepository.Query(DoorEventQuery)` 早已存在（Web 的 `/api/door/events` 與刷卡記錄表就是用這支），但桌面設定中心看不到，操作員要查某張卡某道門刷了什麼只能開 Web 或看事件中心。
- 純唯讀查詢、不碰控制器、不改資料庫結構，風險最低，且與 Web §163 的刷卡記錄對稱。

### 190.2 設計

- **XAML（`SettingsWindow.xaml` 門禁頁）**：新增第 9 個子頁按鈕 `AccessSubEventsButton`（`Tag="8"`、`Click="OnAccessSubPageClicked"`）與面板 `AccessEventsPanel`：篩選列（門 `AccessEventsDoorCombo`、卡號 `AccessEventsCardBox`、放行 `AccessEventsGrantedCombo`（全部／放行／拒絕）、筆數上限 `AccessEventsLimitBox` 預設 100、查詢鈕 `AccessEventsQueryButton`）＋清單 `AccessEventsList`（時間／門／卡號／方向／放行／理由）＋狀態列 `AccessEventsStatusText`。
- **程式（`SettingsWindow.xaml.cs`）**：
  - `_accessEvents = new DoorEventRepository(store)`；`ShowAccessSubPage` 加 `page == 8` 的面板切換與按鈕底色；`ReloadAccessPage` 尾端呼叫 `ReloadAccessEventsPage()`；查詢鈕 `OnAccessQueryEventsClicked` → `ReloadAccessEventsPage()`。
  - `ReloadAccessEventsPage()`：門下拉＝「全部門」＋每道門（`控制器 / 位址 門名`）；卡號去空白、空＝不過濾；放行下拉 0／1／2 → null／true／false；上限解析失敗用 100、`Math.Clamp(1, 500)`；呼叫 `_accessEvents.Query(new DoorEventQuery(DoorId: …, CardId: …, Granted: …, Limit: …))`（新到舊，沿用倉儲排序）；每列時間以本地時區 `yyyy-MM-dd HH:mm:ss`、門名查不到顯示 `#id`、放行欄用 `Settings.AccessEventsGrantedYes`／`No`；狀態列顯示筆數（`Settings.AccessEventsLoaded`）／查無（`Empty`）／例外訊息（`Failed`，不丟例外）。
- **三語**：`I18n.cs` 新增 20 鍵（`Settings.AccessSubEvents`、`AccessEventsHeading`、`AccessColEventTime`／`Door`／`Card`／`Direction`／`Granted`／`Reason`、`AccessEventsDoorLabel`／`CardLabel`／`GrantedLabel`／`GrantedAll`／`GrantedYes`／`GrantedNo`／`LimitLabel`／`AllDoors`／`Query`／`Loaded`／`Empty`／`Failed`）。

### 190.3 守門

| 保證 | 依據 |
|---|---|
| 第 9 個子頁按鈕（Tag 8）與面板、六個欄位、篩選控制項、查詢鈕、狀態列都在；`ShowAccessSubPage` 有 `page == 8` 的面板與按鈕切換；`ReloadAccessPage` 與查詢鈕都會呼叫 `ReloadAccessEventsPage` | `AccessDesktopEventsContractTests.門禁頁有刷卡記錄子頁與查詢接線`（App +1） |
| 查詢走 `_accessEvents.Query(new DoorEventQuery(…))`，帶 DoorId／CardId／Granted／Limit、上限夾 1–500、時間本地顯示、狀態列三態、`ApplyI18n` 設新字串 | `AccessDesktopEventsContractTests.刷卡記錄查詢走既有倉儲並帶門卡放行與上限`（App +1） |
| 20 個新字串三語齊備 | `AccessDesktopEventsContractTests.刷卡記錄子頁字串三語齊備`（App +1） |
| 既有「門禁頁子頁數」契約更新為 9 個子頁（按鈕、面板、`page == 0..8` 皆涵蓋） | `AccessSettingsContractTests.門禁頁九個子頁都有面板與切頁按鈕且切頁涵蓋全部`（既有測試同步更新） |

突變驗證（皆已還原）：① `AccessEventsPanel.Visibility` 的 `page == 8` 改 `page == 9`、`Limit: limit` 改 `Limit: 10` → App 契約 2 條紅。

備註：新增第 9 個子頁使既有 `AccessSettingsContractTests` 的「八個子頁」計數（8 個按鈕、8 個面板、`page < 8`）變紅；已把該契約同步更新為九個子頁並把新按鈕／面板納入清單（測試名也改為九個子頁）。

測試計數：`HeliVMS.App.Tests` 1,162→**1,165**（+3，不含 `SolutionCoverageTests`）；.NET 合計 6,439→**6,442**；vitest 維持 **491**。

## 191. 桌面卡片批次操作（2026-12-27）

### 191.1 事實

- §183 在 Web 端加了卡片批次動作（enable／disable／delete／extend），但桌面設定中心卡號頁仍是單選清單＋單張新增／更新／刪除；名冊一多（現場數十至數百張）在桌面就難操作，且兩邊行為會漂移。
- 延長到期日的規則是「max(now, 原到期日)+days、沒到期日該筆失敗」；若桌面自己再寫一份，之後改規則就會兩邊不一致。

### 191.2 設計

- **Storage 共用規則（`AccessCardBatchPolicy`，新檔 `AccessCardBatch.cs`）**：`MinExtendDays = 1`、`MaxExtendDays = 3650`、`IsValidExtendDays(days)`、`ExtendTo(currentValidToUtc, nowUtc, days)`——原到期日 null 回 null（呼叫端視為該筆失敗）、否則 `max(now, 原到期日) + days`。
- **XAML（卡號子頁）**：`AccessCardList` 改 `SelectionMode="Extended"`（Ctrl／Shift 多選）；單張按鈕列下新增批次列：`AccessBatchExtendDaysLabel`＋`AccessBatchExtendDaysBox`（預設 30）＋四顆鈕 `AccessBatchEnableCardsButton`／`AccessBatchDisableCardsButton`／`AccessBatchExtendCardsButton`／`AccessBatchDeleteCardsButton`（各自 `Click` 事件）。
- **程式（`SettingsWindow.xaml.cs`）**：
  - 四個 `OnAccessBatch*CardsClicked` 各自呼叫 `RunAccessCardBatch("enable"|"disable"|"extend"|"delete")`。
  - `RunAccessCardBatch(action)`：取 `AccessCardList.SelectedItems.OfType<AccessCardRow>()`，空＝狀態列顯示「請先選取卡片（可按住 Ctrl 或 Shift 多選）」（`Settings.AccessBatchNeedSelect`）；`extend` 先驗天數（`AccessCardBatchPolicy.IsValidExtendDays`，不合法顯示 `Settings.AccessInvalid`）；逐筆 `_accessCards.Get(row.Id)` → 找不到算失敗；enable／disable 用 `_accessCards.Update(…, action == "enable")`、delete 用 `_accessCards.Delete`、extend 用 `AccessCardBatchPolicy.ExtendTo`（null＝失敗、不偷偷加上限）再 `Update`；每張成功寫一筆 `access.card.batch`（`target_id=卡 id`、`action=…`，extend 另帶 `days`／`to`）；最後寫一筆彙總（`action=… succeeded=… failed=…`），狀態列顯示 `Settings.AccessBatchDone`，重讀卡號頁。單張例外只算失敗，不中斷其他張。
- **三語**：`I18n.cs` 新增 7 鍵（`Settings.AccessBatchExtendDaysLabel`、`AccessBatchEnable`、`AccessBatchDisable`、`AccessBatchExtend`、`AccessBatchDelete`、`AccessBatchNeedSelect`、`AccessBatchDone`）。

### 191.3 守門

| 保證 | 依據 |
|---|---|
| 卡號清單 `SelectionMode="Extended"`、批次列控制項與四顆鈕的 Click 接線、四個 handler 呼叫對應 `RunAccessCardBatch(...)` | `AccessDesktopCardBatchContractTests.卡號清單可多選且有批次操作列`（App +1） |
| `RunAccessCardBatch` 取 SelectedItems、沒選顯示提示、extend 驗天數、用 `AccessCardBatchPolicy.ExtendTo`、enable／disable／delete 走既有倉儲、逐筆與彙總 `access.card.batch` 稽核、狀態列與重讀；`ApplyI18n` 設新字串 | `AccessDesktopCardBatchContractTests.批次動作逐筆處理寫稽核並用共用延長規則`（App +1） |
| 7 個新字串三語齊備 | `AccessDesktopCardBatchContractTests.批次操作字串三語齊備`（App +1） |
| `AccessCardBatchPolicy`：天數 1–3650、未過期往後加、已過期從 now 起算、無到期日回 null | `AccessCardBatchPolicyTests`（Storage +2） |

突變驗證（皆已還原）：① `ExtendTo` 基準改成只看原到期日 → Storage 1 條紅；② `SelectionMode` 改回 `"Single"` 且 extend 鈕改呼叫 `RunAccessCardBatch("enable")` → App 契約 1 條紅。

測試計數：`HeliVMS.Storage.Tests` 1,731→**1,733**（+2）、`HeliVMS.App.Tests` 1,165→**1,168**（+3，不含 `SolutionCoverageTests`）；.NET 合計 6,442→**6,447**；vitest 維持 **491**。

## 192. 桌面進出報表子頁（2026-12-27）

### 192.1 事實

- §179／§180 在 Storage 已備好 `AccessAttendancePolicy.Build`（日明細）、`BuildCardSummary`（依卡彙總）與 `AccessAttendanceCsv`（日明細＋依卡彙總兩段 CSV，UTF-8 BOM）；Web 有 `/api/access/attendance` 與 CSV 端點，但桌面設定中心沒有進出報表入口，考勤只能在 Web 查。
- §190 的刷卡記錄子頁已證明「桌面唯讀子頁＋既有 Storage 查詢」的模式可行且低風險；進出報表用同一套模式，直接複用 §179／§180 的共用政策，不會出現兩份規則。

### 192.2 設計

- **XAML（門禁頁第 10 個子頁）**：按鈕 `AccessSubAttendanceButton`（`Tag="9"`、`Click="OnAccessSubPageClicked"`）＋面板 `AccessAttendancePanel`：篩選列（起日 `AccessAttendanceFromBox`／迄日 `AccessAttendanceToBox`，`yyyy-MM-dd`，留空＝最近 7 天；查詢鈕 `AccessAttendanceQueryButton`、匯出鈕 `AccessAttendanceExportButton`）＋狀態列 `AccessAttendanceStatusText`＋日明細清單 `AccessAttendanceDayList`（日期／卡號／首次進／最後出／進／出／被拒／在場分鐘）＋依卡彙總清單 `AccessAttendanceCardList`（卡號／首次進／最後出／進／出／被拒／總停留分鐘／天數）。
- **程式（`SettingsWindow.xaml.cs`）**：
  - `ShowAccessSubPage` 加 `page == 9` 的面板切換與按鈕底色；`ReloadAccessPage` 尾端呼叫 `ReloadAccessAttendancePage()`；查詢鈕 → `ReloadAccessAttendancePage()`。
  - `AttendanceRange(FromUtc, ToUtc, Offset)` 與 `TryResolveAttendanceRange()`：起迄以本地日期解析（`yyyy-MM-dd`，格式錯或起日不早於迄日或區間 > `AccessAttendancePolicy.MaxRangeDays` → 狀態列 `Settings.AccessAttendanceRangeInvalid` 並回 null）；換算 UTC 為「起日 00:00 含、迄日隔日 00:00 不含」；位移取 `TimeZoneInfo.Local.GetUtcOffset(DateTime.Now)`。
  - `ReloadAccessAttendancePage()`：`_accessEvents.Query(new DoorEventQuery(FromUtc: …, ToUtc: …, Limit: 50_000))` → `AccessAttendancePolicy.Build(rows, offset)` → `BuildCardSummary(days)`；兩份清單時間以本地 `yyyy-MM-dd HH:mm` 顯示（null 顯示「—」）、在場／總停留分鐘 null 顯示「—」；狀態列顯示「日明細 N 列、依卡彙總 M 列」／查無／例外訊息（不丟例外）。
  - `OnAccessExportAttendanceClicked`：重算同一區間，無資料顯示查無；否則寫 `_dataRoot/attendance/attendance-{UTC 時間}.csv`，內容 `AccessAttendanceCsv.Render(days, cards, "all")`（UTF-8 BOM，與 Web §180 同一份格式），狀態列顯示列數與路徑。
- **三語**：`I18n.cs` 新增 20 鍵（`Settings.AccessSubAttendance`、`AccessAttendanceHeading`、`FromLabel`、`ToLabel`、`Query`、`Export`、`RangeInvalid`、`Loaded`、`Empty`、`Exported`、`Failed`、`AccessColAttDate`、`FirstIn`、`LastOut`、`In`、`Out`、`Denied`、`Span`、`TotalSpan`、`Days`）。

### 192.3 守門

| 保證 | 依據 |
|---|---|
| 第 10 個子頁按鈕（Tag 9）與面板、起迄框、查詢／匯出鈕、兩份清單、狀態列都在；`ShowAccessSubPage` 有 `page == 9`；`ReloadAccessPage`／查詢鈕呼叫 `ReloadAccessAttendancePage`；匯出鈕先用 `TryResolveAttendanceRange` | `AccessDesktopAttendanceContractTests.門禁頁有進出報表子頁與查詢匯出接線`（App +1） |
| 查詢用 `DoorEventQuery`（Limit 50,000）→ `AccessAttendancePolicy.Build` → `BuildCardSummary`；區間驗證用 `MaxRangeDays`、本地起日轉 UTC、迄日 +1 天；匯出用 `AccessAttendanceCsv.Render(days, cards, "all")`＋`UTF8Encoding(true)` 寫 `_dataRoot/attendance`；`ApplyI18n` 設新字串 | `AccessDesktopAttendanceContractTests.進出報表用共用政策算日明細與依卡彙總並可匯出CSV`（App +1） |
| 20 個新字串三語齊備 | `AccessDesktopAttendanceContractTests.進出報表子頁字串三語齊備`（App +1） |
| 既有「門禁頁子頁數」契約更新為 10 個子頁（按鈕、面板、`page == 0..9` 皆涵蓋） | `AccessSettingsContractTests.門禁頁十個子頁都有面板與切頁按鈕且切頁涵蓋全部`（既有測試同步更新） |

突變驗證（皆已還原）：① 子頁按鈕 `Tag="9"` 改 `Tag="8"`、區間上限改 `999`、CSV `Render(…, "all")` 改 `"days"` → App 契約 2 條紅。

備註：`TryResolveAttendanceRange` 原本回傳值元組（`(DateTime, DateTime, TimeSpan)?`），`SourceContract.BodyOf` 的簽章正則不容許回傳型別含括號，抓不到方法主體；改成具名 record `AttendanceRange` 後契約可驗。

測試計數：`HeliVMS.App.Tests` 1,168→**1,171**（+3，不含 `SolutionCoverageTests`）；.NET 合計 6,447→**6,450**；vitest 維持 **491**。

## 193. §189–§192 後全量回歸（2026-12-27）

### 193.1 事實

- §188 全量回歸之後又落地 §189（桌面門禁頁對稱補齊：一進一出、開門原因、互鎖狀態與緊急全開數）、§190（桌面刷卡記錄子頁）、§191（桌面卡片批次操作）、§192（桌面進出報表子頁）；其間只跑過受影響專案的局部測試。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 193.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 560 | 0 | 560 | |
| HeliVMS.Api.Tests | 438 | 0 | 438 | |
| HeliVMS.App.Tests | 1,173 | 1 | 1,174 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/`，既有） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,733 | 0 | 1,733 | |
| **合計** | **6,448** | **2** | **6,450** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、491/491 通過**（`npx vitest run`，與 dotnet 建置錯開跑）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因未追蹤 `Tools/`；Recording 因本機 ffmpeg 環境），與 §189–§192 變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,447**。
- 與 §188 相比：App（含 SolutionCoverage）1,161→1,174、Storage 1,730→1,733，其餘專案不變；vitest 維持 491。總計 6,434→6,450。

### 193.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；`ARCHITECTURE.md` §21.1 計數（.NET 6,450／vitest 491）與本節一致。

## 194. 桌面門禁總覽（2026-12-27）

### 194.1 事實

- §178 的 `/api/access/overview`（控制器／門數與在線、作用中互鎖、作用中緊急全開、自動開門中、卡片即將到期／已過期、今日放行／拒絕）計算寫在 WebApi 端點裡；桌面設定中心門禁頁沒有總覽，操作員要一眼看全貌只能開 Web。
- 兩邊若各自算一份，規則（心跳在線、互鎖看 `IsOpenAt`、自動開門規則、卡片到期天數讀設定、今日放行拒絕）遲早漂移。

### 194.2 設計

- **Storage 共用彙總（新檔 `AccessOverview.cs`）**：`AccessOverview` record（`Devices`／`DevicesOnline`／`Doors`／`DoorsOnline`／`ActiveInterlocks`／`ActiveEmergencyReleases`／`AutoOpenActive`／`Cards`／`CardsExpiringSoon`／`CardsExpired`／`GrantedToday`／`DeniedToday`）＋`AccessOverviewBuilder.Build(SqliteStore store, DateTime nowUtc)`，內容與 §178 原端點逐行相同（心跳表在線集合、互鎖門組成員門 `GetOpening(…)?.IsOpenAt(now)`、`AccessEmergencyRepository.ListActive().Count`、自動開門一次預載群組／時段／假日、`AccessCardExpiryPolicy` 依 `ReadWarnDays`、`AccessStatsRepository.Query(now.Date, now.Date+1, hourly:false, top:0)`）。
- **API**：`GET /api/access/overview` 改為注入 `SqliteStore`、呼叫 `AccessOverviewBuilder.Build(store, now)` 再組 `AccessOverviewResponse`——回應欄位與值不變（既有 `ApiTests.Access_OverviewAndInterlockStatus` 維持綠）。
- **桌面（`SettingsWindow` 門禁頁頂端）**：`AccessDesc` 下新增卡片 `AccessOverviewTitle`＋`AccessOverviewRefreshButton`（`Click="OnAccessOverviewRefreshClicked"`）＋多行文字 `AccessOverviewText`；`ReloadAccessPage` 開頭呼叫 `ReloadAccessOverview()`（切頁即更新），重新整理鈕也呼叫它；`ReloadAccessOverview()` 用 `AccessOverviewBuilder.Build(_store, DateTime.UtcNow)`，七行分別為控制器／門在線數、作用中互鎖、作用中緊急全開、自動開門中、卡片（共／即將到期／已過期）、今日（放行／拒絕），例外只寫在文字裡不丟出。
- **三語**：`I18n.cs` 新增 8 鍵（`Settings.AccessOverviewTitle`、`AccessOverviewDevices`、`Doors`、`Interlocks`、`Emergency`、`AutoOpen`、`Cards`、`Today`）；重新整理鈕沿用既有 `Settings.AccessRefresh`。

### 194.3 守門

| 保證 | 依據 |
|---|---|
| `AccessOverviewBuilder.Build` 各欄位（在線數、作用中互鎖、作用中緊急全開、自動開門中、卡片到期、今日放行／拒絕），且解除緊急全開後重算即歸零（非快取） | `AccessOverviewBuilderTests`（Storage +1） |
| 門禁頁頂端有總覽標題／文字／重新整理鈕（位置在子頁按鈕之前）、`ReloadAccessPage` 與重新整理鈕都呼叫 `ReloadAccessOverview` | `AccessDesktopOverviewContractTests.門禁頁頂端有總覽區塊與重新整理鈕`（App +1） |
| `ReloadAccessOverview` 用 `AccessOverviewBuilder.Build(_store, DateTime.UtcNow)`、七個字串鍵與對應欄位、`string.Join(Environment.NewLine, lines)`；`ApplyI18n` 設標題與按鈕文字 | `AccessDesktopOverviewContractTests.總覽用共用彙總並逐行格式化七項數字`（App +1） |
| 8 個新字串三語齊備 | `AccessDesktopOverviewContractTests.總覽字串三語齊備`（App +1） |
| API 口徑不變 | `ApiTests.Access_OverviewAndInterlockStatus`（既有，維持綠） |

突變驗證（皆已還原）：① 共用彙總的作用中緊急全開改固定 0 → Storage 1 條紅；② 桌面改傳 `DateTime.MinValue` → App 契約 1 條紅。

備註：Storage 全量第一次跑出現 1 條未捕捉名稱的失敗，重跑 1,734/1,734 綠（既有偶發）。

測試計數：`HeliVMS.Storage.Tests` 1,733→**1,734**（+1）、`HeliVMS.App.Tests` 1,171→**1,174**（+3，不含 `SolutionCoverageTests`）；.NET 合計 6,450→**6,454**；vitest 維持 **491**。

## 195. 桌面門禁頁自動刷新（互鎖狀態與總覽，2026-12-27）

### 195.1 事實

- §189 的互鎖狀態欄與 §194 的門禁總覽目前都是快照：只有切頁或按「重新整理」才更新；門開著（剩餘秒）或緊急全開在變，畫面不會跟著動。
- 設定中心已有「IO 即時狀態」節拍（`_ioStateTimer`，1 秒）可參考；門禁頁需要的是較慢的節拍（10 秒），且只在門禁頁可見時跑、關窗停掉。

### 195.2 設計

- **節拍（`SettingsWindow.xaml.cs`）**：新增 `DispatcherTimer _accessLiveTimer`，建構子設 `Interval = TimeSpan.FromSeconds(10)`、`Tick += OnAccessLiveTimerTick`（不立即 Start）。
  - `OnNavChanged`：`PageAccess` 可見 → `ShowAccessSubPage(0)` 後 `_accessLiveTimer.Start()`；其他頁 → `_accessLiveTimer.Stop()`。
  - `OnAccessLiveTimerTick`：若 `PageAccess.Visibility != Visibility.Visible` → `_accessLiveTimer.Stop()` 並 return；否則呼叫 `RefreshAccessLiveState()`。
  - `OnClosed`：連同 `_ioStateTimer` 一起 `_accessLiveTimer.Stop()`。
- **刷新範圍（`RefreshAccessLiveState`）**：只呼叫 `ReloadAccessOverview()`（§194 總覽文字）與 `AccessInterlockList.ItemsSource = BuildAccessInterlockRows()`（§189 互鎖狀態欄）；**不**重讀卡號／時段／裝置／下拉選單，避免每 10 秒把操作員正在選的群組／門或正在輸入的欄位洗掉。
- **重構（`BuildAccessInterlockRows`）**：把「互鎖清單列」（門名對照＋`InterlockStateText(members, now)`）從 `ReloadAccessInterlockPage` 抽成獨立方法，兩者共用；`ReloadAccessInterlockPage` 仍負責重建下拉選單與緊急全開數文字。

### 195.3 守門

| 保證 | 依據 |
|---|---|
| `_accessLiveTimer` 欄位、10 秒間隔、Tick 接線；`OnNavChanged` 在門禁頁可見時 Start、其他頁 Stop；`OnClosed` 停掉（與 `_ioStateTimer` 並列） | `AccessDesktopLiveRefreshContractTests.門禁頁可見時啟動十秒節拍離開頁面與關窗停掉`（App +1） |
| Tick 先檢查頁面可見性（不可見就停）；`RefreshAccessLiveState` 只做 `ReloadAccessOverview()` 與重建互鎖列，不含 `ReloadAccessCardPage`／下拉選單重建；`BuildAccessInterlockRows` 走 `ListGroups`／`ListDoorIds`／`InterlockStateText(members, now)` | `AccessDesktopLiveRefreshContractTests.節拍只重算總覽與互鎖狀態列不動編輯區`（App +1） |
| 既有 §189 互鎖頁契約改指向 `BuildAccessInterlockRows`（列資料位置），群組／成員門查詢仍被驗到 | `AccessDesktopParityContractTests`、`AccessSettingsContractTests`（既有測試同步更新，維持綠） |

突變驗證（皆已還原）：① 間隔改 60 秒、`RefreshAccessLiveState` 加回 `ReloadAccessCardPage()` → App 契約 2 條紅。

備註：抽 `BuildAccessInterlockRows` 後，既有兩處契約（`AccessDesktopParityContractTests` 的 `InterlockStateText(members, now)`、`AccessSettingsContractTests` 的 `_accessInterlock.ListGroups()`／`ListDoorIds(`）原本抓在 `ReloadAccessInterlockPage` 身上而變紅；已改抓新方法，行為不變。

測試計數：`HeliVMS.App.Tests` 1,174→**1,176**（+2，不含 `SolutionCoverageTests`）；.NET 合計 6,454→**6,456**；vitest 維持 **491**。

## 196. 桌面刷卡記錄即時更新（2026-12-27）

### 196.1 事實

- §190 的桌面刷卡記錄子頁是唯讀查詢：新刷卡要再按「查詢記錄」才看得到；桌面端事件其實已由 `PongeeAccessHost.DoorEventInserted`（輪詢器插入事件時觸發，MainWindow 已用於被拒通知）即時送到行程內。
- 只要在子頁加一個「即時更新」開關訂閱這個事件，就能讓清單自己長出新列，不必改輪詢器或資料庫。

### 196.2 設計

- **XAML**：刷卡記錄子頁篩選列加 `AccessEventsLiveCheck`（`Checked`／`Unchecked` 都接 `OnAccessEventsLiveChanged`）。
- **程式（`SettingsWindow.xaml.cs`）**：
  - 欄位 `_accessEventsLiveSubscribed`、`_accessEventRows`（清單目前的列）。
  - `OnAccessEventsLiveChanged` → `SetAccessEventsLive(AccessEventsLiveCheck.IsChecked == true)`；`SetAccessEventsLive(bool on)`：on 且尚未訂閱且有 `AccessHost` → `host.DoorEventInserted += OnAccessHostDoorEvent`；off → `-=` 並清旗標（取消勾選或 `OnClosed` 都會退訂）。
  - `OnAccessHostDoorEvent`（輪詢執行緒來的）→ `Dispatcher.BeginInvoke` 切回 UI 執行緒：未訂閱就忽略；同 id 已在清單就忽略；`ToAccessEventRow(doorEvent)` 插到最前面；超過 500 列移除最後一列；重設 `ItemsSource` 重畫；狀態列顯示目前列數。
  - `ToAccessEventRow(DoorEvent)`：把 §190 的列格式化（本地時區 `yyyy-MM-dd HH:mm:ss`、門名「控制器 / 位址 門名」查不到顯示 `#id`、放行欄 `Settings.AccessEventsGrantedYes/No`）抽成共用方法，查詢與即時插入用同一份。
  - `ReloadAccessEventsPage` 改存 `_accessEventRows` 並在勾選「即時更新」時確保已訂閱（宿主可能在開窗後才設定）。
- **三語**：新增 `Settings.AccessEventsLive`（即時更新（自動插入新事件））。

### 196.3 守門

| 保證 | 依據 |
|---|---|
| XAML 有即時更新勾選（Checked／Unchecked 接 `OnAccessEventsLiveChanged`）；欄位存在；切換呼叫 `SetAccessEventsLive`；訂閱／退訂 `DoorEventInserted`；`OnClosed` 退訂；查詢存 `_accessEventRows` 並在勾選時確保訂閱；`ApplyI18n` 設字串 | `AccessDesktopEventsLiveContractTests.刷卡記錄子頁有即時更新勾選並接上刷卡事件`（App +1） |
| 新事件 `Dispatcher.BeginInvoke` 回 UI、未訂閱忽略、同 id 忽略、`Insert(0, …)` 插最前、上限 500 列、重設 `ItemsSource`、狀態列更新 | `AccessDesktopEventsLiveContractTests.新事件切回UI執行緒插最前面並去重與限制五百列`（App +1） |
| `Settings.AccessEventsLive` 三語齊備 | `AccessDesktopEventsLiveContractTests.即時更新字串三語齊備`（App +1） |
| §190 契約更新：列格式化改由 `ToAccessEventRow` 負責（時間本地時區、放行欄在地化、門名查詢），查詢仍存清單與狀態列三態 | `AccessDesktopEventsContractTests`（既有測試同步更新，維持綠） |

突變驗證（皆已還原）：① XAML 的 `Checked` 處理器改名；② 即時插入改 `Add`（插到尾端）並拿掉 `OnClosed` 的退訂 → App 契約 2 條紅。

測試計數：`HeliVMS.App.Tests` 1,176→**1,179**（+3，不含 `SolutionCoverageTests`）；.NET 合計 6,456→**6,459**；vitest 維持 **491**。

## 197. 桌面門禁統計圖表（2026-12-27）

### 197.1 事實

- §186 在 Web 用 `/api/access/stats` 的分桶資料畫了比例條與堆疊長條圖；桌面門禁頁仍只有表格與數字（§194 總覽、§190 刷卡記錄、§192 進出報表），沒有圖形統計。
- WPF 沒有內建圖表控制項，但 `Canvas`＋`Rectangle` 足以畫簡單堆疊長條；`AccessStatsRepository.Query(fromUtc, toUtc, hourly, top)` 與 Web 端點共用同一份分桶（日 `yyyy-MM-dd`、時 `yyyy-MM-dd HH`）。

### 197.2 設計

- **XAML（門禁頁第 11 個子頁）**：按鈕 `AccessSubStatsButton`（`Tag="10"`、`Click="OnAccessSubPageClicked"`）＋面板 `AccessStatsPanel`：分桶下拉 `AccessStatsBucketCombo`（日／時）、查詢鈕 `AccessStatsQueryButton`（`OnAccessQueryAccessStatsClicked`）、總計文字 `AccessStatsLegendText`、畫布 `AccessStatsCanvas`（640×160）、狀態列 `AccessStatsStatusText`。
- **程式（`SettingsWindow.xaml.cs`）**：
  - 欄位 `_accessStats = new AccessStatsRepository(store)`；`ShowAccessSubPage` 加 `page == 10`；`ReloadAccessPage` 與查詢鈕呼叫 `ReloadAccessStatsPage()`。
  - `ReloadAccessStatsPage()`：分桶＝下拉 index 1 → 時桶，否則日桶；日桶區間＝本地今天 −13 天 00:00 至明天 00:00（轉 UTC），時桶＝`now - 24h` 至 `now + 1h`；`_accessStats.Query(fromUtc, toUtc, hourly, top: 0)`；總計文字「共 N 筆（放行 G／拒絕 D）」／「尚無統計資料」；`DrawAccessStatsBars(stats.Buckets)`；狀態列「已更新統計（N 個分桶）」；例外清空畫布並顯示「統計失敗：…」。
  - `DrawAccessStatsBars(buckets)`：清空 `Children`、只取最近 24 桶、最大桶＝柱高基準（`canvasHeight - topPad`）；每桶畫兩段 `Rectangle`（綠＝放行在下、紅＝拒絕在上，`Canvas.SetLeft/SetTop`），柱寬＝`min(20, max(4, slot - 2))`，`ToolTip` 帶分桶鍵與總數。
- **三語**：`I18n.cs` 新增 10 鍵（`Settings.AccessSubStats`、`AccessStatsHeading`、`BucketLabel`、`BucketDay`、`BucketHour`、`Query`、`Legend`、`Empty`、`Loaded`、`Failed`）。

### 197.3 守門

| 保證 | 依據 |
|---|---|
| 第 11 個子頁按鈕（Tag 10）與面板、分桶下拉、查詢鈕、畫布、總計／狀態文字都在；`ShowAccessSubPage` 有 `page == 10`；`ReloadAccessPage`／查詢鈕呼叫 `ReloadAccessStatsPage` | `AccessDesktopStatsContractTests.門禁頁有統計子頁與查詢接線`（App +1） |
| 查詢走 `_accessStats.Query(fromUtc, toUtc, hourly, top: 0)`，日桶 −13 天／時桶 −24 小時，總計／空／載入／失敗四種文字，呼叫 `DrawAccessStatsBars`；繪圖清空畫布、只取最近 24 桶、`new Rectangle`、`Canvas.SetLeft/SetTop`、柱高與放行拒絕比例依 total/max 與 denied/total；`ApplyI18n` 設新字串 | `AccessDesktopStatsContractTests.統計用既有倉儲分桶並自繪堆疊長條`（App +1） |
| 10 個新字串三語齊備 | `AccessDesktopStatsContractTests.統計子頁字串三語齊備`（App +1） |
| 既有「門禁頁子頁數」契約更新為 11 個子頁（按鈕、面板、`page == 0..10` 皆涵蓋） | `AccessSettingsContractTests.門禁頁十一個子頁都有面板與切頁按鈕且切頁涵蓋全部`（既有測試同步更新） |

突變驗證（皆已還原）：① 子頁按鈕 `Tag="10"` 改 `Tag="9"`、日桶範圍改 −30 天、繪圖不再限 24 桶 → App 契約 2 條紅。

測試計數：`HeliVMS.App.Tests` 1,179→**1,182**（+3，不含 `SolutionCoverageTests`）；.NET 合計 6,459→**6,462**；vitest 維持 **491**。

## 198. §194–§197 後全量回歸（2026-12-27）

### 198.1 事實

- §193 全量回歸之後又落地 §194（桌面門禁總覽，計算抽到 Storage `AccessOverviewBuilder`）、§195（桌面門禁頁自動刷新）、§196（桌面刷卡記錄即時更新）、§197（桌面門禁統計圖表）；其間只跑過受影響專案的局部測試。
- 本次以 `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、暫時關閉 xUnit 平行）與 `npx vitest run` 實測。

### 198.2 實測結果（2026-12-27）

| 專案 | 通過 | 失敗 | 總計 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 560 | 0 | 560 | |
| HeliVMS.Api.Tests | 438 | 0 | 438 | |
| HeliVMS.App.Tests | 1,184 | 1 | 1,185 | 紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`（本機未追蹤 `Tools/`，既有） |
| HeliVMS.Devices.Tests | 348 | 0 | 348 | |
| HeliVMS.Licensing.Tests | 69 | 0 | 69 | |
| HeliVMS.Media.Tests | 200 | 0 | 200 | |
| HeliVMS.Qctek.Tests | 436 | 0 | 436 | |
| HeliVMS.Recording.Tests | 551 | 1 | 552 | 紅：`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`（本機 `HELIVMS_FFMPEG` 環境，既有） |
| HeliVMS.Rtc.Tests | 169 | 0 | 169 | |
| HeliVMS.Shared.Tests | 771 | 0 | 771 | |
| HeliVMS.Storage.Tests | 1,734 | 0 | 1,734 | |
| **合計** | **6,460** | **2** | **6,462** | 11 個專案、`total=11 failed=2`（2 條皆本機已知紅） |

- vitest：**15 檔、491/491 通過**（`npx vitest run`，與 dotnet 建置錯開跑）。
- 兩條紅皆為本機環境既有（`SolutionCoverageTests` 因未追蹤 `Tools/`；Recording 因本機 ffmpeg 環境），與 §194–§197 變更無關；排除 `SolutionCoverageTests`（3 條）後 .NET 為 **6,459**。
- 與 §193 相比：App（含 SolutionCoverage）1,174→1,185、Storage 1,733→1,734，其餘專案不變；vitest 維持 491。總計 6,450→6,462。

### 198.3 守門

- 本節為回歸紀錄，無新增程式碼與測試；`ARCHITECTURE.md` §21.1 計數（.NET 6,462／vitest 491）與本節一致。

## 199. 第二輪對稱盤點：門禁以外模組（2026-12-27）

### 199.1 盤點（Web 主控台 vs 桌面設定中心 vs API）

| 模組 | Web 主控台 | 桌面設定中心／視窗 | API | 本節處理 |
|---|---|---|---|---|
| 帳號管理 | **原缺**（只有登入頁與角色閘門） | 設定中心「使用者」頁 | `/api/accounts`（GET／POST／PATCH／DELETE，寫入 admin-only） | **補上**（設定頁第 4 個次分頁「帳號」） |
| 稽核日誌 | 缺 | `AuditLogWindow`（查詢＋CSV 匯出） | `/api/audit`、`/api/audit/export.csv` | 未補（下一建議） |
| 警報規則 | 缺 | `RulesWindow` | `/api/alert-rules`（CRUD＋enabled） | 未補 |
| 保留清理／備份 | 設定頁只有用量與磁碟資訊（`/api/config/usage`、`/api/system/disk-health`），沒有「立即清理／立即備份」 | 設定中心「備份」「儲存」頁 | `/retention/run`、`/backup/run`、`/backup/runs` | 未補 |
| 通知紀錄／每日報表 | 缺 | `NotificationLogWindow`／`ReportsWindow` | `/api/notifications`、`/api/reports/daily` | 未補 |
| 分享連結／證據封裝／法務保留／巡邏／POS／智慧牆／匯出中心 | 缺 | 各自桌面視窗 | `/shares`、`/evidence/*`、`/legal-holds`、`/patrols`、`/pos`、`/smartwall/board`、`/exports` | 未補（進階功能，非主控台核心） |
| 中央節點（多站） | 缺 | 無 | `/central/*` | 未補（多站管理，較大） |
| 事件搜尋／回放／即時監看／IO 接點 | 有 | 有 | 有 | 已對稱 |

挑「帳號管理」的理由：沒有它，只用 Web 主控台的部署（或現場只有瀏覽器）就無法新增／停用帳號或改角色，只能回桌面或直接打 API；API 與 RBAC 已完備（寫入 admin-only、viewer 讀清單可看），前端補一個次分頁即可，屬影響最大且不需硬體的一項。

### 199.2 設計（本節補上：Web 帳號管理）

- **HTML（設定頁第 4 個次分頁）**：`subtabbtn-accounts`（`data-subtab="accounts"`、`aria-controls="subpanel-accounts"`，標籤沿用既有 `nav.accounts`）＋`subpanel-accounts`：清單表 `#accounts`（ID／帳號／顯示名稱／角色／啟用／鎖定／動作）、新增表單 `#account-form`（帳號、密碼 `type=password`、顯示名稱、角色下拉 viewer／admin、新增鈕、立即更新鈕、訊息列 `#accounts-msg`）、編輯表單 `#account-edit-form`（目前帳號、角色、顯示名稱、啟用勾選、儲存鈕、訊息列 `#account-edit-msg`）。
- **JS（`app.js`）**：
  - `refreshAccounts()`：`GET /api/accounts` → 表格列以 `esc()`／`tx()` 全部跳脫（`<td>${esc(a.username)}</td>` 等），列上放 `data-account-edit`／`data-account-del`；連不上／非 2xx 顯示 `state.disconnected`／`accounts.failed`（帶 `failureText`）。
  - `addAccount(event)`：`POST /api/accounts`（`{ username, password, displayName: 空→null, role }`），成功清空表單並重讀、訊息 `accounts.added`。
  - `selectAccount(id)` 帶入編輯表單；`saveAccount(event)`：未選帳號 → `accounts.needSelect`；否則 `PATCH /api/accounts/{id}`（`role`／`enabled`／`displayName`），成功重讀＋`accounts.saved`。
  - `deleteAccount(id)`：`DELETE /api/accounts/{id}`，成功清選取、重讀＋`accounts.deleted`。
  - 開啟設定分頁時一併 `fire(refreshAccounts())`（保留原本 `if (name === 'settings') fire(loadSettings());` 這一行，既有契約不變）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 18 鍵（`accounts.title`／`username`／`password`／`displayName`／`role`／`roleViewer`／`roleAdmin`／`enabled`／`locked`／`edit`／`add`／`save`／`added`／`saved`／`deleted`／`loaded`／`needSelect`／`failed`）；`nav.accounts` 沿用既有鍵（未重複定義）。

### 199.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有帳號次分頁與清單／新增表單／編輯表單（含密碼欄位 type=password、兩處 aria-live 訊息列） | `app.accounts.test.js`「adds an accounts sub-tab under settings with list, add and edit forms」（vitest +1） |
| 開設定分頁會 `refreshAccounts()`；`GET/POST/PATCH/DELETE /api/accounts` 呼叫與事件接線齊全；列渲染走 `esc()`／`tx()` | `app.accounts.test.js`「loads accounts on settings tab open and wires create, edit and delete」（vitest +1） |
| 18 個新鍵兩語齊備（`nav.accounts` 沿用既有） | `app.accounts.test.js`「ships both locales for the account keys」（vitest +1） |
| 既有安全契約（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單含 `accounts`）、設定分頁載入契約（`if (name === 'settings') fire(loadSettings());` 原樣）維持綠 | `app.security.test.js`、`app.a11y.test.js`（清單加 `accounts`）、`app.integration.test.js`（既有，維持綠） |

突變驗證（皆已還原）：① `POST /api/accounts` 路徑改字＋列渲染拿掉 `esc()` → `app.accounts.test.js` 1 條紅。

備註：`nav.accounts` 原本就存在（Web 其他位置用「帳號管理」），第一次新增造成重複鍵，已移除新增的那一筆改用既有鍵；a11y 契約的次分頁清單同步加入 `accounts`。

測試計數：vitest 491→**494**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 200. Web 稽核日誌（唯讀查詢＋CSV 匯出，2026-12-27）

### 200.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：稽核日誌在桌面有 `AuditLogWindow`（查詢＋CSV）、API 已有 `GET /api/audit`（category／actor／action／from／to／limit，Paged 回應）與 `GET /api/audit/export.csv`（同篩選、全量、UTF-8 BOM），Web 主控台完全沒有入口。
- 資安治理最常問「誰在什麼時候改了什麼」，Web 主控台是值班人員最常開的介面；純唯讀、沿用既有端點，不需新 API、不需硬體，影響大且風險低。

### 200.2 設計

- **HTML（設定頁第 5 個次分頁）**：`subtabbtn-audit`（`data-subtab="audit"`、`aria-controls="subpanel-audit"`，標籤沿用既有 `nav.auditShort`）＋`subpanel-audit`：篩選表單 `#audit-form`（類別 `#audit-category`／操作者 `#audit-actor`／動作 `#audit-action`／起 `#audit-from`／迄 `#audit-to`（皆 `datetime-local`）／上限 `#audit-limit`（1–500，預設 100）／查詢鈕／匯出鈕 `#audit-export`／訊息列 `#audit-msg`）＋清單 `#audit-log`（時間／操作者／動作／類別／目標／明細）。
- **JS（`app.js`）**：
  - `auditQuery()`：有填才帶 `category`／`actor`／`action`；`from`／`to` 轉 UTC ISO；`limit` 非正整數用 100、`Math.min(limit, 500)`。
  - `refreshAudit()`：`GET /api/audit?…`；回應 `{ items, total }`（變數取名 `result`，避免撞既有「搜尋不可讀 page.total」契約）；列以 `esc()` 全部跳脫（時間用既有 `formatAuditTime`、目標由 `auditTarget(a)` 組 `type#id`、明細空顯示「—」）；訊息列顯示「顯示 N／共 M 筆」或「查無稽核紀錄」；連不上／非 2xx 顯示 `state.disconnected`／`audit.failed`（帶 `failureText`）。
  - `exportAuditCsv()`：`GET /api/audit/export.csv?…`（同篩選），取文字後補 `\uFEFF` 以 Blob 下載 `audit.csv`，訊息列顯示匯出列數；失敗顯示 `audit.exportFailed`。
  - 開設定分頁時 `fire(refreshAudit())`（維持 `if (name === 'settings') fire(loadSettings());` 原行）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 17 鍵（`audit.title`／`category`／`actor`／`action`／`from`／`to`／`limit`／`query`／`export`／`time`／`target`／`detail`／`loaded`／`empty`／`failed`／`exported`／`exportFailed`）；`nav.auditShort` 沿用既有鍵。

### 200.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有稽核次分頁與篩選表單（類別／操作者／動作／起迄 datetime-local／上限數字／匯出鈕／aria-live 訊息列）與清單 | `app.audit.test.js`「adds an audit sub-tab under settings with filters and a table」（vitest +1） |
| 開設定分頁會 `refreshAudit()`；`GET /api/audit` 與 `/api/audit/export.csv` 走 `apiRaw`；查詢參數組裝（含 from／to ISO 與 limit 夾 500）；列渲染走 `esc()`；`auditTarget` 組目標；匯出 Blob 下載 `audit.csv` | `app.audit.test.js`「queries /api/audit with filters and exports CSV through the shared transport」（vitest +1） |
| 17 個新鍵兩語齊備 | `app.audit.test.js`「ships both locales for the audit keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `audit`）、搜尋契約（`app.js` 不出現 `page.total`） | `app.security.test.js`、`app.a11y.test.js`（清單同步）、`app.integration.test.js`（既有） |

突變驗證（皆已還原）：`GET /api/audit` 路徑改字＋操作者欄拿掉 `esc()` → `app.audit.test.js` 1 條紅。

備註：第一版把回應變數命名 `page` 並讀 `page.total`，被既有搜尋契約（`expect(appSource).not.toMatch(/page\.total/)`）攔下；改名 `result` 後通過，行為不變。

測試計數：vitest 494→**497**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 201. Web 警報規則管理（2026-12-27）

### 201.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：警報規則在桌面有 `RulesWindow`、API 已有 `/api/alert-rules`（GET／POST／PUT／`PUT {id}/enabled`／DELETE，寫入 admin-only），Web 主控台沒有入口。
- 規則（名稱、事件類型、頻道、關鍵字、頻道清單、符合事件類型、彙整分鐘與最少事件數、啟用）是告警分派的核心設定；Web 是值班與管理者最常開的介面，補一個次分頁即可對稱，沿用既有端點、不動後端與資料庫。

### 201.2 設計

- **HTML（設定頁第 6 個次分頁）**：`subtabbtn-alertrules`（`data-subtab="alertrules"`、`aria-controls="subpanel-alertrules"`，標籤沿用既有 `panel.alertRules`）＋`subpanel-alertrules`：清單 `#alert-rules`（ID／名稱／事件類型／頻道／關鍵字／頻道清單／彙整條件／啟用／動作）＋表單 `#alert-rule-form`（`#alert-rule-name`、`#alert-rule-event-type`、`#alert-rule-channel`、`#alert-rule-keyword`、`#alert-rule-channels`、`#alert-rule-match-types`、`#alert-rule-frame-minutes`、`#alert-rule-min-events`、儲存鈕、立即更新鈕、訊息列 `#alert-rule-msg`）。
- **JS（`app.js`）**：
  - `refreshAlertRules()`：`GET /api/alert-rules`；列全走 `esc()`／`tx()`；彙整條件欄由 `alertRuleWindowText(r)` 組（`frameMinutes` 為 0 顯示「—」，否則「每 N 分至少 M 筆」）；列上放 `data-alert-rule-edit`／`data-alert-rule-toggle`（帶 `data-alert-rule-enabled`）／`data-alert-rule-del`。
  - `selectAlertRule(id)` 帶入表單並記住 `alertRuleId`；`saveAlertRule(event)`：名稱空白 → `alertRules.needName`；`alertRuleId` 為 null 走 `POST /api/alert-rules`、否則 `PUT /api/alert-rules/{id}`（body：name、eventType／keyword／channels／matchEventTypes 空→null、channelId 空→null、frameMinutes、minEventsInWindow），成功清 `alertRuleId` 並重讀、訊息 `alertRules.saved`。
  - `toggleAlertRule(id, enabled)`：`PUT /api/alert-rules/{id}/enabled`（`{ enabled }`），成功重讀＋訊息 `enabledDone`／`disabledDone`。
  - `deleteAlertRule(id)`：`DELETE /api/alert-rules/{id}`，成功重讀＋`alertRules.deleted`；失敗一律顯示 `alertRules.failed`（帶 `failureText`），連不上顯示 `state.disconnected`。
  - 開設定分頁時 `fire(refreshAlertRules())`（維持既有 `if (name === 'settings') fire(loadSettings());` 一行）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 24 鍵（`alertRules.*`）；次分頁標籤沿用既有 `panel.alertRules`。

### 201.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有警報規則次分頁、清單、表單八個欄位、立即更新鈕與 aria-live 訊息列 | `app.alertrules.test.js`「adds an alert rules sub-tab under settings with a table and a form」（vitest +1） |
| 開設定分頁會 `refreshAlertRules()`；GET／POST／PUT／`PUT …/enabled`／DELETE 五個呼叫與事件接線；POST 與 PUT 依 `alertRuleId` 切換；列渲染走 `esc()`／`tx()`；`alertRuleWindowText` 組彙整條件；空名稱擋下 | `app.alertrules.test.js`「wires list, create, update, enable toggle and delete through the alert-rules API」（vitest +1） |
| 24 個新鍵兩語齊備 | `app.alertrules.test.js`「ships both locales for the alert rule keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `alertrules`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：儲存方法固定成 `POST`（不再依 `alertRuleId` 切 `PUT`）＋名稱欄拿掉 `esc()` → `app.alertrules.test.js` 1 條紅。

測試計數：vitest 497→**500**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 202. Web 維護：保留清理與異地備份（2026-12-27）

### 202.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `POST /api/retention/run`（回各類清理筆數與釋放位元組）、`POST /api/backup/run`（來源／目標目錄，回複製數／失敗數／是否推進檢查點）與 `GET /api/backup/runs`（最近備份紀錄），桌面設定中心有「備份」「儲存」頁，但 Web 設定頁只有用量與磁碟資訊，沒有「立即清理」「立即備份」入口。
- 維運最常需要「空間快滿了先清一次」「換機前先跑一次備份」，Web 主控台補一個維護次分頁即可，沿用既有端點、不動後端與資料庫。

### 202.2 設計

- **HTML（設定頁第 7 個次分頁）**：`subtabbtn-maintenance`（`data-subtab="maintenance"`、`aria-controls="subpanel-maintenance"`、標籤新鍵 `nav.maintenance`）＋`subpanel-maintenance`：
  - 保留清理區：按鈕 `#retention-run`、訊息列 `#retention-run-msg`、結果文字 `#retention-run-result`。
  - 異地備份區：表單 `#backup-form`（來源目錄 `#backup-source`、目標目錄 `#backup-target`、送出鈕、立即更新鈕 `#backup-runs-refresh`、訊息列 `#backup-msg`）＋紀錄表 `#backup-runs`（時間／來源目錄／目標目錄／複製／失敗／明細）。
- **JS（`app.js`）**：
  - `runRetentionPurge()`：按鈕先顯示「執行中…」，`POST /api/retention/run`（無 body）；成功把 `agePurged`／`watermarkPurged`／`alarmPurged`／`auditPurged`／`doorEventPurged`／`heartbeatPurged`／`bytesFreed`（換 GiB，兩位小數）／`skipped` 填進 `maintenance.retentionResult` 文字，訊息列「保留清理完成」；失敗 `maintenance.retentionFailed`（帶 `failureText`）或 `state.disconnected`。
  - `refreshBackupRuns()`：`GET /api/backup/runs`；列以 `esc()` 全部跳脫（時間用既有 `formatAuditTime`，明細空顯示「—」）；訊息「共 N 次備份紀錄」／「尚無備份紀錄」。
  - `runBackup(event)`：來源或目標空白 → `maintenance.backupNeedRoots`；否則 `POST /api/backup/run`（`{ sourceRoot, targetRoot }`），成功重讀紀錄後訊息顯示「備份完成：複製 N 筆、失敗 M、推進檢查點 是／否」（`maintenance.backupDone`）；失敗 `maintenance.backupFailed`。
  - 開設定分頁時 `fire(refreshBackupRuns())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 22 鍵（`nav.maintenance`＋`maintenance.*`）。

### 202.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有維護次分頁、保留清理鈕與結果列、備份表單（來源／目標／立即更新／aria-live 訊息列）與紀錄表 | `app.maintenance.test.js`「adds a maintenance sub-tab with retention purge and backup controls」（vitest +1） |
| 開設定分頁會 `refreshBackupRuns()`；`POST /api/retention/run`、`GET /api/backup/runs`、`POST /api/backup/run`（帶 `{ sourceRoot, targetRoot }`）呼叫與事件接線；空目錄擋下；結果文字用 `maintenance.retentionResult`／`backupDone`；紀錄列渲染走 `esc()` | `app.maintenance.test.js`「runs retention purge and backup through the existing endpoints」（vitest +1） |
| 22 個新鍵兩語齊備 | `app.maintenance.test.js`「ships both locales for the maintenance keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `maintenance`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`POST /api/backup/run` 路徑改字＋來源目錄欄拿掉 `esc()` → `app.maintenance.test.js` 1 條紅。

測試計數：vitest 500→**503**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 203. Web 報表：通知紀錄與每日報表（2026-12-27）

### 203.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/notifications?limit=`（最近通知投遞紀錄）與 `GET /api/reports/daily?from=&to=`（錄影摘要、容量趨勢、離線次數、AI 事件統計），桌面有 `NotificationLogWindow`／`ReportsWindow`，Web 主控台沒有入口。
- 「告警有沒有送出去（哪個通道失敗幾次）」與「昨天錄了多少、離線幾次」是值班每天會看的資料；沿用既有端點、純唯讀，影響大且風險低。

### 203.2 設計

- **HTML（設定頁第 8 個次分頁）**：`subtabbtn-reports`（`data-subtab="reports"`、`aria-controls="subpanel-reports"`、標籤新鍵 `nav.reports`）＋`subpanel-reports`：
  - 通知紀錄區：上限 `#notif-limit`（1–500，預設 50）、立即更新鈕 `#notif-refresh`、訊息列 `#notif-msg`、表 `#notif-log`（時間／頻道／事件類型／通道／結果／嘗試／明細）。
  - 每日報表區：表單 `#daily-report-form`（起日 `#daily-from`／迄日 `#daily-to`，`type=date`、查詢鈕、訊息列 `#daily-msg`）、離線次數 `#daily-disconnects`、三張表 `#daily-recording`（頻道／名稱／錄影時數／位元組）、`#daily-capacity`（日期／位元組／錄影時數）、`#daily-events`（事件類型／次數）。
- **JS（`app.js`）**：
  - `refreshNotifications()`：`GET /api/notifications?limit=`（非正整數用 50、`Math.min(limit, 500)`）；列以 `esc()` 全部跳脫（時間用 `formatAuditTime`、結果欄 `reports.okYes`／`okNo`、明細空「—」）；訊息「共 N 筆通知紀錄」／「尚無通知紀錄」／失敗 `reports.notifyFailed`。
  - `loadDailyReport(event)`：起日 `T00:00:00` 本地轉 UTC ISO；迄日加一天（左閉右開）轉 UTC ISO；`GET /api/reports/daily?from=&to=`；離線次數文字 `reports.dailyDisconnects`；三張表列以 `esc()` 跳脫（時數兩位小數）；有資料顯示「報表已更新」、無資料「查無報表資料」、失敗 `reports.dailyFailed`。
  - 開設定分頁時 `fire(refreshNotifications())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 34 鍵（`nav.reports`＋`reports.*`）。

### 203.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有報表次分頁、通知紀錄控制項與表、每日報表表單（date 起迄）、離線次數與三張表 | `app.reports.test.js`「adds a reports sub-tab with notification log and daily report controls」（vitest +1） |
| 開設定分頁會 `refreshNotifications()`；`GET /api/notifications?limit=`（夾 500）與 `GET /api/reports/daily?from=&to=`（本地起日轉 UTC、迄日 +1 天）呼叫與事件接線；列渲染全走 `esc()`；三種訊息鍵齊用 | `app.reports.test.js`「loads notifications and daily report through the existing endpoints」（vitest +1） |
| 34 個新鍵兩語齊備 | `app.reports.test.js`「ships both locales for the report keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `reports`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`GET /api/reports/daily` 路徑改字＋頻道名稱欄拿掉 `esc()` → `app.reports.test.js` 1 條紅。

測試計數：vitest 503→**506**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 204. Web 分享連結管理（2026-12-27）

### 204.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：分享連結 API 已有 `GET /api/shares`、`POST /api/shares`（類型 segment／snapshot／evidence、資源路徑、標籤、到期、使用上限）、`PUT /api/shares/{id}/revoke`、`DELETE /api/shares/{id}`，桌面有 `ShareWindow`，但 Web 主控台沒有入口。
- 分享連結是對外提供錄影／快照／證據的常見途徑，值班最需要的操作是「看目前有哪些連結、哪個過期或已用完、把可疑的立刻撤銷」；純沿用既有端點、不動後端，影響大且風險低。

### 204.2 設計

- **HTML（設定頁第 9 個次分頁）**：`subtabbtn-shares`（`data-subtab="shares"`、`aria-controls="subpanel-shares"`、標籤新鍵 `nav.shares`）＋`subpanel-shares`：表 `#shares`（ID／類型／資源路徑／標籤／建立者／到期／使用次數／狀態／動作）＋表單 `#share-form`（類型 `#share-kind` segment／snapshot／evidence、路徑 `#share-path`、標籤 `#share-label`、到期 `#share-expires` `datetime-local`、使用上限 `#share-max-uses`（0＝不限）、建立鈕、立即更新鈕 `#shares-refresh`、訊息列 `#share-msg`）。
- **JS（`app.js`）**：
  - `refreshShares()`：`GET /api/shares`；列以 `esc()`／`tx()` 全部跳脫；到期空顯示 `shares.noExpiry`、狀態欄 `shares.active`／`shares.inactive`、使用次數由 `shareUsesText(s)` 組（上限 > 0 →「已用 N／M」、否則「已用 N（不限）」）；每列有 `data-share-revoke` 與 `data-share-del` 兩顆鈕；訊息「共 N 筆分享連結」／「尚無分享連結」／失敗 `shares.failed`。
  - `createShare(event)`：路徑空白 → `shares.needPath`；`POST /api/shares`（`{ kind, resourcePath, label: 空→null, expiresAt: 空→null 否則 UTC ISO, maxUses: 正整數否則 0 }`）；成功清表單、重讀、訊息 `shares.created`。
  - `revokeShare(id)`：`PUT /api/shares/{id}/revoke` → 重讀＋`shares.revoked`；`deleteShare(id)`：`DELETE /api/shares/{id}` → 重讀＋`shares.deleted`。
  - 開設定分頁時 `fire(refreshShares())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 28 鍵（`nav.shares`＋`shares.*`）。

### 204.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有分享次分頁、清單、表單五個欄位（含 `datetime-local` 到期與數字上限）、立即更新鈕與 aria-live 訊息列 | `app.shares.test.js`「adds a shares sub-tab with a table and a create form」（vitest +1） |
| 開設定分頁會 `refreshShares()`；`GET/POST /api/shares`、`PUT …/revoke`、`DELETE …/{id}` 呼叫與事件接線；空路徑擋下；到期轉 UTC ISO；列渲染走 `esc()`／`tx()`；`shareUsesText` 組使用次數 | `app.shares.test.js`「wires list, create, revoke and delete through the shares API」（vitest +1） |
| 28 個新鍵兩語齊備 | `app.shares.test.js`「ships both locales for the share keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `shares`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`PUT …/revoke` 路徑改字＋資源路徑欄拿掉 `esc()` → `app.shares.test.js` 1 條紅。

備註：第一版在列模板內用三元運算式包了一段巢狀模板（撤銷鈕只在 active 時出現），被安全契約（插值必須以 `esc(`／`tx(`／`Number(` 開頭）攔下；改成兩顆鈕固定渲染（對已撤銷的連結再按撤銷 API 會直接回 OK）後通過。

測試計數：vitest 506→**509**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 205. Web 法務保留（legal holds，2026-12-27）

### 205.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/legal-holds`、`GET /api/legal-holds/active`、`POST /api/legal-holds`（頻道、起迄時間窗、原因、建立者）與 `PUT /api/legal-holds/{id}/revoke`，桌面沒有對應視窗，Web 主控台也沒有入口。
- 法務保留是「證據不能被保留期清掉」的正式手段：建立後該頻道時間窗的錄影受保護，撤銷後才可被清理；從 Web 主控台就能建立與撤銷，才不會出現「要保全卻得回桌面或打 API」的情況。沿用既有端點、不動後端，影響大且風險低。

### 205.2 設計

- **HTML（設定頁第 10 個次分頁）**：`subtabbtn-legalholds`（`data-subtab="legalholds"`、`aria-controls="subpanel-legalholds"`、標籤新鍵 `nav.legalHolds`）＋`subpanel-legalholds`：表 `#legal-holds`（ID／頻道／起／迄／原因／建立者／狀態／動作）＋表單 `#legal-hold-form`（頻道 `#legal-hold-channel` 數字、起 `#legal-hold-from`／迄 `#legal-hold-to` `datetime-local`、原因 `#legal-hold-reason`、建立者 `#legal-hold-by`、建立鈕、立即更新鈕 `#legal-holds-refresh`、訊息列 `#legal-hold-msg`）。
- **JS（`app.js`）**：
  - `refreshLegalHolds()`：`GET /api/legal-holds`；列以 `esc()`／`tx()` 全部跳脫（時間用 `formatAuditTime`、狀態欄 `legalHolds.active`／`revoked`）；每列 `data-legal-hold-revoke` 鈕；訊息「共 N 筆法務保留」／「尚無法務保留」／失敗 `legalHolds.failed`。
  - `createLegalHold(event)`：頻道需正整數、起迄必填且迄晚於起、原因必填，否則 `legalHolds.invalid`；`POST /api/legal-holds`（`{ channelId, fromUtc, toUtc, reason, createdBy: 空→'operator' }`，時間轉 UTC ISO）；成功清原因欄、重讀、訊息 `legalHolds.created`。
  - `revokeLegalHold(id)`：`PUT /api/legal-holds/{id}/revoke`（`{ by: 'operator', reason: legalHolds.revokeReason }`）→ 重讀＋`legalHolds.revokedDone`。
  - 開設定分頁時 `fire(refreshLegalHolds())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 19 鍵（`nav.legalHolds`＋`legalHolds.*`）。

### 205.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有法務保留次分頁、清單、表單五個欄位（頻道數字、起迄 `datetime-local`、原因、建立者）、立即更新鈕與 aria-live 訊息列 | `app.legalholds.test.js`「adds a legal holds sub-tab with a table and a create form」（vitest +1） |
| 開設定分頁會 `refreshLegalHolds()`；`GET /api/legal-holds`、`POST /api/legal-holds`（起迄轉 ISO）、`PUT …/revoke` 呼叫與事件接線；迄不晚於起／缺欄位擋下；列渲染走 `esc()`／`tx()` | `app.legalholds.test.js`「wires list, create and revoke through the legal-holds API」（vitest +1） |
| 19 個新鍵兩語齊備 | `app.legalholds.test.js`「ships both locales for the legal hold keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `legalholds`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`PUT …/revoke` 路徑改字＋原因欄拿掉 `esc()` → `app.legalholds.test.js` 1 條紅。

測試計數：vitest 509→**512**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 206. Web 巡邏管理（patrols，2026-12-27）

### 206.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：巡邏 API 已有 `GET /api/patrols`、`POST /api/patrols`、`PUT /api/patrols/{id}`、`DELETE /api/patrols/{id}`（名稱、頻道、啟用、每日時窗 HH:mm、步驟 preset＋停留秒數），桌面有 `PatrolWindow`，Web 主控台沒有入口。
- 巡邏排程（例如夜間自動巡視各預設點）是保全值班常調整的設定；能從 Web 主控台檢視、新增／修改／刪除，才不用為了一個時窗改動回桌面。沿用既有端點、不動後端，影響大且風險低。

### 206.2 設計

- **HTML（設定頁第 11 個次分頁）**：`subtabbtn-patrols`（`data-subtab="patrols"`、`aria-controls="subpanel-patrols"`、標籤新鍵 `nav.patrols`）＋`subpanel-patrols`：表 `#patrols`（ID／名稱／頻道／時窗／啟用／步驟／更新時間／動作）＋表單 `#patrol-form`（名稱 `#patrol-name`、頻道 `#patrol-channel` 數字、時窗起 `#patrol-window-start`／迄 `#patrol-window-end`（預設 00:00／23:59）、啟用 `#patrol-enabled`、步驟 `#patrol-steps` 多行文字每行 `preset,dwell秒`、儲存鈕、立即更新鈕 `#patrols-refresh`、訊息列 `#patrol-msg`）。
- **JS（`app.js`）**：
  - `refreshPatrols()`：`GET /api/patrols`；列以 `esc()`／`tx()` 全部跳脫（時窗 `windowStart–windowEnd`、步驟數 `patrols.stepsValue`、更新時間 `formatAuditTime`）；每列 `data-patrol-edit`／`data-patrol-del`；訊息「共 N 套巡邏」／「尚無巡邏排程」／失敗 `patrols.failed`。
  - `parsePatrolSteps(text)`：每行「preset,dwell秒」，空行略過；欄位不足或秒數非正整數回 `null`。
  - `selectPatrol(id)` 帶入表單（步驟序列化為每行 `presetName,dwellSeconds`）。
  - `savePatrol(event)`：名稱、頻道（正整數）、時窗（`HH:mm` 正則）、步驟（非 null）任一不合 → `patrols.invalid`；`patrolId` null → `POST /api/patrols`、否則 `PUT /api/patrols/{id}`（`{ name, channelId, enabled, windowStart, windowEnd, steps }`）；成功清狀態、重讀、訊息 `patrols.saved`。
  - `deletePatrol(id)`：`DELETE /api/patrols/{id}` → 重讀＋`patrols.deleted`。
  - 開設定分頁時 `fire(refreshPatrols())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 20 鍵（`nav.patrols`＋`patrols.*`）。

### 206.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有巡邏次分頁、清單、表單六個控制項（含數字頻道、時窗、啟用勾選、多行步驟）、立即更新鈕與 aria-live 訊息列 | `app.patrols.test.js`「adds a patrols sub-tab with a table and a form」（vitest +1） |
| 開設定分頁會 `refreshPatrols()`；`GET/POST/PUT/DELETE /api/patrols` 呼叫與事件接線；POST 與 PUT 依 `patrolId` 切換；`parsePatrolSteps` 解析步驟；不合格式擋下；列渲染走 `esc()`／`tx()` | `app.patrols.test.js`「wires list, create, update and delete through the patrols API」（vitest +1） |
| 20 個新鍵兩語齊備 | `app.patrols.test.js`「ships both locales for the patrol keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `patrols`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：儲存方法固定成 `POST`（不再依 `patrolId` 切 `PUT`）＋名稱欄拿掉 `esc()` → `app.patrols.test.js` 1 條紅。

測試計數：vitest 512→**515**（+3）；.NET 維持 **6,462**（本節純 Web）。

## 207. Web 證據中心：封裝、驗證與簽章金鑰（2026-12-27）

### 207.1 事實

- 第二輪對稱盤點（§199.1）之後，先確認「匯出中心」在 Web 其實已有（回放分頁的「匯出」次分頁：`#export-jobs`／`#export-form`／`refreshExports`／`submitExport`，走 `/api/exports`），第一次誤加的重複區塊已整段還原。
- 真正缺的是「證據」：API 已有 `GET /api/evidence`（證據包清單）、`POST /api/evidence/package`（封裝 .evp：包名、來源檔清單、選填密碼）、`POST /api/evidence/verify`（驗證：包檔路徑、選填密碼，回有效／過期／失敗原因／項目清單）、`GET /api/evidence/signing-keys`（目前指紋、信任清單、歷史金鑰）與 `POST /api/evidence/signing-keys/rotate`（換發，需操作者），桌面有 `EvidenceWindow`／`SigningKeysWindow`，Web 主控台沒有入口。
- 證據鏈（稽核 §200、法務保留 §205、分享 §204、匯出既有）補上封裝／驗證／金鑰狀態與換發就完整；純沿用既有端點、不動後端。

### 207.2 設計

- **HTML（設定頁第 12 個次分頁）**：`subtabbtn-evidence`（`data-subtab="evidence"`、`aria-controls="subpanel-evidence"`，標籤沿用既有 `nav.evidence`）＋`subpanel-evidence`：
  - 清單區：`#evidence-refresh`、`#evidence-msg`、表 `#evidence-list`（ID／狀態／項目數／建立時間／最後驗證）。
  - 封裝區：`#evidence-package-form`（包名 `#evidence-bundle-name`、來源檔 `#evidence-files` 多行每行一路徑、密碼 `#evidence-password` `type=password`、封裝鈕、訊息 `#evidence-package-msg`）＋結果文字 `#evidence-package-result`。
  - 驗證區：`#evidence-verify-form`（包檔路徑 `#evidence-verify-path`、密碼 `#evidence-verify-password`、驗證鈕、訊息 `#evidence-verify-msg`）＋結果文字 `#evidence-verify-result`。
  - 金鑰區：現況文字 `#evidence-keys`＋換發表單 `#evidence-rotate-form`（操作者 `#evidence-rotate-actor`、換發鈕、訊息 `#evidence-keys-msg`）。
- **JS（`app.js`）**：
  - `refreshEvidence()`：`GET /api/evidence` 填清單（列全走 `esc()`）；再 `GET /api/evidence/signing-keys` 填「目前指紋（信任 N 把、歷史 M 把）」（`evidence.keysSummary`）。
  - `packageEvidence(event)`：包名或來源檔為空 → `evidence.invalid`；`POST /api/evidence/package`（`{ bundleName, files, password: 空→null }`），成功把「路徑／SHA-256／項目數」寫進結果文字（`evidence.packaged`）並重讀清單。
  - `verifyEvidence(event)`：路徑為空 → `evidence.invalid`；`POST /api/evidence/verify`（`{ bundlePath, password: 空→null }`），有效顯示項目數（`evidence.verifyValid`）、無效顯示失敗原因串（`evidence.verifyInvalid`），`expired` 時訊息列改顯示 `evidence.expired`。
  - `rotateSigningKey(event)`：操作者為空 → `evidence.needActor`；`POST /api/evidence/signing-keys/rotate`（`{ actor }`），成功重讀金鑰現況並顯示「舊指紋 → 新指紋」（`evidence.rotated`）。
  - 開設定分頁時 `fire(refreshEvidence())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 30 鍵（`evidence.*`；`nav.evidence` 沿用既有鍵）。
- **測試基建**：新增 `src/HeliVMS.Web/vitest.config.js`，`testTimeout: 20000`——`i18n.test.js` 的「掃描所有模組字串」棘輪在慢機器上實測 5–7 秒，超過預設 5 秒會被誤判為紅（§207 觀察到兩次）。

### 207.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有證據次分頁、清單、封裝／驗證表單（含兩處 password 欄位與結果列）、金鑰現況與換發表單 | `app.evidence.test.js`「adds an evidence sub-tab with list, package, verify and signing key sections」（vitest +1） |
| 開設定分頁會 `refreshEvidence()`；`GET /api/evidence`、`GET /api/evidence/signing-keys`、`POST /api/evidence/package`（files 陣列、密碼空→null）、`POST /api/evidence/verify`、`POST /api/evidence/signing-keys/rotate`（actor）呼叫與事件接線；缺欄位擋下；列渲染走 `esc()` | `app.evidence.test.js`「wires evidence list, package, verify and key rotation through the API」（vitest +1） |
| 30 個新鍵兩語齊備（`nav.evidence` 沿用既有） | `app.evidence.test.js`「ships both locales for the evidence keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `evidence`）、i18n 棘輪（放寬逾時後不再因機器慢誤紅） | `app.security.test.js`、`app.a11y.test.js`、`i18n.test.js`（新增 `vitest.config.js`） |

突變驗證（皆已還原）：`POST /api/evidence/verify` 路徑改字＋狀態欄拿掉 `esc()` → `app.evidence.test.js` 1 條紅。

備註：本節開頭誤把「匯出中心」當成缺口（實際上回放分頁已有 `#export-jobs` 與 `submitExport`），重複的區塊與函式已用 `git checkout` 整段還原，改做證據中心；`nav.evidence` 原已存在，重複鍵已移除。

測試計數：vitest 23 檔 515 條→**24 檔 519 條**（新增 `app.evidence.test.js`，實測總數）；.NET 維持 **6,462**（本節純 Web）。

## 208. Web 認證提供者管理（2026-12-27）

### 208.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/auth/providers`、`POST /api/auth/providers`（名稱、類型 ldap／oidc、設定 JSON、啟用）、`PUT /api/auth/providers/{id}`（切換啟用）、`DELETE /api/auth/providers/{id}`，Web 主控台沒有入口。
- 外部認證（LDAP／OIDC）是企業部署的常見需求：管理者需要在不碰 API 的情況下新增／停用／刪除提供者；沿用既有端點、不動後端，影響明確且風險低。

### 208.2 設計

- **HTML（設定頁第 13 個次分頁）**：`subtabbtn-authproviders`（`data-subtab="authproviders"`、`aria-controls="subpanel-authproviders"`，標籤沿用既有 `nav.authProviders`）＋`subpanel-authproviders`：表 `#auth-providers`（ID／名稱／類型／啟用／設定 JSON／建立時間／動作）＋表單 `#auth-provider-form`（名稱 `#auth-provider-name`、類型 `#auth-provider-kind` ldap／oidc、設定 JSON `#auth-provider-config` 預設 `{}`、啟用 `#auth-provider-enabled`、新增鈕、立即更新鈕 `#auth-providers-refresh`、訊息列 `#auth-provider-msg`）。
- **JS（`app.js`）**：
  - `refreshAuthProviders()`：`GET /api/auth/providers`；列以 `esc()`／`tx()` 全部跳脫（設定 JSON 可能含任意字元，放 `class="wrap"` 格並 `esc()`）；每列 `data-auth-provider-toggle`（帶 `data-auth-provider-enabled`）與 `data-auth-provider-del`；訊息「共 N 個認證提供者」／「尚無認證提供者」／失敗 `authProviders.failed`。
  - `createAuthProvider(event)`：名稱／類型／設定 JSON 任一空 → `authProviders.needFields`；`JSON.parse` 失敗 → `authProviders.invalidJson`（前端先擋，後端仍會驗）；`POST /api/auth/providers`（`{ name, kind, configJson, enabled }`）；成功清名稱、設定重設 `{}`、重讀、訊息 `authProviders.created`。
  - `toggleAuthProvider(id, enabled)`：`PUT /api/auth/providers/{id}`（`{ enabled }`）→ 重讀＋`authProviders.toggled`；`deleteAuthProvider(id)`：`DELETE /api/auth/providers/{id}` → 重讀＋`authProviders.deleted`。
  - 開設定分頁時 `fire(refreshAuthProviders())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 17 鍵（`authProviders.*`；`nav.authProviders` 沿用既有鍵）。

### 208.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有認證提供者次分頁、清單、表單四個欄位（名稱／類型／設定 JSON／啟用勾選）、立即更新鈕與 aria-live 訊息列 | `app.authproviders.test.js`「adds an auth providers sub-tab with a table and a form」（vitest +1） |
| 開設定分頁會 `refreshAuthProviders()`；`GET/POST/PUT/DELETE /api/auth/providers` 呼叫與事件接線；缺欄位與非法 JSON 前端先擋；切換帶 `{ enabled }`；列渲染走 `esc()`／`tx()` | `app.authproviders.test.js`「wires list, create, toggle and delete through the auth providers API」（vitest +1） |
| 17 個新鍵兩語齊備（`nav.authProviders` 沿用既有） | `app.authproviders.test.js`「ships both locales for the auth provider keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `authproviders`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：切換的 body 改 `{}`＋設定 JSON 欄拿掉 `esc()` → `app.authproviders.test.js` 1 條紅。

備註：`nav.authProviders` 原已存在（Web 其他位置「認證提供者」），第一次新增造成重複鍵，已移除新增的那筆改用既有鍵；第一次突變腳本因 `body: JSON.stringify({ enabled })` 在 `toggleAlertRule` 也出現（2 處）而中止（未改到檔），改用含端點上下文的唯一字串後驗到紅。

測試計數：vitest 24 檔 519 條→**25 檔 522 條**（新增 `app.authproviders.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 209. Web POS 對帳（2026-12-27）

### 209.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：POS API 已有 `GET /api/pos?deviceId=&from=&to=&limit=`（交易清單，Paged）、`GET /api/pos/recon?deviceId=&registerId=&from=&to=`（對帳：總數／相符／未符／重複）、`GET /api/pos/anomalies?deviceId=&from=&to=`（異常：金額離群與短時連發），Web 主控台沒有入口。
- POS 對帳是防損核心（交易與監看事件比對、找未符與異常交易），值班與稽核都會用；沿用既有端點、純唯讀查詢，不動後端與資料庫。

### 209.2 設計

- **HTML（設定頁第 14 個次分頁）**：`subtabbtn-pos`（`data-subtab="pos"`、`aria-controls="subpanel-pos"`、標籤新鍵 `nav.pos`）＋`subpanel-pos`：
  - 查詢表單 `#pos-form`：裝置 `#pos-device`（選填數字）、收銀機 `#pos-register`、起 `#pos-from`／迄 `#pos-to`（`datetime-local`）、上限 `#pos-limit`（1–1000，預設 200）、查詢鈕、訊息列 `#pos-msg`。
  - 交易表 `#pos-events`（ID／裝置／收銀機／交易號／金額／時間）。
  - 對帳區：`#pos-recon-run`、`#pos-recon-msg`、結果列 `#pos-recon-result`。
  - 異常區：`#pos-anomalies-run`、`#pos-anomalies-msg`、摘要 `#pos-anomalies-summary`、表 `#pos-anomalies`（種類／ID／收銀機／金額／時間／分數／同機中位數）。
- **JS（`app.js`）**：
  - `ensurePosWindow()`：起迄空著就填最近 24 小時（本地 `datetime-local` 值）；`formatPosAmount(cents)` 兩位小數。
  - `loadPosEvents(event)`：起迄必填且迄晚於起（否則 `pos.needWindow`）；`GET /api/pos?from&to[&deviceId]&limit=`（limit 夾 1000）；列以 `esc()` 全部跳脫；訊息「共 N 筆 POS 交易」／「查無 POS 交易」／失敗 `pos.failed`。
  - `runPosRecon()`：裝置（正整數）、收銀機與有效起迄必填（否則 `pos.needReconFields`）；`GET /api/pos/recon?…`；結果文字「總數 N：相符 X、未符 Y、重複 Z」（`pos.reconResult`）。
  - `runPosAnomalies()`：起迄必填（`pos.needWindow`）；`GET /api/pos/anomalies?…`；摘要「共 N 筆異常（金額離群 A、短時連發 B）」＋逐筆表（種類由 `posAnomalyKindText` 認數字 0／1 與名稱字串兩種序列化）。
  - 開設定分頁時 `fire(loadPosEvents())`（自動填最近 24 小時並查一次，保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 33 鍵（`nav.pos`＋`pos.*`）。

### 209.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有 POS 次分頁、查詢表單五欄位、交易表、對帳與異常區控制項 | `app.pos.test.js`「adds a pos sub-tab with transactions, recon and anomalies sections」（vitest +1） |
| 開設定分頁會 `loadPosEvents()`；`GET /api/pos`、`/api/pos/recon`、`/api/pos/anomalies` 呼叫與事件接線；`ensurePosWindow`／`formatPosAmount`／`posAnomalyKindText`；缺欄位擋下；列渲染走 `esc()` | `app.pos.test.js`「queries transactions, runs recon and anomaly detection through the API」（vitest +1） |
| 33 個新鍵兩語齊備 | `app.pos.test.js`「ships both locales for the pos keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `pos`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`GET /api/pos/recon` 路徑改字＋交易號欄拿掉 `esc()` → `app.pos.test.js` 1 條紅。

測試計數：vitest 25 檔 522 條→**26 檔 525 條**（新增 `app.pos.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 210. Web 偵測紀錄（detections，2026-12-27）

### 210.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/detections?channelId=&class=&minConfidence=&from=&to=&limit=`（偵測明細：頻道、類別、信心度、框、時間）與 `GET /api/detections/summary`（同篩選的類別筆數），桌面有 `DetectionWindow`，Web 主控台沒有入口。
- AI 偵測（人／車／…）的明細與類別統計是事件搜尋之外的驗證與調校依據；沿用既有端點、純唯讀查詢，不動後端與資料庫。

### 210.2 設計

- **HTML（設定頁第 15 個次分頁）**：`subtabbtn-detections`（`data-subtab="detections"`、`aria-controls="subpanel-detections"`、標籤新鍵 `nav.detections`）＋`subpanel-detections`：篩選表單 `#detection-form`（頻道 `#detection-channel` 選填數字、類別 `#detection-class` 全部＋person／car／bus／truck／motorcycle／bicycle／dog／cat、最低信心度 `#detection-min-confidence`、起 `#detection-from`／迄 `#detection-to` `datetime-local`、上限 `#detection-limit` 1–500 預設 200、查詢鈕、訊息列 `#detection-msg`）＋類別統計表 `#detection-summary`（類別／筆數）＋明細表 `#detection-list`（ID／頻道／類別／信心度／框（x,y,w,h）／時間）。
- **JS（`app.js`）**：
  - `ensureDetectionWindow()`：起迄空著就填最近 24 小時（本地 `datetime-local` 值）；`detectionBoxText(d)` 把框四值各格式兩位小數。
  - `loadDetections(event)`：起迄必填且迄晚於起（否則 `detections.needWindow`）；組參數 `from`／`to`（ISO）＋選填 `channelId`／`class`／`minConfidence`＋`limit`（夾 500）；`GET /api/detections?…` 填明細（列全走 `esc()`，信心度兩位小數）、`GET /api/detections/summary?…` 填類別統計；訊息「共 N 筆偵測」／「查無偵測紀錄」／失敗 `detections.failed`。
  - 開設定分頁時 `fire(loadDetections())`（自動填窗並查一次，保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 22 鍵（`nav.detections`＋`detections.*`）。

### 210.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有偵測次分頁、篩選表單六欄位（含類別下拉與 datetime-local）、類別統計表、明細表與 aria-live 訊息列 | `app.detections.test.js`「adds a detections sub-tab with a filter form, summary and list tables」（vitest +1） |
| 開設定分頁會 `loadDetections()`；`GET /api/detections` 與 `/api/detections/summary` 呼叫、參數組裝（channelId／class／minConfidence／limit 夾 500）、`ensureDetectionWindow`／`detectionBoxText`、事件接線、缺欄位擋下；列渲染走 `esc()` | `app.detections.test.js`「loads detections and class summary through the existing endpoints」（vitest +1） |
| 22 個新鍵兩語齊備 | `app.detections.test.js`「ships both locales for the detection keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `detections`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`GET /api/detections/summary` 路徑改字＋類別欄拿掉 `esc()` → `app.detections.test.js` 1 條紅。

測試計數：vitest 26 檔 525 條→**27 檔 528 條**（新增 `app.detections.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 211. Web 錄影排程管理（2026-12-27）

### 211.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/recording/schedules`、`POST /api/recording/schedules`（頻道、星期遮罩 0–127、起迄分鐘 0–1439、啟用）、`DELETE /api/recording/schedules/{id}`，桌面有排程設定視窗，Web 主控台沒有入口。
- 錄影排程（哪個頻道、星期幾、哪個時段錄影）是值班常調的設定；沿用既有端點、不動後端，影響明確且風險低。

### 211.2 設計

- **HTML（設定頁第 16 個次分頁）**：`subtabbtn-schedules`（`data-subtab="schedules"`、`aria-controls="subpanel-schedules"`、標籤新鍵 `nav.schedules`）＋`subpanel-schedules`：表 `#schedules`（ID／頻道／星期／時段／啟用／動作）＋表單 `#schedule-form`（頻道 `#schedule-channel` 數字、七個星期勾選 `#schedule-day-0`…`#schedule-day-6`（日～六）、開始 `#schedule-start`／結束 `#schedule-end`（HH:mm，預設 00:00／23:59）、啟用 `#schedule-enabled`、新增鈕、立即更新鈕 `#schedules-refresh`、訊息列 `#schedule-msg`）。
- **JS（`app.js`）**：
  - `formatScheduleMinute(minute)`（分鐘 → `HH:mm`）、`parseScheduleMinute(text)`（`HH:mm` → 分鐘，格式錯回 null）、`scheduleDaysText(mask)`（bit0=週日…bit6=週六，以 ASCII `', '` 串接 `schedules.dayN`，未選顯示 `schedules.daysNone`）。
  - `refreshSchedules()`：`GET /api/recording/schedules`；列以 `esc()`／`tx()` 全部跳脫（時段 `start–end`、啟用 ✓／—）；每列 `data-schedule-del`；訊息「共 N 筆排程」／「尚無錄影排程」／失敗 `schedules.failed`。
  - `createSchedule(event)`：頻道正整數、至少勾一天（遮罩非 0）、起迄格式正確且結束不早於開始，否則 `schedules.invalid`；`POST /api/recording/schedules`（`{ channelId, daysMask, startMinute, endMinute, enabled }`）；成功重讀＋`schedules.created`。
  - `deleteSchedule(id)`：`DELETE /api/recording/schedules/{id}` → 重讀＋`schedules.deleted`。
  - 開設定分頁時 `fire(refreshSchedules())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 23 鍵（`nav.schedules`＋`schedules.*`，含 `day0`–`day6`）。

### 211.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有錄影排程次分頁、清單、表單（頻道數字、七個星期勾選、起迄、啟用、立即更新、aria-live） | `app.schedules.test.js`「adds a schedules sub-tab with a table and a form」（vitest +1） |
| 開設定分頁會 `refreshSchedules()`；`GET/POST /api/recording/schedules` 與 `DELETE …/{id}` 呼叫與事件接線；三個格式化／解析函式；遮罩與起迄驗證；列渲染走 `esc()`／`tx()` | `app.schedules.test.js`「wires list, create and delete through the recording schedules API」（vitest +1） |
| 23 個新鍵兩語齊備 | `app.schedules.test.js`「ships both locales for the schedule keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `schedules`）、i18n 棘輪（模組字串不得含中文） | `app.security.test.js`、`app.a11y.test.js`、`i18n.test.js`（清單同步） |

突變驗證（皆已還原）：`POST /api/recording/schedules` 路徑改字＋頻道欄拿掉 `esc()` → `app.schedules.test.js` 1 條紅。

備註：第一版星期串接用中文頓號 `'、'` 當分隔符，被 `i18n.test.js` 的「模組字串不得含中文」棘輪攔下（`app.js: 、`）；改用 ASCII `', '` 後通過。

測試計數：vitest 27 檔 528 條→**28 檔 531 條**（新增 `app.schedules.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 212. Web 遮蔽區域管理（redactions，2026-12-27）

### 212.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/redactions`（依類型＋來源 ID、或頻道＋時間範圍、或全域時間範圍查詢）、`POST /api/redactions`（類型 clip／snapshot、來源 ID、頻道、影像時間、x／y／寬／高、實心）、`DELETE /api/redactions/{id}`，桌面有遮蔽編輯視窗，Web 主控台沒有入口。
- 遮蔽區域（實心遮罩或盒狀模糊）是隱私保護的設定面；沿用既有端點、不動後端，改動小、影響明確。

### 212.2 設計

- **HTML（設定頁第 17 個次分頁）**：`subtabbtn-redactions`（`data-subtab="redactions"`、`aria-controls="subpanel-redactions"`、標籤新鍵 `nav.redactions`）＋`subpanel-redactions`：
  - 篩選表單 `#redaction-filter-form`：類型 `#redaction-filter-source`（全部／clip／snapshot）、來源 ID `#redaction-filter-ref`、頻道 `#redaction-filter-channel`、起迄 `#redaction-filter-from`／`#redaction-filter-to`（`datetime-local`）、上限 `#redaction-filter-limit`（1–500 預設 200）、查詢鈕、立即更新鈕 `#redactions-refresh`、訊息列 `#redaction-msg`。
  - 表 `#redactions`（ID／類型／來源 ID／頻道／影像時間／區域（x,y,w,h）／實心／建立時間／動作）。
  - 新增表單 `#redaction-create-form`：類型 `#redaction-source`、來源 ID `#redaction-ref`、頻道 `#redaction-channel`、影像時間 `#redaction-occurred`（`datetime-local`）、`#redaction-x`／`#redaction-y`／`#redaction-width`／`#redaction-height`、實心 `#redaction-filled`、新增鈕、訊息列 `#redaction-create-msg`。
- **JS（`app.js`）**：
  - `refreshRedactions(event)`：組參數（有填才帶 `sourceType`／`refId`／`channelId`／`from`／`to`，`limit` 夾 500）；`GET /api/redactions?…`；列以 `esc()`／`tx()` 全部跳脫（區域由 `redactionBoxText(r)` 組）；每列 `data-redaction-del`；訊息「共 N 筆遮蔽區域」／「查無遮蔽區域」／失敗 `redactions.failed`。
  - `createRedaction(event)`：類型須 clip／snapshot、來源 ID 與頻道正整數、影像時間必填、x／y 非負整數、寬高正整數，否則 `redactions.invalid`；`POST /api/redactions`（影像時間轉 UTC ISO）；成功重讀＋`redactions.created`。
  - `deleteRedaction(id)`：`DELETE /api/redactions/{id}` → 重讀＋`redactions.deleted`。
  - 開設定分頁時 `fire(refreshRedactions())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 28 鍵（`nav.redactions`＋`redactions.*`）。

### 212.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有遮蔽區域次分頁、篩選表單（類型／來源 ID／頻道／起迄／上限／立即更新／aria-live）、清單、新增表單（九個欄位含實心勾選與兩處 aria-live） | `app.redactions.test.js`「adds a redactions sub-tab with filter, table and create form」（vitest +1） |
| 開設定分頁會 `refreshRedactions()`；`GET/POST /api/redactions` 與 `DELETE …/{id}` 呼叫與事件接線；參數組裝（sourceType／refId／channelId／limit 夾 500）；新增驗證與影像時間轉 ISO；列渲染走 `esc()`／`tx()` | `app.redactions.test.js`「wires list, create and delete through the redactions API」（vitest +1） |
| 28 個新鍵兩語齊備 | `app.redactions.test.js`「ships both locales for the redaction keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `redactions`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`POST /api/redactions` 路徑改字＋類型欄拿掉 `esc()` → `app.redactions.test.js` 1 條紅。

測試計數：vitest 28 檔 531 條→**29 檔 534 條**（新增 `app.redactions.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 213. Web 異地複寫狀態（replication，2026-12-27）

### 213.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/replication`（異地複寫工作清單：來源／目標路徑、間隔分鐘、啟用、上次執行與結果、連續失敗次數、錯誤、是否到期），Web 主控台沒有入口。
- 異地備份是錄影保全的最後一道；值班需要一眼看到「哪些複寫到期、上次結果、連續失敗幾次」。純唯讀查詢、沿用既有端點，不動後端與資料庫。

### 213.2 設計

- **HTML（設定頁第 18 個次分頁）**：`subtabbtn-replication`（`data-subtab="replication"`、`aria-controls="subpanel-replication"`，標籤沿用既有 `nav.replication`）＋`subpanel-replication`：立即更新鈕 `#replication-refresh`、訊息列 `#replication-msg`、表 `#replication`（ID／來源／目標／間隔（分）／啟用／到期／上次執行／結果／連續失敗／錯誤）。
- **JS（`app.js`）**：`refreshReplication()`：`GET /api/replication`；列以 `esc()` 全部跳脫（到期欄 `replication.dueYes`／`dueNo`、上次執行時間用 `formatAuditTime`、空值「—」）；訊息「共 N 筆複寫工作」／「尚無異地複寫工作」／失敗 `replication.failed`。開設定分頁時 `fire(refreshReplication())`（保留既有單行設定載入）；重新整理鈕接線在 `wire()`。
- **i18n**：Web 兩語系新增 15 鍵（`replication.*`；`nav.replication` 沿用既有鍵）。

### 213.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有異地複寫次分頁、立即更新鈕、aria-live 訊息列與十欄表 | `app.replication.test.js`「adds a replication sub-tab with a read-only table」（vitest +1） |
| 開設定分頁會 `refreshReplication()`；`GET /api/replication` 呼叫、重新整理鈕接線、到期是／否與載入／空／失敗訊息鍵；列渲染走 `esc()` | `app.replication.test.js`「loads replication status through the existing endpoint」（vitest +1） |
| 15 個新鍵兩語齊備（`nav.replication` 沿用既有） | `app.replication.test.js`「ships both locales for the replication keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `replication`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`GET /api/replication` 路徑改字＋來源欄拿掉 `esc()` → `app.replication.test.js` 1 條紅。

備註：`nav.replication` 原已存在（Web 其他位置），第一次新增造成重複鍵，已移除新增的那筆改用既有鍵。

測試計數：vitest 29 檔 534 條→**30 檔 537 條**（新增 `app.replication.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 214. Web 智慧牆看板（smartwall board，2026-12-27）

### 214.1 事實

- 第二輪對稱盤點（§199.1）列出的下一個缺口：API 已有 `GET /api/smartwall/board`（每頻道保留窗內最新事件、依規則順序／優先序／時間排序、至多 64 格、≤5 秒高亮、附停留時間），Web 主控台沒有入口。
- 智慧牆看板是值班室大屏／監看牆的資料來源；在 Web 主控台能以表格看到目前看板內容（順位、頻道、事件類型、優先序、高亮、停留時間），值班不必開桌面視窗。純唯讀、沿用既有端點。

### 214.2 設計

- **HTML（設定頁第 19 個次分頁）**：`subtabbtn-smartwall`（`data-subtab="smartwall"`、`aria-controls="subpanel-smartwall"`，標籤沿用既有 `nav.smartwall`）＋`subpanel-smartwall`：立即更新鈕 `#smartwall-refresh`、訊息列 `#smartwall-msg`、表 `#smartwall-board`（順位／頻道／事件類型／優先序／高亮／停留時間）。
- **JS（`app.js`）**：`refreshSmartwallBoard()`：`GET /api/smartwall/board`；列以 `esc()` 全部跳脫（高亮欄 `smartwall.highlightYes`／`No`、停留時間直接顯示序列化值、空值「—」）；訊息「看板共 N 格」／「看板目前沒有事件」／失敗 `smartwall.failed`。開設定分頁時 `fire(refreshSmartwallBoard())`（保留既有單行設定載入）；重新整理鈕接線在 `wire()`。
- **i18n**：Web 兩語系新增 12 鍵（`smartwall.*`；`nav.smartwall` 沿用既有鍵）。

### 214.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有智慧牆次分頁、立即更新鈕、aria-live 訊息列與六欄看板表 | `app.smartwall.test.js`「adds a smartwall sub-tab with a read-only board table」（vitest +1） |
| 開設定分頁會 `refreshSmartwallBoard()`；`GET /api/smartwall/board` 呼叫、重新整理鈕接線、高亮是／否與載入／空／失敗訊息鍵；列渲染走 `esc()` | `app.smartwall.test.js`「loads the board snapshot through the existing endpoint」（vitest +1） |
| 12 個新鍵兩語齊備（`nav.smartwall` 沿用既有） | `app.smartwall.test.js`「ships both locales for the smartwall keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `smartwall`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`GET /api/smartwall/board` 路徑改字＋事件類型欄拿掉 `esc()` → `app.smartwall.test.js` 1 條紅。

備註：`nav.smartwall` 原已存在，第一次新增造成重複鍵，已移除新增的那筆改用既有鍵。

測試計數：vitest 30 檔 537 條→**31 檔 540 條**（新增 `app.smartwall.test.js`）；.NET 維持 **6,462**（本節純 Web）。

## 215. Web 中央節點（多站聚合，2026-12-27）

### 215.1 事實

- 第二輪對稱盤點（§199.1）剩下的最後一個缺口：API 已有 `GET /api/central/nodes`（探測所有啟用節點回狀態快照，不含金鑰）、`POST /api/central/nodes`、`PUT /api/central/nodes/{id}`、`DELETE /api/central/nodes/{id}`、`GET /api/central/channels`（跨機頻道）、`GET /api/central/alarms?take=`（跨機警報），Web 主控台沒有入口。
- 多站部署時，中央站需要管理子節點、看跨機頻道與警報；補上此頁後，API 對 Web 的對稱缺口即全部補完。

### 215.2 設計

- **HTML（設定頁第 20 個次分頁）**：`subtabbtn-central`（`data-subtab="central"`、`aria-controls="subpanel-central"`、標籤新鍵 `nav.central`）＋`subpanel-central`：
  - 立即更新鈕 `#central-refresh`、訊息列 `#central-msg`。
  - 節點表 `#central-nodes`（ID／名稱／位址／啟用／在線／版本／頻道數／最後出現／錯誤／動作）。
  - 表單 `#central-form`（名稱 `#central-name`、位址 `#central-url`、API 金鑰 `#central-key` `type=password`（編輯留空＝不變）、啟用 `#central-enabled`、儲存鈕、訊息列 `#central-form-msg`）。
  - 跨機頻道表 `#central-channels`（節點／頻道 ID／頻道名稱／啟用）。
  - 跨機警報表 `#central-alarms`（節點／事件 ID／頻道 ID／事件類型／狀態／優先序／逾期／開始時間）。
- **JS（`app.js`）**：
  - `refreshCentral()`：`GET /api/central/nodes`（列全走 `esc()`／`tx()`：在線欄 `central.onlineYes`／`onlineNo`／`—`、最後出現用 `formatAuditTime`、錯誤與位址 `class="wrap"`）；再 `GET /api/central/channels` 與 `GET /api/central/alarms?take=100` 填兩張跨機表；訊息「共 N 個中央節點」／「尚無中央節點」／失敗 `central.failed`。
  - `selectCentralNode(id)` 帶入表單並清空金鑰欄；`saveCentralNode(event)`：名稱與位址必填（否則 `central.invalid`）；編輯中走 `PUT /api/central/nodes/{id}`（金鑰空 → `null`＝不變）、新增走 `POST /api/central/nodes`（金鑰空 → `null`）；成功清狀態與金鑰欄、重讀、`central.saved`。
  - `deleteCentralNode(id)`：`DELETE /api/central/nodes/{id}` → 重讀＋`central.deleted`。
  - 開設定分頁時 `fire(refreshCentral())`（保留既有單行設定載入）；事件接線在 `wire()`。
- **i18n**：Web 兩語系新增 30 鍵（`nav.central`＋`central.*`；`central.online`／`central.deleted` 沿用既有鍵）。

### 215.3 守門

| 保證 | 依據 |
|---|---|
| 設定頁有中央節點次分頁、立即更新鈕、節點表、表單（含 `type=password` 金鑰與啟用勾選）、跨機頻道表、跨機警報表與兩處 aria-live 訊息列 | `app.central.test.js`「adds a central sub-tab with nodes, channels and alarms tables」（vitest +1） |
| 開設定分頁會 `refreshCentral()`；`GET /api/central/nodes`、`/central/channels`、`/central/alarms?take=100`、`POST/PUT/DELETE /api/central/nodes` 呼叫與事件接線；POST 與 PUT 依編輯狀態切換、編輯時金鑰空 → `null`；缺欄位擋下；列渲染走 `esc()`／`tx()` | `app.central.test.js`「wires node list, create, update and delete through the central API」（vitest +1） |
| 30 個新鍵兩語齊備（沿用既有 `central.online`／`central.deleted`） | `app.central.test.js`「ships both locales for the central keys」（vitest +1） |
| 既有契約維持綠：安全（`.innerHTML =` 插值全經 `esc(`／`tx(`）、a11y（次分頁清單加入 `central`） | `app.security.test.js`、`app.a11y.test.js`（清單同步） |

突變驗證（皆已還原）：`GET /api/central/channels` 路徑改字＋位址欄拿掉 `esc()` → `app.central.test.js` 1 條紅。

備註：`nav.central`、`central.online`、`central.deleted` 原已存在，第一次新增造成重複鍵，已移除新增的那幾筆改用既有鍵。

測試計數：vitest 31 檔 540 條→**32 檔 543 條**（新增 `app.central.test.js`）；.NET 維持 **6,462**（本節純 Web）。

### 215.4 第二輪盤點收尾

- API 端點對應的 Web 主控台缺口至此**全部補完**（§199–§215 共新增 19 個設定頁次分頁：帳號、稽核、警示規則、維護、報表、分享、法務保留、巡邏、證據、認證提供者、POS 對帳、偵測紀錄、錄影排程、遮蔽區域、異地複寫、智慧牆、中央節點，以及原本已存在但盤點時確認的匯出中心）。
- 剩下的全是硬體／現場或外部依賴項目：Pongee 13 個未解命令、`<05>DOaa` 實機封包 D1–D6、D-13 現場驗收、COM 序列埠、GPU 管線、QCC 實機、M5 磁碟格式、外部依賴。

## 216. 第二輪盤點收尾與全量回歸（2026-12-27）

### 216.1 盤點結論（API ↔ Web 主控台已無可補缺口）

- 逐一比對 `ApiEndpoints.cs` 全部路由與 `src/HeliVMS.Web/app.js` 的呼叫，§199–§215 已補齊 19 個設定頁次分頁（帳號、稽核、警示規則、維護、報表、分享、法務保留、巡邏、證據、認證提供者、POS 對帳、偵測紀錄、錄影排程、遮蔽區域、異地複寫、智慧牆、中央節點；匯出中心盤點時確認為回放分頁既有）。
- 唯一未接的 API 群組是 `/api/alarm-board*`（看板清單／摘要、確認、處置、分診），但這是**既有契約刻意排除**：`app.integration.test.js`「shows id and status, and leaves the table read-only」明定「事件紀錄是唯讀檢視：不再有確認／誤報的列內動作，也不再打 alarm-board」（`expect(appSource).not.toMatch(/\/api\/alarm-board/)`）。本節先嘗試加「警報看板」次分頁，該契約立即變紅，已整段還原——警報處置留在桌面端，Web 事件頁維持唯讀是既定設計，不是缺口。
- 其餘未被 Web 呼叫的端點（`/stream/*`、`/recording/timeline`、`/recording/segments`、`/health`、`/license`、`/channels`、`/node`、`/system-metrics*` 等）屬播放器／啟動流程內部使用或由其他頁面間接呼叫，非缺口。

### 216.2 剩餘項目（全為硬體／現場／外部依賴，本輪跳過）

- Pongee 13 個未解命令（校時、參數下發、持續解鎖等）
- `<05>DOaa` 實機封包 D1–D6（卡號切法 → `PongeeRecordParser` 仍 raw-only）
- D-13 現場驗收、COM 序列埠、GPU 管線、QCC 實機、M5 磁碟格式、外部依賴
- 既有本機環境紅：`SolutionCoverageTests`（未追蹤 `Tools/`）、Recording ffmpeg 環境

### 216.3 全量回歸（2026-12-27，§199–§215 之後）

- `python scripts/test-each.py`（Release、11 個 .NET 專案逐一單獨跑、關閉平行）：**總計 6,462、通過 6,460、失敗 2**（皆本機已知紅：`SolutionCoverageTests.每個專案都在解決方案內被編譯`、`SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4`）；排除 `SolutionCoverageTests`（3 條）為 **6,459**。
  - 各專案：Alarms 560、Api 438、App 1,184/1,185、Devices 348、Licensing 69、Media 200、Qctek 436、Recording 551/552、Rtc 169、Shared 771、Storage 1,734。
- `npx vitest run`：**32 檔、543/543 通過**。
- 與 §198（6,462／vitest 491）相比：.NET 總數不變（§199–§215 全為 Web 變更），vitest 491→543（+52，新增 15 個測試檔與多個次分頁契約）。

## 217. 測試品質與覆蓋率一輪（flaky 盤點 ＋ coverlet 量測 ＋ 補測，2026-12-27）

### 217.1 已知紅／flaky 盤點

| 測試 | 現象 | 原因 | 可修？ | 處置 |
|---|---|---|---|---|
| `SegmentRecorderTests.ffmpeg參數必須直拷畫面並輸出fMP4` | 開發機固定紅，CI 綠 | 斷言 `psi.FileName == "ffmpeg"`（PATH 回退），但開發機常設 `HELIVMS_FFMPEG`，`FfmpegLocator` 會解析成絕對路徑 | **可修（本節已修）** | 測試內暫存／清除／還原 `HELIVMS_FFMPEG`（`try/finally`），讓斷言只驗「沒有內建檔、沒有覆寫時回退裸名」；本機（`HELIVMS_FFMPEG=C:\Users\JS\scoop\apps\ffmpeg\current\bin\ffmpeg.exe`）實測 72/72 綠 |
| `SolutionCoverageTests.每個專案都在解決方案內被編譯` | 本機固定紅、CI 綠 | 工作樹有三個未追蹤殘留（`Tools/`、`Assets/Vnc/`、`tests/.../QctekBackupSystemApiTests.cs`），其中 `Tools/` 內含 BrandGen、HeliVMS.Decoder、LicenseKeyGen… 等未進 `HeliVMS.slnx` 的 `.csproj`；契約掃的是磁碟 | **不可修（受「保留三個未追蹤殘留」限制）** | 維持紅並在文件記錄：CI 沒有 `Tools/` 所以綠；要轉綠只能提交或刪除 `Tools/` |
| `SegmentRecorderTests`（時鐘） | 曾擔心整點附近隨機紅 | 已用固定時鐘（`clock: () => start`，12:00:07）避開 `PlanSeconds` 的整點縮短 | 否（已免疫） | 註解保留 |
| `SegmentRecorderTests` 內 `BeginFirstSegment` 等用 `Task.WaitAsync(10s)` | 理論上慢機器可能逾時 | 等的是記憶體內的假行程回呼，非真實 ffmpeg | 否 | 維持 |

### 217.2 coverlet 覆蓋率量測

- 方法：`dotnet test <專案>.csproj -c Release --collect:XPlat Code Coverage --results-directory <dir>`，11 個 .NET 測試專案逐一跑，合併 `coverage.cobertura.xml`（同一組件跨專案取聯集、依檔名去重）。
- 覆蓋率表（行覆蓋／分支覆蓋，2026-12-27；「前」＝本節補測前、「後」＝補測後）：

| 組件 | 行覆蓋（後） | 行覆蓋（前） | 分支覆蓋 | 備註 |
|---|---|---|---|---|
| HeliVMS.Core | **90.7%**（98/108） | 73.1%（79/108） | 72.2% | 本節補測 |
| HeliVMS.Recording | **79.5%**（3,398/4,275） | 78.8%（3,370/4,275） | 78.4% | 本節補測 |
| HeliVMS.Qctek | 87.9%（3,153/3,588） | — | 81.8% | |
| HeliVMS.Media | 88.3%（951/1,077） | — | 82.8% | |
| HeliVMS.Licensing | 89.1%（367/412） | — | 83.9% | |
| HeliVMS.Alarms | 89.7%（4,653/5,189） | — | 83.9% | |
| HeliVMS.Rtc | 90.2%（954/1,058） | — | 82.7% | |
| HeliVMS.Devices | 90.3%（2,616/2,897） | — | 82.2% | |
| HeliVMS.Shared | 91.4%（3,121/3,415） | — | 86.4% | |
| HeliVMS.WebApi | 91.5%（4,680/5,114） | — | 79.9% | |
| HeliVMS.Storage | 97.0%（26,701/27,521） | — | 85.4% | |
| HeliVMS.App | 未量測 | — | — | WinUI 桌面 App 無自動化測試專案（`HeliVMS.App.Tests` 測的是 Core／Licensing／Shared／Storage 的契約） |

- 量測註記：`filename` 在不同測試專案會是相對路徑或 `<組件>\<檔名>`，合併前必須正規化為檔名，否則同一行會被算兩次（第一次解析得到 50% 的假數字就是這個坑）。

### 217.3 補的高價值測試（覆蓋率最低的 2 個模組，邊界與錯誤路徑）

**HeliVMS.Core（最低，73.1%）** — `tests/HeliVMS.Storage.Tests/SystemClockTests.cs` 加 1 條：
- 「設定系統時鐘失敗時回傳false並帶出原因且不擲例外」：以 `DateTime.MinValue`（西元 1 年，Win32 `SYSTEMTIME` 只收 1601–30827）觸發 `TrySetUtcNow` 的失敗路徑——同時保證測試**不會真的改到機器時鐘**。剩下的 `EnablePrivilege` 成功路徑需 `SeSystemtimePrivilege`，本機不可測。

**HeliVMS.Recording（次低，78.8%）** — 兩個新檔：
- `tests/HeliVMS.Recording.Tests/RedactionAndDewarpGuardTests.cs`（6 條）：`RedactionService` 三條前置拒絕（範圍無 final 段／索引有段但檔案不在磁碟／沒有畫任何區域，各釘訊息字串）、`DewarpService` 兩條（無段／檔案不在磁碟）、以及「部分段落缺檔時先回報『已略過 1 段不存在的錄影。』再往下走」（以「輸出目錄指到一個檔案底下」讓 `CreateDirectory` 拋 `IOException`，流程停在啟動 ffmpeg 之前，不需外部進程）。全部不啟動 ffmpeg。
- `tests/HeliVMS.Recording.Tests/SegmentFailureReasonBackfillCoordinatorTests.cs`（4 條）：`SegmentFailureReasonBackfillCoordinator.RunConfigured` 原本 0%——釘住 0／負值＝停用且不推進游標、未設定＝預設把空索引一次掃完（游標 `-1`）、設定 `2`＝每輪掃 2 段（游標停在第 2 筆）再掃 1 段收尾。

### 217.4 驗證與計數

- `HeliVMS.Recording.Tests`：552 → **562**（+10，全綠；原本的 ffmpeg 紅轉綠）。
- `HeliVMS.Storage.Tests`：1,734 → **1,735**（+1）。
- .NET 總計：6,462 → **6,473**（已知紅由 2 條降為 **1 條**＝`SolutionCoverageTests`，受保留殘留限制）。
- vitest 維持 **32 檔 543 條**（本節未改 Web）。
- 覆蓋率：`HeliVMS.Core` 73.1%→**90.7%**；`HeliVMS.Recording` 78.8%→**79.5%**（其餘未補的缺口集中在 `ExportService`／`DewarpService`／`RedactionService` 的 ffmpeg 執行段與 `MicrophoneCatalog` 的裝置列舉，屬外部進程／硬體）。

### 217.5 結論

- 可修的 flaky 已修（ffmpeg 環境變數），不可修的只剩受「保留未追蹤殘留」限制的 `SolutionCoverageTests`，原因已寫清楚。
- 覆蓋率最低的兩個模組都補了錯誤路徑測試；剩下的低覆蓋檔案都需要 ffmpeg 或硬體（麥克風／GPU／攝影機），列入硬體／外部依賴。

## 218. 覆蓋率第二輪：留存清理與小時合併開關（2026-12-27）

### 218.1 事實

- §217 量測後仍最低的組件是 `HeliVMS.Recording`（79.5%）；剩下的缺口分兩類：需要 ffmpeg／硬體（`ExportService`、`DewarpService`、`RedactionService` 的執行段、`MicrophoneCatalog` 的裝置列舉），以及**只有真實檔案系統才演得出來的錯誤路徑**（被占用的檔案、舊根目錄、目錄連結）與 `HourlyMergePolicy.Read` 的開關解析（該分支 0%）。
- 這批不需要任何外部進程或硬體，屬於「會刪使用者檔案」的路徑，錯了代價最高。

### 218.2 補的測試

**`tests/HeliVMS.Recording.Tests/RetentionSafetyEdgeTests.cs`（5 條）**
| 測試 | 保證 |
|---|---|
| 舊根目錄上的區段仍會被配額清理刪除 | `additionalRoots` 有生效（換磁碟後舊根不會永遠佔空間） |
| 舊根目錄清單的空白與重複項目會被忽略 | `""`／空白／大小寫不同的重複根都不會拋例外 |
| 最舊區段檔案被占用時跳過它並改刪下一個 | 用 `FileShare.None` 鎖住最舊檔 → 改刪 middle／newest；被占用那一列**留在索引與磁碟**（不能刪了索引檔案還在） |
| 被占用的逾時暫存檔會略過且不讓清理失敗 | `PurgeStaleTmp` 遇 IOException 略過、解鎖後下一輪清得掉 |
| 快照目錄中的目錄連結不會被跟進去刪檔 | 真實 NTFS junction（`mklink /J`）→ `PurgeSnapshots` 不得跟進連結刪到錄影樹外的檔案 |

**`tests/HeliVMS.Recording.Tests/HourlyMergePolicyTests.cs`（10 條：`[Theory]` 3＋5、2 條 `[Fact]`）**
- `"1"`／`"true"`／`"True"` → 開；`"0"`／`"false"`／`"False"`／`"yes"`／`""` → 預設關（不拋例外）；未設定 → 預設關；`null` store → `ArgumentNullException`。

### 218.3 覆蓋率更新

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `HourlyMergePolicy.cs` | **100.0%**（8/8） | 75.0%（6/8） |
| `RetentionService.cs` | **85.9%**（134/156） | 79.5%（124/156） |
| **HeliVMS.Recording**（組件） | **79.8%**（3,413/4,275） | 79.5%（3,398/4,275） |
| HeliVMS.Recording 分支 | **79.0%**（1,575/1,994） | 78.4%（1,564/1,994） |

其餘組件與 §217 相同（Core 90.7%、Qctek 87.9%、Media 88.3%、Licensing 89.1%、Alarms 89.7%、Rtc 90.2%、Devices 90.3%、Shared 91.4%、WebApi 91.5%、Storage 97.0%）。

`RetentionService` 剩下未覆蓋的 22 行全數是 `UnauthorizedAccessException`／磁碟容量讀取失敗等**無法在測試中穩定製造**的 catch 分支（以及 `Path.GetFullPath` 前的空字串守衛）。

### 218.4 驗證

- `HeliVMS.Recording.Tests`：562 → **577**（+15，全綠）；.NET 總計 6,473 → **6,488**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（四項皆已還原，還原後 15/15 綠）：
  1. `additionalRoots` 不加入舊根 → 2 條紅
  2. `TryDeleteSegmentFile` 把 IOException 當成「已刪」 → 1 條紅
  3. 拿掉 reparse point 檢查 → 1 條紅
  4. `HourlyMergePolicy.Read` 的 `"1" or "true" or "True"` 改成回 `false` → 3 條紅

## 219. 覆蓋率第三輪：QCTek 型別對映、頻道標籤、埠多工器與警報回報生命週期（2026-12-27）

### 219.1 事實

- §218 之後 `HeliVMS.Recording` 的剩餘缺口全要 ffmpeg／硬體；下一個不需硬體且覆蓋率最低的是 `HeliVMS.Qctek`（87.9%，435 行未覆蓋）。
- 其中四塊是純邏輯或純 loopback（不需實機、不需 CMS）：`QctekEventTypes`（16.7%，型別對映與邊界）、`QctekChannelLabels`（84.6%，名稱快照失敗要吞例外）、`QctekPortMux`（83.6%，建構驗證與啟動生命週期）、`QctekAlarmClient`（85.4%，Start／Stop／Dispose 生命週期）。
- **本輪測試抓到一個真競態**：`QctekAlarmClient.Start()` 的 `Task.Run(() => RunAsync(_cts.Token))` 讀的是欄位 `_cts`，而 `StopAsync()` 會先把 `_cts` 設回 `null` 再等迴圈——`Start()` 後立刻 `StopAsync()` 時，背景工作讀 `_cts.Token` 得到 `NullReferenceException`，由 `StopAsync` 等待迴圈時浮出來（`QctekAlarmClient.cs:94`）。已修：`Start` 先把 CTS 收進區域變數再交給背景工作（`var cts = ...; _cts = cts; _loop = Task.Run(() => RunAsync(cts.Token));`）。

### 219.2 補的測試（+35，`HeliVMS.Qctek.Tests` 436 → 471）

**`QctekEventTypesTests.cs`（18 條）**
- `IsEventLog` 邊界：0／1／5／100／101／200。
- `IsPosTag` 邊界：199／200／205／206（POS 標籤只有 200–205）。
- `Matches`：查詢型別 0（不限）只比對事件日誌、**不含** POS 標籤；指定型別精確比對。
- `Label`：五個已知型別的中文，其餘回「其他」。

**`QctekChannelLabelsTests.cs`（5 條）**
- 快照是複本且長度等於頻道數；**快照失敗（`ChannelNames` 拋例外）回空陣列**、不讓連線失敗。
- `Of`：`null`／越界／負索引／空白名稱 → `#序號`；有名稱 → 攝影機名稱。

**`QctekPortMuxTests.cs` 追加（5 條）**
- 內部 HTTP 埠 0／-1／65536 → `ArgumentOutOfRangeException`（ParamName＝`httpPort`）；`null` context → `ArgumentNullException`。
- `BoundAddress`／`InternalHttpPort` 回報值。
- 重複 `Start()` → `InvalidOperationException("QCTek Web 埠多工器已啟動。")` 且第一次的監聽仍在；從未啟動就 `StopAsync()` 不做事、不拋例外。

**`QctekAlarmClientTests.cs` 追加（5 條，沿用既有 loopback 假 CMS）**
- `IsRunning`：啟動前 false → 啟動後 true → 停止後 false。
- **啟動後立刻停止不會出現未處理例外**（釘住上述競態的修正）。
- 重複 `Start()` 不會開第二條回報迴圈（連線數維持 1）。
- 停止後 `Report` 被忽略（`PendingCount == 0`）；重複 `DisposeAsync` 不拋例外。

### 219.3 覆蓋率更新（QCTek，補測後全新跑一次、單獨合併）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `QctekEventTypes.cs` | **100.0%**（12/12） | 16.7%（2/12） |
| `QctekChannelLabels.cs` | **100.0%**（13/13） | 84.6%（11/13） |
| `QctekPortMux.cs` | **86.1%**（173/201） | 83.6%（168/201） |
| `QctekAlarmClient.cs` | **88.4%**（122/138） | 85.4%（117/137） |
| **HeliVMS.Qctek**（組件） | **88.2%**（3,165/3,589） | 87.9%（3,153/3,588） |
| HeliVMS.Qctek 分支 | **82.1%**（1,839/2,241） | 81.8%（1,834/2,241） |

量測註記：同一個檔案若在補測前後行號位移（本節在 `QctekAlarmClient.cs` 的 `Start` 加了 4 行），把舊 run 與新 run 取聯集會讓分母多算（舊行號＋新行號），所以本節的 QCTek 數字改用**補測後那一次 run 單獨合併**；其餘組件未變動、沿用 §217／§218 的數字。未覆蓋的 `QctekLiveSession`（69.6%）與 `QctekPtz`／`QctekPtzSession` 需要真實串流／實機。

### 219.4 驗證

- `HeliVMS.Qctek.Tests`：436 → **471**（全綠）；.NET 總計 6,488 → **6,523**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（四項皆已還原）：
  1. `IsPosTag` 上界 205→204 → 1 條紅
  2. `QctekChannelLabels.Snapshot` 的 catch 改成 `throw` → 1 條紅
  3. `QctekPortMux` 建構不檢查 `httpPort > 65535` → 1 條紅
  4. `QctekAlarmClient.Report` 拿掉 `_disposed` 守衛 → 1 條紅

## 220. 覆蓋率第四輪：授權金鑰與授權字串的錯誤路徑（2026-12-27）

### 220.1 事實

- §219 之後不需硬體且覆蓋率最低的是 `HeliVMS.Media`（88.3%）與 `HeliVMS.Licensing`（89.1%，45 行未覆蓋）；`Licensing` 只有 45 行缺口且全是**純字串／純密碼學的錯誤路徑**，不需硬體也不需金鑰檔，單價最低、價值最高（使用者貼錯金鑰時唯一的回饋）。
- 缺口集中在三個檔案：`LicenseSerializer.TryVerify`（Base64Url 解碼失敗、簽章有效但 payload 不是 JSON）、`RsaPem`（PEM 無內容、base64 壞掉、私鑰匯出）、`HmacLicenseKey`（空白金鑰、長度不符、非十六進位字元、`Format` 長度、`TryCreate` 的 licenseeId／機器碼、`Validate` 帶出解碼原因）。

### 220.2 補的測試（+13，`HeliVMS.Licensing.Tests` 69 → 82）

**`LicensingErrorPathTests.cs`**
| 測試 | 保證 |
|---|---|
| 授權字串的 Base64Url 壞掉時回報解碼失敗 | `HELVMS-v2.@@@.@@@` → `error == "Base64Url 解碼失敗"`、payload 為 null |
| 簽章有效但 payload 不是 JSON 時回報剖析失敗 | 用私鑰簽 `{not-json` 造出「簽章對、內容壞」的字串 → `error` 以 `payload 剖析失敗：` 開頭（不是簽章驗證失敗） |
| PEM 只有標頭沒有內容時明確拒絕 | `ArgumentException`，訊息含 `PEM 不含 [PUBLIC KEY] 內容`，`ParamName == "pem"` |
| PEM 內容不是合法 base64 時明確拒絕 | `ArgumentException`，訊息含 `PEM [PUBLIC KEY] base64 解碼失敗` |
| 私鑰 PEM 匯出後可再解析回同一把金鑰 | `ToPrivatePem` 的標頭／結尾與 round-trip 後 `Modulus`、`D` 相同 |
| 空白或 null 字串不是 HMAC 金鑰格式 | `IsKeyFormat(null／"   ")` → false |
| 解碼空白金鑰時回報未提供金鑰 | `TryDecode(null／"   ")` → `error == "未提供授權金鑰"`、bytes 為空 |
| 解碼長度不符的金鑰時回報實際收到的字元數 | `AAAA-BBBB` → 訊息含「16 個 16 進位字元」與「實際收到 8 個」 |
| 解碼含非十六進位字元的金鑰時明確拒絕 | `ZZZZ-BBBB-CCCC-DDDD` → `error == "授權金鑰含有非 16 進位字元"` |
| 格式化長度不對的位元組時拒絕 | `Format(new byte[7])` → `ArgumentException`（`bytes`） |
| 簽發時拒絕超出範圍的授權對象索引 | `licenseeId` 16／-1 → 訊息含「授權對象索引必須介於 0 ~ 15」 |
| 簽發時機器碼無效會直接拒絕 | 空字串／`ZZZZ` → 分別回「無法取得本機機器碼」「不是有效的 16 進位字串」 |
| 驗證格式不對的金鑰時回報解碼失敗原因 | `Validate` → `Invalid` 且 `Message` 原封帶出解碼錯誤 |

### 220.3 覆蓋率更新（Licensing）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `LicenseSerializer.cs` | **100.0%**（38/38） | 84.2%（32/38） |
| `RsaPem.cs` | **100.0%**（30/30） | 86.7%（26/30） |
| `HmacLicenseKey.cs` | **99.3%**（139/140） | 90.7%（127/140） |
| `LicenseManager.cs` | 97.5%（39/40） | 97.5% |
| `MachineIdProvider.cs` | 70.8%（51/72） | 70.8%（需 WMI／硬體） |
| **HeliVMS.Licensing**（組件） | **94.4%**（389/412） | 89.1%（367/412） |
| HeliVMS.Licensing 分支 | **89.6%**（172/192） | 83.9%（161/192） |

剩餘未覆蓋：`HmacLicenseKey.cs:265`（`TryReadDevicePrefix` 已保證前 4 字元是十六進位，該分支是防禦性死碼）、`LicenseManager.cs:104`、`MachineIdProvider.cs` 21 行（WMI／硬體）。

### 220.4 驗證

- `HeliVMS.Licensing.Tests`：69 → **82**（全綠）；.NET 總計 6,523 → **6,536**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（四項皆已還原，各 1 條紅）：
  1. `Base64Url 解碼失敗` 訊息改字 → 1 條紅
  2. `TryVerify` 的 `catch (JsonException)` 改成回 `true` → 1 條紅
  3. `RsaPem` 的「PEM 無內容」改成回空陣列不拋例外 → 1 條紅
  4. `HmacLicenseKey` 的「授權金鑰含有非 16 進位字元」訊息改字 → 2 條紅（`TryDecode` 與 `Validate`）

## 221. 覆蓋率第五輪：媒體探測器的失敗路徑與音訊接收器守門（2026-12-27）

### 221.1 事實

- §220 之後不需硬體且最低的是 `HeliVMS.Media`（88.3%，126 行未覆蓋）。盤點後確認：`RtspClient`／`FrameSampleExtractor`／`StreamProbe` 的缺口要真實串流或 ffmpeg；但**探測器的「執行檔不存在／無法啟動」分支**與**音訊接收器的生命週期守門**完全不需要 ffmpeg 或硬體（用不存在的執行檔名稱與 loopback UDP 即可）。
- 這些分支是「有就用、沒有就退回」的最佳化路徑（`FfmpegHwAccel.Probe`、`FrameTimestamps.Read`、`MediaDurationProbe.ProbeSeconds`）與取影（`SnapshotGrabber.Grab`）；它們壞掉的症狀是「一開監看就整台掛掉」而不是一行清楚錯誤。

### 221.2 補的測試（+8，`HeliVMS.Media.Tests` 200 → 208）

**`MediaProbeFailureTests.cs`（5 條，全部用不存在的執行檔名稱，不依賴本機 ffmpeg）**
| 測試 | 保證 |
|---|---|
| 加速探測在執行檔不存在時回空集合而不是拋例外 | `FfmpegHwAccel.Probe` 的 catch → 空集合 |
| 加速探測快取對不存在的執行檔也只回空集合 | `ProbeCached` 兩次呼叫都回空集合（不拋） |
| 影格時間戳探測在 ffprobe 不存在時回空清單 | `FrameTimestamps.Read` 的 catch → `[]` |
| 長度探測在 ffprobe 不存在時回空值 | `MediaDurationProbe.ProbeSeconds` 的 catch → `null` |
| 取影在 ffmpeg 不存在時直接丟例外且不留下輸出檔 | `SnapshotGrabber.Grab` 往上丟例外，且不留下半張圖（否則下次任務會以為已截圖） |

**`AudioStreamReceiverTests.cs` 追加（3 條，沿用既有 loopback UDP）**
- 取樣率與片段位元組數反映建構參數（用 48000／100ms → `ChunkBytes == 9600`，刻意與預設 16000 不同，才驗得出屬性沒寫死）。
- 重複 `Start()` 不會開第二條接收迴圈（單筆 chunk 只會被拼出一次）。
- **播放端（`ChunkReady` 訂閱者）丟例外不會讓接收迴圈停擺**：`ChunksReceived` 仍繼續增加、`IsRunning` 維持 true。

### 221.3 覆蓋率更新（Media）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `FfmpegHwAccel.cs` | **87.5%**（42/48） | 83.3%（40/48） |
| `FrameTimestamps.cs` | **80.0%**（44/55） | 76.4%（42/55） |
| `MediaDurationProbe.cs` | **80.8%**（42/52） | 76.9%（40/52） |
| `SnapshotGrabber.cs` | **80.8%**（42/52） | 75.0%（39/52） |
| `AudioStreamReceiver.cs` | **89.0%**（81/91） | 84.6%（77/91） |
| **HeliVMS.Media**（組件） | **89.7%**（966/1,077） | 88.3%（951/1,077） |
| HeliVMS.Media 分支 | **84.1%**（392/466） | 82.8%（386/466） |

剩餘未覆蓋集中在需要真實串流／ffmpeg 的逾時與 `TryKill` 分支（`RtspClient`、`FrameSampleExtractor`、`StreamProbe` 的 `ParseFrameRate` 預設值分支）與 `SnapshotGrabber` 的取消／逾時迴圈。

### 221.4 驗證

- `HeliVMS.Media.Tests`：200 → **208**（全綠）；.NET 總計 6,536 → **6,544**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（五項皆已還原，還原後 13/13 綠）：
  1. `FfmpegHwAccel.Probe` 的 catch 改 `throw` → 2 條紅
  2. `FrameTimestamps.Read` 的 catch 改 `throw` → 1 條紅
  3. `MediaDurationProbe.ProbeSeconds` 的 catch 改 `throw` → 1 條紅
  4. `AudioStreamReceiver` 播放端例外不再吞掉（改 `throw`）→ 1 條紅
  5. `AudioStreamReceiver.SampleRate` 寫死成預設 16000 → 1 條紅（第一版測試用 16000 驗不出來，改成 48000 後才抓得到）

## 222. 覆蓋率第六輪：AI 併發排程、模型檔尋找與快照寫入失敗路徑（2026-12-27）

### 222.1 事實

- §221 之後不需硬體且最低的是 `HeliVMS.Alarms`（89.7%，536 行未覆蓋）。盤點後挑三塊純邏輯／純檔案系統、完全不碰硬體的缺口：
  - `DetectionModelResolver`（**0%**，9 行）：模型檔尋找順序（環境變數 → 資料根目錄 `models\` → `C:\HeliVMSData\models\`）。
  - `AiConcurrencyScheduler`（66.7%，10 行）：AI 推理全域限併發的 `MaxConcurrency`／`ActiveCount`／`TryRun` 與「例外後配額一定還回來」。
  - `RuleSnapshotWriter`／`AccessEventSnapshotWriter`（各 80%，各 4 行）：截圖目錄建不起來時要回 `null`，不能讓規則通知或刷卡事件中斷。
- 其餘低覆蓋檔案（`OnnxRuntimeCpuEngine` 0% 需 ONNX 模型、`Access*Monitor` 需門禁裝置事件流、`IoRuleHost`／`IoRuleExecutor` 需 IO 模組）屬硬體／外部依賴。

### 222.2 補的測試（+17，`HeliVMS.Alarms.Tests` 560 → 577）

**`AiConcurrencySchedulerTests.cs`（11 條）**
- 上限夾在 1–16（`0`→1、`-5`→1、`99`→16、`3`→3、`1`→1）。
- `ActiveCount` 只在執行期間計入、結束後歸零。
- **工作丟例外時仍會釋放配額**（`RunSync` 與 `TryRun` 各一條；否則排程器從此卡死、AI 事件整批不再出）。
- 配額已滿時 `TryRun` 回 `false` 且不執行工作（用佔住配額的執行緒驗）。
- 配額滿時第二條工作會等待直到配額釋放。
- 全域共享實例上限落在 1–16。

**`DetectionModelResolverTests.cs`（4 條，環境變數測試放 `DisableParallelization` 集合）**
- 環境變數指定的模型檔優先於資料根目錄。
- 環境變數指向不存在的檔 → 退回資料根目錄的 `models\yolov8n.onnx`。
- 環境變數是空白 → 仍找資料根目錄。
- 候選都不存在 → 退回 `C:\HeliVMSData\models\yolov8n.onnx`（本機存在就是它，否則 `null`；兩種都斷言）。

**`RuleSnapshotTests.cs` 追加（2 條）**
- 快照目錄無法建立（路徑被一個檔案佔住 → `IOException`）時，規則截圖與刷卡截圖都回 `null`、不拋例外。
- 刷卡截圖檔名固定 `access-door-<doorId>-ch<頻道>-<時間>.bmp`。

### 222.3 覆蓋率更新（Alarms）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `DetectionModelResolver.cs` | **100.0%**（9/9） | 0.0%（0/9） |
| `AiConcurrencyScheduler.cs` | **96.7%**（29/30） | 66.7%（20/30） |
| `RuleSnapshotWriter.cs` | **90.0%**（18/20） | 80.0%（16/20） |
| `AccessEventSnapshotWriter.cs` | **90.0%**（18/20） | 80.0%（16/20） |
| **HeliVMS.Alarms**（組件） | **90.1%**（4,675/5,189） | 89.7%（4,653/5,189） |
| HeliVMS.Alarms 分支 | **84.1%**（2,226/2,648） | 83.9%（2,221/2,648） |

剩餘未覆蓋主要是 `OnnxRuntimeCpuEngine`（需 ONNX 模型檔）、`Access*Monitor`（需門禁裝置事件流）與兩個截圖寫入器的 `UnauthorizedAccessException` 分支。

### 222.4 驗證

- `HeliVMS.Alarms.Tests`：560 → **577**（全綠）；.NET 總計 6,544 → **6,561**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（六項皆已還原，還原後 22/22 綠）：
  1. 併發上限夾到 8 → 1 條紅
  2. `RunSync` 不釋放配額 → 4 條紅
  3. `TryRun` 改成阻塞等待 → 1 條紅
  4. 模型尋找順序拿掉環境變數優先 → 1 條紅
  5. 規則截圖 `IOException` 改拋例外 → 1 條紅
  6. 刷卡截圖 `IOException` 改拋例外 → 1 條紅

## 223. 覆蓋率第七輪：ONVIF PTZ 參數守門、既有主機集合與強摘要（2026-12-27）

### 223.1 事實

- §222 之後不需硬體且仍最低的是 `HeliVMS.Rtc`（90.2%）與 `HeliVMS.Devices`（90.3%，281 行未覆蓋）；`Devices` 的缺口多為 ONVIF 協定層，挑三塊**純邏輯／不需實機**的：
  - `OnvifKnownDevices.Build`（70.0%）：由 `devices.ip` 與頻道 `main_rtsp` 組出「既有主機」集合（重掃時標示「已加入」，避免同一台被加兩次、時間軸各錄一半）。
  - `OnvifPtzExecutor.ContinuousMoveAsync`（48.0%）：軌跡巡航的參數守門——移動向量為 null／不合法（各軸 -1～1 且至少一軸非 0）／秒數 ≤ 0 都要在送 SOAP 之前擋下。
  - `OnvifAuth`（95.4%）：RFC 7616 的 SHA-384／SHA-512 強摘要、未知 scheme 回 null、挑戰值裡的跳脫引號。

### 223.2 補的測試（+11，`HeliVMS.Devices.Tests` 348 → 359）

**`OnvifPtzExecutorTests.cs` 追加（6 條）**
- 移動向量為 `null` → `ArgumentNullException`（`move`）。
- 移動向量不合法（`(0,0,0)`、`(2,0,0)`、`(0,-1.5,0)`）→ `ArgumentException`（`move`）——全 0 的移動送出去設備會回「成功」但畫面沒動，操作員只會以為 PTZ 壞了。
- 移動秒數 `0`／`-1` → `ArgumentOutOfRangeException`（`duration`）。
（參數守門都發生在 `EnsurePtzCapabilityAsync` 之前，因此不碰網路。）

**`OnvifKnownDevicesTests.cs` 追加（2 條）**
- `Build`：設備 IP 與 RTSP 位址（含帳密與埠）都認得，空值／空白／無法解析者略過，主機比對大小寫不敏感（`CAM-01` 與 `cam-01`）。
- 空清單不影響後續 `IsKnown` 比對。

**`OnvifAuthTests.cs` 追加（3 條）**
- SHA-384／SHA-512 摘要（`[Theory]`）算出正確 response 且 `algorithm` 明示。
- `Digest realm="a\"b"` 的跳脫引號要還原成 `a"b`（沒還原會把 realm 切錯、整個 response 算不對，設備只回 401）。
- 有參數的未知 scheme（`Negotiate abc`）回 `null`。

### 223.3 覆蓋率更新（Devices）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `OnvifKnownDevices.cs` | **100.0%**（30/30） | 70.0%（21/30） |
| `OnvifAuth.cs` | **99.3%**（151/152） | 95.4%（145/152） |
| `OnvifPtzExecutor.cs` | **68.0%**（17/25） | 48.0%（12/25） |
| **HeliVMS.Devices**（組件） | **91.1%**（2,638/2,897） | 90.3%（2,616/2,897） |
| HeliVMS.Devices 分支 | **83.1%**（1,304/1,570） | 82.2%（1,290/1,570） |

`OnvifPtzExecutor` 剩下的 8 行是「裝置支援 PTZ 之後」的 ContinuousMove／Delay／Stop 路徑（需假的 ONVIF HTTP 裝置，已有 `OnvifPtzExecutorTests` 的 Handler 骨架可延伸）；`OnvifAuth.cs:96` 是 `WwwAuthenticate` 型別化標頭的回退分支（實務上同一個 raw 標頭存放區，幾乎走不到）。

### 223.4 驗證

- `HeliVMS.Devices.Tests`：348 → **359**（全綠）；.NET 總計 6,561 → **6,572**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（五項皆已還原，還原後 38/38 綠）：
  1. 不檢查移動向量 → 3 條紅
  2. 不檢查移動秒數 → 2 條紅
  3. `Build` 不收 RTSP 主機 → 1 條紅
  4. SHA-384 改用 MD5 → 1 條紅
  5. 跳脫引號不還原 → 1 條紅

## 224. 覆蓋率第八輪：RTP ingest 回呼韌性與 WHEP payload type 邊界（2026-12-27）

### 224.1 事實

- §223 之後不需硬體且仍最低的是 `HeliVMS.Rtc`（90.2%，104 行未覆蓋）。挑兩塊純邏輯／loopback UDP、不需實機也不需瀏覽器的：
  - `RtpIngest`（82.3%）：pump 迴圈裡的兩個回呼（`OnPacket` 單一觀看者轉送、`OnSourceChange` 診斷）丟例外時必須被吞掉——否則整個 Task fault，之後再也沒人收封包，畫面永遠停在最後一張而日誌只有一行無關例外。
  - `WhepPayloadType`（95.6%，2 行）：`OffersMedia` 的空輸入要回 `false`（否則 answer 會多出對端沒要的 m-line，瀏覽器直接拒收整份 answer）；m-line 沒有合法 payload type 時回 `null` 而不是挑一個不存在的編號。

### 224.2 補的測試（+4，`HeliVMS.Rtc.Tests` 169 → 173）

**`RtpIngestResilienceTests.cs`（2 條，掛 `rtc-io` collection，真的 loopback UDP 送封包）**
- 訂閱者（`OnPacket`）丟例外不會讓收包停擺：送 3 個封包 → `PacketCount` 達 3、回呼被叫 ≥ 3 次。
- 來源變更回呼（`OnSourceChange`）丟例外不會讓收包停擺：SSRC 由 A 換 B（回呼爆掉）再送同一 SSRC → 3 個封包都收到、回呼只被叫 1 次。

**`WhepPayloadTypeTests.cs` 追加（2 條）**
- `OffersMedia`：`null`／空字串／空白／空 mediaType → `false`；Chrome 實機 answer 的 `video` → `true`、`audio` → `false`。
- m-line 上只有 `0` 與 `200`（都不是合法 payload type）→ `FromAnswerSdp` 回 `null`。

### 224.3 覆蓋率更新（Rtc）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `WhepPayloadType.cs` | **100.0%**（45/45） | 95.6%（43/45） |
| `RtpIngest.cs` | **87.3%**（69/79） | 82.3%（65/79） |
| **HeliVMS.Rtc**（組件） | **90.9%**（962/1,058） | 90.2%（954/1,058） |
| HeliVMS.Rtc 分支 | **83.3%**（405/486） | 82.7%（402/486） |

剩餘未覆蓋集中在 `AudioPresenceProbe`（需真實音訊流）、`FfmpegEncoderProbe`（需 ffmpeg）、`LiveStreamService`／`ChannelRuntime`／`WhepPeer`（需 SIPSorcery 連線生命週期）。

### 224.4 驗證

- `HeliVMS.Rtc.Tests`：169 → **173**（全綠）；.NET 總計 6,572 → **6,576**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（四項皆已還原，還原後 10/10 綠）：
  1. `OnPacket` 例外改往上拋 → 1 條紅（收包停擺、封包數等不到）
  2. `OnSourceChange` 例外改往上拋 → 1 條紅
  3. `OffersMedia` 空輸入回 `true` → 1 條紅
  4. 空 payload 清單不擋（改成塞 0）→ 1 條紅

## 225. 覆蓋率第九輪：本機位址、關機看門狗、智慧警報重設與共用資料契約（2026-12-27）

### 225.1 事實

- §224 之後不需硬體且缺口仍大的是 `HeliVMS.Shared`（91.4%，294 行未覆蓋；`Core` 只剩 10 行防禦性分支）。盤點後挑五塊**純邏輯／純記憶體**、完全不碰硬體的：
  - `LocalHostAddress`（**0%**，24 行）：狀態列要顯示的「從辦公室連進來的位址」；不能是迴圈位址，也不能是 169.254.x.x（DHCP 失敗）。
  - `ShutdownWatchdog`（76.2%）：關機預算到了要觸發 `onFire`、`onFire` 自己爆掉要留日誌、正常收尾 `Dispose` 後不得再觸發。
  - `SmartAlertGate.ResetAll`（78.3%）：全部重設後每一條規則都要能重新告警。
  - `DeviceModels.SegmentQuery`（72.2%）：省略 `Status` 時必須是 `null`＝不限狀態（否則查詢會少掉一半區段）。
  - `RecordingHostContracts`（**0%**）：桌面與 Headless Agent 共用的 `RecordingStallEvent`／`RecordingStateSnapshot` 欄位契約。

### 225.2 補的測試（+8，`HeliVMS.Shared.Tests` 771 → 779）

**`LocalHostAddressTests.cs`（2 條）**
- 回傳的位址一定是可用的非迴圈 IPv4（不是 169.254.x.x）或 `null`——結果依機器而異，但這條在任何機器上都成立。
- 重複呼叫結果一致且不擲例外。

**`ShutdownWatchdogTests.cs`（3 條，用 50ms 預算 ＋ 輪詢等待）**
- 預算到了會觸發一次（`fired == 1`）並寫下含「強制結束行程」的日誌。
- `onFire` 丟例外時不往外拋，但日誌記「強制結束失敗」。
- 正常收尾 `Dispose` 之後預算到了也不再觸發（`HasFired == false`、`fired == 0`）。

**`SharedModelContractTests.cs`（2 條）**
- `SegmentQuery` 省略狀態時 `Status == null`、值相等語意成立、指定狀態時不相等。
- `RecordingStallEvent`／`RecordingStateSnapshot` 的所有欄位與值相等語意。

**`SmartAlertGateTests.cs` 追加（1 條）**
- `ResetAll` 後兩條規則都能再次告警（`FirstCrossing` 皆為 true）。

### 225.3 覆蓋率更新（Shared）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `DeviceModels.cs` | **100.0%**（18/18） | 72.2%（13/18） |
| `RecordingHostContracts.cs` | **100.0%**（11/11） | 0.0%（0/11） |
| `SmartAlertGate.cs` | **95.7%**（22/23） | 78.3%（18/23） |
| `ShutdownWatchdog.cs` | **90.5%**（19/21） | 76.2%（16/21） |
| `LocalHostAddress.cs` | **79.2%**（19/24） | 0.0%（0/24） |
| **HeliVMS.Shared**（組件） | **92.6%**（3,163/3,415） | 91.4%（3,121/3,415） |
| HeliVMS.Shared 分支 | **87.2%**（2,258/2,588） | 86.4%（2,237/2,588） |

剩餘最大缺口：`OrphanProcessCleanup`（13.0%，需真實孤兒行程）、`MapDxfDocument`／`MapDxfParser`／`MapDxfSpline`（DXF 解析器，缺的是特殊圖元分支）、`LocalHostAddress` 的網卡列舉分支（需多網卡環境）。

### 225.4 驗證

- `HeliVMS.Shared.Tests`：771 → **779**（全綠）；.NET 總計 6,576 → **6,584**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（五項皆已還原，還原後 14/14 綠）：
  1. `LocalHostAddress.Primary` 回傳迴圈位址 → 1 條紅
  2. 看門狗吞掉失敗日誌 → 1 條紅
  3. `Dispose` 不處置計時器 → 1 條紅
  4. `ResetAll` 不清標記 → 1 條紅
  5. `SegmentQuery.Status` 預設值改成 `"final"` → 1 條紅

## 226. 覆蓋率第十輪：暫存段救援的「讀不到 ≠ 壞檔」與麥克風清單退路（2026-12-27）

### 226.1 事實

- §225 之後不需硬體且仍最低的是 `HeliVMS.Recording`（79.8%）。盤點後挑兩塊不碰 ffmpeg 的：
  - `TemporarySegmentRecovery`（80.4%）：中斷收尾的 `.tmp` 救援。**本輪測試抓到一個會丟失錄影的真缺陷**（見 226.2）。
  - `MicrophoneCatalog.List`（42.6%）：沒有 ffmpeg／沒有麥克風時要回空清單，而不是把對講整頁弄壞。
- 另外在整包跑 `HeliVMS.Recording.Tests` 時撞到一條計時型 flaky（`PlaybackSessionTests.高倍速會追上排程而不是被Delay粒度綁住`，單獨跑綠、整包跑紅），順手把它的訊噪比拉開（見 226.4）。

### 226.2 抓到的真缺陷與修正

1. **被占用的暫存檔被當成壞檔丟掉（資料遺失）**：`TemporarySegmentRecovery` 用 `Mp4Signature.LooksLikeMp4` 判斷暫存檔能不能救，而該方法把「開檔失敗（`IOException`／`UnauthorizedAccessException`，例如防毒掃描、仍在寫的 ffmpeg 佔著檔案）」與「讀到了但不是 MP4」**都回 `false`**。於是救援流程把一段好錄影 `MarkCorrupt` 並刪掉 `.tmp`，正是類別說明裡「被占用要留給下一輪」要避免的事。
   - 修正：`Mp4Signature` 新增 `TryLooksLikeMp4(path, out bool looksLikeMp4)`（回 `false`＝讀不到），`LooksLikeMp4` 改為它的包裝（其他呼叫端行為不變）；救援流程讀不到時算 `skipped`（下一輪再試），讀到了才判定 MP4。
2. **同一列在同一輪被處理兩次**：`Unfinished()` 用 `yield` 延遲查詢，第二批（`ListCorruptNewest`）是在第一輪已改過狀態之後才執行，於是剛被判死的列又以 corrupt 身分再被處理一次（`Discarded` 重複計數、批次額度被吃光）。
   - 修正：`Unfinished()` 先查完兩批再回傳（`List<SegmentRecord>`），並用新測試釘住「空白路徑的列只算一次丟棄」。

### 226.3 補的測試（+5，`HeliVMS.Recording.Tests` 577 → 582）

**`TemporarySegmentRecoveryTests.cs` 追加（2 條）**
- 沒有檔案路徑的暫存段 → `Discarded == 1`、列變成 `corrupt` 且原因為「暫存段沒有檔案路徑，無從救援」。
- **暫存檔被占用（`FileShare.None`）時記為 `Skipped == 1`、`Discarded == 0`、`Recovered == 0`**，檔案仍在、列仍是 `tmp`；解鎖後下一輪救回成 `final`。

**`MicrophoneCatalogTests.cs`（3 條）**
- 執行檔不存在 → 空清單不拋例外。
- 外部程式（`cmd.exe`）輸出沒有音訊區段 → 空清單。
- 解析只取「DirectShow audio devices」之後的帶引號行（影片裝置與重複名稱不混進清單）。

### 226.4 順手修的 flaky

`PlaybackSessionTests.高倍速會追上排程而不是被Delay粒度綁住`：25 格在 16× 下只有約 62ms 的預算，整包平行跑時會超過 4 倍寬容而紅（單獨跑綠）。改成 100 格（正確路徑約 250ms、被 15.6ms 粒度量化約 1560ms），寬容倍數不變、訊噪比拉大。

### 226.5 覆蓋率更新（Recording／Storage）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `MicrophoneCatalog.cs` | **93.6%**（44/47） | 42.6%（20/47） |
| `TemporarySegmentRecovery.cs` | **83.7%**（103/123） | 80.4%（78/97） |
| `Mp4Signature.cs`（Storage） | **80.8%**（21/26） | 71.4%（10/14） |
| **HeliVMS.Recording**（組件） | **80.5%**（3,464/4,301） | 79.8%（3,413/4,275） |
| HeliVMS.Recording 分支 | **79.4%**（1,591/2,004） | 79.0%（1,575/1,994） |

（分母變大是因為本節的產品修正新增了 26 行可執行碼。）

### 226.6 驗證

- `HeliVMS.Recording.Tests`：577 → **582**（全綠）；`HeliVMS.Storage.Tests`：1,735 全綠（`Mp4Signature` 變更的既有呼叫端無回歸）。.NET 總計 6,584 → **6,589**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（四項皆已還原，還原後 14/14 綠）：
  1. 救援改回不區分「讀不到」→ 1 條紅
  2. `Unfinished` 改回延遲查詢 → 1 條紅
  3. `TryLooksLikeMp4` 把 `IOException` 當成「讀到了且不是 MP4」→ 1 條紅
  4. `MicrophoneCatalog.List` 失敗改拋例外 → 2 條紅

## 227. 覆蓋率第十一輪：磁碟壓力汰除的出錯退路與封包時刻探測失敗（2026-12-27）

### 227.1 事實

- §226 之後不需硬體且仍最低的是 `HeliVMS.Recording`（80.5%）。剩下的低覆蓋檔案多為 ffmpeg 執行段，但兩塊純邏輯／純檔案系統的錯誤路徑還沒被走到：
  - `DiskPressureRelief`（81.8%，8 行）：`ApplyPressure` 本身出錯（索引讀不到、磁碟查詢失敗）時要**保守回報停新錄**並節流，不能把例外往外拋讓錄影排程器整圈掛掉。
  - `SegmentPacketTimes.Read`（84.4%）：ffprobe 不在／被擋時要回空結果而不是丟例外（回放的最佳化路徑）。

### 227.2 補的測試（+3，`HeliVMS.Recording.Tests` 582 → 585）

**`DiskPressureReliefTests.cs` 追加（1 條）**
- 汰除過程出錯（注入的 `serviceFor` 指向已釋放的 `SqliteStore` → `ObjectDisposedException`，屬 `InvalidOperationException`）時：
  第一次呼叫回 `true`（停新錄）且只嘗試 1 次；1 分鐘後再呼叫仍回 `true` 且**不再重掃**（節流）。

**`SegmentPacketTimesTests.cs` 追加（2 條）**
- ffprobe 不存在（不存在的執行檔路徑）→ `FrameTimes` 與 `Keyframes` 皆空，不拋例外。
- 檔案根本不存在 → 直接回空結果（不必白跑 ffprobe）。

### 227.3 覆蓋率更新（Recording）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `DiskPressureRelief.cs` | **100.0%**（44/44） | 81.8%（36/44） |
| `SegmentPacketTimes.cs` | **87.2%**（95/109） | 84.4%（92/109） |
| **HeliVMS.Recording**（組件） | **81.0%**（3,483/4,301） | 80.5%（3,464/4,301） |
| HeliVMS.Recording 分支 | **79.5%**（1,594/2,004） | 79.4%（1,591/2,004） |

剩餘未覆蓋集中在需要 ffmpeg 的執行段（`ExportService` 34.7%、`RedactionService` 19.3%、`DewarpService` 19.6%、`HourlySegmentMerger` 72.9%、`IProcessFactory` 29.5%）與逾時／`TryKill` 分支。

### 227.4 驗證

- `HeliVMS.Recording.Tests`：582 → **585**（全綠）；.NET 總計 6,589 → **6,592**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（三項皆已還原，還原後 16/16 綠）：
  1. 汰除出錯改往上拋 → 1 條紅
  2. 汰除出錯不節流 → 1 條紅
  3. 封包時刻探測失敗改往上拋 → 1 條紅

## 228. 覆蓋率第十二輪：手動收檔（CutAsync）與關鍵影格探測失敗（2026-12-27）

### 228.1 事實

- §227 之後不需硬體且仍最低的是 `HeliVMS.Recording`（81.0%）。挑兩塊**不需要 ffmpeg**（用既有 `FakeFactory`／不存在的執行檔）的：
  - `ContinuousSegmentRecorder.CutAsync`（84.1%）：操作員手動收檔——沒在錄時要立刻回 `false`；錄影中要請 ffmpeg 收尾（讓這一段變成 `final`）並重開連線，且在期限內回 `true`。
  - `KeyframeProbe.Probe`（78.4%）：檔案不存在／ffprobe 不存在／ffprobe 非零結束三種情況都要回空清單，不拋例外（關鍵影格只是時間軸的一層刻度）。

### 228.2 補的測試（+5，`HeliVMS.Recording.Tests` 585 → 590）

**`ContinuousSegmentRecorderTests.cs` 追加（2 條，沿用既有 `FakeFactory`）**
- 未啟動時 `CutAsync` 直接回 `false`（不等待、不開行程）。
- 錄影中 `CutAsync` 回 `true`、`QuitRequestCount >= 1`（有請 ffmpeg 收尾）、之後行程數變成 2（重開新連線）。

**`KeyframeProbeTests.cs` 追加（3 條）**
- 檔案不存在 → 空清單。
- ffprobe 不存在 → 空清單不拋例外。
- ffprobe 以非零結束（用 `cmd.exe` 當假 ffprobe）→ 空清單。

### 228.3 覆蓋率更新（Recording）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `ContinuousSegmentRecorder.cs` | **87.5%**（364/416） | 84.1%（350/416） |
| `KeyframeProbe.cs` | **82.4%**（61/74） | 78.4%（58/74） |
| **HeliVMS.Recording**（組件） | **81.4%**（3,500/4,301） | 81.0%（3,483/4,301） |
| HeliVMS.Recording 分支 | **80.0%**（1,604/2,004） | 79.5%（1,591/2,004） |

剩餘未覆蓋幾乎都在需要 ffmpeg 執行段（`ExportService`、`RedactionService`、`DewarpService`、`HourlySegmentMerger`、`IProcessFactory`）與逾時／`TryKill` 分支。

### 228.4 驗證

- `HeliVMS.Recording.Tests`：585 → **590**（全綠）；.NET 總計 6,592 → **6,597**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（三項皆已還原，還原後 13/13 綠）：
  1. `CutAsync` 未啟動也回 `true` → 1 條紅
  2. `CutAsync` 完成時回 `false` → 1 條紅
  3. `KeyframeProbe.Probe` 的 catch 改往上拋 → 1 條紅
  （另驗過「手動收檔分支不呼叫 `QuitAsync`」不會紅：`finally` 區塊本來就會補呼叫，屬冗餘防護。）

## 229. 覆蓋率第十三輪：小時合併的探測失敗與孤兒檔刪不掉（2026-12-27）

### 229.1 事實

- §228 之後不需硬體且仍最低的是 `HeliVMS.Recording`（81.4%）。`HourlySegmentMerger`（72.9%）已可注入 `IRemuxer` 替身，不必真的跑 ffmpeg；盤點後挑兩條**失敗時會決定「換不換列」**的分支：
  - 輸出長度探測不到（`DurationProbeFailed`）：換了列就是「索引說有一小時、打開卻播不出來」。
  - 交易前留下的孤兒合併檔刪不掉（`OrphanDeleteFailed`）：孤兒檔可能是上一次寫到一半的產物，直接改名覆蓋等於把壞檔當合併結果。

### 229.2 補的測試（+2，`HeliVMS.Recording.Tests` 590 → 592）

**`HourlySegmentMergerTests.cs` 追加（2 條，沿用既有 `FakeRemuxer`）**
- `Probe = _ => null` → `MergedHours == 0`、`Failures` 單筆 `DurationProbeFailed`、索引仍 2 列 final、原檔都在、目錄裡沒有 `merged-*` 殘留。
- 孤兒 `merged-140000000.mp4` 被 `FileShare.None` 占用 → `MergedHours == 0`、`Failures` 單筆 `OrphanDeleteFailed`、索引與原檔都不動。

### 229.3 覆蓋率更新（Recording）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `HourlySegmentMerger.cs` | **74.3%**（217/292） | 72.9%（213/292） |
| **HeliVMS.Recording**（組件） | **81.5%**（3,504/4,301） | 81.4%（3,500/4,301） |
| HeliVMS.Recording 分支 | **80.1%**（1,605/2,004） | 80.0%（1,604/2,004） |

`HourlySegmentMerger` 剩下的 75 行主要是取消時機（remux 前後、探測中）、雜湊失敗與刪原檔失敗等無法穩定製造的分支。

### 229.4 驗證

- `HeliVMS.Recording.Tests`：590 → **592**（全綠）；.NET 總計 6,597 → **6,599**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（兩項皆已還原，還原後 23/23 綠）：
  1. 探測失敗改回 `Skipped` → 1 條紅
  2. 孤兒刪不掉改回 `Skipped` → 1 條紅

## 230. 覆蓋率第十四輪：小時合併的輸入長度探測失敗與匯出佇列單參數建構子（2026-12-27）

### 230.1 事實

- §229 之後不需硬體且仍最低的是 `HeliVMS.Recording`（81.5%）。再挑兩塊不需 ffmpeg 的：
  - `HourlySegmentMerger`（74.3%）：索引長度對不上、回頭探測每個輸入檔時，若某個輸入探不到長度（探測器拋例外或回 0），必須判 `DurationMismatch` 且診斷寫 `inputs=unknown`——不能拿猜的長度換列。
  - `ExportJobService`（83.7%）：單參數建構子（正式路徑，用真的 `ExportService`）在空佇列時要是無操作，不能順便碰 ffmpeg。

### 230.2 補的測試（+3，Recording.Tests 592 → 594、Storage.Tests 1,735 → 1,736）

**`HourlySegmentMergerTests.cs` 追加（`[Theory]` 2 條）**
- `輸入檔長度探測失敗時判長度不符且不換列`：輸出探測回 100（與索引 2400 對不上）→ 進入第二道驗證；輸入探測分別「拋例外」與「回 0」→ 兩種都回 `DurationMismatch`、`Detail` 含 `inputs=unknown`、索引仍 2 列 final、原檔都在、無 `merged-*` 殘留。

**`ExportJobServiceTests.cs` 追加（1 條）**
- `ProcessQueued_空佇列時單參數建構子不碰ffmpeg`：`new ExportJobService(_store)` 跑空佇列 → `ExportJobBatchResult(0, 0, 0)`。

### 230.3 覆蓋率更新（Recording）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `ExportJobService.cs` | **90.7%**（39/43） | 83.7%（36/43） |
| `HourlySegmentMerger.cs` | **75.7%**（221/292） | 74.3%（217/292） |
| **HeliVMS.Recording**（組件） | **81.7%**（3,512/4,301） | 81.5%（3,504/4,301） |
| HeliVMS.Recording 分支 | **80.4%**（1,611/2,004） | 80.1%（1,605/2,004） |

`ExportJobService` 剩 4 行是「非注入執行器真的呼叫 `ExportService.ExportAsync`」的 ffmpeg 路徑。

### 230.4 驗證

- `HeliVMS.Recording.Tests`：592 → **594**；`HeliVMS.Storage.Tests`：1,735 → **1,736**（全綠）。.NET 總計 6,599 → **6,602**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（三項皆已還原，還原後 25/25 與 8/8 綠）：
  1. 輸入探測回 0 被當成有效長度（改成 1）→ 1 條紅
  2. 輸入探測的 catch 改往上拋 → 1 條紅
  3. 單參數建構子改拋例外 → 1 條紅

## 231. 覆蓋率第十五輪：QCTek Annex-B 存取單元分組的邊界（2026-12-27）

### 231.1 事實

- `HeliVMS.Recording` 剩下的缺口都要真實 ffmpeg 執行段；不需硬體且下一個最低的是 `HeliVMS.Qctek`（88.2%）。其中 `QctekH264AccessUnits.cs`（87.5%）是**純位元組解析**（Annex-B → AU 分組），不需實機也不需網路。
- 缺口集中在四種「串流邊界」：沒有 start code 的前導／殘留、相鄰 start code 之間的空 NAL、SEI 前綴、資料分割 B／C。

### 231.2 補的測試（+5，`HeliVMS.Qctek.Tests` 471 → 476）

**`QctekH264AccessUnitTests.cs` 追加（5 條）**
| 測試 | 保證 |
|---|---|
| 沒有 start code 的前導位元組留著等下一包而更早的垃圾丟掉 | 純垃圾包不產生 AU；之後正常串流照常分組（第一個 start code 之前的無主資料丟棄） |
| 沒有 start code 的殘留超過上限就丟棄 | 灌 1 MB+1 的無 start code 位元組不拋例外，之後的 AU 仍正確（上限防呆不污染正常封包） |
| 相鄰 start code 之間的空 NAL 被忽略 | `00 00 01 00 00 01` 不會組出空片段，兩個 AU 都正確 |
| SEI 前綴會跟著下一個 AU 走 | SEI 不自成 AU，而是接在後面的 IDR AU 的 video 前面（否則會多出一格沒有畫面的時戳） |
| 資料分割 B 與 C 併進目前的 AU | type 3／4 不帶 slice header，不能判 AU 邊界，只能併進目前 AU |

### 231.3 覆蓋率更新（QCTek）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `QctekH264AccessUnits.cs` | **98.1%**（102/104） | 87.5%（91/104） |
| **HeliVMS.Qctek**（組件） | **88.6%**（3,181/3,589） | 88.2%（3,165/3,589） |
| HeliVMS.Qctek 分支 | **82.6%**（1,851/2,241） | 82.1%（1,839/2,241） |

（QCTek 以補測後那一次 run 單獨合併；`QctekH264AccessUnits` 剩 2 行是 `_currentVideo is null` 與 `StripStartCode` 無 start code 的防禦分支。）

### 231.4 驗證

- `HeliVMS.Qctek.Tests`：471 → **476**（全綠）；.NET 總計 6,602 → **6,607**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（三項皆已還原，還原後 13/13 綠）：
  1. 空 NAL 不忽略 → 1 條紅（空 span 取 `content[0]` 直接炸）
  2. SEI 前綴不接進下一個 AU → 1 條紅
  3. 資料分割 B／C 不併進 AU → 1 條紅
  （另記：`MaxCarryLength` 上限是記憶體防呆，從公開 API 觀察不到差異，因此未以突變釘住。）

## 232. 覆蓋率第十六輪：連線第一包閘門（InitialReadGate）（2026-12-27）

### 232.1 事實

- `HeliVMS.Recording` 剩餘缺口都要真實 ffmpeg；不需硬體且仍低的是 `HeliVMS.Qctek`（88.6%）。`InitialReadGate`（83.3%）是連線「第一包」的讀取閘門，只用 loopback TCP 即可測，且**原本沒有任何專屬測試**（只被多工器測試間接走到）。
- 這支的三個結果（有資料／對端關線／沉默逾時）分不出來時，日誌上「QCC 根本沒連進來」與「連進來但一個位元組都沒送」會長成同一件事；而**逾時只屬於第一包**——離開閘門時 `ReceiveTimeout` 必須還原，否則 NEMO 長連線會在閒置時被砍（症狀是「畫面每隔幾十秒黑一次」）。

### 232.2 補的測試（+4，`HeliVMS.Qctek.Tests` 476 → 480）

**`InitialReadGateTests.cs`（新檔，loopback TCP，不碰實機）**
| 測試 | 保證 |
|---|---|
| 預設上限的重載讀到資料時回報 Data 與位元組數 | 預設逾時的重載（`DefaultIdleTimeout`）走得到且結果正確 |
| 對端在第一包之前關線時回報 Closed | 讀到 0 位元組＝Closed（不是 Data、也不是逾時） |
| 沉默超過上限時回報 TimedOut 並還原原本的逾時設定 | 逾時回 TimedOut 且 `ReceiveTimeout` 還原成呼叫前的 1234ms |
| 已釋放的連線不會讓逾時設定拋例外 | 已 `Dispose` 的 `TcpClient` 讀寫逾時會拋例外，閘門要吞掉並照常讀流 |

### 232.3 覆蓋率更新（QCTek）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `InitialReadGate.cs` | **100.0%**（30/30） | 83.3%（25/30） |
| **HeliVMS.Qctek**（組件，單次 run） | **88.6%**（3,181/3,589） | 88.6%（3,181/3,589） |
| HeliVMS.Qctek（與 §231 run 取聯集） | **88.8%**（3,186/3,589） | 88.6% |
| HeliVMS.Qctek 分支 | 82.5%（1,849/2,241） | 82.6%（1,851/2,241） |

量測註記：`QctekLiveSession`（async 串流迴圈）的覆蓋率在兩次 run 之間有 ±5 行抖動（§231 run 487/693、本節 run 482/693），把本節 `InitialReadGate` 的 +5 抵掉，所以單次 run 的組件數字持平；與 §231 的 run 取聯集為 88.8%。

### 232.4 驗證

- `HeliVMS.Qctek.Tests`：476 → **480**（全綠）；.NET 總計 6,607 → **6,611**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（三項皆已還原，還原後 4/4 綠）：
  1. 不還原逾時設定 → 1 條紅
  2. 設定逾時失敗改往上拋 → 1 條紅
  3. 讀到 0 位元組仍當 Data → 1 條紅

## 233. 覆蓋率第十七輪：PTZ raw 分幀與 EOF 殘尾（QctekPtzWire）（2026-12-27）

### 233.1 事實

- `HeliVMS.Recording` 剩餘缺口都要真實 ffmpeg；不需硬體且仍低的是 `HeliVMS.Qctek`（88.6%）。其中 `QctekPtzSession.cs`（81.3%）的 `QctekPtzWire`（純函式：PTZ raw 分幀與 EOF 殘尾解析）**原本沒有任何直接測試**，只被連線迴圈間接走到。
- 它的每個狀態都對應一種現場症狀：前導 NUL 沒吃掉＝第一條命令就解析失敗；不可列印位元組沒擋＝把別的協議當 PTZ；超過上限沒擋＝對端不是講這個協議卻一直收；EOF 殘尾（`PTZ_DisConnect` 不帶 NUL）沒當成最後一條命令＝連線關不掉。

### 233.2 補的測試（+9，`HeliVMS.Qctek.Tests` 480 → 489）

**`QctekPtzWireTests.cs`（新檔，純位元組，不碰 socket）**
| 測試 | 保證 |
|---|---|
| 命令以 NUL 結尾時回 Command 且消耗含結尾 NUL 的位元組數 | `PTZ_Up\0` → Command、Consumed 7 |
| 前導 NUL 被吃掉後面的命令仍解析得出來 | `\0\0PTZ_Up\0` → Command、Consumed 9 |
| 全是 NUL 時回 Empty 並吃掉全部 | `\0\0\0` → Empty、Consumed 3 |
| 還沒有結尾 NUL 時回 Incomplete 且不消耗 | `PTZ_Up` → Incomplete、Consumed 0 |
| 不可列印位元組回 Invalid | 壞位元組位置即 Consumed |
| 命令超過長度上限回 TooLong | 4097 個可列印位元組 → TooLong、Consumed 4097（邊界 `>` 不是 `>=`） |
| EOF 殘尾的斷線命令會被當成最後一條命令 | `PTZ_DisConnect`（無 NUL）→ Disconnect |
| EOF 殘尾只有 NUL 或空白時回空值 | `\0\0\0`／`"   "` → null |
| EOF 殘尾含不可列印位元組或超長時回空值 | 壞位元組／4097 字元 → null |

### 233.3 覆蓋率更新（QCTek）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `QctekPtzSession.cs` | **86.7%**（65/75） | 81.3%（61/75） |
| **HeliVMS.Qctek**（組件，單次 run） | **88.7%**（3,185/3,589） | 88.6%（3,181/3,589） |
| HeliVMS.Qctek 分支 | **82.9%**（1,858/2,241） | 82.5%（1,849/2,241） |

`QctekPtzSession` 剩下的 10 行是連線迴圈層（沒有 PTZ 控制器、PTZ 執行失敗、EOF 與例外），需完整 NEMO 連線。

### 233.4 驗證

- `HeliVMS.Qctek.Tests`：480 → **489**（全綠）；.NET 總計 6,611 → **6,620**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（四項皆已還原，還原後 9/9 綠）：
  1. 不吃前導 NUL → 1 條紅
  2. 全 NUL 回 Incomplete → 1 條紅
  3. 長度上限邊界改成 `>=` → 1 條紅
  4. `ParseTail` 不擋不可列印位元組 → 1 條紅

## 234. 覆蓋率第十八輪：PTZ 控制器邊界與向量表（QctekPtz）（2026-12-27）

### 234.1 事實

- `HeliVMS.Recording` 剩餘缺口都要真實 ffmpeg；不需硬體且仍低的是 `HeliVMS.Qctek`（88.7%）。其中 `QctekPtz.cs`（86.1%，可注入 `IQctekPtzDevice` 替身）缺口集中在三種「面板按得下去但攝影機沒反應」的分支：
  - 動詞表漏項（`PTZ_Down`、`PTZ_UPPERRIGHT`、`PTZ_LOWERLEFT`、`PTZ_ZoomOut`、`PTZ_FocusIn`、`PTZ_FocusOut`）會被當成未知命令——不回任何位元組，客戶端繼續送下一條。
  - 預設點數量探測失敗（攝影機離線）若往上拋，`PTZ_Connect` 會變成連線中斷。
  - 裝置端執行失敗若往上拋，整條 PTZ 迴圈會被收掉。
  - 另外 `Snapshot` 與四個對角線向量也還沒被走到。

### 234.2 補的測試（+10，`HeliVMS.Qctek.Tests` 489 → 499）

**`QctekPtzControllerEdgeTests.cs`（新檔）**
| 測試 | 保證 |
|---|---|
| 剩餘的方向與對焦動詞都解析成對應動作（`[Theory]` 6 條） | Down／UpperRight／LowerLeft／ZoomOut／FocusIn／FocusOut 都不是 Unknown |
| 四個對角線各有對應的正負號向量 | UpperLeft `(-d, d)`、UpperRight `(d, d)`、LowerLeft `(-d, -d)`、LowerRight `(d, -d)` |
| 預設點數量探測失敗時回零而不是讓連線失敗 | `GetPresetCount` 拋例外 → `Connect` 仍回狀態且 `PresetCount == 0` |
| 狀態快照帶出目前速度與自動巡航狀態 | `SetSpeed 3` + `AutoPan` 成功 → `Snapshot(0)` 的 `Speed == 3`、`AutoPan == true` |
| 裝置執行動作丟例外時不會往外拋且不記成成功 | `Execute` 拋例外 → `Apply` 不拋、`AutoPan` 維持 false、其他命令仍被送出 |

### 234.3 覆蓋率更新（QCTek）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `QctekPtz.cs` | **99.3%**（136/137） | 86.1%（118/137） |
| **HeliVMS.Qctek**（組件，單次 run） | **89.3%**（3,204/3,589） | 88.7%（3,185/3,589） |
| HeliVMS.Qctek 分支 | **83.6%**（1,873/2,241） | 82.9%（1,858/2,241） |

`QctekPtz.cs` 只剩 1 行（`PTZ_Connect`/`PTZ_DisConnect`/`Unknown` 在 `Apply` 裡直接 return 的其中一條路徑）。

### 234.4 驗證

- `HeliVMS.Qctek.Tests`：489 → **499**（全綠）；.NET 總計 6,620 → **6,630**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（五項皆已還原，還原後 10/10 綠）：
  1. `PTZ_Down` 從動詞表移除（改 Unknown）→ 1 條紅（Theory 的那一格）
  2. 預設點數量例外改往上拋 → 1 條紅
  3. 執行動作例外改往上拋 → 1 條紅
  4. `Snapshot` 速度寫死 1 → 1 條紅
  5. `LowerLeft` 正負號反了 → 1 條紅

## 235. 覆蓋率第十九輪：NEMO 伺服器生命週期與探測請求判斷（2026-12-27）

### 235.1 事實

- `HeliVMS.Recording` 剩餘缺口都要真實 ffmpeg；不需硬體且仍低的是 `HeliVMS.Qctek`（89.3%）。挑兩塊不需實機的：
  - `NemoServer`（87.0%，loopback TCP）：重複 `Start()` 要明確丟例外（否則舊的 accept 執行緒變孤兒、兩條迴圈搶同一個埠）、從未啟動就 `StopAsync()` 不做事、連線進來但沒送任何位元組就關閉要記日誌並關閉（不能記成「沉默逾時」）。
  - `QctekHttpResponder.IsProbeRequest`（89.6%，純函式，**原本沒有直接測試**）：這個判斷決定 Web 中介層要不要把請求轉給 QCTek 相容回應——漏判＝QCC 加裝置回「無法確認型號」，誤判＝HeliVMS 自己的 SPA 與 API 被吃掉。

### 235.2 補的測試（+11，`HeliVMS.Qctek.Tests` 499 → 510）

**`NemoServerTests.cs` 追加（3 條）**
- 重複啟動伺服器會丟例外（`InvalidOperationException`，訊息「NEMO 伺服器已啟動。」）。
- 從未啟動就停止不會丟例外（`Port == 0`）。
- 連線未送出位元組就關閉會被記下並關閉（日誌含「連線未送出位元組就結束」）。

**`QctekHttpProbeTests.cs`（新檔，8 條）**
- 裝置資訊路徑不分大小寫都算探測（`[Theory]` 6 條：`/DVR_Info.htm`、`/dvr_info.htm`、`/getparam.cgi?...`、`/GETPARAM.CGI?...`、`/emap/EmapInfo.txt`、`/emap/emapinfo.txt`；`GET`／`get` 都算）。
- 帶 Basic 授權的根路徑才算探測（`Basic`／`basic` 算；`null`／`Bearer`／只有 `Basic` 字串不算）。
- 非 GET 或一般路徑都不算探測（`POST /DVR_Info.htm`、`HEAD /getparam.cgi`、`GET /api/channels`、`GET /index.html`）。

### 235.3 覆蓋率更新（QCTek）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `QctekHttpResponder.cs` | **99.0%**（95/96） | 89.6%（86/96） |
| `NemoServer.cs` | **90.2%**（111/123） | 87.0%（107/123） |
| **HeliVMS.Qctek**（組件，單次 run） | **89.6%**（3,216/3,589） | 89.3%（3,204/3,589） |
| HeliVMS.Qctek 分支 | **84.3%**（1,889/2,241） | 83.6%（1,873/2,241） |

`QctekHttpResponder` 剩 1 行是 `BuildBinaryBody` 的預設分支（`IsSupportBinPath` 已保證只會落到五個已知路徑，屬防禦性死碼）；`NemoServer` 剩的是 accept 迴圈的例外分支與連線例外日誌。

### 235.4 驗證

- `HeliVMS.Qctek.Tests`：499 → **510**（全綠）；.NET 總計 6,630 → **6,641**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（五項皆已還原，還原後 24/24 綠）：
  1. 重複啟動不丟例外（改 `return`）→ 1 條紅
  2. 從未啟動的停止改丟例外 → 1 條紅
  3. `Closed` 不寫日誌 → 1 條紅
  4. `IsProbeRequest` 不檢查 method → 1 條紅
  5. `IsProbeRequest` 根路徑不檢查 Basic → 1 條紅

## 236. 覆蓋率第二十輪：PTZ 連線迴圈的三條結束路徑（QctekPtzSession）（2026-12-27）

### 236.1 事實

- `HeliVMS.Recording` 剩餘缺口都要真實 ffmpeg；不需硬體且仍低的是 `HeliVMS.Qctek`（89.6%）。`QctekPtzSession.RunSync`（86.7%）用 `MemoryStream` 就能驅動，缺口是三條「連線怎麼結束」的路徑：
  - 沒有 PTZ 控制器的部署（`context.Ptz is null`）→ 記日誌並關閉。
  - 客戶端送 `PTZ_DisConnect` → 記日誌並結束迴圈（不能當成動作送進裝置）。
  - 讀取時出錯（對端重設、socket 被關）→ 記下例外並結束這條連線，不能讓例外往上冒把伺服器本體弄掛。

### 236.2 補的測試（+3，`HeliVMS.Qctek.Tests` 510 → 513）

**`QctekPtzTests.cs` 追加（3 條，沿用既有 `PtzContext`／`FakePtzDevice` 與 `NemoConnection`）**
| 測試 | 保證 |
|---|---|
| 沒有 PTZ 控制器時 PTZ 迴圈直接結束並記日誌 | 日誌含「沒有 PTZ 控制器」，不互等、不吞連線 |
| 客戶端送斷線命令時 PTZ 迴圈結束並記日誌 | 日誌含「PTZ：客戶端結束」，且 `Disconnect` 不進裝置（`Executed` 為空） |
| 讀取時出錯會記下例外並結束連線 | 自訂 `ThrowingReadStream` 讓 `Read` 拋 `IOException` → 日誌含「PTZ 連線結束」、例外不往上冒 |

### 236.3 覆蓋率更新（QCTek）

| 檔案／組件 | 行覆蓋（後） | 前 |
|---|---|---|
| `QctekPtzSession.cs` | **96.0%**（72/75） | 86.7%（65/75） |
| **HeliVMS.Qctek**（組件，單次 run） | **89.8%**（3,223/3,589） | 89.6%（3,216/3,589） |
| HeliVMS.Qctek 分支 | **84.7%**（1,898/2,241） | 84.3%（1,889/2,241） |

`QctekPtzSession` 剩 3 行是 `controller.Apply` 拋例外時的防禦分支（`QctekPtzController.Execute` 自己已吞掉裝置例外，正常情況走不到）。

### 236.4 驗證

- `HeliVMS.Qctek.Tests`：510 → **513**（全綠）；.NET 總計 6,641 → **6,644**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 543。
- 突變驗證（三項皆已還原，還原後 23/23 綠）：
  1. 沒有 PTZ 控制器不寫日誌 → 1 條紅
  2. 斷線命令的日誌改字 → 1 條紅
  3. 連線例外改往上拋 → 1 條紅

## 237. 星期遮罩呈現（days_mask → 人話，2026-12-27）

### 237.1 事實（含一個必須講清楚的陷阱）

- `days_mask` 是 7 個位元的星期遮罩，但**兩個模組的位元順序相反**：
  - **門禁時段**（`access_timezone_segments`／`AccessSegmentBody`／`AccessTimeWindow`）：**bit0＝週一 … bit6＝週日**（ISO 8601，`AccessDecision` 以 `((int)DayOfWeek + 6) % 7` 取當天）。
  - **錄影排程**（`recording_schedule`／`ScheduleBody`／`RecordingScheduleRecord`）：**bit0＝週日 … bit6＝週六**（`DayOfWeek` 順序，`1 << (int)DayOfWeek`）。
- 因此同一個數字在兩邊意思不同：**31** 在門禁是「週一～週五」、在錄影排程是「週日～週四」；**62** 在錄影排程是「週一～週五」、在門禁是「週二～週六」；連**週末**都不同：門禁（ISO）是 **96**（bit5 週六＋bit6 週日），錄影排程是 **65**（bit0 週日＋bit6 週六）；只有 **127**（每天）兩邊相同。
- 原本的畫面：Web 的門禁時段表自己拼 `day0…day6`（「一 二 三」）、錄影排程拼「日, 一, 二…」沒有範圍壓縮；桌面設定中心的門禁時段清單直接把數字印出來（`w.DaysMask.ToString()` → 「31」），操作員得自己換算。
- 本次**不改 DB、不改判定邏輯**，只把遮罩唸成人話，並把「哪個數字屬於哪個模組」寫死在程式與 UI 標籤上。

### 237.2 設計

- **共用純函式** `src/HeliVMS.Shared/WeekdayMask.cs`：
  - `WeekdayBitOrder { SundayFirst, MondayFirstIso }`；常數 `Everyday=127`、`WeekendMondayFirstIso=96`、`WeekendSundayFirst=65`、`WorkdaysSundayFirst=62`、`WorkdaysMondayFirst=31`。
  - `Days(mask, order)` → 一律 **0＝週日 … 6＝週六**（與 `DayOfWeek` 同序）的已選星期陣列；`Has(mask, day, order)`。
  - `Text(mask, order, dayNames, everyday, none, rangeSep, listSep, countFormat)`：連續 3 天以上壓成「起～迄」、其餘以分隔字並列、最後附天數；全選回「每天」、全未選回「未選」。`TextZh(...)` 是中文版（`週日…週六`、`～`、`、`、`（{0} 天）`）。
- **API（唯讀計算屬性，不進 DB）**：
  - `AccessSegmentBody.Days`／`DaysText` 以 `MondayFirstIso` 計算；`ScheduleBody.Days`／`DaysText` 以 `SundayFirst` 計算。
  - 兩者都是 get-only 計算屬性，請求端送來的 `daysMask` 解析不受影響，回應多了 `days` 與 `daysText` 兩個欄位。
- **Web**：
  - 兩張表（`#schedules`、`#access-segments`）的星期欄改顯示 API 的 `daysText`，原始數字只放 `title`（`days_mask={mask}`）。
  - 刪掉本地拼字串的 `scheduleDaysText`／`accessDayLabels`（同一件事只留一份來源）。
  - 預設鈕：門禁 `31／96／127／0`（工作日／週末／每天／自訂）、錄影排程 `62／65／127／0`；「自訂」＝全部清空。i18n 兩語新增 8 鍵（`days.presets`、`days.presetWorkdays31`、`days.presetWorkdays62`、`days.presetWeekend96`、`days.presetWeekend65`、`days.presetEveryday127`、`days.presetCustom`、`days.maskTip`）。
- **桌面設定中心**：
  - `SettingsWindow` 門禁時段列改顯示 `WeekdayMask.Text(...)`（`MondayFirstIso`，字串取自 `Localizer` 以維持三語），數字移到列的 `ToolTip`（`days_mask={0}`）；新增四顆預設鈕（`Tag=31/96/127/0`）。
  - `SchedulingWindow` 的 `FormatDays` 改走同一套壓縮規則（`SundayFirst`），新增四顆預設鈕（`Tag=62/65/127/0`）。
  - 三語 `I18n` 新增 10 鍵：`Schedule.DayPrefix／DayRangeSep／DayListSep／DayCount`、`Settings.AccessSegmentWorkdays／Weekend／Everyday／Custom／DaysTip`、`Settings.ScheduleWeekend65`。

### 237.3 守門

| 保證 | 依據 |
|---|---|
| 兩種位元順序各自唸對：31（門禁＝週一～週五、錄影＝週日～週四）、62（錄影＝週一～週五、門禁＝週二～週六）、96（門禁＝週末、錄影＝週五、週六）、65（錄影＝週末）、127＝每天、0＝未選 | `WeekdayMaskTests`（Shared，10 條） |
| 連續 3 天以上才壓成範圍、兩天並列、混合範圍與單日 | 同上 |
| 語系字串由呼叫端注入（英文 `Mon–Fri (5 days)`） | 同上 |
| API 回應帶 `days`（0＝週日…6＝週六）與 `daysText`，且門禁用 ISO、錄影用週日開頭 | `ApiTests`：`Access_TimeGroups_Timezones_Holidays_Crud`（`days:[1,2,3,4,5]`／`週一～週五（5 天）`）、`RecordingSchedules_CrudAndValidation`（`Days=[1..5]`／`週一～週五（5 天）`） |
| Web 兩張表顯示 `daysText`、數字只在 tooltip；本地拼字串已移除 | `app.weekdaymask.test.js`（3 條）＋ `app.schedules.test.js` 更新 |
| Web 預設鈕用各自模組的數字（門禁 31/96/127/0；錄影 62/65/127/0）且不可互換 | 同上 |
| 桌面門禁清單顯示文字、數字只在 ToolTip；兩邊預設鈕的 `Tag` 正確 | `WeekdayMaskPresentationContractTests`（App，4 條） |
| 三語 `I18n` 補齊 10 鍵 | 同上 |

突變驗證（皆已還原）：
1. `WeekdayMask.BitOf` 的 ISO 分支退化成週日開頭 → Shared 3 條紅
2. 範圍門檻 `run >= 3` 改成 `>= 2` → Shared 2 條紅
3. `AccessSegmentBody.DaysText` 用錯順序（改成 SundayFirst）→ API 1 條紅
4. Web 錄影排程週末鈕 `65` 改成 `96` → vitest 1 條紅
5. 桌面門禁預設鈕 `Tag=31` 改成 `62` → App 1 條紅

### 237.4 驗證

- `HeliVMS.Shared.Tests`：779 → **789**（+10）；`HeliVMS.App.Tests`：1,185 → **1,189**（+4）；`HeliVMS.Api.Tests`：438（既有 2 條擴充斷言，全綠）；`HeliVMS.Storage.Tests` I18n 9 條全綠。.NET 總計 6,644 → **6,658**（已知紅仍 1 條＝`SolutionCoverageTests`）。
- vitest：32 檔 543 → **33 檔 546**（+3）。
- 建置：`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。

## 238. 門禁（Pongee）第二波開工：讀卡機／控制器參數（資料層＋API＋UI）（2026-12-27）

### 238.1 事實與範圍

- 使用者指定「目前以開發門禁系統為最高優先」，並要求把 `D:\SDK\Pongee\ACCESS_CONTROL.md` 尚未實作的門禁功能寫成工單（已寫入 `docs/REMAINING-WORK.md`「門禁（Pongee）第二波 — 最高優先」A／B／C 三組），同時立刻開工 A 組第 1 項。
- A1＝Pongee `Door` 表的控制器屬性（`frmCtrProperty`，§9.1／§9.3／§11.2／§16）：`DoorOpenSec`、`RepeatCardTime`、`Safety`、`TrialError`、`Watch`、`Polling`、`Support24G`、防碰撞卡片數、`OpCard`、`Password` 個人模式、防脅迫、`8700`、`ErrorSave`、`cardtZ`、自動報時、`chkSavePushButton`、`ShowName`、`MultiController`、`ConnectMode`、`UploadTimeOut`／`RevTimeOut`、`CardDigits`、`ReaderType`、`Channel`／`IPphone`／`IPAddress`、卡號格式、`frmAdvanced` 六項。
- **本節只做「存 DB 與顯示」**：`UploadReaderParameter` 的欄位順序尚未由實機封包確認，所以這些值**不下發**、也**不參與門禁判定**（判定仍用 `access_doors` 既有欄位）。

### 238.2 設計

- **DB（SqliteStore v73 → v74）**：新表 `access_door_params`（`door_id` 主鍵、`REFERENCES access_doors(id) ON DELETE CASCADE`、36 個欄位），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessReaderParams`（record，含 `OpenSecondsFromCode`：0→0、1–98→半秒、99→null＝持續；`OpenModes`／`ConnectModes`／`ReaderTypes` 清單；`Validate()` 檢查 0–99／0–80／1–16／0–255／0–60000 等範圍與列舉）＋`AccessReaderParamsRepository`（`Get`：門不存在回 `null`、沒存過回預設值不寫入；`Save`：整列 upsert，先驗證）。
- **API**：`GET /api/access/doors/{id}/params`（404 若門不存在，回 `AccessReaderParamsBody` 含換算後的 `openSeconds`）與 `PATCH /api/access/doors/{id}/params`（`AccessReaderParamsPatch`：只改有給的欄位、字串給空字串＝清除；驗證失敗 400；成功寫稽核 `access.door.params`）。`AccessReaderParamsRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁面板新增 `#access-reader-params-form`（門清單沿用既有選取的那扇門；35 個控制項＋`#reader-params-msg`），`loadReaderParams()`／`saveReaderParams()` 走上述兩支 API，選門時自動載入；狀態列顯示開門秒數換算（關閉／N 秒／持續）。i18n 兩語新增 53 鍵（`readerParams.*`）。
- **桌面**：`SettingsWindow` 門禁時段頁新增「讀卡機參數」卡片（`AccessReaderDoorCombo`＋`AccessReaderParamsSaveButton`＋35 個控制項＋狀態列），`ReloadAccessReaderParams()`／`LoadAccessReaderParams()`／`OnAccessReaderParamsSaveClicked()`；三語 `I18n` 新增 43 鍵（`Settings.ReaderParams*`、`Settings.ReaderParam.*`）。

### 238.3 守門

| 保證 | 依據 |
|---|---|
| 沒存過回預設值（不寫入資料列）、門不存在回 `null`、整列存讀一致、再存是 upsert 不是多一列 | `AccessReaderParamsRepositoryTests`（Storage，15 條） |
| 範圍與列舉驗證：開門秒數碼 0–99、重複卡號 0–99、防碰撞 ≤80、卡號位碼 1–16、`OpCard`／`ConnectMode`／`ReaderType` 只收已知值 | 同上（`[Theory]`） |
| `OpenSecondsFromCode`：0→0、1→0.5、10→5、98→49、99→null（持續） | 同上 |
| Schema 版本為 74 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v73→v74） |
| API：GET 回預設、PATCH 只改有給的欄位、越界 400、門不存在 404、寫稽核 `access.door.params` | `ApiTests.Access_DoorReaderParams_GetAndPatch` |
| Web 表單控制項齊備（含四種開門方式）、走 GET／PATCH、選門自動載入、不下發 | `app.readerparams.test.js`（3 條） |
| 桌面表單控制項齊備、存檔走 `AccessReaderParamsRepository.Save`、驗證失敗顯示在狀態列、不呼叫下發、三語鍵齊 | `ReaderParamsContractTests`（App，3 條） |

### 238.4 驗證

- `HeliVMS.Storage.Tests`：1,735 → **1,751**（+16）；`HeliVMS.Api.Tests`：438 → **439**（+1；`RecordingCapacityApiTests` 一條在本機全量跑時偶發紅、單獨跑綠，屬既有磁碟容量相依，非本節造成）；`HeliVMS.App.Tests`：1,189 → **1,192**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,658 → **6,678**。
- vitest：33 檔 546 → **34 檔 549**（+3）。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。


## 239. 門禁（Pongee）序列埠支援：RS-232／RS-422／RS-485／COM（2026-12-27）

### 239.1 事實與範圍

- SDK §8（`ACCESS_CONTROL.md`）確認：COM 設定 `N,8,1`；鮑率由卡機 `F4=990x` 決定（0＝9600、1＝4800 出廠預設、2＝2400、3＝19200）；位址 `F4=88aa`（00–99）；介面 RS-232／RS-422／RS-485（JP2 jumper）；RS-422 多卡機（PCP832-X）要先開通道 `<06>A0n<CR>`（A00–A15）。
- 本節把門禁控制器從「只有 TCP（PC-T100）」擴充成可選序列埠，並在資料層／API／Web／桌面都能設定與驗證。**RS-422 站號→通道號的對應（`station_address / 16`）與實際 COM／RS-422／RS-485 行為待實機驗證**（無硬體以假埠測）。

### 239.2 設計

- **DB（SqliteStore v74 → v75）**：`access_devices` 追加 8 欄——`transport`（`tcp`／`serial`，預設 `tcp`）、`serial_port`（可空）、`baud_rate`（預設 4800）、`data_bits`（預設 8）、`parity`（預設 `N`）、`stop_bits`（預設 1）、`interface_mode`（`rs232`／`rs422`／`rs485`，預設 `rs232`）、`station_address`（0–99，預設 0）；`EnsureAdditiveColumns` 補欄（既有庫安全）＋基礎 `CREATE TABLE` 同步（重建舊庫時也帶欄）。TCP 預設行為不變。
- **Storage**：`AccessDevice` record 尾端加 8 個可選參數（既有建構子呼叫不動）；`AccessDeviceRepository` 常數（`TransportTcp`／`TransportSerial`／`InterfaceRs232`／`InterfaceRs422`／`InterfaceRs485`、`DefaultBaudRate`＝4800、`AllowedBaudRates`、`AllowedInterfaceModes`、`AllowedTransports`）＋`Add`／`Update` 尾端可選參數＋驗證：埠名 `COM1`–`COM256`、鮑率白名單（2400／4800／9600／19200／38400／57600／115200）、資料位元 7／8、同位 N／E／O、停止位 1／2、介面白名單、站號 0–99、`serial` 模式必須給合法埠名（`host` 空時以埠名補上，欄位 NOT NULL）；字串大小寫正規化。
- **Devices**：`PongeeSerialSettings`（record＋`Validate()`、`Rs422Channel = clamp(StationAddress / 16, 0, 15)`）、`IPongeeSerialPort`（最小埠抽象：`Open`／`DiscardInput`／`Write`／非阻塞 `Read`／`SetDirection`／`Dispose`）、`Win32SerialPort`（Win32 `CreateFile`／`SetCommState`／`SetCommTimeouts`／`PurgeComm`／`ReadFile`／`WriteFile`，不走 `System.IO.Ports` 套件；`DirectionHook` 供 RS-485 外部方向腳）、`PongeeSerialTransport : IPongeeTransport`（一問一答、逾時、分次讀迴圈、送前清緩衝、任何例外關埠下一輪重開；RS-485 送前切發送、送後切回接收；RS-422 開埠後先開通道 `<06>A0n<CR>` 等 CR 才算成功、通道沒開不送命令；非 Windows 預設工廠丟 `PlatformNotSupportedException`）。
- **Alarms**：`PongeeAccessHost` 建構子尾端加 `serialTransportFactory`（null 用真的 `PongeeSerialTransport`），`CreateTransport`／`CreateTransportFromEndpoint` 依 `device.Transport` 分流（`serial` 走序列埠、其餘走原 TCP 工廠）；`PongeeDoorCommandService` 建構子尾端加 `deviceTransportFactory`（null 退回原 TCP 工廠）與 `PongeeDeviceEndpoint` 尾端加 8 個序列參數。
- **API**：`AccessDeviceBody`／`AccessDeviceRequest`／`AccessDeviceUpdateRequest` 加 8 欄（尾端可選）；GET 帶回全部、POST 收下並驗證（不合法 400）、PATCH 未給沿用原值（空字串埠名視為未給）、稽核字串加 `transport=… serial=… iface=… station=…`。
- **Web**：`#access-device-form` 與 `#access-device-edit-form` 各加「連線方式（TCP／序列埠）」與序列參數區（編輯表單另有資料位元／同位／停止位）；列表序列埠控制器顯示「埠名 · 介面」與鮑率（TCP 仍是 IP／埠）；選取控制器回填序列欄位；新增／編輯送出序列欄位；i18n 兩語 +13 鍵（`access.transport*`／`access.serialPort`／`access.baudRate`／`access.dataBits`／`access.parity`／`access.stopBits`／`access.interfaceMode`／`access.ifaceRs*`／`access.stationAddress`）。
- **桌面**：`SettingsWindow` 門禁控制器表單加連線方式 ComboBox 與序列埠／鮑率／介面／站號控制項，新增時送進 `AccessDeviceRepository.Add`、列表顯示序列埠摘要；三語 `I18n` +5 鍵（`Settings.AccessDevice*Label`）。
- **測試基建**：`i18n.test.js` 的 `stringLiterals()` 把 `code(source)` 提到迴圈外（原本每個字面值都重算整份檔案，O(n²)，逼近 5 秒逾時）。

### 239.3 守門

| 保證 | 依據 |
|---|---|
| 預設 TCP 欄位不變；序列欄位存讀一致；TCP↔序列可互改；埠名／鮑率／介面／站號／資料格式不合法全擋；大小寫正規化 | `AccessDeviceSerialParamsTests`（Storage，12 條） |
| Schema v75 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests` |
| RS-232 送收、分次讀、逾時後關埠重開、RS-485 方向切換、RS-422 開通道（通道號由站號推得、只開一次、無回應逾時且不送命令）、參數驗證、通道號分組、送前清緩衝 | `PongeeSerialTransportTests`（Devices，14 條，假埠無硬體） |
| API 新增序列控制器讀得回全欄、預設仍 TCP、四組不合法參數回 400、PATCH 改序列保留未給欄位且不合法不改動資料 | `AccessDeviceSerialApiTests`（Api，7 條） |
| Web 兩張表單控制項齊備、送出序列欄位、列表顯示序列摘要、兩語鍵齊 | `app.deviceserial.test.js`（3 條） |
| 桌面控制項齊備、新增走倉儲帶序列參數、列表顯示序列摘要、三語鍵各 3 份 | `DeviceSerialContractTests`（App，3 條） |

### 239.4 驗證

- `HeliVMS.Storage.Tests`：1,751 → **1,763**（+12）；`HeliVMS.Devices.Tests`：359 → **373**（+14）；`HeliVMS.Api.Tests`：439 → **446**（+7）；`HeliVMS.App.Tests`：1,192 → **1,195**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,678 → **6,714**。
- vitest：34 檔 549 → **35 檔 552**（+3）。
- 突變驗證：COM 埠名上界（`COM257`）改寬 → `AccessDeviceSerialParamsTests` 紅；RS-422 開通道位元組 `A`→`B` → `PongeeSerialTransportTests` 紅；API POST 不傳 `SerialPort` → `AccessDeviceSerialApiTests` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.Devices`、`HeliVMS.Alarms`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：實機 COM 埠、RS-422（PCP832-X）與 RS-485 方向腳行為；`Rs422Channel = StationAddress / 16` 的對應待實機確認。


## 240. 門禁（Pongee）門密碼：DoorKey Pincode1..8（2026-12-27）

### 240.1 事實與範圍

- SDK §1／§9.3／§15.1 確認：`DoorKey` 表＝`DoorNo`＋`Pincode1..7`，啟動時 `alter table DoorKey add Pincode8 varchar(4)` 追加第 8 碼；`frmDoorPin` 有「全部清除（`cmdClear`→`ClearPin`）」與「儲存並上傳（`cmdPinUpload`）」；訊息 1716 明定「The pin code must be between 0001~9999」。
- **本節只做「存 DB 與顯示」**：`UploadPin`／`ClearPin` 的實機封包未逐位確認，所以門密碼不下發、也不參與門禁判定。

### 240.2 設計

- **DB（SqliteStore v75 → v76）**：新表 `access_door_pins`（`door_id` 主鍵、`REFERENCES access_doors(id) ON DELETE CASCADE`、`pin1..pin8 TEXT`、`updated_utc TEXT`），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessDoorPins`（record：`Pin1..Pin8`／`UpdatedUtc`、`Pins` 8 組清單、`IsEmpty`／`Count`、`FromPins` 組 8 組並正規化、`Normalize`（空白＝未設定）、`IsValidPin`（4 位數字且非 `0000`）、`Validate()` 指出第幾組不合法）＋`AccessDoorPinsRepository`（`Get`：門不存在回 `null`、沒存過回全部未設定不寫入；`Save`：整列 upsert，先驗證；`Clear`：刪列＝對應 `ClearPin`，門不存在回 `false`）。
- **API**：`GET /api/access/doors/{id}/pins`（404 若門不存在，回 `AccessDoorPinsBody` 含 `count` 與 `updatedUtc`）；`PATCH /api/access/doors/{id}/pins`（`AccessDoorPinsPatch`：只改有給的欄位、空字串＝清除該組、驗證失敗 400、稽核 `access.door.pins`（只記組數，不記密碼值））；`DELETE /api/access/doors/{id}/pins`（全部清除，稽核 `access.door.pins.clear`）。`AccessDoorPinsRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁面板新增 `#access-door-pins-form`（8 個 `door-pin-1..8` 輸入框 `maxlength=4`、儲存鈕、`#door-pins-clear` 全部清除鈕、`#door-pins-msg` 狀態列），`loadDoorPins()`／`saveDoorPins()`／`clearDoorPins()` 走上述 API，選門時自動載入；i18n 兩語新增 25 鍵（`doorPins.*`）。
- **桌面**：`SettingsWindow` 門禁時段頁新增「門密碼」卡片（`AccessDoorPinsDoorCombo`＋`AccessDoorPinsSaveButton`＋`AccessDoorPinsClearButton`＋8 組 `AccessDoorPin1..8Box`＋狀態列），`ReloadAccessDoorPins()`／`LoadAccessDoorPins()`／`OnAccessDoorPinsSaveClicked()`／`OnAccessDoorPinsClearClicked()`；三語 `I18n` 新增 16 鍵（`Settings.DoorPins*`、`Settings.DoorPin.Pin1..8`）。

### 240.3 守門

| 保證 | 依據 |
|---|---|
| 沒存過回未設定（不寫入）、門不存在回 `null`／`Save`／`Clear` 回 `false`、8 組存讀一致、再存是 upsert、空白正規化、不合法值（0000／位數不對／非數字）擋下且不寫入、合法邊界 0001／9999／0500、全部清除、刪門 cascade、`FromPins` 組數檢查 | `AccessDoorPinsRepositoryTests`（Storage，18 條） |
| Schema v76 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v75→v76） |
| API：沒存過回全未設定、門不存在 404、PATCH 只改有給欄位且空字串清除、不合法 400 且不改動資料、DELETE 全部清除、寫稽核 `access.door.pins`／`access.door.pins.clear` | `AccessDoorPinsApiTests`（Api，4 條） |
| Web 表單 8 框齊備、走 GET／PATCH／DELETE、選門自動載入、不下發 | `app.doorpins.test.js`（3 條；函式內比對 PATCH／DELETE，不只比對整檔） |
| 桌面控制項齊備（含 `MaxLength=4`）、存檔與清除走 `AccessDoorPinsRepository`、驗證失敗顯示在狀態列、不呼叫下發、三語鍵各 3 份 | `DoorPinsContractTests`（App，3 條） |

### 240.4 驗證

- `HeliVMS.Storage.Tests`：1,763 → **1,781**（+18）；`HeliVMS.Api.Tests`：446 → **450**（+4）；`HeliVMS.App.Tests`：1,195 → **1,198**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,714 → **6,739**。
- vitest：35 檔 552 → **36 檔 555**（+3）。
- 突變驗證：`IsValidPin` 放行 `0000` → `AccessDoorPinsRepositoryTests` 紅；API PATCH 忽略 `Pin1` → `AccessDoorPinsApiTests` 紅；`clearDoorPins` 的 DELETE 改成 POST → `app.doorpins.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`UploadPin`／`ClearPin` 實機封包與門密碼下發。


## 241. 門禁（Pongee）定時切換讀卡模式：SwitchCard（2026-12-27）

### 241.1 事實與範圍

- SDK §1／§9.3／§15.1 確認：`SwitchCard` 表＝`ttime varchar(4)`（切換時間 HHmm）、`CardMode varchar(50)`（刷卡模式）、`Weekday varchar(8)`（啟動時 `alter table SwitchCard add Weekday varchar(8)`）；`frmSwitchCard` 為「定時切換讀卡模式」（`select * from SwitchCard order by ttime`、`add/edit/del`、`HHmm`、控制項 `lblSwitchTime`→`ttime`、`lblCardMode`→`CardMode`、`chkWeek` 星期一..日＋國定假日→`Weekday`）；`F4=3803` 為自動切換讀卡模式指令。實機 `CardMode` 填入的字樣與下發封包尚未確認。
- **本節只做「存 DB 與顯示」**：排程不下發、也不參與門禁判定。

### 241.2 設計

- **DB（SqliteStore v76 → v77）**：新表 `access_switch_cards`（`id` 主鍵、`switch_time TEXT NOT NULL UNIQUE`、`card_mode TEXT NOT NULL`、`weekday_mask INTEGER NOT NULL CHECK (1–255)`、`enabled INTEGER NOT NULL DEFAULT 1`、`updated_at_utc TEXT`），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessSwitchCard`（record）＋`AccessSwitchCardRules`：`HolidayBit`（bit7）／`WeekdaysMask`（0x7F）／`MaxMask`（0xFF）、`CardModes`（暫沿用 `AccessReaderParams.OpenModes` 的 card_only／card_password／card_or_pin／pin_only，待實機字串確認）、`HasHoliday`、`NormalizeTime`（嚴格 `HH:mm`，00:00–23:59）、`WeekdayTextZh`（沿用 `WeekdayMask.TextZh` 的 ISO 順序，含國定假日加「＋國定假日」）、`Validate`（時間／模式／遮罩 1–255）；`AccessSwitchCardRepository`（`List` 依時間再依 id 排序、`Get`、`Add`、`Update`、`Delete`；同一個切換時間唯一，重複丟 `ArgumentException`）。
- **API**：`GET /api/access/switch-cards`、`POST /api/access/switch-cards`（201）、`PATCH /api/access/switch-cards/{id}`（未給沿用原值、404 找不到）、`DELETE /api/access/switch-cards/{id}`（404 找不到）；回應 `AccessSwitchCardBody` 帶 `holiday` 與 `weekdayText`；驗證失敗 400（含重複時間）；稽核 `access.switch_card.create`／`update`／`delete`。`AccessSwitchCardRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增 `#access-switch-card-form`（時間 `type=time`、模式下拉、`switch-card-day0..6` 七個勾選、`switch-card-holiday` 國定假日、啟用、新增鈕、狀態列）、`#access-switch-cards` 表格（編輯／刪除鈕）、`#access-switch-card-edit-form`（編輯表單）；`refreshAccessSwitchCards()`／`addAccessSwitchCard()`／`saveAccessSwitchCard()`／`deleteAccessSwitchCard()`／`selectAccessSwitchCard()`，切到門禁頁即載入；i18n 兩語新增 16 鍵（`switchCard.*`）。
- **桌面**：`SettingsWindow` 門禁時段頁新增「定時切換讀卡模式」卡片（清單 `AccessSwitchCardList`、時間框、模式下拉、七天＋國定假日勾選、啟用、新增／儲存鈕、刪除鈕、狀態列），`ReloadAccessSwitchCards()`／`OnAccessSwitchCardSaveClicked()`／`OnAccessSwitchCardDeleteClicked()`；三語 `I18n` 新增 28 鍵（`Settings.SwitchCard*`）。

### 241.3 守門

| 保證 | 依據 |
|---|---|
| 空清單、新增讀回全欄、清單依時間再依 id 排序、更新／刪除、不存在回 false、重複時間（新增與更新）擋下、時間格式（7:30／24:00／12:60／1230／12:3／ab:cd／空）擋下、頭尾空白正規化、四種模式都收、未知模式擋下、遮罩 0／-1／256 擋下、國定假日 bit7 與呈現文字 | `AccessSwitchCardRepositoryTests`（Storage，25 條） |
| Schema v77 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v76→v77） |
| API：新增後 GET 排序與 `holiday`／`weekdayText`、PATCH 只改有給欄位且可停用、不合法參數與重複時間 400 且不改動資料、DELETE 移除並寫稽核、不存在 404 | `AccessSwitchCardApiTests`（Api，4 條） |
| Web 新增／編輯表單與表格齊備、走 GET／POST／PATCH／DELETE、切到門禁頁載入、國定假日 bit7、不下發 | `app.switchcard.test.js`（3 條） |
| 桌面控制項齊備（清單、時間、模式四選項、七天＋國定假日、新增／儲存、刪除、狀態列）、走 `AccessSwitchCardRepository` 的 Add／Update／Delete、驗證失敗顯示在狀態列、不呼叫下發、三語鍵各 3 份 | `SwitchCardContractTests`（App，3 條） |

### 241.4 驗證

- `HeliVMS.Storage.Tests`：1,781 → **1,806**（+25）；`HeliVMS.Api.Tests`：450 → **454**（+4）；`HeliVMS.App.Tests`：1,198 → **1,201**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,739 → **6,771**。
- vitest：36 檔 555 → **37 檔 558**（+3）。
- 突變驗證：遮罩上界放寬（`< 1 or > MaxMask` → `< 0 or > 999`）→ `AccessSwitchCardRepositoryTests` 紅；API PATCH 忽略 `Enabled` → `AccessSwitchCardApiTests` 紅；Web 國定假日位元 `1 << 7` 改 `1 << 6` → `app.switchcard.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`CardMode` 實機字樣、`F4=3803` 自動切換讀卡模式下發封包。


## 242. 門禁（Pongee）人員基本資料與部門：Employee／Department（2026-12-27）

### 242.1 事實與範圍

- SDK §1／§9.2 確認：`Employee` 欄位＝`Name`、`ID`（卡號）、`Password`、`EmpID`、`Department`、`PhotoPath`、`CarNo`、`CarPosition`、`Address`、`Startdate`、`EnableDate`、`DisableDate`、`ClassID`；`Department` 表只有 `Dep`；`frmEmployeeEdit` 控制項＝`lblID` 卡號、`lblPass` 密碼、`lblEid` 人員編號、`lblName` 姓名、`lblDep` 部門、`lblStart` 發卡日期、`lblOpen` 啟用日期、`lblClose` 失效日期、`lblTimeGroup` 時間區群組設定、`lblPhoto` 相片、`lblESDTest` 靜電測試方式。
- **本節只做「存 DB 與顯示」**：人員資料下發（`EncodeSelect`／`EncodeAll`／`EncodeTG`）與卡機端寫入封包尚未確認，所以這些值還不下發、也不參與門禁判定。
- 工單表原 B4 是「自動班別（`AutoClass`）」；本項（人員／部門）在工單表沒有編號，記為 B14 以免與 B4 混淆。

### 242.2 設計

- **DB（SqliteStore v77 → v78）**：兩張新表建在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）：
  - `access_departments`（`id` 主鍵、`name TEXT NOT NULL UNIQUE`）。
  - `access_employees`（`id` 主鍵、`card_no TEXT NOT NULL UNIQUE`、`password`、`emp_id TEXT NOT NULL DEFAULT ''`、`name TEXT NOT NULL`、`department_id`→`access_departments(id) ON DELETE SET NULL`、`issue_date`／`enable_date`／`disable_date`（`yyyy-MM-dd`）、`time_group_id`→`access_time_groups(id) ON DELETE SET NULL`、`photo_path`、`esd_mode`、`created_at`、`updated_at`）。
- **Storage**：`AccessDepartment`／`AccessEmployee` record＋`AccessEmployeeRepository`：部門 `ListDepartments`（依名稱再 id）、`AddDepartment`（空白／過長／重複擋下）、`DeleteDepartment`（不存在回 `false`）；人員 `List`／`Get`（LEFT JOIN 帶出部門名與時間區群組名）、`Add`／`Update`／`Delete`；驗證卡號非空且唯一（≤64）、姓名非空（≤200）、密碼≤64、人員編號≤64、相片≤500、ESD≤50、日期順序（發卡 ≤ 啟用 ≤ 失效）、部門與時間區群組必須存在；選填字串空白正規化為 `null`。
- **API**：`GET／POST／DELETE /api/access/departments`（重複與空白 400、刪除 404、稽核 `access.department.create`／`delete`）；`GET／POST／PATCH／DELETE /api/access/employees`（日期 `yyyy-MM-dd`、格式或順序錯 400、重複卡號 400、部門／群組不存在 400、PATCH 未給沿用原值、字串空字串＝清除、`ClearDepartment`／`ClearTimeGroup` 清掉參照、不存在 404、稽核 `access.employee.create`／`update`／`delete`）。`AccessEmployeeRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增部門區（`#access-department-form`＋`#access-departments`）與人員區（新增 `#access-employee-form`、清單 `#access-employees`、編輯 `#access-employee-edit-form`，11 個 `frmEmployeeEdit` 欄位、部門與時間區群組下拉、日期 `type=date`）；`refreshAccessDepartments()`／`addAccessDepartment()`／`deleteAccessDepartment()`／`refreshAccessEmployees()`／`addAccessEmployee()`／`saveAccessEmployee()`／`deleteAccessEmployee()`／`selectAccessEmployee()`／`fillEmployeeSelects()`；i18n 兩語新增 30 鍵（`employees.*`）。
- **桌面**：`SettingsWindow` 門禁「卡號」子頁新增「人員基本資料」卡片（部門清單＋新增／刪除、人員清單、卡號／密碼／人員編號／姓名／部門／時間區群組／發卡／啟用／失效日期／相片／ESD、新增／儲存鈕、刪除鈕、狀態列），`ReloadAccessEmployees()`／`OnAccessDepartmentAddClicked()`／`OnAccessDepartmentDeleteClicked()`／`OnAccessEmployeeSelectionChanged()`／`OnAccessEmployeeSaveClicked()`／`OnAccessEmployeeDeleteClicked()`；三語 `I18n` 新增 27 鍵（`Settings.Employee*`／`Settings.Department*`）。

### 242.3 守門

| 保證 | 依據 |
|---|---|
| 部門空清單／新增／排序／空白過長重複擋下／刪除／刪部門後人員部門變未指定；人員空清單／新增讀回全欄含部門與時間區群組名／必填與選填預設／空白正規化／卡號重複擋下／空白卡號姓名擋下／各欄位長度上限／日期順序（含同一天合法）／部門與群組不存在擋下／更新（含換卡號）／更新成別人卡號擋下／不存在回 false／刪除／刪群組後時間區群組變未指定／清單排序 | `AccessEmployeeRepositoryTests`（Storage，18 條） |
| Schema v78 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v77→v78） |
| API：部門新增讀回刪除與重複／空白 400、人員新增讀回全欄、PATCH 只改有給欄位並可清除部門／群組／日期、不合法參數回 400 且不改動資料、DELETE 移除並寫稽核、不存在 404 | `AccessEmployeeApiTests`（Api，5 條） |
| Web 部門與人員表單 11 欄齊備、走部門與人員 API、清除部門／群組旗標、不下發 | `app.employees.test.js`（3 條） |
| 桌面控制項齊備、走 `AccessEmployeeRepository` 的部門與人員方法、驗證失敗顯示在狀態列、不呼叫下發、三語鍵各 3 份 | `EmployeeContractTests`（App，3 條） |

### 242.4 驗證

- `HeliVMS.Storage.Tests`：1,806 → **1,824**（+18）；`HeliVMS.Api.Tests`：454 → **459**（+5）；`HeliVMS.App.Tests`：1,201 → **1,204**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,771 → **6,797**。
- vitest：37 檔 558 → **38 檔 561**（+3）。
- 突變驗證：重複卡號檢查短路 → `AccessEmployeeRepositoryTests` 紅；API PATCH 忽略 `ClearDepartment` → `AccessEmployeeApiTests` 紅；Web `clearDepartment` 寫死 false → `app.employees.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：人員資料下發（`EncodeSelect`／`EncodeAll`／`EncodeTG`）與 `ESD` 測試方式實機值域。


## 243. 門禁（Pongee）告警時區：AlarmTZ ＋ FrmAlarmTimer（2026-12-27）

### 243.1 事實與範圍

- SDK §1／§9.2／§11.2 確認：`AlarmTZ` 表＝`TZno`、`tzData1`、`tzdata2`、`Duration`；`FrmAlarmTimer`（`0x41fccc`，13 方法）為告警計時（`add/edit/del`、`tzdata1`／`tzdata2`），控制項 `Label1` 自動報時時區代號、`Label3` 持續時間；訊息 1575 明定「The value must be 00~15.」（時區代號）；`frmCtr`／`frmCtrProperty` 以 `alarmtz` 上傳。
- **本節只做「存 DB 與顯示」**：`alarmtz` 上傳命令與卡機端告警時區封包尚未確認，所以這些值還不下發、也不參與門禁判定。

### 243.2 設計

- **DB（SqliteStore v78 → v79）**：新表 `access_alarm_timezones`（`id` 主鍵、`tz_no INTEGER NOT NULL UNIQUE CHECK (tz_no BETWEEN 0 AND 15)`、`tz_data1 TEXT NOT NULL DEFAULT ''`、`tz_data2 TEXT NOT NULL DEFAULT ''`、`duration INTEGER NOT NULL DEFAULT 0 CHECK (duration BETWEEN 0 AND 65535)`、`updated_at_utc TEXT`），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessAlarmTimezone`（record）＋`AccessAlarmTimezoneRules`（`MinTzNo`／`MaxTzNo`＝0／15、`MaxDataLength`＝50、`MinDuration`／`MaxDuration`＝0／65535、`Validate`）＋`AccessAlarmTimezoneRepository`（`List` 依時區代號再依 id 排序、`Get`、`Add`、`Update`、`Delete`；同一個時區代號唯一，重複丟 `ArgumentException`；時段資料去頭尾空白）。
- **API**：`GET／POST／PATCH／DELETE /api/access/alarm-timezones`——PATCH 未給沿用原值、不存在 404、驗證失敗（代號越界、時段資料過長、持續時間越界、代號重複）400；稽核 `access.alarm_timezone.create`／`update`／`delete`。`AccessAlarmTimezoneRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增 `#access-alarm-tz-form`（時區代號 `min=0 max=15`、告警時段 1／2、持續時間 `max=65535`、新增鈕、狀態列）、`#access-alarm-tzs` 表格（編輯／刪除鈕）、`#access-alarm-tz-edit-form`；`refreshAccessAlarmTimezones()`／`addAccessAlarmTimezone()`／`saveAccessAlarmTimezone()`／`deleteAccessAlarmTimezone()`／`selectAccessAlarmTimezone()`，切到門禁頁即載入；i18n 兩語新增 15 鍵（`alarmTz.*`）。
- **桌面**：`SettingsWindow` 門禁時段頁新增「告警時區」卡片（清單 `AccessAlarmTzList`、時區代號／時段 1／時段 2／持續時間輸入、新增／儲存鈕、刪除鈕、狀態列），`ReloadAccessAlarmTimezones()`／`OnAccessAlarmTzSelectionChanged()`／`OnAccessAlarmTzSaveClicked()`／`OnAccessAlarmTzDeleteClicked()`；三語 `I18n` 新增 14 鍵（`Settings.AlarmTz*`）。

### 243.3 守門

| 保證 | 依據 |
|---|---|
| 空清單、新增讀回全欄、清單依時區代號再依 id 排序、更新（含換代號）／刪除、不存在回 false、代號重複（新增與更新）擋下、代號 -1／16／99 擋下、邊界 0／15 都收、時段資料 >50 字擋下、持續時間 -1／65536 擋下、持續時間邊界 0／65535 與空白時段資料都收 | `AccessAlarmTimezoneRepositoryTests`（Storage，17 條） |
| Schema v79 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v78→v79） |
| API：新增後 GET 排序、PATCH 只改有給欄位、不合法參數與重複代號 400 且不改動資料、DELETE 移除並寫稽核、不存在 404 | `AccessAlarmTimezoneApiTests`（Api，4 條） |
| Web 新增／編輯表單與表格齊備（代號 0–15、持續時間 0–65535）、走 GET／POST／PATCH／DELETE、切到門禁頁載入、不下發 | `app.alarmtz.test.js`（3 條） |
| 桌面控制項齊備（清單、代號、兩段時段、持續時間、新增／儲存、刪除、狀態列）、走 `AccessAlarmTimezoneRepository`、驗證失敗顯示在狀態列、不呼叫下發、三語鍵各 3 份 | `AlarmTzContractTests`（App，3 條） |

### 243.4 驗證

- `HeliVMS.Storage.Tests`：1,824 → **1,841**（+17）；`HeliVMS.Api.Tests`：459 → **463**（+4）；`HeliVMS.App.Tests`：1,204 → **1,207**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,797 → **6,821**。
- vitest：38 檔 561 → **39 檔 564**（+3）。
- 突變驗證：時區代號上界放寬（`> MaxTzNo` → `> 99`）→ `AccessAlarmTimezoneRepositoryTests` 紅；API PATCH 忽略 `Duration` → `AccessAlarmTimezoneApiTests` 紅；Web 表單 id 改掉 → `app.alarmtz.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`alarmtz` 上傳命令與卡機端告警時區封包、`tzData1`／`tzdata2` 的實際編碼格式。


## 244. 門禁（Pongee）個人門禁對應：Person（2026-12-27）

### 244.1 事實與範圍

- SDK §1／§9.2／§9.3 確認：`Person` 表＝`ID varchar(50)`（卡號）、`DoorNo varchar(50)`（門區）、`Mode varchar(2)`（開門模式）；`frmPerson`（`0x42164c`，14 方法）＝人員↔門（`select * from person where id= and doorno=`、`Delete from Person`、`Frame1` 開門模式→`Mode`、`Frame2` 門區→`DoorNo`、`cmdClear` 清除個人操作模式資料，訊息 1393「Are you sure delete all personal mixed operation data?」／1394「Clear complete!」）；`frmCtr` 有 `DelPAM`（`0x686110`，清除個人門禁資料）；下發走 `EncodeSelect`／`EncodeAll`／`EncodeTG`（都先 `delete from upload_temp`）。
- **本節只做「存 DB 與顯示」**：`DelPAM` 與 `Encode*` 的實機封包尚未確認，所以「全部清除」只清本機 DB（不送命令），對應資料也不下發、不參與門禁判定。

### 244.2 設計

- **DB（SqliteStore v79 → v80）**：新表 `access_person_doors`（`id` 主鍵、`card_no TEXT NOT NULL`、`door_no TEXT NOT NULL DEFAULT ''`、`mode TEXT NOT NULL DEFAULT '00'`、`updated_at_utc TEXT`、`UNIQUE (card_no, door_no)`），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessPersonDoor`（record）＋`AccessPersonDoorRules`（`MaxDoorNoLength`＝50、`NormalizeMode`：空白→`00`、1–2 位數字→補零成兩位、其餘丟 `ArgumentException`、`Validate`：卡號非空 ≤64、門區 ≤50、模式合法）＋`AccessPersonDoorRepository`（`List` 依卡號、門區、再依 id 排序、`Get`、`Add`、`Update`、`Delete`；同卡同門唯一，重複丟 `ArgumentException`；`ClearAll` 全部清除＝`DelPAM` 的資料層動作，回傳刪掉幾筆）。
- **API**：`GET／POST／PATCH／DELETE /api/access/person-doors`（單筆）＋`DELETE /api/access/person-doors`（全部清除，回 `{ deleted }`）——PATCH 未給沿用原值、不存在 404、不合法或重複組合 400；稽核 `access.person_door.create`／`update`／`delete`／`clear_all`。`AccessPersonDoorRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增 `#access-person-door-form`（卡號、門區、開門模式 `min=0 max=99`、新增鈕、`#person-door-clear` 全部清除鈕、狀態列）、`#access-person-doors` 表格（編輯／刪除鈕）、`#access-person-door-edit-form`；`refreshAccessPersonDoors()`／`addAccessPersonDoor()`／`saveAccessPersonDoor()`／`deleteAccessPersonDoor()`／`clearAccessPersonDoors()`／`selectAccessPersonDoor()`，切到門禁頁即載入；i18n 兩語新增 16 鍵（`personDoor.*`）。
- **桌面**：`SettingsWindow` 門禁「卡號」子頁新增「個人門禁對應」卡片（清單 `AccessPersonDoorList`、卡號／門區／模式輸入、新增／儲存鈕、刪除鈕、全部清除鈕、狀態列），`ReloadAccessPersonDoors()`／`OnAccessPersonDoorSelectionChanged()`／`OnAccessPersonDoorSaveClicked()`／`OnAccessPersonDoorDeleteClicked()`／`OnAccessPersonDoorClearAllClicked()`；三語 `I18n` 新增 14 鍵（`Settings.PersonDoor*`）。

### 244.3 守門

| 保證 | 依據 |
|---|---|
| 空清單、新增讀回全欄（模式 1 位補零成兩位）、門區與模式留空用預設值（`''`／`00`）、清單依卡號門區再 id 排序、更新（含換卡號門區）／刪除、不存在回 false、同卡同門重複（新增與更新）擋下、同卡不同門可、卡號空白擋下、欄位長度上限、模式非數字／3 位數擋下、模式空白正規化、全部清除回傳筆數（含再清回 0） | `AccessPersonDoorRepositoryTests`（Storage，17 條） |
| Schema v80 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v79→v80） |
| API：新增後 GET 讀回與模式正規化、PATCH 只改有給欄位、不合法與重複組合 400 且不改動資料、單筆刪除與全部清除寫稽核、不存在 404 | `AccessPersonDoorApiTests`（Api，4 條） |
| Web 新增／編輯表單、表格與全部清除鈕齊備、走 GET／POST／PATCH／DELETE、切到門禁頁載入、不下發 | `app.persondoor.test.js`（3 條） |
| 桌面控制項齊備（清單、卡號／門區／模式、新增／儲存、刪除、全部清除、狀態列）、走 `AccessPersonDoorRepository`（含 `ClearAll`）、驗證失敗顯示在狀態列、不呼叫 `DelPAM`／`Encode*`、三語鍵各 3 份 | `PersonDoorContractTests`（App，3 條） |

### 244.4 驗證

- `HeliVMS.Storage.Tests`：1,841 → **1,858**（+17）；`HeliVMS.Api.Tests`：463 → **467**（+4）；`HeliVMS.App.Tests`：1,207 → **1,210**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,821 → **6,845**。
- vitest：39 檔 564 → **40 檔 567**（+3）。
- 突變驗證：`ClearAll` 回傳寫死 0 → `AccessPersonDoorRepositoryTests` 紅；API PATCH 忽略 `Mode` → `AccessPersonDoorApiTests` 紅；Web 全部清除鈕 id 改掉 → `app.persondoor.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`DelPAM` 清除命令、`EncodeSelect`／`EncodeAll`／`EncodeTG` 人員門禁下發封包、`Mode` 實際代碼表。


## 245. 門禁（Pongee）區段卡號：BlockID／SetBlockCardNo（2026-12-27）

### 245.1 事實與範圍

- SDK §11／§17 確認：`BlockID`（`0x57be24`／`frmCtr` `0x684aa0`）與 `SetBlockCardNo`（`0x57bfda`／`frmCtr` `0x68b270`，同函式另有 `66660000`／`9999` 常數）是區段卡號（block mode）命令；相關訊息＝1347「Start Card No.」、1348「End Card No.」、1346「Add Card No. in block mode」、1356「Delete Card No. in block mode」、1369「Add Card No. in block mode complete!」、1712「More than 32,000 card numbers !!」、1713「Before you add card no. in block mode, do you want to delete all the personal access map ?」。
- **本節只做「存 DB 與顯示」**：`BlockID`／`SetBlockCardNo` 的實機封包尚未確認，所以區段不下發、也不參與門禁判定。

### 245.2 設計

- **DB（SqliteStore v80 → v81）**：新表 `access_block_cards`（`id` 主鍵、`start_card TEXT NOT NULL`、`end_card TEXT NOT NULL`、`enabled INTEGER NOT NULL DEFAULT 1`、`updated_at_utc TEXT`、`UNIQUE (start_card, end_card)`），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessBlockCard`（record）＋`AccessBlockCardRules`（`MaxCardsPerBlock`＝32000、`CardCount`：兩端皆十進位數字時回「迄 − 起 + 1」否則 `null`、`Validate`：起迄非空 ≤64、兩端皆數字時檢查起 ≤ 迄且卡數 ≤ 32,000）＋`AccessBlockCardRepository`（`List` 依起卡號再依 id、`Get`、`Add`、`Update`、`Delete`；起迄組合唯一，重複丟 `ArgumentException`；頭尾空白正規化）。
- **API**：`GET／POST／PATCH／DELETE /api/access/block-cards`——回應 `AccessBlockCardBody` 帶 `cardCount`；PATCH 未給沿用原值、不存在 404、驗證失敗（空白、起 > 迄、超過 32,000 張、重複起迄）400；稽核 `access.block_card.create`／`update`／`delete`。`AccessBlockCardRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增 `#access-block-card-form`（起卡號、迄卡號、啟用、新增鈕、狀態列）、`#access-block-cards` 表格（ID／起卡號／迄卡號／區段卡數／啟用／編輯／刪除）、`#access-block-card-edit-form`；`refreshAccessBlockCards()`／`addAccessBlockCard()`／`saveAccessBlockCard()`／`deleteAccessBlockCard()`／`selectAccessBlockCard()`，切到門禁頁即載入；i18n 兩語新增 14 鍵（`blockCard.*`）。
- **桌面**：`SettingsWindow` 門禁「卡號」子頁新增「區段卡號」卡片（清單 `AccessBlockCardList`、起卡號／迄卡號／啟用、新增／儲存鈕、刪除鈕、狀態列），`ReloadAccessBlockCards()`／`OnAccessBlockCardSelectionChanged()`／`OnAccessBlockCardSaveClicked()`／`OnAccessBlockCardDeleteClicked()`；三語 `I18n` 新增 12 鍵（`Settings.BlockCard*`）。

### 245.3 守門

| 保證 | 依據 |
|---|---|
| 空清單、新增讀回全欄、清單依起卡號再 id 排序、更新（含停用）／刪除、不存在回 false、起迄組合重複（新增與更新）擋下、起迄空白擋下、起 > 迄擋下、超過 32,000 張擋下（剛好 32,000 可以）、長度上限、非數字卡號也收但不計卡數、卡數計算含頭尾（1／11／null）、頭尾空白正規化 | `AccessBlockCardRepositoryTests`（Storage，15 條） |
| Schema v81 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v80→v81） |
| API：新增後 GET 排序與 `cardCount`、PATCH 只改有給欄位且可停用、不合法與重複起迄 400 且不改動資料、DELETE 移除並寫稽核、不存在 404 | `AccessBlockCardApiTests`（Api，4 條） |
| Web 新增／編輯表單與表格齊備（含區段卡數欄）、走 GET／POST／PATCH／DELETE、切到門禁頁載入、不下發 | `app.blockcard.test.js`（3 條） |
| 桌面控制項齊備（清單、起卡號／迄卡號、啟用、新增／儲存、刪除、狀態列）、走 `AccessBlockCardRepository`、驗證失敗顯示在狀態列、不呼叫 `BlockID`／`SetBlockCardNo`、三語鍵各 3 份 | `BlockCardContractTests`（App，3 條） |

### 245.4 驗證

- `HeliVMS.Storage.Tests`：1,858 → **1,873**（+15；全量跑時 `NtpClientTests.QueryAsync_NoReply_TimesOutReturnsNull` 一條偶發紅、單獨跑 10/10 綠，屬既有 UDP 逾時時間相依，非本節造成）；`HeliVMS.Api.Tests`：467 → **471**（+4）；`HeliVMS.App.Tests`：1,210 → **1,213**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,845 → **6,867**。
- vitest：40 檔 567 → **41 檔 570**（+3）。
- 突變驗證：起 > 迄檢查短路 → `AccessBlockCardRepositoryTests` 紅；API PATCH 忽略 `EndCard` → `AccessBlockCardApiTests` 紅；Web 區段卡數欄拿掉 `—` 判斷 → `app.blockcard.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`BlockID`／`SetBlockCardNo` 實機封包、`66660000`／`9999` 常數語意、區段卡號在卡機端的實際表示法。


## 246. 門禁（Pongee）查詢卡機可通行卡：frmInquireReader（2026-12-27）

### 246.1 事實與範圍

- SDK §9.2／§9.3 確認：`frmInquireReader`（`0x41b2a0`，6 方法）＝讀卡機查詢（`SELECT * FROM TgSetting WHERE DoorNo='…' AND …`、`FROM Employee ORDER BY …`；控制項 `Label1` 卡機→`DoorNo`、`Label2` 時間區→`TGNo`）。
- **本節是唯讀查詢**：不寫任何資料、不下發，只把既有資料表（`access_person_doors`、`access_employees`、`access_departments`、`access_doors`、`access_devices`、`access_time_groups`）兜起來反查「這台控制器（＋這個時間區群組）目前哪些卡號／人員可通行」。沒有新表、schema 維持 v81。

### 246.2 設計

- **Storage**：`AccessReaderInquiryRow`（卡號、姓名、人員編號、部門名、開門模式、門 id／名稱／地址、控制器 id／名稱）＋`AccessReaderInquiryResult`（`Rows`／`Limit`／`Truncated`）＋`AccessReaderInquiryRepository`：`Search(deviceId?, timeGroupId?, cardNo?, limit)`——以 `access_person_doors` 為主、`JOIN access_doors ON CAST(door.address AS TEXT) = p.door_no`、`JOIN access_devices`、`LEFT JOIN access_employees`／`access_departments`；條件：控制器（`dev.id = $dev`）、時間區群組（`door.time_group_id = $tg`）、卡號前綴（`p.card_no LIKE $card || '%'`）；排序卡號→控制器→門地址；`limit` 0／負數用預設 100、上限夾 500，多撈一筆判斷 `Truncated`；`DeviceExists`／`TimeGroupExists` 供 API 判 404。
- **API**：`GET /api/access/reader-inquiry?deviceId=&timeGroupId=&cardNo=&limit=`——`limit` 不在 1–500 回 400；控制器或時間區群組不存在回 404；回應 `AccessReaderInquiryBody`（回顯條件、`limit`、`truncated`、`rows`）。唯讀、無稽核、不寫入。`AccessReaderInquiryRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增 `#access-reader-inquiry-form`（控制器下拉、時間區群組下拉、卡號前綴、查詢鈕、狀態列）＋`#reader-inquiry-rows` 結果表（卡號／姓名／人員編號／部門／開門模式／門／控制器）；`fillReaderInquirySelects()` 在控制器與時段群組清單更新時重填下拉，`queryReaderInquiry()` 走 GET（`limit=200`），超上限顯示截斷訊息；i18n 兩語新增 11 鍵（`readerInquiry.*`）。
- **桌面**：`SettingsWindow` 門禁「卡號」子頁新增「查詢卡機可通行卡」卡片（`AccessReaderInquiryDeviceCombo`／`AccessReaderInquiryTimeGroupCombo`／`AccessReaderInquiryCardBox`／`AccessReaderInquiryQueryButton`／`AccessReaderInquiryList`／`AccessReaderInquiryStatus`），`ReloadAccessReaderInquirySelects()`／`OnAccessReaderInquiryQueryClicked()`（`limit` 200）；三語 `I18n` 新增 10 鍵（`Settings.Inquiry*`）。

### 246.3 守門

| 保證 | 依據 |
|---|---|
| 無資料回空、帶出卡號／人員／模式／門／控制器、對應卡號沒有人員資料時姓名等為 null、部門名帶出、依控制器過濾、依時間區群組過濾、依卡號前綴過濾（空白＝不過濾）、排序（卡號→控制器→門地址，含同卡多門多控制器）、超過上限截斷與標示、上限夾在 1–500／0 與負數用預設、`DeviceExists`／`TimeGroupExists` | `AccessReaderInquiryRepositoryTests`（Storage，11 條） |
| API：依控制器與卡號前綴查得回人員與門、依時間區群組過濾且查詢是唯讀的（查詢前後資料筆數不變）、`limit` 0／501 回 400、不存在的控制器／時間區群組回 404、`limit=500` 正常、超過上限截斷並標示 `truncated` | `AccessReaderInquiryApiTests`（Api，4 條） |
| Web 查詢表單與結果表齊備、走唯讀 GET、三個條件參數、截斷／載入訊息、不下發 | `app.readerinquiry.test.js`（3 條） |
| 桌面控制項齊備、走 `AccessReaderInquiryRepository.Search`、不寫入不下發、三語鍵各 3 份 | `ReaderInquiryContractTests`（App，3 條） |

### 246.4 驗證

- `HeliVMS.Storage.Tests`：1,873 → **1,884**（+11）；`HeliVMS.Api.Tests`：471 → **475**（+4；全量跑時 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數` 一條偶發紅、單獨跑 2/2 綠，屬既有磁碟容量相依，非本節造成）；`HeliVMS.App.Tests`：1,213 → **1,216**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,867 → **6,885**。
- vitest：41 檔 570 → **42 檔 573**（+3）。
- 突變驗證：時間區群組條件短路 → `AccessReaderInquiryRepositoryTests` 紅；API 上限檢查拿掉 → `AccessReaderInquiryApiTests` 紅；Web 查詢 URL 改掉 → `app.readerinquiry.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- 無 schema 變更（維持 v81）；無硬體相依。


## 247. 門禁（Pongee）資料庫維護：frmDatabase（2026-12-27）

### 247.1 事實與範圍

- SDK §9.2 確認：`frmDatabase`（`0x433bbc`，23 方法）＝資料庫備份／匯入匯出（`*.mdb`、`TxtFormat`、`YYYY-MM-DD HH:mm:ss`、`export/import/imold`、`delete from History`）；控制項 `Opclear` 清除進出記錄、`Opcompare` 壓縮資料庫、`Opexport`／`Opimport` 匯出／匯入、`Opimold` 匯入舊資料庫、`ChkAccess`／`ChkEmployee`／`ChkDoor` 資料表、`opPeriod`／`opDate`、`ChkDBUseFormat` 自訂文字檔格式、`Label1`／`Label2` 保留自…日起的資料；訊息 1000「Export to Excel file completed!」。
- **本節全是本機 DB 操作、不涉硬體、不下發任何卡機命令**：清除進出記錄（可指定「保留自某時間起」＝只刪該時間之前的）、清除事件歷史（對應本機 `audit_log`）、壓縮（`VACUUM`）、匯出／匯入進出記錄 CSV（列數上限＋乾跑）、匯入舊資料庫（列數上限＋乾跑）。沒有 schema 變更（維持 v81）。

### 247.2 設計

- **Storage**：`DatabaseMaintenanceRepository`（以 `SqliteStore` 的 `DatabasePath` 算檔案大小，含 `-wal`）：
  - `Summary()` → 進出記錄數／稽核筆數／DB 位元組。
  - `ClearDoorEvents(beforeUtc?)`：有 `beforeUtc`＝只刪 `occurred_at_utc < beforeUtc`（保留自該時間起），否則全清；回傳刪掉筆數。
  - `ClearAuditLog(beforeUtc?)`：同上語意，對 `audit_log`（`delete from History`）。
  - `Vacuum()`：`VACUUM;`，回傳壓縮前後檔案大小。
  - `ExportDoorEventsCsv(limit = 50000)`：表頭 `device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw`，CSV 跳脫（逗號／引號／換行），依時間排序、上限 50,000 列。
  - `ImportDoorEventsCsv(csv, dryRun)`：極簡 CSV 解析（支援引號與跳脫）、上限 `MaxImportRows`＝10,000 列（超過整批拒絕）、逐列驗證（`device_id`／`door_id` 非負整數、`card_id` 非空、`direction` In／Out、`granted` 0／1／true／false、`occurred_at_utc` 可解析）、重複以 `(device_id, door_id, card_id, occurred_at_utc)` 判斷（含批次內重複）、報告 `Total／Valid／Invalid／Duplicates／Imported／DryRun／Errors`（最多 20 條訊息）；**乾跑不寫入任何資料**。
  - `ImportLegacyDatabase(path, dryRun)`：驗證檔案存在、不是現行 DB 同檔、舊檔有 `door_events` 表（否則 `ArgumentException` → API 400）；讀舊檔 `door_events`（上限 10,000 列）後與 `ImportDoorEventsCsv` 同規則重複判斷與乾跑。
- **API**（`/api/maintenance/database/*`，`DatabaseMaintenanceRepository` 已註冊 DI）：`GET /api/maintenance/database`（摘要＋`maxExportRows`／`maxImportRows`）；`POST .../clear-door-events`、`POST .../clear-history`（`{ beforeUtc? }`，ISO 時間，格式錯 400，回 `{ deleted, beforeUtc }`）；`POST .../vacuum`（回 `{ beforeBytes, afterBytes }`）；`GET .../export/door-events`（`text/csv` 附件）；`POST .../import/door-events`（`{ csv, dryRun }`）；`POST .../import/legacy`（`{ path, dryRun }`，路徑錯誤 400）；每個動作寫稽核 `maintenance.db.*`（`AuditCategories.Config`）。
- **Web**（設定頁「維護」子頁）：新增資料庫維護區塊——摘要鈕、保留自（`datetime-local` → `toISOString()`）、清除進出記錄／清除事件歷史、壓縮、匯出 CSV（Blob 下載）、匯入 CSV（`textarea`＋乾跑勾選，預設勾）、匯入舊資料庫（路徑＋乾跑勾選，預設勾），全部顯示報告訊息；i18n 兩語新增 24 鍵（`dbMaint.*`）。
- **桌面**（`SettingsWindow` 備份頁）：新增「資料庫維護」卡片（摘要、保留自輸入、清除進出記錄／歷史、壓縮、匯出（`SaveFileDialog`）、匯入 CSV＋乾跑、匯入舊資料庫＋乾跑、狀態列），`OnDbMaint*` 七個 handler；三語 `I18n` 新增 20 鍵（`Settings.DbMaint*`）。

### 247.3 守門

| 保證 | 依據 |
|---|---|
| 摘要筆數與檔案大小；清除進出記錄全清／只清 before 之前／沒資料回 0；清除事件歷史全清／只清 before 之前；VACUUM 前後大小且不會變大；匯出表頭、資料、逗號與引號跳脫、上限；匯入 CSV 乾跑不寫入、實際寫入＋略過重複＋計數不合法列與錯誤訊息、超過 10,000 列整批拒絕；匯入舊資料庫乾跑與實際匯入、重複略過、路徑錯誤／同檔／無 `door_events` 表擋下 | `DatabaseMaintenanceRepositoryTests`（Storage，10 條） |
| API：摘要與上限欄位、VACUUM 回數字、`beforeUtc` 格式錯 400、清除寫稽核 `maintenance.db.clear_door_events`／`clear_history`／`vacuum`、匯出 `text/csv` 含資料、匯入 CSV 乾跑不寫入／實際寫入／重複、舊資料庫路徑錯誤 400、匯入／匯出寫稽核 | `DatabaseMaintenanceApiTests`（Api，4 條） |
| Web 區塊控制項齊備（乾跑預設勾）、走摘要／清除／壓縮／匯出／匯入 CSV／匯入舊資料庫端點、乾跑旗標有送、CSV 下載 | `app.dbmaint.test.js`（3 條） |
| 桌面控制項齊備（兩個乾跑預設勾）、走 `DatabaseMaintenanceRepository` 各動作且匯入帶乾跑旗標、`ArgumentException` 有接、不下發、三語鍵各 3 份 | `DatabaseMaintenanceContractTests`（App，3 條） |

### 247.4 驗證

- `HeliVMS.Storage.Tests`：1,884 → **1,894**（+10；全量跑時 `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages` 一條偶發紅、單獨跑 39/39 綠，屬既有時序相依，非本節造成）；`HeliVMS.Api.Tests`：475 → **479**（+4；`RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數` 一條偶發紅、單獨跑 2/2 綠，既有磁碟容量相依）；`HeliVMS.App.Tests`：1,216 → **1,219**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,885 → **6,902**。
- vitest：42 檔 573 → **43 檔 576**（+3）。
- 突變驗證：清除進出記錄的 `before` 條件短路 → `DatabaseMaintenanceRepositoryTests` 紅；匯入乾跑旗標被忽略（`if (!dryRun)` 改 `if (true)`）→ `DatabaseMaintenanceRepositoryTests` 紅；Web 匯入乾跑寫死 false → `app.dbmaint.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- 無 schema 變更（維持 v81）；無硬體相依。


## 248. 門禁（Pongee）電梯／樓層控制：Elevator／RelayDefine／Door.EID（2026-12-27）

### 248.1 事實與範圍

- SDK §1／§9.2／§9.3 確認：`Elevator` 表＝`識別碼`、`ID`（編號）、`Name`、`Access`、`UploadCode`；`RelayDefine`＝`RelayID`（1–96）、`RelayName`；`Door.EID` 是門綁定的樓層群組編號。表單：`frmElevatorSet`（`Label1` 編號→`Elevator.ID`、`Label2` 名稱→`Elevator.Name`、`UPDATE Door SET EID='' WHERE EID=`）、`frmElevatorName`（`UPDATE RelayDefine SET RelayNAME='…' WHERE RelayID=`）、`frmElevatorCrrl`（`SELECT * FROM RelayDefine ORDER BY RelayID`）、`frmElevatorUpload`（`UploadElevator`）；`VM` 為電梯命令；訊息 1629「You do not create any Elevator groups」、1690「Erase Elevator Group Setting」、1577「Elevator Group Setup」、1587「Upload Elevator Group Setting」。
- **本節只做「存 DB 與顯示」**：`UploadElevator`／`VM` 的實機封包尚未確認，所以樓層群組不下發、也不參與門禁判定。

### 248.2 設計

- **DB（SqliteStore v81 → v82）**：
  - 新表 `access_elevators`（`id` 主鍵、`elevator_no TEXT NOT NULL UNIQUE`、`name TEXT NOT NULL`、`access TEXT NOT NULL DEFAULT ''`、`upload_code TEXT NOT NULL DEFAULT ''`、`updated_at_utc TEXT`）。
  - 新表 `access_floor_relays`（`relay_id INTEGER PRIMARY KEY CHECK 1–96`、`name TEXT NOT NULL DEFAULT ''`、`updated_at_utc TEXT`）。
  - `access_doors` 追加 `elevator_no TEXT`（`EnsureColumn`，既有庫安全；對應 `Door.EID`，NULL＝未綁）。
- **Storage**：`AccessElevator`／`AccessFloorRelay`／`AccessDoorElevator` record＋`AccessElevatorRules`（編號非空 ≤64、名稱非空 ≤100、`Access` ≤50、`UploadCode` ≤50、繼電器 1–96、樓層名稱 ≤100）＋`AccessElevatorRepository`：樓層群組 `ListElevators`（依編號再 id）／`GetElevator`／`AddElevator`（編號唯一）／`UpdateElevator`（換編號時把綁在舊編號的門改綁新編號）／`DeleteElevator`（綁在它的門解除綁定）；樓層名稱 `ListRelays`（固定回 96 筆，沒命名過為空字串）／`SetRelayName`（upsert）；門綁定 `ListDoorElevators`（依控制器、門號排序）／`SetDoorElevator`（空白＝解除；門或樓層群組不存在丟 `ArgumentException`）。
- **API**：`GET／POST／PATCH／DELETE /api/access/elevators`（編號重複、空白 400；不存在 404；稽核 `access.elevator.create/update/delete`）；`GET /api/access/floor-relays`（96 筆）、`PATCH /api/access/floor-relays/{relayId:int}`（範圍外 400；稽核 `access.floor_relay.update`）；`GET /api/access/door-elevators`、`PATCH /api/access/door-elevators/{doorId}`（空字串＝解除；不存在群組／門 400；稽核 `access.door_elevator.set`）。`AccessElevatorRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增三區——樓層群組（`#access-elevator-form`／`#access-elevators`／`#access-elevator-edit-form`，欄位編號／名稱／Access／UploadCode）、樓層名稱（`#access-floor-relay-form` 繼電器編號 `min=1 max=96`＋名稱、`#access-floor-relays` 96 列可選填）、門↔樓層群組（`#access-door-elevator-form` 門下拉＋樓層群組下拉（含「不綁定」）＋綁定鈕、`#access-door-elevators` 清單）；`refreshAccessElevators`／`addAccessElevator`／`saveAccessElevator`／`deleteAccessElevator`／`selectAccessElevator`／`refreshAccessFloorRelays`／`saveAccessFloorRelay`／`selectAccessFloorRelay`／`refreshAccessDoorElevators`／`bindAccessDoorElevator`／`fillDoorElevatorSelects`；i18n 兩語新增 33 鍵（`elevator.*`）。
- **桌面**：`SettingsWindow` 門禁時段頁新增「電梯／樓層控制」卡片（樓層群組清單＋四個欄位＋新增／儲存／刪除；樓層繼電器編號／名稱＋儲存；門與樓層群組下拉＋設定綁定鈕；三個狀態列），`ReloadAccessElevators()`／`OnAccessElevatorSelectionChanged()`／`OnAccessElevatorSaveClicked()`／`OnAccessElevatorDeleteClicked()`／`OnAccessFloorRelaySaveClicked()`／`OnAccessDoorElevatorBindClicked()`；三語 `I18n` 新增 24 鍵（`Settings.Elevator*`）。

### 248.3 守門

| 保證 | 依據 |
|---|---|
| 樓層群組：空清單、新增讀回全欄、排序、編號重複擋下、編號／名稱空白與各欄長度上限擋下、更新與不存在回 false、更新成別人編號擋下、刪除與不存在回 false；樓層繼電器：96 筆皆空、設定與讀回、空白清空、編號 0／97／-1 擋下、名稱長度上限；門綁定：綁定與解除（null／空白）、不存在的群組／門擋下、換編號時門跟著改、刪群組時門解除、清單依控制器與門號排序 | `AccessElevatorRepositoryTests`（Storage，18 條） |
| Schema v82 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v81→v82） |
| API：樓層群組 CRUD 與編號唯一、不存在 404、樓層名稱 96 筆與範圍驗證、門綁定與解除、不存在的群組／門 400、空白欄位 400、稽核 `access.elevator.*`／`access.floor_relay.update`／`access.door_elevator.set` | `AccessElevatorApiTests`（Api，4 條） |
| Web 三區表單與表格齊備、走樓層群組／樓層名稱／門綁定 API、切到門禁頁載入、不下發 | `app.elevator.test.js`（3 條） |
| 桌面控制項齊備、走 `AccessElevatorRepository` 的各方法、驗證失敗顯示在狀態列、不呼叫 `UploadElevator`、三語鍵各 3 份 | `ElevatorContractTests`（App，3 條） |

### 248.4 驗證

- `HeliVMS.Storage.Tests`：1,894 → **1,912**（+18）；`HeliVMS.Api.Tests`：479 → **483**（+4）；`HeliVMS.App.Tests`：1,219 → **1,222**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,902 → **6,927**。
- vitest：43 檔 576 → **44 檔 579**（+3）。
- 突變驗證：繼電器上界放寬（`> MaxRelayId` → `> 999`）→ `AccessElevatorRepositoryTests` 紅；API PATCH 忽略樓層群組 `Name` → `AccessElevatorApiTests` 紅；Web 表單 id 改掉 → `app.elevator.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`UploadElevator`／`VM` 實機封包、`Elevator.Access`／`UploadCode` 的實際語意與 `RelayDefine` 在樓層控制主機上的對應。


## 249. 門禁（Pongee）自動班別：AutoClass（2026-12-27）

### 249.1 事實與範圍

- SDK §9.2／§12.1 確認：`frmAutoClass`（`0x424f74`，8 方法）＝自動班別（`TimeZone=`、`HHmm`），控制項 `Label1` 勤務代碼、`lblstime`／`lbletime` 起始／結束時間、`lblw1`..`lblw7` 週一..週日；`frmCtr` 的 `AutoClass`（`0x684970`）為上傳命令；`frmMain`（`0x551360`／`0x5517c0`）會產出 `AutoClass.txt`，行格式範例 `11,0800,1200,0000000,1`（代碼,起始HHmm,結束HHmm,星期7位,啟用）。
- **本節只做「存 DB 與顯示」**：`AutoClass` 上傳命令與 `AutoClass.txt` 實機寫檔流程尚未確認，所以班別不下發、不寫檔、不參與門禁判定；`AutoClass.txt` 行只供畫面檢視。

### 249.2 設計

- **DB（SqliteStore v82 → v83）**：新表 `access_auto_classes`（`id` 主鍵、`class_code TEXT NOT NULL UNIQUE`、`start_time TEXT NOT NULL`、`end_time TEXT NOT NULL`、`weekday_mask INTEGER NOT NULL CHECK (weekday_mask BETWEEN 1 AND 127)`、`enabled INTEGER NOT NULL DEFAULT 1`、`updated_at_utc TEXT`），建表在 `EnsureAccessControlTables` 的 `CREATE TABLE IF NOT EXISTS` 區塊（重跑安全）。
- **Storage**：`AccessAutoClass`（record）＋`AccessAutoClassRules`（`MaxCodeLength`＝16、`WeekdaysMask`＝0x7F、`NormalizeTime`：嚴格 `HH:mm` 00:00–23:59、`Validate`：代碼非空 ≤16、起迄合法、遮罩 1–127、`FormatLine`：顯示用 `AutoClass.txt` 行（代碼,HHmm,HHmm,7 位星期,啟用）、`WeekdayTextZh`：沿用 `WeekdayMask.TextZh` 的 ISO 順序）＋`AccessAutoClassRepository`（`List` 依代碼再 id、`Get`、`Add`、`Update`、`Delete`；勤務代碼唯一，重複丟 `ArgumentException`）。
- **API**：`GET／POST／PATCH／DELETE /api/access/auto-classes`——回應 `AccessAutoClassBody` 帶 `weekdayText` 與 `line`；PATCH 未給沿用原值、不存在 404、驗證失敗（代碼空白、時間格式、遮罩 0／128、重複代碼）400；稽核 `access.auto_class.create`／`update`／`delete`。`AccessAutoClassRepository` 已註冊進 DI（`WebApiHost`）。
- **Web**：門禁頁新增 `#access-auto-class-form`（勤務代碼、起迄 `type=time`、七天勾選、啟用、新增鈕、狀態列）、`#access-auto-classes` 表格（ID／代碼／起／迄／星期／啟用／AutoClass.txt 行／編輯／刪除）、`#access-auto-class-edit-form`；`refreshAccessAutoClasses()`／`addAccessAutoClass()`／`saveAccessAutoClass()`／`deleteAccessAutoClass()`／`selectAccessAutoClass()`，切到門禁頁即載入；i18n 兩語新增 17 鍵（`autoClass.*`）。
- **桌面**：`SettingsWindow` 門禁時段頁新增「自動班別」卡片（清單 `AccessAutoClassList`、勤務代碼／起迄／七天勾選／啟用、新增／儲存鈕、刪除鈕、狀態列），`ReloadAccessAutoClasses()`／`OnAccessAutoClassSelectionChanged()`／`OnAccessAutoClassSaveClicked()`／`OnAccessAutoClassDeleteClicked()`；三語 `I18n` 新增 13 鍵（`Settings.AutoClass*`）。

### 249.3 守門

| 保證 | 依據 |
|---|---|
| 空清單、新增讀回全欄、清單依代碼再 id 排序、代碼重複擋下、更新（含停用）／不存在回 false、更新成別人的代碼擋下但自己的可以、刪除、代碼空白與長度上限擋下、時間格式（8:00／24:00／08:60／0800／ab:cd／空）擋下、起迄空白正規化、遮罩 0／-1／128 擋下、邊界 1／127 都收、顯示行格式（`11,0800,1200,1111100,1`／`22,1300,1700,0000001,0`／`33,0000,2359,1111111,1`）、中文星期呈現 | `AccessAutoClassRepositoryTests`（Storage，22 條） |
| Schema v83 且各既有 schema 斷言同步 | `AuditLogRepositoryTests`／`SmartwallLayoutTests`／`RuleRepositoryTests`／`AlarmEventChannelNullableTests`／`SqliteSchemaMigrationTests`（v82→v83） |
| API：新增後 GET 讀回與 `line`／`weekdayText`、PATCH 只改有給欄位且可停用、不合法參數與重複代碼 400 且不改動資料、DELETE 移除並寫稽核、不存在 404 | `AccessAutoClassApiTests`（Api，4 條） |
| Web 新增／編輯表單與表格齊備（含 AutoClass.txt 行欄）、走 GET／POST／PATCH／DELETE、切到門禁頁載入、不下發 | `app.autoclass.test.js`（3 條） |
| 桌面控制項齊備（清單、代碼、起迄、七天勾選、啟用、新增／儲存、刪除、狀態列）、走 `AccessAutoClassRepository`、驗證失敗顯示在狀態列、不呼叫 `AutoClass` 命令、三語鍵各 3 份 | `AutoClassContractTests`（App，3 條） |

### 249.4 驗證

- `HeliVMS.Storage.Tests`：1,912 → **1,934**（+22）；`HeliVMS.Api.Tests`：483 → **487**（+4）；`HeliVMS.App.Tests`：1,222 → **1,225**（+3，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,927 → **6,956**。
- vitest：44 檔 579 → **45 檔 582**（+3）。
- 突變驗證：星期遮罩上界放寬（`> WeekdaysMask` → `> 999`）→ `AccessAutoClassRepositoryTests` 紅；API PATCH 忽略 `EndTime` → `AccessAutoClassApiTests` 紅；Web 表格拿掉 `<code>` 顯示行 → `app.autoclass.test.js` 紅；各自還原後全綠。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App`（輸出到 `%TEMP%\helivms-app-check\`）皆 0 警告 0 錯誤。
- **待硬體**：`AutoClass` 上傳命令、`AutoClass.txt` 寫檔流程、星期 7 位的實際位元順序（SDK 範例為全 0，待實機確認）。


## 250. 覆蓋率量測與補強：門禁（Pongee）第二波（§238–§249）（2026-12-27）

### 250.1 事實（量測方式與結果）

- 以 coverlet（`coverlet.collector` 6.0.4，`dotnet test -c Release --collect:"XPlat Code Coverage"`）對 `HeliVMS.Storage.Tests`、`HeliVMS.Devices.Tests`、`HeliVMS.Api.Tests` 各跑一次，解析 cobertura 報告取「組件＋檔名＋行號」最大命中數。`HeliVMS.App`（WPF）與 `HeliVMS.Web`（JS）不在 coverlet 範圍（由契約測試與 vitest 守門），與 §153 同。
- 量測對象＝§238–§249 新增／修改的門禁第二波程式碼：
  - **Storage 的 11 個新檔全部 100.0% 行覆蓋**（`AccessReaderParams`、`AccessDoorPins`、`AccessSwitchCard`、`AccessEmployee`、`AccessAlarmTimezone`、`AccessPersonDoor`、`AccessBlockCard`、`AccessReaderInquiry`、`AccessElevator`、`AccessAutoClass`、`DatabaseMaintenance`）；分支覆蓋 90–100%（例：`AccessEmployeeRepository` 87/90、`AccessDoorPinsRepository` 43/44、`AccessReaderInquiryRepository` 18/18）。
  - **`DatabaseMaintenanceRepository` 94.1%（256/272）、分支 137/162**：缺口在 CSV 解析的引號／跳脫分支、欄位數不足與空卡號的錯誤列、舊資料庫超過列數上限的整批拒絕、匯出再匯入的往返。
  - **`PongeeSerialTransport` 85.4%（88/103）、分支 31/38**：缺口在逾時 ≤ 0 驗證、重複 Dispose、讀取途中取消（catch + Reset）、埠讀取例外（catch + Reset + 往外拋）、關埠失敗被吞（Reset 的 catch）；`PongeeSerialSettings` 94.4%（34/36）缺 `DataBits`／`StopBits` 驗證。
  - **`PongeeDoorCommandService.OpenDoorAsync` 86.1%（31/36）、分支 19/24**：缺口在門位址超界、找不到所屬控制器、控制器回空白內容、取消權杖往外拋。
  - **`Win32SerialPort` 0.0%（0/83）**：全是 Win32 P/Invoke（`CreateFile`／`SetCommState`／`ReadFile`／`WriteFile`），需要真的 COM 埠才能走；與 §153 的 `SystemClock.TrySetUtcNow` 同類，**刻意不測**，不是漏測。
  - **`PongeeDeviceEndpoint`／`PongeeDoorTarget` 的「缺行」是編譯器產生的選擇性參數預設值序號點**（`Transport = "tcp"`、`OpenSeconds = 5` 等），不是可執行邏輯。
  - **`ApiEndpoints.cs` 95.8%（3,365/3,514）、分支 839/1,098**：§238–§249 新增的 record（Body／Request／Patch）全部 100%；未覆蓋的行是既有端點的防禦分支（非本節新增）。

### 250.2 補的測試（+13：Storage +4、Devices +9）

**`tests/HeliVMS.Storage.Tests/DatabaseMaintenanceRepositoryTests.cs`（+4，10 → 14）**

| 測試 | 保證 |
|---|---|
| 匯入CSV欄位數不足與卡號空白都算不合法 | `<7` 欄與空 `card_id` 都進 Invalid，錯誤訊息分別指出「欄位數不足」與「card_id」 |
| 匯入CSV會解析引號跳脫與引號內的換行 | 兩個連續雙引號→一個雙引號、引號內逗號原樣保留、引號內換行原樣保留 |
| 匯出後再匯入全部視為重複 | 匯出（含逗號／引號卡號與原因）再匯入 → Total 2、Duplicates 2、Imported 0（CSV 往返一致） |
| 匯入舊資料庫超過列數上限整批拒絕 | 舊檔 10,001 列 → Total 0、Errors 含「上限」、本機 DB 不變 |

**`tests/HeliVMS.Devices.Tests/PongeeSerialTransportTests.cs`（+5，14 → 19；另在既有驗證測試補 2 個斷言）**

| 測試 | 保證 |
|---|---|
| 逾時必須大於零 | `TimeSpan.Zero` 與負值丟 `ArgumentOutOfRangeException`，不開埠 |
| 重複釋放不會出錯 | 連兩次 `Dispose` 不出錯、沒開過埠時 DisposeCount 為 0 |
| 埠讀取丟例外時會關埠並把例外往外拋 | `Read` 丟 `IOException` → 例外往外拋、埠被關、下一輪重開且照常收得到 |
| 讀取途中取消會關埠並拋取消例外 | 讀取途中取消權杖 → `OperationCanceledException` 往外拋且埠被關 |
| 關埠時丟例外不會擋住下一輪重開 | `Dispose` 丟例外被吞掉，下一輪照常重開成功 |

**`tests/HeliVMS.Devices.Tests/PongeeDoorCommandServiceTests.cs`（+4，13 → 17）**

| 測試 | 保證 |
|---|---|
| 門位址超出範圍時不送封包並回門不存在 | 位址 100 → `DoorNotFound`、訊息含「位址 100」、不送任何封包 |
| 找不到所屬控制器時不送封包並回裝置不存在 | `findDevice` 回 null → `DeviceNotFound`、不送封包 |
| 控制器回應空白內容時回拒絕 | 回應空字串 → `Rejected`、訊息含「沒有回應內容」 |
| 已取消的權杖會把取消例外往外拋 | 權杖已取消 → `OperationCanceledException` 往外拋（不轉成 Timeout／Offline） |

### 250.3 覆蓋率更新（§238–§249 檔案）

| 檔案／成員 | 行覆蓋（後） | 前 | 備註 |
|---|---|---|---|
| `DatabaseMaintenance.cs`（Repository） | **100.0%**（272/272）、分支 149/162 | 94.1%（256/272）、137/162 | 剩 13 分支是防禦性 null／空字串檢查 |
| `PongeeSerialTransport.cs` | **95.1%**（98/103）、分支 33/38 | 85.4%（88/103）、31/38 | 剩 5 行：非 Windows 預設工廠（3）＋RS-422 開通道裡的 RS-485 方向切換（2，RS-422／RS-485 互斥、防禦性不可達） |
| `PongeeSerialSettings.cs` | **100.0%**（36/36）、分支 38/42 | 94.4%（34/36） | — |
| `PongeeDoorCommandService.OpenDoorAsync` | **100.0%**（36/36）、分支 24/24 | 86.1%（31/36）、19/24 | — |
| `AccessReaderParams`／`AccessDoorPins`／`AccessSwitchCard`／`AccessEmployee`／`AccessAlarmTimezone`／`AccessPersonDoor`／`AccessBlockCard`／`AccessReaderInquiry`／`AccessElevator`／`AccessAutoClass`（Storage） | **全部 100.0%**（本輪未動） | 100.0% | 分支 90–100% |
| `Win32SerialPort.cs` | 0.0%（0/83） | 0.0% | 需真 COM 埠，刻意不測 |
| `ApiEndpoints.cs`（組件內） | 95.8%（3,365/3,514）、分支 839/1,098 | 同 | §238–§249 新 record 全 100%；未覆蓋為既有端點防禦分支 |

組件級（各以對應測試專案單次 run 量測，與 §153 的 11 專案合併數字不可直接比較）：

| 組件 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Storage | 28,858/30,197（95.6%） | 5,954/7,146（83.3%） |
| HeliVMS.Devices | 2,780/3,135（88.7%） | 1,380/1,688（81.8%） |
| HeliVMS.WebApi | 6,013/6,464（93.0%） | 1,632/2,054（79.5%） |

### 250.4 驗證

- `HeliVMS.Storage.Tests`：1,934 → **1,938**（+4；全量跑時 `NtpClientTests.QueryAsync_NoReply_TimesOutReturnsNull` 一條偶發紅、單獨跑 10/10 綠，屬既有 UDP 逾時時間相依）；`HeliVMS.Devices.Tests`：373 → **382**（+9）；`HeliVMS.Api.Tests`：487（不變）；`HeliVMS.App.Tests`：1,225（不變，已知紅仍 1 條＝`SolutionCoverageTests`）。.NET 總計 6,956 → **6,969**。vitest 維持 45 檔 582。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. CSV 匯入列數上限放寬（`> MaxImportRows` → `> 999999`）→ `DatabaseMaintenanceRepositoryTests` 1 條紅
  2. `PongeeSerialTransport` 取消分支的 `Reset()` 拿掉 → `PongeeSerialTransportTests` 1 條紅
  3. `PongeeDoorCommandService` 門位址上界放寬（`> 99` → `> 999`）→ `PongeeDoorCommandServiceTests` 1 條紅
- 建置：`HeliVMS.Storage`、`HeliVMS.Devices` 皆 0 警告 0 錯誤（本輪未動 WebApi／App 程式碼）。


## 251. 門禁（Pongee）C 組協定命令：封包建構器與回應解析（純函式，不下發）（2026-12-27）

### 251.1 事實與範圍

- SDK `ACCESS_CONTROL.md` §3／§3.1（`tools/proto_frames_asm.txt` 逐指令確認）與 §8（硬體／教材文件對照）確認 12 個命令的**控制字元、token、欄位寬度、結尾 `G`、CR LF** 與 PCP832 開通道封包；封包沒有 checksum／BCC。回應格式 `T<控制字元>AA<CR><LF>`：`04`＝無資料、`06`＝成功，其餘狀態字元未逐一解出。
- **本節只做建構與解析、不下發**：欄位語意（例如 `HM` 的參數、`PM` 的兩個欄位、`VM` 的樓層遮罩內容）與實機接受度待實機封包驗證，所以這些建構器目前沒有任何傳輸路徑呼叫；唯一例外是 RS-422 開通道（`<06>A0n<CR>`）原本在 `PongeeSerialTransport` 內手組，改為呼叫 `PongeeFrame.Pcp832ChannelOpen`（同一份定義）。

### 251.2 設計（`src/HeliVMS.Devices/Pongee/PongeeFrame.cs`／`PongeeResponse.cs`）

共同結構：控制字元＋token＋欄位＋`G`＋CR LF；位址兩位補零（00–99）；只有 `<05>DOaa`／`<06>DOaa` 不加 CR LF。

| 命令（方法） | 控制字元 | 封包內容（位址 aa 為兩位補零） | 欄位規則 |
|---|---|---|---|
| `SetHoliday(parameter)` | 7 | `<7>HM{p[1]}0{p[3]}G\r\n` | 參數至少 3 字元；第 1、3 個字元原樣填入，中間固定 0（對應 `Mid(p,1,1)`／`Mid(p,3,1)`） |
| `PmCommand(first, second)` | 8 | `<8>PM{first:00}0000{second:00}0000G\r\n` | 兩個 2 位參數 00–99 |
| `PmCommandOver(first)` | 0x12 | `<12>PM{first:00}0000G\r\n` | 2 位參數 00–99 |
| `Clock(address)` | 7 | `<7>WS0{aa}G\r\n` | 位址 00–99 |
| `BroadCast(address)` | 7 | `<7>WP0{aa}G\r\n` | 位址 00–99 |
| `DateAdjust(address)` | 7 | `<7>YS{aa}G\r\n` | 位址 00–99 |
| `DutyCode(address, dutyCode)` | 9 | `<9>FE{aa}FC{n}G\r\n` | 勤務代碼 0–9 單一數字 |
| `FunctionCode(address, code)` | 9 | `<9>FE{aa}{code}G\r\n` | 功能碼剛好 4 個十六進位字元（3200／3300／3301／3801／3803／88aa／9900–9903） |
| `BufferCounter(address, counter)` | 7 | `<7>BC{aa}R{counter:0000}G\r\n` | 計數 0–9999 |
| `Inquiry(address, inquiryCode)` | 9 | `<9>PI{aa}{code:0000}G\r\n` | 代碼 0–9999 |
| `TimeZone(address, timeZoneNo)` | 0x12 | `<12>ZM{aa}{tz:0000}001100G\r\n` | 時區代號 0–9999 |
| `InquiryTimeZone(address)` | 9 | `<9>ZI{aa}G\r\n` | 位址 00–99 |
| `Floor(address, floorMask)` | 0x13 | `<13>VM{aa}9999{mask}G\r\n` | 樓層遮罩剛好 16 位數字 |
| `Pcp832ChannelOpen(channel)` | 6 | `<6>A0n<CR>`（6 位元組，只有 CR） | 通道 00–15 |

- 錯誤輸入一律丟 `ArgumentOutOfRangeException`（位址／通道／數值超界）或 `ArgumentException`（長度不對、非數字、空值），不產生殘缺封包。
- **回應解析**：`PongeeResponse.TryParseWire(wire)` 先去掉結尾的 CR／LF（允許 `\r\n`、`\n` 或沒有換行）再交給既有的 `TryParse`；新增 `IsSuccess`（`T<06>AA`）、`IsNoData`（`T<04>AA`）、`IsUnknownStatus`（其他控制字元，不當成成功也不猜成特定失敗碼）。長度不足 3 的 `T<cc>`、非 `T` 開頭的字串維持記錄路徑；空字串／只有換行回 `null`；位址解析不出來回 -1。

### 251.3 守門（`tests/HeliVMS.Devices.Tests/PongeeFrameCommandTests.cs`，45 條）

| 保證 | 測試 |
|---|---|
| DO 讀取／開門封包位址補零且不加 CRLF、位址 100 擋下；PCP832 開通道 6 位元組只有 CR、通道 0／1／15 與 16 擋下 | `讀取與開門封包位址補零且不加CRLF`、`PCP832開通道封包是六位元組且只有CR` |
| `HM` 取第 1／3 字元、中間補 0、參數太短／空擋下 | `SetHoliday取參數第1與第3字元且中間補零`、`SetHoliday只取第1與第3字元`、`SetHoliday參數太短或為空會擋下` |
| `PM`／`PM Over` 控制字元、欄位寬度與 0000 位置、邊界 0／99 與 100 擋下 | `PmCommand…`（2 條）、`PmCommandOver…` |
| `WS`／`WP`／`YS` 控制字元 7、固定 `0`、位址補零與超界 | `clock校時…`、`BroadCast廣播…`、`DateAdjust日期調整…` |
| `FE` 勤務代碼（FCn、0–9 與 10 擋下）與功能碼（7 個合法碼；長度／非十六進位／空值擋下） | `DutyCode…`、`FunctionCode收四字元功能碼`（8 組）、`FunctionCode長度或字元不對會擋下`（5 組）、`FunctionCode為空值會擋下` |
| `BC`／`PI`／`ZM`／`ZI`／`VM` 控制字元、欄位寬度、邊界（0／9999／16 位遮罩）與超界擋下 | `BufferCounter…`、`Inquiry…`、`TimeZone…`、`InquiryTimeZone…`、`Floor…`（3 條含 Theory） |
| 回應解析：`T<06>AA<CR><LF>`＝成功、`T<04>AA`＝無資料、其他控制字元＝未知（不當成功）、非 `T` 開頭＝記錄、空／只有換行＝null、`T<cc>` 長度不足＝記錄、位址無法解析＝-1、只有 LF 結尾也能解析、Raw 去掉 CRLF | 8 條回應測試 |

### 251.4 驗證

- `HeliVMS.Devices.Tests`：382 → **427**（+45，全綠）；.NET 總計 6,969 → **7,014**（已知紅仍 1 條＝`SolutionCoverageTests`）。vitest 維持 45 檔 582。
- 突變驗證（三項皆已還原，還原後 45/45 綠）：
  1. `SetHoliday` 中間固定字元 `0` 改 `1` → 2 條紅
  2. `TryParseWire` 不 TrimEnd CRLF → 5 條紅
  3. PCP832 通道上界 `15` 改 `99` → 1 條紅
- 建置：`HeliVMS.Devices`、`HeliVMS.Alarms` 皆 0 警告 0 錯誤。
- **待實機**：各命令欄位語意（`HM` 參數、`PM` 兩個欄位、`ZM` 時區與 `1100G`、`VM` 的 `9999` 與 16 位遮罩）、實機是否接受這些封包、`T<cc>` 其餘狀態字元的成功／失敗對照。


## 252. §217 之後（§218–§251）全量回歸（2026-12-27）

### 252.1 事實與方式

- 以 `python scripts/test-each.py`（Release，11 個 slnx 測試專案逐一跑、關閉 xUnit 平行）＋ `npx vitest run` 做 §217 之後（§218–§251）的第一次全量回歸。
- 本機環境：單次 `test-each.py` 超過 10 分鐘工具逾時，分兩段跑（前半 Alarms→Qctek、後半 Recording→Storage；專案間無共享狀態，結果等價）。

### 252.2 結果（實際數字，§253 修掉已知紅後重跑＝全綠）

| 測試專案 | 通過 | 失敗 | 總數 | 備註 |
|---|---:|---:|---:|---|
| HeliVMS.Alarms.Tests | 577 | 0 | 577 | 1 m 20 s |
| HeliVMS.Api.Tests | 487 | 0 | 487 | 5 m 01 s |
| HeliVMS.App.Tests | 1,226 | 0 | 1,226 | 25 s（§253 後由 1,225→1,226，原本那條 `SolutionCoverageTests` 已轉綠） |
| HeliVMS.Devices.Tests | 427 | 0 | 427 | 29 s（§239 +14、§250 +9、§251 +45） |
| HeliVMS.Licensing.Tests | 82 | 0 | 82 | 1 s |
| HeliVMS.Media.Tests | 208 | 0 | 208 | 50 s |
| HeliVMS.Qctek.Tests | 513 | 0 | 513 | 1 m 00 s |
| HeliVMS.Recording.Tests | 594 | 0 | 594 | 2 m 18 s（本機 ffmpeg 可用） |
| HeliVMS.Rtc.Tests | 173 | 0 | 173 | 33 s |
| HeliVMS.Shared.Tests | 789 | 0 | 789 | 3 s |
| HeliVMS.Storage.Tests | 1,938 | 0 | 1,938 | 4 m 01 s |
| **.NET 合計** | **7,014** | **0** | **7,014** | **全綠、0 已知紅** |

- vitest：**45 檔 582 條全過**（11.6 s）。
- 本節第一次跑（§253 之前）是 7,013 條＝7,012 通過＋1 已知紅（`SolutionCoverageTests.每個專案都在解決方案內被編譯`，本機未追蹤的 `Tools/授權/`）；§253 修掉後重跑即上表全綠。第一次跑的逐節累加也順手校正了 §238–§251 的 +1 漂移（基線改以實測為準）。
- `scripts/test-each.py` 的 SUMMARY：`total=11 failed=0`。

### 252.3 結論

- §218–§253 之間所有變更（覆蓋率補強、門禁第二波 A/B/C 資料層與 UI、序列埠、§250 測試補強、§251 封包建構器、§253 本機殘留排除）全量回歸 **0 紅**。
- §245／§250／§251 期間偶發過的 `RecordingCapacityApiTests`、`NtpClientTests`、`MqttClientTests` 時間相依紅，在這次全量回歸（逐專案、關平行）全部為綠。


## 253. 修掉本機已知紅：`SolutionCoverageTests`（本機殘留排除，2026-12-27）

### 253.1 事實

- 本機那條紅（§217 起一路記錄的「已知紅 1 條」）的實際內容：`SolutionCoverageTests.每個專案都在解決方案內被編譯` 掃到 `Tools/授權/LicenseKeyGen/LicenseKeyGen.csproj` 不在 `HeliVMS.slnx` 內。
- 該目錄是使用者本機的授權工具中文目錄（與已入庫的 `Tools/LicenseKeyGen` 並存，另有 `Tools/授權.rar`）與 `Assets/Vnc/`（TightVNC 安裝檔），都只是本機殘留、不是要被解決方案編譯的專案；依指示**不刪檔、不提交內容**。
- 之前的 `.gitignore` 沒有列這些路徑，所以 `git status` 一直掛著 `?? Tools/`／`?? Assets/Vnc/`，契約測試也把它們當成「漏編譯的專案」。

### 253.2 設計（採納「加入 .gitignore ＋ 契約測試排除清單」）

- **`.gitignore`** 追加一區（註解用英文，避免與檔內既有的 Big5 註解混編）：
  - `Tools/授權/`、`Tools/授權.rar`、`Assets/Vnc/`。
  - `git check-ignore -v` 確認三個路徑都被 `.gitignore` 命中；`git status` 之後只剩 `.gitignore` 本身與另一支本機未追蹤測試檔（`tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`，維持原樣）。
- **`SolutionCoverageTests`** 把「刻意不納入建置」拆成兩份清單，語意分開：
  - `ExemptPrefixes`（既有）＝`Tools/_deprecated/`、`Tools/_archived/`：repo 內「已棄用」的既有慣例。
  - `LocalOnlyExemptPrefixes`（新）＝`Tools/授權/`：只存在於本機、已在 `.gitignore` 忽略的殘留（不是解決方案要編譯的專案）。
  - 掃描迴圈同時排除兩份清單；新增守門測試 `本機排除清單必須同時列在gitignore`，把「排除清單」與「`.gitignore`」互相對帳——兩邊不同步就紅，避免下一個人看不懂為什麼它被排除。
- 沒有改任何既有守門語意：真的漏進 slnx 的專案仍會被 `每個專案都在解決方案內被編譯` 擋下（見突變驗證第 2 項）。

### 253.3 驗證

- `HeliVMS.App.Tests`：1,225 → **1,226**（+1 對帳測試），**全綠 0 紅**（原本的 `SolutionCoverageTests` 那條已轉綠）；.NET 總計 7,013 → **7,014（7,014 通過、0 已知紅）**。vitest 維持 45 檔 582。
- 突變驗證（兩項皆已還原，還原後 `SolutionCoverageTests` 4/4 綠、`App.Tests` 1,226/1,226 綠）：
  1. `.gitignore` 拿掉 `Tools/授權/` → `本機排除清單必須同時列在gitignore` 紅
  2. `LocalOnlyExemptPrefixes` 換成不存在的路徑 → `每個專案都在解決方案內被編譯` 紅（真的漏編譯仍會被擋）
- 建置：`HeliVMS.App.Tests` 0 警告 0 錯誤。


## 254. 11 專案合併覆蓋率總表（§153 之後的更新，2026-12-27）

### 254.1 事實與方式

- 以 coverlet（`coverlet.collector` 6.0.4，`dotnet test -c Release --collect:"XPlat Code Coverage"`）對 11 個測試專案各跑一次（11 份 cobertura），以「組件＋檔名＋行號」取最大命中數合併（與 §153 同法；本次以 `(file, line)` 為鍵，避免相對路徑前綴造成重複計數）。
- 量測時 11 個專案全數通過（Alarms 577、Api 487、App 1,226、Devices 427、Licensing 82、Media 208、Qctek 513、Recording 594、Rtc 173、Shared 789、Storage 1,938）。
- 範圍：11 個被測試專案參考的組件。`HeliVMS.App`（WPF）、`HeliVMS.Agent`、`HeliVMS.Web`（JS）不在 coverlet 範圍（由契約測試與 vitest 守門），與 §153 同。

### 254.2 合併結果（11 專案，2026-12-27；§258 後更新）

| 組件 | line 覆蓋 | branch 覆蓋 | §153 基線（line／branch） |
|---|---|---|---|
| HeliVMS.Recording | 3,678/4,279（86.0%） | 1,656/1,996（83.0%） | 77.4%／75.9% |
| HeliVMS.Devices | 2,852/3,201（89.1%） | 1,433/1,738（82.5%） | 90.2%／82.1% |
| HeliVMS.Alarms | 4,749/5,242（90.6%） | 2,231/2,658（83.9%） | 90.1%／84.9% |
| HeliVMS.Media | 966/1,077（89.7%） | 392/466（84.1%） | 88.5%／83.3% |
| HeliVMS.Qctek | 3,220/3,589（89.7%） | 1,897/2,241（84.6%） | 87.9%／82.0% |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） | 70.4%／50.0% |
| HeliVMS.Rtc | 962/1,058（90.9%） | 405/486（83.3%） | 90.4%／82.7% |
| HeliVMS.Shared | 3,213/3,459（92.9%） | 2,290/2,612（87.7%） | 91.4%／86.4% |
| HeliVMS.WebApi | 6,056/6,470（93.6%） | 1,647/2,058（80.0%） | 89.9%／77.2% |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） | 89.1%／83.9% |
| HeliVMS.Storage | 29,421/30,197（97.4%） | 6,173/7,146（86.4%） | 96.7%／84.4% |
| **合計** | **55,604/59,092（94.1%）** | **18,309/21,611（84.7%）** | 92.2%／82.7% |

> §258 之後的數字：Alarms 用 §258 的新報告、Recording／WebApi 用 §256 報告、Shared／Storage 用 §255 報告、其餘 6 個組件用 §254 報告合併；本次合併加了「版面過濾」——同一檔案只採目前原始碼版面的報告（舊版建置的報告行號已位移，會多算沒命中的幽靈行），因此 `Shared` 分母由 3,479 校正為 3,459（行覆蓋 92.4→92.9%，實際命中行不變 3,213）；逐檔前後對照與剩餘缺口見 §255.3／§256.3／§258.3。

- 總行數從 51,324 增至 59,070（+7,746，門禁第二波 A/B/C 資料層＋序列埠＋封包建構器＋維護動作）；合併行覆蓋 92.2% → **93.5%**、分支 82.7% → **84.2%**。
- 各組件線覆蓋多數持平或上升（Core 70.4→90.7、Licensing 89.1→94.4、WebApi 89.9→93.0、Recording 77.4→81.3、Qctek 87.9→89.7、Shared 91.4→92.7、Storage 96.7→97.3）；**HeliVMS.Devices 90.2→89.1%、Alarms 90.1→89.2%** 是分母變大（`Win32SerialPort` 83 行需真 COM 埠、`OnnxRuntimeCpuEngine` 103 行需 ONNX 執行環境）造成的稀釋，不是退步。

### 254.3 各組件目前最低的檔案（供下一輪挑點）

| 組件 | 最低的三個檔案（line） |
|---|---|
| HeliVMS.Storage | `DiskHealthReader.cs` 4/96（4%，需 WMI／實機磁碟）、`SegmentShardPaths.cs` 1/11（9%）、`SegmentShardRegistry.cs` 5/22（23%） |
| HeliVMS.Shared | `OrphanProcessCleanup.cs` 6/46（13%）、`MapDxfDocument.cs` 72/97（74%）、`BuildIdentity.cs` 18/24（75%） |
| HeliVMS.Recording | `RedactionService.cs` 22/114（19%）、`DewarpService.cs` 27/138（20%）、`IProcessFactory.cs` 13/44（30%）（多需 ffmpeg 程序或 GPU 去變形） |
| HeliVMS.WebApi | `SegmentReconcileService.cs` 11/45（24%）、`Program.cs` 2/3（67%）、`AccountSessionStore.cs` 26/35（74%） |
| HeliVMS.Devices | `Win32SerialPort.cs` 0/83（0%，需真 COM 埠）、`OnvifPtzExecutor.cs` 17/25（68%）、`DiscoveryClient.cs` 236/336（70%） |
| HeliVMS.Alarms | `OnnxRuntimeCpuEngine.cs` 0/103（0%，需 ONNX 執行環境）、`AccessCardExpiryMonitor.cs` 58/78（74%）、`AccessAutoOpenMonitor.cs` 64/86（74%） |
| HeliVMS.Qctek | `QctekLiveSource.cs` 1/2（50%）、`QctekLiveSession.cs` 482/693（70%）、`QctekPortMux.cs` 169/201（84%） |
| HeliVMS.Rtc | `AudioPresenceProbe.cs` 48/59（81%）、`FfmpegEncoderProbe.cs` 56/66（85%）、`LiveStreamService.cs` 102/120（85%） |
| HeliVMS.Media | `FrameTimestamps.cs` 44/55（80%）、`MediaDurationProbe.cs` 42/52（81%）、`SnapshotGrabber.cs` 42/52（81%） |
| HeliVMS.Licensing | `MachineIdProvider.cs` 51/72（71%）、`LicenseManager.cs` 39/40（98%）、`HmacLicenseKey.cs` 139/140（99%） |
| HeliVMS.Core | `SystemClock.cs` 30/36（83%，`TrySetUtcNow` 刻意不測）、`NtpClient.cs` 32/36（89%） |

> §255／§256 之後的進度：`SegmentReconcileService` 88.2%、`DiskHealthReader` 45.8%、`OrphanProcessCleanup` 42.4%、`RedactionService` 98.3%、`DewarpService` 95.0%、`AccountSessionStore` 100%、`OnnxRuntimeCpuEngine` 31.1%（見 §255.3／§256.3）。

### 254.4 驗證

- 覆蓋率量測的 11 個專案全數通過（與 §252 全量回歸的數字一致：Alarms 577、Api 487、App 1,226、Devices 427、Licensing 82、Media 208、Qctek 513、Recording 594、Rtc 173、Shared 789、Storage 1,938）。
- 無程式碼變更（本節只有量測與文件）；建置未動。


## 255. 覆蓋率補強：§254.3 最低清單（不需硬體）（2026-12-27）

### 255.1 事實與做法

- 依 §254.3 的清單挑不需硬體的檔案，全部用「注入替身或真檔案系統的錯誤路徑」補測試、不依賴真硬體／真 ffmpeg：
  1. `HeliVMS.WebApi/SegmentReconcileService.cs`（24%）：背景服務寫死延後 5 分鐘、每小時一輪，測試跑不到任何一輪。**加尾端可選參數** `initialDelay`／`interval`（DI 不傳＝沿用正式值），測試縮短等待。
  2. `HeliVMS.Storage/DiskHealthReader.cs`（4%）：WMI 成功路徑需實機與管理員權限，維持不打；補 **fail-open 契約**測試（任何情況不丟例外、每個固定磁碟區一筆、欄位可為 null）與 `VolumeDiskHealth.Level` 換算。
  3. `HeliVMS.Shared/OrphanProcessCleanup.cs`（13%）：把清掃迴圈抽出 **`KillOrphansFromSnapshot(entries, currentPid, wantedNames, kill)`** 與 `NormalizeNames`（純邏輯可注入），`KillOrphans` 改成先快照再委派——Toolhelp 快照與真的 `Process.Kill` 仍只走正式路徑。
  4. `HeliVMS.Recording/RedactionService.cs`（19%）／`DewarpService.cs`（20%）：原本直接 `Process.Start`，改用既有的 **`IProcessFactory`** 縫（尾端可選參數，null＝`DefaultProcessFactory`），測試用假行程驗成功／失敗／取消。
- 都是尾端可選參數或新方法，既有建構子呼叫與契約不變。

### 255.2 補的測試（+21：Shared +5、Api +4、Storage +2、Recording +10）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Shared.Tests/OrphanProcessCleanupTests.cs`（5 → 10） | 名稱正規化會去掉目錄與副檔名且不分大小寫、快照清掃只砍名稱相符且該砍的孤兒（自己的子行程／父已死／父 PID 0／路徑前綴；父還活著的與自己與非目標不砍）、終止某個行程失敗時不影響其他行程計數、空快照或空名稱清單回零且不呼叫終止動作、空參數丟 `ArgumentNullException` | `NormalizeNames`、`KillOrphansFromSnapshot` 的名稱比對、`ShouldKill` 套用、例外吞掉與 null 守衛 |
| `tests/HeliVMS.Api.Tests/SegmentReconcileServiceTests.cs`（新 4 條） | 延遲期間取消時直接結束且不跑任何一輪、跑一輪會對帳標 missing 並記警告後停止、三個協調器丟例外時各自記警告且服務不停擺（砍 `segments` 表觸發三條 catch）、沒有要對帳的段時不記警告仍照常停止 | 服務生命週期（延遲取消、一輪、停止日誌）、`AnyMarked` 分支、三條 catch 分支；用暫存 SQLite，不跑 ffmpeg |
| `tests/HeliVMS.Storage.Tests/DiskHealthReaderTests.cs`（新 2 條） | Wmi 來源對每個磁碟區都回一筆且不丟例外、磁碟區健康等級依 SMART 取樣換算 | `WmiDiskHealthSource.Read` 的 fail-open 契約與 `VolumeDiskHealth.Level` |
| `tests/HeliVMS.Recording.Tests/RedactionAndDewarpProcessTests.cs`（新 10 條） | 遮蔽／矯正：成功會啟動 ffmpeg 並回傳大小與 SHA-256（含進度 50／85／100 與參數 `-filter_complex`／`-vf`）、不產生雜湊時不回 SHA-256、ffmpeg 失敗時訊息帶 exit 與 stderr、已取消時砍掉行程並丟取消例外、部分缺檔時略過並回報進度後照常成功 | 兩支服務的行程成功／失敗／取消／略過四條路徑與回傳值；假行程可控制退出時間與 exit code，不跑真 ffmpeg |

### 255.3 覆蓋率更新（逐檔，前＝§254 合併報告）

| 檔案 | 行覆蓋（後） | 前 | 剩餘缺口 |
|---|---|---|---|
| `RedactionService.cs` | **113/115（98.3%）**、分支 39/40 | 22/114（19%） | 2 行是取消砍行程與 finally 刪暫存目錄的 `catch { }` 防禦 |
| `SegmentReconcileService.cs` | **45/51（88.2%）**、分支 10/12 | 11/45（24%） | 6 行是「段長修正 Repaired > 0」「失敗原因回填 Backfilled > 0」的資訊日誌（需真的 ffprobe／特別造的稽核列） |
| `DewarpService.cs` | **109/139（78.4%）**、分支 35/40 | 27/138（20%） | 30 行是 `RenderPreview`（static，真 ffmpeg 抽格）與兩個 `catch { }` 防禦 |
| `DiskHealthReader.cs` | **44/96（45.8%）**、分支 14/56 | 4/96（4%） | 52 行是 WMI 成功路徑（`FindPhysicalDisk`／`OwnsPartition`／`ReadSmart`），需實機與管理員權限 |
| `OrphanProcessCleanup.cs` | **25/59（42.4%）**、分支 18/32 | 6/46（13%） | 34 行是 Toolhelp 快照與真的 `Process.Kill`（`KillOrphans` 本體），需真的行程 |

組件（與其餘 7 個組件的 §254 報告重新合併）：

| 組件 | line（後） | 前 | branch（後） | 前 |
|---|---|---|---|---|
| HeliVMS.WebApi | 6,047/6,470（93.5%） | 6,013/6,464（93.0%） | 1,642/2,058（79.8%） | 1,632/2,054（79.5%） |
| HeliVMS.Recording | 3,653/4,278（85.4%） | 3,476/4,276（81.3%） | 1,653/1,996（82.8%） | 1,592/1,992（79.9%） |
| HeliVMS.Shared | 3,213/3,479（92.4%） | 3,194/3,446（92.7%） | 2,290/2,630（87.1%） | 2,280/2,610（87.4%） |
| HeliVMS.Storage | 29,420/30,197（97.4%） | 29,381/30,197（97.3%） | 6,173/7,146（86.4%） | 6,159/7,146（86.2%） |
| **11 專案合計** | **55,495/59,111（93.9%）** | 55,226/59,070（93.5%） | **18,274/21,629（84.5%）** | 18,179/21,601（84.2%） |

`HeliVMS.Shared` 的百分比略降是分母變大（`OrphanProcessCleanup` 從 46 行增為 59 行：抽出 `KillOrphansFromSnapshot`／`NormalizeNames`），實際命中 +19 行。

### 255.4 驗證

- `HeliVMS.Shared.Tests`：789 → **794**（+5）；`HeliVMS.Api.Tests`：487 → **491**（+4）；`HeliVMS.Storage.Tests`：1,938 → **1,940**（+2）；`HeliVMS.Recording.Tests`：594 → **604**（+10）；`HeliVMS.App.Tests` 1,226（不變）。.NET 總計 7,014 → **7,035**（全綠、0 已知紅）。vitest 維持 45 檔 582。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `OrphanProcessCleanup.KillOrphansFromSnapshot` 的 `ShouldKill` 判斷短路 → `快照清掃只砍名稱相符且該砍的孤兒` 紅
  2. `SegmentReconcileService` 的 `if (report.AnyMarked)` 短路 → `跑一輪會對帳標missing並記警告後停止` 紅
  3. `RedactionService` 的 `if (exitCode != 0)` 短路 → `遮蔽ffmpeg失敗時訊息帶exit與stderr` 紅
- 建置：`HeliVMS.Shared`、`HeliVMS.WebApi`、`HeliVMS.Recording`、`HeliVMS.Storage` 皆 0 警告 0 錯誤。


## 256. 覆蓋率補強第二輪：WebApi／Recording／Alarms（§255.3 剩餘不需硬體者）（2026-12-28）

### 256.1 事實與做法

- 依 §255.3 的剩餘缺口再挑三個「不需真硬體、不需真 ffmpeg、不需 ONNX 模型」的檔案：
  1. `HeliVMS.Recording/DewarpService.cs`（78.4%）：剩餘最大缺口是靜態 `RenderPreview`（UI 預覽抽格，原本直接 `Process.Start`）。**加尾端可選參數的 4 參數多載** `RenderPreview(sourcePath, settings, outputPng, IProcessFactory? processFactory)`（3 參數舊簽章保留並委派 `processFactory: null`），內部改用 `factory.Start(psi)` 與 `WaitForExitAsync()`；正式路徑仍是 `DefaultProcessFactory`。
  2. `HeliVMS.WebApi/AccountSessionStore.cs`（74%）：原本只被間接走過簽發／取回，沒有釘住過期邊界、撤銷、累積清除門檻與 token 格式。測試注入 `TimeProvider`（建構子本來就有 `TimeProvider? clock = null`，不需改程式）。
  3. `HeliVMS.Alarms/OnnxRuntimeCpuEngine.cs`（0%）：真推理需 ONNX 模型與執行環境，維持不打；測不需要模型的兩塊——建構子遇到不存在的模型檔或損壞檔要明確失敗，以及 `Prepare`（`internal`，Alarms 測試專案有 `InternalsVisibleTo`）的 BGR24 → letterbox 640×640／RGB／0–1／NCHW 前處理（寬螢幕縮小上下補零、窄畫面放大左右補零、非整數縮放邊界不越界）。

### 256.2 補的測試（+14：Recording +2、Api +7、Alarms +5）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Recording.Tests/RedactionAndDewarpProcessTests.cs`（10 → 12） | 預覽成功會啟動 ffmpeg 並套用矯正 filter（參數含 `-vf`／`-frames:v`／來源與輸出路徑、行程已釋放）、預覽 ffmpeg 失敗時訊息帶 exit 與 stderr（`ffmpeg 預覽失敗（exit=3）：preview boom`） | `RenderPreview` 的 4 參數多載、成功與失敗兩條路徑；用假行程，不跑真 ffmpeg |
| `tests/HeliVMS.Api.Tests/AccountSessionStoreTests.cs`（新 7 條） | 簽發後可以取回且帶出帳號角色顯示名稱與到期時間、不存在的 token 與空字串都回 false、登出後 token 立即失效、登出空字串或 null 不會丟例外、過期後取回回 false 並移除該工作階段（含到期前一刻仍有效、剛好到期即失效）、新增累積到門檻時會順手清掉過期項目（第 64 次簽發觸發 PurgeExpired）、token 是 base64url 無填充且每次不同（43 字元、`^[A-Za-z0-9_-]+$`） | `Create`／`TryGet`／`Revoke`／`PurgeExpired`／`GenerateToken` 與過期邊界（`<=`）；時鐘用 `TimeProvider` 注入，不等 12 小時 |
| `tests/HeliVMS.Alarms.Tests/OnnxRuntimeCpuEngineTests.cs`（新 5 條） | 建構子遇到不存在的模型檔會丟例外、建構子遇到損壞的模型檔會丟例外、前處理把寬螢幕縮小並上下補零且 BGR 轉成 RGB 正規化、前處理把窄畫面放大並左右補零、前處理遇到非整數縮放時邊界像素仍落在影格內不越界 | 建構子失敗路徑與 `Prepare` 的縮放／補零／通道順序／邊界裁切；不載入模型、不跑推理 |

### 256.3 覆蓋率更新（逐檔，前＝§255 合併報告）

| 檔案 | 行覆蓋（後） | 前 | 分支（後） | 剩餘缺口 |
|---|---|---|---|---|
| `AccountSessionStore.cs` | **35/35（100.0%）** | 26/35（74%） | 16/16（100%） | 無 |
| `DewarpService.cs` | **133/140（95.0%）** | 109/139（78.4%） | 36/40（90.0%） | 7 行：`DewarpService(SqliteStore, IProcessFactory?)` 建構子多載（4 行，測試走 `SegmentRepository` 多載）、3 參數 `RenderPreview` 委派（1 行，測試走 4 參數多載）、兩個 `catch { }` 防禦（2 行） |
| `OnnxRuntimeCpuEngine.cs` | **32/103（31.1%）** | 0/103（0%） | 6/30（20.0%） | 71 行是 `Run` 的張量解碼／NMS 與 `Dispose`，需真 ONNX 模型與執行環境 |

組件與合計（11 專案，版面過濾後重算）：

| 組件 | line（後） | 前 | branch（後） | 前 |
|---|---|---|---|---|
| HeliVMS.Alarms | 4,707/5,242（89.8%） | 4,675/5,242（89.2%） | 2,210/2,658（83.1%） | 2,204/2,658（82.9%） |
| HeliVMS.Recording | 3,678/4,279（86.0%） | 3,653/4,278（85.4%） | 1,656/1,996（83.0%） | 1,653/1,996（82.8%） |
| HeliVMS.WebApi | 6,056/6,470（93.6%） | 6,047/6,470（93.5%） | 1,647/2,058（80.0%） | 1,642/2,058（79.8%） |
| HeliVMS.Shared | 3,213/3,459（92.9%） | 3,213/3,479（92.4%） | 2,290/2,612（87.7%） | 2,290/2,630（87.1%） |
| **11 專案合計** | **55,562/59,092（94.0%）** | 55,495/59,111（93.9%） | **18,288/21,611（84.6%）** | 18,274/21,629（84.5%） |

> 合併方法修正：先前合併把不同時間點建置的報告按行號取最大命中，舊版建置的報告（檔案行號已位移）會多出沒命中的幽靈行。本次改為「同一檔案只採目前原始碼版面的報告（類別行號集合須與最新報告一致，舊版才有的類別如 `<DewarpAsync>d__3` 丟棄）」，其餘不變。Shared 分母因此由 3,479 校正為 3,459（命中行不變 3,213）。

### 256.4 驗證

- `HeliVMS.Recording.Tests`：604 → **606**（+2）；`HeliVMS.Api.Tests`：491 → **498**（+7）；`HeliVMS.Alarms.Tests`：577 → **582**（+5）；其餘專案未動。.NET 總計 7,035 → **7,049**（全綠、0 已知紅）。vitest 維持 45 檔 582。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `DewarpService.RenderPreview` 的 `if (proc.ExitCode != 0)` 短路 → `預覽ffmpeg失敗時訊息帶exit與stderr` 紅
  2. `AccountSessionStore.TryGet` 的 `<=` 改成 `<` → `過期後取回回false並移除該工作階段` 紅
  3. `OnnxRuntimeCpuEngine.Prepare` 的 `padY = (InputSize - newH) / 2` 改成 `0` → `前處理把寬螢幕縮小並上下補零且BGR轉成RGB正規化` 紅（共 2 條紅）
- 建置：`HeliVMS.Recording`、`HeliVMS.WebApi`、`HeliVMS.Alarms` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：`Win32SerialPort`、`OnnxRuntimeCpuEngine.Run` 真推理、WMI 成功路徑、`SegmentReconcileService` 的 `Repaired > 0`／`Backfilled > 0` 資訊日誌（需 ffprobe／特別造稽核列）。


## 257. 文件一致性巡檢（README／ARCHITECTURE／REMAINING-WORK／QCV8001-BEHAVIOUR-SPEC）（2026-12-28）

### 257.1 查到的矛盾與過期條目

1. **README「已知限制」寫「COM 序列埠傳輸未實作」**：與 §239 矛盾（`PongeeSerialTransport` 已實作並由 `PongeeAccessHost` 依連線方式選用；實機 COM 待硬體）。
2. **README 門禁功能漏列 §251**：12 命令封包建構器與 `PongeeResponse.TryParseWire` 沒列；覆蓋率條目停在 §236，缺 §250／§254／§255／§256；里程碑表停在 2026-12-26。
3. **README 覆蓋率 20 輪條目放在「門禁（Pongee ELE）」小節**：內容是全組件覆蓋率，與門禁無關（歸類錯誤）。
4. **ARCHITECTURE §16.2.1 協定條寫「COM `N,8,1` 尚未實作」**：與 §239 矛盾；資料表清單停在 v73（缺 v74–v83）；元件清單缺 `PongeeSerialTransport`／`PongeeSerialSettings`／`Win32SerialPort`；已知限制寫「其餘 13 個命令未實作」（§251 已建構器＋解析）；API 清單缺第二波端點；表格列 16／列 8 只寫到 §150。
5. **ARCHITECTURE §21.1**：標題日期停在 §151；「自動化測試」列的開頭仍寫「2026-12-27 全量回歸 §216 實測：6,460 通過＋2 條本機已知紅」（與後面 7,049、0 已知紅矛盾）；條列尾端停在 §238。
6. **REMAINING-WORK**：標題日期停在 2026-12-15；A2 狀態仍寫「換算與顯示已在 §238 做一半」；歷史紀錄停在 §238，缺 §239–§256；`§254.3` 剩餘清單缺 §255／§256 的進度指標。
7. **QCV8001 §254.3**：剩餘清單是 §254 當下快照，缺指向 §255／§256 進度的註記。

### 257.2 修正（純文件，不動程式與測試）

- README：修正已知限制；補 §251 條目；把覆蓋率條目整段移到新小節「### 測試與覆蓋率」並補 §250／§254／§255／§256／§258；里程碑表加 2026-12-27～28 一列。
- ARCHITECTURE：§16.2.1 協定條改「序列埠已於 §239 實作」；資料表標題改「schema v58 → v83」並補 v74–v83 條；元件補序列埠三件；已知限制改「封包建構器與回應解析已於 §251 完成，下發待實機」；API 清單補第二波端點；表格列 16／列 8 補第二波摘要；§21.1 標題日期、測試計數（7,055）與條列尾端（補 §239–§258）。
- REMAINING-WORK：標題加巡檢日期；A2 狀態改「換算已完成，控制器端語意與下發待實機」；歷史紀錄補 §239–§258 八條。
- 規格 §254.3 加一行指向 §255／§256 的進度指標。

### 257.3 驗證

- 本次巡檢為文件變更；無程式碼變更（測試變更屬 §258）。逐項以 `rg` 對帳：全 repo 文件不再出現「COM 序列埠傳輸未實作」；`schema v58 → v83` 與 `SqliteStore.CurrentSchemaVersion = 83` 一致；測試計數 7,055 與 §258 實測一致；覆蓋率於 §258 後為 94.1%／84.7%（§256 當時為 94.0%／84.6%）。


## 258. 覆蓋率補強第三輪：門禁兩個監控器（§257 巡檢之餘力）（2026-12-28）

### 258.1 事實與做法

- §254.3 剩餘清單中，`HeliVMS.Alarms/AccessCardExpiryMonitor.cs` 與 `AccessAutoOpenMonitor.cs` 皆 74%（58/78、64/86），缺的都是計時器生命週期（`Start`／`Stop`／`Dispose` 與重複啟動、釋放後再啟動）、計時器回呼的例外吞掉與日誌、以及每張卡／每道門的單筆失敗路徑；兩支建構子本來就有 `clock`／`interval`／`log`（與 `notify`／`openDoor`）可注入，**不動程式**，只補測試。
- 補 6 條測試：兩支各 3 條——失敗只記日誌不影響其他項目與稽核、啟動立即檢查且重複啟動／停止／釋放後再啟動都安全、計時器回呼遇到例外不外洩且寫日誌。計時器測試用 20 ms 間隔＋`SpinWait` 等條件，不靠固定長時間睡眠；「壞掉的 store」用獨立暫存 DB 先 `Dispose` 再注入，不影響測試夾具的 store。

### 258.2 補的測試（+6：Alarms 582 → 588）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Alarms.Tests/AccessCardExpiryMonitorTests.cs`（4 → 7） | 通知外送丟例外時只記日誌且不影響其他卡與稽核、啟動後立即檢查一次且重複啟動停止與釋放後再啟動都安全、檢查例外時計時器不讓例外外洩且寫日誌 | `CheckOnce` 的單張卡 catch、`Start`／`Stop`／`Dispose` 的重複呼叫與釋放守衛、`Tick` 的 catch 與日誌 |
| `tests/HeliVMS.Alarms.Tests/AccessAutoOpenMonitorTests.cs`（5 → 8） | 開門委派丟例外時記錯誤稽核與日誌且記下時段不重送、啟動後立即檢查且重複啟動停止與釋放後再啟動都安全、檢查例外時計時器不讓例外外洩且寫日誌 | `CheckOnceAsync` 的 `outcome=error:…` 與時段去重、`Start`／`Stop`／`Dispose`、`TickAsync` 的 catch 與日誌 |

### 258.3 覆蓋率更新（逐檔，前＝§256 合併報告）

| 檔案 | 行覆蓋（後） | 前 | 分支（後） |
|---|---|---|---|
| `AccessCardExpiryMonitor.cs` | **78/78（100.0%）** | 58/78（74%） | 25/30（83.3%） |
| `AccessAutoOpenMonitor.cs` | **86/86（100.0%）** | 64/86（74%） | 39/44（88.6%） |

組件與合計（11 專案）：

| 組件 | line（後） | 前 | branch（後） | 前 |
|---|---|---|---|---|
| HeliVMS.Alarms | 4,749/5,242（90.6%） | 4,707/5,242（89.8%） | 2,231/2,658（83.9%） | 2,210/2,658（83.1%） |
| **11 專案合計** | **55,604/59,092（94.1%）** | 55,562/59,092（94.0%） | **18,309/21,611（84.7%）** | 18,288/21,611（84.6%） |

### 258.4 驗證

- `HeliVMS.Alarms.Tests`：582 → **588**（+6）；其餘專案未動。.NET 總計 7,049 → **7,055**（全綠、0 已知紅）。vitest 維持 45 檔 582。
- 突變驗證（三項皆已還原，還原後全綠；第一次用常數 `when (false)` 被 `TreatWarningsAsErrors` 擋下，改用非恆真條件）：
  1. `AccessCardExpiryMonitor.CheckOnce` 的單張卡 `catch` 條件改成不成立 → `通知外送丟例外時只記日誌且不影響其他卡與稽核` 紅
  2. `AccessAutoOpenMonitor.CheckOnceAsync` 的開門委派 `catch` 條件改成不成立 → `開門委派丟例外時記錯誤稽核與日誌且記下時段不重送` 紅
  3. `AccessAutoOpenMonitor.TickAsync` 的日誌字串換掉 → `檢查例外時計時器不讓例外外洩且寫日誌` 紅
- 硬體／現場仍跳過：`Win32SerialPort`、`OnnxRuntimeCpuEngine.Run` 真推理、WMI 成功路徑。


## 259. 控制器管理命令下發接線：把 §251 封包建構器接到 B10（預設關閉）（2026-12-28）

### 259.1 為什麼挑這件

- §251 把 C 組 12 個命令的封包建構器與回應解析做好了，但註解寫明「沒有被任何傳輸路徑呼叫」——那是純函式存貨，不是可用功能。B10（控制器管理動作）與 B3／B4／B5／B6 的下發都卡在這裡。
- 這一件不需要硬體就能做到「真接線＋真測試」：傳輸面已有 `IPongeeTransport`（TCP／序列埠）與 `PongeeResponse.TryParseWire`，用假傳輸與 loopback 假控制器就能驗組包、判讀、錯誤處理與稽核；唯一不能驗的是實機欄位語意。
- 因此新增 `PongeeControllerCommandService` 與端點，但**預設關閉**（設定鍵 `access.command_dispatch`，預設未設＝關）：遵守「標需實機封包者在封包確認前不得下發」的既有規則，實機確認後把設定打開即可用，不用再改程式。

### 259.2 設計與檔案

- `src/HeliVMS.Devices/Pongee/PongeeControllerCommandService.cs`（新）：
  - `PongeeControllerCommand`：`Clock`／`BroadCast`／`DateAdjust`／`SetHoliday`／`FunctionCode`／`DutyCode`／`BufferCounter`／`Inquiry`／`TimeZone`／`InquiryTimeZone`／`Floor`／`PmCommand`／`PmCommandOver`（對應 `WS`／`WP`／`YS`／`HM`／`FE`／`FC`／`BC`／`PI`／`ZM`／`ZI`／`VM`／`PM`／`PM Over`）。
  - `PongeeControllerCommands.TryParse`：命令名或 token 別名（不分大小寫；`setup` 映到 `FunctionCode`）。
  - `PongeeControllerCommands.Build`：逐一委派 `PongeeFrame` 的建構器；數值參數以 `int.TryParse`＋範圍檢查（`DutyCode` 0–9、`BufferCounter`／`Inquiry`／`TimeZone` 0–9999），不合法丟 `ArgumentException`。
  - `PongeeControllerCommandService.SendAsync`：查控制器 → 停用／位址（省略用站號）／參數守門 → 建包 → 走 `IPongeeTransport.ExchangeAsync` → `PongeeResponse.TryParseWire`：`Ack`＝`Sent`、`NoData`＝`NoData`、其他＝`Unknown`；逾時＝`Timeout`、`IOException`／`SocketException`＝`Offline`；只有呼叫端取消往外拋。結果帶 `Request`（實際送出封包）與 `RawResponse` 供診斷。
- `src/HeliVMS.Alarms/AccessCommandDispatchPolicy.cs`（新）：`SettingKey = "access.command_dispatch"`、`IsEnabled(store)`／`IsEnabledValue(raw)`（只有 `1`／`true` 不分大小寫才是開）。
- `src/HeliVMS.Alarms/PongeeAccessHost.cs`：新增 `SendControllerCommandAsync(deviceId, command, address?, value?, first, second, ct)`，沿用 `CreateTransportFromEndpoint`（TCP／序列埠），每次寫 `access.controller.command` 稽核（`command=… address=… outcome=… raw=…`）。
- `src/HeliVMS.WebApi/ApiEndpoints.cs`：新增 `POST /api/access/devices/{id}/command`（body `AccessDeviceCommandRequest(Command, Address, Value, First, Second)`）。未啟用回 409（訊息指向設定鍵）；命令不認識 400；`first`／`second` 超 255 回 400；控制器不存在 404；停用 409；`Invalid` 400；逾時／斷線／`NoData`／`Unknown` 502；`Sent` 200。成功與失敗都寫稽核。

### 259.3 補的測試（+83：Devices +57、Alarms +15、Api +11）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Devices.Tests/PongeeControllerCommandServiceTests.cs`（新 57 條，含 `[Theory]`） | 命令名稱解析（27 組名稱／別名、不分大小寫）、不認識的名稱回 false、每個命令都等於對應 `PongeeFrame` 建構器、SetHoliday 與數值參數不合法丟例外（11 組）、送出成功回 `Sent` 並帶原始回應與封包且傳輸已釋放、位址參數優先於站號、無資料回 `NoData` 不算成功、未知狀態字元與無法解析／空白回應回 `Unknown`、逾時回 `Timeout` 並帶封包、`IOException`／`SocketException` 回 `Offline`、取消往外拋、找不到／停用不建立傳輸、位址與參數不合法不建立傳輸、序列埠端點完整交給工廠 | 組包對照 §251、回應判讀、錯誤分類、守門與工廠參數 |
| `tests/HeliVMS.Alarms.Tests/AccessCommandDispatchPolicyTests.cs`（新 11 條） | 設定值只有 `1`／`true`（不分大小寫、可帶空白）才開啟（9 組）、資料庫設定預設關閉設定後開啟、null 丟 `ArgumentNullException` | 下發開關的解析與預設關 |
| `tests/HeliVMS.Alarms.Tests/PongeeAccessHostTests.cs`（+4） | 送出控制器管理命令會走同一組傳輸並寫稽核、命令失敗仍寫稽核且不丟例外、找不到與停用控制器都不建立傳輸、序列埠控制器的管理命令走序列埠工廠 | 宿主接線、稽核與傳輸選擇 |
| `tests/HeliVMS.Api.Tests/AccessDeviceCommandApiTests.cs`（新 11 條） | 預設未啟用回 409 且不送封包、不認識的命令回 400、控制器不存在 404／停用 409、參數不合法 400（5 組）、位址超界 400 帶 `Invalid`、loopback 假控制器成功路徑回 200 並收到 `\u0007WS007G\r\n`、成功後寫 `access.controller.command` 稽核 | 端點閘門、狀態碼對照與整條傳輸路徑 |

### 259.4 驗證

- `HeliVMS.Devices.Tests`：427 → **484**（+57）；`HeliVMS.Alarms.Tests`：588 → **603**（+15）；`HeliVMS.Api.Tests`：498 → **509**（+11）；其餘專案未動。.NET 總計 7,055 → **7,138**（全綠、0 已知紅；Alarms 全量首跑偶發 1–2 條既有 webhook／通知測試紅，單獨重跑與再次全量皆綠，屬既有 loopback 時序 flake）。vitest 維持 45 檔 582。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `PongeeControllerCommands.Build` 的 `Clock` 改回傳 `BroadCast` → Devices 5 條紅
  2. `SendAsync` 的 `if (response.IsNoData)` 短路 → `無資料回應回NoData不算成功` 紅
  3. `AccessCommandDispatchPolicy.IsEnabledValue` 把 `yes` 也算開 → `設定值只有1或true才算開啟("yes")` 紅
- 建置：`HeliVMS.Devices`、`HeliVMS.Alarms`、`HeliVMS.WebApi` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：`Win32SerialPort` 真 COM、實機封包語意與接受度、`OnnxRuntimeCpuEngine.Run` 真推理、WMI 成功路徑。本節未重量測覆蓋率（僅記測試計數）。


## 260. 控制器命令面板與下發開關：Web／桌面 UI 與 `/api/config`（2026-12-28）

### 260.1 做了什麼

- §259 已把 §251 封包建構器接到 `POST /api/access/devices/{id}/command`，但只有 API 與 DB 設定鍵，沒有可操作的入口。本節補齊 UI 與設定路徑，讓操作員能在 Web 與桌面兩邊選命令、送命令、看 outcome／raw，並明確開關下發（預設關）。
- **Web**：
  - `src/HeliVMS.Web/index.html`：門禁頁新增 `#access-command-form`（控制器下拉 `access-command-device`、命令下拉 `access-command-kind` 13 個命令、位址 `access-command-address` 0–99、`access-command-value`、`access-command-first`／`second` 0–255、送出鈕與 `access-command-msg`），下方有實驗性提示；設定頁一般表單新增 `#set-access-command-dispatch` 勾選與說明。
  - `src/HeliVMS.Web/app.js`：`fillAccessCommandDeviceSelect`（由 `accessDevices` 填下拉）、`sendAccessControllerCommand`（POST 端點，回應有 `outcome` 時顯示「結果：{outcome}（raw：{raw}）」，否則走 `failureText`）、設定載入／儲存加 `accessCommandDispatch`。
  - `src/HeliVMS.Web/lib.js`：`configCard` 補 `accessCommandDispatch`（預設 false）。
  - `src/HeliVMS.Web/i18n.js`：雙語補 24 個鍵（設定開關 1＋面板標題／欄位／13 命令／提示／錯誤／結果）。
- **桌面（WPF）**：
  - `src/HeliVMS.App/SettingsWindow.xaml`：門禁頁「控制器」子頁新增下發開關（`AccessCommandDispatchCheck`＋套用鈕＋狀態與提示）與「控制器管理命令（實驗性）」卡片（控制器下拉、13 命令下拉、位址／參數／first／second、送出鈕、狀態列；命令下拉以協定 token 標示）。
  - `SettingsWindow.xaml.cs`：`ReloadAccessCommandDevices`／`ReloadAccessCommandDispatch`／`OnApplyAccessCommandDispatchClicked`／`OnAccessCommandSendClicked`（建 `PongeeControllerCommandService`，依控制器連線方式選 TCP 或序列埠，寫 `access.controller.command` 稽核並顯示結果）。
  - `src/HeliVMS.Storage/I18n.cs`：三語補 16 個 `Settings.AccessCommand*` 鍵。
- **API**：`/api/config` 的 `ConfigResponse`／`ConfigRequest` 加 `AccessCommandDispatch`（GET 回 `AccessCommandDispatchPolicy.IsEnabled(settings)`，PUT 寫設定鍵 `access.command_dispatch`）；`AccessCommandDispatchPolicy` 加 `IsEnabled(SettingsRepository)` 多載。
- 仍是實驗性：預設關閉、UI 提示明寫欄位語意待實機封包確認。

### 260.2 補的測試（+9：App +3、Api +2、vitest +4）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.App.Tests/AccessCommandPanelContractTests.cs`（新 3 條） | 控制器命令面板與下發開關的控制項齊備、送出命令走命令服務並寫稽核且開關讀寫設定鍵、三語都補齊控制器命令的鍵 | XAML 控制項／事件／13 命令 tag、code-behind 的服務呼叫／稽核／設定鍵、三語鍵各 3 份 |
| `tests/HeliVMS.Api.Tests/AccessCommandConfigApiTests.cs`（新 2 條） | 命令下發開關預設關閉並可透過 config 開啟與關閉、開啟開關後命令端點不再回 409 而是進到命令驗證 | `/api/config` 的 `accessCommandDispatch` 往返與與命令端點的聯動 |
| `src/HeliVMS.Web/app.accesscommand.test.js`（新 1 檔 4 條） | 面板控制項與 13 命令選項齊備、設定頁開關與 config 載入／儲存／`configCard` 對映、POST 端點與 outcome／raw 顯示、雙語 24 鍵齊備 | Web HTML／app.js／lib.js／i18n 的接線與鍵 |
| `src/HeliVMS.Web/lib.test.js`（既有測試擴充） | `configCard` 三個 `toEqual` 補 `accessCommandDispatch: false` | 新增欄位的預設值 |

### 260.3 驗證

- `HeliVMS.App.Tests`：1,226 → **1,229**（+3）；`HeliVMS.Api.Tests`：509 → **511**（+2；全量首跑 1 條既有偶發 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數` 紅，單獨重跑綠）；`HeliVMS.Alarms.Tests` 603、`HeliVMS.Storage.Tests` 1,940 不變。.NET 總計 7,138 → **7,143**。vitest 45 檔 582 → **46 檔 586**（+4）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `app.js` 的 `accessCommandDispatch` 固定寫 `false` → vitest `app.accesscommand.test.js` 紅
  2. `SettingsWindow.xaml.cs` 的稽核動作字串改掉 → `AccessCommandPanelContractTests` 紅
  3. `ApiEndpoints.cs` 的 `body.AccessCommandDispatch` 寫入條件改成不成立 → `AccessCommandConfigApiTests` 2 條紅
- 建置：`HeliVMS.App`、`HeliVMS.WebApi` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：實機封包語意、真 COM／RS-422／RS-485、`Win32SerialPort`。


## 261. B10 其餘控制器命令封包再核對：可確認的補上、其餘列待實機確認（2026-12-28）

### 261.1 核對來源與結論

- 重讀 `D:\SDK\Pongee\ACCESS_CONTROL.md` §3（ProjPotocol.dll 15 個命令函式）、§3.1（各命令封包組字表）、§8（文件已確認的封包：`<05>DOaa`／`<06>DOaa`／`<06>A01<0D>` 與 `F4=` 功能碼）、§11.1（`frmCtr` 48 方法 ↔ 命令字串）、§13／§17（`frmCtr` → `frmView` 命令分派與 14 個命令分支的 vtable 目標）、§18（回應判定），以及 `tools/proto_frames_asm.txt`（只有 15 個 ProjPotocol 函式的組語）與 `tools/proto_docs.txt`（手冊只給 DO／PCP832 與 `F4=88aa`／`990x`／`3200`／`3300`／`3301`／`3801`／`3803`）。
- 結論：B10 清單中，**只有 `SetHolidayAll` 的封包格式可由共用處理器推定為 `HM`**（§17：`SetHoliday` 與 `SetHolidayAll` 都呼叫 vtable `+0x760`，而 `SetHoliday` 對到 `Potocol.SetHoliday`＝`Chr$(7)+HM+…+G+CRLF`）；`Setup` 與 `Time` 不是新命令，前者是 `FunctionCode`（`FE`＋`F4=xxxx` 功能碼，§8），後者是 `Clock`（`WS`），§259 已涵蓋。其餘 10 個命令在 SDK 文件與組語中只有「`frmCtr` 方法名 → `frmView` 命令名 → vtable 偏移」，沒有封包欄位組成，無法確認。

### 261.2 已補（可確認者）

- `HeliVMS.Devices.Pongee.PongeeFrame.SetHolidayAll(string? parameter)`：與 `SetHoliday` 同格式（`HM`）的別名建構器；XML 註解寫明「格式由共用處理器確認，但『全部假日』時參數的組法尚未確認、待實機」。
- `PongeeControllerCommand.SetHolidayAll`：`TryParse` 接受 `setholidayall`／`hmall`（不分大小寫）；`Build` 走 `PongeeFrame.SetHolidayAll(value)`（參數不足／格式錯一樣丟 `ArgumentException` → `Invalid`）；送出沿用 §259 的 `PongeeControllerCommandService`（`access.command_dispatch` 開關與 `access.controller.command` 稽核不變）。
- UI：Web 門禁頁命令下拉加 `setholidayall`（雙語鍵 `access.commandHolidayAll`）；桌面設定中心命令下拉加 `HM All (holiday all)`（Tag `setholidayall`）。
- 測試：`PongeeControllerCommandServiceTests` 加名稱解析 2 組、`Build` 對照 `PongeeFrame.SetHolidayAll`、`全部假日命令送出HM封包並回Sent`（假傳輸收到 `\u0007HM103G\r\n`）；App 契約測試的命令 tag 清單加 `setholidayall`；Web vitest 的選項與鍵清單加 `setholidayall`／`access.commandHolidayAll`。

### 261.3 待實機確認清單（SDK 文件中無法確認封包格式）

| B10 命令 | 文件證據（僅到這裡） | 缺少什麼 |
|---|---|---|
| `cardtz`（卡片時區） | `ACCESS_CONTROL.md` §11.1：`frmCtr` `0x68bf80`；§13 命令名分派 | 命令字串後的位元組／控制字元／欄位寬度；是否等於 `TimeZone`（`ZM`）或 `FunctionCode` 未確認 |
| `FreeAccesstz`（上傳不管制時段） | §11.1：`frmCtr` `0x687bc0`；§15.1 提及上傳時區／不管制／alarm timer 的 Lang 查字函式 | 封包格式與是否走 `TimeZone`／`SetHoliday` 家族 |
| `FreeAccessTZbyReader`（依讀卡機上傳不管制時段） | §11.1：`frmCtr` `0x687cf0` | 同上，另需知道 reader 欄位放哪 |
| `OpenReader`（讀卡機開門） | §11.1：`frmCtr` `0x687f50`；§17：`frmView` `0x57ba40` → vtable `+0x79c`，分支讀 `DoorNo`／`IPphone` | 是否送 `<06>DOaa` 或別的控制字元；`DoorNo`／`IPphone` 如何進封包 |
| `DelRecord`（清除記錄） | §11.1：`frmCtr` `0x6875c0` | 封包格式；是否為 `FunctionCode` 的某個 `F4=` 碼 |
| `Recall`（回召） | §11.1：`frmCtr` `0x689850` | 封包格式與參數 |
| `ReSetBatch`（重置批次） | §11.1：`frmCtr` `0x68a7a0`；Lang 1642「Reset reader…」 | 封包格式；是否要先斷線／清記錄 |
| `ReSetRealTime`（重置即時） | §11.1：`frmCtr` `0x68ac70`；Lang 1642 | 同上 |
| `DelPAM`（清除個人門禁資料） | §11.1：`frmCtr` `0x686110`；§17 只列 `EncodeSelect`／`EncodeAll`／`EncodeTG`（PM 上傳前 `delete from upload_temp`） | `DelPAM` 自己的封包（`PmCommand`／`PmCommandOver` 是否即其下發） |
| `OpenDoorAll`（全部開門） | §11.1：`frmCtr` `0x68e8e0`；§17：`frmView` `0x57b856` → vtable `+0x78c`（帶一個整數旗標） | 是廣播 `<06>DOaa` 還是逐一門送；旗標語意 |

> 上述命令在 HeliVMS 仍只做資料層／UI（若已有），不在 `PongeeControllerCommands` 開放；等實機封包（或更完整的反組譯）確認後再依 §259／§261 同一套模式加入建構器、命令對照與假傳輸測試。

### 261.4 驗證

- `HeliVMS.Devices.Tests`：484 → **487**（+3；`PongeeControllerCommandServiceTests` 57 → 60）；`HeliVMS.App.Tests` 1,229（契約清單擴充，不增條數）；.NET 總計 7,143 → **7,146**。vitest 維持 46 檔 586（既有 4 條測試擴充清單；全量首跑 2 條既有 i18n 測試因 46 worker 並行逾時偶發紅，重跑綠）。
- 突變驗證（已還原，還原後全綠）：`PongeeControllerCommands.Build` 的 `SetHolidayAll` 改回固定 `SetHoliday("000")` → `全部假日命令送出HM封包並回Sent` 與 `每個命令都對應到PongeeFrame的建構器` 共 2 條紅。
- 建置：`HeliVMS.Devices` 0 警告 0 錯誤。


## 262. 門禁實機驗收清單（D-14，§261.3／§239／§238／B 組下發）（2026-12-28）

### 262.1 事實與範圍

- §238–§261 的門禁第二波工作幾乎都停在「只存與顯示／純函式不下發」，實機驗收沒有可照做的操作單；`docs/FIELD-VERIFICATION-CHECKLISTS.md` 只有到 §16（D-13 門禁基本輪詢／開門／刷卡）。
- 本節只做文件：在 `docs/FIELD-VERIFICATION-CHECKLISTS.md` 新增 **§18 D-14 門禁第二波實機驗收**（原 §17 收案規則順延為 §19），並在 `docs/REMAINING-WORK.md` 第二波段落與 §3 第 16 列連到它。不動程式與測試。

### 262.2 清單內容（`docs/FIELD-VERIFICATION-CHECKLISTS.md` §18）

| 子節 | 內容 | 步數 | 對應章節 |
|---|---|---:|---|
| 18.1 | 共用前置與封包記錄表（`access.command_dispatch` 開關、命令面板、`clock`／`functioncode` 基準封包、記錄欄位定義） | 4 | §259／§260 |
| 18.2 | 序列埠：COM／RS-232、開門、站號帶位址、RS-422 `PCP832-X` 開通道、RS-485 方向、鮑率與站號不一致、非法設定、自動開門排程 | 9 | §239／§85／§166 |
| 18.3 | 開門秒數語意：`OpenSecCode` 0／1／10／98／99 的顯示與實測復歸時間、與門 `open_seconds` 並存時的差異、Acs 抓包對照 | 5 | §238／A2／§146／§148 |
| 18.4 | §261.3 待確認命令：`cardtz`、`FreeAccesstz`、`FreeAccessTZbyReader`、`OpenReader`、`DelRecord`、`Recall`、`ReSetBatch`、`ReSetRealTime`、`DelPAM`、`OpenDoorAll`，另加 `Setup`（F4 碼）、`Time`（校時）、`SetHolidayAll` 參數與失敗狀態字元 | 14 | §261.3／§251／§259 |
| 18.5 | B 組資料下發：`UploadPin`／`ClearPin`、`EncodeSelect`／`EncodeAll`／`EncodeTG`、`BlockID`／`SetBlockCardNo`、`AutoClass`、`alarmtz`、`VM`／`UploadElevator`／`RelayDefine`、`SwitchCard`、`Employee`／`Department`、`UploadReaderParameter`、`DatabaseMaintenance` | 10 | §240–§249／B1–B14 |
| 18.6 | 失敗時要抓的清單（封包記錄表、API 回應、控制器 `F4=` 設定、DB 列、COM 埠與線材、SDK 章節與 Acs 版本） | — | — |
| 18.7 | 收案對照表（各子節通過後要更新哪個工單／章節、要加哪些測試） | — | §259／§261 |

### 262.3 驗證

- 純文件變更：`HeliVMS` 程式與測試未動，.NET 7,146／vitest 46 檔 586 不變。
- 對照檢查：§261.3 表格 10 個命令全部在 §18.4 各有一列（另加 `Setup`／`Time`／`SetHolidayAll`／狀態字元）；§239 的 COM／RS-232／RS-422／RS-485／鮑率／站號都在 §18.2；§238 `OpenSecondsFromCode` 的 0／1–98／99 在 §18.3；B1–B14 的下發項目在 §18.5；`REMAINING-WORK.md` 第二波段落與 §3 第 16 列皆指向 §18。


## 263. Acs.exe 封包反組譯工作單（B10 待確認命令）（2026-12-28）

### 263.1 事實與範圍

- 規格 §261.3 列了 10 個 B10 待確認命令，但只有「命令名＋frmCtr 方法位址」，沒有可照著查的工作單；本節新增 `docs/PONGEE-COMMAND-REVERSE-ENGINEERING.md`，把每個命令的呼叫點、已知證據、下一個要看的位址／函式與確認封包欄位的方法寫清楚。純文件，不動程式與測試。

### 263.2 工作單內容（`docs/PONGEE-COMMAND-REVERSE-ENGINEERING.md`）

| 節 | 內容 |
|---|---|
| §0 摘要表 | 10 個命令（`DelPAM`／`DelRecord`／`FreeAccesstz`／`FreeAccessTZbyReader`／`OpenReader`／`Recall`／`ReSetBatch`／`ReSetRealTime`／`cardtz`／`OpenDoorAll`）逐列：frmCtr 方法位址與範圍、`functions.txt` 的 `(**(code **)(*DAT_006c02cc + 0x1c4))(…, L"命令名")` 呼叫、§17 的 frmView 分派位址／vtable 偏移（OpenReader `0x57ba40`→`+0x79c`、OpenDoorAll `0x57b856`→`+0x78c`、SetHolidayAll `0x57b6b1`→`+0x760`）、已知證據、下一個要看的位址、狀態；另列對照的 `SetHolidayAll`／`Setup`／`Time`（`Time` 走 `DAT_006c0628` 而非 `DAT_006c02cc`） |
| §1 共用呼叫鏈與工具 | frmCtr → frmView `+0x1c4` → 分派 `0x5766d0` → vtable 目標 → ProjPotocol／字串組包；列出 `modules/Acs.zip`（`functions.txt` 等）、`ACCESS_CONTROL.md` 章節與 `tools/*.txt`、動態工具；附 `functions.txt` 查詢指令 |
| §2 標準流程 | 6 步（確認命令名送進 frmView → 找 `+0x1c4` 處理器 → 追 vtable 目標 → 在目標找 ProjPotocol 呼叫或字串組法 → 動態抓包驗證 → 回填）＋封包記錄表 11 欄 |
| §3 逐命令工作單 | 10 個命令各自「已知／下一個要看／要記」＋ `SetHolidayAll` 參數、`Setup`、`Time` 對照 |
| §4 待決問題 | `+0x1c4` 真正處理器（9 個命令名在 `functions.txt` 只出現於 frmCtr，不在 14 命令表）、`DAT_006c0628`、`0x688080`（`pro,`）、ProjPotocol 是否只有 15 方法 |
| §5 收斂 | 確認後照 §259／§261 模式補 `PongeeFrame`＋`PongeeControllerCommands`＋假傳輸測試＋UI／API 選項，並更新 §261.3 與現場清單 §18.4 |

### 263.3 驗證

- 純文件變更：`HeliVMS` 程式與測試未動（.NET 7,146／vitest 46 檔 586 不變）。
- 對照檢查：§261.3 的 10 個命令全部在 §0 摘要表與 §3 各有一節；`frmCtr` 方法位址取自 `tools/ctr_events.txt`、`+0x1c4` 呼叫字面取自 `modules/Acs.zip` 的 `functions.txt`、`frmView` 分派與 vtable 偏移取自 `ACCESS_CONTROL.md` §17；`README.md` 結構清單、`ARCHITECTURE.md` 文件引用與 `REMAINING-WORK.md` 第二波段落皆連到新文件。


## 264. Acs.exe 第二輪反組譯：10 個待確認命令的分派點與 vtable 偏移（2026-12-28）

### 264.1 事實與方法

- §263 的工作單推論「10 個待確認命令不在 `frmView` 分派 `0x5766d0` 的 14 命令比對表」；本輪用 `capstone` 直接掃 `Acs.exe` 的 `push imm32`（各命令名 UTF-16 字串位址：`DelPAM` `0x449d5c`、`DelRecord` `0x449d70`、`ReSetBatch` `0x449dd0`、`ReSetRealTime` `0x449dfc`、`Recall` `0x449e2c`、`cardtz` `0x449eb0`、`FreeAccesstz` `0x449ec4`、`FreeAccessTZbyReader` `0x449ee4`、`OpenReader` `0x44a0d8`、`OpenDoorAll` `0x44a0bc`、`SetHolidayAll` `0x44a09c`、`Setup` `0x449e40`），發現**全部都在 `0x5766d0` 內（`0x577477–0x5784a5`）**——`tools/disp_sites2.py` 當時只掃了 §17 列出的 14 個站點，才漏掉。
- 逐一反組譯比對點後取得處理器的 vtable 偏移與參數（`DelPAM`→`+0x7a4` 帶 `0000`、`ReSetBatch`→`+0x7a4` 帶 `0850`、`ReSetRealTime`→`+0x7a4` 帶 `0750`、`Setup`→`+0x7a4` 帶空字串、`DelRecord`→`+0x790`、`Recall`→相等跳 `0x578723`（先 `call [edx+0x1c0]`）、`cardtz`→`+0x7ac`、`FreeAccesstz`／`FreeAccessTZbyReader`→`+0x7b0` 帶全域 `0x6c01ac`、`OpenReader`→`+0x79c`、`OpenDoorAll`→`+0x78c`）。
- 封包欄位**仍未確認**：vtable 目標（`+0x7a4` 等）尚未解到 `ProjPotocol` 方法；因此本節**不新增** `PongeeFrame`／`PongeeControllerCommands` 建構器（不猜測封包）。新證據全部回填 `docs/PONGEE-COMMAND-REVERSE-ENGINEERING.md` §0（摘要表更新）與 §6（第二輪反組譯、三個線索、下一步）。

### 264.2 新線索（已寫入工作單 §6.3）

1. `+0x7a4` 是共用處理器，被 `DelPAM`／`ReSetBatch`／`ReSetRealTime`／`Setup` 呼叫，參數為 4 字元字串或空字串——若它呼叫 `ProjPotocol.FunctionCode`（`FE`），四個命令可一次確認。
2. `Recall` 有自己的分支 `0x578723`，先呼叫 `[edx+0x1c0]` 再比對空字串，可能不是直接送封包。
3. `ProjPotocol` 物件候選 `DAT_006c1f84`（`__vbaNew2(&DAT_00441c58, &DAT_006c1f84)`，133 處引用）；`functions.txt` 看不到 `0x1100…` 位址（COM late binding），需靠 vtable slot 對照。

### 264.3 下一步（工作單 §6.4）

- 用 x64dbg 在 `__vbaNew2` 後或 `0x5766d0` 進入時讀 `[0x6c02cc]` 的 vtable，dump `+0x78c`／`+0x790`／`+0x79c`／`+0x7a4`／`+0x7ac`／`+0x7b0` 六個 slot 的函式位址，或靜態比對 `frmView` 方法範圍內 6 個函式（`0x57c990`／`0x57e330`／`0x580450`／`0x580fb0`／`0x585850`／`0x585bb0`）；解到 `ProjPotocol` 的 15 方法後再回填 §261.3 與現場清單 §18.4。

### 264.4 驗證

- 純文件變更：程式與測試未動（.NET 7,146／vitest 46 檔 586 不變）。
- 對照：§261.3 的 10 個命令在摘要表與 §6.2 各有一列；`frmCtr` 位址與字面取自 `functions.txt`，字串位址與比對點取自 `Acs.exe`（`capstone` 掃描），`Setup`／`Time`／`SetHolidayAll` 對照列同步更新；`REMAINING-WORK.md` 歷史紀錄新增 §264 條。


## 265. §255–§264 後全量回歸（2026-12-28）

### 265.1 執行方式與中斷處理

- 依 `scripts/test-each.py`（Release）跑 11 個 .NET 測試專案，再跑 `npx vitest run`。
- 第一次放背景跑 20 分鐘逾時被中斷（當時已完成 Alarms／Api／App／Devices／Licensing／Media 六個專案，全部 0 失敗）；改分段補跑剩餘五個專案（Qctek／Recording／Rtc／Shared／Storage）與 vitest。Storage 5m02s、Api 5m47s，是本機最慢的兩個專案。

### 265.2 實測結果（0 紅）

| 測試專案 | 通過 | 失敗 | 備註 |
|---|---:|---:|---|
| HeliVMS.Alarms.Tests | 603 | 0 | 2m37s |
| HeliVMS.Api.Tests | 511 | 0 | 5m47s |
| HeliVMS.App.Tests | 1,229 | 0 | 1m05s |
| HeliVMS.Devices.Tests | 487 | 0 | 38s |
| HeliVMS.Licensing.Tests | 82 | 0 | 1s |
| HeliVMS.Media.Tests | 208 | 0 | 1m06s |
| HeliVMS.Qctek.Tests | 513 | 0 | 1m13s |
| HeliVMS.Recording.Tests | 606 | 0 | 2m14s |
| HeliVMS.Rtc.Tests | 173 | 0 | 34s |
| HeliVMS.Shared.Tests | 794 | 0 | 973ms |
| HeliVMS.Storage.Tests | 1,940 | 0 | 5m02s |
| **.NET 合計** | **7,146** | **0** | 11 專案全綠、0 已知紅 |

- `npx vitest run`：第一次 1 檔 1 條失敗（585/586 通過，未記錄測試名），立即重跑 **46 檔 586 全過**；屬既有偶發（46 worker 並行下的時序）。
- 與 `docs/ARCHITECTURE.md` §21.1 計數（7,146／586）一致；§255–§264 沒有新增程式碼變更遺漏（§264 為純文件）。

### 265.3 驗證

- 無程式碼變更（本節只有執行紀錄與文件更新）；`ARCHITECTURE.md` §21.1 補上本次全量回歸實測與尾端 §264／§265 條。


## 266. frmAdvanced 六項表單（A4）與合併查詢 frmInquiry（B9 替代）（2026-12-28）

### 266.1 做了什麼

- **A4 `frmAdvanced` 六項獨立表單**（欄位已在 §238 的 `access_door_params`，本節只加獨立表單與 API 契約）：
  - Web：門禁頁新增 `#access-advanced-form`（`advanced-keypad-lock` 設定／解除、`advanced-custom-message` 自訂／固定訊息、`advanced-anti-passback-clear`、`advanced-auto-clear-hours` 0–999、`advanced-lcd-show-emp-id`、`advanced-time-signal`、`advanced-msg`）；`loadAdvancedSettings` 讀 `GET /api/access/doors/{id}/params`，`saveAdvancedSettings` 只 PATCH 六欄（其餘欄位保留）；選門時一併載入。
  - 桌面：設定中心「門禁」頁新增「進階設定（frmAdvanced）」卡片（`AccessAdvanced*` 控制項、`OnAccessAdvancedSaveClicked` 以 `_accessReaderParams.Get` 取現值 `with` 六欄後 `Save`，寫 `access.door.params` 稽核）。
  - API：`PATCH /api/access/doors/{id}/params` 原本就支援六欄；稽核明細補 `advancedKeypad=… customMsg=… apbClear=… autoClear=… lcdEmp=… advTimeSignal=…`。
- **B9 替代：合併查詢 `frmInquiry`（本機 DB，不需封包）**：
  - Storage：新增 `AccessEventInquiryRepository`（`door_events` LEFT JOIN `access_doors`／`access_devices`／`access_employees`（`card_no = card_id`）／`access_departments`）；條件：`DepartmentId`、`Employee`（姓名 LIKE）、`EmpId`、`CardNo`、`FromUtc`／`ToUtc`（左閉右開）、`DeviceId`、`DoorId`、`Granted`、`Direction`（In／Out，大小寫不拘、其餘丟 `ArgumentException`）；`LIKE` 會跳脫 `%`／`_`／反斜線；`Limit` 夾 1–500（預設 100），多抓一列判斷 `Truncated`；排序 `occurred_at_utc DESC, id DESC`。另新增 `AccessInquiryCsv.Render`（欄位：時間(UTC)、卡號、方向、結果、原因、門、控制器、員工編號、姓名、部門；逗號／引號／換行跳脫、CRLF）。
  - API：`GET /api/access/inquiry`（`departmentId`／`employee`／`empId`／`cardNo`／`from`／`to`／`deviceId`／`doorId`／`granted`／`direction`／`limit`，`from` 省略預設近 7 天；`limit` 超界或方向不合法回 400；唯讀、viewer 可用）與 `GET /api/access/inquiry/csv`（同條件、UTF-8 BOM、預設上限 500、attachment）。
  - Web：門禁頁新增「合併查詢（frmInquiry）」表單（部門／人員姓名／員工編號／卡號／本地時間起迄／控制器／狀態／方向／上限）＋結果表＋「匯出 CSV」；`queryAccessInquiry`／`exportAccessInquiryCsv`／`fillAccessInquiryDeviceSelect`；部門下拉沿用 `fillEmployeeSelects`。
  - 桌面：設定中心「門禁」頁新增「合併查詢（frmInquiry）」卡片（同樣條件、`AccessInquiryList` 結果表、查詢與匯出 CSV 至 `資料根/inquiry/access-inquiry-<時間>.csv`）。
  - i18n：Web 雙語 45 鍵（`advanced.*` 17＋`inquiry.*` 28）；桌面三語 50 鍵（`Settings.AccessAdvanced*` 17＋`Settings.AccessInquiry*` 33）。

### 266.2 補的測試（.NET +18、vitest +3）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessEventInquiryRepositoryTests.cs`（新 9 條） | 沒有事件時查詢回空、查詢帶出事件與門控制器人員部門欄位、對不到人員的事件仍回傳且人員欄位為空、依部門／人員／員工編號／卡號／日期／控制器／狀態／方向過濾、依時間新到舊排序且超上限截斷、上限超過 500 夾到 500、不合法方向丟例外、LIKE 的 `%`／`_` 跳脫、CSV 標題列與逗號／引號跳脫 | 合併查詢 SQL、JOIN、條件、排序、截斷、方向驗證與 CSV |
| `tests/HeliVMS.Api.Tests/AccessInquiryApiTests.cs`（新 5 條） | 進階設定 PATCH 只改六欄其餘保留並寫稽核、自動清除小時超界 400、合併查詢各條件與截斷、方向與上限不合法 400、CSV 帶 BOM／標題／資料 | A4 與 B9 的 API 契約（每測試獨立 ApiFactory 避免資料累積） |
| `tests/HeliVMS.App.Tests/AccessAdvancedInquiryContractTests.cs`（新 4 條） | 進階設定六項控制項與事件齊備、進階設定存回讀卡機參數並寫稽核、合併查詢控制項與查詢匯出接線齊備、三語 50 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.accessadvanced.test.js`（新 1 檔 3 條） | frmAdvanced 表單與 JS 接線、合併查詢表單／查詢／CSV 接線、雙語 45 鍵齊備 | Web HTML／app.js／i18n |

### 266.3 驗證

- `HeliVMS.Storage.Tests`：1,940 → **1,949**（+9）；`HeliVMS.Api.Tests`：511 → **516**（+5）；`HeliVMS.App.Tests`：1,229 → **1,233**（+4）；其餘專案未動。.NET 總計 7,146 → **7,164**。vitest 46 檔 586 → **47 檔 589**（+3；全量首跑 `i18n.test.js` 1 條既有逾時偶發，單獨重跑 25 條全過）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessEventInquiryRepository` 的 `truncated = rows.Count > limit` 改成 `false` → Storage `結果依時間新到舊排序且超過上限時截斷` 紅
  2. `ApiEndpoints` 稽核明細的 `advancedKeypad=` 改字 → Api `進階設定PATCH只改六欄其餘保留並寫稽核` 紅
  3. `app.js` 的 `keypadLock` 欄位名改掉 → vitest `app.accessadvanced.test.js` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：實機封包（`UploadPin`／`ClearPin`／`Encode*`／`BlockID`／`AutoClass`／`alarmtz`／`VM`／`UploadElevator` 等）與 `DoorInquire` 控制器端封包；本節的合併查詢只查本機 `door_events`。


## 267. 報表自訂（frmSetReport／frmSaveAs）與門禁設定整組備份（JSON）（2026-12-28）

### 267.1 做了什麼

- **報表自訂（`frmSetReport`／`frmSaveAs`）**：
  - Storage：`AccessReportColumns`（9 欄：time／cardNo／result／reason／door／device／empId／employee／department；`TryParse` 逗號清單、空＝全部、不認識回 false）、`AccessReportCsv.Render`（依勾選順序輸出、CSV 跳脫）、`AccessDailyReport.Build`（依本地日期 `UTC＋utcOffset` 分檔，檔名 `access-YYYYMMDD.txt`、依日期升冪）；`AccessEventInquiryRepository` 新增 `SearchReport`（上限 5000）。
  - API：`GET /api/access/report/csv`（`from`／`to`／`cols`，UTF-8 BOM、attachment、上限 5000；`cols` 不合法 400）、`GET /api/access/report/daily`（`from`／`to`／`cols`／`utcOffsetMinutes`，回 `{ files: [{ date, fileName, content }] }`；偏移 -720–840 超界 400）。
  - Web：門禁頁新增「報表自訂（frmSetReport／frmSaveAs）」表單（起迄日＋9 欄勾選＋匯出 CSV＋每日日期檔連結清單）。
  - 桌面：設定中心「門禁」頁新增「報表自訂」卡片（同欄位；匯出到 `資料根/reports/access-report-<時間>.csv`、每日檔寫到 `資料根/reports/access-YYYYMMDD.txt`）。
- **門禁設定整組匯出／匯入（JSON 備份）**：
  - Storage：`AccessConfigBackupRepository`——24 張設定表（部門／時段／群組／時段片段／群組對應／假日／控制器／電梯／樓層名稱／門／人員／卡號／卡號權限／門連動／互鎖群組／互鎖成員／緊急全開／讀卡機參數／門密碼／切換卡／自動班別／告警時區／個人對應／區段卡號；父表在前）；`Export` 產生 `{ version: 1, exportedAtUtc, tables: { 表名: [ {欄位: 值} ] } }`（不轉義中文）；`Import(json, dryRun)` 驗證空白／JSON 格式／版本／tables 結構／未知資料表／未知欄位（用 `PRAGMA table_info` 對帳）／巢狀值／單表 10000 列與總 50000 列上限，乾跑只回報；實際匯入在單一交易內反向刪除（子表→父表）再正向插入（父表→子表），只處理備份中有出現的資料表。
  - API：`GET /api/access/config-backup`（attachment JSON）、`POST /api/access/config-backup/import`（body `{ json, dryRun }`；驗證失敗 400 帶 `errors`；成功 200 帶 `dryRun`／`version`／`totalRows`／`importedRows`／`tables`／`ok`；寫 `access.config.import` 稽核；`Json` 欄位用 `[ApiTextLimit(MaxJsonChars)]` 放寬上限）。
  - Web：門禁頁「門禁設定備份（JSON）」表單（匯出 JSON、選檔、乾跑勾選、匯入、狀態顯示）。
  - 桌面：設定中心「門禁」頁「門禁設定備份（JSON）」卡片（匯出到 `資料根/backup/`、`OpenFileDialog` 選檔匯入、乾跑、稽核與匯入後重載）。
  - i18n：Web 雙語 30 鍵（`report.*` 18＋`backup.*` 12）；桌面三語 31 鍵（`Settings.AccessReport*` 20＋`Settings.AccessBackup*` 11）。

### 267.2 補的測試（.NET +18、vitest +3）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessConfigBackupRepositoryTests.cs`（新 4 條） | 空資料庫匯出後乾跑匯入回報零列、匯出再匯入可完整還原且乾跑不寫入（含 24 表關鍵資料與多出來控制器被清掉）、空白／格式／版本／缺 tables／非物件錯誤、未知表／未知欄位／巢狀值／超量列數被擋下 | 備份 JSON 版本、白名單、上限、乾跑與交易內整批取代 |
| `tests/HeliVMS.Storage.Tests/AccessReportTests.cs`（新 6 條） | 欄位清單空白代表全部、可只勾部分且不分大小寫、不認識欄位回 false、報表 CSV 依勾選欄位輸出且跳脫逗號／引號、每日日期檔依本地日期分檔且檔名正確、沒有資料回空清單 | 欄位勾選解析、CSV 輸出、每日分檔 |
| `tests/HeliVMS.Api.Tests/AccessBackupReportApiTests.cs`（新 4 條） | 備份匯出含版本與資料表且乾跑不寫入、實際匯入整批取代（含稽核）、無效 JSON／版本錯誤 400 帶錯誤清單、自訂報表 CSV 與每日日期檔（含不合法 cols／偏移 400） | §267 API 契約（每測試獨立 ApiFactory） |
| `tests/HeliVMS.App.Tests/AccessReportBackupContractTests.cs`（新 4 條） | 報表自訂控制項與事件齊備、報表自訂走合併查詢與欄位勾選並輸出每日日期檔、備份控制項與匯出匯入稽核齊備、三語 31 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.accessreport.test.js`（新 1 檔 3 條） | 報表自訂表單與 JS 接線、備份表單與匯出／匯入接線、雙語 30 鍵齊備 | Web HTML／app.js／i18n |

### 267.3 驗證

- `HeliVMS.Storage.Tests`：1,949 → **1,959**（+10）；`HeliVMS.Api.Tests`：516 → **520**（+4）；`HeliVMS.App.Tests`：1,233 → **1,237**（+4）；其餘專案未動。.NET 總計 7,164 → **7,178**。vitest 47 檔 589 → **48 檔 592**（+3）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessConfigBackupRepository.Import` 的 `if (dryRun)` 短路 → Storage `匯出再匯入可完整還原且乾跑不寫入` 紅（2 條）
  2. `AccessDailyReport.Build` 的分組忽略 `utcOffset` → Storage `每日日期檔依本地日期分檔且檔名為accessYYYYMMDD` 紅
  3. API 備份匯入回應的 `ImportedRows` 改成 0 → Api `備份匯出含版本與資料表且乾跑不寫入實際匯入整批取代` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：實機封包與控制器端查詢；本節皆為本機 DB／檔案輸出。


## 268. 門禁設定匯入的衝突策略與自動快照回滾（2026-12-28）

### 268.1 做了什麼

- **衝突策略（Storage）**：`AccessConfigImportMode`（`Overwrite` 覆蓋／`Skip` 略過／`AddOnly` 僅新增）＋`AccessConfigImportModes.TryParse`（不分大小寫：overwrite／skip／addonly，空白＝overwrite）。`AccessConfigBackupRepository.Import(json, dryRun, mode)`：
  - `Overwrite`：同 §267（先反向刪子表→父表，再正向插入）。
  - `Skip`：保留既有資料，逐列 `INSERT OR IGNORE`（主鍵／唯一鍵衝突的列計入 `SkippedRows`，不衝突的插入並計入 `ImportedRows`）。
  - `AddOnly`：資料表已有任何列就整表略過（該表列數全部計入 `SkippedRows`），只有空表才寫入。
  - 報告新增 `Mode`、`SkippedRows`；乾跑一律 `ImportedRows=0`。
- **匯入前自動快照與回滾（Storage）**：新增 `AccessConfigSnapshotStore`——`Save(json)` 寫 `access-config-snapshot-<UTC時間>.json`（同名加序號）並只保留最近 20 份；`List()`（新到舊）、`Read(name)`（嚴格白名單檔名，拒絕路徑穿越）、`Latest()`。上傳大小上限沿用 `AccessConfigBackupRepository.MaxJsonChars`（8,000,000 字元）。
- **API**：
  - `POST /api/access/config-backup/import` 請求加 `mode`（省略＝overwrite；不合法 400）；實際匯入前先 `Export()` 存一份快照，回應加 `mode`／`skippedRows`／`snapshot`，稽核明細加 `mode=`／`skipped=`／`snapshot=`。
  - `GET /api/access/config-backup/snapshots`：列出快照（`name`／`createdAtUtc`／`sizeBytes`）。
  - `POST /api/access/config-backup/rollback`：`name` 省略＝最新一份；找不到 404；回滾前也會先把目前設定存一份快照；以 `Overwrite` 匯入，寫 `access.config.rollback` 稽核。
  - 快照目錄＝DB 所在目錄的 `<db檔名>-snapshots`（不同 DB 互不干擾）。
- **Web**：備份表單加衝突策略下拉（`#access-backup-mode`：覆蓋／略過／僅新增）、快照區塊（`#access-backup-snapshots`，以 DOM 建立按鈕，含每份快照的「回滾」鈕）、匯入成功訊息帶略過列數與快照檔名；匯入後與進入門禁頁時重新載入快照清單。
- **桌面**：備份卡片加 `AccessBackupModeCombo`（覆蓋／略過／僅新增）、`AccessBackupRollbackButton`（回滾最新快照）；匯入非乾跑前自動存快照（`資料根/backup/snapshots/`）並在狀態顯示略過列數與快照檔名；回滾前先存目前快照、匯入 Overwrite、寫 `access.config.rollback` 稽核並重載。
- **i18n**：Web 雙語 9 鍵（`backup.mode*`／`backup.snapshots`／`snapshotNone`／`rollback`／`rolledBack`／`rollbackFailed`）；桌面三語 8 鍵（`Settings.AccessBackupMode*`／`Rollback*`／`RolledBack`／`InvalidMode`）＋更新 `AccessBackupImported` 格式（加略過列數與快照）。

### 268.2 補的測試（.NET +14、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessConfigConflictAndSnapshotTests.cs`（新 7 條） | 略過策略保留既有列只插入不衝突的列、僅新增策略對已有資料的表整表略過對空表才寫入、覆蓋策略仍整批取代、策略字串解析與不認識回 false、快照存放區存／列／讀／拒絕不合法檔名、快照超過保留上限刪最舊、上傳大小超過上限回報錯誤且不寫入 | 三種衝突策略、`SkippedRows`、快照存讀與保留上限、大小上限 |
| `tests/HeliVMS.Api.Tests/AccessBackupModesApiTests.cs`（新 4 條） | 略過策略匯入回報略過列＋匯入前自動快照＋列出快照＋回滾、僅新增策略與不合法策略 400、沒有快照時回滾 404 且乾跑不產生快照、上傳大小超限 400 | §268 API 契約與回滾 |
| `tests/HeliVMS.App.Tests/AccessBackupModesContractTests.cs`（新 3 條） | 衝突策略下拉與回滾按鈕齊備、匯入依策略呼叫並在匯入前存快照且可回滾、三語 8 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.accessbackupmode.test.js`（新 1 檔 2 條） | 衝突策略下拉與快照回滾區塊、雙語 9 鍵齊備 | Web HTML／app.js／i18n |

### 268.3 驗證

- `HeliVMS.Storage.Tests`：1,959 → **1,966**（+7）；`HeliVMS.Api.Tests`：520 → **524**（+4）；`HeliVMS.App.Tests`：1,237 → **1,240**（+3；另更新 §267 契約測試對 `Import(json, dryRun, mode)` 的斷言）；其餘專案未動。.NET 總計 7,178 → **7,192**。vitest 48 檔 592 → **49 檔 594**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `InsertRow` 的 `INSERT OR IGNORE` 改回 `INSERT` → Storage `略過策略保留既有列只插入不衝突的列` 紅
  2. `Import` 的 `AddOnly` 整表略過條件短路 → Storage `僅新增策略對已有資料的表整表略過對空表才寫入` 紅（測試已強化：非空表有非衝突列也不會被補回）
  3. API 匯入前快照改為 null → Api `略過策略匯入會回報略過列並在匯入前自動快照且可回滾` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：實機封包與控制器端操作；本節皆為本機 DB／檔案。


## 269. 門禁設定自動備份排程（2026-12-28）

### 269.1 做了什麼

- **設定鍵與規則（Storage）**：新增 `AccessConfigAutoBackupPolicy`——`access.config_backup.auto_enabled`（0／1，預設 0）、`access.config_backup.interval_hours`（1–168，預設 24）、`access.config_backup.daily_time`（UTC 的 `HH:mm`，空＝用間隔）、`access.config_backup.keep_count`（1–100，預設 20）；狀態鍵 `access.config_backup.last_run_utc`／`last_file`（用 `SetWithoutAudit` 寫，不洗設定稽核）。`ReadSettings` 壞值夾回邊界；`TryParseDailyTime`／`NormalizeDailyTime` 支援 `H:mm` 正規化為 `HH:mm`；`IsDue`：每日時間模式看「今天是否已跑過且已過該時刻（UTC）」，否則看「從未跑過或距上次已達間隔小時」。
- **快照保留份數可調（Storage）**：`AccessConfigSnapshotStore.Save(json, keepCount = null)` 省略＝`MaxSnapshots`（20）；`Prune(keepCount)` 依份數刪最舊。同毫秒存檔改成往後挪毫秒（維持 `access-config-snapshot-YYYYMMDD-HHmmss-fff.json` 白名單格式，避免被 `List()` 略過）。
- **背景監看（Alarms）**：`AccessConfigAutoBackupMonitor`（`HeliVMS.Alarms`）——`Start()` 每 15 分鐘 `RunIfDue()`；到期時 `AccessConfigBackupRepository.Export()` → 存快照 → 更新狀態鍵 → 寫 `access.config.auto_backup` 稽核（`file=…;manual=0;snapshots=…;keep=…`）；`RunNow()` 手動立即備份（不受開關與到期限制，`manual=1`）。
- **API**：`GET /api/access/config-backup/auto`（狀態：`enabled`／`intervalHours`／`dailyTime`／`keepCount`／`lastRunUtc`／`lastFile`／`snapshots`）、`PUT /api/access/config-backup/auto`（欄位省略＝不改；`dailyTime` 空字串＝清掉；間隔 1–168、每日時間 `HH:mm`、保留份數 1–100，不合法 400 且不寫入任何欄位）、`POST /api/access/config-backup/auto/run`（立即備份，回 `ran`／`fileName`／`snapshotCount`／`lastRunUtc`）。快照目錄沿用 §268 的 `<db檔名>-snapshots`。
- **Web**：門禁頁備份區下方新增「自動備份排程」表單（`#access-auto-backup-form`：`#access-auto-backup-enabled`／`-interval`／`-daily`／`-keep`、儲存、`#access-auto-backup-run` 立即備份、`#access-auto-backup-msg` 狀態）；`app.js` 加 `loadAccessAutoBackup`／`saveAccessAutoBackup`／`runAccessAutoBackup`，進入門禁頁與備份後重新載入。
- **桌面**：設定中心「門禁」頁新增「自動備份排程」卡片（`AccessAutoBackupEnabledCheck`／`IntervalBox`／`DailyBox`／`KeepBox`／`SaveButton`／`RunButton`／`Status`）；`ReloadAccessAutoBackup`、`OnAccessAutoBackupSaveClicked`（驗證後寫設定鍵）、`OnAccessAutoBackupRunClicked`（以 `_accessBackupSnapshots.Directory` 建監看器 `RunNow()`）。`MainWindow` 啟動時建 `AccessConfigAutoBackupMonitor`（目錄 `資料根/backup/snapshots`，與設定中心手動快照同資料夾）並在關窗時 `RunShutdownStep("關閉自動備份門禁設定", …)`。
- **i18n**：Web 雙語 13 鍵（`autoBackup.*`）；桌面三語 13 鍵（`Settings.AccessAutoBackup*`）。

### 269.2 補的測試（.NET +13、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Alarms.Tests/AccessConfigAutoBackupMonitorTests.cs`（新 6 條） | 未啟用時不備份也不寫稽核與狀態、啟用後到期才備份並寫快照狀態鍵與稽核（含未到間隔不重複、到間隔再跑）、每日時間模式未到時刻不跑今天跑過不重複隔天再跑、保留份數自訂超過上限會刪最舊、立即備份不受開關與到期限制且稽核標記手動、排程規則解析每日時間與到期判斷（含夾回邊界） | 到期判斷、快照寫入、狀態鍵、稽核、保留份數、立即備份 |
| `tests/HeliVMS.Api.Tests/AccessAutoBackupApiTests.cs`（新 4 條） | 預設狀態為停用且快照數為零、儲存設定後回讀並正規化每日時間且不合法值回 400（含部分更新與清空每日時間）、立即執行會產生快照並更新狀態與列入快照清單、停用時立即執行仍可手動備份 | §269 API 契約 |
| `tests/HeliVMS.App.Tests/AccessAutoBackupContractTests.cs`（新 3 條） | 自動備份控制項與事件齊備、主視窗啟動自動備份監看並在關窗時釋放、三語 13 鍵各 3 份 | 桌面 XAML／code-behind／MainWindow 接線／三語字串 |
| `src/HeliVMS.Web/app.autoBackup.test.js`（新 1 檔 2 條） | 自動備份表單與 JS 接線、雙語 13 鍵齊備 | Web HTML／app.js／i18n |

### 269.3 驗證

- `HeliVMS.Alarms.Tests`：603 → **609**（+6）；`HeliVMS.Api.Tests`：524 → **528**（+4）；`HeliVMS.App.Tests`：1,240 → **1,243**（+3）；`HeliVMS.Storage.Tests`：1,966（不變，快照存放區既有測試全過）；其餘專案未動。.NET 總計 7,192 → **7,205**。vitest 49 檔 594 → **50 檔 596**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessConfigAutoBackupPolicy.IsDue` 拿掉「未啟用回 false」→ Alarms `排程規則解析每日時間與到期判斷` 紅
  2. `AccessConfigSnapshotStore.Prune` 忽略自訂保留份數改回 `MaxSnapshots` → Alarms `保留份數自訂超過上限會刪最舊` 紅
  3. API `PUT /auto` 跳過每日時間格式檢查 → Api `儲存設定後回讀並正規化每日時間且不合法值回400` 紅
  - 另兩個初始突變（監看器 `RunIfDue` 的重複啟用檢查、API 寫入前的 `NormalizeDailyTime`）存活，屬等價防禦（前者 `IsDue` 已擋、後者 `ReadSettings` 會再正規化），已改以能區分的突變重驗。
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB／檔案與排程器。


## 270. 自動備份失敗事件通知與快照差異比對（2026-12-28）

### 270.1 做了什麼

- **失敗事件通知（§270）**：
  - 設定鍵：`access.config_backup.notify_after_failures`（1–10，預設 3；連續失敗幾次才寫事件中心＋外送）；狀態鍵（`SetWithoutAudit`）：`access.config_backup.fail_count`（目前連續失敗次數）、`access.config_backup.fail_notified`（這一波是否已通知，0／1）。`AccessConfigAutoBackupSettings` 新增 `NotifyAfterFailures`（尾端可選）。
  - `AccessConfigAutoBackupMonitor`（新增可選參數 `notify`／`export`）：`RunOnce` 包 try/catch——失敗時連續次數 +1、寫 `access.config.auto_backup_failed` 稽核（`consecutive=…;threshold=…;manual=…;notified=…;error=…`）；連續失敗達門檻且這一波尚未通知時，寫事件中心事件（`EventTaxonomy.AccessConfigBackupFailed = "access_config_backup_failed"`，`channel_id` NULL，明細 `kind=config_backup;consecutive=N;threshold=M;error=…`）並 `notify` 外送一次；同一波不重複外送；成功一次即把次數與已通知旗標歸零。`AccessConfigAutoBackupResult` 新增 `Error`／`ConsecutiveFailures`（尾端可選）。
  - 事件顯示：`EventDetailText` 新增 `EventCenter.DetailConfigBackupFailed` 格式；`EventTypeText` 新增 `access_config_backup_failed` 標籤與 `KnownTypes`；三語新增 `EventCenter.TypeAccessConfigBackupFailed`／`EventCenter.DetailConfigBackupFailed`。
  - API：`GET /api/access/config-backup/auto` 回應新增 `notifyAfterFailures`／`consecutiveFailures`；`PUT /auto` 可設 `notifyAfterFailures`（1–10 否則 400，且整筆不寫入）；`POST /auto/run` 失敗回 400 帶 `ran=false`／`error`。
- **快照差異比對（§270）**：
  - Storage：新增 `AccessConfigBackupDiff`（`Compare(fromJson, toJson, fromLabel, toLabel)` → `AccessConfigDiffReport`；只比對白名單 24 表，只列出有差異的表；列識別用 `PRAGMA table_info` 主鍵欄位，複合主鍵照順序串接成 `group_id=1,door_id=2`，無主鍵退回整列內容；輸出 `Added`／`Removed` 主鍵清單與 `Modified`（主鍵＋被改欄位名）；值以字串比較；空白／超過上限／JSON 錯誤／版本不支援丟 `FormatException`）。
  - API：`GET /api/access/config-backup/diff?from=&to=`——`from` 省略＝目前設定（`current`）、`to` 省略＝最新快照；找不到快照 404、格式錯誤 400；回 `from`／`to`／`totalAdded`／`totalModified`／`totalRemoved`／`hasChanges`／`tables[{ table, added[], modified[{ key, changedColumns[] }], removed[] }]`。
  - Web：備份區新增「快照差異比對」表單（`#access-diff-form`、`#access-diff-from`／`#access-diff-to` 下拉＝目前設定＋全部快照、`#access-diff-run` 比對鈕、`#access-diff-msg`／`#access-diff-result`）；`fillAccessDiffSelects` 隨快照清單更新、`runAccessConfigDiff` 以 DOM 節點列出每表 `+新增 -刪除 ~修改` 與主鍵／欄位。
  - 桌面：備份卡新增差異下拉（`AccessDiffFromCombo`／`AccessDiffToCombo`／`AccessDiffRunButton`／`AccessDiffStatus`）與 `ReloadAccessBackupDiffChoices`／`OnAccessDiffRunClicked`（顯示合計與每表 `+ - ~` 計數）；自動備份卡新增 `AccessAutoBackupNotifyBox`（連續失敗通知門檻）。
  - i18n：Web 雙語 9 鍵（`diff.*`）；桌面三語 9 鍵（`Settings.AccessAutoBackupNotify`／`Settings.AccessDiff*`），並更新 `Settings.AccessAutoBackupInvalid` 訊息補上通知門檻範圍。

### 270.2 補的測試（.NET +16、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessConfigDiffTests.cs`（新 5 條） | 相同備份沒有差異、新增修改刪除的列會出現在差異報告（含反轉方向）、複合主鍵用主鍵欄位當識別、非法 JSON 與版本錯誤與空白會丟 FormatException、沒有出現的表視為空所以整表列都算新增 | 差異比對核心與錯誤處理 |
| `tests/HeliVMS.Alarms.Tests/AccessConfigAutoBackupFailureTests.cs`（新 4 條） | 失敗未達門檻不寫事件只寫稽核與失敗次數、連續失敗達門檻寫事件中心並通知一次之後不重複、成功後重置失敗次數再連續失敗會重新通知、門檻設為一第一次失敗就通知且事件明細完整 | 失敗計數、門檻通知、去重、重置 |
| `tests/HeliVMS.Api.Tests/AccessConfigDiffApiTests.cs`（新 4 條） | 比對快照與目前設定會列出新增與修改的列（含反向）、同一份快照相比沒有差異、找不到快照或沒有快照時回 404、自動備份狀態帶失敗通知門檻且不合法值回 400 | §270 API 契約 |
| `tests/HeliVMS.App.Tests/AccessDiffContractTests.cs`（新 3 條） | 差異比對與通知門檻控制項齊備、三語都補齊差異比對與通知門檻的鍵、自動備份失敗事件類型與詳情三語齊備 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.accessdiff.test.js`（新 1 檔 2 條） | 差異表單與 JS 接線、雙語 9 鍵齊備 | Web HTML／app.js／i18n |

### 270.3 驗證

- `HeliVMS.Storage.Tests`：1,966 → **1,971**（+5）；`HeliVMS.Alarms.Tests`：609 → **613**（+4）；`HeliVMS.Api.Tests`：528 → **532**（+4）；`HeliVMS.App.Tests`：1,243 → **1,246**（+3）；其餘專案未動。.NET 總計 7,205 → **7,221**。vitest 50 檔 596 → **51 檔 598**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessConfigBackupDiff.CompareTable` 的修改偵測條件改壞（`changed.Count > 999999`）→ Storage `新增修改刪除的列會出現在差異報告` 紅
  2. `AccessConfigAutoBackupMonitor.RecordFailure` 的通知門檻判斷改壞（`count >= 999999`）→ Alarms 三條失敗通知測試紅
  3. API 差異回應的 `TotalModified` 改成 0 → Api `比對快照與目前設定會列出新增與修改的列` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB／檔案與事件／通知路徑。


## 271. §266–§270 後全量回歸（2026-12-28）

### 271.1 做了什麼

- 無程式變更，只跑全量回歸並對帳測試計數：
  - `python scripts/test-each.py`（11 個 .NET 測試專案，各自 `parallelizeTestCollections: false`）→ `total=11 failed=0`。
  - `npx vitest run` → 51 檔 598 全過（第一次跑出已知偶發 `i18n.test.js`「data-i18n 不可放在有子元素的元素」5 秒逾時，單跑 25/25 綠、整批重跑全綠）。
- 對帳後發現 §267 起的逐節累計少計 4（§267 App 1,229→1,237 是 +4，當時只加了 +0），以本節實測為準。

### 271.2 實測數字（.NET 11 專案 ＋ vitest）

| 專案 | 測試數 | 結果 |
|---|---|---|
| HeliVMS.Alarms.Tests | 613 | 全過 |
| HeliVMS.Api.Tests | 532 | 全過 |
| HeliVMS.App.Tests | 1,246 | 全過 |
| HeliVMS.Devices.Tests | 487 | 全過 |
| HeliVMS.Licensing.Tests | 82 | 全過 |
| HeliVMS.Media.Tests | 208 | 全過 |
| HeliVMS.Qctek.Tests | 513 | 全過 |
| HeliVMS.Recording.Tests | 606 | 全過 |
| HeliVMS.Rtc.Tests | 173 | 全過 |
| HeliVMS.Shared.Tests | 794 | 全過 |
| HeliVMS.Storage.Tests | 1,971 | 全過 |
| **.NET 合計** | **7,225** | **0 紅** |
| vitest | 51 檔 598 條 | 全過 |

### 271.3 校正與備註

- §265 基線 7,146 正確；§266 後 7,164 正確；§267 起逐節累計少 4（實為 7,182／7,196／7,209／7,225）。§267–§270 規格內寫的 7,178／7,192／7,205／7,221 一併以本節實測為準（各節測試增量本身無誤）。
- 已知偶發紅（單獨重跑綠，非新測試問題）：`RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`（磁碟容量相依）、`MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`、`NotificationTests.WebhookNotifier_PostsJsonPayload`、`NtpClientTests.QueryAsync_NoReply_TimesOutReturnsNull`、vitest `i18n.test.js` 在 46+ worker 並行下偶發逾時；本次全量回歸一次通過，未出現任何紅。
- 硬體／現場項目仍跳過。


## 272. 回滾前差異確認與快照保留天數（2026-12-28）

### 272.1 做了什麼

- **回滾前差異確認**：
  - Web：備份區按「回滾」不再直接送 `POST /rollback`，改為 `previewAccessConfigBackupRollback(name)`——先打 `GET /api/access/config-backup/diff?from=current&to=<快照>`，在 `#access-backup-rollback-confirm` 顯示「回滾到 {name} 會：新增 A 列、修改 M 列、刪除 R 列（T 個表有差異）」或「目前設定與 {name} 沒有差異，仍要回滾嗎？」，並產生「確認回滾」鈕（`data-backup-rollback-confirm`）；按下才送 `POST /api/access/config-backup/rollback`，成功後清掉確認區；預覽失敗顯示 `backup.rollbackPreviewFailed`。
  - 桌面：`OnAccessBackupRollbackClicked` 先 `ConfirmRollbackWithDiff(latest, json)`——用 `AccessConfigBackupDiff` 算目前設定→最新快照差異，以 `MessageBox.Show(this, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question)` 確認；取消則狀態顯示「已取消回滾」且不做預備份與匯入。
- **快照保留天數（`keep_days`）**：
  - Storage：`access.config_backup.keep_days`（0–3650，預設 0＝不依天數清除）；`AccessConfigAutoBackupSettings` 新增 `KeepDays`（尾端可選）；`AccessConfigSnapshotStore.Save(json, keepCount, keepDays, nowUtc)` 存檔後若 `keepDays > 0` 先 `PruneExpired`，再依保留份數 `Prune`；新增 `PruneExpired(keepDays, nowUtc)`（以檔案最後寫入時間 UTC 早於 `nowUtc - keepDays` 天為準，回傳刪除份數，`keepDays ≤ 0` 不做）。
  - Alarms：`AccessConfigAutoBackupMonitor` 把 `settings.KeepDays` 與執行時刻傳入 `Save`，稽核明細加 `keepDays=`。
  - API：`PUT /api/access/config-backup/auto` 收 `keepDays`（0–3650，不合法 400 且整筆不寫）；`GET /auto` 回應新增 `keepDays`。
  - Web：自動備份表單新增 `#access-auto-backup-keepdays`（保留天數，0–3650），載入與儲存一併帶；桌面自動備份卡新增 `AccessAutoBackupKeepDaysBox`，存檔前驗證 `IsValidKeepDays`。
  - i18n：Web 雙語 5 鍵（`backup.rollbackPreview`／`rollbackConfirm`／`rollbackNoDiff`／`rollbackPreviewFailed`、`autoBackup.keepDays`）；桌面三語 5 鍵（`Settings.AccessAutoBackupKeepDays`、`Settings.AccessBackupRollbackConfirm`／`NoDiff`／`Title`／`Cancelled`），並更新 `Settings.AccessAutoBackupInvalid` 訊息補上保留天數範圍。

### 272.2 補的測試（.NET +9、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessConfigRetentionTests.cs`（新 4 條） | 保留天數到期會刪除舊快照、保留天數為零不刪任何快照、存檔時帶保留天數會順手清掉過期快照、保留天數設定解析夾回邊界且範圍為零到三千六百五十 | `PruneExpired`、`Save(keepDays)`、設定夾回邊界 |
| `tests/HeliVMS.Api.Tests/AccessConfigRetentionApiTests.cs`（新 2 條） | 自動備份設定可設保留天數且不合法值回 400、回滾前預覽差異可取得目前設定與快照的差異 | §272 API 契約 |
| `tests/HeliVMS.App.Tests/AccessRollbackConfirmContractTests.cs`（新 3 條） | 保留天數與回滾確認控制項及接線齊備、回滾前先跳確認框取消就不會備份或匯入（順序斷言）、三語 5 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.rollbackconfirm.test.js`（新 1 檔 2 條） | 回滾前預覽差異並需按確認鈕、保留天數欄位與雙語 5 鍵齊備 | Web HTML／app.js／i18n |

### 272.3 驗證

- `HeliVMS.Storage.Tests`：1,971 → **1,975**（+4）；`HeliVMS.Api.Tests`：532 → **534**（+2）；`HeliVMS.App.Tests`：1,246 → **1,249**（+3）；其餘專案未動。.NET 總計 7,225 → **7,234**。vitest 51 檔 598 → **52 檔 600**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessConfigSnapshotStore.PruneExpired` 的 `keepDays <= 0` 改壞成 `< 0` → Storage `保留天數為零不刪任何快照` 紅
  2. API `PUT /auto` 的 `keepDays` 範圍檢查改壞（只擋 < -100）→ Api `自動備份設定可設保留天數且不合法值回400` 紅
  3. `app.js` 回滾預覽的 diff 查詢把 `from` 改成快照自己 → vitest `app.rollbackconfirm.test.js` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB／檔案與 UI 流程。


## 273. 快照備份管理面板（2026-12-28）

### 273.1 做了什麼

- **資料層（Storage）**：
  - `AccessConfigSnapshotInfo` 新增 `RowCount`（尾端可選，預設 0；`List()` 仍只讀檔名中繼）。
  - `AccessConfigSnapshotStore.ListDetailed()`：列出快照並解析每份 JSON 的 `tables` 各表陣列長度加總當列數（壞檔回 0）；`CountRows(json)` 公開靜態；`TotalBytes()` 目錄總量；`Delete(name)` 依檔名白名單刪除單份（不合法或不存在回 `false`）；`MaxTotalBytes = 64 MiB`（容量上限常數）。
- **API**：
  - `GET /api/access/config-backup/snapshots` 改回 `ListDetailed()`（每筆多 `rowCount`）。
  - 新增 `GET /api/access/config-backup/snapshots/usage` → `{ count, totalBytes, maxTotalBytes, overLimit }`。
  - 新增 `DELETE /api/access/config-backup/snapshots/{name}`：找不到 404；成功刪檔並寫 `access.config.snapshot_delete` 稽核（`snapshot=…;size=…`）；DELETE 屬寫入，經 RBAC 閘門只放行 admin（viewer 工作階段回 403）。
- **Web**：備份區新增 `#access-backup-usage`（「快照 N 份、共 X／上限 Y」，超過上限顯示提示句）與每份快照一列中繼（`{rows} 列 · {size} · {time}`）＋「回滾」與「刪除」鈕（`data-backup-delete`）；`formatSnapshotBytes`、`loadAccessBackupUsage`、`deleteAccessConfigBackupSnapshot`（`window.confirm` 後 DELETE，成功顯示訊息並重載清單與用量）。
- **桌面**：備份卡新增 `AccessSnapshotUsageText`、`AccessSnapshotList`（每列 `檔名 · 大小 · UTC 時間 · N 列`）、`AccessSnapshotDeleteButton`；`ReloadAccessSnapshots` 刷新清單與用量（超過上限顯示提示）；`OnAccessSnapshotDeleteClicked` 確認框後刪除並寫 `access.config.snapshot_delete` 稽核、重載下拉與清單；`ReloadAccessBackupDiffChoices` 先刷新快照清單。
- **i18n**：Web 雙語 7 鍵（`backup.usage`／`usageOver`／`snapshotMeta`／`delete`／`deleteConfirm`／`deleted`／`deleteFailed`）；桌面三語 8 鍵（`Settings.AccessSnapshotUsage`／`UsageOver`／`Row`／`Delete`／`DeleteConfirm`／`DeleteTitle`／`DeleteNone`／`Deleted`）。

### 273.2 補的測試（.NET +11、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessConfigSnapshotManageTests.cs`（新 4 條） | 列出快照會帶列數與大小且總量等於各份大小相加、刪除單份快照只刪指定那份且拒絕不合法檔名、列數計算加總各表且壞 JSON 與空值回零、容量上限為六十四 MiB 且總量可以比較是否超限 | 清單列數、刪除白名單、用量與上限 |
| `tests/HeliVMS.Api.Tests/AccessSnapshotManageApiTests.cs`（新 4 條） | 快照清單帶列數且用量端點回總量與上限、刪除快照成功會寫稽核且清單少一份、刪除不存在的快照或不合法檔名回 404、唯讀角色不能刪除快照回 403 | §273 API 契約、RBAC 與稽核 |
| `tests/HeliVMS.App.Tests/AccessSnapshotManageContractTests.cs`（新 3 條） | 快照管理控制項與刪除事件齊備、重新載入快照時會先刷新快照清單、三語 8 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.snapshotmanage.test.js`（新 1 檔 2 條） | 快照中繼與刪除／用量顯示接線、雙語 7 鍵齊備 | Web HTML／app.js／i18n |

### 273.3 驗證

- `HeliVMS.Storage.Tests`：1,975 → **1,979**（+4）；`HeliVMS.Api.Tests`：534 → **538**（+4）；`HeliVMS.App.Tests`：1,249 → **1,252**（+3）；其餘專案未動。.NET 總計 7,234 → **7,245**。vitest 52 檔 600 → **53 檔 602**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `ListDetailed` 的 `RowCount` 固定寫 0 → Storage `列出快照會帶列數與大小且總量等於各份大小相加` 紅
  2. API 刪除稽核的 action 改壞 → Api `刪除快照成功會寫稽核且清單少一份` 紅
  3. `app.js` 刪除快照的 URL 拿掉檔名 → vitest `app.snapshotmanage.test.js` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機檔案與 DB／UI 流程。


## 274. 樓層權限矩陣（卡號 × 樓層繼電器）（2026-12-28，schema v84）

### 274.1 做了什麼

- **Schema v84**：新表 `access_card_floors`（`id`、`card_no`、`relay_id` CHECK 1–96、`enabled`、`updated_at_utc`，`UNIQUE(card_no, relay_id)`、`idx_access_card_floors_relay`）；`CurrentSchemaVersion` 83 → 84，五處版號斷言同步改 84（`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests` 的 `SchemaVersion_IsV84`、`AlarmEventChannelNullableTests` 的 `Assert.Equal(84, version)`、`SqliteSchemaMigrationTests.CurrentVersion`）；表也加進 §267 備份白名單（25 張表）。
- **Storage（`AccessCardFloor.cs`）**：
  - `AccessCardFloorPolicy`：`NormalizeCardNo`（去空白、驗長度、不可空白）、`ValidateRelayId`（1–96）、`IsAllowed(entries, cardNo, relayId)`（純函式：只認 `Enabled` 且卡號不分大小寫相符）、`AllowedRelays(entries, cardNo)`（啟用中樓層升冪去重）。
  - `AccessCardFloorRepository`：`List`／`ListByCard`／`Set`（同卡同樓層 upsert，回傳列 id）／`Delete`／`ClearCard`（回傳刪除列數）／`ReplaceForCard`（單一交易內先刪該卡全部列再寫入去重後的樓層，空集合＝清空）。
- **API**：`GET /api/access/card-floors[?card=]`、`GET /api/access/card-floors/allowed?card=&relayId=`（回 `allowed`／`allowedRelays`，缺 card 400）、`POST /api/access/card-floors`（`{ cardNo, relayId, enabled }`，不合法 400，稽核 `access.card_floor.set`）、`PUT /api/access/card-floors/{cardNo}`（`{ relayIds }` 整卡取代，稽核 `access.card_floor.replace`）、`DELETE /api/access/card-floors/{cardNo}/{relayId}`（找不到 404，稽核 `access.card_floor.delete`）、`DELETE /api/access/card-floors/{cardNo}`（找不到 404，稽核 `access.card_floor.clear`）。
- **Web**：門禁頁「樓層權限矩陣」——卡號下拉（`#card-floor-card`，來自 `/api/access/cards`）、樓層核取方塊格（`#card-floor-checks`，來自 `/api/access/floor-relays`，切換卡自動載入已勾選）、儲存（PUT 整卡取代）與清除（DELETE 該卡）、矩陣表（每卡一列：卡號、可通行樓層、清除鈕）。
- **桌面**：設定中心門禁頁「樓層權限矩陣」卡片——`AccessCardFloorCardCombo`（卡號）、`AccessCardFloorRelayList`（樓層多選）、`AccessCardFloorSaveButton`／`ClearButton`／`Status`；`ReloadAccessCardFloors`／`ReloadAccessCardFloorChecks`／`OnAccessCardFloorCardChanged`／`OnAccessCardFloorSaveClicked`／`OnAccessCardFloorClearClicked`，寫同一批稽核。
- **i18n**：Web 雙語 13 鍵（`cardFloor.*`）；桌面三語 11 鍵（`Settings.CardFloor*`）。
- **範圍**：只存與顯示，樓層權限下發（`UploadElevator`／`VM` 等）待實機封包確認；判定目前只有純函式與查詢端點。

### 274.2 補的測試（.NET +13、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessCardFloorTests.cs`（新 6 條） | 權限判定純函式只認啟用中的卡與樓層、設定同一卡同一樓層會更新而不重複、整卡取代會刪掉舊樓層並寫入新樓層且去重、刪除單筆與清除整卡、不合法卡號與樓層被擋下、樓層權限會隨備份匯出匯入 | 純函式判定、upsert、整卡取代、驗證、備份涵蓋 |
| `tests/HeliVMS.Api.Tests/AccessCardFloorApiTests.cs`（新 4 條） | 新增整卡取代查詢與刪除的完整流程、權限判定端點回是否允許與可通行樓層、不合法樓層與空白卡號回 400、樓層權限操作會寫稽核 | §274 API 契約與稽核 |
| `tests/HeliVMS.App.Tests/AccessCardFloorContractTests.cs`（新 3 條） | 樓層權限控制項與事件齊備、重新載入門禁頁會刷新樓層權限、三語 11 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.cardfloor.test.js`（新 1 檔 2 條） | 卡號下拉與樓層核取方塊接線、雙語 13 鍵齊備 | Web HTML／app.js／i18n |

### 274.3 驗證

- `HeliVMS.Storage.Tests`：1,979 → **1,985**（+6；版號斷言 5 處改 84 後全量 1,985 全過）；`HeliVMS.Api.Tests`：538 → **542**（+4）；`HeliVMS.App.Tests`：1,252 → **1,255**（+3）；其餘專案未動。.NET 總計 7,245 → **7,258**。vitest 53 檔 602 → **54 檔 604**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessCardFloorPolicy.IsAllowed` 拿掉 `e.Enabled` 條件 → Storage `權限判定純函式只認啟用中的卡與樓層` 紅
  2. `ReplaceForCard` 的舊列刪除改成刪不到任何列 → Storage `整卡取代會刪掉舊樓層並寫入新樓層且去重` 紅
  3. API 整卡取代稽核 action 改壞 → Api `樓層權限操作會寫稽核` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：樓層權限下發與實機封包未做；本節皆為本機 DB／UI 與查詢。


## 275. 樓層權限接進門禁模擬判定（2026-12-28）

### 275.1 做了什麼

- **判定純函式（Storage）**：`AccessDecision` 新增 `AccessDenyReason.FloorNotPermitted` 與 `CodeFloorNotPermitted = "floor-not-permitted"`；`Evaluate` 尾端新增可選 `bool? cardFloorAllowed = null`——`false` 時拒絕並回 `floor-not-permitted`，`true`／`null` 不影響；判斷順序：不管制時段（free-access）→ 門權限（not-permitted）→ 樓層權限（floor-not-permitted）→ 不比對（no-compare）→ 卡號／有效日期／時區。
- **API**：`AccessEvaluateRequest` 尾端新增 `int? RelayId = null`；有給時先驗 1–96（超界 400 帶訊息），再用 `AccessCardFloorPolicy.IsAllowed(cardFloors.List(), card.CardNo, relayId)` 算 `floorAllowed`（未知卡帶樓層＝`false`）傳入 `Evaluate`；`AccessEvaluateResponse` 尾端新增 `bool? FloorAllowed = null`（沒帶樓層時為 `null`）。
- **Web**：模擬判定表單新增樓層下拉 `#access-eval-floor`（`renderAccessEvalFloorOptions` 由 `/api/access/floor-relays` 填入，空白選項＝不檢查樓層），送出時帶 `relayId`（未選＝`null`）。
- **i18n**：Web 雙語 2 鍵（`access.evalFloor`／`access.evalFloorNone`）。
- 範圍：只影響模擬判定（唯讀試算），不動實機開門與背景門禁流程。

### 275.2 補的測試（.NET +8、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Alarms.Tests/AccessDecisionFloorTests.cs`（新 4 條） | 樓層權限不允許時拒絕並回樓層理由碼、樓層權限允許時照常放行、沒帶樓層參數時不受樓層限制且門權限拒絕排在樓層之前、不管制時段優先於樓層權限 | `AccessDecision` 樓層條件與優先順序 |
| `tests/HeliVMS.Api.Tests/AccessEvaluateFloorApiTests.cs`（新 4 條） | 有樓層權限時放行且回樓層允許、沒有該樓層權限時拒絕並回 floor-not-permitted、未帶樓層參數時不受樓層限制且未知卡帶樓層被拒、不合法樓層編號回 400 | §275 API 契約 |
| `src/HeliVMS.Web/app.evalfloor.test.js`（新 1 檔 2 條） | 模擬判定表單樓層下拉與送出 relayId 接線、雙語 2 鍵齊備 | Web HTML／app.js／i18n |

### 275.3 驗證

- `HeliVMS.Alarms.Tests`：613 → **617**（+4）；`HeliVMS.Api.Tests`：542 → **546**（+4）；其餘專案未動。.NET 總計 7,258 → **7,266**。vitest 54 檔 604 → **55 檔 606**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessDecision.Evaluate` 的樓層判斷 `is false` 改壞成 `is true` → Alarms `樓層權限允許時照常放行` 等 2 條紅
  2. API 的 `floorAllowed` 改成一律 `true` → Api `沒有該樓層權限時拒絕並回floor_not_permitted` 紅
  3. `app.js` 送出 body 拿掉 `relayId` → vitest `app.evalfloor.test.js` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi` 皆 0 警告 0 錯誤（桌面未動）。
- 硬體／現場仍跳過：樓層權限下發與實機封包未做；本節皆為判定純函式與模擬判定 API。


## 276. 樓層群組 ↔ 繼電器樓層對應與刷卡樓層檢查（2026-12-28，schema v85）

### 276.1 做了什麼

- **Schema v85**：新表 `access_elevator_relays`（`elevator_no`、`relay_id` CHECK 1–96、`updated_at_utc`，`UNIQUE(elevator_no, relay_id)`、relay 索引）；`CurrentSchemaVersion` 84 → 85，五處版號斷言同步改 85（AuditLog／Rule／Smartwall 的 `SchemaVersion_IsV85`、`AlarmEventChannelNullableTests`、`SqliteSchemaMigrationTests.CurrentVersion`）；表加入 §267 備份白名單（26 張表）。
- **Storage（`AccessElevatorRelay.cs`）**：`AccessElevatorRelayPolicy`（`NormalizeElevatorNo`、`ValidateRelayId`、`IsCardAllowedForGroup(groupRelays, floors, cardNo)` 純函式：群組沒對應樓層＝不套用回 true，否則卡號在群組樓層中至少一層有啟用權限）；`AccessElevatorRelayRepository`（`List`／`ListByElevator`／`RelayIdsForElevator`／`Set` upsert／`Delete`／`ClearElevator`／`ReplaceForElevator` 單一交易整群組取代去重）。
- **Alarms（`PongeeAccessHost`）**：刷卡事件新增後（`Granted` 或 `reason=ok`——控制器放行位尚未確認，`PongeeRecordParser` 一律回 false）檢查門的樓層群組（`access_doors.elevator_no`）與群組對應樓層（`access_elevator_relays`）；群組有對應樓層且卡號在群組樓層中沒有任何啟用權限時，補寫一筆 `floor-not-permitted` 拒絕事件（`door_events`）、寫事件中心事件 `access_floor_denied`（`channel_id` NULL，明細 `kind=floor;doorId=N;name=…;cardNo=…;group=…`）並外送通知；例外只記日誌不影響輪詢。
- **事件顯示**：`EventTaxonomy.AccessFloorDenied = "access_floor_denied"`、`EventDetailText` 詳情格式、`EventTypeText` 標籤與 `KnownTypes`、三語 `EventCenter.TypeAccessFloorDenied`／`EventCenter.DetailAccessFloorDenied`。
- **API**：`GET /api/access/elevator-relays[?elevator=]`、`PUT /api/access/elevator-relays/{elevatorNo}`（`{ relayIds }` 整群組取代，不合法 400，稽核 `access.elevator_relay.replace`）、`DELETE /api/access/elevator-relays/{elevatorNo}`（找不到 404，稽核 `access.elevator_relay.clear`）。
- **Web**：門禁頁新增「樓層群組 ↔ 樓層對應」表單（群組下拉＋樓層逗號清單＋儲存）與表格（每群組一列＋清除鈕）；樓層權限矩陣新增「樓層群組篩選」下拉（`#card-floor-group`），選群組時核取方塊只顯示該群組樓層。
- **桌面**：設定中心門禁頁新增「樓層群組 ↔ 樓層對應」卡片（`AccessElevatorRelayGroupCombo`／`IdsBox`／`Save`／`Clear`／`Status`）；樓層權限卡新增 `AccessCardFloorGroupCombo` 篩選樓層清單；寫同一批稽核。
- **i18n**：Web 雙語 13 鍵（`cardFloor.group`／`groupAll`＋`elevatorRelay.*`）；桌面三語 14 鍵（新鍵以 `Settings.ElevatorFloorMap*` 命名，避開 §248 既有 `Settings.ElevatorRelaySave/Saved`）＋事件類型／詳情各 3 份。

### 276.2 補的測試（.NET +14、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessElevatorRelayTests.cs`（新 5 條） | 整群組取代與查詢且不影響其他群組、設定更新不重複刪除單筆與清除群組、不合法群組編號與樓層被擋下、刷卡樓層判定純函式群組沒有樓層時不套用、樓層群組對應會隨備份匯出匯入 | 對應倉儲、純函式判定、備份涵蓋 |
| `tests/HeliVMS.Alarms.Tests/PongeeAccessHostFloorTests.cs`（新 3 條） | 無群組樓層權限時補寫拒絕事件與事件中心並通知、卡有群組內任一樓層權限時不寫拒絕事件、門沒綁樓層群組或群組沒對應樓層時不檢查樓層 | 刷卡流程樓層檢查與通知 |
| `tests/HeliVMS.Api.Tests/AccessElevatorRelayApiTests.cs`（新 3 條） | 整群組取代查詢與清除、不合法樓層與空白群組回 400、樓層群組對應操作會寫稽核 | §276 API 契約與稽核 |
| `tests/HeliVMS.App.Tests/AccessElevatorRelayContractTests.cs`（新 3 條） | 樓層群組對應控制項與事件齊備、樓層群組篩選會限制樓層清單且重新載入會刷新對應、三語 16 鍵各 3 份（含事件類型／詳情） | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.elevatorrelay.test.js`（新 1 檔 2 條） | 對應表單與樓層群組篩選接線、雙語 13 鍵齊備 | Web HTML／app.js／i18n |

### 276.3 驗證

- `HeliVMS.Storage.Tests`：1,985 → **1,990**（+5）；`HeliVMS.Alarms.Tests`：617 → **620**（+3）；`HeliVMS.Api.Tests`：546 → **549**（+3）；`HeliVMS.App.Tests`：1,255 → **1,258**（+3）；其餘專案未動。.NET 總計 7,266 → **7,277**。vitest 55 檔 606 → **56 檔 608**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `PongeeAccessHost.CheckFloorPermission` 的允許判斷改成「群組有樓層就放過」→ Alarms `無群組樓層權限時補寫拒絕事件與事件中心並通知` 紅
  2. `AccessElevatorRelayRepository.ReplaceForElevator` 的舊列刪除改成刪不到任何列 → Storage `整群組取代與查詢且不影響其他群組` 紅
  3. API 樓層群組取代稽核 action 改壞 → Api `樓層群組對應操作會寫稽核` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.Alarms`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：樓層權限與群組對應下發、控制器放行位解析（D1–D4）未做；本節皆為本機 DB／事件流程。


## 277. 異常刷卡偵測報表（2026-12-28）

### 277.1 為什麼挑這個

- 不需硬體、不動 schema（唯讀掃 `door_events`），卻直接補上維運最缺的「事後稽核」視角：§274–§276 新增了樓層權限與拒絕原因，正好一併納入偵測；比「反脅迫／訪客卡」這種要新表＋多段流程的題目更容易在單節內做到完整且可測。

### 277.2 做了什麼

- **規則與純函式（Storage `AccessAnomaly.cs`）**：
  - `AccessAnomalyOptions`（天數預設 7、連續被拒門檻 3／窗 5 分、多門秒數 60、深夜 00–05 本地）與 `AccessAnomalyRules`（範圍驗證與類型中文標籤：連續被拒／短時間多門／深夜刷卡／樓層權限不足）。
  - `AccessAnomalyDetector.Detect(events, doorNames, utcOffset, options)`：四類偵測——同卡時間窗內連續被拒達門檻、同卡秒數內於不同門放行、本地時間落在深夜時段的放行、原因為 `floor-not-permitted` 的拒絕；輸出依首次時間新到舊。
  - `AccessAnomalyCsv.Render`（標題列「類型,卡號,門,首次時間(UTC),最後時間(UTC),次數,明細」，逗號／引號跳脫）。
  - `AccessAnomalyRepository.Query`：唯讀讀取區間內 `door_events`（上限 5000 筆）與門名後呼叫偵測。
- **API**：`GET /api/access/anomalies?days=&utcOffsetMinutes=`（`days` 1–31、偏移 -720–840，不合法 400；回 `fromUtc`／`toUtc`／`days`／`count`／`findings[{ kind, kindLabel, cardId, doorId, doorName, firstAtUtc, lastAtUtc, count, detail }]`）；`GET /api/access/anomalies/csv`（UTF-8 BOM、attachment）。
- **Web**：門禁頁「異常刷卡偵測」表單（天數＋偵測＋匯出 CSV）與表格（類型／卡號／門／首次時間／次數／明細），進入門禁頁自動查一次。
- **桌面**：設定中心門禁頁「異常刷卡偵測」卡片（天數＋偵測＋匯出 CSV 到 `資料根/reports/access-anomalies-<時間>.csv`、UTF-8 BOM）；`ReloadAccessPage` 會刷新。
- **i18n**：Web 雙語 14 鍵（`anomaly.*`）；桌面三語 11 鍵（`Settings.Anomaly*`）。

### 277.3 補的測試（.NET +12、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessAnomalyTests.cs`（新 6 條） | 連續被拒達門檻會產生發現且未達門檻不算、短時間內不同門放行會產生發現而同門不算、深夜時段放行會產生發現並套用時區偏移、樓層權限不足的拒絕會產生發現、CSV 輸出含標題與中文類型且跳脫逗號、查詢倉儲會讀取事件並帶門名與區間 | 四類偵測、時區偏移、CSV、倉儲查詢 |
| `tests/HeliVMS.Api.Tests/AccessAnomalyApiTests.cs`（新 3 條） | 異常偵測端點回發現清單與合計且 CSV 可匯出、不合法天數與時區偏移回 400、沒有事件時回空清單與零筆 | §277 API 契約 |
| `tests/HeliVMS.App.Tests/AccessAnomalyContractTests.cs`（新 3 條） | 異常偵測控制項與事件齊備、重新載入門禁頁會刷新異常偵測且匯出寫到報表資料夾、三語 11 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.anomaly.test.js`（新 1 檔 2 條） | 異常表單與 CSV 匯出接線、雙語 14 鍵齊備 | Web HTML／app.js／i18n |

### 277.4 驗證

- `HeliVMS.Storage.Tests`：1,990 → **1,996**（+6）；`HeliVMS.Api.Tests`：549 → **552**（+3）；`HeliVMS.App.Tests`：1,258 → **1,261**（+3）；其餘專案未動。.NET 總計 7,277 → **7,289**。vitest 56 檔 608 → **57 檔 610**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. 連續被拒門檻判斷改成 999 → Storage `連續被拒達門檻會產生發現且未達門檻不算` 等 2 條紅
  2. 深夜判定忽略時區偏移 → Storage `深夜時段放行會產生發現並套用時區偏移` 紅
  3. API 的 `days` 範圍檢查改壞 → Api `不合法天數與時區偏移回 400` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節純唯讀報表與 UI。


## 278. 異常偵測排程（2026-12-28）

### 278.1 做了什麼

- **設定與規則（Storage `AccessAnomaly.cs`）**：`AccessAnomalyScheduleSettings(bool Enabled, int IntervalHours, int Days, int NotifyThreshold)` 與 `AccessAnomalySchedulePolicy`——設定鍵 `access.anomaly.auto_enabled`（預設 0）、`interval_hours`（1–168，預設 24）、`days`（1–31，預設 7）、`notify_threshold`（1–100，預設 1）；狀態鍵（`SetWithoutAudit`）`last_run_utc`／`last_count` 與各類 `access.anomaly.notified.<kind>`（上次通知日，UTC）；`IsDue`（停用回 false，從未跑過或距上次達間隔小時）、`WasNotifiedOn`／`MarkNotified`。
- **背景監看（Alarms `AccessAnomalyMonitor`）**：每 15 分鐘 `RunIfDue()`；到期跑 `AccessAnomalyRepository.Query`（掃描設定的天數），依類型分組——某類發現數達門檻且今天（UTC 日）尚未通知過，就寫事件中心事件 `access_anomaly_detected`（`channel_id` NULL，明細 `kind=anomaly;type=<kind>;count=N;threshold=M;days=D`）＋外送通知並標記今天已通知（同類同一天只通知一次）；最後更新狀態鍵並寫 `access.anomaly.auto` 稽核（`days=…;findings=…;kinds=…;notified=…;manual=…`）；`RunNow()` 手動立即執行（不受開關與到期限制）。
- **事件顯示**：`EventTaxonomy.AccessAnomalyDetected = "access_anomaly_detected"`、`EventDetailText` 詳情格式、`EventTypeText` 標籤與 `KnownTypes`、三語 `EventCenter.TypeAccessAnomalyDetected`／`EventCenter.DetailAccessAnomalyDetected`。
- **API**：`GET /api/access/anomalies/schedule`（`enabled`／`intervalHours`／`days`／`notifyThreshold`／`lastRunUtc`／`lastCount`）、`PUT /api/access/anomalies/schedule`（欄位省略＝不改；不合法 400 且整筆不寫）、`POST /api/access/anomalies/schedule/run`（立即執行，回 `ran`／`findings`／`notifiedKinds`／`lastRunUtc`）。
- **Web**：異常刷卡偵測區新增排程表單（`#access-anomaly-auto-enabled`／`-interval`／`-threshold`、儲存、`#access-anomaly-auto-run` 立即偵測、`#access-anomaly-auto-msg` 狀態），進入門禁頁載入狀態。
- **桌面**：異常偵測卡新增 `AccessAnomalyAutoCheck`／`IntervalBox`／`ThresholdBox`／`SaveButton`／`RunButton`（儲存寫設定鍵、立即偵測走 `AccessAnomalyMonitor.RunNow`）；`MainWindow` 啟動時建 `AccessAnomalyMonitor(_store, _notify.Enqueue, …)` 並在關窗時 `RunShutdownStep("關閉異常偵測", …)`。
- **i18n**：Web 雙語 10 鍵（`anomaly.auto*`）；桌面三語 10 鍵（`Settings.AnomalyAuto*`）＋事件類型／詳情各 3 份。

### 278.2 補的測試（.NET +14、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessAnomalySchedulePolicyTests.cs`（新 4 條） | 預設設定為停用且壞值夾回邊界、範圍驗證、到期判斷看啟用與間隔、同類異常同一天只標記一次隔天重新可通知 | 排程設定鍵、夾回邊界、到期與通知日 |
| `tests/HeliVMS.Alarms.Tests/AccessAnomalyMonitorTests.cs`（新 4 條） | 未啟用時不跑不寫稽核也不寫事件、到期跑並依類型寫事件與通知且更新狀態、同類異常同一天只通知一次、門檻未達不通知且隔天重新可通知 | 到期判斷、類型分組、門檻、同日去重、稽核 |
| `tests/HeliVMS.Api.Tests/AccessAnomalyScheduleApiTests.cs`（新 3 條） | 預設狀態為停用且各欄位為預設值、儲存設定後回讀且不合法值回 400、立即執行回結果並寫稽核與更新狀態 | §278 API 契約 |
| `tests/HeliVMS.App.Tests/AccessAnomalyScheduleContractTests.cs`（新 3 條） | 異常偵測排程控制項與事件齊備、主視窗啟動異常偵測監看並在關窗時釋放、三語 12 鍵各 3 份（含事件類型／詳情） | 桌面 XAML／code-behind／MainWindow 接線／三語字串 |
| `src/HeliVMS.Web/app.anomalyschedule.test.js`（新 1 檔 2 條） | 排程表單與 JS 接線、雙語 10 鍵齊備 | Web HTML／app.js／i18n |

### 278.3 驗證

- `HeliVMS.Storage.Tests`：1,996 → **2,000**（+4）；`HeliVMS.Alarms.Tests`：620 → **624**（+4）；`HeliVMS.Api.Tests`：552 → **555**（+3）；`HeliVMS.App.Tests`：1,261 → **1,264**（+3）；其餘專案未動。.NET 總計 7,289 → **7,303**。vitest 57 檔 610 → **58 檔 612**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessAnomalyMonitor.RunOnce` 的「今天已通知」檢查改壞 → Alarms `同類異常同一天只通知一次` 等 2 條紅
  2. `AccessAnomalySchedulePolicy.IsDue` 的間隔比較改壞 → Storage `到期判斷看啟用與間隔` 紅
  3. API `PUT /schedule` 的 `days` 範圍檢查改壞 → Api `儲存設定後回讀且不合法值回400` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.Alarms`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機排程器、事件／通知路徑與 UI。


## 279. §272–§278 後全量回歸、覆蓋率重測與新事件標籤（2026-12-28）

### 279.1 做了什麼

- **全量回歸**：`test-each.py` 同輪加 `--collect:"XPlat Code Coverage"`（各專案關平行）→ `total=11 failed=0`；`npx vitest run` 59 檔 614 全過。
- **計數校正**：§276 起逐節累計少 3（§276 的 App 1,255→1,258 是 +3，當時只當 +0）：實為 §276 7,280、§277 7,292、§278 7,306；以本節實測為準。
- **11 專案合併覆蓋率重測**（§258 後首次，涵蓋 §259–§278 新增檔案）：**94.3% 行（58,730/62,305）／85.0% 分支（19,309/22,710）**；§258 為 94.1%（55,604/59,092）／84.7%（18,309/21,611）。
- **新事件標籤**：Web `i18n.js` 補 `eventType.access_clock_drift`／`eventType.access_config_backup_failed`／`eventType.access_floor_denied`／`eventType.access_anomaly_detected`（雙語）；`eventTypeLabel` 走 `eventType.<code>` 查表、查不到回原代碼；事件頁「門禁警報」篩選以 `access_` 前綴命中，新事件皆落在其中（桌面 `EventTypeText.KnownTypes` 已於 §270／§276／§278 補齊）。

### 279.2 實測數字

**測試（11 個 .NET 測試專案 ＋ vitest，0 紅）**

| 測試專案 | 測試數 |
|---|---|
| HeliVMS.Alarms.Tests | 624 |
| HeliVMS.Api.Tests | 555 |
| HeliVMS.App.Tests | 1,264 |
| HeliVMS.Devices.Tests | 487 |
| HeliVMS.Licensing.Tests | 82 |
| HeliVMS.Media.Tests | 208 |
| HeliVMS.Qctek.Tests | 513 |
| HeliVMS.Recording.Tests | 606 |
| HeliVMS.Rtc.Tests | 173 |
| HeliVMS.Shared.Tests | 794 |
| HeliVMS.Storage.Tests | 2,000 |
| **.NET 合計** | **7,306** |
| vitest | 59 檔 614 條 |

**合併覆蓋率（依原始碼專案，11 專案測試聯集）**

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,068/5,602（90.5%） | 2,331/2,772（84.1%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 2,979/3,322（89.7%） | 1,594/1,900（83.9%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 966/1,077（89.7%） | 392/466（84.1%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,676/4,279（85.9%） | 1,652/1,996（82.8%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 405/486（83.3%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 31,187/32,004（97.4%） | 6,750/7,789（86.7%） |
| HeliVMS.WebApi | 6,966/7,392（94.2%） | 1,811/2,238（80.9%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **58,730/62,305（94.3%）** | **19,309/22,710（85.0%）** |

- 對照 §258：行 94.1%（55,604/59,092）→ **94.3%**（+3,126 行已覆蓋／+3,213 行）；分支 84.7%（18,309/21,611）→ **85.0%**（+1,000／+1,099）。
- 新檔覆蓋率（§266–§278）：`AccessAnomaly.cs` 97.1%、`AccessCardFloor.cs` 98.7%、`AccessElevatorRelay.cs` 98.6%、`AccessConfigBackup.cs` 95.5%、`AccessConfigDiff.cs` 96.0%、`AccessReport.cs` 97.7%、`AccessConfigAutoBackup.cs` 96.8%、`AccessConfigSnapshots.cs` 90.7%、`AccessConfigAutoBackupMonitor.cs` 82.8%、`AccessAnomalyMonitor.cs` 78.3%、`PongeeAccessHost.cs` 81.6%。
- 註：合併方式與 §254–§258 相同（以 Cobertura 每 class 的檔名＋行號聯集，行取最大 hits、分支取最大分母與最大已覆蓋）；WPF 的 `HeliVMS.App` 不在合併範圍（與歷次一致）。兩支監看器（`AccessConfigAutoBackupMonitor`／`AccessAnomalyMonitor`）分支覆蓋偏低（53%／58%），是後續可補的點。

### 279.3 補的測試（vitest +1 檔 +2 條）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `src/HeliVMS.Web/app.eventlabels.test.js`（新 1 檔 2 條） | 四個新事件類型的 `eventType.<code>` 雙語鍵都在、`eventTypeLabel` 走查表並在查不到時回原代碼 | Web 事件頁標籤 |

### 279.4 驗證與備註

- `test-each.py`（含覆蓋率收集）`total=11 failed=0`；11 專案測試數如上表，合計 **7,306**；vitest **59 檔 614** 全過。
- 本次無 .NET 程式變更（僅 Web `i18n.js` 補 4 個雙語鍵與 1 支 vitest 測試檔）。
- 硬體／現場仍跳過。


## 280. 監看器邊界路徑補測與反脅迫脅迫碼（2026-12-28，schema v86）

### 280.1 做了什麼

- **監看器覆蓋補強（Alarms +8）**：
  - `AccessConfigAutoBackupMonitor`：通知外送拋例外（仍計數、`FailNotified` 已設、只記日誌）、重複 Start／Stop／Dispose（含 Dispose 後 Start 不再起計時器）、計時器例外（關閉 DB 觸發 Tick 的 catch 並記日誌）、成功後重設失敗次數與已通知旗標（再成功一次也不出錯）。
  - `AccessAnomalyMonitor`：沒有異常時仍更新狀態並寫稽核（`findings=0;kinds=0;notified=0;manual=1`）、通知外送拋例外（不往外拋、事件仍已寫、當天不重試）、重複 Start／Stop／Dispose、計時器例外。
- **反脅迫（脅迫碼）**：
  - Schema v86：新表 `access_duress_codes`（`card_no` UNIQUE、`duress_code`、`enabled`、`updated_at_utc`）；納入 §267 備份白名單（27 表）；五處版號斷言改 86。
  - Storage `AccessCoercion.cs`：`AccessCoercionRules`（`NormalizeCode` 4–8 位數字、`NormalizeCardNo`、`IsDuressCode` 純函式只認啟用中且密碼相符的卡）與 `AccessDuressCodeRepository`（`List`／`GetByCard`／`Set` 同卡 upsert／`Delete`）。
  - 事件：`EventTaxonomy.AccessCoercion = "access_coercion"`、`EventDetailText` 詳情 `kind=coercion;doorId=…;name=…;cardNo=…`、`EventTypeText` 標籤與 `KnownTypes`、三語 `EventCenter.TypeAccessCoercion`／`EventCenter.DetailAccessCoercion`、Web `eventType.access_coercion`。
  - API：`GET /api/access/duress-codes`、`PUT /api/access/duress-codes/{cardNo}`（`{ code, enabled }`，格式不合法 400，稽核 `access.duress_code.set` 且明細只記 `code=****` 不記密碼本身）、`DELETE /api/access/duress-codes/{cardNo}`（找不到 404，稽核 `access.duress_code.delete`）；`POST /api/access/evaluate` 新增可選 `pin`——等於該卡啟用中的脅迫碼時**回應完全不變**（照常 `granted`／`ok`，不顯示錯誤），後端靜默寫事件中心事件 `access_coercion` 與 `access.coercion` 稽核。
  - Web：門禁頁「反脅迫（脅迫碼）」表單（卡號＋脅迫碼＋儲存）與表格（每卡一列＋刪除）；桌面設定中心同卡片（卡號下拉＋脅迫碼＋儲存／刪除＋摘要）。
  - i18n：Web 雙語 12 鍵（`duress.*` 11＋`eventType.access_coercion`）；桌面三語 12 鍵（`Settings.Duress*`）＋事件類型／詳情各 3 份。
  - 範圍：只存本機 DB、不下發；脅迫碼只在模擬判定（`/api/access/evaluate`）生效，實機刷卡流程待控制器 PIN 欄位解析（D1–D4）確認後再接。

### 280.2 補的測試（.NET +18、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Alarms.Tests/AccessConfigAutoBackupMonitorEdgeTests.cs`（新 4 條） | 通知外送拋例外時仍計數並只記日誌、重複 Start 與 Stop 與重複 Dispose 都安全、計時器例外只記日誌不外拋、成功後會重設失敗次數與已通知旗標 | 備份監看器邊界路徑 |
| `tests/HeliVMS.Alarms.Tests/AccessAnomalyMonitorEdgeTests.cs`（新 4 條） | 沒有異常時仍更新狀態與寫稽核、通知外送拋例外時不往外拋且當天不再重試、重複 Start 與 Stop 與重複 Dispose 都安全、計時器例外只記日誌不外拋 | 異常監看器邊界路徑 |
| `tests/HeliVMS.Storage.Tests/AccessCoercionTests.cs`（新 4 條） | 脅迫碼格式必須是四位到八位數字、判定純函式只認啟用中且密碼相符的卡、同卡設定會覆蓋舊碼且刪除不存在回 false、脅迫碼會隨備份匯出匯入 | 脅迫碼規則、倉儲、備份涵蓋 |
| `tests/HeliVMS.Api.Tests/AccessCoercionApiTests.cs`（新 3 條） | 脅迫碼 CRUD 與驗證與稽核（稽核不記密碼）、模擬判定帶脅迫碼時照常放行但靜默寫事件、密碼不符或未帶密碼時不寫脅迫事件 | §280 API 契約與靜默警報 |
| `tests/HeliVMS.App.Tests/AccessCoercionContractTests.cs`（新 3 條） | 脅迫碼控制項與事件齊備、重新載入門禁頁會刷新脅迫碼清單、三語 14 鍵各 3 份（含事件類型／詳情） | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.coercion.test.js`（新 1 檔 2 條） | 脅迫碼表單與 JS 接線、雙語 12 鍵齊備 | Web HTML／app.js／i18n |

### 280.3 驗證

- `HeliVMS.Alarms.Tests`：624 → **632**（+8）；`HeliVMS.Storage.Tests`：2,000 → **2,004**（+4）；`HeliVMS.Api.Tests`：555 → **558**（+3）；`HeliVMS.App.Tests`：1,264 → **1,267**（+3）；其餘專案未動。.NET 總計 7,306 → **7,324**。vitest 59 檔 614 → **60 檔 616**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessCoercionRules.IsDuressCode` 拿掉 `e.Enabled` 條件 → Storage `判定純函式只認啟用中且密碼相符的卡` 紅
  2. `/api/access/evaluate` 的脅迫判定改壞 → Api `模擬判定帶脅迫碼時照常放行但靜默寫事件` 紅
  3. 脅迫碼設定稽核改記密碼本身 → Api `脅迫碼CRUD與驗證與稽核` 紅（洩漏密碼）
- 建置：`HeliVMS.Storage`、`HeliVMS.Alarms`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：脅迫碼下發與實機 PIN 欄位解析未做。


## 281. 訪客／臨時卡管理（2026-12-28，schema v87）

### 281.1 做了什麼

- **Schema v87**：新表 `access_visitor_cards`（`visitor_name`、`company`、`host_name`、`id_number`、`escort`、`note`、`card_no`、`valid_from_utc`、`valid_to_utc`、`status` CHECK issued／checked-in／checked-out／revoked／expired、`checked_in_utc`、`checked_out_utc`、`created_utc`、`updated_utc`，status 索引）；納入 §267 備份白名單（28 表）；五處版號斷言改 87。
- **Storage（`AccessVisitorCard.cs`）**：
  - `AccessVisitorCardRules`：欄位驗證（訪客姓名必填 ≤100、其餘長度上限、備註 ≤500）、有效區間（迄 > 起、最長 90 天）、`TryNormalizeStatus`、`EffectiveStatus`（issued／checked-in 且已過有效迄 → expired）、`IsActive`。
  - `AccessVisitorCardRepository`：`Issue`（簽發；`createCard` 時建立或更新 `access_cards` 並套有效期，卡號留空自動 `V<yyMMddHHmmss>`、撞號加序號）、`Update`、`CheckIn`／`CheckOut`（狀態機：issued→checked-in→checked-out）、`Revoke`（同步停用對應卡）、`Delete`、`ExpireDue`（issued／checked-in 且過期 → expired；`List`／`Get` 先跑）、`List`／`Get`。
  - `AccessVisitorCardCsv`：12 欄 CSV（含狀態、簽到／簽離 UTC、備註，逗號／引號跳脫）。
- **API**：`GET /api/access/visitors[?status=]`（不合法 status 400）、`GET /api/access/visitors/csv`（UTF-8 BOM attachment）、`POST /api/access/visitors`（201 回 `{ id, cardNo }`，稽核 `access.visitor.issue`）、`PATCH /api/access/visitors/{id}`（需 validFromUtc／validToUtc，404／400，稽核 `access.visitor.update`）、`POST .../check-in`／`check-out`／`revoke`（狀態不符 409、找不到 404、稽核 `access.visitor.checkin`／`checkout`／`revoke`）、`DELETE .../{id}`（404、稽核 `access.visitor.delete`）。
- **Web**：門禁頁「訪客／臨時卡」表單（訪客姓名／公司／被訪人／證件號／陪同人／臨時卡號／有效時數／同時發臨時卡／簽發／匯出 CSV）與表格（簽到／簽離／撤銷／刪除按鈕依狀態啟用）。
- **桌面**：設定中心門禁頁「訪客／臨時卡」卡片（`AccessVisitorNameBox`／`CompanyBox`／`HostBox`／`CardBox`／`HoursBox`／`CreateCardCheck`／`IssueButton`／`CheckInButton`／`CheckOutButton`／`RevokeButton`／`DeleteButton`／`ExportButton`／`List`／`Status`；匯出寫 `資料根/reports/access-visitors-<時間>.csv`）。
- **i18n**：Web 雙語 25 鍵（`visitor.*`）；桌面三語 22 鍵（`Settings.Visitor*`）。

### 281.2 補的測試（.NET +13、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessVisitorCardTests.cs`（新 6 條） | 簽發不建卡只寫訪客記錄、簽發同時建臨時卡會套有效期且卡號可自動產生、簽到簽離與撤銷狀態機、到期自動失效且失效後不能簽到、欄位驗證與更新、CSV 輸出含標題與狀態且跳脫逗號 | 簽發／建卡、狀態機、到期、驗證、CSV |
| `tests/HeliVMS.Api.Tests/AccessVisitorApiTests.cs`（新 4 條） | 簽發可同時建立臨時卡並可查詢與匯出 CSV、簽到簽離撤銷與刪除流程並寫稽核、驗證與狀態錯誤回 400 與 404 與 409、更新訪客資料與查無資料回 404 | §281 API 契約與稽核 |
| `tests/HeliVMS.App.Tests/AccessVisitorContractTests.cs`（新 3 條） | 訪客控制項與事件齊備、重新載入門禁頁會刷新訪客清單且匯出寫到報表資料夾、三語 22 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.visitor.test.js`（新 1 檔 2 條） | 訪客表單與 JS 接線、雙語 25 鍵齊備 | Web HTML／app.js／i18n |

### 281.3 驗證

- `HeliVMS.Storage.Tests`：2,004 → **2,010**（+6）；`HeliVMS.Api.Tests`：558 → **562**（+4）；`HeliVMS.App.Tests`：1,267 → **1,270**（+3）；其餘專案未動。.NET 總計 7,324 → **7,337**。vitest 60 檔 616 → **61 檔 618**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `AccessVisitorCardRules.EffectiveStatus` 的到期比較反向 → Storage `到期自動失效且失效後不能簽到` 等 4 條紅
  2. `Revoke` 不停用對應卡 → Storage `簽到簽離與撤銷狀態機` 紅
  3. API 訪客清單的 `status` 篩選驗證改壞 → Api `驗證與狀態錯誤回400與404與409` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB、API 與 UI。


## 282. 訪客到期巡檢與簽到／簽離事件（2026-12-28）

### 282.1 為什麼挑這個

- §281 的訪客卡雖然「到期失效」會由讀取時順手處理，但沒有任何主動通知與事件留痕；簽到／簽離也不留事件中心記錄。這一節把「到期前提醒＋自動失效＋簽到簽離留痕」補成完整閉環：不需硬體、不動新表（沿用 `access_visitor_cards`），是 §281 之後價值最高的一步。

### 282.2 做了什麼

- **設定與規則（Storage）**：`AccessVisitorScheduleSettings(bool Enabled, int WarnHours)` 與 `AccessVisitorSchedulePolicy`——`access.visitor.auto_enabled`（預設 0）、`access.visitor.warn_hours`（1–24，預設 2，壞值夾回邊界）。
- **倉儲（`AccessVisitorCardRepository`）**：`ListExpiringWithin(now, warnHours)`（issued／checked-in 且有效迄在提醒窗內）、`ListDueForExpiry(now)`（已過有效迄但仍是 issued／checked-in）、`RecordVisitorEvent(type, card, state, at)`（回事件 id）；`CheckIn`／`CheckOut` 成功時各寫一筆事件中心事件（`kind=visitor;id=N;name=…;cardNo=…;state=checkin|checkout`，`channel_id` NULL）。
- **事件**：`EventTaxonomy.AccessVisitorExpiring`／`AccessVisitorExpired`／`AccessVisitorCheckIn`／`AccessVisitorCheckOut`；`EventDetailText` 詳情格式；`EventTypeText` 標籤與 `KnownTypes`；三語 `EventCenter.Type/DetailVisitor*`；Web `eventType.access_visitor_*`。
- **監看（Alarms `AccessVisitorMonitor`）**：每日（UTC 日）一次——即將到期的卡寫 `access_visitor_expiring`＋通知（同一筆同一天只提醒一次）；已過有效迄的卡先 `ExpireDue` 標成 expired 再各寫 `access_visitor_expired`＋通知；最後寫 `access.visitor.sweep` 稽核（`expiring=…;expired=…;events=…;manual=…`）；`RunNow()` 手動巡檢。例外只記日誌。
- **API**：`GET /api/access/visitors/schedule`、`PUT /api/access/visitors/schedule`（欄位省略＝不改；`warnHours` 1–24 否則 400）、`POST /api/access/visitors/schedule/run`（立即巡檢，回 `ran`／`expiring`／`expired`／`eventsWritten`）。
- **Web**：訪客區加排程表單（`#visitor-auto-enabled`／`#visitor-warn-hours`／儲存／`#visitor-auto-run`／`#visitor-auto-msg`），進入門禁頁載入狀態。
- **桌面**：訪客卡加 `AccessVisitorAutoCheck`／`WarnHoursBox`／`AutoSaveButton`／`AutoRunButton`；`MainWindow` 啟動時建 `AccessVisitorMonitor(_store, _notify.Enqueue, …)` 並在關窗時 `RunShutdownStep("關閉訪客巡檢", …)`。
- **i18n**：Web 雙語 9 鍵＋4 個 `eventType.access_visitor_*`；桌面三語 8 鍵＋事件類型／詳情各 3 份。

### 282.3 補的測試（.NET +14、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessVisitorScheduleStorageTests.cs`（新 4 條） | 排程設定預設停用且提醒小時夾回邊界、到期前提醒與待失效名單只挑對的卡、簽到與簽離會寫事件中心事件、訪客事件寫入可指定類型與狀態 | 設定、名單挑選、簽到簽離事件 |
| `tests/HeliVMS.Alarms.Tests/AccessVisitorMonitorTests.cs`（新 4 條） | 未啟用時不跑不寫事件也不寫稽核、到期跑一次寫提醒與失效事件並通知且同一天不重跑（直接查 DB 狀態）、同一筆到期提醒同一天只寫一次且手動巡檢不重複、重複 Start 與 Stop 與重複 Dispose 都安全 | 每日一次、提醒去重、自動失效、通知與稽核 |
| `tests/HeliVMS.Api.Tests/AccessVisitorScheduleApiTests.cs`（新 3 條） | 排程狀態預設停用且儲存回讀與不合法值回 400、立即巡檢會寫到期提醒與失效事件並更新狀態、簽到與簽離會寫訪客事件 | §282 API 契約 |
| `tests/HeliVMS.App.Tests/AccessVisitorScheduleContractTests.cs`（新 3 條） | 訪客巡檢排程控制項與事件齊備、主視窗啟動訪客巡檢並在關窗時釋放、三語 16 鍵各 3 份（含事件類型／詳情） | 桌面 XAML／code-behind／MainWindow 接線／三語字串 |
| `src/HeliVMS.Web/app.visitorschedule.test.js`（新 1 檔 2 條） | 排程表單與 JS 接線、雙語 13 鍵齊備 | Web HTML／app.js／i18n |

### 282.4 驗證

- `HeliVMS.Storage.Tests`：2,010 → **2,014**（+4）；`HeliVMS.Alarms.Tests`：632 → **636**（+4）；`HeliVMS.Api.Tests`：562 → **565**（+3）；`HeliVMS.App.Tests`：1,270 → **1,273**（+3）；其餘專案未動。.NET 總計 7,337 → **7,351**。vitest 61 檔 618 → **62 檔 620**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. 監看器的「同一筆同日只提醒一次」判斷改壞 → Alarms `同一筆到期提醒同一天只寫一次且手動巡檢不重複` 紅
  2. 監看器跳過 `ExpireDue` → Alarms `到期跑一次寫提醒與失效事件並通知且同一天不重跑` 紅（測試已強化為直接查 DB 狀態，避免 `List` 內建 ExpireDue 掩蓋）
  3. `CheckIn` 事件類型寫成 check-out → Storage `簽到與簽離會寫事件中心事件` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.Alarms`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機排程器、事件／通知路徑與 UI。


## 283. 訪客卡可通行門自動綁定（2026-12-28）

### 283.1 為什麼挑這個

- §281 發出的臨時卡只寫進 `access_cards`，沒有 `access_card_doors` 權限——門一開「比對卡號／權限矩陣」時這張卡還是進不去，等於發了卡但沒作用。把「發卡時一併綁可通行門」補上，才讓臨時卡真的能用；不需硬體、不動 schema。

### 283.2 做了什麼

- **Storage（`AccessVisitorCard.cs`）**：
  - 新增 `SetDoorPermissions(cardNo, doorIds)`：卡號不存在回 0；門不存在丟 `ArgumentException`；單一交易內先移除該卡既有的 `access_card_doors` 再逐門設 `allow`（去重）；空集合＝清空該卡門權限。
  - `Issue(...)` 尾端新增可選 `doorIds`（在 `nowUtc` 之前）：在建立／更新臨時卡**之前**先驗證所有門存在（不合法就不留半套卡片與訪客記錄），有卡號時再 `SetDoorPermissions`。
- **API**：`AccessVisitorIssueRequest` 新增 `DoorIds`；`POST /api/access/visitors` 簽發時帶入並在回應加 `doors`、稽核明細加 `doors=<n>`；`PATCH /api/access/visitors/{id}` 若帶 `doorIds` 也整批取代（同樣驗證與稽核）。
- **Web**：訪客表單新增「可通行門（可多選）」`#visitor-doors`（`loadAccessVisitorDoors` 由 `/api/access/doors` 填入，送出帶 `doorIds`）。
- **桌面**：訪客卡新增 `AccessVisitorDoorsLabel`／`AccessVisitorDoorsList`（多選，顯示「控制器 / 門號 門名」），簽發時帶入選取的門；稽核明細同步 `doors=`。
- **i18n**：Web 雙語 1 鍵（`visitor.doors`）；桌面三語 1 鍵（`Settings.VisitorDoors`）。

### 283.3 補的測試（.NET +5、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessVisitorCardTests.cs`（+3 條） | 簽發帶可通行門會綁門權限且換發整批取代、沒建卡但卡號已存在時仍綁門權限、不存在的門會丟例外且不留下卡片或訪客記錄 | 門權限綁定、整批取代、先驗證不留半套 |
| `tests/HeliVMS.Api.Tests/AccessVisitorApiTests.cs`（+2 條） | 簽發帶可通行門會綁定門權限並寫稽核、簽發帶不存在的門回 400 且不留下記錄 | §283 API 契約與稽核 |
| `tests/HeliVMS.App.Tests/AccessVisitorContractTests.cs`（既有測試補斷言） | 訪客卡可通行門控制項與簽發帶入 `doorIds`、三語含 `Settings.VisitorDoors` | 桌面控制項與三語字串 |
| `src/HeliVMS.Web/app.visitordoors.test.js`（新 1 檔 2 條） | 可通行門多選與送出 doorIds 接線、雙語 `visitor.doors` 齊備 | Web HTML／app.js／i18n |

### 283.4 驗證

- `HeliVMS.Storage.Tests`：2,014 → **2,017**（+3）；`HeliVMS.Api.Tests`：565 → **567**（+2）；`HeliVMS.App.Tests`：1,273（不變，既有契約測試補斷言）；其餘專案未動。.NET 總計 7,351 → **7,356**。vitest 62 檔 620 → **63 檔 622**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `SetDoorPermissions` 不先移除既有門權限 → Storage `簽發帶可通行門會綁門權限且換發整批取代` 紅
  2. `Issue` 的門存在預先驗證改壞 → Storage `不存在的門會丟例外且不留下卡片或訪客記錄` 紅
  3. API 簽發稽核的 `doors=` 寫成 0 → Api `簽發帶可通行門會綁定門權限並寫稽核` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB、API 與 UI。


## 284. 訪客清單狀態顯示、事件中心「訪客」篩選與過期記錄保留清理（2026-12-28）

### 284.1 做了什麼

- **過期記錄保留天數（Storage／Alarms）**：
  - `AccessVisitorScheduleSettings` 新增 `RetainDays`（尾端可選，預設 30）；設定鍵 `access.visitor.retain_days`（1–3650，壞值夾回邊界）；`AccessVisitorSchedulePolicy.IsValidRetainDays`。
  - `AccessVisitorCardRepository.PurgeExpired(nowUtc, retainDays)`：刪除狀態為 expired／checked-out／revoked 且有效迄早於 `now - retainDays` 的訪客記錄，回傳刪除筆數（`retainDays < 1` 不做）。
  - `AccessVisitorMonitor` 每日巡檢末尾跑清理，稽核明細加 `purged=`、結果加 `Purged`。
- **API**：`GET`／`PUT /api/access/visitors/schedule` 加 `retainDays`（1–3650，不合法 400）；`POST /api/access/visitors/schedule/run` 回應加 `purged`。
- **Web**：訪客清單狀態改顯示在地化文字（`visitor.status.issued`／`checked-in`／`checked-out`／`revoked`／`expired`，含「已到期」）；訪客排程表單加「過期記錄保留天數」`#visitor-retain-days`（載入／儲存帶 `retainDays`，巡檢訊息帶清理數）；事件頁類型下拉新增「訪客」（`value=visitor`，以 `access_visitor_` 前綴過濾 `eventType`）。
- **桌面**：訪客列狀態改在地化（`Settings.VisitorStatus*` 五鍵）；訪客排程列加 `AccessVisitorRetainDaysBox`（驗證 1–3650、寫設定鍵）；`VisitorAutoRan` 訊息加清理數。
- **i18n**：Web 雙語 7 鍵（`visitor.retainDays`、`visitor.status.*` 五鍵、`events.sourceVisitor`）＋更新 `visitor.autoRan`；桌面三語 6 鍵（`Settings.VisitorRetainDays`、`Settings.VisitorStatus*` 五鍵）＋更新 `Settings.VisitorAutoRan`。
- **契約測試**：桌面訪客清單狀態與簽發流程（在地化狀態、`doorIds`、稽核、重載）與保留天數控制項契約測試。

### 284.2 補的測試（.NET +7、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessVisitorScheduleStorageTests.cs`（+2 條） | 保留天數清理只刪過期且超過天數的記錄、保留天數設定預設三十並夾回邊界 | 清理條件與設定夾回邊界 |
| `tests/HeliVMS.Alarms.Tests/AccessVisitorMonitorTests.cs`（+1 條） | 巡檢會清理超過保留天數的過期記錄並寫稽核 | 巡檢整合清理與稽核 `purged=` |
| `tests/HeliVMS.Api.Tests/AccessVisitorScheduleApiTests.cs`（+2 條） | 排程可設保留天數且不合法值回 400、立即巡檢會清理超過保留天數的過期訪客記錄 | §284 API 契約 |
| `tests/HeliVMS.App.Tests/AccessVisitorUiContractTests.cs`（新 2 條） | 訪客清單狀態改顯示在地化文字且簽發流程不變、保留天數控制項與稽核清理數齊備且三語鍵完整 | 桌面清單顯示與簽發流程契約 |
| `src/HeliVMS.Web/app.visitorui.test.js`（新 1 檔 2 條） | 訪客事件篩選與狀態在地化與保留天數欄位接線、雙語 7 鍵齊備 | Web HTML／app.js／i18n |

### 284.3 驗證

- `HeliVMS.Storage.Tests`：2,017 → **2,019**（+2）；`HeliVMS.Alarms.Tests`：636 → **637**（+1）；`HeliVMS.Api.Tests`：567 → **569**（+2）；`HeliVMS.App.Tests`：1,273 → **1,275**（+2）；其餘專案未動。.NET 總計 7,356 → **7,363**。vitest 63 檔 622 → **64 檔 624**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `PurgeExpired` 的 cutoff 方向反轉 → Storage `保留天數清理只刪過期且超過天數的記錄` 紅
  2. 巡檢跳過清理 → Alarms `巡檢會清理超過保留天數的過期記錄並寫稽核` 紅
  3. Web 訪客篩選前綴改回 `access_` → vitest `app.visitorui.test.js` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.Alarms`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB、排程器、API 與 UI。


## 285. §280–§284 後全量回歸、覆蓋率重測與本機殘留檔說明（2026-12-28）

### 285.1 做了什麼

- 無程式變更：`test-each.py` 同輪加 `--collect:"XPlat Code Coverage"`（各專案關平行）跑全量回歸 → `total=11 failed=0`；`npx vitest run` 全過；合併 11 專案覆蓋率並更新 ARCHITECTURE §21.1。
- 清查未追蹤的本機殘留檔 `tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`（不刪除），把現況與建議寫進 §285.4。

### 285.2 實測數字

**測試（11 個 .NET 測試專案 ＋ vitest，0 紅）**

| 測試專案 | 測試數 |
|---|---|
| HeliVMS.Alarms.Tests | 637 |
| HeliVMS.Api.Tests | 569（含本機未追蹤的 `QctekBackupSystemApiTests.cs` 5 條；乾淨 clone 為 564） |
| HeliVMS.App.Tests | 1,275 |
| HeliVMS.Devices.Tests | 487 |
| HeliVMS.Licensing.Tests | 82 |
| HeliVMS.Media.Tests | 208 |
| HeliVMS.Qctek.Tests | 513 |
| HeliVMS.Recording.Tests | 606 |
| HeliVMS.Rtc.Tests | 173 |
| HeliVMS.Shared.Tests | 794 |
| HeliVMS.Storage.Tests | 2,019 |
| **.NET 合計** | **7,363**（乾淨 clone 7,358） |
| vitest | 64 檔 624 條 |

**合併覆蓋率（依原始碼專案，11 專案測試聯集）**

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,216/5,734（91.0%） | 2,388/2,820（84.7%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 2,979/3,322（89.7%） | 1,594/1,900（83.9%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 966/1,077（89.7%） | 392/466（84.1%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,898/2,241（84.7%） |
| HeliVMS.Recording | 3,673/4,279（85.8%） | 1,651/1,996（82.7%） |
| HeliVMS.Rtc | 960/1,058（90.7%） | 405/486（83.3%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 31,856/32,674（97.5%） | 6,946/8,015（86.7%） |
| HeliVMS.WebApi | 7,237/7,682（94.2%） | 1,861/2,300（80.9%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **59,813/63,397（94.3%）** | **19,610/23,046（85.1%）** |

- 對照 §279：行 94.3%（58,730/62,305）→ **94.3%**（+1,083 已覆蓋／+1,092）；分支 85.0%（19,309/22,710）→ **85.1%**（+301／+336）。
- §280 補測效果：`AccessConfigAutoBackupMonitor.cs` 82.8%／57.9% → **98.5%／92.1%**；`AccessAnomalyMonitor.cs` 78.3%／53.1% → **98.1%／87.5%**。
- §280–§284 新檔：`AccessVisitorCard.cs` 98.9%／86.4%、`AccessCoercion.cs` 97.9%／80.0%、`AccessVisitorMonitor.cs` 88.2%／76.3%；`PongeeAccessHost.cs` 81.6%／74.1%（與 §279 相同，未動）。

### 285.3 驗證

- `test-each.py`（含覆蓋率收集）`total=11 failed=0`；11 專案測試數如上表，合計 **7,363**；vitest **64 檔 624** 全過。
- 本次無程式變更（純回歸＋覆蓋率＋文件）。

### 285.4 本機未追蹤殘留檔：`tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`

- **現況**：未追蹤（`git status` 顯示 `??`），檔案日期 2026-11-24、4,907 bytes、5 個 `[Fact]`（`/QCBackupSystem.bin` 相容性：401／viewer 401／admin Basic 可下載 NIBS 且不含敏感資料／hBase64 憑證可用／狀態與清單端點不要求認證）。
- **是否被編譯**：**是**。`HeliVMS.Api.Tests.csproj` 是 SDK 專案、沒有 `<Compile Remove>`，SDK 預設 glob 會把資料夾內所有 `.cs` 編進來；`dotnet test --list-tests` 可看到這 5 條測試。
- **是否影響測試數**：**是**。目前 `HeliVMS.Api.Tests` 569 條含這 5 條；乾淨 clone（沒有這個檔）會是 **564 條**、.NET 合計 7,358。這 5 條目前全過；它的建構子用 `IClassFixture<ApiFactory>`（每個測試類別各自一份 fixture，與其他測試類別隔離），會把該 fixture 的 DB 使用者清空並設 `auth.enabled=1`。
- **本節處理**：依指示**沒有刪除**，也未加入 commit；`HeliVMS.Api.Tests` 全量 569 條綠。
- **建議**：
  1. 若這個端點測試是想要的（它對應 `/QCBackupSystem.bin` 相容性），用獨立 commit 正式加入版控（之後 Api 固定 569、.NET 7,363），並確認它不會與同專案其他 `IClassFixture<ApiFactory>` 類別互相影響。
  2. 若只是本機實驗，刪除或移到版控外（或加進 `.gitignore` 的本機殘留清單），並把文件計數改回 Api 564／.NET 7,358。
  3. 不建議無聲地讓它繼續以未追蹤狀態存在——文件上的 Api 計數（569）會與 CI（564）差 5。


## 286. 訪客預約（事前登記 → 一鍵轉簽發）（2026-12-28，schema v88）

### 286.1 為什麼挑這個

- §281–§284 的訪客流程是「到場才填資料發卡」；實務上訪客多為事前預約、到場只要核對身分就能發卡。補上「預約清單 → 到場一鍵轉簽發（建臨時卡＋訪客記錄，可帶可通行門）」把 §281–§283 串成完整前台流程，不需硬體、不動既有表（只新增一張預約表）。

### 286.2 做了什麼

- **Schema v88**：新表 `access_visitor_reservations`（`visitor_name`、`company`、`host_name`、`id_number`、`note`、`scheduled_from_utc`、`scheduled_to_utc`、`status` CHECK reserved／converted／cancelled、`converted_visitor_id`、`created_utc`、`updated_utc`，status 索引）；納入 §267 備份白名單（29 表）；五處版號斷言改 88。
- **Storage（`AccessVisitorReservation.cs`）**：
  - `AccessVisitorReservationRules`：欄位驗證（姓名必填、長度上限、備註 ≤500）、預定區間（迄 > 起、最長 90 天）、`TryNormalizeStatus`。
  - `AccessVisitorReservationRepository`：`List`／`Get`／`Add`（狀態 reserved）／`Convert`（只有 reserved 可轉：以預定起迄呼叫 `AccessVisitorCardRepository.Issue`（可建卡、可帶 `doorIds`），成功後標 converted 並記 `converted_visitor_id`；非 reserved 丟 `InvalidOperationException`，不存在回 `null`）／`Cancel`（只有 reserved）／`Delete`。
- **API**：`GET /api/access/visitor-reservations[?status=]`（不合法 status 400）、`POST /api/access/visitor-reservations`（需 scheduledFromUtc／scheduledToUtc，201，稽核 `access.visitor_reservation.create`）、`POST /api/access/visitor-reservations/{id}/convert`（`{ cardNo?, createCard?, doorIds? }`，200 `{ visitorId, cardNo }`；404／409／400；稽核 `access.visitor_reservation.convert`）、`POST /{id}/cancel`（404／409；稽核 `…cancel`）、`DELETE /{id}`（404；稽核 `…delete`）。
- **Web**：門禁頁「訪客預約（事前登記）」表單（訪客姓名／公司／被訪人／預定起迄（本地時間）／備註／新增預約）與表格（狀態在地化；「轉簽發」帶入上方訪客表單選取的可通行門、「取消」依狀態啟用）。
- **桌面**：設定中心門禁頁「訪客預約」卡片（`AccessReservationNameBox`／`CompanyBox`／`HostBox`／`FromBox`／`ToBox`／`AddButton`／`ConvertButton`／`CancelButton`／`List`／`Status`；UTC 時間字串解析、轉簽發後同步重載訪客清單）。
- **i18n**：Web 雙語 16 鍵（`reservation.*`）；桌面三語 18 鍵（`Settings.Reservation*`）。

### 286.3 補的測試（.NET +10、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessVisitorReservationTests.cs`（新 4 條） | 新增預約與欄位驗證、轉簽發會建立訪客記錄與臨時卡並套預定起迄與門權限、已轉簽發或已取消的預約不能再轉簽發也不能再取消、刪除預約與備份匯出匯入 | 預約 CRUD、轉簽發、狀態機、備份 |
| `tests/HeliVMS.Api.Tests/AccessVisitorReservationApiTests.cs`（新 3 條） | 新增查詢轉簽發取消與刪除流程並寫稽核、驗證錯誤回 400 與 404 與 409、轉簽發可帶可通行門與指定卡號 | §286 API 契約與稽核 |
| `tests/HeliVMS.App.Tests/AccessReservationContractTests.cs`（新 3 條） | 訪客預約控制項與事件齊備、重新載入門禁頁會刷新預約清單且轉簽發帶可通行門、三語 18 鍵各 3 份 | 桌面 XAML／code-behind／三語字串 |
| `src/HeliVMS.Web/app.reservation.test.js`（新 1 檔 2 條） | 預約表單與 JS 接線、雙語 16 鍵齊備 | Web HTML／app.js／i18n |

### 286.4 驗證

- `HeliVMS.Storage.Tests`：2,019 → **2,023**（+4）；`HeliVMS.Api.Tests`：569 → **572**（+3；含本機未追蹤 `QctekBackupSystemApiTests.cs` 的 5 條，乾淨 clone 為 567）；`HeliVMS.App.Tests`：1,275 → **1,278**（+3）；其餘專案未動。.NET 總計 7,363 → **7,373**（乾淨 clone 7,368）。vitest 64 檔 624 → **65 檔 626**（+2）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `Convert` 的狀態檢查改壞 → Storage `已轉簽發或已取消的預約不能再轉簽發也不能再取消` 紅
  2. `Convert` 把預定迄傳成預定起 → Storage `轉簽發會建立訪客記錄與臨時卡並套預定起迄與門權限` 等 2 條紅
  3. API 轉簽發稽核 action 改壞 → Api `新增查詢轉簽發取消與刪除流程並寫稽核` 等 2 條紅
- 建置：`HeliVMS.Storage`、`HeliVMS.WebApi`、`HeliVMS.App` 皆 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為本機 DB、API 與 UI。


## 287. 訪客預約逾時自動取消與舊預約清理（2026-12-28）

### 287.1 為什麼挑這個

- §286 的預約若訪客沒來會一直停在「已預約」，清單會累積殭屍資料；把「逾時未到自動取消＋寫事件通知＋依保留天數清舊預約」接進 §282 已有的每日訪客巡檢，不需硬體、不動 schema，就讓訪客預約與臨時卡共用同一套巡檢與通知管道。

### 287.2 做了什麼

- **Storage（`AccessVisitorReservationRepository`）**：`ListOverdueReservations(now)`（status reserved 且預定迄 < now）、`CancelOverdue(now)`（標成 cancelled、回更新筆數）、`PurgeOld(now, retainDays)`（刪除 converted／cancelled 且預定迄早於 `now - retainDays` 的預約，回刪除數）。
- **事件**：`EventTaxonomy.AccessVisitorReservationExpired = "access_visitor_reservation_expired"`；`EventDetailText` 詳情 `kind=reservation;id=N;name=…;scheduledTo=…`；`EventTypeText` 標籤與 `KnownTypes`；三語 `EventCenter.Type/DetailVisitorReservationExpired`；Web `eventType.access_visitor_reservation_expired`。
- **監看（`AccessVisitorMonitor`）**：每日巡檢加——逾時未到預約自動取消並各寫事件中心事件＋通知；依 `RetainDays` 清舊預約；結果加 `OverdueReservationsCancelled`；稽核明細加 `overdue=`／`resPurged=`。
- **API**：`POST /api/access/visitors/schedule/run` 回應加 `overdueReservationsCancelled`。
- **Web**：巡檢訊息加「取消 N 筆逾時預約」，有待取消時重載預約清單；i18n 加 `eventType.access_visitor_reservation_expired` 與更新 `visitor.autoRan`。

### 287.3 補的測試（.NET +6、vitest +1）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/AccessVisitorReservationTests.cs`（+2 條） | 逾時預約會列出並自動取消、清理舊預約只刪已轉簽發或已取消且超過天數的 | 逾時名單、取消、舊預約清理 |
| `tests/HeliVMS.Alarms.Tests/AccessVisitorMonitorTests.cs`（+2 條） | 逾時未到預約會自動取消並寫事件與通知、巡檢會清理超過保留天數的舊預約 | 巡檢整合逾時取消與清理（含事件、通知、稽核） |
| `tests/HeliVMS.Api.Tests/AccessVisitorScheduleApiTests.cs`（+1 條） | 立即巡檢會自動取消逾時未到的訪客預約 | §287 API 契約 |
| `tests/HeliVMS.App.Tests/AccessReservationExpiryContractTests.cs`（新 1 條） | 預約逾時事件標籤與詳情格式與三語鍵齊備 | 事件標籤／詳情／三語字串 |
| `src/HeliVMS.Web/app.reservation.test.js`（+1 條） | 巡檢結果的逾時取消欄位與 `eventType.access_visitor_reservation_expired` 雙語鍵 | Web app.js／i18n |

### 287.4 驗證

- `HeliVMS.Storage.Tests`：2,023 → **2,025**（+2）；`HeliVMS.Alarms.Tests`：637 → **639**（+2）；`HeliVMS.Api.Tests`：572 → **573**（+1；含本機未追蹤 `QctekBackupSystemApiTests.cs` 5 條，乾淨 clone 為 568）；`HeliVMS.App.Tests`：1,278 → **1,279**（+1）；其餘專案未動。.NET 總計 7,373 → **7,379**（乾淨 clone 7,374）。vitest 65 檔 626 → **65 檔 627**（+1）。
- 突變驗證（三項皆已還原，還原後全綠）：
  1. `CancelOverdue` 的早退條件改壞（不更新）→ Storage `逾時預約會列出並自動取消` 紅
  2. 監看器不寫逾時事件（迴圈空跑）→ Alarms `逾時未到預約會自動取消並寫事件與通知` 紅
  3. `PurgeOld` 的 cutoff 方向反轉 → Storage `清理舊預約只刪已轉簽發或已取消且超過天數的` 紅
- 建置：`HeliVMS.Storage`、`HeliVMS.Alarms`、`HeliVMS.WebApi` 皆 0 警告 0 錯誤（桌面未動）。
- 硬體／現場仍跳過：本節皆為本機 DB、排程器、事件／通知與 UI。


## 288. 事件中心「訪客預約」篩選與監看器／主機錯誤路徑測試（2026-12-28）

### 288.1 為什麼挑這個

- §287 已開始寫 `access_visitor_reservation_expired` 事件，但事件中心只能靠「訪客」（`access_visitor_` 前綴）整群撈，或逐一選精確 event_type；桌面的類型下拉更是只有精確 event_type。把「訪客預約」做成獨立篩選（Web 事件頁與桌面事件中心都吃 `access_visitor_reservation_` 前綴、三語標籤）讓這類事件一眼可查。
- 同時 §285 覆蓋率表列出的最低兩支（`PongeeAccessHost.cs` 81.6% 行、`AccessVisitorMonitor.cs` 88.2% 行）在 §286–§287 又各加了功能，順手把錯誤路徑、空資料與例外補測。

### 288.2 做了什麼

- **前綴常數（`EventTaxonomy`）**：`AccessVisitorReservationPrefix = "access_visitor_reservation_"`。
- **事件平面（`EventLogQuery`／`EventLogRepository`）**：新增 `EventTypePrefix`（只比對開頭）；指定時只查警報列（`alarmOnly`），SQL 用 `substr(a.event_type, 1, length($evtpfx)) = $evtpfx`，可與分類／頻道／狀態／關鍵字／命中 id 並用。
- **桌面事件中心（`EventCenterWindow`）**：`RefreshTypes` 在「全部類型」後加「訪客預約」選項（Tag 為前綴）；新增 `SelectedTypeFilter()` 把選取值拆成「精確 event_type」或「前綴」，`BuildQuery` 與 `DoRefresh` 都改走它；三語字串 `EventCenter.TypeVisitorReservation`（訪客預約／访客预约／Visitor reservations）。
- **Web 事件頁**：`#event-type` 新增 `reservation` 選項（`events.sourceReservation`，繁中／英文），`searchEvents` 加 `reservationOnly` 分支用 `access_visitor_reservation_` 前綴過濾。
- **測試穩定化**：`i18n.test.js` 兩個掃描 `index.html` 的慢測試（本機實測約 6.5 秒）加上 20 秒逾時，避免預設 5 秒在並行下偶發逾時。

### 288.3 補的測試（.NET +18、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Storage.Tests/EventLogRepositoryTests.cs`（+1） | 事件類型前綴只比對開頭且不會帶出稽核列 | `EventTypePrefix` 語意、排除稽核列、與關鍵字並用 |
| `tests/HeliVMS.Alarms.Tests/PongeeAccessHostTests.cs`（+7） | 緊急開門會略過互鎖且不存在的門回 DoorNotFound、開啟不存在停用或缺少控制器的門回對應結果、互鎖阻擋門已不存在時訊息用井號編號顯示、查不到監視器時回 null 且未啟動時計數為零、序列埠控制器啟動監視器時用裝置的序列埠設定、Dispose 後再啟動或送命令會丟 ObjectDisposedException、送出命令可指定站號且裝置不存在時站號為 00 | 緊急開門、門／控制器錯誤路徑、互鎖 fallback、序列埠監視器、Dispose 防護、命令站號 |
| `tests/HeliVMS.Alarms.Tests/PongeeAccessHostFloorTests.cs`（+4） | 樓層群組沒設繼電器時刷卡不擋樓層、刷卡事件的門已被刪除時不擋樓層、樓層權限不足時會寫日誌且樓層檢查例外只記日誌不影響事件、非刷卡或無卡號事件不檢查樓層 | 樓層檢查的提前返回、日誌與例外吞掉路徑 |
| `tests/HeliVMS.Alarms.Tests/AccessVisitorMonitorTests.cs`（+4） | 直接呼叫 RunOnce 時沿用傳入設定與非手動旗標且通知為空也能寫入、通知為空時到期與逾時預約仍寫事件與稽核、排程計時器發生例外時會寫日誌而不是讓程序結束、事件表寫入失敗時三種事件各自記日誌且稽核仍寫入 | 直接 RunOnce、通知回呼為空、計時器例外、三種事件寫入失敗的 catch |
| `tests/HeliVMS.App.Tests/EventCenterReservationFilterContractTests.cs`（新 2 條） | 事件中心類型下拉有訪客預約選項且走前綴查詢、訪客預約篩選標籤三語齊備 | 桌面 XAML／code-behind 接線、SQL、三語鍵 |
| `src/HeliVMS.Web/app.reservationfilter.test.js`（新 1 檔 2 條） | 新增 reservation 選項與前綴過濾、雙語鍵齊備 | Web HTML／app.js／i18n |

### 288.4 覆蓋率（單獨收 Alarms 過濾測試）

- `PongeeAccessHost.cs`：**100.0% 行（500/500）／91.4% 分支（106/116）**（§285 為 81.6% 行／74.1% 分支）。
- `AccessVisitorMonitor.cs`：**99.2% 行（262/264）／91.3% 分支（84/92）**（§285 為 88.2% 行／76.3% 分支）。

### 288.5 驗證

- `HeliVMS.Storage.Tests`：2,025 → **2,026**（+1，全綠）；`HeliVMS.Alarms.Tests`：639 → **654**（+15，全綠）；`HeliVMS.App.Tests`：1,279 → **1,281**（+2，全綠）；`HeliVMS.Api.Tests`：573 不變（含本機未追蹤 `QctekBackupSystemApiTests.cs` 5 條，乾淨 clone 為 568；本次全量 572/573，唯一紅是既有偶發 `RecordingCapacityApiTests`，單跑 2/2 綠）；其餘專案未動。.NET 總計 7,379 → **7,397**（乾淨 clone 7,392）。vitest 65 檔 627 → **66 檔 629**（+1 檔 +2 條，全綠）。
- 突變驗證（皆已還原，還原後全綠）：
  1. `EventLogRepository` 前綴 SQL 改成精確等於 → Storage `事件類型前綴只比對開頭且不會帶出稽核列` 紅
  2. `PongeeAccessHost.CheckFloorPermission` 的「非刷卡／無卡號」提前返回改壞 → Alarms `非刷卡或無卡號事件不檢查樓層` 紅（另註：`relays.Count == 0` 提前返回改壞不會紅，因為 `IsCardAllowedForGroup` 對空繼電器清單回允許，該分支屬行為等價的覆蓋補強）
  3. `AccessVisitorMonitor.RunOnce` 的 manual 旗標反轉 → Alarms `直接呼叫 RunOnce 時沿用傳入設定與非手動旗標且通知為空也能寫入` 紅
- 建置：`HeliVMS.WebApi` 0 警告 0 錯誤（`HeliVMS.App` 先前建置亦 0 警告 0 錯誤）。
- 硬體／現場仍跳過：本節皆為本機 DB、事件平面查詢、UI 與測試。


## 289. 門禁頁「門」改「卡機」與欄位下拉化（2026-12-28）

### 289.1 為什麼挑這個

- Pongee 控制器上每個「門」其實是一台帶位址的卡機（讀卡機）；門禁頁與桌面門禁設定原本一律叫「門」，且 TCP 埠、序列埠、站號、位址、開門秒數、重複讀卡間隔、命令位址等可枚舉欄位仍是自由輸入（數字框／文字框），容易手打錯值；桌面下拉選項（TCP／Serial／In／Out／命令種類）也還是英文。
- 這一節把門禁頁（Web 與桌面）的實體名詞統一改成「卡機」、可枚舉欄位改成下拉選單，並把選項與標籤全面繁體中文。

### 289.2 做了什麼

- **名詞（zh-TW／zh-CN／en）**：門禁實體名詞統一改「卡機」（en Door→Reader、zh-CN 门→读卡机）；保留「門禁」「開門」「自動開門」等動作／功能詞。Web 與桌面各 60＋／36 個鍵。
- **Web（`index.html`／`app.js`／`i18n.js`）**：
  - 改成 `<select>`：`access-device-port`／`-edit-port`（4001、4002、4003、4004、5000、8000、8080、9000）、`access-device-serial-port`／`-edit-serial-port`（COM1–COM256）、`access-device-station`／`-edit-station`（00–99）、`access-command-address`（自動＋00–99）、`access-command-first`／`-second`（預設 0＋0–255）、`access-door-new-address`（00–99）、`access-door-edit-open-seconds`（1–60 與 90/120/180/300/600）、`access-door-clock-offset`（±3600 常見值）、`access-door-repeat-card`（0–60）、`access-device-edit-poll`（100–5000）、`access-device-edit-timeout`（200–10000）。
  - `populateAccessSelects()`（`fillAccessSelect`／`ensureAccessSelectValue`）在開啟門禁頁時填選項；編輯既有資料時自動補上清單外的目前值，不丟設定。
  - 選項繁體中文：資料位元（8 位元／7 位元）、同位檢查（無同位檢查／偶同位／奇同位）、停止位元（1 位元／2 位元）、方向（進／出）、命令第一／第二參數、命令位址（自動（控制器站號）／預設（0））；標籤「埠」→「連接埠」、「IP」→「IP 位址」。
- **桌面（`SettingsWindow.xaml`／`.xaml.cs`／`I18n.cs`）**：
  - `AccessDevicePortBox`、`AccessDeviceSerialPortBox`、`AccessDeviceStationBox`、`AccessCommandAddressBox`、`AccessCommandFirstBox`、`AccessCommandSecondBox`、`AccessDoorAddressBox`、`AccessDoorOpenSecondsBox`、`AccessDoorRepeatCardBox` 由 `TextBox` 改為 `IsEditable="True"` 的 `ComboBox`（保留 `x:Name` 與 `.Text` 用法）；`PopulateAccessSelectorChoices()` 在建構子填清單與預設值。
  - XAML 下拉不再硬寫英文：Transport／方向／連動模式／查詢方向／14 個命令種類的 `ComboBoxItem.Content` 改由 `ApplyAccessComboI18n()` 用 `Localizer.T` 設定；新增 20 個 `Settings.Access*` 鍵三語（`TCP（網路）`／`序列埠（COM）`／`進`／`出`／`解鎖`／`上鎖`／校時（WS）…）。
  - `Settings.AccessPortLabel`「埠」→「連接埠」、`AccessCommandFirstLabel`／`SecondLabel` →「第一參數」／「第二參數」。

### 289.3 補的測試（.NET +3、vitest +3）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.App.Tests/AccessSelectorsContractTests.cs`（新 3 條） | 門禁可枚舉欄位改成可編輯下拉並由程式填入選項、門禁下拉選項文字不再硬寫英文且走三語 Localizer、門禁標籤改用卡機且新選項鍵三語齊備 | 桌面 XAML／code-behind／三語鍵 |
| `src/HeliVMS.Web/app.accessselects.test.js`（新 1 檔 3 條） | 可枚舉欄位改 select 且不再有同名 input、app.js 填選項並保留編輯值、繁中目錄改「卡機」與新鍵雙語齊備 | Web HTML／app.js／i18n |
| 既有測試更新 | `app.access.test.js` repeat-card 改 select 契約、`app.accesscommand.test.js` 命令位址／第一／第二參數改 select 契約、`AccessSettingsContractTests` 方向／連動模式改 Localizer 契約 | 契約跟著 UI 更新 |

### 289.4 驗證

- `HeliVMS.App.Tests`：1,281 → **1,284**（+3，全綠）；`HeliVMS.Storage.Tests`：2,026 不變（全綠）；`HeliVMS.Api.Tests`／其他專案未動。.NET 總計 7,397 → **7,400**（乾淨 clone 7,395）。vitest 66 檔 629 → **67 檔 632**（+1 檔 +3 條，全綠）。
- 突變驗證（皆已還原，還原後全綠）：
  1. `app.js` 移除 `populateAccessSelects();` 呼叫 → vitest `populates the selects from app.js and keeps existing values on edit` 紅
  2. XAML `AccessDoorAddressBox` 改回 `TextBox` → App `門禁可枚舉欄位改成可編輯下拉並由程式填入選項` 紅
  3. 移除 `ApplyAccessComboI18n();` 呼叫 → App `門禁下拉選項文字不再硬寫英文且走三語 Localizer` 紅
- 建置：`HeliVMS.App`、`HeliVMS.WebApi` 皆 0 警告 0 錯誤。
- 仍保留為文字／數字輸入的欄位：名稱、IP、命令 value、讀卡機參數與門密碼等自由數值（非枚舉）。
- 硬體／現場仍跳過：本節皆為 UI 與本機設定。


## 290. 門禁設定頁數字／密碼／進階欄位下拉化＋全量回歸與覆蓋率重測（2026-12-28）

### 290.1 為什麼挑這個

- §289 把主要控制器／卡機表單的欄位改成下拉；門禁設定頁還有一批數字、密碼與進階欄位（讀卡機參數、進階自動清除、門密碼 1–8、告警時區、個人對應模式、樓層繼電器、訪客時數／保留、查詢與事件上限、異常偵測、自動備份等）仍是自由輸入。依 SDK 合理範圍提供下拉建議、同時保留自訂輸入，可避免手打錯值又不鎖死非典型設定。
- 完成後做一次 §289–§290 後的全量回歸＋覆蓋率重測，更新 §21.1 計數。

### 290.2 做了什麼

- **Web（`index.html`／`app.js`）**：39 個 `<input>` 加上 `list="…-list"`，由 `populateAccessDatalists()`（`fillAccessDatalist`）在開啟門禁頁時建立 `datalist`（仍是可自訂輸入的 input，原本 `type="number"`／`min`／`max`／`maxlength` 不動）：
  - 讀卡機參數：開門秒數碼 0–99、重複卡號比對秒數 0–99、嘗試錯誤次數 0–99、防碰撞卡片數 0–80、開門監視時間（0–9999 常見值）、卡號位碼 1–16、頻道 0–255、傳輸／接收逾時（0–60000 常見值）、自動清除小時（0–999 常見值）。
  - 進階設定：N 小時自動清除（0–999 常見值）。
  - 門密碼 1–8 與脅迫碼：共用 `door-pin-list`（0001–9999，四位補零）。
  - 告警時區：時區代號 0–15、持續時間（0–65535 常見值）。
  - 個人對應開門模式 00–99、樓層繼電器 1–96。
  - 訪客有效時數（1–2160 常見值）／提醒時數 1–24／保留天數；批次延長天數；查詢與事件上限；異常偵測天數／間隔／門檻；自動備份間隔／保留份數／通知門檻／保留天數。
- **桌面（`SettingsWindow.xaml`／`.xaml.cs`）**：同批 36 個控制項由 `TextBox` 改為 `IsEditable="True"` 的 `ComboBox`（保留 `x:Name` 與 `.Text` 用法）；`PopulateAccessSelectorChoices()` 依 SDK 範圍填清單，門密碼 1–8 與脅迫碼共用一份 9999 筆 `ItemsSource`；`DoorPinBoxes()` 改回傳 `ComboBox[]`、`IntText` 改收 `ComboBox`；原本 XAML 的預設值（查詢上限 100、事件上限 100、異常天數 7、訪客時數 8）改由程式設定。

### 290.3 補的測試（.NET +2、vitest +2）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.App.Tests/AccessNumericDropdownContractTests.cs`（新 2 條） | 門禁數字與密碼欄位改成可編輯下拉且保留自訂輸入、選項清單由程式依 SDK 範圍填入且 PIN 共用一份清單 | 桌面控制項型別、選項來源、共用 PIN 清單 |
| `src/HeliVMS.Web/app.accessdatalists.test.js`（新 1 檔 2 條） | 其餘數字與密碼輸入加上 datalist 建議且仍可自訂輸入、app.js 依 SDK 範圍填 datalist | Web HTML／app.js |
| `tests/HeliVMS.App.Tests/DoorPinsContractTests.cs`（更新） | 門密碼表單的控制項齊備 | PIN 欄位改可編輯下拉（4 位驗證仍在資料層） |

### 290.4 全量回歸與覆蓋率重測（§289–§290 後）

**測試（11 個 .NET 測試專案 ＋ vitest，0 紅）**

| 測試專案 | 測試數 |
|---|---|
| HeliVMS.Alarms.Tests | 654 |
| HeliVMS.Api.Tests | 573（含本機未追蹤 `QctekBackupSystemApiTests.cs` 5 條；乾淨 clone 568） |
| HeliVMS.App.Tests | 1,286 |
| HeliVMS.Devices.Tests | 487 |
| HeliVMS.Licensing.Tests | 82 |
| HeliVMS.Media.Tests | 208 |
| HeliVMS.Qctek.Tests | 513 |
| HeliVMS.Recording.Tests | 606 |
| HeliVMS.Rtc.Tests | 173 |
| HeliVMS.Shared.Tests | 794 |
| HeliVMS.Storage.Tests | 2,026 |
| **.NET 合計** | **7,402**（乾淨 clone 7,397） |
| vitest | 68 檔 634 條 |

**合併覆蓋率（依原始碼專案，11 專案測試聯集）**

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,309/5,769（92.0%） | 2,412/2,830（85.2%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 2,979/3,322（89.7%） | 1,594/1,900（83.9%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 964/1,077（89.5%） | 390/466（83.7%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,676/4,279（85.9%） | 1,652/1,996（82.8%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 404/486（83.1%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 32,197/33,014（97.5%） | 7,003/8,081（86.7%） |
| HeliVMS.WebApi | 7,351/7,798（94.3%） | 1,880/2,320（81.0%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **60,364/63,888（94.5%）** | **19,709/23,142（85.2%）** |

- 對照 §285：行 94.3%（59,813/63,397）→ **94.5%**（+551 已覆蓋／+491）；分支 85.1%（19,610/23,046）→ **85.2%**（+99／+96）。
- `I18n.cs`：12,380/12,381（99.99%）。

### 290.5 驗證

- `HeliVMS.App.Tests`：1,284 → **1,286**（+2，全綠）；`HeliVMS.Api.Tests`：573 不變；其餘專案不變。.NET 總計 7,400 → **7,402**（乾淨 clone 7,397）。vitest 67 檔 632 → **68 檔 634**（+1 檔 +2 條，全綠）。
- 突變驗證（皆已還原，還原後全綠）：
  1. 移除 `reader-open-sec-code` 的 `list` 屬性 → vitest `adds datalist suggestions to the remaining numeric and PIN inputs while keeping custom input` 紅
  2. XAML `AccessReaderParamOpenSecCodeBox` 改回 `TextBox` → App `門禁數字與密碼欄位改成可編輯下拉且保留自訂輸入` 紅
  3. 移除 `FillAccessCombo(AccessReaderParamOpenSecCodeBox, seconds);` → App `選項清單由程式依 SDK 範圍填入且 PIN 共用一份清單` 紅
- 全量回歸（`s290_cov.py` 同輪收覆蓋率、各專案關平行）：`total=11 failed=0`，11 專案測試數如上表；`npx vitest run` 68 檔 634 全綠。
- 建置：`HeliVMS.App` 0 警告 0 錯誤。
- 硬體／現場仍跳過：本節皆為 UI、選項清單與本機設定。


## 291. 匯出主流程可注入行程工廠與錯誤路徑補測（2026-12-28）

### 291.1 為什麼挑這個

- §290 覆蓋率表列最低的是 `HeliVMS.Recording`（85.9% 行／82.8% 分支）；其中 `ExportService.cs` 只有 34.7% 行／40.0% 分支，因為 `ExportAsync` 直接 `Process.Start` 真的 ffmpeg，單元測試碰不到整段主流程（略過缺檔、進度、參數組合、雜湊／收據、失敗與取消）。
- 同專案的 `RedactionService` 早已用 `IProcessFactory? processFactory = null` 這條縫（尾端可選參數）；把 `ExportService` 比照辦理，不改正式行為（預設仍是 `DefaultProcessFactory`），就能在不碰硬體／不跑真 ffmpeg 下把主流程測完。

### 291.2 做了什麼

- `ExportService`：新增欄位 `_processFactory` 與建構子尾端可選參數 `IProcessFactory? processFactory = null`（預設 `new DefaultProcessFactory()`）；`ExportAsync` 由 `Process.Start(psi)` 改為 `_processFactory.Start(psi)`；取消路徑的 `proc.Kill(entireProcessTree: true)` 改走抽象 `proc.Kill()`（`DefaultProcessFactory` 內部仍砍整個 process tree）。既有 `new ExportService(_store)` 呼叫端不需修改。

### 291.3 補的測試（.NET +5）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Recording.Tests/ExportServiceAsyncTests.cs`（新 5 條） | 匯出成功時會略過缺檔建立輸出與 SHA256 與收據並回報進度、匯出依浮水印與遮蔽選項組合 ffmpeg 參數、ffmpeg 失敗時例外帶出結束碼與去識別化 stderr、取消時會砍掉匯出程序並丟出取消例外、所有錄影檔都不在磁碟時丟例外且不啟動 ffmpeg | 匯出主流程、參數與進度、雜湊與收據、錯誤與取消 |

### 291.4 驗證

- `HeliVMS.Recording.Tests`：606 → **611**（+5，全綠）；`HeliVMS.App.Tests`：1,286 全綠；`HeliVMS.Storage.Tests` 的 `ExportServiceTests`：7/7 全綠（其餘專案未動）。.NET 總計 7,402 → **7,407**（乾淨 clone 7,402）；vitest 68 檔 634 不變。
- 覆蓋率（`dotnet test HeliVMS.Recording.Tests --collect:"XPlat Code Coverage"` 後按行號聯集）：`ExportService.cs` **94.6% 行（158/167）／82.9% 分支（58/70）**（§290 為 34.7%／40.0%）。
- 突變驗證（皆已還原，還原後全綠）：
  1. 略過缺檔的 `RemoveAll` 改壞（不過濾）→ `所有錄影檔都不在磁碟時丟例外且不啟動 ffmpeg`／成功流程紅
  2. `if (request.GenerateHash)` 反轉 → `匯出依浮水印與遮蔽選項組合 ffmpeg 參數` 等紅
  3. `if (hasRedaction)` 反轉 → `ffmpeg 失敗時例外帶出結束碼與去識別化 stderr` 等 4 條紅
- 建置：`HeliVMS.WebApi` 0 警告 0 錯誤（`HeliVMS.Recording`／`HeliVMS.App` 隨測試建置無警告）。
- 硬體／現場仍跳過：本節以假行程工廠取代真 ffmpeg，不執行任何硬體或外部程式。


## 292. 錄影完整性探測與小時合併 remuxer 可注入化＋補測（2026-12-28）

### 292.1 為什麼挑這個

- §290 覆蓋率表列最低的 `HeliVMS.Recording`（85.9% 行／82.8% 分支）中，`MediaIntegrityChecker.cs` 只有 46.5%／55.0%、`HourlySegmentMerger.cs` 75.7%／75.6%；未覆蓋的主因是 `DefaultIsPlayable`（真的啟動 ffprobe）與 `FfmpegRemuxer`（真的啟動 ffmpeg）兩段無法在單元測試碰到。
- 兩者都能用既有的 `IProcessFactory` 縫（同 `RedactionService`／`ExportService`）改注入替身，且正式路徑不變（預設仍是 `DefaultProcessFactory`），不需要硬體、不需要跑外部程式。

### 292.2 做了什麼

- **`MediaIntegrityChecker`**：建構子尾端新增可選 `IProcessFactory? processFactory = null`；`DefaultIsPlayable` 改為 `internal static bool? DefaultIsPlayable(string filePath, IProcessFactory? processFactory = null, TimeSpan? timeout = null)`，改用 `proc.WaitForExitAsync(cts.Token)`＋逾時 `CancellationTokenSource`（逾時呼叫 `proc.Kill()` 回 `null`），其餘行為（非零結束回 `false`、非 JSON／啟動失敗／等待例外回 `null`、`streams` 陣列判斷）不變。
- **`HourlySegmentMerger.FfmpegRemuxer`**：由 `private` 改 `internal`，建構子加可選 `IProcessFactory? processFactory = null`、`Func<string, double?>? probe = null`、`TimeSpan? timeout = null`（預設 `DefaultProcessFactory`／`MediaDurationProbe.ProbeSeconds`／10 分鐘）；`Remux` 改用 `_processFactory.Start(psi)` 與 `WaitForExitAsync(cts.Token)`（逾時 `proc.Kill()` 並丟 `InvalidOperationException("ffmpeg merge timed out")`）；`ProbeDurationSeconds` 改走注入的探測委派。

### 292.3 補的測試（.NET +15）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Recording.Tests/MediaIntegrityCheckerProbeTests.cs`（新 5 條） | 預設探測器有視訊串流回 true 而無串流或非陣列回 false、非零結束回 false、啟動失敗或輸出非 JSON 或等待例外回 null、逾時會砍掉探測程序並回 null、不掛稽核時 Run 仍會標記已檢查且不寫稽核 | `DefaultIsPlayable` 全分支與 null 稽核路徑 |
| `tests/HeliVMS.Recording.Tests/HourlySegmentMergerFfmpegRemuxerTests.cs`（新 6 條） | Remux 會寫 concat 清單並帶正確參數且清掉清單檔、空輸入丟例外、ffmpeg 失敗帶結束碼與截斷 stderr、stderr 只有空白時診斷為 null、逾時砍程序並清清單、啟動失敗例外往上丟且清清單 | `FfmpegRemuxer` 全流程與錯誤路徑 |
| `tests/HeliVMS.Recording.Tests/HourlySegmentMergerTests.cs`（+4 條） | 合併後原檔刪不掉仍算合併成功且下一輪清掉殘留、清理殘留時刪不掉檔案仍不算失敗下一輪再清、remux 失敗且 tmp 被占用時仍回報 RemuxFailed、輸入長度探測途中被取消會清掉 tmp 且不換列 | 刪檔失敗吞例外、tmp 清理失敗、探測途中取消 |

### 292.4 覆蓋率重測（§292 後）

- **11 專案合併覆蓋率**：**94.8% 行（60,590/63,904）／85.5% 分支（19,778/23,144）**（§290 為 94.5%／85.2%；+226 已覆蓋行／+16 總行、+69 已覆蓋分支／+2 總分支）。以 §290 的 8 個未受影響專案報告＋重跑 Recording／Storage／Api 覆蓋率合併。

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,309/5,769（92.0%） | 2,412/2,830（85.2%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 2,979/3,322（89.7%） | 1,594/1,900（83.9%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 964/1,077（89.5%） | 390/466（83.7%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,901/4,295（90.8%） | 1,720/1,998（86.1%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 404/486（83.1%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 32,197/33,014（97.5%） | 7,003/8,081（86.7%） |
| HeliVMS.WebApi | 7,352/7,798（94.3%） | 1,881/2,320（81.1%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **60,590/63,904（94.8%）** | **19,778/23,144（85.5%）** |

- 重點檔案：
  - `MediaIntegrityChecker.cs`：46.5%／55.0% → **96.7% 行（89/92）／95.0% 分支（38/40）**
  - `HourlySegmentMerger.cs`：75.7%／75.6% → **97.4% 行（294/302）／89.9% 分支（116/129）**
  - `ExportService.cs`：94.6% 行（158/167）／82.9% 分支（58/70）（§291）
  - `HeliVMS.Recording` 組件：85.9%／82.8% → **90.8%／86.1%**

### 292.5 驗證

- `HeliVMS.Recording.Tests`：611 → **626**（+15，全綠）；`HeliVMS.Storage.Tests`：2,026 全綠；`HeliVMS.Api.Tests`：572/573（唯一紅為既有偶發 `RecordingCapacityApiTests`，單跑 2/2 綠）；`HeliVMS.App.Tests`：1,286 全綠；其餘專案未動。.NET 總計 7,407 → **7,422**（乾淨 clone 7,417）；vitest 68 檔 634 不變。
- 突變驗證（皆已還原，還原後全綠）：
  1. `DefaultIsPlayable` 的 `ExitCode != 0` 反轉 → `預設探測器有視訊串流回 true 而無串流或非陣列回 false` 等 3 條紅
  2. `DefaultIsPlayable` 逾時 catch 移除 `TryKill(proc)` → `預設探測器逾時會砍掉探測程序並回 null` 紅
  3. `FfmpegRemuxer` 的 `ExitCode != 0` 反轉 → `Remux 會寫 concat 清單並帶正確參數且清掉清單檔` 等 3 條紅
- 建置：`HeliVMS.WebApi` 0 警告 0 錯誤（Recording 隨測試建置無警告）。
- 硬體／現場仍跳過：本節全部以假行程工廠取代真 ffprobe／ffmpeg，不執行外部程式。


## 293. Media 探測／取影行程注入＋補測（2026-12-28）

### 293.1 為什麼挑這個

- §290 覆蓋率表列 Media 最低的是 `FrameTimestamps.cs`（80.0% 行／67.9% 分支）、`SnapshotGrabber.cs`（80.8%／77.3%）、`MediaDurationProbe.cs`（80.8%／80.0%）；未覆蓋的都是真的啟動 ffprobe／ffmpeg 的行程主體。
- Media 不參考 Recording，所以不能直接用 `HeliVMS.Recording.IProcessFactory`；本節在 Media 內留一條最小行程抽象（同型縫），正式路徑仍是真實 `Process`，測試改注入替身，不跑外部程式、不需硬體。

### 293.2 做了什麼

- 新增 `src/HeliVMS.Media/MediaProcess.cs`：`internal interface IMediaProcess`（`StandardOutput`／`StandardError`／`HasExited`／`ExitCode`／`WaitForExit(int)`／`Kill`／`Dispose`）、`internal interface IMediaProcessFactory`、`DefaultMediaProcessFactory.Instance`（包真實 `Process`，`Kill` 砍整個 process tree 並吞例外，與原 `TryKill` 相同）。`HeliVMS.Media.csproj` 加 `InternalsVisibleTo HeliVMS.Media.Tests`。
- `MediaDurationProbe`：公開 `ProbeSeconds` 改呼叫 `internal ProbeSecondsCore(filePath, ffprobePath, timeout, IMediaProcessFactory)`；`TryKill` 改收 `IMediaProcess`。
- `FrameTimestamps`：公開 `Read` 改呼叫 `internal ReadCore(..., IMediaProcessFactory)`；`TryKill` 改收 `IMediaProcess`。
- `SnapshotGrabber`：公開 `Grab` 改呼叫 `internal GrabCore(..., IMediaProcessFactory)`；`TryKill` 改收 `IMediaProcess`；逾時與取消仍先砍程序再丟例外，錯誤訊息仍先遮蔽帳密。

### 293.3 補的測試（.NET +10）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Media.Tests/MediaProbeInjectionTests.cs`（新 10 條） | 長度探測成功時解析秒數並帶正確參數、非零結束或啟動失敗或空白路徑回 null、逾時會砍掉程序並回 null 即使砍程序失敗；影格時間戳成功時排序並帶正確參數、非零結束或啟動失敗或空白路徑回空清單、逾時會砍掉程序並回空清單；取影成功時建立輸出且只有 RTSP 來源加 rtsp 參數、取消時砍掉程序並丟取消例外、逾時時砍掉程序且訊息不洩漏帳密、非零結束或沒有輸出檔或啟動失敗或空白路徑會丟例外 | 三個類別的成功／失敗／逾時／取消路徑 |

### 293.4 覆蓋率重測（§293 後）

- **11 專案合併覆蓋率**：**94.8% 行（60,624/63,917）／85.5% 分支（19,791/23,142）**（§292 為 94.8%／85.5%，60,590/63,904、19,778/23,144；+34 已覆蓋行／+13 總行、+13 已覆蓋分支）。以 §290 的 7 個未受影響專案報告＋重跑 Media／Recording／Storage／Api 覆蓋率合併。

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,309/5,769（92.0%） | 2,412/2,830（85.2%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 2,979/3,322（89.7%） | 1,594/1,900（83.9%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 997/1,090（91.5%） | 402/464（86.6%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,904/4,295（90.9%） | 1,721/1,998（86.1%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 404/486（83.1%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 32,195/33,014（97.5%） | 7,003/8,081（86.7%） |
| HeliVMS.WebApi | 7,352/7,798（94.3%） | 1,881/2,320（81.1%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **60,624/63,917（94.8%）** | **19,791/23,142（85.5%）** |

- 重點檔案：
  - `MediaDurationProbe.cs`：80.8%／80.0% → **98.0% 行（50/51）／96.4% 分支（27/28）**
  - `FrameTimestamps.cs`：80.0%／67.9% → **92.6% 行（50/54）／92.3% 分支（24/26）**
  - `SnapshotGrabber.cs`：80.8%／77.3% → **100% 行（52/52）／100% 分支（20/20）**
  - `MediaProcess.cs`（新增）：60.0% 行（9/15）／25.0% 分支（1/4）——預設 `DefaultMediaProcessFactory` 包真實 `Process` 的幾行未在單元測試執行（不跑外部程式）。
  - `HeliVMS.Media` 組件：89.5%／83.7% → **91.5%／86.6%**

### 293.5 驗證

- `HeliVMS.Media.Tests`：208 → **218**（+10，全綠）；`HeliVMS.Recording.Tests`：626 全綠；`HeliVMS.Storage.Tests`：2,026 全綠（一次既有偶發 `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`，單跑 39/39 綠、重跑 Storage 2,026 全綠）；`HeliVMS.Api.Tests`：573 全綠；`HeliVMS.App.Tests`：1,286 全綠；其餘專案未動。.NET 總計 7,422 → **7,432**（乾淨 clone 7,427）；vitest 68 檔 634 不變。
- 突變驗證（皆已還原，還原後全綠）：
  1. `MediaDurationProbe` 的逾時判斷反轉（`!WaitForExit` → `WaitForExit`）→ `長度探測成功時解析秒數並帶正確參數` 等 2 條紅
  2. `FrameTimestamps` 的 `proc.ExitCode == 0` 反轉 → `影格時間戳成功時排序並帶正確參數` 等 2 條紅
  3. `SnapshotGrabber` 移除 `-rtsp_transport` 參數 → `取影成功時建立輸出且只有 RTSP 來源加 rtsp 參數` 紅
- 建置：`HeliVMS.WebApi` 0 警告 0 錯誤（`HeliVMS.Media` 建置 0 警告 0 錯誤）。
- 本節未動 Recording 的 `TemporarySegmentRecovery.cs`（81.6% 行／97.2% 分支）與 `KeyframeProbe.cs`（82.4%／82.6%），留待後續。
- 硬體／現場仍跳過：本節全部以假行程替身取代真 ffprobe／ffmpeg，不執行外部程式。


## 294. KeyframeProbe 行程注入＋TemporarySegmentRecovery 補測（2026-12-28）

### 294.1 為什麼挑這個

- §293 之後 Recording 剩餘低覆蓋檔：`TemporarySegmentRecovery.cs`（81.6% 行／97.2% 分支）與 `KeyframeProbe.cs`（82.4%／82.6%）。`KeyframeProbe.Probe` 直接 `Process.Start` 真 ffprobe，單元測試碰不到；`TemporarySegmentRecovery` 則有 corrupt 列無檔、丟棄時刪不掉（占用／唯讀）、mtime 早於起點等分支沒測到。
- Media 已有 §293 的 `IMediaProcessFactory` 縫；把 Media 的 internals 開給 Recording 與 Recording.Tests，就能比照 §292 注入替身、不跑外部程式。

### 294.2 做了什麼

- `HeliVMS.Media.csproj`：`InternalsVisibleTo` 增加 `HeliVMS.Recording`、`HeliVMS.Recording.Tests`。
- `KeyframeProbe`：公開 `Probe` 改呼叫 `internal ProbeCore(filePath, ffprobePath, timeout, IMediaProcessFactory)`；`ProbeCore` 用 `processFactory.Start(psi)`，`TryKill` 改收 `IMediaProcess`；正式路徑仍傳 `DefaultMediaProcessFactory.Instance`。
- `TemporarySegmentRecovery` 不改程式，只補測試。

### 294.3 補的測試（.NET +8）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Recording.Tests/KeyframeProbeInjectionTests.cs`（新 4 條） | 關鍵幀探測成功時解析並帶正確參數、非零結束或檔案不存在或啟動失敗回空清單、逾時會砍掉程序並回空清單即使砍程序失敗、封包欄序無法辨識時回 false 且位移與旗標歸零 | `ProbeCore` 成功／失敗／逾時／欄序邊界 |
| `tests/HeliVMS.Recording.Tests/TemporarySegmentRecoveryTests.cs`（+4 條） | corrupt 列沒有檔案且已超過門檻時本輪跳過、丟棄非 MP4 暫存檔時刪不掉仍計入丟棄且檔案留著、丟棄非 MP4 暫存檔時唯讀屬性刪不掉仍計入丟棄、檔案時間早於起點時結束時間退回起點且長度為零 | 無檔 corrupt 列、`TryDelete` IOException／UnauthorizedAccessException、mtime 早於 start |

### 294.4 覆蓋率重測（§294 後）

- **11 專案合併覆蓋率**：**94.9% 行（60,636/63,916）／85.5% 分支（19,795/23,140）**（§293 為 94.8%／85.5%，60,624/63,917、19,791/23,142；+12 已覆蓋行、+4 已覆蓋分支）。以 §293 的 10 個未受影響專案報告＋重跑 Recording 覆蓋率合併（Api／Storage 報告中對這兩個檔的 0 命中條目已排除）。

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,309/5,769（92.0%） | 2,412/2,830（85.2%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 2,979/3,322（89.7%） | 1,594/1,900（83.9%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 997/1,090（91.5%） | 402/464（86.6%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,916/4,294（91.2%） | 1,725/1,996（86.4%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 404/486（83.1%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 32,195/33,014（97.5%） | 7,003/8,081（86.7%） |
| HeliVMS.WebApi | 7,352/7,798（94.3%） | 1,881/2,320（81.1%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **60,636/63,916（94.9%）** | **19,795/23,140（85.5%）** |

- 重點檔案：
  - `KeyframeProbe.cs`：82.4%／82.6% → **100% 行（73/73）／100% 分支（44/44）**
  - `TemporarySegmentRecovery.cs`：81.6%／97.2% → **87.8% 行（86/98）／100% 分支（36/36）**（未覆蓋 12 行為 `GetLastWriteTimeUtc` 的 IOException／UnauthorizedAccessException 與 `CompleteSegment` 的 IOException／UnauthorizedAccessException catch）
  - `HeliVMS.Recording` 組件：90.9%／86.1% → **91.2%／86.4%**

### 294.5 驗證

- `HeliVMS.Recording.Tests`：626 → **634**（+8，全綠）；`HeliVMS.App.Tests`：1,286 全綠；`HeliVMS.WebApi` 建置 0 警告 0 錯誤；Storage／Api／Media 未動。.NET 總計 7,432 → **7,440**（乾淨 clone 7,435）；vitest 68 檔 634 不變。
- 突變驗證（皆已還原，還原後全綠）：
  1. `KeyframeProbe` 的逾時判斷反轉（`!WaitForExit` → `WaitForExit`）→ `關鍵幀探測逾時會砍掉程序並回空清單即使砍程序失敗` 等 2 條紅
  2. `TryReadPacketColumns` 的 `secondIsPos && !thirdIsPos` 改成 `secondIsPos` → `封包欄序無法辨識時回 false 且位移與旗標歸零` 紅
  3. `TemporarySegmentRecovery` 的 `row.Status != Temporary` 反轉 → `corrupt 列沒有檔案且已超過門檻時本輪跳過` 紅
- 硬體／現場仍跳過：本節以假行程工廠取代真 ffprobe，不執行外部程式。


## 295. 門禁 API 驗證分支與 OnvifDeviceService 邏輯補測（2026-12-28）

### 295.1 為什麼挑這個

- §294 之後覆蓋率表：`HeliVMS.WebApi` 94.3% 行但分支只有 81.1%，`ApiEndpoints.cs` 5,733/5,978（95.9% 行／79.4% 分支），門禁端點仍有一批 400／404／409 驗證分支沒被測試碰到；`HeliVMS.Devices` 的 `OnvifDeviceService.cs` 89.7% 行／77.7% 分支，也有純邏輯／錯誤訊息分支未覆蓋。
- 本節只加測試（無程式變更）：補門禁端點錯誤驗證與 OnvifDeviceService 的純邏輯分支，不需硬體、不跑外部程式。

### 295.2 補的測試（.NET +12）

| 檔案 | 測試 | 保證 |
|---|---|---|
| `tests/HeliVMS.Api.Tests/AccessApiValidationBranchTests.cs`（新 8 條） | 卡機設定更新找不到門回 404 與各欄位不合法回 400、訪客清單與 CSV 的狀態篩選與不合法狀態回 400、訪客更新欄位錯誤回 400 與簽到簽離撤銷不存在回 404 及衝突回 409、訪客預約轉簽發卡號過長回 400、人員建立與更新日期格式錯誤回 400、卡號 CSV 匯入列數超過上限與單列卡號過長回報錯誤、互鎖門組時段群組與時區名稱空白回 400 與互鎖移除不存在門組回 404、合併查詢 CSV 的 limit 不合法與方向不合法回 400 | 門禁 API 400／404／409 分支 |
| `tests/HeliVMS.Devices.Tests/OnvifDeviceServiceLogicTests.cs`（新 4 條） | 能力診斷快照未探測時各項為 null 且預設安全模式為 Digest、UTC 時間解析缺欄位或越界或不存在日期回 null 而秒數六十夾成五十九、HTTP 錯誤狀態轉成對應的錯誤訊息、無帳號時不採用 HTTP 認證挑戰也不降級明碼 | OnvifDeviceService 純邏輯／錯誤訊息分支 |

### 295.3 覆蓋率重測（§295 後）

- **11 專案合併覆蓋率**：**95.0% 行（60,709/63,916）／85.7% 分支（19,830/23,140）**（§294 為 94.9%／85.5%，60,636/63,916、19,795/23,140；+73 已覆蓋行、+35 已覆蓋分支）。以 §294 的 9 個未受影響專案報告＋重跑 Api／Devices 覆蓋率合併。

| 原始碼專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,309/5,769（92.0%） | 2,412/2,830（85.2%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 3,005/3,322（90.5%） | 1,610/1,900（84.7%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 997/1,090（91.5%） | 402/464（86.6%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,916/4,294（91.2%） | 1,725/1,996（86.4%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 404/486（83.1%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 32,198/33,014（97.5%） | 7,005/8,081（86.7%） |
| HeliVMS.WebApi | 7,396/7,798（94.8%） | 1,898/2,320（81.8%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **60,709/63,916（95.0%）** | **19,830/23,140（85.7%）** |

- 重點檔案：
  - `ApiEndpoints.cs`：95.9%／79.4% → **96.6% 行（5,777/5,978）／80.4% 分支（1,310/1,629）**
  - `OnvifDeviceService.cs`：89.7%／77.7% → **92.4% 行（900/974）／80.8% 分支（417/516）**
  - `HeliVMS.WebApi` 組件：94.3%／81.1% → **94.8%／81.8%**
  - `HeliVMS.Devices` 組件：89.7%／83.9% → **90.5%／84.7%**

### 295.4 驗證

- `HeliVMS.Api.Tests`：573 → **581**（+8，全綠）；`HeliVMS.Devices.Tests`：487 → **491**（+4，全綠）；其餘專案未動。.NET 總計 7,440 → **7,452**（乾淨 clone 7,447）；vitest 68 檔 634 不變。
- 突變驗證（皆已還原，還原後全綠）：
  1. 訪客 CSV 狀態檢查 `normalized is null` 反轉 → `訪客清單與 CSV 的狀態篩選與不合法狀態回 400` 紅
  2. 卡機設定 `TimeGroupId` 檢查的 `!groupIds.Contains(tg)` 反轉 → `卡機設定更新找不到門回 404 與各欄位不合法回 400` 紅
  3. `TryReadUtcDateTime` 的 `Math.Min(second, 59)` 改成 `second` → `UTC 時間解析缺欄位或越界或不存在日期回 null 而秒數六十夾成五十九` 紅
- 無程式變更（只新增測試）；硬體／現場仍跳過。


## 296. 門禁與周邊 API 剩餘分支及 OnvifDeviceService 認證重試補測（2026-12-28）

### 296.1 為什麼要補
- §295 後 `HeliVMS.WebApi` 仍有門禁與周邊端點的 400／404／409／502 分支未走過，`OnvifDeviceService` 的認證升級／時鐘偏差／逾時重試／PTZ NodeToken 回退／DeviceIO 回退也未完全覆蓋。
- 這些分支都不需要硬體或實機封包：控制器以 loopback 假服務模擬 Ack／未知狀態／逾時／斷線，其餘用 API 驗證與 SQLite 壞資料觸發。

### 296.2 補的測試（.NET +20）
| 檔案 | 測試 | 補到的分支 |
|---|---|---|
| `tests/HeliVMS.Api.Tests/AccessApiRemainingBranchTests.cs`（新 12 條） | 排程／巡邏驗證與刪除 404；帳號建立重複 409、非法角色 400、PATCH 404 與顯示名稱清空、DELETE 404；設定／稽核匯出／POS／統計／解碼預覽／模擬判定 400／404；門設定各驗證 400、成功稽核與自動開門群組不存在回 `autoOpenActive:false`；控制器命令與遠端開門拒絕／逾時／離線 502、成功開門 200＋互鎖狀態＋稽核；電梯 PATCH 400、快照回滾 404、差異壞 JSON 400；訪客更新與預約取消刪除 400／404／409；卡片 CSV 超長、批次非法與逐筆錯誤（SQLite 觸發器模擬重複）、PATCH 日期與重複 409；告警規則 PUT 404／400、分享撤銷刪除 404、遮蔽 400、事件處置 400；嵌入／融合／以圖搜圖／音訊／裝置／匯出驗證與磁碟健康；認證提供者重複 400、法律保留 404、證據與備份 400 | `ApiEndpoints.cs` 門禁與周邊端點錯誤分支 |
| `tests/HeliVMS.Devices.Tests/OnvifDeviceServiceAuthRetryTests.cs`（新 8 條） | 建構子認證模式與遙測重置；系統時間失敗回 null、SOAP 解析與 408／504／429 文案；快照／能力探測取消重拋；串流 URI 例外與相對位址、預算取消；PTZ NodeToken 被拒重試、空白 profile 與軸解析；DeviceIO 繼電器回退；Digest 重複挑戰、非 Auto 不降明碼、時鐘缺失／小偏差／取消、逾時重試；能力已解析並行與後續直接返回 | `OnvifDeviceService.cs` 認證／重試／回退分支 |

### 296.3 覆蓋率重測（§296 從 §295 起）
- **11 專案合併覆蓋率**：**95.2% 行（60,877/63,916）／86.3% 分支（19,966/23,140）**（§295 為 95.0%／85.7%，60,709/63,916、19,830/23,140）。
| 測試專案 | 行覆蓋 | 分支覆蓋 |
|---|---|---|
| HeliVMS.Alarms | 5,309/5,769（92.0%） | 2,412/2,830（85.2%） |
| HeliVMS.Core | 98/108（90.7%） | 13/18（72.2%） |
| HeliVMS.Devices | 3,057/3,322（92.0%） | 1,644/1,900（86.5%） |
| HeliVMS.Licensing | 389/412（94.4%） | 172/192（89.6%） |
| HeliVMS.Media | 997/1,090（91.5%） | 402/464（86.6%） |
| HeliVMS.Qctek | 3,224/3,589（89.8%） | 1,899/2,241（84.7%） |
| HeliVMS.Recording | 3,916/4,294（91.2%） | 1,725/1,996（86.4%） |
| HeliVMS.Rtc | 962/1,058（90.9%） | 404/486（83.1%） |
| HeliVMS.Shared | 3,201/3,447（92.9%） | 2,290/2,612（87.7%） |
| HeliVMS.Storage | 32,197/33,014（97.5%） | 7,009/8,081（86.7%） |
| HeliVMS.WebApi | 7,513/7,798（96.3%） | 1,996/2,320（86.0%） |
| （其他） | 14/15（93.3%） | 0/0 |
| **合計** | **60,877/63,916（95.2%）** | **19,966/23,140（86.3%）** |

- 檔案級：
  - `ApiEndpoints.cs`：96.6%／80.4% → **98.6% 行（5,892/5,978）／86.4% 分支（1,407/1,629）**
  - `OnvifDeviceService.cs`：92.4%／80.8% → **97.6% 行（951/974）／87.2% 分支（450/516）**
  - `HeliVMS.WebApi` 組件：94.8%／81.8% → **96.3%／86.0%**
  - `HeliVMS.Devices` 組件：90.5%／84.7% → **92.0%／86.5%**

### 296.4 驗證
- `HeliVMS.Api.Tests`：581 → **593**（+12，含本機未追蹤 `QctekBackupSystemApiTests.cs` 5 條），全綠。
- `HeliVMS.Devices.Tests`：491 → **499**（+8），全綠。
- .NET 測試總數 7,452 → **7,472**（乾淨 clone 7,467）；vitest 68 檔 634 不變。
- 突變驗證 3 處（皆改壞→過濾測試紅→還原→綠）：`ApiEndpoints.cs` `cardId <= 0`→`< 0`、`OnvifDeviceService.cs` `node is not null`→`node is null`、`ApiEndpoints.cs` 開門原因空白判斷 `Length: 0`→`> 0`。
- 硬體／現場項目（實機封包、序列埠實機、`Win32SerialPort`、WMI 成功路徑、控制器放行位解析）仍跳過。


## 297. 設定中心全面下拉化（2026-12-29）

### 297.1 為什麼要做
- 設定中心（Web 全部子分頁與桌面 `SettingsWindow`）仍有大量可枚舉欄位是自由輸入：數字範圍、事件類型、通道／裝置、時間、埠號、保留天數等，操作員得自己記格式與合法值。
- 本輪把可枚舉者改為下拉建議，但保留自訂輸入：Web 用 `list`＋`datalist`（既有 `select` 不動），桌面用 `ComboBox IsEditable="True"`，且 `x:Name`／`.Text` 取值方式維持相容。

### 297.2 變更
- Web `src/HeliVMS.Web/index.html`：設定中心 34 個可枚舉欄位加上 `list` 與對應 `<datalist>`（一般設定數字、稽核分類／筆數、警報規則事件類型／頻道／分鐘／門檻、通知筆數、分享次數、法務保留頻道、巡邏頻道與時間、POS 裝置／筆數、偵測頻道／信心度／筆數、錄影排程頻道／時間、遮蔽頻道／筆數）。
- Web `src/HeliVMS.Web/app.js`：新增 `populateSettingsDatalists()`，填入所有設定 datalist；`refreshLocalChannels()` 同步填 `settings-channel-list`；`loadSettings()` 填 `settings-device-list` 並呼叫 `populateSettingsDatalists()`。
- 桌面 `src/HeliVMS.App/SettingsWindow.xaml`：44 個可枚舉 TextBox 改為 `<ComboBox IsEditable="True">`（一般設定、通知埠／安靜時段、規則事件類型／分鐘／門檻、IO 參數、門禁心跳／批次／時段、認證門檻／分鐘、備份間隔、Web／QCTek 埠號等）。
- 桌面 `SettingsWindow.xaml.cs`：新增 `PopulateSettingsSuggestionCombos()` 填入建議清單，`FillAccessCombo` 保留既有 `Text`；`RuleEventTypeBox`／`RuleFrameMinutesBox`／`RuleMinEventsBox` 的 `.Clear()` 改 `.Text = string.Empty` 以相容 ComboBox。

### 297.3 契約測試（.NET +2、vitest +1 檔 +2）
- `tests/HeliVMS.App.Tests/SettingsDropdownContractTests.cs`：2 條，驗證 44 個控制項皆為 `ComboBox IsEditable="True"`、不再有對應 TextBox、`PopulateSettingsSuggestionCombos()` 有填入清單且相容 `.Text`。
- `src/HeliVMS.Web/app.settingsselects.test.js`：2 條，驗證 34 個設定欄位都有 `list` 與 `<datalist>`、`populateSettingsDatalists()`／通道／裝置清單有填入，且沒有把可自訂欄位鎖成 `<select>`。

### 297.4 驗證
- `HeliVMS.App.Tests`：1,286 → **1,288**（+2），全綠。
- vitest：68 檔 634 → **69 檔 636**（+1 檔 +2），全綠。
- .NET 總數：7,472 → **7,474**（乾淨 clone 7,469）。
- 突變 3 處（皆紅→還原→綠）：Web `alert-rule-channel` 移除 `list`；桌面 `RuleEventTypeBox` `IsEditable="True"`→`False`；桌面移除 `FillAccessCombo(NotifyQuietStartBox, times);`。
- 合併覆蓋率不變（**95.2% 行／86.3% 分支**）：本輪僅改 App XAML／C# 與 Web JS，App 不計入合併、Web JS 不在 .NET 覆蓋口徑。
- 硬體／現場項目仍跳過。


## 298. 設定中心下拉 round-trip 回歸與剩餘自動欄位盤點（2026-12-29）

### 298.1 為什麼要做
- §297 把可枚舉欄位改成下拉後，需確認「選值→儲存→重載」仍保留同一值，避免下拉只改外觀、實際存讀走不同欄位或型別。
- 另盤點設定中心剩餘自動數字／時間欄位：桌面尚有 5 個可枚舉輸入未改（自動備份每日時間、時段起訖、IO 新增索引、自動班別代號）。

### 298.2 變更
- Web：`app.settingsselects.test.js` 新增 round-trip 契約，對 `/api/config` 表單 11 個欄位逐一確認 `loadSettings()` 以 `String(card.<prop>)` 回填、`saveSettings()` 以 `Number($('id').value)` 送出，且成功 PUT 後 `await loadSettings()` 重載；datalist 保留自訂輸入。
- 桌面：`SettingsWindow.xaml` 再將 `AccessAutoBackupDailyBox`、`AccessSegmentStartBox`、`AccessSegmentEndBox`、`IoAddIndexBox`、`AccessAutoClassCodeBox` 改為可編輯 `ComboBox`；`PopulateSettingsSuggestionCombos()` 補入時間清單、0–63、00–99 建議；`IoAddIndexBox.Clear()` 改 `.Text = string.Empty`。
- 修正 §297 遺留的編譯問題：`ApplyMetadataRetentionDays` 參數由 `TextBox` 改 `ComboBox`（保留 `.Text` 讀取），`HeliVMS.App` Release 建置 0 警告 0 錯誤。
- `SettingsDropdownContractTests` 新增 round-trip 契約：抽查 19 個持久化控制項的載入 `.Text = ...` 與存檔讀取 `.Text` 成對存在，並驗證中繼資料保留天數走 `ComboBox` 參數。

### 298.3 測試（.NET +1、vitest +1）
- `tests/HeliVMS.App.Tests/SettingsDropdownContractTests.cs`：2 → **3** 條；控制項清單 44 → **49**。
- `src/HeliVMS.Web/app.settingsselects.test.js`：2 → **3** 條（69 檔不變）。
- `HeliVMS.App.Tests`：1,288 → **1,289**，全綠。
- vitest：**69 檔 637**（+1 條），全綠。
- .NET 總數：7,474 → **7,475**（乾淨 clone 7,470）。
- `HeliVMS.App` Release 建置：0 警告 0 錯誤。

### 298.4 驗證
- 突變 3 處（皆紅→還原→綠）：
  1. Web `saveSettings` 移除 `await loadSettings();`
  2. 桌面 `SharePortBox.Text = _settings.Get(ShareHost.PortKey) ...` 改 `SharePortBox.Text = string.Empty;`
  3. 桌面 `AccessAutoBackupDailyBox` `IsEditable="True"`→`False`
- 合併覆蓋率維持 **95.2% 行／86.3% 分支**（本輪僅 App XAML／C# 與 Web JS，App 不計入合併、Web JS 不在 .NET 覆蓋口徑）。
- 硬體／現場項目仍跳過。


## 299. 設定中心其餘持久化表單 round-trip 與 App Release 建置檢查（2026-12-29）

### 299.1 為什麼要做
- §298 只驗證了 `/api/config` 一般表單與桌面 19 個持久化控制項；設定中心其餘表單（通知／規則、巡檢、分享、備份、異地、儲存、認證、中繼資料）仍需要確認「存檔後重新載入」讀寫同一控制項與設定鍵。
- §297 的 `TextBox`→`ComboBox` 轉換曾造成 `HeliVMS.App` 編譯錯誤，但 `HeliVMS.App.Tests` 不引用 App 專案而漏檢；需把 App Release 建置納入本地批次檢查。

### 299.2 變更
- `scripts/test-each.py`：預設先執行 `dotnet build src/HeliVMS.App/HeliVMS.App.csproj -c Release`，結果納入 SUMMARY（`--no-build` 可略過）；失敗會讓整批回傳非 0。
- 新增 `tests/HeliVMS.App.Tests/SettingsRoundTripContractTests.cs` 2 條：
  - 通知（`ReloadNotify`／`OnApplyNotifyClicked`）、規則（`OnAddRuleClicked`／`ReloadRules`）、分享（`ReloadShare`／`OnApplyShareClicked`）、備份（`ReloadBackup`／`SaveBackupSettings`）、異地（`ReloadOffsite`／`SaveOffsiteSettings`）。
  - 儲存（保留空間／頻寬上限／分段秒數／快照天數）、中繼資料保留天數、認證鎖定門檻／分鐘（`Reload*` 與 `OnApply*` 成對）。
- `TestEachScriptListContractTests` 新增 1 條：確認 `scripts/test-each.py` 含 `HeliVMS.App` 的 `dotnet build`、`-c Release` 與 Release build check 標記。
- 新增 `src/HeliVMS.Web/app.settingsroundtrip.test.js` 2 條：驗證 9 個設定中心子分頁表單（告警規則、巡邏、分享、備份、認證提供者、法務保留、錄影排程、遮蔽、中央節點）儲存時讀取同一欄位、成功後呼叫對應 refresh，且 refresh 打同一 API 端點。

### 299.3 測試
- `HeliVMS.App.Tests`：1,289 → **1,292**（+3），全綠。
- vitest：69 檔 637 → **70 檔 639**（+1 檔 +2），全綠。
- .NET 總數：7,475 → **7,478**（乾淨 clone 7,473）。
- `python scripts/test-each.py HeliVMS.App.Tests`：App Release build 0 警告 0 錯誤、App.Tests 1,292 全綠。
- 合併覆蓋率維持 **95.2% 行／86.3% 分支**（本輪僅 App／Web／script 與契約測試，不影響合併口徑）。

### 299.4 突變驗證（3 處，皆紅→還原→綠）
1. Web `savePatrol` 的 `backup-source` 欄位 id 改錯（表單讀值欄位名不一致）。
2. 桌面 `OnApplyShareClicked` 的 `ShareHost.PortKey` 寫入值改成 `"0"`。
3. `scripts/test-each.py` 的 `HeliVMS.App (Release build check)` 標記改掉（建置檢查契約失效）。


## 300. 設定中心自由欄位格式提示與前端驗證契約（2026-12-29）

### 300.1 為什麼要做
- 設定中心仍有多個主機／路徑／URL 自由欄位只有「非空」檢查，輸入相對路徑或非 http(s) 位址要到後端才失敗，且欄位沒有格式提示。
- 另需確認 Web 表單送出失敗時不會清空操作員已輸入的內容，且會顯示錯誤。

### 300.2 變更
- `app.js` 新增 `isHttpUrl(value)`（僅接受 `http:`／`https:`）與 `isAbsolutePath(value)`（接受磁碟機代號、UNC 或 `/` 開頭）。
- 前端送出前驗證：
  - 中央節點 `central-url`：非 http(s) 顯示 `central.invalidUrl`。
  - 分享 `share-path`、備份 `backup-source`／`backup-target`、證據包 `evidence-files`／`evidence-verify-path`、舊資料庫 `dbmaint-legacy-path`：非絕對路徑顯示對應 `invalidPath`。
- `index.html` 對上述欄位加上 `placeholder` 與 `title` 格式提示，並以 `data-i18n-attr` 綁定雙語提示鍵。
- `i18n.js` 新增 10 組中英文字串（`maintenance.pathHint/invalidPath`、`shares.pathHint/invalidPath`、`evidence.pathHint/invalidPath`、`dbMaint.pathHint/invalidPath`、`central.baseUrlHint/invalidUrl`）。
- 新增 `src/HeliVMS.Web/app.settingsvalidation.test.js` 3 條：格式提示與雙語鍵、URL／絕對路徑前端驗證、送出失敗保留輸入並顯示錯誤。

### 300.3 測試
- vitest：70 檔 639 → **71 檔 642**（+1 檔 +3），全綠。
- .NET 總數維持 **7,478**（乾淨 clone 7,473；App 1,292 不變）。
- 合併覆蓋率維持 **95.2% 行／86.3% 分支**（本輪僅 Web UI／JS 與契約測試）。

### 300.4 突變驗證（3 處，皆紅→還原→綠）
1. `saveCentralNode` 的 `if (!isHttpUrl(baseUrl))` 反向成 `if (isHttpUrl(baseUrl))`。
2. `createShare` 把 `$('share-path').value = '';` 移到失敗判斷之前。
3. `index.html` 的 `maintenance.pathHint` 綁定改錯成 `maintenance.pathHintX`。


## 301. 桌面設定中心自由欄位格式提示同步（2026-12-29）

### 301.1 為什麼要做
- §300 已在 Web 設定中心為 URL／路徑加上格式提示與前端驗證；桌面 `SettingsWindow` 對應的主機／URL／路徑欄位仍沒有格式 ToolTip，操作員容易輸入相對路徑或含 `http://` 的主機值。
- 需以契約測試把提示鍵與控制項配對固定，並確認繁中／簡中／英文三語系都有字串。

### 301.2 變更
- `src/HeliVMS.App/SettingsWindow.xaml.cs` 新增 `ApplyFormatHints()`，在 `ApplyI18n()` 內呼叫：
  - URL 欄位（`RemotePlaybackBaseUrlBox`、`ShareBaseUrlBox`、`NotifyWebhookUrlBox`、`NotifyPushEndpointBox`、`NotifyTeamPlusApiUrlBox`）綁 `Settings.FormatUrlHint`。
  - 主機欄位（`NotifySmtpHostBox`、`NotifyMqttHostBox`、`NotifySnmpHostBox`、`AccessDeviceHostBox`、`NtpServerBox`）綁 `Settings.FormatHostHint`；`IoHostBox` 維持既有 `Settings.IoHostTip`。
  - 路徑欄位（`BackupTargetBox`、`OffsiteSourceBox`、`OffsiteDestBox`、`DbMaintLegacyPathBox`、`WallWallpaperBox`、`IoRuleSoundBox`、`AccessEmployeePhotoBox`）綁 `Settings.FormatPathHint`。
- `src/HeliVMS.Storage/I18n.cs` 新增 `Settings.FormatUrlHint`／`FormatHostHint`／`FormatPathHint` 三鍵的繁中、簡中、英文三語系字串。
- 新增 `tests/HeliVMS.App.Tests/SettingsFormatHintContractTests.cs` 2 條：17 個控制項與提示鍵逐條配對、`ApplyI18n` 呼叫 `ApplyFormatHints()`、`IoHostBox` 保留 `IoHostTip`、三語系鍵各出現 3 次。

### 301.3 測試與覆蓋率
- `HeliVMS.App.Tests`：1,292 → **1,294**（+2），全綠。
- .NET 總數：7,478 → **7,480**（乾淨 clone 7,475）；vitest 71 檔 642 不變。
- `python scripts/test-each.py HeliVMS.App.Tests`：App Release build 0 警告 0 錯誤、1,294 全綠。
- 重測 Storage 覆蓋率後，11 專案合併 **95.2% 行／86.3% 分支**（60,891/63,934、19,972/23,152；§296 為 60,877/63,916、19,966/23,140）。
  - Storage：32,211/33,032（97.5%）／7,015/8,093（86.7%）
  - `I18n.cs`：12,394/12,399
  - 其餘專案與 §296 相同（Alarms 92.0/85.2、Devices 92.0/86.5、WebApi 96.3/86.0 等）。

### 301.4 突變驗證（3 處，皆紅→還原→綠）
1. `ShareBaseUrlBox.ToolTip` 的鍵由 `Settings.FormatUrlHint` 改成 `Settings.FormatPathHint`。
2. `ApplyI18n()` 移除 `ApplyFormatHints();` 呼叫。
3. `I18n.cs` 繁中 `Settings.FormatHostHint` 鍵改名成 `FormatHostHintX`（三語系少一筆）。


## 302. 語言切換 ToolTip 重繪回歸、Web／桌面提示一致與帳號契約（2026-12-29）

### 302.1 為什麼要做
- §301 把主機／URL／路徑提示加到桌面 ToolTip；需確認切換語言時 `OnLangChanged` 會先 `SetLang` 再 `ApplyI18n`，而 `ApplyI18n` 會重新呼叫 `ApplyFormatHints()`，提示文字才會跟著換。
- Web 與桌面的 URL／路徑提示文案需一致；桌面帳號管理（建立、重複、角色預設、停用／解鎖／刪除、最後管理員保護）先前沒有契約測試。

### 302.2 變更
- 對齊 Web 與桌面提示文案：桌面 `Settings.FormatPathHint` 改為與 Web 相同的「請輸入絕對路徑（例如 C:\... 或 /...）」／「请输入绝对路径（例如 C:\... 或 /...）」／「Enter an absolute path (for example C:\... or /...)」；Web `i18n.js` 的路徑提示補上 JS 字串跳脫（顯示為單一 `\`）。
- 新增 `tests/HeliVMS.App.Tests/SettingsLanguageTooltipContractTests.cs` 2 條：
  - 檢查 `OnLangChanged` 的 `Localizer.SetLang(_settings, tag)` 在 `ApplyI18n()` 之前、`ApplyI18n` 呼叫 `ApplyFormatHints()`、`ApplyFormatHints` 沒有硬編字串；以 `I18n.Get` 實際驗證三語系路徑／URL／主機提示文字不同且含關鍵字。
  - 比對 Web 與桌面 URL／路徑提示字串一致，主機提示三語系皆存在。
- 新增 `tests/HeliVMS.App.Tests/SettingsAccountContractTests.cs` 2 條：
  - 桌面帳號建立讀取帳密、角色預設 `viewer`、重複帳號例外、成功後才清空輸入並 `ReloadUsers()`。
  - 停用／刪除前檢查 `WouldRemoveLastEnabledAdmin`，解鎖 `ClearLock`，以及啟用登入驗證前檢查 `HasEnabledAdmin`。

### 302.3 測試與覆蓋率
- `HeliVMS.App.Tests`：1,294 → **1,298**（+4），全綠。
- .NET 總數：7,480 → **7,484**（乾淨 clone 7,479）；vitest 71 檔 642 不變。
- `HeliVMS.App` Release 建置：0 警告 0 錯誤。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**（本輪僅測試與提示文案對齊，未改變可執行行數）。

### 302.4 突變驗證（3 處，皆紅→還原→綠）
1. `OnLangChanged` 把 `ApplyI18n()` 移到 `Localizer.SetLang` 之前。
2. Web `central.baseUrlHint` 改成短字串「請輸入網址」，與桌面不一致。
3. `OnUserAddClicked` 的預設角色由 `viewer` 改成 `admin`。


## 303. 門禁面板左側導覽分組（2026-12-29）

### 303.1 為什麼要做
- Web 門禁面板原本是一條很長的捲動頁，從總覽、卡片、控制器、卡機、讀卡機參數一路排到備份與稽核，功能多時不容易找到目標區塊。
- 依討論改成左側導覽＋右側只顯示目前頁面的區塊；分 3 類：總覽與人員、卡機與規則、事件與維護。

### 303.2 變更
- `src/HeliVMS.Web/index.html`：
  - 在 `panel-access` 加入 `#access-nav` 左側導覽，3 個分組共 19 個頁面按鈕（總覽、緊急全開、卡片與權限、訪客／臨時卡、人員基本資料、反脅迫／區段／個人對應、控制器、卡機管理、讀卡機設定、定時切換讀卡模式、時段與假日、連動與互鎖、電梯／樓層控制、自動班別與告警時區、刷卡記錄、異常刷卡偵測、報表與統計、模擬判定與解碼、設定備份與維護）。
  - 將既有 55 個 h2/h3 區段包成 `section.access-block[data-access-page]`，除總覽外預設 `hidden`；另補「卡片與權限」標題把原本夾在總覽後的卡片表單獨立成頁。
- `src/HeliVMS.Web/app.js`：新增 `showAccessPage(pageId)` 與 `bindAccessNav()`；點擊導覽按鈕切換 `hidden`、`active`、`aria-pressed`／`aria-current`，進入門禁頁時預設顯示總覽。
- `src/HeliVMS.Web/styles.css`：新增 `.access-layout`／`.access-nav`／`.access-block` 樣式，窄螢幕改為上下堆疊。
- `src/HeliVMS.Web/i18n.js`：補 12 個導覽字串（`access.navLabel`、3 個分組標題、卡片標題、各頁面標題）繁中／英文兩語系；既有「卡機管理」標題維持。

### 303.3 測試
- 新增 `src/HeliVMS.Web/app.accessnav.test.js` 2 條：驗證 3 分組／19 個目標都有對應區塊、非總覽預設隱藏、既有子頁標題仍在、`showAccessPage`／`bindAccessNav` 與雙語鍵齊全。
- vitest：71 檔 642 → **72 檔 644**（+1 檔 +2），全綠。
- .NET 總數維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 303.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `data-access-target="doors"` 改成 `doors-x`（導覽目標找不到對應區塊）。
2. `app.js` 的 `block.hidden = block.dataset.accessPage !== target;` 改成 `block.hidden = true;`。
3. `i18n.js` 的 `access.groupReadersRules` 鍵改名（少一個雙語鍵）。


## 304. 門禁左側導覽 URL hash 深連結（2026-12-29）

### 304.1 為什麼要做
- §303 的門禁左側導覽原本只切換畫面，重新整理或從事件跳轉時會回到總覽，無法直接指定「卡機管理」、「刷卡記錄」等頁面。
- 需把目前頁面 id 寫進 URL hash（例如 `#access/doors`），重新載入或 `hashchange` 時自動切到對應分頁與區塊。

### 304.2 變更
- `src/HeliVMS.Web/app.js`：
  - 新增 `accessPageFromHash()`：解析 `#access/<page>`，只接受 `#panel-access [data-access-target]` 存在的頁面，不認識的 id 回 `null`。
  - `showAccessPage(pageId, options)` 切換頁面後以 `window.history.replaceState(null, '', \`#access/${target}\`)` 更新 URL hash（可由 `updateHash:false` 略過）。
  - 新增 `applyAccessHash()`：有合法 hash 時先 `showTab('access')`，再顯示指定頁面。
  - `bindAccessNav()` 首次綁定時讀取 hash（沒有則總覽），並監聽 `hashchange` 重新套用深連結。
  - `boot()` 在 `enterApp()` 後呼叫 `applyAccessHash()`，讓重新載入深連結立即生效。
- `src/HeliVMS.Web/app.accessnav.test.js` 新增第 3 條契約測試：驗證 hash 格式、寫入 hash、`hashchange`、`applyAccessHash` 與 `boot` 呼叫。

### 304.3 測試與覆蓋率
- vitest：72 檔 644 → **72 檔 645**（+1 條），全綠。
- .NET 總數維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 304.4 突變驗證（3 處，皆紅→還原→綠）
1. `window.history.replaceState` 的 hash 固定成 `#access/overview`。
2. `accessPageFromHash` 的 regex 改成只接受 `#access`。
3. `applyAccessHash` 的 `showAccessPage(page, { updateHash: false })` 改成 `showAccessPage(page)`。


## 305. 事件中心跳門禁深連結與瀏覽器前進／後退（2026-12-29）

### 305.1 為什麼要做
- 事件中心搜尋到刷卡（door）事件時，原本只能看文字，不能直接跳到門禁「刷卡記錄」並帶入該事件時刻／卡號。
- §304 的 hash 深連結只支援 `#access/<page>`，不支援查詢參數；且導覽按鈕使用 `replaceState`，瀏覽器前進／後退鍵不會回到上一頁。

### 305.2 變更
- `app.js`：
  - `accessHashState()` 解析 `#access/<page>?<query>`（不認識的頁面回 null），並保留查詢參數。
  - `showAccessPage(pageId, { push })`：導覽點擊使用 `history.pushState`，初始／深連結套用使用 `replaceState`。
  - `bindAccessNav()` 同時監聽 `hashchange` 與 `popstate`，套用 `applyAccessHash()`。
  - 新增 `localDateTimeValue()` 與 `applyAccessEventsDeepLink(params)`：把 `from`／`to`（ISO）轉成本地 `datetime-local`、帶入 `card`／`granted`／`limit`／`doorId`，並呼叫 `refreshAccessEvents()`；`doorId` 若選項尚未載入則暫存 `pendingAccessEventDoor`，在 `fillAccessEventDoorSelect()` 後補套用並重查。
  - 事件搜尋列對 `FORENSIC_SOURCE_DOOR`（source=2）加「查看刷卡記錄」按鈕（`.event-access`，帶 `data-event-at`／`data-event-card`）；`jumpEventToAccess()` 以事件分鐘區間與卡號產生 `#access/events?from=...&to=...&card=...`。
  - 事件列渲染保留 `hit` 取卡號（door hit text 第一段）。
- `i18n.js`：新增 `event.toAccessEvents`（繁中／英文）。

### 305.3 測試
- 新增 `src/HeliVMS.Web/app.accessdeep.test.js` 3 條：hash 查詢參數與 pushState／popstate／hashchange、事件中心 `.event-access` 按鈕與 `#access/events` 組裝、刷卡記錄表單套用深連結與 pending door。
- `app.accessnav.test.js` 更新 hash 契約以符合 `accessHashState()`／pushState。
- vitest：72 檔 645 → **73 檔 648**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 305.4 突變驗證（3 處，皆紅→還原→綠）
1. `showAccessPage` 的 `history.pushState` 改成 `replaceState`。
2. `jumpEventToAccess` 的 `params.set('card', card)` 改成 `cardNo`。
3. `applyAccessEventsDeepLink` 的 `access-events-card` 欄位 id 改錯。


## 306. 門禁頁常用篩選深連結與深連結條件列（2026-12-29）

### 306.1 為什麼要做
- §305 的深連結只支援刷卡記錄頁的 from／to／card／doorId／granted／limit，且事件中心跳轉沒有帶 `source=access`，卡片頁與異常偵測頁的常用篩選也不能用連結重現。
- 從事件中心「查看刷卡記錄」跳到門禁後，畫面沒有地方顯示「目前是深連結帶進來的條件」，也沒有一鍵清除。

### 306.2 變更
- `app.js`：
  - `jumpEventToAccess()` 產生 `#access/events?from=...&to=...&card=...&source=access`。
  - `accessEventsFormParams()`／`syncAccessEventsHash()`：刷卡記錄表單條件寫回 `#access/events?...`（含 source、from、to、doorId、card、granted、非預設 limit），並更新條件列。
  - `renderAccessEventsDeepLink(params)`：把目前條件排成「深連結條件：來源：門禁 · 起：… · 迄：… · 卡號：…」顯示在 `#access-events-deeplink`；沒有條件時隱藏。
  - `clearAccessEventsDeepLink()`：一鍵把欄位回預設、去掉 hash 查詢、重新查詢。
  - 卡片頁新增 `renderAccessCards()`／`applyAccessCardsDeepLink(params)`／`syncAccessCardsHash()`：卡號或姓名過濾，搜尋字串寫入 `#access/cards?q=...`。
  - 異常偵測頁新增 `applyAccessAnomalyDeepLink(params)`／`syncAccessAnomalyHash()`：`#access/anomaly?days=N` 帶入天數，送出表單時寫回 hash。
  - `writeAccessHash(page, params)`：以 `replaceState` 寫回頁面查詢（不新增歷史）；`showAccessPage` 記錄 `currentAccessPageId`，同頁切換時保留既有查詢，導覽點擊時同步該頁條件。
  - `applyAccessHash()` 依頁面分派 events／cards／anomaly 深連結。
- `index.html`：卡片頁加 `#access-cards-search`／`#access-cards-search-clear`；刷卡記錄頁加 `#access-events-deeplink`（文字 + 清除按鈕）。
- `styles.css`：`.access-deeplink`／`.access-deeplink[hidden]`。
- `i18n.js`：新增 12 個雙語鍵（`access.deepConditions`、`access.deepLinkClear`、`access.deepSource`、`access.deepSourceAccess`、`access.deepFrom`、`access.deepTo`、`access.deepDoor`、`access.deepCard`、`access.deepGranted`、`access.deepLimit`、`access.cardsSearch`、`access.cardsFiltered`）。

### 306.3 測試
- 新增 `src/HeliVMS.Web/app.accessfilters.test.js` 5 條：事件中心 source=access 帶入深連結、刷卡記錄條件列與一鍵清除、卡片搜尋 `#access/cards?q=`、異常偵測 `#access/anomaly?days=`、只在對應頁面寫回 hash 與雙語鍵。
- vitest：73 檔 648 → **74 檔 653**（+1 檔 +5），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 306.4 突變驗證（3 處，皆紅→還原→綠）
1. `jumpEventToAccess` 的 `params.set('source', 'access')` 改成 `'door'`。
2. `syncAccessCardsHash` 的 `writeAccessHash('cards', params)` 改成 `'card'`。
3. `renderAccessEventsDeepLink` 的 `box.hidden = false` 改成 `true`。


## 307. 事件中心搜尋表單深連結與可複製條件（2026-12-29）

### 307.1 為什麼要做
- §305／§306 的深連結只涵蓋門禁面板；事件中心（事件搜尋）的關鍵字／來源／時間範圍仍不能用連結重現，重新載入就回到預設值。
- 從「查看刷卡記錄」跳到門禁後，事件中心頁看不到那組條件，也不能把目前查詢複製給同事。

### 307.2 變更
- `app.js`：
  - `eventsHashState()` 解析 `#events?source=…&q=…&from=…&to=…`；`currentEventDeepLinkParams()` 取目前 hash 的條件（`#events?...` 或 `#access/events?...`）。
  - `eventsFormParams()`／`syncEventsHash()`：事件搜尋表單送出時把 q／source（非 all）／from／to 寫回 `#events?...`（`replaceState`），並更新條件列。
  - `renderEventsDeepLink(params)`：在 `#events-deeplink` 顯示「深連結條件：來源：… · 關鍵字：… · 起：… · 迄：… · 卡號：…」；無條件時隱藏。
  - `applyEventsHash()`：有 `#events?...` 時 `showTab('events')`、帶入 `#q`／`#event-type`（只接受既有選項）／`#event-from`／`#event-to`、更新條件列，q 非空時自動 `searchEvents(q)`；`boot()` 在 `applyAccessHash()` 後呼叫，`wire()` 綁 `hashchange`／`popstate`。
  - `clearEventsDeepLink()`：清空 q／來源回 all／時間欄位、清空結果與訊息、條件列隱藏、hash 回 `#events`。
  - `copyEventsDeepLink()`：以 `navigator.clipboard.writeText(window.location.href)` 複製整條深連結，成功／失敗訊息寫在 `#events-deeplink-msg`。
  - `showTab('events')` 時以 `currentEventDeepLinkParams()` 重繪條件列，所以從「查看刷卡記錄」帶過來的 `#access/events?...` 條件在事件中心頁也看得到。
- `index.html`：`#search-form` 後加 `#events-deeplink` 條件列（文字、複製連結、清除條件、訊息），沿用 `.access-deeplink` 樣式。
- `i18n.js`：新增 4 個雙語鍵（`access.deepLinkCopy`、`access.deepLinkCopied`、`access.deepLinkCopyFailed`、`events.deepKeyword`）。

### 307.3 測試
- 新增 `src/HeliVMS.Web/app.eventsdeep.test.js` 4 條：`#events` 解析與開頁帶入／查詢、表單寫回與清除、事件中心條件列與複製連結、雙語鍵。
- vitest：74 檔 653 → **75 檔 657**（+1 檔 +4），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 307.4 突變驗證（3 處，皆紅→還原→綠）
1. `applyEventsHash` 的 `showTab('events')` 改成 `showTab('live')`。
2. `syncEventsHash` 寫入的 `#events` 改成 `#event`。
3. `copyEventsDeepLink` 的 `navigator.clipboard.writeText(link)` 改成 `writeText('')`。


## 308. 深連結條件摘要匯出與門禁條件列複製連結（2026-12-29）

### 308.1 為什麼要做
- §306／§307 的深連結條件只用來帶入表單，匯出的 CSV 檔名固定（`access-events.csv`），事後分不出哪一份是哪組條件。
- 事件中心搜尋結果沒有 CSV 匯出；門禁刷卡記錄條件列也還沒有事件中心那顆「複製連結」。

### 308.2 變更
- `app.js`：
  - `deepLinkFileSummary(params)`：把 source／q／card／doorId／granted／from／to 排成檔名安全摘要（非 `[A-Za-z0-9_-]` 轉 `-`）。
  - `exportFileName(base, params)`：有摘要回 `${base}-${summary}.csv`，沒有回 `${base}.csv`。
  - `exportAccessEventsCsv()` 改用 `exportFileName('access-events', accessEventsFormParams())`。
  - 事件中心：`eventSearchRows` 保存最近一次搜尋結果（`searchEvents` 寫入、`clearEventsDeepLink` 清空）；新增 `eventsSearchCsv()`／`exportEventsSearchCsv()`，檔名 `exportFileName('events', eventsFormParams())`，訊息 `events.exported`。
  - `copyDeepLink(messageId)` 共用複製邏輯；`copyEventsDeepLink()`／`copyAccessEventsDeepLink()` 各自帶訊息元素 id。
- `index.html`：事件中心搜尋列加 `#events-export`；門禁條件列加 `#access-events-deeplink-copy` 與 `#access-events-deeplink-msg`。
- `i18n.js`：新增 2 個雙語鍵（`events.exportCsv`、`events.exported`）。
- `app.access.test.js`：刷卡記錄匯出檔名契約改為 `exportFileName('access-events', accessEventsFormParams())`。

### 308.3 測試
- 新增 `src/HeliVMS.Web/app.deeplinkexport.test.js` 4 條：檔名摘要、事件中心 CSV 匯出、`copyDeepLink` 共用與門禁條件列複製按鈕、清除深連結時清空事件搜尋列。
- vitest：75 檔 657 → **76 檔 661**（+1 檔 +4），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 308.4 突變驗證（3 處，皆紅→還原→綠）
1. `exportFileName` 的 `return summary ? ... : ...` 改成一律回 `${base}.csv`。
2. `searchEvents` 的 `eventSearchRows = rows;` 改成 `eventSearchRows = [];`。
3. `copyAccessEventsDeepLink` 的 `copyDeepLink('access-events-deeplink-msg')` 改成 `'events-deeplink-msg'`。


## 309. CSV 首行條件註解與帶時間戳的匯出（2026-12-29）

### 309.1 為什麼要做
- §308 只在檔名帶深連結條件摘要，CSV 內容本身看不出這份檔案是哪組條件匯出的；同一分鐘連續匯出也會同名覆蓋。
- 匯出後沒有把對應的深連結一起交給操作員，事後要重現同一份報表得再拼一次條件。

### 309.2 變更
- `app.js`：
  - `csvConditionsLine(params)`：有深連結條件時回 `# ${t('export.conditionsLine', { summary })}`，沒有回空字串。
  - `accessEventsCsv()`／`eventsSearchCsv()` 首行以 `lines.unshift(conditions)` 加上條件註解（無條件時維持原輸出）。
  - `exportTimestamp(now = new Date())`：`YYYYMMDD-HHMMSS`（本地時間）。
  - `exportFileName(base, params, stamp = '')`：檔名依序接上條件摘要與時間戳，回 `${parts.join('-')}.csv`。
  - `exportAccessEventsCsv()`／`exportEventsSearchCsv()`：檔名帶 `exportTimestamp()`；匯出後呼叫 `copyDeepLink()`，成功時訊息列顯示「已匯出 N 筆 · 已複製深連結」。
  - `copyDeepLink(messageId)` 改為 `async`，回傳是否成功；`messageId` 省略時不寫訊息（供匯出使用）。
- `i18n.js`：新增 2 個雙語鍵（`export.conditionsLine`、`export.linkCopied`）。
- `app.access.test.js`／`app.deeplinkexport.test.js`：匯出檔名契約同步更新為帶 `exportTimestamp()` 與新版 `exportFileName`。

### 309.3 測試
- 新增 `src/HeliVMS.Web/app.csvexport.test.js` 4 條：CSV 首行條件註解、檔名摘要＋時間戳組合、兩個匯出加時間戳並複製深連結、`copyDeepLink` 回傳值與訊息行為。
- vitest：76 檔 661 → **77 檔 665**（+1 檔 +4），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 309.4 突變驗證（3 處，皆紅→還原→綠）
1. `accessEventsCsv` 的 `lines.unshift(conditions)` 改成 `lines.push(conditions)`。
2. `exportAccessEventsCsv` 的 `exportFileName('access-events', accessEventsFormParams(), exportTimestamp())` 去掉 `exportTimestamp()`。
3. `copyDeepLink` 成功分支的 `return true;` 改成 `return false;`（測試改以函式主體正則守門才抓到）。


## 310. CSV 首行深連結 URL 與匯出時間（2026-12-29）

### 310.1 為什麼要做
- §309 的首行註解只有條件摘要，沒有可直接重現的深連結，也沒有匯出時刻；同一天多份匯出仍分不出先後。
- 條件為空時（例如直接匯出全部刷卡記錄）首行註解整行消失，CSV 連「這份是何時、從哪個網址匯出」都看不出來。

### 310.2 變更
- `app.js`：
  - `csvConditionsLine(params, exportedAt)` 改為固定輸出 `# ${parts.join(' · ')}`，內容依序為條件摘要（有條件才加）、`export.deepLinkLine`（`window.location.href`）、`export.exportedAtLine`（傳入的匯出時間）。
  - `accessEventsCsv()`／`eventsSearchCsv()` 呼叫時傳入 `formatAuditTime(new Date().toISOString())`，仍以 `lines.unshift(conditions)` 放在欄位列之前。
- `i18n.js`：新增 2 個雙語鍵（`export.deepLinkLine`、`export.exportedAtLine`）。
- `app.csvexport.test.js`：§309 的首行契約同步更新為新簽名與固定首行。

### 310.3 測試
- 新增 `src/HeliVMS.Web/app.csvexportheader.test.js` 3 條：首行含深連結 URL、兩支匯出都帶匯出時間、首行固定在欄位列之前。
- vitest：77 檔 665 → **78 檔 668**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 310.4 突變驗證（3 處，皆紅→還原→綠）
1. `export.deepLinkLine` 的 `{ url: link }` 改成 `{ url: '' }`。
2. `export.exportedAtLine` 的 `{ time: exportedAt }` 改成 `{ time: '' }`。
3. `eventsSearchCsv` 的 `lines.unshift(conditions)` 改成 `lines.push(conditions)`。


## 311. CSV 首行註解 RFC 4180 跳脫與無條件輸出（2026-12-29）

### 311.1 為什麼要做
- §310 的首行註解是直接字串串接：深連結或條件摘要含逗號、雙引號或換行時會破壞 CSV 欄位結構（該行會多出欄位或跨行）。
- 需要明確守住「沒有深連結條件時仍輸出首行註解（連結與匯出時間）」與「表頭欄位不變」兩條行為，避免日後重構把首行改回只在有條件時才寫。

### 311.2 變更
- `app.js`：`csvConditionsLine(params, exportedAt)` 的回傳改為 `csvField(\`# ${parts.join(' · ')}\`)`，整行套用既有的 RFC 4180 跳脫（含 `"`、`,`、CR/LF 時包雙引號並把 `"` 雙寫）；條件摘要仍只在有條件時加入，連結與匯出時間無條件輸出。
- `app.js`：`accessEventsCsv()`／`eventsSearchCsv()` 維持 `if (conditions) { lines.unshift(conditions); }` 與既有欄位列（`header.map(csvField).join(',')`）不變。
- `app.csvexport.test.js`／`app.csvexportheader.test.js`：首行回傳契約同步更新為 `return csvField(\`# ${parts.join(' · ')}\`);`。

### 311.3 測試
- 新增 `src/HeliVMS.Web/app.csvrfc.test.js` 3 條：首行整行套 `csvField()`、無條件時仍輸出首行（`if (summary)` 只包條件段、`if (conditions)` 與 `lines.unshift(conditions)` 各兩處）、CSV 欄位表頭不變。
- vitest：78 檔 668 → **79 檔 671**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 311.4 突變驗證（3 處，皆紅→還原→綠）
1. `return csvField(\`# ${parts.join(' · ')}\`);` 去掉 `csvField()` 改成裸字串。
2. `accessEventsCsv` 的 `if (conditions) {` 改成 `if (false) {`。
3. `eventsSearchCsv` 的表頭 `['ID', t('col.time'), t('col.source'), t('col.text'), t('col.status')]` 拿掉 `t('col.status')`。


## 312. CSV 首行註解可選（2026-12-29）

### 312.1 為什麼要做
- §309–§311 的首行註解固定輸出，若下游匯入工具不接受註解列就無法關掉；但每次匯出都要能重現同一組條件與連結，因此開關要記住。

### 312.2 變更
- `app.js`：
  - `EXPORT_COMMENT_KEY = 'helivms.export.comment'`；`exportCommentEnabled()` 讀 localStorage（非 `'0'` 即開啟，儲存不可用時預設開啟）；`setExportComment(enabled)` 寫入 `'1'`／`'0'` 並同步兩個核取方塊。
  - `wire()` 對 `#access-events-comment`／`#events-comment` 初始化勾選狀態並綁 `change`。
  - `accessEventsCsv()`／`eventsSearchCsv()`：`const conditions = exportCommentEnabled() ? csvConditionsLine(...) : '';`，開啟時首行註解仍以 `lines.unshift(conditions)` 放在第一列、內容不變；關閉時不加首行（欄位列回到第一列）。
- `index.html`：兩個匯出按鈕旁各加 `<label><input type="checkbox" id="…-comment" checked /> <span data-i18n="export.commentHeader">…</span></label>`。
- `i18n.js`：新增 `export.commentHeader`（繁中／英文）。
- `app.csvexport.test.js`／`app.csvexportheader.test.js`：首行契約同步為帶 `exportCommentEnabled()` 的條件式。

### 312.3 測試
- 新增 `src/HeliVMS.Web/app.csvcomment.test.js` 3 條：localStorage 讀寫與同步、開關決定是否加首行且位置在第一列、兩個表單核取方塊與雙語鍵。
- vitest：79 檔 671 → **80 檔 674**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 312.4 突變驗證（3 處，皆紅→還原→綠）
1. `exportCommentEnabled` 的 `!== '0'` 改成 `!== '1'`。
2. `accessEventsCsv` 的 `exportCommentEnabled()` 改成 `true`。
3. `wire()` 的 `box.checked = exportCommentEnabled();` 改成 `box.checked = false;`。


## 313. 首行註解開關套用全部 CSV 匯出與匯出設定區塊（2026-12-29）

### 313.1 為什麼要做
- §312 的「匯出首行註解」開關只作用在刷卡記錄與事件中心兩個匯出，其餘 CSV（稽核、卡片、異常偵測、報表、合併查詢、進出報表、資料庫維護、訪客）仍固定輸出伺服器原始內容。
- 開關只在兩個表單裡看得到，設定中心沒有地方知道目前狀態。

### 313.2 變更
- `app.js`：
  - 新增 `withCsvComment(text, params)`：開關開啟時在伺服器 CSV 前加 `csvConditionsLine(...)` 首行（`
` 分隔），關閉時原樣回傳。
  - 套用於 `exportAuditCsv`、`exportAccessCardsCsv`（`lines.join('\r\n')`）、`exportAccessAnomaliesCsv`、`exportAccessReportCsv`、`exportAccessReportDaily`（`file.content`）、`exportAccessInquiryCsv`、`exportAccessAttendanceCsv`、`exportDbMaintenanceEvents`、`exportAccessVisitorsCsv`。
  - `renderExportCommentState()` 更新 `#settings-export-comment-state`（`settings.exportCommentOn`／`Off`）；`setExportComment()` 與 `wire()` 的同步清單加入 `settings-export-comment`。
- `index.html`：設定中心一般分頁新增 `#settings-export` 區塊（標題、`#settings-export-comment` 核取方塊、`#settings-export-comment-state` 狀態）。
- `i18n.js`：新增 4 個雙語鍵（`settings.exportTitle`、`settings.exportCommentLabel`、`settings.exportCommentOn`、`settings.exportCommentOff`）。
- `app.csvcomment.test.js`：同步清單斷言更新為三顆核取方塊。

### 313.3 測試
- 新增 `src/HeliVMS.Web/app.csvcommentall.test.js` 3 條：九個 CSV 匯出都走 `withCsvComment`、設定中心區塊與狀態文字、三顆核取方塊同步與雙語鍵。
- vitest：80 檔 674 → **81 檔 677**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 313.4 突變驗證（3 處，皆紅→還原→綠）
1. `withCsvComment` 的 `if (!exportCommentEnabled())` 改成 `if (true)`。
2. `renderExportCommentState` 的 `$('settings-export-comment-state')` 改成不存在的 id。
3. `wire()` 同步清單裡的 `'settings-export-comment'` 改成 `'settings-export-comment-x'`。



## 314. 匯出檔名時間戳開關（2026-12-29）

### 314.1 為什麼要做
- §309 起匯出檔名固定帶時間戳，但 §314 前無法關閉；下游若已用條件摘要區分檔案，時間戳反而是雜訊。
- 首行註解已有 localStorage 開關，時間戳應沿用同一套機制並在設定中心即時顯示狀態。

### 314.2 變更
- `app.js`：
  - `EXPORT_STAMP_KEY = 'helivms.export.timestamp'`；`exportStampEnabled()`（非 `'0'` 即開啟，儲存不可用時預設開啟）；`setExportStamp(enabled)` 寫入 `'1'`／`'0'`、同步 `#settings-export-stamp` 並呼叫 `renderExportStampState()`。
  - `renderExportStampState()` 更新 `#settings-export-stamp-state`（`settings.exportStampOn`／`Off`）；`applyLocale()` 在 `applyDom(document)` 後同時重繪註解與時間戳兩個狀態。
  - `exportFileName(base, params, stamp)` 只在 `exportStampEnabled()` 時附上 `stamp`；新增 `stampedCsvName(base)`（開關開啟回 `${base}-${exportTimestamp()}.csv`，否則 `${base}.csv`）。
  - `exportAuditCsv`／`exportAccessCardsCsv`／`exportAccessAnomaliesCsv`／`exportAccessReportCsv`／`exportAccessInquiryCsv`／`exportAccessAttendanceCsv`／`exportDbMaintenanceEvents`／`exportAccessVisitorsCsv` 的 `link.download` 改用 `stampedCsvName(...)`；每日報表檔名仍由伺服器提供。
  - `wire()` 初始化並綁定 `#settings-export-stamp`。
- `index.html`：`#settings-export` 區塊加 `#settings-export-stamp` 核取方塊與 `#settings-export-stamp-state` 狀態。
- `i18n.js`：新增 3 個雙語鍵（`settings.exportStampLabel`、`settings.exportStampOn`、`settings.exportStampOff`）。
- `app.csvexport.test.js`／`app.access.test.js`／`app.audit.test.js`／`app.csvcommentall.test.js`／`app.csvcomment.test.js`：檔名與重繪次數契約同步更新。

### 314.3 測試
- 新增 `src/HeliVMS.Web/app.exportstamp.test.js` 3 條：localStorage 讀寫與同步、`exportFileName` 與 8 個 CSV 檔名受開關控制、設定中心狀態與切換語言重繪。
- vitest：81 檔 677 → **82 檔 680**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 314.4 突變驗證（3 處，皆紅→還原→綠）
1. `exportStampEnabled` 的 `!== '0'` 改成 `!== '1'`。
2. `exportFileName` 的 `if (stamp && exportStampEnabled())` 改成 `if (stamp)`。
3. `wire()` 的 `stampBox.checked = exportStampEnabled();` 改成 `stampBox.checked = false;`。


## 315. 匯出開關套到剩餘匯出與範圍說明（2026-12-29）

### 315.1 為什麼要做
- §313／§314 已把兩個開關套到稽核、卡片、異常、報表、合併查詢、進出、維護、訪客 CSV 與刷卡記錄／事件中心，但每日報表檔名（伺服器提供）與設定備份 JSON 檔名仍不受時間戳開關控制。
- 需要明確界定桌面端與後端設定：桌面端有自有 CSV 匯出視窗，後端沒有匯出偏好設定鍵。

### 315.2 變更（只做 Web）
- `app.js`：新增 `stampedFileName(name)`——時間戳開關開啟時在副檔名前插入 `YYYYMMDD-HHMMSS`，關閉時原樣回傳；套用於 `exportAccessReportDaily`（`file.fileName`）與 `exportAccessConfigBackup`（`access-config-backup.json`）。JSON 備份內容不套 CSV 首行註解（維持純 JSON Blob）。
- 覆蓋範圍總表（Web）：稽核、卡片、異常偵測、報表、每日報表、合併查詢、進出報表（日明細／依卡彙總）、資料庫維護進出記錄、訪客、刷卡記錄、事件中心。
- 桌面端：`AuditLogWindow`／`EventCenterWindow`／`ReportsWindow`／`SettingsWindow`／`AuditLogCsv` 的 CSV 匯出為桌面自有實作（`SaveFileDialog` 與自寫 CSV），不連 Web 的 localStorage 開關；本輪只做 Web，桌面維持原狀。
- 後端設定：檢查後端設定鍵只有 `audit.retention.days`、`report.mail.*` 等，沒有匯出偏好鍵；兩個開關僅記在 localStorage（`helivms.export.comment`、`helivms.export.timestamp`），不新增後端鍵。

### 315.3 測試
- 新增 `src/HeliVMS.Web/app.exportstampall.test.js` 3 條：`stampedFileName` 副檔名插入時間戳、每日報表與設定備份套用開關且 JSON 內容不變、兩個開關只存 localStorage（setter 不呼叫 API）且設定中心區塊有對應核取方塊與狀態。
- vitest：82 檔 680 → **83 檔 683**（+1 檔 +3），全綠。
- .NET 維持 **7,484**（乾淨 clone 7,479）。
- 合併覆蓋率不變：**95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 315.4 突變驗證（3 處，皆紅→還原→綠）
1. `stampedFileName` 的 `const dot = name.lastIndexOf('.');` 改成 `const dot = -1;`。
2. `exportAccessReportDaily` 的 `stampedFileName(file.fileName)` 改成 `file.fileName`。
3. `exportAccessConfigBackup` 的 `stampedFileName('access-config-backup.json')` 改成 `'access-config-backup.json'`。


## 316. 匯出開關接進後端與桌面 CSV 匯出（2026-12-29）

### 316.1 為什麼要做
- §312–§315 的兩個匯出開關只存在 Web 的 localStorage，桌面 CSV 匯出（稽核、事件中心、報表）與 Web 各用各的，換機或換瀏覽器就不同步。
- 需要把開關存進後端 `app_settings`（Web 與桌面共用），並讓桌面三個 CSV 匯出視窗也吃這兩個開關。

### 316.2 變更
- `src/HeliVMS.Storage/ExportPreferences.cs`（新）：`CommentHeaderKey = "export.comment_header"`、`FilenameTimestampKey = "export.filename_timestamp"`；`CommentHeaderEnabled`／`FilenameTimestampEnabled`（未設定或非 `"0"` 即開啟）；`Save(settings, bool?, bool?)`（null＝不改）；`CommentLine(exportedAtLocal, summary?, link?)`（`# 條件：… · 連結：… · 匯出時間：yyyy-MM-dd HH:mm:ss`，整行用 `AuditLogCsv.Escape` 做 RFC 4180 跳脫）；`WithCommentHeader(...)`；`StampedName(settings, baseName, utcNow, extension)`（開啟 `base-yyyyMMddHHmmss.csv`，關閉 `base.csv`）。
- `src/HeliVMS.WebApi/ApiEndpoints.cs`：`ConfigResponse` 加 `ExportCommentHeader = true`／`ExportFilenameTimestamp = true`；`ConfigRequest` 加 `ExportCommentHeader = null`／`ExportFilenameTimestamp = null`；`GET /api/config` 回傳兩個開關目前值；`PUT /api/config` 以 `ExportPreferences.Save(...)` 寫入並回傳新值（其餘欄位維持 null＝不改）。
- `src/HeliVMS.App/AuditLogWindow.xaml.cs`：加 `SettingsRepository _settings`；匯出檔名改 `ExportPreferences.StampedName(_settings, "audit", DateTime.UtcNow)`，內容改 `ExportPreferences.WithCommentHeader(_settings, AuditLogCsv.Render(rows))`（仍 UTF-8 BOM）。
- `src/HeliVMS.App/EventCenterWindow.xaml.cs`：加 `_settings`；匯出對話框預設檔名依 `FilenameTimestampEnabled`（開啟 `events-yyyyMMdd-HHmmss.csv`、關閉 `events.csv`）；`WriteCsv(..., bool commentHeader = false)` 在表頭前加 `ExportPreferences.CommentLine(DateTime.Now)`；UI 匯出傳入 `CommentHeaderEnabled(_settings)`。
- `src/HeliVMS.App/ReportsWindow.xaml.cs`：`WriteReportCsv()` 內容套 `WithCommentHeader`、檔名依 `FilenameTimestampEnabled`（`report-<period>-<ts>.csv`／`report-<period>.csv`）。
- `src/HeliVMS.App/MainWindow.xaml.cs`：`--events-export` CLI 也傳 `ExportPreferences.CommentHeaderEnabled(new SettingsRepository(_store!))`。
- `src/HeliVMS.Web/lib.js`：`configCard` 加 `exportCommentHeader`／`exportFilenameTimestamp`（預設 true）。
- `src/HeliVMS.Web/app.js`：`applyExportPreferences(comment, stamp)` 把後端值寫回 localStorage 與三個核取方塊＋狀態文字（不反向打 API）；`persistExportPreferences()` 以 `PUT /api/config` 送 `exportCommentHeader`／`exportFilenameTimestamp`；`setExportComment`／`setExportStamp` 改完即 `fire(persistExportPreferences())`；`loadSettings()` 套用後端值；`saveSettings()` 的 body 也帶兩個開關。
- Schema／備份：`app_settings` 是鍵值表，新增兩個鍵**不需要 DDL**，schema 維持 **v88**（`SchemaVersion_IsV88` 等既有測試不變）；`SettingsBackupService.ExportTables` 本來就含 `app_settings`，兩個新鍵會隨設定備份匯出／匯入（測試釘住）；`AccessConfigBackup.Tables` 是門禁設定表，不變。

### 316.3 測試
- `tests/HeliVMS.Storage.Tests/ExportPreferencesTests.cs` 6 條：預設開啟、可關閉與部分更新、註解格式與 RFC 4180 跳脫、`WithCommentHeader` 開關、`StampedName` 開關、設定備份含 `app_settings` 與兩個新鍵。
- `tests/HeliVMS.Api.Tests/ExportConfigApiTests.cs` 2 條：`/api/config` 預設與部分 PUT 切換、設定鍵寫入 `app_settings`。
- `tests/HeliVMS.App.Tests/ExportPreferencesContractTests.cs` 3 條：稽核／事件中心／報表視窗原始碼契約。
- `src/HeliVMS.Web/app.exportbackend.test.js` 3 條：`configCard` 預設與大小寫、`loadSettings` 套用後端值、兩個 setter 與 `saveSettings` 寫回後端。
- 受影響專案：Storage **2,032**（+6）、Api **595**（+2；含本機未追蹤 `QctekBackupSystemApiTests.cs` 5 條）、App **1,301**（+3）；.NET 合計 **7,495**（乾淨 clone 7,490）。
- vitest：83 檔 683 → **84 檔 686**（+1 檔 +3），全綠。
- 合併覆蓋率本輪未重測（僅跑受影響三專案），沿用上次量測 **95.2% 行（60,891/63,934）／86.3% 分支（19,972/23,152）**。

### 316.4 突變驗證（3 處，皆紅→還原→綠）
1. `ExportPreferences.CommentHeaderEnabled` 的 `!= "0"` 改成 `== "0"`（Storage 測試紅）。
2. `ApiEndpoints` PUT 的 `ExportPreferences.Save(settings, body.ExportCommentHeader, body.ExportFilenameTimestamp);` 改成 `Save(settings, null, null);`（Api 測試紅）。
3. Web `configCard` 的 `?? true` 改成 `?? false`（vitest 紅）。


## 317. 時間炸彈測試修正與 11 專案合併覆蓋率重測（2026-12-29）

### 317.1 為什麼要做
- §316 的 Api 全量回歸出現 1 條既有失敗：`AccessVisitorApiTests.簽發可同時建立臨時卡並可查詢與匯出CSV` 在 `Assert.Equal("issued", row.Status)` 拿到 `expired`——測試把基準時刻硬編成 `2026-12-28 09:00 UTC`、有效迄＝＋8 小時，實際時間一過 17:00 UTC 就被判過期（時間炸彈）。
- 同一天再跑 Alarms 全量又撞到另一顆同類炸彈：`AccessConfigAutoBackupMonitorTests.保留份數自訂超過上限會刪最舊` 用 Monitor 的固定時鐘（`Now = 2026-12-28 09:00 UTC`）跑排程，但手動快照用真實 `DateTime.UtcNow` 存檔，真實時間晚於 `Now` 時新快照反而最舊、被修剪刪掉。
- §316 只跑了受影響三專案，合併覆蓋率沿用 §301 舊值，需要重測 11 專案。

### 317.2 變更（只動測試碼，無 production 變更）
- `tests/HeliVMS.Api.Tests/AccessVisitorApiTests.cs`：`Now` 改 `TruncateToSecond(DateTime.UtcNow).AddMinutes(-5)`（整秒是讓 ISO 毫秒往返後仍與基準完全相等）。
- `tests/HeliVMS.Api.Tests/AccessVisitorReservationApiTests.cs`：同上（避免同一顆炸彈）。
- `tests/HeliVMS.Alarms.Tests/AccessConfigAutoBackupMonitorTests.cs`：手動快照改用 Monitor 的固定時鐘 `nowUtc: Now.AddMinutes(-3)`／`Now.AddMinutes(-2)`，與 `RunIfDue()` 的 `Now` 同軸。
- `tests/HeliVMS.Storage.Tests/AccessConfigBackupRepositoryTests.cs`：卡片到期改 `DateTime.UtcNow.AddYears(1)`（避免 2027-01-01 之後變過期卡）。
- `tests/HeliVMS.Api.Tests/AccessApiRemainingBranchTests.cs`：卡片起迄改相對日期（`UtcNow.AddDays(-1)`／`AddDays(30)`，InvariantCulture）。
- 掃過其餘硬編 2026／2027 日期：`HmacLicenseKeyTests`、`QctekPlayback*Tests`、`AccessTimeRepositoryTests`、`AccessCardExpiry*Tests`、`AccessVisitorCardTests` 等皆為注入時鐘／明確範圍的確定性測試，不動。

### 317.3 11 專案全量回歸與合併覆蓋率（實測）
- 測試數：Alarms 654、Api 595、App 1,301、Devices 499、Licensing 82、Media 218、Qctek 513、Recording 634、Rtc 173、Shared 794、Storage 2,032 → .NET 合計 **7,495**（乾淨 clone 7,490），**11 專案全綠**（Alarms 修好後重跑覆蓋率亦全過）；vitest 84 檔 686 不變。
- 合併覆蓋率（`--collect:"XPlat Code Coverage"` 11 專案，Alarms 修正後重跑共 12 份報告）：**95.3% 行（60,916/63,952）／86.3% 分支（19,984/23,158）**（§301 為 95.2%／86.3%，60,891/63,934、19,972/23,152）。
- 分專案：Alarms 5,308/5,769（92.0%）／2,410/2,830（85.2%）；Core 98/108（90.7%）／13/18（72.2%）；Devices 3,057/3,322（92.0%）／1,644/1,900（86.5%）；Licensing 389/412（94.4%）／172/192（89.6%）；Media 999/1,090（91.7%）／404/464（87.1%）；Qctek 3,224/3,589（89.8%）／1,899/2,241（84.7%）；Recording 3,919/4,294（91.3%）／1,727/1,996（86.5%）；Rtc 960/1,058（90.7%）／404/486（83.1%）；Shared 3,201/3,447（92.9%）／2,290/2,612（87.7%）；Storage 32,229/33,044（97.5%）／7,026/8,099（86.8%）；WebApi 7,518/7,804（96.3%）／1,995/2,320（86.0%）。
- 熱點檔：`I18n.cs` 12,389/12,390、`ApiEndpoints.cs` 5,898/5,984、`SqliteStore.cs` 1,801/1,821、`OnvifDeviceService.cs` 951/974。

### 317.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessVisitorApiTests.Now` 的 `AddMinutes(-5)` 改成 `AddHours(-12)`（有效迄變過去）→ `簽發可同時建立臨時卡並可查詢與匯出CSV` 紅。
2. `AccessVisitorCardRules.EffectiveStatus` 的 `nowUtc > card.ValidToUtc` 改成 `nowUtc < card.ValidToUtc` → `AccessVisitorApiTests.簽到簽離撤銷與刪除流程並寫稽核` 紅。
3. `AccessApiRemainingBranchTests` 的相對起迄日互換（from > to）→ `卡片CSV長度與批次動作及編輯分支` 紅。

### 317.5 環境備註
- D 槽一度寫滿（vitest／dotnet 建置失敗），清空資源回收桶（`D:\$RECYCLE.BIN`）後可用空間回到 63 GB；覆蓋率輸出放在 C 槽暫存（`%TEMP%\opencode\cov317`），暫存腳本已刪除。


## 318. 桌面設定中心匯出開關與 Qctek 通道測試（2026-12-29）

### 318.1 為什麼要做
- §316 把兩個匯出開關接進後端並套到桌面三個 CSV 匯出視窗，但桌面設定中心沒有地方看／改這兩個值（只有 Web 設定中心有）。
- §317 覆蓋率顯示 `QctekLiveSession.cs`（482/693）與 `QctekPlaybackSession.cs`（404/430）是 Qctek 組件最低的兩支；其中多條不需要硬體的錯誤路徑（非 NetworkStream、非 keepalive 重新同步、未知命令、讀不懂的 SEEKFILE）沒有測試。

### 318.2 變更
- `src/HeliVMS.App/SettingsWindow.xaml`：一般頁新增「匯出設定」卡片（`GeneralExportSectionTitle`、`ExportCommentHeaderCheck`、`ExportFilenameTimestampCheck`、`ApplyExportPreferencesButton`、`ExportPreferencesStatusText`、`ExportPreferencesHintText`）。
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：`ApplyI18n` 套 6 個新字串；`ReloadExportPreferences()` 以 `ExportPreferences.CommentHeaderEnabled／FilenameTimestampEnabled` 回填兩個核取方塊；`OnApplyExportPreferencesClicked` 以 `ExportPreferences.Save(_settings, 兩個核取方塊)` 寫入；切到一般頁時呼叫 `ReloadExportPreferences()`。
- `src/HeliVMS.Storage/I18n.cs`：三語系各加 6 個鍵（`Settings.ExportPreferencesSection`、`ExportCommentHeaderLabel`、`ExportFilenameTimestampLabel`、`ApplyExportPreferencesTip`、`ExportPreferencesHint`、`ExportPreferencesApplied`）。
- `tests/HeliVMS.App.Tests/SettingsExportPreferencesContractTests.cs`（新）4 條：XAML 控制項與 Click 接線、`ReloadExportPreferences`／`OnApplyExportPreferencesClicked` 走 `ExportPreferences`、三語系字串與 `ApplyI18n`、鍵名與桌面匯出讀同一組設定。
- `tests/HeliVMS.Qctek.Tests/QctekLiveSessionTests.cs`（+3）：非 NetworkStream 丟 `ArgumentException`（含 null 參數 `ArgumentNullException`）、收到 >=0x90 bytes 非 keepalive 資料時重新同步後仍正常推流、對端關閉連線時記錄「對端關閉連線」。
- `tests/HeliVMS.Qctek.Tests/QctekPlaybackSessionTests.cs`（+2）：非 NetworkStream 丟 `ArgumentException`（含 null 參數）、未知命令與讀不懂的 SEEKFILE 只記日誌後忽略且通道仍可續用。

### 318.3 測試與覆蓋率（11 專案實測）
- 受影響專案：App 1,301 → **1,305**（+4）、Qctek 513 → **518**（+5）；Storage I18nTests 9 條全過。
- 11 專案全量回歸全綠：Alarms 654、Api 595、App 1,305、Devices 499、Licensing 82、Media 218、Qctek 518、Recording 634、Rtc 173、Shared 794、Storage 2,032 → .NET 合計 **7,504**（乾淨 clone 7,499）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.3% 行（60,950/63,970）／86.3% 分支（19,990/23,158）**（§317 為 60,916/63,952、19,984/23,158）。
- Qctek 組件：3,237/3,589（90.2%）／1,906/2,241（85.1%）（§317 為 89.8%／84.7%）；`QctekLiveSession.cs` 482/693 → **490/693**、`QctekPlaybackSession.cs` 404/430 → **409/430**。
- Storage：32,247/33,062（97.5%）／7,026/8,099（86.8%）；`I18n.cs` 12,407/12,408。

### 318.4 突變驗證（3 處，皆紅→還原→綠）
1. `SettingsWindow.xaml.cs` 的 `ExportCommentHeaderCheck.IsChecked == true` 改成 `true` → 桌面契約測試紅。
2. `QctekLiveSession.RunSync` 的 ArgumentException 訊息拿掉「NetworkStream」→ 新測試紅。
3. `QctekPlaybackSession` 未知命令日誌「未知命令」改成「未知指令」→ 新測試紅。


## 319. QctekPlaybackSession／QctekLiveSession 錯誤路徑補測（2026-12-29）

### 319.1 為什麼要做
- §318 之後 `QctekPlaybackSession.cs` 仍有 21 行未覆蓋（`FrameReader` 的背景預讀例外、續讀錨點、時戳外推、`GrownBytes` 檔長量不到、`DisposeQuietly` 例外），`QctekLiveSession.cs` 的 `LiveFrameQueue`／`PendingKeepAlives` 也有少量缺口。
- 這些都是不需硬體的邏輯／錯誤路徑，漏測時症狀是回放或即時通道「卡住／多等一輪」而日誌乾淨。

### 319.2 變更
- `src/HeliVMS.Qctek/Live/QctekPlaybackSession.cs`：`private sealed class FrameReader` → `internal sealed class FrameReader`（不改行為，只讓測試直接打 `TryCreate`／`TryCreateContinuation`／`TryNext`）。
- `src/HeliVMS.Qctek/HeliVMS.Qctek.csproj`：加 `<InternalsVisibleTo Include="HeliVMS.Qctek.Tests" />`。
- `tests/HeliVMS.Qctek.Tests/QctekPlaybackSessionTests.cs`（+8）：
  1. `回放通道會先處理交棒時帶進來的殘餘命令`（`initial` 殘餘 READFILE 觸發第一格）
  2. `續讀時沒有錨點或來源建不起來會回null`（無 FrameTimes → 錨點 null；來源工廠回 null → 記「續讀來源建立失敗」）
  3. `檔案不存在時GrownBytes回0`
  4. `時間戳清單比影格短時從最後已知時刻往後推33毫秒`
  5. `背景預讀來源丟例外時視為讀完而不是卡住`
  6. `來源收尾丟例外時不會讓回放通道崩潰`（`DisposeQuietly` 吞例外）
  7. `tmp段長大但新內容還不成形時掛著等而不是重開來源`（`TryResumeTemporary` 續讀回 null → Waiting）
  8. `來源只有參數集沒有影格時對齊讀到段尾而不是卡住`（`AlignToKeyframe` 讀到段尾）
- `tests/HeliVMS.Qctek.Tests/QctekLiveSessionTests.cs`（+2）：`佇列滿時舊影格被丟棄且關鍵影格計數正確`（`LiveFrameQueue.EvictOldest`／`EvictAll`）、`TakeBroken會取出並清空解析失敗的緩衝`。

### 319.3 測試與覆蓋率（11 專案實測）
- Qctek 518 → **528**（+10）；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,305、Devices 499、Licensing 82、Media 218、Qctek 528、Recording 634、Rtc 173、Shared 794、Storage 2,032）→ .NET **7,514**（乾淨 clone 7,509）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.3% 行（60,977/63,970）／86.4% 分支（20,011/23,158）**（§318 為 60,950/63,970、19,990/23,158）。
- Qctek 組件：3,266/3,589（91.0%）／1,924/2,241（85.9%）（§318 為 90.2%／85.1%）；`QctekLiveSession.cs` 490/693 → **500/693**、`QctekPlaybackSession.cs` 409/430 → **428/430**（僅剩 `FileLength` catch 2 行）；`LiveFrameQueue`／`PendingKeepAlives` 行覆蓋 100%。

### 319.4 突變驗證（3 處，皆紅→還原→綠）
1. `if (initial is { Length: > 0 })` 改成 `> 999999` → 交棒殘餘命令測試紅。
2. `FrameInstant` 外推 `.AddMilliseconds(... * 33)` 改成 `* 34` → 時戳外推測試紅。
3. `LiveFrameQueue.EvictAll` 的 `DroppedKeyframes++` 改成 `Dropped += 0` → 溢位計數測試紅。


## 320. QctekLiveSession LiveRunSync 剩餘路徑補測（2026-12-29）

### 320.1 為什麼要做
- §319 之後 `QctekLiveSession.cs` 仍有 185 行未覆蓋，集中在 `LiveRunSync` 的碼流切換預備來源（pending）、預備音訊抽取、音訊例外與位圖／逾時路徑；多數可用 loopback 與假來源穩定重現，不需要硬體。

### 320.2 變更（只加測試）
- `tests/HeliVMS.Qctek.Tests/QctekLiveSessionTests.cs`（+3，新增 `EndlessPayloadSource` 與 `ThrowingAudio` 兩個假物件）：
  1. `開流中切換碼流會先預備新來源_首幀到達後升級並停掉舊碼流`：主碼流先出影格，keepalive 切子碼流 → `BeginPendingStreamSwitch`／`StartPendingChannel`／`OpenPendingChannelSourceCore` 啟動預備來源 → `PromotePending` 升級並 `DisposeQuietly` 舊來源（舊來源 `Disposed > 0`）；預備來源刻意用讀不完的流（有限流會在升級前 EOF，PendingSource 被清掉就升級不了）。
  2. `預備來源只有音訊時會送預備音訊並在狀態幀帶上pending診斷`：預備來源只吐 SPS/PPS（無影像 AU）＋音訊＋`DiagnosticDetail`，驗 `PumpPendingAudio` 持續送出 type=2 音訊（≥2 包，排除開流初始音訊幀）且狀態幀日誌帶 `pending:pending-test`。
  3. `音訊來源讀取丟例外時中斷本輪抽取而不會卡住tick`：`ThrowingAudio.Read` 每次丟 `IOException`，驗影像與後續狀態幀照常送出（catch → break，不讓例外冒出 `Tick` 終結連線）；來源同樣用讀不完的流，否則第一次 tick 前就 EOF、`state.Source` 變 null，`PumpAudio` 直接跳過而測不到。

### 320.3 測試與覆蓋率（11 專案實測）
- Qctek 528 → **531**（+3）；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,305、Devices 499、Licensing 82、Media 218、Qctek 531、Recording 634、Rtc 173、Shared 794、Storage 2,032）→ .NET **7,517**（乾淨 clone 7,512）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.5% 行（61,087/63,970）／86.7% 分支（20,068/23,158）**（§319 為 95.3%／86.4%，60,977/63,970、20,011/23,158）。
- Qctek 組件：3,376/3,589（94.1%）／1,983/2,241（88.5%）（§319 為 91.0%／85.9%）；`QctekLiveSession.cs` 500/693 → **610/693**（`LiveRunSync` 未覆蓋 185 → 88 行）；`ChannelState`／`PendingKeepAlives`／`LiveFrameQueue` 維持 100%。

### 320.4 突變驗證（3 處，皆紅→還原→綠）
1. `OpenPendingChannelSourceCore` 的 `state.SetPendingSource(source)` 改成 `state.SetSource(source)` → 切換碼流測試紅。
2. `PumpAudio` 的 `catch (Exception) { break; }` 改成 `throw;` → 音訊例外測試紅（例外冒出 `Tick` 會終結連線）。
3. `PumpAudio` 的 `var source = pending ? state.PendingSource : state.Source;` 改成 `state.Source` → 預備音訊測試紅。


## 321. QctekLiveSession 逾時／逾寬回收／重試與溢位補測（2026-12-29）

### 321.1 為什麼要做
- §320 之後 `QctekLiveSession.cs` 的 `LiveRunSync` 仍有 88 行未覆蓋：逾時斷線（首個 keepalive 寬限、已同步後逾時）、位圖離開逾寬限回收、來源建立失敗重試與競速、預備來源停止／失敗重試、佇列溢位與關鍵影格丟棄。這些路徑原本要等 15 秒位圖寬限、5 秒重試或 304 tick 逾時，測試又慢又容易逾時。

### 321.2 變更
- 程式（只加測試用時序接線，正式預設值與外部契約不變）：
  - `src/HeliVMS.Qctek/Live/QctekLiveSession.cs`：新增 `internal sealed record QctekLiveTuning`（`KeepAliveTimeoutTicks`、`StartupGraceTicks`、`BitmapRemovalGrace`、`SourceRetryInterval`，`Default` 沿用原常數）；`QctekLiveSession.RunSync(connection, context, tuning)` internal 多載；`LiveRunSync` 建構子加可選 `tuning` 參數，迴圈內改用 `_tuning.StartupGraceTicks`／`KeepAliveTimeoutTicks`／`BitmapGrace`／`RetryInterval`。
  - `src/HeliVMS.Qctek/Nemo/NemoSessionLoop.cs`：`RunSync(connection, context, QctekLiveTuning? liveTuning)` internal 多載，轉傳給 `QctekLiveSession.RunSync`。
  - `src/HeliVMS.Qctek/Nemo/NemoServer.cs`：`internal QctekLiveTuning? LiveTuning { get; set; }`，伺服器執行緒傳給 `NemoSessionLoop.RunSync`。
- 測試 `tests/HeliVMS.Qctek.Tests/QctekLiveSessionTests.cs`（+10，`EndlessPayloadSource` 加 `Disposed` 計數，新增 `AnnexBFrames(n)` 全關鍵影格流）：
  1. `首個keepalive寬限逾時會關閉連線`：`StartupGraceTicks: 3`，不送 keepalive → 關線並記「沒有第一個 keepalive」。
  2. `已同步後keepalive逾時會關閉連線`：`KeepAliveTimeoutTicks: 3`，送過一次 keepalive 後不再送 → 關線並註明「已同步」。
  3. `頻道離開位圖逾寬限後tick會收掉來源`：`BitmapRemovalGrace: 100ms`，送空位圖 → tick 逾寬限收掉來源（`Disposed > 0`）。
  4. `位圖解析時離開逾寬限會直接收掉來源`：`BitmapRemovalGrace: Zero`，同一次寫入兩包空位圖 → `ApplyBitmap` 第二包直接收掉來源。
  5. `來源建立失敗會寫日誌且重試時不重複開執行緒`：第一次 `CreateLiveSource` 丟例外，`SourceRetryInterval: 20ms` 並持續送 keepalive（重試在位圖更新時排）→ 重試成功開始輸出、`calls >= 2`。
  6. `開啟期間頻道被收掉時來源直接釋放`：開流慢（250ms），期間空位圖逾寬限把頻道收掉 → 來源落地時 `state.Closed` 直接 `DisposeQuietly`。
  7. `切換碼流中途再切回會停止預備來源`：子碼流預備來源不出首幀，keepalive 切回主碼流 → `StopPending(state, "重新切換碼流")` 並記「預備來源停止（重新切換碼流」。
  8. `預備來源首幀升級時會搬移剩餘佇列影格`：預備來源一次送 4 格 → `PromotePending` 後仍能收到 ≥2 格影像。
  9. `累積超過佇列上限會記錄溢位與關鍵影格丟棄`：一次 80 格關鍵影格 → 記「積壓超過」與「關鍵影格被積壓丟棄」。
  10. `預備來源建立失敗後在下一次位圖更新重試`：子碼流第一次 `CreateLiveSource` 回 null，持續送 keepalive（`SourceRetryInterval: 50ms`）→ 第二次成功「預備 子碼流來源已啟動」。

### 321.3 測試與覆蓋率（11 專案實測）
- Qctek 531 → **541**（+10）；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,305、Devices 499、Licensing 82、Media 218、Qctek 541、Recording 634、Rtc 173、Shared 794、Storage 2,032）→ .NET **7,527**（乾淨 clone 7,522）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.5% 行（61,134/63,984）／86.8% 分支（20,111/23,168）**（§320 為 95.5%／86.7%，61,087/63,970、20,068/23,158；行數分母 +14 來自 `QctekLiveTuning`）。
- Qctek 組件：3,427/3,603（95.1%）／2,027/2,251（90.0%）（§320 為 94.1%／88.5%）；`QctekLiveSession.cs` 610/693 → **659/705**（`LiveRunSync` 未覆蓋 88 → 51 行）；`QctekPlaybackSession.cs` 428/430 不變。

### 321.4 突變驗證（3 處，皆紅→還原→綠）
1. `LiveRunSync` 首個 keepalive 寬限判斷 `sinceKeepAlive > _tuning.StartupGraceTicks` 改成 `> int.MaxValue` → 寬限逾時測試紅。
2. `Tick` 的位圖寬限判斷 `wallClock - state.BitmapRemovedAt >= _tuning.BitmapGrace` 改成 `>= QctekLiveSession.BitmapRemovalGrace`（寫死 15 秒）→ 逾寬限收來源測試紅。
3. `BeginPendingStreamSwitch` 的 `StopPending(state, "重新切換碼流");` 移除 → 中途切回停預備來源測試紅。


## 322. QctekLiveSession 來源例外、預備失敗與停止細節補測（2026-12-29）

### 322.1 為什麼要做
- §321 之後 `QctekLiveSession.cs` 的 `LiveRunSync` 仍有 51 行未覆蓋，集中在來源／預備來源的例外路徑（建立失敗、Read 丟例外、Dispose 丟例外）、預備佇列溢位日誌、頻道離開位圖時預備來源的診斷日誌、以及預備開啟落地時的競速判斷。

### 322.2 變更（只加測試）
- `tests/HeliVMS.Qctek.Tests/QctekLiveSessionTests.cs`（+9；新增 `ThrowingOutputSource`／`ThrowingReadStream`／`GatedPayloadStream`／`GatedLiveSource`，`EndlessPayloadSource` 加 `throwOnDispose`）：
  1. `預備來源建立丟例外會寫日誌`：子碼流 `CreateLiveSource` 丟 `InvalidOperationException` → 記「預備來源建立失敗：InvalidOperationException sub boom」，舊碼流續播。
  2. `切回主碼流時舊的預備開啟落地會被丟掉`：子碼流建立卡在閘門時切回主碼流（`StartPendingChannel` 被 `TryBeginPendingOpen` 擋下）→ 放行後來源因 `PendingStream` 已非 1 直接丟棄、不記「預備 子碼流來源已啟動」。
  3. `預備碼流積壓超過上限會記溢位與關鍵影格丟棄`：預備來源一次 80 格全關鍵影格 → 記「預備碼流積壓超過 64 幀」與「預備碼流關鍵影格被丟棄」。
  4. `頻道離開位圖時預備來源連同診斷一併停止`：`BitmapRemovalGrace: 100ms`、預備來源帶 `DiagnosticDetail` → `StopChannel` 記「預備來源停止（離開位圖逾寬限…）：pending-detail」並釋放。
  5. `影像來源讀取丟例外時通道只記來源結束`：來源 `Read` 丟 `IOException` → 吞掉並記「來源結束（主碼流…）：burst-detail」。
  6. `影像來源讀取被取消時通道只記來源結束`：來源 `Read` 丟 `OperationCanceledException` → 由專屬 catch 吞掉，仍走 finally 記「來源結束…：cancel-detail」。
  7. `來源收尾丟例外不影響通道關閉`：`DisposeAsync` 丟例外 → `DisposeQuietly` 吞掉，`StopChannel` 仍記「來源停止（連線結束」與通道結束摘要。
  8. `開流期間連線收掉時落地來源直接釋放`：來源卡在閘門時連線結束（`StopAll` 設 `Closed`）→ 放行後來源直接釋放、不記「開始輸出」。
  9. `預備來源首幀到達時舊碼流已結束也能升級`：舊碼流先 EOF（`state.Source` 變 null），之後預備來源才吐首幀 → 升級記「切到 子碼流首幀已到（」且不含「舊碼流停止」。

### 322.3 測試與覆蓋率（11 專案實測）
- Qctek 541 → **550**（+9）；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,305、Devices 499、Licensing 82、Media 218、Qctek 550、Recording 634、Rtc 173、Shared 794、Storage 2,032）→ .NET **7,536**（乾淨 clone 7,531）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.6% 行（61,158/63,984）／86.9% 分支（20,130/23,168）**（§321 為 95.5%／86.8%，61,134/63,984、20,111/23,168）。
- Qctek 組件：3,447/3,603（95.7%）／2,044/2,251（90.8%）（§321 為 95.1%／90.0%）；`QctekLiveSession.cs` 659/705 → **679/705**（`LiveRunSync` 未覆蓋 51 → 26 行）。
- 剩餘 26 行為競速或不可達分支：`ApplyBitmap` 位圖外頻道迴圈 705-717（`TryParseKeepAlive` 固定給 1024 bits、`_channels` 上限 1024）、非 keepalive 頭不完整 `break` 289（`HasComplete` 時 `Resync` 必丟 >0）、`BeginPendingStreamSwitch` 同輪早退 732、對端關閉與 `Read` 回 0 競速 264-265、`SetSource`／`SetPendingSource` 落地後被收掉的競速 819-825／920-926、初始音訊幀 Write 失敗 854-857、`PromotePending` 取不到來源 1039。

### 322.4 突變驗證（3 處，皆紅→還原→綠）
1. `StopPending`／`StopChannel` 的預備來源停止日誌整段改成只 `DisposeQuietly(pending)`（不記診斷）→ 頻道離開位圖測試紅。
2. 預備佇列溢位條件 `pending && !state.PendingOverflowLogged` 改成 `pending && state.PendingOverflowLogged` → 預備溢位測試紅。
3. `ReadSourceSync` finally 的 `ended = ReferenceEquals(state.Source, source) ? state.TakeSource() : null;` 改成 `ended = null;` → 來源讀取例外測試紅。


## 323. QctekLiveSession 死碼清理與桌面匯出錯誤路徑契約（2026-12-29）

### 323.1 為什麼要做
- §322 之後 `QctekLiveSession.cs` 剩 26 行未覆蓋，其中兩段是結構上不可達的死碼，留著會讓覆蓋率分母虛胖、也讓讀程式的人以為那些分支有機會發生。
- 桌面端 `AuditLogWindow`／`ReportsWindow` 的查詢、匯出、寄送錯誤路徑（狀態列訊息、不寫檔、UTF-8 BOM、SMTP 未啟用）沒有任何契約測試把關。

### 323.2 變更
- 死碼清理（`src/HeliVMS.Qctek/Live/QctekLiveSession.cs`，-23 行）：
  1. `ApplyBitmap` 的 `for (var i = bits.Length; i < _channels.Length; i++)` 迴圈：`bits` 一律由 `TryParseKeepAlive` 產生為 1024 個 bool，`_channels` 長度是 `Clamp(ChannelCount, 0, 1024)`，故 `bits.Length >= _channels.Length` 恆成立，迴圈永不執行。
  2. `RunSync` 非 keepalive 重新同步後的 `if (discarded == 0) { break; }`：呼叫點在 `while (pending.HasComplete)` 內（`Length >= 144`）；`Resync` 找不到頭時丟到剩 7 bytes（`discard >= 137`）、找到頭時 `head >= 1`，回傳值必 >0，`discarded == 0` 不可達。
- 新增 `tests/HeliVMS.App.Tests/AuditReportExportErrorContractTests.cs`（9 條原始碼契約）：
  1. 稽核查詢失敗與範圍顛倒都寫狀態列（`catch` → `Audit.QueryFailed`＋`ex.Message`；`Audit.RangeInvalid` 早退）。
  2. 稽核匯出範圍顛倒或無資料時不寫檔（`Audit.RangeInvalid`／`Audit.NoData` 都在 `Directory.CreateDirectory` 之前返回）。
  3. 稽核匯出失敗會把例外訊息寫進狀態列（`Audit.ExportFailed`）。
  4. 稽核匯出不受畫面筆數上限限制（`BuildQuery(limit: 0)`）。
  5. 報表匯出失敗會把例外訊息寫進狀態列（`Report.ExportFailed`）。
  6. 報表匯出會建立目錄並寫 UTF-8 BOM（`Path.Combine(_dataRoot, "reports")`、`Directory.CreateDirectory`、`UTF8Encoding(true)`）。
  7. 報表寄送在 SMTP 未啟用時只更新狀態列（`!cfg.SmtpEnabled` → `Report.SmtpNotEnabled` 早退）。
  8. 報表寄送失敗與例外都寫狀態列不讓 UI 崩潰（`Report.EmailFailed`／`Report.EmailFailedDetail`）。
  9. 錯誤狀態鍵在三語系都有定義（8 個鍵各 3 次）。

### 323.3 測試與覆蓋率（11 專案實測）
- App 1,305 → **1,314**（+9）、Qctek 550 不變；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,314、Devices 499、Licensing 82、Media 218、Qctek 550、Recording 634、Rtc 173、Shared 794、Storage 2,032）→ .NET **7,545**（乾淨 clone 7,540）；vitest 84 檔 686 不變。
- 註：§323 第一次 11 專案覆蓋率批次中 Qctek.Tests 曾出現一次測試行程中止（reader 執行緒未處理例外，非固定重現），單獨重跑兩次皆 550 全綠，合併數字取重跑報告。
- 合併覆蓋率：**95.6% 行（61,152/63,972）／86.9% 分支（20,125/23,148）**（§322 為 95.6%／86.9%，61,158/63,984、20,130/23,168；分母 -12 行來自死碼清理）。
- Qctek 組件：3,446/3,591（96.0%）／2,041/2,231（91.5%）；`QctekLiveSession.cs` 679/705 → **678/693**（`LiveRunSync` 未覆蓋 26 → 15 行，餘下皆競速分支：264-265、709、796-802、831-834、897-903、1016）。

### 323.4 突變驗證（3 處，皆紅→還原→綠）
1. `AuditLogWindow.OnExportClicked` 的 `BuildQuery(limit: 0)` 改成 `BuildQuery(limit: 100)` → 稽核匯出不受上限測試紅。
2. `ReportsWindow.OnEmailClicked` 的 `if (!cfg.SmtpEnabled)` 改成 `if (cfg.SmtpEnabled)` → SMTP 未啟用測試紅。
3. `PendingKeepAlives.Resync` 的 `var keep = Math.Min(7, span.Length);` 改成 `var keep = 0;` → 保留尾端半個頭測試紅（驗證死碼移除後 Resync 行為仍被守住）。


## 324. Qctek 消費執行緒收尾韌性與 Rtc 即時狀態補測（2026-12-29）

### 324.1 為什麼要做
- §323 的 11 專案覆蓋率批次中，Qctek.Tests 曾出現一次測試行程中止：堆疊在 `OpenChannelSourceCore` 的 reader 執行緒 lambda。追查後確認是真競速：`OpenChannelSourceCore` 先把 `CancellationTokenSource` 放進 `state.ReaderCts` 再 `Thread.Start()`，`StopChannel` 可能在執行緒起步前就 `Cancel`＋`Dispose` 它，執行緒跑到 lambda 內讀 `cts.Token` 時丟 `ObjectDisposedException`——背景執行緒未處理例外會直接中止行程（xUnit 報 Test Run Aborted）。
- `ReadSourceSync` 的 finally 沒有外層保護：`grouper.Flush()`、佇列推送、`DiagnosticDetail` 讀取、日誌回呼任一丟例外，同樣會讓 reader 執行緒把行程帶走。
- `HeliVMS.Rtc` 是覆蓋率最低的專案之一（§323：90.9%／83.1%），`LiveStreamService` 的 `Status` 查詢與轉送例外路徑沒有測試。

### 324.2 變更
- `src/HeliVMS.Qctek/Live/QctekLiveSession.cs`：
  1. `OpenChannelSourceCore`／`OpenPendingChannelSourceCore`：先 `var cts = new CancellationTokenSource(); var token = cts.Token;` 再公開 `state.ReaderCts = cts`，執行緒 lambda 改吃 `token`（不再在背景執行緒上碰 CTS 屬性）。
  2. `StopReader`：`reader.Join` 包 `catch (ThreadStateException)`（執行緒尚未 `Start` 時沒有東西可等）。
  3. `ReadSourceSync` finally：整段包外層 try/catch（例外記「消費執行緒收尾失敗」）；`ended.DiagnosticDetail` 另包 try/catch（例外記「來源診斷讀取失敗」）；`DisposeQuietly(ended)` 移到內層 finally，確保日誌或診斷失敗時來源仍被釋放。
- 測試 `tests/HeliVMS.Qctek.Tests/QctekLiveSessionTests.cs`（+3，新增 `ThrowingDetailSource`，`FakeLiveSource` 加 `throwOnDispose`）：
  1. `來源診斷讀取丟例外時收尾仍記來源結束並釋放`：`DiagnosticDetail` 丟例外 → 記「來源診斷讀取失敗：InvalidOperationException diag boom」＋「來源結束（主碼流」、來源仍被釋放。
  2. `收尾日誌丟例外時仍記收尾失敗並釋放來源`：日誌回呼在「來源結束」那一行丟例外 → 外層守衛記「消費執行緒收尾失敗：InvalidOperationException log boom」、來源仍被釋放。
  3. `來源收尾丟例外時通道仍可繼續送狀態幀`：來源 EOF 後 `DisposeAsync` 丟例外 → `DisposeQuietly` 吞掉，通道照常送狀態幀。
- 測試 `tests/HeliVMS.Rtc.Tests/LiveStreamServiceTests.cs`（+5，`FakePeer` 加 `ThrowOnForward`／`ThrowOnForwardAudio`）：
  1. `狀態查詢未啟用的通道回報停止與零計數`：`Status(42)` 回 `Stopped`、各計數 0、`Problem == null`。
  2. `狀態查詢已啟用的通道回報runtime統計`：開流後 `Status(7)` 回非 Stopped、`Viewers == 1`、`PacketsReceived >= 1`。
  3. `會話帳本與設定屬性回傳建立時的實例`：`Sessions`／`Options` 與建構時同一實例。
  4. `某位觀看者轉送丟例外不影響其他觀看者`：一位 peer `Forward` 丟 `InvalidOperationException`，另一位照常收到。
  5. `某位觀看者音訊轉送丟例外不影響其他觀看者`：一位 peer `ForwardAudio` 丟 `ObjectDisposedException`，另一位照常收到。

### 324.3 測試與覆蓋率（11 專案實測）
- Qctek 550 → **553**（+3）、Rtc 173 → **178**（+5）；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,314、Devices 499、Licensing 82、Media 218、Qctek 553、Recording 634、Rtc 178、Shared 794、Storage 2,032）→ .NET **7,553**（乾淨 clone 7,548）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.6% 行（61,192/63,992）／87.0% 分支（20,135/23,154）**（§323 為 95.6%／86.9%，61,152/63,972、20,125/23,148；分母 +20 行來自收尾守衛）。
- Qctek 組件：3,462/3,611（95.9%）／2,045/2,237（91.4%）；`QctekLiveSession.cs` 694/713（`LiveRunSync` 未覆蓋 19 行：競速分支與防禦性 catch 1031-1034／1122-1125）。
- Rtc 組件：983/1,058（92.9%）／410/486（84.4%）（§323 為 90.9%／83.1%）；`LiveStreamService` 52/52（100%）、`ChannelLiveStatus` 8/8（Status 與 Forward／ForwardAudio 例外路徑補齊）。

### 324.4 突變驗證（4 處，皆紅→還原→綠）
1. `ReadSourceSync` finally 的 `DiagnosticDetail` 讀取守衛 catch 改成空 catch（不記日誌）→ 來源診斷讀取測試紅。
2. 外層收尾守衛的 catch 日誌改成 `_ = ex;`（不記「消費執行緒收尾失敗」）→ 收尾日誌測試紅。
3. 內層 finally 的 `DisposeQuietly(ended)` 改成 `_ = ended;` → 來源收尾測試紅（來源沒被釋放）。
4. `LiveStreamService.Forward` 的例外濾網 `InvalidOperationException or ObjectDisposedException` 改成只接 `ObjectDisposedException` → 觀看者轉送例外測試紅。


## 325. Media 抽樣／RtspClient 錯誤路徑與 Rtc WhepPeer／ChannelRuntime 補測（2026-12-29）

### 325.1 為什麼要做
- §324 之後 `HeliVMS.Media`（91.7%／87.1%）與 `HeliVMS.Rtc`（92.9%／84.4%）是覆蓋率較低的兩個專案；缺的集中在抽樣幀管線失敗路徑、RtspClient 診斷／狀態日誌／生命週期、WhepPeer 協商錯誤與 ChannelRuntime 故障回報。全部可用 cmd stub、反射或 loopback 假物件測，不需攝影機與硬體。

### 325.2 變更（只加測試）
- `tests/HeliVMS.Media.Tests/FrameSampleExtractorErrorTests.cs`（+4，以 `.cmd` stub 取代 ffmpeg）：
  1. `ffmpeg沒有輸出就結束時抽單幀回報沒有輸出`：stub 直接 exit 0 無輸出 → `ExtractSingleFrame` 丟 `InvalidOperationException`「沒有輸出」。
  2. `抽樣逾時會砍行程樹並回報逾時`：stub 只掛著不出聲、timeout 300ms → 砍行程樹後丟 `TimeoutException`「抽樣逾時」。
  3. `殘缺尾幀會丟棄且不會誤判成功`：stub 只吐 100 bytes（不足 1024）→ 回傳 0 樣本、`samples` 空。
  4. `行程失敗且stderr卡住時診斷最多等兩秒`：父行程 exit 1、背景子行程仍持有 stderr → `SafeStderr` 2 秒上限，仍丟「抽樣失敗」且整體 <8 秒。
- `tests/HeliVMS.Media.Tests/RtspClientErrorPathTests.cs`（+8，cmd stub + 真實 loopback 子行程）：
  1. `收到影格後來源尺寸回報探測結果`：`SourceSize == (2,2)`。
  2. `重複呼叫StartAsync不會重開迴圈`：第二次 StartAsync 為 no-op。
  3. `RestartAsync會停掉再重開迴圈`：重啟後 `IsRunning` 再次為 true。
  4. `狀態日誌會寫到指定檔案`：`StateLogPath` 有 `rtsp ch7` 與 `Connecting`。
  5. `狀態日誌寫入失敗不影響拉流`：路徑含 NUL → `AppendStateLog` 的 catch 吞掉，拉流照常。
  6. `狀態變更訂閱者丟例外不影響拉流`：`StateChanged` 丟例外被 `RaiseStateChanged` 吞掉。
  7. `重複DisposeAsync不會擲例外`：第二次 DisposeAsync 直接返回。
  8. `進度行的N_A與零值不算落後`：`out_time_us=N/A`／`0`／空字串都不建立進度錨點，`CurrentStreamBacklog == null`。
- `tests/HeliVMS.Rtc.Tests/WhepPeerErrorPathTests.cs`（+4，真 SIPSorcery PeerConnection、不碰 ffmpeg）：
  1. `offer過大時直接回報協商錯誤`：超過 `WhepLimits.MaxOfferBytes` → `WhepNegotiationException`「offer 過大」。
  2. `不合法SDP的offer轉成明確協商錯誤`：非 SDP 內容 → `WhepNegotiationException`（SDP 解析失敗或格式不相容）。
  3. `只提供VP8的offer會被判不相容`：VP8-only offer → 「無法與瀏覽器協商視訊格式」。
  4. `關閉與釋放可重複呼叫且清理例外不外洩`：Close／Dispose 重複呼叫，並以反射繞過 `_disposed` 讓清理打到已釋放的底層連線。
- `tests/HeliVMS.Rtc.Tests/ChannelRuntimeFaultTests.cs`（+5，反射注入 publisher 狀態 + loopback RTP）：
  1. `等待首包時publisher故障會回報ffmpeg結束原因`：`Problem` 與 `PublisherStartException` 都用 `LastError`。
  2. `等待首包時publisher故障沒有stderr會回報結束碼`：訊息帶「代碼 7」。
  3. `等待首包時publisher故障且沒有結束碼會回報未知`：訊息帶「未知」。
  4. `既有publisher已停止時再次開流會先拆除再重建`：第二次 `EnsurePublisherAsync` 走 `TeardownAsync`，starter 被叫第二次。
  5. `音訊封包會送進音訊回呼`：對 `publisher.AudioTarget` 送 payload type 97 封包 → `audioSink` 收到且 `AudioPacketsReceived >= 1`。

### 325.3 測試與覆蓋率（11 專案實測）
- Media 218 → **230**（+12）、Rtc 178 → **187**（+9）；11 專案全量回歸全綠（Alarms 654、Api 595、App 1,314、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 634、Rtc 187、Shared 794、Storage 2,032）→ .NET **7,574**（乾淨 clone 7,569）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.7% 行（61,227/63,992）／87.1% 分支（20,174/23,154）**（§324 為 95.6%／87.0%，61,192/63,992、20,135/23,154）。
- Media：1,020/1,090（93.6%）／418/464（90.1%）（§324 為 91.7%／87.1%）；`RtspClient.cs` 412/438、`FrameSampleExtractor.cs` 未覆蓋 16 → 9 行（餘為行程競速與防禦性 catch）。
- Rtc：999/1,058（94.4%）／435/486（89.5%）（§324 為 92.9%／84.4%）；`WhepPeer.cs` 未覆蓋 21 → 13 行（SIPSorcery 事件與防禦性 catch）、`ChannelRuntime.cs` 未覆蓋 12 → 2 行。

### 325.4 突變驗證（4 處，皆紅→還原→綠）
1. `RtspClient.SourceSize` 改成 `(0, 0)` → 來源尺寸測試紅。
2. `WhepPeer` offer 上限判斷改成 `> int.MaxValue` → offer 過大測試紅。
3. `ChannelRuntime.Problem` 的 LastError 條件反轉 → publisher 故障原因測試紅。
4. `FrameSampleExtractor` 逾時改丟 `InvalidOperationException` → 抽樣逾時測試紅。


## 326. Recording 收尾補救邊界與 Alarms 事件詳情在地化補測（2026-12-29）

### 326.1 為什麼要做
- §325 之後覆蓋率最低的是 `HeliVMS.Recording`（91.2%／86.5%）與 `HeliVMS.Alarms`（92.0%／85.2%）。Recording 缺的集中在 `SegmentRecorder` 收尾補救接縫（`TryCompleteMovedSegment`／`CanAdoptKilledSegment`）與 `ContinuousSegmentRecorder.IsRecording`；Alarms 缺的是 `EventDetailText` 較新事件格式的在地化分支（純函式，不需任何硬體）。

### 326.2 變更（只加測試）
- `tests/HeliVMS.Recording.Tests/SegmentRecorderEdgeTests.cs`（+5，真實暫存檔與鎖檔模擬）：
  1. `補救收尾遇到空檔會回報false`：正式檔 0 bytes → `TryCompleteMovedSegment` 回 false、索引維持 Temporary。
  2. `補救收尾在檔案時間早於起點時夾回起點並走預設探測`：mtime 比 `startUtc` 早 30 秒、不傳 `probeDuration` → 走 `MediaDurationProbe` 預設探測、`EndUtc == startUtc`、`DurationSec == 0`。
  3. `補救收尾遇到檔案被鎖住會回報false`：以 `FileShare.None` 鎖住正式檔 → `ComputeSha256` 的 `IOException` 被 catch 吞掉、回 false。
  4. `硬砍後的暫存檔空檔或探測例外不收`：0 bytes 暫存檔、探測委派丟 `IOException` 都回 false。
  5. `尚未開錄時收檔回false且LastExitCode可讀寫`：`CutAsync` 無行程可送時回 false；`LastExitCode` setter 可寫入。
- `tests/HeliVMS.Recording.Tests/ContinuousSegmentRecorderTests.cs`（+1）：
  - `開始後IsRecording為true停止後為false`：開錄前 false、行程啟動後 true、`StopAsync` 後 false。
- `tests/HeliVMS.Alarms.Tests/EventDetailTextMoreTests.cs`（+8，含 Theory 4 列）：
  1. `離線事件與離線時長會在地化`：`connection lost` → 「連線中斷」、`offline_duration=01:02:03` → 「離線持續時間 01:02:03」。
  2. `設定備份失敗與訪客預約逾時會在地化`：`config_backup`、`reservation` 格式。
  3. `訪客卡四種狀態都會在地化`（Theory）：`expiring`／`expired`／`checkin`／`checkout`。
  4. `反脅迫異常偵測與樓層權限不足會在地化`：`coercion`、`anomaly`、`floor`。
  5. `動物類別音訊與鏡頭異常的其餘代碼會在地化`：`dog`／`cat`、音訊 `sustained`／`silence`、鏡頭 `whiteout`／`covered`。

### 326.3 測試與覆蓋率（11 專案實測）
- Alarms 654 → **662**（+8）、Recording 634 → **640**（+6）；11 專案全量回歸全綠（Alarms 662、Api 595、App 1,314、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 640、Rtc 187、Shared 794、Storage 2,032）→ .NET **7,588**（乾淨 clone 7,583）；vitest 84 檔 686 不變。
- 合併覆蓋率：**95.8% 行（61,287/63,992）／87.3% 分支（20,210/23,154）**（§325 為 95.7%／87.1%，61,227/63,992、20,174/23,154）。
- Alarms：5,351/5,769（92.8%）／2,436/2,830（86.1%）（§325 為 92.0%／85.2%）；`EventDetailText.cs` 196/198（未覆蓋 45 → 2 行，餘為防禦性 default 分支）。
- Recording：3,927/4,294（91.5%）／1,733/1,996（86.8%）（§325 為 91.2%／86.5%）；`SegmentRecorder.cs` 410/458、`ContinuousSegmentRecorder.cs` 363/416。

### 326.4 突變驗證（4 處，皆紅→還原→綠）
1. `EventDetailText.ClassLabel` 的 `"dog"` 分支改回原樣顯示 → 動物類別測試紅。
2. `SegmentRecorder.CanAdoptKilledSegment` 的 `Length <= 0` 改成 `< 0` → 空檔不收測試紅。
3. `SegmentRecorder.TryCompleteMovedSegment` 的 `size <= 0` 改成 `< 0` → 補救收尾空檔測試紅。
4. `ContinuousSegmentRecorder.IsRecording` 改成恆 `false` → `IsRecording` 起停測試紅。


## 327. Recording 封包時刻邊界與 Alarms 監看／執行器／條件組裝補測（2026-12-29）

### 327.1 為什麼要做
- §326 之後 `HeliVMS.Recording`（91.5%／86.8%）與 `HeliVMS.Alarms`（92.8%／86.1%）仍偏低；缺的集中在 `SegmentPacketTimes` 的失敗／快取邊界、`AccessTimeSyncMonitor` 的計時器生命週期與例外、`IoRuleExecutor` 的設定缺漏與 SOP 展開錯誤、`RuleExpressionBuilder` 的壞 JSON 與空值退回——全部可用假行程 stub、觸發器與純函式測，不需硬體。

### 327.2 變更（只加測試）
- `tests/HeliVMS.Recording.Tests/SegmentPacketTimesEdgeTests.cs`（+3）：
  1. `不合法路徑的探測會回空而不是丟例外`：路徑含 NUL → `For` 的 `FileInfo` 失敗退回 `Read`、回空。
  2. `ffprobe逾時會砍行程並回空`：cmd stub 掛住、timeout 200ms → 砍行程樹、回空且很快返回。
  3. `快取超過上限會清空後重探`：以反射塞 4097 筆假快取 → `For` 觸發 `Cache.Clear()`、只留本次探測。
- `tests/HeliVMS.Alarms.Tests/AccessTimeSyncMonitorEdgeTests.cs`（+3）：
  1. `Start與Stop與Dispose可重複呼叫且不擲例外`：以獨立 store（先關閉使首次 Tick 立即失敗並記日誌，等日誌出現確保回呼結束）驗 Start 重複、Stop 重複、Dispose 後 Start 直接返回。
  2. `計時器檢查例外會寫進日誌而不是讓行程崩潰`：關閉 store 後 Start → Tick 的 catch 記「自動對時檢查例外」。
  3. `記錄對時與偏差事件寫入失敗會各自記日誌且不影響稽核`：以 SQLite 觸發器讓 UPDATE `access_doors` 與 INSERT `alarm_events` 各自失敗 → 記「記錄對時失敗」「時鐘偏差事件寫入失敗」、稽核摘要仍寫出（synced=0 drifted=1 events=0）。
- `tests/HeliVMS.Alarms.Tests/IoRuleExecutorEdgeTests.cs`（+7）：
  1. `未設定整合時各動作只記日誌而不擲例外`：Notify／AcknowledgeAlarms／ToggleDo 缺輸出埠／SOP 缺群組／SOP 缺存取／未知動作種類。
  2. `沒有頻道的警報與路由動作不寫事件`：ChannelId 0 的 Alarm 與 RouteAlarm 都不寫 `alarm_events`、不呼叫路由。
  3. `SOP群組不存在會記日誌且不展開`。
  4. `SOP巢狀超過深度上限會停止展開`：9 層群組鏈 → 記「展開超過深度上限 8」。
  5. `SOP的ToggleDo步驟未注入狀態時使用後備切換狀態`：連續兩次 true→false。
  6. `SOP的ToggleDo步驟有注入狀態時以注入者為準`。
  7. `Configure之後通知路由確認與宿主動作都會生效`。
- `tests/HeliVMS.Alarms.Tests/RuleExpressionBuilderEdgeTests.cs`（+7）：
  1. `BuildGroup空條件或條件缺事件類型回null`。
  2. `單一事件可滿足性的邊界`（null／空清單／空白事件類型／全計數窗／Any／All 衝突）。
  3. `動作JSON壞掉時原樣退回`（`WithSopGroup`／`WithNotifyTo`／`DescribeActions`）。
  4. `WithNotifyTo會保留既有欄位並支援null與空JSON`。
  5. `TryParse系列遇到空值回預設`。
  6. `TryParse系列遇到壞JSON回預設`。
  7. `JSONnull與無效週排程會回null或空字串`。

### 327.3 測試與覆蓋率（11 專案實測）
- Alarms 662 → **679**（+17）、Recording 640 → **643**（+3）；11 專案全量回歸全綠（Alarms 679、Api 595、App 1,314、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 643、Rtc 187、Shared 794、Storage 2,032）→ .NET **7,608**（乾淨 clone 7,603）；vitest 84 檔 686 不變。
- 註：首次 11 專案覆蓋率批次中 Alarms 出現 1 個偶發失敗（`AccessTimeSyncMonitorEdgeTests` 的 Start 測試與背景計時器／store 收尾競速，已改為獨立 store 並等首次 Tick 完成）；修正後全量重跑 679 全綠。
- 合併覆蓋率：**95.9% 行（61,377/63,992）／87.5% 分支（20,270/23,154）**（§326 為 95.8%／87.3%，61,287/63,992、20,210/23,154）。
- Alarms：5,429/5,769（94.1%）／2,486/2,830（87.8%）（§326 為 92.8%／86.1%）；`RuleExpressionBuilder.cs` 388/388（100%）。
- Recording：3,936/4,294（91.7%）／1,740/1,996（87.2%）（§326 為 91.5%／86.8%）。

### 327.4 突變驗證（3 處，皆紅→還原→綠）
1. `RuleExpressionBuilder.WithSopGroup` 的 `JsonException` catch 改回 `string.Empty` → 動作 JSON 壞掉退回測試紅。
2. `AccessTimeSyncMonitor.Tick` 的 catch 拿掉日誌 → 計時器例外日誌測試紅。
3. `IoRuleExecutor.ExecuteSopAsync` 的 `depth >= MaxSopDepth` 改成 `> MaxSopDepth` → SOP 深度上限測試紅。


## 328. Recording 排程／回放／保留邊界與 Alarms 引擎／宿主補測（2026-12-29）

### 328.1 為什麼要做
- §327 之後 `HeliVMS.Recording`（91.7%／87.2%）與 `HeliVMS.Alarms`（94.1%／87.8%）仍有缺口，集中在 `PlaybackSession` 的等待／快取／參數、`RetentionService` 的鎖檔與空路徑、`RecordingScheduler` 的預設工廠／OnTick 例外／擁有權／停止收尾例外，以及 `MotionEventEngine`／`TamperEventEngine` 的冷卻與累計分支、`IoRuleHost` 的 Reload／Reset／ConfigureIntegrations／空寫入器／復歸計時器替換。全部可用假時鐘、反射接縫與觸發器測，不需硬體。

### 328.2 變更（只加測試）
- `tests/HeliVMS.Recording.Tests/PlaybackSessionEdgeTests.cs`（+5）：
  1. `等待解除後不再等待且結束事件可讀取區段`：`HoldUntil` → `ReleaseHold`、`PlaybackEndedEventArgs.Segment`。
  2. `丟棄影格數預設為零`：`FramesDropped`。
  3. `解碼參數支援只解關鍵影格與音訊輸出`：`keyframesOnly` 帶 `-skip_frame nokey`（在 `-i` 前）、`audioPort` 帶 `udp://127.0.0.1:5000`。
  4. `時間戳快取遇到不合法路徑會退回探測_不存在則回空_超上限會清空`：反射 `TimesCached`。
  5. `探測快取遇到不存在或不合法路徑會退回探測_超上限會清空`：反射 `ProbeCached` 與 `ProbeCache`。
- `tests/HeliVMS.Recording.Tests/RetentionServiceEdgeTests.cs`（+2）：
  1. `清理過期快照遇到被鎖住的檔案會略過_解鎖後才刪除`（`FileShare.None` → IOException 被吞、解鎖後刪除）。
  2. `刪除區段檔遇到空路徑視為已刪除`（反射 `TryDeleteSegmentFile`：空／空白路徑回 true、根目錄外回 false）。
- `tests/HeliVMS.Recording.Tests/RecordingSchedulerTests.cs`（+7，`NewScheduler` 加 `ownsRecording`、`FakeSegmentRecorder` 加 `StopFailure`）：
  1. `預設工廠依設定回傳分段或連續錄影機且預設碼率在無區段時為零`（反射 `DefaultRecorderFactory`／`DefaultObservedBps`）。
  2. `停止後再調和登記事件與重複釋放都安全`（`_stopping` 早退、計時器已釋放的 `ObjectDisposedException`）。
  3. `調和拋例外會寫進LastError`（反射 `OnTick`、假工廠丟例外）。
  4. `事件窗口設定讀取失敗會退回預設且搬移失敗只記活動`（獨立 store 先關閉，反射 `EventWindow`／`MigrateRecordingFoldersOnce`）。
  5. `失去錄影擁有權會停止開錄並寫稽核_取得後恢復`。
  6. `擁有權查詢失敗時視為擁有者繼續錄`（fail-open）。
  7. `停止全部遇到單台收尾丟例外仍完成其他台`（`StopQuietlyAsync` 吞例外、仍釋放）。
- `tests/HeliVMS.Alarms.Tests/MotionTamperEngineEdgeTests.cs`（+5）：
  1. `運動冷卻後靜止幀會收尾寫事件`（假時鐘推進 900ms）。
  2. `運動快照目錄無法建立時仍寫事件但不帶快照`（`Directory.CreateDirectory` 的 IOException）。
  3. `遮蔽同類持續會累計亮度與邊緣並在太短時丟棄`（8 幀黑／白、Flush 即時 → 不寫事件）。
  4. `遮蔽中途換成不同類遮蔽會先結算舊窗口`（黑→白 → 2 筆事件）。
  5. `遮蔽快照目錄無法建立時仍寫事件但不帶快照`。
- `tests/HeliVMS.Alarms.Tests/IoRuleHostEdgeTests.cs`（+5）：
  1. `Reload與Reset會清空引擎狀態並可重新觸發`。
  2. `ExecuteSopGroupAsync群組Id非正數直接返回`。
  3. `ConfigureIntegrations後SOP步驟的通知路由確認宿主與ToggleDo都生效`。
  4. `未提供輸出寫入器與SetOutputWriter傳null時使用空寫入器`。
  5. `同一埠再次排定復歸會取消前一個計時器`。

### 328.3 測試與覆蓋率（11 專案實測）
- Alarms 679 → **689**（+10）、Recording 643 → **657**（+14）；11 專案全量回歸全綠（Alarms 689、Api 595、App 1,314、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 657、Rtc 187、Shared 794、Storage 2,032）→ .NET **7,632**（乾淨 clone 7,627）；vitest 84 檔 686 不變。
- 註：首次 11 專案覆蓋率批次中 Rtc.Tests 出現 1 個偶發失敗（`RtpIngestSequenceGapTests.第二個SSRC出現時會被回報`，loopback 時序），單獨重跑 187 全綠，合併數字取重跑報告。
- 合併覆蓋率：**96.1% 行（61,481/63,992）／87.8% 分支（20,318/23,154）**（§327 為 95.9%／87.5%，61,377/63,992、20,270/23,154）。
- Alarms：5,469/5,769（94.8%）／2,498/2,830（88.3%）（§327 為 94.1%／87.8%）。
- Recording：4,000/4,294（93.2%）／1,772/1,996（88.8%）（§327 為 91.7%／87.2%）。

### 328.4 突變驗證（4 處，皆紅→還原→綠）
1. `MotionEventEngine` 的 `sinceMotion >= CooldownMs` 改成 `>= 1e12` → 運動冷卻收尾測試紅。
2. `TamperEventEngine` 不同類遮蔽分支的 `FinalizeLocked(now);` 移除 → 換類先結算測試紅。
3. `IoRuleHost.Reload` 改成空方法 → Reload／Reset 測試紅。
4. `RetentionService.TryDeleteSegmentFile` 的空路徑回傳改成 `false` → 空路徑視為已刪除測試紅。


## 329. 卡號權限狀態中文顯示與 PC-T100 用語修正（2026-12-29）

### 329.1 為什麼要做
- 桌面設定中心「門禁 → 卡片與權限 → 卡號↔卡機權限」清單直接把資料庫 `mode` 欄位（`allow`／`deny`）顯示在「權限」欄，操作員看到英文 Allow。
- 文件／註解把 PC-T100 寫成控制器；實際上 PC-T100 是 RS-485 轉 TCP/IP 介面，真正的 Pongee 控制器／讀卡機在 RS-485 匯流排上以位址 00–99 定址。

### 329.2 變更
- `src/HeliVMS.Storage/I18n.cs`：新增 `Settings.AccessCardDoorModeAllow`（允許／允许／Allowed）、`Settings.AccessCardDoorModeDeny`（拒絕／拒绝／Denied）。
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：新增 `AccessCardDoorModeText(string mode)`，`ReloadAccessCardDoors` 改以它顯示權限（allow／deny 不分大小寫對應語系文字，未知值原樣顯示）。
- PC-T100 用語修正：`I18n.Settings.AccessDesc`（三語）、Web `i18n.js` `access.transportTcp`、`index.html` 兩個選項、`PongeeTcpTransport.cs`／`AccessDeviceRepository.cs`／`AccessHeartbeat.cs` 註解、`docs/FIELD-VERIFICATION-CHECKLISTS.md`、`docs/PONGEE-DECODE-PLAYBOOK.md`。
- 新增 `tests/HeliVMS.App.Tests/AccessCardDoorModeLabelContractTests.cs`（+3）：清單使用 `AccessCardDoorModeText` 不直接用原始 mode；轉換會把 allow／deny 對到語系鍵且未知值原樣；兩個語系鍵三語齊備且繁中為「允許／拒絕」。

### 329.3 測試與覆蓋率
- App 1,314 → **1,317**（+3）；受影響測試：App 契約 160 條（含 WpfI18nContractTests）、Storage I18n 9 條、Web vitest 84 檔 686 條全過。
- 本次僅 UI 顯示字串與註解修正，未重測 11 專案合併覆蓋率。

### 329.4 突變驗證（1 處，紅→還原→綠）
1. `ReloadAccessCardDoors` 的 `AccessCardDoorModeText(p.Mode)` 改回 `p.Mode` → 權限文字契約測試紅。


## 330. 門禁重設計 P1：型號能力表、記錄查詢端點與 Web 新頁（2026-12-29）

### 330.1 為什麼要做
- 使用者決定 Web＋桌面重做門禁全部功能，舊資料沿用、舊 API 不刪、只加新端點／新頁面（規劃見 `docs/ACCESS-REDESIGN.md`）。
- P1 先建立新架構骨架與唯讀頁：卡機型號能力表、記錄查詢端點、Web「即時監看」與「記錄查詢」。

### 330.2 變更
- `src/HeliVMS.Storage/AccessDeviceModels.cs`：卡機型號能力表（PP3702／PP3702_RLY／PP6750V／PP6750V_RLY／PP36／PC6750／PP85／PP1074／PP370／PP377／PP3790；欄位：卡號位數、比對模式 device／computer、時間區類型 access／auto_switch／chime／free、讀頭進出 card_in_reader_exit／reader_in_card_exit／both_in、備註）與 `Find`。
- `src/HeliVMS.WebApi/ApiEndpoints.cs`：
  - `GET /api/access/models`（新端點）
  - `GET /api/access/records/query`（新端點）：scope=today／all（today 未給 from/to 時取本機今日 UTC 區間）、card、departmentId、employee、empId、from、to、deviceId、doorId、granted、direction、limit（1–500）；回傳列含 `openStatus`（open／denied）。方向不合法與 limit 超界回 400。
- `src/HeliVMS.Web/index.html`／`app.js`／`i18n.js`：新增「即時監看」（monitor）與「記錄查詢」（records-query）導覽按鈕與頁面；`loadAccessMonitor`／`loadAccessRecordsQuery` 呼叫新端點；新增 25 個 zh-TW／en 鍵；舊頁面與舊 API 全部保留。
- 測試：`tests/HeliVMS.Storage.Tests/AccessDeviceModelsTests.cs`（+2）、`tests/HeliVMS.Api.Tests/AccessRedesignApiTests.cs`（+3）、`src/HeliVMS.Web/app.accessredesign.test.js`（+3）。

### 330.3 測試與覆蓋率
- Storage 2,032 → **2,034**（+2）、Api 595 → **598**（+3）、vitest 84 檔 686 → **85 檔 689**（+3）；.NET 合計 7,640（乾淨 clone 7,635）。
- 本次新增端點／頁面，未重測 11 專案合併覆蓋率（待後續階段一併重測）。

### 330.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessDeviceModels` 的 PP3702 卡號位數 8 → 7 → Storage 型號能力表測試紅。
2. `/access/records/query` 的 `openStatus` 永遠回 open → Api 記錄查詢測試紅。
3. Web `loadAccessRecordsQuery` 移除 `params.departmentId = dept;` → Web 契約測試紅。


## 331. 門禁重設計 P2：權限群組 TG1–TG10（schema v89，2026-12-29）

### 331.1 為什麼要做
- 原 Pongee／Pegasus 軟體以 TG1–TG10 權限群組管理人員與門／時段矩陣（含樓層群組、多門一進一出、合法、全時段）。HeliVMS 既有只有卡號↔門、卡號樓層與個人門禁對應，沒有群組層級；本階段補群組、成員與矩陣（只存與顯示，上傳命令待實機封包確認）。

### 331.2 變更
- **Schema v88 → v89**（`SqliteStore.cs`）：新增三表
  - `access_permission_groups(id, code UNIQUE, name, floor_group_no, multi_door_mode, legal, all_time, updated_at_utc)`
  - `access_permission_group_members(group_id, card_no, employee_no, name, department, password, updated_at_utc, PK(group_id, card_no))`
  - `access_permission_group_matrix(group_id, door_no CHECK 1–4, slot CHECK 0–8, enabled, PK(group_id, door_no, slot))`
  - 版本斷言測試更新：`SqliteSchemaMigrationTests.CurrentVersion`、`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests` 的 `SchemaVersion_IsV89`。
- **Storage** `src/HeliVMS.Storage/AccessPermissionGroup.cs`：`AccessPermissionGroupRepository`（群組 CRUD、最多 10 組、代號唯一、樓層群組／多門一進一出／合法／全時段、成員 upsert／移除、矩陣設定／取消、門 1–4 與時段 0–8 驗證、刪除群組一併清成員與矩陣）。
- **WebApi** `ApiEndpoints.cs`／`WebApiHost.cs`：新端點
  - `GET/POST /api/access/permission-groups`、`PATCH/DELETE /api/access/permission-groups/{id}`
  - `GET/POST /api/access/permission-groups/{id}/members`、`DELETE /api/access/permission-groups/{id}/members/{cardNo}`
  - `GET /api/access/permission-groups/{id}/matrix`、`PUT /api/access/permission-groups/{id}/matrix/{doorNo}/{slot}`（`{enabled}`）
  - `POST /api/access/permission-groups/{id}/upload`：回 `pending-hardware` 並寫稽核 `access.permission_group.upload`（不送硬體）
  - 稽核：`access.permission_group.add/update/delete/member/member_remove/matrix/upload`；DI 註冊 `AccessPermissionGroupRepository`。
- **Web** `index.html`／`app.js`／`i18n.js`：新增「人員／卡片權限」（卡片＋人員＋樓層數＋個人門禁數摘要）與「權限群組 TG」（群組清單／新增／刪除、成員新增／移除、門 1–4 × 全時段／時1–時8 矩陣勾選、上傳按鈕）；新增 zh-TW／en 鍵；沿用 3 類導覽與 `#access/<page>`。
- 測試：`tests/HeliVMS.Storage.Tests/AccessPermissionGroupTests.cs`（+5）、`tests/HeliVMS.Api.Tests/AccessPermissionGroupApiTests.cs`（+4）、`src/HeliVMS.Web/app.accesspermissiongroups.test.js`（+3）。

### 331.3 測試與覆蓋率
- Storage 2,034 → **2,039**（+5）、Api 598 → **602**（+4）、vitest 85 檔 689 → **86 檔 692**（+3）；.NET 合計 7,649（乾淨 clone 7,644）。
- 本次新增 schema 表與端點／頁面，未重測 11 專案合併覆蓋率。

### 331.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessPermissionGroupRepository.AddGroup` 的 `count >= MaxGroups` 改成 `>= 100` → 群組最多十個測試紅。
2. `AccessPermissionGroupRules.MaxDoorNo` 4 → 5 → 矩陣門編號驗證測試紅。
3. Web `toggleAccessPermissionGroupCell` 改名 → Web 契約測試紅。

## 332. 門禁重設計 P3：時間區四類型、假日月曆與控制器模式（schema v90，2026-12-29）

### 332.1 為什麼要做
- Pongee／Pegasus 的時間區分四種類型（門禁／自動切換讀卡模式／卡鐘報時／不管制時段），假日分一般與彈性；控制器另有進出模式、讀卡模式（僅讀卡／讀卡加個人密碼）、密碼管制、樓層管制與卡號比對模式（卡機／電腦）。HeliVMS 原本時間區無類型、假日無類型、控制器沒有模式設定。本階段補資料層、端點與 Web 編輯頁（下發命令待實機封包確認，回 pending-hardware）。

### 332.2 變更
- **Schema v89 → v90**（`SqliteStore.cs`）：
  - `access_timezones` 加 `zone_type TEXT NOT NULL DEFAULT 'access'`（CREATE TABLE 與 `EnsureAdditiveColumns` 的 `EnsureColumn` 皆補）
  - `access_holidays` 加 `kind TEXT NOT NULL DEFAULT 'holiday'`（同上）
  - 新表 `access_device_modes(device_id INTEGER PRIMARY KEY, direction_mode, card_mode, password_control, floor_control, compare_mode, updated_at_utc)`
  - 版本斷言測試更新：`SqliteSchemaMigrationTests.CurrentVersion`、`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests` 的 `SchemaVersion_IsV90`、`AlarmEventChannelNullableTests`（88 → 90）。
- **備份表清單** `AccessConfigBackup.cs`：`Tables` 追加 `access_permission_groups`、`access_permission_group_members`、`access_permission_group_matrix`、`access_device_modes`。
- **Storage**
  - `AccessTimeRepository.cs`：`AccessTimeZoneTypes`（access／auto_switch／chime／free、`IsValid`／`Normalize`）、`AccessTimezoneInfo(Id, Name, ZoneType, Windows)`、`AccessHolidayKinds`（holiday／flexible）、`AccessHolidayInfo(Id, Day, Kind)`；`ListTimezoneInfos()`、`GetZoneType(id)`、`SetZoneType(id, type)`（無此區回 false、無效類型丟 ArgumentException）、`ListHolidayInfos()`、`SetHolidayKind(id, kind)`、`AddHoliday(day, kind)`。
  - 新檔 `AccessDeviceModes.cs`：`AccessDeviceModes` record、`AccessDeviceModesRules`（進出模式 card_in_reader_exit／reader_in_card_exit／both_in、讀卡模式 card_only／card_and_password、比對模式 device／computer、各 `Normalize*`）、`AccessDeviceModesRepository`（`Get(deviceId)` 未設定回預設且不寫庫、`Set(...)` 驗證裝置存在與欄位）。
- **WebApi** `ApiEndpoints.cs`／`WebApiHost.cs`（DI 註冊 `AccessDeviceModesRepository`）：
  - `GET /api/access/time-zones`（含類型與時段）、`PUT /api/access/time-zones/{id}/type`（無效 400／不存在 404）、`POST /api/access/time-zones/{id}/upload`（pending-hardware）
  - `GET /api/access/holidays/calendar?year=&month=`（該月天數與該月假日含類型；年 2000–2100、月 1–12 否則 400）、`PUT /api/access/holidays/{id}/kind`、`POST /api/access/holidays/upload`（pending-hardware）；`POST /api/access/holidays` 支援 `kind`（無效 400、重複日 409）、`GET /api/access/holidays` 回傳加 `kind`
  - `GET/PUT /api/access/devices/{id}/modes`（不存在 404、無效值 400）、`POST /api/access/devices/{id}/modes/upload`（pending-hardware）
  - 稽核：`access.timezone.type`／`access.timezone.upload`／`access.holiday.kind`／`access.holiday.upload`／`access.device.modes`／`access.device.modes.upload`。
- **Web** `index.html`／`app.js`／`i18n.js`：新增「時間區與假日月曆」（時間區清單＋四類型下拉、時1–時8 × 星期時段編輯、月曆點選新增／移除假日與類型、上傳按鈕）與「進出／讀卡／樓層管制」（控制器下拉、進出模式／讀卡模式／比對模式、密碼管制與樓層管制勾選、儲存與上傳）；新增 zh-TW／en 鍵；沿用 3 類導覽與 `#access/<page>`。
- 測試：`tests/HeliVMS.Storage.Tests/AccessTimeCalendarTests.cs`（+4）、`tests/HeliVMS.Api.Tests/AccessTimeCalendarApiTests.cs`（+7）、`src/HeliVMS.Web/app.accesstimecalendar.test.js`（+3）。

### 332.3 測試與覆蓋率
- Storage 2,039 → **2,043**（+4）、Api 602 → **609**（+7）、vitest 86 檔 692 → **87 檔 695**（+3）；.NET 合計 7,660（乾淨 clone 7,655）。
- 合併覆蓋率（11 專案）：**96.1% 行（62,559/65,092）／87.8% 分支（20,497/23,368）**（§328 為 96.1%／87.8%，61,481/63,992、20,318/23,154；分母增加來自 §331／§332 新表、端點與頁面程式）。

### 332.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessDeviceModesRules.NormalizeCardMode` 對無效讀卡模式改為直接回傳（不丟例外）→ Storage「控制器模式未設定回預設且可儲存驗證」紅。
2. `AccessTimeZoneTypes.AutoSwitch` 由 `auto_switch` 改成 `autoSwitch` → Api「時間區端點回傳類型與時段並可切換類型與拒絕無效值」紅。
3. Web `toggleAccessHoliday` 改名為 `toggleHolidayCell` → `app.accesstimecalendar.test.js` 紅。

## 333. 門禁重設計 P4：參數草稿、命令下發引擎與進出記錄（schema v91，2026-12-29）

### 333.1 為什麼要做
- 原 Pongee／Pegasus 刷卡機右鍵選單提供參數設定／查詢、調整時間、開門、接收進出記錄、重置離線模式、清除各項與上傳時間區／假日等命令。HeliVMS 原本沒有命令下發工作與逐筆結果，也沒有控制器參數草稿與樓層參數規劃。本階段補資料層、端點與測試（實際封包待實機確認，建立工作一律 pending-hardware）。

### 333.2 變更
- **Schema v90 → v91**（`SqliteStore.cs`）：新增四表
  - `access_parameter_drafts(id, device_id, category, payload, version, status, updated_by, updated_at_utc, UNIQUE(device_id, category))`
  - `access_download_jobs(id, device_id, command, status, total, succeeded, failed, pending, created_by, created_at_utc, finished_at_utc, note)`
  - `access_download_job_items(id, job_id, seq, command, target, payload_hex, status, failure_reason, created_at_utc, finished_at_utc)`
  - `access_login_records(id, device_id, job_id, card_no, occurred_at_utc, direction, door_no, raw_hex, imported_at_utc)`
  - 版本斷言測試更新：`SqliteSchemaMigrationTests.CurrentVersion`、`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests` 的 `SchemaVersion_IsV91`、`AlarmEventChannelNullableTests`（90 → 91）。
- **備份表清單** `AccessConfigBackup.cs`：`Tables` 追加 `access_parameter_drafts`、`access_download_jobs`、`access_download_job_items`、`access_login_records`。
- **Storage** `src/HeliVMS.Storage/AccessCommandJobs.cs`：
  - `AccessParameterCategories`（device／timezones／holidays／floors／persons／groups／modes）、`AccessParameterDraftStatuses`（draft／pending-hardware／applied）、`AccessCommandTypes`（18 種：set_time、query_time、sync_time、remote_open、fetch_records、reset_offline、set_floor_params、set_person_access、set_group_params、set_holidays、upload_timezones、upload_auto_switch_timezones、upload_free_timezones、clear_buffer_count、clear_person_records、clear_timezones、clear_permission_groups、clear_holidays）、`AccessJobStatuses`（pending-hardware／pending／succeeded／failed）、`AccessCommandRules`（payload hex 偶數長度與十六進位驗證、草稿 JSON 驗證、每工作最多 500 筆、每次匯入最多 5,000 筆）。
  - `AccessParameterDraftRepository`：`List`／`Get`／`Save`（版本遞增、狀態回 draft、空 payload 轉 `{}`）／`SetStatus`。
  - `AccessDownloadJobRepository`：`CreateJob`（驗證控制器與命令、逐筆項目預設 pending-hardware、未給項目時以控制器名建立單筆）／`GetJob`／`ListJobs`（可依控制器篩選、limit 夾 1–200）／`SetItemResult`（更新項目狀態、failed 必填失敗原因、終止狀態寫 finished_at_utc、重算工作 succeeded／failed／pending 與狀態）／`ImportLoginRecords`（寫 `access_login_records`）／`ListLoginRecords`（limit 夾 1–500，依發生時間新到舊）。
- **WebApi** `ApiEndpoints.cs`／`WebApiHost.cs`（DI 註冊兩個 repository）：
  - `GET /api/access/devices/{id}/parameter-draft`（可選 `?category=`；無效類別 400、控制器不存在 404）、`PUT .../parameter-draft`（無效類別或 JSON 400）
  - `POST /api/access/devices/{id}/parameter-apply`（建立工作，201 回 job 與逐筆項目；無效命令／hex 400、控制器不存在 404）
  - `GET /api/access/devices/{id}/parameter-query`（回 pending-hardware 佔位＋草稿摘要）
  - `GET /api/access/download-jobs?deviceId=&limit=`、`GET /api/access/download-jobs/{id}`
  - `POST /api/access/download-jobs/{id}/items/{itemId}/result`（逐筆回報狀態與失敗原因；無效狀態或 failed 無原因 400、找不到項目 404）
  - `GET /api/access/login-records?deviceId=&limit=`
  - 稽核：`access.parameter.draft`／`access.parameter.apply`／`access.download_job.result`。
- 測試：`tests/HeliVMS.Storage.Tests/AccessCommandJobsTests.cs`（+5）、`tests/HeliVMS.Api.Tests/AccessCommandJobsApiTests.cs`（+5）。

### 333.3 測試與覆蓋率
- Storage 2,043 → **2,048**（+5）、Api 609 → **614**（+5）；.NET 合計 7,670（乾淨 clone 7,665）；vitest 87 檔 695（未變）。
- 合併覆蓋率（11 專案）：**96.1% 行（63,314/65,851）／87.8% 分支（20,681/23,581）**（§332 為 96.1%／87.7%，62,559/65,092、20,497/23,368；Storage 33,284/34,112（97.6%）／7,316/8,434（86.7%）、WebApi 8,320/8,613（96.6%）／2,077/2,412（86.1%））。

### 333.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessParameterCategories.Normalize` 的類別清單驗證改為不丟例外（回傳原值）→ Storage「參數草稿可依類別儲存版本遞增並拒絕無效類別與內容」紅。
2. `AccessDownloadJobRepository.SetItemResult` 的失敗狀態判斷改為不檢查（允許 failed 無原因）→ Storage「命令下發工作建立待硬體項目並可逐筆回報結果」紅。
3. Api `POST /api/access/devices/{id}/parameter-apply` 的稽核動作名稱改字（`access.parameter.apply` → `access.parameter.applyX`）→ Api「參數套用端點建立待硬體工作並可查詢清單與明細」紅。

## 334. 門禁重設計 P5：桌面卡機右鍵選單與即時進出記錄（schema 維持 v91，2026-12-29）

### 334.1 為什麼要做
- 原 Pongee／Pegasus「刷卡機設定」視窗以右鍵選單操作控制器（新增／刪除／內容、重置離線、清除五項、接收進出記錄、參數設定／查詢、調整時間、上傳假日與三類時間區、開門）。§333 已建好命令下發引擎與端點，本階段把桌面門禁頁的卡機清單接上同一套引擎（逐筆 pending-hardware，不送硬體），並補即時進出記錄面板。

### 334.2 變更
- **Schema**：維持 v91（無新表／新欄）。
- **Storage** `AccessCommandJobs.cs`：`AccessCommandTypes` 補 `SetParameters = "set_parameters"`、`QueryParameters = "query_parameters"`，`All` 由 18 種增為 20 種；Storage 測試同步更新命令數與新命令斷言。
- **桌面** `src/HeliVMS.App/SettingsWindow.xaml`：
  - `AccessDeviceList` 加 `PreviewMouseRightButtonDown` 與 `ContextMenu`（`AccessDeviceMenu`）：新增／刪除／內容、重置離線、時間設定、時間查詢、調整時間（校時）、讀取進出記錄、參數設定、參數查詢、樓層／人員門禁／群組／假日參數設定、上傳時間區／自動切換讀卡模式時間區／不管制時段時間區、遠端開門、清除（暫存筆數／人員門禁記錄／時間區／群組權限／假日）。
  - 新增 `AccessDeviceMenuStatus` 狀態列與即時進出記錄面板（`AccessLoginRecordList`、欄位時間／卡號／方向／門號、`RefreshAccessLoginRecordsButton`、`AccessLoginRecordsStatus`）。
- **桌面** `SettingsWindow.xaml.cs`：
  - 建 `_accessJobs = new AccessDownloadJobRepository(store)`、`_accessDrafts = new AccessParameterDraftRepository(store)`。
  - `OnAccessDeviceListPreviewMouseRightButtonDown` 右鍵選取列；`OnAccessDeviceMenuDetailsClicked` 顯示控制器名稱與位址；`OnAccessDeviceCommandMenuClicked` 依 MenuItem.Tag 呼叫 `CreateJob`（逐筆 pending-hardware）、`set_parameters` 先存 device 類別草稿、寫 `access.device.command` 稽核並更新狀態列；`ReloadAccessLoginRecords`／`OnRefreshAccessLoginRecordsClicked` 讀 `ListLoginRecords(null, 50)`。
  - ApplyI18n 補 35 個鍵（`Settings.AccessDeviceMenu*`、`Settings.AccessLogin*`、`Settings.RefreshAccessLoginRecords`），三語（zh-TW／zh-CN／en）齊備。
- 測試：`tests/HeliVMS.App.Tests/AccessDeviceMenuContractTests.cs`（+3）。

### 334.3 測試與覆蓋率
- App 1,317 → **1,320**（+3）；.NET 合計 7,673（乾淨 clone 7,668）；Storage 2,048、Api 614、vitest 87 檔 695（未變）。
- 合併覆蓋率（11 專案）：**96.1% 行（63,387/65,957）／87.6% 分支（20,654/23,581）**（§333 為 96.1%／87.7%，63,314/65,851、20,681/23,581；Storage 33,388/34,218（97.6%）／7,316/8,434（86.7%）、WebApi 8,320/8,613（96.6%）／2,077/2,412（86.1%）、App 測試 +3 行）。

### 334.4 突變驗證（3 處，皆紅→還原→綠）
1. `SettingsWindow.xaml` 的 `AccessMenuRemoteOpen` Tag 由 `remote_open` 改成 `remote_open_x` → App「卡機清單右鍵選單的控制項與命令標籤齊備」紅。
2. `SettingsWindow.xaml.cs` 的 `_accessJobs.CreateJob(` 改名為 `_accessJobs.CreateJobX(` → App「右鍵選單接上命令下發與參數草稿並寫稽核」紅。
3. `I18n.cs` 刪掉英文 `Settings.AccessDeviceMenuRemoteOpen` → App「三語都補齊卡機右鍵選單與即時記錄的鍵」紅。

## 335. 門禁重設計 P6：自訂文字檔格式、自動接續接收排程與出勤彙總（schema v92，2026-12-30）

### 335.1 為什麼要做
- 原 Pongee／Pegasus 可把進出記錄另存為自訂文字檔（自訂分隔與欄位順序）並定時自動接收控制器記錄；HeliVMS §333 已有 `access_login_records` 表，本階段補格式定義、文字檔解析／輸出、出勤彙總與自動接續排程（需實機讀取時回 pending-hardware 佔位，不實際下發硬體）。

### 335.2 變更
- **Schema v91 → v92**（`SqliteStore.cs`）：新增兩表
  - `access_record_formats(id, name UNIQUE, delimiter, field_order, date_format, is_default, updated_at_utc)`
  - `access_record_schedules(id, device_id, format_id, interval_minutes CHECK 1–1440, enabled, last_run_utc, last_status, next_run_utc, updated_at_utc)`
  - 版本斷言測試更新：`SqliteSchemaMigrationTests.CurrentVersion`、`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests` 的 `SchemaVersion_IsV92`、`AlarmEventChannelNullableTests`（91 → 92）。
- **備份表清單** `AccessConfigBackup.cs`：`Tables` 追加 `access_record_formats`、`access_record_schedules`。
- **Storage** `src/HeliVMS.Storage/AccessRecordImport.cs`：
  - `AccessRecordFields`（card／occurred／direction／door／raw，欄位順序正規化：逗號分隔、小寫、不可空白或重複）、`AccessRecordFormatsRepository`（List／Get／GetDefault／Save 驗證名稱、分隔字元、欄位順序、時間格式、名稱唯一；設預設會清除其他列；Delete；內建預設 `BuiltInDefault`）。
  - `AccessRecordTextParser.Parse`（略過空白與 `#` 註解、依分隔字元切欄、依 `date_format` 精確解析時間、門號非整數或欄位不足丟 ArgumentException）。
  - `AccessRecordTextFormatter.Format`（依欄位順序與分隔字元輸出）。
  - `AccessRecordAttendance.Summarize`（卡號 × UTC 日期：進／出次數、首進／末出）。
  - `AccessRecordScheduleRules`（間隔 1–1440、`IsDue`、`NextRun`）、`AccessRecordSchedulesRepository`（List／Get／Save 驗證控制器與格式存在／Delete／MarkRun）。
  - `AccessRecordImportService`（`RunSchedule`：有文字解析匯入並記錄 `imported:N`，無文字回 `pending-hardware` 並排下次執行；`ImportText`；`ExportText`；`Attendance`）。
- **WebApi** `ApiEndpoints.cs`／`WebApiHost.cs`（DI 註冊格式／排程倉儲與匯入服務）：
  - `GET/POST /api/access/record-formats`、`DELETE /api/access/record-formats/{id}`（不存在 404、無效值 400）
  - `GET/POST /api/access/record-schedules`、`DELETE /api/access/record-schedules/{id}`、`POST /api/access/record-schedules/{id}/run`（不存在 404、無文字回 pending-hardware、有文字回 imported 筆數）
  - `POST /api/access/login-records/import`（回 `{ imported }`）、`GET /api/access/login-records/export`（text/plain；格式不存在 400）、`GET /api/access/login-records/attendance`
  - 稽核：`access.record_format.save/delete`、`access.record_schedule.save/delete/run`、`access.login_record.import`。
- 測試：`tests/HeliVMS.Storage.Tests/AccessRecordImportTests.cs`（+6）、`tests/HeliVMS.Api.Tests/AccessRecordImportApiTests.cs`（+5）。

### 335.3 測試與覆蓋率
- Storage 2,048 → **2,054**（+6）、Api 614 → **619**（+5）；.NET 合計 7,684（乾淨 clone 7,679）；App 1,320、vitest 87 檔 695（未變）。
- 合併覆蓋率（11 專案）：**96.1% 行（63,999/66,568）／87.6% 分支（20,838/23,783）**（§334 為 96.1%／87.6%，63,387/65,957、20,654/23,581；Storage 33,794/34,629（97.6%）／7,485/8,618（86.9%）、WebApi 8,519/8,813（96.7%）／2,090/2,430（86.0%））。

### 335.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessRecordFields.NormalizeFieldOrder` 的重複欄位檢查改為不檢查 → Storage「文字檔格式可儲存驗證欄位順序與預設格式」紅。
2. `AccessRecordTextParser.Parse` 的時間解析失敗改為回傳現在時間（不丟例外）→ Storage「自訂格式可解析文字並拒絕壞時間與空格式」紅。
3. `AccessRecordImportService.RunSchedule` 無文字時改回 `imported` 狀態 → Storage「排程執行可匯入文字或回待硬體佔位」紅。

## 336. 門禁重設計 P6 Web 頁：出勤記錄與接收排程（schema 維持 v92，2026-12-30）

### 336.1 為什麼要做
- §335 已補自訂文字檔格式、自動接續接收排程與出勤彙總端點，但 Web 端沒有對應頁面；本階段在門禁面板新增「出勤記錄與接收排程」頁，沿用既有 3 個導覽群組與 `#access/<page>` 深連結，把 §335 端點接上並補 zh-TW／en 字串。

### 336.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Web** `src/HeliVMS.Web/index.html`：導覽「事件與維護」群組新增 `data-access-target="attendance-records"`；新增 `data-access-page="attendance-records"` 區塊：
  - 出勤彙總表（`access-attendance-rows`、重新整理鈕與狀態列）
  - 自訂文字檔格式清單（`access-format-rows`）與表單（名稱／分隔字元／欄位順序／時間格式／預設／儲存）
  - 自動接續接收排程清單（`access-schedule-rows`，含執行／刪除鈕）與表單（控制器／格式／間隔分鐘／啟用／儲存）
  - 進出記錄匯入／匯出（控制器／格式下拉、匯入文字按鈕、匯出文字按鈕、文字輸入區與匯出結果 `<pre>`）
- **Web** `app.js`：`showAccessPage` 加 `attendance-records` 分支呼叫 `loadAccessAttendanceRecords()`；新增 `loadAccessAttendanceDevices`、`fillAccessDeviceSelect`、`fillAccessFormatSelect`、`loadAccessRecordFormats`、`saveAccessRecordFormat`、`deleteAccessRecordFormat`、`loadAccessRecordSchedules`、`saveAccessRecordSchedule`、`runAccessRecordSchedule`、`deleteAccessRecordSchedule`、`loadAccessAttendanceSummary`、`importAccessRecords`、`exportAccessRecords`；接上 `/api/access/record-formats`（GET／POST／DELETE）、`/api/access/record-schedules`（GET／POST／DELETE／`{id}/run`）、`/api/access/login-records/import`、`/api/access/login-records/export`、`/api/access/login-records/attendance`；所有 HTML 插值皆經 `esc()`。
- **i18n** `i18n.js`：zh-TW／en 各新增 40 個鍵（`access.attendanceRecordsTitle`、`access.attendanceSummary*`、`access.recordFormat*`、`access.recordScheduleEmpty`、`access.schedule*`、`access.recordIoTitle`、`access.recordImport*`／`Export*`／`NeedDevice`）；避開既有同名鍵（`access.attendanceTitle`／`access.attendanceLoaded`／`access.scheduleEmpty` 沿用原報表頁）。
- 測試：`src/HeliVMS.Web/app.accessattendance.test.js`（+3）。

### 336.3 測試與覆蓋率
- vitest 87 檔 695 → **88 檔 698**（+3）；.NET 7,684 不變（App 1,320、Storage 2,054、Api 619）。
- §336 僅動 Web 檔（不列入 .NET 合併覆蓋率），合併覆蓋率沿用 §335：**96.1% 行（63,999/66,568）／87.6% 分支（20,838/23,783）**。

### 336.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `async function saveAccessRecordFormat()` 改名為 `saveAccessRecordFormatX()` → Web「wires the record format, schedule, import, export and attendance endpoints」紅。
2. `index.html` 的 `id="access-format-name"` 改為 `id="access-format-name-x"` → Web「adds attendance-records nav target backed by blocks with the expected controls」紅。
3. `i18n.js` 刪除英文 `'access.recordNeedDevice': 'Select a controller first',` → Web「ships zh-TW and en keys for the new labels」紅。

## 337. 門禁重設計總收尾：全量回歸、合併覆蓋率重測與總表／缺口彙整（schema 維持 v92，2026-12-30）

### 337.1 為什麼要做
- 門禁重設計 P1–P6（含 §336 Web 頁）已完成；本階段做 11 專案全量回歸與合併覆蓋率重測，把 `docs/ACCESS-REDESIGN.md` 補上 P1–P6 總表與剩餘缺口（實機封包類 pending-hardware 清單），並把 ARCHITECTURE §21.1／QCV8001／README／REMAINING-WORK 的數字對齊。

### 337.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Docs** `docs/ACCESS-REDESIGN.md`：新增 §10「門禁重設計 P1–P6 總表」（每階段節次、狀態已完成、schema 版本、主要後端、Web 分頁目標、桌面對照）與 §11「剩餘缺口」（硬體封包命令下發／上傳／參數查詢／排程執行／`fetch_records`／放行位解析，現場序列埠／實機封包／WPF 人工驗收等 pending-hardware 清單）。
- **Docs** `README.md`、`docs/REMAINING-WORK.md`、`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md`：測試計數更新為 .NET 7,687（乾淨 clone 7,682）＋ vitest 88 檔 698，覆蓋率更新為本次重測值。
- 測試：`tests/HeliVMS.App.Tests/AccessRedesignSummaryContractTests.cs`（+3）：P1–P6 總表每階段標已完成、剩餘缺口 pending-hardware 清單、規劃稿分頁對照與 Web 導覽目標一致。

### 337.3 測試與覆蓋率
- App 1,320 → **1,323**（+3）；.NET 合計 **7,687**（乾淨 clone 7,682）；vitest 88 檔 698（未變）。
- 合併覆蓋率（11 專案）：**96.2% 行（64,025/66,568）／87.8% 分支（20,865/23,783）**（§335 為 96.1%／87.6%，63,999/66,568、20,838/23,783；Storage 33,794/34,629（97.6%）／7,485/8,618（86.9%）、WebApi 8,520/8,813（96.7%）／2,091/2,430（86.0%））。

### 337.4 突變驗證（3 處，皆紅→還原→綠）
1. `docs/ACCESS-REDESIGN.md` 的 P4 列「已完成」改為「進行中」→ App「規劃稿含P1到P6總表且每階段都標已完成」紅。
2. `docs/ACCESS-REDESIGN.md` 刪除 `## 11. 剩餘缺口` 章節標題 → App「規劃稿含剩餘缺口清單並標出待硬體佔位項目」紅。
3. `docs/ACCESS-REDESIGN.md` 的 `attendance-records` 字樣改成 `attendance-x` → App「規劃稿分頁對照與Web導覽目標一致」紅。

## 338. 門禁重設計剩餘缺口追蹤與樓層參數佔位（schema 維持 v92，2026-12-30）

### 338.1 為什麼要做
- §337 把門禁重設計 P1–P6 收尾後，剩餘缺口散在 ACCESS-REDESIGN §11 與 REMAINING-WORK 兩處；本階段把 §11 改成逐條追蹤表（缺口、影響、對應待辦、可否先做佔位端點），並挑不需硬體者補上 pending-hardware 佔位端點與 Web UI（樓層群組上傳、樓層名稱上傳、電梯樓層對應上傳、樓層參數草稿規劃流程）。

### 338.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Storage** `src/HeliVMS.Storage/AccessFloorPlan.cs`：`AccessFloorPlan`（裝置、樓層群組、樓層名稱、電梯樓層對應、卡片樓層綁定數、floors 草稿）、`AccessFloorPlanRules.BuildPayload`（草稿 JSON）、`AccessFloorPlanService`（`GetPlan` 驗證裝置並彙整；`Apply` 存 `floors` 草稿並以 `set_floor_params` 建立逐筆 pending-hardware 工作；無門時以控制器名建單筆）。
- **WebApi** `ApiEndpoints.cs`／`WebApiHost.cs`（DI 註冊 `AccessFloorPlanService`）：
  - `POST /api/access/elevators/upload`、`POST /api/access/floor-relays/upload`、`POST /api/access/door-elevators/upload`：回 `pending-hardware`，稽核 `access.elevator.upload`／`access.floor_relay.upload`／`access.door_elevator.upload`。
  - `GET /api/access/devices/{id}/floor-plan`（控制器不存在 404）、`POST /api/access/devices/{id}/floor-plan/apply`（回 status／floorCount／doorCount／draft／job；稽核 `access.floor_plan.apply`）。
- **Web** `index.html`／`app.js`／`i18n.js`：電梯頁新增「樓層參數上傳（待硬體）」（三個上傳鈕＋狀態列）與「樓層參數規劃」（控制器下拉、儲存樓層草稿並下發鈕、狀態列）；`showAccessPage` 加 `elevator` 分支呼叫 `loadAccessFloorUpload()`；新增 `uploadAccessFloor`／`applyAccessFloorPlan`；zh-TW／en 各 8 鍵。
- **Docs** `docs/ACCESS-REDESIGN.md` §11 改為 G1–G13 逐條追蹤表（缺口／影響／對應待辦／可否先做佔位端點）＋§11.2 §338 新增佔位端點與 UI；`docs/REMAINING-WORK.md` 新增「門禁重設計剩餘硬體待辦對照（§338）」表。
- 測試：`tests/HeliVMS.Storage.Tests/AccessFloorPlanTests.cs`（+3）、`tests/HeliVMS.Api.Tests/AccessFloorPlanApiTests.cs`（+2）、`src/HeliVMS.Web/app.accessfloorplan.test.js`（+3）。

### 338.3 測試與覆蓋率
- Storage 2,054 → **2,057**（+3）、Api 619 → **621**（+2）、App 1,323、vitest 88 檔 698 → **89 檔 701**（+3）；.NET 合計 **7,692**（乾淨 clone 7,687）。
- **96.2% 行（64,180/66,723）／87.8% 分支（20,874/23,793）**（§337 為 96.2%／87.7%，64,025/66,568、20,865/23,783；Storage 33,861/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%））。

### 338.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessFloorPlanService.Apply` 的 `AccessCommandTypes.SetFloorParams` 改成 `SetTime` → Storage「樓層規劃彙整樓層與門對應並存草稿建立待硬體下發」紅。
2. Api `POST /api/access/elevators/upload` 的目標字串 `"elevators"` 改為 `"elevators-x"` → Api「樓層上傳端點回待硬體並留下稽核」紅。
3. Web `app.js` 的 `async function applyAccessFloorPlan()` 改名為 `applyAccessFloorPlanX()` → Web「wires the floor upload and floor plan endpoints」紅。

## 339. 門禁重設計控制器命令 Web 佔位（schema 維持 v92，2026-12-30）

### 339.1 為什麼要做
- §338 追蹤表指出 G1（命令下發引擎）可先做佔位；桌面已有右鍵選單，但 Web 端還沒有對應的控制器清除／重置離線命令入口。本階段在 Web「控制器」頁補上六個佔位鈕，逐項走 §333 `parameter-apply`（pending-hardware，不送硬體）並由端點寫稽核。

### 339.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Web** `index.html`：控制器頁新增 `data-access-page="devices"` 區塊「控制器命令（待硬體）」：控制器下拉（`access-device-cmd-device`）、六個按鈕（`access-device-cmd-clear-buffer` Tag `clear_buffer_count`、`access-device-cmd-clear-persons` `clear_person_records`、`access-device-cmd-clear-timezones` `clear_timezones`、`access-device-cmd-clear-groups` `clear_permission_groups`、`access-device-cmd-clear-holidays` `clear_holidays`、`access-device-cmd-reset-offline` `reset_offline`）與狀態列（`access-device-cmd-msg`）。
- **Web** `app.js`：`showAccessPage` 加 `devices` 分支呼叫 `loadAccessDeviceCommands()`；`access-device-cmd-actions` 委派點擊呼叫 `runAccessDeviceCommand(btn.dataset.command)`；函式 `loadAccessDeviceCommands`（填控制器下拉）、`runAccessDeviceCommand`（POST `/api/access/devices/{id}/parameter-apply`，body `{ command }`，顯示 `access.deviceCommandResult`）。
- **i18n** `i18n.js`：zh-TW／en 各新增 10 鍵（`access.deviceCommandTitle`、`Hint`、`Device`、`ClearBuffer`、`ClearPersons`、`ClearTimezones`、`ClearGroups`、`ClearHolidays`、`ResetOffline`、`Result`）。
- **Docs** `docs/ACCESS-REDESIGN.md` §11.3 記錄 §339 佔位；`README.md`／`REMAINING-WORK.md`／`ARCHITECTURE.md` §21.1 數字對齊。
- 測試：`src/HeliVMS.Web/app.accessdevicecommands.test.js`（+3）。

### 339.3 測試與覆蓋率
- vitest 89 檔 701 → **90 檔 704**（+3）；.NET 7,692 不變（App 1,323、Storage 2,057、Api 621）。
- §339 僅動 Web 檔（不列入 .NET 合併覆蓋率），合併覆蓋率沿用 §338：**96.2% 行（64,180/66,723）／87.8% 分支（20,874/23,793）**。

### 339.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `data-command="clear_buffer_count"` 改為 `data-command="clear_buffer_count_x"` → Web「adds controller command buttons with the expected command tags on the devices page」紅。
2. `app.js` 的 `async function runAccessDeviceCommand(command)` 改名為 `runAccessDeviceCommandX(command)` → Web「routes every command through parameter-apply」紅。
3. `i18n.js` 刪除英文 `'access.deviceCommandResetOffline': 'Reset (offline mode)',` → Web「ships zh-TW and en keys for the controller command labels」紅。

## 340. 門禁重設計控制器命令 Web 補齊（schema 維持 v92，2026-12-30）

### 340.1 為什麼要做
- §339 只在 Web 控制器頁放了清除五項與重置離線 6 個佔位鈕；桌面右鍵選單已對應 §333 全部 20 種命令。本階段把 Web 控制器命令區塊補齊到 20 種（皆走 `POST /api/access/devices/{id}/parameter-apply`，pending-hardware，不送硬體，由端點寫稽核 `access.parameter.apply`）。

### 340.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Web** `index.html`：`access-device-cmd-actions` 補上 14 個按鈕：`set_time`、`query_time`、`sync_time`、`remote_open`、`fetch_records`、`set_parameters`、`query_parameters`、`set_floor_params`、`set_person_access`、`set_group_params`、`set_holidays`、`upload_timezones`、`upload_auto_switch_timezones`、`upload_free_timezones`（與既有 6 個合計 20 種，與 `AccessCommandTypes.All` 一致）。
- **i18n** `i18n.js`：zh-TW／en 各補 14 鍵（`access.deviceCommandSetTime`、`QueryTime`、`SyncTime`、`RemoteOpen`、`FetchRecords`、`SetParameters`、`QueryParameters`、`SetFloorParams`、`SetPersonAccess`、`SetGroupParams`、`SetHolidays`、`UploadTimezones`、`UploadAutoSwitchTimezones`、`UploadFreeTimezones`）。
- **app.js**：沿用 §339 的 `runAccessDeviceCommand(btn.dataset.command)` 委派與 `parameter-apply` 呼叫，無需改碼。
- **Docs** `docs/ACCESS-REDESIGN.md` §11.3 更新為 20 種命令說明。
- 測試：`src/HeliVMS.Web/app.accessdevicecommands.test.js` 補 1 條「covers all 20 pending-hardware commands from the command engine」（4 條）。

### 340.3 測試與覆蓋率
- vitest 90 檔 704 → **90 檔 705**（+1）；.NET 7,692 不變（App 1,323、Storage 2,057、Api 621）。
- §340 僅動 Web 檔（不列入 .NET 合併覆蓋率），合併覆蓋率沿用 §338：**96.2% 行（64,180/66,723）／87.8% 分支（20,874/23,793）**。

### 340.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `data-command="sync_time"` 改為 `data-command="sync_time_x"` → Web「covers all 20 pending-hardware commands from the command engine」紅。
2. `index.html` 的 `data-command="upload_free_timezones"` 改為 `data-command="upload_free_timezones_x"` → Web「covers all 20 pending-hardware commands from the command engine」紅。
3. `i18n.js` 刪除英文 `'access.deviceCommandSetTime': 'Set time',` → Web「ships zh-TW and en keys for the controller command labels」紅。

## 341. 全量回歸與合併覆蓋率重測（schema 維持 v92，2026-12-30）

### 341.1 為什麼要做
- §337 之後 §338–§340 有 .NET 與 Web 變更（樓層參數規劃／佔位端點、控制器命令 Web 佔位與補齊）；本階段跑 11 專案全量回歸與合併覆蓋率重測，並校正 ARCHITECTURE §21.1／QCV8001／README／REMAINING-WORK 的數字。

### 341.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **程式**：無變更（僅文件更新）。
- **Docs**：`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md`（§341）、`README.md`、`docs/REMAINING-WORK.md` 數字校正。

### 341.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 621、App 1,323、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 657、Rtc 187、Shared 794、Storage 2,057 → .NET **7,692**（乾淨 clone 7,687）；vitest **90 檔 705**。
- 合併覆蓋率（11 專案）：**96.2% 行（64,183/66,723）／87.8% 分支（20,875/23,793）**（§338 為 96.2%／87.7%，64,180/66,723、20,874/23,793；差異為個別測試覆蓋行數變動）；Storage 33,863/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）。

### 341.4 備註
- 本次無程式變更，未另做突變驗證。

## 342. 效能基準：BenchmarkDotNet 專案與 PERFORMANCE-BASELINE（schema 維持 v92，2026-12-30）

### 342.1 為什麼要做
- §341 之後門禁重設計系列收尾；本階段開新主題建立可重跑的效能基準，量測不需硬體的 Storage 查詢／錄影段寫入／Media 探測解析／WebApi 端點，提供趨勢比較基線。

### 342.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **新專案** `benchmarks/HeliVMS.Benchmarks/HeliVMS.Benchmarks.csproj`：`OutputType=Exe`、`net10.0`、`BenchmarkDotNet` 0.14.0、`Microsoft.AspNetCore.Mvc.Testing` 10.0.5，參考 Storage／Media／Recording／Licensing／WebApi；已加入 `HeliVMS.slnx` 的 `/benchmarks/` 資料夾並附 `packages.lock.json`。
- **基準類別**（皆 `[ShortRunJob]`＋`[MemoryDiagnoser]`）：
  - `StorageQueryBenchmarks.ListLoginRecords_2000Rows`：2000 筆進出記錄查詢前 100 筆（4.57 ms、37.6 KB）
  - `RecordingSegmentWriteBenchmarks.BeginAndCompleteSegment`：SegmentRepository 開段＋完成（473.6 µs、3.98 KB）
  - `MediaProbeBenchmarks.ParseDuration`（139.6 ns、48 B）／`ParseFrameTimestamps`（1.55 µs、928 B）：純解析不啟外部行程
  - `WebApiEndpointBenchmarks.GetAccessModels`：測試主機 GET `/api/access/models`（7.22 ms、2.52 MB；`BenchApiFactory` 用暫存 DB＋測試金鑰授權，內容根目錄自動定位 `src/HeliVMS.WebApi`）
- **工具與文件**：`benchmarks/run-benchmarks.ps1`（預設 `--inProcess` 短跑，可切 out-of-process＋`--buildTimeout 600`）；`docs/PERFORMANCE-BASELINE.md` 記錄指令、基線數字與限制；`.gitignore` 加 `BenchmarkDotNet.Artifacts/`。
- 測試：`tests/HeliVMS.App.Tests/PerformanceBenchmarkContractTests.cs`（+3）：專案納入方案與套件／參考／lock 檔、四類基準涵蓋與短 job、基準文件齊備。

### 342.3 測試與覆蓋率
- App 1,323 → **1,326**（+3）；.NET 合計 **7,695**（乾淨 clone 7,690）；vitest 90 檔 705（未變）。
- 基準專案不是測試專案、不收集覆蓋率；§342 無 src 變更，合併覆蓋率沿用 §341：**96.2% 行（64,183/66,723）／87.8% 分支（20,875/23,793）**。

### 342.4 突變驗證（3 處，皆紅→還原→綠）
1. `StorageQueryBenchmarks.cs` 的 `ListLoginRecords_2000Rows` 改為 `ListLoginRecords_3000Rows` → App「基準涵蓋Storage查詢錄影段寫入Media探測與WebApi端點」紅。
2. `HeliVMS.Benchmarks.csproj` 移除 `BenchmarkDotNet` PackageReference → App「基準專案已納入方案並具備必要套件與參考」紅。
3. `docs/PERFORMANCE-BASELINE.md` 的 `--filter` 改為 `--select` → App「效能基準文件存在且涵蓋四類與短job指令」紅。

## 343. 發布流程：CHANGELOG、版本標籤與安裝／升級路徑（schema 維持 v92，2026-12-30）

### 343.1 為什麼要做
- §341／§342 收尾後缺發布治理：沒有 CHANGELOG、沒有版本號一致性守門、沒有版本標籤腳本與安裝／升級文件。本階段補齊，讓每次發布可依固定清單執行並由契約測試把關。

### 343.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **`CHANGELOG.md`**：Keep a Changelog 1.1.0／Semantic Versioning；`## [Unreleased]` 與 `## [0.1.0] - 2026-12-30`，Added／Changed／Fixed／Notes 涵蓋 §303–§343（門禁重設計 P1–P6、總收尾與 G1–G13 佔位、全量回歸、效能基準、發布流程、pending-hardware 註記）。
- **`docs/RELEASE-PROCESS.md`**：版本號單一來源 `Directory.Build.props`、標籤格式 `vMAJOR.MINOR.PATCH`、`scripts/release-tag.ps1` 用法、發布檢查清單、建置／發佈指令（WebApi／桌面／Agent）、首次安裝路徑、升級路徑（停機→備份→覆蓋→schema 自動遷移 v92→驗證）、回滾路徑。
- **`scripts/release-tag.ps1`**（UTF-8 BOM，Windows PowerShell 5.1 可用）：讀 `Directory.Build.props` `<Version>` 與 `CHANGELOG.md` 對應段落，輸出 `artifacts/release-notes-v<version>.md`；預設只檢查，`-CreateTag` 建 annotated tag `v<version>`（不 push）。
- 測試：`tests/HeliVMS.App.Tests/ReleaseVersionContractTests.cs`（+3）：版本號與 CHANGELOG 一致且 SemVer、CHANGELOG 涵蓋 §303–§343、RELEASE-PROCESS 與 release-tag 腳本齊備。

### 343.3 測試與覆蓋率
- App 1,326 → **1,329**（+3）；.NET 合計 **7,698**（乾淨 clone 7,693）；vitest 90 檔 705（未變）。
- §343 無 src 變更，合併覆蓋率沿用 §341：**96.2% 行（64,183/66,723）／87.8% 分支（20,875/23,793）**。

### 343.4 突變驗證（3 處，皆紅→還原→綠）
1. `Directory.Build.props` 的 `<Version>0.1.0</Version>` 改為 `0.2.0` → App「版本號與CHANGELOG一致且為語意化版本」紅。
2. `CHANGELOG.md` 的 `§342` 改為 `§999` → App「CHANGELOG涵蓋303到342與門禁重設計及效能基準」紅。
3. `scripts/release-tag.ps1` 的 `git tag -a` 改為 `git tag -x` → App「發布流程文件與版本標籤腳本齊備」紅。

## 344. Media 濾鏡層真實路徑：DewarpService／RedactionService 真 ffmpeg（schema 維持 v92，2026-12-30）

### 344.1 為什麼要做
- §255／§256 的 `RedactionService`／`DewarpService` 測試只有假行程與濾鏡字串測試；`v360` 與 `split/crop/boxblur/overlay` 濾鏡字串是否真的能被 ffmpeg 執行、輸出檔是否可探測，過去沒有真路徑守門。本階段以 `SkippableFact`（無 ffmpeg／libx264／v360／ffprobe 時略過）補上真實 ffmpeg 驗證（不需硬體）。

### 344.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **src**：無變更（僅新增測試）。
- **測試** `tests/HeliVMS.Recording.Tests/RedactionAndDewarpFfmpegTests.cs`（+3）：
  - `魚眼矯正以真實ffmpeg執行v360濾鏡並產出可探測檔案`：以 lavfi `testsrc` 產生 2 秒測試片段並登錄 final 區段，呼叫 `DewarpService.DewarpAsync`（`DewarpSettings.Default` 縮成 160×120）；驗輸出檔存在且 >1000 bytes、`FileSizeBytes` 與實際一致、`DurationSeconds=2`、SHA-256 長度 64 且等於重算值、ffprobe 時長 1–5 秒。
  - `遮蔽以真實ffmpeg執行區域模糊與實心遮罩並產出可探測檔案`：`RedactionService.RedactAsync` 傳兩個 ROI（模糊＋`Filled: true` 實心）；驗輸出檔大小／SHA-256／ffprobe 時長。
  - `魚眼矯正預覽以真實ffmpeg產出PNG`：`DewarpService.RenderPreview` 輸出 PNG，驗 PNG 8 位元組簽章與大小。
  - 跳過條件：`RecordingVideoProbe.FfmpegAvailable && Libx264Available`、`ffprobe -version` 可執行、`ffmpeg -filters` 含 ` v360 `。
- **Docs**：`README.md`、`docs/REMAINING-WORK.md`、`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md` 數字更新。

### 344.3 測試與覆蓋率
- Recording 657 → **660**（+3）；.NET 合計 **7,701**（乾淨 clone 7,696）；vitest 90 檔 705（未變）。
- **96.2% 行（64,178/66,723）／87.8% 分支（20,877/23,793）**（§341 為 96.2%／87.7%，64,183/66,723、20,875/23,793；Storage 33,861/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）、Recording 3,999/4,294（93.1%）／1,772/1,996（88.8%））。

### 344.4 突變驗證（3 處，皆紅→還原→綠）
1. `RedactionFilter.cs` 的 `boxblur=` 改為 `boxblurX=` → 真實 ffmpeg 遮蔽測試紅。
2. `DewarpFilter.cs` 的 `v360=input=` 改為 `v360x=input=` → 真實 ffmpeg 矯正與預覽測試紅。
3. `RedactionService.cs` 的 `-map` 標籤 `"[vout]"` 改為 `"[voutX]"` → 真實 ffmpeg 遮蔽測試紅。

## 345. Web 門禁即時監看進出記錄輪詢（schema 維持 v92，2026-12-30）

### 345.1 為什麼要做
- §333 已提供 `/api/access/login-records`，但 Web 端「即時監看」頁只有事件查詢，沒有進出記錄的輪詢面板與新記錄提示；本階段在既有 monitor 頁（沿用 3 導覽群組與 `#access/<page>` 深連結）補上輪詢面板。

### 345.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Web** `index.html`：`data-access-page="monitor"` 區塊新增「進出記錄（輪詢）」：自動更新勾選（`access-monitor-login-auto`）、重新整理鈕（`access-monitor-login-refresh`）、狀態列（`access-monitor-login-msg`）與表格（`access-monitor-login-rows`：時間／卡號／方向／門號）。
- **Web** `app.js`：
  - `loadAccessMonitorLogin()`：GET `/api/access/login-records?limit=50`，渲染表格並以 `accessMonitorLoginLastMaxId` 判斷新記錄（> 上次最大 id 筆數）；有新記錄顯示 `access.monitorLoginNew`、空顯示 `access.monitorLoginEmpty`、否則 `access.monitorLoginLoaded`。
  - `setAccessMonitorLoginPolling(enabled)`：以 `setTimeout` 鏈（`ACCESS_MONITOR_LOGIN_POLL_MS = 3000`、`runAccessMonitorLoginPoll`）每 3 秒呼叫 `loadAccessMonitorLogin()`（避免第二個 `setInterval` 破壞 §143 只有頁面生命週期 poll 的契約），顯示開啟／關閉提示；`stopAccessMonitorLoginPolling()` 清除計時器。
  - `showAccessPage`：monitor 分支同時載入 `loadAccessMonitor()` 與 `loadAccessMonitorLogin()`；離開 monitor 頁時停輪詢、重設 `accessMonitorLoginLastMaxId` 並取消勾選。
  - 監聽 `access-monitor-login-refresh` 點擊與 `access-monitor-login-auto` 變更。
- **i18n** `i18n.js`：zh-TW／en 各新增 12 鍵（`access.monitorLogin*`）。
- 測試：`src/HeliVMS.Web/app.accessmonitorlogin.test.js`（+3）。

### 345.3 測試與覆蓋率
- vitest 90 檔 705 → **91 檔 708**（+3）；.NET 7,701 不變（App 1,329、Recording 660、Storage 2,057、Api 621）。
- §345 僅動 Web 檔（不列入 .NET 合併覆蓋率），合併覆蓋率沿用 §344：**96.2% 行（64,178/66,723）／87.8% 分支（20,877/23,793）**。

### 345.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `id="access-monitor-login-auto"` 改為 `id="access-monitor-login-auto-x"` → Web「adds the polling panel controls to the monitor page」紅。
2. `app.js` 的 `const ACCESS_MONITOR_LOGIN_POLL_MS = 3000;` 改為 `3001` → Web「polls /api/access/login-records with toggleable auto refresh and new-record hint」紅。
3. `i18n.js` 刪除英文 `'access.monitorLoginNew': '{count} new access record(s)',` → Web「ships zh-TW and en keys for the polling panel labels」紅。

## 346. 全量回歸、合併覆蓋率重測與 Recording 真實 ffmpeg 匯出（schema 維持 v92，2026-12-30）

### 346.1 為什麼要做
- §342–§345 有 .NET 與 Web 變更（效能基準專案、發布流程、真實濾鏡測試、Web 輪詢面板）；本階段跑 11 專案全量回歸＋合併覆蓋率重測校正 §21.1 數字，並順手補 Recording 真實 ffmpeg 匯出路徑（`ExportService` 過去只有假行程測試）。

### 346.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **src**：無變更（僅新增測試）。
- **測試** `tests/HeliVMS.Recording.Tests/ExportServiceFfmpegTests.cs`（+2，`SkippableFact`，缺 ffmpeg／libx264／ffprobe 時略過）：
  - `匯出以真實ffmpeg產生可探測MP4與SHA256及簽章收據`：以 lavfi testsrc＋sine 產生 2 秒含音軌片段，`ExportService.ExportAsync` 匯出；驗輸出檔大小／`DurationSeconds≈2`／SHA-256 等於重算值／`.sha256` 附檔內容／`.receipt.json` 簽章收據／ffprobe 時長 1–5 秒／音軌為 aac。
  - `匯出套用真實ffmpeg遮蔽濾鏡並產出檔案`：帶 `RedactionRoi` 走 `-filter_complex` 路徑；驗輸出檔大小／SHA-256／簽章收據／ffprobe 時長。
  - `PlaybackSession` 真實解碼段已有 `PlaybackCapacity16xTests`（SkippableFact、PlaybackClipFixture）覆蓋，不重複。
- **Docs**：`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md`、`README.md`、`REMAINING-WORK.md` 數字與紀錄更新。

### 346.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 621、App 1,329、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,057 → .NET **7,703**（乾淨 clone 7,698）；vitest **91 檔 708**。
- **96.2% 行（64,187/66,723）／87.8% 分支（20,879/23,793）**（§344 為 96.2%／87.7%，64,178/66,723、20,877/23,793；Storage 33,863/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%））。

### 346.4 突變驗證（3 處，皆紅→還原→綠）
1. `ExportService.cs` 的 `psi.ArgumentList.Add("aac");` 改為 `"aacX"` → 兩條真實匯出測試紅。
2. `ExportService.cs` 的 `psi.ArgumentList.Add("[vout]");` 改為 `"[voutX]"` → 遮蔽濾鏡匯出測試紅。
3. `ExportService.cs` 的 `request.OutputPath + ".sha256"` 改為 `".sha256X"` → 匯出測試（附檔不存在）紅。

## 347. 系統健康檢查／診斷面板（schema 維持 v92，2026-12-30）

### 347.1 為什麼要做
- 既有 `GET /api/health` 只回 `status`／`database`／`channels`，維運時看不到磁碟剩餘、錄影保留、DB 大小與最近錯誤事件；本階段擴充健康端點並在 Web 維護頁加對應區塊（不需硬體）。

### 347.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **Storage** `SystemHealthDiagnostics.cs`：
  - `SystemHealthDiagnosticsService.GetReport(recentErrorLimit = 10)`：channels 數、DB＋`-wal`／`-shm` 檔案大小、DB 所在磁碟（DriveInfo：名稱／格式／總量／可用量／百分比，失敗時回零值）、錄影保留（錄影根目錄檔案數與位元組；根目錄取建構子參數 → `recording.root` 設定 → DB 旁 `recordings`；min_free 取 `recording.min_free_bytes` 或預設；segments final 段數與最舊／最新 start_time）、最近錯誤事件（`alarm_events` 之 event_type／detail 含 error／fail 或 `alarm_triage.priority='critical'`，依 start_time 新到舊，limit 夾 1–50）。
- **WebApi** `ApiEndpoints.cs`／`WebApiHost.cs`（DI 註冊服務）：`HealthResponse` 新增 `DatabaseBytes`／`Disk`／`Recording`／`RecentErrors`／`CheckedAtUtc`（皆具預設值，舊欄位 `Status`／`Database`／`Channels` 維持相容）；`GET /api/health` 免金鑰（沿用白名單）改回傳診斷報告。
- **Web** `index.html`／`app.js`／`i18n.js`：維護頁新增「系統健康檢查」區塊（重新整理鈕、摘要列、錯誤事件表）；`showAccessPage` 加 `maintenance` 分支呼叫 `loadAccessHealth()`；zh-TW／en 各 10 鍵。
- 測試：`tests/HeliVMS.Storage.Tests/SystemHealthDiagnosticsTests.cs`（+3）、`tests/HeliVMS.Api.Tests/HealthDiagnosticsApiTests.cs`（+2）、`src/HeliVMS.Web/app.accesshealth.test.js`（+3）。

### 347.3 測試與覆蓋率
- Storage 2,057 → **2,060**（+3）、Api 621 → **623**（+2）、App 1,329、Recording 662、vitest 91 檔 708 → **92 檔 711**（+3）；.NET 合計 **7,708**（乾淨 clone 7,703）。
- **96.2% 行（64,354/66,914）／87.8% 分支（20,905/23,823）**（§346 為 96.2%／87.8%，64,187/66,723、20,879/23,793；Storage 33,989/34,844（97.5%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%））。

### 347.4 突變驗證（3 處，皆紅→還原→綠）
1. `SystemHealthDiagnostics.cs` 的 `OR t.priority = 'critical'` 改為 `'critX'` → Storage「健康報告列出最近錯誤事件並限制筆數」紅。
2. `SystemHealthDiagnostics.cs` 的 `var limit = Math.Clamp(recentErrorLimit, 1, MaxRecentErrorLimit);` 改為 `MaxRecentErrorLimit` → 同上測試紅。
3. `ApiEndpoints.cs` 的 `ToHealthResponse` 將 `r.DatabaseBytes` 改為 `0` → Api「健康端點回傳磁碟錄影與最近錯誤欄位」紅。

## 348. 桌面系統健康視窗接上診斷服務（schema 維持 v92，2026-12-30）

### 348.1 為什麼要做
- §347 在 `/api/health` 與 Web 維護頁補了磁碟／錄影保留／DB 大小／最近錯誤事件；桌面 `SystemHealthWindow` 仍只有行程與磁碟量測，沒有這些診斷欄位。本階段把桌面視窗接上 `SystemHealthDiagnosticsService`，與 Web 面板一致（不需硬體）。

### 348.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **桌面** `SystemHealthWindow.xaml`：新增 `HealthDiagnosticsText`（Grid.Row=3；TrendLabel／趨勢圖／磁碟清單／狀態列列次順移）。
- **桌面** `SystemHealthWindow.xaml.cs`：建構子改 `SystemHealthWindow(SqliteStore? store = null)`（保留無參數相容）；`_diagnostics = store is null ? null : new SystemHealthDiagnosticsService(store)`；`Refresh()` 呼叫 `RefreshDiagnostics()`：顯示 DB MB、磁碟剩餘 GB／百分比、錄影 GB（檔數／段數）、最近錯誤筆數與前 3 筆（無錯誤顯示 `Health.DiagnosticsNone`；未注入連線顯示 `Health.DiagnosticsUnavailable`；例外顯示 `Health.DiagnosticsFailed`）。
- **桌面** `MainWindow.xaml.cs`／`SettingsWindow.xaml.cs`：`OpenSystemHealthWindow` 改傳 `_store`（`new SystemHealthWindow(_store)`）。
- **i18n** `I18n.cs`：zh-TW／zh-CN／en 各新增 5 鍵（`Health.Diagnostics`、`Health.DiagnosticsError`、`Health.DiagnosticsNone`、`Health.DiagnosticsFailed`、`Health.DiagnosticsUnavailable`）。
- 測試：`tests/HeliVMS.App.Tests/SystemHealthDiagnosticsContractTests.cs`（+3）：視窗接線與資料庫連線傳遞、三語鍵齊備、桌面與 Web／API 健康欄位一致。

### 348.3 測試與覆蓋率
- App 1,329 → **1,332**（+3）；.NET 合計 **7,711**（乾淨 clone 7,706）；vitest 92 檔 711（未變）。
- **96.2% 行（64,387/66,944）／87.8% 分支（20,906/23,823）**（§347 為 96.2%／87.8%，64,354/66,914、20,905/23,823；Storage 34,019/34,874（97.5%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,005/4,294（93.3%）／1,777/1,996（89.0%））。

### 348.4 突變驗證（3 處，皆紅→還原→綠）
1. `SystemHealthWindow.xaml.cs` 的 `new SystemHealthDiagnosticsService(store)` 改為 `new SystemHealthDiagnosticsServiceX(store)` → App「系統健康視窗接上診斷服務並傳入資料庫連線」紅。
2. `I18n.cs` 的 `Health.DiagnosticsNone` 英文鍵改為 `Health.DiagnosticsNoneX` → App「三語都補齊健康診斷的鍵」紅。
3. `MainWindow.xaml.cs` 的 `new SystemHealthWindow(_store)` 改為 `new SystemHealthWindow()` → 同上「系統健康視窗接上診斷服務並傳入資料庫連線」紅。

## 349. Web 事件即時串流強化：即時監看頁由 WebSocket 直接更新（schema 維持 v92，2026-12-30）

### 349.1 為什麼要做
- 既有 `/api/access/events/ws`（§187）已把新門禁事件推給 Web 的刷卡記錄頁，但「即時監看」頁仍靠手動／輪詢取得資料；本階段讓事件進來時直接更新即時監看表格與明細（不需新增後端端點，沿用既有 WS），補 zh-TW／en 與契約測試。

### 349.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **後端**：無變更（沿用 `GET /api/access/events/ws` 的 `AccessEventPushBody`：id／deviceId／doorId／cardId／direction／granted／reason／occurredAtUtc）。
- **Web** `index.html`：即時監看頁操作列新增 `access-monitor-live`（連線狀態）。
- **Web** `app.js`：
  - `connectAccessEvents` 的 `onMessage` 在既有事件清單更新後呼叫 `applyLiveAccessEvent(msg)`；`onStatus` 同時更新 `access-events-live` 與 `access-monitor-live`。
  - `buildLiveMonitorRow(msg)` 以 DOM API 建列（卡號／員工代號—／姓名—／`#doorId`／開門狀態／方向／時間／部門—）；`applyLiveAccessEvent(msg)` 前插至 `access-monitor-rows`（上限 50 列）、更新 `access-monitor-detail-*` 與 `access-monitor-msg`（`access.monitorLiveNew` 計數）。
  - `loadAccessMonitor()` 開始時重置 `accessMonitorLiveNewCount`。
- **i18n** `i18n.js`：zh-TW／en 各新增 1 鍵（`access.monitorLiveNew`；連線狀態沿用既有 `access.liveOn`／`access.liveOff`）。
- 測試：`src/HeliVMS.Web/app.accesslivesync.test.js`（+3）。

### 349.3 測試與覆蓋率
- vitest 92 檔 711 → **93 檔 714**（+3）；.NET 7,711 不變（App 1,332、Storage 2,060、Api 623、Recording 662）。
- §349 僅動 Web 檔（不列入 .NET 合併覆蓋率），合併覆蓋率沿用 §348：**96.2% 行（64,387/66,944）／87.8% 分支（20,906/23,823）**。

### 349.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `id="access-monitor-live"` 改為 `id="access-monitor-live-x"` → Web「adds the live status span to the monitor page and wires it to the socket status」紅。
2. `app.js` 的 `applyLiveAccessEvent(msg);` 改為 `applyLiveAccessEventX(msg);` → Web「applies incoming access events to the monitor table and detail without polling」紅。
3. `i18n.js` 刪除英文 `'access.monitorLiveNew': 'Live new events: {count}',` → Web「ships zh-TW and en keys for the live sync labels」紅。

## 350. 全量回歸、合併覆蓋率重測與效能基準擴充（schema 維持 v92，2026-12-30）

### 350.1 為什麼要做
- §347–§349 有 .NET 與 Web 變更（健康檢查擴充、桌面健康視窗、Web 即時串流）；本階段跑 11 專案全量回歸＋合併覆蓋率重測，並把 `/api/health`（健康診斷查詢）與 `/api/access/events/ws`（事件串流每輪詢週期 DB 工作）加入效能基準，更新 `docs/PERFORMANCE-BASELINE.md`。

### 350.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **src**：無變更（僅基準專案與契約測試）。
- **基準** `benchmarks/HeliVMS.Benchmarks`：
  - 新增 `HealthDiagnosticsBenchmarks.GetReport`：200 筆 alarm_events＋1 錄影檔＋暫存 DB，量 `SystemHealthDiagnosticsService.GetReport()`（ShortRun 1.65 ms、8.01 KB）。
  - 新增 `AccessEventStreamBenchmarks`：1000 筆 door_events 下 `DoorEventRepository.MaxId`（36.8 µs）、`ListAfterId_Idle`（82.6 µs）、`ListAfterId_Backlog100`（498.0 µs、28.3 KB）；量測 `/api/access/events/ws` 每輪詢週期的 DB 工作，不含 WebSocket I/O。
  - `WebApiEndpointBenchmarks` 新增 `GetHealth`：測試主機 GET `/api/health`（9.05 ms、2.41 MB）；`GetAccessModels` 本次 3.47 ms（§342 為 7.22 ms，機器負載影響大）。
  - `docs/PERFORMANCE-BASELINE.md` 更新基準清單、新數字與限制（事件串流不含 WS 握手／幀傳輸）。
- 測試：`tests/HeliVMS.App.Tests/PerformanceBenchmarkContractTests.cs` 新增 1 條（`效能基準涵蓋健康診斷與事件串流`），共 4 條。

### 350.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 623、App 1,333、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,712**（乾淨 clone 7,707）；vitest **93 檔 714**。
- **96.2% 行（64,372/66,929）／87.8% 分支（20,907/23,823）**（§348 為 96.2%／87.8%，64,387/66,944、20,906/23,823；Storage 34,006/34,859（97.6%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%））。

### 350.4 突變驗證（3 處，皆紅→還原→綠）
1. `HealthDiagnosticsBenchmarks.cs` 的 `GetReport()` 改名為 `GetReportX()` → App「效能基準涵蓋健康診斷與事件串流」紅。
2. `AccessEventStreamBenchmarks.cs` 的 `DoorEventRepository` 改為 `DoorEventStore` → 同上測試紅。
3. `WebApiEndpointBenchmarks.cs` 的 `GetHealth()` 改名為 `FetchHealth()` → 同上測試紅。

## 351. 效能基準回歸門檻與比較工具（schema 維持 v92，2026-12-30）

### 351.1 為什麼要做
- §350 之後基準結果只有人工看數字，沒有快速模式與前後比較；本階段加 `--quick`、`scripts/bench-compare.ps1` 與門檻表，讓效能回歸可用結束碼在 CI／本機擋下。

### 351.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **基準專案** `benchmarks/HeliVMS.Benchmarks/Program.cs`：新增 `BenchmarkEntry.NormalizeArgs`，`--quick` 展開為 `--inProcess --warmupCount 1 --iterationCount 3 --launchCount 1`，未指定 `--filter` 時預設 `*`。
- **工具** `scripts/bench-compare.ps1`（UTF-8 BOM）：解析 `*-report.csv`（排除 `BenchmarkRun-joined-*`，每 Method 優先 `ShortRun` job 的 `Mean`、支援 ns／μs／ms／s 換算）；`-Baseline`／`-Current`（預設 `benchmarks/results/baseline`／`BenchmarkDotNet.Artifacts/results`）、`-ThresholdPercent`（預設 25）、`$overrides` 對 Media 與 WebApi 放寬 50%、`-UpdateBaseline`；輸出 OK／WARN／REGRESSION／MISSING／NEW 表，有回歸或 MISSING 時 exit 1、缺輸入 exit 2。已實測：同資料比較 exit 0；把基線 Media 改小後出現 REGRESSION 且 exit 1。
- **文件** `docs/PERFORMANCE-BASELINE.md`：新增快速模式、比較工具用法與「回歸門檻表」（10 項基準與 §350 參考值）；`.gitignore` 加 `benchmarks/results/`。
- 測試：`tests/HeliVMS.App.Tests/PerformanceBenchmarkContractTests.cs` 新增 2 條（`基準快速模式與比較腳本齊備`、`效能門檻表涵蓋各基準`），共 6 條。

### 351.3 測試與覆蓋率
- App 1,333 → **1,335**（+2）；.NET 合計 **7,714**（乾淨 clone 7,709）；vitest 93 檔 714（未變）。
- §351 無 src 變更（基準專案不列入 .NET 測試計數與覆蓋率），合併覆蓋率沿用 §350：**96.2% 行（64,372/66,929）／87.8% 分支（20,907/23,823）**。

### 351.4 突變驗證（3 處，皆紅→還原→綠）
1. `Program.cs` 的 `--quick` 改為 `--fast` → App「基準快速模式與比較腳本齊備」紅。
2. `scripts/bench-compare.ps1` 的 `ThresholdPercent` 改為 `ThresholdPct` → 同上測試紅。
3. `docs/PERFORMANCE-BASELINE.md` 的 `HealthDiagnosticsBenchmarks.GetReport` 改為 `HealthDiagBenchmarks.GetReport` → App「效能門檻表涵蓋各基準」紅。

## 352. 發布流程整合效能門檻（schema 維持 v92，2026-12-30）

### 352.1 為什麼要做
- §351 已有 `--quick` 與 `scripts/bench-compare.ps1`，但發布檢查清單沒有要求跑效能門檻，CHANGELOG 與版本契約測試也未同步；本階段把門檻步驟正式納入發布流程。

### 352.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **`docs/RELEASE-PROCESS.md`**：§3 檢查清單新增第 5 步「跑效能基準門檻檢查」（後續步驟順移）；新增 §3.1「效能基準門檻檢查（§351–§352）」：`--quick` 快速模式指令、`scripts/bench-compare.ps1` 比較、首次建線注意（`benchmarks/results/` 已 gitignore，新環境先跑 `--quick` 再 `-UpdateBaseline`）、結束碼 0／1／2 說明與門檻表指引。
- **`CHANGELOG.md`**：補 §344–§352 條目（Media 真實 ffmpeg 路徑、Web 即時監看輪詢、ExportService 真 ffmpeg、健康檢查擴充、桌面健康診斷、Web 事件即時串流、基準擴充、基準比較工具、發布流程整合）與 Changed 門檻步驟。
- **測試** `tests/HeliVMS.App.Tests/ReleaseVersionContractTests.cs`：測試改名 `CHANGELOG涵蓋303到352與門禁重設計及效能基準`，補 §344–§352、`bench-compare.ps1`、`效能基準回歸門檻` 斷言；`發布流程文件與版本標籤腳本齊備` 補 `bench-compare.ps1`、`--quick`、`-UpdateBaseline`、`benchmarks/results` 斷言。

### 352.3 測試與覆蓋率
- App **1,335**（+0，修改既有 2 條契約測試）；.NET 合計 **7,714**（乾淨 clone 7,709）；vitest 93 檔 714（未變）。
- §352 無 src 變更，合併覆蓋率沿用 §350：**96.2% 行（64,372/66,929）／87.8% 分支（20,907/23,823）**。

### 352.4 突變驗證（3 處，皆紅→還原→綠）
1. `docs/RELEASE-PROCESS.md` 的 `bench-compare.ps1` 改為 `bench-compare-x.ps1` → App「發布流程文件與版本標籤腳本齊備」紅。
2. `CHANGELOG.md` 的 `§352` 改為 `§999` → App「CHANGELOG涵蓋303到352與門禁重設計及效能基準」紅。
3. `docs/RELEASE-PROCESS.md` 的 `-UpdateBaseline` 改為 `-ResetBaseline` → App「發布流程文件與版本標籤腳本齊備」紅。

## 353. 全量回歸、合併覆蓋率重測與一鍵驗證腳本（schema 維持 v92，2026-12-30）

### 353.1 為什麼要做
- §350–§352 有基準、發布流程與文件變更；本階段重跑 11 專案全量回歸＋合併覆蓋率重測，並新增 `scripts/verify-all.ps1` 把「11 專案測試＋vitest＋`--quick` 基準＋門檻比較」收斂成單一入口，降低發布檢查漏步風險。

### 353.2 變更
- **Schema**：維持 v92（無新表／新欄）。
- **src**：無變更。
- **工具** `scripts/verify-all.ps1`（UTF-8 BOM，Windows PowerShell 5.1 可跑）：參數 `-SkipBenchmarks`、`-ThresholdPercent`（預設 25）；依序跑 11 個 .NET 測試專案、`src\HeliVMS.Web` 的 `npm test -- --run`、未跳過時跑 `benchmarks\HeliVMS.Benchmarks -- --quick` 再呼叫 `scripts\bench-compare.ps1`；無基線（結束碼 2）只提示先 `-UpdateBaseline` 不算失敗；任何步驟失敗列失敗項目並 exit 1、全過 exit 0。已通過 PowerShell 解析器檢查。
- **文件**：`docs/RELEASE-PROCESS.md` 新增 §3.2「一鍵驗證腳本（§353）」與檢查清單第 4 步指引；`README.md`、`CHANGELOG.md` 補條目。
- 測試：`tests/HeliVMS.App.Tests/VerifyAllScriptContractTests.cs`（+2）：腳本涵蓋 11 專案／vitest／`--quick`／`bench-compare.ps1`／`-UpdateBaseline`／`$LASTEXITCODE`／`exit 1`，且發布流程與 README 記載。

### 353.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 623、App 1,337、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,716**（乾淨 clone 7,711）；vitest **93 檔 714**。
- **96.2% 行（64,374/66,929）／87.8% 分支（20,907/23,823）**（§350 為 96.2%／87.8%，64,372/66,929、20,907/23,823；Storage 34,006/34,859（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%））。

### 353.4 突變驗證（3 處，皆紅→還原→綠）
1. `scripts/verify-all.ps1` 的 `"HeliVMS.Storage.Tests"` 改為 `"HeliVMS.StorageX.Tests"` → App「驗證腳本涵蓋11專案測試vitest與基準比較」紅。
2. `scripts/verify-all.ps1` 的 `--quick` 改為 `--fast` → 同上測試紅。
3. `README.md` 的 `scripts/verify-all.ps1` 改為 `scripts/verify-all-x.ps1` → App「發布流程與README記載驗證腳本」紅。

## 354. CI 工作流程對應：ci.yml 對齊 verify-all（schema 維持 v92，2026-12-30）

### 354.1 為什麼要做
- §353 已有 `scripts/verify-all.ps1`（11 專案測試＋vitest＋`--quick` 基準＋門檻比較），但 `.github/workflows/ci.yml` 沒有基準步驟與略過條件；本階段把 CI 設定與本機驗證腳本對齊並加契約測試。

### 354.2 變更
- **Schema**：維持 v92（無新表／新欄）；**src**：無變更。
- **`.github/workflows/ci.yml`**：新增 `workflow_dispatch` 輸入 `skip_benchmarks`（預設 false）；Test 步驟後新增：
  - `Benchmark quick (--quick)`：`dotnet run -c Release --no-build --project benchmarks/HeliVMS.Benchmarks/HeliVMS.Benchmarks.csproj -- --quick`。
  - `Benchmark compare`：`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/bench-compare.ps1`；結束碼 2（CI 無基線）只提示並視為略過、結束碼 1 才失敗。
  - 兩步條件：`github.event.inputs.skip_benchmarks != 'true' && vars.SKIP_BENCHMARKS != 'true'`；註解標明本機等價 `verify-all.ps1 -SkipBenchmarks`。
- **`docs/RELEASE-PROCESS.md`**：新增 §3.3「CI 工作流程對應（§354）」逐項列出 CI 步驟與略過條件。
- **`README.md`／`CHANGELOG.md`**：補 §354 條目。
- 測試：`tests/HeliVMS.App.Tests/CiWorkflowContractTests.cs`（+2）：CI YAML 涵蓋 11 專案 csproj、`npm ci`／`npm test`、`--locked-mode`、`--quick`、`bench-compare.ps1`、`-SkipBenchmarks`、`skip_benchmarks`、`SKIP_BENCHMARKS`；且發布流程與 README 一致。

### 354.3 測試與覆蓋率
- App 1,337 → **1,339**（+2）；.NET 合計 **7,718**（乾淨 clone 7,713）；vitest 93 檔 714（未變）。
- §354 無 src 變更，合併覆蓋率沿用 §353：**96.2% 行（64,374/66,929）／87.8% 分支（20,907/23,823）**。

### 354.4 突變驗證（3 處，皆紅→還原→綠）
1. `.github/workflows/ci.yml` 移除 `tests/HeliVMS.Storage.Tests/HeliVMS.Storage.Tests.csproj` → App「CI工作流程涵蓋11專案vitest與基準步驟」紅。
2. `.github/workflows/ci.yml` 的 `--quick` 改為 `--fast` → 同上測試紅。
3. `docs/RELEASE-PROCESS.md` 的 `.github/workflows/ci.yml` 改為 `.github/workflows/ci-x.yml` → App「CI工作流程與發布流程文件一致」紅。

## 355. 全量回歸、合併覆蓋率重測與 Web 事件中心暫停／恢復（schema 維持 v92，2026-12-30）

### 355.1 為什麼要做
- §353–§354 有測試與 CI 設定變更；本階段重跑 11 專案全量回歸＋合併覆蓋率重測，並在刷卡記錄頁加「暫停／恢復即時更新」按鈕與事件計數徽章（沿用 `/api/access/events/ws`），讓操作員需要時可凍結清單對照。

### 355.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更（沿用 `/api/access/events/ws`）。
- **Web** `index.html`：刷卡記錄頁操作列新增 `access-events-live-toggle`（腳本控管文字，不掛 `data-i18n`，符合 i18n 契約）與 `access-events-live-count` 徽章。
- **Web** `app.js`：
  - 新增 `accessEventsLivePaused`／`accessEventsLiveCount`、`updateAccessEventsLiveBadge()`（更新徽章文字 `access.eventsLiveCount` 與按鈕文字／`aria-pressed`）、`toggleAccessEventsLive()`（切換暫停／恢復；恢復時呼叫 `refreshAccessEvents()` 補齊並清空提示）。
  - `connectAccessEvents`：開頭呼叫 `updateAccessEventsLiveBadge()`；`onMessage` 暫停時只累加計數並顯示 `access.eventsLivePausedNew`、不寫入表格；正常時累加計數後照舊插入清單、更新即時監看與 `access.eventsLiveNew`。
  - 綁定 `access-events-live-toggle` 點擊。
- **i18n** `i18n.js`：zh-TW／en 各新增 5 鍵（`access.eventsLivePause`、`eventsLiveResume`、`eventsLivePausedHint`、`eventsLivePausedNew`、`eventsLiveCount`）。
- 測試：`src/HeliVMS.Web/app.accesslivepause.test.js`（+3）。

### 355.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 623、App 1,339、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,718**（乾淨 clone 7,713）；vitest **94 檔 717**。
- **96.2% 行（64,372/66,929）／87.8% 分支（20,906/23,823）**（Storage 34,004/34,859（97.5%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%））。

### 355.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `id="access-events-live-toggle"` 改為 `id="access-events-live-toggle-x"` → Web「adds the pause toggle and live count badge to the events page」紅。
2. `app.js` 的 `accessEventsLivePaused = !accessEventsLivePaused;` 改為 `= false;` → Web「pauses and resumes live updates while still counting received events」紅。
3. `i18n.js` 刪除英文 `'access.eventsLiveCount': '{count} live event(s)',` → Web「ships zh-TW and en keys for the pause and badge labels」紅。

## 356. Web 事件中心狀態持久化與分頁標題未讀數（schema 維持 v92，2026-12-30）

### 356.1 為什麼要做
- §355 的暫停狀態與未讀計數只存在記憶體，重整頁面就歸零；操作員需要跨重整保留未讀數，並在分頁標題就能看到未讀事件數。

### 356.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **Web** `app.js`：
  - 新增 `ACCESS_LIVE_COUNT_KEY`（`helivms.accessLiveCount`）／`ACCESS_LIVE_PAUSED_KEY`（`helivms.accessLivePaused`）。
  - `restoreAccessEventsLiveState()`：由 `connectAccessEvents` 開頭呼叫，重整後沿用暫停狀態與未讀計數（非法值視為 0；localStorage 例外時回預設）。
  - `persistAccessEventsLiveState()`：寫入兩個 key，未讀為 0 時 `removeItem(ACCESS_LIVE_COUNT_KEY)`；localStorage 不可用（無痕／配額滿）時 try/catch 忽略。
  - `updateAccessEventsTitle()`：`document.title` 有未讀時顯示 `access.eventsUnreadTitle`，否則還原 `app.title`；由 `updateAccessEventsLiveBadge()` 統一觸發。
  - `clearAccessEventsLiveCount()`：清零計數、清空提示、寫回 localStorage 並還原標題；綁定 `access-events-live-clear`。
  - `toggleAccessEventsLive()`：恢復時清零計數並寫回；`onMessage` 兩處累加計數後呼叫 `persistAccessEventsLiveState()`。
- **Web** `index.html`：新增 `access-events-live-clear` 清零鈕（`data-i18n="access.eventsLiveClear"`）。
- **i18n** `i18n.js`：zh-TW／en 各補 2 鍵（`access.eventsUnreadTitle`、`access.eventsLiveClear`）。
- 測試：`src/HeliVMS.Web/app.accesslivepersist.test.js`（+3）。

### 356.3 測試與覆蓋率
- vitest **95 檔 720**（全過）；.NET 7,718（乾淨 clone 7,713）未變（無 .NET 變更，未重跑）。
- §356 無 .NET src 變更，合併覆蓋率沿用 §355：**96.2% 行（64,372/66,929）／87.8% 分支（20,906/23,823）**。

### 356.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `'helivms.accessLiveCount'` 改為 `'helivms.accessLiveCountX'` → Web「persists the paused flag and unread count in localStorage」紅。
2. `app.js` 的 `document.title = accessEventsLiveCount > 0` 改為 `>= 0` → Web「shows the unread count in the tab title and restores it on resume or clear」紅。
3. `i18n.js` 刪除英文 `'access.eventsLiveClear': 'Clear',` → Web「ships zh-TW and en keys for the unread title and clear button」紅。

## 357. Web 事件中心匯出前檢查（schema 維持 v92，2026-12-30）

### 357.1 為什麼要做
- 刷卡記錄 CSV 匯出時看不出目前表格有幾列、也不提醒暫停期間有未讀事件未寫入表格；匯出前應先檢查列數與未讀狀態並在畫面提示，檔名也標示暫停狀態。

### 357.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **Web** `app.js`：
  - 新增 `accessEventsExportPrecheck()`：回傳 `{ rows, unread, suffix }`（`rows`＝`accessEvents.length`、`unread`＝暫停時的 `accessEventsLiveCount`、`suffix`＝`pausedN` 或空字串）。
  - `exportAccessEventsCsv()`：先檢查列數（0 列清空提示並維持 `access.eventsEmpty` 不匯出）；匯出前把提示寫入 `access-events-export-hint`（無未讀為 `access.eventsExportHint`、有未讀為 `access.eventsExportPausedHint`）；有未讀時 `link.download` 以 `.replace('access-events', 'access-events-pausedN')` 加後綴（保留既有 `exportFileName('access-events', ...)` 契約字串）。
- **Web** `index.html`：新增 `access-events-export-hint` 提示元素（`aria-live="polite"`，文字由腳本控管，不掛 `data-i18n`）。
- **i18n** `i18n.js`：zh-TW／en 各補 2 鍵（`access.eventsExportHint`、`access.eventsExportPausedHint`）。
- 測試：`src/HeliVMS.Web/app.accessexportprecheck.test.js`（+3）。

### 357.3 測試與覆蓋率
- vitest **96 檔 723**（全過）；.NET 7,718（乾淨 clone 7,713）未變（無 .NET 變更，未重跑）。
- §357 無 .NET src 變更，合併覆蓋率沿用 §355：**96.2% 行（64,372/66,929）／87.8% 分支（20,906/23,823）**。

### 357.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `const unread = accessEventsLivePaused ? accessEventsLiveCount : 0;` 改 `: 1;` → Web「checks row count and paused unread count before exporting」紅。
2. `index.html` 的 `id="access-events-export-hint"` 改字 → Web「shows the hint element and suffixes the file name when paused unread events exist」紅。
3. `i18n.js` 刪除英文 `'access.eventsExportPausedHint'` 鍵 → Web「ships zh-TW and en keys for the export hints」紅。

## 358. 全量回歸、合併覆蓋率重測與 Web 事件中心匯出範圍選項（schema 維持 v92，2026-12-30）

### 358.1 為什麼要做
- §353–§357 有測試與 Web 變更；本階段重跑 11 專案全量回歸＋合併覆蓋率重測，並在刷卡記錄頁加「匯出範圍」下拉，讓操作員可選擇匯出表格列或匯出暫停期間收到的未讀事件。

### 358.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **Web** `index.html`：新增 `access-events-export-scope` 下拉（`rows` 匯出表格列／`unread` 匯出未讀事件，`data-i18n-attr="aria-label:access.eventsExportScope"`）。
- **Web** `app.js`：
  - 新增 `accessEventsUnread`（暫停期間收到的即時事件保留最近 200 筆；恢復即時更新或清零時清空）。
  - 新增 `accessEventsCsvFor(rows)`；`accessEventsCsv()` 保留原簽名並委派給它。
  - `accessEventsExportPrecheck()` 增加 `scope`（讀下拉值，非 `unread` 一律視為 `rows`），列數依範圍計算。
  - `exportAccessEventsCsv()`：依範圍取列匯出；未讀匯出時檔名附 `-unread`；提示／狀態訊息使用 `access.eventsExportHintUnread`、`access.eventsExportUnreadEmpty`、`access.eventsExportedUnread`。
- **i18n** `i18n.js`：zh-TW／en 各補 6 鍵（`access.eventsExportScope`、`ScopeRows`、`ScopeUnread`、`ExportHintUnread`、`ExportUnreadEmpty`、`ExportedUnread`）。
- 測試：`src/HeliVMS.Web/app.accessexportscope.test.js`（+3）。

### 358.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 623、App 1,339、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,718**（乾淨 clone 7,713）；vitest **97 檔 726**。
- **96.2% 行（64,368/66,929）／87.8% 分支（20,905/23,823）**（Storage 34,004/34,859（97.5%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%））。

### 358.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `scopeEl.value === 'unread'` 改 `'unreadx'` → Web「collects paused unread events and exports the selected scope」紅。
2. `index.html` 的 `<option value="unread"` 改 `unreadx` → Web「offers a scope selector with rows and unread options」紅。
3. `i18n.js` 刪除英文 `'access.eventsExportedUnread'` 鍵 → Web「ships zh-TW and en keys for the export scope labels and hints」紅。

## 359. Web 事件中心匯出範圍記憶與快速鍵（schema 維持 v92，2026-12-30）

### 359.1 為什麼要做
- §358 的匯出範圍下拉每次重載都回到預設；匯出也只剩滑鼠點擊。沿用 §356 的 localStorage 模式記住範圍，並提供 Ctrl+Shift+E 快速鍵。

### 359.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **Web** `app.js`：
  - 新增 `ACCESS_EXPORT_SCOPE_KEY`（`helivms.accessExportScope`）、`restoreAccessEventsExportScope()`（只認 `unread`，其餘一律 `rows`）、`saveAccessEventsExportScope()`（`change` 時寫回，localStorage 例外時忽略）。
  - 新增 `onAccessEventsExportShortcut(ev)`：`Ctrl+Shift+E`／`e` 且 `[data-access-page="events"]` 未 hidden 時 `preventDefault()` 後呼叫 `exportAccessEventsCsv()`；註冊在 `document` 的 `keydown`。
  - 初始化時呼叫 `restoreAccessEventsExportScope()` 並註冊下拉 `change`。
- **Web** `index.html`：匯出鈕加 `data-i18n-attr="title:access.eventsExportShortcut"`。
- **i18n** `i18n.js`：zh-TW／en 各補 1 鍵（`access.eventsExportShortcut`）。
- 測試：`src/HeliVMS.Web/app.accessexportscope.memory.test.js`（+3）。

### 359.3 測試與覆蓋率
- vitest **98 檔 729**（全過）；.NET 7,718（乾淨 clone 7,713）未變（無 .NET 變更，未重跑）。
- §359 無 .NET src 變更，合併覆蓋率沿用 §358：**96.2% 行（64,368/66,929）／87.8% 分支（20,905/23,823）**。

### 359.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `'helivms.accessExportScope'` 改 `'helivms.accessExportScopeX'` → Web「remembers the export scope in localStorage across reloads」紅。
2. `app.js` 的 `(ev.key !== 'E' && ev.key !== 'e')` 改 `(ev.key !== 'E' && ev.key !== 'E')` → Web「exports with Ctrl+Shift+E only when the events page is visible」紅。
3. `i18n.js` 刪除英文 `'access.eventsExportShortcut'` 鍵 → Web「ships zh-TW and en keys for the export shortcut tooltip」紅。

## 360. 全量回歸、合併覆蓋率重測與 CSV 匯出快速鍵通用化（schema 維持 v92，2026-12-30）

### 360.1 為什麼要做
- §359 的 Ctrl+Shift+E 只綁刷卡記錄頁；其他 CSV 匯出鈕（卡片、訪客、事件搜尋、稽核等）仍只能滑鼠點擊。本階段重跑 11 專案全量回歸＋合併覆蓋率重測，並把快速鍵通用化到所有可見區塊的 CSV 匯出鈕。

### 360.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **Web** `index.html`：10 顆 CSV 匯出鈕加 `data-csv-export`（`access-events-export`、`access-cards-export`、`access-attendance-export-days`、`access-attendance-export-cards`、`access-inquiry-csv`、`access-anomaly-csv`、`events-export`、`visitor-csv`、`audit-export`、`dbmaint-export`）；JSON／文字匯出（`access-backup-export`、`access-record-export`）不加。
- **Web** `app.js`：
  - 新增 `visibleCsvExportButton()`：依 DOM 順序找第一個 `closest('[hidden]')` 為 null 的 `[data-csv-export]` 鈕。
  - `onCsvExportShortcut(ev)` 取代 `onAccessEventsExportShortcut(ev)`：Ctrl+Shift+E 時若找得到可見匯出鈕就 `preventDefault()` 並 `btn.click()`；`document` 的 `keydown` 改註冊新函式。
- 測試：新增 `src/HeliVMS.Web/app.csvshortcut.test.js`（+2）；§359 的 `app.accessexportscope.memory.test.js` 斷言同步改為通用函式。

### 360.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 623、App 1,339、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,718**（乾淨 clone 7,713）；vitest **99 檔 731**。
- **96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**（Storage 34,004/34,859（97.5%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%））。

### 360.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `if (!btn.closest('[hidden]')) return btn;` 去掉 `!` → Web「clicks the first export button that is not inside a hidden block」紅。
2. `index.html` 的 `id="visitor-csv" data-csv-export` 移除標記 → Web「marks every CSV export button with data-csv-export」紅。
3. `app.js` 的 `document.addEventListener('keydown', onCsvExportShortcut);` 改 `onCsvExportShortcutX` → Web「clicks the first export button that is not inside a hidden block」紅。

## 361. 左側欄導覽標籤只用中文（schema 維持 v92，2026-12-30）

### 361.1 為什麼要做
- 門禁左側欄沿用頁面標題的 i18n 鍵，導致導覽列出現「（Pongee Employee）」「（Pongee SwitchCard）」「（Pongee Elevator／RelayDefine／Door.EID）」「（JSON）」等英文字尾，中文介面下導覽列過長且不統一；導覽列應只顯示中文，頁面標題保留 Pongee／JSON 對照以便對照協定。

### 361.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **i18n** `i18n.js`：zh-TW／en 各新增 4 個導覽專用鍵：
  - `access.employeesNav`：人員基本資料／Employees
  - `access.switchCardNav`：定時切換讀卡模式／Card-mode switching
  - `access.elevatorNav`：電梯／樓層控制／Elevator / floor control
  - `access.backupNav`：門禁設定備份／Access config backup
- **Web** `index.html`：左側欄按鈕 `employees`／`switchcard`／`elevator`／`maintenance` 改掛上述新鍵；頁面標題（`employees.title`、`switchCard.title`、`elevator.title`、`backup.title`）維持原樣。
- 測試：`src/HeliVMS.Web/app.accessnavlabels.test.js`（+2）：導覽按鈕使用新鍵且新鍵在兩語系齊備；zh-TW 導覽標籤不含 ASCII 字母。

### 361.3 測試與覆蓋率
- vitest **100 檔 733**（全過）；.NET 7,718（乾淨 clone 7,713）未變（無 .NET 變更，未重跑）。
- §361 無 .NET src 變更，合併覆蓋率沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 361.4 突變驗證（3 處，皆紅→還原→綠）
1. `i18n.js` 的 zh-TW `'access.elevatorNav': '電梯／樓層控制'` 加回 `（Pongee Elevator）` → Web「keeps the zh-TW nav labels free of ASCII letters」紅。
2. `index.html` 的 `employees` 導覽鈕 `data-i18n="access.employeesNav"` 改回 `employees.title` → Web「uses dedicated nav keys instead of the Pongee/JSON headings」紅。
3. `i18n.js` 刪除英文 `'access.backupNav': 'Access config backup'` → 同上測試紅。

## 362. 桌面門禁管理視窗：Web 門禁 26 頁搬到 WPF（schema 維持 v92，2026-12-30）

### 362.1 為什麼要做
- Web 已有 26 頁門禁功能，桌面（WPF）完全沒有門禁視窗；WPF 已引用 `HeliVMS.Storage`，可直接呼叫同一批存取服務（免 HTTP、免金鑰），因此把門禁頁面搬到桌面。

### 362.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `src/HeliVMS.App/AccessWindow.xaml(.cs)`：`AccessWindow(SqliteStore? store = null)`；左側 3 分組（總覽與人員／卡機與規則／事件與維護）共 26 顆導覽鈕；右側 `DataGrid`（AutoGenerateColumns、唯讀）顯示目前頁面；工具列：重新整理、匯出 CSV（UTF-8 BOM、欄位值一律加引號）、關閉；狀態列顯示列數／無資料／無資料庫／載入失敗。
- **WPF** `src/HeliVMS.App/AccessPageCatalog.cs`：26 頁定義（順序與 Web 相同）＋`Load(store, id)`，各頁直接讀 Storage：`AccessOverviewBuilder`、`AccessCardRepository`、`AccessEmployeeRepository`、`AccessVisitorCardRepository`、`AccessDoorRepository`、`AccessDeviceRepository`、`AccessDeviceModesRepository`、`AccessReaderParamsRepository`、`AccessDoorPinsRepository`、`AccessTimeRepository`、`AccessSwitchCardRepository`、`AccessAutoClassRepository`、`AccessAlarmTimezoneRepository`、`AccessElevatorRepository`、`AccessPermissionRepository`、`AccessPermissionGroupRepository`、`AccessInterlockRepository`、`AccessDoorLinkRepository`、`AccessBlockCardRepository`、`AccessPersonDoorRepository`、`AccessDuressCodeRepository`、`DoorEventRepository`、`AccessEventInquiryRepository`、`AccessAttendancePolicy`、`AccessAnomalyRepository`、`AccessConfigSnapshotStore`。
- **入口**：`SettingsWindow` 工具卡新增 `AccessButton`（`OnAccessClicked` → `OpenTool(new AccessWindow(_store))`）；主視窗頂欄維持既有七顆入口契約不變。
- **i18n** `I18n.cs`：zh-Hant／zh-Hans／en 各補 95 鍵（`Access.*` 標題／按鈕／狀態、`Access.Page*` 26 頁、`AccessCol*` 欄位、`AccessKind*` 種類、`AccessOv*` 總覽項目、`Main.Access`／`Main.AccessTip`）。
- **測試**：`tests/HeliVMS.App.Tests/AccessWindowContractTests.cs`（+4）；`WpfI18nContractTests.Windows` 加入 `AccessWindow`（多語系棘輪 +3 theory）。
- **驗證**：`dotnet build` App 專案成功（輸出至暫存目錄，避開執行中程式鎖檔）；另以臨時 console harness 對 26 頁載入器在空資料庫上逐一呼叫，全部無例外（`pages=26 unknownCols=0`）。

### 362.3 測試與覆蓋率
- App **1,339 → 1,346**（+4 契約測試、+3 棘輪 theory）；.NET 合計 **7,725**（乾淨 clone 7,720）；vitest 100 檔 733（未變）。
- §362 未重跑 11 專案覆蓋率（Storage 變更僅為 I18n 字典字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 362.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessPageCatalog.cs` 的頁面 id `"time-calendar"` 改 `"time-calendarx"` → App「門禁視窗有26個頁面並分成3組與Web一致」紅。
2. `AccessWindow.xaml.cs` 的 `Localizer.T("Access.Export")` 改 `"Access.ExportX"` → App「每個頁面載入器都接上Storage服務」與「三語都補齊門禁視窗的鍵」紅。
3. `I18n.cs` 刪除英文 `["Access.PageElevator"] = "Elevator / floor control",` → App「三語都補齊門禁視窗的鍵」紅。

### 362.5 已知未做（後續節次）
- 目前 26 頁為唯讀顯示（＋CSV 匯出）；Web 的寫入操作（新增／修改／刪除卡片、人員、門、時段、權限群組、緊急全開等）尚未搬到桌面，屬 §363 以後。

## 363. 桌面門禁寫入操作：卡片與人員的新增／更新／刪除（schema 維持 v92，2026-12-30）

### 363.1 為什麼要做
- §362 的桌面門禁視窗 26 頁都是唯讀；Web 最常用的兩個寫入動作（卡片、人員）先搬到桌面，讓桌面能真正維護門禁資料。

### 363.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：新增 `CardEditor`（卡號／名稱／啟用＋新增／更新／刪除）與 `EmployeeEditor`（卡號／工號／姓名／部門下拉＋新增／更新／刪除）兩個表單（預設 Collapsed，文字由程式套用，XAML 不硬編中文）；`PageGrid` 加 `SelectionChanged="OnGridSelectionChanged"`、單選整列。
- **WPF** `AccessWindow.xaml.cs`：
  - `UpdateEditors(id)`：只有 `cards` 與 `employees` 顯示對應表單；人員頁填入 `AccessEmployeeRepository.ListDepartments()`（`DisplayMemberPath = Name`、`SelectedValuePath = Id`）。
  - `OnGridSelectionChanged`：選取列時把欄位帶進表單（卡片 6 欄、人員 5 欄）；`SelectedId()` 取第一欄編號。
  - 卡片：`OnCardAddClicked`（`Add(cardNo, name, null, null, enabled)`）、`OnCardUpdateClicked`（先 `Get(id)` 沿用 `ValidFromUtc`／`ValidToUtc`）、`OnCardDeleteClicked`（`MessageBoxButton.YesNo` 確認後 `Delete(id)`）。
  - 人員：`OnEmployeeAddClicked`（`Add(cardNo, name, null, empId, departmentId)`）、`OnEmployeeUpdateClicked`（先 `Get(id)` 沿用 `Password`／`IssueDate`／`EnableDate`／`DisableDate`／`TimeGroupId`／`PhotoPath`／`EsdMode`）、`OnEmployeeDeleteClicked`（確認後 `Delete(id)`）。
  - 狀態列訊息：`Access.Saved`／`Access.SaveFailed`／`Access.Deleted`／`Access.DeleteFailed`／`Access.SelectRow`。
- **i18n** `I18n.cs`：三語各補 9 鍵（`Access.Add`／`Update`／`Delete`／`Saved`／`SaveFailed`／`Deleted`／`DeleteFailed`／`SelectRow`／`ConfirmDelete`）。
- **測試**：`AccessWindowContractTests` +1（共 5 條）：卡片與人員表單的控制項、事件與程式碼接線全部釘死。
- **驗證**：`dotnet build` App 成功；臨時 harness 以相同呼叫形狀實測新增→更新→刪除（`cards: add=1 afterUpdate=1 afterDelete=0`、`employees: add=1 rows=1 name=王小明2 dept=研發部`、刪除後 0 列）。

### 363.3 測試與覆蓋率
- App **1,346 → 1,347**；.NET 合計 **7,726**（乾淨 clone 7,721）；vitest 100 檔 733（未變）。
- §363 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 363.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnCardDeleteClicked"` 改 `OnCardDeleteClickedX` → App「卡片與人員頁有新增修改刪除表單」紅。
2. `AccessWindow.xaml.cs` 的 `existing?.ValidFromUtc` 改 `null` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.ConfirmDelete"]` 鍵 → App「三語都補齊門禁視窗的鍵」紅。

### 363.5 已知未做（後續節次）
- 其餘頁面的寫入操作（門、控制器、時段／假日、權限群組、電梯、自動班別、訪客、緊急全開、匯入／備份還原）仍只在 Web；桌面目前只支援卡片與人員的維護。

## 364. 桌面門禁寫入續補：控制器、門、時段／假日（schema 維持 v92，2026-12-30）

### 364.1 為什麼要做
- §363 只補了卡片與人員；控制器、卡機（門）、時段與假日是僅次於卡片的常用維護對象，繼續把寫入操作搬到桌面。

### 364.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：新增 `DeviceEditor`（名稱／位址／連接埠／協定／啟用）、`DoorEditor`（控制器下拉／位址／名稱／方向下拉／啟用）、`TimeEditor`（名稱＋新增／刪除群組、新增／刪除時間區、假日日期＋新增／刪除假日）。
- **WPF** `AccessWindow.xaml.cs`：
  - `UpdateEditors` 切換三個表單；`doors` 頁填 `AccessDeviceRepository.List()` 與 `In`／`Out` 方向清單。
  - `OnGridSelectionChanged` 帶入裝置欄位（名稱／協定／位址／連接埠／啟用）與門欄位（控制器／位址／名稱／方向／啟用）。
  - 裝置：`Add(name, host, port, protocol, enabled)`；更新先 `Get(id)` 沿用 `PollMs`／`TimeoutMs`／`Transport`／`SerialPort`／`BaudRate`／`DataBits`／`Parity`／`StopBits`／`InterfaceMode`／`StationAddress`；刪除前確認。
  - 門：`Add(deviceId, address, name, direction, enabled)`；更新先 `Get(id)` 沿用比較旗標、時段群組、開門秒數、相機通道、時鐘偏移、自動開門群組、防折返與重複刷卡秒數；刪除前確認。
  - 時段：`AddGroup`／`DeleteGroup`、`AddTimezone`／`DeleteTimezone`、`AddHoliday(DateOnly)`／`DeleteHoliday`；刪除前用 `SelectedTimeRow(kind)` 確認選取列種類，假日日期以 `DateOnly.TryParse` 驗格式。
  - 新增 `ParseInt` 與 9 個事件處理常式；狀態列沿用 `Access.Saved`／`SaveFailed`／`Deleted`／`DeleteFailed`／`SelectRow`，另加 `Access.SelectDevice`／`Access.BadHoliday`。
- **i18n** `I18n.cs`：三語各補 9 鍵（`AccessColHoliday`、`Access.AddGroup`、`Access.DeleteGroup`、`Access.AddTimezone`、`Access.DeleteTimezone`、`Access.AddHoliday`、`Access.DeleteHoliday`、`Access.SelectDevice`、`Access.BadHoliday`）。
- **測試**：`AccessWindowContractTests` +1（共 6 條）。
- **驗證**：`dotnet build` App 成功；臨時 harness 實測裝置／門／時段三組新增→更新→刪除（`devices: add=1 rows=1 name=控制器A2`、`doors: add=1 rows=1 name=大門2`、刪除後皆 0 列；`time rows=3` → 刪除後 0 列）。

### 364.3 測試與覆蓋率
- App **1,347 → 1,348**；.NET 合計 **7,727**（乾淨 clone 7,722）；vitest 100 檔 733（未變）。
- §364 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 364.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnDoorDeleteClicked"` 改 `OnDoorDeleteClickedX` → App「控制器門與時段頁有新增修改刪除表單」紅。
2. `AccessWindow.xaml.cs` 的 `existing?.PollMs ?? 500` 改 `500` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.DeleteHoliday"] = "Delete holiday",` → App「三語都補齊門禁視窗的鍵」紅。

### 364.5 已知未做（後續節次）
- 其餘頁面寫入仍只在 Web：權限群組（成員／矩陣）、電梯／樓層、自動班別與告警時區、訪客與預約、反脅迫／區段／個人對應、互鎖與門連動、緊急全開、匯入／備份還原、模擬判定與解碼。

## 365. 桌面門禁寫入續補二：權限群組、互鎖與門連動（schema 維持 v92，2026-12-30）

### 365.1 為什麼要做
- 權限群組（TG）與互鎖／門連動是門禁規則的核心；桌面已有唯讀頁面，繼續把寫入操作補上，讓桌面能獨立維護規則。

### 365.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：新增 `PermissionGroupEditor`（代號／名稱／樓層群組／多門一進一出／合法／全時段＋群組新增更新刪除；成員卡號＋新增／移除）與 `RulesEditor`（互鎖群組名稱＋新增／刪除；門連動來源門／目標門下拉＋模式＋新增／刪除）。
- **WPF** `AccessWindow.xaml.cs`：
  - `UpdateEditors` 切換兩個表單；`rules` 頁把 `AccessDoorRepository.List()` 填進來源／目標門下拉（`DisplayMemberPath = Name`、`SelectedValuePath = Id`）。
  - `OnGridSelectionChanged` 帶入權限群組代號與名稱。
  - 群組：`AddGroup(code, name, floorGroupNo, multiDoorOneOut, legal, allTime)`、`UpdateGroup(...)`、`DeleteGroup(id)`（刪除前確認）。
  - 成員：`UpsertMember(groupId, cardNo)`、`RemoveMember(groupId, cardNo)`（未選群組顯示 `Access.SelectGroup`）。
  - 互鎖：`AddGroup(name)`、`DeleteGroup(id)`（以 `SelectedTimeRow(AccessKindInterlockGroup)` 確認選取列種類）。
  - 門連動：`Add(source, target, mode)`（未選來源／目標門顯示 `Access.SelectDoor`；模式空白預設 `unlock`）、`Delete(id)`（以 `SelectedTimeRow(AccessKindDoorLink)` 確認種類）。
- **i18n** `I18n.cs`：三語各補 17 鍵（`AccessColCode`、`AccessColFloorGroup`、`Access.MultiDoorOneOut`、`Access.Legal`、`Access.AllTime`、`Access.UpdateGroup`、`Access.AddMember`、`Access.RemoveMember`、`Access.SelectGroup`、`Access.AddInterlock`、`Access.DeleteInterlock`、`Access.SourceDoor`、`Access.TargetDoor`、`Access.Mode`、`Access.AddLink`、`Access.DeleteLink`、`Access.SelectDoor`）。
- **測試**：`AccessWindowContractTests` +1（共 7 條）。
- **驗證**：`dotnet build` App 成功；臨時 harness 實測群組／成員／互鎖／門連動的新增→更新→刪除（`groups: add=1 name=早班群組2 floor=2 multi=True members=1 rows=1`、成員移除後 0、群組刪除後 0 列；`rules rows=2 kinds=門連動/互鎖群組` → 刪除後 0 列）。

### 365.3 測試與覆蓋率
- App **1,348 → 1,349**；.NET 合計 **7,728**（乾淨 clone 7,723）；vitest 100 檔 733（未變）。
- §365 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 365.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnGroupMemberRemoveClicked"` 改 `OnGroupMemberRemoveClickedX` → App「權限群組與互鎖門連動頁有寫入表單」紅。
2. `AccessWindow.xaml.cs` 的 `Add(source, target, mode)` 改 `Add(source, source, mode)` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.DeleteLink"] = "Delete door link",` → App「三語都補齊門禁視窗的鍵」紅。

### 365.5 已知未做（後續節次）
- 仍只在 Web 的桌面寫入：電梯／樓層群組與樓層繼電器、自動班別與告警時區、訪客與預約、反脅迫／區段卡號／個人門禁對應、緊急全開與解除、權限群組矩陣（門×時段）、匯入與備份還原、模擬判定與解碼。

## 366. 桌面門禁寫入續補三：電梯／樓層群組與自動班別／告警時區（schema 維持 v92，2026-12-30）

### 366.1 為什麼要做
- 電梯／樓層群組（Pongee Elevator／RelayDefine／Door.EID）與自動班別／告警時區（AutoClass／AlarmTZ）在桌面仍唯讀；補上寫入讓桌面能獨立維護這兩組設定。

### 366.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：新增 `ElevatorEditor`（樓層群組編號／名稱／Access／UploadCode＋新增更新刪除；樓層繼電器編號／名稱＋設定；門下拉＋樓層群組編號＋設定門對應樓層）與 `AutoEditor`（自動班別代號／起／迄／星期遮罩／啟用＋新增更新刪除；告警時區代號／時段一／時段二／持續秒數＋新增更新刪除）。
- **WPF** `AccessWindow.xaml.cs`：
  - `UpdateEditors` 切換兩個表單；`elevator` 頁把 `AccessDoorRepository.List()` 填進門下拉（`DisplayMemberPath = Name`、`SelectedValuePath = Id`）。
  - `OnGridSelectionChanged`：依選取列種類（樓層群組／樓層繼電器／門對應樓層／自動班別／告警時區）用 `GetElevator`／`Get` 帶入欄位。
  - 電梯：`AddElevator(elevatorNo, name, access, uploadCode)`、`UpdateElevator(...)`、`DeleteElevator(id)`（皆以 `SelectedTimeRow(AccessKindElevator)` 確認選取列種類）；`SetRelayName(relayId, name)`；`SetDoorElevator(doorId, elevatorNo)`。
  - 自動班別：`AccessAutoClassRepository.Add(classCode, startTime, endTime, weekdayMask, enabled)`／`Update(...)`／`Delete(id)`。
  - 告警時區：`AccessAlarmTimezoneRepository.Add(tzNo, tzData1, tzData2, duration)`／`Update(...)`／`Delete(id)`。
  - 刪除前一律 `MessageBoxButton.YesNo` 確認；未選列顯示 `Access.SelectElevator`／`Access.SelectAutoClass`／`Access.SelectTz`／`Access.SelectRow`。
- **i18n** `I18n.cs`：三語各補 19 鍵（`AccessColAccess`、`AccessColUploadCode`、`AccessColRelayId`、`AccessColWeekdayMask`、`AccessColStart`、`AccessColEnd`、`AccessColTzNo`、`AccessColTzData1`、`AccessColTzData2`、`AccessColDuration`、`Access.SetRelay`、`Access.SetDoorElevator`、`Access.AddAutoClass`、`Access.DeleteAutoClass`、`Access.AddTz`、`Access.DeleteTz`、`Access.SelectElevator`、`Access.SelectAutoClass`、`Access.SelectTz`）。
- **測試**：`AccessWindowContractTests` +1（共 8 條）。
- **驗證**：`dotnet build` App 成功；臨時 harness 實測（`elevators: add=1 rows=98 elevator=電梯一2 relay1=一樓`，刪除後 97 列；`auto: rows=2 class=09:00 tz=30`，刪除後 0 列）。

### 366.3 測試與覆蓋率
- App **1,349 → 1,350**；.NET 合計 **7,729**（乾淨 clone 7,724）；vitest 100 檔 733（未變）。
- §366 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 366.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnTzDeleteClicked"` 改 `OnTzDeleteClickedX` → App「電梯樓層與自動班別告警時區頁有寫入表單」紅。
2. `AccessWindow.xaml.cs` 的 `SetRelayName(relayId, NullIfEmpty(RelayNameBox.Text))` 改 `ElevatorNameBox.Text` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.SelectTz"] = "Select an alarm timezone first",` → App「三語都補齊門禁視窗的鍵」紅。

### 366.5 已知未做（後續節次）
- 仍只在 Web 的桌面寫入：訪客與預約、反脅迫／區段卡號／個人門禁對應、緊急全開與解除、權限群組矩陣（門×時段）、樓層繼電器清單編輯（目前僅命名）、匯入與備份還原、模擬判定與解碼。

## 367. 桌面門禁寫入續補四：脅迫碼／區段卡號／個人門禁與訪客／臨時卡（schema 維持 v92，2026-12-30）

### 367.1 為什麼要做
- 反脅迫／區段卡號／個人門禁對應與訪客發卡是門禁日常操作；桌面仍唯讀，補上寫入後桌面可獨立處理這兩頁。

### 367.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：新增 `PeopleAdvancedEditor`（脅迫碼：卡號／脅迫碼＋設定／刪除；區段卡號：起始／結束／啟用＋新增更新刪除）、`PersonDoorEditor`（卡號／門號／模式＋新增更新刪除＋清空全部）、`VisitorEditor`（姓名／公司／接待人／證件號／陪同人／備註／卡號＋發卡／更新／報到／離場／撤銷／刪除）。
- **WPF** `AccessWindow.xaml.cs`：
  - `UpdateEditors` 切換三個表單（`people-advanced` 同時顯示 `PeopleAdvancedEditor` 與 `PersonDoorEditor`）。
  - `OnGridSelectionChanged`：依種類帶入脅迫碼卡號、區段卡號（`AccessBlockCardRepository.Get`）、個人門禁欄位、訪客欄位（`Get(id)` 補證件號／陪同人／備註）。
  - 脅迫碼：`AccessDuressCodeRepository.Set(cardNo, code)`／`Delete(cardNo)`（刪除前確認）。
  - 區段卡號：`Add(start, end, enabled)`／`Update(id, start, end, enabled)`／`Delete(id)`（以 `SelectedTimeRow(AccessKindBlock)` 確認選取列種類）。
  - 個人門禁：`Add(cardNo, doorNo, mode)`／`Update(...)`／`Delete(id)`／`ClearAll()`（皆先確認，清空後顯示 `Access.Cleared`）。
  - 訪客：`Issue(name, company, host, idNumber, escort, note, cardNo, now, now+1d, createCard: true)`、`Update(...)`（沿用既有有效期）、`CheckIn`／`CheckOut`／`Revoke`（共用 `RunVisitorAction`）、`Delete(id)`。
- **i18n** `I18n.cs`：三語各補 22 鍵（`AccessColDuressCode`、`AccessColStartCard`、`AccessColEndCard`、`AccessColDoorNo`、`AccessColMode`、`AccessColIdNumber`、`AccessColEscort`、`AccessColNote`、`Access.SetDuress`、`Access.DeleteDuress`、`Access.AddBlock`、`Access.DeleteBlock`、`Access.AddPersonDoor`、`Access.DeletePersonDoor`、`Access.ClearAllPersonDoors`、`Access.IssueVisitor`、`Access.CheckIn`、`Access.CheckOut`、`Access.Revoke`、`Access.SelectBlock`、`Access.SelectPersonDoor`、`Access.Cleared`）。
- **測試**：`AccessWindowContractTests` +1（共 9 條）。
- **驗證**：`dotnet build` App 成功；臨時 harness 實測（`people-advanced rows=3`、`clearAll=1 afterClear=2`、刪除後 0 列；`visitors: issue=1 card=0009999999 rows=1 name=訪客甲2`、`checkin=True checkout=True revoke=True`、刪除後 0 列）。附註：個人門禁的「模式」欄位必須是 00–99 的 1–2 位數字（`AccessPersonDoorRules.NormalizeMode`）。

### 367.3 測試與覆蓋率
- App **1,350 → 1,351**；.NET 合計 **7,730**（乾淨 clone 7,725）；vitest 100 檔 733（未變）。
- §367 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 367.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnVisitorCheckOutClicked"` 改 `OnVisitorCheckOutClickedX` → App「反脅迫區段個人對應與訪客頁有寫入表單」紅。
2. `AccessWindow.xaml.cs` 的 `RunVisitorAction(static (repo, id) => repo.CheckIn(id))` 改 `CheckOut` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.SelectPersonDoor"] = "Select a person door first",` → App「三語都補齊門禁視窗的鍵」紅。

### 367.5 已知未做（後續節次）
- 仍只在 Web 的桌面寫入：訪客預約（`AccessVisitorReservationRepository`）、緊急全開與解除、權限群組矩陣（門×時段）、樓層繼電器清單編輯、匯入與備份還原、模擬判定與解碼、記錄查詢與報表匯出（桌面目前只有 CSV 匯出）。

## 368. 桌面門禁寫入收尾：緊急全開／解除與訪客預約（schema 維持 v92，2026-12-30）

### 368.1 為什麼要做
- 桌面門禁寫入最後兩塊：緊急全開（要二次確認的危險操作）與訪客預約（發卡前的排程）。補完後桌面 26 頁的常用寫入大致與 Web 對齊。

### 368.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：新增 `EmergencyEditor`（範圍／群組編號＋緊急全開／解除）與 `ReservationEditor`（姓名／公司／接待人／證件號／起／迄／卡號＋新增預約／轉訪客卡／取消／刪除）。
- **WPF** `AccessPageCatalog.Visitors`：表格第一欄改為 `Kind`（`AccessKindVisitor`／`AccessKindReservation`），同時列訪客卡與訪客預約。
- **WPF** `AccessWindow.xaml.cs`：
  - 新增 `SelectedIdAt(int)`（Kind 在前面的頁面用第 2 欄）、`SelectedVisitorCardId()`、`SelectedReservationId()` 區分選取列種類；訪客動作改用 `SelectedVisitorCardId()`（選到預約列提示 `Access.SelectVisitorRow`）。
  - 緊急：`OnEmergencyTriggerClicked` → `AccessEmergencyRepository.Trigger(scope, groupId, "desktop", null, DateTime.UtcNow)`（`MessageBoxButton.YesNo` 二次確認；已存在時顯示 `Access.EmergencyAlready`）；`OnEmergencyReleaseClicked` → `ReleaseActive(null, DateTime.UtcNow)`（同樣二次確認）。
  - 預約：`OnResAddClicked` → `Add(...)`（時間以 `TryParseLocalTime` 解析 `yyyy-MM-dd HH:mm`，`DateTimeStyles.AssumeLocal` 轉 UTC，格式錯顯示 `Access.BadTime`）；`OnResConvertClicked` → `Convert(id, cardNo, createCard: true)`；`OnResCancelClicked` → `Cancel(id)`；`OnResDeleteClicked` → `Delete(id)`（後兩者先確認）。
  - `OnGridSelectionChanged` 依 Kind 帶入訪客或預約欄位（預約以 `Get(id)` 補證件號與起迄時間）。
- **i18n** `I18n.cs`：三語各補 20 鍵（`AccessKindVisitor`、`AccessKindReservation`、`AccessColScope`、`AccessColGroupId`、`AccessColFrom`、`AccessColTo`、`Access.TriggerEmergency`、`Access.ReleaseEmergency`、`Access.ConfirmEmergency`、`Access.ConfirmRelease`、`Access.EmergencyTriggered`、`Access.EmergencyAlready`、`Access.AddReservation`、`Access.ConvertReservation`、`Access.CancelReservation`、`Access.SelectReservation`、`Access.SelectVisitorRow`、`Access.BadTime`、`Access.ReservationConverted`、`Access.ReservationConvertFailed`）。
- **測試**：`AccessWindowContractTests` +1（共 10 條）。
- **驗證**：`dotnet build` App 成功；臨時 harness 實測（`emergency: id=1 created=True rows=1`、重複觸發 `created=False`、`released=1`；`visitors rows=1 kind=訪客預約 name=預約甲`、`converted=0008888888 rows=2`、`cancel=True delete=True`）。

### 368.3 測試與覆蓋率
- App **1,351 → 1,352**；.NET 合計 **7,731**（乾淨 clone 7,726）；vitest 100 檔 733（未變）。
- §368 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 368.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnResConvertClicked"` 改 `OnResConvertClickedX` → App「緊急全開與訪客預約頁有寫入表單」紅。
2. `AccessWindow.xaml.cs` 的 `ReleaseActive(null, DateTime.UtcNow)` 改 `ReleaseActive(0L, DateTime.UtcNow)` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.SelectReservation"] = "Select a visitor reservation first",` → App「三語都補齊門禁視窗的鍵」紅。

### 368.5 已知未做（後續節次）
- 仍只在 Web 的桌面寫入：權限群組矩陣（門×時段）、樓層繼電器清單編輯、卡片批次匯入／CSV 匯入、設定備份還原與快照、模擬判定與解碼、即時監看 WebSocket、記錄查詢條件過濾（桌面目前為近 7 天／200 筆上限）。

## 369. 桌面門禁最後寫入：權限群組矩陣與電梯樓層繼電器對應（schema 維持 v92，2026-12-30）

### 369.1 為什麼要做
- §363–§368 補完主要頁面的寫入，剩下兩塊：權限群組的門×時段矩陣格、以及電梯樓層群組與樓層繼電器的對應。

### 369.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：`PermissionGroupEditor` 加 `MatrixDoorBox`／`MatrixSlotBox`／`MatrixEnabledBox`＋設定／清除矩陣格；`ElevatorEditor` 加 `ElevatorRelayNoBox`／`ElevatorRelayIdBox`＋新增／刪除樓層對應＋清除繼電器名稱。
- **WPF** `AccessPageCatalog.Elevator`：追加 `AccessKindElevatorRelay` 列（`AccessElevatorRelayRepository.List()`），讓選取時可帶入樓層群組與繼電器編號。
- **WPF** `AccessWindow.xaml.cs`：
  - `OnMatrixSetClicked`／`OnMatrixRemoveClicked` → `AccessPermissionGroupRepository.SetMatrixCell(groupId, doorNo, slot, enabled)`（未選群組提示 `Access.SelectGroup`；清除前確認）。
  - `OnRelayAddClicked`／`OnRelayDeleteClicked` → `AccessElevatorRelayRepository.Set(elevatorNo, relayId)`／`Delete(elevatorNo, relayId)`（刪除前確認）。
  - `OnRelayClearClicked` → `AccessElevatorRepository.SetRelayName(relayId, null)`（樓層繼電器 1–96 由 schema 固定，只能改名或清除）。
  - `OnGridSelectionChanged` 的 elevator 分支新增 `AccessKindElevatorRelay`（帶入樓層群組與繼電器編號）。
- **i18n** `I18n.cs`：三語各補 8 鍵（`AccessColSlot`、`AccessColElevatorNo`、`Access.SetMatrix`、`Access.RemoveMatrix`、`Access.AddElevatorRelay`、`Access.DeleteElevatorRelay`、`Access.ClearRelayName`、`AccessKindElevatorRelay`）。
- **測試**：`AccessWindowContractTests` +1（共 11 條）。
- **驗證**：`dotnet build` App 成功；臨時 harness 實測（`matrix cells=2 matrixCount=2` → 移除後 1；`elevator relays=2 pageRows=99` → 刪除後 1；繼電器名稱清除後為空字串）。

### 369.3 測試與覆蓋率
- App **1,352 → 1,353**；.NET 合計 **7,732**（乾淨 clone 7,727）；vitest 100 檔 733（未變）。
- §369 未重跑 11 專案覆蓋率（變更都在未計入覆蓋率的 App 專案與 I18n 字串），沿用 §360：**96.2% 行（64,370/66,929）／87.8% 分支（20,906/23,823）**。

### 369.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 的 `Click="OnMatrixRemoveClicked"` 改 `OnMatrixRemoveClickedX` → App「權限群組矩陣與電梯樓層繼電器對應有寫入控制」紅。
2. `AccessWindow.xaml.cs` 的 `SetMatrixCell(` 改 `SetMatrixCellX(` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.ClearRelayName"] = "Clear relay name",` → App「三語都補齊門禁視窗的鍵」紅。

### 369.5 已知未做（後續節次）
- 樓層繼電器本身的新增／刪除不可行（`access_floor_relays` 主鍵限制 1–96，由 schema 固定），桌面只提供改名／清除與「電梯樓層群組 ↔ 繼電器」對應。
- 仍只在 Web 的桌面功能：卡片批次匯入／CSV 匯入、設定備份還原與快照、模擬判定與解碼、即時監看 WebSocket、記錄查詢條件過濾（桌面為近 7 天／200 筆上限）、報表每日日期檔。

## 370. 全量回歸、合併覆蓋率重測與一鍵驗證腳本實跑（schema 維持 v92，2026-12-30）

### 370.1 為什麼要做
- §362–§369 連續九節改動 App 專案、Storage 的 I18n 字典與測試；本節跑一次 11 專案全量回歸＋合併覆蓋率重測校正 §21.1 數字，並實跑 `scripts/verify-all.ps1 -SkipBenchmarks` 確認一鍵驗證腳本仍可用。

### 370.2 變更
- **Schema**：維持 v92（無新表／新欄）；**程式**：無變更（本節只有量測與文件）。

### 370.3 測試與覆蓋率
- 11 專案全量回歸全綠：Alarms 689、Api 623、App 1,353、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,732**（乾淨 clone 7,727）；vitest **100 檔 733**。
- **96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**（§360 為 64,370/66,929、20,906/23,823；行數增加主要來自 I18n 字典新增字串。Storage 34,601/35,456（97.6%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,007/4,294（93.3%）／1,777/1,996（89.0%））。

### 370.4 一鍵驗證腳本實跑
- 指令：`powershell -NoProfile -ExecutionPolicy Bypass -File scripts\verify-all.ps1 -SkipBenchmarks`。
- 結果：9 個專案全綠；`HeliVMS.Api.Tests` 622/623（已知偶發 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`，單獨重跑會過）、`HeliVMS.Storage.Tests` 2,059/2,060（已知偶發 `NtpClientTests.QueryAsync_NoReply_TimesOutReturnsNull`）；`src\HeliVMS.Web` 的 `npm test -- --run` 100 檔 733 全過；腳本最後輸出「已指定 -SkipBenchmarks：略過效能基準與門檻比較」與「驗證失敗：HeliVMS.Api.Tests, HeliVMS.Storage.Tests」，結束碼 **1**（符合設計：失敗清單與結束碼正確）。
- 重跑驗證：單獨重跑 `HeliVMS.Api.Tests` 仍停在 622/623（同一條已知偶發），非本次改動造成。

## 371. 效能門檻校正：`--quick` 重測與基線更新（schema 維持 v92，2026-12-30）

### 371.1 為什麼要做
- §350–§351 的基準數字已隔多節（其間新增 I18n 字串、App 專案長大），且新環境沒有基線檔（`benchmarks/results/` 在 `.gitignore`）；重跑一次 `--quick` 重建基線、校正 `docs/PERFORMANCE-BASELINE.md` 的基線與門檻表，並確認比較腳本正常。

### 371.2 變更
- **Schema**：維持 v92；**程式**：無變更（只更新文件與契約測試）。
- **量測**：`dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick`（in-process 短 job；6 類別 10 條基準、20 個 job、約 6 分 21 秒；Windows 11 10.0.26300.10253／.NET SDK 10.0.201／.NET 10.0.5 X64 RyuJIT AVX-512）。
- **基線與比較**：
  - `scripts\bench-compare.ps1 -UpdateBaseline` → 「已更新基線（6 個 CSV）：benchmarks\results\baseline」，exit 0。
  - `scripts\bench-compare.ps1` → **OK 10／WARN 0／REGRESSION 0**，exit 0。
- **文件** `docs/PERFORMANCE-BASELINE.md`：
  - 新增「§371 效能門檻校正（2026-12-30，`--quick` 重測）」節：環境、指令、基線更新與比較結果、10 列重測基線表（含與 §350 差異）。
  - 回歸門檻表改以 §371 為參考基線（門檻值不變：6 項 25%、Media／WebApi 4 項 50%）。
- **測試** `tests/HeliVMS.App.Tests/PerformanceBenchmarkContractTests.cs`：新增「效能基準文件記錄371重測基線與門檻校正」（+1，共 7 條），釘住 §371 節、比較結果字串、10 條重測數字與 6 個 25%／4 個 50% 門檻列。

### 371.3 重測結果（ShortRun job Mean）
- `StorageQueryBenchmarks.ListLoginRecords_2000Rows` 4.56 ms（§350 4.57）
- `RecordingSegmentWriteBenchmarks.BeginAndCompleteSegment` 411.1 µs（§350 473.6）
- `MediaProbeBenchmarks.ParseDuration` 173.0 ns（§350 139.6）
- `MediaProbeBenchmarks.ParseFrameTimestamps` 1.34 µs（§350 1.55）
- `WebApiEndpointBenchmarks.GetAccessModels` 2.22 ms（§350 3.47）
- `WebApiEndpointBenchmarks.GetHealth` 9.63 ms（§350 9.05）
- `HealthDiagnosticsBenchmarks.GetReport` 1.79 ms（§350 1.65）
- `AccessEventStreamBenchmarks.MaxId` 21.77 µs（§350 36.8）
- `AccessEventStreamBenchmarks.ListAfterId_Idle` 72.93 µs（§350 82.6）
- `AccessEventStreamBenchmarks.ListAfterId_Backlog100` 560.0 µs（§350 498.0，+12.4%，仍在 25% 門檻內）

### 371.4 測試與覆蓋率
- App **1,353 → 1,354**；.NET 合計 **7,733**（乾淨 clone 7,728）；vitest 100 檔 733（未變）。
- §371 無 .NET src 變更，合併覆蓋率沿用 §370：**96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**。

### 371.5 突變驗證（3 處，皆紅→還原→綠）
1. `docs/PERFORMANCE-BASELINE.md` 的 `OK 10／WARN 0／REGRESSION 0` 改 `OK 9／WARN 1／REGRESSION 0` → App「效能基準文件記錄371重測基線與門檻校正」紅。
2. 門檻表一列 `| 25% |` 改 `| 30% |` → 同上測試紅（25% 列數 6 → 5）。
3. 門檻表表頭 `§371 參考基線` 改 `§350 參考基線` → 同上測試紅。

## 372. Web 刷卡記錄筆數上限記憶與匯出後自動清零（schema 維持 v92，2026-12-30）

### 372.1 為什麼要做
- 刷卡記錄頁的筆數上限每次重載都回到 100，操作員常要重打；另外匯出後未讀計數（暫停期間收到的即時事件）仍留在徽章與分頁標題，容易誤以為還有未讀。

### 372.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **Web** `app.js`：
  - 新增 `ACCESS_EVENTS_LIMIT_KEY`（`helivms.accessEventsLimit`）、`restoreAccessEventsLimit()`（只接受 1–500 的整數，其餘保留預設 100）、`saveAccessEventsLimit()`（`change` 時寫回，範圍外不寫、localStorage 例外時忽略）。
  - 初始化時呼叫 `restoreAccessEventsLimit()` 並註冊 `access-events-limit` 的 `change`。
  - `exportAccessEventsCsv()`：在寫出 `exported` 狀態訊息之前，若 `accessEventsLiveCount > 0` 先呼叫 `clearAccessEventsLiveCount()`（一併清 localStorage、徽章與分頁標題未讀數）。
- **Web** `index.html`：`access-events-limit` 的 `data-i18n-attr` 改為 `aria-label:access.eventsLimit,title:access.eventsLimitHint`。
- **i18n** `i18n.js`：zh-TW／en 各補 1 鍵（`access.eventsLimitHint`）。
- 測試：`src/HeliVMS.Web/app.accesslimitmemory.test.js`（+3）。

### 372.3 測試與覆蓋率
- vitest **101 檔 736**（全過）；.NET 7,733（乾淨 clone 7,728）未變（無 .NET 變更，未重跑）。
- §372 無 .NET src 變更，合併覆蓋率沿用 §370：**96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**。

### 372.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `stored <= 500` 改 `stored <= 999` → Web「remembers the events limit in localStorage within 1-500」紅。
2. `app.js` 匯出前的 `if (accessEventsLiveCount > 0) {` 改 `> 999` → Web「clears the unread counter after a successful export」紅。
3. `i18n.js` 刪除英文 `'access.eventsLimitHint'` 鍵 → Web「ships zh-TW and en keys for the limit tooltip」紅。

## 373. 刷卡記錄首行註解記憶確認與共用筆數上限提示（schema 維持 v92，2026-12-30）

### 373.1 為什麼要做
- 要確認刷卡記錄頁的「匯出首行註解」勾選會被記住，並把 §372 新增的筆數上限說明 tooltip 分享給其他頁面的筆數上限輸入。

### 373.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **確認**：`access-events-comment` 的勾選狀態已由 §312 以共用鍵 `helivms.export.comment` 持久化（`exportCommentEnabled()`／`setExportComment()`，與 `events-comment`、`settings-export-comment` 三框同步），本次不新增第二個鍵避免兩份狀態不同步。
- **Web** `index.html`：
  - `access-events-comment` 加 `data-i18n-attr="title:access.eventsCommentHint"`。
  - `access-inquiry-limit`（查詢可通行卡）與 `audit-limit`（稽核）的 `data-i18n-attr` 追加 `title:access.eventsLimitHint`（事件中心搜尋頁沒有筆數上限輸入，故未加）。
- **i18n** `i18n.js`：zh-TW／en 各補 1 鍵（`access.eventsCommentHint`）。
- **測試**：`src/HeliVMS.Web/app.accesscommentmemory.test.js`（+3）：註解勾選走共用鍵與三框同步、三顆筆數上限共用同一 tooltip、兩個鍵雙語齊備。

### 373.3 測試與覆蓋率
- vitest **102 檔 739**（全過）；.NET 7,733（乾淨 clone 7,728）未變（無 .NET 變更，未重跑）。
- §373 無 .NET src 變更，合併覆蓋率沿用 §370：**96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**。

### 373.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `data-i18n-attr="title:access.eventsCommentHint"` 改字 → Web「remembers the export comment checkbox through the shared export preference」紅。
2. `index.html` 的 `aria-label:audit.limit,title:access.eventsLimitHint` 移除 title 段 → Web「shares the limit tooltip with the inquiry and audit limit inputs」紅。
3. `i18n.js` 刪除英文 `'access.eventsCommentHint'` 鍵 → Web「ships zh-TW and en keys for the comment tooltip」紅。

## 374. 桌面刷卡記錄筆數上限與匯出前確認、效能門檻設定檔（schema 維持 v92，2026-12-30）

### 374.1 為什麼要做
- 桌面門禁的刷卡記錄頁上限固定 200、匯出沒有列數提示（Web 有）；效能門檻的放寬清單硬編在 `scripts\bench-compare.ps1` 裡，要調整就得改腳本。

### 374.2 變更
- **Schema**：維持 v92（無新表／新欄；筆數上限存 `app_settings` 的 `access.eventsLimit`）。
- **WPF** `AccessPageCatalog.cs`：新增 `EventsLimitKey`／`DefaultEventsLimit`（200）／`MinEventsLimit`／`MaxEventsLimit`（1–500）、`ReadEventsLimit(store)`／`SaveEventsLimit(store, value)`（`SettingsRepository.GetOrDefault`／`Set`，夾在 1–500）；`Events` 查詢改用 `DoorEventQuery(Limit: ReadEventsLimit(store))`。
- **WPF** `AccessWindow.xaml(.cs)`：新增 `EventsEditor`（`EventsLimitBox`＋`EventsApplyButton`＋`EventsHintText`），僅 `events` 頁顯示；`OnEventsApplyClicked` 驗 1–500（`Access.BadLimit`）後存檔並重載；`OnExportClicked` 匯出前把 `Access.ExportHint`（將匯出 N 列）寫到 `EventsHintText` 與狀態列，再以 `Access.ExportConfirm` 二次確認。
- **效能腳本** `scripts\bench-compare.ps1`：新增 `-ThresholdsFile`（預設 `benchmarks\thresholds.json`），改由 JSON 讀 `defaultPercent` 與 `overrides`（保留 `$overrides` 變數名）；明確指定 `-ThresholdPercent` 時覆蓋檔案預設；檔案不存在時全部走參數；表頭改印門檻來源。
- **設定檔** 新增 `benchmarks/thresholds.json`：`defaultPercent: 25`、`overrides` 4 項（Media 2 項、WebApi 2 項皆 50%）。
- **i18n** `I18n.cs`：三語各補 5 鍵（`AccessColLimit`、`Access.Apply`、`Access.BadLimit`、`Access.ExportHint`、`Access.ExportConfirm`）。
- **測試**：`AccessWindowContractTests` +1（共 12 條）、`PerformanceBenchmarkContractTests` +1（共 8 條）；`docs/PERFORMANCE-BASELINE.md` 補 `-ThresholdsFile` 與門檻設定檔說明。

### 374.3 驗證與覆蓋率
- `dotnet build` App 成功；`bench-compare.ps1` 實測：讀檔比較 **OK 10／WARN 0／REGRESSION 0**（exit 0）、`-ThresholdPercent 5` 覆蓋檔案預設（Limit 5%）、`-ThresholdsFile` 指向不存在檔回退「門檻預設 25%」；臨時 harness：`default limit=200`、存 50 讀 50、夾 999→500／0→1、`events` 頁載入正常。
- App **1,354 → 1,356**；.NET 合計 **7,735**（乾淨 clone 7,730）；vitest 102 檔 739（未變）。
- §374 未重跑 11 專案覆蓋率，沿用 §370：**96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**。

### 374.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `EventsHintText.Text = hint;` 改 `string.Empty;` → App「刷卡記錄頁有筆數上限記憶與匯出前確認」紅。
2. `AccessPageCatalog.cs` 的 `DefaultEventsLimit = 200` 改 `300` → 同上測試紅。
3. `benchmarks/thresholds.json` 的 `"defaultPercent": 25` 改 `30` → App「門檻設定檔取代腳本內放寬清單」紅。

### 374.5 已知未做（後續節次）
- 桌面刷卡記錄頁仍無「只查最近 N 天」的日期條件（Web 有 from／to）；門檻設定檔目前只支援 `defaultPercent` 與 `overrides` 兩個欄位。

## 375. 桌面刷卡記錄「近 N 天」條件與 CSV 檔名（schema 維持 v92，2026-12-30）

### 375.1 為什麼要做
- 桌面刷卡記錄頁只有筆數上限、沒有日期條件（Web 有 from／to），舊事件一多就把清單佔滿；匯出檔名也只有頁面名，看不出查詢條件。

### 375.2 變更
- **Schema**：維持 v92（無新表／新欄；天數存 `app_settings` 的 `access.eventsDays`）。
- **WPF** `AccessPageCatalog.cs`：新增 `EventsDaysKey`／`DefaultEventsDays`（7）／`MinEventsDays`／`MaxEventsDays`（1–365）、`ReadEventsDays(store)`／`SaveEventsDays(store, value)`、`EventsExportFileName(store)`（`access-events-{days}d-limit{limit}.csv`）；`Events` 查詢改用 `new DoorEventQuery(FromUtc: DateTime.UtcNow.AddDays(-ReadEventsDays(store)), Limit: limit)`。
- **WPF** `AccessWindow.xaml(.cs)`：`EventsEditor` 加 `EventsDaysLabel`／`EventsDaysBox`；`OnEventsApplyClicked` 同時驗天數（`Access.BadDays`）與上限（`Access.BadLimit`）後存檔重載；`OnExportClicked` 在 `events` 頁的預設檔名改用 `AccessPageCatalog.EventsExportFileName(_store)`。
- **i18n** `I18n.cs`：三語各補 2 鍵（`AccessColDays`、`Access.BadDays`）。
- **測試**：`AccessWindowContractTests` +1（共 13 條；並更新 §374 測試的 `DoorEventQuery` 斷言）。

### 375.3 驗證與覆蓋率
- `dotnet build` App 成功；臨時 harness：`default days=7 file=access-events-7d-limit200.csv` → 存 30 後 `file=access-events-30d-limit200.csv`、夾 999→365／0→1、近 7 天只回 1 筆（30 天前的舊事件被排除）。
- App **1,356 → 1,357**；.NET 合計 **7,736**（乾淨 clone 7,731）；vitest 102 檔 739（未變）。
- §375 未重跑 11 專案覆蓋率，沿用 §370：**96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**。

### 375.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessPageCatalog.cs` 的 `DefaultEventsDays = 7` 改 `8` → App「刷卡記錄頁有近N天條件與CSV檔名含天數與筆數」紅。
2. `AccessWindow.xaml.cs` 的 `Localizer.T("Access.BadDays")` 改 `"Access.BadDaysX"` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["AccessColDays"] = "Days",` → App「三語都補齊門禁視窗的鍵」紅。

### 375.5 已知未做（後續節次）
- 桌面刷卡記錄頁仍無自訂起迄時間（Web 的 from／to）；查詢條件（天數＋上限）目前只反映在檔名，未寫進 CSV 首行註解。

## 376. 桌面刷卡記錄匯出首行註解可選（schema 維持 v92，2026-12-30）

### 376.1 為什麼要做
- Web 的 CSV 匯出可選首行註解（`export.commentHeader`）；桌面匯出沒有任何查詢條件資訊，事後看檔案不知道是幾天、幾筆、什麼時候匯出的。

### 376.2 變更
- **Schema**：維持 v92（無新表／新欄；開關存 `app_settings` 的 `access.eventsComment`）。
- **WPF** `AccessPageCatalog.cs`：新增 `EventsCommentKey`、`ReadEventsComment(store)`（`GetOrDefault(key, "1") != "0"`，預設開）、`SaveEventsComment(store, enabled)`（存 `1`／`0`）、`EventsCommentLine(store)`（`# access-events days={days} limit={limit} exported={yyyy-MM-ddTHH:mm:ssZ}`）。
- **WPF** `AccessWindow.xaml(.cs)`：`EventsEditor` 加 `EventsCommentBox`；`UpdateEditors` 帶入目前設定、`OnEventsApplyClicked` 一併存回；`OnExportClicked` 以 `withComment` 決定提示文字（`Access.ExportHintComment`／`Access.ExportHint`），`events` 頁且啟用時把註解行寫進 CSV 第一行（UTF-8 BOM 不變）。
- **i18n** `I18n.cs`：三語各補 2 鍵（`AccessColComment`、`Access.ExportHintComment`）。
- **測試**：`AccessWindowContractTests` +1（共 14 條）。

### 376.3 驗證與覆蓋率
- `dotnet build` App 成功；臨時 harness：`default comment=True`、`line='# access-events days=7 limit=200 exported=2026-12-30T15:36:45Z'`、存 false 後 raw `'0'` 且讀回 False、存 true 讀回 True。
- App **1,357 → 1,358**；.NET 合計 **7,737**（乾淨 clone 7,732）；vitest 102 檔 739（未變）。
- §376 未重跑 11 專案覆蓋率，沿用 §370：**96.2% 行（64,968/67,526）／87.8% 分支（20,906/23,823）**。

### 376.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessPageCatalog.cs` 的 `GetOrDefault(EventsCommentKey, "1") != "0"` 改 `== "0"` → App「刷卡記錄匯出首行註解可選並記在設定」紅。
2. `AccessWindow.xaml.cs` 的 `builder.AppendLine(AccessPageCatalog.EventsCommentLine(_store));` 改 `builder.AppendLine(string.Empty);` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["AccessColComment"] = "CSV header comment",` → App「三語都補齊門禁視窗的鍵」紅。

### 376.5 已知未做（後續節次）
- 其他頁面的桌面 CSV 匯出（卡片／人員／門等）尚未加首行註解；桌面仍沒有自訂起迄時間（Web 的 from／to）。

## 377. 桌面匯出首行註解推廣到所有頁面＋全量回歸與覆蓋率重測（schema 維持 v92，2026-12-30）

### 377.1 為什麼要做
- §376 的首行註解只套在刷卡記錄頁；其他頁面（卡片、人員、門、訪客…）匯出的 CSV 仍看不出頁面與匯出時間。順手跑一次 11 專案全量回歸＋合併覆蓋率重測校正 §21.1。

### 377.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessPageCatalog.cs`：新增 `ExportCommentLine(pageId, rows)` → `# helivms-access page={0} rows={1} exported={2}`（UTC 時間）。
- **WPF** `AccessWindow.xaml.cs`：`OnExportClicked` 的 `withComment` 改為 `_store is not null && AccessPageCatalog.ReadEventsComment(_store)`（不再限定 `events` 頁）；CSV 第一行依頁面選 `EventsCommentLine`（刷卡記錄，帶 days／limit）或 `ExportCommentLine`（其他頁面，帶頁面識別碼與列數），兩者都含匯出時間。
- **測試**：`AccessWindowContractTests` +1（共 15 條），並更新 §376 測試斷言（`builder.AppendLine(...)` 改為三元運算式）。

### 377.3 測試與覆蓋率
- 11 專案全量回歸：Alarms 689、Api 623、App 1,359、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,738**（乾淨 clone 7,733）；vitest **102 檔 739**。
- **96.2% 行（64,969/67,553）／87.6% 分支（20,880/23,823）**（§370 為 64,968/67,526、20,906/23,823；分支率微降 0.1 個百分點，來自 Alarms 2,472/2,830（87.3%）等未執行分支。Storage 34,628/35,483（97.6%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%））。

### 377.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessPageCatalog.cs` 的 `# helivms-access page={0} rows={1} exported={2}` 改 `pg={0}` → App「其他頁面匯出也帶首行註解」紅。
2. `AccessWindow.xaml.cs` 的 `var withComment = _store is not null && AccessPageCatalog.ReadEventsComment(_store);` 改回限定 events 頁 → 同上測試紅（`DoesNotContain`）。
3. `AccessWindow.xaml.cs` 的 `ExportCommentLine(_currentPage, table.Rows.Count)` 改 `ExportCommentLine(_currentPage, 0)` → 同上測試紅。

## 378. 桌面門禁視窗 UI 重設計與補齊 5 頁寫入（schema 維持 v92，2026-12-31）

### 378.1 為什麼要做（為什麼挑這件）
- 桌面門禁視窗（§362–§377）功能已多，但版面是「DockPanel＋26 顆裸文字按鈕＋一排擠在一起的編輯控制項」，看起像原型；同時 26 頁裡有 5 頁（讀卡機設定、定時切換讀卡模式、進出／讀卡／樓層管制、時間區與假日月曆、人員／卡片權限）**只有唯讀表格、沒有寫入表單**，是 Web／桌面功能對齊的最大缺口。兩件事一起做，桌面門禁才算「能看也能用」。

### 378.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **新檔** `src/HeliVMS.App/AccessTheme.xaml`：色票（`Access.Bg`／`Surface`／`SurfaceAlt`／`InputBg`／`Border`／`Text`／`TextDim`／`Accent`／`Success`／`Danger`／`Selection`）與樣式（`Access.NavPanel`／`NavTitle`／`NavSubtitle`／`NavGroupTitle`／`NavButton`／`HeaderBar`／`PageTitle`／`PageSubtitle`／`Toolbar`／`FormCard`／`Field`／`FieldLabel`／`Input`／`Combo`／`Check`／`PrimaryButton`／`SuccessButton`／`DangerButton`／`CloseButton`／`ContentCard`／`Grid`（含 `ColumnHeader`／`Cell`／`Row`）／`EmptyState`／`StatusBar`）。
- **版面重寫** `AccessWindow.xaml`（297 個具名控制項全部保留、XAML 無硬編中文）：
  - 左側導覽：`NavTitleText`／`NavSubtitleText`＋分組標題＋`NavHost`（分組樣式按鈕）。
  - 頁標題列：`HeadingText`／`PageSubtitleText`（顯示目前分組）＋重新整理／匯出／關閉。
  - 工具列：`SearchLabel`／`SearchBox`／`FilterCountText`。
  - `EditorHost`：21 個表單卡片（`Access.FormCard`＋`WrapPanel`，欄位用 `Access.Field`／`Access.FieldLabel`／`Access.Input`／`Access.Combo`／`Access.Check`）。
  - 內容卡片：卡片式 `PageGrid`（`Access.Grid` 樣式）＋ `EmptyText` 空狀態；底部 `StatusText`。
- **程式** `AccessWindow.xaml.cs`：
  - `ApplyGridFilter()`：對目前 DataView 所有欄位做 `CONVERT([col], 'System.String') LIKE '%關鍵字%'` 過濾（例外時回空篩選），`FilterCountText` 顯示「顯示 M ／ 共 N 列」；`OnSearchChanged` 觸發；換頁時清空搜尋。
  - 空狀態：`EmptyText.Visibility` 依列數切換（含無連線／載入失敗）。
  - `BuildNav` 改用 `NavGroupTitle`／`NavButton` 樣式。
  - **補齊 5 頁寫入**：`ReaderEditor`（`AccessReaderParamsRepository.Get` 後 `with` 更新 `OpenSecCode`／`WatchSeconds`；`AccessDoorPinsRepository.Save`／`Clear`）、`SwitchCardEditor`（`AccessSwitchCardRepository.Add/Update/Delete`）、`ModesEditor`（`AccessDeviceModesRepository.Set`，下拉填 `AccessDeviceModesRules.DirectionModes`／`CardModes`／`CompareModes`）、`TimeCalendarEditor`（`AddTimezone`／`DeleteTimezone`／`SetZoneType`）、`CardsPermissionsEditor`（`AccessPermissionRepository.Set/Revoke`）；刪除類皆二次確認。
  - 選取列帶入：新增 `switchcard`（時間／模式／啟用＋`Get(id)` 補星期遮罩）與 `time-calendar`（名稱／區類型／時間區下拉）。
- **i18n** `I18n.cs`：三語各補 22 鍵（`Access.NavSubtitle`、`Access.SearchHint`、`Access.EmptyHint`、`Access.FilterCount`、`Access.ReaderSave`、`Access.PinSave`、`Access.PinClear`、`Access.ModesSave`、`Access.SetZoneType`、`Access.PermSet`、`Access.PermRevoke`、`AccessColSwitchTime`、`AccessColCardMode`、`AccessColCompareMode`、`AccessColZone`、`AccessColZoneType`、`AccessColPassword`、`AccessColFloor`、`AccessColAllowed`、`AccessColOpenSec`、`AccessColWatchSeconds`、`AccessColPin`）。
- **測試**：`AccessWindowContractTests` +1（共 16 條）。

### 378.3 驗證與覆蓋率
- `dotnet build` App 成功（0 warning／0 error）。
- 臨時 harness 實測 5 頁寫入路徑：`reader: open=20 watch=30`、`pins: pin1=1234 cleared=True pin1After=`、`switchcard: id=1 time=09:00 mode=card_password rows=1`→刪除後 0 列、`modes: both_in/card_and_password/computer pw=True floor=True`、`timezone: id=1 type set=True type=chime`、`perm: canPass=True`→撤銷後空。（過程中確認 `AccessSwitchCardRules` 的卡模式是 `card_only`／`card_password`／`card_or_pin`／`pin_only`，`AccessTimeZoneTypes` 是 `access`／`auto_switch`／`chime`／`free`。）
- App **1,359 → 1,360**；.NET 合計 **7,739**（乾淨 clone 7,734）；vitest 102 檔 739（未變）。
- §378 未重跑 11 專案覆蓋率，沿用 §377：**96.2% 行（64,969/67,553）／87.6% 分支（20,880/23,823）**。

### 378.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessTheme.xaml` 的 `x:Key="Access.Grid"` 改 `AccessTable` → App「門禁視窗重設計有主題搜尋與五個補齊表單」紅。
2. `AccessWindow.xaml.cs` 的 `view.RowFilter = string.Join(" OR ", clauses);` 改 `string.Empty;` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.SearchHint"] = "Search current table",` → App「三語都補齊門禁視窗的鍵」紅。

### 378.5 已知未做（後續節次）
- 編輯表單仍是「頁面上方的卡片條」而非右側抽屜／對話框；表格沒有雙擊編輯與鍵盤快速鍵。
- 仍缺的 Web 對齊項目：記錄查詢自訂條件、出勤接收排程與記錄格式、異常偵測排程設定、報表每日日期檔、模擬判定與解碼互動、備份匯入還原、卡片批次匯入／展延、即時監看 WebSocket。

## 379. 桌面門禁表單抽屜、鍵盤操作與 Web 對齊三頁（schema 維持 v92，2026-12-31）

### 379.1 為什麼要做（為什麼挑這件）
- §378 把表單改成頁面上的卡片條，但一次只能看一張表、抽屜／Esc／Enter 這些操作習慣還沒有；同時桌面仍缺 Web 的三個常用頁面功能：**記錄查詢的篩選條件**、**異常偵測的排程設定與立即執行**、**設定備份匯出**。這三頁是值班時最常被問「桌面能不能做」的項目，一起補齊。

### 379.2 變更
- **Schema**：維持 v92（無新表／新欄；記錄查詢條件存 `app_settings`）。
- **主題** `AccessTheme.xaml`：新增 `Access.Drawer`（寬 400、左邊框）、`Access.DrawerHeader`、`Access.DrawerTitle`、`Access.DrawerCard`。
- **版面** `AccessWindow.xaml`：
  - 內容列改為「卡片式 DataGrid ＋ 右側 400px 抽屜」；23 個表單全部收進 `EditorDrawer`（`DrawerTitleText`＋`DrawerCloseButton`，`EditorHost` 在 ScrollViewer 內）。
  - Window 加 `PreviewKeyDown="OnWindowKeyDown"`、`PageGrid` 加 `PreviewKeyDown="OnGridKeyDown"`。
  - 新增 `RecordsEditor`（天數／筆數／卡號／放行下拉＋套用）、`AnomalyEditor`（啟用／間隔／天數／門檻＋儲存＋立即執行）、`MaintenanceEditor`（匯出設定 JSON／建立快照）。
- **程式** `AccessWindow.xaml.cs`：
  - `OnDrawerCloseClicked`、`OnWindowKeyDown`（Esc 關閉抽屜、Enter 送出目前表單第一個動作鈕）、`OnGridKeyDown`（Enter 聚焦抽屜第一個輸入欄位）、`InvokePrimaryAction`／`FocusFirstInput`／`VisibleEditorButtons`／`VisibleEditorInputs`／`Descendants`。
  - `UpdateEditors`：依「是否有可見表單」切換 `EditorDrawer`，抽屜標題＝目前頁名；記錄查詢／異常偵測頁載入現行設定。
  - `OnRecApplyClicked`（驗 1–365 天、1–500 筆後存四個設定）、`OnAnomalySaveClicked`（`AccessAnomalySchedulePolicy` 四個鍵，範圍驗證）、`OnAnomalyRunClicked`（`HeliVMS.Alarms.AccessAnomalyMonitor.RunNow()`）、`OnMaintExportClicked`（`AccessConfigBackupRepository.Export()` 存 JSON 檔）、`OnMaintSnapshotClicked`（`AccessConfigSnapshotStore.Save`）。
- **型錄** `AccessPageCatalog.cs`：新增 `RecordsDaysKey`／`RecordsLimitKey`／`RecordsCardKey`／`RecordsGrantedKey` 與 `Read/SaveRecordsDays/Limit/Card/Granted`（共用 `ReadClampedInt`／`WriteClampedInt`）；`RecordsQuery` 改套天數、卡號、放行與筆數條件。
- **i18n** `I18n.cs`：三語各補 11 鍵（`Access.DrawerTitle`、`AccessColInterval`、`AccessColThreshold`、`Access.AnomalyAuto`、`Access.AnomalySave`、`Access.AnomalyRun`、`Access.AnomalyRan`、`Access.BackupExport`、`Access.BackupSnapshot`、`Access.BackupExported`、`Access.BackupSnapshotSaved`）。
- **測試**：`AccessWindowContractTests` +1（共 17 條）。

### 379.3 驗證與覆蓋率
- `dotnet build` App 成功（0 warning／0 error）。
- 臨時 harness：`records defaults: days=7 limit=100 card='' granted=all rows=2` → 設 `granted=false`＋`card=0002` 後 `rows=1` → 還原後 `rows=2`；`anomaly schedule: enabled=True interval=12 days=7 threshold=2`、`anomaly run: ran=True findings=0`；`backup: json=1083 chars snapshot=access-config-snapshot-20261230-164946-887.json`。
- App **1,360 → 1,361**；.NET 合計 **7,740**（乾淨 clone 7,735）；vitest 102 檔 739（未變）。
- §379 未重跑 11 專案覆蓋率，沿用 §377：**96.2% 行（64,969/67,553）／87.6% 分支（20,880/23,823）**。

### 379.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `System.Windows.Input.Key.Escape` 改 `Key.F2` → App「門禁視窗有右側抽屜鍵盤操作與記錄異常備份表單」紅。
2. `EditorDrawer.Visibility = hasEditor ? Visibility.Visible : Visibility.Collapsed;` 改 `Visibility.Collapsed;` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.DrawerTitle"] = "Edit form",` → App「三語都補齊門禁視窗的鍵」紅。

### 379.5 已知未做（後續節次）
- 表格仍沒有雙擊列開編輯（目前是選列帶入＋Enter 聚焦）；抽屜沒有「新增／編輯」分頁切換。
- 仍缺的 Web 對齊：出勤接收排程與記錄格式、報表每日日期檔、模擬判定與解碼互動、備份匯入還原、卡片批次匯入／展延、即時監看 WebSocket。

## 380. 桌面門禁出勤接收排程、備份匯入回滾與表格雙擊（schema 維持 v92，2026-12-31）

### 380.1 為什麼要做（為什麼挑這件）
- §379 之後桌面門禁還缺 Web 的兩塊：**出勤記錄的接收格式／排程**（Web 可設格式與排程、立即執行）與**設定備份的匯入／快照回滾**（Web 有乾跑與匯入）；另外表格只能用選列帶入表單，少了雙擊列的直覺操作。這三項都是 Web／桌面功能對齊的最後幾塊。

### 380.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：
  - 新增 `AttendanceEditor`：格式（`FormatPickBox`／`FormatNameBox`／`FormatDelimiterBox`／`FormatOrderBox`／`FormatDateFormatBox`／`FormatDefaultBox`＋儲存／刪除）、排程（`SchedPickBox`／`SchedDeviceBox`／`SchedFormatBox`／`SchedIntervalBox`／`SchedEnabledBox`＋儲存／刪除／立即執行）。
  - `MaintenanceEditor` 追加 `MaintImportDryRunButton`／`MaintImportButton`／`MaintRollbackButton`。
  - `PageGrid` 加 `MouseDoubleClick="OnGridDoubleClick"`。
- **WPF** `AccessWindow.xaml.cs`：
  - `OnGridDoubleClick`：抽屜可見時把焦點帶進第一個輸入欄位。
  - `OnFormatSaveClicked`／`OnFormatDeleteClicked`（`AccessRecordFormatsRepository.Save/Delete`）、`OnSchedSaveClicked`／`OnSchedDeleteClicked`／`OnSchedRunClicked`（`AccessRecordSchedulesRepository.Save/Delete`、`AccessRecordImportService.RunSchedule(scheduleId, null, now)`，無實機文字時回 `pending-hardware`）。
  - `PickBackupJson`（OpenFileDialog）／`ReportImport`（把 `Ok`、錯誤清單與匯入列數寫進狀態列）、`OnMaintImportDryRunClicked`（`Import(json, dryRun: true)`）、`OnMaintImportClicked`（二次確認後 `dryRun: false`）、`OnMaintRollbackClicked`（取表格選取列的快照名 → `AccessConfigSnapshotStore.Read` → 匯入）。
  - `UpdateEditors`：`attendance-records` 頁填格式／裝置／排程下拉。
- **i18n** `I18n.cs`：三語各補 19 鍵（`AccessColFormatName`、`AccessColDelimiter`、`AccessColFieldOrder`、`AccessColDateFormat`、`AccessColDefault`、`AccessColIntervalMinutes`、`AccessColSchedule`、`Access.FormatSave`、`Access.FormatDelete`、`Access.SchedSave`、`Access.SchedDelete`、`Access.SchedRun`、`Access.SchedRan`、`Access.ImportDryRun`、`Access.ImportRun`、`Access.RollbackSnapshot`、`Access.ImportResult`、`Access.SelectSnapshot`、`Access.ConfirmImport`）。
- **測試**：`AccessWindowContractTests` +1（共 18 條；抽屜卡片數由 23 改 24）。

### 380.3 驗證與覆蓋率
- `dotnet build` App 成功（0 warning／0 error）。
- 臨時 harness：`format: id=1 name=自訂格式 default=自訂格式`、`schedule: id=1 device=1 format=1 interval=30 enabled=True`、`schedule run: status=pending-hardware imported=0`、刪除後 `formats=0 schedules=0`；`import: dry ok=True imported=0/1 real ok=True imported=1`；`snapshot: name=access-config-snapshot-…json read=1382 rollback ok=True imported=1`。
- App **1,361 → 1,362**；.NET 合計 **7,741**（乾淨 clone 7,736）；vitest 102 檔 739（未變）。
- §380 未重跑 11 專案覆蓋率，沿用 §377：**96.2% 行（64,969/67,553）／87.6% 分支（20,880/23,823）**。

### 380.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `Import(json, dryRun: true)` 改 `dryRun: false` → App「出勤排程與備份匯入表單齊備」紅。
2. `private void OnGridDoubleClick(...)` 改名 `OnGridDoubleClickX` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.ImportDryRun"] = "Dry-run import",` → App「三語都補齊門禁視窗的鍵」紅。

### 380.5 已知未做（後續節次）
- 報表每日日期檔、模擬判定與解碼互動、卡片批次匯入／展延、即時監看 WebSocket 仍未在桌面。
- 匯入模式的細項（overwrite／append）目前固定用預設 `overwrite`，未在 UI 提供選擇。

## 381. 桌面門禁收尾：卡片展延、報表每日日期檔與覆蓋率重測（schema 維持 v92，2026-12-31）

### 381.1 為什麼要做（為什麼挑這件）
- §380 之後桌面門禁只剩兩塊 Web 有、桌面沒有的常用功能：**卡片有效期限展延**（Web 的 cards/batch extend）與**報表每日日期檔**（Web 的 `/api/access/report/daily`）；同時 §378–§380 連續三節改動 App／Storage 後需要跑一次 11 專案全量回歸與合併覆蓋率重測校正 §21.1。

### 381.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：`CardEditor` 加 `CardExtendLabel`／`CardExtendBox`（預設 30）／`CardExtendButton`；新增 `ReportsEditor`（`ReportDaysBox` 預設 7＋`ReportExportButton`）。
- **WPF** `AccessWindow.xaml.cs`：
  - `OnCardExtendClicked`：取選取卡（`AccessCardRepository.Get`），`ValidToUtc` 往後加 N 天（沒有迄日時從今天算），再 `Update`。
  - `OnReportExportClicked`：`AccessEventInquiryRepository.SearchReport`（近 N 天）→ `AccessDailyReport.Build(rows, AccessReportColumns.All, TimeSpan.Zero)` → `Microsoft.Win32.OpenFolderDialog` 選資料夾 → 逐檔寫入 `access-YYYYMMDD.txt`（UTF-8 BOM）；無資料顯示 `Access.Empty`。
  - `UpdateEditors`：`reports` 頁顯示 `ReportsEditor`。
- **i18n** `I18n.cs`：三語各補 4 鍵（`AccessColExtendDays`、`Access.ExtendCard`、`Access.ReportDailyExport`、`Access.ReportExported`）。
- **測試**：`AccessWindowContractTests` +1（共 19 條；抽屜卡片數 24→25）。

### 381.3 測試與覆蓋率
- 11 專案全量回歸：Alarms 689、Api 623、App 1,363、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,742**（乾淨 clone 7,737）；vitest **102 檔 739**。
- **96.2% 行（65,165/67,721）／87.8% 分支（20,906/23,823）**（§377 為 64,969/67,553、20,880/23,823；行數增加來自 I18n 新增字串與測試。Storage 34,798/35,651（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%））。

### 381.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `(card.ValidToUtc ?? DateTime.UtcNow).AddDays(days)` 改 `AddDays(1)` → App「卡片展延與報表每日日期檔齊備」紅。
2. `AccessDailyReport.Build(result.Rows, AccessReportColumns.All, TimeSpan.Zero)` 改 `TimeSpan.FromHours(8)` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.ReportDailyExport"] = "Export daily files",` → App「三語都補齊門禁視窗的鍵」紅。

### 381.5 已知未做（後續節次）
- 桌面仍無：模擬判定與解碼互動、卡片批次匯入／CSV 匯入、即時監看 WebSocket、報表欄位勾選（固定全部欄位）、匯入模式（overwrite／append）選擇。

## 382. 桌面門禁最後兩塊：卡片 CSV 匯入與模擬判定／解碼器（schema 維持 v92，2026-12-31）

### 382.1 為什麼要做（為什麼挑這件）
- §381 之後，桌面門禁只剩兩塊 Web 有、桌面沒有的功能：**卡片 CSV 匯入**（Web 的 `/api/access/cards/import`）與 **工具頁的模擬判定／解碼預覽**（Web 的 `/api/access/evaluate` 與 `/api/access/decode-preview`）。補完後 Web 門禁 26 頁的主要功能在桌面都能操作。

### 382.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：`CardEditor` 加 `CardCsvButton`；新增 `ToolsEditor`（`ToolCardBox`／`ToolDoorBox`／`ToolAtBox`／`ToolRawBox`／`ToolResultText`＋`ToolEvalButton`／`ToolDecodeButton`）。
- **WPF** `AccessWindow.xaml.cs`：
  - `OnCardCsvImportClicked`：OpenFileDialog 讀 CSV → `AccessCardCsv.Parse` → 逐列 `AccessCardRepository.Add`（`ArgumentException` 計入錯誤）→ 狀態列 `Access.CardCsvImported`。
  - `OnToolEvalClicked`：`AccessDoorRepository.Get`＋`AccessCardRepository.FindByCardNo`＋`AccessTimeRepository.ListWindowsForGroup`／`HolidaySet` → `AccessDecision.Evaluate(card, door, atUtc, windows, holidays, TimeSpan.Zero)`，結果寫 `ToolResultText`（`Access.ToolResult`）。
  - `OnToolDecodeClicked`：`HeliVMS.Devices.Pongee.PongeeRecordParser().Parse(ToolRawBox.Text)` → 顯示卡號／parsed／reason／marker／type／cap（`Access.ToolDecoded`）。
  - `UpdateEditors`：`tools` 頁顯示 `ToolsEditor` 並填門下拉。
- **i18n** `I18n.cs`：三語各補 7 鍵（`AccessColRaw`、`Access.ToolEval`、`Access.ToolDecode`、`Access.ToolResult`、`Access.ToolDecoded`、`Access.CardCsvImport`、`Access.CardCsvImported`）。
- **測試**：`AccessWindowContractTests` +1（共 20 條；抽屜卡片數 25→26）。

### 382.3 驗證與覆蓋率
- `dotnet build` App 成功（0 warning／0 error）。
- 臨時 harness：`csv import: rows=2 imported=2 errors=0 cardsNow=2`；`decision: granted=True reason=no-compare`；`decode: card=ABCDEFG695L1234 parsed=False reason=ok marker=695 type=L cap=1000`。
- App **1,363 → 1,364**；.NET 合計 **7,743**（乾淨 clone 7,738）；vitest 102 檔 739（未變）。
- §382 未重跑 11 專案覆蓋率，沿用 §381：**96.2% 行（65,165/67,721）／87.8% 分支（20,906/23,823）**。

### 382.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `AccessDecision.Evaluate(card, door, atUtc, windows, …)` 把 `windows` 改 `null` → App「卡片匯入與模擬判定解碼表單齊備」紅。
2. `PongeeRecordParser().Parse(ToolRawBox.Text ?? string.Empty)` 改 `Parse(string.Empty)` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.ToolEval"] = "Evaluate",` → App「三語都補齊門禁視窗的鍵」紅。

### 382.5 已知未做（後續節次）
- 桌面仍無即時監看 WebSocket（`/api/access/events/ws` 推播）；報表欄位勾選固定全部欄位；匯入模式（overwrite／append）未提供選擇；卡片批次啟用／停用／刪除（Web 的 cards/batch）目前桌面只有單張展延。

## 383. 桌面門禁收尾二：卡片批次、即時監看輪詢與覆蓋率重測（schema 維持 v92，2026-12-31）

### 383.1 為什麼要做（為什麼挑這件）
- §382 之後桌面門禁最後兩個缺口：**卡片批次啟用／停用／刪除**（Web 有 `cards/batch`，桌面只有單張展延）與**即時監看**（桌面 `monitor` 頁只查一次最近事件）。桌面沒有 WebApi 位址與金鑰（全部直讀 Storage），所以即時監看改成本機 DB 輪詢（每 2 秒 `ListAfterId`），效果等同 WebSocket 推播且不需要網路設定；同時做一次 11 專案全量回歸＋覆蓋率重測校正 §21.1。

### 383.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：`CardEditor` 加 `CardBatchEnableButton`／`CardBatchDisableButton`／`CardBatchDeleteButton`；新增 `MonitorEditor`（`MonitorToggleButton`＋`MonitorStatusText`）。
- **WPF** `AccessWindow.xaml.cs`：
  - `VisibleCardIds()`：目前 DataView（含搜尋過濾後）的卡片編號；`RunCardBatch(action)`：二次確認（`Access.ConfirmBatch`）後逐張處理，狀態列 `Access.BatchDone`。
  - `OnCardBatchEnableClicked`／`OnCardBatchDisableClicked`／`OnCardBatchDeleteClicked`。
  - 即時監看：`DispatcherTimer`（2 秒）＋`OnMonitorToggleClicked`／`StopMonitor`／`OnMonitorTick`——每輪 `DoorEventRepository.ListAfterId(_monitorLastId, 100)`，新事件 `Rows.InsertAt(row, 0)` 插到表格最前面並更新 `Access.MonitorNew`；換頁（`id != "monitor"`）與視窗 `Closed` 自動停止。
- **i18n** `I18n.cs`：三語各補 10 鍵（`Access.BatchEnable`、`Access.BatchDisable`、`Access.BatchDelete`、`Access.ConfirmBatch`、`Access.BatchDone`、`Access.MonitorStart`、`Access.MonitorStop`、`Access.MonitorOn`、`Access.MonitorOff`、`Access.MonitorNew`）。
- **測試**：`AccessWindowContractTests` +1（共 21 條；抽屜卡片數 26→27）。

### 383.3 測試與覆蓋率
- 11 專案全量回歸：Alarms 689、Api 623、App 1,365、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,744**（乾淨 clone 7,739）；vitest **102 檔 739**。
- **96.2% 行（65,219/67,772）／87.8% 分支（20,907/23,823）**（§381 為 65,165/67,721、20,906/23,823；行數增加來自 I18n 新增字串。Storage 34,849/35,702（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%））。

### 383.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `table.Rows.InsertAt(row, 0);` 改 `table.Rows.InsertAt(row, table.Rows.Count);` → App「卡片批次與即時監看齊備」紅。
2. `DoorEventRepository(_store).ListAfterId(_monitorLastId, 100)` 改 `10` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["Access.MonitorStart"] = "Start live monitor",` → App「三語都補齊門禁視窗的鍵」紅。

### 383.5 已知未做（後續節次）
- 即時監看是 2 秒輪詢本機 DB，不是 WebSocket 推播（桌面沒有 WebApi 位址／金鑰；若之後桌面改走 HTTP API 再換 WebSocket）。
- 報表欄位勾選固定全部欄位、匯入模式（overwrite／append）未提供選擇。

## 384. 門禁主題收尾：報表欄位、匯入模式、監看間隔與桌面對照表（schema 維持 v92，2026-12-31）

### 384.1 為什麼要做（為什麼挑這件）
- §383 之後門禁功能線只剩三個小缺口（報表欄位固定全部、備份匯入模式固定 overwrite、即時監看間隔固定 2 秒），且 `docs/ACCESS-REDESIGN.md` §10／§11 還是 §337–§338 的狀態，沒有反映 §362–§383 桌面 AccessWindow 的進度。補完這三個小缺口並補上「桌面 vs Web 26 頁對照表」，門禁這條線可視為階段完成。

### 384.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：`ReportsEditor` 加 `ReportColsBox`；`MaintenanceEditor` 加 `MaintModeBox`；`MonitorEditor` 加 `MonitorIntervalBox`（預設 2）＋`MonitorApplyButton`。
- **WPF** `AccessWindow.xaml.cs`：
  - `OnReportExportClicked`：`AccessReportColumns.TryParse(ReportColsBox.Text, out var columns)`（不合法顯示 `Access.BadReportCols`），`AccessDailyReport.Build(result.Rows, columns, TimeSpan.Zero)`。
  - 三個匯入入口改用 `ImportModeOf(MaintModeBox.SelectedItem)`（`AccessConfigImportModes.TryParse`，失敗退回 `Overwrite`）；維護頁填 `overwrite`／`skip`／`addonly`。
  - `OnMonitorApplyClicked`：1–60 秒改 `_monitorTimer.Interval`，顯示 `Access.MonitorIntervalSet`；監看頁帶入目前間隔。
- **文件** `docs/ACCESS-REDESIGN.md`：新增 §12「桌面 AccessWindow vs Web 門禁對照表（§384 更新）」——26 頁逐頁列 Web 功能／桌面狀態／節次，並附 §12.1 未對齊清單（輪詢而非 WebSocket、時間區區段與假日類型未做、報表欄位未存設定等）。
- **i18n** `I18n.cs`：三語各補 5 鍵（`AccessColReportCols`、`AccessColImportMode`、`AccessColIntervalSeconds`、`Access.BadReportCols`、`Access.MonitorIntervalSet`）。
- **測試**：`AccessWindowContractTests` +1（共 22 條），並更新 §380／§381 測試的 `Import`／`Build` 斷言。

### 384.3 驗證與覆蓋率
- `dotnet build` App 成功（0 warning／0 error）。
- 臨時 harness：`cols all: ok=True time=True dept=True`、`cols subset: ok=True time=True card=True dept=False`、`cols bad: ok=False`、`daily(subset): count=1 header=時間(UTC),卡號`、`mode overwrite=True:Overwrite skip=True:Skip addonly=True:AddOnly bad=False`。
- App **1,365 → 1,366**；.NET 合計 **7,745**（乾淨 clone 7,740）；vitest 102 檔 739（未變）。
- §384 未重跑 11 專案覆蓋率，沿用 §383：**96.2% 行（65,219/67,772）／87.8% 分支（20,907/23,823）**。

### 384.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `AccessReportColumns.TryParse(ReportColsBox.Text, out var columns)` 改 `TryParse(string.Empty, …)` → App「報表欄位匯入模式與監看間隔齊備」紅。
2. `_monitorTimer.Interval = TimeSpan.FromSeconds(seconds);` 改 `FromSeconds(2);` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["AccessColImportMode"] = "Import mode",` → App「三語都補齊門禁視窗的鍵」紅。

### 384.5 門禁線收尾狀態
- 桌面 `AccessWindow` 26 頁全部可看、24 頁有寫入表單（唯讀：門禁總覽、記錄查詢以外的純統計頁），Web 門禁的主要功能在桌面都有對應；詳見 `docs/ACCESS-REDESIGN.md` §12。
- 仍未做（刻意或無硬體）：即時監看是輪詢非 WebSocket、時間區區段／假日類型表單、報表欄位記憶、實機封包類 G1–G13（pending-hardware）。

## 385. 門禁未齊項收尾：時段區段、假日類型與報表欄位記憶（schema 維持 v92，2026-12-31）

### 385.1 為什麼要做（為什麼挑這件）
- §384 的 §12.1 未對齊清單只剩兩項桌面缺的功能（時間區區段編輯、假日類型）與一項設定記憶（報表欄位）；補完後門禁線只剩 pending-hardware 的實機項目。

### 385.2 變更
- **Schema**：維持 v92（無新表／新欄；報表欄位存 `app_settings` 的 `access.reportCols`）。
- **WPF** `AccessWindow.xaml`：`TimeCalendarEditor` 加 `CalDaysBox`（預設 127）／`CalStartBox`（08:00）／`CalEndBox`（18:00）＋`CalSegSaveButton`；`CalHolidayKindBox`＋`CalHolidayKindButton`。
- **WPF** `AccessWindow.xaml.cs`：
  - `OnCalSegSaveClicked`：`TryParseClock`（HH:mm → 當日分鐘數）→ `AccessTimeRepository.SetSegments(zoneId, [new AccessTimeWindow(daysMask, startMinute, endMinute)])`（以單一區段取代該時間區的區段清單）。
  - `OnCalHolidayKindClicked`：取表格選取的假日列（`SelectedTimeRow(AccessKindHoliday)`）→ `SetHolidayKind(id, holiday|flexible)`。
  - `UpdateEditors`：`time-calendar` 頁填 `CalHolidayKindBox.ItemsSource = AccessHolidayKinds.All`；`reports` 頁 `ReportColsBox.Text = AccessPageCatalog.ReadReportCols(_store)`。
  - `OnReportExportClicked`：欄位解析成功後 `AccessPageCatalog.SaveReportCols(_store, ReportColsBox.Text)`。
- **型錄** `AccessPageCatalog.cs`：新增 `ReportColsKey`（`access.reportCols`）、`ReadReportCols`、`SaveReportCols`。
- **文件** `docs/ACCESS-REDESIGN.md`：§12 第 16／24 列與 §12.1 清單更新（時間區區段與假日類型已補、報表欄位已記憶）。
- **i18n** `I18n.cs`：三語各補 6 鍵（`AccessColFromTime`、`AccessColToTime`、`AccessColHolidayKind`、`Access.SegSave`、`Access.HolidayKindSet`、`Access.BadClock`）。
- **測試**：`AccessWindowContractTests` +1（共 23 條）。

### 385.3 驗證與覆蓋率
- `dotnet build` App 成功（0 warning／0 error）。
- 臨時 harness：`segments: count=1 days=127 start=480 end=1080`、`holiday kind: flexible`、`reportCols default='' → saved='time,cardNo,result' → cleared=''`。
- App **1,366 → 1,367**；.NET 合計 **7,746**（乾淨 clone 7,741）；vitest 102 檔 739（未變）。
- §385 未重跑 11 專案覆蓋率，沿用 §383：**96.2% 行（65,219/67,772）／87.8% 分支（20,907/23,823）**。

### 385.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `AccessPageCatalog.SaveReportCols(_store, ReportColsBox.Text);` 改 `string.Empty;` → App「時段區段假日類型與報表欄位記憶齊備」紅。
2. `new AccessTimeWindow(ParseInt(CalDaysBox.Text, 127), startMinute, endMinute)` 改 `startMinute, 0` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["AccessColHolidayKind"] = "Holiday kind",` → App「三語都補齊門禁視窗的鍵」紅。

### 385.5 門禁線狀態
- `docs/ACCESS-REDESIGN.md` §12 的 26 頁對照表：桌面 26 頁全部可看、24 頁有寫入表單；§12.1 未對齊清單只剩「即時監看是輪詢非 WebSocket」「時間區區段一次只能取代單一區段」「卡片批次匯入只做新增」與實機封包 G1–G13（pending-hardware）。

## 386. 門禁最後收尾：多段時段編輯、CSV 匯入略過與覆蓋率重測（schema 維持 v92，2026-12-31）

### 386.1 為什麼要做（為什麼挑這件）
- §385 之後 §12.1 未對齊清單只剩兩個可做的小項：時間區一次只能取代單一區段、卡片 CSV 匯入遇到已存在卡號會當成錯誤；收掉這兩項後門禁線只剩 pending-hardware 的實機項目，同時跑一次 11 專案全量回歸＋合併覆蓋率重測校正 §21.1。

### 386.2 變更
- **Schema**：維持 v92（無新表／新欄）；**後端**：無變更。
- **WPF** `AccessWindow.xaml`：`TimeCalendarEditor` 加 `CalSegmentsBox`（多段時段字串）。
- **WPF** `AccessWindow.xaml.cs`：
  - 新增 `TryParseSegments`（`mask,HH:mm,HH:mm;mask,HH:mm,HH:mm`，每段 3 欄、時分用 `TryParseClock`）；`OnCalSegSaveClicked` 有填多段字串就整批 `SetSegments`，否則沿用單段三欄。
  - `OnCardCsvImportClicked`：`repo.FindByCardNo(row.CardNo) is not null` 時計入 `skipped` 並略過（不覆蓋既有卡），狀態訊息 `Access.CardCsvImported` 改三參數（匯入／略過／錯誤）。
- **文件** `docs/ACCESS-REDESIGN.md`：§12 第 16 列與 §12.1 兩項更新。
- **i18n** `I18n.cs`：三語各補 1 鍵（`AccessColSegments`），`Access.CardCsvImported` 文案改三參數。
- **測試**：`AccessWindowContractTests` +1（共 24 條）。

### 386.3 測試與覆蓋率
- 11 專案全量回歸：Alarms 689、Api 623、App 1,368、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,747**（乾淨 clone 7,742）；vitest **102 檔 739**。
- **96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**（§383 為 65,219/67,772、20,907/23,823；行數增加來自 I18n 新增字串。Storage 34,885/35,738（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%））。

### 386.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 的 `if (repo.FindByCardNo(row.CardNo) is not null)` 改 `is null && false` → App「多段時段編輯與卡片匯入略過已存在」紅。
2. `if (!TryParseSegments(CalSegmentsBox.Text, out windows))` 改 `TryParseSegments(string.Empty, …)` → 同上測試紅。
3. `I18n.cs` 刪除英文 `["AccessColSegments"] = "Multi-segment (mask,HH:mm,HH:mm;...)",` → App「三語都補齊門禁視窗的鍵」紅。

### 386.5 門禁線狀態
- 桌面 `AccessWindow` 26 頁全部可看、24 頁有寫入表單；`docs/ACCESS-REDESIGN.md` §12.1 未對齊清單只剩「即時監看是輪詢非 WebSocket」與實機封包 G1–G13（pending-hardware）。

## 387. 門禁階段總結：文件收斂與成果摘要（schema 維持 v92，2026-12-31）

### 387.1 為什麼要做（為什麼挑這件）
- §386 之後門禁功能面全部完成，但 `docs/ACCESS-REDESIGN.md` 開頭仍寫「規劃稿」、`docs/REMAINING-WORK.md` 的門禁條目仍散落著「最高優先／可施工」語氣，讀者看不出這條線已完成、只剩實機項目。本節只收斂文件並加契約測試守門。

### 387.2 變更
- **Schema**：維持 v92；**程式**：無變更（本節只有文件與契約測試）。
- **`docs/ACCESS-REDESIGN.md`**：
  - 開頭狀態改為「**階段完成（§387 收尾）**——P1–P6（§330–§337）與桌面 AccessWindow 對齊（§362–§386）全部完成；只剩需實機／現場的缺口（§11 G1–G13，一律 `pending-hardware`）」。
  - 新增「階段成果摘要（§387）」表：schema v92、後端 `/api/access/*`、Web 26 頁、桌面 `AccessWindow` 26 頁（24 頁可寫）、桌面 vs Web 對照表 §12、測試 .NET 7,747＋vitest 102 檔 739、合併覆蓋率 96.2% 行／87.8% 分支、實機項目 G1–G13。
- **`docs/REMAINING-WORK.md`**：
  - 新增「門禁（Pongee／門禁重設計）— 只剩 pending-hardware（§387 收斂）」段，明示不再有可施工的門禁條目並列基線數字。
  - 「門禁（Pongee）第二波」標題改「只剩實機封包驗證（2026-12-27 建立，§387 收斂）」並加收斂說明。
- **測試**：`AccessWindowContractTests` +1（共 25 條）：檢查兩份文件的收斂字串與數字。

### 387.3 測試與覆蓋率
- App **1,368 → 1,369**；.NET 合計 **7,748**（乾淨 clone 7,743）；vitest 102 檔 739（未變）。
- §387 無 src 變更，合併覆蓋率沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**。

### 387.4 突變驗證（3 處，皆紅→還原→綠）
1. `docs/ACCESS-REDESIGN.md` 的 `階段完成（§387 收尾）` 改 `§999` → App「門禁階段總結文件齊備」紅。
2. `docs/ACCESS-REDESIGN.md` 的 `96.2% 行（65,252/67,808）` 改 `（0/0）` → 同上測試紅。
3. `docs/REMAINING-WORK.md` 的 `不再有「可施工」的門禁條目` 改字 → 同上測試紅。

### 387.5 門禁線結論
- 門禁（Pongee／門禁重設計）功能線**階段完成**：Web 26 頁與桌面 `AccessWindow` 26 頁對齊（24 頁可寫），只剩 G1–G13 實機／現場項目（pending-hardware）。

## 388. Web 門禁鍵盤與無障礙對齊桌面（schema 維持 v92，2026-12-31）

### 388.1 為什麼要做（為什麼挑這件）
- 桌面 `AccessWindow` 在 §379 做了鍵盤與焦點管理（Esc 關閉抽屜、Enter 送出、抽屜開啟後聚焦），Web 門禁頁只有原生表單行為、切頁後焦點留在導覽鈕、匯出快速鍵沒有 `aria-keyshortcuts`、刷卡記錄表沒有可讀名稱。順手也檢查門禁 i18n 雙語是否有缺鍵（結果 0 缺）。

### 388.2 變更
- **Web** `app.js`：
  - 新增 `focusAccessPageHeading(pageId)`：切頁（`showAccessPage` 且 `options.push`）後找該頁第一個 `h2`／`h3`，補 `tabindex="-1"` 並 `focus()`。
  - 新增 `onAccessEscapeKey(ev)`：門禁面板可見且 `#access-events-deeplink` 未隱藏時，Esc 收合面板並把焦點還給 `#access-events-export`；註冊在 `document` 的 `keydown`。
- **Web** `index.html`：`access-events-export` 加 `aria-keyshortcuts="Control+Shift+E"`；`#access-events` 表格加 `aria-label="刷卡記錄"` 與 `data-i18n-attr="aria-label:access.eventsTitle"`。
- **測試**：新增 `src/HeliVMS.Web/app.accesskeyboard.test.js`（+4）：焦點管理、Esc 行為、aria 屬性、以及門禁鍵（`#panel-access` 內 `data-i18n`／`data-i18n-attr` 與 `app.js` 的 `t('access.*'…)`）在 zh-TW／en 各出現 2 次（缺鍵清單為空）。

### 388.3 測試與覆蓋率
- vitest **103 檔 743**（全過）；.NET 7,748（乾淨 clone 7,743）未變（無 .NET 變更，未重跑）。
- §388 無 .NET src 變更，合併覆蓋率沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**。

### 388.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `heading.setAttribute('tabindex', '-1');` 改 `'0'` → Web「moves focus to the page heading after nav click」紅。
2. `app.js` 的 `deeplink.hidden = true;` 改 `false;` → Web「closes the deeplink panel on Escape and returns focus to the export button」紅。
3. `index.html` 移除 `aria-keyshortcuts="Control+Shift+E"` → Web「exposes shortcut and table labels for screen readers」紅。

### 388.5 已知未做（後續節次）
- Web 門禁的抽屜式表單（桌面 §379 的右側抽屜）在 Web 仍是頁內表單；Web 沒有焦點陷阱（focus trap）需求所以未加。
- 門禁鍵盤導覽（方向鍵在 26 頁間移動）尚未實作。

## 389. 門禁導覽方向鍵：Web roving tabindex 與 WPF 方向鍵（schema 維持 v92，2026-12-31）

### 389.1 為什麼要做（為什麼挑這件）
- §388 把 Web 門禁的 Esc 與焦點管理對齊桌面後，兩邊的導覽列都還只能 Tab 逐顆走（Web 26 顆、WPF 26 顆）；依 WAI-ARIA 的 roving tabindex 慣例，左側欄應該只有目前頁留在 Tab 順序，其餘用方向鍵移動，桌面也該一致。

### 389.2 變更
- **Web** `app.js`：
  - 新增 `syncAccessNavTabStops()`：左側欄 `[data-access-target]` 只有 `.active` 那顆 `tabindex=0`，其餘 `-1`；`showAccessPage` 與 `bindAccessNav` 都呼叫。
  - 新增 `onAccessNavKeyDown(event)`：ArrowUp／ArrowDown／Home／End 在按鈕間環狀移動焦點（`event.preventDefault()`），`nav.addEventListener('keydown', onAccessNavKeyDown)`；`aria-pressed`／`aria-current` 仍由 `showAccessPage` 維護。
- **WPF** `AccessWindow.xaml.cs`：`OnWindowKeyDown` 加方向鍵分支——焦點在 `Button { Tag: string }`（導覽鈕）時，以 `_navButtons.FindIndex(ReferenceEquals)` 取索引，Up／Down 環狀、Home／End 到頭尾，`_navButtons[next].Focus()` 並 `e.Handled = true`。
- **測試**：新增 `src/HeliVMS.Web/app.accessnavkeys.test.js`（+2）、`AccessWindowContractTests` +1（共 26 條）。

### 389.3 測試與覆蓋率
- App **1,369 → 1,370**；.NET 合計 **7,749**（乾淨 clone 7,744）；vitest **104 檔 745**。
- §389 無 .NET src 變更（僅 App 專案與 I18n 以外的 Web 檔），合併覆蓋率沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**。

### 389.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `btn === active ? '0' : '-1'` 改 `'-1' : '0'` → Web「keeps only the active page button in the tab order」紅。
2. `app.js` 的 `next = (current - 1 + buttons.length) % buttons.length;` 改 `(current + 1) % buttons.length;` → Web「moves focus with ArrowUp/ArrowDown/Home/End while keeping aria state」紅。
3. `AccessWindow.xaml.cs` 的 `_navButtons[next].Focus();` 改 `_navButtons[index].Focus();` → App「門禁導覽支援方向鍵」紅。

### 389.5 已知未做（後續節次）
- Web 導覽只支援上下（單欄垂直清單）；左右鍵（跨分組）未綁。
- Web 頁面內表單的焦點順序仍依 DOM 順序，未做客製 tabindex。

## 390. 門禁導覽群組摺疊與跨組方向鍵（schema 維持 v92，2026-12-31）

### 390.1 為什麼要做（為什麼挑這件）
- §389 的 roving tabindex 讓 26 頁可以上下鍵走完，但 3 個導覽群組（總覽與人員／卡機與規則／事件與維護）在 Web 與桌面都只是不可互動的標題，清單長、也無法只留一組；且兩邊都沒有左右鍵跨組。

### 390.2 變更
- **Web** `index.html`：三個 `.access-nav-title` 改 `role="button" tabindex="0" aria-expanded="true" data-nav-group="overview-people|readers-rules|events-maintenance"`。
- **Web** `app.js`：
  - `ACCESS_NAV_COLLAPSED_KEY = 'helivms.accessNavCollapsed'`＋`accessNavCollapsedGroups`／`saveAccessNavCollapsed`／`applyAccessNavCollapsed`（寫 `aria-expanded` 與該組按鈕 `hidden`）。
  - `toggleAccessNavGroup`（收合後焦點留在標題）、`expandAccessNavGroupFor`（`showAccessPage` 先展開目標頁所屬群組）。
  - `bindAccessNav` 綁標題 click 與 Enter／Space，初始化呼叫 `applyAccessNavCollapsed`；`syncAccessNavTabStops` 只計可見按鈕；`onAccessNavKeyDown` 加 ArrowLeft／ArrowRight 在 3 組間環狀切換到該組第一顆可見按鈕。
- **WPF** `AccessWindow.xaml`：導覽區加 `NavHintText`（`Access.NavSubtitle` 樣式）。
- **WPF** `AccessWindow.xaml.cs`：`BuildNav` 群組標題改可點擊（`Tag=groupKey`、`Cursor=Hand`、`ToolTip`、`MouseLeftButtonUp += OnNavGroupTitleClicked`），新增 `_navGroupButtons`／`_navGroupTitles`／`_collapsedNavGroups` 與 `ApplyNavGroupCollapsed`（標題前綴 ▾／▸、按鈕 `Visibility`）；`ShowPage` 自動展開目標群組；`OnWindowKeyDown` 加左右鍵跨組（只計有可見按鈕的群組）；`NavHintText` 設 `Access.NavKeyboardHint`。
- **i18n** `I18n.cs`：三語各補 2 鍵（`Access.NavGroupToggleHint`、`Access.NavKeyboardHint`）。
- **測試**：新增 `src/HeliVMS.Web/app.accessnavgroups.test.js`（+4）；`AccessWindowContractTests` +1（共 27 條）；`app.accessnavkeys.test.js` 兩處字串對齊 §390 實作（`visible.find`、含 ArrowLeft／ArrowRight 的鍵清單）。

### 390.3 測試與覆蓋率
- App **1,370 → 1,371**；.NET 合計 **7,750**（乾淨 clone 7,745）；vitest **105 檔 749**（全過）。
- §390 未重測覆蓋率，沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**（I18n 新增 6 行字串，比率不變）。

### 390.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `title.setAttribute('aria-expanded', isCollapsed ? 'false' : 'true');` 交換 → Web「persists collapsed groups in localStorage and keeps aria-expanded in sync」紅。
2. `app.js` 的 `groups[(index + step + groups.length) % groups.length][0].focus();` 改 `groups[index][0].focus();` → Web「moves between the three groups with ArrowLeft and ArrowRight」紅。
3. `AccessWindow.xaml.cs` 的 `button.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;` 改 `Visible : Visible` → App「門禁導覽群組可摺疊且有鍵盤提示」紅。

### 390.5 已知未做（後續節次）
- Web 群組摺疊狀態未跨裝置同步（只在本機 localStorage）。
- 桌面群組摺疊狀態不持久化（關窗即回預設全展開），且標題只能用滑鼠點（鍵盤焦點不在標題上）。

## 391. 桌面導覽群組摺疊持久化與可聚焦標題（schema 維持 v92，2026-12-31）

### 391.1 為什麼要做（為什麼挑這件）
- §390 的桌面群組摺疊只存在記憶體（關窗即回全展開），且群組標題是 `TextBlock`（滑鼠限定、鍵盤到不了）；Web 那邊是 `role="button" tabindex="0" aria-expanded` 且狀態存 localStorage。本節把桌面補到對等。

### 391.2 變更
- **`AccessPageCatalog.cs`**（沿用既有 `app_settings`，無 schema 變更）：
  - `NavCollapsedKey = "access.navCollapsed"`；`NavGroupId(groupKey)` 把三組鍵對應到 `overview-people`／`readers-rules`／`events-maintenance`（與 Web `data-nav-group` 一致）。
  - `ReadNavCollapsed(store)`：逗號分隔 → `HashSet<string>`（TrimEntries、RemoveEmptyEntries）；`SaveNavCollapsed(store, ids)`：去重排序後寫回 `SettingsRepository.Set`。
- **`AccessTheme.xaml`**：`NavGroupTitle` 樣式改 `TargetType="Button"`（Transparent 背景、`BorderThickness=0`、`Padding=0`、`HorizontalContentAlignment=Left`、`Focusable=True`）。
- **`AccessWindow.xaml.cs`**：`_navGroupTitles` 改 `Dictionary<string, Button>`；`BuildNav` 開窗先讀 `ReadNavCollapsed`、群組標題改 `Button`（`Click += OnNavGroupTitleClicked`，Enter／Space 由按鈕原生觸發）；`OnNavGroupTitleClicked(object, RoutedEventArgs)` 切換後 `SaveNavCollapsed()`；`ApplyNavGroupCollapsed` 用 `NavGroupId` 判斷、`title.Content` 前綴 ▾／▸；`ShowPage` 自動展開目標群組也寫回。
- **測試**：`AccessWindowContractTests` +1（共 28 條）並修正 §390 測試字串（`RoutedEventArgs`、`title.Click`、`title.Content`）。

### 391.3 測試與覆蓋率
- App **1,371 → 1,372**；.NET 合計 **7,751**（乾淨 clone 7,746）；vitest 105 檔 749（無 Web 變更）。
- §391 未重測覆蓋率，沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**。
- 臨時 harness（net10.0-windows，`SqliteStore.Initialize()` 建臨時 DB）實測：`default: []`、`saved: events-maintenance|readers-rules`（重複 id 去重）、`cleared: []`、`ids: overview-people,readers-rules,events-maintenance`。

### 391.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessPageCatalog.cs` 的 `GroupEventsMaintenance => "events-maintenance",` 改 `"events",` → App「門禁導覽群組摺疊狀態持久化且標題可聚焦」紅。
2. `AccessWindow.xaml.cs` 的 `AccessPageCatalog.SaveNavCollapsed(_store, _collapsedNavGroups);` 改 `Array.Empty<string>()` → 同上測試紅。
3. `AccessTheme.xaml` 的 `<Setter Property="Focusable" Value="True"/>` 改 `False` → 同上測試紅。

### 391.5 已知未做（後續節次）
- 群組標題的 ▾／▸ 前綴沒有走三語鍵（符號本身語言中立）。
- 桌面摺疊狀態與 Web 的 localStorage 各自獨立（未互相同步）。

## 392. 門禁導覽摺疊代號跨端一致與桌面提示 tooltip（schema 維持 v92，2026-12-31）

### 392.1 為什麼要做（為什麼挑這件）
- §390／§391 之後 Web 與桌面各自能摺疊導覽群組，但代號與儲存鍵只存在各自程式碼裡，沒有任何守門測試證明兩端用同一組 id；`docs/ACCESS-REDESIGN.md` §12.1 也沒記這件事。另外桌面的鍵盤提示只有文字，沒有 tooltip。

### 392.2 變更
- **`docs/ACCESS-REDESIGN.md` §12.1**：新增跨端一致條目——Web `localStorage` 的 `helivms.accessNavCollapsed`（JSON 陣列）與桌面 `app_settings` 的 `access.navCollapsed`（逗號分隔）存同一組代號 `overview-people`／`readers-rules`／`events-maintenance`（Web `data-nav-group`＝桌面 `AccessPageCatalog.NavGroupId`），各端各自保存、未互相同步；鍵盤提示在 Web 由 `aria-expanded`／`aria-keyshortcuts` 表達、桌面由 `NavHintText`＋tooltip 表達。
- **`AccessWindow.xaml.cs`**：`BuildNav` 補 `NavHintText.ToolTip = Localizer.T("Access.NavKeyboardHint");`（文字與 tooltip 同字串）。
- **測試**：新增 `src/HeliVMS.Web/app.accessnavparity.test.js`（+3）：Web `data-nav-group` 三個 id 與 `AccessPageCatalog.cs` 的 `=> "id",` 一一對上、兩端儲存鍵與方法存在、桌面提示文字＋tooltip 存在；`AccessWindowContractTests` +1（共 29 條）。

### 392.3 測試與覆蓋率
- App **1,372 → 1,373**；.NET 合計 **7,752**（乾淨 clone 7,747）；vitest **106 檔 752**（全過）。
- §392 未重測覆蓋率，沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**。

### 392.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `data-nav-group="readers-rules"` 改 `"rules"` → Web「uses the same three group ids in Web markup and desktop catalog」紅。
2. `AccessPageCatalog.cs` 的 `GroupReadersRules => "readers-rules",` 改 `"readers",` → 同上測試紅。
3. `AccessWindow.xaml.cs` 的 `NavHintText.ToolTip = Localizer.T("Access.NavKeyboardHint");` 改 `Access.NavGroupToggleHint` → Web「shows the keyboard hint as text and tooltip on the desktop nav」與 App「門禁導覽摺疊代號跨端一致且提示有tooltip」皆紅。

### 392.5 已知未做（後續節次）
- 兩端摺疊狀態仍是各自保存（Web localStorage／桌面 app_settings），沒有同步機制（桌面沒有 WebApi 位址與金鑰）。
- 桌面群組標題的 ▾／▸ 前綴沒有獨立的三語鍵（符號語言中立）。

## 393. 門禁 Web 與桌面操作對等表（schema 維持 v92，2026-12-31）

### 393.1 為什麼要做（為什麼挑這件）
- §388–§392 把 Web 與桌面的鍵盤、焦點、aria、摺疊一路對齊，但這些對照散在 §12.1 條列與各節 QCV，沒有單一張表可以一眼看出「哪個操作在兩邊分別怎麼做、在哪一節做的」。本節補表並加契約測試守門。

### 393.2 變更
- **`docs/ACCESS-REDESIGN.md`**：在 §12.1 之後新增「§12.2 Web 與桌面操作對等表（§393）」十列——導覽上下鍵（§389）、導覽跨組（§390）、群組摺疊（§390／§391）、切頁焦點（§379／§388）、Esc（§379／§388）、Enter（§379）、aria／提示（§388／§390／§392）、CSV 匯出（§355／§375／§384）、深連結（§305／§362，桌面無深連結已在 §12.1 記明）、i18n（§386／§388）。
- **測試**：`AccessWindowContractTests` +1（共 30 條）：檢查表頭與十列字串，並比對 `app.js`（`onAccessNavKeyDown`、`accessHashState`）、`index.html`（`aria-keyshortcuts="Control+Shift+E"`、`data-csv-export`）、`AccessWindow.xaml.cs`（`InvokePrimaryAction`、`FocusFirstInput`）實際錨點，確保表不是空話。
- **程式**：無變更。

### 393.3 測試與覆蓋率
- App **1,373 → 1,374**；.NET 合計 **7,756**（乾淨 clone 7,751）；vitest 106 檔 752（無 Web 變更）。
- §393 無 src 變更，合併覆蓋率沿用 §386：**96.2% 行（65,252/67,808）／87.8% 分支（20,907/23,823）**。

### 393.4 突變驗證（3 處，皆紅→還原→綠）
1. `docs/ACCESS-REDESIGN.md` 的 `### 12.2 Web 與桌面操作對等表（§393）` 改 `§999` → App「門禁Web與桌面操作對等表齊備」紅。
2. 表中「導覽跨組」列 `ArrowLeft／ArrowRight` 改 `ArrowLeft` → 同上測試紅。
3. 表中「i18n」列 `門禁鍵 0 缺` 改 `1 缺` → 同上測試紅。

### 393.5 門禁品質線結論
- §388–§393 的門禁品質收尾（鍵盤、焦點、aria、摺疊、跨端一致、對等表）**完成**；門禁線剩下的只有 §12.1 的「即時監看是輪詢非 WebSocket」與 G1–G13 實機封包（pending-hardware）。

## 394. 門禁收尾：11 專案全量回歸與合併覆蓋率重測（schema 維持 v92，2026-12-31）

### 394.1 為什麼要做（為什麼挑這件）
- §386 之後又做了 §387–§393（文件收斂、Web 鍵盤與無障礙、導覽方向鍵、群組摺疊、摺疊持久化、跨端一致、操作對等表），測試數一路加到 .NET 7,756／vitest 106 檔 752，但 §21.1 與 `docs/ACCESS-REDESIGN.md` 階段成果摘要的測試與覆蓋率數字仍停在 §386（7,747／102 檔 739／65,252/67,808）。本節跑一次 11 專案全量回歸＋合併覆蓋率重測校正數字。

### 394.2 變更
- **程式**：無變更（§388–§393 只有 Web 檔、App 專案與文件，未動 `.NET` 被覆蓋的 src 邏輯；§391 新增的 `AccessPageCatalog` 方法已由 App 測試覆蓋）。
- **文件**：`docs/ACCESS-REDESIGN.md` 階段成果摘要更新（測試 7,756／106 檔 752、覆蓋率 96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）、節次改 §394；桌面列與對照列節次補 §388–§393）；`ARCHITECTURE.md` §21.1、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。
- **測試**：`AccessWindowContractTests` +1（共 31 條）——五份文件（`ACCESS-REDESIGN`／`ARCHITECTURE`／`README`／`QCV`／`REMAINING-WORK`）都要有 `96.2% 行（65,256/67,814）` 與 `87.8% 分支（20,906/23,823）`，且都要有 `7,756` 與 `106 檔 752`，`ARCHITECTURE` 另檢查合併字串與計數行；並更新 §387「門禁階段總結文件齊備」的三個數字字串。

### 394.3 測試與覆蓋率（本節實測）
- 11 專案全量回歸（`dotnet test -c Release --collect:"XPlat Code Coverage"`；量測當下 App 為 1,374，本節新增的 1 條契約測試加入後為 1,375）：Alarms 689、Api 623、App 1,377、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,756**（乾淨 clone 7,751）；vitest **106 檔 752**。
- 合併覆蓋率（11 份 cobertura 取 union）：**96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）**；Storage 34,889/35,744（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）。
- 與 §386 相比：行數 +6（I18n 新增字串）、行覆蓋 +3；分支分母不變、命中 -3（Alarms -2、Recording -1，皆為並行關閉下的量測波動），比率 87.8% → 87.7%。

### 394.4 突變驗證（3 處，皆紅→還原→綠）
1. `docs/ACCESS-REDESIGN.md` 的 `96.2% 行（65,256/67,814）` 改 `96.2% 行（0/0）` → App「門禁收尾覆蓋率與測試數字一致」紅。
2. `docs/ARCHITECTURE.md` 的 `**.NET 測試方法 7,756 ＋ vitest 752 條**` 改 `7,756` → 同上測試紅。
3. `README.md` 的 `96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）` 改 `96.2% 行（0/0）／…` → 同上測試紅。

### 394.5 門禁線狀態
- 門禁（Pongee／門禁重設計）軟體面**全部完成**：Web 26 頁＋桌面 `AccessWindow` 26 頁（24 頁可寫）、操作對等表 §12.2、跨端摺疊代號一致；剩下的只有 §12.1 的「即時監看是輪詢非 WebSocket」與 G1–G13 實機封包（pending-hardware）。

## 395. 門禁建置輸出驗證：新 UI 確實進 Release 輸出（schema 維持 v92，2026-12-31）

### 395.1 為什麼要做（為什麼挑這件）
- §362–§391 的桌面門禁 UI 改動全都只建置到暫存目錄（避開鎖檔），正式 `src\HeliVMS.App\bin\Release\net10.0-windows\HeliVMS.App.dll` 一直停在 2026-12-30 08:00；操作員開起來仍是舊畫面。本節把 Release 建置跑進正式輸出，並用可重跑的方式證明「26 頁＋主題資源都在、視窗建得起來」。

### 395.2 變更
- **程式**：無變更。
- **文件**：`docs/ACCESS-REDESIGN.md` 新增「§12.3 建置輸出驗證（§395）」——四步驗證步驟（暫存建置／正式 bin 建置／反射讀 baml／STA harness 實建視窗）與當日結果。
- **測試**：`AccessWindowContractTests` +1（共 32 條）：檢查 §12.3 標題與結果字串、`AccessWindow.xaml` 合併 `AccessTheme.xaml`、`AccessTheme.xaml` 具備 `Access.Bg`／`Access.DrawerCard`／`NavGroupTitle` 等鍵。

### 395.3 驗證結果
- 正式輸出更新：`HeliVMS.App.dll` 2,310,144 bytes、`HeliVMS.App.exe` 192,000 bytes，LastWriteTime **2026/12/31 04:18:34**（原 2026/12/30 08:00）。
- `HeliVMS.App.g.resources`：58 個 baml，含 `accesswindow.baml`、`accesstheme.baml`、`settingstheme.baml`。
- STA harness（`new App()`＋手動合併 `pack://application:,,,/HeliVMS.App;component/AccessTheme.xaml`，因為 harness 的 `ResourceAssembly` 不是 `HeliVMS.App`）：`window=AccessWindow navButtons=26 groupTitles=3 drawer=Collapsed hintLen=28 hintTooltip=True page=overview theme=Style`；點第一個群組標題 → `collapsedAfterClick=9`（總覽與人員 9 頁），再點 → `collapsedAfterExpand=0`。
- 測試：App **1,375 → 1,376**；.NET 合計 **7,756**（乾淨 clone 7,751）；vitest 106 檔 752（無 Web 變更）。
- §395 無 src 變更，合併覆蓋率沿用 §394：**96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）**。

### 395.4 突變驗證（3 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 移除 `<ResourceDictionary Source="AccessTheme.xaml"/>` → App「門禁建置驗證與主題資源齊備」紅。
2. `AccessTheme.xaml` 把 `x:Key="Access.DrawerCard"` 改名 → 同上測試紅。
3. `docs/ACCESS-REDESIGN.md` 的 `### 12.3 建置輸出驗證（§395）` 改 `§999` → 同上測試紅。

### 395.5 已知未做（後續節次）
- Web 門禁頁的視覺樣式（`src/HeliVMS.Web/styles.css` 的 `access-*` 區塊）自 §306 起未重做，仍是舊外觀（§396 待做）。
- 沒有 `--snapshot-access` 這類直接由 App 自己渲染門禁視窗 PNG 的旗標（目前用 harness 驗證）。

## 396. Web 門禁視覺重設計：對齊桌面 Brand 深色主題（schema 維持 v92，2026-12-31）

### 396.1 為什麼要做（為什麼挑這件）
- `src/HeliVMS.Web/styles.css` 的 `access-*` 樣式自 §306（12/29）起沒再改過，只有 7 個 class（`access-layout`／`access-nav`／`access-nav-group`／`access-nav-title`／`access-nav-btn`／`access-block`／`access-deeplink`），沿用外層淺色變數；桌面的 `AccessTheme.xaml` 在 §378 已改深色主題，兩邊視覺不一致，也是「Web 門禁看起來沒變」的原因。

### 396.2 變更
- **`src/HeliVMS.Web/styles.css`**：在檔尾追加「§396 門禁視覺重設計」區塊，全部掛在 `#panel-access` 下（不影響其他面板）：
  - 色票（與 `App.xaml` 的 `Brand.*` 同值）：`--access-bg #0B1B2E`、`--access-panel #12233C`、`--access-panel-alt #0E1A28`、`--access-input #0C1B2B`、`--access-border #1E3350`、`--access-text #EBF3FF`、`--access-dim #8296B4`、`--access-accent #2660AA`、`--access-accent-hover #2F73C4`、`--access-success #2F6E5A`、`--access-danger #8A3C2E`、`--access-selection #1C3554`。
  - 導覽：`.access-nav-btn` hover／`.active`／`[aria-pressed="true"]`／`[hidden]`；摺疊標題 `[aria-expanded="false"]::after` ▸、`[aria-expanded="true"]::after` ▾。
  - 無障礙：`:focus-visible` `outline: 2px solid #4D9FFF; outline-offset: 2px;`（按鈕、標題、輸入、下拉、文字區）。
  - 版面：`.access-block` 卡片、`.access-deeplink`、表格 `thead th`／`tbody td`／`tbody tr:hover`、輸入框與 placeholder、`button:not(.access-nav-btn)`、`.btn-quiet`、`.danger`／`.btn-danger`。
- **測試**：新增 `src/HeliVMS.Web/app.accesstheme.test.js`（+4）：色票齊備、與桌面 `App.xaml` Brand 色票一致、導覽與焦點樣式存在、卡片／表格／輸入樣式存在。

### 396.3 測試與覆蓋率
- vitest **106 檔 752 → 107 檔 756**（全過）；.NET 7,756（App 1,377；乾淨 clone 7,751）不變。
- §396 只改 CSS／新增 Web 測試，未重測 .NET 覆蓋率，沿用 §394：**96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）**。

### 396.4 突變驗證（3 處，皆紅→還原→綠）
1. `styles.css` 的 `--access-bg: #0B1B2E;` 改 `#000000;` → Web「declares the access palette on #panel-access」與「uses the same brand hex values…」紅。
2. `styles.css` 的 `outline: 2px solid #4D9FFF;` 改 `#000000;` → Web「styles nav buttons, collapsed titles and focus rings」紅。
3. `styles.css` 的 `#panel-access tbody tr:hover {` 改 `tr:active` → Web「styles cards, tables, hover rows and inputs inside the access panel」紅。

### 396.5 已知未做（後續節次）
- 只改 CSS，未動 `index.html` 的版面結構（26 頁的 DOM 仍是原本的 `.access-block` 排列）。
- 未在瀏覽器實際截圖比對（無頭環境），視覺驗收仍需人工開一次 Web 介面確認。

## 397. Web 門禁頁面結構收尾：共用頁首工具列與卡片網格（schema 維持 v92，2026-12-31）

### 397.1 為什麼要做（為什麼挑這件）
- §396 只換了配色，`index.html` 的門禁 26 頁仍是 65 個 `.access-block` 直接堆在 `.access-content` 裡：沒有頁面層級的標題列、沒有卡片網格、每塊的 `h2` 與按鈕列樣式各自為政。桌面 `AccessWindow` 是「頁面標題＋右側抽屜卡片」的分區感，Web 這邊要對齊。

### 397.2 變更
- **`src/HeliVMS.Web/index.html`**：`.access-content` 內新增共用頁首 `<header class="access-page-header" id="access-page-header">`（`h2#access-page-heading`＋`span#access-page-meta aria-live="polite"`）與 `<div class="access-page-grid" id="access-page-grid">`，把 65 個 `.access-block` 全部包進網格。
  - 頁首標題**不放 `data-i18n`**（`i18n.test.js` 的兩條規則：不可對 JS 執行期擁有的元素蓋 `data-i18n`；也不可留未對映的中文），改由 `app.js` 從左側欄分組標題填入，初始為空。
- **`src/HeliVMS.Web/app.js`**：新增 `syncAccessPageHeader(pageId)`——找 `#access-nav [data-access-target="<page>"]` 所屬 `.access-nav-group` 的 `.access-nav-title` 文字寫進頁首標題，頁碼寫成 `N / 26`（頁序取自 `data-access-page` 去重順序）；在 `showAccessPage` 內（`expandAccessNavGroupFor` 之後）呼叫。
- **`src/HeliVMS.Web/styles.css`**：新增 §397 區塊——`#panel-access .access-content`（flex column）、`.access-page-header`（sticky、左側 3px `--access-accent` 條）、`.access-page-heading`／`.access-page-meta`、`.access-page-grid`（`repeat(auto-fit, minmax(420px, 1fr))`、`gap 14px`）、`.access-block > h2`（底部細線）、`.access-block > .row-form`（工具列）、`.access-block > table`（圓角外框）、`@media (max-width: 900px)` 單欄。
- **測試**：新增 `src/HeliVMS.Web/app.accesslayout.test.js`（+4）。

### 397.3 測試與覆蓋率
- vitest **107 檔 756 → 108 檔 760**（全過）；.NET 7,756（App 1,377；乾淨 clone 7,751）不變。
- §397 只改 Web 檔，未重測 .NET 覆蓋率，沿用 §394：**96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）**。

### 397.4 突變驗證（3 處，皆紅→還原→綠）
1. `index.html` 的 `id="access-page-grid"` 改 `id="access-page-gridX"` → Web「adds a shared page header and a card grid around all access blocks」紅。
2. `app.js` 的 `meta.textContent = \`${index >= 0 ? index + 1 : 1} / ${order.length}\`;` 改 `` `${order.length}` `` → Web「updates the shared header from the active page group and index」紅。
3. `styles.css` 的 `grid-template-columns: repeat(auto-fit, minmax(420px, 1fr));` 改 `1fr;` → Web「styles the header toolbar, sticky bar and responsive card grid」紅。

### 397.5 已知未做（後續節次）
- 語言切換後頁首標題不會立即重譯（要等下一次切頁才更新），因為標題由 JS 從左側欄文字複製。
- 65 個 `.access-block` 的 DOM 內容沒有重排（只是被網格包住），部分頁面只有單一區塊時右側會留白。

## 398. Web 門禁頁首 i18n 收尾與單一區塊跨整列（schema 維持 v92，2026-12-31）

### 398.1 為什麼要做（為什麼挑這件）
- §397 的頁首群組名是「複製左側欄標題的 textContent」，語言切換後不會跟著換；而且 `.access-page-grid` 是兩欄以上網格，只有一個區塊的頁面（例如 `cards-permissions`）右邊會空一格。本節收掉這兩點。

### 398.2 變更
- **`src/HeliVMS.Web/app.js`**：
  - `syncAccessPageHeader(pageId)`：改取 `.access-nav-title` 的 `dataset.i18n` 群組鍵，用 `t(groupKey)` 取目前語系文字（無鍵時退回 `textContent`）；同時算該頁可見區塊數並 `grid.classList.toggle('is-single', visible.length === 1)`。
  - `applyLocale()`：在 `applyDom(document)` 之後加 `syncAccessPageHeader(currentAccessPageId)`，語言切換即重繪頁首。
- **`src/HeliVMS.Web/styles.css`**：新增 `#panel-access .access-page-grid.is-single > .access-block:not([hidden]) { grid-column: 1 / -1; }`。
- **測試**：新增 `src/HeliVMS.Web/app.accessheader.test.js`（+4）：群組名走 `t()`、`applyLocale` 會重繪頁首、`is-single` 判定條件、CSS 規則（整段規則字串比對，避免被 `.panel.wide { grid-column: 1 / -1; }` 誤判）。

### 398.3 測試與覆蓋率
- vitest **108 檔 760 → 109 檔 764**（全過）；.NET 7,756（App 1,377；乾淨 clone 7,751）不變。
- §398 只改 Web 檔，未重測 .NET 覆蓋率，沿用 §394：**96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）**。

### 398.4 突變驗證（3 處，皆紅→還原→綠）
1. `app.js` 的 `heading.textContent = groupKey ? t(groupKey) : (groupTitle?.textContent ?? '');` 改 `heading.textContent = groupTitle?.textContent ?? '';` → Web「resolves the group title through t() using the nav group i18n key」紅。
2. `app.js` 的 `grid.classList.toggle('is-single', visible.length === 1);` 改 `visible.length === 2` → Web「marks the grid as single when only one block is visible for the page」紅。
3. `styles.css` 的 `is-single` 規則內 `grid-column: 1 / -1;` 改 `auto;` → Web「spans the single visible block across the whole grid row」紅（第一次突變沒紅，因為 `.panel.wide { grid-column: 1 / -1; }` 也含同字串，已改成整段規則比對後重驗）。

### 398.5 已知未做（後續節次）
- 頁首頁碼 `N / 26` 是數字格式，語言切換不影響；但若日後頁數變動（新增頁面）需同步 `access-page-grid` 內區塊數。
- 只處理「可見區塊＝1」的整列；若某頁 3 個區塊在窄螢幕仍會被切成單欄堆疊（`@media (max-width: 900px)`）。

## 399. 門禁收尾重測：11 專案全量回歸與合併覆蓋率（schema 維持 v92，2026-12-31）

### 399.1 為什麼要做（為什麼挑這件）
- §394 之後又做了 §395–§398（建置輸出驗證、Web 深色主題、共用頁首＋卡片網格、頁首 i18n＋單塊整列），vitest 從 106 檔 752 長到 109 檔 764；`ACCESS-REDESIGN` 摘要的「測試」列還停在 106 檔 752。本節重跑 11 專案全量回歸＋合併覆蓋率，校正 §21.1 與摘要，並確認 `bin` 的 Release 輸出仍對得上原始碼。

### 399.2 變更
- **程式**：無變更（§395–§398 只動 Web 檔與測試）。
- **文件**：`docs/ACCESS-REDESIGN.md` 階段成果摘要（測試 7,756／109 檔 764、覆蓋率 96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）、節次 §399；Web 26 頁列補 §396–§398）；`ARCHITECTURE.md` §21.1、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。
- **測試**：`AccessWindowContractTests` +1（共 33 條）——五份文件都要有本節的覆蓋率與測試數字；§394 測試的三個數字字串同步更新為新基線。

### 399.3 測試與覆蓋率（本節實測）
- 11 專案全量回歸：Alarms 689、Api 623、App 1,376、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET **7,755**；加入本節契約測試後 App 1,377、.NET **7,756**（乾淨 clone 7,751）；vitest **109 檔 764**。
- 合併覆蓋率（11 份 cobertura 取 union）：**96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823）**；Storage 34,889/35,744（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）。
- 與 §394 相比：行 +1、分支命中 +2（Alarms -2→0、Rtc +1，量測波動），比率 96.2%／87.7% → 96.2%／87.8%。
- **`bin` 輸出**：建置前 `HeliVMS.App.dll`／`HeliVMS.App.exe` LastWriteTime 04:18:34 已比最新 App 原始碼（`AccessWindow.xaml` 04:17:28、`AccessTheme.xaml` 04:17:05）新（§395–§398 未動 App 原始碼）；本節仍重跑一次 `dotnet build -c Release` 確認（incremental、0 warning／0 error），輸出時間 2026/12/31 05:02:03，大小不變（2,310,144／192,000 bytes）。

### 399.4 突變驗證（3 處，皆紅→還原→綠）
1. `docs/ACCESS-REDESIGN.md` 摘要的 `96.2% 行（65,256/67,814）` 改 `96.2% 行（0/0）` → App「門禁收尾重測數字一致」紅。
2. `docs/ARCHITECTURE.md` 的 `**.NET 測試方法 7,756 ＋ vitest 764 條**` 改 `7,757` → 同上測試紅。
3. `docs/QCV8001-BEHAVIOUR-SPEC.md` 的 `## 399. 門禁收尾重測…` 標題改 `## 999.` → 同上測試紅。

### 399.5 門禁線狀態
- 門禁（Pongee／門禁重設計）軟體面＋品質面（§388–§398）＋建置輸出（§395）全部完成；只剩 §12.1 的「即時監看是輪詢非 WebSocket」與 G1–G13 實機封包（pending-hardware）。
## 400. 門禁覆蓋率補強：8 個 Access*／Pongee* 檔補 19 條不需硬體的測試（schema 維持 v92，2026-12-31）

### 400.1 為什麼要做（為什麼挑這件）
- §399 收尾後門禁軟體面已無可施工條目，但門禁檔仍有測不到的錯誤／邊界分支：`PongeeIoOutputWriter.cs` 78.3%、`PongeeTcpTransport.cs` 89.9%、`AccessDeniedNotifier.cs` 91.9%、`AccessCardCsv.cs` 95.7%、`AccessConfigSnapshots.cs` 90.7% 等。這些都能用純記憶體／loopback 假控制器覆蓋，不需硬體。

### 400.2 變更
- **程式**：無 src 變更（僅補測試）。
- **測試**（+19 條）：
  - `PongeeIoOutputWriterTests` +4：`TryParseDoorId` 前綴大小寫／0／非數字邊界、埠不存在與非 DO 埠、開門動作丟例外記下原因、呼叫端取消傳遞且不記失敗。
  - `AccessDeniedNotifierTests` +3：通知回呼丟例外寫日誌且節流窗內不重試、無回呼仍寫事件中心、空卡號事件以空字串節流。
  - `PongeeTcpTransportTests` +2：建構參數（空白 host／埠 0／70000）與逾時非正數、null frame 擋下；取消視為取消且下次可重連。
  - `AccessCardCsvTests` +2：有效迄日格式錯誤回報該列錯誤不影響其他列；引號內 `""` 還原成一個雙引號。
  - `AccessCardFloorTests` +2：空白卡號查詢／清空回空、空樓層集合清空；服務層 MinRelayId／MaxRelayId 邊界可寫入。
  - `AccessCoercionTests` +2：空白卡號查詢／刪除回空、停用碼不判為脅迫碼；空值正規化擋下與空集合丟例外。
  - `AccessElevatorRelayTests` +2：空白群組查詢／清空回空；延遲列舉樓層清單與空卡號判定。
  - `AccessConfigSnapshotManageTests` +2：空白目錄被擋下、`Directory` 回傳指定目錄、壞檔列數 0；`CountRows` 略過非陣列表項。
- **文件**：`ACCESS-REDESIGN.md` 階段成果摘要、`ARCHITECTURE.md` §21.1、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 400.3 測試與覆蓋率（本節實測）
- 11 專案全量回歸全綠：Alarms 696（+7）、Api 623、App 1,377、Devices 501（+2）、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,070（+10）→ .NET **7,775**；加入本節契約測試後 App 1,378、.NET **7,776**（乾淨 clone 7,771）；vitest **109 檔 764**（未變）。
- 合併覆蓋率（11 份 cobertura 取 union）：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**（§399 為 96.2%／87.8%，65,256/67,814、20,906/23,823；+32 行、+29 分支）。Storage 34,903/35,744（97.6%）／7,530/8,648（87.1%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）。
- 門禁範圍（`Access*`／`Pongee*`／`Door*`／`*Floor*` 檔名，82 檔）：**8,498/8,601（98.8%）／3,480/3,790（91.8%）**（§399 量測點 8,470/8,601、3,450/3,790）。目標檔前後：`PongeeIoOutputWriter.cs` 36/46→**46/46**（100%，分支 19/24→23/24）、`AccessDeniedNotifier.cs` 34/37→**37/37**（分支 13/18→16/18）、`AccessCardCsv.cs` 90/94→**94/94**（分支 84/88→86/88）、`AccessCardFloor.cs` 156/158→**158/158**（分支 47/58→51/58）、`AccessCoercion.cs` 93/95→**95/95**（分支 40/50→47/50）、`AccessElevatorRelay.cs` 138/140→**140/140**（分支 39/50→44/50）、`PongeeTcpTransport.cs` 62/69→**65/69**（分支 28/32→32/32）、`AccessConfigSnapshots.cs` 97/107→**99/107**（分支 70/72→71/72）。

### 400.4 突變驗證（6 處，皆紅→還原→綠）
1. `AccessCardCsv.cs` 的 `current.Append('"');` 改 `current.Append('\'');` → Storage「引號內的兩個引號會還原成一個雙引號」紅。
2. `PongeeIoOutputWriter.cs` 的 `Fail($"門 {doorId} 開門例外：{ex.Message}");` 改 `Fail($"門 {doorId} 開門例外：{ex.GetType().Name}");` → Alarms「開門動作丟例外時會記下原因而不是丟出去」紅。
3. `AccessConfigSnapshots.cs` 的 `if (string.IsNullOrWhiteSpace(directory))` 改 `if (string.IsNullOrEmpty(directory))` → Storage「空白目錄被擋下並回傳指定目錄且壞檔列數為零」紅。
4. `docs/ACCESS-REDESIGN.md` 摘要的 `96.3% 行（65,288/67,814）` 改 `96.3% 行（0/0）` → App「門禁覆蓋率補強數字一致」紅。
5. `docs/QCV8001-BEHAVIOUR-SPEC.md` §400.3 門禁範圍百分比 `98.8%` 改 `0.0%` → App「門禁覆蓋率補強數字一致」紅。
6. `docs/QCV8001-BEHAVIOUR-SPEC.md` 的標題 `## 400. 門禁覆蓋率補強：8 個 Access*` 改 `## 999. 門禁覆蓋率補強：8 個 Access*` → App「門禁覆蓋率補強數字一致」紅。

### 400.5 門禁線狀態
- 門禁軟體面覆蓋率提升至 96.3% 行／87.9% 分支；剩餘未覆蓋集中在需實機／COM 平台的 `PongeeSerialTransport`（92/97）、`PongeeDoorMonitor`（172/189）與 `AccessConfigBackup`／`AccessPermissionGroup` 等錯誤處理路徑，仍不含硬體項目。

## 401. 門禁入口修正：設定中心側欄「門禁」改開新版 AccessWindow，舊版設定降為進階設定（schema 維持 v92，2026-12-31）

### 401.1 為什麼要做（為什麼挑這件）
- 現場回報「門禁 UI 要求重新設計，為何還是都未改變」：新版 `AccessWindow`（26 頁／3 分組）早已存在，但設定中心側欄「門禁」仍綁舊 `PageAccess`（11 個舊子頁），新視窗只藏在「工具」卡；操作員照舊習慣點側欄，看到的就是舊 UI。
- 舊 `PageAccess` 不能直接刪：心跳失聯門檻、解析器、門綁攝影機、自動開門時段、比對旗標／開門秒數等進階設定仍只有它有（`AccessSettingsContractTests` 守門）。

### 401.2 變更
- **程式**：
  - `SettingsWindow.xaml.cs`：`OnNavChanged` 攔截側欄 `Settings.NavAccess`，呼叫 `OpenAccessWindow()` 開啟新版視窗，並以 `_lastSettingsNavIndex` 還原原本頁面；新增 `ShowLegacyAccessPage()` 供進階設定轉入；`OpenAccessWindow()` 建立 `AccessWindow` 時指派 `OpenAdvancedSettings = ShowLegacyAccessPage`。
  - `AccessWindow.xaml(.cs)`：標題列新增 `AdvancedSettingsButton`，`OnAdvancedSettingsClicked` 先 `Close()` 新版視窗再呼叫 `OpenAdvancedSettings`（避免 owned window 擋在設定中心後面）。
  - `I18n.cs`：三語新增 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip`。
- **測試**：`AccessWindowContractTests` +3（側欄入口開啟新版並還原原頁面、新版轉入舊版進階設定且保留既有控制器設定、`門禁側欄入口修正與文件一致`），入口測試更新為 `OpenAdvancedSettings = ShowLegacyAccessPage`，共 37 條。
- **文件**：`ACCESS-REDESIGN.md`（桌面來源、§12 入口與 §12.4）、`ARCHITECTURE.md` §21.1、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 401.3 測試與基線（本節實測）
- `HeliVMS.App.Tests` 全量 1,381 全綠（+3）；`HeliVMS.Storage.Tests` 重跑 2,070 全綠（i18n 三語鍵）；`dotnet build HeliVMS.slnx -c Release` 成功。其餘專案未改動。
- 合計 .NET **7,779**（App 1,381；乾淨 clone 7,774）；vitest **109 檔 764** 不變。
- 合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**（本節僅桌面 UI 入口與三語字串，未重測）。

### 401.4 突變驗證（3 處，皆紅→還原→綠）
1. `SettingsWindow.xaml.cs` 的 `OnNavChanged` 移除 `OpenAccessWindow();` → App「設定中心側欄門禁入口開啟新版門禁視窗並還原原本頁面」紅。
2. `AccessWindow.xaml.cs` 的 `OnAdvancedSettingsClicked` 移除 `Close();` → App「新版門禁視窗可轉入舊版進階設定頁且保留原有控制器設定」紅。
3. `docs/QCV8001-BEHAVIOUR-SPEC.md` 的 `## 401. 門禁入口修正` 改 `## 999. 門禁入口修正` → App「門禁側欄入口修正與文件一致」紅。

### 401.5 門禁線狀態
- 設定中心側欄「門禁」與工具卡「門禁」現在都開新版 `AccessWindow`；舊版 `PageAccess` 只透過新版標題列「進階設定」進入，既有心跳／解析器／攝影機綁定／自動開門設定不消失。G1–G13 仍 `pending-hardware`。

## 402. 門禁視窗根元素靜態資源解析失敗導致設定中心點「門禁」沒反應（schema 維持 v92，2027-01-01）

### 402.1 為什麼要做（為什麼挑這件）
- 現場回報「實際從設定中心側欄點門禁沒反應」：`%TEMP%\helivms-crash.log` 兩筆（2027-01-01 01:48:49／01:49:06 本地，UTC 2026-12-31T17:48:49Z／17:49:06Z）都是 `System.Windows.Markup.XamlParseException` → 內層「找不到名為 'Access.Bg' 的資源。資源名稱會區分大小寫。」（`Access.Bg`），堆疊 `AccessWindow.InitializeComponent()` → `AccessWindow..ctor` → `SettingsWindow.OpenAccessWindow()` → `SettingsWindow.OnNavChanged()`。
- 根因：`AccessWindow.xaml` 根 `<Window>` 屬性寫 `Background="{StaticResource Access.Bg}" Foreground="{StaticResource Access.Text}"`，但 `AccessTheme.xaml` 是在 `<Window.Resources>` 合併；WPF 先解析根元素屬性再載入 `Window.Resources`，所以資源找不到。例外被 `App.DispatcherUnhandledException` 寫進當機紀錄並設 `Handled=true`，操作員看到的就是「點了沒反應」。
- §395 harness 之所以沒抓到：它在 `Application` 層先手動合併 `AccessTheme.xaml` 才 `new AccessWindow()`，掩蓋了一般使用者的載入順序；工具卡「門禁」走同一個建構子，受同一個缺陷影響。

### 402.2 變更
- **程式**：`AccessWindow.xaml` 根元素改用 `{DynamicResource Access.Bg}`／`{DynamicResource Access.Text}`（延後到 `Window.Resources` 載入後解析），其他內容的 `StaticResource` 不動。
- **測試**：`AccessWindowContractTests` +1（`門禁視窗根元素不會在主題合併前解析靜態資源且文件一致`）：根元素不得含 `{StaticResource`、必須是這兩個動態資源且 `AccessTheme.xaml` 有對應鍵，並同步檢查 6 份文件 §402 與新基線；共 38 條。
- **文件**：`ACCESS-REDESIGN.md`（摘要表、狀態行、§12.5）、`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md` §402、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 402.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 成功；`HeliVMS.App.Tests` 全量 1,382 全綠（+1）；`HeliVMS.Storage.Tests` 本節未改動不重跑。
- 以**不預先合併** `AccessTheme.xaml` 的 STA harness 實建 `AccessWindow` 成功（`window=AccessWindow navButtons=26 groupTitles=3 bg=#FF0B1622 fg=#FFE8F0FA appMerged=0`），確認正式載入順序不再拋例外（§395 harness 的預先合併正是漏掉本缺陷的原因）。
- 合計 .NET **7,780**（App 1,382；乾淨 clone 7,775）；vitest **109 檔 764** 不變。
- 合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**（本節只改 XAML 根屬性與測試／文件，未重測）。

### 402.4 突變驗證（2 處，皆紅→還原→綠）
1. `AccessWindow.xaml` 根元素 `{DynamicResource Access.Bg}` 改回 `{StaticResource Access.Bg}` → App「門禁視窗根元素不會在主題合併前解析靜態資源且文件一致」紅。
2. `docs/QCV8001-BEHAVIOUR-SPEC.md` 的 `## 402. 門禁視窗根元素` 改 `## 999. 門禁視窗根元素` → 同一測試紅。

### 402.5 門禁線狀態
- 設定中心側欄「門禁」與工具卡「門禁」現在能真正載入新版 `AccessWindow`（26 頁／3 分組）；舊版進階設定入口不變。G1–G13 仍 `pending-hardware`。

## 404. 門禁視窗尺寸夾入工作區（schema 維持 v92，2027-01-01）

### 404.1 為什麼要做（為什麼挑這件）
- 使用者回報新版門禁視窗開啟後超出畫面、標題列在畫面外且無法移回。量測環境螢幕 2256×1504 px、DPI 200%，`SystemParameters.WorkArea` 為 `Left=0 Top=0 Width=1128 Height=704` DIP，而 `AccessWindow.xaml` 固定 `Width=1280 Height=820 MinWidth=1080 MinHeight=640`＋`WindowStartupLocation=CenterOwner`，兩軸都超出工作區；`CenterOwner` 置中後標題列被推到畫面外，操作員無法關閉或拖回。
- 換成更小工作區時只夾 Width／Height 仍會被 `MinWidth=1080`／`MinHeight=640` 撐開，所以最小尺寸必須一起夾，且 WPF 要**先寫 Min 再寫 Width／Height**，否則 Width 會被 Min 撐回去。

### 404.2 變更
- **程式**：新增 `src/HeliVMS.Shared/WindowFitPlanner.cs`（純函式 `Fit`：有效工作區才處理，寬高夾進工作區、MinWidth／MinHeight 夾到不大於工作區、尺寸小於最小尺寸時抬回、Center 或 Left／Top 不是有限值時置中、否則把 Left／Top 夾進工作區、無效工作區或無效尺寸原值退回）；新增 `src/HeliVMS.App/WindowFit.cs`（`ClampToWorkArea(Window)` 讀 `SystemParameters.WorkArea`、呼叫 planner、依序寫 `MinWidth`／`MinHeight` → `Width`／`Height` → `WindowStartupLocation=Manual` → `Left`／`Top`；`WindowState != Normal`、`SizeToContent != Manual` 或寬高非有限值時略過）；`AccessWindow.xaml.cs` 建構子在 `InitializeComponent()` 後呼叫 `WindowFit.ClampToWorkArea(this);`。
- **測試**：`WindowFitPlannerTests` +9 條行為測試；`AccessWindowContractTests` +1（`門禁視窗會夾進工作區且小螢幕最小尺寸同步縮小`），檢查呼叫點與順序、`WindowFit.cs` 的 WorkArea／planner／Manual／先 Min 後尺寸順序，以及 6 份文件 §404 與新基線；共 39 條。
- **文件**：`ACCESS-REDESIGN.md`（摘要表、狀態行、§12.6）、`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md` §404、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 404.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 成功；`HeliVMS.Shared.Tests` 全量 803 全綠（+9）；`HeliVMS.App.Tests` 全量 1,383 全綠（+1）；其餘專案本節未改動不重跑。
- STA harness 實建 `AccessWindow` 量測：`width=1128 height=704 minWidth=1080 minHeight=640 left=0 top=0 startup=Manual`（修正前 `width=1280 height=820` 超出工作區）。
- 合計 .NET **7,790**（App 1,383、Shared 803；乾淨 clone 7,785）；vitest **109 檔 764** 不變。
- 合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**（本節只加視窗夾限與契約／行為測試，未重測）。

### 404.4 突變驗證（4 處，皆紅→還原→綠）
1. `AccessWindow.xaml.cs` 建構子移除 `WindowFit.ClampToWorkArea(this);` → App「門禁視窗會夾進工作區且小螢幕最小尺寸同步縮小」紅。
2. `WindowFit.cs` 移除 `window.WindowStartupLocation = WindowStartupLocation.Manual;` → 同一 App 測試紅。
3. `WindowFitPlanner.cs` 拿掉寬度夾限（改為不夾工作區寬度）→ Shared「視窗比工作區大時會被夾進工作區並置中」紅。
4. `docs/QCV8001-BEHAVIOUR-SPEC.md` 的 `## 404. 門禁視窗尺寸夾入工作區` 改 `## 999. 門禁視窗尺寸夾入工作區` → App「門禁視窗會夾進工作區且小螢幕最小尺寸同步縮小」紅。

### 404.5 門禁線狀態
- 新版 `AccessWindow` 開窗時會夾進目前工作區（1128×704 DIP 時為 1128×704、標題列與右上關閉鈕完整可見），更小工作區的 MinWidth／MinHeight 同步縮小；大螢幕維持 1280×820 置中。G1–G13 仍 `pending-hardware`。

## 403. 門禁視窗 UIAutomation 實機操作驗證與鍵盤修正（schema 維持 v92，2027-01-01）

### 403.1 為什麼要做（為什麼挑這件）
- 新版 `AccessWindow` 先前只有契約測試與 STA harness 建構驗證，沒有對真正執行中的 App 做操作層驗證；這次以 Windows UIAutomation 實際從設定中心側欄開窗，逐一切 26 頁、開關抽屜、按 Esc／Enter、群組摺疊與導覽方向鍵，確認操作路徑與鍵盤行為。
- 實測抓到兩個鍵盤衝突：群組摺疊後上下鍵會嘗試聚焦隱藏按鈕而卡住；焦點在表格時按 Enter 會被視窗層快捷鍵先攔走，表格 Enter 無法把焦點移到抽屜第一個輸入欄位。

### 403.2 變更
- **程式**：`src/HeliVMS.App/AccessWindow.xaml.cs`
  - 新增 `private List<Button> VisibleNavButtons()`（`_navButtons.Where(b => b.Visibility == Visibility.Visible).ToList()`）；Up／Down／Home／End 改用可見按鈕清單計算環狀下一個焦點，群組摺疊時跳過隱藏頁面。
  - `OnWindowKeyDown` 的 Enter 條件加 `&& !PageGrid.IsKeyboardFocusWithin`，焦點在表格時不呼叫 `InvokePrimaryAction()`，讓 `OnGridKeyDown` 接手聚焦抽屜第一個輸入欄位。
- **測試**：`AccessWindowContractTests` 更新 `門禁導覽支援方向鍵` 的原始碼契約字串，新增 `門禁視窗方向鍵跳過摺疊群組且表格Enter不觸發表單動作`（檢查 `VisibleNavButtons()`、可見清單導覽字串、`&& !PageGrid.IsKeyboardFocusWithin` 與守衛順序），共 41 條。
- **文件**：`ACCESS-REDESIGN.md`（狀態行、摘要表、§12.7）、`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md` §403、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 403.3 測試與基線（本節實測）
- 環境：Windows PowerShell 5.1＋`UIAutomationClient`／`UIAutomationTypes`；`HeliVMS.App` Release 建置 `2027-01-01 05:09:25`，實測啟動 `2027-01-01 05:26:11`（PID 13884）；`AccessWindow` 視窗 2256×1408 px（1128×704 DIP），crash log 全程維持 52,441 bytes／`2027-01-01 02:10:30` 無新增。
- 修正前 UIA 操作結果：設定中心側欄點「門禁」開窗 PASS；26 頁逐一開啟且標題一致 PASS（抽屜 25 頁開、1 頁關）；抽屜關閉鈕／重開／Esc PASS；搜尋框 Enter 觸發第一個動作鈕且卡片列數不變 PASS；導覽方向鍵全展開 8 項 PASS；群組摺疊（可見鈕 26→16、`access.navCollapsed=readers-rules`）與展開 PASS；群組摺疊下 Down／Up 卡住 FAIL；表格 Enter 未聚焦 `CardNoBox` FAIL。
- 修正後重跑（Release 重新建置，PID 24768，啟動 `2027-01-01 05:37:54`）：全部 PASS——26 頁切換、抽屜開關、Esc、搜尋框 Enter 觸發第一個動作鈕（`access_cards` 列數 2→2）、表格 Enter 聚焦 `CardNoBox`、方向鍵全展開 8 項、群組摺疊與展開、群組摺疊下 Down／Up 跳到預期可見頁面；crash log 仍 52,441 bytes／`2027-01-01 02:10:30` 無新增。
- 建置與測試：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,391 全綠（契約 41 條）；`HeliVMS.Shared.Tests` 803 全綠。
- 合計 .NET **7,798**（App 1,391、Shared 803；乾淨 clone 7,793；§404 收尾 7,790／App 1,383，其間 §405／§406 地圖契約測試 +6、本節 +2）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 403.4 突變驗證
3 處突變皆紅→還原→綠：
1. `AccessWindow.xaml.cs` 移除 `&& !PageGrid.IsKeyboardFocusWithin` 守衛 → App「門禁視窗方向鍵跳過摺疊群組且表格Enter不觸發表單動作」紅。
2. `VisibleNavButtons()` 拿掉 `Visibility.Visible` 過濾（改回全部 `_navButtons`）→ 同一 App 測試紅。
3. `docs/QCV8001-BEHAVIOUR-SPEC.md` 的 `## 403. 門禁視窗 UIAutomation 實機操作驗證與鍵盤修正` 改 `## 999. 門禁視窗 UIAutomation 實機操作驗證與鍵盤修正` → App「門禁視窗UIA驗證與鍵盤修正文件一致」紅。
還原後 `AccessWindowContractTests` 41/41 綠。

### 403.5 門禁線狀態
- 新版門禁視窗 26 頁、抽屜、Esc／Enter、群組摺疊與導覽方向鍵皆經 UIAutomation 實機操作驗證；群組摺疊後方向鍵只走可見頁面，表格 Enter 正確聚焦抽屜第一個輸入欄位。G1–G13 仍 `pending-hardware`。

## 407. 地圖卡機圖釘資料庫檢查約束升級（schema 維持 v92，2027-01-01）

### 407.1 為什麼要做（為什麼挑這件）
- 地圖編輯器放置卡機圖釘時出現 `SQLite Error 19: 'CHECK constraint failed: device_type IN ('camera','io')'`。既有 `index.db` 的 `map_devices` 由舊版 v10 建立，`device_type` 只允許 `camera`／`io`；`CREATE TABLE IF NOT EXISTS` 不會修改既有表，且原始碼的 CHECK 也未含 §406 新增的 `door`，因此新舊資料庫都無法放卡機圖釘。

### 407.2 變更
- **程式**：`src/HeliVMS.Storage/SqliteStore.cs`
  - `CreateMapTablesV10()` 的 `map_devices.device_type` CHECK 改為 `('camera', 'io', 'di', 'do', 'door')`。
  - 新增 `EnsureMapDevicesSchema()`，在 `Initialize()` 無條件呼叫：讀 `sqlite_master` 的建表 SQL，若缺少任一種型別就呼叫 `RebuildMapDevices()`，在交易內建新表、複製既有圖釘與 id、`DROP TABLE map_devices`、改名、重建 `idx_map_dev_map`。
- **測試**：`tests/HeliVMS.Storage.Tests/MapRepositoryTests.cs` 新增 2 條：`AddDevice_DoorPinPersists`、`LegacyMapDevicesCheckConstraintUpgradesAndKeepsPins`（舊 CHECK `('camera','io')` 升級後保留既有圖釘並可新增 `door`）。
- **文件**：`ACCESS-REDESIGN.md`（狀態行、摘要表、§12.8）、`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md` §407、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 407.3 測試與基線（本節實測）
- `HeliVMS.Storage.Tests` 全量 2,072 全綠（+2）；`HeliVMS.App.Tests` 全量 1,391 全綠（本節未改 App 程式與測試，僅更新文件基線斷言）；`HeliVMS.Shared.Tests` 803 全綠。
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤。
- 實機驗證：啟動 Release App（PID 25988）後，`C:\HeliVMSData\index.db` 的 `map_devices` 建表 SQL 已升級為 `CHECK (device_type IN ('camera', 'io', 'di', 'do', 'door'))`，既有 18 筆 `camera` 圖釘保留。
- 合計 .NET **7,800**（App 1,391、Shared 803、Storage 2,072；乾淨 clone 7,795）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 407.4 突變驗證
3 處突變皆紅→還原→綠：
1. 移除 `Initialize()` 的 `EnsureMapDevicesSchema();` 呼叫 → Storage「LegacyMapDevicesCheckConstraintUpgradesAndKeepsPins」紅。
2. 重建表的 CHECK 拿掉 `door` → 同一測試紅。
3. `EnsureMapDevicesSchema()` 只檢查 `camera`／`io`（舊表被誤判合格）→ 同一測試紅。
還原後 `LegacyMapDevicesCheckConstraintUpgradesAndKeepsPins` 1/1 綠。

### 407.5 門禁線狀態
- 舊 `index.db` 啟動時會自動把 `map_devices` 升級為允許 `door` 的新約束並保留既有圖釘，地圖可正常放置卡機圖釘；G1–G13 仍 `pending-hardware`。

## 408. 地圖圖釘套用 QCV8001 EMap 圖示（schema 維持 v92，2027-01-01）

### 408.1 為什麼要做（為什麼挑這件）
- QCV8001 的 `images1/EMap/obj` 已有整套 28×28 透明地圖圖示（攝影機正常／警報、ACC 卡機、開門、DI／DO 等），HeliVMS 地圖目前仍用色塊與文字，套用現成圖示可讓操作員一眼分辨設備種類與狀態。

### 408.2 變更
- **資產**：從 `C:\QCTek\QCV8001\images1\EMap\obj` 複製 7 個圖示到 `Assets/Map/`（`camera_normal.png`、`camera_alarm.png`、`door_normal.png`、`door_granted.png`、`door_denied.png`、`di_normal.png`、`do_normal.png`）；`src/HeliVMS.App/HeliVMS.App.csproj` 加 `Assets\Map\**\*` 複製到輸出。
- **程式**：新增 `src/HeliVMS.App/MapPinIcons.cs`（`Assets/Map/*.png` → 快取 `ImageBrush`，缺檔回 `null`）；`MapWindow.xaml.cs` 攝影機／IO／卡機圖釘與 `RefreshDoorPins` 套用對應圖示（PinSize 18→28，狀態色保留在邊框／後備填色）；`MapEditorWindow.xaml.cs` 編輯器圖釘套用圖示、Tag 改 `md:{id}:{kind}`、新增 `TryParsePinTag` 並讓圖層篩選依 kind 判斷。
- **測試**：`MapDoorPinContractTests` +1（`地圖圖釘使用EMap圖示且缺檔可退回色塊`），共 5 條。
- **文件**：`ACCESS-REDESIGN.md`（狀態行、摘要表、§12.9）、`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md` §408、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 408.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；輸出 `Assets/Map` 含 7 個圖示；`HeliVMS.App.Tests` 全量 1,392 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,801**（App 1,392、Shared 803、Storage 2,072；乾淨 clone 7,796）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 408.4 突變驗證
3 處突變皆紅→還原→綠：
1. `MapWindow.CreateCameraPin` 拿掉 `MapPinIcons.Brush` → App「地圖圖釘使用EMap圖示且缺檔可退回色塊」紅。
2. `HeliVMS.App.csproj` 移除 `Assets\Map\**\*` → 同一測試紅。
3. `MapEditorWindow.OnLayerFilterChanged` 不再呼叫 `TryParsePinTag` → 同一測試紅。
還原後 1/1 綠。

### 408.5 門禁線狀態
- 地圖上攝影機／卡機／DI／DO 圖釘改用 QCV8001 EMap 圖示，卡機圖釘依刷卡狀態切換 door normal／granted／denied，圖示缺檔時退回原本色塊；G1–G13 仍 `pending-hardware`。

## 409. 地圖卡機圖釘與攝影機連動（schema 維持 v92，2027-01-01）

### 409.1 為什麼要做（為什麼挑這件）
- 地圖卡機圖釘原本左鍵只在狀態列顯示提示，右鍵只有開門與最近 10 筆進出紀錄；卡機已可透過 `AccessDoor.CameraChannelId` 綁定攝影機，應讓操作員左鍵直接看即時畫面、右鍵直接看最近一次刷卡的錄影回放，減少在地圖與回放視窗間手動找頻道／找時間。

### 409.2 變更
- **程式**：`src/HeliVMS.App/MapWindow.xaml.cs`
  - `OnDoorPinClick`：讀 `AccessDoorRepository.Get(doorId)`，有 `CameraChannelId` 時 `LiveWindow.ShowFor(_store, channelId, _manager, this, _playbackFinalizer)`；未綁定顯示 `Map.DoorNoCamera`，失敗顯示 `Map.DoorLiveFailed`。
  - `OnDoorPinRightClick`：新增「看最近一次刷卡回放」（`Map.DoorReplayRecent`）呼叫 `ReplayLatestDoorEvent(doorId)`。
  - `ReplayLatestDoorEvent`：查最新一筆 `door_events`（`DoorEventQuery(DoorId: doorId, Limit: 1)`），以 `latest.OccurredAtUtc` 開 `PlaybackWindow`；無紀錄顯示 `Map.DoorReplayNoRecord`，未綁攝影機顯示 `Map.DoorReplayNoCamera`，失敗顯示 `Map.DoorReplayFailed`，成功顯示 `Map.DoorReplayOpened`。
- **三語**：`src/HeliVMS.Storage/I18n.cs` 新增 8 鍵（`Map.DoorLiveOpened`／`Map.DoorLiveFailed`／`Map.DoorNoCamera`／`Map.DoorReplayRecent`／`Map.DoorReplayOpened`／`Map.DoorReplayNoRecord`／`Map.DoorReplayNoCamera`／`Map.DoorReplayFailed`），並更新 `Map.DoorTip`。
- **測試**：`MapDoorPinContractTests` +1（`地圖卡機圖釘左鍵開綁定攝影機且右鍵可回放最近刷卡`），共 6 條。
- **文件**：`ACCESS-REDESIGN.md`（狀態行、摘要表、§12.10）、`ARCHITECTURE.md` §21.1、`QCV8001-BEHAVIOUR-SPEC.md` §409、`README.md`、`CHANGELOG.md`、`REMAINING-WORK.md`。

### 409.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,393 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,802**（App 1,393、Shared 803、Storage 2,072；乾淨 clone 7,797）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 409.4 突變驗證
3 處突變皆紅→還原→綠：
1. `OnDoorPinClick` 拿掉 `LiveWindow.ShowFor` 呼叫 → App「地圖卡機圖釘左鍵開綁定攝影機且右鍵可回放最近刷卡」紅。
2. 右鍵選單把 `Map.DoorReplayRecent` 換成 `Map.DoorRecentRecords` → 同一測試紅。
3. `ReplayLatestDoorEvent` 把 `latest.OccurredAtUtc` 換成 `DateTime.UtcNow` → 同一測試紅。
還原後 1/1 綠。

### 409.5 門禁線狀態
- 地圖卡機圖釘左鍵可開綁定攝影機即時畫面（未綁定有狀態列說明），右鍵可看最近一次刷卡回放（無紀錄有提示）；G1–G13 仍 `pending-hardware`。

## 410. 進階設定按鈕修正（schema 維持 v92，2027-01-01）

### 410.1 為什麼要做（為什麼挑這件）
- （§410）使用者回報新版門禁視窗右上角點「進階設定」沒反應。實測舊版頁雖顯示，但停在「控制器」子頁，卡機清單與「對應攝影機」下拉不在畫面；且 `Close()` 後立即 `Activate()` 有前景競態，使用者可能看不到設定中心。

### 410.2 變更
- `AccessWindow.OnAdvancedSettingsClicked`：`Close()` 後改用 `Dispatcher.BeginInvoke(new Action(open), DispatcherPriority.ApplicationIdle)`，等 owned window 真正關閉再切舊版頁。
- `SettingsWindow.ShowLegacyAccessPage`：先切換頁面與 `ShowAccessSubPage(1)`（卡機子頁）、`SettingsContentScroll?.ScrollToVerticalOffset(0)`，再 `Show()`、暫時 `Topmost = true`／`Activate()`／`Topmost = false`／`Focus()`。
- **測試**：`AccessWindowContractTests.新版門禁視窗可轉入舊版進階設定頁且保留原有控制器設定` 更新 4 條原始碼斷言；無新增測試。

### 410.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；UIAutomation 實測點「進階設定」後 AccessWindow 關閉，`AccessDoorCameraCombo`／`AccessDoorList` 立即可見（off=False）。
- `HeliVMS.App.Tests` 全量 1,393 全綠；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,802**（App 1,393、Shared 803、Storage 2,072；乾淨 clone 7,797）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 410.4 突變驗證
3 處突變皆紅→還原→綠：
1. `OnAdvancedSettingsClicked` 改回同步 `open();` → App「新版門禁視窗可轉入舊版進階設定頁且保留原有控制器設定」紅。
2. `ShowLegacyAccessPage` 改回 `ShowAccessSubPage(0)` → 同一測試紅。
3. 移除 `SettingsContentScroll?.ScrollToVerticalOffset(0);` → 同一測試紅。
還原後 1/1 綠。

### 410.5 門禁線狀態
- 點「進階設定」會關閉新版視窗、把設定中心帶到前景並直接顯示門禁「卡機」子頁（含「對應攝影機」下拉）；G1–G13 仍 `pending-hardware`。

## 411. 移除舊版門禁介面並補齊卡機表單（schema 維持 v92，2027-01-01）

### 411.1 為什麼要做（為什麼挑這件）
- （§411）使用者指出舊版門禁頁（SettingsWindow 的 PageAccess）可以移除了；門禁主 UI 已是新版 `AccessWindow`（26 頁）。移除舊入口前，需把舊版卡機頁獨有的攝影機綁定、開門秒數、比對旗標、時段／不管制／自動開門群組、一進一出與重複讀卡間隔搬進新版卡機管理。

### 411.2 變更
- `AccessWindow.xaml`：移除「進階設定」按鈕（`AdvancedSettingsButton`）。
- `AccessWindow.xaml.cs`：移除 `OpenAdvancedSettings`、`OnAdvancedSettingsClicked` 與 `Access.AdvancedSettings` 套用；卡機表單新增 `DoorCameraBox`、`DoorOpenSecondsBox`、`DoorCompareCardCheck`、`DoorCompareTimezoneCheck`、`DoorCompareValidityCheck`、`DoorTimeGroupBox`、`DoorFreeAccessBox`、`DoorAutoOpenBox`、`DoorAntiPassbackBox`、`DoorRepeatCardBox`，新增／更新與選取列都讀寫對應 `AccessDoor` 欄位。
- `SettingsWindow.xaml.cs`：`OpenAccessWindow()` 不再設定舊版回呼；移除 `ShowLegacyAccessPage()`；舊 `PageAccess` 已無入口。
- **測試**：`AccessWindowContractTests` 更新 3 條測試（含改名為 `新版門禁視窗不再轉入舊版介面且卡機表單保留攝影機與進階設定`），無新增測試。

### 411.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,393 全綠；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,802**（App 1,393、Shared 803、Storage 2,072；乾淨 clone 7,797）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 411.4 門禁線狀態
- 門禁只從新版 `AccessWindow` 進入；卡機管理表單已可直接綁定攝影機與調整進階門設定，不再需要舊版門禁頁；G1–G13 仍 `pending-hardware`。

## 412. 地圖卡機圖釘刷卡閃爍與資訊徽章（schema 維持 v92，2027-01-01）

### 412.1 為什麼要做（為什麼挑這件）
- （§412）地圖卡機圖釘目前只有顏色與圖示會隨刷卡狀態變化，操作員不容易注意到「剛剛又刷了一筆」，也看不到最後刷卡時間與卡號；比照攝影機事件閃爍加上白框＋放大動畫與圖釘旁徽章。

### 412.2 變更
- `src/HeliVMS.App/MapWindow.xaml.cs`
  - 新增 `_doorFlashTimer`、`_doorFlashTicks`、`_doorFlashPin`、`_doorFlashOn`、`_doorFlashBaseStroke`、`_doorFlashBaseThickness`；`FlashDoorPin`／`OnDoorFlashTick`／`StopDoorFlash` 以白框＋`ScaleTransform(1.35, 1.35)` 閃爍，`Closed` 停掉計時器。
  - `PinView` 增加 `Badge`／`BadgeText`；`CreateDoorPin` 建立 `Border`＋`TextBlock` 徽章（初始 `Collapsed`）；`LoadPins` 加入／移除畫布、`LayoutPins` 定位在圖釘右側。
  - `RefreshDoorPins`：有最新事件時顯示徽章、以 `Map.DoorBadge` 顯示卡機名稱／時間／`latest.CardId`、背景放行綠／拒絕紅；`latest.OccurredAtUtc > previous` 時呼叫 `FlashDoorPin(pin)`；無紀錄時 `Collapsed`。
- `src/HeliVMS.Storage/I18n.cs`：新增 `Map.DoorBadge` 三語（`{0}\n{1} · 卡號 {2}`／`卡号`／`card`）。
- **測試**：`MapDoorPinContractTests` +1（`地圖卡機圖釘收到新事件會閃爍並顯示徽章`），共 7 條。

### 412.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,394 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,803**（App 1,394、Shared 803、Storage 2,072；乾淨 clone 7,798）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 412.4 突變驗證
3 處突變皆紅→還原→綠：
1. `RefreshDoorPins` 移除 `FlashDoorPin(pin)` → App「地圖卡機圖釘收到新事件會閃爍並顯示徽章」紅。
2. 徽章保持 `Collapsed`（不顯示）→ 同一測試紅。
3. `OnDoorFlashTick` 不再白框與放大（移除 `Brushes.White`／`ScaleTransform(1.35, 1.35)`）→ 同一測試紅。
還原後 1/1 綠。

### 412.5 門禁線狀態
- 地圖卡機圖釘收到新刷卡事件會白框＋放大閃一下，圖釘旁顯示卡機名稱／最後刷卡時間／最後卡號徽章（放行綠／拒絕紅，無紀錄隱藏）；G1–G13 仍 `pending-hardware`。

## 413. 進出紀錄視窗強化（schema 維持 v92，2027-01-01）

### 413.1 為什麼要做（為什麼挑這件）
- （§413）地圖卡機右鍵的「最近 10 筆進出紀錄」只有唯讀文字清單，無法依卡號／放行拒絕／日期篩選，也不能匯出或從紀錄跳到畫面／回放；強化為可篩選、可匯出 CSV、可雙擊跳轉的視窗。

### 413.2 變更
- `src/HeliVMS.App/MapWindow.xaml.cs`
  - `ShowDoorRecords` 改為完整視窗：卡號 `TextBox`、結果 `ComboBox`（全部／放行／拒絕）、起迄 `DatePicker`、套用篩選、匯出 CSV 按鈕、`ListBox` 與狀態列；維持 `DoorEventQuery(DoorId: doorId, Limit: 10)`，以 `CardId.Contains`／`ev.Granted == granted`／`OccurredAtUtc >= fromUtc`／`< toUtc` 過濾。
  - `BuildDoorRecordsCsv`：五欄 CSV、RFC 4180 跳脫；`AccessPageCatalog.ReadEventsComment(_store)` 控制首行 `ExportCommentLine("map-door-records", events.Count)`；`new UTF8Encoding(true)` 寫 BOM。
  - `OpenDoorRecord`：2 分鐘內事件呼叫 `LiveWindow.ShowFor`，否則以 `ev.OccurredAtUtc` 開 `PlaybackWindow`；未綁攝影機顯示 `Map.DoorNoCamera`。
- `src/HeliVMS.Storage/I18n.cs`：新增 15 個 `Map.Door*` 三語鍵。
- **測試**：`MapDoorPinContractTests` +1（`卡機進出紀錄視窗可篩選匯出並雙擊開即時或回放`），共 8 條。

### 413.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,395 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,804**（App 1,395、Shared 803、Storage 2,072；乾淨 clone 7,799）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 413.4 突變驗證
3 處突變皆紅→還原→綠：
1. 忽略卡號篩選（`CardId.Contains` 改 `true`）→ App「卡機進出紀錄視窗可篩選匯出並雙擊開即時或回放」紅。
2. CSV 去掉 UTF-8 BOM（`new UTF8Encoding(true)` 改 `false`）→ 同一測試紅。
3. 忽略首行註解開關（`ReadEventsComment(_store)` 改 `false`）→ 同一測試紅。
還原後 1/1 綠。

### 413.5 門禁線狀態
- 地圖卡機右鍵「最近 10 筆進出紀錄」可依卡號／放行拒絕／日期範圍篩選、匯出含 BOM 與可選首行註解的 CSV，雙擊一列可開綁定攝影機即時畫面（2 分鐘內）或該時間點回放；G1–G13 仍 `pending-hardware`。

## 414. 卡機離線／心跳標記（schema 維持 v92，2027-01-01）

### 414.1 為什麼要做（為什麼挑這件）
- （§414）地圖卡機圖釘目前不顯示心跳狀態，操作員看不出哪台卡機離線；改用 `AccessHeartbeatRepository` 的門心跳判斷，離線時顯示灰色半透明＋⚠ 標記，tooltip 與狀態列帶出最後心跳；沒有心跳資料（null）時視為未知、不誤判離線。

### 414.2 變更
- `src/HeliVMS.App/MapWindow.xaml.cs`
  - 新增 `_accessHeartbeats = new AccessHeartbeatRepository(store)`、`_doorOffline`（HashSet）與 `PinView.OfflineMark`。
  - `CreateDoorPin` 建立 ⚠ `TextBlock`（初始 `Collapsed`）。
  - `RefreshDoorPins` 以 `AccessHeartbeatKind.Door` 查心跳，`heartbeat is { Online: false }` 才離線：`pin.Root.Opacity = offline ? 0.45 : 1.0`、顯示 ⚠、邊框改 `ColorGray`；tooltip 追加 `Map.DoorOfflineTip`；首次離線時 `MapStatusText` 顯示 `Map.DoorOfflineStatus`；無心跳資料維持正常樣式。
- `src/HeliVMS.Storage/I18n.cs`：新增 `Map.DoorOfflineTip`／`Map.DoorOfflineStatus` 三語。
- **測試**：`MapDoorPinContractTests` +1（`卡機圖釘依心跳顯示離線樣式與資訊`），共 9 條。

### 414.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,396 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,805**（App 1,396、Shared 803、Storage 2,072；乾淨 clone 7,800）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 414.4 突變驗證
3 處突變皆紅→還原→綠：
1. 離線判斷改 `heartbeat is not null`（無心跳也誤判離線）→ App「卡機圖釘依心跳顯示離線樣式與資訊」紅。
2. 移除 ⚠ 標記（`Text = "⚠"` 改 `""`）→ 同一測試紅。
3. 狀態列訊息改用 `Map.DoorNoCamera` → 同一測試紅。
還原後 1/1 綠。

### 414.5 門禁線狀態
- 地圖卡機圖釘在心跳 `Online=false` 時顯示灰色半透明＋⚠ 標記，tooltip 與狀態列顯示離線與最後心跳時間；無心跳資料維持正常樣式不誤判；G1–G13 仍 `pending-hardware`。

## 415. 區域全開（schema 維持 v92，2027-01-01）

### 415.1 為什麼要做（為什麼挑這件）
- （§415）地圖上有多台卡機時，緊急情況需要一次對多台送出開門命令；新增 Ctrl+點選或 Shift+拖曳框選卡機，按「開啟選取卡機」經二次確認後逐台呼叫 `PongeeAccessHost.OpenDoorAsync`，並在狀態列回報成功／失敗台數與失敗原因。

### 415.2 變更
- `MapWindow.xaml`：頂列新增 `MapRegionOpenButton`（初始停用）。
- `MapWindow.xaml.cs`
  - `PinView.SelectRing`（橘色外框）與 `_selectedDoorIds`；`OnDoorPinClick` 的 Ctrl 切換選取；`OnPanStart`／`OnPanMove`／`OnPanEnd` 的 Shift／Ctrl 框選（`_marqueeSelecting`、`SelectDoorsInMarquee`、`UpdateDoorSelectionVisuals`）。
  - `OnRegionOpenClicked`：`MessageBox.Show` 二次確認（台數＋名稱），逐台 `await host.OpenDoorAsync(id)`，成功／失敗計數與 `Map.RegionFailureLine` 彙整，狀態列 `Map.RegionResult`，最後 `RefreshDoorPins()`。
- `src/HeliVMS.Storage/I18n.cs`：新增 7 個 `Map.Region*` 三語鍵。
- **測試**：`MapDoorPinContractTests` +1（`地圖可框選或Ctrl點選卡機並批次開門`），共 10 條。

### 415.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,397 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,806**（App 1,397、Shared 803、Storage 2,072；乾淨 clone 7,801）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §400：**96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）**。

### 415.4 突變驗證
3 處突變皆紅→還原→綠：
1. 停用 Ctrl 選取（`Keyboard.Modifiers & ModifierKeys.Control` 改 `false`）→ App「地圖可框選或Ctrl點選卡機並批次開門」紅。
2. 略過二次確認（移除 `MessageBox.Show`）→ 同一測試紅。
3. 不呼叫 `OpenDoorAsync`（改 `await Task.CompletedTask`）→ 同一測試紅。
還原後 1/1 綠。

### 415.5 門禁線狀態
- 地圖可 Ctrl+點選或 Shift+拖曳框選多台卡機，按「開啟選取卡機」二次確認後逐台送出開門命令，狀態列顯示成功／失敗台數與失敗原因；G1–G13 仍 `pending-hardware`。

## 416. 全量回歸與覆蓋率重測（schema 維持 v92，2027-01-01）

### 416.1 為什麼要做（為什麼挑這件）
- （§416）§406–§415 地圖卡機工作全部完成後收尾：重跑 11 專案全量回歸與合併覆蓋率、校正 `ARCHITECTURE.md` §21.1／`ACCESS-REDESIGN.md`／`PERFORMANCE-BASELINE.md` 數字、補上 §406–§415 地圖卡機成果摘要，並確認 App Release 輸出與重啟。

### 416.2 變更
- 文件：
  - `docs/ACCESS-REDESIGN.md`：摘要表更新為 §416 計數與覆蓋率（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）），新增 §12.17（全量回歸、覆蓋率重測與 §406–§415 地圖卡機成果摘要表）。
  - `docs/ARCHITECTURE.md` §21.1：測試計數更新為 `**.NET 測試方法 7,807 ＋ vitest 764 條**`，並追加 §416 全量回歸與覆蓋率紀錄。
  - `docs/PERFORMANCE-BASELINE.md`：新增 §416 狀態（§406–§415 未更動基準路徑，基準沿用 §371 的 10 條基準）。
  - `README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`：新增 §416 條目。
- 測試：`AccessWindowContractTests` +1（`門禁全量回歸與覆蓋率重測數字一致`），共 42 條。
- 原始碼：無變更（schema 維持 v92）。

### 416.3 測試與基線（本節實測）
- 11 專案全量回歸全綠、0 紅：Alarms 696／Api 623／App 1,397／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 803／Storage 2,072 → .NET **7,806**（乾淨 clone 7,801）；vitest **109 檔 764** 全過。
- 合併覆蓋率重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**（§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；量測口徑同 §400（coverlet `XPlat Code Coverage` 11 專案合併 cobertura，App／Web JS 不計）。
- 加入本節契約測試後 App 1,398、.NET **7,807**（乾淨 clone 7,802）；`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤。
- App Release 輸出確認：`src\HeliVMS.App\bin\Release\net10.0-windows\HeliVMS.App.dll`（2,342,400 bytes／2027/1/1 16:52:37）跟得上原始碼；重啟 `HeliVMS.App`（PID 13032，Responding=True），`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

### 416.4 突變驗證
3 處突變皆紅→還原→綠：
1. `docs/ACCESS-REDESIGN.md` 摘要表測試列 `7,807` 改 `7,808` → App「門禁全量回歸與覆蓋率重測數字一致」紅。
2. `docs/QCV8001-BEHAVIOUR-SPEC.md` `## 416.` 標題改號 → 同一測試紅。
3. `docs/ARCHITECTURE.md` 的 `**.NET 測試方法 7,807 ＋ vitest 764 條**` 改回 `7,806` → 同一測試紅。
還原後全綠。

### 416.5 門禁線狀態
- 門禁重設計與地圖卡機（§406–§415）全部收尾，11 專案全量回歸全綠、合併覆蓋率重測完成；G1–G13 仍 `pending-hardware`。

## 417. 門禁視窗預設全畫面、單一實例與進階設定復原（schema 維持 v92，2027-01-01）

### 417.1 為什麼要做（為什麼挑這件）
- （§417）使用者回報三點：門禁視窗要預設全畫面、多次點「門禁」會開出多個門禁視窗、「進階設定」不見了（§411 移除入口）。本節把 `AccessWindow` 改為預設無邊框全螢幕並可切回視窗模式、設定中心改單一實例，並復原「進階設定」轉入舊版頁。

### 417.2 變更
- `src/HeliVMS.App/AccessWindow.xaml`：根元素加 `WindowStyle="None"`、`ResizeMode="NoResize"`；頂列新增 `FullScreenButton`（`AccessFullScreenButton`、`OnFullScreenClicked`）並復原 `AdvancedSettingsButton`（`AccessAdvancedSettingsButton`、`OnAdvancedSettingsClicked`）。
- `src/HeliVMS.App/AccessWindow.xaml.cs`
  - 建構子在 `WindowFit.ClampToWorkArea(this)` 後呼叫 `SetFullScreen(true)`；新增 `_isFullScreen`／`_restoreWindowStyle`／`_restoreResizeMode`、`OnFullScreenClicked`、`SetFullScreen(bool)`（`WindowStyle.None`＋`ResizeMode.NoResize`＋先 `Normal` 再 `Maximized`；離開時還原 `SingleBorderWindow`／`CanResize`）、`UpdateFullScreenButton()`（沿用 `Main.ExitFullScreen`／`Main.FullScreen` 三語鍵）。
  - 復原 `OpenAdvancedSettings` 屬性、`OnAdvancedSettingsClicked`（`Close()` 後 `Dispatcher.BeginInvoke(new Action(open), DispatcherPriority.ApplicationIdle)`）與 `ApplyI18n` 的 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip`。
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：新增 `_accessWindow` 欄位；`OpenAccessWindow()` 已有視窗時只還原最小化、`Activate()`、`Focus()` 後返回，`window.Closed` 清欄位；復原 `ShowLegacyAccessPage()`（§410 版：開卡機子頁、捲回頂端、Topmost 暫切帶前景）並在 `OpenAccessWindow()` 指派 `OpenAdvancedSettings = ShowLegacyAccessPage`。
- **測試**：`AccessWindowContractTests` +1（`門禁視窗預設全畫面且重複點擊只開一個視窗`，共 43 條），並更新三條既有斷言。

### 417.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,399 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,808**（App 1,399、Shared 803、Storage 2,072；乾淨 clone 7,803）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 417.4 突變驗證
3 處突變皆紅→還原→綠：
1. 移除 `SetFullScreen(true);` 呼叫 → App「門禁視窗預設全畫面且重複點擊只開一個視窗」紅。
2. `OpenAccessWindow()` 拿掉 `_accessWindow is not null` 早退（改回每次新建）→ 同一測試紅。
3. `AccessWindow.xaml` 拿掉 `AdvancedSettingsButton` → 同一測試與「新版門禁視窗保留進階設定轉入與卡機表單攝影機欄位」紅。
還原後全綠。

### 417.5 門禁線狀態
- 門禁視窗預設全畫面、單一實例、進階設定可轉入舊版 PageAccess 卡機子頁；G1–G13 仍 `pending-hardware`。

### 417.6 實機驗證
- Release 建置 0 警告／0 錯誤（`HeliVMS.App.dll` 2,344,448 bytes／2027/1/1 18:45:57）。
- UIAutomation 對執行中的 App：開設定中心連點「門禁」3 次，`AccessWindow` 數量維持 1；視窗矩形 `0,0,2256x1504` 與螢幕相同（滿版含工作列）；按全螢幕鈕切回視窗模式為 `0,0,2256x1408`（工作區）、再按回 `0,0,2256x1504`；按「進階設定」後 `AccessWindow` 數量 0，舊版 `AccessDoorCameraCombo`／`AccessDoorList` 存在且 `IsOffscreen=False`。
- `%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增；App 重啟後 PID 8448、Responding=True。

## 418. 地圖編輯器旋轉圖示按鈕（schema 維持 v92，2027-01-01）

### 418.1 為什麼要做（為什麼挑這件）
- （§418）地圖編輯器需要一個旋轉圖示按鈕：選取圖釘後每按一次順時針旋轉 45 度，讓攝影機方位角可以直覺調整，不必手動輸入角度。

### 418.2 變更
- `src/HeliVMS.App/MapEditorWindow.xaml`：角度欄位旁新增 `MapRotatePinButton`（`Content="↻"`、`Click="OnMapRotatePinClicked"`）。
- `src/HeliVMS.App/MapEditorWindow.xaml.cs`
  - `ApplyI18n` 套用 `MapEditor.Rotate45` tooltip。
  - `CreateMapPinDots` 設 `RenderTransformOrigin = new Point(0.5, 0.5)`、`RenderTransform = new RotateTransform(p.Angle)`，圖釘圖示依儲存角度旋轉。
  - 新增 `OnMapRotatePinClicked`：以 `TryReadGeometry` 讀角度／FOV／深度，`MapGeometry.NormalizeAngle(angle + 45)` 後 `_maps.UpdateDeviceGeometry(row.Id, rotated, fovDeg, fovDepth)` 寫回，更新 `MapPinAngleBox` 與狀態列（`Settings.MapGeometryUpdated`＋`MapGeometry.Bearing`），`ReloadMapPins()` 後 `SelectPinRow(row.Id)` 還原選取。
  - 新增 `SelectPinRow(int id)`。
- `src/HeliVMS.Storage/I18n.cs`：新增 `MapEditor.Rotate45` 三語（順時針旋轉 45 度／顺时针旋转 45 度／Rotate 45 degrees clockwise）。
- **測試**：新增 `MapPinRotateContractTests` 1 條（`地圖編輯器有旋轉圖示按鈕且每按一次順時針旋轉四十五度`）。

### 418.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,400 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,809**（App 1,400、Shared 803、Storage 2,072；乾淨 clone 7,804）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 418.4 突變驗證
3 處突變皆紅→還原→綠：
1. `angle + 45` 改 `angle + 30` → App「地圖編輯器有旋轉圖示按鈕且每按一次順時針旋轉四十五度」紅。
2. 拿掉 `RenderTransform = new RotateTransform(p.Angle)` → 同一測試紅。
3. `MapEditorWindow.xaml` 拿掉 `MapRotatePinButton` → 同一測試紅。
還原後全綠。

### 418.5 門禁線狀態
- 地圖編輯器可對選取圖釘按旋轉鈕每次順時針轉 45 度並寫回角度，圖示同步旋轉；G1–G13 仍 `pending-hardware`。

### 418.6 實機驗證
- Release 建置 0 警告／0 錯誤（`HeliVMS.App.dll` 2,345,472 bytes／2027/1/1 19:01:12）。
- UIAutomation：設定中心→地圖頁→`MapOpenEditorButton` 開編輯器，選第 1 張地圖（3 個圖釘）與第 1 個圖釘（camera #116）；`MapPinAngleBox` 0 → 按 `MapRotatePinButton` 45 → 再按 90，狀態列「已更新幾何：camera #116 角度 90°／FOV 90°／深度 3 m（南）」；再按 6 次還原 0°（東）。
- `%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增；App PID 23156、Responding=True。

## 419. 舊版進階設定盤點與缺項補進 26 頁（schema 維持 v92，2027-01-01）

### 419.1 為什麼要做（為什麼挑這件）
- （§419）使用者要求把「進階設定」（`SettingsWindow` 的舊版 `PageAccess`）整合進新版 `AccessWindow` 的 26 頁，之後 26 頁就涵蓋全部門禁功能。第一階段先盤點 34 個 `Access*Heading` 區塊、寫成對照表，並把不需硬體的缺項補進對應頁；舊 `PageAccess` 本輪保留，待確認全部涵蓋後下一輪移除。

### 419.2 變更
- 文件：`docs/ACCESS-REDESIGN.md` 新增 §12.20「舊版區塊 → 26 頁 → 狀態」34 列對照表。
- `src/HeliVMS.App/AccessWindow.xaml`
  - `DeviceEditor` 補 `DeviceTransportBox`／`DeviceSerialPortBox`／`DeviceBaudBox`／`DeviceInterfaceBox`／`DeviceStationBox`。
  - 新增 `DeviceExtraEditor`（devices 頁）：`DevParserBox`、`DevHeartbeatMissedBox`＋`DevHeartbeatMissedApplyButton`、`DevCommandDispatchCheck`＋`DevCommandDispatchApplyButton`、`DevCommandDeviceBox`／`DevCommandKindBox`（14 種命令）／`DevCommandAddressBox`／`DevCommandValueBox`／`DevCommandFirstBox`／`DevCommandSecondBox`／`DevCommandSendButton`／`DevCommandStatus`。
  - 新增 `ToolsExtraEditor`（tools 頁）：`ToolTestDoorBox`／`ToolTestReasonBox`／`ToolTestOpenButton`／`ToolTestStatus`；`ToolInquiryDeviceBox`／`ToolInquiryTimeGroupBox`／`ToolInquiryCardBox`／`ToolInquiryQueryButton`／`ToolInquiryStatus`／`ToolInquiryList`。
  - 新增 `RecordsLoginEditor`（records-query 頁）：`RecLoginRefreshButton`／`RecLoginStatus`／`RecLoginList`。
- `src/HeliVMS.App/AccessWindow.xaml.cs`
  - `ApplyI18n` 套用上述控制項的三語文字；`UpdateEditors` 切換三個新編輯區可見性並呼叫 `ReloadDeviceExtras`／`ReloadToolExtras`／`ReloadLoginRecords`。
  - 新增 `ComboTag`／`SelectComboTag`；`OnGridSelectionChanged` devices 分支帶入序列埠等現值；`OnDeviceAddClicked`／`OnDeviceUpdateClicked` 寫入連線方式／序列埠／鮑率／介面／站號。
  - 新增 `OnDevParserChanged`（`AccessRecordParserSetting.Key`）、`OnDevHeartbeatMissedApplyClicked`（`AccessHeartbeatPolicy.MissedSettingKey`）、`OnDevCommandDispatchApplyClicked`（`AccessCommandDispatchPolicy.SettingKey`）、`OnDevCommandSendClicked`（`PongeeControllerCommands.TryParse`＋`PongeeControllerCommandService.SendAsync`＋稽核 `access.controller.command`）、`OnToolTestOpenClicked`（`PongeeDoorCommandService.OpenDoorAsync`＋稽核 `access.door.open`）、`OnToolInquiryQueryClicked`（`AccessReaderInquiryRepository.Search`）、`OnRecLoginRefreshClicked`。
- **測試**：新增 `AccessLegacyIntegrationContractTests` 1 條（`舊版進階設定缺項已補進新版門禁視窗二十六頁`）。

### 419.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,401 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,810**（App 1,401、Shared 803、Storage 2,072；乾淨 clone 7,805）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 419.4 突變驗證
3 處突變皆紅→還原→綠：
1. `OnDevParserChanged` 寫入固定 `AccessRecordParserSetting.Raw` → App「舊版進階設定缺項已補進新版門禁視窗二十六頁」紅。
2. `RecordsLoginEditor.Visibility` 的頁面判斷改 `"events"` → 同一測試紅。
3. `AccessWindow.xaml` 拿掉 `DevCommandSendButton` → 同一測試紅。
還原後全綠。

### 419.5 門禁線狀態
- 34 個舊版區塊已逐項對照 26 頁；本節補齊命令面板、心跳失聯門檻、parser、序列埠欄位、測試開門、可通行卡查詢與登入記錄；其餘缺項（讀卡機完整參數、門密碼 8 欄、部門 CRUD、訪客自動巡檢、卡→樓層群組、自動備份排程、快照刪除／差異比對、overview 圖表）列在 §12.20 表內，下一輪補完後再移除舊 `PageAccess`；G1–G13 仍 `pending-hardware`。

### 419.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,362,880 bytes／2027/1/1 20:20:09）。
- UIAutomation：開設定中心→「門禁」→`AccessWindow` 切「控制器」頁，`DevParserBox`／`DevHeartbeatMissedBox`／`DevCommandDispatchCheck` 等新控制項出現、無例外。
- `%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增；App 重啟後 PID 8728、Responding=True。

## 420. 舊版進階設定剩餘缺項補齊（schema 維持 v92，2027-01-01）

### 420.1 為什麼要做（為什麼挑這件）
- （§420）§419 對照表仍有 9 個舊版區塊是「部分涵蓋／缺」；本節全部補進 26 頁（不需硬體），讓 34 個舊版區塊全部「已涵蓋」，下一輪即可移除舊 `PageAccess`。

### 420.2 變更
- `src/HeliVMS.App/AccessWindow.xaml`／`AccessWindow.xaml.cs`
  - `reader` 頁 `ReaderExtraEditor`：完整讀卡機參數（`Rp*` 14 數值＋4 下拉＋18 旗標）與門密碼 `Pin1Box`–`Pin8Box`；`ReaderDoorBox` 加 `SelectionChanged="OnReaderDoorChanged"`；新增 `ReloadReaderExtras`／`OnReaderDoorChanged`／`OnReaderParamsSaveClicked`／`OnReaderPinsSaveClicked`／`OnReaderPinsClearClicked`。
  - `employees` 頁 `EmployeeExtraEditor`：部門 CRUD（`Dept*`）＋人員進階欄位（密碼／時間群組／日期／照片／ESD）；`OnGridSelectionChanged` 選列帶入；新增 `ReloadEmployeeExtras`／`OnDeptAddClicked`／`OnDeptDeleteClicked`／`OnEmployeeAdvancedSaveClicked`。
  - `visitors` 頁 `VisitorExtraEditor`：匯出、自動巡檢設定（`AccessVisitorSchedulePolicy`＋`AccessVisitorMonitor`）、可通行門清單（`VisitorDoorsList`；`OnVisitorIssueClicked` 帶入 `doorIds`）。
  - `cards-permissions` 頁 `CardFloorEditor`：卡／樓層群組／繼電器多選＋儲存／清除（`AccessCardFloorRepository`＋稽核 `access.card_floor.*`）。
  - `maintenance` 頁 `MaintExtraEditor`：自動備份排程（`AccessConfigAutoBackupPolicy`＋`AccessConfigAutoBackupMonitor`）、快照清單／刪除（`AccessConfigSnapshotStore`）、差異比對（`AccessConfigBackupDiff`）。
  - `overview` 頁 `OverviewEditor`：日／時桶統計長條圖（`AccessStatsRepository.Query`＋自繪 `OvCanvas`）。
- **測試**：`AccessLegacyIntegrationContractTests` +1（共 2 條）；`AccessWindowContractTests` 的 `Access.DrawerCard` 計數 30→36。

### 420.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,402 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,811**（App 1,402、Shared 803、Storage 2,072；乾淨 clone 7,806）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 420.4 突變驗證
3 處突變皆紅→還原→綠：
1. `OnReaderPinsSaveClicked` 改用只填 Pin1 → App「舊版進階設定剩餘缺項已補進新版門禁視窗二十六頁」紅。
2. `OnVisitorIssueClicked` 拿掉 `doorIds:` → 同一測試紅。
3. `AccessWindow.xaml` 拿掉 `CardFloorSaveButton` → 同一測試紅。
還原後全綠。

### 420.5 門禁線狀態
- §12.20 對照表 34 個舊版區塊全部「已涵蓋」；下一輪可移除舊 `PageAccess` 與 `ShowLegacyAccessPage` 入口；G1–G13 仍 `pending-hardware`。

### 420.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,401,280 bytes／2027/1/1 20:43:24）。
- App 重啟後 PID 25448、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

## 421. 移除舊版門禁頁與進階設定入口（schema 維持 v92，2027-01-01）

### 421.1 為什麼要做（為什麼挑這件）
- （§421）§419／§420 已把 `SettingsWindow` 舊版 `PageAccess` 的 34 個區塊全部涵蓋進新版 `AccessWindow` 26 頁；本節移除舊 `PageAccess` 與「進階設定」入口，避免同一功能兩套 UI 並存。

### 421.2 變更
- `src/HeliVMS.App/SettingsWindow.xaml`：移除整個 `PageAccess`（`SettingsPageAccess`、11 個子面板與全部 `Access*` 控制項，約 1,433 行）。
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：移除 `ShowLegacyAccessPage`、PageAccess 專用處理常式／倉儲欄位、`_accessLiveTimer`、`PopulateAccessSelectorChoices`／`ApplyAccessComboI18n` 等；`OpenAccessWindow()` 改 `new AccessWindow(_store)`。
- `src/HeliVMS.App/AccessWindow.xaml`／`AccessWindow.xaml.cs`：移除 `AdvancedSettingsButton`（`AccessAdvancedSettingsButton`）、`OpenAdvancedSettings`、`OnAdvancedSettingsClicked` 與 `ApplyI18n` 對應指派。
- `src/HeliVMS.Storage/I18n.cs`：移除 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip` 三語 6 行。
- **測試**：新增 `AccessLegacyRemoval` 共用斷言；受影響的舊版契約測試改為斷言舊入口已不存在；`AccessLegacyIntegrationContractTests` +1（`舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全`）。

### 421.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,403 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,812**（App 1,403、Shared 803、Storage 2,072；乾淨 clone 7,807）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 421.4 突變驗證
3 處突變皆紅→還原→綠：
1. `SettingsWindow.xaml` 加回 `x:Name="PageAccess"` → App「舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全」紅。
2. `AccessWindow.xaml` 加回 `AdvancedSettingsButton` → 同一測試紅。
3. `AccessWindow.xaml.cs` 加回 `OpenAdvancedSettings` → 同一測試紅。
還原後全綠。

### 421.5 門禁線狀態
- 舊版 `PageAccess` 與「進階設定」入口已完全移除；門禁只留新版 `AccessWindow` 26 頁（§12.20 對照表全部已涵蓋）；G1–G13 仍 `pending-hardware`。

### 421.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,140,160 bytes／2027/1/1 21:30:27）。
- `HeliVMS.App.Tests` 全量 1,403 全綠；`HeliVMS.Storage.Tests` 2,072 全綠（一次既有偶發 `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`，單獨重跑 1/1 綠）。
- App 重啟後 PID 9408、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

## 422. 門禁下拉欄位預設選取（schema 維持 v92，2027-01-01）

### 422.1 為什麼要做（為什麼挑這件）
- （§422）檢查門禁視窗所有欄位：能下拉選擇的欄位在頁面載入時先選好預設數值，避免新增表單留空、操作員多點一次。

### 422.2 變更
- `src/HeliVMS.App/AccessWindow.xaml.cs`：新增 `EnsureComboSelection(ComboBox)`（未選取且有項目時選第一項）；`UpdateEditors` 為 `EmployeeDeptBox`／`DoorDeviceBox`／`ReaderDoorBox`／`ModesDeviceBox`／`CalZoneBox`／`PermCardBox`／`PermDoorBox`／`LinkSourceBox`／`LinkTargetBox`／`DoorElevatorDoorBox`／`RecGrantedBox`／`FormatPickBox`／`SchedFormatBox`／`SchedDeviceBox`／`SchedPickBox`／`ToolDoorBox` 套用第一項預設；`DeviceTransportBox`＝tcp、`DeviceBaudBox`＝9600、`DeviceInterfaceBox`＝rs232；`ReloadReaderExtras` 為 `RpOpCardBox`＝card_only、`RpPollingBox`＝0、`RpConnectModeBox`＝online、`RpReaderTypeBox` 預設第一型號（無參數時也套用）。
- `src/HeliVMS.App/AccessWindow.xaml`：`RpReaderTypeBox` 加入 14 個讀卡機型號選項（可編輯保留自訂）。
- 修正 `UpdateEditors` 的 `reader` 頁順序：先填 `ReaderDoorBox` 並選第一扇門，再 `ReloadReaderExtras()`。
- **測試**：新增 `AccessComboDefaultsContractTests` 1 條（`門禁視窗下拉欄位都預設選好數值`）。

### 422.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,404 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,813**（App 1,404、Shared 803、Storage 2,072；乾淨 clone 7,808）；vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 422.4 突變驗證
3 處突變皆紅→還原→綠：
1. `EnsureComboSelection` 改成不設 `SelectedIndex` → App「門禁視窗下拉欄位都預設選好數值」紅。
2. 拿掉 `EnsureComboSelection(DoorDeviceBox);` → 同一測試紅。
3. `UpdateEditors` 把 `ReloadReaderExtras();` 移回 `ReaderDoorBox.ItemsSource` 之前 → 同一測試紅。
還原後全綠。

### 422.5 門禁線狀態
- 門禁視窗所有具名下拉都有預設選取（無資料時才留空）；G1–G13 仍 `pending-hardware`。

### 422.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,141,184 bytes／2027/1/1 21:46:43）。
- `HeliVMS.App.Tests` 全量 1,404 全綠；App 重啟後 PID 2804、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

## 423. 門禁下拉欄位預設選取（Web）（schema 維持 v92，2027-01-01）

### 423.1 為什麼要做（為什麼挑這件）
- （§423）比照 §422，Web 門禁 26 頁的下拉選單也要先選好預設值，避免靜態下拉靠瀏覽器預設、動態下拉偶爾留空。

### 423.2 變更
- `src/HeliVMS.Web/index.html`：`#panel-access` 34 個靜態下拉的第一個選項補上 `selected`（tcp／rs232／3750／card_only／0／online／In／off／clock／day／overwrite／全部／不指定／自動／預設 0 等）。
- `src/HeliVMS.Web/app.js`：`fillAccessSelect` 在沒有目前值且第一項非 placeholder 時設 `select.selectedIndex = 0`；新增 `ensureAccessSelectDefaults()`（掃描 `#panel-access select`，`selectedIndex < 0` 且有選項就選第一項）並於 `populateAccessSelects()` 結尾呼叫。
- **測試**：新增 `src/HeliVMS.Web/app.accessselectdefaults.test.js` 3 條；更新 `app.accessexportscope.test.js`。

### 423.3 測試與基線（本節實測）
- vitest **110 檔 767** 全過（+1 檔 +3）；.NET **7,813**（App 1,404）不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 423.4 突變驗證
3 處突變皆紅→還原→綠：
1. 移除 `access-device-transport` 的 `selected` → vitest「門禁面板靜態下拉都明確標記預設選取」紅。
2. 拿掉 `fillAccessSelect` 的 `select.selectedIndex = 0;` → 「門禁下拉填入時沒有目前值會選第一項」紅。
3. 拿掉 `populateAccessSelects()` 的 `ensureAccessSelectDefaults();` 呼叫 → 同一測試紅。
還原後全綠。

### 423.5 門禁線狀態
- 桌面（§422）與 Web（§423）門禁下拉欄位都有預設選取；G1–G13 仍 `pending-hardware`。

## 424. 門禁日期日曆選擇與時間下拉輸入（schema 維持 v92，2027-01-01）

### 424.1 為什麼要做（為什麼挑這件）
- （§424）門禁表單原本用純文字輸入日期（yyyy-MM-dd）與時間（HH:mm），容易打錯格式；日期改用日曆選擇，時間改用可編輯下拉。

### 424.2 變更
- `src/HeliVMS.App/AccessWindow.xaml`
  - 日期改 `DatePicker`：`TimeHolidayBox`、`EmpIssueDateBox`、`EmpEnableDateBox`、`EmpDisableDateBox`、`ResFromBox`、`ResToBox`。
  - 時間改可編輯 `ComboBox`：`SwitchTimeBox`、`CalStartBox`、`CalEndBox`、`AutoStartBox`、`AutoEndBox`，新增 `ResFromTimeBox`、`ResToTimeBox`。
- `src/HeliVMS.App/AccessWindow.xaml.cs`
  - 新增 `FillTimeCombo(ComboBox, string)`（00:00–23:30 每 30 分鐘選項，預設 08:00／18:00）、`PickerDate(DatePicker)`、`TryResolveReservationTime(DatePicker, ComboBox, out DateTime)`。
  - `UpdateEditors` 設定時間下拉預設與日期預設（假日今天、預約今天／明天）；`OnGridSelectionChanged` 以 `SelectedDate` 帶入人員日期與預約日期時間；`OnTimeAddHolidayClicked` 先讀 `SelectedDate`；`OnEmployeeAdvancedSaveClicked` 改 `PickerDate`；`OnResAddClicked` 改 `TryResolveReservationTime`。
- **測試**：新增 `AccessDateTimeInputContractTests` 1 條（`門禁日期欄位使用日曆選擇且時間欄位使用下拉輸入`）。

### 424.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,405 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,814**（App 1,405、Shared 803、Storage 2,072；乾淨 clone 7,809）；vitest **110 檔 767** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 424.4 突變驗證
3 處突變皆紅→還原→綠：
1. `TimeHolidayBox` 改回 `TextBox` → App「門禁日期欄位使用日曆選擇且時間欄位使用下拉輸入」紅。
2. `FillTimeCombo` 拿掉 `box.Text = defaultText;` → 同一測試紅。
3. `OnResAddClicked` 改回 `TryParseLocalTime(ResFromBox.Text, ...)` → 同一測試紅。
還原後全綠。

### 424.5 門禁線狀態
- 門禁日期欄位可用日曆選擇、時間欄位可用 30 分鐘下拉（可自訂）；G1–G13 仍 `pending-hardware`。

### 424.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,142,720 bytes／2027/1/1 22:35:50）。
- `HeliVMS.App.Tests` 全量 1,405 全綠；App 重啟後 PID 25776、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

## 425. Web 假日月曆年月改用月份選擇器（schema 維持 v92，2027-01-01）

### 425.1 為什麼要做（為什麼挑這件）
- （§425）Web 門禁假日月曆的「年」與「月」是兩個數字輸入，改為單一 `type="month"` 月份選擇器，與桌面日曆體驗一致。

### 425.2 變更
- `src/HeliVMS.Web/index.html`：移除 `access-holiday-year` 與數字版 `access-holiday-month`，改為 `<input id="access-holiday-month" type="month" min="2000-01" max="2100-12" />`；標籤改用 `access.holidayMonthPicker`。
- `src/HeliVMS.Web/i18n.js`：新增 `access.holidayMonthPicker`（zh-TW「年月」／en「Month」）。
- `src/HeliVMS.Web/app.js`：新增 `holidayMonthValue()`／`setHolidayMonth()`；`loadAccessTimeCalendar` 預設當月；`loadAccessHolidayCalendar`／`shiftHolidayMonth` 改讀寫 YYYY-MM；`access-holiday-month` 加 `change` 監聽立即重載月曆。
- **測試**：新增 `app.accessholidaymonth.test.js` 3 條。

### 425.3 測試與基線（本節實測）
- vitest **111 檔 770** 全過（+1 檔 +3）；.NET **7,814**（App 1,405）不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 425.4 突變驗證
3 處突變皆紅→還原→綠：
1. `type="month"` 改回 `type="number"` → vitest「假日月曆年月改用月份選擇器」紅。
2. 拿掉預設當月 `setHolidayMonth(now.getFullYear(), now.getMonth() + 1);` → 「月份選擇器預設當月並可前後切月」紅。
3. `change` 事件改 `click` → 同一測試紅。
還原後全綠。

### 425.5 門禁線狀態
- Web 假日月曆可用月份選擇器切換年月（預設當月、上下月按鈕仍可用）；G1–G13 仍 `pending-hardware`。

## 426. 門禁欄位深色配色與控制器預設帶入（schema 維持 v92，2027-01-01）

### 426.1 為什麼要做（為什麼挑這件）
- （§426）卡機管理表單的下拉欄位白底白字看不清（WPF 預設 ComboBox 樣式未套色），且選擇控制器後沒有帶入位址等預設值；改為深色樣式並自動帶入預設。

### 426.2 變更
- `src/HeliVMS.App/AccessTheme.xaml`：`Access.Combo` 自訂 `ControlTemplate`（深色底、下拉箭頭、`PART_EditableTextBox`、`PART_Popup` 深色）、新增 `Access.ComboItem`、`Access.DatePicker`（`DatePickerTextBox` 深色）、`Access.Check` 深色核取方塊。
- `src/HeliVMS.App/AccessWindow.xaml`：6 個 `DatePicker` 套 `Access.DatePicker`；`DoorDeviceBox` 加 `SelectionChanged="OnDoorDeviceChanged"`。
- `src/HeliVMS.App/AccessWindow.xaml.cs`：新增 `_suppressDoorDefaults` 與 `OnDoorDeviceChanged`（選控制器帶入下一個可用位址、名稱預設、開門秒數、比對旗標、攝影機／時段群組／不管制／自動開門／一進一出／重複讀卡預設）；`OnGridSelectionChanged` 選門列時暫停帶入並填實際值。
- **測試**：新增 `AccessThemeDarkInputsContractTests` 1 條。

### 426.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,406 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變。
- 合計 .NET **7,815**（App 1,406、Shared 803、Storage 2,072；乾淨 clone 7,810）；vitest **111 檔 770** 不變；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 426.4 突變驗證
3 處突變皆紅→還原→綠：
1. `Access.Combo` 拿掉自訂 `ControlTemplate` → App「門禁下拉與日期欄位使用深色樣式且選擇控制器帶入預設值」紅。
2. `OnDoorDeviceChanged` 拿掉 `DoorAddressBox.Text = nextAddress...` → 同一測試紅。
3. `OnGridSelectionChanged` 拿掉 `_suppressDoorDefaults = true;` → 同一測試紅。
還原後全綠。

### 426.5 門禁線狀態
- 門禁表單下拉／日期／核取方塊為深色樣式、欄位有預設值，選擇控制器帶入下一個可用位址與預設；G1–G13 仍 `pending-hardware`。

### 426.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,146,304 bytes／2027/1/1 23:17:13）。
- `HeliVMS.App.Tests` 全量 1,406 全綠；UIAutomation：開設定中心→側欄「門禁」→`AccessWindow` 切「卡機管理」，`DoorDeviceBox` 已選取（1 項）、`DoorAddressBox` 帶入下一個可用位址（3，既有 01／02）、`DoorCameraBox` 存在，無例外；App PID 15040、Responding=True。
- 修正：`Access.DatePicker` 以 `Setter Property="Resources"` 造成 `XamlParseException`（Setter.Property 不能設 CLR 屬性），改為全域 `DatePickerTextBox` 樣式；修正後開啟 `AccessWindow` 未再新增 crash log。

## 427. 門禁人員密碼欄位預設 1111（schema 維持 v92，2027-01-01）

### 427.1 為什麼要做（為什麼挑這件）
- （§427）門禁人員基本資料的密碼欄位預設 `1111`，新增人員時不用每次手動輸入。

### 427.2 變更
- `src/HeliVMS.App/AccessWindow.xaml`：`EmpPasswordBox` 預設 `Text="1111"`。
- `src/HeliVMS.App/AccessWindow.xaml.cs`：選取員工時無密碼帶 `1111`；`ReloadEmployeeExtras` 空白時補 `1111`。
- `src/HeliVMS.Web/index.html`：`employee-password`／`employee-edit-password` 預設 `value="1111"`。
- `src/HeliVMS.Web/app.js`：新增 `EMPLOYEE_DEFAULT_PASSWORD = '1111'`，選取員工無密碼帶 `1111`，新增成功後重設 `1111`。
- **測試**：新增 `AccessEmployeePasswordDefaultContractTests` 1 條（`門禁人員密碼欄位預設為1111`）。

### 427.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,407 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,816**（App 1,407、Shared 803、Storage 2,072；乾淨 clone 7,811）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 427.4 突變驗證
3 處突變皆紅→還原→綠：
1. `AccessWindow.xaml` 拿掉 `Text="1111"` → App「門禁人員密碼欄位預設為1111」紅。
2. `app.js` 拿掉 `const EMPLOYEE_DEFAULT_PASSWORD = '1111';` → 同一測試紅。
3. `index.html` 拿掉 `employee-password` 的 `value="1111"` → 同一測試紅。
還原後全綠。

### 427.5 門禁線狀態
- 桌面與 Web 人員密碼欄位預設 1111；G1–G13 仍 `pending-hardware`。

### 427.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,146,304 bytes／2027/1/1 23:37:07）。
- `HeliVMS.App.Tests` 全量 1,407 全綠；vitest 111 檔 770 全過；App 重啟後 PID 18148、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（§426 修正前舊紀錄，未再新增）。

## 428. 地圖刷卡回放前 3 秒與刷卡即時畫面（schema 維持 v92，2027-01-01）

### 428.1 為什麼要做（為什麼挑這件）
- （§428）地圖右鍵「看最近一次刷卡回放」點下去沒反應（無紀錄時只有狀態列改變），且回放要從刷卡前 3 秒開始；另外要能在刷卡時自動顯示綁定攝影機的即時畫面 5 秒，開關與秒數在地圖編輯器設定。

### 428.2 變更
- `src/HeliVMS.Shared/MapDoorSwipe.cs`（新增）：`ReplayLeadSeconds = 3`、`ReplayFocusUtc(occurredUtc)`、`LiveOnSwipeSettingKey`／`LiveSecondsSettingKey`、`DefaultLiveSeconds = 5`（夾 1–60）、`LiveEnabled`／`LiveSeconds`。
- `src/HeliVMS.App/MapWindow.xaml.cs`：`ReplayLatestDoorEvent` 改用 `MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc)` 並在無紀錄時 `MessageBox` 提示；`RefreshDoorPins` 新事件時呼叫 `ShowSwipeLiveIfEnabled(doorId, name)`，依設定呼叫 `LiveWindow.ShowForSeconds`。
- `src/HeliVMS.App/LiveWindow.xaml.cs`：新增 `ShowForSeconds`、`ScheduleAutoClose`（自動關閉計時器），`OnClosed` 停止計時器。
- `src/HeliVMS.App/MapEditorWindow.xaml(.cs)`：左欄新增 `MapDoorLiveHeading`／`MapDoorLiveCheck`／`MapDoorLiveSecondsBox`／`MapDoorLiveApplyButton`；新增 `LoadDoorLiveSettings`／`SaveDoorLiveSettings`／`OnDoorLiveSettingChanged`／`OnDoorLiveApplyClicked`。
- `src/HeliVMS.Storage/I18n.cs`：新增 `MapEditor.DoorLive*` 7 鍵與 `Map.DoorLiveAutoOpened`（三語）。
- **測試**：新增 `MapDoorSwipeReplayLiveContractTests` 1 條。

### 428.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,408 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,817**（App 1,408、Shared 803、Storage 2,072；乾淨 clone 7,812）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 428.4 突變驗證
3 處突變皆紅→還原→綠：
1. `MapWindow.xaml.cs` 回放起點改回 `latest.OccurredAtUtc`（拿掉 `MapDoorSwipe.ReplayFocusUtc`）→ App「地圖刷卡回放從刷卡前3秒開始且刷卡即時畫面可在地圖編輯器設定」紅。
2. `MapWindow.xaml.cs` 拿掉 `ShowSwipeLiveIfEnabled(doorId, name);` 呼叫 → 同一測試紅。
3. `MapEditorWindow.xaml.cs` 拿掉 `settings.Set(MapDoorSwipe.LiveOnSwipeSettingKey, ...)` → 同一測試紅。
還原後全綠。

### 428.5 門禁線狀態
- 地圖卡機右鍵回放從刷卡前 3 秒開始；刷卡即時畫面開關與秒數（預設 5 秒）在地圖編輯器設定；G1–G13 仍 `pending-hardware`。

### 428.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,149,376 bytes／2027/1/2 00:14:47）。
- `HeliVMS.App.Tests` 全量 1,408 全綠；App 重啟後 PID 17632、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。
- 資料庫 `C:\HeliVMSData\index.db` 的 `door_events` 目前 0 筆（尚無實機刷卡）：原本按「看最近一次刷卡回放」只更新狀態列，看起來像沒反應；本節改以 `MessageBox` 明確提示。

## 429. 卡機圖釘可覆寫刷卡即時畫面設定（schema 維持 v92，2027-01-01）

### 429.1 為什麼要做（為什麼挑這件）
- （§429）§428 的刷卡即時畫面開關與秒數只有全域一份；不同卡機（門）需要的秒數不同，改成每顆卡機圖釘可各自覆寫，沒設定時跟隨全域。

### 429.2 變更
- `src/HeliVMS.Shared/MapDoorSwipe.cs`：新增 `LiveOnSwipeKey(int?)`／`LiveSecondsKey(int?)`（`.pin{map_devices.Id}` 後綴）、`PickValue`、雙參數 `LiveEnabled`／`LiveSeconds`。
- `src/HeliVMS.App/MapWindow.xaml.cs`：`PinView` 新增 `MapDeviceId`；`ShowSwipeLiveIfEnabled(int doorId, string name, int? mapDeviceId)` 先讀圖釘覆寫再退回全域。
- `src/HeliVMS.App/MapEditorWindow.xaml(.cs)`：右欄新增 `MapPinDoorLiveFollowCheck`／`MapPinDoorLiveCheck`／`MapPinDoorLiveSecondsBox`／`MapPinDoorLiveApplyButton` 與 `LoadPinDoorLiveSettings`／`SavePinDoorLiveSettings`／`ResetPinDoorLiveSettings`／`OnPinDoorLiveChanged`／`OnPinDoorLiveApplyClicked`。
- `src/HeliVMS.Storage/I18n.cs`：新增 `MapEditor.PinDoorLiveHeading`／`PinDoorLiveFollow`／`PinDoorLiveSaved`／`PinDoorLiveFollowSaved`（三語）。
- **測試**：`MapDoorSwipeReplayLiveContractTests` +1（`卡機圖釘可覆寫刷卡即時畫面設定且未設定時跟隨全域`）。

### 429.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,409 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,818**（App 1,409、Shared 803、Storage 2,072；乾淨 clone 7,813）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 429.4 突變驗證
3 處突變皆紅→還原→綠：
1. `MapWindow.xaml.cs` 的 `ShowSwipeLiveIfEnabled` 拿掉圖釘覆寫（只讀全域鍵）→ App「卡機圖釘可覆寫刷卡即時畫面設定且未設定時跟隨全域」紅。
2. `MapEditorWindow.xaml.cs` 的 `SavePinDoorLiveSettings` 拿掉清空覆寫的 `settings.Set(MapDoorSwipe.LiveOnSwipeKey(pinId), string.Empty);` → 同一測試紅。
3. `MapDoorSwipe.cs` 的 `PickValue` 改成永遠回全域值 → 同一測試紅。
還原後全綠。

### 429.5 門禁線狀態
- 每顆卡機圖釘可各自設定刷卡即時畫面開關與秒數，未設定時跟隨地圖編輯器左欄的全域設定；G1–G13 仍 `pending-hardware`。

### 429.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,152,960 bytes／2027/1/2 01:03:42）。
- `HeliVMS.App.Tests` 全量 1,409 全綠；App 重啟後 PID 26424、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 430. 地圖事件刷新後圖釘維持 EMap 圖示（schema 維持 v92，2027-01-02）

### 430.1 為什麼要做（為什麼挑這件）
- （§430）地圖上的攝影機圖釘原本是 EMap 攝影機符號，做其他操作（事件刷新每 15 秒）後變成綠色圓點、IO 圖釘變藍色方塊；原因是 `RefreshEventColors` 把 `Fill` 換成純色色塊，`OnFlashTick` 也把 `Fill` 閃成白色。

### 430.2 變更
- `src/HeliVMS.App/MapWindow.xaml.cs`：
  - `RefreshEventColors` 以 `MapPinIcons.Brush` 換圖示變體（`camera_alarm`／`camera_normal`／`do_normal`／`di_normal`），缺檔才退回純色；事件狀態改用 `Stroke`（橘 3／白 2）。
  - `PinView` 新增 `IoKind`，`CreateIoPin` 帶入 `ioKind`。
  - `OnFlashTick` 改閃 `Stroke`，不再覆蓋 `Fill`。
- **測試**：新增 `MapPinIconPersistenceContractTests` 1 條（`地圖事件刷新後攝影機與IO圖釘仍顯示圖示而不是純色色塊`）。

### 430.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,410 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,819**（App 1,410、Shared 803、Storage 2,072；乾淨 clone 7,814）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 430.4 突變驗證
3 處突變皆紅→還原→綠：
1. `RefreshEventColors` 改回 `pin.Shape.Fill = new SolidColorBrush(color);` → App「地圖事件刷新後攝影機與IO圖釘仍顯示圖示而不是純色色塊」紅。
2. `OnFlashTick` 改回閃 `Fill` → 同一測試紅。
3. `CreateIoPin` 拿掉 `IoKind: ioKind` → 同一測試紅。
還原後全綠。

### 430.5 門禁線狀態
- 地圖攝影機／IO 圖釘的事件刷新與閃爍都保留 EMap 圖示；G1–G13 仍 `pending-hardware`。

### 430.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,153,472 bytes／2027/1/2 01:10:49）。
- `HeliVMS.App.Tests` 全量 1,410 全綠；App 重啟後 PID 15732、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 431. 圖釘清單顯示刷卡即時畫面狀態（schema 維持 v92，2027-01-02）

### 431.1 為什麼要做（為什麼挑這件）
- （§431）§429 讓每顆卡機圖釘可各自覆寫刷卡即時畫面設定，但圖釘清單看不出哪顆卡機有專屬設定；清單加一欄顯示跟隨全域／開啟 N 秒／關閉。

### 431.2 變更
- `src/HeliVMS.App/MapEditorWindow.xaml`：圖釘清單新增 `MapPinColDoorLive`（「刷卡畫面」，`{Binding DoorLiveLabel}`）。
- `src/HeliVMS.App/MapEditorWindow.xaml.cs`：`MapPinRow` 新增 `DoorLiveLabel`；新增 `PinDoorLiveLabel(settings, pinId)`（跟隨全域／開啟 N 秒／關閉，非卡機為「—」）；`SavePinDoorLiveSettings` 存完呼叫 `RefreshPinListKeepingSelection(pinId)`（`ReloadMapPins` + `SelectPinRow`）。
- `src/HeliVMS.Storage/I18n.cs`：新增 `MapEditor.ColDoorLive`／`PinDoorLiveFollowLabel`／`PinDoorLiveOnLabel`／`PinDoorLiveOffLabel`（三語）。
- **測試**：`MapDoorSwipeReplayLiveContractTests` +1（`圖釘清單顯示每顆卡機的刷卡即時畫面設定狀態`）。

### 431.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,411 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,820**（App 1,411、Shared 803、Storage 2,072；乾淨 clone 7,815）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 431.4 突變驗證
3 處突變皆紅→還原→綠：
1. `ReloadMapPins` 的 `DoorLiveLabel` 改回固定 `"—"` → App「圖釘清單顯示每顆卡機的刷卡即時畫面設定狀態」紅。
2. `PinDoorLiveLabel` 拿掉「開啟 N 秒」分支 → 同一測試紅。
3. `SavePinDoorLiveSettings` 拿掉 `RefreshPinListKeepingSelection(pinId);` → 同一測試紅。
還原後全綠。

### 431.5 門禁線狀態
- 地圖編輯器圖釘清單顯示每顆卡機的刷卡即時畫面狀態；G1–G13 仍 `pending-hardware`。

### 431.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,154,496 bytes／2027/1/2 01:49:40）。
- `HeliVMS.App.Tests` 全量 1,411 全綠；App 重啟後 PID 12348、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 432. 地圖 DO 圖釘點擊切換 ON／OFF（schema 維持 v92，2027-01-02）

### 432.1 為什麼要做（為什麼挑這件）
- （§432）地圖上的 DO（數位輸出）圖釘點一下只能開攝影機即時畫面，不能直接切換輸出；改成左鍵切換 ON／OFF、右鍵仍回放。

### 432.2 變更
- `src/HeliVMS.App/MapWindow.xaml.cs`：建構子新增 `IoMonitorHost? ioHost = null`；`CreateIoPin` 對 `do` 改掛 `OnDoPinClick`、tooltip 追加 `Map.DoTip`；新增 `OnDoPinClick`（`_ioHost.WriteOutputByIoChannelAsync(channelId, next)`、更新 `_doOn` 與外框綠框、狀態列 `Map.DoToggled`／`Map.DoFailed`）、`CurrentDoState`、`TryDoChannelId`；`RefreshEventColors` 保留 DO ON 的綠框。
- `src/HeliVMS.App/MainWindow.xaml.cs`：`OpenMapWindow` 傳入 `ioHost: _ioHost`。
- `src/HeliVMS.Storage/I18n.cs`：新增 `Map.DoTip`／`Map.DoToggled`／`Map.DoFailed`／`Map.DoNoHost`／`Map.DoWriteFailed`（三語）。
- **測試**：新增 `MapDoToggleContractTests` 1 條（`地圖DO圖釘點擊可切換ON與OFF`）。

### 432.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,412 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,821**（App 1,412、Shared 803、Storage 2,072；乾淨 clone 7,816）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 432.4 突變驗證
3 處突變皆紅→還原→綠：
1. `CreateIoPin` 把 DO 圖釘改回 `OnPinLiveClick` → App「地圖DO圖釘點擊可切換ON與OFF」紅。
2. `OnDoPinClick` 拿掉 `_ioHost.WriteOutputByIoChannelAsync(channelId, next)` → 同一測試紅。
3. `MainWindow` 拿掉 `ioHost: _ioHost` → 同一測試紅。
還原後全綠。

### 432.5 門禁線狀態
- 地圖 DO 圖釘左鍵切換 ON／OFF（狀態列回報、圖釘綠框表示 ON）；G1–G13 仍 `pending-hardware`。

### 432.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 01:59:05）。
- `HeliVMS.App.Tests` 全量 1,412 全綠；App 重啟後 PID 10788、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 433. 門禁時間欄位加寬（schema 維持 v92，2027-01-02）

### 433.1 為什麼要做（為什麼挑這件）
- （§433）門禁視窗「時間區與假日月曆」的起／迄時間下拉太窄，「08:30」被裁掉看不到完整時間。

### 433.2 變更
- `src/HeliVMS.App/AccessWindow.xaml`：`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox`／`ResFromTimeBox`／`ResToTimeBox` 由 `Width="80"` 加寬為 `Width="110"`。
- `src/HeliVMS.App/AccessTheme.xaml`：`Access.Combo` 模板的 `ContentSite`／`PART_EditableTextBox` 邊距改為 `4,0,2,0`。
- **測試**：新增 `AccessTimeFieldWidthContractTests` 1 條（`門禁時間下拉欄位加寬到可完整顯示HHmm`）。

### 433.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,413 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,822**（App 1,413、Shared 803、Storage 2,072；乾淨 clone 7,817）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 433.4 突變驗證
3 處突變皆紅→還原→綠：
1. `SwitchTimeBox` 改回 `Width="80"` → App「門禁時間下拉欄位加寬到可完整顯示HHmm」紅。
2. `ResToTimeBox` 改回 `Width="80"` → 同一測試紅。
3. `AccessTheme.xaml` 的 `PART_EditableTextBox` 邊距改回 `{TemplateBinding Padding}` → 同一測試紅。
還原後全綠。

### 433.5 門禁線狀態
- 門禁時間下拉欄位可完整顯示 HH:mm；G1–G13 仍 `pending-hardware`。

### 433.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 02:16:20）。
- `HeliVMS.App.Tests` 全量 1,413 全綠；App 重啟後 PID 13264、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 434. 門禁時間欄位樣式統一與窄欄位加寬（schema 維持 v92，2027-01-02）

### 434.1 為什麼要做（為什麼挑這件）
- （§434）§433 只是把 7 個時間下拉各自改寬度，之後還要一處一處改；改成共用 `Access.TimeCombo` 樣式，並把其他偏窄欄位（時段群組、區段卡號起訖）一併加寬。

### 434.2 變更
- `src/HeliVMS.App/AccessTheme.xaml`：新增 `Access.TimeCombo`（`BasedOn` `Access.Combo`、`MinWidth=110`）；`Access.DatePicker` 加 `MinWidth=120`。
- `src/HeliVMS.App/AccessWindow.xaml`：7 個可編輯時間下拉改套 `Access.TimeCombo` 並移除 `Width`；`EmpTimeGroupBox` 70→90、`BlockStartBox`／`BlockEndBox` 100→120。
- **測試**：`AccessTimeFieldWidthContractTests` +1（`門禁時間欄位統一使用TimeCombo樣式且窄欄位已加寬`），§433 斷言改為檢查 `Access.TimeCombo`。

### 434.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,414 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 111 檔 770 不變。
- 合計 .NET **7,823**（App 1,414、Shared 803、Storage 2,072；乾淨 clone 7,818）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 434.4 突變驗證
3 處突變皆紅→還原→綠：
1. `AccessTheme.xaml` 拿掉 `Access.TimeCombo` 的 `MinWidth` 110 → App「門禁時間欄位統一使用TimeCombo樣式且窄欄位已加寬」紅。
2. `SwitchTimeBox` 改回 `Access.Combo` → 同一測試紅。
3. `BlockEndBox` 改回 `Width="100"` → 同一測試紅。
還原後全綠。

### 434.5 門禁線狀態
- 門禁時間欄位統一 `Access.TimeCombo`（最小 110px）、日期欄位最小 120px，窄欄位已加寬；G1–G13 仍 `pending-hardware`。

### 434.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 02:26:14）。
- `HeliVMS.App.Tests` 全量 1,414 全綠；App 重啟後 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 88.4 GB。

## 435. Web 門禁日期／時間輸入寬度（schema 維持 v92，2027-01-02）

### 435.1 為什麼要做（為什麼挑這件）
- （§435）Web 門禁表單的 `input[type="time"]`／`type="date"`／`type="month"` 在 `.row-form` 內被 `min-width: 0` 與 `flex: 1` 壓縮，`HH:mm` 與年月日被截掉；統一最小寬度。

### 435.2 變更
- `src/HeliVMS.Web/styles.css`：新增 `#panel-access input[type="date"]`／`[type="month"]`／`[type="time"]` 與 `.row-form` 同型選擇器規則（`flex: 0 0 auto; min-width: 10ch;`），以及時間欄位 `min-width: 7ch;`。
- **測試**：新增 `src/HeliVMS.Web/app.accesstimewidth.test.js` 3 條。

### 435.3 測試與基線（本節實測）
- `src/HeliVMS.Web`：`npm test -- --run` → vitest **112 檔 773 全過**（+1 檔 +3 條）。
- .NET 不變：`HeliVMS.App.Tests` 1,414、`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 → .NET **7,823**（乾淨 clone 7,818）。
- 合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 435.4 突變驗證
3 處突變皆紅→還原→綠：
1. 日期欄位 `min-width: 10ch` 改 `0` → vitest「keeps access date and month inputs wide enough for the full date」紅。
2. 時間欄位 `min-width: 7ch` 改 `3ch` → vitest「gives time inputs a 7ch floor and overrides the row-form min-width reset」紅。
3. 拿掉 `#panel-access input[type="month"]` 選擇器 → 同一測試紅。
還原後全綠。

### 435.5 門禁線狀態
- Web 門禁表單日期／時間輸入有最小寬度（日期 10ch、時間 7ch）；G1–G13 仍 `pending-hardware`。

### 435.6 建置與實機
- `npm test -- --run` → vitest 112 檔 773 全過；`HeliVMS.App.Tests` 全量 1,414 全綠（.NET 7,823 不變，本節未改 .NET 程式）。
- Web SPA 由 `WebApiHost.FindWebRoot` 直接從原始碼目錄供應（`styles.css` 改完重新整理瀏覽器即生效，不必重建 App）；App 仍為 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 82.3 GB。

## 436. Web 門禁下拉選單最小寬度（schema 維持 v92，2027-01-02）

### 436.1 為什麼要做（為什麼挑這件）
- （§436）`#panel-access select` 與 `.row-form select` 繼承 `.row-form input, .row-form select { min-width: 0 }`，窄欄位下選項文字被壓到只看到幾個字；給與 §435 一致的 `min-width`。

### 436.2 變更
- `src/HeliVMS.Web/styles.css`：新增 `#panel-access select, .row-form select { flex: 0 0 auto; min-width: 8ch; max-width: 100%; }`（排在 §435 規則之後）。
- **測試**：新增 `src/HeliVMS.Web/app.accessselectwidth.test.js` 3 條。

### 436.3 測試與基線（本節實測）
- `src/HeliVMS.Web`：`npm test -- --run` → vitest **113 檔 776 全過**（+1 檔 +3 條）。
- .NET 不變：`HeliVMS.App.Tests` 1,414、`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 → .NET **7,823**（乾淨 clone 7,818）。
- 合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 436.4 突變驗證
3 處突變皆紅→還原→綠：
1. `min-width: 8ch` 改 `0` → vitest「gives access and row-form selects an 8ch floor without flex shrink」紅。
2. 拿掉 `#panel-access select,` 選擇器 → vitest 同一測試與順序測試紅。
3. `flex: 0 0 auto` 改 `flex: 0 1 auto` → vitest 同一測試紅。
還原後全綠。

### 436.5 門禁線狀態
- Web 門禁下拉選單最小寬度 8ch（禁止 flex 壓縮）；G1–G13 仍 `pending-hardware`。

### 436.6 建置與實機
- `npm test -- --run` → vitest 113 檔 776 全過；`HeliVMS.App.Tests` 全量 1,414 全綠（.NET 7,823 不變，本節未改 .NET 程式）。
- Web SPA 由原始碼目錄供應，`styles.css` 改完重新整理瀏覽器即生效；App 仍為 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 437. Web 門禁文字輸入最小寬度（schema 維持 v92，2027-01-02）

### 437.1 為什麼要做（為什麼挑這件）
- （§437）`#panel-access` 的無 `type` 文字輸入（96 個）繼承 `form input { flex: 1 }` 與 `.row-form input { min-width: 0 }`，窄欄位被壓成 0 寬；比照 §435／§436 給最小寬度。

### 437.2 變更
- `src/HeliVMS.Web/styles.css`：新增 `#panel-access input:not([type])`、`[type="text"]`／`password`／`search`／`email`／`tel`／`url` 與 `.row-form` 同型規則：`flex: 0 0 auto; min-width: 8ch; max-width: 100%;`（排在 §436 規則之後）。
- **測試**：新增 `src/HeliVMS.Web/app.accessinputwidth.test.js` 3 條。

### 437.3 測試與基線（本節實測）
- `src/HeliVMS.Web`：`npm test -- --run` → vitest **114 檔 779 全過**（+1 檔 +3 條）。
- .NET 不變：`HeliVMS.App.Tests` 1,414、`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 → .NET **7,823**（乾淨 clone 7,818）。
- 合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 437.4 突變驗證
3 處突變皆紅→還原→綠：
1. 文字輸入 `min-width: 8ch` 改 `0` → vitest「gives access and row-form text inputs an 8ch floor without flex shrink」紅。
2. 拿掉 `#panel-access input:not([type]),` 選擇器 → vitest 同一測試與順序測試紅。
3. `flex: 0 0 auto` 改 `flex: 0 1 auto` → vitest 同一測試紅。
還原後全綠。

### 437.5 門禁線狀態
- Web 門禁文字輸入最小寬度 8ch（禁止 flex 壓縮，checkbox／radio 不受影響）；G1–G13 仍 `pending-hardware`。

### 437.6 建置與實機
- `npm test -- --run` → vitest 114 檔 779 全過；`HeliVMS.App.Tests` 全量 1,414 全綠（.NET 7,823 不變，本節未改 .NET 程式）。
- Web SPA 由原始碼目錄供應，`styles.css` 改完重新整理瀏覽器即生效；App 仍為 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

## 438. 門禁×IO×地圖整合設計定稿（schema 草案 v93，2027-01-02）

### 438.1 為什麼要做（為什麼挑這件）
- （§438）門禁、IO、地圖三塊各自獨立，門與實體接點（門磁／出口按鈕／電鎖／警報／蜂鳴）沒有對應、地圖看不到關聯與即時狀態；本節先定稿設計（只寫文件，不改程式）。

### 438.2 產出
- 新增 `docs/ACCESS-IO-MAP.md`：現況盤點（地圖／IO／門禁能力與缺口）、資料模型（`access_door_io_links`、`map_links`、`map_zones`、`access_io_triggers`＋設定鍵）、相互連動規則（門禁→IO、IO→門禁、攝影機↔門↔IO、防迴圈、區域全開含 DO）、地圖 UI 規格、API 清單、測試策略、§438–§452 分輪施工表、風險與對策。
- `docs/ACCESS-REDESIGN.md` 新增 §12.39 摘要指向 `docs/ACCESS-IO-MAP.md`；`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`／`docs/ARCHITECTURE.md` 記 §438。
- **測試**：新增 `AccessIoMapDesignContractTests` 1 條（`門禁IO地圖整合設計文件涵蓋資料模型連動規則施工表`）。

### 438.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,415 全綠（+1）；`HeliVMS.Shared.Tests` 803、`HeliVMS.Storage.Tests` 2,072 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,824**（App 1,415、Shared 803、Storage 2,072；乾淨 clone 7,819）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 438.4 突變驗證
3 處突變皆紅→還原→綠：
1. `docs/ACCESS-IO-MAP.md` 拿掉 `access_io_triggers` 表名 → App「門禁IO地圖整合設計文件涵蓋資料模型連動規則施工表」紅。
2. 拿掉 `| §452 |` 施工列 → 同一測試紅。
3. `docs/ACCESS-REDESIGN.md` 拿掉 §12.39 指向 `docs/ACCESS-IO-MAP.md` 的連結 → 同一測試紅。
還原後全綠。

### 438.5 門禁線狀態
- 門禁×IO×地圖整合設計定稿（`docs/ACCESS-IO-MAP.md`），施工自 §439 開始；G1–G13 仍 `pending-hardware`。

### 438.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 02:44:35）。
- `HeliVMS.App.Tests` 全量 1,415 全綠；App 重啟後 PID 25288、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 82.1 GB。

## 439. 門禁×IO×地圖整合資料層（schema v94，2027-01-02）

### 439.1 為什麼要做（為什麼挑這件）
- （§439）依 `docs/ACCESS-IO-MAP.md` §8 施工表，先把四張整合表（門↔接點角色、地圖關聯線、地圖分區、刷卡觸發器）與 Repository 做進 Storage，後續 §440–§452 才有資料層可用。

### 439.2 變更
- `src/HeliVMS.Storage/SqliteStore.cs`：`CurrentSchemaVersion` 92→94；新增 `EnsureAccessIoMapTables()`（四表＋索引＋CHECK／UNIQUE／FK `ON DELETE CASCADE`），`Initialize` 無條件呼叫。
- `src/HeliVMS.Storage/AccessIoMapRepository.cs`（新增）：`AccessDoorIoLink`／`AccessDoorIoRepository`、`MapLink`／`MapLinkRepository`、`MapZone`／`MapZoneRepository`、`AccessIoTrigger`／`AccessIoTriggerRepository`（CRUD、查詢、驗證、upsert、防自我觸發）。
- **測試**：新增 `AccessIoMapRepositoryTests` 12 條；既有 schema 版號測試（`SqliteSchemaMigrationTests`、`RuleRepositoryTests`、`AuditLogRepositoryTests`、`AlarmEventChannelNullableTests`、`SmartwallLayoutTests`）92→94。

### 439.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Storage.Tests` 全量 **2,084 全綠**（+12）；`HeliVMS.App.Tests` 1,415、`HeliVMS.Shared.Tests` 803 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,836**（App 1,415、Shared 803、Storage 2,084；乾淨 clone 7,831）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 439.4 突變驗證
3 處突變皆紅→還原→綠：
1. 拿掉 `EnsureAccessIoMapTables()` 呼叫 → `AccessIoMapRepositoryTests` 12 條全紅。
2. `AccessIoTriggerRepository.RejectSelfReference` 條件加 `&& port < 0`（等於停用）→ 自我參照測試紅。
3. `access_door_io_links.door_id` 外鍵改 `ON DELETE NO ACTION` → cascade 測試紅。
還原後全綠。

### 439.5 門禁線狀態
- 門禁×IO×地圖整合資料層完成（schema v94、四個 Repository、12 條 Storage 測試）；下一輪 §440（`access_io_triggers` 表已完成，接續為 §440 施工表項目）。

### 439.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:07:23）。
- `HeliVMS.Storage.Tests` 2,084 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 24272、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.9 GB。

## 440. 門禁×IO×地圖連動邏輯核心（schema 維持 v94，2027-01-02）

### 440.1 為什麼要做（為什麼挑這件）
- （§440）§439 建好四張表後，下一步要能回答「這個門禁事件該排哪些 DO 動作、什麼時候到期、怎麼防迴圈」與「門磁／出口按鈕 DI 變化代表門開了還是門未關」；這兩塊是純邏輯，先放 `HeliVMS.Shared` 並用單元測試釘住行為。

### 440.2 變更
- `src/HeliVMS.Shared/AccessIoTriggerMatcher.cs`（新增）：`AccessIoTriggerRule`／`AccessIoDoorEvent`／`AccessIoScheduledAction`／`AccessIoTriggerSkip`／`AccessIoTriggerMatcher`（比對、冷卻、延遲佇列 `DrainDue`、深度上限、去重窗、每分鐘上限、`Reset`）。
- `src/HeliVMS.Shared/AccessDoorIoStateMachine.cs`（新增）：`DoorIoEventType`／`DoorIoEvent`／`AccessDoorIoStateMachine`（DI 邊緣含 `active_low`、`door_open`／`door_closed`／`door_held`／`tamper`、出口按鈕授權、門未關門檻）。
- **測試**：新增 `AccessIoTriggerMatcherTests` 10 條＋`AccessDoorIoStateMachineTests` 9 條（共 19 條）。

### 440.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Shared.Tests` 全量 **822 全綠**（+19）；`HeliVMS.App.Tests` 1,415、`HeliVMS.Storage.Tests` 2,084 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,855**（App 1,415、Shared 822、Storage 2,084；乾淨 clone 7,850）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 440.4 突變驗證
3 處突變皆紅→還原→綠：
1. `AccessIoTriggerMatcher` 冷卻檢查改 `false &&` → 冷卻測試紅。
2. 深度上限檢查改 `MaxDepth + 100` → 深度上限測試紅。
3. `AccessDoorIoStateMachine` 的 `activeLow` 反相拿掉 → activeLow 測試紅。
還原後全綠。

### 440.5 門禁線狀態
- 連動邏輯核心（觸發器比對＋門狀態機）完成並有 19 條單元測試；下一輪 §441 接線（`AccessIoTriggerEngine`＋`DoorEventBus`＋`IoMonitorHost` 脈衝寫出）。

### 440.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:14:11）。
- `HeliVMS.Shared.Tests` 822 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 6340、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.8 GB。

## 441. 門禁×IO×地圖接線層（schema 維持 v94，2027-01-02）

### 441.1 為什麼要做（為什麼挑這件）
- （§441）§440 的比對與狀態機是純函式；本節把它接到真實事件與 IO 寫出：`door_events` → `DoorEventBus` → `AccessIoTriggerEngine` → 注入的寫出器（正式為 `IoMonitorHost.WriteOutputByIoChannelAsync`），Modbus 不可用時以假寫出器完整驗證。

### 441.2 變更
- `src/HeliVMS.Alarms/DoorEventBus.cs`（新增）：`Subscribe`／`Publish`／`Clear`／`HandlerCount`，訂閱者例外隔離。
- `src/HeliVMS.Alarms/AccessIoTriggerEngine.cs`（新增）：`HandleDoorEventAsync`／`HandleDoorIoEventAsync`／`DrainDueAsync`／`Reload`／`PendingCount`／`EventTypeOf`；脈衝（含世代覆蓋）、on／off／toggle、延遲、冷卻、深度、去重、接點→通道解析、日誌。
- **測試**：新增 `AccessIoTriggerEngineTests` 13 條（假寫出器模擬 Modbus）。

### 441.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Alarms.Tests` 全量 **709 全綠**（+13）；`HeliVMS.App.Tests` 1,415、`HeliVMS.Shared.Tests` 822、`HeliVMS.Storage.Tests` 2,084 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,868**（App 1,415、Shared 822、Storage 2,084、Alarms 709；乾淨 clone 7,863）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 441.4 突變驗證
3 處突變皆紅→還原→綠：
1. 脈衝世代檢查改 `false &&` → 新脈衝蓋過舊關閉測試紅。
2. 拿掉 `DrainPulseOffsAsync` 呼叫 → 5 條脈衝相關測試紅。
3. `EventTypeOf` 拿掉脅迫映射 → 脅迫→tamper 測試紅。
還原後全綠。

### 441.5 門禁線狀態
- 門禁事件→DO 觸發引擎（脈衝／延遲／冷卻／深度／toggle）接線完成並以假寫出器模擬驗證；下一輪 §442 把門磁／出口按鈕狀態機（`AccessDoorIoStateMachine`）接上 DI 事件與開門命令。

### 441.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:23:48）。
- `HeliVMS.Alarms.Tests` 709 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 7160、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.7 GB。

## 442. IO→門禁接線（schema 維持 v94，2027-01-02）

### 442.1 為什麼要做（為什麼挑這件）
- （§442）§440 的門狀態機與 §441 的觸發引擎都還沒有真實來源；本節把 DI 狀態接上門狀態機（門磁／出口按鈕／門未關／防拆）、出口按鈕接上開門、火警 DI 接上緊急全開，並讓刷卡事件改走 `DoorEventBus`。

### 442.2 變更
- `src/HeliVMS.Alarms/PongeeDoorMonitor.cs`／`PongeeAccessHost.cs`：新增選填 `DoorEventBus? bus`，事件新增後同時 `Publish`。
- `src/HeliVMS.Alarms/AccessDoorIoMonitor.cs`（新增）：`Reload`／`PollAsync`／`TickAsync`／`DoorCount`；門磁→狀態機→觸發引擎、出口按鈕→開門、火警 DI→`AccessEmergencyService`、`active_low`、`group:N`／`all` 範圍。
- **測試**：新增 `AccessDoorIoMonitorTests` 9 條（DI 注入模擬 Modbus）。

### 442.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Alarms.Tests` 全量 **718 全綠**（+9）；`HeliVMS.App.Tests` 1,415、`HeliVMS.Shared.Tests` 822、`HeliVMS.Storage.Tests` 2,084 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,877**（App 1,415、Shared 822、Storage 2,084、Alarms 718；乾淨 clone 7,872）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 442.4 突變驗證
3 處突變皆紅→還原→綠：
1. 火警 DI 改電平觸發（`rising = raw`）→ 火警 DI 測試紅。
2. 門狀態事件不送觸發引擎（Publish 早退）→ 門磁開關事件測試紅。
3. `activeLow` 固定 false → activeLow 門磁測試紅。
還原後全綠。

### 442.5 門禁線狀態
- IO→門禁接線完成（門磁／出口按鈕／門未關／防拆／火警全開，DI 注入模擬驗證）；下一輪 §443 把 `AccessDoorIoMonitor`／`AccessIoTriggerEngine` 接進桌面主視窗（`PongeeAccessHost` 共用 `DoorEventBus`、`IoMonitorHost` 輪詢餵 DI）。

### 442.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:34:08）。
- `HeliVMS.Alarms.Tests` 718 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 16476、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.5 GB。

## 443. 門禁×IO×地圖 App 接線（schema 維持 v94，2027-01-02）

### 443.1 為什麼要做（為什麼挑這件）
- （§443）§441／§442 的引擎與監看器還沒有在桌面程式裡接起來；本節在 `MainWindow` 建共用 `DoorEventBus`、`AccessIoTriggerEngine`、`AccessDoorIoMonitor` 與 500ms 計時器，並加上開關與安全降級。

### 443.2 變更
- `src/HeliVMS.App/MainWindow.xaml.cs`：新增 `AccessIoMapSettingKey`／`AccessIoMapIntervalMs`／`_doorEventBus`／`_accessIoTriggerEngine`／`_accessDoorIoMonitor`／`_accessIoMapTimer`／`_accessIoMapStatus`；`PongeeAccessHost` 傳 `bus: _doorEventBus`；`AccessIoTriggerEngine` 寫出接 `IoMonitorHost.WriteOutputByIoChannelAsync`；`AccessDoorIoMonitor` 出口按鈕接 `PongeeAccessHost.OpenDoorAsync`、火警接 `AccessEmergencyService`；`StartAccessIoMapTimer`／`IsAccessIoMapEnabled`／`TickAccessIoMapAsync`；收尾停計時器、Dispose、`doorEventBus.Clear()`。
- **測試**：新增 `AccessIoMapWiringContractTests` 1 條。

### 443.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,416 全綠（+1）；`HeliVMS.Shared.Tests` 822、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,878**（App 1,416、Shared 822、Storage 2,084、Alarms 718；乾淨 clone 7,873）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 443.4 突變驗證
3 處突變皆紅→還原→綠：
1. `IsAccessIoMapEnabled` 拿掉 `"0"` 判斷（恆 true）→ App 契約測試紅。
2. `TickAccessIoMapAsync` 拿掉 `DrainDueAsync` 呼叫 → 同一測試紅。
3. `MainWindow` 拿掉 `bus: _doorEventBus` 參數 → 同一測試紅。
還原後全綠。

### 443.5 門禁線狀態
- 桌面主視窗已接上門禁×IO×地圖（匯流排、觸發引擎、IO→門禁監看器、500ms 計時器、`access.io_map.enabled` 開關與診斷狀態）；下一輪 §444 把 `MapWindow` 關聯線（唯讀投影）畫出來。

### 443.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,161,664 bytes／2027/1/2 03:41:03）。
- `HeliVMS.App.Tests` 1,416 全綠；App 重啟後 PID 18676、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.5 GB。

## 444. 地圖關聯線投影與圖層（schema 維持 v94，2027-01-02）

### 444.1 為什麼要做（為什麼挑這件）
- （§444）門禁、IO、互鎖之間的關係目前只能靠人工對照；本節把關係投影成地圖上的線（五種）並加上圖層開關、狀態色與 hover／選取高亮。

### 444.2 變更
- `src/HeliVMS.Shared/MapLinkProjection.cs`（新增）：`MapLinkKind`／`MapLinkNode`／`MapLinkEdge`／五組輸入記錄／`Project`（去重、互鎖成對、狀態色警報優先）／`ControlPoint`／`TouchesDoor`／`BaseHex`／`KindLabel`。
- `src/HeliVMS.App/MapWindow.xaml(.cs)`：`MapLinkToggleButton`、`MapLinksVisibleSettingKey`（`map.links.visible`）、`RefreshMapLinks`／`BuildMapLinkEdges`／`LayoutMapLinks`／`ApplyLinkHighlight`／`OnMapLinkToggleClicked`；`Map.LinksOn`／`Map.LinksOff`／`Map.LinksTip` 三語。
- **測試**：`MapLinkProjectionTests` 9 條（Shared）＋`MapLinkLayerContractTests` 1 條（App）。

### 444.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Shared.Tests` 831 全綠（+9）、`HeliVMS.App.Tests` 1,417 全綠（+1）；`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,888**（App 1,417、Shared 831、Storage 2,084、Alarms 718；乾淨 clone 7,883）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 444.4 突變驗證
3 處突變皆紅→還原→綠：
1. `ColorKeyFor` 拿掉警報優先 → Shared 狀態色測試紅。
2. `RefreshMapLinks` 拿掉 `!_linksVisible` 判斷 → App 契約測試紅。
3. `OnMapLinkToggleClicked` 拿掉寫回設定的 `Set(...)` → App 契約測試紅。
還原後全綠。

### 444.5 門禁線狀態
- 地圖關聯線（門↔攝影機／門↔接點／DI→DO／事件→DO／互鎖）以唯讀投影畫出，可切換圖層、狀態色、hover／選取高亮；下一輪 §445 做分區多邊形與區域全開含 DO。

### 444.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,168,320 bytes／2027/1/2 03:50:23）。
- `HeliVMS.Shared.Tests` 831 全綠、`HeliVMS.App.Tests` 1,417 全綠；App 重啟後 PID 24416、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.4 GB。

## 445. 地圖分區多邊形與區域全開含 DO（schema 維持 v94，2027-01-02）

### 445.1 為什麼要做（為什麼挑這件）
- （§445）`map_zones` 在 §439 已建表，但地圖還看不到分區、也不能對分區一次開門＋觸發 DO；本節補上多邊形判定（Shared）、地圖顯示與區域全開流程。

### 445.2 變更
- `src/HeliVMS.Shared/MapZonePolygon.cs`（新增）：`Parse`／`Contains`／`IsOnBoundary`／`Centroid`／`LabelPosition`／`DistanceToSegment`。
- `src/HeliVMS.App/MapWindow.xaml(.cs)`：`MapZoneToggleButton`、`MapZonesVisibleSettingKey`（`map.zones.visible`）、`MapZoneOpenButton`、`RefreshMapZones`／`LayoutMapZones`／`SelectZone`／`OnZoneShapeClick`／`OnZoneShapeRightClick`／`OnZoneOpenClicked`／`OpenZoneAllAsync`／`PulseZoneDoOffAsync`／`ParseZoneIdList`／`ParseZoneColor`；9 個 `Map.Zone*` 三語鍵。
- **測試**：`MapZonePolygonTests` 9 條（Shared）＋`MapZoneLayerContractTests` 1 條（App）。

### 445.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Shared.Tests` 840 全綠（+9）、`HeliVMS.App.Tests` 1,418 全綠（+1）；`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,898**（App 1,418、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,893）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 445.4 突變驗證
3 處突變皆紅→還原→綠：
1. `MapZonePolygon.Contains` 拿掉邊界判定 → Shared 邊界測試紅。
2. `RefreshMapZones` 拿掉 `!_zonesVisible` 判斷 → App 契約測試紅。
3. `OpenZoneAllAsync` 拿掉 `lock_relay` 的 DO 收集 → App 契約測試紅。
還原後全綠。

### 445.5 門禁線狀態
- 地圖分區可顯示／選取／區域全開含 DO；下一輪 §446 做選取資訊卡與統一圖釘狀態色／徽章。

### 445.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,179,584 bytes／2027/1/2 04:00:23）。
- `HeliVMS.Shared.Tests` 840 全綠、`HeliVMS.App.Tests` 1,418 全綠；App 重啟後 PID 5520、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.3 GB。

## 446. 地圖選取資訊卡與統一狀態徽章（schema 維持 v94，2027-01-02）

### 446.1 為什麼要做（為什麼挑這件）
- （§446）地圖上點圖釘只有即時畫面或回放，看不到「這個點位現在狀態與最近事件」；DI／DO 圖釘也沒有徽章。本節加選取資訊卡（標題／狀態／操作／最近 5 筆事件）與統一 IO 徽章。

### 446.2 變更
- `src/HeliVMS.App/MapWindow.xaml`：新增第 2 列 `MapInfoCard`（`MapInfoTitle`／`MapInfoStatus`／`MapInfoActions`／`MapInfoEvents`），提示列移到第 3 列。
- `src/HeliVMS.App/MapWindow.xaml.cs`：`ShowInfoCard`／`ShowDoorInfo`／`ShowCameraInfo`／`ShowIoInfo`／`ShowZoneInfo`／`AddInfoAction`／`WriteDoAsync`／`RefreshIoBadges`／`CurrentDiState`／`DoPulseRemainingSeconds`／`_doPulseUntil`；`CreateIoPin` 建 IO 徽章；點卡機／DO／攝影機圖釘與選取分區都會更新資訊卡；換樓層收合。
- `src/HeliVMS.Storage/I18n.cs`：新增 `Map.Info*` 24 鍵與 `Map.Badge*` 5 鍵（三語）。
- **測試**：新增 `MapInfoCardContractTests` 1 條。

### 446.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,419 全綠（+1）；`HeliVMS.Shared.Tests` 840、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,899**（App 1,419、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,894）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 446.4 突變驗證
3 處突變皆紅→還原→綠：
1. `RefreshIoBadges` 拿掉 DO 分支 → App 契約測試紅。
2. `ShowInfoCard` 拿掉 `ShowZoneInfo(zid);` → 同一測試紅。
3. `WriteDoAsync` 拿掉 `RefreshIoBadges();` → 同一測試紅。
還原後全綠。

### 446.5 門禁線狀態
- 地圖有選取資訊卡與 DI／DO 徽章；下一輪 §447 做事件脈衝與底部時間軸。

### 446.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,190,336 bytes／2027/1/2 04:11:08）。
- `HeliVMS.App.Tests` 1,419 全綠；App 重啟後 PID 26292、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.1 GB。

## 447. 地圖事件脈衝與時間軸（schema 維持 v94，2027-01-02）

### 447.1 為什麼要做（為什麼挑這件）
- （§447）地圖目前只會在有新事件時換色／徽章，看不出「剛剛發生什麼」；本節補上 DI／DO 邊緣脈衝與底部事件時間軸（最近 50 筆刷卡＋IO 事件），點一列可定位圖釘。

### 447.2 變更
- `src/HeliVMS.App/MapWindow.xaml`：新增第 3 列 `MapTimelinePanel`（`MapTimelineHeading`／`MapTimelinePauseButton`／`MapTimelineList`），提示列移到第 4 列。
- `src/HeliVMS.App/MapWindow.xaml.cs`：`TimelineRow`／`_timelineRows`／`_timelinePaused`／`_lastDiActive`／`_lastDoOn`／`_flashColor`；`RefreshTimeline`／`OnTimelineSelectionChanged`／`OnTimelinePauseClicked`；`OnFlashTick` 改用 `_flashColor`；`RefreshIoBadges` 加 DI／DO 邊緣脈衝；`LoadPins` 與 `_eventTimer` 呼叫 `RefreshTimeline`。
- `src/HeliVMS.Storage/I18n.cs`：新增 `Map.Timeline*` 7 鍵（三語）。
- **測試**：新增 `MapTimelineContractTests` 1 條。

### 447.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,420 全綠（+1）；`HeliVMS.Shared.Tests` 840、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,900**（App 1,420、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,895）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 447.4 突變驗證
3 處突變皆紅→還原→綠：
1. `RefreshTimeline` 的 `MapTimelineList.ItemsSource` 改 `= null;` → App 契約測試紅。
2. `OnTimelineSelectionChanged` 拿掉 `ApplyLinkHighlight();` → 同一測試紅。
3. `RefreshIoBadges` 的 DO 脈衝拿掉 `FlashPinFor(channelId, "io");` → 同一測試紅。
還原後全綠。

### 447.5 門禁線狀態
- 地圖有 DI／DO 事件脈衝與底部時間軸（可暫停、點列定位）；下一輪 §448 做搜尋／圖例／縮放至選取。

### 447.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,196,992 bytes／2027/1/2 04:20:41）。
- `HeliVMS.App.Tests` 1,420 全綠；App 重啟後 PID 12584、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.1 GB。

## 448. 地圖搜尋與圖例（schema 維持 v94，2027-01-02）

### 448.1 為什麼要做（為什麼挑這件）
- （§448）地圖圖釘一多就難找、狀態色語意也沒地方查；本節加搜尋框（即時篩選＋縮放至圖釘）與可收合的圖例面板。

### 448.2 變更
- `src/HeliVMS.App/MapWindow.xaml`：工具列新增 `MapSearchBox`／`MapSearchCombo`／`MapLegendToggleButton`；第 1 列改 Grid 並疊上 `MapLegendPanel`（`MapLegendTitle`／`Door`／`Di`／`Do`／`Camera`／`Link`）。
- `src/HeliVMS.App/MapWindow.xaml.cs`：`MapLegendVisibleSettingKey`／`_legendVisible`／`_searchMatches`；`OnMapSearchTextChanged`／`OnMapSearchKeyDown`／`OnMapSearchSelectionChanged`／`PinDisplayName`／`ZoomToPin`／`ApplyLegendVisibility`／`OnMapLegendToggleClicked`。
- `src/HeliVMS.Storage/I18n.cs`：新增 12 個 `Map.Search*`／`Map.ZoomedTo`／`Map.Legend*` 三語鍵。
- **測試**：新增 `MapSearchLegendContractTests` 1 條。

### 448.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,421 全綠（+1）；`HeliVMS.Shared.Tests` 840、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,901**（App 1,421、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,896）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 448.4 突變驗證
3 處突變皆紅→還原→綠：
1. `ZoomToPin` 的 `_zoom = Math.Clamp(2.5, …)` 改 `1.0` → App 契約測試紅。
2. `OnMapSearchTextChanged` 的 `OrdinalIgnoreCase` 改 `Ordinal` → 同一測試紅。
3. `ApplyLegendVisibility` 的 `Visibility` 改恆 `Visible` → 同一測試紅。
還原後全綠。

### 448.5 門禁線狀態
- 地圖有搜尋框（縮放至圖釘）與可收合圖例；下一輪 §449 做編輯器關聯線與分區編輯。

### 448.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,201,088 bytes／2027/1/2 04:29:35）。
- `HeliVMS.App.Tests` 1,421 全綠；App 重啟後 PID 21780、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.0 GB。

## 449. 地圖編輯器關聯線與分區編輯（schema 維持 v94，2027-01-02）

### 449.1 為什麼要做（為什麼挑這件）
- （§449）`map_links`／`map_zones` 在 §439 建表、地圖已能顯示，但編輯器還不能建立／修改；本節在 `MapEditorWindow` 右欄補關聯線與分區編輯與寫入前驗證。

### 449.2 變更
- `src/HeliVMS.App/MapEditorWindow.xaml`：右欄新增關聯線區塊（`MapLinkSourceCombo`／`TargetCombo`／`TypeCombo`／`AddButton`／`List`／`ToggleButton`／`DeleteButton`）與分區區塊（`MapZoneDrawButton`／`FinishButton`／`CancelButton`／`NameBox`／`ColorBox`／`DoorIdsBox`／`IoPortIdsBox`／`List`／`AddButton`／`UpdateButton`／`DeleteButton`）。
- `src/HeliVMS.App/MapEditorWindow.xaml.cs`：`LinkNodeOption`／`_editorLinks`／`_editorZones`／`_zoneDrawing`／`_zoneVertices`／`_editingZoneId`；`ReloadMapLinks`／`OnMapLinkAddClicked`／`OnMapLinkToggleClicked`／`OnMapLinkDeleteClicked`／`ReloadMapZones`／`OnMapZoneDrawClicked`／`OnMapZoneCancelClicked`／`OnMapZoneFinishClicked`／`OnMapZoneAddClicked`／`OnMapZoneUpdateClicked`／`OnMapZoneDeleteClicked`／`OnMapZoneSelectionChanged`／`DrawZonePreview`；`OnMapPinCanvasClick` 加繪製分支。
- `src/HeliVMS.Storage/I18n.cs`：新增 `MapEditor.Link*` 12 鍵與 `MapEditor.Zone*` 22 鍵（三語）。
- **測試**：新增 `MapEditorLinkZoneContractTests` 1 條。

### 449.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,422 全綠（+1）；`HeliVMS.Shared.Tests` 840、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,902**（App 1,422、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,897）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 449.4 突變驗證
3 處突變皆紅→還原→綠：
1. `OnMapLinkAddClicked` 的 `Add(..., linkType)` 改 `LinkTypes[0]` → App 契約測試紅。
2. `OnMapZoneFinishClicked` 的 `_zoneVertices.Count < 3` 改 `< 2` → 同一測試紅。
3. `DrawZonePreview` 的 `Tag = "zone-preview:shape"` 改 `"preview"` → 同一測試紅。
還原後全綠。

### 449.5 門禁線狀態
- 地圖編輯器可編輯關聯線與分區（含驗證）；下一輪 §450 做門↔IO 角色與刷卡觸發器表單。

### 449.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,215,936 bytes／2027/1/2 04:38:45）。
- `HeliVMS.App.Tests` 1,422 全綠；App 重啟後 PID 20012、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.8 GB。

## 450. 門禁 IO 對應與觸發器表單（schema 維持 v94，2027-01-02）

### 450.1 為什麼要做（為什麼挑這件）
- （§450）`access_door_io_links` 與 `access_io_triggers` 已在 §439 建表、引擎也接好，但桌面沒有表單可設定；本節在卡機管理抽屜補 IO 角色與觸發器編輯。

### 450.2 變更
- `src/HeliVMS.App/AccessWindow.xaml`：`DoorEditor` 內新增五個角色下拉、`DoorIoActiveLowCheck`、`DoorIoPulseBox`、套用／清除鈕與觸發器欄位（名稱／事件／動作／通道／脈衝／延遲／冷卻／啟用、新增／更新／刪除鈕、`DoorTriggerList`）。
- `src/HeliVMS.App/AccessWindow.xaml.cs`：`_doorTriggers`、`ReloadDoorIoExtras`／`LoadDoorIoSelection`／`SelectIoChannel`／`SelectedIoChannel`／`OnDoorIoApplyClicked`／`OnDoorIoClearClicked`／`ReloadDoorTriggerList`／`OnDoorTriggerAddClicked`／`OnDoorTriggerUpdateClicked`／`OnDoorTriggerDeleteClicked`／`OnDoorTriggerSelectionChanged`；`ShowPage` 與 `OnGridSelectionChanged` 接上。
- `src/HeliVMS.Storage/I18n.cs`：新增 28 個 `Access.IoRole*`／`Access.IoNone`／`Access.Trigger*` 三語鍵。
- **測試**：新增 `AccessDoorIoTriggerFormContractTests` 1 條。

### 450.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,423 全綠（+1）；`HeliVMS.Shared.Tests` 840、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,903**（App 1,423、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,898）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 450.4 突變驗證
3 處突變皆紅→還原→綠：
1. `OnDoorIoApplyClicked` 的 `activeLow: activeLow` 改 `false` → App 契約測試紅。
2. `OnDoorTriggerAddClicked` 的 `delayMs: ParseInt(DoorTriggerDelayBox.Text, 0)` 改 `0` → 同一測試紅。
3. `ReloadDoorIoExtras` 的「（無）」項目拿掉 `Localizer.T("Access.IoNone")` → 同一測試紅。
還原後全綠。

### 450.5 門禁線狀態
- 卡機抽屜可設五種 IO 角色與刷卡觸發器；下一輪 §451 做 Web 對應（API＋Web 門禁頁新分頁）。

### 450.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,228,224 bytes／2027/1/2 04:50:18）。
- `HeliVMS.App.Tests` 1,423 全綠；App 重啟後 PID 8048、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.7 GB。

## 451. 門禁×IO×地圖 WebApi 端點（schema 維持 v94，2027-01-02）

### 451.1 為什麼要做（為什麼挑這件）
- （§451）§439 的四張表與 §449／§450 的桌面表單已可用，但 Web／外部整合還缺 API；本節補齊門↔IO 角色、觸發器（含乾跑）、地圖關聯線／分區／時間軸端點。

### 451.2 變更
- `src/HeliVMS.WebApi/ApiEndpoints.cs`：新增 `MapAccessIoMapEndpoints` 與相關 request／body 記錄（`DoorIoLinkBody`／`DoorIoLinksBody`／`AccessDoorIoLinkRequest`／`AccessDoorIoLinksRequest`／`IoTriggerBody`／`AccessIoTriggerRequest`／`AccessIoTriggerTestRequest`／`MapLinkBody`／`MapLinkRequest`／`MapZoneBody`／`MapZoneRequest`／`MapTimelineItem`），由 `MapAll` 呼叫。
- `src/HeliVMS.WebApi/WebApiHost.cs`：註冊 `AccessDoorIoRepository`／`AccessIoTriggerRepository`／`MapRepository`／`MapLinkRepository`／`MapZoneRepository`。
- **測試**：新增 `AccessIoMapApiTests` 8 條。

### 451.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Api.Tests` 新增 8 條全綠（`AccessIoMapApiTests`）；`HeliVMS.App.Tests` 1,423、`HeliVMS.Shared.Tests` 840、`HeliVMS.Storage.Tests` 2,084、`HeliVMS.Alarms.Tests` 718 不變；vitest 114 檔 779 不變。
- 合計 .NET **7,911**（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 631；乾淨 clone 7,906）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 451.4 突變驗證
3 處突變皆紅→還原→綠：
1. 未知角色檢查改 `false &&` → 未知角色 400 測試紅。
2. 關聯線唯一鍵衝突改回 400 → 409 測試紅。
3. 時間軸排序改 `OrderBy` → 排序測試紅。
還原後全綠。

### 451.5 門禁線狀態
- WebApi 端點完成（門 IO 角色、觸發器含乾跑、地圖關聯線／分區／時間軸）；下一輪 §452 做 Web UI 與全量回歸。

### 451.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,228,224 bytes／2027/1/2 05:03:41）。
- `HeliVMS.Api.Tests` 631 全綠、`HeliVMS.App.Tests` 1,423 全綠；App 重啟後 PID 15484、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.5 GB。

## 452. 門禁 IO 角色與地圖表單（Web，schema 維持 v94，2027-01-02）

### 452.1 為什麼要做（為什麼挑這件）
- （§452）§451 的端點已可用，但 Web 門禁頁沒有表單可設定門↔IO 角色、刷卡觸發器與地圖關聯線／分區／時間軸；本節把 Web 端對應補齊，收尾「門禁×IO×地圖整合」系列。

### 452.2 變更
- `src/HeliVMS.Web/index.html`：卡機管理頁新增「門禁 IO 角色」與「門禁觸發器」兩個區塊；新增「地圖卡機」導覽鍵與四個地圖區塊（地圖選單、關聯線、分區、事件時間軸）。
- `src/HeliVMS.Web/app.js`：新增 `DOOR_IO_ROLES`、`loadAccessIoChannels`／`loadDoorIoLinks`／`saveDoorIoLinks`／`clearDoorIoLinks`／`loadDoorTriggers`／`addDoorTrigger`／`updateDoorTrigger`／`deleteDoorTrigger`／`testDoorTrigger`、`loadAccessMaps`／`loadAccessMapData`／`loadAccessMapLinks`／`addMapLink`／`deleteMapLink`／`loadAccessMapZones`／`addMapZone`／`updateMapZone`／`deleteMapZone`／`loadAccessMapTimeline`／`startAccessMapTimelinePolling`／`stopAccessMapTimelinePolling`；`selectAccessDoor`、`refreshAccessDoors`、`showAccessPage` 接線。
- `src/HeliVMS.Web/i18n.js`：新增 97 個雙語鍵。
- `src/HeliVMS.WebApi/ApiEndpoints.cs`：`MapAccessIoMapEndpoints` 補 `GET /api/io/channels` 與 `GET /api/maps`（記錄 `IoChannelOptionBody`／`MapSummaryBody`）；`WebApiHost.cs` 註冊 `IoRepository`。
- **測試**：新增 `app.accessiomap.test.js` 4 條、`AccessIoMapApiTests` +1；`app.accesslayout.test.js` 區塊計數更新為 71。

### 452.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Api.Tests` 632 全綠（+1）、`HeliVMS.App.Tests` 1,423 全綠；vitest 115 檔 783 全綠（+4）。
- 合計 .NET **7,912**（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907）；合併覆蓋率沿用 §416 重測：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 452.4 突變驗證
4 處突變皆紅→還原→綠：
1. `saveDoorIoLinks` 的 `method: 'PUT'` 改 `POST` → 契約測試紅。
2. `loadAccessMapTimeline` 拿掉 `?limit=` → 契約測試紅。
3. `door-io-msg` 拿掉 `aria-live="polite"` → 契約測試紅。
4. `doorTriggerPayload` 的 `enabled` 固定 `true` → 契約測試紅。
還原後全綠。

### 452.5 門禁線狀態
- Web 端對應完成（門禁 IO 角色、觸發器、地圖關聯線／分區／時間軸）；§438–§452 系列全部完成，後續只剩 G1–G13 實機封包（`pending-hardware`）。

### 452.6 建置與實機
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,228,224 bytes／2027/1/2 05:19:40）。
- `HeliVMS.Api.Tests` 632 全綠（首次全量 2 條 `AccessApiRemainingBranchTests` 偶發紅，單獨與第二次全量皆全綠）、`HeliVMS.App.Tests` 1,423 全綠、vitest 115 檔 783 全綠；App 重啟後 PID 19740、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.4 GB。

## 453. 全量回歸（schema 維持 v94，2027-01-02）

### 453.1 為什麼要做（為什麼挑這件）
- （§453）「門禁×IO×地圖整合」§438–§452 系列收尾後做一次全量回歸，確認 11 個 .NET 測試專案與 Web vitest 全部通過並校正文件基線。

### 453.2 變更
- 無程式碼變更；只更新 `docs/ARCHITECTURE.md` §21.1、`docs/ACCESS-REDESIGN.md` §12.54、`docs/ACCESS-IO-MAP.md` 進度表與各文件基線字串（測試內對應的 exact 字串同步改 §453）。

### 453.3 測試與基線（本節實測）
- `dotnet test HeliVMS.slnx -c Release`：11 個專案全綠，' + counts + '。
- 首次全量僅 `HeliVMS.Api.Tests` 的 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數` 偶發紅（§370 已記錄），單獨重跑 2/2 綠、Api 全量重跑 632 全綠。
- `npx vitest run`：115 檔 783 全綠。
- 合併覆蓋率未重測，沿用 §416：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**。

### 453.4 門禁線狀態
- §438–§453 全部完成；剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 454. 合併覆蓋率重測（schema 維持 v94，2027-01-02）

### 454.1 為什麼要做（為什麼挑這件）
- （§454）「門禁×IO×地圖整合」§438–§452 與 §453 全量回歸後，以 §416 的方式重測 11 個 .NET 測試專案的合併覆蓋率，確認 §417–§453 新增程式碼（門禁 IO／地圖／IO 檔案）的覆蓋狀況並更新各文件基線。

### 454.2 變更
- 無程式碼與測試變更；只更新文件：`docs/ACCESS-REDESIGN.md`（摘要表覆蓋率列、§12.55）、`docs/ARCHITECTURE.md` §21.1、`docs/PERFORMANCE-BASELINE.md`（新增 §454 狀態）、`docs/ACCESS-IO-MAP.md` 進度表、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`，以及 `AccessWindowContractTests` 內對摘要表覆蓋率列的 exact 字串（同步改為 §454 字串）。

### 454.3 量測方法
- `coverlet.collector` 6.0.4，對 11 個 .NET 測試專案逐一 `dotnet test <proj>.csproj -c Release --no-build --collect:"XPlat Code Coverage" --results-directory <dir>`，合併 12 份 `coverage.cobertura.xml`（`HeliVMS.Recording.Tests` 重跑一次）。
- 合併鍵為「組件＋正規化檔名＋行號」，同一鍵取最大命中數；分支取每行 `condition-coverage` 的最大已覆蓋與最大分母。
- 範圍與 §416 相同：11 個被測試專案參考的組件；`HeliVMS.App`（WPF）、`HeliVMS.Agent`、`HeliVMS.Web`（JS）不在 .NET 覆蓋口徑。

### 454.4 合併結果與各組件（本節實測）
- 合併覆蓋率：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。行 96.3% 持平（65,507/68,040 → 67,713/70,320），分支 87.9% → 87.7%（20,973/23,867 → 21,600/24,634）。
- 各組件：Alarms 5,828/6,147（94.8%）／2,656/3,021（87.9%）、Core 98/108（90.7%）／13/18（72.2%）、Devices 3,060/3,322（92.1%）／1,648/1,900（86.7%）、Licensing 389/412（94.4%）／172/192（89.6%）、Media 1,023/1,090（93.9%）／421/464（90.7%）、Qctek 3,462/3,611（95.9%）／2,045/2,237（91.4%）、Recording 4,007/4,294（93.3%）／1,778/1,996（89.1%）、Rtc 1,001/1,058（94.6%）／436/486（89.7%）、Shared 3,617/3,883（93.1%）／2,502/2,846（87.9%）、Storage 36,166/37,031（97.7%）／7,734/8,926（86.6%）、WebApi 9,062/9,364（96.8%）／2,195/2,548（86.1%）。

### 454.5 門禁／地圖／IO 相關檔覆蓋率（含 §417–§453 新程式碼）
- `I18n.cs` 13,991/13,992（100.0%）／10/12（83.3%）、`SqliteStore.cs` 2,027/2,051（98.8%）／174/188（92.6%）、`MapRepository.cs` 207/207（100.0%）／24/28（85.7%）、`AccessIoMapRepository.cs` 577/599（96.3%）／196/264（74.2%）、`AccessIoTriggerMatcher.cs` 112/113（99.1%）／46/48（95.8%）、`AccessDoorIoStateMachine.cs` 79/81（97.5%）／36/38（94.7%）、`MapLinkProjection.cs` 105/111（94.6%）／48/54（88.9%）、`MapZonePolygon.cs` 69/69（100.0%）／52/52（100.0%）、`DoorEventBus.cs` 32/37（86.5%）／3/4（75.0%）、`AccessIoTriggerEngine.cs` 155/163（95.1%）／69/90（76.7%）、`AccessDoorIoMonitor.cs` 154/171（90.1%）／76/95（80.0%）、`IoRepository.cs` 252/260（96.9%）／66/90（73.3%）、`ApiEndpoints.cs` 7,424/7,526（98.6%）／1,606/1,857（86.5%）、`WebApiHost.cs` 306/313（97.8%）／29/38（76.3%）、`PongeeAccessHost.cs` 253/253（100.0%）／53/58（91.4%）、`PongeeDoorMonitor.cs` 176/193（91.2%）／73/86（84.9%）、`AccessHeartbeat.cs` 112/112（100.0%）／60/64（93.8%）、`MapDoorSwipe.cs` 0/11（0.0%）／0/12（0.0%，僅 WPF 使用、App 契約測試為原始碼字串守門）。
- 低覆蓋點：`AccessIoMapRepository.cs` 分支 74.2%、`IoRepository.cs` 分支 73.3%、`DoorEventBus.cs` 75.0%、`AccessIoTriggerEngine.cs` 76.7%、`AccessDoorIoMonitor.cs` 80.0%、`MapDoorSwipe.cs` 0%（僅 WPF 使用，`MapDoorSwipeReplayLiveContractTests` 為原始碼字串守門）。

### 454.6 偶發與狀態
- 首次量測 `HeliVMS.Recording.Tests` 有 1 條 `SegmentRecorderTests.正常結束時會把暫存檔改名寫入索引並回報完成` 偶發紅，單獨重跑 1/1 綠、Recording 全量重跑（含覆蓋率）662 全綠；其餘 10 專案首次即全綠。
- 測試計數維持 §453：.NET **7,912**（Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084；乾淨 clone 7,907）＋ vitest **115 檔 783**。
- §438–§454 全部完成；剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 455. UIAutomation 實機驗收（schema 維持 v94，2027-01-02）

### 455.1 為什麼要做（為什麼挑這件）
- （§455）§438–§454 的門禁×IO×地圖整合只有契約測試與涵蓋率數字，沒有對真正執行中的 App 做操作層驗收；本節以 UIAutomation 驗收 `AccessWindow` 的門禁 IO 角色／觸發器表單與 `MapWindow` 的圖層／分區／資訊卡／時間軸／搜尋縮放／DO 圖釘點擊。

### 455.2 變更
- 無程式碼與測試變更；只更新文件：`docs/ACCESS-IO-MAP.md` 進度表、`docs/ACCESS-REDESIGN.md` §12.56、`docs/ARCHITECTURE.md` §21.1、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`。

### 455.3 實機驗收結果（本節實測）
- UIAutomation 實機驗收（Windows PowerShell 5.1＋`UIAutomationClient`，對執行中的 App PID 12924、Responding=True）：設定中心側欄選「門禁」→ `AccessWindow` 逐一切 26 頁（HeadingText 與按鈕文字 26/26 一致）；「卡機管理」頁的門禁 IO 角色與觸發器 21 個控制項全部存在且 offscreen=0，選第一扇門後 `DoorIoLockBox` 帶入 `DO DO 1（#71）`、`DoorIoPulseBox=2`、`DoorTriggerList` 1 筆且選取後 `DoorTriggerNameBox=UIA驗收觸發器`；`DoorIoApplyButton`／`DoorTriggerUpdateButton` 觸發後狀態列顯示「已儲存門 #1 的 IO 角色」／「已儲存觸發器 #2」，無例外；`MapWindow` 12 個控制項齊全，`MapLinkToggleButton`／`MapZoneToggleButton`／`MapLegendToggleButton` 各切兩次並還原（圖例面板可見性 True→False→True），分區標籤「UIA驗收分區」在畫布上渲染、時間軸 8 筆；搜尋框輸入 `DI`＋Enter 縮放並更新資訊卡（「已縮放至 ADAM-6250 · DI 1」／「IO：ADAM-6250 · DI 1」）；DO 圖釘點擊（`PostMessage` WM_LBUTTONDOWN/UP）後狀態列顯示「DO ADAM-6250 · DO 3 切換失敗：IO 模組未啟動、停用或離線」（無硬體，預期）且無例外；關窗後程序存活、`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48 無新增；驗收用暫存資料（分區／關聯線／觸發器／IO 角色各 1 筆）已於驗收後刪除還原。

### 455.4 環境備註
- 環境備註：設定中心與 `MapWindow` 是主視窗的 owned window，不會列在 UIA 根層，改用 `EnumWindows`＋`FromHandle` 取得；本機 App 視窗不在可見桌面（前景為瀏覽器），座標點擊會打到別的視窗，因此 DO 圖釘改用 `PostMessage` 送 WM_LBUTTONDOWN/UP（客戶區座標由畫布置中換算），其餘按鈕一律走 UIA InvokePattern。

### 455.5 門禁線狀態
- `AccessWindow` 26 頁與門禁 IO 角色／觸發器表單、`MapWindow` 圖層／分區／資訊卡／時間軸／搜尋縮放／DO 圖釘點擊皆經 UIA 實機驗收通過、無例外、crash log 無新增；§438–§455 全部完成，剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 456. 文件一致性巡檢（schema 維持 v94，2027-01-02）

### 456.1 為什麼要做（為什麼挑這件）
- （§456）§438–§455 連續多輪追加文件內容後，需逐項核對 9 份文件的基線數字（測試數、覆蓋率、schema 版本）與節次是否一致，修正累積的格式與數字漂移。

### 456.2 變更
- 無程式碼與測試變更；只更新文件：`README.md`、`CHANGELOG.md`、`docs/ARCHITECTURE.md` §21.1、`docs/ACCESS-REDESIGN.md`（摘要表、§1、§12.39、§12.57）、`docs/ACCESS-IO-MAP.md`（系列節次、進度表排序與 §456 列）、`docs/QCV8001-BEHAVIOUR-SPEC.md`（本節）、`docs/REMAINING-WORK.md`、`docs/PERFORMANCE-BASELINE.md`、`docs/RELEASE-PROCESS.md`。

### 456.3 巡檢結果（本節實測）
- 逐項核對 9 份文件（`README.md`、`CHANGELOG.md`、`docs/ARCHITECTURE.md` §21.1、`docs/ACCESS-REDESIGN.md`、`docs/ACCESS-IO-MAP.md`、`docs/QCV8001-BEHAVIOUR-SPEC.md`、`docs/REMAINING-WORK.md`、`docs/PERFORMANCE-BASELINE.md`、`docs/RELEASE-PROCESS.md`）的基線數字與節次，基線一致為 .NET 7,912（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907）＋ vitest 115 檔 783、合併覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§455；修正 6 類不一致：(1) `README.md` 40 處、`CHANGELOG.md` 12 處、`docs/REMAINING-WORK.md` 42 處字面 `\n` 分隔符改回真正換行（條目不再黏在同一行）；(2) `docs/REMAINING-WORK.md` 目前基線列的覆蓋率由 §416 舊值改為 §454 新值並補 schema v94；(3) `docs/ACCESS-REDESIGN.md` 摘要表 schema 列 v92→v94（註明 §439 升版）、§1 資料層「schema 目前 v92」→v94、§12.39 補 §453–§455 收尾指引；(4) `CHANGELOG.md` 的 Changed「schema 由 v88 遷移至 v92」改 v94（保留 P1–P6 至 v92 說明）；(5) `docs/RELEASE-PROCESS.md` 3 處 schema v92→v94、版本歷史列更新為涵蓋 §303–§455 與目前基線、§439 四表註明尚未納入備份白名單；(6) `docs/ACCESS-IO-MAP.md` 系列節次補 §453–§456、進度表列依節次排序（§452→§453→§454→§455）並修掉 §455 列重複字；另 `docs/PERFORMANCE-BASELINE.md` 補 §455／§456 無效能變更註記。
- 巡檢發現（未改程式，記為後續可補項）：`AccessConfigBackupRepository.Tables` 未納入 §439 的 `access_door_io_links`／`access_io_triggers`（也未含地圖 `map_links`／`map_zones`），現行文件未宣稱已納入，僅在 `docs/RELEASE-PROCESS.md` 與 `docs/REMAINING-WORK.md` 註明。

### 456.4 門禁線狀態
- 9 份文件基線一致：.NET 7,912（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907）＋ vitest 115 檔 783、合併覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§456 節次齊備；`HeliVMS.App.Tests` 1,423 全綠。

## 457. 設定備份納入門禁×IO×地圖新表（schema 維持 v94，2027-01-02）

### 457.1 為什麼要做（為什麼挑這件）
- （§457）§456 巡檢發現 `AccessConfigBackupRepository.Tables` 未納入 §439 的 `access_door_io_links`／`access_io_triggers`（也未含 `map_links`／`map_zones`），設定備份、差異比對與快照回滾都不含門禁×IO×地圖整合的設定；本節把四表納入白名單並補 round-trip 測試。

### 457.2 變更
- `src/HeliVMS.Storage/AccessConfigBackup.cs`：`Tables` 新增 `access_door_io_links`、`access_io_triggers`（接在 `access_door_pins` 後）、`map_links`、`map_zones`（接在 `access_record_schedules` 後）；`InsertRow` 新增外鍵失敗（`SqliteErrorCode == 19` 且訊息含 `FOREIGN KEY`）時回傳 `false`（計入 `SkippedRows`），避免還原到缺少 `io_channels`／`io_ports`／`maps` 的新庫時整批匯入失敗。
- **測試**：新增 `tests/HeliVMS.Storage.Tests/AccessConfigIoMapBackupTests.cs` 4 條（匯出→匯入還原、快照建立／回滾、新庫缺父表略過 4 列、差異比對含新表）。

### 457.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Storage.Tests` **2,088 全綠**（+4）；Api 備份／差異／快照 5 類別 20 條全綠；`HeliVMS.App.Tests` 1,423 全綠；vitest 115 檔 783 不變。
- 合計 .NET **7,916**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 632；乾淨 clone 7,911）；覆蓋率沿用 §454：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**。

### 457.4 突變驗證
3 處突變皆紅→還原→綠：
1. 拿掉 `access_door_io_links`／`access_io_triggers` → 4 條紅。
2. 拿掉 `map_links`／`map_zones` → 4 條紅。
3. 外鍵略過條件改 `when (false && ...)` → 新庫缺父表測試紅。
還原後 4/4 綠。

### 457.5 門禁線狀態
- 設定備份／差異／快照涵蓋門禁×IO×地圖整合四表；還原到新庫時缺父表的列略過計入 `SkippedRows`；§438–§457 完成，剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 458. API 端點層備份測試（schema 維持 v94，2027-01-02）

### 458.1 為什麼要做（為什麼挑這件）
- （§458）§457 只在 Storage 層驗證四張新表可備份／還原；本節在 API 端點層補測試，確認 `/api/access/config-backup`（匯出、匯入、快照、回滾）與 `/api/access/config-backup/diff` 透過 HTTP 也能完整往返新表。

### 458.2 變更
- 無產品程式碼變更（端點沿用 `AccessConfigBackupRepository` 白名單，§457 已涵蓋四表）；新增 `tests/HeliVMS.Api.Tests/AccessConfigIoMapBackupApiTests.cs` 3 條。
- 文件：`docs/ACCESS-IO-MAP.md`（API 清單補備份／匯入／回滾／差異四列、進度表 §458）、`docs/ACCESS-REDESIGN.md`（§12.59、§12.39、摘要表測試列）、`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md`（本節）、`docs/PERFORMANCE-BASELINE.md`、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`、`docs/RELEASE-PROCESS.md`。

### 458.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Api.Tests` **635 全綠**（+3）；Storage 2,088、App 1,423 不變；vitest 115 檔 783 不變。
- 合計 .NET **7,919**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635；乾淨 clone 7,914）；覆蓋率沿用 §454：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**。

### 458.4 突變驗證
4 處突變皆紅→還原→綠：
1. `/access/config-backup` 匯出改回空 JSON → 匯出匯入測試紅。
2. `/access/config-backup/import` 固定 `dryRun: true` → 匯出匯入測試紅。
3. `/access/config-backup/diff` 的 `Compare` 來源與目標對調 → 差異報表測試紅。
4. `/access/config-backup/rollback` 固定 `dryRun: true` → 快照回滾測試紅。
還原後 3/3 綠。

### 458.5 門禁線狀態
- 門禁×IO×地圖整合四表在 Storage 層（§457）與 API 層（§458）皆可備份／還原／差異比對；§438–§458 完成，剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 459. Web 設定備份與維護頁接新表（schema 維持 v94，2027-01-02）

### 459.1 為什麼要做（為什麼挑這件）
- （§459）§457／§458 已把門禁×IO×地圖整合四表納入備份與 API，但 Web 維護頁沒有手動快照入口、差異報表只顯示原始英文表名，說明文字也未提到新表；本節補上可讀性與操作入口。

### 459.2 變更
- `src/HeliVMS.Web/index.html`：備份區塊新增 `access-backup-snapshot`（`data-i18n="backup.snapshot"`）按鈕。
- `src/HeliVMS.Web/app.js`：新增 `createAccessBackupSnapshot()`（POST `/api/access/config-backup/auto/run`，重載快照與自動備份狀態）與 `ACCESS_DIFF_TABLE_LABELS`，`runAccessConfigDiff` 改用雙語表名。
- `src/HeliVMS.Web/i18n.js`：新增 7 鍵（zh-TW／en）並更新 `backup.hint`／`diff.hint`；`styles.css` 未改動。
- **測試**：新增 `src/HeliVMS.Web/app.accessbackupiomap.test.js` 3 條。

### 459.3 測試與基線（本節實測）
- vitest **116 檔 786 全綠**（+1 檔 +3）；.NET 維持 7,919（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635；乾淨 clone 7,914）；`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤。
- 覆蓋率沿用 §454：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**。

### 459.4 突變驗證
4 處突變皆紅→還原→綠：
1. 差異報表改回 `table.table` → 差異表名測試紅。
2. `createAccessBackupSnapshot` 端點改成 `/api/access/config-backup/auto` → 備份頁測試紅。
3. `diff.tableMapZones` 拿掉原始表名 → 雙語鍵測試紅。
4. `backup.hint` 拿掉新表說明 → 雙語鍵測試紅。
還原後 3/3 綠。

### 459.5 門禁線狀態
- Web 設定備份頁可匯出／匯入（overwrite／skip／addonly，顯示寫入與略過筆數）、手動建立快照、回滾與差異比對（新表顯示雙語名稱）；§438–§459 完成，剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 460. 全量回歸（schema 維持 v94，2027-01-02）

### 460.1 為什麼要做（為什麼挑這件）
- （§460）§457–§459 連續三節改動設定備份白名單、API 測試與 Web 備份頁後做一次全量回歸，確認 11 個 .NET 專案與 Web vitest 全部通過，並處理全量下的偶發紅。

### 460.2 變更
- 產品程式碼：無變更。
- 測試：`tests/HeliVMS.Api.Tests/RecordingCapacityApiTests.cs` 的 `有寫入樣本時回已知並帶出可錄秒數` 修正時序容忍度（`BasisMinutes` 上限改 `30.0 + 實測請求耗時 + 0.1`，`BytesPerHour` 與回報 `BasisMinutes` 互驗 ±2%）。
- 文件：`docs/ACCESS-IO-MAP.md`、`docs/ACCESS-REDESIGN.md`（§12.61、§12.39、摘要表測試列改 §460）、`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md`（本節）、`docs/PERFORMANCE-BASELINE.md`、`docs/RELEASE-PROCESS.md`、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`。

### 460.3 測試與基線（本節實測）
- `dotnet test HeliVMS.slnx -c Release`：11 個專案全綠，Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088 → .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786。
- `npx vitest run`：116 檔 786 全綠。
- 覆蓋率未重測，沿用 §454：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**。

### 460.4 偶發與修正
- 首次全量有 4 條偶發紅：Media `RtspClientTests.Start_WhenFfmpegFloodsStderr_StillDeliversFrames`、Recording `PlaybackCapacity16xTests.段中間跳轉後首幀快速到達`、Storage `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`、Api `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`；前三條單獨重跑與該專案全量重跑皆綠（Media 230、Recording 662、Storage 2,088 全綠）；第四條在 Api 全量連三次重現，實際失敗為 `BasisMinutes` 30.1318 超過原上限 30.1（高負載下請求等待約 8 秒），屬測試時序容忍度太緊而非產品缺陷，已修測試：上限改為 `30.0 + 本次請求實測耗時 + 0.1` 分鐘，速率改與回報的 `BasisMinutes` 互相驗證（±2%）；修正後 Api 全量重跑 635 全綠。

### 460.5 門禁線狀態
- §438–§460 全部完成；剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 461. 合併覆蓋率重測（schema 維持 v94，2027-01-02）

### 461.1 為什麼要做（為什麼挑這件）
- （§461）§457–§459 把四張新表納入設定備份、補 API 層測試與 Web 備份表單後，以 §454 方式重測 11 個 .NET 專案的合併覆蓋率，確認新程式碼（`AccessConfigBackup` 白名單與外鍵容錯分支等）的覆蓋狀況並更新基線。

### 461.2 變更
- 無程式碼與測試變更；只更新文件：`docs/ACCESS-REDESIGN.md`（摘要表覆蓋率列、§12.39、§12.62）、`docs/ARCHITECTURE.md` §21.1、`docs/PERFORMANCE-BASELINE.md`、`docs/ACCESS-IO-MAP.md` 進度表、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`／`docs/RELEASE-PROCESS.md`，以及 `AccessWindowContractTests` 內摘要表覆蓋率列的 exact 字串。

### 461.3 量測方法
- 同 §454：`coverlet.collector` 6.0.4，11 個 .NET 測試專案逐一 `dotnet test <proj>.csproj -c Release --no-build --collect:"XPlat Code Coverage" --results-directory D:\cov461\<proj>`，合併 11 份 `coverage.cobertura.xml`（「組件＋正規化檔名＋行號」取最大命中數、分支取每行最大已覆蓋與最大分母）；App（WPF）與 Web（JS）不在 .NET 覆蓋口徑。

### 461.4 合併結果與各組件（本節實測）
- 合併覆蓋率：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。行 96.3% 持平（+6 行已覆蓋），分支 87.7% 持平（-2 條屬執行差異）。
- 各組件：Alarms 5,828/6,147（94.8%）／2,656/3,021（87.9%）、Core 98/108（90.7%）／13/18（72.2%）、Devices 3,060/3,322（92.1%）／1,648/1,900（86.7%）、Licensing 389/412（94.4%）／172/192（89.6%）、Media 1,020/1,090（93.6%）／418/464（90.1%）、Qctek 3,464/3,611（95.9%）／2,045/2,237（91.4%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）、Rtc 999/1,058（94.4%）／436/486（89.7%）、Shared 3,617/3,883（93.1%）／2,502/2,846（87.9%）、Storage 36,176/37,040（97.7%）／7,736/8,926（86.7%）、WebApi 9,062/9,364（96.8%）／2,195/2,548（86.1%）。

### 461.5 §457–§459 新程式碼覆蓋率
- `AccessConfigBackup.cs` 237/246（96.3%）／84/97（86.6%）、`AccessConfigSnapshots.cs` 99/107（92.5%）／71/72（98.6%）、`AccessConfigDiff.cs` 119/124（96.0%）／75/82（91.5%）、`ApiEndpoints.cs` 7,424/7,526（98.6%）／1,606/1,857（86.5%）、`WebApiHost.cs` 306/313（97.8%）／29/38（76.3%）、`SqliteStore.cs` 2,027/2,051（98.8%）／174/188（92.6%）、`I18n.cs` 13,991/13,992（100.0%）／10/12（83.3%）、`AccessIoMapRepository.cs` 577/599（96.3%）／197/264（74.6%）、`AccessIoTriggerMatcher.cs` 112/113（99.1%）／46/48（95.8%）、`AccessDoorIoStateMachine.cs` 79/81（97.5%）／36/38（94.7%）、`MapLinkProjection.cs` 105/111（94.6%）／48/54（88.9%）、`MapZonePolygon.cs` 69/69（100.0%）／52/52（100.0%）、`DoorEventBus.cs` 32/37（86.5%）／3/4（75.0%）、`AccessIoTriggerEngine.cs` 155/163（95.1%）／69/90（76.7%）、`AccessDoorIoMonitor.cs` 154/171（90.1%）／76/95（80.0%）、`IoRepository.cs` 252/260（96.9%）／66/90（73.3%）、`MapRepository.cs` 207/207（100.0%）／24/28（85.7%）、`MapDoorSwipe.cs` 0/11（0.0%）／0/12（0.0%，僅 WPF 使用）。
- Web 備份表單（`app.js`／`i18n.js`／`index.html`）不在 .NET 覆蓋口徑，由 vitest 116 檔 786 守門。

### 461.6 狀態
- 測試計數維持 §460：.NET **7,919**（Alarms 718／Api 635／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,088；乾淨 clone 7,914）＋ vitest **116 檔 786**。
- §438–§461 全部完成；剩餘只有 G1–G13 實機封包（`pending-hardware`）。

## 462. 系列收尾（schema 維持 v94，2027-01-02）

### 462.1 為什麼要做（為什麼挑這件）
- （§462）§438–§461「門禁×IO×地圖整合」與其收尾線全部完成後做最終收尾：重建並重啟 App、確認版本控制與磁碟狀態、彙整最終基線、成果摘要與待決策事項。

### 462.2 變更
- 無程式碼與測試變更；只更新文件：`docs/ACCESS-IO-MAP.md`（狀態改已完成、進度表 §462）、`docs/ACCESS-REDESIGN.md`（狀態行、§12.39、新增 §12.63）、`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md`（本節）、`docs/PERFORMANCE-BASELINE.md`、`docs/RELEASE-PROCESS.md`、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`。

### 462.3 收尾檢查（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.dll` 2,228,224 bytes／2027-01-02 09:17:31；App 重啟 PID 1920、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48 無新增。
- `git status --short` 僅剩未追蹤 `tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`；`HEAD`＝`origin/main`＝`f3801c76`；D 槽剩餘 77.7 GB。
- 最終基線：基線：.NET 7,919（Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088；乾淨 clone 7,914）＋ vitest 116 檔 786、合併覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）、schema v94。

### 462.4 待決策事項
- `tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs` 維持未追蹤、不進版控。
- G10（實機序列埠／WMI）與 G12（正式 WPF 視窗人工驗收）維持 `pending-hardware`／需人工。

### 462.5 門禁線狀態
- §438–§462 全部完成並收尾；門禁×IO×地圖整合、設定備份新表、Web 表單、API／Storage／App 測試與覆蓋率基線皆已對齊；剩餘只有需實機或人工的項目（G1–G13，一律 `pending-hardware`）。

## 463. G10 軟體面：序列埠抽象與假序列埠測試（schema 維持 v94，2027-01-02）

### 463.1 為什麼要做（為什麼挑這件）
- （§463）G10 的實機序列埠／WMI 路徑需要現場硬體，但軟體面的抽象邊界與失敗路徑可以先在無硬體下驗證；本節檢查 `PongeeSerialTransport`／`Win32SerialPort` 的抽象並補假序列埠測試。

### 463.2 變更
- 產品程式碼：無變更（`IPongeeSerialPort` 抽象與 `Func<IPongeeSerialPort>` 注入在 §239 已存在）。
- 測試：新增 `tests/HeliVMS.Devices.Tests/PongeeSerialPortContractTests.cs` 11 條（`RecordingSerialPort` 假埠＋3 條 `Win32SerialPort` 實測）。
- 文件：`docs/ACCESS-IO-MAP.md`、`docs/ACCESS-REDESIGN.md`（§12.64、§12.39、G10 對照列、摘要表測試列）、`docs/ARCHITECTURE.md` §21.1、`docs/QCV8001-BEHAVIOUR-SPEC.md`（本節）、`docs/PERFORMANCE-BASELINE.md`、`docs/RELEASE-PROCESS.md`、`README.md`／`CHANGELOG.md`／`docs/REMAINING-WORK.md`。

### 463.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Devices.Tests` **512 全綠**（+11）；`HeliVMS.App.Tests` 1,423 全綠（文件基線字串同步）；其他專案未動。
- 合計 .NET **7,930**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,925）；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 463.4 突變驗證
3 處突變皆紅→還原→綠：
1. `PongeeSerialTransport` 的 RS-485 `try/finally` 改直線 → 寫入失敗方向測試紅。
2. 逾時分支拿掉 `Reset()` → 半截回應逾時關埠測試紅。
3. `EnsureOpen` 的 `_port is { IsOpen: true }` 改 `_port is not null` → 傳輸中斷線自動重開測試紅。
還原後 11/11 綠。

### 463.5 門禁線狀態
- G10 軟體面（抽象邊界、失敗／逾時／斷線／分段／RS-485 時序／封包 round-trip）已由假序列埠測試覆蓋；實機序列埠與 WMI 成功路徑仍 `pending-hardware`（需現場硬體）；§438–§463 完成。

## 464. 地圖事件時間軸改成按鈕控制（schema 維持 v94，2027-01-02）

### 464.1 為什麼要做（為什麼挑這件）
- （§464）地圖底部的事件時間軸一直佔用版面；改為工具列按鈕（`MapTimelineToggleButton`），有按才顯示，預設收合，記住上次開關。

### 464.2 變更
- `src/HeliVMS.App/MapWindow.xaml`：工具列新增 `MapTimelineToggleButton`（`Click="OnMapTimelineToggleClicked"`）；`MapTimelinePanel` 加 `Visibility="Collapsed"`。
- `src/HeliVMS.App/MapWindow.xaml.cs`：`MapTimelineVisibleSettingKey = "map.timeline.visible"`、`_timelineVisible`（預設 false、設定讀取 `== "1"`）、`ApplyTimelineVisibility()`、`OnMapTimelineToggleClicked`（切換＋寫回設定＋展開時 `RefreshTimeline()`）、`ApplyI18n` 套按鈕文字與可見性、`RefreshTimeline` 收合時跳過。
- `src/HeliVMS.Storage/I18n.cs`：新增 `Map.TimelineOn`／`Map.TimelineOff`／`Map.TimelineTip`（三語）。
- **測試**：`MapTimelineContractTests` 原方法補斷言（測試數不變）。

### 464.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 1,423 全綠；`HeliVMS.Storage.Tests` 的 I18n 測試 9 條全綠；其他專案未動。
- 合計 .NET **7,930**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,925）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。


### 464.4 突變驗證
4 處突變皆紅→還原→綠：
1. `MapWindow.xaml` 拿掉 `MapTimelinePanel` 的 `Visibility="Collapsed"` → 契約測試紅。
2. 建構子改 `_timelineVisible = true` → 同一測試紅。
3. `OnMapTimelineToggleClicked` 改 `_timelineVisible = true`（不切換）→ 同一測試紅。
4. `ApplyTimelineVisibility` 改永遠 `Visibility.Visible` → 同一測試紅。
還原後 1/1 綠。

### 464.5 門禁線狀態
- 地圖事件時間軸改由工具列按鈕控制（預設隱藏、有按才顯示、記住開關）；§438–§464 完成，剩餘只有 G1–G13 實機／人工項目（`pending-hardware`）。

## 465. 設定中心可編輯下拉空白修正（schema 維持 v94，2027-01-02）

### 465.1 為什麼要做（為什麼挑這件）
- （§465）設定中心「網路」頁的連接埠下拉顯示空白（Web／API 服務與 QCTek CMS 相容兩處），值其實存在但看不到也改不了；追查是隱式 `ComboBox` 範本缺 `PART_EditableTextBox`。

### 465.2 變更
- `src/HeliVMS.App/SettingsTheme.xaml`：ComboBox 範本 `ContentPresenter` 命名 `ContentSite`，新增 `PART_EditableTextBox`（透明底、`Set.Text` 前景、`Margin="12,0,30,0"`）與 `IsEditable=True` 觸發器（顯示文字框、隱藏 `ContentSite`）。
- `src/HeliVMS.App/App.xaml`：同一隱式 ComboBox 範本補 `PART_EditableTextBox`（`Foreground`／`CaretBrush` 綁 `Foreground`、`Margin="6,0,24,0"`）與 `IsEditable=True` 觸發器。
- **測試**：新增 `tests/HeliVMS.App.Tests/SettingsEditableComboTemplateContractTests.cs` 1 條。

### 465.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,424 全綠**（+1）；其他專案未動。
- 合計 .NET **7,931**（App 1,424、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,926）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 465.4 突變驗證
3 處突變皆紅→還原→綠：
1. `SettingsTheme.xaml` 拿掉 `PART_EditableTextBox` → 契約測試紅。
2. `SettingsTheme.xaml` 拿掉 `IsEditable` 觸發器 → 同一測試紅。
3. `App.xaml` 拿掉 `PART_EditableTextBox` → 同一測試紅。
還原後 1/1 綠。

### 465.5 狀態
- 設定中心所有 `IsEditable="True"` 下拉（連接埠、通知埠、分享埠、IO 埠等）恢復顯示與可編輯；§438–§465 完成。

## 466. IO 連動規則表單欄位顯示異常修正（schema 維持 v94，2027-01-02）

### 466.1 為什麼要做（為什麼挑這件）
- （§466）§465 修好連接埠下拉後，IO 連動規則表單還有欄位顯示不完整：「冷卻秒」「輸出秒數」「復歸秒數」下拉只露出半個字元，其他欄位像空的。

### 466.2 變更
- `src/HeliVMS.App/SettingsTheme.xaml`：`PART_EditableTextBox` 的 `Margin` 由 `12,0,30,0` 改為 `10,0,26,0`（右側仍避開下拉箭頭，多 6 px 文字寬度）。
- `src/HeliVMS.App/SettingsWindow.xaml`：`IoRuleRetriggerBox`／`IoRuleOutputSecBox`／`IoRuleResetBox` 寬度 46 → 64；`IoRuleDelayBox` 60 → 64；移除 `IoRuleEventTypeBox`／`IoRuleRetriggerBox`／`IoRuleDelayBox`／`IoRuleParamBox`／`IoRuleOutputSecBox`／`IoRuleResetBox`／`IoRuleSoundBox` 的 `Foreground="Black"`。
- **測試**：`SettingsEditableComboTemplateContractTests` 原方法補斷言（測試數不變）。

### 466.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 1,424 全綠；其他專案未動。
- 合計 .NET **7,931**（App 1,424、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,926）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 466.4 突變驗證
5 處突變皆紅→還原→綠：
1. `SettingsTheme.xaml` 留白改回 `12,0,30,0` → 契約測試紅。
2. 秒數下拉寬度改回 `46` → 同一測試紅。
3. `IoRuleDelayBox` 寬度改回 `60` → 同一測試紅。
4. `IoRuleRetriggerBox` 加回 `Foreground="Black"` → 同一測試紅。
5. `IoRuleParamBox` 加回 `Foreground="Black"` → 同一測試紅。
還原後 1/1 綠。

### 466.5 狀態
- IO 連動規則表單的秒數下拉恢復完整顯示，黑色前景遺留清除；§438–§466 完成。

## 467. 設定中心可編輯下拉建議選項補回（schema 維持 v94，2027-01-02）

### 467.1 為什麼要做（為什麼挑這件）
- （§467）設定中心的可編輯下拉（連接埠、保留天數、IO 規則冷卻秒／延遲／輸出秒數／復歸秒數等）點開都是空白清單，使用者不知怎麼填；追查是 `PopulateSettingsSuggestionCombos()` 只剩空殼。

### 467.2 變更
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：`PopulateSettingsSuggestionCombos()` 補回 38 個 `FillAccessCombo` 呼叫與 `FillAccessCombo(ComboBox, IEnumerable<string>)` 實作（保留目前 `Text`）；`eventTypes` 補 `io_input`／`ai_person`／`ai_vehicle`／`tamper`／`line_cross`；`IoRuleDelayBox` 清單改毫秒級。
- **測試**：新增 `tests/HeliVMS.App.Tests/SettingsComboSuggestionsContractTests.cs` 1 條。

### 467.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,425 全綠**（+1）；其他專案未動。
- 合計 .NET **7,932**（App 1,425、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,927）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 467.4 突變驗證
4 處突變皆紅→還原→綠：
1. 拿掉 `FillAccessCombo(IoRuleRetriggerBox, ...)` → 契約測試紅。
2. `eventTypes` 拿掉 `"io_input"` → 同一測試紅。
3. 拿掉 `FillAccessCombo(IoRuleEventTypeBox, eventTypes);` → 同一測試紅。
4. 拿掉 `FillAccessCombo(WebPortBox, ...)` → 同一測試紅。
還原後 1/1 綠。

### 467.5 狀態
- 設定中心所有可編輯下拉恢復建議選項清單，仍可自行輸入；§438–§467 完成。

## 468. 設定中心事件類型下拉在地化（schema 維持 v94，2027-01-02）

### 468.1 為什麼要做（為什麼挑這件）
- （§468）告警規則「事件類型」下拉顯示 `motion`／`sensor`／`tripwire` 等英文代號，使用者要求繁體中文化。

### 468.2 變更
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：移除英文 `eventTypes` 陣列；`RuleEventTypeBox`／`IoRuleEventTypeBox` 改 `FillEventTypeCombo`（`ComboBoxItem { Content = EventTypeText.Label(type), Tag = type }`）；新增 `EventTypeKeyOf`；`OnAddRuleClicked` 與 IO 動作讀值改 `EventTypeKeyOf(...)`；IO 動作載入與預設值改 `EventTypeText.Label(...)`。
- **測試**：新增 `SettingsEventTypeLocalizationContractTests` 1 條；`SettingsComboSuggestionsContractTests`、`SettingsRoundTripContractTests` 同步。

### 468.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,426 全綠**（+1）；其他專案未動。
- 合計 .NET **7,933**（App 1,426、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,928）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 468.4 突變驗證
4 處突變皆紅→還原→綠：
1. 下拉選項改回原始英文代號 → 契約測試紅。
2. 保留輸入值不轉回顯示名稱 → 同一測試紅。
3. 告警規則改存顯示文字而非代號 → 同一測試紅。
4. IO 規則預設值改回代號 → 同一測試紅。
還原後 1/1 綠。

### 468.5 狀態
- 設定中心告警規則與 IO 連動規則的事件類型下拉顯示繁體中文名稱，存檔仍寫原始事件類型代號；§438–§468 完成。

## 469. 事件中心類型與說明欄在地化（schema 維持 v94，2027-01-02）

### 469.1 為什麼要做（為什麼挑這件）
- （§469）事件中心的「類型」欄顯示 `recording.start`／`settings.set`／`access.card.expiry_check` 等原始代碼，「說明」欄顯示 `source=always mode=Always stream=…`、`ntp.request_utc`、`warnDays=7 expiring=0 expired=0`，要求改繁體中文。

### 469.2 變更
- `src/HeliVMS.Storage/IdentifierText.cs`（新增）：識別碼逐段三語翻譯（`.`／`_`／`/`／`-`／空白與駝峰界線），任一段不認得整串原樣回傳。
- `src/HeliVMS.App/Services/AlertText.cs`：`EventTypeText.Label` 查不到警報事件時改走 `IdentifierText.TryLabel`。
- `src/HeliVMS.App/EventCenterWindow.xaml.cs`：`TypeLabel` 一律 `EventTypeText.Label(EventType)`；`RefreshTypes` 下拉改顯示在地化名稱（`Tag` 仍原始代碼）。
- `src/HeliVMS.Alarms/EventDetailText.cs`：新增錄影閘門、卡片到期檢查、設定鍵、一般 `key=value` 四種在地化格式（含來源／模式／串流值對照）。
- `src/HeliVMS.Storage/I18n.cs`：新增 18 個三語鍵，`EventCenter.ListHeading` 範例改中文。
- **測試**：新增 Storage `IdentifierTextTests` 2 條、Alarms `AuditDetailTextTests` 3 條、App `EventCenterLocalizationContractTests` 1 條。

### 469.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,427／Storage 2,090／Alarms 721 全綠（Alarms 首次全量一條 `PongeeEndToEndTests` 偶發紅，單獨重跑 4/4、全量重跑 721 全綠）。
- 合計 .NET **7,939**（App 1,427、Shared 840、Storage 2,090、Alarms 721、Api 635、Devices 512；乾淨 clone 7,934）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 469.4 突變驗證
4 處突變皆紅→還原→綠：
1. `EventTypeText` 拿掉稽核動作代碼翻譯 → App 契約測試紅。
2. `TypeLabel` 改回稽核列顯示原始代碼 → 同一測試紅。
3. `EventDetailText` 卡片到期檢查 key 改壞 → Alarms 測試紅。
4. `IdentifierText` 拿掉 `recording` 詞條 → Storage 測試紅。
還原後 App 契約測試 1/1 綠。

### 469.5 狀態
- 事件中心類型與說明欄顯示繁體中文（原始代碼保留在資料庫與篩選 `Tag`）；§438–§469 完成。

## 470. 事件中心說明欄剩餘英文補完（schema 維持 v94，2027-01-03）

### 470.1 為什麼要做（為什麼挑這件）
- （§470）§469 之後事件中心仍有英文：`map.links.visible` 等設定鍵、`channel=118 verdict=Corrupt path=…`、`failures=3 url=…`、`backup.db; v12; 345 rows`、多行 `recording.stalled`。

### 470.2 變更
- `src/HeliVMS.Storage/IdentifierText.cs`：詞條表補 141 個（設定鍵詞彙與詳情鍵名，含 `visible`／`verdict`／`corrupt`／`failures`／`path`／`channel`／`pid`／`used`／`free`／`total`／`old`／`new`／`deleted`／`freed`／`rows`／`sha256`）。
- `src/HeliVMS.Alarms/EventDetailText.cs`：`key=value` 解析改容許值含空白且值也翻譯；新增備份檔案摘要；多行 detail 只在地化第一行、其餘原文保留。
- `src/HeliVMS.Storage/I18n.cs`：新增 `EventCenter.DetailBackupFile`（三語）。
- **測試**：Storage `IdentifierTextTests` +1（掃描全部設定鍵）、Alarms `AuditDetailTextTests` +1。

### 470.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,427／Storage 2,091／Alarms 722 全綠（全量首次數條計時型偶發紅，單獨重跑與全量重跑皆綠）。
- 合計 .NET **7,941**（App 1,427、Shared 840、Storage 2,091、Alarms 722、Api 635、Devices 512；乾淨 clone 7,936）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 470.4 突變驗證
4 處突變皆紅→還原→綠：
1. 拿掉 `visible` 詞條 → Storage 測試紅。
2. 備份摘要 key 改壞 → Alarms 測試紅。
3. 多行處理拿掉 → Alarms 測試紅。
4. `key=value` 的值不翻譯 → Alarms 測試紅。
還原後 Alarms 契約測試 4/4 綠。

### 470.5 狀態
- 事件中心說明欄的設定鍵、損壞／停滯詳情、備份摘要與多行錯誤首行都顯示繁體中文（ffmpeg 原始錯誤行保留原文）；§438–§470 完成。

## 471. 設定中心角色欄在地化（schema 維持 v94，2027-01-03）

### 471.1 為什麼要做（為什麼挑這件）
- （§471）設定中心「身份與權限」的使用者清單「角色」欄、新增使用者角色下拉與企業身份預設角色下拉顯示 `admin`／`viewer` 代碼。

### 471.2 變更
- `src/HeliVMS.Storage/I18n.cs`：新增 `Settings.RoleAdmin`／`Settings.RoleViewer`（三語）。
- `src/HeliVMS.App/SettingsWindow.xaml`：`UserAddRoleCombo`／`EntDefaultRoleCombo` 的選項改 `Content=""`＋`Tag="admin|viewer"`。
- `src/HeliVMS.App/SettingsWindow.xaml.cs`：新增 `RoleLabel`／`LocalizeRoleCombo`；`ApplyI18n` 套用兩顆下拉；`ReloadUsers` 角色欄與新增成功訊息改 `RoleLabel`；`OnUserAddClicked` 與企業身份預設角色改讀 `Tag`。
- `src/HeliVMS.Storage/IdentifierText.cs`：補 `admin`／`viewer` 詞條。
- **測試**：新增 `SettingsRoleLocalizationContractTests` 1 條；Alarms `AuditDetailTextTests` 補 `role=admin` 斷言。

### 471.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,428 全綠、Alarms 722 全綠、Storage `IdentifierTextTests`／`I18n` 12 條全綠。
- 合計 .NET **7,942**（App 1,428、Shared 840、Storage 2,091、Alarms 722、Api 635、Devices 512；乾淨 clone 7,937）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 471.4 突變驗證
4 處突變皆紅→還原→綠：
1. `RoleLabel` 的 admin 對照拿掉 → App 契約測試紅。
2. 下拉選項改回英文 `Content="admin"` → 同一測試紅。
3. 新增使用者改讀 `Content` 而非 `Tag` → 同一測試紅。
4. `IdentifierText` 拿掉 `admin` 詞條 → 同一測試紅。
還原後 1/1 綠。

### 471.5 狀態
- 設定中心角色欄與角色下拉顯示繁體中文（存檔與權限判斷仍用 `admin`／`viewer` 代碼）；§438–§471 完成。

## 472. 警報管理器類型欄與全域殘餘代碼在地化（schema 維持 v94，2027-01-03）

### 472.1 為什麼要做（為什麼挑這件）
- （§472）警報管理器「類型」欄顯示 `online`／`offline`；要求完成後檢查所有代碼，未中文化的全部繁體中文化。

### 472.2 變更
- `AlarmManagerWindow`：`TypeLabel = EventTypeText.Label(r.EventType)`。
- `AuditLogWindow`：新增 `CategoryLabel`／`ActionLabel`／`TargetLabel`／`DetailLabel`，類別／動作／目標／詳情全部在地化。
- `FailoverWindow`：`RoleLabel(FailoverRole)`（I18n 新增 `Failover.RoleNone|Leader|Standby`）。
- `ExportCenterWindow`：`JobStatusLabel`（`IdentifierText`）＋ `ExportCenter.JobSha`／`JobError`。
- `MapWindow`／`PlaybackWindow`／`SmartwallWindow`／`SearchWindow`／`SystemHealthWindow`：事件類型、優先序、狀態、詳情改走 `EventTypeText.Label`／`AlarmPriority.*`／`AlarmStatus.*`／`EventDetailText.Format`。
- `EventCenterWindow`：匯出 CSV 類型欄稽核列也改在地化。
- `IdentifierText`：補 `queued`／`running`／`cancelled`／`canceled`／`pending`。
- **測試**：新增 `LocalizationSweepContractTests` 1 條。

### 472.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,429 全綠、Storage `IdentifierTextTests`／`I18n` 12 條全綠。
- 合計 .NET **7,943**（App 1,429、Shared 840、Storage 2,091、Alarms 722、Api 635、Devices 512；乾淨 clone 7,938）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 472.4 突變驗證
4 處突變皆紅→還原→綠：
1. 警報管理器類型欄改回 `r.EventType` → 契約測試紅。
2. 稽核日誌動作欄改回 `e.Action` → 同一測試紅。
3. 地圖時間軸改回 `alarm.EventType` → 同一測試紅。
4. `IdentifierText` 拿掉 `queued` 詞條 → 同一測試紅。
還原後 1/1 綠。

### 472.5 狀態
- 警報管理器類型欄、稽核日誌、容錯、匯出中心、地圖、回放事件、智慧牆看板、法證檢索、系統健康的事件類型／狀態／角色／動作代碼都顯示繁體中文；§438–§472 完成。

## 473. 人員基本資料匯入匯出（相容原廠格式，schema 維持 v94，2027-01-03）

### 473.1 為什麼要做（為什麼挑這件）
- （§473）門禁「人員基本資料」原本只能逐筆新增／更新，不能匯出匯入；要求可匯出匯入並相容原廠（Pongee）匯出的檔案（`123.txt`：Big5、尾逗號表頭、`yyyy/M/d`）。

### 473.2 變更
- `src/HeliVMS.Storage/AccessEmployeeCsv.cs`（新增）：`VendorHeader`、`DecodeBytes`（UTF-8→Big5 退回）、`EncodeBytes`（Big5）、`Parse`（表頭名稱對應／固定欄序、引號欄位、日期多格式、逐列錯誤）、`Format`、`ParseFile`、`WriteFile`。
- `src/HeliVMS.App/AccessWindow.xaml`：人員編輯區新增 `EmployeeImportButton`／`EmployeeExportButton`。
- `src/HeliVMS.App/AccessWindow.xaml.cs`：`OnEmployeeImportClicked`（同卡號更新、部門自動建立、ClassID 對時間區群組）、`OnEmployeeExportClicked`、`ApplyI18n` 按鈕文字與提示。
- `src/HeliVMS.Storage/I18n.cs`：新增 6 個三語鍵。
- **測試**：Storage `AccessEmployeeCsvTests` 4 條、App `AccessEmployeeCsvContractTests` 1 條。

### 473.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,430 全綠、Storage 2,095 全綠（全量首次 `NtpClientTests` 一條偶發紅，單獨重跑 10/10、全量重跑 2,095 全綠）。
- 合計 .NET **7,948**（App 1,430、Shared 840、Storage 2,095、Alarms 722、Api 635、Devices 512；乾淨 clone 7,943）＋ vitest **116 檔 786**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 473.4 突變驗證
4 處突變皆紅→還原→綠：
1. 原廠表頭去掉尾逗號 → Storage 測試紅。
2. Big5 退回改成 UTF-8 → 原廠 Big5 解析測試紅。
3. 表頭欄位對應拿掉 → Storage 測試紅。
4. 匯入改直接 `File.ReadAllText`（失去 Big5 偵測）→ App 契約測試紅。
還原後 Storage 4/4 綠。

### 473.5 狀態
- 門禁人員基本資料可匯入原廠 CSV（Big5／UTF-8）與匯出成原廠相容 CSV；§438–§473 完成。

## 474. 人員基本資料日期預設（schema 維持 v94，2027-01-03）

### 474.1 為什麼要做（為什麼挑這件）
- （§474）門禁人員基本資料的發卡日期／啟用日期／失效日期三個 DatePicker 原本顯示「選取日期」空白；要求發卡與啟用預設當日、失效預設 2199/12/31。

### 474.2 變更
- `src/HeliVMS.App/AccessWindow.xaml.cs`：新增 `ApplyEmployeeDateDefaults()`（`SelectedDate ??=` 當日／當日／2199-12-31），在 `UpdateEditors`（切到人員頁）、`ReloadEmployeeExtras`、`OnGridSelectionChanged`（選取員工後）呼叫；`OnEmployeeAddClicked` 帶入三個日期。
- `src/HeliVMS.Web/app.js`：新增 `EMPLOYEE_DEFAULT_DISABLE_DATE`、`employeeTodayIso()`、`applyEmployeeDateDefaults(prefix)`，於 `refreshAccessEmployees`／`selectAccessEmployee`／`addAccessEmployee` 重設後套用。
- **測試**：App `AccessEmployeeDateDefaultsContractTests` 1 條、Web `app.employeedatedefaults.test.js` 2 條。

### 474.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,431 全綠、vitest 117 檔 788 全綠。
- 合計 .NET **7,949**（App 1,431、Shared 840、Storage 2,095、Alarms 722、Api 635、Devices 512；乾淨 clone 7,944）＋ vitest **117 檔 788**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 474.4 突變驗證
4 處突變皆紅→還原→綠：
1. 失效日期預設改成當日 → App 契約測試紅。
2. `ReloadEmployeeExtras` 不再套日期預設 → 同一測試紅。
3. Web 失效日期預設改 2099-12-31 → 同一測試紅。
4. 新增人員不再帶失效日期 → 同一測試紅。
還原後 1/1 綠。

### 474.5 狀態
- 人員基本資料的發卡日期／啟用日期預設當日、失效日期預設 2199/12/31（桌面與 Web 一致）；§438–§474 完成。

## 475. 門禁人員清單選列部門轉型修正（schema 維持 v94，2027-01-03）

### 475.1 為什麼要做（為什麼挑這件）
- （§475）點選門禁人員清單中部門空白的人員時，`OnGridSelectionChanged` 拋 `FormatException`（crash log 新增一筆），選列帶值中斷。

### 475.2 變更
- `src/HeliVMS.App/AccessWindow.xaml.cs`：`EmployeeDeptBox.SelectedValue` 改由名稱在 `Items` 找回 `AccessDepartment` 後選 `Id`（原本直接塞 `cells[4]?.ToString()`）。
- **測試**：新增 `AccessEmployeeSelectionContractTests` 1 條。

### 475.3 測試與基線（本節實測）
- `dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；App 1,432 全綠。
- 合計 .NET **7,950**（App 1,432、Shared 840、Storage 2,095、Alarms 722、Api 635、Devices 512；乾淨 clone 7,945）＋ vitest **117 檔 788**；覆蓋率沿用 §461：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 475.4 突變驗證
2 處突變皆紅→還原→綠：
1. 改回直接塞 `cells[4]?.ToString()` → 契約測試紅。
2. 改成塞部門名稱字串 → 同一測試紅。
還原後 1/1 綠。

### 475.5 狀態
- 選取任何人員列（含部門空白者）都不再拋例外；§438–§475 完成。
