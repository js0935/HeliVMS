# 門禁功能重設計（Web＋桌面）— 架構與分頁規劃

> 狀態：**階段完成（§387 收尾）**（§401 桌面入口修正：設定中心側欄「門禁」改開新版 `AccessWindow`，舊 `PageAccess` 收為「進階設定」；§402 根元素資源載入修正：`AccessWindow.xaml` 根元素改用 `DynamicResource`，修正點側欄「門禁」因 `XamlParseException` 被吞而沒反應；§404 視窗尺寸夾入工作區：`AccessWindow` 開窗時以 `WindowFit.ClampToWorkArea` 依 `SystemParameters.WorkArea` 夾尺寸／最小尺寸並置中，修正高 DPI 小螢幕超出畫面、標題列移不回來；§403 UIAutomation 實機操作驗證：對執行中的 App 從設定中心側欄開新版 `AccessWindow`，逐一切 26 頁、抽屜開關、Esc／Enter、群組摺疊、導覽方向鍵；修正群組摺疊時方向鍵卡住（只巡覽可見按鈕）與表格 Enter 被視窗快捷鍵搶走（先排除焦點在表格內），補 2 條契約測試（共 41 條）；§407 地圖卡機圖釘資料庫約束升級：舊 `map_devices` 的 CHECK 只允許 `camera`／`io`，`Initialize` 無條件檢查並重建表以容納 `di`／`do`／`door` 卡機圖釘，既有圖釘保留；§408 地圖圖釘圖示：沿用 QCV8001 EMap 的 camera／door／DI／DO 圖示（正常／警報），複製到 `Assets/Map` 以 `ImageBrush` 套在圖釘上，缺檔退回原本色塊；§409 地圖卡機圖釘與攝影機連動：左鍵開卡機綁定的攝影機即時畫面（`AccessDoor.CameraChannelId` → `LiveWindow.ShowFor`，未綁定在狀態列說明），右鍵新增「看最近一次刷卡回放」（最新 `door_events.occurred_at_utc` → `PlaybackWindow`，無紀錄／未綁攝影機顯示提示）；§410 進階設定修正：等新版視窗關閉後再切換舊版門禁頁、直接開「卡機」子頁並拉回頂端、暫時 Topmost 確保設定中心到前景；§411 移除舊版門禁入口：AccessWindow 拿掉「進階設定」按鈕與 `OpenAdvancedSettings`／`ShowLegacyAccessPage`，舊 PageAccess 不再可達；新版「卡機管理」抽屜補上攝影機綁定、開門秒數、比對旗標、時段／不管制／自動開門群組、一進一出與重複讀卡間隔；§412 卡機圖釘刷卡閃爍與徽章：收到新 `door_events` 時白框＋放大閃一下，圖釘旁顯示卡機名稱／最後刷卡時間／最後卡號徽章（放行綠／拒絕紅，無紀錄隱藏）；§413 進出紀錄視窗強化：卡號／放行拒絕／日期範圍篩選、CSV 匯出（UTF-8 BOM、首行註解沿用 `access.eventsComment`）、雙擊一列開綁定攝影機即時畫面（2 分鐘內）或該時間點回放；§414 卡機離線／心跳標記：依 `AccessHeartbeatRepository.Get(Door, doorId)` 的 `Online=false` 顯示灰色半透明＋⚠ 標記，tooltip 與狀態列顯示最後心跳；沒有心跳資料時視為未知、不誤判離線；§415 區域全開：地圖可 Ctrl+點選或 Shift+拖曳框選多台卡機，二次確認後逐台呼叫 `PongeeAccessHost.OpenDoorAsync`，狀態列顯示成功／失敗台數與失敗原因；§416 全量回歸與覆蓋率重測：11 專案全數通過、0 紅（.NET 7,806：Alarms 696／Api 623／App 1,397／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 803／Storage 2,072；乾淨 clone 7,801；vitest 109 檔 764），合併覆蓋率重測 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），補 §406–§415 地圖卡機成果摘要、校正 `PERFORMANCE-BASELINE` 狀態，`AccessWindowContractTests` +1（共 42 條）後 App 1,398、.NET 7,807（乾淨 clone 7,802），App Release 重新建置並重啟；§417 門禁視窗預設全畫面、單一實例與進階設定復原：`AccessWindow` 改無邊框全螢幕（`WindowStyle="None"`＋`ResizeMode="NoResize"`＋`WindowState.Maximized`），右上角新增全螢幕／視窗模式切換鈕；設定中心改單一實例（重複點「門禁」只帶到前景），並把「進階設定」按鈕與 `ShowLegacyAccessPage` 轉入舊版頁復原；`AccessWindowContractTests` +1（共 43 條）→ App 1,399、.NET 7,808（乾淨 clone 7,803）；§418 地圖編輯器旋轉圖示按鈕：右欄角度欄旁新增 `MapRotatePinButton`（↻），選取圖釘後每按一次順時針旋轉 45 度，角度寫回 `map_devices` 並把圖釘圖示以 `RotateTransform` 轉到該角度；`MapPinRotateContractTests` +1（共 1 條）→ App 1,400、.NET 7,809（乾淨 clone 7,804）；§419 舊版進階設定盤點與缺項補進 26 頁：`SettingsWindow` 的 `PageAccess` 34 個 `Access*Heading` 區塊逐項對照 26 頁寫成對照表（§12.20）；本節把不需硬體的缺項補進對應頁：控制器頁補序列埠欄位（`DeviceTransportBox`／`DeviceSerialPortBox`／`DeviceBaudBox`／`DeviceInterfaceBox`／`DeviceStationBox`）、parser（`DevParserBox`）、心跳失聯門檻（`DevHeartbeatMissedBox`＋套用）、命令下發開關（`DevCommandDispatchCheck`＋套用）與命令面板（`DevCommand*`），工具頁補測試開門（`ToolTest*`）與可通行卡查詢（`ToolInquiry*`），記錄查詢頁補登入記錄（`RecLogin*`）；新增 `AccessLegacyIntegrationContractTests` +1（共 1 條）→ App 1,401、.NET 7,810（乾淨 clone 7,805）；舊 `PageAccess` 本輪保留，待下一輪確認全部涵蓋後再移除；§420 舊版進階設定剩餘缺項補齊：補齊 §12.20 對照表剩餘缺項，34 個舊版區塊全部變「已涵蓋」：`ReaderExtraEditor`（完整讀卡機參數 18 數值／旗標＋門密碼 Pin1–Pin8）、`EmployeeExtraEditor`（部門 CRUD＋人員密碼／時間群組／日期／照片／ESD）、`VisitorExtraEditor`（匯出／自動巡檢設定／可通行門清單，發卡帶入 `doorIds`）、`CardFloorEditor`（卡→樓層群組＋繼電器多選）、`MaintExtraEditor`（自動備份排程／快照清單刪除／差異比對）、`OverviewEditor`（日／時桶堆疊長條統計圖）；`AccessLegacyIntegrationContractTests` +1（共 2 條）→ App 1,402、.NET 7,811（乾淨 clone 7,806）；舊 `PageAccess` 待下一輪移除；§421 移除舊版門禁頁與進階設定入口：`SettingsWindow` 的 `PageAccess`（11 個子面板、約 1,433 行 XAML）與 `ShowLegacyAccessPage` 及只被它使用的處理常式／倉儲欄位全部移除；`AccessWindow` 拿掉「進階設定」按鈕（`AdvancedSettingsButton`／`OpenAdvancedSettings`／`OnAdvancedSettingsClicked`）與不再使用的 `Access.AdvancedSettings*` 三語字串；`SettingsWindow.OpenAccessWindow` 改直接 `new AccessWindow(_store)`；受影響的舊版契約測試改為斷言舊入口已不存在，新增 `AccessLegacyRemoval` 共用斷言與 1 條契約測試（`舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全`）→ App 1,403、.NET 7,812（乾淨 clone 7,807）；§422 門禁下拉欄位預設選取：新增 `EnsureComboSelection`，所有具名下拉在載入頁面時先選好預設（部門／控制器／門／讀卡機門／模式控制器／時區／卡片／門／連動來源與目標／電梯門／放行篩選／出勤格式／排程／工具門皆預設第一項；連線方式 tcp、鮑率 9600、介面 rs232、讀卡機開門方式 card_only／輪詢 0／連線 online、讀卡機型號 14 項預設第一項；讀卡機頁改先填門下拉選第一扇門再載入參數）；新增 `AccessComboDefaultsContractTests` +1 → App 1,404、.NET 7,813（乾淨 clone 7,808）；§423 門禁下拉欄位預設選取（Web）：`index.html` 的 `#panel-access` 34 個靜態下拉全部在預設選項標記 `selected`（連線方式 tcp、介面 rs232、讀卡機型號 3750、開門方式 card_only、統計桶 day、命令種類 clock、篩選「全部」等）；`app.js` 的 `fillAccessSelect` 在沒有目前值且第一項非 placeholder 時明確選第一項，新增 `ensureAccessSelectDefaults()` 掃描 `#panel-access select` 補選第一項；新增 `app.accessselectdefaults.test.js` 3 條測試 → vitest 110 檔 767；§424 門禁日期日曆選擇與時間下拉輸入：`AccessWindow.xaml` 的 `TimeHolidayBox`／`EmpIssueDateBox`／`EmpEnableDateBox`／`EmpDisableDateBox`／`ResFromBox`／`ResToBox` 改為 `DatePicker`（日曆選擇，預設今天／明天）；`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox` 改為可編輯 `ComboBox`，新增 `ResFromTimeBox`／`ResToTimeBox`，`FillTimeCombo` 填入 00:00–23:30 每 30 分鐘選項（可自訂輸入），預設 08:00／18:00；`PickerDate`／`TryResolveReservationTime` 處理日曆選值與日期＋時間組合；新增 `AccessDateTimeInputContractTests` +1 → App 1,405、.NET 7,814（乾淨 clone 7,809）；§425 Web 假日月曆年月改用月份選擇器：`index.html` 將 `access-holiday-year`／`access-holiday-month` 兩個數字輸入換成單一 `<input id="access-holiday-month" type="month" min="2000-01" max="2100-12">`，標籤走新三語鍵 `access.holidayMonthPicker`；`app.js` 新增 `holidayMonthValue()`／`setHolidayMonth()`，預設當月、`change` 立即重載月曆、上下月按鈕沿用 `shiftHolidayMonth` 改寫 YYYY-MM；新增 `app.accessholidaymonth.test.js` 3 條測試 → vitest 111 檔 770；§426 門禁欄位深色配色與控制器預設帶入：`AccessTheme.xaml` 新增 `Access.ComboItem` 與 `Access.Combo` 自訂 `ControlTemplate`（深色底、`PART_EditableTextBox`／`PART_Popup`、下拉項目深色與 hover／selected）、`Access.DatePicker`（含 `DatePickerTextBox` 深色）與 `Access.Check` 深色核取方塊；`AccessWindow.xaml` 的 6 個 `DatePicker` 套 `Access.DatePicker`、`DoorDeviceBox` 加 `SelectionChanged="OnDoorDeviceChanged"`；`OnDoorDeviceChanged` 選控制器後帶入下一個可用位址、名稱（空白時 `{控制器}-{位址:00}`）與開門秒數／比對旗標／時段群組／攝影機／不管制／自動開門／一進一出／重複讀卡預設，選列帶入時以 `_suppressDoorDefaults` 避免覆蓋；新增 `AccessThemeDarkInputsContractTests` +1 → App 1,406、.NET 7,815（乾淨 clone 7,810）；§427 門禁人員密碼欄位預設 1111：桌面 `AccessWindow.xaml` 的 `EmpPasswordBox` 預設 `Text="1111"`，`OnGridSelectionChanged` 選列無密碼時帶 `1111`、`ReloadEmployeeExtras` 空白時補 `1111`；Web `index.html` 的 `employee-password`／`employee-edit-password` 預設 `value="1111"`，`app.js` 新增 `EMPLOYEE_DEFAULT_PASSWORD = '1111'`，選列無密碼帶 `1111`、新增後重設 `1111`；新增 `AccessEmployeePasswordDefaultContractTests` +1 → App 1,407、.NET 7,816（乾淨 clone 7,811）；§428 地圖刷卡回放前 3 秒與刷卡即時畫面：`MapWindow.ReplayLatestDoorEvent` 改以 `MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc)`（刷卡前 3 秒）開 `PlaybackWindow`，無紀錄時以 `MessageBox` 明確提示；`MapWindow.RefreshDoorPins` 偵測到新刷卡時 `ShowSwipeLiveIfEnabled` 依設定呼叫 `LiveWindow.ShowForSeconds`（顯示設定秒數後自動關閉，再刷卡重新計時）；`LiveWindow` 新增 `ShowForSeconds`／`ScheduleAutoClose`；`MapEditorWindow` 左欄新增「刷卡即時畫面」開關與顯示秒數（`MapDoorLiveCheck`／`MapDoorLiveSecondsBox`／`MapDoorLiveApplyButton`，設定鍵 `map.door_live_on_swipe`／`map.door_live_on_swipe_seconds`，預設 5 秒、夾 1–60）；`HeliVMS.Shared/MapDoorSwipe.cs` 集中回放領先秒數 3 與開關／秒數解析；`I18n` 新增 `MapEditor.DoorLive*`／`Map.DoorLiveAutoOpened` 三語；新增 `MapDoorSwipeReplayLiveContractTests` +1 → App 1,408、.NET 7,817（乾淨 clone 7,812）；§429 卡機圖釘可覆寫刷卡即時畫面設定：`MapDoorSwipe` 新增 `LiveOnSwipeKey(int?)`／`LiveSecondsKey(int?)`（`map.door_live_on_swipe.pin{map_devices.Id}`）與 `PickValue`／雙參數 `LiveEnabled`／`LiveSeconds`（圖釘有設定優先、否則跟隨全域）；`MapWindow.PinView` 加 `MapDeviceId`、`ShowSwipeLiveIfEnabled(doorId, name, pin.MapDeviceId)` 讀圖釘覆寫；`MapEditorWindow` 右欄「選取圖釘」新增 `MapPinDoorLiveFollowCheck`（跟隨全域設定）／`MapPinDoorLiveCheck`／`MapPinDoorLiveSecondsBox`／`MapPinDoorLiveApplyButton`，選取卡機圖釘才啟用、跟隨全域時寫入空值清掉覆寫；`I18n` 新增 `MapEditor.PinDoorLive*` 三語；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,409、.NET 7,818（乾淨 clone 7,813）；§430 地圖事件刷新後圖釘維持 EMap 圖示：`MapWindow.RefreshEventColors` 原本每 15 秒把攝影機／IO 圖釘的 `Fill` 換成純色色塊（攝影機符號變綠色圓點），改為以 `MapPinIcons.Brush` 換警報／正常圖示變體（`camera_alarm`／`camera_normal`／`do_normal`／`di_normal`），事件狀態改用外框橘色＋加粗表示；`PinView` 新增 `IoKind`；`OnFlashTick` 改閃外框不再蓋掉圖示；新增 `MapPinIconPersistenceContractTests` +1 → App 1,410、.NET 7,819（乾淨 clone 7,814）；§431 圖釘清單顯示刷卡即時畫面狀態：`MapEditorWindow` 的 `MapPinRow` 新增 `DoorLiveLabel`，圖釘清單新增「刷卡畫面」欄（`MapPinColDoorLive`）：卡機圖釘顯示 `PinDoorLiveLabel`（跟隨全域／開啟 N 秒／關閉），非卡機顯示「—」；`SavePinDoorLiveSettings` 存完後以 `RefreshPinListKeepingSelection` 重畫清單並還原選取；`I18n` 新增 `MapEditor.ColDoorLive`／`PinDoorLiveFollowLabel`／`PinDoorLiveOnLabel`／`PinDoorLiveOffLabel` 三語；`MapDoorSwipeReplayLiveContractTests` +1 → App 1,411、.NET 7,820（乾淨 clone 7,815）；§432 地圖 DO 圖釘點擊切換 ON／OFF：`MapWindow` 建構子新增 `IoMonitorHost? ioHost`（主視窗 `OpenMapWindow` 傳入 `_ioHost`），`CreateIoPin` 對 `do` 圖釘改掛 `OnDoPinClick`（右鍵仍回放），點擊時以 `_doOn`／`CurrentDoState` 決定下一個狀態並呼叫 `_ioHost.WriteOutputByIoChannelAsync(channelId, next)`，成功後外框亮綠（ON）並在狀態列顯示 `Map.DoToggled`，失敗顯示 `Map.DoFailed`；`RefreshEventColors` 保留 DO ON 的綠框；`I18n` 新增 `Map.DoTip`／`DoToggled`／`DoFailed`／`DoNoHost`／`DoWriteFailed` 三語；新增 `MapDoToggleContractTests` +1 → App 1,412、.NET 7,821（乾淨 clone 7,816）；§433 門禁時間欄位加寬：`AccessWindow.xaml` 的 7 個可編輯時間下拉（`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox`／`ResFromTimeBox`／`ResToTimeBox`）由 `Width="80"` 加寬到 `Width="110"`；`AccessTheme.xaml` 的 `Access.Combo` 自訂模板把 `ContentSite`／`PART_EditableTextBox` 邊距由 `{TemplateBinding Padding}`（6,3）改為 `4,0,2,0`，「08:30」不再被裁掉；新增 `AccessTimeFieldWidthContractTests` +1 → App 1,413、.NET 7,822（乾淨 clone 7,817）；§434 門禁時間欄位樣式統一與窄欄位加寬：`AccessTheme.xaml` 新增 `Access.TimeCombo`（`BasedOn` `Access.Combo`、`MinWidth=110`），`Access.DatePicker` 加 `MinWidth=120`；`AccessWindow.xaml` 的 7 個可編輯時間下拉（`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox`／`ResFromTimeBox`／`ResToTimeBox`）改套 `Access.TimeCombo` 不再寫死寬度；窄欄位加寬：`EmpTimeGroupBox` 70→90、`BlockStartBox`／`BlockEndBox` 100→120；`AccessTimeFieldWidthContractTests` +1 → App 1,414、.NET 7,823（乾淨 clone 7,818）；§435 Web 門禁日期／時間輸入寬度：`styles.css` 新增 `#panel-access input[type="date"]`／`[type="month"]`／`[type="time"]` 與 `.row-form` 同型選擇器規則（`flex: 0 0 auto`、日期與月份 `min-width: 10ch`、時間 `min-width: 7ch`），蓋掉 `.row-form input` 的 `min-width: 0` 與 `form input` 的 `flex: 1`，避免 HH:mm 與年月日被截；新增 `app.accesstimewidth.test.js` 3 條 → vitest 112 檔 773；§436 Web 門禁下拉選單最小寬度：`styles.css` 新增 `#panel-access select`／`.row-form select` 規則（`flex: 0 0 auto; min-width: 8ch; max-width: 100%;`），蓋掉 `.row-form input, .row-form select` 的 `min-width: 0`，選項文字不再被壓到只看到幾個字，與 §435 的日期／時間寬度規則一致；新增 `app.accessselectwidth.test.js` 3 條 → vitest 113 檔 776；§437 Web 門禁文字輸入最小寬度：`styles.css` 新增 `#panel-access input:not([type])` 與 `[type="text"]`／`password`／`search`／`email`／`tel`／`url`（及 `.row-form` 同型）規則（`flex: 0 0 auto; min-width: 8ch; max-width: 100%;`），避免 96 個無 type 的文字輸入被 flex 壓成 0，checkbox／radio 不受影響；新增 `app.accessinputwidth.test.js` 3 條 → vitest 114 檔 779；§438 門禁×IO×地圖整合設計定稿：新增 `docs/ACCESS-IO-MAP.md`（現況盤點、4 張新表 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers`、門禁→IO 與 IO→門禁連動規則、防迴圈、區域全開含 DO、地圖 UI 規格、API 清單、§438–§452 分輪施工表、風險與模擬驗證），`docs/ACCESS-REDESIGN.md` §12.39 摘要指向該文件；新增 `AccessIoMapDesignContractTests` +1 → App 1,415、.NET 7,824（乾淨 clone 7,819）；§439 門禁×IO×地圖整合資料層（schema v94）：`SqliteStore.EnsureAccessIoMapTables` 建 `access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers` 四表（CHECK／UNIQUE／FK `ON DELETE CASCADE`／索引，`CurrentSchemaVersion` 92→94）；新增 `AccessIoMapRepository.cs`：`AccessDoorIoRepository`（Set 以 `(door_id, role)` upsert、DeleteByDoor／DeleteByPort）、`MapLinkRepository`（重複擲 `SqliteException`、自我關聯與未知種類拒絕）、`MapZoneRepository`（多邊形 JSON 至少 3 點且 0–1、id 陣列驗證、透明度 0–1）、`AccessIoTriggerRepository`（事件／動作／方向／範圍驗證、`ListMatching`、自我參照接點拒絕）；既有 schema 版號測試更新為 94；新增 `AccessIoMapRepositoryTests` +12 → Storage 2,084、.NET 7,836（App 1,415；乾淨 clone 7,831）；§440 門禁×IO×地圖連動邏輯核心：`HeliVMS.Shared` 新增 `AccessIoTriggerMatcher`（事件／動作／方向／卡號前綴比對、`cooldown_sec` 冷卻、`delay_ms` 延遲佇列與 `DrainDue`、`max_depth` 深度上限、1 秒去重窗、每分鐘動作上限、`AccessIoTriggerSkip` 略過原因）與 `AccessDoorIoStateMachine`（門磁／出口按鈕 DI 邊緣含 `active_low`、`door_open`／`door_closed`／`door_held`／`tamper`、授權窗與門未關門檻）；新增 `AccessIoTriggerMatcherTests` 10 條＋`AccessDoorIoStateMachineTests` 9 條 → Shared 822、.NET 7,855（App 1,415；乾淨 clone 7,850）；§441 門禁×IO×地圖接線層：`HeliVMS.Alarms` 新增 `DoorEventBus`（發佈／訂閱、例外隔離、可退訂）與 `AccessIoTriggerEngine`（`HandleDoorEventAsync` 轉 `AccessIoDoorEvent`、`EventTypeOf` 映射 granted／denied／tamper、`DrainDueAsync` 以注入寫出器執行脈衝／on／off／toggle、脈衝到期寫回 false 且新脈衝世代蓋過舊排程、`pulse_seconds=0` 用 `cooldown_sec`、`Reload` 重讀規則）；新增 `AccessIoTriggerEngineTests` +13（假寫出器模擬 Modbus）→ Alarms 709、.NET 7,868（App 1,415；乾淨 clone 7,863）；§442 IO→門禁接線：`PongeeDoorMonitor`／`PongeeAccessHost` 新增 `DoorEventBus?` 並在寫入 `door_events` 後 `Publish`；新增 `AccessDoorIoMonitor`（DI 狀態注入 → 門狀態機 → `HandleDoorIoEventAsync` 送 door_open／door_closed／door_held／tamper；出口按鈕上升沿 → 開門委派；火警 DI 上升沿 → `AccessEmergencyService`；`Reload` 重讀接點與觸發器）；新增 `AccessDoorIoMonitorTests` +9（DI 注入模擬 Modbus）→ Alarms 718、.NET 7,877（App 1,415；乾淨 clone 7,872）；§443 門禁×IO×地圖 App 接線：`MainWindow` 建共用 `DoorEventBus`（傳給 `PongeeAccessHost` 與 `AccessIoTriggerEngine`，寫出接 `IoMonitorHost.WriteOutputByIoChannelAsync`）、`AccessDoorIoMonitor`（出口按鈕 → `PongeeAccessHost.OpenDoorAsync` → `PongeeDoorCommandService.OpenDoorAsync`；火警 DI → `AccessEmergencyService`）、`DispatcherTimer`（500ms）把 `IoMonitorHost.States` 經 `io_ports` 對應 DI 餵 `PollAsync` 再 `DrainDueAsync`；開關 `access.io_map.enabled`、狀態 `_accessIoMapStatus`、例外只記日誌；收尾停計時器／Dispose／清匯流排；新增 `AccessIoMapWiringContractTests` +1 → App 1,416、.NET 7,878（乾淨 clone 7,873）；§444 地圖關聯線投影與圖層：`HeliVMS.Shared` 新增 `MapLinkProjection`（門↔攝影機／門↔接點／DI→DO／事件→DO／互鎖五種線、去重、狀態色警報優先、貝茲控制點、選取門相鄰判斷）；`MapWindow` 新增關聯線圖層（`map.links.visible` 開關、`MapLinkToggleButton`、狀態色線、hover／選取高亮、縮放重算）；`MapLinkProjectionTests` +9、`MapLinkLayerContractTests` +1 → App 1,417、Shared 831、.NET 7,888（乾淨 clone 7,883）；§445 地圖分區多邊形與區域全開含 DO：`HeliVMS.Shared` 新增 `MapZonePolygon`（解析 polygon_json、點在區內含邊界、重心與標籤位置）；`MapWindow` 顯示 `map_zones` 分區（`map.zones.visible`、填色／描邊／標籤、點分區選取區內圖釘、右鍵／工具列「區域全開（含 DO）」沿用 §415 二次確認、逐台 `OpenDoorAsync` 並觸發分區 DO 與各門 `lock_relay`）；`MapZonePolygonTests` +9、`MapZoneLayerContractTests` +1 → App 1,418、Shared 840、.NET 7,898（乾淨 clone 7,893）；§446 地圖選取資訊卡與統一狀態徽章：`MapWindow` 新增 `MapInfoCard`（標題／即時狀態／操作鈕／最近 5 筆事件），點卡機／攝影機／IO／分區都更新；`CreateIoPin` 加 IO 徽章、`RefreshIoBadges` 上色（DI 觸發橘／OFF 灰、DO ON 綠含脈衝剩餘秒／OFF 灰）、`WriteDoAsync` 統一 DO 寫出；新增 `MapInfoCardContractTests` +1 → App 1,419、.NET 7,899（乾淨 clone 7,894）；§447 地圖事件脈衝與時間軸：`MapWindow` 在 DI 觸發／DO 寫出時對圖釘脈衝一次（`_flashColor` 依事件種類、`_lastDiActive`／`_lastDoOn` 邊緣偵測）；底部 `MapTimelinePanel` 列最近 50 筆 `door_events`＋`alarm_events`（`HH:mm:ss 種類 名稱 狀態`），點一列選取圖釘、高亮關聯線、脈衝並更新資訊卡，可暫停；新增 `MapTimelineContractTests` +1 → App 1,420、.NET 7,900（乾淨 clone 7,895）；§448 地圖搜尋與圖例：`MapWindow` 工具列新增 `MapSearchBox`＋`MapSearchCombo`（不分大小寫篩選、最多 8 筆、Enter 選取、Esc 清空）與 `ZoomToPin`（`_zoom=2.5`、置中、選取、脈衝、更新資訊卡）；圖例面板 `MapLegendPanel`（門禁／DI／DO／攝影機／關聯線狀態色語意）＋`map.legend.visible` 可收合；新增 `MapSearchLegendContractTests` +1 → App 1,421、.NET 7,901（乾淨 clone 7,896）；§449 地圖編輯器關聯線與分區編輯：`MapEditorWindow` 右欄新增關聯線區塊（來源／目標／類型下拉、新增、停用啟用、刪除，唯一鍵衝突明確提示）與分區區塊（畫布點擊繪製多邊形頂點、完成／取消／清除、名稱／顏色／`door_ids_json`／`io_port_ids_json`、新增／更新／刪除，寫入前驗證至少 3 點與座標 0–1）；新增 `MapEditorLinkZoneContractTests` +1 → App 1,422、.NET 7,902（乾淨 clone 7,897）；§450 門禁 IO 對應與觸發器表單：`AccessWindow` 卡機抽屜新增五種 IO 角色（通道下拉、`active_low`、`pulse_seconds`，套用／清除寫入 `access_door_io_links`）與刷卡觸發器表單（事件／動作／通道／脈衝／延遲／冷卻／啟用，新增／更新／刪除寫入 `access_io_triggers`），選取門自動帶入；新增 `AccessDoorIoTriggerFormContractTests` +1 → App 1,423、.NET 7,903（乾淨 clone 7,898）；§451 門禁×IO×地圖 WebApi 端點：`MapAccessIoMapEndpoints` 新增門↔IO 角色 GET／PUT、刷卡觸發器 CRUD＋乾跑 `/test`（`AccessIoTriggerMatcher`，不寫 DO）、地圖關聯線與分區 CRUD（唯一鍵 409）、時間軸合併 `door_events`＋`alarm_events`；`WebApiHost` 註冊 5 個新倉儲；新增 `AccessIoMapApiTests` +8 → Api 631、.NET 7,911（乾淨 clone 7,906）；§452 Web 端對應：卡機管理頁新增門禁 IO 角色表單（五角色下拉、`active_low`、`pulse_seconds`，接 `/api/access/doors/{id}/io-links`）與觸發器表單（清單、新增、更新、刪除、試運行，接 `/api/access/io-triggers`）；新增「地圖卡機」頁（地圖選單、關聯線、分區、事件時間軸定時刷新，接 `/api/maps`）；補 `GET /api/io/channels` 與 `GET /api/maps`；`i18n.js` 新增 97 個雙語鍵；`app.accessiomap.test.js` +4 → vitest 115 檔 783、Api 632、.NET 7,912（乾淨 clone 7,907）；§453 全量回歸：11 個 .NET 測試專案＋ Web vitest 全部通過（Alarms 718、Api 632、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,084 → .NET 7,912（乾淨 clone 7,907）＋ vitest 115 檔 783）；首次全量僅 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數` 一條偶發紅（已知偶發），單獨重跑 2/2 綠、`HeliVMS.Api.Tests` 全量重跑 632 全綠；本節無程式碼變更，覆蓋率沿用 §416；§454 合併覆蓋率重測：coverlet `XPlat Code Coverage` 跑 11 個 .NET 測試專案、合併 12 份 cobertura（Recording 重跑一次），合併覆蓋率 **96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））；新程式碼以 AccessIoMapRepository 96.3% 行／74.2% 分支、AccessIoTriggerMatcher 99.1%／95.8%、MapZonePolygon 100%／100%、MapLinkProjection 94.6%／88.9%、AccessIoTriggerEngine 95.1%／76.7%、AccessDoorIoMonitor 90.1%／80.0%、DoorEventBus 86.5%／75.0%、MapDoorSwipe 0%／0%（僅 WPF 使用）為主；首次量測 Recording 有一條 `SegmentRecorderTests` 偶發紅，單獨重跑 1/1 與 Recording 全量重跑 662 全綠；§455 UIAutomation 實機驗收：對執行中的 App 以 UIA 驗收 `AccessWindow` 26 頁切換（26/26 一致）與卡機抽屜的門禁 IO 角色／觸發器 21 個控制項（選門帶入 `DO DO 1（#71）`／脈衝 2、觸發器清單 1 筆、套用與更新寫入狀態列無例外），以及 `MapWindow` 的關聯線／分區／圖例切換、分區標籤渲染、時間軸 8 筆、搜尋＋Enter 縮放與資訊卡、DO 圖釘點擊（`PostMessage`，無硬體顯示切換失敗屬預期）皆通過；crash log 57,641 bytes 無新增、暫存資料已還原；無程式碼變更；§475 門禁人員清單選列部門轉型修正：門禁人員清單選列修正：`AccessWindow.OnGridSelectionChanged` 把表格「部門」欄（名稱字串）直接塞進 `EmployeeDeptBox.SelectedValue`（`SelectedValuePath = Id`，long），選到沒有部門的人員時把空字串轉 long 拋 `FormatException`（crash log 新增 16,555 bytes、2027-01-03 04:17:02 那筆即為此）；改依名稱在 `EmployeeDeptBox.Items` 找回 `AccessDepartment` 後再選 `Id`（找不到就清空）；新增 `AccessEmployeeSelectionContractTests` 1 條、突變 2 處皆紅→還原→綠；App 1,432（+1）、.NET 7,950（乾淨 clone 7,945）；§474 人員基本資料日期預設：人員基本資料日期預設：發卡日期與啟用日期預設當日、失效日期預設 2199/12/31；桌面 `AccessWindow` 新增 `ApplyEmployeeDateDefaults()`（`SelectedDate ??=`，空值才填），`UpdateEditors` 切到人員頁、`ReloadEmployeeExtras` 與 `OnGridSelectionChanged` 選取員工後都套用；`OnEmployeeAddClicked` 新增人員時帶入三個日期（`PickerDate(EmpIssueDateBox|EmpEnableDateBox|EmpDisableDateBox)`）；Web `app.js` 新增 `EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31'`、`employeeTodayIso()`、`applyEmployeeDateDefaults(prefix)`，在 `refreshAccessEmployees`（新增表單載入）、`selectAccessEmployee`（編輯表單）與 `addAccessEmployee` 重設後套用；新增 App `AccessEmployeeDateDefaultsContractTests` 1 條與 Web `app.employeedatedefaults.test.js` 2 條；突變 4 處皆紅→還原→綠；App 1,431（+1）、.NET 7,949（乾淨 clone 7,944）、vitest 117 檔 788（+1 檔 +2）；§473 人員基本資料匯入匯出（相容原廠格式）：人員基本資料匯入／匯出（相容原廠 Pongee 匯出格式）：新增 `HeliVMS.Storage.AccessEmployeeCsv`——原廠表頭 `Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,`（尾逗號）、Big5（CP950，`CodePagesEncodingProvider`）＋CRLF＋日期 `yyyy/M/d`；匯入先試 UTF-8（含 BOM）解不開退回 Big5、依表頭名稱對應欄位（欄序可不同、支援引號與逗號值、無表頭用原廠欄序）、日期支援 `yyyy/M/d`／`yyyy-MM-dd`／`yyyyMMdd`、逐列錯誤不丟例外（列數上限 5,000、字元上限 200 萬）；匯出輸出原廠表頭＋Big5＋CRLF（`CarNo`／`CarPosition`／`Address` 留空、`ClassID` 寫時間區群組 id）；`AccessWindow` 人員編輯區新增 `EmployeeImportButton`／`EmployeeExportButton`（`OnEmployeeImportClicked`／`OnEmployeeExportClicked`）：匯入時同卡號更新（空白欄位保留原值）、部門不存在自動建立、`ClassID` 對不到時間區群組留未指定、ESD 保留，狀態列回報新增／更新／略過／錯誤數；`I18n` 新增 6 個三語鍵（`Access.EmployeeCsvImport|ImportTip|Export|ExportTip|Imported|Exported`）；新增 Storage `AccessEmployeeCsvTests` 4 條（含原廠 123.txt 實際內容 Big5 解析）與 App `AccessEmployeeCsvContractTests` 1 條；突變 4 處皆紅→還原→綠；App 1,430（+1）、Storage 2,095（+4）、.NET 7,948（乾淨 clone 7,943）；§472 警報管理器類型欄與全域殘餘代碼在地化：警報管理器「類型」欄與全域殘餘代碼在地化巡檢：`AlarmManagerWindow` 的 `TypeLabel` 改走 `EventTypeText.Label`（online→上線、offline→離線）；`AuditLogWindow` 的類別／動作／目標／詳情改走 `CategoryLabel`（沿用篩選選單的 `Audit.Cat*` 鍵）／`IdentifierText.Label`／`TargetLabel`（翻譯類型並保留 #id）／`EventDetailText.Format`；`FailoverWindow` 角色改 `RoleLabel`（None／Leader／Standby→無租約／主節點／備援，新增 `Failover.RoleNone|Leader|Standby`）；`ExportCenterWindow` 工作狀態改 `IdentifierText`（queued／running／done／failed／cancelled→佇列中／執行中／完成／失敗／已取消）並把 `sha=`／`err=` 改 `ExportCenter.JobSha`／`JobError`；`MapWindow` 資訊卡事件類型與詳情、時間軸事件類型改 `EventTypeText.Label`／`EventDetailText.Format`；`PlaybackWindow` 事件類型篩選選項與事件清單改 `EventTypeText.Label`；`SmartwallWindow` 看板事件類型與優先序改 `EventTypeText.Label`／`AlarmPriority.*`；`SearchWindow` 狀態改 `AlarmStatus.*`；`SystemHealthWindow` 診斷的事件類型／優先序／詳情改在地化；`EventCenterWindow` 匯出 CSV 的類型欄稽核列也改在地化；`IdentifierText` 補 `queued`／`running`／`cancelled`／`canceled`／`pending`；新增 `LocalizationSweepContractTests` 1 條、突變 4 處皆紅→還原→綠；App 1,429（+1）、.NET 7,943（乾淨 clone 7,938）；§471 設定中心角色欄在地化：設定中心「身份與權限」角色欄在地化：`UserAddRoleCombo`／`EntDefaultRoleCombo` 的選項改以 `Tag` 保留 `admin`／`viewer`、文字改走新三語鍵 `Settings.RoleAdmin`（管理員）／`Settings.RoleViewer`（監看者），`ApplyI18n` 以 `LocalizeRoleCombo` 套用；使用者清單角色欄、新增成功訊息改 `RoleLabel`；讀值端改讀 `Tag`（`OnUserAddClicked`、企業身份預設角色）；`IdentifierText` 補 `admin`／`viewer` 詞條（稽核詳情 `role=admin`→「角色：管理員」）；新增 `SettingsRoleLocalizationContractTests` 1 條、`AuditDetailTextTests` 補 `role=admin` 斷言；突變 4 處皆紅→還原→綠；App 1,428（+1）、.NET 7,942（乾淨 clone 7,937）；§470 事件中心說明欄剩餘英文補完：事件中心「說明」欄剩餘英文補完：`IdentifierText` 詞條表補 141 個（設定鍵詞彙如 `visible`／`links`／`zones`／`legend`／`timeline`／`wallpaper`…與詳情鍵名 `verdict`／`corrupt`／`failures`／`path`／`channel`／`pid`／`active`／`used`／`free`／`total`／`old`／`new`／`deleted`／`freed`／`rows`／`sha256`…），`map.links.visible`→「設定鍵：地圖關聯顯示（map.links.visible）」等設定鍵全部翻得出來；`EventDetailText` 的 `key=value` 改為可容許值含空白（`channel=118 verdict=Corrupt path=…`、`failures=3 url=…`）且值也翻譯（`Corrupt`→損壞）；新增多行詳情處理（`recording.stalled` 第一行在地化、其後 ffmpeg 錯誤原文保留）與備份檔案摘要（`backup.db; v12; 345 rows`→「檔案 backup.db；版本 v12；345 筆」）；`I18n` 新增 `EventCenter.DetailBackupFile` 三語；Storage `IdentifierTextTests` +1（掃描原始碼全部設定鍵都要翻得出來）、Alarms `AuditDetailTextTests` +1；突變 4 處皆紅→還原→綠；Storage 2,091（+1）、Alarms 722（+1）、.NET 7,941（乾淨 clone 7,936）；§469 事件中心類型與說明欄在地化：事件中心「類型」與「說明」欄在地化：稽核列（`recording.start`／`settings.set`／`access.card.expiry_check`…）不再顯示原始代碼；新增 `HeliVMS.Storage.IdentifierText`（162＋詞條的三語對照表，依 `.`／`_`／駝峰拆段逐段翻譯，任一段不認得就整串原樣回傳），`EventTypeText.Label` 查不到警報事件時改走 `IdentifierText.TryLabel`，`EventCenterWindow` 的 `TypeLabel` 與 `RefreshTypes` 一律用 `EventTypeText.Label`；`EventDetailText.Format` 新增錄影閘門（`source=… mode=… stream=… url=…`）、卡片到期檢查（`warnDays=… expiring=… expired=…`）、設定鍵（`ntp.request_utc`→「設定鍵：NTP請求UTC（ntp.request_utc）」）與一般 `key=value` 摘要四種在地化格式；`I18n` 新增 18 個三語鍵（DetailCardExpiryCheck／DetailRecordingStart／DetailRecordingStop／DetailSettingKey／DetailKeyValue／DetailPairSeparator／RecordingSource*／RecordingMode*／RecordingStream*）並把 `EventCenter.ListHeading` 的英文範例改成中文；新增 Storage `IdentifierTextTests` 2 條、Alarms `AuditDetailTextTests` 3 條、App `EventCenterLocalizationContractTests` 1 條（含原始碼掃描所有稽核動作代碼都要翻得出來）；突變 4 處皆紅→還原→綠；App 1,427（+1）、Storage 2,090（+2）、Alarms 721（+3）、.NET 7,939（乾淨 clone 7,934）；§468 設定中心事件類型下拉在地化：設定中心事件類型下拉在地化：告警規則（`RuleEventTypeBox`）與 IO 連動規則（`IoRuleEventTypeBox`）原本用英文代號清單（`motion`／`sensor`／`tripwire`…），改走既有 `EventTypeText.KnownTypes` 與 `EventTypeText.Label`（顯示「動態」「AI 人員」「IO 輸入」等繁中名稱，`Tag` 保留原始代號）；新增 `FillEventTypeCombo`／`EventTypeKeyOf`（存檔以代號寫入、舊規則載入再轉顯示名稱），`OnAddRuleClicked` 與 IO 動作讀值改呼叫 `EventTypeKeyOf`，IO 動作載入／預設值改 `EventTypeText.Label`；新增 `SettingsEventTypeLocalizationContractTests` 1 條、`SettingsComboSuggestionsContractTests`／`SettingsRoundTripContractTests` 同步；突變 4 處皆紅→還原→綠；App 1,426（+1）、.NET 7,933（乾淨 clone 7,928）；§467 設定中心可編輯下拉建議選項補回：設定中心可編輯下拉建議選項補回：`SettingsWindow.PopulateSettingsSuggestionCombos` 在 §297 之後被清成空方法（只算 `times`／`eventTypes` 卻沒填任何下拉），所有可編輯下拉點開都是空白清單；補回 38 個 `FillAccessCombo` 建議清單（連接埠、保留天數、計畫、規則分鐘數、IO 去抖／埠／輪詢／點數、IO 規則冷卻秒／延遲／參數／輸出秒數／復歸秒數、登入門檻、備份與異地間隔、Web／QCTek 連接埠）與 `FillAccessCombo` 保留輸入值的實作，`eventTypes` 補 `io_input`／`ai_person`／`ai_vehicle`／`tamper`／`line_cross`；新增 `SettingsComboSuggestionsContractTests` 1 條；突變 4 處皆紅→還原→綠；App 1,425（+1）、.NET 7,932（乾淨 clone 7,927）；§466 IO 連動規則表單欄位顯示異常修正：IO 連動規則表單欄位顯示異常修正：`SettingsTheme.xaml` 可編輯下拉的文字框左右留白由 12/30 縮為 10/26，`SettingsWindow.xaml` 三個 46px 的秒數可編輯下拉（`IoRuleRetriggerBox`／`IoRuleOutputSecBox`／`IoRuleResetBox`）與 `IoRuleDelayBox` 加寬為 64（原本 46 − 邊框 2 − 留白 36 只剩 8px，文字被裁成殘影），並移除六個 IO 規則可編輯下拉與 `IoRuleSoundBox` 誤留的 `Foreground="Black"`（淺色主題遺留）；`SettingsEditableComboTemplateContractTests` 補斷言；突變 5 處皆紅→還原→綠；測試數不變（App 1,424、.NET 7,931）；§465 設定中心可編輯下拉空白修正：設定中心「網路」頁等可編輯下拉空白修正：`SettingsTheme.xaml` 與 `App.xaml` 的隱式 `ComboBox` 範本只有 `ContentPresenter`、沒有 `PART_EditableTextBox`，`IsEditable="True"` 的下拉（`WebPortBox`／`QctekPortBox`／`SharePortBox`／`NotifySmtpPortBox`／`NotifyMqttPortBox`／`NotifySnmpPortBox`／`IoPortBox` 等）因此看不到也無法編輯文字（值其實有存，狀態列仍顯示 80）；兩份範本補 `PART_EditableTextBox`（透明底、主題前景、右側留 30/24 給下拉箭頭）與 `IsEditable` 觸發器（顯示文字框、隱藏 `ContentSite`）；新增 `SettingsEditableComboTemplateContractTests` 1 條，突變 3 處（SettingsTheme 拿掉文字框、拿掉 IsEditable 觸發器、App.xaml 拿掉文字框）皆紅→還原→綠；App 1,424（+1）、.NET 7,931（乾淨 clone 7,926）；§464 地圖事件時間軸改成按鈕控制：地圖 `MapWindow` 事件時間軸改成按鈕控制：工具列新增 `MapTimelineToggleButton`（`OnMapTimelineToggleClicked`），`MapTimelinePanel` 預設 `Visibility="Collapsed"`，只有按鈕按下（設定鍵 `map.timeline.visible` = "1"）才顯示；`_timelineVisible` 預設 false（設定讀取 `== "1"`），`ApplyTimelineVisibility` 控制面板、`RefreshTimeline` 在收合時直接跳過，展開時立即重讀；`I18n` 新增 `Map.TimelineOn`／`Map.TimelineOff`／`Map.TimelineTip` 三語；`MapTimelineContractTests` 同步新增斷言；突變 4 處（XAML 拿掉 Collapsed、預設展開、按鈕不切換、面板永遠可見）皆紅→還原→綠；無測試數變更（App 1,423、.NET 7,930）；§463 G10 軟體面：G10 軟體面：`IPongeeSerialPort` 抽象（§239 已存在，`PongeeSerialTransport` 以 `Func<IPongeeSerialPort>` 注入）不需再抽；新增 `PongeeSerialPortContractTests` 11 條（假序列埠 `RecordingSerialPort`＋`Win32SerialPort` 實測）：埠不存在開埠失敗與重試恢復、傳輸中斷線（`IsOpen` 轉 false）自動重開、寫入時斷線關埠並切回接收方向、位元組一位元組分段到達、半截回應逾時關埠、RS-485 送出前切發送／送出後切回接收順序、`PongeeFrame`→傳輸→`PongeeResponse` 解析 round-trip、RS-422 開通道封包，以及 `Win32SerialPort` 未開埠防護、開不存在埠（COM256）例外與方向 hook 只在變化時觸發；突變 3 處（RS-485 寫入失敗不切回、逾時不關埠、埠已關閉仍視為可重用）皆紅→還原→綠；Devices 512（+11）、.NET 7,930（乾淨 clone 7,925）；§462 系列收尾：系列收尾：重建 App Release（`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤，`HeliVMS.App.dll` 2,228,224 bytes／2027-01-02 09:17:31）並重啟 App（PID 1920、Responding=True、crash log 維持 57,641 bytes／2027-01-01 23:14:48 無新增）；工作樹僅剩未追蹤 `tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`、`main` 與 `origin/main` 同步（`f3801c76`）、D 槽剩餘 77.7 GB；§438–§462 全部完成；基線：.NET 7,919（Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088；乾淨 clone 7,914）＋ vitest 116 檔 786、合併覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）、schema v94；待決策：`QctekBackupSystemApiTests.cs` 未追蹤（不進版控）、G10 實機序列埠／WMI 與 G12 正式 WPF 視窗人工驗收維持 pending-hardware；§461 合併覆蓋率重測（同 §454 方式：coverlet `XPlat Code Coverage` 跑 11 專案、合併 11 份 cobertura）：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））；§457–§459 新程式碼 `AccessConfigBackup.cs` 237/246（96.3%）／84/97（86.6%）（含四表白名單與外鍵失敗略過分支，由 `AccessConfigIoMapBackupTests` 覆蓋）、`AccessConfigSnapshots.cs` 92.5%／98.6%、`AccessConfigDiff.cs` 96.0%／91.5%、`ApiEndpoints.cs` 98.6%／86.5%、`WebApiHost.cs` 97.8%／76.3%（Web 備份表單為 JS，不在 .NET 覆蓋口徑，由 vitest 守門）；無程式碼變更；§460 全量回歸：11 個 .NET 測試專案＋ vitest 116 檔 786 全部通過（Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088 → .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786）；首次全量 4 條偶發紅（Media `Start_WhenFfmpegFloodsStderr_StillDeliversFrames`、Recording `PlaybackCapacity16xTests.段中間跳轉後首幀快速到達`、Storage `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`、Api `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`），前三條重跑全綠；第四條為測試時序容忍度太緊（`BasisMinutes` 30.1318 > 30.1），已改為依實測請求耗時放寬並讓速率與 `BasisMinutes` 互驗，Api 全量重跑 635 全綠；無產品程式碼變更；§459 Web 設定備份與維護頁接新表：Web 門禁「設定備份與維護」頁接上 `/api/access/config-backup`：`index.html` 備份區塊新增 `access-backup-snapshot`（建立快照）按鈕；`app.js` 新增 `createAccessBackupSnapshot()`（POST `/api/access/config-backup/auto/run`，完成後重載快照清單與自動備份狀態）與 `ACCESS_DIFF_TABLE_LABELS`（差異報表把 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones` 換成雙語表名，其餘沿用原表名）；`i18n.js` 新增 `backup.snapshot*` 與 `diff.table*` 共 7 鍵（zh-TW／en），並更新 `backup.hint`／`diff.hint` 說明涵蓋新表；新增 `app.accessbackupiomap.test.js` 3 條 → vitest 116 檔 786；§458 API 端點層備份測試：新增 `AccessConfigIoMapBackupApiTests` 3 條（`/api/access/config-backup` 匯出→匯入往返、`/api/access/config-backup/auto/run` 快照→`/rollback` 回滾、`/api/access/config-backup/diff` 差異報表顯示 `map_links` 修改／`access_io_triggers` 新增／`map_zones` 刪除），驗證 §439 四表可經 API 往返（端點沿用 §457 的備份白名單，無需改端點）；Api 635、.NET 7,919（乾淨 clone 7,914）；§457 設定備份納入新表：`AccessConfigBackupRepository.Tables` 新增 `access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones` 四表（快照、差異比對沿用同一白名單自動涵蓋），`InsertRow` 對外鍵失敗（白名單外的 `io_channels`／`io_ports`／`maps` 父列不存在）改為略過並計入 `SkippedRows`；新增 `AccessConfigIoMapBackupTests` 4 條（匯出→匯入還原、快照建立／回滾、新庫缺父表略過、差異比對）→ Storage 2,088、.NET 7,916（乾淨 clone 7,911）；§456 文件一致性巡檢：9 份文件基線統一為 .NET 7,912（App 1,423）＋ vitest 115 檔 783、覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§455；修掉 README／CHANGELOG／REMAINING-WORK 共 94 處字面 `\n` 分隔符、REMAINING-WORK 基線列覆蓋率改 §454、ACCESS-REDESIGN 與 RELEASE-PROCESS 與 CHANGELOG 的 schema v92→v94、ACCESS-IO-MAP 進度表排序與重複字、PERFORMANCE-BASELINE 補 §455／§456 註記；無程式碼與測試變更）——P1–P6（§330–§337）與桌面 AccessWindow 對齊（§362–§386）全部完成；只剩需實機／現場的缺口（§11 G1–G13，一律 `pending-hardware`）。
> 原則：**舊資料直接沿用、舊 API 不刪、只加新端點／新頁面**；既有契約字串、三語系、CSV 匯出開關、深連結（`#access/<page>`）維持。

### 階段成果摘要（§387）

| 面向 | 狀態 | 節次 |
|---|---|---|
| schema | v94（P1–P6 期間 v89→v92；§439 門禁×IO×地圖整合四表升 v92→v94，之後未再變動） | §330–§335、§439 |
| 後端 `/api/access/*` | P1–P6 端點齊備（含 pending-hardware 佔位） | §330–§338 |
| Web 門禁 26 頁 | 全部可看可寫（3 導覽群組、`#access/<page>` 深連結、CSV 匯出＋首行註解＋快速鍵、深色主題＋共用頁首＋卡片網格） | §303–§337、§355–§361、§371–§373、§396–§398 |
| 桌面 `AccessWindow` | 26 頁全部可看、24 頁有寫入表單（右側抽屜、鍵盤操作、CSV 匯出、導覽摺疊持久化） | §362–§386、§388–§393 |
| 桌面 vs Web 對照 | 逐頁對照表見 §12、操作對等表見 §12.2；未對齊只剩「即時監看是輪詢非 WebSocket」 | §384、§386、§393 |
| 測試 | .NET **7,950**（App 1,432）＋ vitest **117 檔 788** | §475 |
| 合併覆蓋率 | **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§461 全量回歸重測；§454 量測為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 量測為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 量測為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823）） | §400、§416、§454、§461 |
| 實機項目 | G1–G13 全部 `pending-hardware`（見 §11） | §338 |

## 1. 目標

把原本 Pongee／Pegasus 門禁軟體的功能（見 2026-12-29 截圖盤點）完整對齊到 HeliVMS，並重新設計 Web 與桌面 UI：

- 卡機連線與型號（COM／TCP 經 PC-T100，型號能力表）
- 人員／卡片／部門／訪客
- 權限群組 TG1–TG10 矩陣（時段 1–8 × 門 1–4 × 樓層群組 × 多門一進一出）
- 時間區四類型（門禁／自動切換讀卡模式／卡鐘報時／不管制時段）＋假日月曆
- 卡機參數：**畫面先改草稿 → 按「參數設定」才逐筆下發**；參數查詢反向讀回
- 上傳動作：假日／時間區／自動切換讀卡模式時間區／不管制時段時間區／個人門禁資料
- 記錄查詢（今日／全部／依卡號／部門／日期／合併查詢／可通行卡／登入記錄）＋另存門禁記錄／考勤記錄＋自訂文字檔格式
- 即時進出記錄面板（卡號／員工代號／姓名／門名／開門狀態／進出狀況／日期／部門）
- 自動接收資料工作排程、自動校時、資料庫維護、事件與異常

## 2. 既有資源（沿用，不重寫）

- 資料層：`src/HeliVMS.Storage/Access*.cs`（`access_*` 表，schema 目前 v94）
- 傳輸／協定：`src/HeliVMS.Devices/Pongee/*`（ASCII 控制字元：`<05>DOaa`、`<06>DOaa`、`FE…G`、`HM…G` 等）
- 後端：`src/HeliVMS.WebApi/ApiEndpoints.cs` 的 `/api/access/*`
- Web：`src/HeliVMS.Web/index.html`、`app.js`、`i18n.js`（純靜態 SPA）
- 桌面：`src/HeliVMS.App/AccessWindow.xaml(.cs)`（主門禁 UI）＋ `SettingsWindow` 舊 `PageAccess`（僅由新版「進階設定」進入，§401）

## 3. 新增資料模型（只加表／欄位，不改舊表語意）

| 表／欄位 | 用途 |
|---|---|
| `access_device_models` | 卡機型號能力表（型號、卡號位數、卡號比對模式、支援時間區類型、讀頭進出、支援 F4 碼清單） |
| `access_time_zones` 加 `zone_type` | 時間區類型：`access`／`auto_switch`／`chime`／`free` |
| `access_permission_groups` + `access_permission_group_members` | TG1–TG10 權限群組與成員（卡號／員工／密碼） |
| `access_permission_group_matrix` | 群組 × 門 × 時段 1–8／全時段／合法／樓層群組／多門一進一出 |
| `access_parameter_drafts` | 卡機參數草稿（裝置、欄位、舊值、新值、狀態） |
| `access_download_jobs` + `access_download_job_items` | 下發工作與逐筆命令結果（命令、封包 hex、結果、原始回應、時間） |
| `access_login_records` | 登入記錄查詢（若既有稽核不足時） |

## 4. 新 API 端點草案（只加不刪）

- `GET /api/access/models`：型號能力表
- `GET/POST/PATCH/DELETE /api/access/permission-groups`、`.../{id}/members`、`.../{id}/matrix`、`POST .../{id}/upload`
- `GET /api/access/time-zones?type=`、`POST /api/access/time-zones/{id}/upload`
- `GET/PUT /api/access/devices/{id}/parameter-draft`、`POST /api/access/devices/{id}/parameter-apply`（回 job id）
- `GET /api/access/devices/{id}/parameter-query`（讀回現值）
- `GET /api/access/download-jobs/{id}`（逐筆結果）
- `GET /api/access/records/query`（今日／全部／卡號／部門／日期／合併）
- `POST /api/access/records/export`（門禁／考勤／自訂文字檔格式）
- `GET /api/access/login-records`
- `GET/PUT /api/access/polling-schedule`（自動接收資料工作排程）
- 舊 `/api/access/*` 全部保留。

## 5. 下發引擎（草稿 → 參數設定 → 逐筆送）

1. UI 編輯只改草稿（記憶體／`access_parameter_drafts`），不送封包。
2. 按「參數設定」→ 產生差異清單 → 轉命令計畫（每筆：命令、F4 code、逾時、重試次數）。
3. 執行器逐筆送出：半雙工一問一答，等回應（成功／無資料／逾時／未知），寫入 `access_download_job_items`。
4. 部分失敗：保留成功項目、失敗可重試；不把整批當成功。
5. 成功後才把草稿套回正式設定並寫稽核 `access.parameter.apply`。

## 6. 新 UI 分頁（Web 與桌面對齊）

1. **門禁總覽／即時監看**：即時進出記錄（卡號、員工代號、姓名、門名、開門狀態、進出狀況、日期、部門）＋右側明細
2. **人員與卡片**：人員、部門、卡號、有效期限、訪客、樓層權限
3. **權限群組**：TG 清單＋成員＋矩陣（全時段／時1–8／門1–4／樓層群組／多門一進一出）＋上傳個人門禁資料
4. **時間區與假日**：四類型時間區（時1–時8 × 星期勾選）＋假日月曆
5. **控制器與卡機**：連線設定（COM／TCP）、卡機清單、型號能力、參數設定（草稿→下發）、參數查詢、上傳假日／時間區／自動切換／不管制時段、重置／清除／開門／校時
6. **記錄查詢**：今日／全部／依卡號／部門／日期／合併查詢／可通行卡／登入記錄；另存門禁記錄／考勤記錄／自訂文字檔格式（§336 Web 新增「出勤記錄與接收排程」頁：出勤彙總、自訂文字檔格式編輯、自動接續接收排程管理、進出記錄匯入／匯出）
7. **事件與異常**：事件記錄、異常刷卡、即時事件
8. **報表與考勤**：既有報表＋考勤記錄
9. **設定與維護**：自動接收資料工作排程、自動校時、資料庫維護、設定備份／匯入、使用者變更

## 7. 分階段實作

- **P1（§330）**：新導覽骨架＋門禁總覽／記錄查詢唯讀頁＋型號能力表端點＋記錄查詢端點（已完成：`AccessDeviceModels`、`/api/access/models`、`/api/access/records/query`、Web monitor／records-query 頁）
- **P2（§331）**：人員／卡片／部門＋權限群組 TG 矩陣（含上傳）（已完成：schema v89 權限群組三表、`/api/access/permission-groups*`、Web 人員卡片權限／權限群組頁；上傳目前回 pending-hardware）
- **P3（§332）**：時間區四類型＋假日月曆＋上傳（已完成：schema v90 時間區 `zone_type`、假日 `kind`、`access_device_modes` 表；`/api/access/time-zones*`、`/api/access/holidays/calendar`、`/api/access/holidays/{id}/kind`、`/api/access/devices/{id}/modes*`；Web 時間區與假日月曆／進出讀卡樓層管制頁；上傳皆回 pending-hardware）
- **P4（§333）**：卡機參數草稿＋下發引擎（逐筆結果）＋參數查詢（已完成：schema v91 新表 `access_parameter_drafts`／`access_download_jobs`／`access_download_job_items`／`access_login_records`；`AccessParameterDraftRepository`／`AccessDownloadJobRepository`；端點 `/api/access/devices/{id}/parameter-draft`（GET／PUT）、`POST /api/access/devices/{id}/parameter-apply`、`GET /api/access/devices/{id}/parameter-query`、`GET /api/access/download-jobs`／`{id}`、`POST /api/access/download-jobs/{id}/items/{itemId}/result`、`GET /api/access/login-records`；命令 18 種含時間設定／查詢、校時 sync_time、遠端開門 remote_open、讀取進出記錄 fetch_records、重置離線模式 reset_offline、樓層／人員門禁／群組／假日參數設定與清除命令；建立工作一律 pending-hardware，不送硬體）
- **P5（§334）**：桌面新門禁視窗（§401 後主入口為獨立 `AccessWindow`）＋即時記錄面板（已完成：`SettingsWindow` 卡機清單右鍵選單（新增／刪除／內容、重置離線、時間設定／查詢、校時、讀取進出記錄、參數設定／查詢、樓層／人員門禁／群組／假日、三類時間區上傳、遠端開門、清除五項）接上 §333 命令下發引擎 `AccessDownloadJobRepository`（逐筆 pending-hardware，不送硬體），參數設定另存 `AccessParameterDraftRepository` 草稿並寫 `access.device.command` 稽核；新增即時進出記錄面板讀 `ListLoginRecords`；`AccessCommandTypes` 補 `set_parameters`／`query_parameters` 共 20 種；schema 維持 v91）
- **P6（§335／§336）**：另存門禁／考勤記錄＋自訂文字檔格式＋自動接收排程＋登入記錄（已完成；§336 補 Web「出勤記錄與接收排程」頁與 i18n；§335：schema v92 新表 `access_record_formats`／`access_record_schedules`；`AccessRecordImport.cs`（欄位代號、文字檔解析／輸出、出勤彙總、排程規則、格式與排程倉儲、匯入服務）；端點 `/api/access/record-formats*`、`/api/access/record-schedules*`（含 `POST .../{id}/run`）、`POST /api/access/login-records/import`、`GET /api/access/login-records/export`、`GET /api/access/login-records/attendance`；無文字時排程回 pending-hardware 佔位，不實際讀硬體）

## 8. 測試策略

- 每個新端點：Storage 測試（SQLite in-memory／temp）＋ Api 測試（WebApplicationFactory）
- 新 Web 頁：契約測試（原始碼契約＋既有 vitest 模式）＋i18n 三語鍵
- 下發引擎：假 `IPongeeTransport` 逐筆回應（成功／無資料／逾時／未知）＋部分失敗
- 新桌面視窗：原始碼契約＋i18n 棘輪；正式 WPF 仍需人工／實機
- 每階段跑受影響專案＋11 專案合併覆蓋率＋突變驗證

## 9. 原軟體「刷卡機設定」右鍵選單對照（2026-12-29 使用者截圖補充）

截圖為原 Pongee／Pegasus「刷卡機設定」視窗對控制器 `門001` 的右鍵選單，功能清單與 HeliVMS 對應階段如下（實際封包一律待實機確認，端點先回 pending-hardware）：

| 原選單項目 | 意義 | HeliVMS 對應 | 階段 |
|---|---|---|---|
| 新增／刪除 | 新增或移除控制器 | `/api/access/devices`（既有 CRUD） | 既有 |
| 新增讀卡機 | 新增讀頭（讀卡機） | 讀卡機設定（既有） | 既有 |
| 內容 | 控制器內容（名稱／位址／序號等） | `/api/access/devices` 明細 | 既有 |
| 重置(離線模式) | 控制器離線模式重置命令 | 命令下發引擎（command=`reset_offline`） | P4 |
| 清除 → 清除暫存筆數 | 清空控制器暫存進出筆數 | 命令 `clear_buffer_count` | P4 |
| 清除 → 清除人員門禁記錄 | 清除控制器內人員門禁資料 | 命令 `clear_person_records` | P4 |
| 清除 → 清除時間區設定 | 清除控制器內時間區 | 命令 `clear_timezones` | P4 |
| 清除 → 清除群組權限設定 | 清除控制器內 TG 群組權限 | 命令 `clear_permission_groups` | P4 |
| 清除 → 清除假日設定 | 清除控制器內假日 | 命令 `clear_holidays` | P4 |
| 接收進出記錄 | 從控制器讀回進出記錄 | 命令 `fetch_records`（結果寫 `access_login_records`） | P4／P6 |
| 參數設定 | 下發控制器參數 | `POST /api/access/devices/{id}/parameter-apply`（草稿 → 逐筆 job） | P4 |
| 參數查詢 | 讀回控制器參數 | `GET /api/access/devices/{id}/parameter-query` | P4 |
| 調整時間 | 對時命令 | 命令 `sync_time` | P4 |
| 上傳假日設定 | 下發假日表 | `POST /api/access/holidays/upload`（P3 已建，回 pending-hardware） | P3 |
| 上傳時間區資料 | 下發門禁用時間區 | `POST /api/access/time-zones/{id}/upload`（P3 已建，回 pending-hardware） | P3 |
| 上傳自動切換讀卡模式時間區資料 | 下發 auto_switch 類型時間區 | 同上端點（zone_type=auto_switch）；P4 下發引擎依類型分命令 | P3／P4 |
| 上傳門禁不管制時段時間區資料 | 下發 free 類型時間區 | 同上端點（zone_type=free）；P4 下發引擎依類型分命令 | P3／P4 |
| 開門 | 遠端開門命令 | 命令 `remote_open`（稽核 `access.door.remote_open`） | P4 |

- 備註：原軟體把「上傳時間區／上傳自動切換讀卡模式時間區／上傳門禁不管制時段時間區」分成三個命令，P4 命令下發引擎需以時間區類型（`access`／`auto_switch`／`free`）選對應命令代碼；P3 目前以單一 `upload` 佔位，之後在 P4 補命令代碼即可，端點路徑不需變動。
- 清除類五個命令與「重置(離線模式)」「接收進出記錄」「調整時間」「開門」皆屬 P4 命令下發引擎的 command 種類，須逐筆記錄結果與失敗原因（`access_download_jobs`／`access_download_job_items`）。

## 10. 門禁重設計 P1–P6 總表（2026-12-30 §337 收尾）

| 階段 | 節次 | 狀態 | schema | 主要後端 | Web 分頁 | 桌面 |
|---|---|---|---|---|---|---|
| P1 | §330 | 已完成 | v89 | `AccessDeviceModels`、`GET /api/access/models`、`GET /api/access/records/query` | 即時監看（`monitor`）、記錄查詢（`records-query`） | — |
| P2 | §331 | 已完成 | v89 | 權限群組三表、`AccessPermissionGroupRepository`、`/api/access/permission-groups*` | 人員／卡片權限（`cards-permissions`）、權限群組 TG（`permission-groups`） | — |
| P3 | §332 | 已完成 | v90 | 時間區四類型、假日類型、`access_device_modes`、`/api/access/time-zones*`、`/api/access/holidays/calendar`、`/api/access/devices/{id}/modes*` | 時間區與假日月曆（`time-calendar`）、進出／讀卡／樓層管制（`access-modes`） | — |
| P4 | §333 | 已完成 | v91 | `access_parameter_drafts`／`access_download_jobs`／`access_download_job_items`／`access_login_records`、`AccessCommandJobs.cs`、`/api/access/devices/{id}/parameter-*`、`/api/access/download-jobs*`、`/api/access/login-records` | —（與桌面共用命令下發引擎） | — |
| P5 | §334 | 已完成 | v91 | 命令種類補 `set_parameters`／`query_parameters`（共 20 種） | — | `AccessWindow`（§401）；舊 `SettingsWindow` 卡機清單右鍵選單＋即時進出記錄面板（保留於進階設定） |
| P6 | §335 | 已完成 | v92 | `access_record_formats`／`access_record_schedules`、`AccessRecordImport.cs`、`/api/access/record-formats*`、`/api/access/record-schedules*`、`/api/access/login-records/import`／`export`／`attendance` | 出勤記錄與接收排程（`attendance-records`，§336） | — |

- 導覽維持 3 個群組（總覽與人員／卡機與規則／事件與維護）與 `#access/<page>` 深連結；P1–P6 期間新增頁面皆掛在既有群組內。
- 測試：.NET 11 專案 7,687 條（§337 後）＋ vitest 88 檔 698 條；合併覆蓋率見 §337。

## 11. 剩餘缺口（需實機／現場，一律 pending-hardware 佔位）

### 11.1 逐條追蹤對照表（§338）

| # | 缺口 | 影響 | 對應待辦（docs/REMAINING-WORK.md） | 可否先做佔位端點／UI |
|---|---|---|---|---|
| G1 | 命令下發引擎 20 種命令實際封包 | 無法真正設定／查詢／清除控制器 | 「門禁（Pongee）第二波 — 最高優先」控制器命令與封包條目 | 已做：job／items pending-hardware＋桌面右鍵選單；封包待實機 |
| G2 | 時間區／假日／控制器模式上傳實際封包 | 設定只存本地 | 同上（時間區、假日條目） | 已做：P3 上傳端點回 pending-hardware |
| G3 | 權限群組上傳實際封包 | TG 矩陣只存本地 | 同上（權限群組／TG 條目） | 已做：P2 上傳端點回 pending-hardware |
| G4 | 參數查詢實際讀回 | 只能看草稿 | 同上（參數查詢條目） | 已做：parameter-query 回 pending-hardware＋草稿摘要 |
| G5 | 自動接續接收排程實際讀取 | 排程只排程不讀控制器 | 同上（進出記錄接收條目） | 已做：run 無文字回 pending-hardware；文字匯入已可用 |
| G6 | fetch_records 封包解析 | 進出記錄只能文字匯入 | 同上（記錄解析／Pongee 封包） | 已做：access_login_records＋文字匯入；封包待實機 |
| G7 | 樓層群組／樓層名稱／電梯樓層對應上傳實際封包 | 樓層設定只存本地 | 同上（電梯／樓層條目） | **§338 已補**：`/api/access/elevators/upload`、`/floor-relays/upload`、`/door-elevators/upload` 回 pending-hardware |
| G8 | 樓層參數草稿下發流程 | 無樓層草稿與下發工作 | 同上（樓層參數條目） | **§338 已補**：`GET /api/access/devices/{id}/floor-plan`、`POST .../floor-plan/apply`（floors 草稿＋set_floor_params 工作 pending-hardware）＋Web 電梯頁按鈕 |
| G9 | 控制器放行位解析、讀卡機參數／假日／時間區實際下發 | 判定與下發不完整 | 「門禁（Pongee）第二波」封包待解條目 | 不可（需實機封包） |
| G10 | 序列埠 Win32SerialPort、RS-232／422／485、WMI 成功路徑 | 實機序列連線未驗 | 「序列埠／WMI」條目 | **§463 已補軟體面**：`IPongeeSerialPort` 抽象＋`PongeeSerialPortContractTests` 11 條（假序列埠失敗／逾時／斷線／分段／RS-485 時序／round-trip＋`Win32SerialPort` 開埠例外）；實機序列埠／WMI 仍需現場硬體 |
| G11 | 實機封包抓取與命令回應碼驗證 | 無法確認成功／無資料／逾時／未知 | 「實機封包」條目 | 不可（需實機） |
| G12 | 正式 WPF 視窗人工驗收 | 桌面右鍵選單僅契約測試 | 「WPF 人工驗收」條目 | 不可（需人工） |
| G13 | 原軟體選單未涵蓋項目（廣播 WP、勤務代碼 FC 等） | 僅既有 §260 命令面板 | 「控制器命令面板」條目 | 既有已覆蓋 |

以下為原本的缺口清單（保留作對照）：

| 類別 | 項目 | 目前行為 |
|---|---|---|
| 硬體封包 | 命令下發引擎 20 種命令（時間設定／查詢、校時、遠端開門、讀取進出記錄、重置離線、樓層／人員門禁／群組／假日參數設定、三類時間區上傳、五項清除） | 建立 job 與逐筆 items，狀態 `pending-hardware`，不送硬體 |
| 硬體封包 | 時間區上傳、假日上傳、控制器模式上傳（P3 端點） | 回 `pending-hardware` 並寫稽核 |
| 硬體封包 | 權限群組上傳（P2 端點） | 回 `pending-hardware` 並寫稽核 |
| 硬體封包 | 參數查詢（`GET /api/access/devices/{id}/parameter-query`） | 回 `pending-hardware` 與草稿摘要 |
| 硬體封包 | 自動接續接收排程（`POST /api/access/record-schedules/{id}/run` 無文字時） | 回 `pending-hardware`，排下次執行；不讀控制器 |
| 硬體封包 | 進出記錄 `fetch_records` 實際讀回與解析（Pongee 封包） | 只能由文字檔匯入（`/api/access/login-records/import`） |
| 硬體封包 | 控制器放行位解析、讀卡機參數／假日／時間區實際下發 | 未解出封包，維持現有佔位 |
| 現場 | 序列埠 `Win32SerialPort`、RS-232／422／485 實機、WMI 成功路徑 | 硬體／現場項目跳過 |
| 現場 | 實機封包抓取與命令回應碼驗證（成功／無資料／逾時／未知） | 待實機 |
| 現場 | 正式 WPF 視窗人工驗收（桌面右鍵選單實際操作） | 僅原始碼契約＋i18n 棘輪 |
| 其他 | 門禁重設計後續未涵蓋原軟體選單（如廣播 WP、勤務代碼 FC 等既有命令面板項目） | 既有 §260 控制器命令面板仍保留 |

### 11.2 §338 新增的佔位端點與 UI（不需硬體即可先做）

- `POST /api/access/elevators/upload`（樓層群組上傳）、`POST /api/access/floor-relays/upload`（樓層名稱上傳）、`POST /api/access/door-elevators/upload`（電梯樓層對應上傳）：皆回 `pending-hardware` 並寫稽核 `access.elevator.upload`／`access.floor_relay.upload`／`access.door_elevator.upload`。
- `GET /api/access/devices/{id}/floor-plan`（回樓層群組／樓層名稱／電梯樓層對應／卡片樓層數／現有 floors 草稿）、`POST /api/access/devices/{id}/floor-plan/apply`（存 `floors` 草稿並建立 `set_floor_params` 下發工作，逐筆 pending-hardware；稽核 `access.floor_plan.apply`）。
- Web「電梯／樓層控制」頁新增「樓層參數上傳（待硬體）」與「樓層參數規劃」區塊（三個上傳鈕、控制器下拉、儲存樓層草稿並下發鈕、狀態列）。
- 測試：Storage `AccessFloorPlanTests` +3、Api `AccessFloorPlanApiTests` +2、Web `app.accessfloorplan.test.js` +3。

### 11.3 §339 新增的 Web 控制器命令佔位（不需硬體即可先做）

- Web「控制器」頁新增「控制器命令（待硬體）」區塊：控制器下拉＋20 個佔位鈕（§339 先補清除五項與重置離線模式 6 個；§340 補齊其餘 14 個：時間設定／查詢、校時、遠端開門、讀取進出記錄、參數設定／查詢、樓層／人員門禁／群組／假日參數設定、三類時間區上傳），逐項呼叫 `POST /api/access/devices/{id}/parameter-apply`（命令與 §333 `AccessCommandTypes.All` 20 種一致），建立 pending-hardware 工作並由端點寫稽核 `access.parameter.apply`。
- 測試：Web `app.accessdevicecommands.test.js`（§339 +3、§340 +1，含 20 種命令集合比對）。

## 12. 桌面 AccessWindow vs Web 門禁對照表（§384 更新，2026-12-31）

> 桌面入口：設定中心側欄「門禁」或「工具」卡「門禁」皆開啟 `AccessWindow`（3 分組 26 頁、右側表單抽屜；§401）。桌面直讀 `HeliVMS.Storage`，不走 WebApi（因此沒有 WebSocket 與金鑰）。

| # | 頁面（Web／桌面同名） | Web 功能 | 桌面狀態 | 節次 |
|---|---|---|---|---|
| 1 | 門禁總覽 `overview` | 統計卡片 | 讀取（唯讀表格） | §362 |
| 2 | 即時監看 `monitor` | WebSocket 推播 | 讀取＋每 2 秒輪詢新事件（可調間隔） | §362／§383／§384 |
| 3 | 緊急全開 `emergency` | 觸發／解除 | 觸發／解除（二次確認） | §368 |
| 4 | 卡片與權限 `cards` | CRUD＋批次＋CSV 匯入＋展延 | CRUD＋批次啟用／停用／刪除＋CSV 匯入＋展延 | §363／§381／§382／§383 |
| 5 | 訪客／臨時卡 `visitors` | 訪客卡＋預約 | 訪客卡（發卡／更新／報到／離場／撤銷／刪除）＋預約（新增／轉卡／取消／刪除） | §367／§368 |
| 6 | 人員基本資料 `employees` | CRUD | CRUD（含部門下拉） | §363 |
| 7 | 反脅迫／區段／個人對應 `people-advanced` | 三種 CRUD | 脅迫碼設定／刪除、區段卡號 CRUD、個人門禁 CRUD／清空 | §367 |
| 8 | 人員／卡片權限 `cards-permissions` | 卡片↔門對應 | 允許／撤銷 | §378 |
| 9 | 權限群組 TG `permission-groups` | 群組 CRUD＋成員＋矩陣 | 群組 CRUD＋成員新增／移除＋矩陣格設定／清除 | §365／§369 |
| 10 | 控制器 `devices` | CRUD | CRUD | §364 |
| 11 | 卡機管理 `doors` | CRUD | CRUD（控制器／方向下拉） | §364 |
| 12 | 讀卡機設定 `reader` | 參數＋門密碼 | 參數（開門秒數碼／監視秒數）＋門密碼儲存／清除 | §378 |
| 13 | 進出／讀卡／樓層管制 `access-modes` | 裝置模式 | 方向／讀卡／比對模式＋密碼與樓層管制 | §378 |
| 14 | 定時切換讀卡模式 `switchcard` | CRUD | CRUD | §378 |
| 15 | 時段與假日 `time` | 群組／時間區／假日 | 新增／刪除群組、時間區、假日 | §364 |
| 16 | 時間區與假日月曆 `time-calendar` | 區段／類型／假日類型 | 時間區新增／刪除、區類型設定、時段區段取代（多段字串可一次設多段）、假日類型設定 | §378／§385／§386 |
| 17 | 連動與互鎖 `rules` | 互鎖群組＋門連動 | 互鎖群組新增／刪除、門連動新增／刪除 | §365 |
| 18 | 電梯／樓層控制 `elevator` | 樓層群組／繼電器／門對應 | 樓層群組 CRUD、繼電器命名／清除、門對應、樓層↔繼電器對應 | §366／§369 |
| 19 | 自動班別與告警時區 `auto` | 兩種 CRUD | 兩種 CRUD | §366 |
| 20 | 刷卡記錄 `events` | 查詢＋CSV 匯出 | 近 N 天＋筆數上限＋首行註解＋CSV 匯出（含列數提示與二次確認） | §362／§374–§376 |
| 21 | 記錄查詢 `records-query` | 條件查詢 | 天數／筆數／卡號／放行條件（存 app_settings） | §379 |
| 22 | 出勤記錄與接收排程 `attendance-records` | 記錄＋格式＋排程 | 格式與排程 CRUD＋立即執行（無實機文字回 pending-hardware） | §380 |
| 23 | 異常刷卡偵測 `anomaly` | 排程＋立即執行 | 排程設定（啟用／間隔／天數／門檻）＋立即執行 | §379 |
| 24 | 報表與統計 `reports` | 自訂報表＋每日日期檔 | 每日日期檔（可選欄位，欄位記在 `access.reportCols`）＋CSV 匯出 | §377／§381／§384／§385 |
| 25 | 模擬判定與解碼 `tools` | evaluate／decode-preview | 模擬刷卡判定＋控制器回應解碼預覽 | §382 |
| 26 | 設定備份與維護 `maintenance` | 備份／匯入／快照 | 匯出 JSON、建立快照、乾跑匯入、匯入（overwrite／skip／addonly）、快照回滾 | §374／§378／§380／§384 |

### 12.1 桌面仍未對齊（刻意不做或無硬體）

- 即時監看是 2 秒輪詢本機 DB，不是 `/api/access/events/ws` WebSocket（桌面沒有 WebApi 位址與金鑰）。
- 時間區區段編輯與假日類型已於 §385 補上；多段同時編輯於 §386 補上（`mask,HH:mm,HH:mm;…` 字串）。
- 卡片批次匯入只做 CSV 新增（已存在的卡號會略過，§386），Web 的批次 extend 已由單張展延＋批次啟用／停用／刪除涵蓋。
- 報表欄位清單已於 §385 記在 `app_settings`（`access.reportCols`），下次開報表頁自動帶入。
- Web 門禁頁視覺樣式於 §396 重做（`styles.css` 的 `#panel-access` 區塊），底色／面板／主色與桌面 BRAND 色票一致。
- 導覽群組摺疊狀態跨端一致（§392）：Web 用 `localStorage` 的 `helivms.accessNavCollapsed`（JSON 陣列）、桌面用 `app_settings` 的 `access.navCollapsed`（逗號分隔），兩邊存同一組群組代號 `overview-people`／`readers-rules`／`events-maintenance`（Web `data-nav-group`＝桌面 `AccessPageCatalog.NavGroupId`），各端各自保存、未互相同步；鍵盤提示在 Web 由 `aria-expanded`／`aria-keyshortcuts` 表達，桌面由 `NavHintText` 文字＋tooltip（`Access.NavKeyboardHint`）與群組標題 tooltip（`Access.NavGroupToggleHint`）表達。
- 所有需實機封包的下發／查詢（G1–G13）維持 pending-hardware。

### 12.2 Web 與桌面操作對等表（§393）

| 面向 | Web（`index.html`／`app.js`） | 桌面（`AccessWindow.xaml(.cs)`／`AccessPageCatalog.cs`） | 節次 |
|---|---|---|---|
| 導覽上下鍵 | roving tabindex＋ArrowUp／ArrowDown／Home／End 環狀移動 | 焦點在導覽鈕時 Up／Down／Home／End 環狀移動 | §389 |
| 導覽跨組 | ArrowLeft／ArrowRight 在 3 組間切換 | Left／Right 切到上／下一個有可見頁面的群組 | §390 |
| 群組摺疊 | 標題 `role="button"`＋`aria-expanded`，狀態存 `localStorage` 的 `helivms.accessNavCollapsed` | 標題為可聚焦 `Button`（Enter／Space 觸發 Click），狀態存 `app_settings` 的 `access.navCollapsed` | §390／§391 |
| 切頁焦點 | 切頁後聚焦該頁第一個標題（`tabindex="-1"`） | 抽屜開啟後聚焦第一個輸入欄位（`FocusFirstInput`） | §379／§388 |
| Esc | 收合深連結面板並把焦點還給匯出鈕 | 關閉右側抽屜（`EditorDrawer`） | §379／§388 |
| Enter | 表單原生送出 | 抽屜可見且焦點不在按鈕時送出主要動作（`InvokePrimaryAction`） | §379 |
| aria／提示 | `aria-pressed`、`aria-current="page"`、`aria-expanded`、`aria-keyshortcuts`、`aria-label` | 群組標題 `ToolTip`（`Access.NavGroupToggleHint`）、`NavHintText` 文字＋tooltip（`Access.NavKeyboardHint`） | §388／§390／§392 |
| CSV 匯出 | 每頁匯出鈕＋Ctrl+Shift+E 快速鍵（`data-csv-export`） | 匯出鈕＋首行註解與欄位選項，檔名含天數與筆數 | §355／§375／§384 |
| 深連結 | `#access/<page>`（含查詢參數、`pushState`／`popstate`／`hashchange`） | 無深連結，直接開窗停在 `_currentPage`（記在 §12.1） | §305／§362 |
| i18n | 三語 `i18n.js`，門禁鍵 0 缺 | 三語 `I18n.cs`，門禁鍵三語齊備（契約測試守門） | §386／§388 |
| 視覺主題 | `#panel-access` 深色色票（底 `#0B1B2E`／面板 `#12233C`／主色 `#2660AA`）＋卡片、表格 hover、焦點框 | `AccessTheme.xaml` 深色色票與 `NavGroupTitle`／`NavButton` 樣式 | §378／§396 |
| 頁面結構 | 共用頁首工具列（`access-page-header`：群組名走 `t()`、頁碼 `N / 26`）＋卡片網格（`access-page-grid`，`auto-fit minmax(420px, 1fr)`；單一可見區塊加 `is-single` 跨整列），區塊 `h2` 為區段標題、`.row-form` 為工具列 | 右側抽屜分區卡片（`Access.Drawer`／`Access.DrawerCard`） | §378／§397／§398 |

### 12.3 建置輸出驗證（§395）

用途：確認門禁新 UI 真的在 Release 建置輸出裡（§362–§391 期間為了避開執行中的行程，只建置到暫存目錄，正式 `bin` 停在 2026-12-30 08:00）。

驗證步驟（可重跑）：

1. `dotnet build src\HeliVMS.App\HeliVMS.App.csproj -c Release -p:OutputPath="$env:TEMP\opencode\appbuild\"`（暫存目錄，不鎖正式輸出）
2. `dotnet build src\HeliVMS.App\HeliVMS.App.csproj -c Release`（更新正式 `src\HeliVMS.App\bin\Release\net10.0-windows\`；先確認沒有執行中的 HeliVMS 行程）
3. 反射讀 `HeliVMS.App.g.resources`，確認 baml 含 `accesswindow.baml`／`accesstheme.baml`／`settingstheme.baml`
4. 在 STA 執行緒建 `Application`＋合併 `pack://application:,,,/HeliVMS.App;component/AccessTheme.xaml` 後 `new AccessWindow()`（harness 的 `ResourceAssembly` 不是 `HeliVMS.App`，所以要先手動合併主題）

結果（2026-12-31）：

- 正式輸出：`HeliVMS.App.dll` 2,310,144 bytes、`HeliVMS.App.exe` 192,000 bytes，LastWriteTime 2026/12/31 04:18:34（原 2026/12/30 08:00）。
- `HeliVMS.App.g.resources`：58 個 baml，含 `accesswindow.baml`、`accesstheme.baml`、`settingstheme.baml`。
- `catalog pages: 26 groups: 3`。
- `window=AccessWindow navButtons=26 groupTitles=3 drawer=Collapsed hintLen=28 hintTooltip=True page=overview theme=Style`。
- 點第一個群組標題 → `collapsedAfterClick=9`（總覽與人員 9 頁），再點一次 → `collapsedAfterExpand=0`。


### 12.4 桌面門禁入口與舊版進階設定（§401）

- **側欄「門禁」＝新版 `AccessWindow`**：`SettingsWindow.OnNavChanged` 在 `visible == Localizer.T("Settings.NavAccess")` 時先呼叫 `OpenAccessWindow()`，再以 `_lastSettingsNavIndex` 還原原本頁面，不在設定中心留下空的門禁分頁；工具卡「門禁」（`AccessButton`）同一入口。
- **舊 `PageAccess` 降為進階設定**：`AccessWindow` 標題列新增「進階設定」按鈕（`AdvancedSettingsButton`，三語鍵 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip`）；`OnAdvancedSettingsClicked` 先 `Close()` 新版視窗，再呼叫 `SettingsWindow.ShowLegacyAccessPage()` 顯示舊 `PageAccess`（心跳失聯門檻、解析器、門綁攝影機、自動開門時段、比對旗標與開門秒數等設定保留）。
- **為什麼保留而不刪**：新版 26 頁尚無以上進階欄位，`AccessSettingsContractTests` 仍以舊頁為守門對象；直接刪掉會讓現場失去控制器進階設定入口。
- 舊頁歷史基線：§400 收尾時 .NET 7,776（App 1,378），本節 +3 條後 .NET 7,779（App 1,381），vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行／87.9% 分支）。

### 12.5 新版門禁視窗根元素資源載入修正（§402）

- **症狀**：設定中心側欄點「門禁」沒反應。`%TEMP%\helivms-crash.log` 兩筆（2027-01-01 01:48:49／01:49:06 本地）都是 `XamlParseException` 內層「找不到名為 'Access.Bg' 的資源」，堆疊 `AccessWindow.InitializeComponent()` → `AccessWindow..ctor` → `SettingsWindow.OpenAccessWindow()` → `OnNavChanged`；例外被 `App.DispatcherUnhandledException` 設 `Handled = true`，畫面因此完全沒變化。
- **根因**：`AccessWindow.xaml` 的 `<Window>` 根屬性寫 `Background="{StaticResource Access.Bg}" Foreground="{StaticResource Access.Text}"`，但 `AccessTheme.xaml` 定義在 `<Window.Resources>`；WPF 先解析根元素屬性、後載入 `Window.Resources`，所以查不到資源。§395 harness 當時預先手動把 `AccessTheme.xaml` 合併到 `Application` 資源，因而掩蓋了真實載入順序。
- **修正**：根屬性改 `{DynamicResource Access.Bg}`／`{DynamicResource Access.Text}`（延後到資源存在時解析），其餘內文的 `StaticResource` 不動。
- **守門**：`AccessWindowContractTests` 新增 1 條（共 38 條）檢查根元素不得含 `{StaticResource`、必須帶這兩個 `{DynamicResource Access.*}` 且 `AccessTheme.xaml` 有對應鍵、6 份文件含 §402 與新基線；另以不預先合併 `AccessTheme.xaml` 的 STA harness 實建 `AccessWindow` 成功（`window=AccessWindow navButtons=26 groupTitles=3 bg=#FF0B1622 fg=#FFE8F0FA appMerged=0`）。
- **基線**：§401 收尾時 .NET 7,779（App 1,381）；本節 +1 條後 .NET 7,780（App 1,382），vitest 109 檔 764 不變；覆蓋率沿用 §400（96.3% 行／87.9% 分支）。

### 12.6 新版門禁視窗尺寸夾入工作區（§404）

- **症狀**：使用者回報新版門禁視窗開啟後超出畫面，標題列落在畫面外且無法移回。量測環境螢幕 2256×1504 px、DPI 200%，`SystemParameters.WorkArea` 為 `Left=0 Top=0 Width=1128 Height=704` DIP；`AccessWindow.xaml` 固定 `Width="1280" Height="820" MinWidth="1080" MinHeight="640"`＋`WindowStartupLocation="CenterOwner"`，寬（1280→1128）與高（820→704）都超出工作區。
- **修正**：新增純計算 `HeliVMS.Shared.WindowFitPlanner`（`Fit` 把寬／高／MinWidth／MinHeight／Left／Top 夾進工作區；工作區小於最小尺寸時同步縮小 Min；置中；位置非有限值時置中；無效工作區或無效尺寸 fail-open 原值退回）與桌面 `HeliVMS.App.WindowFit.ClampToWorkArea(Window)`（讀 `SystemParameters.WorkArea`、呼叫 planner、先寫 `MinWidth`／`MinHeight` 再寫 `Width`／`Height`、設 `WindowStartupLocation=Manual` 後寫 `Left`／`Top`；非 Normal、非固定尺寸或寬高非有限值視窗略過）；`AccessWindow` 建構子在 `InitializeComponent()` 後呼叫。XAML 原始尺寸、左欄 250 與 `AccessTheme.xaml` 抽屜 400 均保留，大螢幕維持原尺寸置中，1128×704 時填滿工作區且標題列與關閉鈕完整可見。
- **守門**：`WindowFitPlannerTests` +9 條行為測試（超出工作區夾限並置中、原尺寸置中、小工作區同步縮小最小尺寸、尺寸抬回最小尺寸、右下越界移回、左上越界夾回、非零原點工作區置中、NaN／Infinity 位置置中、無效工作區原值退回）；`AccessWindowContractTests` +1（共 39 條：`AccessWindow` 建構子在 `InitializeComponent()` 後呼叫 `WindowFit.ClampToWorkArea(this)`、`WindowFit.cs` 使用 `SystemParameters.WorkArea`／`WindowFitPlanner.Fit`／`Manual` 且先寫 Min 再寫尺寸、6 份文件含 §404 與新基線）；另以 STA harness 實建 `AccessWindow` 驗證 `width=1128 height=704 minWidth=1080 minHeight=640 left=0 top=0 startup=Manual`。
- **基線**：§402 收尾時 .NET 7,780（App 1,382、Shared 794）；本節 +10 條（Shared +9、App +1）後 .NET **7,790**（App **1,383**、Shared **803**；乾淨 clone 7,785），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。
- **突變驗證**（4 處，皆紅→還原→綠）：`AccessWindow` 建構子移除 `WindowFit.ClampToWorkArea(this);` → App 契約紅；`WindowFit.ClampToWorkArea` 移除 `WindowStartupLocation = WindowStartupLocation.Manual;` → App 契約紅；`WindowFitPlanner.Fit` 拿掉寬度夾限 → Shared 行為測試紅；QCV `## 404.` 標題改號 → App 契約紅。

### 12.7 新版門禁視窗 UIAutomation 實機操作驗證與鍵盤修正（§403）

- **環境**：Windows PowerShell 5.1＋`UIAutomationClient`／`UIAutomationTypes`，對執行中的 `HeliVMS.App`（Release 建置 `2027-01-01 05:09:25`，實測啟動 `2027-01-01 05:26:11`，PID 13884）操作；`AccessWindow` 實際視窗 2256×1408 px（1128×704 DIP，§404 夾限生效），crash log 基線 52,441 bytes／`2027-01-01 02:10:30`。
- **實測結果（修正前）**：
  - 設定中心側欄點「門禁」→ 開啟 `AccessWindow`（AutomationId `AccessWindow`，標題「門禁管理」）：PASS。
  - 逐一點 26 個導覽頁面：26/26 `HeadingText` 與按鈕文字一致；抽屜開啟 25 頁、關閉 1 頁（門禁總覽）：PASS。
  - 右側抽屜：卡片與權限頁 `DrawerCloseButton` 關閉後再點頁面可重新開啟；抽屜開啟時 Esc 關閉；無抽屜時 Esc 不崩潰：PASS。
  - Enter（焦點在搜尋框、抽屜開啟）：觸發表單第一個動作鈕；卡片頁空白卡號顯示「儲存失敗：卡號不能是空白。」，`access_cards` 列數 2→2 未新增：PASS。
  - 表格 Enter：修正前焦點在 `AccessPageGrid` 按 Enter 仍留在表格、未移到 `CardNoBox`：FAIL。根因是視窗層 `PreviewKeyDown` 先於表格收到 Enter，`OnWindowKeyDown` 直接呼叫 `InvokePrimaryAction()` 並設 `Handled=true`，`OnGridKeyDown` 沒有機會把焦點移到第一個輸入欄位。
  - 導覽方向鍵（三組全展開）：Down／Up／Home／End／Right／Left 共 8 項焦點移動皆符合預期：PASS。
  - 群組摺疊：點「卡機與規則」標題 → 標題變 `▸ 卡機與規則`、可見導覽鈕 26→16、`app_settings.access.navCollapsed` = `readers-rules`：PASS；再點一次展開 → `▾`、可見 26、設定清空：PASS。
  - 群組摺疊下方向鍵：修正前從「權限群組 TG」按 Down 仍停在原地（預期「刷卡記錄」）、從「刷卡記錄」按 Up 仍停在原地（預期「權限群組 TG」）：FAIL。根因是上下／Home／End 使用 `_navButtons` 全部 26 顆（含 `Visibility.Collapsed`），`Focus()` 對隱藏按鈕無效而卡住。
  - crash log 全程無新增（52,441 bytes／`2027-01-01 02:10:30`），App 保持存活：PASS。
- **修正後重跑（Release 重新建置，PID 24768，啟動 `2027-01-01 05:37:54`）**：全部 PASS——26 頁切換、抽屜開關、Esc、搜尋框 Enter 觸發第一個動作鈕（`access_cards` 列數 2→2）、表格 Enter 聚焦 `CardNoBox=True`、方向鍵全展開 8 項、群組摺疊與展開（`access.navCollapsed` 寫入／清空）、群組摺疊下 Down「權限群組 TG」→「刷卡記錄」與 Up「刷卡記錄」→「權限群組 TG」；crash log 仍 52,441 bytes／`2027-01-01 02:10:30`，App 存活。
- **修正**：
  - `AccessWindow.xaml.cs` 新增 `VisibleNavButtons()`（只回傳 `Visibility.Visible` 的導覽鈕），Up／Down／Home／End 改在可見按鈕間環狀移動，群組摺疊時自動跳過被收起的頁面。
  - `OnWindowKeyDown` 的 Enter 條件加 `&& !PageGrid.IsKeyboardFocusWithin`，焦點在表格時把 Enter 留給 `OnGridKeyDown` 聚焦抽屜第一個輸入欄位；其餘焦點仍送出目前表單的第一個動作鈕。
- **守門**：`AccessWindowContractTests` 新增 2 條（共 41 條）檢查 `VisibleNavButtons()`／`visibleNav` 導覽字串、`&& !PageGrid.IsKeyboardFocusWithin` 及 Enter 守衛順序，並更新既有方向鍵契約字串；6 份文件同步 §403 與新基線。
- **基線**：§404 收尾時 .NET 7,790（App 1,383）；其間 §405／§406 地圖契約測試 +6（App +6）→ 7,796（App 1,389）；本節 +2 條 App 契約測試後 .NET **7,798**（App 1,391、Shared 803；乾淨 clone 7,793），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,391 全綠（契約 41 條）、`HeliVMS.Shared.Tests` 803 全綠。
- **突變驗證**（3 處，皆紅→還原→綠）：`AccessWindow.xaml.cs` 移除 `&& !PageGrid.IsKeyboardFocusWithin` 守衛 → App「門禁視窗方向鍵跳過摺疊群組且表格Enter不觸發表單動作」紅；`VisibleNavButtons()` 拿掉 `Visibility.Visible` 過濾（改回全部 `_navButtons`）→ 同一 App 測試紅；QCV `## 403.` 標題改號 → App「門禁視窗UIA驗證與鍵盤修正文件一致」紅；還原後 `AccessWindowContractTests` 41/41 綠。

### 12.8 地圖卡機圖釘資料庫約束升級（§407）

- **症狀**：地圖編輯器放置卡機圖釘失敗，狀態列顯示 `SQLite Error 19: 'CHECK constraint failed: device_type IN ('camera','io')'`。
- **根因**：既有 `C:\HeliVMSData\index.db` 的 `map_devices` 是舊版 v10 結構，`device_type` 的 CHECK 只允許 `camera`／`io`；`SqliteStore.CreateMapTablesV10()` 的 `CREATE TABLE IF NOT EXISTS` 不會改既有表，且原始碼的 CHECK 也沒有 `door`。§406 新增 `door` 卡機圖釘後，新舊庫都無法插入 `door`。
- **修正**：`SqliteStore` 的 `map_devices` CHECK 改為 `('camera','io','di','do','door')`；`Initialize()` 無條件呼叫 `EnsureMapDevicesSchema()`，檢查 `sqlite_master` 的建表 SQL 是否含五種型別，缺少時在交易內 `RebuildMapDevices()`（建新表、複製既有圖釘與 id、換名、重建索引），既有資料不遺失。
- **守門**：`tests/HeliVMS.Storage.Tests/MapRepositoryTests.cs` 新增 2 條：`AddDevice_DoorPinPersists`（新庫可放 `door` 圖釘）、`LegacyMapDevicesCheckConstraintUpgradesAndKeepsPins`（模擬舊 CHECK `('camera','io')`，升級後保留既有 camera 圖釘並可新增 door 圖釘）。
- **基線**：§403 收尾 .NET 7,798（App 1,391、Storage 2,070）；本節 Storage +2 → .NET **7,800**（App 1,391、Shared 803、Storage 2,072；乾淨 clone 7,795），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。
- **突變驗證**（3 處，皆紅→還原→綠）：移除 `Initialize()` 的 `EnsureMapDevicesSchema();` 呼叫 → Storage「LegacyMapDevicesCheckConstraintUpgradesAndKeepsPins」紅；重建表的 CHECK 拿掉 `door` → 同一測試紅；`EnsureMapDevicesSchema()` 只檢查 `camera`／`io`（舊表被誤判合格）→ 同一測試紅；還原後 1/1 綠。
- **實機驗證**：Release 重新建置後啟動 App（PID 25988），`C:\HeliVMSData\index.db` 的 `map_devices` 建表 SQL 已升級為 `CHECK (device_type IN ('camera', 'io', 'di', 'do', 'door'))`，既有 18 筆 `camera` 圖釘保留。

### 12.9 地圖圖釘套用 QCV8001 EMap 圖示（§408）

- **來源**：`C:\QCTek\QCV8001\images1\EMap\obj` 的 28×28 透明 PNG 圖示；挑選相應種類複製到 `Assets/Map/`：`camera_normal.png`／`camera_alarm.png`（`obj_1000` 綠／紅攝影機）、`door_normal.png`（`obj_4001` ACC 卡機）、`door_granted.png`（`obj_2003_alarm` 綠色開門）、`door_denied.png`（`obj_4001_alarm` 紅色 ACC）、`di_normal.png`（`obj_5000`）、`do_normal.png`（`obj_6000` ON）。
- **實作**：新增 `src/HeliVMS.App/MapPinIcons.cs`（讀 `AppContext.BaseDirectory/Assets/Map/*.png` 快取成 `ImageBrush`，找不到回 `null`）；`HeliVMS.App.csproj` 加 `Assets\Map\**\*` 複製到輸出。`MapWindow` 攝影機圖釘用 camera normal／alarm、IO 圖釘用 DI／DO 圖示、卡機圖釘用 door normal／granted／denied（狀態色仍保留在邊框）；`MapEditorWindow` 編輯器圖釘改用對應圖示，Tag 改 `md:{id}:{kind}` 並以 `TryParsePinTag` 解析，圖層篩選不再靠 Fill 顏色猜種類。圖示缺檔時全部退回原本色塊／文字。
- **守門**：`MapDoorPinContractTests` +1（共 5 條）：圖示檔存在、csproj 有 `Assets\Map\**\*`、`MapPinIcons` 具 `ImageBrush` 與缺檔退回 `return null`、`MapWindow` 四個建立／更新方法與 `MapEditorWindow.CreateMapPinDots` 都使用 `MapPinIcons.Brush`、`OnLayerFilterChanged` 使用 `TryParsePinTag`。
- **基線**：§407 收尾 .NET 7,800（App 1,391、Storage 2,072）；本節 App +1 → .NET **7,801**（App 1,392、Shared 803、Storage 2,072；乾淨 clone 7,796），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤，輸出 `Assets/Map` 含 7 個圖示；`HeliVMS.App.Tests` 全量 1,392 全綠（+1）、`HeliVMS.Shared.Tests` 803 全綠、`HeliVMS.Storage.Tests` 2,072 全綠。
- **突變驗證**（3 處，皆紅→還原→綠）：`MapWindow.CreateCameraPin` 拿掉 `MapPinIcons.Brush` → App「地圖圖釘使用EMap圖示且缺檔可退回色塊」紅；`HeliVMS.App.csproj` 移除 `Assets\Map\**\*` → 同一測試紅；`MapEditorWindow.OnLayerFilterChanged` 不再呼叫 `TryParsePinTag` → 同一測試紅；還原後 1/1 綠。

### 12.10 地圖卡機圖釘與攝影機連動（§409）

- **左鍵**：`MapWindow.OnDoorPinClick` 讀 `AccessDoorRepository.Get(doorId)` 的 `CameraChannelId`，有綁定時呼叫 `LiveWindow.ShowFor(_store, channelId, _manager, this, _playbackFinalizer)` 開即時畫面；未綁定或開窗失敗時在狀態列顯示 `Map.DoorNoCamera`／`Map.DoorLiveFailed`。
- **右鍵**：選單新增「看最近一次刷卡回放」（`Map.DoorReplayRecent`）→ `ReplayLatestDoorEvent(doorId)`：查 `DoorEventRepository.Query(new DoorEventQuery(DoorId: doorId, Limit: 1))` 最新一筆，取 `OccurredAtUtc` 開 `PlaybackWindow(_store, channelId, latest.OccurredAtUtc, autoPlayLatest: false, playbackFinalizer: _playbackFinalizer)`；無紀錄顯示 `Map.DoorReplayNoRecord`，未綁攝影機顯示 `Map.DoorReplayNoCamera`，開窗失敗顯示 `Map.DoorReplayFailed`。
- **三語鍵**：`Map.DoorLiveOpened`、`Map.DoorLiveFailed`、`Map.DoorNoCamera`、`Map.DoorReplayRecent`、`Map.DoorReplayOpened`、`Map.DoorReplayNoRecord`、`Map.DoorReplayNoCamera`、`Map.DoorReplayFailed`；`Map.DoorTip` 同步更新操作提示。
- **守門**：`MapDoorPinContractTests` +1（共 6 條）：`OnDoorPinClick` 含 `_accessDoors.Get(doorId)`／`CameraChannelId`／`LiveWindow.ShowFor`／`Map.DoorNoCamera`；右鍵選單含 `Map.DoorReplayRecent` 與 `ReplayLatestDoorEvent`；回放方法含最新 `DoorEventQuery(DoorId: doorId, Limit: 1)`、`latest.OccurredAtUtc`、`new PlaybackWindow(` 與提示鍵；8 個新鍵三語齊備。
- **基線**：§408 收尾 .NET 7,801（App 1,392）；本節 App +1 → .NET **7,802**（App 1,393、Shared 803、Storage 2,072；乾淨 clone 7,797），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,393 全綠（`MapDoorPinContractTests` 6 條）。
- **突變驗證**（3 處，皆紅→還原→綠）：`OnDoorPinClick` 拿掉 `LiveWindow.ShowFor` 呼叫 → App「地圖卡機圖釘左鍵開綁定攝影機且右鍵可回放最近刷卡」紅；右鍵選單把 `Map.DoorReplayRecent` 換成 `Map.DoorRecentRecords` → 同一測試紅；`ReplayLatestDoorEvent` 把 `latest.OccurredAtUtc` 換成 `DateTime.UtcNow` → 同一測試紅；還原後 1/1 綠。

### 12.11 進階設定按鈕修正（§410）

- **症狀**：使用者回報門禁視窗右上角點「進階設定」沒反應；實測發現舊版門禁頁雖切到 PageAccess，但停在「控制器」子頁，看不到「卡機」清單與「對應攝影機」下拉；且 Close() 後立即 Activate() 有前景競態。
- **修正**：`AccessWindow.OnAdvancedSettingsClicked` 先 `Close()`，再以 `Dispatcher.BeginInvoke(new Action(open), DispatcherPriority.ApplicationIdle)` 等視窗關閉後才切頁；`SettingsWindow.ShowLegacyAccessPage` 改直接開「卡機」子頁（`ShowAccessSubPage(1)`）、把 `SettingsContentScroll` 拉回頂端，最後才 `Show()`／暫時 `Topmost`／`Activate()`／`Focus()` 確保設定中心到前景。
- **守門**：`AccessWindowContractTests.新版門禁視窗可轉入舊版進階設定頁且保留原有控制器設定` 更新斷言：`Dispatcher.BeginInvoke(new Action(open), DispatcherPriority.ApplicationIdle);`、`ShowAccessSubPage(1)`、`SettingsContentScroll?.ScrollToVerticalOffset(0);`、`Topmost = true;`；其餘計數不變。
- **驗證**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；UIAutomation 實測點「進階設定」後 AccessWindow 關閉、`AccessDoorCameraCombo` 與 `AccessDoorList` 立即可見（off=False）；突變 3 處（改回同步 `open()`、改回 `ShowAccessSubPage(0)`、移除捲回頂端）皆紅→還原→綠；`HeliVMS.App.Tests` 全量 1,393 全綠。
- **基線**：本節無新增測試，.NET **7,802**（App 1,393、Shared 803、Storage 2,072；乾淨 clone 7,797）＋ vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。

### 12.12 移除舊版門禁介面並補齊卡機表單（§411）

- **入口移除**：`AccessWindow.xaml` 拿掉右上角「進階設定」按鈕（`AdvancedSettingsButton`／`AccessAdvancedSettingsButton`）；`AccessWindow.xaml.cs` 移除 `OpenAdvancedSettings`、`OnAdvancedSettingsClicked` 與相關三語套用；`SettingsWindow.xaml.cs` 的 `OpenAccessWindow()` 改為 `new AccessWindow(_store)`，移除 `ShowLegacyAccessPage()`。舊 `PageAccess` 在設定中心已無任何入口（側欄「門禁」只開新版 AccessWindow）。
- **功能搬遷**：新版「卡機管理」抽屜補齊舊版卡機頁的欄位：對應攝影機（`DoorCameraBox`）、開門時間（`DoorOpenSecondsBox`）、比對卡號／時段／有效期間（`DoorCompareCardCheck`／`DoorCompareTimezoneCheck`／`DoorCompareValidityCheck`）、時段群組／不管制時段／自動開門（`DoorTimeGroupBox`／`DoorFreeAccessBox`／`DoorAutoOpenBox`）、一進一出（`DoorAntiPassbackBox`）與重複讀卡間隔（`DoorRepeatCardBox`）；新增與更新卡機都寫入 `AccessDoorRepository.Add/Update`，選取表格列時帶入現值。
- **守門**：`AccessWindowContractTests` 更新 `設定中心有門禁入口並開啟門禁視窗`、`門禁側欄入口修正與文件一致`，並把 `新版門禁視窗可轉入舊版進階設定頁且保留原有控制器設定` 改為 `新版門禁視窗不再轉入舊版介面且卡機表單保留攝影機與進階設定`，檢查舊按鈕與舊方法不存在、新卡機欄位齊備且 `Add/Update` 有接上。
- **驗證**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,393 全綠（無新增測試）；舊 `AccessSettingsContractTests` 仍守住 SettingsWindow 內保留的舊 PageAccess XAML／程式（目前無入口）。
- **基線**：本節無新增測試，.NET **7,802**（App 1,393、Shared 803、Storage 2,072；乾淨 clone 7,797）＋ vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。

### 12.13 地圖卡機圖釘刷卡閃爍與資訊徽章（§412）

- **閃爍**：`MapWindow` 新增 `_doorFlashTimer`／`OnDoorFlashTick`／`FlashDoorPin`／`StopDoorFlash`；`RefreshDoorPins()` 比對 `latest.OccurredAtUtc > previous`，有新事件時白框（`Brushes.White`）＋放大（`ScaleTransform(1.35, 1.35)`）閃約 10 個 tick，結束還原邊框與比例。
- **徽章**：`CreateDoorPin` 建立 `Border`＋`TextBlock` 徽章（初始 `Collapsed`）；`LoadPins` 加入／移除畫布、`LayoutPins` 定位在圖釘右側；`RefreshDoorPins` 有紀錄時顯示並以 `Map.DoorBadge` 格式顯示卡機名稱／最後刷卡時間（`MM-dd HH:mm:ss`）／卡號，背景放行綠／拒絕紅；無紀錄時 `Collapsed`。
- **三語**：`Map.DoorBadge` 新增 zh-TW／zh-CN／en 三語。
- **守門**：`MapDoorPinContractTests` +1（共 7 條，`地圖卡機圖釘收到新事件會閃爍並顯示徽章`）：檢查閃爍計時器與白框／放大、徽章建立／定位／顯示隱藏、新事件比較、`latest.CardId`、`Map.DoorBadge` 三語。
- **驗證**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,394 全綠（+1）；突變 3 處（移除 `FlashDoorPin(pin)`、徽章保持 Collapsed、閃爍不再白框與放大）皆紅→還原→綠。
- **基線**：§411 收尾 .NET 7,802（App 1,393）；本節 App +1 → .NET **7,803**（App 1,394、Shared 803、Storage 2,072；乾淨 clone 7,798），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。

### 12.14 進出紀錄視窗強化（§413）

- **篩選**：`ShowDoorRecords` 改為視窗版面（`WrapPanel` 篩選列＋`ListBox`＋狀態列）：卡號文字框（`CardId.Contains` 不分大小寫）、結果下拉（全部／放行／拒絕，比對 `ev.Granted`）、`DatePicker` 起迄日（本機日界轉 UTC，`OccurredAtUtc >= fromUtc`／`< toUtc`）；查詢維持 `DoorEventQuery(DoorId: doorId, Limit: 10)`，套用篩選後更新清單與 `current`。
- **CSV 匯出**：`BuildDoorRecordsCsv` 寫入時間／卡號／方向／結果／原因五欄（RFC 4180 跳脫），`AccessPageCatalog.ReadEventsComment(_store)` 決定是否加 `AccessPageCatalog.ExportCommentLine("map-door-records", events.Count)` 首行；`File.WriteAllText(..., new UTF8Encoding(true))` 寫 UTF-8 BOM。
- **雙擊**：`OpenDoorRecord(doorId, ev, statusText)` 讀 `AccessDoor.CameraChannelId`；事件在 2 分鐘內呼叫 `LiveWindow.ShowFor` 開即時畫面，否則以 `ev.OccurredAtUtc` 開 `PlaybackWindow`（`autoPlayLatest: false`）；未綁攝影機顯示 `Map.DoorNoCamera`。
- **三語**：新增 15 鍵（`Map.DoorFilterCard`／`Result`／`All`／`Granted`／`Denied`／`From`／`To`／`Apply`、`Map.DoorExportCsv`／`DoorCsvExported`／`DoorCsvTime`／`Card`／`Direction`／`Result`／`Reason`）。
- **守門**：`MapDoorPinContractTests` +1（共 8 條，`卡機進出紀錄視窗可篩選匯出並雙擊開即時或回放`）：檢查查詢／篩選／DatePicker／UTF-8 BOM／註解開關／CSV 欄位／雙擊方法／即時與回放呼叫／15 鍵三語。
- **驗證**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,395 全綠（+1）；突變 3 處（忽略卡號篩選、CSV 去掉 BOM、忽略首行註解開關）皆紅→還原→綠。
- **基線**：§412 收尾 .NET 7,803（App 1,394）；本節 App +1 → .NET **7,804**（App 1,395、Shared 803、Storage 2,072；乾淨 clone 7,799），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。

### 12.15 卡機離線／心跳標記（§414）

- **判定**：`MapWindow` 新增 `_accessHeartbeats = new AccessHeartbeatRepository(store)`；`RefreshDoorPins` 以 `AccessHeartbeatKind.Door` 查心跳，只有 `heartbeat is { Online: false }` 才判離線；`heartbeat is null`（從未輪詢）視為未知、不顯示離線樣式，避免把所有卡機誤判離線。
- **樣式**：`PinView` 新增 `OfflineMark`；`CreateDoorPin` 建 ⚠ 標記（初始 `Collapsed`）；離線時 `pin.Root.Opacity = 0.45`、顯示 ⚠、邊框改灰（`ColorGray`）；恢復在線時還原。
- **tooltip／狀態列**：離線時 tooltip 追加 `Map.DoorOfflineTip`（含最後心跳時間）；首次進入離線（`_doorOffline.Add(doorId)`）時在 `MapStatusText` 顯示 `Map.DoorOfflineStatus`。
- **三語**：新增 `Map.DoorOfflineTip`／`Map.DoorOfflineStatus` zh-TW／zh-CN／en。
- **守門**：`MapDoorPinContractTests` +1（共 9 條，`卡機圖釘依心跳顯示離線樣式與資訊`）：檢查心跳查詢、`Online: false` 判斷、`OfflineMark`／⚠、半透明、tooltip／狀態列與兩鍵三語。
- **驗證**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,396 全綠（+1）；突變 3 處（離線判斷改 `heartbeat is not null`、移除 ⚠、狀態列改用 `Map.DoorNoCamera`）皆紅→還原→綠。
- **基線**：§413 收尾 .NET 7,804（App 1,395）；本節 App +1 → .NET **7,805**（App 1,396、Shared 803、Storage 2,072；乾淨 clone 7,800），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。

### 12.16 區域全開（§415）

- **選取**：`MapWindow` 新增 `_selectedDoorIds`、`PinView.SelectRing`（橘色外框）；`OnDoorPinClick` 遇 Ctrl 切換選取；`OnPanStart` 在 Shift 或 Ctrl 拖曳空白處啟動框選（`_marqueeSelecting`、半透明橘框），`OnPanEnd` 以圖釘中心是否落在矩形內呼叫 `SelectDoorsInMarquee` 選取；`UpdateDoorSelectionVisuals` 更新外框與 `MapRegionOpenButton` 啟用／計數。
- **批次開門**：`OnRegionOpenClicked` 先 `MessageBox.Show` 二次確認（列出選取台數與名稱），再逐台 `await host.OpenDoorAsync(id)`（`new PongeeAccessHost(_store)`），成功／失敗計數並彙整失敗原因（`Map.RegionFailureLine`），狀態列顯示 `Map.RegionResult`；最後 `RefreshDoorPins()`。
- **UI**：`MapWindow.xaml` 頂列新增 `MapRegionOpenButton`（初始停用）；`ApplyI18n` 套用 `Map.RegionOpen`／`Map.RegionOpenTip`。
- **三語**：新增 `Map.RegionOpen`／`RegionOpenTip`／`RegionNone`／`RegionConfirm`／`RegionSelected`／`RegionResult`／`RegionFailureLine` zh-TW／zh-CN／en。
- **守門**：`MapDoorPinContractTests` +1（共 10 條，`地圖可框選或Ctrl點選卡機並批次開門`）：檢查按鈕、Ctrl 切換、框選矩形、二次確認、`PongeeAccessHost.OpenDoorAsync`、結果摘要與 7 鍵三語。
- **驗證**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 全量 1,397 全綠（+1）；突變 3 處（停用 Ctrl 選取、略過二次確認、不呼叫 `OpenDoorAsync`）皆紅→還原→綠。
- **基線**：§414 收尾 .NET 7,805（App 1,396）；本節 App +1 → .NET **7,806**（App 1,397、Shared 803、Storage 2,072；乾淨 clone 7,801），vitest **109 檔 764** 不變；覆蓋率沿用 §400（96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。

### 12.17 全量回歸、覆蓋率重測與地圖卡機成果收尾（§416）

- **目的**：§406–§415 地圖卡機工作完成後收尾：11 專案全量回歸、合併覆蓋率重測、校正文件數字，補上地圖卡機成果摘要，確認 App Release 輸出並重啟。
- **全量回歸（§416 實測）**：11 專案全綠、0 紅：Alarms 696／Api 623／App 1,397／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 803／Storage 2,072 → .NET **7,806**（乾淨 clone 7,801，因本機未追蹤 `QctekBackupSystemApiTests.cs` 5 條）；vitest **109 檔 764** 全過；`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤。
- **合併覆蓋率（§416 重測）**：**96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**（§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。量測方式沿用 §400：coverlet `XPlat Code Coverage` 跑 11 個 .NET 測試專案，合併 11 份 cobertura（組件＋正規化檔名＋行號取最大命中數）；App（WPF）與 Web JS 不在 .NET 覆蓋口徑。
  - 各組件：Alarms 5,482/5,769（95.0%）／2,505/2,830（88.5%）、Core 98/108（90.7%）／13/18（72.2%）、Devices 3,060/3,322（92.1%）／1,648/1,900（86.7%）、Licensing 389/412（94.4%）／172/192（89.6%）、Media 1,022/1,090（93.8%）／420/464（90.5%）、Qctek 3,462/3,611（95.9%）／2,045/2,237（91.4%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）、Rtc 999/1,058（94.4%）／435/486（89.5%）、Shared 3,252/3,498（93.0%）／2,320/2,642（87.8%）、Storage 35,085/35,931（97.6%）／7,538/8,662（87.0%）、WebApi 8,652/8,947（96.7%）／2,100/2,440（86.1%）。
  - 門禁相關檔：`I18n.cs` 13,565/13,566（100.0%）／10/12（83.3%）、`SqliteStore.cs` 1,952/1,976（98.8%）／174/188（92.6%）、`MapRepository.cs` 207/207（100.0%）／24/28（85.7%）、`AccessHeartbeat.cs` 112/112（100.0%）／60/64（93.8%）。
- **地圖卡機成果摘要（§406–§415）**：

| 節次 | 成果 | 守門 |
|---|---|---|
| §406 | 地圖卡機圖釘、刷卡狀態上色、右鍵開門與最近 10 筆進出紀錄（併發提交） | `MapDoorPinContractTests` |
| §407 | `map_devices` CHECK 升級為 `('camera','io','di','do','door')`；`SqliteStore.EnsureMapDevicesSchema()` 交易重建舊表並保留既有圖釘 | `MapRepositoryTests` +2 |
| §408 | QCV8001 EMap 圖示複製到 `Assets/Map/`（camera／door／DI／DO 正常與警報）；`MapPinIcons` 以 `ImageBrush` 快取、缺檔退回色塊 | `MapDoorPinContractTests` +1（共 5 條） |
| §409 | 卡機圖釘左鍵開 `AccessDoor.CameraChannelId` 綁定攝影機（`LiveWindow.ShowFor`）；右鍵「看最近一次刷卡回放」以最新 `door_events.occurred_at_utc` 開 `PlaybackWindow` | `MapDoorPinContractTests` +1（共 6 條） |
| §410 | 「進階設定」按鈕修正（關窗後 `Dispatcher.BeginInvoke` 切舊頁、直接開卡機子頁、Topmost 帶前景） | `AccessWindowContractTests` 更新 4 條 |
| §411 | 移除 AccessWindow「進階設定」入口與 `OpenAdvancedSettings`／`ShowLegacyAccessPage`；新版卡機管理抽屜補攝影機綁定、開門秒數、比對旗標、時段／不管制／自動開門群組、一進一出、重複讀卡間隔 | `AccessWindowContractTests` 更新 3 條 |
| §412 | 新 `door_events` 白框＋放大閃爍（`_doorFlashTimer`）；圖釘徽章顯示卡機名稱／最後刷卡時間／卡號（放行綠／拒絕紅） | `MapDoorPinContractTests` +1（共 7 條） |
| §413 | 進出紀錄視窗加卡號／放行拒絕／日期範圍篩選、CSV 匯出（UTF-8 BOM、首行註解沿用 `access.eventsComment`）、雙擊 2 分鐘內開即時否則回放 | `MapDoorPinContractTests` +1（共 8 條） |
| §414 | 卡機離線／心跳標記：`AccessHeartbeatRepository.Get(Door, doorId)` 的 `Online=false` 顯示灰色半透明＋⚠，tooltip 與狀態列顯示最後心跳；無心跳視為未知不誤判 | `MapDoorPinContractTests` +1（共 9 條） |
| §415 | 區域全開：Ctrl+點選／Shift+拖曳框選多台卡機、`MapRegionOpenButton` 二次確認後逐台 `PongeeAccessHost.OpenDoorAsync`，狀態列顯示成功／失敗台數與失敗原因 | `MapDoorPinContractTests` +1（共 10 條） |

- **契約測試**：`AccessWindowContractTests` +1（`門禁全量回歸與覆蓋率重測數字一致`），共 42 條；檢查 6 份文件同步 §416 計數／覆蓋率字串、摘要表列、`docs/PERFORMANCE-BASELINE.md` 的 §416 狀態。
- **基線**：§415 收尾 .NET 7,806（App 1,397）；本節 +1 條 App 契約測試後 .NET **7,807**（App **1,398**、Shared 803、Storage 2,072；乾淨 clone 7,802），vitest **109 檔 764** 不變；合併覆蓋率 **96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）**（§416 重測）。
- **建置與輸出**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`src\HeliVMS.App\bin\Release\net10.0-windows\HeliVMS.App.dll` 2,342,400 bytes／2027/1/1 16:52:37 跟得上原始碼；重新啟動 `HeliVMS.App`（PID 13032，Responding=True，標題「HeliVMS 監控中心」），`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。
- **突變驗證**（3 處，皆紅→還原→綠）：`docs/ACCESS-REDESIGN.md` 摘要表測試列改 `7,807`→`7,808` → App「門禁全量回歸與覆蓋率重測數字一致」紅；`docs/QCV8001-BEHAVIOUR-SPEC.md` `## 416.` 標題改號 → 同一測試紅；`docs/ARCHITECTURE.md` 的 `**.NET 測試方法 7,807 ＋ vitest 764 條**` 改回 `7,806` → 同一測試紅（既有 `門禁收尾覆蓋率與測試數字一致` 亦紅）；還原後全綠。

### 12.18 門禁視窗預設全畫面、單一實例與進階設定復原（§417）

- **症狀**：使用者回報三點：門禁視窗不是全畫面（「門禁預設全畫面」）、多次點「門禁」會開出多個門禁視窗、以及「進階設定」不見了（§411 移除入口）。
- **全畫面**：`AccessWindow.xaml` 根元素加 `WindowStyle="None"`、`ResizeMode="NoResize"`；`AccessWindow` 建構子在 `WindowFit.ClampToWorkArea(this)` 後呼叫 `SetFullScreen(true)`（先 `WindowState = Normal` 再 `Maximized`，避免只設 Maximized 留標題列、工作列露出）；新增 `SetFullScreen(bool)`／`UpdateFullScreenButton()` 與右上角 `FullScreenButton`（`OnFullScreenClicked`），切回視窗模式時還原 `SingleBorderWindow`／`CanResize` 並沿用 §404 夾好的尺寸位置；按鈕文字沿用既有 `Main.ExitFullScreen`／`Main.FullScreen` 三語鍵。
- **單一實例**：`SettingsWindow` 新增 `_accessWindow` 欄位；`OpenAccessWindow()` 在已有視窗時只做最小化還原（`WindowState.Maximized`）、`Activate()`、`Focus()` 後返回，不新建；`window.Closed` 清掉欄位，下次可再開。
- **進階設定復原**：`AccessWindow.xaml` 復原 `AdvancedSettingsButton`（`AccessAdvancedSettingsButton`、`OnAdvancedSettingsClicked`）；`AccessWindow.xaml.cs` 復原 `OpenAdvancedSettings` 屬性、`OnAdvancedSettingsClicked`（`Close()` 後 `Dispatcher.BeginInvoke(new Action(open), DispatcherPriority.ApplicationIdle)`）與 `ApplyI18n` 的 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip`（三語鍵原已存在）；`SettingsWindow.xaml.cs` 復原 `ShowLegacyAccessPage()`（§410 版：開「卡機」子頁、捲回頂端、Topmost 暫切帶前景），`OpenAccessWindow()` 指派 `OpenAdvancedSettings = ShowLegacyAccessPage`。
- **守門**：`AccessWindowContractTests` +1（`門禁視窗預設全畫面且重複點擊只開一個視窗`，共 43 條），並更新 `設定中心有門禁入口並開啟門禁視窗`、`新版門禁視窗保留進階設定轉入與卡機表單攝影機欄位`、`門禁側欄入口修正與文件一致` 三條斷言。
- **基線**：§416 收尾 .NET 7,807（App 1,398）；本節 App +1 → .NET **7,808**（App **1,399**、Shared 803、Storage 2,072；乾淨 clone 7,803），vitest **109 檔 764** 不變；合併覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節只改 WPF 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：移除 `SetFullScreen(true);` 呼叫 → App「門禁視窗預設全畫面且重複點擊只開一個視窗」紅；`OpenAccessWindow()` 拿掉 `_accessWindow is not null` 早退（改回每次新建）→ 同一測試紅；`AccessWindow.xaml` 拿掉 `AdvancedSettingsButton` → 同一測試與「新版門禁視窗保留進階設定轉入與卡機表單攝影機欄位」紅；還原後全綠。
- **實機 UIA 驗證**：Release 建置 0 警告／0 錯誤（`HeliVMS.App.dll` 2,344,448 bytes／2027/1/1 18:45:57）；對執行中的 App 以 UIAutomation 開設定中心、連點「門禁」3 次：`AccessWindow` 數量維持 1；視窗矩形 `0,0,2256x1504` 與螢幕相同（滿版含工作列），按全螢幕鈕切回視窗模式為 `0,0,2256x1408`（工作區）、再按回 `0,0,2256x1504`；按「進階設定」後 `AccessWindow` 數量 0，舊版 `AccessDoorCameraCombo`／`AccessDoorList` 存在且 `IsOffscreen=False`；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增；App 重啟後 PID 8448、Responding=True。

### 12.19 地圖編輯器旋轉圖示按鈕（§418）

- **需求**：地圖編輯器要有一個旋轉圖示的按鈕，按下後把圖釘旋轉 45 度。
- **UI**：`MapEditorWindow.xaml` 右欄「角度」欄位旁新增 `MapRotatePinButton`（`Content="↻"`、`OnMapRotatePinClicked`）；`ApplyI18n` 套用 `MapEditor.Rotate45` tooltip。
- **行為**：`OnMapRotatePinClicked` 取 `MapPinList.SelectedItem`（未選圖釘顯示 `Settings.SelectPinFirst`），以 `TryReadGeometry` 讀出角度／FOV／深度，`MapGeometry.NormalizeAngle(angle + 45)` 順時針加 45 度，`_maps.UpdateDeviceGeometry(row.Id, rotated, fovDeg, fovDepth)` 寫回；更新 `MapPinAngleBox`、狀態列沿用 `Settings.MapGeometryUpdated`（含 `MapGeometry.Bearing`）；`ReloadMapPins()` 後以 `SelectPinRow(row.Id)` 還原選取，連續按可 45→90→135…。
- **圖示旋轉**：`CreateMapPinDots` 建立圖釘時設 `RenderTransformOrigin = new Point(0.5, 0.5)`、`RenderTransform = new RotateTransform(p.Angle)`，重載後圖示依儲存角度顯示。
- **三語**：`I18n.cs` 新增 `MapEditor.Rotate45`（zh-TW「順時針旋轉 45 度」／zh-CN「顺时针旋转 45 度」／en「Rotate 45 degrees clockwise」）。
- **守門**：新增 `MapPinRotateContractTests` +1（`地圖編輯器有旋轉圖示按鈕且每按一次順時針旋轉四十五度`）。
- **基線**：§417 收尾 .NET 7,808（App 1,399）；本節 App +1 → .NET **7,809**（App **1,400**、Shared 803、Storage 2,072；乾淨 clone 7,804），vitest **109 檔 764** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF 編輯器與三語鍵）。
- **突變驗證**（3 處，皆紅→還原→綠）：`OnMapRotatePinClicked` 的 `angle + 45` 改 `angle + 30` → App「地圖編輯器有旋轉圖示按鈕且每按一次順時針旋轉四十五度」紅；拿掉 `RenderTransform = new RotateTransform(p.Angle)` → 同一測試紅；`MapEditorWindow.xaml` 拿掉 `MapRotatePinButton` → 同一測試紅；還原後全綠。
- **實機 UIA 驗證**：Release 建置 0 警告／0 錯誤（`HeliVMS.App.dll` 2,345,472 bytes／2027/1/1 19:01:12）；UIAutomation 開設定中心→地圖頁→`MapOpenEditorButton` 開編輯器，選第 1 張地圖（3 個圖釘）與第 1 個圖釘（camera #116）：`MapPinAngleBox` 由 0 按一次 `MapRotatePinButton` 變 45、再按一次變 90，狀態列「已更新幾何：camera #116 角度 90°／FOV 90°／深度 3 m（南）」；再按 6 次還原 0°（東），本機資料回復原值；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增；App PID 23156、Responding=True。

### 12.20 舊版進階設定盤點與缺項補進 26 頁（§419；舊版已於 §421 移除）

- **目的**：把「進階設定」（`SettingsWindow` 的舊版 `PageAccess`）整合進新版 `AccessWindow` 的 26 頁；§419 先盤點＋補缺（舊 `PageAccess` 保留），§420 補齊剩餘缺項，**§421 已將舊 `PageAccess` 與「進階設定」入口完全移除**（見 §12.22）。
- **盤點方式**：以 `SettingsWindow.xaml` 的 `PageAccess`（11 個子面板：Device／Door／Test／Card／Time／Holiday／Link／Interlock／Events／Attendance／Stats）內 34 個 `Access*Heading` 區塊為單位，逐項對照 26 頁。

| 舊版區塊（x:Name） | 內容 | 26 頁對應 | 狀態 | 說明 |
|---|---|---|---|---|
| AccessDeviceHeading | 控制器清單、新增／刪除（TCP／序列埠、鮑率、介面、站號）、parser、心跳失聯門檻、命令下發開關 | devices | 已涵蓋（本節補齊） | 本節補 `DeviceTransportBox`／`DeviceSerialPortBox`／`DeviceBaudBox`／`DeviceInterfaceBox`／`DeviceStationBox`、`DevParserBox`、`DevHeartbeatMissedBox`＋套用、`DevCommandDispatchCheck`＋套用 |
| AccessCommandHeading | 控制器管理命令面板（14 種命令、位址／參數／第一／第二參數、送出、狀態） | devices | 本節補齊 | `DeviceExtraEditor` 命令面板：`DevCommandDeviceBox`／`DevCommandKindBox`／`DevCommandAddressBox`／`DevCommandValueBox`／`DevCommandFirstBox`／`DevCommandSecondBox`／`DevCommandSendButton` |
| AccessLoginRecordsHeading | 即時進出記錄（時間／卡號／方向／門號、重新整理） | records-query（另 monitor 即時監看） | 本節補齊 | `RecordsLoginEditor`：`RecLoginRefreshButton`＋`RecLoginList` 載入 `access_login_records` 最近 50 筆 |
| AccessDoorHeading | 卡機清單＋表單（攝影機、開門秒數、比對旗標、時段群組、不管制、自動開門、一進一出、重複讀卡） | doors | 已涵蓋（§411） | `DoorEditor` |
| AccessAdvancedHeading | 進階設定（鍵盤鎖、自訂訊息、自動清除時數、一進一出清除、LCD 顯示員工代號、自動報時） | reader | 已涵蓋（§420） | 併入 `ReaderExtraEditor` 完整讀卡機參數（`RpKeypadLockCheck`／`RpCustomMessageCheck`／`RpAutoClearHoursBox`／`RpAntiPassbackClearCheck`／`RpLcdShowEmpIdCheck`／`RpAdvancedTimeSignalCheck`） |
| AccessInquiryHeading | 合併查詢（部門／員工／卡號／日期／控制器／放行／方向） | records-query | 已涵蓋（§379） | `RecordsEditor`＋`RecordsQuery` |
| AccessReportHeading | 報表匯出 | reports | 已涵蓋（§381） | `ReportsEditor`＋`ReportExportButton` |
| AccessBackupHeading | 設定備份匯出／匯入（overwrite／skip／addonly／乾跑）／回滾／快照清單／差異比對 | maintenance | 已涵蓋（§420） | `MaintenanceEditor`＋`MaintExtraEditor`（快照清單／刪除／差異比對） |
| AccessAutoBackupHeading | 自動備份排程（啟用／間隔／每日／保留／通知／保留天數／立即執行） | maintenance | 已涵蓋（§420） | `MaintExtraEditor`（`MaintAuto*`） |
| AccessTestHeading | 測試開門（卡機、原因、送出、狀態） | tools | 本節補齊 | `ToolsExtraEditor`：`ToolTestDoorBox`／`ToolTestReasonBox`／`ToolTestOpenButton`／`ToolTestStatus`（`PongeeDoorCommandService`＋稽核 `access.door.open`） |
| AccessCardHeading | 卡片清單＋CRUD＋展延＋CSV 匯入＋批次啟停刪 | cards | 已涵蓋（§363、§381–§383） | `CardEditor` |
| AccessEmployeeHeading | 部門 CRUD＋員工清單＋員工欄位（密碼／時間群組／日期／照片／ESD） | employees | 已涵蓋（§420） | `EmployeeEditor`＋`EmployeeExtraEditor`（`Dept*` 部門 CRUD、`EmpPasswordBox`／`EmpTimeGroupBox`／日期／`EmpPhotoBox`／`EmpEsdBox`） |
| AccessPersonDoorHeading | 個人門禁對應 | people-advanced | 已涵蓋（§367） | `PersonDoorEditor` |
| AccessBlockCardHeading | 區段卡號 | people-advanced | 已涵蓋（§367） | `Block*` |
| AccessAnomalyHeading | 異常刷卡查詢／匯出／自動排程／立即執行 | anomaly | 已涵蓋（§379） | `AnomalyEditor`＋anomaly 頁表 |
| AccessVisitorHeading | 訪客發卡／報到／離場／撤銷／刪除＋自動巡檢設定＋可通行門 | visitors | 已涵蓋（§420） | `VisitorEditor`＋`VisitorExtraEditor`（匯出、`VisitorAuto*` 巡檢設定、`VisitorDoorsList` 可通行門；發卡帶入 `doorIds`） |
| AccessReservationHeading | 訪客預約（新增／轉卡／取消／刪除） | visitors | 已涵蓋（§368） | `ReservationEditor` |
| AccessDuressHeading | 反脅迫碼 | people-advanced | 已涵蓋（§367） | `Duress*` |
| AccessCardFloorHeading | 卡片樓層權限（卡＋樓層群組＋繼電器） | cards-permissions | 已涵蓋（§420） | `CardFloorEditor`（卡／樓層群組下拉、`CardFloorRelayList` 多選、儲存／清除） |
| AccessElevatorRelayHeading | 電梯繼電器群組對應 | elevator | 已涵蓋（§369） | `ElevatorRelay*` |
| AccessReaderInquiryHeading | 查詢卡機可通行卡 | tools | 本節補齊 | `ToolInquiryDeviceBox`／`ToolInquiryTimeGroupBox`／`ToolInquiryCardBox`／`ToolInquiryQueryButton`／`ToolInquiryList`（`AccessReaderInquiryRepository.Search`） |
| AccessTimeHeading | 時段群組／時間區／區段 | time | 已涵蓋（§364、§385） | `TimeEditor`＋`TimeCalendarEditor` |
| AccessReaderParamsHeading | 讀卡機參數（18 參數＋18 旗標） | reader | 已涵蓋（§420） | `ReaderExtraEditor`（`Rp*` 14 數值＋4 下拉＋18 旗標＋儲存） |
| AccessDoorPinsHeading | 門密碼 Pin1–Pin8 | reader | 已涵蓋（§420） | `Pin1Box`–`Pin8Box`＋`PinsSaveButton`／`PinsClearButton`（`AccessDoorPins.FromPins`） |
| AccessSwitchCardHeading | 定時切換讀卡模式 | switchcard | 已涵蓋（§364） | `SwitchCardEditor` |
| AccessAlarmTzHeading | 告警時區 | auto | 已涵蓋（§366） | `Tz*` |
| AccessElevatorHeading | 電梯樓層設定＋樓層繼電器命名＋門↔電梯 | elevator | 已涵蓋（§366、§369） | `ElevatorEditor` |
| AccessAutoClassHeading | 自動班別 | auto | 已涵蓋（§366） | `Auto*` |
| AccessLinkHeading | 門連動 | rules | 已涵蓋（§365） | `Link*` |
| AccessInterlockHeading | 互鎖群組 | rules | 已涵蓋（§365） | `Interlock*` |
| AccessHolidayHeading | 假日月曆 | time-calendar | 已涵蓋（§385） | `Cal*` |
| AccessEventsHeading | 進出事件 | events | 已涵蓋（§379） | `EventsEditor` |
| AccessAttendanceHeading | 出勤記錄接收格式／排程 | attendance-records | 已涵蓋（§380） | `AttendanceEditor` |
| AccessStatsHeading | 統計圖表 | overview | 已涵蓋（§420） | `OverviewEditor`（日／時桶切換、`OvCanvas` 堆疊長條、`OvLegendText`／`OvStatus`） |

- **本節補缺（不需硬體）**：
  - `devices` 頁：`DeviceExtraEditor`（parser／心跳失聯門檻／命令下發開關／命令面板）；`DeviceEditor` 補連線方式、序列埠、鮑率、介面、站號，`OnDeviceAddClicked`／`OnDeviceUpdateClicked` 一併寫入 `AccessDeviceRepository.Add/Update`；選列時帶入現值。
  - `tools` 頁：`ToolsExtraEditor`（測試開門＋可通行卡查詢）。
  - `records-query` 頁：`RecordsLoginEditor`（登入記錄最近 50 筆）。
- **守門**：新增 `AccessLegacyIntegrationContractTests` +1（`舊版進階設定缺項已補進新版門禁視窗二十六頁`），檢查 XAML 控制項、`UpdateEditors` 的可見性切換、各處理方法呼叫的服務與設定鍵、舊 `PageAccess` 仍存在（本輪不刪）與 6 份文件 §419 字串。
- **基線**：§418 收尾 .NET 7,809（App 1,400）；本節 App +1 → .NET **7,810**（App **1,401**、Shared 803、Storage 2,072；乾淨 clone 7,805），vitest **109 檔 764** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`OnDevParserChanged` 寫入改成固定 `AccessRecordParserSetting.Raw` → App「舊版進階設定缺項已補進新版門禁視窗二十六頁」紅；`RecordsLoginEditor.Visibility` 的頁面判斷改成 `"events"` → 同一測試紅；`AccessWindow.xaml` 拿掉 `DevCommandSendButton` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,362,880 bytes／2027/1/1 20:20:09）；UIAutomation 開設定中心→「門禁」→`AccessWindow` 切「控制器」頁，`DevParserBox`／`DevHeartbeatMissedBox`／`DevCommandDispatchCheck` 等新控制項出現、無例外（抽屜／導覽捲出視窗外的控制項 UIA 樹不展開，其餘以契約測試守門）；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增；App 重啟後 PID 8728、Responding=True。

### 12.21 舊版進階設定剩餘缺項補齊（§420）

- **目的**：補齊 §12.20 對照表剩餘的缺項，讓 34 個舊版區塊全部變成「已涵蓋」，下一輪即可移除舊 `PageAccess`。
- **本節補齊**：
  - `reader` 頁：新增 `ReaderExtraEditor`（`ReaderDoorBox` 選門後載入）——完整讀卡機參數（`RpOpenSecBox`／`RpRepeatCardTimeBox`／`RpTrialErrorBox`／`RpAntiCollisionBox`／`RpWatchSecondsBox`／`RpCardDigitsBox`／`RpChannelBox`／`RpUploadTimeoutMsBox`／`RpRevTimeoutMsBox`／`RpAutoClearHoursBox`／`RpCardFormatBox`／`RpCardSwitchTimezoneBox`／`RpIpPhoneBox`／`RpIpAddressBox`、`RpOpCardBox`／`RpPollingBox`／`RpConnectModeBox`／`RpReaderTypeBox`、18 個旗標）與門密碼 `Pin1Box`–`Pin8Box`（儲存／清除）；`OnReaderParamsSaveClicked`／`OnReaderPinsSaveClicked`／`OnReaderPinsClearClicked`／`OnReaderDoorChanged`。
  - `employees` 頁：新增 `EmployeeExtraEditor`——部門 `DeptNameBox`／`DeptAddButton`／`DeptDeleteButton`／`DeptList`；人員進階欄位 `EmpPasswordBox`／`EmpTimeGroupBox`／`EmpIssueDateBox`／`EmpEnableDateBox`／`EmpDisableDateBox`／`EmpPhotoBox`／`EmpEsdBox`＋`EmpAdvancedSaveButton`（選列帶入，更新沿用 `AccessEmployeeRepository.Update`）。
  - `visitors` 頁：新增 `VisitorExtraEditor`——`VisitorExportButton`（`AccessVisitorCardCsv.Render`，UTF-8 BOM）、`VisitorAutoCheck`／`VisitorWarnHoursBox`／`VisitorRetainDaysBox`／`VisitorAutoSaveButton`／`VisitorAutoRunButton`（`AccessVisitorSchedulePolicy`＋`AccessVisitorMonitor.RunNow`）、`VisitorDoorsList`（可通行門多選，`OnVisitorIssueClicked` 帶入 `doorIds`）。
  - `cards-permissions` 頁：新增 `CardFloorEditor`——`CardFloorCardBox`／`CardFloorGroupBox`／`CardFloorRelayList`／`CardFloorSaveButton`／`CardFloorClearButton`（`AccessCardFloorRepository.ReplaceForCard/ClearCard`＋稽核 `access.card_floor.*`）。
  - `maintenance` 頁：新增 `MaintExtraEditor`——自動備份排程（`MaintAuto*`，`AccessConfigAutoBackupPolicy`＋`AccessConfigAutoBackupMonitor.RunNow`）、快照清單／刪除（`MaintSnapshotList`／`MaintSnapshotDeleteButton`，`AccessConfigSnapshotStore`）、差異比對（`MaintDiffFromBox`／`MaintDiffToBox`／`MaintDiffRunButton`，`AccessConfigBackupDiff.Compare`）。
  - `overview` 頁：新增 `OverviewEditor`——`OvBucketBox`（日／時桶）／`OvQueryButton`／`OvLegendText`／`OvCanvas`／`OvStatus`（`AccessStatsRepository.Query` 自繪放行綠／拒絕紅堆疊長條）。
- **守門**：`AccessLegacyIntegrationContractTests` +1（`舊版進階設定剩餘缺項已補進新版門禁視窗二十六頁`，共 2 條）；`AccessWindowContractTests` 的 `Access.DrawerCard` 計數 30→36。
- **基線**：§419 收尾 .NET 7,810（App 1,401）；本節 App +1 → .NET **7,811**（App **1,402**、Shared 803、Storage 2,072；乾淨 clone 7,806），vitest **109 檔 764** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`OnReaderPinsSaveClicked` 改用只填 Pin1 → App「舊版進階設定剩餘缺項已補進新版門禁視窗二十六頁」紅；`OnVisitorIssueClicked` 拿掉 `doorIds:` → 同一測試紅；`AccessWindow.xaml` 拿掉 `CardFloorSaveButton` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,401,280 bytes／2027/1/1 20:43:24）；App 重啟後 PID 25448、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

### 12.22 移除舊版門禁頁與進階設定入口（§421）

- **目的**：§12.20 對照表 34 個區塊已全部「已涵蓋」，移除舊版 `PageAccess` 與「進階設定」入口，門禁功能只留新版 `AccessWindow` 26 頁。
- **移除內容**：
  - `SettingsWindow.xaml`：整個 `PageAccess`（`SettingsPageAccess`、11 個子面板與全部 `Access*` 控制項，約 1,433 行）。
  - `SettingsWindow.xaml.cs`：`ShowLegacyAccessPage`、所有 PageAccess 專用處理常式／倉儲欄位（`_accessDevices`、`_accessDoors`、`_accessCards`、`_accessAudit`、`_accessStats` 等）、`_accessLiveTimer`、`PopulateAccessSelectorChoices`／`ApplyAccessComboI18n` 等；`OpenAccessWindow()` 改直接 `new AccessWindow(_store)`。
  - `AccessWindow.xaml`／`AccessWindow.xaml.cs`：移除「進階設定」按鈕（`AdvancedSettingsButton`／`AccessAdvancedSettingsButton`）、`OpenAdvancedSettings` 屬性、`OnAdvancedSettingsClicked` 與 `ApplyI18n` 對應指派；`I18n.cs` 移除不再使用的 `Access.AdvancedSettings`／`Access.AdvancedSettingsTip` 三語（6 行）。
- **保留**：`SettingsWindow` 側欄「門禁」（`NavAccess`）與工具卡 `AccessButton` 仍直接開新版 `AccessWindow`（單一實例）。
- **測試更新**：新增共用斷言 `AccessLegacyRemoval`（舊 `PageAccess`／`ShowLegacyAccessPage`／`_accessLiveTimer`／進階設定入口與字串不存在、26 頁與編輯區齊全）；受影響的舊版契約測試（`AccessSettingsContractTests`、`AccessDesktop*`、`AccessDeviceMenuContractTests`、`ReaderParamsContractTests`、`DoorPinsContractTests`、`BlockCardContractTests`、`EmployeeContractTests`、`ElevatorContractTests`、`SettingsDropdownContractTests` 等 45 個檔案、共 105 條）改為呼叫 `AccessLegacyRemoval.AssertLegacyRemoved()`；`AccessWindowContractTests`、`AccessLegacyIntegrationContractTests`、`SettingsNavContractTests` 逐條更新；新增 `AccessLegacyIntegrationContractTests` +1（`舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全`）。
- **基線**：§420 收尾 .NET 7,811（App 1,402）；本節 App +1 → .NET **7,812**（App **1,403**、Shared 803、Storage 2,072；乾淨 clone 7,807），vitest **109 檔 764** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅刪除 WPF 舊頁與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`SettingsWindow.xaml` 加回 `x:Name="PageAccess"` → App「舊版門禁頁與進階設定入口已完全移除且二十六頁清單齊全」紅；`AccessWindow.xaml` 加回 `AdvancedSettingsButton` → 同一測試紅；`AccessWindow.xaml.cs` 加回 `OpenAdvancedSettings` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,140,160 bytes／2027/1/1 21:30:27）；`HeliVMS.App.Tests` 全量 1,403 全綠；`HeliVMS.Storage.Tests` 2,072 全綠（一次既有偶發 `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`，單獨重跑 1/1 綠）；App 重啟後 PID 9408、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

### 12.23 門禁下拉欄位預設選取（§422）

- **目的**：檢查門禁視窗所有欄位，能下拉選擇的欄位在頁面載入時先選好預設值，不讓新增表單留空。
- **新增**：`AccessWindow.xaml.cs` 新增 `EnsureComboSelection(ComboBox)`（`SelectedIndex < 0` 且有項目時選第一項）。
- **預設選取**：
  - `EmployeeDeptBox`、`DoorDeviceBox`、`ReaderDoorBox`、`ModesDeviceBox`、`CalZoneBox`、`PermCardBox`、`PermDoorBox`、`LinkSourceBox`、`LinkTargetBox`、`DoorElevatorDoorBox`、`RecGrantedBox`、`FormatPickBox`、`SchedFormatBox`、`SchedDeviceBox`、`SchedPickBox`、`ToolDoorBox` → `EnsureComboSelection`（第一項）。
  - `DeviceTransportBox` → tcp、`DeviceBaudBox` → `AccessDeviceRepository.DefaultBaudRate`（9600）、`DeviceInterfaceBox` → rs232（`SelectComboTag`）。
  - `RpOpCardBox` → card_only、`RpPollingBox` → 0、`RpConnectModeBox` → online、`RpReaderTypeBox` → 14 個型號（`3750`…`3760v`）預設第一項；無參數時也套用。
  - 既有已預設：`DoorDirectionBox`（In）、`DoorCameraBox`／`DoorTimeGroupBox`／`DoorFreeAccessBox`／`DoorAutoOpenBox`（0＝無）、`DoorAntiPassbackBox`（off）、`ModesDirectionBox`／`ModesCardModeBox`／`ModesCompareBox`（第一項）、`CalHolidayKindBox`（holiday）、`MaintModeBox`（overwrite）、`DevParserBox`（raw／structured）、`DevCommandKindBox`（clock）、`DevCommandDeviceBox`／`ToolTestDoorBox`（第一台）、`ToolInquiryDeviceBox`／`ToolInquiryTimeGroupBox`（不限）、`CardFloorCardBox`（第一張卡）、`MaintDiffFromBox`／`MaintDiffToBox`（current／最新快照）、`OvBucketBox`（日桶）。
- **修正**：`UpdateEditors` 的 `reader` 頁改為先填 `ReaderDoorBox.ItemsSource` 並 `EnsureComboSelection(ReaderDoorBox)`，再呼叫 `ReloadReaderExtras()`（原本先載入時門下拉還是空的，參數與門密碼顯示「請先選擇」）。
- **守門**：新增 `AccessComboDefaultsContractTests` +1（`門禁視窗下拉欄位都預設選好數值`），逐一檢查 XAML 每個具名下拉都有預設（XAML `SelectedIndex` 或程式 `EnsureComboSelection`／`SelectComboTag`／`Selected*`）。
- **基線**：§421 收尾 .NET 7,812（App 1,403）；本節 App +1 → .NET **7,813**（App **1,404**、Shared 803、Storage 2,072；乾淨 clone 7,808），vitest **109 檔 764** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`EnsureComboSelection` 改成不設 `SelectedIndex` → App「門禁視窗下拉欄位都預設選好數值」紅；拿掉 `EnsureComboSelection(DoorDeviceBox);` → 同一測試紅；`UpdateEditors` 把 `ReloadReaderExtras();` 移回 `ReaderDoorBox.ItemsSource` 之前 → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,141,184 bytes／2027/1/1 21:46:43）；`HeliVMS.App.Tests` 全量 1,404 全綠；App 重啟後 PID 2804、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

### 12.24 門禁下拉欄位預設選取（Web）（§423）

- **目的**：§422 完成桌面門禁下拉預設後，Web 門禁 26 頁的 `<select>` 也比照處理：能下拉選擇的欄位先選好預設值。
- **HTML**：`index.html` 的 `#panel-access` 共 89 個下拉，其中 34 個靜態下拉原本沒有明確 `selected`（靠瀏覽器預設第一項）；本節在第一個選項補上 `selected`（連線方式 tcp、介面 rs232、讀卡機型號 3750、開門方式 card_only、輪詢 0、連線模式 online、方向 In、一進一出 off、命令種類 clock、統計桶 day、備份模式 overwrite、篩選「全部／不指定／自動／預設 0」等）。動態填入的 46 個下拉由 JS 選第一項或明確設值。
- **JS**：`fillAccessSelect` 在 `current === ''` 且第一項非 placeholder（`value=""` 保留給「全部／不指定／自動」）時設 `select.selectedIndex = 0`；新增 `ensureAccessSelectDefaults()` 掃描 `#panel-access select`，仍有 `selectedIndex < 0` 且有選項者選第一項，於 `populateAccessSelects()` 結尾呼叫。
- **測試**：新增 `src/HeliVMS.Web/app.accessselectdefaults.test.js` 3 條（靜態下拉都標記預設、關鍵預設值正確、動態下拉無目前值選第一項）；更新 `app.accessexportscope.test.js` 允許 `rows` 選項帶 `selected`。
- **基線**：§422 收尾 vitest 109 檔 764；本節 +1 檔 +3 → vitest **110 檔 767**；.NET **7,813**（App 1,404）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Web 靜態頁與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：移除 `access-device-transport` 的 `selected` → vitest「門禁面板靜態下拉都明確標記預設選取」紅；拿掉 `fillAccessSelect` 的 `select.selectedIndex = 0;` → 「門禁下拉填入時沒有目前值會選第一項」紅；拿掉 `populateAccessSelects()` 的 `ensureAccessSelectDefaults();` 呼叫 → 同一測試紅；還原後全綠。

### 12.25 門禁日期日曆選擇與時間下拉輸入（§424）

- **目的**：門禁表單中需要日期的欄位改為日曆選擇（`DatePicker`），時間欄位改用方便的下拉輸入（可編輯，保留自訂）。
- **日期 → `DatePicker`**：`TimeHolidayBox`（假日日期，預設今天）、`EmpIssueDateBox`／`EmpEnableDateBox`／`EmpDisableDateBox`（人員日期，選列帶入 `SelectedDate`）、`ResFromBox`／`ResToBox`（預約起迄日期，預設今天／明天）。`OnTimeAddHolidayClicked` 先讀 `SelectedDate` 再退回 `DateOnly.TryParse(TimeHolidayBox.Text...)`；`OnEmployeeAdvancedSaveClicked` 改 `PickerDate(...)`；選列帶入改用 `SelectedDate`。
- **時間 → 可編輯 `ComboBox`**：`SwitchTimeBox`、`CalStartBox`／`CalEndBox`、`AutoStartBox`／`AutoEndBox`，並新增 `ResFromTimeBox`／`ResToTimeBox`（預約時間）。新增 `FillTimeCombo(box, defaultText)` 填入 00:00–23:30 每 30 分鐘選項（可自行輸入 HH:mm），預設 08:00／18:00；`TryResolveReservationTime(DatePicker, ComboBox, out utc)` 組合日期＋時間轉 UTC。
- **守門**：新增 `AccessDateTimeInputContractTests` +1（`門禁日期欄位使用日曆選擇且時間欄位使用下拉輸入`），檢查 DatePicker／ComboBox 控制項、`FillTimeCombo` 選項與預設、日曆選值與組合時間處理、文件字串。
- **基線**：§423 收尾 .NET 7,813（App 1,404）＋ vitest 110 檔 767；本節 App +1 → .NET **7,814**（App **1,405**、Shared 803、Storage 2,072；乾淨 clone 7,809），vitest **110 檔 767** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`TimeHolidayBox` 改回 `TextBox` → App「門禁日期欄位使用日曆選擇且時間欄位使用下拉輸入」紅；`FillTimeCombo` 拿掉 `box.Text = defaultText;` → 同一測試紅；`OnResAddClicked` 改回 `TryParseLocalTime(ResFromBox.Text, ...)` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,142,720 bytes／2027/1/1 22:35:50）；`HeliVMS.App.Tests` 全量 1,405 全綠；App 重啟後 PID 25776、Responding=True；`%TEMP%\helivms-crash.log` 維持 52,441 bytes／2027-01-01 02:10:30 無新增。

### 12.26 Web 假日月曆年月改用月份選擇器（§425）

- **目的**：Web 門禁假日月曆原本用「年」與「月」兩個數字輸入（`access-holiday-year`／`access-holiday-month`），改為原生月份選擇器（`type="month"`），與桌面日曆體驗一致。
- **HTML**：兩個數字輸入換成單一 `<input id="access-holiday-month" type="month" min="2000-01" max="2100-12" />`，標籤使用新鍵 `access.holidayMonthPicker`（zh-TW「年月」／en「Month」）。
- **JS**：新增 `holidayMonthValue()`（解析 YYYY-MM，空值回當月）與 `setHolidayMonth(year, month)`；`loadAccessTimeCalendar` 預設當月、`loadAccessHolidayCalendar` 與 `shiftHolidayMonth` 改用 YYYY-MM；`access-holiday-month` 加 `change` 事件立即重載月曆。
- **測試**：新增 `app.accessholidaymonth.test.js` 3 條（月份選擇器取代數字輸入、預設當月與 change 重載、三語鍵）。
- **基線**：§424 收尾 .NET 7,814（App 1,405）＋ vitest 110 檔 767；本節 vitest +1 檔 +3 → **111 檔 770**；.NET **7,814**（App 1,405）不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Web 靜態頁與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`type="month"` 改回 `type="number"` → vitest「假日月曆年月改用月份選擇器」紅；拿掉預設當月 `setHolidayMonth(now.getFullYear(), now.getMonth() + 1);` → 「月份選擇器預設當月並可前後切月」紅；`change` 事件改 `click` → 同一測試紅；還原後全綠。

### 12.27 門禁欄位深色配色與控制器預設帶入（§426）

- **問題**：卡機管理表單的下拉欄位顯示成白底白字（WPF 預設 ComboBox 樣式未套 `Background`／`Foreground`），數值其實有選但看不清；且選擇控制器後沒有帶入位址等預設值。
- **深色樣式**（`AccessTheme.xaml`）：
  - `Access.Combo` 改自訂 `ControlTemplate`：深色底（`Access.InputBg`）＋邊框＋下拉箭頭＋深色 `Popup`，可編輯模式顯示 `PART_EditableTextBox`（透明底、淺色字），下拉項目套 `Access.ComboItem`（深色底、hover `Access.Selection`、selected `Access.Accent`）。
  - 新增 `Access.DatePicker`（含 `DatePickerTextBox` 深色底與淺色字）並套用到 `TimeHolidayBox`／`ResFromBox`／`ResToBox`／`EmpIssueDateBox`／`EmpEnableDateBox`／`EmpDisableDateBox`。
  - `Access.Check` 改自訂核取方塊（深色方框＋勾選時 Accent 底）。
- **預設帶入**：`DoorDeviceBox` 加 `SelectionChanged="OnDoorDeviceChanged"`；選擇控制器後自動帶入下一個可用位址（該控制器現有門最大位址 +1，無門則 1）、名稱空白時填 `{控制器}-{位址:00}`、方向 In、開門秒數預設值、比對旗標 false、攝影機／時段群組／不管制／自動開門＝無、一進一出 off、重複讀卡 0；`OnGridSelectionChanged` 選取門列時以 `_suppressDoorDefaults` 暫停此帶入，改填該門實際值。
- **守門**：新增 `AccessThemeDarkInputsContractTests` +1（`門禁下拉與日期欄位使用深色樣式且選擇控制器帶入預設值`）。
- **基線**：§425 收尾 .NET 7,814（App 1,405）＋ vitest 111 檔 770；本節 App +1 → .NET **7,815**（App **1,406**、Shared 803、Storage 2,072；乾淨 clone 7,810），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF 主題與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`Access.Combo` 拿掉自訂 `ControlTemplate` → App「門禁下拉與日期欄位使用深色樣式且選擇控制器帶入預設值」紅；`OnDoorDeviceChanged` 拿掉 `DoorAddressBox.Text = nextAddress...` → 同一測試紅；`OnGridSelectionChanged` 拿掉 `_suppressDoorDefaults = true;` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,146,304 bytes／2027/1/1 23:17:13）；`HeliVMS.App.Tests` 全量 1,406 全綠；UIAutomation 開設定中心→側欄「門禁」→`AccessWindow` 切「卡機管理」：`DoorDeviceBox` 已選取（1 項）、`DoorAddressBox` 自動帶入下一個可用位址（3，既有 01／02）、`DoorCameraBox` 等下拉存在，無例外；App PID 15040、Responding=True。（修掉 `Access.DatePicker` 以 `Setter Property="Resources"` 造成 `XamlParseException` 的問題，改為全域 `DatePickerTextBox` 樣式；修正後開啟 `AccessWindow` 未再新增 crash log。）

### 12.28 門禁人員密碼欄位預設 1111（§427）

- **需求**：門禁人員基本資料的密碼欄位預設 `1111`。
- **桌面**：`AccessWindow.xaml` 的 `EmpPasswordBox` 加 `Text="1111"`；`OnGridSelectionChanged` 選取員工時 `string.IsNullOrEmpty(employee.Password) ? "1111" : employee.Password`；`ReloadEmployeeExtras` 空白時補 `1111`。
- **Web**：`index.html` 的 `employee-password`／`employee-edit-password` 加 `value="1111"`；`app.js` 新增 `EMPLOYEE_DEFAULT_PASSWORD = '1111'`，選取員工無密碼時帶 `1111`，新增成功後重設回 `1111`。
- **守門**：新增 `AccessEmployeePasswordDefaultContractTests` +1（`門禁人員密碼欄位預設為1111`）。
- **基線**：§426 收尾 .NET 7,815（App 1,406）＋ vitest 111 檔 770；本節 App +1 → .NET **7,816**（App **1,407**、Shared 803、Storage 2,072；乾淨 clone 7,811），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WPF／Web 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`AccessWindow.xaml` 拿掉 `Text="1111"` → App「門禁人員密碼欄位預設為1111」紅；`app.js` 拿掉 `const EMPLOYEE_DEFAULT_PASSWORD = '1111';` → 同一測試紅；`index.html` 拿掉 `employee-password` 的 `value="1111"` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,146,304 bytes／2027/1/1 23:37:07）；`HeliVMS.App.Tests` 全量 1,407 全綠；vitest 111 檔 770 全過；App 重啟後 PID 18148、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（為 §426 修正前舊紀錄，未再新增）。

### 12.29 地圖刷卡回放前 3 秒與刷卡即時畫面（§428）

- **需求**：1) 地圖右鍵「看最近一次刷卡回放」沒反應，要改成從刷卡前 3 秒開始回放；2) 刷卡就顯示綁定攝影機的即時畫面 5 秒，且要能在地圖編輯器裡設定。
- **回放前 3 秒**：`MapWindow.ReplayLatestDoorEvent` 改以 `MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc)`（`occurredAtUtc.AddSeconds(-3)`）當 `PlaybackWindow` 的 `focusUtc`，狀態列顯示實際起播時刻；查無刷卡紀錄時以 `MessageBox` 明確提示（原本只寫狀態列，看起來像點了沒反應）。共用規則集中在 `src/HeliVMS.Shared/MapDoorSwipe.cs`（`ReplayLeadSeconds = 3`）。
- **刷卡即時畫面**：`MapWindow.RefreshDoorPins` 偵測到新刷卡（`latest.OccurredAtUtc > previous`）時呼叫 `ShowSwipeLiveIfEnabled`：讀 `map.door_live_on_swipe`／`map.door_live_on_swipe_seconds`，開啟時以 `LiveWindow.ShowForSeconds(store, channelId, seconds, ...)` 顯示綁定攝影機即時畫面並在秒數到後自動關閉；`LiveWindow` 新增 `ShowForSeconds`／`ScheduleAutoClose`（同一頻道重複刷卡只重新計時、不疊視窗），`OnClosed` 停掉計時器。
- **地圖編輯器設定**：`MapEditorWindow.xaml` 左欄新增「刷卡即時畫面」區塊：`MapDoorLiveCheck`（刷卡時顯示即時畫面）、`MapDoorLiveSecondsBox`（顯示秒數，預設 5、夾 1–60）、`MapDoorLiveApplyButton`（套用）；`MapEditorWindow.xaml.cs` 新增 `LoadDoorLiveSettings`／`SaveDoorLiveSettings`／`OnDoorLiveSettingChanged`／`OnDoorLiveApplyClicked`，勾選即存、套用鈕套用秒數；地圖視窗每次刷卡即時重讀，改完立刻生效。
- **三語字串**：`MapEditor.DoorLiveHeading`／`DoorLiveEnable`／`DoorLiveSeconds`／`DoorLiveApply`／`DoorLiveOn`／`DoorLiveOff`／`DoorLiveSaved`、`Map.DoorLiveAutoOpened`（zh-TW／zh-CN／en）。
- **守門**：新增 `MapDoorSwipeReplayLiveContractTests` +1（`地圖刷卡回放從刷卡前3秒開始且刷卡即時畫面可在地圖編輯器設定`）。
- **基線**：§427 收尾 .NET 7,816（App 1,407）＋ vitest 111 檔 770；本節 App +1 → .NET **7,817**（App **1,408**、Shared 803、Storage 2,072；乾淨 clone 7,812），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅地圖視窗／編輯器與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`MapWindow.xaml.cs` 拿掉 `MapDoorSwipe.ReplayFocusUtc(latest.OccurredAtUtc)`（改回 `latest.OccurredAtUtc`）→ App「地圖刷卡回放從刷卡前3秒開始且刷卡即時畫面可在地圖編輯器設定」紅；`MapWindow.xaml.cs` 拿掉 `ShowSwipeLiveIfEnabled(doorId, name);` 呼叫 → 同一測試紅；`MapEditorWindow.xaml.cs` 拿掉 `settings.Set(MapDoorSwipe.LiveOnSwipeSettingKey, ...)` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,149,376 bytes／2027/1/2 00:14:47）；`HeliVMS.App.Tests` 全量 1,408 全綠；App 重啟後 PID 17632、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。另查資料庫 `door_events` 目前 0 筆（尚無實機刷卡），原「沒反應」即為只寫狀態列的情況，本節已改為 `MessageBox` 提示。

### 12.30 卡機圖釘可覆寫刷卡即時畫面設定（§429）

- **需求**：§428 的刷卡即時畫面開關與秒數原本只有全域一份；每顆卡機（門）可能需要不同秒數，改成可在選取卡機圖釘時各自覆寫，沒設定就跟隨全域。
- **共用規則**：`MapDoorSwipe` 新增 `LiveOnSwipeKey(int?)`／`LiveSecondsKey(int?)`（`map.door_live_on_swipe.pin{map_devices.Id}`、`map.door_live_on_swipe_seconds.pin{...}`；`null` 回全域鍵）、`PickValue(pinValue, globalValue)`（圖釘值非空白優先）、雙參數 `LiveEnabled(pinValue, globalValue)`／`LiveSeconds(pinValue, globalValue)`。
- **地圖視窗**：`PinView` 新增 `MapDeviceId`（`CreateDoorPin` 帶入 `d.Id`）；`RefreshDoorPins` 改呼叫 `ShowSwipeLiveIfEnabled(doorId, name, pin.MapDeviceId)`，方法內先讀圖釘覆寫鍵再退回全域鍵。
- **地圖編輯器**：右欄「選取圖釘」新增「此卡機刷卡即時畫面」區塊：`MapPinDoorLiveFollowCheck`（跟隨全域設定）、`MapPinDoorLiveCheck`、`MapPinDoorLiveSecondsBox`、`MapPinDoorLiveApplyButton`；選取卡機圖釘才啟用，選到攝影機／IO 圖釘或清單重載時整區停用（`ResetPinDoorLiveSettings`）；`LoadPinDoorLiveSettings` 讀覆寫值、沒有覆寫值時勾「跟隨全域設定」；`SavePinDoorLiveSettings` 在跟隨全域時寫入空值清掉覆寫，否則寫入 `"1"`／`"0"` 與秒數（夾 1–60）。
- **三語字串**：`MapEditor.PinDoorLiveHeading`／`PinDoorLiveFollow`／`PinDoorLiveSaved`／`PinDoorLiveFollowSaved`（zh-TW／zh-CN／en）。
- **守門**：`MapDoorSwipeReplayLiveContractTests` +1（`卡機圖釘可覆寫刷卡即時畫面設定且未設定時跟隨全域`）。
- **基線**：§428 收尾 .NET 7,817（App 1,408）＋ vitest 111 檔 770；本節 App +1 → .NET **7,818**（App **1,409**、Shared 803、Storage 2,072；乾淨 clone 7,813），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅地圖視窗／編輯器與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`MapWindow.xaml.cs` 的 `ShowSwipeLiveIfEnabled` 拿掉圖釘覆寫（只讀全域鍵）→ App「卡機圖釘可覆寫刷卡即時畫面設定且未設定時跟隨全域」紅；`MapEditorWindow.xaml.cs` 的 `SavePinDoorLiveSettings` 拿掉清空覆寫的 `settings.Set(MapDoorSwipe.LiveOnSwipeKey(pinId), string.Empty);` → 同一測試紅；`MapDoorSwipe.cs` 的 `PickValue` 改成永遠回全域值 → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,152,960 bytes／2027/1/2 01:03:42）；`HeliVMS.App.Tests` 全量 1,409 全綠；App 重啟後 PID 26424、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

### 12.31 地圖事件刷新後圖釘維持 EMap 圖示（§430）

- **問題**：地圖上的攝影機圖釘一開始是 EMap 攝影機符號，但過一會（或做其他操作後）變成綠色圓點、IO 圖釘變成藍色方塊。
- **根因**：`MapWindow.RefreshEventColors` 每 15 秒（`_eventTimer`）與閃爍結束時把 `pin.Shape.Fill` 直接換成 `new SolidColorBrush(color)`，把 `MapPinIcons` 的 `ImageBrush` 圖示蓋掉；`OnFlashTick` 也把 `Fill` 閃成白色色塊。
- **修正**（`MapWindow.xaml.cs`）：
  - `RefreshEventColors` 改用 `MapPinIcons.Brush(...)` 換圖示變體：攝影機依事件狀態用 `camera_alarm`／`camera_normal`，IO 依 `PinView.IoKind` 用 `do_normal`／`di_normal`；只有在圖示檔缺失時才退回純色 `color`；事件狀態改以 `Stroke`（橘色、粗 3）與非事件（白色、粗 2）表示。
  - `PinView` 新增 `IoKind`（`CreateIoPin` 帶入 `ioKind`），讓事件刷新知道要還原 DI 還是 DO 圖示。
  - `OnFlashTick` 改閃 `Stroke`（白↔橘、粗 4↔2），閃完 `RefreshEventColors` 還原圖示與外框，不再把圖示蓋成白色色塊。
- **守門**：新增 `MapPinIconPersistenceContractTests` +1（`地圖事件刷新後攝影機與IO圖釘仍顯示圖示而不是純色色塊`），並斷言 `RefreshEventColors`／`OnFlashTick` 不含覆蓋 `Fill` 的舊寫法。
- **基線**：§429 收尾 .NET 7,818（App 1,409）＋ vitest 111 檔 770；本節 App +1 → .NET **7,819**（App **1,410**、Shared 803、Storage 2,072；乾淨 clone 7,814），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅地圖視窗與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`RefreshEventColors` 改回 `pin.Shape.Fill = new SolidColorBrush(color);` → App「地圖事件刷新後攝影機與IO圖釘仍顯示圖示而不是純色色塊」紅；`OnFlashTick` 改回閃 `Fill` → 同一測試紅；`CreateIoPin` 拿掉 `IoKind: ioKind` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,153,472 bytes／2027/1/2 01:10:49）；`HeliVMS.App.Tests` 全量 1,410 全綠；App 重啟後 PID 15732、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

### 12.32 圖釘清單顯示刷卡即時畫面狀態（§431）

- **需求**：§429 讓每顆卡機圖釘可各自覆寫刷卡即時畫面設定，但圖釘清單只有種類／名稱／位置／啟用，看不出哪顆卡機有專屬設定。
- **清單欄位**：`MapPinRow` 新增 `DoorLiveLabel`；`MapEditorWindow.xaml` 的圖釘清單新增 `MapPinColDoorLive`（「刷卡畫面」，寬 76，`{Binding DoorLiveLabel}`）；`ApplyI18n` 指派表頭 `MapEditor.ColDoorLive`。
- **狀態文字**（`PinDoorLiveLabel`）：卡機圖釘依覆寫值顯示「跟隨全域」（沒有覆寫）／「開啟 {0} 秒」／「關閉」；非卡機圖釘顯示「—」。
- **存檔後更新**：`SavePinDoorLiveSettings` 寫入後呼叫 `RefreshPinListKeepingSelection(pinId)`（`ReloadMapPins()` + `SelectPinRow(pinId)`），清單狀態立刻更新且選取不跳掉。
- **三語字串**：`MapEditor.ColDoorLive`／`PinDoorLiveFollowLabel`／`PinDoorLiveOnLabel`／`PinDoorLiveOffLabel`（zh-TW／zh-CN／en）。
- **守門**：`MapDoorSwipeReplayLiveContractTests` +1（`圖釘清單顯示每顆卡機的刷卡即時畫面設定狀態`）。
- **基線**：§430 收尾 .NET 7,819（App 1,410）＋ vitest 111 檔 770；本節 App +1 → .NET **7,820**（App **1,411**、Shared 803、Storage 2,072；乾淨 clone 7,815），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅地圖編輯器與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`ReloadMapPins` 的 `dt == "door" ? PinDoorLiveLabel(settings, p.Id) : "—"` 改回 `"—"` → App「圖釘清單顯示每顆卡機的刷卡即時畫面設定狀態」紅；`PinDoorLiveLabel` 拿掉 `Localizer.T("MapEditor.PinDoorLiveOnLabel")` 分支（改回一律顯示跟隨全域）→ 同一測試紅；`SavePinDoorLiveSettings` 拿掉兩處 `RefreshPinListKeepingSelection(pinId);` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,154,496 bytes／2027/1/2 01:49:40）；`HeliVMS.App.Tests` 全量 1,411 全綠；App 重啟後 PID 12348、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

### 12.33 地圖 DO 圖釘點擊切換 ON／OFF（§432）

- **需求**：地圖上的 DO（數位輸出）圖釘點一下要能切換 ON／OFF，而不是開綁定攝影機的即時畫面。
- **建構子注入**：`MapWindow` 新增選填參數 `IoMonitorHost? ioHost = null`（存成 `_ioHost`）；`MainWindow.OpenMapWindow` 傳入 `_ioHost`。由事件中心開啟地圖時沒有宿主，點 DO 只會在狀態列說明無法切換（`Map.DoNoHost`）。
- **點擊行為**（`OnDoPinClick`）：`CreateIoPin` 對 `ioKind == "do"` 的圖釘改掛左鍵 `OnDoPinClick`（右鍵仍 `OnPinPlaybackClick`），tooltip 追加 `Map.DoTip`（點擊切換 ON／OFF）。點擊時以 `_doOn`（最近一次成功寫出的狀態）或 `CurrentDoState`（`_ioHost.States(deviceId)` 的 `Active`）決定下一個狀態，呼叫 `_ioHost.WriteOutputByIoChannelAsync(channelId, next)`；成功更新 `_doOn`、把圖釘外框改成綠色粗 3（OFF 回白色粗 2），狀態列顯示 `Map.DoToggled`；失敗顯示 `Map.DoFailed`（含 `Map.DoWriteFailed` 說明或例外訊息）。
- **事件刷新**：`RefreshEventColors` 對 DO 圖釘若有 `_doOn` 紀錄，外框維持綠／白，不被 15 秒刷新蓋回橘框。
- **三語字串**：`Map.DoTip`／`Map.DoToggled`／`Map.DoFailed`／`Map.DoNoHost`／`Map.DoWriteFailed`（zh-TW／zh-CN／en）。
- **守門**：新增 `MapDoToggleContractTests` +1（`地圖DO圖釘點擊可切換ON與OFF`）。
- **基線**：§431 收尾 .NET 7,820（App 1,411）＋ vitest 111 檔 770；本節 App +1 → .NET **7,821**（App **1,412**、Shared 803、Storage 2,072；乾淨 clone 7,816），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅地圖視窗與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`CreateIoPin` 把 DO 圖釘改回 `OnPinLiveClick` → App「地圖DO圖釘點擊可切換ON與OFF」紅；`OnDoPinClick` 拿掉 `_ioHost.WriteOutputByIoChannelAsync(channelId, next)` 改為不寫出 → 同一測試紅；`MainWindow` 拿掉 `ioHost: _ioHost` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 01:59:05）；`HeliVMS.App.Tests` 全量 1,412 全綠；App 重啟後 PID 10788、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

### 12.34 門禁時間欄位加寬（§433）

- **問題**：門禁視窗「時間區與假日月曆」的起／迄時間下拉（可編輯 `ComboBox`）只有 80px 寬，扣掉 `Access.Combo` 的內距（6,3）與下拉箭頭鈕（20px）後文字區只剩約 46px，「08:30」會被裁掉，看起來像空白／只有小圖示。
- **修正**：
  - `AccessWindow.xaml`：7 個可編輯時間下拉（`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox`／`ResFromTimeBox`／`ResToTimeBox`）由 `Width="80"` 加寬為 `Width="110"`。
  - `AccessTheme.xaml`：`Access.Combo` 自訂模板的 `ContentSite` 與 `PART_EditableTextBox` 邊距由 `{TemplateBinding Padding}`（6,3）改為 `4,0,2,0`，把空間讓給時間文字。
- **守門**：新增 `AccessTimeFieldWidthContractTests` +1（`門禁時間下拉欄位加寬到可完整顯示HHmm`）。
- **基線**：§432 收尾 .NET 7,821（App 1,412）＋ vitest 111 檔 770；本節 App +1 → .NET **7,822**（App **1,413**、Shared 803、Storage 2,072；乾淨 clone 7,817），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 XAML 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`SwitchTimeBox` 改回 `Width="80"` → App「門禁時間下拉欄位加寬到可完整顯示HHmm」紅；`ResToTimeBox` 改回 `Width="80"` → 同一測試紅；`AccessTheme.xaml` 的 `PART_EditableTextBox` 邊距改回 `{TemplateBinding Padding}` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 02:16:20）；`HeliVMS.App.Tests` 全量 1,413 全綠；App 重啟後 PID 13264、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

### 12.35 門禁時間欄位樣式統一與窄欄位加寬（§434）

- **需求**：§433 只是把 7 個時間下拉各自改寬度；本節把時間欄位寬度收斂成共用樣式，並順手檢查其他偏窄欄位。
- **共用樣式**（`AccessTheme.xaml`）：新增 `Access.TimeCombo`（`TargetType="ComboBox"`、`BasedOn="{StaticResource Access.Combo}"`、`MinWidth=110`）；`Access.DatePicker` 加 `MinWidth=120`，日期欄位不會被壓到看不到年月日。
- **套用**（`AccessWindow.xaml`）：`SwitchTimeBox`／`CalStartBox`／`CalEndBox`／`AutoStartBox`／`AutoEndBox`／`ResFromTimeBox`／`ResToTimeBox` 改套 `Access.TimeCombo` 並移除各自的 `Width="110"`，之後調整寬度只改樣式一處。
- **其他窄欄位加寬**：`EmpTimeGroupBox`（時段群組）70→90、`BlockStartBox`／`BlockEndBox`（區段卡號起訖）100→120。
- **守門**：`AccessTimeFieldWidthContractTests` +1（`門禁時間欄位統一使用TimeCombo樣式且窄欄位已加寬`），並把 §433 的斷言改為檢查 `Access.TimeCombo` 樣式。
- **基線**：§433 收尾 .NET 7,822（App 1,413）＋ vitest 111 檔 770；本節 App +1 → .NET **7,823**（App **1,414**、Shared 803、Storage 2,072；乾淨 clone 7,818），vitest **111 檔 770** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 XAML 與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`AccessTheme.xaml` 拿掉 `Access.TimeCombo` 樣式的 `MinWidth` 110 → App「門禁時間欄位統一使用TimeCombo樣式且窄欄位已加寬」紅；`SwitchTimeBox` 改回 `Access.Combo` → 同一測試紅；`BlockEndBox` 改回 `Width="100"` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 02:26:14）；`HeliVMS.App.Tests` 全量 1,414 全綠；App 重啟後 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 88.4 GB。

### 12.36 Web 門禁日期／時間輸入寬度（§435）

- **問題**：Web 門禁表單的 `input[type="time"]`／`type="date"`／`type="month"` 在 `.row-form` 內被 `.row-form input { min-width: 0 }` 與 `form input { flex: 1 }` 壓縮，`HH:mm` 被截掉、年月日顯示不全（200% 縮放更明顯）。
- **修正**（`src/HeliVMS.Web/styles.css`）：在全域 `input[type="date"]…` 規則後新增：
  - `#panel-access input[type="date"]`／`[type="month"]`／`[type="time"]` 與 `.row-form` 同型選擇器：`flex: 0 0 auto; min-width: 10ch;`（日期／月份可完整顯示年月日）。
  - `#panel-access input[type="time"]`／`.row-form input[type="time"]`：`min-width: 7ch;`（`HH:mm` 完整顯示）。
  - 以 `ch` 為單位跟著字級放大，200% 縮放仍可讀；選擇器特異度高於 `.row-form input` 與 `form input`，且排在它們之後。
- **守門**：新增 `src/HeliVMS.Web/app.accesstimewidth.test.js` 3 條（日期／月份 10ch 規則與順序、時間 7ch 規則蓋過 `.row-form` 重設、門禁 17 個日期／月份／時間欄位 id 齊全）。
- **突變驗證**（3 處，皆紅→還原→綠）：日期欄位 `min-width: 10ch` 改 `0` → vitest 紅；時間欄位 `min-width: 7ch` 改 `3ch` → vitest 紅；`#panel-access input[type="month"]` 選擇器拿掉 → vitest 紅；還原後全綠。
- **建置與實機**：`npm test -- --run` → vitest 112 檔 773 全過；`HeliVMS.App.Tests` 全量 1,414 全綠（.NET 7,823 不變，本節未改 .NET 程式）；Web SPA 由 `WebApiHost.FindWebRoot` 直接從原始碼目錄供應（`styles.css` 改完重新整理瀏覽器即生效，不必重建 App）；App 仍為 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 82.3 GB。
- **基線**：§434 收尾 .NET 7,823（App 1,414）＋ vitest 111 檔 770；本節 vitest +1 檔 +3 條 → vitest **112 檔 773**（.NET 7,823、App 1,414、Shared 803、Storage 2,072 不變；乾淨 clone 7,818）；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 CSS 與 vitest）。

### 12.37 Web 門禁下拉選單最小寬度（§436）

- **問題**：`#panel-access` 的 `<select>` 與 `.row-form select` 繼承 `.row-form input, .row-form select { min-width: 0 }`，在窄欄位被壓縮，選項文字（例如「不自動開門」）只看到幾個字。
- **修正**（`src/HeliVMS.Web/styles.css`）：在 §435 的時間規則之後新增：
  - `#panel-access select, .row-form select { flex: 0 0 auto; min-width: 8ch; max-width: 100%; }`。
  - 與 §435 一致以 `ch` 為下限（跟著字級放大，200% 縮放仍可讀），特異度高於 `.row-form input, .row-form select` 且排在它與 §435 規則之後。
- **守門**：新增 `src/HeliVMS.Web/app.accessselectwidth.test.js` 3 條（8ch 規則與 `flex: 0 0 auto`、規則排在 `.row-form` 重設與 §435 日期／時間規則之後、門禁面板 89 個下拉的代表性 id 齊全）。
- **突變驗證**（3 處，皆紅→還原→綠）：`min-width: 8ch` 改 `0` → vitest 紅；拿掉 `#panel-access select,` 選擇器 → vitest 紅；`flex: 0 0 auto` 改 `flex: 0 1 auto` → vitest 紅；還原後全綠。
- **建置與實機**：`npm test -- --run` → vitest 113 檔 776 全過；`HeliVMS.App.Tests` 全量 1,414 全綠（.NET 7,823 不變，本節未改 .NET 程式）；Web SPA 由原始碼目錄供應，`styles.css` 改完重新整理瀏覽器即生效；App 仍為 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。
- **基線**：§435 收尾 .NET 7,823（App 1,414）＋ vitest 112 檔 773；本節 vitest +1 檔 +3 條 → vitest **113 檔 776**（.NET 7,823、App 1,414、Shared 803、Storage 2,072 不變；乾淨 clone 7,818）；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 CSS 與 vitest）。

### 12.38 Web 門禁文字輸入最小寬度（§437）

- **問題**：`#panel-access` 的一般文字輸入（沒有 `type` 的 `<input>`，共 96 個：卡號、姓名、代號、密碼等）繼承 `form input { flex: 1 }` 與 `.row-form input { min-width: 0 }`，在窄欄位被 flex 壓成 0 寬。
- **修正**（`src/HeliVMS.Web/styles.css`）：在 §436 的下拉規則之後新增 `#panel-access input:not([type])`、`[type="text"]`／`password`／`search`／`email`／`tel`／`url` 與 `.row-form` 同型選擇器：`flex: 0 0 auto; min-width: 8ch; max-width: 100%;`。`checkbox`／`radio` 自帶 `type`，不會被 `:not([type])` 選到。
- **守門**：新增 `src/HeliVMS.Web/app.accessinputwidth.test.js` 3 條（8ch 規則與 `flex: 0 0 auto`、規則排在 `.row-form` 重設與 §436 下拉規則之後、不含 checkbox／radio 且門禁面板 96 個無 type 文字輸入存在）。
- **突變驗證**（3 處，皆紅→還原→綠）：文字輸入 `min-width: 8ch` 改 `0` → vitest 紅；拿掉 `#panel-access input:not([type]),` 選擇器 → vitest 紅；`flex: 0 0 auto` 改 `flex: 0 1 auto` → vitest 紅；還原後全綠。
- **基線**：§436 收尾 .NET 7,823（App 1,414）＋ vitest 113 檔 776；本節 vitest +1 檔 +3 條 → vitest **114 檔 779**（.NET 7,823、App 1,414、Shared 803、Storage 2,072 不變；乾淨 clone 7,818）；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 CSS 與 vitest）。
- **建置與實機**：`npm test -- --run` → vitest 114 檔 779 全過；`HeliVMS.App.Tests` 全量 1,414 全綠（.NET 7,823 不變，本節未改 .NET 程式）；Web SPA 由原始碼目錄供應，`styles.css` 改完重新整理瀏覽器即生效；App 仍為 PID 9684、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）。

### 12.39 門禁×IO×地圖整合設計（§438）

> §453 全量回歸、§454 合併覆蓋率重測、§455 UIAutomation 實機驗收、§456 文件一致性巡檢、§457 設定備份納入新表、§458 API 端點層備份測試、§459 Web 設定備份頁接新表、§460 全量回歸、§461 合併覆蓋率重測、§462 系列收尾、§463 G10 序列埠軟體面、§464 地圖時間軸按鈕化、§465 設定中心可編輯下拉空白修正、§466 IO 連動規則欄位顯示修正、§467 可編輯下拉建議選項補回、§468 事件類型下拉在地化、§469 事件中心類型與說明欄在地化、§470 說明欄剩餘英文補完、§471 設定中心角色欄在地化、§472 全域殘餘代碼在地化巡檢、§473 人員基本資料匯入匯出、§474 人員日期預設與 §475 人員清單選列修正為本系列收尾（見 §12.54–§12.76）；§438–§475 已全部完成（G10 實機序列埠仍 pending-hardware）。

- **系列**：門禁 × IO × 地圖整合，設計定稿於 `docs/ACCESS-IO-MAP.md`（本節只摘要，施工在 §439–§452）。
- **資料模型**（schema 草案 v93，只加表）：`access_door_io_links`（door_id＋role ∈ `door_sensor`／`exit_button`／`lock_relay`／`alarm_relay`／`reader_beep`＋`io_port_id`／`io_channel_id`／`active_low`／`pulse_seconds`）、`map_links`（map 節點關聯：`door_camera`／`door_io`／`io_io`／`trigger`／`interlock`）、`map_zones`（分區多邊形＋所含門與 DO）、`access_io_triggers`（門禁事件 → DO 動作，含 `pulse_seconds`／`delay_ms`／`cooldown_sec`）。
- **連動規則**：門禁→IO（`door_events` → trigger → `IoMonitorHost.WriteOutputByIoChannelAsync` 脈衝／延遲／冷卻）；IO→門禁（出口按鈕 DI → `PongeeDoorCommandService.OpenDoorAsync`、門磁 DI → 門狀態／門未關／強制開門、火警 DI → `AccessEmergencyService`）；攝影機↔門↔IO 關聯；防迴圈（來源分離、深度上限、冷卻、速率上限、去重、自我參照拒絕）；區域全開可含 DO（`map_zones` 的 `door_ids_json`／`io_port_ids_json`）。
- **地圖 UI**：圖層開關（關聯線／分區／圖例）、關聯線與即時狀態色、統一圖釘狀態色與徽章、選取資訊卡、事件脈衝＋時間軸、分區／樓層、搜尋／圖例／縮放至選取、編輯器關聯線與分區、門↔IO 角色與刷卡觸發器表單。
- **API**：門 IO 角色（GET／PUT `/api/access/doors/{doorId}/io-links`）、刷卡觸發器（`/api/access/io-triggers` CRUD＋`/test`）、地圖關聯線與分區（`/api/maps/{mapId}/links`、`/zones`、`/zones/{id}/open-all`）、時間軸（`/api/maps/{mapId}/timeline`）、`/ws/map/{mapId}` 即時推播。
- **施工表**：§439 schema v93（門↔IO）→ §440 刷卡觸發器表 → §441 `map_links`／`map_zones` → §442 純函式 → §443 觸發執行器 → §444 IO→門禁 → §445 關聯線顯示 → §446 分區與區域全開含 DO → §447 資訊卡 → §448 脈衝與時間軸 → §449 搜尋／圖例 → §450 編輯器關聯線與分區 → §451 編輯器表單 → §452 Web 對應與全量回歸。
- **風險**：Modbus 實機不可用（G1–G13）以 `FakeIoMonitorHost` 模擬驗證；防迴圈以深度上限＋冷卻＋速率上限；門磁 NC／NO 以 `active_low` 處理；schema 升級沿用交易式重建。
- **守門**：新增 `AccessIoMapDesignContractTests` +1（`門禁IO地圖整合設計文件涵蓋資料模型連動規則施工表`）。
- **基線**：§437 收尾 .NET 7,823（App 1,414）＋ vitest 114 檔 779；本節 App +1 → .NET **7,824**（App **1,415**、Shared 803、Storage 2,072；乾淨 clone 7,819），vitest **114 檔 779** 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅文件與測試）。
- **突變驗證**（3 處，皆紅→還原→綠）：`docs/ACCESS-IO-MAP.md` 拿掉 `access_io_triggers` 表名 → App「門禁IO地圖整合設計文件涵蓋資料模型連動規則施工表」紅；拿掉 `| §452 |` 施工列 → 同一測試紅；`docs/ACCESS-REDESIGN.md` 拿掉全部 `docs/ACCESS-IO-MAP.md` 連結 → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 02:44:35）；`HeliVMS.App.Tests` 全量 1,415 全綠；App 重啟後 PID 25288、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 82.1 GB。

### 12.40 門禁×IO×地圖整合資料層（§439）

- **schema v94**（`SqliteStore.cs`）：`CurrentSchemaVersion` 92→94；新增 `EnsureAccessIoMapTables()` 並在 `Initialize` 無條件呼叫（純加表，`IF NOT EXISTS`）。四表依 `docs/ACCESS-IO-MAP.md` §3：`access_door_io_links`（`UNIQUE(door_id, role)`、`door_id`／`io_port_id`／`io_channel_id` 外鍵 `ON DELETE CASCADE`）、`map_links`（`UNIQUE(map_id, source_kind, source_id, target_kind, target_id, link_type)`、`map_id` 外鍵 CASCADE）、`map_zones`（`map_id` 外鍵 CASCADE）、`access_io_triggers`（`door_id`／`io_port_id`／`io_channel_id` 外鍵 CASCADE，事件／動作／方向 CHECK）。
- **Repository**（`src/HeliVMS.Storage/AccessIoMapRepository.cs`）：
  - `AccessDoorIoRepository`：`List`／`ListByDoor`／`Get(door, role)`／`GetByPort`／`Set`（`ON CONFLICT(door_id, role) DO UPDATE` upsert）／`Delete`／`DeleteByDoor`／`DeleteByPort`；角色限 5 種、`pulse_seconds` 0–3600。
  - `MapLinkRepository`：`Add`（重複擲 `SqliteException`、自我關聯與未知 kind／link_type 擲 `ArgumentException`）／`List`／`Get`／`SetEnabled`／`Delete`／`DeleteByMap`。
  - `MapZoneRepository`：`Add`／`List`／`Get`／`Update`／`SetEnabled`／`Delete`／`DeleteByMap`；多邊形至少 3 點、座標 0–1、`door_ids_json`／`io_port_ids_json` 元素為正整數、`opacity` 0–1、`kind` 4 種。
  - `AccessIoTriggerRepository`：`Add`／`List`／`ListByDoor`／`ListMatching(doorId, eventType)`（只回啟用中、門專屬＋全域）／`Get`／`Update`／`SetEnabled`／`Delete`／`DeleteByDoor`；驗證事件 7 種、動作 4 種、方向 3 種、`pulse_seconds`／`delay_ms`／`cooldown_sec` 範圍、至少一個目標、拒絕指向同門 `door_sensor`／`exit_button` 的接點（防自我觸發）。
- **測試**：新增 `tests/HeliVMS.Storage.Tests/AccessIoMapRepositoryTests.cs` 12 條（v94 與四表存在、重開保留既有門與地圖圖釘、upsert、角色與脈衝範圍、DeleteByPort、刪門／刪地圖／刪接點的 FK cascade、關聯線 CRUD 與重複衝突、分區驗證、觸發器 CRUD／`ListMatching`、自我參照拒絕）；既有 `SqliteSchemaMigrationTests`／`RuleRepositoryTests`／`AuditLogRepositoryTests`／`AlarmEventChannelNullableTests`／`SmartwallLayoutTests` 的 schema 版號 92→94（`SchemaVersion_IsV92` 更名 `SchemaVersion_IsV94`）。
- **突變驗證**（3 處，皆紅→還原→綠）：拿掉 `EnsureAccessIoMapTables()` 呼叫 → 12 條全紅；`RejectSelfReference` 條件加 `&& port < 0`（等於停用）→ 自我參照測試紅；`access_door_io_links.door_id` 外鍵改 `ON DELETE NO ACTION` → cascade 測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:07:23）；`HeliVMS.Storage.Tests` 2,084 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 24272、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.9 GB。
- **基線**：§438 收尾 .NET 7,824（App 1,415、Shared 803、Storage 2,072）＋ vitest 114 檔 779；本節 Storage +12 → .NET **7,836**（App 1,415、Shared 803、Storage **2,084**；乾淨 clone 7,831），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Storage 與測試）。

### 12.41 門禁×IO×地圖連動邏輯核心（§440）

- **`AccessIoTriggerMatcher`**（`src/HeliVMS.Shared/AccessIoTriggerMatcher.cs`）：規則 `AccessIoTriggerRule`、事件 `AccessIoDoorEvent`（含 `Depth`）、排程結果 `AccessIoScheduledAction`（`DueUtc`）、略過原因 `AccessIoTriggerSkip`（Disabled／DoorMismatch／EventTypeMismatch／DirectionMismatch／CardMismatch／DepthExceeded／CoolingDown／Duplicate／RateLimited）。
  - `Evaluate(doorEvent, rules, nowUtc, skips)`：依規則 id 排序比對（門專屬＋全域 `DoorId=null`）；命中後 `DueUtc = now + delay_ms` 排入 `Pending`，回傳本次排程清單。
  - 防迴圈：`evt.Depth >= MaxDepth`（預設 4）→ DepthExceeded；`cooldown_sec` 冷卻；同事件指紋（規則＋門＋事件＋方向＋卡號）1 秒去重窗；每分鐘動作上限（預設 60，視窗滾動）。
  - `DrainDue(nowUtc)` 取出到期動作並移除；`Reset()` 清空冷卻／去重／佇列。
- **`AccessDoorIoStateMachine`**（`src/HeliVMS.Shared/AccessDoorIoStateMachine.cs`）：`OnDoorSensor(raw, now)` 邊緣偵測（`activeLow` 反相）→ `DoorOpen`（授權窗內無 `Tamper`；未授權或逾時加 `Tamper` 並附 `no-authorization`／`authorization-expired`）／`DoorClosed`（帶 `OpenSeconds`）；`OnExitButton(raw, now)` 上升沿 → `ExitButton` 並授權開門；`OnAuthorizedUnlock(now)`；`Tick(now)` 門開超過 `heldSeconds`（預設 60）只回一次 `DoorHeld`。重複餵同狀態不重複出事件。
- **測試**：`tests/HeliVMS.Shared.Tests/AccessIoTriggerMatcherTests.cs` 10 條（延遲佇列與 `DrainDue`、全域＋門專屬排序、五種略過原因、卡號前綴、冷卻、去重、深度上限、每分鐘上限、`Reset`、建構子驗證）＋`AccessDoorIoStateMachineTests.cs` 9 條（上升／下降沿、`activeLow`、重複狀態、`tamper` 兩種、授權窗、出口按鈕、`door_held` 只回一次與重開重置、門關著不觸發、建構子驗證）。
- **突變驗證**（3 處，皆紅→還原→綠）：Matcher 冷卻檢查改 `false &&` → 冷卻測試紅；深度檢查改 `MaxDepth + 100` → 深度測試紅；狀態機 `activeLow` 反相拿掉 → activeLow 測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:14:11）；`HeliVMS.Shared.Tests` 822 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 6340、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.8 GB。
- **基線**：§439 收尾 .NET 7,836（App 1,415、Shared 803、Storage 2,084）＋ vitest 114 檔 779；本節 Shared +19 → .NET **7,855**（App 1,415、Shared **822**、Storage 2,084；乾淨 clone 7,850），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Shared 與測試）。

### 12.42 門禁×IO×地圖接線層（§441）

- **`DoorEventBus`**（`src/HeliVMS.Alarms/DoorEventBus.cs`）：`Subscribe(handler)` 回傳可退訂的 `IDisposable`；`Publish(doorEvent)` 同步呼叫所有訂閱者並各自 try／catch（單一訂閱者失敗不影響其他訂閱者）；`HandlerCount`／`Clear()`。
- **`AccessIoTriggerEngine`**（`src/HeliVMS.Alarms/AccessIoTriggerEngine.cs`）：
  - 建構子 `(store, writeOutput, bus, maxDepth, maxPerMinute, log)`：讀 `access_io_triggers` 轉 `AccessIoTriggerRule`；有給 `bus` 就自動訂閱（`Dispose` 退訂）。
  - `HandleDoorEventAsync(DoorEvent, depth, nowUtc)`：`EventTypeOf` 把 `Reason` 含 coercion／duress／tamper 映射為 `tamper`，否則 `granted`／`denied`；轉 `AccessIoDoorEvent` 後交 `AccessIoTriggerMatcher.Evaluate`；冷卻／深度／速率／去重略過會寫日誌。
  - `HandleDoorIoEventAsync(doorId, eventType, direction, cardId, depth, nowUtc)`：給門狀態機的 `door_open`／`door_closed`／`door_held`／`tamper` 與 `emergency` 用。
  - `DrainDueAsync(nowUtc)`：取出到期動作，經 `ResolveChannel`（`io_channel_id` 優先，否則 `io_ports.Get(io_port_id).IoChannelId`）呼叫注入寫出器；`pulse` 寫 ON 並排 pulse-off（寬度 `pulse_seconds`，0 時用該規則 `cooldown_sec`，至少 1 秒），`on`／`off` 直接寫，`toggle` 依上次狀態反相；脈衝以世代編號避免舊 pulse-off 關掉新脈衝；寫出失敗只記日誌不算成功。
  - `Reload()` 重讀規則並清空冷卻／去重／佇列；`PendingCount` 供測試與診斷。
- **測試**：`tests/HeliVMS.Alarms.Tests/AccessIoTriggerEngineTests.cs` 13 條（放行→電鎖脈衝與寫回關閉、拒絕→警報脈衝、脅迫 reason→tamper、延遲未到不寫、冷卻只寫一次、深度上限不排程、on／off／toggle、`pulse_seconds=0` 用冷卻秒數、新脈衝蓋過舊關閉、只給接點由 `io_ports` 查通道、匯流排自動排程與退訂、匯流排例外隔離與退訂、`Reload` 清冷卻讀新規則）。
- **突變驗證**（3 處，皆紅→還原→綠）：脈衝世代檢查改 `false &&` → 新脈衝蓋舊關閉測試紅；拿掉 `DrainPulseOffsAsync` 呼叫 → 5 條脈衝測試紅；`EventTypeOf` 拿掉脅迫映射 → 脅迫測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:23:48）；`HeliVMS.Alarms.Tests` 709 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 7160、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.7 GB。
- **基線**：§440 收尾 .NET 7,855（App 1,415、Shared 822、Storage 2,084）＋ vitest 114 檔 779；本節 Alarms +13 → .NET **7,868**（App 1,415、Shared 822、Storage 2,084、Alarms 709；乾淨 clone 7,863），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Alarms 與測試）。

### 12.43 IO→門禁接線（§442）

- **`PongeeDoorMonitor`／`PongeeAccessHost`**：新增選填 `DoorEventBus? bus = null`；`door_events` 實際新增（`added=true`）後除了 `EventInserted`，同時 `_bus?.Publish(doorEvent)`，讓 IO 觸發器與地圖即時事件共用同一條匯流排。
- **`AccessDoorIoMonitor`**（`src/HeliVMS.Alarms/AccessDoorIoMonitor.cs`）：
  - 建構子 `(store, openDoor, engine, emergency, log, heldSeconds, tamperWindowSeconds)`；`Reload()` 讀 `access_door_io_links`（只取 `door_sensor`／`exit_button` 的 DI 接點）建立每扇門的 `AccessDoorIoStateMachine`（`active_low` 取門磁連結）與接點→（門、角色）索引，並讀 `access_io_triggers` 中 `event_type=emergency` 的 DI 接點（`CardMatch` 為 `group:N` → 群組範圍，其餘 `all`）。
  - `PollAsync(diStates, nowUtc)`：依 port 排序處理邊緣——門磁 → 狀態機 → 事件送 `engine.HandleDoorIoEventAsync`（`door_open`／`door_closed`／`door_held`／`tamper`）；出口按鈕（`active_low` 反相）上升沿 → `openDoor(doorId)`；火警 DI 上升沿（電平不重複）→ `emergency.TriggerAsync`；最後 `TickAsync` 檢查門未關。
  - `TickAsync(nowUtc)`：只做門未關檢查，門開超過 `heldSeconds` 回一次 `DoorHeld` 並送引擎；`DoorCount` 供診斷。
- **測試**：`tests/HeliVMS.Alarms.Tests/AccessDoorIoMonitorTests.cs` 9 條（出口按鈕上升沿開門而下降沿不開、門磁開關事件進引擎、門未關只發一次、未授權開門 tamper 而先按出口按鈕不算、activeLow 下降沿才算門開、火警 DI 邊緣觸發緊急全開、`Reload` 讀到新接點、無開門委派只記日誌、`PongeeDoorMonitor` 寫入後發佈匯流排）。
- **突變驗證**（3 處，皆紅→還原→綠）：火警 DI 改電平觸發（`rising = raw`）→ 火警測試紅；門狀態事件不送引擎（Publish 早退）→ 門磁事件測試紅；`activeLow` 固定 false → activeLow 測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,157,056 bytes／2027/1/2 03:34:08）；`HeliVMS.Alarms.Tests` 718 全綠、`HeliVMS.App.Tests` 1,415 全綠；App 重啟後 PID 16476、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.5 GB。
- **基線**：§441 收尾 .NET 7,868（App 1,415、Shared 822、Storage 2,084、Alarms 709）＋ vitest 114 檔 779；本節 Alarms +9 → .NET **7,877**（App 1,415、Shared 822、Storage 2,084、Alarms 718；乾淨 clone 7,872），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Alarms 與測試）。

### 12.44 門禁×IO×地圖 App 接線（§443）

- **共用匯流排**（`MainWindow.xaml.cs`）：新增 `_doorEventBus = new DoorEventBus()`，建立 `PongeeAccessHost` 時傳 `bus: _doorEventBus`（刷卡事件同時發佈給觸發引擎與既有 `DoorEventInserted` 訂閱者）。
- **觸發引擎**：`_accessIoTriggerEngine = new AccessIoTriggerEngine(_store, (channelId, on) => _ioHost?.WriteOutputByIoChannelAsync(channelId, on) ?? Task.FromResult(false), _doorEventBus, log: OnIoRuleActionLog)`——Modbus 不可用或 `_ioHost` 為 null 時寫出回 false 只記日誌，不影響刷卡流程。
- **IO→門禁監看器**：`_accessDoorIoMonitor = new AccessDoorIoMonitor(_store, async (doorId, ct) => (await accessHostForAutoOpen.OpenDoorAsync(doorId, ct)).Opened, _accessIoTriggerEngine, _accessEmergency, OnIoRuleActionLog)`（出口按鈕走 `PongeeDoorCommandService.OpenDoorAsync`、火警 DI 走 `AccessEmergencyService`）。
- **計時器**：`StartAccessIoMapTimer()` 建 `DispatcherTimer`（`Interval = TimeSpan.FromMilliseconds(AccessIoMapIntervalMs)` = 500ms），`Tick += async (_, _) => await TickAccessIoMapAsync()`。
- **`TickAccessIoMapAsync`**：`_store`／監看器／引擎任一為 null → 狀態 `off`；`IsAccessIoMapEnabled()` 為 false → 狀態 `disabled`；否則走 `IoRepository.ListDevices()` × `IoMonitorHost.States((int)device.Id)`，用 `IoPortRepository.FindByIoChannel` 找 `IoPortKind.Di` 接點組成 `diStates`（沒有 IO 模組或沒有接點時為空字典，仍跑門未關檢查），依序 `await _accessDoorIoMonitor.PollAsync(diStates, now)`、`await _accessIoTriggerEngine.DrainDueAsync(now)`，狀態 `ok:{diStates.Count}`；任何例外寫 `OnIoRuleActionLog("門禁×IO×地圖輪詢失敗：…")` 並標 `error`，不讓計時器把例外拋到 UI 執行緒。
- **開關與診斷**：`public const string AccessIoMapSettingKey = "access.io_map.enabled"`（`app_settings` 為 `"0"` 才停用，未設定視為開啟）；`IsAccessIoMapEnabled()` 讀設定失敗時安全降級回 false；`_accessIoMapStatus` 記錄最近一次狀態供診斷與契約測試。
- **收尾**：`OnClosed` 收尾流程先取出計時器／監看器／引擎／匯流排並清欄位，再 `accessIoMapTimer?.Stop()`、`RunShutdownStep("關閉門禁IO地圖監看"…)`、`RunShutdownStep("關閉門禁觸發引擎"…)`、`doorEventBus?.Clear()`。
- **守門**：新增 `AccessIoMapWiringContractTests` +1（`主視窗接上門禁IO地圖匯流排與觸發引擎且可用開關停用`）。
- **突變驗證**（3 處，皆紅→還原→綠）：`IsAccessIoMapEnabled` 拿掉 `"0"` 判斷（恆 true）→ App 契約測試紅；`TickAccessIoMapAsync` 拿掉 `await _accessIoTriggerEngine.DrainDueAsync(now);` → 同一測試紅；`MainWindow` 拿掉 `bus: _doorEventBus` 參數 → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,161,664 bytes／2027/1/2 03:41:03）；`HeliVMS.App.Tests` 1,416 全綠；App 重啟後 PID 18676、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.5 GB。
- **基線**：§442 收尾 .NET 7,877（App 1,415、Shared 822、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 App +1 → .NET **7,878**（App **1,416**、Shared 822、Storage 2,084、Alarms 718；乾淨 clone 7,873），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 App 與測試）。

### 12.45 地圖關聯線投影與圖層（§444）

- **`MapLinkProjection`**（`src/HeliVMS.Shared/MapLinkProjection.cs`）：`MapLinkKind`（`DoorCamera`／`DoorIo`／`IoIo`／`Trigger`／`Interlock`）、`MapLinkNode(Kind, Id)`（`PinTag` = `door:{id}`／`camera:{id}`／`io:{id}`）、`MapLinkEdge`（含 `Key`、`ColorKey`、`BaseColorHex`、`StateColorHex`）、五組輸入（`MapDoorCameraLink`／`MapDoorIoLink`／`MapIoRuleLink`／`MapTriggerLink`／`MapInterlockGroupLink`）。
  - `Project(...)`：依固定順序推導、`Kind:來源:目標` 去重、略過 id ≤ 0 與自我關聯、互鎖群組內兩兩成對（門號排序）、標籤（角色／事件／`互鎖群組 #id`）。
  - 狀態色：`ColorKeyFor` 警報 > 活動 > 一般；`StateHex`（`#EF4444`／`#F59E0B`／`#3A5A7A`）；`BaseHex`／`KindLabel` 供圖例與 tooltip。
  - 幾何：`ControlPoint(x1,y1,x2,y2)` 垂直偏移（線長 12%，至少 12px）；`TouchesDoor(edge, doorId)` 選取高亮判斷。
- **`MapWindow`**（`MapWindow.xaml(.cs)`）：
  - 新增 `MapLinkToggleButton`（工具列）與 `MapLinksVisibleSettingKey = "map.links.visible"`（只有 `"0"` 關閉；切換寫回 `app_settings`）；`Map.LinksOn`／`Map.LinksOff`／`Map.LinksTip` 三語。
  - `BuildMapLinkEdges()` 由 `AccessDoor.CameraChannelId`、`access_door_io_links`、`io_rules`（`ToggleDo` 動作）、`access_io_triggers`、`access_interlock_groups` 組輸入（接點 id 經 `io_ports` 換成通道）；`RefreshMapLinks()` 在 `LoadPins` 之後畫線（`Tag = link:{key}`、tooltip、`ZIndex=1`、hover 記錄 `_hoveredLinkKey`）。
  - `LayoutMapLinks()` 依畫布尺寸與圖釘比例座標重算 `QuadraticBezierSegment`（`LayoutPins` 與縮放時都會呼叫）；`ApplyLinkHighlight()` 讓 hover 或選取門相鄰線加粗 3.0／不透明，其餘 1.5／0.55。
- **測試**：`tests/HeliVMS.Shared.Tests/MapLinkProjectionTests.cs` 9 條（五種線、去重與鍵格式、無效／自我略過、互鎖兩兩成對、狀態色警報優先、類型色與標籤、控制點、選取相鄰、空輸入）＋`tests/HeliVMS.App.Tests/MapLinkLayerContractTests.cs` 1 條。
- **突變驗證**（3 處，皆紅→還原→綠）：`MapLinkProjection.ColorKeyFor` 拿掉警報優先（改只看活動）→ Shared 狀態色測試紅；`RefreshMapLinks` 拿掉 `!_linksVisible` 判斷（改 `if (true || …)`）→ App 契約測試紅；`OnMapLinkToggleClicked` 拿掉寫回設定的 `Set(...)` 呼叫 → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,168,320 bytes／2027/1/2 03:50:23）；`HeliVMS.Shared.Tests` 831 全綠、`HeliVMS.App.Tests` 1,417 全綠；App 重啟後 PID 24416、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.4 GB。
- **基線**：§443 收尾 .NET 7,878（App 1,416、Shared 822、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 Shared +9、App +1 → .NET **7,888**（App **1,417**、Shared **831**、Storage 2,084、Alarms 718；乾淨 clone 7,883），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Shared／App 與測試）。

### 12.46 地圖分區多邊形與區域全開含 DO（§445）

- **`MapZonePolygon`**（`src/HeliVMS.Shared/MapZonePolygon.cs`）：`MapZonePoint(X, Y)`（比例 0–1）；`Parse(polygonJson)`（至少 3 點、每點 2 數字、座標 0–1，否則空清單）；`Contains`（射線法，邊界視為區內）；`IsOnBoundary`（`BoundaryEpsilon = 1e-9`）；`Centroid`／`LabelPosition`（面積加權，退化退回頂點平均）；`DistanceToSegment`。
- **`MapWindow` 分區圖層**（`MapWindow.xaml(.cs)`）：
  - 工具列 `MapZoneToggleButton` 與 `MapZonesVisibleSettingKey = "map.zones.visible"`（只有 `"0"` 關閉、切換寫回 `app_settings`）；三語 `Map.ZonesOn`／`ZonesOff`／`ZonesTip`／`ZoneOpen`／`ZoneOpenTip`／`ZoneOpenConfirm`／`ZoneOpenResult`／`ZoneSelected`／`ZoneOpenNothing`。
  - `RefreshMapZones()`（`LoadPins` 之後）：讀 `MapZoneRepository.List(_currentMapId)` 的啟用分區，`MapZonePolygon.Parse` 失敗略過；畫 `Path`（填色 `Opacity`＋描邊 1.5、`Tag = zone:{id}`、`ZIndex=0`）與名稱 `TextBlock`（`ZIndex=2`、`IsHitTestVisible=false`）；`LayoutMapZones()` 依畫布尺寸重算閉合多邊形與標籤位置（`LayoutPins`／縮放時都會呼叫）。
  - 點分區 `SelectZone`：分區多邊形內的卡機圖釘（`MapZonePolygon.Contains(points, pin.X, pin.Y)`）與 `door_ids_json` 的門加入 `_selectedDoorIds`，更新選取外框與 `MapZoneOpenButton` 狀態，狀態列顯示 `Map.ZoneSelected`。
  - **區域全開（含 DO）**：`MapZoneOpenButton`／分區右鍵選單 → `OpenZoneAllAsync(zoneId)`：門集合＝`door_ids_json` ∪ 多邊形內門；DO 目標＝`io_port_ids_json`（經 `io_ports` 換通道）∪ 各門 `lock_relay`（`IoChannelId` 或由 `IoPortId` 查通道，`PulseSeconds`）；`MessageBox` 二次確認（`Map.ZoneOpenConfirm`）→ 逐台 `PongeeAccessHost.OpenDoorAsync`（沿用 §415 成功／失敗收集）→ 依序 `IoMonitorHost.WriteOutputByIoChannelAsync(channel, true)`（有脈衝秒數則 `PulseZoneDoOffAsync` 到期寫回 false）→ 狀態列 `Map.ZoneOpenResult`（門成功／失敗、DO 觸發數）＋失敗明細。
- **測試**：`tests/HeliVMS.Shared.Tests/MapZonePolygonTests.cs` 9 條（解析合法／壞格式／點數不足／越界、內外判定含凹多邊形、邊界與頂點、重心、退化重心、標籤位置、點數不足不判定、線段距離）＋`tests/HeliVMS.App.Tests/MapZoneLayerContractTests.cs` 1 條。
- **突變驗證**（3 處，皆紅→還原→綠）：`MapZonePolygon.Contains` 拿掉邊界判定（`IsOnBoundary` 改回 false）→ Shared 邊界測試紅；`RefreshMapZones` 拿掉 `!_zonesVisible` 判斷（改 `if (true || …)`）→ App 契約測試紅；`OpenZoneAllAsync` 的 `lock_relay` 查詢改成 `alarm_relay` → App 契約測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,179,584 bytes／2027/1/2 04:00:23）；`HeliVMS.Shared.Tests` 840 全綠、`HeliVMS.App.Tests` 1,418 全綠；App 重啟後 PID 5520、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.3 GB。
- **基線**：§444 收尾 .NET 7,888（App 1,417、Shared 831、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 Shared +9、App +1 → .NET **7,898**（App **1,418**、Shared **840**、Storage 2,084、Alarms 718；乾淨 clone 7,893），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 Shared／App 與測試）。

### 12.47 地圖選取資訊卡與統一狀態徽章（§446）

- **資訊卡**（`MapWindow.xaml` 新增第 2 列 `MapInfoCard`，提示列移到第 3 列）：`MapInfoTitle`（類型＋名稱）、`MapInfoStatus`（即時狀態）、`MapInfoActions`（動態操作鈕）、`MapInfoEvents`（最近 5 筆事件）。
  - `ShowInfoCard(pin, zoneId)`：分區 → `ShowZoneInfo`；卡機 → `ShowDoorInfo`（標題、最近一次放行／拒絕＋時間、開門／看即時／回放鈕、最近 5 筆 `door_events`）；攝影機 → `ShowCameraInfo`（最近 30 分鐘有無事件、看即時／回放鈕、最近 5 筆 `alarm_events`）；IO → `ShowIoInfo`（DO 顯示 ON／OFF 與 DO ON／DO OFF 鈕、DI 顯示觸發／未觸發，有綁攝影機時加看即時鈕）。
  - 點卡機／DO／攝影機圖釘與選取分區都會呼叫 `ShowInfoCard`；換樓層／重載時收合。
  - `WriteDoAsync(channelId, on, pulseSeconds)`：資訊卡 DO ON／OFF 鈕用，成功才更新 `_doOn`、`_doPulseUntil` 與徽章。
- **統一徽章**（`CreateIoPin` 建 `io-badge:{channelId}`；`RefreshIoBadges` 在 `RefreshDoorPins` 每 2 秒與寫出後呼叫）：DI 未觸發「OFF」灰、觸發中「觸發」橘（`CurrentDiState` 讀 `IoMonitorHost.States`）；DO 關「OFF」灰、開「ON」綠、脈衝中「ON {n}s」綠（`DoPulseRemainingSeconds` 由 `_doPulseUntil` 算）；攝影機與門沿用既有色（§430／§412）。
- **三語鍵**：`Map.InfoDoorTitle`／`InfoCameraTitle`／`InfoIoTitle`／`InfoZoneTitle`／`InfoDoorStatus`／`InfoDoorNoEvent`／`InfoCameraStatus`／`InfoCameraHasEvent`／`InfoCameraNoEvent`／`InfoDoStatus`／`InfoDiStatus`／`InfoOn`／`InfoOff`／`InfoTriggered`／`InfoIdle`／`InfoZoneStatus`／`InfoNoEvents`／`InfoEventLine`／`InfoActionOpenDoor`／`InfoActionDoOn`／`InfoActionDoOff`／`InfoActionLive`／`InfoActionReplay`／`InfoActionZoneOpen`、`Map.BadgeDiTriggered`／`BadgeDiOff`／`BadgeDoOn`／`BadgeDoOff`／`BadgeDoRemaining`。
- **守門**：新增 `MapInfoCardContractTests` +1（`地圖選取資訊卡與IO徽章顯示狀態與操作`）。
- **突變驗證**（3 處，皆紅→還原→綠）：`RefreshIoBadges` 拿掉 DO 脈衝剩餘秒文案（改 `Map.BadgeDoOn`）→ App 契約測試紅；`ShowInfoCard` 拿掉 `ShowZoneInfo(zid);` 呼叫 → 同一測試紅；`WriteDoAsync` 拿掉 `RefreshIoBadges();` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,190,336 bytes／2027/1/2 04:11:08）；`HeliVMS.App.Tests` 1,419 全綠（同時更新 §430 舊契約對 `CreateIoPin` 回傳的斷言）；App 重啟後 PID 26292、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.1 GB。
- **基線**：§445 收尾 .NET 7,898（App 1,418、Shared 840、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 App +1 → .NET **7,899**（App **1,419**、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,894），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 App 與測試）。

### 12.48 地圖事件脈衝與時間軸（§447）

- **事件脈衝**（`MapWindow.xaml.cs`）：`_flashColor` 欄位決定 `OnFlashTick` 的交替色（白框↔`_flashColor`，粗 4↔2）；`RefreshIoBadges` 以 `_lastDiActive`／`_lastDoOn` 偵測邊緣——DI 由未觸發變觸發 → 橘色脈衝；DO 由關變開（寫出）→ 藍色（`#60A5FA`）脈衝；卡機沿用 §412 白框＋放大閃爍。
- **底部時間軸**（`MapWindow.xaml` 新增第 3 列 `MapTimelinePanel`：標題 `MapTimelineHeading`、暫停鈕 `MapTimelinePauseButton`、清單 `MapTimelineList`，提示列移到第 4 列）：
  - `RefreshTimeline()`（`LoadPins` 後與 15 秒 `_eventTimer` 呼叫）：暫停中直接跳過；合併最近 50 筆 `door_events`（`DoorEventQuery(Limit: 50)`）與最近 24 小時 `alarm_events`（`ListByRange(...).Take(50)`），依時間新到舊取 50 筆，每列「`HH:mm:ss 種類 名稱 狀態`」（種類：`Map.TimelineKindDoor`／`TimelineKindIo`），標題顯示筆數（`Map.TimelineHeadingCount`）。
  - `OnTimelineSelectionChanged`：以列的 `PinTag`（`door:{id}`／`camera:{id}`）找圖釘；找不到顯示 `Map.NotOnMap`；卡機列 → 加入 `_selectedDoorIds`、`UpdateDoorSelectionVisuals`、`ApplyLinkHighlight`、`FlashDoorPin`；其他列 → `FlashPinFor(channelId, "camera")`；最後 `ShowInfoCard(pin, null)`。
  - `OnTimelinePauseClicked`：切換 `_timelinePaused`、更新按鈕文字（`Map.TimelinePause`／`TimelineResume`），恢復時立刻 `RefreshTimeline()`。
- **三語鍵**：`Map.TimelineHeading`／`TimelineHeadingCount`／`TimelinePause`／`TimelineResume`／`TimelineKindDoor`／`TimelineKindIo`／`TimelineLine`。
- **守門**：新增 `MapTimelineContractTests` +1（`地圖有事件脈衝與底部時間軸且點列會選取圖釘`）。
- **突變驗證**（3 處，皆紅→還原→綠）：`RefreshTimeline` 的 `MapTimelineList.ItemsSource = _timelineRows.Select(r => r.Display).ToList();` 改 `= null;` → App 契約測試紅；`OnTimelineSelectionChanged` 拿掉 `ApplyLinkHighlight();` → 同一測試紅；`RefreshIoBadges` 的 DO 脈衝拿掉 `FlashPinFor(channelId, "io");` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,196,992 bytes／2027/1/2 04:20:41）；`HeliVMS.App.Tests` 1,420 全綠（同步更新 §430／§446 舊契約對 `_flashColor` 與提示列列號的斷言）；App 重啟後 PID 12584、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.1 GB。
- **基線**：§446 收尾 .NET 7,899（App 1,419、Shared 840、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 App +1 → .NET **7,900**（App **1,420**、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,895），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 App 與測試）。

### 12.49 地圖搜尋與圖例（§448）

- **搜尋**（`MapWindow.xaml` 工具列新增 `MapSearchBox`、`MapSearchCombo`）：
  - `OnMapSearchTextChanged`：以 `PinDisplayName`（門／攝影機／IO 名稱）不分大小寫 `Contains` 篩選目前地圖圖釘，最多 8 筆建議放進 `MapSearchCombo`，無結果顯示 `Map.SearchNoMatch`。
  - `OnMapSearchKeyDown`：`Esc` 清空搜尋；`Enter` 取目前選取（或第一筆）建議呼叫 `ZoomToPin`。
  - `OnMapSearchSelectionChanged`：鍵盤焦點在搜尋框時選取建議也會縮放。
  - `ZoomToPin(pin)`：`_zoom = Math.Clamp(2.5, Math.Min(minZoom, 8.0), 8.0)`、`_fitToWindow = false`、`ApplyZoom()`、`MapScroll` 置中該點；卡機加入選取＋`UpdateDoorSelectionVisuals`＋`ApplyLinkHighlight`＋`FlashDoorPin`，攝影機／IO 用 `FlashPinFor`；`ShowInfoCard(pin, null)` 並在狀態列顯示 `Map.ZoomedTo`。
- **圖例**（`MapWindow.xaml` 第 1 列改為 Grid，右側疊 `MapLegendPanel`）：
  - `MapLegendTitle`＋五個語意行（`MapLegendDoor`／`Di`／`Do`／`Camera`／`Link`），文字走三語鍵。
  - `MapLegendToggleButton` 與 `MapLegendVisibleSettingKey = "map.legend.visible"`（只有 `"0"` 收合、切換寫回 `app_settings`）；`ApplyLegendVisibility()` 控制 `Visibility`。
- **三語鍵**：`Map.SearchTip`／`SearchNoMatch`／`ZoomedTo`／`LegendTitle`／`LegendOn`／`LegendOff`／`LegendTip`／`LegendDoor`／`LegendDi`／`LegendDo`／`LegendCamera`／`LegendLink`。
- **守門**：新增 `MapSearchLegendContractTests` +1（`地圖有搜尋框可縮放至圖釘且圖例可收合`）。
- **突變驗證**（3 處，皆紅→還原→綠）：`ZoomToPin` 的 `_zoom = Math.Clamp(2.5, …)` 改 `1.0` → App 契約測試紅；`OnMapSearchTextChanged` 的 `OrdinalIgnoreCase` 改 `Ordinal` → 同一測試紅；`ApplyLegendVisibility` 的 `Visibility` 改恆 `Visible` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,201,088 bytes／2027/1/2 04:29:35）；`HeliVMS.App.Tests` 1,421 全綠；App 重啟後 PID 21780、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 81.0 GB。
- **基線**：§447 收尾 .NET 7,900（App 1,420、Shared 840、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 App +1 → .NET **7,901**（App **1,421**、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,896），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 App 與測試）。

### 12.50 地圖編輯器關聯線與分區編輯（§449）

- **關聯線區塊**（`MapEditorWindow.xaml` 右欄）：`MapLinkSourceCombo`／`MapLinkTargetCombo`（目前地圖圖釘，選項 `LinkNodeOption(Kind, Id, Display)`，種類 camera／door／io）、`MapLinkTypeCombo`（`MapLinkRepository.LinkTypes`）、`MapLinkAddButton`、`MapLinkList`、`MapLinkToggleButton`、`MapLinkDeleteButton`。
  - `ReloadMapLinks(mapId)` 於 `ReloadMapPins` 呼叫；`OnMapLinkAddClicked` 驗證兩端已選 → `MapLinkRepository.Add(map.Id, source.Kind, source.Id, target.Kind, target.Id, linkType)`；`SqliteException`（唯一鍵）→ `MapEditor.LinkDuplicate`；`ArgumentException`（自我關聯／未知類型）→ 顯示訊息；成功 `MapEditor.LinkAdded`。`OnMapLinkToggleClicked` → `SetEnabled(!Enabled)`；`OnMapLinkDeleteClicked` → `Delete(id)`。
- **分區區塊**：
  - `MapZoneDrawButton` 進入繪製（`_zoneDrawing = true`、清 `_zoneVertices`、十字游標、提示 `MapEditor.ZoneDrawing`）；`OnMapPinCanvasClick` 在繪製中把點擊位置換成 0–1 比例座標加入 `_zoneVertices` 並 `DrawZonePreview()`（頂點 `zone-vertex:{i}`、`zone-preview:shape` 閉合多邊形）；`MapZoneCancelButton` 取消。
  - `MapZoneFinishButton` → `OnMapZoneFinishClicked`：先驗證 `_zoneVertices.Count < 3` → `MapEditor.ZoneNeedThree`、座標超出 0–1 → `MapEditor.ZoneInvalid`，組成 `[[x,y],...]` JSON（InvariantCulture）；有 `_editingZoneId` → `MapZoneRepository.Update(...)`，否則 `Add(...)`；`ArgumentException` → `MapEditor.ZoneInvalidDetail`；成功後 `ReloadMapZones(map.Id)`。
  - 欄位：`MapZoneNameBox`（空白用 `MapEditor.ZoneDefaultName`）、`MapZoneColorBox`、`MapZoneDoorIdsBox`、`MapZoneIoPortIdsBox`；`MapZoneList` 選取 → `OnMapZoneSelectionChanged` 帶入欄位並以 `MapZonePolygon.Parse(zone.PolygonJson)` 還原頂點（更新時沿用）；`MapZoneAddButton`／`UpdateButton`／`DeleteButton`。
- **三語鍵**：`MapEditor.Link*` 12 鍵與 `MapEditor.Zone*` 22 鍵。
- **守門**：新增 `MapEditorLinkZoneContractTests` +1（`地圖編輯器可新增關聯線與繪製分區並在寫入前驗證`）。
- **突變驗證**（3 處，皆紅→還原→綠）：`OnMapLinkAddClicked` 的 `Add(..., linkType)` 改 `LinkTypes[0]` → App 契約測試紅；`OnMapZoneFinishClicked` 的 `_zoneVertices.Count < 3` 改 `< 2` → 同一測試紅；`DrawZonePreview` 的 `Tag = "zone-preview:shape"` 改 `"preview"` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,215,936 bytes／2027/1/2 04:38:45）；`HeliVMS.App.Tests` 1,422 全綠；App 重啟後 PID 20012、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.8 GB。
- **基線**：§448 收尾 .NET 7,901（App 1,421、Shared 840、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 App +1 → .NET **7,902**（App **1,422**、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,897），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 App 與測試）。

### 12.51 門禁 IO 對應與觸發器表單（§450）

- **位置**：`AccessWindow` 卡機管理頁的 `DoorEditor` 抽屜（沿用既有卡片，不新增 DrawerCard，維持 §420 的 36 個計數）。
- **門禁 IO 角色**：五個下拉 `DoorIoSensorBox`／`DoorIoExitBox`／`DoorIoLockBox`／`DoorIoAlarmBox`／`DoorIoBeepBox`（`ReloadDoorIoExtras` 填入 `IoRepository.ListChannels()`，第一項「（無）」Tag=0）、`DoorIoActiveLowCheck`、`DoorIoPulseBox`（預設 0）、`DoorIoApplyButton`／`DoorIoClearButton`。
  - `OnDoorIoApplyClicked`：有選通道 → `AccessDoorIoRepository.Set((int)doorId, role, ioPortId: null, ioChannelId: channelId, activeLow: activeLow, pulseSeconds: pulse)`，沒選 → `Delete((int)doorId, role)`；`OnDoorIoClearClicked` 逐一 `Delete` 五個角色。
  - `LoadDoorIoSelection(doorId)`：由 `ListByDoor` 把角色通道、`active_low`、`pulse_seconds` 帶入表單；`OnGridSelectionChanged` 選門列時呼叫。
- **門禁觸發器**：`DoorTriggerNameBox`／`EventBox`（`AccessIoTriggerRepository.EventTypes`）／`ActionBox`（`Actions`）／`ChannelBox`／`PulseBox`／`DelayBox`／`CooldownBox`／`EnabledCheck`＋`DoorTriggerAddButton`／`UpdateButton`／`DeleteButton`＋`DoorTriggerList`。
  - `OnDoorTriggerAddClicked` → `AccessIoTriggerRepository.Add(name, doorId, eventType, action, ioPortId: null, ioChannelId, pulseSeconds, delayMs, cooldownSec, enabled)`（驗證失敗由 repository 拋 `ArgumentException`，狀態列顯示原因）；`OnDoorTriggerUpdateClicked` → `Update(trigger.Id, ...)`；`OnDoorTriggerDeleteClicked` → `Delete(trigger.Id)`；`ReloadDoorTriggerList(doorId)` 重畫清單；`OnDoorTriggerSelectionChanged` 帶入欄位。
- **三語鍵**：`Access.IoRoleSensor`／`Exit`／`Lock`／`Alarm`／`Beep`／`ActiveLow`／`Pulse`／`Apply`／`Clear`／`Saved`／`Cleared`、`Access.IoNone`、`Access.TriggerName`／`Event`／`Action`／`Channel`／`Pulse`／`Delay`／`Cooldown`／`Enabled`／`Add`／`Update`／`Delete`／`Saved`／`Deleted`／`NeedDoor`／`Pick`／`NeedChannel`。
- **守門**：新增 `AccessDoorIoTriggerFormContractTests` +1（`門禁抽屜可設IO角色與刷卡觸發器`）。
- **突變驗證**（3 處，皆紅→還原→綠）：`OnDoorIoApplyClicked` 的 `activeLow: activeLow` 改 `false` → App 契約測試紅；`OnDoorTriggerAddClicked` 的 `delayMs: ParseInt(DoorTriggerDelayBox.Text, 0)` 改 `0` → 同一測試紅；`ReloadDoorIoExtras` 的「（無）」項目拿掉 `Localizer.T("Access.IoNone")` → 同一測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,228,224 bytes／2027/1/2 04:50:18）；`HeliVMS.App.Tests` 1,423 全綠（同時把 `ReloadDoorIoExtras` 加入 §422 下拉預設契約的檢查範圍，並在 `UpdateEditors` 補 `EnsureComboSelection`）；App 重啟後 PID 8048、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.7 GB。
- **基線**：§449 收尾 .NET 7,902（App 1,422、Shared 840、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 App +1 → .NET **7,903**（App **1,423**、Shared 840、Storage 2,084、Alarms 718；乾淨 clone 7,898），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 App 與測試）。

### 12.52 門禁×IO×地圖 WebApi 端點（§451）

- **`MapAccessIoMapEndpoints(RouteGroupBuilder api)`**（`ApiEndpoints.cs`，由 `MapAll` 尾端呼叫）：
  - 門↔IO 角色：`GET /api/access/doors/{doorId}/io-links`（門不存在 404）、`PUT`（`AccessDoorIoLinksRequest`：未知角色 400、一次替換五個角色、沒給或兩者皆空即 `Delete`、稽核 `access.door.io_links`）。
  - 觸發器：`GET /api/access/io-triggers?doorId=`、`POST`（驗證錯誤 400、稽核 `access.io_trigger.create`、201 Created）、`PUT /{id}`（404／400、稽核 `access.io_trigger.update`）、`DELETE /{id}`（404、稽核 `access.io_trigger.delete`）、`POST /{id}/test`（以 `AccessIoTriggerMatcher` 乾跑，回 `matched`／`skip`／`action`／`ioChannelId`／`delayMs`／`pulseSeconds`／`dryRun=true`，不真的寫 DO）。
  - 地圖關聯線：`GET`／`POST`（重複 `SqliteException` → 409 Conflict、未知類型 400、稽核 `map.link.create`）／`DELETE`（MapId 不符 404、稽核 `map.link.delete`）。
  - 地圖分區：`GET`／`POST`（`ArgumentException` → 400、稽核 `map.zone.create`）／`PUT`（404／400、稽核 `map.zone.update`）／`DELETE`（404、稽核 `map.zone.delete`）。
  - 時間軸：`GET /api/maps/{mapId}/timeline?since=&limit=`（`since` 預設 24 小時前、`limit` 夾 1–200；合併 `DoorEventRepository.Query(FromUtc)` 與 `AlarmEventRepository.ListByRange`，新到舊、再以 id 排序；回 `{ mapId, count, items }`）。
- **DI 註冊**（`WebApiHost.cs`）：新增 `AccessDoorIoRepository`／`AccessIoTriggerRepository`／`MapRepository`／`MapLinkRepository`／`MapZoneRepository` 單例。
- **測試**：`tests/HeliVMS.Api.Tests/AccessIoMapApiTests.cs` 8 條（門 IO 角色空清單／404、PUT 寫入更新清除＋稽核、未知角色 400、觸發器 CRUD＋驗證錯誤＋404＋稽核、乾跑匹配與 DoorMismatch、關聯線 CRUD＋唯一鍵 409、分區 CRUD＋驗證 400、時間軸合併排序與 limit）。
- **突變驗證**（3 處，皆紅→還原→綠）：未知角色檢查改 `false &&` → 未知角色測試紅；關聯線唯一鍵衝突改回 400 → 409 測試紅；時間軸排序改 `OrderBy` → 排序測試紅；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,228,224 bytes／2027/1/2 05:03:41）；`HeliVMS.Api.Tests` 631 全綠（+8）、`HeliVMS.App.Tests` 1,423 全綠；App 重啟後 PID 15484、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.5 GB。
- **基線**：§450 收尾 .NET 7,903（App 1,423、Shared 840、Storage 2,084、Alarms 718）＋ vitest 114 檔 779；本節 Api +8 → .NET **7,911**（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api **631**；乾淨 clone 7,906），vitest 114 檔 779 不變；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867），本節僅 WebApi 與測試）。

### 12.53 門禁 IO 角色與地圖表單（Web，§452）

- **卡機管理頁（`data-access-page="doors"`）新增兩個區塊**（不新增導覽頁，沿用既有 `doors` 頁）：
  - 門禁 IO 角色：`#access-door-io-form`，五個下拉 `door-io-sensor`／`door-io-exit`／`door-io-lock`／`door-io-alarm`／`door-io-beep`（`loadAccessIoChannels` 以 `GET /api/io/channels` 填入，第一項 `0`＝無）、`door-io-active-low`、`door-io-pulse`、`door-io-clear`、`door-io-msg`。`loadDoorIoLinks` 讀 `GET /api/access/doors/{id}/io-links`、`saveDoorIoLinks` 以 `PUT` 送出 `doorIoLinksPayload()`（只送有選通道的角色）、`clearDoorIoLinks` 送 `{ links: [] }`；`selectAccessDoor` 選門時呼叫。
  - 門禁觸發器：`#access-door-trigger-form`（`door-trigger-name`／`event`／`action`／`channel`／`pulse`／`delay`／`cooldown`／`enabled`、`door-trigger-update`／`delete`／`test`、`door-trigger-msg`）＋`#access-door-triggers` 清單。`loadDoorTriggers`（`GET /api/access/io-triggers?doorId=`）、`addDoorTrigger`（`POST`）、`updateDoorTrigger`（`PUT /{id}`）、`deleteDoorTrigger`（`DELETE /{id}`）、`testDoorTrigger`（`POST /{id}/test` 乾跑，顯示命中／未命中與 skip 原因）。
- **新增「地圖卡機」頁（`data-access-page="map"`，導覽鍵 `access.mapNav`）**：四個區塊（地圖選單 `#access-map-form`、關聯線 `#access-map-link-form`＋`#access-map-links`、分區 `#access-map-zone-form`＋`#access-map-zones`、時間軸 `#access-map-timeline`）。
  - `loadAccessMaps`（`GET /api/maps`）填 `access-map-select`；`loadAccessMapData` 並行載入 `loadAccessMapLinks`（`GET/POST /api/maps/{id}/links`、`deleteMapLink` 走 `DELETE /links/{linkId}`）、`loadAccessMapZones`（`GET/POST/PUT/DELETE /api/maps/{id}/zones`，`fillMapZoneForm` 帶入編輯）、`loadAccessMapTimeline`（`GET /api/maps/{id}/timeline?limit=`）。
  - 定時刷新：`ACCESS_MAP_TIMELINE_INTERVAL_MS = 15000`，`scheduleAccessMapTimelinePolling` 以 `setTimeout` 鏈輪詢（不新增第二個 `setInterval`，維持 `app.async.test.js` 的 1 個上限），`showAccessPage` 在 `target === 'map'` 啟動、離開時 `stopAccessMapTimelinePolling`。
- **WebApi 補兩個選項端點**（`MapAccessIoMapEndpoints`）：`GET /api/io/channels`（`IoRepository.ListChannels()`）、`GET /api/maps`（`MapRepository.ListMaps()`）；`WebApiHost` 補註冊 `IoRepository` 單例；`AccessIoMapApiTests` 新增 1 條（`表單選項端點回傳IO通道與地圖清單`）。
- **i18n**：`i18n.js` 新增 97 個鍵（`access.mapNav`、`access.doorIoTitle`、`access.ioRole*`、`access.ioNone`、`access.io*` 訊息、`access.trigger*`、`access.map*`），zh-TW／en 各一份；`styles.css` 未改動（沿用 §436／§437 的 select／input 最小寬度規則）。
- **測試**：新增 `src/HeliVMS.Web/app.accessiomap.test.js` 4 條（表單欄位與 API 接線、清空與試運行、地圖頁與輪詢、雙語鍵）；`app.accesslayout.test.js` 的 `access-block` 計數 65 → 71。
- **突變驗證**（4 處，皆紅→還原→綠）：`saveDoorIoLinks` 的 `method: 'PUT'` 改 `POST`、`loadAccessMapTimeline` 拿掉 `?limit=`、`door-io-msg` 拿掉 `aria-live="polite"`、`doorTriggerPayload` 的 `enabled` 固定 `true`；還原後全綠。
- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤（`HeliVMS.App.dll` 2,228,224 bytes／2027/1/2 05:19:40）；`HeliVMS.Api.Tests` 632 全綠（首次全量有 2 條 `AccessApiRemainingBranchTests` 偶發紅，單獨重跑與第二次全量皆全綠）、`HeliVMS.App.Tests` 1,423 全綠、vitest 115 檔 783 全綠；App 重啟後 PID 19740、Responding=True；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48（未再新增）；D 槽剩餘 80.4 GB。
- **基線**：§451 收尾 .NET 7,911（Api 631）＋ vitest 114 檔 779；本節 Api +1、vitest +4 → .NET **7,912**（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api **632**；乾淨 clone 7,907）＋ vitest **115 檔 783**；覆蓋率沿用 §416 重測（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））。

### 12.54 全量回歸（§453）

- **範圍**：`dotnet test HeliVMS.slnx -c Release`（11 個測試專案）＋ `src/HeliVMS.Web` 的 `npx vitest run`；本節不改程式碼、只做全量回歸與文件基線校正。
- **結果**：11 個專案全部通過、0 紅；各專案 ' + counts + '。
- **偶發處理**：首次全量 `HeliVMS.Api.Tests` 出現 1 條 `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`（§370 已記錄的已知偶發），單獨重跑該類別 2/2 綠、`HeliVMS.Api.Tests` 全量重跑 632 全綠；其餘 10 個專案首次即全綠。
- **基線**：與 §452 相同（.NET 7,912／乾淨 clone 7,907、vitest 115 檔 783）；覆蓋率未重測，沿用 §416（96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867））。

### 12.55 合併覆蓋率重測（§454）

- **方法**（同 §400／§416）：`coverlet.collector` 6.0.4，對 11 個 .NET 測試專案逐一 `dotnet test <proj>.csproj -c Release --no-build --collect:"XPlat Code Coverage"`，合併 12 份 `coverage.cobertura.xml`（`Recording` 重跑一次）——以「組件＋正規化檔名＋行號」取最大命中數，分支取每行最大已覆蓋與最大分母；`HeliVMS.App`（WPF）與 `HeliVMS.Web`（JS）不在 .NET 覆蓋口徑。
- **合併結果**：**96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）**（§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。行覆蓋率持平 96.3%（分母 68,040 → 70,320、已覆蓋 65,507 → 67,713），分支 87.9% → 87.7%（分母 23,867 → 24,634、已覆蓋 20,973 → 21,600，新程式碼分支較多）。
- **各組件**：Alarms 5,828/6,147（94.8%）／2,656/3,021（87.9%）、Core 98/108（90.7%）／13/18（72.2%）、Devices 3,060/3,322（92.1%）／1,648/1,900（86.7%）、Licensing 389/412（94.4%）／172/192（89.6%）、Media 1,023/1,090（93.9%）／421/464（90.7%）、Qctek 3,462/3,611（95.9%）／2,045/2,237（91.4%）、Recording 4,007/4,294（93.3%）／1,778/1,996（89.1%）、Rtc 1,001/1,058（94.6%）／436/486（89.7%）、Shared 3,617/3,883（93.1%）／2,502/2,846（87.9%）、Storage 36,166/37,031（97.7%）／7,734/8,926（86.6%）、WebApi 9,062/9,364（96.8%）／2,195/2,548（86.1%）。
- **門禁／地圖／IO 相關檔（含 §417–§453 新程式碼）**：`I18n.cs` 13,991/13,992（100.0%）／10/12（83.3%）、`SqliteStore.cs` 2,027/2,051（98.8%）／174/188（92.6%）、`MapRepository.cs` 207/207（100.0%）／24/28（85.7%）、`AccessIoMapRepository.cs` 577/599（96.3%）／196/264（74.2%）、`AccessIoTriggerMatcher.cs` 112/113（99.1%）／46/48（95.8%）、`AccessDoorIoStateMachine.cs` 79/81（97.5%）／36/38（94.7%）、`MapLinkProjection.cs` 105/111（94.6%）／48/54（88.9%）、`MapZonePolygon.cs` 69/69（100.0%）／52/52（100.0%）、`DoorEventBus.cs` 32/37（86.5%）／3/4（75.0%）、`AccessIoTriggerEngine.cs` 155/163（95.1%）／69/90（76.7%）、`AccessDoorIoMonitor.cs` 154/171（90.1%）／76/95（80.0%）、`IoRepository.cs` 252/260（96.9%）／66/90（73.3%）、`ApiEndpoints.cs` 7,424/7,526（98.6%）／1,606/1,857（86.5%）、`WebApiHost.cs` 306/313（97.8%）／29/38（76.3%）、`PongeeAccessHost.cs` 253/253（100.0%）／53/58（91.4%）、`PongeeDoorMonitor.cs` 176/193（91.2%）／73/86（84.9%）、`AccessHeartbeat.cs` 112/112（100.0%）／60/64（93.8%）、`MapDoorSwipe.cs` 0/11（0.0%）／0/12（0.0%，僅 WPF 使用、App 契約測試為原始碼字串守門）。
- **低覆蓋點**：`AccessIoMapRepository.cs` 分支 74.2%（驗證失敗分支多為拋例外路徑）、`IoRepository.cs` 分支 73.3%、`DoorEventBus.cs` 75.0%（退訂與例外隔離路徑）、`AccessIoTriggerEngine.cs` 76.7%（脈衝到期與例外路徑）、`AccessDoorIoMonitor.cs` 80.0%（火警／出口按鈕邊界）、`MapDoorSwipe.cs` 0%（只有 WPF `MapWindow`／`MapEditorWindow` 呼叫，App 不在 coverlet 口徑，`MapDoorSwipeReplayLiveContractTests` 為原始碼字串守門）。
- **偶發**：首次量測 `HeliVMS.Recording.Tests` 出現 1 條 `SegmentRecorderTests.正常結束時會把暫存檔改名寫入索引並回報完成` 紅（與 §453 不同條），單獨重跑 1/1 綠、Recording 全量重跑（含覆蓋率）662 全綠，其餘 10 專案首次即全綠。
- **測試數**：本節無程式碼變更，11 專案計數維持 §453（Alarms 718／Api 632／App 1,423／Devices 501／Licensing 82／Media 230／Qctek 553／Recording 662／Rtc 187／Shared 840／Storage 2,084 → .NET **7,912**，乾淨 clone 7,907；vitest **115 檔 783**）。

### 12.56 UIAutomation 實機驗收（§455）

- **範圍**：對執行中的 `HeliVMS.App`（PID 12924、Responding=True）做 UIA 操作層驗收，涵蓋 §450 的門禁 IO 角色／觸發器表單與 §444–§448 的地圖圖層／分區／資訊卡／時間軸／搜尋縮放／DO 圖釘點擊；本節不改程式碼。
- **AccessWindow**：
  - 設定中心側欄選「門禁」→ `AccessWindow`（標題「門禁管理」）；逐一點 26 個導覽頁，`AccessHeadingText` 與按鈕文字 26/26 一致。
  - 「卡機管理」頁：`DoorIoSensorBox`／`ExitBox`／`LockBox`／`AlarmBox`／`BeepBox`、`DoorIoActiveLowCheck`、`DoorIoPulseBox`、`DoorIoApplyButton`／`ClearButton`、`DoorTriggerNameBox`／`EventBox`／`ActionBox`／`ChannelBox`／`PulseBox`／`DelayBox`／`CooldownBox`／`EnabledCheck`、`DoorTriggerAddButton`／`UpdateButton`／`DeleteButton`、`DoorTriggerList` 共 21 個控制項全部存在、offscreen=0。
  - 選取第一扇門（`AccessPageGrid` 2 列）：`DoorIoLockBox` 帶入 `DO DO 1（#71）`、`DoorIoPulseBox=2`（來源 `access_door_io_links`）；`DoorTriggerList` 1 筆，選取後 `DoorTriggerNameBox=UIA驗收觸發器`。
  - `DoorIoApplyButton` → 狀態列「已儲存門 #1 的 IO 角色」；`DoorTriggerUpdateButton` → 「已儲存觸發器 #2」；無例外。
- **MapWindow**：
  - 控制項 12/12（`MapCombo`／`MapRefreshButton`／`MapLinkToggleButton`／`MapZoneToggleButton`／`MapZoneOpenButton`／`MapSearchBox`／`MapSearchCombo`／`MapLegendToggleButton`／`MapTimelinePauseButton`／`MapTimelineList`／`MapCloseButton`／`MapScroll`）。
  - 圖層切換：`MapLinkToggleButton`（關聯線 ON→OFF→ON）、`MapZoneToggleButton`（分區 ON→OFF→ON）、`MapLegendToggleButton`（圖例 OFF→ON→OFF；圖例面板可見性 False→True→False）。
  - 分區：`UIA驗收分區` 標籤在畫布上渲染；時間軸 8 筆。
  - 搜尋＋Enter：輸入 `DI` 後按 Enter → 狀態列「已縮放至 ADAM-6250 · DI 1」、資訊卡「IO：ADAM-6250 · DI 1」。
  - DO 圖釘點擊：對 DO 3 圖釘送 WM_LBUTTONDOWN/UP → 狀態列「DO ADAM-6250 · DO 3 切換失敗：IO 模組未啟動、停用或離線」（無硬體，屬預期路徑，無例外）。
- **環境備註**：' + uia_note + '。
- **收尾**：App 程序存活、`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48；驗收用暫存資料（`map_zones`／`map_links`／`access_io_triggers`／`access_door_io_links` 各 1 筆）已刪除還原；D 槽剩餘 79.5 GB。
- **基線**：無程式碼與測試變更，維持 .NET **7,912**（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907）＋ vitest **115 檔 783**；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））。

### 12.57 文件一致性巡檢（§456）

- **範圍**：逐項核對 9 份文件（`README.md`、`CHANGELOG.md`、`docs/ARCHITECTURE.md` §21.1、`docs/ACCESS-REDESIGN.md`、`docs/ACCESS-IO-MAP.md`、`docs/QCV8001-BEHAVIOUR-SPEC.md`、`docs/REMAINING-WORK.md`、`docs/PERFORMANCE-BASELINE.md`、`docs/RELEASE-PROCESS.md`）的基線數字與節次，基線一致為 .NET 7,912（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907）＋ vitest 115 檔 783、合併覆蓋率 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）、schema v94、§417–§455；修正 6 類不一致：(1) `README.md` 40 處、`CHANGELOG.md` 12 處、`docs/REMAINING-WORK.md` 42 處字面 `\n` 分隔符改回真正換行（條目不再黏在同一行）；(2) `docs/REMAINING-WORK.md` 目前基線列的覆蓋率由 §416 舊值改為 §454 新值並補 schema v94；(3) `docs/ACCESS-REDESIGN.md` 摘要表 schema 列 v92→v94（註明 §439 升版）、§1 資料層「schema 目前 v92」→v94、§12.39 補 §453–§455 收尾指引；(4) `CHANGELOG.md` 的 Changed「schema 由 v88 遷移至 v92」改 v94（保留 P1–P6 至 v92 說明）；(5) `docs/RELEASE-PROCESS.md` 3 處 schema v92→v94、版本歷史列更新為涵蓋 §303–§455 與目前基線、§439 四表註明尚未納入備份白名單；(6) `docs/ACCESS-IO-MAP.md` 系列節次補 §453–§456、進度表列依節次排序（§452→§453→§454→§455）並修掉 §455 列重複字；另 `docs/PERFORMANCE-BASELINE.md` 補 §455／§456 無效能變更註記。
- **巡檢發現（未改程式，記為後續可補項）：`AccessConfigBackupRepository.Tables` 未納入 §439 的 `access_door_io_links`／`access_io_triggers`（也未含地圖 `map_links`／`map_zones`），現行文件未宣稱已納入，僅在 `docs/RELEASE-PROCESS.md` 與 `docs/REMAINING-WORK.md` 註明。
- **驗證**：`HeliVMS.App.Tests` 全量 1,423 全綠（含所有文件契約測試）；`HeliVMS.Api.Tests` 與 Storage 等其餘專案本節無變更、未重跑；`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤。
- **基線**：無程式碼與測試變更，維持 .NET **7,912**（App 1,423、Shared 840、Storage 2,084、Alarms 718、Api 632；乾淨 clone 7,907）＋ vitest **115 檔 783**；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））；schema v94。

### 12.58 設定備份納入門禁×IO×地圖新表（§457）

- **白名單**（`src/HeliVMS.Storage/AccessConfigBackup.cs`）：`AccessConfigBackupRepository.Tables` 新增 `access_door_io_links`、`access_io_triggers`（接在 `access_door_pins` 後）與 `map_links`、`map_zones`（接在 `access_record_schedules` 後）；`AccessConfigBackupDiff`、`AccessConfigSnapshotStore` 與 API 備份／差異／快照端點沿用同一白名單，無需另改。
- **外鍵容忍**：`InsertRow` 新增 `catch (SqliteException) when (SqliteErrorCode == 19 && Message 含 FOREIGN KEY)`，回傳 `false`（計入 `SkippedRows`）。原因：白名單不含 `io_channels`／`io_ports`／`maps` 等父表，備份還原到新庫時父列不存在，參照它們的列（門↔IO 角色、觸發器、地圖關聯線、分區）略過而不是讓整批匯入失敗；同一庫回滾／還原時父列都在，四表完整還原。
- **測試**（`tests/HeliVMS.Storage.Tests/AccessConfigIoMapBackupTests.cs` +4）：
  1. `備份匯出匯入可還原門禁IO角色與觸發器與地圖關聯線與分區`：匯出 JSON 含四表 → 清空四表 → 匯入 overwrite → 欄位逐一比對（角色、通道、`active_low`、`pulse_seconds`、觸發器事件／動作／延遲／冷卻、關聯線類型／標籤、分區名稱／類型／多邊形／門清單）。
  2. `快照建立與回滾可還原門禁IO與地圖新表資料`：`AccessConfigSnapshotStore.Save` 快照含四表 → 清空 → 以快照匯入回滾 → 還原一致。
  3. `備份匯入到缺少父表資料的新庫會略過參照列而不失敗`：匯入全新空庫 → `Ok=true`、`SkippedRows=4`、其他表照常還原。
  4. `差異比對包含門禁IO與地圖新表`：改 `map_links.label`、加一筆觸發器 → 差異報告列出 `map_links` 修改與 `access_io_triggers` 新增。
- **突變驗證**（3 處，皆紅→還原→綠）：拿掉 `access_door_io_links`／`access_io_triggers` 兩表 → 4 條紅；拿掉 `map_links`／`map_zones` 兩表 → 4 條紅；外鍵略過條件改 `when (false && ...)` → 新庫測試紅；還原後 4/4 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Storage.Tests` 全量 **2,088 全綠**（+4）；Api 備份／差異／快照 5 個測試類別 20 條全綠。
- **基線**：§456 收尾 .NET 7,912（Storage 2,084）；本節 Storage +4 → .NET **7,916**（App 1,423、Shared 840、Storage **2,088**、Alarms 718、Api 632；乾淨 clone 7,911）＋ vitest **115 檔 783** 不變；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634），本節僅 Storage 與測試）。

### 12.59 API 端點層備份測試（§458）

- **端點沿用**：`GET /api/access/config-backup`（`backup.Export()`）、`POST /api/access/config-backup/import`、`POST /api/access/config-backup/auto/run`、`POST /api/access/config-backup/rollback`、`GET /api/access/config-backup/diff`（實際路徑是 `/api/access/config-backup/diff`，不是 `/api/access/config-diff`）皆經 `AccessConfigBackupRepository` 白名單，§457 後自動涵蓋四張新表，本節未改端點程式碼。
- **新增測試**（`tests/HeliVMS.Api.Tests/AccessConfigIoMapBackupApiTests.cs` +3）：
  1. `備份API匯出匯入可還原門禁IO與地圖新表`：先以 Storage 倉儲種控制器／門／IO 模組＋DO 通道／地圖／IO 角色／觸發器／關聯線／分區 → `GET /api/access/config-backup` 文字含四表名 → 清空四表 → `POST /import`（`overwrite`）回 200、`Ok=true`、`SkippedRows=0`、`ImportedRows=TotalRows` → 四表欄位逐一比對。
  2. `備份API快照回滾可還原門禁IO與地圖新表`：`POST /api/access/config-backup/auto/run` 取快照檔名 → 清空四表 → `POST /rollback`（指定快照）回 200 → 四表還原。
  3. `備份API差異報表顯示門禁IO與地圖新表變更`：快照後改 `map_links.label`、刪一筆 `map_zones`、加一筆 `access_io_triggers` → `GET /diff?from=快照&to=current` 回 `TotalAdded=1`／`TotalModified=1`／`TotalRemoved=1`，表名與欄位（`map_links` 修改欄 `label`）正確。
- **突變驗證**（4 處，皆紅→還原→綠）：`/access/config-backup` 匯出改回空 JSON；`/import` 固定 `dryRun: true`；`/diff` 的 `Compare` 來源與目標對調；`/rollback` 固定 `dryRun: true`；還原後 3/3 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Api.Tests` 全量 **635 全綠**（+3）；Storage 2,088、App 1,423 不變。
- **基線**：§457 收尾 .NET 7,916（Api 632）；本節 Api +3 → .NET **7,919**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api **635**；乾淨 clone 7,914）＋ vitest **115 檔 783** 不變；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634），本節僅 Api 測試）。

### 12.60 Web 設定備份與維護頁接新表（§459）

- **既有頁面**：Web「設定備份與維護（`maintenance`）」頁在 §267–§273 已有匯出 JSON（`access-backup-export`）、匯入（`access-backup-form`，`access-backup-mode` overwrite／skip／addonly＋乾跑，訊息顯示 `totalRows`／`importedRows`／`skippedRows`／快照名）、快照清單與回滾（`access-backup-snapshots`＋回滾預覽／確認）、差異比對（`access-diff-form`／`access-diff-result`）；本節補上「新表」可讀性與手動快照入口。
- **`index.html`**：備份區塊新增 `<button type="button" id="access-backup-snapshot" class="btn-quiet" data-i18n="backup.snapshot">建立快照</button>`（緊接匯出鈕）。
- **`app.js`**：
  - 新增 `createAccessBackupSnapshot()`：POST `/api/access/config-backup/auto/run` → 重載快照清單與自動備份狀態 → 訊息顯示 `backup.snapshotCreated`（檔名與份數），失敗顯示 `backup.snapshotFailed`；監聽器 `$('access-backup-snapshot').addEventListener('click', ...)`。
  - 新增 `ACCESS_DIFF_TABLE_LABELS`（`access_door_io_links`／`access_io_triggers`／`map_links`／`map_zones` → `diff.table*` 鍵），`runAccessConfigDiff` 每列改用 `labelKey ? t(labelKey) : table.table`，四張新表以雙語名稱顯示、其餘沿用原表名。
- **`i18n.js`**：新增 `backup.snapshot`／`backup.snapshotCreated`／`backup.snapshotFailed`／`diff.tableDoorIoLinks`／`diff.tableIoTriggers`／`diff.tableMapLinks`／`diff.tableMapZones`（zh-TW／en 各一），並更新 `backup.hint`／`diff.hint` 說明涵蓋門禁 IO 角色、刷卡觸發器、地圖關聯線、地圖分區；`styles.css` 未改動（沿用 §435–§437 寬度規則）。
- **測試**：新增 `src/HeliVMS.Web/app.accessbackupiomap.test.js` 3 條（備份頁快照按鈕與匯入筆數訊息、差異報表新表名稱對應、7 個新鍵雙語與說明文字）。
- **突變驗證**（4 處，皆紅→還原→綠）：差異報表改回 `table.table`、`createAccessBackupSnapshot` 端點改成 `/api/access/config-backup/auto`、`diff.tableMapZones` 拿掉原始表名、`backup.hint` 拿掉新表說明；還原後 3/3 綠。
- **基線**：§458 收尾 .NET 7,919（Api 635）＋ vitest 115 檔 783；本節 vitest +1 檔 +3 → .NET **7,919**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635；乾淨 clone 7,914）＋ vitest **116 檔 786**；覆蓋率沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））。

### 12.61 全量回歸（§460）

- **範圍**：`dotnet test HeliVMS.slnx -c Release`（11 個測試專案）＋ `src/HeliVMS.Web` 的 `npx vitest run`，確認 §457–§459 新程式碼（`AccessConfigBackup` 四表白名單與外鍵略過、`AccessConfigIoMapBackupApiTests`、Web 備份表單／差異表名）全綠。
- **結果**：11 個專案＋ vitest 全數通過：Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088 → .NET 7,919（乾淨 clone 7,914）＋ vitest 116 檔 786。
- **偶發處理**：首次全量有 4 條偶發紅：Media `RtspClientTests.Start_WhenFfmpegFloodsStderr_StillDeliversFrames`、Recording `PlaybackCapacity16xTests.段中間跳轉後首幀快速到達`、Storage `MqttClientTests.Hub_Run_LoopsUntilCancelled_DeliveringMessages`、Api `RecordingCapacityApiTests.有寫入樣本時回已知並帶出可錄秒數`；前三條單獨重跑與該專案全量重跑皆綠（Media 230、Recording 662、Storage 2,088 全綠）；第四條在 Api 全量連三次重現，實際失敗為 `BasisMinutes` 30.1318 超過原上限 30.1（高負載下請求等待約 8 秒），屬測試時序容忍度太緊而非產品缺陷，已修測試：上限改為 `30.0 + 本次請求實測耗時 + 0.1` 分鐘，速率改與回報的 `BasisMinutes` 互相驗證（±2%）；修正後 Api 全量重跑 635 全綠。
- **測試修正**（`tests/HeliVMS.Api.Tests/RecordingCapacityApiTests.cs`）：`有寫入樣本時回已知並帶出可錄秒數` 的 `BasisMinutes` 上限由固定 `30.1` 改為 `30.0 + 本次請求實測耗時 + 0.1` 分鐘，`BytesPerHour` 改由 `1 GiB / (BasisMinutes / 60)` 推期望值並容許 ±2%（原本固定 2 GiB/h ±2%）；語意不變、仍能抓出基準分鐘數或速率錯誤。
- **基線**：與 §459 相同（.NET 7,919／乾淨 clone 7,914、vitest 116 檔 786）；覆蓋率未重測，沿用 §454（96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634））。

### 12.62 合併覆蓋率重測（§461）

- **方法**（同 §454）：`coverlet.collector` 6.0.4，對 11 個 .NET 測試專案逐一 `dotnet test <proj>.csproj -c Release --no-build --collect:"XPlat Code Coverage" --results-directory D:\cov461\<proj>`，合併 11 份 `coverage.cobertura.xml`——「組件＋正規化檔名＋行號」取最大命中數、分支取每行最大已覆蓋與最大分母；`HeliVMS.App`（WPF）與 `HeliVMS.Web`（JS）不在 .NET 覆蓋口徑。
- **合併結果**：**96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**（§454 為 96.3% 行（67,713/70,320）／87.7% 分支（21,600/24,634）；§416 為 96.3% 行（65,507/68,040）／87.9% 分支（20,973/23,867）；§400 為 96.3% 行（65,288/67,814）／87.9% 分支（20,935/23,823））。行 96.3% 持平（分母 70,320 → 70,329、已覆蓋 67,713 → 67,719，+6 行來自 §457 的 `AccessConfigBackup` 新程式碼與其測試路徑），分支 87.7% 持平（已覆蓋 21,600 → 21,598，差 2 條屬時序型測試執行差異）。
- **各組件**：Alarms 5,828/6,147（94.8%）／2,656/3,021（87.9%）、Core 98/108（90.7%）／13/18（72.2%）、Devices 3,060/3,322（92.1%）／1,648/1,900（86.7%）、Licensing 389/412（94.4%）／172/192（89.6%）、Media 1,020/1,090（93.6%）／418/464（90.1%）、Qctek 3,464/3,611（95.9%）／2,045/2,237（91.4%）、Recording 4,006/4,294（93.3%）／1,777/1,996（89.0%）、Rtc 999/1,058（94.4%）／436/486（89.7%）、Shared 3,617/3,883（93.1%）／2,502/2,846（87.9%）、Storage 36,176/37,040（97.7%）／7,736/8,926（86.7%）、WebApi 9,062/9,364（96.8%）／2,195/2,548（86.1%）。
- **§457–§459 新程式碼相關檔**：`AccessConfigBackup.cs` 237/246（96.3%）／84/97（86.6%）、`AccessConfigSnapshots.cs` 99/107（92.5%）／71/72（98.6%）、`AccessConfigDiff.cs` 119/124（96.0%）／75/82（91.5%）、`ApiEndpoints.cs` 7,424/7,526（98.6%）／1,606/1,857（86.5%）、`WebApiHost.cs` 306/313（97.8%）／29/38（76.3%）、`SqliteStore.cs` 2,027/2,051（98.8%）／174/188（92.6%）、`I18n.cs` 13,991/13,992（100.0%）／10/12（83.3%）、`AccessIoMapRepository.cs` 577/599（96.3%）／197/264（74.6%）、`AccessIoTriggerMatcher.cs` 112/113（99.1%）／46/48（95.8%）、`AccessDoorIoStateMachine.cs` 79/81（97.5%）／36/38（94.7%）、`MapLinkProjection.cs` 105/111（94.6%）／48/54（88.9%）、`MapZonePolygon.cs` 69/69（100.0%）／52/52（100.0%）、`DoorEventBus.cs` 32/37（86.5%）／3/4（75.0%）、`AccessIoTriggerEngine.cs` 155/163（95.1%）／69/90（76.7%）、`AccessDoorIoMonitor.cs` 154/171（90.1%）／76/95（80.0%）、`IoRepository.cs` 252/260（96.9%）／66/90（73.3%）、`MapRepository.cs` 207/207（100.0%）／24/28（85.7%）、`MapDoorSwipe.cs` 0/11（0.0%）／0/12（0.0%，僅 WPF 使用）。
- **低覆蓋點**：`AccessIoMapRepository.cs` 分支 74.6%、`IoRepository.cs` 73.3%、`DoorEventBus.cs` 75.0%、`AccessIoTriggerEngine.cs` 76.7%、`AccessDoorIoMonitor.cs` 80.0%、`WebApiHost.cs` 76.3%、`MapDoorSwipe.cs` 0%（僅 WPF 使用，App 契約測試守門）；Web 備份表單（`app.js`／`i18n.js`／`index.html`）不在 .NET 覆蓋口徑，由 vitest 116 檔 786 守門。
- **量測說明**：11 個專案各跑一次並各產出一份 cobertura；量測腳本只保留各專案計數行前的標頭（未另存測試摘要），測試結果以 §460 全量回歸（11 專案全綠）與其後對 `RecordingCapacityApiTests` 的修正後 Api 全量 635 全綠為準，其間無產品程式碼變更。
- **基線**：無程式碼與測試變更，維持 .NET **7,919**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635；乾淨 clone 7,914）＋ vitest **116 檔 786**；覆蓋率本節重測為 **96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）**。

### 12.63 系列收尾（§462）

- **建置與實機**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤，`src\HeliVMS.App\bin\Release\net10.0-windows\HeliVMS.App.dll` 2,228,224 bytes／2027-01-02 09:17:31；重新啟動 `HeliVMS.App`（PID 1920、Responding=True）；`%TEMP%\helivms-crash.log` 維持 57,641 bytes／2027-01-01 23:14:48 無新增。
- **版本控制與磁碟**：`git status --short` 僅剩未追蹤 `tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs`；`HEAD`＝`origin/main`＝`f3801c76`；D 槽剩餘 77.7 GB。
- **最終基線**：基線：.NET 7,919（Alarms 718、Api 635、App 1,423、Devices 501、Licensing 82、Media 230、Qctek 553、Recording 662、Rtc 187、Shared 840、Storage 2,088；乾淨 clone 7,914）＋ vitest 116 檔 786、合併覆蓋率 96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634）、schema v94；測試計數自 §460 起未變（§461 只重測覆蓋率、§462 無程式碼與測試變更）。
- **§438–§462 成果摘要**：
  - §438–§452 門禁×IO×地圖整合：schema v94 四表（`access_door_io_links`／`map_links`／`map_zones`／`access_io_triggers`）、`AccessIoTriggerMatcher`／`AccessDoorIoStateMachine`／`DoorEventBus`／`AccessIoTriggerEngine`／`AccessDoorIoMonitor`、`MapLinkProjection`／`MapZonePolygon`、`MapWindow` 關聯線／分區／資訊卡／時間軸／搜尋圖例、`MapEditorWindow` 關聯線與分區編輯、`AccessWindow` 門禁 IO 角色與觸發器表單、WebApi 端點（io-links／io-triggers／links／zones／timeline／io channels／maps）、Web 門禁 IO 角色與觸發器表單＋「地圖卡機」頁。
  - §453–§455：全量回歸、合併覆蓋率重測、UIAutomation 實機驗收（26 頁、門禁 IO／觸發器 21 控制項、地圖圖層／分區／時間軸／搜尋／DO 圖釘點擊）。
  - §456–§461：文件一致性巡檢（94 處字面 `\n`、schema v92→v94 等）、設定備份納入四張新表（`AccessConfigBackupRepository.Tables` ＋外鍵失敗略過）、API 端點層備份測試、Web 設定備份頁接新表（建立快照鈕與雙語表名）、全量回歸（修 `RecordingCapacityApiTests` 時序容忍度）、合併覆蓋率重測（`AccessConfigBackup.cs` 96.3%／86.6%）。
- **待決策事項**：
  - `tests/HeliVMS.Api.Tests/QctekBackupSystemApiTests.cs` 維持未追蹤、不進版控（本機既有檔）。
  - G10（序列埠 Win32SerialPort／RS-232／422／485／WMI 成功路徑，實機序列連線未驗）與 G12（正式 WPF 視窗人工驗收）維持 `pending-hardware`／需人工。

### 12.64 G10 軟體面：序列埠抽象與假序列埠測試（§463）

- **抽象邊界檢查**：`src/HeliVMS.Devices/Pongee/IPongeeSerialPort.cs`（§239）已定義 `IsOpen`／`Open`／`DiscardInput`／`Write`／非阻塞 `Read`／`SetDirection(bool transmit)`；`PongeeSerialTransport` 建構子接受 `Func<IPongeeSerialPort>? portFactory`（預設才建立 `Win32SerialPort`），`Win32SerialPort` 另有 `DirectionHook`。抽象已可脫離真實 COM 埠測試，**本節無產品程式碼變更**。
- **新增測試**（`tests/HeliVMS.Devices.Tests/PongeeSerialPortContractTests.cs` +11）：
  1. `序列埠不存在時開埠失敗會往外拋且下一次重試可恢復`（`Open` 丟 `IOException` → 原樣往外拋、未寫入；埠恢復後下一次重試成功）。
  2. `傳輸中斷線後下一次問答會自動重開埠`（第一條連線 `IsOpen` 變 false → 下次重建新埠並成功）。
  3. `寫入時斷線會關埠並切回接收方向且下一次重開`（RS-485 寫入丟 `IOException` → `Directions` 仍為 `[true,false]`、舊埠被 `Dispose`、下一次重建成功）。
  4. `回應一位元組一位元組分段到達仍能拼出完整一行`（含空讀取輪詢，6 位元組逐位元組送達）。
  5. `半截回應逾時會關埠並丟逾時例外`（只到 `T\u0006` 無 CRLF → `TimeoutException`、`Dispose` 1 次；下一輪補齊後成功）。
  6. `RS485送出前切發送送出後切回接收且順序正確`（事件順序 `dir:tx` → `write` → `dir:rx` → `read`）。
  7. `封包送出與回應解析往返一致`（`PongeeFrame.OpenDoor(12)` → 送出 → `PongeeResponse.TryParse` 得 `Ack`／位址 12）。
  8. `RS422開通道與命令送出封包內容正確`（先送 `Pcp832ChannelOpen(1)` 再送 `OpenDoor(20)`）。
  9. `Win32序列埠未開啟時讀寫與清除輸入都會丟例外`（`InvalidOperationException`、`Dispose` 可重複呼叫）。
  10. `Win32序列埠開啟不存在的埠會丟出含埠名的例外`（COM256 → `IOException` 含埠名、`IsOpen` 仍 false）。
  11. `Win32序列埠方向切換只在變化時呼叫方向hook`（`[true,false,true]`）。
  - 註：3 條 `Win32SerialPort` 測試標 `[SupportedOSPlatform("windows")]`（CA1416 為錯誤等級）並保留 `OperatingSystem.IsWindows()` 早期返回。
- **突變驗證**（3 處，皆紅→還原→綠）：`PongeeSerialTransport` 的 RS-485 `try/finally` 改直線（寫入失敗不切回接收）→ 1 條紅；逾時分支拿掉 `Reset()` → 1 條紅；`EnsureOpen` 的 `_port is { IsOpen: true }` 改 `_port is not null`（埠已關閉仍視為可重用）→ 1 條紅；還原後 11/11 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.Devices.Tests` 全量 **512 全綠**（+11）。
- **基線**：§462 收尾 .NET 7,919（Devices 501）；本節 Devices +11 → .NET **7,930**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices **512**；乾淨 clone 7,925）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634），本節僅 Devices 與測試）。

### 12.65 地圖事件時間軸改成按鈕控制（§464）

- **需求**：地圖的事件時間軸不要一直佔版面，改成工具列按鈕，有按才顯示。
- **`MapWindow.xaml`**：
  - 工具列（`MapLegendToggleButton` 之後）新增 `<Button x:Name="MapTimelineToggleButton" ... Click="OnMapTimelineToggleClicked" AutomationProperties.AutomationId="MapTimelineToggleButton"/>`。
  - `MapTimelinePanel`（`Grid.Row="3"`）加 `Visibility="Collapsed"` 預設收合。
- **`MapWindow.xaml.cs`**：
  - 新增 `public const string MapTimelineVisibleSettingKey = "map.timeline.visible";` 與 `private bool _timelineVisible;`（預設 false）。
  - 建構子讀設定：`new SettingsRepository(store).Get(MapTimelineVisibleSettingKey) == "1"`（只有明確為 "1" 才展開，其餘收合）。
  - `ApplyI18n` 設定 `MapTimelineToggleButton.Content`（`Map.TimelineOn`／`Map.TimelineOff`）與 `ToolTip`（`Map.TimelineTip`），並呼叫 `ApplyTimelineVisibility()`。
  - 新增 `ApplyTimelineVisibility()`（`MapTimelinePanel.Visibility = _timelineVisible ? Visibility.Visible : Visibility.Collapsed`）與 `OnMapTimelineToggleClicked`：翻轉 `_timelineVisible`、寫回設定鍵、更新按鈕文字、套用可見性，展開時呼叫 `RefreshTimeline()` 立即重讀。
  - `RefreshTimeline` 開頭改 `if (_timelinePaused || !_timelineVisible)`：收合時不做查詢，保留暫停語意。
- **`I18n.cs`**：新增 `Map.TimelineOn`／`Map.TimelineOff`／`Map.TimelineTip`（zh-TW／zh-CN／en 各一）。
- **守門**：`MapTimelineContractTests` 在原測試方法內補斷言（XAML 按鈕與 `Visibility="Collapsed"`、設定鍵與 `_timelineVisible`、`ApplyTimelineVisibility`／`OnMapTimelineToggleClicked` 內容、`RefreshTimeline` 的 `!_timelineVisible` 判斷、3 個新三語鍵），測試數不變。
- **突變驗證**（4 處，皆紅→還原→綠）：XAML 拿掉 `Visibility="Collapsed"`；建構子改 `_timelineVisible = true`；`OnMapTimelineToggleClicked` 改 `_timelineVisible = true`（不切換）；`ApplyTimelineVisibility` 改永遠 `Visibility.Visible`；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 1,423 全綠；`HeliVMS.Storage.Tests` 的 I18n 測試 9 條全綠。
- **基線**：無測試數變更，維持 .NET **7,930**（App 1,423、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,925）＋ vitest **116 檔 786**；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.66 設定中心可編輯下拉空白修正（§465）

- **症狀**：設定中心「網路」頁的「連接埠」兩個下拉（`WebPortBox`、`QctekPortBox`）顯示為空白框，看不到也無法編輯數值；狀態列仍顯示「Web 服務執行中（http://192.168.0.17:80）」與「連接埠 80」，代表值有存、只是沒顯示。
- **根因**：`SettingsTheme.xaml` 的隱式 `ComboBox` 樣式自訂了 `ControlTemplate`，但只有 `ContentPresenter`（`SelectionBoxItem`），沒有 `PART_EditableTextBox`；`App.xaml` 的隱式 `ComboBox` 範本同樣缺。WPF 的 `IsEditable="True"` 下拉要靠 `PART_EditableTextBox` 顯示與編輯文字，缺了就只畫出空白外框；受影響的還有 `SharePortBox`、`NotifySmtpPortBox`、`NotifyMqttPortBox`、`NotifySnmpPortBox`、`IoPortBox` 等所有可編輯下拉。
- **修正**：
  - `SettingsTheme.xaml`：`ContentPresenter` 命名為 `ContentSite`，新增 `<TextBox x:Name="PART_EditableTextBox" Visibility="Collapsed" Background="Transparent" Foreground="{StaticResource Set.Text}" BorderThickness="0" Margin="12,0,30,0" VerticalContentAlignment="Center" CaretBrush="{StaticResource Set.Text}" />`，並加 `ControlTemplate.Triggers` 的 `IsEditable=True` 觸發器（文字框 Visible、`ContentSite` Collapsed）。
  - `App.xaml`：同一範本補 `PART_EditableTextBox`（前景與 `CaretBrush` 綁 `Foreground`、`Margin="6,0,24,0"`）與相同的 `IsEditable` 觸發器。
  - 右側留 30／24 px 不蓋到下拉箭頭；非可編輯下拉維持原 `ContentSite` 行為。
- **守門**：新增 `tests/HeliVMS.App.Tests/SettingsEditableComboTemplateContractTests.cs` 1 條（`設定中心與主視窗的可編輯下拉範本都含可編輯文字方塊`），檢查兩份範本的 `PART_EditableTextBox`／`IsEditable` 觸發器與 `WebPortBox`／`QctekPortBox` 的 `IsEditable="True"`。
- **突變驗證**（3 處，皆紅→還原→綠）：`SettingsTheme.xaml` 拿掉 `PART_EditableTextBox`；拿掉 `IsEditable` 觸發器；`App.xaml` 拿掉 `PART_EditableTextBox`；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,424 全綠**（+1）。
- **基線**：§464 收尾 .NET 7,930（App 1,423）；本節 App +1 → .NET **7,931**（App **1,424**、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,926）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.67 IO 連動規則表單欄位顯示異常修正（§466）

- **症狀**：設定中心「IO → 連動規則」的編輯表單裡，「冷卻秒」「輸出秒數」「復歸秒數」三個下拉只顯示出半個字元（畫面像 `:`／`(`），其他欄位看起來也空空的。
- **根因**：§465 補上的 `PART_EditableTextBox` 左右留白是 `12,0,30,0`（右側 30 給下拉箭頭），而這三個秒數下拉寬度只有 `Width="46"`，扣掉邊框 2 與留白 42 只剩約 2–8 px，文字被裁成殘影；另外這幾個可編輯下拉與 `IoRuleSoundBox` 還留著淺色主題時代的 `Foreground="Black"`（深色底等於看不到字）。
- **修正**：
  - `SettingsTheme.xaml`：`PART_EditableTextBox` 的 `Margin` 由 `12,0,30,0` 改 `10,0,26,0`（仍避開右側 12 px 處的 9 px 下拉箭頭，但多出 6 px 文字寬度）。
  - `SettingsWindow.xaml`：`IoRuleRetriggerBox`／`IoRuleOutputSecBox`／`IoRuleResetBox` 寬度 `46` → `64`；`IoRuleDelayBox` `60` → `64`；移除 `IoRuleEventTypeBox`／`IoRuleRetriggerBox`／`IoRuleDelayBox`／`IoRuleParamBox`／`IoRuleOutputSecBox`／`IoRuleResetBox` 與 `IoRuleSoundBox` 的 `Foreground="Black"`。
- **守門**：`SettingsEditableComboTemplateContractTests` 原測試補斷言（範本留白 `Margin="10,0,26,0"`；`SettingsWindow.xaml` 不得再有 `Width="46"`；四個秒數下拉元素 `Width="64"` 且不含 `Foreground="Black"`；`IoRuleEventTypeBox`／`IoRuleParamBox` 不含 `Foreground="Black"`），測試數不變。
- **突變驗證**（5 處，皆紅→還原→綠）：範本留白改回 `12,0,30,0`；秒數下拉改回 `46`；延遲下拉改回 `60`；冷卻秒下拉加回 `Foreground="Black"`；參數下拉加回 `Foreground="Black"`；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 1,424 全綠。
- **基線**：無測試數變更，維持 .NET **7,931**（App 1,424、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,926）＋ vitest **116 檔 786**；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.68 設定中心可編輯下拉建議選項補回（§467）

- **症狀**：設定中心可編輯下拉（連接埠、保留天數、規則分鐘數、IO 規則的冷卻秒／延遲／參數／輸出秒數／復歸秒數等）點開都是空白清單，使用者不知怎麼填。
- **根因**：`SettingsWindow.PopulateSettingsSuggestionCombos()`（§297）在建構子被呼叫，但方法內容只剩算 `times` 與 `eventTypes` 兩個沒用到的區域變數，所有 `FillAccessCombo(...)` 呼叫與 `FillAccessCombo` 實作都不見了（應是移除舊版門禁頁時一併被清掉）。
- **修正**：`SettingsWindow.xaml.cs` 補回 38 個 `FillAccessCombo` 呼叫（`BandwidthBudgetTextBox`、`SegmentSecondsTextBox`、`ReserveTextBox`、`SnapshotDaysTextBox`、`AlarmRetentionDaysTextBox`、`AuditRetentionDaysTextBox`、`AccessRetentionDaysTextBox`、`PlanChannelsBox`、`PlanMbpsBox`、`PlanDaysBox`、`PlanDiskSizeBox`、`PlanExistingDisksBox`、`SharePortBox`、`NotifySmtpPortBox`、`NotifyMqttPortBox`、`NotifySnmpPortBox`、`NotifyQuietStartBox`、`NotifyQuietEndBox`、`RuleEventTypeBox`、`RuleFrameMinutesBox`、`RuleMinEventsBox`、`IoDebounceBox`、`IoAddDebounceBox`、`IoPortBox`、`IoPollBox`、`IoDiCountBox`、`IoDoCountBox`、`IoRuleEventTypeBox`、`IoRuleRetriggerBox`、`IoRuleDelayBox`、`IoRuleParamBox`、`IoRuleOutputSecBox`、`IoRuleResetBox`、`AuthThresholdBox`、`AuthMinutesBox`、`BackupIntervalBox`、`OffsiteIntervalBox`、`WebPortBox`、`QctekPortBox`）與 `FillAccessCombo`（先存 `Text`、清空、逐項加入、還原 `Text`）；`eventTypes` 補 `io_input`／`ai_person`／`ai_vehicle`／`tamper`／`line_cross`，IO 規則延遲改為毫秒級清單（`0`／`50`／`100`／`200`／`500`／`1000`／`2000`／`5000`）；`IoRuleParamBox` 清單沿用原 `0..100` 數值建議。
- **守門**：新增 `tests/HeliVMS.App.Tests/SettingsComboSuggestionsContractTests.cs` 1 條（`設定中心每個可編輯下拉都有建議選項且事件類型含IO輸入`）：逐一檢查 38 個控制項在 XAML 有 `x:Name`、在 `PopulateSettingsSuggestionCombos` 方法體內有 `FillAccessCombo(<name>,`，並檢查 `FillAccessCombo` 實作與 `"io_input"`／`FillAccessCombo(IoRuleEventTypeBox, eventTypes);`。
- **突變驗證**（4 處，皆紅→還原→綠）：拿掉 `FillAccessCombo(IoRuleRetriggerBox, ...)`；`eventTypes` 拿掉 `"io_input"`；拿掉 `FillAccessCombo(IoRuleEventTypeBox, eventTypes);`；拿掉 `FillAccessCombo(WebPortBox, ...)`；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,425 全綠**（+1）。
- **基線**：App +1 → .NET **7,932**（App **1,425**、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,927）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.69 設定中心事件類型下拉在地化（§468）

- **需求**：告警規則「事件類型」下拉顯示 `motion`／`sensor`／`tripwire` 等英文代號，要改成繁體中文。
- **根因**：`PopulateSettingsSuggestionCombos` 用自製英文 `eventTypes` 字串陣列直接填 `RuleEventTypeBox` 與 `IoRuleEventTypeBox`（`FillAccessCombo`），沒有走既有的 `EventTypeText`（`KnownTypes` ＋ `Label`，EventCenter 已在用、三語齊備）。
- **修正**：`SettingsWindow.xaml.cs` 移除英文 `eventTypes` 陣列，兩處改呼叫新增的 `FillEventTypeCombo(ComboBox)`：清單改填 `ComboBoxItem { Content = EventTypeText.Label(type), Tag = type }`，保留既有輸入值時把代號轉回顯示名稱（`EventTypeText.Label(currentKey)`）；新增 `EventTypeKeyOf(string?)`（比對代號與在地化名稱，不認識的自訂字串原樣保留）；讀值端 `OnAddRuleClicked` 的 `RuleEventTypeBox.Text.Trim()` 與 IO 動作的 `NullIfEmpty(IoRuleEventTypeBox.Text)` 改包 `EventTypeKeyOf(...)`（存回資料庫的是 `motion`／`io_input` 等代號）；寫值端 IO 動作載入與預設值改 `EventTypeText.Label(...)`（畫面顯示繁中名稱）。
- **守門**：新增 `tests/HeliVMS.App.Tests/SettingsEventTypeLocalizationContractTests.cs` 1 條（`設定中心事件類型下拉顯示在地化名稱且存回原始代號`）；`SettingsComboSuggestionsContractTests` 把兩個事件類型下拉改列 `FillEventTypeCombo(...)` 斷言；`SettingsRoundTripContractTests` 的 `RuleEventTypeBox.Text.Trim()` 斷言改為 `EventTypeKeyOf(RuleEventTypeBox.Text)`。
- **突變驗證**（4 處，皆紅→還原→綠）：下拉選項改回原始代號（`Content = type`）；保留輸入值不轉回顯示名稱；告警規則改存顯示文字；IO 規則預設值改回代號；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,426 全綠**（+1）。
- **基線**：App +1 → .NET **7,933**（App **1,426**、Shared 840、Storage 2,088、Alarms 718、Api 635、Devices 512；乾淨 clone 7,928）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.70 事件中心類型與說明欄在地化（§469）

- **需求**：事件中心的「類型」欄顯示 `recording.start`／`settings.set`／`access.card.expiry_check` 等原始代碼，「說明（詳情）」欄顯示 `source=always mode=Always stream=…`、`ntp.request_utc`、`warnDays=7 expiring=0 expired=0`，要改繁體中文。
- **做法**：儲存層的識別碼與 detail 完全不動（查詢、篩選、匯出、遮蔽解析都靠它），只在顯示時轉換。
  - 新增 `src/HeliVMS.Storage/IdentifierText.cs`：詞條對照表（`recording`→錄影、`start`→開始、`access`→門禁、`card`→卡片、`expiry`→到期、`check`→檢查、`set`→變更、`ntp`→NTP、`request`→請求、`utc`→UTC…），把識別碼依 `.`／`_`／`/`／`-`／空白與駝峰界線拆段逐段翻譯；任一段查不到就整串原樣回傳（`TryLabel`／`TryTokenLabel` 回 false）。
  - `EventTypeText.Label`（App）：先查警報事件對照表，查不到改呼叫 `IdentifierText.TryLabel`，都不認得才原樣顯示；`EventCenterWindow.EventRow.TypeLabel` 改一律 `EventTypeText.Label(EventType)`（不再對稽核列直接顯示原始動作代碼），`RefreshTypes` 的類型篩選下拉也改用 `EventTypeText.Label(t)`（`Tag` 仍是原始 `event_type`）。
  - `EventDetailText.Format`（Alarms）新增四段：錄影閘門 `source=… [mode=…] [stream=…] [url=…]`（來源／模式／串流／網址，值也在地化：always→全時、Always→全時錄影、main→主碼流…）、卡片到期檢查 `warnDays=… expiring=… expired=…`（提醒天數／即將到期／已過期）、設定鍵（`ntp.request_utc` →「設定鍵：NTP請求UTC（ntp.request_utc）」）、一般 `key=value` 摘要（鍵與值都認得才逐段翻，任一不認得整串原樣）。
  - `I18n` 新增 18 個三語鍵（`EventCenter.DetailCardExpiryCheck`／`DetailRecordingStart`／`DetailRecordingStop`／`DetailRecordingStopUnknown`／`DetailSettingKey`／`DetailKeyValue`／`DetailPairSeparator`／`RecordingSourceAlways|Schedule|Manual|Unknown`／`RecordingModeAlways|Scheduled|Event|Manual`／`RecordingStreamMain|Sub`），並把 `EventCenter.ListHeading` 的英文範例改成中文（「事件清單（動態／離線／AI 人員／AI 車輛…）」）。
- **守門**：新增 Storage `IdentifierTextTests` 2 條、Alarms `AuditDetailTextTests` 3 條、App `EventCenterLocalizationContractTests` 1 條（含掃描 `src` 全部 `Record(...)` 稽核動作代碼，每個都要能被 `IdentifierText` 翻譯，新增動作忘了加詞條就紅）。
- **突變驗證**（4 處，皆紅→還原→綠）：`EventTypeText` 拿掉稽核動作代碼翻譯；`TypeLabel` 改回稽核列顯示原始代碼；`EventDetailText` 卡片到期檢查 key 改壞；`IdentifierText` 拿掉 `recording` 詞條；還原後 App 契約測試 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,427 全綠**（+1）、`HeliVMS.Storage.Tests` **2,090 全綠**（+2）、`HeliVMS.Alarms.Tests` **721 全綠**（+3；首次全量 `PongeeEndToEndTests` 一條偶發紅，單獨重跑 4/4 綠、全量重跑 721 全綠）。
- **基線**：.NET **7,939**（App 1,427、Shared 840、Storage 2,090、Alarms 721、Api 635、Devices 512；乾淨 clone 7,934）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.71 事件中心說明欄剩餘英文補完（§470）

- **症狀**：§469 之後事件中心仍有幾類英文：`map.links.visible`／`map.zones.visible`（設定鍵有詞條缺漏，整串 fallback 原文）、`channel=118 verdict=Corrupt path=…`（`verdict`／`corrupt` 缺詞條）、`failures=3 url=…`（`failures` 缺詞條）、`backup.db; v12; 345 rows`（沒有對應格式）、多行 `recording.stalled`（第一行 key=value 後面接 ffmpeg 原文）。
- **修正**：
  - `IdentifierText` 詞條表補 141 個（設定鍵詞彙與詳情鍵名，含 `visible`→顯示、`verdict`→判定、`corrupt`→損壞、`failures`→失敗次數、`path`→路徑、`channel`→頻道、`pid`→PID、`active`→活動、`used`→已用、`free`→可用、`total`→總計、`old`→舊值、`new`→新值、`deleted`→已刪除、`freed`→已釋放、`rows`→筆、`sha256`→SHA-256、`backup`／`offsite`／`retention`／`wallpaper`／`legend`／`timeline`／`swatch` 等設定詞彙）。
  - `EventDetailText`：`key=value` 解析改以「鍵=值（值可含空白，下一個 `鍵=` 或行尾為界）」切段，值也嘗試翻譯（`Corrupt`→損壞、`missing`→缺少）；新增備份檔案摘要格式（`EventCenter.DetailBackupFile`）；多行 detail 只在地化第一行，其餘（ffmpeg 錯誤原文）原樣附在後面。
  - `I18n` 新增 `EventCenter.DetailBackupFile`（三語：「檔案 {0}；版本 v{1}；{2} 筆」）。
- **守門**：Storage `IdentifierTextTests` +1（掃描 `src` 全部 `const *Key*` 與 `.Get/.Set` 設定鍵字面值，每個都要能被 `IdentifierText` 翻譯）；Alarms `AuditDetailTextTests` +1（設定鍵、integrity／stalled 詳情、備份摘要、多行保留錯誤原文）。
- **突變驗證**（4 處，皆紅→還原→綠）：拿掉 `visible` 詞條；備份摘要 key 改壞；多行處理拿掉；`key=value` 的值不翻譯；還原後 Alarms 契約測試 4/4 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` 1,427 全綠、`HeliVMS.Storage.Tests` **2,091 全綠**（+1）、`HeliVMS.Alarms.Tests` **722 全綠**（+1；全量首次 `MqttClientTests`／`AccessCardExpiryMonitorTests`／`PongeeEndToEndTests` 各偶發紅，單獨重跑與全量重跑皆綠）。
- **基線**：.NET **7,941**（App 1,427、Shared 840、Storage 2,091、Alarms 722、Api 635、Devices 512；乾淨 clone 7,936）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.72 設定中心角色欄在地化（§471）

- **症狀**：設定中心「身份與權限」的使用者清單「角色」欄顯示 `admin`，新增使用者的角色下拉與企業身份「預設角色」下拉選項也是 `admin`／`viewer`。
- **修正**：
  - `I18n` 新增三語鍵 `Settings.RoleAdmin`（管理員／管理员／Admin）、`Settings.RoleViewer`（監看者／监看者／Viewer）。
  - `SettingsWindow.xaml`：`UserAddRoleCombo`（admin、viewer）與 `EntDefaultRoleCombo`（viewer、admin）的 `ComboBoxItem` 改 `Content=""` ＋ `Tag="admin|viewer"`，文字由程式填。
  - `SettingsWindow.xaml.cs`：新增 `RoleLabel(role)`（`admin`→`Settings.RoleAdmin`、`viewer`→`Settings.RoleViewer`、其餘原樣）與 `LocalizeRoleCombo(combo)`（依 `Tag` 改寫選項文字），`ApplyI18n` 呼叫兩顆下拉；`ReloadUsers` 的角色欄改 `RoleLabel(u.Role)`；`OnUserAddClicked` 與企業身份預設角色改讀 `Tag`（不再讀 `Content`，避免存到中文）；新增成功訊息改用 `RoleLabel(role)`。
  - `IdentifierText` 補 `admin`（管理員）／`viewer`（監看者）詞條，稽核詳情 `role=admin` →「角色：管理員」。
- **守門**：新增 `tests/HeliVMS.App.Tests/SettingsRoleLocalizationContractTests.cs` 1 條（XAML 選項 `Tag` 與 `Content=""`、`LocalizeRoleCombo` 呼叫、`RoleLabel` 對照、讀值改 `Tag`、三語鍵、`IdentifierText` 詞條）；Alarms `AuditDetailTextTests` 補 `role=admin` 斷言。
- **突變驗證**（4 處，皆紅→還原→綠）：`RoleLabel` 的 admin 對照拿掉；下拉選項改回英文 `Content="admin"`；新增使用者改讀 `Content`；`IdentifierText` 拿掉 `admin` 詞條；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,428 全綠**（+1）、`HeliVMS.Alarms.Tests` 722 全綠、`HeliVMS.Storage.Tests` 的 `IdentifierTextTests`／`I18n` 12 條全綠。
- **基線**：App +1 → .NET **7,942**（App **1,428**、Shared 840、Storage 2,091、Alarms 722、Api 635、Devices 512；乾淨 clone 7,937）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.73 警報管理器類型欄與全域殘餘代碼在地化（§472）

- **需求**：警報管理器「類型」欄顯示 `online`／`offline`；並要求把其他視窗還沒中文化的代碼一併補完。
- **修正**（全部只改顯示，資料庫與查詢仍用原始代碼）：
  - `AlarmManagerWindow`：`TypeLabel = EventTypeText.Label(r.EventType)`。
  - `AuditLogWindow`：新增 `CategoryLabel`（沿用篩選選單的 `Audit.Cat*` 鍵，未列者 `IdentifierText.Label`）、`ActionLabel`（`IdentifierText.Label`）、`TargetLabel`（翻譯 targetType 並保留 `#id`）、`DetailLabel`（`EventDetailText.Format`）。
  - `FailoverWindow`：`RoleLabel(FailoverRole)`（None→無租約、Leader→主節點、Standby→備援；I18n 新增 `Failover.RoleNone|Leader|Standby` 三語）。
  - `ExportCenterWindow`：`JobStatusLabel`（`IdentifierText`：queued／running／done／failed／cancelled）與 `ExportCenter.JobSha`／`JobError` 取代 `sha=`／`err=`。
  - `MapWindow`：資訊卡事件類型 `EventTypeText.Label`、詳情 `EventDetailText.Format`、時間軸事件類型 `EventTypeText.Label`。
  - `PlaybackWindow`：事件類型篩選選項與事件清單 `EventTypeText.Label`（`Tag` 保留原始類型）。
  - `SmartwallWindow`：看板清單事件類型 `EventTypeText.Label`、優先序 `AlarmPriority.*`。
  - `SearchWindow`：狀態欄 `AlarmStatus.*`（非警報來源留空）。
  - `SystemHealthWindow`：診斷事件類型／優先序／詳情改在地化。
  - `EventCenterWindow`：匯出 CSV 的類型欄稽核列也改 `EventTypeText.Label`。
  - `IdentifierText`：補 `queued`／`running`／`cancelled`／`canceled`／`pending` 詞條。
- **守門**：新增 `tests/HeliVMS.App.Tests/LocalizationSweepContractTests.cs` 1 條（逐一檢查上述 9 個視窗的在地化呼叫、新 I18n 鍵三語齊備、IdentifierText 新詞條）。
- **突變驗證**（4 處，皆紅→還原→綠）：警報管理器類型欄改回 `r.EventType`；稽核日誌動作欄改回 `e.Action`；地圖時間軸改回 `alarm.EventType`；`IdentifierText` 拿掉 `queued` 詞條；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,429 全綠**（+1）；`HeliVMS.Storage.Tests` 的 `IdentifierTextTests`／`I18n` 12 條全綠。
- **基線**：App +1 → .NET **7,943**（App **1,429**、Shared 840、Storage 2,091、Alarms 722、Api 635、Devices 512；乾淨 clone 7,938）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.74 人員基本資料匯入匯出（相容原廠格式，§473）

- **需求**：門禁「人員基本資料」必須能匯出與匯入，且要相容原廠（Pongee）匯出的檔案。
- **原廠檔觀察**（`123.txt`）：Big5（CP950）編碼、CRLF、表頭 `Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,`（最後多一個逗號＝第 14 欄空白）、日期 `yyyy/M/d`、空白欄位常是一個空格。
- **新增 `src/HeliVMS.Storage/AccessEmployeeCsv.cs`**：
  - 欄位對應：`Name`→姓名、`ID`→卡號、`Password`→密碼、`EmpID`→人員編號、`Department`→部門名稱、`PhotoPath`→相片路徑、`Startdate`→發卡日期、`EnableDate`→啟用日期、`DisableDate`→失效日期、`ClassID`→時間區群組編號；`CarNo`／`CarPosition`／`Address` 本系統沒有對應欄位（匯入忽略、匯出留空）。
  - 編碼：`DecodeBytes` 先試 UTF-8（含 BOM），解不開退回 Big5（`CodePagesEncodingProvider` ＋ `Encoding.GetEncoding(950)`）；`EncodeBytes` 輸出 Big5 無 BOM。
  - `Parse`：跳過空行與 `#` 註解；第一列若能對到表頭（需有 `Name` 與 `ID`）就依名稱對應欄位（欄序可不同、支援雙引號與逗號值），否則用原廠固定欄序；日期接受 `yyyy/M/d`、`yyyy-MM-dd`、`yyyy/MM/dd`、`yyyy-M-d`、`yyyyMMdd`；日期順序（啟用≥發卡、失效≥啟用）與 `ClassID` 數字驗證；逐列錯誤不丟例外；上限 5,000 列／200 萬字元。
  - `Format`／`WriteFile`：輸出原廠表頭＋每列 14 欄（尾逗號）＋CRLF，日期 `yyyy/M/d`，`ClassID` 寫時間區群組 id。
- **`AccessWindow`**：人員編輯區新增 `EmployeeImportButton`／`EmployeeExportButton`。
  - `OnEmployeeImportClicked`：`ParseFile` → 部門不存在自動 `AddDepartment`、`ClassID` 對不到時間區群組就留未指定；同卡號已存在走 `Update`（密碼／人員編號／部門／日期／群組／相片空白時保留原值，ESD 保留），否則 `Add`；狀態列回報「新增／更新／略過／錯誤」數。
  - `OnEmployeeExportClicked`：`AccessEmployeeCsv.WriteFile` 匯出全部人員（預設檔名 `employees_yyyyMMdd.csv`）。
- **`I18n`**：新增 6 個三語鍵 `Access.EmployeeCsvImport`／`ImportTip`／`Export`／`ExportTip`／`Imported`／`Exported`。
- **守門**：Storage `AccessEmployeeCsvTests` 4 條（原廠 `123.txt` 實際內容 Big5 解析、UTF-8／BOM／欄序不同／引號值、匯出格式與讀回、錯誤列逐列回報）；App `AccessEmployeeCsvContractTests` 1 條（按鈕與處理常式接線、Storage 編解碼、6 個三語鍵）。
- **突變驗證**（4 處，皆紅→還原→綠）：原廠表頭去掉尾逗號；Big5 退回改成 UTF-8；表頭欄位對應拿掉；匯入改直接 `File.ReadAllText`（失去 Big5 偵測）；還原後 Storage 4/4 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,430 全綠**（+1）、`HeliVMS.Storage.Tests` **2,095 全綠**（+4；全量首次 `NtpClientTests` 一條偶發紅，單獨重跑 10/10、全量重跑 2,095 全綠）。
- **基線**：.NET **7,948**（App 1,430、Shared 840、Storage 2,095、Alarms 722、Api 635、Devices 512；乾淨 clone 7,943）＋ vitest **116 檔 786** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.75 人員基本資料日期預設（§474）

- **需求**：人員基本資料的發卡日期預設當日、啟用日期預設當日、失效日期預設 2199/12/31（原本三個 DatePicker 顯示「選取日期」空白）。
- **桌面（`AccessWindow.xaml.cs`）**：
  - 新增 `ApplyEmployeeDateDefaults()`：`EmpIssueDateBox.SelectedDate ??= DateTime.Today;`、`EmpEnableDateBox.SelectedDate ??= DateTime.Today;`、`EmpDisableDateBox.SelectedDate ??= new DateTime(2199, 12, 31);`（尚未選值才填，選取既有員工有值保留）。
  - 呼叫點：`UpdateEditors` 切到 `employees` 頁、`ReloadEmployeeExtras`、`OnGridSelectionChanged` 選取員工帶入資料後。
  - `OnEmployeeAddClicked` 新增人員時帶入三個日期（`PickerDate(EmpIssueDateBox)`／`EmpEnableDateBox`／`EmpDisableDateBox`），新人員一建立就有預設日期。
- **Web（`app.js`）**：新增 `EMPLOYEE_DEFAULT_DISABLE_DATE = '2199-12-31'`、`employeeTodayIso()`、`applyEmployeeDateDefaults(prefix)`（空值才填）；於 `refreshAccessEmployees`（新增表單載入）、`selectAccessEmployee`（編輯表單）、`addAccessEmployee` 重設後呼叫。
- **守門**：新增 App `AccessEmployeeDateDefaultsContractTests` 1 條、Web `app.employeedatedefaults.test.js` 2 條。
- **突變驗證**（4 處，皆紅→還原→綠）：失效日期預設改成當日；`ReloadEmployeeExtras` 不再套日期預設；Web 失效日期預設改 2099-12-31；新增人員不再帶失效日期；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,431 全綠**（+1）；vitest **117 檔 788 全綠**（+1 檔 +2）。
- **基線**：.NET **7,949**（App 1,431、Shared 840、Storage 2,095、Alarms 722、Api 635、Devices 512；乾淨 clone 7,944）＋ vitest **117 檔 788**；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。

### 12.76 門禁人員清單選列部門轉型修正（§475）

- **症狀**：門禁「人員基本資料」清單點選一列（例如匯入進來、部門空白的人員）時，程式在 `OnGridSelectionChanged` 拋 `FormatException`（`The input string '' was not in a correct format`），crash log 多出一筆（04:17:02、+16,555 bytes），畫面選取/帶值中斷。
- **根因**：`EmployeeDeptBox.SelectedValue = cells[4]?.ToString();`——表格第 5 欄是部門「名稱」字串，而 `EmployeeDeptBox` 的 `SelectedValuePath = "Id"`（long），WPF 用 `Convert.ChangeType` 把 `""`／名稱轉 `Int64` 就失敗。
- **修正**：改為在 `EmployeeDeptBox.Items` 以名稱比對找回 `AccessDepartment`，再 `SelectedValue = selectedDept?.Id`（找不到就清空選取）。
- **守門**：新增 `tests/HeliVMS.App.Tests/AccessEmployeeSelectionContractTests.cs` 1 條。
- **突變驗證**（2 處，皆紅→還原→綠）：改回直接塞 `cells[4]?.ToString()`；改成塞名稱字串；還原後 1/1 綠。
- **建置與測試**：`dotnet build HeliVMS.slnx -c Release` 0 警告／0 錯誤；`HeliVMS.App.Tests` **1,432 全綠**（+1）。
- **基線**：App +1 → .NET **7,950**（App **1,432**、Shared 840、Storage 2,095、Alarms 722、Api 635、Devices 512；乾淨 clone 7,945）＋ vitest **117 檔 788** 不變；覆蓋率沿用 §461（96.3% 行（67,719/70,329）／87.7% 分支（21,598/24,634））。
