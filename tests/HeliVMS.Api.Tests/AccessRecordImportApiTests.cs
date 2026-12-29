using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §335 門禁重設計 P6：自訂文字檔格式、自動接續接收排程、文字匯入／匯出與出勤彙總端點。
/// </summary>
public sealed class AccessRecordImportApiTests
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

    private sealed record FormatBody(
        long Id,
        string Name,
        string Delimiter,
        string FieldOrder,
        string DateFormat,
        bool IsDefault,
        string UpdatedAtUtc);

    private sealed record ScheduleBody(
        long Id,
        long? DeviceId,
        long? FormatId,
        int IntervalMinutes,
        bool Enabled,
        string? LastRunUtc,
        string LastStatus,
        string? NextRunUtc,
        string UpdatedAtUtc);

    private sealed record RunResultBody(string Status, int Imported, string Message, ScheduleBody? Schedule);

    private sealed record LoginRecordBody(
        long Id,
        long DeviceId,
        long? JobId,
        string CardNo,
        string OccurredAtUtc,
        string Direction,
        int? DoorNo,
        string RawHex,
        string ImportedAtUtc);

    private sealed record AttendanceBody(string CardNo, string Date, int InCount, int OutCount, string? FirstInUtc, string? LastOutUtc);

    [Fact]
    public async Task 記錄格式端點可新增查詢刪除並拒絕無效值()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var empty = await client.GetFromJsonAsync<List<FormatBody>>("/api/access/record-formats");
        Assert.Empty(empty!);

        var create = await client.PostAsJsonAsync("/api/access/record-formats", new
        {
            name = "管線格式",
            delimiter = "|",
            fieldOrder = "occurred,card,direction,door,raw",
            dateFormat = "yyyy/MM/dd HH:mm",
            isDefault = true,
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<FormatBody>();
        Assert.Equal("occurred,card,direction,door,raw", created!.FieldOrder);
        Assert.True(created.IsDefault);

        var list = await client.GetFromJsonAsync<List<FormatBody>>("/api/access/record-formats");
        Assert.Single(list!);

        var badField = await client.PostAsJsonAsync("/api/access/record-formats", new
        {
            name = "壞格式",
            delimiter = ",",
            fieldOrder = "card,bogus",
            dateFormat = "yyyy",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badField.StatusCode);

        var badName = await client.PostAsJsonAsync("/api/access/record-formats", new
        {
            name = "",
            delimiter = ",",
            fieldOrder = "card",
            dateFormat = "yyyy",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/record-formats/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var missingDelete = await client.DeleteAsync($"/api/access/record-formats/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missingDelete.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.record_format.save");
        Assert.Contains(audit, a => a.Action == "access.record_format.delete");
    }

    [Fact]
    public async Task 記錄排程端點可新增查詢刪除並拒絕無效間隔()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("排程控制器", "192.168.4.10");
        }

        var create = await client.PostAsJsonAsync("/api/access/record-schedules", new
        {
            deviceId,
            intervalMinutes = 30,
            enabled = true,
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<ScheduleBody>();
        Assert.Equal(deviceId, created!.DeviceId);
        Assert.Equal(30, created.IntervalMinutes);
        Assert.True(created.Enabled);
        Assert.Null(created.NextRunUtc);

        var list = await client.GetFromJsonAsync<List<ScheduleBody>>("/api/access/record-schedules");
        Assert.Single(list!);

        var badInterval = await client.PostAsJsonAsync("/api/access/record-schedules", new
        {
            deviceId,
            intervalMinutes = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badInterval.StatusCode);

        var badDevice = await client.PostAsJsonAsync("/api/access/record-schedules", new
        {
            deviceId = 999999,
            intervalMinutes = 30,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badDevice.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/record-schedules/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var missingDelete = await client.DeleteAsync($"/api/access/record-schedules/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, missingDelete.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.record_schedule.save");
        Assert.Contains(audit, a => a.Action == "access.record_schedule.delete");
    }

    [Fact]
    public async Task 排程執行端點回待硬體佔位或匯入文字並留下稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        long scheduleId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("排程控制器二", "192.168.4.11");
            var format = new AccessRecordFormatsRepository(store).Save(null, "排程格式", ",", "card,occurred,direction,door,raw", "yyyy-MM-dd HH:mm:ss", true);
            scheduleId = new AccessRecordSchedulesRepository(store).Save(null, deviceId, format.Id, 15, true).Id;
        }

        var pending = await client.PostAsJsonAsync($"/api/access/record-schedules/{scheduleId}/run", new { });
        Assert.Equal(HttpStatusCode.OK, pending.StatusCode);
        var pendingBody = await pending.Content.ReadFromJsonAsync<RunResultBody>();
        Assert.Equal("pending-hardware", pendingBody!.Status);
        Assert.Equal(0, pendingBody.Imported);
        Assert.Equal("pending-hardware", pendingBody.Schedule!.LastStatus);
        Assert.NotNull(pendingBody.Schedule.NextRunUtc);

        var text = "0001,2026-12-30 02:00:00,In,1,AA01\n0002,2026-12-30 02:01:00,Out,2,\n";
        var imported = await client.PostAsJsonAsync($"/api/access/record-schedules/{scheduleId}/run", new { text });
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var importedBody = await imported.Content.ReadFromJsonAsync<RunResultBody>();
        Assert.Equal("imported", importedBody!.Status);
        Assert.Equal(2, importedBody.Imported);
        Assert.Equal("imported:2", importedBody.Schedule!.LastStatus);

        var badText = await client.PostAsJsonAsync($"/api/access/record-schedules/{scheduleId}/run", new { text = "bad" });
        Assert.Equal(HttpStatusCode.BadRequest, badText.StatusCode);

        var missing = await client.PostAsJsonAsync("/api/access/record-schedules/999999/run", new { });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var verify = Store(factory);
        Assert.Equal(2, new AccessDownloadJobRepository(verify).ListLoginRecords(deviceId).Count);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.record_schedule.run");
    }

    [Fact]
    public async Task 進出記錄匯入端點解析文字並可查詢()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("匯入控制器", "192.168.4.12");
            new AccessRecordFormatsRepository(store).Save(null, "預設", ",", "card,occurred,direction,door,raw", "yyyy-MM-dd HH:mm:ss", true);
        }

        var text = "# 註解\n0001,2026-12-30 08:00:00,In,1,AA01\n0002,2026-12-30 08:05:00,Out,2,\n";
        var import = await client.PostAsJsonAsync("/api/access/login-records/import", new { deviceId, text });
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);
        using var doc = System.Text.Json.JsonDocument.Parse(await import.Content.ReadAsStringAsync());
        Assert.Equal(2, doc.RootElement.GetProperty("imported").GetInt32());

        var rows = await client.GetFromJsonAsync<List<LoginRecordBody>>($"/api/access/login-records?deviceId={deviceId}");
        Assert.Equal(2, rows!.Count);
        Assert.Contains(rows, r => r.CardNo == "0001" && r.RawHex == "AA01");

        var badText = await client.PostAsJsonAsync("/api/access/login-records/import", new { deviceId, text = "bad" });
        Assert.Equal(HttpStatusCode.BadRequest, badText.StatusCode);
        var badDevice = await client.PostAsJsonAsync("/api/access/login-records/import", new { deviceId = 999999, text });
        Assert.Equal(HttpStatusCode.BadRequest, badDevice.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.login_record.import");
    }

    [Fact]
    public async Task 進出記錄匯出與出勤彙總端點回文字與統計()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        long formatId;
        var t0 = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("匯出控制器", "192.168.4.13");
            formatId = new AccessRecordFormatsRepository(store).Save(null, "管線", "|", "card,occurred,direction,door,raw", "yyyy/MM/dd HH:mm", true).Id;
            new AccessDownloadJobRepository(store).ImportLoginRecords(
                deviceId,
                null,
                [
                    new AccessLoginRecordInput("0001", t0, "In", 1, "aa01"),
                    new AccessLoginRecordInput("0001", t0.AddHours(9), "Out", 1, ""),
                ]);
        }

        var export = await client.GetAsync($"/api/access/login-records/export?deviceId={deviceId}&formatId={formatId}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var text = await export.Content.ReadAsStringAsync();
        Assert.Contains("0001|2026/12/30 08:00|In|1|AA01", text);
        Assert.Contains("0001|2026/12/30 17:00|Out|1|", text);

        var badFormat = await client.GetAsync($"/api/access/login-records/export?deviceId={deviceId}&formatId=999999");
        Assert.Equal(HttpStatusCode.BadRequest, badFormat.StatusCode);

        var attendance = await client.GetFromJsonAsync<List<AttendanceBody>>($"/api/access/login-records/attendance?deviceId={deviceId}");
        var row = Assert.Single(attendance!);
        Assert.Equal("0001", row.CardNo);
        Assert.Equal("2026-12-30", row.Date);
        Assert.Equal(1, row.InCount);
        Assert.Equal(1, row.OutCount);
        Assert.Equal(t0, DateTime.Parse(row.FirstInUtc!, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal));
        Assert.NotNull(row.LastOutUtc);
    }
}
