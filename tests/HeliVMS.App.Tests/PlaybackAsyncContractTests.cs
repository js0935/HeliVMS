namespace HeliVMS.App.Tests;

/// <summary>
/// §64 遠端回放列段與開流非同步化的接線契約。
///
/// <para>
/// 桌面沒有 WPF 執行期測試環境，這裡守住「不再在 UI 執行緒同步等 HTTP」與「非同步之後
/// 舊世代／舊版本不得覆蓋新狀態」兩件事；否則畫面照樣能播，只有遠端回放時整個視窗會卡住，
/// 或遲到的結果把剛選好的台／段換掉。
/// </para>
/// </summary>
public sealed class PlaybackAsyncContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 遠端列段與開流改為非同步且不再同步等待()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("private async Task<IReadOnlyList<SegmentRecord>> ListSourceSegments(", source);
        Assert.Contains("private async Task<ValueTuple<PlaybackStream?, SegmentRecord>> OpenSourceStream(", source);

        var list = SourceContract.BodyOf(source, "ListSourceSegments");
        Assert.Contains("await _source.ListAsync(", list);
        Assert.DoesNotContain(".GetAwaiter().GetResult()", list);

        var open = SourceContract.BodyOf(source, "OpenSourceStream");
        Assert.Contains("await _source.OpenAsync(", open);
        Assert.DoesNotContain(".GetAwaiter().GetResult()", open);

        Assert.Contains("await OpenSourceStream(", SourceContract.BodyOf(source, "CreateSession"));
        Assert.Contains("await ListSourceSegments(", SourceContract.BodyOf(source, "LoadSegments"));
        Assert.Contains("await ListSourceSegments(", SourceContract.BodyOf(source, "SegmentsForDay"));
        Assert.Contains("await ListSourceSegments(", SourceContract.BodyOf(source, "LoadPaneSegments"));
        Assert.Contains("await CreateSession(", SourceContract.BodyOf(source, "PlayFrom"));
        Assert.Contains("await CreateSession(", SourceContract.BodyOf(source, "PlayPane"));
    }

    [Fact]
    public void 非同步載入以世代與版本防止舊結果覆蓋()
    {
        var source = SourceContract.Read(Code);

        var load = SourceContract.BodyOf(source, "LoadSegments");
        var listAt = load.IndexOf("await ListSourceSegments(", StringComparison.Ordinal);
        var checkAfterList = listAt < 0
            ? -1
            : load.IndexOf("if (generation != Volatile.Read(ref _reloadGeneration))", listAt, StringComparison.Ordinal);
        Assert.True(
            listAt >= 0 && checkAfterList > listAt,
            "LoadSegments 必須在 await ListSourceSegments 後再確認世代，舊結果不能寫回畫面。");

        var rebuildAt = load.IndexOf("await RebuildPanes();", StringComparison.Ordinal);
        var checkAfterRebuild = rebuildAt < 0
            ? -1
            : load.IndexOf("if (generation != Volatile.Read(ref _reloadGeneration))", rebuildAt, StringComparison.Ordinal);
        Assert.True(
            rebuildAt >= 0 && checkAfterRebuild > rebuildAt,
            "LoadSegments 在 await RebuildPanes 後也要再確認世代。");

        var reload = SourceContract.BodyOf(source, "ReloadForPlaybackAsync");
        var loadCall = reload.IndexOf("await LoadSegments();", StringComparison.Ordinal);
        var reloadCheck = loadCall < 0
            ? -1
            : reload.IndexOf("if (generation != Volatile.Read(ref _reloadGeneration))", loadCall, StringComparison.Ordinal);
        Assert.True(
            loadCall >= 0 && reloadCheck > loadCall,
            "ReloadForPlaybackAsync 必須在 await LoadSegments() 後再確認世代，被取代時回 false。");

        var play = SourceContract.BodyOf(source, "PlayFrom");
        var createAt = play.IndexOf("await CreateSession(seg);", StringComparison.Ordinal);
        var versionCheck = createAt < 0
            ? -1
            : play.IndexOf("if (version != _sessionVersion)", createAt, StringComparison.Ordinal);
        var assignAt = play.IndexOf("_session = session;", StringComparison.Ordinal);
        Assert.True(
            createAt >= 0 && versionCheck > createAt && assignAt > versionCheck,
            "PlayFrom 必須在 await CreateSession 後先檢查 session 版本，才把 session 接上播放。");

        var pane = SourceContract.BodyOf(source, "PlayPane");
        var paneCreateAt = pane.IndexOf("await CreateSession(segment);", StringComparison.Ordinal);
        var paneCheck = paneCreateAt < 0
            ? -1
            : pane.IndexOf("if (version != pane.Version || !_panes.Contains(pane))", paneCreateAt, StringComparison.Ordinal);
        var paneAssign = pane.IndexOf("pane.Session = session;", StringComparison.Ordinal);
        Assert.True(
            paneCreateAt >= 0 && paneCheck > paneCreateAt && paneAssign > paneCheck,
            "PlayPane 必須在 await CreateSession 後先檢查 pane 版本，才把 session 接上。");

        var rebuild = SourceContract.BodyOf(source, "RebuildPanes");
        var bumpAt = rebuild.IndexOf("var generation = Interlocked.Increment(ref _paneGeneration);", StringComparison.Ordinal);
        var awaitAt = rebuild.IndexOf("await LoadPaneSegments(", StringComparison.Ordinal);
        var paneCheckAfter = awaitAt < 0
            ? -1
            : rebuild.IndexOf("if (generation != Volatile.Read(ref _paneGeneration))", awaitAt, StringComparison.Ordinal);
        var addAt = rebuild.IndexOf("_panes.Add(pane);", StringComparison.Ordinal);
        Assert.True(
            bumpAt >= 0 && awaitAt > bumpAt && paneCheckAfter > awaitAt && addAt > paneCheckAfter,
            "RebuildPanes 必須在 await LoadPaneSegments 後確認世代，才把舊結果補進 _panes。");
    }

    [Fact]
    public void 計時器非同步重入有防護()
    {
        var source = SourceContract.Read(Code);

        Assert.Contains("_syncTimer.Tick += (_, _) => _ = SyncPanes(force: false);", source);

        var sync = SourceContract.BodyOf(source, "SyncPanes");
        Assert.Contains("if (_syncBusy)", sync);
        Assert.Contains("_syncPending = true;", sync);
        Assert.Contains("await PlayPane(", sync);

        var reverse = SourceContract.BodyOf(source, "OnReverseTick");
        Assert.Contains("if (_reverseBusy)", reverse);
        Assert.Contains("_reverseBusy = true;", reverse);
        Assert.Contains("_reverseBusy = false;", reverse);
        Assert.Contains("await PlayFrom(step.Landing.Segment, step.Landing.OffsetSeconds)", reverse);
    }

    [Fact]
    public void 回放主畫面起播後不等待次畫面同步才讓呼叫端補狀態()
    {
        var source = SourceContract.Read(Code);

        // 次畫面遠端開流可能很慢；PlayFrom 若 await SyncPanes，逐幀的 _pendingFramePause
        // 與區間重播的 _rangeStopUtc 會晚到第一張影格之後才設，逐幀可能多播一格。
        var play = SourceContract.BodyOf(source, "PlayFrom");
        Assert.Contains("_ = SyncPanes(force: true);", play);
        Assert.DoesNotContain("await SyncPanes(force: true);", play);

        // 非 1× 點喇叭切回 1× 重播時，若 PlayFrom 被更新的操作取代，不可再拿舊收音埠起音。
        var toggle = SourceContract.BodyOf(source, "TogglePlaybackAudioAsync");
        Assert.Contains("if (!await PlayFrom(_current, _posInside))", toggle);

        // 逐幀找上一段是非同步；等待期間播放頭被換掉就不該拿舊段的落點開播。
        var step = SourceContract.BodyOf(source, "StepFrame");
        var awaitPrevious = step.IndexOf("await FindPreviousSegment(current)", StringComparison.Ordinal);
        var guard = awaitPrevious < 0
            ? -1
            : step.IndexOf("if (!ReferenceEquals(_current, current))", awaitPrevious, StringComparison.Ordinal);
        Assert.True(
            awaitPrevious >= 0 && guard > awaitPrevious,
            "StepFrame 必須在 await FindPreviousSegment 後確認播放頭沒被換掉。");
    }
}
