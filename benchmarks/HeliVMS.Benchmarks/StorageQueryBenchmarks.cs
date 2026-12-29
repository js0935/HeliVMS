using BenchmarkDotNet.Attributes;
using HeliVMS.Storage;

namespace HeliVMS.Benchmarks;

/// <summary>Storage 查詢基準（§342）：2000 筆進出記錄的查詢（含排序與 limit）。</summary>
[MemoryDiagnoser]
[ShortRunJob]
public class StorageQueryBenchmarks
{
    private string _dbPath = string.Empty;
    private SqliteStore _store = null!;
    private AccessDownloadJobRepository _jobs = null!;
    private long _deviceId;

    [GlobalSetup]
    public void Setup()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-bench-storage-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _deviceId = new AccessDeviceRepository(_store).Add("bench-device", "127.0.0.1");
        _jobs = new AccessDownloadJobRepository(_store);
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = Enumerable.Range(0, 2000)
            .Select(i => new AccessLoginRecordInput(
                $"C{i % 50:0000}",
                t0.AddMinutes(i),
                i % 2 == 0 ? "In" : "Out",
                (i % 4) + 1,
                "AA01"))
            .ToList();
        _jobs.ImportLoginRecords(_deviceId, null, rows);
    }

    [Benchmark]
    public int ListLoginRecords_2000Rows() => _jobs.ListLoginRecords(_deviceId, 100).Count;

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
