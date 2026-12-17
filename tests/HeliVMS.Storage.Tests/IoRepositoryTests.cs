namespace HeliVMS.Storage.Tests;

public class IoRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoRepository _repo;

    public IoRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-io-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _repo = new IoRepository(_store);
    }

    [Fact]
    public void AddDevice_AndListReturnsIt()
    {
        var id = _repo.AddDevice("門口主機", "192.168.1.50", port: 502, unitId: 1, pollMs: 300);

        var dev = Assert.Single(_repo.ListDevices());
        Assert.Equal(id, dev.Id);
        Assert.Equal("門口主機", dev.Name);
        Assert.Equal("modbus_tcp", dev.Protocol);
        Assert.Equal("192.168.1.50", dev.Host);
        Assert.Equal(502, dev.Port);
        Assert.Equal(1, dev.UnitId);
        Assert.Equal(300, dev.PollMs);
        Assert.True(dev.Enabled);
    }

    [Fact]
    public void SetDeviceEnabled_UpdatesFlag()
    {
        var id = _repo.AddDevice("煙霧主機", "192.168.1.51");

        _repo.SetDeviceEnabled(id, enabled: false);

        var dev = _repo.GetDevice(id);
        Assert.NotNull(dev);
        Assert.False(dev!.Enabled);
    }

    [Fact]
    public void GetDevice_MissingReturnsNull()
    {
        Assert.Null(_repo.GetDevice(999));
    }

    [Fact]
    public void DeleteDevice_CascadesChannels()
    {
        var devId = _repo.AddDevice("測試模組", "127.0.0.1");
        _repo.AddChannel(devId, "DI", 0, "門磁");
        _repo.AddChannel(devId, "DO", 0, "警報燈");

        _repo.DeleteDevice(devId);

        Assert.Empty(_repo.ListChannels(deviceId: devId));
        Assert.Empty(_repo.ListDevices());
    }

    [Fact]
    public void AddChannel_PersistsAllFields()
    {
        var devId = _repo.AddDevice("門禁模組", "192.168.1.52");
        var chId = _repo.AddChannel(
            devId, "DI", 3, "大門磁簧", debounceMs: 150, polarity: true, cameraId: 7, alarmPriority: "emergency");

        var ch = _repo.GetChannel(chId);
        Assert.NotNull(ch);
        Assert.Equal("DI", ch!.Direction);
        Assert.Equal(3, ch.IoIndex);
        Assert.Equal("大門磁簧", ch.Name);
        Assert.Equal(150, ch.DebounceMs);
        Assert.True(ch.Polarity);
        Assert.Equal(7, ch.CameraId);
        Assert.Equal("emergency", ch.AlarmPriority);
        Assert.True(ch.Enabled);
    }

    [Fact]
    public void ListChannels_FiltersByDeviceAndDirection()
    {
        var d1 = _repo.AddDevice("模組一", "127.0.0.1");
        var d2 = _repo.AddDevice("模組二", "127.0.0.2");
        _repo.AddChannel(d1, "DI", 0, "輸入0");
        _repo.AddChannel(d1, "DI", 1, "輸入1");
        _repo.AddChannel(d1, "DO", 0, "輸出0");
        _repo.AddChannel(d2, "DI", 0, "別台");

        var d1All = _repo.ListChannels(deviceId: d1);
        Assert.Equal(3, d1All.Count);

        var d1Di = _repo.ListChannels(deviceId: d1, direction: "DI");
        Assert.Equal(2, d1Di.Count);
        Assert.DoesNotContain(d1Di, c => c.Direction != "DI");
    }

    [Fact]
    public void SetChannelEnabled_AndDeleteChannel()
    {
        var devId = _repo.AddDevice("測試", "127.0.0.1");
        var chId = _repo.AddChannel(devId, "DI", 2, "輸入2");

        _repo.SetChannelEnabled(chId, enabled: false);
        Assert.False(_repo.GetChannel(chId)!.Enabled);
        Assert.Empty(_repo.ListChannels(deviceId: devId, enabledOnly: true));

        _repo.DeleteChannel(chId);
        Assert.Null(_repo.GetChannel(chId));
    }

    [Fact]
    public void UpdateChannel_改設定不換ID_鏡射的接點跟著更新()
    {
        // 「改接點名稱」若走刪除重加，接點（io_ports）會換一個 id，指向它的 io_rules 從此
        // 默默失效——症狀是「規則還在但永遠不觸發」，兩張表都寫入成功、沒有任何錯誤。
        // 所以更新必須保持 id，而且鏡射要跟著名稱與極性走。
        var devId = _repo.AddDevice("門禁模組", "127.0.0.1");
        var chId = _repo.AddChannel(devId, "DI", 0, "大門", debounceMs: 200);
        var ports = new IoPortRepository(_store);
        IoPortMirror.Sync(_repo, ports);
        var portBefore = ports.List().Single(p => p.IoChannelId == chId);

        var updated = _repo.UpdateChannel(chId, "大門磁簧", debounceMs: 350, polarity: true, cameraId: 7, actor: "settings");

        Assert.True(updated);
        var ch = _repo.GetChannel(chId);
        Assert.NotNull(ch);
        Assert.Equal("大門磁簧", ch!.Name);       // id 沒變，只是內容更新
        Assert.Equal(350, ch.DebounceMs);
        Assert.True(ch.Polarity);
        Assert.Equal(7, ch.CameraId);

        // 鏡射跟上：接點還是同一個 id，名稱與極性已換新（io_rules 的參照因此仍然有效）。
        IoPortMirror.Sync(_repo, ports);
        var portAfter = ports.List().Single(p => p.IoChannelId == chId);
        Assert.Equal(portBefore.Id, portAfter.Id);
        Assert.Equal("大門磁簧", portAfter.Name);
        Assert.Equal(IoPolarity.NormallyClosed, portAfter.Polarity);
    }

    [Fact]
    public void Comment會儲存並鏡射到接點()
    {
        // QCV8001 的 Sensor／Relay 每槽都有 Comment；HeliVMS 原本只有名稱，
        // 操作員無處寫「這條線接到哪個端子台」。Comment 存在 io_channels 與 io_ports 兩張表，
        // 由 IoPortMirror.Sync 同步；只寫其中一張，規則與地圖看到的會是不同文字。
        var devId = _repo.AddDevice("門禁模組", "127.0.0.1");
        var chId = _repo.AddChannel(devId, "DI", 0, "大門", comment: " 入口磁簧 ");
        Assert.Equal("入口磁簧", _repo.GetChannel(chId)!.Comment);

        var ports = new IoPortRepository(_store);
        IoPortMirror.Sync(_repo, ports);
        Assert.Equal("入口磁簧", ports.FindByIoChannel(chId)!.Comment);

        Assert.True(_repo.UpdateChannel(chId, "大門", 200, polarity: false, cameraId: null, comment: "一樓出入口"));
        IoPortMirror.Sync(_repo, ports);
        Assert.Equal("一樓出入口", _repo.GetChannel(chId)!.Comment);
        Assert.Equal("一樓出入口", ports.FindByIoChannel(chId)!.Comment);

        // 攝影機端子接點沒有 io_channels 可鏡射，直接改 io_ports 的備註。
        var portId = ports.Add(1, IoPortKind.Do, 5, "繼電器", IoPolarity.NormallyOpen, comment: "原始");
        Assert.Equal("原始", ports.Get(portId)!.Comment);
        Assert.True(ports.UpdatePort(portId, "繼電器", IoPolarity.NormallyOpen, 0, "改過"));
        Assert.Equal("改過", ports.Get(portId)!.Comment);
    }

    [Fact]
    public void UpdateChannel_不存在的通道回false而且不寫稽核()
    {
        var audit = new AuditLogRepository(_store);
        var repo = new IoRepository(_store, audit);

        Assert.False(repo.UpdateChannel(999, "不存在", 200, polarity: false, cameraId: null, actor: "settings"));
        Assert.DoesNotContain(audit.List(new AuditLogQuery()), r => r.Action == "io.channel.update");
    }

    [Fact]
    public void 新增IO模組的密碼會以DPAPI加密儲存且可解回()
    {
        // 密碼不能以明文落 sqlite：任何人拿到 index.db 或設定匯出檔就能讀到模組憑證。
        var id = _repo.AddDevice(
            "門禁模組", "127.0.0.1", username: "  operator  ", password: "S3cret!密碼");

        var raw = _store.Query(
            "SELECT username, password_encrypted FROM io_devices WHERE id = $id;",
            static r =>
            {
                r.Read();
                return (Username: r.GetString(0), Cipher: r.GetString(1));
            },
            cmd => cmd.Parameters.AddWithValue("$id", id));

        Assert.Equal("operator", raw.Username);
        Assert.NotEqual(string.Empty, raw.Cipher);
        Assert.DoesNotContain("S3cret", raw.Cipher, StringComparison.Ordinal);
        Assert.StartsWith("AQAAANCMnd8BFdERjHoAwE/Cl+sB", raw.Cipher);   // DPAPI blob

        var dev = _repo.GetDevice(id)!;
        Assert.Equal("operator", dev.Username);
        Assert.Equal(raw.Cipher, dev.PasswordEncrypted);

        var creds = _repo.GetDeviceCredentials(id);
        Assert.Equal(("operator", "S3cret!密碼"), creds);
        Assert.Equal((string.Empty, string.Empty), _repo.GetDeviceCredentials(999));
    }

    [Fact]
    public void IO模組稽核只記帳號不記密碼()
    {
        var audit = new AuditLogRepository(_store);
        var repo = new IoRepository(_store, audit);

        var id = repo.AddDevice(
            "門禁模組", "10.0.0.9", actor: "admin", username: "operator", password: "P@ssw0rd-very-secret");
        Assert.True(repo.UpdateDeviceCredentials(id, "operator2", "N3w-secret", "admin"));

        var rows = audit.List(new AuditLogQuery());
        var add = Assert.Single(rows, r => r.Action == "io.device.add");
        Assert.Contains("user=operator", add.Detail);
        Assert.DoesNotContain("P@ssw0rd-very-secret", add.Detail ?? string.Empty);

        var update = Assert.Single(rows, r => r.Action == "io.device.credentials");
        Assert.Contains("user=operator2", update.Detail);
        Assert.DoesNotContain("N3w-secret", update.Detail ?? string.Empty);

        Assert.Equal(("operator2", "N3w-secret"), repo.GetDeviceCredentials(id));
    }

    [Fact]
    public void AddChannel_DuplicateIndex_Throws()
    {
        var devId = _repo.AddDevice("測試", "127.0.0.1");
        _repo.AddChannel(devId, "DI", 0, "第一");

        Assert.ThrowsAny<Exception>(() => _repo.AddChannel(devId, "DI", 0, "重複"));
    }

    public void Dispose()
    {
        _store.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}