using System.Net.Sockets;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// 控制器管理命令（§259；封包建構器見 §251 <see cref="PongeeFrame"/>）。
/// 對應 <c>ACCESS_CONTROL.md</c> §3.1／§11.1／§17 的 B10／B12 命令群。
/// </summary>
public enum PongeeControllerCommand
{
    /// <summary>校時 <c>WS</c>（控制字元 7）。</summary>
    Clock,

    /// <summary>廣播 <c>WP</c>（控制字元 7）。</summary>
    BroadCast,

    /// <summary>日期調整 <c>YS</c>（控制字元 7）。</summary>
    DateAdjust,

    /// <summary>假日設定 <c>HM</c>（控制字元 7；參數見 <see cref="PongeeFrame.SetHoliday"/>）。</summary>
    SetHoliday,

    /// <summary>全部假日 <c>HM</c>（§261；與 <see cref="SetHoliday"/> 共用處理器，格式同 HM，參數組法待實機確認）。</summary>
    SetHolidayAll,

    /// <summary>功能碼 <c>FE … F4=xxxx</c>（控制字元 9；Setup／卡機模式等）。</summary>
    FunctionCode,

    /// <summary>勤務代碼 <c>FE … FCn</c>（控制字元 9；0–9）。</summary>
    DutyCode,

    /// <summary>佇列計數 <c>BC</c>（控制字元 7；0–9999）。</summary>
    BufferCounter,

    /// <summary>查詢 <c>PI</c>（控制字元 9；0–9999）。</summary>
    Inquiry,

    /// <summary>時區下發 <c>ZM</c>（控制字元 0x12；0–9999）。</summary>
    TimeZone,

    /// <summary>時區查詢 <c>ZI</c>（控制字元 9）。</summary>
    InquiryTimeZone,

    /// <summary>樓層／電梯 <c>VM</c>（控制字元 0x13；16 位數字遮罩）。</summary>
    Floor,

    /// <summary>個人門禁對應 <c>PM</c>（控制字元 8；兩個 00–99）。</summary>
    PmCommand,

    /// <summary>個人門禁對應結束 <c>PM Over</c>（控制字元 0x12；一個 00–99）。</summary>
    PmCommandOver,
}

/// <summary>控制器管理命令的送出結果（§259）。</summary>
public enum PongeeControllerCommandOutcome
{
    /// <summary>控制器回 <c>T&lt;06&gt;00</c>（命令成功）。</summary>
    Sent,

    /// <summary>命令名稱或參數不合法：沒有送出任何封包。</summary>
    Invalid,

    /// <summary>找不到控制器。</summary>
    DeviceNotFound,

    /// <summary>控制器已停用：不送封包。</summary>
    DeviceDisabled,

    /// <summary>在時限內沒有回應。</summary>
    Timeout,

    /// <summary>連線失敗或對端在回應前關線。</summary>
    Offline,

    /// <summary>控制器回報無資料（<c>T&lt;04&gt;AA</c>）。</summary>
    NoData,

    /// <summary>回應無法辨識或狀態字元不是已知的成功／無資料（不當成成功）。</summary>
    Unknown,
}

/// <summary>一次控制器管理命令的結果（§259）。</summary>
/// <param name="Outcome">結果種類。</param>
/// <param name="Message">給操作員看的說明。</param>
/// <param name="RawResponse">控制器原始回應（未收到或未送出時為 null）。</param>
/// <param name="Request">實際送出的封包（未送出時為 null；供診斷與測試比對）。</param>
public sealed record PongeeControllerCommandResult(
    PongeeControllerCommandOutcome Outcome,
    string Message,
    string? RawResponse = null,
    byte[]? Request = null)
{
    /// <summary>是否為命令成功（<c>T&lt;06&gt;00</c>）。</summary>
    public bool Sent => Outcome == PongeeControllerCommandOutcome.Sent;
}

/// <summary>
/// 命令名稱與封包建構的對照（§259）：把 API／UI 的字串命令名轉成
/// <see cref="PongeeControllerCommand"/> 並組出 <see cref="PongeeFrame"/> 的位元組。
/// 純函式、不碰傳輸。
/// </summary>
public static class PongeeControllerCommands
{
    /// <summary>把命令名稱（不分大小寫；接受 token 別名如 <c>ws</c>／<c>hm</c>／<c>fe</c>）解析成命令。</summary>
    public static bool TryParse(string? name, out PongeeControllerCommand command)
    {
        var key = (name ?? string.Empty).Trim().ToLowerInvariant();
        switch (key)
        {
            case "clock":
            case "ws":
                command = PongeeControllerCommand.Clock;
                return true;
            case "broadcast":
            case "wp":
                command = PongeeControllerCommand.BroadCast;
                return true;
            case "dateadjust":
            case "ys":
                command = PongeeControllerCommand.DateAdjust;
                return true;
            case "setholiday":
            case "hm":
                command = PongeeControllerCommand.SetHoliday;
                return true;
            case "setholidayall":
            case "hmall":
                command = PongeeControllerCommand.SetHolidayAll;
                return true;
            case "functioncode":
            case "fe":
            case "setup":
                command = PongeeControllerCommand.FunctionCode;
                return true;
            case "dutycode":
            case "fc":
                command = PongeeControllerCommand.DutyCode;
                return true;
            case "buffercounter":
            case "bc":
                command = PongeeControllerCommand.BufferCounter;
                return true;
            case "inquiry":
            case "pi":
                command = PongeeControllerCommand.Inquiry;
                return true;
            case "timezone":
            case "zm":
                command = PongeeControllerCommand.TimeZone;
                return true;
            case "inquirytimezone":
            case "zi":
                command = PongeeControllerCommand.InquiryTimeZone;
                return true;
            case "floor":
            case "vm":
                command = PongeeControllerCommand.Floor;
                return true;
            case "pmcommand":
            case "pm":
                command = PongeeControllerCommand.PmCommand;
                return true;
            case "pmcommandover":
            case "pmover":
                command = PongeeControllerCommand.PmCommandOver;
                return true;
            default:
                command = default;
                return false;
        }
    }

    /// <summary>
    /// 依命令組封包（§251 的建構器）。參數不足或超界時丟 <see cref="ArgumentException"/>／
    /// <see cref="ArgumentOutOfRangeException"/>，由呼叫端轉成 <see cref="PongeeControllerCommandOutcome.Invalid"/>。
    /// </summary>
    /// <param name="command">命令。</param>
    /// <param name="address">卡機／控制器位址 00–99。</param>
    /// <param name="value">字串參數（依命令：SetHoliday 3 字元、FunctionCode 4 位十六進位、DutyCode 0–9、BufferCounter／Inquiry／TimeZone 0–9999、Floor 16 位數字）。</param>
    /// <param name="first">PmCommand／PmCommandOver 的第一個 00–99。</param>
    /// <param name="second">PmCommand 的第二個 00–99。</param>
    public static byte[] Build(
        PongeeControllerCommand command,
        byte address,
        string? value = null,
        byte first = 0,
        byte second = 0)
    {
        switch (command)
        {
            case PongeeControllerCommand.Clock:
                return PongeeFrame.Clock(address);
            case PongeeControllerCommand.BroadCast:
                return PongeeFrame.BroadCast(address);
            case PongeeControllerCommand.DateAdjust:
                return PongeeFrame.DateAdjust(address);
            case PongeeControllerCommand.SetHoliday:
                return PongeeFrame.SetHoliday(value);
            case PongeeControllerCommand.SetHolidayAll:
                return PongeeFrame.SetHolidayAll(value);
            case PongeeControllerCommand.FunctionCode:
                return PongeeFrame.FunctionCode(address, value);
            case PongeeControllerCommand.DutyCode:
                return PongeeFrame.DutyCode(address, (byte)RequireInt(value, 0, 9, "勤務代碼"));
            case PongeeControllerCommand.BufferCounter:
                return PongeeFrame.BufferCounter(address, RequireInt(value, 0, 9999, "BufferCounter 計數"));
            case PongeeControllerCommand.Inquiry:
                return PongeeFrame.Inquiry(address, RequireInt(value, 0, 9999, "Inquiry 代碼"));
            case PongeeControllerCommand.TimeZone:
                return PongeeFrame.TimeZone(address, RequireInt(value, 0, 9999, "時區代號"));
            case PongeeControllerCommand.InquiryTimeZone:
                return PongeeFrame.InquiryTimeZone(address);
            case PongeeControllerCommand.Floor:
                return PongeeFrame.Floor(address, value);
            case PongeeControllerCommand.PmCommand:
                return PongeeFrame.PmCommand(first, second);
            case PongeeControllerCommand.PmCommandOver:
                return PongeeFrame.PmCommandOver(first);
            default:
                throw new ArgumentOutOfRangeException(nameof(command), command, "不支援的控制器命令。");
        }
    }

    private static int RequireInt(string? value, int min, int max, string label)
    {
        if (!int.TryParse((value ?? string.Empty).Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            throw new ArgumentException($"{label}必須是整數（{min}–{max}）。", nameof(value));
        }

        if (parsed < min || parsed > max)
        {
            throw new ArgumentOutOfRangeException(nameof(value), parsed, $"{label}必須在 {min}–{max} 之間。");
        }

        return parsed;
    }
}

/// <summary>
/// 控制器管理命令的下發（§259）：查控制器 → 組封包（<see cref="PongeeControllerCommands"/>）→
/// 走既有的 <see cref="IPongeeTransport"/>（TCP 或序列埠）→ 解析回應（<see cref="PongeeResponse"/>）。
/// <para>
/// 與 <see cref="PongeeDoorCommandService"/> 同一套失敗處理：逾時／斷線／未知狀態都回結果不丟例外；
/// 只有呼叫端主動取消才往外拋。實機欄位語意仍待硬體確認，所以正式 API 端點預設不開放
/// （見設定鍵 <c>access.command_dispatch</c>）。
/// </para>
/// </summary>
public sealed class PongeeControllerCommandService
{
    private readonly Func<long, PongeeDeviceEndpoint?> _findDevice;
    private readonly Func<PongeeDeviceEndpoint, IPongeeTransport> _deviceTransportFactory;

    /// <param name="findDevice">依控制器 id 查端點（含傳輸方式與序列參數）。</param>
    /// <param name="deviceTransportFactory">依端點建立傳輸（TCP 或序列埠）。</param>
    public PongeeControllerCommandService(
        Func<long, PongeeDeviceEndpoint?> findDevice,
        Func<PongeeDeviceEndpoint, IPongeeTransport> deviceTransportFactory)
    {
        ArgumentNullException.ThrowIfNull(findDevice);
        ArgumentNullException.ThrowIfNull(deviceTransportFactory);
        _findDevice = findDevice;
        _deviceTransportFactory = deviceTransportFactory;
    }

    /// <summary>送出一個控制器管理命令並回傳結果（不丟傳輸例外）。</summary>
    /// <param name="deviceId">控制器 id。</param>
    /// <param name="command">命令。</param>
    /// <param name="address">卡機／控制器位址 00–99；省略時用控制器站號。</param>
    /// <param name="value">字串參數（依命令）。</param>
    /// <param name="first">PmCommand／PmCommandOver 的第一個參數。</param>
    /// <param name="second">PmCommand 的第二個參數。</param>
    /// <param name="cancellationToken">取消權杖。</param>
    public async Task<PongeeControllerCommandResult> SendAsync(
        long deviceId,
        PongeeControllerCommand command,
        int? address = null,
        string? value = null,
        byte first = 0,
        byte second = 0,
        CancellationToken cancellationToken = default)
    {
        var device = _findDevice(deviceId);
        if (device is null)
        {
            return new PongeeControllerCommandResult(PongeeControllerCommandOutcome.DeviceNotFound, $"找不到控制器 {deviceId}。");
        }

        if (!device.Enabled)
        {
            return new PongeeControllerCommandResult(PongeeControllerCommandOutcome.DeviceDisabled, $"控制器「{device.Name}」已停用。");
        }

        var addr = address ?? device.StationAddress;
        if (addr is < 0 or > 99)
        {
            return new PongeeControllerCommandResult(
                PongeeControllerCommandOutcome.Invalid,
                $"控制器位址必須在 00–99 之間（收到 {addr}）。");
        }

        byte[] frame;
        try
        {
            frame = PongeeControllerCommands.Build(command, (byte)addr, value, first, second);
        }
        catch (ArgumentException ex)
        {
            return new PongeeControllerCommandResult(PongeeControllerCommandOutcome.Invalid, ex.Message);
        }

        var timeout = TimeSpan.FromMilliseconds(Math.Max(1, device.TimeoutMs));
        using var transport = _deviceTransportFactory(device);
        try
        {
            var raw = await transport.ExchangeAsync(frame, timeout, cancellationToken).ConfigureAwait(false);
            var response = PongeeResponse.TryParseWire(raw);
            if (response is null)
            {
                return new PongeeControllerCommandResult(
                    PongeeControllerCommandOutcome.Unknown,
                    "控制器沒有回應內容。",
                    raw,
                    frame);
            }

            if (response.IsSuccess)
            {
                return new PongeeControllerCommandResult(
                    PongeeControllerCommandOutcome.Sent,
                    $"已送出 {command}（位址 {addr:00}），控制器回覆成功。",
                    response.Raw,
                    frame);
            }

            if (response.IsNoData)
            {
                return new PongeeControllerCommandResult(
                    PongeeControllerCommandOutcome.NoData,
                    $"控制器回覆無資料（T<04>{response.Address:00}）。",
                    response.Raw,
                    frame);
            }

            return new PongeeControllerCommandResult(
                PongeeControllerCommandOutcome.Unknown,
                $"控制器回覆非成功狀態（0x{(int)response.StatusChar:X2}）。",
                response.Raw,
                frame);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            return new PongeeControllerCommandResult(
                PongeeControllerCommandOutcome.Timeout,
                $"控制器「{device.Name}」在時限內沒有回應。",
                Request: frame);
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            return new PongeeControllerCommandResult(
                PongeeControllerCommandOutcome.Offline,
                $"控制器「{device.Name}」連線失敗：{ex.Message}",
                Request: frame);
        }
    }
}
