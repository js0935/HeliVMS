using System.Collections;
using System.Reflection;
using System.Text;
using HeliVMS.Recording;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// SegmentPacketTimes 的失敗與快取邊界（§327）：不合法路徑、ffprobe 逾時、快取超過上限。
/// 全都只該回空結果，不能把回放拖垮。
/// </summary>
[Collection(RecordingIoCollection.Name)]
public sealed class SegmentPacketTimesEdgeTests
{
    private static string NewDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-spt-edge-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void 不合法路徑的探測會回空而不是丟例外()
    {
        var result = SegmentPacketTimes.For("bad\0path");

        Assert.Empty(result.FrameTimes);
        Assert.Empty(result.Keyframes);
    }

    [Fact]
    public void ffprobe逾時會砍行程並回空()
    {
        var dir = NewDir();
        try
        {
            var file = Path.Combine(dir, "seg.mp4");
            File.WriteAllBytes(file, [0, 1, 2, 3]);
            var stub = Path.Combine(dir, "ffprobe.cmd");
            File.WriteAllText(stub, "@echo off\r\nping -n 30 127.0.0.1 >nul\r\n", Encoding.ASCII);

            var started = DateTime.UtcNow;
            var result = SegmentPacketTimes.Read(file, ffprobePath: stub, timeout: TimeSpan.FromMilliseconds(200));

            Assert.Empty(result.FrameTimes);
            Assert.Empty(result.Keyframes);
            Assert.True((DateTime.UtcNow - started).TotalSeconds < 10, "逾時應很快回來而不是等 ffprobe 自己結束");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void 快取超過上限會清空後重探()
    {
        var dir = NewDir();
        try
        {
            var file = Path.Combine(dir, "seg.mp4");
            File.WriteAllBytes(file, [0, 1, 2, 3]);

            var cacheField = typeof(SegmentPacketTimes).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static)!;
            var dict = (IDictionary)cacheField.GetValue(null)!;
            var entryType = cacheField.FieldType.GetGenericArguments()[1];
            var lazy = new Lazy<SegmentPacketTimes>(() => SegmentPacketTimes.Empty);
            var entry = Activator.CreateInstance(entryType, 1L, DateTime.UnixEpoch, lazy)!;
            for (var i = 0; i < 4097; i++)
            {
                dict[$"dummy-{i}"] = entry;
            }

            _ = SegmentPacketTimes.For(file);

            // 超過 4096 筆時 Cache.Clear()，之後只會留下這次探測的那一筆。
            Assert.True(dict.Count <= 2, $"快取超過上限應先清空（實際剩 {dict.Count} 筆）");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
