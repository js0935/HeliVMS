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

### 仍待驗證（不靠猜）

- `ReadFileResponseQCV8001` 對 `block1 == 0` 的幀如何處理：若它只接受關鍵影格，
  §5-1 需要改成「關鍵影格之後立刻補 P 影格」的另一種節奏。
  在拿到反編譯結果前**不要**改 FRAM wire format。
- 是否需要 server 端固定深度（48）預讀池：目前 `FrameReader` 已有 `_ready` 佇列，
  但它是「READFILE 來了才讀一格 ffmpeg」，跨段換檔時仍會阻塞一次。
- 操作員目視：以上全部是程式碼／流量／反編譯證據，**不能代替目視**。
