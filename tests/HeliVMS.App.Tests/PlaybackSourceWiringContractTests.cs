using Xunit;

namespace HeliVMS.App.Tests;

/// <summary>
/// 回放來源抽象接線（2-1e）：<c>PlaybackWindow</c> 只認 <c>IPlaybackSource</c>——
/// 列段／開流／收檔三件事都走介面，不再直接問 <c>SegmentRepository.ListByRange</c>。
/// </summary>
/// <remarks>
/// <para>
/// 守的失效是「抽象只做了一半」：介面與轉接器都有了，視窗卻還在直接查索引——那時
/// 本機與遠端仍然是兩套程式，新增一個回放功能（書籤、事件跳轉、匯出、多路同步）照樣
/// 要改三處，而畫面上完全看不出來（兩邊都播得出來，只有口徑慢慢漂移）。
/// </para>
/// <para>
/// 桌面沒有 WPF 執行期測試環境，所以接線只能用原始碼契約釘住：注入點、三條列段路徑、
/// 開流與收檔各一個入口，以及「可播的段」不再由視窗自己問索引。
/// </para>
/// </remarks>
public sealed class PlaybackSourceWiringContractTests
{
    private const string Code = "src/HeliVMS.App/PlaybackWindow.xaml.cs";

    /// <summary>
    /// 注入點：建構式收一個 <c>IPlaybackSource</c>，沒給時用本機索引轉接器（桌面＝本機）；
    /// 列段、開流、收檔各只有一個入口，全部走介面。
    /// </summary>
    [Fact]
    public void 回放視窗只透過IPlaybackSource列段開流收檔()
    {
        var source = SourceContract.Read(Code);

        // 注入點：來源是建構式參數（三條路各自注入自己的轉接器），預設走 CreateDefaultSource
        // （§30：沒開遠端節點就是本機轉接器）。
        Assert.Contains("private readonly IPlaybackSource _source;", source);
        Assert.Contains("IPlaybackSource? playbackSource = null", source);
        Assert.Contains("_source = playbackSource ?? CreateDefaultSource(_segments, _store);", source);
        var defaultSource = SourceContract.BodyOf(source, "CreateDefaultSource");
        Assert.Contains("RemotePlaybackSettings.IsActive(", defaultSource);
        Assert.Contains("new RemotePlaybackSource(", defaultSource);
        Assert.Contains("new LocalPlaybackSource(segments)", defaultSource);

        // 三條列段路徑（當日清單、跨段跳轉／循環、次畫面）都走同一個入口，入口只認 ListAsync。
        Assert.Contains("_source.ListAsync(", SourceContract.BodyOf(source, "ListSourceSegments"));
        Assert.Contains("ListSourceSegments(", SourceContract.BodyOf(source, "LoadSegments"));
        Assert.Contains("ListSourceSegments(", SourceContract.BodyOf(source, "SegmentsForDay"));
        Assert.Contains("ListSourceSegments(", SourceContract.BodyOf(source, "LoadPaneSegments"));

        // 開流與收檔：主畫面與次畫面共用 CreateSession，收尾只有 DisposeQuietly 一個漏斗。
        Assert.Contains("OpenSourceStream(", SourceContract.BodyOf(source, "CreateSession"));
        Assert.Contains("_source.OpenAsync(", SourceContract.BodyOf(source, "OpenSourceStream"));
        Assert.Contains("_source.CloseAsync(", SourceContract.BodyOf(source, "DisposeQuietly"));

        // 「可播的段」不再由視窗直接問索引：corrupt 段（提示列）不是可播的段，走另一條查詢。
        Assert.DoesNotContain("_segments.ListByRange(", source);
        Assert.Contains("_segments.ListCorruptByRange(", SourceContract.BodyOf(source, "LoadSegments"));
    }

    /// <summary>
    /// 三條路各自一個轉接器，都實作同一個介面；桌面預設注入的是本機那一個。
    /// </summary>
    [Fact]
    public void 三條路各自有實作IPlaybackSource的轉接器()
    {
        Assert.Contains(": IPlaybackSource", SourceContract.Read("src/HeliVMS.Storage/LocalPlaybackSource.cs"));
        Assert.Contains(": IPlaybackSource", SourceContract.Read("src/HeliVMS.WebApi/HlsPlaybackSource.cs"));
        Assert.Contains(": IPlaybackSource", SourceContract.Read("src/HeliVMS.Qctek/Live/QccNemoPlaybackSource.cs"));
    }
}
