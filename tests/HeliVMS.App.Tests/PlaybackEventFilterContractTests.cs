using HeliVMS.Storage;

namespace HeliVMS.App.Tests;

/// <summary>
/// §22 回放事件清單的類型過濾契約：視窗有下拉、選項依當日事件組出、清單與 N／P 跳事件
/// 都走過濾後的清單、換日或清空狀態時過濾要一起清掉。
/// </summary>
public sealed class PlaybackEventFilterContractTests
{
    private const string Xaml = "src/HeliVMS.App/PlaybackWindow.xaml";
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    [Fact]
    public void 回放事件清單可依類型過濾()
    {
        var xaml = SourceContract.Read(Xaml);
        Assert.Contains("x:Name=\"EventTypeFilterCombo\"", xaml);
        Assert.Contains("SelectionChanged=\"OnEventTypeFilterChanged\"", xaml);

        var code = SourceContract.Read(Code);

        // 選項由當日實際出現的事件組出（不是硬寫清單），換日保留得住才保留。
        var choices = SourceContract.BodyOf(code, "ReloadEventTypeChoices");
        Assert.Contains("PlaybackEventFilter.TypeChoices(_events.Select(e => e.EventType))", choices);
        Assert.Contains("PlaybackEventFilter.KeepFilter(_eventTypeFilter, types)", choices);
        Assert.Contains("Playback.EventTypeAll", choices);

        // 清單綁定走過濾器，不是直接綁 _events。
        var bind = SourceContract.BodyOf(code, "BindEventList");
        Assert.Contains("PlaybackEventFilter.Apply(_events, _eventTypeFilter", bind);
        Assert.Contains("Playback.EventCountFiltered", bind);

        // N／P 跳事件走過濾後的清單（EventList.Items），不是原始 _events。
        var step = SourceContract.BodyOf(code, "StepEvent");
        Assert.Contains("EventList.Items.Count", step);
        Assert.DoesNotContain("_events.Count", step);

        // 清空狀態要把過濾與下拉一起清掉，否則換頻道後留著上一台的類型。
        var empty = SourceContract.BodyOf(code, "ShowEmptyState");
        Assert.Contains("_eventTypeFilter = null;", empty);
        Assert.Contains("EventTypeFilterCombo.Items.Clear();", empty);

        Assert.Contains("Playback.EventTypeFilterTip", SourceContract.BodyOf(code, "ApplyI18n"));
    }

    [Fact]
    public void 時間軸事件刻度跟隨類型過濾()
    {
        var code = SourceContract.Read(Code);

        // 刻度（RenderMarkers）也要依同一個過濾條件跳過不符的類型。
        var markers = SourceContract.BodyOf(code, "RenderMarkers");
        Assert.Contains("PlaybackEventFilter.Matches(_eventTypeFilter, marker.Kind)", markers);

        // 換過濾時要重畫時間軸（RenderBlocks 會清掉舊刻度再畫一次）。
        var changed = SourceContract.BodyOf(code, "OnEventTypeFilterChanged");
        Assert.Contains("BindEventList();", changed);
        Assert.Contains("RenderBlocks();", changed);
    }

    [Fact]
    public void 事件類型過濾三語字串齊備()
    {
        foreach (var key in new[]
                 {
                     "Playback.EventTypeAll",
                     "Playback.EventTypeFilterTip",
                     "Playback.EventCountFiltered",
                 })
        {
            foreach (var lang in I18n.Languages)
            {
                Assert.NotEqual(key, I18n.Get(lang, key));
            }
        }

        Assert.Contains("{0}", I18n.Get("zh-Hant", "Playback.EventCountFiltered"));
        Assert.Contains("{1}", I18n.Get("en", "Playback.EventCountFiltered"));
    }
}
