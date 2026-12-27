using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §267：門禁設定整組匯出／匯入（JSON 備份、乾跑、驗證）與自訂報表（CSV／每日日期檔）。
/// 每個測試用獨立 ApiFactory（獨立 DB）。
/// </summary>
public sealed class AccessBackupReportApiTests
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

    private sealed record ImportTableBody(string Table, int Rows);

    private sealed record ImportBody(
        bool DryRun,
        int Version,
        int TotalRows,
        int ImportedRows,
        bool Ok,
        List<ImportTableBody> Tables,
        List<string> Errors);

    private sealed record DailyFileBody(string Date, string FileName, string Content);

    private sealed record DailyBody(List<DailyFileBody> Files);

    [Fact]
    public async Task 備份匯出含版本與資料表且乾跑不寫入實際匯入整批取代()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("備份控制器", "192.168.1.50");
            new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        var export = await client.GetAsync("/api/access/config-backup");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("application/json", export.Content.Headers.ContentType!.MediaType);
        Assert.Contains("attachment", export.Content.Headers.ContentDisposition!.DispositionType);
        var json = await export.Content.ReadAsStringAsync();
        Assert.Contains("\"version\":1", json);
        Assert.Contains("備份控制器", json);

        // 匯出後多新增一台，乾跑不得動它，實際匯入則整批取代回備份內容。
        using (var store = Store(factory))
        {
            new AccessDeviceRepository(store).Add("多出來的控制器", "192.168.1.99");
        }

        var dry = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json, dryRun = true });
        var dryBody = await dry.Content.ReadFromJsonAsync<ImportBody>();
        Assert.True(dryBody!.Ok, string.Join(" | ", dryBody.Errors));
        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        Assert.True(dryBody.DryRun);
        Assert.Equal(0, dryBody.ImportedRows);
        Assert.True(dryBody.TotalRows > 0);
        using (var store = Store(factory))
        {
            Assert.Equal(2, new AccessDeviceRepository(store).List().Count);
        }

        var real = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json, dryRun = false });
        Assert.Equal(HttpStatusCode.OK, real.StatusCode);
        var realBody = await real.Content.ReadFromJsonAsync<ImportBody>();
        Assert.True(realBody!.Ok);
        Assert.False(realBody.DryRun);
        Assert.Equal(realBody.TotalRows, realBody.ImportedRows);
        using (var store = Store(factory))
        {
            var device = Assert.Single(new AccessDeviceRepository(store).List());
            Assert.Equal("備份控制器", device.Name);
            var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.config.import" });
            Assert.Equal(2, audit.Count);
            Assert.Contains(audit, a => a.Detail!.Contains("dryRun=True"));
            Assert.Contains(audit, a => a.Detail!.Contains("dryRun=False") && a.Detail.Contains("imported="));
        }
    }

    [Fact]
    public async Task 匯入無效JSON或版本錯誤回400並帶錯誤清單()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var badJson = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json = "{oops", dryRun = true });
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);
        var badBody = await badJson.Content.ReadFromJsonAsync<ImportBody>();
        Assert.False(badBody!.Ok);
        Assert.Contains("JSON 格式錯誤", badBody.Errors[0]);

        var badVersion = await client.PostAsJsonAsync("/api/access/config-backup/import", new { json = "{\"version\":9,\"tables\":{}}", dryRun = true });
        Assert.Equal(HttpStatusCode.BadRequest, badVersion.StatusCode);
        Assert.Contains("版本", (await badVersion.Content.ReadFromJsonAsync<ImportBody>())!.Errors[0]);
    }

    private static void SeedEvents(ApiFactory factory)
    {
        using var store = Store(factory);
        var deviceId = new AccessDeviceRepository(store).Add("報表控制器", "192.168.1.70");
        var doorId = new AccessDoorRepository(store).Add(deviceId, 2, "報表門");
        var dept = new AccessEmployeeRepository(store).AddDepartment("資訊部");
        new AccessEmployeeRepository(store).Add("1001", "王小明", empId: "E001", departmentId: dept);
        var events = new DoorEventRepository(store);
        var at = new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);
        events.Insert((int)deviceId, (int)doorId, "1001", "In", true, "ok", at);
        events.Insert((int)deviceId, (int)doorId, "1001", "Out", false, "expired", at.AddHours(1));
    }

    [Fact]
    public async Task 自訂報表CSV依勾選欄位輸出且不認識欄位回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        SeedEvents(factory);

        var response = await client.GetAsync("/api/access/report/csv?from=2026-12-28T00:00:00Z&to=2026-12-29T00:00:00Z&cols=cardNo,result,employee");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("卡號,結果,姓名", lines[0]);
        Assert.Contains(lines, l => l == "1001,拒絕,王小明");
        Assert.Contains(lines, l => l == "1001,放行,王小明");

        var bad = await client.GetAsync("/api/access/report/csv?cols=secret");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task 每日日期檔依本地偏移分檔且不合法偏移回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        SeedEvents(factory);

        var response = await client.GetAsync("/api/access/report/daily?from=2026-12-28T00:00:00Z&to=2026-12-29T00:00:00Z&cols=cardNo,result&utcOffsetMinutes=0");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<DailyBody>();
        var file = Assert.Single(body!.Files);
        Assert.Equal("2026-12-28", file.Date);
        Assert.Equal("access-20261228.txt", file.FileName);
        Assert.StartsWith("卡號,結果", file.Content);
        Assert.Contains("1001,放行", file.Content);
        Assert.Contains("1001,拒絕", file.Content);

        var badOffset = await client.GetAsync("/api/access/report/daily?utcOffsetMinutes=900");
        Assert.Equal(HttpStatusCode.BadRequest, badOffset.StatusCode);

        var badCols = await client.GetAsync("/api/access/report/daily?cols=secret");
        Assert.Equal(HttpStatusCode.BadRequest, badCols.StatusCode);
    }
}
