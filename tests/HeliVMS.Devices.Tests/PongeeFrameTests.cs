using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// Pongee 門禁控制器封包組裝（<c>ACCESS_CONTROL.md</c> §3.1／§8）。
/// 這兩個命令都沒有 CR LF、位址補零兩位；位址組錯就是打到別台卡機，所以在這裡釘死位元組。
/// </summary>
public class PongeeFrameTests
{
    [Fact]
    public void 讀取命令是控制字元5加DO與兩位位址且不加換行()
    {
        var frame = PongeeFrame.ReadRequest(3);

        Assert.Equal(new byte[] { 0x05, (byte)'D', (byte)'O', (byte)'0', (byte)'3' }, frame);
    }

    [Fact]
    public void 開門命令是控制字元6加DO與兩位位址且不加換行()
    {
        var frame = PongeeFrame.OpenDoor(12);

        Assert.Equal(new byte[] { 0x06, (byte)'D', (byte)'O', (byte)'1', (byte)'2' }, frame);
    }

    [Fact]
    public void 位址補零成兩位數字()
    {
        Assert.Equal(new byte[] { 0x05, (byte)'D', (byte)'O', (byte)'0', (byte)'0' }, PongeeFrame.ReadRequest(0));
        Assert.Equal(new byte[] { 0x05, (byte)'D', (byte)'O', (byte)'0', (byte)'7' }, PongeeFrame.ReadRequest(7));
        Assert.Equal(new byte[] { 0x05, (byte)'D', (byte)'O', (byte)'9', (byte)'9' }, PongeeFrame.ReadRequest(99));
    }

    [Fact]
    public void 位址超過99會拒絕而不是送出錯誤位址()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.ReadRequest((byte)100));
        Assert.Throws<ArgumentOutOfRangeException>(() => PongeeFrame.OpenDoor((byte)255));
    }
}
