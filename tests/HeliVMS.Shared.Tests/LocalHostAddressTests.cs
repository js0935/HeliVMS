using System.Net;
using System.Net.Sockets;
using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 本機對外 IPv4（<see cref="LocalHostAddress"/>，§225）。
///
/// <para>
/// 狀態列要顯示的是「從辦公室連進來的那個網址」，所以它挑的位址必須真的是辦公室連得到的：
/// 不能是迴圈位址（那只有本機連得到）、也不能是 169.254.x.x（DHCP 失敗的連結本地位址，
/// 給出來只會讓人以為服務壞了）。結果依機器而異，但「回傳的位址一定是可用位址或 null」
/// 這條在任何機器上都成立。
/// </para>
/// </summary>
public class LocalHostAddressTests
{
    [Fact]
    public void 回傳的位址一定是可用的非迴圈IPv4或空值()
    {
        var address = LocalHostAddress.Primary();

        if (address is null)
        {
            return;
        }

        Assert.True(IPAddress.TryParse(address, out var parsed), $"不是合法的 IP：{address}");
        Assert.Equal(AddressFamily.InterNetwork, parsed!.AddressFamily);
        Assert.False(IPAddress.IsLoopback(parsed), $"回傳了迴圈位址：{address}");

        var bytes = parsed.GetAddressBytes();
        Assert.False(bytes[0] == 169 && bytes[1] == 254, $"回傳了 DHCP 失敗的連結本地位址：{address}");
    }

    [Fact]
    public void 重複呼叫結果一致且不擲例外()
    {
        var first = LocalHostAddress.Primary();
        var second = LocalHostAddress.Primary();

        Assert.Equal(first, second);
    }
}
