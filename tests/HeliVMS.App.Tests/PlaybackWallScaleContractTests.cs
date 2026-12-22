namespace HeliVMS.App.Tests;

/// <summary>
/// 多路回放（最多 64 路）的接線：格數、每一格的解碼預算、硬體解碼。
/// </summary>
/// <remarks>
/// <para>
/// 桌面端沒有 WPF 執行期測試，所以這裡掃原始碼；預算表本身是行為測試
/// （<c>HeliVMS.Shared.Tests.PlaybackWallBudgetTests</c>），那張表錯了不會有任何錯誤訊息，
/// 只會表現成「格數多時畫面很頓」。
/// </para>
/// <para>
/// 最容易漏的是「主畫面那一格」：主畫面與次畫面各有一條建立解碼的路徑，
/// 只改次畫面的話，64 分割裡的第一格仍然用原生 1080p——它會是畫面最頓的那一格。
/// </para>
/// </remarks>
public sealed class PlaybackWallScaleContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";
    private const string Xaml = "src/HeliVMS.App/PlaybackWindow.xaml";

    [Fact]
    public void 回放牆預算表提供到六十四路且沒有第二個路數入口()
    {
        // 預算表的格數清單是單一來源（1／2／4／9／16／25／36／64）。路數改由勾選決定之後，
        // 它仍然是每一格「解多大、多快、要不要只解關鍵影格」的依據：少一個值，那個路數就會
        // 退回較小的預算（畫面更頓），而且不會有任何錯誤訊息。
        var budget = SourceContract.Read("src/HeliVMS.Shared/PlaybackWallBudget.cs");
        Assert.Matches(@"SplitOptions\s*\{ get; \}\s*=\s*\[1, 2, 4, 9, 16, 25, 36, 64\];", budget);

        // UI 不該再有分割下拉：要播幾路只由左側勾選清單決定。
        var xaml = SourceContract.Read(Xaml);
        Assert.DoesNotContain("x:Name=\"SplitCombo\"", xaml);
    }

    [Fact]
    public void 主畫面與次畫面都套用同一份解碼預算()
    {
        var code = SourceContract.Read(Code);

        // 單一建立點：兩條路徑（PlayFrom＝主畫面、PlayPane＝次畫面）都走它。
        Assert.Contains("CreateSession(", SourceContract.BodyOf(code, "PlayFrom"));
        Assert.Contains("CreateSession(", SourceContract.BodyOf(code, "PlayPane"));

        var create = SourceContract.BodyOf(code, "CreateSession");
        Assert.Contains("PaneBudget()", create);
        Assert.Contains("DisplayWidth = budget.DisplayWidth", create);
        Assert.Contains("MaxFramesPerSecond = budget.MaxFramesPerSecond", create);
        Assert.Contains("DecodeThreads = budget.DecodeThreads", create);
        Assert.Contains("HwAccel = ", create);

        // 格數＝主畫面 1 格＋次畫面數，否則預算會少算一格；換算只有 PaneBudget 一份。
        var budget = SourceContract.BodyOf(code, "PaneBudget");
        Assert.Contains("PlaybackWallBudget.For(", budget);
        Assert.Contains("1 + _panes.Count", budget);
    }

    /// <summary>
    /// 總覽牆（只解關鍵影格）的對時容差必須放寬：否則每一格每一輪都被判定「落後」而重開解碼。
    /// </summary>
    [Fact]
    public void 總覽牆用放寬的對時容差()
    {
        var code = SourceContract.Read(Code);

        var sync = SourceContract.BodyOf(code, "SyncPanes");
        Assert.Contains("ToleranceForBudget(budget)", sync);

        var tolerance = SourceContract.BodyOf(code, "ToleranceForBudget");
        Assert.Contains("KeyframesOnly", tolerance);
        Assert.Contains("OverviewDriftToleranceSeconds", tolerance);
        Assert.Contains("DefaultDriftToleranceSeconds", tolerance);
    }

    /// <summary>
    /// 對時容差與解碼預算每一輪只算一次，不在逐格的回圈裡重讀硬體解碼設定。
    /// </summary>
    /// <remarks>
    /// 舊寫法在每一格裡呼叫 <c>SyncToleranceSeconds()</c>，而它每次都會讀一次
    /// <c>decode.hwaccel</c>（SQLite）並重跑一次預算表：8 路 × 每秒約 6.7 輪＝每秒 53 次磁碟讀取，
    /// 全部在 UI 執行緒上。畫面只表現為「多路比對時一同步就卡一下」，沒有任何錯誤訊息、
    /// 日誌也乾淨，所以只能靠這裡釘住。
    /// </remarks>
    [Fact]
    public void 對時預算每一輪只算一次()
    {
        var sync = SourceContract.BodyOf(SourceContract.Read(Code), "SyncPanes");

        var loop = sync.IndexOf("foreach (var pane in _panes)", StringComparison.Ordinal);
        Assert.True(loop > 0, "SyncPanes 應該有逐格的回圈");

        var before = sync[..loop];
        Assert.Contains("var budget = PaneBudget();", before);
        Assert.Contains("ToleranceForBudget(budget)", before);

        var insideLoop = sync[loop..];
        Assert.DoesNotContain("PaneBudget()", insideLoop);
        Assert.DoesNotContain("ToleranceForBudget(", insideLoop);
        Assert.DoesNotContain("HardwareDecodeSetting(", insideLoop);
    }

    /// <summary>
    /// 次畫面的 OSD 更新依格數分級（§33）：2–4 格每張影格都更新（與主畫面同節奏，秒數才不會
    /// 一格一格跳）；9 格以上維持 250ms 節流（64 格時每格每秒幾十次重排是白工）；文字沒變不寫。
    /// </summary>
    [Fact]
    public void 次畫面OSD更新依格數分級且文字沒變不寫()
    {
        var frame = SourceContract.BodyOf(SourceContract.Read(Code), "OnPaneFrame");

        Assert.Contains("OsdText(", frame);
        Assert.Contains("PlaybackPaneOsd.ShouldUpdate(", frame);
        Assert.Contains("pane.LastOsdAtUtc", frame);
        Assert.Contains("pane.LastOsdText", frame);
        Assert.DoesNotContain("PaneOsdInterval", frame);

        var helper = SourceContract.Read("src/HeliVMS.Shared/PlaybackPaneOsd.cs");
        Assert.Contains("SmoothMaxPanes = 4", helper);
        Assert.Contains("ThrottleInterval = TimeSpan.FromMilliseconds(250)", helper);
    }

    /// <summary>
    /// 每 5 秒一行回放取樣：現場說「不順」時，這是唯一能分辨四種成因的證據。
    /// </summary>
    [Fact]
    public void 同步計時器每五秒寫一行回放診斷()
    {
        var code = SourceContract.Read(Code);

        // 掛在既有的 150ms 同步計時器上（不另外開計時器）：33 拍 ≈ 5 秒。
        Assert.Contains("WritePaneDiagnostics(budget)", SourceContract.BodyOf(code, "SyncPanes"));

        var write = SourceContract.BodyOf(code, "WritePaneDiagnostics");
        Assert.Contains("PlaybackPaneDiagnosticLine.Format(", write);
        Assert.Contains("helivms-playback.log", write);
        Assert.Contains("BoundedFileLog.Append(", write);
        Assert.Contains("256 * 1024", write);
        // 沒有次畫面時不必寫（那時候牆上只有主畫面）。
        Assert.Contains("_panes.Count == 0", write);
    }

    /// <summary>
    /// 回放診斷行要寫出「這一輪實際生效的硬體解碼」，而不是設定值。
    /// </summary>
    /// <remarks>
    /// 設定 <c>auto</c> 時這一格可能是原生尺寸的 H.264（政策判不值得）、也可能剛好在一次
    /// 「帶了 -hwaccel 卻一幀都沒出」之後的五分鐘冷卻裡。照設定值寫，日誌會與三種事實都相反。
    /// </remarks>
    [Fact]
    public void 回放診斷行寫出實際生效的硬體解碼()
    {
        var write = SourceContract.BodyOf(SourceContract.Read(Code), "WritePaneDiagnostics");

        // 沒在播就沒有「生效方式」可言：寫 off 會被讀成「這一格正在軟解」。
        Assert.Contains("playing ? pane.Session?.HwAccelInUse : null", write);
    }

    /// <summary>日曆整月沒有藍色時，要能分辨「沒錄過」與「錄了但已被汰除」，並把後者說出來。</summary>
    /// <remarks>
    /// 現場（D: 滿檔、保留策略汰除整個歷史檔案）的日曆會從「整個月都是藍的」變成「一格都沒有」，
    /// 沒有任何解釋——操作員的第一反應是系統壞了或錄影沒在跑。索引裡的 <c>missing</c> 段數
    /// 就是「曾經錄過、現在沒了」的證據（實測：攝影機 01 在 11/04–05 有 400 多段標記為遺失）。
    /// 提示的門檻是「有 missing 段」而不是「磁碟壓力等級」：新頻道（從沒錄過）不該被誤導。
    /// </remarks>
    [Fact]
    public void 日曆整月沒有藍色時會說明錄影已被汰除()
    {
        var marks = SourceContract.BodyOf(SourceContract.Read(Code), "ApplyRecordingDayMarks");
        Assert.Contains("ExplainEmptyMonth(", marks);

        var explain = SourceContract.BodyOf(SourceContract.Read(Code), "ExplainEmptyMonth");
        Assert.Contains("CountByStatusInRange(", explain);
        Assert.Contains("Playback.RecordingsEvicted", explain);
        // 門檻是「索引裡有 missing 段」：新頻道（沒錄過）不能被誤導成「被汰除」。
        Assert.Contains("missing > 0", explain);
    }

    [Fact]
    public void 回放提示與日曆說明的文案三語都在()
    {
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");

        var lines = i18n.Split('\n')
            .Where(line => line.Contains("\"Playback.RecordingsEvicted\"", StringComparison.Ordinal))
            .ToList();

        // 三語各一行；少一語，該語系的操作員會看到空白按鈕或提示。
        Assert.True(lines.Count == 3, $"Playback.RecordingsEvicted 應該有三語，實際 {lines.Count}");
        Assert.All(lines, line => Assert.Contains("{0}", line));
    }

    [Fact]
    public void 硬體解碼沿用即時監看的設定與探測()
    {
        var code = SourceContract.Read(Code);

        // 與即時監看同一把尺：同一個設定鍵、同一個正規化、同一個能力探測，
        // 而且決策本體是共用政策（不是自己再判斷一次）。
        Assert.Contains("decode.hwaccel", code);
        Assert.Contains("RtspClient.NormalizeHwAccel(", code);
        Assert.Contains("FfmpegHwAccel.ProbeCached(", code);

        var enabled = SourceContract.BodyOf(code, "HardwareDecodeEnabled");
        Assert.Contains("HardwareDecodePolicy.Resolve(", enabled);
        Assert.DoesNotContain("FfmpegHwAccel.ShouldUse(", enabled);
    }

    [Fact]
    public void 牆容量文字寫出實際可播的路數()
    {
        var geometry = SourceContract.BodyOf(SourceContract.Read(Code), "ApplyPlayerFrameGeometry");

        // 「選了 16 卻只有 4 台」要一眼看得出來差在哪，而不是猜是不是壞了。
        Assert.Contains("PlaybackWallCapacity.Effective(", geometry);
        Assert.Contains("Playback.WallCapacity", geometry);
    }
}
