using HeliVMS.Qctek.Live;
using Xunit;

namespace HeliVMS.Qctek.Tests;

public class QctekH264AccessUnitBoundaryTests
{
    private static byte[] SpSc() => [0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0x00, 0x1f];
    private static byte[] PpSc() => [0x00, 0x00, 0x00, 0x01, 0x68, 0xce, 0x3c, 0x80];
    private static byte[] IdrSc() => [0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x11];
    private static byte[] SliceSc() => [0x00, 0x00, 0x00, 0x01, 0x41, 0x9a, 0x22, 0x33];

    /// <summary>
    /// 為什麼釘這個：假的回放來源若只放一個 AU（SPS+PPS+IDR+尾巴），Append 永遠不會
    /// 交出任何 AU（邊界要等下一個 slice 的 first_mb 位元），只有 Flush 會交——
    /// 「讀不完的來源沒有影像」在 2026-12-03 讓回放測試排查了一小時。把「邊界才交出」
    /// 釘成測試，之後寫假來源就知道要多放幾個 AU。
    /// </summary>
    [Fact]
    public void 組裝器要看到下一個AU的邊界才交出上一個AU()
    {
        var grouper = new QctekH264AccessUnitGrouper();
        var payload = new List<byte>([.. SpSc(), .. PpSc(), .. IdrSc()]);
        for (var i = 0; i < 8; i++)
        {
            payload.AddRange(SliceSc());
        }

        var units = grouper.Append([.. payload]);
        Assert.True(units.Count >= 1, $"units={units.Count}");
    }
}
