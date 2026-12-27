using System.Net;
using System.Net.Sockets;
using HeliVMS.Qctek.Alarm;
using HeliVMS.Qctek.Nemo;

namespace HeliVMS.Qctek.Tests;

/// <summary>警報回報客戶端：loopback 假 CMS 實測 HELLO／週期保活／事件／重連／停止。</summary>
public class QctekAlarmClientTests
{
    /// <summary>假 CMS：接受連線、以 NEMO 框解析訊息、可主動斷線（模擬 CMS 重啟）。</summary>
    private sealed class FakeCms : IAsyncDisposable
    {
        private TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;
        private readonly List<string> _received = [];
        private readonly object _gate = new();
        private TcpClient? _current;
        private int _connections;
        private bool _offline;

        public FakeCms()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public int Port { get; }

        public int ConnectionCount
        {
            get { lock (_gate) { return _connections; } }
        }

        public IReadOnlyList<string> Received
        {
            get { lock (_gate) { return [.. _received]; } }
        }

        public void CloseCurrent()
        {
            lock (_gate)
            {
                _current?.Close();
            }
        }

        /// <summary>
        /// 模擬 CMS 重啟中的「完全連不上」：關掉現有連線並停止監聽，
        /// 用戶端的重連會直接失敗（不是連上後立刻被關），排隊中的事件才不會被寫進死連線。
        /// </summary>
        public void GoOffline()
        {
            lock (_gate)
            {
                _offline = true;
                _current?.Close();
                _current = null;
            }

            _listener.Stop();
        }

        /// <summary>恢復監聽（同一個埠），讓用戶端的下一次重連成功。</summary>
        public void GoOnline()
        {
            lock (_gate)
            {
                if (!_offline)
                {
                    return;
                }

                _offline = false;
            }

            // 原本的 TcpListener 是用埠 0 建的：Stop() 之後再 Start() 會綁到新的隨機埠，
            // 用戶端連舊埠只會一直吃 ConnectionRefused。所以這裡用原本的 Port 重建一個。
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var listener = new TcpListener(IPAddress.Loopback, Port);
                    listener.Start();
                    _listener = listener;
                    return;
                }
                catch (SocketException) when (attempt < 40)
                {
                    Thread.Sleep(25);
                }
            }
        }

        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    // GoOffline() 停掉監聽時 Accept 會失敗；等 GoOnline() 重新 Start 後再繼續。
                    await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                lock (_gate)
                {
                    _current = client;
                    _connections++;
                }

                _ = Task.Run(() => ReadLoopAsync(client, cancellationToken), CancellationToken.None);
            }
        }

        private async Task ReadLoopAsync(TcpClient client, CancellationToken cancellationToken)
        {
            using (client)
            {
                var stream = client.GetStream();
                var pending = new List<byte>();
                var buffer = new byte[512];
                while (!cancellationToken.IsCancellationRequested)
                {
                    int count;
                    try
                    {
                        count = await stream.ReadAsync(buffer.AsMemory(), cancellationToken);
                    }
                    catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
                    {
                        return;
                    }

                    if (count == 0)
                    {
                        return;
                    }

                    pending.AddRange(buffer.AsSpan(0, count));
                    while (NemoMessage.TryDecodeText(pending.ToArray(), out var message, out var used))
                    {
                        lock (_gate)
                        {
                            _received.Add(message);
                        }

                        pending.RemoveRange(0, used);
                    }
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try
            {
                await _acceptLoop;
            }
            catch (OperationCanceledException)
            {
            }

            _cts.Dispose();
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50);
        }

        return condition();
    }

    private static QctekAlarmClient CreateClient(
        FakeCms cms,
        TimeSpan hello,
        TimeSpan reconnect,
        Action<string>? log = null,
        int queueCapacity = 256)
        => new(new QctekAlarmOptions
        {
            CmsHost = "127.0.0.1",
            CmsPort = cms.Port,
            Info = "test-info",
            HelloInterval = hello,
            ReconnectDelay = reconnect,
            QueueCapacity = queueCapacity,
            Log = log,
        });

    [Fact]
    public async Task 連上CMS後第一則訊息是HELLO且以NEMO框傳送()
    {
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));
        client.Start();

        // 假 CMS 用 NemoMessage 拆框——收到完整 HELLO 即證明框格式與 payload 都對。
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));
        Assert.Equal("ALARM_HELLO 1 =test-info", cms.Received[0]);
    }

    [Fact]
    public async Task 保活是週期重送HELLO而不是KEEP_ALIVE()
    {
        // QCV8001 的發送端沒有 ALARM_KEEP_ALIVE 字串（它只出現在 CMS 的接收分派器），
        // 保活靠連線主控迴圈週期重送 HELLO——送錯命令會讓 CMS 把它當未知訊息。
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(200));
        client.Start();

        Assert.True(await WaitUntilAsync(
            () => cms.Received.Count(r => r.StartsWith("ALARM_HELLO", StringComparison.Ordinal)) >= 3,
            TimeSpan.FromSeconds(10)));
        Assert.DoesNotContain(cms.Received, r => r.Contains("KEEP_ALIVE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 事件以ALARM_MSG送出且欄位順序正確()
    {
        // 欄位順序由發送端（QC_Alarm 0x18150 的 sprintf_s 槽序）與 CMS 解析器
        // （QC_RM_Alarm 0x4a14 的讀回段）雙向校準：id 相機 年 月 日 時 分 秒
        // 之後才是 $Name/$Describe/類型/$Pri/$Live/=%s。
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));

        client.Report(new QctekAlarmEvent(
            CameraNumber: 7,
            LocalTime: new DateTime(2026, 11, 8, 14, 5, 9),
            Name: "大門",
            Describe: "motion 12%",
            Priority: 0,
            EventType: "motion"));

        Assert.True(await WaitUntilAsync(
            () => cms.Received.Any(r => r.StartsWith("ALARM_MSG", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(10)));
        var msg = cms.Received.First(r => r.StartsWith("ALARM_MSG", StringComparison.Ordinal));
        Assert.Equal(
            "ALARM_MSG 1 7 2026 11 8 14 5 9 $Name:大門 Describe:motion 12% motion $Pri:0 $Live:-1 =test-info",
            msg);
    }

    [Fact]
    public async Task 事件在斷線期間排隊且重連後補送()
    {
        // 現場情境：CMS 重啟的幾秒內發生的偵測不能無聲消失——事件進佇列，
        // 重連後補送（送出途中斷線的那一筆才會遺失）。
        //
        // §133 穩定化：原本關掉連線後固定睡 150ms 再 Report，CI 忙的時候用戶端可能還沒
        // 發現斷線，事件就寫進死掉的 socket 被吞掉。現在改成條件等待：
        // 1) GoOffline() 連監聽一起停掉（重連會直接失敗，不會「連上又立刻被關」）；
        // 2) 等到用戶端記錄「連線中斷」＝它已進入重連路徑、手上沒有 socket；
        // 3) 這時才 Report，並等佇列數真的變成 1；
        // 4) GoOnline() 後等補送。
        var logs = new List<string>();
        await using var cms = new FakeCms();
        await using var client = CreateClient(
            cms,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(200),
            line =>
            {
                lock (logs)
                {
                    logs.Add(line);
                }
            });
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));

        cms.GoOffline();

        Assert.True(
            await WaitUntilAsync(() =>
            {
                lock (logs)
                {
                    return logs.Any(l => l.Contains("連線中斷", StringComparison.Ordinal));
                }
            }, TimeSpan.FromSeconds(10)),
            "CMS 下線後用戶端沒有進入重連路徑（沒看到「連線中斷」日誌）");

        client.Report(new QctekAlarmEvent(3, new DateTime(2026, 1, 2, 3, 4, 5), "車道", "offline"));

        Assert.True(
            await WaitUntilAsync(() => client.PendingCount == 1, TimeSpan.FromSeconds(5)),
            $"斷線期間事件沒有留在佇列（PendingCount={client.PendingCount}）");

        cms.GoOnline();

        Assert.True(
            await WaitUntilAsync(
                () => cms.Received.Any(r =>
                    r.StartsWith("ALARM_MSG ", StringComparison.Ordinal) &&
                    r.Contains(" 3 2026 1 2 3 4 5 ", StringComparison.Ordinal)),
                TimeSpan.FromSeconds(20)),
            "重連後沒有補送斷線期間排隊的事件；收到=" + string.Join("|", cms.Received) + "；pending=" + client.PendingCount);
    }

    [Fact]
    public async Task 斷線期間的事件超過佇列上限時丟最舊的()
    {
        // §135：斷線期間的事件不能無界成長——佇列上限（預設 256）到了就丟最舊的，
        // 重連後只補送最後留下來的那些（QCV8001 的待送槽同樣是滿了就丟）。
        var logs = new List<string>();
        await using var cms = new FakeCms();
        await using var client = CreateClient(
            cms,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromMilliseconds(200),
            line =>
            {
                lock (logs)
                {
                    logs.Add(line);
                }
            },
            queueCapacity: 8);
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));

        cms.GoOffline();
        Assert.True(
            await WaitUntilAsync(() =>
            {
                lock (logs)
                {
                    return logs.Any(l => l.Contains("連線中斷", StringComparison.Ordinal));
                }
            }, TimeSpan.FromSeconds(10)),
            "CMS 下線後用戶端沒有進入重連路徑");

        for (var camera = 1; camera <= 20; camera++)
        {
            client.Report(new QctekAlarmEvent(camera, new DateTime(2026, 1, 2, 3, 4, 5), "車道", "offline"));
        }

        Assert.True(
            await WaitUntilAsync(() => client.PendingCount == 8, TimeSpan.FromSeconds(5)),
            $"佇列沒有被裁到上限 8（PendingCount={client.PendingCount}）");

        cms.GoOnline();

        Assert.True(
            await WaitUntilAsync(
                () => cms.Received.Count(r => r.StartsWith("ALARM_MSG ", StringComparison.Ordinal)) >= 8,
                TimeSpan.FromSeconds(20)),
            "重連後沒有補送佇列中的事件");

        // 只送最後 8 筆（相機 13–20），且順序不變。
        var sent = cms.Received.Where(r => r.StartsWith("ALARM_MSG ", StringComparison.Ordinal)).ToList();
        Assert.Equal(8, sent.Count);
        for (var i = 0; i < 8; i++)
        {
            Assert.Contains($" {13 + i} 2026 1 2 3 4 5 ", sent[i]);
        }
    }

    [Fact]
    public async Task 重連後HELLO使用新的連線識別()
    {
        // QCV8001 的 %d 是「每條連線的計數」——重連是新連線、要拿新識別，
        // 否則 CMS 會把它綁回已死掉的舊連線格。
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));
        cms.CloseCurrent();

        Assert.True(await WaitUntilAsync(
            () => cms.Received.Any(r => r.StartsWith("ALARM_HELLO 2 ", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task 停止後不再送出訊息()
    {
        await using var cms = new FakeCms();
        var client = CreateClient(cms, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(200));
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));

        await client.StopAsync();
        await Task.Delay(300); // 讓停止前已在管線中的訊息落地
        var countAtStop = cms.Received.Count;
        await Task.Delay(700);
        Assert.Equal(countAtStop, cms.Received.Count);

        await client.DisposeAsync();
    }

    // ── 生命週期守門（§219）──────────────────────────────────────────────────

    [Fact]
    public async Task 啟動前不執行停止後回到未執行()
    {
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));

        Assert.False(client.IsRunning);

        client.Start();
        Assert.True(client.IsRunning);

        await client.StopAsync();
        Assert.False(client.IsRunning);
    }

    /// <summary>
    /// 重複呼叫 Start 不可以開第二條回報迴圈：那會讓同一筆事件送兩次、
    /// 也讓 CMS 看到兩條同識別的連線。
    /// </summary>
    /// <summary>
    /// 啟動後立刻停止：背景迴圈可能還沒真正開跑就被 StopAsync 收掉。這條抓到的是一個真的競態
    /// （<c>_cts</c> 被設回 null 後才讀 <c>_cts.Token</c> → NullReferenceException，由 StopAsync 等待
    /// 迴圈時浮出來）。修法是 Start 先把 CTS 收進區域變數再交給背景工作。
    /// </summary>
    [Fact]
    public async Task 啟動後立刻停止不會出現未處理例外()
    {
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));

        client.Start();
        await client.StopAsync();

        Assert.False(client.IsRunning);
    }

    [Fact]
    public async Task 重複啟動不會開第二條回報迴圈()
    {
        await using var cms = new FakeCms();
        await using var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));

        client.Start();
        client.Start();

        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));
        await Task.Delay(500);
        Assert.Equal(1, cms.ConnectionCount);
    }

    [Fact]
    public async Task 停止後排入的事件會被忽略()
    {
        await using var cms = new FakeCms();
        var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));

        await client.DisposeAsync();
        client.Report(new QctekAlarmEvent(
            CameraNumber: 1,
            LocalTime: DateTime.Now,
            Name: "motion",
            Describe: "after-dispose"));

        Assert.Equal(0, client.PendingCount);
    }

    [Fact]
    public async Task 重複釋放客戶端不會丟例外()
    {
        await using var cms = new FakeCms();
        var client = CreateClient(cms, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));
        client.Start();
        Assert.True(await WaitUntilAsync(() => cms.Received.Count >= 1, TimeSpan.FromSeconds(10)));

        await client.DisposeAsync();
        await client.DisposeAsync();

        Assert.False(client.IsRunning);
    }

}
