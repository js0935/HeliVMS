using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §333 門禁重設計 P4：參數草稿、命令下發工作（逐筆結果）、參數查詢與進出記錄查詢端點。
/// </summary>
public sealed class AccessCommandJobsApiTests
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

    private sealed record DraftBody(
        long Id,
        long DeviceId,
        string Category,
        string Payload,
        int Version,
        string Status,
        string UpdatedBy,
        string UpdatedAtUtc);

    private sealed record JobBody(
        long Id,
        long DeviceId,
        string Command,
        string Status,
        int Total,
        int Succeeded,
        int Failed,
        int Pending,
        string CreatedBy,
        string CreatedAtUtc,
        string? FinishedAtUtc,
        string Note);

    private sealed record JobItemBody(
        long Id,
        long JobId,
        int Seq,
        string Command,
        string Target,
        string PayloadHex,
        string Status,
        string? FailureReason,
        string CreatedAtUtc,
        string? FinishedAtUtc);

    private sealed record JobDetailBody(JobBody Job, List<JobItemBody> Items);

    private sealed record ParameterQueryBody(string Status, string Message, string Command, List<DraftBody> Drafts);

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

    [Fact]
    public async Task 參數草稿端點可儲存查詢並拒絕無效類別與不存在控制器()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("草稿控制器", "192.168.2.10");
        }

        var empty = await client.GetFromJsonAsync<List<DraftBody>>($"/api/access/devices/{deviceId}/parameter-draft");
        Assert.Empty(empty!);

        var put1 = await client.PutAsJsonAsync($"/api/access/devices/{deviceId}/parameter-draft", new
        {
            category = "floors",
            payload = "{\"floor\":1}",
        });
        Assert.Equal(HttpStatusCode.OK, put1.StatusCode);
        var d1 = await put1.Content.ReadFromJsonAsync<DraftBody>();
        Assert.Equal(1, d1!.Version);
        Assert.Equal("draft", d1.Status);
        Assert.Equal("{\"floor\":1}", d1.Payload);

        var put2 = await client.PutAsJsonAsync($"/api/access/devices/{deviceId}/parameter-draft", new
        {
            category = "floors",
            payload = "{\"floor\":2}",
        });
        var d2 = await put2.Content.ReadFromJsonAsync<DraftBody>();
        Assert.Equal(2, d2!.Version);

        var filtered = await client.GetFromJsonAsync<List<DraftBody>>($"/api/access/devices/{deviceId}/parameter-draft?category=floors");
        Assert.Single(filtered!);

        var none = await client.GetFromJsonAsync<List<DraftBody>>($"/api/access/devices/{deviceId}/parameter-draft?category=holidays");
        Assert.Empty(none!);

        var badCategory = await client.PutAsJsonAsync($"/api/access/devices/{deviceId}/parameter-draft", new
        {
            category = "bogus",
            payload = "{}",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badCategory.StatusCode);

        var badJson = await client.PutAsJsonAsync($"/api/access/devices/{deviceId}/parameter-draft", new
        {
            category = "floors",
            payload = "{oops",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);

        var badQuery = await client.GetAsync($"/api/access/devices/{deviceId}/parameter-draft?category=bogus");
        Assert.Equal(HttpStatusCode.BadRequest, badQuery.StatusCode);

        var missingGet = await client.GetAsync("/api/access/devices/999999/parameter-draft");
        Assert.Equal(HttpStatusCode.NotFound, missingGet.StatusCode);
        var missingPut = await client.PutAsJsonAsync("/api/access/devices/999999/parameter-draft", new
        {
            category = "floors",
            payload = "{}",
        });
        Assert.Equal(HttpStatusCode.NotFound, missingPut.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.parameter.draft");
    }

    [Fact]
    public async Task 參數套用端點建立待硬體工作並可查詢清單與明細()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("下發控制器", "192.168.2.11");
        }

        var apply = await client.PostAsJsonAsync($"/api/access/devices/{deviceId}/parameter-apply", new
        {
            command = "sync_time",
            note = "批次",
            items = new object[]
            {
                new { target = "01", payloadHex = "0a0b" },
                new { target = "02" },
            },
        });
        Assert.Equal(HttpStatusCode.Created, apply.StatusCode);
        var detail = await apply.Content.ReadFromJsonAsync<JobDetailBody>();
        Assert.NotNull(detail);
        Assert.Equal("pending-hardware", detail!.Job.Status);
        Assert.Equal(2, detail.Job.Total);
        Assert.Equal(2, detail.Job.Pending);
        Assert.Equal("批次", detail.Job.Note);
        Assert.Equal(2, detail.Items.Count);
        Assert.Equal("sync_time", detail.Items[0].Command);
        Assert.Equal("0A0B", detail.Items[0].PayloadHex);
        Assert.Equal("sync_time", detail.Items[1].Command);
        Assert.Equal("pending-hardware", detail.Items[1].Status);

        var jobId = detail.Job.Id;
        var fetched = await client.GetFromJsonAsync<JobDetailBody>($"/api/access/download-jobs/{jobId}");
        Assert.Equal(jobId, fetched!.Job.Id);
        Assert.Equal(2, fetched.Items.Count);

        var listed = await client.GetFromJsonAsync<List<JobBody>>($"/api/access/download-jobs?deviceId={deviceId}");
        Assert.Contains(listed!, j => j.Id == jobId);

        var missingJob = await client.GetAsync("/api/access/download-jobs/999999");
        Assert.Equal(HttpStatusCode.NotFound, missingJob.StatusCode);

        var badCommand = await client.PostAsJsonAsync($"/api/access/devices/{deviceId}/parameter-apply", new { command = "bogus" });
        Assert.Equal(HttpStatusCode.BadRequest, badCommand.StatusCode);

        var badHex = await client.PostAsJsonAsync($"/api/access/devices/{deviceId}/parameter-apply", new
        {
            command = "sync_time",
            items = new object[] { new { target = "01", payloadHex = "0A0" } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, badHex.StatusCode);

        var missingDevice = await client.PostAsJsonAsync("/api/access/devices/999999/parameter-apply", new { command = "sync_time" });
        Assert.Equal(HttpStatusCode.NotFound, missingDevice.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.parameter.apply");
    }

    [Fact]
    public async Task 下發工作端點可逐筆回報結果並拒絕無效狀態與不存在項目()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("結果控制器", "192.168.2.12");
        }

        var apply = await client.PostAsJsonAsync($"/api/access/devices/{deviceId}/parameter-apply", new
        {
            command = "upload_timezones",
            items = new object[]
            {
                new { target = "01" },
                new { target = "02" },
            },
        });
        var detail = await apply.Content.ReadFromJsonAsync<JobDetailBody>();
        var jobId = detail!.Job.Id;
        var item1 = detail.Items[0].Id;
        var item2 = detail.Items[1].Id;

        var ok = await client.PostAsJsonAsync($"/api/access/download-jobs/{jobId}/items/{item1}/result", new { status = "succeeded" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var afterOk = await ok.Content.ReadFromJsonAsync<JobDetailBody>();
        Assert.Equal(1, afterOk!.Job.Succeeded);
        Assert.Equal(1, afterOk.Job.Pending);
        Assert.Equal("pending-hardware", afterOk.Job.Status);

        var fail = await client.PostAsJsonAsync($"/api/access/download-jobs/{jobId}/items/{item2}/result", new
        {
            status = "failed",
            failureReason = "逾時",
        });
        Assert.Equal(HttpStatusCode.OK, fail.StatusCode);
        var afterFail = await fail.Content.ReadFromJsonAsync<JobDetailBody>();
        Assert.Equal(1, afterFail!.Job.Failed);
        Assert.Equal(0, afterFail.Job.Pending);
        Assert.Equal("failed", afterFail.Job.Status);
        Assert.NotNull(afterFail.Job.FinishedAtUtc);
        Assert.Equal("逾時", afterFail.Items[1].FailureReason);

        var badStatus = await client.PostAsJsonAsync($"/api/access/download-jobs/{jobId}/items/{item1}/result", new { status = "bogus" });
        Assert.Equal(HttpStatusCode.BadRequest, badStatus.StatusCode);

        var noReason = await client.PostAsJsonAsync($"/api/access/download-jobs/{jobId}/items/{item1}/result", new { status = "failed" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var missingItem = await client.PostAsJsonAsync($"/api/access/download-jobs/{jobId}/items/999999/result", new { status = "succeeded" });
        Assert.Equal(HttpStatusCode.NotFound, missingItem.StatusCode);

        var missingJob = await client.PostAsJsonAsync($"/api/access/download-jobs/999999/items/{item1}/result", new { status = "succeeded" });
        Assert.Equal(HttpStatusCode.NotFound, missingJob.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.download_job.result");
    }

    [Fact]
    public async Task 參數查詢端點回傳待硬體與草稿摘要()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("查詢控制器", "192.168.2.13");
            new AccessParameterDraftRepository(store).Save(deviceId, "floors", "{\"floor\":3}");
        }

        var query = await client.GetFromJsonAsync<ParameterQueryBody>($"/api/access/devices/{deviceId}/parameter-query");
        Assert.NotNull(query);
        Assert.Equal("pending-hardware", query!.Status);
        Assert.Equal("query_time", query.Command);
        var draft = Assert.Single(query.Drafts);
        Assert.Equal("floors", draft.Category);

        var missing = await client.GetAsync("/api/access/devices/999999/parameter-query");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 進出記錄端點回傳已匯入列與限制筆數()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        var t0 = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("記錄控制器", "192.168.2.14");
            var jobs = new AccessDownloadJobRepository(store);
            jobs.ImportLoginRecords(
                deviceId,
                null,
                [
                    new AccessLoginRecordInput("0001", t0, "In", 1, "aa01"),
                    new AccessLoginRecordInput("0002", t0.AddMinutes(1), "Out", 2, ""),
                ]);
        }

        var all = await client.GetFromJsonAsync<List<LoginRecordBody>>($"/api/access/login-records?deviceId={deviceId}");
        Assert.Equal(2, all!.Count);
        Assert.Equal("0002", all[0].CardNo);
        Assert.Equal("Out", all[0].Direction);
        Assert.Equal(2, all[0].DoorNo);

        var limited = await client.GetFromJsonAsync<List<LoginRecordBody>>($"/api/access/login-records?deviceId={deviceId}&limit=1");
        Assert.Single(limited!);

        var none = await client.GetFromJsonAsync<List<LoginRecordBody>>("/api/access/login-records?deviceId=999999");
        Assert.Empty(none!);
    }
}
