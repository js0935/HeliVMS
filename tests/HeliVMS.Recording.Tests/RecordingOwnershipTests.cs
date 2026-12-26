using HeliVMS.Recording;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 錄影單一擁有者仲裁（M321，§11.1 進程分離；§153 補測）。
///
/// <para>
/// 這支協調器決定「此刻誰在錄」：桌面 App 與 Headless 服務可同時連上同一個資料庫，
/// 沒有仲裁就會各開一個 ffmpeg、寫出重複區段。原本 0% 覆蓋率（類別註解寫著「測試以 in-memory
/// 假時鐘演練」但 repo 裡沒有任何一條），這裡補上：優先序搶佔（服務 2 > 桌面 1）、
/// 同級不搶（除服務可搶回自己崩潰殘骸）、到期邊界（恰等於到期時刻即過期）、
/// 自願讓出只對自己的租約有效、以及建構子參數守衛。
/// </para>
/// </summary>
public sealed class RecordingOwnershipTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    private sealed class MemoryLeaseStore : IRecordingLeaseStore
    {
        public RecordingLease? Lease { get; set; }

        public int Upserts { get; private set; }

        public int Deletes { get; private set; }

        public RecordingLease? Get() => Lease;

        public void Upsert(RecordingLease lease)
        {
            Lease = lease;
            Upserts++;
        }

        public void Delete()
        {
            Lease = null;
            Deletes++;
        }
    }

    [Fact]
    public void 建構子拒絕空儲存空白身分負優先序與非正租約期()
    {
        var store = new MemoryLeaseStore();

        Assert.Throws<ArgumentNullException>(() => new RecordingOwnershipCoordinator(null!, "desktop:test", 1));
        Assert.ThrowsAny<ArgumentException>(() => new RecordingOwnershipCoordinator(store, "   ", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RecordingOwnershipCoordinator(store, "desktop:test", -1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new RecordingOwnershipCoordinator(store, "desktop:test", 1, leaseDuration: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new RecordingOwnershipCoordinator(store, "desktop:test", 1, leaseDuration: TimeSpan.FromSeconds(-5)));
    }

    [Fact]
    public void 沒有租約時取得租約並寫入優先序與到期時間()
    {
        var store = new MemoryLeaseStore();
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.True(coordinator.AcquireOrRenew(Now));

        Assert.NotNull(store.Lease);
        Assert.Equal("desktop:host:1", store.Lease!.OwnerId);
        Assert.Equal(RecordingOwnership.DesktopPriority, store.Lease.Priority);
        Assert.Equal(Now + RecordingOwnershipCoordinator.DefaultLeaseDuration, store.Lease.ExpiresUtc);
        Assert.Equal(store.Lease, coordinator.Current);
        Assert.Equal(1, store.Upserts);
    }

    [Fact]
    public void 自己的租約會續約並延長到期時間()
    {
        var store = new MemoryLeaseStore
        {
            Lease = new RecordingLease("desktop:host:1", RecordingOwnership.DesktopPriority, Now + TimeSpan.FromSeconds(10)),
        };
        var coordinator = new RecordingOwnershipCoordinator(
            store,
            "desktop:host:1",
            RecordingOwnership.DesktopPriority,
            leaseDuration: TimeSpan.FromSeconds(60));
        var later = Now + TimeSpan.FromSeconds(30);

        Assert.True(coordinator.AcquireOrRenew(later));

        Assert.Equal(later + TimeSpan.FromSeconds(60), store.Lease!.ExpiresUtc);
        Assert.Equal(1, store.Upserts);
    }

    [Fact]
    public void 他人有效租約且同優先序時退為待命且不改寫租約()
    {
        var existing = new RecordingLease("desktop:host:2", RecordingOwnership.DesktopPriority, Now + TimeSpan.FromSeconds(30));
        var store = new MemoryLeaseStore { Lease = existing };
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.False(coordinator.AcquireOrRenew(Now));

        Assert.Same(existing, store.Lease);
        Assert.Equal(0, store.Upserts);
    }

    [Fact]
    public void 他人租約到期時刻恰好等於現在時視為過期可接管()
    {
        // IsExpiredAt 是 ExpiresUtc <= utcNow：到期那一刻就要能接手，否則會多空轉一個週期。
        var store = new MemoryLeaseStore
        {
            Lease = new RecordingLease("desktop:host:2", RecordingOwnership.DesktopPriority, Now),
        };
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.True(coordinator.AcquireOrRenew(Now));

        Assert.Equal("desktop:host:1", store.Lease!.OwnerId);
    }

    [Fact]
    public void 他人租約到期前一刻仍不可接管()
    {
        var store = new MemoryLeaseStore
        {
            Lease = new RecordingLease("desktop:host:2", RecordingOwnership.DesktopPriority, Now.AddTicks(1)),
        };
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.False(coordinator.AcquireOrRenew(Now));
        Assert.Equal("desktop:host:2", store.Lease!.OwnerId);
        Assert.Equal(0, store.Upserts);
    }

    [Fact]
    public void 高優先序服務可以搶下桌面的有效租約()
    {
        var store = new MemoryLeaseStore
        {
            Lease = new RecordingLease("desktop:host:2", RecordingOwnership.DesktopPriority, Now + TimeSpan.FromSeconds(30)),
        };
        var service = new RecordingOwnershipCoordinator(
            store,
            "service:host:9",
            RecordingOwnership.ServicePriority,
            preemptSamePriority: true);

        Assert.True(service.AcquireOrRenew(Now));

        Assert.Equal("service:host:9", store.Lease!.OwnerId);
        Assert.Equal(RecordingOwnership.ServicePriority, store.Lease.Priority);
    }

    [Fact]
    public void 桌面優先序不可搶下服務的有效租約()
    {
        var existing = new RecordingLease("service:host:9", RecordingOwnership.ServicePriority, Now + TimeSpan.FromSeconds(30));
        var store = new MemoryLeaseStore { Lease = existing };
        var desktop = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.False(desktop.AcquireOrRenew(Now));

        Assert.Same(existing, store.Lease);
    }

    [Fact]
    public void 同優先序搶佔只對服務角色開啟()
    {
        // 服務由 SCM 保證單一實例：同級租約必是自己崩潰殘骸，搶回可免去重啟後的空窗。
        var store = new MemoryLeaseStore
        {
            Lease = new RecordingLease("service:host:1", RecordingOwnership.ServicePriority, Now + TimeSpan.FromSeconds(30)),
        };
        var service = new RecordingOwnershipCoordinator(
            store,
            "service:host:2",
            RecordingOwnership.ServicePriority,
            preemptSamePriority: true);
        Assert.True(service.AcquireOrRenew(Now));
        Assert.Equal("service:host:2", store.Lease!.OwnerId);

        // 桌面可能同時多開：同級搶會讓兩個視窗互搶而重複錄影，預設必須不可搶。
        store.Lease = new RecordingLease("desktop:host:1", RecordingOwnership.DesktopPriority, Now + TimeSpan.FromSeconds(30));
        var desktop = new RecordingOwnershipCoordinator(store, "desktop:host:2", RecordingOwnership.DesktopPriority);
        Assert.False(desktop.AcquireOrRenew(Now));
        Assert.Equal("desktop:host:1", store.Lease!.OwnerId);
    }

    [Fact]
    public void 釋放自己的租約會刪除租約並回true()
    {
        var store = new MemoryLeaseStore
        {
            Lease = new RecordingLease("desktop:host:1", RecordingOwnership.DesktopPriority, Now + TimeSpan.FromSeconds(30)),
        };
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.True(coordinator.Release(Now));

        Assert.Null(store.Lease);
        Assert.Equal(1, store.Deletes);
    }

    [Fact]
    public void 釋放他人租約回false且不改寫()
    {
        var existing = new RecordingLease("desktop:host:2", RecordingOwnership.DesktopPriority, Now + TimeSpan.FromSeconds(30));
        var store = new MemoryLeaseStore { Lease = existing };
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.False(coordinator.Release(Now));

        Assert.Same(existing, store.Lease);
        Assert.Equal(0, store.Deletes);
    }

    [Fact]
    public void 沒有租約時釋放回false()
    {
        var store = new MemoryLeaseStore();
        var coordinator = new RecordingOwnershipCoordinator(store, "desktop:host:1", RecordingOwnership.DesktopPriority);

        Assert.False(coordinator.Release(Now));
        Assert.Equal(0, store.Deletes);
    }

    [Fact]
    public void 租約到期判定含等於到期時刻()
    {
        var lease = new RecordingLease("desktop:host:1", RecordingOwnership.DesktopPriority, Now);

        Assert.True(lease.IsExpiredAt(Now));
        Assert.False(lease.IsExpiredAt(Now.AddTicks(-1)));
        Assert.True(lease.IsExpiredAt(Now.AddTicks(1)));
    }

    [Fact]
    public void 服務與桌面角色的身分前綴與優先序不同()
    {
        var serviceId = RecordingOwnership.ServiceOwnerId();
        var desktopId = RecordingOwnership.DesktopOwnerId();

        Assert.StartsWith("service:", serviceId);
        Assert.StartsWith("desktop:", desktopId);
        Assert.NotEqual(serviceId, desktopId);
        Assert.True(RecordingOwnership.ServicePriority > RecordingOwnership.DesktopPriority);
    }

    [Fact]
    public void 工廠建立的角色帶正確優先序與身分前綴()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"helivms-ownership-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new SqliteStore(dbPath);
            store.Initialize();

            var service = RecordingOwnership.CreateService(store);
            var desktop = RecordingOwnership.CreateDesktop(store);

            Assert.Equal(RecordingOwnership.ServicePriority, service.Priority);
            Assert.Equal(RecordingOwnership.DesktopPriority, desktop.Priority);
            Assert.StartsWith("service:", service.OwnerId);
            Assert.StartsWith("desktop:", desktop.OwnerId);

            // 服務起來後搶下桌面的租約：桌面先錄、服務接手，而不是誰先開誰佔住。
            Assert.True(desktop.AcquireOrRenew(Now));
            Assert.True(service.AcquireOrRenew(Now));
            Assert.Equal(service.OwnerId, service.Current!.OwnerId);
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = dbPath + suffix;
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }
    }
}
