using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §331 門禁重設計 P2：權限群組 TG1–TG10（群組、成員、門×時段矩陣、上傳佔位）新端點。
/// </summary>
public sealed class AccessPermissionGroupApiTests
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

    private sealed record GroupBody(
        long Id,
        string Code,
        string Name,
        string? FloorGroupNo,
        bool MultiDoorOneOut,
        bool Legal,
        bool AllTime,
        int MemberCount,
        int MatrixCount,
        string? UpdatedAtUtc);

    private sealed record MemberBody(
        long GroupId,
        string CardNo,
        string? EmployeeNo,
        string? Name,
        string? Department,
        string? Password,
        string? UpdatedAtUtc);

    private sealed record CellBody(long GroupId, int DoorNo, int Slot, bool Enabled);

    private sealed record UploadBody(string Status, string Message, string GroupCode);

    [Fact]
    public async Task 群組可新增修改刪除並寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var created = await client.PostAsJsonAsync("/api/access/permission-groups", new
        {
            code = "TG1",
            name = "早班",
            floorGroupNo = "1F",
            multiDoorOneOut = true,
            legal = true,
            allTime = false,
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var group = await created.Content.ReadFromJsonAsync<GroupBody>();
        Assert.NotNull(group);
        Assert.Equal("TG1", group!.Code);
        Assert.Equal("1F", group.FloorGroupNo);
        Assert.True(group.MultiDoorOneOut);

        var duplicate = await client.PostAsJsonAsync("/api/access/permission-groups", new { code = "TG1", name = "重複" });
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var patched = await client.PatchAsJsonAsync($"/api/access/permission-groups/{group.Id}", new
        {
            code = "TG1",
            name = "晚班",
            floorGroupNo = "2F",
            multiDoorOneOut = false,
            legal = false,
            allTime = true,
        });
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        var updated = await patched.Content.ReadFromJsonAsync<GroupBody>();
        Assert.Equal("晚班", updated!.Name);
        Assert.True(updated.AllTime);

        var list = await client.GetFromJsonAsync<List<GroupBody>>("/api/access/permission-groups");
        Assert.Single(list!);

        var deleted = await client.DeleteAsync($"/api/access/permission-groups/{group.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/access/permission-groups/{group.Id}")).StatusCode);

        using var store = Store(factory);
        var audit = new AuditLogRepository(store).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.permission_group.add");
        Assert.Contains(audit, a => a.Action == "access.permission_group.update");
        Assert.Contains(audit, a => a.Action == "access.permission_group.delete");
    }

    [Fact]
    public async Task 成員可新增更新移除()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var group = await (await client.PostAsJsonAsync("/api/access/permission-groups", new { code = "TG1", name = "早班" }))
            .Content.ReadFromJsonAsync<GroupBody>();

        var added = await client.PostAsJsonAsync($"/api/access/permission-groups/{group!.Id}/members", new
        {
            cardNo = "1001",
            employeeNo = "E001",
            name = "王小明",
            department = "資訊部",
            password = "1234",
        });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        var member = await added.Content.ReadFromJsonAsync<MemberBody>();
        Assert.Equal("1001", member!.CardNo);
        Assert.Equal("E001", member.EmployeeNo);

        await client.PostAsJsonAsync($"/api/access/permission-groups/{group.Id}/members", new { cardNo = "2002", name = "陳大文" });
        var members = await client.GetFromJsonAsync<List<MemberBody>>($"/api/access/permission-groups/{group.Id}/members");
        Assert.Equal(2, members!.Count);

        var removed = await client.DeleteAsync($"/api/access/permission-groups/{group.Id}/members/2002");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        members = await client.GetFromJsonAsync<List<MemberBody>>($"/api/access/permission-groups/{group.Id}/members");
        Assert.Single(members!);

        var bad = await client.PostAsJsonAsync($"/api/access/permission-groups/{group.Id}/members", new { cardNo = " " });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task 矩陣可設定取消且不合法門與時段回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var group = await (await client.PostAsJsonAsync("/api/access/permission-groups", new { code = "TG1", name = "早班" }))
            .Content.ReadFromJsonAsync<GroupBody>();

        var put = await client.PutAsJsonAsync(
            $"/api/access/permission-groups/{group!.Id}/matrix/2/3",
            new { enabled = true });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var cell = await put.Content.ReadFromJsonAsync<CellBody>();
        Assert.Equal(2, cell!.DoorNo);
        Assert.Equal(3, cell.Slot);
        Assert.True(cell.Enabled);

        var cells = await client.GetFromJsonAsync<List<CellBody>>($"/api/access/permission-groups/{group.Id}/matrix");
        Assert.Single(cells!);

        var off = await client.PutAsJsonAsync(
            $"/api/access/permission-groups/{group.Id}/matrix/2/3",
            new { enabled = false });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        cells = await client.GetFromJsonAsync<List<CellBody>>($"/api/access/permission-groups/{group.Id}/matrix");
        Assert.Empty(cells!);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
            $"/api/access/permission-groups/{group.Id}/matrix/0/0", new { enabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
            $"/api/access/permission-groups/{group.Id}/matrix/1/9", new { enabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(
            "/api/access/permission-groups/9999/matrix/1/0", new { enabled = true })).StatusCode);
    }

    [Fact]
    public async Task 上傳個人門禁資料回待硬體並寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var group = await (await client.PostAsJsonAsync("/api/access/permission-groups", new { code = "TG1", name = "早班" }))
            .Content.ReadFromJsonAsync<GroupBody>();

        var upload = await client.PostAsync($"/api/access/permission-groups/{group!.Id}/upload", null);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var body = await upload.Content.ReadFromJsonAsync<UploadBody>();
        Assert.Equal("pending-hardware", body!.Status);
        Assert.Equal("TG1", body.GroupCode);
        Assert.Contains("待實機", body.Message);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/access/permission-groups/9999/upload", null)).StatusCode);

        using var store = Store(factory);
        var audit = new AuditLogRepository(store).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.permission_group.upload");
    }
}
