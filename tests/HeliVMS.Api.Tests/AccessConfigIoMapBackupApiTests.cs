using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §458 API 端點層備份測試：<c>/api/access/config-backup</c> 匯出→匯入往返、快照回滾與
/// <c>/api/access/config-backup/diff</c> 差異報表都要涵蓋 §439 的
/// <c>access_door_io_links</c>／<c>access_io_triggers</c>／<c>map_links</c>／<c>map_zones</c>。
/// </summary>
public sealed class AccessConfigIoMapBackupApiTests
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

    private sealed record ImportBody(
        bool DryRun,
        int Version,
        int TotalRows,
        int ImportedRows,
        bool Ok,
        List<string> Errors,
        string Mode,
        int SkippedRows,
        string? Snapshot);

    private sealed record AutoRun(bool Ran, string? FileName, int SnapshotCount, string? LastRunUtc);

    private sealed record DiffRow(string Key, List<string> ChangedColumns);

    private sealed record DiffTable(string Table, List<string> Added, List<DiffRow> Modified, List<string> Removed);

    private sealed record DiffBody(
        string From,
        string To,
        int TotalAdded,
        int TotalModified,
        int TotalRemoved,
        bool HasChanges,
        List<DiffTable> Tables);

    private static (long DoorId, int MapId, int DoChannel) Seed(ApiFactory factory)
    {
        using var store = Store(factory);
        var deviceId = new AccessDeviceRepository(store).Add("控制器1", "192.168.1.60");
        var doorId = new AccessDoorRepository(store).Add(deviceId, 1, "大門");
        var io = new IoRepository(store);
        var ioDevice = io.AddDevice("IO模組", "127.0.0.1");
        var doChannel = io.AddChannel(ioDevice, "DO", 1, "DO 1");
        var mapId = new MapRepository(store).AddMap("一樓", "floor.png", 800, 600);
        new AccessDoorIoRepository(store).Set(
            doorId, "lock_relay", ioPortId: null, ioChannelId: doChannel, activeLow: true, pulseSeconds: 3, comment: "電鎖");
        new AccessIoTriggerRepository(store).Add(
            "放行觸發", doorId, "granted", "pulse", ioPortId: null, ioChannelId: doChannel,
            pulseSeconds: 2, delayMs: 100, cooldownSec: 5);
        new MapLinkRepository(store).Add(mapId, "door", doorId, "io_port", doChannel, "door_io", "電鎖線");
        new MapZoneRepository(store).Add(
            mapId, "機房", "[[0.1,0.1],[0.5,0.1],[0.5,0.5]]", kind: "restricted", doorIdsJson: $"[{doorId}]");
        return (doorId, mapId, doChannel);
    }

    private static void ClearNewTables(ApiFactory factory)
    {
        using var store = Store(factory);
        store.Execute("DELETE FROM access_door_io_links;");
        store.Execute("DELETE FROM access_io_triggers;");
        store.Execute("DELETE FROM map_links;");
        store.Execute("DELETE FROM map_zones;");
    }

    private static void AssertNewTablesRestored(ApiFactory factory, long doorId, int mapId, int doChannel)
    {
        using var store = Store(factory);
        var link = Assert.Single(new AccessDoorIoRepository(store).ListByDoor(doorId));
        Assert.Equal("lock_relay", link.Role);
        Assert.Equal(doChannel, link.IoChannelId);
        Assert.True(link.ActiveLow);
        Assert.Equal(3, link.PulseSeconds);
        Assert.Equal("電鎖", link.Comment);

        var trigger = Assert.Single(new AccessIoTriggerRepository(store).List());
        Assert.Equal("放行觸發", trigger.Name);
        Assert.Equal("granted", trigger.EventType);
        Assert.Equal("pulse", trigger.Action);
        Assert.Equal(doChannel, trigger.IoChannelId);
        Assert.Equal(100, trigger.DelayMs);
        Assert.Equal(5, trigger.CooldownSec);

        var mapLink = Assert.Single(new MapLinkRepository(store).List(mapId));
        Assert.Equal("door_io", mapLink.LinkType);
        Assert.Equal("電鎖線", mapLink.Label);

        var zone = Assert.Single(new MapZoneRepository(store).List(mapId));
        Assert.Equal("機房", zone.Name);
        Assert.Equal("restricted", zone.Kind);
        Assert.Equal($"[{doorId}]", zone.DoorIdsJson);
    }

    [Fact]
    public async Task 備份API匯出匯入可還原門禁IO與地圖新表()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var (doorId, mapId, doChannel) = Seed(factory);

        var json = await client.GetStringAsync("/api/access/config-backup");
        foreach (var table in new[] { "access_door_io_links", "access_io_triggers", "map_links", "map_zones" })
        {
            Assert.Contains($"\"{table}\"", json);
        }

        ClearNewTables(factory);
        using (var store = Store(factory))
        {
            Assert.Empty(new AccessDoorIoRepository(store).List());
            Assert.Empty(new AccessIoTriggerRepository(store).List());
            Assert.Empty(new MapLinkRepository(store).List(mapId));
            Assert.Empty(new MapZoneRepository(store).List(mapId));
        }

        var import = await client.PostAsJsonAsync(
            "/api/access/config-backup/import", new { json, dryRun = false, mode = "overwrite" });
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        var body = await import.Content.ReadFromJsonAsync<ImportBody>();
        Assert.True(body!.Ok);
        Assert.Equal(0, body.SkippedRows);
        Assert.Equal(body.TotalRows, body.ImportedRows);
        Assert.NotNull(body.Snapshot);
        AssertNewTablesRestored(factory, doorId, mapId, doChannel);
    }

    [Fact]
    public async Task 備份API快照回滾可還原門禁IO與地圖新表()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var (doorId, mapId, doChannel) = Seed(factory);

        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var snapshot = (await run.Content.ReadFromJsonAsync<AutoRun>())!.FileName!;

        ClearNewTables(factory);
        var rollback = await client.PostAsJsonAsync("/api/access/config-backup/rollback", new { name = snapshot });
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);
        var body = await rollback.Content.ReadFromJsonAsync<ImportBody>();
        Assert.True(body!.Ok);
        Assert.Equal(0, body.SkippedRows);
        AssertNewTablesRestored(factory, doorId, mapId, doChannel);
    }

    [Fact]
    public async Task 備份API差異報表顯示門禁IO與地圖新表變更()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var (doorId, _, doChannel) = Seed(factory);

        var run = await client.PostAsync("/api/access/config-backup/auto/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var snapshot = (await run.Content.ReadFromJsonAsync<AutoRun>())!.FileName!;

        using (var store = Store(factory))
        {
            store.Execute("UPDATE map_links SET label = '改過的線';");
            store.Execute("DELETE FROM map_zones;");
            new AccessIoTriggerRepository(store).Add(
                "第二觸發", doorId, "denied", "on", ioPortId: null, ioChannelId: doChannel, pulseSeconds: 1);
        }

        var report = await client.GetFromJsonAsync<DiffBody>(
            $"/api/access/config-backup/diff?from={snapshot}&to=current");

        Assert.NotNull(report);
        Assert.True(report!.HasChanges);
        Assert.Equal(1, report.TotalAdded);
        Assert.Equal(1, report.TotalModified);
        Assert.Equal(1, report.TotalRemoved);

        var mapLinks = Assert.Single(report.Tables, t => t.Table == "map_links");
        Assert.Contains("label", Assert.Single(mapLinks.Modified).ChangedColumns);
        var triggers = Assert.Single(report.Tables, t => t.Table == "access_io_triggers");
        Assert.Single(triggers.Added);
        var zones = Assert.Single(report.Tables, t => t.Table == "map_zones");
        Assert.Single(zones.Removed);
    }
}
