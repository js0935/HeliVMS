# QCC 對 QCV8001 回放的實際行為（REA / Ghidra 反編譯 + golden pcap）

> 工具：`rea decompile-all C:\QCTek\QCC\bin_release\QC_Player.dll`（Ghidra 12.1.4，
> 516 個函式）、`rea decompile QC_IPCAM_Aver.dll`、
> `docs/qcc-qcv8001-golden.pcapng`（本機 loopback 真機抓包，23.9 MB）。
> 重現腳本：`scripts/rea-exports.py`、`scripts/pcapng-streams.py`、
> `scripts/qcc-golden-timing.py`、`scripts/qcc-golden-cmds.py`。

## 1. 呼叫鏈（由 PE 匯出表確定）

```
QCC.exe / QC_Playback.exe
 └ QC_RM_Player.dll  initial_remote_multi_player → QC_MultiPlayer / CQC_UnitPlayer
     └ QC_Player.dll  CQC_Player
         ├ loop_normal / loop_update         播放迴圈
         ├ PlayerRead / PlayerRead_Seek     讀格與跳轉
         ├ ReadAllChannels                  一次向所有通道各要一格
         ├ SendSyncNotice                   池有貨時通知播放執行緒
         ├ GetUntilEmpty / Get / GetStep    取格
         └ PlayerCache_Template             固定深度緩衝池
             ↓
        QC_IPCAM_Aver.dll  dvrProxy_pb
         ├ PlaybackAutuor / StartPlaybackRequest
         ├ ReadFile / SeekFile / CheckFileOpened
         ├ ProcessCallback → ReadFileResponse / ReadFileResponseQCV8001
         └ parserFileInfo(__PB_FILE_INFO)
             ↓
        DVR_NET_SDK.dll → TCP 到 QCV8001（HeliVMS 5171）
```

## 2. 反編譯得到的硬數字

| 函式 | 位址 | 結論 |
|---|---|---|
| `CQC_Player::GetPoolUnitLength` | `0x18000bf10` | **`return 0x30`** → 每通道預緩衝 **48 格** |
| `CQC_Player::PlayerRead` | `0x18000fe60` | `ResetAllChannels` 後連續呼叫 `ReadAllChannels`，`iVar2 < 0x3c`（最多 60 次），一有貨（`0 < iVar1`）就 return；全空才 `SendSyncNotice` |
| `CQC_Player::ReadAllChannels` | `0x180010360` | 走訪所有通道各呼叫一次 virtual `+0x28` 取格；任一通道還沒貨就 **`Sleep(100)`**，重試上限 `local_748 < 100`（10 秒）後 `Trace("timeout !!!")` |
| `CQC_Player::loop_normal` | `0x18000fbf0` | 狀態 4 且非速度 0xf 時呼叫 `CheckHourInfo` → `PlayerRead` |
| `CQC_Player::loop_update` | `0x18000fa80` | 重置牆鐘基準、`ResetAllChannels` + `ReadAllChannels`／`PlayerRead` |
| `CQC_Player::SendSyncNotice` | `0x180010630` | 用 `QC_VtmsLog::StartSearchTag` 與 virtual `+0x30` 通知各通道解碼器 |
| `CQC_MultiPlayer::CreatePlayerCache` | `0x18000e480` | 配置 `0x638` bytes 的 `PlayerCache`，含 `memset(…, 0, 0x200)` 與 `0x400` 兩塊 |

**含義**：QCC 的播放節奏是「pool 有貨就連續吐、空了才等」，且 **9 分割是同步的**——
任一通道慢了，整個 `ReadAllChannels` 就 `Sleep(100)`，畫面一起抖。
server 端必須讓每一條回放連線都能在 READFILE 到達時立刻交出一格，不能卡在
ffmpeg 的 stdout 讀取或跨段換檔。

## 3. golden pcap 的實際幀流（live 路徑）

`docs/qcc-qcv8001-golden.pcapng` 是 loopback（`linktype 0` BSD loopback，
前 4 bytes 是 AF 家族）、`127.0.0.1:80 ↔ 127.0.0.1:<ephemeral>`，
Client 送 `QCTEK_RM` 0x90-byte keepalive（每 ~265 ms 一筆），
server 主動推 FRAM。

| 量測 | 值 |
|---|---|
| 主連線 0（server→client） | 15,244,439 B / 113.87 s，**1,475 格 ≈ 13 fps** |
| FRAM 間隔 | min 0.04 ms、**p50 76.24 ms**、p90 126.32 ms、max 433.23 ms |
| FRAM 大小 | min/p50 **1,064 B**（P 影格）、p90 24,583 B、max 55,010 B |
| >5 KB（關鍵影格）比例 | **38.5%** |
| 狀態字 | 全部 `0x0000`，channel 全部 0 |
| 第二連線 | 7,343,752 B / 54.49 s，710 格 |

**注意：這份 pcap 裡完全沒有 `READFILE`／`OPENFILE`／`SEEKFILE`／`CLOSEFILE`。**
它是 `dvrProxy_live` 的即時影格流，不是 `dvrProxy_pb` 的回放協定。
因此它**不能**當作回放 FRAM wire format 的 golden 錨點（符合既有約束），
但足以證明 QCC 的 FRAM 解析器吃 **P 影格**（1,064 B 的小幀佔多數），
「只送關鍵影格」不是真機行為。

## 4. 本機錄影的關鍵影格密度

`ffprobe -select_streams v:0 -show_entries frame=pict_type`：
`攝影機02\20261202\09\seg-091505237.mp4` → **1,856 格中只有 13 個 I 影格**，
其餘 1,843 格是 P 影格。GOP ≈ 143 格 ≈ 11 秒。

回放若只挑關鍵影格，等於每 11–23 秒才送一張 → 操作員看到的「定格幻燈片」。

## 5. 對應 HeliVMS 的修正

| # | 修正 | 證據 |
|---|---|---|
| 1 | `QctekPlaybackSession.FrameReader.TryNext` 交出**每一格**（含 P 影格），只有跳轉後第一格由 `AlignToKeyframe` 對齊到帶 SPS/PPS 的關鍵影格 | 本文件 §3 §4；真檔端到端 probe：修前 15 s 2 格，修後 **179 格 / 12.4 s = 14.4 fps**、時戳間隔 p50 67 ms；`SEEKFILE 60000ms` → `-ss 70.107`、首格 `block1=46`、後續 149 個 P 影格 |
| 2 | `SegmentRecorder` 加牆鐘上限（`SegmentOverrunGrace` 30 s），避免 RTSP 停滯讓 `-t`（輸出時長）永不觸發、錄影永久停擺 | 2026-12-02 09:17Z 後 24 個 ffmpeg 卡 9+ 小時、索引最後 `final` 停在 09:15:40 |

### 已由反編譯確認：`block1 == 0` 的 P 影格會被正常接受

`QC_IPCAM_Aver.dll` 的 `dvrProxy_pb::ReadFileResponseQCV8001`（`0x180009090`）**直接呼叫**
`dvrProxy_live::readQCV8001frame`（`0x180007920`）——回放與 live 共用同一個 FRAM 解析器：

```c
iVar2 = dvrProxy_live::readQCV8001frame(this, param_1, param_2, &local_res20);
switch (iVar2) {
case 0:      break;                    // 成功收到一格
case -200:   /* NO DATA，清 pending */ ...
case -100:   /* failed head */       ...
case -2/-3:  FailProcessPb(...);      ...
case -1:     FailProcessPb(...);      ...
}
// 其餘（含 iVar2 > 0 的資料幀）走 default：回呼上層、清 pending
```

`readQCV8001frame` 讀滿 `0x40`（8B FRAM header + 0x38 media header）後：

- `*plVar8 == 0x4d415246`（`"FRAM"`）才繼續，否則 `failed head` → `-100`
- `status != 0`（header bytes 6–7）時只回 8 bytes 狀態幀
- `status == 0` 時以 `sizeVideo`（`+0x08`）、`sizeBlock1`（`+0x0c`）、
  `sizeBlock2`（`+0x10`）重算指標；`sizeBlock1 == 0` 時**只是跳過設定 block1 指標**，
  仍繼續處理 `sizeBlock2`/`sizeVideo` 並 `return iVar6`

→ **沒有任何「非關鍵影格就丟棄或斷線」的分支。** 舊註解裡「QCC 收到 P-frame 會直接斷線」
只適用於**跳轉後第一格**：缺 SPS/PPS 時解碼器無法 prime，那是另一條路徑。
`QctekPlaybackSession.AlignToKeyframe` 保留這個不變量，其後照送每一格，與真機一致。

### 仍待驗證（不靠猜）

- 是否需要 server 端固定深度（48）預讀池：目前 `FrameReader` 已有 `_ready` 佇列，
  但它是「READFILE 來了才讀一格 ffmpeg」，跨段換檔時仍會阻塞一次。
- `ReadAllChannels` 的 `Sleep(100)` × 100 代表任一通道慢了整個 9 分割一起抖；
  server 端 12 條回放連線的供格延遲是否對齊，需要操作員目視或逐連線時間量測。
- 操作員目視：以上全部是程式碼／流量／反編譯證據，**不能代替目視**。
- **執行中的 5171 host 仍載入 2026-11-30 的舊 DLL**：所有修正必須部署並重啟
  `HeliVMS.App.exe` 才會生效（見 `docs/SESSION_RESUME.md` 第 110 條）。

## 6. 2026-12-03 實測：回放全鏈在真 QCC 上打通（含 `multi_player.cpp(L:85)` 的真正身分）

### 6.1 `multi_player.cpp(L:85)` 不是伺服器問題——先看 QCC 有沒有送出回放命令

12-03 上午一次實驗出現 **17,751 筆** `CQC_MultiPlayer::CreatePlayer`（`multi_player.cpp(L:85)`）
以 ~9.4/s 連刷 39 分鐘，最後 `Stop NVR 3: Player Crash`。同時段
`helivms-qctek-playback.log` / `helivms-qctek.log` **完全沒有** OPENSESECOND/OPENFILE/SEEKFILE——
QCC 根本沒跟我們要過回放。REA（Ghidra 12.1.4，QC_Player.dll `7aadddf2…`、
QC_RM_Player.dll `34b5582a…`）把這條路徑釘死：

```
CQC_MultiPlayer::CreatePlayer (0x18000dd00)
  ├ 等狀態 1→2（Sleep(100)）；狀態非 2 → L:70
  └ 掃 slots（每格 32B，狀態 0=空/1=認領中/2=使用中）
     ├ 認領空格 → 虛擬 vtable+0x58 = CreateUnitPlay
     │    ├ QC_Player.dll 基底版 (0x18000e2d0)：PlayerCache(+0x50)==0 → null
     │    │   或 CQC_Player::Initial 失敗（ch>=0x81 / cache==0 / Access 配置失敗）
     │    └ RemoteMultiPlayer 覆寫 = QC_RM_Player.dll FUN_180009cc0：
     │         逐通道 GetDeviceInfoBySerial；型別碼 ∈ [0x68..0x6c]（HR/Hunt/AVerEP/Deep/AVTh）
     │         全部命中且至少一個 → AHD_Player；否則（含 0x65 Aver＝QCV8001）→ QC_RemotePlayer
     └ 沒有空格或工廠回 null → Error(L:85, "program fail!") → return null
```

- 該次風暴的呼叫者是 QCC 自己（無伺服器資料仍以 10Hz 呼叫 CreatePlayer），
  觸發動作是**在未選攝影機／時間仍是 00:00 的狀態下按了播放**。
- 判讀規則：**看到 L:85 連刷，先比對 `helivms-qctek-playback.log` 有沒有同時段的
  OPENSESECOND/OPENFILE**；沒有就是 QCC 端 UI 狀態問題，不要去查伺服器線路。
- `access_remote.cpp(L:75)` 與 L:85 不同：它出現在回放已開始、pre-roll 首格
  prime 嘗試前後，少量（個位數）屬正常，連刷才是「無法 prime」。

### 6.2 自動化操作 QCC 回放視窗的可行程序（12-03 13:19 成功全程）

前置檢查不變：`C:\QCTek\QCC\log\<date>.err` 尾端 5000 行無
`Out of Memory!`／`Stop NVR 3: ShellStartPage`／`CheckMemoryFail`。

1. **裝置選擇靠登錄值，不要點 UI**：
   `HKCU:\Software\QCTek\QCC\UsageHabit\Player` 的 `PB_DEVICE=5`
   （127.0.0.1:5171 在裝置清單的索引；日期對話框的 1006 combo 會直接帶入）。
2. WMI detached 啟動 `C:\QCTek\QCC\bin_release\QCC.exe`；主視窗是
   **QC_Live.exe 的** `QC_CMS_Class`，點它的 child **33011（錄影回放）**，
   QC_Playback.exe 與日期對話框（`#32770`，含 combo 1006）會一起出現。
3. **按鈕一律用 `PostMessage(BM_CLICK=0x00F5)`，不要用滑鼠**：
   QC_CMS 與 QC_CMS_Play 都是全螢幕 top-level，滑鼠點擊落在
   `WindowFromPoint` 回傳的那個視窗上——日期對話框經常被蓋住，
   滑鼠點擊會無聲地落到別的視窗（12-03 上午就是這樣全部落空）。
   - 錄影回放視窗的 33341（選擇回放日期/時間）→ 重開日期對話框。
   - 日期對話框的 1001（播放）→ 開始回放並關閉對話框。
4. **在時間軸上選時間**（對話框 child 1003，owner-drawn Static）：
   - 先把 `QC_CMS_Play_Class` 移到螢幕外（`SetWindowPos -2500`），
     用 `WindowFromPoint` **驗證**目標點現在回傳 1003，再送真實滑鼠點擊，點完移回。
   - 座標每個 session 都要用 `GetWindowRect` 重算，並以截圖驗證（`PrintWindow`
     對這個 owner-drawn UI 只出黑底，要用 `CopyFromScreen`）。
   - 時間軸結構（1582×1342 對話框，12-03 實測）：~38–40px 一列的水平格線共 17 列，
     **實心藍色區塊＝錄影資料**（11 列＝11 台攝影機）；點在藍色區塊內 →
     QCC 以該段起點開回放（實測點在 12:00 段內 → OPENSESECOND 小時=12）。
   - 對話框只在按播放前存在；播放開始後 33341 可再開一個新的。
5. 回放視窗控制項 id 與行為見 `AGENTS.md`；33341＝選擇回放日期/時間。

### 6.3 成功輪的證據（12-03 13:19–13:24，HeliVMS build 8262d08 之後）

- `OPENSESECOND 12 2026 12 3 12`（小時欄=12，本地 12:00）之後連續
  `SEEKFILE`：playhead 12:00:10 → 12:00:46 → 12:00:52 → 12:01:17/12:01:46，
  **內容時間持續前進**（0.3–0.4× 牆鐘，與 11-29 工作輪的 READFILE/FRAM 比例一致）。
- `PB → FRAM` 覆蓋 **ch1–ch11 全部 11 路**；首格 `b1=46`（SPS/PPS+IDR），
  後續 `b1=0` P 影格連續送出（85660c8 的行為在真 QCC 上成立）。
- `NO DATA`=0、`L:536`=0、`Player Crash`=0；僅啟動時 3 筆 `L:75`（首格 prime 嘗試）。
- 節奏原先由 QCC 的 READFILE 決定（~20/s 全局、每路 ~2–2.5 AU/s）；`FrameReader`
  每次 READFILE 交出一格。**2026-12-17 修正**：縮小轉碼（`qctek.playback_max_height>0`）
  拿掉 `-re` 之後單路被 QCC 全速拉取（`PB #7/#8` 172.5／145.8 幀/秒、5 秒 864 格、內容
  推進 112 秒 ≈22×），所以伺服器端改為依錄影時刻相對錨點 pacing（`QctekPlaybackPacer`）：
  每輪第一格記 `(牆鐘, 影格時刻)`，初始領先 3 秒（＝QCC `PlayerCache` 的 48 格，先填滿
  預緩衝池，與 §2 的 pool 行為一致），之後以 1× 放行；SEEKFILE 正常重置／換段／續讀
  重置錨點；單格等待上限 5 秒並重錨，等待中每 50ms 檢查 `DataAvailable` 讓
  CLOSEFILE／SEEKFILE 可打斷（未送出的格 `PushBack`）。
- 快照：`%TEMP%\opencode\qcc-playback-success-132427\`（playback.log + qcc err）。

### 6.4 仍待驗證

- 操作員目視 11 路畫面是否「持續、流暢」——日誌不能代替目視；0.3–0.4× 的
  內容推進速率是否可接受，由操作員判斷。
- 跨段（12:00–12:10 → 12:10–12:20）的長時間連續播放未在本次觀察窗內完成。

## 7. 停滯的 tmp 列不得用「現在」合成段尾（2026-12-17）

### 7.1 事實

- 2026-12-17 現場索引殘留兩筆早已停止成長的 `status='tmp'` 列：ch02 `id=70595`
  `seg-061004`、ch03 `id=70600` `seg-061009`；對應 `.tmp` 檔的 mtime 分別停在
  06:15:04／06:15:14，之後數小時沒有再寫入（行程中途死亡留下的列，不是正在錄的段）。
- `QctekCompatHost.AppendTemporarySegments` 把每一筆可播 tmp 的段尾都合成 `nowUtc`
  （`var end = nowUtc > tmp.StartUtc ? nowUtc : tmp.StartUtc.AddSeconds(1);`），
  於是這筆 06:10 的舊 tmp 在 10:00 仍宣稱覆蓋到「現在」。
- `FindSegmentCovering`／`FindSegmentFrom` 對 `SegmentsBetween` 的結果取
  `FirstOrDefault`；`ListTemporary(64)` 由舊至新排列，舊 tmp 排在真正正在錄的新 tmp
  前面。當下段尚未 final（`ListPlayableByRange` 只回 final）時，兩筆都「覆蓋現在」，
  先命中的就是 06:10 的舊檔——QCC 回放當下時段會播到幾小時前的內容，日誌乾淨。

### 7.2 設計

- tmp 的段尾不再直接等於 `nowUtc`，改由 `QctekPlaybackSegmentVisibility.ResolveTemporaryEnd(startUtc, lastWriteUtc, nowUtc)`
  唯一計算：以可播檔（`.tmp` 優先，rename 完成讀正式檔）的 `LastWriteTimeUtc`
  加寬限 `TemporaryWriteGraceSeconds`（360 秒）為段尾，並夾在 `nowUtc` 以下；
  至少保留一秒（與舊行為一致，讓剛起步的 tmp 仍能成立 covering）。
- 360 秒的上界不是猜的：ffmpeg 的片段要等關鍵影格才落地，現場量到的內容落後
  10–21 秒、停滯段硬砍上限是 330 秒；寬限必須蓋過兩者，才不會讓「還活著但正在
  停滯」的段在當下查詢時消失。同時 6 分鐘遠小於到後續段的小時級距離，06:15 停止
  成長的舊 tmp 最晚 06:21 就退出 coverage，不可能在 10:00 蓋掉真正的段。
- 讀不到 mtime（stat 失敗）時退回舊行為（段尾＝`nowUtc`）：live 可播優先於清理，
  而且 stat 失敗時無從判斷新舊。
- `FindSegmentCovering`／`FindSegmentFrom` 不必另加規則：它們吃的是同一份
  `SegmentRecord.EndUtc`，段尾修正後舊 tmp 自然不再涵蓋後來的時刻；final 仍排在
  tmp 之前，正常時段不受影響。

### 7.3 守門

- 行為測試（`QctekPlaybackSegmentVisibilityTests`）：正在寫的 tmp（mtime≈now）
  段尾仍等於 now；mtime 停在數小時前的舊 tmp 段尾是 mtime＋寬限而不是 now；
  讀不到 mtime 時退回 now；剛起步的 tmp 至少一秒。
- 契約測試（`QctekCompatContractTests`）：宿主必須取 `LastWriteTimeUtc` 並呼叫
  `ResolveTemporaryEnd`，不得再出現以 `nowUtc` 直接當段尾的舊寫法。
- 突變驗證：把 `ResolveTemporaryEnd` 改回直接回 `nowUtc` → Shared 測試紅；
  把宿主的段尾改回 `nowUtc` → App 契約紅；各自還原 touch 後重建全綠。
