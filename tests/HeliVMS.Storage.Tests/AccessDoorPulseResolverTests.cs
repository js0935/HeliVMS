using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §147 門禁 DO 橋接的脈衝秒數優先順序：規則的輸出秒數優先；規則沒設（0／負）才用門的開門時間；
/// 兩者都沒有就回 0（維持舊行為：不排自動復歸）。
/// </summary>
public sealed class AccessDoorPulseResolverTests
{
    [Fact]
    public void 規則有設定秒數時以規則為準()
    {
        Assert.Equal(3, AccessDoorPulseResolver.Resolve(3, 30));
        Assert.Equal(3600, AccessDoorPulseResolver.Resolve(3600, 5));
    }

    [Fact]
    public void 規則沒設定秒數時用門的開門時間()
    {
        Assert.Equal(30, AccessDoorPulseResolver.Resolve(0, 30));
        Assert.Equal(30, AccessDoorPulseResolver.Resolve(-5, 30));
    }

    [Fact]
    public void 規則與門都沒有秒數時回零()
    {
        Assert.Equal(0, AccessDoorPulseResolver.Resolve(0, null));
        Assert.Equal(0, AccessDoorPulseResolver.Resolve(0, 0));
    }
}
