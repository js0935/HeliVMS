using System.Net.Sockets;

namespace HeliVMS.Devices.Pongee;

/// <summary>
/// Pongee 門禁 RS-485 匯流排的 TCP 傳輸：經 PC-T100（RS-485 轉 TCP/IP 介面，固定埠 4001／4002）連到匯流排上的控制器／讀卡機。
/// <para>
/// 協定不能交錯問答，所以用 <see cref="SemaphoreSlim"/> 序列化；
/// 逾時或任何例外都直接斷線（連線狀態未知時留著用只會讓下一筆問答對到上一筆的回應），
/// 下一次呼叫自動重連。
/// </para>
/// </summary>
public sealed class PongeeTcpTransport : IPongeeTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TcpClient? _client;
    private NetworkStream? _stream;
    private bool _disposed;

    public PongeeTcpTransport(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("控制器位址不能是空白。", nameof(host));
        }

        if (port <= 0 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "埠號必須在 1–65535 之間。");
        }

        _host = host.Trim();
        _port = port;
    }

    /// <inheritdoc />
    public async Task<string> ExchangeAsync(
        byte[] request,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "逾時必須大於 0。");
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            try
            {
                await EnsureConnectedAsync(timeoutCts.Token).ConfigureAwait(false);
                await _stream!.WriteAsync(request, timeoutCts.Token).ConfigureAwait(false);
                await _stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                var line = await ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
                if (line is null)
                {
                    Reset();
                    throw new IOException("Pongee 控制器在回應前關閉連線。");
                }

                return line;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Reset();
                throw new TimeoutException($"Pongee 控制器在 {timeout.TotalMilliseconds:0} 毫秒內沒有回應。");
            }
            catch
            {
                Reset();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Reset();
        // 不處置 _gate：進行中的 ExchangeAsync 會在 finally 呼叫 Release()，
        // 對已處置的 SemaphoreSlim 會擲 ObjectDisposedException。沒有 WaitHandle 時不需要處置。
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_client is { Connected: true } && _stream is not null)
        {
            return;
        }

        Reset();
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(_host, _port, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // 連線失敗的 TcpClient 也要釋放，否則每次重連失敗都留一個未釋放的 socket 等 GC。
            client.Dispose();
            throw;
        }

        _client = client;
        _stream = client.GetStream();
    }

    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var reader = new PongeeResponseReader();
        var buffer = new byte[512];
        while (true)
        {
            var read = await _stream!.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return null;
            }

            var lines = reader.Append(buffer.AsSpan(0, read));
            if (lines.Count > 0)
            {
                return lines[0];
            }
        }
    }

    private void Reset()
    {
        try
        {
            _stream?.Dispose();
        }
        catch (Exception)
        {
            // 斷線清理失敗不影響下一輪重連。
        }

        try
        {
            _client?.Dispose();
        }
        catch (Exception)
        {
            // 同上。
        }

        _stream = null;
        _client = null;
    }
}
