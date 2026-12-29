using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 權限群組 TG1–TG10（§331 門禁重設計）：群組 CRUD、上限與重複代號、成員 upsert／移除、門×時段矩陣。
/// </summary>
public sealed class AccessPermissionGroupTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessPermissionGroupRepository _groups;

    public AccessPermissionGroupTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-pgroup-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _groups = new AccessPermissionGroupRepository(_store);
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
    public void 群組可新增修改刪除且代號唯一()
    {
        var id = _groups.AddGroup("TG1", "早班", "1F", multiDoorOneOut: true, legal: true, allTime: false);
        var group = _groups.GetGroup(id);
        Assert.NotNull(group);
        Assert.Equal("TG1", group!.Code);
        Assert.Equal("1F", group.FloorGroupNo);
        Assert.True(group.MultiDoorOneOut);
        Assert.True(group.Legal);
        Assert.False(group.AllTime);

        Assert.Throws<ArgumentException>(() => _groups.AddGroup("TG1", "重複"));
        Assert.Throws<ArgumentException>(() => _groups.AddGroup(" ", "無代號"));
        Assert.Throws<ArgumentException>(() => _groups.AddGroup("TG2", " "));

        Assert.True(_groups.UpdateGroup(id, "TG1", "晚班", "2F", multiDoorOneOut: false, legal: false, allTime: true));
        var updated = _groups.GetGroup(id)!;
        Assert.Equal("晚班", updated.Name);
        Assert.Equal("2F", updated.FloorGroupNo);
        Assert.False(updated.MultiDoorOneOut);
        Assert.False(updated.Legal);
        Assert.True(updated.AllTime);

        Assert.True(_groups.DeleteGroup(id));
        Assert.Null(_groups.GetGroup(id));
        Assert.Null(_groups.GetByCode("TG1"));
    }

    [Fact]
    public void 群組最多十個()
    {
        for (var i = 1; i <= 10; i++)
        {
            _groups.AddGroup($"TG{i}", $"群組{i}");
        }

        var ex = Assert.Throws<ArgumentException>(() => _groups.AddGroup("TG11", "第十一個"));
        Assert.Contains("最多 10 個", ex.Message);
        Assert.Equal(10, _groups.ListGroups().Count);
    }

    [Fact]
    public void 成員可新增更新移除且依卡號排序()
    {
        var id = _groups.AddGroup("TG1", "早班");
        _groups.UpsertMember(id, "2002", "E002", "陳大文", "業務部", "1234");
        _groups.UpsertMember(id, "1001", "E001", "王小明", "資訊部", "5678");

        var members = _groups.ListMembers(id);
        Assert.Equal(2, members.Count);
        Assert.Equal("1001", members[0].CardNo);
        Assert.Equal("王小明", members[0].Name);
        Assert.Equal("1234", members[1].Password);
        Assert.Equal(2, _groups.GetGroup(id)!.MemberCount);

        _groups.UpsertMember(id, "1001", "E009", "王小明改", "資訊部", null);
        Assert.Equal("E009", _groups.ListMembers(id).Single(m => m.CardNo == "1001").EmployeeNo);

        Assert.True(_groups.RemoveMember(id, "2002"));
        Assert.Single(_groups.ListMembers(id));
        Assert.Throws<ArgumentException>(() => _groups.UpsertMember(id, " "));
        Assert.Throws<ArgumentException>(() => _groups.UpsertMember(9999, "3003"));
    }

    [Fact]
    public void 矩陣可設定與取消且驗證門與時段()
    {
        var id = _groups.AddGroup("TG1", "早班");
        _groups.SetMatrixCell(id, 1, 0, true);   // 門1 全時段
        _groups.SetMatrixCell(id, 2, 3, true);   // 門2 時3
        _groups.SetMatrixCell(id, 1, 8, true);   // 門1 時8

        var cells = _groups.ListMatrix(id);
        Assert.Equal(3, cells.Count);
        Assert.Contains(cells, c => c.DoorNo == 1 && c.Slot == 0 && c.Enabled);
        Assert.Contains(cells, c => c.DoorNo == 2 && c.Slot == 3);
        Assert.Equal(3, _groups.GetGroup(id)!.MatrixCount);

        _groups.SetMatrixCell(id, 2, 3, false);
        cells = _groups.ListMatrix(id);
        Assert.Equal(2, cells.Count);
        Assert.DoesNotContain(cells, c => c.DoorNo == 2 && c.Slot == 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => _groups.SetMatrixCell(id, 0, 0, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => _groups.SetMatrixCell(id, 5, 0, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => _groups.SetMatrixCell(id, 1, 9, true));
        Assert.Throws<ArgumentException>(() => _groups.SetMatrixCell(9999, 1, 0, true));
    }

    [Fact]
    public void 刪除群組會一併清掉成員與矩陣()
    {
        var id = _groups.AddGroup("TG1", "早班");
        _groups.UpsertMember(id, "1001");
        _groups.SetMatrixCell(id, 1, 1, true);

        Assert.True(_groups.DeleteGroup(id));

        Assert.Empty(_groups.ListMembers(id));
        Assert.Empty(_groups.ListMatrix(id));
        Assert.Null(_groups.GetGroup(id));
    }
}
