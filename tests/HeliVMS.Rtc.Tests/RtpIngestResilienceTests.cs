using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using HeliVMS.Rtc;

namespace HeliVMS.Rtc.Tests;

/// <summary>
/// ingest 端「回呼壞掉不能拖垮整條收包」的守門（§224）。
///
/// <para>
/// 這條 pump 迴圈是 ffmpeg→本機→瀏覽器的唯一入口。訂閱者（單一觀看者的轉送）與診斷回呼
/// （來源變更）都跑在迴圈裡，它們丟例外若往上冒，整個 Task 就 fault、之後再也沒人收封包——
/// 畫面永遠停在最後一張，而日誌只有一行與畫面無關的例外。現場「一位觀看者的連線剛好死掉」
/// 是常態，不是要讓整條串流陪葬的系統性錯誤。
/// </para>
/// <para>用真的 loopback UDP 送真的封包，掛 <c>rtc-io</c> collection 避免埠被搶。</para>
/// </summary>
[Collection(RtcIoCollection.Name)]
public class RtpIngestResilienceTests
{
    private static byte[] Packet(ushort sequenceNumber, uint ssrc = 0x03E8CAFE)
    {
        var packet = new byte[RtpHeader.FixedHeaderSize + 5];
        packet[0] = 0x80;
        packet[1] = 0x80 | LiveEncodeOptions.PayloadType;
        packet[2] = (byte)(sequenceNumber >> 8);
        packet[3] = (byte)sequenceNumber;
        packet[8] = (byte)(ssrc >> 24);
        packet[9] = (byte)(ssrc >> 16);
        packet[10] = (byte)(ssrc >> 8);
        packet[11] = (byte)ssrc;
        packet[16] = 0x65;
        return packet;
    }

    private static async Task SendAsync(RtpIngest ingest, params ushort[] sequences)
    {
        using var udp = new UdpClient();
        foreach (var seq in sequences)
        {
            await udp.SendAsync(Packet(seq), ingest.Target, CancellationToken.None);
        }
    }

    private static async Task WaitForPacketsAsync(RtpIngest ingest, long expected)
    {
        var deadline = Stopwatch.StartNew();
        while (ingest.PacketCount < expected && deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(10);
        }

        Assert.True(
            ingest.PacketCount >= expected,
            $"等不到第 {expected} 個封包（實際 {ingest.PacketCount}）——收包迴圈可能已被例外打死");
    }

    [Fact]
    public async Task 訂閱者丟例外不會讓收包停擺()
    {
        await using var ingest = new RtpIngest();
        var seen = 0;
        ingest.OnPacket = (_, _) =>
        {
            Interlocked.Increment(ref seen);
            throw new InvalidOperationException("觀看者連線死了");
        };
        ingest.Start();

        await SendAsync(ingest, 1, 2, 3);

        await WaitForPacketsAsync(ingest, 3);
        Assert.True(seen >= 3, $"回呼只被叫了 {seen} 次");
    }

    [Fact]
    public async Task 來源變更回呼丟例外不會讓收包停擺()
    {
        await using var ingest = new RtpIngest();
        var sourceChanges = 0;
        ingest.OnSourceChange = (_, _, _) =>
        {
            Interlocked.Increment(ref sourceChanges);
            throw new InvalidOperationException("診斷回呼爆了");
        };
        ingest.Start();

        using (var udp = new UdpClient())
        {
            await udp.SendAsync(Packet(1, ssrc: 0x11111111), ingest.Target, CancellationToken.None);
            await WaitForPacketsAsync(ingest, 1);
            await udp.SendAsync(Packet(2, ssrc: 0x22222222), ingest.Target, CancellationToken.None);
            await WaitForPacketsAsync(ingest, 2);
            await udp.SendAsync(Packet(3, ssrc: 0x22222222), ingest.Target, CancellationToken.None);
        }

        await WaitForPacketsAsync(ingest, 3);
        Assert.Equal(1, sourceChanges);
    }
}
