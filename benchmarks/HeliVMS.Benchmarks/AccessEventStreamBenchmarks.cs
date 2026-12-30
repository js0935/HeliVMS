using BenchmarkDotNet.Attributes;
using HeliVMS.Storage;

namespace HeliVMS.Benchmarks;

/// <summary>
/// 事件串流基準（§350）：`/api/access/events/ws` 每個輪詢週期在 DB 端的工作
/// （<see cref="DoorEventRepository.MaxId"/> 與 <see cref="DoorEventRepository.ListAfterId"/>），
/// 不含 WebSocket I/O；1000 筆 door_events 下的閒置（0 筆）與積壓（100 筆）成本。
/// </summary>
[MemoryDiagnoser]
[ShortRunJob]
public class AccessEventStreamBenchmarks
{
    private string _dbPath = string.Empty;
    private SqliteStore _store = null!;
    private DoorEventRepository _events = null!;
    private long _maxId;

    [GlobalSetup]
    public void Setup()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-bench-stream-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new DoorEventRepository(_store);
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 1000; i++)
        {
            _events.Insert(1, 1, $"C{i % 100:0000}", i % 2 == 0 ? "In" : "Out", true, "ok", t0.AddSeconds(i));
        }

        _maxId = _events.MaxId();
    }

    [Benchmark]
    public long MaxId() => _events.MaxId();

    [Benchmark]
    public int ListAfterId_Idle() => _events.ListAfterId(_maxId, 100).Count;

    [Benchmark]
    public int ListAfterId_Backlog100() => _events.ListAfterId(_maxId - 100, 100).Count;

    [GlobalCleanup]
    public void Cleanup()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }
}
