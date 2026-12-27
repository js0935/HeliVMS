using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 桌面與 Headless Agent 共用的資料契約（§225）：<see cref="SegmentQuery"/>、
/// <see cref="RecordingStallEvent"/>、<see cref="RecordingStateSnapshot"/>。
///
/// <para>
/// 這些 record 的欄位順序就是兩邊呼叫端的建構子位置參數——改順序或改預設值會在編譯期就抓到，
/// 但「預設值是什麼」與「值相等語意」只有測試釘得住（例如 <see cref="SegmentQuery.Status"/>
/// 省略時必須是 null＝不限狀態，否則查詢會悄悄少掉一半區段）。
/// </para>
/// </summary>
public class SharedModelContractTests
{
    [Fact]
    public void 區段查詢省略狀態時為不限狀態且相等語意依值()
    {
        var from = new DateTime(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);
        var to = from.AddHours(1);

        var query = new SegmentQuery(3, from, to);
        var same = new SegmentQuery(3, from, to, null);
        var filtered = new SegmentQuery(3, from, to, "final");

        Assert.Null(query.Status);
        Assert.Equal(query, same);
        Assert.NotEqual(query, filtered);
        Assert.Equal(3, query.ChannelId);
        Assert.Equal(from, query.FromUtc);
        Assert.Equal(to, query.ToUtc);
        Assert.Equal("final", filtered.Status);
    }

    [Fact]
    public void 錄影停滯事件與狀態快照保留所有欄位()
    {
        var at = new DateTime(2026, 12, 27, 3, 0, 0, DateTimeKind.Utc);
        var stall = new RecordingStallEvent(2, "連續失敗 3 次", "Connection refused", at);
        var snapshot = new RecordingStateSnapshot(
            ActiveChannelIds: [1, 2],
            LastError: "Connection refused",
            Activity: "錄影中",
            RecentStalls: [stall],
            CapturedAt: at);

        Assert.Equal(2, stall.ChannelId);
        Assert.Equal("連續失敗 3 次", stall.Message);
        Assert.Equal("Connection refused", stall.Failure);
        Assert.Equal(at, stall.Timestamp);

        Assert.Equal([1, 2], snapshot.ActiveChannelIds);
        Assert.Equal("Connection refused", snapshot.LastError);
        Assert.Equal("錄影中", snapshot.Activity);
        Assert.Single(snapshot.RecentStalls);
        Assert.Equal(stall, snapshot.RecentStalls[0]);
        Assert.Equal(at, snapshot.CapturedAt);
    }
}
