namespace HeliVMS.App.Tests;

/// <summary>
/// 鏡像牆（QC_Live 的多螢幕監看對齊）的接線契約。
/// 釘五件事：鏡像窗<b>不另開解碼、不重連</b>（幀從主牆的 RenderCellFrame 轉發——
/// 重連是 F11 全黑的舊傷，任何人在鏡像路徑上叫 ConnectAsync 都要被擋）、
/// 關窗必須解除轉發（否則每開一次留一個 幀接收者）、關窗必須取消主視窗的勾選
/// （三條關窗路徑——✕、Esc、螢幕被拔——都不走 toggle 分支，勾選會一直說謊）、
/// 格數跟著頁簽重設且切分割後仍有畫面、邊框窗自帶出口（✕＋Esc，與全 App 的無框窗同一規則）。
///
/// <para>
/// 多面牆（一台機器接三個以上螢幕）另有一組契約：<b>每一面</b>都要收到影格與徽章，
/// 而「哪一面去哪個螢幕」只由 <see cref="HeliVMS.Shared.MirrorWindowPlanner"/> 決定
/// （行為測試在 <c>HeliVMS.Shared.Tests</c>）；鏡像窗自己不再訂閱螢幕事件——每個窗各自挑
/// 「第一個非主螢幕」時，第二面會與第一面疊在同一個螢幕上，其中一面永遠看不到而日誌乾淨。
/// </para>
/// </summary>
public sealed class WallMirrorContractTests
{
    private const string MirrorCode = "src/HeliVMS.App/WallMirrorWindow.xaml.cs";
    private const string MirrorXaml = "src/HeliVMS.App/WallMirrorWindow.xaml";
    private const string MainCode = "src/HeliVMS.App/MainWindow.xaml.cs";
    private const string SettingsCode = "src/HeliVMS.App/SettingsWindow.xaml.cs";

    [Fact]
    public void 鏡像窗自帶出口且有分割按鈕()
    {
        var xaml = SourceContract.Read(MirrorXaml);
        var source = SourceContract.Read(MirrorCode);

        Assert.Contains("WindowStyle=\"None\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"MirrorGrid\"", xaml);
        Assert.Matches(
            @"<Button[^>]*x:Name=""CloseButton""[^>]*Click=""OnCloseClicked""",
            xaml);

        // 分割鈕是第二螢幕唯一的控制項：鏡像窗拿掉標題列之後，操作員只剩它與 ✕。
        Assert.Matches(
            @"<Button[^>]*x:Name=""SplitButton""[^>]*Click=""OnSplitClicked""",
            xaml);
        Assert.Contains("Main.MirrorSplitTip", SourceContract.BodyOf(source, "ApplyI18n"));

        Assert.Contains("Key.Escape", SourceContract.BodyOf(source, "OnWindowKeyDown"));
    }

    [Fact]
    public void 幀從主牆轉發且鏡像不開新解碼()
    {
        var main = SourceContract.Read(MainCode);
        var onFrame = SourceContract.BodyOf(main, "OnCellFrame");

        // 轉發點只有一個，而且在「格位過濾」之前：鏡像牆可以顯示不在主牆格位上的頻道
        // （自己的群組），那些影格的 Cell 是 -1，先過濾就永遠送不到。
        Assert.Contains("mirror.PostFrame(channelId, frame)", onFrame);
        Assert.True(
            onFrame.IndexOf("mirror.PostFrame(channelId, frame)", StringComparison.Ordinal) <
            onFrame.IndexOf("cell is < 0 or >= MaxCells", StringComparison.Ordinal),
            "影格轉發必須排在格位過濾之前，否則自訂來源（不在主牆格位上）永遠是黑的");

        // 多面牆時要逐面送：只看第一面的話第二、第三面永遠停在第一張影格上，
        // 而畫面「看起來有畫面」，日誌乾淨。讀換手快照而不是 List：這裡是解碼執行緒，
        // 操作員剛好在開／關一面牆時就地列舉會撞「集合已修改」。
        var frameFanOut = onFrame[onFrame.IndexOf("foreach (var mirror in _mirrorSnapshot)", StringComparison.Ordinal)..];
        Assert.Contains("mirror.PostFrame(channelId, frame)", frameFanOut);
        Assert.Contains("SyncMirrorSnapshot();", SourceContract.BodyOf(main, "OpenMirrorWindow"));

        Assert.DoesNotContain("mirror.", SourceContract.BodyOf(main, "RenderCellFrame"));

        var mirror = SourceContract.Read(MirrorCode);
        // 鏡像窗只寫自己那張 WriteableBitmap，絕不碰 RTSP/ConnectAsync，也不自己查資料庫。
        Assert.Contains("public void PostFrame(int channelId, VideoFrame frame)", mirror);
        Assert.Contains("public bool WantsChannel(int channelId)", mirror);
        Assert.DoesNotContain("ConnectAsync", mirror);
        Assert.DoesNotContain("RtspClient", mirror);
        Assert.DoesNotContain("ChannelGroupRepository", mirror);

        // WriteableBitmap 只能在 UI 執行緒寫：解碼執行緒進來的 PostFrame 只放「待畫影格」＋排程，
        // 真正的 WritePixels 在 RenderCell（UI 執行緒）。寫錯邊的症狀是擲回
        // 「The calling thread cannot access this object」，或是偶發的畫面撕裂。
        Assert.DoesNotContain("WritePixels", SourceContract.BodyOf(mirror, "PostFrame"));
        Assert.Contains("WritePixels", SourceContract.BodyOf(mirror, "RenderCell"));

        // 同一台若佔了兩格（放大某個小群組時會發生），兩格都要更新：
        // 提早結束只會讓後面那格永遠停在舊畫面，而且沒有任何錯誤訊息。
        Assert.Contains("cell.Pending = frame", SourceContract.BodyOf(mirror, "PostFrame"));
        Assert.Contains("continue;", SourceContract.BodyOf(mirror, "PostFrame"));
    }

    [Fact]
    public void 鏡像有自己的頻道來源且與主牆共用同一份清單口徑()
    {
        var main = SourceContract.Read(MainCode);

        // 來源＝跟隨主牆頁簽或某個監看群組；格位與徽章都必須走 MirrorChannels，
        // 兩邊各查一次遲早會出現「畫面是 A 組、徽章是 B 組」。每一面牆各自問一次
        // （三面牆可以固定三個不同群組）。
        var mirrorChannels = SourceContract.BodyOf(main, "MirrorChannels");
        Assert.Contains("mirror.SourceGroupId", mirrorChannels);
        Assert.Contains("_groups.ListChannelIds(groupId)", mirrorChannels);
        Assert.Contains("WallChannels()", mirrorChannels);

        var open = SourceContract.BodyOf(main, "OpenMirrorWindow");
        Assert.Contains("mirror.SetChannels(MirrorChannels(mirror))", open);
        Assert.Contains("var channels = MirrorChannels(mirror);", SourceContract.BodyOf(main, "PushMirrorBadges"));

        // 來源與格數一樣：改動當下寫回設定，不等關窗（關窗有自己的收尾路徑）。
        Assert.Contains("wall.mirror.", main);
        Assert.Contains("settings.Set(", open);

        // 群組被刪除／改名後要重送來源清單，否則來源鈕顯示一個不存在的名字、也切不回來。
        var reloadTabs = SourceContract.BodyOf(main, "ReloadGroupTabs");
        Assert.Contains("mirror.SetSources(MirrorSources(), mirror.SourceGroupId)", reloadTabs);
        Assert.Contains("MirrorKey(mirror.Index, \"group\")", reloadTabs);

        // 鏡像窗只知道來源清單與目前選哪一個（顯示層），群組的查詢留在主視窗。
        var mirror = SourceContract.Read(MirrorCode);
        Assert.Contains("public void SetSources(IReadOnlyList<MirrorSource> sources, long? current)", mirror);
        Assert.Contains("public event EventHandler? SourceChanged", mirror);
        Assert.Matches(@"<Button[^>]*x:Name=""SourceButton""[^>]*Click=""OnSourceClicked""", SourceContract.Read(MirrorXaml));
        Assert.Contains("Main.MirrorSourceTip", SourceContract.BodyOf(mirror, "ApplyI18n"));
    }

    [Fact]
    public void 關窗解除轉發且頁簽切換重設格位()
    {
        var main = SourceContract.Read(MainCode);

        var open = SourceContract.BodyOf(main, "OpenMirrorWindow");
        Assert.Contains("mirror.Shutdown()", open);
        Assert.Contains("mirror.SetChannels(MirrorChannels(mirror))", open);

        var rebuild = SourceContract.BodyOf(main, "RebuildCells");
        Assert.Contains("mirror.SetChannels(MirrorChannels(mirror))", rebuild);
    }

    [Fact]
    public void 關閉鏡像窗會取消主視窗的勾選()
    {
        // 現場症狀：按 ✕ 或拔掉第二螢幕後窗已關，勾選仍顯示「開著」，再按一次才開得起來
        // ——操作員的結論是「這個開關壞了」。三條關窗路徑都不經過開關分支，所以只能在
        // Closed 補回拋：勾選本體現在在設定中心，靠 WallDisplayOptionChanged 同步。
        var open = SourceContract.BodyOf(SourceContract.Read(MainCode), "OpenMirrorWindow");
        Assert.Contains("RaiseWallDisplayOptionChanged(WallDisplayOption.SecondScreen)", open);

        // 設定頁收到回拋後必須重讀牆面狀態（而不是自己猜 false），勾選才會與畫面一致。
        var settings = SourceContract.Read(SettingsCode);
        var changed = SourceContract.BodyOf(settings, "OnWallDisplayOptionChanged");
        Assert.Contains("GetWallDisplayOption(option)", changed);
        Assert.Contains("wall.WallDisplayOptionChanged += OnWallDisplayOptionChanged", settings);
    }

    [Fact]
    public void 第二螢幕開關移到設定中心且接到同一個顯示項目()
    {
        // 開關本體已移到設定中心「功能」頁；頂欄那顆必須真的不見（留著就有兩個寫入點）。
        Assert.Contains("x:Name=\"WallSecondScreenCheck\"", SourceContract.Read("src/HeliVMS.App/SettingsWindow.xaml"));
        Assert.DoesNotContain("MirrorToggle", SourceContract.Read("src/HeliVMS.App/MainWindow.xaml"));
        Assert.Contains(
            "_wallDisplayBoxes[WallSecondScreenCheck] = WallDisplayOption.SecondScreen",
            SourceContract.Read(SettingsCode));
        Assert.Contains(
            "WallDisplayOption.SecondScreen => SetSecondScreenEnabled(enabled)",
            SourceContract.Read(MainCode));

        // 勾選狀態回答「現在還有沒有鏡像牆」，取消時要把每一面都收掉：只收第 0 面的話
        // 勾選會立刻彈回（還有第 1 面），看起來就是「這個開關按不動」。
        var main = SourceContract.Read(MainCode);
        Assert.Contains(
            "WallDisplayOption.SecondScreen => _mirrors.Count > 0",
            main);
        Assert.Contains("foreach (var mirror in _mirrors.ToArray())", SourceContract.BodyOf(main, "SetSecondScreenEnabled"));
    }

    [Fact]
    public void 分割跟著設定記住且切換後仍對得上頻道()
    {
        var main = SourceContract.Read(MainCode);
        var open = SourceContract.BodyOf(main, "OpenMirrorWindow");

        // 格數記在 wall.mirror.split（第 1 面起是 wall.mirror.1.split）；開窗與之後的每次切換
        // 都寫回，不等關窗才存。第 0 面刻意沿用舊鍵，升級後的機器不必重新設定。
        Assert.Contains("wall.mirror.", main);
        Assert.Contains("MirrorWallBudget.Resolve(settings.Get(MirrorKey(index, \"split\")))", open);
        Assert.Contains("mirror.SplitChanged", open);

        var mirror = SourceContract.Read(MirrorCode);
        var setSplit = SourceContract.BodyOf(mirror, "SetSplit");

        // 切分割必須重建格位後立刻用最後一次清單重新對位，否則要等下次切頁簽才有畫面。
        Assert.Contains("ApplyChannels(_lastChannels)", setSplit);
        Assert.Contains("MirrorWallBudget.Clamp(cells)", setSplit);
        Assert.Contains("MirrorWallBudget.GridOf", setSplit);
    }

    [Fact]
    public void 鏡像牆的徽章與指示燈由主牆推來而不是自己算()
    {
        // 兩面牆對同一台給出不同答案時，操作員唯一能做的就是兩邊都不信。所以鏡像端
        // 不碰錄影方式、不碰阻塞原因、不碰色票——那些只有一份（主牆的 UpdateBadges）。
        var mirror = SourceContract.Read(MirrorCode);
        Assert.DoesNotContain("WallModeDotPalette", mirror);
        Assert.DoesNotContain("WallBadgeTextPlanner", mirror);
        Assert.DoesNotContain("RecordingMode", mirror);

        var main = SourceContract.Read(MainCode);
        var push = SourceContract.BodyOf(main, "PushMirrorBadges");
        Assert.Contains("mirror.ApplyBadges(badges)", push);
        Assert.Contains("WallBadgeTextPlanner.Compose", push);
        Assert.Contains("ModeBrush(mode)", push);
        Assert.Contains("WallModeDotPalette.OpacityFor(recording)", push);

        // 每一面牆各自算一份：三面牆固定三個群組時，共用一份徽章會讓第二、第三面顯示別人的名稱。
        Assert.Contains("foreach (var mirror in _mirrors)", push);

        // 同一個一秒節奏（UpdateBadges 的尾巴），不另開計時器。
        Assert.Contains("PushMirrorBadges()", SourceContract.BodyOf(main, "UpdateBadges"));

        // 開窗與切分割都要當下補一次，否則新格位要等下一秒才有徽章。
        Assert.Contains("PushMirrorBadges()", SourceContract.BodyOf(main, "OpenMirrorWindow"));

        // 鏡像端只做顯示：時刻由共用組字器接上（徽章字串自己不含時刻）。
        Assert.Contains("WallMirrorLabel.Compose", SourceContract.BodyOf(mirror, "ApplyBadges"));
    }

    [Fact]
    public void 每一面牆都有自己的序號與設定且螢幕派置由主視窗統籌()
    {
        var mirror = SourceContract.Read(MirrorCode);
        var main = SourceContract.Read(MainCode);

        // 序號決定設定鍵、Alt-Tab 標題與「＋」的順序；沒有它的話兩面牆共用
        // wall.mirror.split，改一面等於同時改另一面。
        Assert.Contains("public WallMirrorWindow(int index)", mirror);
        Assert.Contains("Index + 1", SourceContract.BodyOf(mirror, "ApplyI18n"));

        // 鏡像窗自己不挑螢幕、也不訂閱螢幕事件：每個窗各自挑「第一個非主螢幕」時，
        // 第二面會與第一面疊在同一個螢幕上（其中一面永遠看不到，日誌乾淨）。
        Assert.DoesNotContain("SystemEvents", mirror);
        Assert.Contains("public void PlaceOn(MirrorScreenInfo? screen", mirror);

        // 派置決策只有一份：plan → 逐面 PlaceOn；沒有落點就關窗（不縮成主螢幕小窗）。
        var replan = SourceContract.BodyOf(main, "ReplanMirrorWindows");
        Assert.Contains("MirrorWindowPlanner.Plan(ScreensNow()", replan);
        Assert.Contains("mirror.PlaceOn(target)", replan);
        Assert.Contains("mirror.Close()", replan);

        // 螢幕拔插／換解析度由主視窗在同一次重排裡處理（主牆搬到哪、每一面鏡像牆搬到哪）。
        Assert.Contains("ReplanMirrorWindows()", SourceContract.BodyOf(main, "ReapplyScreenAssignments"));
        Assert.Contains("SystemEvents.DisplaySettingsChanged +=", main);

        // 開機時照 wall.mirror.count 還原；還原要在頻道清單就緒之後（ApplicationIdle）。
        Assert.Contains("RestoreMirrorWindows", SourceContract.BodyOf(main, "OnLoaded"));
        Assert.Contains("wall.mirror.count", main);
    }

    [Fact]
    public void 再加一面只在還有空螢幕時出現()
    {
        var xaml = SourceContract.Read(MirrorXaml);
        var mirror = SourceContract.Read(MirrorCode);
        var main = SourceContract.Read(MainCode);

        // 「＋」只在還有空閒的非主螢幕時出現：一顆按了沒反應的按鈕比沒有按鈕更讓人困惑。
        Assert.Matches(@"<Button[^>]*x:Name=""AddButton""[^>]*Click=""OnAddClicked""", xaml);
        Assert.Contains("Visibility.Collapsed", SourceContract.BodyOf(mirror, "SetCanAdd"));
        Assert.Contains("public event EventHandler? AddRequested", mirror);
        Assert.Contains("mirror.AddRequested += (_, _) => AddMirrorWindow()", SourceContract.BodyOf(main, "OpenMirrorWindow"));

        // 序號取最小的未用值：關掉第 0 面再開新的，新的仍是第 0 面（設定頁勾選管的就是它）。
        var add = SourceContract.BodyOf(main, "AddMirrorWindow");
        Assert.Contains("while (_mirrors.Any(m => m.Index == index))", add);
        Assert.Contains("MirrorWindowPlanner.MaxWindows", add);

        // i18n：三語齊備（XAML 不寫死字串）。
        var i18n = SourceContract.Read("src/HeliVMS.Storage/I18n.cs");
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(i18n, "\\[\"Main\\.MirrorAddTip\"\\]").Count);
    }
}
