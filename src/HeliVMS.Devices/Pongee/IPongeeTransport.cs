namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Pongee 控制器的一問一答傳輸面：送出封包、等一行回應（已去掉 CR LF）。
/// 協定是半雙工、沒有 checksum，所以「逾時」與「對端關線」都必須明確拋例外，
/// 不能回空字串讓上層誤以為是無資料（<c>T&lt;04&gt;00</c>）。
/// </summary>
public interface IPongeeTransport : IDisposable
{
    /// <summary>
    /// 送出一個請求並等一行回應。
    /// </summary>
    /// <exception cref="TimeoutException">在 <paramref name="timeout"/> 內沒有收到完整回應。</exception>
    /// <exception cref="IOException">對端在回應前關閉連線。</exception>
    Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default);
}
