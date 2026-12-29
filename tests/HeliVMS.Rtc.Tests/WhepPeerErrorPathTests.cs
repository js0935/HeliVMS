using System.Reflection;
using HeliVMS.Rtc;

namespace HeliVMS.Rtc.Tests;

/// <summary>
/// <see cref="WhepPeer"/> 的協商錯誤與關閉路徑（§325）：不碰 ffmpeg、不連攝影機。
/// 把守：過大或不相容的 offer 要轉成 <see cref="WhepNegotiationException"/>（端點回 400），
/// 不是把 SIPSorcery 原始例外丟成 500；關閉與釋放可重複呼叫且清理例外不外洩。
/// </summary>
[Collection(RtcIoCollection.Name)]
public sealed class WhepPeerErrorPathTests
{
    private static WhepOptions Options() => new() { StunServers = [], TurnServers = [] };

    [Fact]
    public async Task offer過大時直接回報協商錯誤()
    {
        using var peer = new WhepPeer(Options());
        var huge = new string('x', WhepLimits.MaxOfferBytes + 1);

        var ex = await Assert.ThrowsAsync<WhepNegotiationException>(
            () => peer.NegotiateAsync(huge, CancellationToken.None));

        Assert.Contains("offer 過大", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 不合法SDP的offer轉成明確協商錯誤()
    {
        using var peer = new WhepPeer(Options());

        // 完全不是 SDP 的內容：不管是解析丟例外還是回錯誤碼，都必須變成 WhepNegotiationException。
        var ex = await Assert.ThrowsAsync<WhepNegotiationException>(
            () => peer.NegotiateAsync("not an sdp at all", CancellationToken.None));

        Assert.True(
            ex.Message.Contains("offer 不是合法的 SDP", StringComparison.Ordinal)
            || ex.Message.Contains("無法與瀏覽器協商視訊格式", StringComparison.Ordinal),
            "錯誤訊息應說明是 SDP 解析失敗或格式不相容：" + ex.Message);
    }

    [Fact]
    public async Task 只提供VP8的offer會被判不相容()
    {
        using var peer = new WhepPeer(Options());

        const string vp8OnlyOffer = """
            v=0
            o=- 1 2 IN IP4 127.0.0.1
            s=-
            t=0 0
            a=group:BUNDLE 0
            m=video 9 UDP/TLS/RTP/SAVPF 100
            c=IN IP4 0.0.0.0
            a=rtcp:9 IN IP4 0.0.0.0
            a=ice-ufrag:abcd
            a=ice-pwd:abcdefghijklmnopqrstuvwx
            a=ice-options:trickle
            a=fingerprint:sha-256 51:9B:B9:AE:FD:3C:DA:C6:B0:B3:C1:98:AF:E6:73:E2:76:34:7A:E4:9E:15:E2:9E:ED:A8:98:01:35:10:08:20
            a=setup:actpass
            a=mid:0
            a=recvonly
            a=rtcp-mux
            a=rtpmap:100 VP8/90000
            """;

        var ex = await Assert.ThrowsAsync<WhepNegotiationException>(
            () => peer.NegotiateAsync(vp8OnlyOffer, CancellationToken.None));

        Assert.Contains("無法與瀏覽器協商視訊格式", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void 關閉與釋放可重複呼叫且清理例外不外洩()
    {
        var peer = new WhepPeer(Options());

        peer.Close("first");
        peer.Close("second");
        peer.Dispose();
        peer.Dispose();

        // 繞過 _disposed 旗標，逼 Close／Dispose 真的打到已釋放的底層連線（防禦性 catch）。
        var disposedField = typeof(WhepPeer).GetField("_disposed", BindingFlags.NonPublic | BindingFlags.Instance)!;
        disposedField.SetValue(peer, false);
        peer.Close("after dispose");
        disposedField.SetValue(peer, false);
        peer.Dispose();
    }
}
