using System.Threading.Channels;

namespace HeliVMS.Shared;

/// <summary>
/// Fan-out for live alert/board updates (M118, section 14.3).
/// WebApi serves it over <c>/api/alerts/ws</c>; the desktop app uses the same type
/// in-process so the alarm windows refresh on push instead of waiting for a poll.
/// </summary>
public sealed record AlertUpdate(string Kind, long EventId, string? Status = null, string? Priority = null);

/// <summary>
/// Pub/sub relay between alarm mutations and subscribed consumers.
/// Publishers call <see cref="Publish"/>; consumers opt in through <see cref="Subscribe"/>.
/// </summary>
public sealed class AlertBroadcastHub
{
    private readonly object _gate = new();
    private readonly List<ChannelWriter<AlertUpdate>> _writers = new();

    /// <summary>每個訂閱者最多積壓幾則更新（超過就丟最舊的）。</summary>
    /// <remarks>
    /// §136：原本用 <c>CreateUnbounded</c>——一個停住不讀的訂閱者（WebSocket 半開、
    /// 瀏覽器分頁被凍結）會讓 <see cref="Publish"/> 一直往它的通道塞，記憶體無界成長。
    /// 警報更新是「最新狀態」語意（ack／處置），丟最舊的比拖垮整個服務好。
    /// </remarks>
    public const int SubscriberCapacity = 256;

    public IDisposable Subscribe(out ChannelReader<AlertUpdate> reader)
    {
        var channel = Channel.CreateBounded<AlertUpdate>(new BoundedChannelOptions(SubscriberCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        reader = channel.Reader;
        lock (_gate)
        {
            _writers.Add(channel.Writer);
        }

        return new Lease(channel.Writer, this);
    }

    public void Publish(AlertUpdate update)
    {
        ChannelWriter<AlertUpdate>[] snapshot;
        lock (_gate)
        {
            snapshot = _writers.ToArray();
        }

        foreach (var writer in snapshot)
        {
            writer.TryWrite(update);
        }
    }

    private void Remove(ChannelWriter<AlertUpdate> writer)
    {
        lock (_gate)
        {
            _writers.Remove(writer);
        }

        writer.TryComplete();
    }

    private sealed class Lease : IDisposable
    {
        private readonly ChannelWriter<AlertUpdate> _writer;
        private readonly AlertBroadcastHub _owner;
        private bool _disposed;

        public Lease(ChannelWriter<AlertUpdate> writer, AlertBroadcastHub owner)
        {
            _writer = writer;
            _owner = owner;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner.Remove(_writer);
        }
    }
}