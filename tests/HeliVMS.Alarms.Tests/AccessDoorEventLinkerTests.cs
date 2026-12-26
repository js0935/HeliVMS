using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 刷卡事件→攝影機連動（§157）：門綁定頻道時觸發事件錄影、截圖與回放書籤；沒綁定時什麼都不做。
/// </summary>
public sealed class AccessDoorEventLinkerTests
{
    private static readonly DateTime T0 = new(2026, 12, 19, 18, 5, 9, DateTimeKind.Utc);

    private static DoorEvent Event(bool granted = true, string reason = "ok") =>
        new(11, 1, 3, "ABCDEFG695L", "In", granted, reason, T0, "RAW");

    private static VideoFrame Frame() => new()
    {
        Width = 4,
        Height = 4,
        Pixels = new byte[4 * 4 * 3],
        TimestampUtc = T0,
    };

    [Fact]
    public void 門沒有綁定攝影機頻道時不觸發任何連動()
    {
        var calls = new List<string>();
        var linker = new AccessDoorEventLinker(
            triggerRecording: _ => calls.Add("record"),
            captureSnapshot: _ => { calls.Add("snapshot"); return "x.bmp"; },
            addBookmark: (_, _, _) => { calls.Add("bookmark"); return 1; });

        var result = linker.Link(Event(), cameraChannelId: null);

        Assert.Empty(calls);
        Assert.False(result.Linked);
        Assert.Equal(AccessDoorEventLinkResult.None, result);

        var invalid = linker.Link(Event(), cameraChannelId: 0);
        Assert.Empty(calls);
        Assert.False(invalid.Linked);
    }

    [Fact]
    public void 門綁定頻道時會觸發錄影截圖與書籤()
    {
        var recorded = new List<int>();
        var snapshots = new List<int>();
        var bookmarks = new List<(int Channel, DateTime At, string Note)>();
        var linker = new AccessDoorEventLinker(
            triggerRecording: recorded.Add,
            captureSnapshot: id => { snapshots.Add(id); return "snap.bmp"; },
            addBookmark: (id, at, note) => { bookmarks.Add((id, at, note)); return 42; });

        var result = linker.Link(Event(), cameraChannelId: 5);

        Assert.True(result.Linked);
        Assert.Equal(5, result.ChannelId);
        Assert.True(result.RecordingTriggered);
        Assert.Equal("snap.bmp", result.SnapshotPath);
        Assert.Equal(42, result.BookmarkId);
        Assert.Equal([5], recorded);
        Assert.Equal([5], snapshots);
        var bookmark = Assert.Single(bookmarks);
        Assert.Equal(5, bookmark.Channel);
        Assert.Equal(T0, bookmark.At);
        Assert.Equal("門禁刷卡：卡號 ABCDEFG695L In 放行（ok）", bookmark.Note);
    }

    [Fact]
    public void 截圖沒有影格時仍觸發錄影與書籤()
    {
        var recorded = new List<int>();
        var bookmarked = false;
        var linker = new AccessDoorEventLinker(
            triggerRecording: recorded.Add,
            captureSnapshot: _ => null,
            addBookmark: (_, _, _) => { bookmarked = true; return 7; });

        var result = linker.Link(Event(), cameraChannelId: 3);

        Assert.Null(result.SnapshotPath);
        Assert.Equal(7, result.BookmarkId);
        Assert.Equal([3], recorded);
        Assert.True(bookmarked);
    }

    [Fact]
    public void 書籤備註會標示拒絕與原因()
    {
        var note = AccessDoorEventLinker.BuildNote(Event(granted: false, reason: "expired"));

        Assert.Equal("門禁刷卡：卡號 ABCDEFG695L In 拒絕（expired）", note);
    }

    [Fact]
    public void 刷卡截圖檔名以access_door開頭且壞影格不寫檔()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"helivms-access-snap-{Guid.NewGuid():N}");
        try
        {
            var path = AccessEventSnapshotWriter.TrySave(
                Frame(), dir, doorId: 3, channelId: 5, new DateTime(2026, 12, 19, 18, 5, 9));

            Assert.NotNull(path);
            Assert.Equal("access-door-3-ch005-20261219-180509.bmp", Path.GetFileName(path));
            Assert.True(File.Exists(path));
            Assert.True(new FileInfo(path!).Length > 54);

            Assert.Null(AccessEventSnapshotWriter.TrySave(null, dir, 3, 5, DateTime.Now));
            var broken = new VideoFrame { Width = 4, Height = 4, Pixels = new byte[3], TimestampUtc = T0 };
            Assert.Null(AccessEventSnapshotWriter.TrySave(broken, dir, 3, 5, DateTime.Now));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
