using System.Net;
using System.Net.Sockets;
using System.Text;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// Loopback 假 Pongee 控制器：接受連線、把收到的位元組當一筆請求交給處理常式，
/// 由處理常式決定回什麼（或直接關線）。沒有實機時，傳輸層的行為全靠它釘住。
/// </summary>
internal sealed class FakePongeeServer : IAsyncDisposable
{
    /// <summary>處理一筆請求；回 <c>true</c> 保持連線，回 <c>false</c> 關閉連線。</summary>
    public delegate Task<bool> Handler(string request, NetworkStream stream, CancellationToken cancellationToken);

    private readonly TcpListener _listener;
    private readonly Handler _handler;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<string> _requests = [];
    private readonly Task _loop;

    public FakePongeeServer(Handler handler)
    {
        _handler = handler;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        _loop = Task.Run(AcceptLoopAsync);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_requests)
            {
                return _requests.ToArray();
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // 收尾時 Accept 被取消是預期行為。
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            var buffer = new byte[256];
            while (!_cts.IsCancellationRequested)
            {
                int read;
                try
                {
                    read = await stream.ReadAsync(buffer, _cts.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    break;
                }

                if (read == 0)
                {
                    break;
                }

                var request = Encoding.ASCII.GetString(buffer, 0, read);
                lock (_requests)
                {
                    _requests.Add(request);
                }

                bool keepOpen;
                try
                {
                    keepOpen = await _handler(request, stream, _cts.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    break;
                }

                if (!keepOpen)
                {
                    break;
                }
            }
        }
    }
}
