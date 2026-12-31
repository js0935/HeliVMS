using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 卡號批次匯入 CSV 解析（§171）：表頭／註解／空行略過、欄位預設值、引號欄位、日期與啟用欄位驗證、
/// 迄早於起、超過欄數、列數上限截斷。
/// </summary>
public sealed class AccessCardCsvTests
{
    [Fact]
    public void 解析基本欄位並略過表頭註解與空行()
    {
        var csv = string.Join("\n",
            "卡號,姓名,有效起,有效迄,啟用",
            "# 這是註解",
            "",
            "00012345,王小明,2026-01-01,2026-12-31,1",
            "00012346,陳大文,,,0",
            "00012347");

        var result = AccessCardCsv.Parse(csv);

        Assert.False(result.TooManyRows);
        Assert.Empty(result.Errors);
        Assert.Equal(3, result.Rows.Count);

        var first = result.Rows[0];
        Assert.Equal(4, first.Line);
        Assert.Equal("00012345", first.CardNo);
        Assert.Equal("王小明", first.Name);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), first.ValidFromUtc);
        Assert.Equal(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc), first.ValidToUtc);
        Assert.True(first.Enabled);

        var second = result.Rows[1];
        Assert.Equal("00012346", second.CardNo);
        Assert.Equal("陳大文", second.Name);
        Assert.Null(second.ValidFromUtc);
        Assert.Null(second.ValidToUtc);
        Assert.False(second.Enabled);

        var third = result.Rows[2];
        Assert.Equal("00012347", third.CardNo);
        Assert.Equal(string.Empty, third.Name);
        Assert.Null(third.ValidFromUtc);
        Assert.Null(third.ValidToUtc);
        Assert.True(third.Enabled);
    }

    [Fact]
    public void 支援引號欄位與英文表頭()
    {
        var csv = "cardNo,name,validFrom,validTo,enabled\n00020001,\"王, 小明\",2026-02-01,,yes";

        var result = AccessCardCsv.Parse(csv);

        var row = Assert.Single(result.Rows);
        Assert.Equal("00020001", row.CardNo);
        Assert.Equal("王, 小明", row.Name);
        Assert.Equal(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), row.ValidFromUtc);
        Assert.True(row.Enabled);
    }

    [Fact]
    public void 錯誤列逐行回報行號與原因()
    {
        var csv = string.Join("\n",
            "00030001,缺日期錯誤,2026-13-99,,1",
            ",沒有卡號,,,1",
            "00030003,迄早於起,2026-12-31,2026-01-01,1",
            "00030004,啟用亂填,,,maybe",
            "00030005,欄位太多,a,b,c,d");

        var result = AccessCardCsv.Parse(csv);

        Assert.Empty(result.Rows);
        Assert.Equal(5, result.Errors.Count);
        Assert.Equal(1, result.Errors[0].Line);
        Assert.Contains("日期格式不正確", result.Errors[0].Error);
        Assert.Equal(2, result.Errors[1].Line);
        Assert.Contains("卡號不能是空白", result.Errors[1].Error);
        Assert.Equal(3, result.Errors[2].Line);
        Assert.Contains("有效迄日不能早於有效起日", result.Errors[2].Error);
        Assert.Equal(4, result.Errors[3].Line);
        Assert.Contains("啟用欄位", result.Errors[3].Error);
        Assert.Equal(5, result.Errors[4].Line);
        Assert.Contains("欄位數超過 5 欄", result.Errors[4].Error);
        Assert.Equal("00030003", result.Errors[2].CardNo);
    }

    [Fact]
    public void 空白輸入回空結果且超過列數上限會標記截斷()
    {
        Assert.Empty(AccessCardCsv.Parse(null).Rows);
        Assert.Empty(AccessCardCsv.Parse("   \n  ").Rows);

        var lines = Enumerable.Range(1, AccessCardCsv.MaxRows + 2).Select(i => $"9{i:0000000}");
        var result = AccessCardCsv.Parse(string.Join("\n", lines));

        Assert.True(result.TooManyRows);
        Assert.Equal(AccessCardCsv.MaxRows, result.Rows.Count);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void 有效迄日格式錯誤會回報該列錯誤而不影響其他列()
    {
        var result = AccessCardCsv.Parse("00040001,迄日錯,,not-a-date,1\n00040002,正常,,,0");

        var row = Assert.Single(result.Rows);
        Assert.Equal("00040002", row.CardNo);
        var error = Assert.Single(result.Errors);
        Assert.Equal(1, error.Line);
        Assert.Equal("00040001", error.CardNo);
        Assert.Contains("日期格式不正確", error.Error);
    }

    [Fact]
    public void 引號內的兩個引號會還原成一個雙引號()
    {
        var result = AccessCardCsv.Parse("00040010,\"王\"\"小明\"\"\",2026-01-01,,1");

        var row = Assert.Single(result.Rows);
        Assert.Equal("00040010", row.CardNo);
        Assert.Equal("王\"小明\"", row.Name);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), row.ValidFromUtc);
    }

}
