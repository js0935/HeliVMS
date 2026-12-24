# 0-1 QCC 實機重現操作單：跳躍後定格（A1）

> 2026-12-15。這份是 `docs/REMAINING-WORK.md` §5 的 **0-1**：需要操作員在 QCC 實機上重現一次
> 「按播放→跳躍→定格」並把兩邊的日誌／封包抓回來。它同時解鎖 **1-10（A1 修法）**、**1-11（A4 讀取逾時）**
> 與 **2-5（遠端回放快取要不要做）**——沒有這批資料，三者都只能猜。

## 1. 目的（要回答的三個問題）

1. **按播放會崩潰重啟**是不是 OOM？（`20261214.err` 的 `Stop NVR 3: Player Crash`；2026-12-25 已由 `Crash.dmp` 回答：不是 OOM，崩潰的是 `QC_Playback.exe`，見 §9）
2. **跳躍後定格**能不能穩定重現？出現時 QCC 是「停送 `READFILE`」還是「送了但我們沒回 FRAM」？
3. **定格那一刻**，QCC 端日誌的最後一行是什麼？（已知 `access_remote.cpp(L:75) program fail!` 是 frame slot lock）

## 2. 前置（開工前先抄下來）

| 項目 | 怎麼拿 |
|---|---|
| QCC 版本 | QCC 說明→關於（截圖或抄版本號） |
| HeliVMS 版本／建置時刻 | NEMO 命令 `HELIVMS_BUILD` 的回覆（`OK <版本> <建置> <啟動>`）；或桌面系統匣提示 |
| 這一輪的設定 | 分割數（2×2／4×4）、幾路在播、每路解析度與碼率、`recording.segment_seconds` |
| QCC 那台的記憶體上限 | 工作管理員→`QC_Live.exe` 的尖峰記憶體（判 OOM 用） |
| 日誌位置 | HeliVMS：`%TEMP%\helivms-qctek-playback.log`（512 KB 滾動）＋`%TEMP%\helivms-qctek.log`；QCC：安裝目錄下 `*.err`／`*.log`（例：`20261214.err`） |

## 3. 步驟（一次 5 分鐘，全程記時間）

1. **開場**：啟動 QCC → 連上 HeliVMS 的 NEMO 埠（5170 或 Web 埠多工）→ 等目錄（CATALOG／MONTH_DATE）出現。
2. **多分割**：切成 4 分割（或現場出問題時用的那個分割數），每一格都點回放 → 播放。
   - 記錄：按下播放的**本地時間（精確到秒）**、每一格開始有畫面的時間。
3. **跳躍**（一次只做一種，各自記時間）：
   - (a) 同一段內往前拖 5 秒；(b) 往後拖 5 秒；
   - (c) 跨段（拖到下一段）；(d) 跨小時（拖到另一個小時）；(e) 拖到最右邊（live edge 附近）。
4. **等定格**：出現定格就**不要動**，等 2 分鐘（QCC 停止送 `READFILE` 的門檻是 >100 秒），記錄：
   - 定格那一格的畫面（截圖，含 OSD／進度條時間）；
   - 定格開始的本地時間；
   - 2 分鐘後那一格有沒有自己恢復。
5. **收工**：停止播放（或關 QCC），立刻把第 2 節的日誌檔複製出來（**不要**先重開 HeliVMS，滾動檔會被洗掉）。
6. **封包（做得到才做）**：在 HeliVMS 主機上用 Wireshark 過濾 `tcp.port==5170`（或實際 NEMO 埠），
   從按下播放前 10 秒錄到定格後 120 秒，存成 `qcc-a1-<日期>.pcapng`。

## 4. 成功重現的判準（任一成立就算重現）

| 訊號 | 出處 | 意思 |
|---|---|---|
| `PB #N … 0.0 幀/s 已送=… seek=… 重開=… 等=…ms` 連續兩分鐘 `0.0 幀/s` | `helivms-qctek-playback.log` | 這條回放連線沒有在送影格 |
| 同一個 `PB #N` 之後**沒有任何 `READFILE`**（日誌只有速率行） | 同上（`等=` 很大＝卡在 `ReadCommand`） | QCC 停止來拉（**不是**我們沒有影格可回） |
| `access_remote.cpp(L:75) program fail!` | QCC 端日誌 | frame slot lock（QCC 收到不該收的時序） |
| `Stop NVR 3: Player Crash` | QCC 的 `*.err` | 播放器自身崩潰（要對照第 2 節的尖峰記憶體判 OOM） |
| pcap 裡 `CLOSEFILE`／`READFILE` 停止或 `FRAM` 停止 | `qcc-a1-*.pcapng` | 封包層的「誰先停」 |

## 5. 送回來的資料清單

- [ ] `helivms-qctek-playback.log`（整份）＋`helivms-qctek.log`
- [ ] QCC 端日誌（`*.err`／`*.log`，含 `L:75` 那幾行）
- [ ] `qcc-a1-<日期>.pcapng`（有就給）
- [ ] 第 2 節的表格（版本、建置、分割數、解析度、尖峰記憶體）
- [ ] 每一種跳躍的時間戳與結果（定格／恢復／崩潰）

## 6. 日誌怎麼讀（免得白跑一趟）

`PB #<連線序號> <攝影機名稱> <fps> 幀/s 已送=<n> seek=<n> 重開=<n> 跳段=<n> 續讀=<n> 等=<ms> 做=<ms>`

- `fps=0` 且 `等=` 很大 → 卡在讀 QCC 的命令（QCC 沒送 `READFILE`）→ 查 QCC 端日誌。
- `fps=0` 且 `做=` 很大 → 命令有來、我們生不出影格（找段／ffmpeg／等 live edge）→ 查同檔的 `段基準`／`掛著這個 READFILE` 行。
- `seek=` 一直長 → QCC 在反覆跳（每個 `SEEKFILE` 都會重開來源）。
- `關閉` 行的「最後一格 HH:mm:ss.fff（N 秒前），最後命令=…」→ 定格那一刻 QCC 最後送的是什麼命令。

## 7. 不要做的事

- 不要在定格當下就重開 HeliVMS（滾動日誌會被新連線洗掉，`PB #N` 對不起來）。
- 不要同時改 QCC 的錄影設定或換分割數（一次只動一個變因，否則資料無法歸因）。
- 不要用「重開 QCC 就好了」收工：崩潰與否正是 0-1 要回答的問題之一。

## 8. 這批資料回來之後

| 結果 | 下一步 |
|---|---|
| QCC 停送 `READFILE`（`等=` 大）＋QCC 端 `L:75` | 1-10 修在 HeliVMS 這一端能做的部分（`FRAM` 時序／`block1`／關鍵影格對齊）；其餘交 QCC 端 |
| 我們沒有影格可回（`做=` 大） | 1-10 修在找段／live edge 等待路徑 |
| 只有 `Player Crash`、記憶體沒到上限 | 非 OOM → 1-10 需 QCC 端配合（記錄崩潰 dump 條件） |
| 重現不到 | 1-10 暫緩，先做 1-11（同一時段兩邊日誌比對讀取逾時） |
| HLS seek 等待以 manifest／片段重抓為主 | 2-5（遠端回放快取）才值得做；否則維持不做 |

## 9. 已由現有證據先回答的部分（2026-12-25）

> 本節不取代第 3 節操作員重現；只是把已經在機器上可查的兩個問題先釘死。完整技術紀錄見 `docs/QCC-LIVE-DIAGNOSIS.md` §9.21。

### 9.1 問題 1（Player Crash 是否 OOM）已有答案：不是 OOM，崩潰的是 `QC_Playback.exe`

- `C:\QCTek\QCC\log\Crash.dmp`（528,100,893 bytes）用 `python scripts/qcc-crash-dump-summary.py C:\QCTek\QCC\log\Crash.dmp` 讀出：
  - dump 時間 `2026-12-14T18:54:24Z`（本地 2026-12-15 02:54:24），與 `20261214.err` 第 735 行 `Stop NVR 3: Player Crash '18:54:33'` 吻合（QCC log 為 UTC）。
  - 程序 `QC_Playback.exe`（PID 14948），不是 `QC_Live.exe`。
  - 例外 `0xc0000005 EXCEPTION_ACCESS_VIOLATION`（write），fault address `0x000000b88db0e368`，RIP `kernel32.dll+0x65c25`（日期／時間轉換 helper 的 `mov word ptr [rdx], ax`）；`rdx` 是 caller 傳入的野指標。
  - 崩潰執行緒 25052 堆疊含 `kernel32` → `user32`／`comctl32` → `mfc140u` → `NVRPlayback.dll+0x1d608`／`+0xe376`／`+0xe330` → `QC_Playback.exe+0x78e4`／`+0x15666`。
  - `20261214.err` 全檔沒有 `Out of Memory`（0 次）；同段 `{Mem}` WorkingSet 約 527–529 MB、Physical 7.7–9 GB。這是 access violation，不是 OOM／`bad_alloc`。
- 仍需 QCC 端符號才能知道是哪個 UI 控制項的指標壞掉；HeliVMS 端無法修。操作員重現時若再看到 `Player Crash`，請一併保存 `QCC\log\Crash.dmp`（會被下一次覆蓋）與當時的 `*.err`。

### 9.2 A4 的候選樣本：QCC 對掛住的 READFILE 約 5.5 秒關線重試

- `%TEMP%\helivms-qctek-playback.log` 2026-12-17 14:05:45–14:07:26（本地）出現連續樣本：QCC `SEEKFILE` 到未來落點 → `READFILE` → HeliVMS 依 `TryHoldForLiveEdge` 掛著等（log 寫「最多 30.0 秒」）→ QCC 約 5.5 秒後關線 → 約 0.8 秒後以 +6 秒的新目標重開，重複十幾次（PB #10～#25；間隔 5.25–6.02 秒）。
- 同一時段 PB #12（攝影機02）正常每秒約 13 幀，被關的是攝影機03／02 的未來落點；所以不是所有連線都斷，是該條被掛住的連線被 QCC 放棄。
- 但 `QctekPlaybackSessionTests.等待上限蓋得住實測的內容落後加上一個GOP` 記錄 2026-12-14 08:59 那次 30 秒等待曾讓四路出第一格（最慢 35.9 秒）。兩個樣本情境未對齊，**先維持 30 秒預設**；請操作員重現時同時抄 QCC 版本、回放視窗路徑（`QC_Live` 內建或 `QC_Playback.exe`）與同一時段 QCC 日誌。
- 同 log 另有 PB #225（攝影機11）03:59:32 `等=272581ms`、PB #226 04:00:15 最後一格 100.7s 前且最後命令 `READFILE` 的樣本；這正是第 4 節要的「QCC 停拉或我們沒回」證據，但缺同時段 QCC 日誌，仍待 0-1 對照。
- 已修正（2026-12-25）：`TryHoldForLiveEdge` 與 pacing 等待改用 `Socket.Poll(SelectRead)＋Available==0` 偵測 FIN（原本只看 `DataAvailable`，FIN 不帶資料時會等到 30 秒）；新增測試 `掛著等內容時對端關閉會立刻結束而不是等滿上限`，修正前紅、修正後綠，突變驗證過。

### 9.3 操作員仍要做的

- 第 3 節的跳躍重現、目視與封包；第 5 節清單。
- 特別記下：這次崩潰的是 `QC_Playback.exe`（不是 `QC_Live.exe`），以及 5.5 秒關線樣本與 08:59 30 秒成功樣本的差異。
