using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 電腦端放行判定（§94）：依門的比對設定決定放行或拒絕，並回傳穩定的原因碼。
/// 預設全部不比對＝沿用舊行為（放行）；開啟比對卻沒有規則（時間區）時一律拒絕（fail-closed）。
/// </summary>
public class AccessDecisionTests
{
    private static DateTime T(int day) => new(2026, 12, day, 8, 0, 0, DateTimeKind.Utc);

    private static AccessDoor Door(bool compareCard = false, bool compareTimezone = false, bool compareValidity = false) =>
        new(1, 1, 1, "前門", "In", true, compareCard, compareTimezone, compareValidity);

    private static AccessCard Card(bool enabled = true, DateTime? from = null, DateTime? to = null) =>
        new(1, "00012345", "王小明", from, to, enabled);

    [Fact]
    public void 全部不比對時一律放行且原因為no_compare()
    {
        var result = AccessDecision.Evaluate(null, Door(), T(15));

        Assert.True(result.Granted);
        Assert.Equal(AccessDenyReason.None, result.Reason);
        Assert.Equal(AccessDecision.CodeNoCompare, result.ReasonCode);
    }

    [Fact]
    public void 比對卡號但名冊裡沒有這張卡時拒絕unknown_card()
    {
        var result = AccessDecision.Evaluate(null, Door(compareCard: true), T(15));

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.UnknownCard, result.Reason);
        Assert.Equal(AccessDecision.CodeUnknownCard, result.ReasonCode);
    }

    [Fact]
    public void 停用的卡號被拒絕card_disabled()
    {
        var result = AccessDecision.Evaluate(Card(enabled: false), Door(compareCard: true), T(15));

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.CardDisabled, result.Reason);
        Assert.Equal(AccessDecision.CodeCardDisabled, result.ReasonCode);
    }

    [Fact]
    public void 比對有效日期時未到起日拒絕not_yet_valid()
    {
        var result = AccessDecision.Evaluate(Card(from: T(20)), Door(compareValidity: true), T(15));

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.NotYetValid, result.Reason);
        Assert.Equal(AccessDecision.CodeNotYetValid, result.ReasonCode);
    }

    [Fact]
    public void 比對有效日期時已過迄日拒絕expired()
    {
        var result = AccessDecision.Evaluate(Card(to: T(10)), Door(compareValidity: true), T(15));

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.Expired, result.Reason);
        Assert.Equal(AccessDecision.CodeExpired, result.ReasonCode);
    }

    [Fact]
    public void 不比對有效日期時過期的卡仍放行()
    {
        var result = AccessDecision.Evaluate(Card(to: T(10)), Door(compareCard: true), T(15));

        Assert.True(result.Granted);
        Assert.Equal(AccessDecision.CodeGranted, result.ReasonCode);
    }

    [Fact]
    public void 比對卡號且卡號在有效期內放行()
    {
        var result = AccessDecision.Evaluate(Card(from: T(1), to: T(31)), Door(compareCard: true, compareValidity: true), T(15));

        Assert.True(result.Granted);
        Assert.Equal(AccessDecision.CodeGranted, result.ReasonCode);
    }

    [Fact]
    public void 開啟比對時間區但目前沒有規則時拒絕timezone_unavailable()
    {
        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true, compareTimezone: true), T(15));

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.TimezoneNotConfigured, result.Reason);
        Assert.Equal(AccessDecision.CodeTimezoneUnavailable, result.ReasonCode);
    }
}
