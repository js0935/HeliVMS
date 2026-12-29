using System.Reflection;
using HeliVMS.Recording;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// <see cref="RetentionService"/> 的檔案例外與空路徑邊界（§328）：以鎖檔重現 IOException、
/// 以反射呼叫私有的刪檔判斷。
/// </summary>
public sealed class RetentionServiceEdgeTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _root;
    private readonly SqliteStore _store;
    private readonly SegmentRepository _segments;
    private readonly RetentionService _service;

    public RetentionServiceEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ret-edge-{Guid.NewGuid():N}.db");
        _root = Path.Combine(Path.GetTempPath(), $"helivms-ret-edge-root-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _segments = new SegmentRepository(_store);
        _service = new RetentionService(_segments, _root);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }

        if (Directory.Exists(_root))
        {
            try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void 清理過期快照遇到被鎖住的檔案會略過_解鎖後才刪除()
    {
        var snapshots = Path.Combine(_root, "snapshots");
        Directory.CreateDirectory(snapshots);
        var file = Path.Combine(snapshots, "old.bmp");
        File.WriteAllBytes(file, [1, 2, 3, 4]);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-30));
        var cutoff = DateTime.UtcNow.AddDays(-1);

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var blocked = _service.PurgeSnapshots(snapshots, cutoff);
            Assert.Equal(0, blocked.DeletedFiles);
            Assert.True(File.Exists(file));
        }

        var freed = _service.PurgeSnapshots(snapshots, cutoff);
        Assert.Equal(1, freed.DeletedFiles);
        Assert.Equal(4, freed.FreedBytes);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void 刪除區段檔遇到空路徑視為已刪除()
    {
        var method = typeof(RetentionService).GetMethod(
            "TryDeleteSegmentFile", BindingFlags.NonPublic | BindingFlags.Instance)!;

        Assert.Equal(true, method.Invoke(_service, [""]));
        Assert.Equal(true, method.Invoke(_service, ["   "]));

        var outside = Path.Combine(Path.GetTempPath(), $"helivms-ret-outside-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(outside, [1, 2, 3]);
        try
        {
            // 根目錄外的檔案一律拒絕刪除（避免資料庫被污染時刪到任意檔案）。
            Assert.Equal(false, method.Invoke(_service, [outside]));
            Assert.True(File.Exists(outside));
        }
        finally
        {
            try { File.Delete(outside); } catch (IOException) { }
        }
    }
}
