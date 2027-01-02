using System.Text;
using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §473 人員基本資料 CSV（相容原廠 Pongee 匯出格式）：Big5（CP950）＋CRLF＋尾逗號表頭＋日期 yyyy/M/d，
/// 匯入先試 UTF-8 再退回 Big5，欄位依表頭名稱對應；匯出後可被同一解析器讀回。
/// </summary>
public sealed class AccessEmployeeCsvTests
{
    /// <summary>原廠（Pongee）匯出檔的實際內容（與 123.txt 相同）。</summary>
    private const string VendorSample =
        "Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,\r\n" +
        "王想祥,12345671,1111,,, ,, , ,2027/1/3,2027/1/3,2199/12/31, ,\r\n" +
        "汪師吃,12343212,1111,,, ,, , ,2027/1/3,2027/1/3,2199/12/31, ,\r\n" +
        "user,22234567,1111,,, ,, , ,2027/1/3,2027/1/3,2199/12/31, ,\r\n";

    [Fact]
    public void 原廠Big5匯出檔可以解析出三位人員()
    {
        var bytes = AccessEmployeeCsv.EncodeBytes(VendorSample);
        // 原廠檔是 Big5：中文姓名在 CP950 下才解得開（UTF-8 會失敗）。
        Assert.Throws<DecoderFallbackException>(() => new UTF8Encoding(false, true).GetString(bytes));

        var parsed = AccessEmployeeCsv.Parse(AccessEmployeeCsv.DecodeBytes(bytes));
        Assert.Empty(parsed.Errors);
        Assert.False(parsed.TooMany);
        Assert.Equal(3, parsed.Rows.Count);

        var first = parsed.Rows[0];
        Assert.Equal("王想祥", first.Name);
        Assert.Equal("12345671", first.CardNo);
        Assert.Equal("1111", first.Password);
        Assert.Equal(string.Empty, first.EmpId);
        Assert.Equal(string.Empty, first.Department);
        Assert.Null(first.PhotoPath);
        Assert.Equal(new DateOnly(2027, 1, 3), first.IssueDate);
        Assert.Equal(new DateOnly(2027, 1, 3), first.EnableDate);
        Assert.Equal(new DateOnly(2199, 12, 31), first.DisableDate);
        Assert.Null(first.ClassId);
        Assert.Equal("汪師吃", parsed.Rows[1].Name);
        Assert.Equal("22234567", parsed.Rows[2].CardNo);
    }

    [Fact]
    public void UTF8與BOM與欄序不同與引號欄位都能解析()
    {
        var csv = "ID,Name,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID\r\n" +
                  "00012345,\"王,小明\",1234,E01,研發部,C:\\photos\\a.jpg,,,,\"2027/1/3\",2027-01-04,2199/12/31,7\r\n";
        var withBom = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        var parsed = AccessEmployeeCsv.Parse(AccessEmployeeCsv.DecodeBytes(withBom));
        Assert.Empty(parsed.Errors);
        var row = Assert.Single(parsed.Rows);
        Assert.Equal("00012345", row.CardNo);
        Assert.Equal("王,小明", row.Name);
        Assert.Equal("1234", row.Password);
        Assert.Equal("E01", row.EmpId);
        Assert.Equal("研發部", row.Department);
        Assert.Equal("C:\\photos\\a.jpg", row.PhotoPath);
        Assert.Equal(new DateOnly(2027, 1, 3), row.IssueDate);
        Assert.Equal(new DateOnly(2027, 1, 4), row.EnableDate);
        Assert.Equal(7, row.ClassId);
    }

    [Fact]
    public void 匯出格式與原廠表頭一致且能讀回()
    {
        var employees = new List<AccessEmployee>
        {
            new(1, "12345671", "1111", "E01", "王想祥", 3, "研發部",
                new DateOnly(2027, 1, 3), new DateOnly(2027, 1, 3), new DateOnly(2199, 12, 31), 7, "全天", "C:\\p\\a.jpg", null, null, null),
            new(2, "22234567", null, string.Empty, "user", null, null,
                null, null, null, null, null, null, null, null, null),
        };

        var text = AccessEmployeeCsv.Format(employees);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,", lines[0]);
        Assert.Equal("王想祥,12345671,1111,E01,研發部,C:\\p\\a.jpg,,,,2027/1/3,2027/1/3,2199/12/31,7,", lines[1]);
        Assert.Equal("user,22234567" + new string(',', 12), lines[2]);

        var back = AccessEmployeeCsv.Parse(text);
        Assert.Empty(back.Errors);
        Assert.Equal(2, back.Rows.Count);
        Assert.Equal("研發部", back.Rows[0].Department);
        Assert.Equal(7, back.Rows[0].ClassId);
        Assert.Equal(new DateOnly(2199, 12, 31), back.Rows[0].DisableDate);
        Assert.Null(back.Rows[1].Password);
    }

    [Fact]
    public void 錯誤列會逐列回報而不丟例外()
    {
        var csv = "Name,ID,Password,EmpID,Department,PhotoPath,CarNo,CarPosition,Address,Startdate,EnableDate,DisableDate,ClassID,\r\n" +
                  ",12345671,1111,,,,,,,2027/1/3,2027/1/3,2199/12/31,,\r\n" +
                  "沒卡號,,1111,,,,,,,2027/1/3,2027/1/3,2199/12/31,,\r\n" +
                  "壞日期,12345672,1111,,,,,,,2027-13-40,2027/1/3,2199/12/31,,\r\n" +
                  "壞群組,12345673,1111,,,,,,,2027/1/3,2027/1/3,2199/12/31,abc,\r\n" +
                  "順序錯,12345674,1111,,,,,,,2027/1/5,2027/1/3,2199/12/31,,\r\n" +
                  "正常,12345675,1111,,,,,,,2027/1/3,2027/1/3,2199/12/31,,\r\n";
        var parsed = AccessEmployeeCsv.Parse(csv);
        Assert.Equal(5, parsed.Errors.Count);
        Assert.Equal("正常", Assert.Single(parsed.Rows).Name);
        Assert.All(parsed.Errors, err => Assert.False(string.IsNullOrWhiteSpace(err.Message)));
    }
}
