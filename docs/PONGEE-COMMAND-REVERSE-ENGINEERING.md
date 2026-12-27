# Pongee Acs.exe 封包反組譯工作單（B10 待確認命令，§263）

> 2026-12-28。對應 `docs/QCV8001-BEHAVIOUR-SPEC.md` §261.3 的待實機確認清單與
> `docs/FIELD-VERIFICATION-CHECKLISTS.md` §18.4。目的：把「只知道命令名、不知道封包長什麼樣」的 10 個
> B10 命令，整理成一份可以照著查的反組譯工作單——每個命令列出已知呼叫點、下一個要看的位址／函式、
> 以及確認封包欄位的方法。**這份文件不假報任何封包格式**；確認到的才回填 §261.3 並加進 `PongeeFrame`。

## 0. 摘要表

| 命令（Acs 命令名） | frmCtr 方法（`ctr_events.txt`） | frmView 分派比對位址（`Acs.exe`） | 處理器 vtable／參數 | 已知證據 | 下一個要看的位址／函式 | 狀態 |
|---|---|---|---|---|---|---|
| `DelPAM` | `0x686110`（`0x686110–0x686365`） | `0x577477` 比對 `L"DelPAM"`（`0x449d5c`） | `0x5774ac` `call [eax+0x7a4]`；參數 `0x44459c`＝`"0000"` | §11.1、§13、§17（`Encode*` 先 `delete from upload_temp`） | 解 `+0x7a4` 目標；確認 `"0000"` 是否為 `FunctionCode`（`FE`）的 4 碼參數 | 分派已定位；封包待確認 |
| `DelRecord` | `0x6875c0`（`0x6875c0–0x68782f`） | `0x5774d1` 比對 `L"DelRecord"`（`0x449d70`） | `0x5774f9` `call [eax+0x790]`（無字串參數） | §11.1 | 解 `+0x790` 目標 | 分派已定位；封包待確認 |
| `FreeAccesstz` | `0x687bc0`（`0x687bc0–0x687ce9`） | `0x5782b6` 比對 `L"FreeAccesstz"`（`0x449ec4`） | `0x5782e4` `call [eax+0x7b0]`；參數 `0x6c01ac`（全域） | §11.1；§15.1 的 `0x5a9d70`／`0x5abc40`／`0x5adac0` | 解 `+0x7b0` 目標與 `0x6c01ac` 是什麼（選取門／reader？） | 分派已定位；封包待確認 |
| `FreeAccessTZbyReader` | `0x687cf0`（`0x687cf0–0x687e19`） | `0x5784a5` 比對 `L"FreeAccessTZbyReader"`（`0x449ee4`） | `0x57855d` `call [ecx+0x7b0]`；先查 `DoorNo`／`IPphone`，再傳 `0x6c01ac` | §11.1 | 同 `FreeAccesstz`；看 `DoorNo`／`IPphone` 如何放進 `0x6c01ac` 或參數 | 分派已定位；封包待確認 |
| `OpenReader` | `0x687f50`（`0x687f50–0x688079`） | `0x57ba40` 比對 → `0x57baed` | `call [eax+0x79c]`（§17；讀 `DoorNo`／`IPphone`） | §11.1、§17 | 解 `+0x79c` 目標；看是否呼叫 `Potocol.OpenDoor`（`<06>DOaa`） | 分派已定位；封包待確認 |
| `Recall` | `0x689850`（`0x689850–0x689979`） | `0x5776d4` 比對 `L"Recall"`（`0x449e2c`），相等跳 `0x578723` | `0x578723` 起（先 `call [edx+0x1c0]` 再比對空字串） | §11.1 | 解 `0x578723` 起的分支；看 `+0x1c0` 是什麼（查狀態？） | 分派已定位；封包待確認 |
| `ReSetBatch` | `0x68a7a0`（`0x68a7a0–0x68aac1`） | `0x577620` 比對 `L"ReSetBatch"`（`0x449dd0`） | `0x577655` `call [eax+0x7a4]`；參數 `0x449dec`＝`"0850"` | §11.1；Lang 1642（`0x68a916`） | 解 `+0x7a4`；比對 `"0850"` 是否為 `F4=` 碼 | 分派已定位；封包待確認 |
| `ReSetRealTime` | `0x68ac70`（`0x68ac70–0x68af93`） | `0x57767a` 比對 `L"ReSetRealTime"`（`0x449dfc`） | `0x5776af` `call [eax+0x7a4]`；參數 `0x449e1c`＝`"0750"` | §11.1；Lang 1642（`0x68ade1`） | 同 `ReSetBatch`；比對 `"0750"` | 分派已定位；封包待確認 |
| `cardtz` | `0x68bf80`（`0x68bf80–0x68c0a9`） | `0x5780cc` 比對 `L"cardtz"`（`0x449eb0`） | `0x5780f5` `call [ecx+0x7ac]`（無字串參數） | §11.1；§11.2 的 `TimeZone` 欄位 | 解 `+0x7ac` 目標；比對是否走 `TimeZone`（`ZM`） | 分派已定位；封包待確認 |
| `OpenDoorAll` | `0x68e8e0`（內含 `0x68fa60` 呼叫） | `0x57b856` 比對 `L"OpenDoorAll"`（`0x44a0bc`） | `0x57b9c1` `call [edx+0x78c]`（帶 `[ebp-0x164]=1`） | §11.1、§17 | 解 `+0x78c` 目標；看是廣播 `<06>DOaa` 還是逐門送 | 分派已定位；封包待確認 |
| （對照）`SetHolidayAll` | `0x68e8e0`（`0x68f9ce`） | `0x57b6b1` → `0x57b807` | `call [edx+0x760]`（與 `SetHoliday` 共用） | §17；§261.2 已補 `PongeeFrame.SetHolidayAll`（格式同 `HM`） | 確認「全部假日」時參數組法（`0x57b6c6–0x57b807`） | 格式已確認、參數待確認 |
| （對照）`Setup` | `0x68b9e0` | `0x5776f5` 比對 `L"Setup"`（`0x449e40`）；另有 `SetupAll`（`0x449e50`） | `0x57772a` `call [ecx+0x7a4]`；參數 `0x44018c`＝空字串 | §8、§13：`F4=` 碼屬 `FunctionCode` | 解 `+0x7a4` 與 `Setup`／`DelPAM`／`ReSet*` 共用是否為 `FunctionCode`（`FE`） | 格式已確認（`FE`）；共用處理器待確認 |
| （對照）`Time` | `0x68bb10` | 不在 §17 | `(**(code **)(*DAT_006c0628 + 0x1c4))(DAT_006c0628, L"Time")` | §11.1；`clock`（`WS`） | 已以 `clock` 涵蓋；待確認 `DAT_006c0628` | 已確認（`WS`） |

> **2026-12-28 第二輪更新（§264）**：§263 寫「這 10 個命令不在 `0x5766d0` 的比對表」是錯的——`tools/disp_sites2.py` 當時只掃了 §17 列出的 14 個命令。直接掃 `Acs.exe` 的 `push imm32`（命令名字串位址）後，10 個命令的比對點都在 `0x5766d0` 函式內（`0x577477–0x5784a5`），並取得各自呼叫的 vtable 偏移與參數（見上表與 §6）。

## 1. 共用呼叫鏈與工具

```
frmCtr 方法（例 0x686110 DelPAM）
  └─ (**(code **)(*DAT_006c02cc + 0x1c4))(DAT_006c02cc, L"DelPAM")   // frmView 實例、命令名字串
       └─ frmView 分派方法（ACCESS_CONTROL.md §13／§17：0x5766d0 起，方法表 0x5766d0–0x585850）
            └─ __vbaStrCmp(cmd, L"命令名") → 呼叫 vtable 目標（例 SetHoliday +0x760、OpenReader +0x79c、OpenDoorAll +0x78c）
                 └─ 該目標內組封包：呼叫 ProjPotocol 方法（0x110020d0 等 15 個）或自行 __vbaVarCat／Chr$／rtcVarFromFormatVar
                      └─ 傳輸（Communication.dll／TCP）
```

**可用工具與檔案（皆在 `D:\SDK\Pongee`）**

- `modules/Acs.zip` → `functions.txt`（Ghidra 12.1.4 pseudocode，16.5 MB；每個函式有 `// address` 與 `// range`）、`functions-index.csv`、`decompile-index.json`。
- `ACCESS_CONTROL.md` §3（ProjPotocol 15 方法）、§3.1（封包組字表）、§8（手冊確認格式）、§11.1（frmCtr 方法 ↔ 命令）、§13／§17（frmView 分派與 vtable 偏移）、§18（回應判定）。
- `tools/proto_frames_asm.txt`（ProjPotocol 15 函式組語）、`tools/proto_strs.txt`（ProjPotocol 字串位址）、`tools/ctr_events.txt`、`tools/cmd_refs.txt`／`cmd_refs2.txt`、`tools/disp_sites2.txt`、`tools/lang_by_func.txt`。
- 動態：Acs.exe（安裝在測試機）＋ x64dbg／OllyDbg（VB6 為 32 位元）＋ Wireshark（TCP 4001／4002）或序列埠監控（hex）。

**如何從 `functions.txt` 查一個位址**

```powershell
# 在 Acs.zip 的 functions.txt 找函式本體（PowerShell 先解壓到暫存）
Expand-Archive D:\SDK\Pongee\modules\Acs.zip -DestinationPath $env:TEMP\acs -Force
Select-String -Path $env:TEMP\acs\functions.txt -Pattern '^0x686110' -Context 0,40
```

## 2. 確認封包欄位的標準流程（每個命令照做）

1. **確認命令名有送進 `frmView`**：在 `functions.txt` 找 frmCtr 方法，記下 `L"命令名"` 與 vtable `+0x1c4` 呼叫（本文件 §0 已列）。
2. **找 `+0x1c4` 的實際處理器**：在 `functions.txt` 搜尋 `0x5766d0`（§13 的分派方法）與 `L"命令名"` 的比較；若該名字不在 14 命令表，往 `frmView` 其他方法（`0x5766d0–0x585850` 範圍）或 `+0x1c4` 的間接呼叫（可能透過字串表或 `__vbaStrCmp` 的變體）找。
3. **追到 vtable 目標方法**：記下 `call [reg+0xNNN]` 的偏移，對照 `frmView` 方法表（`ACCESS_CONTROL.md` §14 說明偏移落在 VB Form 介面 vtable，方法名需由 `classinfo`／`functions-index.csv` 對照）。
4. **在目標方法裡找封包組法**：
   - 呼叫 `ProjPotocol` 的 15 個方法之一 → 直接對照 §3.1 的封包格式（例如呼叫 `0x110020d0`＝`SetHoliday`＝`<07>HM…G<CR><LF>`）。
   - 沒有呼叫 ProjPotocol → 找字串常值（控制字元 `Chr$(5/6/7/8/9/0x12/0x13)`、token、`G`、`CR LF`）與 `__vbaVarCat`／`rtcVarFromFormatVar`（`00`／`0000` 格式化）的順序，記下每個欄位的來源變數（DB 欄位／參數）。
   - 回應判定：找 `T`、`Mid(resp, …)`、狀態字元比對（§3.2／§18）。
5. **動態驗證（沒有實機也可先做靜態，實機時再做這步）**：Acs.exe 觸發該命令，Wireshark／序列埠監控記下完整 hex；若與靜態推論不符，以動態為準並記下差異。
6. **回填**：把控制字元、token、欄位順序／寬度、結尾（`G`＋CR LF？）、回應與狀態字元寫回 `ACCESS_CONTROL.md` §3.1 的同一張表；在 HeliVMS 加 `PongeeFrame` 建構器＋`PongeeControllerCommands`＋假傳輸測試（照 §259／§261 模式，維持 `access.command_dispatch` 開關與稽核），最後把該命令從規格 §261.3 與現場清單 §18.4 的「待確認」移到「已確認」。

**封包記錄表（每個命令一列）**

| 欄位 | 內容 |
|---|---|
| 命令 | Acs 命令名 |
| frmCtr 方法 | 位址（例 `0x686110`） |
| `+0x1c4` 後處理器 | 分派位址／vtable 偏移 |
| 控制字元 | 例 `0x07` |
| token | 例 `HM`／`FE`／`ZM` |
| 欄位序列 | 例 `token + Format(addr,"00") + "G"` |
| CR LF | 有／無 |
| 送出 hex | 完整 hex（含不可見字元） |
| 回應 hex | 完整 hex |
| 狀態字元 | `T<cc>AA` 的 `cc` |
| 參數來源 | DB 欄位／UI 控制項／常數 |

## 3. 逐命令工作單

### 3.1 `cardtz`（卡片時區）
- **已知**：`frmCtr` `0x68bf80` → `L"cardtz"`（`functions.txt`：`(**(code **)(*DAT_006c02cc + 0x1c4))(DAT_006c02cc, L"cardtz")`）；`ACCESS_CONTROL.md` §11.1 列 `0x68bf80`。
- **下一個要看**：`frmView` 分派 `0x5766d0` 內找 `cardtz` 比較（若無，找 `+0x1c4` 的真正 handler）；找到後看它是否呼叫 `Potocol.TimeZone`（`0x11004870`，`<12>ZM<aa><nnnn>001100G<CR><LF>`）或 `FunctionCode`（`FE`）。
- **要記**：控制字元、token、位址與時區代號欄位寬度、CR LF、回應。

### 3.2 `FreeAccesstz`（上傳不管制時段）
- **已知**：`frmCtr` `0x687bc0` → `L"FreeAccesstz"`；§15.1 指出上傳時區／不管制／alarm timer 的 Lang 查字函式為 `0x5a9d70`／`0x5abc40`／`0x5adac0`。
- **下一個要看**：先看 `0x5a9d70`／`0x5abc40`／`0x5adac0` 的 pseudocode（是否就是 `frmView` 的處理器，是否呼叫 `Potocol.TimeZone` 或自行組 `ZM`／`FE` 字串）；再比對 §3.1 的 `ZM`（`00`＋`1100G`）是否吻合。
- **要記**：時段資料如何編碼（`tzData1`／`tzdata2`？分鐘？）、reader／門欄位、回應。

### 3.3 `FreeAccessTZbyReader`（依讀卡機上傳不管制時段）
- **已知**：`frmCtr` `0x687cf0` → `L"FreeAccessTZbyReader"`。
- **下一個要看**：同 3.2；另看它與 `FreeAccesstz` 的差異（是否多帶 `DoorNo`／`IPphone`，或先讀 `Reader` 表）。
- **要記**：與 3.2 的封包差異、reader 欄位位置。

### 3.4 `OpenReader`（讀卡機開門）
- **已知**：`frmCtr` `0x687f50` → `L"OpenReader"`；§17：`frmView` `0x57ba40` 比對 → `0x57baed` `call [eax+0x79c]`，分支內讀 `DoorNo`／`IPphone`。
- **下一個要看**：`frmView` 方法 `0x57ba40` 的 pseudocode 與 `+0x79c` 目標（在 `functions.txt` 找 `0x57ba40` 所在函式，追 `call [eax+0x79c]`）；確認是否呼叫 `Potocol.OpenDoor`（`0x11002f40`，`<06>DOaa` 無 CRLF）或別的控制字元。
- **要記**：控制字元（`0x06`？）、位址來源（`DoorNo`／`IPphone`）、CR LF 有無、回應。

### 3.5 `DelRecord`（清除記錄）
- **已知**：`frmCtr` `0x6875c0` → `L"DelRecord"`。
- **下一個要看**：`frmView` 分派內 `DelRecord` 分支（或 `+0x1c4` handler）；若找不到，檢查 `FunctionCode` 的 `F4=` 碼是否包含清除記錄（§8 的 `F4=` 清單目前只有 3200／3300／3301／3801／3803／88aa／990x）。
- **要記**：是否為 `FE` 家族、token、參數、回應。

### 3.6 `Recall`（回召）
- **已知**：`frmCtr` `0x689850` → `L"Recall"`。
- **下一個要看**：`frmView` 分派內 `Recall` 分支；若沒有，看是否有對應的 `ProjPotocol` 未公開方法或自行組字串。
- **要記**：控制字元、token、欄位、回應。

### 3.7 `ReSetBatch`（重置批次）
- **已知**：`frmCtr` `0x68a7a0` → `L"ReSetBatch"`；Lang 1642「Reset reader will cause the record in reader to be cleaned,are you sure you want to process with it?」（`0x68a916`）。
- **下一個要看**：`frmView` 分派內 `ReSetBatch` 分支；注意是否先寫 DB 或送命令再等回應。
- **要記**：封包、是否需先斷線／清記錄、回應。

### 3.8 `ReSetRealTime`（重置即時）
- **已知**：`frmCtr` `0x68ac70` → `L"ReSetRealTime"`；Lang 1642（`0x68ade1`）。
- **下一個要看**：同 3.7；與 `ReSetBatch` 比較封包差異。
- **要記**：封包、與 `ReSetBatch` 差異、回應。

### 3.9 `DelPAM`（清除個人門禁資料）
- **已知**：`frmCtr` `0x686110` → `L"DelPAM"`；§17 只列 `EncodeSelect`／`EncodeAll`／`EncodeTG` 會先 `delete from upload_temp`。
- **下一個要看**：`frmView` 分派內 `DelPAM` 分支；確認是否就是 `PmCommand`（`<08>PM…G`）／`PmCommandOver`（`<12>PM…G`）之一或獨立命令。
- **要記**：控制字元、token、參數（`first`／`second`）、回應。

### 3.10 `OpenDoorAll`（全部開門）
- **已知**：`frmCtr` `0x68e8e0` 內 `0x68fa60` 呼叫 `L"OpenDoorAll"`；§17：`frmView` `0x57b856` 比對 → `0x57b9c1` `call [edx+0x78c]`（分支內 `[ebp-0x164]=1` 的整數旗標）。
- **下一個要看**：`frmView` 方法 `0x57b856` 的 pseudocode 與 `+0x78c` 目標；確認是廣播 `<06>DOaa` 還是逐一門送、旗標語意。
- **要記**：控制字元、位址欄位（是否 `00`／`99`／迴圈）、旗標、回應。

### 3.11 對照：`SetHolidayAll`／`Setup`／`Time`
- `SetHolidayAll`：已由 §261.2 確認格式同 `HM`（共用 vtable `+0x760`）；**待確認的是參數**：`0x57b6c6–0x57b807` 之間從 DB 取假日資料後組字串的呼叫（`0x50d360`、`0x57b7f9` 附近）→ 看它傳給 `+0x760` 的字串長什麼樣（單筆還是串接？固定碼？）。
- `Setup`：`0x68b9e0` → `L"Setup"`；已由 §8 確認 `F4=xxxx` 屬 `FunctionCode`（`<09>FE<aa><code>G<CR><LF>`），§259 已以 `functioncode`／`setup` 涵蓋。
- `Time`：`0x68bb10` → `(**(code **)(*DAT_006c0628 + 0x1c4))(DAT_006c0628, L"Time")`（**注意是 `DAT_006c0628`，不是 `DAT_006c02cc`**）；§259 已以 `clock`（`<07>WS0<aa>G<CR><LF>`）涵蓋；待確認 `DAT_006c0628` 是什麼物件（另一個 form 或控制器物件？）。

## 4. 待決問題（先解這幾個，後面才順）

1. ~~**`+0x1c4` 的真正處理器在哪？**~~ **已解（§264）**：分派就是 `0x5766d0`；10 個命令的比對點在 `0x577477–0x5784a5`（`push imm32` 掃描），各命令的 vtable 偏移與參數見 §0／§6。剩下的是「解 vtable 目標」：`+0x790`（DelRecord）、`+0x79c`（OpenReader）、`+0x7a4`（DelPAM／ReSetBatch／ReSetRealTime／Setup）、`+0x7ac`（cardtz）、`+0x7b0`（FreeAccesstz／FreeAccessTZbyReader）、`+0x78c`（OpenDoorAll）、`0x578723`（Recall）。
2. **`DAT_006c0628` 是什麼？** `Time` 用它而不是 `DAT_006c02cc`；若是另一個 form，其他命令是否也有第二個入口。
3. **`0x688080`（`pro,`）**：`ctr_events.txt` 有 `pro,` 字串，與 `frmCtrProperty` 的 `pro` 模式相關，可能是 `cardtz`／`FreeAccesstz` 的間接入口。
4. **`ProjPotocol` 是否只有 15 個方法？** `ACCESS_CONTROL.md` §3 的方法表（`0x110014a8`）列 15 個；若上述命令最後仍呼叫 ProjPotocol，需確認是否有未列的方法或直接呼叫 `Communication.dll`。

## 5. 確認後的收斂（照 §259／§261 模式）

1. 在 `ACCESS_CONTROL.md` §3.1 補該命令一列（控制字元、組字順序、CR LF）。
2. `PongeeFrame` 加建構器（純函式）＋`PongeeFrameCommandTests` 釘位元組。
3. `PongeeControllerCommand` 加枚舉與 `TryParse` 別名、`PongeeControllerCommands.Build` 對照；`PongeeControllerCommandServiceTests` 用假傳輸驗送出／回應。
4. 若命令要帶新參數：API `AccessDeviceCommandRequest` 已有 `Command`／`Address`／`Value`／`First`／`Second`，不足時再擴充（尾端可選欄位）；Web／桌面命令下拉加選項與 i18n。
5. 更新規格 §261.3（把該列移到「已確認」）與 `docs/FIELD-VERIFICATION-CHECKLISTS.md` §18.4（標記已抓包／已驗證），並在 `docs/REMAINING-WORK.md` 的 B10 列更新狀態。


## 6. 第二輪反組譯（2026-12-28，§264）

### 6.1 方法

- 用 `capstone` 掃 `Acs.exe` 的 `.text`，找 `push imm32` 的運算元等於各命令名 UTF-16 字串位址（`DelPAM` `0x449d5c`、`DelRecord` `0x449d70`、`ReSetBatch` `0x449dd0`、`ReSetRealTime` `0x449dfc`、`Recall` `0x449e2c`、`cardtz` `0x449eb0`、`FreeAccesstz` `0x449ec4`、`FreeAccessTZbyReader` `0x449ee4`、`OpenReader` `0x44a0d8`、`OpenDoorAll` `0x44a0bc`、`SetHolidayAll` `0x44a09c`、`Setup` `0x449e40`）。
- 結果：這些 push 全部落在 `frmView` 分派函式 `0x5766d0` 內（`0x577477–0x5784a5`），推翻 §263 的「不在分派表」推論——`tools/disp_sites2.py` 只掃了 §17 的 14 個站點。
- 逐一反組譯比對點後（`test eax,eax; jne <下一個>`），取得處理器呼叫的 vtable 偏移與參數。

### 6.2 新證據（比對點 → 處理器 → 參數）

| 命令 | 比對 push | `call [reg+offset]` | 參數／前置 | 備註 |
|---|---|---|---|---|
| `DelPAM` | `0x577477` `push 0x449d5c` | `0x5774ac` `[eax+0x7a4]` | `0x44459c`＝`"0000"`（經 `0x401360` 轉 variant） | 與 ReSetBatch／ReSetRealTime／Setup 共用 `+0x7a4` |
| `DelRecord` | `0x5774d1` `push 0x449d70` | `0x5774f9` `[eax+0x790]` | 無字串參數 | 專用處理器 |
| `ReSetBatch` | `0x577620` `push 0x449dd0` | `0x577655` `[eax+0x7a4]` | `0x449dec`＝`"0850"` | 同上 |
| `ReSetRealTime` | `0x57767a` `push 0x449dfc` | `0x5776af` `[eax+0x7a4]` | `0x449e1c`＝`"0750"` | 同上 |
| `Setup` | `0x5776f5` `push 0x449e40` | `0x57772a` `[ecx+0x7a4]` | `0x44018c`＝空字串（BSTR 長度 0） | 與上列共用 `+0x7a4`；另有 `SetupAll` 比對 `0x449e50` |
| `Recall` | `0x5776d4` `push 0x449e2c` | 相等時 `je 0x578723` | `0x578723` 先 `call [edx+0x1c0]`，再與 `0x44018c`（空字串）比較 | 專用分支（不在 `+0x7a4`） |
| `cardtz` | `0x5780cc` `push 0x449eb0` | `0x5780f5` `[ecx+0x7ac]` | 無字串參數 | 專用處理器 |
| `FreeAccesstz` | `0x5782b6` `push 0x449ec4` | `0x5782e4` `[eax+0x7b0]` | `push 0x6c01ac`（全域變數） | 與 FreeAccessTZbyReader 共用 |
| `FreeAccessTZbyReader` | `0x5784a5` `push 0x449ee4` | `0x57855d` `[ecx+0x7b0]` | 先查 `DoorNo`（`0x443710`）／`IPphone`（`0x443ce8`），再 `push 0x6c01ac` | 同上；比 FreeAccesstz 多了門／reader 查詢 |
| `OpenReader` | `0x57ba40` `push 0x44a0d8` | `0x57baed` `[eax+0x79c]` | 讀 `DoorNo`／`IPphone` | 沿用 §17 |
| `OpenDoorAll` | `0x57b856` `push 0x44a0bc` | `0x57b9c1` `[edx+0x78c]` | 帶 `[ebp-0x164]=1` 的整數旗標 | 沿用 §17 |

### 6.3 這輪得到的三個線索

1. **`+0x7a4` 是共用處理器**，被 `DelPAM`（`"0000"`）、`ReSetBatch`（`"0850"`）、`ReSetRealTime`（`"0750"`）、`Setup`（空字串）呼叫，參數都是 4 字元字串或空字串。下一個要看的是這個 vtable slot 的實作——若它呼叫 `ProjPotocol.FunctionCode`（`<09>FE<aa><code>G<CR><LF>`），則這四個命令的封包格式一次確認（`Setup` 空字串可能代表「用目前設定」或 `F4=` 的其他路徑，需確認）。
2. **`Recall` 有自己的分支 `0x578723`**，而且先呼叫 `[edx+0x1c0]`（某個回傳字串的方法）再與空字串比較——可能不是直接送封包，而是查詢後再決定。
3. **`ProjPotocol` 物件候選 `DAT_006c1f84`**（以 `__vbaNew2(&DAT_00441c58, &DAT_006c1f84)` 建立，`functions.txt` 有 133 處引用）；已觀察到的呼叫偏移有 `0x14`／`0x18`／`0x44`／`0x48`（其餘透過區域變數）。15 個方法表在 `0x110014a8`（`ACCESS_CONTROL.md` §3），但 `functions.txt` 看不到 `0x1100…` 位址（COM late binding）。

### 6.4 下一個具體步驟

1. **取得 `frmView` vtable 目標**（最直接）：在 x64dbg 開 `Acs.exe`，於 `__vbaNew2` 之後（或 `0x5766d0` 進入時）讀 `[0x6c02cc]` 取得 vtable 指標，dump `+0x78c`／`+0x790`／`+0x79c`／`+0x7a4`／`+0x7ac`／`+0x7b0` 六個 slot 的函式位址；或在 `0x5766d0` 對應的 `call [reg+0xNNN]` 下斷點，單步進入。
2. **對照 `ProjPotocol` 的 15 個方法**：在那六個目標函式內找 `(**(code **)(*obj + 0xNN))` 呼叫；把 `obj` 是否為 `DAT_006c1f84`、`+0xNN` 對到 `0x110020d0` 等 15 個方法（方法表順序見 `ACCESS_CONTROL.md` §3）。
3. **靜態替代路徑**：若不想跑 x64dbg，可在 `functions.txt` 的 `0x57c990`／`0x57e330`／`0x580450`／`0x580fb0`／`0x585850`／`0x585bb0`（`frmView` 方法範圍內的 6 個函式）逐一比對簽名與呼叫的 vtable 偏移，找出 `+0x7a4` 等 slot 的實作（本輪尚未對上）。
4. 確認後照 §5 收斂：補 `PongeeFrame`／`PongeeControllerCommands`／假傳輸測試，並更新 §261.3 與現場清單 §18.4。
