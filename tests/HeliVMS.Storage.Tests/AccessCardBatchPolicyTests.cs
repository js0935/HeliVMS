using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 卡片批次延長規則（§191，與 §183 API 同口徑）：天數範圍 1–3650、新到期日＝max(now, 原到期日)+days、
/// 沒設到期日回 null（該筆失敗，不偷偷加上限）。
/// </summary>
public sealed class AccessCardBatchPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 延長天數範圍為一到三六五零()
    {
        Assert.True(AccessCardBatchPolicy.IsValidExtendDays(1));
        Assert.True(AccessCardBatchPolicy.IsValidExtendDays(3650));
        Assert.False(AccessCardBatchPolicy.IsValidExtendDays(0));
        Assert.False(AccessCardBatchPolicy.IsValidExtendDays(-1));
        Assert.False(AccessCardBatchPolicy.IsValidExtendDays(3651));
    }

    [Fact]
    public void 未過期往後加已過期從現在起算無到期日回空()
    {
        Assert.Equal(Now.AddDays(40), AccessCardBatchPolicy.ExtendTo(Now.AddDays(10), Now, 30));
        Assert.Equal(Now.AddDays(30), AccessCardBatchPolicy.ExtendTo(Now.AddDays(-5), Now, 30));
        Assert.Null(AccessCardBatchPolicy.ExtendTo(null, Now, 30));
    }
}
