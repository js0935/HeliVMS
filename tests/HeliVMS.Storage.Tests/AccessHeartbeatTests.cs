using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁心跳狀態機與倉儲（§154）：控制器與刷卡機的「在線／離線」怎麼判定、什麼時候算狀態轉換，
/// 以及狀態是否真的落在共用資料庫（桌面輪詢寫、Web API 讀，兩個行程看同一份）。
/// </summary>
public sealed class AccessHeartbeatTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessHeartbeatRepository _repo;

    public AccessHeartbeatTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-hb-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _repo = new AccessHeartbeatRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static (AccessHeartbeat State, AccessHeartbeatTransition Transition) Apply(
        AccessHeartbeat? current, bool ok, DateTime atUtc, string? error = null, int threshold = AccessHeartbeatPolicy.DefaultMissedThreshold)
        => AccessHeartbeatPolicy.Apply(AccessHeartbeatKind.Device, 1, current, ok, atUtc, error, threshold);

    [Fact]
    public void 第一次成功會標記上線並回報上線轉換()
    {
        var (state, transition) = Apply(null, ok: true, T0);

        Assert.True(state.Online);
        Assert.Equal(0, state.Missed);
        Assert.Null(state.LastError);
        Assert.Equal(T0, state.LastOkUtc);
        Assert.Equal(T0, state.LastAttemptUtc);
        Assert.Equal(T0, state.ChangedUtc);
        Assert.Equal(AccessHeartbeatTransition.CameOnline, transition);
    }

    [Fact]
    public void 連續成功不重複回報轉換且變更時間不變()
    {
        var (first, _) = Apply(null, ok: true, T0);

        var (second, transition) = Apply(first, ok: true, T0.AddSeconds(5));

        Assert.Equal(AccessHeartbeatTransition.None, transition);
        Assert.Equal(T0, second.ChangedUtc);
        Assert.Equal(T0.AddSeconds(5), second.LastOkUtc);
        Assert.Equal(T0.AddSeconds(5), second.LastAttemptUtc);
    }

    [Fact]
    public void 失敗未達門檻時仍在線但累計失敗次數與錯誤()
    {
        var (online, _) = Apply(null, ok: true, T0);

        var (state, transition) = Apply(online, ok: false, T0.AddSeconds(1), "逾時", threshold: 3);

        Assert.True(state.Online);
        Assert.Equal(1, state.Missed);
        Assert.Equal("逾時", state.LastError);
        Assert.Equal(T0, state.LastOkUtc);
        Assert.Equal(T0.AddSeconds(1), state.LastAttemptUtc);
        Assert.Equal(T0, state.ChangedUtc);
        Assert.Equal(AccessHeartbeatTransition.None, transition);
    }

    [Fact]
    public void 連續失敗達門檻才轉為離線並只回報一次()
    {
        var (state, _) = Apply(null, ok: true, T0);

        for (var i = 1; i <= 2; i++)
        {
            var (next, transition) = Apply(state, ok: false, T0.AddSeconds(i), "逾時", threshold: 3);
            Assert.True(next.Online, $"第 {i} 次失敗不該判離線");
            Assert.Equal(AccessHeartbeatTransition.None, transition);
            state = next;
        }

        var (offline, wentOffline) = Apply(state, ok: false, T0.AddSeconds(3), "逾時", threshold: 3);

        Assert.False(offline.Online);
        Assert.Equal(3, offline.Missed);
        Assert.Equal(T0.AddSeconds(3), offline.ChangedUtc);
        Assert.Equal(AccessHeartbeatTransition.WentOffline, wentOffline);

        var (still, second) = Apply(offline, ok: false, T0.AddSeconds(4), "逾時", threshold: 3);

        Assert.False(still.Online);
        Assert.Equal(4, still.Missed);
        Assert.Equal(AccessHeartbeatTransition.None, second);
        Assert.Equal(T0.AddSeconds(3), still.ChangedUtc);
    }

    [Fact]
    public void 從未成功過的對象失敗達門檻也算離線一次()
    {
        var (state1, transition1) = Apply(null, ok: false, T0, "連線失敗", threshold: 2);

        Assert.False(state1.Online);
        Assert.Equal(1, state1.Missed);
        Assert.Null(state1.ChangedUtc);
        Assert.Equal(AccessHeartbeatTransition.None, transition1);

        var (state2, transition2) = Apply(state1, ok: false, T0.AddSeconds(1), "連線失敗", threshold: 2);

        Assert.False(state2.Online);
        Assert.Equal(2, state2.Missed);
        Assert.Equal(T0.AddSeconds(1), state2.ChangedUtc);
        Assert.Equal(AccessHeartbeatTransition.WentOffline, transition2);
    }

    [Fact]
    public void 離線後成功會恢復在線並清空失敗次數與錯誤()
    {
        var (offline, _) = Apply(null, ok: false, T0, "逾時", threshold: 1);

        var (back, transition) = Apply(offline, ok: true, T0.AddSeconds(10));

        Assert.True(back.Online);
        Assert.Equal(0, back.Missed);
        Assert.Null(back.LastError);
        Assert.Equal(T0.AddSeconds(10), back.LastOkUtc);
        Assert.Equal(T0.AddSeconds(10), back.ChangedUtc);
        Assert.Equal(AccessHeartbeatTransition.CameOnline, transition);
    }

    [Fact]
    public void 門檻小於一視為一次失敗即離線()
    {
        var (state, transition) = Apply(null, ok: false, T0, "x", threshold: 0);

        Assert.False(state.Online);
        Assert.Equal(1, state.Missed);
        Assert.Equal(AccessHeartbeatTransition.WentOffline, transition);
    }

    [Fact]
    public void 錯誤字串過長會截斷且空白錯誤記為空()
    {
        var (longError, _) = Apply(null, ok: false, T0, new string('x', 500), threshold: 5);
        Assert.Equal(AccessHeartbeatPolicy.MaxErrorLength, longError.LastError!.Length);

        var (blankError, _) = Apply(null, ok: false, T0, "   ", threshold: 5);
        Assert.Null(blankError.LastError);
    }

    [Fact]
    public void 倉儲記錄成功與失敗並可讀回且控制器與刷卡機互不覆蓋()
    {
        Assert.Null(_repo.Get(AccessHeartbeatKind.Device, 7));

        Assert.Equal(AccessHeartbeatTransition.CameOnline, _repo.Record(AccessHeartbeatKind.Device, 7, ok: true, T0));
        Assert.Equal(
            AccessHeartbeatTransition.WentOffline,
            _repo.Record(AccessHeartbeatKind.Door, 3, ok: false, T0, "沒有回應", missedThreshold: 1));

        var device = _repo.Get(AccessHeartbeatKind.Device, 7)!;
        Assert.True(device.Online);
        Assert.Equal(T0, device.LastOkUtc);
        Assert.Equal(T0, device.LastAttemptUtc);
        Assert.Null(device.LastError);

        var door = _repo.Get(AccessHeartbeatKind.Door, 3)!;
        Assert.False(door.Online);
        Assert.Equal(1, door.Missed);
        Assert.Equal("沒有回應", door.LastError);
        Assert.Equal(T0, door.ChangedUtc);

        // 主鍵是 (kind, target_id)：同一個 targetId 的控制器與刷卡機各自一列。
        Assert.Equal(AccessHeartbeatTransition.CameOnline, _repo.Record(AccessHeartbeatKind.Door, 7, ok: true, T0));
        Assert.Equal(3, _repo.List().Count);
        Assert.True(_repo.Get(AccessHeartbeatKind.Device, 7)!.Online);
    }

    [Fact]
    public void 心跳狀態會持久化到資料庫重開後仍在()
    {
        var path = Path.Combine(Path.GetTempPath(), $"helivms-access-hb-persist-{Guid.NewGuid():N}.db");
        try
        {
            using (var first = new SqliteStore(path))
            {
                first.Initialize();
                var repo = new AccessHeartbeatRepository(first);
                repo.Record(AccessHeartbeatKind.Device, 1, ok: false, T0, "逾時", missedThreshold: 1);
            }

            using var reopened = new SqliteStore(path);
            reopened.Initialize();
            var again = new AccessHeartbeatRepository(reopened).Get(AccessHeartbeatKind.Device, 1);

            Assert.NotNull(again);
            Assert.False(again!.Online);
            Assert.Equal("逾時", again.LastError);
            Assert.Equal(T0, again.ChangedUtc);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    [Fact]
    public void 心跳失聯門檻設定鍵與解析規則()
    {
        Assert.Equal("access.heartbeat_missed", AccessHeartbeatPolicy.MissedSettingKey);
        Assert.Equal(3, AccessHeartbeatPolicy.DefaultMissedThreshold);

        // 無法解析＝預設 3；可解析但超界夾到 1–20（與分段秒數同一套口徑）。
        Assert.Equal(3, AccessHeartbeatPolicy.ParseMissedThreshold(null));
        Assert.Equal(3, AccessHeartbeatPolicy.ParseMissedThreshold(""));
        Assert.Equal(3, AccessHeartbeatPolicy.ParseMissedThreshold("abc"));
        Assert.Equal(1, AccessHeartbeatPolicy.ParseMissedThreshold("1"));
        Assert.Equal(20, AccessHeartbeatPolicy.ParseMissedThreshold("20"));
        Assert.Equal(1, AccessHeartbeatPolicy.ParseMissedThreshold("0"));
        Assert.Equal(20, AccessHeartbeatPolicy.ParseMissedThreshold("99"));

        Assert.True(AccessHeartbeatPolicy.IsValidMissedThreshold(1));
        Assert.True(AccessHeartbeatPolicy.IsValidMissedThreshold(20));
        Assert.False(AccessHeartbeatPolicy.IsValidMissedThreshold(0));
        Assert.False(AccessHeartbeatPolicy.IsValidMissedThreshold(21));
    }

    [Fact]
    public void ReadMissedThreshold讀取設定未設定時回預設且設定後生效()
    {
        Assert.Equal(3, AccessHeartbeatPolicy.ReadMissedThreshold(_store));

        var settings = new SettingsRepository(_store);
        settings.Set(AccessHeartbeatPolicy.MissedSettingKey, "5");
        Assert.Equal(5, AccessHeartbeatPolicy.ReadMissedThreshold(_store));

        settings.Set(AccessHeartbeatPolicy.MissedSettingKey, "99");
        Assert.Equal(20, AccessHeartbeatPolicy.ReadMissedThreshold(_store));
    }
}
