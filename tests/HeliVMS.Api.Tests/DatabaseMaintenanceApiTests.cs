using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 資料庫維護 API（§247）：<c>/api/maintenance/database/*</c>。
///
/// <para>
/// 全部是本機 DB 動作、不下發；守的是摘要、清除進出記錄／歷史（含 beforeUtc 驗證與 400）、
/// 壓縮（VACUUM）、匯出 CSV、匯入 CSV（乾跑不寫入、實際寫入、不合法回報）、
/// 匯入舊資料庫（路徑錯誤 400）與稽核 <c>maintenance.db.*</c>。
/// </para>
/// </summary>
public sealed class DatabaseMaintenanceApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public DatabaseMaintenanceApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 摘要與壓縮端點回傳數字()
    {
        using var client = Client();

        var summaryResp = await client.GetAsync("/api/maintenance/database");
        Assert.Equal(HttpStatusCode.OK, summaryResp.StatusCode);
        var summary = (await summaryResp.Content.ReadFromJsonAsync<Dictionary<string, long>>())!;
        Assert.True(summary["doorEvents"] >= 0);
        Assert.True(summary["auditEntries"] >= 0);
        Assert.True(summary["databaseBytes"] > 0);
        Assert.Equal(DatabaseMaintenanceRepository.MaxExportRows, summary["maxExportRows"]);
        Assert.Equal(DatabaseMaintenanceRepository.MaxImportRows, summary["maxImportRows"]);

        var vacuumResp = await client.PostAsync("/api/maintenance/database/vacuum", null);
        Assert.Equal(HttpStatusCode.OK, vacuumResp.StatusCode);
        var vacuum = (await vacuumResp.Content.ReadFromJsonAsync<Dictionary<string, long>>())!;
        Assert.True(vacuum["beforeBytes"] > 0);
        Assert.True(vacuum["afterBytes"] > 0);
    }

    [Fact]
    public async Task 清除端點驗證beforeUtc並寫稽核()
    {
        using var client = Client();

        var bad = await client.PostAsJsonAsync(
            "/api/maintenance/database/clear-door-events",
            new ApiEndpoints.MaintenanceClearRequest(BeforeUtc: "not-a-time"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var badHistory = await client.PostAsJsonAsync(
            "/api/maintenance/database/clear-history",
            new ApiEndpoints.MaintenanceClearRequest(BeforeUtc: "not-a-time"));
        Assert.Equal(HttpStatusCode.BadRequest, badHistory.StatusCode);

        // 保留自未來時間：不會刪到任何東西（目前資料都比未來早？用很久以前的時間更安全）。
        var clearEvents = await client.PostAsJsonAsync(
            "/api/maintenance/database/clear-door-events",
            new ApiEndpoints.MaintenanceClearRequest(BeforeUtc: "2000-01-01T00:00:00Z"));
        Assert.Equal(HttpStatusCode.OK, clearEvents.StatusCode);
        using var clearedDoc = System.Text.Json.JsonDocument.Parse(await clearEvents.Content.ReadAsStringAsync());
        Assert.True(clearedDoc.RootElement.GetProperty("deleted").GetInt64() >= 0);
        Assert.Equal("2000-01-01T00:00:00.000Z", clearedDoc.RootElement.GetProperty("beforeUtc").GetString());

        var clearHistory = await client.PostAsJsonAsync(
            "/api/maintenance/database/clear-history",
            new ApiEndpoints.MaintenanceClearRequest(BeforeUtc: "2000-01-01T00:00:00Z"));
        Assert.Equal(HttpStatusCode.OK, clearHistory.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=config&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "maintenance.db.clear_door_events");
        Assert.Contains(audit.Items, e => e.Action == "maintenance.db.clear_history");
        Assert.Contains(audit.Items, e => e.Action == "maintenance.db.vacuum");
    }

    [Fact]
    public async Task 匯出CSV與匯入CSV乾跑與實際寫入()
    {
        using var client = Client();

        var csvBody = "device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw\n" +
                      "901,902,API-C1,In,1,ok,2026-05-01T00:00:00.0000000Z,\n";

        // 乾跑：只預檢不寫入。
        var dry = await client.PostAsJsonAsync(
            "/api/maintenance/database/import/door-events",
            new ApiEndpoints.MaintenanceImportCsvRequest(csvBody, DryRun: true));
        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        var dryReport = (await dry.Content.ReadFromJsonAsync<ApiEndpoints.MaintenanceImportReportBody>())!;
        Assert.True(dryReport.DryRun);
        Assert.Equal(1, dryReport.Total);
        Assert.Equal(1, dryReport.Valid);
        Assert.Equal(0, dryReport.Imported);

        // 實際寫入。
        var real = await client.PostAsJsonAsync(
            "/api/maintenance/database/import/door-events",
            new ApiEndpoints.MaintenanceImportCsvRequest(csvBody, DryRun: false));
        var realReport = (await real.Content.ReadFromJsonAsync<ApiEndpoints.MaintenanceImportReportBody>())!;
        Assert.Equal(1, realReport.Imported);

        // 再匯一次同內容 → 重複。
        var again = await client.PostAsJsonAsync(
            "/api/maintenance/database/import/door-events",
            new ApiEndpoints.MaintenanceImportCsvRequest(csvBody, DryRun: false));
        var againReport = (await again.Content.ReadFromJsonAsync<ApiEndpoints.MaintenanceImportReportBody>())!;
        Assert.Equal(1, againReport.Duplicates);
        Assert.Equal(0, againReport.Imported);

        // 匯出：回應是 text/csv 且含剛寫入的卡號。
        var export = await client.GetAsync("/api/maintenance/database/export/door-events");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("text/csv", export.Content.Headers.ContentType?.MediaType);
        var text = await export.Content.ReadAsStringAsync();
        Assert.StartsWith("device_id,door_id,card_id,direction,granted,reason,occurred_at_utc,raw", text.TrimStart('\uFEFF'));
        Assert.Contains("API-C1", text);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=config&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "maintenance.db.import_door_events");
        Assert.Contains(audit.Items, e => e.Action == "maintenance.db.export_door_events");
    }

    [Fact]
    public async Task 匯入舊資料庫路徑錯誤回400()
    {
        using var client = Client();

        var missing = await client.PostAsJsonAsync(
            "/api/maintenance/database/import/legacy",
            new ApiEndpoints.MaintenanceImportLegacyRequest(Path.Combine(Path.GetTempPath(), $"no-such-{Guid.NewGuid():N}.db"), DryRun: true));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var empty = await client.PostAsJsonAsync(
            "/api/maintenance/database/import/legacy",
            new ApiEndpoints.MaintenanceImportLegacyRequest("   ", DryRun: true));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }
}
