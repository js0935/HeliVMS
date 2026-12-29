using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §347 系統健康診斷：磁碟空間、錄影保留、DB 大小與最近錯誤事件的彙整與邊界。
/// </summary>
public sealed class SystemHealthDiagnosticsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly string _recordingsDir;

    public SystemHealthDiagnosticsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-health-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        new ChannelRepository(_store).Add("ch-1", "rtsp://test/1");
        _recordingsDir = Path.Combine(Path.GetTempPath(), $"helivms-health-rec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_recordingsDir);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        try { Directory.Delete(_recordingsDir, recursive: true); } catch { }
    }

    private void InsertAlarm(string eventType, DateTime startUtc, string? detail = null, string? priority = null)
    {
        _store.Execute(
            "INSERT INTO alarm_events (channel_id, event_type, start_time, detail) VALUES (1, $t, $s, $d);",
            cmd =>
            {
                cmd.Parameters.AddWithValue("$t", eventType);
                cmd.Parameters.AddWithValue("$s", SqliteStore.Iso(startUtc));
                cmd.Parameters.AddWithValue("$d", (object?)detail ?? DBNull.Value);
            });
        if (priority is not null)
        {
            var id = _store.Query("SELECT last_insert_rowid();", static r => r.Read() ? r.GetInt64(0) : 0);
            _store.Execute(
                "INSERT INTO alarm_triage (event_id, priority, updated_at) VALUES ($id, $p, $u);",
                cmd =>
                {
                    cmd.Parameters.AddWithValue("$id", id);
                    cmd.Parameters.AddWithValue("$p", priority);
                    cmd.Parameters.AddWithValue("$u", SqliteStore.Iso(startUtc));
                });
        }
    }

    [Fact]
    public void 健康報告含資料庫大小磁碟與錄影保留統計()
    {
        var settings = new SettingsRepository(_store);
        settings.Set(RecordingStorage.MinFreeSettingKey, "1048576");
        File.WriteAllBytes(Path.Combine(_recordingsDir, "a.mp4"), new byte[100]);
        File.WriteAllBytes(Path.Combine(_recordingsDir, "b.mp4"), new byte[250]);

        var segments = new SegmentRepository(_store);
        var t0 = new DateTime(2026, 12, 30, 1, 0, 0, DateTimeKind.Utc);
        var s1 = segments.BeginSegment(1, "main", Path.Combine(_recordingsDir, "a.mp4"), t0);
        segments.CompleteSegment(s1, t0.AddSeconds(10), 100, 10, "aa");
        var s2 = segments.BeginSegment(1, "main", Path.Combine(_recordingsDir, "b.mp4"), t0.AddMinutes(1));
        segments.CompleteSegment(s2, t0.AddMinutes(1).AddSeconds(10), 250, 10, "bb");

        var report = new SystemHealthDiagnosticsService(_store, _recordingsDir).GetReport();

        Assert.Equal("ok", report.Status);
        Assert.Equal("ok", report.Database);
        Assert.Equal(1, report.Channels);
        Assert.True(report.DatabaseBytes > 0, "DB 大小應大於 0");
        Assert.True(report.Disk.TotalBytes > 0, "磁碟總量應大於 0");
        Assert.True(report.Disk.FreeBytes >= 0);
        Assert.InRange(report.Disk.FreePercent, 0, 100);
        Assert.False(string.IsNullOrWhiteSpace(report.Disk.Name));

        Assert.Equal(1048576, report.Recording.MinFreeBytes);
        Assert.Equal(2, report.Recording.RecordingsFiles);
        Assert.Equal(350, report.Recording.RecordingsBytes);
        Assert.Equal(2, report.Recording.FinalSegments);
        Assert.Equal(t0, report.Recording.OldestSegmentStartUtc);
        Assert.Equal(t0.AddMinutes(1), report.Recording.NewestSegmentStartUtc);
        Assert.Empty(report.RecentErrors);
    }

    [Fact]
    public void 健康報告列出最近錯誤事件並限制筆數()
    {
        var t0 = new DateTime(2026, 12, 30, 2, 0, 0, DateTimeKind.Utc);
        InsertAlarm("motion_detected", t0);
        InsertAlarm("recording_error", t0.AddMinutes(1), "ffmpeg failed");
        InsertAlarm("camera_fail", t0.AddMinutes(2));
        InsertAlarm("tamper", t0.AddMinutes(3), "cover", priority: "critical");

        var service = new SystemHealthDiagnosticsService(_store, _recordingsDir);
        var all = service.GetReport();
        Assert.Equal(3, all.RecentErrors.Count);
        Assert.Equal("tamper", all.RecentErrors[0].EventType);
        Assert.Equal("critical", all.RecentErrors[0].Priority);
        Assert.Equal("camera_fail", all.RecentErrors[1].EventType);
        Assert.Equal("recording_error", all.RecentErrors[2].EventType);
        Assert.Equal("ffmpeg failed", all.RecentErrors[2].Detail);

        var limited = service.GetReport(recentErrorLimit: 2);
        Assert.Equal(2, limited.RecentErrors.Count);
        Assert.Equal("tamper", limited.RecentErrors[0].EventType);

        var clamped = service.GetReport(recentErrorLimit: 0);
        Assert.Single(clamped.RecentErrors);
    }

    [Fact]
    public void 健康報告在錄影目錄不存在時仍回報零統計()
    {
        var missingRoot = Path.Combine(Path.GetTempPath(), $"helivms-health-missing-{Guid.NewGuid():N}");
        var report = new SystemHealthDiagnosticsService(_store, missingRoot).GetReport();

        Assert.Equal("ok", report.Status);
        Assert.Equal(0, report.Recording.RecordingsFiles);
        Assert.Equal(0, report.Recording.RecordingsBytes);
        Assert.Equal(0, report.Recording.FinalSegments);
        Assert.Null(report.Recording.OldestSegmentStartUtc);
        Assert.Null(report.Recording.NewestSegmentStartUtc);
        Assert.Equal(RecordingStorage.DefaultMinFreeBytes, report.Recording.MinFreeBytes);
    }
}
