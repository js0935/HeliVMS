using Xunit;

namespace HeliVMS.App.Tests;

/// <summary>
/// 多路同步倒轉的接線契約（2-4，A2 已決策 A：<b>全體變慢但對齊</b>）。
/// </summary>
/// <remarks>
/// <para>
/// 母鐘每退一步就把每一格重新起播（<c>SyncPanes(force: true)</c>），而每一格的 ffmpeg 啟動
/// 時間不同。只看主畫面到了就再退一步，等於在慢的那一格還沒出第一張影格前就把它殺掉重開：
/// 反覆下去那一格永遠沒有畫面，其他格看起來正常、日誌也乾淨——所以節拍閘必須問每一格。
/// </para>
/// <para>
/// 另一頭是「不得重開到畫面起不來」：只解關鍵影格的總覽牆本來就要等一個 GOP（實測 2–20 秒），
/// 容差與等待上限都要沿用排程核心的 30 秒那一份，否則 2 秒就放棄、每一拍重開一次。
/// </para>
/// </remarks>
public sealed class PlaybackReverseSyncContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 多路倒轉要等每一格到齊才再退一步()
    {
        var source = SourceContract.Read(Code);
        var tick = SourceContract.BodyOf(source, "OnReverseTick");

        // 節拍閘：主畫面之外還要問每一格（A2 決策 A）。
        Assert.Contains("PanesArrived(", tick);

        // 容差與等待上限來自同一把尺（一般 0.4 秒、只解關鍵影格的總覽牆 30 秒）。
        Assert.Contains("ToleranceForBudget(PaneBudget())", tick);
        Assert.Contains("PlaybackReversePump.WaitSeconds(tolerance)", tick);
        Assert.Contains("ShouldGiveUp(_reverseSkippedBeats, waitSeconds)", tick);

        var panes = SourceContract.BodyOf(source, "PanesArrived");
        Assert.Contains("PlaybackReversePump.GroupArrived(", panes);
        Assert.Contains("ToleranceForBudget(PaneBudget())", panes);
        // 還在等第一張影格的格不算到了（那時 PosInside 只是跳轉目標）。
        Assert.Contains("StartedAtUtc is null", panes);
        // 落點沒有錄影的格（沒有 session）不算未到，否則那一格會把整面牆卡死到放棄。
        Assert.Contains("pane.Session is null", panes);
    }

    [Fact]
    public void 倒轉時不補啟動延遲且不讓同步計時器重開等首幀的格()
    {
        var source = SourceContract.Read(Code);
        var sync = SourceContract.BodyOf(source, "SyncPanes");

        // 倒轉的母鐘是「停著等每一格到齊」：補上啟動延遲會讓每一格超前落點，節拍閘永遠等不到到齊。
        Assert.Contains("compensate: !_reversing", sync);

        // 同步計時器每 150ms 跑一次；倒轉中它再判一次「停滯」就會把等關鍵影格的格重開，
        // 畫面永遠起不來（停滯判定交給倒轉自己的節拍閘，等待上限 30 秒）。
        Assert.Contains("var notMoving = !_reversing", sync);
        Assert.Contains("PlaybackSyncPlanner.ShouldRestart(", sync);

        var play = SourceContract.BodyOf(source, "PlayPane");
        Assert.Contains("compensate", play);
        Assert.Contains("PlaybackSyncPlanner.CompensatedOffset(", play);
    }
}
