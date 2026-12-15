using HeliVMS.Shared;
using Xunit;

namespace HeliVMS.Shared.Tests;

/// <summary>
/// 多螢幕鏡像牆的派置（<see cref="MirrorWindowPlanner"/>）。
///
/// <para>
/// 這裡釘住的每一條都是「只有實機拔插才會發現」的行為：兩個窗挑到同一個螢幕、記住的螢幕被
/// 換了編號、拔掉一面之後回退到主螢幕蓋住主牆。桌面端沒有 WPF 執行期測試，所以決策放在
/// 純函式裡，這些情況才能被行為測試釘住。
/// </para>
/// </summary>
public sealed class MirrorWindowPlannerTests
{
    private static MirrorScreenInfo Screen(string device, bool primary, int left = 0)
        => new(device, primary, left, 0, 1920, 1080);

    private static readonly MirrorScreenInfo Primary = Screen(@"\\.\DISPLAY1", primary: true);
    private static readonly MirrorScreenInfo Right = Screen(@"\\.\DISPLAY2", primary: false, 1920);
    private static readonly MirrorScreenInfo Left = Screen(@"\\.\DISPLAY3", primary: false, -1920);

    /// <summary>兩面牆、兩個非主螢幕：各佔一個，第二面不會疊在第一面上。</summary>
    [Fact]
    public void 兩個窗不會挑到同一個螢幕()
    {
        var plan = MirrorWindowPlanner.Plan([Primary, Right, Left], [null, null]);

        Assert.Equal(2, plan.Count);
        Assert.Equal(Right.DeviceName, plan[0].Screen?.DeviceName);
        Assert.Equal(Left.DeviceName, plan[1].Screen?.DeviceName);
    }

    /// <summary>
    /// 記住的螢幕還在就留在原地——即使它的排列順序變了。操作員把「大門」放在左邊那台、
    /// 「停車場」放右邊，這個對應不該因為 Windows 重新編號而對調。
    /// </summary>
    [Fact]
    public void 記住的螢幕還在時不會因為順序改變而搬家()
    {
        var plan = MirrorWindowPlanner.Plan(
            [Primary, Right, Left],
            [Left.DeviceName, Right.DeviceName]);

        Assert.Equal(Left.DeviceName, plan[0].Screen?.DeviceName);
        Assert.Equal(Right.DeviceName, plan[1].Screen?.DeviceName);
    }

    /// <summary>
    /// 記住的螢幕被拔掉：那一面遞補到還空著的螢幕，而不是跟著消失或縮在主螢幕上。
    /// （拔掉時機是「開機時少了一台」或「執行中拔線」，兩條路都走同一個決策。）
    /// </summary>
    [Fact]
    public void 記住的螢幕被拔掉時遞補到還空著的螢幕()
    {
        var plan = MirrorWindowPlanner.Plan([Primary, Right], [Right.DeviceName, Left.DeviceName]);

        Assert.Equal(Right.DeviceName, plan[0].Screen?.DeviceName);
        Assert.Null(plan[1].Screen);
    }

    /// <summary>
    /// 兩個窗記住同一個螢幕（複製過設定檔、或操作員手動搬過窗）：第一個留下，
    /// 第二個去下一個空位——兩面牆疊在同一個螢幕上時，其中一面永遠看不到。
    /// </summary>
    [Fact]
    public void 兩個窗記住同一個螢幕時第二個會讓開()
    {
        var plan = MirrorWindowPlanner.Plan(
            [Primary, Right, Left],
            [Right.DeviceName, Right.DeviceName]);

        Assert.Equal(Right.DeviceName, plan[0].Screen?.DeviceName);
        Assert.Equal(Left.DeviceName, plan[1].Screen?.DeviceName);
    }

    /// <summary>主螢幕是主牆的：即使只有它、即使某個窗「記住」它，都不會被指派。</summary>
    [Fact]
    public void 主螢幕永遠不會被指派給鏡像牆()
    {
        var onlyPrimary = MirrorWindowPlanner.Plan([Primary], [Primary.DeviceName, null]);
        Assert.All(onlyPrimary, placement => Assert.Null(placement.Screen));

        var mixed = MirrorWindowPlanner.Plan([Primary, Right], [Primary.DeviceName]);
        Assert.Equal(Right.DeviceName, Assert.Single(mixed).Screen?.DeviceName);
    }

    /// <summary>螢幕比牆少：多出來的牆回「沒有螢幕可用」，呼叫端就關掉它（不是縮成小窗）。</summary>
    [Fact]
    public void 螢幕不夠時多出來的牆沒有落點()
    {
        var plan = MirrorWindowPlanner.Plan([Primary, Right], [null, null, null]);

        Assert.Equal(3, plan.Count);
        Assert.True(plan[0].HasScreen);
        Assert.False(plan[1].HasScreen);
        Assert.False(plan[2].HasScreen);
    }

    /// <summary>
    /// 沒有非主螢幕（單螢幕筆電）時一個落點都沒有；呼叫端仍可用「視窗化備用位置」開第一面
    /// （那是操作員自己按的），但第二面以上不該自己冒出來。
    /// </summary>
    [Fact]
    public void 只有一個螢幕時沒有任何落點()
    {
        var plan = MirrorWindowPlanner.Plan([Primary], [null, null]);

        Assert.Equal(2, plan.Count);
        Assert.All(plan, placement => Assert.False(placement.HasScreen));
    }

    /// <summary>
    /// 落點帶著工作區的實體像素：呼叫端不必再自己查一次 <c>Screen</c>，否則「決策」與
    /// 「放到哪裡」會是兩份資料，拔插當下就可能派到一個剛被拿走的位置。
    /// </summary>
    [Fact]
    public void 落點帶著該螢幕的工作區()
    {
        var plan = MirrorWindowPlanner.Plan([Primary, Right], [null]);

        var screen = Assert.IsType<MirrorScreenInfo>(Assert.Single(plan).Screen);
        Assert.Equal(1920, screen.Left);
        Assert.Equal(1920, screen.Width);
        Assert.Equal(1080, screen.Height);
    }

    /// <summary>
    /// 牆的數量有上限：一個寫壞的設定檔不該在校閱前開出十幾個全螢幕窗。
    /// </summary>
    [Fact]
    public void 牆的數量有上限()
    {
        // 比上限多兩個螢幕，確認多的那幾個不會生出一面牆。
        var screens = new List<MirrorScreenInfo> { Primary };
        for (var i = 2; i <= MirrorWindowPlanner.MaxWindows + 3; i++)
        {
            screens.Add(Screen($@"\\.\DISPLAY{i}", primary: false, i * 100));
        }

        var plan = MirrorWindowPlanner.Plan(screens, [null, null, null, null, null, null]);

        Assert.Equal(MirrorWindowPlanner.MaxWindows, plan.Count);
        Assert.All(plan, placement => Assert.True(placement.HasScreen));
        Assert.Equal(MirrorWindowPlanner.MaxWindows, plan.Select(p => p.Screen!.DeviceName).Distinct().Count());
    }
}
