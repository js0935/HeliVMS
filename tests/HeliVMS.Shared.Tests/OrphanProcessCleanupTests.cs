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

    [Fact]
    public void 名稱正規化會去掉目錄與副檔名且不分大小寫()
    {
        var names = OrphanProcessCleanup.NormalizeNames(
            ["C:\\tools\\FFMPEG.EXE", "ffprobe", "  ", "", "ffmpeg"]);

        Assert.Equal(2, names.Count);
        Assert.Contains("ffmpeg", names);
        Assert.Contains("ffprobe", names);
        Assert.Empty(OrphanProcessCleanup.NormalizeNames(null));
    }

    [Fact]
    public void 快照清掃只砍名稱相符且該砍的孤兒()
    {
        // 目前行程 500；活著的行程：500（自己）、600（服務）。
        var entries = new (int Pid, int ParentPid, string Name)[]
        {
            (500, 1, "HeliVMS.Agent.exe"),      // 自己：不砍
            (600, 500, "ffmpeg.exe"),            // 自己的子行程：砍
            (601, 9999, "FFMPEG.EXE"),           // 父行程已死：砍（不分大小寫）
            (602, 600, "ffmpeg.exe"),            // 服務錄影中的：不砍
            (603, 9999, "notepad.exe"),          // 名稱不符：不砍
            (604, 0, "ffprobe.exe"),             // 父 PID 0：砍
            (605, 9999, "C:\\bin\\ffprobe.exe"), // 路徑前綴：仍比對副檔名前的檔名
        };
        var killed = new List<int>();

        var count = OrphanProcessCleanup.KillOrphansFromSnapshot(
            entries,
            currentPid: 500,
            OrphanProcessCleanup.NormalizeNames(["ffmpeg", "ffprobe"]),
            killed.Add);

        Assert.Equal(4, count);
        Assert.Equal([600, 601, 604, 605], killed.Order().ToArray());
    }

    [Fact]
    public void 終止某個行程失敗時不影響其他行程計數()
    {
        var entries = new (int Pid, int ParentPid, string Name)[]
        {
            (700, 9999, "ffmpeg.exe"),
            (701, 9999, "ffmpeg.exe"),
        };
        var killed = new List<int>();

        var count = OrphanProcessCleanup.KillOrphansFromSnapshot(
            entries,
            currentPid: 500,
            OrphanProcessCleanup.NormalizeNames(["ffmpeg"]),
            pid =>
            {
                if (pid == 700)
                {
                    throw new InvalidOperationException("行程已結束");
                }

                killed.Add(pid);
            });

        Assert.Equal(1, count);
        Assert.Equal([701], killed);
    }

    [Fact]
    public void 空快照或空名稱清單回零且不呼叫終止動作()
    {
        var called = false;
        void Kill(int _) => called = true;

        Assert.Equal(0, OrphanProcessCleanup.KillOrphansFromSnapshot([], 500, new HashSet<string> { "ffmpeg" }, Kill));
        Assert.Equal(0, OrphanProcessCleanup.KillOrphansFromSnapshot([(700, 9999, "ffmpeg.exe")], 500, new HashSet<string>(), Kill));
        Assert.False(called);
    }

    [Fact]
    public void 空參數會丟ArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => OrphanProcessCleanup.KillOrphansFromSnapshot(null!, 500, new HashSet<string>(), _ => { }));
        Assert.Throws<ArgumentNullException>(() => OrphanProcessCleanup.KillOrphansFromSnapshot([], 500, null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => OrphanProcessCleanup.KillOrphansFromSnapshot([], 500, new HashSet<string> { "ffmpeg" }, null!));
    }
}
