using HeliVMS.Devices.Pongee;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// Pongee 門禁控制器輪詢器（§84）：對每台控制器的每個啟用中的門輪流送 <c>&lt;05&gt;DOaa</c>，
/// 讀到刷卡記錄就寫進 <c>door_events</c>（含原始字串），讀到 <c>T&lt;04&gt;00</c> 就換下一道門。
/// <para>
/// 讀取是破壞性的（讀一筆少一筆），所以順序固定是「讀到 → 先落地 → 才讀下一筆」；
/// 任何失敗（逾時／斷線／未知回應）只記日誌並退避，不讓輪詢迴圈卡死。
/// </para>
/// </summary>
public sealed class PongeeDoorMonitor : IDisposable
{
    /// <summary>單次輪詢每道門最多讀幾筆，避免控制器一直回資料時把這一輪卡住。</summary>
    public const int MaxRecordsPerPoll = 50;

    /// <summary>刷卡事件實際新增進 <c>door_events</c> 後引發（§157；去重命中不引發）。</summary>
    public event EventHandler<DoorEvent>? EventInserted;

    /// <summary>退避上限：連續失敗時最多跳過幾個輪詢週期。</summary>
    public const int MaxBackoffTicks = 8;

    private readonly AccessDevice _device;
    private readonly IReadOnlyList<AccessDoor> _doors;
    private readonly IPongeeTransport _transport;
    private readonly DoorEventRepository _events;
    private readonly IPongeeRecordParser _parser;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _dedupeWindow;
    private readonly Action<string>? _log;
    private readonly AccessHeartbeatRepository? _heartbeats;
    private readonly AuditLogRepository? _audit;
    private readonly int _missedThreshold;
    private readonly Func<DateTime> _clock;
    private readonly AlarmEventRepository? _alarmEvents;
    private readonly Action<AlarmEventRecord>? _notify;
    private readonly DoorEventBus? _bus;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private System.Threading.Timer? _timer;
    private int _consecutiveFailures;
    private int _skipRemaining;
    private bool _disposed;

    public PongeeDoorMonitor(
        AccessDevice device,
        IReadOnlyList<AccessDoor> doors,
        IPongeeTransport transport,
        DoorEventRepository events,
        IPongeeRecordParser? parser = null,
        TimeSpan? dedupeWindow = null,
        Action<string>? log = null,
        AccessHeartbeatRepository? heartbeats = null,
        AuditLogRepository? audit = null,
        int missedThreshold = AccessHeartbeatPolicy.DefaultMissedThreshold,
        Func<DateTime>? clock = null,
        AlarmEventRepository? alarmEvents = null,
        Action<AlarmEventRecord>? notify = null,
        DoorEventBus? bus = null)
    {
        _device = device;
        _doors = doors;
        _transport = transport;
        _events = events;
        _parser = parser ?? new PongeeRawRecordParser();
        _timeout = TimeSpan.FromMilliseconds(Math.Max(1, device.TimeoutMs));
        _dedupeWindow = dedupeWindow ?? TimeSpan.FromSeconds(5);
        _log = log;
        _heartbeats = heartbeats;
        _audit = audit;
        _missedThreshold = Math.Max(1, missedThreshold);
        _clock = clock ?? (static () => DateTime.UtcNow);
        _alarmEvents = alarmEvents;
        _notify = notify;
        _bus = bus;
    }

    /// <summary>開始依 <c>poll_ms</c> 週期輪詢（重複呼叫不會多開計時器）。</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_timer is not null)
        {
            return;
        }

        var period = Math.Max(1, _device.PollMs);
        _timer = new System.Threading.Timer(
            static state => _ = ((PongeeDoorMonitor)state!).TickAsync(),
            this,
            period,
            period);
    }

    /// <summary>停止輪詢（計時器可再被 <see cref="Start"/> 重建）。</summary>
    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    /// <summary>
    /// 跑一輪輪詢：回傳這一輪實際新增的刷卡事件數。
    /// 連續失敗會退避（最多跳過 <see cref="MaxBackoffTicks"/> 個週期），成功一次即歸零。
    /// </summary>
    public async Task<int> PollOnceAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return 0;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_skipRemaining > 0)
            {
                _skipRemaining--;
                return 0;
            }

            var inserted = 0;
            var failed = false;
            var anyResponse = false;
            var attempted = 0;
            string? lastError = null;
            foreach (var door in _doors.Where(d => d.Enabled).OrderBy(d => d.Address))
            {
                if (failed)
                {
                    break;
                }

                attempted++;
                var address = (byte)door.Address;
                var doorOk = false;
                string? doorError = null;
                for (var i = 0; i < MaxRecordsPerPoll; i++)
                {
                    string line;
                    try
                    {
                        line = await _transport
                            .ExchangeAsync(PongeeFrame.ReadRequest(address), _timeout, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        doorError = ex.Message;
                        lastError = ex.Message;
                        _log?.Invoke($"門禁 {_device.Name} 位址 {address:00} 讀取失敗：{ex.Message}");
                        failed = true;
                        break;
                    }

                    if (string.IsNullOrEmpty(line))
                    {
                        // 空回應不是「無資料」——連一個位元組都沒有，控制器沒有回應（§154 心跳算失敗）。
                        doorError = "控制器回應空白";
                        lastError = doorError;
                        _log?.Invoke($"門禁 {_device.Name} 位址 {address:00} 回應空白");
                        break;
                    }

                    anyResponse = true;
                    var response = PongeeResponse.TryParse(line);
                    if (response is null)
                    {
                        doorError = "回應無法解析";
                        lastError = doorError;
                        break;
                    }

                    if (response.Kind == PongeeResponseKind.NoData)
                    {
                        doorOk = true;
                        break;
                    }

                    if (response.Kind != PongeeResponseKind.Record)
                    {
                        if (response.Kind == PongeeResponseKind.Ack)
                        {
                            doorOk = true;
                        }
                        else
                        {
                            doorError = $"未知回應：{line}";
                            lastError = doorError;
                        }

                        _log?.Invoke($"門禁 {_device.Name} 位址 {address:00} 回應非刷卡記錄：{line}");
                        break;
                    }

                    doorOk = true;
                    var record = _parser.Parse(line);
                    var direction = record.Direction is "In" or "Out" ? record.Direction : door.DefaultDirection;
                    var occurredAt = DateTime.UtcNow;
                    var (eventId, added) = _events.InsertDedupe(
                        (int)_device.Id,
                        (int)door.Id,
                        record.CardId,
                        direction,
                        record.Granted,
                        record.Reason,
                        occurredAt,
                        record.Raw,
                        _dedupeWindow);
                    if (added)
                    {
                        inserted++;
                        var doorEvent = new DoorEvent(
                            eventId,
                            (int)_device.Id,
                            (int)door.Id,
                            record.CardId,
                            direction,
                            record.Granted,
                            record.Reason,
                            occurredAt,
                            record.Raw);
                        // §157：刷卡事件新增時通知宿主（門→攝影機頻道連動錄影／截圖／書籤）。
                        EventInserted?.Invoke(this, doorEvent);
                        // §442：同一個事件也發佈到事件匯流排（IO 觸發器引擎／地圖即時事件訂閱）。
                        _bus?.Publish(doorEvent);
                    }
                }

                RecordHeartbeat(
                    AccessHeartbeatKind.Door,
                    door.Id,
                    doorOk,
                    doorError,
                    $"門禁 {_device.Name} 位址 {address:00} 刷卡機");
            }

            if (attempted > 0)
            {
                // 控制器心跳看「這一輪有沒有收到任何可辨識的回應」：一道門逾時但另一道門有回，
                // 控制器本身還活著；全部沒回應才算控制器離線（例外若發生在第一道門就沒有任何回應）。
                var deviceOk = anyResponse;
                var deviceError = anyResponse
                    ? null
                    : failed ? lastError ?? "讀取失敗" : "控制器沒有回應";
                RecordHeartbeat(
                    AccessHeartbeatKind.Device,
                    _device.Id,
                    deviceOk,
                    deviceError,
                    $"門禁 {_device.Name} 控制器");
            }

            if (failed)
            {
                _consecutiveFailures++;
                _skipRemaining = Math.Min(_consecutiveFailures, MaxBackoffTicks);
            }
            else
            {
                _consecutiveFailures = 0;
            }

            return inserted;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        // 不處置 _gate：正在進行中的輪詢會在 finally 呼叫 Release()，對已處置的 SemaphoreSlim
        // 會擲 ObjectDisposedException 並從輪詢工作冒出去。SemaphoreSlim 沒有 WaitHandle 時
        // 不需要處置（GC 即可），留著它比關機時炸一個例外安全。
        // 傳輸由本監看器負責釋放：PongeeAccessHost 每次 RefreshAndStart 都新建一個，
        // 不釋放就會在設定中心每次改設定時漏一條 TCP 連線。
        _transport.Dispose();
    }

    /// <summary>
    /// 記錄一次心跳；只有狀態轉換（上線／離線）才寫日誌與稽核（§154），避免每輪輪詢都洗一筆。
    /// </summary>
    private void RecordHeartbeat(AccessHeartbeatKind kind, long targetId, bool ok, string? error, string label)
    {
        if (_heartbeats is null)
        {
            return;
        }

        var now = _clock();
        var transition = _heartbeats.Record(kind, targetId, ok, now, error, _missedThreshold);
        if (transition == AccessHeartbeatTransition.None)
        {
            return;
        }

        var online = transition == AccessHeartbeatTransition.CameOnline;
        var detail = online
            ? $"{label} 心跳上線"
            : $"{label} 心跳離線{(string.IsNullOrWhiteSpace(error) ? string.Empty : $"：{error}")}";
        _log?.Invoke(detail);
        _audit?.Record(
            "system",
            online ? "access.heartbeat.online" : "access.heartbeat.offline",
            AuditCategories.Access,
            targetType: kind == AccessHeartbeatKind.Device ? "access_device" : "access_door",
            targetId: targetId,
            detail: detail);
        WriteHeartbeatAlarm(kind, targetId, online, label, now, error);
    }

    /// <summary>
    /// 把心跳轉換寫成事件中心事件並送通知（§155）。寫入失敗只記日誌——心跳本身不能因為
    /// 事件表寫不進去而讓輪詢中斷。
    /// </summary>
    private void WriteHeartbeatAlarm(
        AccessHeartbeatKind kind,
        long targetId,
        bool online,
        string name,
        DateTime atUtc,
        string? error)
    {
        if (_alarmEvents is null && _notify is null)
        {
            return;
        }

        try
        {
            var record = AccessHeartbeatAlarm.Build(kind, targetId, online, name, atUtc, error);
            if (_alarmEvents is not null)
            {
                var id = _alarmEvents.Insert(null, record.EventType, record.StartUtc, null, record.Detail);
                record = AccessHeartbeatAlarm.Build(kind, targetId, online, name, atUtc, error, id);
            }

            _notify?.Invoke(record);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"{name} 心跳事件寫入失敗：{ex.Message}");
        }
    }

    private async Task TickAsync()
    {
        try
        {
            await PollOnceAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"門禁 {_device.Name} 輪詢例外：{ex.Message}");
        }
    }
}
