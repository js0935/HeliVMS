using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §266：A4 frmAdvanced 六項表單的 API 契約（PATCH /api/access/doors/{id}/params 只改六欄、
/// 其餘欄位保留、稽核與驗證）與 B9 替代「合併查詢」（GET /api/access/inquiry 與 CSV）。
/// 每個測試用獨立 ApiFactory（獨立 DB），避免人員卡號唯一鍵與事件累積互相影響。
/// </summary>
public sealed class AccessInquiryApiTests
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

    private sealed record ParamsBody(
        int OpenSecCode,
        string OpCard,
        int RepeatCardTime,
        int KeypadLock,
        int CustomMessage,
        int AntiPassbackClear,
        int AutoClearHours,
        int LcdShowEmpId,
        int AdvancedTimeSignal);

    private sealed record InquiryRow(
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
        string? DepartmentName);

    private sealed record InquiryBody(int Limit, bool Truncated, List<InquiryRow> Rows);

    [Fact]
    public async Task 進階設定PATCH只改六欄其餘保留並寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("進階控制器", "192.168.1.50");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門");
        }

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/params",
            new
            {
                keypadLock = 1,
                customMessage = 1,
                antiPassbackClear = 1,
                autoClearHours = 12,
                lcdShowEmpId = 1,
                advancedTimeSignal = 1,
            });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var got = await client.GetFromJsonAsync<ParamsBody>($"/api/access/doors/{doorId}/params");
        Assert.Equal(1, got!.KeypadLock);
        Assert.Equal(1, got.CustomMessage);
        Assert.Equal(1, got.AntiPassbackClear);
        Assert.Equal(12, got.AutoClearHours);
        Assert.Equal(1, got.LcdShowEmpId);
        Assert.Equal(1, got.AdvancedTimeSignal);
        Assert.Equal(10, got.OpenSecCode);
        Assert.Equal("card_only", got.OpCard);
        Assert.Equal(5, got.RepeatCardTime);

        using (var store = Store(factory))
        {
            var audit = new AuditLogRepository(store).List(new AuditLogQuery { Action = "access.door.params" });
            Assert.Contains(audit, a => a.TargetId == doorId
                && a.Detail!.Contains("advancedKeypad=1")
                && a.Detail.Contains("autoClear=12")
                && a.Detail.Contains("advTimeSignal=1"));
        }
    }

    [Fact]
    public async Task 進階設定自動清除小時數超界回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long doorId;
        using (var store = Store(factory))
        {
            var deviceId = new AccessDeviceRepository(store).Add("進階控制器2", "192.168.1.51");
            doorId = new AccessDoorRepository(store).Add(deviceId, 1, "後門");
        }

        var response = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/params",
            new { autoClearHours = 1000 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("自動清除小時數", await response.Content.ReadAsStringAsync());
    }

    private static (long DeviceId, long DoorId, long DeptA, long DeptB) SeedInquiry(ApiFactory factory)
    {
        using var store = Store(factory);
        var deviceId = new AccessDeviceRepository(store).Add("查詢控制器", "192.168.1.60");
        var doorId = new AccessDoorRepository(store).Add(deviceId, 3, "查詢門");
        var employees = new AccessEmployeeRepository(store);
        var deptA = employees.AddDepartment("資訊部");
        var deptB = employees.AddDepartment("業務部");
        employees.Add("1001", "王小明", empId: "E001", departmentId: deptA);
        employees.Add("2002", "陳大文", empId: "E002", departmentId: deptB);
        var events = new DoorEventRepository(store);
        var baseTime = DateTime.UtcNow.AddMinutes(-10);
        events.Insert((int)deviceId, (int)doorId, "1001", "In", true, "ok", baseTime);
        events.Insert((int)deviceId, (int)doorId, "2002", "Out", false, "expired", baseTime.AddMinutes(1));
        events.Insert((int)deviceId, (int)doorId, "1001", "Out", true, "ok", baseTime.AddMinutes(2));
        return (deviceId, doorId, deptA, deptB);
    }

    [Fact]
    public async Task 合併查詢會依條件過濾並帶出人員部門與截斷()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var (deviceId, doorId, deptA, deptB) = SeedInquiry(factory);

        var all = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}");
        Assert.Equal(3, all!.Rows.Count);
        Assert.False(all.Truncated);
        Assert.Contains(all.Rows, r => r.CardNo == "1001" && r.EmployeeName == "王小明" && r.DepartmentName == "資訊部");
        Assert.Contains(all.Rows, r => r.CardNo == "2002" && r.EmpId == "E002" && !r.Granted);
        Assert.All(all.Rows, r => Assert.Equal("查詢門", r.DoorName));

        var byDept = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&departmentId={deptB}");
        Assert.Single(byDept!.Rows);
        Assert.Equal("2002", byDept.Rows[0].CardNo);

        var byName = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&employee=%E5%B0%8F%E6%98%8E");
        Assert.Equal(2, byName!.Rows.Count);

        var byEmpId = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&empId=E002");
        Assert.Single(byEmpId!.Rows);

        var byCard = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&cardNo=2002");
        Assert.Single(byCard!.Rows);

        var denied = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&granted=false");
        Assert.Single(denied!.Rows);
        Assert.Equal("expired", denied.Rows[0].Reason);

        var direction = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&direction=Out");
        Assert.Equal(2, direction!.Rows.Count);

        var door = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?doorId={doorId}&limit=2");
        Assert.Equal(2, door!.Rows.Count);
        Assert.True(door.Truncated);
        Assert.Equal(2, door.Limit);

        var empty = await client.GetFromJsonAsync<InquiryBody>($"/api/access/inquiry?deviceId={deviceId}&departmentId={deptA}&granted=false");
        Assert.Empty(empty!.Rows);
    }

    [Fact]
    public async Task 合併查詢不合法方向與上限回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var badDirection = await client.GetAsync("/api/access/inquiry?direction=Sideways");
        Assert.Equal(HttpStatusCode.BadRequest, badDirection.StatusCode);
        Assert.Contains("In 或 Out", await badDirection.Content.ReadAsStringAsync());

        var badLimitLow = await client.GetAsync("/api/access/inquiry?limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, badLimitLow.StatusCode);

        var badLimitHigh = await client.GetAsync("/api/access/inquiry?limit=501");
        Assert.Equal(HttpStatusCode.BadRequest, badLimitHigh.StatusCode);
    }

    [Fact]
    public async Task 合併查詢CSV帶BOM標題列與資料()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var (deviceId, _, _, _) = SeedInquiry(factory);

        var response = await client.GetAsync($"/api/access/inquiry/csv?deviceId={deviceId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 3);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
        var text = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.StartsWith("時間(UTC),卡號,方向,結果,原因,門,控制器,員工編號,姓名,部門", lines[0]);
        Assert.Contains(lines, l => l.Contains("1001") && l.Contains("王小明") && l.Contains("資訊部") && l.Contains("放行"));
        Assert.Contains(lines, l => l.Contains("2002") && l.Contains("陳大文") && l.Contains("拒絕"));
    }
}
