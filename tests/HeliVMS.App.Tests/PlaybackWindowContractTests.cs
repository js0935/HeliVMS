using System.Text.RegularExpressions;

namespace HeliVMS.App.Tests;

/// <summary>
/// 回放視窗時間軸與跳轉的整合契約（M84／ARCHITECTURE §8.5）。
///
/// <para>
/// 桌面端沒有 WPF 執行期測試環境，時間軸帶是畫在 Canvas 上的，行為驗不到；
/// 這裡守住兩件曾經真實出錯、而且光看畫面不一定發現的事：
/// </para>
/// <para>
/// （1）時間軸點擊／事件跳轉／跨段跳轉的起播秒數一律由呼叫端明確指定給 <c>PlayFrom</c>。
/// 左側舊的「錄影片段清單」已改成攝影機勾選清單，那條 <c>OnSegmentSelected</c> 自動從 0
/// 起播的路徑已移除；留下的話每次跳轉都會先從 0 播一段再被外部秒數打斷，
/// 現場症狀是每跳一次就閃一下畫面並多開一個 ffmpeg 行程（<see cref="SourceContract.BodyOf"/>
/// 掃原始碼，因為這個重複啟動在畫面上一閃而過）。
/// </para>
/// <para>
/// （2）點到「無錄影」的灰底區間以前會默默跳到最後一段，操作員會誤以為那裡有錄影；
/// §8.5 驗收要求無錄影區間點擊必須有明確回饋。
/// </para>
/// </summary>
public sealed class PlaybackWindowContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 跳轉落點只記位置不會觸發自動播放()
    {
        var source = SourceContract.Read(Code);

        // 左側片段清單已改為攝影機勾選清單，SelectionChanged 那條「從 0 起播」的路徑不存在了。
        // SelectSegment 只記落點，起播位置一律由呼叫端 PlayFrom 明確指定。
        var select = SourceContract.BodyOf(source, "SelectSegment");
        Assert.Contains("_selectedBand = item", select);
        Assert.DoesNotContain("PlayFrom(", select);
        Assert.DoesNotContain("SegmentList", select);
    }

    [Theory]
    [InlineData("OnLoaded")]
    [InlineData("OnEventSelected")]
    [InlineData("SeekBy")]
    [InlineData("OnBandClicked")]
    public void 跳轉路徑以SelectSegment改選取狀態(string method)
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), method);
        Assert.Contains("SelectSegment(", body);

        // 直接指派 SelectedItem 會再觸發 OnSegmentSelected，等於多播一段；
        // 跳轉路徑一律走 SelectSegment（會抑制自動播放）。
        Assert.DoesNotContain("SegmentList.SelectedItem =", body);
    }

    [Fact]
    public void 點擊無錄影區間會給出明確回饋而非跳到最後一段()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "OnBandClicked");
        Assert.Contains("Playback.NoRecordingHere", body);
        Assert.DoesNotContain("_bandSegments[^1]", body);
    }

    [Fact]
    public void 時間軸帶有無錄影灰底且事件標記另闢一列()
    {
        var source = SourceContract.Read(Code);
        Assert.Contains("s_bandEmptyFill", SourceContract.BodyOf(source, "RenderBlocks"));
        Assert.Contains("BandMarkerSize", SourceContract.BodyOf(source, "RenderMarkers"));
    }

    [Fact]
    public void 整天無錄影時時間軸仍鋪灰底且點擊有回饋()
    {
        var source = SourceContract.Read(Code);

        // 灰底必須畫在「有資料才繼續」的判斷之前。否則整天沒錄影時帶子會是空的，
        // 操作員看不出是「這天沒錄」還是「還沒載入」。
        var render = SourceContract.BodyOf(source, "RenderBlocks");
        Assert.True(
            render.IndexOf("s_bandEmptyFill") < render.IndexOf("hasData"),
            "灰底（s_bandEmptyFill）必須先於 hasData 的提前 return 繪製。");

        // 完全沒有 segments 時，點擊也要回報無錄影，而不是直接 return 讓操作員以為點歪了。
        // 只看「方法裡有沒有 NoRecordingHere」是不夠的——灰底區間那條路徑本來就會用到同一個字串；
        // 這裡直接盯住 Count == 0 的那個 if 區塊，確保回饋真的在裡面。
        var click = SourceContract.BodyOf(source, "OnBandClicked");
        var guard = Regex.Match(click, @"_bandSegments\.Count == 0\)\s*\{([^}]*)\}");
        Assert.True(
            guard.Success && guard.Groups[1].Value.Contains("Playback.NoRecordingHere"),
            "OnBandClicked 在 _bandSegments.Count == 0 時必須回報 Playback.NoRecordingHere，而不是直接 return。");
    }

    [Fact]
    public void 按停止後狀態列不會再寫著播放中()
    {
        var source = SourceContract.Read(Code);
        var stop = SourceContract.BodyOf(source, "OnStopClicked");

        // 停止後畫面刻意停在最後一格、播放頭也留著（按播放可續播），所以狀態列必須跟著改。
        // 繼續寫「播放中（1×）」，現場看到的是「按停止沒反應、按鈕壞了」。
        Assert.Contains("StopPlayback()", stop);
        Assert.Contains("Playback.EndedStopped", stop);

        // 訊息必須寫在 StopPlayback() 之後；寫在前面會被它之後的任何狀態更新蓋掉。
        Assert.True(
            stop.IndexOf("StatusText.Text", StringComparison.Ordinal)
                > stop.IndexOf("StopPlayback()", StringComparison.Ordinal),
            "狀態列要在 StopPlayback() 之後才更新。");

        // Esc 走同一條路：兩邊各寫一份，鍵盤停止之後就會留下一句「播放中」。
        Assert.Contains("OnStopClicked(", SourceContract.BodyOf(source, "OnPreviewKeyDown"));
    }

    /// <summary>
    /// 時間軸上「點這一刻」與方向鍵跳轉必須共用同一份落點規則，而且段尾不能落成「段長本身」。
    /// </summary>
    /// <remarks>
    /// 舊的點擊路徑自己寫了一份閉區間迴圈，且取「先出現」的那一段：點在兩段接縫上會落進前一段的
    /// 第 60 秒。ffmpeg <c>-ss 60</c> 不產生任何影格，播放器立刻回報播放完成——畫面不動、狀態列
    /// 卻說「已播放結束」，而後面明明還有整段錄影。同一件事在方向鍵那邊已經修過一次（半開區間），
    /// 兩份規則並存就註定會再分岔。
    /// </remarks>
    [Fact]
    public void 時間軸點擊與方向鍵共用同一份落點規則()
    {
        var source = SourceContract.Read(Code);
        var click = SourceContract.BodyOf(source, "OnBandClicked");

        Assert.Contains("PlaybackSeekPlanner.ResolveAt(", click);
        Assert.Contains("PlayFrom(", click);
        Assert.DoesNotContain("targetUtc <= ", click);
        Assert.DoesNotContain("_bandSegments[^1]", click);
    }

    /// <summary>
    /// 所有「跳到某個時刻」的入口都必須走同一份落點規則：時間軸點擊、事件、書籤、續播／拖進回放。
    /// </summary>
    /// <remarks>
    /// 這些路徑從前各自留著一份閉區間比對，而且取「先出現」的那一段：時刻剛好是某段結束、或
    /// 兩段相接時，會落在前一段的第 60 秒。<c>ffmpeg -ss 60</c> 不產生任何影格，於是畫面不動、
    /// 狀態列卻說「已播放完畢」，而右邊一格就是有影像的。方向鍵與時間軸點擊都修過了，其餘幾條
    /// 不改就註定再分岔一次。
    /// </remarks>
    [Fact]
    public void 續播事件與書籤也共用同一份落點規則()
    {
        var source = SourceContract.Read(Code);

        foreach (var method in new[]
                 {
                     "ResumePlaybackAt", "OnEventSelected", "OnBookmarkSelected",
                 })
        {
            var body = SourceContract.BodyOf(source, method);
            Assert.Contains("PlaybackSeekPlanner.ResolveAt(", body);
            Assert.Contains("PlayFrom(", body);
            Assert.DoesNotContain("targetUtc <= ", body);
            Assert.DoesNotContain("EndOf(i.Segment) >=", body);
            Assert.DoesNotContain("bm.AtUtc <= EndOf", body);
        }

        // 續播遇到空檔仍要回報「找不到」（不是悄悄跳下一段）。
        Assert.Contains("return false;", SourceContract.BodyOf(source, "ResumePlaybackAt"));
    }

    /// <summary>
    /// 拖曳進度條到底、逐幀推到最後，都不可以把播放位置設成段長本身。
    /// </summary>
    /// <remarks>
    /// 段尾那一瞬間沒有影格：拖到最右邊或按 F 到最後一格時，舊寫法把位置設成 <c>DurationSec</c>，
    /// 播放器立刻回報「已播放完畢」，畫面卻停在上一格——拖到底看起來就像壞掉。落點一律夾到
    /// <see cref="HeliVMS.Shared.PlaybackSeekPlanner.LastFrameOf"/>。
    /// </remarks>
    [Fact]
    public void 拖到段尾與逐幀到段尾都停在最後一格()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains(
            "PlaybackSeekPlanner.LastFrameOf(_current)",
            SourceContract.BodyOf(source, "OnSeekDragCompleted"));
        Assert.Contains(
            "PlaybackSeekPlanner.LastFrameOf(_current)",
            SourceContract.BodyOf(source, "StepFrame"));
    }

    /// <summary>
    /// 重播選取範圍必須從「與範圍相交的第一段」開播，而不是要求範圍起點本身被某一段涵蓋。
    /// </summary>
    /// <remarks>
    /// 範圍起點可以正好停在空檔（選了 10:00–10:30，10:05 才再有錄影：舊的閉區間比對整個拒播，
    /// 後面明明有 25 分鐘），或停在前一段的結束那一瞬間（被算進前一段的「第 60 秒」，那裡沒有
    /// 影格，開播立刻回報播放完成）。相交判斷必須是半開區間：起點早於範圍結束、結束晚於範圍起點。
    /// </remarks>
    [Fact]
    public void 重播選取範圍會從範圍內第一段開播()
    {
        var body = SourceContract.BodyOf(SourceContract.Read(Code), "OnReplayRangeClicked");

        // 相交測試的兩端都要出現：只看起點會退化回「涵蓋起點的那一段」。
        Assert.Contains("s.StartUtc < range.EndUtc", body);
        Assert.Contains("EndOf(s) > range.StartUtc", body);
        Assert.Contains("_rangeStopUtc = range.EndUtc", body);

        // 起點被夾到最後一格，不會落在沒有影格的段尾。
        Assert.Contains("LastFrameOf(first)", body);
    }

    /// <summary>
    /// 滑鼠掠過時間軸會把「位置／總長」讀數換成掠過那一刻的絕對時刻；離開時必須換回來。
    /// </summary>
    /// <remarks>
    /// 沒有這個處理時，暫停中（沒有影格再進來）讀數就永遠停在一個操作員從未停過的時刻，
    /// 而它看起來就像是播放頭的位置——拿它去抄時間或比對事件都會錯，且沒有任何提示。
    /// </remarks>
    [Fact]
    public void 滑鼠離開時間軸後時間讀數回到播放頭()
    {
        var source = SourceContract.Read(Code);
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");

        Assert.Contains("MouseLeave=\"OnBandMouseLeave\"", xaml);
        Assert.Contains("ShowPlayheadTime(", SourceContract.BodyOf(source, "OnBandMouseLeave"));

        // 同一個字串原本在三個地方各拼一次，格式一改就會有三處不同調；一律走 ShowPlayheadTime。
        foreach (var method in new[] { "RenderMainFrame", "OnEnded", "ClearPlaybackHead" })
        {
            Assert.Contains($"ShowPlayheadTime(", SourceContract.BodyOf(source, method));
        }

        Assert.DoesNotContain(
            "FormatTime(_posInside)} / ",
            SourceContract.BodyOf(source, "RenderMainFrame"));
    }

    /// <summary>
    /// 播放讀數的主訊息必須是「錄影時刻」（絕對），段內位置／段長只能是輔助。
    /// </summary>
    /// <remarks>
    /// 操作員拿讀數對時、抄進報告、比對事件；只有「00:35 / 05:00」這種段內相對值時，
    /// 同一個數字在一天裡對應幾百個不同的時刻，等於沒有對時資訊——現場回報「只看到
    /// 影片的長度時間，應該顯示錄影時間」。錄影時刻由段起點＋段內位置換算成地方時，
    /// 與時間軸掠過預覽、書籤、事件清單同一口徑。
    /// </remarks>
    [Fact]
    public void 播放讀數以錄影時刻為主而非段內位置()
    {
        var show = SourceContract.BodyOf(SourceContract.Read(Code), "ShowPlayheadTime");

        // 讀數本體：錄影時刻在前（到毫秒，見 PlaybackClock），位置／段長只在其後的括號裡。
        // 寫反了（只剩段內相對值）操作員就沒有對時資訊——現場回報過「只看到長度時間」；
        // 而只到秒則分不出同一秒內的哪一張影格（現場要求「秒數後面再加上張數」）。
        Assert.Contains(
            @"TimeText.Text = $""{PlaybackClock.FormatInstant(at)}（{FormatTime(_posInside)} / {FormatTime(LengthOf(seg))}）""",
            show,
            StringComparison.Ordinal);

        // 左上角 OSD 的文字走共用的 OsdText（與次畫面同一份格式）。
        Assert.Contains("OsdText(", show);
    }

    /// <summary>
    /// 單一畫面（主播放器）左上角也要有錄影時間 OSD，與多分割的次畫面一致。
    /// </summary>
    /// <remarks>
    /// 次畫面在左上角顯示「頻道名 · 錄影時刻」，主畫面卻只有底部控制列的讀數：
    /// 單分割時主畫面就是唯一的畫面，等於 pane 的 OSD；操作員習慣的對時位置不能消失。
    /// OSD 由 <c>ShowPlayheadTime</c> 一起維護——它是唯一寫時間讀數的地方，
    /// 暫停、停止、掠過時間軸之後都會被叫回，OSD 才不會停在舊狀態。
    /// </remarks>
    [Fact]
    public void 單一畫面也有左上角的錄影時間OSD()
    {
        var source = SourceContract.Read(Code);
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");

        Assert.Contains("x:Name=\"PlayerOsd\"", xaml);

        var show = SourceContract.BodyOf(source, "ShowPlayheadTime");
        Assert.Contains("PlayerOsd.Text", show);
        Assert.Contains("OsdText(", show);

        // 沒有播放頭時要整個收掉，不能留著上一台的時刻（證據指向錯的畫面）。
        Assert.Contains("PlayerOsd.Text = string.Empty", show);
    }

    /// <summary>
    /// 次畫面 OSD 也要顯示錄影時刻：多路比對核對的是「同一瞬間兩邊各拍到什麼」，
    /// 段內位置在兩台之間對不到同一個時刻。且必須與主畫面 OSD 共用同一份格式。
    /// </summary>
    [Fact]
    public void 次畫面OSD顯示錄影時刻而非段內位置()
    {
        var frame = SourceContract.BodyOf(SourceContract.Read(Code), "OnPaneFrame");

        Assert.Contains("OsdText(", frame);
        Assert.Contains("pane.PosInside", frame);
        Assert.DoesNotContain("FormatTime(pane.PosInside)", frame);
    }

    [Fact]
    public void 勾選變動會重建次畫面並重新對齊母鐘()
    {
        var source = SourceContract.Read(Code);

        var onPick = SourceContract.BodyOf(source, "OnCameraPickChanged");
        Assert.Contains("RebuildPanes(", onPick);
        Assert.Contains("SyncPanes(", onPick);

        // 路數只等於勾選的攝影機台數：分割下拉已移除，勾選清單是唯一來源。
        var split = SourceContract.BodyOf(source, "SplitCount");
        Assert.Contains("_cameraPicks.Count(p => p.IsChecked)", split);
        Assert.DoesNotContain("SplitCombo", split);
    }

    [Fact]
    public void 次畫面以母鐘解算且空隙不硬跳別段()
    {
        var source = SourceContract.Read(Code);

        // 逐格用 PlaybackSyncPlanner 依絕對時刻解算；落在空隙要標示無錄影，不可自行找下一段跳過去
        // ——那會讓兩台看似同步卻在播不同時刻（多路比對最危險的假同步）。
        var sync = SourceContract.BodyOf(source, "SyncPanes");
        Assert.Contains("PlaybackSyncPlanner.Resolve(", sync);
        Assert.Contains("Playback.NoRecordingHere", sync);
        Assert.DoesNotContain("FindNextSegment", sync);

        // 次畫面播到尾不自己跨段，交由母鐘決定（否則每格各跳各的，時間軸就散了）。
        var ended = SourceContract.BodyOf(source, "OnPaneEnded");
        Assert.Contains("pane.Session = null", ended);
        Assert.DoesNotContain("PlayPane(", ended);
    }

    /// <summary>
    /// 次畫面播完檔案之後，母鐘還停在同一段索引區間時不得每 150ms 重開一次解碼。
    /// </summary>
    /// <remarks>
    /// 索引的段長是收檔時量的牆鐘時間（含 ffmpeg 連線暖機與相機斷流），比檔案內容長：
    /// 現場實測有相機每段多 12 秒。照舊重開的話每一輪都立刻再播完一次，直到母鐘離開這一段，
    /// 畫面閃個不停而 log 乾淨——操作員看到的是「這一格一直重新整理」。停在最後一格才是事實。
    /// </remarks>
    [Fact]
    public void 次畫面播完後母鐘還在同段時不會一直重開()
    {
        var source = SourceContract.Read(Code);

        var sync = SourceContract.BodyOf(source, "SyncPanes");
        Assert.Contains("FinishedSegmentId", sync);

        // 「播完」必須區分正常播到檔尾與解碼失敗：解碼失敗要留在原位置重試，
        // 記成「這一段沒有內容了」會讓那段錄影從此停住不再重試（看起來像畫面凍結）。
        var ended = SourceContract.BodyOf(source, "OnPaneEnded");
        Assert.Contains("completed", ended);
        Assert.Contains("FinishedSegmentId", ended);

        // 重新開一段時要清掉標記：不清的話母鐘往回拉也拒絕重開，畫面停在舊位置。
        var play = SourceContract.BodyOf(source, "PlayPane");
        Assert.Contains("pane.FinishedSegmentId = 0", play);
    }

    /// <summary>
    /// 逐幀的步長要用檔案裡真的相鄰兩格，不是固定的 1/15 秒。
    /// </summary>
    /// <remarks>
    /// 固定步長只在「檔案剛好 15fps」時等於一格。現場的相機名目 15fps 實送 12.5fps
    /// （步長 80ms，66ms 的步會落在同一格——操作員的結論是「F 鍵壞了」），
    /// 另一台名目 30fps 但實送 13fps（一步跳過好幾格，看起來像跳了一段）。
    /// </remarks>
    [Fact]
    public void 逐幀步長取自檔案相鄰兩格()
    {
        var source = SourceContract.Read(Code);

        var step = SourceContract.BodyOf(source, "StepFrame");
        Assert.Contains("FrameStepSeconds(", step);

        var helper = SourceContract.BodyOf(source, "FrameStepSeconds");
        Assert.Contains("PlaybackSession.FrameTimes(", helper);
        Assert.Contains("PlaybackFrameTiming.IndexAtOrBefore(", helper);
    }

    /// <summary>
    /// 多路同步要「對得起來」：容差用排程核心的共用口徑（不是各寫一份的 1.5 秒），
    /// 而且跳轉要補上這一格自己的啟動延遲。
    /// </summary>
    /// <remarks>
    /// 現場回報「多路回放各播各的」：舊容差 1.5 秒讓每格可以落後一個半秒以上才被拉回；
    /// 而啟動慢的那一格即使被拉回，也永遠落後同樣的啟動延遲——因為從按下播放到第一張影格
    /// 之間的空窗沒有被補進跳轉位置。
    /// </remarks>
    [Fact]
    public void 多路同步用共用容差且跳轉補上啟動延遲()
    {
        var source = SourceContract.Read(Code);

        // 該不該等待由排程核心判定（容差在 AlignmentHold 裡）；視窗自己寫一個常數
        // 或自己比 Math.Abs 就是「同一個決定有兩份」。
        var sync = SourceContract.BodyOf(source, "SyncPanes");
        Assert.Contains("PlaybackSyncPlanner.AlignmentHold(", sync);
        Assert.DoesNotContain("Math.Abs(", sync);
        Assert.DoesNotContain("PaneDriftToleranceSec", source);

        // 跳轉位置＝要求位置＋該格量到的啟動延遲。
        var play = SourceContract.BodyOf(source, "PlayPane");
        Assert.Contains("PlaybackSyncPlanner.CompensatedOffset(", play);

        // 第一張影格就是量測點：沒有它，估計值永遠停在初值。
        // 比對整句指派而不是函式名：把結果乘 0 或丟掉照樣含有函式名，卻等於沒有量。
        var frame = SourceContract.BodyOf(source, "OnPaneFrame");
        Assert.Contains("pane.StartupLatencySeconds = PlaybackSyncPlanner.NextLatencyEstimate(", frame);
    }

    /// <summary>
    /// 多路對時用「停下來等最慢的一格」，<b>不再用重開解碼去追</b>。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 現場回報「除了第一格，其他格時間都會延遲」：舊模型用主畫面當母鐘，落後的格只能靠
    /// 重新開一個 ffmpeg 並 seek 去追；每一次重開都要再付一次啟動延遲（檔案回放 0.3–1.5 秒、
    /// 慢的來源 2 秒以上），於是追不上的格永遠落後，中間還夾著黑畫面。
    /// </para>
    /// <para>
    /// 新模型（參考機 QCV8001 web 播放器的做法）：<b>群組時刻取最慢的那一格</b>，比它超前的格
    /// 停下來等（<c>HoldUntil</c>＝停止讀取、凍結媒體位置、不掉格）。這裡釘住三件事：
    /// 有等待、主畫面也一起讓、而且漂移判定不再決定重開。
    /// </para>
    /// </remarks>
    [Fact]
    public void 多路對時用等待而不是重開解碼()
    {
        var source = SourceContract.Read(Code);

        var sync = SourceContract.BodyOf(source, "SyncPanes");
        Assert.Contains("PlaybackSyncPlanner.AlignmentHold(", sync);
        Assert.Contains("HoldUntil(", sync);

        // 主畫面也是「一格」：它比別人快時同樣要停下來等，否則母鐘永遠追不上它，
        // 其他格就一路落後（就是現場看到的樣子）。
        Assert.Contains("ApplyMainHold(", sync);
        var main = SourceContract.BodyOf(source, "ApplyMainHold");
        Assert.Contains("PlaybackSyncPlanner.AlignmentHold(", main);

        // 群組時刻＝最慢的那一格。
        var group = SourceContract.BodyOf(source, "GroupInstant");
        Assert.Contains("PlaybackSyncPlanner.GroupInstant(", group);

        // 「落後超過容差就重開」的判定必須真的消失：留著它，畫面就會回到
        // 「開啟→落後→重開→再落後」的閃爍，而 hold 只是讓它晚一點發生。
        Assert.DoesNotContain("driftDecision", sync);
        Assert.DoesNotContain("EvaluateDrift", sync);

        // 剩下的重開理由只有「根本沒有在動」。
        Assert.Contains("PlaybackSyncPlanner.ShouldRestart(", sync);
    }

    /// <summary>
    /// 回放控制要「用滑鼠也按得到」：逐幀前後、跳上／下一段、循環、立即同步。
    /// </summary>
    /// <remarks>
    /// 現場盤點時回報回放只有播放／暫停／速度與鍵盤快捷鍵，滑鼠找不到逐幀與跳段——
    /// 新進的操作員不會知道 F 與 PageUp 的存在。逐幀前進原本只到最後一格就無法再動，
    /// 後退更是完全沒有；「上一段／下一段」也還不存在（只能滑時間軸找）。
    /// </remarks>
    [Fact]
    public void 逐幀跳段循環與立即同步都有按鈕與快捷鍵()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        var source = SourceContract.Read(Code);

        // 滑鼠可及：四顆步進鈕、循環勾選、立即同步鈕都要在畫面上且有接線。
        foreach (var (name, handler) in new[]
                 {
                     ("PrevSegmentButton", "OnPrevSegmentClicked"),
                     ("PrevFrameButton", "OnPrevFrameClicked"),
                     ("NextFrameButton", "OnNextFrameClicked"),
                     ("NextSegmentButton", "OnNextSegmentClicked"),
                     ("SyncNowButton", "OnSyncNowClicked"),
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
            Assert.Contains($"Click=\"{handler}\"", xaml);
        }

        Assert.Contains("x:Name=\"LoopCheck\"", xaml);

        // 鍵盤：Shift+F 上一張、PageUp/PageDown 跳段、+/- 速度。
        var keys = SourceContract.BodyOf(source, "OnPreviewKeyDown");
        Assert.Contains("StepFrame(backward: true)", keys);
        Assert.Contains("Key.PageUp", keys);
        Assert.Contains("Key.PageDown", keys);
        Assert.Contains("ShiftSpeed(", keys);

        // 步進與跳段都要走既有的落點規則，不得自己算段內位置。
        var frame = SourceContract.BodyOf(source, "StepFrame");
        Assert.Contains("PlaybackSeekPlanner.LastFrameOf(", frame);
        // 退到段開頭之前要跨到上一段的最後一格（只夾在 0 會讓人以為「上一張」壞了）。
        Assert.Contains("FindPreviousSegment(", frame);
        var segment = SourceContract.BodyOf(source, "StepSegment");
        Assert.Contains("FindPreviousSegment(", segment);
        Assert.Contains("FindNextSegment(", segment);
    }

    /// <summary>
    /// 以圖搜圖（QCV8001 QCJpegSearch 對應功能）的入口與跳轉。
    ///
    /// <para>
    /// 跳轉必須走 <c>ResumePlaybackAt</c>（內部是 <c>PlaybackSeekPlanner.ResolveAt</c>
    /// 的落點規則）：自己算「段＋偏移」會在多段與空隙時落到錯的時刻——正是時間軸與
    /// 事件跳轉走過的同一條坑。查詢來源取當前畫格（<c>_current</c>）；沒有播放頭時
    /// 由搜尋視窗自動退成「從圖片檔」。
    /// </para>
    /// </summary>
    [Fact]
    public void 以圖搜圖有按鈕且跳轉走同一份落點規則()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        var source = SourceContract.Read(Code);

        Assert.Contains("x:Name=\"ImageSearchButton\"", xaml);
        Assert.Contains("Click=\"OnImageSearchClicked\"", xaml);

        var handler = SourceContract.BodyOf(source, "OnImageSearchClicked");
        Assert.NotEqual(string.Empty, handler);
        Assert.Contains("new ImageSearchWindow(", handler);
        Assert.Contains("_current?.FilePath", handler);

        var jump = SourceContract.BodyOf(source, "OnImageSearchJumped");
        Assert.NotEqual(string.Empty, jump);
        Assert.Contains("ResumePlaybackAt(", jump);

        // 命中要標在時間軸上：RenderBlocks 內重畫（清理迴圈會清掉所有非游標 children，
        // 不重畫就會在縮放/換日後消失）；換頻道/換日（LoadSegments）必須清空——
        // 留著會把 A 相機的命中畫在 B 相機的時間軸上。
        var render = SourceContract.BodyOf(source, "RenderBlocks");
        Assert.Contains("RenderSearchMarks()", render);
        var load = SourceContract.BodyOf(source, "LoadSegments");
        Assert.Contains("_searchHits", load);
    }

    /// <summary>
    /// 當天播完要能自動接隔天（跨夜事故的回看），而且換日必須走非同步漏斗。
    /// </summary>
    /// <remarks>
    /// 現場流程是「昨天 23:40 一路看到今天 00:20」：少了這條，操作員得記住看到哪裡、
    /// 手動把日期往後一天、再自己找第一段。換日是非同步漏斗（先收檔再載入索引），
    /// 直接開播會在索引還沒載入時被 <c>StopPlayback</c> 停掉——症狀是「跳到隔天了但畫面停住」。
    /// </remarks>
    [Fact]
    public void 當天播完會自動接隔天且等索引載入完成()
    {
        var source = SourceContract.Read(Code);
        var ended = SourceContract.BodyOf(source, "OnEnded");

        // 整句比對：只比對函式名時，把條件寫成 `if (false && await ContinueToNextDayAsync(seg))`
        // 照樣通過（改壞驗證抓到過）。
        Assert.Contains("if (await ContinueToNextDayAsync(seg))", ended);
        // 只有勾了自動接續才跨日（沒勾就是停在當天最後一段）。
        var autoAt = ended.IndexOf("AutoAdvanceCheck.IsChecked", StringComparison.Ordinal);
        var acrossAt = ended.IndexOf("if (await ContinueToNextDayAsync(seg))", StringComparison.Ordinal);
        Assert.True(autoAt >= 0 && acrossAt > autoAt, "跨日續播必須在自動接續的分支裡");

        var next = SourceContract.BodyOf(source, "ContinueToNextDayAsync");
        // 找隔天的第一段，最多往前找固定天數（不是整庫掃描）。
        Assert.Contains("MaxCrossDayLookaheadDays", next);
        Assert.Contains("SegmentsForDay(", next);
        Assert.Contains(".FirstOrDefault()", next);
        // 換日走既有漏斗；程式自己改日期要抑制事件造成第二次載入
        //（比對整句指派：只比對欄位名會被 finally 裡的歸零那行滿足）。
        Assert.Contains("await ReloadForPlaybackAsync()", next);
        Assert.Contains("_suppressSelectionReload = true;", next);
    }

    /// <summary>Home／End／↑／↓ 要能用（現場用方向鍵盤一段一段看）。</summary>
    [Fact]
    public void 方向鍵與HomeEnd可以跳段()
    {
        var keys = SourceContract.BodyOf(SourceContract.Read(Code), "OnPreviewKeyDown");

        Assert.Contains("Key.Up", keys);
        Assert.Contains("Key.Down", keys);
        Assert.Contains("Key.Home", keys);
        Assert.Contains("Key.End", keys);
        Assert.Contains("StepSegment(-1)", keys);
        Assert.Contains("StepSegment(+1)", keys);
        // 兩個方向都要在（只比對函式名時，Home 改成別的行為也照樣通過）。
        Assert.Contains("JumpToDayEdge(forward: false)", keys);
        Assert.Contains("JumpToDayEdge(forward: true)", keys);
    }

    /// <summary>回放偏好（速度、勾選台數、自動接續、循環）要記得，且壞值退回預設。</summary>
    [Fact]
    public void 回放偏好會記住且壞值退回預設()
    {
        var source = SourceContract.Read(Code);

        // 鍵名以常數宣告（拼字只有一處），本體用的是常數名。
        Assert.Contains("\"playback.speed\"", source);
        Assert.Contains("\"playback.split\"", source);
        Assert.Contains("\"playback.auto_advance\"", source);
        Assert.Contains("\"playback.loop\"", source);

        var restore = SourceContract.BodyOf(source, "RestorePlaybackPreferences");
        Assert.Contains("SpeedSettingKey", restore);
        Assert.Contains("SplitSettingKey", restore);
        Assert.Contains("AutoAdvanceSettingKey", restore);
        Assert.Contains("LoopSettingKey", restore);
        // 越界／壞值一律走共用的還原函式（不是直接塞回 SelectedIndex，也不是直接轉整數）。
        Assert.Contains("PlaybackPreferenceValues.Index(", restore);
        Assert.Contains("PlaybackPreferenceValues.Count(", restore);
        Assert.Contains("PlaybackPreferenceValues.Bool(", restore);

        // 改動時就寫回，不必等關窗（關窗路徑有自己的一串收尾，漏掉就沒存到）。
        Assert.Contains("SavePlaybackPreferences();", SourceContract.BodyOf(source, "OnSpeedChanged"));
        Assert.Contains("SavePlaybackPreferences();", SourceContract.BodyOf(source, "OnCameraPickChanged"));

        // 寫回的必須是「勾選台數」，不是一個已經不存在的下拉索引。
        var save = SourceContract.BodyOf(source, "SavePlaybackPreferences");
        Assert.Contains("SplitSettingKey", save);
        Assert.Contains("SplitCount()", save);

        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("OnPlaybackPreferenceToggled", xaml);
    }

    /// <summary>事件跳轉（N／P 與按鈕）與「回到現在」都要能從畫面與鍵盤操作。</summary>
    /// <remarks>
    /// 現場是一段一段跳事件（事件清單要滑鼠去點），而「看到一半想回到最新畫面」原本得自己按
    /// End、再滑到最右邊、再看是哪一段。兩者都只移動既有清單的選取／共用落點規則，
    /// 不在這裡另寫第二份跳轉邏輯。
    /// </remarks>
    [Fact]
    public void 事件跳轉與回到現在都有按鈕與快捷鍵()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        var source = SourceContract.Read(Code);

        foreach (var (name, handler) in new[]
                 {
                     ("PrevEventButton", "OnPrevEventClicked"),
                     ("NextEventButton", "OnNextEventClicked"),
                     ("JumpToNowButton", "OnJumpToNowClicked"),
                 })
        {
            Assert.Contains($"x:Name=\"{name}\"", xaml);
            Assert.Contains($"Click=\"{handler}\"", xaml);
        }

        var keys = SourceContract.BodyOf(source, "OnPreviewKeyDown");
        Assert.Contains("StepEvent(+1)", keys);
        Assert.Contains("StepEvent(-1)", keys);
        Assert.Contains("Key.N", keys);
        Assert.Contains("Key.P", keys);

        // 事件跳轉只移動清單選取（由 OnEventSelected 走既有落點規則），不自己算時刻。
        var step = SourceContract.BodyOf(source, "StepEvent");
        Assert.Contains("PlaybackEventNavigation.NextIndex(", step);
        Assert.Contains("EventList.SelectedIndex = target;", step);
        Assert.DoesNotContain("PlayFrom(", step);

        // 「回到現在」用唯一一份落點規則，且跳今天要抑制事件避免多排一次載入。
        var now = SourceContract.BodyOf(source, "OnJumpToNowClicked");
        Assert.Contains("PlaybackSeekPlanner.ResolveAt(", now);
        Assert.Contains("_suppressSelectionReload = true;", now);
        Assert.Contains("DatePick.SelectedDate = now.Date;", now);
    }

    /// <summary>上次檢視的頻道要記得；開窗時「指定頻道」優先，其次才是記憶。</summary>
    [Fact]
    public void 上次檢視的頻道會被記住但指定頻道優先()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("\"playback.channel_id\"", source);

        var restore = SourceContract.BodyOf(source, "RestorePlaybackPreferences");
        Assert.Contains("_rememberedChannelId", restore);
        // 壞值（頻道被刪）必須退回 null，而不是塞一個不存在的 Id 讓開窗失敗。
        Assert.Contains("channelId > 0", restore);

        var load = SourceContract.BodyOf(source, "LoadChannels");
        // 整句比對條件式：只比對欄位名時，把指定頻道那個分支寫成永遠不成立也照樣通過。
        Assert.Contains(
            "if (_focusChannelId is { } focus && channels.FirstOrDefault(c => c.Id == focus) is { } match)",
            load);
        var rememberedAt = load.IndexOf("_rememberedChannelId", StringComparison.Ordinal);
        var focusAt = load.IndexOf("_focusChannelId", StringComparison.Ordinal);
        Assert.True(focusAt >= 0 && rememberedAt > focusAt, "指定頻道必須排在記憶的頻道之前");

        // 換台就寫回。
        Assert.Contains("SavePlaybackPreferences();", SourceContract.BodyOf(source, "OnChannelSelectionChanged"));
    }

    /// <summary>控制列必須分兩列：單列在窄螢幕上會把右端（先是狀態、再是同步鈕）默默裁掉。</summary>
    /// <remarks>
    /// 底部控制列是橫向 StackPanel，塞不下時最後幾個元素會被視窗邊緣切掉且沒有任何提示
    /// （與 AGENTS 記錄的「比視窗高的設定頁只是看不到、點不到」同一類）。操作員的畫面寬 1128，
    /// 扣掉側欄後只剩約 860，運輸＋步進＋狀態一定放不下。
    /// </remarks>
    [Fact]
    public void 控制列分兩列避免窄螢幕裁掉按鈕與狀態()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");

        Assert.Contains("x:Name=\"PlaybackControlsRow\"", xaml);
        Assert.Contains("x:Name=\"PlaybackStepRow\"", xaml);

        var second = xaml.IndexOf("x:Name=\"PlaybackStepRow\"", StringComparison.Ordinal);
        Assert.True(second > 0);

        // 運輸控制留在第一列；步進鈕與狀態列在第二列（狀態被裁掉時操作員看不到任何訊息）。
        var first = xaml[..second];
        Assert.Contains("x:Name=\"PlayPauseButton\"", first);
        Assert.Contains("x:Name=\"SpeedCombo\"", first);
        Assert.Contains("x:Name=\"PrevSegmentButton\"", xaml[second..]);
        Assert.Contains("x:Name=\"SyncNowButton\"", xaml[second..]);
        Assert.Contains("x:Name=\"StatusText\"", xaml[second..]);
    }

    /// <summary>循環要回到「這次播放的起點」，而且不得與自動續播搶順序。</summary>
    /// <remarks>
    /// 勾了循環還往下一段走＝永遠看不到第二輪；順序顛倒（自動續播在前）正是那個症狀。
    /// </remarks>
    [Fact]
    public void 循環回到本次播放起點且排在自動續播之前()
    {
        var source = SourceContract.Read(Code);
        var ended = SourceContract.BodyOf(source, "OnEnded");

        var loopAt = ended.IndexOf("LoopCheck.IsChecked", StringComparison.Ordinal);
        var autoAt = ended.IndexOf("AutoAdvanceCheck.IsChecked", StringComparison.Ordinal);
        Assert.True(loopAt >= 0 && autoAt > loopAt, "循環必須排在自動續播之前");

        var point = SourceContract.BodyOf(source, "LoopRestartPoint");
        // 有選取區間就回區間起點（與重播同一份落點規則），否則回本段開頭。
        // 條件式整句比對：只比對字串的話，把條件寫成永遠不成立也照樣通過（改壞驗證抓到過）。
        Assert.Contains("if (_rangeStartUtc is { } rangeStart && _rangeStopUtc is not null)", point);
        Assert.Contains("PlaybackSeekPlanner.Resolve(", point);
        Assert.Contains("new PlaybackSeekPlanner.Landing(finished, 0)", point);
    }

    /// <summary>播放讀數到毫秒（18:25:32:015），且主畫面與次畫面共用同一個格式。</summary>
    /// <remarks>
    /// 現場要求「秒數後面再加上張數」：同一秒內有幾十張影格，只到秒的讀數無法指出操作員
    /// 看到的是哪一張，而那個數字是要抄進報告的。兩邊各寫一份格式的話，同一個瞬間在
    /// 主畫面與次畫面會印出不同長度的字。
    /// </remarks>
    [Fact]
    public void 播放讀數到毫秒且主次畫面共用格式()
    {
        var source = SourceContract.Read(Code);

        var playhead = SourceContract.BodyOf(source, "ShowPlayheadTime");
        Assert.Contains("PlaybackClock.FormatInstant(", playhead);
        // 舊寫法（只到秒）不得回來。
        Assert.DoesNotContain("at:HH:mm:ss", playhead);

        var osd = SourceContract.BodyOf(source, "OsdText");
        Assert.Contains("PlaybackClock.FormatInstant(", osd);
        Assert.DoesNotContain("HH:mm:ss", osd);

        // 段內位置／長度維持秒級（相對值，毫秒只是噪音）。
        Assert.Contains("FormatTime(", playhead);
    }

    [Fact]
    public void 點次畫面會把該頻道切成主焦點()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("MouseLeftButtonDown", SourceContract.BodyOf(source, "CreatePane"));
        Assert.Contains("FocusPane(", SourceContract.BodyOf(source, "CreatePane"));

        var focus = SourceContract.BodyOf(source, "FocusPaneAsync");
        Assert.Contains("SwitchChannelAsync(pane.Channel.Id)", focus);

        // 換台是非同步的（先收檔、再載入索引）；續播若搶在載入之前，兩秒後就被那次
        // LoadSegments 的 StopPlayback 停掉，現場看到的是「放大後畫面停住」。
        var switchAt = focus.IndexOf("SwitchChannelAsync(", StringComparison.Ordinal);
        var resumeAt = focus.IndexOf("ResumePlaybackAt(", StringComparison.Ordinal);
        Assert.True(
            switchAt >= 0 && resumeAt > switchAt,
            "FocusPaneAsync 必須等 SwitchChannelAsync 完成（新頻道索引已載入）才續播。");
    }

    /// <summary>回放牆沒有分割下拉：要播幾路的唯一入口是左側勾選清單。</summary>
    [Fact]
    public void 回放牆沒有分割下拉且不硬編中文()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");

        // 同一個問題（要播幾路）不能有兩個答案：下拉與勾選清單並存時，操作員改了勾選
        // 卻看到下拉停在上一個值（或反之），而兩者都不會報錯。
        Assert.DoesNotContain("x:Name=\"SplitCombo\"", xaml);
        Assert.DoesNotContain("OnSplitChanged", xaml);
        Assert.DoesNotMatch(@"[\u4e00-\u9fff]", xaml);
    }

    [Fact]
    public void 書籤可用B鍵與播放器右鍵加入()
    {
        var source = SourceContract.Read(Code);

        // B 鍵與右鍵都要走到同一個加入路徑；少一個（例如只留右鍵）操作員就少了全鍵盤那條（§8.5）。
        Assert.Contains("Key.B", SourceContract.BodyOf(source, "OnPreviewKeyDown"));
        Assert.Contains("OnAddBookmarkClicked", SourceContract.BodyOf(source, "OnPreviewKeyDown"));

        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Matches(@"<MenuItem[^>]*x:Name=""AddBookmarkMenuItem""[^>]*Click=""OnAddBookmarkClicked""", xaml);
        Assert.Contains("<Border.ContextMenu>", xaml);
    }

    [Fact]
    public void 沒有正在播放的片段時不會靜默新增書籤()
    {
        var source = SourceContract.Read(Code);
        var add = SourceContract.BodyOf(source, "OnAddBookmarkClicked");

        // 沒有 _current 卻仍往下走，會標出一個 00:00 的假書籤；必須先擋住並回報。
        var guard = Regex.Match(add, @"_current is not SegmentRecord seg\)\s*\{([^}]*)\}");
        Assert.True(
            guard.Success && guard.Groups[1].Value.Contains("Playback.BookmarkNoSegment"),
            "OnAddBookmarkClicked 在沒有可播放片段時必須回報 Playback.BookmarkNoSegment 後 return。");
        Assert.Contains("_bookmarkRepo.Add(", add);
    }

    [Fact]
    public void 點書籤會依SelectSegment跳轉且不自行改選取()
    {
        var source = SourceContract.Read(Code);
        var jump = SourceContract.BodyOf(source, "OnBookmarkSelected");

        Assert.Contains("SelectSegment(", jump);
        Assert.DoesNotContain("SegmentList.SelectedItem =", jump);
    }

    [Fact]
    public void 書籤清單可重命名與刪除()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("UpdateNote(", SourceContract.BodyOf(source, "OnRenameBookmarkClicked"));
        Assert.Contains("Remove(", SourceContract.BodyOf(source, "OnDeleteBookmarkClicked"));

        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Matches(@"<MenuItem[^>]*x:Name=""RenameBookmarkMenuItem""[^>]*Click=""OnRenameBookmarkClicked""", xaml);
        Assert.Matches(@"<MenuItem[^>]*x:Name=""DeleteBookmarkMenuItem""[^>]*Click=""OnDeleteBookmarkClicked""", xaml);
    }

    [Fact]
    public void 時間軸拖曳期間只搬播放頭並在放開時才跳一段()
    {
        var source = SourceContract.Read(Code);

        // 拖曳預覽絕不啟動解碼：每移動一格就多開一個 ffmpeg，手感會直接爛掉，
        // 也讓「拖拽跳轉 < 300ms 出畫」的預算花在幾十個用不到的行程上（§8.5 驗收）。
        // 搬播放頭走 PlaceCursor（直線＋菱形帽一起搬）；直接改 _cursor 會漏掉菱形帽。
        var preview = SourceContract.BodyOf(source, "PreviewBandAt");
        Assert.Contains("PlaceCursor", preview);
        Assert.DoesNotContain("PlayFrom(", preview);
        Assert.DoesNotContain("new PlaybackSession", preview);

        Assert.Contains("PreviewBandAt(", SourceContract.BodyOf(source, "OnBandMouseMove"));

        // 真正的跳轉（含跨段）只在放開滑鼠時發生一次。
        var commit = SourceContract.BodyOf(source, "OnBandClicked");
        Assert.Contains("_scrubbing = false", commit);
        Assert.Contains("PlayFrom(", commit);

        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("MouseLeftButtonDown=\"OnBandScrubStart\"", xaml);
        Assert.Contains("MouseMove=\"OnBandMouseMove\"", xaml);
        Assert.Contains("MouseLeftButtonUp=\"OnBandClicked\"", xaml);
    }

    [Fact]
    public void 書籤由倉儲依通道與當日範圍載入()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("_bookmarkRepo.ListByRange(", SourceContract.BodyOf(source, "ReloadBookmarks"));
        Assert.Contains("ReloadBookmarks(", SourceContract.BodyOf(source, "LoadSegments"));
    }

    /// <summary>
    /// 關鍵幀索引必須真的被回放視窗用起來（§3.4「播放頭為關鍵幀吸附」）。
    ///
    /// <para>
    /// 這張表原本只建了 schema：索引沒人寫、刻度沒人畫，整條功能是死的而沒有任何錯誤訊息。
    /// 這裡守住四個接縫：
    /// </para>
    /// <para>
    /// （1）<c>LoadSegments</c> 要先同步載入既有索引再丟背景補建缺的——只做背景的話，
    /// 每次換日／換頻道都要等探測跑完才看得到刻度，而且重進同一天會閃一下才出現。
    /// </para>
    /// <para>
    /// （2）背景補建必須在 <c>Task.Run</c> 裡跑 ffprobe：對每個區段探測是百毫秒級
    /// （4 路 × 一天數十段＝數十秒），同步跑會讓換日／換頻道整個卡住。
    /// </para>
    /// <para>
    /// （3）世代編號必須遞增且被背景作業檢查：連續換日時舊探測的結果會畫到新的一天上，
    /// 操作員看到的是昨天錄影位置的刻度疊在今天的色帶上。
    /// </para>
    /// <para>
    /// （4）探測回空清單時不可寫入索引：寫了空的，<c>ListMissingIndexIds</c> 就再也不認為
    /// 這一段缺索引，壞檔或暫時讀不到的段永遠補不上。
    /// </para>
    /// <para>
    /// （5）既有索引要一趟 <c>ListForSegments</c> 查完，不可逐段查：一天的段數可達上千，
    /// 逐段查是上千次來回，而且全發生在換日／換頻道的 UI 執行緒上。
    /// </para>
    /// </summary>
    [Fact]
    public void 關鍵幀索引在背景補建且缺索引才探測且畫成刻度()
    {
        var source = SourceContract.Read(Code);

        var load = SourceContract.BodyOf(source, "LoadSegments");
        Assert.Contains("LoadKeyframeCache(", load);
        Assert.Contains("StartKeyframeIndexing(", load);
        Assert.Contains("Interlocked.Increment", load);

        var cache = SourceContract.BodyOf(source, "LoadKeyframeCache");
        Assert.Contains("ListForSegments(", cache);

        // 逐段 _keyframes.List(id) 是 N 次來回；一天上千段時換日／換頻道全卡在 UI 執行緒上。
        Assert.DoesNotContain("_keyframes.List(", cache);

        var index = SourceContract.BodyOf(source, "StartKeyframeIndexing");
        Assert.Contains("Task.Run(", index);
        Assert.Contains("ListMissingIndexIds(", index);
        Assert.Contains("KeyframeProbe.Probe(", index);
        Assert.Contains("_keyframes.Replace(", index);
        Assert.Contains("Volatile.Read", index);
        Assert.Contains("rows.Count > 0", index);

        // 刻度畫在 RenderBlocks 的同一個漏斗（縮放/換日/重畫都會跟上），密度判斷走 Storage 的純函式。
        Assert.Contains("RenderKeyframeTicks(", SourceContract.BodyOf(source, "RenderBlocks"));
        var ticks = SourceContract.BodyOf(source, "RenderKeyframeTicks");
        Assert.Contains("_keyframeCache", ticks);
        Assert.Contains("PlaybackKeyframeDensity.ShouldDraw", ticks);
        Assert.Contains("KeyframeTickMinPx", ticks);
        Assert.Contains("BandCanvas.Children.Add", ticks);
    }

    /// <summary>
    /// 回放日曆「當天有錄影」粗體＋藍字（§3.4）是視覺狀態，桌面端沒有 WPF 執行期驗不到，
    /// 這裡守住四件一改就錯、而且光看畫面不一定發現的事：
    ///
    /// <para>
    /// （1）標記必須掛 CalendarOpened——彈窗的 Calendar 是開啟當下才建的，掛在別的事件上
    /// 第一次開永遠抓不到本體，標記整批靜默失效（不報錯、畫面只是沒粗體沒藍字）。
    /// </para>
    /// <para>
    /// （2）每一格都必須寫回兩種狀態——CalendarDayButton 會被重複使用，只標不取消的話
    /// 上個月的樣子會跟著按鈕流到下個月（實測換月後舊值仍在）。
    /// </para>
    /// <para>
    /// （3）字色必須設在日字的 TextElement.Foreground 上，不許設在按鈕的 Foreground 上——
    /// 兩者是不同的 DP、模板不接這座橋，設在按鈕上屬性讀值會變、畫面永遠是樣式白
    /// （探針以紅字實測：像素完全不變），正是「看起來有改到、上機沒效果」的失敗樣態。
    /// </para>
    /// <para>
    /// （4）無錄影日必須 ClearValue 退回樣式，不能寫死白色：樣式日後改色，
    /// 被寫死的格子不會跟著改。
    /// </para>
    /// </summary>
    [Fact]
    public void 日曆有錄影日逐格寫回粗體與藍字且字色設在日字上()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("CalendarOpened=\"OnCalendarOpened\"", xaml);

        var source = SourceContract.Read(Code);
        var opened = SourceContract.BodyOf(source, "OnCalendarOpened");
        Assert.Contains("QueueRecordingDayMarks", opened);
        Assert.Contains("DisplayDateChanged", opened);
        Assert.Contains(
            "ApplyRecordingDayMarks",
            SourceContract.BodyOf(source, "QueueRecordingDayMarks"));

        var marks = SourceContract.BodyOf(source, "ApplyRecordingDayMarks");
        Assert.Contains("FontWeights.Bold", marks);
        Assert.Contains("FontWeights.Normal", marks);

        // 口徑必須與 LoadSegments 同源：錯一條（final 過濾或時區算法），標記清單就會對不上。
        Assert.Contains("HasSegmentsInWindows", marks);
        Assert.Contains("ConvertTimeToUtc", marks);

        // 藍字接縫：設在日字上、清本機值退回樣式、且不許改寫成死接縫（按鈕上的 Foreground）。
        Assert.Contains("text.Foreground = s_recordedDayForeground", marks);
        Assert.Contains("TextElement.ForegroundProperty", marks);
        Assert.DoesNotContain("buttons[i].Foreground", marks);
        Assert.Contains("s_recordedDayForeground", source);

        // 找不到日字就整段跳過，藍字會靜默消失——DayText 必須真的走視覺樹找 TextBlock。
        var dayText = SourceContract.BodyOf(source, "DayText");
        Assert.Contains("VisualTreeHelper.GetChild", dayText);
        Assert.Contains("is TextBlock text", dayText);

        // 而且 null 早退不許提到查找之前：return null 放最前面，下面的查找程式碼還在、
        // 字串檢查全過，但實際執行永遠回 null，藍字整批靜默不生效。
        Assert.True(
            dayText.IndexOf("is TextBlock text", StringComparison.Ordinal)
                < dayText.IndexOf("return null", StringComparison.Ordinal),
            "DayText 必須先找日字再回 null；null 放在查找之前會讓藍字靜默失效");
    }

    /// <summary>
    /// 日曆藍色必須畫在「有錄影的那一天」：日期一律取自每一格自己的 DataContext。
    ///
    /// <para>
    /// 現場回報「11/18、11/19 有錄影，藍色卻出現在 11/11、11/12」——整整早了一週。
    /// 舊寫法用「每月 1 日往前推 offset」推算第 0 格，再逐格 +1 天；而 WPF 的月曆固定畫滿
    /// 6 週，第一列可能是上個月底的整整一週（探針實測：DisplayDate=2026-11-01，1 日是星期日、
    /// offset 算出 0，實際第一格卻是 10/25），整份查詢窗比按鈕晚了 7 天，於是 11/18 的錄影
    /// 被畫在 11/11 上、11/19 畫在 11/12 上：日期錯了，日誌卻是乾淨的，只有操作員看得出不對。
    /// </para>
    /// <para>
    /// 按鈕自己的 DataContext 就是它顯示的那一天（探針逐格印出 10/25、10/26…全對得上），
    /// 既不依賴收集順序，也不依賴 WPF 的補格規則——那條規則沒有文件保證，換個
    /// DisplayDateStart 就變一次。
    /// </para>
    /// </summary>
    [Fact]
    public void 日曆標記的日期取自每一格自己的DataContext而不是推算格位()
    {
        var marks = SourceContract.BodyOf(SourceContract.Read(Code), "ApplyRecordingDayMarks");

        Assert.Contains("DataContext is DateTime", marks);
        Assert.Contains("ConvertTimeToUtc(cell.Day)", marks);

        // 推算格位留著就會重現「整週位移」：這兩行正是算出 11/01 當第一格的那段。
        Assert.DoesNotContain("firstCell", marks);
        Assert.DoesNotContain("AddDays(-offset)", marks);
        Assert.DoesNotContain("buttons[i]", marks);
    }

    /// <summary>
    /// 主時間列刻度與滾輪縮放（§3.4「時間刻度依縮放層級切換」、§8.5「主時間列：刻度／滾輪無級縮放，
    /// 縮放中心跟隨游標」）。桌面端沒有 WPF 執行期，刻度畫面驗不到，這裡守住三個一改就錯的接縫：
    ///
    /// <para>
    /// （1）縮放必須掛在帶子的 MouseWheel 上、刻度必須畫在 RulerCanvas——缺任何一個，
    /// 滾輪沒反應或刻度列永遠空白，而且都不會報錯。
    /// </para>
    /// <para>
    /// （2）帶子的點擊與游標換算必須走檢視窗（<c>TimeAtFraction</c>/<c>FractionOf</c>）——
    /// 退回舊的「全日窗比例」公式（frac×1440）的話，縮放後點擊會跳到完全不同的時刻：
    /// 畫面停在 10:30、跳轉卻落在 10:00 附近，比沒縮放更容易誤判錄影位置。
    /// </para>
    /// <para>
    /// （3）載入新的一天必須重設為全日窗——留著前一日的縮放窗看新的一天，
    /// 帶子上是一片對不到資料的空白。
    /// </para>
    /// </summary>
    [Fact]
    public void 時間軸有主時間列刻度與滾輪縮放且帶子換算走檢視窗()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("MouseWheel=\"OnBandMouseWheel\"", xaml);
        Assert.Contains("x:Name=\"RulerCanvas\"", xaml);

        var source = SourceContract.Read(Code);

        var wheel = SourceContract.BodyOf(source, "OnBandMouseWheel");
        Assert.Contains("PlaybackTimelineScale.Zoom", wheel);
        Assert.Contains("RenderBlocks", wheel);

        var ruler = SourceContract.BodyOf(source, "RenderRuler");
        Assert.Contains("RulerCanvas", ruler);
        Assert.Contains("PlaybackTimelineScale.Ticks", ruler);

        var click = SourceContract.BodyOf(source, "OnBandClicked");
        Assert.Contains("TimeAtFraction", click);
        Assert.DoesNotContain("AddMinutes(frac * 1440)", click);

        var cursor = SourceContract.BodyOf(source, "UpdateCursor");
        Assert.Contains("FractionOf", cursor);

        var load = SourceContract.BodyOf(source, "LoadSegments");
        Assert.Contains("PlaybackTimelineScale.FullDay", load);
    }

    /// <summary>
    /// 單擊次畫面必須放大成單畫面（§8.5 主焦點，操作者回饋）：點擊路徑要「格數切到 1 →
    /// 頻道換成點到那台 → 從原播放頭續播」，三者缺一都有對應的壞掉畫面。
    /// <para>
    /// （1）FocusPane 沒把勾選收斂成一台：點次畫面只是把焦點換到左上角、牆還維持原路數，
    /// 操作員要的「放大成單畫面」沒發生。
    /// </para>
    /// <para>
    /// （2）沒記播放頭就換頻道：ChannelCombo 一動就同步 LoadSegments→StopPlayback，
    /// 放大後回到停在原點——「在多路回放時單擊放大」的瞬間反而把畫面停掉。
    /// </para>
    /// <para>
    /// （3）次畫面沒掛 MouseLeftButtonDown（或沒接到 FocusPane）：整組點擊放大靜默失效，
    /// 游標還是手型、提示也在，對操作員是「介面說可以點、點了沒反應」。
    /// </para>
    /// <para>
    /// （4）主畫面格（焦點台，通常是攝影機 01）沒掛點擊：02～04 點了會放大、01 不會——
    /// 焦點台永遠排在主格、沒有次畫面格，漏掉這條就是操作員回報的「01 不行」。
    /// </para>
    /// </summary>
    [Fact]
    public void 單擊次畫面放大成單畫面且播放頭不斷()
    {
        var source = SourceContract.Read(Code);

        var focus = SourceContract.BodyOf(source, "FocusPaneAsync");
        // 放大成單畫面＝只勾點到的那台（路數由勾選台數決定，沒有第二個下拉要同步）。
        Assert.Contains("SetCheckedCameras([pane.Channel.Id])", focus);
        Assert.Contains("SwitchChannelAsync(", focus);
        Assert.Contains("ResumePlaybackAt", focus);
        Assert.Contains("_current.StartUtc.AddSeconds(_posInside)", focus);

        // 續播一定要排在換台（含載入索引）之後，否則會被那次載入停掉。
        Assert.True(
            focus.IndexOf("SwitchChannelAsync(", StringComparison.Ordinal)
                < focus.IndexOf("ResumePlaybackAt(", StringComparison.Ordinal),
            "放大後續播必須等新頻道載入完成。");

        var switchChannel = SourceContract.BodyOf(source, "SwitchChannelAsync");
        Assert.Contains("LoadChannels()", switchChannel);
        Assert.Contains("await ReloadForPlaybackAsync()", switchChannel);

        var resume = SourceContract.BodyOf(source, "ResumePlaybackAt");
        Assert.Contains("SelectSegment", resume);
        Assert.Contains("PlayFrom", resume);

        var create = SourceContract.BodyOf(source, "CreatePane");
        Assert.Contains("MouseLeftButtonDown", create);
        Assert.Contains("FocusPane", create);
        Assert.Contains("Playback.PaneTip", create);

        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("MouseLeftButtonDown=\"OnMainPlayerClicked\"", xaml);

        var mainClick = SourceContract.BodyOf(source, "OnMainPlayerClicked");
        Assert.Contains("_panes.Count == 0", mainClick);
        Assert.Contains("SetCheckedCameras([focusId])", mainClick);
    }

    /// <summary>
    /// 縮放滑桿必須與滾輪共用同一個檢視窗（§8.5 主時間列「刻度 / 縮放滑桿 / 滾輪無級縮放」）：
    /// 滑桿是粗調、滾輪是跟游標的細調，兩者各管各的窗就會出現「滑桿在中段、畫面卻貼著秒級」的錯位。
    /// <para>
    /// （1）滑桿沒掛 ValueChanged、或 handler 沒換窗重畫：拖了完全沒反應。
    /// </para>
    /// <para>
    /// （2）滑桿值沒經 RenderBlocks 單一漏斗回同步：滾輪縮放後滑桿停在舊位置，
    /// 操作員再拖一下會從錯誤的窗寬起跳。
    /// </para>
    /// </summary>
    [Fact]
    public void 縮放滑桿與滾輪共用同一檢視窗()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("x:Name=\"ZoomSlider\"", xaml);
        Assert.Contains("ValueChanged=\"OnZoomSliderChanged\"", xaml);

        var source = SourceContract.Read(Code);

        var slider = SourceContract.BodyOf(source, "OnZoomSliderChanged");
        Assert.Contains("SpanSecondsFromSliderValue", slider);
        Assert.Contains("RenderBlocks", slider);
        Assert.Contains("_view =", slider);

        var funnel = SourceContract.BodyOf(source, "RenderBlocks");
        Assert.Contains("SyncZoomSlider", funnel);

        var sync = SourceContract.BodyOf(source, "SyncZoomSlider");
        Assert.Contains("SliderValueFromSpan", sync);
        Assert.Contains("_syncingZoomSlider", sync);
    }

    /// <summary>
    /// 通道色帶列必須跟著牆的組成與檢視窗重畫（§8.5「色帶按通道橫向排列，多路同時比對一目了然」）：
    /// 每一格（主＋次）在帶子上方各佔一排，畫該通道當日的錄影涵蓋；主畫面邊框與色帶同色。
    /// <para>
    /// （1）色帶列沒掛在 RenderBlocks 漏斗：滾輪縮放或換日後色帶停在舊窗，跟主帶子對不齊。
    /// </para>
    /// <para>
    /// （2）色帶列沒畫次畫面（pane.Segments）：只剩焦點台一排，多路比對失去意義——
    /// 操作員要的就是「一眼看到哪台哪段沒錄」。
    /// </para>
    /// <para>
    /// （3）牆邊框沒上通道色：色帶列對不回畫面，只能靠 OSD 讀名字逐格比對。
    /// </para>
    /// </summary>
    [Fact]
    public void 通道色帶列跟隨牆的組成與檢視窗()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("x:Name=\"ChannelBandsCanvas\"", xaml);

        var source = SourceContract.Read(Code);

        var bands = SourceContract.BodyOf(source, "RenderChannelBands");
        Assert.Contains("ChannelBandsCanvas", bands);
        Assert.Contains("_bandSegments", bands);
        Assert.Contains("pane.Segments", bands);
        Assert.Contains("View()", bands);

        var funnel = SourceContract.BodyOf(source, "RenderBlocks");
        Assert.Contains("RenderChannelBands", funnel);

        var rebuild = SourceContract.BodyOf(source, "RebuildPanes");
        Assert.Contains("RenderChannelBands", rebuild);
        Assert.Contains("ChannelBrush", rebuild);

        var create = SourceContract.BodyOf(source, "CreatePane");
        Assert.Contains("ChannelBrush", create);
    }

    /// <summary>
    /// 選擇區間窗必須能重播與匯出（§8.5「拖拽選取範圍 → 立即可重播此段 / 匯出此段」）：
    /// Shift+左鍵拖出區間、右鍵選單兩項動作、重播越過盡頭自動停、匯出精靈預填起止。
    /// <para>
    /// （1）帶子拖曳沒分流 Shift：選取與拖曳預覽互搶同一個手势，操作員永遠選不出區間。
    /// </para>
    /// <para>
    /// （2）重播沒設/沒檢查 _rangeStopUtc：會一路播到片段尾，「重播此段」變成「重播這天」。
    /// </para>
    /// <para>
    /// （3）匯出精靈沒預填起止：選好的區間還要手打日期時間，選取形同虛設。
    /// </para>
    /// </summary>
    [Fact]
    public void 帶子拖拽選取區間可重播與匯出()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("Click=\"OnReplayRangeClicked\"", xaml);
        Assert.Contains("Click=\"OnExportRangeClicked\"", xaml);

        var source = SourceContract.Read(Code);

        var scrub = SourceContract.BodyOf(source, "OnBandScrubStart");
        Assert.Contains("ModifierKeys.Shift", scrub);
        Assert.Contains("_selecting = true", scrub);

        var move = SourceContract.BodyOf(source, "OnBandMouseMove");
        Assert.Contains("UpdateRangeSelection", move);

        var clicked = SourceContract.BodyOf(source, "OnBandClicked");
        Assert.Contains("_selecting", clicked);

        var blocks = SourceContract.BodyOf(source, "RenderBlocks");
        Assert.Contains("RenderSelectionWindow", blocks);

        var replay = SourceContract.BodyOf(source, "OnReplayRangeClicked");
        Assert.Contains("PlayFrom", replay);
        Assert.Contains("_rangeStopUtc", replay);

        var frame = SourceContract.BodyOf(source, "RenderMainFrame");
        Assert.Contains("_rangeStopUtc", frame);

        var export = SourceContract.BodyOf(source, "OnExportRangeClicked");
        Assert.Contains("range.StartUtc", export);
        Assert.Contains("ExportWindow", export);

        var exportWindow = SourceContract.Read("src/HeliVMS.App/ExportWindow.xaml.cs");

        // 參數存在不等於有預填：斷言要卡在「把起止寫進時間欄」那一段，
        // 只留參數不接線時匯出精靈仍是預設整天，選取形同虛設。
        Assert.Contains("focusFromUtc is { } from", exportWindow);
        Assert.Contains("StartTime.Text = fromLocal.ToString", exportWindow);
        Assert.Contains("EndTime.Text = toLocal.ToString", exportWindow);
    }

    /// <summary>
    /// 錄影是一段一個檔，「重播所選區間」選的範圍通常跨好幾段。舊行為只播起點所在那一段，
    /// 到段尾就停住並回報「區間播畢」：選了 10:00–10:30，實際只看得到 10:00–10:05，
    /// 而畫面上沒有任何線索說明少了什麼——當成佐證播放時這就是錯的影片。
    /// </summary>
    [Fact]
    public void 區間重播跨段會接著播下一段並保留結束上界()
    {
        var source = SourceContract.Read(Code);
        var ended = SourceContract.BodyOf(source, "OnEnded");

        Assert.Contains("_rangeStopUtc is { } rangeStopUtc", ended);
        Assert.Contains("FindNextSegment(seg)", ended);
        Assert.Contains("nextInRange.StartUtc < rangeStopUtc", ended);

        // 上界必須在 PlayFrom 之後補回來：PlayFrom 會清掉它（屬於上一次操作），
        // 少這一行就變成「一路播到當日最後一段」。
        var play = ended.IndexOf("PlayFrom(nextInRange, 0)", StringComparison.Ordinal);
        var restore = ended.IndexOf("_rangeStopUtc = rangeStopUtc;", StringComparison.Ordinal);
        Assert.True(play >= 0 && restore > play, "跨段續播要先把播放上界補回來，再離開這個分支。");
    }

    /// <summary>
    /// 選取區間內已經沒有下一段時，重播要在這裡收尾，不能掉進「自動續播」。
    /// </summary>
    /// <remarks>
    /// 自動續播看的是整天的下一段，不是選取範圍的下一段：區間播完而後面還有錄影時，
    /// 它會接著播一段完全在選取之外的影片（第一格就撞上播放上界再停住），畫面上閃過
    /// 一段與選取無關的畫面，接著才說「區間播畢」——操作員會以為自己選錯了段。
    /// </remarks>
    [Fact]
    public void 區間播完不會接著播選取範圍外的一段()
    {
        var source = SourceContract.Read(Code);
        var ended = SourceContract.BodyOf(source, "OnEnded");

        var autoAdvance = ended.IndexOf("AutoAdvanceCheck.IsChecked == true", StringComparison.Ordinal);
        Assert.True(autoAdvance > 0, "找不到自動續播分支。");

        // 區間分支必須在自動續播之前就把畫面收乾淨並離開方法。
        var beforeAutoAdvance = ended[..autoAdvance];
        Assert.Contains("Playback.RangeEnded", beforeAutoAdvance);
        Assert.Contains("StopSync()", beforeAutoAdvance);
        Assert.Contains("SetIdleUi()", beforeAutoAdvance);
    }

    /// <summary>
    /// §8.5 回放清單的其餘可達項：16× 速度、1–4 數字鍵選路、右鍵快照。
    /// <para>
    /// （1）速度選單加了 16× 但 <c>GetSpeed</c> 沒對應索引：畫面顯示 16× 實際仍以 1× 播，
    /// 越過整點對事件時對不上。
    /// </para>
    /// <para>
    /// （2）數字鍵沒改 <c>ChannelCombo.SelectedIndex</c>：牆前面只能回頭用滑鼠點下拉，
    /// 全螢幕操作時等於沒有這個快捷鍵。
    /// </para>
    /// <para>
    /// （3）快照沒接 PngBitmapEncoder：右鍵選單出現卻存不出檔案。
    /// </para>
    /// <para>
    /// 時間跳轉輸入框已移除：定位一律走時間軸點擊、事件、書籤與方向鍵。同一個問題不要有
    /// 兩個入口——打錯格式只換來一行提示，而時間軸就在旁邊。
    /// </para>
    /// </summary>
    [Fact]
    public void 回放整合清單有十六倍速數字鍵選路與右鍵快照()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("Content=\"16×\"", xaml);
        Assert.Contains("Click=\"OnSnapshotClicked\"", xaml);

        // 時間跳轉的輸入框與按鈕整組消失。
        Assert.DoesNotContain("PlaybackTimeJumpBox", xaml);
        Assert.DoesNotContain("OnTimeJumpClicked", xaml);

        var source = SourceContract.Read(Code);
        Assert.DoesNotContain("JumpToLocalTime", source);
        Assert.DoesNotContain("PlaybackTimeJump", source);

        var speed = SourceContract.BodyOf(source, "GetSpeed");
        Assert.Contains("5 => 16", speed);

        var keys = SourceContract.BodyOf(source, "OnPreviewKeyDown");
        Assert.Contains("Key.D1", keys);
        Assert.Contains("Key.NumPad1", keys);
        Assert.Contains("ChannelCombo.SelectedIndex", keys);

        var snapshot = SourceContract.BodyOf(source, "OnSnapshotClicked");
        Assert.Contains("PngBitmapEncoder", snapshot);
        Assert.Contains("encoder.Save(", snapshot);
        Assert.Contains("snapshots", snapshot);

        var i18n = SourceContract.BodyOf(source, "ApplyI18n");
        Assert.Contains("Snapshot.Capture", i18n);
    }

    /// <summary>
    /// 回放牆的多路容量與拖入即播（§8.5）：分割選單多了 9／16，但同時能播的路數受頻道數夾限，
    /// 並且把即時監看的畫面拖進來就能直接開播。
    /// <para>
    /// （1）只加分割選單、容量沒算：選 16 而只有 4 台時畫面只長出 4 格卻毫無說明，
    /// 操作員會以為剩下的格子壞了。
    /// </para>
    /// <para>
    /// （2）拖放兩端各寫一份格式字串：任一邊打錯字就是「拖了完全沒反應」，
    /// 沒有錯誤也沒有日誌，所以兩端都必須引用 <c>DragFormats.ChannelId</c>。
    /// </para>
    /// <para>
    /// （3）拖進來只換台不開播：§8.5 寫的是「立即回放」，停在靜止畫面等於沒做。
    /// </para>
    /// </summary>
    [Fact]
    public void 回放牆路數來自勾選且容量受限且可拖入即播()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("AllowDrop=\"True\"", xaml);
        Assert.Contains("Drop=\"OnPlaybackDrop\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"PlaybackWallCapacity\"", xaml);
        // 分割下拉已移除：多路只能靠勾選清單，畫面資料夾裡不再有第二個路數選單。
        Assert.DoesNotContain("x:Name=\"SplitCombo\"", xaml);

        var source = SourceContract.Read(Code);

        // 路數只有一個來源（勾選台數）；每一格的解碼預算仍取自量測過的預算表。
        var split = SourceContract.BodyOf(source, "SplitCount");
        Assert.Contains("_cameraPicks.Count(p => p.IsChecked)", split);
        Assert.DoesNotContain("SplitCombo", split);

        var geometry = SourceContract.BodyOf(source, "ApplyPlayerFrameGeometry");
        Assert.Contains("PlaybackWallCapacity.Effective", geometry);
        Assert.Contains("WallCapacityText", geometry);

        var drop = SourceContract.BodyOf(source, "OnPlaybackDrop");
        Assert.Contains("FocusChannelAndPlay", drop);

        var play = SourceContract.BodyOf(source, "FocusChannelAndPlayAsync");
        Assert.Contains("PlayFrom", play);
        Assert.Contains("SwitchChannelAsync(", play);

        // §8.5「立即回放」：先把頻道切過去並載入當日索引，才開播。倒過來的話，
        // 開播後兩秒被載入停掉，畫面就停在第一幀。
        Assert.True(
            play.IndexOf("SwitchChannelAsync(", StringComparison.Ordinal)
                < play.IndexOf("PlayFrom(", StringComparison.Ordinal),
            "拖入回放必須等新頻道索引載入完成才開播。");

        var pick = SourceContract.BodyOf(source, "TryGetDroppedChannelId");
        Assert.Contains("DragFormats.ChannelId", pick);

        var main = SourceContract.Read("src/HeliVMS.App/MainWindow.xaml.cs");
        var move = SourceContract.BodyOf(main, "OnCellMouseMove");
        Assert.Contains("ModifierKeys.Control", move);
        Assert.Contains("DragDrop.DoDragDrop", move);
        Assert.Contains("DragFormats.ChannelId", move);
    }

    /// <summary>
    /// 播放頭是直線加頂端菱形（§8.5「播放頭(菱形)」）。
    /// <para>
    /// 只有直線時，操作員看到一條白線卻看不出頭在哪一端，也容易與選擇區間窗的方形區塊混淆。
    /// 菱形帽必須與線身一起搬（<c>PlaceCursor</c>），分開搬會在只改到一邊時讓菱形脫離線頂。
    /// </para>
    /// </summary>
    [Fact]
    public void 播放頭是直線加頂端菱形且兩者一起搬動()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("CursorCapSize", source);
        Assert.Contains("RotateTransform(45", source);

        var place = SourceContract.BodyOf(source, "PlaceCursor");
        Assert.Contains("Canvas.SetLeft(_cursor,", place);
        Assert.Contains("Canvas.SetLeft(_cursorCap,", place);

        // 隱藏路徑也要整組一起藏：只藏線身會留下孤兒菱形漂在帶子上。
        var hide = SourceContract.BodyOf(source, "HideCursor");
        Assert.Contains("_cursor,", hide);
        Assert.Contains("_cursorCap", hide);

        Assert.Contains("PlaceCursor", SourceContract.BodyOf(source, "UpdateCursor"));
        Assert.Contains("HideCursor", SourceContract.BodyOf(source, "UpdateCursor"));
        Assert.Contains("PlaceCursor", SourceContract.BodyOf(source, "PreviewBandAt"));

        // 重畫帶子時兩者都要保留，任一被清掉就再也回不來（RenderBlocks 會移除其他孩子）。
        Assert.Contains("_cursorCap", SourceContract.BodyOf(source, "RenderBlocks"));
    }

    /// <summary>
    /// §8.5 收尾：可收合側欄，以及選擇區間窗的起止手柄。
    /// <para>
    /// （1）側欄收合只改按鈕文字而欄寬照舊時，按下去畫面一格都沒變大——9／16 分割最需要的
    /// 就是這些寬度，所以斷言要卡在欄寬與可見性，不是只有事件有接。
    /// </para>
    /// <para>
    /// （2）手柄的命中與拖曳計算在 <c>HeliVMS.Shared.PlaybackRangeHandle</c>（另有行為測試）；
    /// 這裡只卡「視窗端接的是那份計算」，避免又在自己身上寫第二套而兩邊行為不同步。
    /// </para>
    /// </summary>
    [Fact]
    public void 側欄可收合且選擇區間可用起止手柄精修()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");
        Assert.Contains("x:Name=\"SideColumn\"", xaml);
        Assert.Contains("x:Name=\"SidePanel\"", xaml);
        Assert.Contains("Click=\"OnSidebarToggleClicked\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"PlaybackSidebarToggle\"", xaml);

        var source = SourceContract.Read(Code);

        var toggle = SourceContract.BodyOf(source, "OnSidebarToggleClicked");
        Assert.Contains("SideColumn.Width", toggle);
        Assert.Contains("GridLength(0)", toggle);
        Assert.Contains("Visibility.Collapsed", toggle);
        Assert.Contains("ApplyPlayerFrameGeometry", toggle);

        var scrub = SourceContract.BodyOf(source, "OnBandScrubStart");
        Assert.Contains("PlaybackRangeHandle.HitEdge", scrub);
        Assert.Contains("_rangeResizeEdge", scrub);

        var resize = SourceContract.BodyOf(source, "ResizeRangeSelection");
        Assert.Contains("PlaybackRangeHandle.Drag", resize);

        var move = SourceContract.BodyOf(source, "OnBandMouseMove");
        Assert.Contains("ResizeRangeSelection", move);

        // 手柄要看得到才抓得到：兩端各一條亮色豎條。
        Assert.Contains("GripWidth", SourceContract.BodyOf(source, "RenderSelectionWindow"));

        var i18n = SourceContract.BodyOf(source, "ApplyI18n");
        Assert.Contains("SidebarToggleButton", i18n);
        Assert.Contains("Playback.SidebarHide", i18n);
    }

    /// <summary>
    /// 勾選清單在開窗初始化期間不可重建回放牆（2026-10-19 事故的同一條路徑）。
    ///
    /// <para>
    /// 第一次 <c>LoadChannels</c> 建立勾選清單時，CheckBox 綁到 <c>IsChecked = true</c> 會送出
    /// Checked → <c>OnCameraPickChanged</c> → RebuildPanes，此刻 PlayerFrame／PlayerArea 還沒建立，
    /// NullReferenceException 被 DispatcherUnhandledException 吞掉（Handled = true），
    /// 現場症狀是「按回放完全沒反應」——沒有對話框、沒有畫面，只有 helivms-crash.log
    /// 裡一行 RebuildPanes ← OnCameraPickChanged ← RebuildCameraPicks。
    /// </para>
    /// <para>
    /// 斷言卡三點：XAML 的觸發來源還在（這條路徑真實存在）、handler 在 rebuild 前早退、
    /// 建構子在 InitializeComponent 與 LoadChannels 之後才放行。去掉任一點事故就回來。
    /// </para>
    /// </summary>
    [Fact]
    public void 勾選清單在開窗初始化期間不重建畫面以免回放視窗開不起來()
    {
        var xaml = SourceContract.Read("src/HeliVMS.App/PlaybackWindow.xaml");

        // 觸發來源：勾選清單的 CheckBox 在建好、綁上 IsChecked 初值時就會送出 Checked。
        Assert.Matches(
            @"x:Name=""CameraCheckList""[\s\S]*?Checked=""OnCameraPickChanged""",
            xaml);

        var source = SourceContract.Read(Code);
        var onPick = SourceContract.BodyOf(source, "OnCameraPickChanged");

        // 早退必須是真的 if 判斷式，不是只出現在註解裡；且必須在重建之前。
        var guard = onPick.IndexOf("if (!_uiReady", StringComparison.Ordinal);
        Assert.True(guard >= 0, "OnCameraPickChanged 必須在 _uiReady 就緒前早退，否則初始勾選時會 NRE。");
        Assert.True(
            guard < onPick.IndexOf("RebuildPanes(", StringComparison.Ordinal),
            "_uiReady 的早退必須在 RebuildPanes 之前；放在後面擋不住建立勾選清單時的那次重建。");

        var ready = source.IndexOf("_uiReady = true", StringComparison.Ordinal);
        Assert.True(
            ready > source.IndexOf("InitializeComponent()", StringComparison.Ordinal),
            "_uiReady 只能在 InitializeComponent 完成後置位；提前放行等於沒有守衛。");
        Assert.True(
            ready > source.IndexOf("LoadChannels();", StringComparison.Ordinal),
            "_uiReady 必須晚於 LoadChannels()：初始勾選就是在那裡建立的。");
    }

    /// <summary>
    /// 索引對帳：索引說有、磁碟上卻不存在的段（幽靈段）必須在三條列段路徑上都被濾掉，
    /// 而且要就地寫回索引，讓日曆與用量統計下一輪自己修正（2026-10 使用者回報「D 磁碟
    /// 錄影資料刪了、回放清單還列著」）。
    ///
    /// <para>
    /// （1）只有 LoadSegments 接：開日清單看得到實情，但播放尾端跨段（FindNextSegment）
    /// 會跳到幽靈段——ffmpeg 打不開就結束，使用者只看到「按了沒反應」，這正是投訴的第二幕。
    /// </para>
    /// <para>
    /// （2）只剩次畫面的 LoadPaneSegments 沒接：多路比對時次畫面永遠是空的，母畫面卻有，
    /// 操作員會以為那台攝影機當天沒錄。
    /// </para>
    /// <para>
    /// （3）提示不講清楚：清單突然變短，不解釋是「檔案不見了」而不是「沒有錄影」，
    /// 第一反應就是系統壞了。磁碟掉線（Unverified）與檔案真的不在（Missing）必須分開講，
    /// 否則一顆拔掉的資料碟會被說成錄影全部遺失。
    /// </para>
    /// <para>
    /// （4）對帳失敗（權限、磁碟忙碌）不可讓回放視窗打不開：寧可暫時多列一段，也不要
    /// 整個視窗只剩錯誤訊息。
    /// </para>
    /// </summary>
    [Fact]
    public void 回放三條列段路徑都會濾掉幽靈段並解釋缺段()
    {
        var source = SourceContract.Read(Code);

        // ReconcileSegments 的簽章帶 tuple 回傳型別（`private (…) ReconcileSegments(`），
        // 不符合 SourceContract 的方法簽章樣式，故直接掃原始碼。
        Assert.Contains("_reconciler.VerifyExisting(", source);
        Assert.Contains("report.MarkedMissing", source);
        Assert.Contains("report.Unverified", source);

        // 逐檔檢查失敗時原樣放行：多列一段也不要讓整個回放視窗只剩錯誤訊息。
        Assert.Contains("return (rows, 0, 0);", source);

        var callers = Regex.Matches(source, @"ReconcileSegments\(")
            .Select(m => SourceContract.EnclosingMethod(source, m.Index))
            .ToHashSet();
        Assert.Contains("LoadSegments", callers);
        // 跨段跳轉、循環起點與跨日續播共用 SegmentsForDay（已含對帳）；這條路徑就是當年投訴的第二幕。
        Assert.Contains("SegmentsForDay", callers);
        Assert.Contains("LoadPaneSegments", callers);

        var load = SourceContract.BodyOf(source, "LoadSegments");
        Assert.Contains("Playback.MissingSegments", load);
        Assert.Contains("Playback.DiskNotReady", load);
    }

    /// <summary>
    /// 錄影當下失敗的段（corrupt）與「檔案被汰除」（missing）必須分開講，原因放進工具提示：
    /// 現場 ch107 一百多列 corrupt 沒有任何解釋，操作員把「攝影機拒絕連線」誤讀成系統壞了。
    ///
    /// 兩個順序上的細節：(1) 沒有失敗段時必須把上一輪的工具提示清掉，否則換日之後
    /// 游標停在提示列還在描述前一天的失敗；(2) ShowEmptyState 也要清——清單空了，
    /// 提示還留著「有失敗段」的訊息一樣是說謊。
    /// </summary>
    [Fact]
    public void 回放提示會說明錄影失敗的段數並把原因放進工具提示()
    {
        var source = SourceContract.Read(Code);
        var load = SourceContract.BodyOf(source, "LoadSegments");

        Assert.Contains("Playback.FailedSegments", load);
        // 失敗段只有 corrupt 一種來源；2-1e 起可播的段走 IPlaybackSource，
        // corrupt 不是「可播的段」，改由索引端的 ListCorruptByRange 回答。
        Assert.Contains("ListCorruptByRange(", load);
        Assert.Contains("row.Status == SegmentStatus.Corrupt", SourceContract.Read("src/HeliVMS.Storage/SegmentRepository.cs"));
        Assert.Contains("LoadHint.ToolTip", load);

        var empty = SourceContract.BodyOf(source, "ShowEmptyState");
        Assert.Contains("LoadHint.ToolTip", empty);
    }

    /// <summary>
    /// 日曆粗體前必須先做資料夾層級的對帳，否則「使用者刪掉整天的資料夾」要等最多一小時的
    /// 背景對帳才會反映，而日曆正是操作員判斷「這天有沒有錄影」的第一個畫面——讓他等就是在騙他。
    ///
    /// <para>
    /// 這裡守住的接縫：呼叫必須發生在 <c>HasSegmentsInWindows</c> 之前（先標記再查，粗體才會
    /// 當場消失），且必須走 <c>ListFinalFoldersInRange</c> 把查詢收斂到本月份格位的範圍，
    /// 不能對整個歷史掃資料夾。對帳丟例外時不可讓日曆標不出來。
    /// </para>
    /// </summary>
    [Fact]
    public void 日曆標記前先對帳本月份資料夾存在()
    {
        var source = SourceContract.Read(Code);

        var mark = SourceContract.BodyOf(source, "ApplyRecordingDayMarks");
        var reconcileAt = mark.IndexOf("ReconcileDayFolderExistence", StringComparison.Ordinal);
        var queryAt = mark.IndexOf("HasSegmentsInWindows", StringComparison.Ordinal);
        Assert.True(reconcileAt >= 0, "ApplyRecordingDayMarks 必須先對帳資料夾存在");
        Assert.True(
            reconcileAt < queryAt,
            "對帳必須在 HasSegmentsInWindows 之前：先查再標會讓被刪掉的那天這一輪仍然粗體");

        // 不能只驗字串存在：把呼叫註解掉（// ReconcileDayFolderExistence(...)）時上面兩個
        // IndexOf 仍會命中，契約就變成裝飾品。這裡要求它是一行真正的敘述句。
        var callLine = mark
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.StartsWith("ReconcileDayFolderExistence(", StringComparison.Ordinal));
        Assert.True(
            callLine is not null,
            "ApplyRecordingDayMarks 必須真的呼叫 ReconcileDayFolderExistence（不能只是註解或宣告）");

        var reconcile = SourceContract.BodyOf(source, "ReconcileDayFolderExistence");
        Assert.Contains("ListFinalFoldersInRange", reconcile);
        Assert.Contains("VerifyFolders", reconcile);
    }

    /// <summary>
    /// 從即時畫面（含地圖圖釘開的小視窗）按「回放」，必須帶入該台並直接起播。
    ///
    /// <para>
    /// 實際症狀：按了回放只跳出一台「頻道選好了、清單也有資料、播放器全黑」的視窗——
    /// 操作員得自己找到最後一段再點下去才有畫面，第一眼只會認為回放壞了。
    /// </para>
    /// <para>
    /// 兩件事都要守：(1) 建立視窗時就把頻道與「自動起播」帶進去（不是靠呼叫端另叫
    /// <c>FocusChannel</c>，那只是選台）；(2) 起播要接在 <c>OnLoaded</c> 之後，
    /// 那時 <c>_bandSegments</c> 才有資料。
    /// </para>
    /// </summary>
    [Fact]
    public void 從即時畫面開回放會帶入該頻道並直接起播()
    {
        var live = SourceContract.BodyOf(
            SourceContract.Read("src/HeliVMS.App/LiveWindow.xaml.cs"), "OpenPlayback");
        Assert.False(string.IsNullOrWhiteSpace(live), "找不到 LiveWindow.OpenPlayback 的實作");
        Assert.Contains(
            "new PlaybackWindow(_store, _channelId, null, autoPlayLatest: true, playbackFinalizer: _playbackFinalizer)",
            live);

        var map = SourceContract.BodyOf(
            SourceContract.Read("src/HeliVMS.App/MapWindow.xaml.cs"), "OpenPlayback");
        Assert.False(string.IsNullOrWhiteSpace(map), "找不到 MapWindow.OpenPlayback 的實作");
        Assert.Contains(
            "new PlaybackWindow(_store, channelId, null, autoPlayLatest: true, playbackFinalizer: _playbackFinalizer)",
            map);

        var source = SourceContract.Read(Code);

        // 沒有焦點時刻時才由「自動起播」接手；兩者都在 OnLoaded 內，順序不能顛倒
        // （事件中心指定時刻的跳轉優先於「播最後一段」）。
        var loaded = SourceContract.BodyOf(source, "OnLoaded");
        Assert.Contains("PlayLatestSegment()", loaded);
        Assert.True(
            loaded.IndexOf("_focusUtc", StringComparison.Ordinal)
                < loaded.IndexOf("PlayLatestSegment()", StringComparison.Ordinal),
            "指定時刻的跳轉必須先於自動起播，否則事件中心會跳到最後一段而不是事發當時");

        var play = SourceContract.BodyOf(source, "PlayLatestSegment");
        Assert.Contains("_bandSegments[^1]", play);
        Assert.Contains("PlayFrom(", play);

        // 沒錄影時要說清楚，不能留下一台全黑播放器（與「解碼失敗」在畫面上長得一樣）。
        Assert.Contains("Playback.NoSegmentsToday", play);
    }

    /// <summary>
    /// 選台必須用 <c>ItemsSource</c> 裡的那一個實例。
    ///
    /// <para>
    /// 實際症狀：從即時畫面按「回放」，視窗開得出來但頻道沒帶進去、播放器全黑。
    /// 原因不是沒傳頻道，而是 <c>LoadChannels</c> 呼叫 <c>_channels.List()</c> 兩次：
    /// <c>ItemsSource</c> 拿第一次的結果，選台卻用第二次查出來的物件。WPF 的
    /// <c>Selector.SelectedItem</c> 是參考比對，不在 Items 裡的物件會被直接丟掉
    /// （SelectedItem 變 null、SelectedIndex 變 -1），<c>LoadSegments</c> 因此判定
    /// 「沒有頻道」，連清單都不載。
    /// </para>
    /// <para>
    /// 用實測確認過：兩個內容相同但不同實例的物件，設進 SelectedItem 之後是 null。
    /// 所以這裡釘住的不是風格，是「只能查一次、選的就是放進去的那一份」。
    /// 同樣的錯誤會讓事件中心跳時刻、拖曳即播、主畫面右鍵回放全部靜靜失效。
    /// </para>
    /// </summary>
    [Fact]
    public void 回放選台用的是ItemsSource裡同一份實例()
    {
        var load = SourceContract.BodyOf(SourceContract.Read(Code), "LoadChannels");
        Assert.False(string.IsNullOrWhiteSpace(load), "找不到 LoadChannels 的實作");

        // 只准查一次：第二次 List() 產生的物件不在 Items 裡，選了等於沒選。
        Assert.Single(Regex.Matches(load, @"_channels\.List\(\)"));

        Assert.Contains("ChannelCombo.ItemsSource = channels", load);
        Assert.Contains("ChannelCombo.SelectedItem = match", load);

        // match 必須來自 channels 這一份，而不是又一次資料庫查詢。
        Assert.Contains("channels.FirstOrDefault(c => c.Id == focus)", load);
    }
}

