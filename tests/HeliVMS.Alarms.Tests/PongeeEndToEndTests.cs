using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HeliVMS.Devices.Pongee;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 門禁端到端驗證（§90 的無硬體替代）：用 loopback 的「模擬控制器」跑真正的 socket，
/// 把 PongeeTcpTransport → PongeeDoorMonitor → door_events 與 PongeeDoorCommandService 整條鏈路串起來。
/// 沒有這條測試，每一層各自綠、接起來卻可能是錯的（位址、回應字元、去重、退避）。
/// </summary>
public class PongeeEndToEndTests : IDisposable
{
    private sealed class LoopbackController : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly ConcurrentQueue<string> _records = new();
        private readonly List<string> _requests = [];
        private readonly Task _loop;
        private volatile bool _closeNextRequest;

        public LoopbackController()
        {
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

        public void EnqueueRecord(string raw) => _records.Enqueue(raw);

        /// <summary>下一次收到的請求不回應、直接關線（模擬控制器掉線）。</summary>
        public void CloseNextRequest() => _closeNextRequest = true;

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
                catch (Exception)
                {
                    break;
                }

                _ = Task.Run(() => ServeAsync(client));
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = new byte[64];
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

                    if (_closeNextRequest)
                    {
                        _closeNextRequest = false;
                        break;
                    }

                    string reply;
                    if (request.StartsWith("\u0006DO", StringComparison.Ordinal))
                    {
                        reply = "T\u0006" + request.Substring(3, 2) + "\r\n";
                    }
                    else if (_records.TryDequeue(out var record))
                    {
                        reply = record + "\r\n";
                    }
                    else
                    {
                        reply = "T\u000400\r\n";
                    }

                    try
                    {
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), _cts.Token).ConfigureAwait(false);
                        await stream.FlushAsync(_cts.Token).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        break;
                    }
                }
            }
        }
    }

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly DoorEventRepository _events;

    public PongeeEndToEndTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-pongee-e2e-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _events = new DoorEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task 迴路模擬控制器的一筆刷卡會走完整條鏈路進door_events()
    {
        await using var controller = new LoopbackController();
        controller.EnqueueRecord("REC-E2E-1");
        var deviceId = _devices.Add("一樓門禁", "127.0.0.1", controller.Port, timeoutMs: 2000);
        _doors.Add(deviceId, 3, "前門", "In");
        var device = _devices.Get(deviceId)!;
        var doors = _doors.ListByDevice(deviceId);
        using var transport = new PongeeTcpTransport("127.0.0.1", controller.Port);
        using var monitor = new PongeeDoorMonitor(device, doors, transport, _events);

        var inserted = await monitor.PollOnceAsync();

        Assert.Equal(1, inserted);
        var row = _events.Query(new DoorEventQuery(DeviceId: (int)deviceId)).Single();
        Assert.Equal("REC-E2E-1", row.CardId);
        Assert.Equal("REC-E2E-1", row.Raw);
        Assert.Equal("In", row.Direction);
        Assert.False(row.Granted);
        Assert.Equal("unparsed", row.Reason);
        Assert.Contains("\u0005DO03", controller.Requests);
    }

    [Fact]
    public async Task 迴路模擬控制器的開門命令回T06才算成功()
    {
        await using var controller = new LoopbackController();
        var deviceId = _devices.Add("一樓門禁", "127.0.0.1", controller.Port, timeoutMs: 2000);
        var doorId = _doors.Add(deviceId, 3, "前門", "In");
        var service = new PongeeDoorCommandService(
            id =>
            {
                var door = _doors.Get(id);
                return door is null ? null : new PongeeDoorTarget(door.Id, door.Name, door.Enabled, door.DeviceId, door.Address);
            },
            id =>
            {
                var device = _devices.Get(id);
                return device is null ? null : new PongeeDeviceEndpoint(device.Id, device.Name, device.Enabled, device.Host, device.Port, device.TimeoutMs);
            },
            (host, port) => new PongeeTcpTransport(host, port));

        var result = await service.OpenDoorAsync(doorId);

        Assert.True(result.Opened);
        Assert.Contains("\u0006DO03", controller.Requests);
    }

    [Fact]
    public async Task 迴路模擬控制器回未知狀態時不會寫進door_events()
    {
        await using var controller = new LoopbackController();
        controller.EnqueueRecord("T\u000712");
        var deviceId = _devices.Add("一樓門禁", "127.0.0.1", controller.Port, timeoutMs: 2000);
        _doors.Add(deviceId, 3, "前門", "In");
        var device = _devices.Get(deviceId)!;
        using var transport = new PongeeTcpTransport("127.0.0.1", controller.Port);
        using var monitor = new PongeeDoorMonitor(device, _doors.ListByDevice(deviceId), transport, _events);

        var inserted = await monitor.PollOnceAsync();

        Assert.Equal(0, inserted);
        Assert.Empty(_events.Query(new DoorEventQuery(DeviceId: (int)deviceId)));
    }

    [Fact]
    public async Task 模擬控制器掉線後輪詢會退避並在恢復後繼續讀()
    {
        await using var controller = new LoopbackController();
        controller.CloseNextRequest();
        controller.EnqueueRecord("REC-E2E-2");
        var deviceId = _devices.Add("一樓門禁", "127.0.0.1", controller.Port, timeoutMs: 2000);
        _doors.Add(deviceId, 3, "前門", "In");
        var device = _devices.Get(deviceId)!;
        using var transport = new PongeeTcpTransport("127.0.0.1", controller.Port);
        using var monitor = new PongeeDoorMonitor(device, _doors.ListByDevice(deviceId), transport, _events);

        Assert.Equal(0, await monitor.PollOnceAsync());   // 掉線
        Assert.Equal(0, await monitor.PollOnceAsync());   // 退避跳過
        Assert.Equal(1, await monitor.PollOnceAsync());   // 恢復後讀到

        var row = _events.Query(new DoorEventQuery(DeviceId: (int)deviceId)).Single();
        Assert.Equal("REC-E2E-2", row.Raw);
    }
}
