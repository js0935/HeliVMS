using System.Net.Sockets;

namespace HeliVMS.Core.Ntp;

/// <summary>一次成功的 NTP 查詢樣本（RFC 5905，M68）。</summary>
public sealed record NtpQuery(
    TimeSpan Offset,
    TimeSpan RoundTrip,
    byte Stratum,
    byte LeapIndicator,
    byte Version);

/// <summary>
/// SNTP 用戶端（M68，RFC 5905）——向伺服器送 MODE3 請求並由 4 時間戳計算時鐘偏移與往返延遲。
/// 純 BCL（UdpClient），零外部套件。逾時/網路失敗/無效樣本回傳 null；呼叫端的 <see cref="CancellationToken"/> 取消會正常傳播。
/// </summary>
public sealed class NtpClient
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    /// <summary>NTP-1900 與 Unix-1970 epoch 秒差。</summary>
    public const long NtpEpochToUnixSeconds = 2_208_988_800L;

    public async Task<NtpQuery?> QueryAsync(
        string server,
        int port = 123,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        using var udp = new UdpClient(server, port);
        var budget = timeout ?? DefaultTimeout;
        if (budget <= TimeSpan.Zero)
        {
            return null;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(budget);

        var t1 = DateTime.UtcNow;
        var request = NtpFrames.BuildRequestUtc(t1);
        try
        {
            await udp.SendAsync(request.AsMemory(), timeoutCts.Token).ConfigureAwait(false);

            // 非阻塞接收：逾時由 CancelAfter 觸發，不佔住 threadpool thread；外部 ct 取消則向上傳播。
            var received = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            var t4 = DateTime.UtcNow;
            return NtpFrames.TryParseResponse(received.Buffer, t1, t4, out var query) ? query : null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
        catch (ObjectDisposedException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>把 1900-epoch 的 NTP 秒（含分數）轉為 DateTime（UTC）。</summary>
    public static DateTime NtpSecondsToDateTime(uint seconds, uint fraction)
    {
        var whole = (long)seconds - NtpEpochToUnixSeconds;
        var ticks = whole * TimeSpan.TicksPerSecond
            + (long)(fraction / 4_294_967_296.0 * TimeSpan.TicksPerSecond);
        return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(ticks);
    }

    /// <summary>DateTime（UTC）轉為 NTP 秒＋分數（RFC 5905 時間戳場）。</summary>
    public static (uint Seconds, uint Fraction) DateTimeToNtp(DateTime utc)
    {
        var ticks = utc.Ticks;
        var whole = (long)DateTimeToUnixSeconds(utc) + NtpEpochToUnixSeconds;
        var fracTicks = ticks % TimeSpan.TicksPerSecond;
        var fraction = (uint)(fracTicks / (double)TimeSpan.TicksPerSecond * 4_294_967_296.0);
        return ((uint)whole, fraction);
    }

    private static long DateTimeToUnixSeconds(DateTime utc)
        => utc.Ticks / TimeSpan.TicksPerSecond - 62135596800L;
}