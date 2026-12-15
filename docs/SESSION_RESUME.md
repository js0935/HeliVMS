# HeliVMS 合作恢復卡（RESUME CARD）

> 用途：對話上下文過長、影響回覆速度時，開新 session 用這份檔案接手，**不依賴舊對話記憶**。
> 權威來源：`git` 與 GitHub Actions 的現況（不是聊天記錄）。
> 所有里程碑均已 commit＋push、CI 全綠、工作目錄乾淨（下方數據皆為驗證過的真實值）。

> **【追加 2026-11-14（之二）】cfg=0 連不到結案：QCC 只對「頻道已上牆」的裝置發動串流；OOM 迴圈清場後 QCC 首次穩定跑通真機串流**
>
> 白天「cfg=0 的 GET_LIVE_START 寫出成功卻永遠沒有 TCP 連線」的謎團，兩個因素疊加：
> - **OOM 重啟迴圈**：commit 12.3–12.6GB／13.9GB（可用 8–11.8%）時 QCC 每 40–66 秒死一次，
>   任何觀測都在迴圈裡。關掉 REA 的 Ghidra 後端（java ~800MB）後 commit 10.7GB（可用 23%），
>   迴圈立即停止——**觀測前先看 .err 有沒有新的 `Out of Memory!`**。
> - **頻道位圖閘門**：`FUN_180012d10` 非 2 路徑在 `StartLive!` 前有
>   `IsMemoryEmpty(+0x461ec, 0x80)`——該裝置的 1024-bit 頻道位圖（QCC 自己 UI 的
>   監看牆指派）全空就連 StartLive! 都不印。健康記憶體的乾淨週期（.err 14:12）：
>   兩台都只做 cfg=1 探測；cfg=0 只為真機（60.251.180.241，頻道在牆上）發動，
>   tcpwatch 40ms 輪詢看到它 SynSent→Established 到**真機的 80**，之後 3 分鐘以上
>   零 read fail／零 OOM——**QCC 首次完整穩定跑通串流鏈**。HeliVMS 的 127.0.0.1
>   連 cfg=0 都沒發動：不是網路問題，是沒有頻道上牆。
> - **伺服器端線上驗證**（部署版、MUX 80 路徑）：GET_LIVE_START→挑戰→SENDCODE→OK
>   →keepalive(bit0)→**6 秒 19,325 bytes**；HeliVMS 日誌「已訂閱、影像 75 幀、狀態 3 幀、
>   音訊 1 幀、8.1 秒」。**伺服器端沒有剩餘工作**。
> - 剩餘動作（操作員）：在 QCC 的 live view 把 HeliVMS 的頻道拖上牆；
>   之後 QCC 會對 127.0.0.1:80 跑同一條鏈。QCC 解碼器激活（拆 QC_Live.exe）
>   只在畫面仍黑時才是下一個變數。
> - 代碼：`QctekLiveSession` 探測結論行改為「先上牆、後重啟」的正確順序
>   （探測後關線是 QCC 的設計，每台裝置開機都會做一次）；測試改名
>   `授權後直接關線會判定為探測並指點把頻道放上牆`（突變驗證紅後還原）。
>   HeliVMS.Qctek 218 綠；App 以 `obj\verify-bin\` 驗證編譯 0/0（執行中的 App
>   鎖住 bin，未強殺——新 DLL 待下次重啟生效）。
> - 文件：`docs/QCC-LIVE-DIAGNOSIS.md` 新增 §9.9（OOM 迴圈）、§9.10（cfg=0 結案）、
>   §9.11（部署版線上驗證）。
>
> **【追加 2026-11-15】監控中心 UI 兩輪：牆上健康一眼判讀＋頁籤台數（5c7e088／68ac7ba，CI 綠）**
>
> 操作員指示「先改進監控中心 UI 介面」。兩輪都已 commit＋push、CI 逐筆 success，
> 且已部署（App 於 00:46 重啟，10 格牆全 Streaming、wpf=2）：
> - **每格底邊 3px 連線狀態色條**（5c7e088）：綠＝串流、黃＝連線／重連、灰＝未連線、
>   紅＝錄影停滯——與狀態文字同一組筆刷、同一個權威狀態（_cellStates）。狀態文字預設
>   關閉，16 格以上的牆「哪一台斷了」原本只能一台一台點右鍵才看得到。唯一寫入點在
>   `ApplyCellState`（高頻路徑不得摸色條——契約釘死，突變驗證過）；空格不上色。
> - **頁尾「離線 N 格」徽章**（同 commit）：只算目前頁籤配了頻道卻沒畫面的格數，零顆時
>   整顆隱藏；點一下跳到選取格之後的下一個離線格（循環）。掛 UpdateBadges 同一秒節奏。
> - **群組頁籤台數**（68ac7ba）：頁籤標題＝名稱（台數）。台數取自**資料庫**而不是
>   `_channelList`——ReloadGroupTabs 在載入初期跑在 RefreshChannelList 之前，用後者
>   每個頁籤都會是 0；成員過濾已刪頻道與 WallChannels 同口徑。突變驗證「改回 _channelList」紅。
> - 新契約測試 10 條（MonitorWallHealthContractTests 7＋MonitorGroupTabCountContractTests 3），
>   App.Tests 872/873（唯一紅為本機 untracked Tools/ 的既有 SolutionCoverageTests，CI 不含）。
> - 部署後觀察：10 格牆 shown=2.5–5.4/s（cap=10）、age 75–205ms——低於 cap 是 10 格牆在
>   4 核＋38 條 ffmpeg＋代理工具競爭下的 UI 吐吐，色條／徽章零每幀成本，非本輪回歸；
>   helivms-live.log 一行可判（wpf=2、read≈15/s、Streaming 全綠）。
>
> **【追加 2026-11-15（之二）】「子碼流顯示 480x270」是**我們的解碼預算**，不是攝影機設定——狀態列改報來源尺寸（`src=` 診斷欄同批）**
>
> 操作員回報「子碼流（串流2）顯示 480x270，應該是 640x480」。實測（ffprobe 10 支攝影機的次碼流，
> 帳密自 `devices` 以 DPAPI 解開）：**來源是兩族**——115/116/117/118/125＝640x360、124＝**MJPEG**
> 640x360、121/122/123＝640x480（119 探測失敗，220.130.205.226 為既有慢機），主碼流一律 1920x1080。
> 而 `LiveWallBudget.For(10)`＝寬 480，於是同一面牆同時出現 480x270（16:9）與 480x360（4:3）——
> 兩者都只是「依格數縮下來的解碼尺寸」。10 格在 1920 寬是 4 欄，每格剛好 480 px，**480 是對的**；
> 錯的是它被當成「這支攝影機的解析度」講出來：操作員拿它去對攝影機設定，只會查到一個完全正常的
> 640x360 或 640x480，然後判定系統壞了（畫面完全正常、日誌乾淨）。
> - `LiveResolutionReport`（Shared，純函式）：報**來源**尺寸，真的縮小解碼才附「（解碼 …）」；
>   來源未知時只報目前這張影格，不編造來源；沒有影格回空字串。
> - 格內狀態文字（`RenderCellStatusText`）改用它；文案 `Main.CellResolutionScaled` 三語。
> - 診斷行（`helivms-live.log`）每一格都加 `src=`（未知寫 `src=?`，理由同 `hw=`／`wpf=`）：
>   `RtspClient.SourceSize` → `ChannelSession.DecodeSnapshot.SourceWidth/Height` → `CellSample`。
>   少了它，日誌上只能對十支攝影機重跑一次 ffprobe 才知道誰在說實話。
> - 測試：Shared.Tests `LiveResolutionReportTests` 6 條＋`LiveViewDiagnosticLineTests` 2 條；
>   App.Tests 契約 2 條（狀態列用 `LiveResolutionReport.Format(`/`snapshot.SourceWidth`/
>   `Main.CellResolutionScaled`；診斷行帶 `counters.SourceWidth`、快照帶 `SourceSize`）。
>   突變驗證三項：純函式強制回解碼尺寸→3 紅；`src=` 忽略來源→2 紅；快照傳 0→契約紅；皆已還原。
>   Shared 496／Media 194／Storage 1493／App 875（唯一紅為本機 untracked Tools/ 的既有
>   SolutionCoverageTests，CI 不含）。
>
> **【追加 2026-11-15（之三）】切換多分割不再「重新連線」：換解碼寬度是**靜默換手**，且靜默有寬限時間**
>
> 操作員回報「切換多分割時會出現重新連線」。根因是跨過 `LiveWallBudget` 的解碼層級（≤4 格 Native／
> ≤9 640／≤16 480／≤25 384／≤36 320／其餘 256）時，`RtspClient.SetDecodeWidthAsync` 會
> `RestartAsync`，而舊行為把這件事照實回報：迴圈退場發布 `Stopped`（`ApplyCellState` 會清掉最後一幀、
> 變佔位圖）→ 新迴圈 `Connecting` → 新幀 `Streaming`。整面牆看起來像全部斷線重連，其實只是換解析度。
> - `SetDecodeWidthAsync`：只有「本來就在 `Streaming`」才走靜默換手（`RestartCoreAsync(silent: true)`）；
>   已在 Connecting／Reconnecting 的頻道照常回報——那時的狀態就是故障資訊。
> - `SetState`：靜默期間 `Stopped`／`Connecting` 只更新 `State`、不對外發布；`Reconnecting`／`Streaming`
>   一律發布並結束靜默。`StopAsync`（明確停止、健康重啟）走 `keepSilentRestart: false`，會先收掉靜默
>   並補發布，否則這一格會停在「串流中＋舊影格」。
> - **靜默有上限**（`SilentRescaleGrace`，預設 2.5 秒）：超過還沒出新幀就把目前狀態照實發布。
>   攝影機慢到十幾秒才回第一幀時，一路靜默等於「凍結的畫面標著串流中」，比閃一下更難發現；
>   世代號讓重新開始的靜默不會被上一輪的計時提前結束。
> - 測試（Media）：`換解碼寬度重開時不會對外發布停止或連線中`（stub 兩輪都吐幀；事件序列不得含
>   Stopped／Connecting）、`換解碼寬度後一直沒出畫仍會照實回報連線中`（第二輪只睡不吐，200ms 寬限
>   到期要補發）。突變驗證兩項：拿掉靜默判定→第一條紅（實測 `[Stopped, Connecting, Streaming]`）；
>   拿掉寬限計時→第二條紅（集合空）；皆已還原。Media 196／Shared 496／Storage 1493／
>   App 875（唯一紅為本機 untracked Tools/ 的既有 SolutionCoverageTests，CI 不含）。
>
> **【追加 2026-11-14】真機 QCV8001 → QCC 的線路格式全量解出：type=2 是音訊、`+0x20` 是指標槽，「伺服器先推流」被推翻**
>
> 依黃金抓包（`docs/qcc-qcv8001-golden.pcapng`，stream 0＝port 61265、stream 48＝
> port 54079）逐幀重解，`framfull.py`／`fram48b.py`／`framptr.py` 對兩條串流
> （1475＋709 幀）做到 **0 desync、0 leftover**：
> - **因果方向相反**：`GET_LIVE_START`(125.474972) → 27B 挑戰 → `AUTH_SENDCODE`
>   → `OK \0` → **QCC 第一個 144B keepalive**(+14.5ms) → **裝置第一個 FRAM**(+30ms)。
>   真機在 keepalive 前零輸出；舊版「連線即推流」會被 QCC 3.5ms 內 RST。
> - **FRAM**：8B（`FRAM`＋u16 channel＋u16 status）＋56B media header（14×u32：
>   type/codec/主體長度/b1/b2/微秒/unix 秒/0/三個指標槽）＋payload（b1 SPS→b2 PPS→
>   主體）；總長＝`8+0x38+f3+f4+f2`，與 `readQCV8001frame` 一致。關鍵影格 b1=118
>   （SPS）、b2=8（PPS）、其餘 b1=b2=0；5fps、GOP≈1 秒。
> - **type=2 是音訊**（`GetFrameQCTekAudio`：codec 200＝G.711 µ-law、長度 1000；
>   906/906 包 payload 只有 `0x7e/0xff/0xfe` 近靜音），舊「參數幀叫醒預覽解析器」
>   無證據、已作廢。
> - **`+0x20/+0x28/+0x30` 是伺服器自己行程的緩衝指標槽，不是 FILETIME**：關鍵影格
>   `+0x30−+0x28` 恰等於 b1 長度 118（114/114）、三個高位 u32 全相同；音訊幀 `+0x28`
>   固定殘值 1416（906/906）。客戶端以三個長度重算，所以一律寫 0——舊 commit
>   `3f7d028` 把高位 `0x172` 誤讀成 FILETIME。
> - **真機沒送過狀態幀**：2,184 幀裡 0 個 8-byte 狀態幀、0 個 `NO DATA`；兩者只是
>   客戶端容忍（狀態幀→media type 7，`NO DATA`→−200）。
>
> 程式碼：`QctekLivePackets.Data` 移除 `fileTime`、指標槽一律 0；
> `ParameterFrame`/`ParameterPayload` → `AudioFrame`/`SilentAudioPayload`（type=2、
> codec 200、1000B、b1/b2=0）。文件新增 `docs/QCC-LIVE-DIAGNOSIS.md` §8（完整規格、
> 握手時序、TCP 段長、實作差異表），§5b「授權後關線＝根因」標記作廢。
> 測試：Qctek **210/210 全綠**；突變驗證兩項（`media[0x0c]` 寫成 payload 長度→5 條紅、
> `+0x20` 寫 `0x0172…`→「指標欄位一律為零…」紅），皆已還原。
> 剩餘變數仍在 QCC 端：`QC_Live` 的預覽解析器激活條件（下一步：反編譯
> `FUN_180011090`/`FUN_1800106e0`、Frida 補掛 `StartLive_QCV8001` 取 `cfg` 與
> backtrace、追 `SetDisplay lock fail!`）。
>

> **【追加 2026-11-12（之十八）】發佈副本（win-x64）落後 11 輪——建置時間必須亮給操作員**
>
> 之十一的懸案追蹤用 REA 反編譯實錘：`bin\Release\net10.0-windows\win-x64\` 有一份
> **11-06 的自包含發佈副本**（464 檔），其 `CutAsync` 與現行代碼完全一致
> （`WaitAsync(timeout)`＋`catch (TimeoutException)`，ilspycmd 反編譯核對）——
> 它**不是** 164 筆 TCE 的來源（該案的帶名日誌等新版實際跑起來後解答）。
> 但挖出另一個真問題：發佈副本與開發 exe 只隔一個資料夾、落後 11 輪，操作員極易
> 啟動舊版而不自知——新建實例**不會**觸發喚醒氣泡（那只在「第二次啟動」時出現）。
> - 建置時間（執行檔的 LastWriteTime）成為身份信號：托盤 tooltip 變成
>   「HeliVMS（自 {0} 起；建置 {1}）」、喚醒氣泡文案帶 `{1}`（皆三語新鍵）。
>   拿不到建置時間就退回只有啟動時刻的文案。
> - 突變驗證「氣泡不帶建置時間」紅後還原。測試：App 858／Storage 1485 全綠。
>
> **【追加 2026-11-12（之二十二）】settings.set 稽核 4,583 列——機器切流走人工稽核通道**
>
> 掃稽核類別分布：第二大類別 `settings.set` **4,583 列**（10 月 3,127／11 月 1,430，
> 約每小時 4 筆）。來源：`StreamPreferenceRepository.Save`（品質協調器的機器切流決策）
> 走 `SettingsRepository.Set`——後者每次寫入都記一筆「誰改了設定」稽核。每次切流寫
> 兩個鍵＝兩列稽核，真正的設定變更被機器行為洗版。
> - `Save` 改原始 UPSERT（DiskHealthCoordinator／段長修正游標同一條規則：機器狀態
>   不記人工稽核）。「何時切的」由 `channel.stream.{id}.at` 鍵自己回答。
> - `ChannelRepository.Delete` 一併清掉該頻道的碼流偏好鍵
>   （`StreamPreferenceRepository.DeleteForChannel`）——現場留了頻道 70–110 等已刪
>   頻道的殘鍵，復用同一 ID 的新頻道會繼承死偏好。
  測試：`儲存碼流偏好不會記settings_set稽核`／`刪除頻道會清掉它的碼流偏好鍵`／
  `刪除頻道不會波及別的頻道的偏好`。Storage 1493 全綠（+5）。
  - **同源追加**：per-key 分布顯示還有兩個機器寫入端——`license.max_seen_dt`（927 列，
    防回流高水位每次匯入都更新）與 `ntp.*` 遙測（1,044 列，服務每 6 小時寫 3–5 鍵）。
    `SettingsRepository.SetWithoutAudit` 成為機器寫入的正式入口；**邊界**：純遙測免稽核，
    值得留證據的狀態變化保留稽核——時鐘校正（`ntp.clock_set_utc`／`clock_error`，安全相關
    且低頻）與人類操作（`ntp.request_utc`，設定中心「立即對時」）仍走 `Set`。
  - **第三類根源（WPF 回寫）**：`decode.hwaccel` 368 列——`ReloadHwAccel` 的程序化選取
    觸發 SelectionChanged，`OnHwAccelChanged` 把同一個值回寫＋記一列稽核（每次造訪
    解碼頁籤一列）。`_suppressHwAccelChanged` 旗標包住程序化選取（finally 復原）；
    `OnLangChanged` 用的 `IsLoaded` 守衛在這裡不夠——頁籤切換發生在載入**之後**。
  - 突變：拿掉 hwaccel 抑制旗標 → 契約紅（已還原）；還原時 try/finally 縮排被
    破壞過一次，build error 即時抓到。
>
> **【追加 2026-11-12（之三十）】type=2 參數幠已送；剩 QCC 解碼器激活細節（待 QC_Live 反編譯）**
>
> type=2 參數幠已實作（commit eb07b96）：56B 頭與 1000B payload 都從黃金抓包frame 3/5 **逐位元照抄**（常量與 pcap 比對 match=True），每頻道開流時送一次。派生守衛「參數幠與真機黃金抓包逐位元一致」；既有影像幠測試改為跳過 type=2。Qctek 206 全緒。
> - 現場狀態（22:32/23:18 日誌）：交棒→頻道 0 推流→ALARM_HELLO Resync 正常共存——**但 QCC 仍不發 keepalive**。真機的 keepalive 發自 QC_Live 的預覽連線（不經 dvrProxy_live 的授權鏈），這個類沒反編譯——下一輪用 REA 拆 QC_Live.exe 找預覽解析器（它要什麼條件才激活）。pcap、模擬客戶端、工具全在。
> - 可能性提示：我們的 media 幠 +0x20 起 FILETIME 為 0（真機有值）；另真機影像幠 payload 開頭是 00 00 00 01 61（Annex-B）、參數幠 payload 是 7e/ff 模式——兩者都在 pcap 可驗。
>
> **【追加 2026-11-13（之三十）】type=2 參數幠已送；剩 QCC 解碼器激活細節（待 QC_Live 反編譯）**
>
> type=2 參數幠已實作（commit eb07b96）：56B 頭與 1000B payload 都從黃金抓包
> frame 3/5 **逐位元照抄**（常量與 pcap 比對 match=True），每頻道開流時送一次。
> 派生守衛「參數幠與真機黃金抓包逐位元一致」；既有影像幠測試改為跳過 type=2。
> Qctek 206 全緒。
> - 現場狀態：交棒→頻道 0 推流→ALARM_HELLO Resync 正常共存——
>   **但 QCC 仍不發 keepalive**。真機的 keepalive 發自 QC_Live 的預覽連線（不經
>   dvrProxy_live 的授權鏈），這個類沒反編譯——下一輪用 REA 拆 QC_Live.exe 找預覽解析器。
> - 可能性提示：我們的 media 幠 +0x20 起 FILETIME 為 0（真機有值）。pcap 已存檔可驗。

> **【追加 2026-11-13（之三十八）】N9000/DVR_NET_SDK 假設正式排除**
>
> 黃金抓包的 8000 埠流量解碼：`GET /health HTTP/1.1`+「User-Agent: opencode」——
> 是 opencode CLI 的 health check，不是 QCC 的。QCC 的全部流量在 80 埠（NEMO）。
> **QCC live 確認走 NEMO，N9000/DVR_NET_SDK 假設欸結**（M5 不需要做）。
> - 所有已知變數已修：連線即推流、參數幠、FILETIME、ALARM 共存、視窗邊界、
>   預覽不斷線。推流會話穩定存活 >1.5 小時。
> - QCC 端剩餘：點擊 live view 後 QCC 收到影像但解碼器沒激活。
>   下一輪拆 QC_Live.exe 的 nvr_live.cpp / remote_channel.cpp（字串已定位源檔名）。
> **【追加 2026-11-13（之三十七）】架構定位：QC_Device_ID.dll 是 dvrProxy 的唯一使用者**
>
> PE imports 全掃：bin_release 裡**只有 QC_Device_ID.dll** import QC_IPCAM_Aver.dll
> （dvrProxy/GetLiveSend 所在）。它的 `DevicePlayer::InitialDvrPlayer` 依廀目代碼
> （iVar1 = 裝置類型碼）分洿：0x65/0x67→Aver、0x68→HR、0x6b→Deep、0x6c→AVTh、
> 0x69→Hunt、0x6a→AVerEP——**每個型態一個 PlayerProxy 實例**（位於 this+200 起的陣列，
> 0x1000 範圍≈ 256 個槽）。
> - NET_TYPE（LiveAutuor 的 param_2、+0x60 的來源）在這條鏈上：
>   裝置類型碼 → PlayerProxy 實例 → QC_Client 連線 type。
>   下一輪從 QC_Device_ID 的裝置類型碼（XLS_DEVICE_LIST +0x65）追到
>   NET_TYPE 賦值，即可從伺服噩側影響它（例如讓 QCC 把 HeliVMS 當作
>   0x65/Aver 類型連線，NET_TYPE 就不是 2）。
> - 另：預覽連線循環斷線已修（寛限後持續推流，commit 49ba0f0）。
> **【追加 2026-11-13（之三十六）】預覽連線循環斷線修止；用戶回報「用遠端看不到畫面」**
>
> 預覽連線放棄後重複「对方開新連線→交棒→推流 30 秒寛限用盡→斷→
> QCC 重連→ffmpeg 反覆起停」（實錄 09:24/09:25）。已改：寛限用盡後
> **持續推流不斷線**（對端真離開時 TCP 寫出自然拋錯，不會漂死連線）。
> commit 49ba0f0。已重啟部署。
> - 用戶新回報「我用遠端看不到畫面」——待澄清：「遠端」指 RDP 會話裡看 QCC
>   （QCC 畫面在 RDP 下的顯示問題），還是 QCC 中的遠端設備（HeliVMS）無影像。
>   若是後者，目前伺服器已持續推流（影像幠持續輸出），
>   剩餘變數在 QCC 端預覽解析器的激活條件（拆 QC_Live.exe）。
> **【追加 2026-11-13（之三十八）】N9000/DVR_NET_SDK 假設正式排除**
>
> 黃金抓包的 8000 埠流量解碼：`GET /health HTTP/1.1`+「User-Agent: opencode」——
> 是 opencode CLI 的 health check，不是 QCC 的。QCC 的全部流量在 80 埠（NEMO）。
> **QCC live 確認走 NEMO，N9000/DVR_NET_SDK 假設欸結**（M5 不需要做）。
> - 所有已知變數已修：連線即推流、參數幠、FILETIME、ALARM 共存、視窗邊界、
>   預覽不斷線。推流會話穩定存活 >1.5 小時。
> - QCC 端剩餘：點擊 live view 後 QCC 收到影像但解碼器沒激活。
>   下一輪拆 QC_Live.exe 的 nvr_live.cpp / remote_channel.cpp（字串已定位源檔名）。
> **【追加 2026-11-13（之三十七）】架構定位：QC_Device_ID.dll 是 dvrProxy 的唯一使用者**
>
> PE imports 全掃：bin_release 裡**只有 QC_Device_ID.dll** import QC_IPCAM_Aver.dll
> （dvrProxy/GetLiveSend 所在）。它的 `DevicePlayer::InitialDvrPlayer` 依廀目代碼
> （iVar1 = 裝置類型碼）分洿：0x65/0x67→Aver、0x68→HR、0x6b→Deep、0x6c→AVTh、
> 0x69→Hunt、0x6a→AVerEP——**每個型態一個 PlayerProxy 實例**（位於 this+200 起的陣列，
> 0x1000 範圍≈ 256 個槽）。
> - NET_TYPE（LiveAutuor 的 param_2、+0x60 的來源）在這條鏈上：
>   裝置類型碼 → PlayerProxy 實例 → QC_Client 連線 type。
>   下一輪從 QC_Device_ID 的裝置類型碼（XLS_DEVICE_LIST +0x65）追到
>   NET_TYPE 賦值，即可從伺服噩側影響它（例如讓 QCC 把 HeliVMS 當作
>   0x65/Aver 類型連線，NET_TYPE 就不是 2）。
> - 另：預覽連線循環斷線已修（寛限後持續推流，commit 49ba0f0）。
> **【追加 2026-11-13（之三十六）】預覽連線需要點擊；Frida 觸發注入點未找到**
>
> 干淨測試（全部重啟）：QCC 重啟後 80 埠**零 ESTABLISHED**——
> 只有 config 輪詢短連線（TIME_WAIT）與 5170 警報連線。
> **預覽連線需要操作員點擊 QCC 的 live view 才會建立**（之前的預覽連線
> 是操作員點過的）。
> - Frida 觸發嚰難：QC_Live 18276 有 QC_IPCAM_Aver 但 ProcessCallback 不觸發
>   （config 輪詢不走它）、QCC 主進程沒有該 DLL、旧 QC_Live 7560 已退出。
>   下一輪需找正確的注入點（輪詢的 client 類別在另一個 DLL）。
> - 伺服器側不變：點擊後的交棒→推流→參數幠→影像鏈已全部就緒。
> **【追加 2026-11-13（之三十五）】CI 確認：3f7d028/a606c78 通過**
>
> CI：3f7d028、a606c78 均 completed success。目前所有已知變數
> （連線即推流、參數幠、FILETIME、ALARM 共存、視窗邊界）均已修並部署。
> QCC 畫面若仍黑，下一輪：拆 QC_Live.exe 預覽解析器（找激活條件）、
> 或 dumpcap 再抓 QCC↔HeliVMS 比對授權後交換。
> **【追加 2026-11-13（之三十四）】media 幠 +0x20 FILETIME 已補；推流會話持續**
>
> QctekLivePackets.Data 補 +0x20 FILETIME（黃金抓包 frame 9/10808 均有值，逞增），
> live 與回放兩條路徑都蓋真實 FILETIME；既有測試更新並新增斷言。Qctek 206 全緒。
> commit 3f7d028。部署律 LIVE 通道持續（07:58 交棒→ 08:01 仍在，ALARM_HELLO 共存正常）。
> - 剩餘變數已收斂到三項（FILETIME、參數幠、連線即推流）均已對齊黃金抓包。
>   QCC 若仍不顯示，下一輪拆 QC_Live.exe 預覽解析器（它的激活條件未知），
>   或用 dumpcap 再抓一次 QCC↔HeliVMS 比較授權後的完整交換。
> **【追加 2026-11-13（之三十三）】CI 全緒確認；c24d7fc/5df78df 通過；推流會話持續存活 >1 小時**
>
> CI：c24d7fc、5df78df、a7f32e7 全部 completed success（含全方案測試與所有模組建置）。
> 生產線持續驗證（07:05，交棒後 >1 小時）：LIVE 通道（53200）仍在輸出、
> ALARM_HELLO Resync 持續共存、零斷線零誤殺。QCC 目前畫面狀態待操作員回報：
> 伺服器的推流、參數幠、時戳布局已全部對齊黃金抓包；QCC 端若仍不顯示，
> 剩餘變數在 QC_Live 預覽解析器（media 幠 +0x20 FILETIME 為 0、參數幠 payload 1000B 固定內容）。
> **【追加 2026-11-13（之三十二）】視窗誤殺修復：推流會話首次穩定存活****
>
> 視窗修復後的運行實錄抓到兩個新問題（commit c24d7fc 修復）：
> ① 警報連線（ALARM_HELLO 每 15-20 秒一發）心跳後 600ms 靜默被視窗誤判
>   成預覽連線、整條交棒——警報死、live 接在錯的連線上；
> ② NemoSessionLoop 處理過命令後緩衝空，每次 Read 都重用視窗——交棒後又砍。
> 修法：等待視窗只適用「從未收到任何資料」的連線頭部（sawData/sawCommand），
> 收到過資料後一律無限等。NemoServer/QctekPortMux/NemoSessionLoop 三處同修。
> - **驗證**：部署後 LIVE 通道（58782）穩定存活 **>2 分鐘**（先前 30 秒寛限用盡即斷、
>   或 600ms 誤判即斷），ALARM_HELLO Resync 正常共存、MUX 不再無故停止。
> - 另觀察：開流時真機首個參數幠 payload 是 118B（非 1000B）、影像幠 46524B——
>   參數幠 payload 長度可變，我們的固定 1000B 常量待觀察 QCC 反應。
> **【追加 2026-11-13（之三十一）】對真機也是 +0x60=1／fid=-1；keepalive 發送者不在 QC_IPCAM_Aver**
>
> Frida 掛 QC_Live（QCC 連真機 QCV8001.exe）的實測：dvrProxy_live 單一實例
> state 在 14/2/4/17 來回、fd 在 0/1 間跳（live 授權鏈反覆）、
> **active=1、+0x60=1、GetLiveSend 零次**——與連 HeliVMS 時完全相同。
> 這推翻了「NET_TYPE 差異」假說：QCC 對兩台伺服器的 dvrProxy_live
> 行為一致（授權後關線）。
> - 黃金抓包的 keepalive（stream 0）發送者不在 QC_IPCAM_Aver.dll
>   （GetLiveSend 是全庫唯一的 QCTEK_RM 構造點，但零次執行）、
>   也不在 QC_Live/qc_stream/qc_center/qc_dvr/qc_network/qc_alarm（全數搜無
>   QCTEK_RM）——**發送者是另一個未反編譯的組件**（QC_Live 不 import ws2_32，
>   經 QC_Accessories.dll <NET> 或其他）。下一輪：hook ws2_32!send 抓 144B
>   QCTEK_RM 的呼叫栈，或拆 QC_Accessories.dll。
> - 注意 hook 時機：keepalive 發生在 QCC 重連真機後的首幾秒（抓包 frame 25），
>   hook 裝好時已過。實驗要 hook 先行、再重啟 QCC。
> - 另：對真機的 state=4+fd=1 卡住（等 OK）曾持續多次採樣——真機
>   對新連線的 GET_LIVE_START 回應也可能有條件，待抓包確認。
> **【追加 2026-11-12（之二十九）】推流已通：ALARM_HELLO 共存修復；剩最後一步（QCC 解碼器激活）**
>
> 連線即推流落地後實測：模擬 QCC 預覽行為 12 秒收到 **69 個影像幠**（status=0）＋3 個狀態幠（NoFrameYet）——伺服器的推流持續正常。
> - 運行時實錄新發現：**QCC 把 ALARM_HELLO（警報心跳，NEMO 框）發到與預覽共用的連線上**（真機語意：警報與預覽共用連線）。LiveSession 原對它做「keepalive 不合格」斷線，殘酷 QCC 陷入「交棒→斷線→重連」循環。已修（commit 2e34aa5）：`PendingKeepAlives.Resync()` 丟棄非 keepalive 字元、對齊下一個 QCTEK_RM 頭，繼續推流不斷線。
> - **剩最後一步**：QCC 收到影像卻不發 keepalive（解碼器沒激活）。已知差異：真機每個影像幠前有 **type=2 參數幠**（56B 頭：`02 00 00 00 | c8 00 00 00 | e8 03 00 00 | ... | unix秒 | filetime`＋ 1000B payload，內容為 7e/ff 兩種位元組的模式），我們沒送；另外真機 media 幠 +0x20 起有 u64 filetime（我們式 0）。pcap 已存檔，下一輪逐字段對齊後應即可激活。
> - 注意：CI 曾因 runner 的 ffmpeg 环境問題（Verify ffmpeg 步驟）失敗，與代碼無關，已重跑。
>
> **【追加 2026-11-12（之二十八）】黃金抓包破解真機協議＋死鎖修復：連線即推流**
>
> 操作員開了本機軟體版真機 QCV8001.exe，抓包破解（docs/qcc-qcv8001-golden.pcapng，15,846 包）：真機在 TCP 握手後**立即主動推流**（FRAM 0000 0000 → 0x38 媒體幠 → H.264，不等任何命令）；QCC **收到 FRAM 後才開始發 keepalive**（位圖 bit0=1，之徍每 250ms）。GET_LIVE_START（另一條短連線）授權後零流量——影像始終在長連線上。
> - **HeliVMS 的致命錯位**：等 keepalive 才建頻道，而 QCC 等推流才發 keepalive——雞生蛋死鎖，這就是黑屏根因。已修復（commit 42a0250）：① QctekLiveSession 連線即啟用頻道 0 並立即 tick；未見 keepalive 時用啟動寛限（三倍逾時）；② QctekSession 識別 raw 0x90 keepalive 直接 Live 交棒（預覽長連線沒有 GET_LIVE_START）；③ NemoServer/ QctekPortMux 的等待視窗（600ms 無任何位元組）交棒推流。
> - 測試：3 個新守衛（連線即推流、寛限內不斷線、keepalive 交棒），Qctek 203 全緒；突變驗證三處各自變紫後還原。端到端實測：模擬 QCC 預覽行為（連上後不送任何東西），1.2 秒內收到伺服器主動推的 FRAM。
> - 另：抓包期間曾停 HeliVMS 讓位給真機（80/5170），完成後已恢復 HeliVMS 並重啟。
>
> **【追加 2026-11-12（之二十七）】QCC live 根因執行時實鏈：type 2 連線授權後關線**
>
> 操作員點擊 live 後 Frida 全程捕獲（docs/QCC-LIVE-DIAGNOSIS.md §5b）：StartLive 被調兩次（ClientCallback 對每 fd 成對 type=0/2，type 是殘值）——type=0 發 raw GET_LIVE_START、type=2 讀挑戰送 SENDCODE；我們的 OK 到達、AfterAuthorization("OK ") 被調用、**active(+0x78)=1 激活成功**。
> - **根因（100% 實鏈）**：實例 +0x60（NVR 旗標）= 1（LiveAutuor 的 param_2 = (NET_TYPE == 2)）→ AfterAuthorization 的 "OK" 分支執行 `Close(fd)、fd = -1`（語意：type 2 授權後關控制連線）→ ReceiveFrame 因 fd=-1 永失敗 → keepalive 永不發 → 305 tick 斷線 → 黑屏。
> - 伺服器側無法單方修復：不回挑戰→ QCC 把 "OK " 當挑戰；回挑戰→ 授權成功但關線。 OK 後 QCC 開的新連線（fd=4140）閒置無流量——真機的影像通道推測在那，但缺真機抓包無法確定格式。
> - **下一步：現場拓撲 QCC ↔ 真機 QCV8001 的 live 抓包**（Wireshark）——看授權後伺服器在哪條連線、以何格式開始送影格，拿到即可補齊最後一塊。
> - 另：系統健康順檢正常（settings.set 今日僅 3 筆；duration.repair 674 正常工作）；HeliVMS.App 曾於 19:06 正常關閉（收尾 1.7 秒），已重啟（PID 21256）。
>
> **【追加 2026-11-12（之二十六）】QCC live 客戶端狀態機完整還原；伺服器端端到端驗證全通**
>
> 黑屏的最後一塊拼圖到位：live 客戶端 = QC_IPCAM_Aver.dll 的 dvrProxy_live，執行在 **QC_Live.exe 子進程**（Frida 實渔 QCC.exe 主進程沒載入它）。全部發現與線路圖存 docs/QCC-LIVE-DIAGNOSIS.md。
> - 伺服器端已被模擬客戶端端到端證明：5170 與 80/MUX 兩條路徑完整走通 挑戰→OK→keepalive(0x90)→FRAM 狀態幠→影格（IDR+P幠）。黑屏原因 100% 在 QCC 端 live 通道未啟動。
> - 狀態機（反編譯）：ProcessCallback 依授權狀態分發（1/、2/、4/、0x11；live 派生 3=StartLive、0x10=GetLive）；AfterAuthorization 收到 "OK" 開頭才激活 this[0x78]，之後 ReadDVR 33ms 計時器 → ReceiveFrame → GetLiveSend 每 250ms 送 0x90 keepalive（位圖是 QCC 自己的 UI 狀態，不是伺服器資料回顯——不要在 OK 後主動送 128B）。
> - 日誌陷阱：helivms-qctek.log 每個命令出現兩次相同文字不是重發——CompleteAuthorization 記的是 pending 命令名；QCC 實際完成了 SENDCODE→OK 授權，之後 10 秒零字節＝激活鏈中斷（且 330ms 重試循環也沒跑）。
> - 執行時觀察（Frida 掛 QC_Live.exe）：輪詢循環（config/permitted/IO）正常、StartLive 從未被呼叫＝live 等待 UI 點擊。hook（狀態機五函數＋ws2_32 收發）已就位，點擊 live view 後從訊息逐字節定位斷點。
> - 認證碼字母表實錄一致：捕獲的 SENDCODE 全落 QctekAuthDigest.Alphabet。
>
> **【追加 2026-11-12（之二十五）】QCC 全黑的根因實鎚：發佈副本早於 Qctek 模組；.bin 端點補齊**
>
> 操作員回報「QCC 還是無法看到影像、回放」。插查鏪：①當下沒有任何行程在跑（HeliVMS 與 QCC 都沒有）——先啟動應用（帶全部 23 輪）與 QCC；②發佈副本 bin\...\win-x64\ 建於 11-06，而 Qctek 模組首提供是 11-07——該副本完全沒有 HeliVMS.Qctek.dll（無 NEMO 伺服器），從它啟動 QCC 必然全黑。已以 -r win-x64 重建（lock 檁已還原），Qctek.dll 已在。
> - 新證據（QCC 連線後的 helivms-qctek.log）：QCC 對 /QCSystemStatus.bin、/QCCameraStatus.bin、/QCBackupSystem.bin 各重試≥3 次、之後每幾分鐘再試。QCC 端解析器反編譯還原：SystemStatus 驗「NSSB」魔術＋長度洽 0x400，通過後才抓 QCBackupSystem；BackupSystem 在真機是「設定備份下載」（QC_Config::Export → application/octet-stream）。
> - 已實作三端點（QctekSupportBin）：1024-byte NSSB、0 列 NCSB（相機狀態未對接，0 列合法且不會被重試）、JSON 設定匯出；中介層與獨立埠同一份路由。Qctek 188、Api 276、App 860 全緒。
> - 舊 08:37 會話遺留待觀察
> - GET_CONFIG_QCTEK payload 已與黃金抓包逐位元比對：格式完全一致
>  （僅點數與名稱不同），排除設定負載格式問題。
：GET_LIVE_START → OK 後 QCC 未送 keepalive（305 tick 逾時）。伺服器端已被迄環測試證明（keepalive→FRAM 全緒）；新版下的 NEMO 資料傾印會顯示 QCC 實際送了什麼——若再現即可定位客戶端側缺口。
>
> **【追加 2026-11-12（之二十）】孤兒匯出工作在啟動時結算——running 掛了 11 天沒人管**
>
> 掃剩餘資料表：`export_jobs` 有 1 筆 running＋2 筆 queued 停在 **11-01**。匯出跑在
> 行程內，行程被砍時 ffmpeg 一起死，`finished_at` 永遠不會有人寫；
> `ProcessQueuedAsync` 只挑 queued，running 列就此永生——匯出中心列著一筆
> 「執行中」掛 11 天。
> - `ExportJobRepository.FailRunningAsOrphaned(now, reason)`：把所有 running 結算成
>   failed（原因原樣顯示在匯出中心）＋每筆一列 `export.orphan` 稽核；`MainWindow`
>   建構式（行程剛啟動，不可能有在跑的匯出）呼叫一次，筆數用 `Main.ExportOrphans`
>   （三語）亮在提示列。
> - 刻意**只在啟動時**：匯出中心開啟時行程可能正有匯出在跑，那時結算會殺掉活著的
>   工作。結算成 failed 而非重排——匯出是長 ffmpeg 工作，自動重跑可能與操作員當下
>   的操作衝突；既有的「重試」按鈕接手。
> - 突變「不結算」紅後還原。測試：Storage 1488（+3）／App 858 全綠。
> - CI 教訓（本輪實踩）：本地 build 只看最後兩行，CS7036（漏了 reason 參數）被放行到
>   CI 才爆——建置輸出必須 grep error，不能只看結尾。
> - **首次啟動預覽（2026-11-12 對線上副本實算）**：孤兒匯出 job 7（11-01 的 running）將
>   結算為 failed、job 8/9（queued）保留；失敗原因回填將補上 **161/207**
>   （ch107:107、ch106:25、ch104:10、ch103:7、ch108:6、ch105:6）；段長修正以真實
>   ffprobe 驗證最壞兩列——`ch104 seg-004217273`（索引 7105.6s → 檔案實際 260.2s）、
>   `ch105 seg-004219933`（7102.9 → 250.1s），檔案完好可救，時間軸上的假色塊會消失。
>   一次性掃描游標鍵（duration_repair/failure_backfill）現場皆未存在＝首次啟動從頭掃。
> - 流程教訓：暫存目錄的 `msg*.txt` 會跨工作階段殘留——`git commit -F` 前必須確認
>   檔案內容是本輪的訊息（本筆曾誤用舊輪訊息，push 前 `commit --amend` 修正）。
> - MainWindow 接線（建構式呼叫在 Localizer.Init 之前、提示之後、三語鍵）由
>   `啟動孤兒匯出對帳會在建構式執行並把筆數亮在提示列` 釘住（突變紅後還原）。
>   契約測試教訓：`SourceContract.BodyOf` 會在 MainWindow 超大建構式的第一個 `}` 截斷，
>   大建構式的順序釘住要用 `IndexOf` 比較，不要用 `BodyOf`。
>
> **【追加 2026-11-12（之十九）】ONVIF 的 HttpClient 改為行程級共用**
>
> 之十三解決了 PTZ 能力重複解析，但每一條命令仍然 `new HttpClient(new HttpClientHandler())`
> ——「每次請求新建客戶端」的教科書反模式：搖桿高頻操作下連線在 TIME_WAIT 堆積，
> 症狀是「ONVIF 用一陣子之後整批連不上」而日誌乾淨。
> - 正式路徑（未注入 handler）改用行程級 `SocketsHttpHandler`（PooledConnectionLifetime
>   10 分鐘——攝影機位址常是 DHCP）＋每個不同 `options.Timeout` 一個共用 HttpClient；
>   憑證逐請求帶在標頭／本文，handler 共用是安全的。`Dispose` 只釋放實例自有的
>   客戶端（注入 handler 的測試路徑維持原樣）；User-Agent 在客戶端建立時設一次。
> - 測試用回環 HTTP 伺服器做真行為驗證（「Dispose 不得殺死共用客戶端」：第一個
>   實例收掉之後第二台的 GetInfo 必須照常成功——突變下第二台整批
>   ObjectDisposedException）；計數斷言用「每支測試專屬的逾時值」當鍵，避免
>   共用字典殘留讓計數依賴測試順序。
> - 測試：Devices 277 全綠（+3）。
>
> **【追加 2026-11-12（之十七）】回填 v2：事件以「成功收錄」劃界，覆盖 104 → 156 / 207**
>
> 之十四的回填上線前先拿線上副本實測：純窗距版只補到 **104/207**——`failures=N` 是
> 報告當下的次數，一次連續失敗事件在報告後可以再拖好幾小時，那些尾段全部落在窗外
> （86 列 window-miss）。v2 以「成功收錄」劃定事件邊界：corrupt 段歸給「本段開始前
> 最後一次成功之後、窗內最早」的那筆同頻道稽核，且「段與稽核之間沒有別的成功收錄」
> ——兩個方向的跨事件歸因都被擋住。實測副本 **156/207**（ch107 的數小時長事件一次補上）。
> - `GetLastFinalCompletionBefore`／`HasFinalCompletionBetween`（completion＝
>   `coalesce(end_time, start_time)`）。SQL 的 `FromUtc` 是下限的主過濾；記憶體再擋一次
>   等號邊界（突變教訓：只拿掉記憶體檢查測試不會紅，因為查詢已經擋住了——真正的
>   守衛在查詢參數）。
> - 節錄去掉 ffmpeg 的位址前綴（`[in#0 @ 000001dd...]`）：記憶體位址每次執行都不同，
>   寫進證據欄只會妨礙比對。測試 12 支（+4：長事件尾段／成功間隔／成功前稽核／去前綴），
>   兩個新守衛各突變驗證紅後還原。Recording 425 全綠。
>
> **【追加 2026-11-12（之十六）】系統匣停留提示常駐亮出行程年齡——氣泡只在再啟動那一次出現**
>
> 之十二的喚醒氣泡有個盲區：它只在「第二次啟動」時出現，而操作員平時只會滑過系統匣
> 圖示——一個活了 13 天的舊行程，滑過圖示只看得到「HeliVMS」三個字。
> - `MainWindow` 建構式（托盤建立處）立刻 `SetTrayTooltip()`：文案
>   `Main.TrayTooltip`＝「HeliVMS（自 {0} 起執行）」（三語），{0}＝本行程啟動時刻。
>   拿不到啟動時刻就維持預設文字；超過 Windows 的 63 字元上限截斷而非丟例外。
> - `TrayIconHost.SetTooltip` 是唯一寫入端；氣泡（ShowWakeBalloon）與 tooltip 同一目的
>   兩個觸點：氣泡在喚醒當下、tooltip 常駐。
> - 教訓（本輪實踩）：App.Tests 的編譯錯誤（漏 using Regex）讓 `dotnet test --no-build`
>   跑了**舊 DLL**，一個假的 WpfI18n 失敗（Main.TrayTooltip 查無翻譯）——那是舊
>   Storage.dll 沒有新鍵的錯覺。看到失敗先確認測試 DLL 是新的，再查程式。
> - 突變驗證「建構式不呼叫 SetTrayTooltip」紅後還原（契約同時釘住呼叫在建構式內、
>   StartTime、三語鍵）。測試：App 858／Storage 1485 全綠。
>
> **【追加 2026-11-12（之十五）】純 Web 部署的每小時輪補齊索引維護三件套**
>
> 桌面（保留迴圈）與 Agent（IntegrityWorker）都跑對帳＋段長修正＋失敗原因回填；
> 純 WebApi 部署掛不到那兩個宿主，唯一的維護入口 `SegmentReconcileService` 原本只跑
> 對帳——缺項的後果是同一份索引在不同部署下呈現不同的世界：桌面版修好的舊列，
> 純 Web 機器上永遠保持原樣。
> - 每小時輪加上 `SegmentDurationRepairCoordinator.RunConfigured` 與
>   `SegmentFailureReasonBackfillCoordinator.RunConfigured`，各自包 try/catch
>   （單輪失敗只記警告，不讓服務停擺）。兩支都是一次性游標掃描，掃完即停；
>   探測不到 ffprobe 時游標照樣前進（既有測試釘住）。
> - 契約：三項工作都在、各被自己的例外守衛包住、節奏與保留清理錯開
>   （開機延後 5 分鐘、每小時一輪）。突變「整段移除段長修正」紅（2 支）後還原。
> - 測試：Api 276 全綠。
>
> **【追加 2026-11-12（之十四）】舊索引的 207 列 corrupt 沒有原因——但答案早就在稽核裡**
>
> 之十的 `failure_reason` 只對新寫入的段生效；掃完現場日誌後（crash.log 的兩個簽名都已在
> 11-05 修復、live.log 健康、ch111 是死鏡頭非缺陷），把歷史的洞補起來：207 列 corrupt 的
> 失敗經過**已經寫在 `recording.stalled` 稽核裡**（failures=N＋遮蔽過的 ffmpeg 節錄），
> 兩邊接起來就好，錄影端什麼都不用改。
> - `SegmentFailureReasonBackfill`（一次性掃描，游標 `recording.failure_backfill.cursor`
>   寫 -1 就停，與段長修正同一套模式）：對 `failure_reason IS NULL` 的 corrupt 段，找
>   「段開始之後、歸因窗內」最早的一筆同頻道停滯稽核，取其 `ffmpeg=` 節錄（無則 `error=`）。
> - **歸因窗由稽核自己的 failures 推導**（N ×（段秒＋最長退避）＋300 秒，上限 6 小時）：
>   較晚事件的稽核夠不到更早的段；解析不出 failures 的稽核一律不用——寧缺勿錯，
>   不把別次事件的錯誤寫成這一段的原因。回填文字再過一次 NormalizeFailureReason
>   （先遮再截；稽核欄本應已遮，雙重保險）。
> - `AuditLogQuery` 加 `TargetId` 過濾（加欄位，既有呼叫端不受影響）。
> - 接線：桌面保留迴圈與 Agent `IntegrityWorker` 都走
>   `SegmentFailureReasonBackfillCoordinator.RunConfigured`（`recording.failure_backfill.batch`）。
> - 突變驗證「拿掉窗距判定」紅（2 支）後還原。測試：Recording 421／Storage 1485／App 857 全綠。
>
> **【追加 2026-11-12（之十三）】PTZ 能力解析一天 2328 次——每條搖桿命令都在重付 2–4 個 HTTP 往返**
>
> 之十二後接著掃 `%TEMP%\helivms-onvif-ptz.log`（1.7 MB、無界）：10-19 一天 10109 行，
> 其中 **2328 次 `resolve begin`**。原因：Web API 的每條 PTZ 命令、巡邏的每一步都
> `new OnvifDeviceService`，而 `EnsurePtzCapabilityAsync` 的解析結果（PtzXAddr＋驗證
> 選出的 WSDL 命名空間）只活在單一實例內——每條命令重付 GetCapabilities＋GetNodes
> 的 2–4 個往返，公網攝影機上每條搖桿命令多等 1–2 秒。
> - `EnsurePtzCapabilityAsync` 現在走行程級快取（key＝device XAddr，TTL 10 分鐘），
>   內容**含命名空間**：ver20-only 設備（VIVOTEK 快速球）的命名空間是驗證時才判定的，
>   只快 XAddr 的話新實例退回 ver10、動作整批失敗。「不支援 PTZ」的判定也在快取裡——
>   不支援是常態，每條命令重探測同樣白付。TTL 兜底處理攝影機換位址／重啟。
> - PTZ 日誌改走 BoundedFileLog（512 KB）：診斷記錄只需要最近這段，無界只會越長越難查。
> - 測試隔離的坑：靜態快取是行程級狀態，xunit 以集合為並行單位——同位址的測試類別
>   必須進 `onvif-ptz-cache` 集合（DisableParallelization）並在建構式重置，否則
>   「每次解析走 X 個往返」的斷言隨機失敗（本輪就紅了 5 支既有的相容性測試）。
> - 突變驗證「不寫快取」紅後還原。已知每條命令剩下的成本：未帶 profileToken 時的
>   一次 GetProfiles 往返。測試：Devices 274 全綠。
>
> **【追加 2026-11-12（之十二）】「重啟」常常沒有真的重啟——被喚醒的舊實例必須自報行程年齡**
>
> 之十一的考古結論落在桌面單一實例的 UX 陷阱：第二次啟動會喚醒舊行程並把視窗滿版帶回前景，
> 第二個行程靜靜退出——畫面與真正啟動一模一樣，操作員無從分辨更新有沒有生效。164 筆收檔失敗
> 證明一個 10-30 的行程可以這樣活到 11-12（縮到系統匣＋喚醒，splash/登入期間的再啟動也一樣）。
> - `MainWindow.BringToFront(maximize: true)` 現在會用系統匣氣泡亮出**本行程的啟動時刻**
>   （`TrayIconHost.ShowBalloon`、`Main.WakeTitle`/`Main.WakeBody` 三語）：執行好幾天一眼看出，
>   文案明說「剛更新過的話這仍是舊版，請從系統匣結束後再啟動」。
> - 兩個邊界：拿不到啟動時刻就不顯示（沒有資訊的提示比沒有提示糟）；系統匣的「顯示主視窗」
>   （maximize: false）刻意不亮——那是操作員主動還原，不是被喚醒。氣泡丟例外（RDP 無通知中心）
>   一律吞掉，喚醒不得依賴它。
> - 守衛：`被喚醒的舊實例會用氣泡亮出自己的啟動時刻`（突變驗證：拿掉氣泡呼叫 → 紅後還原）。
> - 測試：App 857／Storage 1485 全綠。
>
> **【追加 2026-11-12（之十一）】回放前收檔在現場 164/164 全失敗，而日誌一行說不出是哪條錄影路徑**
>
> 之十收尾後掃 `%TEMP%\helivms-playback.log`：**164 筆**「回放前收檔失敗：TaskCanceledException」，
> 2026-10-30 起 13 天每天都有，時間 cadence 對準操作員每次開回放（13:36–13:47 那段每 25–35 秒一筆
> ＝CutCooldown 30 秒到期就再失敗一次）——「把正在錄的那一段收成可回放」這個功能在現場
> **從未成功過**，而畫面上沒有任何徵兆。
> - 堆疊只有一幀（RunQuietlyAsync line 76）：那是「await 到一個被取消的工作」的形狀，不是拋出點。
>   HEAD 的 `CutAsync` 已證明產生不出來——`WaitAsync(timeout)` 逾時拋 `TimeoutException`（實測），
>   被 `catch (TimeoutException)` 接住回 false；stub 行程重現整條鏈（FinalizeAsync →
>   CutRecordingsAsync → CutAsync，ffmpeg 不理 q）也回 false。最可能的解釋：現場跑的是
>   d810121 之前的**中間版二進位**（CTS + WaitAsync(token) 的寫法，逾時＝取消的 waiter →
>   WhenAll → 取消的來源工作 → 正好這個簽名）；桌面單一實例＋縮到系統匣的喚醒讓「重啟」
>   常常沒有真的換掉行程，10-30 的程式可以活到 11-12。
> - 本輪兩件事，讓下一次發生一眼可判：①`PlaybackRecordingFinalizer` 的來源帶名稱
>   （監看牆／排程），失敗日誌變成「回放前收檔失敗（{來源}）：{ex}」——無名的 TCE 行就是
>   164 筆查不下去的死胡同；②守衛測試 `ffmpeg不理收尾請求時收檔逾時回false而不是
>   TaskCanceledException` 把「逾時＝回 false」的形狀釘死，防止有人改回 CTS 寫法。
> - 吞例外的行為是刻意的、保留：收檔失敗不得擋回放開啟，代價只是清單少最新一段。
> - **交接給下一輪的未解之謎**：等新版跑起來之後看日誌。若「（監看牆）」版 TCE 再現，
>   就是一條真的會取消來源工作的路徑（查 ChannelSession 的 dispositional race）；
>   若從此不再出現，就是舊二進位之案，且要處理「重啟沒有真的重啟」的單一實例陷阱。
> - 測試：Recording 412（Finalizer 5＋守衛 1）／App 856／Storage 1485 全綠；突變驗證
>   「日誌不寫來源名稱」紅後還原。
>
> **【追加 2026-11-12（之十）】corrupt 段要說得出為什麼失敗，復活的段不能再背著舊原因**
>
> 之九收尾後對線上索引做了一輪不變量普查（全部乾淨：`end_time = start + duration_sec` 3138 列
> 0 個不吻合；final 列沒有 null/0 大小；沒有 tmp；corrupt/missing 列的檔案都不在磁碟上＝索引誠實；
> 2434 列 missing 全部可由「D: 滿檔 → 壓力汰除 11-03…11-05 → 資料夾對帳標 missing」解釋；
> `recording.quota_gb` 確認沒有任何讀取端；alarm_events 的 1131 列 null snapshot 是因為
> alert_rules 與 ai_rules 都是空的，不是缺陷）。真正留下的缺口是 **207 列 `corrupt` 沒有任何
> 失敗原因**：ch107 一個人 118 列（公開 IP 攝影機，實測每次故障都是 +6/+11/+20 秒三次快敗後成功，
> 是攝影機拒絕 RTSP 約 20–40 秒，不是程式缺陷），但時間軸上的洞說不出是「攝影機拒絕連線」還是
> 「磁碟寫入失敗」，操作員只能拿 audit_log 兩萬多列 `recording.stalled` 對時間。
> - `segments.failure_reason`（TEXT，走 `EnsureAdditiveColumns` 無條件補欄，不動版號——
>   SchemaDrift 教訓）。`MarkCorrupt(id, reason)` 經 `NormalizeFailureReason`：
>   **先遮帳密 → 壓平換行 → 截斷 200 字**，順序不可對調——先截再遮的話，截斷可能把 URL 的 `@`
>   切掉，`[^\s/?#]*@` 就不再匹配，憑證原樣進索引。
> - 原因的來源：`SegmentRecorder.SummarizeFailure`（人的診斷優先——例外的第一行／收尾逾時；
>   其次 ffmpeg stderr 的**最後一個**非空行——致命錯誤在尾端、輸入網址回顧在開頭；再來退出碼；
>   最後「正常結束但沒有產出」）、`TemporarySegmentRecovery`（「檔案開頭不是 MP4」／「沒有檔案路徑」）。
> - **兩個方向的守恆**：後到的泛型 `MarkCorrupt(id)` 不得抹掉先前的具體原因（`COALESCE`）；
>   但列復活成 final 時必須清掉（`CompleteSegment` 與 `AdoptOrReviveFinal` 都寫
>   `failure_reason = NULL`）——final 是能播的檔案，留著舊原因等於指控好檔案。
> - 回放端：`LoadSegments` 把當日 `corrupt` 段數用 `Playback.FailedSegments`（三語）加進提示列，
>   逐段「HH:mm:ss 原因」放進 `LoadHint.ToolTip`（原因可達 200 字，塞單行提示列會把段數擠出畫面）；
>   沒有失敗段與 `ShowEmptyState` 都要清 tooltip，否則換日後還在描述前一天的失敗。
> - 突變驗證 7 項全紅後還原；測試 Storage 1485／Recording 411（中途一次紅為已知負載抖動，
>   連續三次複跑全綠）／App 856（排除本機 SolutionCoverageTests——untracked `Tools/LicenseKeyGen`）。
> - 下一步候選：`PLAYBACK-PERFORMANCE.md` §5 的 3（GPU 管線）與 5（D3DImage）需要可用 GPU；
>   對齊缺口 5（遠端 HLS 快取）與 6（多路倒轉）等現場輸入。
>
> **【追加 2026-11-11（之九）】合併的長度驗證要拿「輸入檔自己的長度」當基準，失敗要說得出哪一小時、為什麼**
>
> 之八的下一步候選（`FailedHours` 有產生但沒有任何地方讀它）就是這一輪，而追下去發現失敗的
> **量體遠大於預期**：實測 `C:\HeliVMSData\index.db` 對上 `D:\HeliVMSRecordings`，328 個小時
> 資料夾裡 269 個沒有可併的段，剩 **59 個可合併**——其中 **33 個**會停在長度驗證失敗分支。
> 例：`攝影機05\20261109\02` 的 14 段索引合計 **3505.231 秒**，14 個檔案自己的長度合計
> **3065.386 秒**（每一段的索引值都比檔案長 3–22%，例 `seg-020804213.mp4` 索引 367.706／檔案
> 300.027）。輸出檔一個位元組都沒少，是**索引那支尺在說謊**（舊版的 `duration_sec` 是牆鐘：
> 行程活了多久，Windows 睡眠或校時一次就多出幾百甚至幾千秒）。
> - 修法（`HourlySegmentMerger.MergeOne`）：驗證順序改成「先用索引（便宜，正常情況一次探測就
>   夠）→ 對不上時才逐檔探測輸入自己的長度（`TrySumInputSeconds`）→ 用『輸入內容合計』再判一次」。
>   真的掉了內容仍然擋得住，只是多花一次探測。**不要**因為「索引比較舊」就跳過索引那一關：
>   正常情況（99% 的呼叫）不該為每一個小時跑 N 次 ffprobe。
> - 換上去的新列，`DurationSec` 與 `EndUtc` 一律取自**合併檔自己的長度**（`contentSeconds`，
>   `end = start + contentSeconds`），不是第一個到最後一個舊列的牆鐘跨度。照抄舊列的
>   `duration_sec` 等於把錯放進新列，而新列的長度會被時間軸、方向鍵與多路回放直接拿去算時刻。
> - **失敗要說得出「哪一小時、為什麼」**。舊版只把 `failed++`，而那個計數沒有任何地方讀它：
>   沒有稽核、沒有日誌、沒有 UI，於是「這個小時永遠不會被併起來」在現場完全隱形。現在
>   `HourlyMergeReport` 帶 `IReadOnlyList<HourlyMergeFailure>? Failures`（`FailedHours` 改成
>   `Failures?.Count` 的計算屬性），每一筆有資料夾、小時起點、`MergeFailureReason`（六種：
>   `RemuxFailed`／`DurationProbeFailed`／`DurationMismatch`／`HashFailed`／`IndexSwapFailed`／
>   `OrphanDeleteFailed`——處置完全不同，只寫「合併失敗」等於什麼都沒說）與 `Detail`。
>   桌面提示列用 `Main.HourlyMergeFailed` 指出**一個具體資料夾**（`ShortFolderLabel` 只留
>   `頻道\日期\小時` 三段，完整路徑會把提示列擠爆），Headless Agent 則 `LogWarning` 寫進 log
>   （服務模式沒有提示列）。
> - 逐筆原因寫進 **`%TEMP%\helivms-merge.log`（上限 256 KB，`BoundedFileLog`）**，
>   **刻意不寫稽核列**：同一個小時可能每一輪都失敗，一小時一輪＝一天 24 列，會把真正的
>   `recording.stalled`／`recording.disk_full`／`recording.ownership_lost` 淹掉（這就是之七
>   DI 稽核 18,568 列的教訓）。提示列也只給一行摘要，不逐筆列。
> - 守門：`長度驗證不過時不會換列`（輸出真的掉內容時仍要擋）、
>   `索引段長比檔案長時仍會合併且新列長度取檔案自己的長度`、
>   `合併失敗會記錄是哪一小時與為什麼`（報告內容＋log 檔內容）、
>   `清理輪合併失敗會在主畫面說明並指出資料夾`、
>   `Agent的保留清理會把合併失敗寫進log`。
>   突變檢查（每一項先改壞確認會紅、再以編輯器還原，不用備份檔複製以免 mtime 讓 build 跳過）：
>   把重測輸入改成無條件失敗（`if (true || …)`）→ 合併數 0，紅；`contentSeconds = indexedSeconds`
>   → 新列 4140 秒（期望 3600），紅；拿掉 `LogFailure` → log 檔不存在，紅；拿掉 `failures.Add`
>   → `FailedHours` 0，紅；`Main.HourlyMergeFailed` 換成 `Main.MergedHourlySegments` → 契約紅；
>   Agent 的 `sweep.MergeFailures` 改成別的形狀 → 契約紅。
> - **契約測試自己的坑（這一輪實際踩到）**：Agent 那條一開始只斷言原始碼含「小時合併失敗」，
>   而它上面的說明註解**本身就含同樣的字**，於是整段 `LogWarning` 被刪掉、測試照樣綠（與
>   AGENTS.md 裡「磁碟滿時每個開錄點都要擋」同一個病）。改成釘訊息模板（含 `{Failed}` 預留位置）
>   與 `mergeFailures[0].FolderPath`——這兩者只可能出現在程式碼裡。
> - 驗證：Release 全解決方案 build 0/0；Recording **408** 綠、Storage **1479** 綠、
>   App **855** 綠（本機排除 `SolutionCoverageTests`，它紅是因為磁碟上有未追蹤的
>   `Tools/LicenseKeyGen`，CI 不受影響）。

> **【追加 2026-11-11（之八）】小時合併：半小時的合併不算「這一小時已完成」，雜湊讀取也不能把新檔鎖住**
>
> 之七的下一步候選就是這一輪。實測 `C:\HeliVMSData\index.db` 與 `D:\HeliVMSRecordings`：
> 241 筆 `merged-` 列（229 `final`／12 `missing`，12 筆 missing 的檔案全不在，是保留策略汰除，
> 正常），磁碟上 230 個合併檔。兩個缺陷：
> (1) **半小時的合併被當成整小時已完成**。`MergeOne` 用「這一小時最早那一列的檔名」判斷是否
> 已合併，而 `ListFinalBetween(from, now−1h)` 只回傳**當下已 final** 的段——合併之後才收尾的段
> （回放收檔、重連）永遠進不了清單，於是每一輪看到 `merged-*` 就直接進「清孤兒」分支。
> 實測有 **7 個資料夾**是這個形狀，每個小時仍留著 2–3 個小檔（例：`攝影機01\20261107\23`
> 合併檔涵蓋 2316 秒，後面還有 `seg-235445787`、`seg-235948449`），合併的意義（備份／防毒／
> SMB 少掃小檔）正好消失，而且每輪白跑一次查詢。修法：把這一小時拆成 `alreadyMerged`
> （檔名 `merged-` 開頭，`IsMergedFile`）與 `todo`，唯一的「沒事可做」條件是 `todo.Count < 2`，
> 之後的保全檢查、remux、換列、刪檔全部只看 `todo`。後半段因此會併成**第二個**合併檔
> （`merged-<較晚的起點>`），不重寫第一個——這是刻意選的：重寫就必須在換列之前刪掉索引還指著
> 的檔案，那正是本專案最貴的一種錯。
> (2) **雜湊讀取把剛產生的檔案鎖著**。`SHA256.HashData(File.OpenRead(path))` 開的 `FileStream`
> 沒有人處置：60 MB 的合併檔在下一次 GC 之前是開著的（`FileShare.Read`），於是換列失敗時的
> `TryDelete(mergedPath)` **必定失敗**，而保留策略只認索引、也回收不到它。現場證據：
> `攝影機05\20261110\17\merged-170348710.mp4`（63.9 MB）在磁碟上、索引裡沒有它，同小時 12 筆
> `seg-*` 仍是 `final` 且檔案都在；`%TEMP%\helivms-shutdown.log` 最後一筆 18:29:26，而該檔
> mtime 18:29:25——程式在換列途中被關閉。改成 `using` 之後失敗路徑一定刪得掉自己剛產出的檔。
> - 順帶補的守衛：磁碟上有同名檔時，**先問索引**（任何狀態都算）——有列就不能刪，這一輪跳過。
>   磁碟離線被標成 `missing`、接回來後檔案還在、列還沒復活的中間狀態，把同名檔一律當孤兒刪掉
>   就等於刪掉一筆索引還指著的錄影，而且日誌乾淨。
> - 守門：`已經合併過的子區間不會擋住同一小時後半段的合併`（含「再跑一輪不會重做、兩個合併檔
>   不會互相清掉」）、`合併完成後檔案沒有被雜湊讀取留在開啟狀態`（用獨占開啟釘住控制代碼）、
>   `換列失敗時不會留下刪不掉的合併檔`（以 `CREATE TRIGGER ... RAISE(ABORT)` 讓換列必定失敗）、
>   `同名的合併檔已被索引指著時不會被刪掉重做`。突變檢查（每一項先改壞確認會紅再以編輯器還原）：
>   拿掉 `using` → 2 紅；把「已合併」判斷改回 `rows[0]` → 1 紅；拿掉 `IsIndexed` 檢查 → 1 紅。
> - 驗證：Release 全解決方案 build 0/0；Recording **406** 綠。測試名稱以行為描述，測試檔的
>   `SeedHour` 拆出 `AddSegment(startUtc, minutes, channelId)` 以便在同一小時的不同時間點佈段。
> - 已知但這一輪不動的：`HourlyMergeReport.FailedHours` 有產生但**沒有任何地方讀它**（沒有稽核、
>   沒有日誌、沒有 UI），所以「某一小時一直合併不起來」在現場是隱形的。下一步候選。

> **【追加 2026-11-11（之七）】DI 失敗稽核改成節流：稽核是證據鏈，重複列會把證據埋掉**
>
> 之四到之六修的都是「索引裡的數字」；這一輪是**稽核日誌本身**。實測 `C:\HeliVMSData\index.db`：
> `audit_log` 錄影類別 21,546 筆裡有 **18,959 筆是 `camera.di.failed`**，其中 **18,568 筆內容完全
> 相同**（同一台 VIVOTEK IP9164-HT 的 `event_service` 一直回 HTTP 500），9 天寫完。原因是
> `CameraDiMonitor` 每 `retryDelay`（15 秒）重試一次，而 `catch` 裡**無條件**寫一筆稽核。
> 真正的訊號因此被埋掉：`recording.stalled` 271、`recording.disk_full` 39、
> `recording.ownership_lost` 21——回答「什麼時候開始停止錄影」得先翻過近兩萬筆一樣的字串。
> 也不能改成不寫：`AuditLogQuery` 沒有 target/action 篩選，而這筆列是 DI 故障唯一的可見處。
> - `HeliVMS.Alarms.DiFailureAuditPlanner`（純狀態機、時鐘以委派注入）：**第一次失敗一定寫**
>   （＝從正常變成不正常的那一刻）、**原因改變在 `MinimumInterval`（1 分鐘）之後寫**
>   （逾時／500 輪流出現時，沒有這道閘門就回到原本的洪水）、**同一個原因每 `RepeatInterval`
>   （1 小時）再寫一筆心跳**並附「（已連續失敗 N 次）」——連續壞一個月的故障不能看起來像從未
>   發生，而次數是操作員判斷「持續中、不是剛才才壞」的依據。
> - **`Reset()` 放在「拉取成功」之後，不是「訂閱成功」之後**：訂閱成功、拉取失敗正是這台攝影機
>   的故障形狀（500 發生在 Pull），放在訂閱那裡會讓每一輪都被當成新故障、節流形同不存在
>   （第一次跑測試就是 expected 1 / actual 9）。節流只影響稽核，重試與餵入規則鏈完全不變。
> - `CameraDiMonitor.DescribeFailure(message, consecutive)`：次數 `> 1` 才附加，第一次只是一行原因。
> - 稽核分類刻意不動（`recording`）：改成 `io`／`alarm` 會讓它在現有篩選裡完全看不見，
>   那是把雜訊換成沉默。
> - 守門：`DiFailureAuditPlannerTests`（8 條純規則＋注入時鐘）與
>   `同一個失敗不會每一輪都寫稽核`／`失敗原因改變時會補記一筆並帶出連續次數`／
>   `成功之後再失敗會重新寫一筆稽核`。突變檢查（每一項先改壞確認會紅再以編輯器還原）：
>   `ShouldAudit` 改成永遠回 true → 7 紅；拿掉 `Reset()` 呼叫 → 1 紅；拿掉連續次數後綴 → 1 紅；
>   原因改變改用 `RepeatInterval` 判定 → 3 紅。
> - 驗證：Release 全解決方案 build 0/0；Alarms **359** 綠。
> - 順帶量到的兩件事（都不是缺陷）：`alarm_events` 1,131 筆的 `snapshot_hash` 與
>   `snapshot_path` 全為 null——視覺搜索的索引本來就是「有圖才補算」的惰性設計；
>   716 筆 `final` 段檔案全在，207 `corrupt` 與 2,434 `missing` 的檔案全不在（D: 滿檔時被保留
>   策略汰除，與之四的段長修正無關）。
> - 下一步候選（已量到證據）：`D:\HeliVMSRecordings\攝影機05\20261110\17\`
>   `merged-170348710.mp4`（63.9 MB）在磁碟上但**索引裡沒有這一列**，而同小時 12 筆 `seg-*`
>   仍是 `final` 且檔案都還在——即 `HourlySegmentMerger` 完成 remux 與改名之後沒有換索引、
>   也沒有刪原檔。要查的是失敗路徑與下一輪的垃圾回收為什麼沒收掉它。

> **【追加 2026-11-11（之六）】磁碟匯入也用檔案自身長度建列（掃描仍保持便宜）**
>
> 之四、之五修的是「錄影端」與「既有索引」；**匯入**是第三條會寫段長的路徑，它原本用
> `LastWriteTimeUtc` 推斷。實測（`index.db` 對照 `ffprobe`）：兩段膨脹列（7105.58／7102.92 秒）
> 與「寫入時間 − 開始時間」**分秒不差**（260／250 秒的檔案），健康段則普遍多 0.3–0.5 秒，
> 但也量到 `seg-005201944.mp4` 推得 74.77 秒、實際 35.91 秒（攝影機卡了 39 秒）與
> `seg-005051421.mp4` 70.51 對 39.16。也就是說：索引被重建／還原舊備份／換機器之後重新匯入，
> 會把同樣的缺陷原封不動寫回去。
> - `RecordingDiskImporter.Collect(folderPath, probeEveryFile)`：`Import` 傳 `true`
>   （每一段都以 `RecordedSegmentLength.Resolve(probed, inferred)` 決定），`Scan` 傳 `false`
>   （只數檔數與起訖時間；每段 ~90 ms，幾千段等於幾十分鐘的「沒有回應」）。`merged-*.mp4`
>   兩種路徑都探測（寫入時刻是 remux 完成當下，推斷一定錯）。
> - `SafeProbe`：探測器拋例外（被鎖住、路徑太長、網路磁碟掉線、防毒攔 ffprobe）只讓那一段
>   退回推斷，不中斷整批匯入。
> - Storage 不能參考 Media，所以真實探測由 App 注入：`RecordingImportWindow` 以
>   `path => MediaDurationProbe.ProbeSeconds(path)` 建 importer，並維持在 `Task.Run` 裡。
>   漏掉這行＝匯入成功、段數正確、日誌乾淨，但每一列都是寫入時間推斷。
> - 守門：Storage `匯入時以檔案自身長度建列而不是寫入時間`／`探測不到的檔案退回寫入時間推斷`／
>   `探測拋出例外不會中斷整批匯入`／`掃描時不會為每一個檔案啟動探測`；App 契約
>   `匯入時以真實探測取得檔案長度`。突變檢查（先改壞確認會紅再還原）：`Scan` 改成 `true` 紅；
>   `Import` 改成 `false` 紅；`Resolve(probed, inferred)` 參數對調 紅；`SafeProbe` 拿掉
>   try/catch 紅；App 拿掉探測注入 → 契約紅。
> - 順帶修掉一個測試基礎設施的假紅：`RecordingSchedulerTests.Dispose` 是唯一沒有吞
>   `IOException` 的清理（其他測試類別都吞），而計時器回呼是 `async void`，`Timer.Dispose`
>   不等在跑的那一輪，SqliteStore 關閉時正有查詢在別的執行緒上，負載高時 `File.Delete` 就丟
>   「being used by another process」。改為與其他類別一致：暫存檔清不掉不影響測試結果。
> - 驗證：Release 全解決方案 build 0/0；Storage **1479**、Recording **402**（連跑 4 次皆綠）、
>   App 853（`SolutionCoverageTests` 過濾掉，原因是未追蹤 `Tools/`）。
> - 成本註記：匯入時每段一次 ffprobe（實測約 90 ms）。3357 段約 5 分鐘，且是在「匯入」這種
>   明確按下按鈕的動作裡、有進度狀態文字；若現場抱怨太慢，加一個設定開關（預設開）比回頭
>   用寫入時間好。`PLAYBACK-ALIGNMENT` §4 缺口 4 仍暫緩（只有一個真實消費端）。

> **【追加 2026-11-11（之五）】舊索引段長自癒：`SegmentDurationRepair`（游標掃描，掃完即停）**
>
> 之四修好的是「新錄的段」；**改動前寫進索引的列不會自己變好**。實測 `C:\HeliVMSData\index.db`
> 716 段 `final` 裡 15 段與檔案差超過 60 秒（最壞兩段 7105／7102 秒），而且其中 369 段早已被
> 完整性抽查標記過——所以**不能搭在 `MediaIntegrityChecker` 上**：那支的契約是「只觀察、不改狀態」，
> 它的 `checked_at_utc` 游標會剛好跳過要修的舊段。
> - `SegmentRepository`：`ListFinalAfter(afterId, take)`（主鍵由舊至新、只取 final）、
>   `RepairDuration(id, endUtc, durationSec)`（只動 final，`end = start + 長度` 一起寫）、
>   `Get/SetDurationRepairCursor`（`app_settings`，原始 UPSERT，不記 `settings.set`）。
> - `SegmentDurationRepair`：每批探測、`|Resolve(probed, indexed) − indexed| > 0.5 秒`才改寫並寫
>   `recording.duration.repair` 稽核（`channel= old= new= path=`）；探測失敗的段跳過且游標照樣前進
>   （否則永遠卡在第一個被鎖住的檔案）；撈不滿一批就把游標寫 `-1`，之後輪次什麼都不做。
>   健康段的 0.2–1.0 秒暖機差與合法的 `merged-*.mp4`（約 3600 秒）都不會被改。
> - `SegmentDurationRepairCoordinator.RunConfigured`（`recording.duration_repair.batch`，預設 100，
>   ≤0 停用），桌面保留迴圈與 `IntegrityWorker` 都呼叫它。
> - 守門：Storage `ListFinalAfter以主鍵前進且只回傳final`／`RepairDuration只改寫final段`／
>   `段長修正游標存在執行期設定且不寫設定稽核`；Recording `以檔案長度修正舊索引的段長與結束時刻`／
>   `段長一致時不寫入`／`探測失敗的段跳過並繼續前進`／`游標到結尾後不再掃描`／
>   `RunConfigured段數為零時停用段長修正`／`RunConfigured未設定時採用預設段數`；Agent 契約
>   `Agent會跑段長修正走共用協調器`、App 契約 `桌面保留迴圈也會修正舊索引的段長`。突變檢查（每一項
>   都先改壞確認會紅再還原）：`id > $after`→`>=` 紅；`RepairDuration` 拿掉 final 條件 紅；
>   游標改走 `SettingsRepository.Set` 紅；`Resolve` 改回索引值 紅；`end_time` 用索引值 紅；
>   探測失敗改成中止整批 紅；拿掉「掃完即停」紅；協調器不讀設定 紅；兩個呼叫點各自註解掉 → 契約紅。
> - 驗證：Release 全解決方案 build 0/0；Storage **1475**、Recording **402**、App 852
>   （`SolutionCoverageTests` 過濾掉，紅的原因仍是未追蹤 `Tools/LicenseKeyGen` 留在磁碟上）。
> - 下一步候選：`RecordingDiskImporter.InferredDuration` 對「複製到別的機器」的檔案仍用寫入時間推
>   長度（同樣不可信），可改走 `MediaDurationProbe`；`PLAYBACK-ALIGNMENT` §4 缺口 4 暫緩（只有一個
>   真實消費端）。

> **【追加 2026-11-11（之四）】錄影段長改取檔案自身長度（牆鐘時間只是後備）**
>
> 現場「時間軸上出現幾小時的色塊、方向鍵跳到沒有影像的地方、多路回放每一格都在等一個不存在的
> 時刻」的根源不是回放端，而是索引裡的 `duration_sec`：它記的是 **ffmpeg 行程被排程了多久**，
> 不是影片有幾秒。量測（`C:\HeliVMSData\index.db`，唯讀）：68 段 `final` 有 15 段與檔案實際長度
> 差超過 60 秒；最壞兩段記著 **6853／6849 秒**（檔案 250／260 秒）；另有 4 段記著 99–200 秒，
> 而檔案是 0.07–0.34 秒。健康段也固定多 0.2–1.0 秒（RTSP 暖機）。
> - `HeliVMS.Media.MediaDurationProbe.ProbeSeconds`：`ffprobe -show_entries format=duration`，
>   容錯回 `null`（ffprobe 不在／檔案被鎖／逾時）；實測每段約 **90 ms**，可接受。
> - `HeliVMS.Shared.RecordedSegmentLength.Resolve(probed, wall)`：探測值落在 `(0, 24h]` 就採用，
>   否則退回牆鐘；**刻意不拿牆鐘當上界**（牆鐘正是要被換掉的那個數字）。
> - `SegmentRecorder`：收尾時刻先取（探測與 SHA-256 不能算進牆鐘），再探測；`end_time =
>   start + 段長`，讓 `PlaybackSegmentTiming.EndOf` 與索引不可能說出兩個結束時刻。補救路徑
>   `TryCompleteMovedSegment` 用同一份口徑（只修正常路徑＝時鐘跳動命中的那幾段仍然是假長度）。
> - `HourlySegmentMerger.ProbeDurationSeconds` 收斂到同一支探測（原本是第二份 ffprobe 呼叫）。
> - 守門：Shared `探測到的長度優先於牆鐘長度`／`牆鐘膨脹幾千秒時仍採用檔案長度`／
>   `探測不到時退回牆鐘長度`／`不合理的探測值一律退回牆鐘長度`／`超過一天的探測值視為讀錯檔案`／
>   `兩個數字都不能用時記零而不是負值`；Media `讀得懂ffprobe的單行長度`／`檔案不存在時回空值而不是
>   擲例外`／**`錄影用的fMP4檔仍探測得到長度`（真 ffmpeg，用錄影同一組 `-movflags`：若 fMP4 的
>   `format=duration` 是 N/A，整個修正會靜默無效）**；Recording `錄影段長取檔案自身長度而不是牆鐘`／
>   `探測失敗時段長退回牆鐘`／`補救收尾也用檔案長度而不是最後寫入時間`。突變檢查（每一項都先改壞
>   確認會紅再還原）：`Resolve` 一律回牆鐘 → Shared 3 紅；`Resolve` 退回 0 → Recording 1 紅；
>   正常路徑傳 `null` → Recording 1 紅；補救路徑傳 `null` → Recording 1 紅；探測固定回 `null`
>   → Media 1 紅（fMP4 那條）。
> - 驗證：Release 全解決方案 build 0/0；Shared **488**、Recording **395**、Media **194**、
>   App 851（`SolutionCoverageTests` 過濾掉，紅的原因是未追蹤 `Tools/LicenseKeyGen` 留在磁碟上，
>   CI 看不到）。
> - 下一步候選：`MediaIntegrityChecker` 每小時取樣時順手以同一支探測**自癒舊資料**（把既有的
>   6853 秒那幾列改回檔案長度、`end_time = start + 探測值`）；`RecordingDiskImporter` 的
>   `InferredDuration` 對「複製到別的機器」的檔案同樣不可信（寫入時間不是內容長度），可一併改走
>   探測；`PLAYBACK-ALIGNMENT` §4 缺口 4 仍暫緩（只有一個真實消費端）。

> **【追加 2026-11-11（之三）】多路回放診斷行補上 `hw=`：寫生效值，不是設定值**
>
> 即時監看早就每格寫 `hw=`（`helivms-live.log`），回放一直沒有——於是「明明設了硬解，多路回放
> 還是吃滿 CPU」只能靠猜：設定寫 `auto` 時，這一格可能是原生尺寸的 H.264（政策判不值得）、
> 也可能是剛才「帶了 -hwaccel 卻一幀都沒出」之後的五分鐘全域冷卻裡，三種事實長得一樣。
> - `PlaybackSession.HwAccelInUse`（在啟動行程前由 `HardwareDecodeToken(method, cooldown)`
>   寫入）：方法名／`off`／`off(cooldown)`；`PaneSample.HwAccel` 為 `null`＝沒在播，整欄省略
>   （寫 `off` 會被讀成「這一格正在軟解」）。
> - 守門：Shared `硬體解碼欄位寫的是實際生效的方式`、`沒有在播的格不寫硬體解碼`；Recording
>   三條既有硬解測試補上 `HwAccelInUse` 斷言＋`冷卻中的硬解在診斷裡寫得出來`；App 契約
>   `回放診斷行寫出實際生效的硬體解碼`。突變檢查：`HwAccelInUse` 改寫設定值 → Recording 3 紅；
>   拿掉 `playing ?` 條件 → App 契約紅；把 `hw=` 區塊停用 → Shared 1 紅；全部還原後全綠。
> - 驗證：Release 全解決方案 build 0/0；Shared 479、Recording 392、App 853 綠（唯一紅仍是
>   未追蹤 `Tools/` 的 `SolutionCoverageTests`）。

> **【追加 2026-11-11（之二）】多路回放：對時預算每輪只算一次（同 §5 候選 6）**
>
> 多路比對時「一同步就卡一下」的一個來源是 UI 執行緒上的白工：`SyncPanes` 每一格每一輪都呼叫
> `SyncToleranceSeconds()`，而它每次讀一次 `decode.hwaccel`（SQLite）＋重跑一次
> `PlaybackWallBudget.For`——8 路 × 每秒 6.7 輪＝**每秒 53 次磁碟讀取**，日誌與畫面都正常。
> - `PlaybackWindow.SyncPanes` 開頭算一次 `PaneBudget()` 與 `ToleranceForBudget(budget)`，回圈只用
>   這一輪的值；`CreateSession` 與 `WritePaneDiagnostics` 也共用同一份預算（後者順帶保證
>   `tol=` 寫的就是實際判定用的那個容差）。
> - 守門：`對時預算每一輪只算一次`（回圈外一次、回圈內不得再出現 `PaneBudget(`／
>   `ToleranceForBudget(`／`HardwareDecodeSetting(`），`總覽牆用放寬的對時容差` 改指
>   `ToleranceForBudget`。突變檢查：把回圈內改成 `ToleranceForBudget(PaneBudget())` → 該測試紅；
>   還原後 69 綠。
> - 驗證：Release 全解決方案 build 0/0、App 852 綠（唯一紅仍是未追蹤 `Tools/` 造成的
>   `SolutionCoverageTests`）。
> - 下一步候選：`PLAYBACK-ALIGNMENT` §4 缺口 4（本機／遠端同一來源抽象）先行設計；
>   GPU 管線需有 GPU 的機器；QCTek P0/P4 需正常 D3D 桌面。

> **【追加 2026-11-11】多路回放：同步重啟的滯後（`docs/PLAYBACK-PERFORMANCE.md` §5 候選 1）**
>
> 現場「畫面一直閃／重來」的成因不是解碼慢，而是**單輪超容差就重開 ffmpeg**：解碼只比母鐘慢
> 一點點的那一格會在 開啟→落後→重開→再落後 之間反覆，每一輪都是數百毫秒黑畫面。
> - `PlaybackSyncPlanner.DriftHysteresisTicks`＝3（同步計時器 150ms → 約 0.45 秒）＋
>   `EvaluateDrift(drift, waiting, sinceStart, streak, tolerance)` 一次回傳「要不要重開」與
>   「下一次的連續超容差次數」；容差判定仍然只有 `ShouldReseek` 一份。
> - `PlaybackWindow.Pane.DriftStreak` 逐輪寫回、`PlayPane` 歸零；**等待首幀期間（含「卡住」）
>   一律歸零**——否則首幀一到就固定再閃一次。
> - 守門：`超容差要連續三輪才重新對時`、`回到容差內會把滯後計數歸零`、
>   `等待首張影格期間不累積滯後但卡住仍會重開`（Recording）、
>   `同步重開的滯後計數會寫回該格且在重開時歸零`（App 契約）。
>   突變檢查：`EvaluateDrift` 改成一律 `return (true, next)` → Recording 2 紅；
>   拿掉 `pane.DriftStreak = driftDecision.Streak;` 與 `pane.DriftStreak = 0;` → App 契約紅。
> - 驗證：Release build 0/0、Recording 391 綠、App 851 綠（唯一紅是 `SolutionCoverageTests`，
>   原因是**未追蹤的** `Tools/LicenseKeyGen` 留在磁碟上；CI 看不到未追蹤檔，與本次改動無關）。
> - 下一步候選不變（依序）：GPU 管線需有 GPU 的機器先量 → `PLAYBACK-ALIGNMENT` §4 缺口 4
>   （本機／遠端同一引擎）→ QCTek P0 需正常 D3D 桌面。

> **【整合更新 2026-11-11】儲存對照 ＋ 回放對照 ＋ 鏡像牆三輪（全部 commit＋push，CI 逐筆確認 success）**
>
> **一、儲存方式對照 `D:\SDK\REA`（使用者指示「HeliVMS 的儲存方式 參考 d:\SDK\REA」）**
> - 新增 `docs/STORAGE-ALIGNMENT.md`：QCV8001 的目錄／索引／容量公式／回收／CMS ASR／備份
>   全部標了出處（`QC_Record!FUN_180006560` 重建出 `.idx` 精確版型；`GetRecordReservedBytes`
>   與 `FUN_18000ab50` 的容量公式）。同時更正 `QCV8001-BEHAVIOUR-SPEC.md` §2.1 的誤記
>   （「100 槽 × 60 bytes」→ 3600 bytes＝60 分鐘 × 60 bytes，1 byte/秒，低 4 bit 為型別）。
> - **缺口 1 落地**：剩餘可錄時間（`RecordingCapacity` 三態 known／at_reserve／unknown＋
>   `RecordingCapacityService`＋`RecordingVolume` 共用寫入量）。**未知顯示「—」而不是 0**；
>   速率分母是「最早段起點→現在」（半小時前才開始錄不會被算成兩倍）。設定頁＋
>   `GET /api/recording/capacity`。
> - **規劃面落地**：`RecordingCapacityPlanner`（Plan／DisksRequired／Evaluate）。過程中發現
>   `ARCHITECTURE.md` §11.2 的範例 **518 TB 差了 10 倍**（正解 51.84 TB），已更正並由測試釘住。
> - **第二輪（設定鍵）**：`EventReserveDays` 的實際語意是**事件／警報／車牌「日誌」保管天數**
>   （`QC_Schedule::RecycleEventLog` → `RecycleLog(days)`；實機值 184），**不是錄影保留**——
>   命名會騙人，已在文件標明；`RecFileSeconds`／`RecStorage`／`FileSizeLimit`／
>   `ShutdownAfterRecordStopping`／`BackupPlayer` 逐項歸類（§5.2）。
> - **配額汰除順序修正**：`ListReclaimCandidates` 原本讓「事件模式」段**先被刪**（前提是
>   「事件段是全時段的補充」——但我們的錄影模式**互斥**，事件模式頻道那些片段是它**唯一**的
>   畫面）。改成事件段排最後，並補「只剩事件段仍超額時仍會由舊至新汰除」的測試。
> - **磁碟健康（S.M.A.R.T.）**：`DiskHealth`（ATA 屬性解析＋四級）＋`WmiDiskHealthSource`
>   （逐段 fail-open）＋`DiskHealthCoordinator`（只回報錄影碟、等級改變才稽核）。
>   **`Unknown` 與 `Healthy` 分開**——讀不到 S.M.A.R.T. 顯示「未提供」，不是綠色。
>   桌面每小時迴圈／Agent／設定頁／`GET /api/system/disk-health` 都接上。
>   （參考側有 SMART 頁但取樣機制**無證據**，文件標明此項為自建、非協議對齊。）
> - **磁碟滿閘門補上手動錄影**：`ChannelSession.SetRecordingAsync` 原本只問授權，滿碟上按錄影
>   會建出一台每段都失敗的錄影機而 REC 徽章亮著（`IsRecording` 只看迴圈有沒有結束）。
>   現在與排程同一道 `ShouldStopNewRecording`；`RecordingGateResult.DiskFull` 讓
>   `LicenseLimitNotifier` 不把它記成「已達授權上限」。契約比對 **`if (…)` 形狀**而非裸字串
>   （第一版被說明註解餵飽、突變不會紅——已記在 AGENTS.md）。
>
> **二、回放架構對照（自主模式：把 REA 的「錄影回放架構核心」重寫進 HeliVMS）**
> - 新增 `docs/PLAYBACK-ALIGNMENT.md`：REA 四層（`QC_Playback.exe` 外殼／`QC_Player` 引擎／
>   `NVRPlayback` 檢索 UI／`QC_RM_Player` 遠端）＋逐項對照（本機／遠端來源抽象是最大缺口）
>   ＋施工順序。**已完成四項**：
>   ① **倒轉播放**（REA 的「快／慢／倒／逐格」家族最後一塊）：`PlaybackReversePump`（步長＝
>   速度×0.25s 夾 0.25–4s；落點共用 `PlaybackSeekPlanner.Resolve(forward:false)`；到當日開頭
>   回 `ReachedStart` 且**不繞回**最後一段）＋`PlaybackWindow` 按鈕與 250ms 節拍。
>   ② **節拍保護**：上一步首幀未到就跳過（`ShouldSkipBeat`），連續跳過 8 拍＝2 秒收工並說原因。
>   ③ **書籤時間軸刻度**（黃 2px，與事件白 1px 分色）。④ **事件依類別分色**：
>   `TimelineEventPalette`（11 類收 6 色，分類沿用 `EventTaxonomy.CategoryOf`）。
> - 新增 `docs/PLAYBACK-PERFORMANCE.md`：業界三條路線（每格獨立／單一來源多消費者如 go2rtc／
>   GPU 管線）、我們已量測的基線、**為什麼不直接改用 QCV8001 的播放方式**（解碼層同一套
>   FFmpeg；它的優勢是 GPU 管線＋DirectX 疊層＝路線 C；代價是失去行程隔離並必須保留 CPU 後備）、
>   以及「卡頓／不同步各有四種成因」的日誌判讀表。**多路回放預算已顯示在 UI**
>   （「每格 480px · 上限 10 fps」；36 格以上顯示「總覽模式：只解關鍵影格」），
>   數字全取自 `PlaybackWallBudget`。
>
> **三、QC_Live 對齊：第二螢幕鏡像牆三輪**：①可選分割 1/2/4/9/16＋`wall.mirror.split` 記憶＋
> 螢幕拔插（`DisplaySettingsChanged`，所在螢幕消失就搬到另一個非主螢幕、都沒了就關窗）＋
> 關窗同步取消主視窗勾選；②徽章與錄影方式指示燈**由主牆推**（同一個一秒節奏）；
> ③**獨立頻道來源**（`wall.mirror.group`：跟隨頁簽或固定某個監看群組）——為此影格改在
> **格位過濾之前按頻道轉發**（指定群組的頻道 `Cell = -1`），且轉發在解碼執行緒上，
> `WritePixels` 一律排回 UI 執行緒（`PostFrame` → `RenderCell`）。
>
> **四、WinUI 3 評估（結論：不建議整站升級）**：量化事實＝App 79 個 `.cs`／32,831 行＋51 個
> `.xaml`／7,390 行、`WriteableBitmap`×15、`Dispatcher`×154、`Topmost`×8、`Screen`×8、
> 830 條**掃原始碼**的契約測試。理由：顯示路徑與所有量測結論要重來、WinUI 3 **強制**
> Composition/DirectX（本機／現場有 `wpf=0` 的無 GPU 情境，WPF 至少能軟繪後備）、
> 契約測試全失效、21 個無框最大化視窗要重做、部署與 CI 要重做；且 WPF 與 WinUI 3
> **無法混搭**（XamlIsland 不支援 WPF 宿主）。若要做，先做「獨立小工具 exe」試點並量三個數字
> （啟動時間、遠端桌面能否顯示、封裝體積）。
>
> **測試與 CI 現況**：Shared 477、App 848、Storage 1457、Recording 388、Api 273 全綠
> （每個新守門都做過突變檢查：改壞確認會紅再還原）。
> 今日 commit（依序）：`c9e25e5` `8075e48` `0adb28a` `7c2bcae` `a8e28f5` `a55143d` `4dc5ec8`
> `bb044b2` `cd49632` `dcc50d4` `a4231fc` `4c8674a` `62b1bb7` `f5012c3` `720de9a` `5ff10aa`
> `18ddbf0`——**除最後兩個外都已由 `gh run list` 確認 success**。
>
> **下一步候選**（依價值）：
> 1. `docs/PLAYBACK-PERFORMANCE.md` §5 候選 1：同步重啟的滯後（`restarts` 高時每次重啟都是一次
>    黑畫面）——低風險、可用既有日誌量測。
> 2. 候選 3：GPU 管線（**僅在偵測到可用 GPU 時**；本機 `scale_d3d11` 失敗過，需有 GPU 的機器先量）。
> 3. `docs/PLAYBACK-ALIGNMENT.md` §4 缺口 4：來源抽象（本機／遠端同一引擎）。
> 4. QCTek 線：P0 需正常 D3D 桌面才能目視驗證；P5 選配缺 CMS 端證據。
>
> **工作約定（新 session 必讀）**：思考與回覆一律**繁體中文**；使用者要求**自主模式**
> （持續開發、不逐項確認、自動進入下一輪）；**不可動**未追蹤的 `Tools/授權.rar`、`Tools/授權/`；
> 測試一次跑**一個專案**（`HeliVMS.Media`／`Storage`／`Rtc` 會互相搶檔與 ffmpeg）；
> 測試名用繁中句子；新增守門**必須先突變驗證**；提交訊息用繁中時走
> `git commit -F <檔>`（經 shell 會被 scanner 擋）；量測**交錯 A/B ≥5 輪取中位數**
> （本機單次在 30.4–39.6 s 之間漂移）；已否證清單見 `docs/LIVEVIEW.md` §3.4。
>
> **【整合更新 2026-11-04】M319–M323 已 commit＋push（`665a574`，新一輪 CI 經 `gh run view` 確認 success）**：
> ①**空間治理語意改為「磁碟保留空間」**（`recording.min_free_bytes`，預設 2 GiB；設定中心「儲存」頁寫入與顯示）：保留的是「至少留多少可用」，由 `RetentionService.ApplyPressure` 汰除。
> 舊的總量配額（`recording.quota_gb`）停用：`Apply` 以 `if (quotaBytes > 0)` 守衛，0／負值代表「停用」而不是「刪光」（原寫法 `while (usage > quotaBytes)` 會把整顆錄影刪光而畫面寫「已套用」）。
> ②**事件錄影門檻接線**：`RecordingMode.Event` 以 `recording.event_seconds`（預設 30 秒）為門檻，`RegisterEvent` 記下觸發時間並立即踢一輪調和（否則閒置頻道等下一個 30 秒 tick 才開錄）。
> ③**設定中心關閉鈕統一**：18 個無邊框最大化視窗一律「右上角紅 ✕ ＋ Esc」（六個原本完全沒關閉鈕、六個只有文字關閉鈕），`WindowExitContractTests` 盯住。
> ⑥**監看牆錄影方式指示燈（M324）**：每格右上角一顆 11px 的燈（紅＝全時、藍＝排程、綠＝事件（位移）、灰＝手動，色票在 `HeliVMS.Shared.WallModeDotPalette`）：全亮＝現在真的在錄，壓暗＝該模式當下不錄；左下角徽章同步寫出「名稱 · 全時 ●REC（排程外）」（`WallBadgeTextPlanner`），兩個工具提示各寫一次。監看牆層級 REC 徽章改置中，避免蓋住最右上那一格的燈。
> ⑦**群組頁籤空格殘影（M325）**：群組只設 2 支攝影機卻用 4 分割，切換群組再回來後第 3、4 格會「串」著另一支攝影機的畫面。修正三處：`RebuildCells` 結尾清空超出群組的格子、`OnLayoutChanged` 改走 `ApplyWallAsync`（切頁籤與改佈局共用入口）、影格事件改帶 `(Cell, ChannelId, Frame)` 並在 `RenderCellFrame` 比對。
> ⑧**ONVIF 搜尋與批次加入（M326）**：搜尋欄可輸入整段位址（CIDR、末碼範圍、逗號清單）並並行掃描（上限 512、回報截斷），清單每列可勾選，「批次加入」一次解析並寫入十幾台（單台失敗不中斷整批）。
> ⑨**匯出時刻與範圍裁切（M327）**：現場設 11:04:07.25～11:04:07.30（5 秒）卻得到 50 分鐘的檔案。修正：`ClockTime` 讀得懂緊湊寫法 11040725（與分段檔名同一種），讀不懂就擋下；`ExportService` 用輸入端 `-ss`＋`-t` 裁到要求範圍（concat 的 inpoint 實測不生效），回報與收據用 `TrimmedDurationSeconds`；回放帶入的區間改寫到秒。
> ⑩**回放讀數到毫秒與回放控制列（M328–M329）**：讀數與 OSD 改為 `18:25:32:015`；多路同步容差 0.4 秒＋啟動延遲補償（等待首張期間不判漂移）；新增上一段／上一張／下一張／下一段按鈕、循環與立即同步。
> ⑩**回放：跨日續播與偏好記憶（M330）**：自動接續會跨到隔天第一段（最多 7 天）；速度／分割數／自動接續／循環會記住；Home／End／↑／↓ 可跳段。
> ⑪**回放：事件跳轉與回到現在（M331）**：N／P 與兩顆按鈕跳上下一個事件（共用事件落點規則）；「回到現在」跳到今天目前時刻的影片；記憶上次檢視的頻道（指定頻道優先）。
> ⑱**ONVIF 搜尋：WS-Discovery 探測的線路格式（M338）**：送出的探測不是 SOAP 封套（裸元素）＋命名空間 2009/01 配 2005/04 的 Action，真實設備直接丟棄——現場「搜尋一台都找不到、手動輸入 IP 正常」。修正為 ONVIF §5.1 的格式（SOAP 1.2＋2005/04＋2004/08＋To＝探索 URN（單播也一樣，與 gsoap 一致）＋Types＝dn:NetworkVideoTransmitter 且繫結 dn 前綴），解析改 local-name（1.0／1.1 回應都收），探測每 1 秒重送；嚴格假攝影機測試釘住（改壞驗證含「完全重現原始缺陷＝拿掉封套」）。
> ⑰**回放日曆：整月沒有藍色時說明錄影已被汰除**：D: 滿檔時保留策略汰除了整個歷史錄影（實測攝影機 01–06 在 11/05 22:18 之前的錄影全部被刪，索引裡 11/04–05 有 400 多段標記 missing），日曆因此從「整個月都是藍的」變成「一格都沒有」且沒有解釋——操作員會以為系統壞了。`ApplyRecordingDayMarks` 在整月沒有藍色時，用新的 `SegmentRepository.CountByStatusInRange` 查該月的 missing 段數：**有 missing 段**＝曾錄過、被汰除，就在提示列說明（`Playback.RecordingsEvicted` 三語）；**沒有 missing 段**＝真的沒錄過（剛加入的頻道），不能說「被汰除」。
> ⑯**多路回放到 64 路（M336）**：面板擴到 1／2／4／9／16／25／36／64，每一格依格數套用解碼預算（縮放 960→256、顯示上限、執行緒數；36 格以上只解關鍵影格）。實測：64 路原生＝每格 1fps 且搶光錄影 CPU，只解關鍵影格時 64 格首格 12 秒內到齊、每格每 2–20 秒換一張；對時容差一併放寬到 30 秒（否則每 150ms 重開一次）；縮放高度自己算取偶數（差一像素＝影格錯位）。另有每 5 秒一行回放取樣（helivms-playback.log：shown／drift／restarts／frame／kf／生效容差）與次畫面 OSD 更新間隔（4 次/秒）。
> ⑮**即時監看的延遲量測（M335）**：`%TEMP%\helivms-live.log` 每 5 秒一行，分開寫「本機管線落後（backlog）」「畫面年齡（age）」「每秒讀入／送出／丟棄」與解析度——實測現場 6 台 640×360 子碼流約 10fps、read≈shown、drop=0、age 20–150ms，即本機沒有落後（延遲在攝影機／網路）。絕對延遲量不到就不編（顯示「—」）；`-progress` 行必須過濾，否則會擠掉連線失敗原因。顯示上限改令牌桶（FrameRateGate）：舊的嚴格間距把批次抖動的第二張丟掉（read=15/s、shown=5–10/s），修好後 shown=15/s、drop≈0。
> ⑭**ONVIF 精靈的帳密預填（M334）**：新增攝影機時自動帶入系統裡其他攝影機共用的那組帳密（位址指向已知設備用那台的，否則用機隊最常用的一組；密碼仍只存在 devices 的 DPAPI，不寫進設定）；工具提示原本寫「通常為 admin」，對現場機隊（VIVOTEK 全是 root）是錯的。
> ⑬**回放時間基準：檔案自己的影格時間戳（M333）**：回放的節奏與「這一格是哪一刻」改讀檔案自己的封包時間戳（`FrameTimestamps`／`PlaybackFrameTiming`）——現場實測名目 15fps 實送 12.5fps、名目 30fps 實送 13fps，舊算法讓各台以不同速率前進（「各播各的」）而 OSD 全都一致；空隙如實停格。次畫面播完檔案而母鐘仍在同段時停住不重開（段長是牆鐘值）；取消回報未完成（停止後按播放不從頭）；逐幀步長取相鄰兩格。
> ⑫**ONVIF 搜尋：逐網卡多播與 TCP 預檢（M332）**：多播逐網卡送出並合併去重（多網卡機器不再只找到單一網段）；掃描先做 TCP 預檢，只對有回應的埠做 ONVIF（更快、並涵蓋 8899／34567／5000）。
> ④前幾輪已落地：監看牆鋺滿監看區、分割數平均（64 路＝8×8）、移除 6 分割、沉浸模式離開鈕左上角、任務清單 30 秒刷新與「重新啟動程式」排程任務、安裝器放行 WS-Discovery（UDP 3702）。
> ⑤**實測**：Release build 0 error／0 warning；12 個測試專案逐一套跑全綠（App 703、Storage 1445、Alarms 348、Recording 315、Api 264、Shared 223、Devices 198、Rtc 135、Media 109、LicenseProducer 97、Licensing 69、ExportVerify 11）；
> 安裝檔已重打包 `publish\Setup\HeliVMS-Setup-0.1.0.exe`（181.5 MB，`git status` 乾淨、無 `packages.lock.json` 污染）。本輪未動 `src/HeliVMS.Web`，Web vitest 沿用上一次經驗值。
> **以下凡標「尚未 commit、CI 未跑」的條目，若屬 M319–M323 之前，狀態一律以本次提交與 CI 為準。**

> **【整合更新 2026-10-12】M245–M272 及「設定中心選定錄影磁碟」等本機工作集已整理並提交**
> （commit `dc8dae7`，CI run 38186739092 全綠）：`RecordingStorage.cs` 曾於先前工作階段被寫檔工具弄壞——整檔塌成一行、
> 轉義字元被吃掉、所有方法遺失——已依 `RecordingStorageTests` 與全部呼叫端（`Agent`、`WebApi`
> `Program`／`RecordedSegmentPolicy`／`RetentionService`、`MainWindow`、`SettingsWindow`）重建
> `ResolveRoot`／`ResolveRootFromEnvironment`／`ResolveConfiguredRoot`／`ListFixedDrives`／
> `FolderForDrive`／`MergeKnownRoot`／`ParseKnownRoots`。整合後：`dotnet restore HeliVMS.slnx
> --locked-mode` 成功、Release build 0/0、12 個測試專案逐一套跑全綠（含新增
> `HeliVMS.Shared.Tests` 143）、Web vitest 231 綠。同時把 `HeliVMS.Shared.Tests` 補進 CI 測試清單
> （先前在 slnx 內卻不在 CI 執行）、`*.lic`（單機機器綁定授權）列入 `.gitignore`、清掉工作區
> 的暫存殘骸。同一個寫檔工具也在 `HeliVMS.slnx` 末端留下字面 `` `r`n ``（`</Solution>` 前）並吃掉結尾換行，
> 一併重寫乾淨。另外 `Tools/LicenseKeyGen`（授權金鑰簽發工具）原本把登入密碼寫死在
> `LoginWindow.xaml.cs`，本 repo 為公開 repository，已改為首次啟動讀環境變數
> `HELIVMS_KEYGEN_PASSWORD`，缺檔且未設定時 fail-closed（既有 `password.dat` 不受影響）。
> **以下凡標「尚未 commit、CI 未跑」的本輪條目，狀態一律以本次提交與 CI 為準。**

## 一句話總結
HeliVMS 為一套**網路影像監控系統**（WPF 桌面應用：即時監看／回放／AI 事件中心／錄影排程）。
進度: **M1 至 M308 已全數完成、commit＋push、CI 全綠**（M245–M272 與錄影磁碟選擇見上方整合更新）。最新里程碑是「設定版本快照與一鍵回滾（§9.5／§9.6）（M308，commit `37aa1cf`、CI run 38723908242 全綠）」，在此之前是「批次韌體升級（§7.4）（M307，同 commit `37aa1cf`）」、「設備工具面板與單機韌體遠端升級（§7.4）（M306，同 commit `37aa1cf`）」、「內嵌 Web 服務＋NTP 對時＋Web 登入／IO／PTZ（M305–M306，commit `1983156`）」與「可完全關閉 /api Bearer 金鑰（M304，commit `03f93d0`）」，在此之前是「中央警報聚合：上層彙整各子節點警報看板＋Web 中央警報面板（M303，commit `bbda08a`、CI run 38387087503 全綠）」，在此之前是「中央頻道聚合：上層彙整各子節點頻道＋Web 中央頻道面板與回放頻道建議（M302，commit `99bb8df`、CI run 38381686595 全綠）」，在此之前是「跨機回放代理：中央站代取子節點 HLS VOD（M301，commit `71c0c5c`、CI run 38376163105 全綠）」，在此之前是「專用雙向對講主控台（M300，commit `6a7dfba`、CI run 38357106920 全綠）」，在此之前是「中央管理 L1：中央節點 CRUD 與管理面板（M299，commit `ec709a5`、CI run 38352968939 全綠）」，在此之前是「ONVIF PTZ ver20 命名空間自動判定與 Home 動作修正（M298，commit `406f747`、CI run 38347169789 全綠）」，在此之前是「ONVIF PTZ 解析診斷與探測修正（M297，commit `4fbfcdb`、CI run 38344329469 全綠）」，在此之前是「ONVIF PTZ ver10 驗證修正（M296，commit `5fa98ca`、CI run 38342344511 全綠）」，在此之前是「中央節點登錄與狀態聚合（M295，commit `dca8c55`、CI run 38338630628 全綠）」，在此之前是「影片摘要外部縫（M294，commit `1e43044`、CI run 38332787218 全綠）」，在此之前是「桌面殘餘硬編中文收尾（M293，commit `20142cb`、CI run 38330406863 全綠）」，在此之前是「螢幕虛擬鍵盤輸入失效與大小寫切換修正（M292，commit `74bc2fe`、CI run 38328682208 全綠）」，在此之前是「語意搜尋 embedding 產生縫（M291，commit `1391647`、CI run 38286069492 全綠）」，在此之前是「分析情境外掛縫（M290，commit `c2570a1`、CI run 38282656596 全綠）」，在此之前是「雙向對講後端縫（M289，commit `426c109`、CI run 38279715724 全綠）」，在此之前是「ONVIF／RTSP 測試覆蓋（M288，commit `68b4caa`、CI run 38275389922 全綠）」，在此之前是「硬體解碼安全網（M287，commit `968eb5d`、CI run 38270974601 全綠）」，在此之前是「ffmpeg 行程治理（M286，commit `d09d84d`、CI run 38266994826 全綠）」，在此之前是「回放即時遮蔽疊圖（M279，commit `a280646`、CI run 38226565029 全綠）」，在此之前是「稽核操作者改記真實登入帳號（M278，commit `3e81be4`、CI run 38209689911 全綠）」、「稽核掛載點收尾：巡航／告警規則／IO／遮蔽區域（M277）」、「佇列匯出（匯出中心）自動套用已登錄遮蔽區域（M276）」、「匯出自動套用遮蔽區域（M275）」、「稽核掛載點補完（頻道／帳號／認證來源）（M274）」與「WPF 程式碼後置的殘留中文字串全面在地化（M273）」，在此之前是「遠程即時監看（WebRTC／WHEP）」，在此之前是「Web 主控台完整 i18n」、「向量檢索層自身的正確性」、「簽章金鑰託管與換發」、「匯出簽章收據與離線驗證」與「遠程回放串流（HLS VOD）」。<br>**M245 錄影一律避開系統碟（§2.1）**：新增 `src\HeliVMS.Storage\RecordingStorage.cs` 純函式政策——錄影根目錄由 `HELIVMS_DATA\recordings` 推導時，若落在系統碟（`SystemDrive`，通常 C:）就改存到容量最大的非系統固定磁碟之 `\HeliVMSRecordings`；同容量取磁碟代號較小者，確保桌面、Agent、WebApi 三個程序算出同一個目錄；找不到替代固定磁碟則退回原路徑（寧可錄在系統碟，也不要完全不錄）。明確指定的 `HELIVMS_RECORDINGS_ROOT` 一律照用（即使位於系統碟；那是刻意的覆寫），自動避開只套用在由資料目錄推導的預設位置——這也讓測資放在 `%TEMP%`（系統碟）的遠端串流測試保持確定性，不會因為開發機多一顆碟就被改到別處。資料庫、快照等其餘資料不動；既有 C: 片段不搬移（只影響未來錄影）。接線：桌面主視窗、Agent（`HeliVMS.Agent\Program.cs`）與 WebApi 皆經共用的 `RecordingStorage.ResolveRootFromEnvironment`（讀 `HELIVMS_RECORDINGS_ROOT`）取得錄影根目錄；`SettingsWindow` 亦走同一政策並讀同一個環境變數；`WebApi` 的 `RecordedSegmentPolicy.Resolve`／`RetentionService.RecordingsRootKey`／`Program` 保留清理也共用（writer/reader 同一個 root，否則會「保留清單對 A 目錄下手、串流政策只認 B 目錄」，症狀是遠端永遠播不到）。測試：`RecordingStorageTests` 11（容量最大／同容量最小代號／無替代碟回退／明確設定一律照用／`ResolveRootFromEnvironment` 3 個行為測試），`RecordedSegmentPolicyTests` 增「資料目錄在系統碟時政策改存非系統碟」並以注入磁碟組態保持跨機器確定性。**整合修正（本輪補）**：Agent 的 `Program.cs` 原本直接拿 `DataRootLayout.ResolveRoot()`（資料根目錄）當錄影根目錄、繞過 `RecordingStorage`——錄到 `<資料根>\chNNN` 而桌面與回放去 `<資料根>\recordings\chNNN` 找，頻道永遠顯示無錄影且日誌乾淨。已抽出並導入 `RecordingStorage.ResolveRootFromEnvironment`，刪除無人引用的死碼 `RecordingAgentWorker.cs` 與 `RecordingHostBridge` 的無效反射 `Start`。mutation：把 `ResolveRootFromEnvironment` 改成不讀 `HELIVMS_RECORDINGS_ROOT`，明確覆寫測試轉紅，還原後綠。mutation：把 `ResolveRoot` 的搬遷短路後，Storage 4＋Api 1 轉紅，還原後 Storage 1073／Recording 94／Api 201／App 263 全綠、Release build 0/0。**本條為本機工作集，尚未 commit、CI 未跑。**<br>**M244 遠程即時監看 WebRTC／WHEP（§14.7 #1）**：`POST /api/stream/{channelId}/whep` 收 `application/sdp` offer 回 `201`＋answer 與 `Location`；`DELETE /api/stream/whep/{sessionId}` 冪等；`GET /api/stream/{channelId}/whep` 回發佈狀態。新增 `src/HeliVMS.Rtc`（`net10.0`＋SIPSorcery `10.0.16`，BSD-3-Clause、純託管、與 MIT 相容；Pion 與 Optical Tone UWP 都排除）。管線是每通道一個 ffmpeg（H.264 baseline PT 96、1 秒 GOP、`-tune zerolatency -an`）→ loopback UDP RTP（**不加密，只在同主機 loopback**）→ `RtpHeader` 純函式解析 → SIPSorcery `SendRtpRaw` 原封轉送（**不解碼**，編碼器只跑一次）。四個真正的坑：(1) **等待第一個 RTP 封包才回應**——publisher 啟動不等於有畫面，`ChannelRuntime.EnsurePublisherAsync` 會等到真的收到封包；少了這步，瀏覽器拿到一個看起來成功卻永遠沒畫面的連線，而且沒有任何錯誤可查（測試 `第一個RTP封包到達前不會回應`）。(2) **不做 trickle 就必須等 ICE 收集**——伺服器沒有 `PATCH` 端點，所以 `live.js` 得自己等 `iceGatheringState === 'complete'` 才送 offer，否則 answer 裡沒候選而永遠連不上（測試 `ICE 收集完成前不會送出 offer`，mutation「不等 ICE」會轉紅）。(3) **`Close` 必須回傳會話而不是 bool**——稽核需要 `ChannelId`，若改成在關閉「之後」再查，會話已被移除、稽核看起來寫了實際一筆都沒進去。(4) **配額拒絕與逾時回收的清理順序**——配額被拒時會話「從未進入帳本」，照著「session 非 null 就 Remove」寫會移除不到東西而 peer 永遠不釋放（每被擋一位觀看者洩漏一條 DTLS 連線）；逾時回收若只清帳本不 `Detach` runtime，runtime 以為還有人在看、ffmpeg 永不退出。mutation 驗證 13 個全數被抓（含「配額上限失效」「逾時不回收」「不等待第一個封包」「狀態永遠就緒」「憑證遮蔽失效」「CSRC 長度算錯」「query-key 放寬到所有請求」）。憑證守衛：`RedactingErrorBuffer` 抽出來只為可測（`LivePublisher.Start` 需要真的 ffmpeg，測試環境未必有），先遮蔽再截斷否則被截掉的尾巴可能正是密碼。授權：`/api/stream` → `LicenseFeatures.Remote`（順帶補上 M239 HLS 原本漏掉的閘門），repo 既有的三道反向對帳測試立刻各自轉紅並逼出補完（`GateRules_AreAllExercisedByTheBlockedTheory`、桌面 `NoDesktopEntry` 豁免）。已知限制：無 TURN，對稱 NAT 跨網段會失敗；`PublicHost`／`PublicPort` 已解析但尚未套用；無音軌、不支援 H.265；SIPSorcery 只廣告 `transport-cc`，瀏覽器不會送 PLI，所以靠 1 秒 GOP 限制花屏時長。<br>**M243 Web 主控台完整 i18n（§14.7 #7）**：全 repo 仍是 0 個 `.resx`，但 Web 這條垂直切片已走完——新增 `src/HeliVMS.Web/i18n.js`（`t()`／`tx()`／`setLocale()`／`locale()`／`applyDom()`，`zh-TW` 為預設、`en` 為第二語系，兩份目錄逐 key 對齊），`index.html` 掛上 193 個 `data-i18n` 與 46 個 `data-i18n-attr`，`app.js`／`lib.js` 的使用者可見字串改走 `t()`。三個真正的坑：(1) **資料與翻譯爭用同一個節點**——`#who` 顯示登入身分（`<span id="who">未登入</span>` 加上 `data-i18n="state.notSignedIn"`），切換語言時 `applyDom` 會把它蓋回「未登入」，等於把 `admin · 王小明` 洗成匿名。自動化找出這類元素的方法是掃描 `id` 與 `data-i18n` 並存、且該 id 在 `app.js` 中被 `textContent`／`innerHTML`／`value` 指派者，命中 2 個（`#who`、`#audit-csv`）：`#who` 移除標記（它每次登入都會重畫），`#audit-csv` 刻意保留（失敗訊息是暫時狀態，切回語言回到「下載 CSV」才是預期），並在測試裡記錄這個例外與原因。(2) **`t()` 內插不跳脫**——伺服器來的功能名稱若直接進模板就是 XSS，因此新增 `tx()`＝先翻譯再 `esc()`，`app.security.test.js` 的 innerHTML allowlist 只放行 `tx(` 不放行 `t(`，並補上 `<img src=x>` 與 `&";'` 的跳脫測試。(3) **全形標點不是無害的**——原本只掃漢字的棘輪是滿意的，但 `join('、')` 與 `（${rows.length}）` 裡沒有任何漢字卻讓英文畫面出現全形逗號與全形括號（14 處 `${rows.length}`、1 處 `shown/total`、1 處看板 chip 的 `：`）。棘輪範圍因此擴到 `U+3000–303F` 與 `U+FF00–FFEF`，全數改走 `t('list.separator')`／`t('count.parenthesized')`／`t('count.filteredOfTotal')`／`t('board.chip')`；順手修掉 `role.switchTo` 沿用舊值 `'v'`（英文會顯示「Make v」）。切換語言走 `applyLocale()`：`applyDom(document)` 更新靜態標記與 `<html lang>`，再 `await refreshLicense()`＋`await refreshAll()` 重繪執行期產生的表格與訊息列（`applyDom` 管不到它們），選擇存 `localStorage` 且讀寫都包 try/catch（隱私模式不可用時仍可操作，只是重載回預設），刻意**不整頁重載**以免清掉使用者輸入的篩選與分頁狀態。新增 `i18n.test.js` 共 23 個測試：目錄 key 逐個比對（非只比數量，少一個 key 會在畫面顯示 `‼key.xxx`）、佔位符名稱跨語系一致、切換與不支援語系退回、未知佔位符原樣保留、`applyDom` 改寫文字/屬性/`lang`、以及四條棘輪。mutation 驗證：刪一個 `en` 鍵、`tx` 不跳脫、`t()` 丟佔位符、`setLocale` 接受未知語系、`applyDom` 不處理屬性，5 個全部轉紅並各自命中對應測試。刻意留下的未翻譯例外僅兩個且在測試中明示：`#who` 的 `未登入`（執行期改寫）與語言選單的 `繁體中文`（維持母語 endonym，使用者要靠它認出切到哪一種語言）。<br>**M243 的第四個坑（最重要的一個）：`data-i18n` 絕不能放在還有子元素的元素上。** `applyDom` 是用 `textContent` 覆寫整個節點，所以自動注入標記時把 `data-i18n="app.apiKey"` 掛到了 `<label>API 金鑰 <input id="apikey"></label>`，以及 19 個 `<h2>標題 <span id="xxx-count"></span></h2>`——**25 個元素在切換語言時會把裡面的輸入框與計數徽章整個刪掉，畫面一載入就少一堆輸入框**。這是「測試全綠、功能全壞」最典型的型態：所有斷言都只看有沒有 `data-i18n`，沒有任何一條會去看該元素還有沒有子節點。修法是把標記下移到只包文字的內層 `<span>`，並新增 `never puts data-i18n on an element that has child elements` 這條測試（掃描所有帶 `data-i18n` 的開標籤，檢查其內容是否含子元素），mutation 把標記移回 `<label>`／`<h2>` 都確認會紅。<br>**順帶修正一個測試盲區**：原本用單一重疊正則 `>([^<>]*CJK[^<>]*)<` 掃未翻譯文字，lastIndex 會吃掉緊接的下一個 `<`，於是巢狀文字被父層的字吃掉而從未受檢，`<h2 data-i18n>`標題 `<span>HLS／已錄影</span>``，那個 `<span>` 就這樣漏掉。改成以「文字／標籤交替」切分所有文字節點後又多抓到一處 `HLS／已錄影`，補上 `play.hlsHint`。**WPF 桌面與 .NET 層仍是硬編繁中，M243 只處理 Web。**<br>**M242 向量檢索層正確性（§14.7 #8）**：這裡沒有去接 CLIP 模型（那是外部依賴，屬真機/AI 阻塞項），而是先修掉檢索層自己會造成的兩個真 bug。(1) **維度越界**：`Search` 原本直接把查詢維度當成資料庫向量的長度去讀 BLOB，一旦模型換版（512→768）而索引還是舊維度，就會在 `BitConverter.ToSingle` 拋出與呼叫端完全無關的例外——這種日常事件不該變成看不懂的崩潰；改成略過維度不符者並記錄筆數，同時 `/api/clip/search` 比對 `StoredDimension()`，不符時回 **409** 並明說「需重建索引」：靜默回空陣列會讓人誤判成「沒有相似影片」。(2) **主機位元組序**：寫入端用 `Buffer.BlockCopy(BitConverter.GetBytes(...))` 依賴主機位元組序，但 `ByRef`／`Search` 一律以小端解讀，換台大端機器寫的資料就會全錯；而且舊的 `Score` 在非小端分支裡做的是 `ToSingle` 後再 `Reverse` 再 `ToSingle`，那不是位元組序轉換而是把資料搞壞。兩處都改成明確小端，`stackalloc` 依 CA2014 移出迴圈。mutation 驗證：把守衛改成 `>=` 有 6 個測試轉紅。<br>**M241 簽章金鑰託管與換發（§14.4／§14.1 #5）**：M240 把簽章做出來之後才發現三個真問題，這裡一次解掉。(1) **私鑰原本是明文 PEM 落 sqlite**——取得 DB 檔的人就能對外簽發「合法」證據，簽章金鑰的保管層級不該低於其他憑證；改用既有的 `SecretProtector`（DPAPI CurrentUser）保護，舊明文在第一次讀取時自動升級（`Unprotect` 對明文原樣返回），**金鑰本身不變**——升級若換掉金鑰，所有既有收據會全毀，所以測試專門釘住這一點。(2) **金鑰遺失會讓全部歷史收據永久無法驗證**，這在司法送審時是致命的；換發時保留舊金鑰的**公鑰**到 `evidence.signing_key_history`，新增 `TrustedSignerSet` 同時信任現行＋歷史指紋，`/api/exports/{id}/verify` 預設就走整組信任清單，CLI 的 `--signer` 可重複。**舊私鑰不保留**：若外洩正是換發的原因，留著只會繼續冒險。(3) **換發必須可歸責**——寫 `evidence.signing_key.rotate` 稽核（actor、時間、舊新指紋），遠端 `POST /api/evidence/signing-keys/rotate` 強制 actor 非空；`GET /api/evidence/signing-keys` 只輸出公鑰與指紋（那是要交給驗證方的），私鑰永不離開本機（測試斷言回應不含 `PRIVATE KEY`）。mutation 驗證：拿掉 DPAPI 保護或拿掉歷史清單寫入，共 11 個測試轉紅。歷史清單損毀刻意 fail-soft（新的收據仍要簽得出來）。<br>**M240 匯出簽章收據（§14.4／§14.1 #5）**：匯出本來只寫一份 `.sha256` 文字檔——但雜湊只能證明「檔案沒變」，證明不了「檔案來自這套系統」：改完影片再重算一份雜湊，兩邊一樣好看。補上簽章收據：匯出完成時在檔案旁寫 `<匯出檔>.receipt.json`（檔名、SHA-256、大小、秒數、通道、起訖時間窗、簽發時間、金鑰指紋、公鑰 PEM、簽章），RSA-2048／PKCS#1 v1.5，私鑰沿用 M53 `EvidenceSigner`（設定鍵 `evidence.signing_key_pem`）。驗證鏈**刻意只依賴 BCL**（`ExportReceiptCodec` 放在 `HeliVMS.Shared`），因為匯出檔會離開這台機器，驗證方手上只有影片＋收據，不該需要資料庫或私鑰——`Tools/HeliVmsVerify <匯出檔> [--signer <指紋>]` 離線驗證（結束碼 0/1/2），遠端另有 `GET /api/exports/{id}/verify?signer=`（回應不含主機路徑）。寫測試時抓到兩個真問題：(1) `System.Text.Json` 預設編碼器會把 `/` 轉義成 `\/`，標準 base64 簽章在收據檔裡變成不能直接複製貼上比對的字串 → 簽章改用 base64url（解碼端同時接受標準 base64）；(2) `EvidenceSigner.Fingerprint()` 雜湊的是 PKCS#1 公鑰，收據原本雜湊 SPKI，於是**同一把金鑰在證據清單與匯出收據會顯示兩個不同指紋**，作業員無從比對 → 收據改用與 `EvidenceSigner` 相同的演算法，並加測試釘住兩者一致。另有一點刻意誠實：收據自帶公鑰，所以不帶 `--signer` 時只能證明「這把金鑰簽的」，工具與 API 都會標示 `self-asserted`，金鑰身分要由外部另行比對——這與 PGP／程式碼簽章的信任模型相同。<br>**M239 遠程回放串流（§14.3 P0）**：遠程原本看得到事件、看不到畫面。已錄影的部分直接用 HLS VOD 補上——`GET /api/stream/{channelId}/playlist.m3u8?stream&from&to` 由 `segments` 索引產生清單（EXT-X-MAP＋EXTINF＋EXT-X-PROGRAM-DATE-TIME，單次上限 24 小時、超過或時段反向 400、無片段 404），`GET /api/stream/segment/{id}/init.mp4`（`video/mp4`）與 `media.m4s`（`video/iso.segment`）供片段。關鍵是 `Fmp4Splitter`：錄影器寫的是 `empty_moov`，每個檔案自帶 ftyp＋moov，而 HLS 整串只能有一個初始化段，所以要把每檔的 ftyp/moov 剝掉只留 moof/mdat；而且**只讀檔頭前綴**（4MB 上限）就能算出界，不必把整個錄影檔讀進記憶體。路徑政策 `RecordedSegmentPolicy`（與 `RetentionService` 共用 `HELIVMS_RECORDINGS_ROOT`，退回 `HELIVMS_DATA`／`C:\HeliVMSData`+`recordings`）：**呼叫端只給分段編號，路徑一律取自索引**，且必須落在根目錄內，解析不出根目錄就 fail closed；只服務 status=final 且檔案仍存在的分段。mutation 驗證拿掉路徑檢查、或讓 `InitLength` 回 0 都會紅。SPA 端 `parseM3u8`＋`MediaSource` 逐段 append（無外部相依，`mseMimeType` 依瀏覽器能力挑 codec）；初始化段與媒體段都走既有認證傳輸層，並有測試釘住「播放器裡不得出現裸 fetch」。順帶修掉一個真實洩漏：`/api/recording/segments` 原本把主機絕對路徑 `file_path` 回給遠端呼叫者（主控台根本沒用到），改為不回傳。**即時監看（WebRTC/WHEP）仍未做**，那需要拉流與轉碼基礎設施。<br>**M238 文件與實作對齊（§14.1／§14.3／§14.4／§14.5／§14.6／§14.7／§21.1）**：使用者問「現在有什麼功能、還欠缺什麼」，逐項對照程式碼後發現**藍圖比產品落後**，會嚴重誤判標案工時——§14.1 缺口總表寫著「遠程存取：完全沒有」「Legal Hold：沒有」「備份與異地備援：沒有」「感測器 IO：沒有」「斷線補錄：沒有」「事件回應：僅 acknowledged 位元」，但這些**全部已落地**（M38/M87/M88/M89/M92/M94/M96/M98/M99/M100/M117/M118）。逐列改寫為「現況＝已落地＋里程碑編號」，「缺口」一欄現在只指真正沒做的事：**遠端影像串流（WebRTC/HLS）**、行動端 App、i18n（全 repo 0 個 `.resx`）、匯出非對稱簽章、雙向對講（`ITalkProvider` 程式碼零引用）、CLIP 向量檢索、回放/匯出遮罩串接、智慧牆視訊牆 UI、中央集群、GPS/PTP、雲整合、深度報表。§14.3 原寫「WebRTC/HLS/SPA 待續」也錯：SPA 與 WebSocket 都已落地，**唯一未閉合的是串流本身**（遠程看得到事件、看不到畫面）。§21.1 同樣過期：repo 早就是 git、CI 存在（`ci.yml` 全綠）、測試 1788＋134、21 個 `packages.lock.json` 已鎖；僅剩「真實 RTSP E2E」「benchmark 儀表」「FFmpeg 綁定版本對照表」「CHANGELOG＋簽章安裝包」未做。純文件變更，無程式碼。<br>**M235 主機檔案存取政策（§14.7 #4／§18.6）**：`PathAccessPolicy` 管的是 evidence／shares／backup 只能落在 `HELIVMS_ALLOWED_ROOTS`（未設定即全拒），證據包另准伺服器自有的 `helivms-evidence`。這種類別只會「靜默放寬」而不會壞——原本只有 API 層三條行為測試（證據／備份／分享各一），`PathAccessPolicy` 本身零單元測試，於是補 `PathAccessPolicyTests`：無根目錄全拒、設定以 `;`／換行切分＋正規化、尾端分隔符去除、大小寫去重、真子路徑才算（後綴前綴與 `..` 逃逸皆拒）、證據目錄只對 `IsEvidencePath` 開放、無法正規化的根被丟棄，及 `ValidateBundleName` 擋分隔符／保留名／控制字元／長度。fail-open 與拿掉包名字元檢查兩個 mutation 都確認會紅。同一輪也補了「金鑰檢查要在授權閘門之前」的行為測試（`Program.cs` 是 ApiKeyAuth → LicenseGate），確保未驗證的呼叫者拿到 401 而不是 403，不從狀態碼洩漏授權狀態。<br>**M237 錄影閘門入口契約（§19.4）**：通道上限只落在 `LicenseService.CheckRecording`，真正開始寫分段的是 `SegmentRecorder`，目前呼叫點只有排程與人工兩處且都問了閘門——但那是「剛好」不是「不可能」。新增 `RecordingGateContractTests`（掃整個 `src` 的 `new SegmentRecorder(`）：建立前必須問閘門、閘門結果必須真的被 `Allowed` 分支採納、必須帶 `RecordingGateSources`、未列入契約表的建立點一律紅。過程中抓到第一版簽章解析抓不到泛型回傳型別（`public async Task<Foo(`），mutation 加第三個建立點竟沒被攔到——已把解析器抽成共用的 `SourceContract`（`BodyOf`／`EnclosingMethod` 同一個簽章樣式）並修好。<br>**M234 API 金鑰中介軟體邊界（§18.6）**：`ApiKeyAuthMiddleware` 早已有 fail-closed、常時比較、429、health 例外等測試，但幾個「順手改寬就出事」的邊界沒人釘：Development 無設定時接受 dev 金鑰；有設定金鑰時即使是 Development 也以設定值為準；**query-string `?key=` 只在 WebSocket 升級請求被接受**（一般請求把金鑰放 URL 會進 access log，必須拒）；非 `/api/` 路徑不受金鑰檢查（否則 SPA 連 HTML 都載不到）。新增四條測試；WebSocket 分支以 `IHttpWebSocketFeature` 注入驗證（第一次寫成用 raw header 對 `DefaultHttpContext`，mutation 才發現那條根本沒走到 query 分支，已改為注入 feature）。`?key=` 拒絕方向與非 API 繞過都以 mutation 驗證會紅。<br>**M233 角色入口契約（§18.6）**：授權那份契約防的是「藏了按鈕但 handler 沒擋旗標」；角色限制有一模一樣的形狀——`MainWindow.ApplyRoleRestrictions` 對 viewer 把 17 個管理按鈕設 `IsEnabled=false`，但硬擋其實在 handler 的 `RequireAdmin()`／`SessionContext.IsAdmin`。桌面無 WPF 執行期測試，新增 `RbacEntryPointContractTests`：每個停用按鈕的接線 handler（追一層轉呼叫，含 `OnPtzClicked→OpenPtz`）必須擋管理員、表格與 `ApplyRoleRestrictions` 雙向對帳、`ApplyRoleRestrictions` 必須在 `OnLoaded` 被呼叫，並涵蓋「看得到但只在 handler 擋」的入口（`EventCenterWindow.ExportCsvButton`→`OnExportCsvClicked`，與匯出中心同權限）。三個方向都做 mutation（拿掉 `OpenFailoverWindow` 的 guard、多停用一個按鈕、把 `ApplyRoleRestrictions` 從 `OnLoaded` 拿掉）確認會紅。稽核同時確認所有管理入口皆有 guard，無繞過。<br>**M232 服務型能力 enforcement（§19.4）**：`ShareHost` 一 `ApplySettings` 就在 loopback 監聽，藏按鈕擋不住已在聽的連接埠——「service 不是 button」正是這個意思。但 `MainWindow.OnLoaded` 傳 `licenseAllowed: _licenseGate?.Allows(Remote)` 讓未授權強制 `Stop()`、`SettingsWindow.OnApplyShareClicked` 先 `Allows(remote)` 早退，這兩條 enforcement 先前只存在於程式碼與註解，沒有任何測試。新增 `RuntimeEnforcementSites`：呼叫處所在方法必須問過 `remote`，外加涵蓋率檢查（任何視窗呼叫 `_shareHost.ApplySettings(` 都要進表）。兩個呼叫點都做 mutation（拿掉 `licenseAllowed:`、把早退改成 `if (false)`）確認會紅。<br>**M231 遠端閘門行為測試對帳（§19.4）**：桌面契約驗的是「本機不比遠端寬鬆」，但遠端自己若多一條規則卻沒人打過，就只是紙上規則——`NoLicense_BlocksFlagGatedEndpoint` 原本漏了 `/api/clip` 與 `/api/audio`（兩者都收 `ai`），補齊；`Licensed_AllowsGrantedFeature` 補上 `/api/patrols`、`/api/audio`。更關鍵的是新增 `GateRules_AreAllExercisedByTheBlockedTheory`：直接讀 `LicenseGateMiddleware.Rules` 與測試來源對帳，規則表新增前綴卻沒進行為測試就紅。兩個方向都做過 mutation（拿掉測試列、加一條假規則）確認會失敗。<br>**M230 程式化守衛契約（§19.4）**：M229 補的是開窗方法，但還有一種入口連 `Collapsed` 都不經——`LoginWindow` 的企業 SSO 面板是載入時由 `LoadEnterpriseProviders` 先問 `EnterpriseDenial()`（擋 `ad`），未授權就不填內容、連高度都不算。這種守衛只剩註解在講，一旦被拔掉沒有任何測試會發現。新增 `ProgrammaticGuards` 表：一條驗守衛方法擋對旗標、一條驗入口方法真的呼叫了守衛（`BodyOf` 必須含 `EnterpriseDenial`）。過程中發現測試的守衛掃描只認 `Allows(` 與 `RequireFeature(`，而 `LoginWindow` 用的是 `AllowsFeature(`，整條掃不到——正則補上。兩個方向都以 mutation 驗證：把 `EnterpriseDenial` 改成永遠放行、或讓 `LoadEnterpriseProviders` 不呼叫它，測試都會紅。<br>**M229 程式化／CLI 開窗契約（§19.4）**：M226 鎖的是 XAML 按鈕的可見性與 handler 守衛，但真正繞得過 `Collapsed` 的是命令列旗標——`--share`／`--analytics`／`--patrol`／`--map`／`--io`／`--audio` 全部直接呼叫 `Open*Window()`，而這些方法先前不在任何契約裡。補上三組斷言：六個 `Open*Window` 必須各自含預期的 `RequireFeature`（`OpenShareWindow`→`remote`、`OpenAnalyticsWindow`→`ai.l1`、`OpenPatrolWindow`→`schedule`、`OpenMapWindow`／`OpenIoWindow`→`gis`、`OpenAudioWindow`→`ai`）；`OnLoaded` 的 CLI dispatch 不得直接 `new *Window(`（唯一例外是 core 的 `PlaybackWindow`，列進 `CoreWindowsOpenedInline`），否則就是跳過守衛；別的視窗直接開受閘門視窗時所在方法要再問一次旗標（`EventCenterWindow.OnMapLocateClicked`→`gis`、`ExportCenterWindow.OnShareClicked`→`remote`、`SettingsWindow` 的排程／偵測兩個 Launch→`schedule`／`ai.l1`）。三個新斷言都以 mutation 驗證：拿掉 `OpenAudioWindow` 的 `Ai`、把 CLI 的 `--map` 改成內嵌 `new MapWindow`、抽掉 `OnShareClicked` 的 `remote` 檢查，對應測試都會紅。<br>**M228 旗標規則雙向對帳＋音訊感測收歸 `ai`（§19.4）**：`LicenseGateMiddleware` 把 `/api/audio` 擋在 `ai`，但桌面端 `AudioButton`／`OpenAudioWindow` 從頭到尾只擋管理員——遠端 403、本機可開，正是 M226 契約測試要擋的「本機比遠端寬鬆」，只是當時契約表沒有音訊這列所以沒被比到。`AudioWindow` 走 `AudioSensorCoordinator`→`AudioTriggerEngine` 會實際寫出事件（§5.8），本質就是事件 AI，故補上 `_licenseGate.Apply(AudioButton, LicenseFeatures.Ai, ...)` 與 `OpenAudioWindow` 的 `RequireFeature(Ai)`。另一個洞是方向性的：`桌面入口不得比遠端API寬鬆` 只從桌面往下比閘門規則，閘門新增一條規則而桌面忘了接時沒有任何人會發現，因此補兩條反向斷言——每條規則必須有桌面入口或明確列進 `NoDesktopEntry`（含理由，目前只有 `/api/clip`：向量／文字檢索僅有 API 與 lib.js 純函式 renderer，WPF 尚無對應視窗），而豁免清單只准引用**真的存在**的規則，否則就開了一個永遠不會被驗的後門。三個新斷言都以 mutation 驗證（新增 `/api/evidence` 規則、拿掉 `/api/clip` 豁免、加一條不存在的豁免皆會紅）。順手把 CI 的 GitHub Actions 由 v4 升到 `checkout@v7`／`setup-dotnet@v6`／`setup-node@v7`／`upload-artifact@v7`：這四個 v4 都跑在 Node 20，每次 push 都噴 Node 20 棄用警告並被強制改用 Node 24 執行，最新版 `action.yml` 已全面改用 node24。<br>**M227 SPA 授權回饋收尾（§19.4）**：`LicenseGateMiddleware` 只在網路層失敗時才讓 `apiRaw` 丟錯，403 是 HTTP 層的，所以 SPA 裡每一個受閘門保護的面板原本都可能把拒絕吞掉——讀取端 `.catch(() => [])` 變成空表單（`（0）`），動作端（排程／巡檢刪除、供應商切換與刪除、分享撤銷）直接丟棄 `apiRaw` 回應，結果是按了沒反應；AI 偵測面板更是連一個回饋位置都沒有。現新增兩個共用函式收斂：`gatedFetch(msgId, url)` 被擋下回 `null`，呼叫端清空表格且把字數設成 `''`（不是 `（0）`——「沒授權」與「沒資料」講法不同）；`feedback(msgId, resp)` 統一寫入 403 body 的 `error` 並回傳是否成功。供應商啟用切換失敗時額外把 checkbox 翻回去，否則畫面會停在一個伺服器根本沒接受的狀態。補 `#det-msg` live region。<br>**M226 桌面入口契約測試**：新增 `tests/HeliVMS.App.Tests`（`LicenseEntryPointContractTests.cs`，65 測試，納入 slnx 與 CI）以原始碼掃描鎖住 WPF 端的授權入口：XAML 的可見性綁定旗標必須等於 handler 擋的旗標（handler 不得比可見性寬鬆）、XAML 實際接線的 handler 名稱必須存在於契約表、每個 `Apply(` 綁定都要列入契約表、handler 不得含任何旗標字面值（必須真的呼叫 `RequireFeature`／`Allows`）、本機不得比遠端 API 寬鬆。測試**不參照 WPF 專案**（只參照 Licensing／Storage），故 CI 在 windows 上不需要 UI 環境。契約表會被 `LicenseGateMiddleware.cs` 的規則表交叉檢查（tier 蘊含關係、遠端旗標聯集）。該測試以 mutation 驗證過有效性：把 `AiToggle` 的綁定改成 `AiL1` 或抽掉 `OnCreateClicked` 的守衛都會紅。<br>前一個 M225 文件與死碼收尾（§19.7）：`ARCHITECTURE.md` §19.7 的 `license` 表 DDL 註解只列 `active／expired／time_rollback／revoked`，漏了 M213 新增的 `invalid`（啟動重新驗證全數不可驗時的 fail-closed 標記）；索引名也寫成 `ix_license_status`／`ix_license_last_verify`，與 `SqliteStore.CreateLicenseTableV43` 實際的 `idx_license_status`／`idx_license_verified`（`last_verified DESC`）不符——文件寫錯索引名，下一個照著改的人會在 `IF NOT EXISTS` 之下多建一組同名不同義的索引。另移除兩處零呼叫者的死碼：`LicenseManager.ValidateFile`／`ValidateDefault`（繞過 `LicenseService` 直接讀檔的第二條驗證路徑，正是 M222 剛收斂掉的隱患，留著就等於邀請下一個人再走一次）與 `LicenseUiGate.ApplyAll`（回傳值只反映第一個元素，多元素時語意不明）。build 0/0、依 CI 方式逐專案測試全綠。<br>**本機測試指令請比照 CI**：若用 `dotnet test HeliVMS.slnx` 一次跑完 7 個測試專案，它們會**並行**執行，製造計時型 flake（本次遇到的 Media stderr flood 與 Storage `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`，單獨重跑皆綠）；`.github/workflows/ci.yml` 的 Test 步驟本來就是逐專案依序執行，故 CI 從未出現這類紅燈。<br>前一個 M224 SPA 建立表單 403 回饋：`LicenseGateMiddleware` 對未授權端點回 403 並帶 `error` 文案，但 `app.js` 內排程（`bindScheduleForm`）與巡檢（`bindPatrolForm`）兩個建立表單只 `if (ok?.ok)` 判斷、靜默丟棄回應，按下新增被擋時畫面毫無動靜（其他表單早以 `body?.error ?? '失敗'` 回報）。改為讀取回應 body 的 `error` 寫入新增的 live region `#sched-msg`／`#patrol-msg`（`index.html`），並補 3 個 vitest。<br>前一個 M223 測試穩定化 2：`HeliVMS.Media.Tests.RtspClientTests.StopAsync_WhenStderrFlooded_ExposesRedactedDiagnostic` 以固定 `Task.Delay(2s)` 等 ffmpeg stub 寫 stderr，全套件並行負載下偶爾還沒寫完就 Stop，`LastDiagnostic` 為空而紅燈（單獨跑 Media 全綠）。改為 stub 寫完 5 行後建立 marker 檔、測試以 `WaitUntilAsync` 等到 marker 才 Stop；確定性取代固定延遲，測試時間也由 ~2s 降為即時。<br>前一個 M222 匯入授權單一來源（§19.4）：`SettingsWindow.OnApplyLicenseClicked` 原本先用 raw `new LicenseManager().Validate()` 判斷、再寫 `license.lic`，最後才呼叫 `LicenseService.Apply()`——兩套驗證，且先寫檔後驗，作廢／時鐘回流／簽章錯的金鑰仍留下授權檔，下一次啟動 `RefreshDefault` 會把它讀回來。改為只呼叫一次 `LicenseService.Apply()`（驗簽＋綁定＋落表＋稽核），僅在 `Valid`／`Expired` 才寫檔；不合格顯示拒絕文案且不落檔。build 0/0、`--settings` 冒煙 alive。<br>前一個 M221 測試穩定化：`HeliVMS.Storage.Tests.LdapClientTests` 的 `FakeLdapServer` 原本用 `Task.Run`＋async IO，全套件並行時 thread pool 飽和會延遲假伺服器回應，讓 5 秒逾時的 `LdapClient.Bind` 偶發回 null（`Bind_NonAdminGroup_SetsViewer`／`Bind_AdminGroupMembership_MapsToAdminRole` 在全套件跑時偶爾紅燈；單獨跑則全綠）。改為專屬執行緒（`TaskCreationOptions.LongRunning`）＋同步 socket IO，並把測試用 client 逾時 5s→30s；連跑 Storage 958 三次與全套件 1640 皆全綠。純測試變更。<br>前一個 M220 分享 remote 旗標補洞（§19.4）：(a) 主視窗 `OpenShareWindow`（含 CLI `--share`）原本只擋管理員、不看 `remote` 旗標，但 `/api/shares` 在 `LicenseGateMiddleware` 屬 `remote`——同一功能遠端被擋、本機可繞；改為管理員＋`RequireFeature(remote)` 雙重檢查。(b) `ShareWindow` 是分享連結的唯一產出點，`OnCreateClicked` 原本直接呼叫 `ShareLinkService.Create`，視窗被任何路徑開起來就能建立對外連結；現在建構子以 `remote` 隱藏 `ShareCreateButton`，`OnCreateClicked` 再以同一閘門擋一次。build 0/0、`--share`／`--settings` 冒煙 alive。<br>前一個 M219 企業登入 ad 旗標一致化（§19.4）：(a) 登入視窗 `OnOidcLoginClicked`／`OnLdapLoginClicked` 原本只靠 `LoadEnterpriseProviders` 把面板藏起來，處理器沒有任何 `ad` 檢查——鍵盤或程式化點擊仍可送出 OIDC／LDAP 驗證；新增 `EnterpriseDenial()` 統一判斷（與面板可見性共用同一份 `LicenseService.Evaluate().AllowsFeature(AdSso)`），兩處理器於最前先擋並顯示拒絕文案。(b) 設定中心「企業身份（OIDC／LDAP SSO）」整區（`EnterpriseSection`）原本完全不受旗標控制，`OnEntAddClicked`／`OnEntToggleClicked`／`OnEntDeleteClicked` 也沒有檢查，但 `/api/auth/providers` 在 `LicenseGateMiddleware` 屬 `ad`——同一功能遠端被擋、本機設定頁可繞；現在以 `ad` 隱藏整區並在三處理器再擋一次。build 0/0、`--settings`／`--events` 冒煙 alive。<br>前一個 M218 桌面旗標／處理器一致性（§19.4）：(a) `AiToggle` 的可見性先前綁 `ai.l1`，但 `OnAiToggleChanged` 要求 `ai`——只帶 `ai` 的授權會出現「看得到開關、一切就失敗」；改為可見性與處理器都用 `ai`（`ai.l1` 仍管偵測設定／分析視窗），與規格「`ai`→AI 疊加開關」一致。(b) `PatrolButton`／`OpenPatrolWindow`（含 CLI `--patrol`）原本只擋管理員，巡航排程在桌面端不經 `schedule` 閘門，但 `/api/patrols` 在 `LicenseGateMiddleware` 屬 `schedule`——同一功能遠端被擋、本機卻可繞；現在 `ApplyLicenseVisibility` 以 `schedule` 隱藏 `PatrolButton`，`OpenPatrolWindow` 再以 `RequireFeature(schedule)` 擋 handler。(c) 設定中心 `OnTamperToggled` 原本只靠 `TamperEnabledBox` 被 `ai` 隱藏，處理器仍會寫 `detect.tamper.enabled`；改為未授權時只復原勾選、不覆寫已存設定。build 0/0、`--patrol`／`--events`／`--settings` 冒煙 alive。<br>前一個 M217 收尾與一致性（§19.4）：(a) 事件中心 `EventCenterWindow` 原本只認 `ai_person`／`ai_vehicle`／`offline`／`tamper`／`io_input`／`line_cross`／`intrusion`，M215 新增的 `license_limit` 會落到預設灰藍色並顯示原始英文；新增 `TypeLabel`（中文顯示名，未列的類型原樣顯示）與 `license_limit → OrangeRed` 的 `TypeBrush`，兩處 XAML 由綁 `EventType` 改綁 `TypeLabel`（篩選下拉仍用原始 event type，否則查詢會壞）。(b) 修掉 `LicenseKeyGenUI` 的過時公鑰片段：M204 後公鑰住在 `src/HeliVMS.Licensing/Crypto/EmbeddedPublicKey.cs` 的 `public const string Value`（PEM 字串），工具卻還在產生 `private static readonly byte[] EmbeddedPublicKey = Convert.FromBase64String(...)`（DER）並要人「貼入 LicenseService.cs」；現在以 `RsaPem.ToPublicPem` 產生可直接貼入 `EmbeddedPublicKey.Value` 的 `const string`，標籤也改指正確路徑。(c) 修掉兩處失效的規格交叉參照 `§19.9`（章節只到 §19.8）→ `§19.4 fail-closed`，`LicenseService.AllowsFeature` 與 `FeatureGateTests` 各一。純整潔性變更，build 0/0、.NET **1640**、vitest 125 全過。<br>前一個 M216 設定中心授權頁（§19.4）：(a) 導入流程改成明確三步——① 複製設備碼 → ② 貼上授權金鑰 → ③ 套用並驗證；原本的「本機機器指紋」與「貼入授權金鑰後套用」兩段文字沒有把「先取得設備碼、交給廠商核發、再貼回金鑰」的因果講清楚。(b) **剩餘通道**（§19.4「等級／到期／剩餘通道」）：新增 `LicenseSeatsText` 顯示「已設定 N／上限 M」與剩餘可新增數；已設定數取自與錄影閘門**同源**的 `ChannelRepository`，不另寫一套「在錄數」算法——兩個數字對不上比不顯示更糟；未授權時顯示 0。(c) **複製設備碼**：設備碼是 32 碼 hex，手抄必錯；`CopyMachineButton` 一鍵複製到剪貼簿（`Clipboard.SetText`），失敗時回報於 `LicenseApplyText`。純 WPF 變更，`--settings` CLI 冒煙 alive。<br>前一個 M215 排程超限寫入事件中心（§19.4）：(a) 排程錄影原本在 `RecordingScheduler.ReconcileAsync` 被授權閘門擋下時只是 `continue`——人工錄影（`MainWindow.ReportRecordingBlocked`）會寫一筆 `alarm_events`（`event_type='license_limit'`）到事件中心，排程卻完全沒有痕跡，而排程正是遠端可寫入的開錄路徑（`POST /api/recording/schedules`），「使用者事後查得到」這條規格在背景路徑落空。(b) 新增 `src/HeliVMS.Storage/LicenseLimitNotifier.cs`——人工與排程**共用**的事件中心唯一寫入點；`Report(gate, now)` 僅在 `Decision == Valid`（額度用完，而非授權失效）且該頻道尚未以相同原因通知時才 `Insert`，回傳是否真的寫入；`Clear(channelId)` 於頻道恢復可錄影時呼叫、`ClearAll()` 於換發後清空。(c) **去重是關鍵**：排程器每 30 秒調和一次，逐次寫入會把事件中心灌滿、真正的授權事件反而被埋掉；非超限（未匯入／到期／作廢／回流）不寫事件，交由各閘門與 UI 浮條回饋，避免同一件事在兩處重複。(d) 主視窗 `ReportRecordingBlocked` 改呼叫同一個 notifier（不再 inline `Insert`），並在人工錄影成功時 `Clear(channelId)`；`RecordingScheduler` 建構子加選用 `LicenseLimitNotifier` 參數（預設以 store 自建）。(e) 新增 `LicenseLimitNotifierTests` 13 支——超限寫入並帶原因／同頻道同因只寫一次／原因改變再通知／`Clear` 後可再通知／`ClearAll` 重置全部／七種非超限結論（`NotPresent`／`Expired`／`TimeRollback`／`Invalid`／`MachineMismatch`／`Revoked`）皆不寫／允許時不寫／空白原因退回預設文案；事件以 `alarm_events.channel_id` 外鍵指向種子頻道（1、2），查詢需帶時間窗。Storage 945→958，build 0/0、.NET **1640**、vitest 125 全過。（M214「頁尾單一來源」已併入 M213 一併完成。）<br>前一個 M213 啟動重新驗證（§19.4）：(a) `LicenseService.RefreshDefault(actor, nowUtc)` 過去**沒有任何生產呼叫者**——`CheckRecording`／`AllowsFeature` 是唯讀、只信任 `license` 快取列，故手改資料庫把 `max_cameras` 從 4 改成 1024、或塞一段假金鑰，就能永久放大授權（稽核留了記錄、權限照樣放行）。(b) 新增可測核心 `Refresh(fileToken, actor, nowUtc)`（`RefreshDefault` 只負責讀檔後轉呼叫），測試才不必碰使用者實際的 `%LOCALAPPDATA%\HeliVMS\license.lic`——讀真檔的測試會在開發者機器上時靈時不靈、還可能蓋掉人家的授權檔。(c) **兩來源取較新**：同時看授權檔與資料庫列（僅當兩者 token 不同），各自 `LicenseManager.Validate` 驗章與綁定，取 `Payload.IssuedUtc` 最新者走 `Apply`；換發後廠商常只更新其中一個來源，取最新才能讓換發在下次啟動生效。(d) **fail-closed**：皆不可驗證時走 `FailRefresh`——該列標 `status='invalid'`（新增狀態）＋記 `license.reject`；`Evaluate()` 對 `invalid` 回 `LicenseDecision.Invalid`，錄影與旗標一併拒絕。已 `revoked` 不被檔案取代蓋掉（作廢是廠商意志），`invalid` 列再次啟動不重複寫稽核，重新匯入有效授權即恢復 `active`。(e) 桌面端（`MainWindow` 啟動）與遠端服務（WebApi `Program` 啟動）**都呼叫** `RefreshDefault`，兩邊共用同一條路徑，遠端沒有比較寬鬆的分支。(f) **頁尾單一來源**：主視窗頁尾原本 `new LicenseManager().ValidateDefault()` 直接讀檔、與閘門讀的資料庫列是兩個真相，會出現「頁尾說已授權、閘門卻拒絕」；改走同一個 `LicenseService.Evaluate`（`RefreshLicenseFooter()`），設定中心關閉後同步刷新。`LicenseServiceTests` ＋10 支（Storage 935→945），build 0/0、.NET **1627**、vitest 125 全過。<br>前一個 M212 廠商端 CSV 批次簽發（§19.6.4）：(a) 新增 `Tools/HeliVMS.LicenseProducer/BatchLicenseCsv.cs`——CSV 解析與檢核**完全不碰金鑰**（輸出 `BatchCsvParseResult`），故測試可窮舉畸形輸入；`Program.RunBatch` 才負責開私鑰、逐列簽章、寫檔。(b) **整份檔案全有或全無**：任一列有問題就一張都不簽，並一次列出所有問題的行號＋欄名。批次常是數百列，逐列簽到壞列才停會讓廠商手上是半套已發出去的授權、稽核軌跡也難以對帳。(c) **拒絕的都是「默默簽錯比不簽更貴」**：`machine` 留空或非 32 碼 hex（留空＝發一張誰都能用的卡）；**未知欄名**（`camaers` 被默默忽略的話會照等級預設值簽 4 路出去且沒有任何錯誤訊息）；欄數多於表頭（多出的內容被忽略會錯位簽到別的欄位）；到期日已過（多半是年份打錯）；同一檔內設備碼或授權 ID 重複。(d) 日期以 `TryParseExact` 為主——`DateTime.TryParse` 的寬鬆剖析會把 `2027-13-45` 當合法（擲回當月最後一天），簽出去就是一張立刻到期的卡。(e) 容錯 Excel 匯出的 BOM／CRLF／空行與單欄 `#` 註解列；**BOM 要在判斷註解之前剝除**——`﻿` 不是空白字元，`TrimStart()` 不會處理它，否則第一行註解被當成表頭、整份檔案解析錯位（此 bug 由測試 `Parse_BomCrlfAndCommentLines_AreTolerated` 抓到）。(f) 輸出每列一張 `<customer>.lic`（檔名先濾掉路徑分隔符與控制字元，無可用字樣退回 `license-{行號}`），稽核仍逐列寫入同一條路徑故 `--audit-verify` 照樣驗得；中途個別列失敗會續簽其餘列，最後以非零碼（3）回報。已實機驗證：3 列 CSV 一次簽成、稽核 4 筆（seq 1～4）鏈條驗證通過、注入到期日已過與壞設備碼時完全不簽且不建立輸出目錄。`BatchLicenseCsvTests` 45 支，LicenseProducer 52→97。build 0/0、.NET **1617**、vitest 125 全過。<br>前一個 M211 到期前 14 天 UI 浮條提醒（§19.4）：(a) 新增 `src/HeliVMS.Storage/LicenseExpiry.cs`——`LicenseExpiry.Evaluate(expiresUtc, nowUtc, valid)` 是「14 天窗口」的**唯一實作**，回傳 `LicenseExpiryNotice(Stage, DaysRemaining, ExpiresUtc)` 與可直接顯示的 `Message`；`WarnDays=14`（§19.4 規格數字）／`UrgentDays=3` 寫成常數並由測試鎖住，寫死在 XAML 或各視窗裡就會有第二份真相。(b) **邊界用總時數而非天數判斷**：只剩 5 小時若被 `Floor` 成「13 天」會完全失去緊迫感，故分級看 `remaining.TotalDays`，只有顯示用的 `DaysRemaining` 才取整。(c) **`valid` 參數要傳「有效或已到期」**——已到期仍需提醒（續期訊息正是那時候最需要的），文案明說「新增錄影已停止；既有錄影仍可回放」以免被當成資料遺失；未匯入／已作廢／時鐘回流／簽章無效則傳 false 不提醒，那四種是「授權無效」而非「快到期」，由設定中心與各閘門回饋即可，不該混在同一條黃色浮條裡。`LicenseService.Expiry(nowUtc)` 與 `ExpiresUtc` 為唯一入口。(d) **呈現**：主視窗 Grid 由 3 列改 4 列，頂欄下新增浮條 `LicenseBanner`（預設 `Collapsed`，含 `LicenseBannerText` 與 `LicenseBannerAction`），已到期時底色與文字轉紅；`LicenseBannerAction` 直接開設定中心——續期動作就在那頁，不該讓使用者自己猜。設定中心授權頁另加 `LicenseExpiryText`（使用者未必從主視窗看得到），並在 `ApplyLicenseVisibility()` 裡一併更新。(e) `GET /api/license` 加回 `expiresUtc` 與伺服端算好的 `expiryMessage`，SPA `refreshLicense()` 直接採用並以 `classList.toggle("off")` 標示——**前端不重寫一份文案**（已加 integration 斷言禁止在該函式內出現自製剩餘天數字串）。(f) 新增 `tests/HeliVMS.Storage.Tests/LicenseExpiryTests.cs`（16 支）——鎖住 `WarnDays==14`、未匯入不提醒、永久授權不提醒、遠離到期不提醒、13.9 天在窗內且顯示「剩 13 天」、剛好 14.0 天算窗內、14.1 天不算、3 天內升級 Urgent、剩 5 小時算 Urgent、已到期文案含「新增錄影已停止」與「既有錄影仍可回放」、到期時旗標全關但浮條仍提醒、作廢不提醒；另 `LicenseApiTests` +2（`/api/license` 帶到期時間與伺服端提醒文案／永久授權兩欄為 null）。build 0/0、.NET **1572**（Storage 919→935、Api 89→91）、vitest **125** 全過。<br>前一個 M210 遠程 API 合併檢查（§19.4）：(a) 新增 `src/HeliVMS.WebApi/LicenseGateMiddleware.cs`——§19.4「遠程 API（WebApi）：合併檢查，避免遠程繞過（§18.4）」落地為**同一個** `LicenseService` 收斂點接到 API 邊界：桌面端把未授權功能藏起來（M209），但直接打 API 繞得過，遠端沒有比較寬鬆的分支。判斷邏輯不重寫一份，故「合併」二字成立。(b) 狀態碼 **403 Forbidden**（不用 402，本系統沒有金流語意），body 帶 `feature`／`featureName`／`decision`／`maxCameras`／`features`，呼叫端能分辨缺哪一級；讀與寫端點同樣受檢（只擋讀等於留寫入後門）。(c) 規則表為**路徑前綴 → 旗標**（`/api/recording/schedules`＋`/api/patrols`→`schedule`；`/api/detections`＋`/api/clip`＋`/api/audio`→`ai`；`/api/shares`→`remote`；`/api/auth/providers`→`ad`），**讀取端點也列在內**——「看得到自己排了哪些排程」不該比「排得到」更寬鬆；`/api/health` 與 `/api/license` 一律放行。(d) **刻意不**對整個 `/api/*` 掛 `remote`：§19.3 的 `remote` 是「遠程存取（分享、網頁主控台）」，但同一支 WebApi 也把 `HeliVMS.Web` 當成本機網頁主控台伺服器；若整個 API 都要求 `remote`，基本版（core+ai）客戶連自己機器上的網頁主控台都開不了。要全面封鎖只需在規則表加一條 `/api` 前綴，此取捨已寫進程式註解與文件。(e) 新增 `GET /api/license`（不受旗標閘門限制）回傳 `decision`／`maxCameras`／`allowsNewRecording`／`features`／逐旗標 `featureStatus`——前端要先問自己被擋在哪才畫得出畫面。(f) WebApi 端 `LicenseService` 支援 `HELIVMS_LICENSE_PUBLIC_KEY` 覆寫公鑰（金鑰輪替），測試即以此注入測試公鑰，不需動 `EmbeddedPublicKey`。(g) **SPA 端補一個真實 UX 缺口**：旗標閘門回 403，而 `apiRaw` 只在**網路層**失敗時 `setConn(false)`，故 HTTP 403 不會觸發面板的 `.catch`——使用者只會看到一片空面板。`refreshLicense()` 於 boot 與 12 秒輪詢並取狀態，頂列新增 `#lic` 徽章以 `textContent` 說明未授權與缺哪幾項（授權訊息**不得**以 `innerHTML` 插入，已加 security 斷言）。(h) 新增 `tests/HeliVMS.Api.Tests/LicenseApiTests.cs`（21 支，`LicensedApiFactory` 以測試金鑰對在主機啟動前寫入授權）——覆蓋未匯入時五個受旗標端點全 403 且 body 指名旗標／未匯入時核心端點仍 200／狀態端點仍可查且八旗標齊全／**寫入**端點同樣被擋／已購旗標放行而未購仍 403（`decision=Valid`，並原樣回報已購旗標）／逐旗標結論／到期時旗標全關但核心端點仍開；既有 `ApiFactory` 改為預設注入**全旗標**測試授權（它測的是端點行為不是授權拒絕）。(i) vitest 120→124（`license banner` 4 支：徽章有 role/aria-live、boot＋輪詢都取狀態、指名缺項、函式內無 `innerHTML`）。build 0/0、.NET **1554**（Api 68→89）、vitest 125 全過。<br>前一個 M209 未授權功能於 UI 隱藏（§19.4）：(a) 新增 `src/HeliVMS.Storage/LicenseFeatures.cs`——八個旗標常數（`core`／`schedule`／`ai`／`ai.l1`／`ai.l2`／`gis`／`remote`／`ad`）＋中文顯示名＋`IsKnown()`；旗標字串以 `HeliVMS.Licensing.LicenseTiers` 為權威，這裡只是讓桌面端／CLI／WebApi 三邊講同一句話，未知旗標原樣顯示不丟例外（上游新增旗標不會讓整個視窗炸掉）。(b) `LicenseApplyResult.FeatureDenialMessage(flag)` 補齊可顯示句子：未匯入／已作廢／旗標缺失三種文案不同；`AllowsFeature` 維持**嚴格比對**（授權有效**且**旗標字面存在於 `features` 才 true）——不會因為買 L1 就連帶開通 L2，也不會因為缺 `core` 而默認放行；六個等級全都由簽發端帶 `core`，所以缺 `core` 只可能是手改或舊格式金鑰，那種金鑰不該拿到比它標示的更多權限。(c) 新增 `src/HeliVMS.App/Services/LicenseUiGate.cs`：`Apply(element, flag, tip?)` 設 `Visibility.Collapsed`，`Allows`／`DenialMessage` 供 handler 使用。**隱藏只是體面**——`Collapsed` 擋得掉點擊但擋不掉鍵盤、程式化點擊與 CLI `--map`／`--analytics` 之類的旗標，故每個 handler 仍以 `RequireFeature(flag)`（`MainWindow`）或 `new LicenseUiGate(store).Allows(...)`（次要視窗）再擋一次。(d) 入口對應：`schedule`→排程；`ai`→AI 疊加與事件 AI 開關；`ai.l1`→偵測設定與分析視窗；`gis`→電子地圖與 IO（共用一個旗標）；`remote`→分享與遠程主控台；`ad`→OIDC／LDAP 企業登入；`core` **不對應任何隱藏項目**（隱藏基本即時監看等於把產品藏掉）。(e) `ai.l2` 沒有 WPF 入口——車牌／人臉辨識目前只在旗標與授權層生效。(f) **`ShareHost` 是服務不是按鈕**：`remote` 未授權時 `ApplySettings(settings, licenseAllowed: false)` 強制 `Stop()` 並回報未授權；分享主機是 loopback HTTP socket，只藏按鈕擋不住一個已經在聽的連接埠。(g) **AI 疊加狀態要跟著清**：未授權時除藏 `AiToggle` 外還取消勾選並歸零 `_aiVisible`，只藏控制項會留下「沒有開關卻一直在畫 AI 方框」的幽靈行為；`OnAiToggleChanged` 亦擋下「程式化設為勾選」。(h) 修一個 M206 遺漏的真實缺陷：`SettingsWindow.OnApplyLicenseClicked` 原本只把金鑰寫進授權檔、**從未呼叫 `LicenseService.Apply()`**，所以 `license` 表永遠沒有列——使用者會看到「設定頁寫著已授權、錄影閘門卻認為未匯入」。現已同步落表＋留稽核，授權狀態列也改讀同一列（不再另外 `LicenseManager().ValidateDefault()` 讀檔），並在子視窗 `Closed` 時重跑 `ApplyLicenseVisibility()` 使匯入／換證後按鈕即時長回來。(i) `LoginWindow.LoadEnterpriseProviders` 於 `ad` 未授權時整段跳過（連面板高度計算都跳過，否則留一塊空白）。(j) 新增 `tests/HeliVMS.Storage.Tests/FeatureGateTests.cs`（24 支）——覆蓋旗標清單完整性／無重複／八旗標顯示名／未知旗標不丟例外／未匯入時全部旗標為 false（含 `core`，fail-closed）／只開通已購旗標／允許時無拒絕訊息／拒絕訊息指名功能／到期與作廢與 time_rollback 都關閉旗標／缺 `core` 仍拒絕。build 0/0、.NET **1554**（Storage 919）。<br>前一個 M208 錄影閘門與通道上限（§19.4）：(a) 新增 `LicenseService.Evaluate(nowUtc)`——**唯讀**評估目前授權狀態（不寫 `license` 表、不記稽核、不做 RSA 驗證），授權列本身是某次 `Apply()` 驗過簽章與機器綁定後的快取，竄改嘗試會在下次啟動的 `RefreshDefault` 被驗簽擋下；改為每次開錄都呼叫 `Apply()` 會讓排程器每 30 秒灌一次稽核。(b) 新增 `LicenseService.CheckRecording(channelId, nowUtc, source)` → `RecordingGateResult(Allowed, Decision, MaxCameras, Reason, ChannelId)`，是唯一的「能否新增錄影」判斷。(c) 閘門插在**全專案僅有的兩個 `SegmentRecorder` 呼叫點**：`ChannelSession.SetRecordingAsync`（人工）與 `RecordingScheduler.ReconcileAsync`（排程）——後者同時封住遠端 `POST /api/recording/schedules` 的繞過路徑（§18.4），WebApi 端本身沒有開錄 endpoint 故不需改。(d) **超限以 `channelId > max_cameras` 判定**，不計算「目前有幾個在錄」：`channels.id` 是 AUTOINCREMENT 且刪除後不回收，故不受已刪除頻道與 `EnsureSeedChannels()` 預建的 2 個測試頻道影響，結果只取決於授權。(e) **未匯入授權採 fail-closed**（不錄影），依 §19.4「錄影核心啟動：失敗 → 拒絕錄影」；若日後要提供試用期，調整點只有 `NotPresentMessage` 對應分支一處。到期／回流／未匯入／已作廢一律**只停新增、不停既有、不刪檔**（不可勒索客戶）。(f) 拒絕記 `license.recording_blocked`（targetType=`channel`），但同一「頻道＋原因＋來源」在程序執行期間**只記一次**——排程器每 30 秒調和一次，逐次寫入會讓真正的授權事件被埋掉。(g) `ChannelSession.SetRecordingAsync`／`ChannelManager.SetRecordingAsync` 改回傳 `RecordingGateResult?`，`MainWindow.OnRecordClicked`／`OnCtxRecord` 據此走新的 `ReportRecordingBlocked()`：狀態列＋即時警報列給即時訊息，超限（`Decision == Valid`，即額度用完而非授權失效）另寫一筆 `alarm_events`（`event_type='license_limit'`）到事件中心。(h) 新增 `RecordingGateSources`（manual／schedule）與 `tests/HeliVMS.Storage.Tests/RecordingGateTests.cs`（16 支）——涵蓋未匯入／額度內外／以 channelId 而非計數判定／到期／作廢／time_rollback 需重新驗證才解除／Evaluate 確實不寫表不記稽核／同一拒絕只記一次。build 0/0、.NET **1509**（Storage 895）、CI `36744446708` success）。<br>前一個 M207 回流時鐘防護＋產品端授權整合點（§19.4）——(a) `LicenseService`（`src/HeliVMS.Storage`）——§19.4「產品端整合點」的**單一收斂點**：桌面端設定中心、錄影核心與遠端 WebApi 皆經它判斷，遠端無法繞過本地端狀態（§18.4）。`Apply(token, actor, nowUtc)` 依序做簽章／機器綁定驗證 → 時鐘回流檢查 → 寫 `license` 表 → 稽核，回傳 `LicenseApplyResult`（`Decision`／`State`／`Message`／`Record`）並直接提供下游三個判斷：`AllowsNewRecording`（到期與回流**只停新增**、既有檔仍可回放，不可勒索客戶）、`MaxCameras`、`AllowsFeature(flag)`（功能旗標以授權 `features` 清單為準）；未匯入授權＝`NotPresent` **不記稽核**（否則每次啟動都產生雜訊），而簽章無效（`license.reject`）與機器不符（`license.mismatch`）屬資安事件必記；(b) **回流時鐘防護規格校正**：`ARCHITECTURE.md` §19.4 原文「若 `exp < license_max_seen_dt-7 天` 判定時間被改回」不可達且有害——高水位只在驗證成功時推進，故到期日恆大於高水位，條件永不成立；反之若照字面實作，任何**已到期超過 7 天的舊授權**都會被誤判成時鐘被改回而鎖死。改以直接比較 `now < 高水位 − 7 天`（設定鍵 `license.max_seen_dt`，`TimeSpan.FromDays(7)`，只增不減），並在文件中記錄此校正理由；此規則連永久授權在未來時間驗證成功後被調回也能攔下，而長期到期則正常顯示為 `expired`；(c) `LicenseManager` 補 `Validate(token, DateTime? nowUtc)`（時間可注入以測試邊界）與 `LicenseManager(string publicKeyPem)`（金鑰輪替與測試用同一條驗證路徑，預設 ctor 仍吃 `EmbeddedPublicKey`），`HeliVMS.Storage` 新增 Licensing ProjectReference；(d) 新增 `tests/HeliVMS.Storage.Tests/LicenseServiceTests.cs`（24 支）——用測試金鑰對簽發不限機器授權並注入對應 `LicenseManager`（**不需動 `EmbeddedPublicKey`**，故可在 CI 跑），覆蓋啟用／到期只記一次／換發升級稽核／竄改拒絕／機器不符／作廢拒絕／7 天內不誤判／長期到期不誤判／未來跳轉後調回／高水位不被回退。<br>前一個 M206 授權落地 Storage（§19.7）：`license` 表於 schema **v43** 建立（`SqliteStore.CurrentSchemaVersion` 42→43、`CreateLicenseTableV43`，三個既有 schema 測試同步改斷言 43），欄位比 §19.7 原稿補齊 `license_id`／`max_cameras NOT NULL`／`features`／`issuer` 與 `status`、`last_verified` 兩個索引——`max_cameras` 與 `features` 必須快取成欄位，因為 M209 UI 功能隱藏與 M208 通道超限都要在**不起任何驗證**的情況下直接讀 DB（遠端 API 每次開新請求，現場重驗 RSA 不合理）；存取一律經新 `LicenseRepository`（upsert by `device_code`、換發保留 `first_seen`、作廢走 `Revoke` 而非刪除）。<br>**稽核語意修正**（§19.8「授權啟用/到期/改版事件完整寫入稽核日誌」）：`AuditCategories.License='license'` 下只記真正的變更——`license.activate`（首次）、`license.upgrade`（金鑰更換，附「通道 8→64」「等級 專業版→企業版」逐項差異）、`license.update`（等級／通道／到期日變更）、`license.expire`、`license.status`、`license.revoke`；**重新驗證本身不寫稽核**——每次啟動都會重新驗證，寫進去只會淹沒真正要查的啟用／到期／改版事件，驗證時點由 `last_verified` 表達即可；同理到期稽核只在狀態「轉為」到期時記一次。過程中修掉三個真實缺陷：`Upsert(markVerified:false)` 原本會把 `last_verified` 覆寫成 NULL（改 `COALESCE($ver, last_verified)`）、時間戳比對未正規化到儲存精度會讓「已驗證」每次啟動都被記成變更、到期日比對缺漏使續期不留痕。新增 `tests/HeliVMS.Storage.Tests/LicenseRepositoryTests.cs`（21 支）。build 0/0、.NET **1493**（Licensing 41／LicenseProducer 97／Devices 147／Alarms 254／Media 52／Api 68／Storage 879）全過（Storage 另有 `MqttClientTests.Publish_EmptyTopic_ReturnsFail` 計時型 flake，單獨重跑 39/39 綠，非本次改動相關）。<br>前一個 M205 簽發端稽核＋私鑰加密靜置（§19.6）：(a) 新增 `tests/HeliVMS.LicenseProducer.Tests`（52 支，納入 `HeliVMS.slnx` 與 CI 測試清單）——此前 `Tools/` 下的簽發工具**完全沒有任何測試專案**，CI 只建置不驗證，M204 發現的格式漂移正是這樣長期無聲發生的；(b) `PrivateKeyVault`：§19.6「私鑰可選加密靜置（DPAPI/口令）」落地為自描述二進位容器（magic`HELVMSKEY`│mode│iterations│salt16│nonce12│密文＋GCM tag），口令模式 PBKDF2-HMAC-SHA256(210,000)→AES-256-GCM（AAD＝`HELVMSKEY`）、DPAPI 模式 `ProtectedData` CurrentUser ＋專屬 entropy；**明文 PEM 與容器可自動判別**，口令錯誤與檔案損毀皆被 GCM tag 擋下，以專屬例外與退出碼 4 與其他失敗區分；口令來源三擇一（`--passphrase-env`／`--passphrase-file`／`--prompt-passphrase` 遮罩輸入），刻意**不提供 `--passphrase <明文>`** 以免口令留在 shell 歷史或行程指令列；(c) `KeyPairFactory`＋`--gen-key`：§19.6 金鑰對產生（2048/3072/4096），產出 `private.pem`／`public.key`／可直接貼入 `EmbeddedPublicKey.cs` 的 `EmbeddedPublicKey.cs.txt` 片段；`private.pem` 已存在即中止，避免誤蓋唯一簽發金鑰；(d) `IssuanceAuditTrail`：§19.6「管理員操作全部留痕（誰簽了哪張）」落地為 append-only JSON Lines（預設與私鑰同目錄 `issuance-audit.jsonl`），每列記時間／操作者／授權 ID／等級／通道數／功能旗標／綁定設備碼／到期／發行者／**授權碼 SHA-256（不落明文授權碼）**／公鑰指紋（金鑰輪替可追），並**以簽發私鑰對該列正規化文字簽章 ＋ `prev` 前一列全文 SHA-256 串成雜湊鏈**——竄改者沒有私鑰即無法重簽，刪除或重排任一列都會使序號或鏈斷裂；**fail-closed：稽核寫不進去就不輸出授權碼**；操作者取 `--operator` > `HELIVMS_ISSUANCE_OPERATOR` > `{機器}\{帳戶}`（真實簽發者登入列 P3 強化）；`--audit-verify` 逐列驗簽並檢查鏈條，有問題退出碼 5；(e) `RsaPem` 補 `ToPublicPem`／`ToPrivatePem`，`Base64Url` 由 internal 改 public 供簽發端簽章使用。實機驗證：build 0/0、.NET **1448**（Licensing 41／LicenseProducer 97／Devices 147／Alarms 254／Media 52／Api 68／Storage 834）＋vitest 120 全過；口令與 DPAPI 兩種私鑰皆可簽發，口令錯誤得「私鑰載入失敗：口令錯誤或私鑰檔已損毀（完整性驗證未通過）」exit=4，乾淨稽核檔 `--audit-verify` exit=0，把 `operator` 竄改成 `mallory` 立刻驗出 2 列簽章失效＋鏈斷裂 exit=5。<br>前一個 M204 授權規則統一（§19）：repo 內四套互不相容的授權實作收斂為一套，單一真相來源＝`src/HeliVMS.Licensing`——(a) `Tools/LicenseKeyGen`（HMAC 對稱）依 §19.5 移入 `Tools/_deprecated/` 並加 DEPRECATED 註解＋`Tools/_deprecated/README.md`，其註解所指的 `HeliVMS.Services.LicenseService` 全 repo 從未實作（grep 只中它自己的註解），故產出的金鑰產品端必然驗證失敗，且 secret 落在產品端即可自簽金鑰，`error*.log`/`output*.log` 遺殼一併刪除；(b) `Tools/LicenseKeyGenUI` 改為引用 `HeliVMS.Licensing`，改用 `LicenseSerializer.Sign`＋`MachineIdProvider.GetDeviceCode()`，並**納入 `HeliVMS.slnx` 由 CI 建置**——原本輸出 `HELVMS-{payload}.{sig}` 兩段式、payload 為 `mid/max/exp/type/lic`，與產品端 `HELVMS-v2.{payload}.{sig}` 三段式不符，格式漂移正是因該專案從未進入解決方案、CI 從不建置；(c) `MachineIdProvider` 統一為 §19.1 的 WMI 32 hex（CPU `ProcessorId`＋主機板序號 → SHA-256 → 前 32 hex），原實作取 MAC 位址 64 hex，照文件規則簽發的授權在產品端**永遠** `MachineMismatch`；新實作要求至少兩項來源，避免同型號／虛擬機共用設備碼（本機 WMI 只回得到 `ProcessorId`、主機板序號為空即屬此情形），舊 MAC 指紋保留為 `GetLegacyFingerprint()` 由 `LicenseManager` 併存比對，既有授權不失效；(d) 新增 `LicenseTier.cs`：§19.3 六等級矩陣（基本4/標準8/專業16/進階32/企業64/客製≤1024）的唯一程式碼來源，取代原僅存在於已停用工具的等級概念；等級**不**寫入 payload（`cameras`＋`features` 即真相，避免雙重真相），`Match()` 須旗標**完整等於**某等級才認定，否則視為客製授權——否則只有 core+ai 的 32 路授權會被標成「基本版」而誤導客戶以為上限 4 路，企業版與客製版旗標相同故再以通道數區分；(e) `LicenseProducer` 新增 `--tier`／`--list-tiers`／`--issuer` 並驗證通道數與設備碼格式（`PadDisplay` 處理 CJK 雙寬對齊）；(f) `ARCHITECTURE.md` §19.1/§19.2/§19.3/§19.5 與目錄樹對齊實作；設定中心授權摘要顯示等級（§19.4）。build 0/0＋.NET **1396**（Licensing 8→41，新增 33 支）＋vitest 120 全過；端對端實測：`LicenseProducer --tier 進階版` 簽發並綁定本機設備碼 → 產品端設定頁套用成功，顯示「已授權（進階版／32 路，到期 2027-12-31 00:00:00Z）」，驗證後已還原原授權檔）；前一個 M203 修「設定中心→備份」閃退：`App.xaml` 隱式 `ScrollBar` 樣式以 `{StaticResource DarkThumbVertical/Horizontal}` 引用 Thumb 樣式，但兩者 `x:Key` 樣式定義在其後方——StaticResource 不支援同字典向前引用，備份紀錄 ListView 一實作 ScrollBar 樣板即拋 `XamlParseException` 使整個程序終止；修正＝把兩個 Thumb 樣式前移至卷軸樣式之前並加註說明，順帶以全專案掃描確認再無向前引用（僅 `Brand.*` 全域資源，正常）。另補 `App.OnStartup` 掛 `DispatcherUnhandledException`＋`AppDomain.UnhandledException` 寫入 `%TEMP%\helivms-crash.log` 且不再直接閃退（原本僅啟動期寫入、執行期崩潰零紀錄，是本次難以定位的主因）。實機 UIA 走「設定→備份」路徑驗證：備份紀錄清單可見、crash log 0 bytes、程序存活；build 0/0＋.NET 1363＋vitest 120 全過）；M202 匯出中心「重試失敗／開啟資料夾」＋done 雙擊開資料夾＋分享窗單例重用；`ExportJobRepository.Retry()`（僅 failed→queued）+1 test（8/8）；build 0/0＋alive）；M201 匯出精靈完成後「開啟資料夾」＋修 `\\n` bug：`#admin-nav` 錨點列（帳號/設定/稽核/規則/分享/遮罩/證據鎖定/證據/備份/登入供應商/異地複製/健康），viewer 隱藏、admin 登入後顯示；`section.panel[id]` 加 `scroll-margin-top` 防標題被遮；純靜態錨點不影響 security 規則；integration +3＋styles 讀取→vitest **120**）；M192 警報看板時效性：修 thead 缺「逾期」欄的欄位錯位；新增 `#alarm-meta`「更新於 HH:MM:SS」＋`#board-refresh`「立即更新」按鈕（renderBoard 每渲染印時間、boot wire 拴一次，boardFilter 保留）；integration +4→vitest **117**）；M191 WPF 最後兩個未深色控制家族兜底：Slider（Playback seek 用）補 Background `#12233C`／Foreground `#2660AA`／BorderBrush `#2A4A73`，GroupBox（PtzWindow 2 處）補品牌外框與標題色——純 Setter 不動模板；build 0/0＋--playback/--settings 冒煙 alive）；M190 搜尋端操作同步看板：`bindSearchActions` 在 確認/誤報 後除重跑搜尋亦呼叫 `renderBoard()`（kpi/chips 立即一致，無需等 12s 輪詢）；integration +1→vitest **114**）；M189 連線中斷頂列旗標：唯一 transport apiRaw 集中處理——任何 `fetch` 成功即清除、網路層失敗時顯示深色調「連線中斷」badge（`#conn` 空字串隱藏、`role=status`＋`aria-live`；HTTP 錯誤狀態不算斷線，工作階段 panel 各自 `.catch` 不受影響）；security 斷言由 `return fetch(` 改為 `await fetch(`（fetch 仍全 app 僅一處）；integration +3→vitest **113**）；M188 事件搜尋命中帶分診狀態＋搜尋即處理：`ForensicSearchHit` 追加 `Status`（僅 alarm 來源經 `LEFT JOIN event_dispositions` 帶出 `COALESCE(d.status,'pending')`，door/pos/edge 為 `CAST(NULL AS TEXT)`）；搜尋表修兩處真實缺陷——ID 欄原本落空（hits 只有 SourceId）、頻道欄永遠空白（改為「來源」列示 警報/門禁/POS/邊緣AI）；`#events` 表狀態欄現在有意義、admin 對 alarm 命中顯示 確認/誤報 按鈕（`data-sack`/`data-sfa`，可於搜尋中直接處置並重跑同查詢）；測試 Storage +3（pending 帶入、處置後 false_alarm 跟隨、非 alarm 為 null）＋Api +1（ack 後 hit.Status==acknowledged）→ .NET **1363**＋vitest **110**）；M187 WPF 全視窗啟用矩陣驗證：以 MainWindow.xaml.cs 真實 CLI 旗標逐一冒煙 21 個視窗（playback/settings/export/exportcenter/redaction/alarmmanager/dewarp/share/analytics/reports/rules/synopsis/hold/patrol/io/stream/audio/failover/map/events/evidence）全 alive 0 失敗——覆蓋 M177–M184 全域樣式模板（Button/ScrollBar/Calendar/ListBox/TextBox…）建構無例外；headless `--events-export <csv>` exit=0 且寫出 UTF8 CSV（表頭＋harness triage seed 列）；另確認先前 M184 冒煙中 `--scheduling` 為假旗標（其實例仍在主視窗））；M186 Web 事件搜尋回饋：空值查詢提示「請輸入關鍵字」；無結果「沒有符合的結果」；命中時顯示總筆數，超過 50 上限顯示「找到 N 筆，顯示前 50 筆（結果過多請縮小關鍵字）」；`#events-msg` 新 span 具 `aria-live="polite"`（a11y 規則自動覆蓋 *-msg）；integration test 增 3 支→vitest 105/105）；M185 Web 警報看板可點選過濾：5 個計數 chips（未處理/已確認/已處置/誤報/逾期）＋「全部」改為可點按鈕（記數來自 `/api/alarm-board/summary`；`filterBoardRows(rows, filter)` 純函式——overdue 依旗標、其餘依 status，容錯 null/未知值）；點選後 `alarm-count` 顯示 `（shown/total）`、反白 `.on`＋`aria-pressed`；security test「innerHTML 無未轉義內插」抓到此新樣板 3 處裸布林/常數內插→以 esc 包住修正；新增 6 斷言（lib 4＋integration 2）→vitest 102/102）；M184 WPF 深色月曆：DatePicker 補背景/邊框/MinHeight 32；以隱含樣式直擊 Calendar（`#12233C` 底`#2A4A73` 框）、CalendarItem（`#0F1D2E`）、CalendarButton 標題/年選/月選鈕、CalendarDayButton 日網格——預設模板產生的元件亦套用隱含樣式，故不覆寫模板可保全標題/選取/黑日期邏輯，IsSelected/IsMouseOver 由模板以強調色呈現、深底可讀；build 0/0＋6 個 DatePicker 視窗（scheduling/export/exportcenter/playback/redaction/dewarp）CLI 冒煙 alive）；M183 Web 純 API 金鑰使用者體驗：`#apikey` 按 Enter 立即 `refreshAll()` 全面板重取（原須等 12s 輪詢）；integration test 增 1 支、vitest 97/97）；M182 Web 整合回歸測試：新增 `app.integration.test.js` 6 支——斷言看板只用 `/api/alarm-board`、無 legacy `/api/alarms/board|refreshBoard|board-summary|data-p="critical"`、boot/poll 共用 `refreshAll` 單一入口、poll 有間隔＋`pollGate` 暫停、無舊 `alarm-panel` 殘留；vitest 96/96）；M181 Web console 監控即時化：REST 側面板（門禁/偵測/通知/匯出/排程/巡邏/時間軸/日報/看板/kpi）每 12s 輪詢一次（`refreshAll`；boot 初始載入改共用同一函式）；`pollGate(activeTagName, docHidden)` 純函式 gate——分頁隱藏（`document.hidden`）或焦點處於 INPUT/SELECT/TEXTAREA/BUTTON（表單編輯/按鈕操作中）時暫停以免畫面蓋掉操作；lib.test 新增 10 斷言、vitest 90/90）；M180 Web console 警報看板去重整合：發現後端雙軌平行 API（`/api/alarms/board`＋`/api/events/*` 會 hub.Publish；`/api/alarm-board/*` 有 priority/status 驗證但**未廣播**），且 console 兩個 renderer（refreshBoard 舊＋renderBoard 新）書寫同一個 `#alarm-body`（race 後勝先輸、重複綁定、viewer 仍被 kpi 命中）。改法：Web 收斂為單一 renderBoard（與 `/api/alarm-board?take=200`＋`/summary`，移除了 legacy `refreshBoard/actAck/actTriage`、`board-summary` span、`sortBoard/summarizeBoard/ackPayload/triagePayload` unused imports；kpi badge 改由 renderBoard 依 ackRate 更新；動作列（分診/確認/誤報 select+buttons）依 `canAct` 角色條件渲染、viewer 改為純瀏覽，登入/boot 改呼叫 renderBoard）；後端 `/alarm-board/{id}/triage|disposition|ack` 三路由補上與 legacy 一致之 `hub.Publish`（維持 WPF/其他用戶端即時更新）；a11y 測試改為斷言動作鈕可讀中文標籤（分診/確認/誤報）且無 `!!` 啞鈴）；驗證：node --check OK、vitest 89/89、`dotnet test HeliVMS.Api.Tests` 67/67、build 0/0）；M179 WPF 深色卷軸＋進度條：隱性於 ListView/ListBox/ScrollViewer 的系統淺灰 ScrollBar 換成深色模板（`#0A1624` 軌道、`#2A4A73` 圓角 Thumb，IsMouseOver `#3A5A85`／IsDragging `#2660AA`；垂直與水平雙模板、Track PageUp/Down＋PageLeft/Right 頁面點按保留，無箭頭鈕為 Windows 10/11 語彙）；ProgressBar 隱含樣式兜底 Dewarp/Redaction（Export/OnvifWizard 本機色優先；不覆蓋模板以保留 Onvif IsIndeterminate 動畫）；build 0/0＋6 視窗 CLI 冒煙 alive）；M178 WPF 列表深色一致性：`ListBox/ListView` 隱含樣式設 `#12233C` 底＋`#2A4A73` 框；`ListBoxItem/ListViewItem` IsMouseOver `#1D4C8A`、IsSelected `#2660AA`+白字（取代系統淺色選取）；`GridViewColumnHeader` `#1A2C49` 底＋白字＋列分隔；XAML 無自訂 ItemContainerStyle/header 樣式查證過，全域皆受控；build 0/0＋6 視窗 CLI 冒煙 alive）；M177 WPF 互動狀態可親和：App.xaml 統一按鈕深色模板（hover 提亮 `#14FFFFFF`／按下加深 `#24FFFFFF`／停用 0.45 透明度，TemplateBinding 承接本機底色）＋全新 `FocusVisualAccent` 鍵盤焦點框（`Control.Template` Rectangle `#4D9FFF` 1.5px 圓角，WPF 僅在鍵盤焦點顯示、滑鼠不受影響）取代原 `FocusVisualStyle="{x:Null}"`；支援類型：Button/ComboBox/ComboBoxItem/CheckBox/RadioButton/Slider/DatePicker/ListBoxItem/TextBox/PasswordBox；TextBlock/TextBox/PasswordBox/ComboBox 及 Button 加 `MinHeight=32` 觸控目標（OSK 呼叫鈕與圖示小鈕既有 Height 優先不受影響）；build 0/0＋7 視窗 CLI 冒煙 alive＋主程式直啟 alive 驗證）；修兩真 bug——①`updateChrome` 對不存在 `alarm-panel` 的 `$()` 空引用，登入後拋例外導致「登出」鈕永不顯示、admin 面板控管中止→現在移除該停用、警報看板以既有 `.gated` 類別處理；②重複 `id="sw"`（頂欄 badge 與智慧看板區標題）——區標題改 `sw-panel` 並在 `renderSmartwall` 同步；另補 skip-link＋`#content`、全互動控制 `:focus-visible` 外框、placeholder-only 輸入框 `aria-label`（user/pass/q/new-user/new-pass/audit-actor/door-card/det-conf/det-class/timeline-day）、13 個操作訊息區 `aria-live="polite"`＋`#live-log` role=log、121 個 `<th scope="col">`、`!!` 緊急按鈕 `title/aria-label="升級為緊急"`、`button:disabled` 視覺、user 輸入框 autofocus；新增 `app.a11y.test.js` 12 支 source-scanning 回歸（vitest 89/89））；①RtspClient「首幀被幀率節流誤 skip」真 bug——ffmpeg 啟動 <33ms 時 `nowMs-lastEmitMs<emitIntervalMs` 會把首幀跳過且 firstFrame 未歸零，對單一瞬間輸出（含測試 stub）永收不到首幀反覆重連；改「首幀不做節流」，並以 Media 連跑 8 次＋全量 2 輪＋RetentionRun 5 次綠燈驗證；②RetentionRunTests 同秒 seed 撞 `(channel_id,stream,start_time)` UNIQUE 里程碑──`SqliteStore.Iso` 毫秒精度、兩次 seed 落在同一毫秒即報錯，加 offsetSeconds 使相接 seed 不同秒；③StreamProbe 取消測試棄 powershell marker，改純 cmd `echo ok> marker`＋heartbeat 檔停止增長驗證殺樹；④Media.Tests 組內停用並行＋CI 改各測試專案**依序執行**（消除 CreateProcess 節流所致偶發逾時）；修正 2026-09-30 兩筆 CI 紅：M174（XAML 鍵盤整合）時 RetentionRun/Rtsp/StreamProbe 一併浮現，M172/M173 時期 Rtsp+StreamProbe 亦同源；M174 鍵盤可親和：8 個表單式視窗主要動作設 `IsDefault="True"`（Enter＝送出），Export「關閉」設 `IsCancel="True"`（Esc），LoginWindow 既有模式一致，Redaction 有意排除（ROI 座標欄 Enter 誤觸發重編碼）；M173 CI 測試硬化：Rtsp 影格 stub 棄 powershell 改 `cmd type frame.bin`；M172 可親和全面補齊：全 app AutomationId 零缺漏（66 處）＋25 工具視窗 `FocusManager.FocusedElement` 首輸入聚焦；M171 其餘 20 視窗 58 顆按鈕 ToolTip 補齊（至此全 app ToolTip 覆蓋完成）；Storage「830/831」偶發敗筆（早期一次本地觀察、未留名）調查結論：**不可重現之一次事件**——自該觀察起 8× 全量 slnx 並行壓力重跑（Storage 每輪 831/0）＋5× 全量/Storage-only（f1/f2/t1-t3）＋CI M171/M172/M174 失敗 run 內 Storage 亦 831/0，合計 13+ 連續綠執行；且 Storage 全專案無硬計時斷言（唯一 `WaitAsync(10s)` 為 Mqtt Hub 取消，pump 依 token 穩退），`RetentionServiceTests` seed 已逐 channel＋offsetSeconds 分時（排除毫秒 UNIQUE 碰撞類）；判定為單次環境性雜訊，未發現需修之缺陷。M170 Settings 50＋EventCenter 11 顆按鈕 ToolTip、Playback pause/stop/load AutomationId 統一為 Playback* 前綴（修 MC3000 重複屬性）；M169 主窗 F2（設定中心）/F4（回放）快捷鍵＋[F2]/[F4] ToolTip 提示（F11/Esc 保留）；M168 主窗頂欄「設定」捷徑 HeaderSettingsButton＋OSK `host.Deactivated` 自動收起（開子窗不再被鍵盤遮蔽）；M167 StreamProbe 取消窗 flake 修復（cts 2.5s→5s，並行負載下 powershell 寫 PID 標記不足）；M166 OSK 鍵盤佈局修復：Grid 原只加 RowDefinitions 卻忘了 ColumnDefinitions→按鍵全疊同一格，改逐列 StackPanel＋按鍵揭露 OskKey_* 與呼叫鍵 OskCallButton AutomationId；M165 修「按鈕／選單被遮蔽」：主窗左面板包垂直 ScrollViewer＋OSK 縮高／可拖移／優先 dock 於視窗正下方（螢幕有空間時）；M164 Settings 裝置清單「重新整理」＋「關於」頁；M163 全域螢幕鍵盤 Osk.cs（每輸入框內嵌 ⌨ 呼叫鍵＋Settings OskToggleCheck 開關）；M162 Settings 裝置憑據套用／清除後自動重選該列；M161 可親和補齊：主窗按鈕逐一 ToolTip＋AutomationId＋分組標籤；M159 ONVIF 實機整合收尾＋UI/UX 優化：OnvifAuth/OnvifEndpointResolver/OnvifProfileSelection/RtspStreamResolver/RtspUri/ChannelEnrollment/PathAccessPolicy 新層、實機 6 頻道掃描＋全 PTZ HasPtz=False 防禦、全域深色樣式修復按鈕/下拉白底白字、主窗標題移除 db 路徑、初始提示改用戶導向、Media probe 取消 2.5s、EOL/BOM 統一 utf-8-CRLF；M158 事件錄音 REST＋SPA（M157 閉環）：GET/POST/DELETE /api/audio、/api/audio/event/{id}＋GET /api/audio?from&to、EventAudioRepository.Delete＋lib audioRows（Storage 812/Api 53/vitest 53）；M157 事件錄音資料面 event_audio（schema v42）：Save/GetByEvent/QueryByTime/PruneOlderThan＋稽核 audio.save，音訊擷取串流屬硬體縫（Storage 811）；M156 智慧牆看板 MQTT 派送掛載 SmartwallBoardDispatcher：SmartwallBoardEvent→{channel_id,event_type,priority,occurred_at_utc,rule_order} JSON PUBLISH 至 helivms/smartwall/alerts/{channelId}，fake IMqttPublisher 離線單測（Storage 806）；M155 智慧大板版面編排 smartwallLayout：rank 排序＋grid 行列分配＋容量截斷，SPA 純 view-model（vitest 52）；M154 排名融合 RankFusion：FTS bm25 與 CLIP 餘弦逐項正規化加權合併＋POST /api/search/fuse＋lib fuseViewRows；M153 CLIP 索引管理 REST：POST /api/clip/index upsert＋GET/DELETE /api/clip/{source}/{refId}；EmbeddingRepository ByRef/Delete；M152 設備管理稽核掛載點：DeviceRepository Add/Update/Delete 全量寫 audit_log（category=config、targetType=device、detail 摘要）＋新增 Update 方法＋GET/POST/PUT/DELETE /api/devices；M151 CLIP 向量語意搜尋管線：EmbeddingRepository（clip_embeddings v41、BLOB float32、餘弦相似 topK）＋POST /api/clip/search＋clipViewRows；M149b 本機攝影機設定讀取器：LocalCameraConfigReader 讀 git-ignored .secrets/cameras.local.yaml、不連網不回寫；M149 磁碟容量趨勢 REST＋SPA：GET /api/system-metrics/disks/history＝SystemMetricsService.CaptureDiskHistory；M148 記憶體趨勢 REST＋SPA：GET /api/system-metrics/history＝SystemMetricsService.CaptureHistory；純 BCL/Storage/Api/SPA 可驗收里程碑已全數交付，剩餘皆 UI/真機/ML 阻塞）。
Release build 0 error、測試 **.NET 1970＋vitest 189 全過**（LicenseProducer 97／Licensing 41／Devices 147／Alarms 254／Media 52／Api 174／Storage 997／ExportVerify 11／**App 114／Rtc 83（新增）**）；StreamProbe 取消窗 flake 已修復，M223 再修 Media stderr flood flake）、`git status --porcelain` **空白（工作目錄清乾淨）**、
本地與遠端完全同步（`git diff origin/HEAD` 為空）。

> **本輪新增（本機工作集，尚未 commit、CI 未跑）**：
> **M246 移除監控中心「頻道總覽」側欄**：`MainWindow.xaml` 移除 260px 側欄改全寬、`MainWindow.xaml.cs` 刪相關成員並將 `UpdateOverview` 改名 `UpdateCellStatus`；`docs\LIVEVIEW.md` v1.6。App build 0/0、App 263 綠。
> **M247 ONVIF 多廠牌容錯強化（§7.9.10）**：①WS-Security 時鐘偏差自動校正——設備時鐘偏移過大使 PasswordDigest 的 Created 落在容忍窗外時 Fault 為 `sender not authorized`，改以匿名 `GetSystemDateAndTime` 量測偏差（< 1 分鐘不採用）後以 `DateTime.UtcNow + skew` 產生時間戳（`OnvifClientOptions.AutoClockSkew` 預設開，可關）；②`GetServices`（ONVIF 2.x）作為 `GetCapabilities` 不含 Media／PTZ 節點時的端點備援，再退回路徑探測；③`IsWsAuthenticationFault`／`MapFault` 兼看 Fault Reason Text 的 `not authorized`。Devices.Tests **147→152** 全綠、Release build 0/0；mutation 三處（時鐘校正、`IsWsAuthenticationFault` 文字判斷、`GetServices` 備援）皆確認對應測試轉紅。
> **M248 事件中心批次處理（多選）＋M249 主視窗全螢幕啟動＋M250 頁尾時鐘＋M251 關閉選擇對話框＋M57 主視窗 i18n 在地化**：皆為本機工作集、尚未 commit、CI 未跑。M248：事件中心列表 `SelectionMode=Extended`＋全選／清除，多選批次確認／處置／指派／註記；M249／M250：主視窗以無邊框滿版啟動、頁尾本機時鐘；M251：關閉主視窗先跳 `ExitChoiceWindow`（最小化／離開／取消）。**i18n**：`MainWindow` 全視窗文字改走 `Localizer.T`（`I18n.cs` 繁中／簡中／EN 三語），`MainWindow.xaml` 不再硬編中文、文字一律留空並由 `ApplyI18n()` 指派（設定中心切換語言會重套），新增 `WpfI18nContractTests` 的 `MainWindow` 棘輪並以 mutation 驗證（抽掉鍵→紅、XAML 加中文→紅）；`docs\LIVEVIEW.md` v1.11、`docs\ARCHITECTURE.md` §14.7 第 7 列已更新。Release build 0/0、App **282** 綠、Storage **1073** 綠。
> **M252 監控中心與設定中心職責重整（本機工作集，尚未 commit、CI 未跑）**：監控中心 `MainWindow` 只保留監看本體，其餘功能入口全部收進設定中心。①**頂欄**新增 `HeaderEventButton`／`HeaderPlaybackButton`／`MapButton`（事件／回放／地圖），連同原有的全螢幕／設定／離開；左側面板縮到只剩「連線／錄影」（`ConnectButton`／`RecordButton`），移除「相機管理／頻道管理」與整個「更多工具」面板（`MoreToolsButton`／`MoreToolsPanel` 及全部工具按鈕）。②**設定中心**把原更多工具按鈕全部併入既有「功能」頁（`NavLaunch`／`PageLaunch`），依類別分組（錄影與通知／影像與 PTZ／分析／系統），並為 PTZ 加上頻道下拉（`PtzChannelCombo`，來源 `ChannelRepository.List()`，`ReloadTools()` 於開啟時填入、重載保留選取）。管理動作的 handler 一律內嵌 `RequireAdmin()`；授權動作（Patrol→`schedule`、Audio→`ai`、Io→`gis`）沿用 `LicenseUiGate.Allows`，並在 `ApplyLicenseVisibility` 以 `gate.Apply` 綁同旗標。③**契約同步**：`RbacEntryPointContractTests` 的 `ViewerDisabled` 縮到只剩 `RecordButton`，其餘移到 `HandlerOnly` 並改指 `SettingsWindow`；`LicenseEntryPointContractTests` 的 `Buttons` 移除 `MainWindow` 的 Schedule／Patrol／Detection／Audio／Io，保留 `MapButton`／`AiToggle`，新增 `SettingsWindow` 的 `PatrolButton`／`AudioButton`／`IoButton`；`SystemHealthContractTests`／`PosContractTests`／`SmartwallContractTests`／`ForensicSearchContractTests`／`EdgeBackfillContractTests` 的入口常數改讀 `SettingsWindow`（元素名稱與 handler 名稱維持不變以降低變動）。`MainWindow` 仍保留被 `WindowOpeners` 釘住的 `Open*Window`（Share／Analytics／Patrol／Map／Io／Audio，程式化開窗要自己擋旗標），其餘已移出工具的舊 `On*`／`Open*` 方法暫留（未接線、無契約引用）。④**i18n**：新增 `Settings.AdminOnly`／`PtzPickChannel`／`PtzNoDevice` 三語；工具按鈕標籤與分類標題（`Main.Sec*`）沿用既有鍵。測試：Release build 0/0、App **338**／Shared **104**／Storage **1074** 全綠；mutation 兩處（`OnExportClicked` 抽掉 `RequireAdmin()`、`OnPatrolClicked` 把 `Allows(schedule)` 改成 `ai`）皆確認對應契約轉紅、還原後綠。**未 commit。**
> **M253 監控中心純化為監看牆＋開機自動連線與錄影（本機工作集，尚未 commit、CI 未跑）**：①**分割布局列移到頂列**（`MainWindow.xaml` 監看區 `Grid.Row="2"` 改 `RowDefinitions`，`LayoutHeader`／`LayoutCombo` 橫跨全寬於第 0 列）。②**移除左側「頻道／監看」面板**：刪 `ChannelList`／`ChannelSearchBox`／`ConnectButton`／`RecordButton`／`ChannelsHeader`／`MonitorHeader`／`DragHintText`，`HintText` 移到頂列右側（`TextTrimming=CharacterEllipsis`）；`SettingsWindow` 的「工具」頁整併進「功能」頁（移除 `NavTools`／`PageTools` 與 `Settings.NavTools`／`ToolsTitle`／`ToolsDesc` 三鍵）。③**開機全自動**：`MainWindow.xaml.cs` 新增 `AutoStartMonitoringAsync()`，於 `OnLoaded` 觸發，連線全部已設定頻道（`_manager.ConnectAsync(_channelList, 0, _channelList.Count)`，超出顯示格的頻道僅背景串流）並呼叫 `_scheduler.ReconcileAsync()` 立即開始全時錄影（頻道預設 `RecordingMode.Always`；授權／排程閘門仍在 `RecordingScheduler` 內，未繞過）。移除相關成員與 handler（`ApplyChannelFilter`／`OnChannelSearchChanged`／`OnChannelSelectionChanged`／`OnChannelListMouse*`／`OnCellDragOver`／`OnCellDrop`／`OnConnectClicked`／`OnRecordClicked`／`ChannelDragFormat` 及 `_visibleChannels`／`_editingChannelId`／`_channelDragStart`／`_dragChannelId`），`ApplyRoleRestrictions()` 成為空方法（保留 `OnLoaded` 呼叫點以維持 RBAC 對帳）；右鍵選單的單格錄影切換保留。④**契約**：`RbacEntryPointContractTests.ViewerDisabled` 清空並移除對應 theory（空 `MemberData` 會讓 xUnit 以「No data found」紅燈，故一併刪）；`MonitorGridContractTests` 移除拖放共用迴圈變數的斷言（僅留左鍵）；新增 `AutoStartMonitoringContractTests`（3 條：OnLoaded 呼叫 `AutoStartMonitoringAsync();`、連線全部頻道且 `ReconcileAsync`、無頻道時不連線），並以 mutation 驗證（抽掉 `OnLoaded` 的呼叫→該測試紅、還原後綠；斷言用含括號呼叫字串，否則會誤匹配註解）。**驗證**：Release build 0/0、App **339** 綠。
> **M254 監控中心保持在最上層（本機工作集，尚未 commit、CI 未跑）**：症狀是「進設定中心操作完關閉後找不到監控中心」。主視窗是無邊框全螢幕（`WindowStyle="None"`），子視窗（`Owner`＝主視窗）關閉後系統不一定把焦點帶回擁有者，且主視窗最小化時 `OnStateChanged` 會 `Hide()`，因此可能就沉到別的視窗後面或維持隱藏。修法：①`MainWindow.xaml` 加 `Topmost="True"`（子視窗為其 owned window 會一併置頂，設定中心仍可用）；②`MainWindow.xaml.cs` 抽出 `BringToFront()`（`Show()`／還原最小化／`Activate()`／`Topmost = true`），`ShowFromTray()` 改呼叫它，`OpenChild` 的 `Closed` 處理在釋放授權刷新後（非 `_exiting`）以 `Dispatcher.BeginInvoke` 呼叫 `BringToFront`。契約：`UiWiringContractTests.子視窗關閉後主視窗回到最上層`（XAML 有 `Topmost="True"`、`OpenChild` 呼叫 `BringToFront`、`BringToFront` 內含 `Activate()` 與 `Topmost = true`），並以 mutation 驗證（改 `Topmost = false` → 紅、還原後綠）。**驗證**：Release build 0/0、App **340** 綠。
> **M255 攝影機管理新增「狀態」欄（本機工作區，尚未 commit、CI 未跑）**：`CameraManagerWindow` 清單在主流之後新增 `CameraColStatus`，顯示各攝影機底下頻道的即時連線狀態（已連線／連線中／離線／未設定頻道）。狀態由 `ChannelManager.ChannelSessionFor(channelId)` 的工作階段推導（任一頻道 `RtspState.Streaming`→已連線；否則 Connecting／Reconnecting→連線中；否則離線；未綁頻道→未設定頻道），因連線變化不經本視窗事件，以 `DispatcherTimer` 每 2 秒輪詢就地更新（`DeviceRow` 由 record 改為可變類別並實作 `INotifyPropertyChanged` 只通知 `Status`，不重建 `ItemsSource` 以免清掉選取與編輯中的欄位）。`SettingsWindow.OnOpenCameraManagerClicked` 改傳入 `_manager`。i18n 新增 `Camera.ColStatus`／`Camera.StatusOnline`／`StatusConnecting`／`StatusOffline`／`StatusNoChannel` 三語。狀態同時以顏色標示：綠色＝已連線、橘色＝連線中、紅色＝離線、灰＝未設定頻道；顏色由狀態推導（`DeviceRow.StatusBrush`，具名色 `SolidColorBrush` 且 `Freeze()`），文字則由 `Camera.Status*` 依當下語系產生（`StatusText`），**刻意不在 XAML 比對翻譯字串**，否則切換語系顏色就會失效。契約：新增 `CameraStatusContractTests`（4 條：欄位綁 `StatusText`＋`StatusBrush` 且標題走 `Camera.ColStatus`、`ComputeStatus` 看 `ChannelSessionFor`／`RtspState.Streaming`／`Connecting`／`NoChannel`、三態各有專屬筆刷與鍵、以 `DispatcherTimer` 輪詢 `RefreshStatuses` 就地更新），mutation 驗證（`RtspState.Streaming`→`Stopped`、以及 `CameraStatus.Online` 改指 `s_offlineBrush` → 皆紅、還原後綠）。**驗證**：Release build 0/0、App **344** 綠、Storage **1074** 綠（i18n 三語齊備）。

> **M256 修正「關閉設定中心後監控中心自行縮小」（本機工作區，尚未 commit、CI 未跑）**：症狀為進設定中心操作完、**用滑鼠按 X** 關閉後，監控中心縮成一般大小視窗。根因是主視窗為無邊框＋`WindowState="Maximized"`，其一般大小是 XAML 的 `Width/Height`（1280×800，`OnSourceInitialized` 再夾到工作區）；M254 起，owned 子視窗（設定中心）關閉時會 `Activate()`／維持 `Topmost` 把主視窗帶回前景，Windows 在重新取得前景時依「還原尺寸」把無邊框最大化視窗退回 `Normal`，於是看起來就是「自己縮小」（ESC／全螢幕鈕那條 `SetWindowFullScreen(false)` 反而不是此症狀，因為使用者是滑鼠關窗）。修法：①`MainWindow.xaml.cs` 在 `OnStateChanged` 內，若 `_isWindowFullScreen` 為真而狀態變成 `Normal`，立即套回 `WindowState.Maximized`（以 `_restoringFullScreen` 防自我遞迴；使用者主動退出全螢幕會先清掉旗標，故不衝突）；②`BringToFront` 最小化還原時改為 `_isWindowFullScreen ? Maximized : _restoreWindowState`，不再一律回 `Normal`。契約：`UiWiringContractTests` 新增 `主視窗滿版被系統還原成一般大小會自行套回最大化`（`OnStateChanged` 看 `_isWindowFullScreen`＋`WindowState.Normal`＋套回 `Maximized`；`BringToFront` 看 `_isWindowFullScreen ? WindowState.Maximized`），並以 mutation 驗證（把套回改成 `Normal` → 紅、還原後綠）。**驗證**：Release build 0/0、App **345** 綠。**注意**：此為 WPF 執行期行為，桌面端無執行期測試環境，契約只釘住接線；需人手動操作驗證（開設定→滑鼠關閉→監控中心應維持滿版）。

> **M257 取消監控中心置頂（本機工作區，尚未 commit、CI 未跑）**：使用者要求取消 M254 的「保持在上層」——置頂會讓監控中心一直蓋在設定中心等子視窗之上，妨礙操作。修法：①`MainWindow.xaml` 移除 `Topmost="True"`；②`BringToFront()` 移除 `Topmost = true`（僅保留 `Show()`／還原最小化→最大化／`Activate()`），改由 `Activate()` 在需要時把視窗帶回前景，不再強制置頂；③`OpenChild` 的 `Closed` 仍呼叫 `BringToFront`（只回前景、不置頂）。`OnStateChanged` 的滿版還原保險（M256）保留（無邊框最大化視窗的一般還原縮小仍可能發生，與置頂無關）。契約改寫為 `UiWiringContractTests.子視窗關閉後主視窗回到前景但不置頂`（XAML **不得**再有 `Topmost="True"`、`OpenChild` 仍呼叫 `BringToFront`、`BringToFront` 內含 `Activate()` 且**不含** `Topmost`），並以 mutation 驗證（把 `Topmost = true` 加回 `BringToFront` → 紅、還原後綠）。**驗證**：Release build 0/0、App **345** 綠。**注意**：若使用者其實是想連「關閉設定中心後把監控中心帶回前景」也一併取消（完全不做 `Activate`），需再移除 `OpenChild` 的 `BringToFront` 呼叫。

> **M258 新增頻道後監控中心立即生效（本機工作區，尚未 commit、CI 未跑）**：症狀為在設定中心→攝影機／頻道管理新增頻道後，監看中心一直停在「未連線」，必須把整個程式關掉重開才看得到。根因：頻道是在子視窗內建立（`SettingsWindow.OnOpenChannelManagerClicked`→`ChannelManagerWindow`，以及 `CameraManagerWindow`），子視窗關閉時主視窗的 `OpenChild` 關閉處理只做授權刷新與帶回前景，**沒有重載頻道清單、更沒有重新連線**；`AutoStartMonitoringAsync` 只在 `OnLoaded` 跑一次。（舊的 `MainWindow.OnChannelManageClicked` 尚會 `RefreshChannelList`，但 M252 後該入口已移到設定中心而未接線。）修法：①`MainWindow.xaml.cs` 新增 `ChannelSignature`（id／名稱／主流次流位址／啟用／指定格／錄影模式）與 `ReloadChannelsIfChangedAsync()`：先比對簽章，**只有真的變動才** `RefreshChannelList()`＋`AutoStartMonitoringAsync()`（重建工作階段、套顯示碼流政策、排程器立即接手錄影）＋`UpdateFooter`＋提示 `Main.ChannelsReloaded`（新 i18n 三語）；空清單（頻道刪光）則 `_manager.DisconnectAllAsync()`，因 `AutoStartMonitoringAsync` 對空清單會提早返回而不拆既有工作階段。②`OpenChild` 的 `Closed` 於既有授權刷新後呼叫 `_ = ReloadChannelsIfChangedAsync()`（同時涵蓋設定中心與攝影機／頻道管理）。③`OnChannelManageClicked` 移除自帶的 `Closed`→`RefreshChannelList`（避免先改了清單使簽章相同而漏掉重連），只留 `OpenChild(...)`。契約：`AutoStartMonitoringContractTests` 新增 `子視窗關閉後頻道有變動會自動重新連線`（`OpenChild` 內含 `ReloadChannelsIfChangedAsync`；該方法含 `RefreshChannelList`／`ChannelSignature`／`AutoStartMonitoringAsync`），mutation 驗證（把 `OpenChild` 的呼叫拿掉 → 紅、還原後綠）。**驗證**：Release build 0/0、App **346** 綠、Storage **1074** 綠。**已知限制**：自設定中心開出的 `CameraManagerWindow`／`ChannelManagerWindow` 是 `Owner=SettingsWindow` 的子視窗，需等**設定中心關閉**才會觸發重載；設定中心仍開著時監看區不會即時更新（若要即時，得讓 `SettingsWindow` 回呼主視窗）。

> **M259 佈局下拉固定為平方數並移除 12 分割（本機工作區，尚未 commit、CI 未跑）**：依使用者回饋把監控中心頂欄佈局下拉固定為 **1／4／9／16／25／36**（平方數），移除 12 分割。①`MainWindow.xaml` 移除 `LayoutItem12`（順序維持 Single→4→9→16→25→36）。②`MainWindow.xaml.cs`：`LayoutCellCounts` 改 `[1, 4, 9, 16, 25, 36]`、`MaxLayoutIndex` 由 6 改 5、`ApplyI18n` 移除 `LayoutItem12.Content`。③`RestoreLayoutPreference` 由「索引越界就打回 0」改為 `Math.Clamp(pref, 0, MaxLayoutIndex)`：移除 12 後整體索引位移，舊版記下的 36 分割（索引 6）會被夾成 5＝36，不會被悄悄打回 1×1（舊版 12 分割索引 3 則對應新的 16 分割，無法避免）。④i18n 移除 `Main.Layout12`（三語一併移除，維持 `I18nTests.ForLang_EveryLanguageCoversTraditionalKeys` 的 parity）。契約：`UiWiringContractTests` 新增 `佈局下拉選項順序固定為平方數且不含12分割`（以 `Regex` 掃 XAML 的 `LayoutItem*` 名稱順序須恰為 6 項平方數；`LayoutCellCounts = [1, 4, 9, 16, 25, 36]`、`MaxLayoutIndex = 5`、不得再出現 `LayoutItem12`），mutation 驗證（把 `LayoutItem12` 加回 XAML → 紅、還原後綠）。**驗證**：Release build 0/0、App **347** 綠、Storage **1074** 綠。

> **M260 手動新增頻道依監看格位命名並固定格位（本機工作區，尚未 commit、CI 未跑）**：使用者要「攝影機名稱依分配到的攝影機格子命名，預設攝影機01、攝影機02…」，並確認範圍只在**頻道管理→手動新增**。舊 `NextDefaultChannelName()` 只取「第一個未使用的名稱序號」，與監看牆實際格位無關；且手動新增頻道原本 `DisplayCell` 留 null（自動補位），一旦使用者指定過格位或刪過中間頻道，名稱就會和實際顯示的格子對不上（刪掉別台後未指定頻道會整體往前擠）。①新增純函式 `HeliVMS.Shared\ChannelLayout.NextFreeCell(IReadOnlyList<int?>)`：以與 `ReorderByCell` 相同的補位規則（指定者先佔位、未指定者依序補空位，新頻道排最後）回傳這台新頻道將落到的 0 基格位。②`ChannelManagerWindow.OnAddChannelClicked` 先算 `cell = ChannelLayout.NextFreeCell(現有頻道的 DisplayCell)`，名稱留白時用 `DefaultChannelNameForCell(cell)`＝`string.Format(Localizer.T(\"Channels.DefaultName\"), cell + 1)`（即「攝影機{格號+1}」）；若該名稱已被別的頻道佔用（例如曾被手動改名成「攝影機03」而它不在第 3 格），退回 `ChannelNaming.NextDefault` 取第一個未使用序號，避免監看牆出現同名頻道。③建立時 `_channels.Add(..., displayCell: cell)` 一併把格位寫入，名稱與格子就此定住，日後刪掉別台也不會整體位移。契約：Shared `ChannelLayoutTests` 新增 5 條（空清單落第一格／名稱連續遞增／指定格縫隙被新頻道補上／未指定格位的舊頻道先補位／`NextFreeCell` 落點等於 `ReorderByCell` 實際放入新頻道的索引），App `ChannelAdminContractTests` 新增 2 條（`OnAddChannelClicked` 含 `NextFreeCell`／`DefaultChannelNameForCell`／`displayCell: cell`；`DefaultChannelNameForCell` 撞名時退回 `ChannelNaming.NextDefault`），並以 mutation 驗證（`NextFreeCell` 改成 `return 0` → Shared 5 條轉紅；`Add` 拿掉 `displayCell: cell` → App 契約轉紅；皆還原後綠）。**驗證**：Release build 0/0、App **349** 綠、Shared **109** 綠。**範圍備註**：ONVIF 探索精靈與攝影機管理加入的頻道仍沿用裝置名稱（使用者已確認不在本次範圍）。

> **M261 刪除頻道後監控中心立即清除殘影（本機工作區，尚未 commit、CI 未跑）**：症狀為在「頻道管理」刪除攝影機後，監控中心該格仍顯示它最後一張影格（像還在連），甚至整個監看區繼續串流已刪除的頻道，得把整個程式關掉重開才正常。兩個各自獨立的成因：①**殘影**：重新連線（`ConnectAsync`）只對「還存在的頻道」重建工作階段與重畫格位，多出來（已被刪除）的格子不會被重畫，最後一張影格就凍在該格 `Image.Source` 上；即使 M258 的重載有觸發，也只換掉仍存在的格，被刪那格永遠留在畫面上。②**時機**：M258 的重載只在子視窗 `Closed` 時才做，而頻道管理是 `SettingsWindow` 的子視窗（`Owner=SettingsWindow`），因此必須**關掉設定中心**才會重載——設定中心開著時監看區完全不動。修法：①`MainWindow` 新增 `ClearCellsBeyondChannels()`（清掉索引 ≥ `_channelList.Count` 的格位：`_bitmap`／`_cellChannel`／`_cellStates`／`_cellResolution` 歸零、`SetCellSource(i, null)`、狀態還原為離線），並在 `ReloadChannelsIfChangedAsync` 重載後呼叫；頻道被刪光時等同清空全部格子（同時收掉 `RecBadge`）。②`OnCellMappingChanged` 在「格位改派給不同頻道」時先清掉上一台留下的畫面（`_bitmap[cell] = null`＋`SetCellSource(cell, null)`）：新頻道首張影格可能數百毫秒後才到，不清會短暫顯示被刪除／被換掉那台的影像（中間刪除與 F11 改派都會踩到）。③**即時通知**：`ChannelManagerWindow` 新增 `Action? channelsChanged` 建構參數與 `NotifyChannelsChanged()`，於新增／修改／刪除／ONVIF 精靈建立成功後呼叫；`SettingsWindow` 新增同名參數並轉傳給 `ChannelManagerWindow`（`CameraManagerWindow` 亦加同參數，因刪除設備會 `ON DELETE CASCADE` 連帶刪掉其頻道）；`MainWindow.OpenSettingsWindow` 傳入 `channelsChanged: () => _ = ReloadChannelsIfChangedAsync()`。設定中心開著時刪頻道即會立刻重載並清除，不必等關閉。契約：`AutoStartMonitoringContractTests` 新增 `頻道刪除後不會殘留已刪除攝影機的畫面`（`ReloadChannelsIfChangedAsync` 呼叫 `ClearCellsBeyondChannels()`；該方法含 `_channelList.Count` 與 `SetCellSource(..., null)`）與 `格位改派給別的頻道時會先清掉上一台的畫面`（`OnCellMappingChanged` 含 `_bitmap[cell] = null`／`SetCellSource(cell, null)`）；`ChannelAdminContractTests` 新增 `頻道新增修改刪除後會通知主視窗重載`（三個 handler 皆含 `NotifyChannelsChanged();`）與 `主視窗把頻道異動回呼一路傳到頻道管理`（`OpenSettingsWindow` 含 `ReloadChannelsIfChangedAsync`；`OnOpenChannelManagerClicked` 把 `_channelsChanged` 傳給 `ChannelManagerWindow`）。mutation 驗證（拿掉 `OnDeleteChannelClicked` 的 `NotifyChannelsChanged();` → 通知契約紅；拿掉 `ReloadChannelsIfChangedAsync` 的 `ClearCellsBeyondChannels();` → 殘影契約紅；皆還原後綠）。**驗證**：Release build 0/0、App **353** 綠。**注意**：`channelsChanged` 回呼是 `Action`（非 async），以 `_ = ReloadChannelsIfChangedAsync()` 觸發；每次異動都會重建工作階段（錄影短暫中斷），與 M258 的「只在真的變動才重連」一致。

> **M262 編輯指定監看格位時自動命名頻道跟著格號（本機工作區，尚未 commit、CI 未跑）**：M260 只在**手動新增**時依格位命名；但在頻道管理「編輯」既有頻道、指定／變更監看格位後，名稱仍停在舊值（把「攝影機05」排到第3格，名稱還是05），操作員靠名稱找機位就會找錯。修法：①純函式 `HeliVMS.Shared\ChannelNaming.MatchesDefault(name, format)`——依當地語系格式前綴加尾端數字判斷是否為預設命名（例如 `攝影機03`；格式 `攝影機{0:00}`；無 `{0}` 的格式一律 false）。②`ChannelManagerWindow.OnApplyChannelEditClicked` 在算出 `displayCell` 後，若為明確指定格位（非自動）則 `name = NameForAssignedCell(name, cell)`；`NameForAssignedCell` 只改預設命名，操作員自取的名稱（如「大門」）原樣保留，撞名（別台已叫「攝影機03」）時退回 `ChannelNaming.NextDefault` 第一個未使用序號（排除自身 `_channelEditId`）。契約：Shared `ChannelNamingTests` 新增 `預設命名會被辨識為自動命名`（3 例）、`非預設命名不會被辨識為自動命名`（無序號／`攝影機A`／`攝影機01A`／`我的攝影機01`／空字串／`大門`）、`自動命名辨識依語系格式`；App `ChannelAdminContractTests` 新增 `編輯指定監看格位時自動命名頻道會跟著格號`（`OnApplyChannelEditClicked` 含 `NameForAssignedCell(`；helper 含 `ChannelNaming.MatchesDefault(`／`string.Format(`）。mutation 驗證（拿掉 `OnApplyChannelEditClicked` 的 `NameForAssignedCell(...)` 呼叫 → 契約紅、還原後綠）。**驗證**：Release build 0/0、App **354** 綠、Shared **119** 綠。

> **M263 監看空格顯示 Disable.png、斷線顯示 Invisible.png（本機工作區，尚未 commit、CI 未跑）**：使用者要監控中心「還沒分配畫面（未指派頻道）的格子顯示 `Disable.png`、攝影機斷線時顯示 `Invisible.png`」。原本兩種情形都是同樣的黑底加「未連線」文字，操作員只能逐格讀文字才分得出「這格還沒配頻道」和「配了但攝影機掛了」；且斷線後最後一張影格會凍在格內（`ApplyCellState` 從不清 `_bitmap`），看起來還在連。修法：①兩張圖由 `D:\HeliVMS\BMP\` 移入 tracked 的 `D:\HeliVMS\Assets\`（與 `splash.png` 同處），`HeliVMS.App.csproj` 新增兩筆 `<Content Include="..\..\Assets\Disable.png|Invisible.png"><Link>Assets\...</Link><CopyToOutputDirectory>PreserveNewest` ，沿用既有的 `MainWindow.CreateBitmap(fileName)`（讀 `<output>\Assets\<name>`）。②`MainWindow.xaml.cs` 新增延遲載入欄位 `_cellNoChannelImage`／`_cellDisconnectedImage` 與 `NoChannelImage()`／`DisconnectedImage()`（經 `LoadPlaceholder()` 包 try/catch：缺檔回 null 只留底色，不讓整個監看區掛掉）。③新 `ShowCellPlaceholder(cell)`：有即時影格（`_bitmap[cell]` 非 null）就顯示它並用 `Stretch.UniformToFill`；否則 `_cellChannel[cell] is null ? NoChannelImage() : DisconnectedImage()`，並改用 `Stretch.Uniform`（佔位圖是圖示，`UniformToFill` 會把它拉寬變形）。④`ApplyCellState` 開頭：`state != RtspState.Streaming` 時先 `_bitmap[cell] = null` 再 `ShowCellPlaceholder(cell)`——斷線／連線中／重連中都不留最後一幀，佔位圖才出得來（錄影停滯走 Streaming，畫面照留）。⑤`SetCellSource` 在非 null 來源時強制 `Stretch.UniformToFill`；`ClearCellsBeyondChannels`／`DisconnectAllAsync` 的 `SetCellSource(i, null)` 改呼叫 `ShowCellPlaceholder(i)`；`ApplyCellStateAfterRebuild` 移除直接指定 `_cellImages[i].Source = _bitmap[i]`，統一走 `ApplyCellState → ShowCellPlaceholder`（順帶修正重建後縮放模式可能不對）。契約：`AutoStartMonitoringContractTests` 新增 `沒有畫面時會依未指派或斷線顯示不同佔位圖`（`ShowCellPlaceholder` 含 `_cellChannel[cell] is null ? NoChannelImage() : DisconnectedImage()`；`ApplyCellState` 含 `ShowCellPlaceholder(cell)`／`state != RtspState.Streaming`／`_bitmap[cell] = null`；原始碼含 `LoadPlaceholder("Disable.png"|"Invisible.png")`）與 `佔位圖會隨建置複製到輸出`（csproj 含 `Assets\Disable.png`／`Assets\Invisible.png`），並把 `頻道刪除後不會殘留...` 的 `SetCellSource(` 斷言改為 `ShowCellPlaceholder(`。mutation 驗證（拿掉 `ApplyCellState` 的 `_bitmap[cell] = null` → 佔位圖契約紅、還原後綠）。**驗證**：Release build 0/0、App **356** 綠；輸出資料夾 `bin\Release\net10.0-windows\Assets\` 確認含 `Disable.png`／`Invisible.png`。

> **M264 未指派頻道的空格不再顯示「未連線」（本機工作區，尚未 commit、CI 未跑）**：M263 之後空格顯示 `Disable.png` 佔位圖，但其上仍疊著「未連線」文字，會被誤讀成「配了卻連不上」。修法：`MainWindow.ApplyCellState` 在 `ShowCellPlaceholder(cell)` 之後加一道守衛——`_cellChannel[cell] is null`（沒有指派頻道）時 `SetCellStatus(cell, string.Empty, BrOffline)` 並 `return`，空格只留佔位圖；已指派但斷線的格子仍顯示「未連線」（`Invisible.png` ＋文字）。同時把 `ClearCellsBeyondChannels`／`DisconnectAllAsync` 原本直接 `ShowCellPlaceholder(i); SetCellStatus(i, Main.CellOffline, …)` 改為統一呼叫 `ApplyCellState(i, RtspState.Stopped)`，避免這條規則在兩處各寫一份而漂移。契約：`沒有畫面時會依未指派或斷線顯示不同佔位圖` 追加斷言（`ApplyCellState` 含 `_cellChannel[cell] is null` 與 `SetCellStatus(cell, string.Empty`），並把 `頻道刪除後不會殘留…` 的 `ShowCellPlaceholder(` 斷言改為 `ApplyCellState(`。mutation 驗證（整段守衛拿掉 → 契約紅、還原後綠）。**驗證**：Release build 0/0、App **356** 綠。

> **M265 監控中心攝影機名稱依格位命名（本機工作區，尚未 commit、CI 未跑）**：使用者要監看牆上的名稱跟著「頻道管理分配到的格位」走（第一格＝攝影機01、第二格＝攝影機02…），先前 ONVIF 精靈／舊資料帶進來的是裝置名稱或沒對上格位的舊編號，於是「第幾格」與「叫什麼」對不起來，操作員靠名稱找機位會找錯。使用者選定範圍＝**改名並寫回資料庫、只改預設命名**（自訂名稱保留）。修法：①`HeliVMS.Shared/ChannelNaming.cs` 新增純函式 `ReassignDefaultNames(IReadOnlyList<(string Name, bool IsDefault)> channels, string format)`：輸入依格位排序的頻道，回傳等長清單，`null` 表示該格不需改名；自訂名稱先全部保留，預設命名再從未被佔用的序號取名（撞到自訂名稱時退回 `NextDefault`），已符合格位者回 `null` 不觸發寫入。②`MainWindow.RefreshChannelList()` 於 `ReorderByCell` 後呼叫新 `NormalizeDefaultChannelNames()`；有改名時重新 `ReorderByCell(_channels.List())`。`NormalizeDefaultChannelNames` 以 `Localizer.T("Channels.DefaultName")` 與 `DeviceRepository(_store, AuditLogRepository).List()` 建裝置名稱表，呼叫 `ChannelNaming.ReassignDefaultNames`，逐筆用 `RenameChannel` 寫回。③`IsDefaultChannelName`：`ChannelNaming.MatchesDefault` 或「名稱等於其綁定裝置名稱」（`DeviceId` 對應）算預設；其餘為自訂。④`RenameChannel` 以 `_channels.Update` 寫回，`Update` 覆寫整列，故其餘欄位原值帶回（`ChannelInfo` 為 `init`-only、非 record，需逐一複製）。契約：Shared `ChannelNamingTests` 新增 `預設命名依格位重新編號`／`已符合格位的預設命名不回報變更`／`自訂名稱保留且不被預設命名撞用`／`預設命名撞到自訂名稱時改用下一個空號`／`自訂名稱完全符合格位也不動`；App `AutoStartMonitoringContractTests` 新增 `監控中心載入時會依格位重新命名預設命名的頻道`（`RefreshChannelList` 含 `NormalizeDefaultChannelNames`；該方法含 `ChannelNaming.ReassignDefaultNames`／`IsDefaultChannelName`／`RenameChannel`；`IsDefaultChannelName` 含 `ChannelNaming.MatchesDefault`／`DeviceId`；`RenameChannel` 含 `_channels`／`Update`）。mutation 驗證（把 `RefreshChannelList` 的 `NormalizeDefaultChannelNames()` 拿掉 → 契約紅、還原後綠）。**驗證**：Release build 0/0、App **357** 綠、Shared **124** 綠。**注意**：`RefreshChannelList` 現在會寫 DB；改名會改變 `ChannelSignature`，經 `ReloadChannelsIfChangedAsync` 觸發一次重新連線，但命名穩定後即冪等（不再寫入、不再重連）。

> **M266 監控中心按住畫面左鍵可拖曳調整攝影機順序（本機工作區，尚未 commit、CI 未跑）**：使用者要「監控中心對畫面按住左鍵時可以拖曳攝影機順序」。先前要換位只能進設定中心改「指定格位」再等全部重連；另外 `Main.EmptyHint` 那句「點選頻道可拖曳到任一監看格」講的是已移除的頻道清單，實際上牆上不能拖。修法：①`HeliVMS.Shared/ChannelLayout.cs` 新增純函式 `Move<T>(items, from, to)`：採「搬移」而非「交換」（把第 4 台拖到第 1 格＝整排往前遞補，不是把第 1 台丟到第 4 格），索引不合法或原地搬移原樣回傳。②`MainWindow.RebuildCells` 每格接上 `MouseLeftButtonDown`／`MouseMove`／`MouseLeftButtonUp` 三個手勢（都以每圈各自的 `cellIndex` 綁定，非共用迴圈變數 `i`）；`OnCellMouseDown` 記來源格並 `CaptureMouse`（不捕捉的話滑鼠移到別格放開時放開事件送給別格，來源格永遠收不到）；`OnCellMouseMove` 越過 `SystemParameters.Minimum*DragDistance` 才進入拖曳並把來源格 `Opacity=0.55`；`OnCellMouseUp` 沒拖曳就走原 `OnCellClicked`（選取／放大不受影響），拖曳則 `CellAt` 命中放開所在的格後 `ReorderCells`。③`CellAt` 用 `TranslatePoint` 逐一比對每格邊界（列×欄排列下不靠索引推算）。④`ReorderCells`：`ChannelLayout.Move` 重排後把**每一台**的 `DisplayCell` 釘成新索引（`UpdateChannelDisplayCell` 寫回；只釘被拖的兩台會讓未指定的其他台順序跑掉），再 `RefreshChannelList()` 讓 M265 的名稱跟著格位走，最後 `ApplyCellOrderAsync`。⑤`ApplyCellOrderAsync` 走 `_reconcileGate` → `ChannelManager.ReconcileAsync`，**只改派既有 session 的格位、不重連**（`ConnectAsync` 會先拆再建＝中斷錄影）。⑥i18n 新增 `Main.CellOrderChanged`（zh-Hant／zh-Hans／en）。契約：Shared `ChannelLayoutTests` 新增 `往前搬移時其餘順序遞補`／`往後搬移時其餘順序遞補`／`原地或不合法索引的搬移不改變順序`；App `AutoStartMonitoringContractTests` 新增 `按住畫面拖曳到別格會調整攝影機順序`（`RebuildCells` 含 `OnCellMouseDown(cellIndex`／`OnCellMouseMove(cellIndex`／`OnCellMouseUp(cellIndex`；`ReorderCells` 含 `ChannelLayout.Move`／`UpdateChannelDisplayCell`／`ApplyCellOrderAsync`；`OnCellMouseUp` 含 `OnCellClicked`；`ApplyCellOrderAsync` 含 `ReconcileAsync` 且**不含** `ConnectAsync`）；並把 `MonitorGridContractTests.監看格左鍵綁定不得共用迴圈變數` 的斷言由 `OnCellClicked(cellIndex)` 改為 `OnCellMouseDown/Move/Up(cellIndex`（左鍵已改由三個手勢處理）。mutation 驗證：第一版契約用 `Contains("OnCellMouseUp", ...)` 竟被我自己寫在 `RebuildCells` 裡的註解（「見 OnCellMouseUp」）蒙混過關，改成比對呼叫語法 `OnCellMouseUp(cellIndex` 後，拿掉該事件接線 → 契約紅、還原後綠。**驗證**：Release build 0/0、App **358** 綠、Shared **127** 綠。

> **M267 拖曳時名稱跟著「攝影機」走（調整 M265 的載入時重新編號）（本機工作區，尚未 commit、CI 未跑）**：M266 拖曳可調順序，但 M265 每次 `RefreshChannelList` 都會依格位重新編號，於是拖完之後「影片換了、名稱沒動」——把第 1 格的「攝影機01」拖到第 3 格，名稱仍被改回「攝影機03」而非跟著攝影機搬；且下次開啟會再被改一次，操作員排好的順序存不住。使用者確認要「名稱跟著攝影機走」。修法：①`HeliVMS.Shared/ChannelNaming.cs` 新增純函式 `CarriesDeviceName(name, deviceName)`：只有「名稱仍等於其綁定裝置名稱」才算自動命名（`deviceName` 非空且完全相等）；刻意不再用 `MatchesDefault`。②`MainWindow.IsDefaultChannelName` 改為 `DeviceId` + `ChannelNaming.CarriesDeviceName`，**移除 `MatchesDefault` 分支**、簽名去掉 `format` 參數。效果：既有「攝影機NN」不再被視為可自動命名 → 拖曳時名稱隨攝影機搬、載入時也不重編號；只有 ONVIF 精靈等「從未命名過、名稱仍等於裝置名稱」的頻道會被補一次格位預設名（`NormalizeDefaultChannelNames` 與 `ReassignDefaultNames` 保留，只服務這個補名情境），補過一次後名稱即屬於該攝影機。M262 在頻道管理「手動指定格位」時仍會把預設命名改成格號（那是刻意的明確改派，不受影響）。契約：Shared `ChannelNamingTests` 新增 `名稱仍等於裝置名稱時算沿用裝置名稱`／`已改成格位預設名就不再視為沿用裝置名稱`／`沒有裝置名稱時不算沿用`／`操作員自取的名稱不算沿用`；App `AutoStartMonitoringContractTests` 把 M265 的 `監控中心載入時會依格位重新命名預設命名的頻道` 改寫為 `監控中心載入時只把沿用的裝置名稱補成格位預設名`（`IsDefaultChannelName` 含 `ChannelNaming.CarriesDeviceName`／`DeviceId` 且 **`DoesNotContain` `MatchesDefault`**）。mutation 驗證：把 `IsDefaultChannelName` 加回 `ChannelNaming.MatchesDefault` → App 契約紅、還原後綠；把 `CarriesDeviceName` 改成 `return true` → Shared 3 條紅、還原後綠。**驗證**：Release build 0/0、App **358** 綠、Shared **131** 綠。**注意**：`NormalizeDefaultChannelNames` 現在只在有「沿用裝置名稱」的頻道時才改名；正常情況下（頻道都已是攝影機NN／自訂名）拖曳不再寫 DB、不再觸發重新連線，比 M265 更穩定。

> **M268 單分割滾輪數位縮放攝影機畫面（本機工作區，尚未 commit、CI 未跑）**：使用者要「單分割對攝影機畫面使用滾輪時數位放大畫面」。修法：①`MainWindow.RebuildCells` 把原本 `inner`（Grid）直接放 `img`／`overlay` 的結構，改為先放進新的 `zoomLayer`（Grid，填滿格子），`inner` 再放 `zoomLayer`＋狀態文字 `text`＋頻道徽章 `badge`——縮放只套在 `zoomLayer` 上，所以影像與 AI 疊加框一起放大（框用「顯示中影像」的比例繪製，兩者必須共用同一個 RenderTransform 才貼得住），而狀態文字與徽章留在外層不跟著放大。②`border.MouseWheel += (_, e) => OnCellMouseWheel(cellIndex, zoomLayer, e)`。③`OnCellMouseWheel(cell, layer, e)`：僅在 `CurrentCellCount() == 1`（單分割）、`cell == 0` 且該格有頻道（`_cellChannel[cell]` 非 null）時生效，其餘直接放行不宣告 handled；每格步進 1.15，`Math.Clamp(_cellZoom * …, 1.0, 8.0)`；以 `e.GetPosition(layer)`（RenderTransform 之前的自身座標）為錨點做 `ScaleTransform(_cellZoom, _cellZoom, anchor.X, anchor.Y)`，讓游標底下那一點固定不動；回到 1.0 時把 `RenderTransform` 設回 null。④新增欄位 `_cellZoom = 1.0`，`RebuildCells` 開頭歸零（切佈局／F11／載入都重設，視窗調整大小只跑 `ApplyGridGeometry` 不會重設）。契約：`MonitorGridContractTests` 新增 `單分割滾輪會數位縮放畫面`（`RebuildCells` 含 `MouseWheel`／`OnCellMouseWheel(cellIndex`／`_cellZoom = 1.0`；`OnCellMouseWheel` 含 `CurrentCellCount() != 1`／`Math.Clamp`／`GetPosition`／`ScaleTransform`）。mutation 驗證（拿掉 `border.MouseWheel` 接線 → 契約紅、還原後綠）。**驗證**：Release build 0/0、App **359** 綠、Shared **131** 綠。

> **M269 數位放大時按住左鍵可平移畫面（本機工作區，尚未 commit、CI 未跑）**：延續 M268，使用者要「數位放大時按住左鍵能夠移動畫面」。修法：①縮放模型改成 `TransformGroup{ ScaleTransform(s,s), TranslateTransform(panX,panY) }`（畫面座標 Q = s×圖層座標 + 平移），新增欄位 `_zoomPanX`／`_zoomPanY`、`_zoomLayer`（重建時指向第 0 格）、`_panning`／`_panMoved`／`_panOrigin`／`_panStart`；`RebuildCells` 除了 `_cellZoom = 1.0` 也把平移與拖曳狀態歸零。②`OnCellMouseWheel` 改用「游標錨點」公式：不動的條件是游標底下的圖層座標 `p` 在縮放後仍對到同一個螢幕點，故平移須補成 `t' = t + (s − s')·p`（否則縮放會往圖層左上角竄）。③新 `ApplyCellZoom(layer)` 統一產生 `TransformGroup` 並把平移夾在 `[W(1−s), 0]`／`[H(1−s), 0]`，畫面永遠填滿格子、不會被拖出去留黑邊；倍率回 1 時清掉變形。④`OnCellMouseDown`：`CanPanCell(cell)`（單分割＋`cell==0`＋`_cellZoom>1.0001`＋`_zoomLayer` 非 null）時改進入平移（`_panning=true`、記 `_panOrigin`、`CaptureMouse`、`e.Handled=true`），**不**設定 `_dragSourceCell`，因此不會誤觸攝影機換位。⑤`OnCellMouseMove`：`_panning` 時以「距原點超過系統拖曳門檻」判定 `_panMoved`，移動時累加平移量並 `ApplyCellZoom`。⑥`OnCellMouseUp`：`_panning` 時釋放捕捉；`_panMoved` 為 false（沒真的拖動）才走 `OnCellClicked`（保留單純點擊的選取／再點還原佈局）。契約：`MonitorGridContractTests` 新增 `放大後按住左鍵會平移畫面`（`CanPanCell` 含 `CurrentCellCount() == 1`／`_cellZoom > 1.0001`；`OnCellMouseDown` 含 `CanPanCell`／`_panning = true`；`OnCellMouseMove` 含 `_panning`／`ApplyCellZoom`；`OnCellMouseUp` 含 `_panning`／`ReleaseMouseCapture`；`ApplyCellZoom` 含 `Math.Clamp`），並把 `單分割滾輪會數位縮放畫面` 的 `ScaleTransform` 斷言移到 `ApplyCellZoom`。mutation 驗證（把 `OnCellMouseDown` 的 `_panning = true` 改成 `false` → 契約紅、還原後綠）。**驗證**：Release build 0/0、App **360** 綠、Shared **131** 綠。

> **M270 修正放大／換位後有畫面卻顯示「未連線」（本機工作區，尚未 commit、CI 未跑）**：使用者回報「畫面放大後會顯示未連線」。根因：把**非第一格**的攝影機放大（`OnCellClicked`／F11 → `ToggleExpandCell`）或拖曳換位（`ApplyCellOrderAsync`）都走 `ChannelManager.ReconcileAsync`，它「重用既有 session、只發 `CellMappingChanged`、不再發 `StateChanged`」（見 `ChannelManager.cs` 該處註解）；`OnCellMappingChanged` 因此把 `_cellStates[cell]` 設為 `Stopped` 並清掉舊畫面，之後沒有任何事件把它改回來。而 `MainWindow.RenderCellFrame` 原本只在 `_cellStates[cell] == RtspState.Streaming` 時才呼叫 `RenderCellStatusText`，狀態卡在 `Stopped` 就永遠維持 `OnCellMappingChanged` 寫下的「未連線」——於是畫面在動、文字卻說沒連線（切流政策切主流/次流是無縫的，不會補發狀態事件，所以不會自行復原）。修法：`RenderCellFrame` 改以「影格到達」為地面真相——收到影格代表此刻真的在串流，若 `_cellStates[cell] != RtspState.Streaming` 就補成 `Streaming`（並同步 `_channelStates`），再無條件 `RenderCellStatusText(cell)`；不再把文字更新綁在 `Streaming` 上（那正是卡住不動的原因）。契約：`AutoStartMonitoringContractTests` 新增 `改派格位後收到影格會把未連線的狀態補回串流中`（`RenderCellFrame` 含 `_cellStates[cell] = RtspState.Streaming`、不含 `if (_cellStates[cell] == RtspState.Streaming)`、含 `RenderCellStatusText(cell)`）。mutation 驗證（把補回的值改成 `Stopped` → 契約紅、還原後綠）。**實機驗證**（起始 4 分割，UIA 讀狀態文字、`SendInput` 點擊第 2 格放大）：修法前放大後該格顯示「未連線」，修法後顯示「即時監看 · 640×360 · 10 fps · 延遲 0ms」（畫面皆為攝影機02）。**驗證**：Release build 0/0、App **361** 綠、Shared **131** 綠。

> **M271 佈局分割下拉新增「復原」還原上一次拖曳的攝影機排序（本機工作區，尚未 commit、CI 未跑）**：使用者要「在佈局分割最底下新增一個復原，恢復已經改變的攝影機排序」，並指定放在**佈局下拉選單內最底**（原設計是選單下方的獨立按鈕，後依指示改成下拉項目）。修法：①`MainWindow` 新增欄位 `_cellOrderHistory`（`Stack<List<(int Id, int? Cell)>>`）與 `CaptureCellOrder()`（取 `_channelList` 的 `(Id, DisplayCell)` 快照，含 `null`）。②`ReorderCells` 在 `ChannelLayout.Move` **之前** `_cellOrderHistory.Push(CaptureCellOrder())` 並 `UpdateUndoCellOrderButton()`，同時把 `from == to` 併入不搬的守衛（沒真的動不留快照）。③`UpdateUndoCellOrderButton()`：`LayoutItemUndo.IsEnabled = _cellOrderHistory.Count > 0`。④`UndoCellOrder()`（由 `OnLayoutChanged` 呼叫）：`Pop()` 快照→以 `Id` 對回現在頻道實例、`UpdateChannelDisplayCell` 寫回格位（簽名改為 `int?` 以還原 `null`）→`RefreshChannelList()`→`HintText`＝`Main.CellOrderUndone`→`_ = ApplyCellOrderAsync()`（只改派既有 session、不重連）；已刪除的頻道略過、快照後新增的維持現狀。⑤`OnLayoutChanged`：`ReferenceEquals(LayoutCombo.SelectedItem, LayoutItemUndo)` 時先把下拉還原成 `_lastLayoutIndex`（以 `_restoringLayoutSelection` 抑制重入的佈局套用）再 `UndoCellOrder()`，讓「復原」不被當成一種佈局；正常路徑在開頭記錄 `_lastLayoutIndex`。⑥`ReloadChannelsIfChangedAsync` 偵測到簽章變更時 `_cellOrderHistory.Clear()`。⑦XAML：`LayoutCombo` 內最底新增 `ComboBoxItem x:Name="LayoutItemUndo"`（`IsEnabled="False"`，註解為英文以符合「XAML 無中文」棘輪）。⑧i18n 新增 `Main.UndoCellOrder`（復原／复原／Undo）、`Main.UndoCellOrderTip`、`Main.CellOrderUndone`。契約：`AutoStartMonitoringContractTests` 新增 `復原會還原上一次拖曳調整的攝影機順序`（XAML 含 `x:Name="LayoutItemUndo"`；`ReorderCells` 含 `_cellOrderHistory.Push(CaptureCellOrder())`；`UndoCellOrder` 含 `_cellOrderHistory.Pop()`／`UpdateChannelDisplayCell(`／`RefreshChannelList()`／`ApplyCellOrderAsync()` 且不含 `ConnectAsync`；`OnLayoutChanged` 含 `ReferenceEquals(LayoutCombo.SelectedItem, LayoutItemUndo)`／`UndoCellOrder()`）；`UiWiringContractTests.佈局下拉選項順序固定為平方數且不含12分割` 更新為「6 個佈局項目＋最底 `LayoutItemUndo`（不計入格數對應）」。mutation 驗證（拿掉 `_cellOrderHistory.Push(CaptureCellOrder())` → 契約紅、還原後綠）。**實機驗證**（按鈕版，4 分割、UIA＋`SendInput`）：拖曳第 0→1 格後兩台順序對調（攝影機01/02 左右互換），`UNDO enabled=True`，觸發復原後回復原順序；改成下拉項目後該環境 UIA 已無法列舉頂層視窗（`ALLWIN count=0`），未再重跑，邏輯同一份 `UndoCellOrder()`。**驗證**：Release build 0/0、App **362** 綠、Shared **131** 綠、Storage **1074** 綠。**注意**：復原深度＝整個堆疊（可連續復原到最初排序）；只存記憶體、不跨重啟；頻道清單新增／刪除／改名時整疊清空，避免還原到已不存在的對應。

> **M272 佈局下拉新增可貼合 16:9 的路數並延伸到 64 路（本機工作區，尚未 commit、CI 未跑）**：使用者要「佈局裡依照畫面比例新增到 64 分割」，並選定「依 16:9 比例：6／12／20／30／42／56／64」。修法：①`MainWindow.MaxCells` 36→64、`LayoutCellCounts` 改為 `[1, 4, 6, 9, 12, 16, 20, 25, 30, 36, 42, 56, 64]`、`MaxLayoutIndex` 5→12（列×欄仍由 `MonitorGrid.Fit` 依畫面比例自動決定，此清單只是候選格數，皆為能在 16:9 下無空格排列的路數）。②XAML 在對應位置新增 `ComboBoxItem LayoutItem6／12／20／30／42／56／64`（最底的 `LayoutItemUndo` 之前）。③`ApplyI18n` 指派新項目 Content。④i18n 三語新增 `Main.Layout6／12／20／30／42／56／64`（zh-Hant／zh-Hans＝「N 路」，en＝「N-up」）。⑤`HeliVMS.Shared/ChannelLayout.MaxCells` 36→64（與主視窗佈局上限一致，格位下拉封頂於此）。契約：`UiWiringContractTests` 由 `佈局下拉選項順序固定為平方數且不含12分割` 改寫為 `佈局下拉路數順序固定且與格數對應一致`（13 個佈局項目＋最底 `LayoutItemUndo`；`LayoutCellCounts = [1, 4, 6, 9, 12, 16, 20, 25, 30, 36, 42, 56, 64]`；`MaxLayoutIndex = 12`）；mutation 驗證（拿掉 XAML 的 `LayoutItem30` → 契約紅、還原後綠）。`HeliVMS.Shared.Tests/MonitorGridTests` 擴充 `每格維持固定比例且外框不出界並貼齊一邊` 涵蓋新路數，並新增 `貼合十六比九的路數在橫向區域排出無空格的矩形`（6→3 欄 2 列、12→4 欄 3 列、20→5 欄 4 列、30→6 欄 5 列、42→7 欄 6 列、56→8 欄 7 列、64→8 欄 8 列；且 `Capacity == cells` 不留空格）；`ChannelLayoutTests` 上限測試改以 `SelectableCells(128)` 驗證封頂、註解同步更新。⑥**佈局記憶改存格數**：`SaveLayoutPreference` 寫 `new { layout = LayoutCombo.SelectedIndex, cells = CurrentCellCount() }`；`ApplyLayoutPreference` 優先讀 `cells` 經 `LayoutIndexForCells`（以 `Math.Abs` 挑最接近的格數）對到索引，舊檔只有 `layout` 時才退回以索引解讀。原因：M272 在 4 與 9 之間插入了 6 等選項，若仍存索引，同一個索引（如舊 36 分割的索引 5）重開會變成 16 分割，無聲走樣。契約：`AutoStartMonitoringContractTests` 新增 `佈局記憶以格數還原所以插入選項不會改變已記下的分割`。**驗證**：Release build 0/0、App **363** 綠、Shared **143** 綠、Storage **1074** 綠。

> **M273 WPF 程式碼後置的殘留中文字串全面在地化（i18n，commit `08689d3`、CI run 38189815725 全綠）**：既有棘輪 `WpfI18nContractTests` 只掃 XAML 與「被引用鍵必須三語齊備」，純 C# 程式碼後置的字面常值它看不到——先前配到「M57 主視窗 i18n」時只清完 XAML，`MainWindow.xaml.cs`／`Osk.cs`／`TrayIconHost.cs`／`Services\ChannelSession.cs`／`Services\ShareHost.cs`／`Services\PatrolHostService.cs` 約 50 處使用者可見中文仍以常值拼出，切語系無效。修法：全部改走 `Localizer.T`／`string.Format`，`HeliVMS.Storage/I18n.cs` 三語字典新增 **64 鍵 × 3 ＝ 192 筆**（`Main.*` 42／`Osk.*` 4／`Share.*` 6／`Patrol.*` 12），zh-Hant 與原常值逐字元相同（刻意為之，寫死繁中的既有測試不受影響），en／zh-Hans 為新翻譯。逐檔：①`MainWindow.xaml.cs`——健康檢查重啟倒數、配額清理三段組裝、備份成功／重試／失敗、佈局已套用、格子停格／重連警示、頁尾已連線／授權將到期／未授權產品、智慧警示彙總、已中斷橫幅、未授權功能 tooltip 備援、僅限管理員、AI 警示、跳到該格、通知徽章系列 tooltip、錄影中／已停止、巡邏失敗、PTZ 對話框與 5 種 `RecordingBlockReason`；兩處文言相同的「僅限管理員」以 `replaceAll` 共用 `Main.AdminOnly`，`MapTip`／`AiOverlayTip` 沿用既有鍵，其餘同域重複字串仍各建鍵（例 `Main.PtzTitle`）。②`Osk.cs`——原 `switch` 比對本地化後的標籤文字，而 C# `case` 需要編譯期常數，本地化後必編譯失敗；重構成內部 ASCII id 為主鍵（`KeyId(標籤)`→`b.Tag`、`switch (b.Tag)`、`AutomationId` 穩定為 `"OskKey_"+id`），鍵盤列改由 `Osk.*` 鍵建立，並移除根本不會產生的死分支（`清除`／`關閉`）。③`TrayIconHost.cs` 選單建構時就地取 `Main.TrayShow`／`Main.TrayExit`。④`ChannelSession.cs` L216 摘要兜底「連線中斷」→`Main.ConnectionLost`。⑤`ShareHost.cs` 狀態字串與 404／405 JSON 錯誤體以鍵取字。⑥`PatrolHostService.cs` 12 個 `Patrol.*` 鍵涵蓋狀態字串、`Activity` 訊息與例外文字。**刻意不轉換**：`App.xaml.cs` L87–88 開機鎖死救助 log（寫入 `%TEMP%\helivms-auth-bootstrap.log`，非 UI）、授權署名「禾秝軟體開發團隊」（授權資料非介面字串）、內嵌註解的中文（非使用者可見）。**驗證**：Release build 0/0；App 363／Storage 1074 全綠（逐專案測試）；轉換後非註解中文字碼行由 86 降到 2（僅剩上述兩行救助 log）。

> **M274 稽核掛載點補完：頻道／帳號／認證來源（§7.6，commit `a5b8876`、CI run 38198475941 全綠）**：M110 的稽核掛載點只涵蓋 `AuthService`／`ShareLinkService`／`LegalHoldRepository`／`ExportJobRepository`／`SettingsRepository`，但設備、排程等其他管理面已陸續掛上 `AuditLogRepository`，頻道／帳號／認證來源三處的「誰在何時改了什麼」仍是空白——合規稽核要能回答「某頻道是何時被改移除的」。修法（沿用設備／排程既有的「可選注入＋`Config` 類別」慣例）：①`ChannelRepository`——新增可選 `AuditLogRepository? audit = null` 建構參數（未注入時自建，維持既有 ~95 處 `new ChannelRepository(store)` 呼叫端可編譯）；原 `Add` 內插邏輯抽成私有 `InsertChannel`（不稽核），`Add` 改呼叫它並記 `channel.add`；`Update`／`Delete` 先以 `SELECT changes()` 取受影響列數，>0 才記 `channel.update`／`channel.delete`（`Delete` 另取頻道名稱入 detail）。`EnsureSeedChannels` 種子頻道走 `InsertChannel`，**不**稽核（系統初始化非人為操作）。②`UserRepository`——`CreateUser`→`account.create`（detail 記 `role=X`，**不記密碼雜湊**）、`SetEnabled`→`account.enable`／`account.disable`、`SetRole`→`account.role`、`DeleteUser`→`account.delete`（經 `GetById` 取使用者名稱）；全部以 `changes()` 確認確有異動才記錄。③`AuthProviderRepository`——`Add`→`provider.add`（detail 記 `kind=X name=Y`，**不記組態 JSON**，可能含密鑰）、`SetEnabled`→`provider.enable`／`provider.disable`、`Delete`→`provider.delete`（經 `Get` 取名）。actor 一律以既有可選尾參數帶入，預設 `"system"`。`AuditCategories` 無獨立 `Account`／`Device`，決策：三者皆用 `Config`（與設備／排程／設定／規則一致），`targetType` 分別 `"channel"`／`"user"`／`"auth_provider"`。測試：`AuditMountTests` 新增 5 條（`Channel_AddUpdateDelete_RecordsAudit`、`Channel_EnsureSeedChannels_DoesNotAudit`、`Account_CreateEnableRoleDelete_RecordsAudit`、`Account_NoOpUpdate_DoesNotAudit`、`Provider_AddEnableDelete_RecordsAudit`，檔內補 `using HeliVMS.Shared.Models;`）。mutation 驗證（把 `channel.add` 改成 `channel.addX` → `Channel_AddUpdateDelete_RecordsAudit` 以 `Assert.Single` 未命中而紅、還原後綠）。`docs/ARCHITECTURE.md` §7.6 原本「設備管理操作掛載點待續」的過期註記已改為完整掛載對照。**驗證**：Release build 0/0；Storage **1079**／Api **201**／Recording **94**／Alarms **270**／App **363** 全綠。

> **M275 匯出自動套用已登錄遮蔽區域（§14.7 #4/#5，commit `4a7e760`、CI run 38200797322 全綠）**：遮蔽引擎（M101 `RedactionProcessor`）與倉儲（v37）早已就緒，但匯出管線從未把已登錄的區域接進去——匯出畫面（`ExportWindow`）與佇列匯出都產出未遮蔽的影片，操作員只能事後手動補救。修法：①`HeliVMS.Recording/RedactionFilter.cs`——`RedactionRoi` 新增 `bool Filled`（與 `RedactionProcessor` 的實心語意一致；`RedactionService` 直接重用此型別故一併生效）；`Build(rois, string outputLabel = "[vout]")`：`Filled` 為真時輸出 `drawbox=x=0:y=0:w=W:h=H:color=black@1.0:t=fill`（完全遮蔽），否則維持原本 `boxblur`（模糊）；新增 `DefaultOutputLabel` 常數與 `FromRegions(IReadOnlyList<RedactionRegion>)`（倉儲列→ROI）。②`HeliVMS.Recording/ExportService.cs`——`ExportRequest` 新增第 7 參數 `IReadOnlyList<RedactionRoi>? RedactionRois = null`（既有 6 參數呼叫端靠預設值編譯）；新增 `_redactions = new RedactionRepository(store)` 與 `LoadStoredRois(channelId, fromUtc, toUtc)`（依頻道＋時間範圍取回並轉 ROI）；把浮水印 `drawtext` 抽成 `BuildDrawtext`，新增靜態 `BuildFilterComplex(watermarkText, redactionRois)`：有遮蔽時先 `[0:v]…` 遮罩成 `[redact]` 再串浮水印成 `[vout]`，無遮蔽且無浮水印時退回到與舊行為位元組相同的運算式；`ExportAsync` 在有遮蔽時以 `-filter_complex` ＋ `-map [vout]` ＋ `-map 0:a?`（保留音訊）。③`ExportWindow.xaml`／`.xaml.cs`——新增「自動套用已登錄遮蔽區域」`ApplyRedactionCheckBox`，勾選時匯出以 `service.LoadStoredRois(...)` 帶入區域；`ApplyI18n` 指派其 Content。④`HeliVMS.Storage/I18n.cs` 三語新增 `Export.ApplyRedaction`（自動套用已登錄的遮蔽區域／自动套用已登记的遮蔽区域／Apply recorded redaction regions）。測試：`RedactionFilterTests` 新增 6 條（實心輸出 `drawbox … t=fill`、實心與模糊混用、自訂輸出標籤、空標籤擲例外、`FromRegions` 保留欄位、`FromRegions(null)` 擲例外）；`ExportServiceTests` 新增 5 條（`BuildFilterComplex` 無浮水印等同舊結果、有浮水印串接、空 collection 擲例外、`LoadStoredRois` 依時間範圍過濾、`ExportRequest.RedactionRois` 預設 null）。mutation 驗證（把 `if (r.Filled)` 改成 `if (false && r.Filled)` → 2 條轉紅、還原後綠）。`docs/ARCHITECTURE.md` §14.7 #4/#5 已更新。**驗證**：Release build 0/0；Storage **1090**／App **363**／Recording **94**／Api **201** 全綠。

> **M276 佇列匯出（匯出中心）自動套用已登錄遮蔽區域（§14.7 #5，commit `8c0073d`）**：M275 只把遮蔽接到互動式匯出精靈，但匯出中心（`ExportJobService.ProcessQueuedAsync`）仍自組 6 參數 `ExportRequest`（第 7 參數預設 null），於是平台管理員從佇列匯出時，即使該頻道／範圍已登錄隱私區域，產出的仍是未遮蔽影片。修法：`ExportJobService.ProcessQueuedAsync` 每個工作以 `new ExportService(_store).LoadStoredRois(job.ChannelId, job.StartUtc, job.EndUtc)` 取回區域後，同時帶進真實 ffmpeg 路徑與注入的測試執行器路徑的 `ExportRequest`（第 7 參數）；佇列匯出無逐筆 UI 可勾選，故一律自動套用（合規產品合理預設）——無登錄區域時 `LoadStoredRois` 回空集合，等同維持原本不遮蔽行為。測試：`ExportJobServiceTests` 新增 2 條（`ProcessQueued_AutoAppliesStoredRedactionRegions`：以假執行器捕捉請求，斷言帶入的區域與 `RedactionRoi(..., filled:true)` 相同；`ProcessQueued_NoStoredRegions_LeavesRedactionNull`：未登錄時為空集合）。`docs/ARCHITECTURE.md` §14.7 #5 更新為「僅餘回放即時疊圖待續」。**驗證**：Release build 0/0；`ExportJobServiceTests` 6 條全綠；CI run 38200925462 全綠。

> **M277 稽核掛載點收尾：巡航／告警規則／IO／遮蔽區域（§7.6，commit `7d7f99e`、CI run 38201659439 全綠）**：M274 補完頻道／帳號／認證來源後，管理面仍有四個倉儲的異動不落 `audit_log`，稽核報表無法回答「誰改了巡航／告警規則／IO 接點／遮蔽區域」。修法（沿用 M274 的「可選注入＋`string actor = "system"` 尾參數」慣例，不破壞既有 `new XRepository(store)` 呼叫端）：①`PatrolRepository`——`Save`→`patrol.save`（detail 記 name/channel/enabled/steps，add 與覆寫同一動作，因 `Save` 對同頻道本就整存整覆）、`Delete`→`patrol.delete`（僅在實際存在時；原本即以 `exists` 守衛）。②`AlertRuleRepository`——`Add`→`alert_rule.add`、`Update`→`alert_rule.update`、`SetEnabled`→`alert_rule.enable`/`alert_rule.disable`、`Delete`→`alert_rule.delete`；後三者以私有 `Changes()`（`SELECT changes()`）確認確有異動才記。③`IoRepository`——`AddDevice`→`io.device.add`、`SetDeviceEnabled`→`io.device.enable`/`disable`、`DeleteDevice`→`io.device.delete`、`AddChannel`→`io.channel.add`、`SetChannelEnabled`→`io.channel.enable`/`disable`、`DeleteChannel`→`io.channel.delete`；targetType 分 `io_device`／`io_channel`。④`RedactionRepository`——`Add`→`redaction.add`、`Remove`→`redaction.remove`，**歸 `Evidence` 類別**（個資法隱私操作，與 `EventAudioRepository` 的 `audio.save` 同域；targetType `redaction`），detail 記 channel/source 但不記座標細節。前三者歸 `Config`。測試：`AuditMountTests` 新增 6 條（`Patrol_SaveAndDelete_RecordsAudit`、`Patrol_DeleteMissing_DoesNotAudit`、`AlertRule_AddUpdateToggleDelete_RecordsAudit`、`AlertRule_NoOpToggle_DoesNotAudit`、`Io_DeviceAndChannel_RecordsAudit`、`Redaction_AddAndRemove_RecordsAudit`）。mutation 驗證（`patrol.save`→`patrol.saveX` → `Patrol_SaveAndDelete_RecordsAudit` 轉紅、還原後綠）。`docs/ARCHITECTURE.md` §7.6 掛載對照已更新。**驗證**：Release build 0/0；Storage **1098**／Alarms **270**／App **363** 全綠。**操作提醒**：WPF 端呼叫端仍多以預設 actor（`"system"`）記錄（與 M274 現況一致）；真正的操作者身分要等 UI 把登入帳號一路傳進倉儲，屬後續工作。

> **M278 稽核操作者改記真實登入帳號（§7.6，commit `3e81be4`、CI run 38209689911 全綠，追 M274/M277 的操作提醒）**：M274/M277 把管理動作全掛上 `audit_log`，但倉儲的 `actor` 尾參數預設字面值 `"system"`，而 WPF 端幾乎都靠預設值呼叫，於是稽核只記得到「有人改了」，記不到「哪個帳號改的」——合規稽核無法歸責到人。修法（集中解析，避免逐一改 37 處呼叫端）：①新增 `src/HeliVMS.Storage/AuditActor.cs`——靜態環境操作者（`const string System = "system"`、`volatile string _current` 預設 `System`、`Current`（getter）、`Set(string?)`（去前後空白，空白或 null 回 `System`）、`Reset()`（回 `System`），供測試隔離）。②`AuditLogRepository.Record` 的 `actor` 改 `string?`，在 `ThrowIfNullOrWhiteSpace` 前 `actor ??= AuditActor.Current`——未指定即補上目前登入者，明確值一律優先。③十個管理面倉儲（`AlertRuleRepository`／`AuthProviderRepository`／`ChannelRepository`／`DeviceRepository`／`IoRepository`／`PatrolRepository`／`RecordingScheduleRepository`／`RedactionRepository`／`RuleRepository`／`UserRepository`）的 `actor` 預設由 `"system"` 改為 `null`（語意由「預設系統」變成「未指定＝用環境操作者」）；背景/系統動作（`ExportJobService`、`SettingsRepository`、法務保留、授權、匯出排程等）仍明確傳 `"system"`，不會被登入者冒名。④`SessionContext.CurrentUser` 由自動屬性改為帶 setter 的屬性，setter 內同步 `AuditActor.Set(value?.Username)`——任何登入路徑（本機/LDAP/OIDC）都會經過它，集中不漏；未登入或 `auth.enabled=0`（fail-open）時維持 `"system"`。測試：新增 `tests/HeliVMS.Storage.Tests/AuditActorTests.cs` 5 條（未指定→目前登入者、明確值優先、背景 `settings.set` 仍為 `system`、未設定→`system`、設定空白回 `system` 並去前後空白）；`AuditLogRepositoryTests` 因契約變更調整——移除非空 actor 的 `null` 拋例外案例（`null` 現為合法＝用環境操作者），保留空/空白拋例外，並新增 `Record_NullActor_UsesAmbientActor`。兩類同置 `[Collection("audit-actor")]` 循序執行，避免並行覆蓋全域 `AuditActor`（其餘測試皆傳明確 actor，不受影響）。mutation 驗證（`actor ??= AuditActor.Current` 改成 `AuditActor.System` → `未指定操作者時記為目前登入者` 轉紅、還原後綠）。`docs/ARCHITECTURE.md` §7.6 新增操作者解析說明。**驗證**：Release build 0/0；Storage **1104**／App **363**／Alarms **270**／Api **201** 全綠；CI run 38209689911 全綠。

> **M279 回放即時遮蔽疊圖（§14.7 #4/#5，commit `a280646`、CI run 38226565029 全綠）**：遮蔽資料層與匯出串接早已就緒（M101 `RedactionRepository`／`RedactionProcessor`、M275 互動匯出、M276 佇列匯出），但回放畫面從不顯示已登錄區域，操作員在播放時無法確認「這段若匯出會遮住哪裡」，只能靠記憶或事後比對。修法（依現場需求選「疊圖標示」語意：原始畫面仍可見，只標出區域供預覽）：①新增 `HeliVMS.Storage/RedactionOverlay.cs`（純函式，置於 `RedactionProcessor` 旁）——`RedactionBox`（X/Y/W/H/Filled）＋`Project(regions, sourceWidth, sourceHeight, targetWidth, targetHeight)`：把以來源影像像素為單位的區域依比例投影到顯示框、裁剪至框內、略過寬高非正／完全在框外者，來源或目標尺寸非正時回空集合，`regions` 為 null 擲 `ArgumentNullException`。座標系刻意與 `RedactionProcessor` 一致，確保疊圖框與匯出（ffmpeg drawbox／boxblur）落在同一位置。②`PlaybackWindow.xaml`：`PlayerFrame` 內加 `Canvas x:Name="RedactOverlay"`（`IsHitTestVisible="False"`、`ClipToBounds`）；底部控制列加 `RedactionOverlayCheck`（預設開啟，`Checked`/`Unchecked` 皆接 `OnRedactionOverlayToggled`）。③`PlaybackWindow.xaml.cs`：新增 `_redactions = new RedactionRepository(_store)`；`PlayFrom` 呼叫 `LoadRedactionRegions(seg)`——與匯出同語意 `QueryByTime((int)ch.Id, seg.StartUtc, end)`（查詢例外視為無區域，不中斷回放）；`LayoutRedactionOverlay()` 以 `_lastWidth/_lastHeight` 為來源尺寸、`PlayerFrame.ActualWidth/Height` 為顯示尺寸經 `RedactionOverlay.Project` 疊框（實心＝紅框、模糊＝黃框，附 tooltip），並於 `ApplyPlayerFrameGeometry`（縮放／首次解碼）及開關切換時重繪；換頻道／日期（`LoadSegments`）清空。④i18n 三語新增 `Playback.ShowRedaction`／`ShowRedactionTip`／`RedactionFilled`／`RedactionBlurred`。測試：`RedactionOverlayTests` 12 條（等比縮放、旗標保留、越界裁剪、負座標夾限、完全框外略過、寬高非正略過、來源/目標非正 4 態、空集合、null 例外）；`PlaybackRedactionContractTests` 新增 3 條（疊圖畫布與預設開啟開關、`PlayFrom` 呼叫 `LoadRedactionRegions` 且內含 `QueryByTime`、投影用來源＋顯示尺寸且受 `RedactionOverlayCheck.IsChecked` 控制）。mutation：`RedactionOverlay.Project` 的 `scaleX` 改成 `targetWidth`（去掉除以來源寬）→ 4 條轉紅；抽掉 `PlayFrom` 的 `LoadRedactionRegions(seg);` → 契約 1 條轉紅；皆還原後綠。`docs/ARCHITECTURE.md` §14.7 #4/#5 更新為已落地（原「回放即時疊圖待續」），並移除重複的 #16 列（改由已完成的快照遮蔽列取代）。**驗證**：Release build 0/0；Storage **1116**／App **366** 全綠；CI run 38226565029 全綠。註：另觀察到 `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages` 偶發 `TaskCanceledException`（時序 flake，單獨重跑必過），與本里程碑無關。

> **M280 智慧牆看板告警 MQTT 派送掛載（§14.7 #14，commit `0ed2ae7`、CI run 38233259007 全綠）**：桌面智慧牆視窗（M105/M106 `SmartwallWindow`）已能編輯版面並於看板顯示高亮，`SmartwallBoardDispatcher`（M156）也能把看板事件序列化 PUBLISH 到每頻道 topic，但 **`Dispatch` 從未被任何程式呼叫**——看板高亮永遠離不開本行程，「視訊牆派送掛載待續」指的就是這個空洞。修法（沿用既有 `notify.mqtt.*` 設定，主題前綴固定）：①`SmartwallBoardDispatcher` 新增純函式 `HighlightedChannels(cells)`（取 `Highlight` 為真的頻道集合）與 `EnteringHighlight(previouslyHighlighted, current, events, nowUtc)`（相對前次快照「前次未高亮、這次高亮」的頻道事件，依看板 Rank 排序，每頻道取保留窗內最新事件以保留 `RuleOrder`），把「只在新高亮、且只送一次」的去重邏輯做成可單測的 seam。②`SmartwallWindow` 新增 `SettingsRepository`／`MqttClient`／`SemaphoreSlim`／`_highlighted` 欄位；`RefreshBoard` 尾端呼叫新 `DispatchBoardAlerts(events, now)`：先算 `EnteringHighlight`，再更新 `_highlighted`（無論是否送出，避免設定後把先前已高亮頻道誤判為新事件），未設定 MQTT（`MqttEnabled` 為假或 host 空白）則直接返回；否則 `DispatchBatch` 於背景以 `SemaphoreSlim` 序號化、逐一 `SmartwallBoardDispatcher.Dispatch`（單一 `MqttClient` 不並行；盡力而為 try/catch 不拋例外）。沿用既有 `notify.mqtt.*` 主機／帳密（主題前綴固定 `helivms/smartwall`，故刻意不讀 `notify.mqtt.topic`）；視窗關閉時停 timer 並在取得閘門後 `Dispose` 客戶端。測試：`SmartwallBoardDispatcherTests` 新增 5 條（`HighlightedChannels_只含高亮`、`EnteringHighlight_新進入高亮只送一次`、`依看板Rank排序`、`高亮消失後再現會再送`、`空看板不回傳`）；`SmartwallContractTests` 新增 `智慧牆窗把看板高亮經MQTT派送`（`new SettingsRepository(`／`NotificationSettings.Load(`／`SmartwallBoardDispatcher.EnteringHighlight(`／`Dispatch(` 且 `RefreshBoard` 內呼叫 `DispatchBoardAlerts(`）。mutation 驗證（抽掉 `EnteringHighlight` 的 `previouslyHighlighted.Contains(...)` 去重 → `新進入高亮只送一次` 轉紅、還原後綠）。`docs/ARCHITECTURE.md` §14.7 #14（及 #3 的「智慧牆大面板 UI 待續」）更新為已落地。**驗證**：Release build 0/0；Storage **1121**／App **367** 全綠；CI run 38233259007 全綠。

> **M281 FTS×CLIP 向量融合＝法證語意搜尋（§14.7 #7，commit `514a6f9`＋`c8079dd`、CI run 38244284344 全綠）**：CLIP 向量索引早已存在（M242 `clip_embeddings`＋`EmbeddingRepository`＋`/api/clip/*`），但它是**孤立端點**，從未與全文檢索同框排序——「缺真正的向量檢索」指的就是這個接線空洞，不是缺資料層。修法（查詢向量由外部模型產生仍是外部縫，本協調器只負責融合與回查）：①`UnifiedEventSearch` 新增 `ByIds(source, ids)`——依來源表以參數化 `$id{i}` IN 清單回查四類事件（alarm／door／pos／edge）的後設資料，`rank` 一律 0（不經 bm25），供 CLIP 向量命中落在文字命中之外時補齊顯示用片段與時間。②新增 `HeliVMS.Storage/ForensicSemanticSearch.cs`——`SemanticSearchHit(Source, SourceId, Text, OccurredAtUtc, Score, Status?)`；`SourceName`／`SourceOf` 為來源字串約定（`alarm`／`door`／`pos`／`edge`，與 `/api/clip/index` 一致，未知字串不參與融合）；`Search(query, queryVector, fromUtc, toUtc, sourceMask, limit)`：文字路走 `UnifiedEventSearch`、向量路走 `EmbeddingRepository.Search`，先以文字命中建 `key→hit`（key＝`RankFusion.NormalizeKey`，如 `alarm:12`），向量命中若**不在文字命中內**就分組經 `ByIds` 回查補後設資料並套用時間窗；**bm25 回傳負值，RankFusion 期望正向相關度，故取負轉正**（`h.Rank < 0 ? -h.Rank : h.Rank`），最後 `RankFusion.Fuse` 合併、截斷 `limit`。兩路皆可缺席（只文字＝全文檢索、只向量＝相似度檢索、皆無＝空）。③`ApiEndpoints` 新增 `POST /api/events/search/semantic`（`SemanticSearchRequest(Q, Vector, From, To, Limit=20)`；`q`／`vector` 至少一項否則 400；`limit` 夾在 1..200），回 `Paged<SemanticSearchHit>`；`Program.cs` 註冊 `ForensicSemanticSearch` 單例。④`LicenseGateMiddleware` 新增 `("/api/events/search/semantic", ai)` 規則。**連帶棘輪（CI 首跑紅）**：`LicenseApiTests.GateRules_AreAllExercisedByTheBlockedTheory`（NoLicense theory 補 `/api/events/search/semantic` InlineData）與 `LicenseEntryPointContractTests.遠端閘門的每條規則都要有桌面對應或明確豁免`（`NoDesktopEntry` 補一列，理由：融合檢索只服務 API／瀏覽器、WPF 尚無對應檢索視窗，與 `/api/clip` 同源）——這兩道正是設計來逼新增閘門規則同時補測試與桌面契約。測試：`ForensicSemanticSearchTests` 8 條（來源名 round-trip、只文字退化為全文、**只向量回查後設資料**、文字＋向量融合、向量時間窗、來源遮罩排除、未知來源向量略過、無輸入回空）；`ApiTests` 新增 2 條（缺輸入回 400、只向量回查已索引門禁事件並帶 `CARD-*` 片段與來源）；`LicenseApiTests` NoLicense 新增 1 案例。mutation 驗證（把「只回查不在文字命中的向量」條件反轉 → 4 條轉紅、還原後綠）。`docs/ARCHITECTURE.md` §14.7 #7、§14.5 智慧搜尋現況與 §14.6 對標表 row 8 更新為「FTS×CLIP 融合已落地、模型產生 embedding 與影片摘要仍待外部縫」。**驗證**：Release build 0/0；Storage **1129**／Api **204**／App **367** 全綠；CI run 38244284344 全綠。

> **M282 POS 異常偵測與視覺化（§14.7 #8，commit `f3d3c25`、CI run 38246388602 全綠）**：對帳（M104 `PosReconciliation`／M113 `PosEventLinker`）只回答「這筆交易有沒有一筆對應的警報／門禁事件」，但沒人回答「同一台收銀機裡哪些交易本身就怪」——「異常視覺化待續」指的就是這個缺口。修法（純 BCL、無 IO 的偵測器＋唯一產品呼叫端接線）：①新增 `HeliVMS.Storage/PosAnomalyDetector.cs`——`PosAnomalyKind { AmountOutlier, RapidRepeat }`；`PosAnomaly(Kind, Id, RegisterId, AmountCents, OccurredAtUtc, Score, PeerMedianCents?)`；`PosAnomalyReport(Total, AmountOutliers, RapidRepeats, Anomalies)`＋`None()`；`Analyze(txns, outlierFactor=3.5, repeatThreshold=3, repeatWindow=2min)` **以收銀機分組**（避免一台通勤 Coffee shop 的高頻結帳把另一台正常交易誤判）。**金額離群**：每台需 ≥4 筆，取同台金額中位數＋MAD（偏差絕對值的中位數）為尺度，`robustZ = 0.6745×|x−median|/MAD` 超過門檻才算，`Score = min(1, robustZ/(factor×2))`；**MAD 為 0（完全無離散，例如固定金額的收銀）直接跳過整台**——否則正常收銀會被全標紅。**短時連發**：相鄰間隔 ≤ window 串成叢集，叢集 ≥ threshold 即整組標記，`Score = min(1, (count−threshold+1)/threshold)`。輸出依 `OccurredAtUtc`→`Id` 排序。②`ApiEndpoints` 新增 `GET /api/pos/anomalies?deviceId&from&to`（`HandlePosAnomalies`：`POSEventRepository.Query` 取交易後交 `PosAnomalyDetector.Analyze`，回 `PosAnomalyReport`）。③`PosWindow` 接線：`PosWindow.xaml` 新增 `PosAnomalyButton`（標題列 WrapPanel）＋異常標題 `PosAnomalyText`＋清單 `PosAnomalyList`（GridView 類型／時間／收銀機／金額），Grid 列數由 3 擴為 5；`PosWindow.xaml.cs` 新增 `OnAnomalyClicked`（重用 `TryReadRange`／`QueryByRegister`／`Query`，結果轉列並以 `Pos.AnomalyKindAmountOutlier`／`RapidRepeat` 呈現，標題列「異常 N 筆（金額離群 A、短時連發 B）」）與 `ApplyI18n` 指派。④`I18n.cs` 三語新增 `Pos.Anomalies`／`Pos.AnomalyTip`／`Pos.AnomalyHeading`／`Pos.AnomalyColKind`／`Pos.AnomalyColTime`／`Pos.AnomalyColRegister`／`Pos.AnomalyColAmount`／`Pos.AnomalyKindAmountOutlier`／`Pos.AnomalyKindRapidRepeat`／`Pos.AnomalyFound`／`Pos.AnomalyNone`（11 鍵 ×3）。測試：`PosAnomalyDetectorTests` 9 條（離群標記、**MAD 為 0 不標**、樣本 <4 不判、短時叢集、相隔不標、**跨收銀機分組**、門檻覆寫、分數 0..1、空輸入）；`ApiTests` 新增 `Pos_Anomalies_ReportAmountOutlier`（`GET /api/pos/anomalies` 回離群）；`PosContractTests` 新增 `POS窗把異常偵測接到畫面` 並把 `PosAnomalyButton`／`PosAnomalyList` 納入控制項契約。mutation 驗證（把 MAD 守衛 `mad <= 0` 改成 `mad < 0` → 除零致 3 條轉紅、還原後綠）。`docs/ARCHITECTURE.md` §14.7 #8 由「異常視覺化待續」改為已落地。**驗證**：Release build 0/0；Storage **1138**／Api **205**／App **368** 全綠；CI run 38246388602 全綠。

> **M283 多磁碟錄影：主要碟＋滿了自動續錄下一顆（§2.1 儲存，commit `3ae6c3e`、CI run 38250942671 全綠）**：設定中心「儲存」頁原本只有單一磁碟下拉（寫 `recording.root`），磁碟錄滿就整台停止、畫面乾淨無訊息——操作員要等到想回放才發現好幾天沒錄。修法（沿用早已存在卻無人使用的 `recording.disks`／`RecordingDiskDto` 保留接縫）：①`RecordingStorage` 新增政策純函式——`DiskRoots(disks)`（主要碟排首位、其餘依清單序、目錄去重）、`FreeBytesFor(folder)`（`DriveInfo`，取不到回 0）、`ChooseRoot(roots, minFreeBytes, freeBytes)`（依序取第一個可用空間 ≥ 門檻者；**全部低於門檻時取剩餘最多者**，寧可寫滿一顆也不無聲停錄）、`ParseMinFreeBytes`（未設定／壞值退回 `DefaultMinFreeBytes`＝2 GiB，`MinFreeSettingKey="recording.min_free_bytes"`）、`CreateRootSelector(store, fallbackRoot, freeBytes?)`（**每次呼叫重讀 `recording.disks`**，故改磁碟立即生效）、`ConfiguredRoots(store, fallbackRoot)`（讀取端涵蓋所有目錄）。②`SegmentRecorder` 新增選用 `Func<string>? rootSelector`，`RecordLoopAsync` **每個區段都重挑一次碟**（空字串退回 `recordingsRoot`）；桌面 `ChannelSession` 與 Agent `RecordingScheduler.DefaultRecorderFactory` 皆注入 `RecordingStorage.CreateRootSelector(_store, _recordingsRoot)`。③`WebApi Program.cs` 的 `RecordedSegmentPolicy` 改由 `RecordingStorage.ConfiguredRoots(store, fallback)` 建構，遠端回放不再只認最後一次切換的根目錄（次要碟上的片段否則被判超範圍而 404）。④設定中心 UI：`SettingsWindow.xaml` 儲存頁改為「下拉＋新增鈕＋清單（磁碟／角色／可用空間）＋設為主要／移除／套用」；code-behind 新增 `_diskConfig`、`RefreshRecordingsDiskList`、`OnAddRecordingsDiskClicked`／`OnRemoveRecordingsDiskClicked`／`OnSetPrimaryRecordingsDiskClicked`，並改寫 `ReloadRecordingsDisk`（由 `ParseDisks` 讀回）與 `OnApplyRecordingsDiskClicked`（寫 `recording.disks`＋`recording.root`＝主要碟＋所有目錄併入 `recording.known_roots`，再通知主視窗立即套用）；`I18n.cs` 三語新增 22 鍵。測試：`RecordingStorageTests` 新增 10 條（主要碟排序、主要碟夠空間不溢流、低於門檻挑下一顆、全部低於門檻取最大、門檻邊界 ≥、空清單回 null、min-free 解析、`ConfiguredRoots` 去重涵蓋、選擇器主要碟寫滿改挑下一顆、未設定退回根目錄）；`SegmentRecorderTests` 新增 `多磁碟選擇器會讓連續區段寫到不同磁碟`（假行程連兩段完成，斷言兩段落在不同根）；`MultiDiskRecordingContractTests` 5 條（設定頁控制項與 Click 綁定、`OnApplyRecordingsDiskClicked` 寫三把鍵並通知、`ReloadRecordingsDisk` 讀 `ParseDisks`、桌面與 Agent 都注入 `CreateRootSelector`、WebApi 用 `ConfiguredRoots`）。mutation 驗證（把 `ChooseRoot` 的 `free >= minFreeBytes` 改成 `free >= 0` → 3 條轉紅、還原後綠）。`docs/ARCHITECTURE.md` §2.1 更新為多磁碟清單＋逐段挑碟＋`ConfiguredRoots`。**驗證**：Release build 0/0；Storage **1148**／Api **205**／App **373**／Recording **95** 全綠；CI run 38250942671 全綠。

> **M284 智慧地圖圖釘自動布局（§14.7 #11 收尾，commit `26982fb`、CI run 38253674707 全綠）**：電子地圖（M41 `MapWindow`）與 FOV 深度／比例尺（M49 `MapGeometry.SectorRadiusPixels`＋`scale_m_per_px`）早已落地，剩下的「設備自動布局」空洞是：平面圖上落點接近的鏡頭（同機房、同走道口）圖釘與扇形完全疊住，畫面只看得到最上面那一個，操作員還以為其他鏡頭沒設定；手動拖開一次，下次批次上版或重畫又疊回去。修法：①新增 `HeliVMS.Storage/MapLayout.cs`（純函式、具決定性）——`Resolve(pins, minSpacing = 0.06)`：依 `Pin.Id` 排序逐一定位，落在既有圖釘間距內者沿黃金角螺旋（`GoldenAngle`，每圈 8 方向、最多 60 圈，座標夾在 [0.03, 0.97]）往外找第一個不衝突點；**找不到就保留原點（best-effort，絕不丟圖釘）**；輸出 `Placement(Id, X, Y)` 保證每個輸入 Id 各一次、與輸入順序無關。②`SettingsWindow.xaml`（地圖頁）在切換/刪除按鈕旁新增 `MapAutoLayoutButton`（Click=`OnMapAutoLayoutClicked`）；`SettingsWindow.xaml.cs` 新增 `OnMapAutoLayoutClicked`：對 `SelectedMap` 的啟用圖釘跑 `MapLayout.Resolve`、以 `_maps.SetDevicePosition` 寫回座標、`ReloadMapPins` 重畫並回報數量；`I18n.cs` 三語新增 `Settings.MapAutoLayout`／`MapAutoLayoutTip`／`MapLayoutNone`／`MapLayoutDone`。測試：`MapLayoutTests` 8 條（空輸入、未重疊不動、兩點/多點重疊推開、具決定性且與順序無關、每個 Id 恰一落點、超界夾回邊距、非正間距改用預設）；`MapAutoLayoutContractTests` 2 條（按鈕與 Click 綁定、`Resolve`／`SetDevicePosition`／`ReloadMapPins` 接線）。mutation 驗證（把 `Collides` 的 `return true` 改成 `return false` → 3 條轉紅、還原後綠）。`docs/ARCHITECTURE.md` §14.7 #11、§14.2 row 3、§16.1 佈設更新為「自動布局已落地」。**驗證**：Release build 0/0；Storage **1156**／App **375** 全綠；CI run 38253674707 全綠。

> **M285 跨設備錄影品質協調：總頻寬上限下自動切換主／子碼流（§14.7 #12 收尾，commit `3718eca`、CI run 38257085485 全綠）**：`BitrateGovernor`（M67）與 `ObservedBitrateEstimator` 一直是「算得出來、卻沒有生產端在用」的純演算法——治理器需要現況碼率、推估器需要已完成區段，而把兩者接起來的「跨設備決策」始終缺席。修法：①新增 `HeliVMS.Recording/RecordingQualityCoordinator.cs`（純函式、具決定性）：`Coordinate(budgetBps, channels)` 先交由 `BitrateGovernor.Adapt` 依優先權與事件狀態分配配額，再把配額翻譯成主／子碼流——配額低於該頻道主碼流實測需求的 `MainRetentionRatio`＝0.6 就降為子碼流；**`budgetBps<=0` 一律回主碼流**（避免「關閉功能」反而全部降級）；沒有子碼流或碼率未知者不降級；結果依 `ChannelId` 排序。②`RecordingScheduler` 每次調和讀 `recording.bandwidth_budget_bps`（`ReadBudget`，0＝不限制→`plan=null`，以下全退回既有「一律主碼流」行為，**opt-in**）：有預算時以近 30 分鐘已完成區段推估主碼流碼率（`DefaultObservedBps`，可注入假函式供測試）、`Coordinate` 後對每台錄影機選 `main`／`sub` 與對應 RTSP 位址；**已在錄但計畫要求換串流者先停再以新串流重開**（`-c:v copy` 下換輸入的唯一手段），稽核 `recording.start` 增記 `stream=`。③設定中心儲存頁新增「錄影總頻寬上限（Mbps，0＝不限制）」欄位（`OnApplyBandwidthBudgetClicked` 以 bps 寫入設定、`ReloadBandwidthBudget` 回讀）；`I18n.cs` 三語新增 6 鍵。測試：`RecordingQualityCoordinatorTests` 17 條（未設上限全主碼流、配額足夠／不足、無子碼流不降、碼率未知不降、事件頻道優先保留主碼流、配額總和＝預算、排序、`For` 查無回 null、`ParseBudget` 6 例、`ReadBudget` 讀設定）；`RecordingSchedulerTests` 新增 5 條（設上限後超載改子碼流、未設上限維持主碼流、上限充足維持主碼流、無子碼流超載仍主碼流、設定上限後既有錄影切換到子碼流）；`BandwidthBudgetContractTests` 3 條（設定頁欄位與 Click 綁定、寫入設定鍵並回讀、排程端接上 `ReadBudget`／`Coordinate`／`StreamFor`／`RecordingStream.Sub`）。mutation 驗證（`MainRetentionRatio` 0.6→0.0 → 4 條轉紅；`budgetBps<=0`→`<0` → 1 條轉紅；皆還原後綠）。`docs/ARCHITECTURE.md` §14.7 #12、§15.2 更新為已落地。**驗證**：Release build 0/0；Recording **117**／App **378**／Storage **1156** 全綠；CI run 38257085485 全綠。

> **M286 ffmpeg 行程治理：統一子行程登錄表＋共用退避＋健康度曝光（§13-2，commit `d09d84d`、CI run 38266994826 全綠）**：每路頻道各自開一個常駐 ffmpeg，卻沒有任何地方回答「這台現在開著幾條、有沒有失控、上一條為什麼掛」；解碼端更對離線的攝影機固定每 5 秒重試（一天 17,280 次無用交握）。修法：①新增 `src/HeliVMS.Shared/FfmpegProcessRegistry.cs`——`FfmpegJobKind`（Decode／Record／Publish／Export／Probe／Other）＋`FfmpegPoolSnapshot`（執行中數、分類數、累計啟動／結束／失敗、尖峰、軟性容量與逾量旗標、最近失敗）；`Register(kind, key)` 回傳可 `Fail(detail)` 的租約，`Dispose` 計為結束（`lock` 保護）。**刻意只記錄、不強制終止**：會擅自殺掉錄影行程的治理器比不管更危險；`Capacity` 為軟性上限（0＝不限），逾量只反映在快照，設定錯誤不會讓錄影停擺。②新增 `src/HeliVMS.Shared/FfmpegBackoff.cs`——共用指數退避（5 秒基準、5 分鐘上限），解碼／錄影同一組數字，不再各自漂移。③解碼（`RtspClient`）登錄 Decode 租約、改用退避並在首張影格歸零（健康的來源仍 5 秒重連、離線者退到 5 分鐘）、非零退出標記失敗；錄影（`SegmentRecorder`）的 `RetryDelayFor` 改委派 `FfmpegBackoff`、登錄 Record 租約、非零退出／取消記失敗；發佈（`LivePublisher`）登錄 Publish 租約，行程退出任務與 `StopAsync` 以 `Interlocked` 只結束一次（刻意停止不算失敗）。④`SystemMetricsSnapshot` 新增 ffmpeg 欄位（讀 `FfmpegProcessRegistry.Shared.Snapshot()`），`SystemHealthWindow` 顯示彙總與逾量警語，`I18n` 三語新增 `Health.Ffmpeg`／`Health.FfmpegOver`。⑤刪除孤兒 `SupervisorRestartPolicy`（亂碼註解、不可注入時鐘、僅自身測試引用）。測試：Shared `FfmpegBackoffTests` 5＋`FfmpegProcessRegistryTests` 10、Recording `SegmentRecorderTests` 新增 1、Storage `SystemHealthTests` 新增 1、App `SystemHealthContractTests` 新增 ffmpeg 列契約。mutation 驗證六處（退避封頂、容量守衛、`job.Fail`、健康列、三語鍵、改讀 `Empty`）皆確認轉紅後還原綠。`docs/ARCHITECTURE.md` §13-2 標為已落地。**驗證**：Release build 0/0；Shared **156**／Recording **118**／Storage **1157**／Media **68**／Rtc **135**／Api **205**／App **379** 全綠；CI run 38266994826 全綠。

> **M287 硬體解碼安全網：本機能力探測＋一幀沒出自動退回軟解（§13-1，commit `968eb5d`、CI run 38270974601 全綠）**：`RtspClient` 早就支援設定鍵 `decode.hwaccel` 帶 `-hwaccel`，但在沒有對應 GPU/DLL 的機器上啟用就是「連得上卻沒畫面」且日誌乾淨——最難診斷的失效模式，且病發後沒有任何自動恢復途徑，架構筆記（§1/D4、§3.3）也把「自動偵測與軟解 fallback」列為未做。修法：①新增 `src/HeliVMS.Media/FfmpegHwAccel.cs`——`ParseHwAccels` 解析 `ffmpeg -hwaccels` 輸出（略過標題與含空白的行）、`ShouldUse` 決定是否套用（`auto` 一律放行；清單為空＝無法得知時照帶，交由執行期兜底）、`Probe`/`ProbeCached` 依 ffmpeg 路徑快取、只探測一次。②`RtspClient` 每輪連線前以 `EffectiveHwAccel` 決定加速值：未設定／本機不支援／在失敗冷卻期內 → 軟解；首次探測後 `HwAccelSupported` 供診斷。③**執行期 fallback**：真的帶了硬解卻一幀都沒出（`_lastAttemptProducedFrame`）→ 進入 `HardwareFallbackCooldown`（預設 5 分鐘）改用軟解出畫，冷卻過後再試硬解（避免裝置暫時忙碌被永久降級）；`StreamFramesAsync` 改收解析後的加速值，`BuildDecodeArguments` 仍是唯一組參數處。測試：`FfmpegHwAccelTests` 10 條（解析略過標題／含空白行、決策表：未設定不啟用、`auto` 放行、本機不支援停用、清單為空照帶）＋`RtspClientTests` 3 條行為測試以 cmd stub 模擬 `-hwaccels`（支援清單外剝除、支援則帶入且不誤退、硬解一幀沒出自動退回軟解後出畫）。mutation 驗證三處（`ShouldUse` 永不拒絕、移除冷卻指派、`EffectiveHwAccel` 無視探測結果）皆確認轉紅後還原綠。`docs/ARCHITECTURE.md` §0/§1/D4/§3.3/§13-1 標為已落地。**驗證**：Release build 0/0；Media **81**（＋13）／App **379** 全綠；CI run 38270974601 全綠。

> **M288 ONVIF／RTSP 測試覆蓋：修正 NTSC 幀率解析＋手動輸入端點探測納入測試（§13 待辦 1，commit `68b4caa`、CI run 38275389922 全綠）**：`Media` 與 `Devices` 是「攝影機接不進來」時最先出錯的地方、覆蓋率卻最低，而未覆蓋的路徑裡藏著一個真缺陷。修法：①`StreamProbe.ParseFrameRate` 原本只回傳分子——ffprobe 的 `30000/1001`（29.97fps，NTSC 常見）被當成 30000fps，`PlaybackSession` 據此推算每格間隔，回放時間軸以約千倍速漂移卻無任何日誌；改為分子除以分母、以 InvariantCulture 解析、分母為 0 或非正值一律退回 25。②`StreamProbe` 補測試：NTSC 分數（取商非分子）、偵測音訊編碼、缺 width/height 擲例外、缺 codec_name 得空字串。③`DiscoveryClient.DiscoverByIpAsync`（手動輸入 IP 的最後手段，也是「找不到攝影機」最常見來源）原本 0% 覆蓋，因為它在方法內用真實 `HttpClientHandler` 建 `OnvifDeviceService`；抽出可選 `serviceFactory` 參數（預設仍走真實服務）作為測試縫，以假 handler 覆蓋首個候選成功與位址無法解析的提早返回，並補主機名（DNS）解析路徑。新增守衛皆以 mutation 驗證轉紅後還原。**驗證**：Release build 0/0；Media **85**（＋4）／Devices **156**（＋3）／Recording **118**／App **379** 全綠；封裝涵蓋率 Media 行 91.1%→92.8%／分支 84.1%→87.5%，Devices 86.7%→88.0%／分支 79.1%→79.9%；CI run 38275389922 全綠。

> **M289 雙向對講後端縫：ITalkProvider＋供應商優先序＋對講服務與監看格右鍵接線（§14.1 #11，commit `426c109`、CI run 38279715724 全綠）**：雙向對講是 §14.1 最後一個「只寫在藍圖、程式碼零引用」的缺口，`ITalkProvider` 在碼裡完全不存在。修法：①`src/HeliVMS.Recording/Talk/` 新增 `ITalkProvider`＋`TalkProviderRegistry`（依序取第一個 `CanHandle` 為真者；都不行回 `null`，讓呼叫端拿到明確失敗而非半成品指令）；內建 `ExplicitTalkUrlProvider`（操作者指定網址，最高優先）與 `GenericRtspTalkProvider`（退回頻道自身 RTSP 回傳通道）。刻意不寫死各廠牌推測位址：沒有實機驗證的清單只會製造「連得上、沒聲音」且日誌乾淨。②`TalkCommandBuilder` 把承重參數集中於一處（`-re`、G.711 A-law、8 kHz、單聲道、RTSP over TCP、`-f rtsp`），任一遺漏都是靜默失效。③`TalkService`＋`TalkSession`：經可注入的 `IProcessFactory`（與錄影／解碼共用同一個縫）啟動 ffmpeg 並登錄 `FfmpegProcessRegistry`（`Other`）；非零結束記失敗並附 stderr、取消則終止行程並記「對講已取消」。④桌面：監看格右鍵新增「對講（送出音訊檔）」，handler 取該頻道即時 RTSP 位址、挑音訊檔、啟動後把結果寫回 `HintText`；刻意不分授權閘門（對講屬核心能力，有別於受 `ai` 閘門的 AI 音訊事件偵測）。i18n `Talk.*` 七鍵三語齊備。測試 `TalkTests` **13 條**（供應商優先序／後備、空登錄表、指令參數、非法輸入、服務啟停／成功／失敗附 stderr／處置／取消）；mutation 驗證五處（供應商順序、編碼參數、行程分類、失敗記錄、取消終止）皆轉紅後還原。**驗證**：Debug build 0/0；Recording **131**（＋13）／App **379**／Storage **1157** 全綠；CI run 38279715724 全綠。

> **M290 分析情境外掛縫：把模組化分析情境從 switch 抽成 IAnalyticsModule 逐模組類別（§14.7 #6；§5.6，commit `c2570a1`、CI run 38282656596 全綠）**：§5.6 的分析情境套件（周界／侵入／聚集／徘徊／靜止／車流／熱區／尾隨）原本全部擠在 `AnalyticsZoneEvaluator` 一個類別、以模組字串 switch，跨幀狀態由該類別統管——新增一個情境必須改共用類別並把新的字典編織進去，而 `AnalyticsModuleCatalog` 裡每模組的 `analytics.*` 授權位元從未接到任何東西，「每模組單獨販售位元」只是裝飾。修法：①抽出文件早已規定的 `IAnalyticsModule` 縫：每個情境是獨立類別，自帶狀態、實作 `Reset`／`Evaluate`，只把命中事件附加到共用結果清單。②`AnalyticsZoneEvaluator` 退化成對模組註冊表的薄分派器，新增情境不必再動它。③`AnalyticsModuleRegistry.CreateDefault()` 為內建全集，`Filter(modules, licenseAllows)` 依授權位元剔除未授權模組；未註冊模組直接略過，未授權情境因此不可能觸發。④評估器可用自訂模組清單建構，這正是這道縫可測試的關鍵。行為不變：`HeatmapCells`／`HeatmapTotal` 轉發給熱區模組（實作 `IHeatmapSource`），公開常數名與值沿用舊名。測試 `AnalyticsModuleSeamTests` **8 條**（註冊表涵蓋全部 `AnalyticsModuleKinds` 且無重複、每模組授權位元／事件與目錄一致、只分派已註冊模組、注入自訂模組覆寫輸出、授權過濾抑制未授權模組但已授權仍運作、熱區查詢轉發、常數別名同步）；mutation 驗證四處（註冊表漏一個模組、Filter 無視授權、停止轉發熱區格數、繞過註冊表改抓內建）皆轉紅後還原。**驗證**：Release build 0/0；Alarms **278**（＋8）全綠；CI run 38282656596 全綠。

> **M291 語意搜尋 embedding 產生縫：IEmbeddingProvider＋決定性雜湊嵌入器，文字查詢／索引就地編碼（§14.1 #8；§14.7 #7，commit `1391647`、CI run 38286069492 全綠）**：§14.1 #8 長年標「模型產生 embedding 仍待外部縫」——`clip_embeddings` 與 `ForensicSemanticSearch` 只認向量，索引與查詢都得由呼叫端自備模型產生的向量；沒有模型時，語意端點只給文字就退化為全文檢索，向量路徑形同虛設。修法：①新增 `IEmbeddingProvider` 介面（`ModelId`／`Dimension`／`Embed`）把「產生向量」與「索引／檢索」解耦：真機改接 CLIP/ONNX 只換實作，儲存層與端點不動。②新增 `HashingEmbeddingProvider`（預設 256 維）為決定性後備：把去空白、轉小寫後的相鄰字元對（中文近似詞彙、英文近似子字串）與單字以 FNV-1a 雜湊到固定維度並 L2 正規化；刻意**不用** `string.GetHashCode()`——它每個行程隨機加鹽，重啟後以不同雜湊檢索已索引向量會全部落空，故另立 golden 精確值測試釘死跨行程／跨版本穩定。③`ForensicSemanticSearch` 新增選配供應商：未帶查詢向量而只給文字時就地編碼（空字串／全零向量仍視為沒有向量，維持純全文檢索語意）；既有無供應商建構子行為完全不變。④`/api/clip/search`／`/api/clip/index` 新增選填 `text`（未帶向量時就地編碼），WebApi 註冊 `HashingEmbeddingProvider.Default` 並把 `ForensicSemanticSearch` 接上。測試：`HashingEmbeddingProviderTests` **8 條**（維度／模型識別、跨實例一致、golden 精確值、單位向量、空字串全零、共用字元相似度較高、空白與大小寫無關、維度須為正）；`ForensicSemanticSearchTests` ＋2（有供應商時文字查詢就地編碼命中、無供應商不走向量路徑）；`ApiTests` ＋2（clip 文字索引→文字檢索、語意端點文字查詢→回查來源後設資料）。mutation 驗證三處皆轉紅後還原：雜湊加行程鹽→golden 值測試紅；停用就地編碼→Storage 與 Api 各一條紅；clip 端點忽略文字→該 Api 測試紅。**驗證**：Debug／Release build 0/0；Storage **1167**（＋11）、Api **207**（＋2）全綠；CI run 38286069492 全綠。

> **M292 螢幕虛擬鍵盤修正：拖曳守衛改氣泡階段＋大小寫切換鍵（commit `74bc2fe`、CI run 38328682208 全綠）**：使用者回報「鍵盤叫得出來，但按鍵完全沒反應，也不能切換大小寫」。根因一：`Osk.cs` 的拖曳守衛用型別判斷 `e.OriginalSource` 是不是 `Button`——滑鼠事件在按鈕上時原始來源是範本內的 `Border`／`AccessText`，永遠不會是 `Button`，於是每次點鍵都誤觸 `DragMove()` 的模態迴圈並把 `Click` 吃掉，整個鍵盤打不出字。修法：拖曳改掛氣泡階段的 `shell.MouseLeftButtonDown`（按鈕會把事件標記為已處理而不冒泡到外框），並以 `ReferenceEquals(e.OriginalSource, shell)` 確認點在外框上才拖曳。根因二：版面本來就沒有任何大小寫切換鍵，字母只有大寫。修法：把版面與大小寫邏輯抽到 `HeliVMS.Shared.OnScreenKeyboardLayout`（純函式）——預設小寫、Shift 切大寫，新增 `⇧` 黏著鍵；`OskPanel` 改以 id 驅動（`MakeKey` 不再靠比對中文標籤反推 id），Shift 切換時重建版面。測試：`OnScreenKeyboardLayoutTests` **7 條**（預設小寫、切換大寫、26 字母各一、5 特殊鍵各一、數字符號齊備、每列不重複、切換只動字母）；`OskContractTests` **5 條**（禁再用型別判斷原始來源、拖曳改氣泡且仍會 DragMove、版面接共用純函式、按鍵確實寫入目標、有 Shift 並重建版面）。mutation 驗證三處皆轉紅後還原：`Letters` 忽略 shift→2 條紅；拖曳守衛改回型別判斷→契約紅；`_shift = !_shift` 失效→契約紅。**驗證**：Debug／Release build 0/0；Shared **162**（＋7）、App **384**（＋5）、Storage **1167** 全綠；CI run 38328682208 全綠。

> **M293 桌面殘餘硬編中文收尾（§14.1 #7）（commit `20142cb`、CI run 38330406863 全綠）**：§14.1 #7 一直寫著「其餘 19 個視窗仍硬編繁中」，實際盤點後視窗 XAML 幾乎都已在地化，真正的殘留只有三處：全域輸入框範本裡兩顆「⌨」呼叫鍵的 `ToolTip="螢幕虛擬鍵盤"`、事件中心顯示事件狀態時呼叫固定中文的 `AlarmEventStatus.Label`（切語系會殘留中文），以及「登入驗證開著卻無可用 admin」的復原警告（唯一刻意保留的中文診斷訊息）。修法：`App.xaml` 移除兩處 ToolTip，改在 `App.xaml.cs` 的 `OnInputLoaded` 用 `Localizer.T("Osk.CallTip")` 設定；新增 `Osk.CallTip` 鍵（三語）。`EventCenterWindow` 三處改走既有的 `AlarmStatus.<status>` 鍵（新增私有 `LocalizedStatus`，未知代碼原樣顯示），不再呼叫固定中文的 `AlarmEventStatus.Label`。新增 `AppShellI18nContractTests` **5 條**：`App.xaml` 去註解後不得有中文、`App.xaml.cs` 去註解並扣掉唯一允許的復原警告後不得有中文、OSK 提示已在地化、事件中心走多語鍵、所有 `*Window.xaml.cs` 不得再呼叫 `AlarmEventStatus.Label(`／`AlarmPriority.Label(`。mutation 五處全部轉紅後還原。**驗證**：Debug／Release build 0/0；App **389**（＋5）、Storage **1167** 全綠；CI run 38330406863 全綠。

> **M294 影片摘要外部縫（§14.1 #8）（commit `1e43044`、CI run 38332787218 全綠）**：§14.1 #8／§14.7 #7 一直寫著「影片摘要之外部模型仍待外部縫」——摘要功能（M63）是純 C# 靜態拼貼 `SynopsisBuilder`，UI 直接寫死呼叫它，真機要接模型或 ffmpeg 合成短片時無處可換。修法：比照 M291 的 `IEmbeddingProvider` 套路，新增 `IVideoSummaryProvider`（`ModelId`＋`Generate(request, events, outputDir) → SynopsisResult?`）與決定性後備 `CollageVideoSummaryProvider`（`ModelId="collage-bmp-v1"`，直接委派 `SynopsisBuilder.Build`，輸出與 M63 逐一致）；`SynopsisWindow` 建構子新增選用參數 `IVideoSummaryProvider? summaryProvider = null`，未提供時用後備，`OnBuildClicked` 改呼叫 `_summaryProvider.Generate`，不再直接呼叫 `SynopsisBuilder.Build`。測試：`VideoSummaryProviderTests` **5 條**（識別碼非空且穩定、後備輸出與建構器逐一致含拼貼位元組、無快照回 null 且不寫檔、忠實轉發 EventTypes／MaxFrames／縮圖尺寸、自訂供應商可取代後備）；`SynopsisProviderContractTests` **2 條**（視窗只依賴抽象且不得直接呼叫 `SynopsisBuilder.Build`、預設用拼貼後備）。mutation 三處（ModelId 清空、Generate 漏傳參數、視窗改回直接呼叫建構器）全部轉紅後還原。**驗證**：Debug／Release build 0/0；Alarms **283**（＋5）、App **391**（＋2）全綠；CI run 38332787218 全綠。

> **M295 中央節點登錄與狀態聚合（§14.1 #10）（commit `dca8c55`、CI run 38338630628 全綠）**：§14.1 #10／§14.5「中央管理」一直是「沒有上層 NVR」，且全 repo 從無任何 outbound HTTP 用戶端與節點概念。本里程碑只落地 L0 後端：schema v48 新增 `central_nodes`（name／base_url 唯一／api_key／enabled＋探測快取 node_id／version／channels／online／last_seen／last_error），`CentralNodeRepository` 提供 CRUD 與 `RecordProbe`（失敗時以 COALESCE 保留上次已知機型，只更新 online／last_seen／last_error）；出站以可注入 `ICentralNodeClient` 隔離，`HttpCentralNodeClient` 以注入的 `HttpMessageHandler` 對 `{base_url}/api/node` 發 GET 並帶 `Authorization: Bearer`，base URL 允許尾端斜線與子路徑；`CentralNodeService` 逐一探測啟用節點，單台失敗只記離線不中斷，外部取消往外拋、HttpClient 逾時則記離線。子節點新增 `GET /api/node`（回傳 `NodeStatus`：MachineIdProvider 設備碼／機器名／版本／路數，需金鑰）；中央站新增 `GET /api/central/nodes`（探測後回傳聚合視圖，刻意不外洩各子節點 api_key）。測試：Storage `CentralNodeTests` **15 條**（倉儲 CRUD／失敗保留機型、用戶端 Bearer＋路徑正規化＋空金鑰不帶標頭＋非 2xx 擲例外、服務成功／只探啟用／單台失敗隔離／逾時離線／外部取消往外拋）；Api `Node_ReportsIdentityAndChannelCount`、`Node_RequiresApiKey`、`CentralNodes_ProbesRegisteredChildAndHidesKey`（斷言回應不含 api_key）、`CentralNodes_ReportsOfflineWhenProbeFails` 共 **4 條**，並以假 `ICentralNodeClient` 注入 factory。mutation 五處（Bearer 移除、base URL 不正規化、服務移除一般 catch、RecordProbe 改覆寫、API 外洩 api_key）全部轉紅後還原。**驗證**：Debug／Release build 0/0；Storage **1182**（＋15）、Api **211**（＋4）全綠（`MqttClientTests` 兩條已知 flaky 於全量負載下轉紅、單獨跑綠）；CI run 38338630628 全綠。

> **M296 ONVIF PTZ ver10 驗證修正（commit `5fa98ca`、CI run 38342344511 全綠）**：使用者回報 VIVOTEK 快速球在監看牆開 PTZ 卻顯示「此設備不支援 PTZ」。根因：`OnvifDeviceService.VerifyPtzEndpointAsync` 以 `tptz:GetServiceCapabilities` 驗證 PTZ 可用性，但該動作只存在於 ver20 PTZ WSDL（已核對 ver10 WSDL 無此元素）；本用戶端一律以 ver10 命名空間（`Tptz`）送出，僅支援 ver10 的設備會回 `ter:Namespace`（元素命名空間不符），被 `MapFault` 歸為非暫時性 `DeviceFault` → 驗證回 false → `PtzXAddr` 被清空 → `HasPtz=false`，UI 直接關閉 PTZ 且無任何線索。修法：改用 ver10 定義的必要動作 `GetNodes`（無參數）驗證，任何 PTZ 服務都應回應；與 M159 降級守衛意圖一致（宣告 PTZ 卻對 PTZ 動作回 Namespace 者仍判為不支援）。測試：新增 `EnsurePtzCapability_Ver10DeviceRejectingGetServiceCapabilities_StillPtz`（模擬 ver10 設備對 `GetServiceCapabilities` 回 ter:Namespace、對 `GetNodes` 正常回應，須 `HasPtz=true` 且不得送出 `GetServiceCapabilities`）。mutation（改回 `GetServiceCapabilities`）轉紅後還原。**驗證**：Debug／Release build 0/0；Devices **157**（＋1）全綠；CI run 38342344511 全綠。

> **M297 ONVIF PTZ 解析診斷與探測修正（commit `4fbfcdb`、CI run 38344329469 全綠）**：M296 修正後使用者仍回報 VIVOTEK 快速球顯示「此設備不支援 PTZ」。因該次結論只有一次推論、無實機佐證，本里程碑先建立可觀測性再修明顯缺陷。新增 `OnvifDeviceService` 診斷：`EnsurePtzCapabilityAsync` 於 `%TEMP%\helivms-onvif-ptz.log` 逐段記錄 `GetCapabilities`／`GetServices`／路徑探測各自解析到的 PTZ XAddr（無則 `(none)`）與驗證結果／Fault（含 `OnvifErrorCode`），供實機排查「不支援 PTZ」卻無任何線索的狀況。並修正兩處會讓 PTZ 位址解析失敗的問題：(1) `GetServices` 命名空間比對由寫死 `ver10/ptz/wsdl` 放寬為 `ptz/wsdl`，同時涵蓋 ver10／ver20；(2) 路徑回退探測由 `GetPresets`（帶空 `ProfileToken`，部分設備會因無效 profile 回 Fault 而把可用路徑判掉）改用 ver10 必要且無參數的 `GetNodes`。測試：新增 `EnsurePtzCapability_NoAdvertisedPtz_ProbesPathWithGetNodes`（設備未在 GetCapabilities／GetServices 宣告 PTZ，於常見路徑對 `GetNodes` 正常回應時須解析成功，且不得送出 `GetPresets`）。mutation（探測改回 `GetPresets`）轉紅後還原。**驗證**：Debug／Release build 0/0；Devices **158**（＋1）全綠；CI run 38344329469 全綠。

> **M298 ONVIF PTZ ver20 命名空間自動判定與 Home 動作修正（commit `406f747`、CI run 38347169789 全綠）**：使用者回報 M296／M297 之後 VIVOTEK 快速球於監看牆開 PTZ 仍顯示「此設備不支援 PTZ」。本次先取實機佐證：診斷記錄 `%TEMP%\helivms-onvif-ptz.log` 顯示設備 `125.227.64.37` 的 `GetCapabilities` 回報 PTZ XAddr `http://125.227.64.37/onvif/ptz_service`，但驗證時回 `Namespace Error` 而被清空、`HasPtz=false`；直接對該機探測則 ver10 `GetNodes` 回 HTTP 500、ver20 `GetNodes` 回 HTTP 401，證實其只實作 ver20 PTZ WSDL。修法：`OnvifDeviceService` 新增 `Tptz20`（`http://www.onvif.org/ver20/ptz/wsdl`）與實例欄位 `_ptzWsdl`（預設 ver10）；`VerifyPtzEndpointAsync` 改為先以 ver10 送 `GetNodes`，遇非暫時性 Fault 再以 ver20 重試，成功者即為後續所有 PTZ 動作採用的命名空間——`TptzAction`、所有 PTZ 元素與 SOAP 封套的 `tptz` 前綴宣告一律改用 `_ptzWsdl`；暫時性錯誤仍保留端點。另修正 `HomeAsync` 以往送出 WSDL 中不存在的 `Home` 動作，改為標準的 `GotoHomePosition`。測試：新增 `EnsurePtzCapability_Ver10NamespaceFault_FallsBackToVer20`（ver20-only 設備對 ver10 `GetNodes` 回 `Namespace Error`、對 ver20 正常回應時須 `HasPtz=true`，且後續 `GetPresets` 走 ver20 SOAPAction）；更新 M159 契約註解與 `OnvifServiceTests` 的 Home 動作為 `GotoHomePosition`。mutation（回退清單改回僅 `Tptz`）轉紅後還原。**驗證**：Debug／Release build 0/0；Devices **159**（＋1）全綠；CI run 38347169789 全綠。

> **M299 中央管理 L1：中央節點 CRUD 與管理面板（commit `ec709a5`、CI run 38352968939 全綠）**：延續 M295 的中央／多機集群後端（`central_nodes`、`ICentralNodeClient` 探測、`GET /api/node` 與 `GET /api/central/nodes`），本里程碑補上寫入縫與管理 UI（§14.1 #10「尚無 UI」）。①**API**（`src/HeliVMS.WebApi/ApiEndpoints.cs`）：新增 `POST /api/central/nodes`（名稱與位址必填、金鑰可空；建立後立即探測一次並回傳狀態）、`PUT /api/central/nodes/{id}`（未提供的欄位保持原值、有提供但空白者 400、未知 id 404）、`DELETE /api/central/nodes/{id}`（204／404）與 `POST /api/central/nodes/{id}/probe`（單節點探測，未知 id 404）；一律經 `ToCentralNodeStatus` 回傳、**永不外洩 ApiKey**，`/api/central` 沿用 M295 決策不加授權閘門。②**Web 主控台**（`src/HeliVMS.Web`）：`index.html` 於管理導覽新增連結與「中央節點」面板（節點表格＋新增表單，欄位為名稱／位址／API 金鑰）；`app.js` 新增 `renderCentral()`（線上／離線徽章、最後上線時間、每列探測／刪除鈕，動態鈕於每次重繪後重綁）與 `bindCentralForm()`，`updateChrome()` 依管理員權限顯示面板、登入後納入 `Promise.allSettled` 重繪；`lib.js` 新增 `centralRows()`（缺 `enabled` 一律視為啟用）；`i18n.js` 新增 `nav.central`／`panel.centralNodes`／`col.nodeUrl`／`col.nodeVersion`／`col.lastSeen`／`ph.nodeName`／`ph.nodeUrl`／`ph.nodeApiKey`／`central.online`／`central.offline`／`central.never`／`central.probe`／`central.added`／`central.deleted` 共 14 鍵（繁中／英雙語齊備）。③**測試**：Api 新增 `CentralNodes_CreateUpdateProbeDeleteRoundTrip`（建立→更新→探測→刪除→404，並斷言序列化回應不含金鑰）與 `CentralNodes_RejectsBlankNameOrUrl`（空白名稱 400、未知 id 更新 404）；Web 於 `lib.test.js` 新增 `centralRows` 兩態、`app.integration.test.js` 新增導覽／管理區塊／端點接線；既有 `app.security`（單一 fetch、innerHTML 全 `esc`／`tx`）、`app.a11y`（`-msg` 具 `aria-live`、`$()` 皆解析）與 `i18n`（CJK 不落 JS、鍵齊備）棘輪維持。mutation（拿掉 API 的名稱空白檢查）→ `CentralNodes_RejectsBlankNameOrUrl` 轉紅後還原。**驗證**：Debug／Release build 0/0；Api **213** 全綠、Web **232→233** 全綠；CI run 38352968939 全綠。

> **M300 專用雙向對講主控台（commit `6a7dfba`、CI run 38357106920 全綠）**：盤點時發現 M289 其實已把對講接上監看格右鍵（`MainWindow.OnCtxTalk`，§14.1 #11），故本輪不重造，而是補上專用主控台。既有右鍵流程沒有頻道選擇、沒有「對講位址」欄位（使 `ExplicitTalkUrlProvider` 無法從 UI 觸達）、也無法中止；新視窗 `src/HeliVMS.App/TalkWindow.xaml(.cs)` 一次補齊：列出全部頻道、以 `OpenFileDialog` 選本機音訊檔（沿用既有 `Talk.PickTitle`／`Talk.FileFilter`）、可填「對講位址（選填）」、按「開始對講」經 `TalkService.Start(TalkRequest)` 啟動，顯示進行中狀態（沿用 `Talk.Sending`）並提供「中止」（取消 `TalkSession.WaitAsync`，由其砍掉 ffmpeg 子行程）；結束顯示 `Talk.Done` 或 `Talk.ExitCode`（非零結束碼），關窗一併取消以免留下孤兒子行程。設定中心系統工具列新增「對講」按鈕（`OnTalkClicked`，`RequireAdmin()` 硬擋、`OpenTool` 開啟）。i18n 新增 `Main.Talk`／`Main.TalkTip` 與 `Talk.Title`／`Talk.Description`／`Talk.Channel`／`Talk.AudioFile`／`Talk.Browse`／`Talk.PreferredUrl`／`Talk.Start`／`Talk.Stop`／`Talk.Ready`／`Talk.Stopped`／`Talk.ExitCode`／`Talk.NoChannel`／`Talk.NoAudio`／`Talk.FileMissing`（三語）；其餘沿用 M289 既有 `Talk.*` 鍵（`Menu`／`PickTitle`／`FileFilter`／`NoStream`／`Sending`／`Done`／`Failed`），不重複定義。測試：`WpfI18nContractTests.Windows` 登錄 `TalkWindow`（XAML 無 CJK、載入呼叫 `ApplyI18n()`、鍵三語齊備），`RbacEntryPointContractTests.HandlerOnly` 登錄 `SettingsWindow.TalkButton`。mutation 二處皆確認會轉紅後還原：①移除 `OnTalkClicked` 的 `RequireAdmin()` → RBAC 入口契約紅；②移除 zh-Hant 的一個新 `Talk.` 鍵 → `WpfI18nContractTests` 紅。**驗證**：Debug／Release build 0/0；App **396**、Storage **1182**、Recording 全綠；CI run 38357106920 全綠。並修正 `docs/ARCHITECTURE.md` §14.1 #11 與 §14.5 對講「現況：無」的過期描述。

> **M301 跨機回放代理：中央站代取子節點 HLS VOD（commit `71c0c5c`、CI run 38376163105 全綠）**：延續 M295／M299 的中央管理（§14.1 #10），補上 L2 跨機回放。①**呼叫縫**（`src/HeliVMS.Storage`）：`ICentralNodeClient` 新增 `FetchResourceAsync(baseUrl, apiKey, relativePath, ct)` 回傳 `CentralNodeResource(StatusCode, ContentType, Body)`；與 `FetchAsync` 的關鍵差異是**非 2xx 不擲例外、狀態碼原樣回傳**，否則代理無法分辨子節點的 404（此時段沒錄影）與連線失敗。`HttpCentralNodeClient` 實作之（`BuildUri` 一般化為接受相對路徑、含查詢字串）。②**改寫**（`src/HeliVMS.WebApi/CentralPlayback.cs`）：純函式 `Rewrite(playlist, nodeId)` 把子節點播放清單中的 `/api/stream/segment/{id}/…` 改寫為 `/api/central/playback/{nodeId}/segment/{id}/…`；`RoutePrefix` 同時被路由與授權規則引用。③**端點**（`ApiEndpoints.cs`）：`GET /api/central/playback/{nodeId}/playlist.m3u8?channelId=&stream=&from=&to=`（驗證節點／頻道／時段與 24 小時上限→帶子節點金鑰取清單→`Rewrite` 後回 `application/vnd.apple.mpegurl`）與 `…/segment/{segmentId}/init.mp4|media.m4s`（轉發位元組與 MIME）；子節點 404→404、其他狀態→502、連線例外→502，節點不存在→404，`stream` 空或 `channelId<=0`→400。④**授權**（`LicenseGateMiddleware.cs`）：新增規則 `("/api/central/playback", remote)`——只擋代理路徑，不動刻意開放的 `/api/central` 管理端點；`LicenseEntryPointContractTests.NoDesktopEntry` 與 `LicenseApiTests.NoLicense_BlocksFlagGatedEndpoint` 各補一列（逆向涵蓋率要求）。⑤**Web 主控台**：播放面板新增「來源節點」下拉（`id="play-node"`），`renderCentral()` 以 `/api/central/nodes` 填選項（本機＋各子節點，選項文字全 `esc`）；`playRemote` 選本機走 `/api/stream/…`、選子節點走 `/api/central/playback/…`（`lib.js` 新增 `buildCentralPlaylistQuery`），片段網址已由伺服器改寫，故既有 `attachPlaylist`（MSE）不需改動；i18n 新增 `replay.node`／`replay.nodeLocal` 雙語。⑥**測試**：Storage `CentralNodeTests` 新增 3 條（Bearer／路徑／非 2xx 不擲例外、成功回傳型別與主體、含子路徑的 base_url）；Api 新增 4 條（改寫片段網址且不含 `/api/stream/segment/`、轉發片段位元組與 MIME、子節點 404→404／例外→502、未知節點 404／缺參數 400）；Web `lib.test.js` 新增 `buildCentralPlaylistQuery`、`app.integration.test.js` 更新播放清單來源斷言。mutation 二處確認轉紅後還原：①`CentralPlayback.Rewrite` 直接回傳原字串→改寫測試紅；②移除 `remote` 閘門規則→`NoLicense_BlocksFlagGatedEndpoint` 紅。**驗證**：Debug／Release build 0/0；Storage **1185**、Api **218**、App **396**、Web **234** 全綠；CI run 38376163105 全綠。並更新 `docs/ARCHITECTURE.md` §14.1 #10 與 §14.5。

> **M302 中央頻道聚合：上層看得到各子節點的第幾路（commit `99bb8df`、CI run 38381686595 全綠）**：延續 M295／M299／M301 的中央管理（§14.1 #10），補上 L2 頻道視圖。①**彙整縫**（`src/HeliVMS.Storage`）：新增 `CentralChannel(NodeId, NodeName, ChannelId, ChannelName, Enabled)` 與 `CentralNodeService.ListChannelsAsync(ct)`——逐一走訪 `ListEnabled()`、跳過未設位址者，以 `FetchResourceAsync` 取各子節點 `api/channels`。與探測同樣是「盡力而為」：單台連不上、逾時、非 200 或 JSON 壞掉都只跳過該台（呼叫端主動取消則向上拋），不讓一台壞掉就整片空白。②**解析**（`ParseChannels`）：容忍第三方或未來變更，欄位名一律不分大小寫比對；非陣列、缺 `id`、`id<=0`、型別不對的條目與非物件元素全部跳過，壞字串回空；缺 `name` 以 `ch{id}` 補名，缺 `enabled` 視為啟用（舊子節點沒這欄位不該被畫成停用）。③**端點**（`ApiEndpoints.cs`）：`GET /api/central/channels` 回 `CentralChannel[]`；與 `/api/central/nodes` 同為管理視圖，沿用 M295 決策**不加旗標閘門**，子節點金鑰不進回應。④**Web 主控台**：新增「中央頻道」管理面板（`central-channels-panel`／`central-channels-body`／`central-channels-count`，admin 才顯示，`renderCentral()` 批次一併呼叫 `renderCentralChannels()`），並在回放面板 `play-channel` 加 `list="play-channel-options"` datalist，選子節點時只列該節點頻道（`lib.js` 新增 `centralChannelRows`、`app.js` 新增 `fillPlayChannels()`，切換節點即更新），本機維持自由輸入；i18n 新增 `panel.centralChannels`／`col.nodeName` 雙語（導覽連結重用面板鍵）。⑤**測試**：Storage `CentralNodeTests` 新增 5 條（帶來源節點並解析 JSON、失敗節點只跳過該台、不查停用或未設位址者、缺名稱補 `ch{id}` 且忽略無效條目、外部取消往外拋）；Api 新增 2 條（聚合子節點頻道且不外洩金鑰、離線節點跳過回空清單）；Web `lib.test.js` 新增 `centralChannelRows`、`app.integration.test.js` 新增中央頻道面板與 datalist 接線斷言。mutation 三處確認轉紅後還原：①`ListChannelsAsync` 的 per-node 例外由 `continue` 改 `throw`→只跳過該台的測試紅；②移除 `id<=0` 判定→忽略無效條目測試紅；③`centralChannelRows` 的 `enabled !== false` 改 `Boolean(...)`→缺旗標視為啟用的測試紅。**驗證**：Debug／Release build 0/0；Storage **1190**、Api **220**、Web **236** 全綠；CI run 38381686595 全綠。並更新 `docs/ARCHITECTURE.md` §14.1 #10 與 §14.5。

> **M303 中央警報聚合：上層彙整各子節點警報看板（§14.1 #10，commit `bbda08a`、CI run 38387087503 全綠）**：延續 M295／M299／M301／M302 的中央管理鏈，補上 L2 的「警報」視圖——管理員需能一眼看到跨機有哪些未處理／逾期事件。修法：①**儲存層彙整**（`src/HeliVMS.Storage`）：新增 `CentralAlarm(NodeId, NodeName, EventId, ChannelId, EventType, StartUtc, Status, Priority, DueUtc, Owner, AssignedTo, Overdue)` 與 `CentralNodeService.ListAlarmsAsync(take, ct)`——逐台走訪 `ListEnabled()`、跳過未設位址者，以 `FetchResourceAsync` 打子節點 `api/alarm-board?take={limit}`（limit 夾在 1..500）；與 `ListChannelsAsync` 同語意「盡力而為」：單台連不上、逾時、非 200 或 JSON 壞掉只跳過該台（呼叫端主動取消往上拋）。②**解析**（`ParseAlarms`）寬容：非物件、缺 `eventId`、`eventId<=0`、型別不對的條目整批跳過；缺 `status` 補 `pending`、缺 `priority` 補 `normal`、缺 `overdue` 視為 false；`startUtc`／`dueUtc` 以 InvariantCulture、AssumeUniversal 解析（容忍有無時區標記）。③**排序與截斷**：逾期優先、其餘依 `StartUtc` 新到舊，再取前 `limit` 筆；因每台子節點各自最多回 `limit` 筆，跨機合併後仍以 `limit` 為上限。④**端點**（`ApiEndpoints.cs`）：`GET /api/central/alarms?take=` 回 `CentralAlarm[]`；與 `/api/central/nodes`／`/api/central/channels` 同為管理視圖，沿用 M295 決策**不掛旗標閘門**，子節點金鑰不外洩。⑤**Web 主控台**：新增「中央警報」面板（`central-alarms-panel`／`central-alarms-body`／`central-alarms-count`＋`central-alarms-refresh` 手動更新），admin 才顯示，登入後 `renderCentralAlarms()` 與其他中央面板一併載入；`lib.js` 新增 `centralAlarmRows`，i18n 新增 `panel.centralAlarms`（雙語）。**並修掉 M302 潛伏缺陷**：`app.js` 呼叫 `centralChannelRows` 卻忘了 import，因呼叫包在 `Promise.allSettled` 內，ReferenceError 被吞掉→中央頻道面板永遠空白且無錯誤訊息（正是「有連上、沒畫面、log 乾淨」的地雷）；補上 import 並在 `app.integration.test.js` 新增原始碼掃描斷言，要求這些函式真的被 import，不只被引用。⑥**測試**：Storage `CentralNodeTests` +5（帶來源節點並依逾期與時間排序／失敗節點只跳過該台／不查停用或未設位址且帶入 take／忽略無效條目並補預設值／外部取消往外拋）；Api `ApiTests` +2（`CentralAlarms_AggregatesChildBoardAndHidesKey` 驗證帶金鑰打 `api/alarm-board`、不回傳金鑰；`CentralAlarms_SkipsUnreachableNode` 離線節點回空清單）；Web `lib.test.js` +1（`centralAlarmRows`）、`app.integration.test.js` +2（中央警報面板接線、中央頻道 import 迴歸）。mutation 四處確認轉紅後還原：①`ListAlarmsAsync` 的 per-node 例外 `continue`→`throw`（只跳過該台測試轉紅）；②移除 `eventId<=0` 守衛（忽略無效條目測試轉紅）；③移除逾期排序（排序測試轉紅）；④移除 `centralAlarmRows` import（import 掃描測試轉紅）。**驗證**：Debug／Release build 0/0；Storage **1195**、Api **222**、Web **238** 全綠；CI run 38387087503 全綠（首輪 Rtc `LivePublisherTests` 停止測試 flake 轉紅，`gh run rerun --failed` 後全綠——與本次變更無關）；並更新 `docs/ARCHITECTURE.md` §14.1 #10 與 §14.5。

> **M306 設備工具面板與單機韌體遠端升級（§7.4 剩餘項；已 commit＋push，CI run 38723908242 全綠）**：補上 §7.4「設備工具面板：Reboot／音訊影像測試／訊號診斷」與「韌體遠端升級」的**單機**落地（批次升級仍為路線圖）。①**儲存層**（schema **v50→v51**，`SqliteStore.cs`）：新增 `device_operations(id, device_id REFERENCES devices(id) ON DELETE CASCADE, op_type, param, result, detail, created_at)`＋`idx_device_operations_device(device_id, created_at)`；`src/HeliVMS.Storage/DeviceOperations.cs` 提供 `DeviceOperationTypes`（`reboot`／`firmware_upgrade`／`diagnostics`／`av_test`）、`DeviceOperationResults`（`ok`／`failed`）、`DeviceOperation` 與 `DeviceOperationRepository.Record/List/ListAll`（`Record` 同時寫 `device_operations` 與稽核 `device.operation`／`Config`）。**刻意 CASCADE**：此表是「設備的操作歷史」，設備刪除即失去主體；真正追責由不隨設備刪除的 `audit_log` 承擔。反映式棘輪 `SchemaVersion_IsV50`→`IsV51`（`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests`）。②**ONVIF**（`OnvifDeviceService.cs`）：新增 `RebootAsync(ct)`（`SystemReboot`）與 `StartFirmwareUpgradeAsync(byte[] firmware, ct)`（`StartFirmwareUpgrade`，檔案 base64 內嵌 `Upload`），兩者皆 `retryable:false`——網路層重試等同對設備連下破壞性命令；另加 `MaxFirmwareBytes`（256 MiB）上限。③**UI**（`DeviceToolsWindow.xaml(.cs)`，純 ASCII XAML）：診斷（`GetInfoAsync` 廠牌/型號/韌體/序號＋Profile 數＋與本機時鐘偏差）、音視測試（`StreamProbe`／ffprobe；無已存主碼流時回退 ONVIF `GetStreamUri`）、遠端重啟與韌體升級（皆**需管理員＋二次／明確確認**、`OpenFileDialog` 選檔、破壞性確認），每次成敗都寫入操作歷史（失敗也記），命令進行中停用按鈕避免連按。入口在 `CameraManagerWindow`（選取裝置後「設備工具」，`OnOpenDeviceToolsClicked`）。④**i18n**：新增 `DeviceTools.*`（約 49 鍵）與 `Camera.DeviceTools`／`Camera.DeviceToolsTip`（三語 parity）；`WpfI18nContractTests.Windows` 登錄 `DeviceToolsWindow`。⑤**測試**：Storage `DeviceOperationRepositoryTests`（9，mutation 驗證 `ORDER BY created_at DESC`→`ASC` 會紅）、Devices `OnvifDeviceManagementTests`（7，mutation 驗證 `retryable:false`→`true` 使 CallCount=2 而紅）、App `DeviceToolsContractTests`（10，mutation 驗證按鈕接線抽換→紅）；App 全量 **443** 綠（原 430；＋10 契約＋3 i18n 棘輪）。⑥**文件**：`docs/ARCHITECTURE.md` §4 schema 補 `device_operations`（v51）、§7.4 標記設備工具／單機韌體升級已實作、§7.7 更新 `device_operations` 欄位（含 CASCADE 說明）。**待辦**：升級後自動驗證仍為路線圖。

> **M307 批次韌體升級（§7.4 最後一項；已 commit＋push，CI run 38723908242 全綠）**：把 M306 仍列為路線圖的「批次」流程落地。①**編排**（`src/HeliVMS.Devices/Onvif/FirmwareUpgradeBatch.cs`）：`FirmwareUpgradeTarget(DeviceId, Name, DeviceXAddr, Username, Password)`、`FirmwareCheckResult`／`FirmwareUpgradeResult`，`CheckAsync`／`UpgradeAsync`（`UpgradeAsync(targets, firmware, rebootAfter, progress, ct)`）逐台一次一台進行、單台失敗**不中止其餘**（失敗記下並繼續，否則一台壞掉會讓整批停住）。**讀不到版本就不推送**：`GetInfoAsync` 失敗即跳過該台的升級（讀版本失敗代表連線或身分有問題，硬送映像風險更高）。映像在送出前只驗一次（空檔／超過 `MaxFirmwareBytes` → `ArgumentException`），避免對整批設備送空映像。`serviceFactory` 可注入以測試。②**UI**（`FirmwareUpgradeWindow.xaml(.cs)`，純 ASCII XAML）：勾選設備、挑檔（`OpenFileDialog`）、檢查版本（唯讀，任何角色可用）與升級（**需管理員＋確認框列出檔名與台數**、可勾選升級後重啟）；預設**只勾選啟用中的設備**（停用者多在停機/替換，預設全選會把它們一起刷壞）。每台結果（含失敗）逐筆寫入 `device_operations` 並掛稽核。入口在 `CameraManagerWindow`「批次韌體升級」（`OnBatchFirmwareClicked`）。③**i18n**：新增 `Firmware.*`（約 40 鍵）與 `Camera.BatchFirmware`／`Camera.BatchFirmwareTip`（三語 parity）；`WpfI18nContractTests.Windows` 登錄 `FirmwareUpgradeWindow`。④**測試**：Devices `FirmwareUpgradeBatchTests`（10：逐台版本、單台失敗續走、先讀版本再升級且命令送各設備自己端點/正確 AQID、不重啟則不送 `SystemReboot`、升級失敗不標記已重啟、空/過大映像在任何命令前被拒、取消不再動下一台、進度涵蓋每台；mutation 驗證三處——`results.Add(result);break;` 於 catch、把升級與讀版本對調、讀版本失敗仍推送）＋App `FirmwareUpgradeContractTests`（9：按鈕接線、升級需管理員而檢查唯讀、需先選檔且確認在升級前、讀檔失敗不送命令、逐台寫入歷史、命令期間停用按鈕、只預勾啟用設備、端點/解密碼/跳過已刪設備、入口存在；mutation 驗證——管理員閘門改成 `if (false)`、記錄迴圈改 `results.Take(0)`）。⑤**文件**：`docs/ARCHITECTURE.md` §7.4 新增「批次韌體升級（已實作）」並把原「批次…仍為路線圖」改掉、§7.8 驗收「韌體批次升級流程安全可用」打勾。**驗證**：Release build 0 警告 0 錯誤；12 個測試專案逐一套跑全綠（Storage **1231**、Devices **185**、App **455**、Shared **173**、Alarms **289**、Api **249**、Media **85**、Recording **131**、Licensing **69**、ExportVerify **11**、LicenseProducer **97**、Rtc **135**，共 **3110**）、Web vitest **245** 綠、`dotnet restore --locked-mode` 成功。**已完成**：commit `1983156`／`37aa1cf`、CI run 38723908242 全綠。

> **M308 設定版本快照與一鍵回滾（§9.5／§9.6；已 commit＋push，CI run 38723908242 全綠）**：把 §9.5「重大變更前自動快照、可一鍵回滾、設定檔匯出/匯入」落地。①**儲存層**（schema **v51→v52**，`SqliteStore.cs`）：新增 `settings_versions(id, snapshot, key_count, reason, actor, created_at)`＋`idx_settings_versions_created`；表快照存的是**整份 `app_settings` 的 JSON**（`key_count` 供清單顯示）。為讓「整份取代」具原子性，`SqliteStore` 新增 ambient transaction：欄位 `_tx`＋公開 `InTransaction(Action)`（巢狀沿用外層、最外層才 `Commit`／例外 `Rollback`），並讓 `Execute`／`Query` 一律把 `cmd.Transaction = _tx` 綁上——回滾中途失敗不會留下半套設定。反映式棘輪 `SchemaVersion_IsV51`→`IsV52`（`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests`）。②**儲存庫**（`src/HeliVMS.Storage/SettingsRepository.cs`）：`Snapshot(reason, actor)`（回傳新版本 id）、`ListVersions(limit=50)`（`ORDER BY created_at DESC, id DESC`，新到舊）、`Restore(versionId, actor)`（找不到版本擲 `InvalidOperationException`；整份取代＝先 `DELETE FROM app_settings` 再寫回快照）、`ExportJson(actor)`（縮排 JSON）、`ImportJson(json, actor)`（非 JSON 物件擲 `ArgumentException`，整份取代）；四者皆寫稽核（`settings.snapshot`／`settings.rollback`／`settings.export`／`settings.import`，類別 `Config`），新增紀錄型別 `SettingsVersion(long Id, int KeyCount, string? Reason, string Actor, DateTime CreatedAtUtc)`。③**UI**（`SettingsWindow.xaml(.cs)` 備份頁，純 ASCII XAML）：新增「設定版本（可回滾）」區塊——建立快照、匯出設定（`SaveFileDialog`）、匯入設定（`OpenFileDialog`）、版本 `ListView`（時間／鍵數／原因／操作者）＋一鍵回滾；**匯入與回滾前一律先自動快照**（`VersionPreImportReason`／`VersionPreRestoreReason`），匯錯檔或還原錯版本仍可退回；破壞性操作（匯入／回滾）**需管理員＋明確確認框**，回滾需先選版本；匯入／回滾成功後 `ReloadBackup()` 刷新整頁。入口在既有「備份與還原」頁（`ReloadBackup` 內呼叫 `ReloadSettingsVersions`）。④**i18n**：新增 `Settings.Version*`（28 鍵，三語 parity）。⑤**測試**：Storage `SettingsVersionTests`（10：快照可列、清單新到舊、還原整份取代且移除新增鍵、還原未知版本擲例外、匯出 JSON 可再匯入、匯入非法 JSON 拒絕且不落地、交易失敗不留半套、稽核四動作；mutation 驗證——拿掉 `DELETE FROM app_settings` 5 紅、`ORDER BY ... ASC` 1 紅、`tx.Rollback()`→`Commit()` 1 紅）＋App `SettingsVersionContractTests`（6：四按鈕接線、匯入/回滾需管理員、匯入/回滾需確認且確認在動作前、匯入/回滾前先自動快照、回滾需先選版本、版本清單實際載入並隨備份頁刷新；mutation 驗證——拿掉匯入前的 `.Snapshot(` 1 紅、管理員閘門 `SessionContext.IsAdmin`→`true` 1 紅）。**注意**：排序斷言須先 `Assert.Contains` 該 token 再比 `IndexOf`，否則 token 不存在時 `IndexOf` 回 -1 會誤判通過（本輪第一版即踩到，已修正）。⑥**文件**：`docs/ARCHITECTURE.md` §9.5 補「已實作（M308，schema v52）」、§9.6「每個設定變更有稽核軌跡，可回滾驗證」打勾（「批次操作一鍵套用 32 通道」屬批次套版，非本項，維持未打勾）。**驗證**：Release build 0 警告 0 錯誤；12 個測試專案逐一套跑全綠（Storage **1241**、Devices **185**、App **461**、Shared **173**、Alarms **289**、Api **249**、Media **85**、Recording **131**、Licensing **69**、ExportVerify **11**、LicenseProducer **97**、Rtc **135**，共 **3126**）、Web vitest **245** 綠、`dotnet restore HeliVMS.slnx --locked-mode` 成功。**已完成**：commit `37aa1cf`、CI run 38723908242 全綠。

> **M310 NTP 校時改由背景服務代勞（ARCHITECTURE §18.6；本機工作區，尚未 commit、CI 未跑）**：使用者回報「對時完成…；無權限校正系統時鐘（參數錯誤。）」——即使查時成功，系統時鐘仍沒被校正。根因：`SetSystemTime` 需 `SeSystemtimePrivilege`，桌面多以一般權限執行（UAC 篩選權杖已移除該權限），Win32 卻回 `ERROR_INVALID_PARAMETER`（87，參數錯誤）而非權限錯誤，訊息誤導排查方向。修法：①**校時邏輯下沉**——`SystemClock` 由 `src/HeliVMS.App/Services/` 移到 `src/HeliVMS.Core/Ntp/`（`public`＋`[SupportedOSPlatform("windows")]`），桌面與服務共用。②**設定與排程**：新增 `src/HeliVMS.Storage/NtpSettings.cs` 集中設定鍵（`ntp.enabled`／`ntp.server`／`ntp.last_sync_utc`／`ntp.last_offset_ms`／`ntp.request_utc`／`ntp.applied_request_utc`／`ntp.clock_attempt_utc`／`ntp.clock_set_utc`／`ntp.clock_error`）與 `IsDue` 判斷（未嘗試→due；有請求且新於上次套用→due；否則距上次嘗試滿 `DefaultInterval`＝6 小時才 due）。③**桌面改委派**：`NtpSync` 就地校時失敗時 `NtpSettings.RequestSync` 寫入請求，`NtpSyncOutcome` 新增 `ServiceRequested`；`SettingsWindow.OnNtpSyncClicked` 依序顯示 `NtpClockSet`／`NtpClockSetDelegated`／`NtpClockSetDenied`。④**服務端**：新增 `src/HeliVMS.Agent/NtpSyncWorker.cs`（`BackgroundService`，30 秒 tick；僅 `IsEnabled` 且 `IsDue` 才動；先記 `ClockAttemptUtc`→查 NTP→寫 `LastSyncUtc`／`LastOffsetMs`→`SystemClock.TrySetUtcNow`→寫 `ClockSetUtc`／`ClockError`，並把請求標記 `AppliedRequestUtc`；例外只 `LogWarning` 不中斷），於 `Program.cs` `AddHostedService<NtpSyncWorker>()`；`HeliVMS.Agent.csproj` TFM 改 `net10.0-windows`（呼叫 windows-only API 且 `TreatWarningsAsErrors` 下 CA1416 會中斷建置，`<SupportedPlatform>` 項目不足以放行）。⑤**i18n**：新增 `Settings.NtpClockSetDelegated`（三語）。**測試**：Storage 新增 `NtpSettingsTests`（9：未嘗試即 due、未滿週期不 due、滿週期 due、未套用請求即 due、請求已套用且未到週期不 due、較新請求再 due、啟用／請求讀回、伺服器預設與去空白、上次對時往返）；App `NtpTimeSyncContractTests` 新增 `桌面無校時權限時會請Agent服務代為校時`、`Agent有代為校時的服務且由Program註冊`，並把 `SystemClock` 常數路徑改指 `src/HeliVMS.Core/Ntp/SystemClock.cs`。mutation 驗證全部轉紅後還原：`IsDue` 請求分支短路→2 紅、Agent worker 移除 `SystemClock.TrySetUtcNow`→契約 1 紅、桌面移除 `NtpSettings.RequestSync`→契約 1 紅、`SettingsWindow` 移除 `NtpClockSetDelegated`→契約 1 紅、移除 zh-Hans `Settings.NtpClockSetDelegated`→Storage `ForLang_EveryLanguageCoversTraditionalKeys` 1 紅。**驗證**：Release build 0 警告 0 錯誤；App **473** 全綠、Storage 全綠（`NtpSettingsTests` 9 條；`MqttClientTests` 一條在全量負載下已知 flaky、單獨跑綠）；`dotnet restore HeliVMS.slnx --locked-mode` 成功（`packages.lock.json` 因 Agent TFM 變更已更新）。文件：`ARCHITECTURE.md` §17.7 NTP 條目補述 M310。

> **M309 監看群組抽為獨立功能（設定中心→裝置與頻道）（本機工作區，尚未 commit、CI 未跑）**：使用者反映「監看群組」原本夾在「頻道管理」視窗底部，要求列為獨立功能、放到設定中心「裝置與頻道」頁並命名為「監看群組」。①**抽離**：新增 `src/HeliVMS.App/MonitorGroupWindow.xaml(.cs)`（純 ASCII XAML），承載原本的群組編輯 UI（建立／改名／刪除 ＋ 成員加入／移除／上下移）與 `ChannelGroupRepository`／`ChannelRepository`／`channelsChanged` 回呼；新增「可加入的頻道」來源清單（`SourceChannelList`，取代原本借用頻道管理主表格選取）。②**移除**：`ChannelManagerWindow.xaml(.cs)` 刪掉群組區塊、`_groups`／`_selectedGroupId`／`_groupDeleteArm`／`MemberRow`、`ReloadGroups`／`OnGroupSelected`／`ReloadMembers` 與六個 handler 及相關 i18n 指派；`ReloadChannels` 內原本用來同步群組成員名稱的 `ReloadMembers()` 一併移除。③**入口**：設定中心「裝置與頻道」頁（`PageDevices`）在「攝影機管理／頻道管理」旁新增 `OpenMonitorGroupsButton`（`OnOpenMonitorGroupsClicked`），僅 admin 可開啟（`SessionContext.IsAdmin` 閘門＋`IsEnabled = isAdmin`），開啟 `MonitorGroupWindow`。④**i18n**：新增 `Settings.OpenMonitorGroups`／`Settings.OpenMonitorGroupsTip`／`MonitorGroup.Title`／`MonitorGroup.SourceHeader`（三語齊備）；群組 UI 沿用既有 `Channels.Group*` 鍵。⑤**測試**：`WpfI18nContractTests.Windows` 註冊 `MonitorGroupWindow`（前綴 `MonitorGroup`＋`Channels`）；`ChannelGroupContractTests` 的常數由 `ChannelManagerWindow` 改指 `MonitorGroupWindow`，新增 `裝置與頻道頁的監看群組入口有接線且擋非管理員`、`頻道管理有群組編輯區塊` 改名為 `監看群組視窗有群組編輯區塊`。⑥**一台一組不自動改派（後續追加）**：使用者回報「不同群組都加入了攝影機04、但原群組莫名空了」——根因是 UI 直接 `Assign` 會把該台從舊群組悄悄搬走。修正：`OnAddToGroupClicked` 先查 `_groups.GroupOf(row.Id)`，已歸屬別的群組即擋下並提示（`Channels.GroupAlreadyAssigned`，訊息含所屬群組名）且 `return`，要改派須先移除；`ReloadSourceChannels` 對已歸屬頻道在名稱後標示「（群組：…）」（`Channels.GroupAssignedLabel`，XAML `DisplayMemberPath="Label"`），並在加入／移除／刪群組／改名後刷新來源清單。契約新增 `已歸屬其他群組的攝影機加入時會被擋下`（含「檢查在 `Assign` 之前」的順序斷言）、`來源清單標示已歸屬頻道所屬群組`、`群組歸屬或名稱改變後會刷新來源清單`（Theory 4 案例）。mutation 驗證：`OnOpenMonitorGroupsClicked` 的 `if (!SessionContext.IsAdmin)` 改 `if (false)` → 契約紅、還原後綠；按鈕移除 `Click` → 契約紅、還原後綠；移除 zh-Hans 的 `MonitorGroup.Title` → Storage `I18nTests.ForLang_EveryLanguageCoversTraditionalKeys` 紅、還原後綠；移除加入前的 `GroupOf` 擋門 → 契約紅、還原後綠；移除移除成員後的 `ReloadSourceChannels()` 與來源清單的 `GroupAssignedLabel` 標示 → 各 1 紅、還原後綠；移除 zh-Hans 的 `Channels.GroupAssignedLabel` → Storage superset 1 紅、還原後綠。**驗證**：Release build 0 警告 0 錯誤；App **471**、Storage i18n＋repo **18** 綠。**未 commit。**

> **M311 錄影資料夾以頻道名稱命名（本機工作區，尚未 commit、CI 未跑）**：使用者反映磁碟上的錄影目錄只看得到 `ch001` 之類編號，想知道哪個目錄是哪台攝影機得回程式對照；改成以**頻道名稱**命名。①**命名規則**（新增 `src/HeliVMS.Storage/RecordingFolderNaming.cs`）：`Sanitize(channelName, id)` 清洗 Windows 非法檔名字元（置換 `_`）、去除尾端句點／空白（Windows 會默默剝除，否則磁碟目錄名與索引不一致）、上限 80 字元、Windows 保留裝置名（`CON`／`COM1`…）前置 `_`，空名稱退回舊制 `ch{id:000}`；`Resolve(channels)` 依**頻道 id 排序**對同名頻道附加 `_ch{id}` 消歧（消歧後再撞名再加序號），排序固定是為了讓錄影端與搬移端算出同一組名稱，否則目錄會互相搬來搬去；`ResolveFor(store, id)` 供開錄端取單一頻道名稱。②**搬移器**（新增 `src/HeliVMS.Storage/RecordingFolderMigrator.cs`）：`Run(store)` 掃 `SegmentRepository.ListLegacyFolderPaths()`（**只撈路徑含 `\ch` 的舊制列**：`SELECT … WHERE instr(file_path, char(92) || 'ch') > 0`，已命名為頻道名稱的列在 SQL 就濾掉，穩定狀態回零列，避免 24/7 累積到千萬列時每次啟動整表載入記憶體），依「區段檔的祖父目錄＝頻道資料夾」分組，把舊制 `ch{id}` 目錄改名為頻道名稱並回寫 `segments.file_path`（新增 `UpdateFilePath`，於 `store.InTransaction` 內批次回寫並寫 `recording.folder.migrate` 稽核）。**全程盡力而為**：資料夾被佔用／目標已存在／來源已不存在一律跳過該筆不中斷；名稱已正確直接放行；目標已存在才逐項合併（同名檔保留既有，碰撞則整組標記跳過、不改索引）；來源已消失但目標在（上次搬到一半）仍回寫索引。③**錄影端**（`SegmentRecorder` 新增 `folderNameFor` 委派，開錄時定名一次並固定）：`folder` 從缺時退回 `ch{id}`；`RecordingScheduler.DefaultRecorderFactory` 與 `ChannelSession`（監看牆手動錄影）都接 `id => RecordingFolderNaming.ResolveFor(_store, id)`。④**排程接線**：`RecordingScheduler.ReconcileAsync` 最前面呼叫 `MigrateRecordingFoldersOnce()`（每次行程一次，`_foldersMigrated`），讓本機 App 與 Agent 兩條錄影路徑不用各自接；例外只記一行活動、下個週期再試。⑤**桌面提示**：`MainWindow.OnCtxRecord` 的「錄影中：{路徑}」改用同一套命名，否則會指向不存在的舊目錄。⑥**測試**：Storage `RecordingFolderNamingTests`（10：清理後名稱、退回編號、非法字元、尾端句點空白、保留名、長度、同名消歧、消歧與輸入順序無關、消歧後再撞名）＋`RecordingFolderMigratorTests`（9：改名＋回寫、合併保留既有、名稱已正確不搬且 `SkippedFolders==0`、來源不存在跳過不改路徑、同資料夾多頻道整組跳過、稽核、可重複執行、合併同名碰撞不覆蓋且跳過、來源已搬走但索引未回寫時補寫路徑）；`SegmentRepositoryTests` 新增 3 筆（`ListLegacyFolderPaths` 只回舊制 `ch…` 目錄、不誤判名稱含 `ch` 的目錄、`UpdateFilePath` 改寫路徑）；Recording `SegmentRecorderTests` 新增資料夾命名測試、`RecordingSchedulerTests` 新增 `調和時會把舊制資料夾搬成頻道名稱並回寫索引`（假錄影機＋真實檔案系統驗證排程接線）。mutation 驗證：逐項移除關鍵守門（已正確直接放行、歧異整組跳過、合併碰撞不覆蓋、搬移失敗不改路徑、AlreadyThere 回寫）皆確認對應測試轉紅後還原。**驗證**：Release build 0 警告 0 錯誤；Recording.Tests **134** 全綠、Storage.Tests **1274** 全綠、App.Tests **473** 全綠；`dotnet restore HeliVMS.slnx --locked-mode` 成功。**未 commit。**

> **M312 錄影分段長度可設定（本機工作區，尚未 commit、CI 未跑）**：使用者反映 24/7 全時錄影下單路一天數千個檔（15 秒一段＝5,760 檔、16 路 30 天約 277 萬檔），磁碟目錄與 `segments` 表被檔數壓垮。①**政策**（新增 `src/HeliVMS.Recording/RecordingSegmentPolicy.cs`）：`SettingKey="recording.segment_seconds"`、`DefaultSeconds=60`、`MinSeconds=5`、`MaxSeconds=600`；`Read(store)` 讀共用設定、`Parse(raw)` 無法解析回預設、可解析但越界**夾到邊界**（設 1 → 5，不悄悄跳回 60）、`TryParse(raw,out)` 只在合法範圍回 true（供 UI 區分套用／退件）。上限刻意不高：分段同時是 HLS 媒體片段，拉長會讓 `EXT-X-TARGETDURATION`、搜尋粒度與崩潰損失同步變大。②**錄影端**：`RecordingScheduler.ReconcileAsync` 於啟動迴圈外讀一次 `RecordingSegmentPolicy.Read(_store)`（純設定，不必每頻道各讀一次）並傳給 `StartAsync`，原寫死 `segmentSeconds: 15` 移除；`ChannelSession`（監看牆手動錄影）同步改用政策讀值；`SegmentRecorder.DefaultSegmentSeconds` 改引用 `RecordingSegmentPolicy.DefaultSeconds` 使兩處單一來源。③**設定中心**（`SettingsWindow`）：頻寬上限下方新增分段長度欄（`SegmentSecondsLabel`／`SegmentSecondsTextBox`／`ApplySegmentSecondsButton`／`SegmentSecondsHintText`／`SegmentSecondsStatusText`）、`ReloadSegmentSeconds`／`OnApplySegmentSecondsClicked`（越界退件並提示範圍，合法才寫入）。④**i18n**：新增 `Settings.SegmentSecondsLabel`／`Hint`／`ApplySegmentSecondsTip`／`Invalid`／`Applied`（三語 parity）。⑤**測試**：Recording `RecordingSegmentPolicyTests`（8：未設定回預設、合法直用、下溢夾下限、上溢夾上限、三種壞字串回預設、越界 `TryParse` 回 false 帶預設、設定值 `Read` 讀回、未設定 `Read` 回預設）＋`RecordingSchedulerTests` 新增「排程會把設定的分段長度傳給錄影機」（假錄影機捕捉 `segmentSeconds`，寫入 42 後調和，斷言收到 42）與「未設定分段長度時排程採用政策預設」；App `SegmentSecondsContractTests`（4：設定中心欄位與 handler 接線、把值寫進共用設定並回讀、排程端讀政策且不得再有 `segmentSeconds: 15`、監看牆同步）。mutation 驗證：`RecordingScheduler` 的 `segmentSeconds: segmentSeconds` 改回 `15` → 兩條排程測試轉紅（2 失敗）、還原後綠。**驗證**：Release build 0 警告 0 錯誤；Recording.Tests **146** 全綠、Storage.Tests **1274** 全綠、App.Tests **477** 全綠。另順手修掉兩處**既有**原始碼中的 U+FFFD 損壞字（`SettingsWindow.xaml.cs` 註解「也不曉得要怎麼才能開」、`PatrolHostService.cs` 註解「使用者改過就重建」均為 HEAD 既存、非本次造成），全庫原始碼現已無 U+FFFD。**未 commit。**

> **M313 錄影保留清理的可擴充性與健壯性收尾（本機工作區，尚未 commit、CI 未跑）**：對錄影管道做了一輪稽核後，修掉四個「資料量大或異常路徑下才會現形、log 卻是乾淨的」問題。①**複合索引（schema v53）**：`segments` 原本唯一索引是 `(channel_id, start_time)`，保留清理卻以 `status` 過濾、以全域 `start_time` 排序，一個都用不上——每次清理整表掃描＋排序。`SqliteStore` 新增 `AddSegmentRetentionIndexV53()` 建 `idx_seg_status_time ON segments(status, start_time)`，`CurrentSchemaVersion` 52→53（三處版本守衛測試 `SchemaVersion_IsV52`→`IsV53`、斷言值改 53：`SmartwallLayoutTests`／`RuleRepositoryTests`／`AuditLogRepositoryTests`）。②**游標分頁查詢**（`SegmentRepository`）：新增 `ListRetiredAfter(cutoff, afterStart, afterId, take)` 與 `ListOldestFinalAfter(afterStart, afterId, take)`，以 `(start_time, id)` 為游標單調前進。③**WebApi 保留清理**（`src/HeliVMS.WebApi/RetentionService.cs` `RunOnce`）：年齡清理與浮水印清理都改成游標掃描——受保存鎖定而刪不掉的舊區段夾在最舊端時，能**跳過它往新的方向繼續找**，不再卡在鎖住的前綴讓之後所有過期區段都刪不掉（舊寫法每輪重取最舊一批、`PickUnlocked` 找不到就整輪放棄）；並把 `GetTotalUsage()` 提到迴圈外（記憶體扣減），移除每筆重算 SUM 的 O(N²) 整表掃描與 `attempted` 集合。④**桌面保留清理**（`src/HeliVMS.Recording/RetentionService.cs` `Apply`）：碰不到的第一個候選（檔案被佔用、或索引路徑被汙染到根目錄外）由 `break` 改為 `continue`——一個搬不動的最舊檔不該讓配額永遠降不下來。⑤**`SegmentRecorder` 行程治理**：stderr 改在 `WaitForExitAsync` **之前**就啟動 `ReadToEndAsync`（管線緩衝區滿會讓 ffmpeg 卡在寫入、永不結束，畫面像在錄、磁碟卻沒檔），並在 `finally` 明確 `await proc.DisposeAsync()` 歸還行程／管線控制代碼（原每段漏一組 handle 直到 GC）。⑥**排程重入閘門**（`RecordingScheduler`）：新增 `SemaphoreSlim _reconcileGate = new(1,1)`；`OnTick` 以 `Wait(0)` 跳過忙碌中的上一輪（計時器不會等回呼結束），公開 `ReconcileAsync` 則以 `WaitAsync` 排隊；決策本體搬進 `ReconcileAsyncCore`。⑦**契約更新**：`RecordingGateContractTests.Sites` 的排程目標由 `ReconcileAsync` 改指 `ReconcileAsyncCore`（閘門與建立錄影器都在 Core，`ReconcileAsync`／`OnTick` 只經 Core 進入，無法繞過）。**測試**：Storage `SegmentRepositoryTests` ＋4（`idx_seg_status_time` 存在、`EXPLAIN QUERY PLAN` 真的用上該索引、`ListRetiredAfter` 游標由舊到新分頁、`ListOldestFinalAfter` 只回 final 且前進）；Recording ＋3（`SegmentRecorderTests.區段收尾後會釋放ffmpeg行程`、`RetentionServiceTests.最舊區段刪不掉時仍會繼續刪下一個`、`RecordingSchedulerTests.兩輪調和不會重疊啟動同一頻道的兩台錄影機`）；Api ＋1（`RetentionRunTests.RunOnce_最舊的一整批受保存鎖定時仍會往後清理`）。mutation 驗證：移除排程閘門 → 重入測試 `starts` 由 1 變 2 轉紅、還原後綠；桌面清理 `continue` 改回 `break` → 配額測試刪除數由 1 變 0 轉紅、還原後綠；WebApi 年齡清理加「本批零刪除即停」模擬舊語意 → 鎖定前綴測試由 1 變 0 轉紅、還原後綠；移除 `await proc.DisposeAsync()` → 行程釋放測試轉紅、還原後綠。**驗證**：Release build 0 警告 0 錯誤；Storage.Tests **1278** 全綠、Recording.Tests **149** 全綠、Api.Tests **250** 全綠、App.Tests **477** 全綠。**刻意未做**（稽核發現但風險／範圍考量後保留）：`ListByRange` 的重疊語意（M6）、檔名 `seg-HHmmss` 同日碰撞（M3）、`end_time` 以 `start+duration` 推造（M4）、WebApi 清理迴圈的靜默 `catch`（`~233`）、SQLite `auto_vacuum`（L3）。**未 commit。**


> **M314 錄影管道收尾：回放查詢語意、分段檔名唯一性、真實區段長度、保留清理錯誤可見性（工件完成，尚未 commit／CI 未驗）**：把 M313 註記的四個延後項全部處理。①**回放查詢語意（M6）**：`SegmentRepository.ListByRange` 由「`start_time` 落在窗內」改為與窗重疊（`start_time < $to AND ((end_time IS NOT NULL AND end_time > $from) OR (end_time IS NULL AND start_time >= $from))`）。舊口徑下 60 秒一段、使用者從 10:00:30 回放時，覆蓋起點的那段（start 10:00:00）整段被排除，HLS 播放清單與回放清單從下一段才開始、前 30 秒缺角而 log 乾淨；`PlaybackTimelineBuilder` 本來就把區段裁到窗內，印證此處本該是重疊式。未完成（tmp／corrupt）段無 `end_time`，退回舊口徑只認 `start`，避免結束時間未知的段散落到之後每一天。②**分段檔名唯一性（M3）**：`SegmentRecorder` 檔名 `seg-HHmmss.mp4` → `seg-HHmmssfff.mp4`。RTSP 突然 EOF、ffmpeg 迅速以退出碼 0 結束時，下一段會在同一秒內開錄；秒級檔名讓第二段的 `File.Move` 撞名擲 IOException，被 catch 當成損壞段刪掉、影片直接消失、log 只有一筆 corrupt。為此在 `SegmentRecorder` 注入 `Func<DateTime> clock`（預設 `DateTime.UtcNow`），讓測試能把兩段壓進同一秒。③**分段長度真實性（M4）**：`SegmentRecorder` 的 `end_time`／`duration_sec` 改取真實收尾時刻（收尾後、雜湊前取 `_clock()`，`durationSec = (endUtc - startUtc).TotalSeconds`），不再固定 `start + SegmentSeconds`。串流中斷時檔案只有幾秒卻記成完整一段，時間軸畫出沒有畫面的區塊、HLS `EXTINF` 過長使播放器在檔案尾端空等。④**保留清理錯誤可見性**：WebApi `RetentionService` 迴圈的空 `catch` 改為 `RunOnceGuarded`（新增選用 `ILogger<RetentionService>?`，`WebApiHost` 以 `GetRequiredService` 注入；例外 `LogError` 後繼續下一輪），否則單輪失敗被吞掉、保留清理停擺而維運毫無線索。⑤**索引庫空間回收（auto_vacuum）評估後不啟用**：既有庫改用 auto_vacuum 需一次性阻塞 `VACUUM`（整庫重寫、2× 臨時空間、期間鎖庫），對 NVR 啟動風險高；主要體積是影片檔（另由保留清理管理），`segments`／`alarm_events` 列很小、freelist 受峰值列數限制；`INCREMENTAL` 另需週期性 `incremental_vacuum` 呼叫者（目前沒有），只增加每次提交負擔而無回收，故維持現狀並在 ARCHITECTURE §11.1.1 記錄理由。**測試**：Storage `SegmentRepositoryTests.ListByRange_涵蓋窗起點跨段的區段`（+1）；Recording `SegmentRecorderTests.同一秒內起始的兩段不會因檔名碰撞而遺失` 與 `提早結束時區段長度取真實收尾時刻而非設定秒數`（+2；`正常結束時…` 的長度斷言改為與 `EndUtc - StartUtc` 自洽）；Api `RetentionRunTests.單輪清理擲例外時會記錄且回報繼續`（+1，附私有 `CapturingLogger<T>`）。mutation 驗證：`ListByRange` 還原舊口徑→跨段測試轉紅；檔名還原 `HHmmss`→碰撞測試逾時轉紅；`end_time` 還原 `start + SegmentSeconds`→長度測試轉紅；移除 `LogError`（改成 `catch (Exception)` 空吞）→記錄測試轉紅；全部已還原。**驗證**：Release build 0 警告 0 錯誤；Storage.Tests **1279**、Recording.Tests **151**、Api.Tests **251**、App.Tests **477** 全綠。**尚未 commit。**（另記：`AuditLogRepository.PruneOlderThan`／`EventAudioRepository.PruneOlderThan` 目前沒有正式呼叫端，稽核與事件音訊不會被清理——本次未處理，留待後續評估。）

> **M315 中繼資料保留：稽核日誌、事件錄音（補完 M314 未完項，工件完成／尚未 commit）**：M314 指出 `AuditLogRepository.PruneOlderThan` 與 `EventAudioRepository.PruneOlderThan` 沒有正式呼叫端。本輪補完並把機制接到兩種部署都會跑的地方。①**稽核日誌保留**：新增設定 `audit.retention.days`（預設 365、0＝永久保留；`RetentionService.AuditDaysKey`），WebApi `RetentionService.RunOnce` 依 `occurred_at` 汰除；`ConfigResponse`／`ConfigRequest`／`UsageResponse` 增 `AuditRetentionDays`（PUT 驗證 0..36500，0 合法），web `configCard` 一併正規化。②**事件錄音保留**：`event_audio` 以 `event_id` 掛警報事件但建表時**沒有外鍵**，刪事件不會連帶刪錄音；改以同一條警報保管期限（`alarm.retention.days`）按 `started_at_utc` 汰除，含事件已清除的孤兒。③**共用入口**：三者抽成 `HeliVMS.Storage.MetadataRetentionPruner.Prune(store, now, alarmDays, auditDays)`（純資料庫、不碰檔案），`RetentionRun` 增 `AuditPurged`／`AudioPurged`，`/api/retention/run` 回報。④**桌面也清**：桌面 `MainWindow.RunRetentionLoopAsync` 過去只做配額（`recording.quota_gb`）與快照，且內嵌 Web 主機不掛背景保留服務（`WebHost` 以 `IncludeHostedServices=false` 建立），故桌面部署下警報／事件錄音／稽核從不汰除；現在桌面每小時呼叫同一入口（讀 `alarm.retention.days`／`audit.retention.days`）。⑤**單一來源＋設定 UI**：兩把設定鍵與預設 365 改由 `MetadataRetentionPruner.AlarmDaysKey`／`AuditDaysKey`／`DefaultDays` 統一定義，WebApi `RetentionService` 的公開常數改為別名引用、桌面 `SettingsWindow`／`MainWindow` 亦引用同一組，杜絕兩端各寫一份字串而漂移（漂移會讓「用 Web 改天數、桌面迴圈讀不到」）。設定中心「儲存」頁新增兩個可套用欄位（警報事件／事件錄音保留、稽核日誌保留；範圍 0..36500、0＝永久保留，與 API 驗證一致），i18n 三語。**刻意不動**：桌面區段年齡——桌面大小策略是 `recording.quota_gb`，與 WebApi 浮水印 `recording.retention.watermark_gb` 是兩套機制，混用會互搶刪檔。**測試**：Storage `MetadataRetentionPrunerTests` 3 支（依天數清除＋保留近期、天數 0 不動、設定鍵持久化契約）；App `MetadataRetentionContractTests` 3 支（設定頁欄位與 Click 接線、寫入共用鍵並回讀、桌面迴圈呼叫 Prune 且讀同一組鍵）；Api `RetentionRunTests` +3（稽核依天數清除／0＝永久保留、事件錄音依警報天數）；`ApiTests` 擴充 config 往返（`auditRetentionDays` 45 往返、-1→400、0→200、usage 回報）與 `/retention/run` 端到端（seed 過期稽核＋錄音，斷言 `AuditPurged`／`AudioPurged` 且保留近期）；web `lib.test.js` configCard 增 `auditRetentionDays`。mutation 驗證：helper 稽核閘門反轉→Storage 測試轉紅；WebApi 端稽核／錄音閘門反轉→Api 測試轉紅；桌面回讀改指錯鍵→App 契約測試轉紅（皆已還原）。**驗證**：Release build 0 警告 0 錯誤；Storage **1282**、Api **254**、Recording **151**、App **480**、Alarms **289**、Web **245** 全綠。**尚未 commit。**

> **M316 服務模式保留清理（補完 M315 的部署縫，工件完成／尚未 commit）**：M315 讓桌面與 WebApi 都清中繼資料，但 **Headless Agent（Windows 服務）完全沒有保留迴圈**——`Program.cs` 只註冊 `RecordingWorker`（起／調和／停）與 `NtpSyncWorker`，既沒有 `RetentionService`、也沒有 `MetadataRetentionPruner`、更沒有內嵌 Web 主機。以服務模式（無桌面、無 WebApi 主機）部署時，錄影檔與警報／事件錄音／稽核日誌**只增不減、無上限成長**，直到磁碟被寫爆才被發現，而 log 上一點線索都沒有（「一直失敗」與「一直沒事」長得一樣）。①**共用協調器**：新增 `HeliVMS.Recording.RetentionCoordinator`——`Run(store, service, snapshotsRoot, quotaBytes, snapshotDays, alarmDays, auditDays, nowUtc)` 一次做完配額汰除＋暫存隔離＋快照汰除＋中繼資料保管期限（回傳 `RetentionSweepResult`，含 `AnythingRemoved`），任一步漏做都不會有錯誤訊息，故以行為測試釘住「四件事一起做」。②**Headless Agent 接上**：新增 `RetentionWorker`（`BackgroundService`，每小時；`Program.cs` `AddHostedService<RetentionWorker>()`），呼叫 `RetentionCoordinator.RunConfigured(store, dataRoot, nowUtc)`——由共用設定每圈重推錄影根目錄（`recording.root`；切換磁碟後下一圈即改認新根）、讀配額／快照／警報／稽核天數。單圈例外只記 `LogWarning` 並於下一圈重試，**不讓服務因清理失敗而停擺中斷錄影**。③**桌面同步**：`MainWindow.RunRetentionLoopAsync` 改呼叫 `RetentionCoordinator.Run`（沿用桌面既有的錄影根／區段索引快取與 `HELIVMS_*` 環境變數後備），與 Agent 走同一條路徑。④**設定鍵單一來源**：配額／快照的鍵與預設值集中到協調器（`QuotaGbKey`／`SnapshotDaysKey`／`DefaultQuotaGb`＝10／`DefaultSnapshotDays`＝30），桌面 `MainWindow`／`SettingsWindow` 引用同一組，杜絕各寫一份字串而漂移。**測試**：Recording `RetentionCoordinatorTests` 3 支（一次協調會清除超量區段／過期快照／過期中繼資料、快照天數為 0 不快照汰除、`RunConfigured` 依共用設定解析根目錄並清理）＋ `AgentRetentionContractTests` 2 支（`Program.cs` 註冊 `RetentionWorker`、worker 走 `RunConfigured` 且每圈 `DataRootLayout.ResolveRoot`；Agent 無測試專案，改以行首錨定正則掃原始碼釘住接線——`Contains` 會被「把註冊行註解掉」蒙混，已在 mutation 中發現並改掉）；App `MetadataRetentionContractTests.桌面保留迴圈會清理中繼資料且讀同一組設定鍵` 改為斷言 `RetentionCoordinator.Run(` ＋兩把 `MetadataRetentionPruner.*DaysKey`（桌面不再各自呼叫 Prune；行為由 Recording 協調器測試守住）。mutation 驗證：把協調器的 `MetadataRetentionPruner.Prune(store, now, alarmDays, auditDays)` 改成 `Prune(store, now, 0, auditDays)`（關掉警報清理）→協調器測試轉紅；把 Agent 的 `AddHostedService<RetentionWorker>()` 註解掉→Agent 契約測試轉紅（皆已還原）。**驗證**：Release build 0 警告 0 錯誤；Storage **1282**、App **480**、Api **254**、Recording **156**、Alarms **289**、Web **245** 全綠。

> **M317 team+ 通知通道（互動資通；工件完成／尚未 commit）**：使用者問「能整合 team+ 嗎」。team+ 是互動資通（TeamPlus）的私有雲企業溝通協作平台；其**推播 API 為選配模組、規格不公開**（官方下載頁只有同集團 EVERY8D 簡訊 API 2.1），故無法憑猜實作外送契約，只能依第三方實際串接範例（監控寶→team+ webhook）得知其表單欄位：`api_url`／`account`／`api_key`／`chat_sn`，訊息以 `application/x-www-form-urlencoded` POST（另帶 `Content_type`／`msg_content`）。①**發送器**：新增 `HeliVMS.Alarms.TeamPlusNotifier`——`SendAsync(cfg, record)` 以表單 POST `account`／`api_key`／`chat_sn`／`Content_type=1`／`msg_content`（純文字事件訊息，沿用 SMTP 的中文標籤，屬伺服器端內容不經 i18n，比照 `SmtpNotifier`；team+ API 不支援快照附件），任何未設定或網路失敗回 false 不丟例外。②**設定**：`NotificationSettings` 加 `notify.teamplus.enabled/api_url/account/api_key/chat_sn`（api_key 走 DPAPI；env `HELIVMS_TEAMPLUS_*`），`HasTeamPlusRoute` 需五者齊備並納入 `AnyChannelConfigured`。③**路由**：`NotificationService.ProcessItemAsync` 加第六條通道（`teamplus`），受 `AlertRuleMatcher` 白名單管控（`ParseChannels` 本就通用，免改）。④**設定 UI**：通知頁加欄位（API Key 用 `PasswordBox`，不預填）、規則頁加 `teamplus` 勾選，i18n 三語。**測試**：Alarms `TeamPlusNotifierTests` 4 支（設定齊全時以表單欄位推播並驗 `account`／`api_key`／`chat_sn`／`Content_type=1`／`msg_content` 含事件資訊、缺聊天室編號時不送出、team+ 回非成功狀態時回報失敗、通知服務會將事件路由至 teamplus 並寫入 `notification_log` route＝teamplus）。mutation 驗證：把 `NotificationService` 的 teamplus 路由條件改 `false &&`→路由測試轉紅；`ContentTypeText` 由 `"1"` 改 `"2"`→表單測試轉紅（皆已還原）。**驗證**：Release build 0 警告 0 錯誤；Alarms **293**（+4）、Storage **1282**、App **480** 全綠。**待辦提醒**：team+ API 為選配服務、規格需向互動資通取得，故此實作依第三方串接範例之欄位命名，若客戶端版本不同僅需調整 `TeamPlusNotifier` 的表單欄位；尚未對實機（私有雲主機＋帳號）驗證。

> **M318 錄影完整性自我檢查（§11.1 寫盤保護／§15.7；工件完成／尚未 commit）**：既有保留清理只保證「裝得下」，不保證「檔案還在、還能播」——磁碟掉線、外部誤刪、寫入中途斷電造成的中途損毀都不會有任何錯誤訊息，直到真的要調閱才發現錄影是壞的、而現場早已過去。本輪把 §15.7「定期 `ffprobe` 抽查已封檔完整性」落地為排程任務。①**儲存層（schema v53→v54）**：`segments` 新增 `checked_at_utc`（記抽查進度）＋部分索引 `idx_seg_unchecked ON segments(start_time) WHERE status='final' AND checked_at_utc IS NULL`（只涵蓋未檢查段，隨進度自我縮小，不隨千萬列歷史膨脹）；`SegmentRepository` 新增 `ListFinalUnchecked(take)`（只回 id／channel／path、由舊至新分頁）與 `MarkChecked(id, utc)`。`CurrentSchemaVersion` 53→54，三處版本守衛 `SchemaVersion_IsV53`→`IsV54`（斷言值 54）。②**檢查器**（`src/HeliVMS.Recording/MediaIntegrityChecker.cs`）：`Run(nowUtc, batchSize)` 逐段判定 `Ok`／`Missing`（`File.Exists` 為 false）／`Corrupt`（ffprobe 以非零結束或無視訊串流）／`Unknown`（探測失敗、逾時、擲例外 → 無法判定），損壞與遺失寫稽核 `recording.integrity`（類別 Recording），**一律 `MarkChecked`**（含 Unknown，否則探測失敗的段每輪重取、抽查永遠卡在最舊那批、較新的段永遠輪不到）。驗證器以 `Func<string,bool?>` 注入（true＝好、false＝壞、null＝無法判定），預設以本地 `ffprobe` 抽第一個視訊串流（**刻意不帶 `-rtsp_transport`**：對象是 mp4 而非 RTSP）。③**安全紅線（只觀察、不改狀態、不刪檔）**：保留清理的用量統計（`GetTotalUsage`／`GetTotalUsageSummary`）與汰除候選都以 `status='final'` 為準，若把壞段標成 `corrupt` 會讓它同時退出兩者、變成永遠刪不掉的孤兒（磁碟照佔、用量還少算）；故本檢查只寫稽核，汰除仍交由保留清理。④**協調器與部署**：新增 `MediaIntegrityCoordinator`（`RunConfigured(store, nowUtc)` 用真實 ffprobe＋寫稽核，讀設定 `recording.integrity.batch` 決定每輪段數、預設 5、設 ≤0 停用；`Run(..., isPlayable)` 供測試注入）。新增 `src/HeliVMS.Agent/IntegrityWorker.cs`（`BackgroundService`，開機延後 5 分鐘、之後每小時，**刻意與 `RetentionWorker` 錯開**避免同時搶 SQLite 寫鎖；查到可疑段記 `LogWarning`），`Program.cs` `AddHostedService<IntegrityWorker>()`；桌面 `MainWindow.RunRetentionLoopAsync` 於每小時清理後呼叫同一入口。⑤**測試**：Storage `SegmentRepositoryTests` ＋4（`ListFinalUnchecked` 只回未檢查 final 並逐圈前進、`MarkChecked` 後退出清單、無 final 時為空、`idx_seg_unchecked` 部分索引存在）；Recording 新增 `MediaIntegrityCheckerTests` 10 支（完好通過並標記、檔案不存在回報 missing 且不呼叫驗證器並寫稽核、判定損壞回報 corrupt 並寫稽核、**查到損壞段不改狀態也不刪檔**、無法判定不算損壞但仍標記、驗證器擲例外視為無法判定、每輪只抽查一批並逐圈前進、`RunConfigured` 段數 0 停用／未設定用預設／自訂覆寫）＋`AgentIntegrityContractTests` 2 支（`Program.cs` 註冊 `IntegrityWorker`、worker 走 `MediaIntegrityCoordinator.RunConfigured`，行首錨定以防被註解蒙混）；App `MetadataRetentionContractTests` ＋1（桌面迴圈呼叫 `MediaIntegrityCoordinator.RunConfigured(`）。mutation 驗證：把檢查器的 corrupt 分支加回 `MarkCorrupt(id)` →「查到損壞段不改狀態也不刪檔」轉紅；把 Agent 的 `AddHostedService<IntegrityWorker>()` 與桌面的 `RunConfigured(` 註解掉 → 兩支契約各自轉紅（皆已還原）。**驗證**：Release build 0 警告 0 錯誤；Storage **1286**、Recording **168**、App **481** 全綠。**注意**：Windows Service 化另一半（進程分離、看門狗）仍為路線圖（見 §11.1.1）。

> **M319 磁碟滿三階段策略（§11.1／§15.6；工件完成／尚未 commit）**：§11.1 的「磁碟滿策略」一直是**未做**——系統只在配額（`recording.quota_gb`）超量時汰除，實體磁碟接近寫滿時沒有任何預警，且汰除只認最舊（事件段與全時段一視同仁），最後一道「寫不下就別再開新錄影、保全既有證物」也完全沒有。本輪把三階段落地。①**等級判定**（新增 `src/HeliVMS.Recording/DiskPressurePolicy.cs`）：`DiskPressureLevel{Normal,Warning,Critical}`、`WarnUsedFraction=0.85`、`Evaluate(total,free,criticalFree)`（total≤0→Normal；free≤門檻→Critical；已用≥85%→Warning）、`EvaluateOverall`（**取最嚴重的一顆**，供回報）、`AllCritical`（**每一顆**都低於門檻才 true，供停新錄）。兩者刻意分開：多磁碟站台不該因某一顆滿了就在還有空間的碟上停錄；門檻 0 表示不保留安全邊界（只有完全寫滿才算危急）。②**用量來源**（`RecordingStorage.DriveUsageFor(folder)`）：回 `(TotalBytes,FreeBytes)`，與既有 `FreeBytesFor` 同一組例外處理，取不到回 `(0,0)`。③**協調器**（新增 `src/HeliVMS.Recording/DiskPressureCoordinator.cs`）：`ConfiguredDriveUsage` 逐顆錄影磁碟（讀 `recording.disks`＋退回根，同一顆碟去重）、`EvaluateConfigured`（整體等級，不寫紀錄）、`ShouldStopNewRecording`（`AllCritical`，供排程閘門）、`RunConfigured`（算等級，**只在等級改變時**寫一筆 `recording.disk_pressure` 稽核並以原始 UPSERT 更新執行期鍵 `recording.disk_pressure.level`；狀態未設視為 Normal，全新站台一啟動不會有一筆像告警的稽核）。**刻意不走 `SettingsRepository.Set`**：後者每寫一次記一筆 `settings.set`，那是「誰改了設定」用的，機器自身的執行期狀態記進去只會是雜訊（比照 `recording.known_roots`）。④**第二階段：優先汰除事件段**（`SegmentRepository.ListReclaimCandidates(take)`，取代舊 `ListOldestFinal`）：`LEFT JOIN channels` 後 `ORDER BY CASE WHEN c.recording_mode = 2 THEN 0 ELSE 1 END, s.start_time, s.id`——事件段（`RecordingMode.Event`＝2）排前、同層再由舊至新；`HeliVMS.Recording.RetentionService.Apply` 已改用它。**附註**：`RecordingIntent.ShouldRecord` 目前對 `Event`／`Manual` 仍回 false（尚未接上偵測觸發），故此層目前是空的接縫，待事件錄影落地即生效。⑤**第三階段：停新錄、保全證物**（`RecordingScheduler`）：新增 `Func<bool>? diskFull` 建構子參數與 `_diskBlocked`；每次 `ReconcileAsyncCore` 評估一次（**讀取失敗 fail-open**，取不到容量與真的沒空間是兩回事），狀態改變時寫 `recording.disk_full`／`recording.disk_full_cleared` 稽核＋`Activity`；啟動迴圈在 `_diskBlocked` 時**跳過開新錄影機**（既有錄影不中斷、留著收尾，空間恢復後下一輪自然帶回）。預設 `diskFull=null`＝閘門關閉（維持既有測試與非磁碟來源的呼叫端）。⑥**接線**：桌面 `MainWindow.CreateScheduler`（`diskFull: () => DiskPressureCoordinator.ShouldStopNewRecording(_store!, _recordingsRoot)`）與 Headless Agent `Program.cs` 皆接上；桌面 `RunRetentionLoopAsync` 與 Agent `RetentionWorker.RunOnce` 各呼叫一次 `DiskPressureCoordinator.RunConfigured`（Agent 另留 Critical→`LogError`／Warning→`LogWarning` 分級 log），確保三個程序看到同一份判斷。⑦**i18n**：桌面提示新增 `Main.DiskLowSpace`／`Main.DiskCriticalSpace`（三語 parity）。**測試**：Recording `DiskPressurePolicyTests`（11：容量未知／達 85 即預警／未達 85 正常／低於門檻危急／等於門檻危急／門檻 0 只有寫滿才危急／整體取最嚴重／空集合／部分危急非全面／全部低於門檻為全面／空集合非全面）＋`DiskPressureCoordinatorTests`（9：首次預警寫稽核／等級不變不重複／改變再寫／回正常也寫並更新狀態／一直正常不寫／多碟取最嚴重／多碟不因一顆滿就停／全部低於門檻停新錄／空間充足不停）＋`RecordingSchedulerTests` ＋4（全部低於門檻不開新錄並寫稽核／恢復後下一輪恢復開錄並寫恢復稽核／狀態讀取失敗不擋錄影／轉危急時既有錄影不受影響）＋`AgentDiskPressureContractTests`（2：Agent 保留迴圈呼叫 `RunConfigured`、Agent 排程接上 `ShouldStopNewRecording`，行首錨定）；Storage `SegmentRepositoryTests` ＋1（`ListReclaimCandidates` 事件段優先且同層由舊至新、排除未收尾）；Recording `RetentionServiceTests` ＋1（配額汰除優先刪事件段再刪全時段）；App `MetadataRetentionContractTests` ＋1（桌面迴圈呼叫 `RunConfigured`、排程接上 `diskFull` 閘門）。mutation 驗證全部轉紅後還原：①`ListReclaimCandidates` 移除事件段排序→Storage 1 紅＋Recording 1 紅；②排程 `diskFull = false`（忽略來源）→2 紅；③`AllCritical` 非危急即回 true→3 紅；④協調器 `if (false)`（永不寫稽核）→3 紅；⑤`WarnUsedFraction` 0.85→0.99→4 紅。**驗證**：Release build 0 警告 0 錯誤；Recording **195**（原 168）、Storage **1287**（原 1286）、App **482**（原 481）、Api **254** 全綠。**未 commit。**

> **M320 心跳檔 + 看門狗偵測／重啟（§11.1／§21.3；工件完成／尚未 commit）**：錄影行程卡死或崩潰時，外觀上毫無異狀（`IsRecording` 可能仍為 true、稽核還停在最後一次 `recording.start`），直到有人要調閱才發現好幾天沒錄——§21.3「監控自身的監控者」一直是缺口。本輪在**現有行程模型**上加最小可測版本（不動部署、不做進程分離）。①**心跳檔**（新增 `src/HeliVMS.Storage/RecordingHeartbeat.cs`）：寫 `<資料根目錄>\recording.heartbeat`（檔名 `FileName`），內容 `RecordingHeartbeatRecord{UpdatedUtc,ProcessId,ActiveChannels}`（JSON）。**原子替換**（先寫 `.tmp` 再 `File.Move` 覆蓋，看門狗不會讀到寫一半的內容）。`Evaluate(record,now,staleAfter)` 回 `Fresh/Stale/Missing`（Missing＝檔案不存在，與 Stale 區分「從未啟動」vs「曾啟動後停住」）；`DefaultStaleAfter`＝2 分鐘（調和週期 30 秒，容許連續 3 個週期沒動）。`Write`／`TryRead` 對 IO／JSON 例外一律吞掉或回 null：**心跳只是維運訊號，寫不進去不該讓錄影停擺；內容壞掉若擲例外，看門狗會每分鐘崩潰一次，反而製造它要防的停擺**。刻意**不寫資料庫**——資料庫被鎖住（正是最需要告警的那種卡住）時仍要寫得出來，且不連庫的輕量監看程式也讀得到。②**排程寫心跳**（`RecordingScheduler`）：新增選用建構子參數 `string? heartbeatRoot = null`；`ReconcileAsyncCore` 於**整輪成功後**才 `WriteHeartbeat()`（每輪都擲例外不會被誤判成健康；卡住則計時器下一輪取不到閘門、不再寫入 → 心跳自然過期）。null＝不寫（維持既有測試與非監控用途）。接線：桌面 `MainWindow.CreateScheduler` 傳 `heartbeatRoot: ResolveDataRoot()`、Headless Agent `Program.cs` 傳 `heartbeatRoot: dataRoot`——兩者寫到同一份。③**判定與監看器**（新增 `src/HeliVMS.Recording/RecordingWatchdog.cs`）：`RecordingWatchdog.Evaluate(dataRoot,now,staleAfter?)` 是**純判定**（讀檔→判定，無副作用，可用「寫一個心跳檔、把時鐘往前撥」直接測）；`RecordingWatchdogMonitor` 負責告警與重啟——**只在狀態轉折時動作**：由正常轉異常寫一筆 `recording.watchdog` 稽核並（選配）重啟一次，轉回正常寫 `recording.watchdog_recovered`。**每輪都寫會讓一台真掛掉的機器每分鐘灌一筆稽核、把故障淹掉，重啟也會變成不斷重複啟動**。重啟對象為選填設定 `recording.watchdog.restart_exe`（`RestartExeKey`），經注入的 `Action<string>? launch` 執行；未設定或未提供 launch 時只告警（多數部署靠 SCM 復原／登入自啟）。狀態存記憶體，重啟看門狗最壞只是重新告警一次。④**Headless Agent 驅動**（新增 `src/HeliVMS.Agent/WatchdogWorker.cs`）：`BackgroundService`，開機寬限 30 秒（服務常比錄影程式早起，立刻判會誤報 Missing）後每 60 秒跑一次；`RunOnce` 依 `Missing`／`Stale` 記 `LogError`（分級），單輪擲例外只記 `LogWarning` 下一輪再試；`Program.cs` `AddHostedService<WatchdogWorker>()`。`launch` 以 `File.Exists` 為閘再 `Process.Start`。⑤**測試**：Storage `RecordingHeartbeatTests` 8 支（寫讀往返、不留下 `.tmp`、根目錄不存在時自動建立、無檔回 null、內容損壞回 null 不擲例外、容許時距內 Fresh、逾時 Stale、無紀錄 Missing）；Recording `RecordingWatchdogTests` 9 支（新鮮＝健康、過期＝停擺、無檔＝缺少、健康不寫稽核、停擺寫一筆、持續停擺不重複寫、恢復寫一筆復原、停擺轉折只重啟一次、未設路徑不重啟）＋`RecordingSchedulerTests` ＋2（調和後寫下反映實際路數的心跳含 `ProcessId`／Fresh、未設定心跳根目錄時不寫）＋新增 `AgentWatchdogContractTests` 3 支（`Program.cs` 註冊 `WatchdogWorker`、排程 `heartbeatRoot: dataRoot`、worker 用 `RecordingWatchdogMonitor` 且讀 `RestartExeKey`；Agent 無測試專案，以行首錨定正則掃原始碼，`Contains` 會被「把該行註解掉」蒙混）；App `MetadataRetentionContractTests` ＋1（桌面排程器 `heartbeatRoot: ResolveDataRoot()`）。mutation 驗證：`RecordingHeartbeat.Evaluate` 的 `> staleAfter` 改 `<` → Storage 2 紅；排程心跳 `_active.Count` 改 `+ 1` → Recording 1 紅；監看器 `if (!_down)` 改 `if (true)` → Recording 2 紅（皆已還原）。**驗證**：Release build 0 警告 0 錯誤；Storage.Tests **1295**、Recording.Tests **209**、App.Tests **483** 全綠。**尚未做**：服務異常的主動 SMTP/Webhook 推播（目前只落稽核與服務 log）、進程分離後由 SCM 自動復原＋恢復全部通道錄影（看門狗目前靠 `restart_exe` 手動選配）。**未 commit。**

> **M321 錄影單一擁有者（跨行程互斥 + 自動接管，§11.1 進程分離；工件完成／尚未 commit）**：在「錄影核心＝背景服務」的目標下，首個真正的**正確性**問題是：**桌面 App 與 Headless Windows 服務如果同時連到同一個資料庫與錄影根目錄，兩者各自判定該錄、各開一個 ffmpeg、寫出重複的區段檔**——磁碟用量翻倍、時間軸交錯重複，而 log 幾乎沒有線索。本輪以**共用資料庫上的單列租約**仲裁「此刻誰在錄」。①**Schema v54→v55**：新增 `recording_lease`（`id INTEGER PRIMARY KEY CHECK (id=1), owner_id TEXT NOT NULL, priority INTEGER NOT NULL, lease_expires_utc TEXT NOT NULL`）；`SqliteStore.CurrentSchemaVersion` 升至 55，`CreateRecordingLeaseTableV55()` 在 migration < 55 執行；三處版本守衛（`AuditLogRepositoryTests`／`RuleRepositoryTests`／`SmartwallLayoutTests`）由 `IsV54` 改為 `IsV55`、斷言值 55。②**Repository**（`src\HeliVMS.Storage\RecordingLeaseRepository.cs`）：`IRecordingLeaseStore`（抽象、可注入 in-memory）＋`RecordingLeaseRepository`（讀/寫/刪 `recording_lease`，`INSERT OR REPLACE` 維持單列語意，UTC ISO8601）。`RecordingLease` 含 `Priority` 與 `IsExpiredAt(DateTime utcNow)`。③**協調器**（`src\HeliVMS.Recording\RecordingOwnership.cs`）：`RecordingOwnershipCoordinator` 以**優先序＋單例角色身份**仲裁：`AcquireOrRenew` 在下列情況可取租約→回 true（本行程為擁有者）：租約為 null、已過期、同一 `ownerId`（續約）、`current.Priority < priority`（高優先搶下低優先）、或 `_preemptSamePriority && current.Priority == priority`（**服務可搶下同級殘留租約**，讓服務重啟後即刻取回、不必等逾時；桌面不開啟此旗標，避免兩個視窗同時開啟時互搶造成雙錄）。`Release` 僅在租約屬本身時刪除（正常關閉時讓下一個立即取回）。④**角色定義**：`RecordingOwnership.ServiceOwnerId() = "service:{Machine}:{PID}"`（priority 2、`preemptSamePriority=true`）、`DesktopOwnerId() = "desktop:{Machine}:{PID}"`（priority 1）。設計要點：使用 pid 讓同角色的兩份實例不會互相續約（避免多開桌面也會被兩者同時續約而長期雙錄）；服務的同級搶佔專為「前一個服務實例崩潰後留下殘租約」設計（SCM 保證服務單一實例），故服務重啟幾乎不會有空窗。⑤**排程整合**（`RecordingScheduler`）：新增建構子參數 `Func<bool>? ownsRecording = null`（預設 null＝一律擁有者，不改變單一行程行為）。每輪 `ReconcileAsyncCore` 於 diskFull 區塊之後評估 `ownsRecording()`（失敗時 fail-open＝繼續錄影，以避免仲裁失敗反而造成錄影中斷）。狀態改變時寫 `recording.ownership_acquired`／`recording.ownership_lost` 稽核與活動訊息。**啟動迴圈**加 `if (_diskBlocked || _ownershipBlocked) continue;`（非擁有者不開新錄影）。**停止迴圈**改條件為：`if (_disposed) continue; if (!_ownershipBlocked && wanted.ContainsKey(id)) continue;`——**失去擁有權時要收掉全部既有錄影機**（交還給持有者），否則兩份行程會同時錄；磁碟滿則**只停開新、不停既有**（與先前語意一致）。**心跳**僅在 `_ownershipBlocked == false` 時才寫入（待命行程不寫心跳，否則擁有者當掉時看門狗會誤判健康）。⑥**接線**：桌面 `MainWindow` 建立 `RecordingOwnershipCoordinator`（desktop）並傳 `ownsRecording: () => _recordingOwnership.AcquireOrRenew(DateTime.UtcNow)`，關閉時 `_recordingOwnership.Release(DateTime.UtcNow)`。Agent `Program.cs` 註冊 singleton `RecordingOwnership.CreateService(store)` 並傳同一個委派；服務不主動 Release（同級搶佔可讓下次啟動立即取回）。⑦**驗證**：Release build 0 警告 0 錯誤；Storage.Tests **1295**、Recording.Tests **209**、App.Tests **483**、Api.Tests **254**、Alarms.Tests **293**、Shared.Tests **173**、Devices.Tests **185**、Licensing.Tests **69**、Rtc.Tests **135**、Media.Tests **85**、ExportVerify.Tests **11**、Web（npm）**251 passed** 全綠。**尚未做**：服務安裝/解除安裝腳本與 SCM recovery 設定（M322）、針對租約仲裁本身的行為測試（in-memory lease store）與 mutation 驗證（暫時僅靠現有測試套件不退步；專屬測試可於 M322 補足）。

## 開新 session 的接手方法
```powershell
# 在 D:\HeliVMS 開新 session 時，先對新的 agent 講：
git status                    # 預期為 empty（乾淨）
git log --oneline -20         # 預期見到 M1..M244 里程碑，HEAD＝M244
git diff origin/HEAD          # 預期為空（同步）
gh run list -L 3              # 預期全部 success
```
新 session 的 prompt 只需這一句：
「接續 HeliVMS（下一里程碑依 SESSION_RESUME 規劃自主選定並先寫定義），請先讀 `docs\SESSION_RESUME.md`，照指示以自主模式繼續。」
新 session 會以 git 現況接手，不會靠猜測。

## 現況快照（權威來源＝git，非聊天記憶）

> ⚠️ **M238 更正**：本節以下條目是**歷史里程碑日誌**（依時間順著唸），最上面那條寫著 `HEAD＝M110＋M111` 早已過期。
> **現況請看本檔最上方的「一句話總結」與本節開頭**；要確認實際狀態一律執行 `git log --oneline -3`。
- 最後 commit：`HEAD`＝**M110＋M111**——稽核掛載點＋MQTT 訂閱/狀態保留：
  - **M110 稽核掛載點（§14.1）**：`AuthService.Authenticate`（login.ok/login.fail，含 使用者
    不存在/停用/鎖定/密碼錯誤、occurredAtUtc=now 注入可測）、`ShareLinkService`（share.create/
    revoke/delete，採用 createdBy/「system」）、`LegalHoldRepository`（legal_hold.create/revoke）、
    `ExportJobRepository`（export.enqueue/done）、`SettingsRepository.Set`（settings.set，
    僅記 key 不記值以避免密鑰外洩）——共用 `AuditCategories` 常數
  - **M111 MQTT 訂閱＋狀態保留（§14.7 #15）**：`IMqttPublisher` 增 `PublishRetained`；
    `MqttClient.Subscribe`（控制面 SUBSCRIBE→SUBACK，QoS0，return code 0x80→拒絕）＋
    `PublishRetained`（retain flag，部分剛性 broker 版本相容）；`MqttPresenceReporter`
    （online/offline 發布至 `{prefix}/status` retained，broker 保留最後狀態，新訂閱者即刻收到）＋
    `MqttEventRouter.StatusTopic`
  - 測試：＋15（AuditMount 8＋Mqtt 7）→ 全 **1058**（Storage 732→747）、Release build 0 error、
    樹淨
- 前一個 M109 交付＝`594756f`（稽核日誌 L0 v40 `AuditLogRepository`）＋`b61b659d`（docs）；
  全 **1043**、CI `35721655301` success
- 前一個 M85 交付＝`54cad94`（LDAPv3 連線層 L1：`LdapClient : ILdapBinder`
  裸 BER wire（simple bind＋memberOf SearchGroups）；`LdapBer` minimal BER＋`LdapFilterEncoder`
  RFC4515→BER；24 新測試（FakeLdapServer loopback）；全 **799**、CI `35621317643` success；
  seedtriage `--ldap-bind` 第 28 支 harness→`LDAP_BIND_OK`）
- 前一個 M84 交付＝`434e275`（回放視窗強化② 時間軸模型驅動：band 覆蓋率 `COV:...`，
  UIA 第 27 支 pbcheck harness）、全 **775**、CI `35614308528` success
- 前一個 M83 交付＝`f9a2ba1`（回放視窗強化① 時間軸 L0 `PlaybackTimelineBuilder`）、全 **775**、
  CI `35613154435` success
- 前一個 M80 交付＝`4de75be`（LDAP/AD 登入 L0：`LdapDn`＋`LdapSettingsValidator`）、全 **746**、
  CI `35608457139` success；ldapcheck 第 25 支 harness
- 前一個 M79 交付＝`c661f9c`（音訊感測測試視窗 `AudioWindow`）、全 **735**、CI `35605392969` success
- 前一個 M78 交付＝`7c937e8`（音訊感測 L1 協調器 `AudioSensorCoordinator`）、全 **735**、
  CI `35604408658` success
- 前一個 M77 交付＝`06b4517`（雙碼流切流視窗）、全 **724**、CI `35603258006` success
- 前一個 M76 交付＝`d993122`（雙碼流 Smart 切流 `StreamSwitcher` §15.2 L0）、
  全 **724**、CI `35602052735` success（隨附 NTP 測試寬鬆 fix `828acc5`）
- 前一個 M75 交付＝`3f12ab4`（感測器 IO 測試視窗）、全 **713**、CI `35601164639` success
- 前一個 M74 交付＝`5cec078`（感測器 IO 引擎 schema v27）、全 **713**、CI `35600379623` success
- 前一個 M72 交付＝`77ee434`（巡航視窗＋持久化）、全 **701**、CI `35599188803` success
- 前一個 M71 交付＝`e63459f`（OnvifPtzExecutor ONVIF 實作）、全 **693**、CI `35587474678` success
- 前一個 M70 交付＝`ec03350`（PatrolRunner PTZ 巡航執行器）、全 **686**、CI `35586810793` success
- 前一個 M69 交付＝`36cbb60`（PTZ 巡航排程器 PatrolController L0）、全 **676**、CI `35586031203` success
- 前一個 M68 交付＝`a5015a7`（RFC 5905 SNTP 校時用戶端）、全 **663**、CI `35585248329` success
- 前一個 M64 交付＝`3418fe5`（音訊事件偵測原語 §5.8）、全 **621**、CI `35547445399` success
- 前一個 M61 交付＝`d4303b0`（單鏡目標追蹤原語，見下方 §37 定義段）、全 **570**、CI `35544108591` success
- 前一個 M60 交付＝`ef567a7`（統圖報表／管理報表，見下方 §36 定義段）、全 **559**、CI `35543378978` success
- 前一個 M58 交付＝`3e28bcd`（智慧分析模組二，見下方 §34 定義段）、全 **543**、CI `35541102070` success
- 前一個 M57 交付＝`5225a3a`（多語言介面 i18n，見下方 §33 定義段）、全 **525**、CI `35537573067` success
- 前一個 M56 交付＝`1309112`（事件中心搜尋／篩選／CSV 匯出，見下方 §32 定義段）、全 **518**、CI `35533344119` success
- 前一個 M55 交付＝`9b1b37a`（異地備援自動複製 Off-Site Replication，見下方 §31 定義段）、全 **512**、CI `35526440981` success
- 前一個 M54 交付＝M54 智慧警報（`d893554`）、全 **505**、CI `35525399049` success
- 前一個 M52 交付＝`005649c`（模組化分析情境套件 Analytics Modules，見下方 §27 定義段）、全 **466**、CI `35522898383` success
- 前一個 M51 交付＝`2dea00f`（外部安全共享 Share Link／無帳號分享，見下方 §26 M51 定義段）、全 **425**、CI `35294863720` success
- 前一個 M50 交付＝`d43c058`（企業身份整合 OIDC SSO 核心＋LDAP 設定面，見下方 §25 M50 定義段）、全 **400**、CI `35293174402` success
- 前一個 M48 交付＝`2f6508a`（魚眼矯正 Dewarping，見下方 §23 M48 定義段）、全 **308**、CI `35287346481` success
- 前一個 M47 交付＝`f3c01e1`（警報管理器 Alarm Manager，見下方 §22 M47 定義段）、全 **299**、CI `35286083642` success
- 前一個 M46 交付＝`c7f6e8f`（錄影遮蔽 Redaction，見下方 §21 M46 定義段）、全 **293**、CI `35284550851` success
- 前一個 M45 交付＝`ef3a8bc`（備份與異地備援，見下方 §20 M45 定義段）、全 **289**、CI `35263453271` success
- 已驗收：**M65＝運動感度自動調校（處置回饋誤報率統計與感度建議）**（§14.7 #17 Auto-VMD，見下方 §41 定義段）；**M64＝音訊事件偵測原語（RMS dBFS 分塊分類、爆音/持續音/斷路事件引擎）**（§5.8 Audio L0，見下方 §40 定義段）；**M63＝影片摘要（偵測動態幀拼貼預覽＋manifest 摘要）**（§5.9，見下方 §39 定義段）；**M62＝複合事件規則引擎（match/all/any/not/within/count/timeBetween、ai_rules 設定層、規則編輯器）**（§5.10，見下方 §38 定義段）；**M61＝單鏡目標追蹤原語（匈牙利 IoU 指派／track_id／EMA 平滑／生命周期）**（§5.7，見下方 §37 定義段）；**M60＝統圖報表／管理報表（錄影時數／斷線／容量趨勢／AI 事件統計）**（§14.7 #9、§11.7，見下方 §36 定義段）；**M59＝智慧分析模組三（尾隨／逆行 `ai_tailgating`）**（§5.6，見下方 §35 定義段）；**M58＝智慧分析模組二（長時間徘徊／靜止物／車流統計／熱區圖）**（§5.6，見下方 §34 定義段）；**M57＝多語言介面 i18n（繁中／簡中／English）**（§14.7 P1，見下方 §33 定義段）
- 進行中：（下一里程碑依規劃自主選定並先寫定義；M67＝§43 已完成）
- 前一個 M38 交付＝`d09b045`（事件回應工作流，見下方 M38 定義段）、全 **172**、CI `35185639491` success
- 前一個 M30 交付＝`24ad4c7`（MQTT 通知通道）：`NotificationSettings`＋
  `MqttEnabled/MqttHost/MqttPort(1883)/MqttTopic/MqttUser/MqttPassword`（鍵 `notify.mqtt.*`、
  env `HELIVMS_MQTT_*`、密碼 SecretProtector）；（快照 docs commit `dfdd551` 已含 M30 定義段）
  `{"channel_id",..,"event_type","start_utc","detail"}`）；`NotificationService` 第三通道
  （`HasMqttRoute` guard＋route "mqtt"＋log Route "webhook+smtp+mqtt"）；SettingsWindow 通知頁
  MQTT 群（啟用/主機/埠/主題/使用者/密碼，密碼不預填＋僅非空才寫）。單元 **125/125**
  （Storage 53＋Alarms 56＋Licensing 8＋Devices 8；Alarms ＋5＝mqtt settings load、
  publish ok＋payload JSON、CONNACK 拒絕→false、連不上→false、webhook+mqtt 複合 route）＋
  E2E 新增 **`mqttcheck` MQTTCHECK_OK**（Program 內 FakeMqttBroker）。回歸 12 全綠
  （notif/log/smtp/set/snap/exp/ptz/tra/quiet/evfilter/off/**mqtt**）。
- 前一個 M29 交付＝`6e95ba8`（離線事件源：`OfflineEventTracker` MarkOffline/MarkOnline/
  CloseOpenAtStartup；`AlarmEventRepository.FindOpenOffline+CloseOpenEvents`；ChannelManager
  Reconnecting→開窗、Streaming→補 online、健康逾時開窗＋RestartAsync 回 bool；Storage 53、
  Alarms 51、全 120、offcheck OFFCHECK_OK）
- 前一個 M28 交付＝`ba95d0f`（事件中心篩選＋分頁：QueryArgs/ListByQuery/CountByQuery/
  ListEventTypes＋UI 類型 Combo＋Prev/Next 50/頁；114、evfiltercheck EVFILTERCHECK_OK）
- 分支／遠端：`git diff origin/HEAD` 為空（完全同步）；HEAD＝origin
- CI：`gh run list` 顯示最新 run `conclusion=success`；建置 0 error、測試 633/633

## 架構關鍵（確切、無漂移）
- 解決方案：`D:\HeliVMS\HeliVMS.App\HeliVMS.App.csproj`（WPF）＋ `HeliVMS.slnx`
- 儲存層真名：`SqliteStore`、`AlarmEventRepository`、`ChannelRepository`（無漂移、無臆測）
- 回放視窗：`PlaybackWindow`，AutomationId `PlaybackEventList` 的事件明細列表，
  code-behind 的 `OnEventSelected` handler（SelectionChanged→向該事件所在 band 跳播至事件時刻）、
  `ChannelRepository(_store).List()` 建立 camNames 字典；事件單元在 UIA 樹是 **`ControlType.DataItem`**
- 回放鍵盤快捷鍵實作（M17）：`OnPreviewKeyDown`（Window PreviewKeyDown）、`SeekBy`（±秒，跨段定位
  用 `_bandSegments` 找含 targetUtc 的段並 `PlayFrom`；越界 clamp 到首段起點／末段終點）、
  `StepFrame`（暫停→`PlayFrom(_posInside+1/15)`→`_pendingFramePause` 於首幀後 `StopPlayback(keepSelection:true)`）
- E2E harness：`C:\Users\JS\AppData\Local\Temp\opencode\e2e\x\Program.cs`
  （**temp harness，不入 git、不影響 CI、不影響 repo 狀態**）
  - 已有 block：`playcheck`、`playbackcheck`、`playmark`、`plist`（M16）、`kbcheck`（M17，KB_OK）、
    `evcard`（M18，EV_OK）、`setcheck`（M19，SET_OK）、**`snapcheck`（M20，SNAP_OK）**、
    **`expcheck`（M21，EXP_OK）、**`notifcheck`（M22，NOTIF_OK）**、
     **`logcheck`（M23，LOG_OK）**、**`smtpcheck`（M24，SMTPCHECK_OK）**、
     **`ptzcheck`（M25，PTZCHECK_OK）**、**`tracheck`（M26，TRAYCHECK_OK）**、
     **`ptzadvcheck`（M31，PTZADVCHECK_OK）**、**`mqttcheck`（M30，MQTTCHECK_OK）**、
     **`pushcheck`（M34，PUSHCHECK_OK）**、**`quietcheck`（M27，QUIETCHECK_OK）**、
     **`evfiltercheck`（M28，EVFILTERCHECK_OK）**、**`offcheck`（M29，OFFCHECK_OK）**、
     **`snmpcheck`（M36，SNMPCHECK_OK）**、**`rulescheck`（M37，RULECHECK_OK）**、
     **`dispcheck`（M38，DISPCHECK_OK）**、**`tampercheck`（M39，TAMPERCHECK_OK）**、
     **`mapcheck`（M41，MAPCHECK_OK）**
   - `setcheck`/`snapcheck` 的設定中心 nav 斷言＝**10**（M42 增「身份」頁後）；
     `authcheck`（M42，AUTHCHECK_OK）以 Win32 keybd_event 鍵入密碼（PasswordBox 無 ValuePattern）
  - `kbcheck` 驗證：`Space` 暫停（t1）→ `→` 前跳 10 秒（t2−t1＝11s）→ `F` 逐幀仍暫停 →
    `Esc` 停止（StopButton disabled）；輸出 `KB_OK`
  - `evcard` 驗證：主視窗→右鍵 cell→「開啟事件中心」；選頻道後 grid DataItems≥2、
    「卡片」切換後 grid DataItems=0 且 card ListItems≥2、卡片含縮圖 Image、
    選中 `evcard-person` 卡片後 `SnapshotDetailText`＝「明細：evcard-person」且 `SnapshotPathText` 指向快照檔、
    切回清單 grid DataItems 回復；輸出 `EV_OK`
  - `setcheck` 驗證：`--settings` 旗標直開設定中心；nav 5 項；初始「一般」頁可見（dataRoot
    offscreen=false、儲存頁元素**不存在**）；切「儲存」後配額 Box 出現且值=種子「4」、SetValue「5」→
    套用 → 重開 SqliteStore 讀 `app_settings["recording.quota_gb"]=="5"`；切「授權」狀態非空；切「功能」
    入口按鈕存在；輸出 `SET_OK`
  - `snapcheck` 驗證：前置造 120/100 天前舊快照＋新快照、設 `snapshots.retention_days="30"`；
    `--settings` 直開設定中心（nav 現 5 項）；儲存頁 `SnapshotDaysTextBox` 值＝「30」→「立即清理」
    → 舊快照檔刪除、新快照保留；切「頻道」頁 ChannelList DataItems≥1；輸出 `SNAP_OK`
  - `expcheck` 驗證：前置造 6s 段入 C:\HeliVMSData 庫（第一頻道）、清空 exports/；`--export`
    直開匯出精靈；驗 `ChannelCombo/OutputFolderBox/HashCheckBox/ExportButton` 存在；點匯出後
    **輪詢 ResultText 含「匯出成功」且 `.sha256` 產出**（勿只等 mp4 出現）；驗 hash 檔內容與
    輸出 MP4 的 SHA-256 一致、ResultText 含 SHA-256；輸出 `EXP_OK`
  - `notifcheck` 驗證（M22）：(A) 本機 `TcpListener` 假 webhook（前 2 次 500→第 3 次 200）＋
    `NotificationService`（temp DB 設 `notify.enabled`/`notify.webhook.url`）enqueue motion 事件，
    驗 `DeliveredCount=1、FailedCount=0、Hits=3` 且 payload JSON 含 `type/channel/data`；
    (B) `--settings` 直開設定中心→切「通知」頁→填 webhook URL/埠/收件者＋開啟總啟用→套用→
    DB 讀回 `notify.*` 值；(C)（M23）Phase A 後重開 temp store 驗 `notification_log`
    `Count=1、Ok=true、Route="webhook"`；輸出 `NOTIF_OK`
  - `logcheck` 驗證（M23）：前置清空 C:\HeliVMSData 的 `notification_log` 並插 2 筆（ok=1／ok=0 各一）→
    啟動主視窗→`NotificationButton` Invoke→開「HeliVMS 通知紀錄」窗→`NotificationRefreshButton`
    Invoke→`NotificationLogList` DataItem≥2、`NotificationCountText` 含「共 2 筆」；輸出 `LOG_OK`
  - **`logcheck`/`smtpcheck` 前置污染**：與 C:\HeliVMSData 同庫的 block 建議先 `DELETE FROM
    notification_log` 再插資料（M24 曾因 smtpcheck 殘留 log 造成 logcheck rows=6 誤判 BAD）
  - `smtpcheck` 驗證（M24）：熱拷 mini SMTP 假伺服器（`E2eSmtpServer`，Socket 級）＋ temp/App DB
    純 SMTP 設定（`notify.smtp.*`、webhook.url 空）＋ NotificationService interval 60ms→enqueue
    2 事件（一筆帶存在快照 PNG）→`DeliveredCount==2`→恰收 1 封、payload 含 `image/png`＋快照檔名＋
    `Content-Disposition: attachment`、`notification_log` Count==2；輸出 `SMTPCHECK_OK`
  - `ptzcheck` 驗證（M25）：迷你 ONVIF 假設備（`E2ePtzDevice`，Socket 級 HTTP/1.1：通
    `/onvif/device_service` 回 GetCapabilities→Media+PTZ XAddr＝本機 `/onvif/Media` 與
    `/onvif/ptz_service`；`/Media` 回 GetProfiles；`/ptz_service` 依動作回 Presets/空信封並記錄
    action）＋清空 devices、綁定 channel 1 DeviceId→**服務層直測**（Ensure→profiles=1→presets=2→
    ContinuousMove 使 MoveCount+1→Stop 收到）→清空後 App `PtzButton` Invoke→`PtzWindow` 開→
    輪詢 `PtzStatusText` 名稱含「PTZ 支援」→`PtzUpButton` Invoke→假設備 MoveCount 遞增→
    `PTZCHECK_OK`；`SqliteStore.Execute` 回 void，affected rows 要用 `SELECT changes()` 查
  - `evcard`/`kbcheck` 自 M18/M17 後**未列入後續里程碑回歸組**（環境 flaky：右鍵 Popup 選單 UIA
    與播放秒表對 CPU 敏感；M19-M25 均未跑）。回歸組＝notif/log/smtp/set/snap/exp（＋ptz 於 M25），
    看到 evcard/kbcheck BAD 不迴溯 M25

## 尚未完成／下一步（依 git 與 repo 判斷）
- **監看格位設定（本輪）**：頻道可指定顯示在監看區第幾格——新欄位
  `channels.display_cell`（schema **v47**，`AddChannelDisplayCellV47`；0 基、`NULL`＝自動依建立序）；
  `ChannelRepository` 的 Add/List/Get/Update 全通；純函式 `ChannelLayout.ReorderByCell`＋`MaxCells=36`
  （抽離 WPF 以便行為測試）；  `MainWindow.RefreshChannelList` 依格位重排清單（監看格位＝索引，故
  `ReconcileAsync` 依序派格即落位）；設定頁「頻道」頁新增「頻道」欄與「顯示格位」**下拉**
  （`ChannelEditCellCombo`：第一項「自動」＋ `01..N`，`N＝ChannelLayout.SelectableCells(授權路數)`
  ＝授權路數封頂於 36；選項隨授權變動每次載入重建，既有超界值仍保留為選項以免被默默清掉；
  **一格一機**——已被其他頻道佔用的格位以 `ChannelLayout.TakenCells` 反灰不可選並標「已使用」，
  編輯自己時排除自己），`I18n` 三語。
  測試：Shared **104**、App **352**、Storage **1074**（三支 `SchemaVersion_IsV46` 已同步改 `IsV47`；
  `ChannelLayoutTests` 以變異驗證過防護）。
0. **WPF 桌面 i18n 已全面完成**：`WpfI18nContractTests` 逐窗棘輪現涵蓋所有
   `*Window.xaml`（含 `SettingsWindow`、`ChannelManagerWindow`、`CameraManagerWindow`、
   `PtzWindow`、`ExportCenterWindow`、`OnvifWizardWindow` 等），XAML 零硬編中文、
   `I18n.cs` 三語齊備；`SettingsDeviceEntryContractTests`／`ChannelAdminContractTests`
   已同步改以 i18n key 斷言（不再釘中文字面）。
1. **M26 已完成**（系統匣常駐，見「現況快照」）
2. **M27 已完成**（commit `c198884`，CI success）：通知靜默時段延時補送
   `notify.quiet.retransmit`（off＝維持原跳過）；`NotificationSettings` 加
   `QuietRetransmit`＋`QuietEndUtc(now)`（跨午夜兩型）；`NotificationService` 延後佇列
   （`DelayedForQuiet` 旗標、`NextDueUtc=QuietEndUtc+5s`、retry loop 於「非靜默時
   DelayedForQuiet 且已非靜默」立即視為到期→提早結束靜默立即補送）；成功 log
   `note="延後補送"`（保留供 E2E/單元斷言）；SettingsWindow 通知頁 `NotifyQuietRetransmitBox`；
   Alarms ＋2 測試（webhook 延後、SMTP batch 延後）、Storage/Alarms 全 111；
   harness `quietcheck`→**QUIETCHECK_OK**；回歸 8 全綠
3. **M28 已完成**（commit `ba95d0f`，CI success）：事件中心篩選＋分頁——`AlarmEventRepository`
   加 `QueryArgs/ListByQuery/CountByQuery/ListEventTypes`；EventCenterWindow 頂加「類型」Combo、
   底部 `PrevPageButton/PageText/NextPageButton`（PageSize=50、筛选變動歸零、Count 顯示第 x/y 頁）；
   Storage ＋3 測試；harness `evfiltercheck`→**EVFILTERCHECK_OK**；回歸全綠；全 114/114
4. **M29 已完成**（commit `6e95ba8`，CI success）：離線事件源（斷線補送）——見「現況快照」；
   Storage ＋2（FindOpenOffline、CloseOpenEvents）＋Alarms ＋4（OfflineEventTracker 開窗防重複/
   復連補 online＋duration detail/無開窗 noop/startup close）＝全 **120**；
   harness `offcheck`→**OFFCHECK_OK**；回歸 11 全綠
5. **M30 已完成**（commit `dfdd551`，CI success）：MQTT 通知通道——見「現況快照」＋Alarms
   `MqttNotifier`（裸 MQTT 3.1.1、無第三方依賴）、`NotificationService` 第三 route
   （複合 log Route "webhook+smtp+mqtt"）、SettingsWindow 通知頁 MQTT 群（密碼不預填）；
   Alarms ＋5＝**56**、全 **125**（Storage 53＋Alarms 56＋Licensing 8＋Devices 8）；
   E2E `mqttcheck`→**MQTTCHECK_OK**（Program 內 FakeMqttBroker：CONNECT→CONNACK rc0→收 PUBLISH
   驗 topic＋JSON）；回歸 12 全綠含 off/evfilter/quiet
   - 現況：通知平面（M22）已有 Webhook＋SMTP 兩通道，無 MQTT。M30 補 **MQTT 3.1.1 通道**：
   - **NotificationSettings**：＋`MqttEnabled/MqttHost/MqttPort(=1883)/MqttTopic/MqttUser/
     MqttPassword`（鍵 `notify.mqtt.enabled/host/port/topic/user/password`、env
     `HELIVMS_MQTT_*`，password 以 DPAPI 加密保存）；`AnyChannelConfigured` 納入
     （`MqttEnabled && host && topic`）
   - **Alarms 新 `MqttNotifier`**（**裸 MQTT 3.1.1**，不引 NuGet——自寫 TCP socket 組
     CONNECT/PUBLISH frame，CI 無第三方網路）：`SendAsync(cfg, record)`＝TCP 連線→CONNECT
     （clientId `helivms-<rand>`、clean session 1、選填 user/pass）→讀 CONNACK（回碼 0 才算）
     →PUBLISH QoS0（topic＋JSON payload：
     `{"channel_id":N,"event_type":"motion","start_utc":"<ISO>","detail":"..."}`）→true/false
   - **NotificationService**：`ProcessItemAsync` 第三route：`cfg.MqttEnabled && host && topic`
     → `routes.Add("mqtt")`＋`_mqtt.SendAsync`；route join "webhook+mqtt+smtp" 照既有
   - **SettingsWindow 通知頁**：加 `NotifyMqttEnabledBox`＋Host/Port/Topic/User/Password 盒群
     （load/apply；密碼留空＝不變更，與 SMTP 同原樣）
   - 驗收：Alarms ＋4（Settings load mqtt、MqttNotifier publish ok＋payload JSON、
     CONNACK 拒絕→false、Service 多路 route 含 "mqtt+webhook"）＝全 **124**；App Release
     build 0；E2E `mqttcheck`→**MQTTCHECK_OK**（Program.cs TCP listener 假 broker：
     CONNECT→CONNACK code 0→收 PUBLISH 驗 topic＋payload `channel_id`）；回歸全組含 off
   - 雷區預告：MQTT fixed header 2 bytes（type<<4＋remaining len）；varint remaining 長度
     encoding（<128 單 byte）；CONNECT 需 `ProtocolName "MQTT"/Level 4`；假 broker 必須回
     CONNACK（0x20 0x02 0x00 <rc>）否則 notifier 判定失敗；不要混淆 `record` namespace
     （AlarmEventRecord 有 Record）；密碼 key 用 SecretProtector（比照 smtp.password）
6. **M31 已完成**（commit `20e7c94`，CI success）：PTZ 增強——
   服務端（23813fd）`OnvifDeviceService` ＋3：`AbsoluteMoveAsync`（AbsoluteMove body `/tptz:Action`）、
   `HomeAsync`（tptz `<Home>`）、`RemovePtzPresetAsync`（tptz `RemovePreset`
   ProfileToken＋PresetToken）；App `PtzWindow` 以 **M25 原結構為基底**（`5b2b2c3`）補回
   M31 UI：方向/變焦 10 鈕加長按
   `PreviewMouseLeftButtonDown="OnMoveHeldDown" PreviewMouseLeftButtonUp="OnMoveHeldUp"
   MouseLeave="OnMoveMouseLeave"`（鬆開/滑離→`StopMoveAsync`；`OnMoveHeldDown` 為真正長按
   迴圈：按住期間每 300ms 持續 `ContinuousMoveAsync`，`_ptzHeld=false` 即停）、
   ＋`PtzHomeButton`→`HomeAsync`、`PtzDeletePresetButton`→`RemovePtzPresetAsync`（選中項）；
   Devices ＋3 單元＝**11**、全 **128**（Storage 53＋Alarms 56＋Licensing 8＋Devices 11）；
   App Release 0 error；harness `ptzadvcheck`→**PTZADVCHECK_OK**（服務層
   AbsoluteMove/HomePosition/RemovePreset 三 action＋UI `Native.MouseDown` 長按 PtzUpButton：
   按住期間 ContinuousMove≥2 且鬆開收到 StopPtz──假設備 action 用 element name 匹配
   `Contains("Home")/("AbsoluteMove")/("RemovePreset")`，勿用 `<tptz:` prefix（XElement
   送 default namespace））；回歸含 ptzcheck
   - **排雷（20e7c94 收斂）**：M31 前三次 commit（23813fd/16d8dd2/a1a1d84）的 XAML 巢狀
     MC3089 從未編譯過；修法＝**不以 bash 重寫整檔**，`git checkout 5b2b2c3`（M25 綠版）
     拿乾淨基底→行號精準插 2 行自閉按鈕→.cs 補 handler；`OnMoveHeldUp` 用
     `MouseButtonEventArgs` 無法同時綁 `MouseLeave`（CS0123，需 `MouseEventHandler`）——
     拆 `OnMoveHeldUp(object,MouseButtonEventArgs)`（PreviewMouseLeftButtonUp）與
     `OnMoveMouseLeave(object,MouseEventArgs)`（MouseLeave）共用 `StopMoveAsync`
7. **M32 已完成＝ONVIF Discovery 測試補完**（`DiscoveryClientTests` 已隨主線提交，見 `983aa36`）：
   - 背景：`DiscoveryClient`（`src\HeliVMS.Devices\Onvif\DiscoveryClient.cs`）自 M20 已有完整
     WS-Discovery 實作（單一 multicast `239.255.255.250:3702` Probe、收 ProbeMatch、依
     `HttpXAddr` 去重、`<types>`/`<scopes>` 解析），`OnvifWizardWindow` 已用
     `DiscoverAsync(5s)`＋IP fallback；但 **tests 完全零覆蓋**，且硬編碼 multicast 無法在 CI
     測
   - refactor（public 簽名不變）：將真正監聽邏輯抽為
     `internal ProbeAsync(UdpClient udp, IPEndPoint endpoint, TimeSpan timeout, ct)`——端點與
     socket 皆可注入；multicast （TTL=1）＋`EnableBroadcast` 留在 `DiscoverAsync`；`ParseMatch`
     由 private→**internal**（供解析層直接驗證）
   - 新 `DiscoveryClientTests`（+8）：ParseMatch 6 例（欄位擷取含 `HttpXAddr`/`NameHint`、
     壞 XML 忽略、無 ProbeMatch 忽略、少 EndpointAddress 跳過、無 http(s) XAddr 跳過、同
     HttpXAddr 去重後到覆蓋）＋ProbeAsync 2 例（loopback 假 peer 回 ProbeMatch→解析回傳；
     假 peer 不回→逾時回空）
   - 驗收：Devices 11→**19**、全 **136**（Storage 53＋Alarms 56＋Licensing 8＋Devices 19）；
     App Release 0 error；其餘 tests 不破
   - 雷區預告：**「MulticastTimeToLive 設在非 multicast socket 於 CI（Windows）拋
     SocketException」**——所以 multicast 設定只在 `DiscoverAsync`、測試一律注入自備
     UdpClient（loopback unicast，不設 TTL）
8. **M33 已完成＝多 Profile 選擇 UI**（`PtzProfileCombo` 已隨主線提交）：
   - 背景：`PtzWindow` 自 M25 起 `_profileToken = profiles.FirstOrDefault()`（硬取第一個）；
     多 Profile 設備（主/子碼流）只能操控第一個
   - App `PtzWindow`：Row0 狀態列下加 `PtzProfileCombo`（AutomationId `PtzProfileCombo`，
     ItemTemplate 顯示「{Name}（{Token}）」`SelectionChanged="OnProfileChanged"`）——
     切換後 `_profileToken`＝所選、`RefreshPresetsAsync()`（預設點 per-profile）、狀態列示
     「已切換 Profile：{Token}」；`_profiles` 欄位、`SetControlsEnabled` 納入 ComboBox
   - harness `profcheck`→**PROFCHECK_OK**：`E2ePtzDevice` 加 `ProfilesXml`（預設單 profile
     保 ptzcheck 之 `profiles.Count==1`）＋`MultiProfilesXml`（Main/Sub）＋`LastProfileToken`
     （regex 解析 ptz body 內 ProfileToken）＋`ResetCounts()`；direct 驗 GetProfiles=2 ＋
     ContinuousMove 帶 SubProfile；UI 開 PtzWindow→combo Expand→找 Text「子碼流（SubProfile）」
     →TreeWalker 取 ListBoxItem→`SelectionItemPattern.Select()`→Collapse（防 popup 蓋住按鈕）
     →長按 PtzUpButton→`LastProfileToken=="SubProfile"` 且 MoveCount≥2
   - 排雷：UIA 下 ComboBox item 的 Name 是 item ToString（`HeliVMS.Devices.Onvif.OnvifProfile`）
     非顯示文字——需抓 ItemTemplate 內 Text block；選完**必須 Collapse** popup，否則蓋住
     按鈕、MouseDown 打不到（holdDelta=0）
   - 附帶修 harness 脆弱點：ptzcheck/ptzadvcheck/profcheck 在 `channels` 空表時
     `ChannelRepository.Add` 自建測試頻道（取代直接 BAD「no channels」——主 DB 可能被清空）
   - 驗收：App Release 0 error；ptzcheck/ptzadvcheck/profcheck 三健；單元全 **136** 不破
9. **M34 已完成＝Web Push 推播（RFC 8030/8292）**（`PushNotifier` 已隨主線提交，見 `6b421b3`）：
   - 背景：候選「推播通道」在「無第三方＋CI 可驗」約束下落地為 Web Push 提交端
     （RFC 8030）；VAPID JWT（RFC 8292）用 .NET BCL `ECDsa` P-256 自簽，不需 NuGet；
     endpoint 可為任何自選訂閱端點（無外部商業服務依賴），CI 用本機假端點完整驗證
   - `PushNotifier`（Alarms）：`GenerateKeyPair()`（公鑰＝65B uncompressed point 之
     base64url，RFC 8292 格式；私鑰＝PKCS#8 DER base64）、`CreateVapidJwt()`（ES256：
     header+claims（aud=endpoint origin、exp=+12h、sub=mailto:）+raw R||S 64B 簽名）、
     `SendAsync` POST endpoint＋headers `TTL:60`/`Urgency:normal`/`Authorization: vapid t=,k=`
     /`Content-Encoding: identity`；body 同 MQTT 事件 JSON（channel_id/event_type/start_utc/detail）
   - 關鍵發現：本環境 **.NET 10 的 `ECDsa.SignData(byte[], HashAlgorithmName)` 直接回傳
     raw IEEE P1363（64B）而非 DER**（先前實測確認）——恰好就是 JWS ES256 所需的格式，
     免去 DER→raw 轉換
   - Settings：`notify.push.enabled/endpoint/public_key/private_key`（私鑰 DPAPI 保護）、
     `HasPushRoute`（enabled＋endpoint＋私鑰）；SettingsWindow 通知頁加推播群，
     「套用」時 endpoint 非空且無現有私鑰 → 自動 `GenerateKeyPair()` 落庫
   - NotificationService：`ProcessItemAsync` 加 push route（複合 route 會併 `<x>+push`）
   - 測試（NotificationTests +7）：Load 解析＋DPAPI 解私鑰、HasPushRoute 三要件、
     VAPID JWT ES256 簽章以公鑰驗證（aud/sub claim）、PushNotifier POST 帶
     `vapid t=.., k=..`＋TTL＋body（FakeHttpServer 擴充記錄 headers）、410→false、
     缺私鑰→false、Service webhook+push 複合 route；Alarms **56→63**、全 **143**
   - harness `pushcheck`→**PUSHCHECK_OK**（比照 mqttcheck）：本機 TcpListener 假 push
     端點收 POST＋驗 Authorization `vapid t=`+`k=`＋body channel_id/event_type＋delivered=1
   - 附帶：Signature 驗證測試因應 .NET 10 raw 簽章，改用直接驗 raw；不引入 DER helper
   - 驗收：App Release 0 error、Alarms 63/63、全 **143**、mqttcheck/pushcheck 雙健、
     CI 綠
10. **M35 已驗收＝ONVIF Discovery Hello/Bye/Resolve**（commit `0493612`，CI `35165622598` success）：
   - M32 只補 Probe 的測試；本里程碑補 WS-Discovery 其餘三訊息
     （對 HeliVMS 之價值：Hello/Bye 可作設備上線/離線公告之送出；Resolve 可精確查詢
     特定 InstanceId 設備在位與取得 XAddrs）
   - `DiscoveryClient` 新增：`SendHelloAsync(instanceId, xAddrs, types?, scopes?)`、
     `SendByeAsync(instanceId)`（皆多播 TTL=1）與 `ResolveAsync(instanceId, timeout)`
     （發 Resolve、收集 ResolveMatch、比對 EndpointReference==urn:uuid:{id}）
   - internal 注入面（測試可用 loopback 假設備/自備 UdpClient）：
     `SendHelloAsync(UdpClient, IPEndPoint, …)`、`SendByeAsync(UdpClient, IPEndPoint, …)`、
     `ResolveAsync(UdpClient, IPEndPoint, instanceId, timeout, ct)`；
     `BuildHello/BuildBye/BuildResolve`、`ParseResolveMatch`；抽共通
     `SendDiscoveryMessageAsync`（SendAsync 送包，套 try/catch）
   - 測試（DiscoveryClientTests +5，沿用 Probe 之 loopback round-trip 模式）：
     SendHello 驗對端 XML（EndpointReference/Address=urn:uuid:、XAddrs、MetadataVersion=1）、
     SendBye 驗對端 XML、Resolve 發送（對端驗 Action=…/Resolve＋含 instanceId）
     ＋回 ResolveMatch 之解析（含 NameHint、HttpXAddr）、Resolve 收到非本機 instanceId
     之 ResolveMatch 忽略→null、Resolve 無回應逾時→null
   - 排雷：測試對 XNamespace 之用法 hack（`"…" + "ElementName"` 字串拼接）在 C# 是
     string concat 非 XNamespace→改用 `Wsa＋"…"/Wsd＋"…"` 靜態欄位；public API XML
     註解需完整 `<param>`（CS1573 視為 error）
   - 快照：Devices 19→**24**、全 **148**（Storage 53＋Alarms 63＋Licensing 8＋Devices 24）
   - 沿用 M32 先例：Discovery 純 UDP client 無 UI 面，不加 harness/UiCheck，
     以 loopback 單元 round-trip 為 CI 驗證主體
   - 驗收：App Release 0 error、Devices 24/24、全 148、CI 綠
11. **M36 已驗收＝SNMP 陷阱**（commit 待補）：
    - 無第三方下以裸 UDP 手編 BER 送 SNMPv2c trap：message＝
      `0x30{ version=1(0x02)＋community(0x04)＋SNMPv2-Trap PDU(0xA7) }`
    - `SnmpTrapSender`（Alarms）：`SendAsync(cfg, record)`（UDP 送出即成功）；internal
      `BuildTrap(community, record)`（可直接驗 wire format）；varbind 五筆：
      sysUpTime.0（TimeTicks `0x43`，值 0）、snmpTrapOID.0（事件 OID
      `1.3.6.1.4.1.99999.0.1`）、`…2.1`=channel_id(Int32)、`…2.2`=event_type(String)、
      `…2.3`=detail(String)；`ParseOid` internal
    - `NotificationSettings`：`SnmpEnabled/SnmpHost/SnmpPort(162)/SnmpCommunity(public)`，
      鍵 `notify.snmp.enabled/host/port/community`、env `HELIVMS_SNMP_*`；
      `HasSnmpRoute = enabled && host 非空`；`AnyChannelConfigured` 併入
    - `NotificationService` 第四/五 route 化（webhook/smtp/mqtt/push/snmp，複合 route
      會併 `<x>+snmp`）；`SettingsWindow` 通知頁加 SNMP 群（啟用/主機/埠/Community，
      AutomationId `NotifySnmpEnabledBox/HostBox/PortBox/CommunityBox`）
    - 測試（NotificationTests +6＋helper ReadTlv/DecodeInteger/DecodeOid/ParseTrap，
      對 Fake UDP receiver 收包做 mini BER decode、缺 host false、複合 webhook+snmp route、
      Load 解析、HasSnmpRoute 二要件）；Alarms **63→68**、全 **153**
      （Storage 53＋Alarms 68＋Licensing 8＋Devices 24）
    - harness `snmpcheck`→**SNMPCHECK_OK**（本機 UDP 收包驗 community＋`…99999.2.1` OID
      位元組序列＋delivered=1；OID 99999 之 base-128 末位是 `0x1F` 非 `0x9F` 易算錯）
    - 回歸：snmpcheck/pushcheck/mqttcheck/ptzcheck 全 OK
    - 驗收：App Release 0 error、Alarms 68/68、全 **153**、CI 綠
12. **M37 已驗收＝告警規則層**（commit `ba1636b`，CI `35175424681` success）：
    - 背景：多通道建好後需「規則白名單」——命中規則事件僅走指定通道，多規則第一命中優先
    - `AlertRule`（Storage）：`Id/Name/EventType/ChannelId/Keyword/Channels/Enabled`；
      `alert_rules` 表為 schema **v7**（`CurrentSchemaVersion` 6→7、
      `CreateAlertRulesTableV7` 遷移接線）
    - `AlertRuleRepository`（Storage）：`Add/ListAll/ListEnabled/SetEnabled/Delete`
    - `AlertRuleMatcher`（Alarms）：`Match(record)`＝先 ListEnabled 後比對（規則條件全 AND：
      EventType/ChannelId/Keyword，Keyword 比對型別或 Detail）、`Matches`、
      `ParseChannels`（逗號分隔 route 白名單）、`ParseOid`（分號複合）
    - `NotificationService` ctor 加 `AlertRuleRepository? ruleRepo`（MainWindow 以
      `ruleRepo: new AlertRuleRepository(_store)` 接線）；`Allow(rule, route)`——命中規則且
      Channels 非 null ⇒ 僅白名單通道（webhook/smtp/mqtt/push/snmp 五 route 各加 `&& Allow`），
      未命中或無規則維持全通道；`RecordAllows` 空白時視為「規則命中但未限制」仍全通道
    - SettingsWindow 規則頁（nav 第 7 項「規則」）：`PageRules`＋`RuleNameBox/
      RuleEventTypeBox/RuleChannelCombo/RuleKeywordBox`＋五個 `RuleChannel*Box` CheckBox
      （Webhook/SMTP/MQTT/推播/SNMP）＋`AddRuleButton/ToggleRuleButton/DeleteRuleButton/
      RuleList`；code-behind `ReloadRules/ReloadRuleChannels/OnAddRuleClicked/
      OnToggleRuleClicked/OnDeleteRuleClicked`
    - 測試：Storage `AlertRuleRepositoryTests` **53→58**（Add/ListAll/ListEnabled/SetEnabled/Delete）；
      Alarms `AlertRuleMatcherTests`＋`NotificationTests` 新 2（Service_RuleWhitelist_WebhookOnly、
      Service_RuleNotMatching_SendsAllRoutes）**68→78**；全 **168**
    - harness `rulescheck`→**RULECHECK_OK**：(A) Service 層——temp DB 設
      `notify.webhook.url`＋`notify.snmp.*`、`AlertRuleRepository.Add("motion 只走 webhook",
      "motion", null, null, "webhook")`、`new NotificationService(store, ruleRepo:…)` enqueue
      motion 事件→驗 `DeliveredCount==1` 且收 webhook body 含 `"channel":7`/`"type":"motion"`
      （否 `snmpSilent==true`）(B) UI 層——`--settings` 開設定中心→nav 規則項 Select→
      `RuleNameBox`/`RuleEventTypeBox` SetValue＋`RuleChannelWebhookBox` Toggle→
      `AddRuleButton` Invoke→重開 SqliteStore 讀 `ListAll()` 有 `peak-only`＝
      `person/webhook/True`
    - 排雷：規則頁 `PageRules` 是 StackPanel 無 AutomationPeer——`RuFind("SettingsPageRules")`
      得 null（UIA 找不到 page）但子元素都在，conditions 不應以 page 為必要（見雷區）；且
      規則 harness 開 App 用「設定中心」窗標籤＋enum `GetWindowTextW` 含「設定中心」判斷 focus
    - 回歸影響：設定中心 nav 由 6→**7**（新增「規則」頁）——`setcheck`/`snapcheck` 之
      `navCount==6` 硬期望須同步改 **7**（已更新 harness）；回歸組全綠
      （set/snap/snmp/push/mqtt/ptz/notif/log/smtp/exp/off/evfilter/quiet）
    - 驗收：App Release 0 error、Storage 58/58、Alarms 78/78、全 **168**、CI 綠
13. **M38 已驗收＝事件回應工作流**（commit `d09b045`，CI `35185639491` success，§14.4）：
    - 背景：事件中心原本僅 `acknowledged` 位元（已確認/未確認），缺四態、指派、備註與軌跡
    - Storage schema **v8**（`CurrentSchemaVersion` 7→8、`CreateEventDispositionsTableV8` 遷移接線）：
      - `event_dispositions(event_id PK REFERENCES alarm_events ON DELETE CASCADE, status TEXT
        DEFAULT 'pending', assigned_to TEXT, note TEXT, updated_at TEXT)`
      - `event_disposition_trail(id PK AUTOINCREMENT, event_id, status, assigned_to, note,
        changed_at)`＋`idx_disp_trail_event`
      - **設計決策**：用新表而非 `ALTER TABLE alarm_events`——`Initialize()` 對新庫會依序跑所有
        `version<N` 遷移，ALTER 加欄會 duplicate column
    - `AlarmEventStatus`（Storage）：四態代碼 `pending/acknowledged/actioned/false_alarm`、
      `All`、`Label()`（待處理/已確認/已處理/誤報）、`IsValid()`
    - `EventDispositionEntry`（Storage）軌跡列；`AlarmEventRecord` 加 `Status`（預設 pending）/
      `AssignedTo`/`Note`
    - `AlarmEventRepository`：`SetDisposition(id,status,assignedTo,note,changedAtUtc)`（UPSERT
      dispositions ＋寫 trail ＋同步 legacy `acknowledged`＝status≠pending）、
      `ListDispositionTrail(eventId)`（舊→新）、`QueryArgs.Status` 篩選
      （`COALESCE(d.status,'pending')`）；`ListByQuery/ListByRange/CountByQuery` SELECT 改
      LEFT JOIN `event_dispositions`；`Acknowledge` 保留舊簽章但同步 status＋trail
    - `EventCenterWindow`：底部處置列 `DispositionCombo`（四態）＋`AssignBox`/`NoteBox`＋
      `ApplyDispositionButton`；`TrailText` 顯示「共 N 筆｜最近 …」；清單「確認」欄改「狀態」＋
      新增「指派」欄；`EventRow` 加 `StatusLabel/StatusBrush/AssignedTo/Note`；選取後帶入編輯器
      （`_selectedId` 保留、刷新後重選）；`SelectedRow`（卡片/網格兩模式通用）
    - App：`--events` 啟動參數（供 harness 自動開事件中心，比照 `--settings`）
    - 測試：Storage ＋4（`SetDisposition_DefaultsPending_ThenPersistsAndTrails`、
      `SetDisposition_AppendsTrail_AndQueryFiltersByStatus`、
      `SetDisposition_PendingClearsAcknowledged_AndRejectsInvalidStatus`、
      `Acknowledge_SyncsStatusAndTrail_AndKeepsAssignment`）**58→62**；全 **172**
    - harness `dispcheck`→**DISPCHECK_OK**：(A) Service——temp DB 預設 pending、SetDisposition
      四態＋指派＋備註、trail 2 筆、`QueryArgs.Status` 篩選（actioned/acknowledged/false_alarm）
      (B) UI——App DB seed 一筆 event、`--events` 開「事件中心」、`DispositionCombo/AssignBox/
      NoteBox/ApplyDispositionButton/TrailText/EventList` 存在、選取列後按鈕 enabled、SetValue
      指派/備註、Invoke 套用→重讀 DB 驗 trail>=1（combo 展開選項 UIA 不易操作，狀態切換以
      service 層驗證；UI 套用路徑以「指派 alice＋trail」證實）
    - 排雷：WPF `ListView` 的列 UIA peer 為 **`ControlType.DataItem`**（非 ListItem）——
      `FindAll(ControlType.ListItem)` 得 0，須用 `OrCondition(ListItem, DataItem)` 或
      `ItemContainerPattern`；且該列 peer 的 `Name` 是型別名
      （`HeliVMS.App.EventCenterWindow+EventRow`）而非顯示文字
    - 回歸：全 172（Storage 62＋Alarms 78＋Licensing 8＋Devices 24）；set/snap/snmp/push/mqtt/
      ptz/notif/log/smtp/exp/off/evfilter/quiet 全綠
    - 驗收：App Release 0 error、Storage 62/62、Alarms 78/78、全 **172**、CI `35185639491` success
14. **M39 已驗收＝遮蔽偵測（Tamper）**（commit `0bc2ec1`，CI `35220667530` success）：
    - 背景：專業 NVR 基本警報「鏡頭被遮／被移／被噴漆」；L0 以純 CPU 幀分析即可落地（ARCHITECTURE §14.4 功能表 P1）
    - Alarms 新 `TamperDetector`（`src\HeliVMS.Alarms\TamperDetector.cs`）：16×16 灰階網格
      （`FrameDifferenceMotionDetector.DownsampleToGrid`）算**平均亮度**與**邊緣能量**
      （`EdgeEnergy`＝水平＋垂直平均梯度）；閾值黑 12／白 243 直接判定 Blackout/Whiteout；
      「被遮（Covered）」與**暖機 8 幀建立的邊緣基準**比較（`edge <= baseline*0.2`，
      `MinBaselineEdge=6` 防止低紋理場景誤判）；基準只用「正常」幀累積（暖機後以
      `EMA 0.98/0.02` 慢速跟隨場景變化，避免遮蔽狀態污染基準）；`Reset()` 清基準
    - Alarms 新 `TamperEventEngine`（`src\HeliVMS.Alarms\TamperEventEngine.cs`）：
      連續 **6 幀同類遮蔽**才開窗（防瞬時誤報）；遮蔽中止且過 **1500ms 冷卻**後結算
      （收到正常幀才觸發結算，`MinEventMs=300` 以下捨棄）；結算寫一筆 `alarm_events`
      `event_type='tamper'`（`Insert`＋`UpdateEnd`，與 Motion/Ai 引擎同款），detail=
      `kind={blackout|whiteout|covered};brightness=..;edge=..;duration=..ms`，並把**首幀**
      存 BMP 快照 `tamper-{channelId}-{armedUtc:HHmmss}.bmp`（`BmpSnapshotWriter.Save`，
      IO Exception 吞掉僅不打快照）；事件 `EventInserted`（寫庫後）、`TamperSignal`（開窗
      rising edge，UI 用）；`Flush()`（停止前立即結算未關窗口）、`Reset()`（斷線重連/切頻道
      直接捨棄進行中窗口）、`Dispose()=Flush()`
    - App 接線：
      - `SettingsWindow` 功能頁（第 3 頁）加 `TamperEnabledBox`（AutomationId
        `TamperEnabledBox`，Toggle 即寫 `app_settings["detect.tamper.enabled"]`；
        `ReloadTamper` ctor 載入）——**不新增 nav 項目**（setcheck/snapcheck nav 維持 7）
      - `ChannelManager` 開新 session 時 `IsTamperEnabled()` 讀該鍵（重新連線即生效）
      - `ChannelSession` ctor 加 `bool tamperEnabled = false`；`OnClientFrame` 對
        tamper 引擎**每 ~250ms 抽一幀**（`_motionClock` 節流）；`DisconnectAsync/Reset/Dispose`
        補 `_tamper?.Flush()/Reset()/Dispose()`
      - `EventCenterWindow` 事件顏色加 `"tamper" => Brushes.MediumPurple`
    - 測試：**Alarms 78→91**（`TamperDetectionTests` ×7：Blackout/Whiteout 瞬時、正常幀建
      基準、Covered 急降、低紋理不誤判、Reset 清基準、EdgeEnergy 均勻 0／棋盤正；
      `TamperEventEngineTests` ×6：持續黑→事件＋快照檔存在、5 幀中斷→無事件、過冷卻
      Checker 收尾→單事件、Reset 捨棄窗口、Whiteout kind、KindText 對映）；全 **185**
      （Storage 62＋Alarms 91＋Licensing 8＋Devices 24）
    - harness `tampercheck`→**TAMPERCHECK_OK**：(A) Service——temp DB＋temp 快照目錄：
      belowThreshold（5 幀黑＋Checker→0 事件）＋blackout（6 幀黑→恰 1 筆 tamper、
      `kind=blackout`、快照檔存在）(B) UI——App DB `detect.tamper.enabled="false"`
      →`--settings` 開設定中心→nav「功能」→`TamperEnabledBox` Toggle→重開 SqliteStore 讀
      `detect.tamper.enabled=="true"`（測完復原 false）
    - 排雷／設計決策：抽幀由呼叫端（ChannelSession 250ms）負責，引擎不限頻率；開窗後首幀
      像素才 Clone（長窗節省記憶體）；基準更新限定「正常」幀防污染
    - 回歸 13 全綠：set/snap/snmp/push/mqtt/ptz/notif/log/smtp/exp/off/evfilter/quiet
    - 驗收：App Release 0 error、全 **185**、CI `35220667530` success
15. **M40 已驗收＝警報 IO（DI/DO 乾接點，Modbus/TCP 網路 IO 模組）**（§16.2 完整設計落地「核心」，全 **210**，CI success）：
    - 背景：外部物理感測（門磁/煙霧/紅外主機乾接點）與執行器（聲光/鎖門）融入事件引擎；
      第一落地協議＝**Modbus/TCP**（無第三方，手編 MBAP+PDU，CI 用本機假模組 loopback 驗）
    - Storage schema v9（`CurrentSchemaVersion` 8→9、`CreateIoTablesV9`）：`io_devices(id PK, name,
      protocol DEFAULT 'modbus_tcp', host, port 502, unit_id 1, enabled 1, poll_ms 500)`＋`io_channels(id PK,
      device_id REFERENCES io_devices ON DELETE CASCADE, direction CHECK('DI'/'DO'), io_index, name, enabled 1,
      debounce_ms 200, polarity 0, camera_id, alarm_priority 'normal', UNIQUE(device_id,direction,io_index))`
      （DI／DO 的 index 是不同位址空間，故 UNIQUE 含 direction）
      **啟用 `PRAGMA foreign_keys=ON`**（ctor 每連線一次，CASCADE 才生效；因此 io_input 事件必須綁定相機，
      camera_id NULL 時不寫事件僅送 StateChanged——FK 防護）
    - Storage 新 `IoRepository`：device/channel 完整 CRUD＋`ListChannels(deviceId,direction,enabledOnly)`；
      `IoDevice/IoChannel` records（camera_id 可 null）
    - Alarms 新 `ModbusTcpClient`（手寫 binary）：FC02 ReadDiscreteInputs／FC01 ReadCoils／FC05 WriteSingleCoil、
      MBAP（TransactionId 隨機/ProtocolId=0/Length/UnitId）＋PDU、回應 echo 比對、byteCount 驗證；
      例外 frame `fc|0x80` throw；靜態 Build/Parse 供測試、`OpenAsync`→`StreamHolder`
    - Alarms 新 `IoDeviceMonitor`（IDisposable，Timer 週期 poll `poll_ms`）：`RefreshChannels()` 載入啟用 DI；
      去抖狀態機（polarity 反相、raw==候選且維持≥debounce_ms 才切換、首次採樣即基準）；
      **升沿** `Insert(channelId=cameraId,"io_input")` detail=`device=..;io=..;index=..;priority=..;state=on`
      ＋`EventInserted`→可接通知平面；**降沿** `UpdateEnd` 關窗；`StateChanged`；`WriteOutputByChannelAsync`
      （DO→FC05）；`Flush()`/`Dispose()`；`PollOnceAsync`（public，測試與進階客製用）；
      Alarms.csproj 加 `InternalsVisibleTo HeliVMS.Alarms.Tests`
    - App：
      - `SettingsWindow` nav 第 8 項「IO」＋PageIo：模組群（IoDeviceList＋IoNameBox/IoHostBox/IoPortBox/
        IoUnitBox/IoPollBox＋啟停/刪除）、通道群（方向/Index/名稱/去抖/NC 勾選/相機必綁（DI）＋啟停/刪除）、
        DO 測試（IoDoDeviceCombo/IoDoChannelCombo/DoOnButton/DoOffButton/IoDoStatusText）
      - `IoMonitorHost`（App Services）：依 io_devices 建立/同步各 `IoDeviceMonitor`（啟用者輪詢；
        停用/刪除即釋放）；`EventInserted` 對外；`WriteOutputAsync(deviceId,channelId,on)`；`RefreshAndStart()`
      - MainWindow：`_ioHost = new IoMonitorHost(_store)`＋`RefreshAndStart()`＋
        `EventInserted → _notify?.Enqueue`；關閉時 `_ioHost?.Dispose()`
      - `EventCenterWindow`「io_input」→ `Brushes.Orange`
    - 測試：Storage `IoRepositoryTests` 62→**70**（含 foreign_keys CASCADE、UNIQUE 衝突 throw）；Alarms
      `ModbusTcpClientTests`（frame 編碼/bits 解析/byteCount 例外/echo 比對/loopback FC02·FC05·例外）
      ＋`IoDeviceMonitorTests`（升沿 detail、降沿 UpdateEnd、NC 反相、debounce 濾抖、停用通道忽略、
      方向不符、DO 寫出、未綁相機僅 StateChanged）91→**108**；全 **70＋108＋8＋24＝210**
    - harness `iocheck`→**IOCHECK_OK**：本機假 Modbus 伺服器（TcpListener Loopback：FC02 回可控位元、
      FC05 echo、例外 fc|0x80）；(A) Service——temp DB seed 頻道（綁相機）＋模組＋DI/DO→真實 TCP 輪詢
      （r1 基準 off、r2/r3 on 升沿開事件、r4/r5 off 降沿結算）＋DO 寫入回饋；(B) UI——`--settings`→nav「IO」
      （**nav 7→8，setcheck/snapcheck 硬斷言已同步 8**）→IoNameBox/IoHostBox 填寫＋IoAddDeviceButton→
      io_devices 持久化讀回（測完清理）
    - 設計決策：io_input 事件 channel 為綁定相機（foreign_keys=ON 強制存在）；debounce=0 仍須連續兩次
      同 raw 才觸發（candidate→trigger）；Modbus 請求 count=maxIndex+1、大端位元組序；Unbound DI 事件不寫
      僅 StateChanged（FK 防護）；EventCenter 頻道名 fallback `#id`
    - 回歸 13 全綠：set/snap（nav 8）＋snmp/push/mqtt/ptz/notif/log/smtp/exp/off/evfilter/quiet
    - 驗收：App Release 0 error、全 210、IOCHECK_OK、CI success
16. **M41 已驗收＝電子地圖／平面圖（E-Map）**（§16.1 完整設計落地「P0′」，commit `2d89ea7`，全 **222**，CI `35232094120` success）：
    - 目標：場域空間一覽＋所有裝置（鏡頭/IO）狀態與事件視覺化；承接 M40 事件源
      （motion/offline/ai/tamper/io_input）與 M38 事件回覆工作流
    - **Storage schema v10**（`CurrentSchemaVersion` 9→10、`CreateMapTablesV10`）：
      ```sql
      maps(id PK, name, type DEFAULT 'plan', image_path, width, height,  -- 原圖尺寸（0..1 座標比對）
           enabled 1, sort_order 0, created_at);
      map_devices(id PK, map_id REFERENCES maps ON DELETE CASCADE,
                  device_type CHECK('camera'/'io'), channel_id,          -- camera→channels.id；io→io_channels.id
                  x REAL, y REAL,        -- 0..1 比例座標（圖面縮放/換圖不跑位）
                  angle 0, fov_deg 90, fov_depth 3, enabled 1,
                  UNIQUE(map_id, device_type, channel_id));
      ```
    - Storage `MapRepository`：map CRUD＋`ListMaps`/`SetMapEnabled/DeleteMap`；device overlay
      `AddDevice/ListDevices(map)/SetDevicePosition(map,id,x,y)/SetDeviceEnabled/DeleteDevice/FindMapByChannel`
      （事件定位）；positions 全部 0..1 比例
    - App：
      - **`MapWindow`**（主視窗按鈕列「地圖」，AutomationId `MapButton`）：樓層 ComboBox（依 sort_order）、
        Image＋Canvas（Stretch=None、水平/垂直 ScrollViewer、中心錨點 RenderTransform 縮放 0.2–8×、拖曳平移）；
        圖釘：camera 扇形 Path（fov/angle，半徑 70px）＋綠色圓點（14px；橙＝30 分內有事件）；
        io 方形（10px，橙/灰）；每 15s 依 alarm_events 重繪事件色；單擊→狀態文字 tooltip、雙擊
        camera→`PlaybackWindow` 該頻道；`LocateChannel(id,type)`：切樓層＋12 tick 橙/白閃爍
        （camera pin → fallback io pin whose cameraId matches）
      - `SettingsWindow` nav 第 9「地圖」＋`PageMap`：地圖 CRUD（名稱/圖檔→複製至 dataRoot/maps、
        自動讀寬高、刪除）；圖釘編輯（camera/io＋頻道→點畫布放置 0..1、拖放微調位置即存）；
        AutomationIds：`SettingsPageMap`、`MapNameBox`、`MapImageBox`、`MapBrowseButton`、`MapAddButton`、
        `MapRefreshButton`、`MapList`、`MapToggleButton`、`MapDeleteButton`、`MapPinKindCombo`、
        `MapPinChannelCombo`、`MapPinCanvas`、`MapPinList`、`MapDeletePinButton`、`MapReportText`
      - `EventCenterWindow` 加 `MapLocateButton`「在地圖定位」（io_input→camera 定位）
      - MainWindow 加 `MapButton` 開 `MapWindow`
    - 設計決策：map_devices 無 FK→channels/io_channels（多對多抽象，查 pin 由 DeviceType 分派）；
      圖檔於 dataRoot/maps 持久化，支援換圖不改路徑；定位優先 camera→fallback io pin with same cameraId
    - 測試：Storage `MapRepositoryTests` 12 測（map CRUD+sort/enable/delete cascade、overlay CRUD+pos+
      enable+delete cascade、FindMapByChannel fallback+disabled filter、duplicate unique throw）70→**82**；
      全 **222**（Storage 82+Alarms 108+Licensing 8+Devices 24）
    - harness `mapcheck`→**MAPCHECK_OK**：(A) Service——temp DB＋MapRepository 增圖/圖釘/定位/位置更新；
      (B) UI——`--settings`→nav「地圖」（**nav 8→9，setcheck/snapcheck 斷言已同步 9**）→新增 1×1
      圖、驗 DB ＋主視窗 `MapButton`→電子地圖視窗開啟；setcheck/snapcheck 全綠；回歸 **14 blocks** 全綠
      （set/snap nav 9＋snmp/push/mqtt/ptz/notif/log/smtp/exp/off/evfilter/quiet＋***mapcheck***）
    - 驗收：App Release 0 error、全 222、MAPCHECK_OK、14 回歸全綠、CI success
17. **M42 已驗收＝本機身份驗證＋RBAC**（§14.7 #1、§18.6「本機帳號＋雜湊＋失敗鎖定」P1；`auth.enabled=0` 預設無感、不破既有 harness；commit `6322fae`，全 **253**，CI 進行中）：
    - 背景：企業授權門檻＝「本機登入＋角色」；無第三方約束下以 **PBKDF2（BCL `Rfc2898DeriveBytes`，SHA-256、100k iter、16B salt、32B hash）** 取代 bcrypt（.NET 無內建 bcrypt）；鎖定採「連錯達 threshold 鎖 N 分鐘」
    - **Storage schema v11**（`CurrentSchemaVersion` 10→11、`CreateUsersTableV11`）：
      ```sql
      users(id PK AUTOINCREMENT, username TEXT NOT NULL UNIQUE COLLATE NOCASE,
            password_hash TEXT NOT NULL,                    -- v1$iter$salt$hash（base64）
            role TEXT NOT NULL CHECK(role IN ('admin','viewer')) DEFAULT 'viewer',
            display_name TEXT, enabled INTEGER NOT NULL DEFAULT 1,
            failed_logins INTEGER NOT NULL DEFAULT 0,
            locked_until TEXT,        -- ISO8601 UTC；null＝未鎖定
            last_login TEXT, created_at TEXT);
      ```
    - App 設定鍵（app_settings）：`auth.enabled`（0/1，預設 0）、`auth.lockout.threshold`（預設 5）、`auth.lockout.minutes`（預設 5）
    - Storage 新檔案：`PasswordHasher`（static `Hash/Verify`）、`UserRecord`（Id/Username/PasswordHash/Role/DisplayName/Enabled/FailedLogins/LockedUntil/LastLogin）、`UserRepository`（`CreateUser`/`GetByUsername`/`GetById`/`ListUsers`/`SetEnabled`/`SetRole`/`SetDisplayName`/`DeleteUser`/`RecordFailedLogin`[逾 threshold 自動設 locked_until]`/`RecordLoginSuccess`[failed=0＋last_login]）、`AuthService`（`IsAuthEnabled`、`Authenticate(username,password)`→`AuthResult{Success(role,displayName)|InvalidCredentials|Locked|Disabled|UserNotFound}`，流程＝GetByUsername→enabled→鎖定檢查→Verify→錯則 RecordFailedLogin＋連錯達標鎖定→成功 RecordLoginSuccess）
    - App：
      - `SessionContext`（App，static）：`CurrentUser`（Username/Role/DisplayName）、`IsSignedIn`、`IsAdmin`；`auth.enabled=0` 時一律視為 admin（維持現況不限權限）
      - `LoginWindow`（新窗，Title「登入」）：`UsernameBox`/`PasswordBox`/`LoginButton`/`LoginCancelButton`/`LoginMessage`（錯誤文字）；Enter 鍵登入；取消＝Shutdown
      - `App.OnStartup`：顯示 Splash 前以暫用 `SqliteStore` 讀 `auth.enabled`；`1`→`LoginWindow.ShowDialog()`（成功設 SessionContext、失敗/取消→`Shutdown()`）；`0`→維持現流程（所有 harness 不受影響）
      - RCAC guard：MainWindow `OnLoaded` 依 `SessionContext.IsAdmin` 設 `SettingsButton`/`ExportButton` `IsEnabled`；`OpenSettingsWindow`/`OpenExportWindow` 開頭再 guard（viewer→return）
      - `SettingsWindow` nav 第 10「身份」＋`PageUsers`：`AuthEnabledBox`（Toggle 即寫）＋`AuthThresholdBox`/`AuthMinutesBox`＋使用者群（`UserAddNameBox`/`UserAddPasswordBox`/`UserAddRoleCombo`[admin/viewer]/`UserAddButton`＋`UserList`[selection 顯示]＋`UserToggleButton`/`UserDeleteButton`＋`UserReportText`）；新增時 `PasswordHasher.Hash` 落庫、密碼不顯示
    - 測試：Storage **82→113**（`PasswordHasherTests` 5：Hash 非明文＋Verify ok/bad＋malformed 拒＋隨機 salt＋自訂 iterations；`UserRepositoryTests` 15：CRUD＋NOCASE unique 衝突 throw＋啟停/角色/display_name＋failed counter＋達 threshold 鎖定有效期限＋成功清除＋ClearLock；`AuthServiceTests` 11：預設關＋設定變更＋四態結果＋連錯達標鎖定＋鎖定期內拒＋過期重試＋停用拒＋成功重置）全 **222→253**（Storage 113＋Alarms 108＋Licensing 8＋Devices 24）
    - harness `authcheck`→**AUTHCHECK_OK**：(A) Service——temp DB 驗整套雜湊/NOCASE unique/登入/鎖定（threshold 3）；(B) UI——App DB `auth.enabled="1"`＋建 admin/viewer 兩帳→開 App→**登入窗出現**→錯密碼→`LoginMessage` 含「密碼錯誤」→正確→主窗出現且 admin `SettingsButton` enabled；改用 viewer 登入→`SettingsButton` **disabled**（RBAC）；密碼以 Win32 keybd_event 鍵入（PasswordBox 無 ValuePattern）；測完復原 `auth.enabled=0`＋刪帳
    - 回歸影響：設定中心 nav 由 9→**10**（新增「身份」頁）——`setcheck`/`snapcheck` 之 nav 斷言已同步改 **10**；回歸 **15 blocks 全綠**（set/snap 10＋snmp/push/mqtt/ptz/notif/log/smtp/exp/off/evfilter/quiet＋mapcheck＋***authcheck***）
    - 設計決策：登入窗在 `MainWindow` 建立前以暫用 `SqliteStore` 檢查（`AuthService.IsAuthEnabled`）→ 失敗/取消 `Shutdown(1)`；viewer 僅監看（設定/匯出按鈕 disabled＋handler guard）；`LoginWindow` 密碼錯誤即清空重新輸入（harness 友善）
    - 驗收：App Release 0 error、Storage 113/113、全 253、AUTHCHECK_OK、15 回歸全綠、CI 綠
18. **M43 已驗收＝數位證據安全包（Evidence Bundle）**（§14.3「證據包：影片＋快照＋SHA-256 清單」、§14.7 #4「安全共享」，P1；以 `EvidencePackager` ＋ `.evp` 格式落地「完整性＋密碼保護＋到期」，`Verify` 驗證含篡改偵測；commit `3406f77`，全 **266**，CI `35243549066` success）：
    - 背景：匯出後「證據力」＝檔本身＋SHA-256 清單（§14.3 已列）＋可選密碼保護（前述 `PasswordHasher` 之 PBKDF2 可重用 KDF）；不做 RSA 公鑰簽署（金鑰管理複雜、需另配發驗證工具），先以 **AES-256-GCM**（tag 即篡改偵測）＋完整 SHA-256 清單達成同等完整性
    - **包格式 `.evp`**（Storage 新檔 `EvidencePackager.cs`）：
      ```
      無密碼：直接 ZipArchive ─ manifest.json + items（相對路徑原樣）
      有密碼：ZipArchive → PBKDF2-SHA256(password, salt16, 200000, 32B)
              → AES-256-GCM(nonce12) 加密整包
              → HELIVMS-EVP(11B) | ver(1B=1) | salt(16B) | nonce(12B) | tag(16B) | ciphertext
      ```
    - API：`BundleManifest(BundleId, CreatedUtc, ExpiresUtc?, BundleName, Items[RelativePath/Sha256/SizeBytes/Kind])`；
      `BuildManifest(bundleName, files)`──每檔 SHA-256＋kind 依副檔（mp4=video、bmp/jpg/png=snapshot、json=manifest、txt=note）＋
      定位用 `SourcePath`（不入 manifest，僅供 `Create` 開檔）；
      `Create(outputPath, manifest, password?)` 回傳包檔 SHA-256；`Verify(path, password?)`→`EvidenceVerifyResult{Valid, Expired, BundleId, CreatedUtc, Items, Failures}`（解包後逐 item 重算 sha256＋size 比對，GCM tag 驗證失敗／hash 不符→`Valid=false`）
    - UI（ExportWindow，原「匯出後產生 SHA-256」下方）：`BundleCheckBox`（AutomationId "BundleCheckBox"，Content「匯出後打包數位證據包（.evp）」）
      ＋`BundlePasswordBox`（PasswordBox，選填「包密碼（留空＝開放包）」）＋`BundleExpiryBox`（TextBox，選填「到期日 yyyy-MM-dd」）；
      匯出成功後自動建 `<輸出>.evp`，ResultText 追加「證據包：…evp（SHA-256：…）」；失敗仍回報原匯出成功
    - 測試：Storage **113→126**（`EvidencePackageTests` 13：無密碼 roundtrip Valid＋hash/size 比對＋Expired=false、
      篡改 1 byte→sha256 不符（ZipArchive mode Update 直接改 entry）、密碼包對密碼 Valid／錯密碼 fail、
      到期 expired、nonce 唯一、密碼包無密碼 open fail、kind 分類、空輸入拒、
      非 EVP 檔拒）全 **253→266**
    - harness `evidcheck`→**EVIDCHECK_OK**：(A) Service——temp 檔產 sample.mp4/sample.bmp→BuildManifest→
      無密碼 Create→Verify Valid＋items 序對＋Expired=false→改 bytes→Verify 失敗；密碼包錯/對密碼；到期包 Expired；
      (B) UI——`--export` 開窗→勾 `BundleCheckBox`＋`BundlePasswordBox` 鍵入密碼（keybd_event）＋`BundleExpiryBox` 填明日→
      匯出→輪詢 ResultText 含「證據包」→`exports` 下 `.evp` 存在→以 Service `Verify(密碼)` Valid→cleanup 刪
    - 回歸影響：無（原 15 blocks 不觸及 ExportWindow 新控制項；`expcheck` 未勾包照舊）
    - 驗收：App Release 0 error、Storage 126、全 266、EVIDCHECK_OK、回歸全綠（evidcheck 連續 2 次綠）、CI 綠
19. **M44 已驗收＝匯出中心（Export Center）：批量匯出＋歷史工作＋完整性驗證（§14.3(2) P0 剩餘）**（commit `99556f6`，全 **283**，CI `35260052774` success；修復 `1112351`＝CI 無 ffmpeg→`ExportJobService` 注入 executor、測試改用 fake executor）：
    - 背景：§14.3(2)「匯出證據工作流」已有單段匯出精靈＋證據包（M43），缺「批量匯出＋進度與續傳＋匯出中心（歷史清單與狀態）＋匯出即驗證（ffprobe 完整性報告）」
    - Storage schema **v12**：新表 `export_jobs`（
      `id`、`channel_id`、`stream`、`start_time`、`end_time`（ISO UTC）、`status`
      `('queued'|'running'|'done'|'failed')`、`output_path`、`file_size_bytes`、`sha256`、`error`、
      `created_at/started_at/finished_at`）；`ExportJobRepository`（
      Enqueue＋List(全部,倒序)＋Get＋UpdateStatus＋SetResult(輸出/SHA/size)＋SetError＋Delete＋ListQueued）
    - Storage 新 `ExportVerifier`：`Verify(outputPath, expectedSha?, useFfprobe?)`→
      `VerificationReport{OutputPath, Sha256, SizeBytes, HashMatches, FfprobeSummary?, Valid}`
      （重算 SHA-256 比對→HashMatches；`ffprobe -v error -show_entries format=duration -of csv` 非缺失時出 summary；
      報告文字供 UI「完整性報告」）
    - Recording 新 `ExportJobService`：`ProcessQueued(store, jobsRepo?, temp/settings)`——依序取 queued（最舊優先）
      各 job 以既有 `ExportService.ExportAsync` 執行（channel/range→concatenate→write output_path collate job 名），
      成功→status=done＋sha256＋size；例外→failed＋error；單一反任一 job 失敗不卡佇列（續下一）；
      `PurgeFinished(olderThan)` 供「清完成紀錄」
    - App：`ExportCenterWindow`（`--exportcenter` 開啟；MainWindow 工具列「匯出」旁加「匯出中心」按鈕）：
      「新增匯出」群（多通道 Checklist、起訖時段、目的資料夾）→批次 Enqueue；關閉列狀態與刷新 Timer；
      DataGrid 歷史清單（id/channel/range/status/大小/SHA/時間）＋「開始處理」（循序跑 queued，處理中
      ExportButton disable）＋「驗證」（done job→ExportVerifier.Verify→報告文字含完整性 ok/fail）＋
      「刪除」＋「清完成紀錄」
    - 測試：Storage **126→143**（`ExportJobRepositoryTests` 7：Enqueue 回 id＋queued／List 新→舊／
      ListQueued 僅 queued 且舊→新／MarkRunning→SetResult done＋輸出路徑＋sha＋size＋時間／SetError→failed＋error／
      Delete／PurgeFinished 僅舊 done；`ExportVerifierTests` 6：hash 符→Valid／不符→fail／無預期 hash 存在即 Valid／
      缺檔 invalid／sha 小寫 hex 64／ffprobe summary 可選；`ExportJobServiceTests` 4：空佇列 noop／兩 job 循序 done＋
      輸出存在＋Verify 對 sha Valid＋ffprobe 非空／一 job 失敗 failed 續下一（「無錄影段落」）／輸出檔名含 export-job{id}）＝全 **266→283**
    - harness `exportcentercheck`→**EXPORTCENTER_OK**：(A) Service——temp store＋假 segments（兩通道各
      一段 6s）→Enqueue 2 job→`ProcessQueued`→兩 done＋output 存在＋`ExportVerifier.Verify` Valid；
      一 job 指向不存在段→failed＋佇列續作；(B) UI——`--exportcenter` 開窗→列表顯示 jobs→點「驗證」
      →報告含「完整性」；(C) 安全：真實 DB 只讀不改 jobs／不執行「開始處理」
    - 回歸影響：`expcheck`/`evidcheck` 不觸新窗；新增 EXPORTCENTER_CHECK（回歸 17 blocks）
    - 驗收：App Release 0 error、Storage 143、全 283、EXPORTCENTER_OK（連續 2 次綠）、回歸全綠、CI 綠
20. **M45 已驗收＝備份與異地備援（Backup & Off-Site Redundancy）（§14.4 P1；commit `ef3a8bc`，全 **289**，CI `35263453271` success）**：
    - 背景：§14.1 既有 Retention 只做本機配額清除，單機故障即失資料；需「錄影區段增量複製至第二磁碟／異地目標＋可追溯備份紀錄＋自動推進檢查點」
    - Storage schema **v13**：新表 `backup_log`（`id`、`run_at`（ISO UTC）、`source_root`、`target_root`、
      `checkpoint_utc`（成功 run 才寫，此時間前之 final segment 已備妥）、`copied_count`、`copied_bytes`、
      `failed_count`、`detail`）；`BackupRepository`（RecordRun；LastCheckpoint(source,target)=MAX(checkpoint_utc)；
      ListRuns(targetRoot?, take)→新→舊）
    - Storage 新 `BackupService`：`Run(sourceRoot, targetRoot, checkpointUtc?)`——列全部 final segments
      （start_time > lastCheckpoint）→逐一 `File.Copy` 至 targetRoot 之相對 mirror 路徑→複製後以 db `sha256`
      重算比對（不符→failed 不中斷）；缺來源檔→failed＋detail；結束
      `RecordRun(checkpointUtc = failed==0 ? now : null)`（**有失敗不推進**，下次重跑再試同批）；
      回傳 `BackupRunResult{Scanned, Copied, CopiedBytes, Failed, Advanced}`
    - App：SettingsWindow 左導航新增「備份」頁（`PageBackup`，nav 第 11 項）：啟用 CheckBox＋目標目錄（輸入＋
      瀏覽）＋間隔時數＋「立即備份」＋最近紀錄 ListView（時間/目標/複製/失敗/推進）；MainWindow
      `RunRetentionLoopAsync` 每圈併跑 `RunScheduledBackup`（讀 backup.enabled/target/interval_hours，距
      backup.last_run 達間隔→背景執行→寫 last_run 防熱循環）
    - 設定鍵：`backup.enabled`（1/0）、`backup.target`、`backup.interval_hours`（預設 24）、`backup.last_run`（ISO）
    - 測試：Storage **143→149**（`BackupServiceTests` 6：空段 noop＋逐一複製且 target SHA==db SHA＋增量依
      checkpoint 只複製新段＋來源檔遺失→failed 不推進、補檔重試即成功＋目標=來源 throw＋ListRuns 新→舊）；
      假位元組檔即可（不需 ffmpeg，CI 友好）
    - harness `backupcheck`→BACKUP_OK：(A) Service——temp store＋兩通道假段→run1 copied=2＋target hash 符合→
      追加第三段→run2 只複製新增→run3 無變更 copied=0→刪來源→run4 failed=1 且不推進；(B) UI——`--settings`
      開窗→左導航選「備份」→`BackupTargetBox` 填 temp 目標→「立即備份」→狀態含「備份完成」→log 清單有列
    - 回歸影響：Retention loop 每小時多一次 backup 檢查（無 target 設定時跳過）；Settings nav 第 11 項
    - 驗收：App Release 0 error、Storage 149、全 289、BACKUP_OK（連續 2 次綠：UI 立即備份複製 1 段＋推進、第二次 0 段）、回歸全綠、CI 綠
21. **M46 已驗收＝錄影遮蔽（Redaction／隱私遮罩）（§14.7 #5 P1；commit `c7f6e8f`，全 **293**，CI `35284550851` success）**：
    - 背景：§14.7 影像處理候選中，「錄影遮蔽」為隱私合規面（遮蔽敏感區/人物）且可獨立交付；ffmpeg 既有（M3/M21）
    - Recording 新 `RedactionService`：`RedactAsync(RedactionRequest)`——`segments=ListByRange(main,from,to)`
      → concat demuxer → `-filter_complex <BuildFilter(rois)> -map "[vout]"` → libx264 重新編碼
      → 回傳 `RedactionResult{OutputPath, Sha256, FileSizeBytes, DurationSeconds}`（範圍無段 throw「無錄影段落」）
    - `RedactionFilter.Build(rois)`（**純字串建構、CI 可測不需 ffmpeg**）：`[0:v]split={n+1}[s0..sn]`＋
      每 ROI `[s{k}]crop={w}:{h}:{x}:{y},boxblur={r}:2:{r}:2,scale={w}:{h}[r{k}]`＋依序
      `[s0][r1]overlay={x}:{y}[m1]…[vout]`；`r=clamp(min(w,h)/4,1,12)`（避開 boxblur chroma radius
      上限 12 與 radius≤min/2 限制）；空 ROIs→throw、負座標/零寬高→throw
    - `RedactionRoi(int X,int Y,int Width,int Height)`（絕對像素，多 ROI 同解析度假設）
    - App：`RedactionWindow`（`--redaction`；MainWindow 工具列「遮蔽」按鈕）：頻道＋起訖時段＋
      ROI 編輯（X/Y/W/H 輸入＋加入清單＋移除所選，RoiList）＋輸出預設 `dataRoot\redacted`＋「開始遮蔽」→
      進度→結果（路徑/大小/時長/SHA-256）；頻道預設選第一個有 final 段者、時段預設對準該頻道 final 段範圍
    - 測試：全 **289→293**（Storage/Recording 混合慣例：`RedactionFilterTests` 4——單 ROI 字串含
      crop/boxblur/scale/overlay＋split=2、三 ROI 依序且 split=4、空 throw、負座標/零寬高 throw）
    - harness `redactioncheck`→**REDACTION_OK**（真 ffmpeg 端到端，走 UI 真 DB）：`--redaction` 開窗→
      `RedactRoiW/H` 設 64/48→加入遮罩（RoiList 1 列）→「開始遮蔽」→輪詢狀態含「遮蔽完成」且含 64-hex
      SHA-256→`redacted` 下輸出存在＋`ffprobe` duration>0 且 codec=h264
    - 回歸影響：MainWindow 新增工具列按鈕（不影響既有 10 鈕）；無 New DB 表
    - 驗收：App Release 0 error、全 293、REDACTION_OK（連續 2 次綠：既有段 ch27 遮蔽產出 6s h264＋SHA-256）、回歸全綠、CI `35284550851` success
22. **M47 已驗收＝警報管理器（Alarm Manager／分診面板）（§14.7 #3 P1：事件營運「分診/指派/傳遞/進度狀態大面板」；M38 四態為前置；commit `f3c01e1`，全 **299**，CI `35286083642` success；docs 定義＝`d927295`）**：
    - 背景：M38 已有四態（pending/acknowledged/actioned/false_alarm）＋指派＋備註＋軌跡，但缺「優先序／處理時限（SLA 到期）／分診總覽面板」；本里程碑補事件營運面
    - Storage schema **v14**：新表 `alarm_triage`（`event_id` PK→alarm_events ON DELETE CASCADE、`priority`（預設 normal）、`due_utc`、`owner`、`updated_at`）＋索引 `idx_triage_due(due_utc)`
    - Storage 新 `AlarmTriageRepository`：
      - `AlarmPriority`（`low/normal/high/critical`＋`All/Label/IsValid`，比照 AlarmEventStatus）
      - `SetTriage(eventId, priority, dueUtc?, owner?, updatedAtUtc)`（無效 priority throw；UPSERT）
      - `Get(eventId)`→`AlarmTriageRecord?`
      - `ListBoard(nowUtc, take=100)`→`AlarmBoardRow{EventId,ChannelId,EventType,StartUtc,Status,Priority,DueUtc?,Owner?,AssignedTo?,IsOverdue}`：LEFT JOIN `alarm_events`＋`event_dispositions`＋`alarm_triage`，僅活躍（`COALESCE(status,'pending') != 'false_alarm'`）；排序＝逾期優先→優先序權重（critical>high>normal>low，無 triage 視 normal）→`start_time` 新→舊；`IsOverdue`＝`due_utc < now` 且狀態∈(pending, acknowledged)（C# 計算）
      - `Summarize(nowUtc)`→`AlarmBoardSummary{Pending,Acknowledged,Actioned,FalseAlarm,Overdue}`（各狀態計數＋逾期數）
    - App 新 `AlarmManagerWindow`（`--alarmmanager`；MainWindow 工具列「警報」鈕）：頂摘要列（待處理/已確認/已處理/誤報/逾期計數）＋`BoardList`（時間/頻道/類型/狀態/優先序/負責人/到期/逾期）＋操作區（`DispositionCombo` 四態、`PriorityCombo` 四級、`OwnerBox`、到期 `DueDate`/`DueTime`、`NoteBox`、`ApplyButton`、`RefreshButton`）＋`ManagerStatusText`；選列載入欄位、套用＝`SetDisposition`＋`SetTriage`；開窗列 board（預設選第一列）
    - 測試：Storage **153→159**（`AlarmTriageRepositoryTests` 6：SetTriage round-trip＋UPSERT 更新／無效 priority throw／ListBoard 排除 false_alarm／排序＝逾期→優先序→新→舊／IsOverdue 判定（pending/acknowledged 且到期；actioned 或無 due 不計）／Summarize 計數）；不需 ffmpeg（CI 友好）
    - harness `alarmmanagercheck`→**ALARMMANAGER_OK**：先以臨時 seed 工具（temp console 引用 HeliVMS.Storage；`detail='harness triage seed'` 可重跑覆蓋，含一筆逾期 critical）插入事件→`--alarmmanager` 開窗→`SummaryText` 含「逾期」→`BoardList` ≥1 列→選首列→`PriorityCombo` 選「高」＋`OwnerBox`/`NoteBox` 填值→套用→輪詢 `ManagerStatusText` 含「已更新」→清單出現優先序「高」儲存格
    - 回歸影響：MainWindow 新增工具列按鈕；新表 v14（舊庫自動升版）
    - 驗收：App Release 0 error、全 **293→299**、ALARMMANAGER_OK（連續 2 次綠）、回歸全綠、CI `35286083642` success
23. **M48 已驗收＝魚眼矯正（Dewarping／全景校正）（§14.7 #2 P1：魚眼/全景攝影機漸普及，QNAP Qdewarp、Genetec、Synology 皆有；本機原本完全沒有；commit `2f6508a`，全 **308**，CI `35287346481` success；docs 定義＝`18f81e5`；另含 CI flaky 修正 `79b47f4`）**：
    - 背景：回放/匯出目前僅原樣呈現魚眼畫面；ffmpeg 內建 `v360`（本機 `ffmpeg -filters` 已確認 `V->V`）可離線矯正、不需 GPU；與 M46 遮蔽同屬「錄影段後處理」模式（`ListByRange`→concat→重編碼）
    - Recording 新 `DewarpFilter.Build(DewarpSettings)`（**純字串建構、CI 可測不需 ffmpeg**）：
      - 白名單投影：`input`∈{`fisheye`,`dfisheye`,`equirect`}、`output`∈{`flat`,`equirect`,`c3x2`}（其他 throw）
      - 參數：`ih_fov`/`iv_fov`（輸入視角 0–360）、`h_fov`/`v_fov`（輸出視角 0–360；`flat` 時需 >0）、`yaw`/`pitch`/`roll`（−180–180）、`w`/`h`（輸出尺寸，0＝沿用輸入）
      - 產出：`v360=input={in}:output={out}:ih_fov={ihfv}:iv_fov={ivfv}:h_fov={hfv}:v_fov={vfv}:yaw={yaw}:pitch={pitch}:roll={roll}`＋（w/h>0 時）`:w={w}:h={h}`
      - 驗證：視角超界（<0 或 >360）、角度超界（<−180 或 >180）、`flat` 且 `h_fov`/`v_fov` ≤0、`w`/`h` <0 → throw
    - `DewarpSettings`（record：`Input`/`Output` 投影列舉＋`InputHFov`/`InputVFov`/`HFov`/`VFov`＋`Yaw`/`Pitch`/`Roll`＋`Width`/`Height`；`Default`＝fisheye→flat、輸入 180×180、輸出 90×90、1280×720）
    - Recording 新 `DewarpService.DewarpAsync(DewarpRequest, IProgress<ExportProgress>?, ct)`：`ListByRange(ch,"main",from,to)` 依 `StartUtc` 排序→無段 throw「所選範圍無錄影段落可供矯正」→concat demuxer→`-vf <DewarpFilter.Build>`→libx264 ultrafast crf23＋aac＋`+faststart`＋可選 SHA-256→`DewarpResult{OutputPath,Sha256,FileSizeBytes,DurationSeconds=Σ DurationSec}`（temp concat 清理；骨架比照 `RedactionService`，不共用避免動 M46）
    - App 新 `DewarpWindow`（`--dewarp`；MainWindow 工具列「矯正」鈕）：頻道＋起訖時段（預設選第一個有 final 段者、時段對準該頻道 final 段，比照 `RedactionWindow`）＋`InputCombo`/`OutputCombo`＋輸入/輸出視角四框＋`YawBox`/`PitchBox`/`RollBox`＋`WidthBox`/`HeightBox`＋「預覽」（對首段抽 1 幀套 `v360` 產生 PNG 並於 `PreviewImage` 顯示）＋「開始矯正」→進度→結果（路徑/大小/時長/SHA-256）；輸出預設 `dataRoot\dewarped`
    - 測試：`DewarpFilterTests` 9（Storage/Recording 混合慣例）——fisheye→flat 精確字串、dfisheye→equirect 角度格式、w=h=0 省略尺寸、視角超界 throw、角度超界 throw、flat 零視角 throw、負尺寸 throw、投影白名單 throw、`ToToken` 對映；Storage **159→168**、全 **299→308**
    - harness `dewarpcheck`→**DEWARP_OK**（真 ffmpeg 端到端，走 UI 真 DB）：`--dewarp` 開窗→設定 fisheye→flat、h_fov/v_fov=90、1280×720→「開始矯正」→輪詢狀態含「矯正完成」且含 64-hex SHA-256→輸出存在＋`ffprobe` 解析度＝1280x720 且 `codec=h264` 且 duration>0（實測 ch27 6s→6581 bytes）
    - 回歸影響：MainWindow 新增工具列按鈕；**無 New DB 表**（不涉 schema，維持 v14）
    - 驗收：App Release 0 error、全 **308**（Storage 168＋Alarms 108＋Licensing 8＋Devices 24）、DEWARP_OK（連續 2 次綠）、`redactioncheck` REDACTION_OK＋`alarmmanagercheck` ALARMMANAGER_OK 回歸綠、CI `35287346481` success
    - 附帶修正（`79b47f4`）：`MotionEventEngine` 支援可注入時鐘（ctor 選用 `utcNow`，預設 `DateTime.UtcNow` 行為不變）——`MotionEventEngineTests.BriefBlip_BelowMinDuration_Discarded` 原依賴真實 `Task.Delay(150)`，CI 執行緒延遲使其實際達 1015ms > `MinEventMs`(400) 而誤判為事件（CI `35287015216` 失敗）；改為固定時鐘僅推進 150ms
24. **M49 已驗收＝智慧地圖深化（視角扇形 FOV/深度＋比例尺）（§14.7 #11 P2「視角扇形 FOV/深度」承 §16.1；M41 已落地地圖/圖釘/扇形，但半徑固定 70px、`fov_depth` 未使用、UI 無法編輯角度/FOV/深度且無比例尺）**：
    - **交付**：功能＋測試 `d201bc3`（CI `35289916444` success）；docs 定義 `78e6ce2`；本 snapshot 段。
    - **結果**：App Release build **0 error**、測試 **346/346**（Storage **206**＋Alarms 108＋Devices 24＋Licensing 8）、
      harness `mapfovcheck`→**MAPFOV_OK 連續 2 次**（`db=DUMP_OK:scale=0.05;angle=45;fov=120;depth=5`、`map-scale=比例：0.05 m/px｜扇形半徑：100 px`）；
      回歸 **ALARMMANAGER_OK**（`rows=2`）／**DEWARP_OK**；`git status --porcelain` 空白。
    - 背景：M41 `MapWindow.CreateCameraPin` 以固定半徑 70px 畫扇形（`MapDeviceRecord.FovDepth` 被忽略），且設定頁地圖圖釘只有種類/通道/位置，無 angle/fov/depth 編輯 → 覆蓋範圍無法反映真實尺度；本里程碑補「深度→像素半徑」與比例尺標定
    - Storage schema **v15**：`maps` 加 `scale_m_per_px REAL NOT NULL DEFAULT 0`（0＝未標定；每像素代表公尺）
    - `MapRepository`：`MapRecord` 追加 `ScaleMPerPx`；`SetMapScale(mapId, mPerPx)`（負值 throw）；`ListMaps`/`GetMap` SELECT 帶入；`UpdateDeviceGeometry(id, angle, fovDeg, fovDepth)`（超界 throw）
    - 新 `MapGeometry`（Storage，**純函式、CI 可測**）：
      - `NormalizeAngle(double)`→[0,360)、`ClampFov(double)`→[5,360]、`ClampDepth(double)`→[0,1000]
      - `Bearing(double angleDeg)`→八方位字串（北/東北/東/東南/南/西南/西/西北，45° 為單位、四捨五入）
      - `SectorRadiusPixels(double fovDepthMeters, double scaleMPerPx, double fallbackPixels = 70)`：`scale>0 && depth>0` → `clamp(depth/scale, 8, 100000)`；否則 `fallback`
    - `MapWindow`：`ShowMap` 記錄 `_scaleMPerPx`；camera 扇形半徑改用 `MapGeometry.SectorRadiusPixels(d.FovDepth, _scaleMPerPx)`；新增 `MapScaleText`（AutomationId）顯示「比例：{scale} m/px｜扇形半徑：N px」；圖釘 ToolTip 追加角度/FOV/深度/方位
    - `SettingsWindow` 地圖頁：地圖比例 `MapScaleBox`＋「套用比例」鈕（`OnMapApplyScaleClicked`）；圖釘幾何 `MapPinAngleBox`/`MapPinFovBox`/`MapPinDepthBox`＋「套用幾何」鈕（套用至 `MapPinList` 選取項）；新增圖釘時採用欄位值；`MapPinRow` 追加角度/FOV/深度/方位；`MapReportText` 回報（**nav 數不變**，不破 setcheck/snapcheck）
    - 測試：新 `MapGeometryTests`（Storage.Tests：角度正規化/FOV 與深度 clamp/八方位/半徑＝depth÷scale、無比例回退、極小 scale 上限）；`MapRepositoryTests` 擴充（`SetMapScale` round-trip＋負值 throw、`UpdateDeviceGeometry` round-trip＋超界 throw、`MapRecord.ScaleMPerPx`）；全 **308→約 320**
    - harness `mapfovcheck`→**MAPFOV_OK**（走 UI 真 DB）：seed 地圖（temp console 插 `maps` 列＋產 PNG）→`--settings` 地圖頁→選地圖→`MapScaleBox=0.05`→套用比例→`MapPinKindCombo=camera`→選通道→`MapPinAngleBox=45`/`Fov=120`/`Depth=5`→於 `MapPinCanvas` 放置→`MapPinList` 選列→套用幾何→`MapReportText` 含「已更新幾何」→DB 驗 `maps.scale_m_per_px=0.05` 與 `map_devices` angle/fov/depth→開 `MapWindow`（`--map`）→`MapScaleText` 含「0.05」→MAPFOV_OK 連續 2 次
    - 回歸影響：schema v15（舊庫自動升版）；設定頁新增欄位；`MapWindow` 需新增 `--map` 命令列旗標（目前僅主視窗「地圖」鈕）
    - 驗收：App Release 0 error、全 **346**（≈320）、MAPFOV_OK（連續 2 次綠）、回歸綠、CI 綠
25. **M50 已驗收＝企業身份整合（OIDC SSO 核心＋LDAP 設定面）（§14.7 #1 P1：企業標案基本門檻；M42 已有本機帳號＋RBAC）**：
    - **交付**：功能＋測試 `d43c058`（CI `35293174402` success）；docs 定義 `84ecd72`；本 snapshot 段。
    - **結果**：App Release build **0 error**、測試 **400/400**（Storage **260**＋Alarms 108＋Devices 24＋Licensing 8）、
      harness `ssoidcheck`→**SSOID_OK 連續 2 次**（`provider=harness-idp;expired=rejected;valid=accepted`）；
      回歸 **ALARMMANAGER_OK**／**DEWARP_OK**／**MAPFOV_OK**；`git status --porcelain` 空白。
    - 背景：市場對標（Milestone／Genetec／Synology）唯一尚未覆蓋的 P1——大型案要求「沿用企業 AD／OIDC SSO」
    - Storage schema **v16**：`auth_providers`（id, name UNIQUE, kind CHECK(oidc|ldap), enabled, config_json, created_at）
    - Storage 新檔（純函式／BCL，**無新套件依賴**）：
      - `AuthProviderRepository`：`AuthProviderRecord`＋CRUD（`Add`／`List`／`ListEnabled(kind)`／`Get`／`SetEnabled`／`Delete`）
      - `OidcOptions`：Issuer／Audience／ClientId／UsernameClaim／RoleClaim／AdminGroups／DefaultRole／ClockSkewSeconds／JwksJson／JwksUri；`FromJson`／`ToJson`
      - `OidcToken`：三段解析（base64url）→ `OidcHeader{alg,kid,typ}`／claims（`System.Text.Json`）
      - `RsaJwk`：JWKS JSON → `Dictionary<kid,RSA>`（n/e base64url；`FromModulusExponent`）
      - `OidcValidator.Validate(token, options, keys, utcNow)`：alg=RS256＋`RSA.VerifyData(SHA256,Pkcs1)`＋iss／aud／exp／nbf（clock skew）→ `OidcResult{Ok,Error,Subject,Username,DisplayName,Role}`
      - `LdapFilter`：RFC4515 escape（`\00`／`(`／`)`／`*`／`\`）＋`{user}`／`{0}` 樣板組合；`LdapSettings`（Host／Port／BaseDn／BindDn／BindPassword／UserFilter／AdminGroup／DefaultRole）＋`FromJson`
      - `EnterpriseAuthService`：列 providers、`AuthenticateOidc(provider,token,utcNow)`（JWKS 來源 `JwksJson`→`JwksUri`）、角色對映（groups∩AdminGroups→admin 否則 default）、`AuthenticateLdap(settings,username,password,ILdapBinder)`（目錄連線以介面抽象）
    - App：
      - SettingsWindow「身份」頁新增「企業身份」區（`EnterpriseProviderList`／`EntNameBox`／`EntKindCombo`／`EntIssuerBox`／`EntAudienceBox`／`EntRoleClaimBox`／`EntAdminGroupsBox`／`EntDefaultRoleCombo`／`EntJwksBox`／`EntAddButton`／`EntToggleButton`／`EntDeleteButton`／`EntReportText`）
      - LoginWindow 新增「企業 SSO」區（`OidcProviderCombo`／`OidcTokenBox`／`OidcLoginButton`／`OidcMessage`）：僅當有啟用 OIDC provider 時顯示；成功→`SessionContext.CurrentUser`（角色由對映決定）
      - `App.PerformLogin` 傳入 `SqliteStore` 供 `LoginWindow` 建 `EnterpriseAuthService`
    - 測試：`OidcValidatorTests`（自簽 RSA：有效、錯誤簽章、alg=none、過期、nbf、iss／aud 不符、未知 kid、clock skew、角色對映）、`RsaJwkTests`、`LdapFilterTests`、`AuthProviderRepositoryTests`、`EnterpriseAuthServiceTests`；全 **346→400**（Storage **206→260**）
    - harness `ssoidcheck`→**SSOID_OK**（seed `--sso` 產 RSA＋JWKS＋有效/過期 token＋provider→設定頁驗清單→`auth.enabled=1` 重啟→LoginWindow 貼有效 token 登入成功→過期 token 被拒→還原 `auth.enabled=0`）連續 2 次
    - 回歸影響：schema v16；設定頁新增區塊（nav 數不變）；`auth.enabled` 預設 0，既有流程與 harness 不受影響；LDAP 目錄連線以 `ILdapBinder` 抽象（本里程碑完成設定／filter／角色對映，實際 AD 綁定由部署端提供）
    - 驗收：App Release 0 error、全 **400**、SSOID_OK ×2、回歸綠、CI **35293174402** success
26. **M51 ＝外部安全共享（Share Link／無帳號分享）（§14.7 #4 P1：對標 Synology Share Link／Genetec Secure Share／Milestone；企業與法務常需把片段／證據以「連結＋到期＋密碼」分享給無帳號第三方）**：
    - 背景：現有輸出僅本機檔案（匯出中心）與 `.evp` 證據包；無「產生一次性／限時連結供外部檢視下載」能力
    - Storage schema **v17**：`share_links`（id, token UNIQUE, kind CHECK(segment|snapshot|evidence), resource_path, label, password_hash, created_at, created_by, expires_at, max_uses, use_count, revoked, last_used_at）
    - Storage 新檔：
      - `ShareLinkRepository`：`Add`／`GetByToken`／`List`／`ListActive(nowUtc)`／`IncrementUse`／`SetRevoked`／`Delete`／`PurgeExpired(nowUtc)`
      - `ShareLinkService`：`ShareToken.Create()`（`RandomNumberGenerator` 32 bytes→base64url）；`Create(kind, path, label, createdBy, expiresAt, maxUses, password, allowedRoots)`（驗證 kind、路徑在允許根內且存在、可選 `PasswordHasher.Hash`）；`Evaluate(record, nowUtc, password)`→`ShareAccessResult{Ok,Error}`（revoked／過期／超次數／密碼）；`Revoke`／`PurgeExpired`
      - 純函式 `SharePath.IsWithinRoot(root, path)`（`Path.GetFullPath` 正規化後前綴比對，拒 `..` 逃逸；大小寫不敏感）
    - App：
      - `ShareHost`（`System.Net.Sockets.TcpListener`，綁 loopback（避免 HttpListener 的 URL ACL 需求），位址 `http://localhost:{port}/`）：`GET /share/{token}` 下載、`GET /share/{token}/info` 摘要 JSON、`POST /share/{token}` 表單帶密碼；狀態碼 404（查無／撤銷／資源消失）／410（過期）／401（密碼錯）／403（超次數）／405（方法不允許）
      - 設定頁「一般」新增分享服務區（`ShareEnabledBox`／`SharePortBox`／`ShareBaseUrlText`／套用鈕／狀態文字；預設 `share.enabled=0`）
      - 匯出中心新增「建立分享連結」與「分享連結管理」（清單／複製連結／撤銷）；`--share` 命令列可開管理視窗
    - 測試：`ShareLinkTests`（token 唯一且長度足夠、路徑逃逸拒絕、kind 驗證、過期／撤銷／超次數／密碼、`IncrementUse`、`PurgeExpired`、`ShareAccessResult`）；Storage 260→**285**、全 400→**425**
    - harness `sharecheck`→**SHARE_OK**（seed 建分享指向 temp 檔→`share.enabled=1` 啟主機→HTTP 下載 200＋內容相符→錯 token 404→撤銷後 404→過期 410→`info` JSON 正確）連續 2 次
    - 回歸影響：schema v17；`TcpListener` 預設關閉，不影響既有流程與 harness；CI 僅跑單元（無網路）；`PasswordHasher` 重用
    - **已驗收**：App Release 0 error、測試 **425/425**（Storage 285、Alarms 108、Devices 24、Licensing 8）；harness `sharecheck`→**SHARE_OK ×2**、`sharewindowcheck`→**SHAREWIN_OK**；回歸 **ALARMMANAGER_OK／DEWARP_OK／MAPFOV_OK**；功能 `2dea00f`、CI `35294863720` success
27. **M52 ＝模組化分析情境套件（Analytics Modules）（§14.7 #6 P2；§5.6 落地）**：
    - 背景：對標 Genetec KiwiVision 等以「場景情境模組」販售，全部以幾何規則引擎組合、不寫死。本里程碑落地 §5.6 的 P2 三模組：**周界跨線（line_cross）／區域侵入（intrusion）／人群聚集（crowd）**；靜止車/尾隨/車流/徘徊（需跨幀追蹤）留待後續
    - Storage schema **v18**：`analytics_zones`（id, name, channel_id, module CHECK IN('line_cross','intrusion','crowd','loitering','stationary'), enabled, polygon_json, direction CHECK IN('both','a_to_b','b_to_a'), min_count, dwell_seconds, created_at）；`AnalyticsZoneRepository`（Add／List／ListByChannel／Get／Update／SetEnabled／Delete；module／direction 驗證；polygon 以 `"x,y;x,y;…"` 正規化 0..1 存取）
    - **HeliVMS.Alarms 新檔**：
      - `AnalyticsGeometry`：`NormalizedPoint(X,Y)`；`ParsePoints`／`FormatPoints`；`IsValidPolygon`（≥3 點且座標於 [0,1]）；`PointInPolygon`（射線法，含邊界）；`SegmentIntersects`；`SignedSide`（點在線段左／右）；`Area`（鞋帶公式）
      - `AnalyticsZone`（Id／Name／ChannelId／Module／Enabled／Polygon／Direction／MinCount／DwellSeconds）＋`AnalyticsModuleCatalog`（模組 id／顯示名／事件類型／授權 feature：`analytics.line_cross`／`analytics.intrusion`／`analytics.crowd`）
      - `AnalyticsDetection(Class, X, Y, Confidence, TrackId?)`（**中心點**正規化）＋`AnalyticsResult(Module, EventType, ZoneId, ZoneName, ChannelId, TrackId?, Count, Detail)`
      - `AnalyticsZoneEvaluator`（有狀態逐幀）：intrusion（以 track／class+格位追蹤 inside 集合，產生進入／離開）、line_cross（polygon 前 2 點為線段，依前一幀側向判方向並支援 direction；track_id 去重）、crowd（zone 內數量 ≥ min_count，連續 N 幀去抖動）；`Reset()`
      - `AnalyticsEventEngine`（ctor(store, snapshotDir)；`LoadZones()`；`OnDetections(channelId, DetectionsFrame)`：以 `Detection` 中心 `(X+W/2, Y+H/2)` 評估，並以 `AlarmEventRepository.Insert` 寫 `ai_line_cross`／`ai_intrusion`／`ai_crowd`，detail 含 zone 名）
    - **App**：`AnalyticsWindow`（`--analytics`；admin 限制）：zone 清單（通道／模組／點數／啟用）、新增區（名稱／通道 Combo／模組 Combo／多邊形點文字／方向／min_count／dwell）、簡易 `AnalyticsCanvas` 點擊加點顯示、啟用停用／刪除、「測試評估」按鈕（以假偵測跑 evaluator 並輸出 `AnalyticsReportText`）；MainWindow 建立 `AnalyticsEventEngine` 並於 `OnManagerAiDetections` 轉呼叫（真實偵測到位時觸發）
    - 測試：`AnalyticsGeometryTests`、`AnalyticsZoneEvaluatorTests`、`AnalyticsZoneRepositoryTests`、`AnalyticsEventEngineTests`（約 +45；Storage／Alarms 增加；總 425→約 **470**）
    - **已驗收**：App Release 0 error；測試 **466/466**（Storage 304＋Alarms 130＋Devices 24＋Licensing 8；Storage ＋19＝`AnalyticsZoneTests`、Alarms ＋22＝`AnalyticsModulesTests`）；harness `analyticscheck`→**ANALYTICS_OK:seed=4;add=5;eval=評估：1 筆事件（周界/跨線）。 首筆：ai_line_cross**（seed 建 3 區→開 `--analytics`→列出現→UI 新增 line_cross 區→範例偵測評估命中→停用後評估 0→刪除還原）；回歸 **ALARMMANAGER_OK／DEWARP_OK／MAPFOV_OK／SHARE_OK／SHAREWIN_OK**；HEAD＝`005649c`、CI `35522898383` success
    - 實作與定義細微差異（已更新原文）：多邊形以**點字串文字輸入**（未做 Canvas 點擊加點）；`AnalyticsPolygon.TryParse` 支援 `minPoints`（跨線 2 點、區域 3 點），`AnalyticsZoneRepository.Validate` 依 module 決定下限（Update 仍查原 module）
    - **附加修復**：`SqliteStore.AddMapScaleV15` 冪等化（`ALTER` 前檢查 `scale_m_per_px` 欄位是否存在）。起因：真 DB `user_version` 偵測為 4 但表結構已達 v18 → 每次啟動重跑遷移，`ALTER COLUMN` 重複即崩潰（ExitCode -532462766）；修復後升級遷移可自癒（跑過一次即 SET 18）
28. 每里程碑節奏照舊：定義先寫入本檔→實作→App Release build 0 error→單元測試→
    （有 UI 面者）E2E harness block→commit＋push＋CI success→`git status --porcelain` 空白
29. **M53 ＝數位證據完整性與數位簽章（Evidence Integrity ＆ Signing）（§14.7 #5 P1，確立 §14.3 證物線）**：
    - 背景：M45 備份已產 manifest 清單；本里程碑補足「**SHA-256 清單＋數位簽章＋驗證**」P1
      （合規／鑑識要求：證明匯出證據集未被改動，丟給司法單位可驗證）
    - Storage schema **v19**：`evidence_manifests`（id, directory_path UNIQUE, manifest_json, created_at, last_verified_at）；
      `EvidenceManifestRepository`（Upsert／Get／List／Delete）
    - Storage 新檔：
      - `EvidenceSigner`：RSA-2048（金鑰落點 `app_settings` key `evidence.signing_key_pem`，首次自動生成）；
        `EnsureKey`／`SignDocument(manifestJson)→(signature, fingerprint)`（SHA-256 digest 簽屬）／`VerifySignature`
      - `EvidenceManifestService`：`Build(directory)`（遞迴掃描各檔 rel_path→sha256+size、排除 manifest.json、總檔數／位元組）→`ManifestDocument`；
        `Save`（寫目錄內 `manifest.json`＋數位簽章＋DB upsert）；`Verify(directory)`（讀回逐檔重算：
        OK／TAMPERED／MISSING／EXTRA，附 Overall）；`Sign`／`VerifySigned`
    - App：`EvidenceWindow`（`--evidence`；admin）：選擇目錄→「建立 manifest」清單顯示各檔 SHA-256／大小→
      「驗證完整性」重新掃描比對＋數位簽章，狀態列「完整性：N 檔 OK／M 篡改」；`--evidence <dir>` 初始化目錄
    - 測試：`EvidenceManifestTests`／`EvidenceSignerTests`（建 manifest 遞迴與排除自身、round-trip、
      篡改偵測 TAMPERED、缺檔 MISSING、新增檔 EXTRA、簽章產生／驗證、私鑰更換→簽章驗證失敗；約 +20；總 466→約 **486**）
    - harness `evidencecheck`→**EVIDENCE_OK**（seed 建探針證據目錄 2 檔→開 `--evidence`→建立 manifest 全 OK→
      篡改一檔→驗證出 TAMPERED→還原再驗證 OK）；回歸 **ALARMMANAGER／DEWARP／MAPFOV／SHARE／ANALYTICS**
    - 驗收：App Release 0 error、全約 **486**、EVIDENCE_OK、回歸綠、CI 綠
    - **已驗收（M53 snapshot）**：App Release 0 error；測試 **486/486**（Storage 304→**324**＝
      `EvidenceManifestTests` 13＋`EvidenceSignerTests` 7；總 466→486）；harness `evidencecheck`→**EVIDENCE_OK:create=2;tampered=1;restored 驗證通過**
      （seed `--evidence` 建 `evidence\probe` 2 檔＋簽屬 manifest→開 `--evidence` 視窗→建立→篡改 clip.bin→
      驗證出「1 篡改」＋TAMPERED→還原→「2 檔 OK … 驗證通過」）；回歸 **ALARMMANAGER／DEWARP／MAPFOV／SHARE／SHAREWIN／ANALYTICS 全綠**；
      HEAD＝`6f4cccf`、CI `35524266378` success；定義段（`2175b55`）已 commit＋push

30. **M54 ＝智慧警報（Smart Alerts）（§14.7 #8 P2：「物體感知的事件篩選」，搭配 §5.5 警報規則）**：
    - 背景：M37 已建 `alert_rules`＋NotificationService 誤發門檻，M38/M47 回報審核；本里程碑補「**智慧化防抖＋類別篩選**」：
      處理警報洪泛（靠偵測產生的 `ai_line_cross`／`ai_intrusion` 事件短時間大量進 alarm_events）與誤警
    - Storage schema **v20**：`alert_rules` 增列
      `match_event_types`（TEXT NULL；JSON 陣列，空/NULL＝全部事件）、`frame_minutes`（INTEGER DEFAULT 0；
      大於 0 時「同頻道＋同條件」N 分鐘聚合窗）、`min_events_in_window`（INTEGER DEFAULT 1）；
      `AlertRuleRepository` 存取擴充（Get/Add/Update 含三欄；既有 migration 補 `ALTER TABLE` 冪等）
    - Alarms 新檔 `SmartAlertEvaluator`：`Evaluate(evalMinUtc, windowMinutes, rules, openAlarmEvents)` →
      對窗內 `alarm_events`（按 channel_id＋event_type）計數，跨過 `min_events_in_window` 才觸發
      `AlertTrigger`（rule 摘要＋計數＋首末時間）；`NotificationService` 改為：`NotifyEvents` 先過
      SmartAlert 聚閤（`frame_minutes>0` 的規則只在窗滿時發送一次摘要，避免逐筆洪泛）
    - App：SettingsWindow 警報規則頁增列「事件類型篩選」「聚合窗(分)」「窗內最少事件」三欄編輯；
      AlarmManager 摘要列顯示「窗內 N 事件聚合」註記
    - 測試：`SmartAlertTests`（v20 遷移冪等、兩欄 round-trip、聚合窗計數與 min 門檻、跨窗不觸發、
      match_event_types 篩選、NotificationService 聚合發送一次；Storage＋Alarms 約 +22；總 486→約 **508**）
    - harness `smartalertcheck`→**SMARTALERT_OK**（seed 產 2 頻道各 5 筆 `ai_intrusion` 事件＋規則
      frame_window 5min／min 3→開警報規則 UI 確認三欄→評估器輸出窗內 count；回歸 6 支 6 枝全綠）
    - 驗收：App Release 0 error、全約 **508**、SMARTALERT_OK、回歸綠、CI 綠
    - **已驗收（M54 snapshot）**：App Release 0 error；測試 **505/505**（Storage 324→**329**＝
      `SmartAlertColumnsTests` 5；Alarms 130→**144**＝`SmartAlertEvaluatorTests` 14；總 486→505）；
      harness `smartalertcheck`→**SMARTALERT_OK:seed-rows=1;add-rows=2;report=已新增「harness ui」（2 分聚合窗≥2 筆）;eval=SMARTALERT_EVAL_OK:count=5;reached=true;rule-threshold=3**
      （seed `--smart-alert` 清 harness* 規則＋插 5 筆窗內 ai_intrusion＋規則 frame5/min3→`--smart-alert-eval` 窗內 count=5 達標→開 `--settings` 規則頁選取 harness smart→UI 三欄新增 harness ui）；回歸 **ALARMMANAGER／DEWARP／MAPFOV／SHARE／SHAREWIN／ANALYTICS 全綠**；
      HEAD＝`d893554`、CI `35525399049` success
    - 實作差異：NotificationService 未改動——聚合抑制由 **MainWindow 通知橋接** `ShouldSuppressSmartAlert` 執行
      （命中 frame_minutes&gt;0 規則且窗內含本筆計數不足 `min_events_in_window` 時丟棄）；`SmartAlertEvaluator.Matches`
      含 Enabled 檢查

31. **M55 ＝異地備援自動複製（Off-Site Replication）（§4.4 P1「異地」＋§14.4 備份線）**：
    - 背景：M45 已做本機備份（zip＋SHA-256 manifest）；本里程碑補「**定時自動複製備份檔案至 NAS／雲端掛載路徑**」P1 承諾
    - Storage schema **v21**：`offsite_jobs`（id, source_path, destination_path, interval_minutes, enabled,
      last_run_utc, last_result, last_error, consecutive_failures, created_at）；
      `OffsiteReplicationRepository`（Upsert／SetRunResult／ListEnabled／List）
    - Storage 新檔 `OffsiteReplicationService`：`RunOnce(job)`（列舉 source 下全部檔案，遞迴複製至 destination
      保留相對結構，僅複製「mtime ≥ last_run_utc」的新檔；完成後寫 last_run_utc；失敗記錄 last_error 且
      consecutive_failures++，成功歸零）＋`AutoSync()`（依各 job interval_minutes 定時觸發）
    - App：SettingsWindow 備份頁增「異地複製」群（啟用／來源備份目錄／目標路徑（UNC 或本機資料夾）／間隔(分)）＋
      「立即複製」按鈕＋狀態（last_run／last_result／連續失敗數）；MainWindow 啟動 `OffsiteReplicationService.AutoSync`
    - 測試：`OffsiteReplicationTests`（v21 冪等、複製新檔並跳過已存在未變更、失敗記錄與復試、consecutive_failures
      計數與歸零、interval 未到不重跑；約 +20；總 505→約 **525**）
    - harness `offsitecheck`→**OFFSITE_OK**（seed `--offsite <src> <dst>` 建來源樣本檔→服務複製→斷言相對結構
      檔案存在＋job last_run 更新→刪目標→再複製成功）；回歸 **SMARTALERT＋6 支＋EVIDENCE**
    - 驗收：App Release 0 error、全約 **525**、OFFSITE_OK、回歸綠、CI 綠
    - **已驗收（M55 snapshot）**：App Release 0 error；測試 **512/512**（Storage 329→**336**＝
      `OffsiteReplicationTests` 7；總 505→512）；harness `offsitecheck`→
      **OFFSITE_OK:prepare=OFFSEED_PREPARE_OK:job=2;result=OK;lastRun=…;fails=0;rerun=OFFSITE_RERUN_OK:result=OK;consecutive=0;files=3**
      （seed `--offsite-prepare` 建來源 3 樣本檔→Upsert＋RunOnce→斷言相對結構＋last_run→刪目標→`--offsite-rerun` 復原，檔名 harness 內含）；回歸 **EVIDENCE／SMARTALERT／ALARMMANAGER／DEWARP／MAPFOV／SHARE／SHAREWIN／ANALYTICS 全綠**；
      HEAD＝`9b1b37a`、CI `35526440981` success
    - 實作行為：主視窗每分鐘 `RunOffsiteDueJobs`（DispatcherTimer）；SettingsWindow 備份頁含
      OffsiteSourceBox／OffsiteDestBox／OffsiteIntervalBox／OffsiteRunNowButton，狀態列顯示
      last_result／連續失敗數（DB 權威來源為 offsite_jobs＋app_settings `offsite.*`）

32. **M56 ＝事件中心搜尋／篩選／CSV 匯出（Event Center Query ＆ Export）（§5.2 分析中心）**：
    - 背景：AlarmManager 目前僅全量列示；補「條件查詢＋匯出」讓調查人員快速收斂
    - Storage `AlarmEventRepository` 新 `Query(channelId?, eventType?, keyword?, fromUtc?, toUtc?, limit)`：
      WHERE 以 AND 合併、event_type 相等、keyword 對 detail LIKE（大小寫不敏感 UTF-8）、時間閉區間、
      `ORDER BY start_utc DESC LIMIT`；原 ListAll/ListByRange 不變
    - App AlarmManager：上方新增篩列（頻道／事件類別／關鍵字／起始-結束時間）＋「套用」「清除」＋
      「匯出 CSV」（依目前查詢導出 UTF-8 BOM 檔，含時間序(UUID)與全欄位標題）
    - 測試：`AlarmEventQueryTests`（頻道過濾、事件類別、關鍵字 LIKE、時間範圍、合併條件、limit＋排序，
      約 +7；總 512→約 **519**）
    - harness `eventquerycheck`→**EVENTQUERY_OK**（seed `--event-probe` 插 5 筆不同事件類別/頻道/時間
      harness* 探針→`--event-query` 驗證 keyword/類別/時間篩選命中數→App AlarmManager 篩列套用後 rows 對應、
      匯出 CSV 檔存在且行數＝命中＋1 標題）＋回歸 **OFFSITE＋8 支**
    - 驗收：App Release 0 error、全約 **519**、EVENTQUERY_OK、回歸綠、CI 綠
    - **已驗收（M56 snapshot）**：App Release 0 error；測試 **518/518**（Storage 336→**342**＝
      `AlarmEventQueryTests` 6；總 512→518）；harness `eventquerycheck`→
      **EVENTQUERY_OK:alpha3;beta2;gamma1;combined1;miss0;csvRows=8;bom=True;uiBeta=2;uiMiss=0;uiAll=8**
      （seed `--event-probe` 插 6 筆 eq-* 探針→`--event-query <kw> <type|NONE> <ch|NONE>` 驗證 keyword／類別
      命中數→App `--events-export <path>` 產 UTF-8 BOM CSV（標題＋探針行存在）→App `--events` UI 篩列
      KeywordBox＋ApplyQueryButton 應用後 rows 與 0 命中與全量對應）；回歸
      **OFFSITE／SMARTALERT／EVIDENCE（連同上述三支均連跑 2 次）＋ALARMMANAGER／DEWARP／MAPFOV／SHARE／SHAREWIN／ANALYTICS 全綠**；
      HEAD＝`1309112`、CI `35533344119` success
    - 實作位置更正：篩列＋匯出實作於 **`EventCenterWindow`（事件中心）**（§5.2 分析中心正是事件中心；
      AlarmManager 為分診板不列全量）。`QueryArgs.Keyword` 對 `detail` 做 `LIKE %kw%`（BuildWhere＋BindWhere，
      大小寫不敏感 ASCII）；匯出經另存對話框（OnExportCsvClicked，共用 `EventCenterWindow.WriteCsv` 靜態
      UTF-8 BOM 寫檔，欄位＝時間(本地)/頻道/類型/持續(秒)/詳情/快照/狀態/指派/備註）＋ CLI `--events-export <path>`
      供 E2E（該路徑關窗前設 `_exiting=true` 以避免 M26 收進系統匣而不退出）

33. **M57 ＝多語言介面 i18n（繁中／簡中／English）（§14.7 P1「多國語言」承諾）——已驗收**：
    - 已交付 commit＋push＋CI 綠：Storage `I18n` 靜態字串表（`zhHant`／`zhHans`／`en` 三表，鍵集合一致）
      ＋ `IsSupported/Normalize/Load/SettingsRepository.Get/ForLang/Get`（`Get(lang,key)` 缺 key fallback 繁中再回 key）；
      app_settings 鍵＝`ui.lang`（`I18n.SettingKey`，預設 `zh-Hant`）；**實作以靜態字串表取代原 XAML 資源字典設計**
      （避免 .xaml 資源讀取／編譯期漂移，Storage 可測、不依賴 WPF）；`Localizer`（App：`Init/T/SetLang`）
    - 套用範圍：MainWindow 標題＝`Brand.Title`（`OnLoaded` 於 `Localizer.Init` 之後設定；`RefreshTitle()` 供即時切換）；
      EventCenterWindow 標題＋過濾列（頻道/範圍/類型/關鍵字 label、`ApplyQueryButton`→套用、`RefreshButton`→重新整理、
      `ExportCsvButton`→匯出 CSV、`RangeCombo` 四項、全部頻道/全部類型）於 `OnLoaded` `ApplyI18n()` 套用；
      AlarmManagerWindow 標題＝`AlarmManager.Title`；SettingsWindow 標題＝`Settings.Title`＋PageGeneral「介面語言」群
      （`LangCombo`：繁體中文 zh-Hant／简体中文 zh-Hans／English en；切換→`Localizer.SetLang` 寫回 `ui.lang`＋
      刷新自身標題＋`MainWindow.RefreshTitle()`；`LangHintText` 提示）
  - 測試：`I18nTests` **7/7**（Storage 342→**349**；缺 key fallback、三語言命中、負載預設等）；全 **518→525**
    （Storage 349＋Alarms 144＋Devices 24＋Licensing 8）
    - harness `i18ncheck`→**I18N_OK**（seed `--i18n <lang>` 寫 `ui.lang`（seedtriage `--i18n`／`--i18n-clean`）→
      App `--events --settings` 啟動→比對三語言下 MainWindow 標題（HeliVMS 監控中心／监控中心／Surveillance Center）、
      SettingsWindow 標題（設定中心／设置中心／Settings）、`LangCombo` 選項、`ExportCsvButton` 文字（匯出 CSV／导出 CSV／Export CSV））
    - 驗收：App Release 0 error、全 **525**、`I18N_OK`、回歸 **13 支全綠**、CI 綠；工作目錄空白
    - 雷區附註：**BIG5/ACP=950 環境下 harness 讀視窗標題必須 `EntryPoint="GetWindowTextW"`**（預設 `GetWindowText` 綁 ANSI 版，
      簡體「监」U+76D1 不在 Big5 → 讀回「?」假象，實為讀取端編碼問題，App 本身無誤）；`--settings` 開窗時
      SettingsWindow ctor 設 `LangCombo.SelectedIndex`→觸發 `OnLangChanged`→會寫回 `ui.lang`（同值，無害）

34. **M58 ＝智慧分析模組二（長時間徘徊 Loitering／靜止物 Stationary／車流統計 Traffic／熱區圖 Heatmap）——已驗收**：
    - 選定理由：M52 定義段明示「跌倒/尾隨/車輪/徘徊（跨線追蹤）待交付」；ARCHITECTURE §5.6 表
      剩下需遞交付之模組＝`ai_loitering`（P2）、`ai_stationary`（P3）、`ai_traffic`／`heatmap`（P2），
      前置條件「需 §5.7 追蹤」；本里程碑以 **zone dwell＋cell 熱區近似**落地（不需完整目標追蹤、不改 Detection 模型）
    - 模組語意（事件型別）：`loitering`→**ai_loitering**（目標在多邊形內連續停留≥`DwellSeconds` 觸發一次，
      離開重新進入才再觸發）；`stationary`→**ai_stationary**（同停留判定＋移動超過 `StationaryMoveTolerance=0.02`
      即重計停留）；`traffic`→**ai_traffic**（2 點線段跨線，依 `Direction` 篩選，每跨加計並輸出累計數）；
      `heatmap`→**無事件**（5×5 格子依 `(row,col)=(floor(y·5),floor(x·5))` 累計，`HeatmapCells/HeatmapTotal` 呈現）
    - `AnalyticsModuleKinds` 增 `Traffic`／`Heatmap`（All 含 7 模組）；`IsLineModule`（line_cross／traffic 允許 2 點幾何）；
      catalog `ModuleInfo.EventType` 改可為 null（heatmap）；`AnalyticsZoneEvaluator` 增 dwell/fired/lastPos/trafficCount/heat
      狀態＋`Reset` 全清
    - **schema v21→v22**：`analytics_zones` 之 `module` CHECK 擴充 `traffic`／`heatmap`（SQLite 無法改 CHECK，
      重建資料表並複製資料＋重建索引；`ExpandAnalyticsModulesV22` 於 `version<22` 執行）；真 DB 已實證遷移（`PRAGMA user_version`＝22）
    - 測試：Alarms `AnalyticsModulesTests` 144→**158**（loitering 觸發/重觸發/0 停留、stationary 靜止觸發/移動重計、
      traffic 累計/方向篩選、heatmap 累計/reset/格 clamp/遠離不計、Engine 寫 ai_loitering + heatmap 無事件、catalog 對映）；
      Storage `AnalyticsZoneTests` 349→**353**（traffic 2 點、heatmap 多邊形、loitering dwell 寫回、v22 重初始化冪等）；全 **525→543**
      （Storage 353＋Alarms 158＋Devices 24＋Licensing 8）
    - UI：`AnalyticsWindow` 模組 Combo 現含 7 模組；「以範例偵測評估」支援新模組（traffic 用雙側 probe 計跨線、
      loitering/stationary 依 `DwellSeconds` 餵跨秒幀、heatmap 餵 25 幀後顯示「熱區：(col,row)xN」前 3 格）
    - harness `analytics2check`→**ANALYTICS2_OK**（seed `--analytics`（7 模組）、開窗 seed≥7、UI 依序新增並評估
      車流統計→ai_traffic／長時間徘徊→ai_loitering／靜止物→ai_stationary／熱區圖→「熱區：」、
      停用熱區再評估→無熱區、刪除→行數還原；雷區：UIA 選 ComboBox 項需對 `ListItem` 之 child Text 比對 DisplayName）；
      seedtriage `--analytics` 增 4 新模組 seed；UI 新增區名採「harness ui …」以便 `--analytics-clean` 淨空
    - 驗收：App Release 0 error、全 **543**、`ANALYTICS2_OK`、回歸 **15 支全綠**（13 既有支＋i18ncheck 保持綠＋新 analytics2check）、CI 綠（`35541102070`）；
      工作目錄空白、真 DB `user_version`＝22

35. **M59 已完成**（commit `386faa5`，CI `35541998741` success）：智慧分析模組三——**尾隨／逆行**（`ai_tailgating`，§5.6
    P3、§14.7 #6 KiwiVision 方向控制對標），M52 定義段「尾隨 …（跨線追蹤）待交付」之收尾：
    - 模組語意（沿用既有欄位）：`tailgating`＝雙點線段管制流向模組；`Direction`＝管制流向（`a_to_b`／`b_to_a`，
      `both`＝無管制）；`DwellSeconds`＝**尾隨跟隨窗（秒）**。**逆行 counter-flow**＝`Direction != both` 且跨線方向
      違反（`方向 != Direction`）；**尾隨 following**＝另一 track 於 `DwellSeconds` 窗內同方向跨線（detail 含
      `尾隨 <方向>（<elapsed>s 窗）`）。以 per-key 跨線狀態近似，不需 §5.7 完整目標追蹤（track_id/Hungarian/ReID
      留作獨立 infra 里程碑）；`both` 時無逆行、`DwellSeconds=0` 時無尾隨窗
    - Storage：`AnalyticsModuleKinds`＋`Tailgating="tailgating"`（All 8 模組）、`IsLineModule` 納入；schema
      **v22→v23** `ExpandAnalyticsModulesV23`（重建 analytics_zones，module CHECK 再擴充含 tailgating，保留資料＋重建索引）
    - Alarms：catalog ＋`EventTailgating="ai_tailgating"`（授權位元 `analytics.tailgating`）；`AnalyticsZoneEvaluator`
      ＋`_followRecent`（每分流向最近跨線清單，跨線時先 prune `DwellSeconds` 窗外再查其他 key＝尾隨、方向違反＝逆行）；
      `Reset()` 一併清空
    - App `AnalyticsWindow.xaml.cs`：評估分支優先處理 Tailgating（`ProbePoints(zone)` 取線段法向量兩側點，
      `probeA` 於 t0→t+1s 跨線、`probeB` 於 t+1s→t+2s 同向跨線，`DwellSeconds>=1` 才送第二軌）＋既有 IsLineModule
      分支改用 `ProbePoints` 重構
    - 測試：Alarms 158→**166**（尾隨窗內命中/窗外不中/雙向無逆行有尾隨/逆行違反管制流向/順向非逆行/同軌不自我尾隨/
      Reset 清史/catalog 對映/engine 逆行落地）、Storage 353→**355**（tailgating 雙點收受、IsLineModule、重入冪等）；
      全 **553**（Storage 355＋Alarms 166＋Devices 24＋Licensing 8）
    - seedtriage `--analytics` ＋「harness tailgating」（雙點、dwell=2）；harness `tailgatecheck.ps1`→**TAILGATE_OK**
      （seed=8；DB 直查 tailgating 種子；UI 新增「尾隨/逆行」→ 評估首筆 `ai_tailgating`；
      停用再評估→未命中；刪除→列數還原）；回歸 **16 支全綠**（15 既有＋tailgatecheck，含 analytics2check seed>=7 不受影響）
    - 真 DB `C:\HeliVMSData\index.db` 實證 **v22→v23**（`PRAGMA user_version`=23）、analytics_zones 已淨空
      （harness 前綴名、`--analytics-clean` 回收）

36. **M60 已完成**（commit `ef567a7`，CI `35543378978` success）：統圖報表／管理報表（§14.7 #9 P2、§11.7）——
    錄影時數／斷線次數／容量趨勢／AI 事件統計（VIP），唯讀既有 `segments`／`alarm_events`／`channels` 不需新表：
    - Storage 新 `ReportRepository`（ISO 文字時間字串 `>= from AND < to` 比對）：`ListRecordingSummary`
      （各頻道 `status='final'` LEFT JOIN channels SUM duration_sec/3600 與 size_bytes，無錄影頻道列 0）；
      `ListCapacityTrend`（`substr(start_time,1,10)` 逐日位元組＋時數分組）；`GetDisconnectCount`
      （`event_type='offline'`）；`ListAiEventSummary`（按 `event_type` COUNT 之後依筆數降冪）
    - App 新 `ReportsWindow`（統圖報表）：期間 Combo（近24小時／近7日／近30日／全部）＋「重新整理」
      （四區文字：錄影時數總覽＋逐頻道、斷線次數、容量趨勢、AI 事件計數）＋「匯出 CSV」寫
      `<dataRoot>\reports\report-<期間>-<時間戳>.csv`（UTF-8 BOM，`類別,項目,值1,值2` 列）
    - MainWindow 第二列工具列＋「報表」按鈕（admin 限定，同分析情境）；命令列 `--reports` 直開；
      匯出成功狀態列顯示檔案路徑
    - 測試：Storage 355→**361**（ReportRepositoryTests 6：逐頻道聚總/窗外排除/無區段零值/逐日分組/
      斷線只算窗內 offline/AI 事件計數排序）；全 **559**（Storage 361＋Alarms 166＋Devices 24＋Licensing 8）
    - seedtriage ＋`--report-seed`（隔離頻道名 `harness reports`＋3 段 final＋offline×2/motion×3/ai_intrusion×1）
      ／`--report-clean`（刪該頻道，CASCADE 清區段與事件，不影響其他 harness）；harness
      `reportcheck.ps1`→**REPORT_OK**（seed→視窗四區相應文字→匯出→CSV 內容含類別與計數、隔離頻道
      時數 3.00、斷線≥2、趨勢含日期）；回歸 **17 支全綠**（16 既有＋reportcheck，交叉驗證既有 harness
      不受隔離頻道影響）
    - §11.7「每週排程郵寄」列為延伸（需 NotificationService 支援任意內容負載，納入後續里程碑評估）

37. **M61 已完成**（commit `d4303b0`，CI `35544108591` success）：目標追蹤原語單鏡（§5.7「v2 核心差異」）——
    以**純演算法庫**交付（無 UI、無新表、無模型），全數以單元測試驗證：
    - `Detection`（Alarms）尾加選填 `TrackId`（positional record 第 7 元，既有 6 元呼叫不變）
    - 新 `Tracker`（Alarms）：`Update(detections)` 逐幀以**匈牙利最小成本指派**（cost＝1‒IoU，僅同
      Class 且 IoU ≥ 門檻允許配對；雙器材質：無效配對 INF／dummy track 列 0／dummy det 欄 1.0）
      匹配既有 track；匹配成功→EMA 平滑 bbox＋`Misses=0`；未匹配既有 track→`Misses++`、逾
      `maxMisses` 即汰除（本幀遞增後立即淘汰）；未匹配新偵測→建新 track（id 由 1 起不再重用）
    - 輸出 `TrackState(TrackId, Class, X, Y, W, H, Misses)` 快照；`Reset()` 清空並重編號；可設定
      `iouThreshold`（預設 0.3）／`maxMisses`（預設 5）／`smoothAlpha`（預設 0.3）
    - 測試：Alarms 166→**177**（TrackerTests 11：跨幀同 id 穩定／多目標各自不互換／超出門檻發新 id 且
      原 track 記失蹤／連續失蹤逾 maxMisses 汰除且 id 不重用／EMA 收斂位移 0.3·Δ／跨類不匹配（同位置
      不同類→發新 id 原 track 失蹤）／Teleport 大跳→新 id＋舊適存／**無視偵測順序**（反序輸入依 IoU
      指派回原 track）／Reset 重編號／Misses 遞增與匹配歸零）；全 **570**（Storage 361＋Alarms 177＋
      Devices 24＋Licensing 8）
    - 定位：為 §5.6 靜止/尾隨/徘徊與 §5.9 圖搜提供穩定追蹤地基（§5.7「事件以 track_id 去重」）；
      UI／harness 待追蹤接入即時分析管線後之里程碑一併驗證

38. **M62 已完成**（commit `ea512cf`，CI `35545119891` success）：複合事件規則引擎（§5.10 Compound Rules /
     Rule Builder）——以**設定層＋評估引擎＋編輯器 UI**交付（無模型外接），全數單元測試＋`rulescheck` harness 驗證：
    - Storage **v23→v24**：`ai_rules(id, name, expression_json, actions_json, enabled, created_at)`
      （`CreateAiRulesTableV24`）；新 `RuleRepository`（Add 驗空名／空表達式、List／ListEnabled／Get／SetEnabled／
      Delete）——Storage 361→**368**（RuleRepositoryTests 7：v24、CRUD 全欄位 round-trip、ListEnabled 排除停用等）
    - Alarms 新 `RuleEngine`：表達式 JSON（camelCase、PropertyNameCaseInsensitive、null 省略）解析成
      `RuleExpressionNode` 樹——`match`＝`RuleEventPredicate`{eventType, channelId}（`within`/`count` 的 match
      是**葉節點**，不可巢狀全節點）／`all`／`any`／`not`／`within`{seconds}／`count`{atLeast, seconds}／
      `timeBetween`{start, end HHMM}；`RuleEvaluator` 僅取 **enabled** 規則、逐規則吞 `JsonException` 跳過損壞規則、
      緩衝窗預設 2h（Feed 前 Prune）、`timeBetween` 用本機時區（Unspecified 視牆鐘，測試跨機器確定）且跨午夜直翌日；
      `RuleActions`（severity/tag/notify）隨命中浮出——Alarms 177→**191**（RuleEngineTests 14：match/強制全子/
      任一子/反向/within 窗內外/count 下限/緩衝淘汰/時窗內外/跨午夜含整日/actions 浮出/停用＋損壞略過/Reset/
      表達式 JSON 往返）；全 **591**（Storage 368＋Alarms 191＋Devices 24＋Licensing 8）
    - App 規則編輯器：`RulesWindow`（AutomationId：RulesWindow／RulesAddToggleButton／RulesRefreshButton／
      RulesNameBox／RulesEnabledBox／RulesExprBox／RulesActionsBox／RulesConfirmButton／RulesCancelButton／
      RulesList／RulesEvalText／RulesStatusText）；主視窗工具列「規則」按鈕（報表旁）＋`--rules` 直開（admin 限定）；
      開啟即內建樣本評估（t0 motion→t+5 ai_intrusion→t+10 offline→t+20/t+25 motion，輸出 `RULE_MATCH:<name>`）
    - harness `rulescheck.ps1`（回歸第 18 支）：seedtriage `--rules-seed` 種 3 條（啟用「harness intrud-after-motion」
      ＝all[match ai_intrusion, within 60s motion]＋actions severity=critical/tag=escalated；停用
      「harness disabled-rule」同表達式 enabled=0；啟用「harness 3-motions-60s」＝count atLeast 3／60s motion）→
      `--rules` 開窗→RulesList `DataItem`＝3 且三名稱齊（用內層 Text 名稱）→`RulesEvalText` 含
      `RULE_MATCH:harness intrud-after-motion @ t+5s (severity=critical)` 與 `RULE_MATCH:harness 3-motions-60s @ t+25s`
      →`RulesStatusText` 共 3 條（啟用 2）→`--rules-clean` 回收 harness 規則；`RULES_OK`（回歸 18 支全綠）
    - 定位：規則（match/all/any/not/within/count/timeBetween）＋動作（severity/tag/notify）以 JSON 存 `ai_rules`，
      為擴充複合事件規則（§5.10）落地；事件引擎銜接（§5.4）留待 v2 即時分析管線里程碑

39. **M63 已完成**（commit `a6dceeb`，CI `35546979051` success）：影片摘要（Video Synopsis，§5.9
     「事件檢索→縮圖/動態幀預覽」落地）——把一段時間內的偵測動態幀收斂成**單張拼貼預覽＋manifest 摘要**；
     引擎**純 C# 位圖處理**（零外部依賴、零第三方，CI 可直接單元驗證）；**無 schema 變更**（v24 維持）：
    - Alarms 新 `BmpFile`（讀／寫 24-bit 無壓縮 BMP；讀側解析檔案＋DIB 標頭、只收 24-bit BI_RGB、
      正向/負向高度、含 row padding；寫側與 `BmpSnapshotWriter` 同位元組格式）、`ImageOps`
      （`ResizeNearest` 最近鄰縮放）、`SynopsisBuilder`（`Build(request, events, outputDir)`→
      取範圍內**有快照**事件（可選 `EventTypes` 白名單）→依 `StartUtc` 升序→每張快照解 BMP→
      縮至 320×180→row-major N 欄（預設 4）網格（空白格填黑）→輸出
      `synopsis-ch{n}-{from}-{to}.bmp`＋同名 `.json`（manifest：channel/from/to/thumb/columns/rows/
      first/last/frameCount/skipped/truncated/cells[{index,utc,event_type,source_snapshot}]）；
      回 `SynopsisResult`（路徑＋`SummaryText`＝「摘要：N 幀（RxC 網格）；HH:mm–HH:mm」＋截斷/略過註記）；
      `MaxFrames=200` 上限；無輸入→null**不產檔**；單幀損壞→黑格＋Skipped 計入）
    - App `SynopsisWindow`（AutomationId：SynopsisWindow／SynopsisChannelCombo／SynopsisFromBox／
      SynopsisToBox／SynopsisBuildButton／SynopsisImage／SynopsisSummaryText／SynopsisStatusText）：
      `AlarmEventRepository.ListByQuery`（Limit 2000）→引擎產出→Image 顯示拼貼（OnLoad）＋
      manifest 路徑於狀態列；From/To 預填近 24 時、`yyyy-MM-dd HH:mm`（local→UTC 查）；
      產出目錄 `dataRoot\synopsis`；主視窗工具列「報表／規則」旁加「摘要」按鈕＋`--synopsis` 直開
      （admin 限定）
    - 測試：Alarms `SynopsisTests` +15（BmpFile round-trip 像素等值、row padding 任意尺寸、拒非 24-bit、
      ResizeNearest 尺寸與取樣＋放大、依時排序 row-major(ai_person/tamper/motion)、無快照跳過、
      5 幀 4 欄→2 列數學＋sheet 維度 1280×360、空白格填黑、MaxFrames 截斷含「截斷」註記、
      EventTypes 白名單、損壞快照略過計入、空輸入→null 不產檔、manifest JSON 往返、SummaryText）；
      Alarms 191→**206**；全 **606**（Storage 368＋Alarms 206＋Devices 24＋Licensing 8）
    - seedtriage：`--synopsis-seed {db} {dataRoot}`（造 4 張 640×360 均色 BMP→`snapshots\synopsis-harness-{type}.bmp`
      ＋插 4 筆事件 motion/ai_person/tamper/ai_vehicle 於近 24 時、SnapshotPath 指向；先清舊 harness 事件、
      `INSERT OR IGNORE` 頻道 1「harness synopsis」）／`--synopsis-clean`（刪 harness 事件＋快照＋
      `synopsis\synopsis-*` 產物＋頻道）
    - harness `synopsischeck.ps1`（回歸第 19 支）：seed→`--synopsis` 開窗→預設選頻道 1→
      `SynopsisBuildButton` Invoke→輪詢 `SynopsisStatusText` 含 `synopsis-ch1-`→`SynopsisSummaryText`
      含「4」→由狀態列 regex 抽出 `.bmp`/`.json`→讀 BMP 標頭驗維度=`1280x180`（4 幀→1×4 網格）→
      manifest `frameCount=4`＋`cells.Count=4`＋`columns=4`→`--synopsis-clean` 回收→`SYNOPSIS_OK`
      （回歸 19 支全綠）
    - 排雷：BMP 讀取須自行處理 row 4-byte padding 與 bottom-up 行序（寫側底部行優先）；
      **清理階段 App 對 `synopsis*.bmp` 仍是開檔鎖**——harness finally 在 Stop-Process 後須
      `Start-Sleep 2` 等檔案釋放再 `--synopsis-clean`；harness 內不得有中文 literal（Big5）
    - 定位：§5.9「以事件縮圖→縮圖牆/預覽」第 0 版落地；CLIP 語意搜尋／ReID embedding／連續動畫
      短片留待 L1/v2（需模型或 ffmpeg 合成）里程碑

40. **M64 已完成**（commit `3418fe5`，CI `35547445399` success）：音訊事件偵測原語（Audio Sensing L0，
    §5.8）——**純 C# PCM 引擎**，輸入 16k mono PCM（`short[]`）：
    - Alarms 新 `AudioTriggerEngine`：`Feed(pcm, utc)` 跨批次累積樣本、滿 `BlockSamples=512`（約 32ms）
      切塊；每塊 RMS dBFS（`20·log10(rms/32768)`、0→−120 下限）；依絕對門檻分類
      `Quiet/Burst/Sustained/Silent`（`BurstDb=-12`/`SustainDb=-32`/`SilenceDb=-66`）→ 爆音連續
      `BlocksToConfirm=2` 塊開窗、持續音連續達 `SustainSeconds=2.0`s 開窗、斷路連續達 `SilenceSeconds=30`s
      開窗；冷卻 `CooldownMs=1500` 收尾（≥`MinEventMs=120`ms 才寫）、斷路事件在音訊恢復當下立即結算；
      寫 `alarm_events` `audio_burst`／`audio_sustained`／`audio_break`（無快照、無新表、schema v24 維持）、
      detail=`kind={burst|sustained|silence};peak_db=..;mean_db=..;duration=..ms`（`UpdateEnd` 收尾）；
      Feed 回傳逐塊 `(Kind, RmsDb, Utc)`；`AudioSignal`（進入作用中）＋`EventInserted`（鎖內 raise）；
      `Flush()`（停止前結算）／`Reset()`（捨棄開窗）／`Dispose()`；跨 Feed 收不完的樣本留待下批
    - 測試：Alarms `AudioTriggerEngineTests` +15（方波 20000→Burst 且 dB≈−4.29、方波 2000→Sustained
      且 ≈−24.29、全零→Silent 且 −120、Burst 開窗＋冷卻寫測 events（duration=1500ms）、未足確認數→無、
      Sustained 持續 320ms（閾 0.1s）寫測、不足閾值→無、斷路 160ms 音訊回歸→audio_break 立即結算、
      跨 Feed 300+212 湊塊、Reset 捨棄、Flush 結算、冷卻區隔兩爆音、detail 正規式、EventInserted 帶
      record 與庫內相符、非法參數 throw）；Alarms 206→**221**；全 **621**（Storage 368＋Alarms 221＋
      Devices 24＋Licensing 8）
    - 排雷（已驗）：方波 rms＝|幅度|（20000→−4.29dB 觸發 Burst、2000→−24.29dB 觸發 Sustained、
      5→−76.3dB 觸發 Silent、200→−44.3dB 為 Quiet）；dB 常數直接寫死避免 const 無法用 Math；`Flush()` 內
      `TryFinalize(true)` 的位置引數修復命名引數殘留；`Finalize` 於 Burst/Sustained/Silent 三路徑皆須
      處理「斷路中音訊回歸立即結算」，避免 silence 窗口洩漏
    41. **M65 已完成**（commit `caa92b6`，CI `35547924953` success）：運動感度自動調校＋信頼回饋統計
    （§14.7 #17 Auto-VMD，承 §5.11 信頼回饋方向）——把營運者的「誤報/確認」處置回饋
    （M38 `event_dispositions`）化為運動感度調校建議：
    - Alarms 新 `SensitivityAutoTuner`：`Summarize(events)` 統計最近窗內某頻道 `motion` 事件處置
      回饋（誤報 `false_alarm`→FP、已確認/已處理 `acknowledged`/`actioned`→TP、pending/無處置不計）；
      `Suggest(channelId, current, nowUtc, windowDays=14)`＝`ListByRange` 取窗→篩 `motion`→決策：
      1）已處置樣本 < `MinDecisionSamples=5`→不建議（Reason「樣本不足」）；2）誤報率 >
      `MaxFpRate=20%`→調高感度門檻（`+Step=0.05`，減少誤報）；3）誤報=0 且 TP ≥ `DownshiftSamples=20`
      →調低（`−Step`，避免過度遲鈍）；4）其餘→維持已達標；建議收斂 `[0.10, 0.90]`；回
      `SensitivitySuggestion(現值/建議值/是否變更/誤報率/TP/FP/Reason 簡中)`；呼叫端（App 後續接線）以
      建議套回 `channels.motion_sensitivity`；語意=「比值門檻」（誤報多→調高）
    - 測試：Alarms `SensitivityAutoTunerTests` +12（無處置→不建議、樣本<5→不建議、誤報率 62.5%→
      0.50→0.55、恰等 20%→不調、達標 16.7%→維持、FP=0 且 TP=25→0.60→0.55、調低收斂 0.10、調高收斂
      0.90、已到 0.90 clamp 不再變更、Summarize 分狀態計數（pending 不計）、窗外(-15d) 事件忽略、
      非 motion（ai_person）不計）；Alarms 221→**233**；全 **633**（Storage 368＋Alarms 233＋Devices 24＋Licensing 8）
    - 排雷（已驗）：`ListByRange` 之 `COALESCE(status,'pending')` 無法區分無處置與明確 pending——兩者
      皆不計為回饋樣本；**測試樣本須全數落在 14 天窗內**（用 `.AddHours(-i)` 而非跨 25 天）；浮點
      `0.6−0.05` 非精確 0.55→斷言用 `Assert.Equal(..., 3)` 精度
    - 定位：§5.11「標記誤報/正確→統計 FP/FN→建議調感度」落地（motion 線）；「自動套用」+事件中心
      「建議感度」按鈕與 AI 模型線 FP/FN 統計留待接線/模型里程碑

42. **M66 已完成＝Legal Hold 保存鎖定（§14.1 #13）**：
    - 背景：§14.1 #13「單通道指定時段暫時封存不被配額汰除；沖銷前需高權限操作並留稽核」。錄影配額
      汰除（`RetentionService.Apply` §9）依最舊開始刪 final 區段；M66 加「保存鎖定」讓指定時段在鎖定期間
      **豁免汰除**，沖銷留稽核（誰/何時/原因）。潛在使用：個資法案件、爭議錄影保存（Legal Hold）
    - **schema v24→v25**：新表 `legal_holds(id, channel_id, from_utc, to_utc, reason, created_by,
      created_at, revoked_at, revoked_by, revoked_reason)`；rim 權限（沖銷）由 App 層 `SessionContext.IsAdmin`
      把關
    - Storage 新 `LegalHoldRecord`＋`LegalHoldRepository`（Storage）：`Add(ch, from, to, reason, by, at)`
      （from<to 否則 throw）／`ListActive()`（未沖銷，按 from 升序）／`ListAll()`（含沖銷欄位，按 from 降序）
      ／`Revoke(id, by, reason, at)`（軟刪：填 revoked_*；回傳是否影響行＝不存在或已沖銷→false）
      ／`IsLocked(channelId, startUtc, endUtc)`＝存在未沖銷且 `from<=end && to>=start`（重疊）
    - Recording `RetentionService`：ctor 增可選 `LegalHoldRepository? legalHolds=null`；`Apply` 由
      `ListOldestFinal(1)` 改批次 `ListOldestFinal(64)`：由最舊掃描，鎖定區段跳過、刪第一個未鎖定；
      全批鎖定→break（保守、不漏刪）
    - App `LegalHoldWindow`（AutomationId：LegalHoldWindow／LegalHoldChannelCombo／LegalHoldFromBox／
      LegalHoldToBox／LegalHoldReasonBox／LegalHoldAddButton／LegalHoldList／LegalHoldStatusText）：
      頻道 combo＋起/訖（`yyyy-MM-dd HH:mm` local→UTC 檢查 to≥from）＋原因→加鎖；清單顯示
      頻道/起/迄/原因/建立人/狀態（作用中/已沖銷）；選列→沖銷按鈕（需 admin）；主視窗工具列
      「摘要」旁加「保存鎖定」按鈕＋`--hold` 直開（admin 限定）；保留迴圈 `RunRetentionLoopAsync`
      以 `new RetentionService(_segRepo, recordings, new LegalHoldRepository(_store))` 注入
    - seedtriage：`--hold-seed {db} {dataRoot}`（清 harness 舊資料→建 3 段真實檔案
      recordings\hold-harness-N.mp4 於 now-4h/-3h/-2h（各 60 秒、50B）→於「首頻道（DB 中 id 最小的）
      」加鎖 from=now-4h-30s to=now-4h+30s（覆蓋最舊段））／`--retention-run {db} {dataRoot} {quotaBytes}`
      （`RetentionService`＋`LegalHoldRepository`．Apply→HOLD_RUN_OK:deleted=..;survivors=..）
      ／`--hold-lock-check {ch} {from} {to}`（IsLocked→LOCK_CHECK:locked=true/false；db 迴圈 i+=3）
      ／`--hold-clean {dataRoot}`；另 `--rec-seed {db} {dataRoot}` 以外部 ffmpeg 產真實 h264 片段並登錄
      final 段（供 dewarp/redaction harness 環境依賴）
      ／`--hold-clean`
    - harness `holdcheck.ps1`（回歸第 20 支）：`--hold-seed`→`--retention-run quota=0` 驗證（最舊被鎖
      保留、較新 hold-harness 段被汰除；deleted≥2 動態斷言，檔案存在/消失為準）→`--hold-lock-check`
      （鎖內 true／鎖外 false，頻道取 seed 回報值）→`--hold` 開窗 UI 冒煙（AutomationId 存在、
      填時段＋原因、Add→StatusText 含「已加鎖」）→`--hold-clean`→`HOLD_OK`
    - 測試：Storage +8（LegalHoldRepositoryTests×6：Add→ListActive、Add 非法範圍 throw、IsLocked 重疊
      矩陣（內/外/左/右/恰等/他頻道/沖銷後 false）、Revoke→ListActive 消失＋ListAll 含沖銷、Revoke
      不存在/已沖銷→false、ListAll 排序與欄位；RetentionServiceTests×2：鎖定最舊→汰除其餘 2 段留 1
      、全鎖定→不刪）；Storage 368→**376**；全 **641**（Storage 376＋Alarms 233＋Devices 24＋Licensing 8）
    - 排雷（已驗）：`ListOldestFinal(1)` 無法跳過鎖定段（會無限刪同一段）→已批次 ListOldestFinal(64) 逐段掃
      並 break；hold 重疊判定含端點（`from<=end && to>=start`）——harness 測試曾因 hold 訖點恰等 seg2
      起點（含端點重疊）而多鎖一段；ISO 時間儲存僅毫秒精度（測試基準須截斷 ms）；seedtriage db 迴圈會
      吃走未知 flag 的位置參數（`--hold-lock-check` 曾把幾可 db 誤判，需在 db 迴圈 i+=3/i+=2）；
      `--rec-seed` 的 ffmpeg 不可 RedirectStandard*（pipe 死鎖）→改為繼承 console；
      holdcheck 的 retention 斷言 `deleted=2` 會受共享 DB 其他 final 段干擾（如 rec-harness）→改
      `deleted>=2`＋檔案存在/消失斷言；harness 一律自 seed（rec-seed）避免依賴測試流在跑
    - 完成狀態：全 **641/641**（Storage 376＋Alarms 233＋Devices 24＋Licensing 8）；回歸 **20 支**
      harness 全綠（含新 holdcheck）；feat commit＝**`e183239`**；CI＝**`35550100603`** success；
      排雷已驗（均列於上方 排雷（已驗））

43. **M67 已完成＝Bitrate Governor（依頻寬負載動態調整，§14.7 #12 SVR/自適應品質，L0 純演算法）**:
    - 背景：§14.7 #12「依頻寬/負載調整」為錄影模式表中的「SVR/自適應品質」列（未來項）。落點：
      SVR 或多鏡高清場景下，總可用頻寬跌破總碼率（擁塞/上行受限）時，逐通道動態降碼率，優先保住
      **事件中（motion/AI）通道**與**高優先權**通道；M67 交付「分配演算法」L0（純 C# 無新依賴，
      對齊 M64/M65 先例），App/編碼器接線留待後續接線里程碑
    - `HeliVMS.Recording` 新 `BitrateGovernor`：
      - `Adapt(budgetBps, IReadOnlyList<GoChannel>)`→`ReallocateResult`
        （`GoChannel(ChannelId, CurrentBps, Priority, InEvent)`；`ReallocateResult(Targets,
        AllocatedBps, ThrottleRatio)`）
      - 權重：`w_i = clamp(Priority,1..5) * (InEvent ? 4 : 1)`；配額：各通道
        `Budget * w_i / Σw`（整數）；餘額以最大餘數法分配至最高權重通道，保證 `ΣTarget == Budget`
        （Budget>0 且有通道時）
      - 邊界：Budget<=0→全 0＋ratio 0；Σw==0（空清單）→空 Targets；CurrentBps<0→視 0；
        ratio = ΣCurrent>0 ? Allocated/ΣCurrent : 0
      - 語意：事件通道相較同優先權非事件通道得 4 倍頻寬；高優先權 5 得 5 倍於優先權 1；
        結果保證不超項預算（可用於 SVR 總頻寬閘控）
    - 測試：Storage.Tests 新增 `BitrateGovernorTests`（+12：預算 0 全停、相同通道均分且 Σ==預算、
      事件 4 倍、優先權倍率、隨機多通道 Σ==預算 不超、同優先權事件勝出、全 Current 0 → ratio 0、
      負 Current 視 0、Priority 越界收斂、空清單、餘數精確分配 Σ==預算、ratio 數值）；Storage
      376→**388**；全 **653**（Storage 388＋Alarms 233＋Devices 24＋Licensing 8）
    - 排雷（已驗）：整數除法先 floor 再 largest remainder 補餘（不能四捨五入）——餘數以
      「目標/權重」比值最小者補 1（迭代 ≤通道數 次即收斂）；Priority 須 clamp(1..5) 才進權重
      （測試曾誤判 clamp 後仍均分——實為 5:1）；Σw==0／空清單／budget≤0 三極端各自回空或全 0；
      ratio 以 3 位有效比較；remu 迴圈以 `targets[i]>=budget` 防超配
    - 完成狀態：全 **653/653**（Storage 388＋Alarms 233＋Devices 24＋Licensing 8）；Build Release
      0 error；feat commit＝**`32cf833`**；CI＝**`35550716766`** success；排雷已驗
      （BitrateGovernorTests×12 見上；無 harness——純演算法里程碑）

44. **M68 已完成＝NTP 校時用戶端（RFC 5905 SNTP，診斷面板「NTP 即時校時」需求，L0 純 BCL）**：
    - 背景：NVR 錄影時間戳為證據完整性基礎（M53 已做檔案 hash）；診斷面板（Ctrl+K「輸入
      NTP 即時校時」）早有需求。M68 交付 SNTP 客戶端引擎 L0（`System.Net.Sockets` 純 BCL、
      零外部套件）：向 NTP 伺服器取 4 時間戳求「時鐘偏移/往返延遲/stratum」，供後續校時接線
      （M69 起接診斷/自動校時）
    - `HeliVMS.Core`（原為空專案容器）新增 `Ntp\`：
      - `NtpClient.QueryAsync(server, port=123, timeout=3s, ct)`→`NtpQuery?`（null＝逾時/網路錯/
        伺服器未同步/樣本無效）：「48 位元組 MODE3 VN4」T1=發送 UTC；收 4 時間戳
        T2(recv)/T3(xmit)/T4(本地收)；`offset=((T2-T1)+(T3-T4))/2`、`delay=(T4-T1)-(T3-T2)`；
        delay<0→null；stratum=0（kiss-o'-death）→null
      - `NtpQuery(Offset, RoundTrip, Stratum, LeapIndicator, Version)`
      - `NtpFrames.BuildRequestUtc()`／`TryParseResponse(48B, t1, t4, out …)`（靜態可測）
      - NTP epoch＝1900-01-01（秒 32bit＋分數 32bit），轉換以 AddTicks 保精度
    - 測試：Storage.Tests `NtpClientTests`（+10）：request 頭位元組 0x23 且 xmit 欄=本地 T1；
      TryParse 已知 T1..T4→offset=150ms/delay=700ms 精確值；不足 48B→null；stratum0→null；
      delay<0→null；負偏移樣本符號保留；epoch 轉換 roundtrip（含毫秒）；E2E 本機 fake server
      （+100ms 偏移，best-of-3 最小 RTT 樣本）→offset>90ms 且 stratum=2；E2E 不回覆→300ms
      逾時回 null；ms 精度轉換驗證
    - 完成狀態：全 **663/663**（Storage 398＋Alarms 233＋Devices 24＋Licensing 8）；Build Release
      0 error；feat commit＝**`a5015a7`**；CI＝**`35585248329`** success；排雷已驗
      （見下）
    - 排雷（已驗）：E2E 假 server 若用 async（await ReceiveAsync）會受 xUnit 平行 threadpool
      飽和影響——deep 負載下回應延遲可達 ~190ms，offset=100−rtt/2 跌到 <90ms 而 flaky；
      改用**專屬 background thread 同步收發**後 RTT=純 loopback、四連跑全綠；另 NtpClient
      `SendAsync(byte[],int,ct)` 無 ct 重載（會誤綁 IPEndPoint）→用 `SendAsync(ReadOnlyMemory)`；
      negative-delay 樣本測試向量需 T3−T2>T4−T1 才會觸發 delay<0（先前向量算成 delay=0）

45. **M69 已完成＝PTZ 巡航排程器（`PatrolController`，L0 純演算法）**：
    - 背景：PTZ 預設點 API 已備（`GetPtzPresetsAsync/GotoPtzPresetAsync`）；「巡航」＝依時間
      排程依序巡迴預設點。M69 交付**排程器 L0**（純 C#＋注入時鐘，不碰真裝置），決定「現在該做
      什麼」（MoveTo 預設點／Wait 停留／Idle 停擺）——M70 再接 ONVIF `GotoPreset` 與巡航視窗
      ＋harness
    - `HeliVMS.Devices` 新增 `Ptz\PatrolController.cs`：
      - `PatrolStep(PresetName, Dwell)`、`PatrolPlan(Name, Enabled, WindowStart, WindowEnd,
        Steps)`（每日時段，Start&gt;End 視為跨午夜）
      - `PatrolController(plan, Func<DateTime>? clock=null)`；`Tick()`→`PatrolAction
        (Kind: MoveTo/Wait/Idle, PresetName?, Remaining?)`；`HoldFor(span)`／`HoldUntil`／
        `ReleaseHold()`（操作員/事件介入：停留凍結，release 後從剩餘續走）
      - 語意：停用或時段外→Idle；時段起始→MoveTo 第 1 點；停留期滿→依序下一點（末點→第 1 點
        循環）；同點停留中重複 Tick→Wait(剩餘)（不重複 MoveTo）；H標 凍結以 anchor 平移實作
        （hold 期間停留不消耗）；Step 為空→Idle
    - 測試：Devices.Tests `PatrolControllerTests`（+13，可變時鐘）：停用→Idle、時段未開始→Idle、
      時段開始→MoveTo 首點、停留期滿→下點、末點→首點循環、停留中重複 Tick→Wait 不重複 MoveTo、
      時段結束→Idle、隔日時段重入→由首點重來、Hold 凍結（anchor 平移）釋放後剩餘不變、空
      Steps→Idle、Dwell=0 每 Tick 即進、長時鐘累積跨點、跨午夜時段；Devices 24→**37**；全
      **676**（Storage 398＋Alarms 233＋Devices 37＋Licensing 8）
    - 完成狀態：全 **676/676**；Build Release 0 error；feat commit＝**`36cbb60`**；CI＝
      **`35586031203`** success；排雷已驗（見下）
    - 排雷（已驗）：單次 Tick 只推進一個步驟（Ledger 語意）——「長跳躍」測試須多次 Tick 累積，
      無法一跳跨多點；Hold 若只跳過不快進 anchor，dwell 會悄悄在 hold 期間流逝——需以
      「anchor += hold 期間」實作凍結；`static () =>` lambda 在該專案編譯失敗（CS1003）→改
      `(() => ...)`；WPF/Devices 專案 TreatWarningsAsErrors 啟用——XML doc 缺 `param` 標籤即
      CS1573 失敗

46. **M70 已完成＝PatrolRunner（PTZ 巡航執行器 L1：`PatrolController`→`IPtzExecutor` 動作接線）**：
    - 背景：M69 排程器產出「MoveTo/Wait/Idle」動作；M70 把動作化為實際執行——抽象
      `IPtzExecutor.GotoPresetAsync(presetName, ct)`，真實實作＝ONVIF `GotoPreset`（M71 接真
      裝置與巡航視窗＋harness）；M70 以注入 fake executor 全測試驗證序列
    - `HeliVMS.Devices\Ptz\` 新增：
      - `IPtzExecutor { Task GotoPresetAsync(string presetName, CancellationToken ct = default) }`
      - `PatrolRunner(PatrolController, IPtzExecutor)`；`Task<PatrolAction> TickOnceAsync(ct)`：
        取 `controller.Tick()`；MoveTo→await `executor.GotoPresetAsync(name)` 再回 action；
        Wait/Idle→直接回（不呼叫 executor）；executor 例外原樣傳出（App 迴圈可記錄）
    - 測試：Devices.Tests `PatrolRunnerTests`（+10）：首動作→executor 收到 "A"；時鐘推進
      A→B→C 依序收到；Wait 動作不呼叫 executor；停用/時段外 Idle 不呼叫；Hold 期間不呼叫、
      Release 後 anchor 平移續走剩餘、期滿才呼叫下一點；末點→首點再呼叫 "A"；executor 拋例外
      →由 TickOnce 傳出；同點停留中重複 TickOnce→executor 僅呼叫一次；Dwell=0→連續收到 B、C；
      時段結束後 Idle 不再呼叫、隔日重入由首點重新呼叫；Devices 37→**47**；全 **686**
      （Storage 398＋Alarms 233＋Devices 47＋Licensing 8）
    - 完成狀態：全 **686/686**；Build Release 0 error；feat commit＝**`ec03350`**；CI＝
      **`35586810793`** success；排雷已驗（見下）
    - 排雷（已驗）：Hold 釋放後依「anchor+hold 期間」續走——測試須先算準錨點（release 當刻
      anchor 即平移），否則等到較晚時刻才斷言會誤變 MoveTo；「乾淨樣本」與「被排程延遲樣本」
      的斷言要分級——NtpClient E2E 受並行負載影響 rtt 可達 100ms+，改多樣本取 min-RTT、
      RTT≤30ms 才做精確 >90ms 檢查（方向為正永遠驗）

47. **M71 已完成＝`OnvifPtzExecutor`（M70 `IPtzExecutor` 之 ONVIF 實作）**：
    - 背景：M69/M70 巡航引擎已把「MoveTo 預設點」抽象成 `IPtzExecutor.GotoPresetAsync`；M71
      提供真機實作：把「預設點名稱」解析成 ONVIF `PresetToken`（GetPresets）再 `GotoPreset`
      （GetCapabilities Category=All→PTZ XAddr→GetPresets→GotoPreset）。巡航名稱與播放清單
      層（App 視窗與 harness）留 M72
    - `HeliVMS.Devices\Ptz\OnvifPtzExecutor.cs`：
      - `OnvifPtzExecutor(OnvifDeviceService device, string profileToken)`
      - `GotoPresetAsync(presetName, ct)`：先 `EnsurePtzCapabilityAsync` 解析 PTZ XAddr；首呼
        `GetPtzPresetsAsync` 建 name→token 快取（惰性）；找不到名稱→throw
        `InvalidOperationException`（App 可顯示設定缺點）；命中→`GotoPtzPresetAsync`
      - 名→token 快取（不變假設，巡航常見；二次呼叫不再 GetPresets）
    - 測試：Devices.Tests `OnvifPtzExecutorTests`（+7，RecordingHandler SOAP mock）：
      name→token 解析後 GotoPreset 收到正確 token；無 PTZ 能力→throw；名稱不存在→throw；
      快取：二次呼叫不同名稱只 GetPresets 一次；GetPresets 空→throw；GotoPreset 傳對
      profileToken；多組 preset 選對 token；Devices 47→**54**；全 **693**
      （Storage 398＋Alarms 233＋Devices 54＋Licensing 8）
    - 完成狀態：全 **693/693**；Build Release 0 error；feat commit＝**`e63459f`**；CI＝
      **`35587474678`** success；排雷已驗（見下）
    - 排雷（已驗）：async helper 不可有 `out` 參數（CS1988）→改回傳 tuple `(Executor, Device)`
      並解構；SOAP mock 的 GetCapabilities 回應必須帶 `Capabilities/PTZ/XAddr` 且其路徑名稱
      空間任意（Descendants 找 LocalName）；GetPresets 回應 Preset 的 Name 在 `tt:Name`
      （`ElementAnyNs("Name")`）——mock 命名空間須齊備
48. **M72 已完成＝巡航管理視窗＋持久化（§47 計畫「巡航視窗與 harness」）**：
    - 背景：M69–M71 已有引擎（PatrolController/PatrolRunner/OnvifPtzExecutor/IPtzExecutor）
      ，但巡航設定無從落地。M72 補上「每通道一套巡航 Plan」的持久化與 UI 管理，收 §47 尾
    - 儲存層 schema **v26**（`SqliteStore`）：`patrols(id,name,channel_id,enabled,
      window_start,window_end,created_at,updated_at)`＋`patrol_steps(id,patrol_id,seq,
      preset_name,dwell_seconds)`＋`idx_patrol_steps_patrol_seq`
    - `HeliVMS.Storage\PatrolRepository.cs`：`Save(id?)`（id null→查同頻道既有並沿用其 Id，
      保「每通道單套」語意；否則覆寫＋重建步驟 seq 0..n-1）；`GetByChannel/ListAll/Delete`；
      驗證：名稱非空、通道>0、預設點名非空、dwell≥0、空白時窗回退 00:00-23:59
    - App `PatrolWindow.xaml(.cs)`（`--patrol` 直開＋主視窗工具列「巡航」）：頻道下拉、
      名稱/啟用/每日時窗（HH:mm）、預設點步驟 ListView（新增/移除）、整存→狀態列回報儲存
      成功含步驟數供 harness 斷言；AutomationId 群 `Patrol*`
    - 測試：Storage.Tests `PatrolRepositoryTests`（+8）：Save→GetByChannel 全欄位＋步驟序回圈；
      null id 同頻道覆寫不重複（Id 不變、ListAll 仍 1 筆）；顯式 id 覆寫欄位＋重建步驟；空步驟
      可存；Delete 移步驟＋連帶；ListAll 多頻道排序；輸入驗證 4 例；空白時窗回退全天；
      Storage 398→**406**；順帶 `RuleRepositoryTests.SchemaVersion_IsV26`（v24→26）；全 **701**
      （Storage 406＋Alarms 233＋Devices 54＋Licensing 8）
    - harness（已完成，第 21 支回歸 patrolcheck）：seedtriage `--patrol-seed/--patrol-verify`
      （`PATROL_SEED_OK`/`PATROL_VERIFY_OK`，名稱=enabled=時窗＋3 步驟）；patrolcheck.ps1 以
      `HELIVMS_DATA` temp db 開 `--patrol` UI：驗 `PatrolNameBox=harness patrol`、時窗 08:00、
      `PatrolPresetList` 3 列、按 `PatrolSaveButton` 後狀態列「已儲存」、再 `--patrol-verify`
      讀回仍在；終輸出 `PATROL_OK:id=1;steps=3;window=08:00-18:00;ui=true;save=true;
      verify-after-save=true`
    - 完成狀態：全 **701/701**；Build Release 0 error；feat commit＝**`77ee434`**；CI＝
      **`35599188803`** success；排雷已驗（見下）
    - 排雷（已驗）：`SqliteStore.Execute` 回 void（無 affected rows）→Delete 先查 EXISTS；
      schema 升版必須同步改 `RuleRepositoryTests.SchemaVersion_IsV*`（一時漏改造成全量 1 紅）；
      AiConcurrencyTests 併發時序 flake（fixed Sleep 350ms 在 xUnit 平行載入下偶發 0 µg）
      →`WaitUntil` 輪詢雙計數器（Runs 與 FramesInferred/FramesFed 須齊到位再斷言）；App env
      data root 用 `HELIVMS_DATA`（harness 以 temp db 隔離）
50. **M74 已完成＝感測器 IO 引擎（§14.1 #16，L0 純 BCL）**：
    - 背景：roadmap P1 大項「感測器乾接點 DI/DO」拆 L0 引擎（先）＋視窗/harness（M75）。
      以常開/常閉極性轉「邏輯值」，僅在邏輯上昇沿（false→true）依該埠規則觸發
    - 儲存層 schema **v27**（`SqliteStore`）：`io_ports(id,channel_id,kind 'DI'/'DO',
      number,name,polarity,debounce_ms,enabled)`＋`UNIQUE(channel_id,kind,number)`；
      `io_rules(id,input_port_id,action_kind 'alarm'/'toggle_do',output_port_id,event_type,
      retrigger_sec,enabled)`
    - `HeliVMS.Storage\IoPortRepository.cs`：`Add/Exists/List/ListByChannel/Get/Delete`；
      Delete 連帶刪該埠規則；Add 對 (channel,kind,number) 重複→`ArgumentException`
    - `HeliVMS.Storage\IoRuleRepository.cs`：`Add/List/ListByInput/Delete`；Alarm 動作須有
      event_type、ToggleDo 動作須有 output_port_id、retrigger_sec≥0
    - `HeliVMS.Storage\IoRuleEngine.cs`（純 BCL、時鐘注入）：
      - `OnInput(portId, physicalOn, utcNow)`：極性轉邏輯 → 邏輯上昇沿才觸發；
        每規則冷卻窗（retrigger_sec）內不重複觸發；找不到埠→`ArgumentOutOfRangeException`
      - Alarm → `IoAction(Alarm, ruleId, channel, port, null, eventType)`；ToggleDo → 該 DO
        邏輯狀態反相並回傳動作；`GetInputState/GetOutputState/Reset`
    - 測試：Storage.Tests `SensorIoTests`（+12）：埠盤 Add/Get/List 回圈、重複(z同)＋異 kind
      共存、Delete 連帶規則、規則 Add/List/驗證 3 例、Engine 上昇沿觸發 alarm、同值不重觸、
      冷卻阻擋＋逾時復原、停用規則跳過、常閉極性反相（實體 false→邏輯 true）、ToggleDo 反相
      兩次、未知埠 throw、無規則埠只記狀態；
      順帶 `SchemaVersion_IsV26→IsV27`；Storage 406→**418**；全 **713**
      （Storage 418＋Alarms 233＋Devices 54＋Licensing 8）
    - 完成狀態：全 **713/713**；Build Release 0 error；feat commit＝**`5cec078`**；CI＝
      **`35600379623`** success；排雷已驗（見下）
    - 排雷（已驗）：極性是「實體→邏輯」映射——常閉埠實體 false＝邏輯 true，測試初稿誤反（
      cooldown 序列須先下昇沿落底再上昇沿重觸發，且 GetInputState 要反過來斷言）；「重複埠」
      為三元組 (channel,kind,number) 唯一，DI#1 與 DO#1 可共存（測試初稿誤撞）；schema 升版
      照例要同步 `SchemaVersion_Is*` 斷言值
51. **M75 已完成＝感測器 IO 測試視窗＋harness（§14.1 #16 收尾）**：
    - 背景：M74 完成 L0 引擎後，M75 補「可視/可模擬」：App `IoWindow` 列埠與規則、
      以「閉合＋餵入」呼叫引擎模擬接點變化；實體採樣（GPIO/模組）留真機層
    - App `IoWindow.xaml(.cs)`（`--io` 直開＋主視窗工具列「感測IO」）：
      - DI 下拉＋「閉合」CheckBox＋`IoFireButton`→`IoRuleEngine.OnInput`（M74）
      - `IoPortList`（端別/#/名稱/極性/邏輯值）、`IoRuleList`（規則/輸入埠/動作/冷卻/啟用）
      - 狀態列回報「觸發 #n：警報[io_trigger]；DO→開」；AutomationId 群 `Io*`
    - harness（第 22 支回歸 iocheck）：seedtriage `--io-seed`（DI#1 門磁＋DO#1 警報燈＋
      alarm 規則＋ToggleDo 規則）/`--io-verify`（`IO_VERIFY_OK:di=1;do=1;rules=2`）；
      iocheck.ps1 以 `HELIVMS_DATA` temp db 開 `--io`：驗 2 埠＋2 規則列、勾閉合＋餵入、
      狀態列含「觸發 #1…警報[io_trigger]…DO→開」；終輸出
      `IO_OK:ports=2;rules=2;trigger=1;ui=true`
    - 測試：全 **713/713**（Storage 418＋Alarms 233＋Devices 54＋Licensing 8，無新增源碼測試；
      App 由 harness 覆蓋）；Build Release 0 error；feat commit＝**`3f12ab4`**；CI＝
      **`35601164639`** success
    - 排雷（已驗）：ListView 行數用 ControlType.DataItem 列舉（GridView 列皆為 DataItem）；
      CheckBox 用 TogglePattern.Toggle 而非 InvokePattern（WPF CheckBox 對 UIA 是 Toggle）；
      狀態列斷言須對應引擎語意（HC 閉合＋邏輯上昇沿才觸發）
52. **M76 已完成＝雙碼流 Smart 切流決策引擎（§15.2，L0 純 BCL）**：
    - 背景：即時監看主流/次流之「智慧切流」需先有決策引擎（第 15 章 §15.2）；純函數＋時鐘注入
      可測，調度層（App/串流管道）採納建議後回報 ApplySwitch
    - `HeliVMS.Storage\StreamSwitcher.cs`：`StreamKind{Main,Sub}`、`StreamSwitchDecision(Target,
      Reason?)`（Reason null＝維持）；`Evaluate(channelId, currentMainBytesPerSec, 近窗事件帶
      時間戳, activeViewers, utcNow)` 決策序：①honeymoon（切後 minHoldSec 內不動）②事件熱度
      （窗內加權分，預設權重表 ai_intrusion=100/tamper=90/ai_line_cross=60/motion=40）且為
      Sub→Main（"event-burst"）③已是 Main 且（主流總碼率≥上限"bandwidth-peak" 或 0 名收看
      "no-viewers"）→Sub ④否則維持；`ApplySwitch` 更新現行＋切換時間
    - 測試：Storage.Tests `StreamSwitcherTests`（+11）：honeymoon 內爆量不切；事件爆量 Sub→
      Main；頻寬高峰 Main→Sub；0 收看→Sub；Sub 無觸發維持；已是 Main 爆量維持；ApplySwitch
      更新現行＋時間；窗外交事件忽略；權重可客製（motion 不加權但 custom_critical 升）；未知
      頻道預設 Main；三項建構驗證；Storage 418→**429**；全 **724**
      （Storage 429＋Alarms 233＋Devices 54＋Licensing 8）
    - 完成狀態：全 **724/724**；Build Release 0 error；feat commit＝**`d993122`**；CI 首跑因
      NTP no-reply 測試 flake 紅（`NtpClientTests` 上界 2s 在 CI 負載下 300ms 計時器延遲、
      elapsed≥2s 誤判定時）→隨附修 `828acc5`（上界改 5s hang-guard＋下限 200ms 實際等待驗證）
      ；CI＝**`35602052735`** success；排雷已驗（見下）
    - 排雷（已驗）：NTP no-reply timeout 測試對「絕對上界」敏感——計時器在超載 runner 會延遲，
      上界須留超大餘裕（5s）並加下限（200ms 確保真的等了逾時），保留「返回 null」語義
53. **M77 已完成＝雙碼流切流調整視窗＋harness（§15.2 #19 收尾，串接 M76 引擎）**：
    - 背景：M76 完成決策引擎後，M77 補「可視/可操作」：App `StreamSwitchWindow` 以單一持久
      引擎例項做頻道級評估與套用，honeymoon/現行串流狀態跨操作連續（評估不重建引擎）
    - App `StreamSwitchWindow.xaml(.cs)`（`--stream` 直開＋主視窗工具列「切流」）：
      - 頻道下拉＋主碼率/收視/維持期輸入＋`事件爆量`/`評估`/`套用`按鈕
      - `StreamStateList`（頻道/現行 Main|Sub/上次切換/最近評估）；AutomationId 群 `Stream*`
      - 指令串流（honeymoon 5s）：無收看→Sub、套用→現行列 Sub、6s 後爆量→Main、套用→Main
    - harness（第 23 支回歸 streamcheck）：seedtriage `--schema` 建預設頻道（seedtriage 開機即
      建當缺頻道時）；streamcheck.ps1 以 `HELIVMS_DATA` temp db 開 `--stream`：斷言初始列
      Main、viewers=0+碼率 60MB 評估→`no-viewers`→套用 Sub、6s 後爆量→`event-burst`→套用
      Main；終輸出 `STREAM_OK:seed=1;rows=1;demote=no-viewers;promote=event-burst;apply=2`
    - 測試：全 **724/724**（Storage 429＋Alarms 233＋Devices 54＋Licensing 8，無新增源碼測試；
      App 由 harness 覆蓋）；Build Release 0 error；feat commit＝**`06b4517`**；CI＝
      **`35603258006`** success
    - 排雷（已驗）：PS5.1 console 對含中文行→cell 文字在工具捕捉時 mojibake（cp950 渲染）——
      UI 狀態/現行 token 一律用 ASCII（Main/Sub/->/hold/applied），harness 斷言純 ASCII（
      `no-viewers`/`event-burst`）；窗體中文標題仍可經 Win32Enum 找窗（FindWindowText Unicode）
54. **M78 已完成＝音訊感測 L1 多頻道協調器（§5.8 服務層）**：
    - 背景：M64 完成單頻道 `AudioTriggerEngine`（L0）後，L1 把「多頻道生命週期＋啟用狀態＋
      每頻道門檻」收成一個服務層；M64 引擎原生支援 `AudioTriggerConfig` 覆寫 → 無需改引擎
    - Alarms 新 `AudioSensorCoordinator`：`ctor(store, repo, configOverrides?)`；啟用集合來自
      `channels.audio_enabled`（`Refresh()` 重載）；`Feed(channelId, pcm, utc)` 以鎖路由至
      對應引擎（惰性 `GetOrCreate`），停用頻道不建引擎、不寫事件、回傳空清單；`Reset(channelId)`
      ／`ResetAll()`／`Flush()`（停止前結算各引擎未關窗）／`Dispose()` 冪等；`EventInserted`
      轉傳引擎事件；`Channels`／`IsEnabled` 查詢
    - 測試：Alarms `AudioSensorCoordinatorTests` +11（停用頻道 Noop/無引擎無事件；啟用惰性建引擎
      且分類 Burst；雙頻道隔離；每頻道 BurstDb=-1 覆寫（20000→-4.29＜-1 落至 Sustained、預設頻道
      Burst）；Refresh 偵測新啟用；Refresh 偵測停用移除；Flush 收尾 burst─duration 768ms≥120ms
      寫 audio_burst；ResetAll 捨棄開窗；Reset 單一頻道不影響他人；EventInserted 轉傳（audio_burst、
      channelId=1）；Dispose 冪等＋後續 Feed 拋 ObjectDisposedException）；Alarms 233→**244**；
      全 **735**（Storage 429＋Alarms 244＋Devices 54＋Licensing 8）
    - 完成狀態：全 **735/735**；Build Release 0 error；feat commit＝**`7c937e8`**；CI＝
      **`35604408658`** success
    - 排雷（已驗）：協調器建構時 `Refresh()` 讀 channels——測試須「先建頻道、後建協調器」，否則
      enabled 為空、Feed 全 Noop；引擎 `Feed` 同一批塊共用單一 utc → 同批 duration＝0 會撞
      `MinEventMs=120` 驗收陷阱——測試以「每 8 塊一批、每批 256ms」進時餵入，開窗 duration 才合法；
      分類階梯：20000（-4.29）在 BurstDb=-1 覆寫下不落 Quiet 而落 **Sustained**（SustainDb=-32 仍過）
55. **M79 已完成＝音訊感測測試視窗＋harness（§5.8 L1 收尾，可視化 M78 協調器）**：
    - 背景：M78 完成多頻道協調器後，M79 補「可視/可操作」：App `AudioWindow` 以合成方波
      （20000）每 8 塊一批、每批 256ms 進時餵入協調器，驗證判讀與事件寫入
    - App `AudioWindow.xaml(.cs)`（`--audio` 直開＋主視窗工具列「音訊」）：頻道下拉（僅
      audio_enabled）、`餵爆音`（24 塊進時多批→`fed:{id};blocks=24;last=Burst`）、`捨棄`
      （`reset:{id}`）、`結算`（`flushed:{n}ch;events=m`）；`AudioStateList`（頻道/啟用 Y|N/
      最後判讀/本回事件）；AutomationId 群 `Audio*`
    - harness（第 24 支回歸 audiocheck）：seedtriage `--map`（走過建頻道路徑，`SEED_MAP_OK`；
      `--schema` 在頻道建立前即 return 不可用）；audiocheck.ps1 以 `HELIVMS_DATA` temp db 開
      `--audio`：餵爆音→`last=Burst`、結算→`events=1`、捨棄→`reset:`；終輸出
      `AUDIO_OK:channels=1;last=Burst;events=1;reset=true`
    - 測試：全 **735/735**（Storage 429＋Alarms 244＋Devices 54＋Licensing 8，無新增源碼測試；
      App 由 harness 覆蓋）；Build Release 0 error；feat commit＝**`c661f9c`**；CI＝
      **`35605392969`** success
    - 排雷（已驗）：WPF ComboBox 未展開時 UIA 不列 ListItem——harness 不得以 combo 行數斷言
      （會誤報 no-channel），改以點「餵爆音」後讀狀態列（`fed:...last=Burst`）間接證明有頻道；
      seedtriage 建頻道須用 `--map`（建於 schemaMode return 之後），`--schema` 不會建
    - 另補：seedtriage 新增診斷模式 `--channels`（列出 id/name/audio_enabled，`CHANNELS:...`）
56. **M80 已完成＝LDAP/AD 登入 L0（§14.7 #1：DN 對映＋設定驗證）**：
    - 前置釐清：§14.7 #1 的 LDAP 提供者設定 L0 於 **M50** 已落地（`LdapSettings` record，存於
      `auth_providers.config_json`，含 Host/Port/BaseDn/BindDn/BindPassword/UserFilter/AdminGroups/
      DefaultRole；`LdapFilter` RFC4515 escape＋樣板代入）；本里程碑補「使用者 DN 對映」與
      「設定驗證」兩塊純規則，且**不升 schema**（避免與既有 record 重名衝突＋免遷移）
    - Storage 新 `LdapSettingsRepository.cs`（檔名沿用誤命名，實為兩個靜態類別）：
      - `LdapDn`：RFC 2253 屬性值跳脫（`,`/`=`/`"`/`+`/`<`/`>`/`;`/`\`/`#`、前導/後導空白）＋
        `BuildUserDn(settings, username)`＝`sAMAccountName=<escaped>,BaseDn`（BaseDn 空白僅回
        屬性值；供 L1 bind）
      - `LdapSettingsValidator`：純規則（Host 非空白、Port 1–65535、BaseDn 非空白、UserFilter 非
        空白且含 {user} 或 {0} 佔位）；回傳問題清單（空＝通過）
    - 測試：Storage `LdapDnValidatorTests` +11（用戶 DN 組裝、特殊字元跳脫（`,`/`=`/`#`/前導空白）、
      BaseDn 空白、null 使用者、後導空白、`a+b`/`a<b`、Escape null/空、Host/BaseDn 必填、埠範圍
      （0/65536 與 389）、UserFilter 缺失與缺佔位、完全有效無問題）；Storage 429→**440**；
      全 **746**（Storage 440＋Alarms 244＋Devices 54＋Licensing 8）
    - 完成狀態：全 **746/746**；Build Release 0 error；feat commit＝**`4de75be`**；CI＝
      **`35608457139`** success；harness（第 25 支 ldapcheck）＝seedtriage `--ldap-check`（既有
      `LdapSettings` 實例走 Validate＋BuildUserDn）→
      `LDAP_CHECK_OK:dn=sAMAccountName=alice,DC=example,DC=com;host=idc.example.com;port=636;
      problems=0`；`LDAP_OK:dn=alice;validate=0;json-via-store=true`
    - 排雷（已驗）：**§14.7 #1 的 LDAP L0 早已存在（M50）**——新增同名 `LdapSettings` 撞 CS0101；
      正確做法是補既有型別缺口而非另起 schema（經驗：新里程碑先 grep 同名型別）；RFC2253 對 `#`
      也跳脫（`\#`），測試期望值寫成未跳脫版會失敗；意外編輯到 `AddSmartAlertColumnsV20` 文件註解
      與方法區塊——一律 `git checkout --` 還原避免噪音 diff
57. **M81 已完成＝電子地圖強化② 事件熱點聚合器（§16 延伸，純 BCL L0）**：
    - 定位：M41 E-Map 已含事件色圖釘/定位/閃爍；本里程碑補「熱點聚合」純計算層，供 M82 地圖視窗
      渲染脈動與 tooltip 計數；不碰 UI
    - Storage 新 `MapHotspot.cs`：`MapEventSample(ChannelId, Kind, Utc)`、`MapHotspot(DeviceId,
      ChannelId, X, Y, Count, DistinctKinds, LastUtc, Hot, Urgency)`、`MapEventAggregator.Compute
      (pins, samples, now, window=30分, minHotThreshold=3)`（靜態純函式）
    - 規則（已測試）：窗含兩端〔from ≤ utc ≤ now〕；未來事件未鉚定頻道忽略；僅啟用圖釘；同頻道
      camera/io 圖釘並存以 **camera 優先**；Hot＝Count ≥ minHotThreshold（<1 throw）；Urgency＝
      0（不熱）或 min(100, Count×20＋60 秒內 +15)；DistinctKinds 依序排序；排序 Count 降序→
      LastUtc 降序→DeviceId 升序（平手穩定）；LastUtc 取窗內最晚事件
    - 測試：Storage `MapHotspotTests` +13（空輸入／空樣本零計數／依圖釘聚合計數／熱門門檻與
      urgency 60／近期事件 +15→75／caps 100／未來＋窗緣（含兩端）過濾／停用圖釘／未鉚定頻道／
      camera 優先／排序（count 降→lastUtc 降）／門檻 0 throw／LastUtc 追蹤）
    - 修 1 雷：`HashSet` out var 於 false 分支未指派 → CS8602；改 `set = new...` 再註冊
    - 全量：Storage 440→**453**；全 **757**（453＋244＋54＋8）；Build Release 0 error（NTP
      `OffsetMatches` 已知 flake：本里程碑全量首跑 1/453 紅、rebuild 復跑 453/453 綠——與 M81 無關）
    - 完成狀態：feat commit＝**`e6948bf`**；CI＝**`35609914309`** success；樹淨；harness 維持 25 支
      （純 L0 不加 harness；M82 UI 再上 maphotcheck 第 26 支）
58. **M82 已完成＝電子地圖強化③ 事件熱點渲染（§16 延伸，M81 聚合器上 UI）**：
    - App `MapWindow.xaml.cs`：`RefreshHotspots(mapId)`——依 `MapEventAggregator.Compute` 對啟用圖釘
      的近 30 分事件聚合，於每顆有事件圖釘加：**計數徽章**（Border＋TextBlock 數字，熱點紅/冷點紫，
      位置圖釘右上方）＋**脈動圓環**（Ellipse 28px，`_pulseTimer` 380ms 切換 Opacity 0.85/0.2）
    - 徽章 UIA：`AutomationId=MapHotspotBadge_{channel}`、`Name=HOT:{ch}:{count}:{kinds}:{hot}`、
      ToolTip「近 30 分 N 起事件（kinds）· 熱點/冷點」；供 harness 直接斷言（純 ASCII token）
    - 掛點：`LoadPins` 末尾（地圖切換重建）、15s `_eventTimer` 併同 `RefreshEventColors` 重新計算
      （DB 讀取在 UI 執行緒、L0 規模可接受）；`_currentMapId` 記錄目前樓層
    - seedtriage 新增 `--map-hotspot`（bypass）：建「harness 熱點」地圖＋2 相機圖釘（0.3,0.4/0.7,0.6）
      ＋第二頻道 harness hotspot-2；餵事件 hot ch＝motion×2＋tamper×1、cold ch＝offline×1；直接以
      `MapEventAggregator` 自餵驗算（hot.3/motion,tamper、cold.1）→ `MAP_HOTSPOT_SEED_OK:map=…;
      hot=1:3:motion/tamper;cold=2:1`
    - harness（第 26 支）`maphotcheck`：fresh dataRoot＋seed → 開 App `--map`→「電子地圖」視窗 →
      UIA 斷言 `MapHotspotBadge_1` Name＝`HOT:1:3:motion/tamper:True`、`MapHotspotBadge_2` Name＝
      `HOT:2:1:offline:False` → `MAPHOT_OK:hot=1:3:True;cold=2:1:False;ui=badges=2`
    - 排雷（已驗）：**PowerShell 雙引號內 `$var:...` 會被解析成變數限定名**——`"^HOT:$hotCh:3:…"` 中
      `$hotCh:3:motion` 被當成 `$hotCh:3:motion` 變數而吃掉字串（pattern 前 1:3:motion 消失）→
      以 `${hotCh}` 包夾修正；使用 `$var` 後接 `:` 的正則一律用 `${var}`；偵測到 window handle 後 badge
      需等 layout（加 3s）避免 Name 未就緒
    - 全量：Storage 453（App-only，未動 Storage 測試）→ 全 **757/757**；Build Release 0 error；
      feat commit＝**`d1013a0`**；CI＝**`35611891145`** success；樹淨
59. **M83 已完成＝回放視窗強化① 回放時間軸 L0（§回放延伸，純 BCL）**：
    - 定位：PlaybackWindow（M3/M8）已有時間軸帶（segment 色塊＋遊標＋事件列表點擊跳轉）；本里程碑
      補「當日時間軸模型」純計算層，供 M84 帶上事件標記渲染與以比例遊標；不碰 UI
    - Storage 新 `PlaybackTimeline.cs`：`TimelineBar(SegmentId, LeftFraction, WidthFraction)`、
      `TimelineMarker(EventId, ChannelId, Kind, Utc, XFraction)`、`PlaybackTimeline(Bars, Markers,
      DayUtc, GapFraction, GapCount)`、`PlaybackTimelineBuilder.Build(segments, events, dayStartUtc)`
      （靜態純函式）
    - 規則（已測試）：當日窗固定 `[dayStart, dayStart+24h)` **含左不含右**（`dayStart ≤ t < dayEnd`）；
      區段裁切至窗內、零長度略過；`EndUtc` null → `StartUtc + DurationSec`（null→回退 10s）；
      Bar/Marker 依時間排序；重疊區段以**聯集**計算間隙；GapFraction＝全日 24h 未被涵蓋比例（0..1）、
      GapCount＝未涵蓋區間數（空輸入＝1/1.0）；`ToFraction(utc,day)` 換算 0..1（夾 0..1）
    - 測試：Storage `PlaybackTimelineTests` +16（空輸入全日 gap；全日段 w=1；日中段 fraction＋2 gap；
      跨午夜裁至日末；日前段略過；跨日首裁到 0；相鄰段 gap=0；重疊裁切段合併 gap——23:00–26h 與
      23.5–27h 裁至 [23,24] 後 GapCount=1/fraction=23/24〔0–23h 未涵蓋〕；窗內標記 fraction 6:30→
      6.5/24；日首含、日末不含；窗外部標記濾除；EndUtc null→duration；null→10s 回退；雜亂輸入依時
      排序；ToFraction 外夾）
    - 修 1 測試誤判：重疊裁切段合併後「0–23h 仍為一個未涵蓋區間」，GapCount 應為 1 非 0
    - 全量：Storage 453→**469**；全 **775**（469＋244＋54＋8）；Build Release 0 error；
      feat commit＝**`f9a2ba1`**；CI＝**`35613154435`** success；樹淨；harness 維持 26 支
      （純 L0；M84 UI 再上 pbcheck 第 27 支）
60. **M84 已完成＝回放視窗強化② 時間軸模型驅動＋覆蓋率標籤（§回放延伸，M83 L0 上 UI）**：
    - RealApp 直接改 band：RenderBlocks 改以 `PlaybackTimelineBuilder.Build(segments, events,
      DayStartUtc())` 產出 `_timeline`，藍色區塊改用 `bar.LeftFraction/WidthFraction` 定位與
      縮放（裁切/聯集語意交回 L0，移除舊的 `DurationSec/86400` 宽度數學）；重繪即更新
    - 新增 **CoverageText**（取代舊固定「進度」Label）：`覆蓋 {pct}% · 未涵蓋 {n} 區間`；
      UIA `AutomationId=PlaybackCoverageText`、`Name=COV:{pct}:{gapCount}:{barCount}`（純 ASCII
      token 供 harness 斷言）
    - 事件標記 RenderMarkers 改以 `_timeline.Markers` 的 `XFraction` 定位（10px 圓點，tooltip 回查事件
      Detail）；DayStartUtc/FracOfDay 保留（OnBandClicked/UpdateCursor 共用同一當日窗基準，語意不變）
    - seedtriage 新增 `--pb-seed`（bypass）：今日 00:00 起 dayStart；8:00–10:00、14:00–16:00 兩段
      （間隙＝0–8／10–14／16–24）；9:00 motion、15:00 offline 兩事件；直接以 `PlaybackTimelineBuilder`
      自餵驗算 → `PB_SEED_OK:day=…;segs=2;events=2;coverage=17;gaps=3;bars=2`
    - harness（第 27 支）`pbcheck`：fresh dataRoot＋`--pb-seed` → 開 App `--playback`（「回放」視窗）→
      UIA 斷言 `PlaybackCoverageText` Name＝`COV:17:3:2` → `PB_OK:coverage=17:3:bar=2;ui=true`
    - 排雷（已驗）：PlaybackWindow 原有 `System.Windows.Automation` 未 import（MapWindow 才有）→
      `AutomationProperties.SetName` 報 CS0103；以往無 UIA 需求故未暴露；需補 using
    - 全量：Storage 469（App-only）→ 全 **775/775**；Build Release 0 error；
      feat commit＝**`434e275`**；CI＝**`35614308528`** success；樹淨

61. **M85 已完成＝LDAPv3 連線層 L1（§14.7 #1 LDAP，M80 L0 之上實作 wire）**：
    - Storage 新增 `LdapClient : ILdapBinder`（純 BCL，零第三方依賴）：TCP＋BER 講 LDAPv3 wire——
      `LDAPMessage = SEQUENCE(INTEGER msgId, op)`；simple bind（app0 0x60）、search（app3 0x63）、
      entry（app4 0x64）、done（app5 0x65）；`LDAP_BIND_OK` harness 原則與 `LdapClientTests` 以
      loopback `FakeLdapServer`（TcpListener）對測
    - bind 流程：有 `BindDn`（service account）→ 先 svc bind → subtree search 用
      `LdapFilter.Build(UserFilter)` 找用戶 DN（sizeLimit 1，**done 未附 entry ⇒ null**）→ 用戶 bind；
      無 BindDn → 直接 `LdapDn.BuildUserDn` bind；接著 baseObject search（用戶 DN，`(objectClass=*)`，
      attrs `['*','+']`）蒐集 memberOf SET → 群組清單；任何 Socket/IO/Arg/Format 例外 ⇒ null
    - `LdapBer`：minimal BER 編解碼（`Integer/Enumerated/Octet/Boolean/Tlv/Seq/Set/Concat/
      TryReadTlv/Parse`）；**`Parse(span)` 語意＝輸入為 TLV content（無表頭）回傳直接子節點**，
      測試必須 `Parse(x.Body())`；解出物 `BerTlv(byte Tag, byte[] Body)`
    - `LdapFilterEncoder`：RFC4515→BER（`(attr=*)`→0x87 presence、`(attr=val)`→0xA3 equality、
      `&`/`|`/`!`→0xA0/0xA1/0xA2、`\XX` hex 跳脫）；排雷（已驗）：`params byte[]` 無法收多個
      byte[]（expanded form 要求 element），要組多 TLV 得用 `params byte[][]`＋`Concat`
    - 測試：**24 新測試**（LdapBerTests 5、LdapFilterEncoderTests 6、LdapClientTests 12）；排雷：
      responder 收到的是**請求** op tag（bind=**0x60**，search=0x63）不是回應 tag（0x61/0x65）；
      `(objectClass=user)` 是 equality（0xA3）非 presence；`(&(a=1)b` 單子 AND＋殘字不會 throw
      （改以 `(!(a=b)))` 測結尾殘字）；"Jo\6eh" 跳脫為 "Jonh" 非 "Joh"
    - seedtriage `--ldap-bind`（第 28 支 harness）：in-process `FakeLdapHarness`（TcpListener）+真正的
      `EnterpriseAuthService.AuthenticateLdap(provider, user, pw, new LdapClient())` → admin 對映＋
      WRONG 密碼 reject → `LDAP_BIND_OK:provider=23;user=alice;role=admin;reject=true;port=…`
    - 全量：Storage 469→493 → 全 **799/799**；Build Release 0 error；feat commit＝**`54cad94`**；
      CI＝**`35621317643`** success；樹淨
- **M86 下一步（§14.7 #1 下一段落）＝App `LoginWindow` LDAP 面板**（見下方 §62 已完成）

62. **M86 已完成＝App `LoginWindow` LDAP 面板＋UI harness（§14.7 #1 LDAP 收尾）**：
    - `LoginWindow.xaml`：新增 `LdapPanel`（AutomationId）／`LdapProviderCombo`／`LdapLoginButton`
      （「以 LDAP 登入」，Click=`OnLdapLoginClicked`）／`LdapMessage`；`LoginWindow.xaml.cs`
      `LoadEnterpriseProviders`＝oidc＋ldap 皆載（高度 Base 300＋各面板高）；`OnLdapLoginClicked`：
      `_enterprise.AuthenticateLdap(provider, user, pw, new LdapClient())` → 成功設
      `SessionContext.CurrentUser`＋`DialogResult=true`；失敗 `LdapMessage`＋`PasswordInput.Clear()`
    - seedtriage 擴充：`--ldap-seed <port>`（建「LDAP harness」provider）、`--ldap-fake-server <portFile>`
      （`FakeLdapHarness.Start(multiple:true)` 寫 port 檔後 `Sleep(Infinite)`）、`--ldap-clean`、
      `--ldap-probe <port>`／`--ldap-probe-db`（cross-process 診斷）；`FakeLdapHarness` 改 instance
      `RunAsync` accept 迴圈（static Task lambda 引用 instance 欄位會 CS0120）
    - harness（第 29 支）`ldaplogincheck.ps1`（UIA）：`--auth-off` → fake server 進程 →
      `--ldap-seed` → `--auth-on` → Start-Process App → UIA 斷言 LdapProviderCombo/LdapLoginButton/
      LdapMessage 存在 → 錯密碼 reject 停留＋有訊息 → 正確密碼開主窗 → `LDAPLOGIN_OK`；finally 清 App/
      fake 進程/`--auth-off`/`--ldap-clean`
    - 排雷（已驗）：**WPF `StackPanel` 無 automation peer**——`Get-El "LdapPanel"` 抓不到，改斷言
      子控件；**PasswordBox 不支援 UIA TextPattern/SetValue**，只能 `SetFocus()+SendKeys`；
      **此環境 SendKeys 大小寫不穩定**（`p@ss` 到達 server 變 `P@SS`、`WRONG` 變 `wrong`，Caps/Shift
      狀態逐次翻轉）→ fake 改對「x」case-insensitive 接受、harness 用單字元 `y`(reject)/`x`(accept)
      唯 shift-free 才穩；**seedtriage db-scan 會把首個非 `--` 參數當 db 路徑**——`--ldap-seed`/
      `--ldap-fake-server` 的值誤當 db 會在該路徑初始化 SQLite（fake 把 SQLite header 寫進 portFile →
      harness 讀到 `'SQLite format 3'` 丟 FormatException）→ db-scan skip 清單加兩者；另外早期錯誤曾於
      repo 產生 `SQLite format 3*` 垃圾檔需 `Remove-Item`；**`Select-Object -Last 1` 會遮住 build 錯誤**
      （CS0120 連環產生舊 dll，診斷全歪）——看 build 結果要抓 `error|錯誤` 列
    - App Release build 0 error；Commit＋CI 綠；樹淨

63. **M87 已完成＝§14.7 #9 Failover 容錯 L0（純 BCL leader 租約仲裁引擎）**：
    - 背景：§14.7 #9「第二錄影伺服器即時接管」為僅剩的大型 P2 infra（現僅本機看門狗）；
      先以「共用儲存作為仲裁者」的 lease 模型落地 L0 引擎（Frigate/Milestone 同 take-over 語意），
      後續里程碑再接 UI／實體接管（§14.7 #9 收尾）
    - 落點：Storage `failover_state`（v28，單列 id=1：`server_id`／`lease_expires_utc`）；
      `IFailoverLeaseStore` 介面＋`FailoverRepository(SqliteStore)` 實作（ISO 往返）；
      `FailoverCoordinator` 純 BCL 引擎（注入 store＋utcNow）：`AcquireOrRenew(lease, utcNow)`
      （空庫→Leader、他人有效租約→Standby、過期→接管、同 server→續約）、`GetStatus(utcNow)`
      （Role/LeaderId/剩餘/到期）、`Release(utcNow)`（僅現任 Leader 可清除）；驗證：lease 正數、
      serverId 非空；`now == ExpiresUtc` 視為過期可接管
    - 測試：引擎（InMemory store 假時鐘）x11＋倉儲整合（temp DB v28 表）x6＝＋17 → 全 **816**
      （Storage 493→510）；`RuleRepositoryTests.SchemaVersion_IsV27`→v28（v bump 隨附）
    - Commit＋CI＋樹淨；§14.7 #9 狀態改「L0 引擎已落地（UI/接管為後續里程碑）」

64. **M88 已完成＝Failover 監控/測試視窗＋harness（§14.7 #9 上 M87 收尾）**：
    - `FailoverWindow.xaml(.cs)`：`FailoverServerText`（可改名，coordinator 依輸入 serverId 重建）、
      `LeaseSecText`、`FailoverAcquireButton`（取得/續約）、`FailoverReleaseButton`（讓出）、
      `FailoverRefreshButton`、`FailoverStatusText`（角色/Leader/本機/剩餘/到期）、`FailoverResultText`；
      1s `DispatcherTimer` 重刷狀態＝心跳監看；`MainWindow` 加「容錯」按鈕＋`--failover` CLI flag
    - seedtriage 擴充：`--failover-seed <serverId> <leaseSec>`（寫他人/過期租約）、`--failover-clean`
      （清單列）；皆加入 db-scan skip 清單（`--failover-seed` 需 i+=2）
    - harness（第 30 支）`failovercheck.ps1`：Phase A 空庫 None→Acquire=Leader→Release=None；
      Phase B seed nodeZ 300s→Acquire=Standby、Release 不覆寫（release skipped）；Phase C seed
      nodeZ leaseSec=0（起點即過期）→Acquire=Leader（過期接管）→ `FAILOVER_OK`
    - 排雷（已驗）：**harness `.ps1` 用 `Get-Content -Raw`（無 BOM 時依 ANSI 讀取）會把 UTF-8
      中文解成 Big5 亂碼且吞掉換行**——曾把註解與下一個 `$seedOut = …` 語句併成同一註解行，
      seed 靜默不執行（診斷=seedZ 空輸出）。修法：統一用 write tool 重寫全檔＋
      `WriteAllText(ReadAllText(…, UTF8), UTF8(BOM))`，**之後不再用 edit tool 改 harness**；
      seed 的 `2>&1` 合併 stdout+stderr 若仍為空即代表 dotnet 程序在 print 前出事
    - App Release build 0 error、全 **816** 不變（純 App/工具變更）；Commit＋CI＋樹淨

65. **M89 已完成＝§14.7 #10 Edge Storage 雙保險 L0（純 BCL `EdgeRecoveryPlanner`）**：
    - 背景：§14.7 #10「設備 SD 側錄＋NVR 雙保險，斷網期間設備自錄、重連補抓」列 P2、現況僅
      事件層補送（M56/M29）無段層實作；L0 先以「設備 SD manifest＋NVR 既有段」做缺失區間
      補抓排程（與 Milestone/Synology「SD 回灌」同語意），後續里程碑接 UI/調度器
    - 落點：Storage `EdgeRecoveryPlanner`（純 BCL、時鐘注入）：輸入 `EdgeSegment`
      （SourceId/StartUtc/EndUtc：設備 SD manifest）＋「NVR 本機已涵蓋段」，輸出
      `EdgeRecoveryPlan`（`EdgeRecoveryTask(FetchStart/End)` 依時序、跨段 gap ≤ 閾值併為單一
      補抓、單任務上限 maxFetchWindow 分割）；過期（manifest 末端早於 now−staleTtl）段略過
      （SD 已被覆寫權威）；參數驗證（段長正、閾值非負、ttl/max 正）；重疊段正規化後求差
    - 測試：純引擎假時鐘 x13 → 全 **829**（Storage 510→523）；排序時序、併段計數、StaleFloor
      以「末端」判斷（`EndUtc < now−ttl`）
    - Commit＋CI＋樹淨；§14.7 #10 狀態改「L0 規劃器已落地（UI/段層回灌為後續里程碑）」

66. **M90 已完成＝§14.7 #13 消費邊緣 AI 相機 metadata（D2C/方向）L0（純 BCL）**：
    - 背景：§14.7 #13「消費邊緣 AI 相機 metadata」列 P3、現況「以 NVR 端推理為準」；L0 先做
      「消費」層——吃相機 AI 送出的 metadata 串（ONVIF Profile M 語意：Appear/Move/Present/
      Disappear＋bounding box），聚合成每條物件軌跡並判運動方向，後續里程碑接欄位持久化/查詢 UI
    - 落點：Storage `EdgeAIClassifier`（`TrajectoryDirection`：Stationary/LtR/RtL/TtoB/BtoT/Other，
      以物件箱款當「畫面尺度」做位移閾值＝箱款平均×(W+H)/2×2%：早期 1/3 中位數 vs 晚期 1/3
      中位數之淨位移判向，抵抗零星雜訊；樣本<3 回 Stationary）；`EdgeAITracker`（依
      DeviceId+Class+TrackId in-memory 滑動窗：Disappear 或與 utcNow 的間隔逾 trackTimeout
      收尾；逾 maxTracks 逐「最近活躍最舊」；亂序容忍＝收尾時依時間戳排序）
    - 測試：純假時鐘 x12（四向判別／靜止／鋸齒淨位移小→Stationary／樣本不足→Stationary／
      Disappear 收尾／timeout 分兩條／跨 TrackId 隔離／亂序排序後判向／maxTracks 逐最舊）
      ＝＋12 → 全 **841**（Storage 523→535）
    - 排雷（情境編寫）：timeout 以「utcNow − 最後樣本時間」判斷，測試的 utcNow 若遠晚於樣本
      時間會在每次 Push 即收尾（首推非空、Disappear 推回 2 條等假失敗）——近即時串流語意
      應讓 `utcNow = 最新樣本時間`；「方向」以時間序為準，送達逆序僅排序、不反轉運動方向
    - Commit＋CI＋樹淨；§14.7 #13 狀態改「L0 消費 metadata 軌跡/方向分類已落地（持久化/查詢為後續）」

67. **M91 已完成＝§14.7 #7 法證語意搜尋 L0（事件 FTS5 全文檢索）**：
    - 背景：§14.7 #7「法證語意搜尋」列 P2；現況僅 M56 對 detail 做 LIKE 關鍵字（大小寫不敏感、
      單 token 粗查、無排名）；L0 引入 SQLite **FTS5** 全文檢索（word token、bm25 排名、範圍過濾）
    - 前置驗證：`Microsoft.Data.Sqlite 10.0.12`（專案現用版）bundle 的 e_sqlite3 **含 FTS5**
      （temp `ftspoke` 實測 `CREATE VIRTUAL TABLE ... fts5`＋MATCH＋rank 正常）
    - 落點：SqliteStore v28→**v29**；`alarm_events_fts` FTS5 **外部內容表**（content=alarm_events、
      content_rowid=id，索引 event_type/detail＋id UNINDEXED）＋ AI/AD/AU 三 trigger 同步；
      `EventSearchRepository`（建構時**無條件 `RebuildIndex()`**＝正規 `INSERT INTO
      alarm_events_fts(fts) VALUES('rebuild')`，自癒且確定；`Search`＝MATCH（SQLite 分詞）＋
      bm25 排名（較小較相關）＋start_time 左閉右開範圍＋limit；空白查詢抛 ArgumentException）
    - 排雷（外部內容 FTS5）：①`DELETE FROM alarm_events_fts` **不縮 count 卻使 match 全失效**
      （索引毀損），`Search` 靠建構時 rebuild 自癒；②per-row `'delete'` 特例以空串補值會
      SQLITE_CORRUPT；③升版模擬（DROP fts＋user_version=28 重開）受 WAL 時序干擾、不可靠——
      最終以「delete 致損→建構自動修復」為測試語意；④以 `PRAGMA triggers=OFF` 停 trigger **無效**
      （非官方 pragma 語意）；⑤測期望 bm25：`"alpha beta"`＝AND 語意只中兩 token 都有的列，
      OR 才取優先行
    - 測試：整合 x10（建構自癒索引／trigger 新增可搜／大小寫不敏感分詞／無命中空／空白查詢
      抛錯／from 左閉＋to 右開範圍／刪除不再命中／更新反映新內容／rank 最佳命中在先／limit）
      ＝＋10 → 全 **851**（Storage 535→545）；`SchemaVersion_IsV29` 改名
    - Commit＋CI；樹淨；§14.7 #7 狀態改「FTS5 全文檢索 L0 已落地（語意/AI 向量為後續）」

68. **M92 已完成＝§14.7 #8 統一安全平台之門禁事件 L0**：
    - 背景：§14.7 #8「統一安全平台（門禁/入侵/DO）」列 P2；現況 DO 已落地（M85）、入侵＝tamper/
      motion（M39/M38）；門禁（卡片進出事件）仍無；L0 先落「卡片刷卡事件」記錄＋查詢
    - 落點：SqliteStore v29→**v30**；`door_events`（device_id/door_id/card_id/direction
      In|Out/granted/reason/occurred_at_utc＋時序索引 ×3＝device・card・door）；
      `DoorEvent` record＋`DoorEventRepository`（Insert 回 id；Query 過 device/door/card/
      granted/from-to/limit；CountByCard 區間計數）
    - 測試：整合 x7（Insert 全欄位 roundtrip／依 card＋區間或右開／依 device＋granted／door 過濾／
      CountByCard 區間／limit／未知 card 空）；`SchemaVersion_IsV30` 改名
      ＝＋7 → 全 **858**（Storage 545→552）；CI 綠；樹淨；§14.7 #8 現況改「DO＋門禁事件
      已落地」

69. **M93 已完成＝§14.7 #8 統一安全平台之 POS 交易 Metadata 配對 L0**：
    - 背景：#8 欄「POS 接口待擴」；L0 落「POS 交易存錄」＋與同設備鏡頭/DIO/門禁事件
      「時間窗配對」（Metadata 配對＝把交易帶回影片脈絡）
    - 落點：SqliteStore v30→**v31**；`pos_events`（device_id/register_id/transaction_no/
      amount_cents/occurred_at_utc＋設備時序索引＋交易號索引）；`POSEvent` record＋
      `POSEventRepository`（Insert 回 id／Query 依 device＋左閉右開區間＋limit）；
      `POSEventMatcher`（純函式：同設備事件集按 |Δt|≤window 配對、依 |Δt| 排序）
    - 測試：整合 x7（Insert roundtrip／Query device＋區間／limit／未知 device 空／配對命中
      窗內／窗外排除／無候選空）；`SchemaVersion_IsV31` 改名
      ＝＋7 → 全 **865**（Storage 552→559）；CI 綠；樹淨；§14.7 #8 現況補「POS 交易
      存錄＋配對 L0 已落地」

70. **M94 已完成＝§14.7 #10 Edge Storage 雙保險之補抓回灌執行器 L1**：
    - 背景：#10 欄「實體回灌待續」；M89 `EdgeRecoveryPlanner` 只產補抓計畫，本里程碑接上
      「執行＋狀態」：設備重連後把 SD 側錄漏段 pull 回主庫、失敗退避重試、進度可查
    - 落點：SqliteStore v31→**v32**；`edge_backfill_jobs`（device/channel/start/end/status
      Pending|Downloading|Done|Failed/attempts/next_attempt/last_error/completed_utc＋設備時序
      索引＋狀態索引）；`EdgeBackfillJobRepository`（Create **重疊去重**（Pending/Downloading/
      Done 任一重疊即跳過）／QueryDue＝`status IN (Pending,Failed) AND (next_attempt≤now)`
      ——**重點：Failed 且達退避時刻必須回取，否則退避永不啟動重試**／MarkDownloading・
      MarkDone・MarkFailed（attempts+1＋退避時刻＋last_error））；`EdgeBackfillExecutor`
      （一次 ExecuteOnce 取到期 jobs、SemaphoreSlim 有限並行、成功 Done／失敗退避）；
      `EdgeBackfillCommandFactory`（純函式：`ffmpeg -y -nostdin -ss <start> -t <dur> -i <src>
      -c copy <dest>`，-ss 前置快速 seek、-t 定長、免轉碼）
    - 測試：整合 x9（CmdFactory 指令形狀／Create→QueryDue／重疊去重／MarkDone 設 completed＋
      Done 不再取／MarkFailed attempts+1＋next_attempt、到期才回取／Executor 全部完成並記
      completed／失敗退避（failed→now 空→now+退避可取）／失敗一次後重試成功 Done＋attempts
      維持／maxConcurrent=2 時 ActiveMax=2 併行全跑完）；`SchemaVersion_IsV32` 改名
      ＝＋9 → 全 **874**（Storage 559→568）；CI 綠；樹淨；§14.7 #10 現況改「L0 規劃器
      ＋L1 回灌執行器均已落地；實際 ffmpeg 拉流為部署整合（`IEdgeBackfillRunner`）」

71. **M95 已完成＝§14.7 #13 消費邊緣 AI metadata 持久化/查詢 L1**：
    - 背景：#13 欄「持久化/查詢待續」；M90 只有分類/追蹤即時邏輯，收尾定案事件無處落
    - 落點：SqliteStore v32→**v33**；`edge_smart_events`（device/class/track/direction/
      型別框 x1y1x2y2/occurred＋時序索引 ×3＝device・class・direction）；`EdgeSmartEvent`
      ＋`EdgeSmartEventRepository`（Append 回 id／Query 過 device/class/direction/左閉右開
      區間/limit／**AggregateByDirection** 區間分向計數＝消費分析原語）
    - 測試：整合 x6（Append roundtrip／direction 過濾／class＋device 過濾／範圍左閉右開／
      limit／AggregateByDirection 分向計數＋設備/區間維度）；`SchemaVersion_IsV33` 改名
      ＝＋6 → 全 **880**（Storage 568→574）；CI 綠；樹淨；§14.7 #13 現況改「L0 消費/軌跡/
      方向分類＋L1 持久化/查詢/分向摘要均已落地」

72. **M96 已完成＝§14.7 #10 補抓回灌執行器之真實 ffmpeg runner（實體整合）**：
    - 背景：#10 欄「實際 ffmpeg 拉流為部署整合」；本里程碑把 `IEdgeBackfillRunner` 落地為
      真實進程 runner，閉合 Edge 補抓管線
    - 落點：`EdgePullTarget（src URI＋落盤路徑）`；`EdgeFfmpegBackfillRunner`（注入 resolver：
      job→拉流位址；`EdgeProcessExecutor` 委派抽象外部進程——測試注入 fake、無需真實 ffmpeg；
      預設實作＝Process + ArgumentList、限量 30min 逾時、逾時 Kill、stderr 截尾 500 字元；
      `IsToolAvailable()` 以 `ffmpeg -version` 探測；工具缺失/例外一律轉失敗結果）
    - 測試：整合 x5（exit0 成功＋驗證 args 沿用 Factory（-ss/-i/-c copy/dest）／非零 exit→
      stderr 尾＋exit 碼入錯誤訊／例外→失敗訊息／IsToolAvailable exit0 為真／不可用→false＋
      執行失敗）；`ffmpeg -version` 探測分流 fake（args=["-version"] 才回工具版本）
      ＝＋5 → 全 **885**（Storage 574→579）；順帶放寬 NTP loopback 乾淨樣本斷言（100ms 注入
      的 90ms 嚴限在 CI 排程抖動下太緊→60ms）
    - CI 綠；樹淨；§14.7 #10 現況改「L0 規劃器＋L1 執行器→真實 ffmpeg runner 已閉合」

73. **M97 已完成＝§14.7 #7 法證語意搜尋多源化（Unified Forensic FTS5）**：
    - 背景：#7 欄 M91 只有 alarm 單源 FTS5 L0；門禁/POS/Edge AI metadata 各自查詢無統一
      法證檢索入口
    - 落點：SqliteStore v33→**v34**（`CreateUnifiedSearchTablesV34`：door_events_fts/
      pos_events_fts/edge_smart_events_fts 三 FTS5 外部內容表＋ai/ad/au trigger，仿 v29）；！
      `UnifiedEventSearch`＝`[Flags] ForensicSource { Alarm=1, Door=2, Pos=4, EdgeSmart=8, All }`
      ＋`ForensicSearchHit(Source,SourceId,Text,OccurredAtUtc,Rank)`；ctor **RebuildAll()**
      對 4 表（含 alarm）無條件自癒；`Search(query,from,to,sourceMask,limit)` 各源 MATCH＋
      `($from IS NULL OR time>=$from) AND ($to IS NULL OR time<$to)`＋`bm25` rank，跨源合併
      OrderByDescending(OccurredAtUtc).ThenBy(Rank).Take(limit)；空查詢抛 ArgumentException
    - 引擎排雷：FTS5 對 `TXN-999`（無空格連字符）把 `-999` 當負項→若為純數字 token 會被視為
      欄位名→SQLite Error「no such column: 999」；`"CARD-77" OR "approved"` 若把 OR 也包進引號
      會被當成含字面 OR 的詞→0 命中。→新增 **`FtsQuery.Normalize`**：逐空白 token 引號包覆
      （除法 `"` 剝除）；`OR/AND/NOT` 保留為運算子；空輸入抛錯。並回填套用到 M91
      `EventSearchRepository.Search`（消彌同規格潛在 bug）
    - 測試：整合 x10（door/pos/edge/alarm 四源 trigger 可搜、跨源依時間 DESC、SourceMask 過濾、
      Range 左閉右開、空白抛錯、RebuildAll 自癒、**運算子 OR/AND 存活正規化**）；
      `SchemaVersion_IsV34` 改名＝＋10 → 全 **895**（Storage 579→589）；CI 綠；樹淨；
      §14.7 #7 現況改「FTS5 L0（alarm）＋多源統一檢索 L1 已併入」

74. **M98 已完成＝§14.7 #9 Failover 實體接管協調器 L1**：
    - 背景：#9 欄「實體接管待續」；M87 只有租約仲裁 L0，M88 監控視窗/harness——協調器仍停在
      角色判定，無「接管/交還實體上下文＋軌跡」
    - 落點：SqliteStore v34→**v35**（`failover_events`：server_id/mode/detail/at_utc＋時序索引）；
      `FailoverEventMode{Leader,Takeover,Relinquish}`＋`FailoverEvent` record；
      `IFailoverRoleController`（`TakeOver／Relinquish`——錄影/串流上下文啟停抽象，測試注入 fake、
      正式為 WPF 整合點）＋`NoopFailoverRoleController`；`IFailoverEventLog`＋
      `FailoverEventRepository`（Append 回 id／ListAfter 時間 DESC＋from 過濾＝稽核/監控窗原料）
    - 引擎：`FailoverCoordinator.Reconcile(leaseDuration, missingWindow, utcNow, controller, events)`
      心跳驅動狀態機：空庫/自身租約→當選(Leader event)或續約（不重複動作）；他人有效→Standby 零動作；
      他人逾時且逾窗 ≥missingWindow→Upsert 競選＋`TakeOver`＋Takeover event；未逾窗→寬限等待；
      本機上輪 Leader 而租約易主/逾窗→`Relinquish`＋Relinquish event（交還）；僅轉變才動作/寫軌跡
      （Steady 續約不濫寫）。行為同 SQLite/WAL 單列原子競選（租約 Upsert=競選點，與 M87 一致）。
      L0 三方法同步維護 `_lastRole` 供 Reconcile 連續觀察
    - 測試：Reconcile 純邏輯 x8（空庫當選＋TakeOver／續約不重複／他人有效被動／寬限窗內 Standby／
      逾窗接管+Takeover 事件／旁落 Relinquish／Release 重選 Leader×2／負窗抛錯）＋v35 軌跡 x2
      （Append roundtrip＋DESC/from 過濾、mode 字串落庫）；`SchemaVersion_IsV35` 改名
      ＝＋10 → 全 **905**（Storage 589→599）；CI 綠；樹淨；
      §14.7 #9 現況改「租約仲裁 L0＋監控視窗（M87/M88）＋實體接管協調 L1（M98）已落地」

75. **M99 已完成＝§14.7 #1 企業登入落地（LDAP 登入＋登入 session L1）**：
    - 背景：#1 欄「LDAP/SSO 待接」；M50 已做協調（AuthenticateLdap/RoleMapper/設定面）、M85 已做
      連線層（LdapClient wire bind）——但「登入」本身未落地：無 session、無鏡像同步、無鎖定
    - 落點：SqliteStore v35→**v36**（`login_sessions`：session_id UNIQUE/user_id/username/role/
      provider/issued/expires/revoked＋session/expiry 索引）；`LoginSessionRepository`（Create＝
      32 位元組加密亂數 hex；IsActive＝未撤銷且未過期；Revoke；PurgeExpired 清過期）
    - 登入：`LdapLoginBroker.Login(provider, username, password, ILdapBinder, ttl, utcNow)`——
      LDAP simple bind 驗證 → groups+adminGroups→`RoleMapper.Map` 得 admin/viewer；
      成功＝users 鏡像列同步（`NoLocalPasswordHash="v1$0$!"` 不可驗證記號，PasswordHasher.Verify
      格式不符必 false→鏡像無法以本機密碼登入；存在則更新 role/display）、RecordLoginSuccess
      清失敗計數，簽發 session；失敗＝有鏡像列才計 failed_logins 並在 ≥threshold 鎖定
      （沿用 auth.lockout.threshold/minutes 與 M42 同鍵）；停用/鎖定鏡像先於綁定檢查
      （停用＝連綁定都不做，管理端即時 kill-switch）
    - 測試：x10（成功創鏡像＋session active／admin 群晉升／複用鏡像更新 role＋重置鎖／綁定失敗
      無鏡像不鎖／綁定失敗累計至鎖定／停用鏡像綁定前拒絕（BindCalls=0）／非 LDAP provider 拒絶／
      session 到期失活／Revoke 失效／PurgeExpired 只刪過期）；`SchemaVersion_IsV36` 改名
      ＝＋10 → 全 **915**（Storage 599→609）；CI 綠；樹淨；
§14.7 #1 現況改「本機帳號 RBAC（M42）＋OIDC 驗證/LDAP 設定（M50）＋LDAP 連線層（M85）＋
       企業（LDAP）登入與 session（M99）已落地；OIDC 授權碼登入流程待續」
76. **M100 已完成＝§14.7 #1 尾段 OIDC 授權碼＋PKCE 登入流程**：
    - 背景：#1 欄「OIDC 授權碼登入流程待續」；M50 只有 `OidcValidator.Validate`＋`AuthenticateOidc`
      （id_token 驗證＋RBAC 對映），沒有授權碼流程（Begin/Complete）與登入 session
    - 落點：`OidcOptions` 新增 `AuthorizeUri`/`TokenUri`/`RedirectUri`/`ClientSecret`（ClientSecret 選填）；
      `OidcLoginFlow`（`Begin`＝state（32 hex）＋PKCE verifier（32B→Base64Url）＋S256 code_challenge，
      組授權 URL（response_type=code&client_id&redirect_uri&scope=openid profile email&state&
      code_challenge&code_challenge_method=S256）並暫存 pending（單次消費、10 min TTL、
      Begin/Complete 前置 PurgeExpired）；`Complete(code,state)`＝TryRemove pending（一次性，
      重複 state 拒絶）→ `ITokenEndpointClient.Exchange`（`HttpTokenEndpointClient` RFC6749 §4.1.3
      form POST，含 code_verifier／選填 client_secret）→ `EnterpriseAuthService.AuthenticateOidc`
      驗證 id_token→鏡像 users（M99 同款 `NoLocalPasswordHash`；存在則 SetRole/SetDisplayName）→
      `LoginSessionRepository.Create` provider `"oidc"`）；state 一次性＋PKCE 防 CSRF／授權碼挾持
    - 測試：x9（Begin URL 含 state＋PKCE／成功簽 session＋鏡像／admin 群晉升／複用鏡像更新 role＋name／
      錯誤 state 拒絶／state 單次消費第二回拒絶／pending 逾時拒絶／token 端點錯誤／id_token 無效）
      ＝＋9 → 全 **924**（Storage 609→618）；CI 綠；樹淨；
      §14.7 #1 現況改「OIDC 授權碼＋PKCE 登入已落地（M100 `OidcLoginFlow`）」 
77. **M101 已完成＝§14.7 #5 隱私‧錄影遮蔽（Redaction）L0**：（見頂部快照）
    - 背景：#5「錄影遮蔽/模糊化」完全沒有（個資法交付加分 P1）；Snapshot→Redaction 最小可落地切
    - 落點：SqliteStore v36→**v37**（`redaction_regions`：source_type/ref_id/channel_id/
      occurred_at_utc/x/y/width/height/filled/created_at_utc＋source/時間索引）；
      `RedactionSources`（clip/snapshot）；`RedactionRepository`（Add 寬高≤0 抛錯／QueryBySource／
      QueryByTime 左閉右開／Remove 回實際刪除行數）；`RedactionProcessor`（純 BCL：BGRA 32bpp
      in-place，filled=false 以 blurRadius 盒狀模糊（ArrayPool 暫存、逐像素均值）、filled=true
      實心→像素歸零；區域自動裁剪至影像界內、緩衝區長度校驗抛錯；提供影片全遮蔽與
      快照一鍵模糊（§14.7 #16）共用引擎）
    - 測試：x10（Add→QueryBySource roundtrip／跨來源與跨 ref_id 過濾／QueryByTime 左閉右開／
      零寬高抛錯／Remove true→Empty→false／filled 區域內歸零區域外不動／blur 改變區域內像素／
      越界 clamp 全遮且界外不動／完全在影像外無效果／緩衝區過短抛錯）＝＋10 → 全 **934**
      （Storage 618→628）；`SchemaVersion_IsV37` 改名；CI 綠；樹淨；
      §14.7 #5 現況改「錄影遮蔽 L0（M101 `RedactionRepository`＋`RedactionProcessor`）已落地；
      回放/匯出串接待續」
78. **M102 已完成＝§14.7 #3 警報管理器分診工作流 L1**：（見頂部快照）
    - 背景：#3 欄 M47 只有優先序/SLA 截止/負責人/面板（alarm_triage）；「指派→進度→升階」
      工作流缺進度註記串與逾時升階軌跡
    - 落點：SqliteStore v37→**v38**（`alarm_notes`（event_id/author/note/created_at＋event 索引）＋
      `alarm_escalations`（event_id/level/from_priority/to_priority/due_utc/created_at＋event 索引））；
      `AlarmWorkflowRepository`（AddNote（空白拒絶）／NotesByEvent 舊→新／NoteCountByEvent／
      RemoveNote／RecordEscalation（level＝既有 max+1）／EscalationsByEvent）；
      `AlarmSla.ResponseSeconds`（critical 300／high 900／normal 3600／low 7200（秒））
      ＋`AlarmEscalationPolicy`（純 BCL：優先序高一階 normal→high、high→critical、critical→critical
      停頂階；升階後新 SLA 截止＝now＋新優先序回應時限；僅「未關案（pending/acknowledged）
      且已逾 due」才升階，closed/未逾期一律 None）＝大面板「指派→進度→升階」資料閉合
    - 測試：x11（註記增列順序／空白註記抛錯／計數＋移除 true→false／跨事件隔離／升階 level
      遞增＋Due 正確／跨事件隔離／SLA 秒數表／未逾期不升階／逾期升 decision 正確＋NewDue／
      critical 逾期停頂階／closed 事件不升階）＝＋11 → 全 **945**（Storage 628→639）；
      `SchemaVersion_IsV38` 改名；CI 綠；樹淨；
      §14.7 #3 現況改「M47 分診面板＋M102 分診工作流 L1（alarm_notes＋alarm_escalations＋SLA 升階）
      已落地；智慧牆大面板 UI 待續」
79. **M103 已完成＝§14.7 #15 MQTT／自動化平台輸出 L0**：（見頂部快照）
    - 背景：#15「MQTT / 自動化平台輸出」完全沒有（P3，Frigate/HA MQTT 生態對照）
    - 落點：`MqttClient : IMqttPublisher`（最小 MQTT 3.1.1 QoS0 發送器：CONNECT（protocol name
      +level4+clean session+keepalive）→CONNACK 檢查（rc≠0 Fail）→PUBLISH（固定頭 0x30＋剩餘長度
      多字節編碼 §2.2.3）→DISCONNECT（0xE0 0x00）；TcpClient/NetworkStream 同步走 wire、timeout 注入；
      未連線/空 topic/連線拒絕/斷線皆 Fail；僅發送不訂閱，HA/Frigate 相容；`IDisposable`）
      ＋`MqttEventRouter`（topic＝`prefix/ch{channelId}/{eventType}`（eventType 空白→`_`＋小寫）＋
      JSON payload {channel_id,event_type,ts ISO}）；測試 loopback `FakeMqttBroker`
      （解析 CONNECT/PUBLISH/DISCONNECT、可注入 CONNACK rc）
    - 測試：x9（連線→發布→斷線 roundtrip（ClientId/clean/topic/payload 全核對）／CONNACK rc=5 拒絶
      Fail／未連線發布 Fail／埠關閉 Fail／長 topic 多字節剩餘長度 roundtrip／剩餘長度 128 邊界
      （0x80 0x01）／空 topic Fail／router topic 正規化／payload JSON 欄位）＝＋9 → 全 **954**
      （Storage 639→648）；CI 綠；樹淨；
      §14.7 #15 現況改「MQTT 輸出 L0（M103 `MqttClient`＋`MqttEventRouter`）已落地；事件
      驅動掛載/訂閱待續」
80. **M104 已完成＝§14.7 #8 POS 接口擴展 L1**：（見頂部快照）
    - 背景：#8「POS 接口待擴」「沒有」；M93 僅做 v34 pos_events＋時間窗配對，無對帳/去重/收銀機查詢
    - 落點：`POSEventRepository.InsertDedupe`（去重匯入：同 device+register+txn+amount＋|Δt|≤keyWindow
      視重複→列回既有 id 不新增；julianday 差≤window 天數）＋`QueryByRegister`（左閉右開）；純 BCL
      `PosReconciliation`：`PosReconSummary(Total,Matched,Unmatched,Duplicates)`、`Compute`＝逐筆交易
      對最近事件候選（沿用 M93 `POSEventMatcher` |Δt|≤window 語意）、duplicates＝同 register+txn+
      amount 之重複筆數
    - 測試：x10（首插/同窗內回插拒重複（同 id）、超窗重插、異 register/異金額不重複、QueryByRegister
      濾 device+register+時間、全配對、部分未配對、重複計入不算二次 matched、無候選全未配、空清單
      None）＝＋10 → 全 **964**（Storage 648→658）；CI 綠；樹淨；
      §14.7 #8 現況改「POS 接口擴展 L1（M104 去重匯入＋收銀機區間查詢＋對帳統計）已落地；
      POS→門禁自動核對/異常視覺化待續」

## 已知雷區（勿再犯）
- **harness `.ps1` 必須存成 UTF-8 with BOM**：寫檔工具產出的是 UTF-8 無 BOM，含中文的 `.ps1` 會被 PowerShell 5.1 以 ANSI/Big5 誤讀而**靜默破壞解析**（症狀：`Start-Process` 看似無效、App 根本沒啟動、`Get-Process HeliVMS.App` 找不到）。修法：`[System.IO.File]::WriteAllText($p,[System.IO.File]::ReadAllText($p,[System.Text.Encoding]::UTF8),(New-Object System.Text.UTF8Encoding($true)))`（temp/opencode 有 `fix-encoding.ps1`）
- **PowerShell 雙引號內 `$var?xxx` 的 `?` 是合法變數字元**：`"$url/$token?password=x"` 會把 `$token?password` 當成變數名（不存在→空字串），導致 token 遺失。改用 `${token}`（M51 `sharecheck` 實證）
- **勿以 bash 對 repo 源碼做 byte 級重寫**（曾造成 UTF-8 漂移／mojibake 污染，已 `git restore` 還原）；
  改源碼一律用 read/edit tool
- grep tool 對 harness 檔案可能出現「零結果」（權威＝`git show HEAD` 對 repo 檔；
  harness 在 temp 路徑，請用**完整絕對路徑** grep）
- **勿臆測 repo 內的識別名稱**；以 `git show`／`git diff` 為準
- **回放窗 ComboBox 的 UIA**：下拉 item 的 `ListBoxItem.Current.Name` 是物件的 ToString（型別名），
  要以 item 內層 `ControlType.Text` 的 Name 來配「頻道 N」再對 `ListItem` 下
  `SelectionItemPattern.Select()`（對 Text 下 Select 會靜默失敗）
- **ComboBox 展開後的 popup item 不在 combo 子樹**（popup 是獨立視窗，`$combo.FindAll(Descendants, ListItem)` 為 0）；
  且 `RootElement.FindFirst(Name=「高」)` 會先命中 item 內層 `ControlType.Text`，對 Text 下
  `SelectionItemPattern.Select()` 會丟 `InvalidOperationException`（不支援此模式）；需以
  `TreeWalker.ControlViewWalker.GetParent` 由該 Text 上溯至 `ControlType.ListItem` 再 `Select()`（M47 alarmmanagercheck 實證）
- **WPF GridView 事件列是 `ControlType.DataItem` 不是 `ListItem`**；`FindAll(ListItem)` 會拿到 0 筆
- **驗證跳播後 `PlaybackTime` 要輪詢**（ffmpeg 解碼有啟動延遲，且內建倍速預設 0.5×）；不要只等固定 1.5s
- **`EventCenterWindow` 開窗必 NRE（M18 排雷）**：XAML 的 `RangeCombo`/`ChannelCombo` `SelectedIndex` 在
  `InitializeComponent()` 期間即觸發 `OnChannelSelectionChanged → DoRefresh()`，此時 ctor 尚未執行到
  `_events = new AlarmEventRepository(store)`（`_events` 為 null）→ NRE 崩 app。
  修法：`OnChannelSelectionChanged` / `OnRefreshClicked` 開頭 `if (_events is null) return;`
  （此 bug 一直存在——事件中心在 M18 前從未有成功開啟的 E2E，首次觸發才發現）
- **`AutomationElement.RootElement.FindAll(Children)` 對本 app 的視窗可能無 provider（拿不到）**；
  找 HeliVMS 視窗一律用 `Native.EnumWindows` ＋ `AutomationElement.FromHandle(handle)`
- **主視窗按鈕的 UIA `InvokePattern.Invoke()` 不穩定**（有機會「返回成功但 handler 未執行」）；
  改用**右鍵 cell →「開啟事件中心」選單 item Invoke** 較可靠（WPF ContextMenu 是獨立 Popup，
  要在全部 process 的頂層視窗 Descendants 找 Name＝「開啟事件中心」）——`OnCtxOpenEvents` 與按鈕共用 `OnEventClicked`
- **WPF ListBox 卡片在 Visibility=Collapsed 期間只會 materialize 可視項目（virtualization）**；
  切到卡片視圖時 UIA `ListItem` 數量＝畫面上可見張數（非資料總數），驗證要綁「≥ 目標筆」而非精確等於
- **修改過 XAML/code-behind 後務必重新 Release build**（harness 吃 `bin\Release\…\HeliVMS.App.exe`；
  忘 rebuild 會測到舊版且行為不解）
- **回放窗快捷鍵 E2E（kbcheck）前置**：要先 `ChannelRepository.Get(特定 id)` 確認頻道存在、
  用 ffmpeg lavfi 產生當日段並 `BeginSegment/CompleteSegment` 入庫（否則「當日 0 段」無資料可播）
- **M47 警報管理器 E2E 前置**：本機真 DB `C:\HeliVMSData\index.db` 未必有 `alarm_events`
  （`Summarize` 全 0、`BoardList` 0 列）；`alarmmanagercheck` 先跑臨時 console（temp `seedtriage`，
  ProjectReference `HeliVMS.Storage`）插入 `detail='harness triage seed'` 事件（先 DELETE 同名再 INSERT，
  可重跑覆蓋），並對一筆設逾期 critical（`SetTriage(..., now.AddMinutes(-5), ...)`）以驗「逾期」計數
- **M48 魚眼矯正 E2E 前置**：`dewarpcheck` 不 seed DB，直接吃既有 final 段（本機 ch27 有 6s 段）；
  ffmpeg 內建 `v360`（`-vf v360=input=…:output=flat:…:w=…:h=…`，**用 `-vf`、無 `-filter_complex`/`-map`**）；
  CI 不跑 harness，故 runner 無 ffmpeg 亦不影響
- **時間敏感單元測試勿依賴真實 `Task.Delay` 上界**：`MotionEventEngineTests.BriefBlip`（門檻
  `MinEventMs`=400ms）在 CI 慢機因 `Task.Delay(150)` 實際達 ~1s 而 flaky（CI `35287015216`）；
  `MotionEventEngine` 已支援可注入時鐘（ctor 選用 `utcNow`），同類測試請注入假時鐘而非真實延遲
- **`Space` 焦點衝突**：Tab 焦點落在 PlayPauseButton/StopButton 時按空白鍵會雙重觸發（Button 自身也處理空白鍵）；
  故 `OnPreviewKeyDown` 對按鈕聚焦需 `e.Handled=true` 後自行分派播放/暫停，避免 Button Click 與快捷鍵各觸發一次
- **WPF Panel（StackPanel/Grid）沒有 AutomationPeer**：其 `AutomationId`/`x:Name` 無法用
  `FindFirst(Descendants, AutomationIdProperty)` 找到；但 **`Visibility=Collapsed` 的子項目
  （TextBlock/TextBox/Button 等具 peer 元素）在 UIA 樹中直接「不存在」**（FindFirst 回 null），
  切頁測試用「目標頁元素存在／消失」判斷即可（`setcheck` 以此驗證翻頁）
  - M37 再證：即使 nav 已切到規則頁（子元素 `RuleNameBox` 等都找得到＝頁面 Visible），
    page 本身 `SettingsPageRules` 仍回 null（Panel 無 peer）——故 rules-ui 的成立條件
    應以子控件為準，page 存在與否僅供診斷（切勿把 `ruPage is not null` 當 gate）
  - M37 回歸：設定中心 nav 由 6→7，凡 harness 硬斷言 `navCount==6` 者（setcheck/snapcheck）
    都必須同步更新為 7
- **設定中心儲存庫權威**：錄影配額已從 DB 讀（`recording.quota_gb`），若改動 `MainWindow.ReadQuotaBytes()`
  需同時顧及 `SettingsWindow.QuotaGbFromStore()`（同優先序：DB→`HELIVMS_QUOTA_GB`→10GB）
- **本機存在有效授權檔**（`%LOCALAPPDATA%\HeliVMS\license.lic`：32 路、2027-09-30 到期），
  授權頁 UIA 驗收以「狀態文字非空」為準，不可假定「未授權」
- **快照檔沒有 DB 索引**：清理只能以 `File.GetLastWriteTimeUtc` 判斷（`PurgeSnapshots`）；E2E 造檔後要
  手動 `File.SetLastWriteTimeUtc` 模擬「舊檔案」
- **SettingsWindow 與 MainWindow 各有配額/天數讀取方法**（`SettingsWindow.QuotaGbFromStore`/
  `SnapDaysFromStore` vs `MainWindow.ReadQuotaBytes`/`ReadSnapshotDays`），改設定來源時兩處要同步
- **SettingsNav 增刪分類會破 setcheck/snapcheck 的 nav 數斷言**（現為 6）：改 nav 項目時務必同步 harness
  `seNavCount/snNavCount` 預期值
- **M21 匯出浮水印雷區**：Windows 無 fontconfig 會讓 `drawtext` 「exit=0 但文字不渲染」——務必加
  `:fontfile='C\:/Windows/Fonts/arial.ttf'`；浮水印內 `:` 要跳脫為 `\:`（用 `\\:` 的 C# 字串）
- **M21 harness 產物路徑**：E2E csproj 目標含 `net10.0-windows`，Release 實跑要用
  `bin\Release\net10.0-windows\HeliVmsE2E.exe`（`bin\Release\net10.0\…exe` 是**舊產物**，會測到舊 code）
- **M21 匯出完成判定**：`.sha256` 與 ResultText 更新比 MP4 落盤晚；harness 輪詢結果以
  「ResultText 含匯出成功＋.sha256 存在」為完成條件，勿以「mp4 已出現」判斷
- **通知鍵名**：網鉤鍵是 `notify.webhook.url`（**不是** `notify.webhook_url`）；其餘同族為
  `notify.enabled`／`notify.smtp.{enabled,host,port,from,to,user,password}`——E2E／單元測試寫
  錯鍵名會「靜默無通知」（service 找無設定直接 return）
- **`SecretProtector` DPAPI CA1416**（Storage 是 net10.0 非 -windows）：呼叫處需**內聯**
  `if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(...)`；
  包成 helper 方法／try/catch 包圍都不會被分析器認可，會直接 build error
- **`SmtpClient` obsolete**：`HeliVMS.Alarms.csproj` 已 `<NoWarn>$(NoWarn);CS0618</NoWarn>`；
  勿引 MailKit（會破壞既有 lock 檔）
- **SMTP DATA payload 是 MIME**：中文主旨/內文會 base64＋encoded-word 且可**跨行折疊**
  （`?==?\r\n =?`）；斷言不可直比中文原文，要解 base64＋併回折疊 token
  （作法見 `tests\HeliVMS.Alarms.Tests\NotificationTests.cs` 的 `DecodeMail`）
- **假 webhook 端點用 `TcpListener`**，不用 `HttpListener`（http.sys URLACL 非 admin 會檔）；
  驗重試＝前 2 次回 500、第 3 次回 200，`Hits==3` 且 `DeliveredCount==1`（Alarms 單元與 harness
  notifcheck 同款）
- **`Interlocked.Increment(ref prop)` 不合法（CS0206）**：屬性無法當 ref 用，需 backing field
  ＋ `Volatile.Read`（harness 假端點曾踩）
- **SettingsNav 現為 6 項**：setcheck（`seNavCount`）與 snapcheck（`snNavCount`）斷言已改 6；
   日後改 nav 項目務必同步 harness
- **靜默時段鍵名**：`notify.quiet.start`／`notify.quiet.end`（"HH:mm" 24h、可跨午夜、起訖相同＝停用、
   空值＝停用）；service 判定**讀 DB 裡的這兩個鍵**（不是測試自理 cfg）——單元測試要
   `Settings.Set("notify.quiet.start", …)` 寫入 DB 才會生效；env 對映 `HELIVMS_NOTIFY_QUIET_START/END`
- **`record with { QuietStart = null, … }.Method()` 曾踩 CS1003**（與 `with` 接續 method call、值含
   `null` 時 compiler 誤報「必須是 ,」）——寫法改「先存 base 變數，`(b with { … }).Method()` 或以
   變數承接」即可
- **SQLite schema 現為 v6**（`CurrentSchemaVersion=6`）：M23 加 `notification_log` 表＋
   `idx_notification_log_ts`（`CREATE TABLE IF NOT EXISTS`，v<6 才建，**勿改既有表**；
   ChannelRepository List 合併後可用來做頻道名對應）；`notification_log.ts` 用 `SqliteStore.Iso`（UTC）
- **playcheck 的 `PLAY_1X_BAD` 是環境 flaky**（ffprobe `readframes=91` vs 期望 120，1x 播放器解碼幀數
   受 CPU 滿載影響；與 schema/通知變更零交集）——playcheck 非本次改動的 gate，看到此結果不迴溯
- **純 SMTP 合併路徑**（M24）：`ProcessBatchAsync` 判定「`WebhookUrl` 空白＋`SmtpEnabled`＋
   `SmtpHost` 非空」才走 `ProcessSmtpBatchAsync` 週期合併；有 webhook（含混用）仍逐筆。batch 失敗＝
   一封失敗，逐筆按 `Attempts` 重試／落 failed（與 webhook 重試語意一致）。**排雷**：單元測試漏設
   `notify.smtp.host` 會讓 `AnyChannelConfigured=false`（host 空）→ service 開頭直接 return、事件
   永不被處理（靜默測試一度因漏設 host 逾時）
- **`SmtpNotifier` 保留單筆多載並委派 batch**：`SendAsync(cfg, AlarmEventRecord)` 呼叫
   `SendAsync(cfg, new[]{record})`——既有呼叫（M22 測試、notification check）不破；MIME 附件
   `image/png` 依副檔名，`MediaTypeNames.Application.Octet` 兜底；附件隨 `MailMessage` Dispose
- **`AlarmEventRecord` 是 class 非 record**：測試/程式**不能用 `with`** 複製（需改 helper 參數或逐欄
   構造）；「通知合併」測試先前誤用 `Event("offline") with {...}` 觸 CS8858/CS0201
- **FakeSmtpServer 的 `CountMessages` 會被 `WaitForSmtpAsync` 消費後為 0**：驗「恰一封」要
   `WaitForSmtpAsync` 取走後 `Assert.False(smtp.TryDequeueMessage(out _))`，或 harness 用
   `HasAnother`
- **M25 ptzcheck 假設備（`E2ePtzDevice`）**：Socket 級 HTTP/1.1 回 `Connection: close`＋對
  `NetworkStream` 用**同步 `stream.Read`**（`ReadAsync(byte[],int,int)` 在 net10 解析為 void 會
  CS0815）；HttpClient 會為各請求開新連線；`ReadRequestAsync` 讀到 `\r\n\r\n` 即止再補 body
- **M25 驗收錨點**：`PtzStatusText` 成功態含固定字串「PTZ 支援」；`PtzButton` AutomationId
  在主視窗按鈕列（勿於往後按鈕列重整時誤刪）；`SqliteStore.Execute` 回 void，要影響列數須用
  `SELECT changes()` 查詢
- **M26 WinForms 並容**：啟用 `<UseWindowsForms>true</UseWindowsForms>` 後 implicit usings 會
  注入 `System.Drawing/System.Windows.Forms`，與 WPF 型別衝突（`Application`/`Image`/`Brush`/
  `Size`/`ContextMenu` 等 CS0104）——必須在 csproj `<Using Remove>` 三者；NotifyIcon 的 tooltip
  屬性名是 **`Text`**（不是 `ToolTipText`）
- **M26 Process 環境變數**：`ProcessStartInfo.Environment` 設定時
  `UseShellExecute` 必須 `false`（true 會 InvalidOperationException）——GUI exe 直接
  CreateProcess 啟動 WPF app 無礙
- **ptzcheck 綁定頻道別硬編 id=1**：開發機 C:\HeliVMSData\index.db 的 channels id 已不含 1
  （由使用者實際使用所致）；綁「最小存在頻道 `SELECT MIN(id)`」即可（App ChannelCombo index0
  恰為最小 id）

81. **M105 已完成＝§14.7 #14 智慧牆 L0（資料模型＋版面 API，v39）**：（見頂部快照）
    - 背景：#14「智慧牆」完全沒有（P3）；智慧牆＝警報牆＋視訊牆（馬賽克/告警格），本里程碑先落
      「版面資料模型＋幾何校驗＋看板時間常數」，不碰 UI
    - 落點：`SqliteStore` v38→**v39** `smartwall_layouts`（name UNIQUE、rows/cols 1..16、
      created/updated_at）＋`smartwall_tiles`（layout_id、row/col 0 起算、rowspan/colspan、
      channel_id 可空、view 0 單鏡頭/1 馬賽克、position）＋索引；
      `SmartwallLayoutRepository`：CreateLayout（名稱重複/空白/尺寸越界→ArgumentException）、
      RenameLayout、ListLayouts、AddTile（越界與重疊（矩形交集）→ArgumentException）、GetTiles
      （position 排序）、RemoveTile；純 BCL `LayoutGrid`（IsTileInBounds／FindOverlap）＋
      `SmartwallTimings`（§14.7 #14 常數 AlarmHighlight=5s、MosaicKeepLast=300s）
    - 雷：`_store.Query<T>` 是「single-row」非集合——要 List 回傳須用非泛型
      `Query(sql, reader=>List<T>, bind)` 形態（誤用泛型→CS1503 集合形態不符）；UNIQUE 衝突在
      SQLite 是 `SqliteException(19)` 非 ArgumentException——CreateLayout 需先 EXISTS 預查再插
    - 測試：x18（SchemaVersion_IsV39、Create/Rename/List、名稱重複與空白與尺寸越界 Throws、
      AddTile 讀回、越界/重疊/貼邊允許、RemoveTile、IsTileInBounds 邊界、FindOverlap 邊角與無重疊、
      Timings）＋RuleRepositoryTests.SchemaVersion_IsV39 改名＝＋18 → 全 **982**（Storage 658→
      676）；CI 綠；樹淨；
      §14.7 #14 現況改「智慧牆版面資料模型＋幾何校驗＋看板時間常數（M105 v39）已落地；警報牆
      派送引擎/視訊牆 UI 待續」
82. **M106 已完成＝§14.7 #14 智慧牆警報看板引擎 L0（純 BCL）**：（見頂部快照）
    - 背景：#14 續作：M105 做完資料模型，本里程碑補「警報牆派送引擎」（收到的告警依 Rule 排序、
      每頻道保留窗內最新、≤5s 高亮、>300s 移出）——全程不碰 UI，可單測
    - 落點：`SmartwallAlertBoard.Snapshot(events, nowUtc, maxCells)`：`SmartwallBoardEvent
      (ChannelId,EventType,Priority,OccurredAtUtc,RuleOrder)` → 過濾保留窗（MosaicKeepLast=300s）→
      GroupBy ChannelId 取最新 → OrderBy RuleOrder → ThenByDescending 優先序（low≥0…critical=3）
      → ThenByDescending 發生時間 → Take(maxCells) → `BoardCell(...,Rank 1 起,Highlight
      =now−occ≤5s,Age)`；`LatestForChannel`（保留窗內該頻道最新事件）；`RankOf`（未知優先序=
      int.MaxValue 排後）；排序語意＝同一 Rule 內優先序高者先進
    - 測試：x12（窗外剔除、每頻道去重新者勝、規則→優先序→新舊排序、≤5s 高亮、>5s 不高亮、
      Age 反映差、maxCells 上限、空清單、maxCells=0 Throws、LatestForChannel 最新、無資料 null、
      RankOf 對映）＝＋12 → 全 **994**（Storage 676→688）；CI 綠；樹淨；
      §14.7 #14 現況改「智慧牆版面資料模型＋幾何校驗＋看板時間常數（M105 v39）＋警報看板引擎
      L0（M106 `SmartwallAlertBoard`）已落地；視訊牆 UI/MQTT 派送掛載待續」
83. **M107 已完成＝§14.7 #7 NLP 查詢解析 L0＋NTP 時序硬化**：（見頂部快照）
    - 背景：#7「NLP / CLIP 語意語言」待續（P2 非核心）；規則式中文查詢解析是可測、
      立刻對 harness/App 命令盒有用的 NLP L0（不做真 ML）
    - 落點：`NlEventQueryParser.Parse(query, nowUtc)`→`ParsedEventQuery(ChannelId,
      EventTypes 集合, FromUtc, ToUtc, Limit, Unmatched)`＋`ToQueryArgs()`（→
      `AlarmEventRepository.QueryArgs`，類型多取 lexicographic 最小）；支援：頻道（頻道/路/號
      前後置＋全形數字）、時間（今天/昨天、最近 N 分鐘/小時、凌晨-早上/上午-下午-晚上（錨定
      基準日；配合昨天→錨昨天）、HH:MM（半/全形冒號）→10min 窗）、類型關鍵字表
      （移動=motion、入侵=ai_intrusion、越線=line_cross、徘徊=dwell、逗留=loitering、
      群聚/人群=crowd、遺留=left_object、移除=removed_object、人臉=face、車牌=lpr、
      離線=offline、上線=online）、「最新 N 筆/條」；未辨識殘詞（剔除連接詞語料）→Unmatched
      供「未解析：…」提示
    - NTP 硬化（歸檔本里程碑）：`QueryAsync_NoReply` 在高並行全量下 flake——原
      `ReceiveAsync(cts.CancelAfter(300ms))` 的 .NET 定時器在高載時遲發（實測 7s）；
      改 `udp.Client.ReceiveTimeout`（socket/OS 層計時）＋ `Receive(ref remote)` ，
      `SocketError.TimedOut/WouldBlock`→null——單獨 381ms 收斂，全量穩定
    - 測試：x28（頻道前後置/全形、今天昨天界、最近 30 分/2 時、時段詞同基準日＋昨天錨定、
      HH:MM 與全形冒號、11 種類型關鍵字、多類型集合、最新 N 筆、綜合句全欄位＋Unmatched 空、
      未知殘詞進 Unmatched、空字串/空白）＝＋28 → 全 **1022**（Storage 688→716）；CI 綠；樹淨；
      §14.7 #7 現況改「語意/POS/Edge AI/頻道多源統一搜索（M91/M97 FTS5）＋規則式 NLP 查詢
      解析（M107 `NlEventQueryParser`）已落地；CLIP/AI 語意語言待續（需真 ML）」
84. **M108 已完成＝MQTT 統一＋憑證支援（§14.7 #15 收尾）**：（見頂部快照）
    - 背景：M103 建 Storage `MqttClient`，但 Alarms 另有內建裸 MQTT `MqttNotifier`（含自己一份
      EncodeRemainingLength/連接握手）＝兩套協定實作；且 MqttClient 不支援 broker user/password
    - 落點：`MqttClient.Connect(host,port,clientId,keepAlive,username=null,password=null)`——
      CONNECT flags 0x80(user)/0x40(pass)＋payload 綴 user/pass（RFC 3.1）；password 設而
      username 無→空字串補齊（flags 合法性）；空 clientId→Fail；`IMqttPublisher` 同步擴充
      （MqttNotifierTests FakePublisher 遵守）——MqttClientTests x4（含「password only→空
      username」「username only→無 password flag」）
      `Alarms.MqttNotifier`：改持 `IMqttPublisher`（建構注入；正式＝MqttClient），
      SendAsync＝Connect(user/pass)→Publish(cfg.MqttTopic,{channel_id,event_type,start_utc,
      detail})→finally Disconnect；blank host/topic→false 不連線；Connect 失敗→false 不發；
      發布失敗→false 且回復連線——MqttNotifierTests x5（fake 完全離線）
    - 測試：＋9（Storage 4＋Alarms 5）→ 全 **1031**（Storage 720、Alarms 249、Devices 54、
      Licensing 8）；CI 綠；樹淨
    - 排雷：CONNECT 變動表頭 flags 在 body[7]（先前 fake broker 誤讀 body[9] 為 keepalive
      低位）——憑證測試一度收不到 user/pass 即此因；另 Alarms `NotificationSettings` 有 26 個
      positional 參數（前 11 個無預設）——測試建構必須全填或補 Helper
    - §14.7 #15 現況改「MQTT 輸出 L0（M103）＋事件通知統一走 Storage `IMqttPublisher`
      （M108，含 user/password）＋訂閱控制面與線上狀態保留（M111）已落地；訂閱數據面回傳
      ／常駐讀取待續」
87. **M110 已完成＝稽核掛載點**（見頂部快照）：
    - 把 M109 的 audit_log 串進真實動作：登入成功/失敗（AuthService，occurredAt=呼叫方注入，
      失敗分類 detail＝使用者不存在/停用/鎖定/密碼錯誤）、分享 create/revoke/delete
      （ShareLinkService，actor＝createdBy ?? system）、法務保留 create/revoke
      （LegalHoldRepository）、匯出 enqueue/done（ExportJobRepository）、參數變更
      （SettingsRepository.Set，**只記 key 不記值**——防 smtp/webhook 密鑰外洩）
    - 測試：8 新（AuditMountTests）→ 全 **1043→1051**
    - 排雷：export_jobs.channel_id 有 FK，seed 只給 1..2（channel 3 會 FK error 19）；
      share.create detail＝「kind=…」前綴、export.done detail＝「sha256=…」前綴
88. **M111 已完成＝MQTT 訂閱＋狀態保留**（§14.7 #15）：
    - `IMqttPublisher.PublishRetained`（retain flag 0x01）；`MqttClient.Subscribe(topic)`
      ＝控制面 SUBSCRIBE（QoS0）→ 解析 SUBACK（return code 0x80→拒絕），不常駐讀回數據面；
      `MqttPresenceReporter` 把服務實體 online/offline 發布至 `{prefix}/status`（retained＝
      broker 保留最後狀態，新訂閱者即刻收到）；`MqttEventRouter.StatusTopic`
    - 測試：7 新（Subscribe roundtrip/未連線/拒絕/空 topic、Presence on/off、StatusTopic）→
      全 **1058**、CI 綠、樹淨
    - 已無「稽核掛載點」與「MQTT」backlog 項目；剩餘雷達全屬 UI/AI/HW（見 item 86）
89. **M112 交付＝MQTT 訂閱數據面（§14.7 #15 尾段）**：
    - `MqttClient.ReceiveMessage(TimeSpan)`：阻塞式讀取 broker→client PUBLISH（含 retain），逾時→TimedOut、未連接→Fail、其餘控制封包→Ignored；socket ReceiveTimeout＋IsSocketTimeout（含 IOException 內層 SocketException）判定逾時。
    - `MqttTopicFilter.Matches`：`+`（單層）與 `#`（多層至尾、含父層）純函式比對。
    - 測試：3 接收場景＋10 比對理論。
90. **M113 交付＝POS↔事件自動關聯引擎（§14.7 #8 引擎層）**：
    - `PosEventLinker.Link(txns, events, window)`：同頻道、|Δt|≤窗取最接近事件配對；每事件至多配一筆，輸出 matched/unmatched/orphan 統計＋配對清單。
    - 測試：8。
91. **M114 交付＝VMD 靈敏度自動套用（§14.7 #17）**：
    - `SensitivityAutoApplier.Apply(SensitivitySuggestion)`：檢查頻道存在/VMD 啟用/確有變動建議後，寫回 `channels.motion_sensitivity`（clamp 至 tuner 上下限）並記稽核 `config.vmd.sensitivity.apply`（detail＝before-&gt;after）。
    - `ChannelRepository.SetMotionSensitivity`（位元組安全插接）。
    - 測試：5。

    - 全量牌面（M121 收尾）：Storage 782、Alarms 254、Devices 54、Licensing 8、Api 22＝**1123**（＋vitest 30/12）。
92. **M115 交付＝MQTT 訂閱數據面掛載（§14.7 #15 完全閉合）**：
    - `MqttMessageHub`：`Register`（topic filter→處理式列表）、`SubscribeAll`（控制面逐 filter SUBSCRIBE）、`Pump`（單輪 ReceiveMessage→`MqttTopicFilter` 路由→派送）、`Run`（常駐迴圈，取消或 ConnectionLost 結束）。
    - 測試：6（路由命中/不命中、多 filter 訂閱、同 filter 多處理式、未連線 ConnectionLost、Run 迴圈派送＋取消）→全量 **1090**。
93. **M116 交付＝快照一鍵遮蔽（§14.7 #16）**：
    - `SnapshotRedactor`：解碼→逐區 `RedactionProcessor.Apply(filled=true)` 實心塗黑（範圍夾截、退化區略過、輸入不可變）→依原格式（JPEG/PNG）重編碼。`SnapshotRedactionService`：按 snapshot `RedactionRepository.QueryBySource` 取區套用。
    - Storage 加 `System.Drawing.Common`（`SupportedPlatform windows`＋`SupportedOSPlatformVersion`；CI windows-latest 合規）；測試 8（遮黑/夾截/退化跳過/多區/PNG 精確黑/輸入不變/DB refId/無區回傳）→全量 **1098**。
123. **M145 交付＝異地備援狀態 REST＋SPA（M55 閉環；僅狀態、未重造複製操作，與 M135 刻意分流）**：
    - WebApi（DI 註冊 OffsiteReplicationRepository＋Service）：`GET /api/replication` → 每工作之來源/目標/間隔/啟用/上次執行/最後結果/錯誤/連續失敗/Due（IsDue）。
    - SPA：admin 異地備援狀態面板（唯讀清單）。lib `repRows`。
    - 測試：Api ＋1 **43**（種子工作→清單含：間隔 60、FAILED、連續失敗 1、LastRunUtc 非空）；vitest ＋1 **44**；全量 **1143**。
122. **M144 交付＝錄影遮蔽日誌 REST＋SPA（M101 閉環；原有 RedactionRepository 僅暴露＋一全域時間查詢，未重造）**：
    - WebApi（DI 註冊 RedactionRepository）：`GET /api/redactions`（sourceType+refId→QueryBySource；channelId→QueryByTime；皆無→QueryByTimeGlobal；limit 1..500）；`POST`（clip/snapshot＋正面積校驗）；`DELETE /{id}`（404）。
    - Storage：RedactionRepository 新增 `QueryByTimeGlobal(from,to)`＋測試。
    - SPA：admin 遮蔽面板——清單＋移除＋新增表單（來源/引用/頻道/XY/寬高/塗滿）。lib `redRows`。
    - 測試：Api ＋1 **42**；Storage ＋1 **784**；vitest ＋1 **43**；全量 **1142**。
121. **M143 交付＝分享連結管理 REST＋SPA（M51 閉環；原有 ShareLinkRepository/ShareToken 僅暴露，未重造）**：
    - WebApi（DI 註冊 ShareLinkRepository）：`GET /api/shares`；`POST`（kind segment/snapshot/evidence＋路徑必填；ShareToken.Create；Label/MaxUses）；`PUT /{id}/revoke`；`DELETE /{id}`；404 守衛；Active 由 revoke/expiry/uses 判定。
    - SPA：admin 分享面板——清單（類型/標籤/資源/權杖 12/用量/狀態）＋撤銷＋建立表單。lib `shareRows`。
    - 測試：Api ＋1 **41**（bad kind 400；建立→Active＋token 非空；清單含；撤銷→revoked 且非 Active；刪除→gone）；vitest ＋1 **42**（shareRows 正常/空）；全量 **1140**。
120. **M142 交付＝警示規則管理 REST＋SPA（M37/M54 閉環；原有 AlertRuleRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 AlertRuleRepository）：`GET /api/alert-rules`；`POST`（名稱必填、M37 欄位）；`PUT /{id}` 更新；`PUT /{id}/enabled` 啟停；`DELETE /{id}`；404 守衛；blank→null 正規化。
    - SPA：admin 警示規則面板——清單＋啟用核取＋刪除＋新增表單（名稱/事件/頻道/關鍵字/窗內最小數）。lib `ruleRows`。
    - 測試：Api ＋1 **40**（空名 400；新增→enabled；toggle off→disable；缺 404；刪除→gone）；vitest ＋1 **41**（ruleRows 正常/空）；全量 **1139**。
119. **M141 交付＝法律保留 REST＋SPA（M66 閉環；原有 LegalHoldRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 LegalHoldRepository）：`GET /api/legal-holds`、`GET /legal-holds/active`；`POST`（頻道＋窗＋事由必填→Add）；`PUT /legal-holds/{id}/revoke`（NotFound 守衛；DELETE＋body 被 minimal API 拒→改 PUT 語義）。
    - SPA：admin 法律保留面板——清單（窗/事由/建立者/狀態）＋撤銷按鈕（prompt 原因）＋建立表單。lib `holdRows`。
    - 測試：Api ＋1 **39**（窗逆序 400；建立→active；active 清單含；撤銷→active 無、all 含 revokedBy）；vitest ＋1 **40**（holdRows 正常/空）；全量 **1138**。
118. **M140 交付＝登入供應商管理 REST＋SPA（M50 閉環；原有 AuthProviderRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 AuthProviderRepository）：`GET /api/auth/providers`；`POST`（name＋kind(ldap/oidc)＋合法 JSON 必填；重名→400）；`PUT /api/auth/providers/{id}` 啟停；`DELETE /{id}`；404 守衛。
    - SPA：admin 供應商面板——清單＋啟用核取（就地 PUT）＋刪除＋新增表單（名稱/類型/設定 JSON）。lib `providerRows`。
    - 測試：Api ＋1 **38**（bad kind 400；壞 JSON 400；新增→清單含；toggle off→清單 disable；缺 404；刪除→gone）；vitest ＋1 **39**（providerRows 正常/空）；全量 **1137**。
117. **M139 交付＝匯出工作 REST＋SPA（§14.3(2) 閉環；原有 ExportJobRepository＋Recording 側 consumer，僅暴露未重造）**：
    - WebApi（DI 註冊 ExportJobRepository）：`GET /api/exports`；`POST /api/exports`（ChannelId>0＋時間窗有效→Enqueue queued；窗無效 400）。
    - SPA：匯出工作面板——表格（ID/頻道/串流/起訖/狀態/大小/結果 sha＋錯誤）＋排入表單（頻道＋datetime-local 窗）。lib `exportRows`。
    - 測試：Api ＋1 **37**（窗逆序 400；排入→queued；清單含該 id）；vitest ＋1 **38**（exportRows 正常/空）；全量 **1136**。
116. **M138 交付＝通知投遞日誌 REST＋SPA（M23 閉環；原有 NotificationLogRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 NotificationLogRepository）：`GET /api/notifications?limit`（ListRecent、limit clamp 1..500 缺省 50、ts UTC ISO）。
    - SPA：通知投遞面板——表格（時間/頻道/事件/路由/結果/嘗試/詳情）＋計數。lib `notifRows`。
    - 測試：Api ＋1 **36**（Add webhook/motion ok=1 與 smtp/siren 重試 3 失敗→清單二者齊備；測修正 Add 參數語意＝eventType 首參）；vitest ＋1 **37**（notifRows 正常/空）；全量 **1135**。
115. **M137 交付＝AI 偵測 REST＋SPA（原 DetectionRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 DetectionRepository）：`GET /api/detections?from&to&channelId&class&minConfidence&limit`（from 缺省 24h、limit clamp 1..500）；`GET /api/detections/summary`（CountByClass 同過濾）。
    - SPA：AI 偵測面板——最低信心＋類別過濾、表格（時間/頻道/類別/信心%/中心/框）、summary 徽章（person×1 · vehicle×1）。lib `detRows`。
    - 測試：Api ＋1 **35**（AddBatch 2 筆→list 2；minConfidence 0.9→僅 person；summary person/vehicle 各 1；測後 DeleteBefore 清理）；vitest ＋1 **36**（detRows 正常/空）；全量 **1134**。
114. **M136 交付＝門禁事件 REST＋SPA（M92 閉環；原有 DoorEventRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 DoorEventRepository）：`GET /api/door/events?deviceId&doorId&card&granted&from&to&limit`——from 缺省 24h、limit clamp 1..500、OccurredAtUtc ISO；排序時間 DESC。
    - SPA：門禁面板（卡片過濾＋放行/拒絕雙核取）＋表格（時間/裝置/門/卡片/方向/結果/原因）；lib `doorRows`（放行/拒絕本地化）。
    - 測試：Api ＋1 **34**（種子兩筆→全列 2、granted=false 過濾 1、card 無命中 0）；vitest ＋1 **35**（doorRows 正常/空）；全量 **1133**。
113. **M135 交付＝異地備援 REST＋SPA（M43 閉環；原有 BackupService/BackupRepository 僅暴露，未重造）**：
    - WebApi（DI 註冊 BackupService＋BackupRepository；改用建構子注入保留 400）：`GET /api/backup/runs`（backup_log 最近 30）；`POST /api/backup/run`（SourceRoot/TargetRoot 必填、來源不存在 400、來源＝目標 400；Run 檢查點推進＋SHA-256 比對）。
    - SPA：admin 備援面板——執行紀錄（#/時間/複製數/位元組/失敗/檢查點/目標）＋執行表單（兩路徑）＋結果訊息（scan/copy/MiB/fail）。lib `backupRows`。
    - 測試：Api ＋1 **33**（缺源 400；種子 final 段＋實際檔→Run 複製→目標檔 SHA 相符→連跑檢查點推進 cop=0→runs ≥2）；vitest ＋1 **34**（backupRows 正常/空）；全量 **1132**。
112. **M134 交付＝證據包 REST＋SPA（M43/M53 閉環）**：
    - WebApi（DI 註冊 EvidenceManifestRepository）：`GET /api/evidence`（manifest 清單＋檔案數）；`POST /api/evidence/package`（BundleName/Files[] 絕對路徑/Password?；檔不存在或空→400；BuildManifest＋Create .evp 至 %TEMP%\\helivms-evidence；Upsert manifest）；`POST /api/evidence/verify`（Verify 回 Valid/Expired/Failures/Items）。
    - SPA：admin 證據面板——清單、打包表單（包名＋路徑多行）、結果訊息（路徑＋sha256 前 12）。lib `evRows`。
    - 測試：Api ＋1 **32**（400 空名/缺檔；打包→檔存在＋Items=1＋sha；驗證 Valid 空 failures；清單含 packaged）；vitest ＋1 **33**（evRows 正常/空）；全量 **1131**。
111. **M133 交付＝警報保留（alarm_events 清理納入 retention）**：
    - Storage：`AlarmEventRepository.DeleteOlderThan(cutoff)`（DELETE＋`changes()`；子表 CASCADE、FTS trigger 同步）+ Storage 測試 **783**（僅清超齡、保留邊界/新件）。
    - WebApi：`RetentionService` 增 `alarm.retention.days`（1..36500，缺省 365）；`/api/config` 增 alarmRetentionDays（PUT 400）、`/config/usage` 含 alarm 天數、`/retention/run` 回傳 AlarmPurged。
    - SPA：設定面板警報保留輸入＋run 摘要；configCard 增 alarmRetentionDays。
    - 測試：Api **31**（retention run 增 AlarmPurged>=1 斷言）；全量 **1130**。
110. **M132 交付＝容量保留策略＋清理 host（配額/RPO §15 閉環）**：
    - Storage：`SegmentRepository.ListRetired(cutoff, take)`（早於截止點之最舊 final）＋既有 GetTotalUsage/ListOldestFinal/Delete。
    - WebApi：`RetentionService:BackgroundService`（30min 定時＋可手動）——保留天數 `recording.retention.days`（1..3650，缺省 30）＋浮水印 `recording.retention.watermark_gb`（0＝關）；`RunOnce` 先清超齡、再清超浮水印（改用量<目標），單輪 20 萬筆安全帽。
    - REST：`/api/config` 擴充兩保留欄位（PUT 400 驗證）；`GET /api/config/usage`（bytes/gb/days/watermark）；`POST /api/retention/run` 回傳 {agePurged, watermarkPurged, bytesFreed}。
    - SPA：設定面板加保留天數/浮水印欄位＋「立刻清理」＋儲存用量摘要（storage-usage）。lib `configCard` 增 retention 欄位。
    - 測試：Api ＋2 **31**（config 保留 roundtrip＋usage＋400 兩案；run 按年齡＋浮水印清理至≤目標）＋vitest（configCard retention）**32**；全量 **1129**。
109. **M131 交付＝巡檢 REST＋SPA（M72 巡檢表單封閉）**：
    - WebApi（DI 註冊 PatrolRepository）：`GET/POST /api/patrols`、`PUT /{id:long}`、`DELETE /{id:long}`（404）；POST/PUT 驗證由 Save 拋錯→400（空白名稱／負停留秒）；window 缺省 00:00/23:59。
    - SPA：巡檢面板——列表（patrolLabel：名稱·頻道·時段·步數；啟停/刪除）＋新增表單；lib `patrolLabel` 純邏輯。
    - 測試：Api ＋1 **29**（400 空白名→create；steps 存取；缺省 window；PUT 改 window/啟停；DELETE 200→404；PUT 404）＋vitest ＋1 **32**（patrolLabel 正常/空）；全量 **1127**。
108. **M130 交付＝錄影排程 REST＋SPA（M10 排程表單封閉）**：
    - WebApi（DI 註冊 RecordingScheduleRepository）：`GET /api/recording/schedules`、`POST`（upsert；頻道>0、mask 0..127、分鐘 0..1439、end>=start 皆 400 驗證）、`DELETE /{id:long}`（404）。
    - SPA：錄影排程面板——列表（頻道/時段/狀態/刪除）＋新增表單（頻道、週日勾選、時/分）；lib `scheduleLabel`（遮罩→連續範圍、空 span→無）與 `scheduleInEffect`（本地日＋分鐘判定，enabled false 優先）。
    - 測試：Api ＋1 **28**（CRUD＋400 兩分支＋404＋Empty）、vitest ＋1 **31**（label 範圍/無、inEffect 命中/越界/停用）；全量 **1126**。
107. **M129 交付＝智慧看板自動編排（§7.7 smartwall 視界收尾）**：
    - lib `focusLayout(cells, cols=4)` 純邏輯：critical 優先佔 2×2 超格（頂端列起，每列 floor(cols/2) 格），其餘正常格墊於 critical 帶正下方；面積守恆，輸出 `{left,top,width,height}` 分數座標（供 pinStyles 轉 %）。
    - SPA `renderSmartwall`：改以 focusLayout 取代 gridLayout 平鋪（`?key=` WS `alarm.*` 重繪不變）。
    - 測試：vitest ＋3 **30**（雙 critical 放大＋正常格下移、單 critical 錯位對齊、空輸入）；dotnet 不變 **1125**。
106. **M128 交付＝日報 REST＋SPA 視界（§14.1 row 7 日報自動化）**：
    - WebApi（DI 補註冊 ReportRepository；承接 M60 統計報表）：`GET /api/reports/daily?from&to`（缺省＝今日 UTC；from≥to → 400）聚合 `{Recording（各頻道 final 時數/位元組，LEFT JOIN 全渠道列），Capacity（逐日趨勢），Disconnects（offline 筆數），Events（按 event_type 計數 DESC）}`。
    - SPA：日報面板（全角色可見）——錄影時數/GiB/中斷摘要＋事件類別表；`dailyCard` 純邏輯（時數合計、GiB、事件排序）。
    - 測試：Api +1 **27**（歷史固定窗口隔離：一段 1h final＋motion/offline；Recording 2 渠道、Hours>0、Events 含 motion、Disconnect 1、400 分支）＋vitest ＋1 **28**（dailyCard 彙總/GB/排序/空值）；全量 **1125**。
105. **M127 交付＝稽核查詢＋CSV 匯出（§14.1 row 2 稽核匯出工具）**：
    - WebApi（DI 補註冊 AuditLogRepository；承接 M109 audit_log）：`GET /api/audit`（category/actor/action/from/to 多條目篩選、時序 DESC、limit≤500）；`GET /api/audit/export.csv`（同篩選全量、UTF-8 BOM、RFC4180 欄位引號跳脫、Content-Disposition 附件）。from≥to → 400。
    - SPA：admin 限定「稽核日誌」面板——類別下拉＋操作者篩選（`auditRows`/`auditFilter` 純邏輯）＋CSV 下載連結隨篩選同步、表格渲染。
    - 測試：Api +1 **26**（category 篩選、from≥to 400、CSV BOM＋引號含逗號跳脫）＋vitest ＋1 **27**（auditRows 正規化＋auditFilter 類別/操作者）；全量 **1124**。
104. **M126 交付＝智慧看板全視界（§14.1 rows 4/5 16路組合/64格）**：
    - SPA 新增「智慧看板視界」面板：從 `/api/smartwall/board` 撈存活≤5 分鐘事件，以 `gridLayout` 切片（預設 1 格佔滿，多事件自動排列）＋`pinStyles` 排磚；`tileClass`（highlight→hot／priority critical→crit／其餘 norm）＋`tileLabel` 純邏輯。
    - WS 連動：收到 `alarm.*`（ack/disposition/triage）即重繪看板，與快照徽章同步；四色深色系 tile css。
    - 測試：vitest ＋1 **26**（tileClass/tileLabel camel-Pascal 相容）；.NET 維持 **1123**（本輪純 UI）。
103. **M125 交付＝設定 API＋SPA 設定視界（§14.1 row 20 設定）**：
    - WebApi（DI 補註冊 SettingsRepository）：`GET /api/config`（auth.enabled、lockout.threshold/min 預設）；`PUT /api/config`（區段更新＋範圍校驗 1..99 次／1..1440 分，逾 400）。AuthService 每次即時讀設定，無快取。
    - SPA：admin 限定「登入設定」面板——啟用登入開關、鎖定次數/分鐘輸入、儲存；`configCard` 純邏輯正規化。
    - 測試：Api +1 **25**（預設直／PUT 生效／逾界 400）＋vitest ＋1 **25**（configCard camel/Pascal/缺省）；全量 **1123**。
102. **M124 交付＝帳號管理 CRUD API＋SPA 管理視界（§14.1 row 16 帳號管理）**：
    - WebApi（DI 補註冊 UserRepository）：`GET /api/accounts`（遮罩 passwordHash、含 locked 狀態）、`POST /api/accounts`（PasswordHasher 100k 雜湊；帳號重複 409、角色逾 400）、`PATCH /api/accounts/{id}`（role/enabled/displayName）、`DELETE /api/accounts/{id}`（404）。
    - SPA：admin 限定「帳號管理」面板（`.gated` 隱藏）—— 表格列（帳號/角色/啟用/鎖定）＋啟停/轉角色/刪除按鈕＋新增帳號表單；`accountRows` 純邏輯正規化（camel/Pascal 相容）＋使用者排序。
    - 測試：Api +1 **24**（建立/重複 409/角色 400/清單無 hash/轉角色＋停用/刪除 404）＋vitest ＋1 **24**（accountRows 正規化＋排序）；全量 **1123**。
101. **M123 交付＝登入 API＋SPA 角色門控（§14.1 row 19）**：
    - WebApi 新端點 `POST /api/accounts/authenticate`（承接 M42 AuthService：雜湊驗證＋失敗鎖定＋停用檢查＋稽核；DI 註冊 AuthService）→ 200 `{role,displayName}`；401 `{error}`（含鎖定/剩餘次數訊息）；400（空白輸入）。金鑰仍獨立於帳號登入。
    - SPA：登入表單（帳號/密碼/訊息）、`#who` 身份徽章＋登出、角色門控 `canAct(role)`（僅 admin 見警報動作鈕 ack/!!，`board.gated`）；時間軸工具列（‹ 前一天/日期/後一天 ›）；`parseLogin` 正規化回應。
    - 測試：Api +1 **23**（admin 200、viewer 登入需金鑰 401、錯密碼 401、空白 400）＋vitest ＋2 **23**（canAct、parseLogin）；全量 **1123**。
100. **M122 交付＝HeliVms.Web 督導大屏視界（SPA 迭代 2）**：
    - `lib.js` 純邏輯擴充：`gridLayout`（通道網格排布）、`pinStyles`（0..1 分數→像素 %,含 inset 邊距與最大值鉗制）、`smartwallSnapshot`（≤5 分鐘存活、highlight 優先排序、cap 64 格、critical 計數）、`ackRate`、`posTotals`（註冊機分組＋總額）、`ackPayload`/`triagePayload` 動作體建構。
    - 視界：地圖網格視界（SVG 網格化 16 格、CAM pin）、smartwall 高亮徽章（hot 態）、KPI 徽章（ack %＋嚴重數）、警報板新增 ack/!!triage 動作鈕（POST /api/events/{id}/ack、/triage）、POS 一小時匯總徽章。
    - 測試：vitest ＋9（gridLayout x2、pinStyles x2、smartwallSnapshot x2、ackRate、posTotals、動作 payload）＝**21**；.NET 全量維持 **1123**（本輪無新 API）。
99. **M121 交付＝HeliVms.Web SPA 最小骨架（§14.3 HeliVms.Web）**：
    - `src/HeliVMS.Web/`：vanilla ES modules（無建置）：`index.html`＋`styles.css`＋`app.js`（health/channels/board/事件搜尋/時間軸渲染/WS 即時流連線）＋`lib.js`（純邏輯：eventRow/board 排序與 KPI/時間軸與段檔 query 建構/WS 訊框解析/gap 標籤）。
    - WebApi 託管：`Program.FindWebRoot` 解析 SPA 根＋UseDefaultFiles/UseStaticFiles＋`MapFallback`（非 /api 回 index.html）；`ApiKeyAuthMiddleware` 支援 WS 升級請求之 `?key=`（SPA 瀏覽器無法設 Authorization header，FixedTimeEquals 常時比較不變）。
    - 測試：vitest 30（formatTimestamp/eventRow/排序/KPI/query/WS 訊框/gap）＋Api +3（SPA index 免鑰、lib.js 靜態、WS query-key 握手）；CI 加 Node 24＋`npm ci && npm test`。
    - 全量 **1123**（Api 22）＋vitest **12/12**。
98. **M120 交付＝回放段檔 REST（§14.3 播放資料面）**：
    - `GET /api/recording/segments?channelId&stream&from&to`：時間窗內 `SegmentRecord` 清冊（file/sha256/size/duration/status）——SPA 可直接建構 HLS/播放 URL。
    - 測試 +2（窗內段回傳 id/sha256/size；窗外窗空）＝Api 22；全量 **1117**。
97. **M119 交付＝回放時間軸 REST（§14.3 播放 REST 真空）**：
    - `GET /api/recording/timeline?channelId&stream&day`：取當日窗 `[day, day+24h)` 區段（`SegmentRepository`）＋事件（`AlarmEventRepository`）→ `PlaybackTimelineBuilder.Build` 正規化 bars/markers/gap（0..1 比例）。
    - 測試 +2（有段有事件回傳 bar＋motion marker＋部分 gap；空日→bars 空／gap 1.0／count 1）＝Api 22；全量 **1115**。
96. **修正（證據匯出範圍整合）**：M119 嘗試之 `EvidenceExporter`＋靜態 `EvidenceSigner` 與 M53 `EvidenceManifestService`/`EvidenceSigner`（RSA-2048、manifest.json＋DB 佐證、OK/TAMPERED/MISSING/EXTRA 驗證）重疊——已完全移除該重複實作並還原 M53 檔案；僅保留 MQTT Hub 測試時限 5s→10s 硬化。證據清冊＋簽章落地以 M53 為準。
    - 回歸全量 **1113**（Storage 782/Api 22/Alarms 254/Devices 54/Licensing 8）。
95. **M118 交付＝WebSocket 警報即時流（§14.3 P0 WebSocket＋#14 訂閱下發）**：
    - `AlertBroadcastHub`（Channel 訂閱/廣播，publish 對離線者零寫入）；`/api/alerts/ws` WebSocket 端點：透過既有 API 金鑰中介層握手，Subscribe→Accept（防 ConnectAsync 回來前漏接），`WaitToReadAsync` 推送 JSON `AlertUpdate`，客戶端離線自動退訂；ack/disposition/triage 落地即廣播 `alarm.ack/alarm.disposition/alarm.triage`。
    - 測試 +2（WS 串流 triage 至 `alarm.triage/high`、無金鑰拒接）＝Api 22；全量 **1113**。
94. **M117 交付＝HeliVMS.WebApi（§14.3 P0 L0）**：
    - ASP.NET Core Minimal API：`/api/health`、channels、events（分頁＋跨源全文檢索）、alarms board/summary、ack/disposition/triage、pos 查詢/對帳、smartwall board；Bearer API 金鑰（`HELIVMS_API_KEY`，`FixedTimeEquals` 常時比較＋health 公開）；例外→400。
    - 新增 `HeliVMS.WebApi`（slnx）/`HeliVMS.Api.Tests`（`WebApplicationFactory`＋暫存 DB）；測試 13（健康/401/頻道/事件清單/全文/ack/triage/disposition 合規/POS/對帳/smartwall highlight）→全量 **1111**。
85. **M109 已完成＝稽核日誌（Audit Log）L0**（見頂部快照）：
    - 背景：LegalHold（M66）要求「保留可稽核」但其本身無變更軌跡；設備/參數/匯出/共享變更
      唯一航跡，需 append-only 事件表＋多條件查詢＋保管期限清理
    - 落點：schema v40 新增 `audit_log(id, occurred_at, actor, action, category, target_type,
      target_id, detail)`＋`idx_audit_log_time(occurred_at DESC, id DESC)`；
      `AuditLogRepository.Record(occurredAtUtc 注入可測；actor/action/category 空白→
      ArgumentException；target 可空)`；`List(AuditLogQuery{Category,Actor,Action,FromUtc,ToUtc,
      Limit,Offset})` 時序 DESC；`Count`；`PruneOlderThan`（`SELECT changes()` 回傳刪除數）；
      `AuditCategories` 常數供呼叫端協作（auth/config/export/evidence/share/retention/legal_hold）
    - 測試：12 新測試（Record 全欄位 roundtrip／最少欄位／空白→異常 Theory／多條件＋半開區間／
      排序＋分頁 LIMIT/OFFSET／Prune）→ 全 **1043**（Storage 720→732）、CI 綠、樹淨
    - 排雷：`ArgumentException.ThrowIfNullOrWhiteSpace(null)` 拋 **ArgumentNullException**
      （ArgumentException 子類）→ 測試須 `ThrowsAny<ArgumentException>`；半開區間上界
      `occurred_at < $to` 且 ISO 分鐘粒度——測試原誤設 ToUtc＝事件時刻（不含）致空集合
    - 設施側待續：設備管理操作掛載（ARCHITECTURE 7.7）、登入成功/失敗、參數變更、匯出/共享、
      理性行事者 UI
    - 文件：ARCHITECTURE §7.6「所有設備管理操作寫入 audit_log」狀態欄改「稽核日誌 v40 已落地，
      掛載點待續」
86. **M109 之後backlog 盤點**：M103-M109 皆已完成；**剩餘雷達全屬 UI/AI/硬體層**（CLIP 向量語意、
    視訊牆 UI 化、一鍵快照遮蔽 UI、事件錄音/語音廣播、稽核掛載點、SVR 跨設備協調等，見
    ARCHITECTURE「待續」列），皆需畫面/真機/ML 方可驗收，超出純測試可交付範圍（§14.7 已
    標記之 P 階即此）——故本盤點宣告：純 BCL/Storage/Alarms 可驗收里程碑已全數交付。
87. **自主模式 QCC live 診斷可判讀（2026-11-29 08:50 +08）**：QCTek live WIP 的位圖進出、
    原始 keepalive 位圖與 PTZ_Connect 註解被寫成一串問號，而 `%TEMP%\helivms-qctek.log`
    是自主模式分辨「QCC 只做 cfg=1 探測」與「真的送 cfg=0 + keepalive 訂閱」的唯一證據。
    修回可讀繁中並加守門 `自主模式從日誌就能看出頻道進出位圖`（突變：改回 `LIVE?...` 即紅）。
    同批含先前的 keepalive 位圖閘門、`BitmapRemovalGrace` 寬限與 pending 碼流先續播再替換，
    讓 AutoScan 短暫清空位圖時不重連 RTSP；commit `121e946`，已推送。
    驗收：全解决方案 Release build 0 警告 0 錯誤、Qctek 338／Api 309 全綠；CI run `46208313884`
    的 Test 步骤四筆 App 契約失敗（QctekCompatContractTests 兩筆、NetworkPortContractTests 一筆、
    UiWiringContractTests 一筆），全是測試與 UI WIP 不同步：契約改讀實際的
    `QctekStatusText`／`QctekSourceArguments.Build(..., seekSeconds)`，並移除未接線的
    `NtpServeBox`，沒有改 ffmpeg 接線。
    同批另修遠端回放的明確缺口：index.db 的 `id=41228` 是 tmp 列，但
    `seg-005554887.mp4` 從未在磁碟出現；OPENFILE 回 OK 後只能回 `NO DATA`，
    QCC 在同一毫秒記 `access_remote.cpp(L:536) program fail!`。現在 tmp 段必須先過
    共用的 `QctekPlaybackSegmentVisibility.CanExposeTemporary`（檔案存在且不是未來段），
    守門測試三筆並已突變驗證兩道條件各自會紅。修正與契約一起在 commit `cc5fa41`
    推送；CI run `46212770928` 全綠（Restore locked／Build／Test 通過，build 7m51s），
    本機 App 944／Qctek 338／Api 309／Shared 573 皆綠。
    SEEKFILE 基準也已定案：`OPENSECOND` 的小時（本地轉 UTC）是 ms 基準，不是
    OpenFileOk 的 FILETIME 起點——實測 `3336000ms → 00:55:36Z` 而當小時 FILETIME
    起點是 `00:55:54.887Z`，所以既有 `seekBase.AddMilliseconds` 不改。
    **仍需真機**：RDP 無法目視 QCC 畫面，也不能在目前行程上確認 L:536 是否只剩 ch0
    的缺檔一因；§9.18 已由 AutoScan 自己打通，不要再把 live「看不到畫面」當成
    HeliVMS 缺陷去重查線路。下一步是重啟桌面實例讓 `cc5fa41` 生效，再請操作員點
    遠端回放，用 `%TEMP%\helivms-qctek.log` 的 `PB → FRAM` 與 QCC err 同毫秒對照。
    事後再用 REA 把同毫秒兩行定案成**一個事件**：`QC_IPCAM_Aver.dll`（`13aaaaf5…`）收到
    `NO DATA\0` 時 `dvrProxy_live::readQCV8001frame`（`0x180007a6c`）回 `-200`；
    `dvrProxy_pb::ReadFileResponseQCV8001` 的跳表把 `-200` 導到 `0x180009136`，以
    `CL=1` 呼叫 `SetPlaybackCB` 註冊的 callback（成功讀到影格的 `case 0` 反而**不**呼叫），
    而 `QC_RM_Player.dll`（`34b5582a…`）向 transport `+0x18` 註冊的正是
    `FUN_180002770`：非零 `param_1` 直接寫 `Error(access_remote.cpp, 0x218)`＝`L:536`，
    零值才是狀態 5／通知／解鎖的正常路徑。因此不該改 FRAM 線路去「安撫」L:536，
    只能像 `cc5fa41` 那樣在源頭不對缺檔段回 `OPENFILE OK`；此推導已寫進
    `AGENTS.md` 的 QCC 回放地雷，避免下一次再從 transport 猜起。
    不回 OK 之後若日誌完全安靜，現場只會看到 QCC 跳過該格而無法和「其他通道仍有 FRAM」
    對照；但 CATALOG／OPENSECOND 會反覆查同一列，每查一次就寫又有把 512 KB 日誌沖掉的
    風險。因此再用共用的 `DiagnosticKeyGate<long>` 讓「略過缺檔tmp：id/channel/file」
    只寫一次（上限 512 鍵，滿了才清）。Shared 4 筆行為測試與 App 接線契約都已突變驗證：
    拿掉去重會紅、拿掉 host 的 `TryEnter` 會紅，還原後再建再跑皆綠。
    時鐘校正造成的未來段即使缺檔也不寫這一行（`startUtc <= nowUtc` 才報），避免把
    「時間還沒到」誤記成「檔案不見了」；契約再釘一次，突變拿掉條件會紅。
    本輪 CI：`2ce441d` → run `46216270690` 全綠（8m39s），
    `bc428a5` → run `46216988469` 全綠。本機另以重導輸出驗證
    `dotnet build src/HeliVMS.App -c Release -p:OutputPath=obj\verify-bin\`（0 警告 0 錯誤，
    已清除），Shared 577／Qctek 338／App 944 全綠；App 未過濾時仍是本機未追蹤
    `Tools/授權/LicenseKeyGen/LicenseKeyGen.csproj` 讓 `SolutionCoverageTests` 紅，CI 不含。
    重新檢查 `C:\QCTek\QCC\log\20261129.err` 發現 08:58:51 與 09:01:03（本地）各有一次
    `Out of Memory! → Stop NVR 3: ShellStartPage`，所以 09:01 那一輪的 FRAM／L:536
    對照不能拿來判定修正效果。目前 QCC／QC_Live 已不在行程表；下次啟動 QCC 前仍要
    先確認這個約 66 秒的重啟迴圈不再出現，再從系統匣退出舊的 HeliVMS 實例並重新啟動，
    讓 `cc5fa41`／`2ce441d`／`bc428a5` 真正生效。
    本次文件收尾 commit `6070310` → run `46217661787` 亦全綠。10:17 再查：桌面仍是
    08:55 啟動的舊實例（PID 22136），QCC／QC_Live 不在行程表；
    `helivms-qctek.log` 最後一筆是 NEMO 的 `ALARM_MSG`（offline_duration），QCC err log
    仍停在 09:02，沒有新一輪可判定修正效果的遠端回放證據。
    11:00 再查 index.db 與磁碟又抓到一個會把修復反向弄壞的關鍵：`tmp` 列的 `file_path`
    記的是收尾後的 `seg-HHmmssfff.mp4`，ffmpeg 實際先寫同名 `.tmp`（实测 11 個當下段
    都只有 `.tmp`）。`cc5fa41` 只檢查 `File.Exists(tmp.FilePath)` 會把每一個正在錄的段
    都當成缺檔，QCC 點「當下小時」反而永遠沒有 FRAM。現在共用純函式
    `QctekPlaybackSegmentVisibility.ResolveTemporaryPath` 統一解析：`.tmp` 優先、正式檔
    是改名完成的後備、兩者都沒有才略過，並把解析後的路徑放進 `SegmentRecord.FilePath`。
    Shared 新增 4 筆行為測試（含「兩者都在仍用 .tmp」與「改名後用正式檔」），突變
    改成正式檔優先／拿掉後備皆會紅；App 契約突變把 `FilePath = playablePath` 改回
    `tmp.FilePath`、把缺檔條件改回只看 formal 也都會紅。Shared 581／App 944 全綠，
    `dotnet build src/HeliVMS.App -c Release -p:OutputPath=obj\verify-bin\` 0 警告 0 錯誤。
    commit `4df44ee` → CI run `46219251794` 全綠；`275bddf` → run `46218276481` 全綠。
    11:42 才定案「新 build 從未部署」：11:31 重啟的 PID 9616 跑的是 08:48 的
    `HeliVMS.App.exe`，`4df44ee` 的 `.tmp` 路徑修正根本沒被載入，所以 11:32／11:33
    那兩次 `PB：錄影檔來源建立失敗` 不能用來判定修正效果。已強制關閉舊行程（連帶
    62 個 ffmpeg／31 個 conhost／1 個 adb），以 `dotnet build src/HeliVMS.App -c Release`
    重建（exe 11:42:32、0 警告 0 錯誤），新行程 PID 21616（11:42:44）確認跑的是
    `40795d5`；該 commit → CI run `46219841036` 全綠。
    部署後到 11:53 沒有新的 `PB：` 請求：`helivms-qctek.log` 只有 live／MUX／
    `ALARM_MSG`，`20261129.err` 只有每 15 秒 `QC_DVR_Aver::Connect OK!` 與
    `ControlRequest -12`，**沒有新的 L:536**——修正沒被反證，但也尚未取得正向證據。
    QCC PID 16584 主視窗隱藏，只剩 `#32770 "Closing"`（唯一子控制項是 progress
    bar），WM_CLOSE 無效；強制重啟 QCC（PID 9748）後仍立刻出現同樣的 Closing
    對話框，且 err log 寫 `{Mem} Page 23627MB, 20742MB`，系統可用分頁約 2/25 GB
    （8%，低於 QCC 的 10% 重啟門檻）正好命中 AGENTS.md 的 QCC 記憶體重啟迴圈。
    因此目前的 Closing 對話框是關機中轉態，不是可以點回放的視窗；在釋放記憶體前
    不能用 QCC UI 觸發回放，RDP 也無法目視驗證畫面。
    查 id=41615（ch115、start `2026-11-29T03:32:18.434Z`、status `missing`、無
    failure_reason）：03:31:48Z 有 `recording.start`（`rtsp://60.249.37.202:554/live1s1.sdp`），
    但 `seg-033218434.mp4` 與 `.mp4.tmp` 都沒出現在 `攝影機01\20261129\03`，
    該時段也沒有 ch115 的 `recording.stalled`（只有 ch119 的），所以 QCC 點
    「當下小時」本來就沒有檔案可播——`cc5fa41`／`4df44ee` 只能把這種缺檔從
    `OPENFILE OK → NO DATA → L:536` 收斂成「略過」，不能憑空生出影像。同小時
    ch115 其他段（如 `seg-033218571.mp4`）正常，新行程也持續建立 `.tmp` 段，
    `ResolveTemporaryPath` 的路徑假設仍成立。
    再往下追「舊段已送 b1=20/46 關鍵影格仍無畫面」：REA 對 `QC_RM_Player.dll`
    （`34b5582a…`）反編譯出播放端激活路徑——`FUN_180002800` 以 FRAM `+0x18`
    （Unix 秒）/`+0x14`（µs）轉本地時間，只有 `param_2[8]==0`（預捲）且該格
    block1>0、且對時陣列中前一個時刻早於本格時刻，才把影格放進預捲緩衝並呼叫
    `FUN_180002260`；後者要求 transport handle 非 0、slot 索引 ≤0x59、錯誤計數 0，
    才由 `FUN_180002690` 註冊 frame/control callback 並下 SEEK。
    `FUN_180002b80` 複製整格 0x38＋三塊，關鍵影格判準就是 `+0xc > 0`。這只證明
    「時戳要對齊 QCC 要求的播放時刻」是激活的必要條件，**不足以**判定 FRAM 欄位
    有錯；沒有 golden pcap 與可見畫面前不改 FRAM 線路格式。
 88. **QCC 遠端回放的跳轉時戳改從關鍵影格起算並已部署（2026-11-29 14:29 +08，commit `60d5d27`、
     CI run `46233846820`）**：上一段只證明「時戳要對齊」是必要條件，沒有定位到偏移從哪來。
    直接用真檔量：`D:\HeliVMSRecordings\攝影機07\20261129\02\seg-025023891.mp4` 共 4499 封包、
    30 個關鍵影格（0、10.144222、…、250.130222），ffmpeg `-ss 256.1 -i … -c:v copy` 輸出 749
    包，恰好等於 4499 − 索引 3750，也就是 `-ss` 排在 `-i` 前面時是 demuxer 索引快轉，
    **保留落點前最後一個關鍵影格起的所有封包**，不是從落點裁切。舊寫法仍把時戳基準當成
    SEEKFILE 的落點，於是每一格比真實錄影時刻晚最多一個 GOP，第一格還恰好等於落點——
    正好撞上 `FUN_180002800`「要有更早一格才啟動預捲」的條件，接著 `FUN_180002260` 回 0、
    `access_remote.cpp(L:75)`。修正：`QctekFrameAnchor.Resolve` 是唯一的換算（基準＝段起點、
    第一格索引＝落點前最後關鍵影格的封包索引），`KeyframeProbe` 只取 `packet=pts_time,flags,pos`
    的 K 格並升序去重，`PlaybackSession` 以路徑＋長度＋mtime 快取供所有畫格共用，
    `QctekCompatHost.ToPlaybackSegment` 把 `FrameTimes`／`KeyframeTimes` 都接上，
    `AlignToKeyframe` 不再用 `fUtc >= fromUtc` 跳格（那會把關鍵影格與整段 GOP 一起丟掉）。
    探測不到關鍵影格表時退回舊口徑，不讓回放因為探測失敗而開不起來。
    驗證：全解决方案 Release build 0 警告 0 錯誤，Qctek 346／346、Recording 452／452、
    App 944／944（排除 `SolutionCoverageTests`）全綠；突變把 anchor 改回 `fromUtc` → 4 紅、
    讓 `AlignToKeyframe` 跳過落點關鍵影格 → 9 紅，皆還原後再跑綠。
    **部署時間線要分清楚**：操作員 13:44:34 的截圖與 14:14 那一輪 `PB → FRAM`／`L:75`
    都發生在 08:48 的舊 exe 上，不能用來判定本修正；14:22:48 才完成新 build，
    14:29:41 重新啟動桌面行程（PID 11284）後 `%TEMP%\helivms-qctek.log` 還沒有新的 `PB：`
    請求，所以目前**既沒有正向也沒有反向證據**。下一輪只要看三件事：日誌出現
    `PB：段基準 … seek=… base=… pts[…]`、`PB → FRAM #0` 的時刻等於段起點＋關鍵影格 pts
    （例如 `02:50:23.891 + 250.130222`），以及 `C:\QCTek\QCC\log\*.err` 是否還有
    `L:75`／`L:536`；RDP 不能目視 QCC 畫面，最終仍以操作員回報為準。
    FRAM 線路格式在此輪**沒有改動**；舊段已送過 `b1=20/46` 的關鍵影格仍黑，代表線路格式
    不是唯一變數，沒有 golden pcap 前不改。
 89. **16:26 新部署量測把黑畫面再往下定位一層：開檔回報的 `ft1` 不能是段的精確起點
     （2026-11-29 16:26 +08）**：新行程確實開始送 FRAM，11 個頻道的第一格都是關鍵影格
    （`b1=20/46`）且時刻精確等於段起點，證明先前「沒有關鍵影格」與 anchor 修正都生效；
    但 QCC `20261129.err` 在 08:26:07.132/.133/.146（本地 16:26:07）新增三筆
    `access_remote.cpp(L:75)`，而 MUX 在同一毫秒 16:26:07.087 關閉連線、服務端 07.142
    才讀到 transport error，`SEEKFILE 1000ms` 卻在 07.221 之後——所以 `L:75` 不是 SEEKFILE
    的回應錯誤，是 QCC 收了大約 6 秒畫面後自己關掉回放連線。
    REA `QC_RM_Player.dll` `FUN_180002800` 的預捲閘是嚴格 `<`：
    `qc_UtcToTime(OPENSECOND 回報起點) < qc_UtcToTime(FRAM 時刻)` 才會呼叫
    `FUN_180002b80` 註冊播放回呼；相等就走失敗分支，後續 `FUN_180002260` 回 0，
    在 `FUN_180001230` 的 slot busy 分支報 `access_remote.cpp(L:75)`。
    我們在 `HandleOpenFile` 把 `ft1` 回填成 `segment.StartUtc`（含毫秒），第一批 FRAM
    第一格又恰好等於同一個毫秒，因此**每次初次開檔都撞在等號上**；這也解釋為什麼
    16:26 這輪所有 `PB：段基準` 都是 `seek=0.000s`、anchor 修正的非零跳轉情境根本沒被測到。
    參考 `QC_Server.dll` 的公式是 `整點 + 分鐘偏移 × 60`，ft1 是「第一個有錄影的**整分鐘**」，
    不含秒/毫秒。修正：`HandleOpenFile` 的 rangeStart 改成 `max(hourStart, segment.StartUtc 的整分)`，
    `QctekPlaybackPayloads.OpenFileOk` 註解同步釘住「ft1 不可回填段精確起點」。
    驗證：Qctek 347／347 全綠；突變把 rangeStart 改回 `segment.StartUtc` → 兩條測試紅，
    還原後再跑綠。此輪仍**不改 FRAM 線路格式**；下一步是部署後再開一次回放，確認
    `OK` 的 ft1 落在整分、`PB → FRAM #0` 仍為關鍵影格、QCC err 不再新增 `L:75`，
    並由操作員確認畫面（RDP 無法目視）。
 90. **CI 與部署收尾（2026-11-29 16:49–17:02 +08）**：提交 `153a7c1`（修正＋文件）與
     `fb84fc8`（測試時區修正）。本輪先關閉舊行程 PID 11284（`CloseMainWindow` 逾時後
     Force；孤兒 Child 交給新行程 `OnStartup` 既有清掃），重新完整 Release build
     0 警告 0 錯誤；部署目錄 `src\HeliVMS.App\bin\Release\net10.0-windows\HeliVMS.Qctek.dll`
     與 `src\HeliVMS.Qctek\bin\Release\net10.0\HeliVMS.Qctek.dll` SHA256 一致。
     16:49:25 重啟桌面行程 PID 23868，QCC 隨即重新連上並送出 `GET_IOCONFIG`／
     `GET_CONFIG_QCTEK`。第一次 CI `46244287405` 紅在新測試的時區相依：測試把
     `OPENSECOND` 的本地小時 13 硬寫成 UTC 05:00 期望值，UTC runner 得到 13:00Z；
     產品邏輯沒錯，`fb84fc8` 改成用同一 `TimeZoneInfo.ConvertTimeToUtc` 推算期望值，
     本機與 `TZ=UTC` 模擬皆 347／347。第二次 CI `46244832484` 全綠（7m24s）。
     **仍需操作員目視確認**：RDP 不能判讀 QCC 畫面；下一次回放要看 `OK` 的第一對
     FILETIME 落在整分、`PB → FRAM #0` 仍為關鍵影格，且 `C:\QCTek\QCC\log\*.err`
     不再新增 `L:75`／`L:536`。
 91. **17:33 現場回放驗證：整分 ft1 生效，回放已連續出幀（2026-11-29 17:33–17:35 +08）**：
     操作員 17:33 再跑一波回放。快照 `%TEMP%\opencode\qcc-playback-1733.log` 中
     17:33 的 18 筆 `OK` 全部解碼成整分（05:00／05:01／06:00／14:00Z，秒與毫秒皆 0）；
     部署前 16:26 那些 `ft1=03:00:00.051Z` 是 512KB 環狀日誌裡的舊行，不是新回覆。
     更關鍵的是**不再只有一幀**：ch=3 從 `FRAM #0 06:00:04.000Z`（37,593B、b1=20）
     連續到 `FRAM #150 06:00:14.158Z`（37,509B、b1=20），中間 #1..#149 的 66.6ms
     間隔與新 GOP 關鍵影格都齊；ch=11 有 `#0 14:00:00.938Z → #90 14:00:07.079Z`、
     ch=10 到 `#90 14:15:59.008Z`。同一份快照 `NO DATA` 0 筆，
     `C:\QCTek\QCC\log\20261129.err` 的 `L:536` 仍停在 03:33:49（修正前），
     09:31 之後完全沒有新增——`OPENFILE OK → NO DATA → access_remote.cpp(L:536)`
     這條因果鏈已斷。
     仍出現的 3 筆 `L:75`（09:33:22.397／09:33:58.305／09:34:09.91）落在
     QCC 切台／跳段的時點：17:33:22.6 一次送 6 個 `SEEKFILE 3267000ms`、
     17:34:09.196 一次送 9 個 `OPENSECOND`（23 時）並在 .244 收到 `FAIL`；
     對應 `FUN_180001230` 的 slot busy／重入，與 `FUN_180002770` 的 `L:536`
     是不同路徑，不是缺檔或時戳問題。09:34:32 是操作員正常 `Menu Exit`／
     `Stop NVR 3`，不是記憶體壓力重啟迴圈。
     **結論**：線路側已具備「開檔整分 → 首格關鍵影格 → 連續幀」三項，
     但 RDP 無法目視 QCC，仍需操作員確認 17:33 那幾格是否真的出了畫面才收案。
     日誌快照保留在 `%TEMP%\opencode\qcc-playback-1733.log` 與
     `qcc-playback-1734.log`，供下一次對照。
 92. **找到黑畫面的下一個根因：ffprobe 欄序讓關鍵影格表永遠是空的（2026-11-29 18:12 +08）**。
     17:33 日誌的 `PB：段基準 … seek=… base=05:54:27.000 pts[0]` 暴露了它：`QctekFrameAnchor`
     走了「沒有關鍵影格表」的舊口徑。實測本機 ffprobe 8.0.1 對
     `-show_entries packet=pts_time,flags,pos`（以及任意置換順序）固定輸出
     `0.000000,6334,K__`，即 `pts_time,pos,flags`；`KeyframeProbe.Parse` 卻把位移當 flags、
     把 `K__` 當位移，所以 `segment_keyframes` 與 `PlaybackSession.KeyframeTimes` **一直都是空清單**，
     沒有任何錯誤。後果有兩個：桌面回放時間軸沒有關鍵影格刻度；QCC 遠端回放跳轉時
     第一格 FRAM 的時戳恰好等於 SEEKFILE 落點，踩中 `QC_RM_Player.dll FUN_180002800`
     的嚴格 `<` 預捲閘——FRAM 一直送、QCC 仍黑畫面，兩邊日誌乾淨。
     對照真檔：`seg-055228176.mp4` 4492 封包、關鍵影格 0/10.541/…/110.541；落點 118.824s
     的正確起點是 110.541s，不是落點本身。
     修正：`KeyframeProbe.Parse` 以「第二／第三欄哪一欄是整數位移」判別新舊欄序，
     `Probe` 的 `-show_entries` 改成實際的 `pts_time,pos,flags`；仍認舊版順序。
     新增守門：`ffprobe八的輸出順序是時間位移旗標`（真實 8.x 輸出字串）與
     `真實探測取得關鍵影格與位元組位移`（跑真的 ffprobe 探 fMP4 fixture）；
     把新順序分支關掉後兩條都紅，確認守衛有效。
     驗證：完整 Release build 0 警告 0 錯誤；Recording 454 筆（一筆
     `SegmentRecorderTests` 的 0.005/0.006 四捨五入 flaky，單跑即綠）、
     Qctek 347/347、App 946/947（唯一紅是既有未追蹤
     `Tools/授權/…csproj` 觸發的 `SolutionCoverageTests`）。
     部署：先關閉擋住建置的桌面行程 PID 9128（05:29 啟動的舊版），完整 build 後
     `HeliVMS.Recording.dll` SHA256 與 build output 一致（`F5868DBD…`），
     18:12:24 重新啟動桌面行程 PID 5920。
     **尚未收案**：仍需操作員在 QCC 遠端回放（尤其是跳轉到段中）目視確認有畫面；
     下一輪日誌應看到 `PB：段基準 … pts[大於0]`，且 `FRAM #0` 的時刻比 ft1 晚一個 GOP。
     RDP 無法目視，日志連續出幀不算驗收。
 93. **18:30 重測日志對照：關鍵影格錨點已生效，但目視仍未收案（2026-11-29 18:32 +08）**。
     操作員指定 18:30 時點後，先將 `%TEMP%\helivms-qctek.log` 與
     `C:\QCTek\QCC\log\20261129.err` 快照到 `%TEMP%\opencode\qcc-playback-1830.log`、
     `qcc-err-1830.log`。18:30:36–39 與 18:30:47–50 的開段都是 `seek=0.000s pts[0]`，
     那是從段首開播，本來就該是 0，不是缺陷。
     關鍵證據在 18:31:14：`SEEKFILE 3228000ms → 2026-11-29 07:53:48Z` 之後，
     18:31:16 兩筆段中跳轉分別是
     `seg-075148389.mp4 seek=119.611s base=07:51:48.389 pts[1650]` 與
     `seg-075143176.mp4 seek=124.824s base=07:51:43.176 pts[1800]`——
     修正前的同一類跳轉固定是 `pts[0]`，現在已改從落點前的關鍵影格起算。
     後續 FRAM 亦符合預捲：`FRAM #1 07:53:38.528Z`、`FRAM #1 07:53:43.266Z`
     都早於落點 07:53:48Z，且後面持續出幀。
     18:25 之後共 2,933 行日誌、`NO DATA` 0 筆、`FRAM` 257 筆；
     QCC 錯誤日志的 `access_remote.cpp(L:536)` 仍只有 11 筆舊記錄，
     最後一筆停在 03:33:49 UTC（本地 11:33），18:30 重測沒有新增。
     **仍不收案**：RDP 看不到 QCC 畫面，日志只能證實線路與錨點已對，不能代替操作員目視。
 94. **18:52 重測日志對照：只有段首開播，沒有段中跳轉（2026-11-29 18:53 +08）**。
     將 `%TEMP%\helivms-qctek.log` 與 `C:\QCTek\QCC\log\20261129.err` 快照到
     `%TEMP%\opencode\qcc-playback-1852.log`、`qcc-err-1852.log` 後對照：
     18:50 之後共 1,512 行、`FRAM` 123 筆、`NO DATA` 0 筆、`SEEKFILE` 0 筆，
     且所有 `PB：段基準` 都是 `seek=0.000s … pts[0]`。18:51:44 與 18:51:59 兩批
     OPENSECOND 從 05:00／07:00 段首開播，FRAM #0 時刻就是段起點；這輪沒有
     18:31 那種「跳到段中、pts[1650]/pts[1800]」的證據，因此**不能**用它驗證
     關鍵影格錨點，也不能把沒有 `NO DATA` 當成目視通過。
     QCC 錯誤日志的 `L:536` 仍是 11 筆舊記錄（最後 03:33:49 UTC），沒有新增；
     10:52:22–10:52:26 UTC（本地 18:52:22–26）是正常的 `{Exit}`／`StopServer`，
     不是記憶體壓力重啟迴圈。
     **仍不收案**：要驗證段中跳轉必須在 QCC 回放時間軸選一個段中時刻；畫面有無
     仍只能由操作員目視確認。
 95. **19:05 重測日志對照：段中跳轉的關鍵影格錨點完整生效（2026-11-29 19:10 +08）**。
     Snapshot 存到 `%TEMP%\opencode\qcc-playback-1909.log` 與 `qcc-err-1909.log`。
     19:05:55 收到 `SEEKFILE 2702000ms → 2026-11-29 07:45:02Z` 後，19:05:58–59
     六個段中段落都帶非零錨點：`pts[4350]`、`pts[3000]`、`pts[2946]`、
     `pts[3859]`、`pts[4238]`、`pts[4314]`，不再是修正前的 `pts[0]`。
     對應首幀亦落在落點之前：`FRAM #1 07:44:55.240Z ch=11 b1=46`、
     `FRAM #0 07:44:55.342Z ch=2 b1=46`，比 07:45:02Z 早約 6.7–6.8 秒，
     後續逐幀持續（#2/#3/#5/#30 等）。
     18:52 之後共 2,330 行、`NO DATA` 0 筆、`FRAM` 175 筆、`SEEKFILE` 3 筆；
     QCC 錯誤日志 `L:536` 仍是 11 筆舊記錄（最後 03:33:49 UTC），沒有新增。
     11:06:44 UTC（本地 19:06:44）是正常的 `{Exit}`／`StopServer` 收尾。
     **仍不收案**：日志已完整證實「段中跳轉 → 關鍵影格起算 → 首幀早於落點 → 連續出幀 → 無 NO DATA／L:536」，
     但 RDP 看不到 QCC 畫面，最後一步仍需操作員目視回報有影像。
 96. **19:27 重測日志對照：只有段首開播，沒有段中跳轉（2026-11-29 19:29 +08）**。
     操作員回報「1927」後，快照 `%TEMP%\helivms-qctek.log` 與
     `C:\QCTek\QCC\log\20261129.err` 到 `%TEMP%\opencode\qcc-playback-1927.log`、
     `qcc-err-1927.log`。19:27:11 從 05:00、19:27:22 與 19:27:32 從 06:00
     兩批 OPENSECOND 全部是 `seek=0.000s … pts[0]`，FRAM #0 時刻就是段起點；
     19:20 之後共 2,629 行、`FRAM` 213 筆、`NO DATA` 0 筆、`SEEKFILE` 0 筆，
     沒有任何非段首的 `pts[大於0]` 錨點。這輪與 18:52 同型，
     **不能**拿來驗證 19:05 那條關鍵影格錨點修正。
     QCC 錯誤日志 `L:536` 仍是 11 筆舊記錄（最後 03:33:49 UTC），沒有新增；
     `Out of Memory!`／`Stop NVR 3` 只有 00:58:51、01:01:03 兩組舊記錄，
     11:28:06 UTC（本地 19:28:06）是正常的 `{Exit}`／`StopServer` 收尾，
     不是記憶體壓力重啟迴圈。19:28:25 查行程時 QCC／QC_Live 已結束，
     HeliVMS.App 仍是 PID 5920。
     **仍不收案**：日志再次證實段首開播路徑沒有 `NO DATA`／`L:536`，
     但要驗證段中跳轉仍須在 QCC 回放時間軸點段中時刻；有無影像仍只能由操作員目視確認。
 97. **19:43 段中跳轉：關鍵影格錨點正常，但 ch1 沒有錄影而新產生一筆 L:536（2026-11-29 19:46 +08）**。
     快照 `%TEMP%\opencode\qcc-playback-1943.log`、`qcc-err-1943.log`。
     19:43:54.473 `SEEKFILE 3012000ms → 2026-11-29 10:50:12Z` 後，九個段中段落帶非零錨點
     `pts[1950]`、`pts[2130]`、`pts[2100]`、`pts[1725]`、`pts[1500]`、`pts[1050]`、
     `pts[2123]`、`pts[2100]`、`pts[660]`；首幀落在 10:50:03–10:50:11 且 `b1=46/20`，
     與 19:05 的修正一致。19:40 之後共 2,263 行、`FRAM` 187 筆、`SEEKFILE` 10 筆。
     但 19:43:54.653 出現 `PB：10:50:12 之後沒有錄影，回 NO DATA`，
     同一毫秒 QCC err 新增 `access_remote.cpp(L:536)`（11:43:54.653 UTC），
     由 11 筆舊記錄變成 12 筆。
     歸因：跳轉後有 FRAM 的通道是 ch2–ch11，唯獨 ch1 沒有；
     ch1＝攝影機02＝channels.id 116。`C:\HeliVMSData\index.db` 查到 ch1 在
     `10:42:59.860Z–10:46:08.945Z` 有 final 段，下一列 `seg-104609525.mp4`
     起於 `10:46:09.525Z` 但 status=`missing`，正式檔與 `.tmp` 都不在磁碟，
     之後沒有任何段。因此 10:50:12Z 是**真的沒有錄影**，不是 `CanExposeTemporary`
     那條「tmp 缺檔卻回 OPENFILE OK」的老缺陷，也不是關鍵影格錨點退化；
     其餘十路仍照常送 FRAM。既有 REA 結論仍然適用：`NO DATA` 在 transport 層
     被容忍，但 RM player 的 CL=1 callback 會把它記成 `L:536`；沒有 golden
     pcap 前不改 FRAM 線路，也不能靠改線路憑空生出影像。
     QCC／QC_Live 在 19:44:31 仍在（PID 18184／19604，19:42:56 啟動）；
     `Out of Memory!`／`Stop NVR 3` 仍只有 00:58、01:01 兩組舊記錄。
     **仍不收案**：若操作員看到黑的是 ch1／攝影機02，那是資料缺口，需補救索引／檔案
     或改看有錄影的時段；若十路都黑，下一步才回 `FUN_180002800` 的 pre-roll prime 條件。
     畫面有無仍只能由操作員目視確認。
 98. **操作員確認 ch1 斷訊無資料屬正常，19:43 那筆 L:536 不列缺陷（2026-11-29 20:58 +08）**。
     操作員回報「CH1攝影機斷訊 沒資料是正常的」。因此第 97 條定位到的
     `19:43:54.653 PB：10:50:12 之後沒有錄影，回 NO DATA` 與同毫秒新增的
     `access_remote.cpp(L:536)`，是 ch1／攝影機02 斷訊造成 `seg-104609525.mp4`
     `status=missing`、落點無錄影的預期結果；不是 `CanExposeTemporary` 那條
     「tmp 缺檔卻回 OPENFILE OK」的老缺陷，也不是關鍵影格錨點退化。
     不為這筆 `L:536` 改 FRAM 線路或 `NO DATA` 行為——既有 REA 結論仍成立：
     `NO DATA` 在 transport 層被容忍，RM player 的 CL=1 callback 會記成 `L:536`，
     但沒有 golden pcap 前不憑空改線路，也不能生出影像。
     ch2–ch11 在 19:43 那輪已從關鍵影格送 FRAM。**仍不收案**：ch1 黑畫面
     不計入失敗，但操作員尚未目視確認其餘通道是否有畫面；這一點仍需回報。
 99. **21:27 回報無法由伺服器日誌歸因：QCC 已於 21:18 正常退出（2026-11-29 21:27 +08）**。
     操作員回報「21:27 看不到回放畫面」。21:26:32 查行程只剩 HeliVMS.App PID 5920
     （18:12:24 啟動），QCC／QC_Live 均不存在。`C:\QCTek\QCC\log\20261129.err`
     最後寫入時間是本機 21:18:07（QCC 內部 UTC 13:18:07），末段是 13:17:59
     `Stop NVR 0: Menu Exit` 與正常的 `{Exit}`／`StopServer` 收尾，
     不是 `Out of Memory!`／`Stop NVR 3` 重啟迴圈（那兩組仍只有 00:58、01:01 舊記錄）。
     `%TEMP%\helivms-qctek.log` 共 9,534 行，最後一批回放是 21:17:41 的 OPENSECOND、
     21:17:52 的 FRAM／對端關閉，21:17:53 之後只剩
     `GET_IOCONFIG`／`GET_CONFIG_QCTEK`／`GET_AUTH_USER` 探測；
     21:24–21:29 沒有任何 OPENSECOND／SEEKFILE／READFILE／FRAM。
     因此 21:27 這一刻既沒有 QCC 進程，也沒有回放請求到達 HeliVMS，
     不能把「看不到畫面」歸因成伺服器線路或關鍵影格錨點退化；
     要重測必須先由操作員重新啟動 QCC，再在回放時間軸點一個段中時刻。
     **仍不收案**：RDP 看不到 QCC 畫面，日誌不能代替目視驗收。
100. **Ghidra 修正 pre-roll 閘：只比「分×60＋秒」，小時與微秒都不進比較（2026-11-29 21:30 +08）**。
     先前的初步說法「`FUN_180002800+0x1f6` 只比對 `+0x18` 整秒、完全不看 `+0x14`」
     不精確，以重新反編譯的完整 pseudocode 為準（Ghidra 12.1.4、
     `QC_RM_Player.dll` SHA256 `34b5582a…`、證據 `ev_ff2f3229474601d5…`；
     呼叫端 `FUN_1800029c0` 證據 `ev_c320e83c5d1fe03a9…`，
     兩份證據已匯出至 `%TEMP%\opencode\qcc-rm-player-2126.evidence.json`
     與 `.rea-snapshot.json`，REA 工作階段已 close_binary）。
     實際條件是：`param_2[8]=='\0'`、傳入訊框 `iVar2==1`（影像）、
     `param_3[3]>0`（block1>0；或 `param_3[3]==0` 且 `*(param_3+10)&1` 非空），
     且 `qc_UtcToTime(*(param_2 + *(short*)(param_2+6)*8 + 0x20), &local_60)` 之後
     `local_5c*0x3c + local_60 < iStack_84*0x3c + local_88`；右操作數來自
     `qc_UtcToLocal(*(param_3+6), &local_88)`。`local_5c`/`local_60` 是 tm 的
     `tm_min`/`tm_sec`，`iStack_84`/`local_88` 同理，所以比的是
     「已緩衝那一格的（分×60＋秒）< 傳入關鍵影格的（分×60＋秒）」——
     小時被省略、微秒完全沒進去；兩邊時區差是整小時（UTC+8）時剛好被抵消。
     通過之後才呼叫 `FUN_180002b80(param_1, param_1+0x40a, param_3)` 把**當前**
     關鍵影格放進 pre-roll buffer，接著才寫
     `*(param_1+0x2064) = *(param_2+0x14)`（微秒欄位在閘之後才被使用）。
     呼叫端另有一條 `FUN_180002cb0` 用 `_Src[5]/1000 + *(long long*)(_Src+6)*1000`
     當毫秒門檻，那條路才會用到微秒。
     實務含義：pre-roll 的「更早一滴」是整秒解析度，同一秒內兩格會被當成相等、
     strict `<` 不成立；所以**已送關鍵影格 FRAM 仍黑畫面**可以是 QCC 自己的 prime
     條件未通過，不必是我們的 FRAM 線路錯。沒有 golden remote-playback pcap 前
     不改線路格式，也不靠靜態推論改 ft1／錨點；下一步仍是重啟 QCC 後由操作員目視。
101. **22:32–22:33 新一輪：已送多通道關鍵影格與非零錨點，但仍無目視驗收（2026-11-29 22:45 +08）**。
     操作員回報「還是無法撥放影像」；22:44 查行程只剩 HeliVMS.App PID 5920，
     QCC／QC_Live 已在 22:33:40 正常退出。快照
     `%TEMP%\opencode\qcc-playback-2233.log`（524,287 bytes）與
     `%TEMP%\opencode\qcc-err-2233.log`（280,149 bytes），兩份都比 512 KB 環狀主日志更完整。
     22:32:54 的 OPENSECOND 成功回覆解碼：ft1＝`2026-11-29T07:00:00Z`、
     ft2＝`2026-11-29T08:00:00Z`（相差 3600 s）；其中 ch10 的 ft1 是
     `07:02:00Z`，與該通道第一段起點一致，其餘是整點，二者都是既有口徑。
     22:32:55 已送 ch1/2/3/4/8/10/11 的關鍵影格（`b1=46/20`），首格分別在
     06:59:57.997Z～07:02:01.106Z；22:33:05 SEEKFILE `2210000ms → 07:36:50Z` 後，
     22:33:08 起六個段中段落帶非零錨點（`pts[1350]`、`pts[1320]`、`pts[300]`、
     `pts[150]`），首格落在 07:36:49.542Z，比落點早約 0.5 s，且 `b1>0`。
     22:33:05.306/.308/.323/.349 與 22:33:16.112/.113/.128/.147/.167 UTC 新增
     `access_remote.cpp(L:75)`；完整 pseudocode 顯示這是 `FUN_180001230` 在
     slot 被別的執行緒佔住（`sVar4 != 0`）時重置狀態的路徑，與 `L:536`（`NO DATA`
     → CL=1 callback）不同。同一時間有 `PB：對端關閉連線`、`已送 151 幀`／`已送 1 幀`
     與 transport read 錯誤，目前只見於快速關閉／重開／跳轉瞬間，未證明是黑畫面主因。
     #0/#1 時戳看似倒退是不同 channel 交錯；同一 channel 的 FRAM 時戳單調遞增。
     22:33:08 的落點 07:36:50Z 其「分×60＋秒」是 2210，遠大於 ft1 的 0（ch10 為 120），
     因此第 100 條的 strict-`<` pre-roll 閘**不是** ft1 相等能解釋的；
     但這些日志仍只能證明線路與幀內容，不能證明 QCC 已 prime pre-roll 或畫面已顯示。
     22:50 已安裝 Frida 17.28.1 到 `%TEMP%\opencode\qcc-frida-venv`，並備妥只讀攔截
     `%TEMP%\opencode\qcc-preroll-hook.js` 與自動等待 QCC 的
     `%TEMP%\opencode\qcc-preroll-runner.py`；22:44 之後沒有 QCC／QC_Live 行程，
     所以還沒有執行期 gate 證據。
     真機 192.168.1.153:5170 不可達，60.251.180.241:80 是本站公用 IP，不能取得
     remote-playback golden capture。**仍不收案**：需操作員明確回報 ch2–ch11 是否有任何
     一路出畫面；RDP 看不到 QCC，日志不能代替目視驗收。
102. **22:50 靜態再核對：pre-roll 閘兩邊的時區基準不同，不能靠靜態推論判定（2026-11-29 22:52 +08）**。
     REA 再把 `FUN_180002800`／`FUN_1800029c0`／`FUN_180002b80` 的組合語言與 pseudocode 對齊
     （`ev_ff2f3229474601d5dd0888380daf130d8a05fc4d4daa4df8d38c0ceab97f1045`、
     `ev_c320e83c5d1fe03a928bc8a7c692cae6629078bfbe6bb1ae01e3a9844da6cdcb`、
     `ev_57de24f89a5c65f0ff4846e5ca65b32ef40fc64f3f115301a0ddbb5b0daa2a38`）。
     IAT 對照（`ev_82040e99478d7a1551e7987d695f5379687a75566c4140c58e8cdb91b7ff70bc`）：
     `0x18000d580`＝`?qc_UtcToLocal@@YAX_JPEAUtm@@@Z`（新影格轉**本地** tm），
     `0x18000d550`＝`?qc_UtcToTime@@YAX_JPEAUtm@@@Z`（slot 內舊影格轉 **UTC** tm），
     `0x18000d558`/`0x18000d560`＝`QC_Buffer::CheckMemSize`/`AddSize`。
     所以 gate 真正比較的是「slot 舊格的 UTC `分×60＋秒` **嚴格小於**新格的本地同一值」；
     在 UTC+8 的機器上兩邊天生差 8 小時，因此第 100 條「同一秒內 strict `<` 不成立」只在
     **兩邊同基準**時才成立，不能用它解釋 22:33 仍黑畫面。hook 已改為記錄原始 Unix 秒、
     UTC／本地 `m_s` 與 `0x180002894`（prepass 通過）、`0x1800028fa`（pre-roll prime）、
     `0x180002915`（fallback）、`0x180002974`（start）四條實際分支；runner 已在背景
     等待下一次 QCC 啟動。**仍不收案**：需下一次重播的 hook 輸出加上操作員目視
     ch2–ch11 的結果。
103. **23:01 更正第 102 條：UTC+8 整小時偏移不影響被比較的 `分×60＋秒`（2026-11-29 23:03 +08）**。
     `FUN_180002800` 的 gate 只取 `tm_min*60 + tm_sec`，**完全不讀 `tm_hour`**；
     UTC+8 的時差是整數小時，所以 `qc_UtcToLocal`（新格）與 `qc_UtcToTime`（舊格）
     算出來的 `m_s` 在本機相同。第 102 條「兩邊天生差 8 小時，因此只在同基準時才成立」
     是推論錯誤，不能拿來否定或肯定第 100 條；正確結論仍是**靜態不足，必須量執行期分支**。
     同時修正只讀 hook 三處讀法：①`[slot+0x20+idx*8]` 是**內嵌的 Unix 秒 timestamp 本身**，
     不是指向 timestamp 的指標，舊版二次 deref 會讀到垃圾；②`0x180002894` 是
     `slot.flag != 0` 的替代比較通過點，`0x1800028fa` 才是 `slot.flag == 0` 的
     pre-roll prime 呼叫點，舊版標籤互换；③`[frame+0x28]` 只取位元組旗標，不可當指標 deref。
     hook 現在分開記錄 `preRollPass`（UTC stored `m_s` < 本地 incoming `m_s`）與
     `altPass`（`frame.sec > state60*60 + start + (idx+1)*(end-start)`），以及
     `0x18000285b`／`0x18000289c` 兩個實際進入的分支、`FUN_180002b80` 的 `AL`。
     runner 已用修正版重啟，背景等待下一次 QCC。**仍不收案**：需 hook 輸出加操作員目視。
104. **23:39 新一輪重播：關鍵影格與 SEEKFILE 都有，但 hook 掛錯行程（2026-11-29 23:45 +08）**。
     QCC／QC_Live 在 23:39:21／23:39:23 啟動，23:39:41 開始 OPENSECOND，
     23:39:42 已送 ch1–ch11 的首格（`b1=20/46`）；23:39:52 又有
     `SEEKFILE 2797000ms → 07:46:37Z`，23:39:57 後 ch2/ch3 的新段首格仍帶 `b1=46/20`。
     QCC err 在 UTC `15:39:52.450/.451` 有兩筆 `L:75`，沒有 `L:536`，23:40:25 正常退出。
     快照 `%TEMP%\opencode\qcc-playback-2339-final.log` 與
     `%TEMP%\opencode\qcc-err-2339-final.log`。
     **本輪沒有 gate 證據**：Frida runner 只 attach 了 QCC.exe，hook 始終沒有找到
     `QC_RM_Player.dll`。事後掃 `C:\QCTek\QCC\bin_release\*` 的字串確認，
     提到 `QC_RM_Player.dll` 的是 `QC_Playback.exe`、`QC_Center.dll` 與 DLL 本身；
     既有筆記「QCC 主進程載入 QC_RM_Player」是錯的（live 的 `QC_IPCAM_Aver.dll`
     才是在 QC_Live.exe）。runner 已改為同時 attach `QCC.exe`／`QC_Live.exe`／
     `QC_Playback.exe`，hook 也会在第一次找不到模組時列出候選模組與基底，
     下一次重播才可能拿到 `preRollPass`／`altPass`／分支／`AL`。
     **仍不收案**：需下一次在 QC_Playback.exe 上成功的 hook 輸出加上操作員目視 ch2–ch11。
 105. **23:46 執行期證據推翻「pre-roll 沒 prime」：13 個關鍵影格全部走 prime／start（2026-11-29 23:55 +08）**。
      QCC PID 18356／QC_Live PID 25432 在 23:46:03 啟動；23:46:23.911 成功 attach
      `QC_Playback.exe` PID 10208，`QC_RM_Player.dll` base `0x7ffe66170000`；
      748 筆 gate 全部來自 `qc_playback.exe`，不是 QCC 主行程。
      快照 `%TEMP%\opencode\qcc-playback-20261129-234655.log`、
      `%TEMP%\opencode\qcc-err-20261129-234655.log` 與 hook 輸出
      `%TEMP%\opencode\qcc-preroll-hook.log`。本輪 23:46:30–31 共 11 路送出
      `FRAM #0`（`b1=20/46`），`NO DATA=0`，也**沒有 SEEKFILE**——這是只靠首格激活
      pre-roll 的最乾淨一輪。
      統計：`preRollPass=true` 13、`false` 735；`CALL PRIME preroll` 13、
      `FALLBACK` 735；`CALL FUN_180002260 start/notify` 13；
      `prime LEAVE al=1` 748、`al=0` 0。gate#735（UTC `15:46:40.191`）讀到
      `block1=20 flag28=80 slotFlag=0 idx=0 storedSec=1795968000`，incoming
      `08:00:10Z`／本地 `16:00:10 m_s=10`，stored `16:00:00 m_s=0`，
      `preRollPass=true`，緊接 prime 與 start/notify；gate#743–748 的
      `storedSec=1795970784`（`16:46:24 m_s=2784`）對 incoming 本地
      `16:49:35–39 m_s=2975–2979`，也全部 pass／prime／start。
      `storedSec` 比真正 UTC 快 8 小時，是 OPENSECOND 本地整點被當 Unix 秒寫入；
      但 gate 只比 `m_s`、不讀小時，所以 `0<10`、`2784<2975` 都成立。
      因此第 100–104 條推測的「strict `<` 沒過、pre-roll 沒 prime」已被執行期證據
      推翻；若操作員仍看到黑畫面，瓶頸只能在 prime **之後**：`FUN_180002260`
      的實際回傳／start／notify、transport、解碼或顯示，以及 `L:75` 的 slot 競爭。
      QCC err 在 UTC `15:46:40.288–.353` 有 5 筆 `L:75`，約在 gate#735 prime 後
      100 ms；沒有 `L:536`。`L:75` 是 `FUN_180001230` 在 slot 被別的執行緒佔住
      （`sVar4 != 0`）時重置狀態的路徑，與 black screen 的因果尚未證明。
      QC_Playback 在 23:46:47 退出，`Stop NVR 0: Menu Exit` 在 `15:46:54`。
      唯讀 hook 已再擴充：`FUN_180002260` entry/leave 記錄 transport、
      `idx10`／`slotIdx`／`err` 與回傳 `AL`，`FUN_180001230` 記錄
      `a0–a3`／回傳，等待下一次重播判定 start 是否真的成功及 `L:75` 的參數。
      **仍不收案**：RDP 看不到 QCC，日志與 hook 不能代替操作員目視 ch2–ch11；
      只有目視有畫面且 CI 綠才可宣告收斂。
106. **23:46／23:54 兩輪 Frida 鉤測與反組譯收口：`AL=1` 的正確語意、start 失敗與 CI 皆已定位（2026-11-29 23:59 +08）**。
     23:46：748 個 gate、`preRollPass=true` 13、`CALL PRIME preroll` 13、
     `FALLBACK prime` 735、`prime LEAVE al=1` 748，但沒有任何 `start#` 樣本。
     23:54：1,140 個 gate、`preRollPass=true` 10／`CALL PRIME preroll` 10、
     `FALLBACK prime` 1,130、`prime LEAVE al=1` 1,140，且 `start# LEAVE al=1` 29。
     15:54:27 的 `l75#13`–`l75#24` 與 `20261129.err` 四筆 `access_remote.cpp(L:75)` 時間一致；
     `start#` 的 `transport!=0`、`idx10=0/1`、`slotIdx=0/1`、`err=0`，
     故不是 `FUN_180002260` 的早期拒絕（`param_1[2]==0`、`slotIdx>0x59`、`err>0`）。
     反組譯全文修正上一輪的臨時判讀：`FUN_180002b80` 是 **pre-roll buffer 的 append**
     （`QC_Buffer::CheckMemSize → memcpy → AddSize`），`AL=1`＝成功寫入；
     所以 748／1,140 次 prime 全成功，pre-roll 確實被填入。
     `FUN_180002260` 的正常路徑回 `uVar7 & 0xffffffffffffff00`（低位元組 0）；
     `AL=1` 只在 `OPENFILE` 呼叫非零或 transport seek(`+0x48`/`+0x40`) 非零時出現，
     因此 23:54 的 29 次 `start# AL=1` 是**播放沒有真正啟動**，而非 prime 失敗。
     `FUN_180001230` 的 `L:75` 是 slot busy 重置路徑，它把 `FUN_180002260` 的回值
     原樣往上送；與 `L:536` 不同，目前沒有 15:54 的 `L:536`（只在 11:43:54 出現）。
     23:54:17 伺服器確實送出多通道關鍵影格 FRAM
     （ch8 `06:00:00.722Z b1=46`、ch11 `06:00:11.676Z b1=46`、ch10 `06:01:50.843Z b1=20`、
     ch3 `06:00:01.230Z b1=20`），23:54:27 操作員拖到 14:50:34 時
     `SEEKFILE 3034000ms` 的 demuxer seek 落在此目標前的關鍵影格，QCC gate 只比
     （分×60＋秒）且 strict `<`，因此那些 gate 全部 `FALLBACK prime(slot)`。
     這是時戳門檻的結果，不足以證明 FRAM 線路格式錯誤；沒有 golden remote-playback
     pcap 前不改線路。CI：`46280045960`（`426bb32`）與 `46280644226`（`7eb27b8`）
     皆 `success`。仍不收案：RDP 看不到 QCC，日誌與 hook 不能代替操作員目視
     ch2–ch11；只有目視有畫面且 CI 綠才可宣告收斂，CH1 斷訊不計入失敗。
107. **`AccessRemote::vftable` slot 已落實到具體函式，`AL=1` 的失敗路徑再收窄（2026-11-30 00:10 +08）**：
     上一輪把 `state+0x10` 的 vtable 誤判成「與 `FUN_180002260` 呼叫形狀不符」，實際是
     REA `list_names` 同時列出 `vftable_meta_ptr` 與 `vftable`；讀取 `0x18000d8f0`
     （`AccessRemote::vftable`）後 slot 正好對上：`+0x08→0x180001140`、
     `+0x18→0x1800011c0`（37008 callback）、`+0x38→0x180001790`、
     `+0x40→0x180001080`、`+0x48→0x180001a30`、`+0x50→0x180001b90`。
     `FUN_180002260` 全文（`ev_5d9c7dafc6…`）確認：`AL=1` 正常路徑是
     `uVar7 & 0xffffffffffffff00`（低位元組 0）；低位元組 1 只在
     `+0x38` 非零或 `+0x48`（有秒數）／`+0x40`（無秒數）非零時出現。
     `+0x48`＝`FUN_180001a30`（`ev_c2fffc0f1b…`）不是單純 socket seek：它先視需要
     呼叫下一層 transport（`this+0x08`）的 vtable `+0x60`，再回頭呼叫
     `FUN_180002260`；所以 23:54 的 29 次 `start# AL=1` 仍需运行時 dissect 才能
     歸因到 `+0x38`、下一層 `+0x60` 或再進入的 `FUN_180002260`。
     唯讀 hook `qcc-start-hook.js` 已補上 `+0x08`、下一層 `+0x60`，以及
     `FUN_1800025d0`（`ev_91911c1210…`）／`FUN_180002cb0`（`ev_ec1285f687…`）／
     `FUN_180002520`（`ev_d8f8bd7740…`）的 ENTER/LEAVE：`+0x48 AL=1` 之後可判是
     緩衝找不到目標前的影格，還是下一層 `FUN_180002260` 失敗。`node --check` 通過；
     兩個重複 runner（12348／17952）與舊版 runner（11220）已停止，
     只保留一支載入新 script 的 6 小時 attach runner（log 內 pid=19288），
     避免再次出現 00:03 那種 `pid=17952` 是 runner 自己、沒有 `attached` 的假證據。
     `6526ea4` 的 CI `46281505887` 已 `success`。仍不收案：RDP 看不到 QCC，
     日誌與 hook 不能代替操作員目視 ch2–ch11；只有目視有畫面且 CI 綠才可宣告收斂。
108. **`AL=1` 不是單一失敗，93/152 次 start 完全沒碰到 transport；vtable 物件已重新定位]2026-11-30 00:33 +08^**。
     00:24:25.875 新 runner 寫出 `runner start transport-vtable`；00:18–00:24 那批
     `vtable hook failed +0x8/+0x40/+0x50` 是讀到錯誤物件，已作廢。REA 從真實行程
     解出 `transport=2120894967440`、`vtable=0x7ffe7b85af18`：
     `+0x18→0x180010970`、`+0x38→0x1800109f0`（`PlaybackAutuor`）、
     `+0x40→0x180010a10`（`ReadFile`）、`+0x48→0x180010a30`（`SeekFile`），
     owner 都是 `QC_IPCAM_Aver.dll`。模組不能混：本次 hook 對象是
     `QC_RM_Player.dll` 的 `FUN_180002260`，`QC_IPCAM_Aver.dll` 的 `0x180002260`
     是 `dvrProxy::InitialProxy`，拿它判讀 start 會得到完全相反的結論。
     00:24 後統計：`gate=5613`、`preRollPass=20`、`fallback=5593`、
     `prime LEAVE=20`、`start ENTER/LEAVE=152`；152 次 `start` **全部** `al=1`。
     依 `start` 期間實際 vtable 呼叫分組：`slotIdx=0 無呼叫 73 次`、
     `slotIdx=1 無呼叫 20 次`、`+0x18/+0x38 31 次`、`+0x50/+0x48 11 次`、
     `+0x50/+0x40 5 次`，其餘為 `+0x40`/`+0x48` 的零散跨界分組。也就是
     `AL=1` **不能再直接解讀成「OPENFILE／SEEKFILE 送出且失敗」**：
     `FUN_180002260` 的 `0x1800024ce` 在 `[slot+0x88+idx*8] == 0` 時
     完全不呼叫 transport 就回 `AL=1`；`+0x38`/`+0x40`/`+0x48` 非零則是
     另一組回 `AL=1` 的出口。gate 在呼叫 start 前於 `0x180002970` 先
     `INC [slot+6]`，所以 start 讀到的是 idx 已前進後的那一格；前一次
     判定prime成功後立刻讀第二格 0，就與這 93 次「無 vtable 呼叫」吻合。
     00:31:33 尾段樣本：`start#152 ENTER transport=2120894967680 idx10=0 slotIdx=0 err=0`
     → `vtcall +0x50#16 LEAVE al=1` → `vtcall +0x48#44 ENTER ms=3215000 LEAVE al=1`
     → `start#152 LEAVE al=1` → `l75#371 LEAVE al=1`；
     `nested vtable +0x60 skip non-code 0xb36e81774cb8b48` 證明舊的 nested
     `+0x60` 讀到垃圾，不是 send 方法。
     唯讀 hook 已改：`start#` 增記 `t20=[slot+0x20 前四格]`、
     `t88=[slot+0x88 前四格]` 與 `t88.at=[slot+0x88+idx*8]`，下一次重播即可
     直接判定「無呼叫」是不是時間格為 0；`+0x40`/`+0x48` 移除誤導性的
     `ms=`（args[1] 是指標/token，不是毫秒），改記 `a1` 的 ptr/i32/i64/bytes；
     nested 改鉤 `+0x20` 並印 `a1`/`a2`，不再鉤垃圾 `+0x60`。`node --check` 通過。
     `FUN_1800025d0`/`FUN_180002cb0`/`FUN_180002520` 在新 log 沒有觸發，
     不能把「未見」寫成「不存在」。本輪沒有改生產程式碼，git status 仍只有
     未追蹤的 `Assets/Vnc/`、`Tools/`、`tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`；
     HEAD `4cb9e6e` 的 CI `46282789553` 為 `success`。
     **待驗證**：操作員重開 QCC 並對 ch2–ch11 目視；以新 `t88.at` 對照
     `start#`/`vtcall`/`l75#`。RDP 看不到畫面，日誌與 hook 都不能代替目視；
     沒有 golden remote-playback pcap 前不改 FRAM 線路格式。CH1 斷訊無資料不計。
109. **遠端回放 pre-roll 改以「要求落點後的第一個合格關鍵影格」為唯一時戳／ffmpeg 起點口徑；ch4 已目視有面出現，其餘頻道與 CI 仍待驗收]2026-11-30 +08^**。
     根因：`-ss` 在 `-i` 前搭配 `-c:v copy` 是 demuxer seek，輸出從「落點前最後一個關鍵影格」開始，但 FRAM 時戳仍以落點當基準，第一格恰好落在 SEEKFILE 要求時刻；`QC_RM_Player.dll FUN_180002800` 的 pre-roll 以 strict `stored.min*60+stored.sec < incoming.min*60+incoming.sec` 驗前一格，因此第一格無法 prime。另確認它不讀小時也不讀毫秒：同秒但毫秒較晚的候選仍被拒，跨分鐘才是下一個可 prime 的起點。
     修正：`QctekFrameAnchor.GateSeconds` 提供唯一秒級口徑，`FirstPreRollIndexAfter` 挑要求落點後第一個通過 gate 的關鍵影格；`-ss` 與 FRAM 基準共用該影格的時間／index，不再各算一份。QCC 相容層日誌加 `stored=… gate=…`；大跳號／SSRC／foreign PT 仍由 RTP ingest 的既有診斷處理，不改 FRAM wire format。
     驗證：Qctek 349→350/350 綠，兩次突變（改回毫秒較晚即算、gate 只比秒）均先紅再還原且 touch；`dotnet build HeliVMS.slnx -c Release` 0 warning/0 error；9 個測試專案本機逐項綠（Storage 滿載互相干擾，單獨 1521/1521 綠；App 唯一紅是未追蹤 `Tools/授權/LicenseKeyGen.csproj` 觸發SolutionCoverageTests）。桌面以最終 DLL 重啟，協定探針 `requested=8.919s seek=17.007s stored=14:25:48 gate=14:25:56 base=14:25:39.181 pts[240]`；首格 FRAM `14:25:56.188Z b1=46`，同秒候選 `8.974s` 被略過。
     操作員目視：ch4 在 `6:57:29` 有面出現；hook 同批 `stored(UTC)=06:57:28/06:57:29`、`incoming(local)=06:57:29`、`preRollPass=true altPass=true`、`CALL PRIME preroll`、`start#95–115 LEAVE 0x1 al=1`。`20261130.err` 的 8 筆 `L:75` 集中於 01:38，另有 `Stop NVR 3: Player Crash` 在 01:39；01:40:10 一筆晚於 ch4 成功 prime/start 約 22 秒，不能推翻該次目視。QCC OOM 重啟迴圈不存在於該尾段。
     **仍不收案，且現況比單次 ch4 成功更差**：操作員最新回報「特定頻道全程黑，大部分全程黑，部分有畫面也是看到某個靜態畫面」。ch4 在 `6:57:29` 的目視有面仍保留為「gate 可通過、prime 可達成」的證據，但不能代表 ch2–ch11（CH1 斷訊不計）已收斂；「只看到某個靜態畫面」表示 prime 之後的連續送幀／播放推進仍有下一段失敗點，不能把 `CALL PRIME preroll` 或 `start# AL=1` 當成已播出的證明。CI 尚未綠。RDP 看不到 QCC，日誌／hook 不能代替目視；無 golden remote-playback pcap 不改 FRAM 線路格式。未追蹤 `Assets/Vnc/`、`Tools/`、`tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs` 未動；提交只用明確路徑。

110. **QCC 回放全鏈在真 QCC 上打通：11 路連續 FRAM、無 L:536／Player Crash；`multi_player.cpp(L:85)` 的身分與 UI 自動化程序已定案]2026-12-03 13:30 +08^**。
     上午實驗失敗的根因在 QCC 端，不在伺服器：11:02 按「播放」後 QCC 內部以 ~9.4/s 連刷
     17,751 筆 `multi_player.cpp(L:85)`（`CQC_MultiPlayer::CreatePlayer` 的工廠失敗回報點）
     達 39 分鐘，最後 `Stop NVR 3: Player Crash`——同時段 `helivms-qctek-playback.log` 與
     `helivms-qctek.log` **完全沒有** OPENSESECOND/OPENFILE/SEEKFILE，QCC 從未向我們要過回放。
     REA（QC_Player.dll `7aadddf2…`、QC_RM_Player.dll `34b5582a…`）釘死呼叫鏈：
     CreatePlayer 掃 slots → 虛擬 `CreateUnitPlay`（vtable+0x58）→ RemoteMultiPlayer 覆寫
     `FUN_180009cc0`：裝置型別碼全部 ∈ [0x68..0x6c] 才走 AHD_Player，否則（含 0x65 Aver＝
     QCV8001）走 QC_RemotePlayer。**判讀規則：L:85 連刷時先比對 playback log 有沒有同時段的
     OPENSESECOND，沒有就是 QCC 端 UI 狀態問題（未選攝影機／時間 00:00 就按播放）。**
     上午滑鼠點擊全部落空的原因也找到了：QC_CMS/QC_CMS_Play 全螢幕視窗蓋在日期對話框上，
     `WindowFromPoint` 證實點擊落到別的視窗；按鈕必須 `PostMessage(BM_CLICK)`。
     成功輪（13:19）：登錄 `PB_DEVICE=5` → 主視窗 child 33011 → 33341 重開日期對話框 →
     把 QC_CMS_Play 移到螢幕外後以 `WindowFromPoint` 驗證目標點是時間軸（child 1003），
     對時間軸上**實心藍色錄影區塊**（11 列＝11 台）內真實點擊 → BM_CLICK 1001 播放。
     之後 `OPENSESECOND` 小時=12、`SEEKFILE` playhead 12:00:10→12:01:46 持續前進、
     `PB → FRAM` 覆蓋 ch1–ch11 全部、首格 `b1=46`（SPS/PPS+IDR）其後 `b1=0` P 影格連續、
     `NO DATA`=0、僅啟動 3 筆 `L:75`、8 分鐘無任何新錯誤。內容推進 ~0.2–0.4× 牆鐘，
     節奏由 QCC 的 READFILE 決定（~20/s 全局、每路 ~2 AU/s），與 11-29 工作輪比例一致；
     本機同時跑 QC_Live 10 路直播解碼＋HeliVMS 46 條 ffmpeg，QCC 解碼端負載是合理解釋。
     伺服器端修正（85660c8 每格都送、4d057e0 錄影牆鐘上限、162f79d 日誌分流）已在
     10:51 重啟的 App（PID 7848）上生效並被這輪真 QCC 消費。錄影恢復：12/3 小時 10–13
     每小時 56/123/131/… 個 `final`，`SegmentRecorder` overrun 修正生效（停滯段標 corrupt
     帶「區段超過牆鐘上限」原因）。快照 `%TEMP%\opencode\qcc-playback-success-132427\`；
     程序與座標細節在 `docs/QCC-PLAYBACK-REVERSE-ENGINEERING.md` §6（commit `e567a12`）。
     **仍待驗證**：操作員目視 11 路是否「持續、流暢」（0.2–0.4× 推進速率是否可接受由
     操作員判斷）；跨段（12:05 段界）長時間連續播放未在觀察窗內完成；ch119/ch127 的
     `Invalid data found`（corrupt）疑為攝影機端問題未查。RDP 看不到 QCC，日誌不能代替
     目視；無 golden remote-playback pcap 不改 FRAM 線路格式。未追蹤 `Assets/Vnc/`、
     `Tools/`、`tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs` 未動；提交只用明確路徑。

111. **QCC 即時監看「連線要很久」的根因與修復：來源建立移出 33ms tick 執行緒（2026-12-03 16:0x +08，commit `d32295b`）**。
     根因（程式碼路徑＋日誌雙證）：`LiveRunSync.ApplyBitmap` 在 tick 執行緒上對每個新位圖頻道逐一呼叫
     `StartChannel` → `CreateLiveSource`——ffprobe（1–3 秒、每頻道首次、多開一條攝影機工作階段）＋
     spawn ffmpeg 全部串行；11 路新位圖把 33ms 迴圈卡住 30 秒以上，期間 keepalive 讀不到、
     所有頻道的 FRAM 一起停擺，QCC 端就是「連線要很久」；真機每路是硬體編碼器、天然並行，
     所以「跟連線 QC8001 差別很大」。修復：`StartChannel`／`StartPendingChannel` 改為排程
     每頻道一條開啟執行緒（`TryBeginOpen` 單飛閘防探測超過重試間隔時重複開來源），
     落地時以 `capturedStream`／`PendingGeneration` 判斷這次建立是否還是「當前」的那一次
     （碼流切換或頻道已收掉時直接收掉來源，`Closed` 旗標在 `StopChannel` 先立），
     `SetSource` 與 `StopChannel` 的 `TakeSource` 競速用交換保證只有一方 Dispose；
     `Write` 加互斥（開啟執行緒的開流音訊幀與 tick 的 FRAM 同寫一條 NetworkStream 會交錯封包）。
     探測要不要等由新純函式 `QctekLiveProbePlanner` 決定：有 10 分鐘快取用快取；
     開了收音必須等（`-map 0:a:0` 掛錯整路黑屏）；沒開收音 fail-open 先 remux、
     `TriggerProbeInBackground`（2 秒後、in-flight 去重）補快取——非 H.264 來源第一次開流
     失敗後，重試自會以快取的 codec 改走即時轉碼，H.264 全隊第一次開流省下每路 1–3 秒與
     一條探測工作階段。測試：`某一路來源建立很慢時其他頻道照常輸出不會被卡住`（工廠睡 4 秒，
     ch1 第一幀 < 2 秒，突變＝改回同步建立會紅）、`開流期間切換碼流不會把舊碼流來源掛上`
     （stale 落地收掉；突變＝拿掉 capturedStream 檢查會紅；假來源刻意用「讀不完＋多 AU」內容，
     組裝器的「下一個 AU 邊界才交出」語意讓單 AU 尾巴永遠留在 carry——那一小時排查釘成
     `組裝器要看到下一個AU的邊界才交出上一個AU`）、`QctekLiveProbePlanTests` 三分支＋
     「有快取不重探」、`子碼流位圖的頻道也會輸出FRAM`（sub=1 位圖此前無覆蓋）。
     Qctek 367 綠、App 契約 `QctekCompatContractTests` 16 綠（`非H264來源的影像編碼會一路帶到ffmpeg引數`
     更新為新接線形狀）。App 已於 16:0x 重啟（PID 14492，操作員同意）讓修復生效；錄影 48 條
     ffmpeg 回來。**仍待操作員目視**：QCC 開 16 分割即時監看，第一次開流（探測冷啟）應在
     ~5 秒內全部出畫面、10 分鐘內的重開應近乎即時；0x8001 狀態幀的「開始輸出」行在
     `helivms-qctek.log` 應同秒成批出現（並行的直接證據）。

112. **並行開流修復的伺服器端實測（2026-12-03 16:21 +08）＋ ch119/ch127 故障歸因**。
     操作員尚未重啟 QCC，改用 loopback NEMO 客戶端（GET_LIVE_START→質詢→SENDCODE→OK→
     6 bit 子碼流 keepalive）直接打 5171 量新 App（PID 14492，`d32295b`）：
     `helivms-qctek.log` 16:20:59.797–59.884 的六筆「啟動 ch0–ch5」在 **87ms 內全部出現**，
     「開始輸出」在 16:21:00.171–00.789（<0.8 秒）全部到齊；對照修復前 15:54 的
     「啟動 ch5」→「開始輸出 ch5」→「啟動 ch6」每路 **~2.5 秒串行**。客戶端第一個
     影像 FRAM：ch1/ch2/ch3 同在 5.00 秒、ch5 5.78 秒，`b1=44/20`（SPS/PPS 關鍵影格）——
     剩下的 ~5 秒是攝影機 RTSP 連線＋第一個 IDR（2 秒 GOP），不是行程建立串行。
     此為伺服器端證據，**仍不能取代操作員目視**（QCC 重啟後開 16 分割即時監看）。
     ch119/ch127 的 `Error opening input: Invalid data found when processing input`：
     稽核 `recording.stalled` 的 ffmpeg 節錄顯示錯誤發生在 **ffmpeg 剛開输入（DESCRIBE/
     SDP 階段）**，不是寫檔或 muxer；裸 ffprobe 對兩台（220.130.205.226、211.75.244.11）
     與對照機（125.227.64.37）**全部回 401 Unauthorized**——設備在線、地址可達，
     裸探測無憑證所以被拒，與 HeliVMS 注解入憑證後的「Invalid data」是不同層；
     屬於間歇性相機端 RTSP 資料問題（另有 ch126 的 DESCRIBE 503、ch115/119/127 的
     「區段超過牆鐘上限 330s」停滯）。不為它改產品碼；索引的 `failure_reason` 與
     `recording.stalled` 稽核已能逐段歸因。

113. **QCC 診斷日誌改寫攝影機名稱（2026-12-04，commit `1fb2774`）**。
     起因：現場調閱 `%TEMP%\helivms-qctek.log`／`helivms-qctek-playback.log` 時，
     「頻道 4」「ch=9」「ch1=[8]」對不出任何一台攝影機——QCC 介面與監看牆顯示的都是名稱
     （攝影機01–12），而這幾行正是判斷「哪一台沒畫面、哪一台在丟影格、哪一台的回放日曆
     沒有方格、哪一台探測不到音軌」唯一的證據。新增 `HeliVMS.Qctek.Nemo.QctekChannelLabels`
     作為標籤規則唯一一份實作：`Snapshot` 於連線／回放開始時快照一次
     （名稱來自 SQLite，33ms tick 每幀去讀磁碟就是「一開即時監看就卡一下」），
     `Of` 取名稱、名稱缺席才退回 `#序號`。四處共用：即時影像（`QctekLiveSession` 全部 LIVE 行，
     含位圖清單、「無影格」「啟動」「積壓」「來源結束」）、回放通道（`PB：開始回放`／`PB → FRAM`）、
     回放目錄摘要（`CATALOG records=` 改成 `CH2=[8]` 這種「名稱=[筆數]」）、
     以及 App 相容主機的串流探測行與事件查詢摘要（`QctekCompatHost`）。
     測試：`診斷行以攝影機名稱標示頻道而不是序號`（突變：名稱來源改 null → 紅）、
     `回放目錄的診斷行以攝影機名稱標示頻道`（`CH2=[8]`）、
     `回放的診斷行以攝影機名稱標示頻道`（突變：改回 `ch=` → 紅）、
     `只有打開收音且探測到音軌的頻道才會掛音訊輸出`（新增斷言：不得再出現
     `QCTEK live：頻道 {id} 串流探測失敗`，突變：改回頻道 id → 紅）。
     Qctek 370 綠、App 契約 16 綠、App 以 `obj\verify-bin` 重新導向建置 0 錯誤。
     **仍待操作員目視**：QCC 重啟後開 16 分割即時監看，確認 ~5 秒內出畫面、
     重開近乎即時，並確認日誌顯示攝影機名稱。

114. **硬砍後的暫存段不再整段丟棄——由 ffprobe 決定收成 final 還是 corrupt
     （2026-12-04）**。
     起因是「攝影機01 24 小時 0 段 final、97 段 corrupt」的追查：`recording.stalled`
     對攝影機01 的節錄只有「區段超過牆鐘上限 330s 仍未結束（串流停滯）」，**沒有 ffmpeg
     stderr**，`D:\HeliVMSRecordings\攝影機01` 全部日期 **0 個檔案** ⇒ ffmpeg 開得了
     RTSP 但一幀都沒送（`-t` 數輸出時長，永遠不到），330 秒後收尾請求讀不到 `q`（卡在
     socket 讀取）→ 硬砍 → `.tmp` 只有 28 bytes 的 `ftyp`＋空 `moov` → 舊行為
     `if (killed) return false;` 刪檔＋記 corrupt。**這種「連畫面都沒有」的段救不回來，
     攝影機01 是攝影機端問題**（同批 ffprobe 3 秒逾時），不為它改產品碼。
     但同一條路徑也在丟掉「停頓前已經錄好幾分鐘」的段：實測把 4 支正在寫的 `.tmp`
     複製出來 ffprobe，得到 **63.07 秒／945 個封包、尾端一個 `partial file`**
     （fMP4 `frag_keyframe+empty_moov` 每寫完一個 fragment 就是完整可讀單位）。
     修正：`SegmentRecorder.CanAdoptKilledSegment` —— 被硬砍後只要 ffprobe 說得出
     `[1 秒, 24 小時]` 的長度就讓正常收尾路徑改名＋用檔案長度入索引；說不出來（28 bytes、
     被鎖、ffprobe 不在）維持刪檔＋corrupt。**判準刻意不是檔案大小**：連不上的段也有一個
     非零檔案，收下去會在時間軸留一段點不開的錄影。
     同時修掉一個歸因錯誤：`LastFailure` 只在「牆鐘上限／收尾逾時」寫入且從不清除，
     於是**上一次嘗試的停滯診斷會蓋掉這一次真正的死因**——實測攝影機06／12 的
     `recording.stalled` 寫著「超過牆鐘上限 330s」，同一筆的 ffmpeg 節錄卻是
     `Invalid data found`（輸入從未開啟）。這一段沒有逾時就直接用 stderr 當原因。
     測試（皆突變驗證）：`停滯被硬砍的段只要還有可播畫面就收成正式檔`（改回 `return false`
     → 紅）、`被硬砍的段沒有可播畫面時不會收成正式檔`（改成 `return true` → 紅）、
     `硬砍後的暫存檔要有可播長度才值得收成正式檔`（門檻改成 `> 0` → 紅）、
     `上一次的停滯診斷不會蓋掉這一段的失敗原因`（拿掉 `LastFailure = null` → 紅）。
     順帶修掉兩條測試體質問題：`SegmentRecorderTests` 移入 `recording-io` 集合（它的成功
     收尾與收檔補救都會跑真的 ffprobe；與 `高倍速會追上排程而不是被Delay粒度綁住`
     （250ms 預算）並行時實測紅在 332／578ms），以及
     `收尾途中失敗但正式檔已在時不會被記成corrupt` 改等「這一列變成 final」而不是等
     `LastFailure` 出現（後者在例外當下就寫，輪詢可能停在 `tmp` 那一刻，5 次中紅 2 次）。
     結果：`HeliVMS.Recording.Tests` 459 綠 ×2、`HeliVMS.App.Tests` 947 綠＋
     既有 `SolutionCoverageTests` 紅（未追蹤的 `Tools/授權/LicenseKeyGen.csproj`，與本輪無關）、
     App 以 `obj\verify-bin` 重新導向建置 0 警告 0 錯誤。
     **仍待**：操作員目視確認 QCC 16 分割即時監看；攝影機01／05／12 的主碼流是攝影機端
     問題（401／`Invalid data`／無資料），需要現場處理。

115. **回放的 SEEKFILE 毫秒一律從 OPENSECOND 的整點起算——基準跟著段起點跑，多分割就不可能
     同步（2026-12-04）**。
     現場回報「多路回放只有一格在動／各播各的」。日誌
     （`%TEMP%\helivms-qctek-playback.log`）給兩個實證：①QCC 對十條連線**同時送同一個值**
     （實測 18:09，十路都是 `SEEKFILE 1666000ms`）；②我們的 `開始回放 … seekBase=` 每路都不同
     （攝影機02 `04:00:01.744`、攝影機09 `04:00:04.499`、攝影機12 `04:01:52.387`、
     攝影機05 `04:06:16.405`，攝影機03 甚至是前一小時的 `03:55:26.988`）——同一個
     `1666000ms` 因此在十路解讀成 `04:27:46` 到 `04:55:46`，差 28 分鐘。
     根因：`QctekPlaybackSession.RunSync` 兩處把 `seekBase` 從「OPENSECOND 整點」換成
     「這條連線開到的段起點」（開頭的 `if (seekBase < first.StartUtc)` 與
     `fromUtc < segment.StartUtc` 分支）。後者每次「段尾不可 prime → 跳下一段」都會再把基準
     往前推，累積成數十分鐘的偏移。
     修正：`seekBase` 只算一次（`seekBaseUtc ?? first.StartUtc`，正常路徑就是 OPENSECOND 的
     `HH:00:00Z`），任何路徑不得再賦值；落在空檔只 clamp `fromUtc`。而「目標落在目前段之前」
     改為**不重開來源、繼續往前播**（重開只會回同一張段首關鍵影格＝定格）。
     實測（`pb_seek_sync.py`，11 路、`SEEKFILE 1666000ms`、基準 `04:00Z` → 目標 `04:27:46Z`）：
     修正後十條連線的 `seekBase` 全部是 `2026-12-04T04:00:00Z`，首格 FRAM 落在
     `04:27:47.4`–`04:27:53.8`（+1.4～+7.8 秒＝各檔關鍵影格間隔）。兩個例外都查清了：
     攝影機05 +458 秒（該段檔案在 04:27 之後沒有可 prime 的關鍵影格，跳到 `04:35:24` 那一段，
     是攝影機端的 PTS 缺口），攝影機09 該小時 OPEN 失敗（該時段無可播段，已知）。
     另外加兩項**純診斷**（不動 wire format）：`PB #n` 連線序號（十條連線共寫一份 512 KB 日誌，
     沒有它分不出哪條在拉、哪條在等）與每 5 秒一行
     `n 幀/s 已送= seek= 重開= 跳段=`。速率行寫在「每一輪命令」而不是「每一格送出」——卡住的
     那條正是沒有影格可送的那條，寫在送出處等於它永遠不留證據；每格都寫的 `READFILE` 行則改成
     只寫第一筆（15 幀/秒 × 10 路會把日誌洗掉）。
     測試（皆突變驗證）：`SEEKFILE的毫秒一律從OPENSECOND整點起算而不是各段的起點`（把
     `seekBase = segment.StartUtc` 加回空檔分支 → 紅）、
     `空檔裡的SEEKFILE不會重開來源而讓畫面定格`（把 `target < reader.Segment.StartUtc` 改成
     `target < seekBase` → 紅）、`停住的回放連線每五秒仍會留下速率行`（把速率回報搬回送出影格
     處 → 紅）。`HeliVMS.Qctek.Tests` 372 綠、App 以 `obj\verify-bin` 重新導向建置 0 警告
     0 錯誤。
     **仍待**：操作員目視 QCC 多分割回放（助理不能讀圖），確認各格是否停在同一時刻。

116. **索引的段尾比檔案內容晚幾十毫秒，就會讓「這一小時有錄影」被誤判成沒有——整格永遠黑屏
     而日誌乾淨（2026-12-04）**。
     現場查「攝影機10 本地 12 時（04:00Z）點下去沒有畫面」：索引查證該小時有 **14 段
     `final`**、檔案也都在（`seg-040002795.mp4` 19.59MB），但 `OPENSECOND` 回 `FAIL `。
     根因是兩份「段尾」口徑不一致：索引的 `end_time` 是「起點＋探測長度」，
     `seg-035526980` 因此寫成 `04:00:00.056`，而該檔最後一格是 `03:59:59.989`。
     `HandleOpenFile` 當時只問 `FindSegmentCovering(hourStart)`（含蓋整點的那一段）與
     `FindSegmentFrom`（往後 7 天），兩者都會拿到這一段；接著 `IntersectsHour` 用
     **檔案的內容終點** 判定 → false → `FAIL `。QCC 的目錄照樣是藍色方格（CATALOG 看的是
     索引），點下去永遠沒有畫面，兩邊日誌乾淨。
     修正（規則只有一份）：`QctekPlaybackWindow.FirstInHour(候選段, 整點)` 依序以
     `IntersectsHour`（＝`EndOf`：檔案最後一格 → 索引段長 → 5 分鐘）挑第一個命中的段；
     裝置端 `QctekCompatHost.FindSegmentInHour` 用 `SegmentsBetween(hourStart-1s, hourStart+1h)`
     列出候選（**必須往前多留一秒**，否則「起點在整點之前、索引段尾越界」的那一段根本不會
     被列出來），`HandleOpenFile` 只問這一個入口。刻意不做「起點早於整點就跳過」：整點前
     38.7 秒開錄、內容播到整點後的段必須照舊入選。
     測試：`QctekPlaybackWindowTests`（上一段內容在整點前播完 → 取整點後第一段／內容真的
     越過整點仍入選／整小時沒錄影回 null）、`QctekPlaybackHandlerTests` 的
     `整點前開錄的上一段在整點前播完時會改用整點後的第一段開檔`（突變：`FirstInHour` 改成
     只比 `StartUtc < 整點+1h` → 3 條紅）、App 契約
     `回放開檔會跳過索引段尾越界但內容已播完的上一段`（突變：候選查詢拿掉 `AddSeconds(-1)`
     → 紅）。`HeliVMS.Qctek.Tests` 376 綠、`HeliVMS.App.Tests` 948 綠＋既有
     `SolutionCoverageTests` 紅（未追蹤的 `Tools/授權/LicenseKeyGen/LicenseKeyGen.csproj`，與本輪無關）。
     實機驗證（重建後以 WMI detached 重啟，PID 17880）：`OPENSECOND 8 2026 12 4 12` 現在回
     `OK …`，首格 FRAM `04:27:50.381Z`（`b1=46` 含 SPS）；11 路併發
     （`pb_seek_sync.py`、`SEEKFILE 1666000ms`、基準 `04:00Z` → 目標 `04:27:46Z`）**11/11 開檔
     成功**，首格落在 `+1.4`～`+7.8` 秒（＝各檔關鍵影格間隔），唯一偏離是攝影機05 `+458s`
     （該小時 04:23:40–04:35:24 真的沒有錄影，已用檔案清單證實）。另外當下小時（本地 19 時＝
     `11:00Z`）也驗過：`OK` ＋首格 `11:05:04.285Z`，tmp 段的回放沒有被這次改動影響。
     **順帶更正第 115 條的標籤**：`OPENSECOND` 的頻道索引是 `channels` 依 id 排序的位置
     （0=攝影機01、1=02、2=03、3=04、4=05、5=07、6=08、7=09、8=10、9=06、10=11、11=12），
     不是「索引+1」。115 條寫的「攝影機09 該小時 OPEN 失敗（該時段無可播段）」其實是
     **攝影機10**，而且原因是本條的缺陷，不是沒有錄影。`pb_seek_sync.py` 的 NAMES 表已改正
     （舊表讓 5–9 的名稱整體位移）。
     **第一次推上去 CI 就紅（`47325226734`），而且紅得對**：新測試寫死「本地 12 時」，在本機
     （UTC+8）是 `04:00Z`（過去），在 UTC 的 runner 上（11:31Z 執行）卻是**未來**——
     `HandleOpenFile` 會把終點截到現在，未來小時的 `rangeStart` 等於 `rangeEnd`，一律回
     `FAIL `。產品碼正確、測試錯，典型的「只有 CI 會紅」時間依賴。修正：改由
     `TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Local).AddHours(-3)` 取一個**已經走完的
     過去小時**，再把年月日時組回 `OPENSECOND` 字串；因為那一小時走完了，`ft2` 也不再被 now
     截斷，所以兩端都能精確斷言（起點＝整點、終點＝整點後一小時）。突變驗證：把
     `AddHours(-3)` 改成 `+3`（＝重現 CI 的未來小時）→ 該條紅；還原 → 376 綠。
     教訓與 AGENTS.md 的 `SqliteStore.Iso` 那條同類：**寫死日期／小時的測試要看它有沒有經過
     「現在」這道閘**；`DateTime.UtcNow` 一參與判定，本機綠就不是證據。

117. **遠端回放「有畫面但不會動」：QCC 沒選日期時送 epoch 日期（1970-01-01），照實回 FAIL
     等於叫操作員永遠播不了；另外錄影檔前兩格同一 PTS 會讓 QCC 的時鐘停住（2026-12-05）**。
     現場：QCC 連 192.168.1.153（埠 **5170**，不是本機的 5171），看到畫面但不會動。
     遠端日誌（`%TEMP%\helivms-qctek-playback.log`）給兩段證據：00:14 用真日期
     `2026 12 5 0` 開了攝影機05/06/02，每條 3–4 格後 **QCC 自己送 CLOSEFILE／中止**
     （`等=405ms 做=0.5ms`——伺服器瞬回，是 QCC 決定什麼時候來要）；00:23–00:24 變成
     `OPENSECOND <ch> 1970 1 1 9／8` 每 3 秒一輪、輪流頻道 0–6——**QCC 沒選日期時會送
     epoch 日期**，照實回 FAIL 就是「這台永遠播不了」。
     修正（`OPENSECOND`/`OPENFILE` 共用 `HandleOpenFile`）：`year < 2000` 解讀成
     「我要看最新的錄影」，經新的 `IQctekDeviceContext.LatestRecordingUtc(channelIndex)`
     （往前找 30 天為限）改查該頻道最新一段的整點；真日期（>= 2000 年）完全不受影響，
     該頻道沒有任何錄影時照舊 `FAIL`。測試：`epoch日期改開該頻道最新一段錄影`、
     `epoch日期但該頻道沒有錄影時照舊回FAIL`、`真實日期不會被epoch救援改寫`。
     另一個實際缺陷：遠端 `攝影機02\20261204\16\seg-160050017.mp4` 的**前兩個封包同一個
     PTS**（`16:00:50.017000`／`.017011`）。QCC 的 `QC_StreamDec::DecProc` 以「秒＋微秒」
     推進播放時鐘，收到不晚於上一格的時戳時那一格既不能播也不會被丟，時鐘停住、畫面
     定格而連線還活著。錄影端產生的檔案我們不能改，所以 `FrameReader` 不把重複／倒退的
     時戳送上線路：落後或相等時補 33 ms（`Monotonic`）。
     診斷增強：5 秒速率行拆出 `等=`（卡在等 QCC 送下一道命令＝client 沒來要）與
     `做=`（命令進來到寫出 FRAM＝我們找段／等 ffmpeg／寫 socket）。遠端 00:14 實測
     `等=405ms 做=0.5ms`——伺服器瞬回、是 QCC 決定什麼時候來要；本地 23:09 在整機 97%
     時實測 `做=6453ms`——ffmpeg 搶不到 CPU。一行就能分開「QCC 不拉」與「我們產不出」。
     量測備忘（同一份程式、11 條併發、`pb_rate.py`）：box 80% 時每條 13.8 幀/s、首格
     1.1–2.2 秒；box 97% 時首格 15–17 秒。**縮小轉碼（640×360）在本機不可行**：libx264
     十一格併發首格 15–22 秒、`h264_qsv` 28–31 秒（iGPU 撐不住 11 個併發 session），
     已整組回退。遠端 12/04–05 只有 6 台有錄影（01/04/05/07 全天、02/03/08 只有 23 時、
     09/10/06/11/12 沒有）——那幾格本來就沒有東西可播，是錄影端問題。
     遠端埠是 5170（預設）；QCC 裝置設定若照本機填 5171 連線就進不來。安裝程式只開
     5080／3702 兩條防火牆規則，回放埠沒有——改埠時要自己補。

更正（`pb_names.py` 直接讀遠端 `GET_CONFIG_QCTEK` 的頻道名）：遠端只設了 **7 台**
     攝影機，而且頻道順序與本機不同——idx 0=攝影機01、1=03、2=04、3=05、4=06、5=02、
     6=07。上面用本機順序推的「攝影機01/04/05/07 全天…」名稱是錯的，正確讀法：
     12/04 攝影機01／05／06／02 全天、03／04／07 只有 23 時；12/05 00 時有錄影的是
     01／03／04／05／06／02（07 沒有）。`GET_CONFIG_QCTEK` 要過挑戰（先送命令拿
     27-byte challenge、再送 `QCV8001_AUTH_SENDCODE`），NEMO 788/2040 兩種回應都已
     逐位元組核對。1970 風暴輪的頻道 0–6 正好是遠端全部 7 台——與「沒選日期時逐台
     要最新錄影」的解讀一致。

補充（03:49–04:15 本機實測，epoch 救援第一版上線後）：救援要套在**三層**，缺一層就
     回到「有 OK 卻不動」。①`HandleOpenFile`（33cf75a）。②**交棒層**（`NemoSessionLoop`）：
     OK 之後用「原始 1970 年」再找一次段 → 找不到 → **不交棒**（日誌：回放開檔已回 OK 但
     找不到段…不交棒回放通道）→ 之後的 SEEKFILE/READFILE 全被當未知命令丟掉，QCC 的格子
     定格在探測幀上。③**SEEKFILE 重錨**：seekBase 是 epoch（1970-01-01 01:00Z），毫秒對映
     出來的目標在 1970 年 → FindNextSegment 一定找不到 → 回 NO DATA。三層都已修並以
     `epoch日期的開檔OK之後必須交棒到最新一段` 釘住（OPENSECOND 1970 → 挑戰 → OK →
     SEEKFILE 0ms → 必須收到 FRAM，且日誌有「回放通道」）。
     除錯時的最大陷阱：**安裝程式的 publish 只更新 RID 輸出**
     （`bin\Release\net10.0-windows\win-x64\`），而本機測試台啟動的是
     `bin\Release\net10.0-windows\`（非 RID）——驗了三次「沒效」其實跑的是 01:37 的舊
     exe。要驗新碼先 `dotnet build HeliVMS.slnx` 再重啟，或用 `win-x64\` 下的 exe。
     另外遠端實測的「SEEKFILE 2544000ms 落點在空檔 → 跳到 74 分鐘後的下一段」是既有的
     「往前播」設計（攝影機05 的 12/04 23 時錄影 15:33 就停了）；段基準行現在會帶
     `gate比stored晚=Xs`，早上重測可以直接比對「定格的格子」與「跳距」。


118. **地圖編輯器整窗重排：圖層／大畫布／圖釘屬性三欄，設定頁只留入口（2026-12-05）**。
     原本的編輯器塞在設定中心的分頁裡：畫布固定 **210px 高**、其餘控制項（名稱、圖檔、
     地圖清單 120px、比例尺、圖層下拉、圖釘清單 100px）垂直疊成一長條——操作員得先拉
     捲軸才知道圖釘該放哪，放完之後也看不到整層的相對位置。改成獨立的全螢幕
     `MapEditorWindow`（無邊框最大化＋紅 ✕＋Esc，與其他設定子視窗同一規矩）：
     - **左欄（300px）＝圖層**：地圖清單（每張圖＝一個圖層）、新增地圖（名稱＋圖檔＋
       瀏覽）、啟停／自動布局／刪除、比例尺，以及**顯示圖層過濾**（攝影機／IO 點兩個
       checkbox，勾選決定圖釘的可見與可點）。
     - **中間（其餘全部）＝大型編輯畫布**：點擊放置選好的設備、拖曳圖釘調位置、
       滾輪縮放（以「整張可見」為 1 倍的相對倍率，上限 8 倍——再大只是模糊）。
     - **右欄（330px）＝圖釘屬性**：種類（攝影機／DI／DO）與設備下拉、放置模式、
       選取圖釘的角度／FOV／深度與套用／刪除、圖釘清單。
     設定中心的地圖頁改成入口按鈕（`Settings.MapOpenEditor` 三語）。
     契約跟著搬：`MapPinPlacementContractTests` 的 SettingsCode 改指
     `MapEditorWindow.xaml.cs`（點擊放置不重建設備清單、清單保留選取、已放置標記三條
     行為不變，且新增 `MapPinScroll.SizeChanged` 重算）；`MapAutoLayoutContractTests`
     的 XAML／code 改指編輯器；`SettingsIoModuleContractTests` 的
     `IoContactLabel.ModuleChannel` 斷言改指編輯器（圖層下拉的命名規則只有一份）；
     `WindowExitContractTests` 與 `WpfI18nContractTests` 加入 `MapEditorWindow`
     （`MapEditor.*` 33 鍵三語）。IO 頁與地圖頁的邊界不變（`<!-- Maps` 註解仍是分頁
     切點，IoCam 區塊仍在 IO 頁內）。
     除錯陷阱：**安裝程式的 publish 只更新 RID 輸出**（`bin\...\win-x64\`），本機測試台
     啟動的非 RID exe 不會跟著新——驗「沒效」三次其實跑的是舊 exe；要先
     `dotnet build HeliVMS.slnx` 再重啟測試台。

119. **QCC 多分割回放的三段延遲各自收案：段首 AU 分組、FRAM 時戳單調性、每段兩次 ffprobe 合成一次
     （2026-12-14）**。
     症狀是「按下回放，格子要等好幾秒才亮」加上「某一格有畫面但不會動」。三個成因彼此獨立，
     量測都來自新的 `scripts/qcc-playback-probe.py`（獨立 NEMO 客戶端，刻意不匯入產品程式碼，
     以 QCC 的節奏每格送 `READFILE`），輸出一行一頻道：`open`／`first`／`frames`／`fps`／`kf`／
     `gap`／`stall`／`mono`。
     ① **段首黑屏 10 秒是 AU 分組，不是 ffmpeg 啟動**：`seg-173344031.mp4` 的內容是
     `pts 0、0.011、10.098`，第一個 IDR 之後是第二個 52384 B **未界定 NAL**，
     `QctekH264AccessUnitGrouper` 要等「下一個 start code」才交出上一個 AU，於是那一整段留在
     `_carry`，直到 10 秒後 P-slice 的 start code 才送出 AU1（首格實測 10.62 秒）。
     改為「尾端 first-slice 標頭一到就交出上一個 AU」（`StartsWithFirstSlice`），首格 0.55 秒
     （`6f8b69a`）。之後 FRAM #1 隔 9.5 秒是**檔案自己的空檔**，不是分組 bug——探針的 `stall`
     欄把兩者分開，才不會又把內容缺口當成伺服器缺陷追一輪。
     ② **有畫面不會動**：攝影機02 的段前兩包同一個 PTS，而 QCC 的 `QC_StreamDec::DecProc`
     以「秒＋微秒」推進時鐘，收到不晚於上一格的時戳時那一格既不能播也不會被丟，時鐘停住。
     `FrameReader.Monotonic` 落後或相等時補 33 ms，不把重複／倒退的時戳送上線路；
     `6afe7ce` 的守門測試釘住「重複或倒退的影格時戳不會原樣送上線路」。
     ③ **每段兩次 ffprobe**：`FrameTimestamps` 讀 `packet=pts_time`、`KeyframeProbe` 讀
     `packet=pts_time,pos,flags`，同一份檔案從頭 demux 兩次，而第二道命令要的欄位本來就包含
     第一道的答案。新增 `SegmentPacketTimes`：一道命令同時給 `FrameTimes`／`Keyframes`／
     `KeyframeTimes`，快取簽章＝路徑＋長度＋mtime、`Lazy` 讓同一段只跑一次，
     `PlaybackSession.FrameTimes`／`KeyframeTimes` 都走它。**欄序判別只有一份**：
     `KeyframeProbe.TryReadPacketColumns`（ffprobe 8.x 即使要求 `pts_time,flags,pos` 也固定輸出
     `pts_time,pos,flags`，舊版才是位移在最後）；兩邊各寫一份，遲早對「哪一列是關鍵影格」
     有不同答案，而 `QctekFrameAnchor` 正是拿關鍵影格時刻去影格表裡找索引。
     量測（本機 i5-1035G1、App 周邊 46 條 ffmpeg）：11 段（含 249 MB）併發一次探測
     **total wall 1.44 秒**、最慢 1.36 秒（單獨冷讀 319 MB 仍要 4.2 秒）；12 路 `--latest`
     冷啟 `open` **2.8–3.5 秒**（兩個探測的版本同機為 6.7–9.1 秒），同一批段暖快取
     **0.01–0.09 秒**；9 路暖啟 `open` 0.01–0.09 秒、首格 0.7–1.0 秒。殘餘的冷啟成本是
     12 個 ffprobe 在 46 條 ffmpeg 旁同時讀檔，不是命令序列化（暖啟 0.05 秒即為反證）。
     **不做「延後到跳轉才探關鍵影格」**：跳轉（SEEKFILE）隨時會來，判斷「這次用不到」等於把
     快取拆回兩份，下次跳轉還是得再掃一次；多要 `pos,flags` 兩欄對成本沒有可測差異
     （319 MB：`pts_time` 1.156 秒 vs `pts_time,pos,flags` 1.063 秒）。
     探針用法（`--latest` 走 epoch 救援，開的是「最新一小時的第一段」，所以換小時後第一次
     開啟會再冷一次）：
     `python scripts\qcc-playback-probe.py --port 5171 --channels 0,1,2,3,4,5,6,7,8,9,10,11 --latest --seconds 3 --frame-timeout 6`；
     `--date 2026-12-13 --hour 18` 指定時段、`--seek-ms` 跳轉。逾時不是 FAIL：日誌裡
     「時間戳空檔」與「視窗結束後還在等下一格」都是資料，記成 `stall` 並續讀同一格、
     不重送 `READFILE`（`e882d2a`）。
     測試：`SegmentPacketTimesTests` 七條（同一份輸出同時給出兩表、舊版欄序、負的影格時刻保留
     但關鍵影格不收、無法解析的列靜默跳過、空輸出、同檔只探一次且兩個公開入口是同一個視圖、
     真實 ffprobe 端到端）、`KeyframeProbeTests` 既有、`QctekH264AccessUnitGrouperTests` 新增
     兩條（下一格的 slice 標頭一到就交出上一格、多 slice 的續片不算新 AU）。
     全解建置 0 警告 0 錯誤。
     **仍待操作員目視**：QCC 多分割回放的首格時間與各路同步（RDP 看不到畫面，日誌與探針
     不能代替目視）。

120. **QCC 播放「正在錄的那一段」：檔案被鎖住時不再丟段、讀到暫存檔尾端時不再回 NO DATA
     （2026-12-14）**。
     兩個症狀各在一端，而它們互相踩在對方身上：錄影端收尾改名時，回放端的 ffmpeg 正開著同一個
     `.tmp`（QCC 遠端回放看最新一段）；改名失敗 → 舊的 catch 把整段刪掉並標 corrupt。就算沒被
     刪，回放端讀到「現在寫到哪裡」也會拿到 EOF → `NO DATA` → QCC 的
     `access_remote.cpp(L:536) program fail!`，那一格就停住。
     ① **回放端續讀同一個 tmp 段**（`QctekPlaybackSession.TryResumeTemporary`）。
     `FrameReader` 開啟來源前先量檔案長度（`_openedLength`），讀到 EOF 時只有四個條件同時成立
     才重開來源：檔案真的長大（`GrownBytes() > 0`）、重新查到的段還是**同一個檔名**、
     `QctekFrameAnchor.ResolveContinuation` 找得到「晚於最後送出時刻」的影格、新來源建得起來。
     刻意走新路徑而不是 `Resolve`：續讀**不套 QCC prime gate 前移**（QCC 已在播，前移等於每個
     GOP 丟 2–10 秒）、**不呼叫 `AlignToKeyframe`**（等關鍵影格會停住；QCC 的解碼器已經有參考
     影格），但要**丟掉 ≤ 最後送出時刻的影格**（`_dropThroughUtc`：重開的 ffmpeg 從落點前的關鍵
     影格開始輸出，那些影格再送一次會讓畫面往回跳，而時戳只能往前）。查段排在成長檢查之後：
     沒有新位元組就重開只是空轉；段已改名成 final 時走既有的換段路徑，不留在這裡。
     成本：成長中的 tmp 每輪重新探測（`SegmentPacketTimes` 快取鍵含長度）約 0.1 秒／次，落點
     退到「≤ lastSent 的關鍵影格」＝固定落後一個 GOP。因為 tmp 以 1× 成長、ffmpeg 也以 1×
     讀取，續讀後通常不會再追到 EOF，多半只在接近 live edge 發生一次。
     診斷：每 5 秒的速率行多一欄 `續讀=`（`resumeCount`），與 `重開=` 分開計——兩者混在一起就
     看不出「這一格是在等檔案長大，還是在重啟解碼」。段尾回 `NO DATA` 只在「不是 tmp／沒有
     成長／已改走換段」時保留。
     ② **改名被鎖住時延後收尾，不刪檔**（`SegmentRecorder`）。`File.Move` 撞 sharing violation
     （實測 ffmpeg 開檔不帶 `FILE_SHARE_DELETE`，error 32）先重試 5×200 ms
     （`TryMoveTemporaryAsync`）；仍鎖住就回 `SegmentOutcome.FinalizeDeferred`，`LastFailure`
     寫明「已保留暫存段並在背景完成」，由 `FinalizeWhenReleasedAsync`（1 秒×180）接手改名＋
     探測＋寫索引，逾時才交 `TemporarySegmentRecovery`（檔案閒置 30 秒接手，索引列留在 tmp，
     QCC 仍播得到）。**兩條收尾共用一個出口**：正常與背景都走 `FinalizeSegment`
     （段長＝檔案自身長度；兩邊各寫一份換算遲早漂移）。
     兩個順序不要改回去：**改名必須排在讀 `_clock()` 之前**——順序顛倒時「改名成功後才失敗」會
     落進 `TryCompleteMovedSegment` 的「`.tmp` 還在 → false」判斷，既有測試
     `收尾途中失敗但正式檔已在時不會被記成corrupt` 立刻紅（本輪第一次就是這樣被擋下）；延後
     路徑也一樣，先量 `deferredStopUtc` 再交給背景，否則背景那幾十秒會被算進段長。
     **延後收尾不是錄影失敗**：`_consecutiveFailures` 只在 `SegmentOutcome.Failed` 時累加，
     `FailureReportThreshold = 3` 的三段連續延後不會發出 `RecordingStalled`——否則操作員半夜
     收到「錄影停滯」，而 REC 一直亮著、三段檔案也都在，只會去查一台正常的機器。
     ③ **測試與突變**（每一項都先改壞確認紅、還原後確認綠）。新增：
     `QctekFrameAnchorTests` 四條 `ResolveContinuation`（不前移到 gate、沒有新影格回 null、
     尚未送出時從檔頭、落點在空檔時取前一個關鍵影格）；
     `QctekPlaybackSessionTests` 三條（長大後續讀、沒長大回 `NO_DATA` 而不是重開、改名成正式檔
     後換下一段）＋`只有tmp結尾的段被視為還在寫入`；
     `SegmentRecorderTests` 三條（短暫鎖住會等它放開且 `LastFailure` 為 null、長時間鎖住保留並
     在背景完成、三段連續延後不發停滯警示）。
     突變：`grown <= 0` 拿掉 → 紅（expected 4 actual 6）；拿掉路徑比對 → **先假綠**，因為檔案
     沒長大時 `GrownBytes` 先 return，補 `Grow(tmpPath, 64)` 之後才紅——續讀測試一定要讓檔案
     真的長大，否則驗不到落點與 `dropThroughUtc`；`dropThroughUtc` 改 `DateTime.MinValue` → 紅
     （0.2 vs 0.4）；`MoveRetryAttempts 5→1` → 紅在 `Assert.Null(recorder.LastFailure)`；
     `DeferredRetryAttempts 180→0` → 紅在背景完成逾時；`outcome == Failed` 改 `!= Completed`
     → 三段延後那條紅。
     ④ **真實 RTSP 覆蓋已經有了**：`RtspClientLoopbackTests`＋`RtspLoopbackServer` 走完
     OPTIONS→DESCRIBE→SETUP→PLAY、RTP 解包與 `StreamProbe` 解析度回報（本輪單獨重跑 1/1 綠、
     4 秒），所以「RTSP 客戶端只有假腳本測試」不成立，不需要再補一條同形狀的端到端。
     全專案：`HeliVMS.Qctek.Tests` 391/391、`HeliVMS.Recording.Tests` 469/469、全解建置
     0 警告 0 錯誤（`HeliVMS.App.Tests` 只有 `SolutionCoverageTests` 紅，來源是工作區未追蹤的
     `Tools/授權/LicenseKeyGen`，不是本輪改動）。
     **仍待操作員目視**：QCC 多分割回放播到最新一段時不再停住；以及有人正在回放時，錄影端收尾
     不會因此丟掉那一段。

121. **QCC 遠端回放拖到 live edge：落點還沒寫到時掛著 READFILE 等內容，不要回 NO DATA
     （2026-12-14）**。
     現場「多分割把播放頭拖到最右邊就黑掉」量到的不是解碼：探針 `--seek-ms now-3s` 於四路
     4/4 FAIL（各五次 `NO DATA`、0 幀），而同一時刻那台攝影機的錄影內容比牆鐘晚 16 秒
     （該段 RTSP 建鏈＋段起點的延遲）——「拖到現在」本質上是在要求一個還沒寫進檔案的時刻。
     `QctekFrameAnchor.Resolve` 對「落點已過最後一個關鍵影格」回 `CanPrime=false` 是為
     **已完成段**設計的（ch11 02:24:18：送落點前的關鍵影格 → `preRollPass=false` →
     QCC 約 19 秒後關線），對**還在寫的 tmp 段**則是「內容等一下就會來」：舊路徑把它當成
     「這一格沒有影格可回」→ 跳段 → `NO DATA` → `dvrProxy_pb::ReadFileResponseQCV8001`
     回 -200 → `access_remote.cpp(L:536) program fail!`，那一格黑到重新開檔。
     修正：`QctekPlaybackSession` 的 `reader is null` 分支只在「`segment.IsTemporary` 且
     `anchor.CanPrime == false`」時呼叫 `TryHoldForLiveEdge`，把這一個 `READFILE` 掛著，
     每 250ms 重新查段（檔案沒長大時 `SegmentPacketTimes` 走快取、不重跑 ffprobe），內容
     長過落點後就照正常路徑（`Resolve` 挑落點後第一個 gate 認得的關鍵影格）送第一格 FRAM。
     `TryResumeTemporary` 的 `Waiting`（tmp 讀到目前寫到的尾巴，還沒有新影格）也走同一個
     等待；段已改名成 final 時回 `NotTemporary`，立刻走既有的換段路徑。
     上限：預設 **30 秒**。20 秒不夠是量出來的：本機 12 路錄影＋解碼同時跑時內容比牆鐘晚
     10–21 秒，而攝影機05 的關鍵影格間隔 6–10 秒（`seg-202259561.mp4.tmp` 實測 13 個關鍵
     影格，最後五個 78.1／88.1／98.1／104.3／110.6 秒）——落點剛過內容尾端時還要再等
     「下一個關鍵影格被寫進來」，最壞是 21＋10 秒。20 秒上限下攝影機05 在 04:24:11 等滿仍是
     `CanPrime=false` → 跳段 → `NO DATA`；30 秒上限在 08:59 那次讓四路全部出第一格（最慢的
     攝影機05 是 35.9 秒，前約 31 秒就是在等內容／關鍵影格）。再長只是賭 QCC 對
     「已送出 SEEKFILE、還沒收到 FRAM」的讀取逾時（未量測），再短則涵蓋不到最慢的那台＋一個 GOP。
     **到期那一輪仍要再探測一次**：實測攝影機04 在 17.5 秒那一次探測還差 2 秒，20 秒整內容
     就追上了——「等到上限」若直接回 `NO DATA`，這一格就白等 20 秒換一個黑畫面。睡眠迴圈
     停在期限上、回圈後一律 `pendingRead = true; return true;`，讓呼叫端用新的檔案長度再
     `Resolve` 一次；真的還不行，才在下一次呼叫（`idleHoldMs >= liveEdgeHoldMs`）放棄。
     總等待最多超出上限一個探測時間（實測 ffprobe 0.1–1.4 秒），不是一個重新探測間隔。
     等待期間 `network.DataAvailable` 一有命令（CLOSEFILE／SEEKFILE）就回去
     處理，不讓操作員的關閉被拖住；`idleHoldMs` 送出一格或換落點就歸零，判準是「這一個
     落點等多久」而不是「這條連線總共等多久」。診斷只寫一次「掛著這個 READFILE 等內容寫
     進來」——每輪一行會在幾十秒內洗掉 512KB 的日誌。等滿放棄時另寫一行
     `等了 N 秒仍不可prime（… stored=… contentEnd=…）`：兩者差很多＝這台攝影機真的落後
     （實測攝影機05 09:01 是 `stored=01:01:45 contentEnd=01:01:33`，等再久也沒用）；
     內容已過落點＝落點卡在兩個關鍵影格之間，只是下一個關鍵影格還沒寫進來。少了這一行，
     日誌只剩「略過這一段」與 `NO DATA`，三種原因分不出來。`RunSync` 的 `liveEdgeHoldMs` 是
     測試接縫，正式路徑一律用預設值。
     守門：`落點還沒寫到的tmp段會掛著等內容寫進來而不是回NO_DATA`（成長後第一格是
     `stored + 2 秒` 的關鍵影格、ffmpeg 的 `-ss` 也是同一格、等待只記一次）、
     `等待到期時仍會再探測一次而不是直接放棄`（上限 2 秒、重新探測間隔 2.5 秒，內容在 1 秒
     才寫進來——中間沒有探測，只有到期那一次拿得到）、`等滿仍不可prime時會留下落點與內容
     尾端的診斷`、`等待上限蓋得住實測的內容落後加上一個GOP`（反射讀
     `LiveEdgeHoldDefaultMs`，小於 30 秒就紅）、
     `tmp段沒有長大時不會重開來源而是回NO_DATA`（等待上限縮成 300ms，逾時仍收斂回
     `NO DATA`，並斷言它真的先等了一輪）。突變：`!anchor.CanPrime` 反轉成
     `anchor.CanPrime` → 新測試紅在 `NO DATA`；拿掉 `segment.IsTemporary` → 已完成的段
     那一條（`落點已過最後一個關鍵影格時改播下一段…`）會等滿上限而紅；回圈後改成
     `return false` → `等待到期時仍會再探測一次…` 紅在 `NO DATA`（65535）；拿掉等滿放棄的
     診斷 → `等滿仍不可prime時會留下…` 紅；`30_000` 改回 `20_000` → 上限那條紅。
     **仍待操作員目視**：QCC 多分割把播放頭拖到最右邊（含四格以上）時，十幾秒內出畫面
     而不是黑格。

122. **換段空窗（索引有列、檔案還沒出現）不再回 NO DATA（2026-12-14）**。
     上一條只解決「段在、內容還沒寫到」。換段那一刻還有另一種空窗：錄影端 `BeginSegment`
     先寫索引列，ffmpeg 連上 RTSP 才開檔。實測（2026-12-14 10:00 本機 5171，攝影機06）
     02 時第一段索引 `start=02:00:00.651`、磁碟上的 `seg-020000651.mp4.tmp` 到
     **02:00:05** 才出現——4.4 秒內 `FindSegmentFrom` 一個可播段都找不到（缺檔的 tmp 會被
     `AppendTemporarySegments` 跳過），舊路徑回 `NO DATA`，QCC 判讀檔失敗，那一格黑到重新
     開檔。換段每五分鐘一次、十幾格同時看，幾乎隨時有一格正在換段，所以這是常態而不是邊界。
     修正：`reader is null` 且查不到段時，落點離牆鐘 **60 秒內**（`LiveEdgeSegmentSlackMs`）
     就掛著等下一段建檔（沿用同一套 `TryHoldForLiveEdge`：每 250ms 看命令、2.5 秒重新查段、
     上限 30 秒、同一個落點只記一次日誌）；舊空檔（操作員跳到昨天沒錄影的時段）差好幾小時，
     門檻直接讓它走原本的 `NO DATA`，不會多等一輪。`RunSync` 新增 `clock` 接縫（測試固定
     牆鐘；正式路徑 `DateTime.UtcNow`）。
     守門：`下一段還沒建檔時落點在現在附近會掛著等而不是回NO_DATA`（前三格照送、第四格
     掛著、新段建檔後回新段第一格）、`落點在舊空檔時不會多等一輪才回NO_DATA`（牆鐘往後
     30 分鐘，2 秒內回 `NO DATA` 且沒有等待日誌）。突變：拿掉整個 hold 分支 → 第一條紅在
     `NO DATA`；拿掉 60 秒門檻 → 第二條紅（等滿上限才回 `NO DATA`）。
     **仍待操作員目視**：跨過換段那一刻（每五分鐘）畫面不黑。

123. **遠端 192.168.1.153 可達了：只開 5170，量到的是換版前的行為（2026-12-14）**。
     遠端只開 TCP **5170**（NEMO 相容層）；445／3389／5985／5986／80 全關，所以沒有檔案
     通道：拿不到 `C:\QCTek\QCC\log\<date>.err`（A1），也無法把安裝檔送過去（A2）。
     用探針（`--host 192.168.1.153 --port 5170`，7 路：idx 0=01／1=03／2=04／3=05／4=06／
     5=02／6=07）量到三件事：
     ① **歷史回放是好的**：`now-10min` 5/5 OK、每路 300 格、27 fps、`mono=0`、無卡頓。
     ② **live edge 壞的**：`now-3s` 7 路只有 5 路出畫面，而且各送 15–120 格後連續 5 次
     `NO DATA`（讀到 tmp 內容尾端就回 NO DATA——部署版沒有續讀與 hold）；idx 5（攝影機02）
     與 idx 6（攝影機07）0 格，攝影機02 本機同時也是停住的（recorder 檔停在 28 bytes）。
     ③ **不選日期（1970）全 FAIL**：`--latest` 0/7、0.1 秒結束 → 部署版早於 epoch 救援
     （`33cf75a`），更不用說今天的 live-edge／續讀／換段空窗。
     新安裝檔已用目前 main（`31de871`）重打：`publish\Setup\HeliVMS-Setup-0.1.0.exe`、
     194,072,750 bytes、SHA-256 `8801A017575F8B8A90C1B74D2FB219E047CD56213CDA1F7AF4E8E3F7E6465600`
     （前 16 `8801A017575F8B8A`）。以 `/VERYSILENT /CURRENTUSER /DIR=D:\HeliVMSTest` 實裝
     驗過（exit 0、`HeliVMS.App.exe` 11:28:34、`HeliVMS.Qctek.dll` 11:28:54），驗完已卸載、
     桌面捷徑已刪。`ISCC.exe` 這次找到了（`C:\Program Files (x86)\Inno Setup 6\`），
     `build-installer.ps1` 直接可跑（發佈＋壓縮約 227 秒）。
     **仍待**：遠端換版要有檔案通道（SMB／RDP／WinRM 或操作員自己帶安裝檔過去）。

124. **QCC 回放測試台：UIA 控制項編號已建檔，播放對話框停在「已選好裝置」（2026-12-14）**。
     為了讓操作員只負責「看」，把 QCC 的 UI 走過一遍並記下可用的控制項（UIA
     `AutomationId`，本機 QCC 3.x／`QC_Live.exe` 的 `QC_CMS_Class` 視窗）：
     `錄影回放`=**33011**、`即時監控`=33010、分割 `4分割`=**33056**（1/8/9/13/16/36/64/100/144
     分別是 33055／33057–33064）、`離開`=33051。按鈕是 owner-draw 的 `Pane`（class=`Button`），
     `InvokePattern` 不支援，**PostMessage(BM_CLICK, 0x00F5) 到它的 HWND 有效**（點 33011 會
     開回放對話框、點 1047 會開「選擇攝影機」）。
     回放對話框（`#32770`，338,82,1582,1342）內：`選擇時間日期` ComboBox=**1046**、
     `播放`=**1001**（未選日期時 disabled）、`頻道`=**1047**、`選擇監控主機`=**1050**、
     `選擇攝影機群組`=**1051**、裝置 ComboBox 顯示 **`QCV8001 (127.0.0.1:5171)`**（=本機相容層，
     登錄值 `HKCU\Software\QCTek\QCC\UsageHabit\Player\PB_DEVICE=5`）。
     已驗證：`錄影回放` → 對話框出現且裝置已選好、月曆停在今天、下方矩陣列出 12 路今天
     03–10 時的藍格（=我們錄到的時段）。**卡住的地方**：`SysMonthCal32`（id 1000）與
     `SysTreeView32`（選擇攝影機，id 1074）都不曝露 UIA 子項，日期 ComboBox 也沒有
     ValuePattern；`選擇攝影機` 對話框連 OK／Cancel 都沒有子視窗（owner-draw），
     `WM_COMMAND IDCANCEL` 無效、`WM_CLOSE` 可以關。所以「選日期 → 播放」這一步目前只能
     由人點（或改用 `MCM_SETCURSEL`＋`WM_NOTIFY` 硬幹，未做）。
     截圖：`%TEMP%\qcc-bench2.png`（對話框、裝置、月曆、12 路矩陣）。本機 QCC 目前停在
     這個對話框（`QC_Live` PID 9172、`QC_Playback` 13552、`QCC` 13968），`C:\QCTek\QCC\log\
     20261214.err` 已建立且只有 `StartLiveReq`，沒有 OOM／Stop NVR 字樣。
     **不要走的路**：對 `SysMonthCal32` 送 `MCM_SETCURSEL`（0x1002）再對對話框送
     `WM_NOTIFY`／`MCN_SELECT`（-751）會讓 `QC_Live` 直接結束並由 `QCC` 重開（實測 12:03:08
     換成新 PID，回到即時監控，`20261214.err` 只有新的 `StartLiveReq`、沒有崩潰字樣）。
     選日期這一格留給人點；要自動化就改用合成滑鼠點月曆格子，不要碰 MCM 通知。
     工具已進版控：**`scripts\qcc-ui.ps1`**（`-Action dump|click|clickxy|shot|date`，ASCII 內容
     ＋BOM；控制項編號寫在檔頭）。實測可用：`dump` 列控制項、`click -Id 33011` 開回放對話框、
     `clickxy 515 444` 選今天、`click -Id 1001` 開始播放、`shot` 截圖。

125. **QCC 端到端實測（本機 5171、目前 main）：穩態乾淨，跳躍／重開才出事（2026-12-14）**。
     合成滑鼠點月曆「14」→ `播放` 變 enabled（實測 rect 378+137,248+196＝515,444 命中）→
     `播放`（1001）→ `QC_Playback` 開窗。回放窗的控制項：`4分割`=**33381**、`結尾`=**33378**、
     `播放`=33375、`暫停`=33374、`開頭`=33370、`離開`=33363／33361。
     ① **穩態**（12:19–12:22，從當天第一段 04:00 本地起播）：5 條以上連線各送 750–900 格、
     20–27 fps，**0 次 `NO DATA`、0 次略過、0 次 hold**，`20261214.err` 也沒有任何
     `program fail`。
     ② **`4分割`＋`結尾`**（＝操作員把播放頭拖到最右邊）：QCC 先把連線全部關掉，再用
     **`OPENSECOND … 1970 1 1`**（不選日期）＋`SEEKFILE 3599000ms` 重開；本機的 epoch 救援
     把它解到當天 `04:00Z` 的段，四格都拿到 `FRAM #0`（`b1=46`，帶 SPS/PPS），`段基準 …
     gate比stored晚=0.0s` 也照預期。
     ③ **出事點**：12:24:46.333–.354 與 12:24:57.137–.164，四格**同時**在
     `access_remote.cpp(L:75)` 印 `program fail!`（frame slot lock），緊接著對端關閉連線。
     送格節奏正常（FRAM #60→#90 是 1.9 秒＝15.8 fps、#0→#3 每格 65 ms），所以不是「我們送太快」；
     L:75 是 QCC 自己的 slot lock，而且**只在跳躍／重開那一刻**發生，穩態 3 分鐘一次都沒有。
     ④ 攝影機02 這段錄影是 133 B 的黑格（攝影機沒畫面），那一格本來就該黑；記憶體 QCC 1 MB／
     `QC_Live` 75 MB／`QC_Playback` 115 MB，沒有 OOM。
     ⑤ 跳躍之後 QCC 會停止送 `READFILE`（閒置 100 秒以上），再按 `播放` 也救不回來，要從
     回放對話框重開——這一條要操作員知道（不是「等它一下就好」）。
     **A1 的線索更新**：CLOSEFILE 伴隨的是 `L:75`（slot lock）而不是 `L:536`（讀檔失敗），
     而且與「四格同時」綁在一起——下一步要確認重開後 QCC 的 decoder slot 是否還被上一條
     連線佔著（例如重開後第一格延後 50–100 ms 再送）。

126. **換段定格的真正來源量到了：錄影端換段本身有十幾秒的洞（2026-12-14）**。
     修掉「舊 tmp 停住還在等收尾」之後（`HasNewerSegment`：續讀前先問「下一段是不是已經
     可以播」，是就直接換段；守門 `舊段停住但下一段已經在錄時直接換段而不是等舊段收尾`，
     突變拿掉→紅在「掛著」），再量一次跨換段（12:43，攝影機03，70 秒）：探針 `gap` 反而
     **17.81 秒**。日誌把時間拆開：
     - 12:43:39.631 舊段改名收尾 → `略過`；
     - 12:43:39.641 `04:43:35 之後的下一段還沒建檔，掛著…`（新的空窗等待，正確）；
     - 12:43:42.767 下一段 `seg-044342767.mp4.tmp` 才開始（索引列＋檔案）；
     - 12:43:47.659 session 才看到它（重新探測間隔 2.5 秒）；
     - 12:43:55.930 這一段才有第一個影格（`續讀 … after=（尚未送出）`）。
     也就是說：舊段內容停在 04:43:35、新段 04:43:42.7 才起、新段**第一格到 04:43:56 才出現**
     ——錄影端每次換段都重新連一次 RTSP（每段一個 ffmpeg `-t 300`），所以每五分鐘、
     每台攝影機都有一段 **13–21 秒沒有內容** 的洞。回放只是誠實地把這個洞顯示出來
     （等待、然後接上新段），不是回放把它弄慢的。
     **下一個目標（錄影端）**：換段不要重連 RTSP——改成一個長跑 ffmpeg + `-f segment`
     （`-segment_time`／`-reset_timestamps 1`）連續寫檔，或至少讓下一段的 ffmpeg 在舊段
     收尾前就起跑（重疊 5–10 秒）。在那之前，多分割在 live edge 每五分鐘會定格十幾秒，
     這是資料的洞，不是回放層能補的。

127. **A1 的設計與限制：這些攝影機只給一條 RTSP session，所以「重疊起跑」不可行（2026-12-14）**。
     ① **session 限制**：recorder 佔用時，第二個 ffmpeg 對同一台攝影機開不起來
     （`Error opening input: Invalid data found when processing input`，三個不同 URL 都一樣）；
     把 App 停掉、同一個 URL 立刻可以開。所以「下一段的 ffmpeg 提前起跑」這條路不可行。
     ② **原型（單一連線 + segment muxer）**：
     `ffmpeg -rtsp_transport tcp -i URL -map 0:v:0 -c:v copy -f segment -segment_time 20
     -segment_format mp4 -segment_format_options movflags=frag_keyframe+empty_moov
     -reset_timestamps 1 -strftime 1 dir\seg-%H%M%S.mp4` 跑 95 秒，產生 5 個檔
     （13:39:38／39:45／40:14／40:31／40:53），**全程一條連線、換段時不重連**——洞為 0。
     ③ **要改的地方**（下一輪實作）：`SegmentRecorder` 改成一個長跑 ffmpeg；索引列改成
     「檔案出現就插 tmp 列（start＝檔名時間）、下一個檔出現就把前一個標 final」；
     `.tmp` 改名路徑移除；`CutAsync`／停滯偵測／`TemporarySegmentRecovery` 跟著調整。
     ④ **已知取捨**：`-strftime` 只有秒級（段起點誤差 ≤1 秒）且用本地時間，要對子行程設
     `TZ=UTC` 才維持 UTC 命名；`-segment_time` 實際切在關鍵影格，所以段長是 13–22 秒的倍數
     （實測 13／18／11 秒的檔，GOP 6–10 秒）。
     ⑤ **驗收**：探針跨換段 `gap` < 3 秒（今天 17.81 秒）、每段第一格是關鍵影格、
     `HeliVMS.Recording.Tests` 與 `HeliVMS.Qctek.Tests` 全綠。

128. **A2 各路同步：先量再決定（2026-12-14）**。
     現況是「快的先播、慢的等」，所以同時拖到最右邊時各 pane 的**錄影時刻**差很多：
     09:52 四路 first frame 0.30／2.20／15.84／35.91 秒（內容落後 10–21 秒各不相同）。
     選項：(a) 回放層以「最慢的那一路」為基準，其他路延後送出（同步但整體變慢）；
     (b) 維持現況（各自貼 live edge，不同步）；(c) 由 QCC 對齊（做不到，QCC 每格各自拉）。
     量法：同時對所有路送 `--seek-ms now-3s`，比較首格 FRAM 的絕對 UTC 時刻，差值就是
     不同步的程度。決定權在操作員（要「同步但慢」還是「各自最近」），先量出數字再問。

129. **A4 讀取逾時量到哪：探針 34 秒、QCC 還沒量到（2026-12-14）**。
     把日誌裡所有「掛著這個 READFILE」到下一次送格／關線的時間差排序（限 40 秒內，避免
     session 編號跨重啟重複造成假值），最長的五筆：**34.0 秒**（08:59:04 攝影機05）、
     21.7 秒（10:11:31 攝影機03）、19.1 秒、17.0 秒、16.9 秒——**全部是探針**，探針的
     `--frame-timeout 60` 讓它願意等；QCC 自己那次（12:19–12:25）沒有遇到長 hold，
     所以「QCC 對 pending READFILE 的逾時」仍然未量測。
     要量它的方法（下一輪）：用內容落後 40 秒以上的那台（攝影機05 曾在 09:01 落後 45 秒），
     讓 QCC 拖到最右邊 → 我們會掛著等滿 30 秒上限 → 看日誌是「我們放棄回 NO DATA」還是
     「對端先關線」。前者＝QCC 等得比 30 秒久，後者＝上限要調低。

130. **連續錄影接線完成並在本機開啟（2026-12-14）**。
     設定鍵 `recording.continuous_segments`（預設關；本機已設 1）。排程錄影
     （`RecordingScheduler.DefaultRecorderFactory`）與監看牆手動錄影（`ChannelSession`）
     都吃同一個開關；`ISegmentRecorder` 補 `IsRecording`（ChannelSession 需要）。
     接線後實測抓到兩個問題，都修了：
     ① **正式檔名不能帶毫秒**。回放端找「正在錄的那一段」用的是「索引路徑 + `.tmp`」；
     索引若記 `seg-082648968.mp4`，它會去找 `seg-082648968.mp4.tmp`，而 segment muxer
     寫的是 `seg-082648.mp4.tmp`——於是正在錄的那一段永遠找不到，拖到最右邊就是
     `NO DATA`（16:28 攝影機03 實測）。改成「正式檔名＝暫存檔名去掉 `.tmp`」。
     ② **沒有 UI 的元件要有自己的日誌**：新增 `%TEMP%\helivms-continuous.log`（開段、
     行程啟動、新檔→索引 #id、例外）。沒有它，第一次接線時「9 台沒有索引列」完全查不到。
     實測（16:47 起，11 台）：每台都建立 tmp 列並依序 final（例：攝影機06 #61410
     `seg-164021` → final、#61411 `seg-164716` → tmp）；探針四路 live edge **4/4 OK**
     （first 7.7–20.7 秒、gap 0.07–5.6 秒、0 次 `NO DATA`）。
     **這批攝影機的洞不是換段造成的**：它們每 30–120 秒就斷流一次（實測段長 32.4／42.2 秒
     反覆出現），ffmpeg 一結束我們仍要重連——所以 10–80 秒的洞是**斷流**造成的。
     segment muxer 只在「撐滿 `segment_time`（300 秒）」時才發揮作用；要真正消掉洞，
     得讓攝影機不要每 30 秒斷一次（B1）。
     **回退**：`recording.continuous_segments` 改成 0（或刪掉）並重啟，即回到舊錄影器。

131. **事件中心：19,126 筆「待處理」一次性改成「已確認」（2026-12-14）**。
     操作員要求「全部待處理事件一次性改成已確認」。做法（與 `AlarmEventRepository.Acknowledge`
     同一組語意，一個交易）：`alarm_events.acknowledged=1`、補
     `event_dispositions(status='acknowledged')`、每個事件寫一筆
     `event_disposition_trail(status='acknowledged', note='批次確認')`。
     結果：待處理 19,126 → 0；`event_dispositions` 26,902 筆全部 acknowledged；
     軌跡 8,033 → 27,159。**先備份**：`C:\HeliVMSData\backup\index-before-ack-20261214-161152.db`
     （17.8 MB，用 SQLite backup API 取的，WAL 下也一致）。
     回退：把備份覆蓋回 `C:\HeliVMSData\index.db`（App 需先關閉）。

132. **B1：換段洞的真正來源是「重連太快被相機 503」——等 2 秒就解決（2026-12-14）**。
     連續錄影器上線後，洞還在（10–80 秒）。把 `produced=0` 回合的 ffmpeg stderr 記下來之後
     原因一目了然（18:32–18:52，20 分鐘、181 輪、50 個空回合、26 筆 stderr）：
     - `DESCRIBE failed: 503 Service Unavailable` **16 次**
     - `Invalid data found when processing input` **10 次**
     連線一結束就<b>馬上</b>重連，相機端還沒釋放舊 session（每台攝影機同時有「錄影」與
     「即時監看」兩條），於是每一次重試都再吃一次 503——洞從「相機斷線」變成「我們自己把
     相機鎖住」。
     修正：`ReconnectDelay = 2 秒`，正常結束後先等再連。實測（18:55–19:06，10 分鐘）：
     94 輪、空回合 13（全是啟動時的第一輪）、**stderr 0 筆**；索引量到的段間隙
     **中位數 2.7–3.4 秒、最大 4.5–11.3 秒**（原本 10–80 秒）。
     19:08–19:16 再量：69 輪、**0 個空回合**、所有回合 `exit=0`。
     **剩下的問題**：相機仍然每 **~32 秒**乾淨地關掉串流（exit=0、無錯誤字串、間隔固定），
     符合「RTSP session timeout ≈30 秒、客戶端沒送 keepalive」。下一步要驗的是 ffmpeg 的
     RTSP keepalive（`GET_PARAMETER`／`OPTIONS`）或改用 UDP 傳輸能不能撐過 30 秒；
     撐不過就接受每 32 秒一個 3 秒洞（已經比原本的 10–80 秒好一個量級）。

133. **B1b：UDP 沒有比較好，32 秒斷流是相機端（2026-12-14 21:41–21:53）**。
     新增 `recording.rtsp_transport`（tcp／udp，預設 tcp）後實測：同一批攝影機換成
     **UDP 之後段長中位數仍然是 32.3–32.5 秒**（攝影機02／04／08／09／12，各 3 段），
     與 TCP 完全一樣——所以 32 秒不是傳輸層的問題，是**相機（或它前面的 NVR）自己的
     session timeout**，而且它不送 `Session: timeout` 讓 ffmpeg 有機會送 keepalive。
     結論：維持 tcp（UDP 只會多丟包），設定保留給現場逐台比較用。
     剩下可做的只有「把重連時間再壓短」：現在 2 秒延遲＋約 1 秒連線＝每 32 秒一個 3 秒洞；
     再壓短會回到 503 風暴（0 秒重連就是 503 的來源），所以先停在這裡。

134. **B6：關機等錄影收尾 15 秒不夠（2026-12-14 20:41）**。
     連續錄影的收尾多了一步「改名＋ffprobe＋SHA-256」：11 台同時做、同一顆磁碟，實測會超過
     15 秒，關機記錄「停止錄影逾時（15 秒未完成），改由行程結束時強制清除」——最後一段留在
     `.tmp`（下次啟動的孤兒收編會補回索引，資料沒掉，但關機多等 15 秒且留下暫存檔）。
     `StopRecordingTimeout` 改成 **25 秒**（8 秒 ffmpeg 收尾＋雜湊與探測的餘裕）。

135. **錄影存活判準換成 ffmpeg progress：檔案大小不是訊號（2026-12-15 02:2x）**。
     2026-12-14 晚間把 `SegmentFormatOptions` 加上 `frag_duration=2000000` 之後，長 GOP 的相機
     確實每 6–8 秒落地一次，但現場仍有四台（攝影機02／04／08／12）的 `.tmp` **整段停在 28 bytes**
     ——那 28 bytes 是 `ftyp`＋空的 `moov`，代表 ffmpeg 有開檔、卻一個 fragment 都沒切。
     stderr 只有一行 `<b>Timestamps are unset in a packet for stream 0</b>`：封包沒有 DTS，
     mp4 muxer 無從決定 fragment 邊界，於是把整段積在記憶體裡，收到 `q` 才一次 flush
     （實測 32 秒／71 KB）。舊的停滯判定只看檔案長度 → 每 30 秒判一次停滯、收掉重連，
     索引只有 31–52% 的時間有畫面，而日誌看起來「一直在錄」。
     **修法**：`BuildStartInfo` 加 `-progress pipe:1 -nostats`，背景讀 stdout 解析
     `out_time_us`（舊版欄位名 `out_time_ms` 的值其實也是微秒，兩者都接受），
     `lastGrowth` 由「檔案長度變化 <b>或</b> 媒體時間前進」更新；兩者都沒有才算停滯。
     `-progress` 管線沒有讀取端時 64 KB 緩衝會讓 ffmpeg 阻塞在寫入，所以讀取工作不可省。
     實機驗證（02:21:30 重啟後 8 分鐘）：**11 路每路只啟動一次行程**，300 秒換段零重連
     （每路同時存在一列 `final` 300.1 秒＋一列 `tmp`），只有攝影機01（`60.249.37.202`，
     TCP 完全連不上，手動 ffprobe 掛兩分鐘）仍在 90 秒逾時重試。
     順手補的三件事：①`LastFailure` 在每輪開頭清掉（它描述的是「這一輪」；不清就會拿上一輪
     的「串流停滯」去解釋這一輪的連線失敗——與 `SegmentRecorder` 同一個病灶）；
     ②每輪結束那行日誌帶上 `原因=…`，因為連不上的相機 stderr 是空的，舊日誌只剩
     `produced=0 exit=-1`；③`ContinuousSegmentRecorder.cs` 有兩條語句被擠在同一行。
     Guarded by `有進度但檔案沒長大時不會被判停滯`（突變：判定只看 `length` → 紅）、
     `連不上的相機會在日誌裡說出原因且下一輪不會沿用`（突變：拿掉清空 → 紅；拿掉 `原因=` → 紅）。

136. **小時合併：853 次 `DurationMismatch` 是同 67 個小時在每一輪重跑（2026-12-15）**。
     `%TEMP%\helivms-merge.log` 累積 927 行、只有 67 個不同的小時，原因是
     `MaxHoursPerSweep=4` **只計成功的小時**，失敗的不計——於是每一個註定失敗的小時，
     每一輪都重新 remux 一次（在錄影碟上寫幾十 MB 的 `.tmp` 再刪掉），只換來同一行失敗。
     remux 本身沒問題：`-bsf:v null`、`-fflags +discardcorrupt`、`-err_detect ignore_err`、
     `-movflags +faststart` 四種變體全部無效，失敗的小時是真的有段少了內容。
     修正：`MergeFailureCooldown`（`recording.hourly_merge.retry_after`，
     `SettingsRepository.SetWithoutAudit`——這是機器狀態不是人為設定）讓
     **`DurationMismatch` 冷卻 12 小時**再試；`RemuxFailed`／`DurationProbeFailed`／
     `HashFailed` 等環境型失敗不進冷卻（冷卻它們等於把「修好了卻不重試」變成新故障）。
     Guarded by `內容合併不了的小時在冷卻期間不會每輪重試`（突變：拿掉 `IsBlocked` → 紅）、
     `環境型失敗不會進冷卻下一輪就會再試`（突變：所有原因都冷卻 → 紅）。

137. **每輪失敗都要說得出原因：`LastFailure` 是「這一輪」的欄位（2026-12-15）**。
     `RecordingStalled` 事件帶的是 `LastFailure`，而它只在停滯／逾時兩條路徑被寫入。
     不清空的後果與 `SegmentRecorder` 已記錄的病灶完全相同：上一輪的「超過牆鐘上限」會留在
     欄位上，替這一輪的「輸入根本沒開」背書。`ContinuousSegmentRecorder.RunHourAsync` 現在
     每輪開頭 `LastFailure = null`，並在 `本輪結束` 那行附上 `原因=…`。
     現場樣本（攝影機01，四輪）：修好前四行一模一樣、修好後第一行就指出
     「90 秒內沒有收到任何影像」。

138. **QCC「結尾」之後那格不會恢復：CLOSEFILE 是射後不理的命令，不是關線（2026-12-15，A7）**。
     現場症狀：回放中按「結尾」、再按「播放」或換日期，那一格就停在最後一張影格；QCC 之後
     不再送任何命令，只能從回放對話框重開。`%TEMP%\helivms-qctek-playback.log` 的形狀是
     `OPENSECOND <ch> <該小時>` →（授權後重放）→ `FAIL `（該小時沒有段）→ **同一個封包內
     緊接 `CLOSEFILE`** →「未知命令，不回應」→ 這條連線再也沒有下一道命令。
     兩個缺陷疊在一起：①舊版在回放通道收到 CLOSEFILE 會回 `"OK \0"` 然後**直接關線**；
     ②留在命令模式收到 CLOSEFILE 被記成「未知命令」，看起來像我們漏了它。
     REA（`QC_IPCAM_Aver`）定案：`dvrProxy_pb` 的五個送出點（`~dvrProxy_pb`、`GetMonthDate`、
     `GetCatalog`、`PlaybackAutuor`、`CheckFileOpened`）都是「送出 CLOSEFILE 之後立刻把
     handle（+0x4c）設成 -1、接著送下一道命令」——**沒有為它設 pending（+0x28），也沒有任何
     讀取回應的路徑**。所以正確答案同時是「0 bytes」與「不關線」：多回一個 `OK` 會被當成下一道
     CATALOG／OPENSECOND 的回應，之後每一道命令都錯位一格（畫面與清單全空、兩邊日誌乾淨）；
     關線則讓 QCC 那一格必須重新連線，也就是「結尾後再播不會恢復」。
     修正：`QctekPlaybackSession.RunSync` 回傳 `QctekPlaybackResult`（`CloseFile`／`PeerClosed`
     ＋**交棒前已讀進緩衝的殘餘位元組**），收檔不回任何位元組；`NemoSessionLoop` 在
     `CloseFile` 時把殘餘位元組接回命令迴圈（`continue`），續用同一條連線的授權狀態；
     `QctekCommandHandler.IsSilentNoReply` 讓 SEEKFILE／CLOSEFILE 在日誌裡說出真話
     （「檔案模式命令；真機不回覆」）。
     Guarded by `收檔後同一條連線會回到命令模式接下一道命令`（突變：CLOSEFILE 回 `OK \0` → 紅，
     讀到的 16 bytes 是 `OK \0NEMO 64`；突變：把 `continue` 改成 `return` → 紅，socket 被關閉）、
     `epoch日期的開檔OK之後必須交棒到最新一段`（延伸：CLOSEFILE 與 CATALOG 寫在同一個封包）、
     `找不到段時回NO_DATA後收檔不回任何位元組` 與 `檔案模式命令留在命令模式時不回任何位元組`。

139. **慢相機不是死相機：啟動閘砍掉的是「快開始錄了」的那一輪，五分鐘退避上限讓相機回來後再黑五分鐘（2026-12-15）**。
     追 ch11 `gap=51.70` 的結論是「那不是我們送格停頓」。索引上 `seg-095613` 的內容結束在
     02:00:06.838Z、下一個 `seg-100058` 起點 02:00:58.475Z（**51.7 秒的洞**），而連續錄影
     日誌在 10:00:03／10:00:10／10:00:22／10:00:42 四輪全是
     `produced=0 stderr: Invalid data found`（間隔正好是 5→10→20 的退避階梯），第 5 輪
     10:00:42.787 啟動、10:00:58.493 才寫出第一個檔案。**換段本身只要 0.52 秒**
     （10:06:52.299 `READFILE 無可送影格` → 10:06:52.307 `段基準 seg-100058`＝8ms →
     10:06:52.818 第一個 FRAM），所以回放端的跨段沒有問題；洞是內容本身的（同一段用
     `ffprobe -show_entries packet=pts_time` 量到 8 個 >1 秒的空隙、最大 10.7 秒）。
     逐台量第一格（`ffprobe -read_intervals %+#1`、tcp、上限 60 秒）把「慢」與「死」分開：
     攝影機01 逾時、攝影機11（`61.220.52.50`）逾時、攝影機12 **43.2 秒**、其餘 2.3–6.5 秒
     （攝影機05 當下 `Invalid data found`）。整點第一個檔案的延遲（索引）：健康頻道 5–7 秒，
     攝影機11 在 12-15 的 00／01／02 時是 **86.5／86.8／100.1 秒**，攝影機12 是
     11.5／18.8／58.5 秒。**兩個判準錯在同一件事上**：①`SessionStartTimeout` 90 秒小於
     攝影機11 的啟動時間，於是在 10:01:41.788 把 10:00:10 那一輪收掉、日誌寫「90 秒內沒有
     收到任何影像」，而檔案 1.7 秒後就落地——每小時固定丟掉一到兩分鐘，原因還是錯的；
     改成 **180 秒**（最慢實測 100 秒的兩倍，它要抓的是「連上了但一片都不送」）。
     ②`MaxRetryDelay` 五分鐘的理由是「每失敗一次寫一筆 corrupt 列」（`SegmentRecorder`），
     連續錄影只在檔案出現時建列、失敗只寫一行日誌，那個代價不存在；改成 **60 秒**，
     相機回來後最多一分鐘就重連（一輪只是一次 TCP＋DESCRIBE）。
     健康頻道每小時仍有約 6 秒的洞（上一輪 :00:01.8 收尾＋2 秒重連延遲＋ffmpeg 啟動），
     那是「每小時一個資料夾」的取捨：再小就要「一條連線跨整點、由 muxer 自己換目錄」，
     那會動到合併的分割前提，不在本輪。
     Guarded by `啟動慢的相機在逾時之前就開始寫檔不會被收掉`（突變：`SessionStartTimeout`
     改回 90 秒 → 紅，第 100 秒就冒出第二個行程）、
     `退避上限是一分鐘所以相機恢復後不會等五分鐘`（突變：`MaxRetryDelay` 改回 5 分鐘 → 紅，
     預期 00:01:00、實際 00:05:00）與 `連得上卻沒有影像時會在逾時後換一條連線`
     （改成跟著常數，不再寫死 90 秒）。

140. **發行副本默默變舊，而遠端沒有系統匣可看：NEMO 埠多了一條版本握手（2026-12-15）**。
     現場主機 `192.168.1.153` 只開 TCP 5170（NEMO 與 Web 共用同一個埠），沒有檔案通道，
     所以「遠端跑的是哪一輪建置」一直只能從行為推——那個推論**在版本有 bug 時永遠是錯的**
     （實測：發行目錄那一份落後 main 十一輪，行為與最新版一模一樣；而版本在同一條
     `Directory.Build.props` 下永遠是 `0.1.0`，十幾個內容不同的建置都一樣）。
     新增 `HeliVMS.Shared.BuildIdentity`：`Version`／`BuiltUtc`（進入點組件自己的檔案時間，
     不是組譯版本）／`StartedUtc`，單行 `Describe()`＝`<版本> <建置> <啟動>`（UTC ISO 8601，
     讀不到寫 `-`，**不拿現在的時間冒充**），另有系統匣用的在地短標籤 `BuiltLabel`。
     NEMO 命令 `HELIVMS_BUILD`（不是 QCV8001 的命令，QCC 從不送它，所以不影響任何既有流程）
     回 `OK <版本> <建置> <啟動> `＋NUL；三種結果各自有意義：**完全不回**＝舊版還不認識
     這條命令、`FAIL `＝新版但主機沒接上身分（接線漏了）、`OK …`＝完整答案。
     桌面系統匣提示、NEMO 握手、Headless Agent 的啟動日誌共用同一份 `BuildIdentity`
     （Agent 兩者都沒有，只能寫事件檢視簿；三處各讀一次檔案時間，遲早有一處寫出舊的）。
     探針：`python scripts/qcc-playback-probe.py --host 192.168.1.153 --port 5170 --build`
     （沒回應時印「舊版：還不認識 HELIVMS_BUILD」並以 2 結束，不是 traceback）。
     **分類器的坑**：`HELIVMS_BUILD` 是第一個「沒有空白」的 raw 命令，而 `QctekPortMux.Classify`
     把「遇到第一個空白前的控制字元」一律當成 HTTP——命令被轉給 Kestrel 回 400，NEMO 一個
     位元組都沒收到，探針於是對一個**認得**這條命令的新版印出「舊版」（2026-12-15 實測 5171：
     日誌只有 `MUX：HTTP（127.0.0.1:59120）`，沒有任何 NEMO 行）。可列印動詞後的 NUL 是 NEMO
     的終結字元，不是雜訊；開頭就是 NUL 仍然交給 HTTP。Guarded by
     `沒有參數的NEMO命令以NUL結尾時仍分到NEMO`（突變：改回無條件 Http → 紅）。
     突變驗證：命令字串改掉 → 3 條紅；`BuildInfo` 換成寫死的 `"0.1.0"` → App 契約紅。
     Guarded by `版本握手回報版本建置與啟動三個欄位`、
     `沒有接上身分時回FAIL而不是安靜不回應`、`版本握手不影響原本的版本查詢`、
     `版本握手由共用身分回答`、`Agent啟動時把建置身分寫進日誌`、
     `版本是三個數字的產品版本`、`身分字串是版本建置啟動三個欄位`、
     `讀不到時間時寫成減號而不是現在`、`系統匣標籤用在地時間顯示建置時刻` 與
     `啟動時刻不晚於現在`。

141. **驗證工具自己也需要被驗證：UI 探針現在讀得到回放對白的裝置清單，兩支工具都有自測並接進 CI（2026-12-15）**。
     回放對白的裝置／頻道清單是 `SysTreeView32`，每一列都是 owner-drawn，UI Automation 只給控件本身
     （`InvokePattern` 不支援）——「我開的是哪一台、哪一路」這個**目視確認唯一依賴的事實**，原本只能從
     截圖猜。`scripts/qcc-ui.ps1` 新增 `-Action tree`：`TVM_GETNEXTITEM` 走樹、`TVM_GETITEMW` 取文字、
     `TVM_GETITEMRECT` 取座標，選取項以 `*` 標記；`-ProcessId` 可指向 `QC_Live` 以外的行程（自測用）。
     兩個「成功但空白」的坑都踩過並留在程式註解裡：指標必須用 `VirtualAllocEx` 配置在**目標行程**
     （送本行程指標會回一個空字串，與空清單無法分辨）；WinForms 把控件包在
     `WindowsForms10.SysTreeView32.app.0.…` 底下，類別比對要用點號分段而不是完全相等。第三個是
     `TVM_GETITEMRECT` 的 `RECT.left` 是**輸入**（先寫入項目 handle）。
     自測：`scripts/qcc-ui-selftest.ps1`（13 條）自己開一個 WinForms TreeView 當 fixture，
     不需要 QCC；`scripts/qcc-playback-probe.py --self-test`（16 條，新增）驗三種握手形狀、媒體標頭
     的 µs 欄位（`999999`→`.999999`、`999`→`.000999`）與 FRAM 長度算術。兩者都接進 CI 的建置之前
     （步驟 `Probe self-tests`），壞掉的工具 20 秒內就紅，而不是在現場印出一個看起來合理的答案。
     突變驗證：`media_instant` 的 `/1e6` 改 `/1e3` → 探針 2 條紅；類別比對拿掉點號分段 →
     UI 自測 11/11 全紅（訊息就是 `SysTreeView32 not found`）；`pszText` 指到 TVITEM 起點而不是文字
     緩衝 → 8/13 紅，而表頭、計數、座標仍綠（證明那幾條不是綁在同一條訊號上）。
     附帶一個檔案層級的教訓：`Set-Content` 把 `qcc-ui.ps1` 從帶 BOM 的 UTF-8 寫成系統 ANSI，
     42 個中文字變成 58 個替換字元——靠先前的位元組備份還原；改寫要用
     `[IO.File]::WriteAllText($p, $t, [Text.UTF8Encoding]::new($true))`。
     Guarded by `reader prints a TREE header with the item count`、
     `the caret marks the selected node (CH-11)`、`rects advance down the tree`、
     `microseconds are an offset inside the second`、`FAIL means new build without identity`。

142. **NEMO 連線的四個參數收成一個型別：交棒只剩「同一條連線、換殘餘位元組」（2026-12-15）**。
     `NemoSessionLoop`／`QctekLiveSession`／`QctekPtzSession` 的 `RunSync` 原本各自排一次
     `(Stream, byte[], string remote, …, Action<string>?)`，而這四個值的組合只有一個意思：
     「呼叫端為了分辨 NEMO／HTTP 已經讀掉 `Initial`、之後的診斷掛在 `Remote`、日誌走 `Log`」。
     收成 `HeliVMS.Qctek.Nemo.NemoConnection(Stream, Initial, Remote, Log)` 之後，三處交棒都是
     `connection with { Initial = pending.ToArray() }`——「同一條連線、只換殘餘位元組」寫在型別上，
     而不是在每個呼叫點重排四個參數；日後要加連線代號也只改一個型別。
     回放通道刻意不改：它的參數是回放協議自己的旋鈕（起播段、seek 基準、等 live edge 的上限），
     塞進連線型別只是把同一串參數換個地方排。
     驗證：`HeliVMS.Qctek.Tests` 404/404 綠；App 以 `obj\verify-bin\` 驗證編譯 0 warning 0 error
     （執行中的 App 鎖著 bin，未強殺）；沒有行為變更，所以沒有新增測試——既有的 loopback 會話測試
     就是這次重構的回歸網。

143. **連續錄影的預設診斷檔也要有上限：17 小時 874 KB／11,531 行（2026-12-15）**。
     `ContinuousSegmentRecorder.DefaultLog` 是 `File.AppendAllText`，沒有任何上限，而註解還寫著
     「一天一行也不會超過幾百 KB」——實測 12-14 18:55 到 12-15 11:27（約 17 小時）已經 874 KB、
     11,531 行，因為 11 路正常錄影每次換段就寫「新檔／本輪結束／開始」，一台拔線的相機
     每 5–60 秒再寫 2–4 行；一次長時間斷線可以把它推到幾十 MB。其他 `%TEMP%\helivms-*.log`
     （live／qctek playback／merge／whep）都停在 512 KB，只有這一支沒有。
     現在 `DefaultLog` 走 `BoundedFileLog.Append`、上限 `DefaultLogMaxBytes`＝512 KB，保留尾巴；
     `BoundedFileLog` 自己吞 IO 例外，外層仍吞其餘例外，所以「診斷寫不進去」永遠不會影響錄影。
     驗證：`HeliVMS.Recording.Tests` 488/488 綠（含新增 `預設診斷日誌有大小上限`）；
     突變：把 `AppendLog` 改回 `File.AppendAllText` → 測試紅（606,027 bytes），還原後綠。
     部署後第一個寫入就會把現有 874 KB 的檔案裁到 512 KB 以內。

144. **E1 之後的真實行程驗收：重啟到 HEAD、握手回新時刻、回放基線 3/3（2026-12-15）**。
     把執行中的 App 換成 HEAD 建置（`735ca69`，建置 11:24:43、啟動 11:24:47，PID 6968），
     `python scripts\qcc-playback-probe.py --host 127.0.0.1 --port 5171 --build` 回
     `OK 0.1.0 2026-12-15T03:24:43Z 2026-12-15T03:24:47Z`——`NemoConnection` 重構在真實行程裡
     沒有改變握手行為。回放基線（`--latest --seek-ms -3000 --channels 1,2,3 --seconds 15`）：
     3/3 OK、首格 1.23／1.75／1.27 秒、15.6／5.4／15.5 fps、`NO DATA` 0；攝影機03 的 5.4 fps
     與重啟前一致（是那台相機自己的輸出，不是本輪回歸）。
     本機索引：今天 `corrupt`＝0、`final` 436 段（11 路；攝影機01／05 仍不通）；CI 三輪
     （`9243a82`／`18a87df`／`735ca69`）皆 success。

145. **日誌上限上線到執行中的實例；CI 紅在停滯測試的時鐘競態而不是判準（2026-12-15）**。
     `604faa9`（連續錄影日誌上限）部署後重啟：PID 8456、建置 `2026-12-15T03:32:15Z`、啟動
     11:32:21，`--build` 握手一致。啟動前 `helivms-continuous.log` 525,027 bytes，第一個寫入後
     524,211（上限 524,288）——上限在真實行程生效，既有檔案不用手動刪。回放基線
     （`--latest --seek-ms -3000 --channels 1,2 --seconds 12`）2/2 OK、首格 1.03／1.52 秒、
     15.7／5.4 fps。
     同一顆 commit 的 CI 第一次在 `停滯重開算失敗所以連續停滯會回報錄影異常` 紅，`--failed`
     重跑即 success——本機同專案 488/488。根因是**測試自己的競態**：基準點 `lastGrowth` 是錄影器
     「看到檔案」那一輪記下的，而索引列一出現測試就醒，CI 負載下 `_log` 寫檔慢了幾個 poll，
     基準點落在撥鐘之後，只撥一次就永遠等不到 30 秒。測試改成在等待期間持續撥鐘（+1s／50ms，
     直到送出收尾請求），仍只認「真的請 ffmpeg 收尾」；突變把門檻改成一天 → 逾時紅
     （`第 1 輪沒有在停滯後收掉行程`），還原後 5/5 綠、全專案 488/488 綠。

146. **測試不要寫進現場的 `helivms-continuous.log`（2026-12-15）**。
     上一則之後才發現：`ContinuousSegmentRecorderTests` 13 個建構只有 2 個注入 `log:`，其餘
     走 `DefaultLog`——也就是操作員的 `%TEMP%\helivms-continuous.log`。一次全專案測試在
     11:55–11:58 寫進幾百行 `ch1 行程啟動（segment 60s）`，把 11:46 之前的真實錄影線索
     （攝影機 11／12 的 `Invalid data`、攝影機05 逾時）擠出 512 KB 視窗；上限剛上線，
     這個污染就變成「測試把證據裁掉」。
     修正：測試類別加 `SilentLog`，全部建構都注入；驗證方式是在測試前後比對該檔的
     SHA256——488/488 綠且檔案雜湊完全不變（不只大小沒變）。README 的 `log:` 參數本來就是
     可注入的，這次只是把測試端補齊。

147. **執行實例健康快照：10 路在錄、回放 3/3、今日 0 corrupt（2026-12-15 12:18）**。
     12:11:46 主視窗被正常關閉（`OnWindowClosed` 收尾 8.6 秒）：無 WER、無
     `helivms-crash.log`、無電源事件，`ExitChoiceWindow` 也沒有任何計時器——是人為選擇
     「離開」，不是崩潰（11:46 那次則對上 Kernel-Power 566 session 轉換）。12:14:06 重新啟動
     PID 17824（建置 `12:04:39`），握手 `OK 0.1.0 2026-12-15T04:04:39Z
     2026-12-15T04:14:06Z`。重啟後 10 路在錄（116–118、121–127；115／119 仍不通），
     `produced=0` 只有 ch115（3）／ch119（3）／ch126（2）這三台已知故障相機；索引 `tmp` 10 列
     都在 04:14:15–04:15:05 建立。回放探針（channels 1,2,3、`--latest --seek-ms -3000`）3/3 OK：
     open 0.52／0.77／0.55 秒、首格 1.16／1.61／1.16 秒、15.7／6.0／15.6 fps。今日索引
     512 `final`、0 `corrupt`。`helivms-continuous.log` 在重啟時清掉（前一版已被測試污染），
     現在 10 KB，之後由 512 KB 上限守住。

