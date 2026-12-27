using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 樓層權限接進放行判定（§275）：樓層不允許時拒絕並回 floor-not-permitted、允許時照常放行、
/// 沒帶樓層參數不套用、不管制時段優先於樓層、門權限拒絕排在樓層之前。
/// </summary>
public class AccessDecisionFloorTests
{
    private static DateTime T(int day) => new(2026, 12, day, 8, 0, 0, DateTimeKind.Utc);

    private static AccessDoor Door(bool compareCard = false, bool compareTimezone = false, bool compareValidity = false) =>
        new(1, 1, 1, "前門", "In", true, compareCard, compareTimezone, compareValidity);

    private static AccessCard Card(bool enabled = true) => new(1, "00012345", "王小明", null, null, enabled);

    [Fact]
    public void 樓層權限不允許時拒絕並回樓層理由碼()
    {
        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), cardFloorAllowed: false);

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.FloorNotPermitted, result.Reason);
        Assert.Equal(AccessDecision.CodeFloorNotPermitted, result.ReasonCode);
        Assert.Equal("floor-not-permitted", result.ReasonCode);
    }

    [Fact]
    public void 樓層權限允許時照常放行()
    {
        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), cardFloorAllowed: true);

        Assert.True(result.Granted);
        Assert.Equal(AccessDenyReason.None, result.Reason);
        Assert.Equal(AccessDecision.CodeGranted, result.ReasonCode);
    }

    [Fact]
    public void 沒帶樓層參數時不受樓層限制且門權限拒絕排在樓層之前()
    {
        var unrestricted = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), cardFloorAllowed: null);
        Assert.True(unrestricted.Granted);

        var doorFirst = AccessDecision.Evaluate(
            Card(),
            Door(compareCard: true),
            T(15),
            cardDoorAllowed: false,
            cardFloorAllowed: false);
        Assert.False(doorFirst.Granted);
        Assert.Equal(AccessDenyReason.NotPermitted, doorFirst.Reason);
        Assert.Equal(AccessDecision.CodeNotPermitted, doorFirst.ReasonCode);
    }

    [Fact]
    public void 不管制時段優先於樓層權限()
    {
        var freeWindows = new List<AccessTimeWindow>
        {
            new(127, 0, 24 * 60),
        };

        var result = AccessDecision.Evaluate(
            Card(),
            Door(compareCard: true),
            T(15),
            cardFloorAllowed: false,
            freeAccessWindows: freeWindows);

        Assert.True(result.Granted);
        Assert.Equal(AccessDecision.CodeFreeAccess, result.ReasonCode);
    }
}
