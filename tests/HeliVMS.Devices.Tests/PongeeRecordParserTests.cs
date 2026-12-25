using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// 刷卡記錄解析骨架（§106）：依 §89.6 反組譯確認的結構——前 7 個字元是前置段、第 8 個字元起是資料段，
/// 資料段內有 695／85／372 標記、標記後第 3 個字元是型別碼（L／M／N／P → 1000／10000／32000／8000）。
/// 卡號／時間／門號／放行與否尚未確認，所以一律 Parsed=false 並保留原始字串與十六進位。
/// 樣本字串為合成樣本（尚無實機封包，見 docs/PONGEE-DECODE-PLAYBOOK.md D1–D4）。
/// </summary>
public class PongeeRecordParserTests
{
    private const string Prefix7 = "ABCDEFG";

    private readonly PongeeRecordParser _parser = new();

    [Fact]
    public void 空字串會回empty且保留原始字串()
    {
        var record = _parser.Parse("");

        Assert.False(record.Parsed);
        Assert.Equal(PongeeRecordParser.ReasonEmpty, record.Reason);
        Assert.Equal("", record.Raw);
    }

    [Fact]
    public void 無資料回應T04不算刷卡記錄()
    {
        var record = _parser.Parse("T\u000400");

        Assert.False(record.Parsed);
        Assert.Equal("frame:0x04", record.Reason);
        Assert.Equal("54 04 30 30", record.RawHex);
    }

    [Fact]
    public void 開門成功回應T06不算刷卡記錄()
    {
        var record = _parser.Parse("T\u000600");

        Assert.False(record.Parsed);
        Assert.Equal("frame:0x06", record.Reason);
    }

    [Fact]
    public void 長度不足七字元不算記錄()
    {
        Assert.Equal(PongeeRecordParser.ReasonTooShort, _parser.Parse("ABC").Reason);
        Assert.Equal(PongeeRecordParser.ReasonTooShort, _parser.Parse(Prefix7).Reason);
    }

    [Fact]
    public void 八個字元以上會切出前七字元與資料段()
    {
        var record = _parser.Parse(Prefix7 + "695L");

        Assert.Equal(Prefix7, record.Prefix);
        Assert.Equal("695L", record.Payload);
        Assert.Equal("695", record.Marker);
        Assert.Equal('L', record.TypeCode);
        Assert.Equal(1000, record.CapacityCode);
        Assert.Equal(PongeeRecordParser.ReasonOk, record.Reason);
    }

    [Fact]
    public void 型別碼M_N_P分別換算10000_32000_8000()
    {
        Assert.Equal(10000, _parser.Parse(Prefix7 + "695M").CapacityCode);
        Assert.Equal(32000, _parser.Parse(Prefix7 + "695N").CapacityCode);
        Assert.Equal(8000, _parser.Parse(Prefix7 + "695P").CapacityCode);
    }

    [Fact]
    public void 標記85與372都能辨識()
    {
        var m85 = _parser.Parse(Prefix7 + "85xL");
        var m372 = _parser.Parse(Prefix7 + "372M");

        Assert.Equal("85", m85.Marker);
        Assert.Equal('L', m85.TypeCode);
        Assert.Equal("372", m372.Marker);
        Assert.Equal('M', m372.TypeCode);
    }

    [Fact]
    public void 同時出現多個標記時取最早出現的那個()
    {
        var record = _parser.Parse(Prefix7 + "85x372y");

        Assert.Equal("85", record.Marker);
    }

    [Fact]
    public void 找不到標記時保留資料段但標為no_marker()
    {
        var record = _parser.Parse(Prefix7 + "XYZZY");

        Assert.False(record.Parsed);
        Assert.Equal(PongeeRecordParser.ReasonNoMarker, record.Reason);
        Assert.Equal("XYZZY", record.Payload);
        Assert.Null(record.Marker);
    }

    [Fact]
    public void 有標記但缺型別碼時標為marker_only()
    {
        var record = _parser.Parse(Prefix7 + "xx695");

        Assert.False(record.Parsed);
        Assert.Equal(PongeeRecordParser.ReasonMarkerOnly, record.Reason);
        Assert.Equal("695", record.Marker);
        Assert.Null(record.TypeCode);
    }

    [Fact]
    public void 未知型別碼不給數值但仍標為ok()
    {
        var record = _parser.Parse(Prefix7 + "695Q");

        Assert.Equal(PongeeRecordParser.ReasonOk, record.Reason);
        Assert.Equal('Q', record.TypeCode);
        Assert.Null(record.CapacityCode);
    }

    [Fact]
    public void 卡號方向與放行尚未確認時保持原樣不猜測()
    {
        var record = _parser.Parse(Prefix7 + "695L");

        Assert.False(record.Parsed);
        Assert.Equal(Prefix7 + "695L", record.CardId);
        Assert.Equal("", record.Direction);
        Assert.False(record.Granted);
    }

    [Fact]
    public void 結尾的換行會被去掉不影響切段()
    {
        var record = _parser.Parse(Prefix7 + "695L\r\n");

        Assert.Equal(Prefix7, record.Prefix);
        Assert.Equal("695L", record.Payload);
        Assert.Equal("695", record.Marker);
        Assert.Equal(PongeeRecordParser.ReasonOk, record.Reason);
    }

    [Fact]
    public void 非ASCII字元以UTF8位元組保留十六進位()
    {
        var record = _parser.Parse(Prefix7 + "中");

        Assert.Contains("E4 B8 AD", record.RawHex);
        Assert.Equal(Prefix7 + "中", record.Raw);
    }

    [Fact]
    public void 超長輸入不會拋例外且資料段完整保留()
    {
        var payload = new string('9', 10000);
        var record = _parser.Parse(Prefix7 + payload);

        Assert.Equal(Prefix7, record.Prefix);
        Assert.Equal(payload.Length, record.Payload.Length);
        Assert.Equal(PongeeRecordParser.ReasonNoMarker, record.Reason);
    }

    [Fact]
    public void 原始位元組以十六進位保留()
    {
        var record = _parser.Parse("T\u000400");

        Assert.Equal("54 04 30 30", record.RawHex);
        Assert.Equal("T\u000400", record.Raw);
    }
}
