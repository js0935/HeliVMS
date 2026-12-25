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

    private static AccessTimeWindow Window(int daysMask, int start, int end) => new(daysMask, start, end);

    // 2026-12-21 是週一（DaysMask bit0）。
    private static DateTime Monday(int hour, int minute = 0) => new(2026, 12, 21, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void 比對時間區時在時段內放行()
    {
        var windows = new[] { Window(0b0000001, 8 * 60, 18 * 60) };

        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true, compareTimezone: true), Monday(9), windows);

        Assert.True(result.Granted);
        Assert.Equal(AccessDecision.CodeGranted, result.ReasonCode);
    }

    [Fact]
    public void 比對時間區時在時段外拒絕outside_time_window()
    {
        var windows = new[] { Window(0b0000001, 8 * 60, 18 * 60) };

        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true, compareTimezone: true), Monday(20), windows);

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.OutsideTimeWindow, result.Reason);
        Assert.Equal(AccessDecision.CodeOutsideTimeWindow, result.ReasonCode);
    }

    [Fact]
    public void 比對時間區時非時段的星期不匹配()
    {
        var windows = new[] { Window(0b0000001, 8 * 60, 18 * 60) };

        // 2026-12-22 是週二，遮罩只有週一。
        var result = AccessDecision.Evaluate(
            Card(),
            Door(compareCard: true, compareTimezone: true),
            new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc),
            windows);

        Assert.False(result.Granted);
        Assert.Equal(AccessDecision.CodeOutsideTimeWindow, result.ReasonCode);
    }

    [Fact]
    public void 跨午夜的時段在午夜後仍算在時段內()
    {
        // 週一 22:00 → 週二 06:00（EndMinute < StartMinute）。
        var windows = new[] { Window(0b0000001, 22 * 60, 6 * 60) };

        var result = AccessDecision.Evaluate(
            Card(),
            Door(compareCard: true, compareTimezone: true),
            new DateTime(2026, 12, 22, 2, 0, 0, DateTimeKind.Utc),
            windows);

        Assert.True(result.Granted);
    }

    [Fact]
    public void 比對時間區時假日的整天拒絕holiday()
    {
        var windows = new[] { Window(0b1111111, 0, 1440) };
        var holidays = new HashSet<DateOnly> { new(2026, 12, 21) };

        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true, compareTimezone: true), Monday(9), windows, holidays);

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.Holiday, result.Reason);
        Assert.Equal(AccessDecision.CodeHoliday, result.ReasonCode);
    }

    [Fact]
    public void 比對時間區時會用utcOffset換算當地時間()
    {
        var windows = new[] { Window(0b0000001, 8 * 60, 18 * 60) };

        // 01:00 UTC + 8 小時 = 當地 09:00（週一）→ 在時段內。
        var result = AccessDecision.Evaluate(
            Card(),
            Door(compareCard: true, compareTimezone: true),
            Monday(1),
            windows,
            utcOffset: TimeSpan.FromHours(8));

        Assert.True(result.Granted);
    }

    [Fact]
    public void 比對時間區但門沒綁時段群組時拒絕timezone_unavailable()
    {
        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true, compareTimezone: true), Monday(9), []);

        Assert.False(result.Granted);
        Assert.Equal(AccessDecision.CodeTimezoneUnavailable, result.ReasonCode);
    }

    [Fact]
    public void 權限矩陣不允許時拒絕not_permitted()
    {
        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), cardDoorAllowed: false);

        Assert.False(result.Granted);
        Assert.Equal(AccessDenyReason.NotPermitted, result.Reason);
        Assert.Equal(AccessDecision.CodeNotPermitted, result.ReasonCode);
    }

    [Fact]
    public void 權限矩陣允許或沒有資料時照其他規則判定()
    {
        var allowed = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), cardDoorAllowed: true);
        var noData = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), cardDoorAllowed: null);

        Assert.True(allowed.Granted);
        Assert.Equal(AccessDecision.CodeGranted, allowed.ReasonCode);
        Assert.True(noData.Granted);
    }

    [Fact]
    public void 不管制時段內一律放行並回free_access()
    {
        var freeWindows = new[] { Window(0b0000001, 12 * 60, 13 * 60) };

        var result = AccessDecision.Evaluate(
            null,
            Door(compareCard: true, compareTimezone: true),
            Monday(12, 30),
            windows: [],
            cardDoorAllowed: false,
            freeAccessWindows: freeWindows);

        Assert.True(result.Granted);
        Assert.Equal(AccessDecision.CodeFreeAccess, result.ReasonCode);
    }

    [Fact]
    public void 不管制時段外照原本規則判定()
    {
        var freeWindows = new[] { Window(0b0000001, 12 * 60, 13 * 60) };

        var result = AccessDecision.Evaluate(
            null,
            Door(compareCard: true),
            Monday(9),
            cardDoorAllowed: null,
            freeAccessWindows: freeWindows);

        Assert.False(result.Granted);
        Assert.Equal(AccessDecision.CodeUnknownCard, result.ReasonCode);
    }

    [Fact]
    public void 沒有不管制時段時不影響判定()
    {
        var result = AccessDecision.Evaluate(Card(), Door(compareCard: true), T(15), freeAccessWindows: []);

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
