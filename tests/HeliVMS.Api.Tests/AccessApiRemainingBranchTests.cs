using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HeliVMS.Alarms;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 門禁與周邊 API 的剩餘錯誤分支（§296）：排程／巡邏／帳號／設定驗證、
/// 門設定與電梯更新、遠端開門與控制器命令 502、卡片批次與編輯、
/// 訪客更新／預約、告警規則／分享／遮蔽／處置、影音與裝置、證據備份等。
/// 全部走 HTTP 與 loopback 假控制器，不需要硬體或實機封包。
/// </summary>
public sealed class AccessApiRemainingBranchTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private static SqliteStore Store(ApiFactory factory)
    {
        var store = new SqliteStore(factory.DbPath);
        store.Initialize();
        return store;
    }

    private static async Task<JsonDocument> ReadJson(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static async Task<long> ReadId(HttpResponseMessage response)
    {
        using var doc = await ReadJson(response);
        return doc.RootElement.GetProperty("id").GetInt64();
    }

    private static (TcpListener Listener, int Port) StartLoopback()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return (listener, ((IPEndPoint)listener.LocalEndpoint).Port);
    }

    [Fact]
    public async Task 排程與巡邏端點驗證與刪除不存在回404()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var body in new object[]
                 {
                     new { channelId = 0, daysMask = 0, startMinute = 0, endMinute = 1, enabled = true },
                     new { channelId = 1, daysMask = 0, startMinute = 1440, endMinute = 1, enabled = true },
                     new { channelId = 1, daysMask = 0, startMinute = 10, endMinute = 5, enabled = true },
                 })
        {
            var response = await client.PostAsJsonAsync("/api/recording/schedules", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var schedule = await client.PostAsJsonAsync(
            "/api/recording/schedules",
            new { channelId = 1, daysMask = 62, startMinute = 540, endMinute = 1020, enabled = true });
        Assert.Equal(HttpStatusCode.OK, schedule.StatusCode);
        var scheduleId = await ReadId(schedule);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/recording/schedules/{scheduleId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/recording/schedules/{scheduleId}")).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/patrols", new
            {
                name = "巡邏",
                channelId = 0,
                enabled = true,
                windowStart = "08:00",
                windowEnd = "18:00",
                steps = Array.Empty<object>(),
            })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/patrols", new
            {
                name = "",
                channelId = 1,
                enabled = true,
                steps = Array.Empty<object>(),
            })).StatusCode);

        var patrol = await client.PostAsJsonAsync("/api/patrols", new
        {
            name = "日巡",
            channelId = 1,
            enabled = true,
            windowStart = "08:00",
            windowEnd = "18:00",
            steps = new[] { new { presetName = "P1", dwellSeconds = 5 } },
        });
        Assert.Equal(HttpStatusCode.Created, patrol.StatusCode);
        var patrolId = await ReadId(patrol);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync($"/api/patrols/{patrolId}", new
            {
                name = "日巡",
                channelId = 0,
                enabled = true,
                steps = Array.Empty<object>(),
            })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync("/api/patrols/999999", new
            {
                name = "不存在",
                channelId = 1,
                enabled = true,
                steps = Array.Empty<object>(),
            })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/patrols/{patrolId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/patrols/999999")).StatusCode);
    }

    [Fact]
    public async Task 帳號端點建立更新刪除的驗證與顯示名稱清空()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/accounts", new { username = "", password = "", role = "operator" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/accounts", new { username = "bad-role", password = "p", role = "root" })).StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/accounts",
            new { username = "branch-user", password = "secret", role = "viewer", displayName = "原本" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = await ReadId(created);

        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync(
                "/api/accounts",
                new { username = "branch-user", password = "secret", role = "viewer" })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync("/api/accounts/999999", new { role = "viewer" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/api/accounts/{id}", new { role = "root" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/accounts/{id}", new { displayName = "   " })).StatusCode);

        using (var accounts = await ReadJson(await client.GetAsync("/api/accounts")))
        {
            var row = accounts.RootElement.EnumerateArray()
                .Single(e => e.GetProperty("username").GetString() == "branch-user");
            Assert.Equal(JsonValueKind.Null, row.GetProperty("displayName").ValueKind);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/accounts/999999")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/accounts/authenticate", new { username = "", password = "" })).StatusCode);
    }

    [Fact]
    public async Task 設定與查詢端點邊界回400或404()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/config", new { lockoutMinutes = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/config", new { alarmRetentionDays = 0 })).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync("/api/audit/export.csv?from=2026-01-02T00:00:00Z&to=2026-01-01T00:00:00Z")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/pos")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync("/api/access/stats?from=2026-01-01T00:00:00Z&to=2026-01-02T00:00:00Z&top=101")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/events/search?q=")).StatusCode);

        var tooLong = await client.PostAsJsonAsync(
            "/api/access/decode-preview",
            new { raw = new string('A', 4097) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/api/access/evaluate", new { doorId = 999999 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/access/evaluate", new { doorId, relayId = 97 })).StatusCode);
    }

    [Fact]
    public async Task 門設定更新分支與自動開門群組不存在視為未啟用()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync("/api/access/doors/999999", new { name = "x" })).StatusCode);
        foreach (var body in new object[]
                 {
                     new { defaultDirection = "Sideways" },
                     new { openSeconds = 0 },
                     new { antiPassbackMode = "bogus" },
                     new { repeatCardSeconds = 601 },
                 })
        {
            var response = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var updated = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new
        {
            name = "後門",
            defaultDirection = "Out",
            openSeconds = 15,
            antiPassbackMode = "single",
            repeatCardSeconds = 30,
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using (var doc = await ReadJson(updated))
        {
            Assert.Equal("後門", doc.RootElement.GetProperty("name").GetString());
            Assert.Equal("Out", doc.RootElement.GetProperty("defaultDirection").GetString());
            Assert.Equal(15, doc.RootElement.GetProperty("openSeconds").GetInt32());
        }

        using (var store = Store(factory))
        {
            store.Execute($"UPDATE access_doors SET auto_open_group_id = 999999 WHERE id = {doorId};");
        }

        var stale = await client.PatchAsJsonAsync($"/api/access/doors/{doorId}", new { name = "後門二" });
        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        using (var doc = await ReadJson(stale))
        {
            Assert.False(doc.RootElement.GetProperty("autoOpenActive").GetBoolean());
        }

        using var store2 = Store(factory);
        var audit = new AuditLogRepository(store2).List(new AuditLogQuery { Action = "access.door.settings" });
        Assert.Contains(audit, a => a.TargetId == doorId && a.Detail!.Contains("dir=Out", StringComparison.Ordinal)
            && a.Detail.Contains("open=15", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 控制器命令與遠端開門的失敗分支回502()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            new SettingsRepository(store).Set(AccessCommandDispatchPolicy.SettingKey, "1");
        }

        // 控制器回未知狀態：命令與開門都應是 502。
        var rejected = StartLoopback();
        var rejectedServer = Task.Run(async () =>
        {
            using var tcp = await rejected.Listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buffer = new byte[128];
            _ = await stream.ReadAsync(buffer);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("T\u000700\r\n"));
            await stream.FlushAsync();
            await Task.Delay(50);
        });
        long rejectedDevice;
        long rejectedDoor;
        using (var store = Store(factory))
        {
            var devices = new AccessDeviceRepository(store);
            var doors = new AccessDoorRepository(store);
            rejectedDevice = devices.Add("拒絕控制器", "127.0.0.1", rejected.Port, timeoutMs: 1500);
            rejectedDoor = doors.Add(rejectedDevice, 1, "拒絕門");
        }

        var rejectedCommand = await client.PostAsJsonAsync(
            $"/api/access/devices/{rejectedDevice}/command",
            new { command = "clock" });
        Assert.Equal(HttpStatusCode.BadGateway, rejectedCommand.StatusCode);
        await rejectedServer.WaitAsync(TimeSpan.FromSeconds(5));

        var rejectedDoorServer = Task.Run(async () =>
        {
            using var tcp = await rejected.Listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buffer = new byte[128];
            _ = await stream.ReadAsync(buffer);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("T\u000700\r\n"));
            await stream.FlushAsync();
            await Task.Delay(50);
        });
        var rejectedOpen = await client.PostAsJsonAsync(
            $"/api/access/doors/{rejectedDoor}/open",
            new { reason = "測試拒絕" });
        Assert.Equal(HttpStatusCode.BadGateway, rejectedOpen.StatusCode);
        using (var doc = await ReadJson(rejectedOpen))
        {
            Assert.Equal("Rejected", doc.RootElement.GetProperty("outcome").GetString());
        }
        await rejectedDoorServer.WaitAsync(TimeSpan.FromSeconds(5));
        rejected.Listener.Stop();

        // 控制器不回覆：逾時 → 502 Timeout。
        var timeout = StartLoopback();
        var timeoutServer = Task.Run(async () =>
        {
            using var tcp = await timeout.Listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buffer = new byte[128];
            _ = await stream.ReadAsync(buffer);
            await Task.Delay(900);
        });
        long timeoutDevice;
        long timeoutDoor;
        using (var store = Store(factory))
        {
            var devices = new AccessDeviceRepository(store);
            var doors = new AccessDoorRepository(store);
            timeoutDevice = devices.Add("逾時控制器", "127.0.0.1", timeout.Port, timeoutMs: 200);
            timeoutDoor = doors.Add(timeoutDevice, 1, "逾時門");
        }

        var timeoutCommand = await client.PostAsJsonAsync(
            $"/api/access/devices/{timeoutDevice}/command",
            new { command = "clock" });
        Assert.Equal(HttpStatusCode.BadGateway, timeoutCommand.StatusCode);
        using (var doc = await ReadJson(timeoutCommand))
        {
            Assert.Equal("Timeout", doc.RootElement.GetProperty("outcome").GetString());
        }

        var timeoutOpen = await client.PostAsJsonAsync($"/api/access/doors/{timeoutDoor}/open", new { });
        Assert.Equal(HttpStatusCode.BadGateway, timeoutOpen.StatusCode);
        using (var doc = await ReadJson(timeoutOpen))
        {
            Assert.Equal("Timeout", doc.RootElement.GetProperty("outcome").GetString());
        }

        await timeoutServer.WaitAsync(TimeSpan.FromSeconds(5));
        timeout.Listener.Stop();

        // 連線後立刻被關閉：離線 → 502 Offline。
        var offline = StartLoopback();
        var offlineServer = Task.Run(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                using var tcp = await offline.Listener.AcceptTcpClientAsync();
                await Task.Delay(20);
            }
        });
        long offlineDevice;
        long offlineDoor;
        using (var store = Store(factory))
        {
            var devices = new AccessDeviceRepository(store);
            var doors = new AccessDoorRepository(store);
            offlineDevice = devices.Add("離線控制器", "127.0.0.1", offline.Port, timeoutMs: 500);
            offlineDoor = doors.Add(offlineDevice, 1, "離線門");
        }

        var offlineCommand = await client.PostAsJsonAsync(
            $"/api/access/devices/{offlineDevice}/command",
            new { command = "clock" });
        Assert.Equal(HttpStatusCode.BadGateway, offlineCommand.StatusCode);
        using (var doc = await ReadJson(offlineCommand))
        {
            Assert.Equal("Offline", doc.RootElement.GetProperty("outcome").GetString());
        }

        var offlineOpen = await client.PostAsJsonAsync($"/api/access/doors/{offlineDoor}/open", new { });
        Assert.Equal(HttpStatusCode.BadGateway, offlineOpen.StatusCode);
        using (var doc = await ReadJson(offlineOpen))
        {
            Assert.Equal("Offline", doc.RootElement.GetProperty("outcome").GetString());
        }

        await offlineServer.WaitAsync(TimeSpan.FromSeconds(5));
        offline.Listener.Stop();
    }

    [Fact]
    public async Task 遠端開門成功寫入互鎖狀態與稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var listener = StartLoopback();
        var server = Task.Run(async () =>
        {
            using var tcp = await listener.Listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buffer = new byte[128];
            _ = await stream.ReadAsync(buffer);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("T\u000600\r\n"));
            await stream.FlushAsync();
        });
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("開門控制器", "127.0.0.1", listener.Port, timeoutMs: 1000);
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "成功門", openSeconds: 20);
        }

        var response = await client.PostAsJsonAsync($"/api/access/doors/{doorId}/open", new { reason = "測試開門" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (var doc = await ReadJson(response))
        {
            Assert.True(doc.RootElement.GetProperty("opened").GetBoolean());
            Assert.Equal("Opened", doc.RootElement.GetProperty("outcome").GetString());
            Assert.Equal(20, doc.RootElement.GetProperty("openSeconds").GetInt32());
        }

        await server.WaitAsync(TimeSpan.FromSeconds(5));
        listener.Listener.Stop();

        using (var status = await ReadJson(await client.GetAsync("/api/access/interlock-status")))
        {
            var openDoors = status.RootElement.GetProperty("openDoors");
            Assert.Contains(openDoors.EnumerateArray(), d => d.GetProperty("doorId").GetInt64() == doorId);
        }

        using var store2 = Store(factory);
        var audit = new AuditLogRepository(store2).List(new AuditLogQuery { Action = "access.door.open" });
        Assert.Contains(audit, a => a.TargetId == doorId && a.Detail!.Contains("原因：測試開門", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 電梯更新與快照回滾及差異的錯誤分支()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var created = await client.PostAsJsonAsync("/api/access/elevators", new { elevatorNo = "1", name = "客梯" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = await ReadId(created);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/api/access/elevators/{id}", new { name = "" })).StatusCode);
        var updated = await client.PatchAsJsonAsync($"/api/access/elevators/{id}", new { name = "貨梯" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/api/access/config-backup/rollback", new { name = "missing-snapshot" })).StatusCode);

        var snapshotDir = Path.Combine(
            Path.GetDirectoryName(factory.DbPath)!,
            Path.GetFileNameWithoutExtension(factory.DbPath) + "-snapshots");
        Directory.CreateDirectory(snapshotDir);
        const string badName = "access-config-snapshot-20260101-000000-000.json";
        await File.WriteAllTextAsync(Path.Combine(snapshotDir, badName), "{bad json");
        var diff = await client.GetAsync($"/api/access/config-backup/diff?from={badName}&to=current");
        Assert.Equal(HttpStatusCode.BadRequest, diff.StatusCode);

        using var store = Store(factory);
        var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.elevator.update" });
        Assert.Contains(audit, a => a.TargetId == id && a.Detail!.Contains("貨梯", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 訪客更新與預約取消刪除分支()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var now = DateTime.UtcNow;
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("控制器", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        var issue = await client.PostAsJsonAsync("/api/access/visitors", new
        {
            visitorName = "甲訪客",
            validFromUtc = now.AddMinutes(-1),
            validToUtc = now.AddHours(8),
            createCard = true,
        });
        Assert.Equal(HttpStatusCode.Created, issue.StatusCode);
        long visitorId;
        string cardNo;
        using (var doc = await ReadJson(issue))
        {
            visitorId = doc.RootElement.GetProperty("id").GetInt64();
            cardNo = doc.RootElement.GetProperty("cardNo").GetString()!;
        }

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/api/access/visitors/{visitorId}", new { visitorName = "缺日期" })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync($"/api/access/visitors/{visitorId}", new
            {
                visitorName = "壞門",
                cardNo,
                validFromUtc = now,
                validToUtc = now.AddHours(1),
                doorIds = new[] { 999999L },
            })).StatusCode);

        var updated = await client.PatchAsJsonAsync($"/api/access/visitors/{visitorId}", new
        {
            visitorName = "甲訪客二",
            cardNo,
            validFromUtc = now,
            validToUtc = now.AddHours(2),
            doorIds = new[] { doorId },
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PatchAsJsonAsync("/api/access/visitors/999999", new
            {
                visitorName = "不存在",
                validFromUtc = now,
                validToUtc = now.AddHours(1),
            })).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsync("/api/access/visitor-reservations/999999/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/access/visitor-reservations/999999")).StatusCode);

        var reservation = await client.PostAsJsonAsync("/api/access/visitor-reservations", new
        {
            visitorName = "預約客",
            scheduledFromUtc = now,
            scheduledToUtc = now.AddHours(2),
        });
        Assert.Equal(HttpStatusCode.Created, reservation.StatusCode);
        var reservationId = await ReadId(reservation);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/access/visitor-reservations/{reservationId}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/access/visitor-reservations/{reservationId}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/access/visitor-reservations/{reservationId}")).StatusCode);

        using var store2 = Store(factory);
        var audit = new AuditLogRepository(store2).List(new AuditLogQuery { Action = "access.visitor.update" });
        Assert.Contains(audit, a => a.TargetId == visitorId && a.Detail!.Contains("doors=1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 卡片CSV長度與批次動作及編輯分支()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/access/cards/import", new { csv = new string('x', AccessCardCsv.MaxChars + 1) })).StatusCode);

        foreach (var body in new object[]
                 {
                     new { action = "bogus", cardIds = new[] { 1L } },
                     new { action = "enable", cardIds = Array.Empty<long>() },
                     new { action = "enable", cardIds = Enumerable.Range(1, ApiEndpoints.AccessCardBatchRequest.MaxCards + 1).Select(i => (long)i).ToArray() },
                     new { action = "extend", cardIds = new[] { 1L }, days = 0 },
                 })
        {
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await client.PostAsJsonAsync("/api/access/cards/batch", body)).StatusCode);
        }

        long c1;
        long c2;
        long c3;
        long c4;
        long c5;
        using (var store = Store(factory))
        {
            var cards = new AccessCardRepository(store);
            c1 = cards.Add("BR-001", "一號");
            c2 = cards.Add("BR-002", "二號", validToUtc: DateTime.UtcNow.AddDays(10));
            c3 = cards.Add("BR-003", "三號", validFromUtc: DateTime.UtcNow, validToUtc: DateTime.UtcNow.AddDays(1));
            c4 = cards.Add("BR-004", "四號");
            c5 = cards.Add("BR-005", "五號");
            store.Execute($"UPDATE access_cards SET valid_from = '2030-01-01T00:00:00.000Z', valid_to = '2000-01-01T00:00:00.000Z' WHERE id = {c3};");
            store.Execute($"CREATE TRIGGER trg_block_card_update BEFORE UPDATE ON access_cards WHEN OLD.id = {c5} BEGIN SELECT RAISE(ABORT, '模擬重複卡號'); END;");
        }

        var enable = await client.PostAsJsonAsync(
            "/api/access/cards/batch",
            new { action = "enable", cardIds = new[] { 0L, 999999L, c1, c3, c5 } });
        Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
        using (var doc = await ReadJson(enable))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("succeeded").GetInt32());
            Assert.Equal(4, doc.RootElement.GetProperty("failed").GetInt32());
            var results = doc.RootElement.GetProperty("results").EnumerateArray().ToList();
            Assert.Contains(results, r => r.GetProperty("error").GetString() == "卡號 id 無效");
            Assert.Contains(results, r => r.GetProperty("error").GetString() == "找不到卡號");
            Assert.Contains(results, r => r.GetProperty("error").GetString() == "卡號已存在");
            Assert.Contains(results, r => r.GetProperty("cardId").GetInt64() == c3 && !r.GetProperty("ok").GetBoolean());
        }

        var extend = await client.PostAsJsonAsync(
            "/api/access/cards/batch",
            new { action = "extend", cardIds = new[] { c1, c2 }, days = 5 });
        Assert.Equal(HttpStatusCode.OK, extend.StatusCode);
        using (var doc = await ReadJson(extend))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("succeeded").GetInt32());
            Assert.Contains(
                doc.RootElement.GetProperty("results").EnumerateArray(),
                r => r.GetProperty("error").GetString() == "未設到期日，無法延長");
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync("/api/access/cards/999999", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/api/access/cards/{c1}", new { validFromUtc = "bad" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync($"/api/access/cards/{c1}", new { validToUtc = "bad" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync($"/api/access/cards/{c1}", new { validFromUtc = "", validToUtc = "" })).StatusCode);
        var edited = await client.PatchAsJsonAsync($"/api/access/cards/{c1}", new
        {
            cardNo = "BR-001",
            name = "一號改",
            validFromUtc = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            validToUtc = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            enabled = true,
        });
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        Assert.Equal(
            HttpStatusCode.Conflict,
            (await client.PatchAsJsonAsync($"/api/access/cards/{c2}", new { cardNo = "BR-001" })).StatusCode);

        using var store2 = Store(factory);
        var audit = new AuditLogRepository(store2).List(new AuditLogQuery { Action = "access.card.update" });
        Assert.Contains(audit, a => a.TargetId == c1 && a.Detail!.Contains("name=一號改", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 告警規則與分享及遮蔽與事件處置分支()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var created = await client.PostAsJsonAsync("/api/alert-rules", new
        {
            name = "夜間",
            eventType = "motion",
            channelId = 1,
            frameMinutes = 1,
            minEventsInWindow = 2,
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var ruleId = await ReadId(created);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/alert-rules/999999", new { name = "x", frameMinutes = 1, minEventsInWindow = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/alert-rules/{ruleId}", new { name = "", frameMinutes = 1, minEventsInWindow = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/alert-rules/999999/enabled", new { enabled = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/alert-rules/{ruleId}/enabled", new { enabled = false })).StatusCode);
        var updated = await client.PutAsJsonAsync($"/api/alert-rules/{ruleId}", new
        {
            name = "夜間改",
            eventType = "motion",
            channelId = 1,
            frameMinutes = 2,
            minEventsInWindow = 0,
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using (var list = await ReadJson(await client.GetAsync("/api/alert-rules")))
        {
            var row = list.RootElement.EnumerateArray().Single(e => e.GetProperty("id").GetInt64() == ruleId);
            Assert.Equal("夜間改", row.GetProperty("name").GetString());
            Assert.False(row.GetProperty("enabled").GetBoolean());
            Assert.Equal(1, row.GetProperty("minEventsInWindow").GetInt32());
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/shares/999999/revoke", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/shares/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/redactions?channelId=1")).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/redactions", new
            {
                sourceType = "clip",
                refId = 1L,
                channelId = 1,
                occurredAtUtc = "2026-01-01T00:00:00Z",
                x = 0,
                y = 0,
                width = 0,
                height = 5,
                filled = true,
            })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/alarm-board/1/disposition", new { status = "bogus" })).StatusCode);
    }

    [Fact]
    public async Task 嵌入搜尋與影音及裝置端點驗證分支()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/clip/index", new { sourceType = "", refId = 1L, vector = new[] { 1f, 0f } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/search/fuse", new { items = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/image-search", new { channelId = 0 })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/image-search", new
            {
                channelId = 1,
                fromUtc = "2026-01-02T00:00:00Z",
                toUtc = "2026-01-01T00:00:00Z",
                queryHashHex = "0123456789abcdef",
            })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/audio", new { eventId = 1L, channelId = 1, durationMs = 100, mime = "", bytes = (string?)null })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/devices", new { name = "", ip = "192.168.1.10", port = 80, enabled = true })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PutAsJsonAsync("/api/devices/999999", new { name = "", ip = "192.168.1.10", port = 80, enabled = true })).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync("/api/devices/999999", new { name = "裝置", ip = "192.168.1.10", port = 80, enabled = true })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/exports", new
            {
                channelId = 0,
                stream = "main",
                fromUtc = "2026-01-01T00:00:00Z",
                toUtc = "2026-01-01T01:00:00Z",
            })).StatusCode);

        var disk = await client.GetAsync("/api/system/disk-health");
        Assert.Equal(HttpStatusCode.OK, disk.StatusCode);
        using var doc = await ReadJson(disk);
        Assert.True(doc.RootElement.TryGetProperty("state", out _));
        Assert.True(doc.RootElement.TryGetProperty("drives", out _));
    }

    [Fact]
    public async Task 認證提供者與法律保留及證據備份錯誤分支()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/auth/providers", new { name = "ad", kind = "ldap", configJson = "", enabled = true })).StatusCode);
        var created = await client.PostAsJsonAsync(
            "/api/auth/providers",
            new { name = "corp-ad", kind = "ldap", configJson = "{\"host\":\"ldap.corp\"}", enabled = true });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(
                "/api/auth/providers",
                new { name = "corp-ad", kind = "ldap", configJson = "{\"host\":\"ldap2.corp\"}", enabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/auth/providers/999999", new { enabled = false })).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync("/api/legal-holds/999999/revoke", new { by = "x", reason = "y" })).StatusCode);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/evidence/package", new { bundleName = "b", files = Array.Empty<string>() })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/evidence/package", new { bundleName = "b", files = new[] { "" } })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/evidence/verify", new { bundlePath = Path.Combine(factory.RootDir, "missing.evp") })).StatusCode);

        var corrupt = Path.Combine(factory.RootDir, "corrupt.evp");
        await File.WriteAllTextAsync(corrupt, "not-a-valid-evidence-bundle");
        var corruptVerify = await client.PostAsJsonAsync("/api/evidence/verify", new { bundlePath = corrupt });
        Assert.Equal(HttpStatusCode.OK, corruptVerify.StatusCode);
        using (var doc = await ReadJson(corruptVerify))
        {
            Assert.False(doc.RootElement.GetProperty("valid").GetBoolean());
        }

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/backup/run", new { sourceRoot = "", targetRoot = "" })).StatusCode);
        var sameRoot = await client.PostAsJsonAsync(
            "/api/backup/run",
            new { sourceRoot = factory.RootDir, targetRoot = Path.Combine(factory.RootDir, ".") });
        Assert.True(
            sameRoot.StatusCode == HttpStatusCode.BadRequest,
            $"預期 400，實際 {(int)sameRoot.StatusCode}：{await sameRoot.Content.ReadAsStringAsync()}");
    }
}
