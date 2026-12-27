using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 星期遮罩在桌面設定中心的呈現（§237）。
///
/// <para>
/// 門禁時段以前直接把 <c>days_mask</c> 的數字印在清單上（「31」），操作員得自己換算成星期；
/// 錄影排程雖然有文字但不是範圍壓縮（「日一二三四」）。兩邊現在都走共用的
/// <c>WeekdayMask</c>，而且各自的位元順序不同（門禁 ISO 31／錄影排程 62），
/// 預設鈕必須用<b>自己模組的數字</b>，否則按下去會選到錯的日子。
/// </para>
/// </summary>
public sealed class WeekdayMaskPresentationContractTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([SourceContract.RepoRoot(), .. parts]));

    [Fact]
    public void 門禁時段的清單顯示壓縮文字而數字只在工具提示()
    {
        var code = Read("src", "HeliVMS.App", "SettingsWindow.xaml.cs");
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");

        Assert.Contains("WeekdayMask.Text(", code);
        Assert.Contains("WeekdayBitOrder.MondayFirstIso", code);
        Assert.Contains("FormatAccessDays(w.DaysMask)", code);
        Assert.Contains("Settings.AccessSegmentDaysTip", code);
        Assert.DoesNotContain("w.DaysMask.ToString(CultureInfo.InvariantCulture)", code);
        // 工具提示綁在清單列上。
        Assert.Contains("Property=\"ToolTip\" Value=\"{Binding DaysMaskTip}\"", xaml);
    }

    [Fact]
    public void 門禁時段的預設鈕用ISO的工作日數字()
    {
        var xaml = Read("src", "HeliVMS.App", "SettingsWindow.xaml");
        foreach (var (name, tag) in new[]
                 {
                     ("AccessSegmentWorkdaysButton", "31"),
                     ("AccessSegmentWeekendButton", "96"),
                     ("AccessSegmentEverydayButton", "127"),
                     ("AccessSegmentCustomButton", "0"),
                 })
        {
            var m = Regex.Match(xaml, $@"x:Name=""{name}""[\s\S]{{0,220}}?Tag=""{tag}""");
            Assert.True(m.Success, $"{name} 的 Tag 必須是 {tag}");
        }
    }

    [Fact]
    public void 錄影排程的摘要與預設鈕用週日開頭的數字()
    {
        var code = Read("src", "HeliVMS.App", "SchedulingWindow.xaml.cs");
        var xaml = Read("src", "HeliVMS.App", "SchedulingWindow.xaml");

        Assert.Contains("WeekdayBitOrder.SundayFirst", code);
        Assert.Contains("WeekdayMask.Text(", code);
        Assert.Contains("Schedule.DayRangeSep", code);
        Assert.Contains("Schedule.DayCount", code);

        foreach (var (name, tag) in new[]
                 {
                     ("WeekdayWorkdaysButton", "62"),
                     ("WeekdayWeekendButton", "65"),
                     ("WeekdayEverydayButton", "127"),
                     ("WeekdayCustomButton", "0"),
                 })
        {
            var m = Regex.Match(xaml, $@"x:Name=""{name}""[\s\S]{{0,260}}?Tag=""{tag}""");
            Assert.True(m.Success, $"{name} 的 Tag 必須是 {tag}");
        }
    }

    [Fact]
    public void 三語都補齊星期呈現與預設鈕的鍵()
    {
        var i18n = Read("src", "HeliVMS.Storage", "I18n.cs");
        foreach (var key in new[]
                 {
                     "Schedule.DayPrefix",
                     "Schedule.DayRangeSep",
                     "Schedule.DayListSep",
                     "Schedule.DayCount",
                     "Settings.AccessSegmentWorkdays",
                     "Settings.AccessSegmentWeekend",
                     "Settings.ScheduleWeekend65",
                     "Settings.AccessSegmentEveryday",
                     "Settings.AccessSegmentCustom",
                     "Settings.AccessSegmentDaysTip",
                 })
        {
            Assert.Equal(3, Regex.Matches(i18n, $"\\[\"{Regex.Escape(key)}\"\\]").Count);
        }
    }
}
