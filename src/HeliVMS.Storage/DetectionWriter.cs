using System.Collections.Concurrent;
using HeliVMS.Shared.Models;

namespace HeliVMS.Storage;

/// <summary>
/// AI 偵測高頻寫入管線：佇列接收（非阻塞）＋定時批次 flush 至 detections 表，
/// 降低 UI/推理執行緒與 SQLite 之間的耦合與鎖競爭。
/// </summary>
public sealed class DetectionWriter : IDisposable
{
    private readonly DetectionRepository _repo;
    private readonly ConcurrentQueue<DetectionRecord> _queue = new();
    private readonly object _flushGate = new();
    private readonly System.Threading.Timer _timer;
    private readonly TimeSpan _flushInterval;
    private readonly int _batchSize;
    private bool _disposed;

    public DetectionWriter(SqliteStore store, TimeSpan? flushInterval = null, int batchSize = 256)
    {
        _repo = new DetectionRepository(store);
        _flushInterval = flushInterval ?? TimeSpan.FromSeconds(2);
        _batchSize = batchSize;
        _timer = new System.Threading.Timer(_ => Flush(), null, _flushInterval, _flushInterval);
    }

    public long PendingCount => _queue.Count;

    /// <summary>將一筆偵測放入佇列（執行緒安全；呼叫端勿在 UI 執行緒做重工作）。</summary>
    public void Enqueue(DetectionRecord record)
    {
        if (_disposed)
        {
            return;
        }

        _queue.Enqueue(record);
    }

    /// <summary>同幀多筆批次入佇列。</summary>
    public void EnqueueRange(IEnumerable<DetectionRecord> records)
    {
        foreach (var r in records)
        {
            Enqueue(r);
        }
    }

    /// <summary>立即寫空佇列（斷言/交付前呼叫；批次上限控制單一交易大小）。</summary>
    /// <remarks>
    /// §136：原本是「還有東西就遞迴呼叫自己」——高流量時積壓幾萬筆就是幾萬層遞迴，
    /// 會把堆疊打爆（StackOverflowException 無法攔截，行程直接死）。改成迴圈，
    /// 並用鎖序列化計時器回呼與外部呼叫的並發 flush（否則兩邊會同時寫同一張表）。
    /// </remarks>
    public void Flush()
    {
        lock (_flushGate)
        {
            while (!_queue.IsEmpty)
            {
                var batch = new List<DetectionRecord>(_batchSize);
                while (batch.Count < _batchSize && _queue.TryDequeue(out var r))
                {
                    batch.Add(r);
                }

                if (batch.Count == 0)
                {
                    break;
                }

                _repo.AddBatch(batch);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Dispose();
        Flush();
    }
}