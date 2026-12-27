using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// Pongee 命令封包建構器與回應解析（§251；<c>ACCESS_CONTROL.md</c> §3／§3.1／§8）。
///
/// <para>
/// 全部是純函式：控制字元、token、欄位寬度、位址補零、結尾 G 與 CR LF 都逐一釘住，
/// 邊界（位址 00／99、欄位上限）與錯誤輸入（超界、長度不對、非數字）也要擋下。
/// 這裡只建構與解析、不下發（待實機封包驗證）。
/// </para>
/// </summary>
public class PongeeFrameCommandTests
{
    private static string Ascii(byte[] frame) => Encoding.ASCII.GetString(frame);

    private static string Dump(byte[] frame)
        => string.Join(" ", frame.Select(b => b < 0x20 ? $"<{b:X2}>" : ((char)b).ToString()));

    // ---- DO 與 PCP832 ----

    [Fact]
    public void 讀取與開門封包位址補零且不加CRLF()
    {
        Assert.Equal(new byte[] { 0x05, (byte)'D', (byte)'O', (byte)'0', (byte)'0' }, PongeeFrame.ReadRequest(0));
        Assert.Equal(new byte[] { 0x05, (byte)'D', (byte)'O', (byte)'9', (byte)'9' }, PongeeFrame.ReadRequest(99));
        Assert.Equal(new byte[] { 0x06, (byte)'D', (byte)'O', (byte)'0', (byte)'5' }, PongeeFrame.OpenDoor(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.ReadRequest(100));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.OpenDoor(100));
    }

    [Fact]
    public void PCP832開通道封包是六位元組且只有CR()
    {
        Assert.Equal(new byte[] { 0x06, (byte)'A', (byte)'0', (byte)'0', (byte)'0', 0x0D }, PongeeFrame.Pcp832ChannelOpen(0));
        Assert.Equal(new byte[] { 0x06, (byte)'A', (byte)'0', (byte)'0', (byte)'1', 0x0D }, PongeeFrame.Pcp832ChannelOpen(1));
        Assert.Equal(new byte[] { 0x06, (byte)'A', (byte)'0', (byte)'1', (byte)'5', 0x0D }, PongeeFrame.Pcp832ChannelOpen(15));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.Pcp832ChannelOpen(16));
    }

    // ---- HM ----

    [Fact]
    public void SetHoliday取參數第1與第3字元且中間補零()
    {
        var frame = PongeeFrame.SetHoliday("101");

        Assert.Equal(0x07, frame[0]);
        Assert.Equal("HM101G\r\n", Ascii(frame[1..]));
        Assert.Equal("<07> H M 1 0 1 G <0D> <0A>", Dump(frame));
    }

    [Fact]
    public void SetHoliday只取第1與第3字元()
    {
        // 第 2 個字元被丟掉、第 4 個字元之後不進封包。
        Assert.Equal("HM103G\r\n", Ascii(PongeeFrame.SetHoliday("1x3y")[1..]));
    }

    [Fact]
    public void SetHoliday參數太短或為空會擋下()
    {
        Assert.Throws<ArgumentException>(() => PongeeFrame.SetHoliday("12"));
        Assert.Throws<ArgumentException>(() => PongeeFrame.SetHoliday(""));
        Assert.Throws<ArgumentException>(() => PongeeFrame.SetHoliday(null));
    }

    // ---- PM ----

    [Fact]
    public void PmCommand是控制字元8加PM兩個兩位欄位與兩個0000()
    {
        var frame = PongeeFrame.PmCommand(1, 2);

        Assert.Equal(0x08, frame[0]);
        Assert.Equal("PM010000020000G\r\n", Ascii(frame[1..]));
    }

    [Fact]
    public void PmCommand邊界與超界()
    {
        Assert.Equal("PM000000000000G\r\n", Ascii(PongeeFrame.PmCommand(0, 0)[1..]));
        Assert.Equal("PM990000990000G\r\n", Ascii(PongeeFrame.PmCommand(99, 99)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.PmCommand(100, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.PmCommand(0, 100));
    }

    [Fact]
    public void PmCommandOver是控制字元0x12加PM與一個兩位欄位()
    {
        var frame = PongeeFrame.PmCommandOver(7);

        Assert.Equal(0x12, frame[0]);
        Assert.Equal("PM070000G\r\n", Ascii(frame[1..]));
        Assert.Equal("PM990000G\r\n", Ascii(PongeeFrame.PmCommandOver(99)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.PmCommandOver(100));
    }

    // ---- WS / WP / YS ----

    [Fact]
    public void clock校時是控制字元7加WS0與位址()
    {
        var frame = PongeeFrame.Clock(5);

        Assert.Equal(0x07, frame[0]);
        Assert.Equal("WS005G\r\n", Ascii(frame[1..]));
        Assert.Equal("WS000G\r\n", Ascii(PongeeFrame.Clock(0)[1..]));
        Assert.Equal("WS099G\r\n", Ascii(PongeeFrame.Clock(99)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.Clock(100));
    }

    [Fact]
    public void BroadCast廣播是控制字元7加WP0與位址()
    {
        var frame = PongeeFrame.BroadCast(5);

        Assert.Equal(0x07, frame[0]);
        Assert.Equal("WP005G\r\n", Ascii(frame[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.BroadCast(100));
    }

    [Fact]
    public void DateAdjust日期調整是控制字元7加YS與位址()
    {
        var frame = PongeeFrame.DateAdjust(5);

        Assert.Equal(0x07, frame[0]);
        Assert.Equal("YS05G\r\n", Ascii(frame[1..]));
        Assert.Equal("YS99G\r\n", Ascii(PongeeFrame.DateAdjust(99)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.DateAdjust(100));
    }

    // ---- FE ----

    [Fact]
    public void DutyCode是控制字元9加FE位址與FCn()
    {
        var frame = PongeeFrame.DutyCode(5, 0);

        Assert.Equal(0x09, frame[0]);
        Assert.Equal("FE05FC0G\r\n", Ascii(frame[1..]));
        Assert.Equal("FE99FC9G\r\n", Ascii(PongeeFrame.DutyCode(99, 9)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.DutyCode(5, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.DutyCode(100, 0));
    }

    [Theory]
    [InlineData("3200")]
    [InlineData("3300")]
    [InlineData("3301")]
    [InlineData("3801")]
    [InlineData("3803")]
    [InlineData("88aa")]
    [InlineData("9901")]
    [InlineData("9903")]
    public void FunctionCode收四字元功能碼(string code)
    {
        var frame = PongeeFrame.FunctionCode(5, code);

        Assert.Equal(0x09, frame[0]);
        Assert.Equal($"FE05{code}G\r\n", Ascii(frame[1..]));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("")]
    [InlineData("12g4")]
    [InlineData("12 4")]
    public void FunctionCode長度或字元不對會擋下(string code)
    {
        Assert.Throws<ArgumentException>(() => PongeeFrame.FunctionCode(5, code));
    }

    [Fact]
    public void FunctionCode為空值會擋下()
    {
        Assert.Throws<ArgumentException>(() => PongeeFrame.FunctionCode(5, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.FunctionCode(100, "3200"));
    }

    // ---- BC / PI ----

    [Fact]
    public void BufferCounter是控制字元7加BC位址R與四位計數()
    {
        var frame = PongeeFrame.BufferCounter(5, 0);

        Assert.Equal(0x07, frame[0]);
        Assert.Equal("BC05R0000G\r\n", Ascii(frame[1..]));
        Assert.Equal("BC99R9999G\r\n", Ascii(PongeeFrame.BufferCounter(99, 9999)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.BufferCounter(5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.BufferCounter(5, 10000));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.BufferCounter(100, 0));
    }

    [Fact]
    public void Inquiry是控制字元9加PI位址與四位代碼()
    {
        var frame = PongeeFrame.Inquiry(5, 0);

        Assert.Equal(0x09, frame[0]);
        Assert.Equal("PI050000G\r\n", Ascii(frame[1..]));
        Assert.Equal("PI999999G\r\n", Ascii(PongeeFrame.Inquiry(99, 9999)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.Inquiry(5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.Inquiry(5, 10000));
    }

    // ---- ZM / ZI ----

    [Fact]
    public void TimeZone是控制字元0x12加ZM位址四位時區與001100G()
    {
        var frame = PongeeFrame.TimeZone(5, 0);

        Assert.Equal(0x12, frame[0]);
        Assert.Equal("ZM050000001100G\r\n", Ascii(frame[1..]));
        Assert.Equal("ZM999999001100G\r\n", Ascii(PongeeFrame.TimeZone(99, 9999)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.TimeZone(5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.TimeZone(5, 10000));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.TimeZone(100, 0));
    }

    [Fact]
    public void InquiryTimeZone是控制字元9加ZI與位址()
    {
        var frame = PongeeFrame.InquiryTimeZone(5);

        Assert.Equal(0x09, frame[0]);
        Assert.Equal("ZI05G\r\n", Ascii(frame[1..]));
        Assert.Equal("ZI99G\r\n", Ascii(PongeeFrame.InquiryTimeZone(99)[1..]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.InquiryTimeZone(100));
    }

    // ---- VM ----

    [Fact]
    public void Floor是控制字元0x13加VM位址9999與十六位樓層遮罩()
    {
        var frame = PongeeFrame.Floor(5, "0000000000000000");

        Assert.Equal(0x13, frame[0]);
        Assert.Equal("VM0599990000000000000000G\r\n", Ascii(frame[1..]));
        Assert.Equal("VM9999991234567890123456G\r\n", Ascii(PongeeFrame.Floor(99, "1234567890123456")[1..]));
    }

    [Theory]
    [InlineData("0000")]
    [InlineData("00000000000000001")]
    [InlineData("")]
    [InlineData("000000000000000x")]
    [InlineData("000000000000 000")]
    public void Floor遮罩長度或字元不對會擋下(string mask)
    {
        Assert.Throws<ArgumentException>(() => PongeeFrame.Floor(5, mask));
    }

    [Fact]
    public void Floor遮罩為空值或位址超界會擋下()
    {
        Assert.Throws<ArgumentException>(() => PongeeFrame.Floor(5, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.Floor(100, "0000000000000000"));
    }

    // ---- 回應解析（T<cc>AA<CR><LF>） ----

    [Fact]
    public void 回應T06AA為成功且去掉結尾CRLF()
    {
        var ack = PongeeResponse.TryParseWire("T\u000600\r\n");

        Assert.NotNull(ack);
        Assert.Equal(PongeeResponseKind.Ack, ack!.Kind);
        Assert.True(ack.IsSuccess);
        Assert.False(ack.IsNoData);
        Assert.False(ack.IsUnknownStatus);
        Assert.Equal(0, ack.Address);
        Assert.Equal("T\u000600", ack.Raw);
    }

    [Fact]
    public void 回應T04AA為無資料()
    {
        var noData = PongeeResponse.TryParseWire("T\u000404\r\n");

        Assert.NotNull(noData);
        Assert.Equal(PongeeResponseKind.NoData, noData!.Kind);
        Assert.True(noData.IsNoData);
        Assert.False(noData.IsSuccess);
        Assert.Equal(4, noData.Address);
    }

    [Fact]
    public void 其他控制字元一律歸未知不當成成功()
    {
        var unknown = PongeeResponse.TryParseWire("T\u000912\r\n");

        Assert.NotNull(unknown);
        Assert.Equal(PongeeResponseKind.Unknown, unknown!.Kind);
        Assert.True(unknown.IsUnknownStatus);
        Assert.False(unknown.IsSuccess);
        Assert.False(unknown.IsNoData);
        Assert.Equal(12, unknown.Address);
    }

    [Fact]
    public void 沒有T開頭的回應視為刷卡記錄()
    {
        var record = PongeeResponse.TryParseWire("1234567890ABCDEF\r\n");

        Assert.NotNull(record);
        Assert.Equal(PongeeResponseKind.Record, record!.Kind);
        Assert.False(record.IsSuccess);
        Assert.Equal(-1, record.Address);
        Assert.Equal("1234567890ABCDEF", record.Raw);
    }

    [Fact]
    public void 空回應與只有換行的回應回null()
    {
        Assert.Null(PongeeResponse.TryParseWire(null));
        Assert.Null(PongeeResponse.TryParseWire(""));
        Assert.Null(PongeeResponse.TryParseWire("\r\n"));
        Assert.Null(PongeeResponse.TryParseWire("\r"));
        Assert.Null(PongeeResponse.TryParse(null));
    }

    [Fact]
    public void 只有控制字元的回應框不會被當成回應框()
    {
        // 長度不足 3 的 "T<cc>" 走記錄路徑（避免把殘缺的回應誤判成成功）。
        var shortFrame = PongeeResponse.TryParseWire("T\u0006\r\n");

        Assert.NotNull(shortFrame);
        Assert.Equal(PongeeResponseKind.Record, shortFrame!.Kind);
        Assert.False(shortFrame.IsSuccess);
    }

    [Fact]
    public void 位址解析不出來時為負一()
    {
        var response = PongeeResponse.TryParseWire("T\u0006AB\r\n");

        Assert.NotNull(response);
        Assert.Equal(PongeeResponseKind.Ack, response!.Kind);
        Assert.Equal(-1, response.Address);
    }

    [Fact]
    public void 只有LF結尾的回應也能解析()
    {
        var ack = PongeeResponse.TryParseWire("T\u000601\n");

        Assert.NotNull(ack);
        Assert.True(ack!.IsSuccess);
        Assert.Equal(1, ack.Address);
        Assert.Equal("T\u000601", ack.Raw);
    }
}
