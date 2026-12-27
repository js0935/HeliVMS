using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 人員基本資料與部門 API（§242）：<c>/api/access/departments</c> 與 <c>/api/access/employees</c>。
///
/// <para>
/// 只存與顯示、不下發；守的是部門列表／新增／刪除（重複與空白 400、刪除 404）、
/// 人員 CRUD、日期格式與順序驗證、部門／時間區群組參照與清除、重複卡號 400，
/// 以及稽核 <c>access.department.*</c>／<c>access.employee.*</c>。
/// </para>
/// </summary>
public sealed class AccessEmployeeApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessEmployeeApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    [Fact]
    public async Task 部門可新增讀回刪除且重複與空白回400()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/departments",
            new ApiEndpoints.AccessDepartmentRequest("業務部A"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var departments = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDepartmentBody>>("/api/access/departments");
        Assert.Contains(departments!, d => d.Id == id && d.Name == "業務部A");

        var duplicate = await client.PostAsJsonAsync(
            "/api/access/departments",
            new ApiEndpoints.AccessDepartmentRequest("業務部A"));
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var blank = await client.PostAsJsonAsync(
            "/api/access/departments",
            new ApiEndpoints.AccessDepartmentRequest("   "));
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/departments/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/departments/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.department.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.department.delete" && e.TargetId == id);
    }

    [Fact]
    public async Task 人員新增後讀得回全部欄位含部門與時間區群組名稱()
    {
        using var client = Client();

        var dep = await client.PostAsJsonAsync(
            "/api/access/departments",
            new ApiEndpoints.AccessDepartmentRequest("管理部B"));
        var depId = (await dep.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var group = await client.PostAsJsonAsync(
            "/api/access/time-groups",
            new ApiEndpoints.AccessNameRequest("上班時段B"));
        var groupId = (await group.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var created = await client.PostAsJsonAsync(
            "/api/access/employees",
            new ApiEndpoints.AccessEmployeeRequest(
                "E-API-001",
                "王小明",
                "1234",
                "EMP001",
                depId,
                "2026-01-01",
                "2026-01-02",
                "2026-12-31",
                groupId,
                @"C:\photos\a.jpg",
                "手腕"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var employees = await client.GetFromJsonAsync<List<ApiEndpoints.AccessEmployeeBody>>("/api/access/employees");
        var saved = employees!.Single(e => e.Id == id);
        Assert.Equal("E-API-001", saved.CardNo);
        Assert.Equal("1234", saved.Password);
        Assert.Equal("EMP001", saved.EmpId);
        Assert.Equal("王小明", saved.Name);
        Assert.Equal(depId, saved.DepartmentId);
        Assert.Equal("管理部B", saved.DepartmentName);
        Assert.Equal("2026-01-01", saved.IssueDate);
        Assert.Equal("2026-01-02", saved.EnableDate);
        Assert.Equal("2026-12-31", saved.DisableDate);
        Assert.Equal(groupId, saved.TimeGroupId);
        Assert.Equal("上班時段B", saved.TimeGroupName);
        Assert.Equal(@"C:\photos\a.jpg", saved.PhotoPath);
        Assert.Equal("手腕", saved.EsdMode);
        Assert.NotNull(saved.CreatedAtUtc);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public async Task PATCH只改有給的欄位並可清除部門時間區群組與日期()
    {
        using var client = Client();

        var dep = await client.PostAsJsonAsync(
            "/api/access/departments",
            new ApiEndpoints.AccessDepartmentRequest("管理部C"));
        var depId = (await dep.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var group = await client.PostAsJsonAsync(
            "/api/access/time-groups",
            new ApiEndpoints.AccessNameRequest("上班時段C"));
        var groupId = (await group.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var created = await client.PostAsJsonAsync(
            "/api/access/employees",
            new ApiEndpoints.AccessEmployeeRequest(
                "E-API-002", "李小華", "1234", "EMP002", depId, "2026-02-01", "2026-02-02", "2026-11-30", groupId, "C:\\p.jpg", "手腕"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/employees/{id}",
            new ApiEndpoints.AccessEmployeeUpdateRequest(Name: "李小華改", Password: "", EsdMode: "離子風"));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessEmployeeBody>())!;
        Assert.Equal("李小華改", updated.Name);
        Assert.Null(updated.Password);
        Assert.Equal("離子風", updated.EsdMode);
        // 未給的沿用原值。
        Assert.Equal("E-API-002", updated.CardNo);
        Assert.Equal(depId, updated.DepartmentId);
        Assert.Equal(groupId, updated.TimeGroupId);
        Assert.Equal("2026-02-01", updated.IssueDate);

        var clear = await client.PatchAsJsonAsync(
            $"/api/access/employees/{id}",
            new ApiEndpoints.AccessEmployeeUpdateRequest(
                ClearDepartment: true,
                ClearTimeGroup: true,
                DisableDate: "",
                PhotoPath: ""));
        var cleared = (await clear.Content.ReadFromJsonAsync<ApiEndpoints.AccessEmployeeBody>())!;
        Assert.Null(cleared.DepartmentId);
        Assert.Null(cleared.DepartmentName);
        Assert.Null(cleared.TimeGroupId);
        Assert.Null(cleared.DisableDate);
        Assert.Null(cleared.PhotoPath);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/employees/999999",
            new ApiEndpoints.AccessEmployeeUpdateRequest(Name: "沒有人"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task 不合法人員資料回400且不改動既有資料()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/employees",
            new ApiEndpoints.AccessEmployeeRequest("E-API-003", "陳大文", IssueDate: "2026-03-01"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        // 日期格式、順序、重複卡號、部門不存在、空白卡號／姓名。
        foreach (var bad in new[]
                 {
                     new ApiEndpoints.AccessEmployeeRequest("E-API-004", "甲", IssueDate: "2026/03/01"),
                     new ApiEndpoints.AccessEmployeeRequest("E-API-004", "甲", IssueDate: "2026-03-01", EnableDate: "2026-02-01"),
                     new ApiEndpoints.AccessEmployeeRequest("E-API-003", "重複卡號"),
                     new ApiEndpoints.AccessEmployeeRequest("E-API-004", "甲", DepartmentId: 999999),
                     new ApiEndpoints.AccessEmployeeRequest("", "甲"),
                     new ApiEndpoints.AccessEmployeeRequest("E-API-004", ""),
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/employees", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var badPatch = await client.PatchAsJsonAsync(
            $"/api/access/employees/{id}",
            new ApiEndpoints.AccessEmployeeUpdateRequest(EnableDate: "2025-12-31"));
        Assert.Equal(HttpStatusCode.BadRequest, badPatch.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessEmployeeBody>>("/api/access/employees");
        var current = rows!.Single(e => e.Id == id);
        Assert.Equal("E-API-003", current.CardNo);
        Assert.Equal("陳大文", current.Name);
        Assert.Equal("2026-03-01", current.IssueDate);
        Assert.Null(current.EnableDate);
    }

    [Fact]
    public async Task DELETE會移除人員並寫稽核且不存在回404()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/employees",
            new ApiEndpoints.AccessEmployeeRequest("E-API-005", "刪除測試"));
        var id = (await created.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

        var deleted = await client.DeleteAsync($"/api/access/employees/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/employees/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessEmployeeBody>>("/api/access/employees");
        Assert.DoesNotContain(rows!, e => e.Id == id);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.employee.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.employee.delete" && e.TargetId == id);
    }
}
