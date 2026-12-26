using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 一週時段展開（§159）：規則必須與 <see cref="AccessDecision"/> 的 IsWithin 一致——
/// 非跨午夜只在遮罩當天出現、跨午夜在當天標示並在隔天補「承接前一日」、空時段略過、重複只列一次。
/// </summary>
public sealed class AccessWeeklyScheduleTests
{
    private const int Mon = 0, Tue = 1, Wed = 2, Thu = 3, Fri = 4, Sat = 5, Sun = 6;

    private static int Mask(params int[] days)
    {
        var mask = 0;
        foreach (var day in days)
        {
            mask |= 1 << day;
        }

        return mask;
    }

    [Fact]
    public void 非跨午夜時段會展開到遮罩中的每一天()
    {
        var expanded = AccessWeeklySchedule.Expand([new AccessTimeWindow(Mask(Mon, Wed, Fri), 480, 1080)]);

        Assert.Equal([Mon, Wed, Fri], expanded.Select(static w => w.Weekday));
        Assert.All(expanded, w =>
        {
            Assert.Equal(480, w.StartMinute);
            Assert.Equal(1080, w.EndMinute);
            Assert.False(w.CrossesMidnight);
            Assert.False(w.ContinuesFromPreviousDay);
        });
        Assert.Equal("08:00", AccessWeeklySchedule.FormatMinute(expanded[0].StartMinute));
        Assert.Equal("18:00", AccessWeeklySchedule.FormatMinute(expanded[0].EndMinute));
    }

    [Fact]
    public void 跨午夜時段會在當天標跨午夜並在隔天補承接前一日()
    {
        var expanded = AccessWeeklySchedule.Expand([new AccessTimeWindow(Mask(Sat), 1320, 360)]);

        Assert.Equal(2, expanded.Count);
        var start = expanded.Single(static w => w.Weekday == Sat);
        Assert.True(start.CrossesMidnight);
        Assert.False(start.ContinuesFromPreviousDay);
        Assert.Equal(1320, start.StartMinute);
        Assert.Equal(360, start.EndMinute);
        var next = expanded.Single(static w => w.Weekday == Sun);
        Assert.False(next.CrossesMidnight);
        Assert.True(next.ContinuesFromPreviousDay);
        Assert.Equal(0, next.StartMinute);
        Assert.Equal(360, next.EndMinute);
    }

    [Fact]
    public void 星期日跨午夜會把承接時段補到星期一()
    {
        var expanded = AccessWeeklySchedule.Expand([new AccessTimeWindow(Mask(Sun), 1380, 300)]);

        Assert.Contains(expanded, static w => w.Weekday == Sun && w.CrossesMidnight);
        Assert.Contains(expanded, static w => w.Weekday == Mon && w.ContinuesFromPreviousDay && w.StartMinute == 0 && w.EndMinute == 300);
    }

    [Fact]
    public void 空時段與空遮罩不會產生任何項目()
    {
        Assert.Empty(AccessWeeklySchedule.Expand(null));
        Assert.Empty(AccessWeeklySchedule.Expand([]));
        Assert.Empty(AccessWeeklySchedule.Expand([new AccessTimeWindow(0b1111111, 480, 480)]));
        Assert.Empty(AccessWeeklySchedule.Expand([new AccessTimeWindow(0, 480, 1080)]));
    }

    [Fact]
    public void 重複時段只列一次且依星期與開始時間排序()
    {
        var expanded = AccessWeeklySchedule.Expand([
            new AccessTimeWindow(Mask(Fri), 600, 720),
            new AccessTimeWindow(Mask(Mon), 600, 720),
            new AccessTimeWindow(Mask(Mon), 600, 720),
            new AccessTimeWindow(Mask(Mon), 480, 540),
        ]);

        Assert.Equal([(Mon, 480), (Mon, 600), (Fri, 600)], expanded.Select(static w => (w.Weekday, w.StartMinute)));
    }

    [Fact]
    public void FormatMinute會補零且1440顯示為24_00()
    {
        Assert.Equal("00:00", AccessWeeklySchedule.FormatMinute(0));
        Assert.Equal("08:05", AccessWeeklySchedule.FormatMinute(485));
        Assert.Equal("23:59", AccessWeeklySchedule.FormatMinute(1439));
        Assert.Equal("24:00", AccessWeeklySchedule.FormatMinute(1440));
    }
}
