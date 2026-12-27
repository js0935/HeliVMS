using System.Diagnostics;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 留存清理的「不可以刪錯／不可以被一個壞檔卡死」邊界（§218）。
///
/// <para>
/// 上一批（§217 之前的 <see cref="RetentionServiceTests"/>）已經釘住「該刪誰、順序是什麼」；
/// 這裡補的是三條只有真實檔案系統才演得出來的錯誤路徑：被占用的檔案（IOException）、
/// 切換磁碟後留在舊根目錄的錄影（additionalRoots），以及快照目錄裡的目錄連結（reparse point）。
/// 全部不碰 ffmpeg、不碰硬體。
/// </para>
/// </summary>
public sealed class RetentionSafetyEdgeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _root;
    private readonly string _oldRoot;
    private readonly string _outside;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;

    public RetentionSafetyEdgeTests()
    {
        var tag = Guid.NewGuid().ToString("N");
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-retsafe-{tag}.db");
        _root = Path.Combine(Path.GetTempPath(), $"helivms-retsafe-root-{tag}");
        _oldRoot = Path.Combine(Path.GetTempPath(), $"helivms-retsafe-old-{tag}");
        _outside = Path.Combine(Path.GetTempPath(), $"helivms-retsafe-out-{tag}");
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_oldRoot);
        Directory.CreateDirectory(_outside);

        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _store.Execute(
            "INSERT OR IGNORE INTO channels (id, name, main_rtsp, recording_mode) VALUES (1, 'ch-1', 'rtsp://test/1', 0);");
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var dir in new[] { _root, _oldRoot, _outside })
        {
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch (IOException)
            {
            }
        }

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    /// <summary>
    /// 換過磁碟之後，舊根目錄上的錄影仍然要能被配額清理刪掉；否則那些檔案永遠佔著空間，
    /// 配額卻只算得到新根目錄，磁碟會一路滿到寫不進去。
    /// </summary>
    [Fact]
    public void 舊根目錄上的區段仍會被配額清理刪除()
    {
        var baseUtc = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var old = SeedFinal(baseUtc, 1000, Path.Combine(_oldRoot, "old-seg.mp4"));

        var service = new RetentionService(_segments, _root, additionalRoots: [_oldRoot]);
        var report = service.Apply(quotaBytes: 500, nowUtc: baseUtc.AddHours(1));

        Assert.Equal(1, report.DeletedSegments);
        Assert.Null(_segments.Get(old.Id));
        Assert.False(File.Exists(old.FilePath));
    }

    /// <summary>
    /// 舊根目錄清單是設定字串拆出來的：空白項目、重複（大小寫不同）都不能讓清理拋例外或重複計算。
    /// </summary>
    [Fact]
    public void 舊根目錄清單的空白與重複項目會被忽略()
    {
        var baseUtc = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var old = SeedFinal(baseUtc, 1000, Path.Combine(_oldRoot, "old-seg.mp4"));

        var service = new RetentionService(
            _segments,
            _root,
            additionalRoots: ["", "   ", _root.ToUpperInvariant(), _oldRoot, _oldRoot.ToUpperInvariant()]);
        var report = service.Apply(quotaBytes: 500, nowUtc: baseUtc.AddHours(1));

        Assert.Equal(1, report.DeletedSegments);
        Assert.False(File.Exists(old.FilePath));
    }

    /// <summary>
    /// 最舊的那個檔案被占用（播放器／防毒開著）時要跳過它、改刪下一個；
    /// 被占用的那一列必須留在索引與磁碟上（下一輪再試），不能「刪了索引但檔案還在」。
    /// </summary>
    [Fact]
    public void 最舊區段檔案被占用時跳過它並改刪下一個()
    {
        var baseUtc = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var oldest = SeedFinal(baseUtc, 1000, Path.Combine(_root, "oldest.mp4"));
        var middle = SeedFinal(baseUtc.AddHours(1), 1000, Path.Combine(_root, "middle.mp4"));
        var newest = SeedFinal(baseUtc.AddHours(2), 1000, Path.Combine(_root, "newest.mp4"));

        using (new FileStream(oldest.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var report = new RetentionService(_segments, _root)
                .Apply(quotaBytes: 1500, nowUtc: baseUtc.AddHours(3));

            // 3000 → 1500 以下要刪 2 個：被占用的最舊那個不算，改刪 middle 與 newest。
            Assert.Equal(2, report.DeletedSegments);
            Assert.NotNull(_segments.Get(oldest.Id));
            Assert.True(File.Exists(oldest.FilePath));
            Assert.Null(_segments.Get(middle.Id));
            Assert.Null(_segments.Get(newest.Id));
        }
    }

    /// <summary>
    /// 逾時的 <c>*.tmp</c> 被占用時要略過，不能讓整輪清理丟例外（否則配額清理就此中斷）。
    /// 解鎖之後下一輪就要清得掉。
    /// </summary>
    [Fact]
    public void 被占用的逾時暫存檔會略過且不讓清理失敗()
    {
        var now = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
        var tmp = Path.Combine(_root, "stale.tmp");
        File.WriteAllBytes(tmp, new byte[4]);
        File.SetLastWriteTimeUtc(tmp, now.AddHours(-1));
        var service = new RetentionService(_segments, _root);

        using (new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(0, service.PurgeStaleTmp(now));
            Assert.True(File.Exists(tmp));
        }

        File.SetLastWriteTimeUtc(tmp, now.AddHours(-1));
        Assert.Equal(1, service.PurgeStaleTmp(now));
        Assert.False(File.Exists(tmp));
    }

    /// <summary>
    /// 快照目錄裡的目錄連結（junction）不可以被跟進去：被連到的目錄可能不在錄影樹內，
    /// 跟進去刪就是「清理快照卻刪到別人的檔案」。這裡用真實的 NTFS junction 驗。
    /// </summary>
    [Fact]
    public void 快照目錄中的目錄連結不會被跟進去刪檔()
    {
        var snaps = Path.Combine(_root, "snapshots");
        Directory.CreateDirectory(snaps);
        var target = Path.Combine(_outside, "linked-target");
        Directory.CreateDirectory(target);
        var victim = Path.Combine(target, "old.jpg");
        File.WriteAllBytes(victim, new byte[4]);
        var link = Path.Combine(snaps, "link");
        Assert.True(TryMakeJunction(link, target), "無法建立目錄連結（mklink /J），此環境不支援");

        try
        {
            var report = new RetentionService(_segments, _root)
                .PurgeSnapshots(snaps, DateTime.UtcNow.AddDays(1));

            Assert.Equal(0, report.DeletedFiles);
            Assert.True(File.Exists(victim), "清理跟進了目錄連結，刪到錄影樹外的檔案");
        }
        finally
        {
            try { Directory.Delete(link); } catch (IOException) { }
        }
    }

    private static bool TryMakeJunction(string link, string target)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return false;
        }

        proc.WaitForExit(10000);
        return proc.ExitCode == 0 && Directory.Exists(link);
    }

    private (long Id, string FilePath) SeedFinal(DateTime startUtc, long sizeBytes, string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        File.WriteAllBytes(filePath, new byte[1]);
        var id = _segments.BeginSegment(1, "main", filePath, startUtc);
        _segments.CompleteSegment(id, startUtc.AddMinutes(10), sizeBytes, 600, "sha256");
        return (id, filePath);
    }
}
