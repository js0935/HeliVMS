# 門禁 × IO × 地圖整合設計（§438 定稿）

> 狀態：**設計定稿（§438，2027-01-02）**；**已完成**：§438–§462 系列收尾（門禁×IO×地圖整合 §438–§452 ＋ 收尾 §453–§462）；§463 G10 序列埠軟體面完成（實機序列埠仍 pending-hardware）；§464 地圖事件時間軸按鈕化完成；§465 設定中心可編輯下拉空白修正完成；§466 IO 連動規則欄位顯示異常修正完成；§467 設定中心可編輯下拉建議選項補回完成；§468 設定中心事件類型下拉在地化完成；§469 事件中心類型與說明欄在地化完成；§470 事件中心說明欄剩餘英文補完；§471 設定中心角色欄在地化完成；§472 警報管理器類型欄與全域殘餘代碼在地化完成；§473 人員基本資料匯入匯出（相容原廠格式）完成；§474 人員基本資料日期預設完成；§475 門禁人員清單選列部門轉型修正完成。
> 系列節次：§438–§452（見 §8 分輪施工表）＋收尾 §453 全量回歸、§454 合併覆蓋率重測、§455 UIAutomation 實機驗收、§456 文件一致性巡檢、§457 設定備份納入新表、§458 API 端點層備份測試、§459 Web 設定備份頁接新表、§460 全量回歸、§461 合併覆蓋率重測、§462 系列收尾、§463 G10 序列埠軟體面（見 §11 進度）。G1–G13 實機封包維持 `pending-hardware`。
> 相關文件：`docs/ACCESS-REDESIGN.md`（§12.39 摘要）、`docs/ARCHITECTURE.md`、`docs/QCV8001-BEHAVIOUR-SPEC.md`、`docs/PONGEE-COMMAND-REVERSE-ENGINEERING.md`。

## 1. 範圍與目標

把三塊目前各自獨立的功能接成一張圖：

| 區塊 | 目前 | 目標 |
| --- | --- | --- |
| 電子地圖（`MapWindow`／`MapEditorWindow`） | 攝影機、IO（DI／DO）、卡機圖釘各自顯示；DO 圖釘可點擊切換 ON／OFF（§432） | 圖釘之間有「關聯線」，狀態即時反映（門開／關、DI 觸發、DO 輸出、刷卡） |
| IO（`io_ports`／`io_rules`／`IoMonitorHost`） | DI 事件 → 規則動作（Alarm／ToggleDo／RouteAlarm／…／AccessEmergency） | 多一類觸發來源「門禁事件」，與 DO 動作帶脈衝／延遲／冷卻 |
| 門禁（`AccessDoor`／`door_events`／`PongeeAccessHost`／`PongeeDoorCommandService`） | 刷卡事件、開門命令、互鎖、門連動、緊急全開 | 門的實體接點（門磁／出口按鈕／電鎖繼電器／警報繼電器／讀卡機蜂鳴）明確對應到 IO 接點，且在地圖上可視 |

**不做**：不改既有表語意、不動 `door_events` 寫入格式、不重寫 `IoRuleEngine`／`PongeeDoorCommandService`；硬體實測（G1–G13）維持跳過，改以模擬器驗證（§9）。

## 2. 現況盤點（實際能力與缺口）

### 2.1 地圖

- **資料表**：`maps`（平面圖）、`map_devices`（圖釘：`device_type` ∈ `camera`／`io`／`di`／`do`／`door`，`channel_id`、`x`、`y`、`angle`、`fov_deg`、`fov_depth`、`enabled`）。`SqliteStore.EnsureMapDevicesSchema` 已把舊 CHECK 升級成允許 `di`／`do`／`door`（§407）。
- **`MapWindow`**：圖層切換、攝影機扇形、事件上色（`RefreshEventColors`，§430 後改換 EMap 圖示變體）、卡機圖釘（刷卡閃爍＋徽章 §412、離線標記 §414、Ctrl 框選與區域全開 §415、右鍵「看最近一次刷卡回放」§428、刷卡即時畫面 §428／§429）、DO 圖釘點擊切換 ON／OFF（§432）、IO 圖釘左鍵開綁定攝影機即時畫面。
- **`MapEditorWindow`**：地圖 CRUD、比例尺、DXF 匯入、圖釘放置／拖曳／旋轉（§418）／幾何、圖層過濾、刷卡即時畫面全域設定（§428）與每顆卡機覆寫（§429）、圖釘清單「刷卡畫面」欄（§431）。
- **缺口**：圖釘之間沒有關聯（攝影機↔門↔DI↔DO 只能靠名稱猜）；沒有分區／樓層概念（只有多張 map）；沒有事件時間軸；沒有「選取後看這個點位現在所有狀態」的資訊卡；沒有搜尋／圖例／縮放至選取。

### 2.2 IO

- **`IoRepository`**：`io_devices`（Modbus TCP／RTU 模組：host／port／unit／poll_ms／protocol／username／password_encrypted／model）、`io_channels`（DI／DO 通道：`direction`、`name`、`enabled`）。
- **`IoPortRepository`**：`io_ports`（`channel_id`、`kind` DI／DO、`number`、`name`、`polarity` NO／NC、`debounce_ms`、`enabled`、`terminal_token`、`io_channel_id`、`comment`）。攝影機端子（ONVIF）與 Modbus 通道統一登記在此，規則只認這張表。
- **`IoRuleRepository`／`IoRuleEngine`**：`io_rules`（`input_port_id`、`trigger_mode` Edge／Level、`retrigger_sec`、`enabled`）＋動作鏈；`IoActionKind`：`Alarm`、`ToggleDo`、`RouteAlarm`、`BringToWall`、`Snapshot`、`Sound`、`MapFocus`、`ResetLayout`、`PtzPreset`、`Notify`、`Sop`、`AcknowledgeAlarms`、`AccessEmergency`（`all` 或 `group:N`）。`IoRuleEngine.OnInput(portId, physicalOn, utcNow)` 是純函式，冷卻用 `retrigger_sec`。
- **`IoRuleExecutor`／`IoRuleHost`／`IoMonitorHost`**：`IoMonitorHost.WriteOutputByIoChannelAsync(ioChannelId, on)`、`WriteOutputAsync(deviceId, channelId, on)`、`States(deviceId)`、`DiagnoseOutputFailure`；`IIoOutputWriter` 依接點來源路由（`RoutingIoOutputWriter`：Modbus 線圈／攝影機繼電器／門禁開門 `access-door:{id}`）。
- **缺口**：觸發只有 DI；沒有「門禁事件」當觸發源；沒有 DO 動作的脈衝秒數／延遲／冷卻（目前 `ToggleDo` 只反相、無時限）；沒有把接點對應到「門的實體角色」（門磁／出口按鈕／電鎖／警報／蜂鳴）。

### 2.3 門禁

- **`AccessDoor`／`AccessDoorRepository`**：`id`、`device_id`、`address`、`name`、`default_direction`、`enabled`、`camera_channel_id`、`open_seconds`、`time_group_id`、`free_access_group_id`、`auto_open_group_id`、`anti_passback_mode`、`repeat_card_seconds`、`compare_*` 等。
- **`DoorEventRepository`**：`door_events`（`device_id`、`door_id`、`card_id`、`direction`、`granted`、`reason`、`occurred_at_utc`、`raw`）；`Insert`／`InsertDedupe`／`Query`／`ListAfterId`／`MaxId`。
- **`PongeeDoorMonitor`**：輪詢控制器、解析刷卡記錄、寫 `door_events`、`EventInserted` 事件、心跳。
- **`PongeeAccessHost`**：開門（`OpenDoorAsync`）、門→攝影機連動（`AccessDoorEventLinker`：事件→截圖／書籤／備註）、樓層權限拒絕寫事件。
- **`PongeeDoorCommandService`**：`OpenDoorAsync(doorId)` → `PongeeDoorOpenResult`（含互鎖拒絕 `PongeeInterlockBlock`、`OpenSeconds`）。
- **`AccessDoorLinkRepository`**：`access_door_links`（`source_door_id`、`target_door_id`、`mode`＝unlock…、`enabled`）；`AccessDoorLinkResolver.Resolve` 由來源門推目標門命令。
- **`AccessInterlock`**：`access_interlock_groups`＋成員門、`access_door_openings`（`RecordOpening`／`GetOpening`）；`AccessInterlockPolicy.FindBlock` 同組他門仍開 → 阻擋並回剩餘秒數。
- **`AccessEmergencyService`**：消防／緊急全開（對全部或指定互鎖門組送開門命令），`IoActionKind.AccessEmergency` 已能從 IO 規則呼叫。
- **`AccessFloorPlanService`／`AccessFloorPlan`**：樓層參數草稿與 `set_floor_params` 工作（部分 pending-hardware）。
- **缺口**：門與實體接點沒有對應（誰是門磁、誰是出口按鈕、誰是電鎖）；沒有「門未關」事件；沒有「出口按鈕 DI → 開門」與「火警 DI → 緊急全開」的現成規則（只能手動接 IO 規則）；沒有「刷卡 → DO 脈衝」；地圖不知道門與 IO 的關係。

## 3. 資料模型（新表，schema 草案 v93）

原則：只加表、不改舊表欄位語意；所有新表都有 `created_at_utc`／`updated_at_utc`；刪門／刪通道時由服務層級聯清理（外鍵 `ON DELETE CASCADE`）。

### 3.1 `access_door_io_links`（門 ↔ IO 接點角色）

```sql
CREATE TABLE access_door_io_links (
    id            INTEGER PRIMARY KEY AUTOINCREMENT,
    door_id       INTEGER NOT NULL,
    role          TEXT    NOT NULL
                  CHECK (role IN ('door_sensor','exit_button','lock_relay','alarm_relay','reader_beep')),
    io_port_id    INTEGER,          -- 對應 io_ports.id（DI 或 DO）
    io_channel_id INTEGER,          -- 對應 io_channels.id（Modbus 通道）
    active_low    INTEGER NOT NULL DEFAULT 0,  -- 1＝低電位動作（門磁 NC 常見）
    pulse_seconds INTEGER NOT NULL DEFAULT 0,  -- DO 角色用：脈衝秒數，0＝持續
    enabled       INTEGER NOT NULL DEFAULT 1,
    comment       TEXT    NOT NULL DEFAULT '',
    created_at_utc TEXT   NOT NULL,
    updated_at_utc TEXT   NOT NULL,
    UNIQUE (door_id, role)
);
CREATE INDEX ix_access_door_io_links_port ON access_door_io_links (io_port_id);
```

- `role` 語意：
  - `door_sensor`：門磁（DI）。`active_low=1` 表示 NC 迴路（斷開＝門開）。
  - `exit_button`：出口按鈕（DI）。上升沿 → 對該門送開門命令（見 §4.2）。
  - `lock_relay`：電鎖繼電器（DO）。開門時脈衝 `pulse_seconds`（預設 `AccessDoor.OpenSeconds`）。
  - `alarm_relay`：警報繼電器（DO）。門未關超時／強制開門時 pulse。
  - `reader_beep`：讀卡機蜂鳴（DO）。放行／拒絕各一聲（脈衝 0.3 秒，寫死為 1 拍，`pulse_seconds` 僅作倍數）。
- 一扇門每個角色最多一顆接點（`UNIQUE(door_id, role)`）；一顆接點可被多扇門引用（少見，允許）。
- 相容：`io_ports` 已有 `io_channel_id`／`terminal_token`，本表存 `io_port_id` 為主、`io_channel_id` 為快取（方便直接查通道狀態）。

### 3.2 `map_links`（地圖節點關聯線）

```sql
CREATE TABLE map_links (
    id             INTEGER PRIMARY KEY AUTOINCREMENT,
    map_id         INTEGER NOT NULL,          -- maps.id
    source_kind    TEXT    NOT NULL CHECK (source_kind IN ('map_device','door','io_port')),
    source_id      INTEGER NOT NULL,          -- 依 source_kind 指向 map_devices.id／access_doors.id／io_ports.id
    target_kind    TEXT    NOT NULL CHECK (target_kind IN ('map_device','door','io_port')),
    target_id      INTEGER NOT NULL,
    link_type      TEXT    NOT NULL
                   CHECK (link_type IN ('door_camera','door_io','io_io','trigger','interlock')),
    label          TEXT    NOT NULL DEFAULT '',
    enabled        INTEGER NOT NULL DEFAULT 1,
    created_at_utc TEXT    NOT NULL,
    updated_at_utc TEXT    NOT NULL,
    UNIQUE (map_id, source_kind, source_id, target_kind, target_id, link_type)
);
CREATE INDEX ix_map_links_source ON map_links (map_id, source_kind, source_id);
CREATE INDEX ix_map_links_target ON map_links (map_id, target_kind, target_id);
```

- `link_type` 決定畫線樣式與是否帶方向箭頭：
  - `door_camera`：門 ↔ 攝影機（可由 `AccessDoor.CameraChannelId` 自動生成，唯讀提示）。
  - `door_io`：門 ↔ 接點（由 `access_door_io_links` 推導，唯讀）。
  - `io_io`：規則中的 DI → DO（由 `io_rules` 推導，唯讀）。
  - `trigger`：門禁事件 → DO 動作（由 `access_io_triggers` 推導，唯讀）。
  - `interlock`：互鎖門組成員之間（由 `access_interlock_groups` 推導，唯讀）。
- 自動推導線（唯讀）與手動線（`label` 非空或由編輯器建立）分開顯示；刪除自動推導線時改為「隱藏」旗標（`enabled=0`）。

### 3.3 `map_zones`（分區多邊形）

```sql
CREATE TABLE map_zones (
    id             INTEGER PRIMARY KEY AUTOINCREMENT,
    map_id         INTEGER NOT NULL,
    name           TEXT    NOT NULL,
    kind           TEXT    NOT NULL DEFAULT 'area'
                   CHECK (kind IN ('area','floor','restricted','evacuation')),
    polygon_json   TEXT    NOT NULL,   -- [[x,y],...] 比例座標 0..1（與 map_devices 同一座標系）
    color          TEXT    NOT NULL DEFAULT '#2A5C8A',
    opacity        REAL    NOT NULL DEFAULT 0.18,
    door_ids_json  TEXT    NOT NULL DEFAULT '[]',   -- 此區所含門（區域全開用）
    io_port_ids_json TEXT  NOT NULL DEFAULT '[]',   -- 此區所含 DO（區域全開可含 DO）
    enabled        INTEGER NOT NULL DEFAULT 1,
    sort_order     INTEGER NOT NULL DEFAULT 0,
    created_at_utc TEXT    NOT NULL,
    updated_at_utc TEXT    NOT NULL
);
CREATE INDEX ix_map_zones_map ON map_zones (map_id, sort_order);
```

- 多邊形用比例座標（0..1）與 `map_devices.x/y` 一致，縮放時只乘畫布尺寸（沿用 `LayoutPins` 同一套換算）。
- `door_ids_json`／`io_port_ids_json` 讓「區域全開」可同時開門與驅動 DO（§4.5）；空的區域只做視覺分區。

### 3.4 `access_io_triggers`（門禁事件 → DO 動作）

```sql
CREATE TABLE access_io_triggers (
    id            INTEGER PRIMARY KEY AUTOINCREMENT,
    name          TEXT    NOT NULL,
    door_id       INTEGER,            -- NULL＝任何門
    event_type    TEXT    NOT NULL CHECK (event_type IN
                  ('granted','denied','door_open','door_closed','door_held','tamper','emergency')),
    direction     TEXT    NOT NULL DEFAULT '' CHECK (direction IN ('','In','Out')),
    card_match    TEXT    NOT NULL DEFAULT '',   -- 空＝任何卡；可用前綴比對
    action        TEXT    NOT NULL CHECK (action IN ('pulse','on','off','toggle')),
    io_port_id    INTEGER,            -- 目標 DO 接點（io_ports.id）
    io_channel_id INTEGER,            -- 目標 Modbus 通道（io_channels.id）
    pulse_seconds INTEGER NOT NULL DEFAULT 0,   -- action=pulse 用，0＝用 cooldown_sec 當寬度
    delay_ms      INTEGER NOT NULL DEFAULT 0,   -- 觸發後延遲多久才動作（0–60000）
    cooldown_sec  INTEGER NOT NULL DEFAULT 0,   -- 同門同事件的重複觸發抑制（0＝不抑制）
    enabled       INTEGER NOT NULL DEFAULT 1,
    comment       TEXT    NOT NULL DEFAULT '',
    created_at_utc TEXT   NOT NULL,
    updated_at_utc TEXT   NOT NULL
);
CREATE INDEX ix_access_io_triggers_door ON access_io_triggers (door_id, event_type, enabled);
CREATE INDEX ix_access_io_triggers_port ON access_io_triggers (io_port_id);
```

- 事件來源：`door_events`（`granted`／`denied`）、門磁推導的 `door_open`／`door_closed`／`door_held`（§4.2）、`tamper`（控制器防拆或 `access_coercion`）、`emergency`（§4.3）。
- 一個事件可命中多條 trigger（依 `id` 排序執行，全部隔離在 try／catch）。
- 冷卻：同一 `(trigger_id, door_id)` 在 `cooldown_sec` 內只觸發一次（記憶體字典＋`door_events` 時間戳雙保險）。

### 3.5 需要的設定鍵（`app_settings`）

| 鍵 | 預設 | 說明 |
| --- | --- | --- |
| `map.links.visible` | `1` | 地圖顯示關聯線 |
| `map.zones.visible` | `1` | 地圖顯示分區 |
| `map.legend.visible` | `1` | 顯示圖例 |
| `access.door_held_seconds` | `60` | 門磁連續開啟超過 N 秒 → `door_held` 事件＋`alarm_relay` 脈衝 |
| `access.exit_button_hold_ms` | `300` | 出口按鈕去抖（沿用 `io_ports.debounce_ms` 為上限） |
| `access.trigger.max_depth` | `4` | 防迴圈：連鎖深度上限 |
| `access.trigger.max_per_minute` | `60` | 防迴圈：每分鐘總動作上限 |

## 4. 相互連動規則

### 4.1 門禁 → IO（刷卡事件驅動 DO）

```
door_events.InsertDedupe(...) 成功（added=true）
  → DoorEventBus.Publish(doorEvent)               // 既有 PongeeDoorMonitor.EventInserted 已有，改成集中發佈
  → AccessIoTriggerEngine.OnDoorEvent(doorEvent)  // 新（純函式決策 + 執行器）
      ├─ 找 access_io_triggers 命中（door_id、event_type、direction、card_match、enabled）
      ├─ 冷卻檢查（cooldown_sec）
      ├─ delay_ms > 0 → 排程（CancellationToken，地圖／設定關閉時取消）
      └─ action：
           pulse  → IoMonitorHost.WriteOutputByIoChannelAsync(ch, true)
                    → Task.Delay(pulse_seconds 或 cooldown_sec) → WriteOutputByIoChannelAsync(ch, false)
           on/off → 直接寫 true／false（持續到下次指令）
           toggle → 讀 States(deviceId) 後反相
```

- 典型設定：放行 → `lock_relay` 脈衝（`AccessDoor.OpenSeconds`）；拒絕 → `reader_beep` 1 拍；強制開門 → `alarm_relay` 脈衝 5 秒。
- 寫出沿用 `IoMonitorHost.DiagnoseOutputFailure` 的診斷字串，寫進 `alarm_events`（`access_io_trigger_failed`）與狀態列。
- 與既有 `IoRuleEngine` 的關係：**門禁觸發器不進 `io_rules`**（避免規則表被兩種觸發語意混在一起）；共用 `IIoOutputWriter` 與 `IoMonitorHost`。

### 4.2 IO → 門禁

| 來源 | 目標 | 規則 |
| --- | --- | --- |
| `exit_button`（DI 上升沿） | 開門 | `AccessDoorIoService.ExitButtonPressed(doorId)` → `PongeeDoorCommandService.OpenDoorAsync(doorId)`（仍受互鎖／啟用檢查）；結果寫 `alarm_events`（`access_exit_button`） |
| `door_sensor`（DI 變化） | 門狀態 | 上升沿（門開）→ 記憶 `DoorOpenedAtUtc`、發 `door_open`；下降沿 → 發 `door_closed` 並結算「開啟秒數」；持續超過 `access.door_held_seconds` → 發 `door_held`（只發一次）＋ `alarm_relay` 脈衝 |
| `door_sensor`＋`lock_relay` | 強制開門 | 未經放行／按鈕而門磁在 N 秒內變開 → `tamper` 事件 |
| 火警 DI（`role` 無、以 `io_rules` 或新 trigger `event_type=emergency`） | 緊急全開 | 既有 `IoActionKind.AccessEmergency`（`all`／`group:N`）→ `AccessEmergencyService`；本系列補「由 DI 直接觸發」的預設規則模板 |
| 出口按鈕 / 門磁 | 互鎖 | 沿用 `AccessInterlockRepository.RecordOpening`／`FindBlock`；門磁開啟時也寫 `RecordOpening`（讓互鎖對「實際開著的門」生效，不只靠命令） |

- 去抖：`io_ports.debounce_ms`（預設 50–200ms），`IoDeviceMonitor` 已做去抖；門狀態機只吃去抖後結果。
- 順序保證：`exit_button` 與 `door_sensor` 走同一序列（`AccessDoorIoStateMachine` 單執行緒佇列），避免「按鈕 → 開門 → 門磁 → 又觸發按鈕」的亂序。

### 4.3 攝影機 ↔ 門 ↔ IO 關聯

- 門 → 攝影機：沿用 `AccessDoor.CameraChannelId`（刷卡事件連動截圖／書籤 §157、地圖右鍵回放 §409／§428）。
- 攝影機 → 門：反向索引由 `AccessDoorRepository.List()` 建（`camera_channel_id → door_ids`），地圖選攝影機圖釘時資訊卡列出「相關門」。
- IO → 攝影機：`io_channels.camera_id`（既有 `IoRepository` 綁定）；DI 事件截圖沿用 `IoRuleActionKind.Snapshot`。
- 地圖上的線：`door_camera`／`door_io`／`io_io`／`trigger`／`interlock` 五種（§3.2），線寬 1.5、hover 加粗、選取節點時高亮相鄰線。

### 4.4 防迴圈

1. **來源分離**：門禁觸發器只由 `door_events`／門狀態機驅動，DO 寫出不回饋成門禁事件。
2. **DI → 規則 → DO →（若 DO 接到門）**：`IoRuleEngine` 的冷卻（`retrigger_sec`）＋ `access.trigger.max_depth`（同一條因果鏈最多 4 層）；超過即丟棄並記 `alarm_events`（`io_chain_depth_exceeded`）。
3. **冷卻與速率**：`access_io_triggers.cooldown_sec`（單條）＋ `access.trigger.max_per_minute`（全域）。
4. **去重**：`door_events.InsertDedupe` 的 `_dedupeWindow` 已防重複刷卡；門磁狀態機只在邊緣動作（不隨輪詢次數重複）。
5. **自我參照**：`trigger` 的目標 DO 若與門的 `exit_button`／`door_sensor` 是同一個 `io_port_id`，儲存時拒絕（避免自己觸發自己）。

### 4.5 區域全開（含 DO）

- 沿用 §415 的區域全開（Ctrl 選取／框選多門 → 二次確認 → 逐台 `PongeeAccessHost.OpenDoorAsync`），擴充兩點：
  1. 選取來源可以是 `map_zones`（點分區 → 「開啟此區全部門」）；
  2. 分區的 `io_port_ids_json` 若有 DO，對每顆 DO 呼叫 `IoMonitorHost.WriteOutputByIoChannelAsync(ch, true)`，並在 `pulse_seconds` 後寫回 false（若 `io_ports` 有 pulse 設定）或維持 ON（`lock_relay` 類型）。
- 二次確認對話框列出「N 扇門、M 顆 DO」，結果狀態列顯示成功／失敗數與失敗原因（沿用 §415 的 `Map.RegionResult` 文案）。

## 5. 地圖 UI 規格

### 5.1 圖層與顯示

- 圖層開關（左側工具列或地圖工具列）：攝影機、IO（DI／DO）、卡機、**關聯線**、**分區**、**圖例**。狀態存 `map.links.visible`／`map.zones.visible`／`map.legend.visible`。
- 縮放：`LayoutPins` 同一套比例座標；關聯線與分區用 `ScaleTransform` 或重算點座標（建議重算，避免線寬跟著放大）。

### 5.2 統一圖釘狀態色與徽章

| 圖釘 | 正常 | 活動／事件 | 離線／異常 |
| --- | --- | --- | --- |
| camera | `camera_normal` 綠框 | `camera_alarm` 橘框粗 3（§430） | 灰階＋⚠ |
| door | `door_normal` 藍框 | 放行 `door_granted` 綠框／拒絕 `door_denied` 紅框（§412） | 灰階半透明＋⚠（§414） |
| DI | `di_normal` 白框 | 觸發中橘框粗 3 | 模組離線灰階 |
| DO | `do_normal` 白框 | ON 綠框粗 3（§432）／脈衝中閃爍 | 寫出失敗紅框 |

- 徽章（右下角小字）：door 顯示最後刷卡時間／卡號（§412）；DI 顯示「觸發 N 秒前」；DO 顯示「ON／脈衝中」；camera 不變。
- 滑鼠 hover：tooltip 顯示名稱＋最後更新時間＋來源（IO 模組／控制器）。

### 5.3 選取資訊卡（右下角或右側抽屜）

點圖釘或關聯線後顯示：
- 標題：種類圖示＋名稱＋（門：互鎖組／時段群組；DI／DO：模組＋通道；camera：頻道）。
- 狀態列：即時值（門開／關、DI 0／1、DO ON／OFF／脈衝剩餘秒）。
- 關聯：攝影機、門、IO 接點清單（可點擊跳選並高亮）。
- 動作按鈕：門「開門／回放／刷卡紀錄」；DO「ON／OFF」；camera「即時畫面／回放」；DI「看規則」。
- 事件：最近 5 筆相關事件（時間軸樣式，見 §5.4）。

### 5.4 事件脈衝與時間軸

- 新事件（刷卡、DI 觸發、DO 寫出、門開／關）在圖釘上產生 1 圈脈衝（600ms，沿用 `_pulseTimer` 380ms 節拍改成可設定），顏色依事件種類（放行綠／拒絕紅／DI 橘／DO 藍）。
- 底部時間軸（可收合）：最近 50 筆事件，格式 `HH:mm:ss 種類 名稱 摘要`，點一列 → 選取對應圖釘並閃爍；支援暫停（`Pause` 時不再自動捲動）。
- 資料來源：`door_events`（門禁）＋`alarm_events`（IO）＋記憶體中的 DO 寫出紀錄；重新開啟地圖時載入最近 50 筆。

### 5.5 分區與樓層

- 分區：半透明多邊形＋名稱標籤（`map_zones.color`／`opacity`），點擊分區選取並顯示資訊卡（含「開啟此區全部門」）。
- 樓層：沿用 `maps` 多張圖（一張＝一層）；地圖切換下拉顯示「樓層／名稱」，可用 `map_zones.kind='floor'` 標記單層範圍。
- 分區編輯（編輯器）：多邊形頂點拖拉、新增／刪除頂點、設定名稱／顏色／透明度／所含門與 DO。

### 5.6 搜尋／圖例／縮放至選取

- 搜尋框：輸入名稱關鍵字 → 下拉清單（圖釘、門、IO、攝影機），Enter 選取並縮放至該點（`_zoom` 設 2.5、置中）。
- 圖例：小面板列出圖示與顏色語意（可收合，狀態存設定）。
- 縮放至選取：工具列按鈕或雙擊圖釘，還原「整張圖」用既有雙擊空白處。

### 5.7 編輯器（`MapEditorWindow`）

- 圖釘放置沿用現有流程（§418／§431）。
- 新增「關聯」頁籤或右欄區塊：
  - 顯示自動推導線清單（門↔攝影機、門↔IO、DI↔DO、trigger、interlock），可勾選顯示／隱藏。
  - 手動關聯線：選來源圖釘 → 選目標圖釘 → 選 `link_type` → 加 `label`。
  - 分區：畫多邊形（點擊加點、雙擊閉合）、設定名稱／顏色／透明度、勾選所含門與 DO。
  - 門 ↔ IO 角色設定（`access_door_io_links`）：每扇門五個角色各一個下拉（選 `io_ports`），可設 `active_low`／`pulse_seconds`。
  - 刷卡觸發器（`access_io_triggers`）：清單＋新增／編輯／刪除，欄位同 §3.4。
- 所有新表單沿用 `Access.TimeCombo` 等既有樣式；深色配色（§426）。

## 6. API 清單（只加不刪）

| 方法 | 路徑 | 說明 |
| --- | --- | --- |
| GET | `/api/access/doors/{doorId}/io-links` | 取門的五個角色接點 |
| PUT | `/api/access/doors/{doorId}/io-links` | 設定／清除角色（body：role、ioPortId、activeLow、pulseSeconds） |
| GET | `/api/access/io-triggers` | 列出刷卡觸發器（可帶 `doorId`） |
| POST | `/api/access/io-triggers` | 新增觸發器 |
| PUT | `/api/access/io-triggers/{id}` | 更新觸發器（含 enable） |
| DELETE | `/api/access/io-triggers/{id}` | 刪除觸發器 |
| POST | `/api/access/io-triggers/{id}/test` | 以模擬事件試跑（不改狀態、回傳會命中哪些動作） |
| GET | `/api/maps/{mapId}/links` | 關聯線（含自動推導＋手動，回傳座標） |
| POST | `/api/maps/{mapId}/links` | 新增手動關聯線 |
| DELETE | `/api/maps/{mapId}/links/{id}` | 刪除／隱藏關聯線 |
| GET | `/api/maps/{mapId}/zones` | 分區清單 |
| POST | `/api/maps/{mapId}/zones` | 新增分區 |
| PUT | `/api/maps/{mapId}/zones/{id}` | 更新分區（多邊形／顏色／所含門與 DO） |
| DELETE | `/api/maps/{mapId}/zones/{id}` | 刪除分區 |
| POST | `/api/maps/{mapId}/zones/{id}/open-all` | 區域全開（門＋DO，二次確認在 UI） |
| GET | `/api/maps/{mapId}/timeline` | 最近 N 筆事件（door_events＋alarm_events） |
| GET | `/api/maps/{mapId}/legend` | 圖例（前端可內建，端點供一致性） |
| WS | `/ws/map/{mapId}` | 即時事件推播（門禁／IO／DO 狀態），沿用既有 WebSocket 機制 |
| GET | `/api/access/config-backup` | 匯出整組門禁設定 JSON（§457 起含 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones`） |
| POST | `/api/access/config-backup/import` | 匯入（body：`json`／`dryRun`／`mode`；缺父表的參照列略過並計入 `skipped`） |
| POST | `/api/access/config-backup/rollback` | 回滾到指定或最新快照（含四張新表） |
| GET | `/api/access/config-backup/diff` | 差異報表（`?from=&to=`；含四張新表） |

- 既有端點不動；`/api/io/...` 維持原樣。
- 所有寫入端點寫稽核（`AuditCategories.Config`／`Access`）。

## 7. 測試與驗收策略

- **純函式優先**：`AccessIoTriggerMatcher`（事件→命中清單）、`AccessDoorIoStateMachine`（DI 邊緣→門狀態事件）、`MapLinkProjection`（自動推導線）、`MapZonePolygon`（比例座標命中測試）全部寫成 `HeliVMS.Shared` 純函式，先補單元測試（Shared +N）。
- **Storage**：新表 CRUD、唯一鍵、級聯清理、`EnsureSchema` 升級（v92→v93）保留既有資料；Storage +N。
- **App 契約**：`MapWindow` 圖層／資訊卡／時間軸／搜尋字串與 `MapEditorWindow` 新表單控制項名稱；App 契約測試 +N。
- **模擬（Modbus 不可用時）**：`FakeIoMonitorHost`（記錄寫出呼叫序列）＋`FakeDoorEventBus`（注入事件），驗證脈衝、延遲、冷卻、防迴圈深度；不需要實機。
- **實機（G1–G13）**：僅在文件標記 pending-hardware；模擬通過即可合併。

## 8. 分輪施工表（§438–§452）

| 節次 | 主題 | 產出 | 依賴 |
| --- | --- | --- | --- |
| §438 | 設計定稿 | 本文件＋`ACCESS-REDESIGN.md` §12.39 摘要＋文件契約測試 | — |
| §439 | schema v93：`access_door_io_links`＋`AccessDoorIoRepository` | Storage 表＋CRUD＋測試；`EnsureSchema` 升級 | §438 |
| §440 | schema v93：`access_io_triggers`＋`AccessIoTriggerRepository` | Storage 表＋CRUD＋驗證（自我參照拒絕） | §439 |
| §441 | schema v93：`map_links`＋`map_zones`＋`MapLinkRepository`／`MapZoneRepository` | Storage 表＋CRUD；多邊形驗證 | §439 |
| §442 | 純函式：`AccessIoTriggerMatcher`＋`AccessDoorIoStateMachine` | Shared 純函式＋單元測試（冷卻／延遲／深度） | §440 |
| §443 | 執行器：`AccessIoTriggerEngine`＋`DoorEventBus` 接線 | Alarms 服務＋`IoMonitorHost` 脈衝寫出＋診斷 | §442 |
| §444 | IO→門禁：出口按鈕／門磁／門未關／強制開門 | Alarms 服務＋`PongeeDoorCommandService` 接線＋事件 | §443 |
| §445 | 地圖關聯線投影＋顯示（唯讀） | `MapWindow` 畫線、圖層開關、hover 高亮 | §441 |
| §446 | 地圖分區顯示＋區域全開含 DO | `MapWindow` 多邊形、選取、二次確認、狀態列 | §445 |
| §447 | 選取資訊卡＋統一狀態色／徽章 | `MapWindow` 資訊卡抽屜、DO／DI 徽章 | §445 |
| §448 | 事件脈衝＋時間軸 | `MapWindow` 底部時間軸、`/api/maps/{id}/timeline` | §447 |
| §449 | 搜尋／圖例／縮放至選取 | `MapWindow` 工具列與搜尋框 | §447 |
| §450 | 編輯器：關聯線＋分區編輯 | `MapEditorWindow` 新區塊＋Storage 寫入 | §446 |
| §451 | 編輯器：門↔IO 角色＋刷卡觸發器表單 | `MapEditorWindow`／`AccessWindow` 新表單＋三語字串 | §450 |
| §452 | Web 端對應（API＋Web 門禁頁新分頁）＋全量回歸 | WebApi 端點、Web 頁面、全量回歸與覆蓋率重測 | §451 |

## 9. 風險與對策

| 風險 | 影響 | 對策 |
| --- | --- | --- |
| Modbus 實機不可用（G1–G13 pending） | 脈衝／延遲行為無法實測 | 以 `FakeIoMonitorHost`＋事件注入做模擬驗證；實機項目標 pending-hardware |
| 觸發鏈迴圈（DO → 門 → 事件 → DO） | CPU／裝置抖動 | 來源分離（§4.4）＋冷卻＋深度上限＋每分鐘上限 |
| 門磁 NC／NO 接線差異 | 門狀態相反 | `active_low` 欄位＋設定頁即時預覽（DI 目前值） |
| 地圖關聯線太多造成畫面雜亂 | 可讀性 | 圖層開關＋只顯示選取節點相鄰線＋線寬細／半透明 |
| 多邊形比例座標縮放誤差 | 分區錯位 | 沿用 `LayoutPins` 同一比例換算，縮放時重算而非 `RenderTransform` |
| 時間軸查詢拖慢地圖 | 開啟變慢 | `LIMIT 50`＋索引（`door_events(door_id, occurred_at_utc)` 既有；`alarm_events` 依時間） |
| schema 升級失敗 | 舊庫打不開 | 沿用 `EnsureMapDevicesSchema` 的交易式升級模式，先備份表再重建 |
| 觸發器設定錯誤（大量脈衝） | 誤動作 | 儲存前驗證、測試按鈕試跑（`/test` 不改狀態）、稽核紀錄 |

## 10. 節次紀錄（§438）

- 本文件建立：盤點 §2（地圖／IO／門禁現況與缺口）、資料模型 §3（4 張新表＋設定鍵）、連動規則 §4（門禁→IO、IO→門禁、攝影機↔門↔IO、防迴圈、區域全開含 DO）、地圖 UI §5、API §6、測試策略 §7、分輪施工表 §8（§438–§452）、風險 §9。
- 本輪不改程式；`docs/ACCESS-REDESIGN.md` §12.39 摘要指向本文件；新增文件契約測試 1 條。

## 11. 進度

| 節次 | 狀態 | 摘要 |
| --- | --- | --- |
| §438 | 完成 | 設計定稿（本文件）＋`ACCESS-REDESIGN.md` §12.39＋文件契約測試 |
| §439 | 完成 | schema **v94**：`SqliteStore.EnsureAccessIoMapTables()` 建 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers`（CHECK／UNIQUE／FK `ON DELETE CASCADE`／索引）；新增 `AccessIoMapRepository.cs`（`AccessDoorIoRepository`／`MapLinkRepository`／`MapZoneRepository`／`AccessIoTriggerRepository`）；`AccessIoMapRepositoryTests` +12（CRUD、UNIQUE 衝突、FK cascade、自我參照拒絕、重開保留既有門與地圖圖釘）；Storage 2,084 全綠；.NET 7,836（App 1,415、Shared 803、Storage 2,084；乾淨 clone 7,831） |
| §440 | 完成 | `HeliVMS.Shared` 新增 `AccessIoTriggerMatcher`（事件／方向／卡號比對、`cooldown_sec`、`delay_ms` 延遲佇列 `DrainDue`、`max_depth`、去重窗 1 秒、每分鐘上限、略過原因）與 `AccessDoorIoStateMachine`（DI 邊緣含 `active_low`、`door_open`／`door_closed`／`door_held`／`tamper`、出口按鈕授權）；`HeliVMS.Shared.Tests` +19（10＋9）；Shared 822 全綠；.NET 7,855（App 1,415、Shared 822、Storage 2,084；乾淨 clone 7,850） |
| §441 | 完成 | `HeliVMS.Alarms` 新增 `DoorEventBus`（發佈／訂閱、個別訂閱者例外隔離、`Clear`／退訂）與 `AccessIoTriggerEngine`（`HandleDoorEventAsync` 把 `door_events` 轉 `AccessIoDoorEvent`、`EventTypeOf` 映射 granted／denied／tamper、`DrainDueAsync` 呼叫注入寫出器做脈衝／on／off／toggle、脈衝到期寫回 false 且新脈衝以世代蓋過舊關閉排程、`pulse_seconds=0` 用 `cooldown_sec`、`Reload` 清冷卻重讀規則、可訂閱 `DoorEventBus`）；`AccessIoTriggerEngineTests` +13（假寫出器模擬 Modbus）；Alarms 709 全綠；.NET 7,868（App 1,415、Shared 822、Storage 2,084、Alarms 709；乾淨 clone 7,863） |
| §442 | 完成 | IO→門禁接線：`PongeeDoorMonitor`／`PongeeAccessHost` 新增 `DoorEventBus?` 參數，刷卡事件寫入後同時 `Publish`；新增 `AccessDoorIoMonitor`（DI 狀態注入 → 每扇門 `AccessDoorIoStateMachine` → `door_open`／`door_closed`／`door_held`／`tamper` 送 `AccessIoTriggerEngine.HandleDoorIoEventAsync`；出口按鈕上升沿 → 注入開門委派；火警 DI 上升沿 → `AccessEmergencyService.TriggerAsync`（`CardMatch` `group:N` 或 `all`）；`Reload` 重讀 `access_door_io_links`／`access_io_triggers`）；`AccessDoorIoMonitorTests` +9（DI 注入模擬 Modbus）；Alarms 718 全綠；.NET 7,877（App 1,415、Shared 822、Storage 2,084、Alarms 718；乾淨 clone 7,872） |
| §443 | 完成 | App 接線：`MainWindow` 建立共用 `DoorEventBus` 傳給 `PongeeAccessHost` 與 `AccessIoTriggerEngine`（寫出接 `IoMonitorHost.WriteOutputByIoChannelAsync`）；`AccessDoorIoMonitor`（出口按鈕 → `PongeeAccessHost.OpenDoorAsync` → `PongeeDoorCommandService.OpenDoorAsync`、火警 DI → `AccessEmergencyService`）；`DispatcherTimer` 每 500ms 把 `IoMonitorHost.States` 經 `io_ports` 對應成 DI 餵 `PollAsync` 再 `DrainDueAsync`；開關 `access.io_map.enabled`（"0" 停用）＋ `_accessIoMapStatus`（off／disabled／ok:N／error）＋例外只記日誌；收尾停計時器、Dispose 引擎與監看器、清匯流排；`AccessIoMapWiringContractTests` +1；.NET 7,878（App 1,416、Shared 822、Storage 2,084、Alarms 718；乾淨 clone 7,873） |
| §444 | 完成 | `HeliVMS.Shared` 新增 `MapLinkProjection`（`MapLinkKind` 五種、`MapLinkNode`／`MapLinkEdge`、五組輸入記錄、去重、互鎖兩兩成對、狀態色一般／活動／警報且警報優先、`ControlPoint` 貝茲控制點、`TouchesDoor`）；`MapWindow` 新增關聯線圖層：`MapLinksVisibleSettingKey`（`map.links.visible`）、`MapLinkToggleButton`、`RefreshMapLinks`／`BuildMapLinkEdges`／`LayoutMapLinks`／`ApplyLinkHighlight`／`OnMapLinkToggleClicked`，狀態色線、hover 與選取門相鄰線加粗高亮、縮放重算；`MapLinkProjectionTests` +9、`MapLinkLayerContractTests` +1；.NET 7,888（App 1,417、Shared 831、Storage 2,084、Alarms 718；乾淨 clone 7,883） |
| §445 | 完成 | `HeliVMS.Shared` 新增 `MapZonePolygon`（`Parse`、`Contains` 含邊界、`IsOnBoundary`、`Centroid`／`LabelPosition`、`DistanceToSegment`）；`MapWindow` 新增分區圖層（`map.zones.visible`、`MapZoneToggleButton`、填色／描邊／標籤、`RefreshMapZones`／`LayoutMapZones`、點分區 `SelectZone` 選取區內圖釘）；`MapZoneOpenButton`／分區右鍵「區域全開（含 DO）」（二次確認、逐台 `OpenDoorAsync`、分區 DO 與各門 `lock_relay` 寫 ON／脈衝寫回 OFF、狀態列摘要）；`MapZonePolygonTests` +9、`MapZoneLayerContractTests` +1；.NET 7,898（App 1,418、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,893） |
| §446 | 完成 | `MapWindow` 新增選取資訊卡（`MapInfoCard`／`MapInfoTitle`／`MapInfoStatus`／`MapInfoActions`／`MapInfoEvents`）：點卡機／攝影機／IO／分區都更新，顯示標題、即時狀態、操作鈕（開門／看即時／回放／DO ON／DO OFF／區域全開）與最近 5 筆相關事件；`CreateIoPin` 建 IO 徽章、`RefreshIoBadges` 依即時狀態上色（DI 觸發橘／OFF 灰，DO ON 綠含脈衝剩餘秒／OFF 灰）；`WriteDoAsync` 統一 DO 寫出；`Map.Info*`／`Map.Badge*` 三語鍵；`MapInfoCardContractTests` +1；.NET 7,899（App 1,419、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,894） |
| §447 | 完成 | `MapWindow` 事件脈衝（DI 觸發橘、DO 寫出藍，`_flashColor` 與 `_lastDiActive`／`_lastDoOn` 邊緣偵測）＋底部時間軸（`MapTimelinePanel`／`MapTimelineList`／`MapTimelinePauseButton`，最近 50 筆 `door_events`＋`alarm_events`，`HH:mm:ss 種類 名稱 狀態`，點列選取圖釘、高亮關聯線、脈衝並更新資訊卡；可暫停）；`Map.Timeline*` 7 個三語鍵；`MapTimelineContractTests` +1；.NET 7,900（App 1,420、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,895） |
| §448 | 完成 | `MapWindow` 工具列新增搜尋框 `MapSearchBox`＋建議下拉 `MapSearchCombo`（不分大小寫篩選門／IO／攝影機名稱、最多 8 筆、Enter 選取、Esc 清空）與 `ZoomToPin`（`_zoom=2.5` 夾在整張圖與 8 倍、置中、選取、脈衝、更新資訊卡）；圖例面板 `MapLegendPanel`（標題／門禁／DI／DO／攝影機／關聯線六行語意）與 `MapLegendToggleButton`、`map.legend.visible` 開關（存 `app_settings`）；`Map.Search*`／`Map.ZoomedTo`／`Map.Legend*` 12 個三語鍵；`MapSearchLegendContractTests` +1；.NET 7,901（App 1,421、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,896） |
| §449 | 完成 | `MapEditorWindow` 右欄新增「關聯線」區塊（`MapLinkSourceCombo`／`MapLinkTargetCombo`／`MapLinkTypeCombo`／`MapLinkAddButton`／`MapLinkList`／`MapLinkToggleButton`／`MapLinkDeleteButton`；唯一鍵衝突 `SqliteException` → `MapEditor.LinkDuplicate` 提示）與「分區」區塊（`MapZoneDrawButton`／`MapZoneFinishButton`／`MapZoneCancelButton`、畫布點擊加頂點 `_zoneVertices`＋`DrawZonePreview`、`MapZoneNameBox`／`ColorBox`／`DoorIdsBox`／`IoPortIdsBox`／`MapZoneList`／新增／更新／刪除；寫入前驗證至少 3 點、座標 0–1、`ArgumentException` 提示）；`MapEditor.Link*`／`MapEditor.Zone*` 三語鍵；`MapEditorLinkZoneContractTests` +1；.NET 7,902（App 1,422、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,897） |
| §450 | 完成 | `AccessWindow` 卡機抽屜（`DoorEditor`）新增門禁 IO 角色欄位（`DoorIoSensorBox`／`ExitBox`／`LockBox`／`AlarmBox`／`BeepBox`、`DoorIoActiveLowCheck`、`DoorIoPulseBox`、套用／清除鈕 → `AccessDoorIoRepository.Set`／`Delete`）與刷卡觸發器表單（`DoorTriggerNameBox`／`EventBox`／`ActionBox`／`ChannelBox`／`PulseBox`／`DelayBox`／`CooldownBox`／`EnabledCheck`／新增更新刪除鈕／`DoorTriggerList` → `AccessIoTriggerRepository` CRUD）；選取門帶入角色與觸發器清單；`Access.IoRole*`／`Access.Trigger*`／`Access.IoNone` 三語鍵；`AccessDoorIoTriggerFormContractTests` +1；.NET 7,903（App 1,423、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,898） |
| §451 | 完成 | `WebApi` 新增 `MapAccessIoMapEndpoints`：`/api/access/doors/{doorId}/io-links` GET／PUT（五角色、`active_low`、`pulse_seconds`，PUT 一次替換並清除未給角色，稽核 `access.door.io_links`）、`/api/access/io-triggers` GET（`?doorId`）／POST／PUT／DELETE 與 `/{id}/test`（`AccessIoTriggerMatcher` 乾跑，回 `matched`／`skip`／`dryRun`，不寫 DO）、`/api/maps/{mapId}/links` GET／POST（唯一鍵 409）／DELETE、`/api/maps/{mapId}/zones` GET／POST／PUT／DELETE、`/api/maps/{mapId}/timeline?since=&limit=`（`door_events`＋`alarm_events` 合併新到舊、limit 夾 1–200）；`WebApiHost` 註冊 5 個新倉儲；`AccessIoMapApiTests` +8；.NET 7,911（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 631；乾淨 clone 7,906） |
| §452 | 完成 | Web 端對應：`index.html` 卡機管理頁新增「門禁 IO 角色」表單（五角色下拉＋`active_low`＋`pulse_seconds`，讀寫 `/api/access/doors/{id}/io-links`）與「門禁觸發器」表單（清單＋新增／更新／刪除／試運行，接 `/api/access/io-triggers`）；新增「地圖卡機」頁（地圖選單、關聯線清單／新增／刪除、分區清單／新增／編輯／刪除、事件時間軸定時刷新）；`app.js` 新增 20 餘個函式與 `DOOR_IO_ROLES`／`ACCESS_MAP_TIMELINE_INTERVAL_MS`；`i18n.js` 新增 97 個雙語鍵；`app.accessiomap.test.js` +4 → vitest 115 檔 783；WebApi 補 `GET /api/io/channels` 與 `GET /api/maps` 並註冊 `IoRepository`，`AccessIoMapApiTests` +1 → Api 632；.NET 7,912（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907） |
| §453 | 完成 | 全量回歸：11 個 .NET 測試專案（`dotnet test HeliVMS.slnx -c Release`）＋ Web `npx vitest run` 全部通過；各專案 Alarms 718、Api 632、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,084 → .NET 7,912（乾淨 clone 7,907）＋ vitest 115 檔 783；首次全量僅 `RecordingCapacityApiTests` 一條偶發紅（單獨與第二次全量皆全綠）；本節無程式碼變更，覆蓋率沿用 §416 |
| §454 | 完成 | 合併覆蓋率重測（同 §416 方法：coverlet `XPlat Code Coverage` 11 專案、合併 12 份 cobertura）：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；AccessIoMapRepository 577/599（96.3%）／196/264（74.2%）、AccessIoTriggerMatcher 112/113（99.1%）／46/48（95.8%）、AccessDoorIoStateMachine 79/81（97.5%）／36/38（94.7%）、MapLinkProjection 105/111（94.6%）／48/54（88.9%）、MapZonePolygon 69/69（100.0%）／52/52（100.0%）、AccessIoTriggerEngine 155/163（95.1%）／69/90（76.7%）、AccessDoorIoMonitor 154/171（90.1%）／76/95（80.0%）、DoorEventBus 32/37（86.5%）／3/4（75.0%）、MapDoorSwipe 0/11（0.0%，僅 WPF 使用）；首次量測 Recording 一條 `SegmentRecorderTests` 偶發紅，重跑全綠；無程式碼變更 |
| §455 | 完成 | UIAutomation 實機驗收（Windows PowerShell 5.1＋`UIAutomationClient`，對執行中的 App PID 12924、Responding=True）：設定中心側欄選「門禁」→ `AccessWindow` 逐一切 26 頁（HeadingText 與按鈕文字 26/26 一致）；「卡機管理」頁的門禁 IO 角色與觸發器 21 個控制項全部存在且 offscreen=0，選第一扇門後 `DoorIoLockBox` 帶入 `DO DO 1（#71）`、`DoorIoPulseBox=2`、`DoorTriggerList` 1 筆且選取後 `DoorTriggerNameBox=UIA驗收觸發器`；`DoorIoApplyButton`／`DoorTriggerUpdateButton` 觸發後狀態列顯示「已儲存門 #1 的 IO 角色」／「已儲存觸發器 #2」，無例外；`MapWindow` 12 個控制項齊全，`MapLinkToggleButton`／`MapZoneToggleButton`／`MapLegendToggleButton` 各切兩次並還原（圖例面板可見性 True→False→True），分區標籤「UIA驗收分區」在畫布上渲染、時間軸 8 筆；搜尋框輸入 `DI`＋Enter 縮放並更新資訊卡（「已縮放至 ADAM-6250 · DI 1」／「IO：ADAM-6250 · DI 1」）；DO 圖釘點擊（`PostMessage` WM_LBUTTONDOWN/UP）後狀態列顯示「DO ADAM-6250 · DO 3 切換失敗：IO 模組未啟動、停用或離線」（無硬體，預期）且無例外；關窗後程序存活、`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48 無新增；驗收用暫存資料（分區／關聯線／觸發器／IO 角色各 1 筆）已於驗收後刪除還原；無程式碼變更、測試計數維持 .NET 7,912（乾淨 clone 7,907）＋ vitest 115 檔 783 |
| §456 | 完成 | 文件一致性巡檢：9 份文件基線統一為 .NET 7,912（App 1,423）＋ vitest 115 檔 783、覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§455；修掉 README／CHANGELOG／REMAINING-WORK 共 94 處字面 `\n` 分隔符、REMAINING-WORK 基線列覆蓋率改 §454、schema v92→v94（ACCESS-REDESIGN／RELEASE-PROCESS／CHANGELOG）、本文件進度表排序與重複字、PERFORMANCE-BASELINE 補 §455／§456 註記；`AccessConfigBackupRepository.Tables` 未含 §439 四表記為後續可補項；無程式碼與測試變更 |
| §457 | 完成 | 設定備份納入新表：`AccessConfigBackupRepository.Tables` 新增 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones`（快照與差異比對沿用同一白名單），`InsertRow` 對外鍵失敗（`io_channels`／`io_ports`／`maps` 父列不存在）改為略過並計入 `SkippedRows`；新增 `AccessConfigIoMapBackupTests` 4 條，突變 3 處（拿掉 IO 兩表、拿掉地圖兩表、外鍵失敗改回不略過）皆紅→還原→綠；Storage 2,088、.NET 7,916（App 1,423；乾淨 clone 7,911）＋ vitest 115 檔 783 不變 |
| §458 | 完成 | API 端點層備份測試：新增 `AccessConfigIoMapBackupApiTests` 3 條——`GET /api/access/config-backup` 匯出 JSON 含四表 → `POST /import` overwrite 還原；`POST /auto/run` 快照 → 清空四表 → `POST /rollback` 還原；`GET /diff?from=快照&to=current` 報表顯示 `map_links` 修改 1、`access_io_triggers` 新增 1、`map_zones` 刪除 1。端點沿用 §457 白名單、無需改端點；突變 4 處（匯出回空 JSON、匯入固定乾跑、diff 來源目標對調、回滾固定乾跑）皆紅→還原→綠；Api 635、.NET 7,919（乾淨 clone 7,914） |
| §459 | 完成 | Web 設定備份與維護頁接新表：備份區塊新增 `access-backup-snapshot`（`createAccessBackupSnapshot` → POST `/api/access/config-backup/auto/run`）；差異報表以 `ACCESS_DIFF_TABLE_LABELS` 顯示四張新表雙語名稱；`i18n.js` 新增 `backup.snapshot*`／`diff.table*` 7 鍵並更新 `backup.hint`／`diff.hint`；新增 `app.accessbackupiomap.test.js` 3 條，突變 4 處（差異不用新表名稱、建立快照打錯端點、表名鍵拿掉原始表名、備份說明拿掉新表）皆紅→還原→綠；vitest 116 檔 786（+1 檔 +3）、.NET 7,919 不變 |
| §460 | 完成 | 全量回歸（`dotnet test HeliVMS.slnx -c Release` ＋ Web vitest）：11 個 .NET 測試專案與 116 檔 786 條 vitest 全部通過；各專案 Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088 → .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786；§457–§459 新程式碼（`AccessConfigBackup` 表清單、`AccessConfigIoMapBackupApiTests`、Web 備份表單與差異表名）全綠；首次全量 4 條偶發紅（Media／Recording／Storage／Api 各 1，皆為已知時序類），其中 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數` 因 `BasisMinutes` 容忍度 0.1 分鐘太緊（全量連三次紅、單獨 2/2 綠），已放寬為依實測請求耗時並讓速率與 `BasisMinutes` 互驗；修正後 Api 635 全綠；無產品程式碼變更、覆蓋率沿用 §454 |
| §461 | 完成 | 合併覆蓋率重測（同 §454 方式、11 專案合併 11 份 cobertura）：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；§457–§459 新程式碼 `AccessConfigBackup.cs` 237/246（96.3%）／84/97（86.6%）、`AccessConfigSnapshots.cs` 92.5%／98.6%、`AccessConfigDiff.cs` 96.0%／91.5%、`ApiEndpoints.cs` 98.6%／86.5%、`WebApiHost.cs` 97.8%／76.3%；Web 備份表單為 JS 由 vitest 守門；無程式碼變更 |
| §462 | 完成 | 系列收尾：重建 App Release（0 警告／0 錯誤，`HeliVMS.App.dll` 2,228,224 bytes／2027-01-02 09:17:31）並重啟（PID 1920、Responding=True、crash log 57,641 bytes 無新增）；工作樹僅未追蹤 `QctekBackupSystemApiTests.cs`、`main`＝`origin/main`（`f3801c76`）、D 槽 77.7 GB；基線：.NET 7,919（Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088；乾淨 clone 7,914）＋ vitest 116 檔 786、合併覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）、schema v94；待決策 G10（實機序列埠／WMI）與 G12（正式 WPF 視窗人工驗收）維持 pending-hardware |
| §463 | 完成 | G10 軟體面（序列埠抽象與假序列埠測試）：`IPongeeSerialPort` 抽象已存在（§239），補 `PongeeSerialPortContractTests` 11 條——埠不存在開埠失敗與重試恢復、傳輸中斷線自動重開、寫入斷線關埠並切回接收方向、位元組一位元組分段到達、半截回應逾時關埠、RS-485 方向切換時序（送前發送／送後接收／寫入失敗仍切回）、`PongeeFrame`→傳輸→`PongeeResponse` round-trip、RS-422 開通道封包、`Win32SerialPort` 未開埠防護／COM256 開埠例外／方向 hook 只在變化時觸發；突變 3 處皆紅→還原→綠；Devices 512、.NET 7,930（乾淨 clone 7,925）；無產品程式碼變更、實機序列埠／WMI 仍 pending-hardware |
| §464 | 完成 | 地圖事件時間軸改成按鈕控制：`MapWindow` 工具列新增 `MapTimelineToggleButton`（`OnMapTimelineToggleClicked`），`MapTimelinePanel` 預設 `Visibility="Collapsed"`，設定鍵 `map.timeline.visible`（只有 "1" 展開）、`_timelineVisible` 預設 false、`ApplyTimelineVisibility`／`RefreshTimeline` 收合時跳過、展開時立即重讀；`I18n` 新增 `Map.TimelineOn`／`Off`／`Tip` 三語；`MapTimelineContractTests` 補斷言；突變 4 處皆紅→還原→綠；測試數不變（App 1,423、.NET 7,930） |
| §465 | 完成 | 設定中心可編輯下拉空白修正：SettingsTheme.xaml／App.xaml 隱式 ComboBox 範本補 PART_EditableTextBox 與 IsEditable 觸發器（WebPortBox／QctekPortBox／SharePortBox／NotifySmtpPortBox／IoPortBox 等先前顯示空白）；新增 SettingsEditableComboTemplateContractTests 1 條、突變 3 處皆紅→還原→綠；App 1,424、.NET 7,931 |
| §466 | 完成 | IO 連動規則表單欄位顯示異常修正：`SettingsTheme.xaml` 可編輯文字框留白 12/30 → 10/26；`SettingsWindow.xaml` 秒數下拉 `IoRuleRetriggerBox`／`IoRuleOutputSecBox`／`IoRuleResetBox` 46 → 64、`IoRuleDelayBox` 60 → 64、移除 7 處 `Foreground="Black"`；`SettingsEditableComboTemplateContractTests` 補斷言、突變 5 處皆紅→還原→綠；測試數不變（App 1,424、.NET 7,931） |
| §467 | 完成 | 設定中心可編輯下拉建議選項補回：`SettingsWindow.PopulateSettingsSuggestionCombos` 被清成空方法，補回 38 個 `FillAccessCombo` 建議清單與實作、`eventTypes` 補 `io_input` 等 5 種；新增 `SettingsComboSuggestionsContractTests` 1 條、突變 4 處皆紅→還原→綠；App 1,425、.NET 7,932（乾淨 clone 7,927） |
| §468 | 完成 | 設定中心事件類型下拉在地化：`RuleEventTypeBox`／`IoRuleEventTypeBox` 改走 `EventTypeText.KnownTypes`＋`Label`（繁中名稱、`Tag` 保留代號），新增 `FillEventTypeCombo`／`EventTypeKeyOf`、讀值包 `EventTypeKeyOf`、寫值轉 `Label`；新增 `SettingsEventTypeLocalizationContractTests` 1 條、突變 4 處皆紅→還原→綠；App 1,426、.NET 7,933（乾淨 clone 7,928） |
| §469 | 完成 | 事件中心類型與說明欄在地化：新增 `IdentifierText`（識別碼逐段三語翻譯、認不出原樣回傳）、`EventTypeText.Label` 接稽核動作代碼、`TypeLabel`／`RefreshTypes` 改顯示在地化名稱；`EventDetailText` 新增錄影閘門／卡片到期檢查／設定鍵／key=value 四種格式；`I18n` 新增 18 個三語鍵並改 `EventCenter.ListHeading`；新增 Storage 2 條、Alarms 3 條、App 1 條（含稽核動作代碼全掃）；突變 4 處皆紅→還原→綠；App 1,427、Storage 2,090、Alarms 721、.NET 7,939 |
| §470 | 完成 | 事件中心說明欄剩餘英文補完：`IdentifierText` 補 141 個詞條（設定鍵詞彙與詳情鍵名）、`EventDetailText` 的 `key=value` 容許值含空白且值也翻譯、新增備份檔案摘要與多行 detail 只翻第一行；`I18n` 新增 `EventCenter.DetailBackupFile`；Storage +1（掃描全部設定鍵）、Alarms +1；突變 4 處皆紅→還原→綠；Storage 2,091、Alarms 722、.NET 7,941（乾淨 clone 7,936） |
| §471 | 完成 | 設定中心角色欄在地化：角色下拉選項改 `Tag` 保留代碼、文字走 `Settings.RoleAdmin`／`RoleViewer`（管理員／監看者），使用者清單與新增訊息改 `RoleLabel`，讀值改讀 `Tag`；`IdentifierText` 補 `admin`／`viewer`；新增 `SettingsRoleLocalizationContractTests` 1 條、突變 4 處皆紅→還原→綠；App 1,428、.NET 7,942（乾淨 clone 7,937） |
| §472 | 完成 | 警報管理器類型欄與全域殘餘代碼在地化巡檢：`AlarmManagerWindow`／`AuditLogWindow`／`FailoverWindow`／`ExportCenterWindow`／`MapWindow`／`PlaybackWindow`／`SmartwallWindow`／`SearchWindow`／`SystemHealthWindow`／`EventCenterWindow`（CSV 類型）改走 `EventTypeText.Label`／`IdentifierText`／`EventDetailText`／`AlarmStatus.*`／`AlarmPriority.*`；`IdentifierText` 補 queued／running／cancelled／pending；新增 `LocalizationSweepContractTests` 1 條、突變 4 處皆紅→還原→綠；App 1,429、.NET 7,943（乾淨 clone 7,938） |
| §473 | 完成 | 人員基本資料匯入匯出（相容原廠 Pongee 格式）：新增 `AccessEmployeeCsv`（Big5／UTF-8 自動判斷、原廠尾逗號表頭、依表頭名稱對應欄位、日期 yyyy/M/d、逐列錯誤）；`AccessWindow` 人員區新增 `EmployeeImportButton`／`EmployeeExportButton`（同卡號更新、部門自動建立、ClassID 對時間區群組）；`I18n` 新增 6 個三語鍵；Storage +4、App +1；突變 4 處皆紅→還原→綠；App 1,430、Storage 2,095、.NET 7,948（乾淨 clone 7,943） |
| §474 | 完成 | 人員基本資料日期預設：發卡／啟用預設當日、失效預設 2199/12/31；桌面 `ApplyEmployeeDateDefaults`（切頁／載入／選列套用）與 `OnEmployeeAddClicked` 帶入三個日期；Web `applyEmployeeDateDefaults`（載入／選取／重設後套用）；新增 App 1 條＋vitest 2 條；突變 4 處皆紅→還原→綠；App 1,431、.NET 7,949（乾淨 clone 7,944）、vitest 117 檔 788 |
| §475 | 完成 | 門禁人員清單選列部門轉型修正：`EmployeeDeptBox.SelectedValue` 不再直接塞表格的部門名稱字串（會把空字串轉 long 拋 `FormatException`），改依名稱找回 `AccessDepartment` 後選 `Id`；新增 `AccessEmployeeSelectionContractTests` 1 條、突變 2 處皆紅→還原→綠；App 1,432、.NET 7,950（乾淨 clone 7,945） |
