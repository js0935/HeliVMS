using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 自訂報表與每日日期檔（§267，對應 Pongee <c>frmSetReport</c>／<c>frmSaveAs</c>）：
/// 欄位勾選解析、CSV 輸出（標題與欄位順序、跳脫）、依本地日期分檔與檔名。
/// </summary>
public sealed class AccessReportTests
{
    private static readonly DateTime Base = new(2026, 12, 28, 23, 30, 0, DateTimeKind.Utc);

    private static AccessInquiryRow Row(
        DateTime at,
        string card = "1001",
        bool granted = true,
        string reason = "ok",
        string? door = "前門",
        string? device = "一樓控制器",
        string? empId = "E001",
        string? employee = "王小明",
        string? department = "資訊部")
        => new(1, at, card, "In", granted, reason, 1, door, 1, device, empId, employee, department);

    [Fact]
    public void 欄位清單空白代表全部勾選()
    {
        Assert.True(AccessReportColumns.TryParse(null, out var a));
        Assert.Equal(AccessReportColumns.All, a);
        Assert.True(AccessReportColumns.TryParse("  ", out var b));
        Assert.Equal(AccessReportColumns.All, b);
    }

    [Fact]
    public void 欄位清單可只勾選部分且不分大小寫()
    {
        Assert.True(AccessReportColumns.TryParse("time,CardNo,Employee", out var cols));

        Assert.True(cols.Time);
        Assert.True(cols.CardNo);
        Assert.True(cols.Employee);
        Assert.False(cols.Result);
        Assert.False(cols.Reason);
        Assert.False(cols.Door);
        Assert.False(cols.Device);
        Assert.False(cols.EmpId);
        Assert.False(cols.Department);
        Assert.Equal(["時間(UTC)", "卡號", "姓名"], cols.Headers());
    }

    [Fact]
    public void 不認識的欄位鍵回false()
    {
        Assert.False(AccessReportColumns.TryParse("time,secret", out _));
    }

    [Fact]
    public void 報表CSV依勾選欄位輸出且會跳脫逗號與引號()
    {
        var cols = new AccessReportColumns(
            Time: false, CardNo: true, Result: true, Reason: true,
            Door: true, Device: false, EmpId: false, Employee: false, Department: false);
        var rows = new[]
        {
            Row(Base, reason: "say \"no\"", door: "前門,東側", granted: false),
        };

        var csv = AccessReportCsv.Render(rows, cols);

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("卡號,結果,原因,門", lines[0]);
        Assert.Contains("\"say \"\"no\"\"\"", lines[1]);
        Assert.Contains("\"前門,東側\"", lines[1]);
        Assert.Contains("拒絕", lines[1]);
        Assert.DoesNotContain("一樓控制器", lines[1]);
    }

    [Fact]
    public void 每日日期檔依本地日期分檔且檔名為accessYYYYMMDD()
    {
        var rows = new[]
        {
            Row(Base, card: "1001"),              // UTC 12/28 23:30 → UTC+8 12/29 07:30
            Row(Base.AddMinutes(-60), card: "1002"), // UTC 12/28 22:30 → UTC+8 12/29 06:30
            Row(Base.AddHours(-20), card: "1003"),   // UTC 12/28 03:30 → UTC+8 12/28 11:30
        };

        var files = AccessDailyReport.Build(rows, AccessReportColumns.All, TimeSpan.FromHours(8));

        Assert.Equal(2, files.Count);
        Assert.Equal("2026-12-28", files[0].Date);
        Assert.Equal("access-20261228.txt", files[0].FileName);
        Assert.Contains("1003", files[0].Content);
        Assert.DoesNotContain("1001", files[0].Content);
        Assert.Equal("2026-12-29", files[1].Date);
        Assert.Equal("access-20261229.txt", files[1].FileName);
        Assert.Contains("1001", files[1].Content);
        Assert.Contains("1002", files[1].Content);
        Assert.StartsWith("時間(UTC),卡號,結果,原因,門,控制器,員工編號,姓名,部門", files[1].Content);
    }

    [Fact]
    public void 沒有資料時每日日期檔回空清單()
    {
        Assert.Empty(AccessDailyReport.Build([], AccessReportColumns.All, TimeSpan.Zero));
    }
}
