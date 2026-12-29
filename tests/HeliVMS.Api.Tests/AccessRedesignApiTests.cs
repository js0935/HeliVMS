using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §330 門禁重設計 P1：新端點 /api/access/models（型號能力表）與 /api/access/records/query
/// （今日／全部＋卡號／部門篩選，回傳開門狀態與進出狀況）。
/// </summary>
public sealed class AccessRedesignApiTests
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

    private sealed record ModelBody(
        string Model,
        string Family,
        int CardDigits,
        List<string> CompareModes,
        List<string> TimeZoneTypes,
        List<string> DirectionModes,
        string Notes);

    private sealed record RecordRow(
        long EventId,
        string OccurredAtUtc,
        string CardNo,
        string Direction,
        bool Granted,
        string Reason,
        long DoorId,
        string? DoorName,
        long DeviceId,
        string? DeviceName,
        string? EmpId,
        string? EmployeeName,
        string? DepartmentName,
        string OpenStatus);

    private sealed record RecordQueryBody(string Scope, int Limit, bool Truncated, List<RecordRow> Rows);

    [Fact]
    public async Task 型號能力表端點回傳原軟體型號與能力欄位()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var models = await client.GetFromJsonAsync<List<ModelBody>>("/api/access/models");

        Assert.NotNull(models);
        Assert.Contains(models!, m => m.Model == "PP6750V" && m.Family.Contains("6750V"));
        Assert.Contains(models!, m => m.Model == "PP36");
        var pp3702 = models!.Single(m => m.Model == "PP3702");
        Assert.Equal(8, pp3702.CardDigits);
        Assert.Contains("device", pp3702.CompareModes);
        Assert.Contains("computer", pp3702.CompareModes);
        Assert.Contains("access", pp3702.TimeZoneTypes);
        Assert.Contains("auto_switch", pp3702.TimeZoneTypes);
        Assert.Contains("chime", pp3702.TimeZoneTypes);
        Assert.Contains("free", pp3702.TimeZoneTypes);
        Assert.Contains("card_in_reader_exit", pp3702.DirectionModes);
    }

    [Fact]
    public async Task 記錄查詢端點支援今日全部與卡號部門篩選並回開門狀態()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        long deptB;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("重設計控制器", "192.168.1.70");
            var doorId = new AccessDoorRepository(store).Add(deviceId, 2, "大門");
            var employees = new AccessEmployeeRepository(store);
            var deptA = employees.AddDepartment("資訊部");
            deptB = employees.AddDepartment("業務部");
            employees.Add("3001", "王小明", empId: "E101", departmentId: deptA);
            employees.Add("4002", "陳大文", empId: "E102", departmentId: deptB);
            var events = new DoorEventRepository(store);
            var now = DateTime.UtcNow.AddMinutes(-5);
            events.Insert((int)deviceId, (int)doorId, "3001", "In", true, "ok", now);
            events.Insert((int)deviceId, (int)doorId, "4002", "Out", false, "expired", now.AddMinutes(1));
        }

        var today = await client.GetFromJsonAsync<RecordQueryBody>("/api/access/records/query?scope=today");
        Assert.NotNull(today);
        Assert.Equal("today", today!.Scope);
        Assert.Equal(2, today.Rows.Count);
        Assert.Contains(today.Rows, r => r.CardNo == "3001" && r.OpenStatus == "open" && r.Direction == "In" && r.EmployeeName == "王小明" && r.DepartmentName == "資訊部");
        Assert.Contains(today.Rows, r => r.CardNo == "4002" && r.OpenStatus == "denied" && r.Direction == "Out" && r.Reason == "expired");

        var byCard = await client.GetFromJsonAsync<RecordQueryBody>("/api/access/records/query?scope=all&card=3001");
        Assert.Single(byCard!.Rows);
        Assert.Equal("3001", byCard.Rows[0].CardNo);

        var byDept = await client.GetFromJsonAsync<RecordQueryBody>($"/api/access/records/query?scope=all&departmentId={deptB}");
        Assert.Single(byDept!.Rows);
        Assert.Equal("4002", byDept.Rows[0].CardNo);
    }

    [Fact]
    public async Task 記錄查詢不合法方向與上限回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var badDirection = await client.GetAsync("/api/access/records/query?direction=Sideways");
        Assert.Equal(HttpStatusCode.BadRequest, badDirection.StatusCode);
        Assert.Contains("In 或 Out", await badDirection.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/records/query?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/access/records/query?limit=501")).StatusCode);
    }
}
