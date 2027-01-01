using HeliVMS.Storage;

namespace HeliVMS.Alarms;

/// <summary>
/// 門禁事件的發佈／訂閱匯流排（§441，設計見 docs/ACCESS-IO-MAP.md §4.1）。
/// <c>PongeeDoorMonitor</c> 寫入 <c>door_events</c> 後發佈，IO 觸發器引擎與地圖即時事件各自訂閱；
/// 任一訂閱者丟例外不影響其他訂閱者。
/// </summary>
public sealed class DoorEventBus
{
    private readonly object _gate = new();
    private readonly List<Action<DoorEvent>> _handlers = new();

    /// <summary>目前訂閱者數量（測試與診斷用）。</summary>
    public int HandlerCount
    {
        get
        {
            lock (_gate)
            {
                return _handlers.Count;
            }
        }
    }

    /// <summary>訂閱門禁事件；回傳的 <see cref="IDisposable"/> 釋放時取消訂閱。</summary>
    public IDisposable Subscribe(Action<DoorEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_gate)
        {
            _handlers.Add(handler);
        }

        return new Subscription(this, handler);
    }

    /// <summary>發佈一筆門禁事件（同步呼叫所有訂閱者；個別失敗吞掉，不影響其他人）。</summary>
    public void Publish(DoorEvent doorEvent)
    {
        ArgumentNullException.ThrowIfNull(doorEvent);
        Action<DoorEvent>[] snapshot;
        lock (_gate)
        {
            snapshot = _handlers.ToArray();
        }

        foreach (var handler in snapshot)
        {
            try
            {
                handler(doorEvent);
            }
            catch (Exception)
            {
                // 單一訂閱者失敗不能讓刷卡事件的後續處理（其他訂閱者／地圖／通知）一起中斷。
            }
        }
    }

    /// <summary>清掉所有訂閱者（視窗關閉或測試清理用）。</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _handlers.Clear();
        }
    }

    private void Remove(Action<DoorEvent> handler)
    {
        lock (_gate)
        {
            _handlers.Remove(handler);
        }
    }

    private sealed class Subscription : IDisposable
    {
        private readonly DoorEventBus _bus;
        private readonly Action<DoorEvent> _handler;
        private bool _disposed;

        public Subscription(DoorEventBus bus, Action<DoorEvent> handler)
        {
            _bus = bus;
            _handler = handler;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _bus.Remove(_handler);
        }
    }
}
