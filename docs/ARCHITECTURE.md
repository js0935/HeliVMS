---
軟體屬名：禾秝軟體開發團隊
代碼撰寫：洪俊士
版本：v1.0.0
---

# HeliVms — 32 路 NVR/VMS 系統架構規劃

> 目標：Windows 桌面應用，同時管理、監看、錄製最多 32 路 IP 攝影機（RTSP/ONVIF），
> 具備即時監看、時間軸回放、排程錄影、警報通知。
> 本規劃參考 GitHub 開源實作之驗證技術（出處另列於文末）。

---

## 0. 核心範圍與優先序

**第一優先（核心路徑，直接決定產品成敗）：**
1. **即時監看** — 32 路同時順暢監看、低延遲、分屏切換、單路放大、狀態指示
2. **錄影與回放** — 區段錄影不間斷、時間軸順滑拖拽、跨區段無縫回放、倍速/逐幀

**第二優先（基礎支撐，核心路徑必須具備的底層）：**
- 每路獨立拉流/解碼管道（現行實作為每路一個 ffmpeg 行程，見 §1）、RTSP 斷線重連、SQLite 索引
- ✅ **硬體解碼已接上產品路徑（opt-in；含自動偵測與軟解退回，M287，見 §1／§13）**

**後期擴充（模組化導入，不影響第一版核心閉環）：**
- **AI 辨識（§5）**：L0 運動偵測（預設）、L1 物件偵測（ONNX CPU，漏斗 32 路）、
  L2 車牌/人臉（選購、法遵預設關閉）、排程/motion 錄影規則、通知推播、
  ONVIF 探索與 PTZ、雙流錄影、事件中心、匯出。
  推理抽象層與事件引擎介面已在架構中預留，可增量導入。

> 開發順序以此為據：先把「看得順、錄得穩、回得順」閉環做到極致，再談擴充。

---

## 1. 技術棧總覽

| 層級 | 技術 | 現況（對照程式碼，2026-10） | 選用理由 |
|---|---|---|---|
| 語言/平台 | C# / **.NET 10** | ✅ 已實作。`net10.0` 為主，`net10.0-windows` 僅 WPF App 與部分工具 | 平台原生、多執行緒成熟 |
| 主要 UI | **Web SPA**（`src/HeliVMS.Web`，零 runtime npm 相依的 ES modules） | ✅ 已實作。由 `HeliVMS.WebApi` 提供，CSP `default-src 'self'` | 免安裝、跨平台、免外掛 |
| 桌面 UI | WPF（`HeliVMS.App`，30 個視窗） | ✅ 已實作。**未使用 MVVM 套件**，是 code-behind + `WriteableBitmap` | 現場調校/除錯用 |
| 多媒體核心 | **外部 ffmpeg 行程**（`Process.Start` + 管線） | ✅ 已實作。`RtspClient`、`LivePublisher`、`SegmentRecorder`、`StreamProbe` 全部 spawn 行程 | 不綁 ffmpeg ABI，ffmpeg 可獨立升級 |
| 桌面即時渲染 | ffmpeg `-f rawvideo -pix_fmt bgr24` → WPF `WriteableBitmap` | ✅ 已實作。**非 libmpv**（專案從未引用 Mpv.NET/libmpv） | 不引入第二套播放核心 |
| 瀏覽器即時播放 | **WebRTC / WHEP**（SIPSorcery `RtpIngest` + `WhepPeer`） | ✅ 已實作（M244）。H.264 RTP 轉發瀏覽器，低延遲、可同時多 viewer | 免外掛、免 plugin |
| 瀏覽器回放 | **MSE**（`playlist.m3u8` + fmp4 區段） | ✅ 已實作 | 純前端、零外掛 |
| 索引資料庫 | SQLite + `Microsoft.Data.Sqlite` 10.0.12 | ✅ 已實作（47 張表） | 零部署、單檔、適合錄影索引 |
| 設備通訊 | **自寫 ONVIF**（`HeliVMS.Devices/OnvifDeviceService.cs` 等） | ✅ 已實作。**非 `onvif` NuGet**（該套件從未引用） | 只需 WS-Discovery＋Profile S，不引入整包相依 |
| 運動偵測 | 自訂幀差比較（`Alarms/FrameDifferenceMotionDetector.cs`） | ✅ 已實作。在已降頻的串流上運算 | 避免 32 路全解析度分析 |
| AI 推論 | `Microsoft.ML.OnnxRuntime` 1.30.0（CPU） | ✅ 已實作（`OnnxRuntimeCpuEngine`） | CPU 即可跑，不綁 GPU |

> **⚠ 本表與程式碼的落差，別照舊設計文件做決策：**
>
> - **硬體解碼為 opt-in、預設關閉。** `RtspClient` 可帶 `-hwaccel`，值來自設定鍵 `decode.hwaccel`
>   （空／`off`／`none`／`false`／`0` 表停用；見 §3.3 D4）。預設停用是因為在沒有對應 GPU/DLL 的機器上
>   硬解會「連得上卻沒畫面」且日誌乾淨。**現已加上安全網（M287）**：啟用前先用
>   `FfmpegHwAccel.ProbeCached` 跑一次 `ffmpeg -hwaccels`，本機不支援該加速方式就自動剝除；
>   真的帶上去卻一幀都沒出，也會自動退回軟解一段冷卻時間（見 §3.3 D4）。原 `Tools/HeliVMS.Decoder`
>   的 D3D11VA/CUDA/QSV/DXVA2 自動偵測與命名管線已於 2026-11-08 隨 `Tools/` 整批移除（`d23b80a`），
>   產品端解碼一律走 `RtspClient`／`PlaybackSession` 的 ffmpeg 行程。
> - 因此「每路獨立解碼管道」目前的實際做法是「每路一個 ffmpeg 行程」，32 路 = 32 個 ffmpeg。
>   這在 CPU 上可行但吃資源，是後續效能优化的主要目標。
> - 曾列於本表的 `Sdcb.FFmpeg` bindings、`libmpv`/`Mpv.NET`、`onvif` NuGet、
>   `CommunityToolkit.Mvvm` **皆未採用**，請勿當成既有資產引用。

### 1.1 關鍵設計決策（借鏡已驗證專案）

**D1 — 錄影走「直接封裝、不重新編碼」**
> 借鏡 Moonfire NVR / FFmpeg `segment` muxer / rtsp-record。
> 32 路錄影時僅做 `-c copy`，把攝影機原始 H.264/H.265 bitstream 切成固定時長區段寫入磁碟，
> CPU 幾乎零負擔（Moonfire 在 Raspberry Pi 2 上可同時錄 6 路 1080p/30fps 且 CPU < 10%）。
> 此為 32 路錄影可行的根基，不可改為軟體編碼後儲存。

**D2 — 錄影與監看解耦**
> 監看只影響「要不要解碼」，錄影永遠獨立運作。監看關閉不中斷錄影。
> 借鏡 Frigate 的 `record` 與 `detect` 分離概念。

**D3 — 每路一條獨立處理管道**
> 單路故障（斷流/重新連線/解碼錯誤）不得影響其他 31 路。
> 每路 = 獨立的 `ChannelSession`（拉流 + 錄影 + 可選解碼巡迴）。

**D4 — 硬體解碼給「即時監看與回放」**（✅ opt-in、預設關閉，含自動偵測與軟解退回）
> 目標為 NVDEC (CUDA) 或 Intel QSV 解碼。**現況：`RtspClient` 支援在 `-i` 前插入
> `-hwaccel <值>`；值由設定鍵 `decode.hwaccel`（設定中心「監看硬體解碼」下拉）決定，
> 預設／`off` 為 CPU 軟體解碼。** 啟用前以 `FfmpegHwAccel` 探測本機支援的加速方式
> （`ffmpeg -hwaccels`，依路徑快取），不支援即剝除；執行期若帶了硬解卻一幀都沒出，
> 自動退回軟解一段冷卻時間（`RtspClient.HardwareFallbackCooldown`，預設 5 分鐘），
> 冷卻過後再試。原 `Tools/HeliVMS.Decoder` 的自動偵測已於 2026-11-08 隨 `Tools/` 移除（`d23b80a`），
> 產品端以 `RtspClient`／`PlaybackSession` 的 `-hwaccel` 路線為準（見 §1 落差說明）。

**D5 — 時間索引資料庫 vs 影像檔案分離**
> 影像位元流存磁碟區段，中繼資料（區段時間、事件、警報）存 SQLite —— Moonfire NVR 的混合架構，
> 讓時間軸回放與事件搜尋不需要掃描影片檔。

---

## 2. 系統模組與目錄結構

```
src/
├─ HeliVMS.App/                 # WPF 殼 + 視圖 + 主題樣式 + 可親和
├─ HeliVMS.Agent/               # Windows 服務（服務端錄影、監控、保留清理、NTP）
├─ HeliVMS.Core/                # 領域模型（Camera、Channel、RecordingSegment、Event）
├─ HeliVMS.Media/               # FFmpeg 封裝：拉流、解碼、硬體加速、串流探測
├─ HeliVMS.Recording/           # 錄影排程、區段管理、關鍵幀索引、通知
├─ HeliVMS.Alarms/              # 運動偵測、事件引擎、分析模組、通知
├─ HeliVMS.Devices/             # ONVIF 探索/控制/Imaging、RTSP 位址生成、網路健康度
├─ HeliVMS.Storage/             # SQLite 存取層、Schema、遷移
├─ HeliVMS.Licensing/           # 授權驗證核心（公鑰內嵌、設備碼、等級矩陣、導入）— §19
├─ HeliVMS.Qctek/               # QCTek QCC 相容層（NEMO／回放／事件查詢）
├─ HeliVMS.Rtc/                 # WHEP 即時串流（SIPSorcery、RTP ingest）
├─ HeliVMS.Shared/              # 共用純函式、事件聚合、Logging(Serilog)
├─ HeliVMS.Web/                 # Web SPA（零 runtime npm 相依的 ES modules）
├─ HeliVMS.WebApi/              # ASP.NET Core Web API 宿主
tests/                          # 11 個 xUnit 測試專案（逐一對應產品專案）
docs/                           # 本規劃、行為規格、對齊清單與交接文件
```

> 原 `Tools/`（`HeliVMS.Decoder`、`BrandGen`、`LicenseProducer`、`HeliVmsVerify`、`LicenseKeyGen`／`LicenseKeyGenUI`）
> 已於 2026-11-08 整批刪除（`d23b80a`），依賴它的 `HeliVMS.ExportVerify.Tests`／`HeliVMS.LicenseProducer.Tests`
> 也於 `0268a94` 自 slnx 與 CI 移除；本文件 §14.4／§19 對這些工具的敘述保留為決策歷史。
> 桌面回放解碼不用獨立命名管道子進程，而是 `PlaybackSession` 的 ffmpeg 行程。

### 2.1 資料夾 / 檔案儲存結構（磁碟）

```
C:\HeliVmsData\
├─ index.db                    # SQLite：設備、通道、區段索引、事件
├─ recordings\
│  └─ <channelId>\
│     └─ YYYYMMDD\
│        ├─ seg-1030-000.低碼率.mp4   # 10 分鐘一段，`-c copy`
│        └─ seg-1030-000.mp4          # 主串流錄影（可選同時錄兩流）
└─ snapshots\                  # 警報觸發快照
    └─ <channelId>-yyyymmddHHMMSS.jpg
```

**桌面程式與 Web 服務必須指向同一個資料根目錄與同一個 `index.db`。** 路徑解析的單一
來源是 `DataRootLayout`（`src/HeliVMS.Storage`），兩個專案都委派給它，不要各自推導：

| 解析結果 | 條件 |
|---|---|
| `HELIVMS_DB` 指定的路徑 | 有設定時直接採用（測試與進階部署靠這個鍵） |
| `HELIVMS_DATA` 下的 `index.db` | 有設定資料根目錄 |
| `C:\HeliVMSData\index.db` | 預設；不可寫時降級至 `%LOCALAPPDATA%\HeliVMS` |

桌面（`MainWindow.ResolveDataRoot`）與 Web（`Program.cs` 的 `DataRootLayout.ResolveDatabasePath`）
以前各算各的，Web 落到 `%TEMP%\helivms-webapi.db`。分開時不會有任何錯誤：Web 寫的錄影
排程進不了桌面排程器的資料庫（設定顯示儲存成功但一台都沒錄），兩邊的保留清理也各拿
一份區段索引卻對同一個 `recordings` 目錄下手。

錄影根目錄的解析（`RecordingStorage`，`src/HeliVMS.Storage`）與資料根目錄分開，且**錄影一律
不得落在系統碟**——系統碟被錄影填滿會讓 Windows 本身、事件記錄與所有暫存檔一起失效，這是
錄影主機最常見的「錄到一半整台當掉」成因：

| 解析結果 | 條件 |
|---|---|
| `recording.root`（設定中心「儲存」頁選定的磁碟） | 有設定時優先於下列全部推導 |
| `HELIVMS_RECORDINGS_ROOT` 指定的路徑 | 有設定時一律照用（即使位於系統碟；那是刻意的覆寫） |
| `<資料根>\recordings` | 資料根目錄本身不在系統碟 |
| `<其他固定碟>\HeliVMSRecordings` | 資料根目錄在系統碟時，改存容量最大的非系統固定碟 |
| `<資料根>\recordings` | 找不到其他固定碟時退回（寧可錄在系統碟，也不要完全不錄） |

設定中心「儲存」頁提供多磁碟清單（新增／移除／設為主要），寫入共用的 `recording.disks`
（`RecordingStorage.RecordingDiskDto`／`ParseDisks`／`SerializeDisks`），主要碟排首位；
`recording.root` 記主要碟。寫入端（`SegmentRecorder`，由桌面 `ChannelSession` 與 Agent
`RecordingScheduler` 注入 `RecordingStorage.CreateRootSelector`）**每個區段都重挑一次碟**：
依清單順序取第一個可用空間 ≥ `recording.min_free_bytes`（預設 2 GiB）的磁碟，主要碟寫滿即
自動續錄下一顆；全部低於門檻時取剩餘空間最大者——寧可寫滿一顆，也不要因滿碟而無聲停錄
（見 `ChooseRoot`）。設定每次區段都重讀，故改磁碟後立即生效、不必重啟。切換時所有目錄併入
`recording.known_roots`（`MergeKnownRoot`／`ParseKnownRoots`），讓保留清理與遠端回放仍能看到
每一顆碟上的既有錄影；`RecordedSegmentPolicy` 由 `RecordingStorage.ConfiguredRoots` 涵蓋所有
錄影根目錄，否則遠端播放次要碟上的片段會被判成超範圍而 404（舊片段以絕對路徑留在原磁碟，
仍可回放）。首度啟動尚未設定時，桌面主視窗以 `ResolveRootFromEnvironment` 得到推導值。任何一端
自行解析都會重現「錄到 A 目錄、回放去 B 目錄找」的失效（Agent 曾直接拿資料根目錄當錄影根目錄，
錄出來的檔案桌面與回放都找不到）。資料庫、快照仍留在資料根目錄，不受影響。
`RecordedSegmentPolicy` 只放行位於任一錄影根目錄內的路徑。

---

## 3. 多媒體管線設計（核心）

### 3.1 每路通道的執行緒模型

```
ChannelSession (每路 1 個，可並行 32 個)
├─ PullThread     拉流 → 解封裝 (avformat) → demux 基本串流
│   ├─ RecordPath   打包器(muxer) 直接寫 file (video only)
│   └─ PreviewPath  選擇性：解碼 → YUV → 送入 UI 佇列
└─ HealthTimer    每秒檢查流狀態；斷線→指數退避重連 (3s→60s)
```

- 拉流協定：`rtsp_transport=tcp`（市售 IPC 不少不支援 UDP，TCP 穩定）。
- 緩衝區：`buffer_size`、`fltp`、`stimeout` 設 timeout，避免卡死。
- 斷線重連：重連不影響已錄區段；接續下一段全新 MP4（走時間戳，不嚴格接續）。
- 時基校準：以牆鐘時間寫入區段檔名與資料庫，不依賴設備時間。

### 3.2 錄影管道（D1・不重新編碼）

允許兩種錄影位元流策略（每通道可選其一）：

| 策略 | 作法 | 適用 |
|---|---|---|
| 主串流直錄 | 拉 `main` 串流 `-c copy` 存 H.264/H.265 | 畫質優先（預設）|
| 雙流 | 同時存 `main` + `sub` 兩個系列檔 | 需要畫質 + 體積節省 |

- 分段器：`segment` muxer，`segment_time=600`，`reset_timestamps=1`，
  檔名含 `%Y%m%d-%H%M%S`（借鏡 rtsp-record 的設計，`.mkv` 可容忍未完成段，
  但正式產品用 `.mp4` + 加 `+faststart` 並以「先寫 temp 再改名」保證完整性）。
- **分段長度（M312）**：實作不是長跑一支 `segment` muxer，而是**每段重新 spawn 一次 ffmpeg `-t N`**，
  寫入 `.tmp` 後改名為正式檔（見 §11.1）。`N` 由共用設定 `recording.segment_seconds` 決定
  （`RecordingSegmentPolicy`，可設 5–600 秒、預設 300），設定中心可調。這個數字是**上限**而不是
  固定長度：`RecordingSegmentPolicy.PlanSeconds` 會把逼近整點的那一段縮短到下一個整點，讓每一段
  的內容都留在它自己的小時資料夾裡，每小時合併才能產出 `01:00–02:00` 這種整點區間。
  檔數由設定值主導——15 秒時單路一天 5,760 個檔、16 路 30 天約 277 萬個檔；預設 300 秒降為二十分之一。
  上限刻意不高：分段同時是 HLS 媒體片段，拉長會讓 `EXT-X-TARGETDURATION`、搜尋粒度與崩潰損失同步變大。

**錄影格式選定（以「時間軸回放」為首要約束）— Fragmented MP4 (fMP4)：**

| 候選 | 時間軸 seek | 斷電/損壞容忍 | 播放相容性 | 音訊支援 | 結論 |
|---|---|---|---|---|---|
| **fMP4**（每格 moof 自含） | 精確、可即時定位 | ★ 高（fragment 獨立，殘檔仍可播） | ★ 佳（mpv/VLC/WMP/瀏覽器） | AAC 佳（G.711 不友善→轉 AAC） | **採用** |
| 一般 MP4 | 佳（需 moov 前置/faststart） | 差（缺 moov 全檔可讀性受影響） | 佳 | 同左 | 僅作「匯出」格式 |
| MKV | 佳（Cues） | 中 | 較窄（非網頁原生） | 任意（含 G.711） | 備用/錄原始碼流 |
| MPEG-TS | 差（需掃描） | 中 | 中（廣播場） | 佳 | 不採用 |

- **封裝參數**：`-f mp4 -movflags frag_keyframe+empty_moov+default_base_moof[+faststart]`
  使每一 GOP 自成 fragment，時間軸可直接跳到任一關鍵幀，無需整檔掃描。
- **GOP / 關鍵幀要求**：時間軸跳轉只落在 I-frame（解碼原點）。因此對攝影機側要求 GOP ≤ 2 秒
  （1080p 幀率下 I-frame 間距 ≤ 50–60 幀）；GOP 過大即自動打 `force_key_frames` 標記。
- **斷電容忍**：fragment 自含元資料，電源瞬斷時「最後數秒不完整 fragment」可被播放器略過，
  已寫入的完整 fragment 照常可播 — 即「最多丟失最後 1 GOP，其餘全部可回放」。
- **A/V 對齊**：音訊 AAC 128k mono（見音訊段落），兩軌同時間戳入 fragment。
- 每段寫完：`fsync` 後蛇形改名為正式檔 → 將 `(channelId, start, end, path, size, codec)` 寫入 SQLite。
- 崩潰復原：啟動時掃描 `*.tmp` 段，嘗試 `ffmpeg -c copy -f mp4` 修復或直接刪除並刷索引。

**音訊錄影（A/V 同步）：**
- RTSP 內含音訊軌（AAC / G.711 a-law / u-law / PCM）時預設同步錄音；每路可設 `audio_enabled=false` 節省存量。
- **格式相容決策（關鍵）**：G.711/PCM 封進 MP4 相容性差（多數播放器不穩）→
  音訊統一轉碼為 **AAC-LC 128kbps mono**（FFmpeg `-c:a aac`，軟體編碼消耗極低，32 路可負荷），影片維持 `-c copy`。
  若源本就是 AAC → `-c:a copy` 直接存，零消耗。
- A/V 同步：以共同時間戳對齊寫入；不依賴設備時鐘。
- 即時監聽與回放共用同一音訊軌，聲道切換無縫。

### 3.3 即時監看管道（D4・硬體解碼・核心功能）

**目標：32 路同時順暢、低延遲、不拖垮 UI。**

- 監看畫面渲染：WPF `WriteableBitmap` for 硬解 YUV→BGRA（參考 FFMediaToolkit 直接把解碼幀寫入 WriteableBitmap 的範例）。
- 每路監看幀上限（例如 12–15 fps，抽幀），避免 UI 被 32 路塞爆。
- 硬體解碼（opt-in，預設軟解）：設定鍵 `decode.hwaccel` 帶入 ffmpeg `-hwaccel`（如 `auto`／`d3d11va`／`cuda`／`dxva2`），未設定即純軟解。**啟用前先以 `FfmpegHwAccel` 探測本機支援清單（`ffmpeg -hwaccels`，不支援即剝除），執行期硬解一幀都沒出則自動退回軟解一段冷卻時間**（M287；見 §1 / D4）。
- 低延遲策略：
  - `rtsp_transport=tcp`、`buffer_size` 調小、`max_delay` 限制，不預載大緩衝（回放才需要快取）
  - 解碼→渲染的幀佇列固定深度（如 2–3 幀），滿則丟棄最舊，維持即時性
  - 渲染交由 UI 執行緒每幀更新 `WriteableBitmap`；解碼與網路在背景執行緒
- 分屏 1/4/9/16/25/32 動態切換；切分屏不重開流，僅改變渲染目標與抽幀數
- 單路放大：點擊網格 → 獨立浮窗（同一個解碼輸出直接放大，不二次解碼）
- 狀態角標：離線(灰)/連線(綠)/錄影中(紅點+時間)/警報(黃)，由 HealthTimer 驅動
- 畫質策略：監看做低延遲保證，可選次串流當監看源以省頻寬
- 即時語音監聽：點格面揚聲器圖示啟用**單路**即時聲音（一次只出聲一路，避免 32 路同時開聲）；32 路同時只解影像不解音訊

#### 3.4.1 錄影模式的實際驅動邏輯

「該不該錄」不在排程器裡，而在 `RecordingIntent.ShouldRecord()`（`src/HeliVMS.Recording`），
`RecordingScheduler` 只執行它的結果。這條分界是刻意的：模式判斷原本散在排程器內，
後來加入 `Always`／停用／人工三種狀態時，啟動與停止各自算一次、兩份依據必然分岔。

| `recording_mode` | 自動錄影 | 說明 |
|---|---|---|
| `Always` | 是，不需要任何排程 | 預設值 |
| `Scheduled` | 依 `recording_schedules` 任一時段命中（`IsActiveAt`） | |
| `Event` | 是（最近一次偵測事件後 `recording.event_seconds` 秒內，預設 30 秒） | `RecordingScheduler.RegisterEvent` → `RecordingIntent.ShouldRecordEvent`（排程器走 `ShouldRecordIncludingEvents`）。桌面由 `MainWindow` 收到偵測事件時呼叫；**Windows 服務（`HeliVMS.Agent`）由 `DetectionWorker`（§29）自己解碼跑移動偵測**（只挑 Event 模式、啟用、有串流位址的頻道，次流 320 寬 4fps）→ 事件寫進 `alarm_events` → `RegisterEvent` 開錄。兩邊各跑各的：桌面在牆上解碼時產事件、服務接管錄影時由服務產事件 |
| `Manual` | 否 | 人工錄影不受排程覆蓋 |

另外兩個必要條件：頻道 `enabled = 1`（v45 起才有此欄，舊庫以 `EnsureColumn` 遷移）、
`main_rtsp` 非空白。停用是操作員在設定頁關閉錄影的手段，必須真的生效。

啟動與停止都經過同一個 `wanted` 集合；已由即時監看畫面（cell）錄製的頻道不重複開錄
（同一台攝影機兩個 ffmpeg 會互相搶區段檔，磁碟用量翻倍而 log 乾淨）。

> 舊資料的 `recording_mode` 預設是 `Always`，所以第一次啟動新版本時所有既有頻道會
> 立刻開始全時錄影。部署前務必先確認磁碟額度與保留清理設得上。
- 雙向對講（talk，§14.1 #11）：**後端縫已落地（M289）**——`ITalkProvider` ＋ `TalkProviderRegistry`（優先序：操作者指定網址 → 頻道 RTSP 回傳通道）、`TalkCommandBuilder`（ONVIF G.711 A-law／8 kHz／單聲道、RTSP over TCP）、`TalkService`（注入式 `IProcessFactory`、登錄 `FfmpegProcessRegistry`）；監看格右鍵「對講（送出音訊檔）」接線完成。實機廠牌推測位址與 ONVIF 音訊輸出探測仍待外部驗證

### 3.4 錄影回放管道（核心功能）

**目標：時間軸隨選即回、多段無縫、流暢拖拽。**

- 索引定位：UI 選通道+時間範圍 → SQLite 查詢該範圍的 `segments`（含時移前的上一段尾巴與時移後的下一段開頭，各多取 3 秒重疊）→ 組出播放檔序列。
- **關鍵幀精準 seek**：時間軸拖到 `T` 秒 → 由 `segment_keyframes` 定位 ≤T 的最近 I-frame
  → 以該關鍵幀為播放起點（解碼原點），誤差只在 GOP 內（≤2 秒，見 §3.2）。
  不仰賴 mpv 盲目掃描、不逐幀數位掃檔案，即時響應拖拽。
- 串接播放：**瀏覽器走 MSE**（`playlist.m3u8` + fmp4 區段，由 `HeliVMS.WebApi` 提供，
  見 `ApiEndpoints` 的 `playlist.m3u8`/`init.mp4`/`media.m4s` 端點）。
  - ⚠ 原設計寫的是「以 libmpv 依序載入多檔」，該套件**從未被引用**。
  - 桌面版（`HeliVMS.App/PlaybackWindow`）則以 ffmpeg 行程解碼成 BGR24 影格逐幀繪製。
- 播放控制：0.5×/1×/2×/4×/8×/16×（mpv `speed`）、逐幀、暫停/步進、畫面快照存檔。
- 時間軸 UI（自訂控制項）：
  - 橫軸 = 時間；區段色塊依 `segments` 繪製；事件標記（若開啟擴充）疊加
  - 拖拽/點選定義起止點；播放頭位置換算回真實時間戳
  - 時間刻度依縮放層級切換（1 分鐘/10 分鐘/1 小時），支援滑鼠滾輪縮放
- 回放不吃錄影管道：讀取端獨立，避免同步互鎖。
- 匯出（後期）：選定範圍 → `ffmpeg concat` 依索引無損拼接 → 單一 MP4。

---

## 4. 資料庫結構（SQLite: index.db）

```sql
-- 設備
CREATE TABLE devices (
  id INTEGER PRIMARY KEY,
  name TEXT NOT NULL,
  ip TEXT NOT NULL UNIQUE,
  port INTEGER DEFAULT 80,
  username TEXT,
  password_encrypted TEXT,        -- 以 DPAPI/使用者金鑰加密儲存
  vendor TEXT,                    -- hikvision / dahua / onvif / generic
  enabled INTEGER DEFAULT 1,
  created_at TEXT DEFAULT (datetime('now'))
);

-- 通道
CREATE TABLE channels (
  id INTEGER PRIMARY KEY,
  device_id INTEGER REFERENCES devices(id) ON DELETE CASCADE,
  name TEXT NOT NULL,
  main_rtsp TEXT NOT NULL,
  sub_rtsp TEXT,
  codec TEXT DEFAULT 'h264',     -- h264 / h265
  audio_enabled INTEGER DEFAULT 1,      -- 是否錄音
  audio_encoder TEXT DEFAULT 'aac',     -- aac(轉碼) / copy / none
  recording_mode INTEGER NOT NULL DEFAULT 0, -- 0=Always 1=Scheduled 2=Event 3=Manual
  motion_enabled INTEGER DEFAULT 0,
  motion_sensitivity REAL DEFAULT 0.5,
  created_at TEXT DEFAULT (datetime('now'))
);

-- 錄影區段索引
CREATE TABLE segments (
  id INTEGER PRIMARY KEY,
  channel_id INTEGER REFERENCES channels(id) ON DELETE CASCADE,
  stream TEXT DEFAULT 'main',    -- main / sub
  start_time TEXT NOT NULL,
  end_time TEXT NOT NULL,
  file_path TEXT NOT NULL,
  size_bytes INTEGER,
  duration_sec REAL,
  status TEXT DEFAULT 'final',   -- final / tmp / corrupt
  sha256 TEXT,                 -- 寫入時計算，防竄改驗證（§11.5）
  UNIQUE(channel_id, stream, start_time)
);
CREATE INDEX idx_seg_channel_time ON segments(channel_id, start_time);
-- 保留清理（M313，schema v53）：清理以 status 過濾、以全域 start_time 排序，
-- 上面那條以 channel_id 為前置欄位一個都用不上，故另建此複合索引避免整表掃描＋排序。
CREATE INDEX idx_seg_status_time ON segments(status, start_time);

-- 關鍵幀索引（fMP4 fragment 定位，供時間軸精準 seek）
CREATE TABLE segment_keyframes (
  id INTEGER PRIMARY KEY,
  segment_id INTEGER REFERENCES segments(id) ON DELETE CASCADE,
  time_sec REAL NOT NULL,          -- 相對區段起始的秒數（= PTS 對應）
  moof_offset INTEGER NOT NULL,    -- 該 GOP fragment 於檔內偏移（seek 依據）
  UNIQUE(segment_id, time_sec)
);
CREATE INDEX idx_kf_segment ON segment_keyframes(segment_id);

-- 事件（警報/運動/斷線）
CREATE TABLE alarm_events (
  id INTEGER PRIMARY KEY,
  channel_id INTEGER REFERENCES channels(id) ON DELETE CASCADE,
  event_type TEXT NOT NULL,      -- motion / offline / tamper / ai_person / ai_vehicle / schedule_start / manual / io_input
  start_time TEXT NOT NULL,
  end_time TEXT,
  snapshot_path TEXT,
  detail TEXT,
  acknowledged INTEGER DEFAULT 0
);
CREATE INDEX idx_event_time ON alarm_events(start_time);

-- 事件處置（M38 §14.4；一事件一列，狀態四態）
CREATE TABLE event_dispositions (
  event_id INTEGER PRIMARY KEY REFERENCES alarm_events(id) ON DELETE CASCADE,
  status TEXT NOT NULL DEFAULT 'pending',   -- pending / acknowledged / actioned / false_alarm
  assigned_to TEXT,
  note TEXT,
  updated_at TEXT NOT NULL
);

-- 事件處置軌跡（M38；append-only 稽核）
CREATE TABLE event_disposition_trail (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  event_id INTEGER NOT NULL REFERENCES alarm_events(id) ON DELETE CASCADE,
  status TEXT NOT NULL,
  assigned_to TEXT,
  note TEXT,
  changed_at TEXT NOT NULL
);
CREATE INDEX idx_disp_trail_event ON event_disposition_trail(event_id);

-- 排程規則（每通道每日 7 段窗口）
CREATE TABLE schedules (
  id INTEGER PRIMARY KEY,
  channel_id INTEGER REFERENCES channels(id) ON DELETE CASCADE,
  day_mask INTEGER NOT NULL,     -- bit0=週日 ... bit6=週六
  start_min INTEGER NOT NULL,    -- 0..1439
  end_min INTEGER NOT NULL,      -- 0..1439
  action TEXT DEFAULT 'record'
);

-- 監看群組（v49）：監控中心頁簽；「全部」頁簽固定為第一個，不在此表
CREATE TABLE channel_groups (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  name TEXT NOT NULL UNIQUE,
  position INTEGER NOT NULL              -- 頁簽順序（0 基）
);

-- 群組成員與群組內顯示順序；UNIQUE(channel_id)＝一台攝影機最多屬一個群組
CREATE TABLE channel_group_members (
  group_id INTEGER NOT NULL REFERENCES channel_groups(id) ON DELETE CASCADE,
  channel_id INTEGER NOT NULL REFERENCES channels(id) ON DELETE CASCADE,
  position INTEGER NOT NULL,
  PRIMARY KEY (group_id, channel_id),
  UNIQUE (channel_id)
);
CREATE INDEX idx_channel_group_members_group ON channel_group_members(group_id, position);

-- 裝置群組／分區（v50，§7.4 設備樹）：名稱全樹唯一；parent_id 支援子群組
CREATE TABLE device_groups (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  name TEXT NOT NULL UNIQUE,
  parent_id INTEGER REFERENCES device_groups(id) ON DELETE SET NULL,  -- 上層被刪時子群組回頂層
  position INTEGER NOT NULL
);
CREATE INDEX idx_device_groups_parent ON device_groups(parent_id, position);

-- devices 增欄 group_id（v50）：所屬分區；刪群組為 SET NULL（移到未分組），不刪裝置
-- ALTER TABLE devices ADD COLUMN group_id INTEGER REFERENCES device_groups(id) ON DELETE SET NULL;

-- 遠端操作紀錄（v51，§7.4 設備工具）：重啟/韌體升級/診斷/音視測試；隨設備 CASCADE 刪除
CREATE TABLE device_operations (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  device_id INTEGER NOT NULL REFERENCES devices(id) ON DELETE CASCADE,
  op_type TEXT NOT NULL,                  -- reboot / firmware_upgrade / diagnostics / av_test
  param TEXT,
  result TEXT NOT NULL,                   -- ok / failed
  detail TEXT,
  created_at TEXT NOT NULL
);
CREATE INDEX idx_device_operations_device ON device_operations(device_id, created_at);

-- 設定版本快照（v52，§9.5）：整份 app_settings 的 JSON 快照；可一鍵回滾
CREATE TABLE settings_versions (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  snapshot TEXT NOT NULL,                 -- app_settings 全量 JSON（{key: value}）
  key_count INTEGER NOT NULL,             -- 快照鍵數（清單顯示用）
  reason TEXT,                            -- 手動快照／匯入前自動快照／回滾前自動快照
  actor TEXT NOT NULL,
  created_at TEXT NOT NULL
);
CREATE INDEX idx_settings_versions_created ON settings_versions(created_at);
```

- 索引合併：回放/匯出時可用 `ffmpeg concat` 依索引依序拼接多段。
- 汰除：磁碟可用空間 < 門檻時，依 `segments.start_time` 由舊到新刪檔並同步刪索引（錄影不中斷）。

---

## 5. AI 辨識與事件引擎

> 參考：Frigate 偵測管線（抽幀→縮放→推理→事件）、CodeProject.AI（Windows 外掛推理服務）、YOLOv8（ultralytics）。
> 設計原則：**AI 永不中斷錄影** —— 推理獨立於錄影管道，崩潰僅損失偵測（呼應 §11.1 進程分離）。

### 5.1 偵測能力分級（漸進導入）

| 級別 | 能力 | 演算法/推理 | 預設 |
|---|---|---|---|
| L0 | **運動偵測**（門檻觸發） | CPU 幀差/積分圖，零佈署 | 開啟 |
| L1 | **物件偵測**：人 / 車輛（種類） | YOLOv8s 小模型 + **ONNX Runtime** | 選配(可全時) |
| L2 | 內容辨識：車牌 OCR、人臉偵測 | 專用模型 | 選購、預設關閉 |

**法規（台灣個資法）**：人臉/車牌屬個資與生物特徵，需告知、同意與保存機制。
產品設計將「**偵測**（畫面中是否有）」與「**識別/比對**（辨識出是誰/車牌號）」**分離**，
比對功能預設關閉並需管理者明確開啟；此為功能面與法遵面的雙重要求。

### 5.2 推理引擎抽象層

```csharp
public interface IDetectionEngine {
    IReadOnlyList<Detection> Run(Frame frame);   // 輸入解碼幀 → 類別/置信度/bbox
}
```
| 引擎實作 | 硬體 | 適合 |
|---|---|---|
| `OnnxRuntimeCpuEngine` | 純 CPU | 免 GPU 通用，L1 主推 |
| `TensorRtEngine` | NVIDIA GPU | 多路或主流畫質（Frigate 同路徑）|
| `OpenVinoEngine` | Intel CPU/iGPU/NPU | Intel 伺服器 |
| `RemoteAiEngine` | 外掛 CodeProject.AI 服務 | 進程分離、模型管理、不拖累 NVR（主推產品化）|

**資源算帳（32 路目標）**：L1 全時 32 路不可行 → 採「**漏斗式管線**」：
L0 運動觸發才餵 L1 物件模型；並在**次串流 (e.g. 640×360) + 抽幀 1–3 fps + ROI 排除**上推理。
目標：32 路 L1 在 ONNX CPU 可負荷；GPU 方案則可主流畫質全時。

### 5.3 偵測管線

```
次流拉流(ffmpeg, 不錄不存) → 抽幀器(1–3fps) → 縮放器(<=416p) → IDetectionEngine
   → 結果 → 事件引擎(Session 化) → 寫 alarm_events + 快照 + 時間軸標記
```
- **事件前後預錄**：偵測訊號前 N 秒 / 後 M 秒（事件模式錄影起點），AI 在次流、保存用主錄影
- 連續偵測去重（同物件多幀合併為單一事件，時間區間跨多段）
- 停車場/門口類「長時間停留/徘徊」識別列為 L2 後期

### 5.4 與時間軸、回放整合

- 事件寫入 `alarm_events`（`event_type='ai_person'|'ai_vehicle'` + confidence + bbox + snapshot）
- 時間軸色帶疊加**物件標記**；回放工作台側欄「AI 事件」分類過濾（見 §8.5）
- 單擊事件 → 跳至該關鍵幀 + 顯示偵測框疊加（僅回放時疊框，不修改錄影內容）

### 5.5 資源下界與硬體建議

| 方案 | 32 路成本 | 說明 |
|---|---|---|
| 純 CPU ONNX + 漏斗 | 低（骨幹伺服器即可） | L1 人/車偵測，次流+抽幀 |
| NVIDIA + TensorRT | 中（1× RTX/T4 級） | 主流畫質全時或多類模型 |
| 外掛 AI 服務（CodeProject.AI） | 中 | 進程隔離，崩潰不影響錄影；模型管理 UI |

> 一版交付：**L0 預設 + L1 ONNX CPU（漏斗 32 路）**；L2 / GPU / 外掛服務列為產品化階段。

### 5.6 模組化分析情境（Analytics Modules，§14.7 #6 落地）

> 除「人/車偵測」外，現代 VMS 以面向場景的「情境模組」販售。全部以規則引擎組合，不寫死。

| 模組 | 輸入 | 輸出事件 | 前置條件 | 狀態 |
|---|---|---|---|---|
| **周界/跨線** | L1 偵測＋規則多邊形 | `ai_line_cross` | 需 L1 | P2 |
| **區域侵入**（進入/離開 ROI） | L1 ＋ polygon | `ai_intrusion` | 需 L1 | P2 |
| **靜止車/遺留物** | L1 ＋長駐區域計時 | `ai_stationary` | 需 L1＋追蹤(§5.7) | P3 |
| **尾隨/逆行** | 連續追蹤軌跡 | `ai_tailgating` | 需 L1＋追蹤 | P3 |
| **人群聚集** | L1 人數＋密度 | `ai_crowd` | 需 L1 | P2 |
| **車流統計/熱區圖** | 追蹤計數＋位置分佈 | `ai_traffic`、`heatmap` | 需追蹤 | P2 |
| **長時間徘徊** | 追蹤停留時間 | `ai_loitering` | 需追蹤（承 5.3 舊 L2 註） | P2 |

- 實作：`IAnalyticsModule` 介面掛在 §5.2 引擎抽象之後，共用事件引擎
- 每個模組單獨販售位元（對應 §19 功能矩陣），未授權模組不顯示

> **落地（M290）**：表列情境全部已是獨立 `IAnalyticsModule`——每個情境自帶跨幀狀態、可獨立測試，
> 由 `AnalyticsModuleRegistry.CreateDefault` 註冊、`AnalyticsZoneEvaluator` 依模組分派，事件仍共用
> `AnalyticsEventEngine` 寫入 `alarm_events`。原本是一個對模組字串做 `switch` 的巨型評估器，
> 新增情境必須改共用類別並共用狀態；介面化後每個模組帶自己的 `analytics.<module>` 授權旗標
> （`IAnalyticsModule.LicenseFeature`），`AnalyticsModuleRegistry.Filter` 可依授權關閉未授權模組
> （未註冊的模組不會評估，也就不會產生事件——§5.6「未授權模組不顯示」）。呼叫端亦可自訂
> `AnalyticsZoneEvaluator(modules)` 注入模組集。已實作模組：M52 周界/跨線、區域侵入、人群聚集；
> M58 長時間徘徊、靜止物／遺留物、車流統計、熱區圖；M59 尾隨／逆行。

### 5.7 目標追蹤與跨鏡頭（追踪，v2 核心差異）

- **單鏡追蹤**：L1 偵測後以 IoU/運動模型串「物件 ID」（Hungarian 匹配），跨幀穩定輸出
  `Detection` 增加 `track_id`；事件以 track_id 去重（同人連續 30 幀只記一事件）
- **追蹤器**：輕量 `Tracker` 整合進 §5.3 管線（次流 1–3fps 已足）；`Kalman`＋`EMA bbox` 平滑
- **跨鏡頭（ReID，P3 延展）**：物件 embedding 向量 → 跨通道追蹤歸一 ID（同人出現在鏡頭 A→B）；寫 `alarm_events.embedding` 欄位
- **意義**：§5.6 的靜止/尾隨/徘徊都需要穩定追蹤；§5.9 以圖搜圖亦依賴 embedding

### 5.8 音訊事件偵測（Blue Iris audio sensing 對標）

- 目的：槍聲/尖叫/玻璃碎裂/引擎聲 → 觸發事件＋綁定錄影（與 IO 同事件引擎）
- 架構：**音訊軌抽樣（次流 AAC/G.711 解碼到 16k mono）** → 特徵（MFCC）→ 小型分類模型（ONNX）
- 資源：音訊極輕量，32 路同時亦可；僅「啟用音訊事件」通道才計算
- 非語音／語音辨識不做（隱私）；只做「聲響類型」判斷
- 苻合 §15.4（音訊軌已錄製 → 訊號來源為既有音訊軌，不另開流）

### 5.9 智慧搜尋與影片摘要（P2，市場差異化）

- **語意搜尋（CLIP 向量）**：事件縮圖→embedding→向量庫（`sqlite-vec` 或年度剪輯）→ 自然語言/樣本圖查詢「紅色貨車」「有人搬箱」
- **事件檢索**：維持 §5.4 之人/車/時間/ROI 篩選→縮圖牆
- **以圖搜圖（ReID）**：選單一人臉/人/車框→依 embedding 找出其他鏡頭同時段
- **影片摘要（Video Synopsis）**：將 1 小時內偵測物件之「動態幀」合成短片段快速預覽（Frigate/Genetec 同概念）；僅供檢索預覽，不取代原錄影

### 5.10 規則編輯器與複合事件

- **可視化規則**：地圖/畫面上畫 polygon（§16.1 同 UI 技術）、選模組、設時段、可多個「且/或」組合
- 例：`(侵入區域A 或 侵入區域B)` 且 `時段=營業後` 且 `非白名單[高權限=false]` → 觸發「緊急」警報＋Smart 錄影切主流
- 規則屬「設定層」：存 SQLite `ai_rules(id, name, expression_json, actions_json, enabled)`；執行於事件引擎（§5.4 擴充）
- 銷售位元：規則引擎為「進階版」以上功能（§19）

### 5.11 模型治理與信賴分數

- **模型註冊表**：`ai_models(id, name, version, format, hash_sha256, status)`；內建 YOLOv8s/C.LIP 等版本；`status=active`
- **更新與回退**：新模型入庫先 dry-run（於測試流跑 N 幀驗證指標）→ 一鍵切換、一鍵回退；更新不重啟錄影
- **信賴回饋**：使用者「標記誤報/正確」→ 統計每模型 FP/FN 趨勢 → 建議調感度（承 §14.7 #17 Auto-VMD 方向）
- **模型分離**：客戶可自行放入 ONNX 模型（需符合 Schema）；人臉/車牌模型需授權碼解鎖（§19.3）

### 5.12 AI 驗收標準

- [ ] 32 路次流＋漏斗：L1 人/車偵測 CPU 負荷達 §5.5 預算，無掉幀
- [ ] 同一物件連續多幀合併為單一事件（含 track_id 去重）
- [ ] 「週界」「區域侵入」規則於 2 畫面驗證觸發正確
- [ ] 音訊事件在測試樣本（槍聲）觸發，不影響錄影
- [ ] 模型一鍵更新與回退生效，失敗自動回復 active 版

---

## 6. 排程錄影

- `recordings_mode` = `schedule` 時，UI 每通道提供一週 7×24 矩陣編輯 -> 寫入 `schedules`。
- 背景 `SchedulerService` 每 30 秒讀取一次生效規則：
  - 通道生效規則且未在錄 → 啟動該路錄影
  - 通道不再生效 → 封閉當前段後停止
- `always` 模式：全時錄。`motion` 模式：僅警報觸發時錄（含前 10 秒預錄 buffered I 幀）。

---

## 7. 專業 IP 攝影機管理

> 目標：新設備從掃描到上線 < 1 分鐘；32+ 通道可批次管理；設備全生命週期可稽核。
> 基於 ONVIF 標準（WS-Discovery 探索、Profile S 採流、Profile T 回放、Imaging/PTZ/Events/FirmwareUpdate 管理），
> 品牌 SDK（海康/大華/雄邁）以適配層承接差異。

### 7.1 上線流程（Device Onboarding）

1. **探索**：ONVIF WS-Discovery 區網自動掃描 + 手動 IP 新增 + 批次網段掃描
2. **識別**：品牌/型號/韌體/能力集（`GetCapabilities`），對應 Vendor 適配層
3. **統一授權**：全域「設備帳密庫」（DPAPI 密文），避免逐台 Key-in
4. **自動建通道**：抓取各 Profile 媒體設定 → 生成主/次/第三流 RTSP 位址（依設備能力動態生成，不硬編碼）
5. **基底設定**：NTP 校時（§11.1）、錄影時間基準、編碼 GOP 建議值
6. 可存取設備 SD 卡檔案（Profile T）當備援回放源

### 7.2 通道與串流管理

- **三流用途模型**：主流→錄影；次流→監看+AI（§5）；第三流→行動端/備援
- 每通道可重設流用途；串流參數範本（解析度/幀率/碼率/編碼/GOP）建議值 + 頻寬上限控管
- **批次套版**：多通道選取 → 參數範本一鍵套用（32+ 通道手動設定是災難，必須批次）

### 7.3 影像與 PTZ 管理

- **影像調整**：ONVIF Imaging — 亮度/對比/銳利/白平衡/寬動態/IR/DSN（日夜切換），修改前後快照對比（**已做**：亮度／對比／飽和／銳利度＋白平衡＋寬動態＋IR 日夜切換＋套用前後快照對比，設備工具列 §45～§48）
- **PTZ**：絕對/相對移動、速度曲線、**預設點(Presets) 管理**、**巡視/巡航(Tour) 編輯**、限位設置、H.264 stream 內嵌雲台操作
- **隱私遮罩(Privacy Mask)**：物理遮罩設定，法律要求之隱私保護

### 7.4 生命周期與群組管理

- 設備樹三層結構：**群組/分區 → 設備 → 通道**；拖曳歸組、通道排序
- 啟用/停用/移除/批次移除；移除前確認錄影遷移或保留策略
- **韌體遠端升級（單機與批次已實作，v51）**：ONVIF `StartFirmwareUpgrade`（檔案以 base64 內嵌於 `Upload`）→
  升級後提示重啟驗證。單機流程在 `DeviceToolsWindow`（見下）；批次流程見下一條。
- **批次韌體升級（已實作，v51）**：`FirmwareUpgradeBatch`（Devices）編排「逐台讀取現行版本 → 推送同一份映像
  →（可選）`SystemReboot`」，一次一台、單台失敗不中止其餘（失敗會被記錄並繼續，否則一台壞掉會讓整批停住）。
  **讀不到版本就不推送**：讀版本失敗代表連線或身分有問題，此時硬送映像風險遠高於跳過。映像僅在**送出前**
  驗證一次（空檔、超過 `MaxFirmwareBytes` 直接 `ArgumentException`），避免對整批設備送空映像。
  桌面 UI `FirmwareUpgradeWindow`（App）提供勾選設備、挑檔、檢查版本與升級；升級需管理員＋確認框列出檔名與台數，
  且**預設只勾選啟用中的設備**（停用者多在停機/替換，預設全選會把它們一起刷壞）。每台（含失敗）寫入
  `device_operations`。入口在 `CameraManagerWindow` 的「批次韌體升級」。編排不變式見 `FirmwareUpgradeBatchTests`，
  UI 接線契約見 `FirmwareUpgradeContractTests`。
- **設備工具面板（已實作，v51）**：`DeviceToolsWindow`（App）對單一攝影機提供
  ONVIF 診斷（`GetInfoAsync` 的廠牌/型號/韌體/序號 + Profile 數 + 與本機時鐘偏差）、
  **音視測試**（以 `StreamProbe`／ffprobe 探測主碼流的解析度與視/音訊編碼；設備未存主碼流位址時
  回退以 ONVIF `GetStreamUri` 取得）、**遠端重啟**與**韌體升級**。重啟（`RebootAsync`，
  ONVIF `SystemReboot`）與韌體升級（`StartFirmwareUpgradeAsync`）皆為**破壞性命令**：
  需管理員、二次確認、且 `retryable: false`（網路層重試等同對設備連下破壞性命令）。
  每個命令成敗都寫入 `device_operations` 操作歷史（**失敗也記**，否則「按了沒反應」無從追查）
  並掛 `device.operation` 稽核。入口在 `CameraManagerWindow`（選取裝置後按「設備工具」）。
  儲存層不變式見 `DeviceOperationRepositoryTests`，ONVIF 封包契約見 `OnvifDeviceManagementTests`，
  UI 接線契約見 `DeviceToolsContractTests`。
- **裝置群組/分區（已實作，v50）**：`DeviceGroupRepository`（Storage，`DeviceGroups.cs`）提供
  `List`/`Get`/`Create`/`Rename`/`Move`/`Delete`/`AssignDevice`/`ListDeviceIds`/`GroupOfDevice`，
  稽核歸 `Config`（`device.group.add/rename/move/delete/assign`）。名稱**全樹唯一**（樹 UI 以名稱為標籤，
  同名會讓操作者分不清）；`Move` 有**防環**（不可移到自身或子樹之下）。刪除群組為 **`ON DELETE SET NULL`**
  而非 CASCADE：刪一個分區只把底下裝置移到「未分組」，絕不連帶刪掉整批攝影機（否則會一併 CASCADE 清掉
  頻道與錄影索引）；上層被刪時子群組回到頂層。桌面 UI 在 `CameraManagerWindow` 左側新增裝置樹
  （群組 → 裝置 → 通道，未分組墊底）：以程式碼逐一建立 `TreeViewItem`（節點身分放 `Tag`，刻意不用
  `HierarchicalDataTemplate`）並支援拖曳歸組；另提供「移入群組」按鈕作為拖曳的替代路徑（無障礙/觸控）。
  群組 CRUD 與指派皆需管理員（`SessionContext.IsAdmin`），刪群組兩段式確認。儲存層不變式見
  `DeviceGroupRepositoryTests`，UI 接線契約見 `DeviceGroupContractTests`。

### 7.5 健康與可用性

- 指標：在線狀態、封包遺失率、延遲、訊號強度、**NTP 偏差**、設備本機儲存(SD/HDD) 狀態
- 失敗處置：指數退避重連（§3.1）、離線事件 + 自動告警、主流出問題自動降級次流備援
- 健康儀表彙整（§11.7 管理面之設備面向）

### 7.6 安全管理

- 設備憑證於管理端 DPAPI 密文儲存；可選擇 RTSP-TLS / HTTPS 傳輸
- **稽核日誌 audit_log（M109，v40）已落地**：`AuditLogRepository` Record（actor/action/category 空白→ArgumentException、occurredAt 注入可測）／List（category/actor/action＋時間左閉右開、LIMIT/OFFSET、時序 DESC）／Count／PruneOlderThan（稽核保管期限）；類別常數 `AuditCategories`。管理動作掛載點已補齊：登入/參數變更/匯出/共享/法務保留（M110）、設備（M152，`Config`）之外，頻道／帳號／企業身份來源的新增·修改·啟停·刪除亦於 M274 串入 `audit_log`（一律歸 `Config`，僅記名稱/類型等非敏感細節，密碼雜湊與密鑰 JSON 不落稽核）；巡航排程、告警規則、IO 模組/通道亦於 M277 比照串入（皆歸 `Config`）；遮蔽區域的登錄·移除歸 `Evidence`（個資法隱私操作）。`EnsureSeedChannels` 等非使用者動作不寫稽核；以 `SELECT changes()` 確認確有異動才記錄，避免無效的 no-op 稽核項。**管理動作的操作者（M278）**：管理面倉儲的 `actor` 參數改為可空（`string? actor = null`），未指定時由 `AuditLogRepository.Record` 以 `actor ??= AuditActor.Current` 補上目前登入者；`AuditActor`（Storage）持有環境操作者，由 `SessionContext.CurrentUser` 的 setter 在登入/登出時同步（未登入或 auth 未啟用時維持 `"system"`）。背景/系統動作（匯出排程、備份、法務保留、設定寫入等）仍明確傳 `"system"`，因此不會被登入者冒名；這使稽核從「有人改了」進一步記到「哪個帳號改的」
- 批次密碼輪換提醒（配合 §11.5 稽核）

### 7.7 資料模型（擴充 §4）

```sql
device_groups(id INTEGER PK, name TEXT UNIQUE, parent_id INTEGER, position INTEGER);  -- 群組樹（v50）

-- devices 增欄
group_id INTEGER REFERENCES device_groups(id) ON DELETE SET NULL,  -- 所屬分區（v50；刪群組只 SET NULL，不刪裝置）
model TEXT, firmware TEXT, vendor_sdk TEXT,
ntp_offset REAL, capabilities TEXT,     -- JSON 能力集
stream_caps TEXT,                       -- 各流 profile 能力 JSON

-- channels 增欄
use_role TEXT DEFAULT 'main',           -- main / sub / third 用途
profile_token TEXT,                     -- ONVIF Profile token
imaging_profile TEXT;

-- 遠端操作紀錄（v51；重啟/韌體升級/診斷/音視測試）。隨設備 CASCADE 刪除——
-- 沒有設備的歷史沒有意義；真正的追責軌跡另見 audit_log（不隨設備刪除）。
device_operations(id INTEGER PK, device_id INTEGER REFERENCES devices(id) ON DELETE CASCADE,
                  op_type TEXT, param TEXT, result TEXT, detail TEXT, created_at TEXT);
```

### 7.8 驗收標準

- [ ] 新設備自動探索→建通道 < 1 分鐘
- [ ] 32 通道批次套版一鍵完成、可回滾
- [ ] PTZ 預設點/巡視與影像參數在單一管理介面完成
- [x] 韌體批次升級流程安全可用
- [ ] 全部管理動作皆有稽核軌跡

---

### 7.9 多品牌多型號支援架構（核心競爭力）

> 設計目標：對使用者而言「所有品牌操作統一」，對開發者而言「品牌差異完全隔離」。

#### 7.9.1 三層通訊架構

```
┌────────────────────────────────────────────────────┐
│   統一管理介面（§9 Admin Console）                   │
├────────────────────────────────────────────────────┤
│   DeviceAdapter 抽象層  IDeviceAdapter               │
│   ┌────────────┬──────────────┬──────────────┐     │
│   │ ONVIF      │ BrandSDK     │ GenericRTSP  │     │
│   │ (標準協議) │ (品牌特定)   │ (兜底方案)   │     │
│   └────────────┴──────────────┴──────────────┘     │
├────────────────────────────────────────────────────┤
│   ONVIF WS-Discovery / SDK API / RTSP              │
└────────────────────────────────────────────────────┘
```

| 層級 | 通訊方式 | 適用情境 | 功能完整度 |
|---|---|---|---|
| **L1 通用 ONVIF** | WS-Discovery + Profile S/T + Imaging + PTZ | 已知 ONVIF 相容品牌（海康/大華/Axis/雄邁等） | ★★★★ 高 |
| **L2 品牌 SDK** | 各品牌專屬 SDK（DS-SDK/DMSS SDK/EasySDK 等） | 需要品牌高級功能（海康 Smart 事件、大華_heatmap、專有 PTZ 模式） | ★★★★★ 最高 |
| **L3 通用 RTSP** | 純 RTSP 拉流 + 手動 RTSP URL 輸入 | 未知品牌、雜牌、舊設備、第三方串流源 | ★★ 基本 |

#### 7.9.2 適配器模式（Adapter Pattern）

```csharp
/// <summary>
/// 所有品牌必須實作的核心介面（與 §7.1–7.5 管理需求對齊）
/// </summary>
public interface IDeviceAdapter
{
    // 探索與識別
    IReadOnlyList<DeviceProbeResult> DiscoverNetwork(string subnet);
    DeviceCapabilities GetCapabilities(string ip, int port, string user, string pass);

    // 串流管理
    IReadOnlyList<StreamProfile> GetStreamProfiles(string deviceId);
    string BuildRtspUrl(string deviceId, StreamRole role);

    // 影像參數
    ImageSettings GetImageSettings(string deviceId, int profileId);
    void SetImageSettings(string deviceId, int profileId, ImageSettings settings);

    // PTZ
    void PtzMove(string deviceId, int profileId, PtzDirection dir, int speed);
    void PtzGoToPreset(string deviceId, int profileId, int presetId);
    void PtzSetPreset(string deviceId, int profileId, string name);
    void PtzStartTour(string deviceId, int profileId, TourDefinition tour);

    // 健康
    DeviceHealthSnapshot GetHealth(string deviceId);

    // 韌體
    void Reboot(string deviceId);
    Task FirmwareUpgrade(string deviceId, Stream upgradeImage);

    // 適配器屬性
    string VendorName { get; }        // "hikvision" / "dahua" / "onvif" / "generic"
    int Priority { get; }             // 品牌 SDK > ONVIF > RTSP fallback
    bool IsNative(string model);      // 判斷此型號是否為「原生支援」（最佳品質）
}
```

**策略選擇邏輯**（自動，無需使用者介入）：
```
1. 探索回傳 vendor + model → 查 vendor_capabilities 表
2. 若有品牌 SDK 安裝 → 使用 L2（最高優先）
3. 若 ONVIF 相容且 L2 不可用 → 使用 L1
4. 以上皆無 → 使用 L3（通用 RTSP，使用者手動輸入 URL）
```

#### 7.9.3 支援品牌/型號與能力矩陣

| 品牌 | SDK 狀態 | ONVIF 支援 | 優先適配策略 | 特殊能力 |
|---|---|---|---|---|
| **海康威視 (Hikvision)** | ✅ DS-SDK / ISAPI / EasySDK | ✅ Profile S/T | L2 為主、L1 為輔 | 智慧事件(人車分離)、行為分析、ANPR |
| **大華 (Dahua)** | ✅ DMSS SDK / DSS SDK | ✅ Profile S/T | L2 為主、L1 為輔 | 熱力圖、SMD Plus、PTZ 智慧追蹤 |
| **雄邁 (Uniview/Unv)** | ✅ EasySDK | ✅ Profile S/T | L1 為主、L2 補充 | Smart 行為偵測 |
| **Axis** | ❌ 無公開 SDK | ✅ Profile S/T | L1 | VMD4 事件、ACAP 計算平台 |
| **Arlo / Ring / Nest** | ❌ 雲端封閉 | ❌ 不相容 | 不支援（需雲端存取） | - |
| **雜牌/通用** | ❌ | ⚠️ 部分 | L3 | 手動 RTSP URL |
| **CVI/TVI/AHD（類比+網路）** | 各廠私有 | ❌ | 不支援（需硬體擷取器） | - |

> 產品初期支援：**海康 / 大華 / Axis / ONVIF 通用**（覆蓋 90%+ 市場）。
> 雄邁/其他品牌以 L1 ONVIF 為主。

#### 7.9.4 品牌能力 Profile 表（資料庫）

```sql
-- 品牌/型號能力註記表（離線開發 + 設備探索時動態合併）
CREATE TABLE vendor_capabilities (
  id INTEGER PRIMARY KEY,
  vendor TEXT NOT NULL,          -- "hikvision" / "dahua" / "uniview" / "axis" / "generic_onvif" / "generic_rtsp"
  model_pattern TEXT NOT NULL,   -- "DS-2CD2xxx" / "*" (萬用) / "NVR-xxx"
  adapter_layer TEXT NOT NULL,   -- "sdk" / "onvif" / "rtsp"
  sdk_version TEXT,              -- 支援的 SDK 最低版本
  supported_codecs TEXT,         -- JSON: ["h264","h265"] 
  max_streams INTEGER DEFAULT 3,
  max_resolutions TEXT,          -- JSON: ["1920x1080","3840x2160"]
  max_fps INTEGER DEFAULT 30,
  ptz_support INTEGER DEFAULT 0,
  audio_support INTEGER DEFAULT 0,
  audio_codecs TEXT,             -- JSON: ["aac","g711a","g711u","pcm"]
  smart_events TEXT,             -- JSON: ["motion","line_cross","intrusion","face_detect"]（品牌特有）
  firmware_upgrade_method TEXT,  -- "onvif" / "sdk" / "http" / null
  notes TEXT,                    -- 備註（已知相容性問題等）
  UNIQUE(vendor, model_pattern)
);

-- 設備探索時動態寫入（未知型號 fallback 到 generic_onvif 或 generic_rtsp）
```

- **離線型號資料庫**：內建前 50 大型號（海康 20+ 大華 20+ 其他 10+）的能力資料
- **動態探索補充**：探索到新型號 → 試探性呼叫 → 寫入 `vendor_capabilities`（自動學習）

#### 7.9.5 串流參數差異與統一管理

- 不同品牌的 RTSP URL 格式、Profile 名稱差異 → 統一由 `IDeviceAdapter.BuildRtspUrl()` 產生
- 串流參數（編碼/解析度/碼率/GOP）差異 → 品牌專屬值存 `stream_caps` JSON；設定 UI 顯示此型號「可用範圍」
- GOP 差異：部分品牌預設 GOP 過大（4-5s）→ 自動打 `force_key_frames`（§3.2）或提示使用者

#### 7.9.6 PTZ 指令差異轉譯

不同品牌的 PTZ 協議差異極大（ONVIF PTZ vs 私有協議）：

| 指令 | ONVIF 標準 | 海康私有 | 大華私有 |
|---|---|---|---|
| 絕對移動 | ContinuousMove + Pan/Tilt | ISAPI PTZ cmd | DMSS API |
| 巡視(Tour) | ONVIF Tour | 海康巡航 | 大華巡航 |
| 點擊跟蹤 | 有限 | ✅ 智慧追蹤（需 SDK）| ✅ SMD 追蹤（需 SDK）|

- ONVIF 標準 PTZ 在 L1 完成大部分操作
- L2 SDK 擴充點擊跟蹤、智慧追蹤等高級 PTZ
- UI 端隱藏差異：使用者操作統一，Adapter 內部轉譯

#### 7.9.7 健康監控差異與統一匯報

不同品牌回報健康的方式不同：
- ONVIF：`GetDeviceStatus` / `GetSystemDateAndTime` / Events（硬碟狀態）
- 海康 SDK：`NET_DVR_GetDeviceConfig`（CPU/溫度/風扇/UPS）
- 大華 SDK：`dhlmaster_hdd_info`、CPU 溫度
- 統一匯報格式：`DeviceHealthSnapshot`（溫度/硬碟/網路/功耗/運作時間）→ UI 一致呈現

#### 7.9.8 品牌 SDK 管理（部署與生命週期）

- 各品牌 SDK DLL 放置於 `Sdks/<vendor>/` 目錄
- 適配器以 MEF（Managed Extensibility Framework）或策略模式**動態載入**
- SDK 載入失敗 → 自動降級 L1（ONVIF）→ 降級 L3（RTSP），永不導致系統崩潰
- SDK 版本管理：`vendor_capabilities.sdk_version` 記錄最低需求版本

#### 7.9.9 未來擴充：自訂適配器 API

提供 **REST/WebSocket 介面**或 **C# SDK**，讓客戶自行開發私有品牌適配器：
```csharp
// 客戶自訂適配器（后期擴充）
[Export(typeof(IDeviceAdapter))]
public class MyCustomAdapter : IDeviceAdapter { ... }
```
此為產品化階段的長期策略，不影響核心交付。

#### 7.9.10 多廠牌實機容錯（已實作）

L1 ONVIF 走 Profile S 標準並對非標準實作容錯，不倚賴單一廠牌；核心落在 `HeliVMS.Devices/Onvif/`。

- **端點解析多路徑**（`OnvifEndpointResolver`）：候選埠 80/8000/8080/2020/8899/34567/5000，device_service／Media／PTZ 多路徑候選，並以回應 XAddr 反向校正；GetCapabilities 缺席時退回 `GetServices`（ONVIF 2.x）再退回實地路徑探測（`OnvifDeviceService.TryResolveServiceAsync`／`ProbeServicePathAsync`）。部分設備的 `GetCapabilities` 不含 Media／PTZ 節點卻完整支援 `GetServices`。
- **認證自動降級**（`OnvifAuth`）：WS-Security PasswordDigest ↔ PasswordText，HTTP Digest ↔ Basic；依 `401`／SOAP Fault 逐級重試。部分海康於 WS-Security 被拒時僅接受明碼 UsernameToken。
- **WS-Security 時鐘偏差自動校正**（`OnvifClientOptions.AutoClockSkew`，預設開）：設備時鐘與伺服器偏差過大時，PasswordDigest 的 Created 時間戳會落在設備容忍窗（常見 ±5 分鐘）之外，Fault 為 `sender not authorized`；此時以**匿名** `GetSystemDateAndTime` 量測偏差（偏差 < 1 分鐘不採用），後續請求以 `DateTime.UtcNow + skew` 產生時間戳。由 `GetInfo_設備時鐘偏差過大_匿名查詢設備時間校正時間戳後成功` 與 `GetInfo_設備時鐘偏差但關閉自動校正_仍回報未授權` 行為測試守護。
- **Fault 分級**：`IsWsAuthenticationFault`／`MapFault` 同時檢視 Fault Code 與 Fault Reason Text 的 `not authorized`，避免廠牌把授權失敗包裝成泛用 DeviceFault。

> 尚未實作（列為後續）：Media2／Analytics 服務、廠牌專有 API（Hikvision ISAPI、Dahua CGI）、`vendor_capabilities` 離線型號庫。ONVIF Imaging 已在設備工具列完成（§45～§48）。

---

## 8. UI / UX 設計（專業美觀）

### 8.1 設計語言與方案

- 基底：**Fluent Design 風格深色主題**，搭配 **WPF-UI**（github.com/lepoco/wpfui，MIT）作為現代控件基底，自訂監控領域專屬樣式，避免「工程樣板」感。
- 備選控件庫：HandyControl（rich）、ModernWpf（Fluent）、MaterialDesignInXaml（若走淺色 Material 路線）。
- 字型階層：`Segoe UI Variable` + 中文 `微軟正黑體`；標題/副標/正文/指標 4 級字階。
- 核心理念：**資訊密度高但呼吸感清楚**（8pt 間距網格）、**狀態一眼可讀**、**操作三秒內到達**。

### 8.2 主題令牌（Design Tokens，M1 即建立）

統一集中於 `Themes/Tokens.xaml`，杜絕散落硬編碼：

| 令牌 | 色彩 | 用途 |
|---|---|---|
| `BgBase` | #0F1115 | 主背景 |
| `BgPanel` | #171A21 | 側欄/工具列 |
| `BgTile` | #1E232C | 監看格 |
| `Accent` | #3B82F6 | 選中/焦點/錄影鈕 |
| `StatusOk` / `Warn` / `Alarm` / `SignalOff` | 綠/黃/紅/灰 | 統一語義狀態（不得混用他色）|
| `TextPrimary` / `TextDim` | 近白 / 60%白 | 層級對比 |

### 8.3 主視窗布局（可演化）

```
┌────────────────────────────────────────────────┐
│ 頂欄  品牌標誌  狀態指示(錄影/時間同步/磁碟)  設定 │
├────────────┬───────────────────────────────────┤
│ 左側       │  監看區：1/4/9/16/25/32 分屏       │
│ 設備樹     │  ├ 單路放大浮窗(可拖至副螢幕)      │
│ (群組/通道/ │  └ 拖放通道 ≡ 分屏格調整          │
│  即時狀態) │                                   │
├────────────┴───────────────────────────────────┤
│ 底部時間軸列：監看/回放 Tab、播放控制、縮放滑桿   │
└────────────────────────────────────────────────┘
```

- 全視窗 DPI 感知（Per-Monitor V2），多螢幕正確縮放。
- 側欄可收合；監看區採「響應式格線」自適應留白。

### 8.4 即時監看互動（UX 重點）

- **拖放分屏**：左側通道直接拖入分屏格；分屏格間拖移交換位置；右鍵格面可置換/移除。
- 雙擊即單路放大；再次雙擊還原；放大浮窗可 `Alt+拖` 拖到副螢幕（無縫續看，不重開流）。
- 格面 hover 顯示迷你工具列：錄影開關、快照、**揚聲器(即時語音)**、立即回放、電動變焦畫中畫。
- OSD 浮水印：通道名 + 牆鐘時間 + 主/次流標示 + 錄影紅點計時（專業感與證據力來源）。
- 切分屏與重排全部**無閃爍、零重建**（同一通道 Session，僅更換渲染目標—見 §3.3）。

### 8.5 回放工作台（Playback Workspace，核心介面）

回放不是「看影片的副視窗」，而是獨立工作台，採用商用 VMS 佈局。

```
┌───────────────────────────────────────────────────────┐
│ 上區：回放牆（1/2/4 路同步）                             │
│   主畫面(大) + 次畫面縮放可拖；每路 OSD：通道名/真實時間 │
├───────────────────────────────────────────────────────┤
│ 中區：時間軸導航                                        │
│   ┌ 主時間列：刻度 / 縮放滑桿 / 滾輪無級縮放(日→秒)      │
│   ├ 通道色帶列：每通道一橫排，有錄影/無錄影/事件高亮      │
│   └ 選擇區間窗：拖拽起止手柄 + 播放頭(菱形)              │
├───────────────────────────────────────────────────────┤
│ 底區：控制列 + 側欄 Tab                                 │
│   ⏮◀⏸▶▶⏭  速度(0.5×–16×)  逐幀  書籤  搜尋  匯出       │
│   [事件列表] [書籤列表]（可收合側欄）                     │
└───────────────────────────────────────────────────────┘
```

**時間軸導航（專業 VMS 標準）**
- 主時間列 + 通道色帶列分離：主刻度共享，色帶按通道橫向排列，多路同時比對一目了然
- 無級縮放：滾輪 1 天→10 分鐘→1 分鐘→10 秒，縮放中心跟隨滑鼠游標
- 播放頭為**關鍵幀吸附**（吸附 I-frame，見 §3.4），使跳轉瞬間出畫
- 拖拽選取範圍 → 立即鍵可「重播此段 / 匯出此段」

**播放控制**
- 速度 0.5×–16×（mpv `speed`，硬解不卡）；逐幀 `←`/`→`
- 前後跳 10s / 1min / 10min 快捷鍵；「跳至事件」從側欄單擊直達
- 暫停時畫面保留，可直接右鍵做**該幀快照**

**多路同步回放**
- 1/2/4 路並排，全部鎖定**同一播放頭**（同軸時間比對：進出貨、多鏡頭交叉）
- 任一畫面點選即為主焦點（時間戳/音量跟隨）

**搜尋與側欄**
- 事件列表：時間線反白的警報/斷線/書籤，點擊跳轉
- 書籤：右鍵「加入書籤」+ 筆記，側欄管理（重命名/刪除/跳轉）

**匯出與證據**
- 匯出精靈：範圍(拖拽/手輸)、格式(MP4/AVI)、浮水印(通道/時間/操作者)、SHA-256 hash 附檔
- 快照存檔即完成；全程保持 A/V 同步（音訊選軌 AAC）

**效率設計**
- 全鍵盤可操作：格面 `1–4` 選路、`Space` 播放/暫停、`F` 逐幀、`B` 書籤、`E` 匯出
- 拖入分屏「立即回放」直接進入此工作台並定位至該時刻
- 回放時錄影不間斷（獨立 Session，見 §3）

**驗收清單**
- [ ] 時間軸拖拽跳轉 < 300ms 出畫（含跨段）
- [ ] 4 路同步 + 16× 播放不掉幀
- [ ] 任意「無錄影」區間色帶灰顯示，點擊有明確反饋

### 8.6 動效與回饋

- 統一 `Duration=0.15–0.2s` 緩動：視窗開啟淡入、分屏格過場、狀態燈變化。
- 所有可點擊元素 hover/按下/pressed 三態；狀態燈用脈動（錄影中）但節制，避免干擾。

### 8.7 美觀驗收（做對的檢查表）

- [ ] 32 路滿屏下視覺不吵雜、狀態仍可辨識
- [ ] 螢幕錄播示範看不出「工程 UI」感（無默認 WPF 風格殘留）
- [ ] 深色主題無死黑大塊、對比度 WCAG AA
- [ ] 新用戶 30 秒內能完成：加一通道→分屏→開始回放

> 主題系統在 M1 建立，UI 元件隨里程碑漸進美化，不後補。

---

## 9. 設定與管理介面（Admin Console）

管理介面的專業在「組織與可操作性」——所有功能可視化收斂，避免設定深水區。

### 9.1 設定控制台分類導航（左側）

```
設定控制台
├─ 總覽        系統狀態、錄影概況、容量趨勢、健康告警
├─ 設備        設備列表 / 探索嚮導 / 批次套版 / 韌體
├─ 通道        串流參數、用途(§7.2)、錄影策略、AI 開關
├─ 錄影與儲存  錄影目錄、區段長度、保留策略、容量估算器(§11.2)、磁碟保留空間
├─ 事件與 AI   AI 引擎、偵測類別、ROI、通知
├─ 帳戶與安全  角色/權限、密碼政策、稽核檢視器(§11.5)
├─ 系統        NTP/時區、開機自啟動、服務狀態、升級、備份還原
└─ 維護        磁碟健康(SMART)、日誌、診斷包匯出
```

### 9.2 設計原則

- **常用 vs 進階分離**：一級頁只保留高頻操作；低頻（韌體、RAID、升級來源）折疊於「進階」
- **生效語意分明**：串流/錄影參數＝「套用後生效」；影像/PTZ＝「即時調試」；中斷性變更需二次確認
- **每個設定項標準化**：微文案 + 合理預設值 + 內建驗證（非法值即時標紅阻擋）+ 友善錯誤訊息
- **批次第一**：所有「設備/通道級」設定預設提供「套用到所選/全部」，與 §7.2 批次套版一脈相承
- **權限門**：安全/稽核/韌體/刪除類只對管理者可見可改（配合 §11.4 角色）；變更寫 audit_log
- 設定表單風格：欄位→ 說明 → 預設值三欄，深色一致於 §8 主題

### 9.3 重點畫面設計

**(a) 設備探索嚮導（摺疊式 Wizard）**
掃描結果表（IP/品牌/型號/可接入）可多選 → 一組帳密 → 自動建通道；
失敗列就地顯示原因與單列重試，不全流程重來。

**(b) 影像調試頁**
「調整前 / 調整後」即時分割對比（承 §7.3 快照對比）；滑桿即時回饋、一鍵還原出廠。

**(c) 錄影策略編輯器**
每通道：錄影模式(全時/排程/事件)、保留天數、質量；
週排程用 7×24 矩陣滑鼠拖曳填色；底部收縮顯示**容量估算器**結果（此配置約可存 X 天，§11.2）。

**(d) AI 設定**
引擎選擇（ONNX CPU / GPU / 外掛）→ 偵測類別勾選 → 每通道開關 → ROI 區域繪製 → 靈敏度滑桿；
L2 比對（人臉/車牌）置「進階·需權限」區，預設關閉（§5.1 法遵）。

**(e) 帳戶與稽核**
角色權限樹（管理者/操作員/檢閱者）、密碼政策（強度/期限/鎖定）；
稽核檢視器：時間/操作者/類別過濾 + 匯出。

**(f) 系統**
時區與 NTP、開機自啟動、服務健康、升級來源與版本檢查、設定+索引備份與還原、診斷包下載。

### 9.4 設定可搜索

- 全控制台 `Ctrl+K` 設定速查（輸入「保留天數」「NTP」即直達）
- 分類可摺疊、內文錨點定位

### 9.5 設定儲存與可回滾

- 設定入 SQLite `settings` 表（key-value、分組、版本號）；每次變更寫 `audit_log`
- 重大變更前自動快照，可一鍵回滾至先前版本（配合 §11.5）
- 設定檔匯出/匯入（JSON）— 複製部署多台 NVR 用

**已實作（M308，schema v52）**：`SqliteStore` 新增 ambient transaction
（`InTransaction`），設定快照表 `settings_versions`（`snapshot` JSON／`key_count`／
`reason`／`actor`／`created_at`）。`SettingsRepository` 提供 `Snapshot`／
`ListVersions`（新到舊）／`Restore`（整份取代、找不到版本即拒）／`ExportJson`／
`ImportJson`（非 JSON 物件即拒），四者皆寫 `audit_log`（`settings.snapshot`／
`settings.rollback`／`settings.export`／`settings.import`，類別 `Config`）。
桌面端「備份與還原」頁（`SettingsWindow`）新增設定版本區塊：建立快照、匯出／
匯入 JSON、版本清單、一鍵回滾；**匯入與回滾前一律先自動快照**，且皆需管理員與
明確確認，匯錯檔或還原錯版本仍可退回。回滾採整份取代（先清空 `app_settings`
再寫回快照），置於單一交易內，失敗不留半套狀態。

### 9.6 驗收標準

- [ ] 新管理員 5 分鐘內完成：加設備→設錄影策略→開 AI→設通知
- [ ] 批次操作可一鍵套用 32 通道且可回滾
- [ ] 非法輸入全阻擋、錯誤訊息友善不崩潰
- [x] 每個設定變更有稽核軌跡，可回滾驗證

---

## 10. 開發藍圖（調度預計週數）

| 里程碑 | 內容 | 驗收標準 |
|---|---|---|
| **M1 骨架** | 方案結構、WPF 殼與主題、設定檔、Serilog、SQLite 初始化、**授權驗證骨架(§19)**；1 路 RTSP 拉流 → 監看 + `-c copy` 區段錄影 | 單路可看、可錄、斷線可重連；授權導入/驗證運作 |
| **M2 即時監看（核心）** | ChannelSession 池化、32 路並行、硬體解碼、抽幀、1/4/9/16/25/32 分屏、單路放大、數位放大 ePTZ(§17.3)、PTZ 控制台(§17.4)、拍照(§17.5)、狀態角標 | 32 路同時監看 CPU/延遲受控、切分屏順滑 |
| **M3 錄影與回放（核心）** | segment 索引寫入、自訂時間軸控制項、mpv 串接回放、倍速/逐幀、單路回放 | 選任意時間可回放、拖拽順滑、跨段無縫 |
| **M4 穩健性** | 配額清理、崩潰復原(.tmp 修復)、長時間穩定性測試 | 72h 連續錄影+回放穩定 |
| **M5 擴充-事件與AI** | L0 運動偵測、L1 AI 物件偵測(ONNX+漏斗)、事件中心、通知、AI 時間軸標記 | 32 路次流可同時觸發 AI 警報與預錄 |
| **M6 擴充-設備與完善** | ONVIF 探索/PTZ、設備精靈、匯出精靈、L2 模組(選購)、安裝包 | 新設備一分鐘內上線 |
| **M7 遠程與地圖** | WebApi + WebRTC 監看 + HLS 回放、Map View 平面圖、多語言 | 手機/瀏覽器可遠程監看與回放 |
| **M8 地圖、IO 與營運** | 電子地圖(§16.1)、警報 IO(§16.2)、證據包+數位簽章、備份/異地備援、事件工作流 | 空間視覺化+外部感測整合；證據具司法敘用完整性 |

---

## 11. 專業等級需求（產品化，7×24 營運）

核心功能做得再好，不足以成為「專業」產品；以下為營運等級的設計要求。

### 11.1 可靠性工程框架

| 面向 | 要求 |
|---|---|
| 進程分離 | **錄影核心 = 背景服務（Windows Service）**；WPF UI 為客戶端。UI 當掉不影響錄影 |
| 看門狗 | 服務與 UI 各自 watchdog；崩潰自動重啟，重啟後自動恢復全部通道錄影 |
| 寫盤保護 | 分段邊寫邊 `fsync`；先寫 `.tmp` 完成後改名；定期 `ffprobe` 抽查已封檔完整性 |
| 磁碟滿策略 | 三階段：預警(>85%)→ 優先刪事件段再刪全時段 → 最後「停新錄、保全證物」並告警；**不可盲目覆寫最舊** |
| 斷電復原 | 開機自啟動、缺損 `.tmp` 自簽修復或隔離、索引重建掃描 |
| 時間可信 | 設備/伺服器 NTP 校時；錄影時間以伺服器牆鐘為準並記錄偏移 |
| 連續運行 | 目標 99.9% 可用；零「單路故障拖垮全系統」 |

#### 11.1.1 現況與目標的差距（別把這張表當現況）

上表是**目標**，不是現況。錄影核心已有獨立服務 `HeliVMS.Agent`（`RecordingWorker`，2026-12-15 起可從設定中心安裝／啟動，2-2），但**預設部署仍以桌面 App 為主**：服務沒安裝或沒啟動時，錄影仍在 `HeliVMS.App` 程序內（`RecordingScheduler` + `SegmentRecorder`）。差距如下，避免後續有人以為已經服務化：

| 項目 | 目標 | 現況 |
|---|---|---|
| 進程分離 | 錄影核心為 Windows Service | **已具備（M321 服務本體 ＋ 2026-12-15 2-2 入口）**。`HeliVMS.Agent` 是獨立 Windows 服務（`UseWindowsService()`，`RecordingWorker`＋`RecordingOwnership` 租約仲裁）；設定中心「Windows 服務」卡片可**安裝／卸載／啟動／停止／查詢**（`AgentServicePlan`＋`AgentServiceControl`，需管理員；「切換誰錄」就是啟停服務）。服務執行時以優先序 2 搶下桌面（1）的租約，**關閉桌面仍繼續錄影**；服務未安裝或停止時錄影仍在 WPF 程序內，登出／重開機／崩潰會停錄（關視窗會先跳「最小化／離開」選擇，`OnClosing` → `ExitChoiceWindow`）。實機管理員驗證待操作員 |
| 開機恢復 | 開機自啟 | **已做登入自啟**。設定頁「關於」有勾選框，寫入 `HKCU\...\CurrentVersion\Run`，命令為 `"<exe>" --tray`，開機後縮匣不跳視窗。決策邏輯在 `AutoStartService`，Registry 存取在 `RegistryAutoStartStore` |
| 看門狗 | 崩潰自動重啟並恢復錄影 | **部分做（M320）**。崩潰只寫 `%TEMP%\helivms-crash.log`（上限 5 MB，由 `BoundedFileLog` 裁切）；而「錄影行程還在不在」改由心跳檔 + 看門狗判定（見下列），服務模式偵測到停擺會告警。**自動重啟僅在設了 `recording.watchdog.restart_exe` 時才拉起該執行檔**；未設時只告警（多數部署靠 SCM 復原／登入自啟）。服務未啟動時桌面關閉仍會停錄（2-2：設定中心可安裝／啟動服務，由服務接管錄影） |
| 心跳檔 | 錄影行程定期留心跳，外部可判存活 | **已做（M320）**。`RecordingHeartbeat`（`HeliVMS.Storage`）寫 `<資料根目錄>\recording.heartbeat`（原子替換：先寫 `.tmp` 再覆蓋，避免讀到寫一半的內容），內容為 `{UpdatedUtc, ProcessId, ActiveChannels}`。**由排程器每輪調和成功後寫一次**（`RecordingScheduler.WriteHeartbeat`，桌面與 Headless Agent 共用同一程式碼路徑，故不會漏寫），只在整輪成功後寫——每輪都擲例外不會被誤判成健康。刻意**不寫資料庫**：資料庫被鎖住（正是最需要告警的卡住）時仍寫得出來，且不連資料庫的輕量監看程式也讀得到。寫入失敗一律吞掉（只是維運訊號，不該讓錄影停擺） |
| 停擺告警 | 行程卡死／崩潰要通知 | **已做（M320／§59）**。`RecordingWatchdogMonitor`（`HeliVMS.Recording`）每分鐘讀心跳：超過 2 分鐘沒更新為 Stale、檔案不存在為 Missing（區分「從未啟動」與「曾啟動後停住」）。**只在狀態轉折時動作**：由正常轉異常寫一筆 `recording.watchdog` 稽核並（選配）重啟，轉回正常寫 `recording.watchdog_recovered`——每輪都寫會讓一台真掛掉的機器每分鐘灌一筆、把故障淹掉。判定（`RecordingWatchdog.Evaluate`）與副作用（Monitor）分離，可用「寫一個心跳檔、把時鐘往前撥」直接測。Headless Agent 以 `WatchdogWorker` 每分鐘驅動；轉折並可經通知中心外送（Webhook／SMTP／MQTT／Push／SNMP／team+），未設定通道時只落稽核與服務 log |
| 停滯可見 | 錄影失敗要告警 | **已做**。`SegmentRecorder` 連續 3 段失敗時觸發 `RecordingStalled`，`RecordingScheduler` 寫 `recording.stalled` 稽核。這條是必要的：ffmpeg 連不上時 `IsRecording` 仍為 true、稽核也已寫過 `recording.start`，沒有它則「攝影機離線」與「正常錄影」長得一模一樣。**延後收尾不算失敗**（`SegmentOutcome.FinalizeDeferred`：檔案被回放端鎖住、已保留暫存段並在背景完成）——它不累加連續失敗，否則一台正常錄影的機器每次有人回放最新一段就會發一次假告警，而螢幕上的 REC 一直亮著、三段檔案也都在 |
| 失敗退避 | — | 指數退避 5s→上限 5 分鐘。固定 5 秒重試會讓一台離線攝影機每天寫 17,280 筆 `corrupt`，16 台就是 27 萬筆，而 `segments` 同時是回放時間軸與用量統計會掃的表 |
| 磁碟滿策略 | 三階段 | **已做（M319）**。共用入口 `DiskPressureCoordinator`（桌面保留迴圈 + Headless Agent `RetentionWorker` 每小時各跑一次，讀同一份設定）：①**預警** 任一顆錄影磁碟已用 ≥85%（`DiskPressurePolicy.WarnUsedFraction`）→ 寫 `recording.disk_pressure` 稽核（**只在等級改變時寫一筆**，避免每圈灌雜訊），Agent 另留分級 log；②**事件證據優先保留**（2026-11-11 修正方向）保留清理的候選改走 `SegmentRepository.ListReclaimCandidates`（`recording_mode = 2` 事件段排**最後**，同層再由舊至新；`HeliVMS.Recording.RetentionService.Apply` 已改用）。原本的事件段排前是基於「事件段是全時段的補充」這個**不成立的前提**：錄影模式互斥，事件模式頻道只在事件窗口內錄影，那些片段是它唯一的畫面。修正前混用模式的站台在配額壓力下會先失去事件頻道的全部證據，而全時頻道好幾天的量原封不動（見 `docs/STORAGE-ALIGNMENT.md` §5.2）；③**停新錄、保全證物** 所有錄影磁碟都低於寫入門檻（`recording.min_free_bytes`，預設 2 GiB）時 **每一個開錄點**都跳過開新錄影機（**既有錄影不中斷**，只停「開新」）：排程器走 `diskFull` 閘門（`DiskPressureCoordinator.ShouldStopNewRecording`），監看牆的手動錄影（`ChannelSession.SetRecordingAsync`）2026-11-11 起也問同一道閘門——在那之前它只問授權，於是在滿碟上按錄影會建出一台每段都失敗的錄影機，而 `IsRecording` 只看迴圈有沒有結束（`_loop is { IsCompleted: false }`），REC 徽章亮著、只有一筆 `recording.stalled` 稽核。擋下時回 `RecordingGateResult.DiskFull = true`（`Decision` 刻意維持 `Valid`），`LicenseLimitNotifier` 才不會把它記成「已達授權上限」，並在狀態改變時寫 `recording.disk_full`／`recording.disk_full_cleared` 稽核。分級的整體等級取「最嚴重的一顆」（供回報），停新錄的判準則要求「每一顆」都危急（多磁碟站台不該因某一顆滿了就全面停錄）；磁碟狀態讀不到時 fail-open（不擋錄影）。三邊必須指向同一個資料庫（`DataRootLayout`），否則會各自判斷而索引互不同步 |
| 磁碟用量顯示 | — | 設定頁用量改讀 `SegmentRepository.GetTotalUsageSummary()`。原本是 `EnumerateFiles(recordingsRoot, "*.mp4", TopDirectoryOnly)`，而檔案在 `<頻道資料夾>/yyyyMMdd/` 兩層底下，所以長期顯示 0B |
| 介質／檔案損壞自我檢查 | 定期以 `ffprobe` 抽查已封檔區段完整性 | **已做（M318）**。桌面保留迴圈與 Headless Agent 各有一條每小時的迴圈，走共用入口 `MediaIntegrityCoordinator.RunConfigured`（讀 `recording.integrity.batch`，預設 5 段、設 0 停用）。以 `segments.checked_at_utc`（v54）記進度、只取 `status='final'` 且未檢查者分頁抽查，查過即前進。**只記錄、不改狀態也不刪檔**：保留清理的用量統計與汰除候選都以 `status='final'` 為準，標成 `corrupt` 會讓壞段同時退出兩者、變成永遠刪不掉的孤兒（磁碟照佔、用量少算）；故損壞／遺失只寫 `recording.integrity` 稽核，汰除仍交由保留清理 |
| 錄影資料夾命名 | — | **已做（M311）**。資料夾由舊制 `ch{id:000}` 改以**頻道名稱**命名（`RecordingFolderNaming`：清洗非法字元／尾端句點空白／Windows 保留名、同名者附加 `_ch{id}` 消歧且排序固定用頻道 id；錄影端與搬移端共用同一套規則，否則會互相搬來搬去）。既有站台由 `RecordingFolderMigrator` 於排程首次調和時搬正並回寫 `segments.file_path`（只掃 `file_path` 含 `\ch` 的舊制列，已正確命名的列在 SQL 就濾掉，穩定狀態回零列，避免千萬筆整表載入）（搬檔案不回寫＝既有錄影變孤兒，回放／備援／保留清理都只認索引路徑）；`Directory.Move` 失敗（檔案被佔用等）逐筆跳過、下次再試。`SegmentRecorder` 名稱從缺時退回 `ch{id}` |
| 分段長度 | — | **已做（M312）**。由寫死的 15 秒改為共用設定 `recording.segment_seconds`（`RecordingSegmentPolicy`，5–600 秒、預設 60），設定中心可調。排程與監看牆兩個 `SegmentRecorder` 呼叫點共用同一讀取。分段是檔數槓桿：15 秒單路一天 5,760 檔，60 秒降為 1,440 |
| 保留清理可擴充性 | — | **已做（M313）**。①`segments` 加複合索引 `idx_seg_status_time`（schema v53）——保留清理以 `status` 過濾、全域 `start_time` 排序，原本唯一的 `(channel_id, start_time)` 索引一個都用不上，等於每次整表掃描＋排序。②桌面與 WebApi 的 `RetentionService` 改以 `(start_time, id)` **游標**單調前進（`SegmentRepository.ListRetiredAfter`／`ListOldestFinalAfter`），受保存鎖定的舊區段夾在最舊端時能跳過、繼續往後清，不會卡在鎖住的前綴；WebApi 端並把 `GetTotalUsage()` 提到迴圈外（移除每刪一筆就重算 SUM 的 O(N²)）。③桌面端碰不到的候選（佔用／路徑汙染）由 `break` 改 `continue`，一個搬不動的檔不讓用量永遠降不下來 |
| ffmpeg 行程治理 | — | **已做（M313）**。`SegmentRecorder` 於 `WaitForExitAsync` 前先啟動 stderr `ReadToEndAsync`（管線緩衝滿會讓 ffmpeg 卡在寫入、永不結束而畫面照常），並在 `finally` `await proc.DisposeAsync()` 歸還行程／管線控制代碼（原每段漏一組 handle 直到 GC） |
| 排程重入 | — | **已做（M313）**。`RecordingScheduler` 新增 `SemaphoreSlim _reconcileGate`：`OnTick` 以 `Wait(0)` 跳過忙碌中的上一輪（計時器不等回呼結束，重疊會出現同頻道兩台 ffmpeg 搶區段檔、用量翻倍而 log 乾淨），公開 `ReconcileAsync` 以 `WaitAsync` 排隊；決策本體在 `ReconcileAsyncCore` |
| 回放查詢語意 | — | **已修正（M314）**。`SegmentRepository.ListByRange` 由「`start_time` 落在窗內」改為「與窗重疊」（`start_time < to` 且 `end_time > from`，未完成的段因無 `end_time` 退回只認 `start >= from`）。60 秒一段時，使用者從 10:00:30 開始回放，覆蓋到 10:00:30 的那段（start 10:00:00）原本整段被排除，HLS 播放清單與回放清單從下一段才開始，前 30 秒直接缺角而 log 乾淨。`PlaybackTimelineBuilder` 本來就把區段裁到窗內，印證這裡本該是重疊式 |
| 分段檔名唯一性 | — | **已修正（M314）**。`SegmentRecorder` 檔名由 `seg-HHmmss.mp4` 改為 `seg-HHmmssfff.mp4`。攝影機 RTSP 突然 EOF、ffmpeg 迅速以退出碼 0 結束時，下一段會在同一秒內開錄；秒級檔名讓第二段的 `File.Move` 撞名擲 IOException，被 catch 當成損壞段刪掉，該段影片直接消失、log 只有一筆 corrupt。逐段錄影循序阻塞，毫秒級足以唯一 |
| 分段長度真實性 | — | **已修正（M314）**。`SegmentRecorder` 的 `end_time`／`duration_sec` 改取真實收尾時刻（收尾前量牆鐘差），不再固定等於設定秒數。串流中斷時 ffmpeg 提早以 0 結束、檔案只有幾秒，舊寫法記成完整一段（如 60 秒），時間軸畫出沒有畫面的區塊、HLS `EXTINF` 過長讓播放器在檔案尾端空等。結束時間於雜湊前取得，避免大檔 SHA-256 被算進影片長度 |
| 保留清理錯誤可見性 | — | **已修正（M314）**。WebApi `RetentionService` 迴圈原本是空 `catch`；資料庫暫時鎖住或目錄權限異動導致單輪擲例外時，每一輪都被安靜吞掉，保留清理再也不真正執行、磁碟被灌滿而維運毫無線索（「一直失敗」與「一直沒事」在 log 上沒有差別）。改為 `RunOnceGuarded`：例外記 `LogError` 後繼續下一輪 |
| 索引庫空間回收 | — | **評估後不啟用（M314）**。SQLite 預設 `auto_vacuum=NONE`：刪除後的頁面留在 freelist、檔案不縮。讓既有庫改用 auto_vacuum 需一次性 `VACUUM`（整庫重寫、2× 臨時空間、期間鎖庫），對 NVR 啟動風險高；主要體積是影片檔（另由保留清理管理），`segments`／`alarm_events` 列很小、freelist 受峰值列數限制。`INCREMENTAL` 另需週期性 `incremental_vacuum` 呼叫者（目前沒有），只增加每次提交負擔而無回收，故維持現狀 |
| 稽核日誌保留 | — | **已做（M315）**。`AuditLogRepository.PruneOlderThan` 過去沒有正式呼叫端，`audit_log` 只寫不刪、永久累積。新增設定 `audit.retention.days`（預設 365、**0＝永久保留**），由保留清理依 `occurred_at` 汰除過期項；可經 `PUT /api/config`（`auditRetentionDays`）調整，並在 `/api/config/usage` 回報 |
| 事件錄音保留 | — | **已做（M315）**。`event_audio` 以 `event_id` 掛在警報事件上，但**沒有指向 `alarm_events` 的外鍵**（sqlite 建表時就不帶），刪事件不會連帶刪錄音，BLOB 只增不減。保留清理以同一條警報保管期限（`alarm.retention.days`）按 `started_at_utc` 汰除，連事件早已清除的孤兒錄音也一併帶走 |
| 中繼資料清理入口 | — | **已做（M315）**。把警報事件／事件錄音／稽核日誌的保管期限清理抽成 `HeliVMS.Storage.MetadataRetentionPruner`（純資料庫、不碰檔案系統），由 WebApi 與**桌面**兩條保留迴圈共用；兩把設定鍵（`alarm.retention.days`／`audit.retention.days`）與預設 365 也定義於此（`AlarmDaysKey`／`AuditDaysKey`／`DefaultDays`），WebApi `RetentionService` 公開常數改為別名引用，桌面設定中心「儲存」頁與保留迴圈引用同一組，避免兩端字串漂移。桌面迴圈過去只做配額（大小）與快照，且內嵌 Web 主機不掛背景保留服務（`WebHost` 以 `IncludeHostedServices=false` 建立），因此桌面部署下這些表從不隨時間汰除——現在桌面每小時一併清理；桌面不處理區段年齡（其大小策略是 `recording.quota_gb`，與 WebApi 的浮水印 `recording.retention.watermark_gb` 是兩套機制，刻意不混用） |
| 服務模式保留清理 | — | **已做（M316）**。Headless Agent（Windows 服務）過去只註冊 `RecordingWorker`（起／調和／停）與 `NtpSyncWorker`，**完全沒有保留清理迴圈**——沒有配額汰除、沒有暫存清理、沒有快照汰除、沒有中繼資料保管期限。以服務模式（無桌面、無 WebApi 主機）部署時，錄影檔與警報／事件錄音／稽核日誌會無上限成長，直到磁碟被寫爆才被發現，而日誌上不會有任何錯誤。新增 `RetentionWorker`（每小時）並與桌面共用 `HeliVMS.Recording.RetentionCoordinator`：一次協調配額汰除＋暫存隔離＋快照汰除＋中繼資料保管期限。配額／快照的設定鍵與預設值也集中於協調器（`QuotaGbKey`／`SnapshotDaysKey`／`DefaultQuotaGb`／`DefaultSnapshotDays`），桌面與 Agent 引用同一組以免漂移；`RetentionCoordinator.RunConfigured` 由 Agent 每圈從共用設定重推錄影根目錄（切換磁碟後下一圈即改認新根）。單圈例外只記錄並於下一圈重試，不讓服務停擺而中斷錄影。桌面 `MainWindow` 保留迴圈亦改用 `RetentionCoordinator.Run`，兩條路徑行為一致 |
| 設定中心關閉鈕統一 | — | **已統一（M321）**。無邊框最大化視窗一律以「右上角紅 ✕ ＋ Esc」關閉：六個子視窗完全沒有關閉鈕（偵測、遮罩、去魚眼、流切換、IO、對講）、六個只有文字關閉鈕；失去系統標題列後兩者都被讀成「這個視窗沒有出口」。契約由 `WindowExitContractTests`（18 個視窗）盯住 |
| 空間治理語意（保留空間） | — | **已改造（M322）**。設定中心「保留上限（GB）」改為「**磁碟保留空間**（`recording.min_free_bytes`，預設 2 GiB）**」**：保留的是「至少留多少可用」，由 `RetentionService.ApplyPressure` 在磁碟可用空間低於門檻時從最舊的段汰除。舊的總量配額（`recording.quota_gb`）停用：`Apply` 以 `if (quotaBytes > 0)` 守衛（協調器舎桌面傳 0），否則 `while (usage > quotaBytes)` 會把整顆錄影刪光而畫面寫「已套用」 |
| 事件錄影門檻 | — | **已接線（M323）**。`RecordingMode.Event` 以「最近 N 秒內有事件」為門檻（`recording.event_seconds`，預設 30）：`RegisterEvent` 記下觸發時間並踢一輪調和（否則閒置頻道要等下一個 30 秒 tick 才開錄，等到時觸發的畫面已經錯過），視窗過後下一輪調和停錄。刻意不做 pre-buffer：那會讓每一滾 Event 模式頻道常駐一條解碼管線，正是廊灯攝像機 RTSP 會話數的瓶頸 |
| 監看牆錄影方式指示燈 | — | **已做（M324）**。每格右上角一顆 11px 的燈（`WallModeDotPalette`：**紅＝全時、藍＝排程、綠＝事件（位移）、灰＝手動**）：全亮＝現在真的有錄影工作階段，壓暗（0.35）＝這個模式當下不錄（排程時段外、事件未觸發、手動待按）——「該錄而沒錄」與「本來就不錄」以前在牆上長得一模一樣。顏色不是唯一管道：左下角徽章同時寫出「名稱 · 全時 ●REC（排程外）」（`WallBadgeTextPlanner`＋`ModeLabel`），兩個工具提示也各寫一次。監看牆層級的 REC 徽章改置中（原本貼右上角，會蓋住最右上那一格的燈）。|
| 群組頁籤空格殘影 | — | **已修正（M325）**。群組只設 2 支攝影機卻用 4 分割，切換群組再回來後第 3、4 格會「串」著另一支攝影機的畫面。三個原因：①`OnLayoutChanged`（兩個頁籤記住的格數不同時走的那條）自己實作了一次改派、漏掉 `ClearCellsBeyondChannels`，`RebuildCells → ApplyCellStateAfterRebuild` 就把上一頁籤的 `_bitmap` 重新投影到新格子；②`ReconcileAsync` 的卸下條件「`Cell < count`」放過了前一頁籤 16 分割、格位編號 4 以上的工作階段；③影格事件只帶格位、不帶頻道。修正：`RebuildCells` 結尾一律清空超出群組的格子；`OnLayoutChanged` 改走 `ApplyWallAsync`（切頁籤與改佈局共用一個入口）；卸下條件改為 `Cell >= 0`；影格事件改帶 `(Cell, ChannelId, Frame)`，畫面端比對 `_cellChannel[cell]` 才畫。|
| ONVIF 搜尋與批次加入 | — | **已做（M326）**。搜尋欄位改收「搜尋表達式」：單一 IP／主機名、CIDR（192.168.1.0/24）、末碼範圍（192.168.1.1-50）、完整範圍、逗號分隔混合（`DiscoveryAddressRange`，上限 512 並明確回報截斷）；`DiscoverySweep` 並行探測（預設 16、硬上限 32），`DiscoveryClient.ProbeAddressAsync` 為短逾時單位址探測（700ms 單播 WS-Discovery、之後 80/8000/8080/2020 各 2 秒；401 也算找到）。清單每列可勾選，「批次加入」由 `OnvifEnrollmentPlanner` 逐台解析主／子碼流（做不做解析度探測：每台 45 秒的 ffprobe 會讓批次變成幾十分鐘），單台失敗不中斷整批；單台與批次共用 `Candidates` 一個出口。|
| ONVIF 搜尋：逐網卡多播與 TCP 預檢 | — | **已做（M332）**。多播探測改為**逐網卡**送出（`MulticastSourceAddresses`：Up 且支援多播的 IPv4 介面；環回只在沒有實體位址時用；都沒有才退回不綶定），結果以 `OnvifDiscoveryIdentity`（裝置 UUID 優先、退回 XAddr）合並去重；掃描的每一位址先做 TCP 預檢（`OnvifPortScan`，單埠 300ms）再對有回應的埠做 ONVIF 探測，埠清單因此能擴到`OnvifEndpointResolver.CommonPorts`（8899／34567／5000）。|
| 回放時間基準：檔案自己的影格時間戳（M333） | — | **已做（M333）**。回放的節奏與「這一格是哪一刻」改以檔案自己的封包時間戳為準（`HeliVMS.Media.FrameTimestamps` 讀 `packet=pts_time`，`HeliVMS.Recording.PlaybackFrameTiming` 把影格序號對到內容毫秒；依路徑＋長度＋mtime 快取，多路同時開播只探測一次）。現場實測名目 15fps 實送 12.5fps、名目 30fps 實送 13fps：舊算法（影格序號 ÷ 名目幀率）讓各台以 1.0×／1.2×／2.3× 前進，母鐘與各格都自認同步（「各播各的」）。空隙（相機斷流）如實呈現為停格，不再被壓成快轉。次畫面播完檔案而母鐘仍在同一索引段時停住不重開（段長是牆鐘值，實測每段多達 +12 秒）；取消一律回報 `completed: false`（否則「停止」被當成「已播畢」，按播放會從段首重播）；逐幀步長取檔案裡真的相鄰兩格。**不可改用 `-fps_mode cfr -r <avg>`**：實測這個 ffmpeg 在有 5 秒空窗的檔案上會把空隙後的第一格多停一倍時間（時間軸悄悄位移）。 |
| ONVIF 精靈的帳密預填（M334） | — | **已做（M334）**。新增攝影機時帳密由系統裡已經在用的那一組帶入（`OnvifCredentialPlanner`，純函式）：位址指向已知設備就用那台的（最特定的訊號），否則用全機隊最常用的帳號＋密碼組合；上次記住的帳號若與機隊不同則只填帳號、密碼留空（遮罩欄填錯看不出來，比留空更糟）。密碼仍不寫進 `app_settings`（只在 `devices` 以 DPAPI 保存），設定備份／跨機還原因此不受影響。工具提示原本寫「通常為 admin」，對現場機隊（7 台 VIVOTEK 都是 `root`）是錯的，已改為描述實際行為。 |
| 即時監看的延遲量測（M335） | — | **已做（M335）**。現場只說得出「畫面會延遲」，而延遲有三段：攝影機／網路／解碼緩衝（本機量不到）、本機管線積影格（畫面愈拖愈舊）、UI 佇列積影格。`%TEMP%\helivms-live.log` 每 5 秒一行（`LiveViewDiagnosticLine`，上限 512KB）分開記錄：`read/emit/drop` 每秒率、`backlog=`（由 `-progress` 的 `out_time_us` 與牆鐘差推得的本機落後）、`age=`（畫面年齡）、`shown=` 與解析度。實測現場 6 台 640×360 子碼流約 10fps：`read≈shown`、`drop=0`、`age` 20–150ms ⇒ 本機沒有落後（延遲在攝影機／網路）。絕對延遲在本機量不到（ffmpeg 會把輸出時間歸零，`-copyts` 也一樣），所以不編數字：量不到就顯示「—」；`-progress` 的行必須被過濾，否則真正的失敗原因會被擠出診斷尾端。 **顯示上限改用令牌桶**（`FrameRateGate`，burst 2 張）：舊的「距上一張至少 1/上限 秒」把每一批抖動的第二張都丟掉，實測 `read=15/s` 卻只 `shown=5–10/s`（比攝影機原本還頓）；修好後同一組鏡頭變成 `read=15/s`、`shown=15/s`、`drop≈0/s`。`FrameRateMeter` 同時拒收同毫秒的重複影格並把值夾在上限內（抖動時曾算出 772/s）。 |
| 多路回放到 64 路：每一格的解碼預算（M336） | — | **已做（M336）**。面板擴到 1／2／4／9／16／25／36／64；每一格依格數套用解碼預算（`PlaybackWallBudget`，純函式）：縮放寬度（960→256）、顯示上限、解碼執行緒數，36 格以上再切到**只解關鍵影格**（`-skip_frame nokey`）。實測（本機 8 核心、同時在錄 6 路）：64 路原生解析度＝每格 1fps 且搶光錄影 CPU；硬體解碼只到 2.5fps；只解關鍵影格時 64 格首格12 秒內到齊、之後每格每 2–20 秒（＝GOP）換一張。對時容差必須一起放寬（`PlaybackSyncPlanner.OverviewDriftToleranceSeconds`＝30 秒），否則 64 條行程每 150ms 重開一次。縮放的高度自己算（取偶數）：回報給 UI 的影格尺寸必須與 ffmpeg 輸出完全一致，差一個像素就是每張影格錯位。硬體解碼沿用 `decode.hwaccel`，一次失敗全域冷卻五分鐘。 另加每 5 秒一行回放取樣（`%TEMP%\helivms-playback.log`，`PlaybackPaneDiagnosticLine`：每格 shown／drift／restarts／frame／kf／生效容差），以及次畫面 OSD 的更新間隔（4 次/秒；64 格每張影格重寫 TextBlock 是每秒上千次的白工）。 |
| 回放讀數到毫秒＋多路同步 | — | **已做（M328）**。讀數與 OSD 改為 `18:25:32:015`（最後一欄是那一張影格的毫秒，來自影格 PTS；共用 `HeliVMS.Shared.PlaybackClock`）；多路同步容差 1.5→0.4 秒（`DefaultDriftToleranceSeconds`）並補償每格自己的啟動延遲（`CompensatedOffset`；首張影格到達時以 `NextLatencyEstimate` 更新），等待首張期間不做漂移判定（`ShouldReseek`，否則會每 150ms 重開 ffmpeg）。|
| 回放控制列 | — | **已擴充（M329）**。上一段／上一張／下一張／下一段四顆按鈕（PageUp／PageDown、Shift+F／F）、循環勾選（播完回到本次播放的起點；有選取區間就循環該區間）與「立即同步」按鈕；逐帧與跳段共用`PlaybackSeekPlanner`、`DaySegments` 單一一份查詢。|
| 回放：跨日續播、偏好記憶、方向鍵 | — | **已做（M330）**。自動接續開啟時，當天播完會接著播隔天的第一段（`ContinueToNextDayAsync`，最多往後找 7 天），換日走非同步漏斗 `ReloadForPlaybackAsync` 並抑制 SelectedDate 事件；回放偏好（`playback.speed`／`playback.split`／`playback.auto_advance`／`playback.loop`）改動當下寫回、還原經 `PlaybackPreferenceValues`（壞值退回預設）；鍵盤補齊 Home／End（當天首尾段）與 ↑／↓（上下一段）。|
| 回放：事件跳轉、回到現在、記憶頻道 | — | **已做（M331）**。下一個／上一個事件（`N`／`P` 與兩顆按鈕，`PlaybackEventNavigation.NextIndex`）只移動事件清單選取，由 `OnEventSelected` 走既有的 `PlaybackSeekPlanner.ResolveAt` 落點規則；「回到現在」跳到今天目前時刻所在的段（同一份落點規則，並抑制 SelectedDate 事件）；上次檢視的頻道存 `playback.channel_id`（開窗時「指定頻道」優先）。|
| 匯出時刻與範圍裁切 | — | **已修正（M327）**。現場回報：設 11:04:07.25～11:04:07.30（5 秒）卻得到 50 分鐘的檔案。原因二重：①`TimeSpan.TryParse` 讀不懂 `11040725`，舊版靜默退回 00:00–23:59:59（整天錄影都被並進成品）；②匯出從不裁切，整段整段地 concat。修正：`HeliVMS.Shared.ClockTime` 讀得懂 `HH:mm`／`HH:mm:ss`／`HH:mm:ss.fff` 與緊湊寫法 `HHmm`／`HHmmss`／`HHmmssff`／`HHmmssfff`（與分段檔名同一種），讀不懂就擋下並說出哪個字串；`ExportService` 以輸入端 `-ss`（`TrimStartSeconds`）＋ `-t`（`TrimmedDurationSeconds`）裁切（`-ss` 在 `-i` 之前）；concat 的 `inpoint` 實測在這個 ffmpeg 版本不生效，不得改用；回放帶入的區間也改寫到秒。|
| 回放日曆：整月沒有藍色時說明錄影已被汰除（M337） | — | **已做（M337）**。日曆把「當天有 final 段」的日期標成粗體＋藍字，而標記隨索引與磁碟的實況消失：D: 滿檔時保留策略汰除整個歷史檔案（實測攝影機 01–06 在 11/05 22:18 之前的錄影全部被刪，索引裡 11/04–05 有 400 多段標記 missing），日曆因此從「整個月都是藍的」變成「一格都沒有」且沒有解釋。`ApplyRecordingDayMarks` 在整月沒有藍色時，用新的 `SegmentRepository.CountByStatusInRange` 查該月的 missing 段數：**有 missing 段**＝曾經錄過、被汰除，就在提示列說出來（`Playback.RecordingsEvicted` 三語）；**沒有 missing 段**＝真的沒錄過（剛加入的頻道），不能說「被汰除」。 |
| 剩餘可錄時間（容量估算器 · 唯讀面） | — | **已做（2026-11-11）**。現場問「這顆碟還能錄多久」時唯一的答案來源：純函式 `HeliVMS.Recording.RecordingCapacity`＋量測入口 `RecordingCapacityService`（寫入量取自 `segments` 的 `final` 段，與壓力汰除共用 `RecordingVolume.WrittenBytes` 一份實作）。**三態**：`known`／`at_reserve`（可用空間已低於 `recording.min_free_bytes`，真的是 0）／`unknown`（量測窗內沒有寫入，顯示「—」而不是 0——「錄影沒在跑」與「磁碟滿了」的處置完全相反）。速率用**實測**寫入量（現場攝影機是變動位元率），分母是 `MeasurementBasis`（最早段起點→現在，夾在 10 分鐘與量測窗之間），半小時前才開始錄的機器若除以一小時會把剩餘時間報成兩倍；時長向下取整。設定中心「儲存」頁與 `GET /api/recording/capacity` 共用同一份計算。逐項對照 QCV8001 的容量公式見 `docs/STORAGE-ALIGNMENT.md`。 |
| 錄影磁碟健康（S.M.A.R.T.） | — | **已做（2026-11-11）**。「碟要壞了」與 §11.1 的「碟滿了」是兩種都會無聲吃掉錄影的失效，處置相反（換碟 vs 清檔）。`HeliVMS.Storage.DiskHealth`（純函式：解析 ATA 屬性區 12 bytes × 30 項，屬性 5 重新配置／197 待重新配置／194 溫度／9 通電時數；`Worst` 未知不掩蓋已知）＋`WmiDiskHealthSource`（磁碟區→分割區→實體碟，再以 `PNPDeviceID` 對上 `root\wmi` 的 `FailurePredictStatus`／`ATAPISmartData`，每段各自 fail-open）＋`DiskHealthCoordinator`（只回報錄影磁碟；等級改變才寫 `disk.health` 稽核）。**`Unknown` 與 `Healthy` 分開**：非管理員、控制器不外露、RAID/USB 橋接都讀不到 S.M.A.R.T.，把未知印成健康會讓畫面一片綠而硬碟正在重新配置磁區。`Failing` 只看控制器預測故障與待重新配置磁區 ≥1；已重新配置磁區或 ≥55°C 算 `Warning`。顯示於設定中心「儲存」頁、每小時提示列、Agent 分級 log 與 `GET /api/system/disk-health`。與既有機制互補：`DiskPressurePolicy`＝滿了、`MediaIntegrityChecker`＝已封檔區段的解碼抽查、本項＝硬碟自己的早期訊號。參考實作有 SMART 頁（`config/disk/information/smart`）但取樣機制在反編譯語料中無證據（見 `docs/STORAGE-ALIGNMENT.md` §5.3），故此項為自建、非協議對齊。守門：`DiskHealthTests`、`DiskHealthCoordinatorTests`、`DiskHealthContractTests`。 |
| 容量規劃（規劃面 · 採購） | — | **已做（2026-11-11）**。`RecordingCapacityPlanner`（純函式）：`Plan` 由路數／每路碼率／保留天數／流數／餘裕算出所需容量（算式與 §11.2 同一口徑，`Mbps / 8 × 86400 × 路數 × 天數`），`DisksRequired` 給採購清單（含容錯碟：鏡像＝資料碟一對一、RAID5 一顆、RAID6 兩顆，且各有最少資料碟數），`Evaluate` 回答「手上這幾顆夠不夠」（可用容量不足時回報 `Shortfall`——RAID 容損耗是最常被忘掉的一項）。輸入不合理一律回 `null`，畫面顯示「請輸入正數」而不是編一個看起來很精確的數字。與唯讀面（`RecordingCapacity`，實測）刻意分開。守門：`RecordingCapacityPlannerTests`（11 條，含把 §11.2 的 518 TB 更正為 51.84 TB 的那一條）。 |
| 第二螢幕鏡像牆（QC_Live 多螢幕對齊） | — | **已做三輪（`88d32a3`＋2026-11-11）**。①**鏡像不重解碼**：主牆已解碼的影格轉發到第二螢幕的格位，錄影仍只有一份（`RecordingScheduler` 不重複開）；②**分割與記憶**：右上角分割鈕 1／2／4／9／16（`MirrorWallBudget`，上限 16 因為鏡像只花每格一張 `WriteableBitmap` 的貼圖）、格數與來源在**改動當下**寫回 `wall.mirror.split`／`wall.mirror.group`；③**拔插**：`SystemEvents.DisplaySettingsChanged`——所在螢幕還在就只讓 Windows 重排、消失就搬到另一個非主螢幕、一個都不剩就關窗（不是縮成主螢幕上的小窗）；④**關窗同步取消主視窗勾選**（✕／Esc／拔插三條路都不走 toggle 分支，否則按鈕一直顯示「開著」）；⑤**徽章與錄影方式指示燈由主牆推**（`PushMirrorBadges`，掛在 `UpdateBadges` 的尾巴＝同一個一秒節奏），鏡像端不碰錄影方式／阻塞原因／色票；⑥**獨立頻道來源**：來源鈕可固定在任一個監看群組——為此影格過濾改為**比對頻道、且在格位過濾之前**（指定群組的頻道常常不在主牆格位上、`Cell = -1`），因為轉發發生在解碼執行緒上，鏡像端只放「待畫影格」並把 `WritePixels` 排回 UI 執行緒（每格最多一張在途）。 |
| ONVIF 搜尋：WS-Discovery 探測的線路格式（M338） | — | **已修正（M338）**。現場「多播搜尋一台都找不到」而手動輸入 IP 正常：`DiscoveryClient` 送出的根本不是 SOAP 封套（裸的 `<Probe>` 元素），命名空間還是 2009/01 配 2005/04 的 Action，真實設備（gsoap 等）直接丟棄——測試的假設備太寬容所以從未抓到。修正：SOAP 1.2 封套＋WS-Discovery 1.0（2005/04）＋WS-Addressing 2004/08＋`wsa:To`＝探索 URN（**單播探測也用 URN**，與 gsoap 的 directed probe 一致）＋`Types`＝`dn:NetworkVideoTransmitter` 並繫結 `dn` 前綴；解析端改 local-name、與命名空間無關（同時收 1.0／1.1 回應；`EndpointReference` 出現在兩種命名空間都認）。探測每 1 秒重送直到逾時（UDP 掉一個封包就整批找不到）。真機驗證（現場 VIVOTEK 公網單播）另外抓到名稱 scope 是百分比編碼（`name/VIVOTEK%20IP9164-HT`），`DiscoveredDevice.NameHint` 已用 `Uri.UnescapeDataString` 解碼；`XAddrs` 兩個（公網＋link-local）取第一個 http 條目。守門：嚴格假攝影機只回應合格的 SOAP 探測（`嚴格假攝影機只回應合格的SOAP探測`、`ParseMatch_ONVIF200504的回應也會解析`、`探測會重送而不是只送一次`、`ParseMatch_實機VIVOTEK回應的名稱會解碼且XAddr取第一個`）。 |
| 回放「正在錄的那一段」：續讀與延後收尾（M339） | — | **已做（M339）**。QCC 遠端回放看最新一段時，那段還在寫入（`seg-HHmmssfff.mp4.tmp`，索引列 status=`tmp`），而它同時被錄影端的收尾改名踩到。①**回放端**讀到 EOF 只是「現在寫到這裡」：`QctekPlaybackSession.TryResumeTemporary` 在「檔案真的變大＋重新查到的還是同一個檔名＋有晚於最後送出時刻的影格＋來源建得起來」時重開續讀，落點走 `QctekFrameAnchor.ResolveContinuation`（**不套 QCC prime gate 前移**、**不等關鍵影格**、丟掉已送出的影格）；回 `NO DATA` 會讓 QCC 讀檔器判 `access_remote.cpp(L:536) program fail!`，畫面停在那一格而兩邊日誌乾淨。每 5 秒診斷行的 `續讀=` 與 `重開=` 分開計數。②**錄影端**`File.Move` 撞 sharing violation（ffmpeg 開檔不帶 `FILE_SHARE_DELETE`，實測 error 32）先重試 5×200 ms，仍鎖住就保留 `.tmp`（**不刪檔、不標 corrupt**）交背景 `FinalizeWhenReleasedAsync`（1 秒×180），逾時由 `TemporarySegmentRecovery` 接手；正常與背景收尾共用 `FinalizeSegment`（段長取檔案自身長度）。改名必須排在取收尾時刻之前，否則「改名成功後才失敗」的補救路徑失效。守門：`QctekFrameAnchorTests`／`QctekPlaybackSessionTests`／`SegmentRecorderTests`（含 `tmp段讀到現在寫到的位置後會在檔案長大時續讀而不是回NO_DATA`、`暫存檔被回放端開著時會等它放開再改名`、`延後收尾不算連續失敗不會發出停滯警示`） |
| QCC 遠端回放拖到 live edge：等內容而不是回 NO DATA（M340） | — | **已修正（M340）**。現場「多分割把播放頭拖到最右邊就黑掉」：探針 `--seek-ms now-3s` 四路 4/4 FAIL（各五次 `NO DATA`、0 幀），而同一時刻的錄影內容比牆鐘晚 16 秒（該段 RTSP 建鏈＋段起點）——「拖到現在」是在要求尚未寫入的時刻。`QctekFrameAnchor.Resolve` 的 `CanPrime=false` 是為**已完成段**設計的（送落點前的關鍵影格過不了 QCC 的 prime gate，約 19 秒後關線），但對**還在寫的 tmp 段**應改成「等內容長過落點」；舊路徑把它當段尾 → NO DATA → `access_remote.cpp(L:536) program fail!`，那一格黑到重新開檔。`QctekPlaybackSession` 的 `reader is null` 分支只在 `segment.IsTemporary && !anchor.CanPrime` 時把這一個 READFILE 掛著（每 250ms 重查，檔案沒長大時走 `SegmentPacketTimes` 快取），內容到了就照正常路徑挑落點後第一個 gate 認得的關鍵影格送第一格；`TryResumeTemporary` 的 `Waiting` 也走同一等待，改名成 final 時立刻換段。上限 **30 秒**（20 秒不夠是量出來的：本機 12 路錄影＋解碼時內容落後 10–21 秒，而攝影機05 的關鍵影格間隔 6–10 秒——`seg-202259561.mp4.tmp` 的 78.1／88.1／98.1／104.3／110.6 秒——落點剛過內容尾端最壞要等 21＋10 秒；20 秒上限下攝影機05 在 04:24:11 等滿仍 `CanPrime=false` → NO DATA，30 秒上限下 08:59 四路全部出第一格，最慢 35.9 秒）。**到期那一輪仍要再探測一次**：攝影機04 在 17.5 秒那一次還差 2 秒、20 秒整追上，若等到上限直接回 NO DATA 就白等一輪；睡眠停在期限上、回圈後 `pendingRead = true; return true;`，下一次呼叫（`idleHoldMs` 已是上限）才放棄，總等待最多多一個探測時間（ffprobe 0.1–1.4 秒）。等滿放棄時另寫一行 `等了 N 秒仍不可prime（stored=… contentEnd=…）`，分開「攝影機真的落後」（09:01 攝影機05：stored=01:01:45、contentEnd=01:01:33）與「落點卡在兩個關鍵影格之間」。等待期間有命令就回去處理，`idleHoldMs` 送出一格或換落點歸零，只記一次等待日誌。守門：`落點還沒寫到的tmp段會掛著等內容寫進來而不是回NO_DATA`、`等待到期時仍會再探測一次而不是直接放棄`、`等滿仍不可prime時會留下落點與內容尾端的診斷`、`等待上限蓋得住實測的內容落後加上一個GOP`（反射讀 `LiveEdgeHoldDefaultMs`）、`tmp段沒有長大時不會重開來源而是回NO_DATA`（300ms 上限，逾時仍收斂回 NO DATA）。 |
| QCC 遠端回放跨過換段那一刻：索引有列、檔案還沒出現也不回 NO DATA（M341） | — | **已修正（M341）**。上一列只解決「段在、內容還沒寫到」。換段時錄影端 `BeginSegment` 先寫索引列，ffmpeg 連上 RTSP 才開檔：實測 2026-12-14 10:00 本機 5171（攝影機06）02 時第一段索引 `start=02:00:00.651`、`seg-020000651.mp4.tmp` 到 **02:00:05** 才出現，那 4.4 秒 `FindSegmentFrom` 找不到任何可播段（缺檔 tmp 被 `AppendTemporarySegments` 跳過）→ `NO DATA` → QCC 那一格黑到重新開檔；換段每五分鐘一次，十幾格同時看時幾乎隨時有一格正在換段。修正：`reader is null` 且查不到段時，落點離牆鐘 60 秒內（`LiveEdgeSegmentSlackMs`）就掛著等下一段建檔，沿用同一套 `TryHoldForLiveEdge`（命令檢查、重新查段、上限、單次日誌）；舊空檔差好幾小時，直接走原本的 `NO DATA`。`RunSync` 新增 `clock` 接縫。守門：`下一段還沒建檔時落點在現在附近會掛著等而不是回NO_DATA`、`落點在舊空檔時不會多等一輪才回NO_DATA`。 |
| QCC 遠端建置識別：NEMO 版本握手（E3） | — | **已做（E3，2026-12-15）**。現場主機只開 TCP 5170、沒有檔案通道，「遠端跑的是哪一輪建置」原本只能從行為推——而那個推論**在版本有 bug 時永遠是錯的**（實測：發行目錄那一份落後 main 十一輪，行為與最新版一模一樣；版本在同一條 `Directory.Build.props` 下永遠是 `0.1.0`）。`HeliVMS.Shared.BuildIdentity`：`Version`／`BuiltUtc`（**進入點組件自己的檔案時間**）／`StartedUtc`，單行 `Describe()`＝`<版本> <建置> <啟動>`（UTC ISO 8601；讀不到寫 `-`，不拿現在的時間冒充）；桌面系統匣、NEMO 握手、Headless Agent 啟動日誌共用同一份。NEMO 命令 `HELIVMS_BUILD`（QCC 從不送，不影響既有流程）回 `OK <版本> <建置> <啟動> `＋NUL；三種結果各自有意義：**完全不回**＝舊版還不認識、`FAIL `＝新版但主機沒接上身分、`OK …`＝完整答案。**分類器的坑**：這是第一個沒有空白的 raw 命令，而 `QctekPortMux.Classify` 把「第一個空白前的控制字元」一律當 HTTP，命令被轉給 Kestrel 回 400，探針對一個**認得**命令的新版印出「舊版」；可列印動詞後的 NUL 是 NEMO 終結字元，開頭就是 NUL 仍交給 HTTP。探針：`python scripts/qcc-playback-probe.py --host <ip> --port 5170 --build`（沒回應時印「舊版」並以 2 結束）。守門：`沒有參數的NEMO命令以NUL結尾時仍分到NEMO`、`版本握手回報版本建置與啟動三個欄位`、`沒有接上身分時回FAIL而不是安靜不回應`、`版本握手不影響原本的版本查詢`、`版本握手由共用身分回答`、`Agent啟動時把建置身分寫進日誌`。 |
| QCC 驗證工具的自測：UI 探針讀得到裝置清單，兩支工具都有 CI 回歸（D4／E2） | — | **已做（D4／E2，2026-12-15）**。回放對白的裝置／頻道清單是 `SysTreeView32`，每一列 owner-drawn，UI Automation 只給控件本身（`InvokePattern` 不支援）——「我開的是哪一台、哪一路」這個**目視確認唯一依賴的事實**原本只能從截圖猜。`scripts/qcc-ui.ps1 -Action tree`：`TVM_GETNEXTITEM` 走樹、`TVM_GETITEMW` 取文字、`TVM_GETITEMRECT` 取座標，選取項以 `*` 標記。兩個「成功但空白」的坑：指標必須 `VirtualAllocEx` 配置在**目標行程**（送本行程指標會回空字串，與空清單無法分辨）；WinForms 把控件包在 `WindowsForms10.SysTreeView32.app.0.…` 底下，類別要比對點號分段。第三個：`TVM_GETITEMRECT` 的 `RECT.left` 是**輸入**。自測：`scripts/qcc-ui-selftest.ps1`（13 條，自開 WinForms TreeView 當 fixture）與 `qcc-playback-probe.py --self-test`（16 條：三種握手形狀、媒體標頭 µs 欄位、FRAM 長度算術），都接進 CI 的建置之前（步驟 `Probe self-tests`）。突變驗證：`/1e6`→`/1e3` 探針 2 紅；類別比對拿掉點號分段 11/11 紅；`pszText` 指到 TVITEM 起點 8/13 紅（表頭與座標仍綠）。 |
| 服務讀不到裝置密碼（DPAPI CurrentUser → LocalMachine 遷移）＋密碼修正後重開錄影 | — | **已修（2026-12-16）**。現場：服務（LocalSystem）重啟後 12 路全 `DESCRIBE failed: 401 Unauthorized`——`devices.password_encrypted` 是舊版以 **CurrentUser** 範圍加密的，LocalSystem 解不開，`SafeUnprotect` 退回原密文（Base64）當密碼送給攝影機。修法：①`DeviceRepository.ReencryptSecretsToLocalMachine()`——能解開舊密文（＝當初加密的桌面使用者）就把該列改以 **LocalMachine** 重新封裝並寫回，解不開的列原樣保留；`MainWindow.OnLoaded` 啟動時呼叫一次（失敗不影響啟動）。②`RecordingScheduler` 新增 `_activeUrls`：每輪調和重算各頻道的實際 RTSP URL，與啟動時不同就收掉舊錄影機、讓啟動迴圈用新 URL 重開（舊行為：`RtspUrl` 只在 `StartAsync` 解析一次，修正密碼後停滯重試中的錄影機一直拿著舊密碼回 401 到服務重啟）。守門：`DeviceSecretMigrationTests`（3 條：CurrentUser 密文會被改寫且解得出原密碼、解不開的密文原樣保留、沒密碼的列不改寫；突變：改寫成原密文 → 紅）、`DeviceSecretScopeContractTests`（2 條：`OnLoaded` 會呼叫遷移、`Protect`/`Unprotect` 用 LocalMachine＋相容 CurrentUser；突變：拿掉呼叫 → 紅）、`RecordingSchedulerTests.攝影機密碼變更後下一次調和會用新憑證重開錄影`（突變：`urlChanged = false` → 紅）。`Storage.Tests` 1542/1542、`Recording.Tests` 510/510、`App.Tests` 982/982（不含 `SolutionCoverageTests`）。現場已用同一支遷移把 `C:\HeliVMSData\index.db` 的 23 台裝置密碼改寫完成（`reencrypted=23`）。 |

### 11.2 性能與容量規劃（先算再寫，落地依據）

```
所需容量(TB) ≈ 單路平均碼率(Mbps) / 8 × 秒/天 × 路數 × 保留天數 / 1000000
```
- 例：主流 4M + 次流 1M = 5Mbps → 32 路 × 30 天 = 5/8×86400×32×30 = 51.84 TB（10^12 口徑；
  **原始文件寫的 518 TB 差了 10 倍**，2026-11-11 由 `RecordingCapacityPlannerTests` 釘住正解）
  → 實務以**次流(1M)做主錄影 + 事件/時段切主流**，或降低主流碼率/保留天數再取 RAID 實體容量。
  含 5% 餘裕的採購量是 54.43 TB；加上 RAID 容損耗（見下）才是要買的碟數。
- 階段：**兩面都已做（2026-11-11）**。**唯讀面**（「這台已經在錄，還撐多久」）＝設定中心「儲存」頁
  與 `GET /api/recording/capacity`，以**實測**寫入量推估（沒有樣本顯示「—」，見 §15.3 表格）。
  **規劃面**（「還沒裝機，要買多大的碟」）＝設定中心「儲存」頁的容量規劃區，
  `RecordingCapacityPlanner`（純函式）：輸入路數／每路碼率／保留天數／單碟容量與容錯等級，
  輸出所需容量（含 5% 餘裕）與碟數建議（`DisksRequired`；填了「手上已有幾顆」則走 `Evaluate`
  並在可用容量不足時明說——RAID 容損耗是最常被忘掉的一項）。兩面刻意分開：把規劃用的假設碼率
  拿去當現場估算（或反過來）都會得到一個看起來很精確的錯數字。
- 網路：32×4Mbps ≈ 128Mbps 吞吐，建議雙網卡（隊列綁定）。
- 儲存：OS+索引放 SSD；錄影區塊放 HDD（WD Purple 等級、SMART 監控）。

### 11.3 監看體驗（專業級）

- 多分屏與**巡視(Tour)**（可編排通道順序與停留秒數）
- **雙螢幕支援**：主屏分屏、附屏可釘選重點通道牆
- 電子放大 ePTZ（在解碼幀上裁切縮放，不重開流）
- 名稱/時間浮水印、訊號源(主/次流)標示

### 11.4 回放與證據能力

- **多通道同步回放**（最多 4 路同軸時間比對）
- 時間軸縮放（滾輪）、**書籤**、事件跳轉
- 匯出功能：範圍選取、**浮水印（時間戳+通道名+操作者）**、完整性 hash 附檔

### 11.5 安全與稽核（台灣個資法/資安要求）

- 角色權限：管理者(全部) / 操作員(監看回放) / 檢閱者(唯讀回放)
- **稽核日誌**：記錄「誰、何時、查閱哪段影像、變更哪項設定」（appends-only）
- 傳輸加密：RTSP 可走 TLS、內部 API 走 HTTPS
- 錄影檔防竄改：寫入時記錄 SHA-256，系統驗證一致性

### 11.6 設備生態與多品牌支援

> 詳見 §7.9 品牌適配架構；本節僅列專業營運需求。

- **覆蓋目標**：海康 + 大華 + Axis 覆蓋 90%+ 市場；雄邁/其他以 ONVIF 標準為主；不明設備 fallback 通用 RTSP
- **三層通訊架構**：L2 品牌 SDK（完整功能）→ L1 ONVIF（標準相容）→ L3 通用 RTSP（兜底），自動選擇無需使用者介入
- **能力型號資料庫**：離線內建 50+ 型號能力表 + 探索時動態學習未知型號
- **品牌差異隔離**：串流 URL / PTZ 指令 / 健康監控等差異全部由 `IDeviceAdapter` 轉譯，UI 呈現統一
- **SDK 降級保障**：SDK 載入失敗自動降級至 ONVIF/RTSP，永不導致系統崩潰
- **法規相容**：設備探索與 SDK 回報的鏡頭角度/視角等資訊納入 GDPR 隱私評估輸入

### 11.7 管理性

- 集中設定（通道批次套用、群組）、設定檔版本化可回滾
- 系統自健診：CPU/RAM/磁碟健康(含 §11.1 寫盤保護)/網路吞吐儀表與閾值告警
- 日誌中心 + 報表（錄影時數、斷線次數、容量趨勢）

### 11.8 架構對應（本文件與以上需求之結點）

| 專業需求 | 對應章節/設計 |
|---|---|
| 進程分離/看門狗 | §3 管線 + 新增 `HeliVms.Service` 專案 |
| 容量與頻寬 | 本節 §11.2（新增容量估算器) |
| 稽核與權限 | §4 資料庫新增 `users`/`audit_log`/`settings` 表 |
| 防竄改 | §4 `segments` 增 `sha256` 欄位；另見 §11.5 |
| NTP/時間 | §3.1 牆鐘校準 + §11.1 時間可信 |
| 證據匯出 | §3.4 匯出 + §11.4 |

> 第一版核心範圍不變（§0）；本節標準在 M4 後逐步納入，避免先行膨脹影響核心閉環。

---

## 12. 引用之 GitHub 開源技術（實作對照）

| 專案 | 出處 | 參考點 |
|---|---|---|
| Moonfire NVR | github.com/scottlamb/moonfire-nvr | 不重新編碼錄影 + SQLite 索引、低 CPU 架構 |
| Frigate | github.com/blakeblackshear/frigate | record/detect 分離、硬體加速、AI 偵測管線（抽幀→縮放→推理→事件） |
| CodeProject.AI Server | github.com/codeproject/CodeProject.AI-Server | 外掛推理服務、模型管理、Windows 部署 |
| YOLOv8 (ultralytics) | github.com/ultralytics/ultralytics | 物件偵測模型與 ONNX 匯出 |
| rtsp-record | github.com/SweatierKey/rtsp-record | `segment` muxer 區段錄影、`-c copy`、崩潰善後 |
| Sdcb.FFmpeg | github.com/sdcb/Sdcb.FFmpeg | C# FFmpeg API 綁定、QSV/CUDA 硬解範例 |
| FFMediaToolkit | github.com/radek-k/FFMediaToolkit | WPF WriteableBitmap 直接渲染解碼幀 |
| Mpv.NET-lib- | github.com/hudec117/Mpv.NET-lib- | WPF 內嵌 mpv 播放（低延遲監看/回放）|
| FFmpegView.Wpf | NuGet: FFmpegView.Wpf | FFmpeg→WPF 顯示控制項參考 |
| GoWVP (owl) | github.com/gowvp/owl | ONVIF 設備接入、多協定、雲端播放模型 |

> 上表是**評估過的參考專案**，不代表已採用。實際採用的第三方相依只有 7 個：
> `Microsoft.Data.Sqlite`、`Microsoft.ML.OnnxRuntime`、`SIPSorcery`、`Serilog`(+File)、
> `System.Drawing.Common`、`System.Management`、`System.Security.Cryptography.ProtectedData`。
> 原 `FFmpeg.AutoGen.*` 僅供已於 `d23b80a` 移除的 `Tools/HeliVMS.Decoder` 使用，產品端不再引用。
> `Sdcb.FFmpeg`、`Mpv.NET`、`FFMediaToolkit`、`FFmpegView.Wpf`、`onvif` NuGet **皆未採用**。

**授權提醒**：FFmpeg 為 LGPL/GPL（依編譯組態），自有代碼採 LGPL 相容授權（或使用 LGPL build）。
現行實作把 FFmpeg 隔離在**外部行程**邊界之外（只以 stdin/stdout 管線與檔案交換），
產品程式碼不連結 ffmpeg 函式庫，授權邊界最乾淨。

---

## 13. 立即行動（建議下一步）

> ⚠ 本節原為方案建立期的行動清單（`dotnet new` 建立專案、安裝 Sdcb.FFmpeg…），
> 該階段已於 M1 完成，且 Sdcb.FFmpeg 最終未採用。現況與真正待辦如下。

**已完成**：解決方案 13 個產品專案 + 3 個工具、單路 RTSP 監看＋錄影閉環（M1）、
WebRTC/WHEP 即時監看與 MSE 回放（M244）。

**待辦（依優先序）**：
1. **ONVIF 與 RTSP 測試覆蓋** — 兩者是「攝影機接不進來」時最先出錯的地方，
   覆蓋率卻低於其他模組（`Media` 85 測試／`Devices` 156 測試）。
   M288 已強化 `StreamProbe` 分支與 `DiscoverByIpAsync`（見下）。

> **硬體解碼接上產品路徑** 已於 M287 落地：`RtspClient` 早在設定鍵 `decode.hwaccel` 之下
> 支援 `-hwaccel`，M287 補上安全網——啟用前以 `FfmpegHwAccel` 探測本機支援清單
> （`ffmpeg -hwaccels`，依路徑快取；不支援即剝除），執行期硬解一幀都沒出則自動退回軟解
> 一段冷卻時間（`HardwareFallbackCooldown`，預設 5 分鐘）。原 `Tools/HeliVMS.Decoder`
> 的命名管線已於 `d23b80a` 移除，未接上產品端（`RtspClient` 的 `-hwaccel` 路線即為 §13-1 的「或」）。

> **ffmpeg 行程治理** 已於 M286 落地：全域 `FfmpegProcessRegistry`（解碼／錄影／發佈
> 統一登錄、`FfmpegPoolSnapshot` 彙總、軟性容量逾量告警、最近失敗）＋共用
> `FfmpegBackoff`（指數退避，解碼／錄影同一組數字；解碼端由固定 5 秒改為退避），
> 並曝光於 `SystemHealthWindow` 與 `/api/system-metrics`。刻意只記錄、不強制終止行程。

> **ONVIF／RTSP 測試覆蓋** 已部分於 M288 落地。`StreamProbe` 補上音訊編碼、缺
> `width`/`height`、缺 `codec_name` 等分支，並修正 `ParseFrameRate` 只取分子的缺陷——
> NTSC 的 `30000/1001` 曾被回報成 30000fps，回放端（`PlaybackSession`）據此推算每格
> 間隔，時間軸以千倍速漂移卻無任何錯誤訊息。`DiscoverByIpAsync`（手動輸入 IP 時逐一
> 驗證各廠牌常見端點）原為 0% 覆蓋，抽出 `serviceFactory` 測試縫（預設仍走真實
> `OnvifDeviceService`）後以假 `HttpMessageHandler` 納入測試，無需真實設備。
> `Media` 封裝行覆蓋 91.1%→92.8%、分支 84.1%→87.5%；`Devices` 86.7%→88.0%、
> 分支 79.1%→79.9%。

## 14. 功能缺口分析與後續路線圖

> 審視前文 13 章藍圖後的完整性對照：核心（監看/錄影/回放）與專業化（設備/UI/AI/法遵）已覆蓋，
> 下方列出**遺漏或僅觸及未深化的部分**，並依策略給優先級。

### 14.1 缺口總表

> 本表於 M238 逐列對照實作重寫。原表停留在藍圖階段，寫著「完全沒有／沒有」的項目
> 多數已落地（遠程 API、Legal Hold、備份、事件工作流、DI/DO、斷線補錄），
> 拿舊版估工時會嚴重誤判。**「缺口」一欄現在指的是仍然沒做的事**，
> 已落地者標在「現況」並附里程碑編號。

| # | 功能缺口 | 現況 | 影響 | 建議 |
|---|---|---|---|---|
| 1 | **遠程即時監看（WebRTC）** | **已落地（M244）**：WHEP SFU（`/api/stream/{id}/whep`，ffmpeg → loopback RTP → SIPSorcery → 瀏覽器 DTLS-SRTP）＋SPA 原生 `RTCPeerConnection` 播放器，與既有的 M239 HLS 遠程回放、M117/M118 警報 WebSocket 並行 | TURN／`PUBLIC_HOST` 可設定但伺服器端需自行部署 TURN | **P0**（剩 TURN 部署） |
| 1b | **行動端 App** | 無（僅網頁主控台） | 巡檢/報警第一線 | P1（網頁主控台可先擋） |
| 2 | 匯出證據工作流 | 已落地：匯出精靈＋匯出中心＋證據包 `manifest.json`＋SHA-256＋匯出即驗證（`evidence_manifests`、`EvidenceWindow`）＋**匯出簽章收據與離線驗證（M240）** | 司法效力 | P0（已完成） |
| 3 | 地圖/平面圖檢視（Map View） | 已落地：`MapWindow`（樓層切換、圖釘含 camera 扇形 FOV、事件閃爍、雙向定位）、`maps`/`map_devices`（M41）；FOV 深度／比例尺（M49）與圖釘自動布局（M284 `MapLayout.Resolve`）已完成 | 專業賣點 | P0′（主體已完成） |
| 4 | 備份與異地備援 | 已落地：`BackupService`＋checkpoint、`offsite_jobs`/`OffsiteReplicationService`、設備 SD 斷線補錄（`edge_backfill_jobs`＋`EdgeFfmpegBackfillRunner`，M89/M94/M96） | 資料安全 | P1（主體已完成） |
| 5 | 數位簽章與證據包 | **已落地（M240＋M241）**：匯出檔旁自動產生 `.receipt.json` 簽章收據（RSA-2048／PKCS#1 v1.5，私鑰沿用 M53 `EvidenceSigner`），附公鑰與金鑰指紋；私鑰以 DPAPI 保護落庫（M241）、可稽核換發且保留歷史公鑰；離線驗證 CLI `Tools/HeliVmsVerify` 已於 2026-11-08 隨 `Tools/` 移除（`d23b80a`），產品端遠端 `GET /api/exports/{id}/verify` 仍在；證據包 `manifest.json` 另有簽章 | 證據鏈完整性／司法效力 | **P1**（已完成） |
| 6 | 事件回應工作流 | 已落地：四態＋`event_dispositions`/`event_disposition_trail`（M38）、分診面板與工作流 L1（`alarm_triage`/`alarm_notes`/`alarm_escalations`＋`AlarmEscalationPolicy` SLA 升階，M47/M102） | 營運 | P1（已完成） |
| 7 | 多語言 i18n | **Web 已落地（M243）**：`src/HeliVMS.Web/i18n.js` 提供 `t()`／`tx()`／`setLocale()`／`applyDom()`，`zh-TW`＋`en` 逐 key 對齊，`index.html` 全數掛 `data-i18n`／`data-i18n-attr`，並有棘輪測試擋中文回流；**WPF 桌面已全面落地（所有 `*Window.xaml` 皆零硬編中文）**：`AlarmManagerWindow`、`ReportsWindow`、`PosWindow`、`SystemHealthWindow`、`SigningKeysWindow`、`SynopsisWindow`、`SnapshotRedactWindow`、`MapWindow`、`NotificationLogWindow`、`AuditLogWindow`、`LegalHoldWindow`、`EvidenceWindow`、`IoWindow`、`RedactionWindow`、`DewarpWindow`、`AudioWindow`、`EventCenterWindow` 與 `MainWindow` 全部文字（含狀態／優先序／動態彙總與排程訊息）改走 `Localizer.T`，`I18n` 三語齊備，並有 `AlarmManagerI18nContractTests`／`ReportsI18nContractTests`／`PosI18nContractTests`／`SystemHealthI18nContractTests`／`WpfI18nContractTests` 棘輪（XAML 禁硬編中文、程式碼引用的鍵須三語齊備）；**桌面殘餘硬編中文已收尾（M293）**：全域輸入框的 OSK 呼叫鍵提示改走 `Localizer.T("Osk.CallTip")`、事件中心狀態改走 `AlarmStatus.<status>` 鍵（不再呼叫固定中文的 `AlarmEventStatus.Label`），並新增 `AppShellI18nContractTests`（`App.xaml`／`App.xaml.cs` 去註解後零中文、所有 `*Window.xaml.cs` 不得再呼叫固定中文的 `AlarmEventStatus.Label`／`AlarmPriority.Label`）；**.NET 層非 UI 訊息（如登入復原警告）仍為繁中，全 repo 0 個 `.resx`** | 出口與外文通路 | **P1**（Web＋WPF 垂直切片已完成，其餘待續） |
| 8 | 智慧搜尋（向量語意） | 已落地：四表 FTS5 統一檢索（`EventSearchRepository`/`UnifiedEventSearch`，M91/M97）＋規則式中文 NLP 查詢解析（M107）＋`clip_embeddings` 資料層與 `/api/clip/*` 端點（M242 修正維度／位元組序，索引維度不符時回 409）＋**FTS×CLIP 向量融合檢索（M281：`ForensicSemanticSearch` 以 `RankFusion` 合併 bm25 與餘弦，向量命中回查來源表補齊片段；端點 `POST /api/events/search/semantic`，受 `ai` 授權閘門）已落地**；**embedding 產生縫已落地（M291：`IEmbeddingProvider` 介面＋決定性 `HashingEmbeddingProvider` 後備，`ForensicSemanticSearch` 與 `/api/clip/*` 皆可就地編碼文字查詢／索引，無須外部模型；真機改接 CLIP/ONNX 只需換實作）**；**影片摘要外部縫已落地（M294：`IVideoSummaryProvider`＋決定性 `CollageVideoSummaryProvider` 後備，`SynopsisWindow` 只依賴抽象；真機換 CLIP/ONNX 級模型或 ffmpeg 合成短片只需換實作）** | 現代 VMS 賣點 | **P2** |
| 9 | 統計報表 | 已落地：`/api/reports/daily`＋`ReportsWindow`（錄影時數／斷線次數／容量趨勢＋逐日長條圖／AI 事件統計，可匯出 CSV、手動「寄送報表」）；**週期自動郵寄（每日／每週本地時刻，`report.mail.*`＋`ReportMailer`＋桌面 5 分鐘輪詢）已落地** | 管理與驗收 | **P2** |
| 10 | 中央/多機集群管理 | 沒有上層 NVR；僅第二記錄伺服器 Failover（租約仲裁＋實體接管，`failover_state`/`failover_events`，M87/M88/M98）；M295 已落地 L0 後端：`central_nodes`（schema v48）＋可注入 `ICentralNodeClient` 探測子節點 `GET /api/node`，中央站 `GET /api/central/nodes` 聚合狀態；**M299 補上 L1 上層 UI**：中央節點 CRUD API（`POST/PUT/DELETE /api/central/nodes`、`POST /api/central/nodes/{id}/probe`，金鑰不外洩）與 Web 管理面板（導覽、節點表格、新增／探測／刪除，i18n 雙語）；**M301 補上 L2 跨機回放代理**：中央站 `/api/central/playback/{nodeId}/…` 帶子節點金鑰代取 HLS VOD 播放清單與片段，回傳前把片段網址改寫成代理路徑，瀏覽器只與中央站對話（受 `remote` 閘門）；Web 回放面板新增「來源節點」可選本機或任一子節點；**M302 補上 L2 頻道聚合**：中央站 `GET /api/central/channels` 逐台帶子節點金鑰取回 `/api/channels` 並彙整（單台離線／逾時／非 200／壞 JSON 只跳過該台，停用或未設位址者不查），Web 新增「中央頻道」管理面板與回放面板的頻道建議 datalist（i18n 雙語）；**M303 補上 L2 警報聚合**：`GET /api/central/alarms?take=` 彙整各子節點 `GET /api/alarm-board` 為 `CentralAlarm`（逾期優先、時間新到舊；單台失敗只跳過該台，金鑰不外洩），Web 新增「中央警報」面板 | 大型案/連鎖場域 | **P2** |
| 11 | 雙向對講 | **後端縫已落地（M289）**：`ITalkProvider` ＋ `TalkProviderRegistry`（優先序：操作者指定網址 → 頻道自身 RTSP 回傳通道）＋ `TalkCommandBuilder`（ONVIF G.711 A-law／8 kHz／單聲道、RTSP over TCP、`-re`）＋ `TalkService`（可注入 `IProcessFactory`、登錄 `FfmpegProcessRegistry`）；監看格右鍵「對講（送出音訊檔）」已接線。**獨立對講主控台已落地（M300）**：`TalkWindow` 可挑頻道／音訊檔、可輸入「對講位址」（讓原本無 UI 可達的 `ExplicitTalkUrlProvider` 可用）、顯示進行中狀態並可中止。實機廠牌推測位址與 ONVIF 音訊輸出探測仍待外部驗證 | 門禁/收費場景 | **P2** |
| 12 | 雲整合 / 訂閱 | 沒有 | 商業模式 | **P3** |
| 13 | Legal Hold（保存鎖定/沖銷） | 已落地：`legal_holds`＋`LegalHoldRepository`＋`LegalHoldWindow`、沖銷需權限並留稽核 | 個資法合規 | P3（已完成） |
| 14 | GPS 時鐘/高精度時間源 | 僅 NTP | 證據時間可信度 | **P3** |
| 15 | 遮蔽偵測（Tamper） | 已落地：`TamperDetector`（16×16 灰階網格／亮暗閾值／邊緣能量 EMA）＋`TamperEventEngine` 寫 `alarm_events`（M39） | 專業 NVR 基本警報 | P1（已完成） |
| 16 | 感測器/乾接點 IO（DI/DO） | 已落地：`io_devices`/`io_channels`/`io_ports`/`io_rules`＋`ModbusTcpClient`＋門禁事件 `door_events`（M92）；**門禁控制器整合已落地（2026-12-26，§81–§150）**：Pongee 協定層（`<05>DOaa` 讀取／`<06>DOaa` 開門／回應 `T<cc>AA<CR><LF>`）、`PongeeTcpTransport`、`PongeeDoorMonitor`＋`PongeeAccessHost` 輪詢、`POST /api/access/doors/{id}/open` 遠端開門、設定中心「門禁」頁（七子頁）、Web 主控台「門禁」主頁、DO 橋接（`PongeeIoOutputWriter`／`RoutingIoOutputWriter` 第三分支）；門禁管理（schema v59–v63：`access_cards`／時段群組／假日／`access_card_doors` 權限矩陣／不管制時段／`access_door_links` 連動）、純函式判定（`AccessDecision`／`AccessAntiPassback`／`AccessRepeatCardGate`／`AccessDoorLinkResolver`）、`/api/access/*` 管理端點與統計、`access` 類別稽核；門的開門時間（`access_doors.open_seconds`，schema v65，§146）、DO 橋接脈衝優先順序（§147）、遠端開門回應帶 `openSeconds`（§148）、403 權限訊息（§149）、Web 錯誤訊息統一（§150）；記錄欄位切法待實機封包（raw-only）；**門禁第二波（2026-12-27，§238–§251）**：讀卡機／控制器參數（v74）、序列埠（v75）、門密碼（v76）、定時切換讀卡模式（v77）、人員與部門（v78）、告警時區（v79）、個人門禁對應（v80）、區段卡號（v81）、可通行卡查詢、資料庫維護、電梯／樓層（v82）、自動班別（v83）、協定命令封包建構器（§251；只存與顯示、不下發，實機待硬體） | 門磁/煙霧/紅外主機整合＋門禁 | P1（已完成） |
| 17 | 斷線補錄（Gap 補抓） | 已落地：補抓規劃器（L0）＋執行器（L1）＋真實 ffmpeg runner（L2，M89/M94/M96） | 斷網期間自錄補抓 | P3（已完成） |


### 14.2 優先級定義

- **P0**：第一版核心閉環應包含（不做會明顯輸給競品）
- **P1**：第二版（M7–M8）
- **P2**：差異化 / 擴展市場
- **P3**：法遵強化 / 商業模式，視市場回饋啟動

### 14.3 P0 建議（併入核心藍圖）

**(1) 遠程存取 Web + 行動端**
- 架構：`HeliVms.WebApi`（ASP.NET Core）提供 REST + WebSocket；`HeliVms.Web`（SPA）與桌面 App 分流。**REST P0 L0 已落地（M117 `HeliVMS.WebApi`：health、channels、events 分頁＋跨源全文、alarms board/summary、ack/disposition/triage、pos 查詢/對帳/匯入、smartwall board；Bearer API 金鑰驗證）**；**WebSocket 即時警報流已落地（M118 `/api/alerts/ws`：Subscribe→Accept、ack/disposition/triage 事件廣播、離線退訂）**；**網頁主控台 SPA 已落地（`HeliVMS.Web`：警報看板、門禁/POS/偵測/排程/巡視/分享/企業身份面板、授權徽章與未授權回饋、單一認證傳輸層）**
- **已錄影遠程回放已落地（M239，HLS VOD）**：`GET /api/stream/{channelId}/playlist.m3u8?stream&from&to` 由 `segments` 索引產生 VOD 清單（EXT-X-MAP＋EXTINF＋EXT-X-PROGRAM-DATE-TIME，單次上限 24 小時），`GET /api/stream/segment/{id}/init.mp4`／`media.m4s` 提供片段。關鍵在 `Fmp4Splitter`：錄影檔是 `empty_moov`（每檔自帶 ftyp＋moov），HLS 只能有一個初始化段，所以要把每檔的 ftyp/moov 抽掉、只留 moof/mdat，並且**只讀檔頭前綴**（不必把整個錄影檔讀進記憶體）。路徑政策 `RecordedSegmentPolicy`：呼叫端只給分段編號，路徑一律取自索引，且必須落在 `HELIVMS_RECORDINGS_ROOT`（未設定時退回 `HELIVMS_DATA`／`C:\HeliVMSData` + `recordings`）之內，解析不出根目錄就整個拒絕；只服務 status=final 的分段。SPA 以 `parseM3u8`＋`MediaSource` 逐段 append 播放（無外部相依）。順帶修掉一個洩漏：`/api/recording/segments` 原本會把主機絕對路徑 `file_path` 回給遠程呼叫者，現已改為不回傳
- **Web 主控台已完整 i18n（M243）**：`src/HeliVMS.Web/i18n.js` 提供 `t()`／`tx()`／`setLocale()`／`applyDom()`，語系目錄 `zh-TW`（預設）與 `en` 以 key 對齊。三個必須講清楚的邊界：
  - **資料與翻譯不能爭用同一個節點**。`index.html` 的 `#who`（登入身分）與 `#audit-csv`（CSV 下載）由 `app.js` 在執行期改寫。`#who` 因此**不掛** `data-i18n`，否則切換語言會把「admin · 王小明」蓋回「未登入」。`#audit-csv` 是刻意保留的例外：它的失敗訊息是暫時狀態，切回語言時回到預設標籤才是預期畫面。`i18n.test.js` 會掃描所有同時有 `id` 與 `data-i18n` 的元素，若該 id 在 `app.js` 中被 `textContent`／`innerHTML`／`value` 指派就讓測試紅。
  - **只有 `tx()` 能進 `innerHTML`**。`t()` 會原樣內插參數，所以伺服器來的功能名稱或人名若直接進模板就是 XSS；`tx()` 先翻譯再 `esc()`。`app.security.test.js` 的 innerHTML allowlist 只放行 `tx(`，不放行 `t(`。
  - **`data-i18n` 不得放在還有子元素的元素上**。`applyDom` 用 `textContent` 覆寫整個節點，所以 `<label>文字 <input></label>` 或 `<h2>標題 <span id="…-count"></span></h2>` 若把標記掛在外層，切換語言就會把輸入框與計數徽章整個刪掉（自動注入時實際產生 25 個這種元素）。混合內容必須把 `data-i18n` 下移到只包文字的內層 `<span>`；`i18n.test.js` 有對應守衛。
  - **`i18n` 元素的「無子元素」與「執行期所有權」是兩條不同的約束**。前者管 DOM 結構（會被刪掉），後者管資料語意（會被蓋回預設值）；兩者都靠掃描 `index.html` 與 `app.js` 的對帳來守護，因為它們都不會讓任何既有斷言變紅。
  - **棘輪擋住中文回流**。`i18n.test.js` 掃 `app.js`／`lib.js` 的字串與樣板字面值，命中 CJK 就紅；範圍含 `U+3000–303F` 與 `U+FF00–FFEF`，因為先前只掃漢字時漏掉了 `join('、')` 與 `（${rows.length}）` 這類全形標點——英文畫面會出現全形逗號與全形括號。`index.html` 端另外驗證：所有可見文字節點與 `placeholder`／`aria-label`／`title` 不得有未標記的中文（以「文字／標籤交替」切分掃描，**不可**用 `>([^<>]*CJK[^<>]*)<` 這種重疊正則，其 `lastIndex` 會吃掉下一個 `<` 而漏掉巢狀文字），且所有 `data-i18n`／`data-i18n-attr` 引用的 key 必須存在。刻意留下的例外僅兩個（以明示清單記錄原因）：`#who` 的 `未登入` 由執行期改寫、語言選單的 `繁體中文` 維持母語（endonym）讓使用者認得出切到哪一種語言。
  - 切換語言走 `applyLocale()`：`applyDom(document)` 更新靜態標記與 `<html lang>`，再 `await refreshLicense()`＋`await refreshAll()` 重繪執行期產生的表格與訊息列（`applyDom` 管不到它們）；選擇存 `localStorage`，讀寫都包 try/catch（隱私模式不可用時仍能操作，只是重載回到預設）。刻意**不整頁重載**——那會清掉使用者已輸入的篩選條件與分頁狀態。
  - 已知未涵蓋：.NET 層非 UI 訊息（日誌、稽核、內部診斷）仍多為繁中或英文，全 repo 無 `.resx`；Web 與 WPF 桌面可見介面文字已分別走 `i18n.js` 與 `Localizer`（見 §14.1 第 7 列）。
- **即時串流已落地（M244，WebRTC／WHEP）**：`POST /api/stream/{channelId}/whep` 收 `application/sdp` offer、回 `201`＋`application/sdp` answer 與 `Location`；`DELETE /api/stream/whep/{sessionId}` 冪等關閉；`GET /api/stream/{channelId}/whep` 回發佈狀態與觀看人數。
  - **技術選型**：SIPSorcery `10.0.16`（BSD-3-Clause、純託管、`net10.0`）。Pion（原生 AOT 限制）與 Optical Tone UWP `WebRTC` 都排除；SIPSorcery 的授權與本 repo 的 MIT 相容，且是唯一能真正跑在 .NET 10 上的選擇。
  - **管線**：每通道一個 ffmpeg（RTSP → H.264 baseline PT 96、1 秒 GOP、`-g 30 -keyint_min 30 -sc_threshold 0 -tune zerolatency -an`；頻道有音軌時再加第二個輸出 `-map 0:a:0 -vn -c:a libopus -b:a 64k -application lowdelay -frame_duration 20 -ar 48000 -ac 2 -f rtp -payload_type 97`，且先以 `AudioPresenceProbe` 確認有音軌）→ loopback UDP RTP（**不加密，因為只在同一台主機的 loopback 上**）→ `RtpHeader` 純函式解析出 payload → SIPSorcery `SendRtpRaw` 原封不動轉給每個觀看者（**不解碼**，成本隨人數線性但每位都很便宜）。瀏覽器端 DTLS-SRTP。
  - **為什麼不解碼**：解 H.264 再重編會讓 CPU 隨人數平方成長，還要處理 SPS/PPS 與編號丟失。直接把 ffmpeg 產生的 payload 餵給 SRTP 層，編碼器只跑一次。
  - **就緒保證**：`ChannelRuntime.EnsurePublisherAsync` 會等到**真的收到第一個 RTP 封包**才回應。少了這一步，瀏覽器會拿到一個看起來成功、卻永遠沒有畫面的連線，而且沒有任何錯誤可查。
  - **短 GOP 的原因**：SIPSorcery 的 answer 只可靠地廣告 `a=rtcp-fb:96 transport-cc`，瀏覽器不會送 PLI，所以不能用 RTCP 要求關鍵幀。1 秒 GOP 是讓「丢包造成的花屏」最多只持續 1 秒的替代方案。
  - **憑證**：RTSP 帳密在拉流的當下才用 `RtspStreamResolver.Resolve` 組合，不進資料庫、日誌或稽核；ffmpeg stderr 逐行經 `RtspUri.RedactText` 遮蔽（`RedactingErrorBuffer`）。
  - **授權**：`/api/stream` → `LicenseFeatures.Remote`，順帶補上 M239 HLS 回放原本漏掉的閘門；金鑰仍只認 `Authorization` 標頭（WHEP 是普通 POST，不是 WebSocket 升級，`?key=` 會進 access log）。
  - **SPA**：`src/HeliVMS.Web/live.js` 用原生 `RTCPeerConnection` ＋兩次 fetch，**不引入任何 WHEP 播放器函式庫**，延續 M239/M243「零外部 JS 相依」的原則。伺服器不做 trickle ICE（無 `PATCH` 端點），所以客戶端必須自己等 `iceGatheringState === 'complete'` 才送 offer。
  - **NAT 穿透**：`HELIVMS_WHEP_TURN`（`url[;user;cred]`，可另給 `TURN_USERNAME`／`TURN_CREDENTIAL`，支援 TURN REST 動態密碼）讓瀏覽器取得 relay 候選，解決對稱 NAT；`HELIVMS_WHEP_PUBLIC_HOST`（**必須是 IP**）與 `PUBLIC_PORT` 則由 `IceCandidateRewriter` 把 answer 裡的 host 候選換成 1:1 NAT 背後的對外位址，srflx／relay 候選不動。M244 **不架設** TURN 伺服器，只負責能被指到。
  - **已知限制**：音訊僅支援 Opus（攝影機無音軌時只出畫面）、不支援 H.265；`PUBLIC_HOST` 只接受 IP（DNS 名稱在設定解析時就被拒並記錄）；沒有 TURN 也沒有 `PUBLIC_HOST` 時，對稱 NAT 的跨網段連線會失敗。
- 安全：TLS + JWT；與桌面端共用資料庫與稽核（誰遠端看了什麼）——呼應 §11.5
  - **現況**：已用 Bearer 金鑰（`ApiKeyAuthMiddleware`，非常時外 fail-closed、常時比較、每來源 429、WebSocket 僅 `?key=`）＋帳號工作階段（`POST /api/accounts/authenticate`，記憶體隨機 token、12 小時、可登出撤銷）＋角色閘門（`WebRbacMiddleware`：viewer 寫入回 403，body 帶 `error`／`message`／`role`／`requiredRole`（§149），例外為 POST 查詢與 WHEP 會話；API 金鑰不受角色限制）＋授權旗標閘門（`LicenseGateMiddleware`，403 帶 `feature`）；無 JWT（token 非簽章式，主機重啟即失效），逐請求授權已由角色閘門落地
- 權限：遠程預設更嚴（檢閱者級別起跳）
- 影響：新增 2 專案入目錄；里程碑 M4 之後並行


**(2) 匯出證據工作流（強化現有匯出精靈）**
- 批量匯出（多通道/多時段一次）、進度與續傳、匯出中心（歷史清單與狀態）
- **證據包**：影片 + `manifest.json`（通道/時間/AI 結果/操作者）+ SHA-256 清單 + 數位簽章（M53 簽章、M240 匯出簽章收據）
- 匯出即驗證：`ffprobe` 完整性檢查，產出《完整性報告》（可供司法敘用）
- **匯出簽章收據（M240）**：雜湊只能證明「檔案沒變」，證明不了「檔案來自這套系統」——任何人都能在改完影片後重算一份看起來一樣的 `.sha256`。所以匯出完成時另外簽出 `.receipt.json`（RSA-2048，沿用 M53 的金鑰與指紋算法，讓同一把金鑰在證據清單與匯出收據顯示同一個指紋）。驗證刻意**不依賴資料庫與私鑰**：收據自帶公鑰，離線工具 `HeliVmsVerify` 與遠端 `/api/exports/{id}/verify` 都只做「重算雜湊＋驗簽＋（選用）比對預期指紋」。誠實回報這一點很重要：**不帶預期指紋時，只能證明「這把金鑰簽的」**（回應與工具都會標示 `self-asserted`），金鑰身分要由外部（§11.5 稽核或當事人）另行比對。簽章用 base64url：標準 base64 的 `/` 會被 JSON 編碼器轉義成 `\/`，收據檔就沒法直接複製貼上比對
- **簽章金鑰託管與換發（M241）**：三個真問題一起解掉。(1) **私鑰原本是明文 PEM 落 sqlite**——能讀到 DB 檔的人就能對外簽發「合法」證據，保管層級不能低於其他憑證；現改用 `SecretProtector`（DPAPI）保護，舊明文在第一次讀取時自動升級（金鑰本身不變，既有收據不受影響）。(2) **金鑰遺失會讓全部歷史收據永久無法驗證**——這在司法送審時是致命的，所以換發時保留舊金鑰的**公鑰**到 `evidence.signing_key_history`，`TrustedSignerSet` 同時信任現行＋歷史指紋。(3) **換發必須可歸責**——`evidence.signing_key.rotate` 寫入稽核日誌（操作者、時間、舊新指紋），遠端 `POST /api/evidence/signing-keys/rotate` 強制要求 actor。舊私鑰**不保留**：若外洩正是換發的原因，留著只會繼續冒險。`GET /api/evidence/signing-keys` 只輸出公鑰與指紋（那是要交給驗證方的），私鑰永不離開本機

**(3) 地圖/平面圖檢視（Map View）**
- 上傳場域平面圖（DXF/PNG/背景圖）→ 拖放攝影機圖釘（含視角扇形）
- 點圖釘 → 即時小窗 / 回放；離線紅色警報閃動
- 廠房/店鋪/校園場景是標案常用亮點

### 14.4 P1 建議（第二版）

| 功能 | 設計要點 |
|---|---|
| 備份與異地備援 | 可排程批次複製錄影區段至第二磁碟/NAS/雲端；事件級錄影可雙寫（**已實作**：`BackupService`＋checkpoint M89/M94、`offsite_jobs`＋`OffsiteReplicationService` M96、設備 SD 斷線補錄 `EdgeFfmpegBackfillRunner`） |
| 數位簽章 | 匯出影片以私鑰簽署，`HeliVmsVerify` 工具可驗證（司法效力）（**已實作 M240**：`ExportReceiptService` 寫出 `<匯出檔>.receipt.json`（檔名、SHA-256、大小、秒數、通道、起訖時間窗、簽發時間、金鑰指紋、公鑰 PEM、base64url 簽章）；驗證鏈只依賴 BCL，原 `Tools/HeliVmsVerify <匯出檔> [--signer <指紋>]` 可離線重算雜湊＋驗簽（該 CLI 已於 2026-11-08 隨 `Tools/` 移除，`d23b80a`），遠端另有 `GET /api/exports/{id}/verify?signer=`） |
| 事件回應工作流 | 確認/未決/誤報/已處理四態 + 指派 + 附註 + 時間戳軌跡（**已實作 M38**：`event_dispositions`/`event_disposition_trail`、`AlarmEventRepository.SetDisposition`/`ListDispositionTrail`、事件中心處置列；**M248**：事件中心清單／卡片改 `SelectionMode=Extended`，提供「全選／取消全選」與多選批次確認、批次處置（狀態／指派／備註一次套用到所有選取列），重整後保留同頁選取） |
| 遮蔽偵測（Tamper） | L0 即可實作：幀亮度突變 / 邊緣能量急降 / 全黑全白偵測 → 「鏡頭被遮、被移、被噴漆」警報（附快照）（**已實作 M39**：`TamperDetector`（16×16 灰階網格／亮暗閾值／邊緣能量基準 EMA）＋`TamperEventEngine`（連續 N 幀開窗、冷卻收尾、寫入 `alarm_events` `event_type='tamper'` 附 BMP 快照）；設定鍵 `detect.tamper.enabled`，設定中心「功能」頁開關） |
| 多語言 i18n | RESX 資源庫 + 語言切換（繁中/簡中/EN/日本語）；字型與格式全面參數化（**Web 已於 M243 落地**：`i18n.js` ＋ `data-i18n` ＋ 棘輪測試，僅 `zh-TW`／`en`；**WPF 桌面已全面落地**：字串集中於 `I18n.cs`（三語）並走 `Localizer.T`，`WpfI18nContractTests` 逐窗棘輪，所有 `*Window.xaml` 已零硬編中文（含 `SettingsWindow`／`ChannelManagerWindow`／`CameraManagerWindow`／`PtzWindow`／`ExportCenterWindow`／`OnvifWizardWindow` 等）；**其餘 .NET 層未全面 i18n**：全 repo 0 個 `.resx`；**桌面殘餘硬編中文已收尾（M293：OSK 提示與事件中心狀態改走多語鍵）**） |

### 14.5 P2 建議（差異化 / 擴展）

- **智慧搜尋**：於 AI 事件上延伸——依人/車/時間區間/指定 ROI 篩出縮圖牆→單擊直達該段錄影
  - 現況：FTS5 多源統一檢索（M91/M97）＋中文 NLP 查詢解析（M107）＋`clip_embeddings` 資料層已落地；**FTS 與 CLIP 向量已同框融合（M281 `ForensicSemanticSearch` 以 `RankFusion` 合併 bm25 與餘弦、向量命中回查來源表補後設資料，端點 `POST /api/events/search/semantic` 受 `ai` 授權閘門）**；**embedding 產生縫已落地（M291 `IEmbeddingProvider`＋決定性 `HashingEmbeddingProvider`：`ForensicSemanticSearch` 與 `/api/clip/*` 未帶向量時就地編碼文字，無須外部模型；模型換版仍以維度不符回 409／略過判定重建，M242）**
- **統計報表**：錄影時數、斷線次數、容量趨勢、AI 事件統計（VIP）— 每週排程郵寄
  - 現況：`/api/reports/daily`＋`ReportsWindow`（含錄影時數／斷線次數／容量趨勢＋逐日長條圖／AI 事件統計，可匯出 CSV、手動「寄送報表」）；**每週（或每日）排程自動郵寄已落地**（`report.mail.*` 設定＋`ReportMailer`＋桌面計時器，CSV 附件走既有 `notify.smtp.*`）
- **中央管理（上部 NVR 集群）**：一台上層 NVR 看多台 NVR 的狀態與跨機回放（XML/XMPP 或自訂協議）
  - 現況：**L0 後端已落地（M295）**：中央站以 `central_nodes`（schema v48）登錄子節點，經可注入 `ICentralNodeClient` 探測子節點 `GET /api/node`（Bearer 金鑰），`GET /api/central/nodes` 回傳聚合狀態（連線失敗記為離線、保留上次已知機型與金鑰不外洩）。**L1 上層 UI 已落地（M299）**：新增中央節點 CRUD API（`POST/PUT/DELETE /api/central/nodes`、`POST /api/central/nodes/{id}/probe`，建立／更新後立即探測、金鑰不外洩）與 Web 管理面板（管理導覽、節點表格、新增／探測／刪除，i18n 雙語）。**L2 跨機回放代理已落地（M301）**：`GET /api/central/playback/{nodeId}/playlist.m3u8` 與 `…/segment/{segmentId}/init.mp4|media.m4s` 由中央站帶子節點 Bearer 金鑰代取子節點的 HLS VOD，回傳播放清單前把片段網址改寫成代理路徑（`CentralPlayback.Rewrite`），瀏覽器只與中央站對話、子節點金鑰不出前端；代理端點受 `remote` 閘門（子節點 404→404、連線失敗→502），Web 回放面板新增「來源節點」可於本機與各子節點間切換。**L2 頻道聚合已落地（M302）**：`GET /api/central/channels` 逐台帶子節點 Bearer 金鑰取回 `/api/channels` 並彙整成 `CentralChannel`（單台離線／逾時／非 200／壞 JSON 只跳過該台，停用或未設位址者不查、子節點金鑰不出前端），Web 新增「中央頻道」管理面板與回放面板的頻道建議 datalist（i18n 雙語）。**L2 警報聚合已落地（M303）**：`GET /api/central/alarms?take=` 逐台帶子節點 Bearer 金鑰取回 `GET /api/alarm-board`，彙整成 `CentralAlarm`（逾期優先、時間新到舊；單台離線／逾時／非 200／壞 JSON 只跳過該台，停用與未設位址者不查，金鑰不外洩），Web 新增「中央警報」管理面板並可手動更新（i18n 雙語）。第二記錄伺服器 Failover（租約仲裁＋實體接管，M87/M88/M98）是可用性機制，**不等於中央管理**
- **雙向對講**：完成 `ITalkProvider`（海康/大華對講），搭配門禁呼叫燈
  - 現況：**後端縫已落地（M289）**：`ITalkProvider`／`TalkProviderRegistry`（操作者指定網址 → 頻道自身 RTSP 回傳通道）／`TalkCommandBuilder`／`TalkService`，監看格右鍵「對講（送出音訊檔）」已接線。**專用主控台已落地（M300）**：設定中心「對講」開啟 `TalkWindow`，可選頻道與音訊檔、指定對講位址（讓 `ExplicitTalkUrlProvider` 可用）、顯示進行中狀態並可中止。各廠牌推測位址與 ONVIF 音訊輸出探測仍待外部驗證
- **感測器/乾接點 IO**：隊列通訊（MODBUS/TCP 或 IO 模組）讀門磁/煙霧/紅外主機乾接點 → 寫入 `alarm_events` 並可觸發錄影策略
  - 現況：**已落地**（`io_devices`/`io_channels`/`io_ports`/`io_rules`＋`ModbusTcpClient`＋`door_events`，M92）；模組化分析情境套件亦已落地：`IAnalyticsModule`＋`AnalyticsModuleRegistry` 分派，周界／跨線（`LineCrossModule`）、侵入、聚集（M52）、徘徊、靜止、車流、熱區（M58）、尾隨／逆行（M59）皆會寫入 `alarm_events`（見 §14.7 第 6 列與 `AnalyticsModulesTests`）

### 14.6 P3 建議（法遵 / 商業）

- **Legal Hold**：單通道指定時段「暫時封存」不被汰除；沖銷前需高權限操作並留稽核
  - 現況：**已落地**（`legal_holds`＋`LegalHoldRepository`＋`LegalHoldWindow`）
- **GPS 時鐘**：選配接收器校正 NTP 偏移，提供「時間可信度」等級標示於回放 OSD
  - 現況：無，僅 NTP
- **雲整合**：雲訂閱（備份/遠程/通知）— 商業化階段
  - 現況：無
- **斷線補錄**：重連後透過 Profile T 或 SDK 讀設備 SD 卡在斷網期間的自錄段，補抓到本地索引並標記 `source='sdcard'`
  - 現況：**已落地**（規劃器 M89／執行器 M94／真實 ffmpeg runner M96）


### 14.7 現今 VMS 市場對標：HeliVms 缺口補遺

> 以 Milestone XProtect 2026 R1、Genetec Security Center、QNAP QVR、Synology Surveillance Station、
> Frigate 0.16+、Blue Iris 為對照基準，盤點我方尚未涵蓋或需深化的能力。
>
> **現況欄於 M238 逐列核對實作後修正**：第 3 與第 8 列原寫「已規劃」，實際已落地
> （`io_*` 四表＋`ModbusTcpClient`＋`door_events` M92；POS 匯入/對帳/門禁連結 M93/M104/M113）。
> 缺口的權威清單請以 §14.1 為準，本表為對標補充。

| # | 類別 | 欠缺功能 | 市場代表 | HeliVms 現況 | 建議 |
|---|---|---|---|---|---|
| 1 | 身份整合 | **企業帳戶：LDAP / AD / OIDC SSO** | Milestone（Active Directory、OIDC SSO）、Synology | **本機帳號＋RBAC（PBKDF2＋失敗鎖定，M42 已實作）**＋OIDC 驗證/LDAP 設定（M50 `EnterpriseAuthService`）＋LDAP 連線層（M85 `LdapClient`）＋企業登入（M99 `LdapLoginBroker`＋`login_sessions` v36）＋**OIDC 授權碼＋PKCE 登入（M100 `OidcLoginFlow`）已落地** | **P1**（企業標案基本門檻） |
| 2 | 影像 | **魚眼攝影機矯正（Dewarping）** | QNAP Qdewarp、Genetec、Synology | **魚眼矯正服務＋ffmpeg v360 filter（`DewarpService`/`DewarpFilter`/`DewarpWindow`）已落地** | P1（魚眼/全景漸普及） |
| 3 | 事件營運 | **警報管理器（Alarm Manager）**：分診/指派/傳遞/進度狀態大面板 | Milestone Alarm Manager | 事件中心＋四態(§14.4)＋**分診面板（M47 alarm_triage）＋分診工作流 L1（M102 `alarm_notes`＋`alarm_escalations`＋`AlarmEscalationPolicy` SLA 升階，v38）已落地**；**智慧牆大面板（M105/M106 `SmartwallWindow` 版面編輯＋警報看板，M280 MQTT 派送掛載）已落地** | P1（營運效率亮點） |
| 4 | 影像 | **遮蔽回放/匯出（Redaction）** | Genetec Digital Evidence、Synology 遮蔽格式 | **遮蔽資料層＋BCL 處理引擎 L0（M101 `RedactionRepository`＋`RedactionProcessor`，v37）已落地**；**快照一鍵遮蔽已落地（M116 `SnapshotRedactor`＋`SnapshotRedactionService`）**；**錄影遮蔽匯出（`RedactionService` boxblur 重編碼）＋匯出自動套用已登錄區域（M275 `ExportService` filter_complex、`RedactionFilter` 實心遮罩、`ExportWindow` 勾選自動套用）已落地**；**回放即時遮蔽疊圖已落地（M279：`RedactionOverlay.Project` 由倉儲取回區域、`PlaybackWindow` 疊框標示、可切換）** | P1（個資法合規優先） |
| 5 | 隱私 | **錄影遮蔽/模糊化（Redaction）** | Genetec Digital Evidence、Synology 快照模糊 | **遮蔽區域倉儲＋純 BCL 處理引擎 L0（M101 `RedactionRepository`＋`RedactionProcessor`，v37）已落地**；**快照一鍵遮蔽已落地（M116）**；**回放/匯出串接遮罩已落地（M275：`RedactionFilter` 支援實心/模糊、`ExportService.BuildFilterComplex` 合併浮水印、`ExportService.LoadStoredRois` 由倉儲取回、`ExportWindow` 勾選「自動套用已登錄遮蔽區域」；M276：`ExportJobService` 佇列匯出亦自動套用）**；**回放即時遮蔽疊圖已落地（M279：`PlaybackWindow` 以 `RedactionOverlay.Project` 疊框，紅＝實心、黃＝模糊，開關可切換）** | P1（個資法交付加分） |
| 6 | AI | **模組化分析情境套件**：周界/靜止車輛/尾隨/區域防護/方向控制 | Genetec KiwiVision | **外掛縫已落地（M290 `IAnalyticsModule`＋`AnalyticsModuleRegistry`＋逐模組獨立類別，評估器改為分派器）**；情境本身早已運作（M52 周界/侵入/聚集、M58 徘徊/靜止/車流/熱區、M59 尾隨，寫入 `alarm_events`）；每模組帶 `analytics.*` 授權位元可依授權過濾（`AnalyticsModuleRegistry.Filter`）；§5.7 追蹤（`Tracker`）與 §5.10 規則（`RuleEngine`）各自獨立 | P2（能力開放，§19 銷售位元） |
| 7 | 搜尋 | **法證語意搜尋**（NLP / CLIP 語意）、影片摘要 | Genetec Forensic Search、Frigate CLIP | **門禁/POS/Edge AI/警報多源統一檢索已落地（M91 `EventSearchRepository`＋M97 `UnifiedEventSearch`，FTS5 4 表）＋規則式中文 NLP 查詢解析（M107 `NlEventQueryParser`）已落地**；**FTS×CLIP 向量融合已落地（M281 `ForensicSemanticSearch`＋`POST /api/events/search/semantic`，`ai` 閘門）**；**embedding 產生縫已落地（M291 `IEmbeddingProvider`＋決定性 `HashingEmbeddingProvider`，文字查詢／索引可就地編碼，真機改接 CLIP/ONNX 只換實作）**；**影片摘要外部縫已落地（M294 `IVideoSummaryProvider`＋`CollageVideoSummaryProvider` 後備；真機模型待接）** | P2（差異化賣點） |
| 8 | 整合 | **統一安全平台**：門禁/入侵感測/POS(Metadata 配對) | Genetec 平台、Synology Transactions、QNAP Metadata Vault | DI/DO＋綁定鏡頭已規劃(§16.2)；**門禁事件 L0（M92）＋POS 交易存錄/時間窗配對 L0（M93）已落地**；**門禁 HTTP 匯入端點（`POST /api/door/events`，In/Out 正規化＋`DoorEventRepository.InsertDedupe` 去重窗）已落地**；**POS 接口擴展 L1（M104 去重匯入＋`QueryByRegister`＋`PosReconciliation` 對帳統計）已落地**；**POS HTTP 匯入端點（`POST /api/pos`，重用 `InsertDedupe` 去重窗，收銀機／中介服務可直接推送交易）已落地**；**POS→門禁自動核對（M113 `PosEventLinker` 同頻窗關聯）已落地**；**POS 異常視覺化已落地（M282 `PosAnomalyDetector` 金額離群／短時連發＋`GET /api/pos/anomalies`＋`PosWindow` 異常清單）**；**Pongee 門禁控制器整合已落地（2026-12-26，§81–§150：協定層／TCP 傳輸／schema v58–v63 門禁資料表／輪詢／遠端開門／設定中心「門禁」頁七子頁／Web 主控台「門禁」主頁（控制器・門・時段群組・時區・假日・卡號・權限・連動・判定・統計・解碼預覽・稽核）／DO 橋接／`/api/access/*`／解析器設定與預覽；門禁第二波 §238–§251 亦已落地（schema v74–v83：讀卡機／控制器參數、序列埠、門密碼、定時切換讀卡模式、人員與部門、告警時區、個人門禁對應、區段卡號、可通行卡查詢、資料庫維護、電梯／樓層、自動班別、協定命令封包建構器；只存與顯示、不下發，實機待硬體））** | P2 |
| 9 | 可靠 | **Failover 容錯**（第二記錄伺服器） | Milestone Failover、QNAP QVR Guard | 僅本機看門狗＋**租約仲裁 L0（M87）＋監控視窗/harness（M88）＋實體接管協調 L1（M98 `FailoverCoordinator.Reconcile`＋`failover_events` v35 軌跡）已落地** | P2 |
| 10 | 儲存 | **Edge Storage 雙保險**（設備 SD 側錄 + NVR） | Milestone、Genetec、Synology | **L0 補抓規劃器（M89）＋L1 執行器（M94）＋真實 ffmpeg runner（M96 `EdgeFfmpegBackfillRunner`）已閉合** | P2 |
| 11 | 地圖 | **智慧地圖深化**：視角扇形 FOV/深度 | Milestone Smart Map | **電子地圖（M41 `MapWindow`：樓層切換、圖釘含 camera 扇形視角 FOV、事件閃爍、雙向定位）已落地**；**FOV 深度／比例尺已落地（M49 `MapGeometry.SectorRadiusPixels`＋`scale_m_per_px`）**；**圖釘自動布局已落地（M284 `MapLayout.Resolve`＋設定中心「自動布局」寫回座標）** | P2 |
| 12 | 錄影 | **Adaptive Streaming / SVR 品質自適應** | Milestone | **`BitrateGovernor`／`ObservedBitrateEstimator`（純演算法）＋跨設備協調已落地（M285 `RecordingQualityCoordinator`：總頻寬上限下依實測碼率與優先權決定各頻道用主／子碼流，`RecordingScheduler` 逐次調和並在超載時切換串流；設定中心可設上限，0＝不限制）**；執行中改碼率需重編碼，故以切換主／子碼流實現（`-c:v copy`） | P3 |
| 13 | 邊緣 | **消費邊緣 AI 相機 metadata**（D2C/方向） | Genetec、Frigate | **L0 消費/軌跡/方向分類（M90）＋L1 持久化/查詢/分向摘要（M95 `EdgeSmartEventRepository` v33）已落地** | P3 |
| 14 | 顯示 | **智慧牆（Smart Wall）多螢幕拼接控制** | Milestone Smart Wall | 僅雙螢幕(§11.3)；**智慧牆版面資料模型＋幾何校驗＋看板時間常數（M105 v39 `SmartwallLayoutRepository`＋`LayoutGrid`）＋警報看板引擎 L0（M106 `SmartwallAlertBoard`）已落地**；**桌面智慧牆視窗（版面編輯／方塊增刪／看板高亮）已落地（M105/M106 `SmartwallWindow`）**；**看板告警 MQTT 派送掛載（M280 `SmartwallBoardDispatcher`：相對前次快照新進入高亮的頻道，經既有 notify.mqtt.* 主機／帳密派送至每頻道 topic）已落地** | P3 |
| 16 | 影像 | **快照一鍵遮蔽（快照隱私）** | Synology | **已落地（M116 `SnapshotRedactionService` 按 snapshot 區套用＋`RedactionRepository` 區位資料層）** | **P3** |
| 17 | 偵測 | **VMD 靈敏度自動調校** | Milestone Auto-VMD | **`SensitivityAutoTuner`（事件率統計→升/降靈敏度建議，Alarms）已落地**；逐場景自動套用（M114 `SensitivityAutoApplier` clamp 寫回＋稽核）已落地 | P3 |

**已覆蓋確認（對標後確認不需補）**：巡視 Tour、多分屏/輪播、PTZ/預設點/巡航、日排程、主/次流、motion/AI 事件、事件前預錄、浮水印、匯出+hash、多通道同步回放、快速回放、雙向對講、車牌 OCR (L2)、人臉 (L2)、雲備份(方向)、Web/行動(§14.3 P0)。

> 補充說明：#1 身份整合建議提至 P1 —— 大型案與政府標案常要求「沿用企業 AD」，屬准入門檻；
> #7 語意搜尋是 2025–2026 開源/商業共同趨勢（Frigate 0.16 CLIP、Genetec NLP），可作為 v2 差異化賣點。
> 此表為對標補遺，不改變核心閉環優先序。

### 14.8 對里程碑的調整建議

| 里程碑 | 調整 |
|---|---|
| M1–M2 | 不變（核心管線優先） |
| M3 | ✅ 匯出工作流基礎（單段匯出+驗證報告）納入 |
| M4 | ✅ 新增 WebApi 骨架（REST + 稽核），為遠程準備 |
| M5–M6 | 不變（AI/設備管理） |
| M7 | 遠程存取（WebRTC 監看 + HLS 回放） |
| M8 | 地圖模式 / 證據包 / 備份 / 事件工作流（P1 批次） |

> 原則：P0 不改變「監看→錄影→回放」核心閉環的優先順序；確保核心成熟後再疊加，避免範圍蔓延。
> 本節為動態路線圖，將隨市場/使用者反饋迭代。

---

## 15. 錄影規劃總覽（依類型分列的完整方案）

> 將文內 §3（管線）、§4（資料庫）、§6（排程）、§10（專業需求）、§14（路線圖）
> 之錄影相關設計依「類型」彙整，作為單一查閱入口。

### 15.1 依「觸發模式」類型

| 類型 | 行為 | 設計要點 | 資料表欄位 |
|---|---|---|---|
| **全時錄影** | 24/7 不間斷 | 預設 `always`；空間汰除保底 | `channels.recording_mode` |
| **排程錄影** | 依週計劃起停 | 7×24 矩陣編輯（§6）；30s 檢查 | `schedules`（day_mask/start/end） |
| **事件錄影** | 觸發才錄（含前後預錄） | L0/L1 或 IO 觸發；預錄 I 幀掃描 | `recording_mode=Event` + `alarm_events` |
| **混合/Smart** | 平時次流，事件切主流（含往後 N 秒） | 事件級最高畫質保證，省空間主力（§11.2） | 事件設定檔 + `segments.stream` |
| **手動錄影** | 使用者臨時開關 | 頂欄/格面工具列即時啟停 | `recording_mode=Manual` 暫存 |

### 15.2 依「影像品質 / 碼流」類型

| 類型 | 組合 | 適用 |
|---|---|---|
| 純主碼流 | 主流 `-c copy` 全時 | 畫質優先（預設） |
| 純次碼流 | 次流全時 | 容量/頻寬受限（§10.2 估算） |
| 雙碼流同時 | main + sub 兩系列檔 | 證據 + 檢索（§3.2） |
| Smart 切流 | 次流常態，事件瞬間切主流 | 商場/廠房大範圍（推薦） |
| SVR/自適應品質 | 依頻寬/負載調整 | 已落地（M285：設 `recording.bandwidth_budget_bps` 上限後，超載頻道自動降為次碼流錄影；未設＝不限制） |

### 15.2.1 跨設備品質協調（M285，§14.7 #12）

設定鍵 `recording.bandwidth_budget_bps`（0＝不限制）為全域錄影總頻寬上限。`RecordingScheduler`
每 30 秒調和一次：以各頻道近 30 分鐘已完成區段的「主碼流實測碼率」（`ObservedBitrateEstimator`）
為負載，交由 `BitrateGovernor` 依優先權與事件狀態分配配額，再由 `RecordingQualityCoordinator`
把配額翻譯成主／子碼流決策——配額低於主碼流需求的 60%（`MainRetentionRatio`）即降到子碼流。
因為錄影管線是 `ffmpeg … -c:v copy`（不重編碼），執行中唯一能少佔頻寬的手段就是換成攝影機
自帶的低碼率子碼流；既有錄影會在下次調和被停掉並以子碼流位址重開。以主碼流（而非現行串流）
實測碼率為負載基準，是為了避免「降級→碼率下降→升回主流→碼率上升」的來回切換。

### 15.3 依「儲存位置」類型

| 類型 | 說明 | 狀態 |
|---|---|---|
| NVR 本機主存 | HDD 主錄影區（OS+索引走 SSD） | ✅ 核心 |
| 設備 Edge SD 側錄 | 斷網期間自錄，重連補抓 | P2 強化（§14.7 #10） |
| 異地/雲備份 | 排程批次複製區段至 NAS/雲端 | P1（§14.4） |
| 快照/縮圖庫 | 事件快照集中目錄 | ✅ 核心（snapshots/） |

### 15.4 依「錄製內容」類型

| 內容 | 設計 | 狀態 |
|---|---|---|
| 視訊軌 | H.264/H.265 `-c copy` | ✅ 核心 |
| 音訊軌 | 開關可設；G.711/PCM 轉 AAC-LC 128k（§3.2） | ✅ 核心 |
| Metadata／事件 | AI 結果、時間戳、置信度入 `alarm_events` | ✅ 核心 / L1 後 |
| 浮水印 OSD | 通道名/牆鐘時間/主次流標示（顯示層，不燒錄） | ✅ 核心（§8.4） |

### 15.5 依「格式與容器」類型

| 格式 | 用途 | 狀態 |
|---|---|---|
| **fMP4** | 正式錄影（GOP 自含、斷電容忍、seek 精準） | ✅ 主格式（§3.2） |
| 一般 MP4 | 匯出交付 | ✅（§8.5 匯出精靈） |
| MKV | 原始碼流備援 / 臨時暫存 | 備用 |
| JPEG 快照 | 警報/AI 事件與單幀快照 | ✅ 核心 |

### 15.6 依「生命週期管理」類型

| 機制 | 設計 | 狀態 |
|---|---|---|
| 區段化 | 5–10 分鐘/段，`reset_timestamps` | ✅ 核心 |
| 保留策略 | 天數（快照）/ 磁碟保留空間（壓力汰除）/ 事件優先三模式 | ✅（§4） |
| 空間汰除 | 預警>優先刪事件段>停新錄保全（§8.1）；大小由「磁碟至少留多少可用」決定 | ✅ 核心（三階段 M319；保留空間 M322） |
| Legal Hold | 指定時段封存不被汰除 | P3（§14.6） |
| 索引與復原 | `segments`+`segment_keyframes`；`.tmp` 修復 | ✅ 核心 |

### 15.7 依「可靠性策略」類型

| 策略 | 設計 | 狀態 |
|---|---|---|
| 落盤保證 | 邊寫邊 `fsync`、先 `.tmp` 後改名 | ✅ 核心 |
| 斷電容忍 | fMP4 fragment 自含，最多損 1 GOP | ✅ 核心 |
| 完整性 | 寫入紀錄 SHA-256 + 定期 `ffprobe` 抽查 | ✅ 核心（SHA-256 §9.1；抽查 M318） |
| 斷線處理 | 指數退避重連、接續新段不中斷 | ✅ 核心 |
| Failover | 第二錄影伺服器即時接管 | P2（§14.7 #9） |
| AI 不中斷錄影 | 推理獨立進程，崩潰僅失偵測 | ✅ 核心（§5） |

### 15.8 錄影設定模型（每通道完整參數，對應 §4 資料庫）

| 參數 | 欄位 | 預設 |
|---|---|---|
| 錄影模式 | `recording_mode` | always |
| 主/次流來源 | `main_rtsp` / `sub_rtsp` / 流用途 `use_role` | - |
| 編碼 | `codec` | h264 |
| 音訊 | `audio_enabled` / `audio_encoder` | 1 / aac |
| 區段長度 | 系統設定 | 600s |
| 保留與品質 | 保留天數 / 質量級 | §9 設定 |
| 事件設定 | `motion_enabled` / `motion_sensitivity` | 0 / 0.5 |
| 排程規則 | `schedules` | - |
| 事件切流 | Smart 事件設定 | 次流→主流 |

> 本表為設計意圖總彙整；實際欄位以 §4 建表腳本與授權實作時為準。

---

## 16. 電子地圖與警報 IO

> 兩者高度連動：電子地圖是「空間視覺化」入口，警報 IO 是「外部物理世界的數位神經」。
> 將 §14 之 Map View（#3）與感測器 IO（#16）從概念升級為完整設計。

### 16.1 電子地圖（E-Map / Map View）

**目標：場域空間感一覽，所有裝置狀態與事件視覺化。**

- **地圖基底類型**
  | 類型 | 作法 | 適用 |
  |---|---|---|
  | 自訂平面圖 | 上傳 PNG/DXF/背景圖，支援縮放/平移/比例尺標定 | 店鋪/廠房/校園 |
  | 線上磚圖 | OSM（免費）/ Google（需金鑰）可選 | 廣域/戶外 |
  | 多樓層 | 樓層頁籤切換，圖釘各樓層獨立 | 大樓/賣場 |
- **圖釘與圖層**
  - **攝影機圖釘**：含視角扇形（FOV/深度，承 §14.7 #11）、PTZ 方向、離線紅點 / 錄影綠點 / 警報閃動
  - **感測器/IO 圖釘**：DI/DO 狀態即時呈現（門開啟／煙霧／緊急按鈕）
  - 事件圖釘：最近警報位置臨時標記，點擊跳轉回放
  - 警戒區繪製：poly 區域（進入偵測）、圖例、命名
- **互動**
  - 單擊圖釘 → 即時影像浮窗；雙擊 → 進入該鏡頭監看/回放
  - 事件發生 → 對應圖釘閃爍 + 可選「視窗自動跳轉」
  - 警報列表點擊 → 地圖定位（雙向聯動）
- **資料模型（M41 已實作，schema v10）**
  ```sql
  maps(id PK, name, type DEFAULT 'plan', image_path, width, height,   -- 原圖尺寸（0..1 座標比對）
       enabled DEFAULT 1, sort_order DEFAULT 0, created_at);
  map_devices(id PK, map_id REFERENCES maps(id) ON DELETE CASCADE,
              device_type CHECK('camera'/'io'), channel_id,           -- camera→channels.id；io→io_channels.id
              x REAL, y REAL,             -- 0..1 比例座標（圖面縮放/換圖不跑位）
              angle REAL DEFAULT 0, fov_deg REAL DEFAULT 90, fov_depth REAL DEFAULT 3,
              enabled DEFAULT 1,
              UNIQUE(map_id, device_type, channel_id));
  ```
- **M41 實作摘要**：`MapRepository`（Storage）＋主視窗「地圖」`MapWindow`（樓層頁籤、Image 背景＋Canvas
  圖釘、滾輪縮放/拖曳平移、camera 視角扇形、io 狀態點、事件觸發橙色閃爍、雙擊→回放）；設定中心「地圖」
  頁（nav 第 9 項）管理地圖與圖釘；事件中心「在地圖定位」雙向聯動；事件閃爍依 `alarm_events` 對應 channel
- 佈設：圖釘拖放、批次上版、可複製背景圖層（承接未來 §14.7 #11 智慧地圖）；圖釘自動布局（M284 `MapLayout.Resolve`：重疊者沿黃金角螺旋推開，設定中心「自動布局」按鈕寫回座標）

### 16.2 警報 IO（Alarm Input / Output）

**目標：外部物理感測與執行器融入事件引擎與地圖。**

- **DI（數位輸入）常見來源**：門磁、紅外/微波周界、煙霧、緊急按鈕、斷電偵測
- **DO（數位輸出）常見用途**：聲光警報器、電擊門鎖、補光燈、繼電器控制

- **接入方式（依優先）**
  | 方式 | 說明 | 適用 |
  |---|---|---|
  | ONVIF I/O | Profile S 標準 IO（綁定通道） | 相容品牌 |
  | 品牌 SDK | 海康/大華警報輸入輸出 | 該品牌主場 |
  | 網路 IO 模組 | Modbus/TCP 或自有 TCP（低價量產） | 通用部署 |
  | RTSP/RTP alarm | 部分設備串流內嵌事件 | 特殊 |
- **事件引擎整合（擴充 §5 / 對應 §14.7 #8 統一平台）**
  - DI 觸發 → 寫入 `alarm_events`（`event_type='io_input'`、`io_channel_id`、狀態、時間）
  - **鏡頭綁定**：IO 觸發 → 綁定鏡頭 Smart 錄影 ＋ 快照（`io_event_map`）
  - **動作鏈（Actions）**：DO 自動回應（煙霧→聲光＋鎖門）、通知（Webhook/郵件/聲音，推播 P3）
  - **去抖動**：`debounce_ms` 防誤觸（電磁/雷擊抖動）
  - 警報分級：緊急（煙霧/緊急鈕）vs 一般（門磁）→ 地圖顏色分級
- **DO 操作**：測試面板一鍵開/關（含狀態回饋）、DO 排程、DO 與事件/時間聯動
- **資料模型（M40 已實作，schema v9）**
  ```sql
  io_devices(id, name, protocol,    -- 目前 modbus_tcp
             host, port DEFAULT 502, unit_id DEFAULT 1,
             enabled DEFAULT 1, poll_ms DEFAULT 500);
  io_channels(id, device_id → io_devices CASCADE,
              direction,           -- DI / DO
              io_index, name, enabled DEFAULT 1,
              debounce_ms DEFAULT 200, polarity DEFAULT 0,   -- DI 去抖＋常閉反相
              camera_id NULL → channels（DI 綁定，io_input 事件需綁定）
              alarm_priority DEFAULT 'normal',
              UNIQUE(device_id, direction, io_index));
  ```
  - 未來擴充：`io_event_map`（鏡頭/動作鏈）、`pulse_ms/default_state`（DO 脈衝）、ONVIF/品牌 SDK 接入（protocol 欄預留）
- **M40 實作摘要**：`IoRepository`（Storage）＋`ModbusTcpClient`/`IoDeviceMonitor`（HeliVMS.Alarms，
  FC02 Read Discrete Inputs／FC01 Read Coils／FC05 Write Single Coil，MBAP echo 驗證）；監視器以 `poll_ms` 輪詢
  啟用 DI 通道 → debounce 狀態機 → 上升沿寫 `io_input` 事件（`EventInserted`）→ 下降沿 `UpdateEnd`；
  `IoMonitorHost`（HeliVMS.App）按 io_devices 管理監視器；設定中心「IO」頁（nav 第 8 項）管理模組/通道並提供
  DO 測試；事件中心 `io_input` 以橙色呈現。
- **測試/Tool**：掃描 IO 模組、單點 TTL（`io_probe`）、DI 事件回放檢視

#### 16.2.1 門禁控制器（Pongee ELE）整合（2026-12-26，§81–§150）

**目標：把門禁讀卡事件、遠端開門與門禁管理（卡號／時段／假日／權限／連動）接進事件中心與規則引擎。**（獨立於 IO 接點的領域：Pongee 是一問一答的記錄流，不是 Modbus 線圈。）

- **協定**（`D:\SDK\Pongee` 反組譯還原）：無 checksum；`<05>DOaa` 讀取一筆刷卡資料（無資料回 `T<04>00<CR><LF>`）、`<06>DOaa` 開門（成功 `T<06>00<CR><LF>`）；回應 `T<cc>AA<CR><LF>`；aa＝卡機位址 00–99（`F4=88aa`）；PC-T100 走 TCP 4001／4002；COM 序列埠（`N,8,1`、鮑率 2400–115200 預設 4800、站號 00–99）已於 §239 實作 `PongeeSerialTransport`（RS-232／RS-422 開通道 `PCP832-X`／RS-485 半雙工方向切換；`access_devices` 序列欄位 schema v75），實機 COM／RS-422／RS-485 待硬體。
- **資料表（schema v58 → v83）**：
  - v58：`access_devices`（name／protocol／host／port／poll_ms／timeout_ms／enabled）、`access_doors`（device_id／address 0–99／name／default_direction／enabled，`UNIQUE(device_id,address)`、CASCADE）、`door_events.raw`（`EnsureColumn`）；
  - v59：`access_cards`（`card_no` 唯一、姓名、有效期間、啟用）＋ `access_doors` 的 `compare_card`／`compare_timezone`／`compare_validity`；
  - v60：`access_timezones`／`access_timezone_segments`（1–8 段、`days_mask` 0–127、分鐘 0–1440）／`access_time_groups`／`access_time_group_zones`／`access_holidays`＋`access_doors.time_group_id`；
  - v61：`access_card_doors`（卡號↔門權限 `allow`／`deny`）；
  - v62：`access_doors.free_access_group_id`（不管制時段）；
  - v63：`access_door_links`（門連動 source→target `lock`／`unlock`）；
  - v64：查詢索引（`EnsureQueryIndexes()`，§145）；
  - v65：`access_doors.open_seconds`（開門時間，1–600 秒、預設 5，§146）。
  - v66：`access_heartbeats`（門禁心跳，§154：控制器與刷卡機的 `online`／`last_ok_utc`／`last_attempt_utc`／`missed`／`last_error`／`changed_utc`，主鍵 `(kind,target_id)`）。
  - v67：`alarm_events.channel_id` 改為可空（§155：門禁心跳事件沒有攝影機頻道，`NULL` 讀為 0；舊庫以重建資料表遷移並保留處置／分診與 FTS trigger）。
  - v68：`access_doors.camera_channel_id`（§157：門→攝影機頻道綁定，刷卡事件連動事件錄影／截圖／回放書籤；NULL＝不連動）。
  - v69：多門互鎖（§160）：`access_interlock_groups`／`access_interlock_members`／`access_door_openings`。
  - v70：`access_doors.clock_offset_seconds`／`last_time_sync_utc`（§161：刷卡機時鐘偏移與上次對時時刻）。
  - v71：`access_doors.auto_open_group_id`／`auto_open_last_slot_utc`（§166：自動開門時段群組與上次觸發時段）。
  - v72：`access_emergency_releases`（§167：消防／緊急全開紀錄）。
  - v73：`access_doors.anti_passback_mode`／`repeat_card_seconds`、`access_card_trails`（§174：一進一出與重複讀卡狀態）。
  - v74：`access_door_params`（§238：讀卡機／控制器參數 36 欄）。
  - v75：`access_devices` 序列埠欄位 `serial_port`／`baud_rate`／`data_bits`／`parity`／`stop_bits`／`interface_mode`（§239）。
  - v76：`access_door_pins`（§240：門密碼 Pincode1..8）。
  - v77：`access_switch_cards`（§241：定時切換讀卡模式）。
  - v78：`access_departments`／`access_employees`（§242：人員與部門）。
  - v79：`access_alarm_timezones`（§243：告警時區）。
  - v80：`access_person_doors`（§244：個人門禁對應）。
  - v81：`access_block_cards`（§245：區段卡號）。
  - v82：`access_elevators`／`access_floor_relays`／`access_doors.elevator_no`（§248：電梯／樓層）。
  - v83：`access_auto_classes`（§249：自動班別）。
- **判定（純函式，`HeliVMS.Storage`）**：`AccessDecision.Evaluate`（比對卡號／有效日期／時間區＋假日＋權限矩陣＋不管制時段；原因碼 `no-compare`／`ok`／`unknown-card`／`card-disabled`／`not-yet-valid`／`expired`／`timezone-unavailable`／`holiday`／`outside-time-window`／`not-permitted`／`free-access`）、`AccessAntiPassback`（一進一出，單門／多門）、`AccessRepeatCardGate`（重複讀卡間隔）、`AccessDoorLinkResolver`（門連動 → 對哪些門下什麼命令）。
- **元件**：`HeliVMS.Devices.Pongee`（`PongeeFrame`／`PongeeResponse`／`PongeeResponseReader`／`IPongeeTransport`／`PongeeTcpTransport`／`PongeeSerialTransport`＋`PongeeSerialSettings`＋`Win32SerialPort`（§239）／`PongeeRecord`＋`IPongeeRecordParser`／`PongeeDoorCommandService`／`PongeeControllerCommandService`（§259 控制器管理命令下發））；`HeliVMS.Alarms`（`PongeeDoorMonitor` 輪詢、`PongeeAccessHost` 宿主、`PongeeIoOutputWriter`）；`HeliVMS.Storage`（`AccessDeviceRepository`／`AccessDoorRepository`／`AccessCardRepository`／`AccessTimeRepository`／`AccessPermissionRepository`／`AccessDoorLinkRepository`／`AccessStatsRepository`）；`HeliVMS.WebApi`（`/api/access/*`）；設定中心「門禁」頁（控制器／門／測試／卡號／時段／假日／聯動 七子頁；門子頁可設比對旗標與時段群組綁定，§124）；Web 主控台「門禁」主頁；`MainWindow` 啟動 `PongeeAccessHost` 並接上 DO 橋接。
- **API（`/api/access/*`）**：`doors/{id}/open`（§85；回應 `{ opened, outcome, message, openSeconds }`，§148；可選 JSON body `{ reason }` 寫進稽核明細，§181）；`devices`（GET／POST，§118）＋`devices/{id}`（PATCH 部分更新／DELETE，§120）；`doors`（GET 清單帶綁定、§115；POST 建立／DELETE，§118；PATCH 改名稱／方向／啟用＋比對旗標＋時段群組綁定＋開門時間 `openSeconds`，§115／§121／§146）；`cards`（GET／POST／DELETE）＋`cards/{id}/doors/{doorId}`（POST／DELETE）；`time-groups`（GET 帶 `zones`／POST，§114）＋`time-groups/{id}/zones`（POST／DELETE，§114）；`timezones`（GET／POST）＋`PUT …/segments`；`holidays`（GET／POST／DELETE）；`door-links`（GET 帶來源／目標門名稱、POST、DELETE，§103／§116）；`stats?from=&to=&bucket=day|hour&top=`（§101）；`evaluate`（模擬判定，唯讀查詢並列入 `WebRbac.ViewerPostPaths`，§99）；`decode-preview`（`PongeeRecordParser` 解析預覽，唯讀、viewer 可用，§109）；`heartbeats`（GET 控制器與刷卡機心跳狀態，唯讀，§154）；`doors/{id}/schedule` 與 `time-groups/{id}/week`（一週時段展開清單，唯讀，§159）；`interlock-groups`（GET／POST／DELETE、`/{id}/doors` POST／DELETE，§160）；`time-groups/{id}`（DELETE，被門引用回 409）、`timezones/{id}`（DELETE，被群組引用回 409）（§170）；`overview`（GET 門禁總覽）、`interlock-status`（GET 互鎖與開門剩餘秒）（§178）；`attendance?from=&to=&utcOffsetMinutes=`（GET 進出報表／考勤彙總，含 `cards` 依卡彙總，唯讀，§179／§180）；`attendance/csv?part=days|cards|all`（GET CSV 匯出，UTF-8 BOM、attachment，§180）；`events/ws`（WebSocket 即時門禁事件推播，query `after`／`pollMs`，§187）；`cards/import`（POST，CSV 批次匯入，§171）；`cards/batch`（POST 批次啟用／停用／刪除／延長到期日，逐筆回報，§183）；`doors/{id}/time`（GET）、`doors/{id}/time-sync`（POST）、`time-sync`（GET／POST，§161 刷卡機對時）；門禁第二波端點：`doors/{id}/params`（GET／PATCH，§238）、`doors/{id}/pins`（GET／PATCH／DELETE，§240）、`switch-cards`（GET／POST／PATCH／DELETE，§241）、`departments`／`employees`（§242）、`alarm-timezones`（§243）、`person-doors`（GET／POST／PATCH／DELETE 全部清除，§244）、`block-cards`（§245）、`reader-inquiry`（GET，§246）、`elevators`／`floor-relays`／`door-elevators`（§248）、`auto-classes`（§249）、`/api/maintenance/database/*`（§247）、`inquiry`／`inquiry/csv`（GET，§266 合併查詢，唯讀）、`config-backup`（GET 匯出）／`config-backup/import`（POST，§267 整組備份，乾跑；§268 衝突策略 mode、匯入前快照）／`config-backup/snapshots`（GET 快照清單）／`config-backup/rollback`（POST 回滾快照）／`config-backup/auto`（GET 狀態、PUT 設定，§269 自動備份排程）／`config-backup/auto/run`（POST 立即備份）、`config-backup/diff`（GET，§270 快照差異比對，唯讀）、`config-backup/snapshots`（GET，§273 帶列數）／`config-backup/snapshots/usage`（GET 用量與上限）／`config-backup/snapshots/{name}`（DELETE，§273 單份刪除，admin 限定＋稽核）／`report/csv`／`report/daily`（GET，§267 自訂報表，唯讀）與 `card-floors`（GET／POST）／`card-floors/allowed`（GET，§274 樓層權限矩陣與判定）／`card-floors/{cardNo}`（PUT 整卡取代、DELETE 清除該卡）／`card-floors/{cardNo}/{relayId}`（DELETE 單筆）／`elevator-relays`（GET）／`elevator-relays/{elevatorNo}`（PUT 整群組取代、DELETE 清除，§276 樓層群組↔樓層對應）／`anomalies`（GET，§277 異常刷卡偵測，唯讀）／`anomalies/csv`（GET CSV）／`anomalies/schedule`（GET 狀態、PUT 設定，§278 排程）／`anomalies/schedule/run`（POST 立即執行）／`duress-codes`（GET）／`duress-codes/{cardNo}`（PUT 設定、DELETE 刪除，§280 反脅迫脅迫碼）／`visitors`（GET 清單、POST 簽發，§281 訪客／臨時卡）／`visitors/csv`（GET CSV）／`visitors/{id}`（PATCH 更新、DELETE 刪除）／`visitors/{id}/check-in`、`check-out`、`revoke`（POST）／`visitors/schedule`（GET 狀態、PUT 設定，§282 訪客到期巡檢排程；§284 加 `retainDays` 保留天數；§283 簽發／更新可帶 `doorIds` 綁定可通行門）／`visitors/schedule/run`（POST 立即巡檢）／`visitor-reservations`（GET 清單、POST 新增，§286 訪客預約）／`visitor-reservations/{id}/convert`（POST 轉簽發）／`visitor-reservations/{id}/cancel`（POST 取消）／`visitor-reservations/{id}`（DELETE）與 `devices/{id}/command`（POST，§259 控制器管理命令下發，預設關閉需設定 `access.command_dispatch=1`，§260 可由 `/api/config` 的 `accessCommandDispatch` 開關與 Web／桌面 UI 操作）；寫入端點一律 admin-only 並寫 `access` 類別稽核（`access.card.*`／`access.permission.*`／`access.timegroup.*`／`access.timezone.*`／`access.holiday.*`／`access.doorlink.*`／`access.door.settings`／`access.door.create`／`access.door.delete`／`access.device.create`／`access.device.update`／`access.device.delete`）；viewer 寫入一律 403 `{ error: "forbidden", message, role, requiredRole }`（§149）。
- **DO 橋接**：`io_ports.terminal_token`＝`access-door:{id}` 的 DO 埠 → `RoutingIoOutputWriter` 第三分支 → `PongeeIoOutputWriter` → `<06>DOaa`；`logicalOn=false` 不重送（脈衝）。脈衝秒數優先順序（`AccessDoorPulseResolver.Resolve`，§147）：io 規則的 `output_seconds`／事件規則的 `DoSeconds`（> 0）優先 → 規則沒設（0／負）且該埠綁了門禁才用門的 `open_seconds` → 兩者皆無維持舊行為（不排自動復歸）；`OutputOn=false` 的動作不套門的開門時間。
- **已知限制**：刷卡記錄欄位切法未經實機確認 → `PongeeRawRecordParser` 只保留 raw（`CardId=raw`、`Granted=false`、`Reason=unparsed`），**判定尚未接進 `PongeeDoorMonitor`**（要等卡號切法）；只有狀態字元 `04`／`06` 已確認，其餘歸 `Unknown`（不當成功）；其餘命令的封包建構器與回應解析已於 §251 完成（`PongeeFrame` 12 命令＋`PCP832-X` 開通道、`PongeeResponse.TryParseWire`／`IsSuccess`／`IsNoData`／`IsUnknownStatus`，純函式不下發）；實際下發與欄位語意仍待實機封包確認（§259 已把建構器接到 `PongeeControllerCommandService` 與 `POST /api/access/devices/{id}/command`，但預設關閉，需設定 `access.command_dispatch=1` 才放行）；門連動的實際送命令、一進一出／重複讀卡的狀態查詢尚未接線；把開門時間寫進控制器（控制器參數下發）需先解出未解的 Pongee 命令；無實機驗證，端到端以 loopback 模擬控制器測試（`PongeeEndToEndTests`）。
- **Web 主控台「門禁」頁區塊（§104／§105／§110／§113–§117）**：卡號（新增／刪除）、模擬判定、統計（日／時分桶＋top 卡號）、時段群組（新增＋時段歸屬，§114）、時段（時區）與最多 8 段編輯（§113）、假日、權限矩陣（allow／deny）、解碼預覽（貼原始回應跑 `PongeeRecordParser`，§110）、控制器（表＋新增＋編輯＋刪除，§118／§120）、門（表＋新增＋刪除＋綁定設定：名稱／方向／啟用／比對旗標／時段群組／不管制時段，§115／§118／§121；表內「開門」鈕打 `POST /api/access/doors/{id}/open` 並顯示「已開門，將於 N 秒後復歸」，§148）、門連動（清單／新增／刪除，§116）、稽核記錄（`/api/audit?category=access`，§117）。
- **心跳（§154）**：`PongeeDoorMonitor` 每輪輪詢同時記控制器與刷卡機心跳（`AccessHeartbeatPolicy`：成功歸零、連續失敗 3 次判離線、只在轉換時寫 `access.heartbeat.online`／`offline` 稽核）；狀態存 `access_heartbeats` 供 Web API／UI 讀；Web 門禁頁與桌面設定中心清單各有「心跳」欄（在線／離線／未知）。
- **心跳事件與通知（§155）**：心跳轉換另寫 `alarm_events`（`access_device_offline`／`access_device_online`／`access_door_offline`／`access_door_online`，`channel_id` NULL、`ChannelId` 讀為 0，明細 `kind=…;id=…;name=…;state=…[;error=…]`）並經 `PongeeAccessHost` 注入的 `NotificationService` 外送（`MainWindow` 傳 `_notify`）；事件平面分類為 `network`、`IsConnectivity` 為 true。
- **刷卡機對時（§161）**：每道門記錄時鐘偏移（`clock_offset_seconds`，±86400）與上次對時時刻；`AccessClockAlignment` 換算刷卡機時間與正規化；`POST /api/access/doors/{id}/time-sync`／`POST /api/access/time-sync` 以主機 UTC 對時；Web 門禁頁有「對時」「全部對時」與偏移欄位。Pongee 寫鐘命令未解，目前為軟體端對齊與補償。
- **多門互鎖（§160）**：互鎖門組（`access_interlock_groups`／`members`）＋開門狀態（`access_door_openings`）；開門前（API／DO 橋接）由 `PongeeDoorCommandService` 的 `interlockCheck` 檢查同組其他門是否仍開著，被擋回 `InterlockBlocked`（API 409）且不送封包；成功開門才記錄開門狀態。Web 門禁頁有「互鎖門組」區塊、桌面設定中心門禁頁有第八子頁「互鎖」（§162）。
- **消防／緊急全開（§167）**：Web 門禁頁有「緊急全開」區塊（選全部或互鎖門組觸發、作用中清單、逐列解除與全部解除，§169）。`POST /api/access/emergency`（`scope=all|group`）對全部或指定互鎖門組的啟用門送開門命令（`PongeeAccessHost.EmergencyOpenDoorAsync` 跳過互鎖）、寫事件中心 `access_emergency_release`＋稽核 `access.emergency.trigger`；`POST /api/access/emergency/release` 解除並寫 `access_emergency_clear`／`access.emergency.release`；IO 規則動作 `IoActionKind.AccessEmergency`（Param `all`／`group:N`）由 DI 乾接點規則觸發。
- **自動開門排程（§166）**：門綁定時段群組（`access_doors.auto_open_group_id`）後，`AccessAutoOpenPolicy.DueSlot` 判定時段（假日不開、跨午夜、重疊取最近起點），`AccessAutoOpenMonitor` 每 30 秒檢查、每時段送一次開門（`PongeeAccessHost.OpenDoorAsync`，含互鎖）並寫稽核 `access.door.autoopen`；`GET /api/access/doors` 帶 `autoOpenGroupId`／`autoOpenLastSlotUtc`／`autoOpenActive`，Web／桌面門設定可選群組。
- **Web 中央節點（§215）**：設定頁第 20 個次分頁「中央節點」——節點清單（探測狀態）、新增／編輯（名稱／位址／金鑰／啟用）、刪除、跨機頻道、跨機警報，走既有 `/api/central/*`；第二輪盤點缺口至此補完。
- **Web 智慧牆看板（§214）**：設定頁第 19 個次分頁「智慧牆」（唯讀）——看板快照表（順位／頻道／事件類型／優先序／高亮／停留時間），走既有 `GET /api/smartwall/board`。
- **Web 異地複寫（§213）**：設定頁第 18 個次分頁「異地複寫」（唯讀）——來源／目標、間隔、到期、上次執行與結果、連續失敗、錯誤，走既有 `GET /api/replication`。
- **Web 遮蔽區域（§212）**：設定頁第 17 個次分頁「遮蔽區域」——篩選（類型／來源 ID／頻道／起迄／上限 1–500）、清單、新增（clip／snapshot、來源 ID、頻道、影像時間、x／y／寬／高、實心）、刪除，走既有 `/api/redactions`。
- **Web 錄影排程（§211）**：設定頁第 16 個次分頁「錄影排程」——清單、新增（頻道／星期七勾選／起迄 HH:mm／啟用）、刪除，走既有 `/api/recording/schedules`。
- **Web 偵測紀錄（§210）**：設定頁第 15 個次分頁「偵測紀錄」——篩選（頻道／類別／最低信心度／起迄／上限 1–500）、類別統計與偵測明細（框 x,y,w,h），走既有 `/api/detections` 與 `/api/detections/summary`。
- **Web POS 對帳（§209）**：設定頁第 14 個次分頁「POS 對帳」——交易查詢、對帳（總數／相符／未符／重複）、異常偵測（金額離群／短時連發），走既有 `/api/pos`、`/api/pos/recon`、`/api/pos/anomalies`。
- **Web 認證提供者（§208）**：設定頁第 13 個次分頁「認證提供者」——清單、新增（名稱／類型 ldap・oidc／設定 JSON／啟用）、啟用切換、刪除，走既有 `/api/auth/providers`。
- **Web 證據中心（§207）**：設定頁第 12 個次分頁「證據」——證據包清單、封裝、驗證（有效／過期／失敗原因）、簽章金鑰現況與換發，走既有 `/api/evidence*`。
- **Web 巡邏（§206）**：設定頁第 11 個次分頁「巡邏」——清單、新增／編輯（名稱／頻道／時窗 HH:mm／啟用／步驟 preset,dwell秒）、刪除，走既有 `/api/patrols`。
- **Web 法務保留（§205）**：設定頁第 10 個次分頁「法務保留」——清單、建立（頻道／起迄／原因／建立者）、撤銷，走既有 `/api/legal-holds`。
- **Web 分享連結（§204）**：設定頁第 9 個次分頁「分享」——清單、建立（類型／路徑／標籤／到期／使用上限）、撤銷、刪除，走既有 `/api/shares`。
- **Web 報表（§203）**：設定頁第 8 個次分頁「報表」——通知紀錄（`GET /api/notifications?limit=`）與每日報表（`GET /api/reports/daily?from=&to=`，離線次數＋錄影摘要／容量趨勢／事件統計）。
- **Web 維護（§202）**：設定頁第 7 個次分頁「維護」——立即執行保留清理（`POST /api/retention/run`）、立即備份（`POST /api/backup/run`）與最近備份紀錄（`GET /api/backup/runs`）。
- **Web 警報規則（§201）**：設定頁第 6 個次分頁「警示規則」——清單、新增／編輯規則、啟用切換、刪除，走既有 `/api/alert-rules`（寫入 admin-only）。
- **Web 稽核日誌（§200）**：設定頁第 5 個次分頁「稽核」（唯讀查詢 `GET /api/audit`＋篩選類別／操作者／動作／起迄／上限，CSV 匯出走 `/api/audit/export.csv`）。
- **Web 帳號管理（§199）**：設定頁第 4 個次分頁「帳號」（清單／新增／編輯角色與顯示名稱／停用／刪除），走既有 `/api/accounts`（寫入 admin-only）；第二輪對稱盤點表見 §199.1（稽核、警報規則、保留備份、通知報表、分享證據等仍為缺口）。
- **桌面門禁統計圖表（§197）**：設定中心門禁頁第 11 個子頁「統計」（日／時分桶），用 `AccessStatsRepository.Query` 後在 `Canvas` 自繪最近 24 桶的堆疊長條（放行綠／拒絕紅）與總計文字。
- **桌面刷卡記錄即時更新（§196）**：刷卡記錄子頁「即時更新」勾選訂閱 `PongeeAccessHost.DoorEventInserted`，新事件切回 UI 插最前（同 id 忽略、上限 500 列），取消或關窗退訂。
- **桌面門禁頁自動刷新（§195）**：門禁頁可見時每 10 秒重算總覽文字與互鎖狀態欄（`_accessLiveTimer`，離開頁面與關窗停掉），只動唯讀狀態、不重讀編輯區。
- **桌面門禁總覽（§194）**：`/api/access/overview` 的計算抽到 Storage `AccessOverviewBuilder`（API 與桌面共用）；桌面門禁頁頂端唯讀總覽卡片（在線數、作用中互鎖／緊急全開、自動開門中、卡片到期、今日放行／拒絕）＋重新整理鈕。
- **桌面進出報表子頁（§192）**：設定中心門禁頁第 10 個子頁「進出報表」（唯讀日明細＋依卡彙總），查詢與 CSV 匯出共用 `AccessAttendancePolicy`／`AccessAttendanceCsv`（與 §179／§180 同口徑，上限 92 天，UTF-8 BOM）。
- **桌面卡片批次操作（§191）**：卡號清單多選＋批次啟用／停用／延長（1–3650 天）／刪除，逐筆與彙總 `access.card.batch` 稽核；延長規則共用 `AccessCardBatchPolicy`（與 §183 API 同口徑）。
- **桌面刷卡記錄子頁（§190）**：設定中心門禁頁第 9 個子頁「刷卡記錄」（唯讀），以門／卡號／放行／筆數上限查 `DoorEventRepository.Query`，清單顯示本地時間、門名、卡號、方向、放行、理由。
- **桌面門禁頁對稱補齊（§189）**：設定中心門禁頁的門設定加一進一出模式與重複讀卡間隔（`AccessDoorRepository.SetAntiPassback`）、測試開門加原因並寫 `access.door.open` 稽核、互鎖清單加狀態欄與重新整理鈕＋作用中緊急全開數；未補項（總覽、報表、批次、圖表、即時事件列表）列於 §189.1。
- **即時門禁事件推播（§187）**：`GET /api/access/events/ws`（WebSocket，輪詢 `door_events` 新資料推 camelCase JSON 幀，握手前定起點不重播歷史）；Web 刷卡記錄以 `createAlertSocket` 自動重連接收、新事件插最前、狀態列顯示連線狀態。
- **門禁統計圖表（§186）**：Web 門禁頁統計區的放行／拒絕比例條與最近 24 個分桶的堆疊長條圖（`renderAccessStatsChart`，純前端、`textContent` 與 `styles.css`、符合 CSP）。
- **定期自動對時與時鐘偏差告警（§184）**：設定鍵 `access.timesync.enabled`／`interval_hours`／`max_offset_seconds`＋`AccessTimeSyncPolicy`；`AccessTimeSyncMonitor` 到期的門記對時、偏差超標寫 `access_clock_drift` 事件＋通知（同門同日一次）＋`access.timesync.auto` 稽核；`/api/config` 三欄位與驗證；Web 設定頁三欄位。
- **卡片批次動作（§183）**：`POST /api/access/cards/batch`（enable／disable／delete／extend；cardIds ≤500、extend days 1–3650、`max(now, 原到期日)+days`；逐筆 `results`＋逐筆與彙總稽核）；Web 卡號表勾選欄、全選與批次操作列。
- **遠端開門原因註記（§181）**：`POST /api/access/doors/{id}/open` 可選 body `{ reason }`（≤200 字元）→ 稽核 `access.door.open` 明細加「原因：…」；不帶 body 的舊呼叫不變；Web 門清單上方原因輸入框。
- **進出報表依卡彙總與 CSV（§180）**：`AccessAttendancePolicy.BuildCardSummary`（跨日依卡合併）與 `AccessAttendanceCsv`（日明細／依卡彙總／`all` 兩段）；`GET /api/access/attendance` 加 `cards`；`GET /api/access/attendance/csv`；Web 依卡彙總表與兩顆 CSV 匯出鈕。
- **進出報表／考勤（§179）**：`AccessAttendancePolicy` 依本地日期＋卡號彙總首次進／最後出／進出次數／被拒／在場分鐘；`GET /api/access/attendance`（唯讀，上限 92 天）；Web 門禁頁「進出報表（考勤）」表單與表格。
- **門禁總覽／互鎖狀態（§178）**：`GET /api/access/overview`（控制器／門在線、作用中互鎖、緊急全開、自動開門中、卡片到期、今日放行／拒絕）與 `GET /api/access/interlock-status`；Web 門禁頁總覽卡片列與互鎖表狀態欄。
- **一進一出／重複讀卡（§174）**：門可設 `anti_passback_mode`（off／single／multi）與 `repeat_card_seconds`（0–600）；`/api/access/evaluate` 給 `direction` 時套 `AccessSwipeGuard`（狀態在 `access_card_trails`），`record=true` 寫入狀態；Web 門設定與模擬判定表單可設。
- **效能（§176）**：頻道連線並行啟動、音訊取樣率延後到建立工作階段探測、檢索視窗建構不重建 FTS、時段查詢 2 秒 TTL 快取（寫入即失效）、分享連結服務延到 ApplicationIdle。
- **效能（§175）**：Web／QCTek 相容服務延後到 `ApplicationIdle` 啟動、`OnLoaded` 階段計時 log、門清單與自動開門監看 N+1 預載、`door_events` 去重查詢改 ISO 範圍＋索引。
- **門禁事件標籤與篩選（§173）**：`EventTypeText` 認得 9 個 `access_*` 事件類型（規則下拉可選）、`EventDetailText` 在地化 6 種門禁詳情；`ForensicSearchHit` 帶 `eventType`，Web 事件頁與即時警報流顯示類型名稱、來源下拉可只看「門禁警報」（`access_` 前綴）。
- **刷卡被拒通知（§172）**：設定鍵 `access.denied_notify`（預設關；`/api/config` 或 Web 設定頁開關）開啟後，被拒的 `door_events` 轉事件中心 `access_denied`（channel NULL）並走通知中心，同一卡／門 60 秒節流；桌面 `MainWindow` 與 `POST /api/door/events` 皆接上 `AccessDeniedNotifier`。
- **卡片到期提醒（§165）**：`AccessCardExpiryPolicy`（設定鍵 `access.card_expiry_days` 1–365 預設 7）判定 `expiring`／`expired`；`AccessCardExpiryMonitor` 啟動時與每日檢查，寫事件中心（`access_card_expiring`／`access_card_expired`，channel NULL）＋通知中心＋稽核 `access.card.expiry_check`；`GET /api/access/cards` 帶 `expiryState`／`expiryDaysLeft`、`/api/config` 可調天數；Web 卡號表顯示到期狀態。
- **卡號編輯（§164）**：`PATCH /api/access/cards/{id}`（省略＝沿用、空字串＝清空有效起迄、重複卡號 409、驗證錯誤 400、稽核 `access.card.update`）；Web 門禁頁卡號表加編輯鈕與編輯表單（選取帶入、日期留空清空），桌面設定中心卡號頁加「啟用」勾選與「更新選取卡號」鈕。
- **刷卡記錄查詢（§163）**：`GET /api/door/events` 回應新增 `raw`（控制器原始回應）；Web 門禁頁「刷卡記錄」區塊可依時間區間／門／卡號／放行／筆數上限查詢，表格顯示時間、門、卡號、方向、放行、理由與原始 hex，並可匯出 CSV（UTF-8 BOM）。
- **一週時段查詢（§159）**：`AccessWeeklySchedule.Expand` 把時段群組展開成人看得懂的一週清單（星期、起迄、跨午夜與承接前一日，規則與 `AccessDecision.IsWithin` 一致）；`GET /api/access/doors/{id}/schedule`／`GET /api/access/time-groups/{id}/week`；Web 門禁頁門設定下方顯示所選門的一週時段。
- **心跳輪詢與門檻（§158）**：Web 門禁頁以 `setTimeout` 鏈每 5 秒更新心跳欄（僅門禁頁可見時、只更新格子不重建表格）；心跳失聯門檻 `access.heartbeat_missed`（1–20、預設 3）可由 `/api/config`／桌面門禁頁／Web 設定頁調整，`PongeeAccessHost.RefreshAndStart` 每次重讀並傳給監看器。
- **刷卡事件連動錄影（§157）**：門可綁定攝影機頻道（`access_doors.camera_channel_id`）；`PongeeDoorMonitor.EventInserted` → `PongeeAccessHost.DoorEventInserted` → `MainWindow.OnAccessDoorEvent` → `AccessDoorEventLinker` 觸發 `RecordingScheduler.RegisterEvent`、`AccessEventSnapshotWriter` 截圖（`access-door-…bmp`）與 `BookmarkRepository` 回放書籤；Web 與桌面門設定可選對應攝影機。
- **保留期（§156）**：`MetadataRetentionPruner` 新增 `access.retention.days`（預設 365、0＝永久保留），保留迴圈每小時清 `door_events` 與過期 `access_heartbeats`；`access` 類別稽核沿用 `audit.retention.days`；設定中心與 Web 設定頁可調（`accessRetentionDays`）。
- **錯誤訊息（§149／§150）**：角色閘門的 403 回應帶 `message`（「權限不足：此操作需要管理員（admin）角色。」）；Web 的 `errorLine`／`failureText` 把 403 →「需要管理員權限」、401（`unauthorized`）→「未登入」，其餘優先用 API 的 `error`，沒有才顯示「請求失敗（狀態碼）」——涵蓋門禁頁、健康／授權／匯出輪詢與 WHEP 協商。
- **文件**：`docs/QCV8001-BEHAVIOUR-SPEC.md` §81–§150、`docs/PONGEE-DECODE-PLAYBOOK.md`、`docs/FIELD-VERIFICATION-CHECKLISTS.md` §16（D-13）、§18（D-14 門禁第二波實機驗收）、`docs/PONGEE-COMMAND-REVERSE-ENGINEERING.md`（B10 待確認命令反組譯工作單，§263）。

### 16.3 地圖 × IO × AI × 錄影 整合案例

```
門磁開啟 (DI) ─► 警報分級=一般
   ├─► 地圖：該感測器圖釘閃爍＋綁定鏡頭角標
   ├─► 綁定鏡頭 Smart 錄影（次流→主流＋預錄）
   ├─► AI（§5）判斷「有無人員」→ 有人：緊急通知
   └─► 動作鏈：DO 開補光燈／發 Webhook
```
- 統一事件源：AI 事件、IO 事件、設備離線、Tamper 皆彙入同事件引擎與地圖圖層

### 16.4 對應更新

- §14.1 #3 Map View：升為 **P0′（本節完整設計）**
- §14.1 #16 感測器 IO：升為 **P1**
- §10 里程碑：**M8** 內含「電子地圖＋警報 IO」交付
- 模組：新增 `HeliVms.Io`、`HeliVms.Maps` 專案（見 §2 目錄結構）

### 16.5 驗收標準

- [ ] 上傳平面圖 → 佈攝影機/IO 圖釘 < 5 分鐘完成
- [ ] DI 觸發後：地圖閃爍 + 綁定鏡頭自動 Smart 錄影 + 動作鏈生效
- [ ] DO 由測試面板遠程開關且有狀態回饋
- [ ] 多樓層切換與「警報列表↔地圖」雙向定位流暢

---

## 17. 即時監看完整功能

> 收斂並展開 §3.3（管道）與 §8.4（互動）之即時監看，涵蓋多分割、數位放大、PTZ、拍照。

### 17.1 多分割布局

- **預設布局集**：1 / 4 / 6 / 8 / 9 / 13 / 16 / 25 / 32（含 12／20 自選）；頂欄布局切換器 ＋ 快捷鍵
- **自訂布局**：任意格位組合（拖格調整）、儲存多組命名布局、一鍵套用；布局含每格影音設定（音訊靜音/跟隨）
- **拖放交換**：格位拖放換鏡頭；空格先填已連線通道（智慧填充）
- **頁簽式布局**：多分頁（如「大門區」「廠房區」），各記憶布局與通道
- **雙螢幕**：拖動格面浮窗至副螢幕當獨立分割牆（§11.3）
- **全螢幕**：F11 全螢幕、隱藏 OSD、滑鼠移動才顯示工具列
- **輪播巡視（Sequential Rotation）**：整牆自動切頁、間隔可設（5–120s）、暫停即停
- **每格狀態角標**：● 錄影紅點 / 連線綠 / 離線灰 / 警報閃爍 / 遮蔽標示；右上角 FPS

### 17.2 單路放大

- 點兩下 → 單路放大（浮窗置頂，可拖至副螢幕）；再點兩下或 Esc 還原
- 放大窗保留完整功能：PTZ、快照、語音、錄影開關、立即回放
- 放大與布局間切換狀態互不遺失（多分割中的格子不死，回歸原位）

### 17.3 數位放大（Digital Zoom / ePTZ）

- **操作方式**：滾輪縮放（以鼠標為中心）、拖曳框選局部放大、＋/－鍵步進
- **技術**：於解碼幀上裁切＋`swscale` 縮放（ePTZ），**不重開串流**（頻寬零增加，承 §14.7）；放大 1–8×、顯示倍率指示
- **解析度策略**：放大時靜態讀取通道最高解析度幀（暫占硬解通道），鬆開自動釋放；全屏中縮放時優先滿解析
- **與其他功能互斥**：影像處理濾鏡（§8.4 美化）啟用時禁縮放；縮放中不觸發 PTZ 動作
- **回放互補**：即時監看不支援的 zoom 由回放 seek 取幀補齊

### 17.4 PTZ 控制（Live PTZ 控制台）

- **方向**：8 向 D-Pad（含斜向）、Home 回中、連續移動 ContinuousMove
- **速度**：速度滑桿（0–100%）即時反應；按住方向持續移動、放開停止
- **Zoom/Focus/IR**：電動變焦、對焦微調、AutoFocus、IR 開關（如設備支援）
- **預設點**：儲存 / 呼叫 / 命名 / 刪除（與 §7.3 管理共用同一資料）
- **巡視（Tour）**：啟動 / 停止、進度顯示
- **點擊跟蹤**：滑鼠於畫面點擊 → 該點置中（ONVIF 相對移動或 L2 SDK，§7.9.6 轉譯）
- **顯示**：格面 hover 浮動 PTZ 棒、單路放大/全螢幕常駐；連續動畫指示
- **焦點鎖定**：回放或縮放中自動禁用 PTZ（防誤觸），可設定切回

### 17.5 拍照（Snapshot）

- **單路**：快門鍵 / 右鍵 / 鍵盤 `S` — 立即抓當前顯示幀；對話框預覽、選格式（JPEG/PNG）、畫質、儲存路徑
- **多路批量**：「整牆快照」一次抓取目前布局內所有通道（齊時）
- **來源**：監看框抓即可（響應 <200ms）；錄影中單幀提取無需開流（mpv screenshot，§3.3）
- **浮水印**：每張含通道名＋牆鐘時間（可選燒錄），證據力與個資法一致
- **檔名規則**：`CAM{channel}_{yyyyMMdd_HHmmss_fff}.jpg`，集中 `snapshots/`
- **快照瀏覽器**：按通道／時間段檢索、縮圖牆、勾選批次下載／刪除、可一鍵送匯出精靈封包
- **與事件整合**：警報/AI 觸發的快照（§5）與手動快照同源管理

### 17.6 其他即時監看增強

- **即時語音**：揚聲器按鍵即時監聽（§3.4）
- **立即回放**：格面點「立即回放」→ 該通道過去 30/60s 浮窗回放，不退出監看
- **手動錄影**：格面上錄影開關即時啟停（對應 §15.1 manual）
- **診斷模式**：每格顯示 FPS / 延遲 / 解碼負載（on-demand，效能無感）
- **OSD 浮水印**：通道名＋時間＋錄影紅點（顯示層，隨佈局開關）

### 17.7 驗收標準

- [ ] 32 路布局切換 < 1 秒無明顯卡頓
- [ ] 數位放大至 8× 順滑（≥15fps）、框選縮放命中正確
- [ ] PTZ 方向/速度/預設點/巡視在兩品牌（例：海康 L2＋Axis/ONVIF L1）驗證通過
- [ ] 快照 1 鍵 < 200ms 完成且含浮水印；批量快照齊時
- [ ] 放大/回放中 PTZ 鎖定生效，無誤觸

### 17.8 監看群組頁簽（已實作）

> 對應 §17.1「頁簽式布局」；資料表見 §4（`channel_groups` / `channel_group_members`）。

- **頁簽列**：監控中心上方一個 `TabControl`（`GroupTabs`），第一個頁簽固定為「全部」（`Main.GroupAll`，顯示所有頻道），其餘為使用者自訂群組。頁簽樣板只含 `TabPanel`（僅標題列），**不**複製下方監看牆——全體共用同一個 `MonitorArea`。
- **一台一組**：一台攝影機最多屬於一個群組，由 `channel_group_members.UNIQUE(channel_id)` 在資料層保證；`ChannelGroupRepository.Assign` 先刪除該頻道既有歸屬、再附加到目標群組末端（故重複呼叫即為改派）。**UI 不自動改派**：`MonitorGroupWindow` 的「加入」會先查 `GroupOf`，已在其他群組者一律擋下並提示所屬群組，要改派須先移除再加入（否則直接 `Assign` 會把該台從舊群組悄悄搬走，操作者只看到舊群組莫名空了）。來源清單對已歸屬頻道在名稱後標示「（群組：…）」（`Channels.GroupAssignedLabel`），異動後即時刷新。
- **切頁簽不中斷錄影**：切換只呼叫 `ChannelManager.ReconcileAsync` 改派**既有**工作階段的格位（不重連）。`ConnectAsync` 會先拆再建、等於中斷所有攝影機錄影，故嚴禁在切頁簽路徑使用。群組看不到的頻道其最後一張影格由 `ClearCellsBeyondChannels(wall.Count)` 清掉，否則頁簽上會殘留別頁畫面。
- **各頁簽記憶格數**：`MonitorLayoutPrefs`（`ui.json`）以頁簽鍵（`all` 或群組 Id 字串）分別記住格數與最後停留頁簽；離開頁簽前先 `Remember(_activeGroupId, CurrentCellCount())`。舊版單一 `cells` 整數視為「全部」頁簽，仍可讀，升級不歸零版面。
- **群組管理**：設定中心 →「裝置與頻道」頁的「監看群組」按鈕開啟獨立的 `MonitorGroupWindow`（建立／改名／刪除 ＋ 成員加入／移除／上下移）；僅管理員（`SessionContext.IsAdmin`）可開啟與異動，唯讀帳號的入口按鈕停用。刪除採兩段式確認，因 CASCADE 會清掉成員歸屬、無法復原。（M309 前此區塊夾在「頻道管理」視窗 `ChannelManagerWindow` 底部，已抽出。）
- **群組內排序**：群組頁簽拖曳改的是群組內 `position`（`ChannelGroupRepository.Move`），不動全域 `display_cell` 與頻道名稱；「全部」頁簽的拖曳與「復原」維持原全域排序語意（在群組頁簽按「復原」會先切回「全部」）。
- **回到「全部」**：目前群組被刪除時，`ReloadGroupTabs` 會退回「全部」頁簽，否則 `WallChannels` 會永遠回傳空清單、監看牆空白卻無任何錯誤。
- **契約**：`ChannelGroupRepositoryTests`（儲存層）、`MonitorLayoutPrefsTests`（偏好檔相容與多頁簽互不干擾）、`ChannelGroupContractTests`（桌面接線、兩段式刪除、管理員守門、切頁簽不重連）。

---

## 18. 網路與通訊總覽

> 彙整設備連接（北向）、本地 IPC、遠程存取、通知外送、安全與診斷為統一視圖。
> 關聯：§3.1（串流）、§14.3（遠程）、§5（通知）。

### 18.1 三平面架構與埠規劃

| 平面 | 用途 | 走線 | 埠（可改） |
|---|---|---|---|
| **控制平面** | 設定/查詢/PTZ/管理 | REST API（本地 IPC 或遠程）＋ WebSocket 事件 | 8443 (TLS) |
| **媒體平面** | 即時監看/回放/對講 | RTSP(內) / WebRTC(遠程) / HLS(相容) | 555 內（RTSP）、UDP 19022+（RTC） |
| **通知平面** | 警報外送 | Webhook（出站）／SMTP／SNMP trap | 出站 443/587/162 |
| 本機 IPC | UI ↔ 錄影服務 | 具名管道 `\\.\pipe\HeliVms\svc`（本機預設）；TCP 8443（遠程管理，選配） | - |

- 所有埠管理集中一份 `ports` 設定群；衝突偵測與佔用顯示
- 遠程存取建議經反向代理終止 TLS（Caddy/nginx），HeliVms 內部可混用 HTTP，降低面風險

### 18.2 設備連接（北向：HeliVms → 攝影機）

- **傳輸模式**：RTSP 預設 **TCP**（穩定、穿透易）；可選 UDP（低延遲）、組播 multicast（UV 場合）
- **認證**：Digest 優先、Basic 兜底、RTSP over TLS（若設備支援）
- **頻寬預算**：32 路全主流 4M ≈ 128 Mbps → 抽幀/次流自動降載（§3.3）；預算超過時優先保錄影路
- **健康與重連**：心跳 + 指數退避（1s→2s→4s…≤60s），斷線不中斷已緩存幀；SPS/PPS 變更後重新協商（`h264` paramset 更新、VPS/SPS 節流）
- **網路種類標記**：即時連線（監看）可短暫離線；錄影連線永不因監看讓出
- **多網卡**：可指定來源網卡（管理網/錄影網分離）
- **WS-Discovery／ONVIF 探索**：§7.2 皆走此介面

### 18.3 本機 IPC（UI ↔ 錄影核心）

- 預設**具名管道**（本機零 TCB）；同一主句可以 TCP 8443 遠程接管（P1 多機）
- 協定：**訊息（binary, MessagePack）**優先於 JSON（低開銷），RPC + 事件訂閱兩種通道
- 事件訂閱：`subscribe` 過濾器（依通道/事件型別），心跳保活、逾時自動重連
- 版本相容：請求帶 `protocol_version`，服務端向後相容、舊版客戶端提示升級
- 渲染極限考量：媒體永不經 IPC — 影像以共享記憶體/句柄直接呈現（次級回路）

### 18.4 遠程存取（P0，承 §14.3）

- **API**：`HeliVms.WebApi`（ASP.NET Core）REST + JWT（短效 access＋refresh）；WS 事件推送
- **實時監看**：**WebRTC**（WHIP 入/ WHEP 出），STUN/TURN 可配（NAT 穿透），延遲目標 < 1.5s
- **回放**：HLS（依關鍵幀索引生成片段，§3.2）／MPEG-DASH 支援
- **下載**：遠程喚試取錄影片段（限制時長與速率，防止拖垮頻寬）
- **TTL／稽核**：遠程連線記錄、檢閱者權限起跳（§14.3）
- **反向代理整合**：X-Forwarded-* 取真實 IP、IP 白名單、失敗登入鎖定

### 18.5 通知外送（通知平面）

| 通道 | 用途 | 狀態 |
|---|---|---|
| Webhook | JSON payload `{type, channel, ts, data}` 推送至第三方系統 | ✅ 核心（§5 INotifier） |
| SMTP | 事件郵件（含快照附件） | P1 |
| SNMP trap | 整合既有網管中心（NOC） | P1 |
| 行動推播 | 遠程 App 警報推送 | P3 |
| MQTT | 自動化平台（HA 等，§14.7 #15） | P3 |
| team+ | 互動資通 team+ 警示推播（`application/x-www-form-urlencoded` POST 至 API 選配模組；欄位 `account`／`api_key`／`chat_sn`／`Content_type`／`msg_content`，鍵 `notify.teamplus.*`、env `HELIVMS_TEAMPLUS_*`） | ✅（M317；選配模組） |
- 通知內容仲裁：同事件 N 分鐘合併、靜默時段（免擾）、可驗證重試（指數退避＋queue）

### 18.6 安全與認證

- **本地**：本機帳號 **PBKDF2**（BCL `Rfc2898DeriveBytes`，SHA-256、100k iter）＋失敗鎖定、RBAC admin/viewer，**M42 已實作**；**企業**：LDAP/AD/OIDC SSO（P1，§14.7 #1）
  - **角色入口契約（M233）**：`MainWindow.ApplyRoleRestrictions` 對 viewer 把管理按鈕設為 `IsEnabled = false`，但那只是關掉滑鼠——與授權層同一個形狀，硬擋在 handler 的 `RequireAdmin()`／`SessionContext.IsAdmin`。桌面無 WPF 執行期測試，靠人工複查擋不住「新增按鈕忘了 guard」，因此比照授權契約（§19.4）新增 `RbacEntryPointContractTests`：每個停用按鈕的接線 handler（必要時追一層轉呼叫）必須擋管理員、表格與 `ApplyRoleRestrictions` 雙向對帳、`ApplyRoleRestrictions` 必須在 `OnLoaded` 被呼叫，另外把「看得到但只在 handler 擋」的入口（事件中心 CSV 匯出）也納入。三項都以 mutation 驗證。
- **API 金鑰中介軟體邊界（M234）**：`ApiKeyAuthMiddleware` 保護 `/api/*`（`health` 例外）、常時比較、每來源失敗 429、未設金鑰且非 Development 時 fail-closed。補齊先前未測的邊界，避免「順手改寬」而無感：Development 無設定時接受 dev 金鑰；有設定金鑰時即使是 Development 也以設定值為準（防誤帶 Development 退回 dev 金鑰）；**query-string `?key=` 僅在 WebSocket 升級請求被接受**（一般請求把秘密放 URL 會被拒，否則秘密會進 access log）；非 `/api/` 路徑（SPA 靜態檔）不受金鑰檢查（fail-closed 不能連 HTML 都擋掉）。WebSocket 分支以 `IHttpWebSocketFeature` 注入驗證，`?key=` 與拒絕兩向及非 API 繞過都以 mutation 驗證。 另外，新增顯式逃生門 `HELIVMS_API_KEY_DISABLED=1`：設定後完全略過 `/api/*` 的 Bearer 驗證（含 Production），僅供受信任且未對外開放的本機環境；預設不開啟以維持 fail-closed，`ApiKeyAuthMiddleware` 於啟用時記一筆警告，並由 `DisableSwitch_WithProductionAndNoKey_AllowsAnonymousCallers` 與 `DisableSwitch_Unset_KeepsApiProtected` 兩測試釘住開與關兩態。
- **內嵌 Web 服務可由設定中心啟停（M305）**：設定中心新增「網路」頁，控制 `HeliVMS.WebApi` 在桌面行程內啟停（`WebHost`，鍵為 `web.enabled`／`web.port`／`web.allow_no_key`）。只綁 `localhost`，並把桌面正在用的資料庫與資料根目錄明確傳入，避免內嵌主機另開一份資料庫；內嵌時以 `WebApiHostOptions.IncludeHostedServices=false` 停掉背景服務，避免與桌面保留迴圈重複清理同一批檔案。啟動接線與「不重複掛保留清理」由 `WebServiceContractTests` 釘住。
- **網路頁 NTP 對時（M305；引擎為 M68，§11.1）**：同一「網路」頁可設定 `ntp.enabled`／`ntp.server`（預設 `time.windows.com`）並「立即對時」。校時引擎沿用 M68 的 `NtpClient`／`NtpFrames`（RFC 5905 SNTP），並把查到的伺服器時間寫回系統 UTC 牆鐘（`SystemClock.TrySetUtcNow`）：錄影時間戳一律取系統牆鐘，若只查時間卻不調鐘，頁面會顯示合理偏移量、操作員以為校時成功，但證據時序仍對不上。`SetSystemTime` 需要 `SeSystemtimePrivilege`（一般權杖預設沒有，故 `SystemClock` 先 `AdjustTokenPrivileges` 啟用；失敗時回報原因）。取得伺服器時間後不論調鐘成功與否都記錄 `ntp.last_sync_utc`／`ntp.last_offset_ms` 供頁面重開時顯示。`ntp.enabled=1` 時主視窗於啟動對一次、之後每 6 小時對一次（`_ntpTimer`），關閉時停掉。**桌面無權限時改由服務代為校時（M310）**：桌面多數以一般權限執行（UAC 篩選權杖已移除 `SeSystemtimePrivilege`），就地 `SetSystemTime` 必失敗且回覆 `ERROR_INVALID_PARAMETER`（參數錯誤，與權限無關的假訊息）。因此 `NtpSync` 就地校時失敗時改寫入 `ntp.request_utc` 請求並在畫面顯示「已請背景服務校正」（`Settings.NtpClockSetDelegated`），由以 LocalSystem（或具 `SeSystemtimePrivilege` 之服務身分）執行的 `HeliVMS.Agent` 服務 `NtpSyncWorker` 每 30 秒檢查一次 `NtpSettings.IsDue`（有未套用請求或距上次嘗試逾 6 小時）後代為查時、校鐘，並回寫 `ntp.clock_set_utc`／`ntp.clock_error`／`ntp.applied_request_utc`；`SystemClock` 因此移到 `HeliVMS.Core.Ntp` 供桌面與服務共用，`HeliVMS.Agent` 的 TFM 亦改為 `net10.0-windows`。排程判斷與設定鍵以 `NtpSettingsTests` 行為驗證，接線由 `NtpTimeSyncContractTests` 釘住。**`SYSTEMTIME` 漏 `Day` 的修正（2026-12-16）**：`SystemClock` 的 `SystemTime` 原本只有 7 個 `ushort`（14 位元組）——漏了 `wDay`，`SetSystemTime` 讀到整排位移的欄位；毫秒 ≤59 時「成功」但把時鐘設成錯的日期時間（現場把時鐘設快 9 小時），毫秒 >59 時 `wSecond` 超出 0–59 回 `ERROR_INVALID_PARAMETER`（這正是先前被誤認為「無權限」的「參數錯誤」）。已補上 `Day` 並改 `public`，由 `SystemClockTests`（結構大小 16 與八欄位移、`Day` 有填、欄位不位移）釘住。
- **WEB 登入與 WPF 共用身分帳號並簽發工作階段（M306）**：`POST /api/accounts/authenticate` 不需 API 金鑰即可到達（同 `/api/health`），以 `AuthService`（＝WPF 同一份帳號庫）驗證後由 `AccountSessionStore` 簽發 12 小時、32 位元組 CSPRNG 的工作階段 token，SPA 之後以 `Bearer <token>` 存取全部 `/api/*`——`ApiKeyAuthMiddleware` 把該 token 與 API 金鑰視為同一層憑證，金鑰為憑的舊呼叫端完全不受影響。`POST /api/accounts/logout`（無金鑰可達）撤銷 token。`AccountSessionStore` 刻意用記憶體暫存：登出要真能撤銷，且主機（或桌面程式）重啟後工作階段即失效，瀏覽器重新登入即可。顧及「登入才是不需要金鑰的主入口」，`/?key=`（WebSocket）與 `Bearer` 都接受 token；登入成功後 token 同時寫進 SPA 的憑證槽，因此 WebSocket 告警串流與 WHEP 也不需另外餵金鑰。過期／登出／偽造 token 都在 `ApiKeyPolicyTests` 以行為測試釘住（含端點層的登入→存取→登出→拒收）。
- **主機檔案存取政策（M235，§14.7 #4）**：`PathAccessPolicy` 把 evidence／shares／backup 侷限在 `HELIVMS_ALLOWED_ROOTS`，未設定根目錄一律拒絕，證據包另准伺服器自有的 `helivms-evidence` 目錄。這類程式碼只會「靜默放寬」而不會壞掉——原本只有 API 層三條行為測試（證據／備份／分享各一），核心類別本身沒有單元測試，於是補上 `PathAccessPolicyTests`：無根目錄時全拒、設定值以 `;`／換行切分並正規化、尾端分隔符去除、大小寫去重、真子路徑才算（後綴前綴與 `..` 逃逸皆拒）、證據目錄只對 `IsEvidencePath` 開放而非一般 `IsAllowed`、無法正規化的根目錄被丟棄，以及 `ValidateBundleName` 對路徑分隔符／保留名／控制字元／長度的拒絕。fail-open（`IsAllowed` 回 true）與拿掉包名字元檢查兩個 mutation 都確認會紅。
  - **錄影閘門入口契約（M237，§19.4）**：`LicenseService.CheckRecording` 是「通道上限」唯一的落點（`RecordingGateTests` 已驗證到期／時鐘回流／作廢／超限），而真正開始寫分段的地方是 `SegmentRecorder`。今天呼叫點剛好只有排程（`RecordingScheduler.ReconcileAsync`）與人工（`ChannelSession.SetRecordingAsync`）兩處、都問了閘門——但這是「目前剛好」，不是「結構上不可能漏」：將來加一條事件觸發錄影就能在 `new SegmentRecorder(` 多一行而繞過上限。因此新增 `RecordingGateContractTests`（掃整個 `src`）：每個建立點的外層方法必須先問 `CheckRecording` 再建立、閘門結果必須真的被 `Allowed` 分支採納（只呼叫不判斷等於沒擋）、要帶 `RecordingGateSources`（稽核才分得出人工與排程）、且任何未列入契約表的建立點都讓測試紅。第一版的簽章解析抓不到泛型回傳型別（`public async Task<Foo(`），等於漏掉整個第三種建立點，已修正共用解析器。三個方向都做 mutation 確認會紅。
- **TLS**：TLS 1.2+；憑證可自簽（將導引申請）或 ACME 自動簽發；私鑰保護（DPAPI）
- **埠偵測**：預設埠綁定 127.0.0.1（本機 IPC），僅遠程選配才對外開放
- **速率限制**：API 每 IP 限速、登入滑動驗證、CSRF 保護（Cookie 場景）、CSP 標頭（Web）
- 稽核：所有網絡存取寫 `audit_logs`（§11.5），含 IP／來源方

### 18.7 網路診斷與工具

- **介面健康**：每通道網路統計（封包遺失/抖動/重傳/RTT）
- **網路工具**：ping／traceroute／埠測試（含「錄影核心→攝影機」往返）、測速（上/下行）
- **抓包輔助**：FFmpeg `-trace`/轉 dump 待選目錄，支援客服診斷（§11.6）
- **QoS**：媒體資料可打 DSCP/AF（企業網）、流量塑造限制遠程觀察帶寬
- **多 NIC 監控**：哪個網卡貢獻高頻寬／故障切換顯示

### 18.8 穩定性設計

- **jitter buffer**：監看可容忍 50–150ms 抖動；錄影走穩定管道不理會短期抖動
- **重協商**：編碼參數變更（SPS/PPS/GOP 變動）自動重新初始化解析器，不重連
- **緩衝與背壓**：解碼器佇列有限，滿則抽幀（面板 FPS 顯示實際值）
- **網路風暴保護**：單通道重連頻率限流、全站連線數上限、發現風暴限流（WS-Discovery 間隔）
- 遠程斷線後：WebRTC 自動 ICE restart、HLS 播放器續播銜接

### 18.9 驗收標準

- [ ] RTSP over TCP 32 路連續 7 天零中斷（含斷電重啟）
- [ ] 斷線重連 < 5s 且錄影不造成空洞
- [ ] 遠程 WebRTC 監看延遲 < 1.5s、HLS 回放可 seek
- [ ] Webhook 觸發至第三方送達 < 2s（含重試保證）
- [ ] 遠程 API 失敗鎖定與稽核軌跡完整可追

---

## 19. 授權與許可管理（原整合 Tools/ 授權系統）

> **2026-11-08 現況**：`Tools/` 已整批刪除（`d23b80a`），下列簽發工具不再位於 repo（`LicenseKeyGen`、`LicenseProducer`、`LicenseKeyGenUI`、`HeliVmsVerify` 與其測試專案已於 `0268a94` 自 slnx／CI 移除）。本節對 Tools 的描述保留為當時決策與格式歷史；產品端保留且有效的權威實作是 `src/HeliVMS.Licensing` 的驗證／解析路徑。若需要重新簽發或離線驗證，請自 git 歷史 `d23b80a^` 取回工具，或依 §19.5.1 格式另行產生。
>
> 授權有兩種格式：**HMAC 對稱版**（`Tools/LicenseKeyGen`，`AAAA-BBBB-CCCC-DDDD`）
> 與 **RSA-2048 非對稱版**（`Tools/HeliVMS.LicenseProducer` / `Tools/LicenseKeyGenUI`，
> `HELVMS-v2.{payload}.{sig}`）。`LicenseManager.Validate` 先判 HMAC 格式、非 HMAC 才走
> RSA，兩者並存；當時新簽發一律走 HMAC（見 §19.5.1 的取捨說明）。
>
> **單一真相來源**：`src/HeliVMS.Licensing` 為兩種授權格式的唯一權威實作。
> 當時的三個簽發工具（`Tools/LicenseKeyGen`、`Tools/HeliVMS.LicenseProducer`、
> `Tools/LicenseKeyGenUI`）皆直接引用該專案，不自行實作 MAC／簽章、序列化或設備碼計算，
> 避免格式漂移。

### 19.1 方案定案：RSA-2048 非對稱簽章

| 項目 | HeliVms 採行 | 說明 |
|---|---|---|
| 簽章 | **RSA-2048 / SHA-256 (PKCS#1)** | 驗證只需公鑰；私鑰僅存廠商側，出貨產品無法偽造金鑰 |
| 授權碼格式 | `HELVMS-v2.{Base64URL(payload)}.{Base64URL(signature)}` | 由 `LicenseSerializer` 唯一實作；payload 為 UTF-8 JSON |
| 公鑰嵌入 | 產品端 `HeliVMS.Licensing` 編譯期內嵌 `EmbeddedPublicKey` | 授權碼獨立字串，可傳真/Email 交付，免隨身碟 |
| 設備碼 | **WMI（CPU ProcessorId + MainBoard SerialNumber）→ SHA-256 → 前 32 碼 HEX** | 由 `MachineIdProvider.GetDeviceCode()` 唯一實作；**綁定全 32 碼，不接受前 4 碼子集** |
| 到期授權 | payload 含到期日；`永久` 以 `expiresUtc` 為 null 表示 | 勿再用「年份偏移+月日」的低精度編碼 |

> **設備碼補充**：CPU `ProcessorId` 在同型號機器上可能完全相同（常見於虛擬機），
> 故 `GetDeviceCode()` 要求至少兩項來源（CPU + 主機板序號），不足時補固定磁碟機雜湊與主機名稱。
> 早期版本曾以 MAC 位址雜湊出 64 hex 指紋，已改為 `GetLegacyFingerprint()`，
> 僅由 `LicenseManager` 在驗證時比對，確保既有授權不因演算法統一而失效。

### 19.2 授權碼 Payload 定義（v2）

payload 由 `LicensePayload` 序列化（`JsonNamingPolicy.CamelCase`），欄位如下：

```json
{
  "ver": 2,                          // 格式版本
  "id": "c30db29f392b41c3b626e3c4e41d2776", // 授權唯一識別碼
  "machine": "",                     // 設備碼 32 碼 HEX；空字串 = 不綁定機器
  "issuedUtc": "2026-09-12T17:16:33.5279514Z", // 簽發時間（UTC）
  "expiresUtc": "2027-09-30T00:00:00Z",       // 到期時間（UTC）；null = 永久
  "cameras": 32,                     // 最大通道數 1~1024
  "features": ["core","ai","gis"],   // 功能旗標，等級由此推導（§19.3）
  "issuer": "禾秝軟體開發團隊"        // 發行者／授權對象
}
```

> 等級**不**單獨寫入 payload。同一組 `cameras` + `features` 即代表一個等級，
> 另存 `tip` 欄位只會造成「功能相同但等級不同」的雙重真相，產品端也無從據此拒絕功能。
> 簽發端的 `--tier` 僅為輸入便利，由 `LicenseTiers` 展開為上述兩項。

### 19.3 等級 → 功能矩陣

| 等級 | max 建議 | 即時監看 | 錄影/回放 | 事件+AI(L0) | L1 AI 人/車 | L2 車牌/人臉 | 地圖/IO | 遠程存取 | 企業 AD/SSO |
|---|---|---|---|---|---|---|---|---|---|
| 基本版 | 4 | ✅ 4 路 | ✅ 全時 | ✅ motion | ❌ | ❌ | ❌ | ❌ | ❌ |
| 標準版 | 8 | ✅ | ✅ 含排程 | ✅ | ❌ | ❌ | ❌ | ❌ | ❌ |
| 專業版 | 16 | ✅ | ✅ | ✅ | ✅ | ❌ | ❌ | ❌ | ❌ |
| 進階版 | 32 | ✅ | ✅ | ✅ | ✅ | ❌ | ✅ | ❌ | ❌ |
| 企業版 | 64 | ✅ | ✅ | ✅ | ✅ | ✅(選購) | ✅ | ✅ | ✅ |
| 客製版 | ≤1024 | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |

> 上表為程式碼的鏡像：矩陣定義於 `src/HeliVMS.Licensing/LicenseTier.cs` 的 `LicenseTiers.All`，
> 兩個簽發工具皆由此展開 `cameras` 與 `features`，修改等級請改該檔（附 `LicenseTierTests` 保護）。

功能旗對照：`core` 核心、`schedule` 排程錄影、`ai` 事件 AI、`ai.l1` L1 人/車、
`ai.l2` L2 車牌/人臉、`gis` 地圖/IO、`remote` 遠程存取、`ad` 企業 AD/SSO。

> **等級顯示**：產品端由 `LicenseTiers.Match(features, cameras)` 反推等級，且旗標須
> **完整等於**某一等級的功能組合才認定。多一項或少一項即視為客製授權而不標示等級名稱，
> 避免「只有 core+ai 的 32 路授權」被標成「基本版」而誤導客戶以為上限 4 路。
> 企業版與客製版旗標相同（§19.3），由通道數區分。

> 載入授權後，UI 依 `features` **隱藏未授權功能**（非僅停用按鈕），避免誤導。

### 19.4 產品端整合點（HeliVms.Licensing）

- **驗證時機**
  1. 錄影核心（`HeliVms.Recording`）啟動：失敗 → 拒絕錄影並登入稽核（`audit_logs`，`event='license'`）
  2. 管理介面：顯示授權摘要（等級/到期/剩餘通道）與「匯入授權」精靈
  3. 遠程 API（WebApi）：合並檢查，避免遠程繞過（§18.4）
- **導入流程**：貼上授權碼 → 收集本機設備碼（UI 顯示給使用者複製）→ 會員/客服工具核發 → 驗證簽章＋綁定設備碼一致 → 生效
- **超限行為**：新增第 N+1 通道時軟性阻擋（可瀏覽設備但不可錄影），並於事件中心提示「已達授權上限」
- **到期行為**：到期前 14 天 UI 浮條提醒；到期後停止**新增**錄影，既有錄影檔仍可回放（不可勒索客戶）
- **回流時鐘防護**：本機記 `license_max_seen_dt`（設定鍵 `license.max_seen_dt`），只在**驗證成功**時推進（首次啟用與每次成功驗證），且只增不減。若 `now < 該時間 − 7 天` 判定時間被改回 → 該列 `status='time_rollback'`、停止新增錄影並提示重新校時。
  > 實作校正：原敘述的 `exp < 該時間-7 天` 條件不可達——高水位只在驗證成功時推進，故到期日恆大於高水位。且若照字面實作，任何「已到期超過 7 天」的舊授權都會被誤判成時鐘被改回而鎖死。改以直接比較現在時間與高水位，回流時鐘（含永久授權在未來時間驗證後被調回）皆可攔下，長期到期則正常顯示為到期。
- **離線優先**：驗證全在本機（無需網路）；線上啟用/綁定帳號列 P3 雲端強化
- **錄影閘門（M208）**：`LicenseService.CheckRecording(channelId, nowUtc, source)` 是唯一的「能否新增錄影」判斷，回傳 `RecordingGateResult(Allowed, Decision, MaxCameras, Reason, ChannelId)`。它走 `Evaluate()`——**唯讀**讀 `license` 快取列（該列是某次 `Apply()` 驗過簽章與機器綁定後留下的），不重驗 RSA、不寫表、不記稽核；竄改嘗試會在下次啟動的 `RefreshDefault` 被驗簽擋下。改為每次開錄都呼叫 `Apply()` 會讓排程器每 30 秒灌一次稽核。
  - 閘門插在**僅有的兩個 `SegmentRecorder` 呼叫點**：`ChannelSession.SetRecordingAsync`（人工）與 `RecordingScheduler.ReconcileAsync`（排程）。後者同時封住遠端 `POST /api/recording/schedules` 這條繞過路徑（§18.4）。
  - **超限**：以 `channelId > max_cameras` 判定，而非計算「目前有幾個在錄」。`channels.id` 是 AUTOINCREMENT 且刪除後不回收，故此判定不受已刪除頻道與 `EnsureSeedChannels()` 預建的 2 個測試頻道影響，結果只取決於授權本身。
  - **到期／回流／未匯入／已作廢**：拒絕新增錄影，既有錄影**不停止、不刪除**（不可勒索客戶）。
  - **稽核**：拒絕記 `license.recording_blocked`（targetType=`channel`），但同一「頻道＋原因＋來源」在程序執行期間只記一次——排程器每 30 秒調和一次，逐次寫入只會讓真正的授權事件被埋掉。
  - **事件中心**：超限（`Decision == Valid`，即額度用完而非授權失效）另寫一筆 `alarm_events`（`event_type='license_limit'`），使用者事後查得到；事件中心以「授權上限」中文標籤（`EventCenterWindow` 的 `TypeLabel`）與橘紅色圓標（`TypeBrush`）呈現，未列的類型原樣顯示、不會炸掉視窗。人工與排程兩條路徑共用 `LicenseLimitNotifier`（M215）：同一「頻道＋原因」在持續超限期間只寫一次——排程器每 30 秒調和一次，逐次寫入會把事件中心灌滿；頻道恢復可錄影後（`Clear`）才允許下一次通知。非超限（未匯入／到期／作廢／回流）不寫事件中心，由各閘門與 UI 浮條回饋，避免同一件事在兩處重複。
- **未匯入授權＝不錄影**：依 §19.4「錄影核心啟動：失敗 → 拒絕錄影」採 fail-closed，未匯入授權時所有頻道不可新增錄影。理由是授權即為錄影權的來源；若產品日後要提供試用期，調整點只有 `LicenseService.NotPresentMessage` 對應的分支一處。
- **功能旗標閘門（M209）**：`LicenseApplyResult.AllowsFeature(flag)` 是唯一的「某旗標能不能用」判斷——授權有效**且**旗標字面存在於 `license.features` 才為 true，採嚴格比對（少一項就是沒有；不會因為買了 L1 就連帶開通 L2，也不會因為缺 `core` 而默認放行）。`FeatureDenialMessage(flag)` 給出可直接顯示的句子，未匯入／已作廢／旗標缺失三種情況文案不同。
  - `LicenseFeatures`（Storage）集中八個旗標常數與中文顯示名；旗標字串本身以 `HeliVMS.Licensing.LicenseTiers` 為權威，Storage 這份只是補顯示名與 `IsKnown()`，讓桌面端、CLI、WebApi 三邊講同一句話。未知旗標原樣顯示、不丟例外——上游新增旗標時不會讓整個視窗炸掉。
  - **兩層防護**：隱藏只是體面。`LicenseUiGate.Apply(element, flag)` 設 `Visibility.Collapsed`，事件處理器仍以 `RequireFeature(flag)` 再擋一次，因為鍵盤、程式化點擊與 CLI `--map`／`--analytics`／`--patrol`／`--share` 之類的旗標繞得過 `Collapsed`。
  - **入口對應**：`schedule`→錄影排程與巡航排程（`PatrolButton`／`--patrol` 與 `/api/patrols` 同閘門）；`ai`→AI 疊加、事件 AI 開關與音訊感測（`AudioButton`／`--audio` 與 `/api/audio` 同閘門）；`ai.l1`→偵測設定與分析視窗；`gis`→電子地圖與 IO（兩者共用一個旗標）；`remote`→分享與遠程主控台（`OpenShareWindow`／`--share`、`ShareWindow` 建立鈕與 `/api/shares` 同閘門）；`ad`→OIDC／LDAP 企業登入（登入視窗面板、設定中心企業身份區與 `/api/auth/providers` 同閘門）。`core` 旗標沒有對應隱藏項目（隱藏「基本即時監看」等於把產品藏掉）。
  - **音訊感測算 `ai` 不算 `core`（M228）**：`AudioWindow` 走 `AudioSensorCoordinator`→`AudioTriggerEngine`，會實際寫出事件（§5.8），本質就是事件 AI，因此與遠端 `/api/audio` 收同一顆旗標。先前只擋管理員，遠端被擋而本機可繞，等於沒有合併檢查。
  - **開窗方法才是硬擋（M229）**：`Collapsed` 只擋滑鼠，`--share`／`--analytics`／`--patrol`／`--map`／`--io`／`--audio` 等命令列旗標是直接呼叫 `Open*Window()` 的，因此真正負責第二層的是**開窗方法本身**的 `RequireFeature`，不是按鈕的 handler。契約測試把它逐個釘死（`OpenShareWindow`→`remote`、`OpenAnalyticsWindow`→`ai.l1`、`OpenPatrolWindow`→`schedule`、`OpenMapWindow`／`OpenIoWindow`→`gis`、`OpenAudioWindow`→`ai`），並禁止 CLI dispatch 在 `OnLoaded` 裡直接 `new *Window(`（唯一例外是 core 的 `PlaybackWindow`）：直接 new 會整個跳過守衛，是最容易漏的一種繞過。
  - **跨視窗開門要重新確認（M229）**：別的視窗直接 `new` 受閘門視窗時，所在方法自己必須再問一次旗標——主視窗的按鈕擋不掉 `EventCenterWindow` 開 `MapWindow`（要 `gis`）、`ExportCenterWindow` 開 `ShareWindow`（要 `remote`）、`SettingsWindow` 開排程／偵測視窗（要 `schedule`／`ai.l1`）。這四條同樣列入契約，改壞會被測試擋下。
  - **程式化守衛也要進契約（M230）**：有些面板不是用 `Collapsed` 控制，而是載入時判斷旗標決定要不要填內容——`LoginWindow` 的企業 SSO 面板就是這樣：`LoadEnterpriseProviders` 先問 `EnterpriseDenial()`（擋 `ad`），未授權直接不載入、連高度都不算。這種「只剩註解在講」的守衛最容易被漏，因此契約新增 `ProgrammaticGuards` 表，一邊驗守衛方法擋對旗標、一邊驗入口方法真的呼叫了守衛。順帶修正測試的守衛掃描只認 `Allows(`／`RequireFeature(` 而漏掉 `AllowsFeature(` 的問題——`LoginWindow` 用的正是後者，先前整條不會被掃到。
  - **遠端閘門的每個前綴都要有行為測試（M231）**：桌面契約驗的是「本機不比遠端寬鬆」，但遠端本身若多一條規則卻沒人打過，仍可能是紙上規則。`LicenseApiTests.NoLicense_BlocksFlagGatedEndpoint` 補齊漏掉的 `/api/clip`、`/api/audio`（皆 `ai`），`Licensed_AllowsGrantedFeature` 補上 `/api/patrols`、`/api/audio`；並新增 `GateRules_AreAllExercisedByTheBlockedTheory`，直接從 `LicenseGateMiddleware.Rules` 與測試來源對帳，規則表新增前綴卻沒進行為測試就紅。兩個方向（移除測試列、新增中介軟體規則）都以 mutation 驗證。
  - **服務型能力要在呼叫處重新確認（M232）**：`ShareHost` 一被 `ApplySettings` 就會在 loopback 監聽，藏按鈕擋不住一個已在聽的連接埠——這正是它被稱作「service 不是 button」的原因。但「未授權時傳 `licenseAllowed: false` 讓它強制 `Stop()`」這件事先前只寫在註解裡，沒有任何測試：`MainWindow.OnLoaded` 少傳一個引數、或 `SettingsWindow.OnApplyShareClicked` 的 `Allows(remote)` 早退被拿掉，都會讓分享服務在未授權下繼續跑而不被發現。契約新增 `RuntimeEnforcementSites`：呼叫處所在的方法必須先問過 `remote`，另有一條涵蓋率檢查，任何視窗呼叫 `_shareHost.ApplySettings(` 都必須進表。兩個呼叫點都以 mutation 驗證。
  - **`ai.l2` 沒有 WPF 入口**：車牌／人臉辨識目前只在旗標與授權層生效，等有對應視窗再接 UI。
  - **ShareHost 是服務不是按鈕**：`remote` 未授權時 `ShareHost.ApplySettings(settings, licenseAllowed: false)` 會強制 `Stop()` 並回報未授權。分享主機是 loopback HTTP socket，只藏按鈕擋不住一個已經在聽的連接埠。
  - **匯入授權即時生效（單一來源）**：`SettingsWindow` 匯入金鑰只呼叫一次 `LicenseService.Apply()`（驗簽＋機器綁定＋落 `license` 表＋稽核，§19.7／§19.8），**只有結果為 `Valid`／`Expired` 時才寫 `license.lic`**；先寫檔再驗會讓作廢／時鐘回流／簽章錯的金鑰被下次 `RefreshDefault` 從檔裡讀回來，等於繞過拒絕。授權狀態列也讀同一列，少這一步會出現「設定頁寫著已授權、錄影閘門卻認為未匯入」的矛盾。
  - **AI 疊加狀態要跟著清**：未授權時不只藏 `AiToggle`，還要把 `_aiVisible` 歸 false 並取消勾選；只藏控制項會留下「沒有開關卻一直在畫 AI 方框」的幽靈行為。
- **遠端 API 合併檢查（M210）**：`LicenseGateMiddleware`（WebApi）讓遠端與本機**共用同一個** `LicenseService` 結論——同一張授權、同一套旗標規則、同一句拒絕理由，遠端沒有比較寬鬆的分支（§18.4）。這正是「合併」二字：判斷邏輯不重寫一份，只把同一個收斂點接到 API 邊界。
  - 狀態碼用 **403 Forbidden**（非 402，本系統沒有金流語意），body 帶 `feature`／`featureName`／`decision`／`maxCameras`／`features`，讓呼叫端能分辨自己缺哪一級。讀與寫端點同樣受檢——只擋讀等於留一個寫入後門。
  - 規則表由**路徑前綴 → 旗標**構成（`/api/recording/schedules`、`/api/patrols`→`schedule`；`/api/detections`、`/api/clip`、`/api/audio`→`ai`；`/api/shares`→`remote`；`/api/auth/providers`→`ad`），讀取端點也列在內：「看得到自己排了哪些排程」不該比「排得到」更寬鬆。`/api/health` 與 `/api/license` 一律放行。
  - **刻意不**對整個 `/api/*` 掛 `remote`：§19.3 的 `remote` 是「遠程存取（分享、網頁主控台）」，但同一支 WebApi 也把 `HeliVMS.Web` 當成本機網頁主控台伺服器；若整個 API 都要求 `remote`，基本版（core+ai）客戶連自己機器上的網頁主控台都開不了。要改成全面封鎖只需在規則表加一條 `/api` 前綴。
  - **`GET /api/license`** 回傳 `decision`／`maxCameras`／`allowsNewRecording`／`features`／逐旗標 `featureStatus`，且不受旗標閘門限制——前端要先問自己被擋在哪才畫得出畫面。
  - WebApi 端 `LicenseService` 支援 `HELIVMS_LICENSE_PUBLIC_KEY` 覆寫公鑰（金鑰輪替），測試即以此注入對應公鑰，不需動 `EmbeddedPublicKey`。
  - **SPA 端**：旗標閘門回 403，而 `apiRaw` 只在**網路層**失敗時才 `setConn(false)`，故 HTTP 403 不會觸發面板的 `.catch`——未裝示時使用者只會看到一片空面板。因此 `refreshLicense()` 在 boot 與 12 秒輪詢中並取狀態，於頂列 `#lic` 徽章以 `textContent` 說明未授權與缺哪幾項（授權訊息不得以 `innerHTML` 插入）。排程與巡檢兩個建立表單原本只以 `if (ok?.ok)` 判斷而靜默丟棄回應（M224），現改讀取 403 body 的 `error` 文案寫入各自的 live region `<span id="sched-msg">`／`<span id="patrol-msg">`，與備份／匯出／供應商／法務保留／告警規則等既有表單一致。
  - **受閘門保護的面板必須自己解釋空白（M227）**：徽章是全域的，讀者未必看得到；被 403 擋下的讀取若被 `.catch(() => [])` 吞成空清單，「沒授權」與「這個頻道沒資料」在畫面上完全一樣。因此讀取一律走 `gatedFetch(msgId, url)`：被擋下就回 `null` 並寫入 live region，呼叫端收到 `null` 要**清空表格並留白字數**（`textContent = ''`）而不是畫成 `（0）`；列內動作（刪除／撤銷／切換）原本一律丟棄 `apiRaw` 的回應，撤銷與切換會變成按了沒反應甚至勾選狀態與伺服器不一致，現同樣以 `feedback(msgId, resp)` 回報 `error`。供應商啟用切換在失敗時額外把 checkbox 翻回去——顯示錯誤卻留下一個伺服器沒接受的狀態，比不顯示更糟。AI 偵測面板原本完全沒有回饋位置（`#det-count`、`#det-summary` 空著就只像沒資料），補上 live region `<span id="det-msg">`。
  - **SPA 端不自行判斷旗標**：閘門留在伺服器，前端不複製一份旗標判斷——兩份真相必然漂移，而 SPA 目前的呈現是「進得去就畫、畫不出來就說明為什麼」。`#lic` 徽章說明缺哪幾項，各面板的 live region 說明自己為什麼是空的。
  - **規則表要雙向對帳（M228）**：`桌面入口不得比遠端API寬鬆` 只從桌面契約往下比閘門規則，閘門新增一條規則而桌面忘了接時不會有人發現，因此補上反向斷言：每一條規則必須在桌面有對應入口，或明確列進 `NoDesktopEntry` 並寫明為何沒有入口（目前只有 `/api/clip`——向量／文字檢索僅有 API 與 lib.js 的純函式 renderer，WPF 尚無對應視窗）。豁免清單另有一條斷言只准引用**真的存在**的規則，否則就等於開了一個永遠不會被驗的後門。兩條都經 mutation 驗證會失敗。
- **到期提醒（M211）**：`LicenseExpiry.Evaluate(expiresUtc, nowUtc, valid)` 是「14 天窗口」的唯一實作，回傳 `LicenseExpiryNotice(Stage, DaysRemaining, ExpiresUtc)` 與 `Message`。`WarnDays = 14`／`UrgentDays = 3` 兩個門檻寫成常數並由測試鎖住——寫死在 XAML 或各視窗裡就會有第二份真相。
  - **邊界用總時數而非天數判斷**：只剩 5 小時若被算成「13 天」會完全失去緊迫感，故分級看 `remaining.TotalDays`，只有顯示用的 `DaysRemaining` 才 `Math.Floor`。
  - **`valid` 要傳「有效或已到期」**：已到期仍然要提醒（續期訊息正是那時候最需要的），文案明說「新增錄影已停止；既有錄影仍可回放」；未匯入／已作廢／時鐘回流／簽章無效則不提醒——那四種是「授權無效」而非「快到期」，由設定中心與各閘門回饋即可，不該混在同一條黃色浮條裡。
  - **呈現**：主視窗頂欄下方浮條 `LicenseBanner`（預設 `Collapsed`），已到期時底色與文字轉紅；`LicenseBannerAction` 直接開設定中心——續期動作就在那頁，不該讓使用者自己猜。設定中心授權頁另有 `LicenseExpiryText`，因為使用者未必從主視窗就看得到。
  - `GET /api/license` 一併回傳 `expiresUtc` 與伺服端算好的 `expiryMessage`，SPA 直接採用，**前端不重寫一份文案**。
- **啟動重新驗證（M213）**：`LicenseService.RefreshDefault(actor, nowUtc)` 是「開機把快取列重新對簽章驗一次」的唯一入口，桌面端（`MainWindow` 啟動）與遠端服務（WebApi `Program` 啟動）都呼叫它，兩邊共用同一條路徑。`Refresh(fileToken, actor, nowUtc)` 為其可測核心：檔案內容由參數帶入，測試才不必碰使用者實際的 `%LOCALAPPDATA%\HeliVMS\license.lic`。
  - **為什麼需要**：`CheckRecording`／`AllowsFeature` 是唯讀，只信任 `license` 快取列；若沒有人重新驗簽，直接手改資料庫（把 `max_cameras` 從 4 改成 1024、或塞一段假金鑰）就能永久放大授權——稽核留了記錄，權限卻照樣放行。
  - **兩來源取較新**：同時看 `license.lic` 檔與 `license` 列（僅當兩者 token 不同），各自用 `LicenseManager.Validate` 驗章與綁定，取 `Payload.IssuedUtc` 最新的一張走 `Apply`。換發後廠商常只更新其中一個來源，取較新者才能讓換發在下次啟動生效。
  - **fail-closed**：任一來源可驗證即以其為準；**皆不可驗證**時走 `FailRefresh`——把該列 `status='invalid'`（新增狀態）並記 `license.reject`。`Evaluate()` 對 `invalid` 回 `LicenseDecision.Invalid`，錄影與旗標一併拒絕。已 `revoked` 的列不受影響（作廢是廠商意志，不能被一次檔案取代蓋掉），`invalid` 列再次啟動不重複寫稽核，重新匯入有效授權即恢復 `active`。
  - **頁尾單一來源**：主視窗頁尾改走與閘門相同的 `LicenseService.Evaluate`（`RefreshLicenseFooter()`），不再另開 `new LicenseManager().ValidateDefault()` 直接讀檔——否則會出現「頁尾說已授權、閘門卻拒絕」的矛盾。設定中心關閉後同步刷新頁尾（使用者可能剛匯入或升級授權）。
- **設定中心授權頁（M216）**：導入流程改成明確的三步（① 複製設備碼 → ② 貼上授權金鑰 → ③ 套用並驗證），並補兩項規格要求：
  - **剩餘通道**：`LicenseSeatsText` 顯示「已設定 N／上限 M」與剩餘可新增數。已設定數取自與錄影閘門同源的 `ChannelRepository`，不另寫一套「在錄數」算法——兩個數字不一致比不顯示更糟。未授權時顯示 0。
  - **複製設備碼**：設備碼是 32 碼 hex，手抄必錯；`CopyMachineButton` 一鍵複製到剪貼簿。少了它，導入流程的第一步就是最容易出錯的一步。

### 19.5 既有工具處置

| 工具 | 現況 | 處置 |
|---|---|---|
| `Tools/LicenseKeyGenUI` | RSA 金鑰對＋簽章；原 payload 欄位與產品端不符（`HELVMS-` 兩段式） | **已修正**：改為引用 `HeliVMS.Licensing`，直接呼叫 `LicenseSerializer.Sign` 與 `MachineIdProvider.GetDeviceCode()`，並納入 `HeliVMS.slnx` 由 CI 建置（2026-11-08 隨 `Tools/` 移除，`d23b80a`） |
| `Tools/HeliVMS.LicenseProducer` | CLI 簽發，引用 `HeliVMS.Licensing` | **正式簽發工具**；`--tier`（展開 §19.3 矩陣）、`--list-tiers`、`--issuer`，並驗證通道數與設備碼格式；M205 另加入 `--gen-key`（金鑰對產生）、`--passphrase-env/--passphrase-file/--prompt-passphrase`（私鑰加密靜置）、`--operator/--audit-log/--audit-verify`（簽發稽核）；M212 加入 `--batch`（CSV 批次簽發，見 §19.6.4）；工具於 2026-11-08 隨 `Tools/` 移除（`d23b80a`） |
| `Tools/LicenseKeyGen`（HMAC） | 曾經**兩端各自 hardcode 同一份 HMAC secret**，靠 `// MUST keep in sync` 註解同步；註解所指的 `HeliVMS.Services.LicenseService` 從未實作，產品端因此**沒有 HMAC 驗證路徑**，所有此工具簽出的金鑰在產品端都落到 RSA 驗證而顯示「簽章驗證失敗」 | **已復用為主要簽發工具（2026-10-05）**：位元組格式、HMAC 計算與機器碼全部改為引用 `HeliVMS.Licensing.HmacLicenseKey`／`MachineIdProvider`，簽發端與驗證端共用同一份程式碼；已納入 `HeliVMS.slnx` 由 CI 建置。舊 `Tools/_deprecated/LicenseKeyGen/` 為同一份工具的舊複本，僅保留歷史；整個 `Tools/` 於 2026-11-08 移除（`d23b80a`） |
| `Password.dat` 登入 | SHA-256 無鹽、預設密碼 `hr22619219` 明文於程式碼 | 隨工具一併停用；密碼改由 DB／環境管理 |
| `Tools/HeliVmsVerify` | 匯出只附 `.sha256`，任何人都能改完影片再重算一份一樣的雜湊；外部無法確認出處 | **M240 新增**：匯出時簽出 `.receipt.json`（RSA-2048、公鑰自帶），此 CLI 離線重算雜湊＋驗簽＋比對預期指紋（`--signer` 可重複以涵蓋 M241 換發前的歷史金鑰）；只引用 `HeliVMS.Shared`（不碰資料庫與私鑰），已納入 `HeliVMS.slnx` 與 CI（`tests/HeliVMS.ExportVerify.Tests`）；工具與該測試專案於 2026-11-08／`0268a94` 移除 |

> 當時教學與驗收一律使用 `Tools/LicenseKeyGen`（HMAC，19 字元金鑰，離線、零相依；工具已於 2026-11-08 隨 `Tools/` 移除）。
> RSA 的 `HELVMS-v2` 格式仍可驗證（`LicenseManager.Validate` 先判 HMAC 格式、非 HMAC 才走 RSA），
> 已簽發的 RSA 授權不會失效；當時新簽發一律走 HMAC。

### 19.5.1 HMAC 授權金鑰格式

8 bytes → 16 進位 16 字元 → 以 `AAAA-BBBB-CCCC-DDDD` 顯示：

| 位元組 | 內容 |
|---|---|
| `[0]` | `maxCameras`（1-255；0 無效） |
| `[1]` | `typeId`（高 4 bit，索引 `LicenseTiers.All`）｜`licenseeId`（低 4 bit） |
| `[2]` | `yearsSince2025`（0 = 永久） |
| `[3]` | `month`（1-12；`[2]`=0 時忽略） |
| `[4]` | `day`（1-31；`[2]`=0 時忽略） |
| `[5]` | `HMAC-SHA256([0..4] ‖ ASCII(devicePrefix[0..4]))[0]` |
| `[6..7]` | 機器碼前 4 個 16 進位字元 |

權威實作在 `src/HeliVMS.Licensing/HmacLicenseKey.cs`；`Tools/LicenseKeyGen` 當時透過
`ProjectReference` 呼叫同一份程式碼，因此**沒有**「簽發端與驗證端密鑰不同步」這個失效模式（該工具已於 `d23b80a` 移除）。
`HmacLicenseKeyTests.簽發結果維持不變` 以 golden vector 釘住簽發結果，讓 HMAC secret
被更動時立刻紅燈——共用程式碼的代價是改密鑰不會造成兩邊不一致，而是安靜地讓所有
已簽發金鑰同時失效。

驗證順序刻意是「機器綁定 → MAC → 內容」：未驗 MAC 的位元組不能拿來決定權限；
機器碼取不到（如 WMI 被停用時回 `"UNKNOWN"`）一律 fail-closed。

> **安全性質（刻意的取捨，勿當成意外）**
>
> 驗證端與簽發端共用對稱密鑰，而產品端必須內嵌這個密鑰才能離線驗證。取得
> `HeliVMS.Licensing.dll` 的人（反編譯即可）能取出 `HmacLicenseKey.Secret` 並自製
> 任意金鑰。相較之下 `HELVMS-v2` 的 RSA 公鑰驗證無法 forging。
>
> 選 HMAC 的理由：離線、零相依、金鑰只有 19 個字元好口頭傳遞，且現場客服只靠
> 「念金鑰」就能開通。若要回復不可偽造性，必須改回非對稱簽章，且已發出的 HMAC
> 金鑰需要一條遷移路徑（例如驗證端同時保留舊 secret 一段時間）。

### 19.6 LicenseProducer（廠商側；工具已於 2026-11-08 隨 `Tools/` 移除 `d23b80a`）

> 以下為當時已落地的功能與格式說明（M205／M212），保留作決策歷史；現行 repo 不含這些執行檔。

- 金鑰對產生（2048/3072/4096 可選）→ 產出 `public.key`（嵌入用程式碼片段）與受保護私鑰
- **批次簽發**：匯入 CSV（設備碼/等級/max/到期）一次簽發多張
- 登入與稽核：管理員操作全部留痕（誰簽了哪張）
- 密碼與金鑰安全：私鑰可選加密靜置（DPAPI/口令）；與程式碼分開存放
- 與 §19.4 對應：產生公鑰張貼於產品版的 `EmbeddedPublicKey`

> **實作狀態**：金鑰對產生、批次簽發（含 CSV 輸入）、稽核、私鑰加密靜置**已全數落地**
> （M205／M212）。實作如下。

#### 19.6.1 金鑰對產生（`--gen-key`）

```
dotnet run -c Release -- --gen-key .secrets\prod --key-size 3072 \
    --protection passphrase --prompt-passphrase
```

- 產出 `private.pem`（依保護模式）、`public.key`（SPKI PEM）、
  `EmbeddedPublicKey.cs.txt`（可直接貼入 `src/HeliVMS.Licensing/Crypto/EmbeddedPublicKey.cs` 的
  `Value` 之 C# 片段）。
- `--key-size` 僅接受 2048／3072／4096；正式出貨建議 3072 以上，2048 僅供相容既有金鑰與教學。
- `private.pem` **已存在即中止**，不覆寫——避免誤蓋唯一簽發金鑰。

#### 19.6.2 私鑰加密靜置（`PrivateKeyVault`）

自描述二進位容器（base64 包裹）：

```
magic "HELVMSKEY"(9B) │ mode(1B) │ iterations(4B,BE) │ salt(16B) │ nonce(12B) │ 密文(含 GCM tag 16B)
```

| 模式 | `--protection` | 演算法 | 適用 |
|------|---------------|--------|------|
| 明文 | `plain` | PKCS#8 PEM | 僅限隔離簽發機；相容既有流程 |
| 口令 | `passphrase` | PBKDF2-HMAC-SHA256（≥50,000，預設 210,000）→ AES-256-GCM，AAD＝`HELVMSKEY` | 可攜、可離線 |
| DPAPI | `dpapi` | `ProtectedData` CurrentUser ＋ 專屬 entropy | 同一 Windows 帳號免口令 |

- 載入時自動判別容器／明文，無需額外旗標；**口令錯誤與檔案損毀都會被 GCM tag 驗證擋下**，
  錯誤訊息與退出碼（4）明確區分於其他失敗。
- 口令來源三擇一：`--passphrase-env <變數名>`／`--passphrase-file <檔>`／
  `--prompt-passphrase`（遮罩輸入）。**不提供 `--passphrase <明文>`** 以免口令留在
  shell 歷史或行程指令列。

#### 19.6.3 簽發稽核（`IssuanceAuditTrail`）

- 每次簽發（`license.issue`）與每次產生金鑰（`keypair.generate`）都寫入 append-only
  JSON Lines 稽核軌跡，預設與私鑰同目錄 `issuance-audit.jsonl`（`--audit-log` 可覆寫）。
- 每列記錄：時間、操作者、授權 ID、等級、通道數、功能旗標、綁定設備碼、到期、發行者、
  **授權碼的 SHA-256**（不落明文授權碼）、公鑰指紋（金鑰輪替可追）。
- **不可竄改**：每列以「簽發私鑰」對該列正規化文字簽章（RSA-2048／SHA-256／PKCS#1），
  並以 `prev`＝前一列全文之 SHA-256 串成雜湊鏈。竄改者沒有私鑰即無法重簽，
  刪除或重排任一列都會使序號或鏈斷裂。
- **fail-closed**：稽核寫入失敗即中止，**不輸出授權碼**（避免留下無紀錄的授權）。
- 操作者識別：`--operator` > `HELIVMS_ISSUANCE_OPERATOR` > `{機器}\{帳戶}`。
  真實簽發者登入／雲端帳號列 §19.4 離線優先之外的 P3 強化。
- `--audit-verify <稽核檔> (--public <公鑰PEM> | --private <私鑰路徑>)` 逐列驗簽並檢查鏈條；
  有問題時退出碼 5。
- **操作限制**：刪除「最後一列」在無外部錨點下無法察覺。實務上應定期將稽核檔隨簽發作業
  封存／匯出至線下（此時可保存當時的 `seq` 與最後一列雜湊作為錨點）。

#### 19.6.4 批次簽發（`--batch`，`BatchLicenseCsv`）

```
dotnet run -c Release -- --private .secrets\prod\private.pem \
    --batch orders.csv --out-dir .secrets\2026Q1 --operator <操作者>
```

CSV 欄位（`machine` 必要；`tier` 與 `cameras` 至少給一個）：

| 欄位 | 說明 |
|---|---|
| `machine` | 32 碼設備碼（§19.1）；填 `*` 表示明確不綁定，**留空視為錯誤** |
| `tier` | 等級名稱（`--list-tiers` 可列） |
| `cameras` | 通道數 1～1024；不填沿用等級建議值 |
| `features` | 功能旗標，逗號／分號／空白分隔；不填沿用等級 |
| `expires` | `yyyy-MM-dd` 或 ISO 8601（UTC）；留空為永久 |
| `id` | 授權 ID；不填自動產生 |
| `issuer` | 發行者；不填採預設 |
| `customer` / `note` | 僅記錄與輸出檔名，**不進授權碼** |

- **整份檔案全有或全無**：任一列有問題就一張都不簽，且一次列出**所有**問題的行號與欄名。
  批次常是數百列，若逐列簽到壞列才停，廠商手上會是半套已發出去的授權，稽核軌跡也難以對帳。
- **解析與簽章分開**：`BatchLicenseCsv` 完全不碰金鑰，輸出 `BatchCsvParseResult`，
  故可在測試裡窮舉畸形輸入；`Program.RunBatch` 才負責開私鑰、逐列簽章與寫檔。
- **拒絕的輸入**（皆為「默默簽錯比不簽更貴」）：
  - `machine` 留空或非 32 碼十六進位——留空會發出一張任何機器都能用的卡；
  - 未知欄名（如 `camaers`）——被默默忽略的話就會照等級預設值簽 4 路出去，且**沒有任何錯誤訊息**；
  - 欄數多於表頭——多出的內容會被忽略，資料會錯位到別的欄位去簽；
  - 到期日已過——簽出去的卡一裝就失效，多半是年份打錯；
  - 設備碼或授權 ID 在同一檔內重複——同一台機器掛兩張只會讓使用者搞不清楚哪張有效。
  - 日期以 `TryParseExact` 為主：`DateTime.TryParse` 的寬鬆剖析會把 `2027-13-45` 當成
    合法（擲回當月最後一天），簽出去就是一張立刻到期的卡。
- **容錯**：Excel 匯出的 BOM、CRLF、空行，以及單欄位 `#` 開頭的註解列皆略過。
  BOM 要在判斷註解**之前**剝除——`\uFEFF` 不是空白字元，`TrimStart()` 不會處理它，
  否則第一行註解會被當成表頭，整份檔案解析錯位。
- **輸出**：每列寫一張 `<customer>.lic`（檔名先過濾路徑分隔符與控制字元，沒有可用字樣則
  退回 `license-{行號}`）；稽核仍逐列寫入，與單張簽發同一條路徑，故 `--audit-verify` 照樣驗得。
- 中途個別列失敗會續簽其餘列，最後以非零碼（3）回報，避免廠商誤以為整批都完成。

### 19.7 資料表（追加至 §4）

`license` 表於 schema **v43** 建立（`SqliteStore.CreateLicenseTableV43`）：

```sql
license(id INTEGER PK,
        key_text TEXT NOT NULL,            -- 完整授權碼
        device_code TEXT NOT NULL,         -- 綁定設備碼（存大寫 32 碼）
        license_id TEXT,                   -- payload.Id，續發對帳用
        tier TEXT,                         -- 顯示用等級名（null = 客製授權）
        max_cameras INT NOT NULL,          -- 通道上限，一律取 payload.Cameras
        features TEXT NOT NULL,            -- 逗號分隔功能旗標，功能判定以此為準
        issuer TEXT,                       -- 簽發者
        expired_at TEXT,                   -- NULL = 永久授權
        first_seen TEXT NOT NULL,          -- 首次啟用，換發不覆寫
        last_verified TEXT,                -- 最近一次驗證通過
        status TEXT NOT NULL,              -- active / expired / time_rollback / revoked / invalid
        created_by TEXT, UNIQUE(device_code));
CREATE INDEX idx_license_status   ON license(status);
CREATE INDEX idx_license_verified ON license(last_verified DESC);
```

`status` 的五個值與 `LicenseStatuses` 常數一一對應；`invalid` 是 M213 起新增的（M213：啟動重新驗證無法驗證任何一筆時的 fail-closed 標記，連同 `time_rollback` 都要重新匯入合法授權才會恢復——見 §19.4）。索引名以 `SqliteStore.CreateLicenseTableV43` 為準。

存取一律經 `LicenseRepository`（upsert by `device_code`）：換發覆寫快取欄並保留 `first_seen`。稽核（`AuditCategories.License = 'license'`）只記真正的變更——`license.activate`（首次）、`license.upgrade`（金鑰更換）、`license.update`（等級／通道／到期變更）、`license.expire`、`license.status`、`license.revoke`，另有資安事件 `license.reject`、`license.mismatch`。**重新驗證本身不寫稽核**（每次啟動都會發生，會淹沒上述事件）；驗證時點由 `last_verified` 表達。

### 19.8 驗收標準

- [x] 產生授權 → 於另一台機導入，綁定不相相符時明確拒絕並提示查詢正確設備碼（M205～M207：簽章驗證＋`device_code` 比對，錯誤訊息帶查詢指引）
- [x] 未授權之等級功能於 UI 隱藏；超限通道無法啟動錄影（M208：人工＋排程兩個 `SegmentRecorder` 呼叫點都過 `CheckRecording`；M209：`LicenseFeatures` 八旗標＋`LicenseUiGate` 隱藏＋`RequireFeature` 二次把關）
- [x] 改回系統時鐘 → 7 天內偵測並停用，提示校時（M207：`LicenseService.Apply`＋`license.max_seen_dt` 高水位，測試覆蓋 7 天內不誤判、超出即停用、永久授權跳轉後調回亦攔下）
- [x] 授權啟用/到期/改版事件完整寫入稽核日誌（M206：`license.activate`／`upgrade`／`update`／`expire`／`status`／`revoke`，資安事件另有 `reject`／`mismatch`）
- [x] 手改快取列放大授權（通道數／旗標／假金鑰）於下次啟動被重新驗簽擋下並停用（M213：桌面端與 WebApi 啟動皆呼叫 `RefreshDefault`，兩來源取較新、皆不可驗證則標 `invalid`＋`license.reject`，fail-closed）
- [x] 受閘門保護的入口必須自己解釋「為什麼不能用」（M226：桌面端 48 個契約測試鎖住 XAML 可見性＝handler 守衛；M227：SPA 讀取回 `null` 而非空清單，動作端與勾選狀態不留假象）
- [x] 遠端與桌面的旗標規則要雙向對帳（M228：`音訊感測` 改依 `ai` 閘門與 `/api/audio` 對齊；規則表新增前綴時必須有桌面入口或明確豁免，豁免不得引用不存在的規則）
- [x] 繞得過 `Collapsed` 的開窗路徑要各自把旗標擋住（M229：CLI `--share`／`--analytics`／`--patrol`／`--map`／`--io`／`--audio` 走 `Open*Window` 並逐個鎖旗標；CLI dispatch 不得直接 `new` 受閘門視窗；跨視窗開門要重新確認旗標）
- [x] 不靠 `Collapsed` 的程式化守衛也要有契約（M230：`LoginWindow` 企業 SSO 面板由 `EnterpriseDenial()` 擋 `ad`、`LoadEnterpriseProviders` 必須呼叫它；守衛掃描補上 `AllowsFeature(`）
- [x] 遠端閘門的每個前綴都要有行為測試（M231：`NoLicense` 補 `/api/clip`、`/api/audio`，`Licensed` 補 `/api/patrols`、`/api/audio`；`GateRules_AreAllExercisedByTheBlockedTheory` 從 `Rules` 對帳測試來源，加規則沒加測試即紅）
- [x] 服務型能力的呼叫處要重新確認旗標（M232：`_shareHost.ApplySettings` 兩處都必須問 `remote`，涵蓋率檢查任何視窗呼叫都要進 `RuntimeEnforcementSites`）

---

## 20. 系統架構總覽圖

> 圖形化總覽：進程部署、資料流、模組依賴。各細節見對應章節。

### 20.1 進程與部署拓樸（2026-12-24 更新現役專案）

```
                        ┌──────────────────────────────────────────────┐
                        │          用戶端層                              │
                        │  HeliVMS.App (WPF 桌面)                       │
                        │   ├ 監看工作台*  ├ 回放工作台*  ├ 管理控制台   │
                        │  HeliVMS.Web (SPA) ／ 行動 App (P0)           │
                        └───────┬──────────────────┬───────────────────┘
                                │ 同進程服務 ／ SQLite 租約 │ TLS: REST+WS+WebRTC/HLS
                                │ (本機)                    │ (遠程, 經反向代理)
┌───────────────────────────────▼──────────────────┬────────▼────────────────────┐
│     桌面／服務端核心 (HeliVMS.*)                   │      遠程服務層             │
│  Devices   Media    Recording   Alarms   Licensing│  HeliVMS.WebApi: REST + JWT  │
│  ONVIF/RTSP FFmpeg  排程/保留   事件+AI   驗證     │  + WS 推送 + WebRTC/轉封裝    │
│  IO§16    H/W解碼   fMP4區段    Scheduler   Qctek │   (亦內嵌於桌面版宿主)        │
└───┬──────┬───────┬──────────┬───┬───────┬─────┬──┴────────────┬─────────────┬──┘
    │      │       │          │   │       │     │               │             │
    │RTSP/ONVIF│   │ fMP4    │SQLite│ 通知外送│ 回放解碼 (ffmpeg)│ 事件/快照     │ Webhook/
    │+品牌SDK │   │ 區段檔   │index│(SMTP/ │                 │             │ SNMP/SMTP
    ▼        │   ▼         │ .db  │  Webhook│                 ▼             │
┌──────────┐ │ ┌─────────┐ │      │  SNMP)  │        ┌───────────────────┐    │
│ IP 攝影機 │ │ │recordings│ │ ┌────┴──┐ MQTT │        │ PlaybackSession / │    │
│ ×32 (雙流)│ │ │+snapshots│ │ │ 稽核/ │ (P3) │        │ RtspClient ffmpeg │    │
└──────────┘ │ └─────────┘ │ │ license│      │        │ 解碼行程           │    │
             │ 裝置SD卡(Edge)│ └───────┘      │        └───────────────────┘    │
             └──────────────┘                 │                         ┌─────┴──┐
                                              │                         │ 第三方系統│
                                              │                         └────────┘
```

> `HeliVMS.Agent`（Windows 服務）與桌面版共用同一份核心專案，以 `recording_leases`
> 仲裁錄影擁有權；已無獨立的命名管道解碼子進程（原 `Tools/HeliVms.Decoder` 於 `d23b80a` 移除）。

### 20.2 核心資料流（錄影 / 監看 / 事件）

```
錄影：Camera RTSP ─► Media.Pull ─┬─► Muxer(-c copy) ─► fragments\seg-*.mp4 ─► 落盤(fsync)
                                 └─► Media.Parse ─► 關鍵幀/區段中繼 ─► SQLite index.db

監看：Camera RTSP ─► Pull ─► 解碼(NVDEC/QSV) ─► YUV ─► 抽幀佇列 ─► 共享記憶體 ─► WPF 格面渲染
        └ 16ms/幀擇一、鎖送「錄影優先」硬性規則（§3）

回放：UI(時間T) ─► Storage 查關鍵幀索引 ─► ≤T 最近 I 幀 ─► PlaybackSession（ffmpeg 行程，-ss）
      ─► 影格 ─► 主進程渲染（0.5×~16× 倍速、逐幀）

事件：L0/L1 偵測 ─► 事件引擎(Session) ──► alarm_events + 快照 + 時間軸標記
      IO(DI) ─► 同事件引擎 ──► 綁定鏡頭 Smart 錄影 / 動作鏈（DO/通知）
      通知 ─► INotifier ─► Webhook(JSON)/SMTP/SNMP
```

### 20.3 模組依賴

```
HeliVMS.App ─► ViewModels/Views ─► Services（本機服務／內嵌 Web 宿主）
   │
   ├─► HeliVMS.Licensing ◄=== 內嵌公鑰 → 驗證授權碼
   ├─► HeliVMS.Core ────────────────► HeliVMS.Storage ─► SQLite
   ├─► HeliVMS.Devices (ONVIF/Imaging/RTSP)
   ├─► HeliVMS.Media (ffmpeg 行程)
   ├─► HeliVMS.Recording（排程／索引／保留／通知）
   ├─► HeliVMS.Rtc (WHEP)
   ├─► HeliVMS.Qctek (QCC 相容層)
   └─► HeliVMS.Shared (Serilog/聚合)
HeliVMS.Agent ─► Recording + Devices + Storage + Licensing（背景錄影／維護）
HeliVMS.Alarms ─► Devices + Storage（IO／規則／門禁輪詢；2026-12-26 新增對 Devices 的參考）
HeliVMS.WebApi ─► Storage + Devices + Recording + Qctek + Rtc
```

### 20.4 資料/事件流總結（對應章節速查）

| 流向 | 路徑 | 章節 |
|---|---|---|
| 拉流→錄影 | Media.Pull → Muxer → recordings\ | §3.2 |
| 監看低延遲 | 解碼→抽幀→共享記憶體→格面 | §3.3, §17 |
| 時間軸回放 | Storage 索引 → PlaybackSession(ffmpeg) → 渲染 | §3.4, §8.5 |
| 事件/警報 | L0/L1/IO → 引擎 → 資料庫+通知 | §5, §16, §18.5 |
| 門禁 | Pongee 控制器 → `PongeeDoorMonitor` → `door_events`；遠端開門 `POST /api/access/doors/{id}/open` | §16.2.1, §81–§150 |
| 遠程存取 | WebApi → WebRTC/HLS | §18.4 |
| 授權 | 授權碼（原 LicenseProducer 工具已於 `d23b80a` 移除）→ Licensing | §19 |
| 設備離線 | 網路監控 → 事件 → 地圖紅點+通知 | §16.1, §18.8 |

---

## 21. 總檢討：欠缺與可避免之錯誤

> 對整份藍圖的事後檢討（post-mortem），聚焦**「會實際踩到的坑」**，不以功能多寡為焦點。

### 21.1 工程流程治理缺口（M238 核對實作後更新；2026-12-28 §257 文件一致性巡檢後更新測試計數）

| 缺口 | 現況 | 立即動作 |
|---|---|---|
| 版本控管 | **已補**：repo 已是 git，M1–M238 逐里程碑 commit＋push，`.gitignore` 排除 `bin/` `obj/` `*.log` | 已閉合 |
| CI | **已補**：`.github/workflows/ci.yml`，每次 push 跑 build + 全專案測試（逐專案執行避免 Media/Storage 平行 flaky） | 已閉合 |
| 自動化測試 | **已補**：**.NET 測試方法 7,950 ＋ vitest 788 條**（11 個 .NET 測試專案；§453 全量回歸 7,912（Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084）＋ vitest 115 檔 783 全過（首次全量僅 `RecordingCapacityApiTests` 已知偶發一條，重跑全綠）；§265 全量回歸 7,146／46 檔 586 全過，§266 後 7,164／47 檔 589，§267 後 7,182／48 檔 592〔§271 校正：原記 7,178 少計 App +4〕，§268 後 7,196／49 檔 594，§269 後 7,209／50 檔 596，§270 後 7,225／51 檔 598，§272 後 7,234／52 檔 600，§273 後 7,245／53 檔 602，§274 後 7,258／54 檔 604，§275 後 7,266／55 檔 606，§276 後 7,280／56 檔 608〔§279 校正：原記 7,277 少計 App +3〕，§277 後 7,292／57 檔 610，§278 後 7,306／58 檔 612，§280 後 7,324／60 檔 616，§281 後 7,337／61 檔 618，§282 後 7,351／62 檔 620，§283 後 7,356／63 檔 622，§284 後 7,363／64 檔 624，§286 後 7,373／65 檔 626，§287 後 Storage +2、Alarms +2、Api +1、App +1、vitest +1 → 7,379／65 檔 627，§288 後 Storage +1、Alarms +15、App +2、vitest +1 檔 +2 → 7,397／66 檔 629，§289 後 App +3、vitest +1 檔 +3 → 7,400／67 檔 632，§290 後 App +2、vitest +1 檔 +2 → 7,402／68 檔 634；§290 全量回歸（`test-each.py` 同輪收覆蓋率）11 專案全過、0 紅：Alarms 654／Api 573／App 1,286／Devices 487／Licensing 82／Media 208／Qctek 513／Recording 606／Rtc 173／Shared 794／Storage 2,026，合計 **7,402**，§291 後 Recording +5 → 7,407（vitest 68 檔 634 不變；§291 只重跑受影響專案：Recording 611 全綠、App 1,286 全綠、Storage `ExportServiceTests` 7/7、WebApi 建置 0 警告 0 錯誤）；§291 `ExportService.cs` 行 158/167（94.6%）／分支 58/70（82.9%）（§290 為 34.7%／40.0%）；§292 後 Recording +15 → 7,422（乾淨 clone 7,417；Recording 626、Storage 2,026、Api 573 重跑不變〔Api 一次既有偶發 `RecordingCapacityApiTests`，單跑 2/2 綠〕、App 1,286 全綠、WebApi 建置 0 警告 0 錯誤；vitest 68 檔 634 不變）；§292 11 專案合併覆蓋率 **94.8% 行／85.5% 分支**（60,590/63,904、19,778/23,144；§290 為 94.5%／85.2%），Recording 90.8%／86.1%（§290 85.9%／82.8%）；§292 `MediaIntegrityChecker.cs` 行 89/92（96.7%）／分支 38/40（95.0%）（§290 為 46.5%／55.0%）、`HourlySegmentMerger.cs` 行 294/302（97.4%）／分支 116/129（89.9%）（§290 為 75.7%／75.6%）；§293 後 Media +10 → 7,432（乾淨 clone 7,427；Media 218、Recording 626、Storage 2,026〔一次既有偶發 `MqttClientTests`，單跑 39/39 綠、重跑 Storage 2,026 全綠〕、Api 573、App 1,286 全綠、WebApi 建置 0 警告 0 錯誤；vitest 68 檔 634 不變）；§293 11 專案合併覆蓋率 **94.8% 行／85.5% 分支**（60,624/63,917、19,791/23,142；§292 為 94.8%／85.5%，60,590/63,904、19,778/23,144），Media 91.5%／86.6%（§292 89.5%／83.7%）；§293 `MediaDurationProbe.cs` 行 50/51（98.0%）／分支 27/28（96.4%）（§290 為 80.8%／80.0%）、`FrameTimestamps.cs` 行 50/54（92.6%）／分支 24/26（92.3%）（§290 為 80.0%／67.9%）、`SnapshotGrabber.cs` 行 52/52（100%）／分支 20/20（100%）（§290 為 80.8%／77.3%）；§294 後 Recording +8 → 7,440（乾淨 clone 7,435；Recording 634、App 1,286 全綠、WebApi 建置 0 警告 0 錯誤；Storage／Api／Media 未動；vitest 68 檔 634 不變）；§294 11 專案合併覆蓋率 **94.9% 行／85.5% 分支**（60,636/63,916、19,795/23,140；§293 為 94.8%／85.5%，60,624/63,917、19,791/23,142），Recording 91.2%／86.4%（§293 90.9%／86.1%）；§294 `KeyframeProbe.cs` 行 73/73（100%）／分支 44/44（100%）（§293 為 82.4%／82.6%）、`TemporarySegmentRecovery.cs` 行 86/98（87.8%）／分支 36/36（100%）（§293 為 81.6%／97.2%）；§295 後 Api +8、Devices +4 → 7,452（乾淨 clone 7,447；Api 581、Devices 491、Recording 634、Storage 2,026、App 1,286、Media 218、Alarms 654、Licensing 82、Qctek 513、Rtc 173、Shared 794 全綠；無程式變更；vitest 68 檔 634 不變）；§295 11 專案合併覆蓋率 **95.0% 行／85.7% 分支**（60,709/63,916、19,830/23,140；§294 為 94.9%／85.5%，60,636/63,916、19,795/23,140），WebApi 94.8%／81.8%（§294 94.3%／81.1%）、Devices 90.5%／84.7%（§294 89.7%／83.9%）；§295 `ApiEndpoints.cs` 行 5,777/5,978（96.6%）／分支 1,310/1,629（80.4%）（§294 為 95.9%／79.4%）、`OnvifDeviceService.cs` 行 900/974（92.4%）／分支 417/516（80.8%）（§294 為 89.7%／77.7%），vitest 68 檔 634 全過（注意：Api 573 含本機未追蹤的 `QctekBackupSystemApiTests.cs` 5 條，乾淨 clone 為 568／合計 7,397，見規格 §285.4）；§320 QctekLiveSession LiveRunSync 剩餘路徑補測（測試 +3：開流中切換碼流先預備新來源、首幀到達後升級並停掉舊碼流；預備來源只有音訊時送 type=2 預備音訊並在狀態幀帶 pending 診斷；音訊來源 Read 丟例外時只中斷本輪抽取、tick 續跑）→ 11 專案全綠（Alarms 654／Api 595／App 1,305／Devices 499／Licensing 82／Media 218／Qctek 531／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,517、乾淨 clone 7,512；vitest 84 檔 686 不變）；**§320 11 專案合併覆蓋率 95.5% 行／86.7% 分支**（61,087/63,970、20,068/23,158），Qctek 3,376/3,589（94.1%）／1,983/2,241（88.5%）、`QctekLiveSession.cs` 610/693（LiveRunSync 未覆蓋 185→88 行）；§321 QctekLiveSession 逾時／逾寬回收／重試與溢位補測（加入測試用時序參數 `QctekLiveTuning`：`QctekLiveSession.RunSync(connection, context, tuning)` internal 多載、`NemoSessionLoop.RunSync(..., liveTuning)` internal 多載、`NemoServer.LiveTuning` internal 屬性，正式路徑預設值不變；測試 +10：首個 keepalive 寬限逾時、已同步後 keepalive 逾時、位圖離開逾寬限 tick 收掉來源、位圖解析時逾寬限直接收掉、來源建立失敗寫日誌並重試不重複開執行緒、開啟期間頻道被收掉時直接釋放來源、切換碼流中途切回停止預備來源、預備首幀升級搬移剩餘佇列、累積超上限記溢位與關鍵影格丟棄、預備來源建立失敗於下次位圖更新重試）→ 11 專案全綠（Alarms 654／Api 595／App 1,305／Devices 499／Licensing 82／Media 218／Qctek 541／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,527、乾淨 clone 7,522；vitest 84 檔 686 不變）；**§321 11 專案合併覆蓋率 95.5% 行／86.8% 分支**（61,134/63,984、20,111/23,168），Qctek 3,427/3,603（95.1%）／2,027/2,251（90.0%）、`QctekLiveSession.cs` 659/705（`LiveRunSync` 未覆蓋 88→51 行）；§322 QctekLiveSession 來源例外、預備失敗與停止細節補測（只加測試與假物件 `ThrowingOutputSource`／`ThrowingReadStream`／`GatedPayloadStream`／`GatedLiveSource`、`EndlessPayloadSource` 加 `throwOnDispose`；測試 +9：預備來源建立丟例外寫日誌、切回主碼流時過期預備開啟落地被丟掉（含 `TryBeginPendingOpen` 回 false 與代號失效丟棄）、預備佇列溢位與關鍵影格丟棄日誌、頻道離開位圖時預備來源連同 `DiagnosticDetail` 一併停止、影像來源 Read 丟 `IOException`／`OperationCanceledException` 只記來源結束、來源 `DisposeAsync` 丟例外不影響通道關閉、開流期間連線收掉時落地來源直接釋放、預備首幀到達時舊碼流已結束也能升級）→ 11 專案全綠（Alarms 654／Api 595／App 1,305／Devices 499／Licensing 82／Media 218／Qctek 550／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,536、乾淨 clone 7,531；vitest 84 檔 686 不變）；**§322 11 專案合併覆蓋率 95.6% 行／86.9% 分支**（61,158/63,984、20,130/23,168），Qctek 3,447/3,603（95.7%）／2,044/2,251（90.8%）、`QctekLiveSession.cs` 679/705（`LiveRunSync` 未覆蓋 51→26 行，剩餘為競速／不可達分支：`bits` 恆 1024 的位圖外迴圈 705-717、非 keepalive 頭不完整 289、同一輪重複切換 732、對端關閉與 Read 回 0 競速 264-265、`SetSource`／`SetPendingSource` 落地後被收掉的競速 819-825／920-926、初始音訊幀 Write 失敗 854-857、`PromotePending` 取不到來源 1039）；§323 QctekLiveSession 死碼清理與桌面匯出錯誤路徑契約（1) 清掉兩段不可達程式：`ApplyBitmap` 的位圖外頻道迴圈（`TryParseKeepAlive` 固定給 1024 bits、`_channels` 上限 1024，迴圈永不執行）與 `Resync` 後 `discarded == 0` 的 `break`（`HasComplete` 時 `Resync` 必丟 >0）；`QctekLiveSession.cs` 可覆蓋行 705→693，`LiveRunSync` 未覆蓋 26→15 行（皆為競速分支：264-265、709、796-802、831-834、897-903、1016）；2) 新增 `tests/HeliVMS.App.Tests/AuditReportExportErrorContractTests.cs` 9 條原始碼契約測試：稽核查詢失敗／範圍顛倒寫狀態列、匯出範圍顛倒與無資料不寫檔、匯出失敗寫例外訊息、匯出不受畫面筆數上限限制、報表匯出失敗寫狀態列、報表匯出建目錄與 UTF-8 BOM、報表寄送 SMTP 未啟用只更新狀態列、寄送失敗與例外寫狀態列、錯誤狀態鍵三語齊備）→ 11 專案全綠（Alarms 654／Api 595／App 1,314／Devices 499／Licensing 82／Media 218／Qctek 550／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,545、乾淨 clone 7,540；vitest 84 檔 686 不變）；**§323 11 專案合併覆蓋率 95.6% 行／86.9% 分支**（61,152/63,972、20,125/23,148），Qctek 3,446/3,591（96.0%）／2,041/2,231（91.5%）、`QctekLiveSession.cs` 678/693；§324 Qctek 消費執行緒收尾韌性與 Rtc 即時狀態補測（1) 追查 §323 一次 Qctek.Tests 測試行程中止：根因是 `OpenChannelSourceCore`／`OpenPendingChannelSourceCore` 先公開 `CancellationTokenSource` 再啟動執行緒，`StopChannel` 在 `Start` 前就 `Dispose` CTS，reader 執行緒起步時讀 `cts.Token` 丟 `ObjectDisposedException`（未處理 → 行程中止）；改為先取 token 再公開 CTS，`StopReader` 對未啟動執行緒容忍 `ThreadStateException`；`ReadSourceSync` 的 finally 加外層守衛（例外記「消費執行緒收尾失敗」）、`DiagnosticDetail` 讀取守衛（記「來源診斷讀取失敗」）、來源釋放移到內層 finally 確保一定執行；測試 +3（來源診斷讀取丟例外、收尾日誌丟例外、來源收尾丟例外時通道仍送狀態幀）；2) `LiveStreamServiceTests` +5：`Status` 未啟用通道回傳停止與零計數、已啟用通道回報 runtime 統計、`Sessions`／`Options` 屬性、轉送與音訊轉送個別觀看者連線已死（`InvalidOperationException`／`ObjectDisposedException`）不影響其他觀看者）→ 11 專案全綠（Alarms 654／Api 595／App 1,314／Devices 499／Licensing 82／Media 218／Qctek 553／Recording 634／Rtc 178／Shared 794／Storage 2,032，.NET 7,553、乾淨 clone 7,548；vitest 84 檔 686 不變）；**§324 11 專案合併覆蓋率 95.6% 行／87.0% 分支**（61,192/63,992、20,135/23,154），Qctek 3,462/3,611（95.9%）／2,045/2,237（91.4%）、`QctekLiveSession.cs` 694/713（`LiveRunSync` 未覆蓋 19 行，餘為競速／防禦性 catch）、Rtc 983/1,058（92.9%）／410/486（84.4%）（§323 為 90.9%／83.1%）；§325 Media 抽樣／RtspClient 錯誤路徑與 Rtc WhepPeer／ChannelRuntime 補測（只加測試，不需硬體、以 cmd stub／反射注入：`FrameSampleExtractorErrorTests` +4：無輸出抽單幀明確失敗、逾時砍行程樹並丟 TimeoutException、殘缺尾幀丟棄、行程失敗且 stderr 卡住時診斷最多等 2 秒；`RtspClientErrorPathTests` +8：來源尺寸回報探測結果、重複 StartAsync 不重開迴圈、RestartAsync 重開迴圈、狀態日誌寫檔與寫入失敗吞例外、StateChanged 訂閱者丟例外不影響拉流、重複 DisposeAsync 不擲例外、進度行 N/A 與 0 不算落後；`WhepPeerErrorPathTests` +4：offer 過大、不合法 SDP、只提供 VP8 判不相容、關閉／釋放可重複呼叫且清理例外不外洩；`ChannelRuntimeFaultTests` +5：publisher 故障回報 LastError／結束碼／未知三態、既有 publisher 已停止時再次開流先拆除再重建、音訊封包送進音訊回呼）→ 11 專案全綠（Alarms 654／Api 595／App 1,314／Devices 499／Licensing 82／Media 230／Qctek 553／Recording 634／Rtc 187／Shared 794／Storage 2,032，.NET 7,574、乾淨 clone 7,569；vitest 84 檔 686 不變）；**§325 11 專案合併覆蓋率 95.7% 行／87.1% 分支**（61,227/63,992、20,174/23,154），Media 1,020/1,090（93.6%）／418/464（90.1%）（§324 91.7%／87.1%）、Rtc 999/1,058（94.4%）／435/486（89.5%）（§324 92.9%／84.4%）、`RtspClient.cs` 412/438；§326 Recording 收尾補救邊界與 Alarms 事件詳情在地化補測（只加測試：`SegmentRecorderEdgeTests` +5：補救收尾遇到空檔回 false、檔案時間早於起點夾回起點並走預設探測、檔案被鎖住回 false、硬砍後暫存檔空檔或探測例外不收、尚未開錄時收檔回 false 且 `LastExitCode` 可讀寫；`ContinuousSegmentRecorderTests` +1：開始後 `IsRecording` 為 true、停止後為 false；`EventDetailTextMoreTests` +8：離線事件與離線時長、設定備份失敗與訪客預約逾時、訪客卡四種狀態（Theory 4 條）、反脅迫／異常偵測／樓層權限不足、狗／貓類別與音訊持續／靜音、鏡頭異常全白／遮蔽）→ 11 專案全綠（Alarms 662／Api 595／App 1,314／Devices 499／Licensing 82／Media 230／Qctek 553／Recording 640／Rtc 187／Shared 794／Storage 2,032，.NET 7,588、乾淨 clone 7,583；vitest 84 檔 686 不變）；**§326 11 專案合併覆蓋率 95.8% 行／87.3% 分支**（61,287/63,992、20,210/23,154），Alarms 5,351/5,769（92.8%）／2,436/2,830（86.1%）（§325 92.0%／85.2%）、Recording 3,927/4,294（91.5%）／1,733/1,996（86.8%）（§325 91.2%／86.5%）、`SegmentRecorder.cs` 410/458、`ContinuousSegmentRecorder.cs` 363/416；§327 Recording 封包時刻邊界與 Alarms 監看／執行器／條件組裝補測（只加測試：`SegmentPacketTimesEdgeTests` +3：不合法路徑回空、ffprobe 逾時砍行程回空、快取超上限清空重探；`AccessTimeSyncMonitorEdgeTests` +3：Start／Stop／Dispose 重複呼叫、計時器例外寫日誌、記錄對時與偏差事件寫入失敗各記日誌且稽核仍寫；`IoRuleExecutorEdgeTests` +7：未設定整合各動作只記日誌、無頻道警報／路由不寫事件、SOP 不存在、SOP 巢狀超深度上限、SOP 的 ToggleDo 後備切換與注入狀態、`Configure` 後通知／路由／確認／宿主動作生效；`RuleExpressionBuilderEdgeTests` +7：空條件與缺事件類型回 null、單事件可滿足性邊界、動作 JSON 壞掉原樣退回、`WithNotifyTo` 保留欄位與 null／空 JSON、各 `TryParse` 空值與壞 JSON 預設、JSON null 與無效週排程）→ 11 專案全綠（Alarms 679／Api 595／App 1,314／Devices 499／Licensing 82／Media 230／Qctek 553／Recording 643／Rtc 187／Shared 794／Storage 2,032，.NET 7,608、乾淨 clone 7,603；vitest 84 檔 686 不變）；**§327 11 專案合併覆蓋率 95.9% 行／87.5% 分支**（61,377/63,992、20,270/23,154），Alarms 5,429/5,769（94.1%）／2,486/2,830（87.8%）（§326 92.8%／86.1%）、Recording 3,936/4,294（91.7%）／1,740/1,996（87.2%）（§326 91.5%／86.8%）、`RuleExpressionBuilder.cs` 388/388；§328 Recording 排程／回放／保留邊界與 Alarms 引擎／宿主補測（只加測試：`PlaybackSessionEdgeTests` +5：ReleaseHold 與結束事件區段、FramesDropped 預設零、關鍵影格＋音訊解碼參數、時間戳快取不合法路徑／缺檔／超上限清空、探測快取缺檔／不合法路徑／超上限清空；`RetentionServiceEdgeTests` +2：過期快照遇鎖檔略過解鎖後刪除、刪除區段檔空路徑視為已刪除與根目錄外拒絕；`RecordingSchedulerTests` +7：預設工廠依設定回傳分段或連續錄影機與預設碼率無區段為零、停止後再調和登記事件與重複釋放、OnTick 例外寫 LastError、事件窗口讀取失敗退回預設與資料夾搬移失敗只記活動、失去／取得錄影擁有權稽核、擁有權查詢失敗 fail-open、停止全部遇單台收尾例外仍完成；`MotionTamperEngineEdgeTests` +5：運動冷卻收尾、運動快照失敗仍寫事件、遮蔽同類累計與太短丟棄、遮蔽換類先結算舊窗口、遮蔽快照失敗；`IoRuleHostEdgeTests` +5：Reload／Reset 清空狀態、SOP 群組 Id 非正數、ConfigureIntegrations 後通知路由確認宿主與 ToggleDo 生效、空寫入器與 SetOutputWriter null、同埠復歸計時器替換）→ 11 專案全綠（Alarms 689／Api 595／App 1,314／Devices 499／Licensing 82／Media 230／Qctek 553／Recording 657／Rtc 187／Shared 794／Storage 2,032，.NET 7,632、乾淨 clone 7,627；vitest 84 檔 686 不變）；**§328 11 專案合併覆蓋率 96.1% 行／87.8% 分支**（61,481/63,992、20,318/23,154），Alarms 5,469/5,769（94.8%）／2,498/2,830（88.3%）（§327 94.1%／87.8%）、Recording 4,000/4,294（93.2%）／1,772/1,996（88.8%）（§327 91.7%／87.2%）；§329 卡號權限狀態中文顯示與 PC-T100 用語修正（`SettingsWindow` 卡號↔卡機權限清單改走 `AccessCardDoorModeText`：allow→「允許」、deny→「拒絕」、未知值原樣，新增 `Settings.AccessCardDoorModeAllow`／`Deny` 三語鍵；`Settings.AccessDesc`、Web `access.transportTcp`／index.html、`PongeeTcpTransport`／`AccessDeviceRepository`／`AccessHeartbeat` 註解與 FIELD-VERIFICATION-CHECKLISTS／PONGEE-DECODE-PLAYBOOK 改為「PC-T100 是 RS-485 轉 TCP/IP 介面，不是控制器」；新增 `AccessCardDoorModeLabelContractTests` +3）→ App 1,317、.NET 7,635（乾淨 clone 7,630）；vitest 84 檔 686 不變（本次僅 UI 字串／顯示修正，未重測合併覆蓋率）；§330 門禁重設計 P1（新增 `AccessDeviceModels` 型號能力表（PP3702／PP6750V／PP36／PC6750／85／1074／370／377／3790 與比對模式／時間區類型／讀頭進出）、`GET /api/access/models`、`GET /api/access/records/query`（今日／全部＋卡號／部門／人員／日期／控制器／門／放行／方向，回傳 openStatus）；Web 新增「即時監看」與「記錄查詢」兩頁與導覽按鈕（沿用既有 3 個導覽群組，舊頁／舊 API 保留），新增 25 個 zh-TW／en 鍵；測試 +8：Storage `AccessDeviceModelsTests` +2、Api `AccessRedesignApiTests` +3、Web `app.accessredesign.test.js` +3）→ Storage 2,034、Api 598、.NET 7,640（乾淨 clone 7,635）、vitest 85 檔 689；§331 門禁重設計 P2（schema v89：新表 `access_permission_groups`／`access_permission_group_members`／`access_permission_group_matrix`；`AccessPermissionGroupRepository` 群組 CRUD、最多 10 組、代號唯一、成員 upsert／移除、門 1–4 × 時段 0–8 矩陣；新端點 `GET/POST /api/access/permission-groups`、`PATCH/DELETE /api/access/permission-groups/{id}`、`GET/POST .../{id}/members`、`DELETE .../{id}/members/{cardNo}`、`GET .../{id}/matrix`、`PUT .../{id}/matrix/{doorNo}/{slot}`、`POST .../{id}/upload`（回 pending-hardware 並寫稽核）；Web 新增「人員／卡片權限」與「權限群組 TG」頁（群組／成員／矩陣勾選／上傳佔位，沿用 3 類導覽）；測試 +12：Storage `AccessPermissionGroupTests` +5、Api `AccessPermissionGroupApiTests` +4、Web `app.accesspermissiongroups.test.js` +3）→ Storage 2,039、Api 602、.NET 7,649（乾淨 clone 7,644）、vitest 86 檔 692；§332 門禁重設計 P3（schema v90：`access_timezones.zone_type`／`access_holidays.kind`／新表 `access_device_modes`；`AccessTimeRepository` 時間區四類型與假日類型、`AccessDeviceModesRepository`；端點 `/api/access/time-zones*`／`/api/access/holidays/calendar`／`/api/access/holidays/{id}/kind`／`/api/access/devices/{id}/modes*`；Web 時間區與假日月曆／進出讀卡樓層管制頁；Storage `AccessTimeCalendarTests` +4、Api `AccessTimeCalendarApiTests` +7、Web `app.accesstimecalendar.test.js` +3）→ Storage 2,043、Api 609、.NET 7,660（乾淨 clone 7,655）、vitest 87 檔 695；§333 門禁重設計 P4（schema v91：新表 `access_parameter_drafts`／`access_download_jobs`／`access_download_job_items`／`access_login_records`；`AccessCommandJobs.cs` 參數草稿與命令下發引擎、18 種命令、逐筆結果與失敗原因；端點 parameter-draft／parameter-apply／parameter-query／download-jobs／login-records；Storage `AccessCommandJobsTests` +5、Api `AccessCommandJobsApiTests` +5）→ Storage 2,048、Api 614、.NET 7,670（乾淨 clone 7,665）、vitest 87 檔 695；**§333 11 專案合併覆蓋率 96.1% 行／87.8% 分支**（63,314/65,851、20,681/23,581），Storage 33,284/34,112（97.6%）／7,316/8,434（86.7%）、WebApi 8,320/8,613（96.6%）／2,077/2,412（86.1%）；§334 門禁重設計 P5（schema 維持 v91；`AccessCommandTypes` 補 set_parameters／query_parameters 共 20 種；桌面卡機清單右鍵選單接 §333 命令下發引擎、參數草稿與即時進出記錄面板；三語鍵 35 個；App `AccessDeviceMenuContractTests` +3）→ App 1,320、.NET 7,673（乾淨 clone 7,668）、vitest 87 檔 695；**§334 11 專案合併覆蓋率 96.1% 行／87.6% 分支**（63,387/65,957、20,654/23,581），Storage 33,388/34,218（97.6%）／7,316/8,434（86.7%）、WebApi 8,320/8,613（96.6%）／2,077/2,412（86.1%）；§335 門禁重設計 P6（schema v92：新表 `access_record_formats`／`access_record_schedules`；`AccessRecordImport.cs` 自訂文字檔格式解析／輸出、出勤彙總、自動接續接收排程；端點 record-formats／record-schedules／login-records import／export／attendance；Storage `AccessRecordImportTests` +6、Api `AccessRecordImportApiTests` +5）→ Storage 2,054、Api 619、.NET 7,684（乾淨 clone 7,679）、vitest 87 檔 695；**§335 11 專案合併覆蓋率 96.1% 行／87.6% 分支**（63,999/66,568、20,838/23,783），Storage 33,794/34,629（97.6%）／7,485/8,618（86.9%）、WebApi 8,519/8,813（96.7%）／2,090/2,430（86.0%）；§336 門禁重設計 P6 Web 頁（Web「出勤記錄與接收排程」頁：出勤彙總、文字檔格式編輯、接收排程管理、進出記錄匯入／匯出；`app.accessattendance.test.js` +3；zh-TW／en 各 40 鍵）→ vitest 88 檔 698；§336 無 .NET 變更，合併覆蓋率沿用 §335（96.1% 行／87.6% 分支）；§337 門禁重設計總收尾（ACCESS-REDESIGN §10 P1–P6 總表與 §11 剩餘缺口 pending-hardware 清單；App `AccessRedesignSummaryContractTests` +3）→ App 1,323、.NET 7,687（乾淨 clone 7,682）、vitest 88 檔 698；**§337 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,025/66,568、20,865/23,783），Storage 33,794/34,629（97.6%）／7,485/8,618（86.9%）、WebApi 8,520/8,813（96.7%）／2,091/2,430（86.0%）**；§338 門禁重設計剩餘缺口追蹤與樓層佔位（ACCESS-REDESIGN §11 G1–G13 對照表、REMAINING-WORK 硬體待辦對照；`AccessFloorPlanService`、三個樓層 upload 佔位端點、floor-plan GET／apply；Web 電梯頁樓層上傳／規劃區塊；Storage `AccessFloorPlanTests` +3、Api `AccessFloorPlanApiTests` +2、Web `app.accessfloorplan.test.js` +3）→ Storage 2,057、Api 621、.NET 7,692（乾淨 clone 7,687）、vitest 89 檔 701；**§338 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,180/66,723、20,874/23,793），Storage 33,861/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）**；§339 門禁重設計控制器命令 Web 佔位（Web 控制器頁六個佔位鈕走 parameter-apply、稽核 access.parameter.apply；`app.accessdevicecommands.test.js` +3；zh-TW／en 各 10 鍵）→ vitest 90 檔 704；§339 無 .NET 變更，合併覆蓋率沿用 §338（96.2% 行／87.8% 分支）；§340 門禁重設計控制器命令 Web 補齊（控制器頁 20 種佔位命令按鈕與 `AccessCommandTypes.All` 對齊；zh-TW／en 各補 14 鍵；`app.accessdevicecommands.test.js` +1）→ vitest 90 檔 705；§340 無 .NET 變更，合併覆蓋率沿用 §338（96.2% 行／87.8% 分支）；§341 全量回歸＋合併覆蓋率重測（11 專案全綠：Alarms 689／Api 621／App 1,323／Devices 499／Licensing 82／Media 230／Qctek 553／Recording 657／Rtc 187／Shared 794／Storage 2,057，.NET 7,692；vitest 90 檔 705）→ **§341 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,183/66,723、20,875/23,793），Storage 33,863/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）**；§342 效能基準（新增 `benchmarks/HeliVMS.Benchmarks`（BenchmarkDotNet 0.14.0、`[ShortRunJob]`）：Storage 查詢／錄影段寫入／Media 探測解析／WebApi 端點；`docs/PERFORMANCE-BASELINE.md`；App `PerformanceBenchmarkContractTests` +3）→ App 1,326、.NET 7,695（乾淨 clone 7,690）、vitest 90 檔 705；**基準專案不列入 .NET 測試計數與覆蓋率**，§342 無 src 變更，合併覆蓋率沿用 §341（96.2% 行／87.8% 分支）；§343 發布流程（`CHANGELOG.md` Keep a Changelog 涵蓋 §303–§343、`docs/RELEASE-PROCESS.md` 安裝／升級／回滾、`scripts/release-tag.ps1` 版本標籤與版本說明、App `ReleaseVersionContractTests` +3）→ App 1,329、.NET 7,698（乾淨 clone 7,693）、vitest 90 檔 705；§343 無 src 變更，合併覆蓋率沿用 §341（96.2% 行／87.8% 分支）；§344 Media 濾鏡層真實路徑（`RedactionAndDewarpFfmpegTests` +3：真實 ffmpeg 跑 `DewarpService` v360 矯正、`RedactionService` 區域模糊＋實心遮罩、`RenderPreview` PNG，`SkippableFact` 缺 ffmpeg／libx264／v360／ffprobe 時略過）→ Recording 660、.NET 7,701（乾淨 clone 7,696）、vitest 90 檔 705；**§344 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,178/66,723、20,877/23,793），Storage 33,861/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）、Recording 3,999/4,294（93.1%）／1,772/1,996（88.8%）**；§345 Web 門禁即時監看進出記錄輪詢面板（接 `/api/access/login-records?limit=50`、可切換自動更新 3 秒、新記錄提示、離開頁面停輪詢；`app.accessmonitorlogin.test.js` +3；zh-TW／en 各 12 鍵）→ vitest 91 檔 708；§345 僅動 Web 檔，合併覆蓋率沿用 §344（96.2% 行／87.8% 分支）；§346 全量回歸＋合併覆蓋率重測＋Recording 真實 ffmpeg 匯出補強（`ExportServiceFfmpegTests` +2：真 ffmpeg 匯出 MP4／音軌 aac／SHA-256 附檔與簽章收據、遮蔽濾鏡匯出；Recording 662）→ .NET 7,703（乾淨 clone 7,698）、vitest 91 檔 708；**§346 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,187/66,723、20,879/23,793），Storage 33,863/34,696（97.6%）／7,489/8,622（86.9%）、WebApi 8,608/8,901（96.7%）／2,097/2,436（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%）**；§347 系統健康檢查擴充（`SystemHealthDiagnosticsService`：DB 大小／磁碟空間／錄影保留／最近錯誤事件；`GET /api/health` 擴充欄位維持舊欄位相容與免金鑰；Web 維護頁「系統健康檢查」區塊＋錯誤事件表；Storage `SystemHealthDiagnosticsTests` +3、Api `HealthDiagnosticsApiTests` +2、Web `app.accesshealth.test.js` +3）→ Storage 2,060、Api 623、.NET 7,708（乾淨 clone 7,703）、vitest 92 檔 711；**§347 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,354/66,914、20,905/23,823），Storage 33,989/34,844（97.5%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%）**；§348 桌面系統健康視窗接上診斷服務（`SystemHealthWindow(SqliteStore?)` 顯示 DB 大小／磁碟剩餘／錄影保留／最近錯誤事件、MainWindow／SettingsWindow 傳入 `_store`、`Health.Diagnostics*` 三語鍵 5 個；App `SystemHealthDiagnosticsContractTests` +3）→ App 1,332、.NET 7,711（乾淨 clone 7,706）、vitest 92 檔 711；**§348 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,387/66,944、20,906/23,823），Storage 34,019/34,874（97.5%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,005/4,294（93.3%）／1,777/1,996（89.0%）**；§349 Web 事件即時串流強化（沿用 `/api/access/events/ws`：新事件即時插入「即時監看」表格與明細、`access-monitor-live` 連線狀態、`access.monitorLiveNew` 新事件提示、最多 50 列、`loadAccessMonitor` 重置計數；`app.accesslivesync.test.js` +3；zh-TW／en 各補 1 鍵）→ vitest 93 檔 714；§349 僅動 Web 檔，合併覆蓋率沿用 §348（96.2% 行／87.8% 分支）；§350 全量回歸＋合併覆蓋率重測＋效能基準擴充（`HealthDiagnosticsBenchmarks`（`SystemHealthDiagnosticsService.GetReport` 1.65 ms）、`AccessEventStreamBenchmarks`（`MaxId` 36.8 µs／`ListAfterId_Idle` 82.6 µs／`ListAfterId_Backlog100` 498.0 µs）、`WebApiEndpointBenchmarks.GetHealth`（9.05 ms）；`docs/PERFORMANCE-BASELINE.md` 更新；App `PerformanceBenchmarkContractTests` +1）→ App 1,333、.NET 7,712（乾淨 clone 7,707）、vitest 93 檔 714；**§350 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,372/66,929、20,907/23,823），Storage 34,006/34,859（97.6%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%）**；§351 效能基準回歸門檻與比較工具（`BenchmarkEntry.NormalizeArgs` `--quick` 快速模式、`scripts/bench-compare.ps1` 比較兩次 CSV 結果與超門檻警示／結束碼、`docs/PERFORMANCE-BASELINE.md` 門檻表；App `PerformanceBenchmarkContractTests` +2）→ App 1,335、.NET 7,714（乾淨 clone 7,709）、vitest 93 檔 714；§351 無 src 變更（基準專案不列入覆蓋率），合併覆蓋率沿用 §350（96.2% 行／87.8% 分支）；§352 發布流程整合效能門檻（`docs/RELEASE-PROCESS.md` 檢查清單加 `--quick`＋`scripts/bench-compare.ps1` 步驟與 §3.1 首次建線／結束碼說明；`CHANGELOG.md` 補 §344–§352 條目；`ReleaseVersionContractTests` 更新涵蓋範圍與門檻步驟斷言）→ App 1,335、.NET 7,714（乾淨 clone 7,709）、vitest 93 檔 714；§352 無 src 變更，合併覆蓋率沿用 §350（96.2% 行／87.8% 分支）；§353 全量回歸＋合併覆蓋率重測＋一鍵驗證腳本（`scripts/verify-all.ps1`：11 專案測試＋vitest＋`--quick` 基準＋`bench-compare.ps1` 門檻比較、`-SkipBenchmarks`／`-ThresholdPercent`、無基線提示 `-UpdateBaseline`；`docs/RELEASE-PROCESS.md` §3.2；App `VerifyAllScriptContractTests` +2）→ App 1,337、.NET 7,716（乾淨 clone 7,711）、vitest 93 檔 714；**§353 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,374/66,929、20,907/23,823），Storage 34,006/34,859（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；§354 CI 工作流程對應（`.github/workflows/ci.yml` 加 `workflow_dispatch` 的 `skip_benchmarks` 輸入、`Benchmark quick (--quick)`、`Benchmark compare`（`bench-compare.ps1`，CI 無基線結束碼 2 只提示）、`SKIP_BENCHMARKS` 略過條件；`docs/RELEASE-PROCESS.md` §3.3；App `CiWorkflowContractTests` +2）→ App 1,339、.NET 7,718（乾淨 clone 7,713）、vitest 93 檔 714；§354 無 src 變更，合併覆蓋率沿用 §353（96.2% 行／87.8% 分支）；§355 全量回歸＋合併覆蓋率重測＋Web 事件中心暫停／恢復與事件計數徽章（`access-events-live-toggle` 暫停／恢復即時更新、`access-events-live-count` 徽章、暫停期間仍計數並提示、恢復時 `refreshAccessEvents()` 補齊；`app.accesslivepause.test.js` +3；zh-TW／en 各補 5 鍵）→ .NET 7,718（乾淨 clone 7,713）、vitest 94 檔 717；**§355 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,372/66,929、20,906/23,823），Storage 34,004/34,859（97.5%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；§356 Web 事件中心狀態持久化與分頁標題未讀數（`helivms.accessLiveCount`／`helivms.accessLivePaused` 寫入 localStorage、`restoreAccessEventsLiveState`／`persistAccessEventsLiveState`、`updateAccessEventsTitle` 於 `document.title` 顯示未讀並在恢復或清零後還原、`access-events-live-clear` 清零鈕；`app.accesslivepersist.test.js` +3；zh-TW／en 各補 2 鍵）→ .NET 7,718（乾淨 clone 7,713）、vitest 95 檔 720；§356 無 .NET src 變更，合併覆蓋率沿用 §355（96.2% 行／87.8% 分支）；§357 Web 事件中心匯出前檢查（`accessEventsExportPrecheck()` 回傳表格列數／暫停未讀數／檔名後綴；`exportAccessEventsCsv()` 匯出前檢查列數、`access-events-export-hint` 顯示「將匯出 N 列」或「另有 N 筆未讀」提示、有未讀時檔名附 `pausedN`；`app.accessexportprecheck.test.js` +3；zh-TW／en 各補 2 鍵）→ .NET 7,718（乾淨 clone 7,713）、vitest 96 檔 723；§357 無 .NET src 變更，合併覆蓋率沿用 §355（96.2% 行／87.8% 分支）；§358 全量回歸＋合併覆蓋率重測＋Web 事件中心匯出範圍選項（`access-events-export-scope` 選「匯出表格列」或「匯出未讀事件」；暫停期間 `accessEventsUnread` 保留最近 200 筆；`accessEventsCsvFor(rows)` 與 `accessEventsExportPrecheck` 的 `scope` 串接、未讀匯出檔名附 `-unread`；`app.accessexportscope.test.js` +3；zh-TW／en 各補 6 鍵）→ .NET 7,718（乾淨 clone 7,713）、vitest 97 檔 726；**§358 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,368/66,929、20,905/23,823），Storage 34,004/34,859（97.5%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%）**；§359 Web 事件中心匯出範圍記憶與快速鍵（`helivms.accessExportScope` 寫入 localStorage、`restoreAccessEventsExportScope`／`saveAccessEventsExportScope`；`onAccessEventsExportShortcut` 於刷卡記錄頁可見時 Ctrl+Shift+E 觸發匯出；匯出鈕 title 用 `access.eventsExportShortcut`；`app.accessexportscope.memory.test.js` +3；zh-TW／en 各補 1 鍵）→ .NET 7,718（乾淨 clone 7,713）、vitest 98 檔 729；§359 無 .NET src 變更，合併覆蓋率沿用 §358（96.2% 行／87.8% 分支）；§360 全量回歸＋合併覆蓋率重測＋CSV 匯出快速鍵通用化（10 顆 CSV 匯出鈕掛 `data-csv-export`；`visibleCsvExportButton()` 依 DOM 順序取第一個不在 hidden 區塊內的匯出鈕；`onCsvExportShortcut` 取代 `onAccessEventsExportShortcut`，Ctrl+Shift+E 觸發該鈕 `click()`；`app.csvshortcut.test.js` +2）→ .NET 7,718（乾淨 clone 7,713）、vitest 99 檔 731；**§360 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,370/66,929、20,906/23,823），Storage 34,004/34,859（97.5%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%）**；§361 左側欄導覽標籤只用中文（新增導覽專用鍵 `access.employeesNav`／`switchCardNav`／`elevatorNav`／`backupNav`，中文不含英文字尾；頁面標題仍保留 Pongee／JSON 對照；`app.accessnavlabels.test.js` +2）→ .NET 7,718（乾淨 clone 7,713）、vitest 100 檔 733；§361 無 .NET src 變更，合併覆蓋率沿用 §360（96.2% 行／87.8% 分支）；§362 桌面門禁管理視窗（`AccessWindow`＋`AccessPageCatalog`：26 頁、3 分組、資料直接走 Storage 服務、DataGrid＋CSV 匯出；設定中心加 `AccessButton` 入口；`I18n` 三語各補 95 鍵；`AccessWindowContractTests` +4、`WpfI18nContractTests` 棘輪清單加 `AccessWindow`）→ App 1,346、.NET 7,725（乾淨 clone 7,720）、vitest 100 檔 733；§362 無既有 11 專案行為變更（Storage 僅新增 I18n 字典字串），合併覆蓋率未重測、沿用 §360（96.2% 行／87.8% 分支）；§363 桌面門禁寫入操作（「卡片與權限」頁 `CardEditor`、「人員基本資料」頁 `EmployeeEditor`：新增／更新／刪除，選列帶入欄位、刪除前確認、更新沿用既有有效期間／密碼等欄位；`AccessCardRepository.Add/Update/Delete`、`AccessEmployeeRepository.Add/Update/Delete`＋`ListDepartments`；三語各補 9 鍵；`AccessWindowContractTests` +1）→ App 1,347、.NET 7,726（乾淨 clone 7,721）、vitest 100 檔 733；§363 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§364 桌面門禁寫入續補（「控制器」頁 `DeviceEditor`、`doors` 頁 `DoorEditor`（控制器下拉＋方向）、`time` 頁 `TimeEditor`（群組／時間區／假日新增刪除，`SelectedTimeRow` 依種類比對避免刪錯）；`AccessDeviceRepository`／`AccessDoorRepository`／`AccessTimeRepository` 新增刪除、更新沿用既有序列埠與比較／互鎖等欄位；三語各補 9 鍵；`AccessWindowContractTests` +1）→ App 1,348、.NET 7,727（乾淨 clone 7,722）、vitest 100 檔 733；§364 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§365 桌面門禁寫入續補二（`PermissionGroupEditor`：群組代號／名稱／樓層群組／多門一進一出／合法／全時段＋新增更新刪除、成員卡號新增／移除；`RulesEditor`：互鎖群組新增刪除、門連動來源／目標門下拉＋模式新增刪除；`AccessPermissionGroupRepository`／`AccessInterlockRepository`／`AccessDoorLinkRepository`；三語各補 17 鍵；`AccessWindowContractTests` +1）→ App 1,349、.NET 7,728（乾淨 clone 7,723）、vitest 100 檔 733；§365 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§366 桌面門禁寫入續補三（`ElevatorEditor`：樓層群組新增／更新／刪除＋樓層繼電器命名＋門對應樓層；`AutoEditor`：自動班別與告警時區新增／更新／刪除；`AccessElevatorRepository`／`AccessAutoClassRepository`／`AccessAlarmTimezoneRepository`；三語各補 19 鍵；`AccessWindowContractTests` +1）→ App 1,350、.NET 7,729（乾淨 clone 7,724）、vitest 100 檔 733；§366 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§367 桌面門禁寫入續補四（`PeopleAdvancedEditor`：脅迫碼設定／刪除、區段卡號新增／更新／刪除；`PersonDoorEditor`：個人門禁新增／更新／刪除／清空全部；`VisitorEditor`：訪客發卡／更新／報到／離場／撤銷／刪除；`AccessDuressCodeRepository`／`AccessBlockCardRepository`／`AccessPersonDoorRepository`／`AccessVisitorCardRepository`；三語各補 22 鍵；`AccessWindowContractTests` +1）→ App 1,351、.NET 7,730（乾淨 clone 7,725）、vitest 100 檔 733；§367 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§368 桌面門禁寫入收尾（`EmergencyEditor`：範圍／群組編號＋緊急全開與解除，兩者皆二次確認；`ReservationEditor`：訪客預約新增／轉訪客卡／取消／刪除；訪客頁表格加 `Kind` 欄同時列訪客卡與預約（`AccessKindVisitor`／`AccessKindReservation`）、`SelectedIdAt(1)`／`SelectedVisitorCardId`／`SelectedReservationId` 區分列種類；`AccessEmergencyRepository.Trigger`／`ReleaseActive`、`AccessVisitorReservationRepository.Add`／`Convert`／`Cancel`／`Delete`；三語各補 20 鍵；`AccessWindowContractTests` +1）→ App 1,352、.NET 7,731（乾淨 clone 7,726）、vitest 100 檔 733；§368 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§369 桌面門禁最後寫入（權限群組矩陣 `MatrixDoorBox`／`MatrixSlotBox`／`MatrixEnabledBox`＋設定／清除 → `SetMatrixCell`；電梯樓層繼電器對應 `AccessElevatorRelayRepository.Set/Delete`、繼電器名稱清除 `SetRelayName(id, null)`；電梯頁表格加 `AccessKindElevatorRelay` 列；三語各補 8 鍵；`AccessWindowContractTests` +1）→ App 1,353、.NET 7,732（乾淨 clone 7,727）、vitest 100 檔 733；§369 未重測覆蓋率、沿用 §360（96.2% 行／87.8% 分支）；§370 全量回歸＋合併覆蓋率重測＋`scripts/verify-all.ps1 -SkipBenchmarks` 實跑（一鍵驗證腳本實跑 11 專案＋vitest：9 專案全綠、Api 622/623（已知偶發 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`）、Storage 2,059/2,060（已知偶發 `NtpClientTests.QueryAsync_NoReply_TimesOutReturnsNull`）、vitest 100 檔 733 全過，腳本正確列出失敗專案並回結束碼 1）→ .NET 7,732（乾淨 clone 7,727）、vitest 100 檔 733；**§370 11 專案合併覆蓋率 96.2% 行／87.8% 分支（64,968/67,526、20,906/23,823），Storage 34,601/35,456（97.6%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,007/4,294（93.3%）／1,777/1,996（89.0%）**；§371 效能門檻校正（`--quick` 重測 6 類別 10 條基準；`bench-compare.ps1 -UpdateBaseline` 建基線、比較 OK 10／WARN 0／REGRESSION 0 exit 0；`docs/PERFORMANCE-BASELINE.md` 更新 §371 基線與門檻表；`PerformanceBenchmarkContractTests` +1）→ App 1,354、.NET 7,733（乾淨 clone 7,728）、vitest 100 檔 733；§371 無 .NET src 變更，合併覆蓋率沿用 §370（96.2% 行／87.8% 分支）；§372 Web 刷卡記錄筆數上限記憶與匯出後清零（`helivms.accessEventsLimit` 寫入 localStorage、`restoreAccessEventsLimit`／`saveAccessEventsLimit` 只記 1–500；匯出成功後 `accessEventsLiveCount > 0` 時呼叫 `clearAccessEventsLiveCount()`；筆數上限輸入加 `title:access.eventsLimitHint`；`app.accesslimitmemory.test.js` +3；zh-TW／en 各補 1 鍵）→ .NET 7,733（乾淨 clone 7,728）、vitest 101 檔 736；§372 無 .NET src 變更，合併覆蓋率沿用 §370（96.2% 行／87.8% 分支）；§373 刷卡記錄首行註解記憶確認與共用筆數上限 tooltip（`access-events-comment` 沿用 §312 共用鍵 `helivms.export.comment` 與三個勾選框同步；`access-events-comment` 加 `title:access.eventsCommentHint`；`access-inquiry-limit`／`audit-limit` 加 `title:access.eventsLimitHint`；`app.accesscommentmemory.test.js` +3；zh-TW／en 各補 1 鍵）→ .NET 7,733（乾淨 clone 7,728）、vitest 102 檔 739；§373 無 .NET src 變更，合併覆蓋率沿用 §370（96.2% 行／87.8% 分支）；§374 桌面刷卡記錄筆數上限與匯出前確認（`AccessPageCatalog.EventsLimitKey`／`ReadEventsLimit`／`SaveEventsLimit` 走 `SettingsRepository` 夾 1–500、`Events` 查詢改用上限；`EventsEditor` 上限輸入＋套用；`OnExportClicked` 匯出前顯示列數提示並二次確認；`bench-compare.ps1` 門檻改讀 `benchmarks/thresholds.json`（`defaultPercent`／`overrides`）取代腳本硬編 `$overrides`；三語各補 5 鍵；`AccessWindowContractTests` +1、`PerformanceBenchmarkContractTests` +1）→ App 1,356、.NET 7,735（乾淨 clone 7,730）、vitest 102 檔 739；§374 未重測覆蓋率、沿用 §370（96.2% 行／87.8% 分支）；§375 桌面刷卡記錄「近 N 天」條件與 CSV 檔名（`access.eventsDays` 存 `app_settings` 夾 1–365、`Events` 查詢加 `FromUtc: DateTime.UtcNow.AddDays(-ReadEventsDays(store))`；`EventsDaysBox`＋套用鈕一併存天數與上限；刷卡記錄匯出檔名為 `access-events-{days}d-limit{limit}.csv`；三語各補 2 鍵；`AccessWindowContractTests` +1）→ App 1,357、.NET 7,736（乾淨 clone 7,731）、vitest 102 檔 739；§375 未重測覆蓋率、沿用 §370（96.2% 行／87.8% 分支）；§376 桌面刷卡記錄匯出首行註解可選（`access.eventsComment` 存 `app_settings` 預設開、`ReadEventsComment`／`SaveEventsComment`／`EventsCommentLine`（`# access-events days=… limit=… exported=…Z`）；`EventsCommentBox` 勾選＋套用一併存；匯出提示分 `Access.ExportHintComment`／`Access.ExportHint` 並在啟用時把註解寫進 CSV 第一行；三語各補 2 鍵；`AccessWindowContractTests` +1）→ App 1,358、.NET 7,737（乾淨 clone 7,732）、vitest 102 檔 739；§376 未重測覆蓋率、沿用 §370（96.2% 行／87.8% 分支）；§377 桌面匯出首行註解推廣到所有頁面＋全量回歸與覆蓋率重測（`AccessPageCatalog.ExportCommentLine(pageId, rows)` 產生 `# helivms-access page=… rows=… exported=…Z`，與刷卡記錄共用 `access.eventsComment` 開關；`withComment` 不再限定 events 頁；`AccessWindowContractTests` +1）→ App 1,359、.NET 7,738（乾淨 clone 7,733）、vitest 102 檔 739；**§377 11 專案合併覆蓋率 96.2% 行／87.6% 分支（64,969/67,553、20,880/23,823），Storage 34,628/35,483（97.6%）／7,511/8,648（86.9%）、WebApi 8,651/8,944（96.7%）／2,101/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；§378 門禁視窗 UI 重設計（新增 `AccessTheme.xaml` 色票與樣式；版面改為左側分組導覽＋頁標題列＋工具列（關鍵字過濾 `SearchBox`／`FilterCountText`）＋卡片式 DataGrid＋空狀態＋狀態列；表單改為 `AccessFormCard` WrapPanel 卡片；補齊 5 頁寫入表單：讀卡機參數與門密碼、定時切換讀卡模式、裝置模式、時間區類型、卡片↔門權限；三語各補 22 鍵；`AccessWindowContractTests` +1）→ App 1,360、.NET 7,739（乾淨 clone 7,734）、vitest 102 檔 739；§378 未重測覆蓋率、沿用 §377（96.2% 行／87.6% 分支）；§379 門禁視窗表單體驗＋Web 對齊三頁（表單收進右側抽屜 `EditorDrawer`／`DrawerTitleText`／`DrawerCloseButton`，Esc 關閉、Enter 送出目前表單第一個動作鈕、表格 Enter 聚焦抽屜首欄；記錄查詢條件（天數／筆數／卡號／放行）存 `app_settings` 並套進 `AccessInquiryQuery`；異常偵測排程設定（`AccessAnomalySchedulePolicy` 四鍵）＋立即執行（`AccessAnomalyMonitor.RunNow`）；維護頁匯出設定 JSON 與建立快照；三語各補 11 鍵；`AccessWindowContractTests` +1）→ App 1,361、.NET 7,740（乾淨 clone 7,735）、vitest 102 檔 739；§379 未重測覆蓋率、沿用 §377（96.2% 行／87.6% 分支）；§380 門禁對齊續補（出勤記錄接收排程 `AttendanceEditor`：格式 `AccessRecordFormatsRepository.Save/Delete`、排程 `AccessRecordSchedulesRepository.Save/Delete`、立即執行 `AccessRecordImportService.RunSchedule`；備份匯入 `MaintImportDryRunButton`／`MaintImportButton`／`MaintRollbackButton`（`AccessConfigBackupRepository.Import` 乾跑／匯入、`AccessConfigSnapshotStore.Read` 快照回滾，皆二次確認）；表格雙擊列 `OnGridDoubleClick` 聚焦抽屜首欄；三語各補 19 鍵；`AccessWindowContractTests` +1）→ App 1,362、.NET 7,741（乾淨 clone 7,736）、vitest 102 檔 739；§380 未重測覆蓋率、沿用 §377（96.2% 行／87.6% 分支）；§381 桌面門禁收尾（卡片展延 `CardExtendBox`／`OnCardExtendClicked`（`ValidToUtc` 往後加 N 天）；報表每日日期檔 `ReportsEditor`（`AccessDailyReport.Build` 依日分檔寫入選定資料夾，`OpenFolderDialog`）；三語各補 4 鍵；`AccessWindowContractTests` +1）＋全量回歸與合併覆蓋率重測 → App 1,363、.NET 7,742（乾淨 clone 7,737）、vitest 102 檔 739；**§381 11 專案合併覆蓋率 96.2% 行／87.8% 分支（65,165/67,721、20,906/23,823），Storage 34,798/35,651（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,003/4,294（93.2%）／1,776/1,996（89.0%）**；§382 桌面門禁最後兩塊（卡片 CSV 匯入 `CardCsvButton`／`OnCardCsvImportClicked`（`AccessCardCsv.Parse` 後逐列 `Add`，回報匯入／錯誤列數）；模擬判定與解碼器 `ToolsEditor`（`AccessDecision.Evaluate` 卡／門／時間＋時段與假日、`PongeeRecordParser.Parse` 解碼預覽）；三語各補 7 鍵；`AccessWindowContractTests` +1）→ App 1,364、.NET 7,743（乾淨 clone 7,738）、vitest 102 檔 739；§382 未重測覆蓋率、沿用 §381（96.2% 行／87.8% 分支）；§383 桌面門禁收尾二（卡片批次啟用／停用／刪除 `CardBatch*Button` 對目前表格（過濾後）列一次處理並二次確認；`MonitorEditor` 即時監看改用 `DispatcherTimer` 每 2 秒 `DoorEventRepository.ListAfterId` 輪詢本機 `door_events`、新事件插入表格最前面（桌面無 WebApi 位址，故不走 WebSocket）；三語各補 10 鍵；`AccessWindowContractTests` +1）＋全量回歸與合併覆蓋率重測 → App 1,365、.NET 7,744（乾淨 clone 7,739）、vitest 102 檔 739；**§383 11 專案合併覆蓋率 96.2% 行／87.8% 分支（65,219/67,772、20,907/23,823），Storage 34,849/35,702（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；§384 門禁主題收尾（報表欄位可選 `ReportColsBox`＋`AccessReportColumns.TryParse`；備份匯入模式 `MaintModeBox` overwrite／skip／addonly；即時監看輪詢間隔 `MonitorIntervalBox`＋`OnMonitorApplyClicked`；`docs/ACCESS-REDESIGN.md` 新增 §12「桌面 AccessWindow vs Web 門禁對照表」26 頁對照與未對齊清單；三語各補 5 鍵；`AccessWindowContractTests` +1）→ App 1,366、.NET 7,745（乾淨 clone 7,740）、vitest 102 檔 739；§384 未重測覆蓋率、沿用 §383（96.2% 行／87.8% 分支）；§385 門禁未齊項收尾（時間區時段區段取代 `CalDaysBox`／`CalStartBox`／`CalEndBox`＋`OnCalSegSaveClicked` → `AccessTimeRepository.SetSegments`；假日類型 `CalHolidayKindBox`＋`OnCalHolidayKindClicked` → `SetHolidayKind`；報表欄位記在 `app_settings` 的 `access.reportCols`（`ReadReportCols`／`SaveReportCols`）；三語各補 6 鍵；`AccessWindowContractTests` +1；`docs/ACCESS-REDESIGN.md` §12／§12.1 更新）→ App 1,367、.NET 7,746（乾淨 clone 7,741）、vitest 102 檔 739；§385 未重測覆蓋率、沿用 §383（96.2% 行／87.8% 分支）；§386 門禁最後收尾（多段時段 `CalSegmentsBox`＋`TryParseSegments`（`mask,HH:mm,HH:mm;…`）；卡片 CSV 匯入略過已存在卡號並回報匯入／略過／錯誤；三語各補 1 鍵＋`Access.CardCsvImported` 改三參數；`AccessWindowContractTests` +1；`docs/ACCESS-REDESIGN.md` §12／§12.1 更新）＋全量回歸與合併覆蓋率重測 → App 1,368、.NET 7,747（乾淨 clone 7,742）、vitest 102 檔 739；**§386 11 專案合併覆蓋率 96.2% 行／87.8% 分支（65,252/67,808、20,907/23,823），Storage 34,885/35,738（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；§387 門禁階段總結（`docs/ACCESS-REDESIGN.md` 開頭改為「階段完成（§387 收尾）」＋階段成果摘要表（schema v92、後端／Web 26 頁／桌面 26 頁 24 頁可寫／對照表／測試 7,747＋vitest 102 檔 739／覆蓋率 96.2%／G1–G13 pending-hardware）；`docs/REMAINING-WORK.md` 門禁條目收斂成只剩 pending-hardware 清單（新增 §387 收斂說明、第二波標題改「只剩實機封包驗證」）；`AccessWindowContractTests` +1）→ App 1,369、.NET 7,748（乾淨 clone 7,743）、vitest 102 檔 739；§387 無 src 變更，合併覆蓋率沿用 §386（96.2% 行／87.8% 分支）；§388 Web 門禁鍵盤與無障礙對齊桌面（切頁後 `focusAccessPageHeading` 把焦點移到該頁標題 `tabindex=\"-1\"`；`onAccessEscapeKey` 以 Esc 收合深連結面板並把焦點還給匯出鈕；匯出鈕加 `aria-keyshortcuts=\"Control+Shift+E\"`；`#access-events` 表格加 `aria-label`（`data-i18n-attr`）；`app.accesskeyboard.test.js` +4 含門禁鍵雙語缺鍵檢查）→ .NET 7,748（乾淨 clone 7,743）、vitest 103 檔 743；§388 無 .NET src 變更，合併覆蓋率沿用 §386（96.2% 行／87.8% 分支）；§389 門禁導覽方向鍵（Web `syncAccessNavTabStops` roving tabindex（僅目前頁按鈕 `tabindex=0`）＋`onAccessNavKeyDown`（ArrowUp／ArrowDown／Home／End 環狀移動，保留 `aria-pressed`／`aria-current`）；WPF `OnWindowKeyDown` 對焦點在導覽鈕時支援 Up／Down／Home／End 環狀移動；`app.accessnavkeys.test.js` +2、`AccessWindowContractTests` +1）→ App 1,370、.NET 7,749（乾淨 clone 7,744）、vitest 104 檔 745；§389 無 .NET src 變更，合併覆蓋率沿用 §386（96.2% 行／87.8% 分支）；§390 門禁導覽群組摺疊與跨組方向鍵（Web 三個 `.access-nav-title` 改 `role="button"`＋`aria-expanded`，狀態存 `helivms.accessNavCollapsed`；`toggleAccessNavGroup`／`expandAccessNavGroupFor`／`applyAccessNavCollapsed`，`onAccessNavKeyDown` 加 ArrowLeft／ArrowRight 跨 3 組；WPF `BuildNav` 群組標題可點擊摺疊（`OnNavGroupTitleClicked`／`ApplyNavGroupCollapsed`，前綴 ▾／▸）、`NavHintText` 鍵盤提示、`OnWindowKeyDown` 加左右鍵跨組；`app.accessnavgroups.test.js` +4、`AccessWindowContractTests` +1）→ App 1,371、.NET 7,750（乾淨 clone 7,745）、vitest 105 檔 749；§390 覆蓋率未重測、沿用 §386（96.2% 行／87.8% 分支）；§391 桌面導覽群組摺疊持久化與標題可聚焦（`AccessPageCatalog` 新增 `NavCollapsedKey = "access.navCollapsed"`／`NavGroupId`（overview-people／readers-rules／events-maintenance）／`ReadNavCollapsed`／`SaveNavCollapsed`；`AccessTheme.xaml` 的 `NavGroupTitle` 改 `TargetType="Button"`（Focusable、透明背景、無邊框）；`AccessWindow.BuildNav` 群組標題改 `Button`＋`Click += OnNavGroupTitleClicked`，開窗讀 `ReadNavCollapsed`、切換與 `ShowPage` 自動展開都寫回；`AccessWindowContractTests` +1（共 28 條），同步修正 §390 測試字串）→ App 1,372、.NET 7,751（乾淨 clone 7,746）、vitest 105 檔 749；§391 覆蓋率未重測、沿用 §386（96.2% 行／87.8% 分支）；§392 門禁導覽摺疊代號跨端一致（Web `data-nav-group` 與桌面 `AccessPageCatalog.NavGroupId` 同用 `overview-people`／`readers-rules`／`events-maintenance`，狀態分別存 `helivms.accessNavCollapsed` 與 `access.navCollapsed`，記在 `docs/ACCESS-REDESIGN.md` §12.1；桌面 `NavHintText.ToolTip` 補 `Access.NavKeyboardHint`；新增 `app.accessnavparity.test.js` +3、`AccessWindowContractTests` +1（共 29 條））→ App 1,373、.NET 7,752（乾淨 clone 7,747）、vitest 106 檔 752；§392 覆蓋率未重測、沿用 §386（96.2% 行／87.8% 分支）；§393 門禁 Web／桌面操作對等表（`docs/ACCESS-REDESIGN.md` 新增 §12.2 十列對照表：導覽上下鍵、跨組、群組摺疊、切頁焦點、Esc、Enter、aria／提示、CSV 匯出、深連結、i18n，逐列附節次；`AccessWindowContractTests` +1（共 30 條）同時比對表列與 `app.js`／`index.html`／`AccessWindow.xaml.cs` 實際錨點）→ App 1,377、.NET 7,756（乾淨 clone 7,751）、vitest 106 檔 752；§393 無 src 變更、覆蓋率未重測，沿用 §386（96.2% 行／87.8% 分支）；§394 門禁收尾全量回歸＋合併覆蓋率重測（11 專案全綠；§388–§393 均無 .NET src 變更，故僅重測數字）→ App 1,377、.NET 7,756（乾淨 clone 7,751）、vitest 106 檔 752；**§394 11 專案合併覆蓋率 96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823），Storage 34,889/35,744（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；`docs/ACCESS-REDESIGN.md` 階段成果摘要數字更新；`AccessWindowContractTests` +1（共 31 條）；§395 門禁建置輸出驗證（`dotnet build` Release 到暫存目錄與正式 `src\HeliVMS.App\bin\Release\net10.0-windows\`，正式 `HeliVMS.App.dll`／`HeliVMS.App.exe` 更新為 2026/12/31 04:18:34；`HeliVMS.App.g.resources` 58 個 baml 含 `accesswindow.baml`／`accesstheme.baml`；STA harness 實建 `AccessWindow`：`navButtons=26 groupTitles=3 hintLen=28 hintTooltip=True theme=Access.DrawerCard`、點群組標題 `collapsedAfterClick=9`→再點 `collapsedAfterExpand=0`；`docs/ACCESS-REDESIGN.md` 新增 §12.3 建置驗證步驟與結果；`AccessWindowContractTests` +1（共 32 條））→ App 1,377、.NET 7,756（乾淨 clone 7,751）、vitest 106 檔 752；§395 無 src 變更、覆蓋率沿用 §394（96.2% 行／87.8% 分支）；§396 Web 門禁視覺重設計（`styles.css` 新增 `#panel-access` 深色主題區塊：色票 `--access-bg #0B1B2E`／`--access-panel #12233C`／`--access-accent #2660AA`／`--access-text #EBF3FF`／`--access-dim #8296B4`，導覽按鈕 active 與 `aria-pressed`、摺疊標題 `aria-expanded` ▸／▾、`:focus-visible` 2px `#4D9FFF` 焦點框、`.access-block` 卡片、表格 thead／tbody hover、輸入框與 `.btn-quiet`／`.danger` 樣式；新增 `app.accesstheme.test.js` +4，並比對桌面 `App.xaml` 的 Brand 色票）→ .NET 7,756（乾淨 clone 7,751）、vitest 107 檔 756；§396 無 .NET src 變更、覆蓋率沿用 §394（96.2% 行／87.8% 分支）；§397 Web 門禁頁面結構收尾（`index.html` 在 `.access-content` 內新增共用 `access-page-header`（`access-page-heading`＋`access-page-meta` aria-live）與 `access-page-grid` 包住 65 個 `.access-block`；`app.js` 新增 `syncAccessPageHeader(pageId)`（群組名取自左側欄分組標題、頁碼 `N / 26`）；`styles.css` 新增 `#panel-access .access-page-header`（sticky＋左側 3px 主色條）、`.access-page-grid`（`auto-fit minmax(420px, 1fr)`、900px 以下單欄）、`.access-block > h2` 區段標題、`.access-block > .row-form` 工具列；新增 `app.accesslayout.test.js` +4）→ .NET 7,756（乾淨 clone 7,751）、vitest 108 檔 760；§397 無 .NET src 變更、覆蓋率沿用 §394（96.2% 行／87.8% 分支）；§398 Web 門禁頁首 i18n 與單塊整列（`syncAccessPageHeader` 改用 `t(groupTitle.dataset.i18n)` 取目前語系群組名、無鍵時退回 `textContent`；`applyLocale` 內加 `syncAccessPageHeader(currentAccessPageId)` 讓語言切換即重繪；`syncAccessPageHeader` 計算該頁可見區塊數並 `grid.classList.toggle('is-single', visible.length === 1)`，CSS 加 `#panel-access .access-page-grid.is-single > .access-block:not([hidden]) { grid-column: 1 / -1; }`；新增 `app.accessheader.test.js` +4）→ .NET 7,756（乾淨 clone 7,751）、vitest 109 檔 764；§398 無 .NET src 變更、覆蓋率沿用 §394（96.2% 行／87.8% 分支）；§399 門禁收尾重測（11 專案全量回歸全綠：Alarms 689、Api 623、App 1,376、Devices 499、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,060 → .NET 7,755；加入本節契約測試後 App 1,377、.NET 7,756（乾淨 clone 7,751）、vitest 109 檔 764；**§399 11 專案合併覆蓋率 96.2% 行（65,256/67,814）／87.8% 分支（20,906/23,823），Storage 34,889/35,744（97.6%）／7,511/8,648（86.9%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；`docs/ACCESS-REDESIGN.md` 階段成果摘要數字校正為 §399；`bin\Release\net10.0-windows\HeliVMS.App.dll` 建置前時間戳（04:18:34）已比最新 App 原始碼（`AccessWindow.xaml` 04:17:28）新，本節仍重跑一次 Release 建置確認（incremental、0 warning／0 error，輸出 2026/12/31 05:02:03、大小不變 2,310,144／192,000 bytes）；`AccessWindowContractTests` +1（共 33 條））→ App 1,377、.NET 7,756（乾淨 clone 7,751）、vitest 109 檔 764；§400 門禁覆蓋率補強（8 個 Access*／Pongee* 檔補 19 條不需硬體的測試：PongeeIoOutputWriter +4／AccessDeniedNotifier +3／PongeeTcpTransport +2／AccessCardCsv +2／AccessCardFloor +2／AccessCoercion +2／AccessElevatorRelay +2／AccessConfigSnapshots +2；11 專案全量回歸全綠：Alarms 696、Api 623、App 1,377、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 794、Storage 2,070 → .NET 7,775；加入本節契約測試後 App 1,378、.NET 7,776（乾淨 clone 7,771）、vitest 109 檔 764；**§400 11 專案合併覆蓋率 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823），Storage 34,903/35,744（97.6%）／7,530/8,648（87.1%）、WebApi 8,650/8,944（96.7%）／2,100/2,440（86.1%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）**；Access*／Pongee* 範圍 82 檔 8,498/8,601（98.8%）／3,480/3,790（91.8%），PongeeIoOutputWriter／AccessDeniedNotifier／AccessCardCsv／AccessCardFloor／AccessCoercion／AccessElevatorRelay 行覆蓋 100%，PongeeTcpTransport 分支 32/32；`docs/ACCESS-REDESIGN.md` 階段成果摘要數字校正為 §400；`AccessWindowContractTests` +1（共 34 條）並更新舊覆蓋率字串）；§401 門禁入口修正（設定中心側欄「門禁」在 `OnNavChanged` 攔截並直接開啟新版 `AccessWindow`（26 頁／3 分組），以 `_lastSettingsNavIndex` 還原原本頁面；工具卡「門禁」沿用同一 `OpenAccessWindow()`；舊 `PageAccess` 降為新版標題列「進階設定」→`ShowLegacyAccessPage()`，心跳／解析器／攝影機綁定／自動開門等舊設定保留；`AccessWindow.OpenAdvancedSettings` 由 `OpenAccessWindow` 指派，`OnAdvancedSettingsClicked` 先 `Close()` 再轉入；三語新增 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip`；`AccessWindowContractTests` +3（共 37 條）並更新入口測試與新增 `門禁側欄入口修正與文件一致`，突變 3 處（側欄移除 `OpenAccessWindow()`、移除 `Close();`、QCV §401 標題改號）皆紅→還原→綠；App 1,381、.NET 7,779（乾淨 clone 7,774）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；建置 `HeliVMS.slnx` Release 成功）；§402 門禁視窗開啟修正（現場回報設定中心側欄點「門禁」沒反應；`%TEMP%\helivms-crash.log` 兩筆為 `AccessWindow.InitializeComponent()` 拋 `XamlParseException`「找不到名為 'Access.Bg' 的資源」——根 `<Window>` 屬性 `Background="{StaticResource Access.Bg}" Foreground="{StaticResource Access.Text}"` 在 `<Window.Resources>` 合併 `AccessTheme.xaml` 之前解析，例外被 `DispatcherUnhandledException` 設定 `Handled=true` 吞掉；改為 `{DynamicResource Access.Bg}`／`{DynamicResource Access.Text}`，內文 `StaticResource` 不動；`AccessWindowContractTests` +1（共 38 條）新增 `門禁視窗根元素不會在主題合併前解析靜態資源且文件一致`，突變 2 處（根元素改回 `StaticResource`、QCV §402 標題改號）皆紅→還原→綠；另以不預先合併主題的 STA harness 實建 `AccessWindow` 成功；App 1,382、.NET 7,780（乾淨 clone 7,775）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；建置 `HeliVMS.slnx` Release 成功）；§404 門禁視窗尺寸夾入工作區（現場回報高 DPI 小螢幕開啟門禁視窗超出畫面、標題列無法移回；螢幕 2256×1504 px／DPI 200%，實測 `SystemParameters.WorkArea` 為 1128×704 DIP，而 `AccessWindow.xaml` 固定 1280×820／Min 1080×640＋CenterOwner；新增純計算 `HeliVMS.Shared.WindowFitPlanner`（夾進工作區、最小尺寸同步縮小、置中、無效工作區 fail-open）與桌面 `HeliVMS.App.WindowFit.ClampToWorkArea(Window)`（先寫 Min 再寫寬高、`WindowStartupLocation=Manual`、讀 `SystemParameters.WorkArea`），`AccessWindow` 建構子在 `InitializeComponent()` 後呼叫；`WindowFitPlannerTests` +9、`AccessWindowContractTests` +1（共 39 條），突變 4 處（移除呼叫、移除 Manual、拿掉寬度夾限、QCV `## 404.` 改號）皆紅→還原→綠；STA harness 實建得 1128×704、Left/Top=0、Min 1080×640；App 1,383、Shared 803、.NET 7,790（乾淨 clone 7,785）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；建置 `HeliVMS.slnx` Release 成功）；§403 門禁視窗 UIAutomation 實機操作驗證與鍵盤修正（以 PowerShell UIAutomation 對執行中的 App 從設定中心側欄開新版 `AccessWindow`，逐一切 26 頁、抽屜開關、Esc／Enter、群組摺疊與導覽方向鍵；修正群組摺疊時上下鍵卡住，新增 `VisibleNavButtons()` 只巡覽可見按鈕；修正表格 Enter 被視窗快捷鍵搶走，`OnWindowKeyDown` 的 Enter 加 `&& !PageGrid.IsKeyboardFocusWithin`；`AccessWindowContractTests` 更新方向鍵契約並 +2（共 41 條），突變 3 處（移除表格 Enter 守衛、拿掉可見導覽過濾、QCV 403 標題改號）皆紅→還原→綠；App 1,391、Shared 803、.NET 7,798（乾淨 clone 7,793；§405／§406 地圖契約測試 +6、本節 +2）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；建置 `HeliVMS.slnx` Release 0 警告／0 錯誤）；§319 QctekPlaybackSession／QctekLiveSession 錯誤路徑補測（`FrameReader` 改 internal ＋ `HeliVMS.Qctek.csproj` 加 `InternalsVisibleTo HeliVMS.Qctek.Tests`；測試 +10：交棒殘餘命令、續讀無錨點／來源建不起來回 null、檔案不存在 GrownBytes 回 0、時戳清單比影格短往後推 33ms、背景預讀例外視為讀完、來源收尾例外吞掉、tmp 段長大但新內容未成形掛著等、只有參數集時對齊讀到段尾、LiveFrameQueue 溢位計數、PendingKeepAlives.TakeBroken）→ 11 專案全綠（Alarms 654／Api 595／App 1,305／Devices 499／Licensing 82／Media 218／Qctek 528／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,514、乾淨 clone 7,509；vitest 84 檔 686 不變）；**§319 11 專案合併覆蓋率 95.3% 行／86.4% 分支**（60,977/63,970、20,011/23,158），Qctek 3,266/3,589（91.0%）／1,924/2,241（85.9%）、`QctekLiveSession.cs` 500/693、`QctekPlaybackSession.cs` 428/430（僅剩 FileLength catch 2 行）；§318 桌面設定中心匯出開關與 Qctek 通道測試（`SettingsWindow` 一般頁新增「匯出設定」`ExportCommentHeaderCheck`／`ExportFilenameTimestampCheck` 寫同一組 `export.comment_header`／`export.filename_timestamp`、`ReloadExportPreferences`／`OnApplyExportPreferencesClicked`、6 個三語系字串；Qctek 測試 +5：QctekLiveSession 非 NetworkStream 例外／非 keepalive 重新同步／對端關閉收尾，QctekPlaybackSession 非 NetworkStream 例外／未知命令與讀不懂 SEEKFILE 忽略續用；契約測試 App +4、Qctek +5）→ 11 專案全綠（Alarms 654／Api 595／App 1,305／Devices 499／Licensing 82／Media 218／Qctek 518／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,504、乾淨 clone 7,499；vitest 84 檔 686 不變）；**§318 11 專案合併覆蓋率 95.3% 行／86.3% 分支**（60,950/63,970、19,990/23,158），Qctek 3,237/3,589（90.2%）／1,906/2,241（85.1%）、`QctekLiveSession.cs` 490/693、`QctekPlaybackSession.cs` 409/430、Storage 32,247/33,062（97.5%）／7,026/8,099（86.8%）、`I18n.cs` 12,407/12,408；§317 時間炸彈測試修正與 11 專案合併覆蓋率重測（`AccessVisitorApiTests.Now`／`AccessVisitorReservationApiTests.Now` 改相對現在整秒 -5 分鐘、`AccessConfigAutoBackupMonitorTests` 手動快照改用 Monitor 固定時鐘 `nowUtc: Now.AddMinutes(-3/-2)`、`AccessConfigBackupRepositoryTests` 卡片到期改 `UtcNow.AddYears(1)`、`AccessApiRemainingBranchTests` 卡片起迄改相對日期）→ 11 專案全綠（Alarms 654／Api 595／App 1,301／Devices 499／Licensing 82／Media 218／Qctek 513／Recording 634／Rtc 173／Shared 794／Storage 2,032，.NET 7,495、乾淨 clone 7,490；vitest 84 檔 686 不變）；**§317 11 專案合併覆蓋率 95.3% 行／86.3% 分支**（60,916/63,952、19,984/23,158；§301 為 95.2%／86.3%，60,891/63,934、19,972/23,152），Storage 32,229/33,044（97.5%）／7,026/8,099（86.8%），WebApi 7,518/7,804（96.3%）／1,995/2,320（86.0%），`I18n.cs` 12,389/12,390、`ApiEndpoints.cs` 5,898/5,984；§316 匯出開關接進後端（新增 `export.comment_header`／`export.filename_timestamp` 設定鍵，`ExportPreferences` 共用；`/api/config` 回應／PUT 加 `exportCommentHeader`／`exportFilenameTimestamp`；Web 兩個開關讀寫後端並保留 localStorage 快取；桌面 AuditLogWindow／EventCenterWindow／ReportsWindow 與 `--events-export` CSV 匯出吃兩個開關；schema 維持 v88 無 DDL、`SettingsBackupService.ExportTables` 已含 `app_settings` 新鍵隨備份走）、契約測試 .NET +11（Storage +6／Api +2／App +3）與 vitest +1 檔 +3）→ .NET 7,484 → 7,495（乾淨 clone 7,490）、vitest 83 檔 683 → 84 檔 686；本輪僅跑受影響三專案（Storage／Api／App），合併覆蓋率於 §317 重測（95.3% 行 60,916/63,952／86.3% 分支 19,984/23,158）；§315 匯出開關套到剩餘匯出（`stampedFileName` 套用於每日報表檔名與設定備份 JSON 檔名；稽核／卡片／異常／報表／合併查詢／進出／維護／訪客 CSV 已於 §313／§314 覆蓋；桌面端 CSV 匯出維持自有實作、不連 Web localStorage，本輪只做 Web；後端無匯出偏好設定鍵，兩個開關僅存 localStorage）、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 82 檔 680 → 83 檔 683；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§314 匯出檔名時間戳開關（`#settings-export-stamp`、localStorage `helivms.export.timestamp`、`exportStampEnabled`／`setExportStamp`／`renderExportStampState`／`stampedCsvName`、`exportFileName` 與其餘 CSV 檔名受開關控制、`applyLocale` 即時重繪兩個匯出狀態）、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 81 檔 677 → 82 檔 680；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§313 CSV 首行註解開關套用到其餘 CSV 匯出（`withCsvComment` 套用於稽核／卡片／異常偵測／報表／合併查詢／進出報表／資料庫維護／訪客）＋設定中心「匯出設定」區塊（`#settings-export` 顯示目前狀態、勾選方塊同步 localStorage）、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 80 檔 674 → 81 檔 677；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§312 CSV 首行註解可選（`#access-events-comment`／`#events-comment` 核取方塊、狀態記在 localStorage `helivms.export.comment`、關閉時匯出不加首行且欄位列仍為第一列、開啟時內容不變）、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 79 檔 671 → 80 檔 674；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§311 CSV 首行註解 RFC 4180 跳脫（`csvConditionsLine` 整行套 `csvField()`，含逗號／引號／換行一律正確；無條件時仍輸出首行，表頭欄位不變）、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 78 檔 668 → 79 檔 671；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§310 CSV 首行深連結 URL 與匯出時間（`csvConditionsLine(params, exportedAt)` 固定寫「# 條件：… · 連結：… · 匯出時間：…」、兩支匯出都傳入 `formatAuditTime(new Date().toISOString())`）、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 77 檔 665 → 78 檔 668；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§309 CSV 首行條件註解與帶時間戳的匯出（`csvConditionsLine` 首行 `# 條件：…`、`exportTimestamp` 檔名時間戳、匯出時複製深連結並在訊息列提示、`copyDeepLink` 改回傳是否成功）、契約測試 vitest +1 檔 +4）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 76 檔 661 → 77 檔 665；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§308 深連結條件摘要匯出與門禁條件列複製連結（刷卡記錄／事件中心 CSV 檔名帶條件摘要、事件中心結果 CSV 匯出、`copyDeepLink` 共用與門禁條件列複製按鈕）、契約測試 vitest +1 檔 +4）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 75 檔 657 → 76 檔 661；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§307 事件中心搜尋表單深連結（`#events?source=access&q=…&from=…&to=…`、開頁帶入並查詢、表單條件寫回 hash、條件列顯示與複製連結／一鍵清除、刷卡記錄深連結條件在事件中心頁也看得到）、契約測試 vitest +1 檔 +4）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 74 檔 653 → 75 檔 657；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§306 門禁頁常用篩選深連結（事件中心 source=access 帶入刷卡記錄、卡片搜尋 q、異常偵測 days、深連結條件列與一鍵清除、表單條件寫回 hash）、契約測試 vitest +1 檔 +5）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 73 檔 648 → 74 檔 653；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§305 事件中心刷卡紀錄跳門禁深連結（帶 from／to／card 篩選）、pushState／popstate／hashchange 前進後退、刷卡記錄表單套用深連結條件與 door 選項延後套用、契約測試 vitest +1 檔 +3）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 72 檔 645 → 73 檔 648；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§304 門禁深連結（URL hash `#access/<page>`、重新載入／hashchange 自動切換頁面、契約測試 vitest +1）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 72 檔 644 → 72 檔 645；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§303 門禁面板左側導覽（3 類分組／19 個頁面、55 個既有區塊依頁隱藏、新增導覽切換與雙語鍵、契約測試 vitest +1 檔 +2）→ .NET 維持 7,484（乾淨 clone 7,479）、vitest 71 檔 642 → 72 檔 644；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152；§302 語言切換 ToolTip 重繪回歸（`OnLangChanged` 先 `SetLang` 再 `ApplyI18n`→`ApplyFormatHints`、三語系實際字串）、Web／桌面提示字串一致、桌面帳號建立／停用／解鎖／刪除與最後管理員保護契約 → .NET 7,484（乾淨 clone 7,479；App 1,298、vitest 71 檔 642 不變；合併覆蓋率不變 95.2% 行 60,891/63,934／86.3% 分支 19,972/23,152）；§301 桌面設定中心自由欄位格式提示（URL／主機／路徑 ToolTip 與 Web 同步、三語系字串、契約 2 條）→ .NET 7,480（乾淨 clone 7,475；App 1,294、vitest 71 檔 642 不變；App Release 建置 0 警告 0 錯誤）；§301 11 專案合併覆蓋率 **95.2% 行／86.3% 分支**（60,891/63,934、19,972/23,152；§296 為 60,877/63,916、19,966/23,140），Storage 32,211/33,032（97.5%）／7,015/8,093（86.7%），`I18n.cs` 12,394/12,399（§317 重測：95.3%／86.3%，60,916/63,952、19,984/23,158；Storage 32,229/33,044、7,026/8,099；`I18n.cs` 12,389/12,390）；§300 設定中心自由欄位格式提示與前端驗證契約（URL 限 http/https、路徑限絕對路徑、placeholder／title 提示、雙語 i18n）＋ Web 表單失敗保留輸入回歸 → .NET 維持 7,478（乾淨 clone 7,473；App 1,292 不變）、vitest 70 檔 639 → 71 檔 642；合併覆蓋率不變 95.2% 行／86.3% 分支（本輪僅 Web UI／JS 與契約測試）；§299 設定中心其餘持久化表單 round-trip 契約（Web 告警規則／巡邏／分享／備份／認證提供者／法務保留／排程／遮蔽／中央節點 9 表單、桌面通知／規則／分享／備份／異地／儲存／認證／中繼資料表單）＋ `scripts/test-each.py` 納入 `HeliVMS.App` Release 建置檢查 → .NET 7,478（乾淨 clone 7,473；App 1,292、vitest 70 檔 639 全綠；App Release 建置 0 警告 0 錯誤；合併覆蓋率不變 95.2% 行／86.3% 分支）；§298 設定中心下拉 round-trip 回歸與剩餘自動欄位盤點（Web 選值→PUT→reload 同欄位契約、桌面 ComboBox 載入／存檔同一 .Text 契約、桌面再補 5 個時間／數字欄位；App 建置 0 警告 0 錯誤）→ .NET 7,475（乾淨 clone 7,470；App 1,289、vitest 69 檔 637 全綠；合併覆蓋率不變 95.2% 行／86.3% 分支，本輪僅 App／Web UI 與契約測試）；§297 設定中心全面下拉化（Web 設定中心全部子分頁可枚舉欄位改 list+datalist、桌面 SettingsWindow 全部可枚舉欄位移可編輯 ComboBox，契約測試 .NET +2、vitest +1 檔 +2）→ .NET 7,474（乾淨 clone 7,469；App 1,288、vitest 69 檔 636 全綠；合併覆蓋率不變 95.2% 行／86.3% 分支，本輪僅 App／Web UI 變更）；§296 後 Api +12、Devices +8 → 7,472（乾淨 clone 7,467；Api 593、Devices 499 全綠；Recording 634、Storage 2,026、App 1,286、Media 218、Alarms 654、Licensing 82、Qctek 513、Rtc 173、Shared 794 未動；無程式變更；vitest 68 檔 634 不變）；§296 11 專案合併覆蓋率 **95.2% 行／86.3% 分支**（60,877/63,916、19,966/23,140；§295 為 95.0%／85.7%，60,709/63,916、19,830/23,140），WebApi 96.3%／86.0%（§295 94.8%／81.8%）、Devices 92.0%／86.5%（§295 90.5%／84.7%）；§296 `ApiEndpoints.cs` 行 5,892/5,978（98.6%）／分支 1,407/1,629（86.4%）（§295 為 96.6%／80.4%）、`OnvifDeviceService.cs` 行 951/974（97.6%）／分支 450/516（87.2%）（§295 為 92.4%／80.8%）；§290 11 專案合併覆蓋率 **94.5% 行／85.2% 分支**（60,364/63,888、19,709/23,142；§285 為 94.3%／85.1%）；§285 全量回歸（`test-each.py` 同輪收覆蓋率）11 專案全過、0 紅：Alarms 637／Api 569／App 1,275／Devices 487／Licensing 82／Media 208／Qctek 513／Recording 606／Rtc 173／Shared 794／Storage 2,019，合計 **7,363**，vitest 64 檔 624 全過（注意：Api 含本機未追蹤的 `QctekBackupSystemApiTests.cs` 5 條，乾淨 clone 少 5，見規格 §285.4）；§285 11 專案合併覆蓋率 **94.3% 行／85.1% 分支**（59,813/63,397、19,610/23,046）；§279 全量回歸 7,306、vitest 59 檔 614；§279 合併覆蓋率 94.3%／85.0%（58,730/62,305、19,309/22,710）；§271 全量回歸 7,225、vitest 51 檔 598；歷史：2026-12-27 §252／§253 全量回歸 7,014 全過、0 已知紅，§255→7,035、§256→7,049、§258→7,055、§259→7,138、§260→7,143／vitest 586、§261→7,146，覆蓋率見規格 §254–§258；歷史：§216 當時 6,460 通過＋2 條本機已知紅〔`SolutionCoverageTests` 未追蹤 `Tools/`、Recording 本機 ffmpeg 環境〕，排除 `SolutionCoverageTests` 為 6,459；§198 全量回歸當時為 6,460 通過／6,459，之後 §199–§215 全為 Web 變更（.NET 總數不變、vitest 491→543）；§217 補 11 條 .NET 測試（6,462→6,473，已知紅 2→1，覆蓋率見規格 §217）；§218 再補 15 條（6,473→6,488，Recording 覆蓋率 79.8%）；§219 補 35 條 QCTek 測試並修掉 Start/Stop 競態（6,488→6,523，Qctek 88.2%）；§220 補 13 條授權錯誤路徑測試（6,523→6,536，Licensing 94.4%）；§221 補 8 條媒體探測失敗路徑與音訊接收器守門（6,536→6,544，Media 89.7%）；§222 補 17 條 AI 併發／模型尋找／快照寫入失敗路徑（6,544→6,561，Alarms 90.1%）；§223 補 11 條 ONVIF PTZ 守門／既有主機／強摘要（6,561→6,572，Devices 91.1%）；§224 補 4 條 RTP ingest 回呼韌性／WHEP payload type（6,572→6,576，Rtc 90.9%）；§225 補 8 條本機位址／關機看門狗／智慧警報重設／共用資料契約（6,576→6,584，Shared 92.6%）；§226 補 5 條暫存段救援與麥克風清單測試並修掉「讀不到＝壞檔」的資料遺失缺陷（6,584→6,589，Recording 80.5%）；§227 補 3 條磁碟壓力汰除出錯退路與封包時刻探測失敗（6,589→6,592，Recording 81.0%）；§228 補 5 條手動收檔與關鍵影格探測失敗（6,592→6,597，Recording 81.4%）；§229 補 2 條小時合併探測失敗／孤兒檔刪不掉（6,597→6,599，Recording 81.5%）；§230 補 3 條小時合併輸入長度探測失敗與匯出佇列建構子（6,599→6,602，Recording 81.7%）；§231 補 5 條 QCTek Annex-B 存取單元分組邊界（6,602→6,607，Qctek 88.6%）；§232 補 4 條 InitialReadGate 連線第一包閘門（6,607→6,611，InitialReadGate 100%）；§233 補 9 條 QctekPtzWire PTZ 分幀與 EOF 殘尾（6,611→6,620，Qctek 88.7%）；§234 補 10 條 PTZ 控制器邊界與向量表（6,620→6,630，Qctek 89.3%）；§235 補 11 條 NEMO 伺服器生命週期與探測請求判斷（6,630→6,641，Qctek 89.6%）；§236 補 3 條 PTZ 連線迴圈結束路徑（6,641→6,644，Qctek 89.8%）；§237 星期遮罩呈現（`WeekdayMask`＋API `Days`/`DaysText`＋Web／桌面同一套文字與預設鈕，6,644→6,658、vitest 543→546）；§238 門禁 Pongee 第二波開工：讀卡機參數資料層／API／UI（schema v74，6,658→6,678、vitest 546→549）；§239 門禁序列埠支援（RS-232／RS-422／RS-485／COM，schema v75，6,678→6,714、vitest 549→552，Devices +14／Storage +12／Api +7／App +3，實機 COM 待硬體）；§240 門禁門密碼 DoorKey Pincode1..8（schema v76，6,714→6,739、vitest 552→555，Storage +18／Api +4／App +3，存 DB＋顯示＋全部清除，下發待實機封包）；§241 門禁定時切換讀卡模式 SwitchCard（schema v77，6,739→6,771、vitest 555→558，Storage +25／Api +4／App +3，存 DB＋顯示＋CRUD，下發待實機封包）；§242 門禁人員基本資料與部門 Employee／Department（schema v78，6,771→6,797、vitest 558→561，Storage +18／Api +5／App +3，存 DB＋顯示＋CRUD，下發待實機封包）；§243 門禁告警時區 AlarmTZ／FrmAlarmTimer（schema v79，6,797→6,821、vitest 561→564，Storage +17／Api +4／App +3，存 DB＋顯示＋CRUD，下發待實機封包）；§244 門禁個人門禁對應 Person（schema v80，6,821→6,845、vitest 564→567，Storage +17／Api +4／App +3，存 DB＋顯示＋CRUD＋本機全部清除，下發待實機封包）；§245 門禁區段卡號 BlockID／SetBlockCardNo（schema v81，6,845→6,867、vitest 567→570，Storage +15／Api +4／App +3，存 DB＋顯示＋CRUD，下發待實機封包）；§246 門禁查詢卡機可通行卡 frmInquireReader（唯讀查詢、schema 維持 v81，6,867→6,885、vitest 570→573，Storage +11／Api +4／App +3）；§247 門禁資料庫維護 frmDatabase（本機 DB 動作、schema 維持 v81，6,885→6,902、vitest 573→576，Storage +10／Api +4／App +3）；§248 門禁電梯／樓層控制 Elevator／RelayDefine／Door.EID（schema v82，6,902→6,927、vitest 576→579，Storage +18／Api +4／App +3，存 DB＋顯示＋CRUD＋綁定，下發待實機封包）；§249 門禁自動班別 AutoClass（schema v83，6,927→6,956、vitest 579→582，Storage +22／Api +4／App +3，存 DB＋顯示＋CRUD，下發待實機封包）；§250 門禁第二波覆蓋率量測與補強（Storage 新檔全 100%、`DatabaseMaintenanceRepository` 94.1→100%、`PongeeSerialTransport` 85.4→95.1%、`OpenDoorAsync` 86.1→100%，6,956→6,969，Storage +4／Devices +9）；§251 門禁 C 組協定命令封包建構器與回應解析（12 命令＋PCP832 開通道＋`TryParseWire`，純函式不下發，Devices +45）；§252 §218–§251 後全量回歸（`test-each.py`＋vitest，實測 **7,013**＝7,012 通過＋1 已知紅 `SolutionCoverageTests`、vitest 45 檔 582 全過；校正 §238–§251 逐節累加多 1 的漂移，基線以本節為準）；§253 修掉本機已知紅 `SolutionCoverageTests`（本機殘留 `Tools/授權/`、`Assets/Vnc/` 入 `.gitignore`＋契約測試 `LocalOnlyExemptPrefixes` 對帳，7,013→7,014、**0 已知紅**）；§252 重跑全量回歸 **7,014 全過、0 紅**（`test-each.py` total=11 failed=0、vitest 45 檔 582 全過）；§254 11 專案合併覆蓋率 **93.5% 行／84.2% 分支**（55,226/59,070、18,179/21,601；§153 基線 92.2%／82.7%）；§255 §254.3 最低清單補強（`SegmentReconcileService` 24→88.2%、`DiskHealthReader` 4→45.8%、`OrphanProcessCleanup` 13→42.4%、`RedactionService` 19→98.3%、`DewarpService` 20→78.4%，7,014→7,035，Shared +5／Api +4／Storage +2／Recording +10；合併覆蓋率更新為 **93.9% 行／84.5% 分支**）；§256 §255.3 剩餘不需硬體者再補（`DewarpService.RenderPreview` 加 `IProcessFactory` 多載、`AccountSessionStore` 注入 `TimeProvider` 測過期／撤銷／清除門檻、`OnnxRuntimeCpuEngine` 測建構子失敗與 `Prepare` 前處理；`AccountSessionStore` 74→100%、`DewarpService` 78.4→95.0%、`OnnxRuntimeCpuEngine` 0→31.1%，7,035→7,049，Recording +2／Api +7／Alarms +5；合併覆蓋率更新為 **94.0% 行／84.6% 分支**，並修正合併方法排除舊版建置報告的位移幽靈行、Shared 分母 3,479→3,459）；§258 補 `AccessCardExpiryMonitor`／`AccessAutoOpenMonitor` 計時器生命週期、例外與日誌路徑（兩檔 74→100%，7,049→7,055，Alarms +6；合併覆蓋率更新為 **94.1% 行／84.7% 分支**）；§193 全量回歸當時為 6,448 通過／6,447；§188 全量回歸當時為 6,432 通過／6,431；§185 全量回歸當時為 6,429 通過／6,428；§182 全量回歸當時為 6,419 通過／6,418；§177 全量回歸當時為 6,410 通過／6,409；含門禁 §81–§124 的 1,000+ 條與設定中心／主視窗導覽契約 §126–§127、Web id 與 i18n 鍵守衛 §128–§129、WPF 多語系棘輪對帳 §131、未完成標記棘輪 §134、Qctek 並行審查 §135、其他模組並行審查 §136、WebApi／Alarms／App 並行審查 §137、門禁 API 安全審查 §138、其他 API 安全審查 §139、API 字串長度上限 §140、編譯警告棘輪 §142、Web 前端審查 §143、WPF 非同步審查 §144、SQLite 查詢效能 §145、門的開門時間 §146、開門時間接 DO 橋接 §147、開門回應帶回開門時間 §148、403 權限訊息 §149、剩餘輪詢可讀錯誤 §150、全量回歸 §151、測試覆蓋率量測與補強 §153、門禁心跳 §154、門禁心跳事件與通知 §155、門禁事件保留期 §156、刷卡事件連動錄影 §157、門禁頁心跳輪詢與門檻 §158、一週時段查詢 §159、多門互鎖 §160、刷卡機對時 §161、互鎖門組 UI §162、刷卡記錄查詢 §163、卡號編輯 §164、卡片到期提醒 §165、自動開門排程 §166、消防／緊急全開 §167、全量回歸 §168、Web 緊急全開區塊 §169、時段／時段群組刪除 §170、卡號批次匯入／匯出 §171、刷卡被拒通知 §172、門禁事件標籤與篩選 §173、一進一出／重複讀卡 §174、效能審查 §175、效能優化第二輪 §176、全量回歸 §177、門禁總覽／互鎖狀態 §178、進出報表／考勤 §179、依卡彙總與 CSV §180、遠端開門原因 §181、全量回歸 §182、卡片批次動作 §183、定期自動對時與偏差告警 §184、全量回歸 §185、門禁統計圖表 §186、即時門禁事件推播 §187、全量回歸 §188、桌面門禁頁對稱補齊 §189、桌面刷卡記錄子頁 §190、桌面卡片批次操作 §191、桌面進出報表子頁 §192、全量回歸 §193、桌面門禁總覽 §194、門禁頁自動刷新 §195、桌面刷卡記錄即時更新 §196、桌面門禁統計圖表 §197、全量回歸 §198、Web 帳號管理 §199、Web 稽核日誌 §200、Web 警報規則 §201、Web 維護（保留清理／備份） §202、Web 報表（通知紀錄／每日報表） §203、Web 分享連結 §204、Web 法務保留 §205、Web 巡邏 §206、Web 證據中心 §207、Web 認證提供者 §208、Web POS 對帳 §209、Web 偵測紀錄 §210、Web 錄影排程 §211、Web 遮蔽區域 §212、Web 異地複寫 §213、Web 智慧牆看板 §214、Web 中央節點 §215、第二輪盤點收尾與全量回歸 §216、測試品質與覆蓋率 §217、覆蓋率第二輪留存清理與小時合併開關 §218、覆蓋率第三輪 QCTek §219、覆蓋率第四輪授權錯誤路徑 §220、覆蓋率第五輪媒體探測失敗路徑 §221、覆蓋率第六輪 AI 併發與快照失敗路徑 §222、覆蓋率第七輪 ONVIF PTZ 與強摘要 §223、覆蓋率第八輪 RTP ingest 回呼韌性 §224、覆蓋率第九輪本機位址與關機看門狗 §225、覆蓋率第十輪暫存段救援 §226、覆蓋率第十一輪壓力汰除出錯退路 §227、覆蓋率第十二輪手動收檔與關鍵影格 §228、覆蓋率第十三輪小時合併失敗分支 §229、覆蓋率第十四輪小時合併輸入探測 §230、覆蓋率第十五輪 QCTek Annex-B 分組 §231、覆蓋率第十六輪 InitialReadGate §232、覆蓋率第十七輪 PTZ raw 分幀 §233、覆蓋率第十八輪 PTZ 控制器邊界 §234、覆蓋率第十九輪 NEMO 伺服器生命週期 §235、覆蓋率第二十輪 PTZ 連線結束路徑 §236、星期遮罩呈現 §237、門禁讀卡機參數 §238、門禁序列埠 §239、門密碼 §240、定時切換讀卡模式 §241、人員與部門 §242、告警時區 §243、個人門禁對應 §244、區段卡號 §245、查詢可通行卡 §246、資料庫維護 §247、電梯／樓層 §248、自動班別 §249、門禁第二波覆蓋率 §250、協定封包建構器 §251、全量回歸 §252／§253、11 專案覆蓋率總表 §254、覆蓋率補強 §255／§256、文件一致性巡檢 §257、監控器覆蓋率 §258、控制器管理命令下發 §259、命令面板與下發開關 §260、B10 命令封包再核對 §261、門禁實機驗收清單 §262、Acs.exe 封包反組譯工作單 §263、第二輪反組譯 §264、§265 全量回歸、frmAdvanced 六項表單與合併查詢 §266、報表自訂與門禁設定整組備份 §267、備份匯入衝突策略與自動快照回滾 §268、自動備份排程 §269、備份失敗事件通知與快照差異比對 §270、§271 全量回歸、回滾前差異確認與快照保留天數 §272、備份管理面板 §273、樓層權限矩陣 §274、樓層權限接進模擬判定 §275、樓層群組↔樓層對應與刷卡樓層檢查 §276、異常刷卡偵測 §277、異常偵測排程 §278、§279 全量回歸與覆蓋率重測、監看器覆蓋補強與反脅迫脅迫碼 §280、訪客／臨時卡管理 §281、訪客到期巡檢與簽到簽離事件 §282、訪客卡可通行門自動綁定 §283、訪客清單狀態／事件篩選／過期記錄保留清理 §284、§285 全量回歸與覆蓋率重測、訪客預約 §286、訪客預約逾時自動取消與舊預約清理 §287），涵蓋授權/排程/配額/Storage repository/授權簽章重驗/閘門契約/中介軟體順序；Media 管道、SQLite WAL、WHEP 真實 SDP/ICE/DTLS、排程錄影啟停決策、留存清理皆有測試；§407 地圖卡機圖釘資料庫約束升級（舊 `map_devices` CHECK 只允許 `camera`／`io`，`SqliteStore.Initialize` 無條件呼叫 `EnsureMapDevicesSchema`，交易內重建表以允許 `camera`／`io`／`di`／`do`／`door` 並保留既有圖釘與 id；`MapRepositoryTests` +2（新庫 door、舊 CHECK 升級保留資料），Storage 2,072 全綠、App 1,391 全綠、Shared 803 全綠；.NET 7,800（乾淨 clone 7,795）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；突變 3 處（移除 EnsureMapDevicesSchema 呼叫、重建 CHECK 拿掉 door、只檢查 camera／io）皆紅→還原→綠；建置 `HeliVMS.slnx` Release 0 警告／0 錯誤）；§408 地圖圖釘套用 QCV8001 EMap 圖示（從 `C:\QCTek\QCV8001\images1\EMap\obj` 複製 7 個 28×28 透明 PNG 到 `Assets/Map/`：camera normal／alarm、door normal／granted／denied、DI、DO；csproj 加 `Assets\Map\**\*`；新增 `MapPinIcons` 以 `ImageBrush` 快取、缺檔回 null；`MapWindow` 攝影機／IO／卡機圖釘與 `RefreshDoorPins`、`MapEditorWindow` 圖釘與圖層篩選改用圖示，Tag `md:{id}:{kind}`＋`TryParsePinTag`；`MapDoorPinContractTests` +1（共 5 條），App 1,392、Shared 803、Storage 2,072、.NET 7,801（乾淨 clone 7,796）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；突變 3 處（CreateCameraPin 拿掉 MapPinIcons.Brush、csproj 移除 Assets\Map、OnLayerFilterChanged 不呼叫 TryParsePinTag）皆紅→還原→綠；建置 `HeliVMS.slnx` Release 0 警告／0 錯誤）；§409 地圖卡機圖釘與攝影機連動（`MapWindow.OnDoorPinClick` 讀 `AccessDoor.CameraChannelId` 呼叫 `LiveWindow.ShowFor`，未綁定顯示 `Map.DoorNoCamera`；右鍵新增 `Map.DoorReplayRecent` → `ReplayLatestDoorEvent` 查最新 `DoorEventQuery(DoorId: doorId, Limit: 1)` 以 `latest.OccurredAtUtc` 開 `PlaybackWindow`，無紀錄／未綁攝影機各有提示；`I18n` 三語 +8 鍵並更新 `Map.DoorTip`；`MapDoorPinContractTests` +1（共 6 條），突變 3 處（拿掉 LiveWindow.ShowFor、右鍵換舊鍵、回放改 DateTime.UtcNow）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,393 全綠、Shared 803 全綠、Storage 2,072 全綠；.NET 7,802（乾淨 clone 7,797）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§410 進階設定按鈕修正（`AccessWindow.OnAdvancedSettingsClicked` 關窗後以 `Dispatcher.BeginInvoke(new Action(open), DispatcherPriority.ApplicationIdle)` 切舊版頁；`SettingsWindow.ShowLegacyAccessPage` 直接 `ShowAccessSubPage(1)` 卡機子頁、`SettingsContentScroll?.ScrollToVerticalOffset(0)`、`Show()`／暫時 `Topmost`／`Activate()`／`Focus()`；`AccessWindowContractTests` 更新 4 條斷言，突變 3 處（同步 open、ShowAccessSubPage(0)、移除捲回頂端）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、UIA 實測點擊後 AccessDoorCameraCombo／AccessDoorList 立即可見、App 1,393 全綠、Shared 803、Storage 2,072；.NET 7,802（乾淨 clone 7,797）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§411 移除舊版門禁介面並補齊卡機表單（`AccessWindow` 拿掉「進階設定」按鈕、`OpenAdvancedSettings`／`OnAdvancedSettingsClicked`；`SettingsWindow.OpenAccessWindow` 改 `new AccessWindow(_store)`、移除 `ShowLegacyAccessPage`；新版卡機管理抽屜補上攝影機綁定、開門秒數、比對旗標、時段／不管制／自動開門群組、一進一出與重複讀卡間隔，新增／更新與選列接上 `AccessDoorRepository.Add/Update`；`AccessWindowContractTests` 更新 3 條測試；Release 建置 0 警告／0 錯誤、App 1,393 全綠、Shared 803、Storage 2,072；.NET 7,802（乾淨 clone 7,797）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§412 地圖卡機圖釘刷卡閃爍與資訊徽章（`MapWindow` 新增 `_doorFlashTimer`／`FlashDoorPin`／`OnDoorFlashTick`／`StopDoorFlash`，`RefreshDoorPins` 以 `latest.OccurredAtUtc > previous` 判斷新事件，白框＋`ScaleTransform(1.35, 1.35)` 閃爍；`PinView` 加 `Badge`／`BadgeText`，`CreateDoorPin` 建立徽章、`LoadPins` 加入畫布、`LayoutPins` 定位圖釘右側，徽章顯示卡機名稱／最後刷卡時間／卡號（放行綠／拒絕紅，無紀錄 Collapsed）；`I18n` 新增 `Map.DoorBadge` 三語；`MapDoorPinContractTests` +1（共 7 條），突變 3 處（移除 FlashDoorPin、徽章保持 Collapsed、閃爍不白框不放大）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,394 全綠、Shared 803、Storage 2,072；.NET 7,803（乾淨 clone 7,798）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§413 進出紀錄視窗強化（`MapWindow.ShowDoorRecords` 加卡號／放行拒絕／日期範圍篩選、`BuildDoorRecordsCsv` 五欄 CSV（UTF-8 BOM、`access.eventsComment` 首行註解）、`OpenDoorRecord` 雙擊 2 分鐘內 `LiveWindow.ShowFor` 否則以事件時間開 `PlaybackWindow`；`I18n` 新增 15 鍵三語；`MapDoorPinContractTests` +1（共 8 條），突變 3 處（忽略卡號篩選、CSV 去 BOM、忽略註解開關）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,395 全綠、Shared 803、Storage 2,072；.NET 7,804（乾淨 clone 7,799）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§414 卡機離線／心跳標記（`MapWindow` 新增 `_accessHeartbeats`／`_doorOffline` 與 `PinView.OfflineMark`；`CreateDoorPin` 建立 ⚠ 標記；`RefreshDoorPins` 以 `AccessHeartbeatKind.Door` 查心跳，`heartbeat is { Online: false }` 時半透明 0.45＋⚠＋灰框、tooltip 追加 `Map.DoorOfflineTip`、首次離線在 `MapStatusText` 顯示 `Map.DoorOfflineStatus`，心跳 null 維持正常；`I18n` 新增 `Map.DoorOfflineTip`／`Map.DoorOfflineStatus` 三語；`MapDoorPinContractTests` +1（共 9 條），突變 3 處（離線判斷改 heartbeat is not null、移除 ⚠、狀態列改 Map.DoorNoCamera）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,396 全綠、Shared 803、Storage 2,072；.NET 7,805（乾淨 clone 7,800）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§415 區域全開（`MapWindow.xaml` 新增 `MapRegionOpenButton`；`MapWindow.xaml.cs` 新增 `PinView.SelectRing`／`_selectedDoorIds`、Ctrl 點選切換、Shift／Ctrl 框選與 `SelectDoorsInMarquee`、`UpdateDoorSelectionVisuals`、`OnRegionOpenClicked` 二次確認後逐台 `PongeeAccessHost.OpenDoorAsync`、狀態列 `Map.RegionResult` 與失敗原因；`I18n` 新增 7 個 `Map.Region*` 三語鍵；`MapDoorPinContractTests` +1（共 10 條），突變 3 處（停用 Ctrl 選取、略過確認、不呼叫 OpenDoorAsync）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,397 全綠、Shared 803、Storage 2,072；.NET 7,806（乾淨 clone 7,801）、vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）））；§416 全量回歸與覆蓋率重測（11 專案全綠、0 紅：Alarms 696／Api 623／App 1,397／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 803／Storage 2,072 → .NET 7,806；乾淨 clone 7,801；vitest 109 檔 764；合併覆蓋率重測 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；`AccessWindowContractTests` +1（`門禁全量回歸與覆蓋率重測數字一致`，共 42 條）→ App 1,398、.NET 7,807（乾淨 clone 7,802）；`docs/ACCESS-REDESIGN.md` 補 §406–§415 地圖卡機成果摘要、`docs/PERFORMANCE-BASELINE.md` 記 §416 基準狀態；App Release 重新建置並重啟；§417 門禁視窗預設全畫面、單一實例與進階設定復原（`AccessWindow.xaml` 根元素加 `WindowStyle="None"`／`ResizeMode="NoResize"`、頂列新增 `FullScreenButton` 並復原 `AdvancedSettingsButton`；`AccessWindow.xaml.cs` 建構子在 `WindowFit.ClampToWorkArea(this)` 後 `SetFullScreen(true)`（`WindowStyle.None`＋`ResizeMode.NoResize`＋先 `Normal` 再 `Maximized`，離開還原 `SingleBorderWindow`／`CanResize`）、`OnFullScreenClicked`、`UpdateFullScreenButton()` 沿用 `Main.ExitFullScreen`／`Main.FullScreen`、復原 `OpenAdvancedSettings` 與 `OnAdvancedSettingsClicked`；`SettingsWindow.xaml.cs` 新增 `_accessWindow` 單一實例（重複點擊只 `Activate()`／`Focus()`，`Closed` 清欄位）並復原 `ShowLegacyAccessPage()` 與 `OpenAdvancedSettings = ShowLegacyAccessPage`；`AccessWindowContractTests` +1（`門禁視窗預設全畫面且重複點擊只開一個視窗`，共 43 條）並更新 3 條既有斷言，突變 3 處（移除 `SetFullScreen(true)`、拿掉單一實例早退、拿掉 `AdvancedSettingsButton`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,399 全綠、Shared 803、Storage 2,072；.NET 7,808（乾淨 clone 7,803）、vitest 109 檔 764 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§418 地圖編輯器旋轉圖示按鈕（`MapEditorWindow.xaml` 角度欄旁新增 `MapRotatePinButton`（↻、`OnMapRotatePinClicked`）；`MapEditorWindow.xaml.cs` 新增 `OnMapRotatePinClicked`：`TryReadGeometry` 後 `MapGeometry.NormalizeAngle(angle + 45)`、`UpdateDeviceGeometry(row.Id, rotated, fovDeg, fovDepth)`、更新 `MapPinAngleBox` 與狀態列（`MapGeometry.Bearing`）、`ReloadMapPins()` 後 `SelectPinRow(row.Id)` 還原選取；`CreateMapPinDots` 以 `RotateTransform(p.Angle)` 旋轉圖釘圖示；`I18n.cs` 新增 `MapEditor.Rotate45` 三語；新增 `MapPinRotateContractTests` 1 條，突變 3 處（`angle + 45` 改 30、拿掉 RotateTransform、拿掉按鈕）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,400 全綠、Shared 803、Storage 2,072；.NET 7,809（乾淨 clone 7,804）、vitest 109 檔 764 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§419 舊版進階設定盤點與缺項補進 26 頁（`SettingsWindow` 的 `PageAccess` 34 個 `Access*Heading` 區塊對照 26 頁寫成 §12.20 對照表；本節把不需硬體的缺項補進對應頁：`AccessWindow.xaml` 新增 `DeviceExtraEditor`（`DevParserBox`、`DevHeartbeatMissedBox`＋套用、`DevCommandDispatchCheck`＋套用、`DevCommand*` 命令面板）、`ToolsExtraEditor`（`ToolTest*` 測試開門、`ToolInquiry*` 可通行卡查詢）、`RecordsLoginEditor`（`RecLogin*` 登入記錄）與 `DeviceEditor` 序列埠欄位（`DeviceTransportBox`／`DeviceSerialPortBox`／`DeviceBaudBox`／`DeviceInterfaceBox`／`DeviceStationBox`）；`AccessWindow.xaml.cs` 新增 `ReloadDeviceExtras`／`ReloadToolExtras`／`ReloadLoginRecords`、`OnDevParserChanged`、`OnDevHeartbeatMissedApplyClicked`、`OnDevCommandDispatchApplyClicked`、`OnDevCommandSendClicked`、`OnToolTestOpenClicked`、`OnToolInquiryQueryClicked`、`OnRecLoginRefreshClicked`，`OnDeviceAddClicked`／`OnDeviceUpdateClicked` 寫入序列埠欄位；新增 `AccessLegacyIntegrationContractTests` 1 條，突變 3 處（parser 固定 raw、`RecordsLoginEditor.Visibility` 改 events、拿掉 `DevCommandSendButton`）皆紅→還原→綠；舊 `PageAccess` 本輪保留；Release 建置 0 警告／0 錯誤、App 1,401 全綠、Shared 803、Storage 2,072；.NET 7,810（乾淨 clone 7,805）、vitest 109 檔 764 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§420 舊版進階設定剩餘缺項補齊（`AccessWindow.xaml(.cs)` 新增 `ReaderExtraEditor`（完整讀卡機參數 `Rp*` 14 數值＋4 下拉＋18 旗標＋門密碼 `Pin1Box`–`Pin8Box`）、`EmployeeExtraEditor`（部門 CRUD `Dept*`＋人員密碼／時間群組／日期／照片／ESD）、`VisitorExtraEditor`（匯出、自動巡檢設定 `VisitorAuto*`、可通行門 `VisitorDoorsList`；`OnVisitorIssueClicked` 帶入 `doorIds`）、`CardFloorEditor`（卡／樓層群組／繼電器多選）、`MaintExtraEditor`（自動備份排程 `MaintAuto*`、快照清單／刪除、差異比對）、`OverviewEditor`（日／時桶統計長條圖 `OvCanvas`）；`docs/ACCESS-REDESIGN.md` §12.20 對照表 34 個舊版區塊全部更新為「已涵蓋」；`AccessLegacyIntegrationContractTests` +1（共 2 條）、`AccessWindowContractTests` 的 `Access.DrawerCard` 計數 30→36，突變 3 處（門密碼只填 Pin1、拿掉 `doorIds:`、拿掉 `CardFloorSaveButton`）皆紅→還原→綠；舊 `PageAccess` 待下一輪移除；Release 建置 0 警告／0 錯誤、App 1,402 全綠、Shared 803、Storage 2,072；.NET 7,811（乾淨 clone 7,806）、vitest 109 檔 764 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§421 移除舊版門禁頁與進階設定入口（`SettingsWindow.xaml` 移除整個 `PageAccess`（11 個子面板、約 1,433 行）與 `SettingsPageAccess`；`SettingsWindow.xaml.cs` 移除 `ShowLegacyAccessPage`、PageAccess 專用處理常式／倉儲欄位、`_accessLiveTimer`、`PopulateAccessSelectorChoices`／`ApplyAccessComboI18n` 等，`OpenAccessWindow()` 改 `new AccessWindow(_store)`；`AccessWindow.xaml(.cs)` 移除 `AdvancedSettingsButton`／`OpenAdvancedSettings`／`OnAdvancedSettingsClicked` 與 `ApplyI18n` 指派；`I18n.cs` 移除 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip` 三語；新增 `AccessLegacyRemoval` 共用斷言並把 45 個舊版契約測試檔的 105 條改為斷言舊入口不存在、`AccessWindowContractTests`／`AccessLegacyIntegrationContractTests`／`SettingsNavContractTests` 逐條更新、新增 `AccessLegacyIntegrationContractTests` +1（`舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全`）；突變 3 處（加回 `PageAccess`、加回 `AdvancedSettingsButton`、加回 `OpenAdvancedSettings`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,403 全綠、Shared 803、Storage 2,072；.NET 7,812（乾淨 clone 7,807）、vitest 109 檔 764 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§422 門禁下拉欄位預設選取（`AccessWindow.xaml.cs` 新增 `EnsureComboSelection`，`UpdateEditors` 為 16 個具名下拉預設第一項（部門／控制器／門／讀卡機門／模式控制器／時區／卡片／門／連動來源與目標／電梯門／放行篩選／出勤格式／排程／工具門），`DeviceTransportBox`＝tcp、`DeviceBaudBox`＝9600、`DeviceInterfaceBox`＝rs232，`ReloadReaderExtras` 為 `RpOpCardBox`＝card_only／`RpPollingBox`＝0／`RpConnectModeBox`＝online／`RpReaderTypeBox` 預設第一型號；`AccessWindow.xaml` 的 `RpReaderTypeBox` 加 14 個型號選項；修正 `reader` 頁順序（先填門下拉選第一扇門再 `ReloadReaderExtras()`）；新增 `AccessComboDefaultsContractTests` 1 條，突變 3 處（`EnsureComboSelection` 不設 SelectedIndex、拿掉 `EnsureComboSelection(DoorDeviceBox)`、`ReloadReaderExtras` 移回前面）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,404 全綠、Shared 803、Storage 2,072；.NET 7,813（乾淨 clone 7,808）、vitest 109 檔 764 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§423 門禁下拉欄位預設選取（Web）（`src/HeliVMS.Web/index.html` 的 `#panel-access` 34 個靜態下拉第一選項補 `selected`；`app.js` 的 `fillAccessSelect` 在無目前值且第一項非 placeholder 時設 `selectedIndex = 0`，新增 `ensureAccessSelectDefaults()` 掃描 `#panel-access select` 並於 `populateAccessSelects()` 結尾呼叫；新增 `app.accessselectdefaults.test.js` 3 條並更新 `app.accessexportscope.test.js`；突變 3 處（移除 tcp `selected`、拿掉 `selectedIndex = 0`、拿掉 `ensureAccessSelectDefaults()` 呼叫）皆紅→還原→綠；vitest 110 檔 767 全過；.NET 7,813（App 1,404）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§424 門禁日期日曆選擇與時間下拉輸入（`AccessWindow.xaml` 的 `TimeHolidayBox`／`EmpIssueDateBox`／`EmpEnableDateBox`／`EmpDisableDateBox`／`ResFromBox`／`ResToBox` 改 `DatePicker`；`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox` 改可編輯 `ComboBox` 並新增 `ResFromTimeBox`／`ResToTimeBox`；`AccessWindow.xaml.cs` 新增 `FillTimeCombo`（00:00–23:30 每 30 分鐘，預設 08:00／18:00）、`PickerDate`、`TryResolveReservationTime`，`UpdateEditors` 設日期／時間預設，`OnGridSelectionChanged` 以 `SelectedDate` 帶入，`OnTimeAddHolidayClicked`／`OnEmployeeAdvancedSaveClicked`／`OnResAddClicked` 改讀日曆與組合時間；新增 `AccessDateTimeInputContractTests` 1 條，突變 3 處（`TimeHolidayBox` 改回 TextBox、拿掉 `box.Text = defaultText;`、`OnResAddClicked` 改回 `TryParseLocalTime`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,405 全綠、Shared 803、Storage 2,072；.NET 7,814（乾淨 clone 7,809）、vitest 110 檔 767 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§425 Web 假日月曆年月改用月份選擇器（`index.html` 將 `access-holiday-year`／`access-holiday-month` 兩個數字輸入換成 `<input id="access-holiday-month" type="month" min="2000-01" max="2100-12" />`，標籤走新鍵 `access.holidayMonthPicker`；`i18n.js` 補 zh-TW／en；`app.js` 新增 `holidayMonthValue()`／`setHolidayMonth()`，預設當月、`change` 立即重載、上下月按鈕改寫 YYYY-MM；新增 `app.accessholidaymonth.test.js` 3 條，突變 3 處（`type="month"` 改回 number、拿掉預設當月、`change` 改 `click`）皆紅→還原→綠；vitest 111 檔 770 全過；.NET 7,814（App 1,405）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§426 門禁欄位深色配色與控制器預設帶入（`AccessTheme.xaml` 的 `Access.Combo` 改自訂 `ControlTemplate`（深色底、`PART_EditableTextBox`／`PART_Popup`）並新增 `Access.ComboItem`、`Access.DatePicker`、`Access.Check` 深色樣式；`AccessWindow.xaml` 6 個 `DatePicker` 套樣式、`DoorDeviceBox` 加 `SelectionChanged="OnDoorDeviceChanged"`；`AccessWindow.xaml.cs` 新增 `_suppressDoorDefaults` 與 `OnDoorDeviceChanged`（選控制器帶入下一個可用位址、名稱預設與各欄位預設），選列帶入時暫停避免覆蓋；新增 `AccessThemeDarkInputsContractTests` 1 條，突變 3 處（拿掉 ComboBox 自訂樣式、拿掉位址帶入、拿掉 `_suppressDoorDefaults = true;`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,406 全綠、Shared 803、Storage 2,072；.NET 7,815（乾淨 clone 7,810）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§427 門禁人員密碼欄位預設 1111（`AccessWindow.xaml` 的 `EmpPasswordBox` 預設 `Text="1111"`，`AccessWindow.xaml.cs` 選列無密碼帶 `1111`、`ReloadEmployeeExtras` 空白補 `1111`；Web `index.html` 的 `employee-password`／`employee-edit-password` 預設 `value="1111"`，`app.js` 新增 `EMPLOYEE_DEFAULT_PASSWORD = '1111'`、選列無密碼帶 `1111`、新增後重設；新增 `AccessEmployeePasswordDefaultContractTests` 1 條，突變 3 處（拿掉 `Text="1111"`、拿掉 `EMPLOYEE_DEFAULT_PASSWORD`、拿掉 `employee-password` 的 `value="1111"`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,407 全綠、Shared 803、Storage 2,072；.NET 7,816（乾淨 clone 7,811）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§428 地圖刷卡回放前 3 秒與刷卡即時畫面（`MapWindow.ReplayLatestDoorEvent` 改以 `MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc)`（刷卡前 3 秒）開 `PlaybackWindow`，無紀錄時 `MessageBox` 提示；`RefreshDoorPins` 偵測新刷卡呼叫 `ShowSwipeLiveIfEnabled` → `LiveWindow.ShowForSeconds`（顯示設定秒數後自動關閉，`ScheduleAutoClose` 重新計時）；`MapEditorWindow` 左欄新增刷卡即時畫面開關與顯示秒數（`MapDoorLiveCheck`／`MapDoorLiveSecondsBox`／`MapDoorLiveApplyButton`，設定鍵 `map.door_live_on_swipe`／`map.door_live_on_swipe_seconds`，預設 5 秒、夾 1–60）；新增 `HeliVMS.Shared/MapDoorSwipe.cs`；`I18n` 新增 `MapEditor.DoorLive*`／`Map.DoorLiveAutoOpened` 三語；新增 `MapDoorSwipeReplayLiveContractTests` 1 條，突變 3 處（回放起點改回事件時間、拿掉 `ShowSwipeLiveIfEnabled` 呼叫、拿掉 `LiveOnSwipeSettingKey` 寫入）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,408 全綠、Shared 803、Storage 2,072；.NET 7,817（乾淨 clone 7,812）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§429 卡機圖釘可覆寫刷卡即時畫面設定（`MapDoorSwipe` 新增 `LiveOnSwipeKey(int?)`／`LiveSecondsKey(int?)`（`.pin{map_devices.Id}`）與 `PickValue`／雙參數 `LiveEnabled`／`LiveSeconds`；`MapWindow.PinView` 加 `MapDeviceId`，`ShowSwipeLiveIfEnabled(doorId, name, pin.MapDeviceId)` 讀圖釘覆寫、未設定退回全域；`MapEditorWindow` 右欄新增 `MapPinDoorLiveFollowCheck`／`MapPinDoorLiveCheck`／`MapPinDoorLiveSecondsBox`／`MapPinDoorLiveApplyButton` 與 `LoadPinDoorLiveSettings`／`SavePinDoorLiveSettings`／`ResetPinDoorLiveSettings`，跟隨全域時寫入空值清掉覆寫；`I18n` 新增 `MapEditor.PinDoorLive*` 三語；`MapDoorSwipeReplayLiveContractTests` +1 條，突變 3 處（拿掉圖釘覆寫、拿掉清空覆寫、`PickValue` 永遠回全域）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,409 全綠、Shared 803、Storage 2,072；.NET 7,818（乾淨 clone 7,813）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§430 地圖事件刷新後圖釘維持 EMap 圖示（`MapWindow.RefreshEventColors` 改用 `MapPinIcons.Brush` 換 `camera_alarm`／`camera_normal`／`do_normal`／`di_normal` 變體、事件狀態改以 `Stroke` 表示，不再把 `Fill` 換成純色色塊；`PinView` 新增 `IoKind`；`OnFlashTick` 改閃 `Stroke`；新增 `MapPinIconPersistenceContractTests` 1 條，突變 3 處（`RefreshEventColors` 改回純色 `Fill`、`OnFlashTick` 改回閃 `Fill`、拿掉 `IoKind: ioKind`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,410 全綠、Shared 803、Storage 2,072；.NET 7,819（乾淨 clone 7,814）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§431 圖釘清單顯示刷卡即時畫面狀態（`MapEditorWindow` 的 `MapPinRow` 新增 `DoorLiveLabel`、圖釘清單新增「刷卡畫面」欄 `MapPinColDoorLive`，卡機圖釘以 `PinDoorLiveLabel` 顯示「跟隨全域」／「開啟 {0} 秒」／「關閉」，非卡機顯示「—」；`SavePinDoorLiveSettings` 存完呼叫 `RefreshPinListKeepingSelection` 重畫清單並還原選取；`I18n` 新增 `MapEditor.ColDoorLive`／`PinDoorLiveFollowLabel`／`PinDoorLiveOnLabel`／`PinDoorLiveOffLabel` 三語；`MapDoorSwipeReplayLiveContractTests` +1 條，突變 3 處（`DoorLiveLabel` 固定「—」、拿掉「開啟 N 秒」分支、拿掉 `RefreshPinListKeepingSelection` 呼叫）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,411 全綠、Shared 803、Storage 2,072；.NET 7,820（乾淨 clone 7,815）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§432 地圖 DO 圖釘點擊切換 ON／OFF（`MapWindow` 建構子新增 `IoMonitorHost? ioHost`、`MainWindow.OpenMapWindow` 傳入 `_ioHost`；`CreateIoPin` 對 `do` 改掛 `OnDoPinClick`、右鍵仍回放；`OnDoPinClick` 以 `_doOn`／`CurrentDoState` 決定下一狀態並呼叫 `_ioHost.WriteOutputByIoChannelAsync(channelId, next)`，成功後外框綠框（ON）並顯示 `Map.DoToggled`，失敗顯示 `Map.DoFailed`；`RefreshEventColors` 保留 DO ON 綠框；`I18n` 新增 `Map.DoTip`／`DoToggled`／`DoFailed`／`DoNoHost`／`DoWriteFailed` 三語；新增 `MapDoToggleContractTests` 1 條，突變 3 處（DO 改回 `OnPinLiveClick`、拿掉寫出呼叫、拿掉 `ioHost: _ioHost`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,412 全綠、Shared 803、Storage 2,072；.NET 7,821（乾淨 clone 7,816）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§433 門禁時間欄位加寬（`AccessWindow.xaml` 的 7 個可編輯時間下拉由 `Width="80"` 加寬為 `Width="110"`；`AccessTheme.xaml` 的 `Access.Combo` 模板 `ContentSite`／`PART_EditableTextBox` 邊距改為 `4,0,2,0`；新增 `AccessTimeFieldWidthContractTests` 1 條，突變 3 處（`SwitchTimeBox` 與 `ResToTimeBox` 改回 80、模板邊距改回 `{TemplateBinding Padding}`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,413 全綠、Shared 803、Storage 2,072；.NET 7,822（乾淨 clone 7,817）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§434 門禁時間欄位樣式統一與窄欄位加寬（`AccessTheme.xaml` 新增 `Access.TimeCombo`（`BasedOn` `Access.Combo`、`MinWidth=110`）、`Access.DatePicker` 加 `MinWidth=120`；`AccessWindow.xaml` 的 7 個可編輯時間下拉改套 `Access.TimeCombo` 並移除 `Width`；`EmpTimeGroupBox` 70→90、`BlockStartBox`／`BlockEndBox` 100→120；`AccessTimeFieldWidthContractTests` +1 條，突變 3 處（拿掉 `TimeCombo` 的 `MinWidth`、`SwitchTimeBox` 改回 `Access.Combo`、`BlockEndBox` 改回 100）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,414 全綠、Shared 803、Storage 2,072；.NET 7,823（乾淨 clone 7,818）、vitest 111 檔 770 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§435 Web 門禁日期／時間輸入寬度（`styles.css` 新增 `#panel-access input[type="date"]`／`[type="month"]`／`[type="time"]` 與 `.row-form` 同型規則：`flex: 0 0 auto`、日期與月份 `min-width: 10ch`、時間 `min-width: 7ch`，蓋掉 `.row-form input` 的 `min-width: 0` 與 `form input` 的 `flex: 1`；新增 `app.accesstimewidth.test.js` 3 條，突變 3 處（日期 10ch 改 0、時間 7ch 改 3ch、拿掉 month 選擇器）皆紅→還原→綠；vitest 112 檔 773 全過；.NET 7,823（App 1,414、Shared 803、Storage 2,072；乾淨 clone 7,818）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§436 Web 門禁下拉選單最小寬度（`styles.css` 新增 `#panel-access select`／`.row-form select` 規則：`flex: 0 0 auto; min-width: 8ch; max-width: 100%;`，蓋掉 `.row-form input, .row-form select` 的 `min-width: 0`，與 §435 日期／時間規則一致；新增 `app.accessselectwidth.test.js` 3 條，突變 3 處（8ch 改 0、拿掉 `#panel-access select` 選擇器、`flex: 0 0 auto` 改 `0 1 auto`）皆紅→還原→綠；vitest 113 檔 776 全過；.NET 7,823（App 1,414、Shared 803、Storage 2,072；乾淨 clone 7,818）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§437 Web 門禁文字輸入最小寬度（`styles.css` 新增 `#panel-access input:not([type])` 與 `[type="text"]`／`password`／`search`／`email`／`tel`／`url` 及 `.row-form` 同型規則：`flex: 0 0 auto; min-width: 8ch; max-width: 100%;`，避免 96 個無 type 文字輸入被 flex 壓成 0，checkbox／radio 不受影響；新增 `app.accessinputwidth.test.js` 3 條，突變 3 處（8ch 改 0、拿掉 `input:not([type])` 選擇器、`flex: 0 0 auto` 改 `0 1 auto`）皆紅→還原→綠；vitest 114 檔 779 全過；.NET 7,823（App 1,414、Shared 803、Storage 2,072；乾淨 clone 7,818）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§438 門禁×IO×地圖整合設計定稿（新增 `docs/ACCESS-IO-MAP.md`：現況盤點、`access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers` 四張新表、門禁→IO 與 IO→門禁連動規則、防迴圈、區域全開含 DO、地圖 UI 規格、API 清單、§438–§452 分輪施工表、風險與 `FakeIoMonitorHost` 模擬驗證；`docs/ACCESS-REDESIGN.md` §12.39 摘要指向該文件；新增 `AccessIoMapDesignContractTests` 1 條，突變 3 處（拿掉 `access_io_triggers`、拿掉 `| §452 |` 施工列、拿掉 §12.39 連結）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,415 全綠、Shared 803、Storage 2,072；.NET 7,824（乾淨 clone 7,819）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§439 門禁×IO×地圖整合資料層（schema v94：`SqliteStore.EnsureAccessIoMapTables` 建 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers` 四表，含 CHECK／UNIQUE／FK `ON DELETE CASCADE`／索引；`CurrentSchemaVersion` 92→94；新增 `AccessIoMapRepository.cs`（`AccessDoorIoRepository`／`MapLinkRepository`／`MapZoneRepository`／`AccessIoTriggerRepository`，含 upsert、驗證、`ListMatching`、防自我觸發）；新增 `AccessIoMapRepositoryTests` 12 條並更新既有 schema 版號測試為 94，突變 3 處（拿掉 `EnsureAccessIoMapTables`、停用自我參照檢查、`door_id` 外鍵改 NO ACTION）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Storage 2,084 全綠、App 1,415、Shared 803；.NET 7,836（乾淨 clone 7,831）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§440 門禁×IO×地圖連動邏輯核心（`HeliVMS.Shared` 新增 `AccessIoTriggerMatcher`：事件／動作／方向／卡號前綴比對、`cooldown_sec` 冷卻、`delay_ms` 延遲佇列與 `DrainDue`、`max_depth` 深度上限、1 秒去重窗、每分鐘動作上限、`AccessIoTriggerSkip` 略過原因；`AccessDoorIoStateMachine`：門磁／出口按鈕 DI 邊緣含 `active_low`、`door_open`／`door_closed`／`door_held`／`tamper`、授權窗與門未關門檻；新增 `AccessIoTriggerMatcherTests` 10 條與 `AccessDoorIoStateMachineTests` 9 條，突變 3 處（冷卻檢查停用、深度上限停用、忽略 `activeLow`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Shared 822 全綠、App 1,415、Storage 2,084；.NET 7,855（乾淨 clone 7,850）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§441 門禁×IO×地圖接線層（`HeliVMS.Alarms` 新增 `DoorEventBus`（發佈／訂閱、例外隔離、退訂）與 `AccessIoTriggerEngine`（`HandleDoorEventAsync` 轉 `AccessIoDoorEvent`、`EventTypeOf` 映射 granted／denied／tamper、`DrainDueAsync` 經注入寫出器執行脈衝／on／off／toggle、脈衝到期寫回 false 且新脈衝世代蓋過舊關閉、`pulse_seconds=0` 用 `cooldown_sec`、接點→通道解析、`Reload` 重讀規則）；新增 `AccessIoTriggerEngineTests` 13 條（假寫出器模擬 Modbus），突變 3 處（脈衝世代檢查停用、拿掉 `DrainPulseOffsAsync`、拿掉脅迫映射）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Alarms 709 全綠、App 1,415、Shared 822、Storage 2,084；.NET 7,868（乾淨 clone 7,863）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§442 IO→門禁接線（`PongeeDoorMonitor`／`PongeeAccessHost` 新增 `DoorEventBus?` 並於寫入 `door_events` 後 `Publish`；新增 `AccessDoorIoMonitor`：DI 狀態注入→每扇門 `AccessDoorIoStateMachine`→`HandleDoorIoEventAsync`（door_open／door_closed／door_held／tamper）、出口按鈕上升沿→開門委派、火警 DI 上升沿→`AccessEmergencyService`（`group:N`／`all`）、`Reload` 重讀接點與觸發器；新增 `AccessDoorIoMonitorTests` 9 條（DI 注入模擬 Modbus），突變 3 處（火警改電平觸發、門狀態事件不送引擎、忽略 `activeLow`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Alarms 718 全綠、App 1,415、Shared 822、Storage 2,084；.NET 7,877（乾淨 clone 7,872）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§443 門禁×IO×地圖 App 接線（`MainWindow` 建共用 `DoorEventBus` 傳給 `PongeeAccessHost` 與 `AccessIoTriggerEngine`（寫出接 `IoMonitorHost.WriteOutputByIoChannelAsync`）、`AccessDoorIoMonitor`（出口按鈕→`PongeeAccessHost.OpenDoorAsync`、火警 DI→`AccessEmergencyService`）、`DispatcherTimer` 500ms 餵 `IoMonitorHost.States` 經 `io_ports` 對應 DI 給 `PollAsync` 再 `DrainDueAsync`；開關 `access.io_map.enabled`（"0" 停用）、狀態 `_accessIoMapStatus`、例外只記日誌、收尾停計時器與 Dispose；新增 `AccessIoMapWiringContractTests` 1 條，突變 3 處（拿掉 "0" 判斷、拿掉 `DrainDueAsync`、拿掉 `bus: _doorEventBus`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,416 全綠、Shared 822、Storage 2,084、Alarms 718；.NET 7,878（乾淨 clone 7,873）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§444 地圖關聯線投影與圖層（`HeliVMS.Shared` 新增 `MapLinkProjection`：五種線、去重、互鎖兩兩成對、狀態色警報優先、`ControlPoint` 貝茲控制點、`TouchesDoor`；`MapWindow` 新增 `MapLinkToggleButton` 與 `map.links.visible` 開關、`RefreshMapLinks`／`BuildMapLinkEdges`／`LayoutMapLinks`／`ApplyLinkHighlight`／`OnMapLinkToggleClicked`，狀態色線與 hover／選取高亮；新增 `MapLinkProjectionTests` 9 條與 `MapLinkLayerContractTests` 1 條，突變 3 處（拿掉警報優先、拿掉 `!_linksVisible`、拿掉設定寫回）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,417 全綠、Shared 831、Storage 2,084、Alarms 718；.NET 7,888（乾淨 clone 7,883）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§445 地圖分區多邊形與區域全開含 DO（`HeliVMS.Shared` 新增 `MapZonePolygon`：解析 polygon_json、點在區內含邊界、重心／標籤位置、線段距離；`MapWindow` 新增 `MapZoneToggleButton` 與 `map.zones.visible`、`MapZoneOpenButton`、`RefreshMapZones`／`LayoutMapZones`／`SelectZone`／`OpenZoneAllAsync`（二次確認、逐台 `OpenDoorAsync`、分區 DO 與各門 `lock_relay` 寫 ON／脈衝寫回 OFF、狀態列摘要）；新增 `MapZonePolygonTests` 9 條與 `MapZoneLayerContractTests` 1 條，突變 3 處（拿掉邊界判定、拿掉 `!_zonesVisible`、拿掉 `lock_relay` 收集）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,418 全綠、Shared 840、Storage 2,084、Alarms 718；.NET 7,898（乾淨 clone 7,893）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§446 地圖選取資訊卡與統一狀態徽章（`MapWindow` 新增 `MapInfoCard`／`MapInfoTitle`／`MapInfoStatus`／`MapInfoActions`／`MapInfoEvents`，點卡機／攝影機／IO／分區都更新，含操作鈕與最近 5 筆事件；`CreateIoPin` 建 `io-badge:{channelId}`、`RefreshIoBadges` 依即時狀態上色（DI 觸發橘／OFF 灰、DO ON 綠含脈衝剩餘秒／OFF 灰）、`WriteDoAsync` 統一 DO 寫出；新增 `Map.Info*`／`Map.Badge*` 三語鍵；新增 `MapInfoCardContractTests` 1 條，突變 3 處（拿掉 DO 徽章分支、拿掉 `ShowZoneInfo` 呼叫、拿掉 `RefreshIoBadges` 呼叫）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,419 全綠、Shared 840、Storage 2,084、Alarms 718；.NET 7,899（乾淨 clone 7,894）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§447 地圖事件脈衝與時間軸（`MapWindow` 以 `_flashColor`／`_lastDiActive`／`_lastDoOn` 對 DI 觸發與 DO 寫出做邊緣脈衝（橘／藍）；底部 `MapTimelinePanel`／`MapTimelineList`／`MapTimelinePauseButton` 列最近 50 筆 `door_events`＋`alarm_events`（`HH:mm:ss 種類 名稱 狀態`），點列選取圖釘、`ApplyLinkHighlight`、脈衝並更新資訊卡，可暫停；新增 `Map.Timeline*` 7 個三語鍵與 `MapTimelineContractTests` 1 條，突變 3 處（`ItemsSource = null`、拿掉 `ApplyLinkHighlight`、拿掉 DO 脈衝 `FlashPinFor`）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,420 全綠、Shared 840、Storage 2,084、Alarms 718；.NET 7,900（乾淨 clone 7,895）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§448 地圖搜尋與圖例（`MapWindow` 工具列新增 `MapSearchBox`＋`MapSearchCombo`（不分大小寫篩選、最多 8 筆、Enter 選取、Esc 清空）與 `ZoomToPin`（`_zoom=2.5`、置中、選取、脈衝、更新資訊卡）；圖例面板 `MapLegendPanel`（門禁／DI／DO／攝影機／關聯線語意）與 `map.legend.visible` 開關；新增 12 個三語鍵與 `MapSearchLegendContractTests` 1 條，突變 3 處（`_zoom` 改 1.0、`OrdinalIgnoreCase` 改 `Ordinal`、圖例 Visibility 恆 Visible）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,421 全綠、Shared 840、Storage 2,084、Alarms 718；.NET 7,901（乾淨 clone 7,896）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§449 地圖編輯器關聯線與分區編輯（`MapEditorWindow` 右欄新增關聯線區塊（`MapLinkSourceCombo`／`TargetCombo`／`TypeCombo`／`AddButton`／`List`／`ToggleButton`／`DeleteButton`，唯一鍵衝突提示）與 分區區塊（`MapZoneDrawButton`／`FinishButton`／`CancelButton`、畫布點擊加頂點＋`DrawZonePreview`、`MapZoneNameBox`／`ColorBox`／`DoorIdsBox`／`IoPortIdsBox`／`List`／新增／更新／刪除，寫入前驗證至少 3 點與座標 0–1）；新增 `MapEditor.Link*`／`MapEditor.Zone*` 三語鍵與 `MapEditorLinkZoneContractTests` 1 條，突變 3 處（`linkType` 固定、頂點門檻改 2、預覽 Tag 改名）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,422 全綠、Shared 840、Storage 2,084、Alarms 718；.NET 7,902（乾淨 clone 7,897）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§450 門禁 IO 對應與觸發器表單（`AccessWindow` 卡機抽屜新增五種 IO 角色（通道下拉、`active_low`、`pulse_seconds`，套用／清除寫入 `access_door_io_links`）與刷卡觸發器表單（事件／動作／通道／脈衝／延遲／冷卻／啟用，新增／更新／刪除寫入 `access_io_triggers`），選取門自動帶入；新增 28 個三語鍵與 `AccessDoorIoTriggerFormContractTests` 1 條，突變 3 處（`activeLow` 固定 false、`delayMs` 固定 0、拿掉「（無）」項目文字）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,423 全綠、Shared 840、Storage 2,084、Alarms 718；.NET 7,903（乾淨 clone 7,898）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§451 門禁×IO×地圖 WebApi 端點（`MapAccessIoMapEndpoints`：門↔IO 角色 GET／PUT、觸發器 CRUD＋乾跑 `/test`、地圖關聯線（唯一鍵 409）／分區 CRUD、時間軸合併 `door_events`＋`alarm_events`；`WebApiHost` 註冊 5 個新倉儲；新增 `AccessIoMapApiTests` 8 條，突變 3 處（未知角色不檢查、唯一鍵改 400、時間軸改舊到新）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Api 631、App 1,423、Shared 840、Storage 2,084、Alarms 718；.NET 7,911（乾淨 clone 7,906）、vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§452 門禁 IO 角色與地圖表單（Web：卡機管理頁新增門禁 IO 角色表單與觸發器表單，接 `/api/access/doors/{id}/io-links` 與 `/api/access/io-triggers`；新增「地圖卡機」頁（地圖選單、關聯線、分區、事件時間軸定時刷新），接 `/api/maps`；WebApi 補 `GET /api/io/channels` 與 `GET /api/maps` 並註冊 `IoRepository`；`i18n.js` 新增 97 個雙語鍵；新增 `app.accessiomap.test.js` 4 條、`AccessIoMapApiTests` +1，突變 4 處（PUT 改 POST、時間軸拿掉 limit、訊息區拿掉 aria-live、啟用欄位固定 true）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Api 632、App 1,423、Shared 840、Storage 2,084、Alarms 718；.NET 7,912（乾淨 clone 7,907）、vitest 115 檔 783；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§453 全量回歸（`dotnet test HeliVMS.slnx -c Release` ＋ Web vitest）：11 個 .NET 專案全綠、Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084 → .NET 7,912（乾淨 clone 7,907）、vitest 115 檔 783；首次全量僅 `RecordingCapacityApiTests` 一條已知偶發紅，單獨與 Api 全量重跑皆全綠；無程式碼變更、覆蓋率沿用 §416（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§454 合併覆蓋率重測（coverlet `XPlat Code Coverage` 11 專案、合併 12 份 cobertura）：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；門禁／地圖／IO 新檔：AccessIoMapRepository 577/599（96.3%）／196/264（74.2%）、AccessIoTriggerMatcher 112/113（99.1%）／46/48（95.8%）、AccessDoorIoStateMachine 79/81（97.5%）／36/38（94.7%）、MapLinkProjection 105/111（94.6%）／48/54（88.9%）、MapZonePolygon 69/69（100.0%）／52/52（100.0%）、AccessIoTriggerEngine 155/163（95.1%）／69/90（76.7%）、AccessDoorIoMonitor 154/171（90.1%）／76/95（80.0%）、DoorEventBus 32/37（86.5%）／3/4（75.0%）、MapDoorSwipe 0/11（0.0%，僅 WPF 使用）、I18n.cs 13,991/13,992（100.0%）、SqliteStore.cs 2,027/2,051（98.8%）；首次量測 Recording 一條 `SegmentRecorderTests` 偶發紅，重跑全綠；無程式碼變更；§455 UIAutomation 實機驗收（對執行中的 App）：`AccessWindow` 26 頁切換 26/26 一致、卡機抽屜門禁 IO 角色與觸發器 21 個控制項齊全（選門帶入 `DO DO 1（#71）`／脈衝 2、觸發器 1 筆、套用與更新寫入狀態列）、`MapWindow` 12 個控制項齊全、關聯線／分區／圖例切換與圖例面板可見性、分區標籤渲染、時間軸 8 筆、搜尋＋Enter 縮放與資訊卡、DO 圖釘點擊（`PostMessage`，無硬體顯示切換失敗屬預期）皆通過；crash log 維持 57,641 bytes 無新增、暫存資料已還原；無程式碼變更、測試計數維持 .NET 7,912（乾淨 clone 7,907）＋ vitest 115 檔 783；§456 文件一致性巡檢：9 份文件基線統一為 .NET 7,912（App 1,423）＋ vitest 115 檔 783、覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§455；修掉 README／CHANGELOG／REMAINING-WORK 共 94 處字面 `\n` 分隔符、REMAINING-WORK 基線列覆蓋率改 §454、ACCESS-REDESIGN／RELEASE-PROCESS／CHANGELOG 的 schema v92→v94、ACCESS-IO-MAP 進度表排序與重複字、PERFORMANCE-BASELINE 補 §455／§456 註記；無程式碼與測試變更、App 1,423 全綠；§457 設定備份納入新表：`AccessConfigBackupRepository.Tables` 新增 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones`（快照與差異比對沿用同一白名單），`InsertRow` 對外鍵失敗（白名單外的 `io_channels`／`io_ports`／`maps` 父列不存在）改為略過並計入 `SkippedRows`；新增 `AccessConfigIoMapBackupTests` 4 條，突變 3 處（拿掉 IO 兩表、拿掉地圖兩表、外鍵失敗改回不略過）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Storage 2,088 全綠、Api 備份／差異／快照 20 條全綠、App 1,423、Shared 840、Alarms 718；.NET 7,916（乾淨 clone 7,911）、vitest 115 檔 783 不變；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；§458 API 端點層備份測試：新增 `AccessConfigIoMapBackupApiTests` 3 條（`/api/access/config-backup` 匯出→匯入往返、`/auto/run` 快照→`/rollback` 回滾、`/diff` 差異報表顯示 `map_links` 修改／`access_io_triggers` 新增／`map_zones` 刪除），端點沿用 §457 白名單無需改端點；突變 4 處（匯出回空 JSON、匯入固定乾跑、diff 來源目標對調、回滾固定乾跑）皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Api 635 全綠、Storage 2,088、App 1,423、Shared 840、Alarms 718；.NET 7,919（乾淨 clone 7,914）、vitest 115 檔 783 不變；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；§459 Web 設定備份與維護頁接新表：備份區塊新增 `access-backup-snapshot`（`createAccessBackupSnapshot` → POST `/api/access/config-backup/auto/run`），差異報表以 `ACCESS_DIFF_TABLE_LABELS` 顯示 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones` 雙語名稱，`i18n.js` 新增 `backup.snapshot*`／`diff.table*` 7 鍵並更新 `backup.hint`／`diff.hint`；新增 `app.accessbackupiomap.test.js` 3 條，突變 4 處（差異不用新表名稱、建立快照打錯端點、表名鍵拿掉原始表名、備份說明拿掉新表）皆紅→還原→綠；vitest 116 檔 786（+1 檔 +3）、.NET 7,919（乾淨 clone 7,914）不變；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；§460 全量回歸（`dotnet test HeliVMS.slnx -c Release` ＋ Web vitest）：11 個 .NET 專案與 vitest 116 檔 786 全部通過（Alarms 718／Api 635／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,088 → .NET 7,919、乾淨 clone 7,914）；首次全量 4 條偶發紅（Media／Recording／Storage／Api 各 1），前三條重跑全綠，Api `RecordingCapacityApiTests` 因 `BasisMinutes` 容忍度太緊（30.1318 > 30.1）已改為依實測請求耗時放寬並讓速率與 `BasisMinutes` 互驗，修正後 Api 635 全綠；§457–§459 新程式碼全綠、無產品程式碼變更、覆蓋率沿用 §454；§461 合併覆蓋率重測（coverlet `XPlat Code Coverage` 11 專案、合併 11 份 cobertura）：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；§457–§459 新程式碼：AccessConfigBackup.cs 237/246（96.3%）／84/97（86.6%）、AccessConfigSnapshots.cs 92.5%／98.6%、AccessConfigDiff.cs 96.0%／91.5%、ApiEndpoints.cs 98.6%／86.5%、WebApiHost.cs 97.8%／76.3%；Web 備份表單為 JS（不在 .NET 覆蓋口徑，由 vitest 116 檔 786 守門）；無程式碼變更；§462 系列收尾：重建 App Release（0 警告／0 錯誤，`HeliVMS.App.dll` 2,228,224 bytes／2027-01-02 09:17:31）並重啟（PID 1920、Responding=True、crash log 57,641 bytes 無新增）；工作樹僅未追蹤 `QctekBackupSystemApiTests.cs`、`main`＝`origin/main`（`f3801c76`）、D 槽 77.7 GB；§438–§462 全部完成；最終基線 .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786、合併覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）、schema v94；待決策 G10／G12 維持 pending-hardware；無程式碼與測試變更；§463 G10 序列埠軟體面：`IPongeeSerialPort` 抽象（§239）已可注入，新增 `PongeeSerialPortContractTests` 11 條（假序列埠：埠不存在開埠失敗與重試、傳輸中斷線自動重開、寫入斷線關埠並切回接收方向、位元組分段到達、半截回應逾時關埠、RS-485 方向切換時序、`PongeeFrame`→傳輸→`PongeeResponse` round-trip、RS-422 開通道封包；`Win32SerialPort` 未開埠防護／COM256 開埠例外／方向 hook）；突變 3 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、Devices 512 全綠、App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635；.NET 7,930（乾淨 clone 7,925）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§464 地圖事件時間軸改成按鈕控制：`MapWindow` 工具列新增 `MapTimelineToggleButton`（`OnMapTimelineToggleClicked`），`MapTimelinePanel` 預設 `Visibility="Collapsed"`、設定鍵 `map.timeline.visible`（只有 "1" 展開）、`RefreshTimeline` 收合時跳過、展開時立即重讀，`I18n` 新增 `Map.TimelineOn`／`Map.TimelineOff`／`Map.TimelineTip` 三語；`MapTimelineContractTests` 補斷言，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,423 全綠、Storage I18n 測試 9 條全綠；測試數維持 .NET 7,930（乾淨 clone 7,925）＋ vitest 116 檔 786；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§465 設定中心可編輯下拉空白修正：`SettingsTheme.xaml` 與 `App.xaml` 的隱式 `ComboBox` 範本補 `PART_EditableTextBox` 與 `IsEditable` 觸發器（`IsEditable="True"` 的 `WebPortBox`／`QctekPortBox`／`SharePortBox`／`NotifySmtpPortBox`／`IoPortBox` 等先前只畫空白框、看不到也無法編輯文字）；新增 `SettingsEditableComboTemplateContractTests` 1 條，突變 3 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,424 全綠；.NET 7,931（乾淨 clone 7,926）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§466 IO 連動規則欄位顯示異常修正：`SettingsTheme.xaml` 可編輯下拉文字框留白 `12,0,30,0` → `10,0,26,0`，`SettingsWindow.xaml` 的 `IoRuleRetriggerBox`／`IoRuleOutputSecBox`／`IoRuleResetBox` 46 → 64、`IoRuleDelayBox` 60 → 64，並移除 7 處誤留的 `Foreground="Black"`（深色底看不到字）；`SettingsEditableComboTemplateContractTests` 補斷言、突變 5 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,424 全綠；測試數維持 .NET 7,931（乾淨 clone 7,926）＋ vitest 116 檔 786；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§467 設定中心可編輯下拉建議選項補回：`SettingsWindow.PopulateSettingsSuggestionCombos` 被清成空方法（只剩沒用到的 `times`／`eventTypes`），補回 38 個 `FillAccessCombo` 建議清單（連接埠／保留天數／計畫／規則分鐘數／IO 去抖／埠／輪詢／點數／IO 規則冷卻秒／延遲／參數／輸出秒數／復歸秒數／登入門檻／備份與異地間隔／Web 與 QCTek 連接埠）與保留輸入值的實作，`eventTypes` 補 `io_input`／`ai_person`／`ai_vehicle`／`tamper`／`line_cross`；新增 `SettingsComboSuggestionsContractTests` 1 條，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,425 全綠；.NET 7,932（乾淨 clone 7,927）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§468 設定中心事件類型下拉在地化：告警規則與 IO 連動規則的事件類型清單由英文代號改走 `EventTypeText.KnownTypes`／`EventTypeText.Label`（顯示「動態」「AI 人員」「IO 輸入」等繁中名稱），新增 `FillEventTypeCombo`／`EventTypeKeyOf`（存檔寫回 `motion`／`io_input` 等代號，載入再轉顯示名稱）；新增 `SettingsEventTypeLocalizationContractTests` 1 條，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,426 全綠；.NET 7,933（乾淨 clone 7,928）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§469 事件中心類型與說明欄在地化：新增 `HeliVMS.Storage.IdentifierText`（識別碼逐段三語翻譯，任一段不認得整串原樣回傳），`EventTypeText.Label` 查不到警報事件時改走 `IdentifierText.TryLabel`，`EventCenterWindow` 的 `TypeLabel`／`RefreshTypes` 一律顯示在地化名稱；`EventDetailText.Format` 新增錄影閘門（`source=… mode=… stream=… url=…`）、卡片到期檢查（`warnDays=… expiring=… expired=…`）、設定鍵（`ntp.request_utc`）與一般 `key=value` 摘要四種在地化格式，`I18n` 新增 18 個三語鍵並把 `EventCenter.ListHeading` 範例改中文；新增 Storage `IdentifierTextTests` 2 條、Alarms `AuditDetailTextTests` 3 條、App `EventCenterLocalizationContractTests` 1 條（含掃描 src 全部稽核動作代碼），突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,427／Storage 2,090／Alarms 721 全綠；.NET 7,939（乾淨 clone 7,934）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§470 事件中心說明欄剩餘英文補完：`IdentifierText` 詞條表補 141 個（設定鍵詞彙 `visible`／`links`／`zones`／`legend`／`timeline` 與詳情鍵名 `verdict`／`corrupt`／`failures`／`path`／`channel`／`pid` 等），`EventDetailText` 的 `key=value` 改容許值含空白且值也翻譯、新增備份檔案摘要（`backup.db; v12; 345 rows`）與多行 detail 只翻第一行（ffmpeg 錯誤原文保留），`I18n` 新增 `EventCenter.DetailBackupFile`；Storage `IdentifierTextTests` +1（掃描 src 全部設定鍵）、Alarms `AuditDetailTextTests` +1，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,427／Storage 2,091／Alarms 722 全綠；.NET 7,941（乾淨 clone 7,936）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§471 設定中心角色欄在地化：`UserAddRoleCombo`／`EntDefaultRoleCombo` 選項改以 `Tag` 保留 `admin`／`viewer`、文字走 `Settings.RoleAdmin`／`RoleViewer`（管理員／監看者），`LocalizeRoleCombo` 套用、`ReloadUsers` 與新增成功訊息改 `RoleLabel`，讀值改讀 `Tag`；`IdentifierText` 補 `admin`／`viewer` 詞條（`role=admin`→「角色：管理員」）；新增 `SettingsRoleLocalizationContractTests` 1 條，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,428 全綠；.NET 7,942（乾淨 clone 7,937）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§472 警報管理器類型欄與全域殘餘代碼在地化：`AlarmManagerWindow` 類型欄改 `EventTypeText.Label`；`AuditLogWindow` 類別／動作／目標／詳情改 `CategoryLabel`／`IdentifierText.Label`／`TargetLabel`／`EventDetailText.Format`；`FailoverWindow` 角色改 `RoleLabel`（新增 `Failover.RoleNone|Leader|Standby`）；`ExportCenterWindow` 工作狀態改 `IdentifierText` 並把 `sha=`／`err=` 改 `ExportCenter.JobSha`／`JobError`；`MapWindow` 資訊卡與時間軸、`PlaybackWindow` 事件篩選與清單、`SmartwallWindow` 看板、`SearchWindow` 狀態、`SystemHealthWindow` 診斷、`EventCenterWindow` CSV 類型全部改在地化；`IdentifierText` 補 queued／running／cancelled／pending；新增 `LocalizationSweepContractTests` 1 條，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,429 全綠；.NET 7,943（乾淨 clone 7,938）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§473 人員基本資料匯入匯出（相容原廠格式）：新增 `HeliVMS.Storage.AccessEmployeeCsv`（原廠表頭尾逗號、Big5／UTF-8 自動判斷、依表頭名稱對應欄位、日期 yyyy/M/d、逐列錯誤、上限 5,000 列），`AccessWindow` 人員編輯區新增 `EmployeeImportButton`／`EmployeeExportButton`（匯入同卡號更新、部門自動建立、ClassID 對時間區群組；匯出全部人員成原廠相容 CSV），`I18n` 新增 6 個三語鍵；Storage `AccessEmployeeCsvTests` +4、App `AccessEmployeeCsvContractTests` +1，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,430／Storage 2,095 全綠；.NET 7,948（乾淨 clone 7,943）、vitest 116 檔 786 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§474 人員基本資料日期預設：發卡日期與啟用日期預設當日、失效日期預設 2199/12/31；桌面 `AccessWindow.ApplyEmployeeDateDefaults`（`SelectedDate ??=`，切到人員頁／`ReloadEmployeeExtras`／選取員工後套用）與 `OnEmployeeAddClicked` 新增時帶入三個日期；Web `applyEmployeeDateDefaults(prefix)`（`refreshAccessEmployees`／`selectAccessEmployee`／`addAccessEmployee` 重設後套用，失效預設 `EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31'`）；新增 App `AccessEmployeeDateDefaultsContractTests` 1 條與 Web `app.employeedatedefaults.test.js` 2 條，突變 4 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,431 全綠、vitest 117 檔 788 全綠；.NET 7,949（乾淨 clone 7,944）；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））；§475 門禁人員清單選列部門轉型修正：`AccessWindow.OnGridSelectionChanged` 不再把表格「部門」欄名稱字串直接塞 `EmployeeDeptBox.SelectedValue`（`SelectedValuePath = Id`，long，空字串轉型拋 `FormatException`），改依名稱找回 `AccessDepartment` 再選 `Id`；新增 `AccessEmployeeSelectionContractTests` 1 條，突變 2 處皆紅→還原→綠；Release 建置 0 警告／0 錯誤、App 1,432 全綠；.NET 7,950（乾淨 clone 7,945）、vitest 117 檔 788 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））） | 已閉合；**E2E 真實 RTSP 分流仍未做** |
| 錄影模組測試 | **已補**：`tests/HeliVMS.Recording.Tests`（529 條測試方法）已覆蓋排程、保留、段長修正、失敗原因回填、事件偵測與回放對時；`SegmentRecorderTests` 以假行程驗證收尾路徑並含真實 ffprobe 收養路徑，`PlaybackSessionTests` 以假行程釘 ffmpeg 參數／等待／中止，`ExportTrimTests` 釘 `-ss`／`-t` 裁切範圍，`ContinuousSegmentRecorderTests`／`KeyframeProbeTests`／`SegmentPacketTimesTests` 等有真實 ffmpeg／ffprobe 測試（`SkippableFact`） | 已補主要測試；`DewarpService`／`RedactionService` 仍只有濾鏡字串測試，沒有真實 ffmpeg 端到端 |
| 性能基準 | 有計算無工具（全 repo 無 BenchmarkDotNet 等基準工程；僅有 `scripts/measure-live-latency.ps1` 量即時延遲） | benchmark 儀表：32 路 CPU/記憶體/磁碟 IOPS 基線；每里程碑量測一次 |
| NuGet 固定 | **已補**：slnx 內 24 個專案（13 個 src＋11 個測試）全數具備 `packages.lock.json`，CI 以 `dotnet restore --locked-mode` 把關（`RestorePackagesWithLockFile=true` 為全 repo 設定）。原列的「Sdcb.FFmpeg / Mpv.NET 綁定版本對照表」**已無意義**——兩者最終未採用，改列實際存在的外部 ffmpeg 版本相依 | 已閉合 |
| 建置覆蓋 | **已補**：原本 `src/HeliVMS.Decoder` 是空殼、`Tools/HeliVMS.Decoder` 不在 slnx；空殼已刪，後來 `Tools/` 整批刪除（`d23b80a`）並移除依賴它的兩個測試專案（`0268a94`）。現在由 `SolutionCoverageTests` 保證每個 `.csproj` 都在 `HeliVMS.slnx` 內 | 已閉合 |
| 發布流程 | 無（**仍缺 `CHANGELOG.md`**、semver、簽章安裝包、升級路徑測試） | semver＋CHANGELOG＋簽章安裝包＋升級路徑測試 |

### 21.2 現在就要避免的工程錯誤（技術陷阱）

| # | 陷阱 | 典型失敗 | 預防（定案） |
|---|---|---|---|
| 1 | 硬體解碼超過 GPU 同時通道上限 | 32 路同解 → NVDEC session 不足、掉幀崩潰 | 溢位自動降級到軟解；**錄影本就走 `-c copy` 不需解碼**，保障錄影優先於監看 |
| 2 | 32 路同時隨機寫磁碟 | 碎片化、IOPS 飽和 | 順序寫（區段連續）、分組提交、僅索引上 SSD、資料目錄與系統碟分離 |
| 3 | SQLite 多執行緒寫鎖 | `locked` 錯誤、阻塞拉流執行緒 | **WAL 模式**＋單一寫入佇列＋ `busy_timeout`；讀寫分離 | 
| 4 | 牆鐘跳動／夏令時 | 區段檔名日期衝突、時間軸錯位 | **全程 UTC 基準**，顯示層才轉本地；NTP 偏差 >5s 記重大事件，不回溯覆寫，下區段續接 |
| 5 | 時區變更 | 資料路徑錯位、歷史搜尋失敗 | 存檔路徑一律 UTC-date（或序號），與顯示時區完全解耦 |
| 6 | 服務 session 0 無法開窗 | 無登入時錄影掛掉無人知 | 已進程分離；驗收：登出狀態下服務照常錄影＋看門狗拉起 |
| 7 | Program Files 防寫 | 更新/錄影寫入失敗 | 資料一律 `C:\HeliVmsData\`（§2.1），設定檔也放資料夾，安裝路徑唯讀 |
| 8 | credential 洩漏 | Tools 預設密碼明文、HMAC secret 硬編碼（Tools 已於 `d23b80a` 移除） | §19 已處置；全面盤點剩餘 credential（DB、SDK、SMTP）集中 `.secrets` 加密保存 |
| 9 | 索引無限成長 | 億級 rows 查詢退化 | retention 配額一併壓縮；定期 `VACUUM`；`EXPLAIN QUERY PLAN` 驗證熱查詢走索引 |
| 10 | `-c copy` 與設備 mux 差異 | 部分品牌 timebase/extradata 異常 → 壞檔 | 品牌驗證矩陣：每品牌 `ffprobe` 檢驗輸出；異常設備走**轉碼 fallback**（§11.2） |
| 11 | fMP4 跨段 seek 撕裂 | 回放邊界頓挫 | 關鍵幀索引已實作（`segment_keyframes`＋`KeyframeProbe`／`SegmentKeyframeRepository`，§3.4；`PlaybackWindow` 已使用）；邊界前補 1 GOP overlay 仍未做，seek 落點由 `PlaybackSeekPlanner` 決定 |
| 12 | native 綁定版本漂移 | FFmpeg 庫 ABI 不符 → 啟動即 crash | 鎖定綁定版本＋啟動自檢庫版本＋此版本納入 CI 矩陣 |

### 21.3 營運與產品缺口

- **監控自身的監控者**：錄影服務死亡的通知來自信任鏈最底層 → 心跳檔 + 看門狗（**已做 M320**：排程每輪寫 `<資料根目錄>\recording.heartbeat`，Agent `WatchdogWorker` 每分鐘判停擺並寫 `recording.watchdog` 稽核、可選 `recording.watchdog.restart_exe` 重啟）；**停擺／恢復轉折外送已做（§59）**：通知中心有設定啟用通道時，`WatchdogWorker` 經 `NotificationService.Enqueue` 送 Webhook／SMTP／MQTT／Push／SNMP／team+；未設定通道時才只落稽核與服務 log
- **日誌衛生**：Serilog RollingFile＋保留天數；禁止影像路徑/密碼/授權碼入 log（隱私＋安全）
- **備份還原演練**：設定＋授權＋索引之備份要求「可還原」；定義 RPO/RTO（例：索引 24h、設定即時），每版手動演練一次
- **真實硬體驗證**：M2 驗收需 ≥1 台 ONVIF（Axis/相容）＋ 1 台品牌（海康／大華），避免「只對模擬流」過關
- **測試訊號來源**：本機 FFmpeg 8.0.1 自造 RTSP 測試流（testsrc/sinelive）做無設備 CI 與基準
- **公鑰輪替**：授權公鑰需可於升級時替換（新版內嵌新公鑰），避免舊版外洩後無法補救
- **多顯示器 DPI 差異**：佈局座標/浮窗在 mixed-DPI 環境驗證（§8.3）
- ~~**介質/檔案損壞自我檢查**：定期抽查錄影片段 `ffprobe`（已在 §15.7，落地為排程任務）~~ — **已做（M318）**：桌面與 Headless Agent 每小時走 `MediaIntegrityCoordinator`，抽查結果寫 `recording.integrity` 稽核（見 §11.1.1）

### 21.4 現有資產衛生（開工前歷史檢討；Tools/ 已於 2026-11-08 整批移除 `d23b80a`）

- ~~`D:\HeliVms` 尚未 git init → 先初始化，再做首次 commit（含 docs/＋Tools/）~~ — 已完成（Tools/ 已於 `d23b80a` 移除）
- `.gitignore`：`**/bin/` `**/obj/` `*.log` `password.dat` `private.key` `*.tmp`
- 清理工具殘留：`LicenseKeyGen` 的 `error*.log` `output*.log`；標記停用（§19.5） — **已完成**（原移入 `Tools/_deprecated/`，其後隨 `Tools/` 整批移除）
- 命名統一：Tools 使用 `HeliVMS.*`、藍圖使用 `HeliVms.*` → 新專案一律 `HeliVms.*`；舊工具遷移時改名（現行 src／tests 統一 `HeliVMS.*`）
- 加入 `.editorconfig`＋.NET 內建 analyzers，CI 將警告視為錯誤，範式（nullable、ImplicitUsings）在 `Directory.Build.props` 全 repo 統一

### 21.5 開工前檢查清單（對應 §13；歷史紀錄，皆已完成）

- [ ] `git init` ＋ `.gitignore` ＋ `Directory.Build.props`（統一 TF/net10.0-windows、nullable、Analyzer）
- [ ] 解決方案結構（§2：App/Core/Media/Decoder/Recording/Alarms/Devices/Storage/Licensing/Shared）
- [ ] CI YAML：build＋單元測試跑通（GitHub Actions）
- [ ] 測試串流：本機 FFmpeg 建虛擬 RTSP（testsrc＋音訊）雙流
- [ ] 授權骨架先行（§19），鎖定公鑰嵌入機制
- [ ] 硬體借用清單：1 台 ONVIF ＋ 1 台海康/大華（M2 驗收前備妥）

> 本節所列不新增功能，皆為「把錯誤在發生前擋掉」的工程治理，併入 M1–M4 執行。
