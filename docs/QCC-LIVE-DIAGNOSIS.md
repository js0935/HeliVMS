# QCC live/playback 诊断（2026-11-12）

> 本輪由「QCC 連得上、設定查詢全通、但 live/playback 黑屏」出發，把 QCC 的
> live 客戶端**整個狀態機**從反編譯與**執行時觀察**兩端還原完畢。
> 伺服器端已被模擬客戶端端到端證明正常；等待操作員在 QCC 點擊 live view
> 觸發 live 通道，Frida hook 會記錄每一步。

## 1. QCC 的 live 客戶端在哪裡

**`QC_IPCAM_Aver.dll` 的 `dvrProxy_live` 類，運行在 `QC_Live.exe` 子進程**
（不是 QCC.exe 主進程——Frida 實測主進程沒載入這個 DLL）。

掃描 `C:\QCTek\QCC\bin_release`（ASCII 字串）：

| 檔案 | 命中字串 |
|---|---|
| QC_IPCAM_Aver.dll | QCTEK_RM、GET_LIVE_START、dvrProxy |
| QC_Server.dll | QCTEK_RM、GET_LIVE_START（伺服器端參照） |
| QC_Device_ID.dll | dvrProxy（基類） |
| QC_Network.dll | QCHTMLGET（HTTP 探測 UA） |

## 2. dvrProxy_live 的完整狀態機（反編譯還原）

```
dvrProxy_live 欄位：
  +0x10 網路層物件      +0x2c 授權狀態      +0x30 保存的授權狀態
  +0x34 讀法（0=raw、>0=NEMO框+長度）       +0x38 KEEP_CONNECT_SETTING(ks)
  +0x4c socket fd      +0x60 NVR旗標(type==2)  +0x78 激活旗標（keepalive 開關）

ProcessCallback(fd, type)——資料到達事件（QC_Client select → ClientCallback → 虛表[0]）：
  基類狀態 1   → GetVersion（CHECK_SERVER_VERSION）
  基類狀態 2   → GetConfig_QCV8001（QCTEK_RM 設定回應，ks+0x480d0 寫 "QCV8001"）
  基類狀態 4   → Authorization(fd, type)：
                   type!=2 → 關線報錯（QCV8001 一切走 type 2）
                   type==2 → this+0x34<1 用 raw Recv，否則 ReadNemoData；
                   讀到回應後調虛表[1] = AfterAuthorization(this, 回應)
  基類狀態 0x11 → GetPermitted_QCV（使用者權限；設 this+0x34 = 0x98）
  派生狀態 3   → StartLive（版本 "QCV8" → StartLive_QCV8001）
  派生狀態 0x10 → GetLive（readQCV8001frame 讀 FRAM 影格/狀態幀）
  派生狀態 5   → GetFrame（Aver IPC 的 GET_FRAME 文字協定）

StartLive_QCV8001(fd, type)：
  type 0：送 raw "GET_LIVE_START <user> QCV8001_AUTH"、ks+0xaa334=-250、this+0x34=0
  type 2：Recv 挑戰（<0x21=33B 才合法）→ BeforeQCV8001Authorization → 送
          raw "QCV8001_AUTH_SENDCODE <32hex>" → 保存狀態(this+0x30=3)、狀態 4

BeforeQCV8001Authorization：
  digest = MD5(CreatePassword(ks+0xa4) ++ ":" ++ user ++ …)，輸出 32 字元
  自訂字母表（0→a…5→f、6→0…15→9，與 QctekAuthDigest.Alphabet 一致——
  執行時實錄的認證碼 a127aec542cefd5cbeedd36fc82962c0 全落在該字母表）

dvrProxy_live::AfterAuthorization(回應)：
  this+0x30 != 3 → 轉基類（狀態 2 處理 QCTEK_RM config／0x11 處理使用者清單）
  this+0x30 == 3 → 跳過前導空白、取第一個 token；token == "OK" →
                   this[0x78] = 1（激活！）→ callback(0)

ReadDVR 33ms 計時器（QC_Live 內部）：
  this[0x78] != 0 → ReceiveFrame(128B) → ks[0xaa328]==0 → GetLiveSend(ks)

GetLiveSend（keepalive，每 clock()>249ms 送一次）：
  0x90 bytes = "QCTEK_RM" + 01 00 00 01 + u32 stream type(0=主/1=子)
             + 128 bytes 頻道位圖（bit i = 頻道 i，LSB-first；
               位圖是 QCC 自己維護的 +0x461ec 緩衝，UI 勾選頻道時 SetBit）
  送出後狀態 → 0x10（GetLive 讀 FRAM）

readQCV8001frame（live 影格讀取，type 7 狀態幀 = 8B "FRAM"+ch+status≠0；
  影格 = "FRAM"+status=0 + 0x38 media header + block1/2/video payload；
  "NO DATA" → -200 空閒；其他頭 → -100 斷線）
```

## 3. 伺服器端已被端到端證明（模擬客戶端）

`opencode` 暫存目錄的 `simqcc.py`（依反編譯行為寫的 Python 模擬）：
**5170（獨立 NEMO）與 80（QctekPortMux）兩條路徑全通**：

```
GET_LIVE_START → 挑戰(27B) → SENDCODE → "OK \0"(4B)
→ keepalive(0x90, bit0=頻道0) → FRAM 狀態幀(8B, status 0x0180)
→ FRAM 影格（10117B IDR + 137B P-frames 連續到來）
```

**結論：live/playback 黑屏的原因 100% 在 QCC 端（live 通道未被啟動），
不在 HeliVMS 的 NEMO/MUX/FRAM 伺服器。**

## 4. 08:37 會話的完整解讀（日誌陷阱）

`helivms-qctek.log` 每個命令出現**兩次相同文字**不是重發：
`QctekSession.CompleteAuthorization` 成功後記錄的是 **pending 命令名**
（原始命令），不是 `QCV8001_AUTH_SENDCODE` 幀本身。所以：

```
27.437 NEMO ← GET_LIVE_START …     ← 命令（無碼）
27.437 NEMO → 挑戰
27.438 NEMO ← GET_LIVE_START …     ← 其實是 SENDCODE 幀（記成 pending 命令名）
27.438 NEMO → OK                    ← 授權成功、Live 交棒
27.441 LIVE：即時影像通道開始
（之後 QCC 零字節 → 305 tick 逾時我們斷線）
```

**QCC 已完成授權但 10 秒內不送 keepalive**＝它的激活鏈
（OK → AfterAuthorization → this[0x78]=1 → ReadDVR 計時器 → GetLiveSend）
中間斷了。08:37 之後 QCC 也**沒有**重發 GET_LIVE_START——
說明它的 ReadDVR 重試循環（每 ~330ms）根本沒跑，不是「挑戰格式不對」。

## 5. 執行時觀察（Frida，已掛鉤待觸發）

- **QCC.exe 主進程**：沒有 QC_IPCAM_Aver.dll（live 不在這裡）。
- **QC_Live.exe（PID 6880）**：hook 已掛——AfterAuthorization、GetLiveSend、
  ReceiveFrame、StartLive_QCV8001、ProcessCallback、ws2_32 send/recv/connect。
- 已觀察到的輪詢循環（每 30-60 秒）：state 0xe → 0x12(IO) → 2(config) →
  4(SENCODE) → AfterAuthorization("QCTEK_RM…") → 0x11(permitted) → 4 → …
  **StartLive_QCV8001 從未被呼叫**＝live 通道等待 UI 觸發。
- dvrProxy_live 實例快照：`state=14、saved=17、+0x34=152(0x98)、fd=0、
  active(0x78)=1、ver="QCV8001"`。

**操作員點擊 live view 後**，從 `frida_session_status`（session
`864d06ed-d6ad-438f-88b2-035d5517f829`，QC_Live）讀 messages：
`[NET] >>/<<` 是與 HeliVMS 之間的原始字節，`[LIVE]` 是狀態機事件——
對照第 2 節即可定位斷點。

## 5a. 重新掛鉤（QCC 重啟後）

Frida hook 隨目標進程退出而失效。QCC 重新啟動後重掛：
把 REA MCP 的 `start_frida_session`（attach QC_Live.exe）＋
`load_frida_script`（本檔 §5 的腳本）再跑一次；或用操作員側的
`hook_qcc_live.py`（frida CLI 注入，輸出 `%TEMP%\qcc-live-trace.txt`）。

**進程優先序**：先找 `QC_Live.exe`（live 客戶端在這裡），
沒有才退回 `QCC.exe`（只有輪詢，會看到「QC_IPCAM_Aver.dll not loaded」）。

## 5b. 執行時鐵證：根因鏈完整定位（Frida，2026-11-12 晚）

操作員點擊 live 後（StartLive 被呼叫兩次），Frida 捕獲完整序列：

```
ProcessCallback state=3 type=0
StartLive_QCV8001 type=0
>> GET_LIVE_START admin QCV8001_AUTH\0        (raw 34B)
ProcessCallback state=3 type=2                  ← 同一事件又跑一次（type 殘值）
StartLive_QCV8001 type=2
<< 挑戰 27B
>> QCV8001_AUTH_SENDCODE <32hex>\0
ProcessCallback state=4 type=2
<< "OK \0" (4B)
AfterAuthorization resp="OK "                   ← 激活函數被調了！
C 127.0.0.1:80 fd=4140                          ← 新連線（但閒置、無流量）
```

實例字段轉儲（關鍵）：

```
dvrProxy_live this=0x1779f606408
  active(+0x78) = 1    ← 激活旗標已設（AfterAuthorization 成功）
  +0x60(NVR 旗標) = 1  ← LiveAutuor(param_2 = (NET_TYPE == 2)) = true
  fd(+0x4c)     = -1   ← 授權後立即被關閉！
  state(+0x2c)  = 0    ← 回到空閒
```

**根因鏈（100% 實鏈）**：dvrProxy_live::AfterAuthorization 的 "OK" 分支：
`this[0x60] != 0 → Close(fd)、fd = -1`。之後 ReadDVR 計時器的
`ReceiveFrame` 因 `fd = -1` 永遠失敗（條件 `-1 < fd`），
GetLiveSend（keepalive）永不執行，伺服器 305 tick 逾時斷線→黑屏。

**機制揭露**：QCC 的 `dvrProxy::ClientCallback(fd, obj, type)` 對每條 fd
**成對呼叫（type=0 與 type=2 各一次**，實錄反覆出現）——
所以 ProcessCallback 的 type 參數是殘值，StartLive_QCV8001 被調兩次
（type=0 發 GET_LIVE_START；type=2 讀挑戰送 SENDCODE）。
`this[0x60]` 由 LiveAutuor 的 param_2（交替的 0/2）決定，
實測值 = 1（type 2 語意：授權完成後關控制連線，
影像改走其他通道——真機上那條通道是什麼我們沒有抓包無法確定）。

**伺服器側無法單方修復**：不回挑戰→ QCC 把 "OK " 當挑戰解析，
摘要錯誤；回挑戰→ 授權成功但 +0x60=1 關線。
兩條路都死。**需要真機 QCV8001 的 live 抓包**（現場有真機）：
看真機對 type 2 連線授權後的下一步——伺服器在哪條連線、
以何格式開始送影格。拿到抓包即可補齊最後一塊。

> **（2026-11-14 更正）本節結論已作廢，見 §8。** 黃金抓包證明真機在同一條
> NEMO 連線上就完成握手與推流（授權後沒有任何「換通道」），當時的「關線」
> 是我們伺服器把連線交棒出去的行為。§8 另有完整 FRAM 規格、`type=2` 是音訊
> 而非參數幀、`+0x20` 是指標槽而非 FILETIME。

## 6. 不要做的事

- **不要把 GET_LIVE_START 改成 framed**：QCC 的 StartLive_QCV8001 type 0
  送的是 raw（無 NEMO 框）；黃金抓包的 framed 是 config 查詢，不是 live。
- **不要在 OK 之後主動送 128 bytes**：keepalive 的 128B 位圖是 QCC
  自己的 +0x461ec 緩衝（UI 勾選頻道），不是伺服器資料的回顯。
- **不要修「挑戰長度」**：27 bytes（16字元+空格+10位Unix秒）符合
  QCC 的 `< 0x21` 檢查；執行時實錄 QCC 照常完成 SENDCODE。
- **回放（dvrProxy_pb）的讀循環**用同一個 readQCV8001frame
  （ReadFileResponseQCV8001），FRAM 格式與 live 共用——live 通了回放同享。

## 7. 附錄：模擬客戶端腳本（端到端驗證用）

對運行中的 HeliVMS 重跑（PORT 改 80 即驗 MUX 路徑）：

\\python
# -*- coding: utf-8 -*-
"""模擬 QCC 的 live 客戶端（依 qc_ipcam_aver 反編譯的狀態機），對運行中的
HeliVMS 做端到端驗證：GET_LIVE_START → 挑戰 → SENDCODE → OK → keepalive → FRAM。"""
import io
import socket
import sys
import time

HOST = '127.0.0.1'
PORT = 5170          # 獨立 NEMO 埠（MUX 80 也可以）

out = io.StringIO()
def w(s):
    out.write(s + '\n')

def recv_until_nul_or_bytes(s, want=None, timeout=3.0):
    s.settimeout(timeout)
    buf = b''
    try:
        while True:
            chunk = s.recv(4096)
            if not chunk:
                break
            buf += chunk
            if want is not None and len(buf) >= want:
                break
            if b'\x00' in chunk:
                break
    except socket.timeout:
        pass
    return buf

t0 = time.time()
s = socket.create_connection((HOST, PORT), timeout=3)
w(f'[{time.time()-t0:.3f}] connected')

# 1. raw GET_LIVE_START（QCC type 0：無 NEMO 框、結尾 NUL）
cmd = b'GET_LIVE_START admin QCV8001_AUTH\x00'
s.sendall(cmd)
w(f'[{time.time()-t0:.3f}] -> {cmd!r}')

# 2. 讀挑戰（< 33 bytes；真機 27 bytes：16字符+空格+10位Unix秒）
challenge = recv_until_nul_or_bytes(s, timeout=2.0)
w(f'[{time.time()-t0:.3f}] <- challenge ({len(challenge)} bytes): {challenge!r}')

if len(challenge) == 0 or len(challenge) >= 0x21:
    w('!! 挑戰長度不合法（QCC 要求 < 0x21）——依反編譯 QCC 會靜默重試或斷線')
    s.close()
    sys.stdout.buffer.write(out.getvalue().encode('utf-8', errors='replace'))
    sys.exit(1)

# 3. 送認證碼（QCV8001_AUTH_SENDCODE <32hex>；摘要演算法不驗，形狀要對）
code = b'a' * 32
sendcode = b'QCV8001_AUTH_SENDCODE ' + code + b'\x00'
s.sendall(sendcode)
w(f'[{time.time()-t0:.3f}] -> {sendcode!r}')

# 4. 讀 OK（QCC 的 AfterAuthorization：回應開頭 = "OK" → 激活）
reply = recv_until_nul_or_bytes(s, timeout=2.0)
w(f'[{time.time()-t0:.3f}] <- reply ({len(reply)} bytes): {reply!r}')
ok = reply[:2] == b'OK'
w(f'[{time.time()-t0:.3f}] authorized = {ok}')

if not ok:
    s.close()
    sys.stdout.buffer.write(out.getvalue().encode('utf-8', errors='replace'))
    sys.exit(1)

# 5. 每 250ms 送 0x90 keepalive（QCTEK_RM + 01 00 00 01 + stream type + 128-byte 位圖）
#    依 GetLiveSend：+0x00 "QCTEK_RM"、+0x08 01 00 00 01、+0x0c u32 stream type(0=主碼流)、
#    +0x10 起 128 bytes 頻道位圖（bit i = 頻道 i，LSB-first）
ka = bytearray(0x90)
ka[0:8] = b'QCTEK_RM'
ka[8:12] = bytes([0x01, 0x00, 0x00, 0x01])
ka[12:16] = (0).to_bytes(4, 'little')      # stream type 0（主碼流）
ka[16] = 0x01                               # bit 0 = 頻道 0
# QCC 端 ks+0xaa334 初始 -250 → 第一次立即送；之後每 250ms
s.sendall(bytes(ka))
w(f'[{time.time()-t0:.3f}] -> keepalive #1 (0x90 bytes)')

# 6. 讀 FRAM（期待 SPS/PPS/IDR 或狀態幀）
s.settimeout(8.0)
total = b''
try:
    for _ in range(10):
        chunk = s.recv(65536)
        if not chunk:
            w(f'[{time.time()-t0:.3f}] connection closed by server')
            break
        total += chunk
        w(f'[{time.time()-t0:.3f}] <- {len(chunk)} bytes (head={chunk[:8].hex()})')
        if len(total) > 200000:
            break
except socket.timeout:
    w(f'[{time.time()-t0:.3f}] recv timeout')

w(f'total received: {len(total)} bytes')
if total[:4] == b'FRAM':
    w('FRAM received — LIVE 通道端到端成功')
else:
    w(f'no FRAM; head={total[:32].hex()}')
s.close()
sys.stdout.buffer.write(out.getvalue().encode('utf-8', errors='replace'))

## 8. 真機 QCV8001 如何把資料送到 QCC（2026-11-14 逐位元組解出）

> 本節取代 §5b。§5b 由 Frida 觀察到「授權成功後 fd 被關」而推論「真機把影像改走
> 另一條沒抓到的通道」；黃金抓包（`docs/qcc-qcv8001-golden.pcapng`）證明**同一條
> NEMO 連線**上就完成了握手與推流，關線是我們當時伺服器「等待視窗交棒」的行為，
> 不是真機的行為。

### 8.1 握手時序（stream 48／port 54079，逐包時戳）

| 相對時間 | 方向 | 內容 |
|---|---|---|
| 125.474972 | QCC → device | `GET_LIVE_START`（raw，無 NEMO 框） |
| 125.475108 | device → QCC | 27 bytes 挑戰（16 字元＋空白＋10 位 Unix 秒） |
| 125.475485 | QCC → device | `QCV8001_AUTH_SENDCODE <32hex>` |
| 125.475591 | device → QCC | `"OK \0"`（4 bytes） |
| 125.490129 | QCC → device | **第一個** 144-byte keepalive（`QCTEK_RM`，bit0＝頻道 0） |
| 125.520158 | device → QCC | **第一個** FRAM |

**因果方向是「QCC 先送 keepalive、裝置才推流」**，不是舊版假設的相反。授權完成到
第一個 keepalive 之間裝置一個位元組都不送；`QctekLiveSession` 現在就是這樣（第一個
keepalive 前零輸出）。反過來做過（舊版「連線即推流」）：QCC 收到 1064 bytes 後
3.5 ms 就以 RST 拒絕，連自己的 keepalive 都還沒送出。

keepalive 實測間隔 250–280 ms；內容 0x90 bytes＝`QCTEK_RM`＋`01 00 00 01`＋
u32 碼流（0＝主）＋128 bytes 頻道位圖（bit i＝頻道 i，LSB-first）。裝置只回位圖上
的頻道。

### 8.2 FRAM 幀格式

```
8 bytes  : "FRAM" | u16 channel(0-based) | u16 status
status≠0 : 只有這 8 bytes（狀態幀）
status=0 : 8 bytes ＋ 56 bytes media header ＋ payload
```

56-byte media header＝14 × u32 LE（與客戶端 `readQCV8001frame` 的讀取量算式一致）：

| offset | 欄位 | 實測值 |
|---|---|---|
| +0x00 | type | 1＝視訊、2＝音訊 |
| +0x04 | codec | 1＝H.264、200＝G.711 µ-law |
| +0x08 | 主體長度（video/audio） | 38647–54820（IDR）／13777–29788（P）／1000（音訊） |
| +0x0c | block1 長度 | 關鍵影格 118（SPS），其餘 0 |
| +0x10 | block2 長度 | 關鍵影格 8（PPS），其餘 0 |
| +0x14 | 微秒 | 當秒內微秒 |
| +0x18 | Unix 秒（u64） | 寫出時刻 |
| +0x1c | 0 | 秒的高 32 位 |
| +0x20/+0x28/+0x30 | block 指標槽 | 見 8.5 |

幀總長＝`8 + 0x38 + block1 + block2 + 主體`；payload 順序固定
**block1 → block2 → 主體**。關鍵影格的 block1 是 SPS
（`00 00 00 01 67 64 00 28 …`）、block2 是 PPS（`00 00 00 01 68 ee 3c b0`）、
主體是 IDR；非關鍵影格 block1＝block2＝0。

實測（stream 0：1475 幀／stream 48：709 幀，0 desync、0 leftover）：
影像 5 fps（200 ms/格）、GOP≈1 秒（stream 0 的 569 個影像幀中 114 個關鍵影格，
間隔固定 5 幀）、音訊約 8 包/秒、每 tick 1 影像＋1–2 音訊。stream 48 的前置
31 bytes 是「27 bytes 挑戰＋`OK \0`」，屬握手不屬 FRAM。

### 8.3 狀態幀與 `NO DATA`

真機在兩條成功串流的 2,184 個幀裡**一個狀態幀都沒送過**，也從未送 8-byte
`NO DATA`。客戶端兩種都認得：狀態幀會轉成 media type 7 並把狀態碼寫到
`media+0x28`；`NO DATA` 回 −200（清讀取緩衝、不算斷線）。所以這兩種都是
「客戶端容忍、真機在正常串流時不用」的東西。

### 8.4 type=2 是**音訊**，不是參數幀

客戶端 `dvrProxy_live::GetFrameQCTekAudio`：

```c
*(u32*)media     = 2;                        // type
*(u32*)(media+4) = *(u32*)(frame+0x20);      // codec（實測 200）
*(u32*)(media+8) = *(u32*)(frame+8);         // 長度
*(void**)(media+0x20) = frame+0x74;          // payload
```

真機 906 個（stream 0）／436 個（stream 48）type=2 幀的 payload 長度**全部**是
1000 bytes，整段 180 秒只出現 `0x7e`／`0xff`／`0xfe` 三種位元組——G.711 µ-law
的 −8／0／+8，也就是相機麥克風的近靜音。每個 tick 1–2 包、約 8 包/秒。
舊版「type=2 是叫醒預覽解析器的參數幀」**沒有任何證據**，已作廢。

HeliVMS 這條相容層的音訊跟著影像的 ffmpeg 走（同一個行程的第二個 `-map 0:a:0`
輸出到 loopback UDP，**不另開 RTSP**——便宜攝影機只有 2–4 條連線，多一條會把畫面
擠掉）。只有「頻道設定的收音已開啟」且 ffprobe 探測到白名單內可轉碼音軌時才掛：
對沒有音軌的來源下 `-map 0:a:0` 會讓 ffmpeg 以「沒有任何輸出串流」直接結束，
整個頻道連畫面都沒有（加 `?` 也一樣）。有的頻道每 125ms 送一包 8 kHz 單聲道
µ-law（1000 bytes，與真機同節奏），沒有麥克風的頻道仍只送開流那一包近靜音，
讓「有音軌的裝置」對客戶端成立。`channels.listen_enabled` 預設 0，所以預設行為
與加入音訊前完全相同。

### 8.5 `+0x20/+0x28/+0x30` 是指標槽，不是 FILETIME

| 證據 | 數值 |
|---|---|
| 關鍵影格 `+0x30 − +0x28` | 114/114 恰等於 block1 長度 118 |
| 關鍵影格三個高位 u32（`+0x24`/`+0x2c`/`+0x34`） | 114/114 全相同（stream 0＝370、stream 48＝627） |
| 非關鍵影格三個槽 | 全 0（455／217 幀） |
| 音訊幀 `+0x28` | 固定 1416（906/906、436/436），`+0x30`/`+0x34` 為 0 |

那是**真機自己行程裡的緩衝位址**（同一次執行內三個槽共用同一個高位），跨機器
沒有意義；客戶端 `readQCV8001frame` 也不讀它，而是用三個長度重算
（`0x40 ＋ block1 ＋ block2`）。所以我們一律寫 0。

> 舊 commit `3f7d028` 把關鍵影格指標的高位 `0x172` 誤讀成 FILETIME 的日期欄位，
> 於是每一幀都多寫了一份真機沒有的時間。已移除。

### 8.6 TCP 寫出形狀

真機每幀分多次小寫出（8＋56＋block1＋block2＋主體）；段長直方圖集中在
8／56／118／1000／14K／20K。這對接收端不是協議（TCP 是位元組流），只是提醒
「不要假設一次 `recv` 就是一個幀」——客戶端以長度累積湊幀。

### 8.7 HeliVMS 的實作差異（都是刻意）

| 項目 | 真機 | HeliVMS |
|---|---|---|
| 第一個 keepalive 前 | 零輸出 | 零輸出（已對齊） |
| 音訊 | 每 tick 1–2 包 µ-law | 收音開啟且有音軌：每 125ms 一包 1000-byte µ-law；否則只有開流一包近靜音 |
| 無影格時 | 從未發生（5 fps 持續有幀） | 每秒一個 8-byte 狀態幀（客戶端轉 type 7，`Put` 只收 type 1，等於忽略） |
| 時戳 | 寫出時刻 | 寫出時刻以牆鐘蓋章 |
| 指標槽 | 自己的緩衝位址 | 0 |

### 8.8 §5b 作廢

§5b 的「授權後關線＝根因」不成立：那條連線在真機上是**長時間成功串流**的
（stream 48 持續 54.6 秒／7.37 MB，stream 0 持續 114 秒／15.3 MB）。當時我們
的伺服器在授權後把連線交給別的元件（等待視窗），從客戶端看才是「被關線」。
現在連線建立後由同一個 `QctekLiveSession` 持有到對端關閉或逾時。

## 9. QCC 端的即時影像槽位：為什麼「連得上卻沒畫面」只能重啟 QCC（2026-11-14）

§8 證明我方在 NEMO 線路上的位元組與真機同構。但 11-14 全天，QCC 對我方只做了探測
（`GET_LIVE_START` 五次、每次 20 ms 內結束、從未送 keepalive），而它自己的 `.err`
在 06:33 之後以約 33 次/秒空轉。本節把 QCC 端的狀態機寫清楚，讓「是 QCC 卡住」
這句話有逐位元組依據，而不是推測。

### 9.1 三個 slot：一個探測、兩個真 live

QCC 每個裝置有三個獨立的 live 槽位，`FUN_180012d10(slotBase, slotIndex)` 每 30 ms
tick 一次：

| slot | 用途 | `FUN_180012d10` 的 cfg |
|---|---|---|
| 2 | 探測（連得上嗎／版本／頻道數） | 1 |
| 0 / 1 | 真的即時影像 | 0 |

`slotBase = *(this + 0x58) + slotIndex * 0x46278`；每個 slot 內：

| 位移（slot 相對） | 欄位 |
|---|---|
| `+0x26110` | `conn`（連線狀態） |
| `+0x26128` | `busy`（`LiveAutuor` 的互斥旗標） |
| `+0x26138` | `peer`（對端） |

`StartLive!` 只印在 `flagA(+0x461ba) == 1 && flagB(+0x461bc) >= 1` 的分支，也就是
「裝置已註冊且至少有一個可用頻道」；它代表 QCC 認為「該開畫面了」，**不代表任何
TCP 連線真的發生**。

### 9.2 `LiveAutuor` 唯一與「已註冊」相容的失敗點是 busy

`0x1800060f0`（`LiveAutuor`）先看 `flagA`；`flagA == 1` 時只剩一個地方會失敗：
`this+0x28`（＝slot 的 `busy`）為 1 → 直接返回，而且在 `0x1800060f0.c:26-32`
**完全靜默**（不寫 log、不改旗標）。其餘失敗點（裝置不存在、版本不支援、頻道 0）
都會推翻「裝置清單看得到」這個事實，與現場不符。

### 9.3 busy 誰會洩漏、誰才會清

- `FUN_180013430`（送 connect 的那個）在 `-1 < iVar4`（連線成功）時**直接 `return 1`**，
  沒有清 busy。
- 只有 `InitialProxy`（`0x180002240`）的兩條返回路徑會清 busy；`conn`／`peer` 也只在
  `InitialProxy` 裡被設定。

所以：**一次「connect 送出去了、但後續初始化沒走完」的失敗，會讓該 slot 的 busy 永久
停在 1**，之後 `LiveAutuor` 每次都靜默返回，`StartLive!` 卻照樣每 30 ms 印一次。
重開畫面、重新選頻道都不會清 busy；只有重建 slot（重啟 QCC 或移除裝置重新加入）才會。

### 9.4 11-14 的楔住時序（`C:\QCTek\QCC\log\20261114.err`，時間為 UTC）

| 時間 | 事件 |
|---|---|
| 06:20:12–06:21:16 | 對 slot 0 共 22 次 `Connect! 0, 1, 1, 1, 0, -10`；當時 `:80` 由 Kestrel 回 HTTP 400（相容服務尚未接管該埠） |
| 06:21:32 / 06:21:56 | `CQC_Device::QueryDeviceInformation fail` |
| 06:22:32 | `{Dbg} StartStream88 fail! 3, 0` |
| 06:33:14–06:33:42 | `StartLive! 0` 在 28 秒內 937 次 |
| 之後 | busy 卡在 1，約 33 次/秒空轉到當日結束 |

全天 `.err` **沒有任何** `Connect fail1/2/3/4`，所以 06:20–06:33 的 connect 路徑本身
是健康的（失敗發生在 connect 之後的初始化）；而同一個 06:33 區間，本地 pcap
（`qcc-live6.pcapng`，14:33 本地＝06:33 UTC）**沒有任何新增 SYN**——`StartLive!`
937 次、零 TCP 連線。兩者合起來就是 §9.3 的 busy 洩漏。

### 9.5 07:48–09:10 的成功不屬於我方

那段時間 `cfg=0` 的 live 成功，是**真機 QCV8001** 在回應，不是相容層。

### 9.12 用 Frida 直接驅動 `QC_Live.exe` slot 狀態：觸發順序與影像路徑真相（2026-11-21）

本輪第一次在不靠 GUI 拖曳的情況下，讓真實 QCC 對 `127.0.0.1:80` 送出 `cfg=0`、
HeliVMS 來源啟動並 **送了 8147 幀 FRAM、546 秒**。方法與結論都是現場反編譯 +
Frida 17（REA 內建）實測，記錄在此避免下次走回頭路。

**環境**：QCC live 客戶端在 `QC_Live.exe`（不是 `QCC.exe`）；QCC DLL 的 PE
preferred ImageBase 全是 `0x180000000`，所以 Ghidra 絕對址要換 RVA（RVA =
絕對址 − `0x180000000`），`modbus.dll` 恰在 `0x180000000` 不能用絕對址判模組。
Frida 17 移除 `Memory.readByteArray`／`Memory.readU32`，改用
`NativePointer.readByteArray()`／`.readU16()`；`Module.findExportByName`／
`Module.getExportByName` 都不存在，只剩 `Module.getGlobalExportByName('recv')`
（WS2_32 的 recv/send 是全域匯出）。

**slot 陣列與欄位**（device A 含 `127.0.0.1`）：slot0 base `0x204fc4e4478`、
stride `0x46278`，slot2（探測槽）＝base + `2*0x46278`。每個 slot：
`+0x26110` conn、`+0x26128` busy、`+0x26138` peer；`+0x461b8` state（S16）、
`+0x461ba` flagA（S16）、`+0x461bc` flagB（S16）、`+0x461be` flagC（byte）、
`+0x461e0` counter0、`+0x461e4` timer、`+0x461ec` 128-byte 頻道位圖（LSB-first）。
`FUN_180012d10(param_1=slot base, param_2=index, param_3=slot2 base)` 是 30ms tick；
`param_1[0x8c37]`（＝`+0x461b8`）就是 state。

**關鍵：觸發順序不能颠倒**（完整反編譯 `FUN_180012d10` 才看得出來）：
1. 先只寫 slot0 位圖 bit0=1（`+0x461ec`），**保持 flagA=0**、flagB=-10、flagC=0。
   位圖非空才不會被 `IsMemoryEmpty(+0x461ec,0x80)` 提前 return；`flagA != 1` 才走
   `else` 分支呼叫 `FUN_180013430` 建立 conn/peer。該分支的 `bVar7` 讀的是
   **slot2（探測槽）** 的 `flagA==1 && flagB>=1 && flagC==0`，所以要先把探測槽備好。
   同時寫位圖 **且** flagA=1 會直接跳到 `StartLive!`→`LiveAutuor`，但 conn/peer
   還沒建立（`LiveAutuor` 失敗會把 state 設回 0，造成 `StartLive!` 狂印）——這是
   一開始失敗的原因。
2. 等 `FUN_180013430` 命中、ret=1、conn/peer 從 0 變成非 0（實測
   `conn=2220140762456`、`peer=2218612408336`）之後，再讓 flagA=1 觸發
   `StartLive!`→`LiveAutuor`；QCC 自己會把 flagA/flagB 帶到 1。
3. `flagB` 是 **S16**：`-10=0xfff6`（U8 讀成 246），不能寫 U8；寫 U8 `1` 會讓
   short 變成 `0xff01=-255`。探測槽的 `flagC(+0x461be)` 必須是 0 才滿足 Connect
   的 `bVar7`。

成功證據（兩端時間差 8 小時）：QCC `17:36:53 Connect! 0, 1, 1, 1, 0, -10` →
`ConnectReq OK!` → `StartLive! 0` → **`GET_LIVE_START fd=0, cfg=0`** →
`StartLiveReq 0, 0, 1`；HeliVMS `01:36:54` 挑战→SENDCODE→`OK`→來源啟動→
`LIVE：頻道 0（主碼流）開始輸出`；ffmpeg
`-i rtsp://.../live1s1.sdp -an -c:v copy -bsf:v dump_extra -f h264 -` 存活。

**影像路徑真相（本輪最重要的糾正）**：先前以為「QCC 收到 FRAM 但影像路徑沒啟動、
`GetFrame*` 全 0 = 沒收到影格」是 **hook 錯函式**。完整狀態機（§2）：
`peer+0xaa328==0 → this+0x2c=0x10（GetLive）→ readQCV8001frame 讀 FRAM`；
`!=0 → this+0x2c=5（GetFrame）→ GET_FRAME 文字協定（給 Aver IPC 用）`。
`GetFrameSend/GetFrame/GetFrameH264/GetFrameQCTekAudio` 全是 **Aver 模式**的函式，
不是 QCV8001。實測 hook `readQCV8001frame(0x180007920)`：回傳 `134/136/137/138`
（完整 FRAM 影格長度，對應 golden 的 137B P-frame）、`GetLive(0x180007b60)` 呼叫
550 次、`f328=0` 全程保持——**QCC 其實一直在成功讀取 HeliVMS 的 FRAM**。
`GetLive` 讀到正數走 default case，呼叫 `this+0x68` 的 frame callback 送影格到 UI。

**不要強制翻 `0xaa328=1`**：本輪做過實驗性翻轉，`GetFrameSend`/`GetFrame` 立刻從
0 升到 420/210，但 QCC 改送 **165-byte `GET_FRAME 0 0 0 MP w=2592 h=1944`**
（HeliVMS log：「非 keepalive 資料 165 bytes... h=1944」），HeliVMS 不認識這個
文字協定、當成非 keepalive resync，305 ticks 無 keepalive 後關線，QCC 則瘋狂
`dvr_proxy_live.cpp(L:291) program fail! 134/138`。也就是說 f328=1 是**錯誤模式**，
黃金抓包裡 f328 應維持 0，靠 keepalive→FRAM 推送鏈顯示影像。

**socket 層證據**：hook `ws2_32.recv` 觀察到 fd=4052（live socket，同時送 144B
keepalive）收到 `10715/10689/10671 bytes` 的關鍵影格（golden 第一包 10279B）。
所以 HeliVMS 推流、QCC 接收、QCC FRAM 解析三段都正常；剩下的未知數只在
`this+0x68` frame callback 之後的 UI 顯示層（QCC 自繪牆的 cell 指派），本輪因
Frida session 累積 21 個高頻 hook 後 `QC_Live.exe` 進程結束而未能走到那一步。
下次應：重啟 QCC → 只用最少 hook → 重做 slot 兩階段觸發 → hook `this+0x68`
的 callback 與 UI cell，確認影格真的被畫出來；不要把 f328 往上翻。

**同日稍後續做（這一步已走到，答案確定）**：上一輪的未知數已收斂。重新 attach
`QC_Live.exe`（本輪 PID 5772，`QC_IPCAM_Aver.dll` base `0x7ffe3da00000`，
slot A base `0x23d89d2b498`——注意這些是當次行程的堆積位址，重啟會變，必須重新
scan，不是硬編碼常數），把上面提到的 `this+0x68` 精確定為
`FUN_180013330`（RVA `0x13330`），x64 `__fastcall(uint channel, undefined8,
uint* frameType, longlong slotBase)`。它的守衛是
`frameType < 9 && ((0x126 >> frameType) & 1)`，有效型別恰為 `{1,2,5,8}`；
`frameType==1` 時寫時間戳 `slot+ch*0x80+0x261f0` 與 present byte `+0x26200`，
然後對 3 個註冊的 consumer callback 派發；frame callback 自己在
`FUN_1800136d0` 的 `StartLiveReq` case 被裝到 `slot+0x26168`（函式指標）與
`slot+0x26170`（slotBase）。先前誤以為第四個參數是 slot、第三個參數裡的
`0x89a5d440` 是 frame type，都是參數索引錯位：x64 下 `a[2]` 才是 `frameType*`。

精確 hook 量到：`frame_callback` 呼叫 225 次、`frameType` 分布 **100% = 1**（有效）、
`channel=0`、`a[2]=0x23d982b5358`（heap frame 物件，不是 slot）、
`slot=0x23d89d2b498`（正確）；**但 3 個 consumer callback 指標
`slot+ch*0x80+0x261c0/0x261c8/0x261d0` 全是 `0x0`**，派發計數 a/b/c 全 0。
也就是：影格到了、時間戳和 present 旗標也寫了，卻沒有任何顯示 consumer 被通知。

註冊點是 `QC_DVR_Aver::StartStream(this, device, callback, context, stream)`
（RVA `0x11b10`）：它在 `slot + stream*0x80 + 0x261c0` 寫 callback、
`+0x261d8` 寫 context、`+0x261b8` 寫 count、`+0x461ec` 設頻道位元；
`StopStream`（`0x11d10`）註銷。`StartStream` 經 vtable（RVA `0x1ac20`，
`StartStream` 槽 `0x1ac78`）間接呼叫，所以靜態 xref 只到 vtable 資料槽、找不到
真正的 caller。hook `StartStream`/`StopStream` 6 秒：**starts/stops 全空**——
顯示層 consumer 從未註冊。原因很明確：Frida 兩階段觸發只走了推流端
（`Connect`/`StartLive`/`GET_LIVE_START`），而 consumer 註冊是 UI cell 指派
（把攝影機拖到畫面格）才會呼叫 `StartStream` 的另一條路徑，這條路徑沒被走。

**決定性驗證**：在進程內 scan 出 `QC_DVR_Aver` 實例
`this=0x23d899f0a80`（其 `+0x58 = slot base`，vtable RVA `0x1ac20`，
與 `StartStream` 槽吻合），主動呼叫
`StartStream(this, 0, myCallback, 0x12345678, 0)`：`ok=1`、
`slot+0x261c0=0x23d97d40010`（非 0）、context `+0x261d8=0x12345678`、
count=1、bitmap=1。緊接著 FRAM **立即以約 15fps 派發到 myCallback**
（3 秒計數 45→89→136→181→226→271），`data` 是同一個 frame heap 物件、
`ctx=0x12345678` 正確。

**結論（寫在這裡避免下次重查）**：HeliVMS 推流 → QCC 接收 → FRAM 解析 →
frame callback → consumer 派發入口，**整條資料鏈完全通暢、端到端已證明**。
真機「連得上、收到 FRAM、卻沒畫面」的唯一原因是 **QCC 顯示層的 display
consumer callback 從未註冊**（`slot+0x261c0/8/d0` 全 0），而它只能由 QCC 自己的
UI cell 指派（`StartStream`）建立——這一步在禁止 GUI 操作的前提下無法安全完成，
且純屬 QCC 客戶端顯示層機制，**不是 HeliVMS 相容層的問題，不要改 HeliVMS 推流鏈**。
若要讓 QCC UI 真的畫出 HeliVMS 畫面，唯一途徑是讓操作員在 QCC 上把該攝影機
拖到一個畫面格（觸發 `StartStream` 註冊真實顯示回呼），而不是繼續改 slot 狀態或
翻 `f328`。技術陷阱：scan `*(this+0x58)==slotBase` 時，`0x23d89d2b498` 的正確
小端位元組是 `98 b4 d2 89 3d 02 00 00`，寫錯位移（`...2b...d8...`）會 0 match。

同一個陷阱會以另一種形式重複：QCC 的裝置 `127.0.0.1:80` 到底是誰在聽，取決於哪個
行程先綁到 80。這台機器同時安裝了 QCV8001（`C:\QCTek\QCV8001\bin_release`），它的
`QC_Live.exe` 會佔用 `0.0.0.0:80`；HeliVMS 沒在執行時（或晚一步啟動時），
`127.0.0.1:80` 就是真機，QCC 看到畫面完全正常。實際量到的一次（2026-11-14 18:0x
本地）：`Get-NetTCPConnection -LocalPort 80` 的擁有者是 `QC_Live.exe`（PID 16332，
路徑 `C:\QCTek\QCV8001\bin_release`），而 HeliVMS 沒有任何行程。

**判別方法**：`Get-NetTCPConnection -State Listen | ? LocalPort -eq 80` 看擁有者行程
路徑，或 `curl -sI http://127.0.0.1/DVR_Info.htm` 看 `Server:` 標頭——真機回
`QCV8001`，相容層回 HeliVMS 的 613-byte 頁面。

要在同一台機器上驗我們自己，`:80` 必須讓給相容層：先停止 QCV8001，或把 HeliVMS 的
Web 埠改成別的（例如 8080），並在 QCC 用 `127.0.0.1:8080` 新增裝置（QCC 的裝置埠
欄位就是 web 埠，相容服務會在同一個埠上多工）。

### 9.15 重啟後兩台裝置的 display consumer 都是空的（2026-11-21，Frida 唯讀掃描）

承接 §9.12 最後一個未解問題：既然 36002（真機）曾經能顯示畫面，它的
`QC_DVR_Aver` slot 裡應該留有真實的 display consumer callback，也許能讀出來複製到
36001。本輪用 REA 內建 Frida 17 attach 乾淨重啟後的 `QC_Live.exe`（pid 3092，
`QC_IPCAM_Aver.dll` base `0x7ffe42ad0000`），以 vtable RVA `0x1ac20` 掃出 **2 個**
`QC_DVR_Aver` 實例（對應 36001 與 36002 兩台裝置），逐 slot 唯讀取值：

| 實例 `this` | slot base | stream 0 callback (c0/c8/d0) | stream 1 callback | context | count | 128-byte 位圖 |
|---|---|---|---|---|---|---|
| `0x22030d1cfe0` | `0x22030ee2bd8` | 0 / 0 / 0 | 0 / 0 / 0 | `0` | 0 | 全 0 |
| `0x22030d1d280` | `0x22030fb5358` | 0 / 0 / 0 | 0 / 0 / 0 | `0` | 0 | 全 0 |

兩台裝置的 stream 0 都是 `flagA=0, flagB=-10, flagC=0`（閒置），沒有任何通道被指派。
重啟後連 36002 的 display consumer 都為 0，不是被覆蓋而是**根本不存在**。

**結論**：display consumer 不是隨裝置設定或 registry 持久化的狀態，而是操作員在
QCC live view 把攝影機拖到一個 cell 時，由 UI 當場呼叫 `StartStream` 建立的執行期
狀態；QCC 一重啟就全部消失。這同時解釋了為什麼多次重啟後 36002 也從 `cfg=0`
掉回只有 `cfg=1` 探測：沒有 cell 指派 → `+0x461ec` 位圖全空 → `FUN_180012d10`
在 `StartLive!` 之前就 return（§9.10 的守門）。因此「從 36002 複製真實 display
callback 到 36001」這條路**不存在**（沒有東西可複製）。§9.12 的端到端證明仍然成立：
HeliVMS 推流 → QCC 接收 → FRAM 解析 → frame callback → consumer 派發入口整條資料鏈
完全通暢，缺的 100% 是 QCC 客戶端顯示層的 cell 指派，純屬 QCC 機制，不是相容層缺陷。
在禁止 GUI 操作的前提下，HeliVMS 端沒有任何改動能讓 QCC 註冊這個 callback。

### 9.8 對照實驗：60.251.180.241 是一台真機（2026-11-14）

現場在 QCC 新增了一台外部裝置 `60.251.180.241:80`，「有畫面」。它**不是**我們的
相容層：HTTP 回應標頭是 `Server: QCV8001`、內容是本機 `DVR_Info.htm` 那一頁
（`Smart Q Information`），而本機對外 IP 是 `49.216.90.186`（`curl https://api.ipify.org`）。

它之所以有用，是因為它是一組現成的成功對照：

```
10:02:21 QC_DVR_Aver::Connect OK! 60.251.180.241, 80
10:02:22 ReadDVR::TimerNotify StartLive! 2   + GET_LIVE_START fd=0, cfg=1   ← 探測
10:02:24 ReadDVR::TimerNotify StartLive! 1   + GET_LIVE_START fd=0, cfg=0   ← 真 live
10:04:02 ReadDVR::TimerNotify StartLive! 0   + GET_LIVE_START fd=1, cfg=0
10:04:21 read fail fd=1, ret=-2                                            ← 19 秒後結束
```

由此可確定：QCC 的 live 管線（探測→真 live→FRAM）本身沒有問題，slot 是**每個裝置
各自一套**，一台卡住不會影響另一台。所以「對我方沒有畫面」永遠是那台裝置自己的
連線／slot 狀態，而不是 QCC 全域故障；反之，看到別的裝置有畫面也不能當成我方
相容層可用的證據。


### 9.6 現場處置

1. 確認 QCC 連的是哪一個埠（預設是 Web 埠；相容服務啟用且同埠時由 `QctekPortMux` 接手）。
2. **啟用或變更埠之後，重啟 QCC，並把裝置移除後重新加入**——這是唯一能清掉 busy 的方法。
3. 只重開畫面、只重新選頻道、只重新整理裝置清單都**不會**恢復。
4. 設定中心「QCTek CMS 相容」的說明文字已寫入同一句處置（三語）。

### 9.7 `%TEMP%\helivms-qctek.log` 的結論行怎麼讀

每次 LIVE 連線結束都會寫一行：

```
LIVE：即時影像通道結束（<對端>）：已訂閱/未訂閱、影像 N 幀、狀態 N 幀、音訊 N 幀、X.X 秒
```

- `未訂閱`／秒級長度：QCC 的**探測**連線（cfg=1）。下一行會寫「判定為探測連線…」，
  直接點名要重啟 QCC 或移除裝置重新加入。
- `已訂閱`但 `影像 0 幀`：問題在我們這一側（頻道位圖或即時影像來源），log 會指出來。
- `已訂閱`且影像幀數持續增加：這條連線是正常的；QCC 若仍黑屏，回到 §9.1–9.3 檢查
  它的 slot 狀態，不要改我們的推流。

音訊另外兩行（只在收音開啟的頻道出現）：

- `QCTEK live：頻道 N 音訊探測：<codec>，會送出聲音` 或
  `…已開啟收音但沒有可轉譯的音軌（<codec>），不送聲音`（每次真正探測一行，
  10 分鐘快取）。後者代表麥克風沒有音軌、編碼不在白名單，或探測失敗（上一行有
  原因）；前者卻仍聽不到，才輪到查 QCC 端的音訊播放。`音訊 N 幀` 為 1 且之後
  不再增加，就是「沒有麥克風」的正常形狀。
- `LIVE：頻道 N 的音訊積壓超過 4 幀，開始丟棄最舊的整幀`：tick 被拖住或對端太慢，
  聲音會斷斷續續（只記第一次，不洗版）。

### 9.9 `Out of Memory!` 重啟迴圈會讓一切觀測失效——先清出記憶體（2026-11-14 深夜）

QCC.exe 的記憶體檢查（`FUN_140001ef0`，`GlobalMemoryStatusEx`）：**可用 page file
低於總量的 10% 就重啟整個 NVR**（`Out of Memory! (N) xxxMB, yyyyMB` → `Stop NVR 3`）。
11-14 白天 commit 停在 12.3–12.6 GB / 13.9 GB（可用 8–11.8%），QCC 每 40–66 秒死一次：
每條生命只有「cfg=1 探測 → +15 秒 cfg=0 嘗試 → +13 秒 read fail → OOM」，任何比這長的
流程（授權後的串流、解碼器激活）**根本沒有機會發生**。本節前半的「cfg=0 永遠連不到」
就是在這個迴圈裡量出來的。

處置：把分析用後端（Ghidra/REA 的 java，commit ~800 MB）關掉後 commit 降到 10.7 GB
（可用 23%），迴圈立即停止。**下一次觀測前先看 `%TEMP%\helivms-qctek.log`／QCC `.err`
有沒有新的 `Out of Memory!`**——有就先清記憶體，否則結論一律無效。

### 9.10 cfg=0 只為「有頻道被指派到監看牆」的裝置發動——「cfg=0 連不到」結案（2026-11-14 深夜）

記憶體健康後重啟 QCC 的乾淨週期（`.err` 14:12，本機 22:12）：

```
14:12:06  QC_DVR_Aver::Connect OK! 127.0.0.1, 80        ← 我們
14:12:06  QC_DVR_Aver::Connect OK! 60.251.180.241, 80   ← 真機
14:12:07  StartLive! 2 ×2 → GET_LIVE_START cfg=1 ×2      ← 兩台都只做探測
14:12:28  StartLive! 1 → GET_LIVE_START fd=0, cfg=0      ← 只有一台發動串流
（之後 3 分鐘以上：零 read fail、零 OOM、零 Proxy Shutdown——串流鏈存活）
```

`Get-NetTCPConnection` 40ms 輪詢（`tcpwatch5.txt`）：22:12:27.639 SynSent →
22:12:28.136 Established **到 `60.251.180.241:80`**——cfg=0 連的是「頻道有被放到牆上」
的那台。`127.0.0.1`（HeliVMS）**連 cfg=0 都沒發動**：`FUN_180012d10` 的非 2 路徑在
`StartLive!` 之前有閘門——

```c
// FUN_180012d10（param_2 != 2 的排程 tick 路徑）
if (IsMemoryEmpty((void *)((longlong)param_1 + 0x461ec), 0x80)) {
    return;   // 該裝置的 1024-bit 頻道位圖全空 → 連 StartLive! 都不印
}
```

`+0x461ec` 是 **QCC 自己 UI 的「這台裝置要推哪幾路」位圖**（keepalive 的 128-byte
位圖同源，見 §7 第 5 步）。QCC 的監看牆上只有真機的頻道，HeliVMS 的頻道一次都沒被
指派過——所以「cfg=0 永遠到不了 80 埠」**從來不是網路或伺服器的問題**，是 QCC 根本
沒有對我們發動串流。§9.4 的 busy 楔住是另一層（同樣發生在探測槽）。

**結案**：cfg=0 缺口的唯一剩餘動作是**操作員在 QCC 的 live view 把 HeliVMS 的頻道
拖上牆**。之後 QCC 會對 `127.0.0.1:80` 發動同一條 cfg=0 鏈（connect → GET_LIVE_START
→ 挑戰 → SENDCODE → OK → keepalive → FRAM），而這條鏈的伺服器端已在線上完整驗證
（§9.11）。

### 9.11 HeliVMS 部署版的完整 live 鏈線上驗證（2026-11-14 深夜）

對**正在執行的** HeliVMS（`127.0.0.1:80`，MUX 路徑）跑 §7 腳本的完整流程：

```
22:07:51.461  MUX：接受連線（127.0.0.1:55427）→ 分類 34 bytes
22:07:51.461  NEMO ← GET_LIVE_START admin QCV8001_AUTH → 27B 挑戰
22:07:53.466  NEMO ← QCV8001_AUTH_SENDCODE（32hex）→ "OK \0"
22:07:53.467  LIVE：即時影像通道開始（127.0.0.1:55427）
22:07:53.501  QCTEK live：來源已啟動（rtsp://…/live1s1.sdp，pid 16220）
22:07:53.507  LIVE：頻道 0（主碼流）開始輸出
22:08:01.548  LIVE：即時影像通道結束：已訂閱、影像 75 幀、狀態 3 幀、音訊 1 幀、8.1 秒
```

客戶端送出 0x90 keepalive（bit0=1）後 6 秒收到 19,325 bytes 的連續影格資料。
**伺服器端沒有剩餘工作**：HeliVMS ↔ QCC 之間未驗證的只剩「QCC 解碼器激活」
（§9.1–9.3 的 QCC 端變數）與操作員把頻道放上牆（§9.10）。

### 9.13 乾淨重啟後右鍵「監控設備 → 36001」仍不發動 live：再次確認是 QCC 上牆指派（2026-11-21）

先前對 `36001`（QCV8001 (127.0.0.1)）的測試都在 QCC 忙碌／slot 殘留狀態下做，無法排除
「busy 洩漏」（§9.4）的干擾。本輪先把 QCC/QC_Live 全部 kill，再依序啟動 HeliVMS.App
（PID 20500，聽 `52660,8612,5170,80`）與 QCC（PID 2312，`QC_CMS_Class` hwnd 3932646），
等 40 秒穩定後，用真實 Win32 選單手勢（右鍵 → `#32768` 選單 → 方向鍵 → Enter，
不是 `PostMessage(WM_COMMAND)`）點 `36001`。結果：

```
08:16:22  qcc-nav3 -TargetId 36001 → enter sent（選單 highlight 已停在 36001）
          QCC .err size 1147 → 1147（零新增）
          HeliVMS 只有週期性 ALARM_ISALIVE / GET_IOCONFIG(280B) /
          GET_CONFIG_QCTEK(2904B) / GET_AUTH_USER(152B)，無新 GET_LIVE_START
```

**但同一次乾淨啟動的開機探測確實打到了 HeliVMS**（`%TEMP%\helivms-qctek.log` 08:15:00）：

```
08:15:00.411 NEMO ← GET_LIVE_START admin QCV8001_AUTH
08:15:00.413 LIVE：即時影像通道開始（127.0.0.1:64196）
08:15:00.426 LIVE：對端關閉連線（127.0.0.1:64196）
08:15:00.427 LIVE：即時影像通道結束：未訂閱、影像 0 幀、狀態 0 幀、音訊 0 幀、0.0 秒
08:15:00.427 LIVE：判定為探測連線（未送出 keepalive，QCC 的 cfg=1）…
```

也就是說 `127.0.0.1` 這台裝置 **QCC 開機時會做 cfg=1 探測**（HeliVMS 正確辨識並關線），
但右鍵點它不會像 `36002`（真機 60.251.180.241）那樣再補一發 cfg=0 真 live。這與
§9.10 的閘門一致：`FUN_180012d10` 非 2 路徑在 `IsMemoryEmpty(slot+0x461ec, 0x80)`
為真時直接 return，該位圖就是「這台裝置要推哪幾路」的 UI 指派；`127.0.0.1` 沒有任何
頻道被拖上 QCC 監看牆，因此 `StartLive! 1` / cfg=0 永遠不發生。**不是 busy、不是
HeliVMS 回應錯誤，也無法靠改 HeliVMS 設定修正。**

**QCC 本地設定的交叉證據**（`C:\QCTek\QCC\setting\qc_setting.xls`，自建 OLE2+BIFF8
解析器讀出，SST 每筆是 `cch(u16)+grbit(u8)`、BOUNDSHEET 名稱是 `cch(u8)+grbit(u8)`）：

| Device list | B(IP) | C(port) | H(model) | I | J |
|---|---|---|---|---|---|
| 127.0.0.1 | 127.0.0.1 | 80 | QCV8001 | 5 | 10 |
| 60.251.180.241 | 60.251.180.241 | 80 | QCV8001 | 4 | 23 |

`J` 與裝置回報的頻道數吻合：HeliVMS 的 `GET_CONFIG_QCTEK` 回 2904 bytes
＝ `0x18 + 10*0x120`（10 頻道），真機設定匯出則是 23 路真實攝影機（名稱／MAC／IP）。
兩台裝置的 `I` 不同（5 vs 4），但都是同一型號 QCV8001；`Camera list` 工作表在
`qc_setting.xls` 中是空的——QCC 的牆面指派不在這份表，而在各裝置的設定與 UI 狀態。
HeliVMS 的 cfg 匯出（`resource\CfgExport\127_0_0_1(80)\2026_11_14.cfg`）裡 32 個
`eq__j0` 佔位名稱，正是「沒有操作員指派過攝影機」的形狀。

**結論（不要重查）**：乾淨重啟＋真實右鍵手勢仍無法讓 `36001` 對 HeliVMS 發動 live，
再次確認缺口在 QCC 客戶端的「攝影機拖上監看牆」指派，不是 HeliVMS 相容層；唯一的
下一步仍然是操作員在 QCC live view 把 HeliVMS 頻道拖上牆（§9.10、§9.12）。

### 9.14 程式化自動化「拖上牆」不可行：Picker 是空的（2026-11-21）

§9.13 留下的問題是：自主模式下能否用程式完成這個指派，而不要求操作員碰 GUI？
本輪逐層驗證，結論是**做不到**：

**(1) 影像牆沒有任何可程式化控制項。** UI Automation（ControlView）枚舉
`QC_CMS_Class`（hwnd 1770660）只得到右側控制panel按鈕（`即時監控` 33010、
`1分割`～`144分割` 33055–33064、`電子地圖` 33006 等）與一條捲軸；`EnumChildWindows`
同樣只在右側（邏輯座標 x 941–1129）看到 `Button`/`ScrollBar`。左側影像牆（x 0–940）
與攝影機樹完全沒有子視窗、沒有 UIA 元素——全是 `QC_CMS_Class` 自繪。因此沒有
「來源項目」與「目的格位」可供 SendInput 精確拖曳，只能靠螢幕座標盲拖；而本機
RDP 螢幕合成全黑、`PrintWindow` 只抓得到 GDI chrome、模型亦不能讀圖，座標無從取得。

**(2) 唯一的標準控制項是「選擇攝影機」對話框，但它是空的。** Win32 枚舉發現 QCC
預先建立一批隱藏的 `#32770` 對話框，其中 `選擇攝影機`（hwnd 7276042）內含標準
`SysTreeView32`（hwnd 8455692）。以 `ShowWindow(SW_SHOW)` 直接顯示後，UIA 的
TreeItem 數為 0、`TVM_GETCOUNT` 也回 0 —— 沒有任何可選的攝影機。這與
`qc_setting.xls` 的 `Camera list` 工作表空白（§9.13）互不矛盾：QCC 的牆面指派
不在這份表，但 picker 本身也沒有內容可供選取。

**(2a) 右側裝置面板的 6 項樹也是空的。** 即時監看右側（rect 999,88–1119,369）另有
一棵固定的 6 項 `SysTreeView32`（屬於 QC_Live，hwnd 每次重啟會變）。UIA 對它回報
TreeItem=0；改以 `VirtualAllocEx` 在 QC_Live 行程內配置 `TVITEM` 與文字緩衝，再用
`TVM_GETITEMW` 跨行程讀取，六個 root 項目的訊息皆成功（回傳非 0）但文字全是空字串
——這些是沒有內容的 place holder。因此即使改從右側裝置樹下手，也沒有 HeliVMS 頻道
可供程式化選取。這與 (2) 一起排除了「也許某棵標準控制項其實有頻道」的最後一個可能。

**(3) 真實選單手勢選 `36001` 是完全的 no-op。** 用已驗證的 Win32 選單導航
（右鍵 → `#32768` → 方向鍵 → Enter，不是 `PostMessage(WM_COMMAND)`）點
`監控設備 → QCV8001 (127.0.0.1)`（id 36001，state 0x0 = enabled）：highlight
正確停在 36001、Enter 已送出，但 picker 沒有變成可見、tree 仍是 0 項、QCC `.err`
零新增、HeliVMS 只有例行的 `GET_CONFIG_QCTEK`／`GET_AUTH_USER` 輪詢，**沒有任何
`GET_LIVE_START`**。對照 QCC 開機自己對 127.0.0.1 做的 cfg=1 探測仍正常
（§9.13），差別只在於沒有任何頻道被指派到牆。

**結論（不要再試自動化）**：自主模式下無法可靠完成 QCC 的「攝影機拖上牆」——沒有
UIA 控制項可操作、攝影機挑選器是空的、右鍵選裝置也不會開啟挑選器。這不是 HeliVMS
相容層的缺陷，改 HeliVMS 程式碼不會有任何幫助。唯一路徑仍是操作員在 QCC 先建立／
確認攝影機清單，再於 live view 把 HeliVMS 頻道拖到監看牆格位
（§9.10、§9.12、§9.13）。

### 9.16 `GET_CONFIG_QCTEK` 每頻道 record `+0x18` 的位元組保真（2026-11-21）

**新的現場事實**：操作員確認 QCC 連真實 `QCV8001`（`36002`）能正常顯示，連
HeliVMS（`36001`）不能。這推翻了 §9.13／§9.14 原先「只是 QCC 端 cell 指派、不是
HeliVMS 問題」的結案；以下只記錄有線路證據的差異，不把未證實的推測寫成結論。

**黃金抓包的獨立驗證**：用自建 pcapng parser（LINKTYPE_NULL／BSD loopback，不是
Ethernet）解析 `docs/qcc-qcv8001-golden.pcapng`，在單獨的 TCP payload 內找到 15 份
312-byte `QCTEK_RM` config（`0x18` header + 1 筆 `0x120` record），15 份**完全一致**：

```
 hdr: 51 43 54 45 4b 5f 52 4d 1c 3b 34 01 00 00 00 00 ff ff ff ff 01 00 00 00
 rec +0x18（絕對 0x30）: 02 00 00 00        ← 真機所有 15 份都是 2
 rec flags +0x00       : 01 00 01 01 01 01 00 01
```

目前仍連得上的真機（23 頻道）在同一欄也是 2；金抓包與目前真機在這一欄一致。
`tests/HeliVMS.Qctek.Tests/GoldenCapture.cs` 的 `ConfigPayloadBase64` 原本是
`…0x30 = 0`，也就是**測試常數遷就了 `QctekPayloads.Config()` 沒有寫這一欄**（回 0），
而不是照抄真機——已直接以程式從 pcap 抽取位元組寫回，round-trip 驗證
`written len 312 byte0x30 2 EQUAL pcap True`，不再手抄 base64。

**修正**：`QctekPayloads` 新增 `ConfigRecordStreamCount = 2` 與
`ConfigRecordStreamCountOffset = 0x18`，每筆 record 都寫入 u32（不是只寫第一筆）。
該欄語意未反編譯出來，不要當成頻道編號或旗標去「算」；照抄真機是唯一有證據的
選擇。新增護欄 `每筆頻道記錄的串流數欄都照抄真機為二()` 用絕對位移 `0x30 + i*0x120`
逐筆檢查（引用常數會讓錯的常數自己也通過；單頻道 golden 抓不到「只寫第一筆」）。
突變驗證：把常數改回 0 時，新護欄與既有 golden 逐位元組測試都在位移 48 變紅；
還原後 311 測試全綠、全方案 build 成功。

**線路驗證**：完整重啟 HeliVMS（PID 18508，聽 `54237,8612,5170,80`）與 QCC
（PID 148／QC_Live 2284）後，直接向 `127.0.0.1:80` 抓 `GET_CONFIG_QCTEK` 回傳
2904 bytes＝`0x18 + 10*0x120`，逐筆 `+0x18 u32=2`、`flags=01 00 01 01 01 01 00 01`
——與真機同欄一致。

**REA 只證明「欄位被讀取」，沒有證明 live 因果**：`QC_IPCAM_Aver.dll` 的
`dvrProxy::GetConfig_QCV8001`（`0x1800030d0`）呼叫 `GetConfig_QCV8001_Old`
（`0x180002f50`），後者把解析後 config 結構的每頻道 u32（`lVar2+0x28`，stride
`0x20`）抄進 QCC 內部 record（`puVar5 = lVar3+0xd2`，stride `0x120`）的 `+0x16`
（`*(puVar5 + 0x16) = *puVar6`），接著把名稱 `qc_wcscpy` 到同一 record 的 `+0x1a`
（`lVar3+0xec`）。注意內部 record 的位移與線路 record 差 2 bytes，不要照抄線路的
`+0x18`／`+0x1C`。所以該欄的確會被 QCC 保存，不是無用填充。

**自動化的重現限制，不是兩台對等的證據**：操作員已確認 `36002`（真機）**能顯示
即時畫面**。乾淨重啟後我的自動化情境不論修正前後都只讓 QCC 對**兩台**印 `cfg=1`
探測（log delta 1103 bytes，`StartLiveReq 0, 1, 1`），沒有重現 `cfg=0`／
`StartStream`——這只能說自動化沒能重現操作員讓 36002 顯示的那個時刻（§9.13～
§9.15：cell 指派／右鍵／拖上牆等 gesture 在自主模式下都無法可靠完成），**不能據以
否定 36002 可見這件事實，更不能把兩台當成在自動化下同樣不可見**。所以在看到 QCC
對 `127.0.0.1:80` 送出 `cfg=0`，且 HeliVMS 的 `%TEMP%\helivms-qctek.log` 出現
「已訂閱」與持續增加的影像幀數之前，**不能宣稱這個修正已讓 QCC 能看 HeliVMS**，
也不能排除黑畫面另有原因。真正的 live 閘門仍在 `FUN_180012d10` 的
`IsMemoryEmpty(+0x461ec, 0x80)`（§9.10、§9.15）；若要繼續查因果，需要能可靠觸發
QCC 對 HeliVMS 發出 `cfg=0`，或重新 attach Frida 追該 128-byte 位圖是誰填入的。

**不要改回去的事**：①不要把 golden 常數改回 `0x30 = 0` 去配合沒有寫入的實作——那是
把證據改成實作；②不要把 `+0x18` 猜成別的值（真機 15 份抓包與目前 23 頻道真機都為
2）；③本節只是位元組保真，未授權據此改編碼參數、推流鏈、WHEP 或保留策略。

### 9.17 逐實例 consumer 派發證明：兩台裝置都在串流，缺口只在 QCC UI 註冊（2026-11-21）

§9.15 的「600+ 幀」是兩個 `QC_DVR_Aver` 實例的**總和**，無法回答「HeliVMS 那一台到底有沒有
出影格」。本輪改用**每台一個獨立 consumer + 獨立計數器**重做，這才把因果釘死。

**環境**：乾淨重啟 HeliVMS.App（PID 20596）與 QCC（PID 19136／QC_Live 4292），
`.err` 只到 `StartLive! 2`／`GET_LIVE_START cfg=1` ×2（兩台都還在探測），沒有 OOM 迴圈。
Frida 17 attach QC_Live，用 vtable RVA `0x1ac20` 掃出 2 個實例
（`this=0x1baee066320 / slot=0x1baee358f68`、`this=0x1baee066390 / slot=0x1baee42b6e8`），
對**每台**呼叫 `StartStream(this, 0, cb_i, ctx_i, 0)`，兩台都回 `ok=1`、`count=1`。

**結果（10 秒取樣，`dispatch=[實例0, 實例1]`）**：

| tick | dispatch 實例0 | dispatch 實例1 | `readQCV8001frame` 累計 |
|---|---|---|---|
| 1 | 1 | 0 | 4 |
| 4 | 22 | 65 | 363 |
| 7 | 87 | 135 | 876 |
| 10（結束） | **133** | **206** | **1339** |

兩條讀取路徑都有活動（`readByArg`：`0x1baee4517e8` 937 次、`0x1baee37f068` 402 次），
不是只有一台在送。也就是說：**任一台只要有 consumer 被註冊，就會立刻開始並持續派發 FRAM**。
先前 §9.13／§9.15 觀察到的「HeliVMS 只有 cfg=1、沒有 cfg=0」因此不是 HeliVMS 串流失敗，
而是它的 `+0x461ec` 位圖從未被 QCC UI 填過——位圖一填，`FUN_180012d10` 就會發動同一條鏈。

**靜態側的補充（REA，`QC_IPCAM_Aver.dll` sha256 `13aaaaf5…`）**：

- `QC_DVR_Aver::StartStream`（`0x180011b10`）真實簽名是
  `bool StartStream(int device, void(__cdecl*)(__QC_MEDIA__DATA*, void*, qc_timeval*), void* ctx, int channel)`；
  `device` 必須 0..2，`channel` 必須小於該裝置的頻道數，第一個 channel 才會設 `+0x461ec` 位元。
  所有 incoming references 都是 DATA（vtable `0x18001ac78` 等），**沒有靜態 caller**——UI 是透過
  virtual dispatch 呼叫，所以「靜態追 caller 找真實 display callback」這條路本身不存在。
- 派發端 `FUN_180013330`（`0x180013330`）對 3 個 consumer slot 逐個呼叫
  `callback(mediaData, context, qc_timeval*)`；QCC 自繪牆要顯示，靠的就是它自己的
  `mediaData → cell` 處理，不是我們能從外部偽造的一包幀。

**頻道身份也已排除**：HeliVMS 線上 `GET_CONFIG_QCTEK` 的 10 筆 record 名稱是
`eq__j01`…`eq__j10`（各自獨立，不是重複的佔位字串），`+0x18 u32=2`、`flags` 與真機同欄一致。
「QCC 認不出 HeliVMS 頻道所以挑選器是空的」沒有線路證據。

**不強做的推論**：本輪也試過重放 golden capture 的客戶端位元組去抓真機 23 頻道設定，
因 nonce 不同得 `Login Failed`；這只是重現方法不足，不是真機拒絕 HeliVMS 那套協定。
不要據此改摘要或猜密碼——`QctekAuthDigest` 是伺服器端驗證的實作，不是客戶端 nonce 的來源。

**結論（本節只更新證據強度，不改處置）**：HeliVMS 的推流鏈、協定位元組與頻道清單都已被
即時對照證明與真機同形；唯一尚未通過的環節是 QCC 自己對 `36001` 呼叫 `StartStream`
註冊 display consumer，而那是 §9.14 已證實自主模式無法可靠完成的 UI gesture。
在看到 QCC 對 `127.0.0.1:80` 送出 `cfg=0` 且 `%TEMP%\helivms-qctek.log` 出現「已訂閱」
與持續增加的影像幀數之前，**不宣稱 QCC 已能看 HeliVMS**，也沒有據此改 HeliVMS 程式碼的理由。

### 9.18 自主模式最後一哩已被 QCC 自己打通：真 UI consumer 註冊與幀派發（2026-11-22，Frida + 日誌）

本輪把 §9.17 留下的「只能靠 UI gesture」往前推了一步：**完全沒有使用者拖曳**，
QCC 自己的 AutoScan 就完成了 display consumer 註冊與幀派發。三件獨立證據：

**① 自動登入（解掉「沒有帳號就卡在登入窗」）**：設
`HKCU\Software\QCTek\QCC\Advanced\AutoLoginAccount = admin` 後重啟，QC_Live 登入對話框消失、
出現 `QC_CMS_Class` 主視窗，`QCC.log` 緊接出現 `StartLive!`／`GET_LIVE_START`。
REA（`QC_Setting\decompiled\functions.txt`，`QC_Setting_User::AutoLogin`）證實非 RC 路徑
`FindAccountIndexByName(param_1) >= 0` 就直接登入、不驗密碼；`AutoLoginPassword` 只用於 RC 分支。
不需要明文密碼。

**② QCC 自己註冊真 UI consumer**（QC_Live PID 23752）：Frida attach 後
`QC_IPCAM_Aver.dll` 的 `StartStream`（RVA `0x11b10`）被 QCC 自己呼叫：
`StartStream(this=0x1fb7ea1b580, dev=1, cb=0x7ffecf033ac0, ctx=0x1fb1169be70, stream=0/9, ret=1)`。
callback 落點 `moduleOf(cb) = QC_Stream.dll+0x3ac0`——**就是自繪牆的真 UI 回呼，不是我們塞的假回呼**。
hook 該回呼後呼叫數約 6 秒內 `8 → 27 → 172 → 340 → 516` 持續上升，
dump .arg0/.arg1 的 frame 結構長度欄在 `0x13 / 0x31c / 0x14 / 0xba` 之間變化（確為逐幀資料）。
這直接推翻 §9.17「自主模式無法可靠完成 UI gesture」——AutoScan 自己就會做。
（probe 只是 QCC 的第一步；§9.12/§9.15 盯的 `slot+0x261c0/8/d0` 是 stream 0/1/2，
本次註冊的是 `slot + 9*0x80 + 0x261c0`，所以那三格仍為 0 不矛盾。）

**③ probe → 真 live 的確切分界**：成功那一輪 `%TEMP%\helivms-qctek.log` 與 `QCC\log\20261122.err`
對照如下（時間相差 8 小時是兩邊時區不同）：

| 本地 HeliVMS 時間 | QCC err 時間 | 事件 |
|---|---|---|
| 10:01:18 | 02:01:18 | `Connect! 2, 0, 0,…`（probe）→ `GET_LIVE_START cfg=1`，HeliVMS 判定為探測、**不推串流** |
| 10:01:47 | 02:01:47 | `Connect! 1, 1, 1,…`（真 live 連線）→ `GET_LIVE_START cfg=0` → HeliVMS 解析來源 `rtsp://60.249.37.202:554/live1s2.sdp`（pid 3700），頻道 0 子碼流開始輸出 FRAM |
| 10:01:52–58 | — | AutoScan 續開頻道 1/2/3，各自 `來源已連線` + `開始輸出` |

也就是說 `cfg=1` 是 QCC 的便宜探測，`cfg=0` 才是真的要看；開真 live 時 QCC 會**另開一條**
`Connect! 1` 連線，不是把 probe 升級。註冊 consumer 與幀派發就發生在這條真 live 路徑上。

**兩個不是缺陷、但會誤導判讀的現場事實**：

- `SetDisplay lock fail!`（`QC_Display\qc_display.cpp:125`，`FUN_180021430`）是 QC_Display
  每個 window 一個 slot 的**過期鎖**（上一輪幀拷貝被中斷，slot 卡在 1 沒變 2），60 秒才印一次。
  成功那一輪在真 live 開始後也出現過，stuck 那一輪在開頭出現——它與成敗無關，
  是 RDP 無顯示驅動環境下的雜訊，不要當成 HeliVMS 的錯。
- RDP/GPU 環境下**影像是 overlay**，PrintWindow 只抓得到 UI 外框
  （`qcc-printwindow.png` 1128×752，mean `[6.41,2.44,5.42]`、stddev ≈18、只有 6 色），
  無法用桌面截圖證明畫素。要證明影像請用 Frida 看 callback 收到的 frame 位元組，
  不要用 PrintWindow 的結果下「黑屏」結論。

**再現性仍不穩定（QCC 客戶端問題，非 HeliVMS）**：同一組設定
（`AutoLoginAccount=admin`、`ImmedSelAll=1`、`ImmedChannels` 選 device 2 的 ch0–6、
`AutoScanEnable=1`、`AutoScanPeriod=10`）四次重啟只有第一次在 ~29 秒後自己走到 `cfg=0`；
其餘停在 `Connect! 2` / `cfg=1` 探測，每 ~15 秒重連一次（部分伴隨 `SetDisplay lock fail!`）。
這段是在 QCC 的 AutoScan／display 選擇層，HeliVMS 對 `cfg=1` 的正確處置就是不推串流。
**因此不據此改 HeliVMS 程式碼**；HeliVMS 端的推流、位元組、頻道清單已與真機同形（§9.16/§9.17）。

**本節新增的可查檔案**：`%TEMP%\opencode\qcc_observe_consumer2.js`（StartStream + 真回呼計數）、
`qcc_callback_bytes.js`／`qcc_callback_nal.js`／`qcc_nal_deep.js`（回呼位元組／NAL 掃描）、
`run_qcc_nal_deep.py`（重啟 + 早掛 hook + 走一輪 AutoScan 的驅動）、
`qcc-printwindow.png`（PrintWindow 只抓到 UI 的證據）、
`qcc_nal_deep_result.jsonl`（本次 stuck 輪的結果：`cfg0=False`、consumer 未註冊）。


### 9.19 自主模式收斂：手動點 127.0.0.1 進入 cfg=0，callback 收到完整 SPS/PPS/IDR（2026-11-22，Frida）

承接 9.18 留下「consumer 已註冊但無法目視驗證畫素」的缺口。本輪用本機 QCC（Session 1）重現並補上最後一塊證據：

**操作方法**：HeliVMS App 先啟動（PID 26492），再 `Start-Process C:\QCTek\QCC\bin_release\QCC.exe` 啟動 QCC；`AutoLoginAccount=admin` 直接進 `QC_CMS`。AutoScan 又只停在 `cfg=1`（`05:58:41` 的 `StartLive! 2` / `GET_LIVE_START cfg=1` 兩次），**使用者手動點 127.0.0.1 裝置後立刻進入真 live**：

| HeliVMS 本地時間 | QCC err 時間 | 事件 |
|---|---|---|
| 14:30:10 | 06:30:10 | `Connect! 1, 1, 1, 1, 0, -10` → `StartLive! 1` → `GET_LIVE_START fd=0, cfg=0` |
| 14:30:14 | 06:30:14 | `Connect! 0, 1, 1, 1, 0, -10` → `StartLive! 0` → `GET_LIVE_START fd=1, cfg=0` |
| 14:30:56 | — | 頻道 8 主流開始解碼、送往 `127.0.0.1:60800` |
| 14:30:58 | — | 來源 `rtsp://60.249.85.192:554/live1s1.sdp`（pid 14992） |
| 14:31:08 | — | 頻道 9 主流／子流（`211.72.229.97`）|
| 14:31:13–16 | — | 頻道 0 主／子流（`60.249.37.202`）|

**決定性證據（Frida 直接 hook `QC_Stream.dll+0x3ac0`，不再依賴 9.18 的 `StartStream` 註冊瞬間）**：8 秒內 callback 收到 225 次幀呼叫，frame offset `0x20` 指向標準 H.264 Annex-B payload，NAL 類型分佈：

| NAL type (byte) | 次數 | 意義 |
|---|---|---|
| `67` | 2 | SPS（序列參數集）|
| `68` | 2 | PPS（圖像參數集）|
| `65` | 2 | IDR 關鍵影格 |
| `61` / `21` | 221 | 一般 slice |

frame 長度欄量到 19 / 69 / 3066 / 6349 bytes（真實可變影像框，非固定空框）。**SPS + PPS + IDR 都已送達 QCC 顯示 callback**，即 QCC 已有解碼第一張圖所需的完整資料。

**結論**：HeliVMS 端的串流、位元組、時序、關鍵影格全部正確；剩餘「畫面上看到影像」這一步在 RDP／遠端遙控環境無法目視驗證（PrintWindow 只抓到 UI overlay，見 9.18），必須在有實體顯示的環境用眼睛確認。這不是 HeliVMS 的缺陷。

**本輪新增工具**：`%TEMP%\opencode\qcc_live_nal_probe.js`（直接 hook `QC_Stream.dll+0x3ac0`，解決 9.18 腳本須在 `StartStream` 註冊瞬間附上的時機限制）、`run_qcc_live_nal_probe.py`。

### 9.20 0-5／B4 結案：`nvr_live.cpp`／`remote_channel.cpp` 不是預覽解析器；FRAM 解析與激活條件在 `QC_IPCAM_Aver`（2026-12-25，REA）

本節處理 `REMAINING-WORK.md` 第 0 批 0-5／B4「QC_Live 預覽解析器 REA（`nvr_live.cpp`／`remote_channel.cpp`）」。結論先講：**這兩個檔名在 `QC_Live.exe` 裡只承擔監看視窗／監看牆／遠端通道版面的 UI 與通道對應，沒有預覽解析器**；QCV8001 live 的 FRAM 解析、狀態機與「什麼時候才會開始解析」的閘門都在 `QC_IPCAM_Aver.dll` 的 `QC_DVR_Aver`／`dvrProxy_live`，不在 `QC_Live.exe`。因此 0-5 以「定位到外部模組、不改 HeliVMS 產品碼」結案。

**素材與版本（先講清楚，避免把 2024 runtime 位址套到 2026 REA）**：

| 模組 | QCV8001 REA 目標（2026-04-07） | QCC runtime（2024-10-07） |
|---|---|---|
| `QC_Live.exe` | 319,832 bytes，sha256 `ee220131…` | 366,344 bytes，sha256 `d8dac077…` |
| `QC_IPCAM_Aver.dll` | 197,976 bytes，sha256 `c78c1f5e…` | 177,416 bytes，sha256 `13aaaaf5…` |
| `QC_Stream.dll` | 115,544 bytes，sha256 `07b6bec8…` | 100,104 bytes，sha256 `5951bc3b…` |
| `QC_Display.dll` | 452,440 bytes，sha256 `194257aa…` | 368,392 bytes，sha256 `148b1242…` |
| `QC_Codec.dll` | 93,016 bytes，sha256 `4d5d6e7d…` | 78,088 bytes，sha256 `d792e9de…` |

- `D:\sdk\rea\QC_Live`、`QC_IPCAM_Aver`、`QC_Stream` 等 REA 素材的目標是 `C:\QCTek\QCV8001\bin_release`（2026-04-07）；QCC 執行時在 `C:\QCTek\QCC\bin_release` 自帶一份 2024-10-07 的模組（DLL 搜尋順序以應用程式目錄優先）。
- 因此 §9.17／§9.18／§9.19 的 Frida 位址（`QC_DVR_Aver::StartStream` RVA `0x11b10`、callback `QC_Stream.dll+0x3ac0`）是 **2024 runtime** 的；2026 REA 的 `QC_DVR_Aver::StartStream` 在 `0x180014430`，而 `QC_Stream.dll+0x3ac0` 落在 `ConvertHCamAI2Info`（`0x1800038b0–0x180003c11`）體內，不是獨立回呼。兩版同結構但位移不同：2024 `+0x461ec`／`+0x261c0` 對應 2026 `+0x46264`／`+0x26238`（差 `0x78`），可互相對照，**不可直接把 2026 位址拿去 hook 2024 runtime**。
- 2024 `QC_Live.exe` 與 2026 `QC_Live.exe` 都有 `nvr_live.cpp`／`remote_channel.cpp` 字串，且兩版都**沒有** `QC_IPCAM_Aver`、`dvrProxy`、`GET_LIVE_START`、`AUTH_SENDCODE`、`StartStream` 字串；`FRAM` 的命中只是 `CFrameWnd`／`DefaultFrameBufferLength`。

**`QC_Live.exe` 的 `nvr_live.cpp`／`remote_channel.cpp` 到底做什麼（2026 REA，497 函式）**：

- 引用 `nvr_live.cpp` 的只有 4 個函式：`FUN_14000aed0`、`FUN_14000b3e0`、`FUN_14000b7a0`、`FUN_14000fab0`。引用 `remote_channel.cpp` 的只有 8 個：`FUN_140001220`、`FUN_140001380`、`FUN_140001710`、`FUN_1400019d0`、`FUN_1400081e0`、`FUN_14000c030`、`FUN_14000c220`、`FUN_1400155a0`。它們的呼叫面全部是 UI／版面／設定：
  - `FUN_14000aed0`（`nvr_live.cpp:0x2a`）：`modeless_monitor::Create`／`GetWinHandle`、`QC_UsageHabit::GetDispMonitors`／`GetDispMonitorInfo`／`GetCenterMonitorIdx`（建立監看視窗）。
  - `FUN_14000b3e0`（`nvr_live.cpp:0x3d–0x4b`）：`QC_Advanced::isForceBackground`／`isWebServerOnly`、`QC_Setting_Accessory::GetCameraInfo`、`QC_SetInteligent::GetInteligentSetting`、`QC_Timer`（初始化設定／計時器）。
  - `FUN_14000b7a0`（`nvr_live.cpp:0x7a–0x8a`）：`QC_Reg` 讀 `AutoLoginAccount`、`DisplayClock`、`DisplayClockColor`、`lastAccount`（設定載入）。
  - `FUN_14000fab0`（`nvr_live.cpp:0x592`）：`QC_Setting_Lic::isLocalSystems` 等（本機／CMS 模式判斷）。
  - `FUN_140001220`：把最多 `0x1000` 個 int 抄進 `+0x5014`（通道／版面資料）；`FUN_140001710`、`FUN_1400019d0`、`FUN_14000c030`、`FUN_14000c220`、`FUN_1400081e0`、`FUN_1400155a0`：`ConvertSplitMode`、`GetSplitChannels`、`CalcRect`、`QC_UsageHabit::GetCameraGroupInfo`／`QueryVirtialMonProp`、`QC_Setting_Accessory::GetCameras`／`GetCameraInfo`（分割模式、視窗矩形、頻道到格子的對應）。
- 這些函式**沒有** `recv`／`WSARecv`／`socket` 呼叫，也**沒有** `FRAM`／`GET_LIVE_START`／`AUTH_SENDCODE`／`H264` 字串；整個 `QC_Live.exe` 的 `functions.txt` 中 `FRAM`、`GET_LIVE`、`AUTH_SENDCODE`、`recv`、`WSARecv`、`H264` 都是 0 次。
- `QC_Live.exe` 的匯入也對不上解析器：
  - `QC_Stream.dll` 只有 9 個匯入：`GetScrollPages`、`ConvertHCamFaceRecog`、`ConvertHCamAISet`、`AIParserLoadAllString`、`ConvertHCamPEInfo`、`ConvertHikAIInfo`、`ConvertHCamAI2Info`、`GetSplitChannels`、`ConvertHCamEDInfo`——全是版面／AI 顯示輔助，沒有 `StartStream`／`ReceiveFrame`。
  - `QC_Display.dll` 7 個：`initial_display`／`destroy_display`／`CalcRect`／`GetColor`／`SetSystemVolume`／`rotation_counter_clockwise`／`get_scaling_ratio`。
  - `QC_Codec.dll` 2 個：`initial_decode_multi`／`destroy_decode_multi`。
  - `QC_Center.dll` 有 `QC_Center::InitialLive`；`QC_Live.exe` 沒有匯入 `ws2_32.dll`／`WININET`／`WinHTTP`，也沒有匯入 `QC_IPCAM_Aver.dll`。
- `FUN_1400072d0`（`isLocalSystems` 路徑）才是 live 初始化：`FUN_140007220`（`initial_display`）→ `initial_decode_multi` → `QC_Center::InitialLive` → `QC_NVR_Server::StartServer` 等；真正取流／解析在 DLL 內。
- 所以「`nvr_live.cpp`／`remote_channel.cpp` 內有 QCC 預覽解析器」的假設不成立；把這些函式當 parser 去追或改都不會得到 live 行為。

**真正的 QCV8001 live 解析器與激活條件（2026 REA，`QC_IPCAM_Aver.dll`）**：

`QC_DVR_Aver` 物件內嵌 `dvrProxy_live`（建構於 `+0x26100`，`FUN_1800134a0`／解構 `FUN_180013580`），由 `ReadDVR` 計時器 `FUN_1800158e0` 驅動。整條鏈如下（位址為 2026 版）：

1. **顯示 consumer 註冊（第一個閘門）**：`QC_DVR_Aver::StartStream`（`0x180014430`）要求 device `0..2`、channel 小於頻道數、該頻道 `+0xd0`／`+0xd2` 旗標非 0，才把 channel 位元設進 `+0x46264` 的 1024-bit 位圖，並把 callback 寫到 `+0x26238 + ch*0x80`、context 寫到 `+0x26250`、時間戳指標 `+0x26268`、present byte `+0x26278 = 0`；`StopStream` 註銷。**沒有這個註冊，就沒有後續 live。**
2. **ReadDVR 閘門**：`FUN_1800158e0` 開頭 `if (param_2 != 2 && IsMemoryEmpty(param_1+0x46264, 0x80)) return;`——非 probe 路徑在頻道位圖全空時直接返回，不會印 `StartLive!`、不會送 `cfg=0`。這與 §9.10 的 2024 `+0x461ec` 是同一個閘門（位移差 `0x78`）。`param_2 == 2` 時則看 `*(short*)(+0x46232) == -1`（連線未就緒）先返回。
3. **連線與回呼安裝**：`FUN_180016030` 做 `dvrProxy::InitialProxy` 與 `dvrProxy::ClientCallback`；`FUN_180016300` 的 case 4（StartLiveReq）在 `param_2 == 0` 時寫入 `*(code**)(+0x26168) = FUN_180015f30`（frame callback）與 `*(longlong*)(+0x26170) = param_1`（context）。2026 版 `dvrProxy_live::SetFrameCB`（`0x180006a80`）是未被任何函式呼叫的 export；實際註冊就是上述直接寫欄位。
4. **狀態機**：`dvrProxy_live::ProcessCallback`（`0x180006c40`）：state 3 → `StartLive`；state 0x10 → `GetLive`（`readQCV8001frame` 讀 FRAM）；state 5 → `GetFrame`（Aver IPC 的 `GET_FRAME` 文字協定，`ParserFrameInfo`→`SplitIFrame_H264`／`SplitIFrame_Mpeg4`，這條不是 QCV8001）。
5. **協定分支**：`dvrProxy_live::StartLive`（`0x180006cf0`）先看 `ks+0xe68d0`：`*(int*) == 0x38564351`（"QCV8"）才進 QCV8001 分支；接著 `QCV8001_WIN7` 完整字串比對（`0x5f31303038564351` + `0x374e4957`）與 `QC_Advanced::isLimitBandwidth()` 做 OR，結果為 0 才呼叫 `StartLive_QCV8001`（`0x180008210`），否則落到 `StartLive_EH`（`GET_VIDEO_START`）。也就是說，**`QCV8` 前綴、不是 `QCV8001_WIN7` 變體、且未限頻** 才是 `StartLive_QCV8001`；`QCV8001_WIN7` 或限頻走 EH；非 `QCV8` 才看 `NV7.3`→`StartLive_NV`，其餘也是 EH。（2026 反組譯 `0x180006d10–0x180006d68` 確認此分支。）
6. **握手**：`StartLive_QCV8001` type 0 送 `GET_LIVE_START %s QCV8001_AUTH`；type 2 讀挑戰（長度需 `< 0x21`）→ `BeforeQCV8001Authorization` 送 `QCV8001_AUTH_SENDCODE`。
7. **FRAM 解析**：`GetLive`（`0x180008910`）→ `readQCV8001frame`（`0x1800086d0`）：要求 `param_2 == 2`；8-byte 標頭為 `"NO DATA"`（`0x41544144204f4e`）回 `-200`（清讀取緩衝、不算斷線）；為 `"FRAM"`（`0x4d415246`）才解析；`status != 0` 是 8-byte 狀態幀（media type 7、`media+0x28 = status`）；`status == 0` 時依 8/0x40 header、block1/block2/video 長度算出 `__QC_MEDIA__DATA` 並回傳；其他標頭回 `-100`（斷線）。`GetLive` 在非 `-200/0/-100/-1/-2/-3` 時呼叫 `this+0x68`（`FUN_180015f30`）。
8. **派發到 consumer**：`FUN_180015f30` 檢查 media type 在 `{1,2,5,8}`（`0x126` bitmask）、channel `< 0x400`；type 1 寫時間戳與 present flag；再對 `ch*0x80 + 0x26238` 的 3 個 consumer callback 派發（context `+0x26250`、時間戳 `+0x26268`）。這與 §9.15／§9.17 在 2024 runtime 看到的三槽 callback 是同一結構。

**因此「激活條件」是**：①裝置已加入 QCC 且至少一個頻道被指派到 live 畫面（`QC_DVR_Aver::StartStream` 設 `+0x46264` 位圖；2024 為 `+0x461ec`）→ ②`ReadDVR` 連線與 `StartLiveReq` 完成、frame callback 已安裝 → ③裝置版本前綴 `QCV8` 且不是 `QCV8001_WIN7`、未限頻，走 `StartLive_QCV8001` 並完成 challenge／`QCV8001_AUTH_SENDCODE`／`OK` → ④伺服器依 keepalive 位圖推 `FRAM`，且 `readQCV8001frame` 收到合法 `FRAM` 標頭 → ⑤`FUN_180015f30` 的 media type／channel 條件與 consumer callback 存在。任何一項不成立，`readQCV8001frame` 根本不會被叫到，或叫到也回 `-100/-200` 而不會進顯示層。

**與先前 §9.18／§9.19 的關係與限制**：

- §9.18／§9.19 已在 2024 runtime 以 Frida 證明：QCC 自己會呼叫 `StartStream` 註冊真 UI consumer，`QC_Stream.dll+0x3ac0` 收到含 SPS/PPS/IDR 的 H.264 Annex-B。本節只是把「解析器在哪、激活條件是什麼」用 2026 REA 靜態釘死：**解析器在 `QC_IPCAM_Aver!dvrProxy_live`（`readQCV8001frame`／`GetLive`），不在 `QC_Live.exe` 的 `nvr_live.cpp`／`remote_channel.cpp`**。
- 版本限制：2024 runtime 的 `QC_Stream.dll+0x3ac0` 在 2026 REA 落在 `ConvertHCamAI2Info` 內，現有 2026 素材不足以把它映射成 2026 的哪個回呼；若要做執行期對照，必須用 QCC 實際載入的 2024 模組重新反編譯，或在 attach 時以該次模組 base 的相對位移定位，不能直接引用 2026 位址。
- 沒有新增硬體／現場依賴；但「QCC 畫面上看到影像」仍受 §9.18 的 RDP overlay／PrintWindow 限制，需實體顯示環境目視。本節不改變 HeliVMS 程式碼，也不宣稱 QCC 已能顯示 HeliVMS。

**不要改回去的事**：①不要把 `nvr_live.cpp`／`remote_channel.cpp` 當成 parser 去改或加碼；②不要把 2026 REA 位址直接套到 2024 runtime 的 hook；③不要把 `+0x46264`（2024 `+0x461ec`）的 UI 位圖當成 HeliVMS 可以從伺服器端偽造的狀態；④不要據此改推流鏈、FRAM 格式或保留策略——§9.18／§9.19 已證 HeliVMS 推流端正確。

### 9.21 0-1 自主前推：2026-12-14 Crash.dmp 解析（非 OOM）與 QCC 5.5 秒關線樣本（2026-12-25）

承接 §9.20 之後，依 `REMAINING-WORK.md` 第 0 批順序處理 0-1（QCC A1）。本輪沒有操作員，但機器上已有 `C:\QCTek\QCC\log\Crash.dmp`（528,100,893 bytes，2026-12-15 02:54 本地）與 `%TEMP%\helivms-qctek-playback.log`，先把可自主回答的部分做完。

**一、Crash.dmp 已經回答「Player Crash 是不是 OOM」：不是。**

用 `scripts/qcc-crash-dump-summary.py`（本輪新增，純 Python 標準庫解析 MDMP）讀出：

| 欄位 | 值 |
|---|---|
| dump 時間 | `2026-12-14T18:54:24Z`（本地 `2026-12-15T02:54:24+08:00`） |
| 程序 | `QC_Playback.exe`，PID 14948（2026-12-14T18:51:47Z 建立） |
| 模組數 | 147；唯一 EXE 為 `C:\QCTek\QCC\bin_release\QC_Playback.exe` |
| 例外 | `0xc0000005 EXCEPTION_ACCESS_VIOLATION`（flags=0） |
| 執行緒 | TID 25052 |
| RIP | `0x7fff92125c25` = `kernel32.dll+0x65c25` |
| 存取 | write，fault address `0x000000b88db0e368` |
| RSP／RBP | `0x6b557025c0`／`0x6b55702640` |

- `kernel32.dll+0x65c25` 反組譯是 `mov word ptr [rdx], ax`；函式起點 `kernel32+0x65bfc` 先檢查 `[rcx+8] < 0x641`（1601）再拷貝日期／時間欄位，屬 Windows 的日期時間轉換 helper。`rdx`（也就是 caller 傳入的 destination）是 `0xb88db0e368`，不是合法映射記憶體；source `rcx` 則是合法 heap 位址。這是**寫入野指標**，不是配置失敗。
- 崩潰執行緒堆疊（從 RSP 往上）前段是 `kernel32+0x64304` → `user32`／`comctl32` → `mfc140u`，再往下有 `NVRPlayback.dll+0x1d608`、`+0xe376`、`+0xe330`、`QC_Playback.exe+0x78e4`／`+0x15666` 等（完整前 30 個命中見腳本輸出）。也就是說，**崩潰的是回放子程序 `QC_Playback.exe` 的 UI 執行緒**，不是 `QC_Live.exe`；`20261214.err` 的 `Stop NVR 3: Player Crash '18:54:33'` 是 `QC_Live` 對子程序死亡的記錄，時間與 dump 吻合（log 時間為 UTC，dump 寫入於 18:54:24Z、log 18:54:33）。
- `20261214.err` 全檔 `Out of Memory` 出現 **0** 次；同一段 `{Mem}` 記錄的 `WorkingSet` 約 527–529 MB，`Physical` 總量 7.7–9 GB。`Crash.dmp` 是 528 MB 的完整記憶體 dump（MDMP），但例外碼是 access violation，不是 OOM／`bad_alloc`。**A1 的第一個問題（是否 OOM）已有答案：不是 OOM；是 `QC_Playback.exe` 的 access violation。** 需要 QCC 端符號／崩潰 dump 才能繼續定位是哪個 UI 控制項的指標壞掉，這不在 HeliVMS 端。

**二、playback log 量到 QCC 對掛住的 READFILE 約 5.5 秒就關線重試（A4 的候選樣本）。**

`%TEMP%\helivms-qctek-playback.log`（2026-12-17 14:05–14:07，本地時間）有一段重複樣本：QCC 開連線 → `OPENFILE` → `SEEKFILE`（目標在目前錄影內容之後）→ `READFILE` → HeliVMS `TryHoldForLiveEdge` 掛住等內容（log 寫「最多 30.0 秒」）→ **約 5.5 秒後 QCC 關線** → 約 0.8 秒後以 +6 秒的新目標重開，重複十幾次。樣本：

| PB | hold 開始 | 對端關閉 | 間隔 |
|---|---|---|---|
| #10 | 14:05:45.624 | 14:05:51.123 | 5.499s |
| #11 | 14:05:52.671 | 14:05:57.923 | 5.252s |
| #13 | 14:06:05.357 | 14:06:11.376 | 6.019s |
| #14 | 14:06:11.383 | 14:06:16.891 | 5.508s |
| #15 | 14:06:18.025 | 14:06:23.542 | 5.517s |
| #16 | 14:06:24.946 | 14:06:30.467 | 5.521s |
| #17 | 14:06:31.871 | 14:06:37.376 | 5.505s |
| #18 | 14:06:38.778 | 14:06:44.543 | 5.765s |
| #19 | 14:06:45.697 | 14:06:51.463 | 5.766s |
| #20 | 14:06:52.624 | 14:06:58.132 | 5.508s |
| #21 | 14:06:59.536 | 14:07:05.033 | 5.497s |
| #22 | 14:07:06.455 | 14:07:11.965 | 5.510s |

（同一時段 PB #12 攝影機02 正常出格，每秒約 13 幀；被關的是攝影機03／02 的未來落點。）這證明至少有一條 QCC 路徑在「SEEKFILE/READFILE 掛住沒有 FRAM」時約 5.5 秒就放棄重試，而不是等滿 HeliVMS 的 30 秒上限。

**但這不能直接拿來把 `LiveEdgeHoldDefaultMs` 從 30 秒改短**：`QctekPlaybackSessionTests.等待上限蓋得住實測的內容落後加上一個GOP` 的註解記錄 2026-12-14 08:59 那次 30 秒等待讓四路都出第一格（最慢 35.9 秒）。兩個觀測（08:59 等 35.9 秒成功 vs 14:05 約 5.5 秒關線）情境不同（是否已 prime、QCC 是 `QC_Live` 內建回放還是 `QC_Playback.exe`、是否同一個 QCC 版本）尚未對齊；在沒有同一時段 QCC 端日誌／畫面前，**維持 30 秒預設**，只把這個量測寫進註解與文件，避免再被當成「未量測」。

**三、仍是 0-1 需要操作員的部分**：重現「按播放→跳躍→定格」與目視、同一時段 QCC `*.err`／封包、以及 14:05 樣本與 08:59 樣本的差異（QCC 版本／回放視窗路徑／是否已經有第一格）。同一 log 也有 PB #225（攝影機11）03:59:32 `等=272581ms`、PB #226 04:00:15 最後一格 100.7s 前且最後命令 `READFILE` 的樣本，但缺同時段 QCC 日誌，仍待 0-1 對照。本輪不宣稱 A1／A4 已完成，也不改推流行為。

**四、實作修正（2026-12-25）：掛著等內容時要立刻看到對端 FIN。**

在補測時發現 `TryHoldForLiveEdge` 只用 `network.DataAvailable` 輪詢命令，但對端 FIN 不帶資料位元組時 `DataAvailable` 會一直是 false（`QctekLiveSession` 有同一個註解與 `Poll(SelectRead)＋Available==0` 的修法）。新增回歸測試 `掛著等內容時對端關閉會立刻結束而不是等滿上限`，在 `liveEdgeHoldMs=30_000` 下把對端關掉並要求 3 秒內結束——修正前紅（等到 3 秒逾時），修正後綠。實作改為 `HasPendingCommandOrEof(network)`（`DataAvailable || (Socket.Poll(0, SelectRead) && Socket.Available == 0)`），同時套用到 `TryHoldForLiveEdge` 與 1× pacing 等待中的命令檢查；等待上限常數不變。突變驗證：把 helper 改回只看 `DataAvailable` → 新測試紅（已還原）；`HeliVMS.Qctek.Tests` 434/434 綠。
