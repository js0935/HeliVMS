using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HeliVMS.App.Services;
using HeliVMS.Media;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>回放視窗（M3/M8）：挑選頻道/日期/錄影片段，以 PlaybackSession 播放；含當日時間軸帶與進度列跳轉。</summary>
public partial class PlaybackWindow : Window
{
    private readonly SqliteStore _store;
    private readonly ChannelRepository _channels;
    private readonly SegmentRepository _segments;

    /// <summary>
    /// 回放來源（2-1e）：列段／開流／收檔一律只認這個介面。桌面注入本機索引轉接器
    /// （<see cref="LocalPlaybackSource"/>，索引＋磁碟）；遠端 HLS／QCC 由各自的宿主
    /// 注入自己的轉接器（<c>HlsPlaybackSource</c>／<c>QccNemoPlaybackSource</c>）。
    /// </summary>
    /// <remarks>
    /// <c>_segments</c> 仍然留著：它不是「可播的段」的入口，而是索引健康診斷
    /// （corrupt 段的失敗原因、索引讀取錯誤、日曆粗體、對帳資料夾）的查詢端。
    /// </remarks>
    private readonly IPlaybackSource _source;

    /// <summary>來源是否由這個視窗建立（<c>false</c>＝呼叫端注入，關窗不該替別人釋放）。</summary>
    private readonly bool _ownsSource;

    /// <summary>開著的來源串流（<see cref="CreateSession"/> 開、<see cref="DisposeQuietly"/> 收）。</summary>
    private readonly ConcurrentDictionary<PlaybackSession, PlaybackStream> _openedStreams = new();

    private readonly SegmentIndexReconciler _reconciler;
    private readonly RedactionRepository _redactions;
    private readonly BookmarkRepository _bookmarkRepo;
    private readonly SegmentKeyframeRepository _keyframes;
    private long? _focusChannelId;
    private readonly DateTime? _focusUtc;

    /// <summary>開窗後直接播當日最後一段（從即時畫面／地圖圖釘按「回放」時使用）。</summary>
    private readonly bool _autoPlayLatest;

    /// <summary>
    /// 回放前把正在錄的段收檔的服務；null 表示這個入口沒有錄影可收（例如設定中心的獨立回放）。
    /// </summary>
    private readonly IPlaybackRecordingFinalizer? _finalizer;

    /// <summary>
    /// 等收檔的上限。收檔正常是幾百毫秒（ffmpeg 寫完一個 fragment），
    /// 但攝影機卡住時不能讓「按回放」變成等半分鐘——逾時就照舊載入索引。
    /// </summary>
    private static readonly TimeSpan FinalizeTimeout = TimeSpan.FromSeconds(2);

    private PlaybackSession? _session;
    private SegmentRecord? _current;

    /// <summary>以圖搜圖的命中（標在時間軸頂端；換頻道/換日清空）。</summary>
    private IReadOnlyList<FrameSimilarityHit> _searchHits = [];

    /// <summary>
    /// 回放的聲音（只做主畫面、單聲道）。與影格共用同一個解碼 ffmpeg：行程多吐一份 PCM
    /// 到本機 UDP，接收器在 <see cref="PlayFrom"/> 裡先綁好埠。
    /// </summary>
    private AudioOutput? _audio;

    /// <summary>目前這一段的收音接收器（跟著段換、跟著段關）。</summary>
    private AudioStreamReceiver? _audioReceiver;
    private double _basePos;
    private double _posInside;

    /// <summary>§40：每格 OSD 後面附上「離母鐘多少秒」（設定 <c>playback.debug_drift</c>，預設關）。</summary>
    private bool _showDriftDebug;

    /// <summary>
    /// 最近一次真的畫出影格的 session 版本（0＝還沒畫過）。
    /// </summary>
    /// <remarks>
    /// 進入多路對時之前必須知道主畫面「有沒有畫面」：<c>_posInside</c> 在按下播放的當下就被
    /// 設成跳轉位置，拿它當母鐘等於用一個還沒顯示的時刻去要求其他格——其他格會白等一個啟動週期。
    /// </remarks>
    private long _renderedVersion;
    private bool _stopping;
    private long _sessionVersion;
    private WriteableBitmap? _bitmap;
    private int _lastWidth;
    private int _lastHeight;
    private IReadOnlyList<SegmentItem> _bandSegments = [];
    private List<AlarmEventRecord> _events = [];

    /// <summary>事件清單的類型過濾（§22）；null＝全部。</summary>
    private string? _eventTypeFilter;
    private List<BookmarkRecord> _bookmarks = [];

    /// <summary>已載入日的關鍵幀索引（segment id → 關鍵幀）；背景補建完成後整份換掉。</summary>
    private IReadOnlyDictionary<long, IReadOnlyList<SegmentKeyframe>> _keyframeCache = new Dictionary<long, IReadOnlyList<SegmentKeyframe>>();

    /// <summary>關鍵幀索引世代：換日／換頻道時遞增，讓上一輪的背景探測自行放棄。</summary>
    private int _keyframeGeneration;

    /// <summary>目前載入日的零時（UTC）；書籤標記與色帶共用同一條時間軸的起點。</summary>
    private DateTime _dayStartUtc;
    private HeliVMS.Storage.PlaybackTimeline? _timeline;

    /// <summary>時間軸目前的檢視窗（UTC）。載入日時重設為全日；滾輪縮放夾在當日窗內（§3.4/§8.5）。</summary>
    private HeliVMS.Storage.TimelineViewWindow? _view;
    private bool _seeking;
    private bool _scrubbing;

    /// <summary>選擇區間窗（§8.5「拖拽選取範圍」）：Shift+左鍵在帶子上拖出的 UTC 起止；null＝無選擇。</summary>
    private (DateTime StartUtc, DateTime EndUtc)? _rangeSelection;
    private bool _selecting;
    private DateTime _selectAnchorUtc;

    /// <summary>選擇窗覆蓋層：半透明矩形＋左右起止手柄；當一個單位整組換掉，不會殘留上一次的手柄。</summary>
    private FrameworkElement? _selectionRect;

    /// <summary>正在拖曳的起止手柄：-1＝左緣、+1＝右緣、0＝不是拖手柄（是重新框選）。</summary>
    private int _rangeResizeEdge;

    /// <summary>左側清單是否已收合（§8.5「可收合側欄」）。</summary>
    private bool _sidebarCollapsed;

    /// <summary>重播所選區間時的上界；播放頭一越過就自動停（PlayFrom／停止／換載入都會清掉）。</summary>
    private DateTime? _rangeStopUtc;

    /// <summary>
    /// 這次播放的起點（重播所選區間時才有）：循環要回到這裡，而不是回到整段的開頭。
    /// </summary>
    private DateTime? _rangeStartUtc;
    private bool _pendingFramePause;

    /// <summary>
    /// 左側「攝影機選擇」勾選清單：勾幾台就同時播幾路，是回放牆路數與成員的唯一來源。
    /// </summary>
    /// <remarks>
    /// 舊的左側是「錄影片段清單」，點一列就播那一段；改成時間軸選時刻之後，片段清單消失，
    /// 這份勾選清單接手「要播哪幾台」。播哪一路的起點仍由時間軸／事件／書籤決定，
    /// 但每個勾選的頻道各自 LoadPaneSegments 並由 SyncPanes 對到母鐘同一時刻。
    /// </remarks>
    private List<CameraPick> _cameraPicks = [];

    /// <summary>最後一次跳轉落到的片段；左側已無片段清單，遮蔽匯出入口靠它帶時間範圍。</summary>
    private SegmentItem? _selectedBand;

    /// <summary>程式自己改勾選狀態時為 true，避免 Checked/Unchecked 事件再排一次載入。</summary>
    private bool _suppressCameraPickReload;

    /// <summary>
    /// 上次記住的勾選台數；第一次開窗（沒有任何既有勾選）時用它預勾前 N 台。
    /// 路數完全由勾選決定，所以偏好存的是台數，不再是分割下拉的索引。
    /// </summary>
    private int _initialPickCount = 1;

    /// <summary>勾選清單的一列；Id 用來對回 ChannelCombo 裡同一份 ChannelInfo。</summary>
    private sealed class CameraPick : INotifyPropertyChanged
    {
        private bool _isChecked;

        public int Id { get; init; }

        public string Name { get; init; } = string.Empty;

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value)
                {
                    return;
                }

                _isChecked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>
    /// 這一段是「播到檔尾」才停下來的。按播放要從頭，而不是從終點再結束一次。
    /// </summary>
    /// <remarks>
    /// 不能只靠「位置是否已達段長」判斷：段長常常是 null（剛切出來的那一段還沒回填），
    /// 那時位置比不到終點，按播放會從檔尾續播、立刻又結束——操作員只看到按鈕沒反應。
    /// </remarks>
    private bool _playbackEnded;

    /// <summary>
    /// 重新載入索引的世代：換頻道、換日、按「載入」各遞增一次，只有最後一代的結果會寫回畫面。
    /// </summary>
    /// <remarks>
    /// 收檔（<see cref="FinalizeRunningSegmentAsync"/>）是非同步的，最長等兩秒；連續換台或換日時
    /// 兩次載入會交錯。沒有世代編號的話，先出發的那一次會後抵達，用舊的頻道／日期覆蓋新選取——
    /// 操作員看到的是「選了 B 台、清單卻是 A 台」。
    /// </remarks>
    private int _reloadGeneration;

    /// <summary>
    /// 由程式自己改選取（換台、回到現在、自動接續跨日）時為 true，事件處理常式不要再排一次載入。
    /// </summary>
    /// <remarks>
    /// <c>SelectedItem</c>／<c>SelectedDate</c> 一改，WPF 就同步送出 SelectionChanged，而那個處理常式
    /// 會 <c>await</c> 收檔後才 <see cref="LoadSegments"/>（裡面第一件事就是 <see cref="StopPlayback"/>）。
    /// 呼叫端若緊接著自己開播，兩秒後就被那次遲到的載入停掉：拖進回放牆的畫面播一下就黑、
    /// 點次畫面放大的那台停住不動，而日誌一片乾淨。
    /// </remarks>
    private bool _suppressSelectionReload;

    /// <summary>
    /// 開窗建樹期間不放行 <see cref="OnCameraPickChanged"/>。XAML 還沒有 <c>CameraCheckList</c>
    /// 的時候不會有事，但第一次 <see cref="LoadChannels"/> 建立勾選清單時，CheckBox 綁到
    /// <c>IsChecked = true</c> 會送出 Checked，此刻 PlayerArea／PlayerFrame 還沒建立，
    /// RebuildPanes 取用會 NullReferenceException（被 DispatcherUnhandledException 吞掉，
    /// 症狀是「按回放完全沒反應」）。建構子在 InitializeComponent 與 LoadChannels 之後才置位。
    /// </summary>
    private bool _uiReady;

    /// <summary>播放頭線身：2px 白線貫穿帶子，是播放位置的主體（§8.5「播放頭(菱形)」）。</summary>
    private readonly Rectangle _cursor = new() { Width = 2, Fill = Brushes.White, IsHitTestVisible = false };

    /// <summary>播放頭頂端菱形帽：單獨一條白線只是「一條豎線」，看不出頭在哪一端；
    /// 頂端菱形標出播放頭位置，也與選擇區間窗的方形區塊在視覺上分得開。</summary>
    private readonly Rectangle _cursorCap = new()
    {
        Width = CursorCapSize,
        Height = CursorCapSize,
        Fill = Brushes.White,
        IsHitTestVisible = false,
        RenderTransform = new RotateTransform(45, CursorCapSize / 2, CursorCapSize / 2),
    };
    private IReadOnlyList<RedactionRegion> _activeRegions = [];

    /// <summary>回放日曆本體（藏在 DatePicker 彈窗裡），第一次開啟彈窗時抓一次。</summary>
    private Calendar? _dateCalendar;
    private bool _dateCalendarWired;

    // 回放牆（§8.5）：主畫面以外的同步次畫面。每一格各自解自己的頻道，但共用主畫面的
    // 播放頭時鐘（見 SyncPanes）；焦點一律是主畫面（ChannelCombo 選取的那台）。
    private readonly List<Pane> _panes = [];
    private readonly DispatcherTimer _syncTimer;

    /// <summary>
    /// 次畫面重建的世代：非同步列段期間又重建時，舊的那一輪不得把畫面補回來。
    /// </summary>
    private int _paneGeneration;

    /// <summary>同步計時器／強制同步的重入防護（一次只跑一輪，期間的請求合併成下一輪）。</summary>
    private bool _syncBusy;
    private bool _syncPending;
    private bool _syncPendingForce;

    /// <summary>倒轉的節拍器（每 250ms 一步；見 <see cref="HeliVMS.Shared.PlaybackReversePump"/>）。</summary>
    private readonly DispatcherTimer _reverseTimer;

    /// <summary>倒轉節拍的非同步重入防護（上一步還在開流時，下一個 Tick 直接略過）。</summary>
    private bool _reverseBusy;

    /// <summary>倒轉進行中；任何使用者操作（播放／停止／拖曳／點時間軸）都要把它關掉。</summary>
    private bool _reversing;

    /// <summary>倒轉連續跳過的節拍數（上一步首幀未到）；達門檻放棄，見 <see cref="HeliVMS.Shared.PlaybackReversePump.MaxSkippedBeats"/>。</summary>
    private int _reverseSkippedBeats;

    /// <summary>回放牆上的一個次畫面（頻道、影像、解碼工作與其當日區段）。</summary>
    private sealed class Pane
    {
        public required ChannelInfo Channel { get; init; }

        public required Border Frame { get; init; }

        public required Image Image { get; init; }

        public required TextBlock Osd { get; init; }

        public IReadOnlyList<SegmentRecord> Segments { get; init; } = [];

        public PlaybackSession? Session { get; set; }

        public SegmentRecord? Current { get; set; }

        public double BasePos { get; set; }

        public double PosInside { get; set; }

        /// <summary>
        /// 這一格「按下播放到第一張影格」的估計延遲（秒）。
        /// </summary>
        /// <remarks>
        /// 對時跳轉時先加上它，畫面才會出現在正確的時刻：每一格的 ffmpeg 啟動＋seek 時間
        /// 不一樣，不加這一項的話啟動慢的那格會永遠落後同樣的秒數（現場看到的就是「各播各的」）。
        /// </remarks>
        public double StartupLatencySeconds { get; set; } = 0.5;

        /// <summary>本次啟動的牆鐘時間；第一張影格到達時用來量啟動延遲，量完歸零。</summary>
        public DateTime? StartedAtUtc { get; set; }

        public long Version { get; set; }

        public WriteableBitmap? Bitmap { get; set; }

        public int LastWidth { get; set; }

        public int LastHeight { get; set; }

        public bool NoRecording { get; set; }

        /// <summary>最後一次重寫 OSD 文字的時刻（限流用；見 OnPaneFrame）。</summary>
        public DateTime LastOsdAtUtc { get; set; }

        /// <summary>最後一次寫進 OSD 的文字（文字沒變就不重寫，見 <see cref="PlaybackPaneOsd.ShouldUpdate"/>）。</summary>
        public string LastOsdText { get; set; } = string.Empty;

        /// <summary>待畫的最新影格（§36：高倍速時只畫最新的一張，不再每張都排進 Dispatcher）。</summary>
        public LatestFrameMailbox<PaneFrame> Frames { get; } = new();

        /// <summary>最後一張影格到達的時刻（診斷用：這一格還有沒有在更新）。</summary>
        public DateTime LastFrameAtUtc { get; set; }

        /// <summary>這一格開播以來重開解碼的次數（對時跳轉、換段；診斷用）。</summary>
        public int Restarts { get; set; }

        /// <summary>已顯示的影格數（算這一格的實際更新率；診斷用）。</summary>
        public long ShownFrames { get; set; }

        /// <summary>最後量到的母鐘漂移（秒，正＝這一格超前；診斷用）。</summary>
        public double LastDriftSeconds { get; set; }

        /// <summary>
        /// 這一輪為了等最慢的一格而停下來多久（秒；0＝沒有等）。
        /// </summary>
        /// <remarks>
        /// 多路對時走「停下來等」而不是「重開行程」，所以這個值平常是 0，只有在某幾格啟動較慢時
        /// 才短暫大於 0；日誌上的 <c>hold=</c> 就是它。
        /// </remarks>
        public double HoldSeconds { get; set; }

        /// <summary>已經播到檔案結尾的區段 Id（0＝沒有）；見 <see cref="SyncPanes"/> 的說明。</summary>
        public long FinishedSegmentId { get; set; }

        /// <summary>那一格最後一張影格的錄影時刻（絕對），用來判斷母鐘是否還停在同一個區段裡。</summary>
        public DateTime FinishedAtUtc { get; set; }
    }

    private static readonly Brush s_redactFilledStroke = Frozen(Color.FromRgb(0xE5, 0x53, 0x3C));
    private static readonly Brush s_redactBlurStroke = Frozen(Color.FromRgb(0xE5, 0xC8, 0x3C));
    private static readonly Brush s_redactFilledFill = Frozen(Color.FromArgb(0x59, 0xE5, 0x53, 0x3C));
    private static readonly Brush s_redactBlurFill = Frozen(Color.FromArgb(0x33, 0xE5, 0xC8, 0x3C));

    // 時間軸帶分兩列：上班放錄影區塊，下班放事件標記，標記才不會壓在區塊上看不清楚（§8.5 專業時間軸）。
    private static readonly Brush s_bandEmptyFill = Frozen(Color.FromRgb(0x33, 0x41, 0x4F));
    private static readonly Brush s_selectionFill = Frozen(Color.FromArgb(0x33, 0x4D, 0x9F, 0xFF));
    private static readonly Brush s_selectionStroke = Frozen(Color.FromRgb(0x4D, 0x9F, 0xFF));

    /// <summary>以圖搜圖命中的標記色（紫色——避開事件標記的紅/藍/黃/灰/綠）。</summary>
    private static readonly Brush s_searchMarkFill = Frozen(Color.FromRgb(0xB3, 0x5C, 0xE5));

    /// <summary>
    /// 時間軸上的書籤刻度（黃）。事件刻度依類別分色（<see cref="HeliVMS.Shared.TimelineEventPalette"/>）、
    /// 書籤固定黃色 2px——一個是機器記的事件、一個是操作員自己標的；顏色與寬度一樣就分不出
    /// 「我標過哪裡」。
    /// </summary>
    private static readonly Brush s_bookmarkMarkFill = Frozen(Color.FromRgb(0xE5, 0xC8, 0x3C));

    /// <summary>
    /// 事件刻度的筆刷快取：色票在 <see cref="HeliVMS.Shared.TimelineEventPalette"/>（純資料），
    /// 這裡只在啟動時把 6 個色值轉成凍結筆刷。每幀都解析字串會讓時間軸重畫變成字串工作。
    /// </summary>
    private static readonly IReadOnlyDictionary<string, Brush> s_eventTypeBrushes = BuildEventTypeBrushes();

    private static IReadOnlyDictionary<string, Brush> BuildEventTypeBrushes()
    {
        var map = new Dictionary<string, Brush>(StringComparer.Ordinal);
        foreach (var hex in HeliVMS.Shared.TimelineEventPalette.All)
        {
            map[hex] = Frozen((Color)ColorConverter.ConvertFromString(hex));
        }

        return map;
    }

    /// <summary>通道色帶列（§8.5）每排的色條高度與間距；4 路牆總高 26px，不搶主帶子的空間。</summary>
    private const double ChannelBandStripHeight = 5;
    private const double ChannelBandStripGap = 2;

    /// <summary>起止手柄的抓取容差（像素）：描邊只有 1px，照描邊抓根本抓不到。</summary>
    private const double RangeHandlePx = 6;

    /// <summary>播放頭頂端菱形帽的邊長（像素）。</summary>
    private const double CursorCapSize = 8;

    /// <summary>牆邊框的預設色；通道色只在有牆時上色，沒有通道時回到這個底色。</summary>
    private static readonly Brush s_defaultFrameBorder = Frozen(Color.FromRgb(0x2A, 0x4A, 0x73));

    /// <summary>倒轉鈕的底：閒置＝一般藍、進行中＝紅棕（一眼看出「現在是倒著播」）。</summary>
    private static readonly Brush BrReverseIdle = Frozen(Color.FromRgb(0x1F, 0x3A, 0x5F));

    private static readonly Brush BrReverseActive = Frozen(Color.FromRgb(0x8A, 0x3C, 0x2E));

    /// <summary>通道色盤（§8.5）：色帶列與牆邊框共用，索引由 PlaybackChannelPalette 決定。</summary>
    private static readonly Brush[] s_channelPalette =
    [
        Frozen(Color.FromRgb(0x2A, 0x7F, 0xC9)),
        Frozen(Color.FromRgb(0x3F, 0xB9, 0x84)),
        Frozen(Color.FromRgb(0xD9, 0x8E, 0x32)),
        Frozen(Color.FromRgb(0xB0, 0x5A, 0xC9)),
        Frozen(Color.FromRgb(0x5A, 0xC9, 0xD9)),
        Frozen(Color.FromRgb(0xC9, 0x5A, 0x6B)),
        Frozen(Color.FromRgb(0x8A, 0xA3, 0x3C)),
        Frozen(Color.FromRgb(0x7F, 0x8C, 0xA3)),
    ];

    private static Brush ChannelBrush(int channelId)
        => s_channelPalette[HeliVMS.Storage.PlaybackChannelPalette.IndexFor(channelId)];

    /// <summary>日曆有錄影日的字色：與鍵盤焦點環同色 #4D9FFF，深底 #12233C 上對比約 5.8:1。</summary>
    private static readonly Brush s_recordedDayForeground = Frozen(Color.FromRgb(0x4D, 0x9F, 0xFF));
    private const double BandBarTop = 3;
    private const double BandMarkerSize = 12;
    private const double BandMarkerMargin = 3;

    // 關鍵幀刻度（§3.4「播放頭為關鍵幀吸附」）：比錄影色塊更深一階，只在放大到看得清間隔時才畫。
    private static readonly Brush s_keyframeTick = Frozen(Color.FromRgb(0x0B, 0x24, 0x3B));
    private const double KeyframeTickMinPx = 3;

    // 主時間列（§8.5）：刻度是輔助線，顏色只能比色帶底色亮一點，搶過錄影色塊就本末倒置。
    private static readonly Brush s_rulerTick = Frozen(Color.FromRgb(0x2A, 0x4A, 0x73));
    private static readonly Brush s_rulerText = Frozen(Color.FromRgb(0x8F, 0xA8, 0xC4));

    private sealed record SegmentItem(SegmentRecord Segment, string StartLabel, string DurationLabel, string SizeLabel);

    private sealed record EventItem(long Id, string StartLabel, string TypeLabel, string DetailLabel);

    private sealed record BookmarkItem(long Id, DateTime AtUtc, string StartLabel, string NoteLabel);

    /// <summary>
    /// 建立回放視窗。
    /// </summary>
    /// <param name="store">資料庫。</param>
    /// <param name="focusChannelId">開窗即選定的頻道。</param>
    /// <param name="focusUtc">開窗即跳到的時刻（事件中心用）；有值時優先於 <paramref name="autoPlayLatest"/>。</param>
    /// <param name="autoPlayLatest">
    /// 開窗後直接播當日最後一段。從即時畫面或地圖圖釘按「回放」時必須開啟：
    /// 操作員要的是「這台剛才的畫面」，只把頻道選好而播放器停在黑畫面，看起來就像回放壞了。
    /// </param>
    /// <param name="playbackFinalizer">
    /// 載入時間軸前先把正在錄的那一段收檔的服務。少了它，清單裡永遠少掉「最後一分鐘」，
    /// 而畫面上完全看不出來少了什麼（錄影是一段一個檔，正在寫的那一段在分段時間到期前
    /// 不存在於索引）。null 時照舊載入索引現況。
    /// </param>
    /// <param name="playbackSource">
    /// 回放來源（2-1e）。<c>null</c> 時用本機索引轉接器（<see cref="LocalPlaybackSource"/>）；
    /// 遠端 HLS／QCC 由呼叫端注入各自的轉接器——視窗本身不再直接問 <c>SegmentRepository</c>
    /// 「有哪些可播的段」。
    /// </param>
    public PlaybackWindow(
        SqliteStore store,
        long? focusChannelId = null,
        DateTime? focusUtc = null,
        bool autoPlayLatest = false,
        IPlaybackRecordingFinalizer? playbackFinalizer = null,
        IPlaybackSource? playbackSource = null)
    {
        _store = store;
        _focusChannelId = focusChannelId;
        _focusUtc = focusUtc;
        _autoPlayLatest = autoPlayLatest;
        _finalizer = playbackFinalizer;
        _channels = new ChannelRepository(_store);
        _segments = new SegmentRepository(_store);
        _reconciler = new SegmentIndexReconciler(_segments);
        // 對帳器不交給來源：LoadSegments 的 ReconcileSegments 需要 missing／unverified 的
        // 計數來說明提示列（「N 段錄影檔已不存在」與「磁碟未就緒」是兩件事），來源轉接器
        // 只回「可播的段」，不會把這兩個數字帶回來。
        _ownsSource = playbackSource is null;
        _source = playbackSource ?? CreateDefaultSource(_segments, _store);
        _redactions = new RedactionRepository(_store);
        _bookmarkRepo = new BookmarkRepository(_store);
        _keyframes = new SegmentKeyframeRepository(_store);
        InitializeComponent();
        ApplyI18n();

        // §40：每格 OSD 附上落後母鐘秒數的除錯開關（預設關；WritePaneDiagnostics 每 5 秒重讀）。
        _showDriftDebug = new SettingsRepository(_store).Get(PlaybackDriftLabel.SettingKey) == "1";

        // 速度預設 1×。XAML 的 SelectedIndex 在項目還沒建立時可能被忽略，
        // 這裡再設一次才保證是 1×——0.5× 的預設會讓操作員以為「回放怎麼慢慢的」，
        // 也會讓喇叭按不下去（非 1× 不播聲音）。有上次的偏好的話以偏好為準。
        RestorePlaybackPreferences();

        DatePick.SelectedDate = DateTime.Today;
        LoadChannels();
        BandCanvas.Children.Add(_cursor);
        BandCanvas.Children.Add(_cursorCap);
        Canvas.SetZIndex(_cursor, 10);
        Canvas.SetZIndex(_cursorCap, 11);

        // 次畫面不需要每一幀都重算：主畫面時鐘每 150ms 檢查一次，只有明顯飄掉或需要換段時才重啟該格。
        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _syncTimer.Tick += (_, _) => _ = SyncPanes(force: false);

        // 倒轉的節拍：每 250ms 往回退一步（步長由速度決定，見 PlaybackReversePump）。
        // 節拍與步長都放在純函式裡，這裡只負責「問下一步 → 顯示」。
        _reverseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(HeliVMS.Shared.PlaybackReversePump.TickSeconds),
        };
        _reverseTimer.Tick += (_, _) => OnReverseTick();

        // 建樹與初始勾選都完成後才放行 OnCameraPickChanged：見 _uiReady 註解。
        _uiReady = true;
    }

    // 回放偏好：速度、勾選台數、自動接續、循環。回看事故的習慣（例如 4× ＋ 四路 ＋ 自動接續）
    // 每次都重選一次是純浪費，而這些值本來就該跟著操作員而不是跟著視窗。
    private const string SpeedSettingKey = "playback.speed";

    // 鍵名沿用 `playback.split`（升級後的資料庫裡已經有值），但語意改成「勾選台數」：
    // 路數由左側勾選決定，記住的當然是台數，不是一個已經不存在的下拉索引。
    private const string SplitSettingKey = "playback.split";

    private const string AutoAdvanceSettingKey = "playback.auto_advance";

    private const string LoopSettingKey = "playback.loop";

    /// <summary>上次檢視的頻道：操作員通常固定回看同一台，開窗直接落在它上面。</summary>
    private const string ChannelSettingKey = "playback.channel_id";

    /// <summary>上次檢視的頻道 Id（讀不到或不合法時 null）。</summary>
    private long? _rememberedChannelId;

    /// <summary>還原上次的回放偏好（壞值／越界一律退回預設，見 <see cref="PlaybackPreferenceValues"/>）。</summary>
    private void RestorePlaybackPreferences()
    {
        var settings = new SettingsRepository(_store);

        // 上次的頻道：壞值（頻道被刪）不該讓回放視窗開不起來，退回清單第一台。
        var storedChannel = settings.Get(ChannelSettingKey);
        _rememberedChannelId = long.TryParse(
            storedChannel,
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture,
            out var channelId) && channelId > 0
                ? channelId
                : null;

        SpeedCombo.SelectedIndex = PlaybackPreferenceValues.Index(
            settings.Get(SpeedSettingKey), SpeedCombo.Items.Count, fallback: 1);

        // 勾選台數：夾在 1（至少一路）與牆的設計上限之間。舊版存的是下拉索引（0–7），
        // 升級後第一次開窗會被讀成 1–7 台——一次性失真，之後每個視窗都存正確的台數。
        _initialPickCount = PlaybackPreferenceValues.Count(
            settings.Get(SplitSettingKey),
            minimum: 1,
            maximum: HeliVMS.Shared.PlaybackWallBudget.SplitOptions[^1],
            fallback: 1);
        AutoAdvanceCheck.IsChecked = PlaybackPreferenceValues.Bool(
            settings.Get(AutoAdvanceSettingKey), fallback: true);
        LoopCheck.IsChecked = PlaybackPreferenceValues.Bool(settings.Get(LoopSettingKey), fallback: false);
    }

    /// <summary>寫回目前選項（速度、勾選台數、自動接續、循環）。</summary>
    private void SavePlaybackPreferences()
    {
        try
        {
            var settings = new SettingsRepository(_store);
            settings.Set(SpeedSettingKey, SpeedCombo.SelectedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
            settings.Set(SplitSettingKey, SplitCount().ToString(System.Globalization.CultureInfo.InvariantCulture));
            settings.Set(AutoAdvanceSettingKey, AutoAdvanceCheck.IsChecked == true ? "1" : "0");
            settings.Set(LoopSettingKey, LoopCheck.IsChecked == true ? "1" : "0");
            if (ChannelCombo.SelectedItem is ChannelInfo selected)
            {
                settings.Set(ChannelSettingKey, selected.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                _rememberedChannelId = selected.Id;
            }
        }
        catch (Exception)
        {
            // 記不住偏好不該讓回放不能用（資料庫忙碌時仍要能播）。
        }
    }

    private void OnPlaybackPreferenceToggled(object sender, RoutedEventArgs e) => SavePlaybackPreferences();

    private void ApplyI18n()
    {
        Title = Localizer.T("Playback.Title");
        PlaybackChannelLabel.Text = Localizer.T("Playback.Channel");
        PlaybackDateLabel.Text = Localizer.T("Playback.Date");
        LoadButton.Content = Localizer.T("Playback.Load");
        LoadButton.ToolTip = Localizer.T("Playback.LoadTip");
        RedactExportButton.Content = Localizer.T("Playback.RedactExport");
        RedactExportButton.ToolTip = Localizer.T("Playback.RedactTip");
        PlaybackCameraSelectionLabel.Text = Localizer.T("Playback.CameraSelection");
        PlaybackDayEventsLabel.Text = Localizer.T("Playback.DayEvents");
        PlaybackDayEventsLabel2.Text = Localizer.T("Playback.DayEvents");
        EventTypeFilterCombo.ToolTip = Localizer.T("Playback.EventTypeFilterTip");
        EvtColStart.Header = Localizer.T("Playback.ColStart");
        EvtColType.Header = Localizer.T("Playback.ColType");
        EvtColDetail.Header = Localizer.T("Playback.ColDetail");
        PlaybackBookmarksLabel.Text = Localizer.T("Playback.Bookmarks");
        BmColStart.Header = Localizer.T("Playback.ColStart");
        BmColNote.Header = Localizer.T("Playback.ColNote");
        AddBookmarkMenuItem.Header = Localizer.T("Playback.AddBookmark");
        RenameBookmarkMenuItem.Header = Localizer.T("Playback.RenameBookmark");
        DeleteBookmarkMenuItem.Header = Localizer.T("Playback.DeleteBookmark");
        ReplayRangeMenuItem.Header = Localizer.T("Playback.ReplayRange");
        ExportRangeMenuItem.Header = Localizer.T("Playback.ExportRange");
        ClearRangeMenuItem.Header = Localizer.T("Playback.ClearRange");
        try { if (CloseButton != null) CloseButton.ToolTip = Localizer.T("Playback.CloseTip"); } catch { if (CloseButton != null) CloseButton.ToolTip = "關閉"; }
        EmptyHint.Text = Localizer.T("Playback.EmptyHint");
        PlayPauseButton.Content = Localizer.T("Playback.Play");
        PlayPauseButton.ToolTip = Localizer.T("Playback.PlayPauseTip");
        StopButton.Content = Localizer.T("Playback.Stop");
        StopButton.ToolTip = Localizer.T("Playback.StopTip");
        PlaybackSpeedLabel.Text = Localizer.T("Playback.Speed");
        ZoomSlider.Minimum = PlaybackTimelineScale.SliderValueFromSpan(TimeSpan.FromSeconds(PlaybackTimelineScale.MinSpanSeconds));
        ZoomSlider.Maximum = PlaybackTimelineScale.SliderValueFromSpan(TimeSpan.FromSeconds(PlaybackTimeline.DaySeconds));
        ZoomSlider.ToolTip = Localizer.T("Playback.ZoomTip");
        SnapshotMenuItem.Header = Localizer.T("Snapshot.Capture");
        WallCapacityText.ToolTip = Localizer.T("Playback.WallCapacityTip");
        SidebarToggleButton.ToolTip = Localizer.T("Playback.SidebarTip");
        SidebarToggleButton.Content = Localizer.T("Playback.SidebarHide");
        AutoAdvanceCheck.Content = Localizer.T("Playback.AutoAdvance");
        AutoAdvanceCheck.ToolTip = Localizer.T("Playback.AutoAdvanceTip");
        PrevSegmentButton.Content = Localizer.T("Playback.PrevSegment");
        PrevSegmentButton.ToolTip = Localizer.T("Playback.PrevSegmentTip");
        PrevFrameButton.Content = Localizer.T("Playback.PrevFrame");
        PrevFrameButton.ToolTip = Localizer.T("Playback.PrevFrameTip");
        ReverseButton.Content = Localizer.T("Playback.Reverse");
        ReverseButton.ToolTip = Localizer.T("Playback.ReverseTip");
        NextFrameButton.Content = Localizer.T("Playback.NextFrame");
        NextFrameButton.ToolTip = Localizer.T("Playback.NextFrameTip");
        NextSegmentButton.Content = Localizer.T("Playback.NextSegment");
        NextSegmentButton.ToolTip = Localizer.T("Playback.NextSegmentTip");
        LoopCheck.Content = Localizer.T("Playback.Loop");
        LoopCheck.ToolTip = Localizer.T("Playback.LoopTip");
        PrevEventButton.Content = Localizer.T("Playback.PrevEvent");
        PrevEventButton.ToolTip = Localizer.T("Playback.PrevEventTip");
        NextEventButton.Content = Localizer.T("Playback.NextEvent");
        NextEventButton.ToolTip = Localizer.T("Playback.NextEventTip");
        JumpToNowButton.Content = Localizer.T("Playback.Now");
        JumpToNowButton.ToolTip = Localizer.T("Playback.NowTip");
        SyncNowButton.Content = Localizer.T("Playback.SyncNow");
        SyncNowButton.ToolTip = Localizer.T("Playback.SyncNowTip");
        ImageSearchButton.Content = Localizer.T("Playback.ImageSearch");
        ImageSearchButton.ToolTip = Localizer.T("Playback.ImageSearchTip");
        RedactionOverlayCheck.Content = Localizer.T("Playback.ShowRedaction");
        RedactionOverlayCheck.ToolTip = Localizer.T("Playback.ShowRedactionTip");
    }

    private void LoadChannels()
    {
        var channels = _channels.List();
        ChannelCombo.ItemsSource = channels;
        ChannelCombo.DisplayMemberPath = nameof(ChannelInfo.Name);

        if (channels.Count == 0)
        {
            return;
        }

        // 一定要挑 ItemsSource 裡的那一個實例。ComboBox.SelectedItem 是「參考」比對：
        // 給一個同 Id 但來自另一份 List() 的物件會被 Selector 直接丟掉（SelectedItem 變 null、
        // SelectedIndex 變 -1），於是 LoadSegments 認為沒選頻道。實際症狀就是從即時畫面按
        // 「回放」時視窗開得出來、頻道卻沒帶進去，播放器全黑。
        if (_focusChannelId is { } focus && channels.FirstOrDefault(c => c.Id == focus) is { } match)
        {
            ChannelCombo.SelectedItem = match;
        }
        else if (_rememberedChannelId is { } remembered
            && channels.FirstOrDefault(c => c.Id == remembered) is { } rememberedMatch)
        {
            // 開窗時「指定頻道」優先（現場從即時畫面帶過來），其次才是上次檢視的那一台。
            ChannelCombo.SelectedItem = rememberedMatch;
        }
        else
        {
            ChannelCombo.SelectedIndex = 0;
        }

        RebuildCameraPicks(channels);
    }

    /// <summary>
    /// 依目前頻道清單重建左側勾選清單。重複呼叫（換台時 <see cref="SwitchChannelAsync"/> 會再
    /// <see cref="LoadChannels"/>）保留既有的勾選狀態：操作員勾好的多路不能被一次換台清掉。
    /// </summary>
    private void RebuildCameraPicks(IReadOnlyList<ChannelInfo> channels)
    {
        var previous = _cameraPicks.ToDictionary(p => p.Id, p => p.IsChecked);
        var focusId = ChannelCombo.SelectedItem is ChannelInfo focus ? focus.Id : (int?)null;

        // 第一次開窗沒有既有勾選：沿用記住的勾選台數預勾前 N 台，且一定要含焦點台
        // （主畫面播的那台若沒勾，回放牆上就看不到它）。
        var initialSet = new HashSet<int>();
        if (focusId is { } fid)
        {
            initialSet.Add(fid);
        }

        foreach (var channel in channels)
        {
            if (initialSet.Count >= _initialPickCount)
            {
                break;
            }

            initialSet.Add(channel.Id);
        }

        var picks = new List<CameraPick>(channels.Count);
        foreach (var channel in channels)
        {
            var isChecked = previous.TryGetValue(channel.Id, out var wasChecked)
                ? wasChecked
                : initialSet.Contains(channel.Id);
            if (channel.Id == focusId)
            {
                isChecked = true;
            }

            picks.Add(new CameraPick { Id = channel.Id, Name = channel.Name, IsChecked = isChecked });
        }

        _cameraPicks = picks;

        // 建立 CheckBox 時 binding 會把 IsChecked = true 變成 Checked 事件；那只是把剛建好的
        // 清單畫出來，不該再排一次載入／重建（換台時 _uiReady 已放行，這裡是最後一道）。
        _suppressCameraPickReload = true;
        try
        {
            CameraCheckList.ItemsSource = _cameraPicks;
        }
        finally
        {
            _suppressCameraPickReload = false;
        }
    }

    /// <summary>目前勾選的頻道 Id（照清單由上到下）；至少回傳一個，避免回放牆全空。</summary>
    private IReadOnlyList<int> CheckedCameraIds()
    {
        var ids = _cameraPicks.Where(p => p.IsChecked).Select(p => p.Id).ToList();
        if (ids.Count == 0 && ChannelCombo.SelectedItem is ChannelInfo focus)
        {
            ids.Add(focus.Id);
        }

        return ids;
    }

    /// <summary>把勾選狀態設成指定的一組頻道；程式決定的改動不觸發 Checked/Unchecked。</summary>
    private void SetCheckedCameras(IEnumerable<int> ids)
    {
        var set = ids.ToHashSet();
        if (set.Count == 0 && ChannelCombo.SelectedItem is ChannelInfo focus)
        {
            set.Add(focus.Id);
        }

        _suppressCameraPickReload = true;
        try
        {
            foreach (var pick in _cameraPicks)
            {
                pick.IsChecked = set.Contains(pick.Id);
            }
        }
        finally
        {
            _suppressCameraPickReload = false;
        }
    }

    /// <summary>操作員勾／取消勾一台攝影機：焦點仍在就保留，否則改第一台勾選的；重建回放牆。</summary>
    private async void OnCameraPickChanged(object sender, RoutedEventArgs e)
    {
        if (!_uiReady || _suppressCameraPickReload)
        {
            return;
        }

        var checkedIds = CheckedCameraIds();
        if (checkedIds.Count == 0)
        {
            // 不允許全不勾：全空等於沒有任何回放，而畫面上不會有任何錯誤提示。
            var fallback = ChannelCombo.SelectedItem is ChannelInfo f ? f.Id : (_cameraPicks.Count > 0 ? _cameraPicks[0].Id : 0);
            SetCheckedCameras([fallback]);
            return;
        }

        var focus = ChannelCombo.SelectedItem as ChannelInfo;
        var focusChanged = false;
        if (focus is null || !checkedIds.Contains(focus.Id))
        {
            var newFocusId = checkedIds[0];
            var newFocus = ChannelCombo.Items.OfType<ChannelInfo>().FirstOrDefault(c => c.Id == newFocusId);
            if (newFocus is not null)
            {
                _suppressSelectionReload = true;
                try
                {
                    ChannelCombo.SelectedItem = newFocus;
                }
                finally
                {
                    _suppressSelectionReload = false;
                }

                focusChanged = true;
            }
        }

        SavePlaybackPreferences();

        if (focusChanged)
        {
            // 換焦點要等新台的索引載入完成（LoadSegments 最後會 RebuildPanes）。
            await ReloadForPlaybackAsync();
            return;
        }

        await RebuildPanes();
        if (_session is not null)
        {
            StartSync();
            await SyncPanes(force: true);
        }
    }

    /// <summary>重定向本窗到指定頻道（供主視窗右鍵「此頻道」重用同窗）。</summary>
    public void FocusChannel(long channelId) => _ = SwitchChannelAsync(channelId);

    /// <summary>
    /// 頻道是否還存在。以資料庫為準，不只看下拉清單：視窗開著的時候操作員可以新增攝影機，
    /// 那份 ItemsSource 是開窗當下讀的，只比它會把新頻道判成「不存在」——拖進來完全沒反應。
    /// </summary>
    private bool ChannelExists(long channelId)
    {
        try
        {
            return _channels.List().Any(c => c.Id == channelId);
        }
        catch (Exception)
        {
            // 資料庫讀不到時退回目前清單：已載入的頻道仍可切換，不讓一次查詢失敗卡住整個操作。
            return ChannelCombo.Items.OfType<ChannelInfo>().Any(c => c.Id == channelId);
        }
    }

    /// <summary>
    /// 切到指定頻道並等當日索引載入完成；回傳 false 表示頻道不存在，或這次載入已被更新的操作取代。
    /// </summary>
    /// <remarks>
    /// 一定要等到 <see cref="LoadSegments"/> 跑完才讓呼叫端開播：換台本身會先
    /// <see cref="StopPlayback"/>，而收檔是非同步的。先開播再載入，等於畫面出現兩秒後被那次
    /// 載入自己停掉（現場症狀：拖進回放牆的頻道播一下就黑、點次畫面放大後停住）。
    /// </remarks>
    private async Task<bool> SwitchChannelAsync(long channelId)
    {
        if (!ChannelExists(channelId))
        {
            // 頻道不存在（已刪台）時什麼都不做：LoadChannels 找不到會退回第一台，
            // 那會變成「拖 A 卻播出 B」，比沒反應更糟。
            return false;
        }

        _focusChannelId = channelId;

        // 這裡改選取是「程式決定的」，事件處理常式不必再排一次載入；
        // 放行的話會多一次收檔＋載入，正好把呼叫端剛開的播放停掉。
        _suppressSelectionReload = true;
        try
        {
            LoadChannels();
        }
        catch (Exception ex)
        {
            // 由 async void 事件鏈發動（拖放、主視窗重用同窗）：例外漏出去就是整個程式結束。
            StatusText.Text = string.Format(Localizer.T("Playback.LoadFailed"), ex.Message);
            return false;
        }
        finally
        {
            _suppressSelectionReload = false;
        }

        return await ReloadForPlaybackAsync();
    }

    /// <summary>
    /// 拖入分屏立即回放（§8.5）：把即時監看某台拖進本窗，就切到該台並開播。
    /// <para>
    /// 先前已有播放頭（本窗正在播）就從同一時刻接上，維持多路比對的時刻一致；
    /// 沒有播放頭時從當日最後一段開頭播——操作員把畫面拖進回放，通常想看剛發生的事。
    /// </para>
    /// </summary>
    public void FocusChannelAndPlay(long channelId) => _ = FocusChannelAndPlayAsync(channelId);

    private async Task FocusChannelAndPlayAsync(long channelId)
    {
        // 播放頭要在換台之前記：LoadSegments 會清掉它（那時的 _current 還屬於上一台）。
        var resumeUtc = _session is not null && _current is not null
            ? _current.StartUtc.AddSeconds(_posInside)
            : (DateTime?)null;

        if (!await SwitchChannelAsync(channelId))
        {
            return;
        }

        if (resumeUtc is { } target)
        {
            if (ResumePlaybackAt(target))
            {
                return;
            }

            // 拖進來的那台在那一刻沒有錄影（空檔，或今天根本沒錄）：留在原地就是一個
            // 全黑播放器，沒有錯誤、沒有日誌，看起來像拖放沒有作用。拖進回放要看的是
            // 「剛剛發生的事」，所以改播當日最後一段，並說明為什麼時刻變了。
            if (_bandSegments.Count > 0)
            {
                StatusText.Text = Localizer.T("Playback.ResumeFellBackToLatest");
            }

            await PlayLatestSegment();
            return;
        }

        if (_bandSegments.Count > 0)
        {
            var last = _bandSegments[^1];
            SelectSegment(last);
            await PlayFrom(last.Segment, 0);
        }
    }

    private void OnPlaybackDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryGetDroppedChannelId(e.Data, out _) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnPlaybackDrop(object sender, DragEventArgs e)
    {
        if (!TryGetDroppedChannelId(e.Data, out var channelId))
        {
            return;
        }

        e.Handled = true;
        FocusChannelAndPlay(channelId);
    }

    /// <summary>從拖放資料取出頻道 Id；自訂格式優先，文字格式當後備（其他來源也能拖進來）。</summary>
    private static bool TryGetDroppedChannelId(System.Windows.IDataObject data, out long channelId)
    {
        channelId = 0;
        var raw = data.GetDataPresent(DragFormats.ChannelId)
            ? data.GetData(DragFormats.ChannelId) as string
            : null;
        raw ??= data.GetDataPresent(DataFormats.Text) ? data.GetData(DataFormats.Text) as string : null;
        return raw is not null && long.TryParse(raw, out channelId);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // 先把正在錄的那一段收檔再讀索引：否則清單裡永遠沒有「剛剛發生的事」，
        // 而操作員從即時畫面按回放要看的正是那一段。
        if (!await ReloadForPlaybackAsync())
        {
            // 開窗期間已經有更新的載入接手（例如拖放指定頻道），讓那一次決定要播什麼。
            return;
        }

        if (_focusUtc is { } focus)
        {
            var item = _bandSegments.FirstOrDefault(
                i => i.Segment.StartUtc <= focus && EndOf(i.Segment) >= focus);
            if (item is not null)
            {
                SelectSegment(item);
                await PlayFrom(item.Segment, Math.Max(0, (focus - item.Segment.StartUtc).TotalSeconds));
            }
            else
            {
                // 從事件中心／地圖點進來的那一刻正好落在空檔：留在原位並說清楚，
                // 默默開一個全黑的播放器會讓人以為是解碼壞了。
                StatusText.Text = Localizer.T("Playback.NoRecordingHere");
            }

            return;
        }

        if (_autoPlayLatest)
        {
            await PlayLatestSegment();
        }
    }

    /// <summary>
    /// 從當日最後一段開始播。
    /// </summary>
    /// <remarks>
    /// 最後一段是「剛剛發生的事」，也就是操作員從即時畫面按回放時想看的那一段；
    /// 想看更早的再從時間軸或清單往回找。挑不到可播區段時必須出聲：空白播放器
    /// 與「解碼失敗」在畫面上長得一模一樣，不講清楚會變成查錯方向。
    /// </remarks>
    private async Task PlayLatestSegment()
    {
        if (_bandSegments.Count == 0)
        {
            LoadHint.Text = Localizer.T("Playback.NoSegmentsToday");
            return;
        }

        var last = _bandSegments[^1];
        SelectSegment(last);
        await PlayFrom(last.Segment, 0);
    }

    /// <summary>
    /// 重新載入時間軸（換頻道／換日／按「載入」）：先把正在錄的段收檔，再看索引。
    /// </summary>
    /// <remarks>
    /// 這個方法自己吞掉所有例外：它是由事件處理常式 <c>await</c> 的，
    /// 例外一漏出去就是整個程式崩掉，而「收檔失敗」根本不該有這種後果。
    /// </remarks>
    /// <returns>
    /// false＝這次載入已被更新的操作取代（收檔期間又換了台或換了日），呼叫端不要再依
    /// <see cref="_bandSegments"/> 開播或跳轉——那份資料已經不是使用者最後選的東西。
    /// </returns>
    private async Task<bool> ReloadForPlaybackAsync()
    {
        // 換台／換日／重新載入＝整個播放頭都要換人：倒轉必須先停，否則節拍器會拿著舊段的
        // 播放頭去問下一步，把新載入的清單拉回上一個頻道的時間。
        StopReverse();

        var generation = Interlocked.Increment(ref _reloadGeneration);
        try
        {
            await FinalizeRunningSegmentAsync();
            if (generation != Volatile.Read(ref _reloadGeneration))
            {
                return false;
            }

            await LoadSegments();
            if (generation != Volatile.Read(ref _reloadGeneration))
            {
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            // 這條路徑由 async void 事件處理常式 await：例外一漏出去就是整個程式結束。
            // 收檔或重畫失敗只該讓回放停在「載入失敗」，不該連視窗一起帶走；
            // 但也不能只吞掉——沒有日誌的空白畫面在現場完全無法查。
            BoundedFileLog.Append(
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "helivms-playback.log"),
                $"{DateTime.UtcNow:O} 回放載入失敗：{ex}\n",
                256 * 1024);

            if (generation == Volatile.Read(ref _reloadGeneration))
            {
                await ShowEmptyState(string.Format(Localizer.T("Playback.LoadFailed"), ex.Message));
            }

            return false;
        }
    }

    /// <summary>
    /// 要求目前選取頻道的錄影立刻收檔並等它進索引（最多 <see cref="FinalizeTimeout"/>）。
    /// </summary>
    /// <remarks>
    /// 只在看「今天」時收檔：翻看歷史時截斷正在錄的段沒有任何好處，
    /// 而連按日期會讓錄影一直被迫換段（每一段都要重連 RTSP）。
    /// </remarks>
    private async Task FinalizeRunningSegmentAsync()
    {
        if (_finalizer is null || !IsViewingToday())
        {
            return;
        }

        int? channelId = ChannelCombo.SelectedItem is ChannelInfo ch ? ch.Id : null;
        await _finalizer.FinalizeAsync(channelId, FinalizeTimeout);
    }

    /// <summary>目前選取的是否為今天（未選日期時視為今天，載入流程本來就會擋掉）。</summary>
    private bool IsViewingToday()
        => DatePick.SelectedDate is not DateTime day || day.Date == DateTime.Today;

    private async void OnChannelSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 建構子裡的 LoadChannels 也會改選取：那時視窗還沒開，不該因此收檔。
        // 程式自己換台（拖放、點次畫面放大、主視窗指定頻道）也走同一條路，但載入由呼叫端
        // await，這裡再排一次就等於把對方剛開的播放停掉。
        if (!_uiReady || _suppressSelectionReload)
        {
            return;
        }

        // 頻道下拉改的是焦點台：它不是勾選清單的替代，而是「左側時間軸看哪台」。
        // 新焦點若沒被勾到，主畫面那一路就不在回放牆上——自動補勾，其餘勾選保持不動。
        if (ChannelCombo.SelectedItem is ChannelInfo focus
            && _cameraPicks.FirstOrDefault(p => p.Id == focus.Id) is { } pick
            && !pick.IsChecked)
        {
            _suppressCameraPickReload = true;
            try
            {
                pick.IsChecked = true;
            }
            finally
            {
                _suppressCameraPickReload = false;
            }
        }

        // 操作員自己換台就把這一台記下來（下次開窗直接落在它上面）。
        SavePlaybackPreferences();
        await ReloadForPlaybackAsync();
    }

    private async void OnDateChanged(object sender, SelectionChangedEventArgs e)
    {
        // 建構子指派 DatePick.SelectedDate 時也會走到這裡：那時視窗還沒開，不該因此收檔。
        // 「回到現在」與自動接續跨日自己換日期時同理（見 OnJumpToNowClicked／ContinueToNextDayAsync）。
        if (!_uiReady || _suppressSelectionReload)
        {
            return;
        }

        await ReloadForPlaybackAsync();
    }

    private async void OnLoadClicked(object sender, RoutedEventArgs e)
    {
        await ReloadForPlaybackAsync();
    }

    /// <summary>
    /// 日期彈窗開啟時抓 Calendar 本體、掛上換月重算，並排入粗體標記（§3.4）。
    ///
    /// <para>
    /// 必須掛 CalendarOpened：彈窗內容（Popup.Child 的 Calendar）是開啟當下才建的，
    /// 掛在 OnLoaded 上時它還不存在，第一次開啟永遠抓不到本體。
    /// </para>
    /// </summary>
    private void OnCalendarOpened(object sender, EventArgs e)
    {
        if (!_dateCalendarWired
            && DatePick.Template?.FindName("PART_Popup", DatePick) is System.Windows.Controls.Primitives.Popup popup
            && popup.Child is Calendar cal)
        {
            _dateCalendarWired = true;
            _dateCalendar = cal;
            cal.DisplayDateChanged += OnCalendarDisplayDateChanged;
        }

        QueueRecordingDayMarks();
    }

    /// <summary>換月後重算粗體；排到版面之後才套用（見 <see cref="QueueRecordingDayMarks"/>）。</summary>
    private void OnCalendarDisplayDateChanged(object? sender, CalendarDateChangedEventArgs e)
        => QueueRecordingDayMarks();

    /// <summary>
    /// 把「當天有錄影」的日期標成粗體＋藍字，其餘日期重設回樣式預設（§3.4）。
    ///
    /// <para>
    /// 每一格都明確寫回兩種狀態，不能只標不取消：CalendarDayButton 是重複使用的按鈕，
    /// 只在開啟時標一次的話，上個月的粗體與藍字會跟著按鈕流到下個月（實測換月後舊值仍在）。
    /// </para>
    /// <para>
    /// 口徑與 <see cref="LoadSegments"/> 完全一致：只認 final 段、重疊式查詢、同一條
    /// 時區算法（起點就地轉 UTC 再加一天），兩者不一致就會出現「有粗體但清單是空的」
    /// 或「當天有錄影卻不粗」，比沒有粗體更容易誤導操作員。
    /// </para>
    /// <para>
    /// 字重要設在按鈕上、字色必須設在日字上，理由見 <see cref="DayText"/>：兩個屬性
    /// 雖然都叫 Foreground／FontWeight，走的卻不是同一條路。
    /// </para>
    /// </summary>
    private void ApplyRecordingDayMarks()
    {
        if (_dateCalendar is not Calendar cal)
        {
            return;
        }

        var buttons = new List<System.Windows.Controls.Primitives.CalendarDayButton>();
        CollectDayButtons(cal, buttons);
        if (buttons.Count == 0)
        {
            return;
        }

        // 日期一律取自每一格自己的 DataContext（就是它顯示的那一天），不從「1 日往前推 offset」
        // 推算格位：WPF 的月曆固定畫滿 6 週，第一列可能是上個月底的**整整一週**——實測
        // 2026-11-01 是星期日（offset 算出來 0，於是認定第 0 格是 11/01），但實際第 0 格是
        // 10/25，整份 windows 比按鈕晚了 7 天。症狀正是現場回報的「11/18、11/19 有錄影，
        // 藍色卻畫在 11/11、11/12 上」：有錄影的日子被往前推了一週，而且沒有任何錯誤訊息。
        // 按鈕自己的 DataContext 無從錯位，也不會因為 WPF 改了補格規則而再偏移。
        var cells = new List<(System.Windows.Controls.Primitives.CalendarDayButton Button, DateTime Day)>(buttons.Count);
        foreach (var button in buttons)
        {
            if (button.DataContext is DateTime day)
            {
                cells.Add((button, day));
            }
        }

        if (cells.Count == 0)
        {
            return;
        }

        var windows = new List<(DateTime StartUtc, DateTime EndUtc)>(cells.Count);
        foreach (var cell in cells)
        {
            var startUtc = TimeZoneInfo.ConvertTimeToUtc(cell.Day);
            windows.Add((startUtc, startUtc.AddDays(1)));
        }

        IReadOnlyList<bool> has;
        if (ChannelCombo.SelectedItem is ChannelInfo ch)
        {
            // 粗體前先就地對帳：使用者把整天的錄影資料夾刪掉之後，索引原本要等最多一小時的
            // 背景對帳才知道；而日曆是操作員判斷「這天有沒有錄影」的第一個畫面，讓他等就是在騙他。
            // 只涉及本月份格位對應的資料夾（一格一次 Directory.Exists），成本與標記同一等級。
            ReconcileDayFolderExistence(ch.Id, windows);
            has = _segments.HasSegmentsInWindows(ch.Id, "main", windows);
        }
        else
        {
            has = new bool[cells.Count];
        }

        for (var i = 0; i < cells.Count; i++)
        {
            var day = cells[i].Button;
            day.FontWeight = has[i] ? FontWeights.Bold : FontWeights.Normal;

            // 無錄影日用 ClearValue 而不是寫回白色：清掉本機值才會退回樣式，
            // 樣式日後改色，被寫死的格子不會跟著改。
            if (DayText(day) is { } text)
            {
                if (has[i])
                {
                    text.Foreground = s_recordedDayForeground;
                }
                else
                {
                    text.ClearValue(TextElement.ForegroundProperty);
                }
            }
        }

        ExplainEmptyMonth(has, windows);
    }

    /// <summary>
    /// 整個月都沒有藍色時，分辨「真的沒錄過」與「錄了但已被汰除」，並把後者說出來。
    /// </summary>
    /// <remarks>
    /// 現場（D: 滿檔、保留策略汰除整個歷史檔案）的日曆會從「整個月都是藍的」變成「一格都沒有」，
    /// 沒有任何解釋——操作員的第一反應是系統壞了或錄影沒在跑。索引裡的 <c>missing</c> 段數
    /// 就是「曾經錄過、現在沒了」的證據，把它說出來比讓日曆靜靜變空負責任。
    /// </remarks>
    private void ExplainEmptyMonth(IReadOnlyList<bool> has, IReadOnlyList<(DateTime StartUtc, DateTime EndUtc)> windows)
    {
        if (has.Count == 0 || has.Any(flag => flag) || ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            return;
        }

        try
        {
            var missing = _segments.CountByStatusInRange(
                ch.Id, "main", "missing", windows[0].StartUtc, windows[^1].EndUtc);
            if (missing > 0)
            {
                LoadHint.Text = string.Format(Localizer.T("Playback.RecordingsEvicted"), missing);
            }
        }
        catch (Exception)
        {
            // 統計失敗不該影響日曆；提示是加值，不是必要路徑。
        }
    }

    /// <summary>
    /// 日期格中央的日字：ContentPresenter 為字串內容內建的 TextBlock。
    ///
    /// <para>
    /// 字色只能設在這裡。<c>CalendarDayButton.Foreground</c> 是 <c>Control.ForegroundProperty</c>，
    /// 文字繼承的是 <c>TextElement.ForegroundProperty</c>，兩者是不同的 DP，而 CalendarDayButton
    /// 的模板不接這座橋：在按鈕上設 Foreground，屬性讀值會變成設的顏色、畫面卻永遠維持樣式白
    /// （探針以紅字實測，像素完全不變；設到日字上才真的變色，ClearValue 也能退回樣式白）。
    /// 字重沒有這個問題——<c>Control</c> 與 <c>TextElement</c> 的 FontWeight 是同一個 DP，
    /// 所以粗體照舊設在按鈕上（探針比墨量：粗 54 對 normal 50，確實畫出來）。
    /// </para>
    /// </summary>
    private static TextBlock? DayText(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock text)
            {
                return text;
            }

            if (DayText(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>
    /// 排到 Dispatcher 已完成版面（Loaded 優先度）再標記。
    ///
    /// <para>
    /// 彈窗的格子是開啟當下才生成的，CalendarOpened 同步執行時往往一格都還沒長出來；
    /// 而 DisplayDateChanged 會在新月份內容重填之前觸發，同步標記會對到舊月份。
    /// 排到佇列尾端後兩種情況都會對到已長完、已換月的版面，且早於 Render，畫面不會閃。
    /// </para>
    /// </summary>
    private void QueueRecordingDayMarks()
        => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => ApplyRecordingDayMarks()));

    /// <summary>走視覺樹收集全部日期格；年／月視圖的 CalendarButton 不是日期格，型別就把它們擋掉了。</summary>
    private static void CollectDayButtons(DependencyObject root, List<System.Windows.Controls.Primitives.CalendarDayButton> into)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.Primitives.CalendarDayButton day)
            {
                into.Add(day);
            }

            CollectDayButtons(child, into);
        }
    }

    /// <summary>
    /// 以目前選取的頻道／區段預先帶入遮蔽匯出視窗（§14.7 #5）。
    /// 以前這裡只能先在回放記下時間、再自己到遮蔽窗重挑一次，很容易挑錯段；
    /// 帶入選取的區段範圍後，操作員看到的與正在回放的是同一段。
    /// </summary>
    private void OnRedactFromPlaybackClicked(object sender, RoutedEventArgs e)
    {
        if (ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            StatusText.Text = Localizer.T("Playback.NeedChannel");
            return;
        }

        DateTime? fromUtc = null;
        DateTime? toUtc = null;
        // 左側已無片段清單：以正在播的那一段（或最後一次跳轉的落點）帶入遮蔽範圍。
        var redactSegment = _current ?? _selectedBand?.Segment;
        if (redactSegment is not null)
        {
            fromUtc = redactSegment.StartUtc;
            toUtc = EndOf(redactSegment);
        }

        new RedactionWindow(_store, MainWindow.ResolveDataRoot(), ch.Id, fromUtc, toUtc) { Owner = this }.ShowDialog();
    }

    /// <summary>載入既有關鍵幀索引（純 SQLite 查詢，不跑 ffprobe）。</summary>
    /// <remarks>
    /// 一天可能有上千段；逐段一次 <c>List(id)</c> 會在 UI 執行緒上做上千次來回，
    /// 故改走一趟 <see cref="SegmentKeyframeRepository.ListForSegments"/>（無索引的段自然缺席）。
    /// </remarks>
    private void LoadKeyframeCache(IReadOnlyList<SegmentItem> segs)
    {
        var ids = new long[segs.Count];
        for (var i = 0; i < segs.Count; i++)
        {
            ids[i] = segs[i].Segment.Id;
        }

        _keyframeCache = _keyframes.ListForSegments(ids);
    }

    /// <summary>
    /// 背景補建缺少的關鍵幀索引，完成後只重畫色帶。
    /// </summary>
    /// <remarks>
    /// 對每個區段跑一次 ffprobe 是百毫秒級（4 路 × 一天數十段＝數十秒），絕不能擋在
    /// <see cref="LoadSegments"/> 裡——那會讓換日／換頻道卡住整個 UI。世代編號是這裡的關鍵：
    /// 使用者連續換日時，舊的探測還在跑，回來必須自己作廢，否則會把上一天的關鍵幀畫到今天，
    /// 在帶子上看到一段根本不存在的密集刻度。探不到關鍵幀的區段刻意不寫入索引，
    /// 否則它會被 <see cref="SegmentKeyframeRepository.ListMissingIndexIds"/> 永遠當成「已建」而不再重試。
    /// </remarks>
    private void StartKeyframeIndexing(
        long channelId,
        IReadOnlyList<SegmentItem> segs,
        int generation,
        DateTime startUtc,
        DateTime endUtc)
    {
        if (segs.Count == 0)
        {
            return;
        }

        var missing = _keyframes.ListMissingIndexIds(channelId, "main", startUtc, endUtc).ToHashSet();
        var work = segs.Where(item => missing.Contains(item.Segment.Id)).ToArray();
        if (work.Length == 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            foreach (var item in work)
            {
                if (Volatile.Read(ref _keyframeGeneration) != generation)
                {
                    return;
                }

                try
                {
                    var path = item.Segment.FilePath;
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    // 探測失敗回空清單；空結果不寫入索引，下一輪才還會重試。
                    var rows = KeyframeProbe.Probe(path);
                    if (rows.Count > 0)
                    {
                        _keyframes.Replace(item.Segment.Id, rows);
                    }
                }
                catch (Exception)
                {
                    // 索引是 best-effort：資料庫忙碌或檔案被保留策略刪掉都不該讓這個背景作業
                    // 變成未觀察的例外，也不該影響其他區段繼續補建。
                }
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (Volatile.Read(ref _keyframeGeneration) != generation)
                {
                    return;
                }

                LoadKeyframeCache(segs);
                RenderBlocks();
            });
        });
    }

    /// <summary>
    /// 濾掉索引說有、磁碟上卻已經不存在的段（幽靈段），順手把它們在索引裡標成 missing。
    ///
    /// <para>
    /// 為什麼要在回放這條路上做：使用者把錄影資料刪掉之後，清單、帶子與日曆仍然照著索引顯示，
    /// 點下去才失敗。背景對帳每小時才跑一輪（見 <see cref="SegmentReconcileCoordinator"/>），
    /// 而使用者要的是「打開就看得到實情」，所以開日清單時就地驗一次——當日最多一千多段，
    /// 一次 stat 的量在毫秒級，驗過的結果寫回索引後，日曆與用量統計下一輪就自己修正。
    /// </para>
    /// </summary>
    private (IReadOnlyList<SegmentRecord> Playable, int Missing, int Unverified) ReconcileSegments(
        IReadOnlyList<SegmentRecord> rows)
    {
        try
        {
            var (playable, report) = _reconciler.VerifyExisting(rows);
            return (playable, report.MarkedMissing, report.Unverified);
        }
        catch (Exception)
        {
            // 逐檔檢查失敗（權限、磁碟忙碌）不該讓整個回放打不開；原樣顯示，
            // 寧可暫時多列一段，也不要整個視窗只剩錯誤訊息。
            return (rows, 0, 0);
        }
    }

    /// <summary>
    /// 日曆粗體前的資料夾層級對帳：把「整個 yyyyMMdd 資料夾已經不在磁碟上」的日子就地標成
    /// missing，讓同一輪重算的粗體立刻消失。
    ///
    /// <para>
    /// 與 <see cref="ReconcileSegments"/> 分開是因為成本形狀不同：這裡只看目前格位涵蓋的
    /// 資料夾（≤42 個 <c>Directory.Exists</c>），逐檔 stat 交給開日清單的那條路徑。失敗一律
    /// 靜靜放行——日曆是輔助視覺，不值得為它擋掉整個彈窗。
    /// </para>
    /// </summary>
    private void ReconcileDayFolderExistence(int channelId, IReadOnlyList<(DateTime StartUtc, DateTime EndUtc)> windows)
    {
        if (windows.Count == 0)
        {
            return;
        }

        try
        {
            var folders = _segments.ListFinalFoldersInRange(
                channelId, "main", windows[0].StartUtc, windows[^1].EndUtc);
            if (folders.Count > 0)
            {
                _reconciler.VerifyFolders(folders);
            }
        }
        catch (Exception)
        {
            // 對帳失敗（權限、磁碟忙碌）不該讓日曆標不出來；照舊顯示索引的現況。
        }
    }

    /// <summary>
    /// 預設回放來源（§30）：沒注入時，設定了遠端節點（<see cref="RemotePlaybackSettings.IsActive"/>）
    /// 就走 <see cref="RemotePlaybackSource"/>，否則本機索引。
    /// </summary>
    /// <remarks>
    /// 列段已改走非同步（<see cref="ListSourceSegments"/>），遠端來源的 HTTP 往返不會再卡住
    /// UI 執行緒；三條列段路徑（當日清單、跨段跳轉／循環、次畫面）都一起改成非同步。
    /// </remarks>
    private static IPlaybackSource CreateDefaultSource(SegmentRepository segments, SqliteStore store)
    {
        var settings = new SettingsRepository(store);
        var enabled = settings.Get(RemotePlaybackSettings.EnabledKey);
        var baseUrl = settings.Get(RemotePlaybackSettings.BaseUrlKey);
        if (RemotePlaybackSettings.IsActive(enabled, baseUrl)
            && RemotePlaybackSettings.BaseUriOf(baseUrl) is { } baseUri)
        {
            return new RemotePlaybackSource(
                baseUri,
                RemotePlaybackSettings.CacheRoot(System.IO.Path.GetTempPath()),
                settings.Get(RemotePlaybackSettings.ApiKeyKey));
        }

        return new LocalPlaybackSource(segments);
    }

    /// <summary>
    /// 列段（2-1e）：一律經 <see cref="IPlaybackSource.ListAsync"/>，再轉回視窗內部的
    /// <see cref="SegmentRecord"/>（解碼器 <c>PlaybackSession</c> 與既有純函式都吃這個型別）。
    /// </summary>
    /// <remarks>
    /// 本機來源的 SQLite 查詢與遠端來源的 HTTP 都走同一條非同步路徑；呼叫端一律 <c>await</c>，
    /// 不再用 <c>GetAwaiter().GetResult()</c> 在 UI 執行緒上等遠端列段。
    /// </remarks>
    private async Task<IReadOnlyList<SegmentRecord>> ListSourceSegments(
        int channelId, string stream, DateTime fromUtc, DateTime toUtc)
    {
        var request = new PlaybackRangeRequest(channelId, stream, fromUtc, toUtc);
        var segments = await _source.ListAsync(request, CancellationToken.None);
        return [.. segments.Select(ToSegmentRecord)];
    }

    /// <summary>
    /// 來源的段資訊 → 視窗內部的段記錄。長度未知（<c>DurationSeconds == 0</c>）時
    /// <see cref="SegmentRecord.DurationSec"/>／<c>EndUtc</c> 保持 null，讓
    /// <c>PlaybackSegmentTiming</c> 的 10 秒 fallback 與 2-1e 之前一致。
    /// </summary>
    private static SegmentRecord ToSegmentRecord(PlaybackSegmentInfo segment) => new()
    {
        Id = segment.Id,
        ChannelId = segment.ChannelId,
        Stream = segment.Stream,
        StartUtc = segment.StartUtc,
        EndUtc = segment.DurationSeconds > 0 ? segment.EndUtc : null,
        FilePath = segment.Location,
        DurationSec = segment.DurationSeconds > 0 ? segment.DurationSeconds : null,
        Status = SegmentStatus.Final,
    };

    /// <summary>視窗內部的段記錄 → 來源的段資訊（開流用；同一段在兩邊的識別必須一致）。</summary>
    private static PlaybackSegmentInfo ToSegmentInfo(SegmentRecord segment)
        => new(
            segment.Id,
            segment.ChannelId,
            segment.Stream,
            segment.StartUtc,
            segment.DurationSec is { } duration && duration > 0 ? duration : 0,
            segment.FilePath);

    /// <summary>
    /// 開流（2-1e）：一段要播之前一律經 <see cref="IPlaybackSource.OpenAsync"/>。
    /// </summary>
    /// <remarks>
    /// 解碼器（<c>PlaybackSession</c>）只吃本機檔案路徑，所以只有
    /// <see cref="PlaybackStream.LocalPath"/> 餵得進去；來源說開不了（檔案不見、索引不一致）
    /// 時照舊把原段交給 <c>PlaybackSession</c> 回報播放失敗——不在這裡把整個視窗炸掉，
    /// 與 2-1e 之前的行為一致。遠端下載是非同步的，開流期間不阻塞 UI。
    /// </remarks>
    private async Task<ValueTuple<PlaybackStream?, SegmentRecord>> OpenSourceStream(SegmentRecord segment)
    {
        var resolved = segment;
        try
        {
            var opened = await _source.OpenAsync(ToSegmentInfo(segment), CancellationToken.None);
            if (opened.LocalPath is { Length: > 0 } path
                && !string.Equals(path, segment.FilePath, StringComparison.Ordinal))
            {
                resolved = new SegmentRecord
                {
                    Id = segment.Id,
                    ChannelId = segment.ChannelId,
                    Stream = segment.Stream,
                    StartUtc = segment.StartUtc,
                    EndUtc = segment.EndUtc,
                    FilePath = path,
                    SizeBytes = segment.SizeBytes,
                    DurationSec = segment.DurationSec,
                    Format = segment.Format,
                    Status = segment.Status,
                    Sha256 = segment.Sha256,
                    Tier = segment.Tier,
                    OriginPath = segment.OriginPath,
                    FailureReason = segment.FailureReason,
                };
            }

            return (opened, resolved);
        }
        catch (Exception)
        {
            return (null, segment);
        }
    }

    /// <summary>依頻道與日期載入當日錄影片段（Final 限定）。</summary>
    private async Task LoadSegments()
    {
        var generation = Volatile.Read(ref _reloadGeneration);

        // 換日／換頻道即作廢上一輪的背景關鍵幀探測，避免它把上一天的結果畫到今天。
        var keyframeGeneration = Interlocked.Increment(ref _keyframeGeneration);
        _keyframeCache = new Dictionary<long, IReadOnlyList<SegmentKeyframe>>();

        // 播放頭屬於上一台／上一天，必須先清掉：留著它，「播放」按鈕會拿另一台的檔案續播
        // （畫面有影像、清單卻是別台），時間與進度列也停在舊值。
        ClearPlaybackHead();
        StopPlayback();
        _activeRegions = [];
        RedactOverlay.Children.Clear();
        _rangeSelection = null;
        _rangeStopUtc = null;
        _rangeStartUtc = null;

        // 搜尋命中屬於「上一輪的頻道與日期」：換頻道/換日/重新載入時清掉——
        // 留著會把 A 相機的命中畫在 B 相機的時間軸上（比沒有標記更糟）。
        _searchHits = [];
        if (ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            await ShowEmptyState(Localizer.T("Playback.NoChannel"));
            return;
        }

        if (DatePick.SelectedDate is not DateTime day)
        {
            // 日期被清空（可以手動清 DatePicker）與沒選頻道同一個下場：清單留著上一天的段，
            // 點下去播的是別天的檔案。寧可整頁空白，也不要留一份對不上的資料。
            await ShowEmptyState(Localizer.T("Playback.NoChannel"));
            return;
        }

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(day.Date);
        var endUtc = startUtc.AddDays(1);

        try
        {
            // 可播的段一律經 IPlaybackSource（2-1e）；corrupt 段不是「可播的段」，
            // 另外問索引——它們從來沒有存成檔案，任何來源轉接器都不該把它們列成可播。
            var segs = await ListSourceSegments(ch.Id, "main", startUtc, endUtc);
            if (generation != Volatile.Read(ref _reloadGeneration))
            {
                return;
            }

            var (playable, missingCount, unverifiedCount) = ReconcileSegments(segs);
            // 錄影當下失敗的段（連不上攝影機、磁碟寫入失敗）：它們不會出現在清單裡，
            // 但時間軸上的洞就是它們留下的——不講，操作員會以為是沒錄或被汰除。
            var failed = _segments.ListCorruptByRange(ch.Id, "main", startUtc, endUtc, out var indexError);
            var items = playable
                .Where(s => s.Status == SegmentStatus.Final)
                .OrderBy(s => s.StartUtc)
                .Select(s => new SegmentItem(
                    s,
                    TimeZoneInfo.ConvertTimeFromUtc(s.StartUtc, TimeZoneInfo.Local).ToString("HH:mm:ss"),
                    s.DurationSec is double d ? string.Format(Localizer.T("Playback.SecondsShort"), d.ToString("0.#")) : "-",
                    s.SizeBytes > 0 ? $"{s.SizeBytes / 1024d:0}KB" : "-"))
                .ToList();
            _bandSegments = items;

            var startEvt = TimeZoneInfo.ConvertTimeToUtc(day.Date);
            var endEvt = startEvt.AddDays(1);
            _events = new AlarmEventRepository(_store).ListByRange(ch.Id, startEvt, endEvt)
                .OrderBy(e => e.StartUtc)
                .ToList();

            ReloadEventTypeChoices();

            _dayStartUtc = startUtc;

            // 載入新的一天＝回到全日視窗：留著昨天的縮放窗看今天，帶子上會是一片沒有對到資料的空白。
            _view = HeliVMS.Storage.PlaybackTimelineScale.FullDay(startUtc);
            ReloadBookmarks(ch.Id, startUtc, endUtc);

            // 先同步載入既有索引（純 SQLite，毫秒級）讓刻度立刻出現，缺的再丟背景補建。
            LoadKeyframeCache(items);
            StartKeyframeIndexing(ch.Id, items, keyframeGeneration, startUtc, endUtc);

            await RebuildPanes();
            if (generation != Volatile.Read(ref _reloadGeneration))
            {
                return;
            }

            RenderBlocks();
            var hint = _events.Count > 0
                ? string.Format(Localizer.T("Playback.SummaryBoth"), items.Count, _events.Count)
                : string.Format(Localizer.T("Playback.SummarySegments"), items.Count);
            if (missingCount > 0)
            {
                // 說清楚是「檔案不見了」而不是「沒有錄影」：操作員看到清單變短，
                // 不講的話第一反應是系統壞了。
                hint = hint + " " + string.Format(Localizer.T("Playback.MissingSegments"), missingCount);
            }

            if (failed.Count > 0)
            {
                // 與 missing 不同：這些段從來沒有存成檔案（錄影當下就失敗了）。
                hint = hint + " " + string.Format(Localizer.T("Playback.FailedSegments"), failed.Count);
            }

            // 失敗原因放工具提示而不是提示列：原因可能上百字，塞進單行提示列會把
            // 「當日 N 段」擠出畫面。沒有失敗段時必須清掉上一輪的提示，否則換日之後
            // 工具提示還在描述前一天的失敗。
            var reasons = failed
                .Where(s => !string.IsNullOrWhiteSpace(s.FailureReason))
                .Select(s => $"{TimeZoneInfo.ConvertTimeFromUtc(s.StartUtc, TimeZoneInfo.Local):HH:mm:ss}  {s.FailureReason}")
                .ToList();
            LoadHint.ToolTip = reasons.Count > 0 ? string.Join(Environment.NewLine, reasons) : null;

            if (unverifiedCount > 0)
            {
                hint = hint + " " + Localizer.T("Playback.DiskNotReady");
            }

            if (!string.IsNullOrEmpty(indexError))
            {
                // 「索引讀不到」與「這段時間沒有錄影」在畫面上長得一樣，處理方式卻完全不同：
                // 前者要修資料庫或關掉佔用它的行程，後者只是換個時間。不講清楚，操作員會
                // 一直以為錄影沒有寫進來，而磁碟上明明有檔案。
                hint = hint + " " + string.Format(Localizer.T("Playback.IndexUnavailable"), indexError);
            }

            LoadHint.Text = hint;
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _reloadGeneration))
            {
                return;
            }

            // 讀取失敗時必須把上一輪的清單與時間軸一併清掉：只寫一行提示碼的話，操作員眼前
            // 還留著前一天的段，點下去播放器一片黑（檔案不屬於這天），而他會以為是解碼壞了。
            await ShowEmptyState(string.Format(Localizer.T("Playback.LoadFailed"), ex.Message));
        }
    }

    /// <summary>
    /// 清空清單／事件／書籤／時間軸，只留一行說明。
    /// </summary>
    /// <remarks>
    /// 沒選頻道、日期被清空、索引讀取失敗都走這裡：這三種情況畫面上都只剩提示，
    /// 但清單必須一起清掉——留著上一輪的資料等於提供一份「點得到但不屬於這天」的片段。
    /// </remarks>
    private async Task ShowEmptyState(string hint)
    {
        // 清畫面也要清播放頭：走到這裡可能是「收檔擲例外」這種還沒開始 LoadSegments 的情況，
        // 那時舊的 session 還在跑——只清清單會變成「畫面有影像、清單是空的」。
        ClearPlaybackHead();
        StopPlayback();
        _selectedBand = null;
        _bandSegments = [];
        _events = [];
        _eventTypeFilter = null;
        EventList.ItemsSource = null;
        EventTypeFilterCombo.Items.Clear();
        EventCountText.Text = string.Empty;
        _bookmarks = [];
        BookmarkList.ItemsSource = null;
        _keyframeCache = new Dictionary<long, IReadOnlyList<SegmentKeyframe>>();
        _dayStartUtc = default;
        _view = null;
        _timeline = null;
        await RebuildPanes();
        RenderBlocks();
        HideCursor();
        LoadHint.Text = hint;
        // 清單清了，上一輪的失敗原因提示也要清：留著會讓空狀態看起來「還有失敗段可看」。
        LoadHint.ToolTip = null;
    }

    /// <summary>
    /// 記住最後一次跳轉落到的片段，給遮蔽匯出入口帶時間範圍用。
    /// </summary>
    /// <remarks>
    /// 左側片段清單已改為攝影機勾選清單，沒有 SelectionChanged 事件會自動從 0 起播——
    /// 跳轉的起播秒數一律由呼叫端 <c>PlayFrom</c> 明確指定，這個方法只記落點、不開播放器。
    /// 舊寫法用 <c>_suppressSegmentAutoplay</c> 包住 <c>SegmentList.SelectedItem</c>，
    /// 就是為了壓住那條多餘的自動播放；現在那條路徑不存在了。
    /// </remarks>
    private void SelectSegment(SegmentItem item) => _selectedBand = item;

    /// <summary>
    /// 事件類型下拉（§22）：第一項「全部」，其餘是當日實際出現的類型（字母序）。
    /// </summary>
    /// <remarks>
    /// 換日後原本選的類型若當天沒有，退回「全部」——下拉停在不存在的一項會變成空白，
    /// 操作員會以為過濾壞了。選項由當日事件組出來，不列永遠不會有資料的類型。
    /// </remarks>
    private void ReloadEventTypeChoices()
    {
        var types = PlaybackEventFilter.TypeChoices(_events.Select(e => e.EventType));
        _eventTypeFilter = PlaybackEventFilter.KeepFilter(_eventTypeFilter, types);

        EventTypeFilterCombo.Items.Clear();
        EventTypeFilterCombo.Items.Add(new ComboBoxItem
        {
            Content = Localizer.T("Playback.EventTypeAll"),
            Tag = null,
        });
        foreach (var type in types)
        {
            EventTypeFilterCombo.Items.Add(new ComboBoxItem { Content = EventTypeText.Label(type), Tag = type });
        }

        var index = 0;
        for (var i = 1; i < EventTypeFilterCombo.Items.Count; i++)
        {
            if (EventTypeFilterCombo.Items[i] is ComboBoxItem item
                && _eventTypeFilter is not null
                && string.Equals(item.Tag as string, _eventTypeFilter, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        // 設定選取會觸發 OnEventTypeFilterChanged → BindEventList；清空清單時也會先觸發一次
        // （SelectedIndex 變 -1），所以最後一定綁到新的那一天。
        EventTypeFilterCombo.SelectedIndex = EventTypeFilterCombo.Items.Count > 0 ? index : -1;
    }

    private void OnEventTypeFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EventTypeFilterCombo is null)
        {
            return;
        }

        _eventTypeFilter = (EventTypeFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        BindEventList();
        // §37：時間軸的事件刻度也要跟著過濾重畫（RenderBlocks 會清掉舊刻度再畫一次）。
        RenderBlocks();
    }

    /// <summary>
    /// 把當日事件依目前選的類型過濾後綁到清單（§22）；N／P 跳事件也跟著過濾後的清單走。
    /// </summary>
    private void BindEventList()
    {
        var visible = PlaybackEventFilter.Apply(_events, _eventTypeFilter, e => e.EventType);
        var camNames = new ChannelRepository(_store).List()
            .ToDictionary(c => c.Id, c => c.Name);
        EventList.ItemsSource = visible
            .Select(e =>
            {
                var local = TimeZoneInfo.ConvertTimeFromUtc(e.StartUtc, TimeZoneInfo.Local);
                return new EventItem(
                    e.Id,
                    local.ToString("HH:mm:ss"),
                    EventTypeText.Label(e.EventType),
                    camNames.TryGetValue(e.ChannelId, out var cn) ? cn : $"ch {e.ChannelId}");
            })
            .ToList();

        EventCountText.Text = _events.Count == 0
            ? string.Empty
            : string.IsNullOrEmpty(_eventTypeFilter)
                ? string.Format(Localizer.T("Playback.EventCount"), _events.Count)
                : string.Format(Localizer.T("Playback.EventCountFiltered"), visible.Count, _events.Count);
    }

    private async void OnEventSelected(object sender, SelectionChangedEventArgs e)
    {
        if (EventList.SelectedItem is not EventItem evt)
        {
            return;
        }

        var rec = _events.FirstOrDefault(x => x.Id == evt.Id);
        if (rec is null)
        {
            return;
        }

        // 事件時刻落在哪一段，由全應用程式唯一一份規則回答（PlaybackSeekPlanner.ResolveAt，
        // 涵蓋範圍 [起點, 結束)）。舊寫法自己比對閉區間而且取先出現的那一段：事件剛好落在
        // 段尾或兩段接縫時，會落在前一段的「第 60 秒」——那裡沒有影格，點下去立刻回報
        // 「已播放完畢」，而事件其實就寫在下一段的開頭。
        var landing = HeliVMS.Shared.PlaybackSeekPlanner.ResolveAt(
            _bandSegments.Select(b => b.Segment),
            rec.StartUtc);
        var band = landing is { } hit
            ? _bandSegments.FirstOrDefault(b => ReferenceEquals(b.Segment, hit.Segment))
            : null;
        if (landing is { } found && band is not null)
        {
            // 讓左側區段清單的高亮跟著事件跳轉一起移動，否則清單停在舊選取、畫面上卻在播別段。
            SelectSegment(band);
            await PlayFrom(found.Segment, found.OffsetSeconds);
            return;
        }

        // 事件落在空檔（例如移動事件比錄影早幾秒）也要出聲：靜默不動作看起來就是點壞了。
        StatusText.Text = Localizer.T("Playback.NoRecordingHere");
    }

    /// <summary>載入某通道當日的書籤並綁定到側欄清單（§8.5 §11.4）。</summary>
    private void ReloadBookmarks(int channelId, DateTime fromUtc, DateTime toUtc)
    {
        try
        {
            _bookmarks = _bookmarkRepo.ListByRange(channelId, fromUtc, toUtc).ToList();
        }
        catch (Exception)
        {
            _bookmarks = [];
        }

        BookmarkList.ItemsSource = _bookmarks
            .Select(b => new BookmarkItem(
                b.Id,
                b.AtUtc,
                TimeZoneInfo.ConvertTimeFromUtc(b.AtUtc, TimeZoneInfo.Local).ToString("HH:mm:ss"),
                b.Note))
            .ToList();
    }

    /// <summary>
    /// 在目前播放頭加入書籤（右鍵選單或 <c>B</c>）：記下當下這一格的絕對時刻與筆記。
    /// 沒有正在播放的片段時明確回報，而不是靜默新增一個 00:00 的書籤。
    /// </summary>
    private void OnAddBookmarkClicked(object sender, RoutedEventArgs e)
    {
        if (ChannelCombo.SelectedItem is not ChannelInfo ch || _current is not SegmentRecord seg)
        {
            StatusText.Text = Localizer.T("Playback.BookmarkNoSegment");
            return;
        }

        var atUtc = seg.StartUtc.AddSeconds(_posInside);
        var note = PromptNote(Localizer.T("Playback.AddBookmark"), string.Empty);
        if (note is null)
        {
            return;
        }

        _bookmarkRepo.Add(ch.Id, atUtc, note, Environment.UserName, DateTime.UtcNow);
        ReloadBookmarks(ch.Id, _dayStartUtc, _dayStartUtc.AddDays(1));
        RenderBlocks();
        StatusText.Text = string.Format(
            Localizer.T("Playback.BookmarkAdded"),
            TimeZoneInfo.ConvertTimeFromUtc(atUtc, TimeZoneInfo.Local).ToString("HH:mm:ss"));
    }

    /// <summary>點書籤跳到其時刻（定位到所含片段並從該處起播）。</summary>
    private async void OnBookmarkSelected(object sender, SelectionChangedEventArgs e)
    {
        if (BookmarkList.SelectedItem is not BookmarkItem bm)
        {
            return;
        }

        // 與事件、時間軸點擊、續播共用同一份落點規則；書籤正好記在段尾或接縫上時，
        // 舊的閉區間寫法會落進前一段沒有影格的最後一刻（點下去只回報「已播放完畢」）。
        var landing = HeliVMS.Shared.PlaybackSeekPlanner.ResolveAt(
            _bandSegments.Select(b => b.Segment),
            bm.AtUtc);
        var band = landing is { } hit
            ? _bandSegments.FirstOrDefault(b => ReferenceEquals(b.Segment, hit.Segment))
            : null;
        if (landing is { } found && band is not null)
        {
            SelectSegment(band);
            await PlayFrom(found.Segment, found.OffsetSeconds);
        }
        else
        {
            StatusText.Text = Localizer.T("Playback.NoRecordingHere");
        }
    }

    private void OnRenameBookmarkClicked(object sender, RoutedEventArgs e)
    {
        if (BookmarkList.SelectedItem is not BookmarkItem bm || ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            return;
        }

        var note = PromptNote(Localizer.T("Playback.RenameBookmark"), bm.NoteLabel);
        if (note is null)
        {
            return;
        }

        _bookmarkRepo.UpdateNote(bm.Id, note);
        ReloadBookmarks(ch.Id, _dayStartUtc, _dayStartUtc.AddDays(1));
        RenderBlocks();
    }

    private void OnDeleteBookmarkClicked(object sender, RoutedEventArgs e)
    {
        if (BookmarkList.SelectedItem is not BookmarkItem bm || ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            return;
        }

        _bookmarkRepo.Remove(bm.Id);
        ReloadBookmarks(ch.Id, _dayStartUtc, _dayStartUtc.AddDays(1));
        RenderBlocks();
    }

    /// <summary>
    /// 單行文字輸入對話框（書籤筆記用）。以程式碼建立而非新增 XAML 視窗：
    /// 這個對話框只有「輸入一行字」一種用途，不值得多一個視窗檔與多語系棘輪。
    /// 回傳 null 表示取消。
    /// </summary>
    private string? PromptNote(string title, string initial)
    {
        var box = new TextBox { Text = initial ?? string.Empty, MinWidth = 280, Margin = new Thickness(0, 0, 0, 10) };
        var ok = new Button { Content = Localizer.T("Playback.NoteOk"), IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Localizer.T("Playback.NoteCancel"), IsCancel = true, Padding = new Thickness(14, 4, 14, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        var dialog = new Window
        {
            Title = title,
            Content = panel,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Frozen(Color.FromRgb(0x0B, 0x16, 0x22)),
            Foreground = Brushes.White,
        };
        string? result = null;
        ok.Click += (_, _) =>
        {
            result = box.Text;
            dialog.DialogResult = true;
        };
        dialog.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };

        return dialog.ShowDialog() == true ? result : null;
    }

    /// <summary>播放／暫停切換：狀態看 <see cref="_session"/>，不看按鈕上的字。</summary>
    /// <remarks>
    /// 舊寫法有兩個錯誤疊在一起：（1）開頭就用 <c>_session is null</c> 早退，而暫停與停止都會把
    /// <c>_session</c> 設成 null，所以「暫停」之後按鈕（它仍顯示「播放」、也仍可按）永遠沒反應——
    /// 整段錄影只能靠重新點一次清單才能繼續；（2）用按鈕文字判斷目前是播還是停，一旦
    /// ApplyI18n 換語言或按鈕文字被別處改寫，判斷就跟著錯。
    /// </remarks>
    private async void OnPlayPauseClicked(object sender, RoutedEventArgs e)
    {
        // 倒轉中按播放＝接管：先停掉節拍器，否則它會在下一步把畫面拉回去。
        StopReverse();

        if (_current is null)
        {
            return;
        }

        if (_session is null)
        {
            // 已暫停／已停止：從同一個播放位置續播。播到尾之後 _posInside 停在終點，
            // 直接續播會立刻再結束一次（按了像沒反應），所以到終點就從頭播。
            // 「已播完」也看 _playbackEnded：段長為 null 時位置永遠比不到終點，
            // 只靠段長判斷會讓未知長度的段播完後按播放毫無反應。
            var duration = _current.DurationSec ?? 0;
            var resumeAt = _playbackEnded || (duration > 0 && _posInside >= duration - 0.5)
                ? 0
                : _posInside;
            await PlayFrom(_current, resumeAt);
            return;
        }

        StopPlayback();
        StatusText.Text = Localizer.T("Playback.Paused");
    }

    /// <summary>
    /// 倒轉播放（QCV8001 回放引擎把「快／慢／倒／逐格」列為同一組能力，我們長年缺「倒」）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 實作是「以 250ms 節拍往回退一步」，不是把速度設成負數：解碼器只能從關鍵影格往後解，
    /// 負速度在檔案層做不到（`-vf reverse` 要整段緩衝進記憶體）。每步的落點由
    /// <see cref="HeliVMS.Shared.PlaybackReversePump"/> 決定，而它用的是方向鍵那一份落點規則——
    /// 倒轉自己再寫一份，遲早會在空隙或接縫上給出不同答案。
    /// </para>
    /// <para>
    /// 開始前先停掉正向播放：兩者在同一個播放頭上競爭只會互相蓋掉畫面。步進顯示走既有的
    /// 「起播＋<c>_pendingFramePause</c>」路徑（與逐幀同一個接縫），不新增解碼路徑。
    /// </para>
    /// </remarks>
    private void OnReverseClicked(object sender, RoutedEventArgs e)
    {
        if (_reversing)
        {
            StopReverse();
            StatusText.Text = Localizer.T("Playback.EndedStopped");
            return;
        }

        if (_current is null)
        {
            return;
        }

        StopPlayback();
        _reversing = true;
        _reverseSkippedBeats = 0;
        ReverseButton.Background = BrReverseActive;
        _reverseTimer.Start();

        // 立刻退一步：按下去就有反應，不必等第一個節拍。
        OnReverseTick();
    }

    /// <summary>倒轉的節拍：問下一步、顯示它；到當日開頭就停住。</summary>
    private async void OnReverseTick()
    {
        if (!_reversing || _current is null)
        {
            StopReverse();
            return;
        }

        if (_reverseBusy)
        {
            return;
        }

        _reverseBusy = true;
        try
        {
            var current = _current;

            // 這一版面的對時容差（一般 0.4 秒、只解關鍵影格的總覽牆 30 秒）與由它決定的等待上限：
            // 節拍閘與放棄門檻共用同一把尺，否則總覽牆上等一個 GOP 就會被當成卡住（見 WaitSeconds）。
            var tolerance = ToleranceForBudget(PaneBudget());
            var waitSeconds = HeliVMS.Shared.PlaybackReversePump.WaitSeconds(tolerance);
            var playheadUtc = current.StartUtc.AddSeconds(_posInside);

            // 上一步的首幀還沒到（_pendingFramePause 在首幀到達時才清掉）就跳過本節拍：
            // 連發 PlayFrom 只會互相打斷，畫面反而什麼都看不到。連續跳過等待上限＝放棄。
            if (HeliVMS.Shared.PlaybackReversePump.ShouldSkipBeat(previousStepArrived: !_pendingFramePause))
            {
                _reverseSkippedBeats++;
                if (HeliVMS.Shared.PlaybackReversePump.ShouldGiveUp(_reverseSkippedBeats, waitSeconds))
                {
                    StopReverse();
                    StatusText.Text = Localizer.T("Playback.ReverseStalled");
                }

                return;
            }

            // A2 決策 A（全體變慢但對齊）：母鐘退一步之後，要等每一格都顯示到落點附近才准再退一步。
            // 只等主畫面就再退一步，等於在慢的那一格還沒出第一張影格前就把它殺掉重開——那一格
            // 永遠起不來，而其他格看起來正常、日誌也乾淨（見 PlaybackReversePump.GroupArrived）。
            if (!PanesArrived(playheadUtc))
            {
                _reverseSkippedBeats++;
                if (HeliVMS.Shared.PlaybackReversePump.ShouldGiveUp(_reverseSkippedBeats, waitSeconds))
                {
                    StopReverse();
                    StatusText.Text = Localizer.T("Playback.ReverseStalled");
                }

                return;
            }

            _reverseSkippedBeats = 0;

            var day = await DaySegments(current);
            if (!_reversing || !ReferenceEquals(_current, current))
            {
                return;
            }

            if (HeliVMS.Shared.PlaybackReversePump.Next(day, playheadUtc, GetSpeed()) is not { } step)
            {
                StopReverse();
                return;
            }

            // 與逐幀同一個顯示路徑：起播到落點、首幀到達後立刻暫停。
            if (!await PlayFrom(step.Landing.Segment, step.Landing.OffsetSeconds))
            {
                return;
            }

            _pendingFramePause = true;

            if (step.ReachedStart)
            {
                // 到當日開頭就停住，**不繞回**當天最後一段（否則看起來像倒轉跳到晚上）。
                StopReverse();
                StatusText.Text = Localizer.T("Playback.ReverseAtStart");
            }
        }
        finally
        {
            _reverseBusy = false;
        }
    }

    /// <summary>
    /// 多路同步倒轉：每一格是不是都已經顯示到落點（A2 決策 A：全體變慢但對齊）。
    /// </summary>
    /// <remarks>
    /// 判準與 <see cref="GroupInstant"/> 同一份：還在等第一張影格的格（<c>StartedAtUtc</c> 非 null）
    /// 不算到了——那時 <c>PosInside</c> 只是跳轉目標，不是畫面上的時刻。落點沒有錄影、
    /// 因此沒有畫面要等的格（沒有 session）不算未到。容差由 <see cref="ToleranceForBudget"/> 給：
    /// 一般版面 0.4 秒、只解關鍵影格的總覽牆 30 秒。
    /// </remarks>
    private bool PanesArrived(DateTime target)
    {
        if (_panes.Count == 0)
        {
            return true;
        }

        var instants = new List<DateTime?>();
        foreach (var pane in _panes)
        {
            if (pane.Session is null)
            {
                continue;
            }

            instants.Add(pane.StartedAtUtc is null && pane.Current is { } segment
                ? segment.StartUtc.AddSeconds(pane.PosInside)
                : null);
        }

        return HeliVMS.Shared.PlaybackReversePump.GroupArrived(
            instants, target, ToleranceForBudget(PaneBudget()));
    }

    /// <summary>
    /// 停掉倒轉。任何會搶播放頭的操作（播放、停止、拖曳、點時間軸、換台、關窗）都要呼叫它，
    /// 否則節拍器會在操作員做別的事時繼續往回拉畫面——看起來就是「回放自己亂跳」。
    /// </summary>
    private void StopReverse()
    {
        _reverseTimer.Stop();
        ReverseButton.Background = BrReverseIdle;
        if (!_reversing)
        {
            return;
        }

        _reversing = false;
    }

    private void OnStopClicked(object sender, RoutedEventArgs e)
    {
        StopReverse();
        StopPlayback();

        // 停止後畫面刻意停在最後一格、播放頭也留著（按播放可續播），所以狀態列必須跟著改：
        // 停住不動卻還寫「播放中（1×）」，操作員會以為按鈕沒作用——現場的回報就是「停止鈕壞了」。
        StatusText.Text = Localizer.T("Playback.EndedStopped");
    }

    private void OnSpeedChanged(object sender, SelectionChangedEventArgs e)
    {
        SavePlaybackPreferences();

        if (_session is not null && !_stopping)
        {
            _session.Speed = GetSpeed();
        }

        foreach (var pane in _panes)
        {
            if (pane.Session is { } paneSession)
            {
                paneSession.Speed = GetSpeed();
            }
        }

        // 聲音跟著主畫面的速度：非 1× 停掉（不做變聲），回到 1× 由操作員再按一次。
        if (_session is null || Math.Abs(GetSpeed() - 1) > 0.001)
        {
            _ = StopAudioAsync();
        }

        UpdatePlaybackAudioIcon();
    }

    /// <summary>全視窗鍵盤快捷鍵（M17，對齊 ARCHITECTURE §8.5）：Space 播放/暫停、方向鍵±10秒、Ctrl 方向鍵±1分、Shift 方向鍵±10分、F 逐幀、E 遮蔽匯出、1–4 選路、Esc 停止。</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox
            or System.Windows.Controls.ComboBox
            or System.Windows.Controls.DatePicker
            or System.Windows.Controls.Slider)
        {
            return;
        }

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        // 方向鍵步進（§32）：預設 10 秒，可在設定中心改成 30 秒（QCV8001 對齊）；Ctrl／Shift 固定。
        var step = PlaybackSeekSteps.Resolve(new SettingsRepository(_store).Get(PlaybackSeekSteps.SettingKey));

        switch (e.Key)
        {
            case Key.Space:
                if (_current is not null)
                {
                    e.Handled = true;
                    OnPlayPauseClicked(this, new RoutedEventArgs());
                }
                break;

            case Key.Left:
                e.Handled = true;
                SeekBy(ctrl ? -PlaybackSeekSteps.CtrlSeconds : shift ? -PlaybackSeekSteps.ShiftSeconds : -step);
                break;

            case Key.Right:
                e.Handled = true;
                SeekBy(ctrl ? PlaybackSeekSteps.CtrlSeconds : shift ? PlaybackSeekSteps.ShiftSeconds : step);
                break;

            case Key.F when !ctrl && !shift:
                e.Handled = true;
                StepFrame();
                break;

            // Shift+F＝上一張：現場是一張一張比對，只能前進等於要整段重播才看得到前一張。
            case Key.F when !ctrl && shift:
                e.Handled = true;
                StepFrame(backward: true);
                break;

            // PageUp／PageDown＝上一段／下一段（跳過空檔）；↑／↓ 同一件事（現場用方向鍵盤）。
            case Key.PageUp when !ctrl:
            case Key.Up when !ctrl:
                e.Handled = true;
                StepSegment(-1);
                break;

            case Key.PageDown when !ctrl:
            case Key.Down when !ctrl:
                e.Handled = true;
                StepSegment(+1);
                break;

            // N／P＝下一個／上一個事件（現場一段一段跳事件，不必滑鼠去點清單）。
            case Key.N when !ctrl && !shift:
                e.Handled = true;
                StepEvent(+1);
                break;

            case Key.P when !ctrl && !shift:
                e.Handled = true;
                StepEvent(-1);
                break;

            // Home／End＝當天第一段／最後一段。
            case Key.Home when !ctrl:
                e.Handled = true;
                JumpToDayEdge(forward: false);
                break;

            case Key.End when !ctrl:
                e.Handled = true;
                JumpToDayEdge(forward: true);
                break;

            // +／-＝播放速度（慢動作與快轉都用得到的同一個選單）。
            case Key.OemPlus or Key.Add when !ctrl:
                e.Handled = true;
                ShiftSpeed(+1);
                break;

            case Key.OemMinus or Key.Subtract when !ctrl:
                e.Handled = true;
                ShiftSpeed(-1);
                break;

            case Key.E when !ctrl && !shift:
                e.Handled = true;
                OnRedactFromPlaybackClicked(this, new RoutedEventArgs());
                break;

            case Key.B when !ctrl && !shift:
                e.Handled = true;
                OnAddBookmarkClicked(this, new RoutedEventArgs());
                break;

            // 格面 1–4 選路（§8.5）：與滑鼠點 ChannelCombo 同一條路，改選即 LoadSegments 並重繪牆。
            // 數字鍵盤也吃：NVR 操作台多半用右側數字鍵，兩邊挑一個等於沒有這個快捷鍵。
            case Key.D1 or Key.D2 or Key.D3 or Key.D4 or Key.NumPad1 or Key.NumPad2 or Key.NumPad3 or Key.NumPad4
                when !ctrl && !shift:
                var channelIndex = e.Key <= Key.D4 ? e.Key - Key.D1 : e.Key - Key.NumPad1;
                if (channelIndex < ChannelCombo.Items.Count)
                {
                    e.Handled = true;
                    ChannelCombo.SelectedIndex = channelIndex;
                }

                break;

            case Key.Escape:
                e.Handled = true;
                // 與停止鈕同一條路：狀態列才會從「播放中」改成「已停止播放」。
                OnStopClicked(this, new RoutedEventArgs());
                break;
        }
    }

    /// <summary>
    /// 依目前位置向後／向前跳轉指定秒數；越過片段邊界時自動跨段，最後 clamp 於當日整段範圍。
    /// </summary>
    /// <remarks>
    /// 目標時刻落在兩段之間的空檔時，依行進方向落到最近的段邊界（往後＝下一段的開頭，
    /// 往前＝前一段的尾端），而不是一律跳到當日最後一段：白天錄影一中斷，按一下右方向鍵
    /// 就會從早上跳到晚上，而且真正要看的那一段被靜靜跳過。只有已經越過最後一段才停在尾端。
    /// </remarks>
    private async void SeekBy(double seconds)
    {
        if (_current is null || _bandSegments.Count == 0)
        {
            return;
        }

        var targetUtc = _current.StartUtc.AddSeconds(_posInside + seconds);

        // 落點規則是純函式（HeliVMS.Shared.PlaybackSeekPlanner），因為「空隙要落在哪一段」
        // 只能靠測試釘死，而 WPF 這邊沒有執行期測試環境；留在這裡就只能靠人眼驗證。
        var landing = HeliVMS.Shared.PlaybackSeekPlanner.Resolve(
            _bandSegments.Select(i => i.Segment),
            targetUtc,
            forward: seconds >= 0);
        if (landing is not { } hit)
        {
            return;
        }

        // 落點帶回的是索引裡的同一個實例；用它找回清單項目，左側選取才會跟著移動。
        var item = _bandSegments.FirstOrDefault(i => ReferenceEquals(i.Segment, hit.Segment));
        if (item is null)
        {
            return;
        }

        SelectSegment(item);
        await PlayFrom(hit.Segment, hit.OffsetSeconds);
    }

    /// <summary>右鍵快照（§8.5）：把目前顯示中的畫面存成 PNG。
    /// <para>
    /// 用 PNG 而非 JPEG：回放快照是事件佐證，無損才有存證價值，體積不是這裡的瓶頸。
    /// 存到與即時監看同一個 snapshots 目錄（共用清理政策），檔名帶 playback 前綴以區分來源。
    /// </para>
    /// </summary>
    private void OnSnapshotClicked(object sender, RoutedEventArgs e)
    {
        if (_bitmap is null || _current is null)
        {
            StatusText.Text = Localizer.T("Snapshot.NoFrame");
            return;
        }

        try
        {
            var dir = System.IO.Path.Combine(MainWindow.ResolveDataRoot(), "snapshots");
            Directory.CreateDirectory(dir);

            var channelId = ChannelCombo.SelectedItem is ChannelInfo ch ? ch.Id : 0;
            var stem = $"playback-ch{channelId:000}-{DateTime.Now:yyyyMMdd-HHmmss}";
            var path = System.IO.Path.Combine(dir, stem + ".png");

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(_bitmap));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }
            StatusText.Text = string.Format(Localizer.T("Snapshot.Saved"), System.IO.Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            StatusText.Text = string.Format(Localizer.T("Snapshot.SaveFailed"), ex.Message);
        }
    }

    /// <summary>
    /// 逐幀（M17）：播放中先暫停，再前進／後退約一幀（依 15fps 估約 66ms），並於首幀到達後再次暫停。
    /// </summary>
    /// <param name="backward">true＝上一張。退到段開頭之前就退到上一段的最後一格。</param>
    private async void StepFrame(bool backward = false)
    {
        if (_current is not { } current)
        {
            return;
        }

        if (_session is not null)
        {
            // 逐幀要先把播放停住；續播位置由下面這次 PlayFrom 決定，不看按鈕上是「播放」還是「暫停」。
            OnPlayPauseClicked(this, new RoutedEventArgs());
        }

        var dur = LengthOf(current);
        if (dur <= 0)
        {
            return;
        }

        // 步長＝這一格與相鄰那一格的實際間距，不是固定的 1/15 秒：名目與實際幀率不同的檔案上，
        // 固定步長會落在同一格（按了像沒反應）或一次跳過好幾格。讀不到時間戳才退回估計值。
        var frame = FrameStepSeconds(current.FilePath, _posInside, backward);

        if (backward && _posInside - frame < 0)
        {
            // 已經在這一段的第一格：退到上一段的最後一格（與前進時「跨到下一段」對稱）。
            var previous = await FindPreviousSegment(current);
            if (!ReferenceEquals(_current, current))
            {
                return;
            }

            if (previous is { } targetPrevious)
            {
                if (await PlayFrom(targetPrevious, HeliVMS.Shared.PlaybackSeekPlanner.LastFrameOf(targetPrevious)))
                {
                    _pendingFramePause = true;
                }
            }

            return;
        }

        if (!ReferenceEquals(_current, current))
        {
            return;
        }

        // 推到段長本身會落在「沒有影格」的那一瞬間：session 立刻回報播放完畢，畫面停在原處
        // （操作員看不出發生什麼事，只覺得 F 鍵沒作用）。逐幀到最後一格就該停在最後一格。
        var target = backward
            ? Math.Max(0, _posInside - frame)
            : Math.Min(_posInside + frame, HeliVMS.Shared.PlaybackSeekPlanner.LastFrameOf(_current));
        if (await PlayFrom(_current, target))
        {
            _pendingFramePause = true;
        }
    }

    /// <summary>讀不到時間戳時的逐幀步長（秒）。</summary>
    private const double DefaultFrameStepSeconds = 1.0 / 15.0;

    /// <summary>
    /// 逐幀的步長（秒）：目前位置與相鄰那一格之間的實際距離。
    /// </summary>
    /// <remarks>
    /// 固定 1/15 秒只在「檔案剛好 15fps」時等於一格；現場的相機名目 15fps 實送 12.5fps
    /// （步長 80ms，66ms 的步會落在同一格——操作員覺得 F 鍵壞了）、名目 30fps 名義但實際 13fps。
    /// 段端點（沒有相鄰格）由呼叫端處理，這裡退回估計值讓邊界邏輯維持原樣。
    /// </remarks>
    private static double FrameStepSeconds(string filePath, double position, bool backward)
    {
        var times = PlaybackSession.FrameTimes(filePath);
        if (times.Count > 1)
        {
            var index = PlaybackFrameTiming.IndexAtOrBefore(times, position);
            var neighbour = index + (backward ? -1 : 1);
            if (index >= 0 && neighbour >= 0 && neighbour < times.Count)
            {
                return Math.Max(0.001, Math.Abs(times[neighbour] - position));
            }
        }

        return DefaultFrameStepSeconds;
    }

    /// <summary>
    /// 跳到當天的第一段／最後一段（Home／End）。每次都從該段開頭播：操作員按 End 是想看
    /// 當天最後一段，不是想停在它最後一格。
    /// </summary>
    private async void JumpToDayEdge(bool forward)
    {
        if (_current is not { } current)
        {
            return;
        }

        var day = await DaySegments(current);
        if (!ReferenceEquals(_current, current))
        {
            return;
        }

        var target = forward ? day.LastOrDefault() : day.FirstOrDefault();
        if (target is null || ReferenceEquals(target, current))
        {
            StatusText.Text = forward ? Localizer.T("Playback.NoNextSegment") : Localizer.T("Playback.NoPreviousSegment");
            return;
        }

        await PlayFrom(target, 0);
    }

    /// <summary>
    /// 跳到下一個／上一個事件（N／P 與兩顆按鈕）：只移動事件清單的選取，
    /// 由 <see cref="OnEventSelected"/> 走既有的事件落點規則——不在這裡另寫一份跳轉。
    /// </summary>
    /// <param name="direction">+1＝下一個、-1＝上一個。</param>
    private void StepEvent(int direction)
    {
        // 走過濾後的清單（§22）：選了「移動」就只在下一個移動事件之間跳，不會跳到被濾掉的類型。
        var count = EventList.Items.Count;
        if (count == 0)
        {
            StatusText.Text = Localizer.T("Playback.NoEvents");
            return;
        }

        var index = EventList.SelectedIndex;
        var target = PlaybackEventNavigation.NextIndex(index, count, direction);
        if (target == index)
        {
            StatusText.Text = Localizer.T("Playback.NoMoreEvents");
            return;
        }

        EventList.SelectedIndex = target;
        EventList.ScrollIntoView(EventList.SelectedItem);
    }

    private void OnPrevEventClicked(object sender, RoutedEventArgs e) => StepEvent(-1);

    private void OnNextEventClicked(object sender, RoutedEventArgs e) => StepEvent(+1);

    /// <summary>
    /// 回到今天目前時刻：跳到今天並播到「現在」所在的那一段。
    /// </summary>
    /// <remarks>
    /// 現場問「看到一半想回到最新畫面」：原本得自己按 End、再滑到最右邊、再看是哪一段。
    /// 落點仍走全應用程式唯一一份規則（<see cref="PlaybackSeekPlanner.ResolveAt"/>）；
    /// 「現在」正好落在空檔（例如這一台是事件錄影、當下沒有事件）就照實說沒有錄影。
    /// </remarks>
    private async void OnJumpToNowClicked(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        _suppressSelectionReload = true;
        try
        {
            DatePick.SelectedDate = now.Date;
        }
        finally
        {
            _suppressSelectionReload = false;
        }

        if (!await ReloadForPlaybackAsync())
        {
            return;
        }

        var landing = HeliVMS.Shared.PlaybackSeekPlanner.ResolveAt(
            _bandSegments.Select(b => b.Segment),
            now.ToUniversalTime());
        if (landing is not { } hit)
        {
            StatusText.Text = Localizer.T("Playback.NoRecordingHere");
            return;
        }

        var band = _bandSegments.FirstOrDefault(b => ReferenceEquals(b.Segment, hit.Segment));
        if (band is not null)
        {
            SelectSegment(band);
        }

        await PlayFrom(hit.Segment, hit.OffsetSeconds);
        StatusText.Text = Localizer.T("Playback.JumpedToNow");
    }

    /// <summary>
    /// 跳上一段／下一段（跳過沒錄影的空檔；現場是一段一段核對，不是滑時間軸）。
    /// </summary>
    /// <param name="direction">-1＝上一段、+1＝下一段。</param>
    private async void StepSegment(int direction)
    {
        if (_current is not { } current)
        {
            return;
        }

        if (direction < 0)
        {
            // 不在段首時先回到本段開頭，再按一次才跳上一段：與一般播放器一致，
            // 也避免只想重看本段卻一路被帶到前一段。
            if (_posInside > SegmentRestartThresholdSeconds)
            {
                await PlayFrom(current, 0);
                StatusText.Text = Localizer.T("Playback.SegmentRestarted");
                return;
            }

            var previous = await FindPreviousSegment(current);
            if (!ReferenceEquals(_current, current))
            {
                return;
            }

            if (previous is null)
            {
                StatusText.Text = Localizer.T("Playback.NoPreviousSegment");
                return;
            }

            await PlayFrom(previous, 0);
            return;
        }

        var next = await FindNextSegment(current);
        if (!ReferenceEquals(_current, current))
        {
            return;
        }

        if (next is null)
        {
            StatusText.Text = Localizer.T("Playback.NoNextSegment");
            return;
        }

        await PlayFrom(next, 0);
    }

    /// <summary>按「上一段」時，位置超過這麼多秒就先回到本段開頭（而不是直接跳上一段）。</summary>
    private const double SegmentRestartThresholdSeconds = 1.0;

    private void OnPrevSegmentClicked(object sender, RoutedEventArgs e) => StepSegment(-1);

    private void OnNextSegmentClicked(object sender, RoutedEventArgs e) => StepSegment(+1);

    private void OnPrevFrameClicked(object sender, RoutedEventArgs e) => StepFrame(backward: true);

    private void OnNextFrameClicked(object sender, RoutedEventArgs e) => StepFrame(backward: false);

    /// <summary>多路回放：立刻把次畫面帶到主畫面的時刻（不必等容差判定）。</summary>
    private async void OnSyncNowClicked(object sender, RoutedEventArgs e)
    {
        if (_panes.Count == 0)
        {
            StatusText.Text = Localizer.T("Playback.SyncNoPanes");
            return;
        }

        await SyncPanes(force: true);
        StatusText.Text = Localizer.T("Playback.Synced");
    }

    /// <summary>
    /// 以圖搜圖（QCV8001 QCJpegSearch 對應功能）：以當前畫格或圖片檔為查詢，
    /// 掃描當日錄影找出相似時刻。
    /// </summary>
    /// <remarks>
    /// 查詢來源取當下狀態（正在播放／暫停的段與段內位置）；沒有播放頭時
    /// 搜尋視窗自動退成「從檔案」模式。搜尋範圍限當日——跳轉走
    /// <see cref="ResumePlaybackAt"/> 的落點規則，而那條規則只認當日已載入的段。
    /// </remarks>
    private void OnImageSearchClicked(object sender, RoutedEventArgs e)
    {
        if (ChannelCombo.SelectedItem is not ChannelInfo channel)
        {
            return;
        }

        var day = DatePick.SelectedDate?.Date ?? DateTime.Today;
        var window = new ImageSearchWindow(
            _segments,
            (int)channel.Id,
            channel.Name,
            day,
            _current?.FilePath,
            _posInside,
            OnImageSearchJumped,
            OnImageSearchResults)
        {
            Owner = this,
        };
        window.ShowDialog();
    }

    /// <summary>
    /// 搜尋完成：把命中標在時間軸頂端——整天分布一眼可見（單筆跳轉仍靠搜尋清單）。
    /// 標記保留到換頻道/換日（<see cref="LoadSegments"/> 清空）。
    /// </summary>
    private void OnImageSearchResults(IReadOnlyList<FrameSimilarityHit> hits)
    {
        _searchHits = hits;
        RenderSearchMarks();
        StatusText.Text = string.Format(Localizer.T("Playback.SearchMarksShown"), hits.Count);
    }

    /// <summary>時間軸頂端的搜尋命中標記（小方塊；事件標記在底端，兩層不互蓋）。</summary>
    private void RenderSearchMarks()
    {
        if (_searchHits.Count == 0 || BandCanvas.ActualWidth <= 0)
        {
            return;
        }

        const double markSize = 8;
        var view = View();
        foreach (var hit in _searchHits)
        {
            var frac = view.FractionOf(hit.OccurredAtUtc);
            if (frac < 0 || frac > 1)
            {
                continue;
            }

            var mark = new Rectangle
            {
                Width = markSize,
                Height = markSize,
                Fill = s_searchMarkFill,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                IsHitTestVisible = false, // 不干擾時間軸的點擊/拖曳選取
            };
            Canvas.SetLeft(mark, (frac * BandCanvas.ActualWidth) - (markSize / 2));
            Canvas.SetTop(mark, 1);
            BandCanvas.Children.Add(mark);
        }
    }

    /// <summary>搜尋結果的跳轉：把主視窗帶到命中時刻（搜尋視窗已在跳轉前關閉）。</summary>
    private void OnImageSearchJumped(DateTime occurredAtLocal)
    {
        // ResumePlaybackAt 吃 UTC，落點規則與時間軸點擊、事件與書籤跳轉同一份
        // （PlaybackSeekPlanner.ResolveAt）——不要在這裡自己算段與偏移。
        if (!ResumePlaybackAt(occurredAtLocal.ToUniversalTime()))
        {
            StatusText.Text = Localizer.T("Playback.ImageSearchJumpFailed");
        }
    }

    /// <summary>調整播放速度（±1 格）；已在兩端時不動，並在狀態列說明目前倍數。</summary>
    private void ShiftSpeed(int direction)
    {
        var next = Math.Clamp(SpeedCombo.SelectedIndex + direction, 0, SpeedCombo.Items.Count - 1);
        SpeedCombo.SelectedIndex = next;
        StatusText.Text = string.Format(
            Localizer.T("Playback.Playing"),
            GetSpeed().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
    }

    private double GetSpeed() => SpeedCombo.SelectedIndex switch
    {
        0 => 0.5,
        1 => 1,
        2 => 2,
        3 => 4,
        4 => 8,
        5 => 16,
        _ => 1,
    };

    private async Task<bool> PlayFrom(SegmentRecord seg, double seekSeconds)
    {
        // 上一次逐幀留下的「首幀後暫停」不能在這裡生效：在段尾按 F 會讓 session 立刻結束、
        // 根本沒有影格可以觸發那次暫停，旗標於是活到下一次正常播放——播一格就停住。
        _pendingFramePause = false;
        _playbackEnded = false;
        StopPlayback();
        _rangeStopUtc = null;
        _rangeStartUtc = null;
        _current = seg;
        _basePos = seekSeconds;
        _posInside = seekSeconds;
        _stopping = false;
        LoadRedactionRegions(seg);
        var version = ++_sessionVersion;
        SetPlayingUi();

        var dur = seg.DurationSec ?? 0;
        SeekSlider.IsEnabled = dur > 0;
        SeekSlider.Value = dur > 0 ? Math.Min(seekSeconds / dur, 1) * 10000 : 0;
        UpdateCursor(seekSeconds);

        var session = await CreateSession(seg);
        if (version != _sessionVersion)
        {
            // 開流期間操作員又換了段／換了台／按了停止：這一輪的 session 不能接上播放。
            DisposeQuietly(session);
            return false;
        }

        _session = session;
        session.FrameDecoded += (_, frame) => OnFrame(version, seg, frame);
        session.Ended += (_, args) => OnEnded(version, seg, args.Completed);
        session.PlaybackError += (_, ex) => Dispatcher.BeginInvoke(() =>
        {
            if (version != _sessionVersion)
            {
                return;
            }

            StatusText.Text = string.Format(Localizer.T("Playback.DecodeError"), ex.Message);
        });

        // 收音埠必須在 ffmpeg 啟動前寫進參數：先綁接收器、再把埠交給 session。
        ArmPlaybackAudio(session);

        _ = session.PlayAsync(seekSeconds);

        // 主畫面（焦點）時鐘就是回放牆的母鐘：一換段／一跳轉，立刻把次畫面帶到同一絕對時刻。
        // 不 await：次畫面遠端開流可能很慢，呼叫端（逐幀、區間重播）要在主畫面起播後立刻補上
        // _pendingFramePause／_rangeStopUtc，不能被次畫面同步拖到第一張影格之後才設。
        StartSync();
        _ = SyncPanes(force: true);
        return true;
    }

    /// <summary>
    /// 為這一段綁好收音的接收器與埠（只在有音訊軌的檔案上掛音訊輸出）。
    /// </summary>
    /// <remarks>
    /// 回放聲音與即時監看共用同一份參數（解碼行程的第二個輸出）：不佔新連線、
    /// 也不與 stdout 的 rawvideo 混流。是否顯示喇叭圖示等 <c>SourceHasAudio</c>
    /// 探測回來才知道（舊錄影可能沒有音訊軌）。
    /// </remarks>
    private void ArmPlaybackAudio(PlaybackSession session)
    {
        _audioReceiver?.Dispose();
        _audioReceiver = new AudioStreamReceiver(
            WaveOutPlayer.ProbeSampleRate() ?? AudioStreamReceiver.DefaultSampleRate);
        session.AudioPort = _audioReceiver.Port;
        session.AudioSampleRate = _audioReceiver.SampleRate;
    }

    /// <summary>
    /// 開始／停止播這一段的聲音（回放主畫面右下角的喇叭）。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 與即時監看同一套行為：預設白色（沒在播），點擊變藍開始播；非 1× 速度不播——變速需要
    /// ffmpeg 的 <c>atempo</c> 才不會變成怪聲，播出「快轉的抖音」比安靜更糟。暫停與停止由
    /// <see cref="StopPlayback"/> 收掉，續播時 <see cref="PlayFrom"/> 會照新的位置重新對齊。
    /// </para>
    /// <para>
    /// 圖示只在「這一段確實有音訊軌」時出現（探測結果）；舊錄影與當初沒開音訊的攝影機
    /// 沒有聲音可播，圖示不顯示比「按了沒反應」好。
    /// </para>
    /// </remarks>
    private async void OnPlaybackAudioClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        await TogglePlaybackAudioAsync();
    }

    /// <summary>依探測結果與播放狀態重畫回放主畫面的喇叭圖示。</summary>
    /// <remarks>
    /// <see cref="PlaybackSession.SourceHasAudio"/> 在背景解碼執行緒上回來，這裡從每一幀的路徑
    /// 呼叫（那時圖示才第一次知道該不該出現）；用上一次的狀態擋住重複寫入，避免每幀都動 UI。
    /// </remarks>
    private void UpdatePlaybackAudioIcon()
    {
        var hasAudio = _session?.SourceHasAudio == true && _audioReceiver is not null;
        var playing = _audio?.IsPlaying == true;
        var state = (Visible: hasAudio, Playing: playing);
        if (state == _lastPlaybackAudioIcon)
        {
            return;
        }

        _lastPlaybackAudioIcon = state;
        if (!hasAudio)
        {
            PlayerAudioIcon.Visibility = Visibility.Collapsed;
            return;
        }

        PlayerAudioIcon.Visibility = Visibility.Visible;
        if (playing)
        {
            PlayerAudioIcon.Text = "\uE767";
            PlayerAudioIcon.Foreground = s_playbackAudioActive;
            PlayerAudioIcon.ToolTip = Localizer.T("Main.AudioPlayingTip");
            return;
        }

        PlayerAudioIcon.Text = "\uE767";
        PlayerAudioIcon.Foreground = Brushes.White;
        PlayerAudioIcon.ToolTip = Localizer.T("Main.AudioListenTip");
    }

    /// <summary>喇叭圖示上一次的狀態（避免每幀都重寫 UI 屬性）。</summary>
    private (bool Visible, bool Playing) _lastPlaybackAudioIcon = (false, false);

    /// <summary>切換回放的聲音；失敗（沒有音訊裝置）寫在狀態列。</summary>
    private async Task TogglePlaybackAudioAsync()
    {
        if (_session?.SourceHasAudio != true || _audioReceiver is null)
        {
            return;
        }

        _audio ??= new AudioOutput();
        if (_audio.IsPlaying)
        {
            await _audio.StopAsync();
            UpdatePlaybackAudioIcon();
            return;
        }

        // 非 1× 播聲音需要 atempo 才不失真（會變成怪聲）。操作員點喇叭要的是「聽」：
        // 自動切回 1× 並從目前位置重新起播——速度一變，原本的音訊窗口就跟畫面時間對不上，
        // 不重播的話聲音會比畫面快或慢，而且越差越多。
        if (Math.Abs(GetSpeed() - 1) > 0.001)
        {
            SpeedCombo.SelectedIndex = 1;
            if (_current is not null)
            {
                if (!await PlayFrom(_current, _posInside))
                {
                    return;
                }
            }
        }

        if (!await _audio.StartAsync(_audioReceiver))
        {
            StatusText.Text = _audio.LastError == "no-audio-device"
                ? Localizer.T("Main.AudioNoDevice")
                : Localizer.T("Main.AudioUnavailable");
        }

        UpdatePlaybackAudioIcon();
    }

    /// <summary>停止回放的聲音；沒有開過播放管線時什麼都不做。</summary>
    private Task StopAudioAsync()
    {
        _audioReceiver?.Stop();
        return _audio?.StopAsync() ?? Task.CompletedTask;
    }

    /// <summary>主畫面待畫的最新影格（§36：高倍速時只畫最新的一張，不再把每張都排進 Dispatcher）。</summary>
    private sealed record PendingMainFrame(long Version, SegmentRecord Seg, VideoFrame Frame);

    private readonly LatestFrameMailbox<PendingMainFrame> _mainFrameMailbox = new();

    private void OnFrame(long version, SegmentRecord seg, VideoFrame frame)
    {
        // 解碼執行緒：只放進信箱；真的有排到 UI 繪製才 BeginInvoke（沒排過才排）。
        if (_mainFrameMailbox.Post(new PendingMainFrame(version, seg, frame)))
        {
            Dispatcher.BeginInvoke(DrainMainFrames);
        }
    }

    /// <summary>UI 執行緒：每次只畫手上最新的那一張，畫完若期間又來了新影格就再排一次（§36）。</summary>
    private void DrainMainFrames()
    {
        while (_mainFrameMailbox.Take() is { } pending)
        {
            RenderMainFrame(pending);
        }

        if (_mainFrameMailbox.Complete())
        {
            Dispatcher.BeginInvoke(DrainMainFrames);
        }
    }

    private void RenderMainFrame(PendingMainFrame pending)
    {
        var (version, seg, frame) = pending;
        {
            if (version != _sessionVersion || _stopping)
            {
                return;
            }

            EnsureBitmap(frame);
            if (_bitmap is null)
            {
                return;
            }

            _bitmap.WritePixels(
                new Int32Rect(0, 0, frame.Width, frame.Height),
                frame.Pixels,
                frame.Width * 3,
                0);

            _posInside = _basePos + frame.PtsMs / 1000.0;
            // 主畫面到這一刻才算「畫面上有影格」；多路對時從現在起可以拿它當群組時刻的一員。
            _renderedVersion = version;
            ShowPlayheadTime(seg);

            // 狀態列的文字（「播放中（1×）」）在播放期間不變：每張影格都 string.Format＋重寫
            // TextBlock 只是白做工（每秒 25 次字串配置＋排版）。文字有變才寫（§35）；
            // 比的是 TextBlock 目前的字，不是自記的快取——暫停／停止改過狀態列之後才不會被誤判成沒變。
            // §39：4× 以上是高倍速（§36 只畫最新影格、中間會跳格），狀態列要講清楚，免得操作員
            // 以為畫面少幾張是故障。金鑰字面寫死（不是三元式組字串）——WpfI18nContractTests 會掃
            // Localizer.T("…") 的字面金鑰。
            var speed = GetSpeed();
            var playingText = speed >= 4
                ? string.Format(Localizer.T("Playback.PlayingFast"), speed.ToString("0.##"))
                : string.Format(Localizer.T("Playback.Playing"), speed.ToString("0.##"));
            if (!string.Equals(playingText, StatusText.Text, StringComparison.Ordinal))
            {
                StatusText.Text = playingText;
            }

            // 探測結果（這段有沒有音訊軌）在解碼執行緒上回來；第一次有影格時圖示才確定該不該出現。
            UpdatePlaybackAudioIcon();
            if (!_seeking && (seg.DurationSec ?? 0) > 0)
            {
                SeekSlider.Value = Math.Min(_posInside / (seg.DurationSec ?? 1), 1) * 10000;
            }

            // 拖曳中播放頭由使用者控制；這裡若跟著解碼位置跑，游標會在手指底下被拉走。
            if (!_scrubbing)
            {
                UpdateCursor(_posInside);
            }

            // 重播所選區間（§8.5）：播放頭一越過區間盡頭就停，不要繼續播到操作員沒選的畫面。
            if (_rangeStopUtc is { } rangeStop && seg.StartUtc.AddSeconds(_posInside) >= rangeStop)
            {
                _rangeStopUtc = null;
                _rangeStartUtc = null;
                StopPlayback();
                StatusText.Text = Localizer.T("Playback.RangeEnded");
                return;
            }

            if (_pendingFramePause)
            {
                _pendingFramePause = false;
                StopPlayback();
                StatusText.Text = Localizer.T("Playback.Paused");
            }
        }
    }

    private void OnEnded(long version, SegmentRecord seg, bool completed)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            if (version != _sessionVersion)
            {
                return;
            }

            var finished = _session;
            _session = null;

            // 只有「真的播到檔尾」才算播完；解碼失敗要留在原位置，按播放是重試而不是從頭。
            _playbackEnded = completed;

            // 播完的 session 不會再被 StopPlayback 收掉（它只處理「正在播」的那一個），
            // 不在此處釋放就每段漏一個 CTS／行程控制代碼；長期連續回放會慢慢累積。
            DisposeQuietly(finished);

            // 重播所選區間（§8.5）跨段時要接著播下一段：錄影一段一個檔，選了 10:00–10:30
            // 而這個設定只切出 5 分鐘一段的話，舊行為會在 10:05 停住並回報「區間播畢」——
            // 操作員只看到選好的區間少了大半。上界仍以原本的絕對時刻為準。
            if (completed && _rangeStopUtc is { } rangeStopUtc)
            {
                var nextInRange = await FindNextSegment(seg);
                if (version != _sessionVersion)
                {
                    return;
                }

                if (nextInRange is not null && nextInRange.StartUtc < rangeStopUtc)
                {
                    if (!await PlayFrom(nextInRange, 0))
                    {
                        return;
                    }

                    // PlayFrom 會清掉播放上界（它屬於上一次操作），這裡補回來；
                    // 少了這行，區間重播會一路播到當日最後一段。
                    _rangeStopUtc = rangeStopUtc;
                    return;
                }

                // 區間內沒有下一段＝這次重播播完了。不能掉進下面的「自動續播」：
                // 那會播出選取範圍外的一段（第一格就撞上上界再停住），畫面上閃過一段
                // 與選取無關的影片，接著卻說「區間播畢」——看起來像選錯了段。
                _rangeStopUtc = null;
                _rangeStartUtc = null;
                StopSync();
                StopAllPanes();
                SetIdleUi();
                ShowPlayheadTime(seg);
                StatusText.Text = Localizer.T("Playback.RangeEnded");
                return;
            }

            // 循環（現場要一直看重播的那一段）：播完回到本次播放的起點重來。
            // 擺在「區間重播」與「自動續播」之前——勾了循環就是「不要往下走」，
            // 順序顛倒會變成播完直接跳到下一段，操作員永遠看不到第二輪。
            if (completed && LoopCheck.IsChecked == true)
            {
                var loopFrom = await LoopRestartPoint(seg);
                if (version != _sessionVersion)
                {
                    return;
                }

                if (loopFrom is { } restart)
                {
                    if (!await PlayFrom(restart.Segment, restart.OffsetSeconds))
                    {
                        return;
                    }

                    StatusText.Text = Localizer.T("Playback.LoopRestarted");
                    return;
                }
            }

            if (completed && AutoAdvanceCheck.IsChecked == true)
            {
                var next = await FindNextSegment(seg);
                if (version != _sessionVersion)
                {
                    return;
                }

                if (next is not null)
                {
                    _posInside = 0;
                    await PlayFrom(next, 0);
                    return;
                }

                // 當天播完：自動接隔天（最多往前找幾天）。跨夜事故的回看就是這樣一段接一段，
                // 少了這條操作員得自己記住「昨天看到 23:59，換日期、找最後一段」再手動續播。
                if (await ContinueToNextDayAsync(seg))
                {
                    return;
                }
            }

            StopSync();
            StopAllPanes();
            SetIdleUi();
            ShowPlayheadTime(seg);
            StatusText.Text = completed
                ? (AutoAdvanceCheck.IsChecked == true ? Localizer.T("Playback.EndedNoNext") : Localizer.T("Playback.EndedStopped"))
                : Localizer.T("Playback.PlayFailed");
        });
    }

    private async Task<SegmentRecord?> FindNextSegment(SegmentRecord current)
    {
        var day = await DaySegments(current);
        return day
            .Where(s => s.StartUtc > current.StartUtc)
            .FirstOrDefault();
    }

    /// <summary>自動續播往後找幾天的第一段（跨夜事故不會超過這個範圍；避免整庫掃描）。</summary>
    private const int MaxCrossDayLookaheadDays = 7;

    /// <summary>
    /// 當天播完時接著播隔天的第一段（<see cref="MaxCrossDayLookaheadDays"/> 天內）。
    /// </summary>
    /// <returns>真的跳到隔天並開播時回 true。</returns>
    /// <remarks>
    /// 換日是**非同步漏斗**（先收檔再載入索引）：直接 <c>PlayFrom</c> 會在索引還沒載入時開播，
    /// 兩秒後被那次載入的 <c>StopPlayback</c> 停掉——現場看到的是「跳到隔天了，但畫面停住」。
    /// 所以這裡先設定日期（並抑制 SelectedDate 事件造成第二次載入），等
    /// <see cref="ReloadForPlaybackAsync"/> 完成才開播。
    /// </remarks>
    private async Task<bool> ContinueToNextDayAsync(SegmentRecord lastOfDay)
    {
        var day = lastOfDay.StartUtc.ToLocalTime().Date;
        for (var ahead = 1; ahead <= MaxCrossDayLookaheadDays; ahead++)
        {
            var candidate = day.AddDays(ahead);
            var first = (await SegmentsForDay(candidate, lastOfDay.Stream)).FirstOrDefault();
            if (first is null)
            {
                continue;
            }

            _suppressSelectionReload = true;
            try
            {
                DatePick.SelectedDate = candidate;
            }
            finally
            {
                _suppressSelectionReload = false;
            }

            if (!await ReloadForPlaybackAsync())
            {
                // 期間操作員自己換了台／換了日：讓新的那次操作主導，不要再搶著開播。
                return false;
            }

            await PlayFrom(first, 0);
            StatusText.Text = string.Format(
                Localizer.T("Playback.ContinuedNextDay"),
                candidate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }

        return false;
    }

    /// <summary>上一段：時間上早於 <paramref name="current"/> 的最近一段（沒有就 null）。</summary>
    private async Task<SegmentRecord?> FindPreviousSegment(SegmentRecord current)
    {
        var day = await DaySegments(current);
        return day
            .Where(s => s.StartUtc < current.StartUtc)
            .OrderByDescending(s => s.StartUtc)
            .FirstOrDefault();
    }

    /// <summary>
    /// 循環要回到哪裡：有選取區間就回區間起點所在的那一段（與「重播選取範圍」同一份落點規則），
    /// 否則回到剛播完那一段的開頭。
    /// </summary>
    /// <remarks>
    /// 用 <see cref="PlaybackSeekPlanner.Resolve"/> 而不是自己找「第一段」：區間起點可能落在
    /// 缺口或剛好落在段尾，自己寫一份閉區間比對就會挑到別段（AGENTS 已記錄過這個坑）。
    /// </remarks>
    private async Task<PlaybackSeekPlanner.Landing?> LoopRestartPoint(SegmentRecord finished)
    {
        if (_rangeStartUtc is { } rangeStart && _rangeStopUtc is not null)
        {
            // forward: true＝起點落在空檔時往後找下一段（與「重播選取範圍」的起點規則一致）。
            var cursor = PlaybackSeekPlanner.Resolve(await DaySegments(finished), rangeStart, forward: true);
            if (cursor is { } start)
            {
                return start;
            }
        }

        return new PlaybackSeekPlanner.Landing(finished, 0);
    }

    /// <summary>
    /// 這一天可播放的段落（依時間排序、幽靈段已剔除）。跨段跳轉與循環起點共用同一份查詢：
    /// 各自重查一次遲早會漂移（一邊含 missing、一邊不含，就會出現「跳過去一片黑」）。
    /// </summary>
    /// <remarks>
    /// 跳轉前一定要驗：跳到一段幽靈段等於整個跳轉靜靜失敗（ffmpeg 打不開就結束），
    /// 使用者只看到「按了沒反應」。
    /// </remarks>
    private async Task<IReadOnlyList<SegmentRecord>> DaySegments(SegmentRecord reference)
        => await SegmentsForDay(reference.StartUtc.ToLocalTime().Date, reference.Stream);

    /// <summary>某一天（地方時）的某路可播放段（已對帳、只留 final、依時間排序）。</summary>
    private async Task<IReadOnlyList<SegmentRecord>> SegmentsForDay(DateTime localDay, string stream)
    {
        if (ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            return [];
        }

        var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(localDay.Date);
        try
        {
            var (playable, _, _) = ReconcileSegments(
                await ListSourceSegments(ch.Id, stream, dayStartUtc, dayStartUtc.AddDays(1)));
            return [.. playable.Where(s => s.Status == SegmentStatus.Final).OrderBy(s => s.StartUtc)];
        }
        catch
        {
            return [];
        }
    }

    private void EnsureBitmap(VideoFrame frame)
    {
        if (_bitmap is not null && _lastWidth == frame.Width && _lastHeight == frame.Height)
        {
            return;
        }

        _lastWidth = frame.Width;
        _lastHeight = frame.Height;
        _bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr24, null);
        PlayerImage.Source = _bitmap;
        EmptyHint.Visibility = Visibility.Collapsed;
        ApplyPlayerFrameGeometry();
    }

    /// <summary>中央區域尺寸變動時，重算播放框的比例與置中位置。</summary>
    private void OnPlayerAreaSizeChanged(object sender, SizeChangedEventArgs e) => ApplyPlayerFrameGeometry();

    /// <summary>收合／展開左側清單（§8.5「可收合側欄」）：9／16 分割時那 200px 讓給牆，
    /// 每一格都會明顯變大——這是操作員唯一能為「格子太小」做的調整。
    /// <para>
    /// 收合後主動重算一次牆：SizeChanged 要等排版回合才到，不重算會有一格寬度用舊值的殘影。
    /// </para>
    /// </summary>
    private void OnSidebarToggleClicked(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        SideColumn.Width = _sidebarCollapsed ? new GridLength(0) : new GridLength(200);
        SidePanel.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarToggleButton.Content = Localizer.T(_sidebarCollapsed ? "Playback.SidebarShow" : "Playback.SidebarHide");
        ApplyPlayerFrameGeometry();
    }

    /// <summary>
    /// 讓播放框貼合來源畫面比例並置中（沿用即時監看同一套 <see cref="MonitorGrid.Fit"/>）。
    /// </summary>
    /// <remarks>
    /// 原本播放框固定撐滿整個中央區域，來源比例與框不同時就在框內留黑邊。
    /// 改成框本身依畫面比例縮放後，藍框會緊貼影像、外圈留白一致；
    /// 尚未解碼出畫面前先以區域比例計算（等於填滿，維持原本的提示畫面）。
    /// </remarks>
    private void ApplyPlayerFrameGeometry()
    {
        if (PlayerArea is null || PlayerFrame is null)
        {
            return;
        }

        var w = PlayerArea.ActualWidth;
        var h = PlayerArea.ActualHeight;
        var cells = 1 + _panes.Count;

        // 牆容量（§8.5 多路）：能同時播的路數＝分割數與頻道數取小，直接寫在分割選單旁，
        // 選了 16 卻只有 4 台時一眼看得出來差在哪，不必猜是不是壞了。
        var requested = SplitCount();
        var effective = PlaybackWallCapacity.Effective(requested, ChannelCombo.Items.Count);
        WallCapacityText.Text = string.Format(Localizer.T("Playback.WallCapacity"), effective, requested);
        AutomationProperties.SetName(WallCapacityText, $"WALL:{effective}:{requested}");

        // 這個格數的每格預算（縮到多寬、更新率上限、是否總覽模式）。沒有這行，「牆很頓」是
        // 無法回答的：36 格以上是**設計上**只解關鍵影格的總覽牆（每 2–20 秒換一張），
        // 而畫面上沒有任何字說明，操作員只會回報「卡頓」。預算表本身在 PlaybackWallBudget。
        var budget = PlaybackWallBudget.For(cells, HardwareDecodeEnabled());
        WallBudgetText.Text = budget.KeyframesOnly
            ? Localizer.T("Playback.WallOverviewMode")
            : string.Format(
                Localizer.T("Playback.WallBudget"),
                budget.DisplayWidth <= 0 ? Localizer.T("Playback.WallBudgetNative") : $"{budget.DisplayWidth}px",
                budget.MaxFramesPerSecond <= 0
                    ? Localizer.T("Playback.WallBudgetUnlimited")
                    : $"{budget.MaxFramesPerSecond:0.#} fps");

        // 多格時主畫面格也要提示可點擊放大（焦點台沒有次畫面格）；單格不留提示避免誤導。
        PlayerFrame.ToolTip = cells > 1 ? Localizer.T("Playback.PaneTip") : null;

        if (cells <= 1)
        {
            // 單格：框緊貼來源畫面比例並置中（沿用即時監看同一套 Fit）。
            var aspect = _lastWidth > 0 && _lastHeight > 0
                ? (double)_lastWidth / _lastHeight
                : w > 0 && h > 0 ? w / h : 16.0 / 9.0;

            var fit = MonitorGrid.Fit(1, w, h, aspect);
            if (fit.Width > 0 && fit.Height > 0)
            {
                PlayerFrame.Width = fit.Width;
                PlayerFrame.Height = fit.Height;
                Canvas.SetLeft(PlayerFrame, (w - fit.Width) / 2);
                Canvas.SetTop(PlayerFrame, (h - fit.Height) / 2);
            }
            else
            {
                PlayerFrame.Width = double.NaN;
                PlayerFrame.Height = double.NaN;
            }
        }
        else
        {
            // 多格：主畫面＋次畫面共用一個 16:9 網格，全部鎖同一播放頭跨機比對。
            var fit = MonitorGrid.Fit(cells, w, h);
            var left0 = (w - fit.Width) / 2;
            var top0 = (h - fit.Height) / 2;
            var cols = Math.Max(1, fit.Columns);
            var cw = fit.Width / cols;
            var ch = fit.Height / Math.Max(1, fit.Rows);

            void Place(FrameworkElement element, int index)
            {
                var row = index / cols;
                var col = index % cols;
                element.Width = Math.Max(1, cw - 2);
                element.Height = Math.Max(1, ch - 2);
                Canvas.SetLeft(element, left0 + col * cw + 1);
                Canvas.SetTop(element, top0 + row * ch + 1);
            }

            Place(PlayerFrame, 0);
            for (var i = 0; i < _panes.Count; i++)
            {
                Place(_panes[i].Frame, i + 1);
            }
        }

        LayoutRedactionOverlay();
    }

    /// <summary>
    /// 載入目前片段時窗內的已登錄遮蔽區域（M279，§14.7 #5）：與匯出共用「頻道＋時間窗」語意
    /// （<see cref="RedactionRepository.QueryByTime"/>），只差在查詢用整段範圍、回放沿用整段。
    /// 查詢失敗不應中斷回放，故查詢例外一律視為無區域。
    /// </summary>
    private void LoadRedactionRegions(SegmentRecord seg)
    {
        _activeRegions = [];
        if (ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            return;
        }

        try
        {
            var end = EndOf(seg);
            _activeRegions = _redactions.QueryByTime((int)ch.Id, seg.StartUtc, end);
        }
        catch (Exception)
        {
            _activeRegions = [];
        }

        LayoutRedactionOverlay();
    }

    /// <summary>
    /// 在播放畫面上以半透明色框標示已登錄的遮蔽區域（M279，§14.7 #5）：原始畫面仍可見，
    /// 供操作員預覽匯出時會遮住哪裡（實心＝紅、模糊＝黃）。投影用
    /// <see cref="RedactionOverlay.Project"/>，與解碼畫面尺寸及目前顯示框尺寸同步。
    /// </summary>
    private void LayoutRedactionOverlay()
    {
        RedactOverlay.Children.Clear();
        if (RedactionOverlayCheck.IsChecked != true || _activeRegions.Count == 0)
        {
            return;
        }

        var targetWidth = PlayerFrame.ActualWidth;
        var targetHeight = PlayerFrame.ActualHeight;
        if (_lastWidth <= 0 || _lastHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
        {
            return;
        }

        RedactOverlay.Width = targetWidth;
        RedactOverlay.Height = targetHeight;

        foreach (var box in RedactionOverlay.Project(_activeRegions, _lastWidth, _lastHeight, targetWidth, targetHeight))
        {
            var rect = new Rectangle
            {
                Width = box.Width,
                Height = box.Height,
                StrokeThickness = 2,
                Stroke = box.Filled ? s_redactFilledStroke : s_redactBlurStroke,
                Fill = box.Filled ? s_redactFilledFill : s_redactBlurFill,
                ToolTip = box.Filled
                    ? Localizer.T("Playback.RedactionFilled")
                    : Localizer.T("Playback.RedactionBlurred"),
            };
            Canvas.SetLeft(rect, box.X);
            Canvas.SetTop(rect, box.Y);
            RedactOverlay.Children.Add(rect);
        }
    }

    private void OnRedactionOverlayToggled(object sender, RoutedEventArgs e) => LayoutRedactionOverlay();

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// 丟掉目前的播放頭（片段與段內位置），讓「播放」沒有東西可續播。
    /// </summary>
    /// <remarks>
    /// 換頻道／換日時一定要呼叫：<see cref="StopPlayback"/> 刻意保留 <c>_current</c> 是為了
    /// 「暫停後原處續播」，但那個片段屬於上一台。留著它，畫面上是 B 台的清單、按播放卻播出
    /// A 台的檔案——比黑畫面更難查，因為看起來一切正常。
    /// </remarks>
    private void ClearPlaybackHead()
    {
        _current = null;
        _basePos = 0;
        _posInside = 0;
        _rangeStopUtc = null;
        _rangeStartUtc = null;
        _playbackEnded = false;

        // 上一台的最後一格不能留在畫面上：快照會把它存成這一台的檔案（證據指向錯的攝影機），
        // 而「清單是 B 台、畫面是 A 台」看起來一切正常。寧可先顯示空白提示。
        _bitmap = null;
        _lastWidth = 0;
        _lastHeight = 0;
        PlayerImage.Source = null;
        EmptyHint.Visibility = Visibility.Visible;

        SeekSlider.Value = 0;
        SeekSlider.IsEnabled = false;
        ShowPlayheadTime();
    }

    private void StopPlayback()
    {
        _stopping = true;
        _rangeStopUtc = null;
        _rangeStartUtc = null;
        var session = _session;
        _session = null;
        _sessionVersion++;
        session?.Stop();
        DisposeQuietly(session);
        StopSync();
        StopAllPanes();

        // 影片停住聲音也要停：留著會變成「畫面靜止但有人在說話」，聽起來像另一段錄影在播。
        // 停止是丟到執行緒池完成的；圖示在它返回後重畫（此時 _session 已清空）。
        _ = StopAudioAsync();
        UpdatePlaybackAudioIcon();

        SetIdleUi();
    }

    /// <summary>當日時間軸帶尺寸改變時重新繪製。</summary>
    private void OnBandSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RenderBlocks();
        UpdateCursor(_posInside);
    }

    /// <summary>
    /// 繪製主時間列刻度（§8.5「主時間列：刻度」、§3.4「時間刻度依縮放層級切換」）：
    /// 刻度階梯與刻度位置全由 <see cref="HeliVMS.Storage.PlaybackTimelineScale.Ticks"/> 決定，
    /// 這裡只負責把算好的刻度畫上 canvas。
    /// </summary>
    private void RenderRuler()
    {
        RulerCanvas.Children.Clear();
        var view = _view;
        var width = RulerCanvas.ActualWidth;
        if (view is null || width <= 0)
        {
            return;
        }

        foreach (var tick in HeliVMS.Storage.PlaybackTimelineScale.Ticks(view, TimeZoneInfo.Local))
        {
            var x = view.FractionOf(tick.Utc) * width;
            var line = new Rectangle
            {
                Width = 1,
                Height = tick.IsMajor ? 6 : 3,
                Fill = s_rulerTick,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(line, x);
            Canvas.SetTop(line, Math.Max(0, RulerCanvas.ActualHeight - line.Height));
            RulerCanvas.Children.Add(line);

            if (!tick.IsMajor || tick.Label.Length == 0)
            {
                continue;
            }

            var label = new TextBlock
            {
                Text = tick.Label,
                FontSize = 10,
                Foreground = s_rulerText,
                IsHitTestVisible = false,
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, x - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, 0);
            RulerCanvas.Children.Add(label);
        }
    }

    /// <summary>
    /// 通道色帶列（§8.5「色帶按通道橫向排列，多路同時比對一目了然」）：回放牆每一格
    /// （主＋次）在帶子上方各佔一排，畫該通道當日在檢視窗內的錄影涵蓋；焦點台那排再疊事件刻度。
    /// 多路比對時「哪台哪一段沒錄」不用逐格 solo 就看得出來。高度隨牆的格數變化（Auto 行）。
    /// </summary>
    private void RenderChannelBands()
    {
        ChannelBandsCanvas.Children.Clear();
        if (_dayStartUtc == default)
        {
            ChannelBandsCanvas.Height = 0;
            return;
        }

        var rows = new List<(ChannelInfo Channel, IReadOnlyList<SegmentRecord> Segments, bool IsFocus)>();
        if (ChannelCombo.SelectedItem is ChannelInfo focus)
        {
            rows.Add((focus, _bandSegments.Select(i => i.Segment).ToList(), true));
        }

        foreach (var pane in _panes)
        {
            rows.Add((pane.Channel, pane.Segments, false));
        }

        var pitch = ChannelBandStripHeight + ChannelBandStripGap;
        ChannelBandsCanvas.Height = Math.Max(0, rows.Count * pitch - ChannelBandStripGap);
        var width = ChannelBandsCanvas.ActualWidth;
        if (rows.Count == 0 || width <= 0)
        {
            return;
        }

        var view = View();
        for (var i = 0; i < rows.Count; i++)
        {
            var top = i * pitch;
            var backdrop = new Rectangle
            {
                Width = width,
                Height = ChannelBandStripHeight,
                Fill = s_bandEmptyFill,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(backdrop, 0);
            Canvas.SetTop(backdrop, top);
            ChannelBandsCanvas.Children.Add(backdrop);

            var brush = ChannelBrush(rows[i].Channel.Id);
            foreach (var seg in rows[i].Segments)
            {
                var end = EndOf(seg);
                var left = view.FractionOf(seg.StartUtc);
                var right = view.FractionOf(end);
                if (right <= 0 || left >= 1)
                {
                    continue;
                }

                var clippedLeft = Math.Max(0, left);
                var clippedRight = Math.Min(1, right);
                var rect = new Rectangle
                {
                    Width = Math.Max(1, (clippedRight - clippedLeft) * width),
                    Height = ChannelBandStripHeight,
                    Fill = brush,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(rect, clippedLeft * width);
                Canvas.SetTop(rect, top);
                ChannelBandsCanvas.Children.Add(rect);
            }

            // 事件刻度只畫焦點台那排：事件清單本來就只載焦點頻道（LoadSegments），其他排畫了會是空的。
            if (!rows[i].IsFocus)
            {
                continue;
            }

            foreach (var evt in _events)
            {
                var frac = view.FractionOf(evt.StartUtc);
                if (frac < 0 || frac > 1)
                {
                    continue;
                }

                // 依事件類別分色（QCV8001 的 timeline 用 colorMap；我們原本清一色白）：
                // 取證時是「沿著時間軸掃」，一個白點要點進清單才知道是警報還是離線。
                var tick = new Rectangle
                {
                    Width = 1,
                    Height = ChannelBandStripHeight,
                    Fill = s_eventTypeBrushes[HeliVMS.Shared.TimelineEventPalette.For(evt.EventType)],
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(tick, frac * width);
                Canvas.SetTop(tick, top);
                ChannelBandsCanvas.Children.Add(tick);
            }

            // 書籤刻度（QCV8001 的 timeline 有 bookmark 標記）：操作員自己標的「這裡要注意」，
            // 只出現在清單裡的話，之後就只能靠清單逐筆點——看不到自己標過哪裡、也沒得沿著時間軸掃。
            // 與事件同一排（_bookmarks 只載焦點頻道的書籤），但顏色與寬度不同以免混淆。
            foreach (var bookmark in _bookmarks)
            {
                var frac = view.FractionOf(bookmark.AtUtc);
                if (frac < 0 || frac > 1)
                {
                    continue;
                }

                var mark = new Rectangle
                {
                    Width = 2,
                    Height = ChannelBandStripHeight,
                    Fill = s_bookmarkMarkFill,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(mark, frac * width);
                Canvas.SetTop(mark, top);
                ChannelBandsCanvas.Children.Add(mark);
            }
        }
    }

    /// <summary>色帶列寬度跟窗走：視窗縮放後要照新寬度重畫，否則色條會停在舊寬度或整段縮在左邊。</summary>
    private void OnChannelBandsSizeChanged(object sender, SizeChangedEventArgs e) => RenderChannelBands();

    /// <summary>
    /// 繪製時間軸：主時間列刻度＋當日色帶（M84／§8.5）——依 PlaybackTimeline L0 的 fractions
    /// 畫每段藍色區塊＋事件標記＋覆蓋率標籤，全部映射到目前的檢視窗。
    /// </summary>
    private void RenderBlocks()
    {
        // 刻度畫在色帶上方的獨立 canvas，與資料有無無關：空資料的日子也要看得見時間刻度。
        RenderRuler();
        SyncZoomSlider();
        RenderChannelBands();

        for (var i = BandCanvas.Children.Count - 1; i >= 0; i--)
        {
            var child = BandCanvas.Children[i];
            if (!ReferenceEquals(child, _cursor) && !ReferenceEquals(child, _cursorCap))
            {
                BandCanvas.Children.RemoveAt(i);
            }
        }

        var width = BandCanvas.ActualWidth;
        var height = BandCanvas.ActualHeight;

        // 先鋪一層「無錄影」灰底（§8.5 驗收：無錄影區間色帶灰顯示），再疊上真正有錄影的藍色區塊，
        // 操作員一眼就能分辨哪裡有錄、哪裡是空的；整天完全沒有錄影時也要整條灰，
        // 否則帶子會是空的、看不出是「這天沒錄」還是「還沒載入」。
        if (width > 0 && height > 0)
        {
            var backdrop = new Rectangle
            {
                Width = width,
                Height = height,
                Fill = s_bandEmptyFill,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(backdrop, 0);
            Canvas.SetTop(backdrop, 0);
            BandCanvas.Children.Add(backdrop);
        }

        // 書籤標記獨立於錄影區塊：就算這天沒有錄影/事件，標過的書籤也要看得見。
        RenderBookmarks();

        // 選擇區間窗最後畫（要疊在色塊與書籤之上），縮放/換日後也跟著新檢視窗對齊。
        RenderSelectionWindow();

        var hasData = _bandSegments.Count > 0 || _events.Count > 0;
        if (!hasData)
        {
            CoverageText.Text = string.Empty;
            _timeline = null;
            return;
        }

        var dayStart = DayStartUtc();
        _timeline = PlaybackTimelineBuilder.Build(
            _bandSegments.Select(i => i.Segment).ToArray(),
            _events,
            dayStart);

        // 區塊只佔上面的區塊列，下面留給事件標記；帶子加高（48）後兩列才不會互相重疊。
        // Bar 是對全日窗的比例，先轉回時刻再映射到檢視窗：縮放後窗外的區塊整塊跳過，
        // 壓到邊邊的只畫露出來的那一截，否則區塊會伸出帶子或整條錯位。
        if (width > 0)
        {
            var fill = (Brush)new SolidColorBrush(Color.FromRgb(0x2A, 0x7F, 0xC9)).GetAsFrozen();
            var barHeight = Math.Max(6, height - BandBarTop - BandMarkerSize - BandMarkerMargin * 2);
            var view = View();
            foreach (var bar in _timeline.Bars)
            {
                var leftUtc = _timeline.DayUtc.AddSeconds(bar.LeftFraction * PlaybackTimeline.DaySeconds);
                var rightUtc = leftUtc.AddSeconds(bar.WidthFraction * PlaybackTimeline.DaySeconds);
                var left = view.FractionOf(leftUtc);
                var right = view.FractionOf(rightUtc);
                if (right <= 0 || left >= 1)
                {
                    continue;
                }

                var clippedLeft = Math.Max(0, left);
                var clippedRight = Math.Min(1, right);
                var rect = new Rectangle
                {
                    Width = Math.Max(2, (clippedRight - clippedLeft) * width),
                    Height = barHeight,
                    Fill = fill,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(rect, clippedLeft * width);
                Canvas.SetTop(rect, BandBarTop);
                BandCanvas.Children.Add(rect);
            }

            RenderKeyframeTicks(barHeight);
        }

        var coveragePct = (int)Math.Round((1 - _timeline.GapFraction) * 100);
        CoverageText.Text = string.Format(Localizer.T("Playback.Coverage"), coveragePct, _timeline.GapCount);
        AutomationProperties.SetName(CoverageText, $"COV:{coveragePct}:{_timeline.GapCount}:{_timeline.Bars.Count}");

        RenderMarkers();

        // 以圖搜圖的命中標在頂端（事件在底端，兩層不互蓋）；每輪重繪重畫——
        // 上面的清理迴圈會把非游標的 children 全部移除，不重畫就會在縮放/換日後消失。
        RenderSearchMarks();
    }

    /// <summary>
    /// 在色帶上疊一層關鍵幀刻度（§3.4「播放頭為關鍵幀吸附」的視覺依據）。
    /// </summary>
    /// <remarks>
    /// 只在檢視窗細到「平均關鍵幀間隔 ≥ <see cref="KeyframeTickMinPx"/> 像素」時才畫：
    /// 全日窗下單一區段可能有上百個關鍵幀，全畫會把藍色區塊糊成一條深色帶，
    /// 操作員反而看不出哪裡有錄影——刻度是輔助，搶過錄影色塊就本末倒置。
    /// </remarks>
    private void RenderKeyframeTicks(double bandHeight)
    {
        var width = BandCanvas.ActualWidth;
        if (width <= 0 || _keyframeCache.Count == 0)
        {
            return;
        }

        var view = View();
        var tickHeight = Math.Max(3, bandHeight - 2);

        foreach (var item in _bandSegments)
        {
            if (!_keyframeCache.TryGetValue(item.Segment.Id, out var keys) || keys.Count < 2)
            {
                continue;
            }

            // 密度判斷抽到 Storage 的純函式（PlaybackKeyframeDensityTests 有行為測試）：
            // 太密的區段整段不畫，免得把錄影色塊糊掉。
            if (!PlaybackKeyframeDensity.ShouldDraw(keys, view.Span.TotalSeconds, width, KeyframeTickMinPx))
            {
                continue;
            }

            var startUtc = item.Segment.StartUtc;
            foreach (var key in keys)
            {
                var frac = view.FractionOf(startUtc.AddSeconds(key.TimeSec));
                if (frac < 0 || frac > 1)
                {
                    continue;
                }

                var tick = new Rectangle
                {
                    Width = 1,
                    Height = tickHeight,
                    Fill = s_keyframeTick,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(tick, frac * width);
                Canvas.SetTop(tick, BandBarTop);
                BandCanvas.Children.Add(tick);
            }
        }
    }

    /// <summary>時間軸帶當日零時（UTC）。</summary>
    /// <remarks>
    /// 一律以 DatePicker 選的那一天為準，不看第一段從幾點開始：錄影是連續的，跨午夜的
    /// 那一段（例：23:55–00:05）會同時屬於前後兩天，用它推算「這一天」會整整差一天，
    /// 時間軸建構於是把當天其餘的段全部裁掉，帶子上只剩那一小段。
    /// </remarks>
    private DateTime DayStartUtc()
    {
        if (_dayStartUtc != default)
        {
            return _dayStartUtc;
        }

        var day = DatePick.SelectedDate?.Date ?? DateTime.Today;
        return TimeZoneInfo.ConvertTimeToUtc(day);
    }

    /// <summary>目前檢視窗；未載入日時退回全日窗（色帶、游標、點擊換算共用同一條路徑）。</summary>
    private HeliVMS.Storage.TimelineViewWindow View()
        => _view ?? HeliVMS.Storage.PlaybackTimelineScale.FullDay(
            _dayStartUtc == default ? DayStartUtc() : _dayStartUtc);

    /// <summary>在時間軸帶上畫當日書籤（橙色點，滑過顯示筆記）。</summary>
    private void RenderBookmarks()
    {
        var width = BandCanvas.ActualWidth;
        if (width <= 0 || _bookmarks.Count == 0)
        {
            return;
        }

        var brush = (Brush)new SolidColorBrush(Color.FromRgb(0xE5, 0x8A, 0x3C)).GetAsFrozen();
        var view = View();
        foreach (var b in _bookmarks)
        {
            var frac = view.FractionOf(b.AtUtc);
            if (frac < 0 || frac > 1)
            {
                continue;
            }

            var dot = new Ellipse
            {
                Width = BandMarkerSize,
                Height = BandMarkerSize,
                Fill = brush,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                IsHitTestVisible = false,
                ToolTip = b.Note,
            };
            Canvas.SetLeft(dot, frac * width - BandMarkerSize / 2);
            Canvas.SetTop(dot, Math.Max(0, BandCanvas.ActualHeight - BandMarkerSize - BandMarkerMargin));
            BandCanvas.Children.Add(dot);
        }
    }

    /// <summary>繪製當日事件標記（M84）：以 PlaybackTimeline.Markers 的 XFraction 定位；點擊帶上對應時刻即跳播（OnBandClicked）。</summary>
    private void RenderMarkers()
    {
        var markers = _timeline?.Markers;
        if (markers is null || markers.Count == 0 || BandCanvas.ActualWidth <= 0)
        {
            return;
        }

        var view = View();
        foreach (var marker in markers)
        {
            // §37：時間軸事件刻度也依事件類型過濾（§22 只過濾清單）——選了「移動」之後，
            // 刻度上不該還有一堆別的顏色；清掉過濾就全部回來。
            if (!PlaybackEventFilter.Matches(_eventTypeFilter, marker.Kind))
            {
                continue;
            }

            var frac = view.FractionOf(marker.Utc);
            if (frac < 0 || frac > 1)
            {
                continue;
            }

            var rec = _events.FirstOrDefault(e => e.Id == marker.EventId);
            var dot = new Ellipse
            {
                Width = BandMarkerSize,
                Height = BandMarkerSize,
                Fill = MarkerBrush(marker.Kind),
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                IsHitTestVisible = true,
                ToolTip = string.Format(
                    Localizer.T("Playback.MarkerTip"),
                    TimeZoneInfo.ConvertTimeFromUtc(marker.Utc, TimeZoneInfo.Local).ToString("HH:mm:ss"),
                    marker.Kind,
                    rec?.Detail),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            Canvas.SetLeft(dot, marker.XFraction * BandCanvas.ActualWidth - BandMarkerSize / 2);
            Canvas.SetTop(dot, Math.Max(0, BandCanvas.ActualHeight - BandMarkerSize - BandMarkerMargin));
            BandCanvas.Children.Add(dot);
        }
    }

    private static Brush MarkerBrush(string eventType) => eventType switch
    {
        "ai_person" => (Brush)new SolidColorBrush(Color.FromRgb(0xE5, 0x53, 0x3C)).GetAsFrozen(),
        "ai_vehicle" => (Brush)new SolidColorBrush(Color.FromRgb(0x3C, 0xA0, 0xE5)).GetAsFrozen(),
        "motion" => (Brush)new SolidColorBrush(Color.FromRgb(0xE5, 0xC8, 0x3C)).GetAsFrozen(),
        "offline" => (Brush)new SolidColorBrush(Color.FromRgb(0x9A, 0xA7, 0xB5)).GetAsFrozen(),
        _ => (Brush)new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x7A)).GetAsFrozen(),
    };

    /// <summary>
    /// 時間軸帶按下：開始拖曳，先只把播放頭搬到指標位置（<see cref="PreviewBandAt"/>），
    /// 不啟動任何解碼。真正跳轉留到放開滑鼠的 <see cref="OnBandClicked"/>。
    /// 拖曳途中逐格啟動 ffmpeg 會讓手感變成一片卡頓，而且每動一格就多開一個行程。
    /// </summary>
    private void OnBandScrubStart(object sender, MouseButtonEventArgs e)
    {
        // 拖曳時間軸＝操作員要自己定位；倒轉的節拍器必須讓開（否則它會在下一步把畫面拉回去）。
        StopReverse();

        if (BandCanvas.ActualWidth <= 0 || _bandSegments.Count == 0)
        {
            return;
        }

        // 起止手柄（§8.5「拖拽起止手柄」）：抓著選擇窗任一側只要調那一側，不必整個重畫。
        // 放在 Shift 判定之前：手柄是眼前看得到的東西，抓住它就是調它，不該還要按住 Shift。
        if (_rangeSelection is { } existing)
        {
            var grabX = e.GetPosition(BandCanvas).X;
            var view = View();
            var edge = PlaybackRangeHandle.HitEdge(
                grabX,
                view.FractionOf(existing.StartUtc) * BandCanvas.ActualWidth,
                view.FractionOf(existing.EndUtc) * BandCanvas.ActualWidth,
                RangeHandlePx);
            if (edge != 0)
            {
                _selecting = true;
                _rangeResizeEdge = edge;
                _scrubbing = false;
                if (sender is UIElement handleElement)
                {
                    handleElement.CaptureMouse();
                }

                return;
            }
        }

        // Shift+拖曳＝選取區間（§8.5「拖拽選取範圍」）；一般拖曳仍是拖曳預覽（scrub），兩者互斥。
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            _selecting = true;
            _rangeResizeEdge = 0;
            _scrubbing = false;
            if (sender is UIElement selectElement)
            {
                selectElement.CaptureMouse();
            }

            var x = Math.Clamp(e.GetPosition(BandCanvas).X, 0, BandCanvas.ActualWidth);
            _selectAnchorUtc = View().TimeAtFraction(x / BandCanvas.ActualWidth);
            _rangeSelection = null;
            return;
        }

        _rangeResizeEdge = 0;
        _scrubbing = true;
        if (sender is UIElement element)
        {
            element.CaptureMouse();
        }

        PreviewBandAt(e.GetPosition(BandCanvas).X);
    }

    private void OnBandMouseMove(object sender, MouseEventArgs e)
    {
        if (_selecting)
        {
            if (_rangeResizeEdge != 0)
            {
                ResizeRangeSelection(e.GetPosition(BandCanvas).X);
            }
            else
            {
                UpdateRangeSelection(e.GetPosition(BandCanvas).X);
            }

            return;
        }

        if (_scrubbing)
        {
            PreviewBandAt(e.GetPosition(BandCanvas).X);
        }
    }

    /// <summary>
    /// 放開滑鼠（或單純點擊）才真正跳轉：定位到該時刻所在片段並從該處播放。
    /// 落在無錄影區間（灰底）時只回報「此時段無錄影」，不再像以前那樣默默跳到最後一段——
    /// 那會讓操作員以為點到的地方有錄影（§8.5 驗收：無錄影區間點擊要有明確回饋）。
    /// </summary>
    private async void OnBandClicked(object sender, MouseButtonEventArgs e)
    {
        // 時間軸點擊＝自己選時間；倒轉讓開（拖曳那條路在 OnBandScrubStart 已經停過，
        // 這一條涵蓋「沒有拖曳的直接點擊」）。
        StopReverse();
        _scrubbing = false;
        if (sender is UIElement element && element.IsMouseCaptured)
        {
            element.ReleaseMouseCapture();
        }

        // Shift 拖曳選取途中放開：定案選擇、不要順便跳轉——選完再用右鍵選單重播/匯出。
        if (_selecting)
        {
            _selecting = false;
            _rangeResizeEdge = 0;
            if (BandCanvas.ActualWidth <= 0 || _rangeSelection is not { } range
                || (range.EndUtc - range.StartUtc).TotalSeconds < 1)
            {
                // 幾個像素的「拖曳」其實是點擊：清掉零寬區間，免得選單上重播/匯出都點不動。
                _rangeSelection = null;
            }

            RenderSelectionWindow();
            return;
        }

        if (BandCanvas.ActualWidth <= 0)
        {
            return;
        }

        if (_bandSegments.Count == 0)
        {
            // 整天都沒有錄影：整條帶子都是灰的，任何位置都算無錄影，給明確回饋而不是沒反應。
            StatusText.Text = Localizer.T("Playback.NoRecordingHere");
            ShowPlayheadTime();
            return;
        }

        var frac = Math.Max(0, Math.Min(1, e.GetPosition(BandCanvas).X / BandCanvas.ActualWidth));
        var targetUtc = View().TimeAtFraction(frac);

        // 「點這一刻」的落點規則與方向鍵共用同一份純函式：接縫歸後一段、段尾那一瞬間算空檔、
        // 空檔就說沒錄影。自己再寫一份閉區間迴圈，點在接縫上會落進前一段的第 60 秒（沒有影格），
        // 立刻回報「已播放結束」——後面明明還有整段錄影。
        var landing = HeliVMS.Shared.PlaybackSeekPlanner.ResolveAt(
            _bandSegments.Select(i => i.Segment),
            targetUtc);
        var item = landing is { } hit
            ? _bandSegments.FirstOrDefault(i => ReferenceEquals(i.Segment, hit.Segment))
            : null;
        if (landing is not { } found || item is null)
        {
            StatusText.Text = Localizer.T("Playback.NoRecordingHere");
            ShowPlayheadTime();
            return;
        }

        SelectSegment(item);
        await PlayFrom(found.Segment, found.OffsetSeconds);
    }

    /// <summary>拖曳中的選擇窗：每像素都在動，只重畫覆蓋層本身，不重畫整條帶子。</summary>
    private void UpdateRangeSelection(double x)
    {
        var frac = Math.Clamp(x / BandCanvas.ActualWidth, 0, 1);
        var utc = View().TimeAtFraction(frac);
        _rangeSelection = _selectAnchorUtc <= utc ? (_selectAnchorUtc, utc) : (utc, _selectAnchorUtc);
        RenderSelectionWindow();
    }

    /// <summary>拖曳起止手柄：只動被抓的那一側，另一側固定不動（計算見 <see cref="PlaybackRangeHandle.Drag"/>，
    /// 含跨過對側時交換兩端與手柄身分）。</summary>
    private void ResizeRangeSelection(double x)
    {
        if (_rangeSelection is not { } range)
        {
            return;
        }

        var frac = Math.Clamp(x / BandCanvas.ActualWidth, 0, 1);
        var utc = View().TimeAtFraction(frac);
        var (start, end, edge) = PlaybackRangeHandle.Drag(
            range.StartUtc, range.EndUtc, utc, _rangeResizeEdge);
        _rangeResizeEdge = edge;
        _rangeSelection = (start, end);
        RenderSelectionWindow();
    }

    /// <summary>畫選擇區間窗（§8.5）：半透明藍底＋描邊＋左右起止手柄，跟著檢視窗縮放對齊；無選擇時只清上一層。</summary>
    private void RenderSelectionWindow()
    {
        if (_selectionRect is { } old && BandCanvas.Children.Contains(old))
        {
            BandCanvas.Children.Remove(old);
        }

        _selectionRect = null;
        if (_rangeSelection is not { } range)
        {
            return;
        }

        var width = BandCanvas.ActualWidth;
        var height = BandCanvas.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var view = View();
        var left = view.FractionOf(range.StartUtc);
        var right = view.FractionOf(range.EndUtc);
        if (right <= 0 || left >= 1)
        {
            return;
        }

        var clippedLeft = Math.Max(0, left);
        var clippedRight = Math.Min(1, right);
        var windowWidth = Math.Max(2, (clippedRight - clippedLeft) * width);

        // 整組（底＋兩條手柄）裝在一個 Canvas 裡：換掉時一起換，不會留下上一次的手柄。
        var container = new Canvas { Width = windowWidth, Height = height, IsHitTestVisible = false };
        container.Children.Add(new Rectangle
        {
            Width = windowWidth,
            Height = height,
            Fill = s_selectionFill,
            Stroke = s_selectionStroke,
            StrokeThickness = 1,
        });

        // 起止手柄：兩端各一條亮色豎條，讓「這裡抓得動」看得出來。
        const double GripWidth = 3;
        foreach (var gripAt in new[] { 0d, Math.Max(0, windowWidth - GripWidth) })
        {
            var grip = new Rectangle
            {
                Width = GripWidth,
                Height = height,
                Fill = s_selectionStroke,
            };
            Canvas.SetLeft(grip, gripAt);
            container.Children.Add(grip);
        }

        Canvas.SetLeft(container, clippedLeft * width);
        Canvas.SetTop(container, 0);
        BandCanvas.Children.Add(container);
        _selectionRect = container;
    }

    /// <summary>右鍵選單「重播所選區間」（§8.5「立即可重播此段」）：從區間起點播、越過盡頭自動停。</summary>
    private async void OnReplayRangeClicked(object sender, RoutedEventArgs e)
    {
        if (_rangeSelection is not { } range)
        {
            return;
        }

        // 重播要從「與範圍相交的第一段」開播，不是「涵蓋範圍起點的那一段」：起點可以正好停在
        // 空檔（選 10:00–10:30，10:05 才再有錄影——舊寫法整個拒播，後面明明有 25 分鐘），或
        // 停在前一段的結束那一瞬間（閉區間把它算在前一段的「第 60 秒」，那裡沒有影格，開播
        // 立刻回報播放完成）。相交判斷用半開區間，接縫自然歸屬後一段。
        var first = _bandSegments
            .Select(i => i.Segment)
            .Where(s => s.StartUtc < range.EndUtc
                     && HeliVMS.Shared.PlaybackSegmentTiming.EndOf(s) > range.StartUtc)
            .OrderBy(s => s.StartUtc)
            .FirstOrDefault();
        if (first is null)
        {
            StatusText.Text = Localizer.T("Playback.NoRecordingHere");
            return;
        }

        var item = _bandSegments.First(i => ReferenceEquals(i.Segment, first));
        SelectSegment(item);

        // 起點落在某段內時從那個偏移開播；夾到最後一格，避免萬分之一落在「沒有影格」的段尾。
        if (await PlayFrom(
            first,
            Math.Min(
                Math.Max(0, (range.StartUtc - first.StartUtc).TotalSeconds),
                HeliVMS.Shared.PlaybackSeekPlanner.LastFrameOf(first))))
        {
            // 上界與起點都記下來：循環要回到「這次播放的起點」而不是段開頭（見 LoopRestartPoint）。
            _rangeStopUtc = range.EndUtc;
            _rangeStartUtc = range.StartUtc;
        }
    }

    /// <summary>右鍵選單「匯出所選區間」（§8.5「立即可匯出此段」）：開匯出精靈並預填精確起止。</summary>
    private void OnExportRangeClicked(object sender, RoutedEventArgs e)
    {
        if (_rangeSelection is not { } range || ChannelCombo.SelectedItem is not ChannelInfo ch)
        {
            return;
        }

        new ExportWindow(_store, MainWindow.ResolveDataRoot(), ch.Id, range.StartUtc, range.EndUtc) { Owner = this }.ShowDialog();
    }

    private void OnClearRangeClicked(object sender, RoutedEventArgs e)
    {
        _rangeSelection = null;
        RenderSelectionWindow();
    }

    /// <summary>拖曳中即時把播放頭移到指標位置並顯示該時刻；只搬畫面，不碰解碼（見 <see cref="OnBandScrubStart"/>）。</summary>
    private void PreviewBandAt(double x)
    {
        var width = BandCanvas.ActualWidth;
        if (width <= 0 || _bandSegments.Count == 0)
        {
            return;
        }

        var frac = Math.Max(0, Math.Min(1, x / width));
        PlaceCursor(frac * width);

        TimeText.Text = TimeZoneInfo
            .ConvertTimeFromUtc(View().TimeAtFraction(frac), TimeZoneInfo.Local)
            .ToString("HH:mm:ss");
    }

    /// <summary>
    /// 滑鼠離開時間軸：把被 <see cref="PreviewBandAt"/> 蓋掉的讀數還原成播放頭。
    /// 少了這一步，暫停時讀數會永遠停在滑鼠最後掠過的那一刻——看起來像播放頭真的在那裡。
    /// </summary>
    private void OnBandMouseLeave(object sender, MouseEventArgs e) => ShowPlayheadTime();

    /// <summary>
    /// 滾輪無級縮放（§8.5「縮放中心跟隨滑鼠游標」、§3.4「支援滑鼠滾輪縮放」）：
    /// 錨點＝游標所在的畫面位置，對應時刻在縮放前後留在原地。
    /// 只換檢視窗、不重查資料庫：當日資料已經在手，10 秒窗用同一批 segments 就畫得出來。
    /// </summary>
    private void OnBandMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_view is null || BandCanvas.ActualWidth <= 0 || e.Delta == 0)
        {
            return;
        }

        var anchor = Math.Clamp(e.GetPosition(BandCanvas).X / BandCanvas.ActualWidth, 0, 1);
        _view = HeliVMS.Storage.PlaybackTimelineScale.Zoom(
            _view,
            _dayStartUtc,
            _dayStartUtc.AddDays(1),
            anchor,
            e.Delta / 120.0);
        RenderBlocks();
        UpdateCursor(_posInside);
        e.Handled = true;
    }

    /// <summary>滑桿重新輸入期間不回應 ValueChanged，避免「設定值→事件→再設定值」的回授圈。</summary>
    private bool _syncingZoomSlider;

    /// <summary>把目前檢視窗同步到縮放滑桿；經 RenderBlocks 單一漏斗呼叫，滾輪與載入日切換後滑桿位置都會跟上。</summary>
    private void SyncZoomSlider()
    {
        _syncingZoomSlider = true;
        try
        {
            ZoomSlider.Value = PlaybackTimelineScale.SliderValueFromSpan(View().Span);
        }
        finally
        {
            _syncingZoomSlider = false;
        }
    }

    /// <summary>
    /// 縮放滑桿（§8.5 主時間列）：拖曳改窗寬，錨在目前檢視窗中心——滑桿是粗調、
    /// 滾輪才是跟游標的細調。窗夾回當日範圍後照一般縮放重畫刻度與色塊。
    /// </summary>
    private void OnZoomSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingZoomSlider || _view is null || _dayStartUtc == default)
        {
            return;
        }

        var spanSeconds = PlaybackTimelineScale.SpanSecondsFromSliderValue(e.NewValue);
        var dayEnd = _dayStartUtc.AddDays(1);
        var center = _view.StartUtc + _view.Span / 2;
        var startUtc = center.AddSeconds(-spanSeconds / 2);
        if (startUtc < _dayStartUtc)
        {
            startUtc = _dayStartUtc;
        }

        var endUtc = startUtc.AddSeconds(spanSeconds);
        if (endUtc > dayEnd)
        {
            endUtc = dayEnd;
            startUtc = endUtc.AddSeconds(-spanSeconds);
        }

        _view = new HeliVMS.Storage.TimelineViewWindow(startUtc, endUtc);
        RenderBlocks();
    }

    private void OnSeekDragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) => _seeking = true;

    private async void OnSeekDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _seeking = false;
        if (_current is null)
        {
            return;
        }

        var dur = _current.DurationSec ?? 0;
        if (dur <= 0)
        {
            return;
        }

        var offset = Math.Max(0, Math.Min(1, SeekSlider.Value / 10000)) * dur;

        // 拖到最右邊＝段長本身，而段尾那一瞬間沒有影格（ffmpeg -ss <段長> 什麼都不產生）：
        // 直接開播會立刻回報「已播放完畢」、畫面停在上一格，看起來像拖到底就壞掉。
        await PlayFrom(
            _current,
            Math.Min(offset, HeliVMS.Shared.PlaybackSeekPlanner.LastFrameOf(_current)));
    }

    /// <summary>將播放位置遊標移到時間軸帶上的對應時刻（映射到目前檢視窗）。</summary>
    private void UpdateCursor(double posSeconds)
    {
        if (_current is null || BandCanvas.ActualWidth <= 0)
        {
            HideCursor();
            return;
        }

        var frac = View().FractionOf(_current.StartUtc.AddSeconds(posSeconds));
        if (frac < 0 || frac > 1)
        {
            // 播放頭在檢視窗外（縮放到別的時段時）：藏起來。夾到帶子邊邊會讓操作員
            // 以為播放頭還在畫面上，點邊邊還真的跳回邊界時刻。
            HideCursor();
            return;
        }

        PlaceCursor(frac * BandCanvas.ActualWidth);
    }

    /// <summary>把播放頭（線身＋頂端菱形）放到帶子上的指定 x；兩個元素必須一起搬，
    /// 分開寫會在之後只改到其中一邊，菱形脫離線頂時才發現。</summary>
    private void PlaceCursor(double x)
    {
        _cursor.Height = BandCanvas.ActualHeight;
        Canvas.SetLeft(_cursor, x - 1);
        Canvas.SetTop(_cursor, 0);
        Canvas.SetLeft(_cursorCap, x - CursorCapSize / 2);
        Canvas.SetTop(_cursorCap, 0);
    }

    /// <summary>把播放頭整組移出畫面（沒有播放中區段或位置在檢視窗外）。</summary>
    private void HideCursor()
    {
        Canvas.SetLeft(_cursor, -20);
        Canvas.SetLeft(_cursorCap, -20);
    }

    private void DisposeQuietly(PlaybackSession? session)
    {
        if (session is null)
        {
            return;
        }

        // 收檔（2-1e）：走來源介面（本機是 no-op；QCC 是關 socket，A7 射後不理）。
        // 不 await：這是 UI 執行緒的收尾路徑，等一個遠端收檔會把整個視窗卡住。
        if (_openedStreams.TryRemove(session, out var opened))
        {
            _ = _source.CloseAsync(opened, CancellationToken.None)
                .ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        _ = session.DisposeAsync().AsTask().ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    private void SetPlayingUi()
    {
        PlayPauseButton.Content = Localizer.T("Playback.Pause");
        PlayPauseButton.IsEnabled = true;
        StopButton.IsEnabled = true;
        SetStepButtonsEnabled(true);
    }

    private void SetIdleUi()
    {
        PlayPauseButton.Content = Localizer.T("Playback.Play");
        PlayPauseButton.IsEnabled = _current is not null;
        StopButton.IsEnabled = false;
        SetStepButtonsEnabled(_current is not null);
    }

    /// <summary>逐幀與跳段按鈕的可用狀態（沒有播放頭時全部停用）。</summary>
    private void SetStepButtonsEnabled(bool enabled)
    {
        PrevSegmentButton.IsEnabled = enabled;
        PrevFrameButton.IsEnabled = enabled;
        NextFrameButton.IsEnabled = enabled;
        NextSegmentButton.IsEnabled = enabled;
        // 事件跳轉要有事件才有意義；「回到現在」只要有頻道就能去（今天還沒錄也該說得出來）。
        PrevEventButton.IsEnabled = enabled && _events.Count > 0;
        NextEventButton.IsEnabled = enabled && _events.Count > 0;
        JumpToNowButton.IsEnabled = enabled;
        ReverseButton.IsEnabled = enabled;

        // 以圖搜圖：主要用法是「看到可疑畫面 → 搜這台相機過去哪裡出現過」——
        // 沒有播放中的畫格就沒有這個入口（只剩從檔案搜，屬次要場景）。
        ImageSearchButton.IsEnabled = enabled;
    }

    /// <summary>
    /// 時間讀數：錄影時刻（這一格畫面是幾點幾分錄的）為主，段內位置／段長為輔，全視窗唯一一份。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 同一個字串原本在 <see cref="OnFrame"/>、<see cref="OnEnded"/> 與
    /// <see cref="ClearPlaybackHead"/> 各寫一次，格式一改就會有三處不同調。
    /// </para>
    /// <para>
    /// 操作員回報過「只看到長度時間」：位置／段長是段內相對值，同一個 00:35 在 08:00 的段和
    /// 15:00 的段是兩個完全不同的時刻——拿它對時、抄進報告、比對事件都會錯。所以主訊息是
    /// <c>段起點 + 段內位置</c> 換算成地方時的錄影時刻，與時間軸掠過預覽、書籤、事件清單
    /// 同一口徑（都是 HH:mm:ss 的地方時）。
    /// </para>
    /// <para>
    /// 另外，滑鼠掠過時間軸（<see cref="PreviewBandAt"/>）或點在空檔時，這個唯讀的讀數會被
    /// 暫態的絕對時刻蓋掉；暫停中沒有影格再進來就沒人改回來，操作員看到的是自己從未停過的
    /// 時刻——所以滑鼠離開帶子、點到空檔之後都要叫回這裡。
    /// </para>
    /// </remarks>
    private void ShowPlayheadTime(SegmentRecord? segment = null)
    {
        if ((segment ?? _current) is not { } seg)
        {
            // 沒有播放頭（還沒載入、清空狀態）就沒有錄影時刻可言，維持相對值的零值顯示；
            // 左上角 OSD 一併收掉，讓 EmptyHint 說話。
            TimeText.Text = $"{FormatTime(0)} / {FormatTime(0)}";
            PlayerOsd.Text = string.Empty;
            return;
        }

        var at = RecordingInstant(seg, _posInside);
        // 到毫秒（18:25:32:015）：同一秒內有幾十張影格，只到秒的讀數無法指出「哪一張」，
        // 而操作員是把這個數字抄進報告的。段內位置／長度維持秒級（相對值，毫秒只是噪音）。
        TimeText.Text = $"{PlaybackClock.FormatInstant(at)}（{FormatTime(_posInside)} / {FormatTime(LengthOf(seg))}）";

        // 主畫面左上角 OSD 與次畫面同一份格式（頻道名 + 錄影時刻）：從多分割放大回單畫面，
        // 對時的位置不能消失——單分割時主畫面就是唯一的畫面，等於 pane 的 OSD。
        PlayerOsd.Text = OsdText(ChannelCombo.SelectedItem as ChannelInfo, seg, _posInside);
    }

    /// <summary>
    /// 錄影時刻：段起點＋段內位置換算成地方時。主讀數與次畫面 OSD 共用這一份換算，
    /// 兩邊的「幾點幾分」才會對得上同一個瞬間。
    /// </summary>
    private static DateTime RecordingInstant(SegmentRecord segment, double posInside) =>
        TimeZoneInfo.ConvertTimeFromUtc(segment.StartUtc.AddSeconds(posInside), TimeZoneInfo.Local);

    /// <summary>
    /// 畫面左上角 OSD 的文字：頻道名＋錄影時刻。主畫面與次畫面共用同一份格式，
    /// 放大／縮小格數時讀起來是同一種字。
    /// </summary>
    private static string OsdText(ChannelInfo? channel, SegmentRecord segment, double posInside)
    {
        var at = PlaybackClock.FormatInstant(RecordingInstant(segment, posInside));
        return channel is null ? at : $"{channel.Name}  {at}";
    }

    private static string FormatTime(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    }

    /// <summary>
    /// 段的結束時刻：與時間軸色塊、事件比對、多路同步共用唯一一份換算
    /// （<see cref="HeliVMS.Shared.PlaybackSegmentTiming"/>）；索引沒寫長度時以 10 秒估算。
    /// </summary>
    /// <remarks>
    /// 這個換算散布在跳轉、書籤、事件、色帶、跨段續播五六條路徑上；只要有一條寫成 <c>?? 0</c>
    /// （長度還沒回填的段），那一條就永遠對不到時刻——點下去說「這裡沒有錄影」，色帶上也少一塊。
    /// 因此不要在畫面上另寫一份，一律呼叫這裡。
    /// </remarks>
    private static DateTime EndOf(SegmentRecord seg) => HeliVMS.Shared.PlaybackSegmentTiming.EndOf(seg);

    /// <summary>喇叭圖示的兩種狀態色：正在播＝藍（可點靜音）、可聽未播＝白。</summary>
    private static readonly System.Windows.Media.SolidColorBrush s_playbackAudioActive =
        FrozenPlaybackBrush(System.Windows.Media.Color.FromRgb(0x4D, 0xA3, 0xFF));

    private static System.Windows.Media.SolidColorBrush FrozenPlaybackBrush(System.Windows.Media.Color color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>段長（秒），與 <see cref="EndOf"/> 同一口徑；索引沒寫長度時為 10 秒。</summary>
    private static double LengthOf(SegmentRecord seg) => HeliVMS.Shared.PlaybackSegmentTiming.LengthOf(seg);

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _sessionVersion++;
        StopReverse();
        StopSync();
        StopAllPanes();
        var session = _session;
        _session = null;
        session?.Stop();
        DisposeQuietly(session);

        // 關窗就收掉播放執行緒與收音的埠（聲音的來源是上面的解碼行程，會跟著收）。
        // 不等待：關窗路徑是同步的，等它會卡住 UI；停止是丟到執行緒池完成的。
        if (_audio is { } audio)
        {
            _audio = null;
            _ = audio.DisposeAsync();
        }

        _audioReceiver?.Dispose();
        _audioReceiver = null;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // 遠端回放來源持有 HttpClient；視窗真的關掉才釋放（Closing 可能被取消），
        // 且只釋放自己建立的來源，注入的轉接器由呼叫端管理。
        if (_ownsSource && _source is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    /// <summary>回放牆路數＝左側勾選的攝影機台數（至少一路，最多由 <see cref="PlaybackWallBudget"/> 的預算表決定）。</summary>
    /// <remarks>
    /// 路數只有一個來源：勾選清單。每一格的解碼預算（縮放寬度、顯示上限、執行緒數）仍取自
    /// <see cref="PlaybackWallBudget"/>——那張表是量出來的，不能在這裡另抄一份。
    /// </remarks>
    private int SplitCount() => Math.Max(1, _cameraPicks.Count(p => p.IsChecked));

    /// <summary>
    /// 主畫面格單擊也放大成單畫面：焦點台（通常是攝影機 01）永遠排在主格、沒有次畫面可點，
    /// 不補這條的話多路時點主畫面完全沒反應。它本來就是焦點，不需要換台，只要把牆收成一格。
    /// 單格時點擊不做事，避免誤觸。
    /// </summary>
    private async void OnMainPlayerClicked(object sender, MouseButtonEventArgs e)
    {
        if (_panes.Count == 0)
        {
            return;
        }

        // 收成一格＝只勾焦點台。路數只由勾選決定，所以這裡直接指定要勾哪一台，
        // 不繞去改任何下拉（那會變成第二個決定路數的地方）。
        var focusId = ChannelCombo.SelectedItem is ChannelInfo focus ? focus.Id : (_cameraPicks.Count > 0 ? _cameraPicks[0].Id : 0);
        if (focusId > 0)
        {
            SetCheckedCameras([focusId]);
        }

        await RebuildPanes();
        if (_session is not null)
        {
            StartSync();
            await SyncPanes(force: true);
        }
    }

    /// <summary>依目前焦點頻道與格數重建次畫面（焦點永遠是主畫面 ChannelCombo 那台）。</summary>
    private async Task RebuildPanes()
    {
        var generation = Interlocked.Increment(ref _paneGeneration);
        StopAllPanes();
        foreach (var pane in _panes)
        {
            PlayerArea.Children.Remove(pane.Frame);
        }

        _panes.Clear();
        SyncNowButton.IsEnabled = false;

        var channels = ChannelCombo.Items.OfType<ChannelInfo>().ToList();
        if (channels.Count == 0
            || ChannelCombo.SelectedItem is not ChannelInfo focus
            || DatePick.SelectedDate is not DateTime day)
        {
            PlayerFrame.BorderBrush = s_defaultFrameBorder;
            ApplyPlayerFrameGeometry();
            RenderChannelBands();
            return;
        }

        // 主畫面邊框＝焦點台在色帶列的顏色，與次畫面同一套色盤。
        PlayerFrame.BorderBrush = ChannelBrush(focus.Id);

        // 次畫面只從「勾選的攝影機」補，且焦點固定主格、其餘照清單由上到下，不繞回開頭。
        // 未勾的台即使還在 ChannelCombo 裡也不會被自動補進回放牆。
        var pickedIds = CheckedCameraIds();
        foreach (var id in PlaybackSyncPlanner.WallChannelIds(pickedIds, focus.Id, pickedIds.Count).Skip(1))
        {
            var channel = channels.FirstOrDefault(c => c.Id == id);
            if (channel is null)
            {
                continue;
            }

            var segments = await LoadPaneSegments(id, day);
            if (generation != Volatile.Read(ref _paneGeneration))
            {
                return;
            }

            var pane = CreatePane(channel, segments);
            _panes.Add(pane);
            PlayerArea.Children.Add(pane.Frame);
        }

        if (generation != Volatile.Read(ref _paneGeneration))
        {
            return;
        }

        // 沒有次畫面就沒有「同步」可言：按鈕留著可按只會讓人以為同步壞了。
        SyncNowButton.IsEnabled = _panes.Count > 0;

        ApplyPlayerFrameGeometry();
        RenderChannelBands();
    }

    private Pane CreatePane(ChannelInfo channel, IReadOnlyList<SegmentRecord> segments)
    {
        var osd = new TextBlock
        {
            Text = channel.Name,
            Foreground = Brushes.White,
            Background = Frozen(Color.FromArgb(0x99, 0x00, 0x00, 0x00)),
            FontSize = 11,
            Padding = new Thickness(4, 1, 4, 1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4),
            IsHitTestVisible = false,
        };

        var image = new Image { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.Linear);

        var grid = new Grid();
        grid.Children.Add(image);
        grid.Children.Add(osd);

        var frame = new Border
        {
            // 邊框色＝這台在通道色帶列的顏色：不用讀 OSD 就能把色帶對回畫面（§8.5 多路比對）。
            BorderBrush = ChannelBrush(channel.Id),
            BorderThickness = new Thickness(1),
            Background = Frozen(Color.FromRgb(0x05, 0x09, 0x0E)),
            Cursor = Cursors.Hand,
            ToolTip = $"{channel.Name} · {Localizer.T("Playback.PaneTip")}",
            Child = grid,
        };

        var pane = new Pane { Channel = channel, Frame = frame, Image = image, Osd = osd, Segments = segments };

        // 單擊放大成單畫面（§8.5 主焦點）：把該台切到主畫面並收成一格，時間軸／清單／遮蔽疊圖都跟著它。
        frame.MouseLeftButtonDown += (_, _) => FocusPane(pane);
        return pane;
    }

    private void FocusPane(Pane pane) => _ = FocusPaneAsync(pane);

    private async Task FocusPaneAsync(Pane pane)
    {
        // 先記播放頭：換台會清掉它（那時的 _current 還屬於原來那台），不先記下來放大後就停在原點。
        var resumeUtc = _session is not null && _current is not null
            ? _current.StartUtc.AddSeconds(_posInside)
            : (DateTime?)null;

        // 收成單畫面＝只勾點到的那台（分割下拉跟著同步），再把它設成焦點。
        // 先收起勾選再切頻道，避免先換焦點時用舊的多路短暫長出一圈要立刻拆掉的次畫面。
        SetCheckedCameras([pane.Channel.Id]);

        // 續播一定要等新頻道的索引載入完成：先續播再載入，會被那次載入的 StopPlayback 停掉，
        // 現場看到的就是「單擊放大後畫面停住」。
        if (!await SwitchChannelAsync(pane.Channel.Id))
        {
            return;
        }

        if (resumeUtc is { } target)
        {
            if (ResumePlaybackAt(target))
            {
                return;
            }

            // 各台錄影的切點不同，點次畫面放大時，那台在母鐘那一刻經常正好是空檔。
            // 換台已經把播放頭清掉，這裡不出聲就只剩一個全黑播放器——和「解碼壞了」
            // 在畫面上長得一模一樣，而且播放鈕還是灰的，操作員無從判斷該換時刻還是換台。
            StatusText.Text = Localizer.T("Playback.NoRecordingHere");
        }
    }

    /// <summary>
    /// 把主畫面接到指定 UTC 時刻繼續播：在當日時間軸找到涵蓋該時刻的片段並從偏移量起播。
    /// 該台此刻無錄影就不硬跳（停在已載入畫面），語意與次畫面同步的空隙處理一致。
    /// </summary>
    /// <returns>true＝已找到涵蓋該時刻的片段並開播；false＝那一刻是空檔，畫面維持原狀。</returns>
    private bool ResumePlaybackAt(DateTime targetUtc)
    {
        // 「這一刻真的有錄影」由 PlaybackSeekPlanner.ResolveAt 回答：空檔回 null，所以不會像
        // 方向鍵那樣悄悄落到下一個小時的畫面（那會讓操作員以為同步壞了）；而接縫與段尾的判定
        // 也因此和其他入口一致。自己寫一份閉區間比對，接縫上會命中前一段的第 60 秒＝沒有影格。
        var landing = HeliVMS.Shared.PlaybackSeekPlanner.ResolveAt(
            _bandSegments.Select(i => i.Segment),
            targetUtc);
        var item = landing is { } hit
            ? _bandSegments.FirstOrDefault(i => ReferenceEquals(i.Segment, hit.Segment))
            : null;
        if (landing is not { } found || item is null)
        {
            return false;
        }

        SelectSegment(item);
        _ = PlayFrom(found.Segment, found.OffsetSeconds);
        return true;
    }

    private async Task<IReadOnlyList<SegmentRecord>> LoadPaneSegments(int channelId, DateTime day)
    {
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(day.Date);
        try
        {
            var (playable, _, _) = ReconcileSegments(
                await ListSourceSegments(channelId, "main", startUtc, startUtc.AddDays(1)));
            return playable
                .Where(s => s.Status == SegmentStatus.Final)
                .OrderBy(s => s.StartUtc)
                .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private void StartSync()
    {
        if (_syncTimer is not null && !_syncTimer.IsEnabled)
        {
            _syncTimer.Start();
        }
    }

    private void StopSync() => _syncTimer?.Stop();

    private void StopAllPanes()
    {
        foreach (var pane in _panes)
        {
            StopPane(pane);
        }
    }

    private void StopPane(Pane pane)
    {
        pane.Version++;
        var session = pane.Session;
        pane.Session = null;
        session?.Stop();
        DisposeQuietly(session);
    }

    /// <summary>
    /// 以主畫面（焦點）的絕對時刻為母鐘，把次畫面帶到同一時刻。
    /// 某格此刻落在空隙（<see cref="PlaybackSyncPlanner.Resolve"/> 回 null）就停在那裡、不硬跳別段，
    /// 否則兩台會看似同步卻在播不同時刻——這正是多路比對最怕的假同步。
    /// </summary>
    private async Task SyncPanes(bool force)
    {
        if (_current is null || _panes.Count == 0)
        {
            return;
        }

        if (_syncBusy)
        {
            _syncPending = true;
            _syncPendingForce |= force;
            return;
        }

        _syncBusy = true;
        try
        {
            var effectiveForce = force;
            do
            {
                if (_syncPending)
                {
                    effectiveForce |= _syncPendingForce;
                }

                _syncPending = false;
                _syncPendingForce = false;

                if (_current is not SegmentRecord currentFocus || _panes.Count == 0)
                {
                    break;
                }

                var syncSessionVersion = _sessionVersion;
                var target = currentFocus.StartUtc.AddSeconds(_posInside);
                var now = DateTime.UtcNow;

                // 這一輪的預算與容差只跟格數、設定有關，所以放在回圈外算一次。舊寫法在每一格裡呼叫
                // SyncToleranceSeconds()，於是每一格每 150ms 都讀一次 decode.hwaccel（SQLite）並重跑一次
                // 預算表：8 路＝每秒 53 次磁碟讀取，全部在 UI 執行緒上，比對多路時就是「一同步就卡一下」，
                // 而日誌與畫面都正常。
                var budget = PaneBudget();
                var tolerance = ToleranceForBudget(budget);

                // 群組時刻＝所有「畫面上已經有影格」的格之中最慢的那一個（參考機 TVTPlayer 的
                // Math.min(各格 timestamp)）。主畫面也只是一格：它比別人快時同樣要停下來等，
                // 否則母鐘永遠追不上它，其他格就一路落後——現場回報的「除了第一格都慢一拍」。
                var group = GroupInstant(target);

                foreach (var pane in _panes)
                {
                    var cursor = PlaybackSyncPlanner.Resolve(pane.Segments, target);
                    if (cursor is null)
                    {
                        if (pane.Session is not null)
                        {
                            StopPane(pane);
                        }

                        // 同步計時器每 150ms 跑一次；每次都重寫同一個字串會讓次畫面的 TextBlock
                        // 反覆重新排版（4 路就是每秒 27 次），畫面在比對時看起來會抖。
                        if (!pane.NoRecording)
                        {
                            pane.NoRecording = true;
                            pane.Osd.Text = $"{pane.Channel.Name} · {Localizer.T("Playback.NoRecordingHere")}";
                        }

                        continue;
                    }

                    pane.NoRecording = false;

                    // 這一格的檔案已經播完，而母鐘還停在同一段索引區間裡：不再重開。段長是收檔時量的
                    // 牆鐘時間（含 ffmpeg 連線暖機與相機斷流），比檔案內容長——實測有相機每段多 12 秒。
                    // 照舊重開的話每 150ms 就開一個 ffmpeg、立刻又播完，直到母鐘離開這一段為止，
                    // 畫面閃個不停；停在最後一格才是事實（這一段就是沒有更多內容了）。
                    // 母鐘往回拉（target 早於最後一格）＝操作員要看更前面，那時才重開。
                    if (pane.Session is null
                        && pane.FinishedSegmentId == cursor.Value.Segment.Id
                        && target > pane.FinishedAtUtc)
                    {
                        continue;
                    }

                    var paneUtc = pane.Current is { } current ? current.StartUtc.AddSeconds(pane.PosInside) : (DateTime?)null;
                    pane.LastDriftSeconds = paneUtc is { } shown ? (shown - target).TotalSeconds : 0;

                    // 「等第一張影格等到卡住」或「已經有畫面卻不再更新」＝真的壞掉，重開一次比讓整面牆
                    // 陪它凍住划算（等待量每一輪都會重算，一直等＝凍住）。
                    var sinceStart = pane.StartedAtUtc is { } startedAt ? (now - startedAt).TotalSeconds : 0;
                    var sinceLastFrame = pane.LastFrameAtUtc == default ? 0 : (now - pane.LastFrameAtUtc).TotalSeconds;
                    var notMoving = !_reversing
                        && PlaybackSyncPlanner.ShouldRestart(
                            pane.StartedAtUtc is not null,
                            sinceStart,
                            sinceLastFrame,
                            PlaybackSyncPlanner.StallSeconds(budget.KeyframesOnly));

                    // 只有這三種情況要重新起播，而且都不是「落後」：
                    //   ① 操作員動作（force：跳轉、換段、改倍速）
                    //   ② 還沒起播／換到別段
                    //   ③ 根本沒有在動（見 PlaybackSyncPlanner.ShouldRestart）
                    // 以前④「落後超過容差就重開」是主要的對時手段，而每一次重開都要再付一次啟動延遲，
                    // 追不上的那幾格於是永遠落後、中間還夾著黑畫面（見 PlaybackSyncPlanner.GroupInstant）。
                    var restart = effectiveForce
                        || pane.Session is null
                        || pane.Current is null
                        || pane.Current.Id != cursor.Value.Segment.Id
                        || notMoving;

                    if (restart)
                    {
                        // 剛起播的格這一輪不參與等待：那時 pane.PosInside 是「跳轉目標」，不是畫面上
                        // 的時刻；拿它去等會讓它更晚出畫。
                        // 倒轉時不補啟動延遲（compensate: false）：母鐘是「停著等每一格到齊」（A2 決策 A），
                        // 補上延遲反而讓每一格超前落點、節拍閘永遠等不到「到齊」。
                        pane.HoldSeconds = 0;
                        await PlayPane(pane, cursor.Value.Segment, cursor.Value.OffsetSeconds, compensate: !_reversing);
                        if (syncSessionVersion != _sessionVersion
                            || !ReferenceEquals(_current, currentFocus)
                            || !_panes.Contains(pane))
                        {
                            // 開流期間播放頭或版面已換人：讓新的那一輪接手，舊的不要繼續對時。
                            _syncPending = true;
                            _syncPendingForce = true;
                            break;
                        }

                        continue;
                    }

                    // 對時：比群組時刻超前就停下來等（凍結媒體位置；不重開行程、不掉格）。
                    if (pane.Session is { } session)
                    {
                        if (group is { } groupAt && paneUtc is { } shownAt && pane.StartedAtUtc is null)
                        {
                            var hold = PlaybackSyncPlanner.AlignmentHold(shownAt, groupAt, tolerance);
                            pane.HoldSeconds = hold.TotalSeconds;

                            // 只有真的要等才設等待：hold＝0 時叫 HoldUntil(now) 會讓解碼迴圈每一輪都
                            // 走「解凍 → 重設節奏錨點」那一支（同步計時器 150ms 一次），等於每 150ms
                            // 把節奏歸零一次，畫面在比對時會微微頓（§34）。
                            if (hold > TimeSpan.Zero)
                            {
                                session.HoldUntil(now + hold);
                            }
                            else
                            {
                                session.ReleaseHold();
                            }
                        }
                        else
                        {
                            pane.HoldSeconds = 0;
                            session.ReleaseHold();
                        }
                    }
                }

                if (syncSessionVersion != _sessionVersion || !ReferenceEquals(_current, currentFocus))
                {
                    break;
                }

                ApplyMainHold(group, target, tolerance, now);
                WritePaneDiagnostics(budget);
            }
            while (_syncPending);
        }
        finally
        {
            _syncBusy = false;
        }

        if (_syncPending)
        {
            var pendingForce = _syncPendingForce;
            _syncPending = false;
            _syncPendingForce = false;
            _ = SyncPanes(pendingForce);
        }
    }

    /// <summary>
    /// 群組時刻：主畫面與每一格之中，<b>畫面上已經有影格</b>且最慢的那一個。
    /// </summary>
    /// <remarks>
    /// 還在等第一張影格的格不算：那時它的位置是「跳轉目標」而不是畫面上的時刻，把它算進來
    /// 等於讓整面牆陪一張還沒出現的畫面等。
    /// </remarks>
    private DateTime? GroupInstant(DateTime target)
    {
        var instants = new List<DateTime?>();
        if (_session is not null && _renderedVersion == _sessionVersion)
        {
            instants.Add(target);
        }

        foreach (var pane in _panes)
        {
            if (pane.Session is not null && pane.StartedAtUtc is null && pane.Current is { } segment)
            {
                instants.Add(segment.StartUtc.AddSeconds(pane.PosInside));
            }
        }

        return PlaybackSyncPlanner.GroupInstant(instants);
    }

    /// <summary>
    /// 主畫面也一樣要讓：它比群組時刻超前時停下來等，否則母鐘永遠追不上它。
    /// </summary>
    /// <remarks>
    /// 單畫面時群組時刻就是主畫面自己，等待量恆為 0，行為與從前完全相同。
    /// 逐幀暫停（<c>_pendingFramePause</c>）期間不插手：那段時間「停在下一張」是刻意的。
    /// </remarks>
    private void ApplyMainHold(DateTime? group, DateTime target, double tolerance, DateTime now)
    {
        if (_session is not { } session)
        {
            return;
        }

        if (_pendingFramePause || _stopping || group is not { } groupAt || _renderedVersion != _sessionVersion)
        {
            session.ReleaseHold();
            return;
        }

        // 只有真的要等才設等待（§34）：hold＝0 時 HoldUntil(now) 會讓解碼迴圈每 150ms
        // 走一次「解凍 → 重設節奏錨點」，等於一直把節奏歸零。
        var hold = PlaybackSyncPlanner.AlignmentHold(target, groupAt, tolerance);
        if (hold > TimeSpan.Zero)
        {
            session.HoldUntil(now + hold);
        }
        else
        {
            session.ReleaseHold();
        }
    }

    /// <summary>診斷取樣的節拍（每秒 150ms 的同步計時器 → 每 5 秒寫一行）。</summary>
    private int _paneLogTick;

    /// <summary>上一輪的顯示影格數（算每秒率用；由 <see cref="LiveViewCounterTracker"/> 保管）。</summary>
    private readonly LiveViewCounterTracker _paneLogCounters = new();

    /// <summary>
    /// 每 5 秒把每一格的實況寫進 <c>%TEMP%\helivms-playback.log</c>（上限 256KB）。
    /// </summary>
    /// <remarks>
    /// 現場說「多路回放不順」時，這行字要能分開四種成因：落後母鐘多少、這一格有沒有在更新、
    /// 重開解碼幾次（容差太小＝每 150ms 重開一次）、以及現在生效的容差（36 格以上是 30 秒的
    /// 總覽模式）。欄位與理由見 <see cref="PlaybackPaneDiagnosticLine"/>。
    /// </remarks>
    private void WritePaneDiagnostics(PlaybackWallBudget.Pane budget)
    {
        if (++_paneLogTick < 33 || _panes.Count == 0)
        {
            return;
        }

        _paneLogTick = 0;

        var now = DateTime.UtcNow;
        // §40：除錯開關每 5 秒重讀一次（改 app_settings 不必重開回放視窗）。
        _showDriftDebug = new SettingsRepository(_store).Get(PlaybackDriftLabel.SettingKey) == "1";
        // 預算與容差都沿用這一輪同步算好的那一份：這裡再讀一次設定，只是多一次 SQLite 讀取，
        // 還可能寫出一組與實際判定不同的 tol= 而誤導讀日誌的人。
        var tolerance = ToleranceForBudget(budget);
        var keyframesOnly = budget.KeyframesOnly;
        var samples = new List<PlaybackPaneDiagnosticLine.PaneSample>(_panes.Count);
        foreach (var pane in _panes)
        {
            var shown = _paneLogCounters.Record(pane.Channel.Id, new LiveFrameRates.Counters(pane.ShownFrames, 0, 0), now).Read;
            var playing = pane.Session is not null && pane.Current is not null;
            samples.Add(new PlaybackPaneDiagnosticLine.PaneSample(
                pane.Channel.Id,
                pane.Current?.Stream ?? "main",
                pane.LastWidth,
                pane.LastHeight,
                keyframesOnly,
                playing ? pane.Session?.HwAccelInUse : null,
                shown,
                playing ? pane.LastDriftSeconds : null,
                pane.Restarts,
                playing ? pane.HoldSeconds : 0,
                pane.LastFrameAtUtc == default ? TimeSpan.Zero : now - pane.LastFrameAtUtc,
                playing ? "playing" : pane.NoRecording ? "gap" : pane.FinishedSegmentId != 0 ? "done" : "stopped"));
        }

        _paneLogCounters.KeepOnly(samples.Select(sample => sample.ChannelId));

        BoundedFileLog.Append(
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "helivms-playback.log"),
            PlaybackPaneDiagnosticLine.Format(now, 1 + _panes.Count, tolerance, samples) + Environment.NewLine,
            256 * 1024);
    }

    /// <summary>
    /// 建立一段回放解碼工作，並依「牆上格數」套用這一格的解碼預算（最多 64 路）。
    /// </summary>
    /// <remarks>
    /// 預算來自 <see cref="PlaybackWallBudget"/>（純函式，表格是量出來的）：格數越多就縮得越小、
    /// 更新率越低，換到的是「所有格都有畫面」；硬體解碼可用時（與即時監看共用
    /// <c>decode.hwaccel</c>）解碼成本移到 GPU，每格可以給更高的更新率。
    /// 主畫面與次畫面共用同一個預算——多格時主畫面也只是格子裡的一格。
    /// </remarks>
    private async Task<PlaybackSession> CreateSession(SegmentRecord segment)
    {
        var budget = PaneBudget();
        var (opened, resolved) = await OpenSourceStream(segment);
        var session = new PlaybackSession(resolved)
        {
            Speed = GetSpeed(),
            DisplayWidth = budget.DisplayWidth,
            MaxFramesPerSecond = budget.MaxFramesPerSecond,
            DecodeThreads = budget.DecodeThreads,
            KeyframesOnly = budget.KeyframesOnly,
            HwAccel = HardwareDecodeSetting(),
        };
        if (opened is not null)
        {
            _openedStreams[session] = opened;
        }

        return session;
    }

    /// <summary>硬體解碼設定值（<c>decode.hwaccel</c>）；未設定或 off 時為 <c>null</c>。</summary>
    private string? HardwareDecodeSetting()
    {
        try
        {
            return RtspClient.NormalizeHwAccel(new SettingsRepository(_store).Get("decode.hwaccel"));
        }
        catch (Exception)
        {
            // 讀不到設定＝沒有硬體解碼（軟解一定可用），不必讓回放開不起來。
            return null;
        }
    }

    /// <summary>
    /// 目前版面下每一格的解碼預算（格數 + 硬體解碼設定決定）。
    /// </summary>
    /// <remarks>
    /// 不快取：<c>decode.hwaccel</c> 可以在執行中改，真正的探測也已由
    /// <see cref="FfmpegHwAccel.ProbeCached"/> 共用。但一輪同步只算一次（見 <see cref="SyncPanes"/>），
    /// 不要放進逐格的回圈裡。
    /// </remarks>
    private PlaybackWallBudget.Pane PaneBudget()
        => PlaybackWallBudget.For(1 + _panes.Count, HardwareDecodeEnabled());

    /// <summary>
    /// 目前版面下每一格的對時容差（秒）。
    /// </summary>
    /// <remarks>
    /// 大格數的總覽牆只解關鍵影格，每一格顯示的時刻本來就會落後母鐘最多一個 GOP：
    /// 用 0.4 秒判定會讓 64 條解碼行程每 150ms 被重開一次（見
    /// <see cref="PlaybackSyncPlanner.OverviewDriftToleranceSeconds"/>）。
    /// </remarks>
    private static double ToleranceForBudget(PlaybackWallBudget.Pane budget)
        => budget.KeyframesOnly
            ? PlaybackSyncPlanner.OverviewDriftToleranceSeconds
            : PlaybackSyncPlanner.DefaultDriftToleranceSeconds;

    /// <summary>硬體解碼是否可用且已啟用（探測結果快取在 <see cref="FfmpegHwAccel"/>）。</summary>
    /// <remarks>
    /// 判斷走與解碼端完全相同的 <see cref="HardwareDecodePolicy"/>（<c>scalingActive: true</c>＝
    /// 「多格需要縮小解碼」的情境，也就是這張預算表唯一會參考它的地方）。用
    /// <see cref="FfmpegHwAccel.ShouldUse"/> 自己判斷會讓 <c>auto</c> 一律回 true，
    /// 於是預算表給出硬解的更新率、解碼端卻在原生尺寸刻意用軟解——一張做不到的支票。
    /// 單格（原生尺寸、不看這個旗標）也涵蓋在內，因為政策只在有縮尺寸時才啟用 <c>auto</c>。
    /// 不快取：設定可以在執行中改；真正的探測已由 <see cref="FfmpegHwAccel.ProbeCached"/> 共用。
    /// </remarks>
    private bool HardwareDecodeEnabled()
        => HardwareDecodePolicy.Resolve(
            HardwareDecodeSetting(),
            FfmpegHwAccel.ProbeCached(FfmpegLocator.Ffmpeg, TimeSpan.FromSeconds(5)),
            scalingActive: true) is not null;

    private async Task PlayPane(Pane pane, SegmentRecord segment, double offsetSeconds, bool compensate = true)
    {
        StopPane(pane);

        // 診斷：這一格被重開幾次（對時跳轉、換段）。第一次開播不算。
        if (pane.Current is not null)
        {
            pane.Restarts++;
        }

        pane.Current = segment;
        pane.FinishedSegmentId = 0;
        pane.HoldSeconds = 0;

        // 加上這一格自己的啟動延遲：第一張影格才會落在正確的時刻上（見 StartupLatencySeconds）。
        // 倒轉時不加（A2 決策 A）：母鐘是停著等每一格到齊，補上延遲只會讓每一格超前落點。
        var offset = compensate
            ? PlaybackSyncPlanner.CompensatedOffset(offsetSeconds, pane.StartupLatencySeconds)
            : offsetSeconds;
        pane.BasePos = offset;
        pane.PosInside = offset;
        pane.NoRecording = false;
        pane.StartedAtUtc = DateTime.UtcNow;

        // 沒有影格的時間從現在起算：上一輪的 LastFrameAtUtc 留著會讓剛重開的格立刻被判成
        // 「不再更新」而再重開一次（無限重開）。
        pane.LastFrameAtUtc = default;
        var version = ++pane.Version;
        var session = await CreateSession(segment);
        if (version != pane.Version || !_panes.Contains(pane))
        {
            // 開流期間這一格已被停止／重建／換段：不能把舊 session 接上去。
            DisposeQuietly(session);
            return;
        }

        pane.Session = session;
        session.FrameDecoded += (_, frame) =>
        {
            // §36：解碼執行緒只放進信箱；沒排過 UI 繪製才 BeginInvoke（高倍速時只畫最新一張）。
            if (pane.Frames.Post(new PaneFrame(version, frame)))
            {
                Dispatcher.BeginInvoke(() => DrainPaneFrames(pane));
            }
        };
        session.Ended += (_, args) => Dispatcher.BeginInvoke(() => OnPaneEnded(pane, version, args.Completed));
        _ = session.PlayAsync(offset);
    }

    /// <summary>次畫面的一張待畫影格（§36）。</summary>
    private sealed record PaneFrame(long Version, VideoFrame Frame);

    /// <summary>UI 執行緒：每次只畫這一格手上最新的那一張，畫完若期間又來了新影格就再排一次（§36）。</summary>
    private void DrainPaneFrames(Pane pane)
    {
        while (pane.Frames.Take() is { } pending)
        {
            OnPaneFrame(pane, pending.Version, pending.Frame);
        }

        if (pane.Frames.Complete())
        {
            Dispatcher.BeginInvoke(() => DrainPaneFrames(pane));
        }
    }

    private void OnPaneFrame(Pane pane, long version, VideoFrame frame)
    {
        if (version != pane.Version || pane.Session is null)
        {
            return;
        }

        // 第一張影格＝量到了這一格的啟動延遲（按下播放到有畫面）；下一次對時跳轉會先補上它。
        if (pane.StartedAtUtc is { } startedAt)
        {
            pane.StartedAtUtc = null;
            pane.StartupLatencySeconds = PlaybackSyncPlanner.NextLatencyEstimate(
                pane.StartupLatencySeconds,
                (DateTime.UtcNow - startedAt).TotalSeconds);
        }

        if (pane.Bitmap is null || pane.LastWidth != frame.Width || pane.LastHeight != frame.Height)
        {
            pane.LastWidth = frame.Width;
            pane.LastHeight = frame.Height;
            pane.Bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr24, null);
            pane.Image.Source = pane.Bitmap;
        }

        pane.Bitmap.WritePixels(
            new Int32Rect(0, 0, frame.Width, frame.Height),
            frame.Pixels,
            frame.Width * 3,
            0);

        pane.PosInside = pane.BasePos + frame.PtsMs / 1000.0;
        pane.ShownFrames++;
        pane.LastFrameAtUtc = DateTime.UtcNow;

        // 多路比對要能對時：OSD 顯示這一格此刻的「錄影時刻」（絕對），不是段內位置——
        // 段內 00:35 在兩台上對不到同一個時刻，操作員核對的是「同一瞬間兩邊各拍到什麼」。
        // 格式與主畫面 OSD 共用 OsdText，放大回單畫面時讀起來是同一種字。
        //
        // 更新節拍依格數分級（§33）：2–4 格（最常用的比對版面）每一張影格都更新——文字含毫秒，
        // 節流成 250ms 一格的話秒數會一格一格跳，看起來「只有第一路是順的」；9 格以上維持
        // 250ms 節流（64 格時每格每秒幾十次重排是白工）。文字沒變就不寫，暫停時零重排。
        if (pane.Current is { } paneSeg)
        {
            var osdText = OsdText(pane.Channel, paneSeg, pane.PosInside);
            if (_showDriftDebug)
            {
                // §40：除錯開關開著才附上落後母鐘秒數（正＝超前、負＝落後）；關著時字串與原本完全相同。
                osdText += PlaybackDriftLabel.Format(pane.LastDriftSeconds);
            }

            var sinceLastOsd = DateTime.UtcNow - pane.LastOsdAtUtc;
            if (PlaybackPaneOsd.ShouldUpdate(
                    _panes.Count,
                    sinceLastOsd,
                    !string.Equals(osdText, pane.LastOsdText, StringComparison.Ordinal)))
            {
                pane.LastOsdAtUtc = DateTime.UtcNow;
                pane.LastOsdText = osdText;
                pane.Osd.Text = osdText;
            }
        }
    }

    private void OnPaneEnded(Pane pane, long version, bool completed)
    {
        if (version != pane.Version)
        {
            return;
        }

        // 正常播到檔尾才記「這一段已經沒有內容了」：解碼失敗要留在原位置重試，不是停在黑畫面。
        if (completed && pane.Current is { } current)
        {
            pane.FinishedSegmentId = current.Id;
            pane.FinishedAtUtc = current.StartUtc.AddSeconds(pane.PosInside);
        }

        // 不自行跨段：交給同步計時器依母鐘決定要進下一段（有錄影）還是停在空隙。
        var finished = pane.Session;
        pane.Session = null;
        DisposeQuietly(finished);
    }
}