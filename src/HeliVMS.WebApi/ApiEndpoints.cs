using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Net.WebSockets;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;
using Microsoft.Data.Sqlite;

namespace HeliVMS.WebApi;

/// <summary>
/// Command/query surface for the P0 local Web API (M117, section 14.3):
/// channels, paged events, forensic full-text, alarm board/summary + disposition
/// actions, POS query/reconciliation and the smart-wall board feed.
/// </summary>
public static class ApiEndpoints
{
    /// <summary>單次播放清單的時段上限（§14.3 串流）：避免一個請求產生無上限的清單。</summary>
    public static readonly TimeSpan MaxPlaylistWindow = TimeSpan.FromHours(24);

    /// <summary>讀取錄影檔前綴以切出初始化段的上限；ftyp＋moov 通常只有幾 KB。</summary>
    private const int InitPrefixBytes = 4 * 1024 * 1024;

    public sealed record Paged<T>(IReadOnlyList<T> Items, int Count);

    /// <summary>健康檢查回應（§140；§347 擴充磁碟／錄影保留／DB 大小／最近錯誤事件，舊欄位維持相容）。</summary>
    public sealed record HealthResponse(
        string Status,
        string Database,
        int Channels,
        long DatabaseBytes = 0,
        HealthDiskBody? Disk = null,
        HealthRetentionBody? Recording = null,
        IReadOnlyList<HealthErrorBody>? RecentErrors = null,
        string? CheckedAtUtc = null);

    public sealed record HealthDiskBody(string Name, string Format, long TotalBytes, long FreeBytes, double FreePercent);

    public sealed record HealthRetentionBody(
        long? MinFreeBytes,
        long RecordingsBytes,
        int RecordingsFiles,
        int FinalSegments,
        string? OldestSegmentStartUtc,
        string? NewestSegmentStartUtc);

    public sealed record HealthErrorBody(
        long Id,
        string OccurredAtUtc,
        string EventType,
        string Priority,
        string Detail);

    /// <summary>
    /// 中央站回傳的節點狀態（§14.1 #10，M295）。
    /// 刻意不含 <c>ApiKey</c>：列出節點不該把各子節點的金鑰再回吐給呼叫端。
    /// </summary>
    public sealed record CentralNodeStatusResponse(
        long Id,
        string Name,
        string BaseUrl,
        bool Enabled,
        string? NodeId,
        string? Version,
        int? Channels,
        bool? Online,
        string? LastSeenUtc,
        string? LastError);

    /// <summary>中央節點新增（M299／§14.1 #10）：名稱與位址必填，金鑰可空（子節點未開金鑰時）。</summary>
    public sealed record CentralNodeUpsertRequest(string Name, string BaseUrl, string? ApiKey, bool? Enabled);

    /// <summary>中央節點更新（M299）：未提供的欄位保持原值；有提供但空白者視為 400。</summary>
    public sealed record CentralNodeUpdateRequest(string? Name, string? BaseUrl, string? ApiKey, bool? Enabled);

    public sealed record SegmentListItem(long Id, int ChannelId, string Stream, DateTime StartUtc, DateTime? EndUtc, long SizeBytes, double? DurationSec, string Format, SegmentStatus Status, string? Sha256);
    public sealed record AckRequest(bool Acknowledged);
    public sealed record TriageRequest(string Priority, DateTime? DueUtc, string? Owner);
    public sealed record DispositionRequest(string Status, string? AssignedTo, string? Note);
    public sealed record PosReconResult(int Total, int Matched, int Unmatched, int Duplicates);

    /// <summary>POS 交易匯入（M93／§14.7 #8）：金額以分（cents）傳入，避免浮點誤差。</summary>
    public sealed record PosEventRequest(int DeviceId, string RegisterId, string TransactionNo, long AmountCents, DateTime OccurredAtUtc);

    /// <summary>POS 匯入結果：<c>Inserted=false</c> 代表同一交易在去重窗內已存在，回傳既有 Id。</summary>
    public sealed record PosIngestResult(long Id, bool Inserted);

    /// <summary>門禁刷卡事件匯入（M92／§14.7 #8）：direction 為 In／Out（大小寫不拘）。</summary>
    public sealed record DoorEventRequest(int DeviceId, int DoorId, string CardId, string Direction, bool Granted, string? Reason, DateTime OccurredAtUtc);

    /// <summary>門禁匯入結果：<c>Inserted=false</c> 代表同一刷卡在去重窗內已存在，回傳既有 Id。</summary>
    public sealed record DoorEventIngestResult(long Id, bool Inserted);

    /// <summary>遠端開門結果（§85）：Outcome 為 PongeeDoorOpenOutcome 的名稱。</summary>
    public sealed record AccessDoorOpenResponse(bool Opened, string Outcome, string Message, int OpenSeconds = 0);

    /// <summary>遠端開門請求（§181）：可選的開門原因（最多 <see cref="MaxReasonChars"/> 字元，前後空白會去掉）。</summary>
    public sealed record AccessDoorOpenRequest(string? Reason = null)
    {
        /// <summary>開門原因長度上限（§181）。</summary>
        public const int MaxReasonChars = 200;
    }

    /// <summary>卡號（§99）：日期以 ISO 字串回傳（null＝不設限）。</summary>
    /// <summary>
    /// 門禁控制器（§118；§239 追加序列埠參數）。<see cref="Transport"/>＝<c>tcp</c> 用 <c>Host</c>／<c>Port</c>；
    /// <c>serial</c> 用 <c>SerialPort</c>／<c>BaudRate</c>／<c>DataBits</c>／<c>Parity</c>／<c>StopBits</c>／
    /// <c>InterfaceMode</c>（rs232／rs422／rs485）／<c>StationAddress</c>（00–99）。
    /// </summary>
    public sealed record AccessDeviceBody(
        long Id,
        string Name,
        string Protocol,
        string Host,
        int Port,
        int PollMs,
        int TimeoutMs,
        bool Enabled,
        string Transport = "tcp",
        string? SerialPort = null,
        int BaudRate = 4800,
        int DataBits = 8,
        string Parity = "N",
        int StopBits = 1,
        string InterfaceMode = "rs232",
        int StationAddress = 0);

    /// <summary>門禁心跳狀態（§154）：控制器與刷卡機的最後一次存活結果（輪詢器寫入）。</summary>
    public sealed record AccessHeartbeatBody(
        string Kind,
        long TargetId,
        bool Online,
        string? LastOkUtc,
        string? LastAttemptUtc,
        int Missed,
        string? LastError,
        string? ChangedUtc);

    /// <summary>新增門禁控制器（§118）。</summary>
    public sealed record AccessDeviceRequest(
        string Name,
        string Host,
        int Port = 4001,
        string Protocol = "pongee_tcp",
        int PollMs = 500,
        int TimeoutMs = 2000,
        bool Enabled = true,
        string Transport = "tcp",
        string? SerialPort = null,
        int BaudRate = 4800,
        int DataBits = 8,
        string Parity = "N",
        int StopBits = 1,
        string InterfaceMode = "rs232",
        int StationAddress = 0);

    /// <summary>更新控制器設定（§120）；未給（null）的欄位沿用原值。</summary>
    public sealed record AccessDeviceUpdateRequest(
        string? Name = null,
        string? Host = null,
        int? Port = null,
        int? PollMs = null,
        int? TimeoutMs = null,
        bool? Enabled = null,
        string? Transport = null,
        string? SerialPort = null,
        int? BaudRate = null,
        int? DataBits = null,
        string? Parity = null,
        int? StopBits = null,
        string? InterfaceMode = null,
        int? StationAddress = null);

    /// <summary>
    /// 送出控制器管理命令（§259）：<c>command</c> 為命令名或 token（clock／ws、setholiday／hm、
    /// functioncode／fe／setup、dutycode、buffercounter／bc、inquiry／pi、timezone／zm、
    /// inquirytimezone／zi、floor／vm、pmcommand／pm、pmcommandover、broadcast／wp、dateadjust／ys）；
    /// <c>address</c> 省略時用控制器站號；<c>value</c>／<c>first</c>／<c>second</c> 依命令。
    /// </summary>
    public sealed record AccessDeviceCommandRequest(
        string? Command = null,
        int? Address = null,
        string? Value = null,
        int? First = null,
        int? Second = null);

    /// <summary>控制器管理命令的回應（§259）。</summary>
    public sealed record AccessDeviceCommandResponse(
        bool Sent,
        string Outcome,
        string Message,
        string? RawResponse);

    /// <summary>新增門（§118）。</summary>
    public sealed record AccessDoorCreateRequest(
        long DeviceId,
        int Address,
        string Name,
        string DefaultDirection = "In",
        bool Enabled = true,
        int OpenSeconds = AccessDoorRepository.DefaultOpenSeconds,
        int? CameraChannelId = null,
        long? AutoOpenGroupId = null,
        string? AntiPassbackMode = null,
        int? RepeatCardSeconds = null);

    public sealed record AccessDoorBody(
        long Id,
        long DeviceId,
        int Address,
        string Name,
        string DefaultDirection,
        bool Enabled,
        bool CompareCard,
        bool CompareTimezone,
        bool CompareValidity,
        long? TimeGroupId,
        long? FreeAccessGroupId,
        int OpenSeconds = AccessDoorRepository.DefaultOpenSeconds,
        int? CameraChannelId = null,
        int ClockOffsetSeconds = 0,
        string? LastTimeSyncUtc = null,
        long? AutoOpenGroupId = null,
        string? AutoOpenLastSlotUtc = null,
        bool AutoOpenActive = false,
        string AntiPassbackMode = "off",
        int RepeatCardSeconds = 0);

    /// <summary>
    /// 更新門的比對旗標與時段群組綁定（§115）；未給的欄位視為關閉／解除綁定。
    /// §121 追加名稱／方向／啟用：這三個未給（null）時沿用原值。
    /// </summary>
    public sealed record AccessDoorSettingsRequest(
        bool CompareCard = false,
        bool CompareTimezone = false,
        bool CompareValidity = false,
        long? TimeGroupId = null,
        long? FreeAccessGroupId = null,
        string? Name = null,
        string? DefaultDirection = null,
        bool? Enabled = null,
        int? OpenSeconds = null,
        int? CameraChannelId = null,
        int? ClockOffsetSeconds = null,
        long? AutoOpenGroupId = null,
        string? AntiPassbackMode = null,
        int? RepeatCardSeconds = null);

    /// <summary>
    /// 讀卡機／控制器參數（§238）：對應 Pongee <c>Door</c> 表的控制器屬性（<c>frmCtrProperty</c>）。
    /// 目前只存與顯示、不下發（下發等 <c>UploadReaderParameter</c> 封包到位）。
    /// <see cref="OpenSeconds"/> 是 <see cref="OpenSecCode"/> 換算後的秒數（0＝關閉、null＝持續）。
    /// </summary>
    public sealed record AccessReaderParamsBody(
        long DoorId,
        int OpenSecCode,
        double? OpenSeconds,
        int Watch,
        int WatchSeconds,
        int Safety,
        int TrialError,
        int RepeatCardTime,
        int Polling,
        int Support24G,
        int AntiCollision,
        string OpCard,
        int PersonMode,
        int DuressPerson,
        int DuressDoor,
        int NoAutoClear8700,
        int ErrorSave,
        string? CardSwitchTimezone,
        int AutoTimeSignal,
        int SavePushButton,
        int ShowName,
        int MultiController,
        string ConnectMode,
        int UploadTimeoutMs,
        int RevTimeoutMs,
        int CardDigits,
        string? ReaderType,
        int Channel,
        string? IpPhone,
        string? IpAddress,
        string? CardFormat,
        int KeypadLock,
        int CustomMessage,
        int AntiPassbackClear,
        int AutoClearHours,
        int LcdShowEmpId,
        int AdvancedTimeSignal,
        string? UpdatedUtc);

    /// <summary>
    /// 更新讀卡機參數（§238）：只改有給的欄位（<c>null</c>＝沿用原值）；字串欄位給空字串＝清除。
    /// </summary>
    public sealed record AccessReaderParamsPatch(
        int? OpenSecCode = null,
        int? Watch = null,
        int? WatchSeconds = null,
        int? Safety = null,
        int? TrialError = null,
        int? RepeatCardTime = null,
        int? Polling = null,
        int? Support24G = null,
        int? AntiCollision = null,
        string? OpCard = null,
        int? PersonMode = null,
        int? DuressPerson = null,
        int? DuressDoor = null,
        int? NoAutoClear8700 = null,
        int? ErrorSave = null,
        string? CardSwitchTimezone = null,
        int? AutoTimeSignal = null,
        int? SavePushButton = null,
        int? ShowName = null,
        int? MultiController = null,
        string? ConnectMode = null,
        int? UploadTimeoutMs = null,
        int? RevTimeoutMs = null,
        int? CardDigits = null,
        string? ReaderType = null,
        int? Channel = null,
        string? IpPhone = null,
        string? IpAddress = null,
        string? CardFormat = null,
        int? KeypadLock = null,
        int? CustomMessage = null,
        int? AntiPassbackClear = null,
        int? AutoClearHours = null,
        int? LcdShowEmpId = null,
        int? AdvancedTimeSignal = null);

    /// <summary>
    /// 門密碼（§240）：對應 Pongee <c>DoorKey</c> 的 <c>Pincode1..8</c>（每組 0001–9999、未設定＝null）。
    /// 目前只存與顯示、不下發（下發等 <c>UploadPin</c>／<c>ClearPin</c> 封包到位）。
    /// </summary>
    public sealed record AccessDoorPinsBody(
        long DoorId,
        string? Pin1,
        string? Pin2,
        string? Pin3,
        string? Pin4,
        string? Pin5,
        string? Pin6,
        string? Pin7,
        string? Pin8,
        int Count,
        string? UpdatedUtc);

    /// <summary>
    /// 自動班別（§249）：對應 Pongee <c>frmAutoClass</c>（勤務代碼、起迄 HH:mm、星期 1–127、啟用）。
    /// <see cref="Line"/> 是 <c>AutoClass.txt</c> 的顯示用格式（不下發、不寫檔）；<see cref="WeekdayText"/> 是中文呈現。
    /// </summary>
    public sealed record AccessAutoClassBody(
        long Id,
        string ClassCode,
        string StartTime,
        string EndTime,
        int WeekdayMask,
        string WeekdayText,
        string Line,
        bool Enabled,
        string? UpdatedAtUtc);

    /// <summary>新增自動班別（§249）。</summary>
    public sealed record AccessAutoClassRequest(
        string ClassCode,
        string StartTime,
        string EndTime,
        int WeekdayMask = 31,
        bool Enabled = true);

    /// <summary>更新自動班別（§249）；未給（<c>null</c>）的欄位沿用原值。</summary>
    public sealed record AccessAutoClassUpdateRequest(
        string? ClassCode = null,
        string? StartTime = null,
        string? EndTime = null,
        int? WeekdayMask = null,
        bool? Enabled = null);

    /// <summary>
    /// 電梯／樓層群組（§248）：對應 Pongee <c>Elevator</c>（<c>ID</c> 編號／<c>Name</c> 名稱／<c>Access</c>／<c>UploadCode</c>）。
    /// 目前只存與顯示、不下發（<c>UploadElevator</c>／<c>VM</c> 封包待硬體）。
    /// </summary>
    public sealed record AccessElevatorBody(
        long Id,
        string ElevatorNo,
        string Name,
        string Access,
        string UploadCode,
        string? UpdatedAtUtc);

    /// <summary>新增樓層群組（§248）。</summary>
    public sealed record AccessElevatorRequest(
        string ElevatorNo,
        string Name,
        string? Access = null,
        string? UploadCode = null);

    /// <summary>更新樓層群組（§248）；未給（<c>null</c>）的欄位沿用原值。</summary>
    public sealed record AccessElevatorUpdateRequest(
        string? ElevatorNo = null,
        string? Name = null,
        string? Access = null,
        string? UploadCode = null);

    /// <summary>樓層名稱（§248）：對應 Pongee <c>RelayDefine</c>（<c>RelayID</c> 1–96、<c>RelayName</c>）。</summary>
    public sealed record AccessFloorRelayBody(int RelayId, string Name);

    /// <summary>設定樓層名稱（§248）；空字串＝清除名稱。</summary>
    public sealed record AccessFloorRelayUpdateRequest(string? Name = null);

    /// <summary>門 ↔ 樓層群組綁定（§248，<c>Door.EID</c>）。</summary>
    public sealed record AccessDoorElevatorBody(long DoorId, string DoorName, int DoorAddress, string? ElevatorNo);

    /// <summary>樓層參數規劃（§338）：樓層群組／樓層名稱／電梯樓層對應／卡片樓層數與現有 floors 草稿。</summary>
    public sealed record AccessFloorPlanBody(
        long DeviceId,
        IReadOnlyList<AccessElevatorBody> Elevators,
        IReadOnlyList<AccessFloorRelayBody> Relays,
        IReadOnlyList<AccessDoorElevatorBody> DoorElevators,
        int CardFloorBindings,
        AccessParameterDraftBody? Draft);

    public sealed record AccessFloorPlanApplyBody(
        string Status,
        int FloorCount,
        int DoorCount,
        AccessParameterDraftBody Draft,
        AccessDownloadJobDetailBody Job);

    /// <summary>設定門的樓層群組（§248）；空字串＝解除綁定。</summary>
    public sealed record AccessDoorElevatorUpdateRequest(string? ElevatorNo = null);

    /// <summary>資料庫維護：清除進出記錄／清除歷史（§247）；<c>BeforeUtc</c> 有值＝只刪該時間之前的（保留自該時間起）。</summary>
    public sealed record MaintenanceClearRequest(string? BeforeUtc = null);

    /// <summary>資料庫維護：匯入進出記錄 CSV（§247）；<c>DryRun</c>＝只預檢不寫入。</summary>
    public sealed record MaintenanceImportCsvRequest(string Csv, bool DryRun = true);

    /// <summary>資料庫維護：匯入舊資料庫（§247）；<c>DryRun</c>＝只預檢不寫入。</summary>
    public sealed record MaintenanceImportLegacyRequest(string Path, bool DryRun = true);

    /// <summary>資料庫維護：匯入報告（§247）。</summary>
    public sealed record MaintenanceImportReportBody(
        int Total,
        int Valid,
        int Invalid,
        int Duplicates,
        int Imported,
        bool DryRun,
        IReadOnlyList<string> Errors);

    /// <summary>
    /// 查詢卡機可通行卡的一列（§246，唯讀）：對應 Pongee <c>frmInquireReader</c>。帶出卡號、人員資料、
    /// 開門模式與門／控制器。
    /// </summary>
    public sealed record AccessReaderInquiryRowBody(
        string CardNo,
        string? EmployeeName,
        string? EmpId,
        string? DepartmentName,
        string Mode,
        long DoorId,
        string DoorName,
        int DoorAddress,
        long DeviceId,
        string DeviceName);

    /// <summary>查詢卡機可通行卡的回應（§246）。</summary>
    public sealed record AccessReaderInquiryBody(
        long? DeviceId,
        long? TimeGroupId,
        string? CardNo,
        int Limit,
        bool Truncated,
        IReadOnlyList<AccessReaderInquiryRowBody> Rows);

    /// <summary>卡機型號能力表的一列（§330，門禁重設計）。</summary>
    public sealed record AccessDeviceModelBody(
        string Model,
        string Family,
        int CardDigits,
        IReadOnlyList<string> CompareModes,
        IReadOnlyList<string> TimeZoneTypes,
        IReadOnlyList<string> DirectionModes,
        string Notes);

    /// <summary>記錄查詢的一列（§330）：進出記錄＋人員／部門＋開門狀態（open／denied）。</summary>
    public sealed record AccessRecordRowBody(
        long EventId,
        string OccurredAtUtc,
        string CardNo,
        string Direction,
        bool Granted,
        string Reason,
        long DoorId,
        string? DoorName,
        long DeviceId,
        string? DeviceName,
        string? EmpId,
        string? EmployeeName,
        string? DepartmentName,
        string OpenStatus);

    /// <summary>記錄查詢回應（§330）。</summary>
    public sealed record AccessRecordQueryBody(
        string Scope,
        int Limit,
        bool Truncated,
        IReadOnlyList<AccessRecordRowBody> Rows);

    /// <summary>權限群組（§331 門禁重設計 TG1–TG10）。</summary>
    public sealed record AccessPermissionGroupBody(
        long Id,
        string Code,
        string Name,
        string? FloorGroupNo,
        bool MultiDoorOneOut,
        bool Legal,
        bool AllTime,
        int MemberCount,
        int MatrixCount,
        string? UpdatedAtUtc);

    public sealed record AccessPermissionGroupRequest(
        string? Code,
        string? Name,
        string? FloorGroupNo = null,
        bool MultiDoorOneOut = false,
        bool Legal = true,
        bool AllTime = false);

    public sealed record AccessPermissionGroupMemberBody(
        long GroupId,
        string CardNo,
        string? EmployeeNo,
        string? Name,
        string? Department,
        string? Password,
        string? UpdatedAtUtc);

    public sealed record AccessPermissionGroupMemberRequest(
        string? CardNo,
        string? EmployeeNo = null,
        string? Name = null,
        string? Department = null,
        string? Password = null);

    public sealed record AccessPermissionGroupMatrixCellBody(long GroupId, int DoorNo, int Slot, bool Enabled);

    public sealed record AccessPermissionGroupCellRequest(bool Enabled);

    public sealed record AccessPermissionGroupUploadBody(string Status, string Message, string GroupCode);

    /// <summary>時間區（含類型與 1–8 段時段；§332）。</summary>
    public sealed record AccessTimezoneInfoBody(
        long Id,
        string Name,
        string ZoneType,
        IReadOnlyList<AccessTimezoneWindowBody> Windows);

    public sealed record AccessTimezoneWindowBody(int DaysMask, int StartMinute, int EndMinute);

    public sealed record AccessTimezoneTypeRequest(string? ZoneType);

    /// <summary>假日月曆（§332）：該月天數與該月假日（含類型）。</summary>
    public sealed record AccessHolidayCalendarBody(int Year, int Month, int DaysInMonth, IReadOnlyList<AccessHolidayInfoBody> Holidays);

    public sealed record AccessHolidayInfoBody(long Id, string Day, string Kind);

    public sealed record AccessHolidayKindRequest(string? Kind);

    /// <summary>控制器模式（§332）：進出模式／讀卡模式／密碼管制／樓層管制／卡號比對模式。</summary>
    public sealed record AccessDeviceModesBody(
        long DeviceId,
        string DirectionMode,
        string CardMode,
        bool PasswordControl,
        bool FloorControl,
        string CompareMode,
        string? UpdatedAtUtc);

    public sealed record AccessDeviceModesRequest(
        string? DirectionMode,
        string? CardMode,
        bool PasswordControl = false,
        bool FloorControl = false,
        string? CompareMode = null);

    public sealed record AccessPendingHardwareBody(string Status, string Message, string Target);

    /// <summary>控制器參數草稿（§333）：每台控制器 × 類別一列，版本遞增。</summary>
    public sealed record AccessParameterDraftBody(
        long Id,
        long DeviceId,
        string Category,
        string Payload,
        int Version,
        string Status,
        string UpdatedBy,
        string UpdatedAtUtc);

    public sealed record AccessParameterDraftRequest(string? Category, string? Payload);

    /// <summary>參數套用項目（§333）：目標位址、封包 hex、可選覆寫命令。</summary>
    public sealed record AccessParameterApplyItemRequest(string? Target, string? PayloadHex = null, string? Command = null);

    public sealed record AccessParameterApplyRequest(
        string? Command,
        IReadOnlyList<AccessParameterApplyItemRequest>? Items = null,
        string? Note = null);

    /// <summary>下發工作（§333）。</summary>
    public sealed record AccessDownloadJobBody(
        long Id,
        long DeviceId,
        string Command,
        string Status,
        int Total,
        int Succeeded,
        int Failed,
        int Pending,
        string CreatedBy,
        string CreatedAtUtc,
        string? FinishedAtUtc,
        string Note);

    public sealed record AccessDownloadJobItemBody(
        long Id,
        long JobId,
        int Seq,
        string Command,
        string Target,
        string PayloadHex,
        string Status,
        string? FailureReason,
        string CreatedAtUtc,
        string? FinishedAtUtc);

    public sealed record AccessDownloadJobDetailBody(
        AccessDownloadJobBody Job,
        IReadOnlyList<AccessDownloadJobItemBody> Items);

    public sealed record AccessJobItemResultRequest(string? Status, string? FailureReason = null);

    /// <summary>參數查詢（§333）：回待硬體佔位與該控制器草稿摘要。</summary>
    public sealed record AccessParameterQueryBody(
        string Status,
        string Message,
        string Command,
        IReadOnlyList<AccessParameterDraftBody> Drafts);

    public sealed record AccessLoginRecordBody(
        long Id,
        long DeviceId,
        long? JobId,
        string CardNo,
        string OccurredAtUtc,
        string Direction,
        int? DoorNo,
        string RawHex,
        string ImportedAtUtc);

    /// <summary>自訂文字檔格式（§335）。</summary>
    public sealed record AccessRecordFormatBody(
        long Id,
        string Name,
        string Delimiter,
        string FieldOrder,
        string DateFormat,
        bool IsDefault,
        string UpdatedAtUtc);

    public sealed record AccessRecordFormatRequest(
        long? Id = null,
        string? Name = null,
        string? Delimiter = ",",
        string? FieldOrder = null,
        string? DateFormat = null,
        bool IsDefault = false);

    /// <summary>自動接續接收排程（§335）。</summary>
    public sealed record AccessRecordScheduleBody(
        long Id,
        long? DeviceId,
        long? FormatId,
        int IntervalMinutes,
        bool Enabled,
        string? LastRunUtc,
        string LastStatus,
        string? NextRunUtc,
        string UpdatedAtUtc);

    public sealed record AccessRecordScheduleRequest(
        long? Id = null,
        long? DeviceId = null,
        long? FormatId = null,
        int IntervalMinutes = 60,
        bool Enabled = true,
        DateTime? NextRunUtc = null);

    public sealed record AccessRecordScheduleRunRequest(string? Text = null);

    public sealed record AccessRecordImportRequest(long DeviceId, string? Text = null, long? FormatId = null);

    public sealed record AccessRecordImportResultBody(
        string Status,
        int Imported,
        string Message,
        AccessRecordScheduleBody? Schedule);

    public sealed record AccessLoginAttendanceBody(
        string CardNo,
        string Date,
        int InCount,
        int OutCount,
        string? FirstInUtc,
        string? LastOutUtc);

    /// <summary>合併查詢的一列（§266，對應 Pongee <c>frmInquiry</c>）。</summary>
    public sealed record AccessInquiryRowBody(
        long EventId,
        string OccurredAtUtc,
        string CardNo,
        string Direction,
        bool Granted,
        string Reason,
        long DoorId,
        string? DoorName,
        long DeviceId,
        string? DeviceName,
        string? EmpId,
        string? EmployeeName,
        string? DepartmentName);

    /// <summary>合併查詢的回應（§266）：<see cref="Truncated"/>＝已達上限還有更多列。</summary>
    public sealed record AccessInquiryBody(
        int Limit,
        bool Truncated,
        IReadOnlyList<AccessInquiryRowBody> Rows);

    /// <summary>
    /// 門禁設定整組匯入的請求（§267）：<c>Json</c> 為匯出格式；<c>DryRun</c>＝只預檢不寫入；
    /// <c>Mode</c>（§268）＝overwrite／skip／addonly（省略＝overwrite）。
    /// </summary>
    public sealed record AccessConfigBackupImportRequest(
        [property: ApiTextLimit(AccessConfigBackupRepository.MaxJsonChars)] string? Json,
        bool DryRun = false,
        string? Mode = null);

    /// <summary>回滾請求（§268）：<c>Name</c> 省略＝最新一份快照。</summary>
    public sealed record AccessConfigRollbackRequest(string? Name = null);

    /// <summary>自動快照清單的一筆（§268；§273 加 <c>RowCount</c> 列數）。</summary>
    public sealed record AccessConfigSnapshotBody(string Name, string CreatedAtUtc, long SizeBytes, int RowCount = 0);

    /// <summary>快照目錄用量（§273）。</summary>
    public sealed record AccessConfigSnapshotUsageBody(int Count, long TotalBytes, long MaxTotalBytes, bool OverLimit);

    /// <summary>自動備份排程設定的請求（§269）：欄位省略＝不改；<c>DailyTime</c> 空字串＝清掉每日時間改看間隔。</summary>
    public sealed record AccessConfigAutoBackupRequest(
        bool? Enabled = null,
        int? IntervalHours = null,
        string? DailyTime = null,
        int? KeepCount = null,
        int? NotifyAfterFailures = null,
        int? KeepDays = null);

    /// <summary>自動備份排程的狀態回應（§269）。</summary>
    public sealed record AccessConfigAutoBackupStatusBody(
        bool Enabled,
        int IntervalHours,
        string DailyTime,
        int KeepCount,
        string? LastRunUtc,
        string LastFile,
        int Snapshots,
        int NotifyAfterFailures = 3,
        int ConsecutiveFailures = 0,
        int KeepDays = 0);

    /// <summary>立即執行自動備份的回應（§269）。</summary>
    public sealed record AccessConfigAutoBackupRunBody(
        bool Ran,
        string? FileName,
        int SnapshotCount,
        string? LastRunUtc,
        string? Error = null);

    /// <summary>備份差異中被修改的一列（§270）。</summary>
    public sealed record AccessConfigDiffRowBody(string Key, IReadOnlyList<string> ChangedColumns);

    /// <summary>單一資料表的差異（§270）。</summary>
    public sealed record AccessConfigDiffTableBody(
        string Table,
        IReadOnlyList<string> Added,
        IReadOnlyList<AccessConfigDiffRowBody> Modified,
        IReadOnlyList<string> Removed);

    /// <summary>兩份備份的差異報告（§270）。</summary>
    public sealed record AccessConfigDiffBody(
        string From,
        string To,
        int TotalAdded,
        int TotalModified,
        int TotalRemoved,
        bool HasChanges,
        IReadOnlyList<AccessConfigDiffTableBody> Tables);

    /// <summary>備份匯入報告的單表筆數（§267）。</summary>
    public sealed record AccessConfigBackupTableBody(string Table, int Rows);

    /// <summary>門禁設定整組匯入的回應（§267）。</summary>
    public sealed record AccessConfigBackupImportBody(
        bool DryRun,
        int Version,
        int TotalRows,
        int ImportedRows,
        bool Ok,
        IReadOnlyList<AccessConfigBackupTableBody> Tables,
        IReadOnlyList<string> Errors,
        string Mode = "overwrite",
        int SkippedRows = 0,
        string? Snapshot = null);

    /// <summary>每日日期檔的一檔（§267）。</summary>
    public sealed record AccessDailyFileBody(string Date, string FileName, string Content);

    /// <summary>每日日期檔的回應（§267）。</summary>
    public sealed record AccessDailyReportBody(IReadOnlyList<AccessDailyFileBody> Files);

    /// <summary>
    /// 區段卡號（§245）：Pongee block mode（起卡號／迄卡號／啟用），對應 <c>BlockID</c>／<c>SetBlockCardNo</c>。
    /// <see cref="CardCount"/> 是兩端皆十進位數字時的區段卡數（否則 null）。目前只存與顯示、不下發。
    /// </summary>
    public sealed record AccessBlockCardBody(
        long Id,
        string StartCard,
        string EndCard,
        bool Enabled,
        int? CardCount,
        string? UpdatedAtUtc);

    /// <summary>新增區段卡號（§245，加卡）。</summary>
    public sealed record AccessBlockCardRequest(
        string StartCard,
        string EndCard,
        bool Enabled = true);

    /// <summary>更新區段卡號（§245）；未給（<c>null</c>）的欄位沿用原值。</summary>
    public sealed record AccessBlockCardUpdateRequest(
        string? StartCard = null,
        string? EndCard = null,
        bool? Enabled = null);

    /// <summary>
    /// 個人門禁對應（§244）：對應 Pongee <c>Person</c>（<c>ID</c> 卡號／<c>DoorNo</c> 門區／<c>Mode</c> 開門模式）。
    /// 目前只存與顯示、不下發（<c>DelPAM</c>／<c>Encode*</c> 等實機封包待硬體）。
    /// </summary>
    public sealed record AccessPersonDoorBody(
        long Id,
        string CardNo,
        string DoorNo,
        string Mode,
        string? UpdatedAtUtc);

    /// <summary>新增個人門禁對應（§244）。</summary>
    public sealed record AccessPersonDoorRequest(
        string CardNo,
        string? DoorNo = null,
        string? Mode = null);

    /// <summary>更新個人門禁對應（§244）；未給（<c>null</c>）的欄位沿用原值。</summary>
    public sealed record AccessPersonDoorUpdateRequest(
        string? CardNo = null,
        string? DoorNo = null,
        string? Mode = null);

    /// <summary>樓層權限矩陣的一列請求（§274）：卡號、樓層繼電器 1–96、是否啟用。</summary>
    public sealed record AccessCardFloorRequest(string? CardNo, int RelayId, bool Enabled = true);

    /// <summary>整張卡樓層權限取代請求（§274）：空陣列＝清空該卡樓層權限。</summary>
    public sealed record AccessCardFloorReplaceRequest(IReadOnlyList<int>? RelayIds);

    /// <summary>樓層權限判定回應（§274）。</summary>
    public sealed record AccessCardFloorAllowedBody(string CardNo, bool Allowed, IReadOnlyList<int> AllowedRelays);

    /// <summary>電梯樓層群組 ↔ 繼電器樓層整群組取代請求（§276）：空陣列＝清空該群組對應。</summary>
    public sealed record AccessElevatorRelayReplaceRequest(IReadOnlyList<int>? RelayIds);

    /// <summary>脅迫碼設定請求（§280）：4–8 位數字、同卡唯一。</summary>
    public sealed record AccessDuressCodeRequest(string? Code, bool Enabled = true);

    /// <summary>訪客預約建立請求（§286）。</summary>
    public sealed record AccessVisitorReservationRequest(
        string? VisitorName,
        string? Company = null,
        string? HostName = null,
        string? IdNumber = null,
        string? Note = null,
        DateTime? ScheduledFromUtc = null,
        DateTime? ScheduledToUtc = null);

    /// <summary>訪客預約轉簽發請求（§286）：省略欄位＝建臨時卡、卡號自動產生。</summary>
    public sealed record AccessVisitorReservationConvertRequest(
        string? CardNo = null,
        bool CreateCard = true,
        IReadOnlyList<long>? DoorIds = null);

    /// <summary>訪客到期巡檢排程設定請求（§282）：欄位省略＝不改。</summary>
    public sealed record AccessVisitorScheduleRequest(bool? Enabled = null, int? WarnHours = null, int? RetainDays = null);

    /// <summary>訪客到期巡檢排程狀態（§282；§284 加 <c>RetainDays</c> 保留天數）。</summary>
    public sealed record AccessVisitorScheduleStatusBody(bool Enabled, int WarnHours, int RetainDays = 30);

    /// <summary>立即執行訪客巡檢的回應（§282；§284 加 <c>Purged</c>）。</summary>
    public sealed record AccessVisitorScheduleRunBody(
        bool Ran,
        int Expiring,
        int Expired,
        int EventsWritten,
        int Purged = 0,
        int OverdueReservationsCancelled = 0);

    /// <summary>訪客／臨時卡簽發請求（§281）：<c>CreateCard</c>＝同時建立（或更新）同名臨時卡並套有效期。</summary>
    public sealed record AccessVisitorIssueRequest(
        string? VisitorName,
        string? Company = null,
        string? HostName = null,
        string? IdNumber = null,
        string? Escort = null,
        string? Note = null,
        string? CardNo = null,
        DateTime? ValidFromUtc = null,
        DateTime? ValidToUtc = null,
        bool CreateCard = false,
        IReadOnlyList<long>? DoorIds = null);

    /// <summary>異常刷卡偵測的一筆發現（§277）。</summary>
    public sealed record AccessAnomalyFindingBody(
        string Kind,
        string KindLabel,
        string CardId,
        int DoorId,
        string? DoorName,
        string FirstAtUtc,
        string LastAtUtc,
        int Count,
        string Detail);

    /// <summary>異常刷卡偵測報告（§277）。</summary>
    public sealed record AccessAnomalyReportBody(
        string FromUtc,
        string ToUtc,
        int Days,
        int Count,
        IReadOnlyList<AccessAnomalyFindingBody> Findings);

    /// <summary>異常偵測排程設定請求（§278）：欄位省略＝不改。</summary>
    public sealed record AccessAnomalyScheduleRequest(
        bool? Enabled = null,
        int? IntervalHours = null,
        int? Days = null,
        int? NotifyThreshold = null);

    /// <summary>異常偵測排程狀態（§278）。</summary>
    public sealed record AccessAnomalyScheduleStatusBody(
        bool Enabled,
        int IntervalHours,
        int Days,
        int NotifyThreshold,
        string? LastRunUtc,
        int LastCount);

    /// <summary>立即執行異常偵測的回應（§278）。</summary>
    public sealed record AccessAnomalyScheduleRunBody(
        bool Ran,
        int Findings,
        int NotifiedKinds,
        string? LastRunUtc);

    /// <summary>
    /// 告警時區（§243）：對應 Pongee <c>AlarmTZ</c>（<c>TZno</c>／<c>tzData1</c>／<c>tzdata2</c>／<c>Duration</c>）
    /// 與 <c>FrmAlarmTimer</c>（自動報時時區代號 00–15、持續時間）。目前只存與顯示、不下發。
    /// </summary>
    public sealed record AccessAlarmTimezoneBody(
        long Id,
        int TzNo,
        string TzData1,
        string TzData2,
        int Duration,
        string? UpdatedAtUtc);

    /// <summary>新增告警時區（§243）。</summary>
    public sealed record AccessAlarmTimezoneRequest(
        int TzNo,
        string? TzData1 = null,
        string? TzData2 = null,
        int Duration = 0);

    /// <summary>更新告警時區（§243）；未給（<c>null</c>）的欄位沿用原值。</summary>
    public sealed record AccessAlarmTimezoneUpdateRequest(
        int? TzNo = null,
        string? TzData1 = null,
        string? TzData2 = null,
        int? Duration = null);

    /// <summary>部門（§242）：對應 Pongee <c>Department</c> 表的 <c>Dep</c>。</summary>
    public sealed record AccessDepartmentBody(long Id, string Name);

    /// <summary>新增部門（§242）。</summary>
    public sealed record AccessDepartmentRequest(string Name);

    /// <summary>
    /// 人員基本資料（§242）：對應 Pongee <c>Employee</c> 表（<c>frmEmployeeEdit</c>：卡號、密碼、
    /// 人員編號、姓名、部門、發卡／啟用／失效日期、時間區群組、相片、ESD 測試方式）。
    /// 日期為 <c>yyyy-MM-dd</c>（null＝未設定）。目前只存與顯示、不下發。
    /// </summary>
    public sealed record AccessEmployeeBody(
        long Id,
        string CardNo,
        string? Password,
        string EmpId,
        string Name,
        long? DepartmentId,
        string? DepartmentName,
        string? IssueDate,
        string? EnableDate,
        string? DisableDate,
        long? TimeGroupId,
        string? TimeGroupName,
        string? PhotoPath,
        string? EsdMode,
        string? CreatedAtUtc,
        string? UpdatedAtUtc);

    /// <summary>新增人員（§242）。</summary>
    public sealed record AccessEmployeeRequest(
        string CardNo,
        string Name,
        string? Password = null,
        string? EmpId = null,
        long? DepartmentId = null,
        string? IssueDate = null,
        string? EnableDate = null,
        string? DisableDate = null,
        long? TimeGroupId = null,
        string? PhotoPath = null,
        string? EsdMode = null);

    /// <summary>更新人員（§242）：未給（<c>null</c>）的欄位沿用原值；字串給空字串＝清除（日期同理）。</summary>
    public sealed record AccessEmployeeUpdateRequest(
        string? CardNo = null,
        string? Name = null,
        string? Password = null,
        string? EmpId = null,
        long? DepartmentId = null,
        string? IssueDate = null,
        string? EnableDate = null,
        string? DisableDate = null,
        long? TimeGroupId = null,
        string? PhotoPath = null,
        string? EsdMode = null,
        bool ClearDepartment = false,
        bool ClearTimeGroup = false);

    /// <summary>
    /// 定時切換讀卡模式（§241）：對應 Pongee <c>SwitchCard</c>（<c>ttime</c>／<c>CardMode</c>／<c>Weekday</c>）。
    /// <see cref="WeekdayMask"/> 的 bit0＝週一 … bit6＝週日、bit7＝國定假日；<see cref="WeekdayText"/> 是中文呈現。
    /// 目前只存與顯示、不下發（下發等 <c>F4=3803</c> 封包確認）。
    /// </summary>
    public sealed record AccessSwitchCardBody(
        long Id,
        string SwitchTime,
        string CardMode,
        int WeekdayMask,
        bool Holiday,
        string WeekdayText,
        bool Enabled,
        string? UpdatedAtUtc);

    /// <summary>新增定時切換讀卡模式排程（§241）。</summary>
    public sealed record AccessSwitchCardRequest(
        string SwitchTime,
        string CardMode = "card_only",
        int WeekdayMask = 31,
        bool Enabled = true);

    /// <summary>更新定時切換讀卡模式排程（§241）；未給（<c>null</c>）的欄位沿用原值。</summary>
    public sealed record AccessSwitchCardUpdateRequest(
        string? SwitchTime = null,
        string? CardMode = null,
        int? WeekdayMask = null,
        bool? Enabled = null);

    /// <summary>更新門密碼（§240）：只改有給的欄位（<c>null</c>＝沿用原值）；空字串＝清除該組。</summary>
    public sealed record AccessDoorPinsPatch(
        string? Pin1 = null,
        string? Pin2 = null,
        string? Pin3 = null,
        string? Pin4 = null,
        string? Pin5 = null,
        string? Pin6 = null,
        string? Pin7 = null,
        string? Pin8 = null);

    /// <summary>一週時段清單的一格（§159）：星期（0＝週一…6＝週日）、起迄（HH:mm 與分鐘數）、跨午夜與承接前一日標示。</summary>
    public sealed record AccessWeeklyWindowBody(
        int Weekday,
        string Start,
        string End,
        int StartMinute,
        int EndMinute,
        bool CrossesMidnight,
        bool ContinuesFromPreviousDay);

    /// <summary>某道門的一週時段（§159）：時段群組與不管制時段各展開一份唯讀清單。</summary>
    public sealed record AccessDoorScheduleResponse(
        long DoorId,
        string DoorName,
        bool CompareTimezone,
        long? TimeGroupId,
        string? TimeGroupName,
        IReadOnlyList<AccessWeeklyWindowBody> Windows,
        long? FreeAccessGroupId,
        string? FreeAccessGroupName,
        IReadOnlyList<AccessWeeklyWindowBody> FreeWindows);

    /// <summary>某個時段群組的一週時段（§159）。</summary>
    public sealed record AccessTimeGroupWeekResponse(
        long GroupId,
        string GroupName,
        IReadOnlyList<AccessWeeklyWindowBody> Windows);

    /// <summary>某道門（刷卡機）的對時狀態（§161）：主機 UTC、時鐘偏移與換算後的刷卡機時間、上次對時時刻。</summary>
    public sealed record AccessDoorTimeResponse(
        long DoorId,
        string DoorName,
        string HostUtc,
        int OffsetSeconds,
        string DeviceUtc,
        string? LastTimeSyncUtc);

    /// <summary>對時請求（§161）：可同時帶入要套用的時鐘偏移；省略＝沿用目前偏移。</summary>
    public sealed record AccessTimeSyncRequest(int? OffsetSeconds = null);

    /// <summary>全體對時結果（§161）：更新了幾道門與對時的主機時刻。</summary>
    public sealed record AccessTimeSyncAllResponse(int Doors, string HostUtc);

    /// <summary>緊急全開請求（§167）：scope＝all（全部啟用門）或 group（互鎖門組，需 groupId）。</summary>
    public sealed record AccessEmergencyRequest(string? Scope = null, long? GroupId = null);

    /// <summary>緊急全開結果（§167）：已作用中時不重送（doors／opened／failed 為 0）。</summary>
    public sealed record AccessEmergencyResponse(long ReleaseId, string Scope, long? GroupId, bool AlreadyActive, int Doors, int Opened, int Failed);

    /// <summary>解除緊急全開請求（§167）：releaseId 省略＝解除全部作用中。</summary>
    public sealed record AccessEmergencyReleaseRequest(long? ReleaseId = null);

    /// <summary>解除結果（§167）：解除的紀錄筆數。</summary>
    public sealed record AccessEmergencyReleaseResponse(int Released);

    /// <summary>作用中的緊急全開紀錄（§167）。</summary>
    public sealed record AccessEmergencyReleaseBody(long Id, string Scope, long? GroupId, string TriggeredUtc, string Source);

    /// <summary>互鎖門組（§160）：同組的門不得同時開啟。</summary>
    public sealed record AccessInterlockGroupBody(long Id, string Name, IReadOnlyList<long> DoorIds);

    /// <summary>把門加入／移出互鎖門組（§160）。</summary>
    public sealed record AccessInterlockDoorRequest(long DoorId);

    public sealed record AccessCardBody(long Id, string CardNo, string Name, string? ValidFromUtc, string? ValidToUtc, bool Enabled, string ExpiryState = "none", int? ExpiryDaysLeft = null);

    /// <summary>新增卡號（§99）：<c>Enabled</c> 預設 true。</summary>
    public sealed record AccessCardRequest(string CardNo, string? Name = null, DateTime? ValidFromUtc = null, DateTime? ValidToUtc = null, bool Enabled = true);

    /// <summary>
    /// 卡號編輯（§164）：欄位省略（null）＝沿用原值；有效起迄傳空字串＝清空；
    /// 傳日期字串＝解析為 UTC（格式錯回 400）。
    /// </summary>
    public sealed record AccessCardUpdateRequest(string? CardNo = null, string? Name = null, string? ValidFromUtc = null, string? ValidToUtc = null, bool? Enabled = null);

    /// <summary>卡號批次匯入請求（§171）：CSV 文字（卡號,姓名,有效起,有效迄,啟用）；上限見 <see cref="AccessCardCsv.MaxChars"/>。</summary>
    public sealed record AccessCardImportRequest([property: ApiTextLimit(AccessCardCsv.MaxChars)] string? Csv = null);

    /// <summary>匯入時某一列的錯誤（§171）：行號（1 起算）、卡號與原因。</summary>
    public sealed record AccessCardImportErrorBody(int Line, string CardNo, string Error);

    /// <summary>匯入結果（§171）：成功筆數、失敗筆數與逐列錯誤（依行號排序）。</summary>
    public sealed record AccessCardImportResponse(int Imported, int Failed, IReadOnlyList<AccessCardImportErrorBody> Errors);

    /// <summary>卡片批次動作請求（§183）：action＝enable／disable／delete／extend；extend 需 days（1–3650）。</summary>
    public sealed record AccessCardBatchRequest(string? Action = null, IReadOnlyList<long>? CardIds = null, int? Days = null)
    {
        /// <summary>一次批次最多幾張卡（§183）。</summary>
        public const int MaxCards = 500;

        /// <summary>延長天數上限（§183）。</summary>
        public const int MaxExtendDays = 3650;
    }

    /// <summary>批次動作中單張卡的結果（§183）：成功或失敗原因。</summary>
    public sealed record AccessCardBatchItemBody(long CardId, bool Ok, string? Error = null);

    /// <summary>卡片批次動作結果（§183）：動作、成功／失敗數與逐筆結果（依請求順序、重複 id 只做一次）。</summary>
    public sealed record AccessCardBatchResponse(string Action, int Succeeded, int Failed, IReadOnlyList<AccessCardBatchItemBody> Results);

    /// <summary>卡號↔門權限（§99）。</summary>
    public sealed record AccessCardDoorBody(long DoorId, string Mode);

    /// <summary>時段群組（§99）：Windows 為攤平後的時段數。</summary>
    public sealed record AccessTimeGroupBody(long Id, string Name, int Windows, IReadOnlyList<long>? Zones = null);

    /// <summary>把時區加入時段群組（§114）。</summary>
    public sealed record AccessGroupZoneRequest(long TimezoneId);

    /// <summary>新增時段群組／時區的名稱（§99）。</summary>
    public sealed record AccessNameRequest(string Name);

    /// <summary>時區與它的時段（§99）。</summary>
    public sealed record AccessTimezoneBody(long Id, string Name, IReadOnlyList<AccessSegmentBody> Segments);

    /// <summary>
    /// 一個時段（§99）：DaysMask 位元 0=週一…6=週日（ISO 順序）。
    /// <para>
    /// <see cref="Days"/>（0=週日…6=週六）與 <see cref="DaysText"/>（「週一～週五（5 天）」）是
    /// 同一個遮罩的人類可讀呈現（§237）：數字留給程式，畫面上不必再自己猜哪個 bit 是哪一天。
    /// 兩者都是計算屬性，不進資料庫、也不改判定邏輯。
    /// </para>
    /// </summary>
    public sealed record AccessSegmentBody(int DaysMask, int StartMinute, int EndMinute)
    {
        /// <summary>選到的星期（0＝週日 … 6＝週六），由小到大。</summary>
        public IReadOnlyList<int> Days => WeekdayMask.Days(DaysMask, WeekdayBitOrder.MondayFirstIso);

        /// <summary>範圍壓縮後的文字，例：週一～週五（5 天）、週一、週三、週五（3 天）、每天、未選。</summary>
        public string DaysText => WeekdayMask.TextZh(DaysMask, WeekdayBitOrder.MondayFirstIso);
    }

    /// <summary>整批取代時區的時段（§99）。</summary>
    public sealed record AccessSegmentsRequest(IReadOnlyList<AccessSegmentBody>? Segments);

    /// <summary>假日（§99）：yyyy-MM-dd。</summary>
    public sealed record AccessHolidayBody(long Id, string Day, string Kind = "holiday");

    /// <summary>新增假日（§99）。</summary>
    public sealed record AccessHolidayRequest(string Day, string? Kind = null);

    /// <summary>模擬判定請求（§99）：CardNo 可空（測未知卡）；AtUtc 省略＝現在；UtcOffsetMinutes 省略＝UTC。</summary>
    public sealed record AccessEvaluateRequest(
        long DoorId,
        string? CardNo = null,
        DateTime? AtUtc = null,
        int? UtcOffsetMinutes = null,
        string? Direction = null,
        bool Record = false,
        int? RelayId = null,
        string? Pin = null);

    /// <summary>模擬判定結果（§99）。</summary>
    public sealed record AccessEvaluateResponse(bool Granted, string Reason, string ReasonCode, bool Recorded = false, bool? FloorAllowed = null);

    /// <summary>即時推播的一筆門禁事件（§187）：欄位與 GET /api/door/events 相同（時間為 ISO UTC）。</summary>
    public sealed record AccessEventPushBody(
        long Id,
        int DeviceId,
        int DoorId,
        string CardId,
        string Direction,
        bool Granted,
        string Reason,
        string OccurredAtUtc);

    /// <summary>進出報表的一列（§179）：本地日期＋卡號的彙總。</summary>
    public sealed record AccessAttendanceDayBody(
        string Date,
        string CardId,
        string? FirstInUtc,
        string? LastOutUtc,
        int InCount,
        int OutCount,
        int DeniedCount,
        int? SpanMinutes);

    /// <summary>依卡彙總的一列（§180）：同一卡在查詢區間內的進出次數、首次進、最後出、被拒與總停留分鐘。</summary>
    public sealed record AccessAttendanceCardSummaryBody(
        string CardId,
        string? FirstInUtc,
        string? LastOutUtc,
        int InCount,
        int OutCount,
        int DeniedCount,
        int? TotalSpanMinutes,
        int Days);

    /// <summary>進出報表（§179／§180）：查詢區間（UTC）、被拒總數、每人每日彙總與依卡彙總。</summary>
    public sealed record AccessAttendanceResponse(
        string FromUtc,
        string ToUtc,
        int DeniedTotal,
        IReadOnlyList<AccessAttendanceDayBody> Days,
        IReadOnlyList<AccessAttendanceCardSummaryBody> Cards);

    /// <summary>門禁總覽（§178）：控制器／門線上數、作用中互鎖、作用中緊急全開、自動開門中、卡片到期、今日放行／拒絕。</summary>
    public sealed record AccessOverviewResponse(
        int Devices,
        int DevicesOnline,
        int Doors,
        int DoorsOnline,
        int ActiveInterlocks,
        int ActiveEmergencyReleases,
        int AutoOpenActive,
        int Cards,
        int CardsExpiringSoon,
        int CardsExpired,
        int GrantedToday,
        int DeniedToday,
        string HostUtc);

    /// <summary>一道正在開啟中的門（§178）：剩餘秒數（無條件進位）。</summary>
    public sealed record AccessOpenDoorBody(long DoorId, string DoorName, int RemainingSeconds);

    /// <summary>互鎖門組狀態（§178）：是否作用中（成員門有門開著）、開啟中的門與剩餘秒數。</summary>
    public sealed record AccessInterlockGroupStateBody(long GroupId, string Name, IReadOnlyList<long> DoorIds, bool Active, IReadOnlyList<long> OpenDoorIds, int RemainingSeconds);

    /// <summary>互鎖狀態查詢（§178）。</summary>
    public sealed record AccessInterlockStatusResponse(string HostUtc, IReadOnlyList<AccessOpenDoorBody> OpenDoors, IReadOnlyList<AccessInterlockGroupStateBody> Groups);

    /// <summary>門禁統計的一個時間桶（§101）。</summary>
    public sealed record AccessStatsBucketBody(string Key, int Total, int Granted, int Denied);

    /// <summary>門禁統計的卡號排行（§101）。</summary>
    public sealed record AccessStatsTopCardBody(string CardId, int Total, int Denied);

    /// <summary>記錄解析預覽請求（§109）：<c>Raw</c> 單筆或 <c>Raws</c> 多筆（可同時給）。</summary>
    public sealed record AccessDecodeRequest(string? Raw = null, IReadOnlyList<string>? Raws = null);

    /// <summary>記錄解析預覽的一筆結果（§109）。</summary>
    public sealed record AccessDecodeItemBody(
        string Raw,
        string Prefix,
        string Payload,
        string? Marker,
        string? TypeCode,
        int? CapacityCode,
        string Reason,
        string RawHex,
        bool Parsed);

    /// <summary>記錄解析預覽結果（§109）。</summary>
    public sealed record AccessDecodeResponse(IReadOnlyList<AccessDecodeItemBody> Items);

    /// <summary>門連鎖／聯動（§103）。</summary>
    public sealed record AccessDoorLinkBody(long Id, long SourceDoorId, long TargetDoorId, string Mode, bool Enabled, string? SourceName = null, string? TargetName = null);

    /// <summary>新增門連動（§103）：mode 省略＝unlock。</summary>
    public sealed record AccessDoorLinkRequest(long SourceDoorId, long TargetDoorId, string? Mode = null);

    /// <summary>門禁統計結果（§101）。</summary>
    public sealed record AccessStatsResponse(
        int Total,
        int Granted,
        int Denied,
        string Bucket,
        IReadOnlyList<AccessStatsBucketBody> Buckets,
        IReadOnlyList<AccessStatsTopCardBody> TopCards);
    public sealed record LoginRequest(string Username, string Password);
    public sealed record AccountUpsertRequest(string Username, string Password, string Role, string? DisplayName);
    public sealed record AccountPatchRequest(string? Role, bool? Enabled, string? DisplayName);
    public sealed record AccountListItem(int Id, string Username, string Role, string? DisplayName, bool Enabled, bool Locked);
    public sealed record ConfigResponse(bool AuthEnabled, int LockoutThreshold, int LockoutMinutes, int RecordingRetentionDays, double RecordingWatermarkGb, int AlarmRetentionDays, int AuditRetentionDays = 365, int AccessRetentionDays = 365, int AccessHeartbeatMissed = 3, int AccessCardExpiryDays = 7, bool AccessDeniedNotify = false, bool AccessTimeSyncEnabled = false, int AccessTimeSyncIntervalHours = 24, int AccessTimeSyncMaxOffsetSeconds = 300, bool AccessCommandDispatch = false, bool ExportCommentHeader = true, bool ExportFilenameTimestamp = true);
    public sealed record ConfigRequest(bool? AuthEnabled, int? LockoutThreshold, int? LockoutMinutes, int? RecordingRetentionDays, double? RecordingWatermarkGb, int? AlarmRetentionDays, int? AuditRetentionDays = null, int? AccessRetentionDays = null, int? AccessHeartbeatMissed = null, int? AccessCardExpiryDays = null, bool? AccessDeniedNotify = null, bool? AccessTimeSyncEnabled = null, int? AccessTimeSyncIntervalHours = null, int? AccessTimeSyncMaxOffsetSeconds = null, bool? AccessCommandDispatch = null, bool? ExportCommentHeader = null, bool? ExportFilenameTimestamp = null);
    public sealed record UsageResponse(long Bytes, double Gb, int RetentionDays, double WatermarkGb, int AlarmRetentionDays, int AuditRetentionDays = 365, int AccessRetentionDays = 365);

/// <summary>剩餘可錄時間的 API 回應（欄位口徑見 <see cref="RecordingCapacity"/>）。</summary>
/// <param name="ReserveBytes">保留空間（<c>recording.min_free_bytes</c>）。</param>
/// <param name="WindowMinutes">量測窗（分鐘）。</param>
/// <param name="State">合計狀態：<c>known</c>／<c>at_reserve</c>／<c>unknown</c>。</param>
/// <param name="RemainingSeconds">合計剩餘秒數；只有 <c>known</c> 時才有意義（其餘為 0）。</param>
/// <param name="BytesPerHour">量測到的寫入速率。</param>
/// <param name="Drives">逐顆磁碟（擴充磁碟是「哪一顆」的事，合計看不出來）。</param>
public sealed record RecordingCapacityResponse(
    long ReserveBytes,
    double WindowMinutes,
    string State,
    double RemainingSeconds,
    double BytesPerHour,
    IReadOnlyList<RecordingCapacityDrive> Drives);

/// <summary>磁碟健康回應（每顆錄影磁碟一筆；欄位為 null＝該項讀不到）。</summary>
/// <param name="State">最嚴重的一顆：<c>healthy</c>／<c>warning</c>／<c>failing</c>／<c>unknown</c>。</param>
/// <param name="Failing">預測故障／有待重新配置磁區的顆數。</param>
/// <param name="Warning">已重新配置磁區或溫度偏高的顆數。</param>
/// <param name="Drives">逐顆磁碟。</param>
public sealed record DiskHealthResponse(
    string State,
    int Failing,
    int Warning,
    IReadOnlyList<DiskHealthDrive> Drives);

/// <summary>單顆磁碟的健康讀數。</summary>
/// <param name="Root">磁碟區根（<c>D:\</c>）。</param>
/// <param name="Model">型號。</param>
/// <param name="Serial">序號。</param>
/// <param name="State">這一顆的等級：<c>healthy</c>／<c>warning</c>／<c>failing</c>／<c>unknown</c>。</param>
/// <param name="TemperatureCelsius">溫度（°C）。</param>
/// <param name="PendingSectors">待重新配置磁區數。</param>
/// <param name="ReallocatedSectors">已重新配置磁區數。</param>
/// <param name="PowerOnHours">累計通電時數。</param>
public sealed record DiskHealthDrive(
    string Root,
    string? Model,
    string? Serial,
    string State,
    int? TemperatureCelsius,
    int? PendingSectors,
    int? ReallocatedSectors,
    int? PowerOnHours);

/// <summary>單顆錄影磁碟的容量與剩餘可錄時間。</summary>
/// <param name="Root">磁碟根。</param>
/// <param name="TotalBytes">總容量。</param>
/// <param name="FreeBytes">可用空間。</param>
/// <param name="WrittenBytes">量測窗內的錄影寫入量。</param>
/// <param name="BasisMinutes">
/// 速率的分母（分鐘）：錄影涵蓋範圍不滿一個量測窗時會小於窗長，
/// 客戶端要據此說明「依最近 N 分鐘」而不是寫死一小時。
/// </param>
/// <param name="State">這顆碟的狀態（<c>known</c>／<c>at_reserve</c>／<c>unknown</c>）。</param>
/// <param name="RemainingSeconds">這顆碟的剩餘秒數；只有 <c>known</c> 時有意義。</param>
public sealed record RecordingCapacityDrive(
    string Root,
    long TotalBytes,
    long FreeBytes,
    long WrittenBytes,
    double BasisMinutes,
    string State,
    double RemainingSeconds);
    public sealed record RetentionRunResult(int AgePurged, int WatermarkPurged, long BytesFreed, long AlarmPurged, int Skipped = 0, long AuditPurged = 0, long AudioPurged = 0, long DoorEventPurged = 0, long HeartbeatPurged = 0);
    public sealed record EvidencePackageRequest(string BundleName, IReadOnlyList<string> Files, string? Password);
    public sealed record EvidenceVerifyRequest(string BundlePath, string? Password);
    public sealed record EvidencePackageResult(string BundlePath, string BundleSha256, int Items, string CreatedUtc);
    public sealed record EvidenceVerifyResult(bool Valid, bool Expired, IReadOnlyList<string> Failures, IReadOnlyList<EvidenceItemBody> Items);
    public sealed record EvidenceItemBody(string RelativePath, string Sha256, long SizeBytes, string Kind);
    public sealed record EvidenceListItem(int Id, string Status, string CreatedAt, string? LastVerifiedAt, int Items);
    public sealed record BackupRunRequest(string SourceRoot, string TargetRoot);
    public sealed record DoorEventItem(long Id, int DeviceId, int DoorId, string CardId, string Direction, bool Granted, string Reason, string OccurredAtUtc, string Raw);
    public sealed record DetectionItem(long Id, int ChannelId, string Class, float Confidence, float X, float Y, float W, float H, string DetectedUtc);
    public sealed record DetectionSummaryItem(string Class, int Count);
    public sealed record NotificationLogItem(long Id, string TsUtc, int ChannelId, string EventType, string Route, bool Ok, int Attempts, string? Detail);
    public sealed record ExportJobRequest(int ChannelId, string Stream, DateTime FromUtc, DateTime ToUtc);
    public sealed record ExportJobItem(long Id, int ChannelId, string Stream, string StartUtc, string EndUtc, string Status, string? OutputPath, long? FileSizeBytes, string? Sha256, string? Error, string CreatedUtc);
    public sealed record ExportVerifyItem(long Id, bool ReceiptExists, bool HashMatches, bool SignatureValid, bool SignerMatched, bool SelfAssertedKey, string? Signer, bool Valid, string? Detail);
    public sealed record SigningKeyHistoryItem(string Fingerprint, string PublicKeyPem, string RetiredUtc);
    public sealed record SigningKeyStatusItem(string CurrentFingerprint, string CurrentPublicKeyPem, IReadOnlyList<string> TrustedFingerprints, IReadOnlyList<SigningKeyHistoryItem> History);
    public sealed record SigningKeyRotateRequest(string Actor);
    public sealed record SigningKeyRotateResult(string PreviousFingerprint, string NewFingerprint, string RotatedUtc);
    public sealed record AuthProviderRequest(string Name, string Kind, string ConfigJson, bool Enabled);
    public sealed record AuthProviderItem(int Id, string Name, string Kind, bool Enabled, string ConfigJson, string CreatedAt);
    public sealed record AuthProviderToggle(bool Enabled);
    public sealed record LegalHoldRequest(int ChannelId, DateTime FromUtc, DateTime ToUtc, string Reason, string CreatedBy);
    public sealed record LegalHoldRevoke(string By, string Reason);
    public sealed record LegalHoldItem(long Id, int ChannelId, string FromUtc, string ToUtc, string Reason, string CreatedBy, string CreatedAtUtc, string? RevokedAtUtc, string? RevokedBy, string? RevokedReason, bool Active);
    public sealed record AlertRuleRequest(string Name, string? EventType, int? ChannelId, string? Keyword, string? Channels, string? MatchEventTypes, int FrameMinutes, int MinEventsInWindow);
    public sealed record AlertRuleItem(long Id, string Name, string? EventType, int? ChannelId, string? Keyword, string? Channels, bool Enabled, string? MatchEventTypes, int FrameMinutes, int MinEventsInWindow);
    public sealed record ShareRequest(string Kind, string ResourcePath, string? Label, DateTime? ExpiresAt, int MaxUses);
    public sealed record ShareItem(int Id, string Token, string Kind, string ResourcePath, string? Label, string? CreatedBy, string? ExpiresAt, int MaxUses, int UseCount, bool Revoked, bool Active);
    public sealed record RedactionRequest(string SourceType, long RefId, int ChannelId, DateTime OccurredAtUtc, int X, int Y, int Width, int Height, bool Filled);
    public sealed record RedactionItem(long Id, string SourceType, long RefId, int ChannelId, string OccurredAtUtc, int X, int Y, int Width, int Height, bool Filled, string CreatedAtUtc);
    public sealed record ReplicationItem(long Id, string SourcePath, string DestinationPath, int IntervalMinutes, bool Enabled, string? LastRunUtc, string? LastResult, string? LastError, int ConsecutiveFailures, bool Due);
    public sealed record AlarmBoardItem(long EventId, int ChannelId, string EventType, string StartUtc, string Status, string Priority, string? DueUtc, string? Owner, string? AssignedTo, bool Overdue);
    public sealed record AlarmBoardSummaryItem(int Pending, int Acknowledged, int Actioned, int FalseAlarm, int Overdue);
    public sealed record DailyReportResponse(
        IReadOnlyList<RecordingSummaryRow> Recording,
        IReadOnlyList<CapacityTrendRow> Capacity,
        long Disconnects,
        IReadOnlyList<AiEventCountRow> Events);
    /// <summary>
    /// 錄影排程（§237）：DaysMask 位元 0=週日…6=週六（<see cref="DayOfWeek"/> 順序；與門禁時段的 ISO 順序相反）。
    /// <see cref="Days"/>（0=週日…6=週六）與 <see cref="DaysText"/> 是同一遮罩的可讀呈現。
    /// </summary>
    public sealed record ScheduleBody(long Id, int ChannelId, int DaysMask, int StartMinute, int EndMinute, bool Enabled)
    {
        /// <summary>選到的星期（0＝週日 … 6＝週六），由小到大。</summary>
        public IReadOnlyList<int> Days => WeekdayMask.Days(DaysMask, WeekdayBitOrder.SundayFirst);

        /// <summary>範圍壓縮後的文字，例：週日～週四（5 天）、每天、未選。</summary>
        public string DaysText => WeekdayMask.TextZh(DaysMask, WeekdayBitOrder.SundayFirst);
    }
    public sealed record ScheduleUpsertRequest(int ChannelId, int DaysMask, int StartMinute, int EndMinute, bool Enabled);
    public sealed record PatrolStepBody(string PresetName, int DwellSeconds);
    public sealed record LicenseStatusResponse(
        string Decision,
        string? Message,
        int MaxCameras,
        bool AllowsNewRecording,
        string[] Features,
        LicenseFeatureStatus[] FeatureStatus,
        DateTime? ExpiresUtc,
        string? ExpiryMessage,
        DateTime EvaluatedUtc);

    public sealed record LicenseFeatureStatus(string Feature, string Name, bool Allowed);
    public sealed record PatrolUpsertRequest(string Name, int ChannelId, bool Enabled, string? WindowStart, string? WindowEnd, IReadOnlyList<PatrolStepBody>? Steps);

    private static readonly TimeSpan ReconWindow = TimeSpan.FromSeconds(10);

    /// <summary>門禁匯入去重窗：僅吸收控制器短時間內的重送，不吞掉正常重複刷卡。</summary>
    private static readonly TimeSpan DoorDedupeWindow = TimeSpan.FromSeconds(5);

    public static void MapAll(WebApplication app)
    {
        var api = app.MapGroup("/api");
        // §140：所有 /api 端點的請求字串欄位長度上限（超長回 400）。
        api.AddEndpointFilter(ApiTextLimitFilter.Instance);

        api.MapGet("/health", static (SystemHealthDiagnosticsService diagnostics) =>
            Results.Ok(ToHealthResponse(diagnostics.GetReport())));

        // 節點自我身分（§14.1 #10，M295）：中央站以 GET /api/node 探測子節點。
        // 需金鑰（不在 /api/health 那條永遠開放的白名單內），因為它會揭露版本與路數。
        api.MapGet("/node", static (ChannelRepository channels) =>
            Results.Ok(new NodeStatus(
                HeliVMS.Licensing.MachineIdProvider.GetDeviceCode(),
                Environment.MachineName,
                ApiVersion(),
                channels.List().Count)));

        // 中央站聚合視圖（M295）：探測所有啟用中的子節點後回傳狀態快照（不含各子節點金鑰）。
        api.MapGet("/central/nodes", static async (CentralNodeService central, CancellationToken cancellation) =>
        {
            var nodes = await central.ProbeAllAsync(cancellation).ConfigureAwait(false);
            return Results.Ok(nodes.Select(ToCentralNodeStatus).ToArray());
        });

        // 中央節點管理（M299／§14.1 #10）：新增、更新、刪除與單節點探測。
        // 新增／更新後立即探測一次，讓 UI 不必再按一次就有狀態；金鑰永不回傳。
        api.MapPost("/central/nodes", static async (
            CentralNodeUpsertRequest body,
            CentralNodeRepository repo,
            CentralNodeService central,
            AuditLogRepository audit,
            HttpContext context,
            CancellationToken cancellation) =>
        {
            if (string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.BaseUrl))
            {
                return Results.BadRequest(new { error = "名稱與位址必填" });
            }

            var id = repo.Add(body.Name.Trim(), body.BaseUrl.Trim(), body.ApiKey ?? string.Empty, body.Enabled ?? true);
            audit.Record(ActorOf(context), "central.node.create", AuditCategories.Config, "central_node", id, $"{body.Name.Trim()}@{body.BaseUrl.Trim()}");
            var node = central.List().First(n => n.Id == id);
            var probed = await central.ProbeAsync(node, cancellation).ConfigureAwait(false);
            return Results.Created($"/api/central/nodes/{id}", ToCentralNodeStatus(probed));
        });

        // 中央站聚合各子節點的頻道清單（§14.1 #10，M302）：讓上層看得到跨機頻道，
        // 回放面板也能列出「某節點的第幾路」而不必使用者自己猜編號。與 /central/nodes 同為
        // 管理視圖，沿用 M295 決策不加旗標閘門；子節點金鑰不進回應。
        api.MapGet("/central/channels", static async (CentralNodeService service, CancellationToken cancellation) =>
            Results.Ok(await service.ListChannelsAsync(cancellation).ConfigureAwait(false)));

        // 中央站彙整各子節點最近的警報看板（§14.1 #10，M303）：跨機值班要能一眼看到「哪台機器
        // 現在有未處理／逾期的事件」。與 /central/channels 同為管理視圖，沿用 M295 決策不加
        // 旗標閘門；只帶節點識別與名稱，子節點金鑰不進回應。
        api.MapGet("/central/alarms", static async (int? take, CentralNodeService service, CancellationToken cancellation) =>
            Results.Ok(await service.ListAlarmsAsync(take ?? 100, cancellation).ConfigureAwait(false)));

        api.MapPut("/central/nodes/{id:long}", static async (
            long id,
            CentralNodeUpdateRequest body,
            CentralNodeRepository repo,
            CentralNodeService central,
            AuditLogRepository audit,
            HttpContext context,
            CancellationToken cancellation) =>
        {
            if (repo.List().All(n => n.Id != id))
            {
                return Results.NotFound();
            }

            if ((body.Name is not null && string.IsNullOrWhiteSpace(body.Name))
                || (body.BaseUrl is not null && string.IsNullOrWhiteSpace(body.BaseUrl)))
            {
                return Results.BadRequest(new { error = "名稱與位址不可為空" });
            }

            repo.Update(id, body.Name?.Trim(), body.BaseUrl?.Trim(), body.ApiKey, body.Enabled);
            audit.Record(
                ActorOf(context),
                "central.node.update",
                AuditCategories.Config,
                "central_node",
                id,
                $"key={(body.ApiKey is null ? "unchanged" : "set")} enabled={body.Enabled}");
            var node = central.List().First(n => n.Id == id);
            var probed = await central.ProbeAsync(node, cancellation).ConfigureAwait(false);
            return Results.Ok(ToCentralNodeStatus(probed));
        });

        api.MapDelete("/central/nodes/{id:long}", static (long id, CentralNodeRepository repo, AuditLogRepository audit, HttpContext context) =>
        {
            if (repo.List().All(n => n.Id != id))
            {
                return Results.NotFound();
            }

            repo.Delete(id);
            audit.Record(ActorOf(context), "central.node.delete", AuditCategories.Config, "central_node", id);
            return Results.NoContent();
        });

        api.MapPost("/central/nodes/{id:long}/probe", static async (
            long id,
            CentralNodeRepository repo,
            CentralNodeService central,
            CancellationToken cancellation) =>
        {
            var node = repo.List().FirstOrDefault(n => n.Id == id);
            if (node is null)
            {
                return Results.NotFound();
            }

            var probed = await central.ProbeAsync(node, cancellation).ConfigureAwait(false);
            return Results.Ok(ToCentralNodeStatus(probed));
        });

        // 跨機回放代理（§14.1 #10，M301）：上層 NVR 轉發子節點的 HLS VOD。
        // 瀏覽器只跟上層說話，子節點金鑰留在伺服器；清單中的片段網址回傳前改寫為代理路徑。
        // 屬 remote 能力（與 /api/stream 同理由）：這是「遠端存取」而非本機播放。
        api.MapGet("/central/playback/{nodeId:long}/playlist.m3u8", HandleCentralPlaylist);
        api.MapGet("/central/playback/{nodeId:long}/segment/{segmentId:long}/init.mp4", HandleCentralSegmentInit);
        api.MapGet("/central/playback/{nodeId:long}/segment/{segmentId:long}/media.m4s", HandleCentralSegmentMedia);

        api.MapGet("/channels", static (ChannelRepository r) => Results.Ok(r.List()));

        // 授權狀態（M210）。刻意不放進 LicenseGateMiddleware 的規則表：前端要先問
        // 「我被擋在哪一個旗標」才畫得出畫面，狀態查詢本身不該被授權擋住。
        api.MapGet("/license", static (LicenseService license, TimeProvider clock) =>
        {
            var nowUtc = clock.GetUtcNow().UtcDateTime;
            var result = license.Evaluate(nowUtc);
            var expiry = result.Expiry(nowUtc);
            return Results.Ok(new LicenseStatusResponse(
                result.Decision.ToString(),
                result.Message,
                result.MaxCameras,
                result.AllowsNewRecording,
                [.. result.Features],
                [.. LicenseFeatures.All.Select(f => new LicenseFeatureStatus(
                    f,
                    LicenseFeatures.DisplayName(f),
                    result.AllowsFeature(f)))],
                expiry.ExpiresUtc,
                expiry.Message,
                nowUtc));
        });

        api.MapGet("/events", HandleEvents);

        api.MapGet("/events/search", HandleForensicSearch);

        api.MapPost("/events/search/semantic", HandleSemanticSearch);

        api.MapGet("/alarms/summary", static (AlarmTriageRepository r) =>
            Results.Ok(r.Summarize(DateTime.UtcNow)));

        api.MapGet("/alarms/board", (int? take, AlarmTriageRepository r) =>
            Results.Ok(r.ListBoard(DateTime.UtcNow, Math.Clamp(take ?? 100, 1, 500))));

        api.MapPost("/events/{id:long}/ack", static (long id, AckRequest body, AlarmEventRepository r, AlertBroadcastHub hub) =>
        {
            r.Acknowledge(id, body.Acknowledged);
            hub.Publish(new AlertUpdate("alarm.ack", id, body.Acknowledged ? "acknowledged" : "pending", null));
            return Results.Ok();
        });

        api.MapPost("/events/{id:long}/disposition", static (long id, DispositionRequest body, AlarmEventRepository r, AlertBroadcastHub hub) =>
        {
            r.SetDisposition(id, body.Status, body.AssignedTo, body.Note, DateTime.UtcNow);
            hub.Publish(new AlertUpdate("alarm.disposition", id, body.Status, null));
            return Results.Ok();
        });

        api.MapPost("/events/{id:long}/triage", static (long id, TriageRequest body, AlarmTriageRepository r, AlertBroadcastHub hub) =>
        {
            r.SetTriage(id, body.Priority, body.DueUtc, body.Owner, DateTime.UtcNow);
            hub.Publish(new AlertUpdate("alarm.triage", id, null, body.Priority));
            return Results.Ok();
        });

        api.MapGet("/pos", HandlePos);

        // POS 交易匯入端點：桌面端先前只能以 CSV 手動匯入；此端點讓收銀機／中介服務
        // 直接把交易推進 VMS，與桌面匯入共用同一去重視窗語意（PosReconciliation）。
        api.MapPost("/pos", HandlePosIngest);

        api.MapGet("/pos/recon", HandlePosRecon);

        api.MapGet("/pos/anomalies", HandlePosAnomalies);

        api.MapGet("/smartwall/board", HandleSmartwallBoard);

        api.MapGet("/recording/timeline", HandleRecordingTimeline);

        api.MapGet("/recording/segments", HandleRecordingSegments);

        api.MapGet("/stream/{channelId:int}/playlist.m3u8", HandleStreamPlaylist);

        api.MapGet("/stream/segment/{id:long}/init.mp4", HandleSegmentInit);

        api.MapGet("/stream/segment/{id:long}/media.m4s", HandleSegmentMedia);

        api.MapGet("/audit", HandleAudit);

        api.MapGet("/audit/export.csv", HandleAuditExport);

        api.MapGet("/reports/daily", HandleDailyReport);

        api.MapGet("/recording/schedules", static (RecordingScheduleRepository repo) =>
            Results.Ok(repo.List()));

        api.MapPost("/recording/schedules", static (ScheduleUpsertRequest body, RecordingScheduleRepository repo) =>
        {
            if (body.ChannelId <= 0)
            {
                return Results.BadRequest(new { error = "頻道須為正整數" });
            }

            if (body.DaysMask is < 0 or > 127)
            {
                return Results.BadRequest(new { error = "星期遮罩須為 0..127" });
            }

            if (body.StartMinute is < 0 or > 1439 || body.EndMinute is < 0 or > 1439)
            {
                return Results.BadRequest(new { error = "時段須在 0..1439 分" });
            }

            if (body.EndMinute < body.StartMinute)
            {
                return Results.BadRequest(new { error = "結束須不早於開始" });
            }

            var saved = repo.Upsert(new RecordingScheduleRecord
            {
                ChannelId = body.ChannelId,
                DaysMask = body.DaysMask,
                StartMinute = body.StartMinute,
                EndMinute = body.EndMinute,
                Enabled = body.Enabled,
            });
            return Results.Ok(new ScheduleBody(saved.Id, saved.ChannelId, saved.DaysMask, saved.StartMinute, saved.EndMinute, saved.Enabled));
        });

        api.MapDelete("/recording/schedules/{id:long}", static (long id, RecordingScheduleRepository repo) =>
        {
            if (!repo.List().Any(s => s.Id == id))
            {
                return Results.NotFound();
            }

            repo.Delete(id);
            return Results.Ok();
        });

        api.Map("/alerts/ws", HandleAlertStream);

        api.MapGet("/patrols", static (PatrolRepository repo) => Results.Ok(repo.ListAll()));

        api.MapPost("/patrols", static (PatrolUpsertRequest body, PatrolRepository repo) =>
        {
            try
            {
                var id = repo.Save(
                    null,
                    body.Name,
                    body.ChannelId,
                    body.Enabled,
                    body.WindowStart ?? "00:00",
                    body.WindowEnd ?? "23:59",
                    DateTime.UtcNow,
                    (body.Steps ?? []).Select(s => new PatrolStepRow(s.PresetName, s.DwellSeconds)).ToList());
                return Results.Created($"/api/patrols/{id}", new { id });
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/patrols/{id:long}", static (long id, PatrolUpsertRequest body, PatrolRepository repo) =>
        {
            if (!repo.ListAll().Any(p => p.Id == id))
            {
                return Results.NotFound();
            }

            try
            {
                repo.Save(
                    id,
                    body.Name,
                    body.ChannelId,
                    body.Enabled,
                    body.WindowStart ?? "00:00",
                    body.WindowEnd ?? "23:59",
                    DateTime.UtcNow,
                    (body.Steps ?? []).Select(s => new PatrolStepRow(s.PresetName, s.DwellSeconds)).ToList());
                return Results.Ok(new { id });
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/patrols/{id:long}", static (long id, PatrolRepository repo) =>
            repo.Delete(id) ? Results.Ok() : Results.NotFound());

        api.MapPost("/accounts/authenticate", static (LoginRequest body, AuthService auth, AccountSessionStore sessions) =>
        {
            if (string.IsNullOrWhiteSpace(body.Username) || string.IsNullOrEmpty(body.Password))
            {
                return Results.Json(new { error = "請輸入帳號與密碼" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var result = auth.Authenticate(body.Username, body.Password);
            if (!result.Succeeded)
            {
                return Results.Json(new { error = result.Error }, statusCode: StatusCodes.Status401Unauthorized);
            }

            // M306：登入成功即簽發工作階段 token。SPA 之後以 Bearer token 呼叫 /api/*，
            // 不需要另外餵一顆 API 金鑰（金鑰仍可用，兩者同層）。
            var username = body.Username.Trim();
            var token = sessions.Create(username, result.Role, result.DisplayName);
            return Results.Ok(new { role = result.Role, displayName = result.DisplayName, token });
        });

        api.MapPost("/accounts/logout", static (HttpContext context, AccountSessionStore sessions) =>
        {
            // 登出是無條件成功：撤銷目前憑證（若有），但不會因為「已經失效」而讓使用者卡住。
            var header = context.Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.Ordinal))
            {
                sessions.Revoke(header[7..].Trim());
            }

            return Results.Ok();
        });

        api.MapGet("/accounts", static (UserRepository users) =>
            Results.Ok(Accounts(users)));

        api.MapPost("/accounts", static (AccountUpsertRequest body, UserRepository users) =>
        {
            if (string.IsNullOrWhiteSpace(body.Username) || string.IsNullOrEmpty(body.Password))
            {
                return Results.BadRequest(new { error = "帳號與密碼必填" });
            }

            int id;
            try
            {
                id = users.CreateUser(body.Username.Trim(), PasswordHasher.Hash(body.Password), body.Role, body.DisplayName);
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "帳號重複" });
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            return Results.Created($"/api/accounts/{id}", new { id });
        });

        api.MapPatch("/accounts/{id:int}", static (int id, AccountPatchRequest body, UserRepository users) =>
        {
            var existing = users.GetById(id);
            if (existing is null)
            {
                return Results.NotFound();
            }

            if (body.Role is not null)
            {
                try
                {
                    users.SetRole(id, body.Role);
                }
                catch (ArgumentOutOfRangeException ex)
                {
                    return Results.BadRequest(new { error = ex.Message });
                }
            }

            if (body.Enabled is not null)
            {
                users.SetEnabled(id, body.Enabled.Value);
            }

            if (body.DisplayName is not null)
            {
                users.SetDisplayName(id, string.IsNullOrWhiteSpace(body.DisplayName) ? null : body.DisplayName);
            }

            return Results.Ok(new { id });
        });

        api.MapDelete("/accounts/{id:int}", static (int id, UserRepository users) =>
        {
            if (users.GetById(id) is null)
            {
                return Results.NotFound();
            }

            users.DeleteUser(id);
            return Results.Ok();
        });

        api.MapGet("/config", static (SettingsRepository settings) =>
            Results.Ok(new ConfigResponse(
                settings.GetOrDefault("auth.enabled", "0") == "1",
                (int)settings.GetDoubleOrDefault("auth.lockout.threshold", 5),
                (int)settings.GetDoubleOrDefault("auth.lockout.minutes", 5),
                (int)settings.GetDoubleOrDefault(RetentionService.DaysKey, 30),
                settings.GetDoubleOrDefault(RetentionService.WatermarkGbKey, 0),
                (int)settings.GetDoubleOrDefault(RetentionService.AlarmDaysKey, 365),
                (int)settings.GetDoubleOrDefault(RetentionService.AuditDaysKey, 365),
                (int)settings.GetDoubleOrDefault(RetentionService.AccessDaysKey, MetadataRetentionPruner.DefaultAccessDays),
                AccessHeartbeatPolicy.ParseMissedThreshold(settings.Get(AccessHeartbeatPolicy.MissedSettingKey)),
                AccessCardExpiryPolicy.ReadWarnDays(settings),
                AccessDeniedNotifyPolicy.IsEnabled(settings),
                AccessTimeSyncPolicy.ReadSettings(settings).Enabled,
                AccessTimeSyncPolicy.ReadSettings(settings).IntervalHours,
                AccessTimeSyncPolicy.ReadSettings(settings).MaxOffsetSeconds,
                HeliVMS.Alarms.AccessCommandDispatchPolicy.IsEnabled(settings),
                ExportPreferences.CommentHeaderEnabled(settings),
                ExportPreferences.FilenameTimestampEnabled(settings))));

        api.MapPut("/config", static (ConfigRequest body, SettingsRepository settings) =>
        {
            if (body.AuthEnabled is not null)
            {
                settings.Set("auth.enabled", body.AuthEnabled.Value ? "1" : "0");
            }

            if (body.LockoutThreshold is int threshold)
            {
                if (threshold is < 1 or > 99)
                {
                    return Results.BadRequest(new { error = "鎖定次數須為 1..99" });
                }

                settings.Set("auth.lockout.threshold", threshold.ToString());
            }

            if (body.LockoutMinutes is int minutes)
            {
                if (minutes is < 1 or > 1440)
                {
                    return Results.BadRequest(new { error = "鎖定分鐘須為 1..1440" });
                }

                settings.Set("auth.lockout.minutes", minutes.ToString());
            }

            if (body.RecordingRetentionDays is int days)
            {
                if (days is < 1 or > 3650)
                {
                    return Results.BadRequest(new { error = "保留天數須為 1..3650" });
                }

                settings.Set(RetentionService.DaysKey, days.ToString());
            }

            if (body.RecordingWatermarkGb is double watermark)
            {
                if (watermark is < 0 or > 99999)
                {
                    return Results.BadRequest(new { error = "浮水印須為 0..99999GB（0＝關閉）" });
                }

                settings.Set(RetentionService.WatermarkGbKey, watermark.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (body.AlarmRetentionDays is int alarmDays)
            {
                if (alarmDays is < 1 or > 36500)
                {
                    return Results.BadRequest(new { error = "警報保留天數須為 1..36500" });
                }

                settings.Set(RetentionService.AlarmDaysKey, alarmDays.ToString());
            }

            if (body.AuditRetentionDays is int auditDays)
            {
                if (auditDays is < 0 or > 36500)
                {
                    return Results.BadRequest(new { error = "稽核保留天數須為 0..36500（0＝永久保留）" });
                }

                settings.Set(RetentionService.AuditDaysKey, auditDays.ToString());
            }

            if (body.AccessRetentionDays is int accessDays)
            {
                if (accessDays is < 0 or > 36500)
                {
                    return Results.BadRequest(new { error = "門禁保留天數須為 0..36500（0＝永久保留）" });
                }

                settings.Set(RetentionService.AccessDaysKey, accessDays.ToString());
            }

            if (body.AccessHeartbeatMissed is int missed)
            {
                if (!AccessHeartbeatPolicy.IsValidMissedThreshold(missed))
                {
                    return Results.BadRequest(new { error = "心跳門檻須為 1..20" });
                }

                settings.Set(AccessHeartbeatPolicy.MissedSettingKey, missed.ToString());
            }

            if (body.AccessCardExpiryDays is int expiryDays)
            {
                if (!AccessCardExpiryPolicy.IsValidWarnDays(expiryDays))
                {
                    return Results.BadRequest(new { error = "卡片到期提醒天數須為 1..365" });
                }

                settings.Set(AccessCardExpiryPolicy.DaysSettingKey, expiryDays.ToString());
            }

            if (body.AccessDeniedNotify is bool deniedNotify)
            {
                settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, deniedNotify ? "1" : "0");
            }

            if (body.AccessTimeSyncEnabled is bool timeSyncEnabled)
            {
                settings.Set(AccessTimeSyncPolicy.EnabledSettingKey, timeSyncEnabled ? "1" : "0");
            }

            if (body.AccessTimeSyncIntervalHours is int timeSyncHours)
            {
                if (!AccessTimeSyncPolicy.IsValidIntervalHours(timeSyncHours))
                {
                    return Results.BadRequest(new { error = $"自動對時間隔須為 {AccessTimeSyncPolicy.MinIntervalHours}..{AccessTimeSyncPolicy.MaxIntervalHours} 小時" });
                }

                settings.Set(AccessTimeSyncPolicy.IntervalHoursSettingKey, timeSyncHours.ToString());
            }

            if (body.AccessTimeSyncMaxOffsetSeconds is int timeSyncMaxOffset)
            {
                if (!AccessTimeSyncPolicy.IsValidMaxOffsetSeconds(timeSyncMaxOffset))
                {
                    return Results.BadRequest(new { error = $"時鐘偏差門檻須為 {AccessTimeSyncPolicy.MinMaxOffsetSeconds}..{AccessTimeSyncPolicy.MaxMaxOffsetSeconds} 秒" });
                }

                settings.Set(AccessTimeSyncPolicy.MaxOffsetSecondsSettingKey, timeSyncMaxOffset.ToString());
            }

            if (body.AccessCommandDispatch is bool commandDispatch)
            {
                settings.Set(HeliVMS.Alarms.AccessCommandDispatchPolicy.SettingKey, commandDispatch ? "1" : "0");
            }

            ExportPreferences.Save(settings, body.ExportCommentHeader, body.ExportFilenameTimestamp);

            return Results.Ok(new ConfigResponse(
                settings.GetOrDefault("auth.enabled", "0") == "1",
                (int)settings.GetDoubleOrDefault("auth.lockout.threshold", 5),
                (int)settings.GetDoubleOrDefault("auth.lockout.minutes", 5),
                (int)settings.GetDoubleOrDefault(RetentionService.DaysKey, 30),
                settings.GetDoubleOrDefault(RetentionService.WatermarkGbKey, 0),
                (int)settings.GetDoubleOrDefault(RetentionService.AlarmDaysKey, 365),
                (int)settings.GetDoubleOrDefault(RetentionService.AuditDaysKey, 365),
                (int)settings.GetDoubleOrDefault(RetentionService.AccessDaysKey, MetadataRetentionPruner.DefaultAccessDays),
                AccessHeartbeatPolicy.ParseMissedThreshold(settings.Get(AccessHeartbeatPolicy.MissedSettingKey)),
                AccessCardExpiryPolicy.ReadWarnDays(settings),
                AccessDeniedNotifyPolicy.IsEnabled(settings),
                AccessTimeSyncPolicy.ReadSettings(settings).Enabled,
                AccessTimeSyncPolicy.ReadSettings(settings).IntervalHours,
                AccessTimeSyncPolicy.ReadSettings(settings).MaxOffsetSeconds,
                HeliVMS.Alarms.AccessCommandDispatchPolicy.IsEnabled(settings),
                ExportPreferences.CommentHeaderEnabled(settings),
                ExportPreferences.FilenameTimestampEnabled(settings)));
        });

        api.MapGet("/config/usage", static (RetentionService retention) =>
        {
            // 顯數前先做一次資料夾層級對帳：外部刪檔後用量不會再慢一小時才對（見 ReconcileUsage）。
            var used = retention.ReconcileUsage();
            return Results.Ok(new UsageResponse(
                used,
                used / 1073741824.0,
                retention.RetentionDays,
                retention.WatermarkGb,
                retention.AlarmRetentionDays,
                retention.AuditRetentionDays,
                retention.AccessRetentionDays));
        });

        // 錄影磁碟的健康（S.M.A.R.T.）：與 `GET /recording/capacity`（碟滿了）分開，
        // 因為兩者的處置相反（換碟 vs 清檔）。讀不到時 state=unknown，不會回 healthy。
        api.MapGet("/system/disk-health", static (SqliteStore store, RecordedSegmentPolicy policy) =>
        {
            var roots = policy.Roots;
            var report = DiskHealthCoordinator.ReadConfigured(store, roots.Count > 0 ? roots[0] : null);

            return Results.Ok(new DiskHealthResponse(
                report.Worst.ToString().ToLowerInvariant(),
                report.Failing,
                report.Warning,
                report.Volumes
                    .Select(v => new DiskHealthDrive(
                        v.Root,
                        v.Model,
                        v.Serial,
                        v.Level.ToString().ToLowerInvariant(),
                        v.Attributes?.TemperatureCelsius,
                        v.Attributes?.PendingSectors,
                        v.Attributes?.ReallocatedSectors,
                        v.Attributes?.PowerOnHours))
                    .ToList()));
        });

        api.MapPost("/retention/run", static (RetentionService retention) =>
        {
            var result = retention.RunOnce(DateTime.UtcNow);
            return Results.Ok(new RetentionRunResult(
                result.AgePurged, result.WatermarkPurged, result.BytesFreed, result.AlarmPurged, result.Skipped,
                result.AuditPurged, result.AudioPurged, result.DoorEventPurged, result.HeartbeatPurged));
        });

        // 剩餘可錄時間：與桌面設定中心「儲存」頁同一份實作（RecordingCapacityService），
        // 所以畫面上的數字與 API 的數字不可能互相矛盾。狀態用字串回傳而不是只回秒數——
        // 「沒有樣本（unknown）」與「已低於保留空間（at_reserve）」的處置完全相反，
        // 讓客戶端只看到 remaining_seconds=0 會把它們混成同一件事。
        api.MapGet("/recording/capacity", static (
            SqliteStore store,
            RecordedSegmentPolicy policy,
            TimeProvider clock) =>
        {
            var roots = policy.Roots;
            var report = RecordingCapacityService.Measure(
                store,
                roots.Count > 0 ? roots[0] : null,
                clock.GetUtcNow().UtcDateTime);

            return Results.Ok(new RecordingCapacityResponse(
                report.ReserveBytes,
                report.Window.TotalMinutes,
                CapacityStateName(report.Total),
                report.Total.State == RecordingCapacityState.Known ? report.Total.Remaining.TotalSeconds : 0,
                report.Total.BytesPerHour,
                report.Drives
                    .Select(d => new RecordingCapacityDrive(
                        d.Root,
                        d.TotalBytes,
                        d.FreeBytes,
                        d.WrittenBytes,
                        d.Basis.TotalMinutes,
                        CapacityStateName(d.Estimate),
                        d.Estimate.State == RecordingCapacityState.Known ? d.Estimate.Remaining.TotalSeconds : 0))
                    .ToList()));
        });

        api.MapGet("/evidence", static (EvidenceManifestRepository manifests) =>
        {
            var items = manifests.List()
                .Select(m =>
                {
                    var count = 0;
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(m.ManifestJson);
                        if (doc.RootElement.TryGetProperty("Items", out var arr))
                        {
                            count = arr.GetArrayLength();
                        }
                    }
                    catch (System.Text.Json.JsonException)
                    {
                    }

                    return new EvidenceListItem(m.Id, m.Status, m.CreatedAt, m.LastVerifiedAt, count);
                })
                .ToList();
            return Results.Ok(items);
        });

        api.MapPost("/evidence/package", static (EvidencePackageRequest body, EvidenceManifestRepository manifests, PathAccessPolicy paths) =>
        {
            string bundleName;
            try
            {
                bundleName = PathAccessPolicy.ValidateBundleName(body.BundleName);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            if (body.Files is null or { Count: 0 })
            {
                return Results.BadRequest(new { error = "至少一個來源檔案" });
            }

            foreach (var file in body.Files)
            {
                if (string.IsNullOrWhiteSpace(file))
                {
                    return Results.BadRequest(new { error = "來源檔不可為空" });
                }

                if (!File.Exists(file))
                {
                    return Results.BadRequest(new { error = $"來源檔不存在：{file}" });
                }

                if (!paths.IsAllowed(file))
                {
                    return Results.Json(new { error = paths.DenyMessage(file) }, statusCode: StatusCodes.Status403Forbidden);
                }
            }

            EvidencePackager.BundleManifest manifest;
            try
            {
                manifest = EvidencePackager.BuildManifest(bundleName, body.Files);
            }
            catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            var outDir = paths.EvidenceDir;
            Directory.CreateDirectory(outDir);
            var bundlePath = Path.Combine(outDir, $"{bundleName}-{manifest.BundleId:N}.evp");
            string bundleSha;
            try
            {
                bundleSha = EvidencePackager.Create(bundlePath, manifest, body.Password);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            manifests.Upsert(
                outDir,
                System.Text.Json.JsonSerializer.Serialize(manifest),
                "packaged");
            return Results.Ok(new EvidencePackageResult(
                bundlePath,
                bundleSha,
                manifest.Items.Count,
                manifest.CreatedUtc.ToString("O")));
        });

        api.MapPost("/evidence/verify", static (EvidenceVerifyRequest body, PathAccessPolicy paths) =>
        {
            if (string.IsNullOrWhiteSpace(body.BundlePath) || !File.Exists(body.BundlePath))
            {
                return Results.BadRequest(new { error = "包檔不存在" });
            }

            if (!paths.IsEvidencePath(body.BundlePath))
            {
                return Results.Json(new { error = paths.DenyMessage(body.BundlePath) }, statusCode: StatusCodes.Status403Forbidden);
            }

            EvidencePackager.VerifyResult result;
            try
            {
                result = EvidencePackager.Verify(body.BundlePath, body.Password);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            return Results.Ok(new EvidenceVerifyResult(
                result.Valid,
                result.Expired,
                result.Failures,
                result.Items
                    .Select(i => new EvidenceItemBody(i.RelativePath, i.Sha256, i.SizeBytes, i.Kind))
                    .ToList()));
        });

        api.MapGet("/backup/runs", static (BackupRepository backups) => Results.Ok(backups.ListRuns()));

        api.MapPost("/backup/run", static (BackupRunRequest body, BackupService backup, PathAccessPolicy paths) =>
        {
            if (string.IsNullOrWhiteSpace(body.SourceRoot) || string.IsNullOrWhiteSpace(body.TargetRoot))
            {
                return Results.BadRequest(new { error = "來源與目標目錄必填" });
            }

            if (!Directory.Exists(body.SourceRoot))
            {
                return Results.BadRequest(new { error = "來源目錄不存在" });
            }

            if (!paths.IsAllowed(body.SourceRoot))
            {
                return Results.Json(new { error = paths.DenyMessage(body.SourceRoot) }, statusCode: StatusCodes.Status403Forbidden);
            }

            if (!paths.IsAllowed(body.TargetRoot))
            {
                return Results.Json(new { error = paths.DenyMessage(body.TargetRoot) }, statusCode: StatusCodes.Status403Forbidden);
            }

            try
            {
                var result = backup.Run(body.SourceRoot, body.TargetRoot);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapGet("/door/events", static (int? deviceId, int? doorId, string? card, bool? granted, DateTime? from, DateTime? to, int? limit, DoorEventRepository doors) =>
        {
            var q = new DoorEventQuery(
                deviceId,
                doorId,
                card,
                granted,
                from ?? DateTime.UtcNow.AddDays(-1),
                to,
                Math.Clamp(limit ?? 100, 1, 500));

            return Results.Ok(doors.Query(q)
                .Select(d => new DoorEventItem(d.Id, d.DeviceId, d.DoorId, d.CardId, d.Direction, d.Granted, d.Reason, SqliteStore.Iso(d.OccurredAtUtc), d.Raw))
                .ToList());
        });

        // 門禁事件匯入端點：門禁控制器／中介服務可直接推送刷卡事件；以去重窗吸收重送。
        api.MapPost("/door/events", HandleDoorIngest);

        // 即時門禁事件串流（§187）：WebSocket 連上後輪詢 door_events 的新資料並逐筆推 JSON 幀；
        // 不做跨行程通知，任何來源（API 匯入、桌面輪詢器）寫入的新事件都會被推到。
        api.Map("/access/events/ws", HandleAccessEventStream);

        // 門禁遠端開門（§85）：只有控制器回 T<06>00 才算成功；RBAC 對 POST 預設只允許 admin。
        api.MapPost("/access/doors/{id:long}/open", HandleAccessDoorOpen);

        // 門禁心跳（§154）：控制器與刷卡機的最後一次存活狀態（唯讀查詢；輪詢器寫入）。
        api.MapGet("/access/heartbeats", static (AccessHeartbeatRepository heartbeats) =>
            Results.Ok(heartbeats.List().Select(static h => new AccessHeartbeatBody(
                h.Kind == AccessHeartbeatKind.Device ? "device" : "door",
                h.TargetId,
                h.Online,
                h.LastOkUtc is { } ok ? SqliteStore.Iso(ok) : null,
                h.LastAttemptUtc is { } la ? SqliteStore.Iso(la) : null,
                h.Missed,
                h.LastError,
                h.ChangedUtc is { } ch ? SqliteStore.Iso(ch) : null))));

        // 控制器清單與建立／刪除（§118）：Pongee TCP 控制器（一台＝一條連線）。
        api.MapGet("/access/devices", static (AccessDeviceRepository devices) =>
            Results.Ok(devices.List().Select(static d => new AccessDeviceBody(
                d.Id,
                d.Name,
                d.Protocol,
                d.Host,
                d.Port,
                d.PollMs,
                d.TimeoutMs,
                d.Enabled,
                d.Transport,
                d.SerialPort,
                d.BaudRate,
                d.DataBits,
                d.Parity,
                d.StopBits,
                d.InterfaceMode,
                d.StationAddress))));

        api.MapPost("/access/devices", static (AccessDeviceRequest body, AccessDeviceRepository devices, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = devices.Add(
                    body.Name,
                    body.Host,
                    body.Port,
                    body.Protocol ?? "pongee_tcp",
                    body.PollMs,
                    body.TimeoutMs,
                    body.Enabled,
                    body.Transport,
                    body.SerialPort,
                    body.BaudRate,
                    body.DataBits,
                    body.Parity,
                    body.StopBits,
                    body.InterfaceMode,
                    body.StationAddress);
                audit.Record(
                    ActorOf(context),
                    "access.device.create",
                    AuditCategories.Access,
                    "access_device",
                    id,
                    $"{body.Name}@{body.Host}:{body.Port} transport={body.Transport} serial={body.SerialPort} iface={body.InterfaceMode} station={body.StationAddress}");
                return Results.Created($"/api/access/devices/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/devices/{id:long}", static (long id, AccessDeviceUpdateRequest body, AccessDeviceRepository devices, AuditLogRepository audit, HttpContext context) =>
        {
            var device = devices.Get(id);
            if (device is null)
            {
                return Results.NotFound(new { error = "找不到控制器" });
            }

            var name = body.Name ?? device.Name;
            var host = body.Host ?? device.Host;
            var port = body.Port ?? device.Port;
            var pollMs = body.PollMs ?? device.PollMs;
            var timeoutMs = body.TimeoutMs ?? device.TimeoutMs;
            var enabled = body.Enabled ?? device.Enabled;
            var transport = body.Transport ?? device.Transport;
            var serialPort = body.SerialPort is null ? device.SerialPort : NullIfBlank(body.SerialPort);
            var baudRate = body.BaudRate ?? device.BaudRate;
            var dataBits = body.DataBits ?? device.DataBits;
            var parity = body.Parity ?? device.Parity;
            var stopBits = body.StopBits ?? device.StopBits;
            var interfaceMode = body.InterfaceMode ?? device.InterfaceMode;
            var stationAddress = body.StationAddress ?? device.StationAddress;
            try
            {
                devices.Update(
                    id,
                    name,
                    host,
                    port,
                    device.Protocol,
                    pollMs,
                    timeoutMs,
                    enabled,
                    transport,
                    serialPort,
                    baudRate,
                    dataBits,
                    parity,
                    stopBits,
                    interfaceMode,
                    stationAddress);
                audit.Record(
                    ActorOf(context),
                    "access.device.update",
                    AuditCategories.Access,
                    "access_device",
                    id,
                    $"{name}@{host}:{port} poll={pollMs} timeout={timeoutMs} enabled={enabled} transport={transport} serial={serialPort} iface={interfaceMode} station={stationAddress}");
                var saved = devices.Get(id) ?? device;
                return Results.Ok(new AccessDeviceBody(
                    id,
                    saved.Name,
                    saved.Protocol,
                    saved.Host,
                    saved.Port,
                    saved.PollMs,
                    saved.TimeoutMs,
                    saved.Enabled,
                    saved.Transport,
                    saved.SerialPort,
                    saved.BaudRate,
                    saved.DataBits,
                    saved.Parity,
                    saved.StopBits,
                    saved.InterfaceMode,
                    saved.StationAddress));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/devices/{id:long}", static (long id, AccessDeviceRepository devices, AuditLogRepository audit, HttpContext context) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = "找不到控制器" });
            }

            devices.Delete(id);
            audit.Record(ActorOf(context), "access.device.delete", AuditCategories.Access, "access_device", id);
            return Results.Ok();
        });

        // 控制器管理命令下發（§259）：把 §251 的封包建構器接到控制器管理動作（校時／假日／功能碼／時區／樓層／PM 等）。
        // 欄位語意待實機封包確認，所以預設關閉：設定 access.command_dispatch 為 1／true 才放行（見 AccessCommandDispatchPolicy）。
        api.MapPost("/access/devices/{id:long}/command", async (
            long id,
            AccessDeviceCommandRequest body,
            AccessDeviceRepository devices,
            SqliteStore store,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (!HeliVMS.Alarms.AccessCommandDispatchPolicy.IsEnabled(store))
            {
                return Results.Json(
                    new { error = "控制器命令下發尚未啟用：需實機封包確認，請先把設定 access.command_dispatch 設為 1。" },
                    statusCode: StatusCodes.Status409Conflict);
            }

            if (!HeliVMS.Devices.Pongee.PongeeControllerCommands.TryParse(body.Command, out var command))
            {
                return Results.BadRequest(new { error = "不支援的控制器命令。" });
            }

            if (body.First is < 0 or > 255 || body.Second is < 0 or > 255)
            {
                return Results.BadRequest(new { error = "first／second 必須在 0–255 之間。" });
            }

            var device = devices.Get(id);
            if (device is null)
            {
                return Results.NotFound(new { error = "找不到控制器" });
            }

            var service = new HeliVMS.Devices.Pongee.PongeeControllerCommandService(
                deviceId =>
                {
                    var d = devices.Get(deviceId);
                    return d is null
                        ? null
                        : new HeliVMS.Devices.Pongee.PongeeDeviceEndpoint(
                            d.Id,
                            d.Name,
                            d.Enabled,
                            d.Host,
                            d.Port,
                            d.TimeoutMs,
                            d.Transport,
                            d.SerialPort,
                            d.BaudRate,
                            d.DataBits,
                            d.Parity,
                            d.StopBits,
                            d.InterfaceMode,
                            d.StationAddress);
                },
                endpoint => string.Equals(endpoint.Transport, AccessDeviceRepository.TransportSerial, StringComparison.OrdinalIgnoreCase)
                    ? new HeliVMS.Devices.Pongee.PongeeSerialTransport(new HeliVMS.Devices.Pongee.PongeeSerialSettings(
                        endpoint.SerialPort ?? endpoint.Host,
                        endpoint.BaudRate,
                        endpoint.DataBits,
                        endpoint.Parity,
                        endpoint.StopBits,
                        endpoint.InterfaceMode,
                        endpoint.StationAddress))
                    : new HeliVMS.Devices.Pongee.PongeeTcpTransport(endpoint.Host, endpoint.Port));

            var result = await service.SendAsync(
                id,
                command,
                body.Address,
                body.Value,
                (byte)(body.First ?? 0),
                (byte)(body.Second ?? 0),
                context.RequestAborted);

            audit.Record(
                ActorOf(context),
                "access.controller.command",
                AuditCategories.Access,
                "access_device",
                id,
                $"command={command} address={body.Address ?? device.StationAddress:00} outcome={result.Outcome} raw={result.RawResponse ?? "-"}");

            var response = new AccessDeviceCommandResponse(result.Sent, result.Outcome.ToString(), result.Message, result.RawResponse);
            return result.Outcome switch
            {
                HeliVMS.Devices.Pongee.PongeeControllerCommandOutcome.Sent => Results.Ok(response),
                HeliVMS.Devices.Pongee.PongeeControllerCommandOutcome.DeviceNotFound => Results.NotFound(response),
                HeliVMS.Devices.Pongee.PongeeControllerCommandOutcome.Invalid => Results.BadRequest(response),
                HeliVMS.Devices.Pongee.PongeeControllerCommandOutcome.DeviceDisabled => Results.Json(response, statusCode: StatusCodes.Status409Conflict),
                _ => Results.Json(response, statusCode: StatusCodes.Status502BadGateway),
            };
        });

        api.MapPost("/access/doors", static (AccessDoorCreateRequest body, AccessDoorRepository doors, AccessDeviceRepository devices, ChannelRepository channels, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            if (devices.Get(body.DeviceId) is null)
            {
                return Results.BadRequest(new { error = "找不到控制器" });
            }

            if (body.CameraChannelId is { } cameraId && channels.Get(cameraId) is null)
            {
                return Results.BadRequest(new { error = "找不到攝影機頻道" });
            }

            if (body.AutoOpenGroupId is { } autoGroup && !time.ListGroups().Any(g => g.Id == autoGroup))
            {
                return Results.BadRequest(new { error = "找不到自動開門時段群組" });
            }

            try
            {
                var id = doors.Add(
                    body.DeviceId,
                    body.Address,
                    body.Name,
                    body.DefaultDirection ?? "In",
                    body.Enabled,
                    openSeconds: body.OpenSeconds,
                    cameraChannelId: body.CameraChannelId,
                    autoOpenGroupId: body.AutoOpenGroupId,
                    antiPassbackMode: body.AntiPassbackMode ?? "off",
                    repeatCardSeconds: body.RepeatCardSeconds ?? 0);
                audit.Record(ActorOf(context), "access.door.create", AuditCategories.Access, "access_door", id, $"device={body.DeviceId} addr={body.Address} name={body.Name} open={body.OpenSeconds} camera={body.CameraChannelId} autoOpen={body.AutoOpenGroupId}");
                return Results.Created($"/api/access/doors/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "這個位址已經有門了" });
            }
        });

        api.MapDelete("/access/doors/{id:long}", static (long id, AccessDoorRepository doors, AuditLogRepository audit, HttpContext context) =>
        {
            if (doors.Get(id) is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            doors.Delete(id);
            audit.Record(ActorOf(context), "access.door.delete", AuditCategories.Access, "access_door", id);
            return Results.Ok();
        });

        // 門清單與綁定設定（§115）：列出所有門的比對旗標與時段群組綁定；PATCH 只改綁定欄位。
        // 門清單（§166）：附自動開門時段群組、上次觸發時段與此刻是否在自動開門時段內。
        api.MapGet("/access/doors", static (AccessDoorRepository doors, AccessTimeRepository time) =>
        {
            // §175：群組／時段／假日一次預載，避免每道門各查一次（N+1）。
            var now = DateTime.UtcNow;
            var offset = TimeZoneInfo.Local.GetUtcOffset(now);
            var groupIds = time.ListGroups().Select(static g => g.Id).ToHashSet();
            var holidays = time.HolidaySet();
            var windowsByGroup = new Dictionary<long, IReadOnlyList<AccessTimeWindow>>();

            IReadOnlyList<AccessTimeWindow> WindowsOf(long groupId)
            {
                if (!windowsByGroup.TryGetValue(groupId, out var cached))
                {
                    cached = time.ListWindowsForGroup(groupId);
                    windowsByGroup[groupId] = cached;
                }

                return cached;
            }

            bool ActiveOf(AccessDoor d) => d.Enabled
                && d.AutoOpenGroupId is { } gid
                && groupIds.Contains(gid)
                && AccessAutoOpenPolicy.IsActive(WindowsOf(gid), now, offset, holidays);

            return Results.Ok(doors.List().Select(d => new AccessDoorBody(
                d.Id,
                d.DeviceId,
                d.Address,
                d.Name,
                d.DefaultDirection,
                d.Enabled,
                d.CompareCard,
                d.CompareTimezone,
                d.CompareValidity,
                d.TimeGroupId,
                d.FreeAccessGroupId,
                d.OpenSeconds,
                d.CameraChannelId,
                d.ClockOffsetSeconds,
                d.LastTimeSyncUtc is { } synced ? SqliteStore.Iso(synced) : null,
                d.AutoOpenGroupId,
                d.AutoOpenLastSlotUtc is { } slot ? SqliteStore.Iso(slot) : null,
                ActiveOf(d),
                d.AntiPassbackMode,
                d.RepeatCardSeconds)));
        });

        // 進出報表（考勤，§179／§180）：把 door_events 依「本地日期＋卡號」彙總（首次進／最後出／進出次數／
        // 被拒／在場分鐘），再依卡號合併成區間彙總（§180）。查詢區間上限 92 天；from 預設 7 天前、
        // to 預設明天（左閉右開）。
        api.MapGet("/access/attendance", static (DateTime? from, DateTime? to, int? utcOffsetMinutes, DoorEventRepository events) =>
        {
            var (fromUtc, toUtc, offset, error) = ResolveAttendanceRange(from, to, utcOffsetMinutes);
            if (error is not null)
            {
                return Results.BadRequest(new { error });
            }

            var rows = events.Query(new DoorEventQuery(FromUtc: fromUtc, ToUtc: toUtc, Limit: 50_000));
            var days = AccessAttendancePolicy.Build(rows, offset);
            var cards = AccessAttendancePolicy.BuildCardSummary(days);
            return Results.Ok(new AccessAttendanceResponse(
                SqliteStore.Iso(fromUtc),
                SqliteStore.Iso(toUtc),
                days.Sum(static d => d.DeniedCount),
                days.Select(static d => new AccessAttendanceDayBody(
                    d.Date,
                    d.CardId,
                    d.FirstInUtc is { } first ? SqliteStore.Iso(first) : null,
                    d.LastOutUtc is { } last ? SqliteStore.Iso(last) : null,
                    d.InCount,
                    d.OutCount,
                    d.DeniedCount,
                    d.SpanMinutes)).ToList(),
                cards.Select(static c => new AccessAttendanceCardSummaryBody(
                    c.CardId,
                    c.FirstInUtc is { } first ? SqliteStore.Iso(first) : null,
                    c.LastOutUtc is { } last ? SqliteStore.Iso(last) : null,
                    c.InCount,
                    c.OutCount,
                    c.DeniedCount,
                    c.TotalSpanMinutes,
                    c.Days)).ToList()));
        });

        // 進出報表 CSV 匯出（§180）：part=days（日明細）／cards（依卡彙總）／all（兩段，預設）；
        // UTF-8 BOM、RFC 4180 跳脫、Content-Disposition 附件；查詢區間規則與 JSON 端點相同。
        api.MapGet("/access/attendance/csv", HandleAttendanceCsv);

        // 門禁總覽（§178）：唯讀彙總，viewer 可用。控制器／門線上數來自心跳表；作用中互鎖看
        // access_door_openings（剩餘秒 > 0）；自動開門中與門清單同一套規則（一次預載群組／時段／假日）；
        // 卡片到期讀提醒天數設定；今日放行／拒絕用 AccessStatsRepository 的當日彙總。
        // 門禁總覽（§178；§194 起計算抽到 Storage 的 AccessOverviewBuilder，與桌面門禁頁總覽共用同一份規則）。
        api.MapGet("/access/overview", static (SqliteStore store) =>
        {
            var now = DateTime.UtcNow;
            var overview = AccessOverviewBuilder.Build(store, now);
            return Results.Ok(new AccessOverviewResponse(
                overview.Devices,
                overview.DevicesOnline,
                overview.Doors,
                overview.DoorsOnline,
                overview.ActiveInterlocks,
                overview.ActiveEmergencyReleases,
                overview.AutoOpenActive,
                overview.Cards,
                overview.CardsExpiringSoon,
                overview.CardsExpired,
                overview.GrantedToday,
                overview.DeniedToday,
                SqliteStore.Iso(now)));
        });

        // 互鎖狀態（§178）：哪幾道門開著（剩餘秒）與各互鎖門組是否作用中；唯讀，viewer 可用。
        api.MapGet("/access/interlock-status", static (AccessDoorRepository doors, AccessInterlockRepository interlock) =>
        {
            var now = DateTime.UtcNow;
            var doorById = doors.List().ToDictionary(static d => d.Id, static d => d.Name);
            var openings = new Dictionary<long, AccessDoorOpening>();
            foreach (var doorId in doorById.Keys)
            {
                if (interlock.GetOpening(doorId) is { } opening && opening.IsOpenAt(now))
                {
                    openings[doorId] = opening;
                }
            }

            var openDoors = openings
                .Select(pair => new AccessOpenDoorBody(pair.Key, doorById[pair.Key], RemainingSeconds(pair.Value, now)))
                .OrderBy(static d => d.DoorId)
                .ToList();

            var groups = interlock.ListGroups().Select(g =>
            {
                var doorIds = interlock.ListDoorIds(g.Id);
                var openIds = doorIds.Where(openings.ContainsKey).ToList();
                var remaining = openIds.Count == 0 ? 0 : openIds.Max(id => RemainingSeconds(openings[id], now));
                return new AccessInterlockGroupStateBody(g.Id, g.Name, doorIds, openIds.Count > 0, openIds, remaining);
            }).ToList();

            return Results.Ok(new AccessInterlockStatusResponse(SqliteStore.Iso(now), openDoors, groups));
        });

        // 某道門的一週時段（§159）：時段群組與不管制時段各展開一份唯讀清單；沒綁群組時回空清單。
        api.MapGet("/access/doors/{id:long}/schedule", static (long id, AccessDoorRepository doors, AccessTimeRepository time) =>
        {
            var door = doors.Get(id);
            if (door is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var groups = time.ListGroups();
            string? GroupName(long? groupId) => groupId is { } gid
                ? groups.FirstOrDefault(g => g.Id == gid)?.Name
                : null;

            return Results.Ok(new AccessDoorScheduleResponse(
                door.Id,
                door.Name,
                door.CompareTimezone,
                door.TimeGroupId,
                GroupName(door.TimeGroupId),
                AccessWeeklySchedule.Expand(door.TimeGroupId is { } gid2 ? time.ListWindowsForGroup(gid2) : []).Select(static w => new AccessWeeklyWindowBody(
                    w.Weekday,
                    AccessWeeklySchedule.FormatMinute(w.StartMinute),
                    AccessWeeklySchedule.FormatMinute(w.EndMinute),
                    w.StartMinute,
                    w.EndMinute,
                    w.CrossesMidnight,
                    w.ContinuesFromPreviousDay)).ToList(),
                door.FreeAccessGroupId,
                GroupName(door.FreeAccessGroupId),
                AccessWeeklySchedule.Expand(door.FreeAccessGroupId is { } fid ? time.ListWindowsForGroup(fid) : []).Select(static w => new AccessWeeklyWindowBody(
                    w.Weekday,
                    AccessWeeklySchedule.FormatMinute(w.StartMinute),
                    AccessWeeklySchedule.FormatMinute(w.EndMinute),
                    w.StartMinute,
                    w.EndMinute,
                    w.CrossesMidnight,
                    w.ContinuesFromPreviousDay)).ToList()));
        });

        // 刷卡機對時（§161）：以主機 UTC 為基準記錄每道門（刷卡機）的對時時刻與時鐘偏移；
        // Pongee 尚未解出寫入控制器時鐘的命令，這裡是軟體端的對齊與補償（事件與判定以主機時間為準）。
        api.MapGet("/access/doors/{id:long}/time", static (long id, AccessDoorRepository doors) =>
        {
            var door = doors.Get(id);
            if (door is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var now = DateTime.UtcNow;
            return Results.Ok(new AccessDoorTimeResponse(
                door.Id,
                door.Name,
                SqliteStore.Iso(now),
                door.ClockOffsetSeconds,
                SqliteStore.Iso(AccessClockAlignment.DeviceUtc(now, door.ClockOffsetSeconds)),
                door.LastTimeSyncUtc is { } synced ? SqliteStore.Iso(synced) : null));
        });

        api.MapPost("/access/doors/{id:long}/time-sync", static (long id, AccessTimeSyncRequest? body, AccessDoorRepository doors, AuditLogRepository audit, HttpContext context) =>
        {
            var door = doors.Get(id);
            if (door is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var offset = body?.OffsetSeconds;
            if (offset is { } requested && !AccessClockAlignment.IsValidOffset(requested))
            {
                return Results.BadRequest(new { error = $"時鐘偏移必須在 ±{AccessClockAlignment.MaxOffsetSeconds} 秒之間" });
            }

            var now = DateTime.UtcNow;
            doors.RecordTimeSync(id, now, offset);
            var effectiveOffset = offset ?? door.ClockOffsetSeconds;
            audit.Record(
                ActorOf(context),
                "access.door.timesync",
                AuditCategories.Access,
                "access_door",
                id,
                $"offset={effectiveOffset} host={SqliteStore.Iso(now)}");
            return Results.Ok(new AccessDoorTimeResponse(
                door.Id,
                door.Name,
                SqliteStore.Iso(now),
                effectiveOffset,
                SqliteStore.Iso(AccessClockAlignment.DeviceUtc(now, effectiveOffset)),
                SqliteStore.Iso(now)));
        });

        api.MapPost("/access/time-sync", static (AccessDoorRepository doors, AuditLogRepository audit, HttpContext context) =>
        {
            var now = DateTime.UtcNow;
            var updated = doors.RecordTimeSyncAll(now);
            audit.Record(
                ActorOf(context),
                "access.timesync.all",
                AuditCategories.Access,
                "access_door",
                null,
                $"doors={updated} host={SqliteStore.Iso(now)}");
            return Results.Ok(new AccessTimeSyncAllResponse((int)updated, SqliteStore.Iso(now)));
        });

        api.MapGet("/access/time-sync", static (AccessDoorRepository doors) =>
        {
            var now = DateTime.UtcNow;
            var host = SqliteStore.Iso(now);
            return Results.Ok(doors.List().Select(d => new AccessDoorTimeResponse(
                d.Id,
                d.Name,
                host,
                d.ClockOffsetSeconds,
                SqliteStore.Iso(AccessClockAlignment.DeviceUtc(now, d.ClockOffsetSeconds)),
                d.LastTimeSyncUtc is { } synced ? SqliteStore.Iso(synced) : null)));
        });

        api.MapPatch("/access/doors/{id:long}", static (long id, AccessDoorSettingsRequest body, AccessDoorRepository doors, AccessTimeRepository time, ChannelRepository channels, AuditLogRepository audit, HttpContext context) =>
        {
            var door = doors.Get(id);
            if (door is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var groupIds = time.ListGroups().Select(static g => g.Id).ToHashSet();
            if (body.TimeGroupId is { } tg && !groupIds.Contains(tg))
            {
                return Results.BadRequest(new { error = "找不到時段群組" });
            }

            if (body.FreeAccessGroupId is { } fg && !groupIds.Contains(fg))
            {
                return Results.BadRequest(new { error = "找不到不管制時段群組" });
            }

            if (body.CameraChannelId is { } cameraId && channels.Get(cameraId) is null)
            {
                return Results.BadRequest(new { error = "找不到攝影機頻道" });
            }

            if (body.ClockOffsetSeconds is { } offsetSeconds && !AccessClockAlignment.IsValidOffset(offsetSeconds))
            {
                return Results.BadRequest(new { error = $"時鐘偏移必須在 ±{AccessClockAlignment.MaxOffsetSeconds} 秒之間" });
            }

            // 自動開門群組（§166）：0＝清除（不自動開門）、省略＝保留、其餘必須存在。
            if (body.AutoOpenGroupId is { } autoGroupId && autoGroupId != 0 && !groupIds.Contains(autoGroupId))
            {
                return Results.BadRequest(new { error = "找不到自動開門時段群組" });
            }

            var name = body.Name ?? door.Name;
            var direction = body.DefaultDirection ?? door.DefaultDirection;
            var enabled = body.Enabled ?? door.Enabled;
            var openSeconds = body.OpenSeconds ?? door.OpenSeconds;
            try
            {
                doors.Update(
                    id,
                    door.Address,
                    name,
                    direction,
                    enabled,
                    body.CompareCard,
                    body.CompareTimezone,
                    body.CompareValidity,
                    body.TimeGroupId,
                    body.FreeAccessGroupId,
                    openSeconds,
                    body.CameraChannelId,
                    body.ClockOffsetSeconds,
                    body.AutoOpenGroupId,
                    body.AntiPassbackMode,
                    body.RepeatCardSeconds);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            audit.Record(
                ActorOf(context),
                "access.door.settings",
                AuditCategories.Access,
                "access_door",
                id,
                $"name={name} dir={direction} enabled={enabled} open={openSeconds} compare={body.CompareCard}/{body.CompareTimezone}/{body.CompareValidity} tg={body.TimeGroupId} fg={body.FreeAccessGroupId} camera={body.CameraChannelId} clockOffset={body.ClockOffsetSeconds} autoOpen={body.AutoOpenGroupId} ap={body.AntiPassbackMode} repeat={body.RepeatCardSeconds}");
            // 回應以實際存進去的值為準（倉儲會把方向正規化成 In／Out）。
            var saved = doors.Get(id) ?? door;
            return Results.Ok(new AccessDoorBody(
                saved.Id,
                saved.DeviceId,
                saved.Address,
                saved.Name,
                saved.DefaultDirection,
                saved.Enabled,
                saved.CompareCard,
                saved.CompareTimezone,
                saved.CompareValidity,
                saved.TimeGroupId,
                saved.FreeAccessGroupId,
                saved.OpenSeconds,
                saved.CameraChannelId,
                saved.ClockOffsetSeconds,
                saved.LastTimeSyncUtc is { } syncedAt ? SqliteStore.Iso(syncedAt) : null,
                saved.AutoOpenGroupId,
                saved.AutoOpenLastSlotUtc is { } savedSlot ? SqliteStore.Iso(savedSlot) : null,
                IsAutoOpenActive(saved, time, DateTime.UtcNow),
                saved.AntiPassbackMode,
                saved.RepeatCardSeconds));
        });

        // 讀卡機／控制器參數（§238）：只存與顯示，不下發。GET 回整列（沒存過回預設），PATCH 只改有給的欄位。
        api.MapGet("/access/doors/{id:long}/params", static (long id, AccessReaderParamsRepository readerParams) =>
        {
            var current = readerParams.Get(id);
            return current is null
                ? Results.NotFound(new { error = "找不到門" })
                : Results.Ok(ToReaderParamsBody(id, current));
        });

        api.MapPatch("/access/doors/{id:long}/params", static (long id, AccessReaderParamsPatch body, AccessReaderParamsRepository readerParams, AuditLogRepository audit, HttpContext context) =>
        {
            var current = readerParams.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var next = ApplyReaderParamsPatch(current, body);
            try
            {
                readerParams.Save(id, next);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            audit.Record(
                ActorOf(context),
                "access.door.params",
                AuditCategories.Access,
                "access_door",
                id,
                $"openSec={next.OpenSecCode} opCard={next.OpCard} repeatCard={next.RepeatCardTime} trialError={next.TrialError} polling={next.Polling} connect={next.ConnectMode} readerType={next.ReaderType} advancedKeypad={next.KeypadLock} customMsg={next.CustomMessage} apbClear={next.AntiPassbackClear} autoClear={next.AutoClearHours} lcdEmp={next.LcdShowEmpId} advTimeSignal={next.AdvancedTimeSignal}");
            return Results.Ok(ToReaderParamsBody(id, readerParams.Get(id) ?? next));
        });

        // 門密碼（§240）：只存與顯示，不下發。GET 回整列（沒存過回全部未設定），PATCH 只改有給的欄位，DELETE 全部清除。
        api.MapGet("/access/doors/{id:long}/pins", static (long id, AccessDoorPinsRepository pins) =>
        {
            var current = pins.Get(id);
            return current is null
                ? Results.NotFound(new { error = "找不到門" })
                : Results.Ok(ToDoorPinsBody(id, current));
        });

        api.MapPatch("/access/doors/{id:long}/pins", static (long id, AccessDoorPinsPatch body, AccessDoorPinsRepository pins, AuditLogRepository audit, HttpContext context) =>
        {
            var current = pins.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var next = ApplyDoorPinsPatch(current, body);
            try
            {
                pins.Save(id, next);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            audit.Record(
                ActorOf(context),
                "access.door.pins",
                AuditCategories.Access,
                "access_door",
                id,
                $"pins={next.Count}");
            return Results.Ok(ToDoorPinsBody(id, pins.Get(id) ?? next));
        });

        api.MapDelete("/access/doors/{id:long}/pins", static (long id, AccessDoorPinsRepository pins, AuditLogRepository audit, HttpContext context) =>
        {
            if (!pins.Clear(id))
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            audit.Record(ActorOf(context), "access.door.pins.clear", AuditCategories.Access, "access_door", id, "pins=0");
            return Results.Ok(ToDoorPinsBody(id, pins.Get(id) ?? new AccessDoorPins()));
        });

        // 自動班別（§249）：只存與顯示，不下發。AutoClass（勤務代碼／起迄／星期）的 CRUD。
        api.MapGet("/access/auto-classes", static (AccessAutoClassRepository classes) =>
            Results.Ok(classes.List().Select(ToAutoClassBody)));

        api.MapPost("/access/auto-classes", static (AccessAutoClassRequest body, AccessAutoClassRepository classes, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = classes.Add(body.ClassCode, body.StartTime, body.EndTime, body.WeekdayMask, body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "access.auto_class.create",
                    AuditCategories.Access,
                    "access_auto_class",
                    id,
                    $"{body.ClassCode} {body.StartTime}-{body.EndTime} mask={body.WeekdayMask}");
                return Results.Created($"/api/access/auto-classes/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/auto-classes/{id:long}", static (long id, AccessAutoClassUpdateRequest body, AccessAutoClassRepository classes, AuditLogRepository audit, HttpContext context) =>
        {
            var current = classes.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到自動班別" });
            }

            var code = body.ClassCode ?? current.ClassCode;
            var start = body.StartTime ?? current.StartTime;
            var end = body.EndTime ?? current.EndTime;
            var mask = body.WeekdayMask ?? current.WeekdayMask;
            var enabled = body.Enabled ?? current.Enabled;
            try
            {
                classes.Update(id, code, start, end, mask, enabled);
                audit.Record(
                    ActorOf(context),
                    "access.auto_class.update",
                    AuditCategories.Access,
                    "access_auto_class",
                    id,
                    $"{code} {start}-{end} mask={mask} enabled={enabled}");
                return Results.Ok(ToAutoClassBody(classes.Get(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/auto-classes/{id:long}", static (long id, AccessAutoClassRepository classes, AuditLogRepository audit, HttpContext context) =>
        {
            if (!classes.Delete(id))
            {
                return Results.NotFound(new { error = "找不到自動班別" });
            }

            audit.Record(ActorOf(context), "access.auto_class.delete", AuditCategories.Access, "access_auto_class", id);
            return Results.Ok();
        });

        // 電梯／樓層控制（§248）：只存與顯示，不下發。Elevator（樓層群組）、RelayDefine（樓層名稱 1–96）與 Door.EID 綁定。
        api.MapGet("/access/elevators", static (AccessElevatorRepository elevators) =>
            Results.Ok(elevators.ListElevators().Select(ToElevatorBody)));

        api.MapPost("/access/elevators", static (AccessElevatorRequest body, AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = elevators.AddElevator(body.ElevatorNo, body.Name, body.Access, body.UploadCode);
                audit.Record(
                    ActorOf(context),
                    "access.elevator.create",
                    AuditCategories.Access,
                    "access_elevator",
                    id,
                    $"{body.ElevatorNo} {body.Name}");
                return Results.Created($"/api/access/elevators/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/elevators/{id:long}", static (long id, AccessElevatorUpdateRequest body, AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            var current = elevators.GetElevator(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到樓層群組" });
            }

            var no = body.ElevatorNo ?? current.ElevatorNo;
            var name = body.Name ?? current.Name;
            var access = body.Access ?? current.Access;
            var uploadCode = body.UploadCode ?? current.UploadCode;
            try
            {
                elevators.UpdateElevator(id, no, name, access, uploadCode);
                audit.Record(
                    ActorOf(context),
                    "access.elevator.update",
                    AuditCategories.Access,
                    "access_elevator",
                    id,
                    $"{no} {name}");
                return Results.Ok(ToElevatorBody(elevators.GetElevator(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/elevators/{id:long}", static (long id, AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            if (!elevators.DeleteElevator(id))
            {
                return Results.NotFound(new { error = "找不到樓層群組" });
            }

            audit.Record(ActorOf(context), "access.elevator.delete", AuditCategories.Access, "access_elevator", id);
            return Results.Ok();
        });

        api.MapGet("/access/floor-relays", static (AccessElevatorRepository elevators) =>
            Results.Ok(elevators.ListRelays().Select(static r => new AccessFloorRelayBody(r.RelayId, r.Name))));

        api.MapPatch("/access/floor-relays/{relayId:int}", static (int relayId, AccessFloorRelayUpdateRequest body, AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                elevators.SetRelayName(relayId, body.Name);
                audit.Record(
                    ActorOf(context),
                    "access.floor_relay.update",
                    AuditCategories.Access,
                    "access_floor_relay",
                    relayId,
                    body.Name ?? string.Empty);
                return Results.Ok(new AccessFloorRelayBody(
                    relayId,
                    elevators.ListRelays().FirstOrDefault(r => r.RelayId == relayId)?.Name ?? string.Empty));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapGet("/access/door-elevators", static (AccessElevatorRepository elevators) =>
            Results.Ok(elevators.ListDoorElevators().Select(static d => new AccessDoorElevatorBody(d.DoorId, d.DoorName, d.DoorAddress, d.ElevatorNo))));

        api.MapPatch("/access/door-elevators/{doorId:long}", static (long doorId, AccessDoorElevatorUpdateRequest body, AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                elevators.SetDoorElevator(doorId, body.ElevatorNo);
                var row = elevators.ListDoorElevators().FirstOrDefault(d => d.DoorId == doorId);
                audit.Record(
                    ActorOf(context),
                    "access.door_elevator.set",
                    AuditCategories.Access,
                    "access_door",
                    doorId,
                    $"elevator={body.ElevatorNo ?? "(none)"}");
                return row is null
                    ? Results.NotFound(new { error = "找不到門" })
                    : Results.Ok(new AccessDoorElevatorBody(row.DoorId, row.DoorName, row.DoorAddress, row.ElevatorNo));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // 樓層參數上傳與樓層參數規劃（§338）：需實機封包者一律 pending-hardware 佔位。
        api.MapPost("/access/elevators/upload", static (AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            var count = elevators.ListElevators().Count;
            audit.Record(ActorOf(context), "access.elevator.upload", AuditCategories.Access, "access_elevator", null, $"count={count}");
            return Results.Ok(new AccessPendingHardwareBody(
                "pending-hardware",
                "樓層群組下發命令待實機封包確認，已記錄待下發。",
                "elevators"));
        });

        api.MapPost("/access/floor-relays/upload", static (AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            var count = elevators.ListRelays().Count;
            audit.Record(ActorOf(context), "access.floor_relay.upload", AuditCategories.Access, "access_floor_relay", null, $"count={count}");
            return Results.Ok(new AccessPendingHardwareBody(
                "pending-hardware",
                "樓層名稱下發命令待實機封包確認，已記錄待下發。",
                "floor_relays"));
        });

        api.MapPost("/access/door-elevators/upload", static (AccessElevatorRepository elevators, AuditLogRepository audit, HttpContext context) =>
        {
            var count = elevators.ListDoorElevators().Count;
            audit.Record(ActorOf(context), "access.door_elevator.upload", AuditCategories.Access, "access_door", null, $"count={count}");
            return Results.Ok(new AccessPendingHardwareBody(
                "pending-hardware",
                "電梯樓層對應下發命令待實機封包確認，已記錄待下發。",
                "door_elevators"));
        });

        api.MapGet("/access/devices/{id:long}/floor-plan", static (
            long id,
            AccessDeviceRepository devices,
            AccessFloorPlanService floorPlans) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            return Results.Ok(ToFloorPlanBody(floorPlans.GetPlan(id)));
        });

        api.MapPost("/access/devices/{id:long}/floor-plan/apply", static (
            long id,
            AccessDeviceRepository devices,
            AccessFloorPlanService floorPlans,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            var result = floorPlans.Apply(id, ActorOf(context));
            audit.Record(
                ActorOf(context),
                "access.floor_plan.apply",
                AuditCategories.Access,
                "access_device",
                id,
                $"floors={result.FloorCount} doors={result.DoorCount} job={result.Job.Job.Id}");
            return Results.Ok(ToFloorPlanApplyBody(result));
        });

        // 資料庫維護（§247）：對應 Pongee frmDatabase。全部是本機 DB 動作、不涉硬體、不下發；
        // 匯入一律有列數上限與乾跑（DryRun）；每個動作寫稽核 maintenance.db.*。
        api.MapGet("/maintenance/database", static (DatabaseMaintenanceRepository db) =>
        {
            var summary = db.Summary();
            return Results.Ok(new
            {
                doorEvents = summary.DoorEvents,
                auditEntries = summary.AuditEntries,
                databaseBytes = summary.DatabaseBytes,
                maxExportRows = DatabaseMaintenanceRepository.MaxExportRows,
                maxImportRows = DatabaseMaintenanceRepository.MaxImportRows,
            });
        });

        api.MapPost("/maintenance/database/clear-door-events", static (MaintenanceClearRequest body, DatabaseMaintenanceRepository db, AuditLogRepository audit, HttpContext context) =>
        {
            if (!TryParseOptionalUtc(body.BeforeUtc, out var before, out var error))
            {
                return Results.BadRequest(new { error });
            }

            var deleted = db.ClearDoorEvents(before);
            audit.Record(
                ActorOf(context),
                "maintenance.db.clear_door_events",
                AuditCategories.Config,
                "database",
                0,
                $"deleted={deleted} before={body.BeforeUtc ?? "all"}");
            return Results.Ok(new { deleted, beforeUtc = before is { } b ? SqliteStore.Iso(b) : null });
        });

        api.MapPost("/maintenance/database/clear-history", static (MaintenanceClearRequest body, DatabaseMaintenanceRepository db, AuditLogRepository audit, HttpContext context) =>
        {
            if (!TryParseOptionalUtc(body.BeforeUtc, out var before, out var error))
            {
                return Results.BadRequest(new { error });
            }

            var deleted = db.ClearAuditLog(before);
            audit.Record(
                ActorOf(context),
                "maintenance.db.clear_history",
                AuditCategories.Config,
                "database",
                0,
                $"deleted={deleted} before={body.BeforeUtc ?? "all"}");
            return Results.Ok(new { deleted, beforeUtc = before is { } b ? SqliteStore.Iso(b) : null });
        });

        api.MapPost("/maintenance/database/vacuum", static (DatabaseMaintenanceRepository db, AuditLogRepository audit, HttpContext context) =>
        {
            var result = db.Vacuum();
            audit.Record(
                ActorOf(context),
                "maintenance.db.vacuum",
                AuditCategories.Config,
                "database",
                0,
                $"before={result.BeforeBytes} after={result.AfterBytes}");
            return Results.Ok(new { beforeBytes = result.BeforeBytes, afterBytes = result.AfterBytes });
        });

        api.MapGet("/maintenance/database/export/door-events", async (int? limit, DatabaseMaintenanceRepository db, AuditLogRepository audit, HttpContext context) =>
        {
            var csv = db.ExportDoorEventsCsv(limit ?? DatabaseMaintenanceRepository.MaxExportRows);
            var rows = Math.Max(0, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length - 1);
            audit.Record(ActorOf(context), "maintenance.db.export_door_events", AuditCategories.Config, "database", 0, $"rows={rows}");
            context.Response.ContentType = "text/csv; charset=utf-8";
            context.Response.Headers.ContentDisposition = $"attachment; filename=door-events-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
            await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
            await context.Response.WriteAsync(csv);
        });

        api.MapPost("/maintenance/database/import/door-events", static (MaintenanceImportCsvRequest body, DatabaseMaintenanceRepository db, AuditLogRepository audit, HttpContext context) =>
        {
            var report = db.ImportDoorEventsCsv(body.Csv, body.DryRun);
            audit.Record(
                ActorOf(context),
                "maintenance.db.import_door_events",
                AuditCategories.Config,
                "database",
                0,
                $"dryRun={body.DryRun} total={report.Total} imported={report.Imported} invalid={report.Invalid} duplicates={report.Duplicates}");
            return Results.Ok(ToImportReportBody(report));
        });

        api.MapPost("/maintenance/database/import/legacy", static (MaintenanceImportLegacyRequest body, DatabaseMaintenanceRepository db, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var report = db.ImportLegacyDatabase(body.Path, body.DryRun);
                audit.Record(
                    ActorOf(context),
                    "maintenance.db.import_legacy",
                    AuditCategories.Config,
                    "database",
                    0,
                    $"dryRun={body.DryRun} total={report.Total} imported={report.Imported} duplicates={report.Duplicates}");
                return Results.Ok(ToImportReportBody(report));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // 查詢卡機可通行卡（§246，唯讀）：對應 Pongee frmInquireReader。不寫任何資料、不下發。
        api.MapGet("/access/reader-inquiry", static (long? deviceId, long? timeGroupId, string? cardNo, int? limit, AccessReaderInquiryRepository inquiry) =>
        {
            if (limit is { } requested && (requested < 1 || requested > AccessReaderInquiryRepository.MaxLimit))
            {
                return Results.BadRequest(new { error = $"limit 必須在 1–{AccessReaderInquiryRepository.MaxLimit} 之間。" });
            }

            if (deviceId is { } dev && !inquiry.DeviceExists(dev))
            {
                return Results.NotFound(new { error = "找不到控制器" });
            }

            if (timeGroupId is { } tg && !inquiry.TimeGroupExists(tg))
            {
                return Results.NotFound(new { error = "找不到時段群組" });
            }

            var result = inquiry.Search(deviceId, timeGroupId, cardNo, limit ?? AccessReaderInquiryRepository.DefaultLimit);
            return Results.Ok(new AccessReaderInquiryBody(
                deviceId,
                timeGroupId,
                string.IsNullOrWhiteSpace(cardNo) ? null : cardNo.Trim(),
                result.Limit,
                result.Truncated,
                result.Rows.Select(static r => new AccessReaderInquiryRowBody(
                    r.CardNo,
                    r.EmployeeName,
                    r.EmpId,
                    r.DepartmentName,
                    r.Mode,
                    r.DoorId,
                    r.DoorName,
                    r.DoorAddress,
                    r.DeviceId,
                    r.DeviceName)).ToList()));
        });

        // 合併查詢（§266，唯讀，對應 Pongee frmInquiry）：部門／人員／員工編號／卡號／日期範圍／控制器／門／狀態／方向。
        // 不寫任何資料、不下發；viewer 可用。
        api.MapGet("/access/inquiry", static (
            long? departmentId,
            string? employee,
            string? empId,
            string? cardNo,
            DateTime? from,
            DateTime? to,
            long? deviceId,
            long? doorId,
            bool? granted,
            string? direction,
            int? limit,
            AccessEventInquiryRepository inquiry) =>
        {
            if (limit is { } requested && (requested < 1 || requested > AccessEventInquiryRepository.MaxLimit))
            {
                return Results.BadRequest(new { error = $"limit 必須在 1–{AccessEventInquiryRepository.MaxLimit} 之間。" });
            }

            AccessInquiryResult result;
            try
            {
                result = inquiry.Search(new AccessInquiryQuery(
                    departmentId,
                    employee,
                    empId,
                    cardNo,
                    from ?? DateTime.UtcNow.AddDays(-7),
                    to,
                    deviceId,
                    doorId,
                    granted,
                    direction,
                    limit ?? AccessEventInquiryRepository.DefaultLimit));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            return Results.Ok(new AccessInquiryBody(
                result.Limit,
                result.Truncated,
                result.Rows.Select(static r => new AccessInquiryRowBody(
                    r.EventId,
                    SqliteStore.Iso(r.OccurredAtUtc),
                    r.CardNo,
                    r.Direction,
                    r.Granted,
                    r.Reason,
                    r.DoorId,
                    r.DoorName,
                    r.DeviceId,
                    r.DeviceName,
                    r.EmpId,
                    r.EmployeeName,
                    r.DepartmentName)).ToList()));
        });

        // 合併查詢 CSV 匯出（§266）：同一組條件、UTF-8 BOM、上限 500 筆。
        api.MapGet("/access/inquiry/csv", HandleAccessInquiryCsv);

        // 卡機型號能力表（§330，門禁重設計）：唯讀清單，供新 UI 下拉選單與下發前驗證。
        api.MapGet("/access/models", static () => Results.Ok(
            AccessDeviceModels.All.Select(static m => new AccessDeviceModelBody(
                m.Model,
                m.Family,
                m.CardDigits,
                m.CompareModes,
                m.TimeZoneTypes,
                m.DirectionModes,
                m.Notes)).ToList()));

        // 權限群組 TG1–TG10（§331 門禁重設計）：群組、成員、門×時段矩陣；只存與顯示，上傳命令待實機確認。
        api.MapGet("/access/permission-groups", static (AccessPermissionGroupRepository groups) =>
            Results.Ok(groups.ListGroups().Select(static g => new AccessPermissionGroupBody(
                g.Id, g.Code, g.Name, g.FloorGroupNo, g.MultiDoorOneOut, g.Legal, g.AllTime,
                g.MemberCount, g.MatrixCount,
                g.UpdatedAtUtc is { } u ? SqliteStore.Iso(u) : null)).ToList()));

        api.MapPost("/access/permission-groups", static (
            AccessPermissionGroupRequest body,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                var id = groups.AddGroup(
                    body.Code,
                    body.Name,
                    body.FloorGroupNo,
                    body.MultiDoorOneOut,
                    body.Legal,
                    body.AllTime);
                var group = groups.GetGroup(id)!;
                audit.Record(
                    ActorOf(context),
                    "access.permission_group.add",
                    AuditCategories.Access,
                    "access_permission_group",
                    id,
                    $"code={group.Code} name={group.Name}");
                return Results.Ok(ToPermissionGroupBody(group));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/permission-groups/{id:long}", static (
            long id,
            AccessPermissionGroupRequest body,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (groups.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }

            try
            {
                groups.UpdateGroup(
                    id,
                    body.Code,
                    body.Name,
                    body.FloorGroupNo,
                    body.MultiDoorOneOut,
                    body.Legal,
                    body.AllTime);
                var group = groups.GetGroup(id)!;
                audit.Record(
                    ActorOf(context),
                    "access.permission_group.update",
                    AuditCategories.Access,
                    "access_permission_group",
                    id,
                    $"code={group.Code} name={group.Name}");
                return Results.Ok(ToPermissionGroupBody(group));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/permission-groups/{id:long}", static (
            long id,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var group = groups.GetGroup(id);
            if (group is null)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }

            groups.DeleteGroup(id);
            audit.Record(
                ActorOf(context),
                "access.permission_group.delete",
                AuditCategories.Access,
                "access_permission_group",
                id,
                $"code={group.Code}");
            return Results.NoContent();
        });

        api.MapGet("/access/permission-groups/{id:long}/members", static (
            long id,
            AccessPermissionGroupRepository groups) =>
        {
            if (groups.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }

            return Results.Ok(groups.ListMembers(id).Select(static m => new AccessPermissionGroupMemberBody(
                m.GroupId, m.CardNo, m.EmployeeNo, m.Name, m.Department, m.Password,
                m.UpdatedAtUtc is { } u ? SqliteStore.Iso(u) : null)).ToList());
        });

        api.MapPost("/access/permission-groups/{id:long}/members", static (
            long id,
            AccessPermissionGroupMemberRequest body,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                groups.UpsertMember(id, body.CardNo, body.EmployeeNo, body.Name, body.Department, body.Password);
                audit.Record(
                    ActorOf(context),
                    "access.permission_group.member",
                    AuditCategories.Access,
                    "access_permission_group",
                    id,
                    $"card={body.CardNo}");
                var member = groups.ListMembers(id).First(m => m.CardNo == (body.CardNo ?? string.Empty).Trim());
                return Results.Ok(new AccessPermissionGroupMemberBody(
                    member.GroupId, member.CardNo, member.EmployeeNo, member.Name, member.Department, member.Password,
                    member.UpdatedAtUtc is { } u ? SqliteStore.Iso(u) : null));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (InvalidOperationException)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }
        });

        api.MapDelete("/access/permission-groups/{id:long}/members/{cardNo}", static (
            long id,
            string cardNo,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (groups.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }

            var removed = groups.RemoveMember(id, cardNo);
            if (removed)
            {
                audit.Record(
                    ActorOf(context),
                    "access.permission_group.member_remove",
                    AuditCategories.Access,
                    "access_permission_group",
                    id,
                    $"card={cardNo}");
            }

            return Results.NoContent();
        });

        api.MapGet("/access/permission-groups/{id:long}/matrix", static (
            long id,
            AccessPermissionGroupRepository groups) =>
        {
            if (groups.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }

            return Results.Ok(groups.ListMatrix(id).Select(static c => new AccessPermissionGroupMatrixCellBody(
                c.GroupId, c.DoorNo, c.Slot, c.Enabled)).ToList());
        });

        api.MapPut("/access/permission-groups/{id:long}/matrix/{doorNo:int}/{slot:int}", static (
            long id,
            int doorNo,
            int slot,
            AccessPermissionGroupCellRequest body,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                groups.SetMatrixCell(id, doorNo, slot, body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "access.permission_group.matrix",
                    AuditCategories.Access,
                    "access_permission_group",
                    id,
                    $"door={doorNo} slot={slot} enabled={(body.Enabled ? 1 : 0)}");
                return Results.Ok(new AccessPermissionGroupMatrixCellBody(id, doorNo, slot, body.Enabled));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/permission-groups/{id:long}/upload", static (
            long id,
            AccessPermissionGroupRepository groups,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var group = groups.GetGroup(id);
            if (group is null)
            {
                return Results.NotFound(new { error = $"找不到權限群組 {id}。" });
            }

            audit.Record(
                ActorOf(context),
                "access.permission_group.upload",
                AuditCategories.Access,
                "access_permission_group",
                id,
                $"code={group.Code} members={group.MemberCount} matrix={group.MatrixCount}");
            return Results.Ok(new AccessPermissionGroupUploadBody(
                "pending-hardware",
                "個人門禁資料下發命令待實機封包確認，已記錄待下發。",
                group.Code));
        });

        // 記錄查詢（§330，門禁重設計）：今日／全部＋卡號／部門／人員／日期／控制器／門／放行／方向；
        // 舊 /access/inquiry 保留，本端點回傳含 openStatus 的列供新版記錄查詢頁使用。
        api.MapGet("/access/records/query", static (
            string? scope,
            string? card,
            long? departmentId,
            string? employee,
            string? empId,
            DateTime? from,
            DateTime? to,
            long? deviceId,
            long? doorId,
            bool? granted,
            string? direction,
            int? limit,
            AccessEventInquiryRepository inquiry) =>
        {
            var normalizedScope = string.Equals(scope, "all", StringComparison.OrdinalIgnoreCase) ? "all" : "today";
            var requestedLimit = limit ?? AccessEventInquiryRepository.DefaultLimit;
            if (requestedLimit < 1 || requestedLimit > AccessEventInquiryRepository.MaxLimit)
            {
                return Results.BadRequest(new
                {
                    error = $"limit 必須在 1–{AccessEventInquiryRepository.MaxLimit} 之間。",
                });
            }

            DateTime? fromUtc = from;
            DateTime? toUtc = to;
            if (normalizedScope == "today" && fromUtc is null && toUtc is null)
            {
                var start = DateTime.Today.ToUniversalTime();
                fromUtc = start;
                toUtc = start.AddDays(1);
            }

            try
            {
                var result = inquiry.Search(new AccessInquiryQuery(
                    departmentId,
                    employee,
                    empId,
                    card,
                    fromUtc,
                    toUtc,
                    deviceId,
                    doorId,
                    granted,
                    direction,
                    requestedLimit));
                return Results.Ok(new AccessRecordQueryBody(
                    normalizedScope,
                    result.Limit,
                    result.Truncated,
                    result.Rows.Select(static r => new AccessRecordRowBody(
                        r.EventId,
                        SqliteStore.Iso(r.OccurredAtUtc),
                        r.CardNo,
                        r.Direction,
                        r.Granted,
                        r.Reason,
                        r.DoorId,
                        r.DoorName,
                        r.DeviceId,
                        r.DeviceName,
                        r.EmpId,
                        r.EmployeeName,
                        r.DepartmentName,
                        r.Granted ? "open" : "denied")).ToList()));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // 異常刷卡偵測（§277，唯讀）：連續被拒、短時間多門、深夜刷卡、樓層權限不足；可輸出 CSV。
        api.MapGet("/access/anomalies", static (
            int? days,
            int? utcOffsetMinutes,
            AccessAnomalyRepository anomalies) =>
        {
            var requestedDays = days ?? 7;
            if (!AccessAnomalyRules.IsValidDays(requestedDays))
            {
                return Results.BadRequest(new { error = $"days 必須在 {AccessAnomalyRules.MinDays}–{AccessAnomalyRules.MaxDays} 之間。" });
            }

            if (utcOffsetMinutes is int offset && !AccessAnomalyRules.IsValidUtcOffset(offset))
            {
                return Results.BadRequest(new
                {
                    error = $"utcOffsetMinutes 必須在 {AccessAnomalyRules.MinUtcOffsetMinutes}–{AccessAnomalyRules.MaxUtcOffsetMinutes} 之間。",
                });
            }

            var report = anomalies.Query(
                new AccessAnomalyOptions(Days: requestedDays),
                TimeSpan.FromMinutes(utcOffsetMinutes ?? 0));
            return Results.Ok(ToAnomalyReportBody(report));
        });

        api.MapGet("/access/anomalies/csv", static async (
            HttpContext context,
            int? days,
            int? utcOffsetMinutes,
            AccessAnomalyRepository anomalies) =>
        {
            var requestedDays = days ?? 7;
            if (!AccessAnomalyRules.IsValidDays(requestedDays))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = $"days 必須在 {AccessAnomalyRules.MinDays}–{AccessAnomalyRules.MaxDays} 之間。" });
                return;
            }

            if (utcOffsetMinutes is int offset && !AccessAnomalyRules.IsValidUtcOffset(offset))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = $"utcOffsetMinutes 必須在 {AccessAnomalyRules.MinUtcOffsetMinutes}–{AccessAnomalyRules.MaxUtcOffsetMinutes} 之間。",
                });
                return;
            }

            var report = anomalies.Query(
                new AccessAnomalyOptions(Days: requestedDays),
                TimeSpan.FromMinutes(utcOffsetMinutes ?? 0));
            context.Response.ContentType = "text/csv; charset=utf-8";
            context.Response.Headers.ContentDisposition = $"attachment; filename=access-anomalies-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
            await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
            await context.Response.WriteAsync(AccessAnomalyCsv.Render(report.Findings));
        });

        // 異常偵測排程（§278）：狀態、設定、立即執行。
        api.MapGet("/access/anomalies/schedule", static (SettingsRepository settings) =>
            Results.Ok(AnomalyScheduleStatusOf(settings)));

        api.MapPut("/access/anomalies/schedule", static (AccessAnomalyScheduleRequest body, SettingsRepository settings) =>
        {
            if (body.IntervalHours is int hours && !AccessAnomalySchedulePolicy.IsValidIntervalHours(hours))
            {
                return Results.BadRequest(new
                {
                    error = $"異常偵測間隔須為 {AccessAnomalySchedulePolicy.MinIntervalHours}..{AccessAnomalySchedulePolicy.MaxIntervalHours} 小時",
                });
            }

            if (body.Days is int days && !AccessAnomalySchedulePolicy.IsValidDays(days))
            {
                return Results.BadRequest(new
                {
                    error = $"掃描天數須為 {AccessAnomalyRules.MinDays}..{AccessAnomalyRules.MaxDays}",
                });
            }

            if (body.NotifyThreshold is int threshold && !AccessAnomalySchedulePolicy.IsValidNotifyThreshold(threshold))
            {
                return Results.BadRequest(new
                {
                    error = $"通知門檻須為 {AccessAnomalySchedulePolicy.MinNotifyThreshold}..{AccessAnomalySchedulePolicy.MaxNotifyThreshold}",
                });
            }

            if (body.IntervalHours is int interval)
            {
                settings.Set(AccessAnomalySchedulePolicy.IntervalHoursSettingKey, interval.ToString());
            }

            if (body.Days is int scanDays)
            {
                settings.Set(AccessAnomalySchedulePolicy.DaysSettingKey, scanDays.ToString());
            }

            if (body.NotifyThreshold is int notifyThreshold)
            {
                settings.Set(AccessAnomalySchedulePolicy.NotifyThresholdSettingKey, notifyThreshold.ToString());
            }

            if (body.Enabled is bool enabled)
            {
                settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, enabled ? "1" : "0");
            }

            return Results.Ok(AnomalyScheduleStatusOf(settings));
        });

        api.MapPost("/access/anomalies/schedule/run", static (SqliteStore store) =>
        {
            using var monitor = new HeliVMS.Alarms.AccessAnomalyMonitor(store);
            var result = monitor.RunNow();
            return Results.Ok(new AccessAnomalyScheduleRunBody(
                result.Ran,
                result.Findings,
                result.NotifiedKinds,
                result.LastRunUtc is { } last ? SqliteStore.Iso(last) : null));
        });

        // 門禁設定整組匯出／匯入（§267）：JSON 備份（版本、白名單資料表／欄位、列數上限、乾跑）。
        api.MapGet("/access/config-backup", static (HttpContext context, AccessConfigBackupRepository backup) =>
        {
            context.Response.Headers.ContentDisposition = $"attachment; filename=access-config-backup-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json";
            return Results.Text(backup.Export(), "application/json; charset=utf-8");
        });

        api.MapPost("/access/config-backup/import", static (
            AccessConfigBackupImportRequest body,
            AccessConfigBackupRepository backup,
            SqliteStore store,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (!AccessConfigImportModes.TryParse(body.Mode, out var mode))
            {
                return Results.BadRequest(new { error = "mode 必須是 overwrite、skip 或 addonly。" });
            }

            var snapshots = new AccessConfigSnapshotStore(SnapshotDirOf(store));
            string? snapshotName = null;
            if (!body.DryRun)
            {
                snapshotName = snapshots.Save(backup.Export());
            }

            var report = backup.Import(body.Json, body.DryRun, mode);
            audit.Record(
                ActorOf(context),
                "access.config.import",
                AuditCategories.Access,
                "access_config",
                null,
                $"dryRun={report.DryRun} mode={report.Mode} version={report.Version} total={report.TotalRows} imported={report.ImportedRows} skipped={report.SkippedRows} snapshot={snapshotName ?? "-"} errors={report.Errors.Count}");
            var response = ToBackupImportBody(report, snapshotName);
            return report.Ok ? Results.Ok(response) : Results.BadRequest(response);
        });

        // 匯入前的自動快照（§268）：列出與回滾（回滾前也會先快照目前設定）；§273 加列數、用量與單份刪除。
        api.MapGet("/access/config-backup/snapshots", static (SqliteStore store) =>
            Results.Ok(new AccessConfigSnapshotStore(SnapshotDirOf(store)).ListDetailed()
                .Select(static s => new AccessConfigSnapshotBody(s.Name, SqliteStore.Iso(s.CreatedAtUtc), s.SizeBytes, s.RowCount))
                .ToList()));

        api.MapGet("/access/config-backup/snapshots/usage", static (SqliteStore store) =>
        {
            var snapshots = new AccessConfigSnapshotStore(SnapshotDirOf(store)).List();
            var total = snapshots.Sum(static s => s.SizeBytes);
            return Results.Ok(new AccessConfigSnapshotUsageBody(
                snapshots.Count,
                total,
                AccessConfigSnapshotStore.MaxTotalBytes,
                total > AccessConfigSnapshotStore.MaxTotalBytes));
        });

        // 刪除單份快照（§273）：DELETE 屬寫入，RBAC 閘門只放行 admin（viewer 工作階段回 403）。
        api.MapDelete("/access/config-backup/snapshots/{name}", static (
            string name,
            SqliteStore store,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var snapshots = new AccessConfigSnapshotStore(SnapshotDirOf(store));
            var existing = snapshots.List().FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));
            if (existing is null)
            {
                return Results.NotFound(new { error = $"找不到快照：{name}" });
            }

            if (!snapshots.Delete(existing.Name))
            {
                return Results.BadRequest(new { error = $"無法刪除快照：{existing.Name}" });
            }

            audit.Record(
                ActorOf(context),
                "access.config.snapshot_delete",
                AuditCategories.Access,
                "access_config",
                null,
                $"snapshot={existing.Name};size={existing.SizeBytes}");
            return Results.Ok(new { deleted = existing.Name });
        });

        api.MapPost("/access/config-backup/rollback", static (
            AccessConfigRollbackRequest body,
            AccessConfigBackupRepository backup,
            SqliteStore store,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var snapshots = new AccessConfigSnapshotStore(SnapshotDirOf(store));
            var name = string.IsNullOrWhiteSpace(body.Name) ? snapshots.Latest() : body.Name!.Trim();
            if (name is null)
            {
                return Results.NotFound(new { error = "目前沒有任何快照可回滾。" });
            }

            var json = snapshots.Read(name);
            if (json is null)
            {
                return Results.NotFound(new { error = "找不到指定的快照。" });
            }

            var beforeRollback = snapshots.Save(backup.Export());
            var report = backup.Import(json, dryRun: false, AccessConfigImportMode.Overwrite);
            audit.Record(
                ActorOf(context),
                "access.config.rollback",
                AuditCategories.Access,
                "access_config",
                null,
                $"snapshot={name} preSnapshot={beforeRollback} total={report.TotalRows} imported={report.ImportedRows} errors={report.Errors.Count}");
            var response = ToBackupImportBody(report, name);
            return report.Ok ? Results.Ok(response) : Results.BadRequest(response);
        });

        // 自動備份排程（§269）：狀態、設定、立即執行。
        api.MapGet("/access/config-backup/auto", static (SqliteStore store, SettingsRepository settings) =>
            Results.Ok(AutoBackupStatusOf(store, settings)));

        api.MapPut("/access/config-backup/auto", static (
            AccessConfigAutoBackupRequest body,
            SqliteStore store,
            SettingsRepository settings) =>
        {
            if (body.IntervalHours is int hours && !AccessConfigAutoBackupPolicy.IsValidIntervalHours(hours))
            {
                return Results.BadRequest(new
                {
                    error = $"自動備份間隔須為 {AccessConfigAutoBackupPolicy.MinIntervalHours}..{AccessConfigAutoBackupPolicy.MaxIntervalHours} 小時",
                });
            }

            if (body.DailyTime is not null && !AccessConfigAutoBackupPolicy.IsValidDailyTime(body.DailyTime))
            {
                return Results.BadRequest(new { error = "每日時間須為 HH:mm（UTC，24 小時制）或留空。" });
            }

            if (body.KeepCount is int keep && !AccessConfigAutoBackupPolicy.IsValidKeepCount(keep))
            {
                return Results.BadRequest(new
                {
                    error = $"保留份數須為 {AccessConfigAutoBackupPolicy.MinKeepCount}..{AccessConfigAutoBackupPolicy.MaxKeepCount}",
                });
            }

            if (body.NotifyAfterFailures is int notifyAfter
                && !AccessConfigAutoBackupPolicy.IsValidFailNotifyThreshold(notifyAfter))
            {
                return Results.BadRequest(new
                {
                    error = $"失敗通知門檻須為 {AccessConfigAutoBackupPolicy.MinFailNotifyThreshold}..{AccessConfigAutoBackupPolicy.MaxFailNotifyThreshold}",
                });
            }

            if (body.KeepDays is int keepDays && !AccessConfigAutoBackupPolicy.IsValidKeepDays(keepDays))
            {
                return Results.BadRequest(new
                {
                    error = $"保留天數須為 {AccessConfigAutoBackupPolicy.MinKeepDays}..{AccessConfigAutoBackupPolicy.MaxKeepDays}（0＝不依天數清除）",
                });
            }

            if (body.IntervalHours is int interval)
            {
                settings.Set(AccessConfigAutoBackupPolicy.IntervalHoursSettingKey, interval.ToString());
            }

            if (body.DailyTime is not null)
            {
                settings.Set(
                    AccessConfigAutoBackupPolicy.DailyTimeSettingKey,
                    AccessConfigAutoBackupPolicy.NormalizeDailyTime(body.DailyTime));
            }

            if (body.KeepCount is int keepCount)
            {
                settings.Set(AccessConfigAutoBackupPolicy.KeepCountSettingKey, keepCount.ToString());
            }

            if (body.NotifyAfterFailures is int notifyThreshold)
            {
                settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, notifyThreshold.ToString());
            }

            if (body.KeepDays is int keepDaysValue)
            {
                settings.Set(AccessConfigAutoBackupPolicy.KeepDaysSettingKey, keepDaysValue.ToString());
            }

            if (body.Enabled is bool enabled)
            {
                settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, enabled ? "1" : "0");
            }

            return Results.Ok(AutoBackupStatusOf(store, settings));
        });

        api.MapPost("/access/config-backup/auto/run", static (SqliteStore store) =>
        {
            using var monitor = new HeliVMS.Alarms.AccessConfigAutoBackupMonitor(store, SnapshotDirOf(store));
            var result = monitor.RunNow();
            var body = new AccessConfigAutoBackupRunBody(
                result.Ran,
                result.FileName,
                result.SnapshotCount,
                result.LastRunUtc is { } last ? SqliteStore.Iso(last) : null,
                result.Error);
            return result.Ran ? Results.Ok(body) : Results.BadRequest(body);
        });

        // 快照差異瀏覽（§270）：from 省略＝目前設定，to 省略＝最新快照；只列出有差異的表／列。
        api.MapGet("/access/config-backup/diff", static (
            string? from,
            string? to,
            SqliteStore store,
            AccessConfigBackupRepository backup) =>
        {
            var snapshots = new AccessConfigSnapshotStore(SnapshotDirOf(store));
            var fromName = string.IsNullOrWhiteSpace(from) ? "current" : from!.Trim();
            var toName = string.IsNullOrWhiteSpace(to) ? snapshots.Latest() ?? "current" : to!.Trim();

            string fromJson;
            if (string.Equals(fromName, "current", StringComparison.OrdinalIgnoreCase))
            {
                fromJson = backup.Export();
            }
            else
            {
                var content = snapshots.Read(fromName);
                if (content is null)
                {
                    return Results.NotFound(new { error = $"找不到來源快照：{fromName}" });
                }

                fromJson = content;
            }

            string toJson;
            if (string.Equals(toName, "current", StringComparison.OrdinalIgnoreCase))
            {
                toJson = backup.Export();
            }
            else
            {
                var content = snapshots.Read(toName);
                if (content is null)
                {
                    return Results.NotFound(new { error = $"找不到目標快照：{toName}" });
                }

                toJson = content;
            }

            try
            {
                var report = new AccessConfigBackupDiff(store).Compare(fromJson, toJson, fromName, toName);
                return Results.Ok(new AccessConfigDiffBody(
                    report.From,
                    report.To,
                    report.TotalAdded,
                    report.TotalModified,
                    report.TotalRemoved,
                    report.HasChanges,
                    report.Tables.Select(static t => new AccessConfigDiffTableBody(
                        t.Table,
                        t.Added.ToList(),
                        t.Modified.Select(static m => new AccessConfigDiffRowBody(m.Key, m.ChangedColumns.ToList())).ToList(),
                        t.Removed.ToList())).ToList()));
            }
            catch (FormatException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // 自訂報表（§267，對應 frmSetReport／frmSaveAs）：欄位勾選＋每日日期檔；唯讀。
        api.MapGet("/access/report/csv", HandleAccessReportCsv);

        api.MapGet("/access/report/daily", static (
            DateTime? from,
            DateTime? to,
            string? cols,
            int? utcOffsetMinutes,
            AccessEventInquiryRepository inquiry) =>
        {
            if (!AccessReportColumns.TryParse(cols, out var columns))
            {
                return Results.BadRequest(new { error = "cols 含有不認識的欄位（合法：time,cardNo,result,reason,door,device,empId,employee,department）。" });
            }

            var offsetMinutes = utcOffsetMinutes ?? 0;
            if (offsetMinutes is < -720 or > 840)
            {
                return Results.BadRequest(new { error = "utcOffsetMinutes 必須在 -720–840 之間。" });
            }

            var result = inquiry.SearchReport(new AccessInquiryQuery(
                FromUtc: from ?? DateTime.UtcNow.AddDays(-7),
                ToUtc: to,
                Limit: AccessEventInquiryRepository.ReportMaxLimit));
            var files = AccessDailyReport.Build(result.Rows, columns, TimeSpan.FromMinutes(offsetMinutes));
            return Results.Ok(new AccessDailyReportBody(files
                .Select(static f => new AccessDailyFileBody(f.Date, f.FileName, f.Content))
                .ToList()));
        });

        // 區段卡號（§245）：只存與顯示，不下發。BlockID／SetBlockCardNo 的資料層 CRUD。
        api.MapGet("/access/block-cards", static (AccessBlockCardRepository blocks) =>
            Results.Ok(blocks.List().Select(ToBlockCardBody)));

        api.MapPost("/access/block-cards", static (AccessBlockCardRequest body, AccessBlockCardRepository blocks, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = blocks.Add(body.StartCard, body.EndCard, body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "access.block_card.create",
                    AuditCategories.Access,
                    "access_block_card",
                    id,
                    $"{body.StartCard}-{body.EndCard} enabled={body.Enabled}");
                return Results.Created($"/api/access/block-cards/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/block-cards/{id:long}", static (long id, AccessBlockCardUpdateRequest body, AccessBlockCardRepository blocks, AuditLogRepository audit, HttpContext context) =>
        {
            var current = blocks.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到區段卡號" });
            }

            var start = body.StartCard ?? current.StartCard;
            var end = body.EndCard ?? current.EndCard;
            var enabled = body.Enabled ?? current.Enabled;
            try
            {
                blocks.Update(id, start, end, enabled);
                audit.Record(
                    ActorOf(context),
                    "access.block_card.update",
                    AuditCategories.Access,
                    "access_block_card",
                    id,
                    $"{start}-{end} enabled={enabled}");
                return Results.Ok(ToBlockCardBody(blocks.Get(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/block-cards/{id:long}", static (long id, AccessBlockCardRepository blocks, AuditLogRepository audit, HttpContext context) =>
        {
            if (!blocks.Delete(id))
            {
                return Results.NotFound(new { error = "找不到區段卡號" });
            }

            audit.Record(ActorOf(context), "access.block_card.delete", AuditCategories.Access, "access_block_card", id);
            return Results.Ok();
        });

        // 個人門禁對應（§244）：只存與顯示，不下發。Person 的 CRUD＋全部清除（DelPAM 的資料層動作）。
        api.MapGet("/access/person-doors", static (AccessPersonDoorRepository links) =>
            Results.Ok(links.List().Select(ToPersonDoorBody)));

        api.MapPost("/access/person-doors", static (AccessPersonDoorRequest body, AccessPersonDoorRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = links.Add(body.CardNo, body.DoorNo, body.Mode);
                audit.Record(
                    ActorOf(context),
                    "access.person_door.create",
                    AuditCategories.Access,
                    "access_person_door",
                    id,
                    $"{body.CardNo} door={body.DoorNo} mode={body.Mode}");
                return Results.Created($"/api/access/person-doors/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/person-doors/{id:long}", static (long id, AccessPersonDoorUpdateRequest body, AccessPersonDoorRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            var current = links.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到個人門禁對應" });
            }

            var cardNo = body.CardNo ?? current.CardNo;
            var doorNo = body.DoorNo ?? current.DoorNo;
            var mode = body.Mode ?? current.Mode;
            try
            {
                links.Update(id, cardNo, doorNo, mode);
                audit.Record(
                    ActorOf(context),
                    "access.person_door.update",
                    AuditCategories.Access,
                    "access_person_door",
                    id,
                    $"{cardNo} door={doorNo} mode={mode}");
                return Results.Ok(ToPersonDoorBody(links.Get(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/person-doors/{id:long}", static (long id, AccessPersonDoorRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            if (!links.Delete(id))
            {
                return Results.NotFound(new { error = "找不到個人門禁對應" });
            }

            audit.Record(ActorOf(context), "access.person_door.delete", AuditCategories.Access, "access_person_door", id);
            return Results.Ok();
        });

        // 全部清除＝DelPAM 的資料層動作（只清本機 DB，不送卡機命令）；回傳刪掉幾筆。
        api.MapDelete("/access/person-doors", static (AccessPersonDoorRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            var deleted = links.ClearAll();
            audit.Record(
                ActorOf(context),
                "access.person_door.clear_all",
                AuditCategories.Access,
                "access_person_door",
                0,
                $"deleted={deleted}");
            return Results.Ok(new { deleted });
        });

        // 訪客／臨時卡（§281）：簽發（可一鍵建臨時卡）、簽到／簽離／撤銷、到期自動失效與 CSV 匯出。
        api.MapGet("/access/visitors", static (string? status, AccessVisitorCardRepository visitors) =>
        {
            var rows = visitors.List();
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalized = AccessVisitorCardRules.TryNormalizeStatus(status);
                if (normalized is null)
                {
                    return Results.BadRequest(new
                    {
                        error = $"status 必須是 {string.Join("、", AccessVisitorCardRules.Statuses)} 之一。",
                    });
                }

                var now = DateTime.UtcNow;
                rows = rows.Where(v => AccessVisitorCardRules.EffectiveStatus(v, now) == normalized).ToList();
            }

            return Results.Ok(rows);
        });

        api.MapGet("/access/visitors/csv", static async (HttpContext context, string? status, AccessVisitorCardRepository visitors) =>
        {
            var rows = visitors.List();
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalized = AccessVisitorCardRules.TryNormalizeStatus(status);
                if (normalized is null)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        error = $"status 必須是 {string.Join("、", AccessVisitorCardRules.Statuses)} 之一。",
                    });
                    return;
                }

                var now = DateTime.UtcNow;
                rows = rows.Where(v => AccessVisitorCardRules.EffectiveStatus(v, now) == normalized).ToList();
            }

            context.Response.ContentType = "text/csv; charset=utf-8";
            context.Response.Headers.ContentDisposition = $"attachment; filename=access-visitors-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
            await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
            await context.Response.WriteAsync(AccessVisitorCardCsv.Render(rows));
        });

        // 訪客到期巡檢排程（§282）：狀態、設定、立即執行。
        api.MapGet("/access/visitors/schedule", static (SettingsRepository settings) =>
        {
            var schedule = AccessVisitorSchedulePolicy.ReadSettings(settings);
            return Results.Ok(new AccessVisitorScheduleStatusBody(schedule.Enabled, schedule.WarnHours, schedule.RetainDays));
        });

        api.MapPut("/access/visitors/schedule", static (AccessVisitorScheduleRequest body, SettingsRepository settings) =>
        {
            if (body.WarnHours is int hours && !AccessVisitorSchedulePolicy.IsValidWarnHours(hours))
            {
                return Results.BadRequest(new
                {
                    error = $"到期前提醒小時須為 {AccessVisitorSchedulePolicy.MinWarnHours}..{AccessVisitorSchedulePolicy.MaxWarnHours}",
                });
            }

            if (body.RetainDays is int retain && !AccessVisitorSchedulePolicy.IsValidRetainDays(retain))
            {
                return Results.BadRequest(new
                {
                    error = $"過期記錄保留天數須為 {AccessVisitorSchedulePolicy.MinRetainDays}..{AccessVisitorSchedulePolicy.MaxRetainDays}",
                });
            }

            if (body.WarnHours is int warnHours)
            {
                settings.Set(AccessVisitorSchedulePolicy.WarnHoursSettingKey, warnHours.ToString());
            }

            if (body.RetainDays is int retainDays)
            {
                settings.Set(AccessVisitorSchedulePolicy.RetainDaysSettingKey, retainDays.ToString());
            }

            if (body.Enabled is bool enabled)
            {
                settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, enabled ? "1" : "0");
            }

            var schedule = AccessVisitorSchedulePolicy.ReadSettings(settings);
            return Results.Ok(new AccessVisitorScheduleStatusBody(schedule.Enabled, schedule.WarnHours, schedule.RetainDays));
        });

        api.MapPost("/access/visitors/schedule/run", static (SqliteStore store) =>
        {
            using var monitor = new HeliVMS.Alarms.AccessVisitorMonitor(store);
            var result = monitor.RunNow();
            return Results.Ok(new AccessVisitorScheduleRunBody(
                result.Ran,
                result.Expiring,
                result.Expired,
                result.EventsWritten,
                result.Purged,
                result.OverdueReservationsCancelled));
        });

        api.MapPost("/access/visitors", static (AccessVisitorIssueRequest body, AccessVisitorCardRepository visitors, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var from = body.ValidFromUtc ?? DateTime.UtcNow;
                var to = body.ValidToUtc ?? from.AddHours(8);
                var (id, cardNo) = visitors.Issue(
                    body.VisitorName,
                    body.Company,
                    body.HostName,
                    body.IdNumber,
                    body.Escort,
                    body.Note,
                    body.CardNo,
                    from,
                    to,
                    body.CreateCard,
                    body.DoorIds);
                var doorCount = body.DoorIds is null ? 0 : body.DoorIds.Distinct().Count();
                audit.Record(
                    ActorOf(context),
                    "access.visitor.issue",
                    AuditCategories.Access,
                    "access_visitor_card",
                    id,
                    $"name={body.VisitorName?.Trim()};cardNo={cardNo};createCard={(body.CreateCard ? 1 : 0)};doors={doorCount}");
                return Results.Created($"/api/access/visitors/{id}", new { id, cardNo, doors = doorCount });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/visitors/{id:long}", static (long id, AccessVisitorIssueRequest body, AccessVisitorCardRepository visitors, AuditLogRepository audit, HttpContext context) =>
        {
            if (body.ValidFromUtc is not { } from || body.ValidToUtc is not { } to)
            {
                return Results.BadRequest(new { error = "更新訪客資料時必須提供 validFromUtc 與 validToUtc。" });
            }

            try
            {
                if (!visitors.Update(id, body.VisitorName, body.Company, body.HostName, body.IdNumber, body.Escort, body.Note, body.CardNo, from, to))
                {
                    return Results.NotFound(new { error = $"找不到訪客記錄 {id}。" });
                }

                var doorCount = 0;
                if (body.DoorIds is not null)
                {
                    doorCount = visitors.SetDoorPermissions(body.CardNo, body.DoorIds);
                }

                audit.Record(
                    ActorOf(context),
                    "access.visitor.update",
                    AuditCategories.Access,
                    "access_visitor_card",
                    id,
                    $"name={body.VisitorName?.Trim()};cardNo={body.CardNo?.Trim()};doors={doorCount}");
                return Results.Ok(visitors.Get(id));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/visitors/{id:long}/check-in", static (long id, AccessVisitorCardRepository visitors, AuditLogRepository audit, HttpContext context) =>
        {
            if (visitors.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到訪客記錄 {id}。" });
            }

            if (!visitors.CheckIn(id))
            {
                return Results.Conflict(new { error = "只有尚未簽到且在有效期內的訪客卡可以簽到。" });
            }

            audit.Record(ActorOf(context), "access.visitor.checkin", AuditCategories.Access, "access_visitor_card", id);
            return Results.Ok(visitors.Get(id));
        });

        api.MapPost("/access/visitors/{id:long}/check-out", static (long id, AccessVisitorCardRepository visitors, AuditLogRepository audit, HttpContext context) =>
        {
            if (visitors.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到訪客記錄 {id}。" });
            }

            if (!visitors.CheckOut(id))
            {
                return Results.Conflict(new { error = "只有已簽到的訪客可以簽離。" });
            }

            audit.Record(ActorOf(context), "access.visitor.checkout", AuditCategories.Access, "access_visitor_card", id);
            return Results.Ok(visitors.Get(id));
        });

        api.MapPost("/access/visitors/{id:long}/revoke", static (long id, AccessVisitorCardRepository visitors, AuditLogRepository audit, HttpContext context) =>
        {
            if (visitors.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到訪客記錄 {id}。" });
            }

            if (!visitors.Revoke(id))
            {
                return Results.Conflict(new { error = "這張訪客卡已經撤銷。" });
            }

            audit.Record(ActorOf(context), "access.visitor.revoke", AuditCategories.Access, "access_visitor_card", id);
            return Results.Ok(visitors.Get(id));
        });

        api.MapDelete("/access/visitors/{id:long}", static (long id, AccessVisitorCardRepository visitors, AuditLogRepository audit, HttpContext context) =>
        {
            if (!visitors.Delete(id))
            {
                return Results.NotFound(new { error = $"找不到訪客記錄 {id}。" });
            }

            audit.Record(ActorOf(context), "access.visitor.delete", AuditCategories.Access, "access_visitor_card", id);
            return Results.Ok();
        });

        // 訪客預約（§286）：事前登記，到場一鍵轉簽發（建臨時卡＋訪客記錄，可帶可通行門）。
        api.MapGet("/access/visitor-reservations", static (string? status, AccessVisitorReservationRepository reservations) =>
        {
            var rows = reservations.List();
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalized = AccessVisitorReservationRules.TryNormalizeStatus(status);
                if (normalized is null)
                {
                    return Results.BadRequest(new
                    {
                        error = $"status 必須是 {string.Join("、", AccessVisitorReservationRules.Statuses)} 之一。",
                    });
                }

                rows = rows.Where(v => v.Status == normalized).ToList();
            }

            return Results.Ok(rows);
        });

        api.MapPost("/access/visitor-reservations", static (AccessVisitorReservationRequest body, AccessVisitorReservationRepository reservations, AuditLogRepository audit, HttpContext context) =>
        {
            if (body.ScheduledFromUtc is not { } from || body.ScheduledToUtc is not { } to)
            {
                return Results.BadRequest(new { error = "必須提供 scheduledFromUtc 與 scheduledToUtc。" });
            }

            try
            {
                var id = reservations.Add(body.VisitorName, body.Company, body.HostName, body.IdNumber, body.Note, from, to);
                audit.Record(
                    ActorOf(context),
                    "access.visitor_reservation.create",
                    AuditCategories.Access,
                    "access_visitor_reservation",
                    id,
                    $"name={body.VisitorName?.Trim()};from={SqliteStore.Iso(from)};to={SqliteStore.Iso(to)}");
                return Results.Created($"/api/access/visitor-reservations/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/visitor-reservations/{id:long}/convert", static (long id, AccessVisitorReservationConvertRequest body, AccessVisitorReservationRepository reservations, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var result = reservations.Convert(id, body.CardNo, body.CreateCard, body.DoorIds);
                if (result is not { } converted)
                {
                    return Results.NotFound(new { error = $"找不到訪客預約 {id}。" });
                }

                audit.Record(
                    ActorOf(context),
                    "access.visitor_reservation.convert",
                    AuditCategories.Access,
                    "access_visitor_reservation",
                    id,
                    $"reservation={id};visitorId={converted.VisitorId};cardNo={converted.CardNo};createCard={(body.CreateCard ? 1 : 0)};doors={(body.DoorIds is null ? 0 : body.DoorIds.Distinct().Count())}");
                return Results.Ok(new { visitorId = converted.VisitorId, cardNo = converted.CardNo });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/visitor-reservations/{id:long}/cancel", static (long id, AccessVisitorReservationRepository reservations, AuditLogRepository audit, HttpContext context) =>
        {
            if (reservations.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到訪客預約 {id}。" });
            }

            if (!reservations.Cancel(id))
            {
                return Results.Conflict(new { error = "只有尚未轉簽發的預約可以取消。" });
            }

            audit.Record(ActorOf(context), "access.visitor_reservation.cancel", AuditCategories.Access, "access_visitor_reservation", id);
            return Results.Ok(reservations.Get(id));
        });

        api.MapDelete("/access/visitor-reservations/{id:long}", static (long id, AccessVisitorReservationRepository reservations, AuditLogRepository audit, HttpContext context) =>
        {
            if (!reservations.Delete(id))
            {
                return Results.NotFound(new { error = $"找不到訪客預約 {id}。" });
            }

            audit.Record(ActorOf(context), "access.visitor_reservation.delete", AuditCategories.Access, "access_visitor_reservation", id);
            return Results.Ok();
        });

        // 反脅迫／脅迫碼（§280）：只存本機 DB、不下發；刷卡帶入脅迫碼時照常放行但靜默寫 access_coercion 事件。
        api.MapGet("/access/duress-codes", static (AccessDuressCodeRepository codes) => Results.Ok(codes.List()));

        api.MapPut("/access/duress-codes/{cardNo}", static (string cardNo, AccessDuressCodeRequest body, AccessDuressCodeRepository codes, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = codes.Set(cardNo, body.Code, body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "access.duress_code.set",
                    AuditCategories.Access,
                    "access_duress_code",
                    id,
                    $"cardNo={cardNo.Trim()};enabled={(body.Enabled ? 1 : 0)};code=****");
                return Results.Ok(new { id, cardNo = cardNo.Trim(), enabled = body.Enabled });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/duress-codes/{cardNo}", static (string cardNo, AccessDuressCodeRepository codes, AuditLogRepository audit, HttpContext context) =>
        {
            if (!codes.Delete(cardNo))
            {
                return Results.NotFound(new { error = $"找不到脅迫碼：{cardNo}" });
            }

            audit.Record(
                ActorOf(context),
                "access.duress_code.delete",
                AuditCategories.Access,
                "access_duress_code",
                null,
                $"cardNo={cardNo.Trim()}");
            return Results.Ok();
        });

        // 電梯樓層群組 ↔ 繼電器樓層對應（§276）：只存與顯示、不下發；樓層權限矩陣可按群組篩選。
        api.MapGet("/access/elevator-relays", static (string? elevator, AccessElevatorRelayRepository links) =>
            Results.Ok(string.IsNullOrWhiteSpace(elevator) ? links.List() : links.ListByElevator(elevator)));

        api.MapPut("/access/elevator-relays/{elevatorNo}", static (string elevatorNo, AccessElevatorRelayReplaceRequest body, AccessElevatorRelayRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var count = links.ReplaceForElevator(elevatorNo, body.RelayIds);
                var relays = links.RelayIdsForElevator(elevatorNo);
                audit.Record(
                    ActorOf(context),
                    "access.elevator_relay.replace",
                    AuditCategories.Access,
                    "access_elevator_relay",
                    null,
                    $"elevatorNo={elevatorNo.Trim()};count={count};relays={string.Join(",", relays)}");
                return Results.Ok(new { elevatorNo = elevatorNo.Trim(), count, relayIds = relays });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/elevator-relays/{elevatorNo}", static (string elevatorNo, AccessElevatorRelayRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            var deleted = links.ClearElevator(elevatorNo);
            if (deleted == 0)
            {
                return Results.NotFound(new { error = $"找不到樓層群組對應：{elevatorNo}" });
            }

            audit.Record(
                ActorOf(context),
                "access.elevator_relay.clear",
                AuditCategories.Access,
                "access_elevator_relay",
                null,
                $"elevatorNo={elevatorNo.Trim()};deleted={deleted}");
            return Results.Ok(new { deleted });
        });

        // 樓層權限矩陣（§274）：卡號 × 樓層繼電器（1–96），只存與顯示、不下發；權限判定用純函式。
        api.MapGet("/access/card-floors", static (string? card, AccessCardFloorRepository floors) =>
            Results.Ok(string.IsNullOrWhiteSpace(card) ? floors.List() : floors.ListByCard(card)));

        api.MapGet("/access/card-floors/allowed", static (string? card, int? relayId, AccessCardFloorRepository floors) =>
        {
            if (string.IsNullOrWhiteSpace(card))
            {
                return Results.BadRequest(new { error = "card 不能是空白。" });
            }

            var entries = floors.List();
            var allowedRelays = AccessCardFloorPolicy.AllowedRelays(entries, card);
            var allowed = relayId is int id && AccessCardFloorPolicy.IsAllowed(entries, card, id);
            return Results.Ok(new AccessCardFloorAllowedBody(card.Trim(), allowed, allowedRelays));
        });

        api.MapPost("/access/card-floors", static (AccessCardFloorRequest body, AccessCardFloorRepository floors, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = floors.Set(body.CardNo, body.RelayId, body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "access.card_floor.set",
                    AuditCategories.Access,
                    "access_card_floor",
                    id,
                    $"cardNo={body.CardNo?.Trim()};relay={body.RelayId};enabled={(body.Enabled ? 1 : 0)}");
                return Results.Created($"/api/access/card-floors/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/access/card-floors/{cardNo}", static (string cardNo, AccessCardFloorReplaceRequest body, AccessCardFloorRepository floors, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var count = floors.ReplaceForCard(cardNo, body.RelayIds);
                var relays = AccessCardFloorPolicy.AllowedRelays(floors.ListByCard(cardNo), cardNo);
                audit.Record(
                    ActorOf(context),
                    "access.card_floor.replace",
                    AuditCategories.Access,
                    "access_card_floor",
                    null,
                    $"cardNo={cardNo.Trim()};count={count};relays={string.Join(",", relays)}");
                return Results.Ok(new { cardNo = cardNo.Trim(), count, relayIds = relays });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/card-floors/{cardNo}/{relayId:int}", static (string cardNo, int relayId, AccessCardFloorRepository floors, AuditLogRepository audit, HttpContext context) =>
        {
            if (!floors.Delete(cardNo, relayId))
            {
                return Results.NotFound(new { error = $"找不到樓層權限：{cardNo} / {relayId}" });
            }

            audit.Record(
                ActorOf(context),
                "access.card_floor.delete",
                AuditCategories.Access,
                "access_card_floor",
                null,
                $"cardNo={cardNo.Trim()};relay={relayId}");
            return Results.Ok();
        });

        api.MapDelete("/access/card-floors/{cardNo}", static (string cardNo, AccessCardFloorRepository floors, AuditLogRepository audit, HttpContext context) =>
        {
            var deleted = floors.ClearCard(cardNo);
            if (deleted == 0)
            {
                return Results.NotFound(new { error = $"找不到樓層權限：{cardNo}" });
            }

            audit.Record(
                ActorOf(context),
                "access.card_floor.clear",
                AuditCategories.Access,
                "access_card_floor",
                null,
                $"cardNo={cardNo.Trim()};deleted={deleted}");
            return Results.Ok(new { deleted });
        });

        // 告警時區（§243）：只存與顯示，不下發。AlarmTZ／FrmAlarmTimer 的 CRUD。
        api.MapGet("/access/alarm-timezones", static (AccessAlarmTimezoneRepository zones) =>
            Results.Ok(zones.List().Select(ToAlarmTimezoneBody)));

        api.MapPost("/access/alarm-timezones", static (AccessAlarmTimezoneRequest body, AccessAlarmTimezoneRepository zones, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = zones.Add(body.TzNo, body.TzData1, body.TzData2, body.Duration);
                audit.Record(
                    ActorOf(context),
                    "access.alarm_timezone.create",
                    AuditCategories.Access,
                    "access_alarm_timezone",
                    id,
                    $"tz={body.TzNo:00} duration={body.Duration}");
                return Results.Created($"/api/access/alarm-timezones/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/alarm-timezones/{id:long}", static (long id, AccessAlarmTimezoneUpdateRequest body, AccessAlarmTimezoneRepository zones, AuditLogRepository audit, HttpContext context) =>
        {
            var current = zones.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到告警時區" });
            }

            var tzNo = body.TzNo ?? current.TzNo;
            var data1 = body.TzData1 ?? current.TzData1;
            var data2 = body.TzData2 ?? current.TzData2;
            var duration = body.Duration ?? current.Duration;
            try
            {
                zones.Update(id, tzNo, data1, data2, duration);
                audit.Record(
                    ActorOf(context),
                    "access.alarm_timezone.update",
                    AuditCategories.Access,
                    "access_alarm_timezone",
                    id,
                    $"tz={tzNo:00} duration={duration}");
                return Results.Ok(ToAlarmTimezoneBody(zones.Get(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/alarm-timezones/{id:long}", static (long id, AccessAlarmTimezoneRepository zones, AuditLogRepository audit, HttpContext context) =>
        {
            if (!zones.Delete(id))
            {
                return Results.NotFound(new { error = "找不到告警時區" });
            }

            audit.Record(ActorOf(context), "access.alarm_timezone.delete", AuditCategories.Access, "access_alarm_timezone", id);
            return Results.Ok();
        });

        // 人員基本資料與部門（§242）：只存與顯示，不下發。Department 的列表／新增／刪除＋Employee 的 CRUD。
        api.MapGet("/access/departments", static (AccessEmployeeRepository employees) =>
            Results.Ok(employees.ListDepartments().Select(static d => new AccessDepartmentBody(d.Id, d.Name))));

        api.MapPost("/access/departments", static (AccessDepartmentRequest body, AccessEmployeeRepository employees, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = employees.AddDepartment(body.Name);
                audit.Record(ActorOf(context), "access.department.create", AuditCategories.Access, "access_department", id, body.Name);
                return Results.Created($"/api/access/departments/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/departments/{id:long}", static (long id, AccessEmployeeRepository employees, AuditLogRepository audit, HttpContext context) =>
        {
            if (!employees.DeleteDepartment(id))
            {
                return Results.NotFound(new { error = "找不到部門" });
            }

            audit.Record(ActorOf(context), "access.department.delete", AuditCategories.Access, "access_department", id);
            return Results.Ok();
        });

        api.MapGet("/access/employees", static (AccessEmployeeRepository employees) =>
            Results.Ok(employees.List().Select(ToEmployeeBody)));

        api.MapPost("/access/employees", static (AccessEmployeeRequest body, AccessEmployeeRepository employees, AuditLogRepository audit, HttpContext context) =>
        {
            if (!TryParseDate(body.IssueDate, out var issueDate, out var issueError))
            {
                return Results.BadRequest(new { error = $"發卡日期{issueError}" });
            }

            if (!TryParseDate(body.EnableDate, out var enableDate, out var enableError))
            {
                return Results.BadRequest(new { error = $"啟用日期{enableError}" });
            }

            if (!TryParseDate(body.DisableDate, out var disableDate, out var disableError))
            {
                return Results.BadRequest(new { error = $"失效日期{disableError}" });
            }

            try
            {
                var id = employees.Add(
                    body.CardNo,
                    body.Name,
                    body.Password,
                    body.EmpId,
                    body.DepartmentId,
                    issueDate,
                    enableDate,
                    disableDate,
                    body.TimeGroupId,
                    body.PhotoPath,
                    body.EsdMode);
                audit.Record(
                    ActorOf(context),
                    "access.employee.create",
                    AuditCategories.Access,
                    "access_employee",
                    id,
                    $"{body.CardNo} {body.Name} dept={body.DepartmentId} group={body.TimeGroupId}");
                return Results.Created($"/api/access/employees/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/employees/{id:long}", static (long id, AccessEmployeeUpdateRequest body, AccessEmployeeRepository employees, AuditLogRepository audit, HttpContext context) =>
        {
            var current = employees.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到人員" });
            }

            if (!TryParseDatePatch(body.IssueDate, current.IssueDate, out var issueDate, out var issueError))
            {
                return Results.BadRequest(new { error = $"發卡日期{issueError}" });
            }

            if (!TryParseDatePatch(body.EnableDate, current.EnableDate, out var enableDate, out var enableError))
            {
                return Results.BadRequest(new { error = $"啟用日期{enableError}" });
            }

            if (!TryParseDatePatch(body.DisableDate, current.DisableDate, out var disableDate, out var disableError))
            {
                return Results.BadRequest(new { error = $"失效日期{disableError}" });
            }

            var cardNo = body.CardNo ?? current.CardNo;
            var name = body.Name ?? current.Name;
            var password = body.Password is null ? current.Password : NullIfBlank(body.Password);
            var empId = body.EmpId ?? current.EmpId;
            var departmentId = body.ClearDepartment ? null : body.DepartmentId ?? current.DepartmentId;
            var timeGroupId = body.ClearTimeGroup ? null : body.TimeGroupId ?? current.TimeGroupId;
            var photoPath = body.PhotoPath is null ? current.PhotoPath : NullIfBlank(body.PhotoPath);
            var esdMode = body.EsdMode is null ? current.EsdMode : NullIfBlank(body.EsdMode);
            try
            {
                employees.Update(
                    id,
                    cardNo,
                    name,
                    password,
                    empId,
                    departmentId,
                    issueDate,
                    enableDate,
                    disableDate,
                    timeGroupId,
                    photoPath,
                    esdMode);
                audit.Record(
                    ActorOf(context),
                    "access.employee.update",
                    AuditCategories.Access,
                    "access_employee",
                    id,
                    $"{cardNo} {name} dept={departmentId} group={timeGroupId}");
                return Results.Ok(ToEmployeeBody(employees.Get(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/employees/{id:long}", static (long id, AccessEmployeeRepository employees, AuditLogRepository audit, HttpContext context) =>
        {
            if (!employees.Delete(id))
            {
                return Results.NotFound(new { error = "找不到人員" });
            }

            audit.Record(ActorOf(context), "access.employee.delete", AuditCategories.Access, "access_employee", id);
            return Results.Ok();
        });

        // 定時切換讀卡模式（§241）：只存與顯示，不下發。SwitchCard 的 CRUD。
        api.MapGet("/access/switch-cards", static (AccessSwitchCardRepository cards) =>
            Results.Ok(cards.List().Select(ToSwitchCardBody)));

        api.MapPost("/access/switch-cards", static (AccessSwitchCardRequest body, AccessSwitchCardRepository cards, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = cards.Add(body.SwitchTime, body.CardMode, body.WeekdayMask, body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "access.switch_card.create",
                    AuditCategories.Access,
                    "access_switch_card",
                    id,
                    $"{body.SwitchTime} mode={body.CardMode} mask={body.WeekdayMask}");
                return Results.Created($"/api/access/switch-cards/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPatch("/access/switch-cards/{id:long}", static (long id, AccessSwitchCardUpdateRequest body, AccessSwitchCardRepository cards, AuditLogRepository audit, HttpContext context) =>
        {
            var current = cards.Get(id);
            if (current is null)
            {
                return Results.NotFound(new { error = "找不到排程" });
            }

            var time = body.SwitchTime ?? current.SwitchTime;
            var mode = body.CardMode ?? current.CardMode;
            var mask = body.WeekdayMask ?? current.WeekdayMask;
            var enabled = body.Enabled ?? current.Enabled;
            try
            {
                cards.Update(id, time, mode, mask, enabled);
                audit.Record(
                    ActorOf(context),
                    "access.switch_card.update",
                    AuditCategories.Access,
                    "access_switch_card",
                    id,
                    $"{time} mode={mode} mask={mask} enabled={enabled}");
                return Results.Ok(ToSwitchCardBody(cards.Get(id) ?? current));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/switch-cards/{id:long}", static (long id, AccessSwitchCardRepository cards, AuditLogRepository audit, HttpContext context) =>
        {
            if (!cards.Delete(id))
            {
                return Results.NotFound(new { error = "找不到排程" });
            }

            audit.Record(ActorOf(context), "access.switch_card.delete", AuditCategories.Access, "access_switch_card", id);
            return Results.Ok();
        });

        // 門禁管理 API（§99，A12）：卡號名冊／卡號↔門權限／時段群組／時區／假日／模擬判定。
        // 卡號清單（§165）：附到期狀態（none／expiring／expired）與剩餘天數，提醒天數讀設定鍵。
        api.MapGet("/access/cards", static (AccessCardRepository cards, SettingsRepository settings) =>
        {
            var now = DateTime.UtcNow;
            var warnDays = AccessCardExpiryPolicy.ReadWarnDays(settings);
            return Results.Ok(cards.List().Select(c =>
            {
                var state = AccessCardExpiryPolicy.Evaluate(c, now, warnDays);
                return new AccessCardBody(
                    c.Id,
                    c.CardNo,
                    c.Name,
                    c.ValidFromUtc is { } f ? SqliteStore.Iso(f) : null,
                    c.ValidToUtc is { } t ? SqliteStore.Iso(t) : null,
                    c.Enabled,
                    AccessCardExpiryPolicy.StateCode(state),
                    state == AccessCardExpiryState.None ? null : AccessCardExpiryPolicy.DaysLeft(c, now));
            }));
        });

        api.MapPost("/access/cards", static (AccessCardRequest body, AccessCardRepository cards, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = cards.Add(body.CardNo, body.Name ?? string.Empty, body.ValidFromUtc, body.ValidToUtc, body.Enabled);
                audit.Record(ActorOf(context), "access.card.create", AuditCategories.Access, "access_card", id, body.CardNo);
                return Results.Created($"/api/access/cards/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "卡號已存在" });
            }
        });

        // 卡號批次匯入（§171）：CSV 文字（卡號,姓名,有效起,有效迄,啟用；可含表頭／# 註解／空行），
        // 上限 1000 列／200,000 字元；逐列新增（重複卡號與欄位錯誤列進 errors，成功列照樣寫入），
        // 一律寫 access.card.import 稽核（imported／failed）。
        api.MapPost("/access/cards/import", static (AccessCardImportRequest body, AccessCardRepository cards, AuditLogRepository audit, HttpContext context) =>
        {
            var csv = body.Csv ?? string.Empty;
            if (csv.Length > AccessCardCsv.MaxChars)
            {
                return Results.BadRequest(new { error = $"CSV 內容超過上限（最多 {AccessCardCsv.MaxChars} 字元）" });
            }

            var parsed = AccessCardCsv.Parse(csv);
            if (parsed.TooManyRows)
            {
                return Results.BadRequest(new { error = $"CSV 列數超過上限（最多 {AccessCardCsv.MaxRows} 列）" });
            }

            var errors = parsed.Errors
                .Select(static e => new AccessCardImportErrorBody(e.Line, e.CardNo, e.Error))
                .ToList();
            var imported = 0;
            foreach (var row in parsed.Rows)
            {
                try
                {
                    cards.Add(row.CardNo, row.Name, row.ValidFromUtc, row.ValidToUtc, row.Enabled);
                    imported++;
                }
                catch (ArgumentException ex)
                {
                    errors.Add(new AccessCardImportErrorBody(row.Line, row.CardNo, ex.Message));
                }
                catch (SqliteException)
                {
                    errors.Add(new AccessCardImportErrorBody(row.Line, row.CardNo, "卡號已存在"));
                }
            }

            errors.Sort(static (a, b) => a.Line.CompareTo(b.Line));
            audit.Record(
                ActorOf(context),
                "access.card.import",
                AuditCategories.Access,
                "access_card",
                null,
                $"imported={imported} failed={errors.Count}");
            return Results.Ok(new AccessCardImportResponse(imported, errors.Count, errors));
        });

        // 卡片批次動作（§183）：enable／disable／delete／extend（延長到期日）。
        // 逐筆處理、逐筆回報成功或失敗（單張失敗不影響其他張）；成功者各寫一筆 access.card.batch 稽核，
        // 另寫一筆彙總（succeeded／failed）。extend 以 max(now, 原到期日) + days 為新到期日；
        // 沒設到期日的卡不能延長（回該筆失敗，不偷偷加上限）。
        api.MapPost("/access/cards/batch", static (
            AccessCardBatchRequest body,
            AccessCardRepository cards,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var action = (body.Action ?? string.Empty).Trim().ToLowerInvariant();
            if (action is not ("enable" or "disable" or "delete" or "extend"))
            {
                return Results.BadRequest(new { error = "action 必須是 enable、disable、delete 或 extend" });
            }

            if (body.CardIds is not { Count: > 0 } rawIds)
            {
                return Results.BadRequest(new { error = "cardIds 不可為空" });
            }

            if (rawIds.Count > AccessCardBatchRequest.MaxCards)
            {
                return Results.BadRequest(new { error = $"一次最多 {AccessCardBatchRequest.MaxCards} 張卡" });
            }

            int? days = null;
            if (action == "extend")
            {
                if (body.Days is not { } requested || requested < 1 || requested > AccessCardBatchRequest.MaxExtendDays)
                {
                    return Results.BadRequest(new { error = $"days 必須介於 1 到 {AccessCardBatchRequest.MaxExtendDays}" });
                }

                days = requested;
            }

            var actor = ActorOf(context);
            var results = new List<AccessCardBatchItemBody>();
            var seen = new HashSet<long>();
            var succeeded = 0;
            var now = DateTime.UtcNow;
            foreach (var cardId in rawIds)
            {
                if (!seen.Add(cardId))
                {
                    continue;
                }

                if (cardId <= 0)
                {
                    results.Add(new AccessCardBatchItemBody(cardId, false, "卡號 id 無效"));
                    continue;
                }

                var existing = cards.Get(cardId);
                if (existing is null)
                {
                    results.Add(new AccessCardBatchItemBody(cardId, false, "找不到卡號"));
                    continue;
                }

                try
                {
                    switch (action)
                    {
                        case "enable":
                        case "disable":
                            cards.Update(cardId, existing.CardNo, existing.Name, existing.ValidFromUtc, existing.ValidToUtc, action == "enable");
                            audit.Record(actor, "access.card.batch", AuditCategories.Access, "access_card", cardId, $"action={action}");
                            break;
                        case "delete":
                            cards.Delete(cardId);
                            audit.Record(actor, "access.card.batch", AuditCategories.Access, "access_card", cardId, "action=delete");
                            break;
                        default:
                            if (existing.ValidToUtc is not { } currentTo)
                            {
                                results.Add(new AccessCardBatchItemBody(cardId, false, "未設到期日，無法延長"));
                                continue;
                            }

                            var basis = currentTo > now ? currentTo : now;
                            var extendedTo = basis.AddDays(days!.Value);
                            cards.Update(cardId, existing.CardNo, existing.Name, existing.ValidFromUtc, extendedTo, existing.Enabled);
                            audit.Record(
                                actor,
                                "access.card.batch",
                                AuditCategories.Access,
                                "access_card",
                                cardId,
                                $"action=extend days={days} to={extendedTo.ToString("O", CultureInfo.InvariantCulture)}");
                            break;
                    }

                    succeeded++;
                    results.Add(new AccessCardBatchItemBody(cardId, true));
                }
                catch (ArgumentException ex)
                {
                    results.Add(new AccessCardBatchItemBody(cardId, false, ex.Message));
                }
                catch (SqliteException)
                {
                    results.Add(new AccessCardBatchItemBody(cardId, false, "卡號已存在"));
                }
            }

            var failed = results.Count(r => !r.Ok);
            audit.Record(
                actor,
                "access.card.batch",
                AuditCategories.Access,
                "access_card",
                null,
                $"action={action} succeeded={succeeded} failed={failed}");
            return Results.Ok(new AccessCardBatchResponse(action, succeeded, failed, results));
        });

        // 卡號編輯（§164）：PATCH 只改有給的欄位（未給沿用原值；有效起迄傳空字串＝清空）；
        // 卡號重複回 409、驗證錯誤（空白卡號／迄早於起／格式錯）回 400，成功寫 access.card.update 稽核。
        api.MapPatch("/access/cards/{id:long}", static (long id, AccessCardUpdateRequest body, AccessCardRepository cards, AuditLogRepository audit, SettingsRepository settings, HttpContext context) =>
        {
            var existing = cards.Get(id);
            if (existing is null)
            {
                return Results.NotFound(new { error = "找不到卡號" });
            }

            var from = existing.ValidFromUtc;
            if (body.ValidFromUtc is not null)
            {
                if (body.ValidFromUtc.Length == 0)
                {
                    from = null;
                }
                else if (DateTime.TryParse(body.ValidFromUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedFrom))
                {
                    from = parsedFrom;
                }
                else
                {
                    return Results.BadRequest(new { error = "有效起日格式不正確" });
                }
            }

            var to = existing.ValidToUtc;
            if (body.ValidToUtc is not null)
            {
                if (body.ValidToUtc.Length == 0)
                {
                    to = null;
                }
                else if (DateTime.TryParse(body.ValidToUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsedTo))
                {
                    to = parsedTo;
                }
                else
                {
                    return Results.BadRequest(new { error = "有效迄日格式不正確" });
                }
            }

            var cardNo = body.CardNo ?? existing.CardNo;
            var name = body.Name ?? existing.Name;
            var enabled = body.Enabled ?? existing.Enabled;
            try
            {
                cards.Update(id, cardNo, name, from, to, enabled);
                audit.Record(
                    ActorOf(context),
                    "access.card.update",
                    AuditCategories.Access,
                    "access_card",
                    id,
                    $"cardNo={cardNo.Trim()} name={name} from={from?.ToString("O", CultureInfo.InvariantCulture) ?? "-"} to={to?.ToString("O", CultureInfo.InvariantCulture) ?? "-"} enabled={enabled}");
                var saved = cards.Get(id)!;
                var now = DateTime.UtcNow;
                var state = AccessCardExpiryPolicy.Evaluate(saved, now, AccessCardExpiryPolicy.ReadWarnDays(settings));
                return Results.Ok(new AccessCardBody(
                    saved.Id,
                    saved.CardNo,
                    saved.Name,
                    saved.ValidFromUtc is { } f ? SqliteStore.Iso(f) : null,
                    saved.ValidToUtc is { } t ? SqliteStore.Iso(t) : null,
                    saved.Enabled,
                    AccessCardExpiryPolicy.StateCode(state),
                    state == AccessCardExpiryState.None ? null : AccessCardExpiryPolicy.DaysLeft(saved, now)));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "卡號已存在" });
            }
        });

        api.MapDelete("/access/cards/{id:long}", static (long id, AccessCardRepository cards, AuditLogRepository audit, HttpContext context) =>
        {
            cards.Delete(id);
            audit.Record(ActorOf(context), "access.card.delete", AuditCategories.Access, "access_card", id);
            return Results.Ok();
        });

        api.MapGet("/access/cards/{id:long}/doors", static (long id, AccessPermissionRepository permissions) =>
            Results.Ok(permissions.ListByCard(id).Select(static p => new AccessCardDoorBody(p.DoorId, p.Mode))));

        api.MapPost("/access/cards/{id:long}/doors/{doorId:long}", static (long id, long doorId, AccessPermissionRepository permissions, AuditLogRepository audit, HttpContext context) =>
        {
            permissions.Set(id, doorId, allowed: true);
            audit.Record(ActorOf(context), "access.permission.allow", AuditCategories.Access, "access_card", id, $"door={doorId}");
            return Results.Ok(new AccessCardDoorBody(doorId, "allow"));
        });

        api.MapDelete("/access/cards/{id:long}/doors/{doorId:long}", static (long id, long doorId, AccessPermissionRepository permissions, AuditLogRepository audit, HttpContext context) =>
        {
            permissions.Revoke(id, doorId);
            audit.Record(ActorOf(context), "access.permission.revoke", AuditCategories.Access, "access_card", id, $"door={doorId}");
            return Results.Ok();
        });

        api.MapGet("/access/time-groups", static (AccessTimeRepository time) =>
            Results.Ok(time.ListGroups().Select(g => new AccessTimeGroupBody(g.Id, g.Name, time.ListWindowsForGroup(g.Id).Count, time.ListZoneIdsForGroup(g.Id)))));

        // 一週時段展開（§159）：唯讀查詢，viewer 可用。把時段群組的時段攤成人看得懂的一週清單
        // （星期、起迄時間、跨午夜與承接前一日的標示），規則與 AccessDecision.IsWithin 一致。
        api.MapGet("/access/time-groups/{id:long}/week", static (long id, AccessTimeRepository time) =>
        {
            var group = time.ListGroups().FirstOrDefault(g => g.Id == id);
            if (group is null)
            {
                return Results.NotFound(new { error = "找不到時段群組" });
            }

            return Results.Ok(new AccessTimeGroupWeekResponse(
                group.Id,
                group.Name,
                AccessWeeklySchedule.Expand(time.ListWindowsForGroup(id)).Select(static w => new AccessWeeklyWindowBody(
                    w.Weekday,
                    AccessWeeklySchedule.FormatMinute(w.StartMinute),
                    AccessWeeklySchedule.FormatMinute(w.EndMinute),
                    w.StartMinute,
                    w.EndMinute,
                    w.CrossesMidnight,
                    w.ContinuesFromPreviousDay)).ToList()));
        });

        // 多門互鎖（§160）：同組的門不得同時開啟。開門前由 PongeeDoorCommandService 檢查，
        // 這裡是門組設定（新增／刪除／加門／移門），寫入一律 admin-only 並寫 access 類別稽核。
        api.MapGet("/access/interlock-groups", static (AccessInterlockRepository interlock) =>
            Results.Ok(interlock.ListGroups().Select(g => new AccessInterlockGroupBody(
                g.Id, g.Name, interlock.ListDoorIds(g.Id)))));

        api.MapPost("/access/interlock-groups", static (AccessNameRequest body, AccessInterlockRepository interlock, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = interlock.AddGroup(body.Name);
                audit.Record(ActorOf(context), "access.interlock.create", AuditCategories.Access, "access_interlock_group", id, body.Name);
                return Results.Created($"/api/access/interlock-groups/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "同名的互鎖門組已存在" });
            }
        });

        api.MapDelete("/access/interlock-groups/{id:long}", static (long id, AccessInterlockRepository interlock, AuditLogRepository audit, HttpContext context) =>
        {
            if (interlock.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = "找不到互鎖門組" });
            }

            interlock.DeleteGroup(id);
            audit.Record(ActorOf(context), "access.interlock.delete", AuditCategories.Access, "access_interlock_group", id);
            return Results.Ok();
        });

        api.MapPost("/access/interlock-groups/{id:long}/doors", static (long id, AccessInterlockDoorRequest body, AccessInterlockRepository interlock, AccessDoorRepository doors, AuditLogRepository audit, HttpContext context) =>
        {
            if (interlock.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = "找不到互鎖門組" });
            }

            if (doors.Get(body.DoorId) is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            interlock.AddDoor(id, body.DoorId);
            audit.Record(ActorOf(context), "access.interlock.adddoor", AuditCategories.Access, "access_interlock_group", id, $"door={body.DoorId}");
            return Results.Created($"/api/access/interlock-groups/{id}/doors/{body.DoorId}", new { groupId = id, doorId = body.DoorId });
        });

        api.MapDelete("/access/interlock-groups/{id:long}/doors/{doorId:long}", static (long id, long doorId, AccessInterlockRepository interlock, AuditLogRepository audit, HttpContext context) =>
        {
            if (interlock.GetGroup(id) is null)
            {
                return Results.NotFound(new { error = "找不到互鎖門組" });
            }

            interlock.RemoveDoor(id, doorId);
            audit.Record(ActorOf(context), "access.interlock.removedoor", AuditCategories.Access, "access_interlock_group", id, $"door={doorId}");
            return Results.Ok();
        });

        // 消防／緊急全開（§167）：對全部或指定互鎖門組的啟用門送開門命令（不受互鎖阻擋），
        // 寫事件中心（access_emergency_release）與稽核（access.emergency.trigger）；解除寫 access.emergency.release。
        api.MapPost("/access/emergency", static async (AccessEmergencyRequest body, HeliVMS.Alarms.AccessEmergencyService emergency, HttpContext context) =>
        {
            try
            {
                var result = await emergency.TriggerAsync(body.Scope, body.GroupId, "api", ActorOf(context), context.RequestAborted);
                return Results.Ok(new AccessEmergencyResponse(
                    result.ReleaseId,
                    result.Scope,
                    result.GroupId,
                    result.AlreadyActive,
                    result.Doors,
                    result.Opened,
                    result.Failed));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/emergency/release", static (AccessEmergencyReleaseRequest? body, HeliVMS.Alarms.AccessEmergencyService emergency, HttpContext context) =>
        {
            var result = emergency.Release(body?.ReleaseId, "api", ActorOf(context));
            return Results.Ok(new AccessEmergencyReleaseResponse(result.Released));
        });

        api.MapGet("/access/emergency", static (AccessEmergencyRepository releases) =>
            Results.Ok(releases.ListActive().Select(static r => new AccessEmergencyReleaseBody(
                r.Id,
                r.Scope,
                r.GroupId,
                SqliteStore.Iso(r.TriggeredUtc),
                r.Source))));

        api.MapPost("/access/time-groups", static (AccessNameRequest body, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = time.AddGroup(body.Name);
                audit.Record(ActorOf(context), "access.timegroup.create", AuditCategories.Access, "access_time_group", id, body.Name);
                return Results.Created($"/api/access/time-groups/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/time-groups/{id:long}/zones", static (long id, AccessGroupZoneRequest body, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            if (!time.ListGroups().Any(g => g.Id == id))
            {
                return Results.NotFound(new { error = "找不到時段群組" });
            }

            if (!time.ListTimezones().Any(z => z.Id == body.TimezoneId))
            {
                return Results.NotFound(new { error = "找不到時區" });
            }

            time.AddZoneToGroup(id, body.TimezoneId);
            audit.Record(ActorOf(context), "access.timegroup.addzone", AuditCategories.Access, "access_time_group", id, $"zone={body.TimezoneId}");
            return Results.Created($"/api/access/time-groups/{id}/zones/{body.TimezoneId}", new { groupId = id, timezoneId = body.TimezoneId });
        });

        api.MapDelete("/access/time-groups/{id:long}/zones/{zoneId:long}", static (long id, long zoneId, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            if (!time.ListGroups().Any(g => g.Id == id))
            {
                return Results.NotFound(new { error = "找不到時段群組" });
            }

            time.RemoveZoneFromGroup(id, zoneId);
            audit.Record(ActorOf(context), "access.timegroup.removezone", AuditCategories.Access, "access_time_group", id, $"zone={zoneId}");
            return Results.Ok();
        });

        api.MapGet("/access/timezones", static (AccessTimeRepository time) =>
            Results.Ok(time.ListTimezones().Select(z => new AccessTimezoneBody(
                z.Id,
                z.Name,
                time.ListSegments(z.Id).Select(static w => new AccessSegmentBody(w.DaysMask, w.StartMinute, w.EndMinute)).ToList()))));

        api.MapPost("/access/timezones", static (AccessNameRequest body, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = time.AddTimezone(body.Name);
                audit.Record(ActorOf(context), "access.timezone.create", AuditCategories.Access, "access_timezone", id, body.Name);
                return Results.Created($"/api/access/timezones/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/access/timezones/{id:long}/segments", static (long id, AccessSegmentsRequest body, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var windows = (body.Segments ?? []).Select(s => new AccessTimeWindow(s.DaysMask, s.StartMinute, s.EndMinute)).ToList();
                time.SetSegments(id, windows);
                audit.Record(ActorOf(context), "access.timezone.segments", AuditCategories.Access, "access_timezone", id, $"segments={windows.Count}");
                return Results.Ok(new { count = windows.Count });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // 時段群組刪除（§170）：仍被門引用（時段群組／不管制時段／自動開門）時拒絕（409）——
        // 刪掉會讓門指向不存在的群組（比對時段會 fail-closed、不管制與自動開門悄悄失效）；成功寫 access.timegroup.delete 稽核。
        api.MapDelete("/access/time-groups/{id:long}", static (long id, AccessTimeRepository time, AccessDoorRepository doors, AuditLogRepository audit, HttpContext context) =>
        {
            var group = time.ListGroups().FirstOrDefault(g => g.Id == id);
            if (group is null)
            {
                return Results.NotFound(new { error = "找不到時段群組" });
            }

            var referencing = doors.CountDoorsUsingTimeGroup(id);
            if (referencing > 0)
            {
                return Results.Conflict(new { error = $"此時段群組仍被 {referencing} 道門引用（時段群組／不管制時段／自動開門），請先解除綁定" });
            }

            time.DeleteGroup(id);
            audit.Record(ActorOf(context), "access.timegroup.delete", AuditCategories.Access, "access_time_group", id, group.Name);
            return Results.Ok();
        });

        // 時段（時區）刪除（§170）：仍被時段群組引用時拒絕（409）；成功寫 access.timezone.delete 稽核。
        api.MapDelete("/access/timezones/{id:long}", static (long id, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            var zone = time.ListTimezones().FirstOrDefault(z => z.Id == id);
            if (zone is null)
            {
                return Results.NotFound(new { error = "找不到時段" });
            }

            var referencing = time.CountGroupsUsingTimezone(id);
            if (referencing > 0)
            {
                return Results.Conflict(new { error = $"此時段仍被 {referencing} 個時段群組引用，請先從群組移除" });
            }

            time.DeleteTimezone(id);
            audit.Record(ActorOf(context), "access.timezone.delete", AuditCategories.Access, "access_timezone", id, zone.Name);
            return Results.Ok();
        });

        api.MapGet("/access/holidays", static (AccessTimeRepository time) =>
            Results.Ok(time.ListHolidayInfos().Select(static h => new AccessHolidayBody(h.Id, h.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), h.Kind))));

        api.MapPost("/access/holidays", static (AccessHolidayRequest body, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            if (!DateOnly.TryParseExact(body.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                return Results.BadRequest(new { error = "日期格式須為 yyyy-MM-dd" });
            }

            try
            {
                var id = time.AddHoliday(day, body.Kind);
                audit.Record(ActorOf(context), "access.holiday.create", AuditCategories.Access, "access_holiday", id, body.Day);
                return Results.Created($"/api/access/holidays/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "這一天已經是假日" });
            }
        });

        api.MapDelete("/access/holidays/{id:long}", static (long id, AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            time.DeleteHoliday(id);
            audit.Record(ActorOf(context), "access.holiday.delete", AuditCategories.Access, "access_holiday", id);
            return Results.Ok();
        });

        // 時間區四類型（§332 門禁重設計）：門禁／自動切換讀卡模式／卡鐘報時／不管制時段。
        api.MapGet("/access/time-zones", static (AccessTimeRepository time) =>
            Results.Ok(time.ListTimezoneInfos().Select(ToTimezoneInfoBody).ToList()));

        api.MapPut("/access/time-zones/{id:long}/type", static (
            long id,
            AccessTimezoneTypeRequest body,
            AccessTimeRepository time,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                if (!time.SetZoneType(id, body.ZoneType))
                {
                    return Results.NotFound(new { error = $"找不到時間區 {id}。" });
                }

                audit.Record(ActorOf(context), "access.timezone.type", AuditCategories.Access, "access_timezone", id, $"type={body.ZoneType}");
                var info = time.ListTimezoneInfos().First(z => z.Id == id);
                return Results.Ok(ToTimezoneInfoBody(info));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/time-zones/{id:long}/upload", static (
            long id,
            AccessTimeRepository time,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var zone = time.ListTimezones().FirstOrDefault(z => z.Id == id);
            if (zone is null)
            {
                return Results.NotFound(new { error = $"找不到時間區 {id}。" });
            }

            audit.Record(ActorOf(context), "access.timezone.upload", AuditCategories.Access, "access_timezone", id, $"name={zone.Name}");
            return Results.Ok(new AccessPendingHardwareBody(
                "pending-hardware",
                "時間區下發命令待實機封包確認，已記錄待下發。",
                zone.Name));
        });

        // 假日月曆（§332）：該月天數＋該月假日（含一般／彈性）。
        api.MapGet("/access/holidays/calendar", static (int? year, int? month, AccessTimeRepository time) =>
        {
            var y = year ?? DateTime.Today.Year;
            var m = month ?? DateTime.Today.Month;
            if (y is < 2000 or > 2100 || m is < 1 or > 12)
            {
                return Results.BadRequest(new { error = "year 必須在 2000–2100、month 必須在 1–12。" });
            }

            var daysInMonth = DateTime.DaysInMonth(y, m);
            var holidays = time.ListHolidayInfos()
                .Where(h => h.Day.Year == y && h.Day.Month == m)
                .Select(static h => new AccessHolidayInfoBody(h.Id, h.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), h.Kind))
                .ToList();
            return Results.Ok(new AccessHolidayCalendarBody(y, m, daysInMonth, holidays));
        });

        api.MapPut("/access/holidays/{id:long}/kind", static (
            long id,
            AccessHolidayKindRequest body,
            AccessTimeRepository time,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                var kind = AccessHolidayKinds.Normalize(body.Kind);
                var exists = time.ListHolidayInfos().Any(h => h.Id == id);
                if (!exists)
                {
                    return Results.NotFound(new { error = $"找不到假日 {id}。" });
                }

                time.SetHolidayKind(id, kind);
                audit.Record(ActorOf(context), "access.holiday.kind", AuditCategories.Access, "access_holiday", id, $"kind={kind}");
                return Results.Ok(new AccessHolidayInfoBody(id, time.ListHolidayInfos().First(h => h.Id == id).Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), kind));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/holidays/upload", static (AccessTimeRepository time, AuditLogRepository audit, HttpContext context) =>
        {
            var count = time.ListHolidays().Count;
            audit.Record(ActorOf(context), "access.holiday.upload", AuditCategories.Access, "access_holiday", null, $"count={count}");
            return Results.Ok(new AccessPendingHardwareBody(
                "pending-hardware",
                "假日下發命令待實機封包確認，已記錄待下發。",
                "holidays"));
        });

        // 控制器模式（§332）：進出模式／讀卡模式／密碼管制／樓層管制／卡號比對模式。
        api.MapGet("/access/devices/{id:long}/modes", static (long id, AccessDeviceRepository devices, AccessDeviceModesRepository modes) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            return Results.Ok(ToDeviceModesBody(modes.Get(id)));
        });

        api.MapPut("/access/devices/{id:long}/modes", static (
            long id,
            AccessDeviceModesRequest body,
            AccessDeviceRepository devices,
            AccessDeviceModesRepository modes,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            try
            {
                var saved = modes.Set(id, body.DirectionMode, body.CardMode, body.PasswordControl, body.FloorControl, body.CompareMode);
                audit.Record(
                    ActorOf(context),
                    "access.device.modes",
                    AuditCategories.Access,
                    "access_device",
                    id,
                    $"direction={saved.DirectionMode} card={saved.CardMode} pwd={(saved.PasswordControl ? 1 : 0)} floor={(saved.FloorControl ? 1 : 0)} compare={saved.CompareMode}");
                return Results.Ok(ToDeviceModesBody(saved));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/devices/{id:long}/modes/upload", static (
            long id,
            AccessDeviceRepository devices,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            var device = devices.Get(id);
            if (device is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            audit.Record(ActorOf(context), "access.device.modes.upload", AuditCategories.Access, "access_device", id);
            return Results.Ok(new AccessPendingHardwareBody(
                "pending-hardware",
                "控制器模式下發命令待實機封包確認，已記錄待下發。",
                device.Name));
        });

        // 控制器參數草稿與命令下發（§333 門禁重設計 P4）：所有下發命令待實機封包確認。
        api.MapGet("/access/devices/{id:long}/parameter-draft", static (
            long id,
            string? category,
            AccessDeviceRepository devices,
            AccessParameterDraftRepository drafts) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(category))
                {
                    var one = drafts.Get(id, category);
                    var list = one is null ? new List<AccessParameterDraftBody>() : new List<AccessParameterDraftBody> { ToParameterDraftBody(one) };
                    return Results.Ok(list);
                }

                return Results.Ok(drafts.List(id).Select(ToParameterDraftBody).ToList());
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/access/devices/{id:long}/parameter-draft", static (
            long id,
            AccessParameterDraftRequest body,
            AccessDeviceRepository devices,
            AccessParameterDraftRepository drafts,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            try
            {
                var saved = drafts.Save(id, body.Category, body.Payload, ActorOf(context));
                audit.Record(ActorOf(context), "access.parameter.draft", AuditCategories.Access, "access_device", id, $"category={saved.Category} version={saved.Version}");
                return Results.Ok(ToParameterDraftBody(saved));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/devices/{id:long}/parameter-apply", static (
            long id,
            AccessParameterApplyRequest body,
            AccessDeviceRepository devices,
            AccessDownloadJobRepository jobs,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            try
            {
                var inputs = body.Items?.Select(static i => new AccessCommandItemInput(i.Target, i.PayloadHex, i.Command)).ToList();
                var detail = jobs.CreateJob(id, body.Command, inputs, ActorOf(context), body.Note);
                audit.Record(ActorOf(context), "access.parameter.apply", AuditCategories.Access, "access_download_job", detail.Job.Id, $"command={detail.Job.Command} items={detail.Job.Total}");
                return Results.Created($"/api/access/download-jobs/{detail.Job.Id}", ToDownloadJobDetailBody(detail));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapGet("/access/devices/{id:long}/parameter-query", static (
            long id,
            AccessDeviceRepository devices,
            AccessParameterDraftRepository drafts) =>
        {
            if (devices.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到控制器 {id}。" });
            }

            return Results.Ok(new AccessParameterQueryBody(
                "pending-hardware",
                "參數查詢命令待實機封包確認，已記錄待下發。",
                AccessCommandTypes.QueryTime,
                drafts.List(id).Select(ToParameterDraftBody).ToList()));
        });

        api.MapGet("/access/download-jobs", static (long? deviceId, int? limit, AccessDownloadJobRepository jobs) =>
            Results.Ok(jobs.ListJobs(deviceId, limit ?? AccessDownloadJobRepository.DefaultListLimit).Select(ToDownloadJobBody).ToList()));

        api.MapGet("/access/download-jobs/{id:long}", static (long id, AccessDownloadJobRepository jobs) =>
        {
            var detail = jobs.GetJob(id);
            return detail is null
                ? Results.NotFound(new { error = $"找不到下發工作 {id}。" })
                : Results.Ok(ToDownloadJobDetailBody(detail));
        });

        api.MapPost("/access/download-jobs/{id:long}/items/{itemId:long}/result", static (
            long id,
            long itemId,
            AccessJobItemResultRequest body,
            AccessDownloadJobRepository jobs,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                var detail = jobs.SetItemResult(id, itemId, body.Status, body.FailureReason);
                if (detail is null)
                {
                    return Results.NotFound(new { error = $"找不到工作 {id} 的項目 {itemId}。" });
                }

                audit.Record(ActorOf(context), "access.download_job.result", AuditCategories.Access, "access_download_job_item", itemId, $"job={id} status={body.Status}");
                return Results.Ok(ToDownloadJobDetailBody(detail));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapGet("/access/login-records", static (long? deviceId, int? limit, AccessDownloadJobRepository jobs) =>
            Results.Ok(jobs.ListLoginRecords(deviceId, limit ?? AccessDownloadJobRepository.DefaultLoginRecordLimit).Select(ToLoginRecordBody).ToList()));

        // 自訂文字檔格式與自動接續接收排程（§335 門禁重設計 P6）。
        api.MapGet("/access/record-formats", static (AccessRecordFormatsRepository formats) =>
            Results.Ok(formats.List().Select(ToRecordFormatBody).ToList()));

        api.MapPost("/access/record-formats", static (
            AccessRecordFormatRequest body,
            AccessRecordFormatsRepository formats,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                var saved = formats.Save(body.Id, body.Name, body.Delimiter, body.FieldOrder, body.DateFormat, body.IsDefault);
                audit.Record(ActorOf(context), "access.record_format.save", AuditCategories.Access, "access_record_format", saved.Id, $"name={saved.Name} default={(saved.IsDefault ? 1 : 0)}");
                return Results.Ok(ToRecordFormatBody(saved));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/record-formats/{id:long}", static (
            long id,
            AccessRecordFormatsRepository formats,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (!formats.Delete(id))
            {
                return Results.NotFound(new { error = $"找不到文字檔格式 {id}。" });
            }

            audit.Record(ActorOf(context), "access.record_format.delete", AuditCategories.Access, "access_record_format", id);
            return Results.Ok();
        });

        api.MapGet("/access/record-schedules", static (AccessRecordSchedulesRepository schedules) =>
            Results.Ok(schedules.List().Select(ToRecordScheduleBody).ToList()));

        api.MapPost("/access/record-schedules", static (
            AccessRecordScheduleRequest body,
            AccessRecordSchedulesRepository schedules,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                var saved = schedules.Save(body.Id, body.DeviceId, body.FormatId, body.IntervalMinutes, body.Enabled, body.NextRunUtc);
                audit.Record(ActorOf(context), "access.record_schedule.save", AuditCategories.Access, "access_record_schedule", saved.Id, $"device={saved.DeviceId} interval={saved.IntervalMinutes}");
                return Results.Ok(ToRecordScheduleBody(saved));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/access/record-schedules/{id:long}", static (
            long id,
            AccessRecordSchedulesRepository schedules,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (!schedules.Delete(id))
            {
                return Results.NotFound(new { error = $"找不到匯入排程 {id}。" });
            }

            audit.Record(ActorOf(context), "access.record_schedule.delete", AuditCategories.Access, "access_record_schedule", id);
            return Results.Ok();
        });

        api.MapPost("/access/record-schedules/{id:long}/run", static (
            long id,
            AccessRecordScheduleRunRequest? body,
            AccessRecordSchedulesRepository schedules,
            AccessRecordImportService import,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            if (schedules.Get(id) is null)
            {
                return Results.NotFound(new { error = $"找不到匯入排程 {id}。" });
            }

            try
            {
                var result = import.RunSchedule(id, body?.Text, DateTime.UtcNow);
                audit.Record(ActorOf(context), "access.record_schedule.run", AuditCategories.Access, "access_record_schedule", id, $"status={result.Status} imported={result.Imported}");
                return Results.Ok(ToRecordImportResultBody(result));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPost("/access/login-records/import", static (
            AccessRecordImportRequest body,
            AccessRecordImportService import,
            AuditLogRepository audit,
            HttpContext context) =>
        {
            try
            {
                var imported = import.ImportText(body.DeviceId, body.Text, body.FormatId);
                audit.Record(ActorOf(context), "access.login_record.import", AuditCategories.Access, "access_device", body.DeviceId, $"count={imported}");
                return Results.Ok(new { imported });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapGet("/access/login-records/export", static (long? deviceId, long? formatId, int? limit, AccessRecordImportService import) =>
        {
            try
            {
                var text = import.ExportText(deviceId, formatId, limit ?? AccessDownloadJobRepository.DefaultLoginRecordLimit);
                return Results.Text(text, "text/plain; charset=utf-8");
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapGet("/access/login-records/attendance", static (long? deviceId, int? limit, AccessRecordImportService import) =>
            Results.Ok(import.Attendance(deviceId, limit ?? AccessDownloadJobRepository.DefaultLoginRecordLimit).Select(ToLoginAttendanceBody).ToList()));

        // 模擬判定（§99）：唯讀查詢，用 POST 帶參數；已列入 WebRbac.ViewerPostPaths。
        api.MapPost("/access/evaluate", HandleAccessEvaluate);

        // 門禁統計（§101，A11）：door_events 依日／時段彙總 ＋ top N 卡號。
        api.MapGet("/access/stats", HandleAccessStats);

        // 記錄解析預覽（§109）：拿原始回應字串跑 PongeeRecordParser，不寫任何資料；viewer 可用。
        api.MapPost("/access/decode-preview", HandleAccessDecodePreview);

        // 門連鎖／聯動（§103，A8）：來源門事件 → 對目標門下 lock／unlock。
        api.MapGet("/access/door-links", static (AccessDoorLinkRepository links, AccessDoorRepository doors) =>
        {
            var names = doors.List().ToDictionary(static d => d.Id, static d => d.Name);
            return Results.Ok(links.List().Select(l => new AccessDoorLinkBody(
                l.Id,
                l.SourceDoorId,
                l.TargetDoorId,
                l.Mode,
                l.Enabled,
                names.GetValueOrDefault(l.SourceDoorId),
                names.GetValueOrDefault(l.TargetDoorId))));
        });

        api.MapPost("/access/door-links", static (AccessDoorLinkRequest body, AccessDoorLinkRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = links.Add(body.SourceDoorId, body.TargetDoorId, body.Mode ?? "unlock");
                audit.Record(ActorOf(context), "access.doorlink.create", AuditCategories.Access, "access_door_link", id, $"src={body.SourceDoorId} dst={body.TargetDoorId} mode={body.Mode ?? "unlock"}");
                return Results.Created($"/api/access/door-links/{id}", new { id });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "這組連動已存在" });
            }
        });

        api.MapDelete("/access/door-links/{id:long}", static (long id, AccessDoorLinkRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            links.Delete(id);
            audit.Record(ActorOf(context), "access.doorlink.delete", AuditCategories.Access, "access_door_link", id);
            return Results.Ok();
        });

        api.MapGet("/detections", static (int? channelId, string? @class, float? minConfidence, DateTime? from, DateTime? to, int? limit, DetectionRepository detections) =>
        {
            var q = new DetectionRepository.QueryArgs
            {
                ChannelId = channelId,
                Class = string.IsNullOrWhiteSpace(@class) ? null : @class,
                MinConfidence = minConfidence,
                FromUtc = from ?? DateTime.UtcNow.AddDays(-1),
                ToUtc = to ?? DateTime.UtcNow,
                Limit = Math.Clamp(limit ?? 200, 1, 500),
            };

            return Results.Ok(detections.ListByQuery(q)
                .Select(d => new DetectionItem(d.Id, d.ChannelId, d.Class, d.Confidence, d.X, d.Y, d.W, d.H, SqliteStore.Iso(d.DetectedUtc)))
                .ToList());
        });

        api.MapGet("/detections/summary", static (int? channelId, string? @class, float? minConfidence, DateTime? from, DateTime? to, DetectionRepository detections) =>
        {
            var q = new DetectionRepository.QueryArgs
            {
                ChannelId = channelId,
                Class = string.IsNullOrWhiteSpace(@class) ? null : @class,
                MinConfidence = minConfidence,
                FromUtc = from ?? DateTime.UtcNow.AddDays(-1),
                ToUtc = to ?? DateTime.UtcNow,
            };

            return Results.Ok(detections.CountByClass(q)
                .Select(c => new DetectionSummaryItem(c.Class, c.Count))
                .ToList());
        });

        api.MapGet("/notifications", static (int? limit, NotificationLogRepository logs) =>
        {
            var q = Math.Clamp(limit ?? 50, 1, 500);
            return Results.Ok(logs.ListRecent(q)
                .Select(l => new NotificationLogItem(l.Id, SqliteStore.Iso(l.TsUtc), l.ChannelId, l.EventType, l.Route, l.Ok, l.Attempts, l.Detail))
                .ToList());
        });

        api.MapGet("/exports", static (ExportJobRepository jobs) => Results.Ok(jobs.List()
            .Select(j => new ExportJobItem(j.Id, j.ChannelId, j.Stream, SqliteStore.Iso(j.StartUtc), SqliteStore.Iso(j.EndUtc), j.Status, j.OutputPath, j.FileSizeBytes, j.Sha256, j.Error, SqliteStore.Iso(j.CreatedUtc)))
            .ToList()));

        api.MapPost("/exports", static (ExportJobRequest body, ExportJobRepository jobs) =>
        {
            if (body.ChannelId < 1)
            {
                return Results.BadRequest(new { error = "頻道必填" });
            }

            if (string.IsNullOrWhiteSpace(body.Stream) || body.ToUtc <= body.FromUtc)
            {
                return Results.BadRequest(new { error = "串流與時間窗必須有效" });
            }

            var id = jobs.Enqueue(body.ChannelId, body.Stream, body.FromUtc, body.ToUtc);
            var job = jobs.Get(id);
            return Results.Ok(new ExportJobItem(job!.Id, job.ChannelId, job.Stream, SqliteStore.Iso(job.StartUtc), SqliteStore.Iso(job.EndUtc), job.Status, job.OutputPath, job.FileSizeBytes, job.Sha256, job.Error, SqliteStore.Iso(job.CreatedUtc)));
        });

        // M240/M241：遠端取走匯出檔後要能自己確認出處——重算雜湊、驗簽、比對簽署者指紋。
        api.MapGet("/exports/{id:long}/verify", static (long id, string? signer, ExportJobRepository jobs, ExportReceiptService receipts) =>
        {
            var job = jobs.Get(id);
            if (job is null)
            {
                return Results.NotFound(new { error = "找不到匯出工作" });
            }

            if (string.IsNullOrWhiteSpace(job.OutputPath))
            {
                return Results.BadRequest(new { error = "此工作尚未產生匯出檔" });
            }

            // 未指定 signer 時信任本機全部指紋（現行＋M241 換發保留的歷史金鑰），
            // 否則換發後正當的舊收據會被誤判為無效。
            var trusted = string.IsNullOrWhiteSpace(signer)
                ? receipts.TrustedSigners()
                : new TrustedSignerSet(new[] { signer });

            // 只輸出驗證結果，不回傳本機絕對路徑（與 M239 遮蔽 file_path 同一個理由）。
            var report = ExportReceiptCodec.Verify(job.OutputPath, trusted);
            return Results.Ok(new ExportVerifyItem(
                job.Id,
                report.ReceiptExists,
                report.HashMatches,
                report.SignatureValid,
                report.SignerMatched,
                report.SelfAssertedKey,
                report.Signer,
                report.Valid,
                report.Detail));
        });

        // M241：簽章金鑰現況。公鑰可以公開（就是要交給驗證方），私鑰永不離開本機。
        api.MapGet("/evidence/signing-keys", static (ExportReceiptService receipts) =>
        {
            var history = receipts.SigningKeyHistory();
            return Results.Ok(new SigningKeyStatusItem(
                CurrentFingerprint: receipts.SignerFingerprint(),
                CurrentPublicKeyPem: receipts.SignerPublicKeyPem(),
                TrustedFingerprints: receipts.TrustedSigners().Fingerprints,
                History: history
                    .Select(k => new SigningKeyHistoryItem(k.Fingerprint, k.PublicKeyPem, SqliteStore.Iso(k.RetiredUtc)))
                    .ToList()));
        });

        // M241：換發簽章金鑰。新收據改用新金鑰，舊公鑰保留以維持歷史收據可驗證。
        api.MapPost("/evidence/signing-keys/rotate", static (SigningKeyRotateRequest body, ExportReceiptService receipts) =>
        {
            if (string.IsNullOrWhiteSpace(body.Actor))
            {
                return Results.BadRequest(new { error = "操作者必填（換發簽章金鑰必須可歸責）" });
            }

            var rotation = receipts.RotateSigningKey(body.Actor.Trim());
            return Results.Ok(new SigningKeyRotateResult(
                rotation.PreviousFingerprint,
                rotation.NewFingerprint,
                SqliteStore.Iso(rotation.RotatedUtc)));
        });

        api.MapGet("/auth/providers", static (AuthProviderRepository providers) =>
            Results.Ok(providers.List()
                .Select(p => new AuthProviderItem(p.Id, p.Name, p.Kind, p.Enabled, p.ConfigJson, p.CreatedAt))
                .ToList()));

        api.MapPost("/auth/providers", static (AuthProviderRequest body, AuthProviderRepository providers) =>
        {
            if (string.IsNullOrWhiteSpace(body.Name) ||
                (body.Kind != AuthProviderRepository.KindLdap && body.Kind != AuthProviderRepository.KindOidc))
            {
                return Results.BadRequest(new { error = "名稱與類型（ldap/oidc）必填" });
            }

            if (string.IsNullOrWhiteSpace(body.ConfigJson))
            {
                return Results.BadRequest(new { error = "設定 JSON 必填" });
            }

            try
            {
                System.Text.Json.JsonDocument.Parse(body.ConfigJson);
            }
            catch (System.Text.Json.JsonException)
            {
                return Results.BadRequest(new { error = "設定必須是合法 JSON" });
            }

            try
            {
                var id = providers.Add(body.Name, body.Kind, body.ConfigJson, body.Enabled);
                return Results.Ok(new AuthProviderItem(id, body.Name, body.Kind, body.Enabled, body.ConfigJson, ""));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = $"新增失敗：{ex.Message}" });
            }
        });

        api.MapPut("/auth/providers/{id:int}", static (int id, AuthProviderToggle body, AuthProviderRepository providers) =>
        {
            if (providers.Get(id) is null)
            {
                return Results.NotFound();
            }

            providers.SetEnabled(id, body.Enabled);
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/auth/providers/{id:int}", static (int id, AuthProviderRepository providers) =>
        {
            if (providers.Get(id) is null)
            {
                return Results.NotFound();
            }

            providers.Delete(id);
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/legal-holds", static (LegalHoldRepository holds) =>
            Results.Ok(ToHolds(holds.ListAll())));

        api.MapGet("/legal-holds/active", static (LegalHoldRepository holds) =>
            Results.Ok(ToHolds(holds.ListActive())));

        api.MapPost("/legal-holds", static (LegalHoldRequest body, LegalHoldRepository holds) =>
        {
            if (body.ChannelId < 1 || body.ToUtc <= body.FromUtc || string.IsNullOrWhiteSpace(body.Reason))
            {
                return Results.BadRequest(new { error = "頻道與時間窗與原因必填且需有效" });
            }

            var by = string.IsNullOrWhiteSpace(body.CreatedBy) ? "operator" : body.CreatedBy;
            var id = holds.Add(body.ChannelId, body.FromUtc, body.ToUtc, body.Reason, by, DateTime.UtcNow);
            var record = holds.ListAll().First(h => h.Id == id);
            return Results.Ok(ToHolds([record])[0]);
        });

        api.MapPut("/legal-holds/{id:long}/revoke", static (long id, LegalHoldRevoke body, LegalHoldRepository holds) =>
        {
            var record = holds.ListAll().FirstOrDefault(h => h.Id == id);
            if (record is null)
            {
                return Results.NotFound();
            }

            var ok = holds.Revoke(id, string.IsNullOrWhiteSpace(body.By) ? "operator" : body.By, body.Reason ?? "", DateTime.UtcNow);
            return ok ? Results.Ok(new { ok = true }) : Results.BadRequest(new { error = "撤銷失敗" });
        });

        api.MapGet("/alert-rules", static (AlertRuleRepository rules) =>
            Results.Ok(rules.ListAll().Select(ToRule).ToList()));

        api.MapPost("/alert-rules", static (AlertRuleRequest body, AlertRuleRepository rules) =>
        {
            if (string.IsNullOrWhiteSpace(body.Name))
            {
                return Results.BadRequest(new { error = "規則名稱必填" });
            }

            var id = rules.Add(body.Name, NullIfBlank(body.EventType), body.ChannelId, NullIfBlank(body.Keyword), NullIfBlank(body.Channels), NullIfBlank(body.MatchEventTypes), body.FrameMinutes, body.MinEventsInWindow < 1 ? 1 : body.MinEventsInWindow);
            return Results.Ok(new AlertRuleItem(id, body.Name, body.EventType, body.ChannelId, body.Keyword, body.Channels, true, body.MatchEventTypes, body.FrameMinutes, body.MinEventsInWindow));
        });

        api.MapPut("/alert-rules/{id:long}", static (long id, AlertRuleRequest body, AlertRuleRepository rules) =>
        {
            var existing = rules.ListAll().FirstOrDefault(r => r.Id == id);
            if (existing is null)
            {
                return Results.NotFound();
            }

            if (string.IsNullOrWhiteSpace(body.Name))
            {
                return Results.BadRequest(new { error = "規則名稱必填" });
            }

            rules.Update(id, body.Name, NullIfBlank(body.EventType), body.ChannelId, NullIfBlank(body.Keyword), NullIfBlank(body.Channels), existing.Enabled, NullIfBlank(body.MatchEventTypes), body.FrameMinutes, body.MinEventsInWindow < 1 ? 1 : body.MinEventsInWindow);
            return Results.Ok(new AlertRuleItem(id, body.Name, body.EventType, body.ChannelId, body.Keyword, body.Channels, existing.Enabled, body.MatchEventTypes, body.FrameMinutes, body.MinEventsInWindow));
        });

        api.MapPut("/alert-rules/{id:long}/enabled", static (long id, AuthProviderToggle body, AlertRuleRepository rules) =>
        {
            if (rules.ListAll().All(r => r.Id != id))
            {
                return Results.NotFound();
            }

            rules.SetEnabled(id, body.Enabled);
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/alert-rules/{id:long}", static (long id, AlertRuleRepository rules) =>
        {
            if (rules.ListAll().All(r => r.Id != id))
            {
                return Results.NotFound();
            }

            rules.Delete(id);
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/shares", static (ShareLinkRepository shares) => Results.Ok(ToShares(shares.List())));

        api.MapPost("/shares", static (ShareRequest body, ShareLinkRepository shares, ShareLinkService links, PathAccessPolicy paths) =>
        {
            if (!ShareKind.IsValid(body.Kind) || string.IsNullOrWhiteSpace(body.ResourcePath))
            {
                return Results.BadRequest(new { error = "類型（segment/snapshot/evidence）與資源路徑必填" });
            }

            if (!paths.IsAllowed(body.ResourcePath))
            {
                return Results.Json(new { error = paths.DenyMessage(body.ResourcePath) }, statusCode: StatusCodes.Status403Forbidden);
            }

            try
            {
                var record = links.Create(
                    body.Kind,
                    body.ResourcePath,
                    paths.Roots,
                    DateTime.UtcNow,
                    NullIfBlank(body.Label),
                    null,
                    body.ExpiresAt,
                    body.MaxUses < 0 ? 0 : body.MaxUses);
                return Results.Ok(ToShare(record));
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status403Forbidden);
            }
            catch (FileNotFoundException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/shares/{id:int}/revoke", static (int id, ShareLinkRepository shares, ShareLinkService links) =>
        {
            if (shares.Get(id) is null)
            {
                return Results.NotFound();
            }

            links.Revoke(id);
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/shares/{id:int}", static (int id, ShareLinkRepository shares, ShareLinkService links) =>
        {
            if (shares.Get(id) is null)
            {
                return Results.NotFound();
            }

            links.Delete(id);
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/redactions", static (string? sourceType, long? refId, int? channelId, DateTime? from, DateTime? to, int? limit, RedactionRepository redactions) =>
        {
            var cap = Math.Clamp(limit ?? 200, 1, 500);
            IReadOnlyList<RedactionRegion> rows;
            if (!string.IsNullOrWhiteSpace(sourceType) && refId is not null)
            {
                rows = redactions.QueryBySource(sourceType, refId.Value);
            }
            else if (channelId is int ch)
            {
                rows = redactions.QueryByTime(ch, from ?? DateTime.MinValue, to ?? DateTime.MaxValue);
            }
            else
            {
                rows = redactions.QueryByTimeGlobal(from ?? DateTime.MinValue, to ?? DateTime.MaxValue);
            }

            return Results.Ok(rows.Take(cap).Select(ToRedaction).ToList());
        });

        api.MapPost("/redactions", static (RedactionRequest body, RedactionRepository redactions) =>
        {
            if (body.SourceType != RedactionSources.Clip && body.SourceType != RedactionSources.Snapshot)
            {
                return Results.BadRequest(new { error = "類型須為 clip/snapshot" });
            }

            if (body.Width <= 0 || body.Height <= 0 || body.X < 0 || body.Y < 0)
            {
                return Results.BadRequest(new { error = "遮蔽區域須為正面積" });
            }

            var id = redactions.Add(body.SourceType, body.RefId, body.ChannelId, body.OccurredAtUtc, body.X, body.Y, body.Width, body.Height, body.Filled, DateTime.UtcNow);
            return Results.Ok(new RedactionItem(id, body.SourceType, body.RefId, body.ChannelId, SqliteStore.Iso(body.OccurredAtUtc), body.X, body.Y, body.Width, body.Height, body.Filled, SqliteStore.Iso(DateTime.UtcNow)));
        });

        api.MapDelete("/redactions/{id:long}", static (long id, RedactionRepository redactions) =>
            redactions.Remove(id) ? Results.Ok(new { ok = true }) : Results.NotFound());

        api.MapGet("/replication", static (OffsiteReplicationRepository repo) =>
            Results.Ok(repo.List().Select(j => new ReplicationItem(
                j.Id,
                j.SourcePath,
                j.DestinationPath,
                j.IntervalMinutes,
                j.Enabled,
                j.LastRunUtc is null ? null : SqliteStore.Iso(j.LastRunUtc.Value),
                j.LastResult,
                j.LastError,
                j.ConsecutiveFailures,
                OffsiteReplicationService.IsDue(j, DateTime.UtcNow))).ToList()));

        api.MapGet("/alarm-board/summary", static (AlarmTriageRepository triage) =>
        {
            var s = triage.Summarize(DateTime.UtcNow);
            return Results.Ok(new AlarmBoardSummaryItem(s.Pending, s.Acknowledged, s.Actioned, s.FalseAlarm, s.Overdue));
        });

        api.MapGet("/alarm-board", static (int? take, AlarmTriageRepository triage) =>
            Results.Ok(triage.ListBoard(DateTime.UtcNow, Math.Clamp(take ?? 100, 1, 500)).Select(ToBoard).ToList()));

        api.MapPut("/alarm-board/{eventId:long}/triage", static (long eventId, TriageRequest body, AlarmTriageRepository triage, AlertBroadcastHub hub, AuditLogRepository audit, HttpContext context) =>
        {
            if (!AlarmPriority.IsValid(body.Priority))
            {
                return Results.BadRequest(new { error = "優先序須為 low/normal/high/critical" });
            }

            triage.SetTriage(eventId, body.Priority, body.DueUtc, NullIfBlank(body.Owner), DateTime.UtcNow);
            audit.Record(ActorOf(context), "alarm.triage", AuditCategories.Alarm, "alarm_event", eventId, $"priority={body.Priority} owner={NullIfBlank(body.Owner) ?? "(none)"}");
            hub.Publish(new AlertUpdate("alarm.triage", eventId, null, body.Priority));
            return Results.Ok(new { ok = true });
        });

        api.MapPut("/alarm-board/{eventId:long}/disposition", static (long eventId, DispositionRequest body, AlarmEventRepository events, AlertBroadcastHub hub, AuditLogRepository audit, HttpContext context) =>
        {
            if (!AlarmEventStatus.IsValid(body.Status))
            {
                return Results.BadRequest(new { error = "處置狀態須為 pending/acknowledged/actioned/false_alarm" });
            }

            events.SetDisposition(eventId, body.Status, NullIfBlank(body.AssignedTo), NullIfBlank(body.Note), DateTime.UtcNow);
            audit.Record(ActorOf(context), "alarm.disposition", AuditCategories.Alarm, "alarm_event", eventId, $"status={body.Status}");
            hub.Publish(new AlertUpdate("alarm.disposition", eventId, body.Status, null));
            return Results.Ok(new { ok = true });
        });

        api.MapPut("/alarm-board/{eventId:long}/ack", static (long eventId, InputAck body, AlarmEventRepository events, AlertBroadcastHub hub, AuditLogRepository audit, HttpContext context) =>
        {
            events.Acknowledge(eventId, body.Acknowledged);
            audit.Record(ActorOf(context), "alarm.ack", AuditCategories.Alarm, "alarm_event", eventId, body.Acknowledged ? "acknowledged" : "pending");
            hub.Publish(new AlertUpdate("alarm.ack", eventId, body.Acknowledged ? "acknowledged" : "pending", null));
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/system-metrics", static () => Results.Ok(SystemMetricsService.Capture()));
        api.MapGet("/system-metrics/history", static () => Results.Ok(SystemMetricsService.CaptureHistory()));
        api.MapGet("/system-metrics/disks/history", static () => Results.Ok(SystemMetricsService.CaptureDiskHistory()));

        api.MapPost("/clip/search", static (ClipSearchRequest body, EmbeddingRepository repo, IEmbeddingProvider embedder) =>
        {
            var vector = body is null ? null : ResolveVector(body.Vector, body.Text, embedder);
            if (vector is null || vector.Length == 0)
            {
                return Results.BadRequest();
            }

            // M242：索引與查詢維度不同時，明確回 409 讓呼叫端去重建索引。
            // 靜默回傳空結果會讓人誤以為「沒有相似影片」，實際上是模型換版後索引過期。
            var stored = repo.StoredDimension();
            if (stored is not null && stored != vector.Length)
            {
                return Results.Json(
                    new { error = "查詢向量維度與既有索引不符，需重建索引。", storedDimension = stored, queryDimension = vector.Length },
                    statusCode: StatusCodes.Status409Conflict);
            }

            return Results.Ok(repo.Search(vector, body!.TopK));
        });

        api.MapPost("/clip/index", static (ClipIndexRequest body, EmbeddingRepository repo, IEmbeddingProvider embedder) =>
        {
            var vector = body is null ? null : ResolveVector(body.Vector, body.Text, embedder);
            if (body is null || string.IsNullOrWhiteSpace(body.SourceType) || vector is null || vector.Length == 0)
            {
                return Results.BadRequest();
            }

            repo.Upsert(body.SourceType, body.RefId, body.Label, vector);
            return Results.Ok(new { ok = true });
        });

        api.MapGet("/clip/{sourceType}/{refId:long}", static (string sourceType, long refId, EmbeddingRepository repo) =>
        {
            var vector = repo.ByRef(sourceType, refId);
            return vector is null ? Results.NotFound() : Results.Ok(new { Vector = vector });
        });

        api.MapDelete("/clip/{sourceType}/{refId:long}", static (string sourceType, long refId, EmbeddingRepository repo) =>
            repo.Delete(sourceType, refId) ? Results.Ok(new { ok = true }) : Results.NotFound());

        api.MapPost("/search/fuse", static (FuseRequest body) =>
        {
            if (body is null || body.Items is null || body.Items.Length == 0)
            {
                return Results.BadRequest();
            }

            var items = body.Items.Select(i => new FusionItem(i.Key, i.TextScore, i.VectorScore, i.TextWeight, i.VectorWeight));
            return Results.Ok(RankFusion.Fuse(items));
        });

        // 以圖搜圖（QCV8001 QCJpegSearch 對應功能）：查詢影像的感知雜湊 × 時間範圍，
        // 掃描該頻道的錄影段抽樣比對，回傳相似時刻清單。
        //
        // 同步執行：單日掃描約數十秒（每段一顆 ffmpeg、樣本以管線送回），呼叫端等結果即可。
        // 範圍上限 24 小時——超過的成本是「上千顆行程」，而回有限的資料比正確的 400
        // 更容易被誤讀（操作員會以為「這段時間真的沒有」），所以明確拒絕。
        api.MapPost("/image-search", static (ImageSearchRequest body, FrameSimilarityScanner scanner) =>
        {
            if (body is null || body.ChannelId <= 0)
            {
                return Results.BadRequest(new { error = "channelId is required" });
            }

            var toUtc = body.ToUtc ?? DateTime.UtcNow;
            var fromUtc = body.FromUtc ?? toUtc.AddHours(-24);
            if (toUtc <= fromUtc)
            {
                return Results.BadRequest(new { error = "toUtc must be after fromUtc" });
            }

            if (toUtc - fromUtc > TimeSpan.FromHours(24))
            {
                return Results.BadRequest(new { error = "range too large (max 24h per request)" });
            }

            ulong queryHash;
            try
            {
                queryHash = ResolveImageQueryHash(body);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            var hits = scanner.Scan(new FrameSimilarityQuery(
                body.ChannelId, string.IsNullOrWhiteSpace(body.Stream) ? "main" : body.Stream!, fromUtc, toUtc, queryHash)
            {
                Options = new FrameSimilarityOptions
                {
                    SampleInterval = TimeSpan.FromSeconds(
                        body.IntervalSeconds is > 0 and <= 3600 ? body.IntervalSeconds.Value : 15),
                    MaxHammingDistance = Math.Clamp(body.MaxHammingDistance ?? 10, 0, PerceptualHash.Bits),
                    MaxHits = Math.Clamp(body.MaxHits ?? 200, 1, 1000),
                },
            });

            return Results.Ok(new
            {
                count = hits.Count,
                fromUtc,
                toUtc,
                hits = hits.Select(h => new
                {
                    segmentId = h.SegmentId,
                    occurredAtUtc = h.OccurredAtUtc,
                    distance = h.Distance,
                }),
            });
        });

        api.MapGet("/audio/event/{eventId:long}", static (long eventId, EventAudioRepository audio) =>
        {
            var rec = audio.GetByEvent(eventId);
            return rec is null ? Results.NotFound() : Results.Ok(new AudioItem(rec.EventId, rec.ChannelId, rec.StartedAtUtc, rec.DurationMs, rec.Mime, rec.Sha256));
        });

        api.MapPost("/audio", static (AudioUpsert body, EventAudioRepository audio) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Mime) || body.Bytes is null || body.Bytes.Length == 0)
            {
                return Results.BadRequest();
            }

            audio.Save(body.EventId, body.ChannelId, body.StartedAtUtc ?? DateTime.UtcNow, body.DurationMs, body.Mime, Convert.FromBase64String(body.Bytes));
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/audio/event/{eventId:long}", static (long eventId, EventAudioRepository audio) =>
            audio.Delete(eventId) ? Results.Ok(new { ok = true }) : Results.NotFound());

        api.MapGet("/audio", static (DateTime? from, DateTime? to, EventAudioRepository audio) =>
            Results.Ok(audio.QueryByTime(from?.ToUniversalTime(), to?.ToUniversalTime()).Select(a =>
                new AudioItem(a.EventId, a.ChannelId, a.StartedAtUtc, a.DurationMs, a.Mime, a.Sha256))));

        api.MapGet("/devices", static (DeviceRepository devices) =>
        {
            var list = devices.List();
            return Results.Ok(list.Select(d => new DeviceItem(d.Id, d.Name, d.Ip, d.Port, d.Vendor, d.Enabled)));
        });

        api.MapPost("/devices", static (DeviceUpsert body, DeviceRepository devices) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.Ip))
            {
                return Results.BadRequest();
            }

            var id = devices.Add(body.Name, body.Ip, body.Port, body.Username ?? string.Empty, body.Password ?? string.Empty, body.Vendor ?? string.Empty, body.Actor ?? "system");
            return Results.Ok(new { id });
        });

        api.MapPut("/devices/{id:int}", static (int id, DeviceUpsert body, DeviceRepository devices) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.Ip))
            {
                return Results.BadRequest();
            }

            if (!devices.Update(id, body.Name, body.Ip, body.Port, body.Vendor ?? string.Empty, body.Enabled, body.Actor ?? "system"))
            {
                return Results.NotFound();
            }

            // 只有在請求明確帶入帳密時才覆寫，否則局部更新（例如只改名稱）會把既有憑證清成空值，
            // 導致頻道之後完全無法連線。
            if (!string.IsNullOrEmpty(body.Username) || !string.IsNullOrEmpty(body.Password))
            {
                var current = devices.GetRtspCredentials(id);
                var username = string.IsNullOrEmpty(body.Username) ? current.Username : body.Username;
                var password = string.IsNullOrEmpty(body.Password) ? current.Password : body.Password;
                devices.SetRtspCredentials(id, username, password, body.Actor ?? "system");
            }

            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/devices/{id:int}", static (int id, DeviceRepository devices) =>
        {
            devices.Delete(id);
            return Results.Ok(new { ok = true });
        });

        // §451 門禁×IO×地圖整合 API（設計見 docs/ACCESS-IO-MAP.md §6）。
        MapAccessIoMapEndpoints(api);
    }

    /// <summary>
    /// §451 門禁×IO×地圖整合端點：門↔IO 角色、刷卡觸發器（含乾跑 /test）、地圖關聯線、分區與時間軸。
    /// 只加不刪；所有寫入都寫稽核。
    /// </summary>
    private static void MapAccessIoMapEndpoints(RouteGroupBuilder api)
    {
        // ── 門 ↔ IO 角色（access_door_io_links）──────────────────────────────
        api.MapGet("/access/doors/{doorId:long}/io-links", static (long doorId, AccessDoorRepository doors, AccessDoorIoRepository links) =>
        {
            if (doors.Get(doorId) is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            return Results.Ok(ToDoorIoLinksBody(doorId, links.ListByDoor(doorId)));
        });

        api.MapPut("/access/doors/{doorId:long}/io-links", static (long doorId, AccessDoorIoLinksRequest body, AccessDoorRepository doors, AccessDoorIoRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            if (doors.Get(doorId) is null)
            {
                return Results.NotFound(new { error = "找不到門" });
            }

            var byRole = new Dictionary<string, AccessDoorIoLinkRequest>(StringComparer.Ordinal);
            foreach (var item in body.Links ?? new List<AccessDoorIoLinkRequest>())
            {
                var role = (item.Role ?? string.Empty).Trim().ToLowerInvariant();
                if (!AccessDoorIoRepository.Roles.Contains(role, StringComparer.Ordinal))
                {
                    return Results.BadRequest(new { error = $"未知的門↔IO 角色：{item.Role}" });
                }

                byRole[role] = item;
            }

            try
            {
                foreach (var role in AccessDoorIoRepository.Roles)
                {
                    if (!byRole.TryGetValue(role, out var item)
                        || (item.IoPortId is null && item.IoChannelId is null))
                    {
                        links.Delete(doorId, role);
                        continue;
                    }

                    links.Set(
                        doorId,
                        role,
                        item.IoPortId,
                        item.IoChannelId,
                        item.ActiveLow,
                        item.PulseSeconds,
                        item.Enabled,
                        item.Comment ?? string.Empty);
                }
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            audit.Record(
                ActorOf(context),
                "access.door.io_links",
                AuditCategories.Access,
                "access_door",
                doorId,
                $"roles={byRole.Count}");
            return Results.Ok(ToDoorIoLinksBody(doorId, links.ListByDoor(doorId)));
        });

        // ── 刷卡觸發器（access_io_triggers）────────────────────────────────
        api.MapGet("/access/io-triggers", static (long? doorId, AccessIoTriggerRepository triggers) =>
            Results.Ok(triggers.ListByDoor(doorId).Select(ToIoTriggerBody)));

        api.MapPost("/access/io-triggers", static (AccessIoTriggerRequest body, AccessIoTriggerRepository triggers, AuditLogRepository audit, HttpContext context) =>
        {
            try
            {
                var id = triggers.Add(
                    body.Name,
                    body.DoorId,
                    body.EventType,
                    body.Action,
                    body.IoPortId,
                    body.IoChannelId,
                    body.Direction ?? string.Empty,
                    body.CardMatch ?? string.Empty,
                    body.PulseSeconds,
                    body.DelayMs,
                    body.CooldownSec,
                    body.Enabled,
                    body.Comment ?? string.Empty);
                audit.Record(
                    ActorOf(context),
                    "access.io_trigger.create",
                    AuditCategories.Access,
                    "access_io_trigger",
                    id,
                    $"{body.Name} door={body.DoorId} {body.EventType}->{body.Action} ch={body.IoChannelId}");
                return Results.Created($"/api/access/io-triggers/{id}", ToIoTriggerBody(triggers.Get(id)!));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/access/io-triggers/{id:long}", static (long id, AccessIoTriggerRequest body, AccessIoTriggerRepository triggers, AuditLogRepository audit, HttpContext context) =>
        {
            if (triggers.Get(id) is null)
            {
                return Results.NotFound(new { error = "找不到觸發器" });
            }

            try
            {
                triggers.Update(
                    id,
                    body.Name,
                    body.DoorId,
                    body.EventType,
                    body.Action,
                    body.IoPortId,
                    body.IoChannelId,
                    body.Direction ?? string.Empty,
                    body.CardMatch ?? string.Empty,
                    body.PulseSeconds,
                    body.DelayMs,
                    body.CooldownSec,
                    body.Enabled,
                    body.Comment ?? string.Empty);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            audit.Record(
                ActorOf(context),
                "access.io_trigger.update",
                AuditCategories.Access,
                "access_io_trigger",
                id,
                $"{body.Name} door={body.DoorId} {body.EventType}->{body.Action} ch={body.IoChannelId}");
            return Results.Ok(ToIoTriggerBody(triggers.Get(id)!));
        });

        api.MapDelete("/access/io-triggers/{id:long}", static (long id, AccessIoTriggerRepository triggers, AuditLogRepository audit, HttpContext context) =>
        {
            if (!triggers.Delete(id))
            {
                return Results.NotFound(new { error = "找不到觸發器" });
            }

            audit.Record(ActorOf(context), "access.io_trigger.delete", AuditCategories.Access, "access_io_trigger", id);
            return Results.Ok(new { ok = true });
        });

        // 乾跑匹配（設計 §6）：用 AccessIoTriggerMatcher 算會不會命中、會被哪種原因略過，不真的寫 DO。
        api.MapPost("/access/io-triggers/{id:long}/test", static (long id, AccessIoTriggerTestRequest body, AccessIoTriggerRepository triggers) =>
        {
            var trigger = triggers.Get(id);
            if (trigger is null)
            {
                return Results.NotFound(new { error = "找不到觸發器" });
            }

            var now = DateTime.UtcNow;
            var rule = ToTriggerRule(trigger);
            var doorEvent = new AccessIoDoorEvent(
                body.DoorId ?? trigger.DoorId ?? 0,
                trigger.EventType,
                body.Direction ?? string.Empty,
                body.CardId ?? string.Empty,
                now);
            var skips = new Dictionary<long, AccessIoTriggerSkip>();
            var matcher = new AccessIoTriggerMatcher();
            var scheduled = matcher.Evaluate(doorEvent, new[] { rule }, now, skips);
            var skip = skips.TryGetValue(trigger.Id, out var reason) ? reason.ToString() : AccessIoTriggerSkip.None.ToString();
            return Results.Ok(new
            {
                triggerId = trigger.Id,
                matched = scheduled.Count > 0,
                skip,
                action = trigger.Action,
                ioChannelId = trigger.IoChannelId,
                delayMs = trigger.DelayMs,
                pulseSeconds = trigger.PulseSeconds,
                dryRun = true,
            });
        });

        // ── 地圖關聯線（map_links）────────────────────────────────────────
        api.MapGet("/maps/{mapId:int}/links", static (int mapId, MapRepository maps, MapLinkRepository links) =>
            maps.GetMap(mapId) is null
                ? Results.NotFound(new { error = "找不到地圖" })
                : Results.Ok(links.List(mapId).Select(ToMapLinkBody)));

        api.MapPost("/maps/{mapId:int}/links", static (int mapId, MapLinkRequest body, MapRepository maps, MapLinkRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            if (maps.GetMap(mapId) is null)
            {
                return Results.NotFound(new { error = "找不到地圖" });
            }

            try
            {
                var id = links.Add(
                    mapId,
                    body.SourceKind,
                    body.SourceId,
                    body.TargetKind,
                    body.TargetId,
                    body.LinkType,
                    body.Label ?? string.Empty,
                    body.Enabled);
                audit.Record(
                    ActorOf(context),
                    "map.link.create",
                    AuditCategories.Config,
                    "map_link",
                    id,
                    $"map={mapId} {body.SourceKind}:{body.SourceId}->{body.TargetKind}:{body.TargetId} {body.LinkType}");
                return Results.Created($"/api/maps/{mapId}/links/{id}", ToMapLinkBody(links.Get(id)!));
            }
            catch (SqliteException)
            {
                return Results.Conflict(new { error = "關聯線已存在（同一組節點與類型）" });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapDelete("/maps/{mapId:int}/links/{id:long}", static (int mapId, long id, MapLinkRepository links, AuditLogRepository audit, HttpContext context) =>
        {
            if (links.Get(id) is not { } link || link.MapId != mapId)
            {
                return Results.NotFound(new { error = "找不到關聯線" });
            }

            links.Delete(id);
            audit.Record(ActorOf(context), "map.link.delete", AuditCategories.Config, "map_link", id, $"map={mapId}");
            return Results.Ok(new { ok = true });
        });

        // ── 地圖分區（map_zones）──────────────────────────────────────────
        api.MapGet("/maps/{mapId:int}/zones", static (int mapId, MapRepository maps, MapZoneRepository zones) =>
            maps.GetMap(mapId) is null
                ? Results.NotFound(new { error = "找不到地圖" })
                : Results.Ok(zones.List(mapId).Select(ToMapZoneBody)));

        api.MapPost("/maps/{mapId:int}/zones", static (int mapId, MapZoneRequest body, MapRepository maps, MapZoneRepository zones, AuditLogRepository audit, HttpContext context) =>
        {
            if (maps.GetMap(mapId) is null)
            {
                return Results.NotFound(new { error = "找不到地圖" });
            }

            try
            {
                var id = zones.Add(
                    mapId,
                    body.Name,
                    body.PolygonJson,
                    body.Kind ?? "area",
                    body.Color ?? "#2A5C8A",
                    body.Opacity,
                    body.DoorIdsJson ?? "[]",
                    body.IoPortIdsJson ?? "[]",
                    body.Enabled,
                    body.SortOrder);
                audit.Record(
                    ActorOf(context),
                    "map.zone.create",
                    AuditCategories.Config,
                    "map_zone",
                    id,
                    $"map={mapId} name={body.Name} kind={body.Kind ?? "area"}");
                return Results.Created($"/api/maps/{mapId}/zones/{id}", ToMapZoneBody(zones.Get(id)!));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        api.MapPut("/maps/{mapId:int}/zones/{id:long}", static (int mapId, long id, MapZoneRequest body, MapZoneRepository zones, AuditLogRepository audit, HttpContext context) =>
        {
            if (zones.Get(id) is not { } zone || zone.MapId != mapId)
            {
                return Results.NotFound(new { error = "找不到分區" });
            }

            try
            {
                zones.Update(
                    id,
                    body.Name,
                    body.PolygonJson,
                    body.Kind ?? "area",
                    body.Color ?? "#2A5C8A",
                    body.Opacity,
                    body.DoorIdsJson ?? "[]",
                    body.IoPortIdsJson ?? "[]",
                    body.SortOrder);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            audit.Record(
                ActorOf(context),
                "map.zone.update",
                AuditCategories.Config,
                "map_zone",
                id,
                $"map={mapId} name={body.Name}");
            return Results.Ok(ToMapZoneBody(zones.Get(id)!));
        });

        api.MapDelete("/maps/{mapId:int}/zones/{id:long}", static (int mapId, long id, MapZoneRepository zones, AuditLogRepository audit, HttpContext context) =>
        {
            if (zones.Get(id) is not { } zone || zone.MapId != mapId)
            {
                return Results.NotFound(new { error = "找不到分區" });
            }

            zones.Delete(id);
            audit.Record(ActorOf(context), "map.zone.delete", AuditCategories.Config, "map_zone", id, $"map={mapId}");
            return Results.Ok(new { ok = true });
        });

        // ── 地圖時間軸（door_events ＋ alarm_events 合併）──────────────────
        api.MapGet("/maps/{mapId:int}/timeline", static (int mapId, DateTime? since, int? limit, MapRepository maps, DoorEventRepository doorEvents, AlarmEventRepository alarmEvents, AccessDoorRepository doors, ChannelRepository channels) =>
        {
            if (maps.GetMap(mapId) is null)
            {
                return Results.NotFound(new { error = "找不到地圖" });
            }

            var take = Math.Clamp(limit ?? 50, 1, 200);
            var from = since ?? DateTime.UtcNow.AddDays(-1);
            var now = DateTime.UtcNow;
            var items = new List<MapTimelineItem>();
            foreach (var evt in doorEvents.Query(new DoorEventQuery(FromUtc: from, Limit: take)))
            {
                items.Add(new MapTimelineItem(
                    "door",
                    evt.Id,
                    evt.OccurredAtUtc,
                    evt.DoorId,
                    doors.Get(evt.DoorId)?.Name ?? $"#{evt.DoorId}",
                    evt.Granted ? "granted" : "denied",
                    evt.CardId));
            }

            foreach (var alarm in alarmEvents.ListByRange(null, from, now).Take(take))
            {
                items.Add(new MapTimelineItem(
                    "alarm",
                    alarm.Id,
                    alarm.StartUtc,
                    alarm.ChannelId,
                    channels.Get(alarm.ChannelId)?.Name ?? $"#{alarm.ChannelId}",
                    alarm.EventType,
                    alarm.Detail ?? string.Empty));
            }

            var merged = items
                .OrderByDescending(i => i.AtUtc)
                .ThenByDescending(i => i.Id)
                .Take(take)
                .ToList();
            return Results.Ok(new { mapId, count = merged.Count, items = merged });
        });

        // ── §452 Web 表單選項來源：IO 通道清單與地圖清單 ────────────────────
        api.MapGet("/io/channels", static (IoRepository io) =>
            Results.Ok(io.ListChannels().Select(static c => new IoChannelOptionBody(c.Id, c.DeviceId, c.Direction, c.IoIndex, c.Name, c.Enabled))));

        api.MapGet("/maps", static (MapRepository maps) =>
            Results.Ok(maps.ListMaps().Select(static m => new MapSummaryBody(m.Id, m.Name, m.Type, m.Width, m.Height, m.Enabled, m.SortOrder))));
    }

    private static DoorIoLinksBody ToDoorIoLinksBody(long doorId, IReadOnlyList<AccessDoorIoLink> links) => new(
        doorId,
        links.Select(l => new DoorIoLinkBody(l.Role, l.IoPortId, l.IoChannelId, l.ActiveLow, l.PulseSeconds, l.Enabled, l.Comment)).ToList());

    private static IoTriggerBody ToIoTriggerBody(AccessIoTrigger t) => new(
        t.Id,
        t.Name,
        t.DoorId,
        t.EventType,
        t.Action,
        t.IoPortId,
        t.IoChannelId,
        t.Direction,
        t.CardMatch,
        t.PulseSeconds,
        t.DelayMs,
        t.CooldownSec,
        t.Enabled,
        t.Comment);

    private static AccessIoTriggerRule ToTriggerRule(AccessIoTrigger t) => new(
        t.Id,
        t.Name,
        t.DoorId,
        t.EventType,
        t.Direction,
        t.CardMatch,
        t.Action,
        t.IoPortId,
        t.IoChannelId,
        t.PulseSeconds,
        t.DelayMs,
        t.CooldownSec,
        t.Enabled);

    private static MapLinkBody ToMapLinkBody(MapLink l) => new(
        l.Id, l.MapId, l.SourceKind, l.SourceId, l.TargetKind, l.TargetId, l.LinkType, l.Label, l.Enabled);

    private static MapZoneBody ToMapZoneBody(MapZone z) => new(
        z.Id, z.MapId, z.Name, z.Kind, z.PolygonJson, z.Color, z.Opacity, z.DoorIdsJson, z.IoPortIdsJson, z.Enabled, z.SortOrder);

    public sealed record DoorIoLinkBody(string Role, int? IoPortId, int? IoChannelId, bool ActiveLow, int PulseSeconds, bool Enabled, string Comment);
    public sealed record DoorIoLinksBody(long DoorId, IReadOnlyList<DoorIoLinkBody> Links);
    public sealed record AccessDoorIoLinkRequest(string Role, int? IoPortId = null, int? IoChannelId = null, bool ActiveLow = false, int PulseSeconds = 0, bool Enabled = true, string? Comment = null);
    public sealed record AccessDoorIoLinksRequest(List<AccessDoorIoLinkRequest>? Links);

    public sealed record IoTriggerBody(long Id, string Name, long? DoorId, string EventType, string Action, int? IoPortId, int? IoChannelId, string Direction, string CardMatch, int PulseSeconds, int DelayMs, int CooldownSec, bool Enabled, string Comment);
    public sealed record AccessIoTriggerRequest(string Name, long? DoorId, string EventType, string Action, int? IoPortId = null, int? IoChannelId = null, string? Direction = null, string? CardMatch = null, int PulseSeconds = 0, int DelayMs = 0, int CooldownSec = 0, bool Enabled = true, string? Comment = null);
    public sealed record AccessIoTriggerTestRequest(long? DoorId = null, string? CardId = null, string? Direction = null);

    public sealed record MapLinkBody(long Id, int MapId, string SourceKind, long SourceId, string TargetKind, long TargetId, string LinkType, string Label, bool Enabled);
    public sealed record MapLinkRequest(string SourceKind, long SourceId, string TargetKind, long TargetId, string LinkType, string? Label = null, bool Enabled = true);

    public sealed record MapZoneBody(long Id, int MapId, string Name, string Kind, string PolygonJson, string Color, double Opacity, string DoorIdsJson, string IoPortIdsJson, bool Enabled, int SortOrder);
    public sealed record MapZoneRequest(string Name, string PolygonJson, string? Kind = null, string? Color = null, double Opacity = 0.18, string? DoorIdsJson = null, string? IoPortIdsJson = null, bool Enabled = true, int SortOrder = 0);

    public sealed record MapTimelineItem(string Kind, long Id, DateTime AtUtc, int RefId, string Name, string Status, string Detail);

    public sealed record IoChannelOptionBody(int Id, int DeviceId, string Direction, int IoIndex, string Name, bool Enabled);
    public sealed record MapSummaryBody(int Id, string Name, string Type, int Width, int Height, bool Enabled, int SortOrder);

    private sealed record DeviceItem(int Id, string Name, string Ip, int Port, string Vendor, bool Enabled);
    private sealed record DeviceUpsert(string Name, string Ip, int Port, string? Username, string? Password, string? Vendor, bool Enabled, string? Actor);

    private sealed record ClipSearchRequest(float[]? Vector, string? Text, int TopK = 20);
    private sealed record ClipIndexRequest(string? SourceType, long RefId, string? Label, float[]? Vector, string? Text);

    private sealed record ImageSearchRequest(
        int ChannelId,
        string? Stream = null,
        DateTime? FromUtc = null,
        DateTime? ToUtc = null,
        double? IntervalSeconds = null,
        int? MaxHammingDistance = null,
        int? MaxHits = null,
        string? QueryHashHex = null,
        string? QueryImageBase64 = null);

    /// <summary>
    /// 解析「以圖搜圖」的查詢指紋：優先 16 位 hex 指紋（由呼叫端自行計算、可重複使用）；
    /// 否則解 base64 圖片並以 ffmpeg 抽出與掃描端一致的灰階指紋（暫存檔即用即刪）。
    /// 兩者皆缺或格式壞一律丟例外，由端點轉成 400——靜默回空結果會讓操作員
    /// 以為「這段時間真的沒有」，實際上查詢根本沒送進來。
    /// </summary>
    private static ulong ResolveImageQueryHash(ImageSearchRequest body)
    {
        if (!string.IsNullOrWhiteSpace(body.QueryHashHex))
        {
            return ulong.Parse(
                body.QueryHashHex.Trim(),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(body.QueryImageBase64))
        {
            var bytes = Convert.FromBase64String(body.QueryImageBase64);
            if (bytes.Length is 0 or > 10 * 1024 * 1024)
            {
                throw new InvalidOperationException("queryImageBase64 must be between 1 byte and 10 MiB");
            }

            var temp = Path.Combine(
                Path.GetTempPath(), $"helivms-qimg-{Guid.NewGuid():N}{ImageExtensionOf(bytes)}");
            try
            {
                File.WriteAllBytes(temp, bytes);
                return FrameSimilarityScanner.HashImage(temp);
            }
            finally
            {
                try
                {
                    File.Delete(temp);
                }
                catch (IOException)
                {
                    // 暫存檔刪不掉不影響結果；磁碟清理由系統接手。
                }
            }
        }

        throw new InvalidOperationException("queryHashHex or queryImageBase64 is required");
    }

    private static string ImageExtensionOf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8)
        {
            return ".jpg";
        }

        if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }

        return ".img";
    }

    /// <summary>
    /// 解析要用的向量（§14.1 #8）：優先採用呼叫端帶來的向量；未帶向量但給了文字時，交由
    /// <see cref="IEmbeddingProvider"/> 就地編碼。兩者皆無（或編碼結果為零向量）回 null。
    /// </summary>
    private static float[]? ResolveVector(float[]? vector, string? text, IEmbeddingProvider embedder)
    {
        if (vector is { Length: > 0 })
        {
            return vector;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var embedded = embedder.Embed(text);
        return embedded.Any(static x => x != 0f) ? embedded.ToArray() : null;
    }

    private sealed record FuseRequest(FuseItemBody[] Items);
    private sealed record FuseItemBody(string Key, double TextScore, double? VectorScore, double TextWeight = 1.0, double VectorWeight = 1.0);
    private sealed record SemanticSearchRequest(string? Q, float[]? Vector, DateTime? From, DateTime? To, int? Limit = 20);
    private sealed record AudioItem(long EventId, long ChannelId, DateTime StartedAtUtc, int DurationMs, string Mime, string Sha256);
    private sealed record AudioUpsert(long EventId, long ChannelId, DateTime? StartedAtUtc, int DurationMs, string? Mime, string? Bytes);

    private static AccessAutoClassBody ToAutoClassBody(AccessAutoClass c)
        => new(
            c.Id,
            c.ClassCode,
            c.StartTime,
            c.EndTime,
            c.WeekdayMask,
            AccessAutoClassRules.WeekdayTextZh(c.WeekdayMask),
            AccessAutoClassRules.FormatLine(c.ClassCode, c.StartTime, c.EndTime, c.WeekdayMask, c.Enabled),
            c.Enabled,
            c.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static HealthResponse ToHealthResponse(SystemHealthReport r) => new(
        r.Status,
        r.Database,
        r.Channels,
        r.DatabaseBytes,
        new HealthDiskBody(r.Disk.Name, r.Disk.Format, r.Disk.TotalBytes, r.Disk.FreeBytes, r.Disk.FreePercent),
        new HealthRetentionBody(
            r.Recording.MinFreeBytes,
            r.Recording.RecordingsBytes,
            r.Recording.RecordingsFiles,
            r.Recording.FinalSegments,
            r.Recording.OldestSegmentStartUtc is { } o ? SqliteStore.Iso(o) : null,
            r.Recording.NewestSegmentStartUtc is { } n ? SqliteStore.Iso(n) : null),
        r.RecentErrors.Select(static e => new HealthErrorBody(
            e.Id,
            SqliteStore.Iso(e.OccurredAtUtc),
            e.EventType,
            e.Priority,
            e.Detail)).ToList(),
        SqliteStore.Iso(r.CheckedAtUtc));

    private static AccessFloorPlanBody ToFloorPlanBody(AccessFloorPlan p) => new(
        p.DeviceId,
        p.Elevators.Select(ToElevatorBody).ToList(),
        p.Relays.Select(static r => new AccessFloorRelayBody(r.RelayId, r.Name)).ToList(),
        p.DoorElevators.Select(static d => new AccessDoorElevatorBody(d.DoorId, d.DoorName, d.DoorAddress, d.ElevatorNo)).ToList(),
        p.CardFloorBindings,
        p.Draft is { } d ? ToParameterDraftBody(d) : null);

    private static AccessFloorPlanApplyBody ToFloorPlanApplyBody(AccessFloorPlanApplyResult r) => new(
        r.Status,
        r.FloorCount,
        r.DoorCount,
        ToParameterDraftBody(r.Draft),
        ToDownloadJobDetailBody(r.Job));

    private static AccessElevatorBody ToElevatorBody(AccessElevator e)
        => new(
            e.Id,
            e.ElevatorNo,
            e.Name,
            e.Access,
            e.UploadCode,
            e.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static MaintenanceImportReportBody ToImportReportBody(DoorEventImportReport r)
        => new(r.Total, r.Valid, r.Invalid, r.Duplicates, r.Imported, r.DryRun, r.Errors);

    /// <summary>空字串＝未指定；其餘必須是可解析的時間（一律轉 UTC）。</summary>
    private static bool TryParseOptionalUtc(string? text, out DateTime? utc, out string error)
    {
        utc = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (DateTime.TryParse(
                text.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out var parsed))
        {
            utc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            return true;
        }

        error = "beforeUtc 必須是 ISO 時間（例：2026-01-01T00:00:00Z）。";
        return false;
    }

    private static AccessBlockCardBody ToBlockCardBody(AccessBlockCard b)
        => new(
            b.Id,
            b.StartCard,
            b.EndCard,
            b.Enabled,
            AccessBlockCardRules.CardCount(b.StartCard, b.EndCard),
            b.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static AccessPersonDoorBody ToPersonDoorBody(AccessPersonDoor p)
        => new(
            p.Id,
            p.CardNo,
            p.DoorNo,
            p.Mode,
            p.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static AccessAlarmTimezoneBody ToAlarmTimezoneBody(AccessAlarmTimezone z)
        => new(
            z.Id,
            z.TzNo,
            z.TzData1,
            z.TzData2,
            z.Duration,
            z.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static AccessEmployeeBody ToEmployeeBody(AccessEmployee e)
        => new(
            e.Id,
            e.CardNo,
            e.Password,
            e.EmpId,
            e.Name,
            e.DepartmentId,
            e.DepartmentName,
            e.IssueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            e.EnableDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            e.DisableDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            e.TimeGroupId,
            e.TimeGroupName,
            e.PhotoPath,
            e.EsdMode,
            e.CreatedAtUtc is { } created ? SqliteStore.Iso(created) : null,
            e.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    /// <summary>空字串＝未設定（合法）；null 也視為未設定；其餘必須是 yyyy-MM-dd。</summary>
    private static bool TryParseDate(string? text, out DateOnly? date, out string error)
    {
        date = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            date = parsed;
            return true;
        }

        error = "格式須為 yyyy-MM-dd";
        return false;
    }

    /// <summary>PATCH 用：null＝沿用原值、空字串＝清除、其餘必須是 yyyy-MM-dd。</summary>
    private static bool TryParseDatePatch(string? text, DateOnly? current, out DateOnly? date, out string error)
    {
        error = string.Empty;
        if (text is null)
        {
            date = current;
            return true;
        }

        return TryParseDate(text, out date, out error);
    }

    private static AccessSwitchCardBody ToSwitchCardBody(AccessSwitchCard c)
        => new(
            c.Id,
            c.SwitchTime,
            c.CardMode,
            c.WeekdayMask,
            AccessSwitchCardRules.HasHoliday(c.WeekdayMask),
            AccessSwitchCardRules.WeekdayTextZh(c.WeekdayMask),
            c.Enabled,
            c.UpdatedAtUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static AccessDoorPinsBody ToDoorPinsBody(long doorId, AccessDoorPins p)
        => new(
            doorId,
            p.Pin1,
            p.Pin2,
            p.Pin3,
            p.Pin4,
            p.Pin5,
            p.Pin6,
            p.Pin7,
            p.Pin8,
            p.Count,
            p.UpdatedUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static AccessDoorPins ApplyDoorPinsPatch(AccessDoorPins current, AccessDoorPinsPatch body)
        => current with
        {
            Pin1 = body.Pin1 is null ? current.Pin1 : AccessDoorPins.Normalize(body.Pin1),
            Pin2 = body.Pin2 is null ? current.Pin2 : AccessDoorPins.Normalize(body.Pin2),
            Pin3 = body.Pin3 is null ? current.Pin3 : AccessDoorPins.Normalize(body.Pin3),
            Pin4 = body.Pin4 is null ? current.Pin4 : AccessDoorPins.Normalize(body.Pin4),
            Pin5 = body.Pin5 is null ? current.Pin5 : AccessDoorPins.Normalize(body.Pin5),
            Pin6 = body.Pin6 is null ? current.Pin6 : AccessDoorPins.Normalize(body.Pin6),
            Pin7 = body.Pin7 is null ? current.Pin7 : AccessDoorPins.Normalize(body.Pin7),
            Pin8 = body.Pin8 is null ? current.Pin8 : AccessDoorPins.Normalize(body.Pin8),
        };

    private static AccessReaderParamsBody ToReaderParamsBody(long doorId, AccessReaderParams p)
        => new(
            doorId,
            p.OpenSecCode,
            AccessReaderParams.OpenSecondsFromCode(p.OpenSecCode),
            p.Watch,
            p.WatchSeconds,
            p.Safety,
            p.TrialError,
            p.RepeatCardTime,
            p.Polling,
            p.Support24G,
            p.AntiCollision,
            p.OpCard,
            p.PersonMode,
            p.DuressPerson,
            p.DuressDoor,
            p.NoAutoClear8700,
            p.ErrorSave,
            p.CardSwitchTimezone,
            p.AutoTimeSignal,
            p.SavePushButton,
            p.ShowName,
            p.MultiController,
            p.ConnectMode,
            p.UploadTimeoutMs,
            p.RevTimeoutMs,
            p.CardDigits,
            p.ReaderType,
            p.Channel,
            p.IpPhone,
            p.IpAddress,
            p.CardFormat,
            p.KeypadLock,
            p.CustomMessage,
            p.AntiPassbackClear,
            p.AutoClearHours,
            p.LcdShowEmpId,
            p.AdvancedTimeSignal,
            p.UpdatedUtc is { } updated ? SqliteStore.Iso(updated) : null);

    private static AccessReaderParams ApplyReaderParamsPatch(AccessReaderParams current, AccessReaderParamsPatch body)
        => current with
        {
            OpenSecCode = body.OpenSecCode ?? current.OpenSecCode,
            Watch = body.Watch ?? current.Watch,
            WatchSeconds = body.WatchSeconds ?? current.WatchSeconds,
            Safety = body.Safety ?? current.Safety,
            TrialError = body.TrialError ?? current.TrialError,
            RepeatCardTime = body.RepeatCardTime ?? current.RepeatCardTime,
            Polling = body.Polling ?? current.Polling,
            Support24G = body.Support24G ?? current.Support24G,
            AntiCollision = body.AntiCollision ?? current.AntiCollision,
            OpCard = body.OpCard ?? current.OpCard,
            PersonMode = body.PersonMode ?? current.PersonMode,
            DuressPerson = body.DuressPerson ?? current.DuressPerson,
            DuressDoor = body.DuressDoor ?? current.DuressDoor,
            NoAutoClear8700 = body.NoAutoClear8700 ?? current.NoAutoClear8700,
            ErrorSave = body.ErrorSave ?? current.ErrorSave,
            CardSwitchTimezone = body.CardSwitchTimezone is null ? current.CardSwitchTimezone : NullIfBlank(body.CardSwitchTimezone),
            AutoTimeSignal = body.AutoTimeSignal ?? current.AutoTimeSignal,
            SavePushButton = body.SavePushButton ?? current.SavePushButton,
            ShowName = body.ShowName ?? current.ShowName,
            MultiController = body.MultiController ?? current.MultiController,
            ConnectMode = body.ConnectMode ?? current.ConnectMode,
            UploadTimeoutMs = body.UploadTimeoutMs ?? current.UploadTimeoutMs,
            RevTimeoutMs = body.RevTimeoutMs ?? current.RevTimeoutMs,
            CardDigits = body.CardDigits ?? current.CardDigits,
            ReaderType = body.ReaderType is null ? current.ReaderType : NullIfBlank(body.ReaderType),
            Channel = body.Channel ?? current.Channel,
            IpPhone = body.IpPhone is null ? current.IpPhone : NullIfBlank(body.IpPhone),
            IpAddress = body.IpAddress is null ? current.IpAddress : NullIfBlank(body.IpAddress),
            CardFormat = body.CardFormat is null ? current.CardFormat : NullIfBlank(body.CardFormat),
            KeypadLock = body.KeypadLock ?? current.KeypadLock,
            CustomMessage = body.CustomMessage ?? current.CustomMessage,
            AntiPassbackClear = body.AntiPassbackClear ?? current.AntiPassbackClear,
            AutoClearHours = body.AutoClearHours ?? current.AutoClearHours,
            LcdShowEmpId = body.LcdShowEmpId ?? current.LcdShowEmpId,
            AdvancedTimeSignal = body.AdvancedTimeSignal ?? current.AdvancedTimeSignal,
        };

    private sealed record InputAck(bool Acknowledged);

    /// <summary>剩餘可錄時間的狀態字串（客戶端據此決定顯示數字或「—」）。</summary>
    private static string CapacityStateName(RecordingCapacityEstimate estimate) => estimate.State switch
    {
        RecordingCapacityState.AtReserve => "at_reserve",
        RecordingCapacityState.Unknown => "unknown",
        _ => "known",
    };

    /// <summary>開門剩餘秒數（§178）：無條件進位，已復歸回 0。</summary>
    private static int RemainingSeconds(AccessDoorOpening opening, DateTime nowUtc)
        => (int)Math.Ceiling(Math.Max(0, (opening.ReleaseUtc - nowUtc).TotalSeconds));

    private static AlarmBoardItem ToBoard(AlarmBoardRow r) =>
        new(r.EventId, r.ChannelId, r.EventType, SqliteStore.Iso(r.StartUtc), r.Status, r.Priority,
            r.DueUtc is null ? null : SqliteStore.Iso(r.DueUtc.Value), r.Owner, r.AssignedTo, r.IsOverdue);

    private static RedactionItem ToRedaction(RedactionRegion r) =>
        new(r.Id, r.SourceType, r.RefId, r.ChannelId, SqliteStore.Iso(r.OccurredAtUtc), r.X, r.Y, r.Width, r.Height, r.Filled, SqliteStore.Iso(r.CreatedAtUtc));

    /// <summary>本 Web API 的版本（與桌面 App 同一條 Directory.Build.props 版本；M295）。</summary>
    private static string ApiVersion() =>
        typeof(ApiEndpoints).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>把 <see cref="CentralNode"/> 轉成不含金鑰的 API 檢視（M295）。</summary>
    private static CentralNodeStatusResponse ToCentralNodeStatus(CentralNode n) =>
        new(
            n.Id,
            n.Name,
            n.BaseUrl,
            n.Enabled,
            n.NodeId,
            n.Version,
            n.Channels,
            n.Online,
            n.LastSeenUtc is null ? null : SqliteStore.Iso(n.LastSeenUtc.Value),
            n.LastError);

    private static IReadOnlyList<ShareItem> ToShares(IReadOnlyList<ShareLinkRecord> records) => records.Select(ToShare).ToList();

    private static ShareItem ToShare(ShareLinkRecord s)
    {
        var expired = DateTime.TryParse(s.ExpiresAt, out var expires) && expires <= DateTime.UtcNow;
        return new(s.Id, s.Token, s.Kind, s.ResourcePath, s.Label, s.CreatedBy, s.ExpiresAt, s.MaxUses, s.UseCount, s.Revoked,
            !s.Revoked && !expired && (s.MaxUses <= 0 || s.UseCount < s.MaxUses));
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static AlertRuleItem ToRule(AlertRule r) =>
        new(r.Id, r.Name, r.EventType, r.ChannelId, r.Keyword, r.Channels, r.Enabled, r.MatchEventTypes, r.FrameMinutes, r.MinEventsInWindow);

    private static IReadOnlyList<LegalHoldItem> ToHolds(IReadOnlyList<LegalHoldRecord> records) =>
        records
            .Select(h => new LegalHoldItem(
                h.Id,
                h.ChannelId,
                SqliteStore.Iso(h.FromUtc),
                SqliteStore.Iso(h.ToUtc),
                h.Reason,
                h.CreatedBy,
                SqliteStore.Iso(h.CreatedAtUtc),
                h.RevokedAtUtc is null ? null : SqliteStore.Iso(h.RevokedAtUtc.Value),
                h.RevokedBy,
                h.RevokedReason,
                h.RevokedAtUtc is null))
            .ToList();

    private static IReadOnlyList<AccountListItem> Accounts(UserRepository users)
    {
        var now = DateTime.UtcNow;
        return users.ListUsers()
            .Select(u => new AccountListItem(
                u.Id,
                u.Username,
                u.Role,
                u.DisplayName,
                u.Enabled,
                u.LockedUntil is { Length: > 0 } lu && SqliteStore.FromIso(lu) > now))
            .ToList();
    }

    private static async Task HandleAudit(
        HttpContext context,
        AuditLogRepository audit,
        string? category,
        string? actor,
        string? action,
        DateTime? from,
        DateTime? to,
        int? limit)
    {
        var query = new AuditLogQuery
        {
            Category = category,
            Actor = actor,
            Action = action,
            FromUtc = from,
            ToUtc = to,
            Limit = Math.Clamp(limit ?? 100, 1, 500),
            Offset = 0,
        };
        if (from is { } f && to is { } t && f >= t)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "from 必須早於 to" });
            return;
        }

        var items = audit.List(query);
        await context.Response.WriteAsJsonAsync(new Paged<AuditLogEntry>(items, items.Count));
    }

    /// <summary>進出報表查詢區間（§179）：from／to 轉 UTC、檢查順序與 92 天上限、算本地位移。</summary>
    private static (DateTime FromUtc, DateTime ToUtc, TimeSpan Offset, string? Error) ResolveAttendanceRange(
        DateTime? from,
        DateTime? to,
        int? utcOffsetMinutes)
    {
        var now = DateTime.UtcNow;
        var toUtc = (to ?? now.Date.AddDays(1)).ToUniversalTime();
        var fromUtc = (from ?? now.Date.AddDays(-6)).ToUniversalTime();
        if (fromUtc >= toUtc)
        {
            return (fromUtc, toUtc, default, "from 必須早於 to");
        }

        if ((toUtc - fromUtc).TotalDays > AccessAttendancePolicy.MaxRangeDays)
        {
            return (fromUtc, toUtc, default, $"查詢區間不可超過 {AccessAttendancePolicy.MaxRangeDays} 天");
        }

        var offset = utcOffsetMinutes is { } minutes
            ? TimeSpan.FromMinutes(Math.Clamp(minutes, -14 * 60, 14 * 60))
            : TimeZoneInfo.Local.GetUtcOffset(now);
        return (fromUtc, toUtc, offset, null);
    }

    private static string SnapshotDirOf(SqliteStore store)
        => Path.Combine(
            Path.GetDirectoryName(store.DatabasePath) ?? Path.GetTempPath(),
            Path.GetFileNameWithoutExtension(store.DatabasePath) + "-snapshots");

    private static AccessAnomalyScheduleStatusBody AnomalyScheduleStatusOf(SettingsRepository settings)
    {
        var schedule = AccessAnomalySchedulePolicy.ReadSettings(settings);
        return new AccessAnomalyScheduleStatusBody(
            schedule.Enabled,
            schedule.IntervalHours,
            schedule.Days,
            schedule.NotifyThreshold,
            AccessAnomalySchedulePolicy.ReadLastRunUtc(settings) is { } last ? SqliteStore.Iso(last) : null,
            AccessAnomalySchedulePolicy.ReadLastCount(settings));
    }

    private static AccessAnomalyReportBody ToAnomalyReportBody(AccessAnomalyReport report)
        => new(
            SqliteStore.Iso(report.FromUtc),
            SqliteStore.Iso(report.ToUtc),
            report.Options.Days,
            report.Findings.Count,
            report.Findings.Select(static f => new AccessAnomalyFindingBody(
                f.Kind,
                AccessAnomalyRules.KindLabel(f.Kind),
                f.CardId,
                f.DoorId,
                f.DoorName,
                SqliteStore.Iso(f.FirstAtUtc),
                SqliteStore.Iso(f.LastAtUtc),
                f.Count,
                f.Detail)).ToList());

    private static AccessConfigAutoBackupStatusBody AutoBackupStatusOf(SqliteStore store, SettingsRepository settings)
    {
        var auto = AccessConfigAutoBackupPolicy.ReadSettings(settings);
        var snapshots = new AccessConfigSnapshotStore(SnapshotDirOf(store)).List().Count;
        return new AccessConfigAutoBackupStatusBody(
            auto.Enabled,
            auto.IntervalHours,
            auto.DailyTime,
            auto.KeepCount,
            AccessConfigAutoBackupPolicy.ReadLastRunUtc(settings) is { } last ? SqliteStore.Iso(last) : null,
            AccessConfigAutoBackupPolicy.ReadLastFile(settings),
            snapshots,
            auto.NotifyAfterFailures,
            AccessConfigAutoBackupPolicy.ReadFailCount(settings),
            auto.KeepDays);
    }

    private static AccessConfigBackupImportBody ToBackupImportBody(AccessConfigBackupImportReport report, string? snapshot)
        => new(
            report.DryRun,
            report.Version,
            report.TotalRows,
            report.ImportedRows,
            report.Ok,
            report.Tables.Select(static t => new AccessConfigBackupTableBody(t.Table, t.Rows)).ToList(),
            report.Errors.ToList(),
            report.Mode,
            report.SkippedRows,
            snapshot);

    private static async Task HandleAccessInquiryCsv(
        HttpContext context,
        AccessEventInquiryRepository inquiry,
        long? departmentId,
        string? employee,
        string? empId,
        string? cardNo,
        DateTime? from,
        DateTime? to,
        long? deviceId,
        long? doorId,
        bool? granted,
        string? direction,
        int? limit)
    {
        if (limit is { } requested && (requested < 1 || requested > AccessEventInquiryRepository.MaxLimit))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = $"limit 必須在 1–{AccessEventInquiryRepository.MaxLimit} 之間。" });
            return;
        }

        AccessInquiryResult result;
        try
        {
            result = inquiry.Search(new AccessInquiryQuery(
                departmentId,
                employee,
                empId,
                cardNo,
                from ?? DateTime.UtcNow.AddDays(-7),
                to,
                deviceId,
                doorId,
                granted,
                direction,
                limit ?? AccessEventInquiryRepository.MaxLimit));
        }
        catch (ArgumentException ex)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = ex.Message });
            return;
        }

        context.Response.ContentType = "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = $"attachment; filename=access-inquiry-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
        await context.Response.WriteAsync(AccessInquiryCsv.Render(result.Rows));
    }

    private static async Task HandleAccessReportCsv(
        HttpContext context,
        AccessEventInquiryRepository inquiry,
        DateTime? from,
        DateTime? to,
        string? cols)
    {
        if (!AccessReportColumns.TryParse(cols, out var columns))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "cols 含有不認識的欄位（合法：time,cardNo,result,reason,door,device,empId,employee,department）。" });
            return;
        }

        var result = inquiry.SearchReport(new AccessInquiryQuery(
            FromUtc: from ?? DateTime.UtcNow.AddDays(-7),
            ToUtc: to,
            Limit: AccessEventInquiryRepository.ReportMaxLimit));
        context.Response.ContentType = "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = $"attachment; filename=access-report-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
        await context.Response.WriteAsync(AccessReportCsv.Render(result.Rows, columns));
    }

    private static async Task HandleAttendanceCsv(
        HttpContext context,
        DoorEventRepository events,
        DateTime? from,
        DateTime? to,
        int? utcOffsetMinutes,
        string? part)
    {
        var (fromUtc, toUtc, offset, error) = ResolveAttendanceRange(from, to, utcOffsetMinutes);
        if (error is not null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error });
            return;
        }

        var normalized = string.IsNullOrWhiteSpace(part) ? "all" : part.Trim().ToLowerInvariant();
        if (normalized is not ("all" or "days" or "cards"))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "part 必須是 all、days 或 cards" });
            return;
        }

        var rows = events.Query(new DoorEventQuery(FromUtc: fromUtc, ToUtc: toUtc, Limit: 50_000));
        var days = AccessAttendancePolicy.Build(rows, offset);
        var cards = AccessAttendancePolicy.BuildCardSummary(days);
        context.Response.ContentType = "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = $"attachment; filename=access-attendance-{normalized}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
        await context.Response.WriteAsync(AccessAttendanceCsv.Render(days, cards, normalized));
    }

    private static async Task HandleAuditExport(
        HttpContext context,
        AuditLogRepository audit,
        string? category,
        string? actor,
        string? action,
        DateTime? from,
        DateTime? to)
    {
        if (from is { } f && to is { } t && f >= t)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "from 必須早於 to" });
            return;
        }

        var rows = audit.List(new AuditLogQuery
        {
            Category = category,
            Actor = actor,
            Action = action,
            FromUtc = from,
            ToUtc = to,
        });

        context.Response.ContentType = "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = $"attachment; filename=audit-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        await context.Response.Body.WriteAsync(Encoding.UTF8.GetPreamble());
        await context.Response.WriteAsync(AuditLogCsv.Render(rows));
    }

    private static async Task HandleDailyReport(
        HttpContext context,
        ReportRepository reports,
        DateTime? from,
        DateTime? to)
    {
        var fromUtc = from ?? DateTime.UtcNow.Date;
        var toUtc = to ?? DateTime.UtcNow.Date.AddDays(1);
        if (fromUtc >= toUtc)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "from 必須早於 to" });
            return;
        }

        var response = new DailyReportResponse(
            reports.ListRecordingSummary(fromUtc, toUtc),
            reports.ListCapacityTrend(fromUtc, toUtc),
            reports.GetDisconnectCount(fromUtc, toUtc),
            reports.ListAiEventSummary(fromUtc, toUtc));
        await context.Response.WriteAsJsonAsync(response);
    }

    /// <summary>Turns repository guard exceptions into clean 400 responses.</summary>
    public static async Task ErrorFilter(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Playback timeline for a channel day window (M119, section 14.3 playback REST):
    /// normalized recording bars, event markers and gap stats for the SPA timeline band.
    /// </summary>
    /// <summary>
    /// Raw segment ledger for a stream/time window (M120, section 14.3 playback REST):
    /// lets the SPA build playback/HLS-style URLs straight from recorded files.
    /// </summary>
    /// <remarks>
    /// M239：<c>file_path</c> 是主機上的絕對路徑，遠程端沒有任何用途（主控台不會顯示它），
    /// 只會洩漏資料目錄配置，所以回應刻意不帶這個欄位——要取影片請走
    /// <c>/api/stream/segment/{id}/…</c>，由伺服器自己用索引裡的路徑讀檔。
    /// </remarks>
    private static async Task HandleRecordingSegments(
        HttpContext context,
        SegmentRepository segments,
        SegmentIndexReconciler reconciler,
        int channelId,
        string stream,
        DateTime from,
        DateTime to)
    {
        var fromUtc = Utc(from);
        var toUtc = Utc(to);
        if (toUtc <= fromUtc)
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "時段上限不可早於下限");
            return;
        }

        // 上限與播放清單一致。分段長度可設定（`RecordingSegmentPolicy`，預設 60 秒、最短 5 秒），
        // 24 小時最短會到 17,280 筆、預設值 1,440 筆；沒有這個上限時一個「查最近一個月」
        // 的請求會撈出數十萬筆，整包序列化成 JSON 會吃掉幾百 MB——遠端主控台一個查詢就能讓
        // 服務記憶體暴增，而且使用者其實只會用到最後幾筆。
        if (toUtc - fromUtc > MaxPlaylistWindow)
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "單次查詢區段最多 24 小時，請縮小時段");
            return;
        }

        // 查詢時對帳（與桌面回放同一條路徑，見 SegmentIndexReconciler）：使用者把錄影磁碟上的
        // 檔案刪掉之後，索引不會自己知道；不清單先驗一次，遠端主控台就會一直列出「有錄影」的時段，
        // 點下去才 404。每次查詢多幾千次 stat，遠小於回應體積本身；被標成 missing 的段之後
        // 連 stat 都不會再做（狀態已不是 final）。
        //
        // 可播的段一律經 IPlaybackSource（2-1e）：HlsPlaybackSource 做 final 過濾與查閱時對帳，
        // 端點不再自己問索引——遠端與桌面的「哪些段能播」是同一份口徑。帳本要看
        // SizeBytes／Sha256／Format，所以走轉接器的 ListRecordsAsync（與 ListAsync 同一份查詢與對帳）。
        var items = await new HlsPlaybackSource(segments, reconciler).ListRecordsAsync(
            new PlaybackRangeRequest(channelId, stream, fromUtc, toUtc),
            context.RequestAborted);
        var publicItems = items.Select(static s => new SegmentListItem(
            s.Id, s.ChannelId, s.Stream, s.StartUtc, s.EndUtc, s.SizeBytes, s.DurationSec, s.Format, s.Status, s.Sha256)).ToArray();
        await context.Response.WriteAsJsonAsync(new Paged<SegmentListItem>(publicItems, publicItems.Length));
    }

    /// <summary>跨機回放代理：向子節點取播放清單並改寫片段網址（§14.1 #10，M301）。</summary>
    private static async Task HandleCentralPlaylist(
        HttpContext context,
        CentralNodeRepository repo,
        ICentralNodeClient client,
        long nodeId,
        int channelId,
        string? stream,
        DateTime from,
        DateTime to,
        CancellationToken cancellation)
    {
        var node = repo.List().FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
        {
            await WriteError(context, StatusCodes.Status404NotFound, "找不到節點");
            return;
        }

        if (channelId <= 0 || string.IsNullOrWhiteSpace(stream))
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "頻道與串流必填");
            return;
        }

        var fromUtc = Utc(from);
        var toUtc = Utc(to);
        if (toUtc <= fromUtc)
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "時段上限不可早於下限");
            return;
        }

        if (toUtc - fromUtc > MaxPlaylistWindow)
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "單次播放清單最多 24 小時，請縮小時段");
            return;
        }

        var path = $"api/stream/{channelId}/playlist.m3u8?stream={Uri.EscapeDataString(stream)}"
            + $"&from={Uri.EscapeDataString(fromUtc.ToString("O"))}&to={Uri.EscapeDataString(toUtc.ToString("O"))}";

        var resource = await FetchFromChild(context, client, node, path, cancellation).ConfigureAwait(false);
        if (resource is null)
        {
            return;
        }

        if (resource.StatusCode != StatusCodes.Status200OK)
        {
            await WriteChildFailure(context, resource);
            return;
        }

        context.Response.ContentType = HlsPlaylist.ContentType;
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(
            CentralPlayback.Rewrite(Encoding.UTF8.GetString(resource.Body), nodeId), cancellation);
    }

    /// <summary>跨機回放代理：轉發子節點的初始化段（§14.1 #10，M301）。</summary>
    private static Task HandleCentralSegmentInit(
        HttpContext context,
        CentralNodeRepository repo,
        ICentralNodeClient client,
        long nodeId,
        long segmentId,
        CancellationToken cancellation) =>
        ProxyCentralSegment(context, repo, client, nodeId, segmentId, init: true, cancellation);

    /// <summary>跨機回放代理：轉發子節點的媒體段（§14.1 #10，M301）。</summary>
    private static Task HandleCentralSegmentMedia(
        HttpContext context,
        CentralNodeRepository repo,
        ICentralNodeClient client,
        long nodeId,
        long segmentId,
        CancellationToken cancellation) =>
        ProxyCentralSegment(context, repo, client, nodeId, segmentId, init: false, cancellation);

    private static async Task ProxyCentralSegment(
        HttpContext context,
        CentralNodeRepository repo,
        ICentralNodeClient client,
        long nodeId,
        long segmentId,
        bool init,
        CancellationToken cancellation)
    {
        var node = repo.List().FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
        {
            await WriteError(context, StatusCodes.Status404NotFound, "找不到節點");
            return;
        }

        var leaf = init ? "init.mp4" : "media.m4s";
        var resource = await FetchFromChild(
            context, client, node, $"api/stream/segment/{segmentId}/{leaf}", cancellation).ConfigureAwait(false);
        if (resource is null)
        {
            return;
        }

        if (resource.StatusCode != StatusCodes.Status200OK)
        {
            await WriteChildFailure(context, resource);
            return;
        }

        context.Response.ContentType = init ? HlsPlaylist.InitContentType : HlsPlaylist.MediaContentType;
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.Body.WriteAsync(resource.Body, cancellation);
    }

    /// <summary>代理由子節點取資源；連線層失敗一律轉 502，讓上層錯誤與子節點狀態碼分開。</summary>
    private static async Task<CentralNodeResource?> FetchFromChild(
        HttpContext context,
        ICentralNodeClient client,
        CentralNode node,
        string relativePath,
        CancellationToken cancellation)
    {
        if (string.IsNullOrWhiteSpace(node.BaseUrl))
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "節點尚未設定位址");
            return null;
        }

        try
        {
            return await client
                .FetchResourceAsync(node.BaseUrl, node.ApiKey, relativePath, cancellation)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 使用者取消（關掉播放器）不是子節點壞掉，不該記成 502。
            throw;
        }
        catch (Exception)
        {
            await WriteError(context, StatusCodes.Status502BadGateway, "無法連線子節點");
            return null;
        }
    }

    /// <summary>子節點非 200 時轉譯：404 原樣傳（此時段沒錄影），其餘視為上游錯誤回 502。</summary>
    private static Task WriteChildFailure(HttpContext context, CentralNodeResource resource) =>
        resource.StatusCode == StatusCodes.Status404NotFound
            ? WriteError(context, StatusCodes.Status404NotFound, "子節點此時段沒有錄影")
            : WriteError(context, StatusCodes.Status502BadGateway, $"子節點回應 {resource.StatusCode}");

    /// <summary>HLS VOD 播放清單（§14.3 串流 P0）：遠程回放的唯一入口。</summary>
    private static async Task HandleStreamPlaylist(
        HttpContext context,
        SegmentRepository segments,
        SegmentIndexReconciler reconciler,
        int channelId,
        string stream,
        DateTime from,
        DateTime to)
    {
        var fromUtc = Utc(from);
        var toUtc = Utc(to);
        if (toUtc <= fromUtc)
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "時段上限不可早於下限");
            return;
        }

        if (toUtc - fromUtc > MaxPlaylistWindow)
        {
            await WriteError(context, StatusCodes.Status400BadRequest, "單次播放清單最多 24 小時，請縮小時段");
            return;
        }

        // 只把真的還在磁碟上的 final 段寫進清單：tmp（正在寫）、corrupt、missing 一旦出現在
        // #EXTINF 序列裡，播放器會在該片請求 init/media 時吃 404 而整段卡住——清單說有、
        // 播放卻停在中間，比整段沒有錄影更難判斷。查閱時對帳同時修正索引（同上）。
        // 列段走 IPlaybackSource（2-1e）：HlsPlaybackSource 已含 final 過濾與查閱時對帳。
        var items = await new HlsPlaybackSource(segments, reconciler).ListAsync(
            new PlaybackRangeRequest(channelId, stream, fromUtc, toUtc),
            context.RequestAborted);
        if (items.Count == 0)
        {
            await WriteError(context, StatusCodes.Status404NotFound, "此時段沒有錄影");
            return;
        }

        context.Response.ContentType = HlsPlaylist.ContentType;
        context.Response.Headers.CacheControl = "private, no-cache";
        await context.Response.WriteAsync(HlsPlaylist.BuildFromSource(items));
    }

    /// <summary>EXT-X-MAP 初始化段（ftyp＋moov）。</summary>
    private static async Task HandleSegmentInit(
        HttpContext context,
        SegmentRepository segments,
        SegmentIndexReconciler reconciler,
        RecordedSegmentPolicy policy,
        long id)
    {
        if (!TryResolveSegment(context, segments, reconciler, policy, id, out var segment, out var failure))
        {
            await failure!();
            return;
        }

        var bytes = await ReadPrefixAsync(segment!.FilePath, InitPrefixBytes);
        context.Response.ContentType = HlsPlaylist.InitContentType;
        context.Response.Headers.CacheControl = "private, no-cache";
        await context.Response.Body.WriteAsync(bytes.AsMemory(0, Fmp4Splitter.Split(bytes).InitLength));
    }

    /// <summary>EXTINF 媒體段（moof/mdat）；HLS 的 seek 是片段層級，不需要片段內的 byte range。</summary>
    private static async Task HandleSegmentMedia(
        HttpContext context,
        SegmentRepository segments,
        SegmentIndexReconciler reconciler,
        RecordedSegmentPolicy policy,
        long id)
    {
        if (!TryResolveSegment(context, segments, reconciler, policy, id, out var segment, out var failure))
        {
            await failure!();
            return;
        }

        var parts = Fmp4Splitter.Split(await ReadPrefixAsync(segment!.FilePath, InitPrefixBytes));
        var info = new FileInfo(segment.FilePath);
        if (info.Length <= parts.InitLength)
        {
            await WriteError(context, StatusCodes.Status404NotFound, "錄影分段沒有媒體內容");
            return;
        }

        context.Response.ContentType = HlsPlaylist.MediaContentType;
        context.Response.Headers.CacheControl = "private, no-cache";
        await using var stream = info.OpenRead();
        stream.Seek(parts.InitLength, SeekOrigin.Begin);
        await stream.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    /// <summary>
    /// 分段解析的共同防線：必須是已完成的區段、路徑必須在錄影根目錄內、檔案必須還在。
    /// 呼叫端只給編號，路徑一律取自索引。
    ///
    /// <para>
    /// 檔案不在時一併就地對帳（<see cref="SegmentIndexReconciler.VerifyExisting"/>）：回 404 的同時把
    /// 這一筆標成 missing，下一個播放清單／時間軸請求就不會再列出這個幽靈段。清單端點本身已會對帳，
    /// 但單段端點只憑編號查，是唯一還能從索引撈到幽靈段的路徑；不在這裡修正，索引就得等到每小時的
    /// 背景對帳——期間瀏覽器若已取得含該段的舊清單，會反覆 404 而畫面看似壞掉。
    /// 走 <c>VerifyExisting</c> 而不是裸 <see cref="File.Exists(string)"/> 是為了沿用它的安全閥：
    /// 磁碟未就緒（D: 未掛載）時判定為「無法判定」，不會把整顆硬碟的段誤標成 missing。
    /// </para>
    /// </summary>
    private static bool TryResolveSegment(
        HttpContext context,
        SegmentRepository segments,
        SegmentIndexReconciler reconciler,
        RecordedSegmentPolicy policy,
        long id,
        out SegmentRecord? segment,
        out Func<Task>? failure)
    {
        segment = segments.Get(id);
        if (segment is null || segment.Status != SegmentStatus.Final)
        {
            failure = () => WriteError(context, StatusCodes.Status404NotFound, "找不到該錄影分段");
            return false;
        }

        if (!policy.IsRecordedSegmentPath(segment.FilePath))
        {
            var path = segment.FilePath;
            failure = () => WriteError(context, StatusCodes.Status403Forbidden, policy.DenyMessage(path));
            return false;
        }

        // 就地對帳：把這一筆標成 missing，下一個清單／時間軸請求就不再列出它。VerifyExisting 內建
        // 磁碟未就緒的安全閥（此時算「無法判定」，索引原封不動），所以不會因 D: 掉線而誤標整顆硬碟。
        // 標記與「能不能開檔」分開判定：即使磁碟未就緒（VerifyExisting 保留原狀），這裡仍要老實回
        // 404，否則會往下走到 ReadPrefixAsync 而在開啟檔案時丟出 FileNotFoundException 變成 500。
        _ = reconciler.VerifyExisting([segment]);
        if (!File.Exists(segment.FilePath))
        {
            failure = () => WriteError(context, StatusCodes.Status404NotFound, "錄影檔已不存在");
            return false;
        }

        failure = null;
        return true;
    }

    private static async Task<byte[]> ReadPrefixAsync(string path, int maxBytes)
    {
        var length = (int)Math.Min(new FileInfo(path).Length, maxBytes);
        var buffer = new byte[length];
        await using var stream = File.OpenRead(path);
        await stream.ReadExactlyAsync(buffer);
        return buffer;
    }

    private static async Task WriteError(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(new { error = message });
    }

    private static async Task HandleRecordingTimeline(
        HttpContext context,
        SegmentRepository segments,
        SegmentIndexReconciler reconciler,
        AlarmEventRepository events,
        int channelId,
        string stream,
        DateTime day)
    {
        var dayStart = Utc(day);
        var dayEnd = dayStart.AddSeconds(PlaybackTimeline.DaySeconds);

        // 時間軸欄位＝「點得下去看得到畫面」，口徑必須與播放清單一致：列段走同一個轉接器
        // （2-1e：HlsPlaybackSource 已含對帳與 final 過濾），否則已刪掉的錄影在時間軸上
        // 仍是一整條藍 bar，點下去卻沒有片可播。時間軸需要 EndUtc，所以走 ListRecordsAsync。
        var segs = await new HlsPlaybackSource(segments, reconciler).ListRecordsAsync(
            new PlaybackRangeRequest(channelId, stream, dayStart, dayEnd),
            context.RequestAborted);
        var evs = events.ListByRange(channelId, dayStart, dayEnd);
        var timeline = PlaybackTimelineBuilder.Build(segs, evs, dayStart);
        await context.Response.WriteAsJsonAsync(timeline);
    }

    private static async Task HandleSmartwallBoard(
        HttpContext context,
        AlarmEventRepository events,
        AlarmTriageRepository triage)
    {
        var now = DateTime.UtcNow;
        var boardEvents = new List<SmartwallBoardEvent>();
        foreach (var e in events.ListByRange(null, now - SmartwallTimings.MosaicKeepLast, now))
        {
            boardEvents.Add(new SmartwallBoardEvent(
                e.ChannelId,
                e.EventType,
                triage.Get(e.Id)?.Priority ?? "normal",
                e.StartUtc,
                0));
        }

        await context.Response.WriteAsJsonAsync(SmartwallAlertBoard.Snapshot(boardEvents, now, 64));
    }

    private static async Task HandlePos(
        HttpContext context,
        POSEventRepository pos,
        int? deviceId,
        DateTime? from,
        DateTime? to,
        int? limit)
    {
        if (from is null || to is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "from/to are required" });
            return;
        }

        var items = pos.Query(deviceId, Utc(from.Value), Utc(to.Value), Math.Clamp(limit ?? 200, 1, 1000));
        await context.Response.WriteAsJsonAsync(new Paged<POSEvent>(items, items.Count));
    }

    /// <summary>
    /// 匯入單筆 POS 交易（M93／§14.7 #8）。以 <see cref="POSEventRepository.InsertDedupe"/>
    /// 在 <see cref="ReconWindow"/> 內去重：重複交易回既有 Id 且 <c>Inserted=false</c>。
    /// 收銀機重送不應產生重複交易，否則對帳（recon）會多報 Unmatched／Duplicates。
    /// </summary>
    private static async Task HandlePosIngest(HttpContext context, POSEventRepository pos, PosEventRequest body)
    {
        if (body.DeviceId <= 0 ||
            string.IsNullOrWhiteSpace(body.RegisterId) ||
            string.IsNullOrWhiteSpace(body.TransactionNo))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "deviceId > 0, registerId and transactionNo are required" });
            return;
        }

        var (id, inserted) = pos.InsertDedupe(
            body.DeviceId,
            body.RegisterId.Trim(),
            body.TransactionNo.Trim(),
            body.AmountCents,
            Utc(body.OccurredAtUtc),
            ReconWindow);

        context.Response.StatusCode = inserted ? StatusCodes.Status201Created : StatusCodes.Status200OK;
        await context.Response.WriteAsJsonAsync(new PosIngestResult(id, inserted));
    }

    /// <summary>
    /// 遠端開門（§85）：把門的位址換成 <c>&lt;06&gt;DOaa</c> 送給控制器，只有 <c>T&lt;06&gt;00</c> 才算成功。
    /// 每個結果都寫一筆稽核（成功與失敗都記，操作員才查得出「誰在什麼時候按了開門」）。
    /// </summary>
    /// <summary>
    /// 記錄解析預覽（§109）：把操作員貼上的原始回應字串用 <see cref="HeliVMS.Devices.Pongee.PongeeRecordParser"/>
    /// 跑一遍，回傳前綴／資料段／標記／型別碼／數值／原因碼／十六進位；不寫任何資料。
    /// 上限：一次 200 筆、每筆 4096 字元。
    /// </summary>
    private static async Task HandleAccessDecodePreview(HttpContext context, AccessDecodeRequest body)
    {
        var inputs = new List<string>();
        if (body.Raw is not null)
        {
            inputs.Add(body.Raw);
        }

        if (body.Raws is not null)
        {
            inputs.AddRange(body.Raws);
        }

        if (inputs.Count == 0)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "請提供 raw 或 raws" }, context.RequestAborted);
            return;
        }

        if (inputs.Count > 200)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "一次最多 200 筆" }, context.RequestAborted);
            return;
        }

        if (inputs.Any(static r => r is { Length: > 4096 }))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "單筆長度不可超過 4096 字元" }, context.RequestAborted);
            return;
        }

        var parser = new HeliVMS.Devices.Pongee.PongeeRecordParser();
        var items = inputs
            .Select(static r => r ?? string.Empty)
            .Select(r =>
            {
                var parsed = parser.Parse(r);
                return new AccessDecodeItemBody(
                    parsed.Raw,
                    parsed.Prefix,
                    parsed.Payload,
                    parsed.Marker,
                    parsed.TypeCode?.ToString(),
                    parsed.CapacityCode,
                    parsed.Reason,
                    parsed.RawHex,
                    parsed.Parsed);
            })
            .ToList();

        await context.Response.WriteAsJsonAsync(new AccessDecodeResponse(items), context.RequestAborted);
    }

    /// <summary>
    /// 門禁統計（§101）：<c>door_events</c> 在 [from, to) 內依 <c>bucket=day|hour</c> 分桶，
    /// 回總筆數、放行／拒絕數、各桶彙總與 top N 卡號。預設 from＝今天、to＝明天、bucket＝day、top＝5。
    /// </summary>
    private static async Task HandleAccessStats(
        HttpContext context,
        AccessStatsRepository stats,
        DateTime? from,
        DateTime? to,
        string? bucket,
        int? top)
    {
        var fromUtc = from ?? DateTime.UtcNow.Date;
        var toUtc = to ?? DateTime.UtcNow.Date.AddDays(1);
        if (fromUtc >= toUtc)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "from 必須早於 to" }, context.RequestAborted);
            return;
        }

        var mode = string.IsNullOrWhiteSpace(bucket) ? "day" : bucket.Trim().ToLowerInvariant();
        if (mode is not ("day" or "hour"))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "bucket 只能是 day 或 hour" }, context.RequestAborted);
            return;
        }

        var topN = top ?? 5;
        if (topN is < 0 or > 100)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "top 必須在 0–100 之間" }, context.RequestAborted);
            return;
        }

        var result = stats.Query(fromUtc, toUtc, mode == "hour", topN);
        var response = new AccessStatsResponse(
            result.Total,
            result.Granted,
            result.Denied,
            mode,
            result.Buckets.Select(static b => new AccessStatsBucketBody(b.Key, b.Total, b.Granted, b.Denied)).ToList(),
            result.TopCards.Select(static c => new AccessStatsTopCardBody(c.CardId, c.Total, c.Denied)).ToList());
        await context.Response.WriteAsJsonAsync(response, context.RequestAborted);
    }

    /// <summary>
    /// 模擬判定（§99）：把卡號、門、時間丟進 <c>AccessDecision</c>（含時段群組／假日／權限矩陣），
    /// 回傳放行與否與原因碼——給操作員在設定卡號／時段後「試算」用，不寫任何資料。
    /// </summary>
    private static async Task HandleAccessEvaluate(
        HttpContext context,
        AccessEvaluateRequest body,
        AccessCardRepository cards,
        AccessDoorRepository doors,
        AccessTimeRepository time,
        AccessPermissionRepository permissions,
        AccessCardTrailRepository trails,
        AccessCardFloorRepository cardFloors,
        AccessDuressCodeRepository duressCodes,
        AlarmEventRepository alarmEvents,
        AuditLogRepository audit)
    {
        var door = doors.Get(body.DoorId);
        if (door is null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = $"找不到門 {body.DoorId}。" }, context.RequestAborted);
            return;
        }

        // §275：帶樓層參數時一併檢查樓層權限矩陣（卡號 × 樓層繼電器 1–96）。
        bool? floorAllowed = null;
        if (body.RelayId is int relayId)
        {
            if (relayId is < AccessCardFloorPolicy.MinRelayId or > AccessCardFloorPolicy.MaxRelayId)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(
                    new { error = $"樓層繼電器編號必須在 {AccessCardFloorPolicy.MinRelayId}–{AccessCardFloorPolicy.MaxRelayId} 之間。" },
                    context.RequestAborted);
                return;
            }

            floorAllowed = false;
        }

        var atUtc = body.AtUtc ?? DateTime.UtcNow;
        var card = string.IsNullOrWhiteSpace(body.CardNo) ? null : cards.FindByCardNo(body.CardNo);
        var windows = door.TimeGroupId is { } groupId ? time.ListWindowsForGroup(groupId) : null;
        var freeWindows = door.FreeAccessGroupId is { } freeGroupId ? time.ListWindowsForGroup(freeGroupId) : null;
        var holidays = door.CompareTimezone ? time.HolidaySet() : null;
        var allowed = card is null ? (bool?)null : permissions.CanPass(card.Id, door.Id);
        var offset = body.UtcOffsetMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : (TimeSpan?)null;

        if (floorAllowed is false && body.RelayId is int requestedRelay && card is not null)
        {
            floorAllowed = AccessCardFloorPolicy.IsAllowed(cardFloors.List(), card.CardNo, requestedRelay);
        }

        var result = AccessDecision.Evaluate(card, door, atUtc, windows, holidays, offset, allowed, freeWindows, floorAllowed);

        // §280：帶入的密碼等於該卡啟用中的脅迫碼 → 判定結果不變（照常放行、不顯示錯誤），靜默寫事件中心事件與稽核。
        if (card is not null
            && !string.IsNullOrWhiteSpace(body.Pin)
            && AccessCoercionRules.IsDuressCode(duressCodes.List(), card.CardNo, body.Pin))
        {
            alarmEvents.Insert(
                null,
                EventTaxonomy.AccessCoercion,
                atUtc,
                null,
                $"kind=coercion;doorId={door.Id};name={door.Name};cardNo={card.CardNo}");
            audit.Record(
                ActorOf(context),
                "access.coercion",
                AuditCategories.Access,
                "access_door",
                door.Id,
                $"cardNo={card.CardNo};doorId={door.Id}");
        }

        // §174：方向有給時再套「重複讀卡間隔」與「一進一出」（狀態來自 access_card_trails）。
        var recorded = false;
        var direction = AccessAntiPassback.NormalizeDirection(body.Direction);
        if (result.Granted && direction is not null && card is not null)
        {
            var doorTrail = trails.Get(card.CardNo, door.Id);
            var multiDoor = string.Equals(door.AntiPassbackMode, "multi", StringComparison.Ordinal);
            var antiPassbackTrail = multiDoor ? trails.GetLatest(card.CardNo) : doorTrail;
            result = AccessSwipeGuard.Evaluate(
                direction,
                antiPassbackEnabled: !string.Equals(door.AntiPassbackMode, "off", StringComparison.Ordinal),
                multiDoor: multiDoor,
                lastDirection: antiPassbackTrail?.LastDirection,
                lastScope: antiPassbackTrail?.DoorId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                currentScope: door.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                repeatCardSeconds: door.RepeatCardSeconds,
                lastSeenUtc: doorTrail?.LastSeenUtc,
                nowUtc: atUtc);
            if (result.Granted && body.Record)
            {
                trails.Upsert(card.CardNo, door.Id, direction, atUtc);
                recorded = true;
            }
        }

        await context.Response.WriteAsJsonAsync(
            new AccessEvaluateResponse(result.Granted, result.Reason.ToString(), result.ReasonCode, recorded, floorAllowed),
            context.RequestAborted);
    }

    /// <summary>
    /// 這道門此刻是否在自動開門時段內（§166）：停用、沒綁群組、群組不存在都算否；
    /// 假日不算；本地時鐘偏移取系統時區（與背景監看器同一套規則）。
    /// </summary>
    private static bool IsAutoOpenActive(AccessDoor door, AccessTimeRepository time, DateTime nowUtc)
    {
        if (!door.Enabled || door.AutoOpenGroupId is not { } groupId)
        {
            return false;
        }

        if (!time.ListGroups().Any(g => g.Id == groupId))
        {
            return false;
        }

        return AccessAutoOpenPolicy.IsActive(
            time.ListWindowsForGroup(groupId),
            nowUtc,
            TimeZoneInfo.Local.GetUtcOffset(nowUtc),
            time.HolidaySet());
    }

    /// <summary>API 以單一金鑰授權，沒有個別使用者身分；稽核主體記來源位址（同 WHEP）。</summary>
    private static AccessTimezoneInfoBody ToTimezoneInfoBody(AccessTimezoneInfo z) => new(
        z.Id,
        z.Name,
        z.ZoneType,
        z.Windows.Select(static w => new AccessTimezoneWindowBody(w.DaysMask, w.StartMinute, w.EndMinute)).ToList());

    private static AccessDeviceModesBody ToDeviceModesBody(AccessDeviceModes m) => new(
        m.DeviceId,
        m.DirectionMode,
        m.CardMode,
        m.PasswordControl,
        m.FloorControl,
        m.CompareMode,
        m.UpdatedAtUtc is { } u ? SqliteStore.Iso(u) : null);

    private static AccessParameterDraftBody ToParameterDraftBody(AccessParameterDraft d) => new(
        d.Id,
        d.DeviceId,
        d.Category,
        d.Payload,
        d.Version,
        d.Status,
        d.UpdatedBy,
        SqliteStore.Iso(d.UpdatedAtUtc));

    private static AccessDownloadJobBody ToDownloadJobBody(AccessDownloadJob j) => new(
        j.Id,
        j.DeviceId,
        j.Command,
        j.Status,
        j.Total,
        j.Succeeded,
        j.Failed,
        j.Pending,
        j.CreatedBy,
        SqliteStore.Iso(j.CreatedAtUtc),
        j.FinishedAtUtc is { } f ? SqliteStore.Iso(f) : null,
        j.Note);

    private static AccessDownloadJobItemBody ToDownloadJobItemBody(AccessDownloadJobItem i) => new(
        i.Id,
        i.JobId,
        i.Seq,
        i.Command,
        i.Target,
        i.PayloadHex,
        i.Status,
        i.FailureReason,
        SqliteStore.Iso(i.CreatedAtUtc),
        i.FinishedAtUtc is { } f ? SqliteStore.Iso(f) : null);

    private static AccessDownloadJobDetailBody ToDownloadJobDetailBody(AccessDownloadJobDetail d) => new(
        ToDownloadJobBody(d.Job),
        d.Items.Select(ToDownloadJobItemBody).ToList());

    private static AccessRecordFormatBody ToRecordFormatBody(AccessRecordFormat f) => new(
        f.Id,
        f.Name,
        f.Delimiter,
        f.FieldOrder,
        f.DateFormat,
        f.IsDefault,
        SqliteStore.Iso(f.UpdatedAtUtc));

    private static AccessRecordScheduleBody ToRecordScheduleBody(AccessRecordSchedule s) => new(
        s.Id,
        s.DeviceId,
        s.FormatId,
        s.IntervalMinutes,
        s.Enabled,
        s.LastRunUtc is { } lr ? SqliteStore.Iso(lr) : null,
        s.LastStatus,
        s.NextRunUtc is { } nr ? SqliteStore.Iso(nr) : null,
        SqliteStore.Iso(s.UpdatedAtUtc));

    private static AccessRecordImportResultBody ToRecordImportResultBody(AccessRecordImportResult r) => new(
        r.Status,
        r.Imported,
        r.Message,
        r.Schedule is { } s ? ToRecordScheduleBody(s) : null);

    private static AccessLoginAttendanceBody ToLoginAttendanceBody(AccessLoginAttendanceRow r) => new(
        r.CardNo,
        r.Date,
        r.InCount,
        r.OutCount,
        r.FirstInUtc is { } fi ? SqliteStore.Iso(fi) : null,
        r.LastOutUtc is { } lo ? SqliteStore.Iso(lo) : null);

    private static AccessLoginRecordBody ToLoginRecordBody(AccessLoginRecord r) => new(
        r.Id,
        r.DeviceId,
        r.JobId,
        r.CardNo,
        SqliteStore.Iso(r.OccurredAtUtc),
        r.Direction,
        r.DoorNo,
        r.RawHex,
        SqliteStore.Iso(r.ImportedAtUtc));

    private static AccessPermissionGroupBody ToPermissionGroupBody(AccessPermissionGroup g) => new(
        g.Id,
        g.Code,
        g.Name,
        g.FloorGroupNo,
        g.MultiDoorOneOut,
        g.Legal,
        g.AllTime,
        g.MemberCount,
        g.MatrixCount,
        g.UpdatedAtUtc is { } u ? SqliteStore.Iso(u) : null);

    private static string ActorOf(HttpContext context)
        => context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";

    private static async Task HandleAccessDoorOpen(
        long id,
        HttpContext context,
        HeliVMS.Devices.Pongee.PongeeDoorCommandService doors,
        AuditLogRepository audit)
    {
        // 遠端開門原因（§181）：可選 JSON body { reason }；不帶 body 的舊呼叫維持原行為。
        string? reason = null;
        if (context.Request.ContentLength is > 0 || context.Request.HasJsonContentType())
        {
            AccessDoorOpenRequest? openRequest;
            try
            {
                openRequest = await context.Request.ReadFromJsonAsync<AccessDoorOpenRequest>(context.RequestAborted);
            }
            catch (JsonException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new { error = "無效的 JSON" }, context.RequestAborted);
                return;
            }

            reason = openRequest?.Reason?.Trim();
            if (reason is { Length: 0 })
            {
                reason = null;
            }

            if (reason is not null && reason.Length > AccessDoorOpenRequest.MaxReasonChars)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(
                    new { error = $"開門原因不可超過 {AccessDoorOpenRequest.MaxReasonChars} 字元" },
                    context.RequestAborted);
                return;
            }
        }

        var result = await doors.OpenDoorAsync(id, context.RequestAborted);
        var detail = reason is null
            ? $"{result.Outcome}: {result.Message}"
            : $"{result.Outcome}: {result.Message}；原因：{reason}";
        audit.Record(ActorOf(context), "access.door.open", AuditCategories.Access, "access_door", id, detail);

        var body = new AccessDoorOpenResponse(result.Opened, result.Outcome.ToString(), result.Message, result.OpenSeconds);
        switch (result.Outcome)
        {
            case HeliVMS.Devices.Pongee.PongeeDoorOpenOutcome.Opened:
                await context.Response.WriteAsJsonAsync(body, context.RequestAborted);
                return;
            case HeliVMS.Devices.Pongee.PongeeDoorOpenOutcome.DoorNotFound:
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                break;
            case HeliVMS.Devices.Pongee.PongeeDoorOpenOutcome.Timeout:
            case HeliVMS.Devices.Pongee.PongeeDoorOpenOutcome.Offline:
            case HeliVMS.Devices.Pongee.PongeeDoorOpenOutcome.Rejected:
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
                break;
            default:
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                break;
        }

        await context.Response.WriteAsJsonAsync(body, context.RequestAborted);
    }

    /// <summary>
    /// 匯入單筆門禁刷卡事件（M92／§14.7 #8）。direction 正規化為 In／Out；同一刷卡於
    /// <see cref="DoorDedupeWindow"/> 內重送回既有 Id 且 <c>Inserted=false</c>。
    /// </summary>
    private static async Task HandleDoorIngest(
        HttpContext context,
        DoorEventRepository doors,
        HeliVMS.Alarms.AccessDeniedNotifier deniedNotifier,
        DoorEventRequest body)
    {
        var direction = body.Direction?.Trim();
        var normalized = direction is not null && direction.Equals("in", StringComparison.OrdinalIgnoreCase) ? "In"
            : direction is not null && direction.Equals("out", StringComparison.OrdinalIgnoreCase) ? "Out"
            : null;

        if (body.DeviceId <= 0 || body.DoorId <= 0 || string.IsNullOrWhiteSpace(body.CardId) || normalized is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "deviceId > 0, doorId > 0, cardId and direction (In/Out) are required" });
            return;
        }

        var occurredAt = Utc(body.OccurredAtUtc);
        var reason = body.Reason?.Trim() ?? string.Empty;
        var (id, inserted) = doors.InsertDedupe(
            body.DeviceId,
            body.DoorId,
            body.CardId.Trim(),
            normalized,
            body.Granted,
            reason,
            occurredAt,
            DoorDedupeWindow);

        // 刷卡被拒通知（§172）：新插入的拒絕事件交給通知器（開關與節流在通知器內判斷）。
        if (inserted && !body.Granted)
        {
            deniedNotifier.Notify(new DoorEvent(id, body.DeviceId, body.DoorId, body.CardId.Trim(), normalized, false, reason, occurredAt));
        }

        context.Response.StatusCode = inserted ? StatusCodes.Status201Created : StatusCodes.Status200OK;
        await context.Response.WriteAsJsonAsync(new DoorEventIngestResult(id, inserted));
    }

    /// <summary>
    /// POS 異常彙總（§14.7 #8，M282）：由交易後設資料（金額離群／短時連發）推得異常清單。
    /// 純統計、不需影像；供桌面與瀏覽器視覺化「哪裡不太對」。
    /// </summary>
    private static async Task HandlePosAnomalies(
        HttpContext context,
        POSEventRepository pos,
        int? deviceId,
        DateTime? from,
        DateTime? to)
    {
        var txns = pos.Query(
            deviceId,
            from is { } f ? Utc(f) : null,
            to is { } t ? Utc(t) : null);
        await context.Response.WriteAsJsonAsync(PosAnomalyDetector.Analyze(txns));
    }

    private static async Task HandlePosRecon(
        HttpContext context,
        POSEventRepository pos,
        AlarmEventRepository events,
        int deviceId,
        string registerId,
        DateTime from,
        DateTime to)
    {
        var txns = pos.QueryByRegister(deviceId, registerId, Utc(from), Utc(to));
        var candidates = events.ListByRange(null, Utc(from), Utc(to));
        var summary = PosReconciliation.Compute(txns, candidates, static e => e.StartUtc, ReconWindow);
        await context.Response.WriteAsJsonAsync(
            new PosReconResult(summary.Total, summary.Matched, summary.Unmatched, summary.Duplicates));
    }

    private static async Task HandleForensicSearch(
        HttpContext context,
        UnifiedEventSearch search,
        string q,
        DateTime? from,
        DateTime? to,
        int? limit)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "q is required" });
            return;
        }

        var hits = search.Search(q, from is { } f ? Utc(f) : null, to is { } t ? Utc(t) : null,
            ForensicSource.All, Math.Clamp(limit ?? 20, 1, 200));
        await context.Response.WriteAsJsonAsync(new Paged<ForensicSearchHit>(hits, hits.Count));
    }

    /// <summary>
    /// 法證語意融合搜尋（§14.7 #7）：文字查詢與／或查詢向量兩路命中以 <see cref="RankFusion"/> 合併後回傳。
    /// 查詢向量由外部模型提供；未帶向量但已接上 <see cref="IEmbeddingProvider"/> 時就地編碼（§14.1 #8），
    /// 否則退化為全文檢索。
    /// </summary>
    private static async Task HandleSemanticSearch(
        HttpContext context,
        ForensicSemanticSearch search,
        SemanticSearchRequest? body)
    {
        if (body is null ||
            (string.IsNullOrWhiteSpace(body.Q) && (body.Vector is null || body.Vector.Length == 0)))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new { error = "q or vector is required" });
            return;
        }

        var hits = search.Search(
            body.Q ?? string.Empty,
            body.Vector,
            body.From is { } f ? Utc(f) : null,
            body.To is { } t ? Utc(t) : null,
            ForensicSource.All,
            Math.Clamp(body.Limit ?? 20, 1, 200));
        await context.Response.WriteAsJsonAsync(new Paged<SemanticSearchHit>(hits, hits.Count));
    }

    private static async Task HandleEvents(
        HttpContext context,
        AlarmEventRepository r,
        DateTime from,
        DateTime to,
        int? channelId,
        string? eventType,
        string? status,
        string? keyword,
        int? offset,
        int? limit)
    {
        var q = new AlarmEventRepository.QueryArgs
        {
            ChannelId = channelId,
            EventType = eventType,
            Status = status,
            Keyword = keyword,
            FromUtc = Utc(from),
            ToUtc = Utc(to),
            Offset = Math.Max(0, offset ?? 0),
            Limit = Math.Clamp(limit ?? 200, 1, 500),
        };

        await context.Response.WriteAsJsonAsync(
            new Paged<AlarmEventRecord>(r.ListByQuery(q), r.CountByQuery(q)));
    }

    /// <summary>
    /// Live alert stream (M118, section 14.3): after the API-key handshake, the client
    /// receives JSON <see cref="AlertUpdate"/> frames each time an alarm is acknowledged,
    /// dispositioned or triaged. Subscription is registered before the socket is accepted
    /// so no update published after ConnectAsync returns can be missed.
    /// </summary>
    private static async Task HandleAlertStream(HttpContext context, AlertBroadcastHub hub)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var subscription = hub.Subscribe(out var reader);
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var token = context.RequestAborted;

        try
        {
            while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                if (!(await reader.WaitToReadAsync(token)))
                {
                    break;
                }

                while (reader.TryRead(out var update))
                {
                    var json = JsonSerializer.Serialize(update);
                    await socket.SendAsync(
                        Encoding.UTF8.GetBytes(json),
                        WebSocketMessageType.Text,
                        endOfMessage: true,
                        token);
                }
            }
        }
        catch (WebSocketException)
        {
            // Client went away; drain subscription via using.
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// 即時門禁事件（§187）：WebSocket 連上後每 <paramref name="pollMs"/>（夾在 100–5000，預設 1000）
    /// 查一次 <c>door_events</c> 的新資料並逐筆推送 JSON 幀；<paramref name="after"/> 省略時從目前最大 id
    /// 之後開始（不重播歷史）。有資料時連續清空再等下一次，避免積壓。
    /// </summary>
    private static async Task HandleAccessEventStream(
        HttpContext context,
        DoorEventRepository events,
        long? after,
        int? pollMs)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // 起點要在握手完成前就決定：握手後用戶端可能立刻匯入事件，太晚取 MaxId 會把那一筆當歷史漏掉。
        var cursor = after ?? events.MaxId();
        var delay = Math.Clamp(pollMs ?? 1000, 100, 5000);
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var token = context.RequestAborted;
        try
        {
            while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                var rows = events.ListAfterId(cursor, 100);
                foreach (var row in rows)
                {
                    cursor = row.Id;
                    // Web 端吃 camelCase（與其他 /api JSON 一致）：預設序列化是 PascalCase，這裡要指定 Web 命名原則。
                    var json = JsonSerializer.Serialize(new AccessEventPushBody(
                        row.Id,
                        row.DeviceId,
                        row.DoorId,
                        row.CardId,
                        row.Direction,
                        row.Granted,
                        row.Reason,
                        SqliteStore.Iso(row.OccurredAtUtc)), PushJson);
                    await socket.SendAsync(
                        Encoding.UTF8.GetBytes(json),
                        WebSocketMessageType.Text,
                        endOfMessage: true,
                        token);
                }

                if (rows.Count == 0)
                {
                    await Task.Delay(delay, token);
                }
            }
        }
        catch (WebSocketException)
        {
            // Client went away.
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>即時推播幀的 JSON 選項（§187）：camelCase，與其他 /api 回應一致。</summary>
    private static readonly JsonSerializerOptions PushJson = new(JsonSerializerDefaults.Web);

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}