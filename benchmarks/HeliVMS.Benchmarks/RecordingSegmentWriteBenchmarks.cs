using BenchmarkDotNet.Attributes;
using HeliVMS.Storage;

namespace HeliVMS.Benchmarks;

/// <summary>錄影段寫入基準（§342）：開啟區段（tmp）並完成區段（final）的 SQLite 寫入。</summary>
[MemoryDiagnoser]
[ShortRunJob]
public class RecordingSegmentWriteBenchmarks
{
    private string _dbPath = string.Empty;
    private SqliteStore _store = null!;
    private SegmentRepository _segments = null!;
    private long _counter;
    private int _channelId;

    [GlobalSetup]
    public void Setup()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-bench-segment-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _channelId = new ChannelRepository(_store).Add("bench-channel", "rtsp://127.0.0.1/bench");
        _segments = new SegmentRepository(_store);
    }

    [Benchmark]
    public long BeginAndCompleteSegment()
    {
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(_counter * 10);
        _counter++;
        var id = _segments.BeginSegment(_channelId, "main", $"/tmp/helivms-bench-{_counter}.mp4", start);
        _segments.CompleteSegment(id, start.AddSeconds(10), 1024 * 1024, 10, "abc");
        return id;
    }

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
