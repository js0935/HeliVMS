using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 一進一出（反潛回）與重複讀卡間隔（§96）：兩者都是純函式，狀態由呼叫端給。
/// 一進一出＝同一張卡在同一個範圍內不能連續同方向；重複讀卡＝間隔內重刷只算一次。
/// </summary>
public class AccessGuardTests
{
    private static DateTime T(int second) => new(2026, 12, 26, 9, 0, second, DateTimeKind.Utc);

    [Fact]
    public void 沒有開啟一進一出時一律放行()
    {
        var result = AccessAntiPassback.Evaluate(false, "In", "In", "door-1", "door-1");

        Assert.True(result.Granted);
        Assert.Equal(AccessDecision.CodeGranted, result.ReasonCode);
    }

    [Fact]
    public void 第一次刷卡沒有上次紀錄時放行()
    {
        var result = AccessAntiPassback.Evaluate(true, null, "In", null, "door-1");

        Assert.True(result.Granted);
    }

    [Fact]
    public void 上一次是In這次又要In時拒絕anti_passback()
    {
        var result = AccessAntiPassback.Evaluate(true, "In", "in", "door-1", "door-1");

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.AntiPassback, result.Reason);
        Assert.Equal(AccessAntiPassback.CodeAntiPassback, result.ReasonCode);
    }

    [Fact]
    public void In之後Out放行()
    {
        var result = AccessAntiPassback.Evaluate(true, "In", "Out", "door-1", "door-1");

        Assert.True(result.Granted);
    }

    [Fact]
    public void 單門模式下不同門的紀錄不算同一個範圍()
    {
        var result = AccessAntiPassback.Evaluate(true, "In", "In", "door-1", "door-2", multiDoor: false);

        Assert.True(result.Granted);
    }

    [Fact]
    public void 多門模式下不同門共用同一份狀態()
    {
        var result = AccessAntiPassback.Evaluate(true, "In", "In", "door-1", "door-2", multiDoor: true);

        Assert.False(result.Granted);
        Assert.Equal(AccessAntiPassback.CodeAntiPassback, result.ReasonCode);
    }

    [Fact]
    public void 方向不明時不擋()
    {
        var result = AccessAntiPassback.Evaluate(true, "In", "sideways", "door-1", "door-1");

        Assert.True(result.Granted);
    }

    [Fact]
    public void 重複讀卡未啟用時不擋()
    {
        var result = AccessRepeatCardGate.Evaluate(false, TimeSpan.FromSeconds(5), T(1), T(2));

        Assert.True(result.Granted);
    }

    [Fact]
    public void 第一次刷卡沒有上次時間時放行()
    {
        var result = AccessRepeatCardGate.Evaluate(true, TimeSpan.FromSeconds(5), null, T(1));

        Assert.True(result.Granted);
    }

    [Fact]
    public void 間隔內重刷拒絕repeat_card()
    {
        var result = AccessRepeatCardGate.Evaluate(true, TimeSpan.FromSeconds(5), T(1), T(3));

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.RepeatCard, result.Reason);
        Assert.Equal(AccessRepeatCardGate.CodeRepeatCard, result.ReasonCode);
    }

    [Fact]
    public void 超過間隔後放行()
    {
        var result = AccessRepeatCardGate.Evaluate(true, TimeSpan.FromSeconds(5), T(1), T(7));

        Assert.True(result.Granted);
    }

    [Fact]
    public void 間隔為零時不擋()
    {
        var result = AccessRepeatCardGate.Evaluate(true, TimeSpan.Zero, T(1), T(1));

        Assert.True(result.Granted);
    }
}
