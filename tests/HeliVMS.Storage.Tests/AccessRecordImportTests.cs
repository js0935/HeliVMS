using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §335 門禁重設計 P6：自訂文字檔格式、解析／匯出、出勤彙總、自動接續接收排程與備份表清單。
/// </summary>
public sealed class AccessRecordImportTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDownloadJobRepository _jobs;
    private readonly AccessRecordFormatsRepository _formats;
    private readonly AccessRecordSchedulesRepository _schedules;
    private readonly AccessRecordImportService _service;

    public AccessRecordImportTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-recfmt-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _jobs = new AccessDownloadJobRepository(_store);
        _formats = new AccessRecordFormatsRepository(_store);
        _schedules = new AccessRecordSchedulesRepository(_store);
        _service = new AccessRecordImportService(_store);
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
    public void 文字檔格式可儲存驗證欄位順序與預設格式()
    {
        var first = _formats.Save(null, " 預設格式 ", ",", " Card , Occurred , direction , door , raw ", "yyyy-MM-dd HH:mm:ss", true);
        Assert.True(first.Id > 0);
        Assert.Equal("預設格式", first.Name);
        Assert.Equal("card,occurred,direction,door,raw", first.FieldOrder);
        Assert.True(first.IsDefault);
        Assert.Equal("yyyy-MM-dd HH:mm:ss", first.DateFormat);
        Assert.Equal(first.Id, _formats.GetDefault()!.Id);

        var second = _formats.Save(null, "管線格式", "|", "occurred,card,direction,door,raw", "yyyy/MM/dd HH:mm", true);
        Assert.True(second.IsDefault);
        Assert.False(_formats.Get(first.Id)!.IsDefault);
        Assert.Equal(second.Id, _formats.GetDefault()!.Id);
        Assert.Equal(2, _formats.List().Count);

        var updated = _formats.Save(first.Id, "預設格式二", ",", "card,occurred,direction", "yyyy-MM-dd HH:mm:ss", false);
        Assert.Equal("預設格式二", updated.Name);
        Assert.Equal("card,occurred,direction", updated.FieldOrder);
        Assert.False(updated.IsDefault);

        Assert.Throws<ArgumentException>(() => _formats.Save(null, "", ",", "card", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "x", "", "card", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "x", "-----", "card", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "x", ",", "card,bogus", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "x", ",", "card,card", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "x", ",", "", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "x", ",", "card", "", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(null, "預設格式二", ",", "card", "yyyy", false));
        Assert.Throws<ArgumentException>(() => _formats.Save(999999, "x", ",", "card", "yyyy", false));

        Assert.True(_formats.Delete(second.Id));
        Assert.False(_formats.Delete(second.Id));
        Assert.Null(_formats.Get(second.Id));
    }

    [Fact]
    public void 自訂格式可解析文字並拒絕壞時間與空格式()
    {
        var format = new AccessRecordFormat(
            0,
            "pipe",
            "|",
            "occurred,card,direction,door,raw",
            "yyyy/MM/dd HH:mm",
            false,
            DateTime.MinValue);

        var text = string.Join('\n',
            "# 註解",
            "",
            "2026/12/29 08:00|0001|In|1|aa01",
            "2026/12/29 17:30|0002|Out||",
            "   ");

        var rows = AccessRecordTextParser.Parse(text, format);
        Assert.Equal(2, rows.Count);
        Assert.Equal("0001", rows[0].CardNo);
        Assert.Equal(new DateTime(2026, 12, 29, 8, 0, 0, DateTimeKind.Utc), rows[0].OccurredAtUtc);
        Assert.Equal("In", rows[0].Direction);
        Assert.Equal(1, rows[0].DoorNo);
        Assert.Equal("aa01", rows[0].RawHex);
        Assert.Equal("0002", rows[1].CardNo);
        Assert.Null(rows[1].DoorNo);
        Assert.Equal("", rows[1].RawHex);

        Assert.Empty(AccessRecordTextParser.Parse(null, format));
        Assert.Empty(AccessRecordTextParser.Parse("   \n", format));
        Assert.Throws<ArgumentException>(() => AccessRecordTextParser.Parse("2026/12/29 25:99|0001|In|1|aa01", format));
        Assert.Throws<ArgumentException>(() => AccessRecordTextParser.Parse("2026/12/29 08:00|0001", format));
        Assert.Throws<ArgumentException>(() => AccessRecordTextParser.Parse("2026/12/29 08:00|0001|In|x|aa01", format));

        var noOccurred = new AccessRecordFormat(0, "no-occurred", ",", "card,direction", "yyyy", false, DateTime.MinValue);
        Assert.Throws<ArgumentException>(() => AccessRecordTextParser.Parse("0001,In", noOccurred));
    }

    [Fact]
    public void 記錄可依格式匯出並產生出勤彙總()
    {
        var deviceId = _devices.Add("記錄控制器", "192.168.3.10");
        var t0 = new DateTime(2026, 12, 29, 8, 0, 0, DateTimeKind.Utc);
        _jobs.ImportLoginRecords(
            deviceId,
            null,
            [
                new AccessLoginRecordInput("0001", t0, "In", 1, "aa01"),
                new AccessLoginRecordInput("0001", t0.AddHours(9), "Out", 1, ""),
                new AccessLoginRecordInput("0002", t0.AddMinutes(5), "In", 2, ""),
                new AccessLoginRecordInput("0001", t0.AddDays(1).AddHours(1), "In", 1, "bb02"),
            ]);

        var format = _formats.Save(null, "管線", "|", "card,occurred,direction,door,raw", "yyyy/MM/dd HH:mm", true);
        var text = _service.ExportText(deviceId, format.Id);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.Contains("0001|2026/12/29 17:00|Out|1|", lines);
        Assert.Contains("0002|2026/12/29 08:05|In|2|", lines);

        _formats.Save(format.Id, "管線", "|", "card,occurred,direction,door,raw", "yyyy/MM/dd HH:mm", false);
        var builtIn = _service.ExportText(deviceId, null);
        Assert.Contains("0001,2026-12-29 08:00:00,In,1,AA01", builtIn);

        var attendance = _service.Attendance(deviceId);
        Assert.Equal(3, attendance.Count);
        var day1Card1 = attendance.Single(r => r.Date == "2026-12-29" && r.CardNo == "0001");
        Assert.Equal(1, day1Card1.InCount);
        Assert.Equal(1, day1Card1.OutCount);
        Assert.Equal(t0, day1Card1.FirstInUtc);
        Assert.Equal(t0.AddHours(9), day1Card1.LastOutUtc);
        var day1Card2 = attendance.Single(r => r.Date == "2026-12-29" && r.CardNo == "0002");
        Assert.Equal(1, day1Card2.InCount);
        Assert.Equal(0, day1Card2.OutCount);
        Assert.Null(day1Card2.LastOutUtc);
        Assert.Contains(attendance, r => r.Date == "2026-12-30" && r.CardNo == "0001" && r.InCount == 1);

        Assert.Empty(_service.Attendance(999999));
        Assert.Equal("", _service.ExportText(999999, null));
        Assert.Throws<ArgumentException>(() => _service.ExportText(deviceId, 999999));
    }

    [Fact]
    public void 匯入排程可儲存與標記執行並判斷到期()
    {
        var deviceId = _devices.Add("排程控制器", "192.168.3.11");
        var format = _formats.Save(null, "排程格式", ",", "card,occurred,direction,door,raw", "yyyy-MM-dd HH:mm:ss", true);
        var now = new DateTime(2026, 12, 30, 1, 0, 0, DateTimeKind.Utc);

        var dueNow = _schedules.Save(null, deviceId, format.Id, 30, true);
        Assert.Null(dueNow.NextRunUtc);
        Assert.True(AccessRecordScheduleRules.IsDue(dueNow, now));
        Assert.False(AccessRecordScheduleRules.IsDue(dueNow with { Enabled = false }, now));

        var future = _schedules.Save(null, deviceId, format.Id, 30, true, now.AddMinutes(30));
        Assert.False(AccessRecordScheduleRules.IsDue(future, now));
        Assert.True(AccessRecordScheduleRules.IsDue(future, now.AddMinutes(30)));

        var after = _schedules.MarkRun(dueNow.Id, "imported:3", now, now.AddMinutes(30))!;
        Assert.Equal(now, after.LastRunUtc);
        Assert.Equal("imported:3", after.LastStatus);
        Assert.Equal(now.AddMinutes(30), after.NextRunUtc);
        Assert.Null(_schedules.MarkRun(999999, "x", now, null));

        var updated = _schedules.Save(dueNow.Id, null, null, 60, false);
        Assert.Null(updated.DeviceId);
        Assert.Null(updated.FormatId);
        Assert.Equal(60, updated.IntervalMinutes);
        Assert.False(updated.Enabled);
        Assert.Equal(2, _schedules.List().Count);

        Assert.Throws<ArgumentOutOfRangeException>(() => _schedules.Save(null, deviceId, null, 0, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => _schedules.Save(null, deviceId, null, 1441, true));
        Assert.Throws<ArgumentException>(() => _schedules.Save(null, 999999, null, 30, true));
        Assert.Throws<ArgumentException>(() => _schedules.Save(null, deviceId, 999999, 30, true));
        Assert.Throws<ArgumentException>(() => _schedules.Save(999999, deviceId, null, 30, true));

        Assert.True(_schedules.Delete(future.Id));
        Assert.False(_schedules.Delete(future.Id));
        Assert.Null(_schedules.Get(future.Id));
    }

    [Fact]
    public void 排程執行可匯入文字或回待硬體佔位()
    {
        var deviceId = _devices.Add("排程控制器二", "192.168.3.12");
        var format = _formats.Save(null, "排程格式二", ",", "card,occurred,direction,door,raw", "yyyy-MM-dd HH:mm:ss", true);
        var schedule = _schedules.Save(null, deviceId, format.Id, 15, true);
        var now = new DateTime(2026, 12, 30, 2, 0, 0, DateTimeKind.Utc);

        var pending = _service.RunSchedule(schedule.Id, null, now);
        Assert.Equal("pending-hardware", pending.Status);
        Assert.Equal(0, pending.Imported);
        Assert.Equal("pending-hardware", pending.Schedule!.LastStatus);
        Assert.Equal(now, pending.Schedule.LastRunUtc);
        Assert.Equal(now.AddMinutes(15), pending.Schedule.NextRunUtc);
        Assert.Empty(_jobs.ListLoginRecords(deviceId));

        var text = "0001,2026-12-30 02:00:00,In,1,AA01\n0002,2026-12-30 02:01:00,Out,2,\n";
        var imported = _service.RunSchedule(schedule.Id, text, now.AddMinutes(15));
        Assert.Equal("imported", imported.Status);
        Assert.Equal(2, imported.Imported);
        Assert.Equal("imported:2", imported.Schedule!.LastStatus);
        Assert.Equal(now.AddMinutes(30), imported.Schedule.NextRunUtc);
        Assert.Equal(2, _jobs.ListLoginRecords(deviceId).Count);

        Assert.Throws<ArgumentException>(() => _service.RunSchedule(999999, null, now));

        var noDevice = _schedules.Save(null, null, format.Id, 15, true);
        Assert.Throws<ArgumentException>(() => _service.RunSchedule(noDevice.Id, null, now));

        Assert.Equal(2, _service.ImportText(deviceId, text, format.Id));
        Assert.Equal(4, _jobs.ListLoginRecords(deviceId).Count);
        Assert.Throws<ArgumentException>(() => _service.ImportText(999999, text, format.Id));
        Assert.Throws<ArgumentException>(() => _service.ImportText(deviceId, text, 999999));
        Assert.Throws<ArgumentException>(() => _service.ImportText(deviceId, "bad", format.Id));
    }

    [Fact]
    public void 備份表清單含記錄格式與排程表()
    {
        var tables = AccessConfigBackupRepository.Tables;
        Assert.Contains("access_record_formats", tables);
        Assert.Contains("access_record_schedules", tables);
    }
}
