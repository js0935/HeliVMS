using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using HeliVMS.App.Services;
using HeliVMS.Alarms;
using HeliVMS.Recording;
using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.App;

/// <summary>事件中心（§8.5）：依頻道／時間範圍列出警報事件、確認狀態管理、快照檢視。</summary>
public partial class EventCenterWindow : Window
{
    private readonly SqliteStore _store;
    private readonly ChannelRepository _channels;
    private readonly AlarmEventRepository _events;
    private readonly EventLogRepository _eventLog;
    private readonly SettingsRepository _settings;
    private Size _snapSource;
    private IReadOnlyList<Detection> _snapDetections = [];
    private long? _preselect;
    private readonly Dictionary<(string Kind, long Id), Window> _child = new();
    private const int PageSize = 50;

    /// <summary>RangeCombo 中「全部」的索引（與 <see cref="RangeWindow"/> 的判定共用）。</summary>
    private const int AllRangeIndex = 3;
    private int _page = 1;

    /// <summary>視覺搜索的命中事件 id 集（null＝未啟用過濾）；清空樣本框再搜尋即解除。</summary>
    private HashSet<long>? _visualHits;

    /// <summary>
    /// 視覺搜索的框選區域（null＝整張圖）。換樣本圖時必須清掉：框還留在舊圖的座標上，
    /// 看起來像「框錯了地方」，而搜出來的結果也會與操作員眼前那張圖無關。
    /// </summary>
    private VisualHash.Roi? _visualRoi;

    /// <summary>上面那個框是對哪一張樣本圖框的（換圖後框就不再適用）。</summary>
    private string? _visualRoiSamplePath;

    /// <summary>主要選取列的鍵（<c>a:12</c>／<c>u:12</c>；兩張表的 id 會碰撞）。</summary>
    private string? _selectedId;

    /// <summary>本頁已選取列的鍵（多選批次處置用）。重整後據此保留同頁選取。</summary>
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);

    /// <summary>程式化設定選取時抑制 SelectionChanged 遞迴，避免兩清單互相同步時打轉。</summary>
    private bool _restoringSelection;
    private readonly AlertFeed? _feed;

    /// <summary>
    /// 回放前收檔的服務；由主視窗一路傳進來。null 時回放照舊只看索引現況。
    /// </summary>
    private readonly IPlaybackRecordingFinalizer? _playbackFinalizer;

    public EventCenterWindow(
        SqliteStore store,
        long? preselectChannelId = null,
        AlertBroadcastHub? alerts = null,
        IPlaybackRecordingFinalizer? playbackFinalizer = null)
    {
        InitializeComponent();
        _store = store;
        _channels = new ChannelRepository(store);
        _events = new AlarmEventRepository(store);
        _eventLog = new EventLogRepository(store);
        _settings = new SettingsRepository(store);
        _preselect = preselectChannelId;
        _feed = alerts is null ? null : new AlertFeed(alerts, Dispatcher, OnAlertsChanged);
        _playbackFinalizer = playbackFinalizer;

        // gis 旗標限定（M209）：「在地圖定位」是地圖功能，事件中心本身不藏。
        new LicenseUiGate(store).Apply(
            MapLocateButton, LicenseFeatures.Gis, Localizer.T("EventCenter.MapLocateTip"));
    }

    /// <summary>重定向本窗到指定頻道（供主視窗右鍵「此頻道」快速查詢重用同窗）。</summary>
    public void FocusChannel(long channelId)
    {
        _preselect = channelId;
        RefreshChannels();
        _page = 1;
        DoRefresh();
    }

    /// <summary>子視窗單例重用（依 eventId／channelId 分鍵）：同鍵已開時僅置前，
    /// 避免「回放此事件／地圖定位」連點堆疊多份視窗；關閉即釋放。</summary>
    private void OpenChild((string Kind, long Id) key, Window window)
    {
        if (_child.TryGetValue(key, out var existing) && existing is { IsVisible: true })
        {
            existing.Activate();
            return;
        }

        _child[key] = window;
        window.Owner = this;
        window.Closed += (_, _) => _child.Remove(key);
        window.Show();
    }

    private sealed class EventRow
    {
        /// <summary>跨來源唯一鍵（<c>a:12</c>／<c>u:12</c>）：兩張表的 id 會碰撞，用 id 當鍵會把
        /// 稽核列選成警報列、或重整後勾錯。</summary>
        public string Key { get; init; } = "";

        /// <summary>這一列來自稽核日誌（唯讀：不能確認、處置、回放或遮蔽）。</summary>
        public bool IsAudit { get; init; }

        public long Id { get; init; }

        public long? ChannelId { get; init; }

        public DateTime StartUtc { get; init; }

        public string StartLabel { get; init; } = "";

        public string ChannelName { get; init; } = "";

        /// <summary>原始代碼：警報的 <c>event_type</c>／稽核的 <c>action</c>。</summary>
        public string EventType { get; init; } = "";

        /// <summary>事件平面分類（<see cref="EventTaxonomy.Buckets"/>）。</summary>
        public string Bucket { get; init; } = EventTaxonomy.BucketSystem;

        public string? Detail { get; init; }

        /// <summary>「詳情」欄顯示字串：把引擎寫入的機器可讀 detail 轉成在地化說明。
        /// <see cref="Detail"/> 本身（機器格式）不動，匯出與遮蔽仍靠它。稽核列的文字
        /// 認不出格式時原樣顯示（<see cref="EventDetailText"/> 的預設行為）。</summary>
        public string DetailLabel => EventDetailText.Format(Localizer.Lang, Detail);

        public string DurationLabel { get; init; } = "";

        public bool Acknowledged { get; init; }

        /// <summary>處置狀態；稽核列沒有處置（null）。</summary>
        public string? Status { get; init; }

        public string? AssignedTo { get; init; }

        public string? Note { get; init; }

        public string StatusLabel => Status is null ? "" : LocalizedStatus(Status);

        /// <summary>分類欄的在地化標籤（與篩選下拉共用同一份 taxonomy）。</summary>
        public string BucketLabel => Localizer.T(EventTaxonomy.BucketLabelKey(Bucket));

        /// <summary>
        /// 類型欄：警報事件與稽核動作代碼都走 <see cref="EventTypeText.Label"/>——先查警報事件對照表，
        /// 再逐段翻譯稽核動作（<c>recording.start</c>→「錄影開始」、<c>settings.set</c>→「設定變更」），
        /// 都不認得才原樣顯示（§469）。
        /// </summary>
        public string TypeLabel => EventTypeText.Label(EventType);

        public string AssignedLabel => string.IsNullOrWhiteSpace(AssignedTo) ? "" : AssignedTo!;

        /// <summary>操作者欄：稽核列是 <c>audit_log.actor</c>；警報事件沒有這個欄位。</summary>
        public string ActorLabel { get; init; } = "";

        public Brush StatusBrush => Status switch
        {
            AlarmEventStatus.Acknowledged => new SolidColorBrush(Color.FromRgb(0x2A, 0x5C, 0x8A)),
            AlarmEventStatus.Actioned => new SolidColorBrush(Color.FromRgb(0x2A, 0x7F, 0x6E)),
            AlarmEventStatus.FalseAlarm => new SolidColorBrush(Color.FromRgb(0x55, 0x5F, 0x6B)),
            null => Brushes.SlateGray,
            _ => new SolidColorBrush(Color.FromRgb(0x8A, 0x6F, 0x3A)),
        };

        public Brush BucketBrush => Bucket switch
        {
            EventTaxonomy.BucketEvent => Brushes.Gold,
            EventTaxonomy.BucketAlarm => Brushes.Orange,
            EventTaxonomy.BucketNetwork => Brushes.LightCoral,
            EventTaxonomy.BucketOperation => Brushes.MediumSeaGreen,
            _ => Brushes.LightSteelBlue,
        };

        public string? SnapshotPath { get; init; }

        public Brush TypeBrush =>
            EventType switch
            {
                "ai_person" => Brushes.Tomato,
                "ai_vehicle" => new SolidColorBrush(Color.FromRgb(0x64, 0xB5, 0xF6)),
                "offline" => Brushes.LightCoral,
                "online" => Brushes.MediumSeaGreen,
                "tamper" => Brushes.MediumPurple,
                "io_input" => Brushes.Orange,
                "line_cross" or "intrusion" => Brushes.Gold,
                "license_limit" => Brushes.OrangeRed,
                _ => Brushes.LightSteelBlue,
            };
        
        public BitmapImage? ThumbnailSource { get; set; }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyI18n();
        RefreshChannels();
        RefreshCategories();
        RefreshTypes();
        DoRefresh();
    }

    /// <summary>推播進來的新警報立即重查，不必等 15 秒輪詢；保留目前頁碼以免操作中被跳頁。</summary>
    private void OnAlertsChanged()
    {
        if (IsLoaded)
        {
            DoRefresh();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _feed?.Dispose();
        base.OnClosed(e);
    }

    /// <summary>依現況語言套用標題／過濾列／清單欄位／處置列／分頁／快照區文字（M57）。</summary>
    private void ApplyI18n()
    {
        Title = Localizer.T("EventCenter.Title");
        ChannelLabel.Text = Localizer.T("EventCenter.Channel");
        RangeLabel.Text = Localizer.T("EventCenter.Range");
        CategoryLabel.Text = Localizer.T("EventCenter.Category");
        TypeLabel.Text = Localizer.T("EventCenter.Type");
        KeywordLabel.Text = Localizer.T("EventCenter.Keyword");
        ApplyQueryButton.Content = Localizer.T("EventCenter.Apply");
        ApplyQueryButton.ToolTip = Localizer.T("EventCenter.ApplyTip");
        VisualSampleBox.ToolTip = Localizer.T("EventCenter.VisualSampleTip");
        VisualBrowseButton.Content = Localizer.T("EventCenter.VisualBrowse");
        VisualBrowseButton.ToolTip = Localizer.T("EventCenter.VisualBrowseTip");
        VisualRoiButton.Content = Localizer.T("EventCenter.VisualRoi");
        VisualRoiButton.ToolTip = Localizer.T("EventCenter.VisualRoiTip");
        VisualSearchButton.Content = Localizer.T("EventCenter.VisualSearch");
        VisualSearchButton.ToolTip = Localizer.T("EventCenter.VisualSearchTip");
        RefreshButton.Content = Localizer.T("EventCenter.Refresh");
        RefreshButton.ToolTip = Localizer.T("EventCenter.RefreshTip");
        ExportCsvButton.Content = Localizer.T("EventCenter.ExportCsv");
        ExportCsvButton.ToolTip = Localizer.T("EventCenter.ExportCsvTip");
        PendingOnlyCheck.Content = Localizer.T("EventCenter.PendingOnly");
        PendingOnlyCheck.ToolTip = Localizer.T("EventCenter.PendingOnlyTip");

        // 檢視切換鈕顯示的是「切過去以後」的樣式，與目前樣式相反。
        ViewToggleButton.Content = Localizer.T(
            EventList.Visibility == Visibility.Visible ? "EventCenter.ViewCards" : "EventCenter.ViewList");
        ViewToggleButton.ToolTip = Localizer.T("EventCenter.ViewToggleTip");

        EventListHeadingText.Text = Localizer.T("EventCenter.ListHeading");
        DispositionLabel.Text = Localizer.T("EventCenter.Disposition");
        AssignLabelText.Text = Localizer.T("EventCenter.AssignLabel");
        NoteLabelText.Text = Localizer.T("EventCenter.NoteLabel");
        ApplyDispositionButton.Content = Localizer.T("EventCenter.ApplyDisposition");
        ApplyDispositionButton.ToolTip = Localizer.T("EventCenter.ApplyDispositionTip");
        TrailText.Text = Localizer.T("EventCenter.TrailEmpty");
        SnapshotHeadingText.Text = Localizer.T("EventCenter.SnapshotHeading");
        SnapshotHint.Text = Localizer.T("EventCenter.SnapshotPick");
        SnapshotRedactButton.Content = Localizer.T("EventCenter.SnapshotRedact");
        SnapshotRedactButton.ToolTip = Localizer.T("EventCenter.SnapshotRedactTip");

        AckButton.Content = Localizer.T("EventCenter.Ack");
        AckButton.ToolTip = Localizer.T("EventCenter.AckTip");
        UnackButton.Content = Localizer.T("EventCenter.Unack");
        UnackButton.ToolTip = Localizer.T("EventCenter.UnackTip");
        UpdateSelectAllButton();
        PlaybackButton.Content = Localizer.T("EventCenter.Playback");
        PlaybackButton.ToolTip = Localizer.T("EventCenter.PlaybackTip");
        MapLocateButton.Content = Localizer.T("EventCenter.MapLocate");
        MapLocateButton.ToolTip = Localizer.T("EventCenter.MapLocateTip");
        PrevPageButton.Content = Localizer.T("EventCenter.PrevPage");
        PrevPageButton.ToolTip = Localizer.T("EventCenter.PrevPageTip");
        NextPageButton.Content = Localizer.T("EventCenter.NextPage");
        NextPageButton.ToolTip = Localizer.T("EventCenter.NextPageTip");

        var ranges = new[] { "EventCenter.Today", "EventCenter.Hours24", "EventCenter.Days7", "EventCenter.All" };
        for (var i = 0; i < ranges.Length && i < RangeCombo.Items.Count; i++)
        {
            if (RangeCombo.Items[i] is System.Windows.Controls.ComboBoxItem item)
            {
                item.Content = Localizer.T(ranges[i]);
            }
        }

        // 處置選單以 Tag（pending/acknowledged/...）作為資料，顯示文字可獨立翻譯。
        var dispositions = new[]
        {
            "EventCenter.DispPending", "EventCenter.DispAcknowledged",
            "EventCenter.DispActioned", "EventCenter.DispFalseAlarm",
        };
        for (var i = 0; i < dispositions.Length && i < DispositionCombo.Items.Count; i++)
        {
            if (DispositionCombo.Items[i] is ComboBoxItem item)
            {
                item.Content = Localizer.T(dispositions[i]);
            }
        }

        if (EventList.View is GridView grid && grid.Columns.Count >= 9)
        {
            grid.Columns[0].Header = Localizer.T("EventCenter.ColTime");
            grid.Columns[1].Header = Localizer.T("EventCenter.ColCategory");
            grid.Columns[2].Header = Localizer.T("EventCenter.ColChannel");
            grid.Columns[3].Header = Localizer.T("EventCenter.ColType");
            grid.Columns[4].Header = Localizer.T("EventCenter.ColDuration");
            grid.Columns[5].Header = Localizer.T("EventCenter.ColDetail");
            grid.Columns[6].Header = Localizer.T("EventCenter.ColStatus");
            grid.Columns[7].Header = Localizer.T("EventCenter.ColAssigned");
            grid.Columns[8].Header = Localizer.T("EventCenter.ColActor");
        }
    }

    /// <summary>分類下拉：口徑來自 <see cref="EventTaxonomy.Buckets"/>（與 CMS 型別碼共用）。</summary>
    private void RefreshCategories()
    {
        CategoryCombo.Items.Clear();
        CategoryCombo.Items.Add(new System.Windows.Controls.ComboBoxItem
        {
            Content = Localizer.T("EventCenter.AllCategories"),
            Tag = null,
        });
        foreach (var bucket in EventTaxonomy.Buckets)
        {
            CategoryCombo.Items.Add(new System.Windows.Controls.ComboBoxItem
            {
                Content = Localizer.T(EventTaxonomy.BucketLabelKey(bucket)),
                Tag = bucket,
            });
        }

        CategoryCombo.SelectedIndex = 0;
    }

    private void RefreshTypes()
    {
        TypeCombo.Items.Clear();
        TypeCombo.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = Localizer.T("EventCenter.AllTypes"), Tag = null });
        // §288：訪客預約走前綴篩選（access_visitor_reservation_*），其餘類型仍是精確 event_type。
        TypeCombo.Items.Add(new System.Windows.Controls.ComboBoxItem
        {
            Content = Localizer.T("EventCenter.TypeVisitorReservation"),
            Tag = EventTaxonomy.AccessVisitorReservationPrefix,
        });
        foreach (var t in _eventLog.ListAlarmTypes())
        {
            // §469：類型篩選下拉也顯示在地化名稱（Tag 仍是原始 event_type，查詢不受影響）。
            TypeCombo.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = EventTypeText.Label(t), Tag = t });
        }

        TypeCombo.SelectedIndex = 0;
    }

    private void RefreshChannels()
    {
        var preset = _preselect;
        _preselect = null;
        var current = preset ?? (ChannelCombo.SelectedItem is System.Windows.Controls.ComboBoxItem c && c.Tag is long cid
            ? cid
            : (long?)null);
        ChannelCombo.Items.Clear();
        var all = new System.Windows.Controls.ComboBoxItem { Content = Localizer.T("EventCenter.AllChannels"), Tag = null };
        ChannelCombo.Items.Add(all);
        foreach (var ch in _channels.List())
        {
            ChannelCombo.Items.Add(new System.Windows.Controls.ComboBoxItem { Content = ch.Name, Tag = (long)ch.Id });
        }

        if (current is long id)
        {
            foreach (var item in ChannelCombo.Items.OfType<System.Windows.Controls.ComboBoxItem>())
            {
                if (item.Tag is long tid && tid == id)
                {
                    ChannelCombo.SelectedItem = item;
                    break;
                }
            }
        }
        else
        {
            ChannelCombo.SelectedIndex = 0;
        }
    }

    private void OnChannelSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_events is null) return;
        _page = 1;
        DoRefresh();
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e)
    {
        if (_events is null) return;
        DoRefresh();
    }

    private void OnViewToggleClicked(object sender, RoutedEventArgs e)
    {
        if (EventList.Visibility == Visibility.Visible)
        {
            EventList.Visibility = Visibility.Collapsed;
            CardList.Visibility = Visibility.Visible;
            ViewToggleButton.Content = Localizer.T("EventCenter.ViewList");
        }
        else
        {
            EventList.Visibility = Visibility.Visible;
            CardList.Visibility = Visibility.Collapsed;
            ViewToggleButton.Content = Localizer.T("EventCenter.ViewCards");
        }
    }

    private void OnApplyQueryClicked(object sender, RoutedEventArgs e)
    {
        _page = 1;
        DoRefresh();
    }

    /// <summary>匯出目前查詢之全部事件為 CSV（UTF-8 BOM）。僅 admin（與匯出中心同權限，M42）。</summary>
    private async void OnExportCsvClicked(object sender, RoutedEventArgs e)
    {
        if (!SessionContext.IsAdmin)
        {
            CountText.Text = Localizer.T("EventCenter.ExportAdminOnly");
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Localizer.T("EventCenter.ExportDialogTitle"),
            Filter = Localizer.T("EventCenter.ExportDialogFilter"),
            FileName = ExportPreferences.FilenameTimestampEnabled(_settings)
                ? $"events-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
                : "events.csv",
        };
        if (dlg.ShowDialog() != true)
        {
            return;
        }

        var q = BuildQuery();
        var list = await Task.Run(() => _eventLog.List(q));
        var commentHeader = ExportPreferences.CommentHeaderEnabled(_settings);
        await Task.Run(() => WriteCsv(dlg.FileName, list, _channels.List(), commentHeader));
        CountText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("EventCenter.Exported"), list.Count, dlg.FileName);
    }

    /// <summary>目前過濾列的查詢條件（不限頁數）。</summary>
    private EventLogQuery BuildQuery()
    {
        var (from, to) = RangeWindow();
        var (eventType, eventTypePrefix) = SelectedTypeFilter();
        return new EventLogQuery
        {
            Bucket = SelectedCategory(),
            ChannelId = SelectedChannelId(),
            EventType = eventType,
            EventTypePrefix = eventTypePrefix,
            Status = PendingOnlyCheck.IsChecked == true ? AlarmEventStatus.Pending : null,
            Keyword = KeywordBox.Text.Trim(),
            EventIds = _visualHits is { Count: > 0 } hits ? hits.ToList() : null,
            FromUtc = from,
            ToUtc = to,
            Limit = 10000,
        };
    }

    /// <summary>目前選取的頻道（Tag 一律為 <c>long</c>——<see cref="ChannelInfo.Id"/> 是 int，
    /// 兩邊型別不一致時比對永遠不成立，預選頻道會靜靜失效）。</summary>
    private long? SelectedChannelId()
        => ChannelCombo.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: long id } ? id : null;

    /// <summary>目前選取的警報事件類型（只影響警報列；指定時稽核列整批排除）。</summary>
    private string? SelectedEventType()
        => TypeCombo.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: string t } ? t : null;

    /// <summary>目前選取的類型篩選（§288）：訪客預約選項走前綴，其餘走精確 <c>event_type</c>。</summary>
    private (string? EventType, string? EventTypePrefix) SelectedTypeFilter()
    {
        var tag = SelectedEventType();
        return tag == EventTaxonomy.AccessVisitorReservationPrefix ? (null, tag) : (tag, null);
    }

    /// <summary>目前選取的分類（<see cref="EventTaxonomy.Buckets"/> 之一；null＝全部分類）。</summary>
    private string? SelectedCategory()
        => CategoryCombo.SelectedItem is System.Windows.Controls.ComboBoxItem { Tag: string b } ? b : null;

    /// <summary>
    /// 以圖搜索（QC_Live 的 <c>PopupVisualSearch</c> 對齊）：樣本圖 → 感知雜湊 →
    /// 事件快照比對，把命中的事件 id 交給既有查詢管線過濾——列表/分頁/卡片/點擊跳轉
    /// 全部重用，不另寫一份呈現。
    /// </summary>
    private async void OnVisualSearchClicked(object sender, RoutedEventArgs e)
    {
        var sample = VisualSampleBox.Text.Trim();
        if (sample.Length == 0)
        {
            // 清空樣本＝解除過濾（回到一般查詢）。
            _visualHits = null;
            _visualRoi = null;
            _visualRoiSamplePath = null;
            _page = 1;
            DoRefresh();
            return;
        }

        if (!File.Exists(sample))
        {
            CountText.Text = Localizer.T("EventCenter.VisualSampleMissing");
            return;
        }

        // 框是對某一張圖框的：換了圖就當作沒有框（否則會拿舊圖的區域去搜新圖）。
        var roi = string.Equals(
                _visualRoiSamplePath, System.IO.Path.GetFullPath(sample), StringComparison.OrdinalIgnoreCase)
            ? _visualRoi
            : null;

        VisualSearchButton.IsEnabled = false;
        CountText.Text = Localizer.T("EventCenter.VisualSearching");
        try
        {
            var service = new VisualSearchService(_events);
            var hits = await service.SearchAsync(sample, VisualSearchRank.DefaultThreshold, roi);
            _visualHits = hits.Count > 0 ? hits.ToHashSet() : [];
            _page = 1;
            DoRefresh();
            CountText.Text = hits.Count > 0
                ? string.Format(
                    Localizer.T(roi is null
                        ? "EventCenter.VisualHits"
                        : "EventCenter.VisualHitsRegion"),
                    hits.Count)
                : Localizer.T("EventCenter.VisualNoHit");
        }
        catch (Exception ex)
        {
            CountText.Text = string.Format(Localizer.T("EventCenter.VisualSearchFail"), ex.Message);
        }
        finally
        {
            VisualSearchButton.IsEnabled = true;
        }
    }

    /// <summary>選樣本圖（事件快照的 bmp/jpg/png）。</summary>
    private void OnVisualBrowseClicked(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Localizer.T("EventCenter.VisualBrowseTitle"),
            Filter = Localizer.T("EventCenter.VisualDialogFilter"),
        };
        if (dlg.ShowDialog() == true)
        {
            VisualSampleBox.Text = dlg.FileName;
            _visualRoi = null;
            _visualRoiSamplePath = null;
        }
    }

    /// <summary>
    /// 框選要搜尋的區域（QC_Live <c>SetRegion</c> 對齊）。框只對「框的那張圖」有意義，
    /// 所以記下圖檔路徑；搜尋時發現樣本換了就直接忽略框，而不是拿舊圖的區域去搜新圖。
    /// </summary>
    private void OnVisualRoiClicked(object sender, RoutedEventArgs e)
    {
        var sample = VisualSampleBox.Text.Trim();
        if (sample.Length == 0 || !File.Exists(sample))
        {
            CountText.Text = Localizer.T("EventCenter.VisualRoiNeedSample");
            return;
        }

        var initial = string.Equals(
                _visualRoiSamplePath, System.IO.Path.GetFullPath(sample), StringComparison.OrdinalIgnoreCase)
            ? _visualRoi
            : null;

        var window = new VisualRoiWindow(sample, initial) { Owner = this };
        if (window.ShowDialog() != true || !window.Applied)
        {
            return;
        }

        // Applied 但 Result 為 null＝操作員按了「清除」，回到整張圖搜尋。
        _visualRoi = window.Result;
        _visualRoiSamplePath = _visualRoi is null ? null : System.IO.Path.GetFullPath(sample);
        CountText.Text = _visualRoi is null
            ? Localizer.T("EventCenter.VisualRoiCleared")
            : Localizer.T("EventCenter.VisualRoiReady");
    }

    private void OnPendingOnlyChanged(object sender, RoutedEventArgs e)
    {
        _page = 1;
        DoRefresh();
    }

    /// <summary>切到「僅未確認」視圖（供主視窗未確認徽章點擊重用同窗）；
    /// 傳入 channelId 時一併聚焦該頻道。</summary>
    /// <remarks>
    /// 時間範圍必須放寬到「全部」。未確認徽章是<b>全庫</b>的未確認總數，但清單預設只查近 24 小時，
    /// 兩者不一致時舊的未確認事件不會出現在清單裡，使用者「全選確認」也清不掉——實際症狀就是
    /// 徽章永遠卡在同樣的筆數。分診入口一律讓「所見＝徽章所計」。
    /// </remarks>
    public void FocusUnacknowledged(long? channelId = null)
    {
        if (channelId is { } id)
        {
            _preselect = id;
        }

        RangeCombo.SelectedIndex = AllRangeIndex;
        PendingOnlyCheck.IsChecked = true;
        RefreshChannels();
        _page = 1;
        DoRefresh();
    }

    /// <summary>將事件平面的一頁寫入 CSV（UTF-8 BOM，供 UI 匯出與 --events-export 共用）。</summary>
    /// <remarks>
    /// 欄位與清單一致（時間／分類／頻道／類型／持續／詳情／快照／狀態／指派／操作者／備註）；
    /// 稽核列的狀態、指派與快照是空的，不是「未知」——它本來就沒有那些欄位。
    /// </remarks>
    public static void WriteCsv(
        string path,
        IReadOnlyList<EventLogEntry> list,
        IReadOnlyList<ChannelInfo> channels,
        bool commentHeader = false)
    {
        var byId = channels.ToDictionary(x => x.Id);
        static string Csv(string? value)
        {
            var v = value ?? string.Empty;
            return v.IndexOfAny([',', '"', '\n', '\r']) >= 0
                ? $"\"{v.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
                : v;
        }

        var sb = new System.Text.StringBuilder();
        if (commentHeader)
        {
            sb.AppendLine(ExportPreferences.CommentLine(DateTime.Now));
        }

        sb.AppendLine(Localizer.T("EventCenter.CsvHeader"));
        foreach (var ev in list)
        {
            var name = ev.ChannelId is long cid && byId.TryGetValue((int)cid, out var c)
                ? c.Name
                : "";
            var duration = ev.DurationSeconds is double sec
                ? sec.ToString("0.#", CultureInfo.InvariantCulture)
                : "";
            var type = ev.IsAudit ? ev.Code : EventTypeText.Label(ev.Code);
            sb.AppendLine(string.Join(",",
                Csv(ev.OccurredAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                Csv(Localizer.T(EventTaxonomy.BucketLabelKey(ev.Bucket))),
                Csv(name),
                Csv(type),
                Csv(duration),
                Csv(ev.Detail),
                Csv(ev.SnapshotPath),
                Csv(ev.Status is null ? "" : LocalizedStatus(ev.Status)),
                Csv(ev.AssignedTo),
                Csv(ev.Actor),
                Csv(ev.Note)));
        }

        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(
            System.Text.Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        File.WriteAllBytes(path, bytes);
    }

    private void DoRefresh()
    {
        var (from, to) = RangeWindow();
        var (eventType, eventTypePrefix) = SelectedTypeFilter();
        var q = new EventLogQuery
        {
            Bucket = SelectedCategory(),
            ChannelId = SelectedChannelId(),
            EventType = eventType,
            EventTypePrefix = eventTypePrefix,
            // 「僅未確認」必須進查詢，否則清單照樣列出已確認事件，徽章指涉的未確認事件反而找不到、
            // 也因為分頁被推到後面而「全選」不到（實際症狀：徽章卡住、清不掉）。與 BuildQuery 一致。
            // 稽核列沒有處置狀態，指定這個條件時 EventLogQuery 會整批排除它們。
            Status = PendingOnlyCheck.IsChecked == true ? AlarmEventStatus.Pending : null,
            Keyword = KeywordBox.Text.Trim(),
            FromUtc = from,
            ToUtc = to,
            Limit = PageSize,
            Offset = (_page - 1) * PageSize,
        };
        var list = _eventLog.List(q);
        var total = _eventLog.Count(q);
        var byId = _channels.List().ToDictionary(x => x.Id);
        var eventRows = list.Select(ev => ToRow(ev, byId)).ToList();

        // 載入縮圖（background, non-blocking）
        foreach (var row in eventRows)
        {
            if (!string.IsNullOrEmpty(row.SnapshotPath) && File.Exists(row.SnapshotPath))
            {
                try
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    bmp.UriSource = new Uri(row.SnapshotPath, UriKind.Absolute);
                    bmp.DecodePixelWidth = 48;
                    bmp.EndInit();
                    bmp.Freeze();
                    row.ThumbnailSource = bmp;
                }
                catch
                {
                    // 縮圖載入失敗，保持 null
                }
            }
        }

        // 保留同頁已選取的列：以跨來源鍵保存，重整（含推播／輪詢）後重新勾回，操作不被打斷。
        // 必須在換 ItemsSource 前就舉起抑制旗標，否則換源觸發的 SelectionChanged 會把集合清空。
        _restoringSelection = true;
        EventList.ItemsSource = eventRows;
        CardList.ItemsSource = eventRows;

        var pageKeys = eventRows.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        _selectedIds.RemoveWhere(key => !pageKeys.Contains(key));
        foreach (var r in eventRows.Where(r => _selectedIds.Contains(r.Key)))
        {
            EventList.SelectedItems.Add(r);
            CardList.SelectedItems.Add(r);
        }

        _restoringSelection = false;

        var pages = Math.Max(1, (total + PageSize - 1) / PageSize);
        CountText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("EventCenter.CountSummary"), total, _page, pages);
        PageText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("EventCenter.PageOf"), _page, pages);
        PrevPageButton.IsEnabled = _page > 1;
        NextPageButton.IsEnabled = _page * PageSize < total;

        // 主要列（快照／軌跡）若已不在選取集合（例如被批次確認後從「僅未確認」視圖消失）就改指第一列。
        if (_selectedId is string keep && !_selectedIds.Contains(keep))
        {
            _selectedId = eventRows.FirstOrDefault(r => _selectedIds.Contains(r.Key))?.Key;
        }

        ApplySelection();
    }

    /// <summary>事件平面的一列 → 畫面列（來源差異只在這裡收斂）。</summary>
    private static EventRow ToRow(EventLogEntry ev, IReadOnlyDictionary<int, ChannelInfo> byId)
    {
        var channelName = ev.ChannelId is long cid && byId.TryGetValue((int)cid, out var c) ? c.Name : "";
        return new EventRow
        {
            Key = (ev.IsAudit ? "u:" : "a:") + ev.Id,
            IsAudit = ev.IsAudit,
            Id = ev.Id,
            ChannelId = ev.ChannelId,
            StartUtc = ev.OccurredAtUtc,
            StartLabel = ev.OccurredAtUtc.ToLocalTime().ToString(
                "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ChannelName = channelName,
            EventType = ev.Code,
            Bucket = ev.Bucket,
            Detail = ev.Detail,
            DurationLabel = ev.DurationSeconds is double sec ? $"{sec:0.#}s" : "",
            Acknowledged = ev.Acknowledged,
            Status = ev.Status,
            AssignedTo = ev.AssignedTo,
            Note = ev.Note,
            ActorLabel = ev.Actor ?? "",
            SnapshotPath = ev.SnapshotPath,
        };
    }

    private void OnPrevPageClicked(object sender, RoutedEventArgs e)
    {
        if (_page <= 1)
        {
            return;
        }

        _page--;
        DoRefresh();
    }

    private void OnNextPageClicked(object sender, RoutedEventArgs e)
    {
        _page++;
        DoRefresh();
    }

    private (DateTime From, DateTime To) RangeWindow()
    {
        var now = DateTime.UtcNow;
        var idx = RangeCombo.SelectedIndex;
            return idx switch
            {
                0 => (now.Date, now.Date.AddDays(1).AddTicks(-1)),
                2 => (now.AddDays(-7), now),
                AllRangeIndex => (DateTime.MinValue, now),
                _ => (now.AddHours(-24), now),
            };
    }

    private void OnEventSelected(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_restoringSelection)
        {
            return;
        }

        MirrorSelection(EventList, CardList, e);
    }

    private void OnCardSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringSelection)
        {
            return;
        }

        MirrorSelection(CardList, EventList, e);
    }

    /// <summary>把來源清單的選取鏡射到另一份檢視，並更新選取集合與主要列。
    /// 兩個檢視共用同一批 <see cref="EventRow"/> 物件，鏡射期間抑制對方的事件避免互相觸發。</summary>
    private void MirrorSelection(
        ListBox source,
        ListBox other,
        SelectionChangedEventArgs e)
    {
        _selectedIds.Clear();
        foreach (var r in source.SelectedItems.OfType<EventRow>())
        {
            _selectedIds.Add(r.Key);
        }

        // 主要列＝最後加入的列（快照／軌跡跟著最後點的那筆）；被移除時退回第一列。
        if (e.AddedItems.Count > 0 && e.AddedItems[e.AddedItems.Count - 1] is EventRow added)
        {
            _selectedId = added.Key;
        }
        else if (_selectedId is string key && !_selectedIds.Contains(key))
        {
            _selectedId = null;
        }

        _restoringSelection = true;
        other.SelectedItems.Clear();
        foreach (var r in source.SelectedItems.OfType<EventRow>())
        {
            other.SelectedItems.Add(r);
        }

        _restoringSelection = false;

        ApplySelection();
    }

    /// <summary>套用選取：按鈕狀態、快照、處置控制項與軌跡。多選時回放／地圖／遮蔽僅限單列，
    /// 確認與處置則一次套用到所有選取列。</summary>
    /// <remarks>
    /// 稽核列是唯讀的：它沒有 <c>event_dispositions</c> 的列，確認／處置只會寫到一張空表上，
    /// 畫面會說「已套用」而什麼都沒變。所以整批都是稽核列時全部停用；只有單一稽核列時
    /// 軌跡位置改成說明「唯讀」，不顯示一份不存在的處置歷史。
    /// </remarks>
    private void ApplySelection()
    {
        var rows = SelectedRows;
        var count = rows.Count;
        var row = SelectedRow;
        _selectedId = row?.Key;

        var auditOnly = count > 0 && rows.All(static r => r.IsAudit);

        AckButton.IsEnabled = count > 0 && !auditOnly;
        UnackButton.IsEnabled = count > 0 && !auditOnly;
        PlaybackButton.IsEnabled = count == 1 && row is { IsAudit: false };
        MapLocateButton.IsEnabled = count == 1 && row is { IsAudit: false };
        SnapshotRedactButton.IsEnabled = count == 1 && row is { IsAudit: false };
        ApplyDispositionButton.IsEnabled = count > 0 && !auditOnly;
        DispositionCombo.IsEnabled = count > 0 && !auditOnly;
        AssignBox.IsEnabled = count > 0 && !auditOnly;
        NoteBox.IsEnabled = count > 0 && !auditOnly;

        if (count == 0)
        {
            DisposeDispositionEditor();
            TrailText.Text = Localizer.T("EventCenter.TrailEmpty");
            ShowSnapshot(null, null);
            UpdateSelectAllButton();
            return;
        }

        if (count == 1 && row is not null)
        {
            if (row.IsAudit)
            {
                DisposeDispositionEditor();
                TrailText.Text = Localizer.T("EventCenter.AuditReadOnly");
                ShowSnapshot(null, row.Detail);
            }
            else
            {
                SelectDisposition(row.Status);
                AssignBox.Text = row.AssignedTo ?? "";
                NoteBox.Text = row.Note ?? "";
                ShowTrail(row.Id);
                ShowSnapshot(row.SnapshotPath, row.Detail);
            }
        }
        else
        {
            // 多選：處置欄位保持可用（一次套用到全部），但不預填單列值，避免誤以為只改一列。
            DisposeDispositionEditor();
            ShowSnapshot(null, null);
            TrailText.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("EventCenter.SelectedCount"), count);
        }

        UpdateSelectAllButton();
    }

    /// <summary>「全選／取消全選」在兩份檢視間切換：頁面全部已選時清空，否則選取整頁。</summary>
    private void OnSelectAllClicked(object sender, RoutedEventArgs e)
    {
        var rows = (EventList.ItemsSource as IEnumerable<EventRow>)?.ToList() ?? [];
        if (rows.Count == 0)
        {
            return;
        }

        var allSelected = _selectedIds.Count >= rows.Count;
        _restoringSelection = true;
        EventList.SelectedItems.Clear();
        CardList.SelectedItems.Clear();
        _selectedIds.Clear();
        if (!allSelected)
        {
            foreach (var r in rows)
            {
                EventList.SelectedItems.Add(r);
                CardList.SelectedItems.Add(r);
                _selectedIds.Add(r.Key);
            }
        }

        _restoringSelection = false;

        _selectedId = allSelected ? null : rows[0].Key;
        ApplySelection();
    }

    /// <summary>更新「全選／取消全選」按鈕的文字、提示與可用狀態（頁面無列即停用）。</summary>
    private void UpdateSelectAllButton()
    {
        var pageCount = (EventList.ItemsSource as System.Collections.ICollection)?.Count ?? 0;
        var allSelected = pageCount > 0 && _selectedIds.Count >= pageCount;
        SelectAllButton.Content = Localizer.T(
            allSelected ? "EventCenter.ClearSelection" : "EventCenter.SelectAll");
        SelectAllButton.ToolTip = Localizer.T(
            allSelected ? "EventCenter.ClearSelectionTip" : "EventCenter.SelectAllTip");
        SelectAllButton.IsEnabled = pageCount > 0;
    }

    private void DisposeDispositionEditor()
    {
        DispositionCombo.SelectedIndex = 0;
        AssignBox.Text = "";
        NoteBox.Text = "";
    }

    private void SelectDisposition(string? status)
    {
        var idx = 0;
        for (var i = 0; i < DispositionCombo.Items.Count; i++)
        {
            if (DispositionCombo.Items[i] is ComboBoxItem item && (item.Tag as string) == status)
            {
                idx = i;
                break;
            }
        }

        DispositionCombo.SelectedIndex = idx;
    }

    private void ShowTrail(long eventId)
    {
        var trail = _events.ListDispositionTrail(eventId);
        if (trail.Count == 0)
        {
            TrailText.Text = Localizer.T("EventCenter.TrailNone");
            return;
        }

        var last = trail[^1];
        var at = last.ChangedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var who = string.IsNullOrWhiteSpace(last.AssignedTo) ? "" : string.Format(
            CultureInfo.InvariantCulture, Localizer.T("EventCenter.TrailBy"), last.AssignedTo);
        var note = string.IsNullOrWhiteSpace(last.Note) ? "" : string.Format(
            CultureInfo.InvariantCulture, Localizer.T("EventCenter.TrailNote"), last.Note);
        TrailText.Text = string.Format(
            CultureInfo.InvariantCulture, Localizer.T("EventCenter.TrailSummary"),
            trail.Count, at, LocalizedStatus(last.Status)) + who + note;
    }

    /// <summary>狀態代碼轉現況語言標籤；未知代碼原樣顯示。
    /// 走 <c>AlarmStatus.&lt;status&gt;</c> 鍵而非 <see cref="AlarmEventStatus.Label"/>——
    /// 後者固定中文，切換語系時事件中心會殘留中文（M293 收尾）。</summary>
    private static string LocalizedStatus(string status)
        => AlarmEventStatus.IsValid(status) ? Localizer.T("AlarmStatus." + status) : status;

    private void OnApplyDispositionClicked(object sender, RoutedEventArgs e)
    {
        var ids = SelectedIdsForBatch();
        if (ids.Count == 0)
        {
            return;
        }

        var status = (DispositionCombo.SelectedItem as ComboBoxItem)?.Tag as string
            ?? AlarmEventStatus.Pending;
        var assign = string.IsNullOrWhiteSpace(AssignBox.Text) ? null : AssignBox.Text.Trim();
        var note = string.IsNullOrWhiteSpace(NoteBox.Text) ? null : NoteBox.Text.Trim();
        var at = DateTime.UtcNow;
        foreach (var id in ids)
        {
            _events.SetDisposition(id, status, assign, note, at);
        }

        DoRefresh();
    }

    private void OnPlaybackClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not EventRow { IsAudit: false, ChannelId: long cid } row)
        {
            return;
        }

        OpenChild(("playback", row.Id), new PlaybackWindow(_store, cid, row.StartUtc, playbackFinalizer: _playbackFinalizer));
    }

    private void OnMapLocateClicked(object sender, RoutedEventArgs e)
    {
        var gate = new LicenseUiGate(_store);
        if (!gate.Allows(LicenseFeatures.Gis))
        {
            return;
        }

        if (SelectedRow is not EventRow { IsAudit: false, ChannelId: long cid } row)
        {
            return;
        }

        OpenChild(("map", row.Id), new MapWindow(_store, (int)cid, "camera", playbackFinalizer: _playbackFinalizer));
    }

    /// <summary>目前檢視中被選取的列（多選時為全部選取列）。</summary>
    private IReadOnlyList<EventRow> SelectedRows =>
        (CardList.Visibility == Visibility.Visible ? (ListBox)CardList : EventList)
            .SelectedItems.OfType<EventRow>()
            .ToList();

    /// <summary>主要選取列：主要列 Id 命中時用它（快照／軌跡跟隨最後點選），否則取第一列。</summary>
    private EventRow? SelectedRow
    {
        get
        {
            var rows = SelectedRows;
            if (rows.Count == 0)
            {
                return null;
            }

            if (_selectedId is string key)
            {
                var match = rows.FirstOrDefault(r => r.Key == key);
                if (match is not null)
                {
                    return match;
                }
            }

            return rows[0];
        }
    }

    /// <summary>對選取事件的快照開啟遮蔽窗（M116，單例重用）。</summary>
    private void OnRedactSnapshotClicked(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not EventRow { IsAudit: false, ChannelId: long cid } row)
        {
            return;
        }

        if (string.IsNullOrEmpty(row.SnapshotPath) || !File.Exists(row.SnapshotPath))
        {
            SnapshotHint.Text = Localizer.T("EventCenter.SnapshotNoFile");
            SnapshotHint.Visibility = Visibility.Visible;
            return;
        }

        OpenChild(
            ("snapredact", row.Id),
            new SnapshotRedactWindow(_store, row.SnapshotPath, row.Id, (int)cid, row.StartUtc));
    }

    /// <summary>雙擊（清單／卡片）＝直接回放該事件（單例重用，不堆疊視窗）。</summary>
    private void OnEventDoubleClick(object sender, MouseButtonEventArgs e) => OnPlaybackClicked(this, new RoutedEventArgs());

    private void OnAckClicked(object sender, RoutedEventArgs e) => SetAck(true);

    private void OnUnackClicked(object sender, RoutedEventArgs e) => SetAck(false);

    private void SetAck(bool acknowledged)
    {
        var ids = SelectedIdsForBatch();
        if (ids.Count == 0)
        {
            return;
        }

        foreach (var id in ids)
        {
            _events.Acknowledge(id, acknowledged);
        }

        DoRefresh();
    }

    /// <summary>批次操作要處理的警報事件 Id：優先取多選集合，退回單一主要列。
    /// 稽核列沒有 <c>event_dispositions</c> 的列，確認／處置寫進去只會是一個沒有列的
    /// update（回報成功、畫面不變），所以只取 <c>a:</c> 鍵。
    /// 順序依 Id 排序，確保處置軌跡與稽核的寫入次序可重現。</summary>
    private IReadOnlyList<long> SelectedIdsForBatch()
    {
        if (_selectedIds.Count > 0)
        {
            return _selectedIds
                .Where(static k => k.StartsWith("a:", StringComparison.Ordinal))
                .Select(static k => long.Parse(k.AsSpan(2), CultureInfo.InvariantCulture))
                .OrderBy(static x => x)
                .ToList();
        }

        return SelectedRow is { IsAudit: false } row ? [row.Id] : [];
    }

    private void ShowSnapshot(string? path, string? detail)
    {
        ClearSnapshot();
        SnapshotDetailText.Text = string.IsNullOrEmpty(detail)
            ? Localizer.T("EventCenter.SnapshotNoDetail")
            : string.Format(CultureInfo.InvariantCulture, Localizer.T("EventCenter.SnapshotDetail"), EventDetailText.Format(Localizer.Lang, detail));

        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            SnapshotHint.Text = Localizer.T(
                string.IsNullOrEmpty(path)
                    ? "EventCenter.SnapshotMissing"
                    : "EventCenter.SnapshotMissingCleaned");
            return;
        }

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            SnapshotImage.Source = bmp;
            _snapSource = new Size(bmp.PixelWidth, bmp.PixelHeight);
            SnapshotPathText.Text = path;
            SnapshotImage.Stretch = Stretch.Uniform;
            SnapshotHint.Visibility = Visibility.Collapsed;

            if (DetectionDetail.TryParse(detail, out var det))
            {
                _snapDetections = [det];
            }
        }
        catch (Exception ex) when (ex is IOException or System.Runtime.InteropServices.COMException or NotSupportedException)
        {
            SnapshotHint.Text = string.Format(
                CultureInfo.InvariantCulture, Localizer.T("EventCenter.SnapshotOpenFailed"), ex.Message);
            SnapshotHint.Visibility = Visibility.Visible;
        }

        LayoutOverlay();
    }

    private void OnSnapGridSizeChanged(object sender, SizeChangedEventArgs e) => LayoutOverlay();

    private void LayoutOverlay()
    {
        SnapOverlay.Children.Clear();
        if (_snapSource.Width <= 0 || _snapDetections.Count == 0)
        {
            return;
        }

        var availW = Math.Max(0, SnapGrid.ActualWidth - 12);
        var availH = Math.Max(0, SnapGrid.ActualHeight - 12);
        if (availW <= 0 || availH <= 0)
        {
            return;
        }

        var scale = Math.Min(availW / _snapSource.Width, availH / _snapSource.Height);
        if (scale <= 0)
        {
            return;
        }

        SnapOverlay.Width = _snapSource.Width * scale;
        SnapOverlay.Height = _snapSource.Height * scale;

        foreach (var d in _snapDetections)
        {
            var x = d.X * SnapOverlay.Width;
            var y = d.Y * SnapOverlay.Height;
            var w = d.W * SnapOverlay.Width;
            var h = d.H * SnapOverlay.Height;
            var brush = d.Class is "car" or "bus" or "truck" or "motorcycle" or "bicycle"
                ? Brushes.DeepSkyBlue
                : Brushes.Tomato;

            var rect = new Rectangle
            {
                Width = w,
                Height = h,
                Stroke = brush,
                StrokeThickness = Math.Max(1.5, 2.0 / scale),
                Fill = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)),
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            SnapOverlay.Children.Add(rect);

            var label = new TextBlock
            {
                Text = $"{EventDetailText.ClassLabel(Localizer.Lang, d.Class)} {d.Confidence:0.00}",
                FontSize = 11,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(170, 8, 14, 22)),
                Padding = new Thickness(3, 0, 3, 0),
            };
            var ly = y - 16 >= 0 ? y - 16 : y;
            Canvas.SetLeft(label, x);
            Canvas.SetTop(label, ly);
            SnapOverlay.Children.Add(label);
        }
    }

    private void ClearSnapshot()
    {
        SnapshotImage.Source = null;
        SnapshotPathText.Text = "";
        SnapOverlay.Children.Clear();
        _snapSource = default;
        _snapDetections = [];
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
}
