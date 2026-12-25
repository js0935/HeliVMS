using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// Pongee 回應切行：TCP 會把一個回應拆成多段送達，沒有換行就不能回傳；
/// 而沒有換行的雜訊不能讓緩衝無限成長（長時間輪詢下就是記憶體洩漏）。
/// </summary>
public class PongeeResponseReaderTests
{
    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    [Fact]
    public void 分段送達的回應要湊滿換行才回傳()
    {
        var reader = new PongeeResponseReader();

        Assert.Empty(reader.Append(Ascii("T\u0004")));
        Assert.Empty(reader.Append(Ascii("00\r")));
        Assert.Equal(new[] { "T\u000400" }, reader.Append(Ascii("\n")));
    }

    [Fact]
    public void 一次送達多行回應會全部切出來且去掉CR()
    {
        var reader = new PongeeResponseReader();

        var lines = reader.Append(Ascii("T\u000400\r\nT\u000612\r\n"));

        Assert.Equal(new[] { "T\u000400", "T\u000612" }, lines);
    }

    [Fact]
    public void 超過上限的雜訊會丟棄緩衝而不是無限累積()
    {
        var reader = new PongeeResponseReader(maxLineLength: 16);

        Assert.Empty(reader.Append(Ascii(new string('X', 100))));
        Assert.Equal(0, reader.BufferedLength);

        Assert.Equal(new[] { "T\u000400" }, reader.Append(Ascii("\r\nT\u000400\r\n")));
    }
}
