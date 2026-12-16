using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 孤兒行程清掃的判斷（<see cref="OrphanProcessCleanup.ShouldKill"/>）。
/// </summary>
/// <remarks>
/// 現場（2026-12-16）：桌面 App 開關時「按名字全殺」ffmpeg，把服務（HeliVMS.Agent）正在錄的
/// 12 路 ffmpeg 一起砍掉；服務停止時則留下 13 個父行程已死的孤兒繼續寫 .tmp。
/// 這裡釘住：父行程還活著的別人的子行程不能殺、自己的子行程要殺、父行程已死的是孤兒要殺。
/// </remarks>
public class OrphanProcessCleanupTests
{
    [Fact]
    public void 父行程還活著的其他行程不會被清掉()
    {
        var alive = new HashSet<int> { 1000, 2000 };

        Assert.False(OrphanProcessCleanup.ShouldKill(parentPid: 1000, currentPid: 2000, alive));
    }

    [Fact]
    public void 父行程已不存在的是孤兒會被清掉()
    {
        var alive = new HashSet<int> { 1000, 2000 };

        Assert.True(OrphanProcessCleanup.ShouldKill(parentPid: 9999, currentPid: 2000, alive));
    }

    [Fact]
    public void 本行程自己的子行程會被清掉()
    {
        var alive = new HashSet<int> { 1000, 2000 };

        Assert.True(OrphanProcessCleanup.ShouldKill(parentPid: 2000, currentPid: 2000, alive));
    }

    [Fact]
    public void 父PID為零視為孤兒()
    {
        var alive = new HashSet<int> { 1000 };

        Assert.True(OrphanProcessCleanup.ShouldKill(parentPid: 0, currentPid: 1000, alive));
    }

    [Fact]
    public void 沒有任何名稱時不清掃也不丟例外()
    {
        Assert.Equal(0, OrphanProcessCleanup.KillOrphans());
        Assert.Equal(0, OrphanProcessCleanup.KillOrphans(Array.Empty<string>()));
    }
}
