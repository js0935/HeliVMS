namespace HeliVMS.Shared;

/// <summary>門的實體 IO 訊號（§440）。</summary>
public enum DoorIoSignal
{
    /// <summary>門磁 DI。</summary>
    DoorSensor,

    /// <summary>出口按鈕 DI。</summary>
    ExitButton,
}

/// <summary>門磁／出口按鈕推導出的門狀態事件種類（§440，設計見 docs/ACCESS-IO-MAP.md §4.2）。</summary>
public enum DoorIoEventType
{
    /// <summary>門開了（門磁上升沿）。</summary>
    DoorOpen,

    /// <summary>門關了（門磁下降沿）。</summary>
    DoorClosed,

    /// <summary>門開超過門檻秒數仍未關。</summary>
    DoorHeld,

    /// <summary>未經放行或出口按鈕就開門。</summary>
    Tamper,

    /// <summary>出口按鈕被按下（上升沿）。</summary>
    ExitButton,
}

/// <summary>門狀態機輸出的事件（§440）。</summary>
public sealed record DoorIoEvent(
    DoorIoEventType Type,
    long DoorId,
    DateTime AtUtc,
    int? OpenSeconds = null,
    string? Detail = null);

/// <summary>
/// 門磁／出口按鈕的狀態機（§440）：DI 邊緣（含 <c>active_low</c>）→ <c>door_open</c>／
/// <c>door_closed</c>／<c>door_held</c>／<c>tamper</c>；出口按鈕上升沿另回 <c>exit_button</c> 並視為授權開門。
/// 純邏輯、不做 IO、不寫資料庫。
/// </summary>
/// <remarks>
/// 去抖由 <c>io_ports.debounce_ms</c>（IoDeviceMonitor）負責，這裡只吃去抖後的結果並做邊緣偵測，
/// 因此重複餵同一個狀態不會重複產生事件。
/// </remarks>
public sealed class AccessDoorIoStateMachine
{
    /// <summary>門未關預設門檻（秒；對應 <c>access.door_held_seconds</c>）。</summary>
    public const int DefaultHeldSeconds = 60;

    /// <summary>授權開門的有效窗（秒）：放行／按鈕後多久內門磁變開算正常開門。</summary>
    public const int DefaultTamperWindowSeconds = 5;

    private readonly long _doorId;
    private readonly int _heldSeconds;
    private readonly int _tamperWindowSeconds;
    private readonly bool _activeLow;

    private bool? _lastSensorRaw;
    private bool? _lastExitRaw;
    private DateTime? _authorizedAtUtc;
    private DateTime? _openedAtUtc;
    private bool _heldReported;

    public AccessDoorIoStateMachine(
        long doorId,
        bool activeLow = false,
        int heldSeconds = DefaultHeldSeconds,
        int tamperWindowSeconds = DefaultTamperWindowSeconds)
    {
        if (doorId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(doorId), doorId, "doorId 必須大於 0");
        }

        if (heldSeconds < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(heldSeconds), heldSeconds, "門未關門檻至少 1 秒");
        }

        if (tamperWindowSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tamperWindowSeconds), tamperWindowSeconds, "授權窗不可小於 0 秒");
        }

        _doorId = doorId;
        _activeLow = activeLow;
        _heldSeconds = heldSeconds;
        _tamperWindowSeconds = tamperWindowSeconds;
    }

    public long DoorId => _doorId;

    public bool IsOpen { get; private set; }

    public DateTime? OpenedAtUtc => _openedAtUtc;

    /// <summary>門已開幾秒（未開回 null）。</summary>
    public int? OpenSecondsAt(DateTime nowUtc) =>
        _openedAtUtc is { } opened ? (int)Math.Max(0, Math.Round((nowUtc - opened).TotalSeconds)) : null;

    /// <summary>
    /// 餵入門磁 DI 的原始值（<paramref name="rawInput"/> 為 true 代表迴路導通；
    /// <c>activeLow</c> 時代表「未觸發」）。回傳這次邊緣產生的事件（可能 0～2 筆）。
    /// </summary>
    public IReadOnlyList<DoorIoEvent> OnDoorSensor(bool rawInput, DateTime nowUtc)
    {
        if (_lastSensorRaw == rawInput)
        {
            return Array.Empty<DoorIoEvent>();
        }

        _lastSensorRaw = rawInput;
        var open = _activeLow ? !rawInput : rawInput;
        if (open == IsOpen)
        {
            return Array.Empty<DoorIoEvent>();
        }

        if (open)
        {
            IsOpen = true;
            _openedAtUtc = nowUtc;
            _heldReported = false;
            var events = new List<DoorIoEvent>
            {
                new(DoorIoEventType.DoorOpen, _doorId, nowUtc),
            };
            if (!IsAuthorized(nowUtc))
            {
                events.Add(new DoorIoEvent(
                    DoorIoEventType.Tamper,
                    _doorId,
                    nowUtc,
                    Detail: _authorizedAtUtc is null ? "no-authorization" : "authorization-expired"));
            }

            return events;
        }

        IsOpen = false;
        var openSeconds = _openedAtUtc is { } opened
            ? (int)Math.Max(0, Math.Round((nowUtc - opened).TotalSeconds))
            : (int?)null;
        _openedAtUtc = null;
        _heldReported = false;
        return new[] { new DoorIoEvent(DoorIoEventType.DoorClosed, _doorId, nowUtc, openSeconds) };
    }

    /// <summary>
    /// 餵入出口按鈕 DI 的原始值（true＝按下）。上升沿回 <see cref="DoorIoEventType.ExitButton"/> 並視為授權開門。
    /// </summary>
    public IReadOnlyList<DoorIoEvent> OnExitButton(bool rawInput, DateTime nowUtc)
    {
        if (_lastExitRaw == rawInput)
        {
            return Array.Empty<DoorIoEvent>();
        }

        _lastExitRaw = rawInput;
        if (!rawInput)
        {
            return Array.Empty<DoorIoEvent>();
        }

        _authorizedAtUtc = nowUtc;
        return new[] { new DoorIoEvent(DoorIoEventType.ExitButton, _doorId, nowUtc) };
    }

    /// <summary>放行（刷卡放行、遠端開門）時呼叫：授權開門，不回事件。</summary>
    public void OnAuthorizedUnlock(DateTime nowUtc) => _authorizedAtUtc = nowUtc;

    /// <summary>
    /// 週期檢查：門開著且超過 <c>heldSeconds</c> 仍未關 → 只回一次 <see cref="DoorIoEventType.DoorHeld"/>。
    /// </summary>
    public IReadOnlyList<DoorIoEvent> Tick(DateTime nowUtc)
    {
        if (!IsOpen || _heldReported || _openedAtUtc is not { } opened)
        {
            return Array.Empty<DoorIoEvent>();
        }

        var elapsed = (nowUtc - opened).TotalSeconds;
        if (elapsed < _heldSeconds)
        {
            return Array.Empty<DoorIoEvent>();
        }

        _heldReported = true;
        return new[]
        {
            new DoorIoEvent(
                DoorIoEventType.DoorHeld,
                _doorId,
                nowUtc,
                OpenSeconds: (int)Math.Round(elapsed),
                Detail: "held"),
        };
    }

    private bool IsAuthorized(DateTime nowUtc) =>
        _authorizedAtUtc is { } at
        && nowUtc - at <= TimeSpan.FromSeconds(_tamperWindowSeconds)
        && nowUtc >= at;
}
