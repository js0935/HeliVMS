using System.Globalization;
using System.IO;

namespace HeliVMS.Storage;

/// <summary>健康檢查的磁碟資訊（§347）：資料庫所在磁碟的總量／可用量與可用百分比。</summary>
public sealed record SystemHealthDisk(
    string Name,
    string Format,
    long TotalBytes,
    long FreeBytes,
    double FreePercent);

/// <summary>健康檢查的錄影保留摘要（§347）：錄影根目錄用量與 segments 表 final 段統計。</summary>
public sealed record SystemHealthRetention(
    long? MinFreeBytes,
    long RecordingsBytes,
    int RecordingsFiles,
    int FinalSegments,
    DateTime? OldestSegmentStartUtc,
    DateTime? NewestSegmentStartUtc);

/// <summary>健康檢查的最近錯誤事件（§347）：來自 alarm_events（含 error／fail 或 critical 分級）。</summary>
public sealed record SystemHealthError(
    long Id,
    DateTime OccurredAtUtc,
    string EventType,
    string Priority,
    string Detail);

/// <summary>系統健康診斷報告（§347）：狀態、DB 大小、磁碟、錄影保留與最近錯誤事件。</summary>
public sealed record SystemHealthReport(
    string Status,
    string Database,
    int Channels,
    long DatabaseBytes,
    SystemHealthDisk Disk,
    SystemHealthRetention Recording,
    IReadOnlyList<SystemHealthError> RecentErrors,
    DateTime CheckedAtUtc);

/// <summary>
/// 系統健康診斷服務（§347）：彙整 <c>GET /api/health</c> 所需的磁碟空間、錄影保留、DB 大小與最近錯誤事件。
/// 不需硬體；錄影根目錄可由建構子指定或讀 <c>recording.root</c> 設定，未設定時退回 DB 旁的 recordings。
/// </summary>
public sealed class SystemHealthDiagnosticsService
{
    public const int DefaultRecentErrorLimit = 10;
    public const int MaxRecentErrorLimit = 50;

    private readonly SqliteStore _store;
    private readonly string? _recordingsRoot;

    public SystemHealthDiagnosticsService(SqliteStore store, string? recordingsRoot = null)
    {
        _store = store;
        _recordingsRoot = recordingsRoot;
    }

    public SystemHealthReport GetReport(int recentErrorLimit = DefaultRecentErrorLimit)
    {
        var limit = Math.Clamp(recentErrorLimit, 1, MaxRecentErrorLimit);
        var settings = new SettingsRepository(_store);
        var dbPath = _store.DatabasePath;

        var channels = _store.Query(
            "SELECT COUNT(*) FROM channels;",
            static r =>
            {
                r.Read();
                return r.GetInt32(0);
            });

        var databaseBytes = SumFileBytes(dbPath);
        var disk = BuildDisk(dbPath);
        var recording = BuildRetention(settings, dbPath);
        var errors = QueryRecentErrors(limit);

        return new SystemHealthReport(
            "ok",
            "ok",
            channels,
            databaseBytes,
            disk,
            recording,
            errors,
            DateTime.UtcNow);
    }

    private SystemHealthRetention BuildRetention(SettingsRepository settings, string dbPath)
    {
        var minFree = RecordingStorage.ParseMinFreeBytes(settings.Get(RecordingStorage.MinFreeSettingKey));
        var root = _recordingsRoot;
        if (string.IsNullOrWhiteSpace(root))
        {
            root = settings.Get(RecordingStorage.RootSettingKey);
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            var dbDir = Path.GetDirectoryName(dbPath);
            root = Path.Combine(string.IsNullOrWhiteSpace(dbDir) ? "." : dbDir, "recordings");
        }

        long bytes = 0;
        var files = 0;
        try
        {
            if (Directory.Exists(root))
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        bytes += new FileInfo(file).Length;
                        files++;
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        var (finalSegments, oldest, newest) = _store.Query(
            """
            SELECT COUNT(*), MIN(start_time), MAX(start_time)
            FROM segments WHERE status = 'final';
            """,
            static r =>
            {
                r.Read();
                return (
                    r.GetInt32(0),
                    r.IsDBNull(1) ? (DateTime?)null : SqliteStore.FromIso(r.GetString(1)),
                    r.IsDBNull(2) ? (DateTime?)null : SqliteStore.FromIso(r.GetString(2)));
            });

        return new SystemHealthRetention(minFree, bytes, files, finalSegments, oldest, newest);
    }

    private IReadOnlyList<SystemHealthError> QueryRecentErrors(int limit) => _store.Query(
        """
        SELECT e.id, e.start_time, e.event_type, COALESCE(t.priority, ''), COALESCE(e.detail, '')
        FROM alarm_events e
        LEFT JOIN alarm_triage t ON t.event_id = e.id
        WHERE lower(e.event_type) LIKE '%error%'
           OR lower(e.event_type) LIKE '%fail%'
           OR lower(COALESCE(e.detail, '')) LIKE '%error%'
           OR lower(COALESCE(e.detail, '')) LIKE '%fail%'
           OR t.priority = 'critical'
        ORDER BY e.start_time DESC, e.id DESC
        LIMIT $lim;
        """,
        static r =>
        {
            var rows = new List<SystemHealthError>();
            while (r.Read())
            {
                rows.Add(new SystemHealthError(
                    r.GetInt64(0),
                    SqliteStore.FromIso(r.GetString(1)),
                    r.GetString(2),
                    r.GetString(3),
                    r.GetString(4)));
            }

            return rows;
        },
        cmd => cmd.Parameters.AddWithValue("$lim", limit));

    private static SystemHealthDisk BuildDisk(string dbPath)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dbPath));
            if (!string.IsNullOrWhiteSpace(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                {
                    var total = drive.TotalSize;
                    var free = drive.AvailableFreeSpace;
                    var percent = total > 0 ? Math.Round(100.0 * free / total, 1) : 0;
                    return new SystemHealthDisk(drive.Name, drive.DriveFormat, total, free, percent);
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (ArgumentException)
        {
        }

        return new SystemHealthDisk(string.Empty, string.Empty, 0, 0, 0);
    }

    private static long SumFileBytes(string dbPath)
    {
        long total = 0;
        foreach (var path in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
        {
            try
            {
                if (File.Exists(path))
                {
                    total += new FileInfo(path).Length;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return total;
    }
}
