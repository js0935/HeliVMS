using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 進出報表（考勤）彙總（§179，純函式）：依本地日期＋卡號分組、首次進／最後出、進出次數、
/// 被拒次數與在場分鐘；本地日期切日由 utcOffset 決定。
/// </summary>
public sealed class AccessAttendanceTests
{
    private static DoorEvent Ev(string card, string direction, bool granted, DateTime atUtc) =>
        new(0, 1, 1, card, direction, granted, granted ? "ok" : "denied", atUtc);

    [Fact]
    public void 依卡號與本地日期分組算出首次進最後出與在場分鐘()
    {
        var t0 = new DateTime(2024, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        var events = new[]
        {
            Ev("C1", "In", true, t0),
            Ev("C1", "Out", true, t0.AddHours(4)),
            Ev("C1", "In", true, t0.AddHours(6)),
            Ev("C1", "Out", true, t0.AddHours(8)),
            Ev("C1", "In", false, t0.AddHours(9)),
            Ev("C2", "In", true, t0.AddHours(2)),
        };

        var days = AccessAttendancePolicy.Build(events, TimeSpan.Zero);

        Assert.Equal(2, days.Count);
        var c1 = days.Single(d => d.CardId == "C1");
        Assert.Equal("2024-05-10", c1.Date);
        Assert.Equal(t0, c1.FirstInUtc);
        Assert.Equal(t0.AddHours(8), c1.LastOutUtc);
        Assert.Equal(2, c1.InCount);
        Assert.Equal(2, c1.OutCount);
        Assert.Equal(1, c1.DeniedCount);
        Assert.Equal(480, c1.SpanMinutes);

        var c2 = days.Single(d => d.CardId == "C2");
        Assert.Equal(1, c2.InCount);
        Assert.Equal(0, c2.OutCount);
        Assert.Null(c2.LastOutUtc);
        Assert.Null(c2.SpanMinutes);
    }

    [Fact]
    public void 時區位移決定本地日期切日且只有出時沒有在場分鐘()
    {
        // UTC 2024-05-10 23:30，位移 +1 小時 → 本地 2024-05-11 00:30。
        var late = new DateTime(2024, 5, 10, 23, 30, 0, DateTimeKind.Utc);
        var days = AccessAttendancePolicy.Build(
            new[]
            {
                Ev("C1", "In", true, late),
                Ev("C1", "Out", true, late.AddMinutes(30)),
                Ev("C3", "Out", true, late.AddHours(2)),
            },
            TimeSpan.FromHours(1));

        var c1 = days.Single(d => d.CardId == "C1");
        Assert.Equal("2024-05-11", c1.Date);
        Assert.Equal(30, c1.SpanMinutes);

        // 只有出沒有進：在場分鐘為 null，出次數照算。
        var c3 = days.Single(d => d.CardId == "C3");
        Assert.Equal("2024-05-11", c3.Date);
        Assert.Equal(1, c3.OutCount);
        Assert.Null(c3.FirstInUtc);
        Assert.Null(c3.SpanMinutes);
    }

    [Fact]
    public void 空清單回空且查詢區間上限為九十二天()
    {
        Assert.Empty(AccessAttendancePolicy.Build([], TimeSpan.Zero));
        Assert.Equal(92, AccessAttendancePolicy.MaxRangeDays);
    }
}
