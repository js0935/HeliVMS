using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §333 門禁重設計 P4：控制器參數草稿、命令下發工作（逐筆結果與失敗原因）、進出記錄匯入與備份表清單。
/// </summary>
public sealed class AccessCommandJobsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessParameterDraftRepository _drafts;
    private readonly AccessDownloadJobRepository _jobs;

    public AccessCommandJobsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-jobs-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _drafts = new AccessParameterDraftRepository(_store);
        _jobs = new AccessDownloadJobRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public void 參數草稿可依類別儲存版本遞增並拒絕無效類別與內容()
    {
        var deviceId = _devices.Add("草稿控制器", "192.168.1.90");

        var first = _drafts.Save(deviceId, "floors", "{\"floor\":1}", "op");
        Assert.Equal(1, first.Version);
        Assert.Equal(AccessParameterDraftStatuses.Draft, first.Status);
        Assert.Equal("{\"floor\":1}", first.Payload);
        Assert.Equal("op", first.UpdatedBy);
        Assert.Equal("floors", first.Category);

        var second = _drafts.Save(deviceId, "floors", "{\"floor\":2}");
        Assert.Equal(2, second.Version);
        Assert.Equal("", second.UpdatedBy);

        var empty = _drafts.Save(deviceId, "floors", null);
        Assert.Equal(3, empty.Version);
        Assert.Equal("{}", empty.Payload);

        Assert.NotNull(_drafts.Get(deviceId, "floors"));
        Assert.Null(_drafts.Get(deviceId, "holidays"));
        Assert.Single(_drafts.List(deviceId));

        Assert.True(_drafts.SetStatus(deviceId, "floors", AccessParameterDraftStatuses.Applied));
        Assert.Equal(AccessParameterDraftStatuses.Applied, _drafts.Get(deviceId, "floors")!.Status);
        Assert.False(_drafts.SetStatus(deviceId, "holidays", AccessParameterDraftStatuses.Applied));

        Assert.Throws<ArgumentException>(() => _drafts.Save(deviceId, "bogus", "{}"));
        Assert.Throws<ArgumentException>(() => _drafts.Save(deviceId, "floors", "{not json"));
        Assert.Throws<ArgumentException>(() => _drafts.Save(999999, "floors", "{}"));
        Assert.Throws<ArgumentException>(() => _drafts.Get(deviceId, "bogus"));
        Assert.Throws<ArgumentException>(() => _drafts.SetStatus(deviceId, "floors", "bogus"));
        Assert.Equal(7, AccessParameterCategories.All.Count);
    }

    [Fact]
    public void 命令下發工作建立待硬體項目並可逐筆回報結果()
    {
        var deviceId = _devices.Add("控制器A", "192.168.1.91");
        Assert.Equal(20, AccessCommandTypes.All.Count);
        Assert.Contains(AccessCommandTypes.SyncTime, AccessCommandTypes.All);
        Assert.Contains(AccessCommandTypes.FetchRecords, AccessCommandTypes.All);
        Assert.Contains(AccessCommandTypes.ResetOffline, AccessCommandTypes.All);
        Assert.Contains(AccessCommandTypes.SetParameters, AccessCommandTypes.All);
        Assert.Contains(AccessCommandTypes.QueryParameters, AccessCommandTypes.All);

        var single = _jobs.CreateJob(deviceId, "remote_open", null, "op", "備註");
        Assert.Equal("pending-hardware", single.Job.Status);
        Assert.Equal(1, single.Job.Total);
        Assert.Equal(1, single.Job.Pending);
        Assert.Equal(0, single.Job.Succeeded);
        Assert.Equal(0, single.Job.Failed);
        Assert.Equal("op", single.Job.CreatedBy);
        Assert.Equal("備註", single.Job.Note);
        Assert.Null(single.Job.FinishedAtUtc);
        var one = Assert.Single(single.Items);
        Assert.Equal("控制器A", one.Target);
        Assert.Equal("remote_open", one.Command);
        Assert.Equal("pending-hardware", one.Status);
        Assert.Equal("", one.PayloadHex);
        Assert.Null(one.FailureReason);

        var multi = _jobs.CreateJob(
            deviceId,
            "upload_timezones",
            [new AccessCommandItemInput("01", "0a0b", "sync_time"), new AccessCommandItemInput("02")],
            "op");
        Assert.Equal(2, multi.Job.Total);
        Assert.Equal(2, multi.Job.Pending);
        Assert.Equal("sync_time", multi.Items[0].Command);
        Assert.Equal("0A0B", multi.Items[0].PayloadHex);
        Assert.Equal("upload_timezones", multi.Items[1].Command);
        Assert.Equal(1, multi.Items[0].Seq);
        Assert.Equal(2, multi.Items[1].Seq);

        var afterOk = _jobs.SetItemResult(multi.Job.Id, multi.Items[0].Id, "succeeded")!;
        Assert.Equal(1, afterOk.Job.Succeeded);
        Assert.Equal(1, afterOk.Job.Pending);
        Assert.Equal("pending-hardware", afterOk.Job.Status);
        Assert.NotNull(afterOk.Items[0].FinishedAtUtc);
        Assert.Null(afterOk.Items[0].FailureReason);

        var afterFail = _jobs.SetItemResult(multi.Job.Id, multi.Items[1].Id, "failed", "逾時")!;
        Assert.Equal(1, afterFail.Job.Failed);
        Assert.Equal(0, afterFail.Job.Pending);
        Assert.Equal("failed", afterFail.Job.Status);
        Assert.NotNull(afterFail.Job.FinishedAtUtc);
        Assert.Equal("逾時", afterFail.Items[1].FailureReason);
        Assert.NotNull(afterFail.Items[1].FinishedAtUtc);

        var allOk = _jobs.CreateJob(deviceId, "sync_time", null, "op");
        var done = _jobs.SetItemResult(allOk.Job.Id, allOk.Items[0].Id, "succeeded")!;
        Assert.Equal("succeeded", done.Job.Status);
        Assert.NotNull(done.Job.FinishedAtUtc);

        Assert.Throws<ArgumentException>(() => _jobs.CreateJob(deviceId, "bogus"));
        Assert.Throws<ArgumentException>(() => _jobs.CreateJob(deviceId, "sync_time", [new AccessCommandItemInput("01", "0A0")]));
        Assert.Throws<ArgumentException>(() => _jobs.CreateJob(deviceId, "sync_time", [new AccessCommandItemInput("01", "ZZ")]));
        Assert.Throws<ArgumentException>(() => _jobs.CreateJob(999999, "sync_time"));
        Assert.Throws<ArgumentException>(() => _jobs.SetItemResult(multi.Job.Id, multi.Items[0].Id, "bogus"));
        Assert.Throws<ArgumentException>(() => _jobs.SetItemResult(multi.Job.Id, multi.Items[0].Id, "failed"));
        Assert.Null(_jobs.SetItemResult(multi.Job.Id, 999999, "succeeded"));
        Assert.Null(_jobs.SetItemResult(999999, multi.Items[0].Id, "succeeded"));
    }

    [Fact]
    public void 命令下發工作清單可篩選與查詢明細()
    {
        var deviceA = _devices.Add("控制器甲", "192.168.1.92");
        var deviceB = _devices.Add("控制器乙", "192.168.1.93");
        var jobA1 = _jobs.CreateJob(deviceA, "query_time");
        var jobB = _jobs.CreateJob(deviceB, "set_time");
        var jobA2 = _jobs.CreateJob(deviceA, "fetch_records");

        var all = _jobs.ListJobs();
        Assert.Equal(3, all.Count);
        Assert.Equal(jobA2.Job.Id, all[0].Id);

        var onlyA = _jobs.ListJobs(deviceA);
        Assert.Equal(2, onlyA.Count);
        Assert.All(onlyA, j => Assert.Equal(deviceA, j.DeviceId));

        var limited = _jobs.ListJobs(null, 1);
        Assert.Single(limited);
        Assert.Equal(jobA2.Job.Id, limited[0].Id);

        Assert.NotNull(_jobs.GetJob(jobA1.Job.Id));
        Assert.Null(_jobs.GetJob(999999));
        Assert.Contains(_jobs.ListJobs(deviceB), j => j.Id == jobB.Job.Id);
    }

    [Fact]
    public void 進出記錄可匯入查詢並拒絕不存在裝置與無效內容()
    {
        var deviceId = _devices.Add("記錄控制器", "192.168.1.94");
        var t0 = new DateTime(2026, 12, 29, 8, 0, 0, DateTimeKind.Utc);
        var imported = _jobs.ImportLoginRecords(
            deviceId,
            null,
            [
                new AccessLoginRecordInput(" 0001 ", t0, "In", 1, "aa01"),
                new AccessLoginRecordInput("0002", t0.AddMinutes(5), "Out", 2, ""),
            ]);
        Assert.Equal(2, imported);

        var rows = _jobs.ListLoginRecords(deviceId);
        Assert.Equal(2, rows.Count);
        Assert.Equal("0002", rows[0].CardNo);
        Assert.Equal("Out", rows[0].Direction);
        Assert.Equal(2, rows[0].DoorNo);
        Assert.Equal(t0.AddMinutes(5), rows[0].OccurredAtUtc);
        Assert.Equal("0001", rows[1].CardNo);
        Assert.Equal("AA01", rows[1].RawHex);
        Assert.Equal(1, rows[1].DoorNo);

        Assert.Single(_jobs.ListLoginRecords(deviceId, 1));
        Assert.Empty(_jobs.ListLoginRecords(999999));
        Assert.Equal(0, _jobs.ImportLoginRecords(deviceId, null, null));
        Assert.Equal(0, _jobs.ImportLoginRecords(deviceId, null, []));

        Assert.Throws<ArgumentException>(() => _jobs.ImportLoginRecords(999999, null, [new AccessLoginRecordInput("0001", t0)]));
        Assert.Throws<ArgumentException>(() => _jobs.ImportLoginRecords(deviceId, null, [new AccessLoginRecordInput("0001", default)]));
        Assert.Throws<ArgumentException>(() => _jobs.ImportLoginRecords(deviceId, null, [new AccessLoginRecordInput("0001", t0, "", null, "abc")]));
    }

    [Fact]
    public void 備份表清單含參數草稿與下發工作及進出記錄()
    {
        var tables = AccessConfigBackupRepository.Tables;
        Assert.Contains("access_parameter_drafts", tables);
        Assert.Contains("access_download_jobs", tables);
        Assert.Contains("access_download_job_items", tables);
        Assert.Contains("access_login_records", tables);
    }
}
