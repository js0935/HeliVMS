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

    [Fact]
    public void 依卡彙總合併多日進出次數首次最後與總停留分鐘()
    {
        var t0 = new DateTime(2024, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        var events = new[]
        {
            Ev("C1", "In", true, t0),
            Ev("C1", "Out", true, t0.AddHours(4)),
            Ev("C1", "In", true, t0.AddDays(1)),
            Ev("C1", "Out", true, t0.AddDays(1).AddHours(2)),
            Ev("C1", "In", false, t0.AddDays(1).AddHours(3)),
            Ev("C2", "In", true, t0),
            Ev("C3", "Out", true, t0.AddHours(1)),
        };
        var days = AccessAttendancePolicy.Build(events, TimeSpan.Zero);
        var cards = AccessAttendancePolicy.BuildCardSummary(days);

        Assert.Equal(3, cards.Count);
        var c1 = cards.Single(c => c.CardId == "C1");
        Assert.Equal(2, c1.InCount);
        Assert.Equal(2, c1.OutCount);
        Assert.Equal(1, c1.DeniedCount);
        Assert.Equal(t0, c1.FirstInUtc);
        Assert.Equal(t0.AddDays(1).AddHours(2), c1.LastOutUtc);
        Assert.Equal(360, c1.TotalSpanMinutes);
        Assert.Equal(2, c1.Days);

        // 只有進、沒有出：總停留分鐘為 null（不是 0）。
        var c2 = cards.Single(c => c.CardId == "C2");
        Assert.Equal(1, c2.InCount);
        Assert.Null(c2.TotalSpanMinutes);
        Assert.Null(c2.LastOutUtc);
        Assert.Equal(1, c2.Days);

        // 只有出：首次進為 null，總停留分鐘 null。
        var c3 = cards.Single(c => c.CardId == "C3");
        Assert.Null(c3.FirstInUtc);
        Assert.Null(c3.TotalSpanMinutes);
        Assert.Equal(1, c3.OutCount);
    }

    [Fact]
    public void 進出報表CSV輸出固定欄位順序並跳脫逗號與引號()
    {
        var t0 = new DateTime(2024, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        var days = AccessAttendancePolicy.Build(
            new[]
            {
                Ev("A,B", "In", true, t0),
                Ev("A,B", "Out", true, t0.AddMinutes(30)),
                Ev("Q\"X", "In", true, t0),
            },
            TimeSpan.Zero);
        var cards = AccessAttendancePolicy.BuildCardSummary(days);

        var daysCsv = AccessAttendanceCsv.RenderDays(days);
        var lines = daysCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(AccessAttendanceCsv.DaysHeader, lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.Contains("\"A,B\"", daysCsv);
        Assert.Contains("2024-05-10T01:00:00.000Z,2024-05-10T01:30:00.000Z,1,1,0,30", daysCsv);

        var cardsCsv = AccessAttendanceCsv.RenderCards(cards);
        var cardLines = cardsCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(AccessAttendanceCsv.CardsHeader, cardLines[0]);
        Assert.Equal(3, cardLines.Length);
        Assert.Contains("\"Q\"\"X\"", cardsCsv);
        // 只有進的卡：last_out_utc 與 total_span_minutes 留空。
        Assert.Contains("\"A,B\",2024-05-10T01:00:00.000Z,2024-05-10T01:30:00.000Z,1,1,0,30,1", cardsCsv);

        // all：兩段以空行分隔，各自帶標頭。
        var all = AccessAttendanceCsv.Render(days, cards, "all");
        Assert.Contains(AccessAttendanceCsv.DaysHeader, all);
        Assert.Contains(AccessAttendanceCsv.CardsHeader, all);
        Assert.Contains("\n\n" + AccessAttendanceCsv.CardsHeader, all);
        Assert.DoesNotContain(AccessAttendanceCsv.CardsHeader, AccessAttendanceCsv.Render(days, cards, "days"));
    }
}
