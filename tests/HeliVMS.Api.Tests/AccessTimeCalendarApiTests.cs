using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §332 門禁重設計 P3：時間區四類型、假日月曆與類型、控制器模式（進出／讀卡／密碼／樓層／比對）與待硬體上傳佔位。
/// </summary>
public sealed class AccessTimeCalendarApiTests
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

    private sealed record WindowBody(int DaysMask, int StartMinute, int EndMinute);

    private sealed record TimezoneBody(long Id, string Name, string ZoneType, List<WindowBody> Windows);

    private sealed record HolidayInfoBody(long Id, string Day, string Kind);

    private sealed record HolidayCalendarBody(int Year, int Month, int DaysInMonth, List<HolidayInfoBody> Holidays);

    private sealed record DeviceModesBody(
        long DeviceId,
        string DirectionMode,
        string CardMode,
        bool PasswordControl,
        bool FloorControl,
        string CompareMode,
        string? UpdatedAtUtc);

    private sealed record PendingHardwareBody(string Status, string Message, string Target);

    [Fact]
    public async Task 時間區端點回傳類型與時段並可切換類型與拒絕無效值()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long id;
        using (var store = Store(factory))
        {
            var time = new AccessTimeRepository(store);
            id = time.AddTimezone("早班");
            time.SetSegments(id, [new AccessTimeWindow(0b0011111, 480, 1020)]);
        }

        var zones = await client.GetFromJsonAsync<List<TimezoneBody>>("/api/access/time-zones");
        Assert.NotNull(zones);
        var zone = zones!.Single(z => z.Id == id);
        Assert.Equal("早班", zone.Name);
        Assert.Equal(AccessTimeZoneTypes.Access, zone.ZoneType);
        Assert.Single(zone.Windows);
        Assert.Equal(480, zone.Windows[0].StartMinute);
        Assert.Equal(1020, zone.Windows[0].EndMinute);

        var put = await client.PutAsJsonAsync($"/api/access/time-zones/{id}/type", new { zoneType = "auto_switch" });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var updated = await put.Content.ReadFromJsonAsync<TimezoneBody>();
        Assert.Equal("auto_switch", updated!.ZoneType);

        var bad = await client.PutAsJsonAsync($"/api/access/time-zones/{id}/type", new { zoneType = "bogus" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var missing = await client.PutAsJsonAsync("/api/access/time-zones/999999/type", new { zoneType = "chime" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 時間區上傳端點回傳待硬體並留下稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long id;
        using (var store = Store(factory))
        {
            id = new AccessTimeRepository(store).AddTimezone("夜班");
        }

        var upload = await client.PostAsync($"/api/access/time-zones/{id}/upload", null);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var body = await upload.Content.ReadFromJsonAsync<PendingHardwareBody>();
        Assert.Equal("pending-hardware", body!.Status);
        Assert.Equal("夜班", body.Target);

        var missing = await client.PostAsync("/api/access/time-zones/999999/upload", null);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.timezone.upload");
    }

    [Fact]
    public async Task 假日月曆端點回傳該月天數與假日並拒絕無效年月()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        using (var store = Store(factory))
        {
            var time = new AccessTimeRepository(store);
            time.AddHoliday(new DateOnly(2026, 12, 25), AccessHolidayKinds.Holiday);
            time.AddHoliday(new DateOnly(2026, 12, 31), AccessHolidayKinds.Flexible);
            time.AddHoliday(new DateOnly(2027, 1, 1), AccessHolidayKinds.Holiday);
        }

        var cal = await client.GetFromJsonAsync<HolidayCalendarBody>("/api/access/holidays/calendar?year=2026&month=12");
        Assert.NotNull(cal);
        Assert.Equal(2026, cal!.Year);
        Assert.Equal(12, cal.Month);
        Assert.Equal(31, cal.DaysInMonth);
        Assert.Equal(2, cal.Holidays.Count);
        Assert.Contains(cal.Holidays, h => h.Day == "2026-12-25" && h.Kind == "holiday");
        Assert.Contains(cal.Holidays, h => h.Day == "2026-12-31" && h.Kind == "flexible");

        var badYear = await client.GetAsync("/api/access/holidays/calendar?year=1999&month=12");
        Assert.Equal(HttpStatusCode.BadRequest, badYear.StatusCode);
        var badMonth = await client.GetAsync("/api/access/holidays/calendar?year=2026&month=13");
        Assert.Equal(HttpStatusCode.BadRequest, badMonth.StatusCode);
    }

    [Fact]
    public async Task 新增假日可指定彈性類型並可改類型與拒絕無效類型()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var created = await client.PostAsJsonAsync("/api/access/holidays", new { day = "2026-10-10", kind = "flexible" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var doc = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = doc.RootElement.GetProperty("id").GetInt64();

        var list = await client.GetFromJsonAsync<List<HolidayInfoBody>>("/api/access/holidays");
        Assert.Contains(list!, h => h.Id == id && h.Kind == "flexible");

        var badKind = await client.PostAsJsonAsync("/api/access/holidays", new { day = "2026-10-11", kind = "nope" });
        Assert.Equal(HttpStatusCode.BadRequest, badKind.StatusCode);

        var dup = await client.PostAsJsonAsync("/api/access/holidays", new { day = "2026-10-10", kind = "holiday" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        var put = await client.PutAsJsonAsync($"/api/access/holidays/{id}/kind", new { kind = "holiday" });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var updated = await put.Content.ReadFromJsonAsync<HolidayInfoBody>();
        Assert.Equal("holiday", updated!.Kind);

        var putBad = await client.PutAsJsonAsync($"/api/access/holidays/{id}/kind", new { kind = "bogus" });
        Assert.Equal(HttpStatusCode.BadRequest, putBad.StatusCode);
        var putMissing = await client.PutAsJsonAsync("/api/access/holidays/999999/kind", new { kind = "holiday" });
        Assert.Equal(HttpStatusCode.NotFound, putMissing.StatusCode);
    }

    [Fact]
    public async Task 假日上傳端點回傳待硬體並留下稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var upload = await client.PostAsync("/api/access/holidays/upload", null);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var body = await upload.Content.ReadFromJsonAsync<PendingHardwareBody>();
        Assert.Equal("pending-hardware", body!.Status);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.holiday.upload");
    }

    [Fact]
    public async Task 控制器模式端點可讀取預設並儲存設定()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("模式控制器", "192.168.1.80");
        }

        var defaults = await client.GetFromJsonAsync<DeviceModesBody>($"/api/access/devices/{deviceId}/modes");
        Assert.NotNull(defaults);
        Assert.Equal(AccessDeviceModesRules.DirectionCardInReaderExit, defaults!.DirectionMode);
        Assert.Equal(AccessDeviceModesRules.CardOnly, defaults.CardMode);
        Assert.Equal(AccessDeviceModesRules.CompareDevice, defaults.CompareMode);
        Assert.False(defaults.PasswordControl);
        Assert.False(defaults.FloorControl);
        Assert.Null(defaults.UpdatedAtUtc);

        var put = await client.PutAsJsonAsync($"/api/access/devices/{deviceId}/modes", new
        {
            directionMode = "reader_in_card_exit",
            cardMode = "card_and_password",
            compareMode = "computer",
            passwordControl = true,
            floorControl = true,
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<DeviceModesBody>();
        Assert.Equal("reader_in_card_exit", saved!.DirectionMode);
        Assert.Equal("card_and_password", saved.CardMode);
        Assert.Equal("computer", saved.CompareMode);
        Assert.True(saved.PasswordControl);
        Assert.True(saved.FloorControl);
        Assert.NotNull(saved.UpdatedAtUtc);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.device.modes");
    }

    [Fact]
    public async Task 控制器模式端點拒絕無效值與不存在控制器並可上傳待硬體()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("模式控制器二", "192.168.1.81");
        }

        var bad = await client.PutAsJsonAsync($"/api/access/devices/{deviceId}/modes", new
        {
            directionMode = "sideways",
            cardMode = "card_only",
            compareMode = "device",
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var missingGet = await client.GetAsync("/api/access/devices/999999/modes");
        Assert.Equal(HttpStatusCode.NotFound, missingGet.StatusCode);

        var missingPut = await client.PutAsJsonAsync("/api/access/devices/999999/modes", new
        {
            directionMode = "both_in",
            cardMode = "card_only",
            compareMode = "device",
        });
        Assert.Equal(HttpStatusCode.NotFound, missingPut.StatusCode);

        var upload = await client.PostAsync($"/api/access/devices/{deviceId}/modes/upload", null);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var body = await upload.Content.ReadFromJsonAsync<PendingHardwareBody>();
        Assert.Equal("pending-hardware", body!.Status);
        Assert.Equal("模式控制器二", body.Target);

        var uploadMissing = await client.PostAsync("/api/access/devices/999999/modes/upload", null);
        Assert.Equal(HttpStatusCode.NotFound, uploadMissing.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.device.modes.upload");
    }
}
