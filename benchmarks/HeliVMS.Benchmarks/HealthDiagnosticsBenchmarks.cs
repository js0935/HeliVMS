using BenchmarkDotNet.Attributes;
using HeliVMS.Storage;

namespace HeliVMS.Benchmarks;

/// <summary>健康診斷查詢基準（§350）：200 筆 alarm_events 下 <see cref="SystemHealthDiagnosticsService.GetReport"/> 的彙整成本。</summary>
[MemoryDiagnoser]
[ShortRunJob]
public class HealthDiagnosticsBenchmarks
{
    private string _dbPath = string.Empty;
    private string _recordingsDir = string.Empty;
    private SqliteStore _store = null!;
    private SystemHealthDiagnosticsService _service = null!;

    [GlobalSetup]
    public void Setup()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-bench-health-{Guid.NewGuid():N}.db");
        _recordingsDir = Path.Combine(Path.GetTempPath(), $"helivms-bench-health-rec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_recordingsDir);
        File.WriteAllBytes(Path.Combine(_recordingsDir, "bench.mp4"), new byte[1024]);

        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        new ChannelRepository(_store).Add("bench-ch", "rtsp://127.0.0.1/bench");
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 200; i++)
        {
            _store.Execute(
                "INSERT INTO alarm_events (channel_id, event_type, start_time, detail) VALUES (NULL, $t, $s, $d);",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$t", i % 5 == 0 ? "recording_error" : "motion_detected");
                    cmd.Parameters.AddWithValue("$s", SqliteStore.Iso(t0.AddMinutes(i)));
                    cmd.Parameters.AddWithValue("$d", "bench detail");
                });
        }

        _service = new SystemHealthDiagnosticsService(_store, _recordingsDir);
    }

    [Benchmark]
    public int GetReport() => _service.GetReport().RecentErrors.Count;

    [GlobalCleanup]
    public void Cleanup()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        try { Directory.Delete(_recordingsDir, recursive: true); } catch { }
    }
}
