using System.Net.Sockets;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// 開門命令要用的門資訊（§85）：由呼叫端從儲存層查出來，這一層不依賴 Storage。
/// <c>OpenSeconds</c>（§148）是門的開門時間，原樣帶回結果讓 API／UI 顯示「將於 N 秒後復歸」。
/// </summary>
public sealed record PongeeDoorTarget(
    long Id,
    string Name,
    bool Enabled,
    long DeviceId,
    int Address,
    int OpenSeconds = 5);

/// <summary>
/// 開門命令要用的控制器端點（§85；§239 追加序列埠參數）。
/// <c>Transport</c>＝<c>tcp</c> 時用 <c>Host</c>／<c>Port</c>；<c>serial</c> 時用 <c>SerialPort</c> 與後面的序列參數。
/// </summary>
public sealed record PongeeDeviceEndpoint(
    long Id,
    string Name,
    bool Enabled,
    string Host,
    int Port,
    int TimeoutMs,
    string Transport = "tcp",
    string? SerialPort = null,
    int BaudRate = 4800,
    int DataBits = 8,
    string Parity = "N",
    int StopBits = 1,
    string InterfaceMode = "rs232",
    int StationAddress = 0);

/// <summary>互鎖阻擋（§160）：同組的門仍開著時，開門前就被擋下（不送封包）。</summary>
public sealed record PongeeInterlockBlock(long BlockingDoorId, string BlockingDoorName, int RemainingSeconds);

/// <summary>開門結果（§85）：只有 <see cref="Opened"/> 代表控制器回了 <c>T&lt;06&gt;00</c>。</summary>
public enum PongeeDoorOpenOutcome
{
    Opened,
    DoorNotFound,
    DoorDisabled,
    DeviceNotFound,
    DeviceDisabled,
    Timeout,
    Offline,
    Rejected,

    /// <summary>互鎖拒絕（§160）：同組的其他門仍開著，這次開門沒有送出。</summary>
    InterlockBlocked,
}

/// <summary>
/// 開門命令的結果與說明文字（§85）；<c>OpenSeconds</c>（§148）是這道門的開門時間（秒），
/// 找不到門時為 0。
/// </summary>
public sealed record PongeeDoorOpenResult(PongeeDoorOpenOutcome Outcome, string Message, int OpenSeconds = 0)
{
    public bool Opened => Outcome == PongeeDoorOpenOutcome.Opened;
}

/// <summary>
/// 遠端開門（§85）：組 <c>&lt;06&gt;DOaa</c>、送給控制器、只有 <c>T&lt;06&gt;00</c> 才算成功。
/// <para>
/// 失敗一律回結果而不是丟例外（逾時／斷線／未知狀態都一樣）——API 要能把它轉成明確的狀態碼，
/// 而不是一個 500 讓操作員看不出門到底有沒有開。
/// </para>
/// </summary>
public sealed class PongeeDoorCommandService
{
    private readonly Func<long, PongeeDoorTarget?> _findDoor;
    private readonly Func<long, PongeeDeviceEndpoint?> _findDevice;
    private readonly Func<string, int, IPongeeTransport> _transportFactory;
    private readonly Func<PongeeDeviceEndpoint, IPongeeTransport> _deviceTransportFactory;
    private readonly Func<long, PongeeInterlockBlock?>? _interlockCheck;
    private readonly Action<long, DateTime, int>? _onOpened;
    private readonly Func<DateTime> _clock;

    /// <param name="findDoor">依門 id 查門資訊。</param>
    /// <param name="findDevice">依控制器 id 查端點。</param>
    /// <param name="transportFactory">建立控制器傳輸。</param>
    /// <param name="interlockCheck">互鎖檢查（§160）：回阻擋資訊就拒絕開門、不送封包；null＝不檢查。</param>
    /// <param name="onOpened">開門成功（控制器回 <c>T&lt;06&gt;00</c>）後記錄開門狀態（doorId、時刻、開門秒數）。</param>
    /// <param name="clock">目前 UTC 時間（測試可注入）。</param>
    /// <param name="deviceTransportFactory">
    /// 依完整端點建立傳輸（§239）：序列埠控制器要靠它才拿得到埠名與序列參數；
    /// null 時退回 <paramref name="transportFactory"/>（TCP，行為與舊版相同）。
    /// </param>
    public PongeeDoorCommandService(
        Func<long, PongeeDoorTarget?> findDoor,
        Func<long, PongeeDeviceEndpoint?> findDevice,
        Func<string, int, IPongeeTransport> transportFactory,
        Func<long, PongeeInterlockBlock?>? interlockCheck = null,
        Action<long, DateTime, int>? onOpened = null,
        Func<DateTime>? clock = null,
        Func<PongeeDeviceEndpoint, IPongeeTransport>? deviceTransportFactory = null)
    {
        _findDoor = findDoor;
        _findDevice = findDevice;
        _transportFactory = transportFactory;
        _deviceTransportFactory = deviceTransportFactory ?? (e => transportFactory(e.Host, e.Port));
        _interlockCheck = interlockCheck;
        _onOpened = onOpened;
        _clock = clock ?? (static () => DateTime.UtcNow);
    }

    /// <inheritdoc cref="OpenDoorAsync"/>
    public async Task<PongeeDoorOpenResult> OpenDoorAsync(long doorId, CancellationToken cancellationToken = default)
    {
        var door = _findDoor(doorId);
        if (door is null)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.DoorNotFound, $"找不到門 {doorId}。");
        }


        if (!door.Enabled)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.DoorDisabled, $"門「{door.Name}」已停用。", door.OpenSeconds);
        }

        if (door.Address is < 0 or > 99)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.DoorNotFound, $"門「{door.Name}」的位址 {door.Address} 無效。", door.OpenSeconds);
        }

        var device = _findDevice(door.DeviceId);
        if (device is null)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.DeviceNotFound, $"找不到門「{door.Name}」所屬的控制器。", door.OpenSeconds);
        }

        if (!device.Enabled)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.DeviceDisabled, $"控制器「{device.Name}」已停用。", door.OpenSeconds);
        }

        // 多門互鎖（§160，fail-closed）：同組其他門仍開著就不送 <06>DOaa。
        if (_interlockCheck?.Invoke(doorId) is { } block)
        {
            return new PongeeDoorOpenResult(
                PongeeDoorOpenOutcome.InterlockBlocked,
                $"互鎖拒絕：同組的門「{block.BlockingDoorName}」仍開著（剩餘 {block.RemainingSeconds} 秒）。",
                door.OpenSeconds);
        }

        var timeout = TimeSpan.FromMilliseconds(Math.Max(1, device.TimeoutMs));
        using var transport = _deviceTransportFactory(device);
        try
        {
            var line = await transport
                .ExchangeAsync(PongeeFrame.OpenDoor((byte)door.Address), timeout, cancellationToken)
                .ConfigureAwait(false);
            var response = PongeeResponse.TryParse(line);
            if (response is null)
            {
                return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Rejected, "控制器沒有回應內容。", door.OpenSeconds);
            }

            if (response.Kind == PongeeResponseKind.Ack)
            {
                // §160：成功開門才記錄開門狀態（互鎖靠這筆判斷其他門是否仍開著）。
                _onOpened?.Invoke(doorId, _clock(), door.OpenSeconds);
                return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Opened, "已送出開門命令。", door.OpenSeconds);
            }

            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Rejected, $"控制器回覆非成功：{line}", door.OpenSeconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TimeoutException)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Timeout, $"控制器「{device.Name}」在時限內沒有回應。", door.OpenSeconds);
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            return new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Offline, $"控制器「{device.Name}」連線失敗：{ex.Message}", door.OpenSeconds);
        }
    }
}
