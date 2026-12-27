using HeliVMS.Qctek.Live;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>
/// 診斷日誌的頻道標籤（<see cref="QctekChannelLabels"/>，§219）。
///
/// <para>
/// 標籤只是日誌文字，但現場調閱 <c>helivms-qctek.log</c> 時它是唯一認得出「哪一台」的東西：
/// 名稱快照失敗（資料庫忙碌／頻道表正在改）必須回空陣列而不是讓連線失敗，越界與空白名稱
/// 則要退回 <c>#序號</c>——「不知道是哪一台」比顯示序號更難查。
/// </para>
/// </summary>
public class QctekChannelLabelsTests
{
    private sealed class NameContext(IReadOnlyList<string> names) : IQctekDeviceContext
    {
        public string ServerVersion => "QCV8001";

        public int ChannelCount => names.Count;

        public IReadOnlyList<string> ChannelNames => names;

        public int MaxStreams => 2;

        public bool HasVnc => false;

        public bool TryAuthenticate(string user, string password) => true;

        public bool IsKnownUser(string user) => true;

        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream) => null;

        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month) => new bool[31];

        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day) => new byte[768];

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc) => null;

        public DateTime? LatestRecordingUtc(int channelIndex) => null;

        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit) => QctekEventPage.Empty;

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => null;
    }

    private sealed class ThrowingContext : IQctekDeviceContext
    {
        public string ServerVersion => "QCV8001";

        public int ChannelCount => 2;

        public IReadOnlyList<string> ChannelNames => throw new InvalidOperationException("資料庫忙碌");

        public int MaxStreams => 2;

        public bool HasVnc => false;

        public bool TryAuthenticate(string user, string password) => true;

        public bool IsKnownUser(string user) => true;

        public IQctekLiveSource? CreateLiveSource(int channelIndex, int subStream) => null;

        public IReadOnlyList<bool> GetRecordingMonthDays(int channelIndex, int year, int month) => new bool[31];

        public IReadOnlyList<byte> GetRecordingDayHourMatrix(int year, int month, int day) => new byte[768];

        public QctekPlaybackSegment? FindSegmentFrom(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentCovering(int channelIndex, DateTime fromUtc) => null;

        public QctekPlaybackSegment? FindSegmentInHour(int channelIndex, DateTime hourStartUtc) => null;

        public DateTime? LatestRecordingUtc(int channelIndex) => null;

        public QctekEventPage SearchEvents(QctekEventSearchRequest query, int offset, int limit) => QctekEventPage.Empty;

        public IQctekLiveSource? CreatePlaybackSource(string filePath, double seekSeconds) => null;
    }

    [Fact]
    public void 名稱快照是複本且長度等於頻道數()
    {
        var labels = QctekChannelLabels.Snapshot(new NameContext(["攝影機001", "攝影機002"]));

        Assert.Equal(["攝影機001", "攝影機002"], labels);
    }

    [Fact]
    public void 名稱快照失敗時回空陣列且不讓連線失敗()
    {
        var labels = QctekChannelLabels.Snapshot(new ThrowingContext());

        Assert.Empty(labels);
    }

    [Fact]
    public void 標籤在沒有名稱時退回井號序號()
    {
        Assert.Equal("#3", QctekChannelLabels.Of(null, 3));
        Assert.Equal("#2", QctekChannelLabels.Of(["攝影機001"], 2));
        Assert.Equal("#-1", QctekChannelLabels.Of(["攝影機001"], -1));
    }

    [Fact]
    public void 標籤在名稱是空白時退回井號序號()
    {
        Assert.Equal("#1", QctekChannelLabels.Of(["攝影機001", "   "], 1));
        Assert.Equal("#0", QctekChannelLabels.Of([""], 0));
    }

    [Fact]
    public void 標籤在有名稱時就是攝影機名稱()
    {
        Assert.Equal("攝影機002", QctekChannelLabels.Of(["攝影機001", "攝影機002"], 1));
    }
}
