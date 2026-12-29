using System.Globalization;
using System.Text.Json;

namespace HeliVMS.Storage;

/// <summary>
/// 樓層參數規劃（§338 門禁重設計 P4 延伸）：把樓層群組、樓層名稱、電梯樓層對應與卡片樓層綁定彙整成一份規劃，
/// 可存成 <c>floors</c> 類別草稿並以 <c>set_floor_params</c> 命令建立待硬體下發工作（不送硬體）。
/// </summary>
public sealed record AccessFloorPlan(
    long DeviceId,
    IReadOnlyList<AccessElevator> Elevators,
    IReadOnlyList<AccessFloorRelay> Relays,
    IReadOnlyList<AccessDoorElevator> DoorElevators,
    int CardFloorBindings,
    AccessParameterDraft? Draft);

/// <summary>樓層參數下發結果（§338）：草稿＋逐筆 pending-hardware 工作。</summary>
public sealed record AccessFloorPlanApplyResult(
    string Status,
    int FloorCount,
    int DoorCount,
    AccessParameterDraft Draft,
    AccessDownloadJobDetail Job);

/// <summary>樓層參數規劃純函式（§338）：把規劃轉成草稿 JSON。</summary>
public static class AccessFloorPlanRules
{
    public static string BuildPayload(AccessFloorPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var payload = new
        {
            elevators = plan.Elevators.Select(static e => new
            {
                elevatorNo = e.ElevatorNo,
                name = e.Name,
                access = e.Access,
                uploadCode = e.UploadCode,
            }).ToList(),
            relays = plan.Relays.Select(static r => new { relayId = r.RelayId, name = r.Name }).ToList(),
            doorElevators = plan.DoorElevators.Select(static d => new
            {
                doorId = d.DoorId,
                doorAddress = d.DoorAddress,
                doorName = d.DoorName,
                elevatorNo = d.ElevatorNo,
            }).ToList(),
            cardFloorBindings = plan.CardFloorBindings,
        };
        return JsonSerializer.Serialize(payload);
    }
}

/// <summary>
/// 樓層參數規劃服務（§338）：讀取某控制器的樓層規劃、存 <c>floors</c> 草稿、建立 <c>set_floor_params</c> 下發工作。
/// 工作一律 pending-hardware（待實機封包確認），不實際下發硬體。
/// </summary>
public sealed class AccessFloorPlanService
{
    private readonly AccessDeviceRepository _devices;
    private readonly AccessElevatorRepository _elevators;
    private readonly AccessDoorRepository _doors;
    private readonly AccessCardFloorRepository _cardFloors;
    private readonly AccessParameterDraftRepository _drafts;
    private readonly AccessDownloadJobRepository _jobs;

    public AccessFloorPlanService(SqliteStore store)
    {
        _devices = new AccessDeviceRepository(store);
        _elevators = new AccessElevatorRepository(store);
        _doors = new AccessDoorRepository(store);
        _cardFloors = new AccessCardFloorRepository(store);
        _drafts = new AccessParameterDraftRepository(store);
        _jobs = new AccessDownloadJobRepository(store);
    }

    /// <summary>取得控制器的樓層規劃（裝置不存在丟 ArgumentException）。</summary>
    public AccessFloorPlan GetPlan(long deviceId)
    {
        if (_devices.Get(deviceId) is null)
        {
            throw new ArgumentException($"找不到控制器 {deviceId}。", nameof(deviceId));
        }

        var doorIds = _doors.ListByDevice(deviceId).Select(static d => d.Id).ToHashSet();
        var doorElevators = _elevators.ListDoorElevators()
            .Where(d => doorIds.Contains(d.DoorId))
            .ToList();
        return new AccessFloorPlan(
            deviceId,
            _elevators.ListElevators(),
            _elevators.ListRelays(),
            doorElevators,
            _cardFloors.List().Count,
            _drafts.Get(deviceId, AccessParameterCategories.Floors));
    }

    /// <summary>儲存 floors 草稿並建立 set_floor_params 下發工作（逐筆 pending-hardware）。</summary>
    public AccessFloorPlanApplyResult Apply(long deviceId, string? actor)
    {
        var plan = GetPlan(deviceId);
        var draft = _drafts.Save(deviceId, AccessParameterCategories.Floors, AccessFloorPlanRules.BuildPayload(plan), actor);
        var items = plan.DoorElevators
            .Select(static d => new AccessCommandItemInput(d.DoorAddress.ToString("00", CultureInfo.InvariantCulture), null, null))
            .ToList();
        var job = _jobs.CreateJob(
            deviceId,
            AccessCommandTypes.SetFloorParams,
            items.Count > 0 ? items : null,
            actor,
            "樓層參數下發待實機封包確認");
        return new AccessFloorPlanApplyResult("pending-hardware", plan.Elevators.Count, plan.DoorElevators.Count, draft, job);
    }
}
